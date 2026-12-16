using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Frunner.Launcher.Platform;

public readonly record struct HotkeySpec(uint Modifiers, uint VirtualKey, string Text)
{
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8;

    /// <summary>"Ctrl+Space", "Alt+Shift+F12", "Win+F2" gibi metinleri çözer.</summary>
    public static HotkeySpec Parse(string text) =>
        TryParse(text, out var spec) ? spec : throw new FormatException($"Tanınmayan kısayol: '{text}'");

    public static bool TryParse(string text, out HotkeySpec spec)
    {
        spec = default;
        uint mods = 0, vk = 0;
        foreach (var raw in (text ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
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
                    return false; // boş parça ("Ctrl+") ya da bilinmeyen tuş
            }
        }
        if (vk == 0) return false;
        spec = new HotkeySpec(mods, vk, text!);
        return true;
    }

    /// <summary>
    /// Ayarlar penceresinde basılan tuşlardan kısayol. Tek harf, yalnızca Shift ya da yalnızca değiştirici kabul
    /// edilmez (her yazışta açılırdı); F tuşları değiştiricisiz olabilir. Ctrl, Alt ya da Win gerekir. Uygun değilse null.
    /// </summary>
    public static HotkeySpec? FromKeys(bool ctrl, bool alt, bool shift, bool win, uint virtualKey)
    {
        bool function = virtualKey is >= 0x70 and <= 0x87;
        string? key = virtualKey switch
        {
            0x20 => "Space",
            0x0D => "Enter",
            0x09 => "Tab",
            >= 0x70 and <= 0x87 => "F" + (virtualKey - 0x6F),
            >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
            _ => null,
        };
        if (key is null || (!ctrl && !alt && !win && !function)) return null;

        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        parts.Add(key);
        return Parse(string.Join('+', parts));
    }
}

/// <summary>
/// Global kısayolu kendi arka plan iş parçacığında dinler (RegisterHotKey, hWnd = 0); basış anının
/// Stopwatch zaman damgası geri çağrıya verilir. Kısayol başka uygulamadaysa Registered = false.
/// </summary>
public sealed partial class HotkeyListener : IDisposable
{
    const uint MOD_NOREPEAT = 0x4000, WM_HOTKEY = 0x0312, WM_QUIT = 0x0012;

    readonly Action<long> _onPressed;
    uint _threadId;
    readonly Thread _thread;

    public bool Registered { get; private set; }
    public HotkeySpec Spec { get; }

    public HotkeyListener(HotkeySpec spec, Action<long> onPressed)
    {
        Spec = spec;
        _onPressed = onPressed;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "Frunner.Hotkey" };
        _thread.Start();
        ready.Wait();
    }

    void Loop(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        Registered = RegisterHotKey(0, 1, Spec.Modifiers | MOD_NOREPEAT, Spec.VirtualKey);
        ready.Set();
        if (!Registered) return;
        while (GetMessageW(out var msg, 0, 0, 0) > 0)
            if (msg.message == WM_HOTKEY) _onPressed(Stopwatch.GetTimestamp());
        UnregisterHotKey(0, 1);
    }

    /// <summary>Kısayolu bırakır ve bırakılmasını bekler (en fazla 1 sn): hemen ardından aynı kısayol yeniden alınabilir.</summary>
    public void Dispose()
    {
        if (!Registered) return;
        PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(1));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public nint hwnd; public uint message; public nuint wParam; public nint lParam; public uint time; public int ptX, ptY; }

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint hWnd, int id, uint modifiers, uint vk);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint hWnd, int id);
    [LibraryImport("user32.dll")] private static partial int GetMessageW(out MSG msg, nint hWnd, uint min, uint max);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessageW(uint threadId, uint msg, nuint wParam, nint lParam);
    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();
}
