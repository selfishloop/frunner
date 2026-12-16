using System.Globalization;
using Frunner.Core;
using System.Text;
using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Plugins.Exchange;

/// <summary>
/// TCMB döviz kurları (EVDS): "usd", "100 usd", "100 usd eur", "kur", geçmiş için "29 eylül usd". Dönüştürmede döviz SATIŞ kuru
/// kullanılır (satınalmada dövizi alırken ödenen kur); alış kuru satırın altında görünür. Çapraz kur TL üzerinden.
/// Tarihsiz sorgu EN SON YAYINLANAN kuru verir (TCMB sitesindeki gibi; yarından geçerli olabilir). Tarihli sorgu O GÜN GEÇERLİ kuru
/// verir (= önceki iş gününün bülteni; fatura kontrolünde kullanılan): hafta sonu/tatilde son iş günününki. Satırda ikisi de yazar.
/// Sorgu yolu ağa gitmez: güncel tablo bellekte (ve diskte), bayatlayınca arka planda yenilenir; yalnız tarihli sorgu EVDS'e
/// sorar (~0,15 sn) ve sonucu hatırlar. Enter sonucu (Excel'e yapıştırılabilir, binlik ayraçsız) kopyalar.
/// </summary>
public sealed class ExchangeRateProvider : IResultProvider
{
    public const int AmountScore = 999_000; // hesap makinesinin (1.000.000) hemen altı
    public const int BareScore = 5_000;     // yalnız kod/"kur": dosya ve uygulama sonuçlarının üstünde ama yumuşak

