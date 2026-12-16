using System.Collections.Concurrent;
using Frunner.Core;
using Frunner.Core.Content;
using Frunner.Core.Extract;
using Frunner.Launcher.Providers;

namespace Frunner.Launcher.Content;

/// <param name="Files">Taramada bulunan aday dosya.</param>
/// <param name="Indexed">İçeriği indekste güncel olan.</param>
public sealed record ContentStatus(bool Available, bool Working, int Files, int Indexed, string? Error);

/// <summary>
/// Dosya içeriği araması: seçili klasörleri tarar, metni ayrı işçi süreçle çıkarır, Siftwake indeksine yazar ve izleyiciyle
/// güncel tutar. İndeks yalnızca belge kimliği saklar; kimlik → yol eşlemesi bellektedir ve her açılışta taramayla kurulur.
/// "içerik …" yalnızca içerik sonuçlarını öne alır; öneksiz sorguda dosya adı sonuçlarının arasına birkaç içerik sonucu girer.
/// </summary>
public sealed class ContentSearchProvider : IResultProvider, IAsyncDisposable
{
    public const int MinQueryLength = 3;
    const int PrefixScore = 700_000, PlainScore = 500, PlainResults = 8, PrefixResults = 30;
    static readonly string[] Prefixes = ["icerik", "content"];
    static readonly IReadOnlyList<LaunchResult> None = [];

    readonly string _directory;
    readonly Func<IContentIndex> _openIndex;
    readonly Func<IContentExtractor> _createExtractor;
    readonly Func<bool> _available;
    readonly TimeSpan _rescan, _debounce;
    readonly SemaphoreSlim _switch = new(1, 1);
    readonly ConcurrentDictionary<ulong, string> _paths = new();
    readonly ConcurrentDictionary<ulong, (long Mtime, long Size)> _indexed = new();
    readonly ConcurrentDictionary<string, bool> _changed = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim _wake = new(0);
    IReadOnlyList<string> _roots;
    HashSet<string> _excluded;
    volatile IContentIndex? _index;
    volatile bool _rescanRequested, _working;
    volatile string? _error;
    CancellationTokenSource? _run;
    Task? _loop;
    bool _enabled, _includeCode;

    public ContentSearchProvider(IReadOnlyList<string> roots, IReadOnlyList<string> excluded, bool enabled = false,
        string? directory = null, Func<IContentIndex>? openIndex = null, Func<IContentExtractor>? createExtractor = null,
        TimeSpan? rescan = null, TimeSpan? debounce = null, bool includeCode = false)
    {
        _includeCode = includeCode;
        _roots = FileSearchProvider.NormalizeRoots(roots);
        _excluded = new HashSet<string>(excluded, StringComparer.OrdinalIgnoreCase);
        _enabled = enabled;
        _directory = directory ?? Path.Combine(Frunner.Core.FrunnerPaths.LocalAppData, "Frunner", "content-index");
        var worker = Path.Combine(AppContext.BaseDirectory, "frunner-extract.exe");
        _openIndex = openIndex ?? (() => NativeContentIndex.Open(_directory));
        _createExtractor = createExtractor ?? (() => new ExtractSupervisor(new ExtractSupervisorOptions { ExePath = worker }));
        _available = openIndex is not null ? () => true : () => File.Exists(worker) && NativeContentIndex.IsAvailable();
        _rescan = rescan ?? TimeSpan.FromMinutes(10);
        _debounce = debounce ?? TimeSpan.FromMilliseconds(500);
    }

    public bool Enabled => _enabled;

    public ContentStatus Status() => new(_available(), _working, _paths.Count, _indexed.Count, _error);

    public void Start()
    {
        if (!_enabled || _loop is not null || !_available()) return;
        _run = new CancellationTokenSource();
        var token = _run.Token;
        _working = true;
        _loop = Task.Run(() => RunAsync(token));
    }

