using Siftwake;

namespace Frunner.Core.Content;

/// <summary>Siftwake'in döndürdüğü beklenmeyen hata; Code C ABI durum kodudur (SiftwakeStatus).</summary>
public sealed class ContentIndexException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;

    /// <summary>İndeks klasörü silinip yeniden kurulmalı. İndeks türetilmiş veridir: daha yeni bir
    /// Siftwake'in yazdığı klasör (FormatTooNew) de silinip yeniden kurulur.</summary>
    public bool RebuildRequired => NativeContentIndex.NeedsRebuild((SiftwakeStatus)Code);
}

/// <summary>
/// Siftwake'in resmi C# kütüphanesi üzerinden içerik indeksi. Yol indekste saklanmaz: çağıran, belge
/// kimliğinden (ContentIndexer.DocIdOf) yola kendi eşler. İndeks klasörü yalnızca bu indekse ayrılmalıdır.
/// </summary>
public sealed class NativeContentIndex : IContentIndex
{
    private const int MaxHitsLimit = 200;
    private readonly SiftwakeIndex _index;

    private NativeContentIndex(SiftwakeIndex index) => _index = index;

    internal static bool NeedsRebuild(SiftwakeStatus s) =>
        s is SiftwakeStatus.RebuildRequired or SiftwakeStatus.Poisoned or SiftwakeStatus.FormatTooNew;

    /// <summary>DLL yanında ve beklenen ABI sürümünde mi.</summary>
    public static bool IsAvailable()
    {
        try { return SiftwakeIndex.EngineVersion.Length > 0; }
        catch (Exception e) when (e is PlatformNotSupportedException or InvalidOperationException or EntryPointNotFoundException) { return false; }
    }

    /// <exception cref="ContentIndexException">Açılamadı; RebuildRequired ise klasör silinip yeniden denenmeli.</exception>
    public static NativeContentIndex Open(string directory)
    {
        if (!IsAvailable()) throw new ContentIndexException(-1, "siftwake_capi.dll yok ya da sürümü uymuyor");
        Directory.CreateDirectory(directory);
        // Başlık saklanmaz (dosya adı araması zaten ayrı); bakım Siftwake'in kendi arka plan iş parçacığında.
        return Run(() => new NativeContentIndex(SiftwakeIndex.Open(directory, new IndexOptions { StoreTitles = false })));
    }

    public void Upsert(ulong docId, string path, long mtimeTicks, long size, string text) =>
        Run(() => _index.Upsert(docId, text, modified: mtimeTicks, size: (ulong)size));

    public void UpsertBatch(IReadOnlyList<ContentDoc> docs)
    {
        if (docs.Count == 0) return;
        Run(() => _index.Upsert(docs.Select(d => new Document(d.DocId, d.Text, Modified: d.MtimeTicks, Size: (ulong)d.Size))));
    }

    public void Remove(ulong docId) => Run(() => _index.Remove(docId));

    public ContentStat? DocStat(ulong docId) => Run<ContentStat?>(() =>
        _index.GetInfo(docId) is { } info ? new ContentStat(info.Modified, (long)info.Size) : null);

    public IReadOnlyList<ulong> ListDocIds() => Run(() => _index.GetIds());

    public ContentSearchResult Search(string query, int maxHits = 50)
    {
        if (string.IsNullOrWhiteSpace(query)) return new ContentSearchResult(ContentIndexError.None, [], 0, false);
        var options = new SearchOptions { Order = Order.NewestFirst, Limit = Math.Clamp(maxHits, 1, MaxHitsLimit) };
        try
        {
            var found = _index.Search(query, options);
            return new ContentSearchResult(ContentIndexError.None, [.. found.Ids.Select(id => new ContentHit(id))],
                (int)Math.Min(found.Total, int.MaxValue), !found.TotalIsExact);
        }
        catch (ObjectDisposedException) { return new ContentSearchResult(ContentIndexError.None, [], 0, false); } // ayar değişirken kapanan indeks
        catch (SiftwakeException e) when (NeedsRebuild(e.Status)) { return ContentSearchResult.Fail(ContentIndexError.RebuildRequired); }
        catch (SiftwakeException e) { throw Wrap(e); }
    }

    public void Maintain(CancellationToken ct = default) => Run(() =>
    {
        _index.Maintain(ct);
        _index.Flush();
    });

    public void Dispose() => _index.Dispose();

    private static ContentIndexException Wrap(SiftwakeException e) => new((int)e.Status, $"siftwake {(int)e.Status}: {e.Message}");

    private static void Run(Action action) => Run(() => { action(); return 0; });

    private static T Run<T>(Func<T> action)
    {
        try { return action(); }
        catch (SiftwakeException e) { throw Wrap(e); }
    }
}
