using Frunner.Launcher;
using Frunner.Launcher.Providers;
using Frunner.Plugins.Smart;

namespace Frunner.Tests;

public sealed class SmartNormalizerTests
{
    [Theory]
    [InlineData("ahmetten gelen maili bul", "ahmet")]
    [InlineData("ahmeten gelen son maili bul", "ahme")]                 // ek hatası: kök öneki yine "ahmet"le eşleşir
    [InlineData("mehmetle yazışmalarım", "mehmet")]
    [InlineData("faturaları göster", "fatura")]
    [InlineData("zeynepe attığım teklif maili", "zeynep teklif")]
    [InlineData("tedarikçiden gelen sipariş onayı", "tedarikci siparis onayi")]
    [InlineData("outlookta ihale", "ihale")]
    [InlineData("maill ahmet", "ahmet")]                                // "mail" hatalı yazım
    [InlineData("gleen mailer ayse", "ayse")]
    public void MailTerms_KeepContentWordsAndStemThem(string input, string expected) =>
        Assert.Equal(expected, MailTerms.Extract(input));

    [Theory]
    [InlineData("okunmamış mailler")]
    [InlineData("dün gelen mailler")]
    [InlineData("gelen kutusu")]
    [InlineData("")]
    public void MailTerms_ReturnsNullWhenNoContent(string input) => Assert.Null(MailTerms.Extract(input));

    [Theory]
    [InlineData("excel ac", "excel")]
    [InlineData("excell", "excell")]
    [InlineData("outlooku baslat", "outlooku")]
    [InlineData("hesap makinesini aç", "hesap makinesini")]
    [InlineData("hesap makinesi uygulamasını çalıştır", "hesap makinesi")]
    [InlineData("görev yöneticisini getir lütfen", "gorev yoneticisini")]
    [InlineData("aç", null)]
    public void AppNames_StripVerbsAndFillers(string input, string? expected) => Assert.Equal(expected, AppNames.Extract(input));

    [Theory]
    [InlineData("125 çarpı 8", "125*8")]
    [InlineData("1250 artı 340", "1250+340")]
    [InlineData("1000 bölü 8 kaç", "1000/8")]
    [InlineData("750 eksi 125", "750-125")]
    [InlineData("450 un yüzde 18 i", "450*18/100")]
    [InlineData("8 üzeri 3", "8^3")]
    [InlineData("3 kere 4", "3*4")]
    [InlineData("1.250,50 çarpı 3", "1.250,50*3")]
    public void CalcNormalizer_TurnsSpokenMathIntoExpressions(string input, string expected) =>
        Assert.Equal(expected, CalcNormalizer.Normalize(input));

    [Theory]
    [InlineData("12 8 5")]
    [InlineData("ahmetten gelen mail")]
    [InlineData("excel aç")]
    [InlineData("100 dolar kaç tl")]
    [InlineData("yüzde 18")]
    [InlineData("5 artı")]
    public void CalcNormalizer_RejectsNonMath(string input) => Assert.Null(CalcNormalizer.Normalize(input));
}

public sealed class SmartProviderTests : IDisposable
{
    sealed class Recorder(string name) : IResultProvider
    {
        public List<string> Calls { get; } = [];
        public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
        {
            Calls.Add(query);
            return Task.FromResult<IReadOnlyList<LaunchResult>>([new LaunchResult(ResultKind.Calculation, name + ":" + query, "", query, 1)]);
        }
    }

    readonly string _dir = Directory.CreateTempSubdirectory("frunner-smart-").FullName;
    readonly Recorder _rates = new("kur"), _mail = new("mail"), _calc = new("hesap");

