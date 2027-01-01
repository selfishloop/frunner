namespace Frunner.Launcher.Updates;

/// <summary>Güncelleme motoru (uygulamada Velopack; testlerde sahte).</summary>
public interface IUpdateEngine
{
    /// <summary>Kurulum paketiyle kurulmuş mu; taşınabilir zip ve geliştirme çıktısı güncellenemez.</summary>
    bool IsSupported { get; }
    /// <summary>Daha önce indirilip kurulmayı bekleyen sürüm; yoksa null.</summary>
    string? PendingVersion { get; }
    /// <summary>Yayınlanmış daha yeni sürüm; yoksa null.</summary>
    Task<string?> CheckAsync();
    /// <summary><see cref="CheckAsync"/>'in bulduğu sürümü indirir.</summary>
    Task DownloadAsync();
    /// <summary>Uygulama kapanınca kurup yeniden başlatacak yardımcıyı çalıştırır.</summary>
    void ApplyAfterExit();
}

public enum UpdateState { Unsupported, Idle, Checking, UpToDate, Downloading, Ready, Failed }

public sealed record UpdateStatus(UpdateState State, string? Version = null);

/// <summary>
/// Denetle → indir → hazır. Kurulum hiçbir zaman kendiliğinden yapılmaz: kullanıcı onaylayınca <see cref="ApplyAfterExit"/>.
/// Otomatik denetim açıkken açılıştan kısa süre sonra ve sonra günde bir bakar.
/// </summary>
public sealed class UpdateCoordinator : IDisposable
{
    readonly IUpdateEngine _engine;
    readonly Func<bool> _automatic;
    readonly CancellationTokenSource _stop = new();
    int _busy;

    public UpdateCoordinator(IUpdateEngine engine, Func<bool> automatic)
    {
        _engine = engine;
        _automatic = automatic;
        Status = !engine.IsSupported ? new(UpdateState.Unsupported)
            : engine.PendingVersion is { } pending ? new(UpdateState.Ready, pending)
            : new(UpdateState.Idle);
    }

    public UpdateStatus Status { get; private set; }

    /// <summary>Herhangi bir iş parçacığından gelebilir.</summary>
    public event Action? Changed;

    public void Start(TimeSpan? delay = null, TimeSpan? interval = null)
    {
        if (!_engine.IsSupported) return;
        _ = RunAsync(delay ?? TimeSpan.FromSeconds(30), interval ?? TimeSpan.FromHours(24), _stop.Token);
    }

    async Task RunAsync(TimeSpan delay, TimeSpan interval, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delay, ct);
            while (true)
            {
                if (_automatic()) await CheckAsync();
                await Task.Delay(interval, ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Şimdi denetle; yeni sürüm varsa indirir. Aynı anda tek denetim çalışır.</summary>
    public async Task CheckAsync()
    {
        if (!_engine.IsSupported || Status.State == UpdateState.Ready) return;
        if (Interlocked.Exchange(ref _busy, 1) != 0) return;
        try
        {
            Set(new(UpdateState.Checking));
            if (await _engine.CheckAsync() is not { } version) { Set(new(UpdateState.UpToDate)); return; }
            Set(new(UpdateState.Downloading, version));
            await _engine.DownloadAsync();
            Set(new(UpdateState.Ready, version));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) // ağ yok, GitHub sınırı, disk dolu: sonraki turda yeniden
        {
            Set(new(UpdateState.Failed));
        }
        finally { Volatile.Write(ref _busy, 0); }
    }

    /// <summary>İndirilmiş sürüm varsa kurucuyu hazırlar. true: çağıran uygulamayı kapatmalı.</summary>
    public bool ApplyAfterExit()
    {
        if (Status.State != UpdateState.Ready) return false;
        try { _engine.ApplyAfterExit(); return true; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Set(new(UpdateState.Failed)); return false; }
    }

    void Set(UpdateStatus status)
    {
        Status = status;
        Changed?.Invoke();
    }

    public void Dispose() => _stop.Cancel();
}
