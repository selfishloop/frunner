using System.Text.RegularExpressions;
using Frunner.Core;
using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Tests;

/// <summary>Dil durumu süreç geneli: bu sınıf başka testlerle paralel çalışmaz ve işi bitince Türkçeye döner.</summary>
[CollectionDefinition("Loc", DisableParallelization = true)]
public sealed class LocCollection;

[Collection("Loc")]
public sealed partial class LocTests : IDisposable
{
    public LocTests() => Loc.Set("tr");
    public void Dispose() => Loc.Set("tr");

    static string? RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Frunner.slnx"))) return dir.FullName;
        return null;
    }

    [GeneratedRegex(@"Loc\.(?:T|F)\(""((?:[^""\\]|\\.)*)""")]
    private static partial Regex CodeKeys();

    [GeneratedRegex(@"\b(?:Text|Content|Header|OnContent|OffContent|PlaceholderText|ToolTipService\.ToolTip|AutomationProperties\.Name)=""([^""{]*[A-Za-zçğıöşüÇĞİÖŞÜ][^""]*)""")]
    private static partial Regex XamlKeys();

    static IEnumerable<(string Key, string File)> UsedKeys(string root)
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
            if (Path.GetFileName(file) is "Loc.cs" or "Loc.Strings.cs") continue; // açıklama örnekleri anahtar sayılmaz
            else foreach (Match m in CodeKeys().Matches(File.ReadAllText(file)))
                yield return (m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\"), file);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.xaml", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
            foreach (Match m in XamlKeys().Matches(File.ReadAllText(file)))
                yield return (System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), file);
    }

    [Fact]
    public void EveryKeyUsedInCodeAndXaml_HasAnEnglishTranslation()
    {
        var root = RepoRoot();
        if (root is null) return; // kaynak ağacı yok (paketlenmiş test): atla
        var missing = UsedKeys(root).Where(u => !Loc.EnglishTable.ContainsKey(u.Key) && !IntentionallySame(u.Key))
            .Select(u => $"{Path.GetFileName(u.File)}: \"{u.Key}\"").Distinct().ToList();
        Assert.True(missing.Count == 0, "Çevirisi eksik metinler (Loc.Strings.cs'e ekle):\n" + string.Join("\n", missing));
    }

    // Marka ve iki dilde aynı yazılan metinler sözlükte olmayabilir.
    static bool IntentionallySame(string key) => key is "Frunner" or "Outlook";

    [Fact]
    public void ManuallyPassedLabels_AreTranslated()
    {
        // Değişken olarak geçirilen etiketler (kod taramasında görünmez)
        foreach (var key in new[] { "Klasörü aç", "Seçili klasörler", "Kullanıcı klasörleri", "Aç", "Uygulama", "Sistem" })
            Assert.True(Loc.EnglishTable.ContainsKey(key), key);
    }

    [Fact]
    public void Placeholders_MatchBetweenTurkishAndEnglish()
    {
        var bad = Loc.EnglishTable.Where(p => Slots(p.Key) != Slots(p.Value)).Select(p => p.Key).ToList();
        Assert.True(bad.Count == 0, "{n} yer tutucuları uyuşmuyor:\n" + string.Join("\n", bad));
    }

    public static TheoryData<string> OtherLanguages => new(Loc.Languages.Select(l => l.Code).Where(c => c is not ("tr" or "en")));

    [Theory]
    [MemberData(nameof(OtherLanguages))]
    public void EveryLanguage_CoversAllTexts_WithTheSamePlaceholders(string code)
    {
        var table = Loc.Table(code);
        var bad = Loc.EnglishTable.Keys.Where(k => !table.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v) || Slots(k) != Slots(v)).ToList();
        Assert.True(bad.Count == 0, code + " eksik ya da {n} uyuşmuyor:\n" + string.Join("\n", bad));
        Assert.Equal(Loc.EnglishTable.Count, table.Count);
    }

    [Fact]
    public void OtherLanguages_TranslateFormatAndRetranslate()
    {
        Loc.Set("de");
        Assert.Equal("Öffnen", Loc.T("Aç"));
        Assert.Equal("24 Treffer", Loc.F("{0} sonuç", 24));
        Assert.Equal("1.234,5", Loc.Number(1234.5m));
        Assert.Equal("24.09.2026", Loc.ShortDate(new DateOnly(2026, 9, 24), true));
        Loc.Set("fr");
        Assert.Equal("1\u00A0234,5", Loc.Number(1234.5m));
        Assert.Equal("24/09/2026", Loc.ShortDate(new DateOnly(2026, 9, 24), true));
        Assert.Equal("Application", Loc.Retranslate("App"));   // saklı English başlık
        Assert.Equal("Application", Loc.Retranslate("Uygulama"));
        Loc.Set("tr");
        Assert.Equal("Uygulama", Loc.Retranslate("Application"));
    }

    static string Slots(string s) => string.Join(",", Regex.Matches(s, @"\{(\d+)\}").Select(m => m.Groups[1].Value).OrderBy(x => x));

    [Fact]
    public void EnglishValues_AreNotEmpty()
    {
        Assert.All(Loc.EnglishTable, p => Assert.False(string.IsNullOrWhiteSpace(p.Value), p.Key));
    }

    [Fact]
    public void Switching_ChangesTexts_AndRaisesChangedOncePerRealChange()
    {
        int changes = 0;
        void OnChanged() => changes++;
        Loc.Changed += OnChanged;
        try
        {
            Assert.Equal("Aç", Loc.T("Aç"));
            Loc.Set("en");
            Assert.Equal("Open", Loc.T("Aç"));
            Assert.Equal("On", Loc.T("Açık"));
            Assert.Equal("Light", Loc.T("Açık\u200B")); // tema adı farklı anlam
            Loc.Set("en");                              // aynı dil: olay yok
            Loc.Set("tr");
            Assert.Equal("Aç", Loc.T("Aç"));
            Assert.Equal(2, changes);
        }
        finally { Loc.Changed -= OnChanged; }
    }

    [Fact]
    public void UnknownText_StaysAsIs_InEnglish()
    {
        Loc.Set("en");
        Assert.Equal("kullanıcıya özel metin", Loc.T("kullanıcıya özel metin"));
    }

    [Fact]
    public void Format_UsesTranslatedTemplate()
    {
        Assert.Equal("24 sonuç", Loc.F("{0} sonuç", 24));
        Loc.Set("en");
        Assert.Equal("24 results", Loc.F("{0} sonuç", 24));
    }

    [Fact]
    public void Numbers_FollowTheLanguage()
    {
        Assert.Equal("1.234.567", Loc.Integer(1_234_567));
        Assert.Equal("-1.234,5", Loc.Number(-1234.5m));
        Assert.Equal("49,0348", Loc.Fixed(49.03484m, 4, group: true));
        Assert.Equal("1234,50", Loc.Fixed(1234.5m, 2, group: false));
        Loc.Set("en");
        Assert.Equal("1,234,567", Loc.Integer(1_234_567));
        Assert.Equal("-1,234.5", Loc.Number(-1234.5m));
        Assert.Equal("49.0348", Loc.Fixed(49.03484m, 4, group: true));
        Assert.Equal("1234.50", Loc.Fixed(1234.5m, 2, group: false));
    }

    [Fact]
    public void Dates_FollowTheLanguage()
    {
        var d = new DateOnly(2026, 9, 24);
        Assert.Equal("24.09", Loc.ShortDate(d, false));
        Assert.Equal("24.09.2026", Loc.ShortDate(d, true));
        Assert.Equal("24.09.2026 14:05", Loc.DateTimeText(new DateTime(2026, 9, 24, 14, 5, 0)));
        Loc.Set("en");
        Assert.Equal("Sep 24", Loc.ShortDate(d, false));
        Assert.Equal("Sep 24, 2026", Loc.ShortDate(d, true));
        Assert.Equal("2026-09-24 14:05", Loc.DateTimeText(new DateTime(2026, 9, 24, 14, 5, 0)));
    }

    [Fact]
    public void Retranslate_ConvertsStoredTextBetweenLanguages()
    {
        Loc.Set("en");
        Assert.Equal("App", Loc.Retranslate("Uygulama"));            // Türkçe yazılmış, şimdi English
        Assert.Equal("App · Hesap Makinesi", Loc.Retranslate("Uygulama · Hesap Makinesi"));
        Assert.Equal("C:\\Users\\x", Loc.Retranslate("C:\\Users\\x")); // yol: dokunulmaz
        Loc.Set("tr");
        Assert.Equal("Uygulama", Loc.Retranslate("App"));            // English yazılmış, şimdi Türkçe
    }

    [Fact]
    public void RegisteredPairs_AreRetranslated()
    {
        Loc.Register("Örnek Başlık", "Sample Title");
        Loc.Set("en");
        Assert.Equal("Sample Title", Loc.Retranslate("Örnek Başlık"));
        Loc.Set("tr");
        Assert.Equal("Örnek Başlık", Loc.Retranslate("Sample Title"));
    }

    [Fact]
    public void Calculator_UnderstandsEnglishNumberNotation_AndFormatsAccordingly()
    {
        Assert.True(Calculator.TryEvaluate("1.234,56*2", out var tr));
        Assert.Equal(2469.12m, tr);
        Assert.Equal("2.469,12", Calculator.Format(tr));
        Loc.Set("en");
        Assert.True(Calculator.TryEvaluate("1,234.56*2", out var en));
        Assert.Equal(2469.12m, en);
        Assert.Equal("2,469.12", Calculator.Format(en));
        Assert.True(Calculator.TryEvaluate("2.5*4", out var plain));
        Assert.Equal(10m, plain);
    }

    [Fact]
    public async Task Providers_ProduceTextInTheActiveLanguage()
    {
        Loc.Set("en");
        var calc = Assert.Single(await new CalculatorProvider().QueryAsync("100+20", CancellationToken.None));
        Assert.Equal("= 120", calc.Title);
        Assert.StartsWith("Add 20% VAT: 144", calc.Subtitle);

        var tool = Assert.Single(await new SystemToolsProvider().QueryAsync("ncpa", CancellationToken.None));
        Assert.Equal("Network Connections", tool.Title);                 // başlık English
        Assert.Equal("System · Ağ Bağlantıları", tool.Subtitle);         // altyazıda Türkçe adı
        Loc.Set("tr");
        tool = Assert.Single(await new SystemToolsProvider().QueryAsync("ncpa", CancellationToken.None));
        Assert.Equal("Ağ Bağlantıları", tool.Title);
        Assert.Equal("Sistem · Network Connections", tool.Subtitle);
    }

    [Theory]
    [InlineData("tr", "tr")]
    [InlineData("EN", "en")]
    [InlineData("ru", "ru")]
    [InlineData("auto", null)]    // test makinesinin dili belirsiz: desteklenen bir dil seçmeli
    [InlineData("klingon", null)] // bilinmeyen değer = otomatik
    public void Resolve_ReturnsASupportedLanguage(string setting, string? expected)
    {
        var code = Loc.Resolve(setting);
        Assert.Contains(code, Loc.Languages.Select(l => l.Code));
        if (expected is not null) Assert.Equal(expected, code);
    }
}
