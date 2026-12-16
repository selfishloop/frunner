using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Tests;

public class SearchCoordinatorTests
{
    sealed class Fixed(params LaunchResult[] results) : IResultProvider
    {
        public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LaunchResult>>(results);
    }

    sealed class Throwing : IResultProvider
    {
        public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct) =>
            throw new IOException("bozuk sağlayıcı");
    }

    sealed class Slow : IResultProvider
    {
        public async Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
        {
            await Task.Delay(5000, ct);
            return [];
        }
    }

    static LaunchResult File(string path, int score) =>
        new(ResultKind.File, Path.GetFileName(path), Path.GetDirectoryName(path)!, path, score);

    static async Task<IReadOnlyList<LaunchResult>> Search(string query, params IResultProvider[] providers) =>
        await new SearchCoordinator(providers).SearchAsync(query, 8, CancellationToken.None);

    [Fact]
    public async Task AppsGetBoostOverFiles()
    {
        var results = await Search("exc",
            new Fixed(File(@"C:\Notlar\excel_notlar.txt", 990)),
            new Fixed(new LaunchResult(ResultKind.App, "Excel", "Uygulama", @"C:\SM\Excel.lnk", 998)));
        Assert.Equal("Excel", results[0].Title);
        Assert.Equal(998 + Ranking.AppBoost, results[0].Score);
    }

    [Fact]
    public async Task WinSxsCopiesRankBelowRealPath()
    {
        var results = await Search("explorer.exe", new Fixed(
            File(@"C:\Windows\WinSxS\amd64_microsoft-windows-explorer_31bf\explorer.exe", 1000),
            File(@"C:\Windows\explorer.exe", 1000),
            File(@"C:\$Recycle.Bin\S-1-5\explorer.exe", 1000)));
        Assert.Equal(@"C:\Windows\explorer.exe", results[0].Target);
        Assert.Equal(@"C:\$Recycle.Bin\S-1-5\explorer.exe", results[2].Target);
    }

    [Fact]
    public async Task AppWordStartBeatsFilePrefix()
    {
        // "chr": Google Chrome kelime başı (800 - 7), diskteki chrome.exe önek (1000 - 7). Başlatıcıda uygulama önde olmalı.
        var results = await Search("chr",
            new Fixed(File(@"C:\Program Files\Google\Chrome\Application\chrome.exe", 993), File(@"C:\Users\S\Chrome", 998)),
            new Fixed(new LaunchResult(ResultKind.App, "Google Chrome", "Uygulama", @"C:\SM\Google Chrome.lnk", 793)));
        Assert.Equal("Google Chrome", results[0].Title);
    }

    [Fact]
    public async Task EqualScores_RealSystemCopyBeforeSysWow64AndDeepPaths()
    {
        // Servis eşit puanlıları kendi sırasıyla getirir (gerçek makinede ölçülen sıra).
        var results = await Search("explorer.exe", new Fixed(
            File(@"C:\Windows\SysWOW64\explorer.exe", 1000),
            File(@"D:\old project\Libraries\Samples\Explorer\bin\Debug\Explorer.exe", 1000),
            File(@"C:\Windows\explorer.exe", 1000)));
        Assert.Equal(@"C:\Windows\explorer.exe", results[0].Target);
        Assert.Equal(@"C:\Windows\SysWOW64\explorer.exe", results[2].Target);
    }

    [Fact]
    public async Task CalculationFirst_NoWebSearchRow()
    {
        var results = await Search("1+2",
            new Fixed(File(@"C:\a\1+2.txt", 999)),
            new CalculatorProvider());
        Assert.Equal(ResultKind.Calculation, results[0].Kind);
        Assert.DoesNotContain(results, r => r.Kind == ResultKind.WebSearch);
    }

    [Fact]
    public async Task WebSearchRowIsLastAndEscaped()
    {
        var results = await Search("şartname cnc", new Fixed(File(@"C:\a\şartname cnc.pdf", 900)));
        var last = results[^1];
        Assert.Equal(ResultKind.WebSearch, last.Kind);
        Assert.Equal("\"şartname cnc\" için web'de ara", last.Title);
        Assert.Equal("https://www.google.com/search?q=%C5%9Fartname%20cnc", last.Target);
    }

    [Fact]
    public async Task FailingProviderIsIgnored()
    {
        var results = await Search("a", new Throwing(), new Fixed(File(@"C:\a\a.txt", 900)));
        Assert.Equal(@"C:\a\a.txt", results[0].Target);
    }

    [Fact]
    public async Task DuplicateTargetsShownOnce()
    {
        var results = await Search("excel",
            new Fixed(new LaunchResult(ResultKind.App, "Excel", "Uygulama", @"C:\SM\Excel.lnk", 998)),
            new Fixed(File(@"c:\sm\excel.lnk", 996)));
        Assert.Single(results, r => r.Target.Equals(@"C:\SM\Excel.lnk", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RespectsMaxPlusWebRow()
    {
        var many = Enumerable.Range(0, 30).Select(i => File($@"C:\a\dosya{i:D2}.txt", 900 - i)).ToArray();
        var results = await Search("dosya", new Fixed(many));
        Assert.Equal(9, results.Count); // 8 + web'de ara
        Assert.Equal("dosya00.txt", results[0].Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task EmptyQuery_ReturnsNothing(string query) =>
        Assert.Empty(await Search(query, new Fixed(File(@"C:\a\a.txt", 900))));

    [Fact]
    public async Task Canceled_Throws()
    {
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new SearchCoordinator([new Slow()]).SearchAsync("a", 8, cts.Token));
    }

    [Fact]
    public void ExplorerArguments_QuotesPath() =>
        Assert.Equal("/select,\"C:\\Belgeler\\a b.txt\"", Launch.ExplorerArguments(@"C:\Belgeler\a b.txt"));

    [Fact]
    public void CopyText_WebSearchHasNone() =>
        Assert.Null(Launch.CopyText(SearchCoordinator.WebSearch("x")));

    sealed class FakeUsage(Dictionary<string, int> boosts, params LaunchResult[] recent) : Frunner.Launcher.Usage.IUsageBoost
    {
        public int Boost(string target, string query) => boosts.TryGetValue(target, out var b) ? b : 0;
        public IReadOnlyList<LaunchResult> Recent(int max) => [.. recent.Take(max)];
    }

    [Fact]
    public async Task UsedFile_OutranksUnusedBetterMatch()
    {
        var usage = new FakeUsage(new() { [@"C:\Is\teklif_2026.xlsx"] = 120 });
        var results = await new SearchCoordinator(
            [new Fixed(File(@"C:\Arsiv\teklif.xlsx", 994), File(@"C:\Is\teklif_2026.xlsx", 989))], usage)
            .SearchAsync("teklif", 8, CancellationToken.None);
        Assert.Equal(@"C:\Is\teklif_2026.xlsx", results[0].Target);
        Assert.Equal(989 + 120, results[0].Score);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyQuery_ShowsRecent_WithoutWebRow(string query)
    {
        var recent = new[] { File(@"C:\a\bir.txt", 0), File(@"C:\a\iki.txt", 0), File(@"C:\a\uc.txt", 0) };
        var results = await new SearchCoordinator([new Fixed()], new FakeUsage([], recent)).SearchAsync(query, 2, CancellationToken.None);
        Assert.Equal(["bir.txt", "iki.txt"], results.Select(r => r.Title));
    }

    [Fact]
    public async Task WebRowStaysLast_EvenIfBoosted()
    {
        var web = SearchCoordinator.WebSearch("fatura");
        var usage = new FakeUsage(new() { [web.Target] = 5000 });
        var results = await new SearchCoordinator([new Fixed(File(@"C:\a\fatura.pdf", 994))], usage)
            .SearchAsync("fatura", 8, CancellationToken.None);
        Assert.Equal(ResultKind.WebSearch, results[^1].Kind);
    }

    sealed class SlowRecent(ManualResetEventSlim gate) : Frunner.Launcher.Usage.IUsageBoost
    {
        public int Boost(string target, string query) => 0;
        public IReadOnlyList<LaunchResult> Recent(int max) { gate.Wait(TimeSpan.FromSeconds(5)); return []; }
    }

    [Fact]
    public async Task EmptyQuery_RecentDoesNotBlockCaller()
    {
        // Son açılanların disk denetimi (bağlantısı kopmuş ağ sürücüsü) arayüz iş parçacığını dondurmamalı.
        using var gate = new ManualResetEventSlim();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var task = new SearchCoordinator([new Fixed()], new SlowRecent(gate)).SearchAsync("", 7, CancellationToken.None);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms");
        Assert.False(task.IsCompleted);
        gate.Set();
        Assert.Empty(await task);
    }
}
