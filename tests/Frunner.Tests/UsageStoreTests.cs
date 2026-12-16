using Frunner.Launcher;
using Frunner.Launcher.Usage;

namespace Frunner.Tests;

public sealed class UsageStoreTests : IDisposable
{
    sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 9, 29, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    readonly string _dir = Directory.CreateTempSubdirectory("frunner-usage-").FullName;
    readonly ManualTime _time = new();
    string Db => Path.Combine(_dir, "usage.db");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    UsageStore Open() => new(Db, _time);

    LaunchResult FileAt(string name)
    {
        var path = Path.Combine(_dir, name);
        System.IO.File.WriteAllText(path, "");
        return new LaunchResult(ResultKind.File, name, _dir, path, 900);
    }

    [Fact]
    public void Boost_Unused_IsZero()
    {
        using var store = Open();
        Assert.Equal(0, store.Boost(@"C:\yok.txt", "yok"));
    }

    [Fact]
    public void Boost_GrowsWithUse_AndIsCapped()
    {
        using var store = Open();
        var r = FileAt("teklif.xlsx");
        store.Record(r, "");
        Assert.Equal(60, store.Boost(r.Target, ""));
        store.Record(r, ""); store.Record(r, "");
        Assert.Equal(120, store.Boost(r.Target, ""));
        for (int i = 0; i < 100; i++) store.Record(r, "");
        Assert.Equal(UsageStore.MaxTargetBoost, store.Boost(r.Target, ""));
    }

    [Fact]
    public void Boost_HalvesAfterHalfLife()
    {
        using var store = Open();
        var r = FileAt("teklif.xlsx");
        store.Record(r, "");
        _time.Now = _time.Now.AddDays(14);
        Assert.Equal(30, store.Boost(r.Target, ""));
    }

    [Theory]
    [InlineData("exc", 360)]    // aynı sorgu: 60 + 300
    [InlineData("EXC", 360)]    // katlanmış karşılaştırma
    [InlineData("ex", 260)]     // kayıtlı "exc" şimdikiyle başlıyor: 60 + 200
    [InlineData("excel", 260)]  // şimdiki kayıtlı "exc" ile başlıyor: 60 + 200
    [InlineData("word", 60)]    // ilgisiz sorgu: yalnızca hedef katkısı
    public void QueryChoice_Boost(string query, int expected)
    {
        using var store = Open();
        var r = FileAt("excel_notlar.txt");
        store.Record(r, "exc");
        Assert.Equal(expected, store.Boost(r.Target, query));
    }

    [Fact]
    public void Persists_AcrossInstances()
    {
        var r = FileAt("teklif.xlsx");
        using (var store = Open()) store.Record(r, "tek");
        using var again = Open();
        Assert.Equal(360, again.Boost(r.Target, "tek"));
        Assert.Equal("teklif.xlsx", Assert.Single(again.Recent(5)).Title);
    }

    [Fact]
    public void Recent_OrdersByFrecency_SkipsMissing()
    {
        using var store = Open();
        var old = FileAt("eski_sik.xlsx");
        var fresh = FileAt("yeni.pdf");
        var gone = FileAt("silinecek.txt");

        _time.Now = _time.Now.AddDays(-20);
        store.Record(old, ""); store.Record(old, ""); store.Record(old, ""); // 2 · 0,37 ≈ 0,74
        _time.Now = _time.Now.AddDays(20);
        store.Record(fresh, "");                                            // 1 · 1 = 1
        store.Record(gone, "");
        System.IO.File.Delete(gone.Target);

        Assert.Equal(["yeni.pdf", "eski_sik.xlsx"], store.Recent(5).Select(r => r.Title));
        Assert.Equal(["yeni.pdf"], store.Recent(1).Select(r => r.Title));
    }

    [Fact]
    public void Recent_KeepsStoreAppsWithoutCheckingDisk()
    {
        using var store = Open();
        store.Record(new LaunchResult(ResultKind.App, "Not Defteri", "Uygulama", @"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", 1100), "not");
        Assert.Equal("Not Defteri", Assert.Single(store.Recent(5)).Title);
    }

