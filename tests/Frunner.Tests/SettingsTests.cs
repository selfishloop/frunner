using Frunner.Launcher;
using Frunner.Launcher.Settings;

namespace Frunner.Tests;

public sealed class SettingsTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("frunner-settings-").FullName;
    string PathOf(string name) => Path.Combine(_dir, name);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Language_NewInstall_IsAuto_ButExistingSettingsFileWithoutIt_StaysTurkish_AndRoundTrips()
    {
        Assert.Equal("auto", new SettingsStore(PathOf("yok-dil.json")).Load().Language); // yeni kurulum: Windows dilini izler

        File.WriteAllText(PathOf("eski.json"), "{\"Hotkey\":\"Ctrl+Space\"}"); // dil anahtarı olmayan eski ayar dosyası
        Assert.Equal("tr", new SettingsStore(PathOf("eski.json")).Load().Language); // davranış değişmez

        var store = new SettingsStore(PathOf("dil.json"));
        store.Update(s => s.Language = "en");
        Assert.Equal("en", new SettingsStore(PathOf("dil.json")).Load().Language);
    }

    [Fact]
    public void Load_Missing_ReturnsDefaults()
    {
        var s = new SettingsStore(PathOf("yok.json")).Load();
        Assert.Equal("Ctrl+Space", s.Hotkey);
        Assert.Equal(0.4, s.GlowIntensity);
        Assert.Empty(s.Positions);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var store = new SettingsStore(PathOf("a.json"));
        var s = new AppSettings { Hotkey = "Alt+Shift+F12", GlowIntensity = 0.7 };
        s.Positions["DISPLAY1"] = new WindowPosition(100, 200);
        store.Save(s);

        var loaded = store.Load();
        Assert.Equal("Alt+Shift+F12", loaded.Hotkey);
        Assert.Equal(0.7, loaded.GlowIntensity);
        Assert.Equal(new WindowPosition(100, 200), loaded.PositionFor("DISPLAY1"));
        Assert.False(File.Exists(PathOf("a.json.tmp")));
    }

    [Fact]
    public void PositionFor_UnknownDisplay_ReturnsNull() =>
        Assert.Null(new AppSettings().PositionFor("\\\\.\\DISPLAY9"));

    [Theory]
    [InlineData("{ bozuk json")]
    [InlineData("")]
    [InlineData("null")]
    public void Load_Corrupt_ReturnsDefaults(string content)
    {
        File.WriteAllText(PathOf("b.json"), content);
        Assert.Equal("Ctrl+Space", new SettingsStore(PathOf("b.json")).Load().Hotkey);
    }

    [Fact]
    public void Load_InvalidValues_AreRepaired()
    {
        File.WriteAllText(PathOf("c.json"), """{ "Hotkey": "Ctrl+Hiper", "GlowIntensity": 9 }""");
        var s = new SettingsStore(PathOf("c.json")).Load();
        Assert.Equal("Ctrl+Space", s.Hotkey);
        Assert.Equal(1.5, s.GlowIntensity);
    }

    [Theory]
    [InlineData(100, 100, 100, 100)]      // sığıyor: aynen
    [InlineData(-500, 100, 0, 100)]       // soldan taşmış
    [InlineData(1800, 900, 1320, 580)]    // sağ alttan taşmış (alan 1920x1080, pencere 600x500)
    [InlineData(5000, -300, 1320, 0)]     // başka ekrandaydı
    public void ClampToArea(int x, int y, int ex, int ey) =>
        Assert.Equal((ex, ey), WindowPlacement.ClampToArea(x, y, 600, 500, 0, 0, 1920, 1080));

    [Fact]
    public void UpdatePositions_KeepsEditsMadeOnDisk()
    {
        var store = new SettingsStore(PathOf("s.json"));
        var inMemory = store.Load();
        store.Save(new AppSettings { Hotkey = "Alt+Shift+F12" }); // kullanıcı Not Defteri'nde değiştirdi

        var merged = store.UpdatePositions(p => p["DISPLAY1"] = new WindowPosition(10, 20));

        var reloaded = store.Load();
        Assert.Equal("Alt+Shift+F12", reloaded.Hotkey);
        Assert.Equal(new WindowPosition(10, 20), reloaded.PositionFor("DISPLAY1"));
        Assert.Equal("Alt+Shift+F12", merged.Hotkey);
        Assert.Equal("Ctrl+Space", inMemory.Hotkey);
    }

    [Fact]
    public void StartWithWindows_DefaultsToTrue_AndRoundTrips()
    {
        var store = new SettingsStore(PathOf("sw.json"));
        Assert.True(store.Load().StartWithWindows);
        store.Update(s => s.StartWithWindows = false);
        Assert.False(store.Load().StartWithWindows);
    }

    [Fact]
    public void GlassOpacity_DefaultsToOldDesign_AndIsClamped()
    {
        Assert.Equal(0.30, new AppSettings().GlassOpacity);
        File.WriteAllText(PathOf("g.json"), """{ "GlassOpacity": 5 }""");
        Assert.Equal(0.9, new SettingsStore(PathOf("g.json")).Load().GlassOpacity);
        File.WriteAllText(PathOf("g.json"), """{ "GlassOpacity": -1 }""");
        Assert.Equal(0, new SettingsStore(PathOf("g.json")).Load().GlassOpacity);
    }

    [Fact]
    public void Theme_DefaultsToGlass_AndSurvivesUpdate()
    {
        var store = new SettingsStore(PathOf("t.json"));
        Assert.Equal("glass", store.Load().Theme);
        store.Update(s => s.Theme = "light");
        Assert.Equal("light", new SettingsStore(PathOf("t.json")).Load().Theme);
    }

    [Fact]
    public void Update_KeepsEditsMadeOnDisk()
    {
        var store = new SettingsStore(PathOf("u.json"));
        store.Save(new AppSettings { Hotkey = "Alt+Shift+F12" }); // kullanıcı Not Defteri'nde değiştirdi
        var merged = store.Update(s => s.StartWithWindows = false);
        Assert.Equal("Alt+Shift+F12", merged.Hotkey);
        Assert.Equal("Alt+Shift+F12", store.Load().Hotkey);
    }
}
