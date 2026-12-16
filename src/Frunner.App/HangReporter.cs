using System.Diagnostics;
using System.Runtime.InteropServices;
using Frunner.Launcher.Diagnostics;

namespace Frunner.App;

/// <summary>
/// Arayüz donunca (HangMonitor) iz bırakır: %LOCALAPPDATA%\Frunner\hang.log (zaman, son işlem, bellek, iş parçacığı) ve hangs\ altında
/// küçük bir minidump (bütün iş parçacıklarının yığınları; WinDbg/Visual Studio ile Frunner.pdb eşliğinde okunur). En yeni 3 döküm tutulur.
/// Bekçi iş parçacığından çağrılır; arayüz donuk olduğu için yalnızca dosya yazar.
/// </summary>
static class HangReporter
{
    const int MiniDumpNormal = 0x0, MiniDumpWithThreadInfo = 0x1000, MiniDumpWithUnloadedModules = 0x20;

    [DllImport("dbghelp.dll", SetLastError = true)]
    static extern bool MiniDumpWriteDump(IntPtr process, uint processId, IntPtr file, int dumpType, IntPtr exception, IntPtr userStream, IntPtr callback);

    public static void Report(HangReport report)
    {
        try
        {
            var dir = Path.Combine(Frunner.Core.FrunnerPaths.LocalAppData, "Frunner");
            Directory.CreateDirectory(dir);
            var proc = Process.GetCurrentProcess();
            var dump = WriteDump(Path.Combine(dir, "hangs"), proc);
            var version = typeof(HangReporter).Assembly.GetName().Version;
            File.AppendAllText(Path.Combine(dir, "hang.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} DONMA: arayüz {report.Silent.TotalSeconds:F1} sn yanıt vermedi. Son işlem: '{report.LastOperation}' ({report.InOperation.TotalSeconds:F1} sn önce)\r\n" +
                $"  sürüm {version} · özel bellek {proc.PrivateMemorySize64 / 1048576} MB · çalışma kümesi {proc.WorkingSet64 / 1048576} MB · iş parçacığı {proc.Threads.Count} · tutamak {proc.HandleCount}\r\n" +
                $"  döküm: {dump ?? "yazılamadı"}\r\n\r\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    static string? WriteDump(string folder, Process proc)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"hang-{DateTime.Now:yyyyMMdd-HHmmss}.dmp");
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            if (!MiniDumpWriteDump(proc.Handle, (uint)proc.Id, fs.SafeFileHandle.DangerousGetHandle(), MiniDumpNormal | MiniDumpWithThreadInfo | MiniDumpWithUnloadedModules, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero))
                return null;
        }
        foreach (var old in new DirectoryInfo(folder).GetFiles("hang-*.dmp").OrderByDescending(f => f.LastWriteTimeUtc).Skip(3))
        {
            try { old.Delete(); } catch (IOException) { }
        }
        return path;
    }
}