    [Fact]
    public void Record_IgnoresCalculationAndWebSearch()
    {
        using var store = Open();
        store.Record(new LaunchResult(ResultKind.Calculation, "= 4", "", "4", 1_000_000), "2+2");
        store.Record(new LaunchResult(ResultKind.WebSearch, "web", "", "https://www.google.com/search?q=x", int.MinValue), "x");
        Assert.Empty(store.Recent(5));
    }

    [Fact]
    public void Target_IsCaseInsensitive()
    {
        using var store = Open();
        store.Record(new LaunchResult(ResultKind.File, "x.txt", @"C:\A", @"C:\A\x.txt", 900), "");
        Assert.Equal(60, store.Boost(@"c:\a\X.TXT", ""));
    }

    [Fact]
    public void CorruptDatabase_StartsFresh()
    {
        System.IO.File.WriteAllBytes(Db, [.. Enumerable.Range(0, 4096).Select(i => (byte)(i * 7))]);
        using var store = Open();
        var r = FileAt("teklif.xlsx");
        store.Record(r, "");
        Assert.Equal(60, store.Boost(r.Target, ""));
        Assert.True(System.IO.File.Exists(Db + ".bozuk"));
    }

    [Fact]
    public void LockedDatabase_IsNotMovedAside()
    {
        // Antivirüs / DB görüntüleyici dosyayı geçici tutuyor: sağlam geçmiş ".bozuk" diye kenara atılmamalı.
        var r = FileAt("teklif.xlsx");
        using (var first = Open()) first.Record(r, "");
        using (new FileStream(Db, FileMode.Open, FileAccess.Read, FileShare.Delete)) // okuma/yazma kapalı, ad değiştirme açık
        using (var store = Open())
            Assert.Equal(0, store.Boost(r.Target, "")); // bu oturumda yalnızca bellekte çalışır
        Assert.False(System.IO.File.Exists(Db + ".bozuk"));
        using var again = Open();
        Assert.Equal(60, again.Boost(r.Target, ""));      // geçmiş duruyor
    }

    [Fact]
    public void CorruptPages_FoundWhileLoading_StartsFreshAndPersists()
    {
        using (var store = Open())
            for (int i = 0; i < 300; i++)
                store.Record(new LaunchResult(ResultKind.File, $"dosya_{i}_{new string('x', 60)}.txt", @"C:\A", $@"C:\A\dosya_{i}_{new string('x', 60)}.txt", 900), "");
        using (var fs = new FileStream(Db, FileMode.Open, FileAccess.Write))
        {
            fs.Position = 4096; // 1. sayfa (şema) sağlam, tablo sayfaları bozuk
            var junk = new byte[fs.Length - 4096];
            Array.Fill(junk, (byte)0xA5);
            fs.Write(junk);
        }

        var r = FileAt("teklif.xlsx");
        using (var store = Open()) store.Record(r, "");
        using var again = Open();
        Assert.Equal(60, again.Boost(r.Target, ""));
        Assert.True(System.IO.File.Exists(Db + ".bozuk"));
    }

    [Fact]
    public void NoPath_WorksInMemory()
    {
        using var store = new UsageStore(null, _time);
        var r = FileAt("teklif.xlsx");
        store.Record(r, "tek");
        Assert.Equal(360, store.Boost(r.Target, "tek"));
    }

    [Fact]
    public void Clear_RemovesEverything_AndPersists()
    {
        var r = FileAt("teklif.xlsx");
        using (var store = Open())
        {
            store.Record(r, "tek");
            store.Clear();
            Assert.Equal(0, store.Boost(r.Target, "tek"));
            Assert.Empty(store.Recent(5));
        }
        using var again = Open();
        Assert.Equal(0, again.Boost(r.Target, "tek"));
        Assert.Empty(again.Recent(5));
    }}
