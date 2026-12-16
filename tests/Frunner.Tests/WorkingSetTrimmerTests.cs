using System.Diagnostics;
using Frunner.Core;

namespace Frunner.Tests;

public sealed class WorkingSetTrimmerTests
{
    [Fact]
    public void Trim_ReleasesPagesFromThePhysicalWorkingSet()
    {
        if (!OperatingSystem.IsWindows()) return;
        var block = new byte[120 * 1024 * 1024];
        for (int i = 0; i < block.Length; i += 4096) block[i] = 1;   // sayfaları gerçekten dokun: çalışma kümesine girsinler
        var before = Process.GetCurrentProcess().WorkingSet64;
        GC.KeepAlive(block);
        Assert.True(WorkingSetTrimmer.Trim());
        var after = Process.GetCurrentProcess().WorkingSet64;
        Assert.True(after < before - 50 * 1024 * 1024, $"çalışma kümesi {before / 1048576} → {after / 1048576} MB");
    }
}
