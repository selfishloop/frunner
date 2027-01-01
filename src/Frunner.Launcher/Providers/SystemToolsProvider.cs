using Frunner.Core;

namespace Frunner.Launcher.Providers;

/// <summary>
/// Başlat menüsünde kısayolu olmayan Windows araçları: Denetim Masası öğeleri (.cpl), yönetim konsolları (.msc) ve Ayarlar sayfaları (ms-settings:).
/// "network adapters", "ağ bağdaştırıcıları", "program kaldır", "aygıt yöneticisi", "ortam değişkenleri" gibi Türkçe/İngilizce adlarla bulunur.
/// Gerçek uygulamaların ardında sıralanır (aynı adlı kısayol varsa o önce gelir); yazım hatasına da dayanıklıdır ("adaptors").
/// </summary>
public sealed class SystemToolsProvider : IResultProvider
{
    /// <param name="Title">Gösterilen Türkçe ad.</param>
    /// <param name="English">Altyazıda gösterilen İngilizce ad (Windows İngilizce arayüzdeyse bu görünür).</param>
    /// <param name="Target">Yol, ms-settings: adresi ya da "exec:komut argümanlar".</param>
    /// <param name="Keywords">Ek arama sözcükleri (iki dilde).</param>
    sealed record Tool(string Title, string English, string Target, string[] Keywords);

    static SystemToolsProvider()
    {
        foreach (var t in Tools) Loc.Register(t.Title, t.English); // kullanım geçmişindeki saklı başlıklar dil değişince çevrilebilsin
    }

    static readonly IReadOnlyList<LaunchResult> None = [];

    // Denetim Masası öğelerinin kendi ikonları (kabuk adresi). .cpl dosyasının kendisi yalnızca genel "dişli kâğıt" ikonunu verir.
    const string ControlPanel = @"shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}\0\::";
    const string SettingsApp = @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";

