namespace Frunner.Launcher.Native;

public readonly record struct FolderHit(bool IsDirectory, int Score, string Name, string Path);

/// <summary>Durum anlık görüntüsü. Scanning: ilk tarama sürüyor (henüz sonuç yok/kısmi).</summary>
public readonly record struct FolderIndexStatus(bool Scanning, long Entries, int ScanOnlyRoots);

/// <summary>"Seçili klasörler" indeksi: tarama + canlı izleme arka planda kendi iş parçacıklarıyla yürür.</summary>
public interface IFolderIndex : IDisposable
{
    IReadOnlyList<FolderHit> Search(string query, int max);
    FolderIndexStatus Status();
    void SetRoots(IReadOnlyList<string> roots);
    void SetExcluded(IReadOnlyList<string> names);
}

/// <summary>Rust motoru (frunner_index_capi.dll) üzerindeki uygulama.</summary>
public sealed class NativeFolderIndex : IFolderIndex
{
    IntPtr _h;

    NativeFolderIndex(IntPtr h) => _h = h;

    /// <summary>DLL yoksa/sürümü eskiyse ya da indeks açılamazsa null.</summary>
    public static NativeFolderIndex? TryCreate(IReadOnlyList<string> roots, IReadOnlyList<string> excluded)
    {
        if (!FrunnerFolder.IsAvailable()) return null;
        var h = FrunnerFolder.Create(roots, excluded);
        return h == IntPtr.Zero ? null : new NativeFolderIndex(h);
    }

    public IReadOnlyList<FolderHit> Search(string query, int max)
    {
        var h = _h;
        if (h == IntPtr.Zero) return [];
        return [.. FrunnerFolder.Search(h, query, (uint)max).Select(x => new FolderHit(x.IsDir, x.Score, x.Name, x.Path))];
    }

    public FolderIndexStatus Status()
    {
        var h = _h;
        if (h == IntPtr.Zero || FrunnerFolder.GetStatus(h) is not { } s) return new(true, 0, 0);
        return new(s.State == 0, (long)s.Entries, (int)s.ScanOnlyRoots);
    }

    public void SetRoots(IReadOnlyList<string> roots) { if (_h != IntPtr.Zero) FrunnerFolder.SetRoots(_h, roots); }
    public void SetExcluded(IReadOnlyList<string> names) { if (_h != IntPtr.Zero) FrunnerFolder.SetExcluded(_h, names); }

    public void Dispose()
    {
        var h = Interlocked.Exchange(ref _h, IntPtr.Zero);
        if (h != IntPtr.Zero) FrunnerFolder.Close(h);
    }
}
