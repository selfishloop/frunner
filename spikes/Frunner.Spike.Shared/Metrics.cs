using System.Diagnostics;
using System.Globalization;

namespace Frunner.Spike.Shared;

/// <summary>
/// Ölçümleri bellekte tutar ve %LOCALAPPDATA%\Frunner\spikes\{ad}-{zaman}.csv dosyasına yazar.
/// tools/compare.ps1 bu dosyalardan medyan ve p95 çıkarır.
/// </summary>
public static class Metrics
{
    static readonly Lock Gate = new();
    static readonly Dictionary<string, List<double>> Samples = [];
    static StreamWriter? _log;

    public static string Name { get; private set; } = "spike";
    public static string? LogPath { get; private set; }

    public static void Init(string name)
    {
        Name = name;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Frunner", "spikes");
        Directory.CreateDirectory(dir);
        LogPath = Path.Combine(dir, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        _log = new StreamWriter(LogPath) { AutoFlush = true };
        _log.WriteLine("time,metric,value");
    }

    public static void Record(string metric, double value)
    {
        lock (Gate)
        {
            if (!Samples.TryGetValue(metric, out var list)) Samples[metric] = list = [];
            list.Add(value);
            _log?.WriteLine($"{DateTime.Now:O},{metric},{value.ToString("F2", CultureInfo.InvariantCulture)}");
        }
    }

    public static double? Median(string metric)
    {
        lock (Gate)
        {
            if (!Samples.TryGetValue(metric, out var list) || list.Count == 0) return null;
            var sorted = list.Order().ToArray();
            return sorted[(sorted.Length - 1) / 2];
        }
    }

    public static double? Last(string metric)
    {
        lock (Gate) return Samples.TryGetValue(metric, out var list) && list.Count > 0 ? list[^1] : null;
    }

    public static double MsSinceProcessStart()
    {
        using var p = Process.GetCurrentProcess();
        return (DateTime.Now - p.StartTime).TotalMilliseconds;
    }

    public static void SampleMemory()
    {
        using var p = Process.GetCurrentProcess();
        p.Refresh();
        Record("ws_mb", p.WorkingSet64 / 1048576.0);
        Record("private_mb", p.PrivateMemorySize64 / 1048576.0);
    }

    static string F(double? v, string unit) => v is null ? "–" : $"{v.Value:F1} {unit}";

    public static string StatusLine(int itemCount) =>
        $"{Name} · {itemCount:N0} öğe · açılış {F(Last("startup_ms"), "ms")} · " +
        $"kısayol med {F(Median("hotkey_ms"), "ms")} · tuş med {F(Median("type_ms"), "ms")} · " +
        $"bellek {F(Last("ws_mb"), "MB")}";
}
