using Frunner.Launcher;

namespace Frunner.Tests;

public sealed class LaunchAdminTests
{
    static LaunchResult R(ResultKind kind, string target) => new(kind, "x", "", target, 0);

    [Theory]
    [InlineData(ResultKind.App, @"C:\Windows\System32\cmd.exe", true)]
    [InlineData(ResultKind.App, @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Windows PowerShell\Windows PowerShell.lnk", true)]
    [InlineData(ResultKind.File, @"C:\Windows\System32\services.msc", true)]
    [InlineData(ResultKind.File, @"D:\tools\kur.PS1", true)]
    [InlineData(ResultKind.App, @"shell:AppsFolder\Microsoft.Foo_8wekyb3d8bbwe!App", false)]  // bilinmeyen Store uygulaması: runas yok
    [InlineData(ResultKind.File, @"C:\Users\x\rapor.docx", false)]                                       // belge: yönetici anlamsız
    [InlineData(ResultKind.Folder, @"C:\Windows\System32", false)]
    [InlineData(ResultKind.Web, "https://chatgpt.com/?q=a", false)]
    [InlineData(ResultKind.Mail, "ABC", false)]
    [InlineData(ResultKind.Calculation, "42", false)]
    public void CanRunAsAdmin_OnlyForRunnableFiles(ResultKind kind, string target, bool expected) =>
        Assert.Equal(expected, Launch.CanRunAsAdmin(R(kind, target)));

    [Fact]
    public void AdminTarget_MapsKnownStoreApps_ToWindowsAppsAlias_OnlyWhenAliasExists()
    {
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "pwsh.exe");
        var target = Launch.AdminTarget(R(ResultKind.App, @"shell:AppsFolder\Microsoft.PowerShell_8wekyb3d8bbwe!App"));
        Assert.Equal(File.Exists(alias) ? alias : null, target);
    }

    [Fact]
    public void OpenAsAdmin_ReturnsFalse_WithoutStartingAnything_ForNonRunnableResults()
    {
        Assert.False(Launch.OpenAsAdmin(R(ResultKind.Folder, @"C:\Windows")));
        Assert.False(Launch.OpenAsAdmin(R(ResultKind.File, @"C:\x\a.docx")));
    }
}