    public SmartProviderTests()
    {
        foreach (var name in new[] { "Excel", "Hesap Makinesi", "Outlook", "Görev Yöneticisi", "Google Chrome" })
            File.WriteAllText(Path.Combine(_dir, name + ".lnk"), "");
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    SmartProvider Provider(bool enabled = true) =>
        new(new IntentRouter(), _rates, _mail, new AppCatalogProvider([_dir]), _calc, () => enabled);

    static Task<IReadOnlyList<LaunchResult>> Ask(SmartProvider p, string q) => p.QueryAsync(q, CancellationToken.None);

    [Fact]
    public async Task Rate_TypoSentenceIsFixedAndSentToRateProvider()
    {
        await Ask(Provider(), "dolr kaç tl bugn");
        Assert.Equal(["bugun usd"], _rates.Calls);
    }

    [Fact]
    public async Task Rate_AlreadyCleanQuery_IsLeftToTheNormalProvider()
    {
        await Ask(Provider(), "usd");
        Assert.Empty(_rates.Calls);   // normalleştirilmiş sorgu orijinalle aynı: tekrar sorulmaz
    }

    [Fact]
    public async Task Calc_SpokenMathIsEvaluatedViaCalcProvider()
    {
        await Ask(Provider(), "125 çarpı 8");
        Assert.Equal(["125*8"], _calc.Calls);
    }

    [Fact]
    public async Task Mail_TopIntentMail_SearchesWithContentTermsOnly()
    {
        await Ask(Provider(), "ahmetten gelen son fatura maili bul");
        Assert.Single(_mail.Calls);
        Assert.StartsWith("mail ", _mail.Calls[0]);
        Assert.Contains("ahmet", _mail.Calls[0]);
        Assert.DoesNotContain("gelen", _mail.Calls[0]);
        Assert.DoesNotContain("bul", _mail.Calls[0]);
    }

    [Theory]
    [InlineData("ayşeyi")]          // yalnızca ad: mail niyeti sözcüğü yok
    [InlineData("ahmet")]
    public async Task Mail_BareNameWithoutMailWord_DoesNotSearchMail(string query)
    {
        await Ask(Provider(), query);
        Assert.Empty(_mail.Calls);
    }

    [Fact]
    public async Task Mail_InfoRowsWithoutTarget_AreNotPassedThrough()
    {
        var info = new InfoMail();
        var provider = new SmartProvider(new IntentRouter(), _rates, info, new AppCatalogProvider([_dir]), _calc);
        var results = await provider.QueryAsync("ahmetten gelen mail", CancellationToken.None);
        Assert.Empty(results.Where(r => r.Kind == ResultKind.Mail));
    }

    sealed class InfoMail : IResultProvider
    {
        public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LaunchResult>>([new LaunchResult(ResultKind.Mail, "Eşleşen mail yok", "", "", 1)]);
    }

    [Fact]
    public async Task Mail_ExplicitPrefixQuery_IsNotHandledTwice()
    {
        await Ask(Provider(), "mail ahmet fatura");
        Assert.Empty(_mail.Calls);   // önekli sorguyu MailProvider zaten karşılıyor
    }

    [Theory]
    [InlineData("excell", "Excel")]
    [InlineData("outlok aç", "Outlook")]
    [InlineData("outlok", "Outlook")]      // sınıflandırıcı "outlook"u mail sayar; uygulama araması etikete bağlı değil
    [InlineData("hesap makinsi", "Hesap Makinesi")]
    [InlineData("hesapmakinesi aç", "Hesap Makinesi")]
    [InlineData("gorev yoneticsi", "Görev Yöneticisi")]
    [InlineData("chrmoe", "Google Chrome")]
    public async Task App_TypoNamesFindTheRightApp(string query, string expectedTitle)
    {
        var results = await Ask(Provider(), query);
        Assert.Contains(results, r => r.Kind == ResultKind.App && r.Title == expectedTitle);
    }

    [Fact]
    public async Task Disabled_DoesNothing()
    {
        Assert.Empty(await Ask(Provider(enabled: false), "dolr kaç tl"));
        Assert.Empty(_rates.Calls);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("   ")]
    [InlineData("bana bir şiir yaz")]
    public async Task ShortOrUnrelatedQueries_ProduceNothing(string query)
    {
        Assert.Empty(await Ask(Provider(), query));
        Assert.Empty(_rates.Calls); Assert.Empty(_mail.Calls); Assert.Empty(_calc.Calls);
    }
}

public sealed class FuzzyAppBestOnlyTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("frunner-fuzzy-").FullName;
    public FuzzyAppBestOnlyTests()
    {
        foreach (var name in new[] { "Notepad", "Sticky Notes", "Notlar" }) File.WriteAllText(Path.Combine(_dir, name + ".lnk"), "");
    }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public async Task FuzzySearch_ReturnsOnlyTheClosestMatches()
    {
        var apps = new AppCatalogProvider([_dir]);
        var results = await apps.QueryFuzzyAsync("notpad", CancellationToken.None);
        Assert.Contains(results, r => r.Title == "Notepad");              // 1 hata
        Assert.DoesNotContain(results, r => r.Title == "Sticky Notes");   // 2+ hata: elenir
    }
}
