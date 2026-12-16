namespace Frunner.Launcher.Diagnostics;

/// <summary>Donma raporu: arayüz iş parçacığı ne kadardır nabız vermiyor, en son hangi işlemde görüldü.</summary>
public sealed record HangReport(TimeSpan Silent, string LastOperation, TimeSpan InOperation);

/// <summary>
/// Arayüz donmasını (Windows "Application Hang") teşhis eder. Arayüz iş parçacığı saniyede bir <see cref="Beat"/> çağırır ve önemli
/// işlemlerde <see cref="Mark"/> ile iz bırakır; ayrı bir bekçi iş parçacığı <see cref="Check"/> ile nabzın eşik süreden uzun kesilip
/// kesilmediğine bakar ve bir kez (nabız dönene kadar) <c>onHang</c> çağırır. Sistem uykudan dönünce (bekçinin kendi zamanı sıçrar) yanlış alarm vermez.
/// </summary>
public sealed class HangMonitor : IDisposable
{
    public static readonly TimeSpan DefaultThreshold = TimeSpan.FromSeconds(6);
    const long SuspendGapMs = 3000, SuspendGraceMs = 10_000;

    readonly Func<long> _nowMs;
    readonly TimeSpan _threshold;
    readonly Action<HangReport> _onHang;
    long _lastBeat, _lastCheck, _graceUntil, _opAt;
    string _op = "";
    int _reported;
    Thread? _thread;
    volatile bool _stop;

    /// <summary>Uygulama genelinde iz bırakmak için (Launcher içinden de çağrılabilir); yoksa sessizce yok sayılır.</summary>
    public static HangMonitor? Current { get; set; }

    public HangMonitor(Action<HangReport> onHang, TimeSpan? threshold = null, Func<long>? nowMs = null)
    {
        _onHang = onHang;
        _threshold = threshold ?? DefaultThreshold;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
        _lastBeat = _lastCheck = _opAt = _nowMs();
    }

    /// <summary>Arayüz iş parçacığından, düzenli aralıkla: "yaşıyorum".</summary>
    public void Beat()
    {
        Volatile.Write(ref _lastBeat, _nowMs());
        Volatile.Write(ref _reported, 0);
    }

    /// <summary>Son işlemin adı (donarsa raporda görünür). Çok sık çağrılabilir, ucuzdur.</summary>
    public void Mark(string operation)
    {
        Volatile.Write(ref _op, operation);
        Volatile.Write(ref _opAt, _nowMs());
    }

    public static void MarkCurrent(string operation) => Current?.Mark(operation);

    /// <summary>Bekçi iş parçacığından, ~1 sn'de bir.</summary>
    public void Check()
    {
        long now = _nowMs();
        long gap = now - Volatile.Read(ref _lastCheck);
        Volatile.Write(ref _lastCheck, now);
        if (gap > SuspendGapMs) // bekçi kendisi uzun süre çalışmadı: sistem uykudaydı; nabız da ondan durdu
        {
            Volatile.Write(ref _graceUntil, now + SuspendGraceMs);
            Volatile.Write(ref _lastBeat, now);
            return;
        }
        if (now < Volatile.Read(ref _graceUntil)) return;
        var silent = now - Volatile.Read(ref _lastBeat);
        if (silent < (long)_threshold.TotalMilliseconds) return;
        if (Interlocked.Exchange(ref _reported, 1) != 0) return; // aynı donma için tek rapor
        _onHang(new HangReport(TimeSpan.FromMilliseconds(silent), Volatile.Read(ref _op), TimeSpan.FromMilliseconds(now - Volatile.Read(ref _opAt))));
    }

    public void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(() =>
        {
            while (!_stop)
            {
                Thread.Sleep(1000);
                try { Check(); } catch (Exception) { /* rapor yazılamasa da bekçi düşmesin */ }
            }
        }) { IsBackground = true, Name = "Frunner.HangMonitor" };
        _thread.Start();
    }

    public void Dispose() => _stop = true;
}
