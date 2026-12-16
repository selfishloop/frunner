using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Tests;

public sealed class RecentDuplicateTests : IDisposable
{
    // Temp klasörü Ranking'te cezalı; farkı yalnızca "yeni mi" belirlesin diye çıktı klasöründe çalışırız.
    readonly string _dir = Path.Combine(AppContext.BaseDirectory, "recent-" + Guid.NewGuid().ToString("N"));

    public RecentDuplicateTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static LaunchResult Result(string path) =>
        new(ResultKind.File, Path.GetFileName(path), Path.GetDirectoryName(path)!, path, 800);

    [Fact]
    public void RecentlyChangedCopyIsNotCutOffByAlphabeticalOldCopies()
    {
        // Motor eşit puanda yola göre alfabetik verir: 60 eski kopya hedefin önünde.
        var candidates = Enumerable.Range(0, 60).Select(i => Result($@"Z:\artifacts\build-{i:D2}\app.exe")).ToList();
        var target = Path.Combine(_dir, "src", "bin", "Release", "net9.0-windows", "app.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "x");
        candidates.Add(Result(target));

        var result = FileSearchProvider.PreferRecent(candidates);

        Assert.Equal(50, result.Count);
        Assert.Contains(result, r => r.Target == target);
        Assert.True(result.Single(r => r.Target == target).Recent);
    }

    [Fact]
    public void OldFilesAreNotMarkedRecentAndSingleNamesAreNotTouched()
    {
        var old = Path.Combine(_dir, "old.exe");
        var twin = Path.Combine(_dir, "sub", "old.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(twin)!);
        File.WriteAllText(old, "x");
        File.WriteAllText(twin, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-60));
        File.SetLastWriteTimeUtc(twin, DateTime.UtcNow.AddDays(-60));
        var alone = Path.Combine(_dir, "alone.exe");
        File.WriteAllText(alone, "x");

        var result = FileSearchProvider.PreferRecent([Result(old), Result(twin), Result(alone)]);

        Assert.All(result, r => Assert.False(r.Recent)); // eski kopyalar işaretlenmez; adı tek olana bakılmaz
        Assert.Equal(3, result.Count);
    }

    [Fact]
    public void CoordinatorShowsRecentCopyFirstAmongSameNamedFiles()
    {
        var coordinator = new SearchCoordinator([new Fixed(
            [Result(@"Z:\artifacts\a\app.exe") with { Recent = false },
             Result(@"Z:\src\deep\deeper\deepest\app.exe") with { Recent = true }])]);

        var result = coordinator.SearchAsync("app", 10, default).Result;

        Assert.Equal(@"Z:\src\deep\deeper\deepest\app.exe", result[0].Target);
    }

    sealed class Fixed(IReadOnlyList<LaunchResult> items) : IResultProvider
    {
        public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct) => Task.FromResult(items);
    }
}
