namespace Frunner.Core.Content;

/// <summary>
/// Sözleşmeye uyan basit bellek içi motor: testler için.
/// Her sorguda bütün belgeleri tarar; büyük veri için DEĞİL.
/// </summary>
public sealed class InMemoryContentIndex : IContentIndex
{
    private sealed record Doc(string Path, long Mtime, long Size, string Folded);

    private readonly Dictionary<ulong, Doc> _docs = [];
    private readonly Lock _lock = new();

    public void Upsert(ulong docId, string path, long mtimeTicks, long size, string text)
    {
        var doc = new Doc(path, mtimeTicks, size, TurkishText.Fold(text));
        lock (_lock) _docs[docId] = doc;
    }

    public void Remove(ulong docId)
    {
        lock (_lock) _docs.Remove(docId);
    }

    public ContentStat? DocStat(ulong docId)
    {
        lock (_lock) return _docs.TryGetValue(docId, out var d) ? new ContentStat(d.Mtime, d.Size) : null;
    }

    public IReadOnlyList<ulong> ListDocIds()
    {
        lock (_lock) return [.. _docs.Keys];
    }

    public ContentSearchResult Search(string query, int maxHits = 50)
    {
        var terms = TurkishText.Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0) return new ContentSearchResult(ContentIndexError.None, [], 0, false);

        List<(ulong Id, long Mtime)> found = [];
        lock (_lock)
        {
            foreach (var (id, d) in _docs)
                if (terms.All(t => StartsAWord(d.Folded, t))) found.Add((id, d.Mtime));
        }
        var hits = found
            .OrderByDescending(f => f.Mtime).ThenBy(f => f.Id)
            .Take(maxHits)
            .Select(f => new ContentHit(f.Id))
            .ToList();
        return new ContentSearchResult(ContentIndexError.None, hits, found.Count, false);
    }

    private static bool StartsAWord(string text, string term)
    {
        for (int at = 0; (at = text.IndexOf(term, at, StringComparison.Ordinal)) >= 0; at++)
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1])) return true;
        return false;
    }

    public void Dispose() { }
}
