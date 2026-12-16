using System.Diagnostics;
using System.Runtime.InteropServices;

// Frunner Outlook denemesi — SALT OKUNUR: mail göndermez, silmez, değiştirmez; hiçbir yere bağlanmaz, dosya yazmaz.
// Amaç: klasik Outlook'a bağlanılabiliyor mu, kaç mail var, saniyede kaç satır okunuyor (mail indeksi yapılabilir mi).
// Yalnızca sayılar yazdırır. Mail konusu/gönderen bilgisi ancak --samples verilirse, yalnızca bu ekrana yazılır.
//
// Kullanım:  frunner-outlook-probe.exe [--max 50000] [--seconds 90] [--samples]

Console.OutputEncoding = System.Text.Encoding.UTF8;

// Çift tıklayınca pencere kapanıp çıktı kaybolmasın: her şey exe'nin yanındaki dosyaya da yazılır, sonda Enter beklenir.
string logPath = Path.Combine(AppContext.BaseDirectory, "frunner-outlook-sonuc.txt");
StreamWriter? logFile = null;
try { logFile = new StreamWriter(logPath, false, new System.Text.UTF8Encoding(true)) { AutoFlush = true }; }
catch (Exception) { try { logPath = Path.Combine(Path.GetTempPath(), "frunner-outlook-sonuc.txt"); logFile = new StreamWriter(logPath, false, new System.Text.UTF8Encoding(true)) { AutoFlush = true }; } catch (Exception) { } }
if (logFile is not null) Console.SetOut(new Tee(Console.Out, logFile));

AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    Console.WriteLine();
    Console.WriteLine("BEKLENMEYEN HATA: " + e.ExceptionObject);
    Done(2);
};

static int Done(int code)
{
    Console.WriteLine();
    Console.WriteLine($"Çıktı şu dosyaya da yazıldı: {Path.Combine(AppContext.BaseDirectory, "frunner-outlook-sonuc.txt")} (yazılamadıysa Temp klasörüne)");
    if (!Console.IsInputRedirected) { Console.WriteLine("Kapatmak için Enter'a bas…"); Console.ReadLine(); }
    return code;
}

int maxRows = 50_000, maxSeconds = 90;
bool samples = false;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--max" && i + 1 < args.Length) int.TryParse(args[++i], out maxRows);
    else if (args[i] == "--seconds" && i + 1 < args.Length) int.TryParse(args[++i], out maxSeconds);
    else if (args[i] == "--samples") samples = true;
}

Console.WriteLine("=== Frunner Outlook denemesi (salt okunur) ===");
Console.WriteLine($"Tarih: {DateTime.Now:yyyy-MM-dd HH:mm} · İşletim sistemi: {Environment.OSVersion.Version}");
Console.WriteLine($"Outlook zaten açık mıydı: {(Process.GetProcessesByName("OUTLOOK").Length > 0 ? "evet" : "hayır")}");
if (Process.GetProcessesByName("olk").Length > 0) Console.WriteLine("Not: YENİ Outlook (olk.exe) de çalışıyor; klasik Outlook ayrı açılır.");

var type = Type.GetTypeFromProgID("Outlook.Application");
if (type is null)
{
    Console.WriteLine("SONUÇ: Klasik Outlook bulunamadı (Outlook.Application kayıtlı değil). Yeni Outlook'ta bu yöntem çalışmaz.");
    return Done(1);
}

dynamic app;
var connect = Stopwatch.StartNew();
try
{
    app = Activator.CreateInstance(type)!;
}
catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
{
    Console.WriteLine($"SONUÇ: Outlook'a bağlanılamadı: {ex.Message}");
    Console.WriteLine("Olası sebepler: güvenlik yazılımı/politika engeli, Outlook farklı yetkiyle açık (yönetici/normal), bozuk kurulum.");
    return Done(1);
}
Console.WriteLine($"Bağlantı: başarılı ({connect.ElapsedMilliseconds} ms)");
Console.WriteLine($"Outlook sürümü: {Safe(() => (string)app.Version)}");

dynamic ns = app.GetNamespace("MAPI");
long totalRows = 0, totalFolders = 0, estimatedTotal = 0;
bool stoppedEarly = false;
var overall = Stopwatch.StartNew();

