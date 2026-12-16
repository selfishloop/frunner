using Microsoft.Win32;

namespace Frunner.Launcher.Platform;

/// <summary>
/// Windows'la başlama: HKCU\...\Run altında "Frunner" değeri (yönetici gerekmez). Değer --autostart ile başlatır:
/// uygulama pencere göstermeden tepside açılır. Exe taşınırsa eski kayıt "açık" sayılmaz; her açılışta güncellenir.
/// </summary>
public sealed class Autostart(string keyPath = Autostart.RunKey)
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string Flag = "--autostart";
    const string ValueName = "Frunner";

    public static string CommandFor(string exePath) => $"\"{exePath}\" {Flag}";

    public bool IsEnabledFor(string exePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(ValueName) is string value
               && string.Equals(value, CommandFor(exePath), StringComparison.OrdinalIgnoreCase);
    }

    public void Set(bool enabled, string exePath)
    {
        if (enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            key.SetValue(ValueName, CommandFor(exePath));
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
