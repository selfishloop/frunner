using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// Rust arama motorunun (frunner_index_capi.dll) C# tarafından uçtan uca denemesi.
//   golden <dll> <girdi.tsv> <sorgular.txt> <çıktı.tsv> [--max N]   altın çıktı (frunner-index golden ile aynı biçim)
//   bench  <dll> <girdi.tsv> <sorgular.txt> [--rounds N]             bellek ve süre (P/Invoke ve çözme dahil)
Console.OutputEncoding = Encoding.UTF8;
if (args.Length < 4 || args[0] is not ("golden" or "bench"))
{
    Console.WriteLine("kullanım: golden|bench <dll> <tsv> <sorgular> [<çıktı>] [--max N|--rounds N]");
    return 1;
}

var dll = Path.GetFullPath(args[1]);
NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, (name, _, _) => name == Native.Lib ? NativeLibrary.Load(dll) : 0);
if (Native.frunner_abi_version() != 1) { Console.WriteLine("ABI sürümü uyuşmuyor"); return 2; }

var handle = Probe.Load(args[2], out long rows, out double loadMs);
var queries = File.ReadLines(args[3]).Select(q => q.Trim()).Where(q => q.Length > 0).ToList();

string? Opt(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

if (args[0] == "golden")
{
    int max = int.TryParse(Opt("--max"), out var m) ? m : 50;
    using var w = new StreamWriter(args[4], false, new UTF8Encoding(false));
    w.Write("query\trank\tid\tscore\tname\n");
    foreach (var q in queries)
    {
        int rank = 0;
        foreach (var h in Probe.Search(handle, q, max)) w.Write($"{q}\t{++rank}\t{h.Id}\t{h.Score}\t{h.Name}\n");
    }
    Console.WriteLine($"{rows:N0} satır yüklendi ({loadMs:F0} ms) · {queries.Count} sorgu -> {args[4]}");
    return 0;
}

for (int i = 0; i < 2; i++) foreach (var q in queries) Probe.Search(handle, q, 50); // ısınma
int rounds = int.TryParse(Opt("--rounds"), out var r) ? r : 8;
var full = new List<double>(); var fullShort = new List<double>(); var fullLong = new List<double>();
for (int round = 0; round < rounds; round++)
    foreach (var q in queries)
    {
        var sw = Stopwatch.StartNew();
        Probe.Search(handle, q, 50);
        var ms = sw.Elapsed.TotalMilliseconds;
        full.Add(ms);
        (q.Replace(" ", "").Length < 3 ? fullShort : fullLong).Add(ms);
    }
var key1 = new List<double>(); var next = new List<double>();
for (int round = 0; round < rounds; round++)
    foreach (var q in queries.Where(q => q.IndexOf(' ') < 0))
        for (int len = 1; len <= q.Length; len++)
        {
            var sw = Stopwatch.StartNew();
            Probe.Search(handle, q[..len], 50);
            (len == 1 ? key1 : next).Add(sw.Elapsed.TotalMilliseconds);
        }
Native.frunner_wait_idle(handle);
Native.frunner_stats(handle, out var st);
using var p = Process.GetCurrentProcess();
static double P(List<double> v, double q) { v.Sort(); return v.Count == 0 ? 0 : v[(int)Math.Floor((v.Count - 1) * q)]; }
string Row(string name, List<double> v) => $"{name,-26} p50 {P(v, 0.5):F2} ms · p95 {P(v, 0.95):F2} ms · n={v.Count}";
Console.WriteLine($"{rows:N0} satır · yükleme (TSV ayrıştırma + Rust kuruluş) {loadMs:F0} ms · {Environment.ProcessorCount} çekirdek");
Console.WriteLine($"Rust tabanı {st.BaseTotalBytes / 1048576.0:F1} MB · {st.BaseTotalBytes / Math.Max(1.0, st.Records):F1} bayt/kayıt · süreç özel {p.PrivateMemorySize64 / 1048576.0:F0} MB (C# tamponları dahil)");
Console.WriteLine(Row("tam tarama (tümü)", full));
Console.WriteLine(Row("  <3 harf", fullShort));
Console.WriteLine(Row("  >=3 harf", fullLong));
Console.WriteLine(Row("yazarken tuş #1", key1));
Console.WriteLine(Row("yazarken sonraki tuşlar", next));
Native.frunner_close(handle);
return 0;

static unsafe class Probe
{
    [ThreadStatic] static byte[]? t_buffer;

    public static nint Load(string tsv, out long rows, out double ms)
    {
        var sw = Stopwatch.StartNew();
        Native.frunner_new(null, 0, null, 0, out var h);
        rows = 0;
        foreach (var line in File.ReadLines(tsv).Skip(1))
        {
            var f = line.Split('\t', 4);
            if (f.Length < 4) continue;
            var name = Encoding.UTF8.GetBytes(f[3]);
            fixed (byte* n = name)
            {
                var rc = Native.frunner_bulk_add(h, uint.Parse(f[0]), uint.Parse(f[1]), n, (nuint)name.Length, ushort.Parse(f[2]));
                if (rc < 0) throw new InvalidOperationException($"bulk_add hata {rc}: {LastError()}");
            }
            rows++;
        }
        var fin = Native.frunner_bulk_finish(h);
        if (fin < 0) throw new InvalidOperationException($"bulk_finish hata {fin}: {LastError()}");
        ms = sw.Elapsed.TotalMilliseconds;
        return h;
    }

    static string LastError()
    {
        var buf = new byte[512];
        fixed (byte* b = buf)
        {
            Native.frunner_last_error(b, (nuint)buf.Length, out var len);
            return Encoding.UTF8.GetString(buf, 0, (int)Math.Min(len, (nuint)buf.Length));
        }
    }

    public static List<(uint Id, int Score, string Name, string Path)> Search(nint h, string query, int max)
    {
        var q = Encoding.UTF8.GetBytes(query);
        var buf = t_buffer ??= new byte[256 * 1024];
        nuint len; uint count; int rc;
        fixed (byte* qp = q)
        {
            while (true)
            {
                fixed (byte* bp = buf) rc = Native.frunner_search(h, qp, (nuint)q.Length, (uint)max, bp, (nuint)buf.Length, out len, out count);
                if (rc != Native.ErrBufferTooSmall) break;
                buf = t_buffer = new byte[(int)len];
            }
        }
        if (rc < 0) throw new InvalidOperationException($"search hata {rc}: {LastError()}");
        var result = new List<(uint, int, string, string)>((int)count);
        var span = buf.AsSpan(0, (int)len);
        int pos = 0;
        for (uint i = 0; i < count; i++)
        {
            uint id = BitConverter.ToUInt32(span[pos..]);
            int score = BitConverter.ToInt32(span[(pos + 4)..]);
            int nl = (int)BitConverter.ToUInt32(span[(pos + 8)..]), pl = (int)BitConverter.ToUInt32(span[(pos + 12)..]);
            pos += 16;
            result.Add((id, score, Encoding.UTF8.GetString(span.Slice(pos, nl)), Encoding.UTF8.GetString(span.Slice(pos + nl, pl))));
            pos += nl + pl;
        }
        return result;
    }
}

static unsafe class Native
{
    public const string Lib = "frunner_index_capi";
    public const int ErrBufferTooSmall = -8;

    [StructLayout(LayoutKind.Sequential)]
    public struct FrunnerStats
    {
        public ulong Records, BaseRecords, BaseDeleted, DeltaLive, DeltaDead, Compactions;
        public uint Compacting, BaseMapped;
        public ulong BasePrivateBytes, BaseTotalBytes, LastCompactionMs, LastCompactionPeakExtraBytes;
    }

    [DllImport(Lib)] public static extern uint frunner_abi_version();
    [DllImport(Lib)] public static extern int frunner_last_error(byte* buf, nuint cap, out nuint len);
    [DllImport(Lib)] public static extern int frunner_new(byte* dir, nuint dirLen, byte* stem, nuint stemLen, out nint h);
    [DllImport(Lib)] public static extern int frunner_bulk_add(nint h, uint id, uint parent, byte* name, nuint len, ushort flags);
    [DllImport(Lib)] public static extern int frunner_bulk_finish(nint h);
    [DllImport(Lib)] public static extern void frunner_close(nint h);
    [DllImport(Lib)] public static extern int frunner_search(nint h, byte* q, nuint qLen, uint max, byte* buf, nuint cap, out nuint len, out uint count);
    [DllImport(Lib)] public static extern int frunner_stats(nint h, out FrunnerStats stats);
    [DllImport(Lib)] public static extern int frunner_wait_idle(nint h);
}
