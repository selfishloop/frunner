using System.Diagnostics;

namespace Frunner.Launcher.Diagnostics;

/// <summary>Private bellek ve onun .NET yığını / yerel (WinUI, DirectX, SQLite, ikon…) ayrımı, MB.</summary>
public readonly record struct MemorySnapshot(double PrivateMb, double GcHeapMb, double GcCommittedMb, double WorkingSetMb = 0)
{
    public double NativeMb => PrivateMb - GcCommittedMb;
}

public static class MemoryProbe
{
    public static MemorySnapshot Read()
    {
        var gc = GC.GetGCMemoryInfo();
        using var process = Process.GetCurrentProcess();
        const double Mb = 1024 * 1024;
        return new MemorySnapshot(process.PrivateMemorySize64 / Mb, gc.HeapSizeBytes / Mb, gc.TotalCommittedBytes / Mb, process.WorkingSet64 / Mb);
    }
}
