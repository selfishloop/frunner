namespace Frunner.Core.Content;

public enum ContentIndexError
{
    None = 0,
    /// <summary>İndeks bozuk ya da eski biçimde: silinip yeniden kurulmalı.</summary>
    RebuildRequired,
}

public readonly record struct ContentStat(long MtimeTicks, long Size);

public readonly record struct ContentHit(ulong DocId);

public readonly record struct ContentDoc(ulong DocId, string Path, long MtimeTicks, long Size, string Text);

public readonly record struct ContentSearchResult(
    ContentIndexError Error, IReadOnlyList<ContentHit> Hits, int TotalCount, bool TotalIsApproximate)
{
    public static ContentSearchResult Fail(ContentIndexError e) => new(e, [], 0, false);
}

/// <summary>
/// İçerik indeksi motoru sözleşmesi. Motor Siftwake (NativeContentIndex) ya da testler için bellek içi olabilir;
/// Frunner kodu yalnızca bunu bilir. İşlemler idempotent'tir.
/// </summary>
public interface IContentIndex : IDisposable
{
    /// <summary>Belgeyi ekler ya da yerini alır; eski içerikteki sözcükler artık bulunmaz.</summary>
    void Upsert(ulong docId, string path, long mtimeTicks, long size, string text);

    /// <summary>Birden çok belgeyi tek seferde yazar; kimlikler yinelenmemeli.</summary>
    void UpsertBatch(IReadOnlyList<ContentDoc> docs)
    {
        foreach (var d in docs) Upsert(d.DocId, d.Path, d.MtimeTicks, d.Size, d.Text);
    }

    void Remove(ulong docId);

    /// <summary>Belge indekste yoksa null.</summary>
    ContentStat? DocStat(ulong docId);

    /// <summary>İndekste kayıtlı bütün belge kimlikleri (kaybolan dosyaları silmek için).</summary>
    IReadOnlyList<ulong> ListDocIds();

    /// <summary>Boşlukla ayrılmış terimler, hepsi AND, sözcük başı, Türkçe katlamalı; en yeni dosya önce.</summary>
    ContentSearchResult Search(string query, int maxHits = 50);

    /// <summary>Toplu yazma bittikten sonra arama yapılarını kurar ve diske yazar.</summary>
    void Maintain(CancellationToken ct = default) { }
}
