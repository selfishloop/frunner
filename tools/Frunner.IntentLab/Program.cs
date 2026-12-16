using System.Text;
using Frunner.Core.Intent;
using Frunner.IntentLab;

// Frunner sınıflandırıcı laboratuvarı: sentetik veri üretir, modeli EĞİTİR, hem sentetik sınamada hem elle yazılmış altın kümede ölçer,
// modeli dosyaya yazar. Hazır kütüphane yok; eğitim ve çıkarım Frunner.Core/Intent içinde.
//
// Kullanım:  dotnet run --project tools/Frunner.IntentLab -- [--out assets/intent/intent-model.bin] [--seed 1] [--per 700]

Console.OutputEncoding = Encoding.UTF8;
string root = FindRoot();
string outPath = Path.Combine(root, "assets", "intent", "intent-model.bin");
int seed = 1, per = 700;
bool mergeOther = true; // web ve chat tek "other" sınıfı: ikisinde de yerel araç çalışmaz, aralarındaki karışıklık önemsiz
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--out" && i + 1 < args.Length) outPath = Path.GetFullPath(args[++i]);
    else if (args[i] == "--seed" && i + 1 < args.Length) int.TryParse(args[++i], out seed);
    else if (args[i] == "--per" && i + 1 < args.Length) int.TryParse(args[++i], out per);
    else if (args[i] == "--keep-web-chat") mergeOther = false;
}

var (train, dev, test) = Generator.Generate(seed, per);
var gold = LoadGold(Path.Combine(root, "tools", "Frunner.IntentLab", "data", "gold.txt"));
var goldTypo = LoadGold(Path.Combine(root, "tools", "Frunner.IntentLab", "data", "gold-typo.txt"));
if (mergeOther)
{
    train = Remap(train); dev = Remap(dev); test = Remap(test); gold = Remap(gold); goldTypo = Remap(goldTypo);
}
var heldOut = gold.Concat(goldTypo).ToList(); // eğitimde ASLA kullanılmaz
Console.WriteLine($"Veri: eğitim {train.Count}, doğrulama {dev.Count}, sentetik sınama {test.Count}, altın {gold.Count}, altın-yazım-hatalı {goldTypo.Count}");

// önceki modelin yazım hatalı sınamadaki durumu (karşılaştırma için), dosya yeniden yazılmadan ÖNCE
if (File.Exists(outPath))
{
    try { using var old = File.OpenRead(outPath); Evaluate.Summary("ÖNCEKİ MODEL (kaydedilmiş dosya) → yazım hatalı altın", IntentModel.Load(old), goldTypo); }
    catch (Exception ex) when (ex is IOException or InvalidDataException) { }
}

// Ek veri iki gruba ayrılır: bizim yazdığımız (claude-*.txt) ve DIŞ yazarlardan gelen (dis-*.txt: ChatGPT, Gemini...).
string extraDir = Path.Combine(root, "tools", "Frunner.IntentLab", "data", "extra");
var seen = new HashSet<string>();
var own = LoadExtra(extraDir, heldOut, external: false, seen);
var external = LoadExtra(extraDir, heldOut, external: true, seen);
Console.WriteLine($"Ek veri: bizim {own.Count}, dış yazar {external.Count}");

if (mergeOther) { own = Remap(own); external = Remap(external); }
var rng = new Random(seed);
var ownShuffled = own.OrderBy(_ => rng.Next()).ToList();
int ownDev = ownShuffled.Count / 10;

// 1) BAĞIMSIZ ÖLÇÜ: yalnızca bizim veriyle (sentetik + claude) eğit; dış yazarların cümlelerinde sına. Gerçek genelleme sayısı budur.
if (external.Count > 0)
{
    var probeTrain = train.Concat(ownShuffled.Skip(ownDev)).ToList();
    var probeDev = dev.Concat(ownShuffled.Take(ownDev)).ToList();
    var probe = IntentTrainer.FitTemperature(IntentTrainer.Train(probeTrain), probeDev);
    Evaluate.Summary("BAĞIMSIZ ÖLÇÜ: yalnızca bizim veriyle eğitildi → dış yazarlar sınanıyor", probe, external);
}

