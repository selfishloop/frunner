using Frunner.Launcher;
using Frunner.Plugins.Exchange;

namespace Frunner.Tests;

public sealed class ExchangeProviderTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("frunner-kur-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    sealed class Clock : TimeProvider // bugün = 30.09.2026 12:00
    {
        public DateTimeOffset Now = new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    (ExchangeRateProvider Provider, FakeEvds Fake, Clock Clock) Make(string? key = "anahtar", string? cache = null)
    {
        var fake = new FakeEvds();
        var clock = new Clock();
        return (new ExchangeRateProvider(new EvdsClient(fake.Get), () => key, cache, clock), fake, clock);
    }

    static Task<IReadOnlyList<LaunchResult>> Ask(ExchangeRateProvider p, string q) => p.QueryAsync(q, CancellationToken.None);

    // ---- güncel (tarihsiz) kur: en son yayınlanan

    [Fact]
    public async Task Bare_ShowsLatestPublished_WithBulletinDate()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        var r = Assert.Single(await Ask(p, "usd"));
        Assert.Equal(ResultKind.Calculation, r.Kind);
        Assert.Equal("1 USD = 49,0184 TL", r.Title);
        Assert.Equal("49,0184", r.Target);
        Assert.Contains("satış 49,0184", r.Subtitle);
        Assert.Contains("alış 48,9303", r.Subtitle);
        Assert.Matches(@"01.10(.2026)? günü geçerli kur .TCMB 30.09(.2026)? bülteni.", r.Subtitle);
        Assert.Equal(ExchangeRateProvider.BareScore, r.Score);
    }

    [Fact]
    public async Task Amount_ConvertsWithSellingRate_AndCopiesPlainNumber()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        var r = Assert.Single(await Ask(p, "100 usd"));
        Assert.Equal("100 USD = 4.901,84 TL", r.Title);
        Assert.Equal("4901,84", r.Target);
        Assert.Equal(ExchangeRateProvider.AmountScore, r.Score);
    }

    [Fact]
    public async Task Cross_GoesThroughTurkishLira()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        var r = Assert.Single(await Ask(p, "100 usd eur"));
        Assert.Equal("100 USD = 88,07 EUR", r.Title); // 100 · 49,0184 / 55,6568
        Assert.Contains("çapraz", r.Subtitle);
    }

    [Fact]
    public async Task LiraToForeign_Divides()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        Assert.Equal("4.901,84 TL = 100,00 USD", Assert.Single(await Ask(p, "4901,84 tl usd")).Title);
    }

    [Fact]
    public async Task UnitOf100_IsRespected()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        Assert.Equal("1 JPY = 0,3130 TL", Assert.Single(await Ask(p, "jpy")).Title); // 31,3013 / 100
    }

    [Fact]
    public async Task List_ShowsMainCurrencies_InOrder()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        var list = await Ask(p, "kur");
        Assert.Equal(["1 USD = 49,0184 TL", "1 EUR = 55,6568 TL", "1 GBP = 65,1874 TL"], list.Select(r => r.Title));
        Assert.Equal([5_000, 4_999, 4_998], list.Select(r => r.Score));
    }

    [Theory]
    [InlineData("excel")]
    [InlineData("100 abc")]      // tabloda olmayan kod
    [InlineData("100 xdr")]
    public async Task UnknownOrUnrelated_ReturnsNothing(string q)
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        Assert.Empty(await Ask(p, q));
    }

    [Fact]
    public async Task CurrentQueries_NeverTouchTheNetwork()
    {
        var (p, fake, _) = Make(); await p.WarmUpAsync();
        Assert.Single(fake.Urls); // açılışta tek toplu istek (tüm dövizler)
        Assert.Contains("TP.DK.USD.S.YTL", fake.Urls[0]);
        Assert.Contains("TP.DK.JPY.A.YTL", fake.Urls[0]);
        for (int i = 0; i < 5; i++) { await Ask(p, "usd"); await Ask(p, "100 eur"); await Ask(p, "kur"); }
        Assert.Single(fake.Urls);
    }

    // ---- tarihli sorgu: o gün GEÇERLİ kur

    [Fact]
    public async Task Dated_ShowsRateEffectiveThatDay_AndItsBulletin()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        var r = Assert.Single(await Ask(p, "29 eylül usd"));
        Assert.Equal("1 USD = 48,9889 TL", r.Title);
        Assert.Matches(@"29.09(.2026)? günü geçerli kur .TCMB 28.09(.2026)? bülteni.", r.Subtitle);
        Assert.DoesNotContain("hafta sonu", r.Subtitle);
    }

    [Fact]
    public async Task Dated_Today_IsEffectiveTodayNotLatest()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        var r = Assert.Single(await Ask(p, "30 eylül usd"));
        Assert.Equal("1 USD = 49,0013 TL", r.Title); // bugün geçerli (dünün bülteni); "usd" ise 49,0184 (yarından geçerli)
        Assert.Matches(@"TCMB 29.09(.2026)? bülteni", r.Subtitle);
    }

    [Fact]
    public async Task Dated_Weekend_FallsBackToLastBusinessDay_AndSaysSo()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        var r = Assert.Single(await Ask(p, "27 eylül usd"));
        Assert.Equal("1 USD = 48,7000 TL", r.Title);
        Assert.Matches(@"27.09(.2026)? için 25.09(.2026)? kuru .TCMB 24.09(.2026)? bülteni.", r.Subtitle);
    }

    [Fact]
    public async Task Dated_AmountAndCross()
    {
        var (p, fake, _) = Make(); await p.WarmUpAsync();
        Assert.Equal("100 USD = 4.898,89 TL", Assert.Single(await Ask(p, "100 usd 29 eylül")).Title);
        Assert.Equal("100 USD = 88,59 EUR", Assert.Single(await Ask(p, "100 usd eur 29 eylül")).Title); // 100 · 48,9889 / 55,3
        Assert.Contains(fake.Urls, u => u.Contains("TP.DK.EUR.S.YTL") && u.Contains("endDate=29-09-2026"));
    }

    [Fact]
    public async Task Dated_List_ShowsMainCurrenciesOfThatDay()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        var list = await Ask(p, "kur 29 eylül");
        Assert.Equal(["1 USD = 48,9889 TL", "1 EUR = 55,3000 TL", "1 GBP = 64,9000 TL"], list.Select(r => r.Title));
    }

    [Fact]
    public async Task Dated_SameDayAgain_IsServedFromMemory()
    {
        var (p, fake, _) = Make(); await p.WarmUpAsync();
        await Ask(p, "29 eylül usd");
        var after = fake.Urls.Count;
        await Ask(p, "100 usd 29 eylül");
        await Ask(p, "29 eylül usd");
        Assert.Equal(after, fake.Urls.Count);
    }

    [Fact]
    public async Task Dated_UnknownCurrency_SaysNoData()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        Assert.Contains("bulunamadı", Assert.Single(await Ask(p, "29 eylül xyz")).Title);
    }

    [Fact]
    public async Task Dated_FarBeforeAnyData_SaysNoData()
    {
        var (p, _, _) = Make(); await p.WarmUpAsync();
        Assert.Contains("bulunamadı", Assert.Single(await Ask(p, "5 ocak 2020 usd")).Title);
    }

    // ---- hata durumları

    [Fact]
    public async Task NoKey_SaysSo_AndNeverCallsNetwork()
    {
        var (p, fake, _) = Make(key: null); await p.WarmUpAsync();
        Assert.Contains("anahtarı yok", Assert.Single(await Ask(p, "usd")).Title);
        Assert.Contains("anahtarı yok", Assert.Single(await Ask(p, "29 eylül usd")).Title);
        Assert.Empty(fake.Urls);
    }

    [Fact]
    public async Task RejectedKey_ShowsNotice_OnDatedQuery()
    {
        var (p, fake, _) = Make(); fake.Fail = _ => new EvdsAuthException("403");
        await p.WarmUpAsync();
        Assert.Empty(await Ask(p, "usd")); // güncel tablo hiç inmedi
        Assert.Contains("kabul edilmedi", Assert.Single(await Ask(p, "29 eylül usd")).Title);
    }

    [Fact]
    public async Task NetworkDown_DatedQueryShowsNotice_NotAnException()
    {
        var (p, fake, _) = Make(); await p.WarmUpAsync();
        fake.Fail = _ => new HttpRequestException("ağ yok");
        Assert.Contains("ulaşılamadı", Assert.Single(await Ask(p, "28 eylül usd")).Title);
    }

    [Fact]
    public async Task UnexpectedResponse_DatedQueryShowsNotice()
    {
        var (p, fake, _) = Make(); await p.WarmUpAsync();
        fake.Override = "<html>bakım</html>";
        Assert.Contains("beklenmeyen", Assert.Single(await Ask(p, "28 eylül usd")).Title);
    }

    [Fact]
    public async Task Cancelled_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        var client = new EvdsClient((_, _, ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith<string>(_ => "", ct));
        var p = new ExchangeRateProvider(client, () => "k", null, new Clock());
        var task = p.QueryAsync("29 eylül usd", cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    // ---- yenileme

    [Fact]
    public async Task Stale_RefreshesInBackground_FreshDoesNot()
    {
        var (p, fake, clock) = Make(); await p.WarmUpAsync();
        Assert.Single(fake.Urls);
        clock.Now = clock.Now.AddMinutes(10);
        await p.RefreshAsync();
        Assert.Single(fake.Urls);          // taze
        clock.Now = clock.Now.AddMinutes(40);
        await p.RefreshAsync();
        Assert.Equal(2, fake.Urls.Count);  // bayat: yeniden indirir
    }

    [Fact]
    public async Task FailedRefresh_IsNotRetriedEveryKeystroke_AndKeepsOldRates()
    {
        var (p, fake, clock) = Make(); await p.WarmUpAsync();
        clock.Now = clock.Now.AddHours(1);
        fake.Fail = _ => new HttpRequestException("ağ yok");
        await p.RefreshAsync();
        Assert.Equal(2, fake.Urls.Count);
        for (int i = 0; i < 5; i++) await p.RefreshAsync();
        Assert.Equal(2, fake.Urls.Count);  // geri çekilme süresi içinde
        Assert.Equal("1 USD = 49,0184 TL", Assert.Single(await Ask(p, "usd")).Title); // eski tablo duruyor
        clock.Now = clock.Now.AddMinutes(6);
        await p.RefreshAsync();
        Assert.Equal(3, fake.Urls.Count);
    }

    [Fact]
    public async Task GarbageDownload_IsIgnored_AndKeepsOldRates()
    {
        var (p, fake, clock) = Make(); await p.WarmUpAsync();
        clock.Now = clock.Now.AddHours(1);
        fake.Override = "<html>bakım</html>";
        await p.RefreshAsync();
        Assert.Equal("1 USD = 49,0184 TL", Assert.Single(await Ask(p, "usd")).Title);
    }

    [Fact]
    public async Task DiskCache_ServesRatesWhenOfflineAtStartup()
    {
        var cache = Path.Combine(_dir, "tcmb-kur.json");
        var (first, _, _) = Make(cache: cache); await first.WarmUpAsync();
        Assert.True(File.Exists(cache));

        var (offline, fake, _) = Make(cache: cache); fake.Fail = _ => new HttpRequestException("ağ yok");
        await offline.WarmUpAsync();
        var r = Assert.Single(await Ask(offline, "usd"));
        Assert.Equal("1 USD = 49,0184 TL", r.Title);
        Assert.Matches(@"TCMB 30.09(.2026)? bülteni", r.Subtitle); // tarihler diskten de geliyor
    }
}
