using System.Globalization;

namespace Frunner.Launcher;

/// <summary>Ölçüm kaydı (kısayoldan görünme, tuş gecikmesi, bellek). Yalnızca FRUNNER_METRICS=1 iken dosyaya yazar.</summary>
public static class PerfLog
{
    static readonly Lock Gate = new();
    static StreamWriter? _log;

    public static bool EnabledFromEnvironment => Environment.GetEnvironmentVariable("FRUNNER_METRICS") == "1";

    public static void Init(string directory, bool enabled)
    {
        lock (Gate)
        {
            _log?.Dispose();
            _log = null;
            if (!enabled) return;
            Directory.CreateDirectory(directory);
            _log = new StreamWriter(Path.Combine(directory, $"app-{DateTime.Now:yyyyMMdd-HHmmss}.csv")) { AutoFlush = true };
            _log.WriteLine("time,metric,value");
        }
    }

    public static void Record(string metric, double value)
    {
        lock (Gate)
            _log?.WriteLine($"{DateTime.Now:O},{metric},{value.ToString("F2", CultureInfo.InvariantCulture)}");
    }
}
