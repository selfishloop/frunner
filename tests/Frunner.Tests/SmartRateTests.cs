using Frunner.Core;
using Frunner.Plugins.Smart;

namespace Frunner.Tests;

public sealed class SmartRateTests
{
    [Theory]
    [InlineData("dolr", "dolar", true)]
    [InlineData("doalr", "dolar", true)]       // yer değiştirme tek hata
    [InlineData("eurro", "euro", true)]
    [InlineData("sterln", "sterlin", true)]
    [InlineData("dolarr", "dolar", true)]
    [InlineData("usd", "eur", false)]          // 3 harf: tam eşleşme şart
    [InlineData("yen", "yem", false)]
    [InlineData("frank", "frang", true)]
    [InlineData("masa", "dolar", false)]
    public void Fuzzy_IsCloseRespectsLengthBudget(string token, string target, bool expected) =>
        Assert.Equal(expected, Fuzzy.IsClose(token, target));

    [Fact]
    public void Fuzzy_Closest_PicksSmallestDistance()
    {
        Assert.Equal("dolar", Fuzzy.Closest("dolr", ["euro", "dolar", "dolap"]));
        Assert.Null(Fuzzy.Closest("masa", ["euro", "dolar"]));
    }

    [Theory]
    [InlineData("dolar kaç tl", "usd")]
    [InlineData("dolr kaç tl bugn", "bugun usd")]
    [InlineData("100 euro kaç lira", "100 eur")]
    [InlineData("100 eurro kc lira", "100 eur")]
    [InlineData("sterlin kaç tl", "gbp")]
    [InlineData("sterln alış fiyatı", "gbp")]
    [InlineData("250 lirayı avroya çevir", "250 tl eur")]
    [InlineData("900 lirayı dolara çevir", "900 tl usd")]
    [InlineData("1000 sterlin tl", "1000 gbp")]
    [InlineData("dolar euro paritesi", "usd eur")]
    [InlineData("euro dolar çapraz kuru", "eur usd")]
    [InlineData("kanada doları kaç tl", "cad")]
    [InlineData("isviçre frangı kaç lira", "chf")]
    [InlineData("japon yeni kuru", "jpy")]
    [InlineData("1.250,50 dolar kaç lira", "1.250,50 usd")]
    [InlineData("375euro kac lira eder", "375 eur")]
    [InlineData("eurokaçtl", "eur")]
    [InlineData("dolarkaçtl", "usd")]
    [InlineData("dün euro kaç liraydı", "dun eur")]
    [InlineData("15 mayıs 2024 dolar kuru", "15 mayis 2024 usd")]
    [InlineData("euro kuru 23.03", "23.03 eur")]          // gün.ay tarihtir (ExchangeQuery 23 Mart olarak okur), tutar değil
    [InlineData("23.03 dolar kuru", "23.03 usd")]
    [InlineData("tcmb dolar satış", "usd")]
    [InlineData("merkez bankası euro kuru", "eur")]
    [InlineData("ruble kaç lira", "rub")]
    [InlineData("riyal kaç tl", "sar")]
    [InlineData("dirhem kuru", "aed")]
    [InlineData("100 usd tl", "100 usd")]
    [InlineData("eur try kuru", "eur")]
    public void Normalize_TurnsNaturalSentencesIntoProviderQueries(string input, string expected) =>
        Assert.Equal(expected, RateNormalizer.Normalize(input));

    [Theory]
    [InlineData("ahmetten gelen fatura maili")]
    [InlineData("excel aç")]
    [InlineData("sözleşme taslağı docx")]
    [InlineData("hava durumu istanbul")]
    [InlineData("bana bir şiir yaz")]
    [InlineData("125 çarpı 8")]
    [InlineData("tl")]                  // yalnızca TL: döviz yok
    [InlineData("kron kaç lira")]       // hangi kron belirsiz
    [InlineData("bitcoin kaç tl")]
    [InlineData("")]
    public void Normalize_RejectsSentencesThatAreNotRateQueries(string input) =>
        Assert.Null(RateNormalizer.Normalize(input));
}

public sealed class SmartRateCoverageTests
{
    static IEnumerable<(string Label, string Text)> AllLabeled()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CLAUDE.md"))) root = root.Parent;
        if (root is null) yield break;
        var dir = Path.Combine(root.FullName, "tools", "Frunner.IntentLab", "data");
        var files = Directory.GetFiles(Path.Combine(dir, "extra"), "*.txt").Append(Path.Combine(dir, "gold.txt")).Append(Path.Combine(dir, "gold-typo.txt"));
        foreach (var file in files)
            foreach (var line in File.ReadAllLines(file))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                int bar = line.IndexOf('|'), tab = line.LastIndexOf('\t');
                string label, text;
                if (bar > 0) (label, text) = (line[..bar], line[(bar + 1)..]);
                else if (tab > 0) (label, text) = (line[(tab + 1)..], line[..tab]);
                else continue;
                yield return (label.Trim(), text.Trim());
            }
    }

    /// <summary>Gerçek veri: kur etiketli cümlelerin çoğu çözülmeli; kur olmayanların neredeyse hiçbiri kur sorgusu sanılmamalı.</summary>
    [Fact]
    public void Normalizer_CoversRateSentences_AndRarelyFiresOnOthers()
    {
        var data = AllLabeled().ToList();
        if (data.Count < 1000) return;
        var rates = data.Where(d => d.Label == "rate").ToList();
        var others = data.Where(d => d.Label != "rate").ToList();
        int solved = rates.Count(d => RateNormalizer.Normalize(d.Text) is not null);
        var falsePositives = others.Where(d => RateNormalizer.Normalize(d.Text) is not null).ToList();
        double coverage = solved / (double)rates.Count;
        var unsolved = rates.Where(d => RateNormalizer.Normalize(d.Text) is null).Select(d => d.Text).Distinct().OrderBy(x => x.Length).ToList();
        var message = $"kapsama {solved}/{rates.Count} ({coverage:P1}); yanlış tetik {falsePositives.Count}/{others.Count}: UNSOLVED[" + string.Join(" | ", unsolved.Where((_, i) => i % 9 == 0).Take(60)) + "] FP[" +
                      string.Join(" | ", falsePositives.Take(12).Select(d => $"{d.Label}:{d.Text}")) + "]";
        Assert.True(coverage >= 0.84, message);   // kalan ~%15: ExchangeQuery'nin desteklemediği anlamlar (göreli tarih, ay+yıl, "iki yüz", baht/peso gibi TCMB dışı dövizler)
        Assert.True(falsePositives.Count <= 5, message);
    }
}
