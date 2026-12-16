using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Frunner.Launcher;
using Frunner.Launcher.Icons;

namespace Frunner.App;

/// <summary>
/// Windows'un gösterdiği ikonu (Gezgin ile aynı) BGRA piksellerine çevirir. SHGetFileInfo COM ister: tek bir STA
/// iş parçacığında sırayla çalışır. Uzantı ikonları diske gitmeden (SHGFI_USEFILEATTRIBUTES), Store uygulamaları
/// PIDL üzerinden yüklenir. Okunamayan hedef null döner (satır glif ikonla kalır).
/// </summary>
public sealed unsafe partial class ShellIconLoader : IDisposable
{
    const uint SHGFI_ICON = 0x100, SHGFI_USEFILEATTRIBUTES = 0x10, SHGFI_PIDL = 0x8;
    const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;

    readonly BlockingCollection<(IconRequest Request, TaskCompletionSource<IconPixels?> Done)> _queue = new();

    public ShellIconLoader()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "Frunner.Icons" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public Task<IconPixels?> LoadAsync(IconRequest request)
    {
        var done = new TaskCompletionSource<IconPixels?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { if (!_queue.TryAdd((request, done))) done.SetResult(null); }
        catch (InvalidOperationException) { done.SetResult(null); } // kapanıyor: CompleteAdding sonrası TryAdd fırlatır
        return done.Task;
    }

    public void Dispose() => _queue.CompleteAdding();

    void Run()
    {
        CoInitializeEx(0, 2 /* COINIT_APARTMENTTHREADED */);
        foreach (var (request, done) in _queue.GetConsumingEnumerable())
        {
            var started = Stopwatch.GetTimestamp();
            IconPixels? pixels = null;
            try { pixels = Load(request); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { } // tek bir bozuk ikon kuyruğu durdurmasın
            PerfLog.Record("icon_ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            done.SetResult(pixels);
        }
    }

    static IconPixels? Load(IconRequest r)
    {
        var info = new SHFILEINFOW();
        uint size = (uint)sizeof(SHFILEINFOW);
        nint ok;
        switch (r.Source)
        {
            case IconSource.Extension:
                ok = SHGetFileInfoW("dosya" + r.Path, FILE_ATTRIBUTE_NORMAL, ref info, size, SHGFI_ICON | SHGFI_USEFILEATTRIBUTES);
                break;
            case IconSource.Directory:
                ok = SHGetFileInfoW("klasör", FILE_ATTRIBUTE_DIRECTORY, ref info, size, SHGFI_ICON | SHGFI_USEFILEATTRIBUTES);
                break;
            case IconSource.File:
                ok = SHGetFileInfoW(r.Path, 0, ref info, size, SHGFI_ICON);
                break;
            default: // ShellItem: shell:AppsFolder\AUMID → PIDL
                if (SHParseDisplayName(r.Path, 0, out var pidl, 0, out _) != 0 || pidl == 0) return null;
                try { ok = SHGetFileInfoW(pidl, 0, ref info, size, SHGFI_ICON | SHGFI_PIDL); }
                finally { CoTaskMemFree(pidl); }
                break;
        }
        if (ok == 0 || info.hIcon == 0) return null;
        try { return ToPixels(info.hIcon); }
        finally { DestroyIcon(info.hIcon); }
    }

    static IconPixels? ToPixels(nint icon)
    {
        if (!GetIconInfo(icon, out var ii)) return null;
        try
        {
            if (ii.hbmColor == 0) return null; // tek renkli (çok eski) ikon: glif kalsın
            BITMAP bm;
            if (GetObjectW(ii.hbmColor, sizeof(BITMAP), &bm) == 0) return null;
            int w = bm.bmWidth, h = bm.bmHeight;
            var bgra = new byte[w * h * 4];
            var header = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            var dc = GetDC(0);
            try
            {
                fixed (byte* p = bgra)
                    if (GetDIBits(dc, ii.hbmColor, 0, (uint)h, p, &header, 0) == 0) return null;

                bool hasAlpha = false;
                for (int i = 3; i < bgra.Length && !hasAlpha; i += 4) hasAlpha = bgra[i] != 0;
                if (!hasAlpha)
                {
                    // Alfa kanalı olmayan ikon: saydamlık maskeden (maske 1 = saydam → 32 bit'te beyaz).
                    var mask = new byte[w * h * 4];
                    fixed (byte* m = mask)
                        GetDIBits(dc, ii.hbmMask, 0, (uint)h, m, &header, 0);
                    for (int i = 0; i < bgra.Length; i += 4) bgra[i + 3] = mask[i] == 0 ? (byte)255 : (byte)0;
                }
            }
            finally { ReleaseDC(0, dc); }

            for (int i = 0; i < bgra.Length; i += 4) // WriteableBitmap önceden çarpılmış BGRA ister
            {
                int a = bgra[i + 3];
                if (a == 255) continue;
                bgra[i] = (byte)(bgra[i] * a / 255);
                bgra[i + 1] = (byte)(bgra[i + 1] * a / 255);
                bgra[i + 2] = (byte)(bgra[i + 2] * a / 255);
            }
            return new IconPixels(w, h, bgra);
        }
        finally
        {
            if (ii.hbmColor != 0) DeleteObject(ii.hbmColor);
            if (ii.hbmMask != 0) DeleteObject(ii.hbmMask);
        }
    }

    struct SHFILEINFOW
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;
        public fixed char szDisplayName[260];
        public fixed char szTypeName[80];
    }

    struct ICONINFO { public int fIcon; public uint xHotspot, yHotspot; public nint hbmMask, hbmColor; }
    struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public nint bmBits; }
    struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHGetFileInfoW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SHGetFileInfoW(string path, uint attributes, ref SHFILEINFOW info, uint size, uint flags);
    [LibraryImport("shell32.dll", EntryPoint = "SHGetFileInfoW")]
    private static partial nint SHGetFileInfoW(nint pidl, uint attributes, ref SHFILEINFOW info, uint size, uint flags);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, nint bindContext, out nint pidl, uint sfgaoIn, out uint sfgaoOut);
    [LibraryImport("ole32.dll")] private static partial void CoTaskMemFree(nint p);
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint coInit);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyIcon(nint icon);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetIconInfo(nint icon, out ICONINFO info);
    [LibraryImport("gdi32.dll")] private static partial int GetObjectW(nint obj, int size, void* buffer);
    [LibraryImport("gdi32.dll")] private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* bits, void* info, uint usage);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint obj);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint hwnd, nint dc);
}

/// <summary>İkon önbelleği (256) + yükleyici: aynı ikon bir kez yüklenir, hazırsa hemen verilir.</summary>
public sealed partial class IconService(ShellIconLoader loader) : IDisposable
{
    readonly IconCache<IconPixels> _cache = new(256);

    public IconPixels? TryGet(IconRequest request) => _cache.TryGet(request.Key, out var pixels) ? pixels : null;

    public Task<IconPixels?> LoadAsync(IconRequest request) => _cache.GetOrLoadAsync(request.Key, () => loader.LoadAsync(request));

    public void Dispose() => loader.Dispose();
}