int storeNo = 0;
foreach (dynamic store in ns.Stores)
{
    storeNo++;
    // Hesap adı/adres YAZDIRILMAZ (gizlilik): yalnızca tür ve dosya boyutu.
    string kind = Safe(() => (int)store.ExchangeStoreType) switch { 0 => "Exchange birincil", 1 => "Exchange paylaşılan", 2 => "Genel klasör", 3 => "Exchange dışı (IMAP/POP/PST)", _ => "bilinmiyor" };
    string path = Safe(() => (string)store.FilePath) ?? "";
    string size = "?";
    if (!string.IsNullOrEmpty(path) && File.Exists(path)) size = $"{new FileInfo(path).Length / (1024 * 1024)} MB ({Path.GetExtension(path).ToLowerInvariant()})";
    Console.WriteLine();
    Console.WriteLine($"--- Depo {storeNo}: {kind} · veri dosyası: {size}");

    long storeRows = 0, storeEstimate = 0;
    int folders = 0;
    var storeTimer = Stopwatch.StartNew();
    try
    {
        Walk(store.GetRootFolder());
    }
    catch (COMException ex)
    {
        Console.WriteLine($"  Depo okunamadı: {ex.Message}");
    }
    Console.WriteLine($"  Posta klasörü: {folders} · tahmini mail: {storeEstimate:N0} · okunan satır: {storeRows:N0} · süre: {storeTimer.Elapsed.TotalSeconds:F1} sn"
        + (storeTimer.Elapsed.TotalSeconds > 0.5 ? $" · hız: {storeRows / storeTimer.Elapsed.TotalSeconds:N0} satır/sn" : ""));
    totalRows += storeRows; totalFolders += folders; estimatedTotal += storeEstimate;

    void Walk(dynamic folder)
    {
        if (stoppedEarly) return;
        int itemType = Safe(() => (int)folder.DefaultItemType, -1); // 0 = posta
        if (itemType == 0)
        {
            folders++;
            ReadFolder(folder);
        }
        foreach (dynamic sub in folder.Folders)
            Walk(sub);
    }

    void ReadFolder(dynamic folder)
    {
        try
        {
            dynamic table = folder.GetTable();
            long count = Safe(() => (long)table.GetRowCount(), -1);
            if (count >= 0) storeEstimate += count;

            table.Columns.RemoveAll();
            string[] wanted =
            [
                "EntryID",
                "urn:schemas:httpmail:subject",
                "urn:schemas:httpmail:datereceived",
                "urn:schemas:httpmail:fromname",
                "urn:schemas:httpmail:textdescription", // gövdenin ilk bölümü
            ];
            foreach (var column in wanted) { try { table.Columns.Add(column); } catch (COMException) { } }

            while (!table.EndOfTable)
            {
                if (totalRows + storeRows >= maxRows || overall.Elapsed.TotalSeconds >= maxSeconds) { stoppedEarly = true; return; }
                object[,]? block = table.GetArray(500);
                if (block is null) break;
                int rows = block.GetLength(0);
                storeRows += rows;
                if (samples && storeNo == 1 && sampleShown < 5 && rows > 0)
                {
                    int cols = block.GetLength(1);
                    int lo = block.GetLowerBound(0), colLo = block.GetLowerBound(1);
                    Console.WriteLine($"  [örnek] {block[lo, colLo + Math.Min(1, cols - 1)]} | {block[lo, colLo + Math.Min(3, cols - 1)]} | {block[lo, colLo + Math.Min(2, cols - 1)]}");
                    sampleShown++;
                }
            }
        }
        catch (COMException ex)
        {
            Console.WriteLine($"  Klasör atlandı: {ex.Message}");
        }
    }
}

Console.WriteLine();
Console.WriteLine("=== ÖZET ===");
Console.WriteLine($"Posta klasörü: {totalFolders:N0} · tahmini toplam mail: {estimatedTotal:N0}");
Console.WriteLine($"Okunan satır: {totalRows:N0} · toplam süre: {overall.Elapsed.TotalSeconds:F1} sn"
    + (overall.Elapsed.TotalSeconds > 0.5 ? $" · ortalama hız: {totalRows / overall.Elapsed.TotalSeconds:N0} satır/sn" : ""));
if (stoppedEarly) Console.WriteLine($"(Sınıra ulaşıldı: --max {maxRows} ya da --seconds {maxSeconds}; daha fazlası için bu değerleri artır.)");
if (totalRows > 0 && overall.Elapsed.TotalSeconds > 0.5 && estimatedTotal > 0)
    Console.WriteLine($"Tahmini TÜM posta kutusunu tarama süresi: {estimatedTotal / (totalRows / overall.Elapsed.TotalSeconds) / 60:F1} dakika (ilk seferde; sonra yalnız yeni mailler)");
Console.WriteLine("Güvenlik uyarısı (Outlook/antivirüs) çıktı mı? Çıktıysa metnini not et.");
return Done(0);

static T? Safe<T>(Func<T> read, T? fallback = default)
{
    try { return read(); }
    catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return fallback; }
}

partial class Program { static int sampleShown; }

sealed class Tee(TextWriter a, TextWriter b) : TextWriter
{
    public override System.Text.Encoding Encoding => a.Encoding;
    public override void Write(char value) { a.Write(value); b.Write(value); }
    public override void Write(string? value) { a.Write(value); b.Write(value); }
    public override void WriteLine(string? value) { a.WriteLine(value); b.WriteLine(value); }
    public override void Flush() { a.Flush(); b.Flush(); }
}
