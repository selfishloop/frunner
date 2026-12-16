using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Tests;

public sealed class RankingSideFileTests
{
    static LaunchResult File(string path, int score = 800) =>
        new(ResultKind.File, Path.GetFileName(path), Path.GetDirectoryName(path)!, path, score);

    [Theory]
    [InlineData(@"D:\p\bin\Release\App.pdb")]
    [InlineData(@"D:\p\bin\Release\App.dll")]
    [InlineData(@"D:\p\bin\Release\App.deps.json")]
    [InlineData(@"D:\p\bin\Release\App.runtimeconfig.json")]
    public void SideFilesRankBelowTheSameNamedRealFile(string side)
    {
        var exe = File(@"D:\p\bin\Release\App.exe");
        Assert.True(Ranking.Adjust(exe, "app") > Ranking.Adjust(File(side), "app"));
    }

    [Fact]
    public void SideFilePenaltyIsDroppedWhenTheQueryNamesTheExtension()
    {
        var dll = File(@"D:\p\bin\Release\App.dll");
        Assert.Equal(dll.Score, Ranking.Adjust(dll, "app.dll"));
        Assert.Equal(dll.Score, Ranking.Adjust(dll, "dll"));
        Assert.Equal(dll.Score - Ranking.SideFilePenalty, Ranking.Adjust(dll, "app"));
    }

    [Fact]
    public void ExecutableRanksAboveSameScoredFolderAndFolderAboveSideFiles()
    {
        var folder = new LaunchResult(ResultKind.Folder, "app", @"D:\p", @"D:\p\app", 800);
        var exe = File(@"D:\p\app.exe");
        Assert.True(Ranking.Adjust(exe, "app") > Ranking.Adjust(folder, "app"));
        Assert.True(Ranking.Adjust(folder, "app") > Ranking.Adjust(File(@"D:\p\app.dll"), "app"));
        Assert.True(Ranking.Adjust(folder, "app") < Ranking.Adjust(File(@"D:\p\app.txt"), "app")); // klasör düz dosyanın da gerisinde
    }

    [Fact]
    public async Task CoordinatorPutsExecutableFirstThenFolderThenBuildSideFiles()
    {
        var coordinator = new SearchCoordinator([new Fixed([
            File(@"D:\p\bin\Release\App.pdb"),
            File(@"D:\p\bin\Release\App.dll"),
            File(@"D:\p\bin\Release\App.exe"),
            new LaunchResult(ResultKind.Folder, "App", @"D:\p", @"D:\p\App", 800)])]);

        var result = await coordinator.SearchAsync("app", 10, default);

        Assert.Equal(@"D:\p\bin\Release\App.exe", result[0].Target);
        Assert.Equal(@"D:\p\App", result[1].Target);
        var targets = result.Select(r => r.Target).ToList();
        Assert.True(targets.IndexOf(@"D:\p\bin\Release\App.dll") > 1);
        Assert.True(targets.IndexOf(@"D:\p\bin\Release\App.pdb") > 1);
    }

    sealed class Fixed(IReadOnlyList<LaunchResult> items) : IResultProvider
    {
        public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct) => Task.FromResult(items);
    }
}
