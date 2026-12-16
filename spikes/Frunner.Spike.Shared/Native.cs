using System.Runtime.InteropServices;

namespace Frunner.Spike.Shared;

// Spike için elle yazılmış minimum P/Invoke. Asıl uygulamada CsWin32'ye geçilecek.
internal static partial class Native
{
    public const uint WM_HOTKEY = 0x0312;
    public const uint WM_QUIT = 0x0012;

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint hWnd, int id);

    [LibraryImport("user32.dll")]
    public static partial int GetMessageW(out MSG msg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostThreadMessageW(uint idThread, uint msg, nuint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    public static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint hWnd);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}

/// <summary>İki arayüzün de kullandığı küçük pencere yardımcıları.</summary>
public static class Win32
{
    public static bool ForceForeground(nint hwnd) => Native.SetForegroundWindow(hwnd);

    public static double GetScale(nint hwnd)
    {
        var dpi = Native.GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>Windows 11'de yuvarlak köşe ister (Windows 10'da sessizce etkisiz).</summary>
    public static void RoundCorners(nint hwnd)
    {
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        int round = 2; // DWMWCP_ROUND
        _ = Native.DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }
}