// 2) NİHAİ MODEL: dış verinin %80'i de eğitime girer, %20'si sınama için ayrılır (hash ile sabit bölünür).
var externalTest = external.Where(e => Bucket(e.Text) == 0).ToList();
var externalTrain = external.Where(e => Bucket(e.Text) != 0).ToList();
int extDev = externalTrain.Count / 12;
var finalTrain = train.Concat(ownShuffled.Skip(ownDev)).Concat(externalTrain.Skip(extDev)).ToList();
var finalDev = dev.Concat(ownShuffled.Take(ownDev)).Concat(externalTrain.Take(extDev)).ToList();

int typoVariants = 1; for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--typo-variants") int.TryParse(args[i + 1], out typoVariants);
int Variants(string label) => label is "rate" or "mail" or "app" ? typoVariants : (typoVariants > 0 ? 1 : 0); // her etikete en az bir hatalı kopya: "hata = araç" yanlış ipucu oluşmasın
var typoRng = new Random(seed + 7);
var typoCopies = Typos.Augment(finalTrain, typoRng, Variants);
Console.WriteLine($"Otomatik yazım hatası: {typoCopies.Count} hatalı kopya üretildi" + (typoCopies.Count > 0 ? $" (örnek: \"{typoCopies[typoRng.Next(typoCopies.Count)].Text}\")" : ""));
var noTypoModel = IntentTrainer.FitTemperature(IntentTrainer.Train(finalTrain), finalDev);
Evaluate.Summary("OTOMATİK HATA ÜRETİMİ OLMADAN (yalnızca elle yazılmış hatalı cümleler) → yazım hatalı altın", noTypoModel, goldTypo);
finalTrain = finalTrain.Concat(typoCopies).ToList();

var sw = System.Diagnostics.Stopwatch.StartNew();
var model = IntentTrainer.Train(finalTrain);
model = IntentTrainer.FitTemperature(model, finalDev);
Console.WriteLine();
Console.WriteLine($"NİHAİ MODEL: eğitim {finalTrain.Count} cümle · {sw.ElapsedMilliseconds} ms · özellik {model.FeatureCount:N0} · sıcaklık {model.Temperature:F1}");

Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
using (var fs = File.Create(outPath)) model.Save(fs);
Console.WriteLine($"Model: {outPath} ({new FileInfo(outPath).Length / 1024:N0} KB)");

// Dayanıklılık: dış yazar sınamasını rastgele yazım hatalarıyla bozup (yeni tohum, eğitimde görülmeyen hatalar) iki modeli karşılaştır
var noisyRng = new Random(seed + 99);
var noisyTest = externalTest.Concat(gold).Select(e => new IntentExample(Typos.Corrupt(e.Text, noisyRng), e.Label)).Where((e, i) => true).ToList();
Evaluate.Summary("HATASIZ MODEL → rastgele yazım hatalı dış+altın sınama", noTypoModel, noisyTest);
Evaluate.Summary("NİHAİ MODEL (hata üretimiyle) → aynı bozulmuş sınama", model, noisyTest);

var timer = System.Diagnostics.Stopwatch.StartNew();
Evaluate.Report("Sentetik sınama (eğitimde görülmeyen şablon ve sözcükler)", model, test);
Evaluate.Report("ALTIN küme (bizim elle yazdığımız)", model, gold);
Evaluate.Report("YAZIM HATALI altın küme (elle yazılmış, eğitimde yok)", model, goldTypo);
if (externalTest.Count > 0) Evaluate.Report($"DIŞ YAZAR sınama (ayrılmış %20, eğitimde YOK)", model, externalTest);
timer.Restart();
for (int i = 0; i < 2000; i++) model.Predict("ahmetten gelen fatura maili");
Console.WriteLine($"Tahmin süresi: {timer.Elapsed.TotalMilliseconds / 2000:F3} ms / cümle");
return 0;

