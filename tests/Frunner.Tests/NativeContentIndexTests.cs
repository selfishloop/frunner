using Frunner.Core.Content;

namespace Frunner.Tests;

/// <summary>Gerçek siftwake_capi.dll ile; DLL derlenmemişse testler hiçbir şey sınamadan geçer.</summary>
public sealed class NativeContentIndexTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "frunner-sw-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static ulong[] Ids(IContentIndex index, string query) => [.. index.Search(query).Hits.Select(h => h.DocId)];

    [Fact]
    public void WritesSearchesNewestFirstAndSurvivesReopen()
    {
        if (!NativeContentIndex.IsAvailable()) return;
        using (var index = NativeContentIndex.Open(_dir))
        {
            Assert.Empty(index.ListDocIds());
            Assert.Null(index.DocStat(1));
            index.Upsert(1, "a", 10, 100, "ŞARTNAME ve teslimat kitaplarımızdan");
            index.Upsert(2, "b", 20, 200, "teslimat koşulları");
            index.Upsert(ulong.MaxValue, "bos", 30, 0, "");

            Assert.Equal([2UL, 1UL], Ids(index, "teslimat"));
            Assert.Equal([1UL], Ids(index, "sartname TESLİMAT"));
            Assert.Equal([1UL], Ids(index, "kitap"));
            Assert.Empty(Ids(index, "lar"));
            Assert.Empty(Ids(index, "   "));
            Assert.Equal(new ContentStat(20, 200), index.DocStat(2));

            index.Maintain();
            Assert.Equal([2UL, 1UL], Ids(index, "teslimat"));
            Assert.Single(index.Search("teslimat", 1).Hits);
        }
        using (var index = NativeContentIndex.Open(_dir))
        {
            Assert.Equal([1UL, 2UL, ulong.MaxValue], index.ListDocIds().Order());
            index.Upsert(1, "a", 40, 100, "yeni metin");
            index.Remove(2);
            index.Remove(2);
            Assert.Empty(Ids(index, "teslimat"));
            Assert.Equal([1UL], Ids(index, "yeni"));
            Assert.Equal(2, index.ListDocIds().Count);
        }
    }

    [Fact]
    public void SecondOpenOfTheSameDirectoryFails()
    {
        if (!NativeContentIndex.IsAvailable()) return;
        using var first = NativeContentIndex.Open(_dir);
        var error = Assert.Throws<ContentIndexException>(() => NativeContentIndex.Open(_dir));
        Assert.Equal(-13, error.Code);
        Assert.False(error.RebuildRequired);
    }
}
