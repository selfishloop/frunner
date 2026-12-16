using System.Diagnostics;
using Frunner.Core.Extract;

namespace Frunner.Tests;

public sealed class ExtractSupervisorTests : IDisposable
{
    private const string WorkerExe = @"D:\Vibeprojects\sdb\target\release\frunner-extract.exe";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "frunner-sup-" + Guid.NewGuid().ToString("N"));

    public ExtractSupervisorTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Write(string name, string text)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllText(p, text);
        return p;
    }

    private static ExtractSupervisor Real(int recycle = 500) =>
        new(new ExtractSupervisorOptions { ExePath = WorkerExe, RecycleAfter = recycle });

    // Gerçek işçi yoksa (rust derlenmemiş) bu testler sessizce geçer.
    private static bool NoWorker => !File.Exists(WorkerExe);

    [Fact]
    public async Task ExtractsThroughTheRealWorker_AndReusesIt()
    {
        if (NoWorker) return;
        using var sup = Real();
        var a = await sup.ExtractAsync(Write("a.txt", "Şişli'de toplantı"), 200_000);
        var b = await sup.ExtractAsync(Write("b.txt", "ikinci dosya"), 200_000);
        Assert.Equal(ExtractStatus.Ok, a.Status);
        Assert.Equal("Şişli'de toplantı", a.Text);
        Assert.Equal("ikinci dosya", b.Text);
        Assert.Equal(1, sup.Starts);
    }

    [Fact]
    public async Task WorkerIsRecycledAfterTheConfiguredNumberOfRequests()
    {
        if (NoWorker) return;
        using var sup = Real(recycle: 3);
        var p = Write("r.txt", "x");
        for (int i = 0; i < 7; i++) Assert.Equal(ExtractStatus.Ok, (await sup.ExtractAsync(p, 1000)).Status);
        Assert.Equal(3, sup.Starts); // 3 + 3 + 1
    }

    [Fact]
    public async Task BadDocumentIsReportedAndWorkerKeepsServing()
    {
        if (NoWorker) return;
        using var sup = Real();
        var bad = Path.Combine(_dir, "bad.docx");
        File.WriteAllBytes(bad, [0xD0, 0xCF, 0x11, 0xE0, 1, 2, 3]);
        var r = await sup.ExtractAsync(bad, 1000);
        Assert.Equal(ExtractStatus.Failed, r.Status);
        Assert.Equal("devam", (await sup.ExtractAsync(Write("g.txt", "devam"), 1000)).Text);
        Assert.Equal(1, sup.Starts);
    }

    [Fact]
    public async Task HangingWorkerIsKilledAndTheFileIsRememberedAsFailed()
    {
        // Hiç cevap vermeyen sahte işçi.
        using var sup = new ExtractSupervisor(new ExtractSupervisorOptions
        {
            ExePath = "powershell.exe",
            Arguments = "-NoProfile -Command Start-Sleep 60",
            Timeout = TimeSpan.FromMilliseconds(1500),
        });
        var p = Write("h.txt", "x");
        var sw = Stopwatch.StartNew();
        var r = await sup.ExtractAsync(p, 1000);
        Assert.Equal(ExtractStatus.Failed, r.Status);
        Assert.Equal("zaman aşımı", r.Reason);
        Assert.True(sw.ElapsedMilliseconds < 15_000);
        Assert.Equal(1, sup.FailedCount);

        var again = await sup.ExtractAsync(p, 1000); // yeniden denenmez
        Assert.Contains("atlandı", again.Reason);
        Assert.Equal(1, sup.Starts);

        File.WriteAllText(p, "değişti, artık farklı bir dosya"); // değişen dosya yeniden denenir
        var third = await sup.ExtractAsync(p, 1000);
        Assert.Equal("zaman aşımı", third.Reason);
        Assert.Equal(2, sup.Starts);
    }

    [Fact]
    public async Task CrashingWorkerIsReportedAndRestartedForTheNextFile()
    {
        using var sup = new ExtractSupervisor(new ExtractSupervisorOptions
        {
            ExePath = "cmd.exe",
            Arguments = "/c exit 3",
            Timeout = TimeSpan.FromSeconds(5),
        });
        var r = await sup.ExtractAsync(Write("c1.txt", "x"), 1000);
        Assert.Equal(ExtractStatus.Failed, r.Status);
        Assert.Contains("çöktü", r.Reason);
        await sup.ExtractAsync(Write("c2.txt", "y"), 1000);
        Assert.Equal(2, sup.Starts);
    }

    [Fact]
    public async Task CancellationStopsTheWorkerAndPropagates()
    {
        using var sup = new ExtractSupervisor(new ExtractSupervisorOptions
        {
            ExePath = "powershell.exe",
            Arguments = "-NoProfile -Command Start-Sleep 60",
            Timeout = TimeSpan.FromSeconds(30),
        });
        using var cts = new CancellationTokenSource(500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sup.ExtractAsync(Write("k.txt", "x"), 1000, cts.Token));
    }

    [Fact]
    public async Task WorkerExceedingTheMemoryCeilingIsStopped()
    {
        if (NoWorker) return;
        // Makul tavanda normal dosya geçer; işçinin ihtiyacından küçük tavanda işçi sonlanır ve dosya başarısız yazılır.
        using var ok = new ExtractSupervisor(new ExtractSupervisorOptions { ExePath = WorkerExe, MemoryLimitBytes = 64L * 1024 * 1024 });
        Assert.Equal("tamam", (await ok.ExtractAsync(Write("m.txt", "tamam"), 1000)).Text);

        using var tiny = new ExtractSupervisor(new ExtractSupervisorOptions { ExePath = WorkerExe, MemoryLimitBytes = 1024 * 1024, Timeout = TimeSpan.FromSeconds(5) });
        var r = await tiny.ExtractAsync(Write("m2.txt", new string('a', 3_000_000)), 200_000); // 800 KB okuma tamponu tavanı aşar
        Assert.Equal(ExtractStatus.Failed, r.Status);
    }

    private const string PdfiumDll = @"D:\Vibeprojects\sdb\vendor\pdfium\pdfium.dll";

    private const string TinyPdf =
        "%PDF-1.4\n" +
        "1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n" +
        "2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n" +
        "3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>endobj\n" +
        "4 0 obj<</Length 60>>stream\nBT /F1 18 Tf 20 100 Td (Merhaba fiyat teklifi) Tj ET\nendstream endobj\n" +
        "5 0 obj<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>endobj\n" +
        "trailer<</Root 1 0 R/Size 6>>\n%%EOF\n";

    [Fact]
    public async Task PdfIsExtractedThroughTheSupervisor_AndBadPdfDoesNotBreakTheWorker()
    {
        if (NoWorker || !File.Exists(PdfiumDll)) return;
        // İşçi, ortamı devralır; pdfium.dll'i yanında bulamazsa bu değişkene bakar.
        Environment.SetEnvironmentVariable("FRUNNER_PDFIUM_DLL", PdfiumDll);
        using var sup = Real();

        var good = Path.Combine(_dir, "teklif.pdf");
        File.WriteAllText(good, TinyPdf);
        var r = await sup.ExtractAsync(good, 200_000);
        Assert.Equal(ExtractStatus.Ok, r.Status);
        Assert.Contains("Merhaba fiyat teklifi", r.Text);

        var bad = Path.Combine(_dir, "bozuk.pdf");
        File.WriteAllText(bad, "bu bir pdf degil");
        Assert.Equal(ExtractStatus.Failed, (await sup.ExtractAsync(bad, 200_000)).Status);

        // aynı işçi sonraki PDF'i okumaya devam eder
        Assert.Equal(ExtractStatus.Ok, (await sup.ExtractAsync(good, 200_000)).Status);
        Assert.Equal(1, sup.Starts);
    }

    [Fact]
    public async Task DisposeKillsTheWorker()
    {
        if (NoWorker) return;
        var sup = Real();
        await sup.ExtractAsync(Write("d.txt", "x"), 1000);
        var before = Process.GetProcessesByName("frunner-extract").Length;
        sup.Dispose();
        await Task.Delay(500);
        Assert.True(Process.GetProcessesByName("frunner-extract").Length < before || before == 0);
    }
}
