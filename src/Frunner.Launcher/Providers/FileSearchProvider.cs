using Frunner.Core;
using Frunner.Launcher.Native;
using Frunner.Protocol;

namespace Frunner.Launcher.Providers;

/// <summary>Folders: servis hiç kullanılmaz (bilerek; ör. iş bilgisayarı), yalnızca kullanıcı klasörleri indekslenir. Fallback: servis bekleniyordu ama yok.</summary>
public enum FileSource { Connecting, Service, Fallback, Folders }

/// <summary>
/// Dosya araması: servis (Rust MFT indeksi, tüm diskler) varsa pipe üzerinden, yoksa kullanıcı klasörlerinin Rust motorundaki
/// (frunner_index_capi.dll: kendi tarama + canlı izleme iş parçacıkları) indeksinden. Servis sonradan açılırsa döngü yeniden bağlanır.
/// Pipe aynı anda tek istek taşır; gönderilmiş istek iptal edilmez (yanıtı okunmazsa akış kayar).
/// </summary>
public sealed class FileSearchProvider : IResultProvider, IAsyncDisposable
{
    const int MaxResults = 50;
    const int Candidates = 200; // motordan fazla iste: eşit puanlı kopyalar arasından kırpmayı biz yapalım
    static readonly TimeSpan RecentSpan = TimeSpan.FromDays(14);
    /// <summary>Tek harfte dosya araması yok: sonuç gürültü, servis de 1,5 milyon adı boşuna tarar.</summary>
    public const int MinQueryLength = 2;
    static readonly IReadOnlyList<LaunchResult> None = [];
    static string EngineMissing => Loc.T("Arama motoru yüklenemedi (frunner_index_capi.dll)");

    readonly string _pipeName;
    readonly IReadOnlyList<string> _baseRoots;   // varsayılan kullanıcı klasörleri (ya da testlerin verdiği)
    IReadOnlyList<string> _extraFolders = [];     // kullanıcının ayarlardan eklediği klasörler
    IReadOnlyList<string> _excludedNames;         // içi taranmayan klasör adları (node_modules, .git...)
    IReadOnlyList<string> _roots;                 // taranacak/izlenecek kökler: ikisinin birleşimi, iç içe olanlar ayıklanmış
    readonly TimeSpan _retryInterval;
    readonly TimeSpan _requestTimeout;
    readonly TimeSpan _fallbackScanDelay;
    readonly TimeSpan _statusInterval;
    readonly Func<IReadOnlyList<string>, IReadOnlyList<string>, IFolderIndex?> _folderFactory;
    bool _useService;
    int _fallbackScans;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly CancellationTokenSource _life = new();
    CancellationTokenSource _mode; // geçerli modun (servis/seçili klasörler) ömrü: mod değişince iptal edilip yenilenir, _life uygulama ömrüdür
    readonly SemaphoreSlim _switch = new(1, 1);
    readonly object _folderLock = new();
    IndexClient? _client;
    IFolderIndex? _folder;
    Task? _loop;

    public FileSearchProvider(string pipeName = Wire.PipeName, IReadOnlyList<string>? fallbackRoots = null,
        TimeSpan? retryInterval = null, TimeSpan? requestTimeout = null, TimeSpan? fallbackScanDelay = null,
        bool useService = true, IReadOnlyList<string>? extraFolders = null, IReadOnlyList<string>? excludedNames = null,
        Func<IReadOnlyList<string>, IReadOnlyList<string>, IFolderIndex?>? folderFactory = null, TimeSpan? statusInterval = null)
    {
        _useService = useService;
        _mode = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        _folderFactory = folderFactory ?? NativeFolderIndex.TryCreate;
        _pipeName = pipeName;
        _baseRoots = fallbackRoots ?? DefaultFallbackRoots();
        _extraFolders = extraFolders ?? [];
        _excludedNames = excludedNames ?? FolderDefaults.ExcludedNames;
        _roots = NormalizeRoots([.. _baseRoots, .. _extraFolders]);
        _retryInterval = retryInterval ?? TimeSpan.FromSeconds(5);
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(1);
        _fallbackScanDelay = fallbackScanDelay ?? TimeSpan.FromSeconds(10);
        _statusInterval = statusInterval ?? TimeSpan.FromSeconds(1);
        Loc.Changed += OnLanguageChanged;
    }