    /// <summary>Ayarlardan: aç/kapat ve klasör listesi. Değişiklik varsa döngü durdurulup yeniden başlatılır.</summary>
    public async Task ConfigureAsync(bool enabled, IReadOnlyList<string> roots, IReadOnlyList<string> excluded, bool includeCode = false)
    {
        await _switch.WaitAsync();
        try
        {
            var normalized = FileSearchProvider.NormalizeRoots(roots);
            var names = new HashSet<string>(excluded, StringComparer.OrdinalIgnoreCase);
            if (enabled == _enabled && includeCode == _includeCode && normalized.SequenceEqual(_roots, StringComparer.OrdinalIgnoreCase) && names.SetEquals(_excluded)) return;
            await StopAsync();
            (_enabled, _roots, _excluded, _includeCode) = (enabled, normalized, names, includeCode);
            Start();
        }
        finally { _switch.Release(); }
    }

    /// <summary>İndeksi diskten siler (dosya metinleri kalksın). Açıksa baştan kurulur.</summary>
    public async Task<bool> DeleteIndexAsync()
    {
        await _switch.WaitAsync();
        try
        {
            await StopAsync();
            bool ok = TryDeleteDirectory();
            Start();
            return ok;
        }
        finally { _switch.Release(); }
    }

    bool TryDeleteDirectory()
    {
        try
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    async Task StopAsync()
    {
        _run?.Cancel();
        if (_loop is not null) { try { await _loop; } catch (OperationCanceledException) { } }
        _loop = null;
        _run?.Dispose();
        _run = null;
        _paths.Clear();
        _indexed.Clear();
        _changed.Clear();
        _error = null;
        _working = false;
    }

    async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            IContentExtractor? extractor = null;
            var watchers = new List<FileSystemWatcher>();
            bool rebuild = false;
            try
            {
                var index = _openIndex();
                _index = index;
                extractor = _createExtractor();
                var indexer = new ContentIndexer(index, extractor);
                Watch(watchers); // önce izle, sonra tara: tarama sırasındaki değişiklik kaybolmasın
                _rescanRequested = true;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    _working = true;
                    if (_rescanRequested) { _rescanRequested = false; _changed.Clear(); await SyncAsync(index, indexer, ct); }
                    else await ApplyChangesAsync(index, indexer, ct);
                    _working = false;
                    _error = null;
                    if (!await _wake.WaitAsync(_rescan, ct)) _rescanRequested = true;
                    else
                    {
                        _working = true;
                        await Task.Delay(_debounce, ct); // kaydetme sırasında gelen olay yağmuru tek turda işlensin
                        while (_wake.Wait(0)) { }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _error = ex.Message;
                rebuild = ex is ContentIndexException { RebuildRequired: true };
            }
            finally
            {
                _working = false;
                foreach (var w in watchers) w.Dispose();
                var index = _index;
                _index = null;
                index?.Dispose();
                (extractor as IDisposable)?.Dispose();
            }
            // İndeks türetilmiş veridir: bozuksa silinip yeniden kurulur.
            if (rebuild) { TryDeleteDirectory(); _indexed.Clear(); }
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }
    }

    async Task SyncAsync(IContentIndex index, ContentIndexer indexer, CancellationToken ct)
    {
        var files = ContentFiles.Enumerate(_roots, _excluded, out bool complete, ct, _includeCode);
        var present = new HashSet<ulong>();
        foreach (var f in files)
        {
            var id = ContentIndexer.DocIdOf(f.Path);
            present.Add(id);
            _paths[id] = f.Path; // indeksleme bitmeden de eski kayıtlar sonuç verebilsin
        }

        bool removed = false;
        if (complete)
        {
            foreach (var id in index.ListDocIds())
                if (!present.Contains(id)) { index.Remove(id); removed = true; }
            foreach (var id in _paths.Keys)
                if (!present.Contains(id)) { _paths.TryRemove(id, out _); _indexed.TryRemove(id, out _); }
        }

        var todo = files
            .Where(f => !_indexed.TryGetValue(ContentIndexer.DocIdOf(f.Path), out var s) || s != (f.MtimeTicks, f.Size))
            .OrderByDescending(f => f.MtimeTicks) // en yeni dosyalar önce aranabilir olsun
            .ToList();
        var report = await indexer.IndexFilesAsync(todo, Remember, ct);
        if (removed || report.Added + report.Updated > 0) index.Maintain(ct);
    }

