using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Tests;

public sealed class AppCatalogProviderTests : IDisposable
{
    readonly string _common = Directory.CreateTempSubdirectory("frunner-sm1-").FullName;
    readonly string _user = Directory.CreateTempSubdirectory("frunner-sm2-").FullName;

    public AppCatalogProviderTests()
    {
        Touch(_common, "Excel.lnk");
        Touch(_common, "Microsoft Edge.lnk");
        Touch(_common, "Uninstall Foo.lnk");
        Touch(_common, "Foo Kaldır.lnk");
        Touch(_common, "readme.txt");
        Touch(Path.Combine(_common, "Geliştirme"), "Visual Studio Code.lnk");
        Touch(_user, "Excel.lnk");                 // aynı ad: ilk kök kazanır
        Touch(_user, "Şirket Portalı.url");
    }

    static void Touch(string dir, string name)
    {
        Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(Path.Combine(dir, name), "");
    }

    public void Dispose()
    {
        Directory.Delete(_common, recursive: true);
        Directory.Delete(_user, recursive: true);
    }

    AppCatalogProvider Provider() => new([_common, _user, Path.Combine(_user, "yok")]);

    [Fact]
    public async Task Query_FindsAppFromFirstRoot()
    {
        var r = Assert.Single(await Provider().QueryAsync("exc", CancellationToken.None));
        Assert.Equal(ResultKind.App, r.Kind);
        Assert.Equal("Excel", r.Title);
        Assert.Equal("Uygulama", r.Subtitle);
        Assert.Equal(Path.Combine(_common, "Excel.lnk"), r.Target);
        Assert.Equal(998, r.Score);
    }

    [Fact]
    public async Task Query_InitialsAndSubfolders() =>
        Assert.Equal("Visual Studio Code", Assert.Single(await Provider().QueryAsync("vsc", CancellationToken.None)).Title);

    [Fact]
    public async Task Query_TurkishFolding() =>
        Assert.Equal("Şirket Portalı", Assert.Single(await Provider().QueryAsync("sirket", CancellationToken.None)).Title);

    [Theory]
    [InlineData("uninstall")]
    [InlineData("kaldir")]
    [InlineData("readme")]
    [InlineData("")]
    public async Task Query_ExcludedOrEmpty_ReturnsNothing(string query) =>
        Assert.Empty(await Provider().QueryAsync(query, CancellationToken.None));

    [Fact]
    public async Task WarmUp_CountsDistinctApps()
    {
        var provider = Provider();
        await provider.WarmUpAsync();
        Assert.Equal(4, provider.Count); // Excel, Microsoft Edge, Visual Studio Code, Şirket Portalı
    }

    [Fact]
    public async Task PackagedApps_AreIncluded_ShortcutWinsOnSameName()
    {
        var provider = new AppCatalogProvider([_common], () =>
        [
            ("Not Defteri", @"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App"),
            ("Excel", @"shell:AppsFolder\Microsoft.Office.EXCEL!App"),        // .lnk'si var: tekrar eklenmez
            ("Uninstall Helper", @"shell:AppsFolder\X!App"),                   // kaldırma öğesi atlanır
        ]);
        var notepad = Assert.Single(await provider.QueryAsync("not", CancellationToken.None));
        Assert.Equal(@"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", notepad.Target);
        Assert.EndsWith("Excel.lnk", Assert.Single(await provider.QueryAsync("excel", CancellationToken.None)).Target);
        Assert.Equal(4, provider.Count); // Excel, Microsoft Edge, Visual Studio Code, Not Defteri
    }

    [Fact]
    public async Task PackagedAppSourceFails_ShortcutsStillLoad()
    {
        var provider = new AppCatalogProvider([_common], () => throw new InvalidOperationException("paket yöneticisi yok"));
        await provider.WarmUpAsync();
        Assert.Equal(3, provider.Count);
    }

    AppCatalogProvider WithStoreApps() => new([_common], () =>
    [
        ("Calculator", @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
        ("Task Manager", @"shell:AppsFolder\Microsoft.Windows.TaskManager!App"),
    ]);

    [Fact]
    public async Task TurkishName_FindsEnglishApp()
    {
        var r = Assert.Single(await WithStoreApps().QueryAsync("hesap", CancellationToken.None));
        Assert.Equal("Calculator", r.Title);
        Assert.Equal("Uygulama · Hesap Makinesi", r.Subtitle);
    }

    [Fact]
    public async Task TurkishName_WithTurkishLetters()
    {
        var r = Assert.Single(await WithStoreApps().QueryAsync("görev", CancellationToken.None));
        Assert.Equal("Task Manager", r.Title);
    }

    [Fact]
    public async Task EnglishNameMatch_KeepsPlainSubtitle()
    {
        var r = Assert.Single(await WithStoreApps().QueryAsync("calc", CancellationToken.None));
        Assert.Equal("Uygulama", r.Subtitle);
    }

    [Fact]
    public void DefaultRoots_IncludeDesktops()
    {
        // Masaüstündeki kısayollar (ör. Codex.lnk) da uygulama sayılmalı.
        var roots = AppCatalogProvider.DefaultRoots();
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), roots);
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), roots);
    }
}
