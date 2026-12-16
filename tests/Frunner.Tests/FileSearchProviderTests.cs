using System.Diagnostics;
using Frunner.Launcher;
using Frunner.Launcher.Native;
using Frunner.Launcher.Providers;
using Frunner.Protocol;

namespace Frunner.Tests;

public sealed class FileSearchProviderTests : IAsyncDisposable
{
    sealed class EchoHandler : IIndexHandler
    {
        public int DelayMs;
        public int Calls;
        public Func<SearchRequest, IReadOnlyList<ResultItem>> Items =
            r => [new ResultItem(r.Query, @"C:\Echo\" + r.Query, false, 900)];

        public SearchResponse Search(SearchRequest request)
        {
            Interlocked.Increment(ref Calls);
            if (DelayMs > 0) Thread.Sleep(DelayMs);
            return new SearchResponse(Items(request), 1);
        }

        public StatusResponse Status() { Interlocked.Increment(ref Calls); return Snapshot(); }

        static StatusResponse Snapshot() => new([new VolumeStatus(@"C:\", "mft", 1234, true), new VolumeStatus(@"D:\", "mft", 1000, true)]);
    }

    readonly string _pipe = $"Frunner.Test.{Guid.NewGuid():N}";
    readonly string _root = Directory.CreateTempSubdirectory("frunner-fallback-").FullName;
    readonly EchoHandler _handler = new();
    CancellationTokenSource? _serverCts;
    Task? _server;

    public FileSearchProviderTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Satınalma"));
        System.IO.File.WriteAllText(Path.Combine(_root, "Satınalma", "Şartname_yerel.docx"), "");
    }

    void StartServer()
    {
        _serverCts = new CancellationTokenSource();
        _server = new IndexPipeServer(_handler, _pipe).RunAsync(_serverCts.Token);
    }

    async Task StopServer()
    {
        _serverCts!.Cancel();
        try { await _server!; } catch (OperationCanceledException) { }
    }

    FileSearchProvider Provider() =>
        new(_pipe, [_root], retryInterval: TimeSpan.FromMilliseconds(200), requestTimeout: TimeSpan.FromMilliseconds(500), folderFactory: Fake, statusInterval: TimeSpan.FromMilliseconds(30));

    static async Task WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("koşul oluşmadı");
            await Task.Delay(20);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_serverCts is { IsCancellationRequested: false }) await StopServer();
        Directory.Delete(_root, recursive: true);
    }

    // ---- yalnızca seçili klasörler (MFT servisi kullanılmaz); motor yerine bellek içi sahte indeks

    sealed class FakeFolderIndex : IFolderIndex
    {
        readonly object _l = new();
        readonly List<string> _paths = [];
        public IReadOnlyList<string> Roots { get; private set; }
        public IReadOnlyList<string> Excluded { get; private set; }
        public bool Scanning;
        public bool Disposed;

        public FakeFolderIndex(IReadOnlyList<string> roots, IReadOnlyList<string> excluded) { Roots = roots; Excluded = excluded; Rescan(); }

        public void Rescan()
        {
            lock (_l)
            {
                _paths.Clear();
                foreach (var r in Roots.Where(Directory.Exists))
                    _paths.AddRange(Directory.EnumerateFileSystemEntries(r, "*", SearchOption.AllDirectories));
            }
        }

        public IReadOnlyList<FolderHit> Search(string query, int max)
        {
            var q = Frunner.Core.TurkishText.Fold(query);
            lock (_l)
                return [.. _paths.Where(p => Frunner.Core.TurkishText.Fold(System.IO.Path.GetFileName(p)).Contains(q))
                                 .Take(max).Select(p => new FolderHit(Directory.Exists(p), 900, System.IO.Path.GetFileName(p), p))];
        }

        public FolderIndexStatus Status() { lock (_l) return new(Scanning, _paths.Count, 0); }
        public void SetRoots(IReadOnlyList<string> roots) { Roots = roots; Rescan(); }
        public void SetExcluded(IReadOnlyList<string> names) => Excluded = names;
        public void Dispose() => Disposed = true;
    }

    readonly List<FakeFolderIndex> _made = [];

    IFolderIndex? Fake(IReadOnlyList<string> roots, IReadOnlyList<string> excluded)
    {
        var f = new FakeFolderIndex(roots, excluded);
        lock (_made) _made.Add(f);
        return f;
    }

    FileSearchProvider FoldersOnly(Func<IReadOnlyList<string>, IReadOnlyList<string>, IFolderIndex?>? factory = null) =>
        new(_pipe, [_root], retryInterval: TimeSpan.FromMilliseconds(100), requestTimeout: TimeSpan.FromMilliseconds(500), useService: false,
            folderFactory: factory ?? Fake, statusInterval: TimeSpan.FromMilliseconds(30));

    [Fact]
    public async Task FoldersOnly_SearchesUserFolders_AndReportsItsOwnSource()
    {
        await using var provider = FoldersOnly();
        await provider.StartAsync();
        await WaitUntil(() => !provider.StatusText.Contains("taranıyor"));
        Assert.Equal(FileSource.Folders, provider.Source);
        Assert.StartsWith("Seçili klasörler · ", provider.StatusText);
        var r = Assert.Single(await provider.QueryAsync("sartname", CancellationToken.None));
        Assert.Equal("Şartname_yerel.docx", r.Title);
        Assert.Equal(Path.Combine(_root, "Satınalma"), r.Subtitle);
    }

    [Fact]
    public async Task FoldersOnly_NeverTalksToTheService_EvenWhenOneIsRunning()
    {
        StartServer();
        await using var provider = FoldersOnly();
        await provider.StartAsync();
        await WaitUntil(() => !provider.StatusText.Contains("taranıyor"));
        await Task.Delay(400); // yeniden bağlanma döngüsü olsaydı bu sürede denerdi
        var results = await provider.QueryAsync("sartname", CancellationToken.None);
        Assert.Equal(FileSource.Folders, provider.Source);
        Assert.Equal(0, _handler.Calls);
        Assert.DoesNotContain(results, x => x.Target.StartsWith(@"C:\Echo"));
    }

    [Fact]
    public async Task FoldersOnly_CreatesTheEngineOnce_AndPassesRootsAndExclusions()
    {
        await using var provider = FoldersOnly();
        await provider.StartAsync();
        await WaitUntil(() => provider.FallbackScans == 1);
        await Task.Delay(200);
        Assert.Equal(1, provider.FallbackScans);
        var f = Assert.Single(_made);
        Assert.Equal([_root], f.Roots);
        Assert.Contains("node_modules", f.Excluded);
    }

    [Fact]
    public async Task FoldersOnly_ShowsScanningText_UntilEngineHasEntries()
    {
        await using var provider = FoldersOnly((r, e) => new FakeFolderIndex(r, e) { Scanning = true });
        await provider.StartAsync();
        Assert.Equal("Seçili klasörler taranıyor…", provider.StatusText);
    }

    [Fact]
    public async Task FoldersOnly_WhenEngineCannotLoad_SaysSoAndReturnsNothing()
    {
        await using var provider = FoldersOnly((_, _) => null);
        await provider.StartAsync();
        await WaitUntil(() => provider.StatusText.StartsWith("Arama motoru yüklenemedi"));
        Assert.Empty(await provider.QueryAsync("sartname", CancellationToken.None));
    }

    [Fact]
    public async Task SetExtraFoldersAsync_AddsAndRemovesFolders_WithoutNewEngine()
    {
        var extra = Path.Combine(Path.GetTempPath(), "frunner-extra-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extra);
        try
        {
            System.IO.File.WriteAllText(Path.Combine(extra, "ekklasor_belge.docx"), "");
            await using var provider = FoldersOnly();
            await provider.StartAsync();
            await WaitUntil(() => provider.Source == FileSource.Folders && !provider.StatusText.Contains("taranıyor"));
            Assert.Empty(await provider.QueryAsync("ekklasor_belge", CancellationToken.None));

            await provider.SetExtraFoldersAsync([extra]);
            Assert.Single(await provider.QueryAsync("ekklasor_belge", CancellationToken.None));
            Assert.Single(await provider.QueryAsync("sartname", CancellationToken.None)); // eski kök de duruyor

            await provider.SetExtraFoldersAsync([]);
            Assert.Empty(await provider.QueryAsync("ekklasor_belge", CancellationToken.None));
            Assert.Equal(1, provider.FallbackScans); // yeni indeks açılmadı, mevcut motora iletildi
        }
        finally { try { Directory.Delete(extra, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task SetExcludedNamesAsync_ForwardsToEngine_AndIgnoresNoChange()
    {
        await using var provider = FoldersOnly();
        await provider.StartAsync();
        await WaitUntil(() => _made.Count == 1);
        await provider.SetExcludedNamesAsync(["obj", " bin ", "obj"]);
        Assert.Equal(["obj", "bin"], _made[0].Excluded);
        await provider.SetExcludedNamesAsync(["BIN", "obj"]); // aynı küme
        Assert.Equal(["obj", "bin"], _made[0].Excluded);
    }

    [Fact]
    public async Task Dispose_ClosesTheEngine()
    {
        var provider = FoldersOnly();
        await provider.StartAsync();
        await WaitUntil(() => _made.Count == 1);
        await provider.DisposeAsync();
        Assert.True(_made[0].Disposed);
    }

    // ---- gerçek Rust motoru (DLL test çıktısına kopyalanmışsa)

    static bool EngineAvailable()
    {
        var e = NativeFolderIndex.TryCreate([Path.GetTempPath()], []);
        e?.Dispose();
        return e is not null;
    }

    [Fact]
    public async Task RealEngine_FindsExistingAndLiveCreatedFiles_AndHonoursExclusions()
    {
        if (!EngineAvailable()) return; // DLL yok: atla
        Directory.CreateDirectory(Path.Combine(_root, "node_modules"));
        System.IO.File.WriteAllText(Path.Combine(_root, "node_modules", "gizli_paket.js"), "");
        await using var provider = new FileSearchProvider(_pipe, [_root], useService: false, statusInterval: TimeSpan.FromMilliseconds(30));
        await provider.StartAsync();
        await WaitUntil(() => provider.StatusText.StartsWith("Seçili klasörler · "), 10000);

        var r = Assert.Single(await provider.QueryAsync("sartname", CancellationToken.None));
        Assert.Equal("Şartname_yerel.docx", r.Title);
        Assert.Contains(await provider.QueryAsync("node_modules", CancellationToken.None), x => x.Kind == ResultKind.Folder); // klasörün kendisi bulunur
        Assert.Empty(await provider.QueryAsync("gizli_paket", CancellationToken.None));                                      // içi taranmaz

        var path = Path.Combine(_root, "canlidosya_2026.xlsx");
        System.IO.File.WriteAllText(path, "");
        await WaitUntil(() => provider.QueryAsync("canlidosya", CancellationToken.None).GetAwaiter().GetResult().Count == 1, 5000);
        System.IO.File.Delete(path);
        await WaitUntil(() => provider.QueryAsync("canlidosya", CancellationToken.None).GetAwaiter().GetResult().Count == 0, 5000);
    }

    [Fact]
    public void NormalizeRoots_DropsDuplicatesNestedAndBlank()
    {
        var roots = FileSearchProvider.NormalizeRoots([@"C:\Users\x\OneDrive", @"C:\Users\x\OneDrive\Belgeler", @"c:\users\x\onedrive\", "  ", @"D:\Proje\"]);
        Assert.Equal([@"C:\Users\x\OneDrive", @"D:\Proje"], roots);
    }

    [Fact]
    public async Task SetUseServiceAsync_SwitchesModesLive_BothWays()
    {
        StartServer();
        await using var provider = Provider(); // servis modu, servis çalışıyor
        await provider.StartAsync();
        Assert.Equal(FileSource.Service, provider.Source);
        Assert.True(provider.UseService);

        await provider.SetUseServiceAsync(false); // yalnızca seçili klasörler: servis bırakılır
        await WaitUntil(() => provider.Source == FileSource.Folders && !provider.StatusText.Contains("taranıyor"));
        Assert.False(provider.UseService);
        var user = Assert.Single(await provider.QueryAsync("sartname", CancellationToken.None));
        Assert.Equal("Şartname_yerel.docx", user.Title); // servis sonucu (C:\Echo…) değil

        await provider.SetUseServiceAsync(true); // servise geri dön
        await WaitUntil(() => provider.Source == FileSource.Service);
        Assert.True(provider.UseService);
        Assert.Contains(await provider.QueryAsync("sartname", CancellationToken.None), x => x.Target.StartsWith(@"C:\Echo"));

        await provider.SetUseServiceAsync(true); // aynı mod: bir şey olmaz
        Assert.Equal(FileSource.Service, provider.Source);
    }

    [Fact]
    public async Task Service_MapsResultsAndStatus()
    {
        _handler.Items = _ => [new ResultItem("Şartname.docx", @"C:\A\Şartname.docx", false, 995), new ResultItem("A", @"C:\A", true, 500)];
        StartServer();
        await using var provider = Provider();
        await provider.StartAsync();

        Assert.Equal(FileSource.Service, provider.Source);
        Assert.Equal("C: D: · 2.234 dosya", provider.StatusText);
        var results = await provider.QueryAsync("sartname", CancellationToken.None);
        Assert.Equal(new LaunchResult(ResultKind.File, "Şartname.docx", @"C:\A", @"C:\A\Şartname.docx", 995), results[0]);
        Assert.Equal(ResultKind.Folder, results[1].Kind);
    }

    [Fact]
    public async Task QueryAsync_RapidQueries_ReturnsMatchingResponses()
    {
        _handler.DelayMs = 15;
        StartServer();
        await using var provider = Provider();
        await provider.StartAsync();

        var tasks = new List<(int I, CancellationTokenSource Cts, Task<IReadOnlyList<LaunchResult>> Task)>();
        for (int i = 0; i < 20; i++)
        {
            var cts = new CancellationTokenSource();
            tasks.Add((i, cts, provider.QueryAsync($"q{i}", cts.Token)));
            if (i % 2 == 1) cts.CancelAfter(1); // hızlı yazan kullanıcı: önceki aramalar iptal
        }
        foreach (var (i, _, task) in tasks)
        {
            try { Assert.Equal($"q{i}", (await task)[0].Title); }
            catch (OperationCanceledException) { }
        }
        Assert.Equal("son", (await provider.QueryAsync("son", CancellationToken.None))[0].Title);
    }

    [Fact]
    public async Task QueryAsync_CanceledBeforeSend_DoesNotDesyncStream()
    {
        StartServer();
        await using var provider = Provider();
        await provider.StartAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.QueryAsync("iptal", new CancellationToken(canceled: true)));
        Assert.Equal("sonraki", (await provider.QueryAsync("sonraki", CancellationToken.None))[0].Title);
    }

    [Fact]
    public async Task NoService_UsesFallbackRoots()
    {
        await using var provider = Provider();
        await provider.StartAsync();
        Assert.Equal(FileSource.Fallback, provider.Source);
        await WaitUntil(() => provider.StatusText.StartsWith("Kullanıcı klasörleri · "));

        var hit = Assert.Single(await provider.QueryAsync("sartname", CancellationToken.None));
        Assert.Equal(Path.Combine(_root, "Satınalma", "Şartname_yerel.docx"), hit.Target);
        Assert.Equal(Path.Combine(_root, "Satınalma"), hit.Subtitle);
    }

    [Fact]
    public async Task ServiceStops_FallsBackThenReconnects()
    {
        StartServer();
        await using var provider = Provider();
        await provider.StartAsync();
        Assert.Equal(FileSource.Service, provider.Source);

        await StopServer();
        var sw = Stopwatch.StartNew();
        await provider.QueryAsync("xy", CancellationToken.None);
        Assert.True(sw.ElapsedMilliseconds < 1500, $"{sw.ElapsedMilliseconds} ms");
        Assert.Equal(FileSource.Fallback, provider.Source);

        StartServer();
        await WaitUntil(() => provider.Source == FileSource.Service);
        Assert.Equal("geri", (await provider.QueryAsync("geri", CancellationToken.None))[0].Title);
    }

    [Fact]
    public async Task ServiceStops_WithoutAnyQuery_FallsBack()
    {
        // Kullanıcı hiçbir şey yazmasa da uyarı bandı çıkmalı: bağlantı arka planda yoklanır.
        StartServer();
        await using var provider = Provider();
        await provider.StartAsync();
        Assert.Equal(FileSource.Service, provider.Source);

        await StopServer();
        await WaitUntil(() => provider.Source == FileSource.Fallback, timeoutMs: 3000);
    }

    [Fact]
    public async Task ServiceHangs_TimesOutAndFallsBack()
    {
        StartServer();
        await using var provider = Provider();
        await provider.StartAsync();
        _handler.DelayMs = 3000;

        var sw = Stopwatch.StartNew();
        await provider.QueryAsync("takıl", CancellationToken.None);
        Assert.True(sw.ElapsedMilliseconds < 1500, $"{sw.ElapsedMilliseconds} ms");
        Assert.Equal(FileSource.Fallback, provider.Source);
        _handler.DelayMs = 0;
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyQuery_ReturnsNothing(string query)
    {
        StartServer();
        await using var provider = Provider();
        await provider.StartAsync();
        Assert.Empty(await provider.QueryAsync(query, CancellationToken.None));
    }

    [Fact]
    public async Task ShortQuery_SkipsFileSearch()
    {
        StartServer();
        await using var provider = Provider();
        await provider.StartAsync();
        Assert.Empty(await provider.QueryAsync("a", CancellationToken.None));
        Assert.Empty(await provider.QueryAsync(" a ", CancellationToken.None));
        Assert.Single(await provider.QueryAsync("ab", CancellationToken.None));
    }

    [Fact]
    public async Task ServiceBriefHang_DoesNotScanUserFolders()
    {
        StartServer();
        await using var provider = new FileSearchProvider(_pipe, [_root], retryInterval: TimeSpan.FromMilliseconds(200),
            requestTimeout: TimeSpan.FromMilliseconds(300), fallbackScanDelay: TimeSpan.FromSeconds(1.5), folderFactory: Fake);
        await provider.StartAsync();

        _handler.DelayMs = 600;                                        // tek yavaş yanıt
        await provider.QueryAsync("yavas", CancellationToken.None);
        Assert.Equal(FileSource.Fallback, provider.Source);            // bant hemen görünür
        _handler.DelayMs = 0;

        await WaitUntil(() => provider.Source == FileSource.Service);  // döngü yeniden bağlanır
        await Task.Delay(1700);                                        // gecikme süresi dolsun
        Assert.Equal(0, provider.FallbackScans);                       // kullanıcı klasörleri hiç taranmadı
    }

    [Fact]
    public async Task NoServiceAtStart_ScansImmediately()
    {
        await using var provider = new FileSearchProvider(_pipe, [_root], retryInterval: TimeSpan.FromMilliseconds(200),
            requestTimeout: TimeSpan.FromMilliseconds(300), fallbackScanDelay: TimeSpan.FromSeconds(30), folderFactory: Fake);
        await provider.StartAsync();
        await WaitUntil(() => provider.FallbackScans == 1);
        await WaitUntil(() => provider.StatusText.StartsWith("Kullanıcı klasörleri ·", StringComparison.Ordinal));
    }
}
