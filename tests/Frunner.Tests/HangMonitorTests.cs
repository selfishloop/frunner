using Frunner.Launcher.Diagnostics;

namespace Frunner.Tests;

public sealed class HangMonitorTests
{
    long _now = 1_000_000;
    readonly List<HangReport> _reports = [];

    HangMonitor Make(double thresholdSec = 6) => new(_reports.Add, TimeSpan.FromSeconds(thresholdSec), () => _now);

    void Tick(HangMonitor m, int seconds, bool beat)
    {
        for (int i = 0; i < seconds; i++) { _now += 1000; if (beat) m.Beat(); m.Check(); }
    }

    [Fact]
    public void Heartbeats_NeverReport()
    {
        var m = Make();
        Tick(m, 60, beat: true);
        Assert.Empty(_reports);
    }

    [Fact]
    public void MissingBeats_ReportOnce_AfterThreshold_WithLastOperation()
    {
        var m = Make();
        Tick(m, 3, beat: true);
        m.Mark("arama");
        Tick(m, 20, beat: false); // donuk
        var r = Assert.Single(_reports);
        Assert.Equal("arama", r.LastOperation);
        Assert.InRange(r.Silent.TotalSeconds, 6, 7.1);
        Assert.InRange(r.InOperation.TotalSeconds, 6, 7.1);
    }

    [Fact]
    public void AfterRecovery_ANewHangIsReportedAgain()
    {
        var m = Make();
        Tick(m, 10, beat: false);
        Assert.Single(_reports);
        Tick(m, 3, beat: true);   // toparlandı
        Tick(m, 10, beat: false); // yeniden dondu
        Assert.Equal(2, _reports.Count);
    }

    [Fact]
    public void ShortStalls_BelowThreshold_AreIgnored()
    {
        var m = Make();
        Tick(m, 4, beat: false);
        Tick(m, 2, beat: true);
        Tick(m, 4, beat: false);
        Assert.Empty(_reports);
    }

    [Fact]
    public void SystemSuspend_DoesNotRaiseAFalseAlarm()
    {
        var m = Make();
        Tick(m, 3, beat: true);
        _now += 3_600_000; // bir saatlik uyku: bekçi de çalışmadı
        m.Check();
        Tick(m, 5, beat: false); // uyanır uyanmaz birkaç saniye nabız gelmese bile (ısınma süresi) rapor yok
        Assert.Empty(_reports);
        Tick(m, 10, beat: true);
        Assert.Empty(_reports);
    }

    [Fact]
    public void Mark_IsSafeWithoutCurrentMonitor()
    {
        HangMonitor.Current = null;
        HangMonitor.MarkCurrent("x"); // istisna yok
    }
}
