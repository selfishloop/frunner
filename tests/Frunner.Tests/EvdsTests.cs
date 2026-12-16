using System.Globalization;
using System.Text;
using Frunner.Plugins.Exchange;

namespace Frunner.Tests;

/// <summary>EVDS'in gerçek davranışını taklit eder: geçerlilik günü başına kur, veri olmayan günlerde (hafta sonu) boş değerler.</summary>
sealed class FakeEvds
{
    // Gerçek EVDS verisinden: geçerlilik günü → (satış, alış). 26-27 Eylül hafta sonu: veri yok.
    static readonly Dictionary<string, Dictionary<DateOnly, (decimal Sell, decimal Buy)>> Data = new()
    {
        ["USD"] = new()
        {
            [new(2026, 9, 24)] = (48.6000m, 48.5100m), [new(2026, 9, 25)] = (48.7000m, 48.6120m),
            [new(2026, 9, 28)] = (48.8780m, 48.7901m), [new(2026, 9, 29)] = (48.9889m, 48.9008m),
            [new(2026, 9, 30)] = (49.0013m, 48.9131m), [new(2026, 10, 1)] = (49.0184m, 48.9303m),
        },
        ["EUR"] = new()
        {
            [new(2026, 9, 24)] = (54.8000m, 54.7000m), [new(2026, 9, 25)] = (54.9000m, 54.8000m),
            [new(2026, 9, 28)] = (55.1000m, 55.0000m), [new(2026, 9, 29)] = (55.3000m, 55.2000m),
            [new(2026, 9, 30)] = (55.5000m, 55.4000m), [new(2026, 10, 1)] = (55.6568m, 55.5567m),
        },
        ["GBP"] = new()
        {
            [new(2026, 9, 25)] = (64.5000m, 64.1000m), [new(2026, 9, 28)] = (64.7000m, 64.3000m),
            [new(2026, 9, 29)] = (64.9000m, 64.5000m), [new(2026, 9, 30)] = (65.0000m, 64.6000m), [new(2026, 10, 1)] = (65.1874m, 64.8493m),
        },
        ["JPY"] = new() // 100 yen için
        {
            [new(2026, 9, 25)] = (30.8821m, 30.6790m), [new(2026, 9, 30)] = (31.2000m, 30.9000m), [new(2026, 10, 1)] = (31.3013m, 31.0000m),
        },
    };

    public List<string> Urls { get; } = [];
    public Func<string, Exception?>? Fail { get; set; }
    public string? Override { get; set; }

    public Task<string> Get(string url, string key, CancellationToken ct)
    {
        lock (Urls) Urls.Add(url);
        if (Fail?.Invoke(url) is { } ex) throw ex;
        if (Override is not null) return Task.FromResult(Override);

        var query = url[(url.IndexOf("series=", StringComparison.Ordinal) + 7)..];
        var series = query[..query.IndexOf('&')].Split('-');
        var start = DateOnly.ParseExact(Param(url, "startDate"), "dd-MM-yyyy", CultureInfo.InvariantCulture);
        var end = DateOnly.ParseExact(Param(url, "endDate"), "dd-MM-yyyy", CultureInfo.InvariantCulture);

        var json = new StringBuilder("{\"items\":[");
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            if (d != start) json.Append(',');
            json.Append("{\"Tarih\":\"").Append(d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)).Append('"');
            foreach (var s in series)
            {
                var parts = s.Split('.'); // TP.DK.USD.S.YTL
                string code = parts[2], kind = parts[3];
                string? value = Data.TryGetValue(code, out var days) && days.TryGetValue(d, out var r)
                    ? (kind == "S" ? r.Sell : r.Buy).ToString(CultureInfo.InvariantCulture) : null;
                json.Append(",\"TP_DK_").Append(code).Append('_').Append(kind).Append("_YTL\":").Append(value is null ? "null" : $"\"{value}\"");
            }
            json.Append('}');
        }
        return Task.FromResult(json.Append("]}").ToString());
    }

    static string Param(string url, string name)
    {
        var i = url.IndexOf(name + "=", StringComparison.Ordinal) + name.Length + 1;
        var j = url.IndexOf('&', i);
        return url[i..(j < 0 ? url.Length : j)];
    }
}

