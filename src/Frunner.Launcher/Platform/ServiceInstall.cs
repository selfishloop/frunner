using Microsoft.Win32;

namespace Frunner.Launcher.Platform;

/// <summary>
/// Hızlı arama servisi (Windows servisi "FrunnerIndex") bu bilgisayarda kurulu mu? Kayıt defterindeki servis anahtarına bakılır:
/// normal kullanıcı okuyabilir, yönetici yetkisi ya da servis denetim yöneticisi gerekmez. Çalışıp çalışmadığını söylemez, yalnızca kurulu olup olmadığını.
/// </summary>
public static class ServiceInstall
{
    public const string ServiceName = "FrunnerIndex";

    /// <summary>Deneme kancası: FRUNNER_SERVICE_INSTALLED=0 ise servis kurulu değilmiş gibi davranılır (iş bilgisayarı durumunu bu makinede denemek için).</summary>
    public static bool IsInstalled(string serviceName = ServiceName)
    {
        if (serviceName == ServiceName && Environment.GetEnvironmentVariable("FRUNNER_SERVICE_INSTALLED") == "0") return false;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName);
            return key is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Dosya arama modu: servis kurulu değilse mod ne seçilmiş olursa olsun "seçili klasörler". Kuruluysa ayar belirler;
    /// ayar hiç seçilmediyse (null = otomatik) servis kullanılır.
    /// </summary>
    public static bool ShouldUseService(bool? foldersOnly, bool serviceInstalled) => serviceInstalled && foldersOnly != true;
}
