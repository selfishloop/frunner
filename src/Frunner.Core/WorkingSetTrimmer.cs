using System.Runtime.InteropServices;

namespace Frunner.Core;

/// <summary>
/// Boşta kalan sürecin çalışma kümesini (fiziksel RAM'de tuttuğu sayfalar) Windows'a iade eder. Sayfalar atılmaz: değişmemiş olanlar yedek listeye
/// düşer, tekrar gerekince (kısayola basınca) diskten/yedek listeden yüklenir. Görev Yöneticisi'ndeki "Bellek" sütunu hemen düşer; özel (commit)
/// bellek aynı kalır. GC sıkıştırmasından SONRA çağrılır ki boşalan sayfalar da iade edilsin.
/// </summary>
public static class WorkingSetTrimmer
{
#pragma warning disable SYSLIB1054 // blittable imza; LibraryImport için unsafe gerekir, burada gereksiz
    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetProcessWorkingSetSize(nint process, nint minimum, nint maximum);
#pragma warning restore SYSLIB1054

    /// <summary>Çalışma kümesini daraltır; başarılıysa true. Windows dışında ya da hata olursa sessizce false.</summary>
    public static bool Trim()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1); } // (-1, -1): sayfaları iade et
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}
