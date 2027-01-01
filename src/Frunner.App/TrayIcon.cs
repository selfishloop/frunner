using System.Runtime.InteropServices;

namespace Frunner.App;

public enum TrayCommand { Show = 1, OpenSettings = 2, ToggleAutostart = 3, Quit = 4, Update = 5 }

/// <summary>
/// Bildirim alanı simgesi. Sol tık pencereyi açar; sağ tık menü: Göster, Ayarlar dosyası, Windows'la başlat, Çıkış.
/// Gezgin yeniden başlarsa (TaskbarCreated) simge yeniden eklenir. UI iş parçacığında oluşturulur; pencere yordamı
/// da o iş parçacığında çalışır, komutlar doğrudan çağrılabilir.
/// </summary>
sealed unsafe partial class TrayIcon : IDisposable
{
    const uint WM_NULL = 0, WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_TRAY = 0x8000 + 1;
    const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
    const uint NIN_BALLOONUSERCLICK = 0x0405;
    const uint MF_STRING = 0, MF_CHECKED = 8, MF_SEPARATOR = 0x800;
    const uint TPM_RIGHTBUTTON = 2, TPM_RETURNCMD = 0x100;
    const uint WS_POPUP = 0x80000000;
    const string ClassName = "FrunnerTray";

    static TrayIcon? _current; // pencere yordamı statik (UnmanagedCallersOnly); uygulamada tek simge var

    readonly nint _hwnd;
    readonly uint _taskbarCreated;
    readonly Action<TrayCommand> _onCommand;
    readonly Func<bool> _autostartEnabled;
    readonly Func<string?> _updateVersion;
    NOTIFYICONDATAW _data;

