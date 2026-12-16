using Frunner.Core;
using Frunner.Launcher.Providers;
using Frunner.Launcher.Usage;

namespace Frunner.Launcher;

/// <summary>
/// Sağlayıcıları paralel sorgular, birleştirir, sıralar. Arayüz her tuşta öncekini iptal eder. Kullanım geçmişi
/// varsa sık/yeni açılanlar öne çıkar; boş sorguda son açılanlar listelenir.
/// </summary>
public sealed class SearchCoordinator(IReadOnlyList<IResultProvider> providers, IUsageBoost? usage = null)
{
    public async Task<IReadOnlyList<LaunchResult>> SearchAsync(string query, int max, CancellationToken ct)
    {
        // Son açılanlar diskte var mı diye bakar (çıkarılmış disk, uyuyan USB saniyeler sürebilir): arayüz donmasın.
        if (string.IsNullOrWhiteSpace(query))
            return usage is null ? [] : await Task.Run(() => usage.Recent(max), ct).WaitAsync(ct);

        var tc = System.Diagnostics.Stopwatch.GetTimestamp();
        var lists = await Task.WhenAll(providers.Select(p => SafeQueryAsync(p, query, ct))).ConfigureAwait(false); // sağlayıcı devamları arayüz iş parçacığına sıçramasın; çağıran (RunSearch) tek seferde döner
        ct.ThrowIfCancellationRequested();

        var merged = lists.SelectMany(x => x)
            .Select(r => r with { Score = Ranking.Adjust(r, query) + UsageBoost(r, query) })
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Title.Length)
            .ThenByDescending(r => r.Recent) // aynı adlı kopyalardan son günlerde değişen (üzerinde çalışılan) önde
            .ThenBy(r => r.Target.Length) // eşit puanda kısa yol önce: C:\Windows\explorer.exe, derin proje kopyalarından önce
            .ThenBy(r => r.Title, StringComparer.Ordinal)
            .DistinctBy(r => r.Target, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();

        if (!merged.Any(r => r.Kind is ResultKind.Calculation or ResultKind.Web or ResultKind.Mail)) merged.Add(WebSearch(query));
        PerfLog.Record("coord_total_ms", System.Diagnostics.Stopwatch.GetElapsedTime(tc).TotalMilliseconds); // ölçüm modunda: koordinatörün kendi süresi (arayüze dönüş hariç)
        return merged;
    }

    int UsageBoost(LaunchResult r, string query) =>
        usage is null || r.Kind is ResultKind.Calculation or ResultKind.WebSearch or ResultKind.Web or ResultKind.Mail ? 0 : usage.Boost(r.Target, query);

    public static LaunchResult WebSearch(string query)
    {
        var q = query.Trim();
        return new LaunchResult(ResultKind.WebSearch, Loc.F("\"{0}\" için web'de ara", q), Loc.T("Varsayılan tarayıcıda"),
            "https://www.google.com/search?q=" + Uri.EscapeDataString(q), int.MinValue);
    }

    static async Task<IReadOnlyList<LaunchResult>> SafeQueryAsync(IResultProvider provider, string query, CancellationToken ct)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            return await provider.QueryAsync(query, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return []; // bir sağlayıcının hatası diğerlerinin sonuçlarını engellemez
        }
        finally
        {
            PerfLog.Record("prov_" + provider.GetType().Name, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds); // yalnızca FRUNNER_METRICS=1 iken dosyaya
        }
    }
}
