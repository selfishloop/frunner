using System.Runtime.InteropServices;

namespace Frunner.Spike.Glow;

/// <summary>
/// Ana pencerenin arkasında duran, tıklamaları geçiren, etkinleşmeyen saydam katman penceresi (WS_EX_LAYERED).
/// Işık halesini ve 2px degrade kenarı bir kez bir bitmap'e çizer, UpdateLayeredWindow ile gösterir.
/// Pencerenin kendi dikdörtgeni dışına taşan ışık WinUI penceresinin içinden çizilemediği için ayrı pencere.
/// </summary>
sealed unsafe partial class GlowWindow : IDisposable
{
    public const int MarginDip = 60;

    readonly nint _hwnd;
    int _width, _height;
    double _intensity = 0.4; // kullanıcının seçtiği (2026-09-28)

    /// <summary>Hale yoğunluğu çarpanı (0 = yalnızca ince kenar, 1 = önceki denemenin gücü). Değişince yeniden çizilir.</summary>
    public double Intensity
    {
        get => _intensity;
        set { _intensity = Math.Clamp(value, 0, 1.5); _width = 0; }
    }
    nint _bitmap, _memDc;

    public GlowWindow()
    {
        var instance = GetModuleHandleW(null);
        var className = "FrunnerGlow";
        fixed (char* name = className)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = GetProcAddress(GetModuleHandleW("user32.dll"), "DefWindowProcW"),
                hInstance = instance,
                lpszClassName = (nint)name,
            };
            RegisterClassExW(ref wc);
        }
        _hwnd = CreateWindowExW(
            WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST,
            className, "", WS_POPUP, 0, 0, 1, 1, 0, 0, instance, 0);
    }

    /// <summary>Paneli (ekran pikseli) çevreleyen haleyi hazırlar; yalnızca boyut ya da DPI değişince çağrılır.</summary>
    public void Render(int panelWidth, int panelHeight, double scale, int cornerRadius)
    {
        int margin = (int)(MarginDip * scale);
        int w = panelWidth + 2 * margin, h = panelHeight + 2 * margin;
        if (w == _width && h == _height && _bitmap != 0) return;
        FreeBitmap();
        (_width, _height) = (w, h);

        var screen = GetDC(0);
        _memDc = CreateCompatibleDC(screen);
        var info = new BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32,
        };
        _bitmap = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
        ReleaseDC(0, screen);
        SelectObject(_memDc, _bitmap);

        var pixels = new Span<uint>((void*)bits, w * h);
        double cx = w / 2.0, cy = h / 2.0, hw = panelWidth / 2.0, hh = panelHeight / 2.0, r = cornerRadius;
        double ring = 1.5 * scale, s1 = 8 * scale, s2 = 22 * scale;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                // Yuvarlak dikdörtgene işaretli uzaklık (içeride negatif).
                double qx = Math.Abs(x + 0.5 - cx) - (hw - r), qy = Math.Abs(y + 0.5 - cy) - (hh - r);
                double d = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0))
                           + Math.Min(Math.Max(qx, qy), 0) - r;

                // Kenar yumuşatma: iç kenarda ve halkanın dış kenarında yarım piksellik geçiş (köşelerde tırtık olmasın).
                double outside = Math.Clamp(d + 0.5, 0, 1);          // 0: panelin içi (cam temiz kalsın)
                double inRing = Math.Clamp(ring - d + 0.5, 0, 1);    // 1: kenar çizgisinin üstü
                double halo = _intensity * (0.30 * Math.Exp(-(d * d) / (2 * s1 * s1)) + 0.16 * Math.Exp(-(d * d) / (2 * s2 * s2)));
                double a = outside * Math.Max(0.70 * inRing, d > 0 ? halo : 0);
                a = Math.Clamp(a, 0, 1);

                // Degrade: sol üst mavi (#60A5FA) → sağ alt mor (#A78BFA)
                double t = (x + y) / (double)(w + h);
                double red = 96 + (167 - 96) * t, green = 165 + (139 - 165) * t, blue = 250;
                byte A = (byte)(a * 255);
                pixels[y * w + x] = (uint)(A << 24 | (byte)(red * a) << 16 | (byte)(green * a) << 8 | (byte)(blue * a));
            }
        }
    }

    /// <summary>Haleyi, panel penceresinin hemen altına (z sırası) ve etrafına yerleştirip gösterir.</summary>
    public void ShowBehind(nint panelHwnd, int panelX, int panelY, double scale)
    {
        int margin = (int)(MarginDip * scale);
        var dst = new POINT { x = panelX - margin, y = panelY - margin };
        var size = new SIZE { cx = _width, cy = _height };
        var src = new POINT();
        var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
        UpdateLayeredWindow(_hwnd, 0, ref dst, ref size, _memDc, ref src, 0, ref blend, ULW_ALPHA);
        SetWindowPos(_hwnd, panelHwnd, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public void Hide() => ShowWindow(_hwnd, 0);

    void FreeBitmap()
    {
        if (_memDc != 0) DeleteDC(_memDc);
        if (_bitmap != 0) DeleteObject(_bitmap);
        (_memDc, _bitmap) = (0, 0);
    }

    public void Dispose()
    {
        FreeBitmap();
        DestroyWindow(_hwnd);
    }

    /// <summary>
    /// Pencerenin ekranda GÖRÜNEN sınırı. Kenarlıklı pencerelerde GetWindowRect / MoveAndResize görünmeyen kenarlık
    /// paylarını da içerir; hale onlara göre konursa kenardan kayar ve köşelerde boşluk/tırtık oluşur.
    /// </summary>
    public static (int X, int Y, int Width, int Height) VisibleBounds(nint hwnd)
    {
        RECT r;
        DwmGetWindowAttribute(hwnd, 9, &r, sizeof(RECT)); // DWMWA_EXTENDED_FRAME_BOUNDS
        return (r.left, r.top, r.right - r.left, r.bottom - r.top);
    }

    struct RECT { public int left, top, right, bottom; }
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint hwnd, uint attr, void* value, int size);

    /// <summary>Windows 11: yuvarlak köşe ve DWM kenarını kaldır (kenarı hale bitmap'i çiziyor).</summary>
    public static void StylePanel(nint hwnd)
    {
        int round = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(hwnd, 33, &round, sizeof(int));
        uint none = 0xFFFFFFFE; // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(hwnd, 34, &none, sizeof(uint));
    }

    const uint WS_POPUP = 0x80000000;
    const uint WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;
    const uint ULW_ALPHA = 2;
    const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

    [StructLayout(LayoutKind.Sequential)]
    struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground, lpszMenuName, lpszClassName, hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    struct POINT { public int x, y; }
    struct SIZE { public int cx, cy; }
    struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string? name);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf8)] private static partial nint GetProcAddress(nint module, string name);
    [LibraryImport("user32.dll")] private static partial ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint hwnd, int cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateLayeredWindow(nint hwnd, nint dstDc, ref POINT dst, ref SIZE size, nint srcDc, ref POINT src, uint key, ref BLENDFUNCTION blend, uint flags);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint hwnd, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint obj);
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint hwnd, uint attr, void* value, int size);
}
