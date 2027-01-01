using Frunner.Launcher;
using Frunner.Launcher.Icons;

namespace Frunner.Tests;

public class IconTests
{
    static LaunchResult R(ResultKind kind, string target) => new(kind, Path.GetFileName(target), "", target, 900);

    [Theory]
    [InlineData(ResultKind.File, @"C:\a\Teklif.PDF", "ext:.pdf", IconSource.Extension, ".pdf")]
    [InlineData(ResultKind.File, @"C:\a\notlar", "ext:", IconSource.Extension, "")]
    [InlineData(ResultKind.File, @"C:\a\kurulum.exe", @"path:C:\A\KURULUM.EXE", IconSource.File, @"C:\a\kurulum.exe")]
    [InlineData(ResultKind.File, @"C:\a\Kisayol.lnk", @"path:C:\A\KISAYOL.LNK", IconSource.File, @"C:\a\Kisayol.lnk")]
    [InlineData(ResultKind.Folder, @"C:\a\Satınalma", "dir:", IconSource.Directory, "")]
    [InlineData(ResultKind.App, @"C:\SM\Excel.lnk", @"path:C:\SM\EXCEL.LNK", IconSource.File, @"C:\SM\Excel.lnk")]
    [InlineData(ResultKind.App, @"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App",
        @"path:SHELL:APPSFOLDER\MICROSOFT.WINDOWSNOTEPAD_8WEKYB3D8BBWE!APP", IconSource.ShellItem,
        @"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App")]
    public void For_MapsResultToRequest(ResultKind kind, string target, string key, IconSource source, string path) =>
        Assert.Equal(new IconRequest(key, source, path), IconKey.For(R(kind, target)));

    [Theory]
    [InlineData(ResultKind.Calculation, "4")]
    [InlineData(ResultKind.WebSearch, "https://www.google.com/search?q=x")]
    public void For_GlyphKinds_ReturnsNull(ResultKind kind, string target) => Assert.Null(IconKey.For(R(kind, target)));

    [Fact]
    public async Task SameKey_LoadsOnce()
    {
        var cache = new IconCache<string>(8);
        int loads = 0;
        var gate = new TaskCompletionSource<string?>();
        var a = cache.GetOrLoadAsync("k", () => { loads++; return gate.Task; });
        var b = cache.GetOrLoadAsync("k", () => { loads++; return gate.Task; });
        Assert.False(cache.TryGet("k", out _)); // yükleme bitmeden yok
        gate.SetResult("ikon");
        Assert.Equal("ikon", await a);
        Assert.Equal("ikon", await b);
        Assert.Equal(1, loads);
        Assert.True(cache.TryGet("k", out var v));
        Assert.Equal("ikon", v);
    }

    [Fact]
    public async Task NullResult_IsCachedToo()
    {
        // Okunamayan hedef (silinmiş dosya, bozuk kısayol) her çizimde yeniden denenmesin.
        var cache = new IconCache<string>(8);
        int loads = 0;
        await cache.GetOrLoadAsync("k", () => { loads++; return Task.FromResult<string?>(null); });
        await cache.GetOrLoadAsync("k", () => { loads++; return Task.FromResult<string?>(null); });
        Assert.Equal(1, loads);
        Assert.True(cache.TryGet("k", out var v));
        Assert.Null(v);
    }

    [Fact]
    public async Task EvictsLeastRecentlyUsed()
    {
        var cache = new IconCache<string>(2);
        await cache.GetOrLoadAsync("a", () => Task.FromResult<string?>("A"));
        await cache.GetOrLoadAsync("b", () => Task.FromResult<string?>("B"));
        Assert.True(cache.TryGet("a", out _));                      // a yeni kullanıldı
        await cache.GetOrLoadAsync("c", () => Task.FromResult<string?>("C")); // en eski: b
        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("a", out _));
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\appwiz.cpl", "{7b81be6a-ce2b-4676-a29e-eb907a5126c5}")]
    [InlineData("ms-settings:display", "immersivecontrolpanel")]
    [InlineData("exec:rundll32.exe sysdm.cpl,EditEnvironmentVariables", "{BB06C0E4-D293-4f75-8A90-CB05B6477EEE}")]
    public void SystemToolsUseTheirOwnShellIcon(string target, string expected)
    {
        var request = IconKey.For(R(ResultKind.App, target))!;
        Assert.Equal(IconSource.ShellItem, request.Source);
        Assert.Contains(expected, request.Path, StringComparison.OrdinalIgnoreCase);
    }
}
