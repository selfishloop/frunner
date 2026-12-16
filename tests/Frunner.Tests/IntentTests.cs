using Frunner.Core.Intent;

namespace Frunner.Tests;

public sealed class IntentTests
{
    [Fact]
    public void Features_FoldTurkishLetters_AndNormalizeNumbers()
    {
        var f = IntentFeatures.Extract("Şartname 1.250,50 ₺ GÖNDER");
        Assert.Contains("w:sartname", f);
        Assert.Contains("w:gonder", f);
        Assert.Contains("w:#", f);            // 1.250,50 tek sayı
        Assert.DoesNotContain("w:250", f);
        Assert.Contains("f:cur", f);
        Assert.Contains("p5:sartn", f);       // sözcük başı: ek farklarına dayanıklılık
    }

    [Fact]
    public void Features_FlagMathOperatorsExtensionsAndAt()
    {
        Assert.Contains("f:op", IntentFeatures.Extract("12*8"));
        Assert.Contains("f:ext", IntentFeatures.Extract("rapor.pdf"));
        Assert.Contains("f:at", IntentFeatures.Extract("ahmet@firma"));
        Assert.Contains("f:onlynum", IntentFeatures.Extract("12 8 5"));
        Assert.Empty(IntentFeatures.Extract("   "));
    }

    static readonly IntentExample[] Tiny =
    [
        new("ahmetten gelen fatura maili", "mail"), new("zeynep mail attı", "mail"), new("fatura e-postası", "mail"), new("gelen kutusu teklif maili", "mail"),
        new("fatura pdf dosyası", "file"), new("sözleşme docx", "file"), new("rapor xlsx dosyası", "file"), new("teklif pdf", "file"),
        new("dolar kaç tl", "rate"), new("euro kuru", "rate"), new("100 dolar kaç lira", "rate"), new("sterlin kuru", "rate"),
    ];

    [Fact]
    public void Train_LearnsTinyDataset_AndRanksProbabilities()
    {
        var model = IntentTrainer.Train(Tiny, minDocFreq: 1);
        Assert.Equal(["file", "mail", "rate"], model.Labels);
        Assert.Equal("mail", model.Predict("ali fatura maili attı")[0].Label);
        Assert.Equal("file", model.Predict("bütçe xlsx dosyası")[0].Label);
        Assert.Equal("rate", model.Predict("euro kaç tl")[0].Label);
        var scores = model.Predict("dolar kuru");
        Assert.Equal(1.0, scores.Sum(s => s.Probability), 3);          // olasılıklar toplamı 1
        Assert.True(scores[0].Probability >= scores[1].Probability);   // azalan sırada
    }

    [Fact]
    public void SaveLoad_RoundTripsPredictionsExactly()
    {
        var model = IntentTrainer.Train(Tiny, minDocFreq: 1).WithTemperature(2.5f);
        using var ms = new MemoryStream();
        model.Save(ms);
        ms.Position = 0;
        var loaded = IntentModel.Load(ms);
        Assert.Equal(model.Labels, loaded.Labels);
        Assert.Equal(model.FeatureCount, loaded.FeatureCount);
        Assert.Equal(2.5f, loaded.Temperature);
        foreach (var text in new[] { "ahmetten fatura maili", "dolar kaç", "rapor pdf", "alakasız bir cümle" })
            Assert.Equal(model.Predict(text), loaded.Predict(text));
    }

    [Fact]
    public void Load_RejectsGarbage() =>
        Assert.Throws<InvalidDataException>(() => IntentModel.Load(new MemoryStream([1, 2, 3, 4, 5, 6])));

    [Fact]
    public void Predict_UnknownText_FallsBackToPriorWithoutThrowing()
    {
        var model = IntentTrainer.Train(Tiny, minDocFreq: 1);
        var scores = model.Predict("zzzz qqqq");
        Assert.Equal(3, scores.Count);
        Assert.Equal(1.0, scores.Sum(s => s.Probability), 3);
        Assert.Equal(3, model.Predict("").Count);
    }

    [Fact]
    public void FitTemperature_PicksValueThatDoesNotWorsenLogLoss()
    {
        var model = IntentTrainer.Train(Tiny, minDocFreq: 1);
        var fitted = IntentTrainer.FitTemperature(model, Tiny);
        double Loss(IntentModel m) => Tiny.Sum(e => -Math.Log(Math.Max(m.Predict(e.Text).First(s => s.Label == e.Label).Probability, 1e-6)));
        Assert.True(Loss(fitted) <= Loss(model) + 1e-9);
    }

    /// <summary>web ve chat modelde tek "other" sınıfı (yerel araç çalışmaz; ikisi arasındaki ayrım gereksiz).</summary>
    static string Merge(string label) => label is "web" or "chat" ? "other" : label;

    /// <summary>Depodaki eğitilmiş model (assets/intent) elle yazılmış altın kümede makul doğrulukta kalmalı: eğitim ya da özellik kodu bozulursa yakalar.</summary>
    [Fact]
    public void CommittedModel_StaysAccurateOnGoldSet()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CLAUDE.md"))) root = root.Parent;
        if (root is null) return;
        var modelPath = Path.Combine(root.FullName, "assets", "intent", "intent-model.bin");
        var goldPath = Path.Combine(root.FullName, "tools", "Frunner.IntentLab", "data", "gold.txt");
        if (!File.Exists(modelPath) || !File.Exists(goldPath)) return;

        using var fs = File.OpenRead(modelPath);
        var model = IntentModel.Load(fs);
        var gold = File.ReadAllLines(goldPath).Where(l => l.Length > 0 && l[0] != '#' && l.Contains('|'))
            .Select(l => (Label: Merge(l[..l.IndexOf('|')].Trim()), Text: l[(l.IndexOf('|') + 1)..].Trim())).ToList();
        Assert.True(gold.Count >= 100);
        int correct = gold.Count(g => model.Predict(g.Text)[0].Label == g.Label);
        Assert.True(correct >= gold.Count * 0.80, $"altın doğruluk {correct}/{gold.Count}");
        // güven eşiği (0,7) üstündeki cevaplar çok güvenilir olmalı
        var confident = gold.Select(g => (g.Label, Top: model.Predict(g.Text)[0])).Where(x => x.Top.Probability >= 0.7).ToList();
        Assert.True(confident.Count(x => x.Top.Label == x.Label) >= confident.Count * 0.93);
    }
}
