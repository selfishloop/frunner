using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Frunner.App;

/// <summary>Tema adları (AppSettings.Theme'de bu metinlerle saklanır).</summary>
static class ThemeNames
{
    public const string Glass = "glass", Dark = "dark", Light = "light";
    public static string Normalize(string? name) => name is Dark or Light ? name : Glass;
}

/// <summary>
/// Arayüzün renkleri, temaya göre. Cam ve Koyu aynı açık-üzeri-koyu renkleri paylaşır (Cam'da ikincil yazılar parlak arka planda
/// okunsun diye biraz daha açık); Açık tema koyu yazı + siyah vurgu katmanları kullanır. ResultRow ve MainWindow buradan okur.
/// </summary>
sealed class Palette
{
    public required string Name { get; init; }
    public required Color Text, TextStrong, Sub, SubSelected, Hint, Placeholder;
    public required Color Accent, Folder, Gear;
    public required Color FieldBg, FieldBorder, Divider;
    public required byte HoverBase; // 255: beyaz katman, 0: siyah katman
    public required Color KeycapBg, KeycapBorder;
    public required Color SelectedBg, SelectedBorder;
    public required Color BandBg, BandBorder, BandIcon, BandText;
    public required Color MailBg, MailBorder, MailIcon, MailChipText;
    public required Color BackdropTint, BackdropFallback;
    public required double TintOpacity;       // 0 = ayarlardaki cam matlığı kullanılır
    public required bool Light;

    public ElementTheme ElementTheme => Light ? Microsoft.UI.Xaml.ElementTheme.Light : Microsoft.UI.Xaml.ElementTheme.Dark;

    public static Palette Current { get; private set; } = For(ThemeNames.Glass);

    public static Palette Select(string? name) => Current = For(ThemeNames.Normalize(name));

    static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    public static SolidColorBrush B(Color c) => new(c);

    static Palette For(string name) => name switch
    {
        ThemeNames.Light => new Palette
        {
            Name = name, Light = true, TintOpacity = 1, HoverBase = 0,
            Text = C(0xFF1B2233), TextStrong = C(0xFF000000), Sub = C(0xFF566077), SubSelected = C(0xFF3F4A62), Hint = C(0xFF3F4A62), Placeholder = C(0xFF6B7488),
            Accent = C(0xFF1D4ED8), Folder = C(0xFFB45309), Gear = C(0xFF566077),
            FieldBg = C(0x0F000000), FieldBorder = C(0x26000000), Divider = C(0x1A000000),
            KeycapBg = C(0x12000000), KeycapBorder = C(0x33000000),
            SelectedBg = C(0x1F2563EB), SelectedBorder = C(0xFF2563EB),
            BandBg = C(0x26F59E0B), BandBorder = C(0x80D97706), BandIcon = C(0xFFB45309), BandText = C(0xFF7C2D12),
            MailBg = C(0x261D4ED8), MailBorder = C(0x801D4ED8), MailIcon = C(0xFF1D4ED8), MailChipText = C(0xFF1D4ED8),
            BackdropTint = C(0xFFF4F6FB), BackdropFallback = C(0xFFF4F6FB),
        },
        ThemeNames.Dark => new Palette
        {
            Name = name, Light = false, TintOpacity = 1, HoverBase = 255,
            Text = C(0xFFF1F5FF), TextStrong = C(0xFFFFFFFF), Sub = C(0xFF9AA6C6), SubSelected = C(0xFFC4CEE8), Hint = C(0xFFC4CEE8), Placeholder = C(0xFF8C98B8),
            Accent = C(0xFF93C5FD), Folder = C(0xFFFBBF24), Gear = C(0xFFA8B4D6),
            FieldBg = C(0x14FFFFFF), FieldBorder = C(0x24FFFFFF), Divider = C(0x1AFFFFFF),
            KeycapBg = C(0x26FFFFFF), KeycapBorder = C(0x4DFFFFFF),
            SelectedBg = C(0x293B82F6), SelectedBorder = C(0xFF60A5FA),
            BandBg = C(0x26F59E0B), BandBorder = C(0x66F59E0B), BandIcon = C(0xFFFBBF24), BandText = C(0xFFFDE68A),
            MailBg = C(0x330F6CBD), MailBorder = C(0x800F6CBD), MailIcon = C(0xFF60A5FA), MailChipText = C(0xFF93C5FD),
            BackdropTint = C(0xFF181B24), BackdropFallback = C(0xFF181B24),
        },
        _ => new Palette // cam
        {
            Name = name, Light = false, TintOpacity = 0, HoverBase = 255,
            Text = C(0xFFF1F5FF), TextStrong = C(0xFFFFFFFF), Sub = C(0xFFA3AFCB), SubSelected = C(0xFFC9D2EA), Hint = C(0xFFC9D2EA), Placeholder = C(0xFF93A0C2),
            Accent = C(0xFF93C5FD), Folder = C(0xFFFBBF24), Gear = C(0xFFB4BFDE),
            FieldBg = C(0x14FFFFFF), FieldBorder = C(0x24FFFFFF), Divider = C(0x1AFFFFFF),
            KeycapBg = C(0x26FFFFFF), KeycapBorder = C(0x4DFFFFFF),
            SelectedBg = C(0x293B82F6), SelectedBorder = C(0xFF60A5FA),
            BandBg = C(0x26F59E0B), BandBorder = C(0x66F59E0B), BandIcon = C(0xFFFBBF24), BandText = C(0xFFFDE68A),
            MailBg = C(0x330F6CBD), MailBorder = C(0x800F6CBD), MailIcon = C(0xFF60A5FA), MailChipText = C(0xFF93C5FD),
            BackdropTint = C(0xFF141C3C), BackdropFallback = C(0xFF121834),
        },
    };
}
