namespace Frunner.Launcher.Platform;

/// <summary>
/// Tek örnek + uyandırma: ilk örnek adlandırılmış bir olayı bekler; ikinci başlatma olayı tetikleyip çıkar.
/// Kısayol alınamadığında pencereyi geri getirmenin yolu da budur (exe'yi yeniden çalıştırmak).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    readonly Mutex _mutex;
    readonly EventWaitHandle _wake;
    readonly RegisteredWaitHandle? _registration;

    public SingleInstance(string name, Action onWake)
    {
        _mutex = new Mutex(initiallyOwned: true, name + ".Mutex", out var created);
        IsFirst = created;
        _wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Wake");
        if (IsFirst)
            _registration = ThreadPool.RegisterWaitForSingleObject(_wake, (_, _) => onWake(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public bool IsFirst { get; }

    /// <summary>Çalışan ilk örneğe "pencereni göster" der.</summary>
    public void WakeFirst() => _wake.Set();

    public void Dispose()
    {
        _registration?.Unregister(null);
        _wake.Dispose();
        _mutex.Dispose(); // ReleaseMutex değil: mutex iş parçacığına bağlı, tanıtıcıyı kapatmak yeter
    }
}
