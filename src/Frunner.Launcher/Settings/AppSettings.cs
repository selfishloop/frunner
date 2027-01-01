using System.Text.Json.Serialization;

namespace Frunner.Launcher.Settings;

public sealed record WindowPosition(int X, int Y);

public sealed class AppSettings
{
    public string Hotkey { get; set; } = "Ctrl+Space";
    public double GlowIntensity { get; set; } = 0.4;

    /// <summary>Arka plan camının matlığı: 0 çok saydam, 0.9 neredeyse mat. Varsayılan eski tasarım değeri.</summary>
    public double GlassOpacity { get; set; } = 0.30;

    /// <summary>Görünüm teması: "glass" (yarı saydam cam, varsayılan), "dark" (düz koyu), "light" (düz açık).</summary>
    public string Theme { get; set; } = "glass";
    /// <summary>Arayüz dili: "auto" (Windows dili) ya da Loc.Languages kodu. Dosyada hiç yoksa (eski sürümden gelen ayar) "tr": davranış değişmez; ayar dosyası hiç yoksa (yeni kurulum) SettingsStore "auto" verir.</summary>
    public string Language { get; set; } = "tr";

    /// <summary>"chatgpt <soru>" sonrası tarayıcıda Enter'ı Frunner göndersin (ChatGPT adresi soruyu yalnızca kutuya yazıyor).</summary>
    public bool ChatGptAutoSend { get; set; } = true;

    /// <summary>Akıllı arama: önek yazmadan, yazım hatalı ya da doğal cümleyle de doğru aracı bulur (kur, mail, uygulama, hesap).</summary>
    public bool SmartSearch { get; set; } = true;

    /// <summary>Outlook mail araması ("mail ..." ve akıllı mail): kapalıyken eşitleme yan uygulaması çalışmaz, mail sorgularına cevap verilmez.</summary>
    public bool OutlookSearch { get; set; } = true;

    /// <summary>Dosya içeriği araması: seçili klasörlerdeki belgelerin metni indekslenir. Varsayılan kapalı (dosyaları okur).</summary>
    public bool ContentSearch { get; set; }

    /// <summary>İçerik aramasına kod/yapılandırma dosyalarını da kat (.cs .py .cpp .html ...). Varsayılan kapalı: üçüncü taraf kaynaklar indeksi şişirir.</summary>
    public bool ContentSearchCode { get; set; }

    /// <summary>Dosya arama modu: null = otomatik (servis kuruluysa hızlı servis, değilse seçili klasörler); false = hızlı servis; true = servis kullanılmaz, yalnızca seçili klasörler. Servis kurulu değilse her durumda seçili klasörler.</summary>
    public bool? FoldersOnly { get; set; }

    /// <summary>Kullanıcının eklediği klasörler: seçili klasörler modunda (ya da servis yokken) varsayılan klasörlere ek olarak taranır ve canlı izlenir.</summary>
    public List<string> ExtraFolders { get; set; } = [];

    /// <summary>"Seçili klasörler" modunda içi taranmayan klasör adları (her derinlikte; klasörün kendisi bulunur). Eski ayar dosyalarında yoksa varsayılan liste gelir.</summary>
    public List<string> ExcludedFolderNames { get; set; } = [.. Frunner.Launcher.Native.FolderDefaults.ExcludedNames];

    /// <summary>Yeni sürümü GitHub'dan kendiliğinden denetle ve indir (yalnız kurulum paketiyle kurulanlar). Kurulum yine onay ister.</summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>Oturum açılınca Frunner tepside başlasın (HKCU Run). Tepsi menüsünden değiştirilir.</summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>Ekran başına son konum (anahtar: ekran aygıt adı, ör. \\.\DISPLAY1).</summary>
    public Dictionary<string, WindowPosition> Positions { get; set; } = [];

    public WindowPosition? PositionFor(string displayKey) => Positions.TryGetValue(displayKey, out var p) ? p : null;
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class SettingsJsonContext : JsonSerializerContext { }
