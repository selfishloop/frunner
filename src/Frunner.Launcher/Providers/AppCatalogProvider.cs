using Frunner.Core;

namespace Frunner.Launcher.Providers;

/// <summary>
/// Başlat menüsündeki kısayollar. Katalog bir kez (arka planda) yüklenir; sorgu yalnızca bellekte süzer.
/// Birkaç yüz öğe olduğu için tam tarama her tuşta mikro saniyeler sürer.
/// </summary>
public sealed class AppCatalogProvider : IResultProvider
{
    static readonly string[] Extensions = [".lnk", ".url", ".appref-ms"];
    static readonly IReadOnlyList<LaunchResult> None = [];

    readonly IReadOnlyList<string> _roots;
    readonly Func<IEnumerable<(string Name, string Target)>>? _packagedApps;
    sealed record Entry(string Name, string Path, IReadOnlyList<string> Aliases);

    readonly Lazy<Task<List<Entry>>> _catalog;

    /// <param name="packagedApps">
    /// Kısayolu olmayan Store uygulamaları (Not Defteri, Outlook, WhatsApp…): ad + "shell:AppsFolder\AUMID".
    /// Arayüz projesi Windows paket yöneticisinden besler; kütüphane WinRT'ye bağlı kalmaz.
    /// </param>
    public AppCatalogProvider(Func<IEnumerable<(string Name, string Target)>>? packagedApps = null)
        : this(DefaultRoots(), packagedApps) { }

    /// <summary>Başlat menüsü (ortak + kullanıcı) ve masaüstleri: masaüstü kısayolları da uygulama sayılır.</summary>
    public static IReadOnlyList<string> DefaultRoots() =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
        Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
    ];

    public AppCatalogProvider(IReadOnlyList<string> roots, Func<IEnumerable<(string Name, string Target)>>? packagedApps = null)
    {
        _roots = roots;
        _packagedApps = packagedApps;
        _catalog = new Lazy<Task<List<Entry>>>(() => Task.Run(Load));
    }

    public int Count => _catalog.IsValueCreated && _catalog.Value.IsCompletedSuccessfully ? _catalog.Value.Result.Count : 0;

    public Task WarmUpAsync() => _catalog.Value;

    public async Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return None;
        var catalog = await _catalog.Value.WaitAsync(ct);
        var results = new List<LaunchResult>();
        foreach (var app in catalog)
        {
            var score = Scoring.Score(app.Name, query);
            string? via = null;
            foreach (var alias in app.Aliases)
            {
                var s = Scoring.Score(alias, query);
                if (s > score) (score, via) = (s, alias);
            }
            if (score >= 0) results.Add(new LaunchResult(ResultKind.App, app.Name, via is null ? Loc.T("Uygulama") : Loc.T("Uygulama") + " · " + via, app.Path, score));
        }
        return results;
    }

    /// <summary>
    /// Yazım hatası toleranslı eşleştirme ("excell", "chrmoe", "hesap makinsi", "hesapmakinesi"): sorgu uygulama adına, takma adlarına ya da
    /// ad sözcüklerinden birine yakınsa (uzunluğa göre 1-2 hata, ilk harf aynı) döner. Normal eşleşmeden düşük puanlıdır; yalnızca akıllı yol çağırır.
    /// </summary>
    public async Task<IReadOnlyList<LaunchResult>> QueryFuzzyAsync(string name, CancellationToken ct)
    {
        var q = TurkishText.Fold(name).Trim();
        if (q.Length < 4) return None;
        var qNoSpace = q.Replace(" ", "");
        var catalog = await _catalog.Value.WaitAsync(ct);
        var results = new List<LaunchResult>();
        foreach (var app in catalog)
        {
            int best = int.MaxValue;
            string? via = null;
            foreach (var candidate in app.Aliases.Prepend(app.Name))
            {
                var folded = TurkishText.Fold(candidate);
                foreach (var form in Forms(folded))
                {
                    var (query, target) = form.Contains(' ') || q.Contains(' ') ? (qNoSpace, form.Replace(" ", "")) : (q, form);
                    if (query[0] != target[0] || !Fuzzy.IsClose(query, target)) continue;
                    int d = Fuzzy.Distance(query, target, Fuzzy.Allowed(Math.Max(query.Length, target.Length)));
                    if (d < best) (best, via) = (d, candidate);
                }
            }
            if (best == int.MaxValue) continue;
            results.Add(new LaunchResult(ResultKind.App, app.Name, via is not null && via != app.Name ? Loc.T("Uygulama") + " · " + via : Loc.T("Uygulama"), app.Path, 650 - 60 * best));
        }
        // yalnızca en yakın eşleşmeler kalsın: "notpad" → Notepad (1 hata); Yapışkan Notlar (2 hata) gürültü olur
        int closest = results.Count == 0 ? 0 : results.Min(r => (650 - r.Score) / 60);
        return [.. results.Where(r => (650 - r.Score) / 60 == closest)];

        // tam ad ve (4+ harfli) ad sözcükleri: "microsoft excel" için "excel" yazıldıysa da eşleşsin
        static IEnumerable<string> Forms(string folded)
        {
            yield return folded;
            foreach (var word in folded.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (word.Length >= 4 && word != folded) yield return word;
        }
    }

    List<Entry> Load()
    {
        var items = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var root in _roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            foreach (var file in Directory.EnumerateFiles(root, "*", options))
            {
                if (!Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
                Add(Path.GetFileNameWithoutExtension(file), file);
            }
        }

        // Store uygulamaları kısayollardan sonra: aynı adlı .lnk varsa o kazanır.
        if (_packagedApps is not null)
        {
            try
            {
                foreach (var (name, target) in _packagedApps()) Add(name, target);
            }
            catch (Exception) { } // dış kaynak (WinRT paket yöneticisi) bozuksa kısayollarla devam: katalog boş kalmasın
        }
        return items;

        void Add(string name, string target)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var folded = TurkishText.Fold(name);
            if (folded.Contains("uninstall", StringComparison.Ordinal) || folded.Contains("kaldir", StringComparison.Ordinal)) return;
            if (seen.Add(folded)) items.Add(new Entry(name, target, AppAliases.For(name)));
        }
    }
}
