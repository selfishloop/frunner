using Frunner.Core;

namespace Frunner.Launcher.Providers;

/// <summary>
/// Windows İngilizce arayüzde uygulama adlarını İngilizce verir; Türkçe kullanıcı "hesap", "görev yöneticisi" diye arar.
/// Anahtar: katlanmış İngilizce ad; değer: gösterilecek Türkçe adlar (eşleştirmede katlanır).
/// </summary>
internal static class AppAliases
{
    static readonly Dictionary<string, string[]> ByFoldedName = new (string English, string[] Turkish)[]
    {
        ("Calculator", ["Hesap Makinesi"]),
        ("Settings", ["Ayarlar"]),
        ("Notepad", ["Not Defteri"]),
        ("Paint", ["Boya"]),
        ("File Explorer", ["Dosya Gezgini", "Gezgin"]),
        ("Task Manager", ["Görev Yöneticisi"]),
        ("Control Panel", ["Denetim Masası"]),
        ("Command Prompt", ["Komut İstemi"]),
        ("Snipping Tool", ["Ekran Alıntısı Aracı", "Ekran Görüntüsü"]),
        ("Camera", ["Kamera"]),
        ("Photos", ["Fotoğraflar"]),
        ("Clock", ["Saat", "Alarm"]),
        ("Weather", ["Hava Durumu"]),
        ("Microsoft Store", ["Mağaza"]),
        ("Calendar", ["Takvim"]),
        ("Mail", ["Posta"]),
        ("Media Player", ["Medya Oynatıcı"]),
        ("Sound Recorder", ["Ses Kaydedici"]),
        ("Sticky Notes", ["Yapışkan Notlar"]),
        ("Registry Editor", ["Kayıt Defteri Düzenleyicisi"]),
        ("Windows Security", ["Windows Güvenliği"]),
        ("Disk Clean-up", ["Disk Temizleme"]),
        ("On-Screen Keyboard", ["Ekran Klavyesi"]),
        ("Services", ["Hizmetler"]),
        ("Event Viewer", ["Olay Görüntüleyicisi"]),
        ("Remote Desktop Connection", ["Uzak Masaüstü Bağlantısı"]),
        ("Character Map", ["Karakter Eşlem"]),
        ("Magnifier", ["Büyüteç"]),
    }.ToDictionary(p => TurkishText.Fold(p.English), p => p.Turkish, StringComparer.Ordinal);

    public static IReadOnlyList<string> For(string appName) =>
        ByFoldedName.TryGetValue(TurkishText.Fold(appName), out var aliases) ? aliases : [];
}
