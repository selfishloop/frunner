using System.Diagnostics;

namespace Frunner.Spike.Shared;

public readonly record struct HotkeySpec(uint Modifiers, uint VirtualKey, string Text)
{
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8;

    /// <summary>"Ctrl+Alt+Space", "Alt+Shift+F", "Win+F2" gibi metinleri çözer.</summary>
    public static HotkeySpec Parse(string text)
    {
        uint mods = 0, vk = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var part = raw.ToUpperInvariant();
            switch (part)
            {
                case "CTRL" or "CONTROL": mods |= MOD_CONTROL; break;
                case "ALT": mods |= MOD_ALT; break;
                case "SHIFT": mods |= MOD_SHIFT; break;
                case "WIN": mods |= MOD_WIN; break;
                case "SPACE": vk = 0x20; break;
                case "ENTER": vk = 0x0D; break;
                case "TAB": vk = 0x09; break;
                case var f when f.Length >= 2 && f[0] == 'F' && int.TryParse(f[1..], out var n) && n is >= 1 and <= 24:
                    vk = (uint)(0x70 + n - 1); break;
                case var c when c.Length == 1 && char.IsAsciiLetterOrDigit(c[0]):
                    vk = c[0]; break;
                default:
                    throw new FormatException($"Tanınmayan tuş: '{raw}'");
            }
        }
        if (vk == 0) throw new FormatException($"Kısayolda ana tuş yok: '{text}'");
        return new HotkeySpec(mods, vk, text);
    }
}

/// <summary>
/// Global kısayolu kendi arka plan iş parçacığında dinler (RegisterHotKey, hWnd = 0).
/// Böylece WPF ve WinUI tamamen aynı yoldan tetiklenir; basış anı Stopwatch
/// zaman damgasıyla geri çağrıya verilir.
/// </summary>
public sealed class HotkeyListener : IDisposable
{
    const uint MOD_NOREPEAT = 0x4000;
    readonly Action<long> _onPressed;
    uint _threadId;

    public bool Registered { get; private set; }
    public HotkeySpec Spec { get; }

    public HotkeyListener(HotkeySpec spec, Action<long> onPressed)
    {
        Spec = spec;
        _onPressed = onPressed;
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "Frunner.Hotkey" };
        thread.Start();
        ready.Wait();
        ready.Dispose();
    }

    void Loop(ManualResetEventSlim ready)
    {
        _threadId = Native.GetCurrentThreadId();
        Registered = Native.RegisterHotKey(0, 1, Spec.Modifiers | MOD_NOREPEAT, Spec.VirtualKey);
        ready.Set();
        if (!Registered) return;

        while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.message == Native.WM_HOTKEY)
                _onPressed(Stopwatch.GetTimestamp());
        }
        Native.UnregisterHotKey(0, 1);
    }

    public void Dispose()
    {
        if (Registered) Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0);
    }
}
