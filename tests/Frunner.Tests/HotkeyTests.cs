using Frunner.Launcher.Platform;

namespace Frunner.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Space", 0x2u, 0x20u)]
    [InlineData("Alt+Shift+F12", 0x1u | 0x4u, 0x7Bu)]
    [InlineData("ctrl + alt + K", 0x2u | 0x1u, (uint)'K')]
    [InlineData("Win+F2", 0x8u, 0x71u)]
    public void Parse(string text, uint modifiers, uint vk)
    {
        var spec = HotkeySpec.Parse(text);
        Assert.Equal(modifiers, spec.Modifiers);
        Assert.Equal(vk, spec.VirtualKey);
    }

    [Theory]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Hiper")]
    [InlineData("")]
    [InlineData("Ctrl+Alt")]
    public void TryParse_Invalid(string text) => Assert.False(HotkeySpec.TryParse(text, out _));

    [Fact]
    public void Register_Taken_ReportsNotRegistered()
    {
        var spec = HotkeySpec.Parse("Ctrl+Alt+Shift+F24");
        using var first = new HotkeyListener(spec, _ => { });
        using var second = new HotkeyListener(spec, _ => { });
        Assert.True(first.Registered);
        Assert.False(second.Registered);
    }

    [Theory]
    [InlineData(true, false, false, false, 0x20u, "Ctrl+Space")]
    [InlineData(false, true, true, false, 0x7Bu, "Alt+Shift+F12")]
    [InlineData(true, true, false, false, (uint)'K', "Ctrl+Alt+K")]
    [InlineData(false, false, false, true, (uint)'2', "Win+2")]
    [InlineData(false, false, false, false, 0x78u, "F9")]          // F tuşu tek başına olabilir
    public void FromKeys_Formats(bool ctrl, bool alt, bool shift, bool win, uint vk, string text)
    {
        var spec = HotkeySpec.FromKeys(ctrl, alt, shift, win, vk);
        Assert.NotNull(spec);
        Assert.Equal(text, spec.Value.Text);
        Assert.Equal(HotkeySpec.Parse(text), spec.Value);
    }

    [Theory]
    [InlineData(false, false, false, false, (uint)'K')]  // tek harf: her yazışta açılırdı
    [InlineData(true, false, false, false, 0x11u)]       // yalnızca Ctrl
    [InlineData(true, false, false, false, 0x2Eu)]       // Delete: desteklenmiyor
    [InlineData(false, false, true, false, (uint)'K')]   // yalnızca Shift: büyük harf yazarken açılırdı
    [InlineData(false, false, true, false, 0x20u)]       // Shift+Space
    public void FromKeys_Rejects(bool ctrl, bool alt, bool shift, bool win, uint vk) =>
        Assert.Null(HotkeySpec.FromKeys(ctrl, alt, shift, win, vk));

    [Fact]
    public void Dispose_ReleasesHotkey_SoItCanBeRegisteredAgain()
    {
        var spec = HotkeySpec.Parse("Ctrl+Alt+Shift+F24");
        var first = new HotkeyListener(spec, _ => { });
        Assert.True(first.Registered, "Ctrl+Alt+Shift+F24 bu makinede boş olmalı");
        first.Dispose();
        using var second = new HotkeyListener(spec, _ => { });
        Assert.True(second.Registered);
    }}