    public TrayIcon(Action<TrayCommand> onCommand, Func<bool> autostartEnabled, string tooltip, Func<string?> updateVersion)
    {
        _updateVersion = updateVersion;
        _onCommand = onCommand;
        _autostartEnabled = autostartEnabled;
        _current = this;

        var instance = GetModuleHandleW(null);
        fixed (char* name = ClassName)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&WndProc,
                hInstance = instance,
                lpszClassName = (nint)name,
            };
            RegisterClassExW(ref wc);
        }
        // Gizli, hiç gösterilmeyen pencere: menünün odak alabilmesi için yalnızca-ileti penceresi değil.
        _hwnd = CreateWindowExW(0, ClassName, "Frunner", WS_POPUP, 0, 0, 0, 0, 0, 0, instance, 0);
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");

        _data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAY,
            // Exe'ye gömülü Frunner simgesi (ApplicationIcon, kaynak kimliği 32512), tepsi boyutunda; yoksa Windows'unki.
            hIcon = LoadImageW(instance, 32512, 1 /* IMAGE_ICON */, GetSystemMetrics(49 /* SM_CXSMICON */),
                        GetSystemMetrics(50 /* SM_CYSMICON */), 0) is var icon and not 0 ? icon : LoadIconW(0, 32512),
        };
        fixed (char* tip = _data.szTip)
            tooltip.AsSpan(0, Math.Min(tooltip.Length, 127)).CopyTo(new Span<char>(tip, 127));
        Add();
    }

    void Add() => Shell_NotifyIconW(NIM_ADD, ref _data);

    public void SetTooltip(string tooltip)
    {
        fixed (char* tip = _data.szTip)
        {
            var span = new Span<char>(tip, 128);
            span.Clear();
            tooltip.AsSpan(0, Math.Min(tooltip.Length, 127)).CopyTo(span);
        }
        Shell_NotifyIconW(NIM_MODIFY, ref _data);
    }

    /// <summary>Tepsi bildirimi; tıklanınca Ayarlar açılır.</summary>
    public void ShowBalloon(string title, string text)
    {
        fixed (char* t = _data.szInfoTitle) Copy(title, new Span<char>(t, 64));
        fixed (char* b = _data.szInfo) Copy(text, new Span<char>(b, 256));
        _data.uFlags |= NIF_INFO;
        Shell_NotifyIconW(NIM_MODIFY, ref _data);
        _data.uFlags &= ~NIF_INFO; // sonraki değişiklikler bildirimi yinelemesin

        static void Copy(string value, Span<char> to)
        {
            to.Clear();
            value.AsSpan(0, Math.Min(value.Length, to.Length - 1)).CopyTo(to);
        }
    }

    void Invoke(TrayCommand command)
    {
        try { _onCommand(command); }
        catch (Exception ex) { CrashLog.Write(ex); } // yönetilmeyen geri çağrıdan istisna kaçarsa süreç düşer
    }

    void ShowMenu()
    {
        var menu = CreatePopupMenu();
        if (_updateVersion() is { } version)
        {
            AppendMenuW(menu, MF_STRING, (nint)TrayCommand.Update, Frunner.Core.Loc.F("{0} sürümünü kur ve yeniden başlat", version));
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
        }
        AppendMenuW(menu, MF_STRING, (nint)TrayCommand.Show, Frunner.Core.Loc.T("Göster"));
        AppendMenuW(menu, MF_STRING, (nint)TrayCommand.OpenSettings, Frunner.Core.Loc.T("Ayarlar"));
        AppendMenuW(menu, MF_STRING | (_autostartEnabled() ? MF_CHECKED : 0), (nint)TrayCommand.ToggleAutostart, Frunner.Core.Loc.T("Windows'la başlat"));
        AppendMenuW(menu, MF_SEPARATOR, 0, null);
        AppendMenuW(menu, MF_STRING, (nint)TrayCommand.Quit, Frunner.Core.Loc.T("Çıkış"));

        GetCursorPos(out var p);
        SetForegroundWindow(_hwnd); // yoksa menü dışına tıklayınca menü kapanmaz
        int id = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, p.X, p.Y, 0, _hwnd, 0);
        PostMessageW(_hwnd, WM_NULL, 0, 0);
        DestroyMenu(menu);
        if (id != 0) Invoke((TrayCommand)id);
    }

    [UnmanagedCallersOnly]
    static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        // Yönetilmeyen geri çağrıdan kaçan istisna süreci iz bırakmadan düşürür: gövdenin tamamı korunur.
        try
        {
            var tray = _current;
            if (tray is not null && hwnd == tray._hwnd)
            {
                if (msg == WM_TRAY)
                {
                    var mouse = (uint)(lParam & 0xFFFF);
                    if (mouse == WM_LBUTTONUP) tray.Invoke(TrayCommand.Show);
                    else if (mouse == WM_RBUTTONUP) tray.ShowMenu();
                    else if (mouse == NIN_BALLOONUSERCLICK) tray.Invoke(TrayCommand.OpenSettings);
                    return 0;
                }
                if (msg == tray._taskbarCreated) { tray.Add(); return 0; } // Gezgin yeniden başladı
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        Shell_NotifyIconW(NIM_DELETE, ref _data);
        DestroyWindow(_hwnd);
        if (ReferenceEquals(_current, this)) _current = null;
    }

    struct POINT { public int X, Y; }

    struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground, lpszMenuName, lpszClassName, hIconSm;
    }

    struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public nint hIcon;
        public fixed char szTip[128];
        public uint dwState, dwStateMask;
        public fixed char szInfo[256];
        public uint uVersion;
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string? name);
    [LibraryImport("user32.dll")] private static partial ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial uint RegisterWindowMessageW(string name);
    [LibraryImport("user32.dll")] private static partial nint LoadIconW(nint instance, nint iconName);
    [LibraryImport("user32.dll")] private static partial nint LoadImageW(nint instance, nint name, uint type, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("shell32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW data);
    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenuW(nint menu, uint flags, nint id, string? text);
    [LibraryImport("user32.dll")] private static partial int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out POINT p);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
}