    void OnLanguageChanged() => StatusChanged?.Invoke(); // durum yazısı okunurken yeni dilde üretilir; dinleyen arayüz yeniden okur

    /// <summary>Kurulan klasör indeksi sayısı (testler için).</summary>
    internal int FallbackScans => Volatile.Read(ref _fallbackScans);

    public FileSource Source { get; private set; } = FileSource.Connecting;
    Func<string> _status = () => Loc.T("Bağlanıyor…"); // metin okunurken üretilir: dil canlı değişince durum yazısı da yeni dilde gelir
    public string StatusText => _status();
    public event Action? StatusChanged;

    public static IReadOnlyList<string> DefaultFallbackRoots()
    {
        var roots = new List<string>();
        // FRUNNER_ROOTS (semicolon list) replaces the default folders: clean demo/screenshot runs.
        var over = Environment.GetEnvironmentVariable("FRUNNER_ROOTS");
        if (!string.IsNullOrWhiteSpace(over)) return over.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
                     Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
                 })
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrEmpty(path)) roots.Add(path);
        }
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        if (Environment.GetEnvironmentVariable("OneDrive") is { Length: > 0 } oneDrive) roots.Add(oneDrive);
        return NormalizeRoots(roots);
    }

    /// <summary>Yinelenenleri ve iç içe kökleri (Belgeler OneDrive altındaysa) ayıklar: aynı dosya iki kez taranmasın/izlenmesin.</summary>
    public static IReadOnlyList<string> NormalizeRoots(IEnumerable<string> input)
    {
        var roots = input.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim().TrimEnd('\\')).Where(r => r.Length > 0).ToList();
        return [.. roots.Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(r => !roots.Any(o => !string.Equals(o, r, StringComparison.OrdinalIgnoreCase)
                                                    && r.StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>
    /// Kullanıcının ayarlardan eklediği klasörler. Servis çalışırken tüm diskler zaten aranır: yalnızca saklanır; klasör modunda
    /// ya da servis yokken motora hemen iletilir (yeni indeks açılmaz).
    /// </summary>
    public async Task SetExtraFoldersAsync(IReadOnlyList<string> folders)
    {
        await _switch.WaitAsync();
        try
        {
            var normalized = NormalizeRoots([.. _baseRoots, .. folders]);
            bool same = normalized.SequenceEqual(_roots, StringComparer.OrdinalIgnoreCase);
            _extraFolders = folders;
            if (same || _life.IsCancellationRequested) return;
            _roots = normalized;
            lock (_folderLock) _folder?.SetRoots(_roots);
        }
        finally
        {
            _switch.Release();
        }
    }

    /// <summary>
    /// "Seçili klasörler" modunda içi taranmayacak klasör adları (ayarlardan). Değişirse motor arka planda yeniden tarar (eski indeks
    /// sorgulara cevap vermeye devam eder); servis çalışıyorsa yalnızca saklanır (MFT servisi bu listeyi kullanmaz).
    /// </summary>
    public async Task SetExcludedNamesAsync(IReadOnlyList<string> names)
    {
        await _switch.WaitAsync();
        try
        {
            var normalized = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            bool same = normalized.Count == _excludedNames.Count && normalized.All(n => _excludedNames.Contains(n, StringComparer.OrdinalIgnoreCase));
            if (same || _life.IsCancellationRequested) return;
            _excludedNames = normalized;
            lock (_folderLock) _folder?.SetExcluded(_excludedNames);
        }
        finally
        {
            _switch.Release();
        }
    }

    public async Task StartAsync()
    {
        if (!_useService)
        {
            StartFoldersOnly();
            return;
        }
        if (!await TryConnectAsync()) UseFallback(TimeSpan.Zero); // hiç servis yok: hemen başlat
        _loop = Task.Run(ReconnectLoopAsync);
    }

    /// <summary>Mevcut modun döngüsünü durdurur, bağlantıyı bırakır, taze başlatır (mod değişince). _switch tutulurken çağrılır.</summary>
    async Task RestartLoopAsync()
    {
        _mode.Cancel();
        if (_loop is not null) { try { await _loop; } catch (OperationCanceledException) { } }
        _mode.Dispose();
        _mode = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        if (Interlocked.Exchange(ref _client, null) is { } client) await client.DisposeAsync();
        await StartAsync();
    }

    /// <summary>Servis kullanılıyor mu (false: yalnızca seçili klasörler).</summary>
    public bool UseService => _useService;

    /// <summary>
    /// Çalışırken mod değiştirir (ayarlardan): eski modun döngüsü durur, servis bağlantısı kapanır, yenisi başlar.
    /// Eldeki klasör indeksi (varsa) korunur ve sorgulara cevap vermeye devam eder.
    /// </summary>
    public async Task SetUseServiceAsync(bool useService)
    {
        await _switch.WaitAsync();
        try
        {
            if (_life.IsCancellationRequested || useService == _useService) return;
            _useService = useService;
            await RestartLoopAsync();
        }
        finally
        {
            _switch.Release();
        }
    }

    public async Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < MinQueryLength) return None;

        var client = _client;
        if (client is not null)
        {
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            await _gate.WaitAsync(ct).ConfigureAwait(false); // gönderilmeden iptal: akış bozulmaz
            PerfLog.Record("fsp_gate_ms", System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            try
            {
                if (ReferenceEquals(client, _client))
                {
                    var request = client.SearchAsync(query, Candidates, CancellationToken.None);
                    try
                    {
                        var response = await request.WaitAsync(_requestTimeout).ConfigureAwait(false);
                        PerfLog.Record("fsp_roundtrip_ms", System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                        return Map(response.Items);
                    }
                    catch (InvalidOperationException)
                    {
                        return None; // servis bu sorguda hata verdi; bağlantı sağlam
                    }
                    catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException or InvalidDataException or EndOfStreamException)
                    {
                        _ = request.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                        DropClient(client);
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        IFolderIndex? folder;
        lock (_folderLock) folder = _folder;
        return folder is null ? None : Map(folder.Search(query, Candidates));
    }

    /// <summary>Servissiz sürüm: yalnızca kullanıcı klasörleri (Masaüstü, Belgeler, İndirilenler, OneDrive, eklenenler). Canlı izleme motorun içindedir.</summary>
    void StartFoldersOnly()
    {
        SetStatus(FileSource.Folders, () => Loc.T("Seçili klasörler taranıyor…"));
        _loop = Task.Run(FoldersLoopAsync);
    }

    async Task FoldersLoopAsync()
    {
        if (EnsureFolder() is null) { SetStatus(FileSource.Folders, () => EngineMissing); return; }
        while (!_mode.IsCancellationRequested)
        {
            RefreshFolderStatus(FileSource.Folders, "Seçili klasörler");
            try { await Task.Delay(_statusInterval, _mode.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Klasör indeksini bir kez açar (tarama + izleme motorda başlar). DLL yoksa null.</summary>
    IFolderIndex? EnsureFolder()
    {
        lock (_folderLock)
        {
            if (_folder is not null) return _folder;
            _folder = _folderFactory(_roots, _excludedNames);
            if (_folder is not null) Interlocked.Increment(ref _fallbackScans);
            return _folder;
        }
    }

    void RefreshFolderStatus(FileSource source, string label)
    {
        IFolderIndex? folder;
        lock (_folderLock) folder = _folder;
        if (folder is null) return;
        var s = folder.Status();
        bool scanning = s.Scanning; long entries = s.Entries; int scanOnly = s.ScanOnlyRoots;
        if (source != Source || FolderText(label, scanning, entries, scanOnly) != StatusText) SetStatus(source, () => FolderText(label, scanning, entries, scanOnly));
    }

    static string FolderText(string labelKey, bool scanning, long entries, int scanOnlyRoots)
    {
        var label = Loc.T(labelKey);
        var text = scanning && entries == 0 ? Loc.F("{0} taranıyor…", label) : Loc.F("{0} · {1} dosya", label, Loc.Integer(entries));
        return scanOnlyRoots > 0 ? text + Loc.T(" · ağ klasörleri canlı izlenmez") : text;
    }

    async Task ReconnectLoopAsync()
    {
        while (!_mode.IsCancellationRequested)
        {
            try { await Task.Delay(_retryInterval, _mode.Token); }
            catch (OperationCanceledException) { return; }
            if (_client is { } client) await ProbeAsync(client);
            else
            {
                if (await TryConnectAsync()) continue;
                if (Source == FileSource.Fallback) RefreshFolderStatus(FileSource.Fallback, "Kullanıcı klasörleri");
            }
        }
    }

    /// <summary>
    /// Bağlıyken yoklama: servis durduysa kullanıcı bir şey yazmasa da yedeğe düşülür (uyarı bandı görünür);
    /// çalışıyorsa durum yazısı tazelenir ("hazırlanıyor" takılı kalmasın).
    /// </summary>
    async Task ProbeAsync(IndexClient client)
    {
        if (!await _gate.WaitAsync(0)) return; // o an bir arama sürüyor: bağlantı zaten sınanıyor
        StatusResponse? status = null;
        try
        {
            if (!ReferenceEquals(client, _client)) return;
            var request = client.StatusAsync();
            try { status = await request.WaitAsync(_requestTimeout); }
            catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException or InvalidDataException
                                           or EndOfStreamException or InvalidOperationException)
            {
                _ = request.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }
        finally
        {
            _gate.Release();
        }
        if (status is null) DropClient(client);
        else if (status is { } known && Describe(known) != StatusText) SetStatus(FileSource.Service, () => Describe(known));
    }

    async Task<bool> TryConnectAsync()
    {
        IndexClient? client = null;
        try
        {
            client = await IndexClient.ConnectAsync(_pipeName, 300, _mode.Token);
            StatusResponse status;
            await _gate.WaitAsync(_mode.Token);
            try { status = await client.StatusAsync().WaitAsync(_requestTimeout); }
            finally { _gate.Release(); }

            _client = client;
            IFolderIndex? old;
            lock (_folderLock) { old = _folder; _folder = null; }
            old?.Dispose(); // servis var: yedek klasör indeksini (ve izleyicilerini) bırak
            SetStatus(FileSource.Service, () => Describe(status));
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException
                                       or InvalidOperationException or InvalidDataException or OperationCanceledException)
        {
            if (client is not null) await client.DisposeAsync();
            return false;
        }
    }

    void DropClient(IndexClient client)
    {
        if (Interlocked.CompareExchange(ref _client, null, client) == client)
            _ = client.DisposeAsync().AsTask().ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        UseFallback(_fallbackScanDelay); // kısa bir kopma olabilir: taramayı hemen başlatma
    }

    void UseFallback(TimeSpan scanDelay)
    {
        bool hasFolder;
        lock (_folderLock) hasFolder = _folder is not null;
        if (hasFolder) { RefreshFolderStatus(FileSource.Fallback, "Kullanıcı klasörleri"); return; }
        if (scanDelay > TimeSpan.Zero)
        {
            SetStatus(FileSource.Fallback, () => Loc.T("Servise yeniden bağlanılıyor…"));
            _ = StartFallbackAsync(scanDelay);
            return;
        }
        StartFallbackNow();
    }

    void StartFallbackNow()
    {
        if (EnsureFolder() is null) { SetStatus(FileSource.Fallback, () => EngineMissing); return; }
        RefreshFolderStatus(FileSource.Fallback, "Kullanıcı klasörleri");
    }

    /// <summary>
    /// Servis bir an yanıt vermediyse (ısınma, yoğun disk) kullanıcı klasörlerini hemen tarama: döngü birkaç saniyede
    /// yeniden bağlanır ve tarama (OneDrive dahil disk/CPU yükü) boşa gider.
    /// </summary>
    async Task StartFallbackAsync(TimeSpan delay)
    {
        try { await Task.Delay(delay, _mode.Token); }
        catch (OperationCanceledException) { return; }
        if (_client is not null) return; // bu arada servise bağlanıldı
        StartFallbackNow();
    }

    void SetStatus(FileSource source, Func<string> make)
    {
        (Source, _status) = (source, make);
        StatusChanged?.Invoke();
    }

    static string Describe(StatusResponse status)
    {
        var roots = string.Join(" ", status.Volumes.Select(v => v.Root.TrimEnd('\\')));
        var total = status.Volumes.Sum(v => (long)v.Count);
        var suffix = status.Volumes.Any(v => !v.Ready) ? Loc.T(" · hazırlanıyor") : "";
        return Loc.F("{0} · {1} dosya{2}", roots, Loc.Integer(total), suffix);
    }

    static IReadOnlyList<LaunchResult> Map(IEnumerable<ResultItem> items) =>
        PreferRecent([.. items.Select(i => new LaunchResult(i.IsDirectory ? ResultKind.Folder : ResultKind.File,
            i.Name, Path.GetDirectoryName(i.Path) ?? i.Path, i.Path, i.Score))]);

    static IReadOnlyList<LaunchResult> Map(IEnumerable<FolderHit> hits) =>
        PreferRecent([.. hits.Select(h => new LaunchResult(h.IsDirectory ? ResultKind.Folder : ResultKind.File,
            h.Name, Path.GetDirectoryName(h.Path) ?? h.Path, h.Path, h.Score))]);

    /// <summary>
    /// Aynı adlı dosyalardan (derleme çıktısı kopyaları: bin\Release, artifacts\*, geçici klasörler) son 14 günde değişeni
    /// işaretler ve motorun gönderdiği adaylar kırpılırken (50) onu öne alır. Motor eşit puanda yola göre alfabetik verir;
    /// kırpma sıralamadan önce yapılırsa üzerinde çalışılan kopya listeye hiç girmeyebilir. Yalnızca adı yinelenenlere dosya
    /// sistemi sorulur.
    /// </summary>
    public static IReadOnlyList<LaunchResult> PreferRecent(IReadOnlyList<LaunchResult> all, DateTime? now = null)
    {
        if (all.Count < 2) return all;
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in all) counts[r.Title] = counts.GetValueOrDefault(r.Title) + 1;
        var limit = (now ?? DateTime.UtcNow) - RecentSpan;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        // Soğuk önbellekte 200 dosyanın tarihi ~50 ms sürebiliyor: paralel sor.
        var recent = new bool[all.Count];
        Parallel.For(0, all.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            if (counts[all[i].Title] > 1) recent[i] = ChangedSince(all[i].Target, limit);
        });
        PerfLog.Record("fsp_recent_ms", System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        var marked = new List<LaunchResult>(all.Count);
        for (int i = 0; i < all.Count; i++) marked.Add(recent[i] ? all[i] with { Recent = true } : all[i]);
        if (marked.Count <= MaxResults) return marked;
        return [.. marked.OrderByDescending(r => Ranking.Adjust(r)).ThenBy(r => r.Title.Length)
            .ThenByDescending(r => r.Recent).ThenBy(r => r.Target.Length).Take(MaxResults)];
    }

    static bool ChangedSince(string path, DateTime limitUtc)
    {
        try { return File.GetLastWriteTimeUtc(path) >= limitUtc; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    public async ValueTask DisposeAsync()
    {
        Loc.Changed -= OnLanguageChanged;
        _life.Cancel();
        if (_loop is not null) { try { await _loop; } catch (OperationCanceledException) { } }
        if (_client is { } client) await client.DisposeAsync();
        IFolderIndex? folder;
        lock (_folderLock) { folder = _folder; _folder = null; }
        folder?.Dispose();
        _mode.Dispose();
        _life.Dispose();
    }
}