    async Task ApplyChangesAsync(IContentIndex index, ContentIndexer indexer, CancellationToken ct)
    {
        var files = new List<ContentFile>();
        bool removed = false;
        foreach (var path in _changed.Keys)
        {
            if (!_changed.TryRemove(path, out _)) continue;
            if (ContentFiles.Describe(path, _includeCode) is { } file)
            {
                _paths[ContentIndexer.DocIdOf(file.Path)] = file.Path;
                files.Add(file);
                continue;
            }
            var id = ContentIndexer.DocIdOf(path);
            if (_paths.TryRemove(id, out _))
            {
                index.Remove(id);
                _indexed.TryRemove(id, out _);
                removed = true;
            }
        }
        var report = await indexer.IndexFilesAsync(files, Remember, ct);
        if (removed || report.Added + report.Updated > 0) index.Maintain(ct);
    }

    void Remember(ContentFile f) => _indexed[ContentIndexer.DocIdOf(f.Path)] = (f.MtimeTicks, f.Size);

    void Watch(List<FileSystemWatcher> watchers)
    {
        var roots = _roots;
        var excluded = _excluded;
        void Changed(string path)
        {
            if (!ContentFiles.IsInScope(path, roots, excluded)) return;
            // Klasör taşındı/silindi/geldi: altındaki dosyalar için ayrı olay gelmez, baştan uzlaştır.
            if (Directory.Exists(path) || (!File.Exists(path) && !_paths.ContainsKey(ContentIndexer.DocIdOf(path)) && Path.GetExtension(path).Length == 0))
                _rescanRequested = true;
            else _changed[path] = true;
            _wake.Release();
        }
        foreach (var root in roots.Where(Directory.Exists))
        {
            try
            {
                var w = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                w.Created += (_, e) => Changed(e.FullPath);
                // Klasörün "değişti" olayı (içine dosya yazıldı) yeniden tarama gerektirmez.
                w.Changed += (_, e) => { if (!Directory.Exists(e.FullPath)) Changed(e.FullPath); };
                w.Deleted += (_, e) => Changed(e.FullPath);
                w.Renamed += (_, e) => { Changed(e.OldFullPath); Changed(e.FullPath); };
                w.Error += (_, _) => { _rescanRequested = true; _wake.Release(); };
                w.EnableRaisingEvents = true;
                watchers.Add(w);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { } // izlenemeyen kök periyodik taramayla güncellenir
        }
    }

    public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        var index = _index;
        if (!_enabled || index is null) return Task.FromResult(None);

        var text = query.Trim();
        bool prefixed = false;
        int space = text.IndexOf(' ');
        if (space > 0 && Prefixes.Contains(TurkishText.Fold(text[..space])))
        {
            prefixed = true;
            text = text[(space + 1)..].Trim();
        }
        // Hesap ve soru satırları içerik araması değildir.
        if (text.Length < (prefixed ? 1 : MinQueryLength) || (!prefixed && text[0] is '=' or '?')) return Task.FromResult(None);

        return Task.Run<IReadOnlyList<LaunchResult>>(() =>
        {
            var found = index.Search(text, prefixed ? PrefixResults : PlainResults);
            var results = new List<LaunchResult>(found.Hits.Count);
            foreach (var hit in found.Hits)
            {
                if (!_paths.TryGetValue(hit.DocId, out var path)) continue;
                results.Add(new LaunchResult(ResultKind.File, Path.GetFileName(path),
                    Loc.F("İçinde geçiyor · {0}", Path.GetDirectoryName(path) ?? ""), path,
                    (prefixed ? PrefixScore : PlainScore) - results.Count));
            }
            return results;
        }, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _switch.WaitAsync();
        try { await StopAsync(); _enabled = false; }
        finally { _switch.Release(); }
    }
}