public sealed class EvdsTests
{
    [Fact]
    public void Url_AsksSellAndBuyForEachCurrency_InOneRequest()
    {
        var url = EvdsClient.Url(["USD", "EUR"], new DateOnly(2026, 9, 19), new DateOnly(2026, 9, 29));
        Assert.Equal("https://evds3.tcmb.gov.tr/igmevdsms-dis/series=TP.DK.USD.S.YTL-TP.DK.USD.A.YTL-TP.DK.EUR.S.YTL-TP.DK.EUR.A.YTL&startDate=19-09-2026&endDate=29-09-2026&type=json", url);
    }

    [Fact]
    public async Task Get_ReturnsOnlyDaysWithData_Ascending()
    {
        var fake = new FakeEvds();
        var rows = await new EvdsClient(fake.Get).GetAsync("k", ["USD", "JPY", "XYZ"], new DateOnly(2026, 9, 24), new DateOnly(2026, 9, 29), CancellationToken.None);
        Assert.Equal([new DateOnly(2026, 9, 24), new DateOnly(2026, 9, 25), new DateOnly(2026, 9, 28), new DateOnly(2026, 9, 29)], rows["USD"].Select(r => r.Date));
        Assert.Equal(48.9889m, rows["USD"][^1].Selling);
        Assert.Equal(48.9008m, rows["USD"][^1].Buying);
        Assert.Equal([new DateOnly(2026, 9, 25)], rows["JPY"].Select(r => r.Date));
        Assert.False(rows.ContainsKey("XYZ")); // verisi olmayan döviz sözlükte yok
    }

    [Fact]
    public void Parse_AcceptsNumbersAndStrings()
    {
        var json = """{"items":[{"Tarih":"24-09-2026","TP_DK_EUR_S_YTL":55.1,"TP_DK_EUR_A_YTL":"55.0"}]}""";
        var rate = EvdsClient.Parse(json, ["EUR"])!["EUR"].Single();
        Assert.Equal((55.1m, 55.0m), (rate.Selling, rate.Buying));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>bakım</html>")]
    [InlineData("""{"hata":"seri yok"}""")]
    [InlineData("""{"items":"yok"}""")]
    public void Parse_UnexpectedContent_ReturnsNull(string json) => Assert.Null(EvdsClient.Parse(json, ["USD"]));

    [Theory]
    [InlineData("""{"items":[{"Tarih":"25-09-2026","TP_DK_USD_S_YTL":null}]}""")]
    [InlineData("""{"items":[{"Tarih":"bozuk","TP_DK_USD_S_YTL":"1"}]}""")]
    [InlineData("""{"items":[{"Tarih":"25-09-2026","TP_DK_USD_S_YTL":"0"}]}""")]
    public void Parse_RowsWithoutUsableRate_AreSkipped(string json) => Assert.Empty(EvdsClient.Parse(json, ["USD"])!);

    [Fact]
    public async Task Get_NonTableResponse_Throws() =>
        await Assert.ThrowsAsync<FormatException>(() => new EvdsClient((_, _, _) => Task.FromResult("<html/>")).GetAsync("k", ["USD"], new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 2), CancellationToken.None));

    [Fact]
    public void Currencies_KnowTurkishNamesAndUnits()
    {
        Assert.Equal("ABD DOLARI", Currencies.NameOf("USD"));
        Assert.Equal(100, Currencies.UnitOf("JPY"));
        Assert.Equal(1, Currencies.UnitOf("USD"));
        Assert.Equal("XYZ", Currencies.NameOf("XYZ"));
    }
}
