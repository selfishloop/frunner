using Windows.Management.Deployment;

namespace Frunner.App;

/// <summary>
/// Başlat menüsünde kısayol dosyası olmayan Store/paketli uygulamalar (Not Defteri, Outlook, WhatsApp, Hesap Makinesi…).
/// Kullanıcı yetkisiyle çalışır; açılış "shell:AppsFolder\AUMID" ile olur.
/// </summary>
static class PackagedApps
{
    public static IEnumerable<(string Name, string Target)> Enumerate()
    {
        var items = new List<(string, string)>();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return items; // GetAppListEntries: Windows 10 2004+
        foreach (var package in new PackageManager().FindPackagesForUser(string.Empty))
        {
            try
            {
                if (package.IsFramework || package.IsResourcePackage) continue;
                foreach (var entry in package.GetAppListEntries()) // yalnızca Başlat'ta görünen girişler
                    items.Add((entry.DisplayInfo.DisplayName, @"shell:AppsFolder\" + entry.AppUserModelId));
            }
            catch (Exception) { } // bozuk/yarım kurulu paket: atla, diğerleri listelensin
        }
        return items;
    }
}
