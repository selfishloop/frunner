using Frunner.Core.Extract;

namespace Frunner.Core.Content;

public readonly record struct ContentFile(string Path, long MtimeTicks, long Size);

/// <summary>Metin çıkarıcı; ExtractSupervisor uygular (testlerde sahtesi kullanılır).</summary>
public interface IContentExtractor
{
    Task<ExtractResult> ExtractAsync(string path, int capBytes, CancellationToken ct = default);
}

public readonly record struct ContentSyncReport(int Added, int Updated, int Unchanged, int Removed, int Failed);

/// <summary>
/// Dosya listesini indeksle uzlaştırır: yeni/değişen dosyanın metnini çıkarıp toplu yazar, kaybolanı siler,
/// aynı kalanı (mtime + boyut) atlar. Motordan bağımsızdır.
/// </summary>
public sealed class ContentIndexer(IContentIndex index, IContentExtractor extractor, int capBytes = 200_000)
{
    const int BatchDocs = 100, BatchChars = 4_000_000;

    /// <summary>Yoldan kararlı 64 bit kimlik (FNV-1a, katlanmış yol).</summary>
    public static ulong DocIdOf(string path)
    {
        ulong h = 14695981039346656037UL;
        foreach (var c in TurkishText.Fold(path))
        {
            h = (h ^ (byte)c) * 1099511628211UL;
            h = (h ^ (byte)(c >> 8)) * 1099511628211UL;
        }
        return h;
    }

    /// <summary>
    /// Verilen dosyaları işler (silme yapmaz). <paramref name="done"/>: indekste güncel olduğu kesinleşen her dosya
    /// (yazma commit edildikten sonra). Başarısız = geçici hata, sonra yeniden denenir.
    /// </summary>
    public async Task<ContentSyncReport> IndexFilesAsync(IEnumerable<ContentFile> files,
        Action<ContentFile>? done = null, CancellationToken ct = default)
    {
        int added = 0, updated = 0, same = 0, failed = 0, chars = 0;
        var docs = new List<ContentDoc>();
        var pending = new List<ContentFile>();
        var queued = new HashSet<ulong>();

        void Write()
        {
            if (docs.Count == 0) return;
            index.UpsertBatch(docs);
            foreach (var f in pending) done?.Invoke(f);
            docs.Clear();
            pending.Clear();
            queued.Clear();
            chars = 0;
        }

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            ulong id = DocIdOf(file.Path);
            if (queued.Contains(id)) continue;
            var stat = index.DocStat(id);
            if (stat is { } s && s.MtimeTicks == file.MtimeTicks && s.Size == file.Size)
            {
                same++;
                done?.Invoke(file);
                continue;
            }

            var r = await extractor.ExtractAsync(file.Path, capBytes, ct).ConfigureAwait(false);
            if (r.Status is not (ExtractStatus.Ok or ExtractStatus.Empty or ExtractStatus.Unsupported or ExtractStatus.TooLarge))
            {
                failed++;
                continue;
            }
            // Boş/desteklenmeyen de kaydedilir (metinsiz): dosya değişmedikçe tekrar denenmez.
            var text = r.Status == ExtractStatus.Ok ? r.Text : "";
            docs.Add(new ContentDoc(id, file.Path, file.MtimeTicks, file.Size, text));
            pending.Add(file);
            queued.Add(id);
            chars += text.Length;
            if (stat is null) added++; else updated++;
            if (docs.Count >= BatchDocs || chars >= BatchChars) Write();
        }
        Write();
        return new(added, updated, same, 0, failed);
    }

    public Task<ContentSyncReport> IndexFileAsync(ContentFile file, CancellationToken ct = default) =>
        IndexFilesAsync([file], null, ct);

    public void RemoveFile(string path) => index.Remove(DocIdOf(path));

    /// <summary>Tam uzlaştırma: <paramref name="current"/> dışında kalan kayıtlar silinir.</summary>
    public async Task<ContentSyncReport> SyncAsync(IEnumerable<ContentFile> current, CancellationToken ct = default)
    {
        var files = current.ToList();
        var report = await IndexFilesAsync(files, null, ct).ConfigureAwait(false);
        var keep = files.Select(f => DocIdOf(f.Path)).ToHashSet();
        int removed = 0;
        foreach (var id in index.ListDocIds())
            if (!keep.Contains(id)) { index.Remove(id); removed++; }
        index.Maintain(ct);
        return report with { Removed = removed };
    }
}