    static readonly Dictionary<string, string> CplIcons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ncpa.cpl"] = "shell:::{7007ACC7-3202-11D1-AAD2-00805FC1270E}",
        ["appwiz.cpl"] = ControlPanel + "{7b81be6a-ce2b-4676-a29e-eb907a5126c5}",
        ["sysdm.cpl"] = ControlPanel + "{BB06C0E4-D293-4f75-8A90-CB05B6477EEE}",
        ["powercfg.cpl"] = ControlPanel + "{025A5937-A6BE-4686-A844-36FE4BEC8B6D}",
        ["inetcpl.cpl"] = ControlPanel + "{A3DD4F92-658A-410F-84FD-6FBBBEF2FFFE}",
        ["firewall.cpl"] = ControlPanel + "{4026492F-2F69-46B8-B9BF-5654FC07E423}",
        ["mmsys.cpl"] = ControlPanel + "{F2DDFC82-8F12-4CDD-B7DC-D4FE1425AA4D}",
        ["main.cpl"] = ControlPanel + "{6C8EEC18-8D75-41B2-A177-8831D59D2D50}",
        ["timedate.cpl"] = ControlPanel + "{E2E7934B-DCE5-43C4-9576-7FE4F75E7480}",
        ["intl.cpl"] = ControlPanel + "{62D8ED13-C9D0-4CE8-A914-47DD628FB1B0}",
        ["nusrmgr.cpl"] = ControlPanel + "{60632754-c523-4b62-b45c-4172da012619}",
    };

    /// <summary>Hedefin kendi ikonu yoksa (ya da genel ikonsa) Windows'un o araç için gösterdiği ikonun kabuk adresi; yoksa null.
    /// Hedefe göre bakılır, böylece "son açılanlar"daki kayıtlar da aynı ikonu alır.</summary>
    public static string? ShellIconFor(string target)
    {
        if (target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)) return SettingsApp;
        if (target.Equals("exec:rundll32.exe sysdm.cpl,EditEnvironmentVariables", StringComparison.OrdinalIgnoreCase)) return CplIcons["sysdm.cpl"];
        return target.EndsWith(".cpl", StringComparison.OrdinalIgnoreCase) && CplIcons.TryGetValue(Path.GetFileName(target), out var icon) ? icon : null;
    }
    const int ScorePenalty = 120; // aynı adla bir uygulama kısayolu varsa o önde kalsın

    static string Sys(string file) => Path.Combine(Environment.SystemDirectory, file);

    static readonly Tool[] Tools =
    [
        // ---- Denetim Masası (.cpl)
        new("Ağ Bağlantıları", "Network Connections", Sys("ncpa.cpl"), ["ağ bağdaştırıcıları", "network adapters", "adapter settings", "ethernet", "wifi adaptörü", "ağ kartı", "ağ adaptörü", "bağdaştırıcı ayarları"]),
        new("Programlar ve Özellikler", "Programs and Features", Sys("appwiz.cpl"), ["program kaldır", "uninstall a program", "program ekle kaldır", "yazılım kaldır", "add remove programs"]),
        new("Sistem Özellikleri", "System Properties", Sys("sysdm.cpl"), ["gelişmiş sistem ayarları", "advanced system settings", "bilgisayar adı", "computer name", "performans ayarları"]),
        new("Ortam Değişkenleri", "Environment Variables", "exec:rundll32.exe sysdm.cpl,EditEnvironmentVariables", ["environment variables", "path değişkeni", "env", "ortam değişkenlerini düzenle"]),
        new("Güç Seçenekleri", "Power Options", Sys("powercfg.cpl"), ["power plan", "güç planı", "uyku", "sleep", "güç ayarları"]),
        new("İnternet Seçenekleri", "Internet Options", Sys("inetcpl.cpl"), ["internet options", "proxy", "ağ geçidi", "tarayıcı seçenekleri"]),
        new("Windows Defender Güvenlik Duvarı", "Windows Defender Firewall", Sys("firewall.cpl"), ["güvenlik duvarı", "firewall", "gelen bağlantılar", "port aç"]),
        new("Ses", "Sound", Sys("mmsys.cpl"), ["sound", "hoparlör", "mikrofon", "kayıt cihazları", "playback devices", "ses aygıtları"]),
        new("Fare Özellikleri", "Mouse Properties", Sys("main.cpl"), ["mouse", "fare", "imleç hızı", "çift tıklama"]),
        new("Tarih ve Saat", "Date and Time", Sys("timedate.cpl"), ["date and time", "saat ayarı", "saat dilimi", "time zone"]),
        new("Bölge", "Region", Sys("intl.cpl"), ["region", "dil ve bölge", "sayı biçimi", "ondalık ayırıcı", "regional settings"]),
        new("Kullanıcı Hesapları", "User Accounts", Sys("nusrmgr.cpl"), ["user accounts", "hesap türünü değiştir", "kullanıcı ekle"]),
        // ---- Yönetim konsolları (.msc)
        new("Aygıt Yöneticisi", "Device Manager", Sys("devmgmt.msc"), ["device manager", "sürücü", "driver", "donanım"]),
        new("Disk Yönetimi", "Disk Management", Sys("diskmgmt.msc"), ["disk management", "bölüm", "partition", "sürücü harfi", "disk bölümü"]),
        new("Bilgisayar Yönetimi", "Computer Management", Sys("compmgmt.msc"), ["computer management", "yönetim"]),
        new("Yerel Kullanıcılar ve Gruplar", "Local Users and Groups", Sys("lusrmgr.msc"), ["local users and groups", "kullanıcı ve grup", "kullanıcı yönetimi"]),
        new("Yerel Güvenlik İlkesi", "Local Security Policy", Sys("secpol.msc"), ["local security policy", "güvenlik ilkesi", "parola ilkesi"]),
        new("Grup İlkesi Düzenleyicisi", "Group Policy Editor", Sys("gpedit.msc"), ["group policy", "grup ilkesi", "gpedit"]),
        new("Sertifikalar", "Certificate Manager", Sys("certmgr.msc"), ["certificates", "sertifika yöneticisi"]),
        new("Paylaşılan Klasörler", "Shared Folders", Sys("fsmgmt.msc"), ["shared folders", "paylaşımlar", "ağ paylaşımı"]),
        new("Performans İzleyicisi", "Performance Monitor", Sys("perfmon.msc"), ["performance monitor", "sayaçlar"]),
        new("Gelişmiş Güvenlik Özellikli Güvenlik Duvarı", "Firewall with Advanced Security", Sys("wf.msc"), ["advanced firewall", "gelişmiş güvenlik duvarı", "gelen kuralları", "inbound rules"]),
        // ---- Programlar
        new("Sistem Yapılandırması", "System Configuration (msconfig)", Sys("msconfig.exe"), ["msconfig", "system configuration", "önyükleme", "boot"]),
        new("Sistem Bilgisi", "System Information", Sys("msinfo32.exe"), ["system information", "msinfo", "donanım bilgisi"]),
        new("Windows Özellikleri", "Windows Features", Sys("optionalfeatures.exe"), ["windows features", "özellikleri aç veya kapat", "hyper-v", "wsl özelliği"]),
        new("ODBC Veri Kaynakları", "ODBC Data Sources (64-bit)", Sys("odbcad32.exe"), ["odbc", "veri kaynakları", "data sources"]),
        new("Bileşen Hizmetleri", "Component Services", Sys("comexp.msc"), ["component services", "dcom"]),
        // ---- Ayarlar sayfaları (ms-settings:)
        new("Ağ ve İnternet ayarları", "Settings: Network & internet", "ms-settings:network", ["network settings", "ağ ayarları", "internet ayarı"]),
        new("Wi-Fi ayarları", "Settings: Wi-Fi", "ms-settings:network-wifi", ["wifi", "kablosuz", "wireless", "bilinen ağlar", "wi-fi şifresi"]),
        new("Ethernet ayarları", "Settings: Ethernet", "ms-settings:network-ethernet", ["ethernet", "kablolu ağ", "ip adresi", "dns"]),
        new("VPN ayarları", "Settings: VPN", "ms-settings:network-vpn", ["vpn"]),
        new("Proxy ayarları", "Settings: Proxy", "ms-settings:network-proxy", ["proxy", "vekil sunucu"]),
        new("Bluetooth ve cihazlar", "Settings: Bluetooth & devices", "ms-settings:bluetooth", ["bluetooth", "cihaz ekle", "add device"]),
        new("Yazıcılar ve tarayıcılar", "Settings: Printers & scanners", "ms-settings:printers", ["printers", "yazıcı ekle", "tarayıcı", "printer"]),
        new("Ekran ayarları", "Settings: Display", "ms-settings:display", ["display", "çözünürlük", "resolution", "ölçekleme", "monitör", "ekran çözünürlüğü"]),
        new("Ses ayarları", "Settings: Sound", "ms-settings:sound", ["sound settings", "ses düzeyi", "volume", "çıkış cihazı"]),
        new("Bildirimler", "Settings: Notifications", "ms-settings:notifications", ["notifications", "bildirim ayarları", "rahatsız etme", "focus assist"]),
        new("Gece ışığı", "Settings: Night light", "ms-settings:nightlight", ["night light", "mavi ışık"]),
        new("Güç ve pil", "Settings: Power & battery", "ms-settings:powersleep", ["battery", "pil", "ekran zaman aşımı", "uyku ayarı"]),
        new("Depolama", "Settings: Storage", "ms-settings:storagesense", ["storage", "disk temizliği", "depolama alanı", "geçici dosyalar"]),
        new("Yüklü uygulamalar", "Settings: Installed apps", "ms-settings:appsfeatures", ["installed apps", "uygulama kaldır", "uygulamalar ve özellikler"]),
        new("Varsayılan uygulamalar", "Settings: Default apps", "ms-settings:defaultapps", ["default apps", "varsayılan tarayıcı", "dosya türü"]),
        new("Başlangıç uygulamaları", "Settings: Startup apps", "ms-settings:startupapps", ["startup apps", "başlangıç programları", "açılışta çalışanlar"]),
        new("Windows Update", "Settings: Windows Update", "ms-settings:windowsupdate", ["güncelleştirme", "güncelleme", "windows güncelle", "updates"]),
        new("Gizlilik ve güvenlik", "Settings: Privacy & security", "ms-settings:privacy", ["privacy", "gizlilik", "konum", "kamera izni", "mikrofon izni"]),
        new("Kişiselleştirme", "Settings: Personalization", "ms-settings:personalization", ["personalization", "arka plan", "duvar kağıdı", "tema", "karanlık mod", "dark mode"]),
        new("Görev çubuğu ayarları", "Settings: Taskbar", "ms-settings:taskbar", ["taskbar", "görev çubuğu"]),
        new("Dil ve bölge ayarları", "Settings: Language & region", "ms-settings:regionlanguage", ["language", "dil ekle", "klavye düzeni", "türkçe klavye", "keyboard layout"]),
        new("Tarih ve saat ayarları", "Settings: Date & time", "ms-settings:dateandtime", ["date time settings", "otomatik saat", "saat dilimi"]),
        new("Hakkında (cihaz bilgisi)", "Settings: About", "ms-settings:about", ["about", "bilgisayar adı", "pc name", "windows sürümü", "işlemci", "ram miktarı", "seri numarası", "device specifications"]),
        new("Mobil etkin nokta", "Settings: Mobile hotspot", "ms-settings:network-mobilehotspot", ["hotspot", "internet paylaş", "mobile hotspot"]),
        new("Uçak modu", "Settings: Airplane mode", "ms-settings:network-airplanemode", ["airplane mode", "flight mode"]),
        new("Klavye ayarları", "Settings: Keyboard", "ms-settings:easeofaccess-keyboard", ["keyboard", "ekran klavyesi ayarı", "yapışkan tuşlar", "sticky keys"]),
        new("Fare ve dokunmatik yüzey", "Settings: Mouse & touchpad", "ms-settings:mousetouchpad", ["touchpad", "dokunmatik", "fare ayarları", "kaydırma yönü"]),
    ];

    /// <summary>Her aracın aranabilir adları (ham, katlanmış, puan düşüşü): başlık, İngilizce ad, anahtar sözcükler, dosya adı. Bir kez hesaplanır.</summary>
    static readonly (string Raw, string Folded, int Penalty)[][] Names =
    [
        .. Tools.Select(t =>
        {
            var list = new List<(string, string, int)> { (t.Title, TurkishText.Fold(t.Title), 0), (t.English, TurkishText.Fold(t.English), 0) };
            foreach (var k in t.Keywords) list.Add((k, TurkishText.Fold(k), 20)); // anahtar sözcük başlıktan biraz geride
            if (Path.IsPathRooted(t.Target)) { var b = Path.GetFileNameWithoutExtension(t.Target); list.Add((b, TurkishText.Fold(b), 20)); } // "ncpa", "devmgmt", "msinfo32"
            return list.ToArray();
        }),
    ];

    /// <summary>Yazım hatası toleransı için her aracın katlanmış sözcük havuzu: bir kez hesaplanır (her tuşta yeniden kurmak yazma gecikmesini şişiriyordu).</summary>
    static readonly string[][] FuzzyPools =
    [
        .. Tools.Select(t => t.Keywords.Prepend(t.Title).Prepend(t.English)
            .SelectMany(s => TurkishText.Fold(s).Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(w => w.Length >= 4).Distinct().ToArray()),
    ];

    public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2) return Task.FromResult(None);
        var results = new List<LaunchResult>();
        var foldedQuery = TurkishText.Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries); // bir kez
        for (int i = 0; i < Tools.Length; i++)
        {
            var tool = Tools[i];
            var score = Match(Names[i], FuzzyPools[i], foldedQuery);
            if (score < 0) continue;
            // Araç adları yalnız Türkçe ve İngilizce: Türkçe ve English'te altyazı öbür adı da gösterir, diğer dillerde İngilizce ad yeter.
            var (title, other) = Loc.IsTurkish ? (tool.Title, tool.English) : (tool.English, Loc.Code == "en" ? tool.Title : null);
            var subtitle = other is null ? Loc.T("Sistem") : Loc.T("Sistem") + " · " + other;
            results.Add(new LaunchResult(ResultKind.App, title, subtitle, tool.Target, score - ScorePenalty));
        }
        return Task.FromResult<IReadOnlyList<LaunchResult>>(results);
    }

    /// <summary>Başlık, İngilizce ad ve anahtar sözcüklerin en iyi puanı; bulunamazsa sözcük bazında yazım hatası toleransı. Bulunamazsa -1.</summary>
    static int Match((string Raw, string Folded, int Penalty)[] names, string[] pool, string[] terms)
    {
        int best = -1;
        foreach (var (raw, folded, penalty) in names)
        {
            var s = Scoring.Score(raw, folded, terms);
            if (s >= 0) best = Math.Max(best, s - penalty);
        }
        if (best >= 0) return best;
        return FuzzyMatches(pool, terms) ? 500 : -1;
    }

    /// <summary>Sorgunun her sözcüğü (4+ harf), aynı ilk harfle ve 1-2 hatayla bir ad/anahtar sözcüğündeki bir sözcüğe benziyorsa ("adaptors" → "adapters").</summary>
    static bool FuzzyMatches(string[] pool, string[] words)
    {
        if (words.Length == 0 || words.Any(w => w.Length < 4)) return false;
        return words.All(q => pool.Any(p => p[0] == q[0] && (p == q || Fuzzy.IsClose(q, p) && Fuzzy.Distance(q, p, Fuzzy.Allowed(Math.Max(q.Length, p.Length))) <= Fuzzy.Allowed(Math.Max(q.Length, p.Length)))));
    }
}