static string FindRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CLAUDE.md"))) dir = dir.Parent;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}

static List<IntentExample> LoadGold(string path)
{
    var list = new List<IntentExample>();
    foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
    {
        if (line.Length == 0 || line[0] == '#') continue;
        int bar = line.IndexOf('|');
        if (bar > 0) list.Add(new IntentExample(line[(bar + 1)..].Trim(), line[..bar].Trim()));
    }
    return list;
}

static List<IntentExample> LoadExtra(string dir, IReadOnlyList<IntentExample> gold, bool external, HashSet<string> seen)
{
    var result = new List<IntentExample>();
    if (!Directory.Exists(dir)) return result;
    var labels = new HashSet<string>(["file", "mail", "rate", "calc", "app", "web", "chat"]);
    var goldTexts = gold.Select(g => Normalize(g.Text)).ToHashSet();
    int skipped = 0, capped = 0;
    foreach (var path in Directory.GetFiles(dir, "*.txt").OrderBy(p => p))
    {
        bool isExternal = Path.GetFileName(path).StartsWith("dis-", StringComparison.OrdinalIgnoreCase);
        if (isExternal != external) continue;
        var fromFile = new List<IntentExample>();
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            string label, text;
            int bar = line.IndexOf('|');
            int tab = line.LastIndexOf('\t');
            if (bar > 0) { label = line[..bar]; text = line[(bar + 1)..]; }          // etiket|cümle
            else if (tab > 0) { text = line[..tab]; label = line[(tab + 1)..]; }     // cümle<TAB>etiket (bazı yapay zekalar ters verir)
            else { skipped++; continue; }
            label = label.Trim().ToLowerInvariant();
            text = text.Trim();
            var key = Normalize(text);
            if (!labels.Contains(label) || text.Length < 2 || goldTexts.Contains(key) || !seen.Add(label + "|" + key)) { skipped++; continue; }
            fromFile.Add(new IntentExample(text, label));
        }
        // Tek kaynağın tek bir etiketi ezmesini önle: dosya başına etiket başına en fazla Limits.MaxPerLabelPerFile satır (sabit hash sırasıyla seçilir)
        foreach (var group in fromFile.GroupBy(e => e.Label))
        {
            var kept = group.Count() <= Limits.MaxPerLabelPerFile ? group.ToList() : group.OrderBy(e => Bucket32(e.Text)).Take(Limits.MaxPerLabelPerFile).ToList();
            capped += group.Count() - kept.Count;
            result.AddRange(kept);
        }
    }
    if (skipped > 0) Console.WriteLine($"Ek veri ({(external ? "dış" : "bizim")}): {skipped} satır atlandı (biçim hatası, bilinmeyen etiket, kopya ya da altın kümede var).");
    if (capped > 0) Console.WriteLine($"Ek veri ({(external ? "dış" : "bizim")}): {capped} satır dosya başına etiket başına {Limits.MaxPerLabelPerFile} sınırı yüzünden alınmadı.");
    return result;
}

static string Normalize(string text) => Frunner.Core.TurkishText.Fold(text.Trim());

/// <summary>Cümleyi sabit biçimde 5 gruba böler (FNV-1a): 0 numaralı grup sınama için ayrılır; çalıştırmadan çalıştırmaya aynıdır.</summary>
static int Bucket(string text)
{
    uint h = 2166136261;
    foreach (var c in Normalize(text)) h = (h ^ c) * 16777619;
    return (int)(h % 5);
}

static List<IntentExample> Remap(List<IntentExample> list) =>
    list.Select(e => e.Label is "web" or "chat" ? e with { Label = "other" } : e).ToList();


static uint Bucket32(string text)
{
    uint h = 2166136261;
    foreach (var c in Normalize(text)) h = (h ^ c) * 16777619;
    return h;
}

static class Limits { public const int MaxPerLabelPerFile = 300; }
