using System.Globalization;
using System.Text.Json;

namespace Frunner.Plugins.Exchange;

/// <summary>EVDS anahtarı reddedildi (401/403).</summary>
public sealed class EvdsAuthException(string message) : Exception(message);

/// <summary>
/// EVDS'te bir döviz için tek satır. Date GEÇERLİLİK günüdür: TCMB bülteni her iş günü 15:30'da yayınlar ve sonraki iş gününden
/// itibaren geçerlidir (EVDS 29.09 satırı = 28.09 bülteni). Kurlar dövizin kendi biriminedir (JPY için 100).
/// </summary>
public sealed record EvdsRate(DateOnly Date, decimal Buying, decimal Selling);

/// <summary>
/// TCMB EVDS web servisi (evds3.tcmb.gov.tr, anahtar "key" başlığında). Tek istekte birçok dövizin alış/satış kurunu tarih
/// aralığıyla getirir. Seriler: TP.DK.{KOD}.S.YTL (satış), TP.DK.{KOD}.A.YTL (alış); yanıt sütunları noktası alt çizgiye
/// çevrilmiş adlarla gelir, veri olmayan günlerde (hafta sonu, tatil) değerler boştur.
/// </summary>
public sealed class EvdsClient(Func<string, string, CancellationToken, Task<string>> get)
{
    const string Base = "https://evds3.tcmb.gov.tr/igmevdsms-dis/";

    /// <summary>
    /// Gerçek HTTP: anahtar başlıkta; 401/403 → EvdsAuthException. Yalnızca IPv4 çözümlenir: evds3.tcmb.gov.tr'nin AAAA (IPv6)
    /// DNS sorgusu ~12 sn sürüyor (8.8.8.8 üzerinden de), .NET hem A hem AAAA'yı bekleyince her istek 12 sn oluyordu; IPv4'e
    /// zorlanınca ~0,15 sn. (curl ilk gelen cevapla devam ettiği için etkilenmez.)
    /// </summary>
    public static Func<string, string, CancellationToken, Task<string>> DefaultGet { get; } = static async (url, key, ct) =>
    {
        using var handler = new SocketsHttpHandler { ConnectCallback = ConnectIPv4Async };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("key", key);
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            throw new EvdsAuthException("EVDS anahtarı kabul edilmedi");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    };

    static async ValueTask<Stream> ConnectIPv4Async(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var addresses = await System.Net.Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, System.Net.Sockets.AddressFamily.InterNetwork, ct);
        var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
            return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public static string Url(IEnumerable<string> codes, DateOnly start, DateOnly end)
    {
        var series = string.Join('-', codes.Select(c => $"TP.DK.{c}.S.YTL-TP.DK.{c}.A.YTL"));
        return $"{Base}series={series}&startDate={start.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}&endDate={end.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}&type=json";
    }

    /// <summary>Döviz → tarihe göre artan, yalnızca verisi olan günler. İstenen ama hiç verisi olmayan döviz sözlükte yoktur.</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<EvdsRate>>> GetAsync(
        string key, IReadOnlyList<string> codes, DateOnly start, DateOnly end, CancellationToken ct)
    {
        var json = await get(Url(codes, start, end), key, ct);
        return Parse(json, codes) ?? throw new FormatException("EVDS yanıtı kur tablosu değil");
    }

    /// <summary>Beklenmeyen içerikte (bakım sayfası, bozuk JSON) null.</summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<EvdsRate>>? Parse(string json, IEnumerable<string> codes)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array) return null;

            var result = new Dictionary<string, List<EvdsRate>>(StringComparer.Ordinal);
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("Tarih", out var d)
                    || !DateOnly.TryParseExact(d.GetString(), "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
                foreach (var code in codes)
                {
                    if (!TryNumber(item, $"TP_DK_{code}_S_YTL", out var selling) || selling <= 0) continue; // tatil / veri yok
                    TryNumber(item, $"TP_DK_{code}_A_YTL", out var buying);
                    if (!result.TryGetValue(code, out var list)) result[code] = list = [];
                    list.Add(new EvdsRate(day, buying, selling));
                }
            }
            foreach (var list in result.Values) list.Sort((a, b) => a.Date.CompareTo(b.Date));
            return result.ToDictionary(p => p.Key, p => (IReadOnlyList<EvdsRate>)p.Value, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static bool TryNumber(JsonElement item, string name, out decimal value)
    {
        value = 0;
        if (!item.TryGetProperty(name, out var p)) return false;
        return p.ValueKind switch
        {
            JsonValueKind.String => decimal.TryParse(p.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value),
            JsonValueKind.Number => p.TryGetDecimal(out value),
            _ => false,
        };
    }
}
