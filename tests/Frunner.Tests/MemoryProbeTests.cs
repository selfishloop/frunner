using Frunner.Launcher.Diagnostics;

namespace Frunner.Tests;

public class MemoryProbeTests
{
    [Fact]
    public void Read_ReturnsConsistentNumbers()
    {
        var keep = new byte[8 * 1024 * 1024]; // en az 8 MB yönetilen bellek
        GC.Collect(); // GetGCMemoryInfo son GC'nin bilgisini verir
        var m = MemoryProbe.Read();
        GC.KeepAlive(keep);
        Assert.True(m.GcHeapMb >= 8, $"yığın {m.GcHeapMb}");
        Assert.True(m.GcCommittedMb >= m.GcHeapMb * 0.5, $"commit {m.GcCommittedMb}");
        Assert.True(m.PrivateMb > m.GcCommittedMb, $"private {m.PrivateMb}");
        Assert.Equal(m.PrivateMb - m.GcCommittedMb, m.NativeMb, 3);
    }
}
