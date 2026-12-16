using Frunner.Launcher.Platform;
using Microsoft.Win32;

namespace Frunner.Tests;

public sealed class AutostartTests : IDisposable
{
    readonly string _key = @"Software\FrunnerTests\" + Guid.NewGuid().ToString("N");
    const string Exe = @"C:\Uygulamalar\Frunner\Frunner.exe";

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);

    string? Value()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_key);
        return key?.GetValue("Frunner") as string;
    }

    [Fact]
    public void Set_True_RegistersQuotedPathWithFlag()
    {
        var autostart = new Autostart(_key);
        autostart.Set(true, Exe);
        Assert.Equal("\"C:\\Uygulamalar\\Frunner\\Frunner.exe\" --autostart", Value());
        Assert.True(autostart.IsEnabledFor(Exe));
    }

    [Fact]
    public void Set_False_Removes()
    {
        var autostart = new Autostart(_key);
        autostart.Set(true, Exe);
        autostart.Set(false, Exe);
        Assert.Null(Value());
        Assert.False(autostart.IsEnabledFor(Exe));
    }

    [Fact]
    public void MovedExe_IsNotEnabled()
    {
        var autostart = new Autostart(_key);
        autostart.Set(true, @"D:\eski\Frunner.exe");
        Assert.False(autostart.IsEnabledFor(Exe));
    }

    [Fact]
    public void Set_False_WhenMissing_DoesNotThrow() => new Autostart(_key).Set(false, Exe);
}