    static readonly string[] MainCurrencies = ["USD", "EUR", "GBP"];
    static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30), RetryAfterFailure = TimeSpan.FromMinutes(5);
    const int LatestWindowDays = 14;  // güncel tablo: son 14 gün (önceki satır = bülten tarihi)
    const int HistoryWindowDays = 14; // tarihli sorgu: hafta sonu + bayram tatili sığsın
    static readonly IReadOnlyList<LaunchResult> None = [];
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    readonly EvdsClient _evds;
    readonly Func<string?> _key;
    readonly string? _cachePath;
    readonly TimeProvider _time;
    readonly Lock _gate = new();
    readonly Dictionary<(string Code, DateOnly Day), CurrencyRate> _history = []; // geçmiş kurlar değişmez
    IReadOnlyDictionary<string, CurrencyRate>? _latest;
    DateTimeOffset _lastSuccess = DateTimeOffset.MinValue, _lastFailure = DateTimeOffset.MinValue;
    Task? _refresh;

    /// <param name="key">Anahtar; boşsa sorgu "anahtar yok" satırı verir.</param>
    /// <param name="cachePath">Son güncel tablonun diskteki kopyası (ağ yokken ilk açılışta da kur gösterebilmek için).</param>
    public ExchangeRateProvider(EvdsClient evds, Func<string?> key, string? cachePath = null, TimeProvider? time = null)
    {
        _evds = evds;
        _key = key;
        _cachePath = cachePath;
        _time = time ?? TimeProvider.System;
    }

    DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    /// <summary>Diskteki önbelleği yükler (anında kur gösterebilmek için), sonra bir yenileme dener.</summary>
    public async Task WarmUpAsync()
    {
        if (_cachePath is not null)
        {
            try
            {
                if (File.Exists(_cachePath) && EvdsClient.Parse(await File.ReadAllTextAsync(_cachePath), Currencies.Codes) is { Count: > 0 } cached)
                    lock (_gate) _latest ??= Build(cached);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        await RefreshAsync();
    }

    /// <summary>Tablo yoksa ya da 30 dakikadan eskiyse indirir. Hatada eski tablo kalır; 5 dakika yeniden denenmez. Asla fırlatmaz.</summary>
    public Task RefreshAsync()
    {
        lock (_gate)
        {
            if (_refresh is { IsCompleted: false }) return _refresh;
            if (string.IsNullOrWhiteSpace(_key())) return Task.CompletedTask;
            var now = _time.GetUtcNow();
            bool stale = _latest is null || now - _lastSuccess > MaxAge;
            if (!stale || now - _lastFailure < RetryAfterFailure) return Task.CompletedTask;
            return _refresh = DownloadLatestAsync();
        }
    }

    async Task DownloadLatestAsync()
    {
        try
        {
            var today = Today;
            var rows = await _evds.GetAsync(_key()!, Currencies.Codes, today.AddDays(-LatestWindowDays), today.AddDays(1), CancellationToken.None);
            if (rows.Count == 0) throw new FormatException("EVDS yanıtında kur yok");
            lock (_gate) (_latest, _lastSuccess) = (Build(rows), _time.GetUtcNow());
            SaveCache(rows);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or IOException or EvdsAuthException)
        {
            lock (_gate) _lastFailure = _time.GetUtcNow();
        }
    }

    /// <summary>Her dövizin EN SON satırı (yarından geçerli olabilir); bülten tarihi = bir önceki satırın geçerlilik günü.</summary>
    static Dictionary<string, CurrencyRate> Build(IReadOnlyDictionary<string, IReadOnlyList<EvdsRate>> rows)
    {
        var table = new Dictionary<string, CurrencyRate>(StringComparer.Ordinal);
        foreach (var (code, list) in rows)
            if (list.Count > 0) table[code] = Rate(code, list, list.Count - 1);
        return table;
    }

    static CurrencyRate Rate(string code, IReadOnlyList<EvdsRate> list, int index) =>
        new(code, Currencies.NameOf(code), Currencies.UnitOf(code), list[index].Buying, list[index].Selling, list[index].Date,
            index > 0 ? list[index - 1].Date : null);

    void SaveCache(IReadOnlyDictionary<string, IReadOnlyList<EvdsRate>> rows)
    {
        if (_cachePath is null) return;
        try
        {
            // EVDS yanıt biçiminde yeniden üretilir: tek ayrıştırıcı hem ağı hem diski okur.
            var items = new Dictionary<DateOnly, Dictionary<string, EvdsRate>>();
            foreach (var (code, list) in rows)
                foreach (var r in list)
                {
                    if (!items.TryGetValue(r.Date, out var day)) items[r.Date] = day = [];
                    day[code] = r;
                }
            var json = new StringBuilder("{\"items\":[");
            bool first = true;
            foreach (var (date, day) in items.OrderBy(p => p.Key))
            {
                if (!first) json.Append(',');
                first = false;
                json.Append("{\"Tarih\":\"").Append(date.ToString("dd-MM-yyyy", Invariant)).Append('"');
                foreach (var (code, r) in day)
                    json.Append(",\"TP_DK_").Append(code).Append("_S_YTL\":\"").Append(r.Selling.ToString(Invariant))
                        .Append("\",\"TP_DK_").Append(code).Append("_A_YTL\":\"").Append(r.Buying.ToString(Invariant)).Append('"');
                json.Append('}');
            }
            json.Append("]}");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_cachePath))!);
            File.WriteAllText(_cachePath, json.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // önbellek yazılamazsa bellekteki tablo yeter
    }

    public async Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        if (!ExchangeQuery.TryParse(query, Today, out var q)) return None;
        _ = RefreshAsync(); // bayatsa arka planda; bu tuşun sonucunu beklemez

        try
        {
            if (string.IsNullOrWhiteSpace(_key()))
                return [Notice(Loc.T("TCMB EVDS anahtarı yok"), Loc.T("Bu sürüme anahtar gömülmemiş (src/Frunner.Plugins/evds-key.txt)"))];
            if (q.Date is not null) return await HistoricalAsync(q, ct);

            IReadOnlyDictionary<string, CurrencyRate>? table;
            lock (_gate) table = _latest;
            if (table is null) return None; // henüz inmedi (ilk açılış, ağ yok)
            return q.List ? List(table, null) : Convert(table, q, null);
        }
        catch (OverflowException)
        {
            return None; // decimal sınırını aşan tutar
        }
    }

    // ---- tarihli sorgu

    async Task<IReadOnlyList<LaunchResult>> HistoricalAsync(ExchangeQuery q, CancellationToken ct)
    {
        var day = q.Date!.Value;
        var codes = q.List ? MainCurrencies : new[] { q.From!, q.To! }.Where(c => c != ExchangeQuery.Lira).ToArray();
        var table = new Dictionary<string, CurrencyRate>(StringComparer.Ordinal);
        try
        {
            var missing = codes.Where(c => !Cached(c, day, table)).ToArray();
            if (missing.Length > 0)
            {
                var rows = await _evds.GetAsync(_key()!, missing, day.AddDays(-HistoryWindowDays), day, ct);
                foreach (var code in missing)
                {
                    if (!rows.TryGetValue(code, out var list) || list.Count == 0) continue; // bilinmeyen döviz / veri yok
                    var rate = Rate(code, list, list.Count - 1);
                    table[code] = rate;
                    lock (_gate) _history[(code, day)] = rate;
                }
            }
        }
        catch (EvdsAuthException)
        {
            return [Notice(Loc.T("TCMB EVDS anahtarı kabul edilmedi"), Loc.T("Gömülü anahtar geçersiz ya da iptal edilmiş olabilir"))];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return [Notice(Loc.T("TCMB EVDS'e ulaşılamadı"), Loc.T("İnternet bağlantısını kontrol et; biraz sonra yeniden dene"))];
        }
        catch (FormatException)
        {
            return [Notice(Loc.T("TCMB EVDS beklenmeyen yanıt verdi"), Loc.T("Biraz sonra yeniden dene"))];
        }

        if (!q.List)
            foreach (var code in codes)
                if (!table.ContainsKey(code))
                    return [Notice(Loc.F("{0} için {1} kuru bulunamadı", code, Loc.ShortDate(day, true)), Loc.T("TCMB EVDS'te bu döviz ya da tarih için veri yok"))];
        if (table.Count == 0) return None;

        var effective = table.Values.Min(r => r.Date);
        DateOnly? asked = effective == day ? null : day; // sorulan gün hafta sonu/tatil: önceki iş gününün kuru geçerli
        return q.List ? List(table, asked) : Convert(table, q, asked);
    }

    bool Cached(string code, DateOnly day, Dictionary<string, CurrencyRate> into)
    {
        lock (_gate)
        {
            if (!_history.TryGetValue((code, day), out var rate)) return false;
            into[code] = rate;
            return true;
        }
    }

    // ---- satır üretimi

    static IReadOnlyList<LaunchResult> List(IReadOnlyDictionary<string, CurrencyRate> table, DateOnly? asked) =>
        [.. MainCurrencies.Where(table.ContainsKey)
            .Select((code, i) => Row(table, new ExchangeQuery(null, code, ExchangeQuery.Lira, false), BareScore - i, asked))]; // puan sırayı korur

    static IReadOnlyList<LaunchResult> Convert(IReadOnlyDictionary<string, CurrencyRate> table, ExchangeQuery q, DateOnly? asked)
    {
        if (!Known(table, q.From!) || !Known(table, q.To!)) return None;
        return [Row(table, q, q.Amount is null ? BareScore : AmountScore, asked)];
    }

    static bool Known(IReadOnlyDictionary<string, CurrencyRate> table, string code) => code == ExchangeQuery.Lira || table.ContainsKey(code);

    static LaunchResult Notice(string title, string subtitle) => new(ResultKind.Calculation, title, subtitle, "", BareScore);

    /// <summary>1 birim = kaç TL (satış). Birimi 100 olan dövizde (JPY) bölünür.</summary>
    static decimal LiraPerUnit(IReadOnlyDictionary<string, CurrencyRate> table, string code) =>
        code == ExchangeQuery.Lira ? 1 : table[code].Selling / table[code].Unit;

    static LaunchResult Row(IReadOnlyDictionary<string, CurrencyRate> table, ExchangeQuery q, int score, DateOnly? asked)
    {
        var amount = q.Amount ?? 1;
        var value = amount * LiraPerUnit(table, q.From!) / LiraPerUnit(table, q.To!);
        int decimals = q.Amount is null || q.Amount == 1 ? 4 : 2;
        var title = $"{Calculator.Format(amount)} {Label(q.From!)} = {Fixed(value, decimals, group: true)} {Label(q.To!)}";
        return new LaunchResult(ResultKind.Calculation, title, Subtitle(table, q, asked), Fixed(value, decimals, group: false), score, Badge: Symbol(q.From != ExchangeQuery.Lira ? q.From! : q.To!));
    }

    /// <summary>Satır ikonundaki para simgesi (hesap makinesi yerine); bilinmeyen dövizde kodun kendisi.</summary>
    static string Symbol(string code) => code switch { "USD" => "$", "EUR" => "€", "GBP" => "£", "JPY" => "¥", "TRY" => "₺", "CNY" => "¥", "RUB" => "₽", "INR" => "₹", "KRW" => "₩", _ => code };

    static string Label(string code) => code == ExchangeQuery.Lira ? Loc.T("TL") : code;

    static string Subtitle(IReadOnlyDictionary<string, CurrencyRate> table, ExchangeQuery q, DateOnly? asked)
    {
        var foreign = q.From != ExchangeQuery.Lira ? q.From! : q.To!;
        var rate = table[foreign];
        // "24.09 günü geçerli kur (TCMB 23.09 bülteni)": sorulan günün kuru + hangi bültenden geldiği. Yıl yalnızca bu yıldan farklıysa yazılır.
        // Döviz adı altyazıda YOK (başlıkta kod + simge var; "İNGİLİZ STERLİNİ" gibi uzun adlar seçili satıra sığmıyordu).
        static string D(DateOnly d) => Loc.ShortDate(d, d.Year != DateTime.Today.Year);
        // Hafta sonu/tatilde: "04.10 için 02.10 kuru (TCMB 01.10 bülteni)" (sorulan gün için hangi günün kuru geçerli)
        var lead = asked is { } a ? Loc.F("{0} için {1} kuru", D(a), D(rate.Date)) : Loc.F("{0} günü geçerli kur", D(rate.Date));
        var validity = rate.Bulletin is { } b ? Loc.F("{0} (TCMB {1} bülteni)", lead, D(b)) : lead;
        string text;
        if (q.From == ExchangeQuery.Lira || q.To == ExchangeQuery.Lira)
        {
            var sell = Fixed(rate.Selling / rate.Unit, 4, group: true);
            var buy = Fixed(rate.Buying / rate.Unit, 4, group: true);
            text = Loc.F("satış {0} · alış {1} · {2}", sell, buy, validity);
        }
        else
        {
            text = Loc.F("TL üzerinden çapraz satış kuru · {0}", validity);
        }
        return text;
    }

    /// <summary>Türkçe sayı: sabit ondalık, isteğe bağlı binlik noktası, ondalık virgülü. group=false: Excel'e yapıştırılabilir.</summary>
    static string Fixed(decimal value, int decimals, bool group) => Loc.Fixed(value, decimals, group); // şimdiki dilin ondalık/binlik ayıracı
}

/// <summary>Bir dövizin bir günlük kuru. Date geçerlilik günü, Bulletin bültenin yayın günü (biliniyorsa).</summary>
public sealed record CurrencyRate(string Code, string Name, int Unit, decimal Buying, decimal Selling, DateOnly Date, DateOnly? Bulletin);
