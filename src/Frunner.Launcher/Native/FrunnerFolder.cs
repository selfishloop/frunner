using System.Runtime.InteropServices;
using System.Text;

namespace Frunner.Launcher.Native;

/// <summary>frunner_index_capi.dll (Rust arama motoru, ABI v3) klasör modu işlevleri. DLL'yi boşaltma: süreç boyunca yüklü kalır.</summary>
internal static unsafe class FrunnerFolder
{
    const string Dll = "frunner_index_capi";
    public const int Ok = 0, Timeout = 2, ErrBufferTooSmall = -8;
    public const uint MinAbi = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct Status
    {
        public uint State;          // 0 taranıyor, 1 hazır, 2 yeniden taranıyor
        public uint RootCount, WatchingRoots, ScanOnlyRoots, TruncatedRoots, Reserved;
        public ulong Entries, LastScanMs, Overflows;
    }

    [DllImport(Dll)] static extern uint frunner_abi_version();
    [DllImport(Dll)] static extern int frunner_folder_new(byte* roots, nuint rootsLen, byte* excluded, nuint excludedLen, out IntPtr h);
    [DllImport(Dll)] static extern int frunner_folder_set_roots(IntPtr h, byte* roots, nuint len);
    [DllImport(Dll)] static extern int frunner_folder_set_excluded(IntPtr h, byte* excluded, nuint len);
    [DllImport(Dll)] static extern int frunner_folder_wait_ready(IntPtr h, uint timeoutMs);
    [DllImport(Dll)] static extern int frunner_folder_status(IntPtr h, out Status s);
    [DllImport(Dll)] static extern int frunner_folder_search(IntPtr h, byte* q, nuint qLen, uint max, byte* buf, nuint cap, out nuint len, out uint count);
    [DllImport(Dll)] static extern void frunner_folder_close(IntPtr h);

    /// <summary>DLL yüklenebiliyor ve ABI yeterince yeni mi.</summary>
    public static bool IsAvailable()
    {
        try { return frunner_abi_version() >= MinAbi; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return false; }
    }

    static byte[] Lines(IEnumerable<string> v) => Encoding.UTF8.GetBytes(string.Join('\n', v));

    public static IntPtr Create(IEnumerable<string> roots, IEnumerable<string> excluded)
    {
        var r = Lines(roots); var e = Lines(excluded);
        fixed (byte* pr = r) fixed (byte* pe = e)
            return frunner_folder_new(pr, (nuint)r.Length, pe, (nuint)e.Length, out var h) == Ok ? h : IntPtr.Zero;
    }

    public static bool SetRoots(IntPtr h, IEnumerable<string> roots)
    {
        var r = Lines(roots);
        fixed (byte* p = r) return frunner_folder_set_roots(h, p, (nuint)r.Length) == Ok;
    }

    public static bool SetExcluded(IntPtr h, IEnumerable<string> excluded)
    {
        var e = Lines(excluded);
        fixed (byte* p = e) return frunner_folder_set_excluded(h, p, (nuint)e.Length) == Ok;
    }

    public static bool WaitReady(IntPtr h, uint timeoutMs) => frunner_folder_wait_ready(h, timeoutMs) == Ok;

    public static Status? GetStatus(IntPtr h) => frunner_folder_status(h, out var s) == Ok ? s : null;

    public static void Close(IntPtr h) => frunner_folder_close(h);

    /// <summary>Sonuç: [u32 bayraklar][i32 puan][u32 adLen][u32 yolLen][ad][yol]...; bayraklar &amp; 1 = klasör.</summary>
    public static List<(bool IsDir, int Score, string Name, string Path)> Search(IntPtr h, string query, uint max)
    {
        var q = Encoding.UTF8.GetBytes(query);
        var buf = new byte[64 * 1024];
        for (;;)
        {
            nuint len; uint count; int rc;
            fixed (byte* pq = q) fixed (byte* pb = buf)
                rc = frunner_folder_search(h, pq, (nuint)q.Length, max, pb, (nuint)buf.Length, out len, out count);
            if (rc == ErrBufferTooSmall) { buf = new byte[(int)len]; continue; }
            var res = new List<(bool, int, string, string)>();
            if (rc != Ok) return res; // tutamak kapatılmış
            var b = buf.AsSpan(); int p = 0;
            for (uint i = 0; i < count; i++)
            {
                uint flags = BitConverter.ToUInt32(b[p..]); int score = BitConverter.ToInt32(b[(p + 4)..]);
                int nl = (int)BitConverter.ToUInt32(b[(p + 8)..]), pl = (int)BitConverter.ToUInt32(b[(p + 12)..]);
                p += 16;
                res.Add(((flags & 1) != 0, score, Encoding.UTF8.GetString(b.Slice(p, nl)), Encoding.UTF8.GetString(b.Slice(p + nl, pl))));
                p += nl + pl;
            }
            return res;
        }
    }
}
