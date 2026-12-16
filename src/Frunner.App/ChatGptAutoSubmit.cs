using System.Diagnostics;
using System.Runtime.InteropServices;
using Frunner.Plugins.Assistant;

namespace Frunner.App;

/// <summary>
/// ChatGPT'nin "?q=" adresi (giriş yapılmış hesapta) soruyu yalnızca kutuya yazar, göndermez. Tarayıcı açıldıktan sonra önde
/// ChatGPT sekmesi gelince ve sayfa soruyu doldurunca bir kez Enter gönderir. Güvenlik: yalnızca öndeki pencere bir tarayıcı
/// ve başlığında ChatGPT varsa; kullanıcı o sırada yazıyorsa beklenir; pencere değişmişse hiçbir şey yapılmaz.
/// </summary>
static partial class ChatGptAutoSubmit
{
    const int FindTimeoutMs = 12_000, PageFillDelayMs = 1_800, MinIdleMs = 400, MaxIdleWaitMs = 3_000;
    const byte VK_RETURN = 0x0D;
    const uint KEYEVENTF_KEYUP = 0x2;

    public static async Task RunAsync()
    {
        try
        {
            var started = Stopwatch.GetTimestamp();
            nint window = 0;
            while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < FindTimeoutMs)
            {
                var foreground = GetForegroundWindow();
                if (IsChatGptBrowser(foreground)) { window = foreground; break; }
                await Task.Delay(150);
            }
            if (window == 0) return; // tarayıcı ChatGPT'ye gelmedi: hiçbir tuş basılmaz

            await Task.Delay(PageFillDelayMs); // sayfa yüklenip soru kutuya yazılsın

            for (int waited = 0; IdleMs() < MinIdleMs && waited < MaxIdleWaitMs; waited += 200) await Task.Delay(200); // yazıyorsa bekle
            if (GetForegroundWindow() != window || !IsChatGptBrowser(window)) return;

            keybd_event(VK_RETURN, 0, 0, 0);
            keybd_event(VK_RETURN, 0, KEYEVENTF_KEYUP, 0);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            // pencere/süreç kapandı: sessizce vazgeç
        }
    }

    static unsafe bool IsChatGptBrowser(nint hwnd)
    {
        if (hwnd == 0) return false;
        char* title = stackalloc char[256];
        int length = GetWindowTextW(hwnd, title, 256);
        GetWindowThreadProcessId(hwnd, out var pid);
        using var process = Process.GetProcessById((int)pid);
        return BrowserWindow.IsChatGpt(new string(title, 0, Math.Max(0, length)), process.ProcessName);
    }

    static uint IdleMs()
    {
        var info = new LASTINPUTINFO { cbSize = 8 };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.dwTime) : uint.MaxValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize, dwTime; }

    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static unsafe partial int GetWindowTextW(nint hwnd, char* text, int max);
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetLastInputInfo(ref LASTINPUTINFO info);
    [LibraryImport("user32.dll")] private static partial void keybd_event(byte vk, byte scan, uint flags, nuint extra);
}
