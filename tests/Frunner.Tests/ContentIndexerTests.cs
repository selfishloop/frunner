using Frunner.Core.Content;
using Frunner.Core.Extract;

namespace Frunner.Tests;

public sealed class ContentIndexerTests
{
    private sealed class FakeExtractor : IContentExtractor
    {
        public Dictionary<string, ExtractResult> Results { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int Calls { get; private set; }

        public Task<ExtractResult> ExtractAsync(string path, int capBytes, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(Results.TryGetValue(path, out var r) ? r : new ExtractResult(ExtractStatus.Failed, "", false, "yok"));
        }

        public void Set(string path, string text) => Results[path] = new(ExtractStatus.Ok, text, false, null);
    }

    private static (InMemoryContentIndex Index, FakeExtractor Ex, ContentIndexer Indexer) Make()
    {
        var index = new InMemoryContentIndex();
        var ex = new FakeExtractor();
        return (index, ex, new ContentIndexer(index, ex));
    }

    private static ContentFile F(string path, long mtime = 1, long size = 10) => new(path, mtime, size);

    [Fact]
    public async Task SearchFoldsTurkishAndRequiresAllTerms()
    {
        var (index, ex, indexer) = Make();
        ex.Set(@"C:\a.txt", "ŞARTNAME ve teslimat koşulları");
        ex.Set(@"C:\b.txt", "sadece teslimat");
        await indexer.SyncAsync([F(@"C:\a.txt"), F(@"C:\b.txt")]);

        Assert.Equal(2, index.Search("teslimat").TotalCount);
        var both = index.Search("sartname TESLİMAT");
        Assert.Single(both.Hits);
        Assert.Equal(ContentIndexer.DocIdOf(@"C:\a.txt"), both.Hits[0].DocId);
        Assert.Equal(1, index.Search("SARTNAME").TotalCount);
    }

    [Fact]
    public async Task UnchangedFilesAreSkipped_ChangedFilesAreReplaced()
    {
        var (index, ex, indexer) = Make();
        ex.Set(@"C:\a.txt", "eski kelime");
        var first = await indexer.SyncAsync([F(@"C:\a.txt")]);
        Assert.Equal(1, first.Added);

        var again = await indexer.SyncAsync([F(@"C:\a.txt")]);
        Assert.Equal(1, again.Unchanged);
        Assert.Equal(1, ex.Calls); // ikinci turda çıkarıcıya gidilmedi

        ex.Set(@"C:\a.txt", "yeni sözcük");
        var changed = await indexer.SyncAsync([F(@"C:\a.txt", mtime: 2)]);
        Assert.Equal(1, changed.Updated);
        Assert.Equal(0, index.Search("eski").TotalCount); // eski içerik düştü
        Assert.Equal(1, index.Search("sozcuk").TotalCount);
    }

    [Fact]
    public async Task VanishedFilesAreRemoved()
    {
        var (index, ex, indexer) = Make();
        ex.Set(@"C:\a.txt", "birinci belge");
        ex.Set(@"C:\b.txt", "ikinci belge");
        await indexer.SyncAsync([F(@"C:\a.txt"), F(@"C:\b.txt")]);

        var report = await indexer.SyncAsync([F(@"C:\a.txt")]);
        Assert.Equal(1, report.Removed);
        Assert.Equal(0, index.Search("ikinci").TotalCount);
        Assert.Single(index.ListDocIds());
    }

    [Fact]
    public async Task EmptyIsRecordedButFailedIsRetried()
    {
        var (index, ex, indexer) = Make();
        ex.Results[@"C:\scan.pdf"] = new(ExtractStatus.Empty, "", false, null);
        ex.Results[@"C:\locked.docx"] = new(ExtractStatus.Failed, "", false, "okunamadı (kilitli olabilir)");

        var r1 = await indexer.SyncAsync([F(@"C:\scan.pdf"), F(@"C:\locked.docx")]);
        Assert.Equal(1, r1.Added);
        Assert.Equal(1, r1.Failed);
        Assert.Single(index.ListDocIds());

        ex.Set(@"C:\locked.docx", "artık açıldı");
        var r2 = await indexer.SyncAsync([F(@"C:\scan.pdf"), F(@"C:\locked.docx")]);
        Assert.Equal(1, r2.Unchanged); // boş PDF tekrar denenmedi
        Assert.Equal(1, r2.Added);     // kilitli dosya şimdi alındı
        Assert.Equal(1, index.Search("acildi").TotalCount);
    }

    [Fact]
    public async Task NewerFilesComeFirst()
    {
        var (index, ex, indexer) = Make();
        ex.Set(@"C:\old.txt", "teklif teklif");
        ex.Set(@"C:\new.txt", "teklif");
        await indexer.SyncAsync([F(@"C:\old.txt", 1), F(@"C:\new.txt", 5)]);

        var ids = index.Search("teklif").Hits.Select(h => h.DocId).ToArray();
        Assert.Equal([ContentIndexer.DocIdOf(@"C:\new.txt"), ContentIndexer.DocIdOf(@"C:\old.txt")], ids);
    }

    [Fact]
    public void TermsMatchTheStartOfAWordOnly()
    {
        var index = new InMemoryContentIndex();
        index.Upsert(1, @"C:\x.txt", 1, 1, "(kitaplarımızdan)");
        Assert.Equal(1, index.Search("kitap").TotalCount);
        Assert.Equal(1, index.Search("k").TotalCount);
        Assert.Equal(0, index.Search("lar").TotalCount);
    }

    [Fact]
    public void DocIdIsStableAndCaseInsensitive()
    {
        Assert.Equal(ContentIndexer.DocIdOf(@"C:\Dosya.TXT"), ContentIndexer.DocIdOf(@"c:\dosya.txt"));
        Assert.NotEqual(ContentIndexer.DocIdOf(@"C:\a.txt"), ContentIndexer.DocIdOf(@"C:\b.txt"));
    }

    [Fact]
    public async Task RealWorkerFeedsTheIndexEndToEnd()
    {
        const string worker = @"D:\Vibeprojects\sdb\target\release\frunner-extract.exe";
        if (!File.Exists(worker)) return;
        var dir = Path.Combine(Path.GetTempPath(), "frunner-ci-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = Path.Combine(dir, "teklif.txt");
            File.WriteAllText(p, "Şartname ve teslimat tarihi");
            var fi = new FileInfo(p);
            using var sup = new ExtractSupervisor(new ExtractSupervisorOptions { ExePath = worker });
            using var index = new InMemoryContentIndex();
            var indexer = new ContentIndexer(index, sup);

            var r = await indexer.SyncAsync([new ContentFile(p, fi.LastWriteTimeUtc.Ticks, fi.Length)]);
            Assert.Equal(1, r.Added);
            Assert.Equal(1, index.Search("SARTNAME teslimat").TotalCount);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
