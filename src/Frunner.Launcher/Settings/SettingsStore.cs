using System.Text.Json;
using Frunner.Launcher.Platform;

namespace Frunner.Launcher.Settings;

public sealed class SettingsStore(string path)
{
    public static string DefaultPath => Path.Combine(
        Frunner.Core.FrunnerPaths.LocalAppData, "Frunner", "settings.json");

    public AppSettings Load()
    {
        AppSettings? settings = null;
        try
        {
            if (File.Exists(path))
                settings = JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.AppSettings);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }

        settings ??= new AppSettings { Language = "auto" }; // ayar dosyası yok: yeni kurulum, Windows dilini izle
        if (!HotkeySpec.TryParse(settings.Hotkey, out _)) settings.Hotkey = new AppSettings().Hotkey;
        settings.GlowIntensity = Math.Clamp(settings.GlowIntensity, 0, 1.5);
        settings.GlassOpacity = Math.Clamp(settings.GlassOpacity, 0, 0.9);
        settings.Positions ??= [];
        return settings;
    }

    /// <summary>
    /// Dosyayı yeniden okuyup yalnızca verilen değişikliği uygular; kullanıcının dosyada yaptığı diğer düzenlemeler
    /// (Ctrl+, ile Not Defteri) bellekteki eski ayarlarla ezilmez. Diskteki güncel ayarları döndürür.
    /// </summary>
    public AppSettings Update(Action<AppSettings> change)
    {
        var current = Load();
        change(current);
        Save(current);
        return current;
    }

    /// <summary>Konum kaydı: <see cref="Update"/> ile, yalnızca konumlar değişir.</summary>
    public AppSettings UpdatePositions(Action<Dictionary<string, WindowPosition>> change) => Update(s => change(s.Positions));

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings));
        File.Move(temp, path, overwrite: true);
    }
}
