using System.Runtime.InteropServices;

namespace Frunner.App;

/// <summary>Pencere yardımcıları: DPI, öne getirme, sürükleme, imleç konumu, ekran adı.</summary>
static unsafe partial class Win32
{

    public static double GetScale(nint hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>Ekranın kendi ölçeği (pencere henüz başka ekrandayken hedef ekranın boyutunu hesaplamak için).</summary>
    public static double GetMonitorScale(nint monitor) =>
        GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out var dpi, out _) == 0 && dpi != 0 ? dpi / 96.0 : 1.0;

    /// <summary>
    /// Konum hafızasının anahtarı: ekran aygıt adı (\.\DISPLAY1). HMONITOR değeri yeniden başlatma, uyku ya da
    /// dock değişiminde değişebilir; aygıt adı kalıcıdır.
    /// </summary>
    public static string MonitorKey(nint monitor)
    {
        var info = new MONITORINFOEXW { cbSize = (uint)sizeof(MONITORINFOEXW) };
        if (!GetMonitorInfoW(monitor, ref info)) return monitor.ToString();
        return new string(info.szDevice);
    }

    public static void ForceForeground(nint hwnd) => SetForegroundWindow(hwnd);

    public static (int X, int Y) CursorPosition()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    struct POINT { public int X, Y; }
    struct RECT { public int Left, Top, Right, Bottom; }
    struct MONITORINFOEXW
    {
        public uint cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
        public fixed char szDevice[32];
    }

    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial short VkKeyScanExW(ushort ch, nint layout);
    [LibraryImport("user32.dll")] private static partial nint GetKeyboardLayout(uint threadId);

    /// <summary>Etkin klavye düzeninde ',' tuşunun sanal tuş kodu (Türkçe Q düzeninde ABD'deki 188 değil).</summary>
    /// <summary>
    /// Basılan tuş, şu an öndeki pencerenin klavye düzeninde   karakterini mi üretiyor? (Düzen sonradan değişse ya da dil/düzen
    /// ikilisi farklı olsa da doğru; CommaKey yalnızca bu iş parçacığının düzenine bakıyordu.) Bulamazsa ABD kodu 188 de kabul.
    /// </summary>
    public static bool IsCommaKey(int virtualKey)
    {
        if (virtualKey == 188) return true;
        uint thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        nint layout = GetKeyboardLayout(thread);
        uint ch = MapVirtualKeyExW((uint)virtualKey, 2 /* MAPVK_VK_TO_CHAR */, layout) & 0x7FFFFFFF;
        return ch == ',' || virtualKey == CommaKey();
    }

    [LibraryImport("user32.dll")] private static partial uint MapVirtualKeyExW(uint code, uint mapType, nint layout);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    public static int CommaKey() => VkKeyScanExW((ushort)',', GetKeyboardLayout(0)) is var v and not -1 ? v & 0xFF : 188;
    [LibraryImport("shcore.dll")] private static partial int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfoW(nint monitor, ref MONITORINFOEXW info);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out POINT p);
}
