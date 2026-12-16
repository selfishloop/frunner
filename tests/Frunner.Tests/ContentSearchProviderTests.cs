using Frunner.Core.Content;
using Frunner.Core.Extract;
using Frunner.Launcher;
using Frunner.Launcher.Content;

namespace Frunner.Tests;

public sealed class ContentSearchProviderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "frunner-csp-" + Guid.NewGuid().ToString("N"));
    private string Docs => Path.Combine(_dir, "docs");

    private sealed class ReadingExtractor : IContentExtractor
    {
        public Task<ExtractResult> ExtractAsync(string path, int capBytes, CancellationToken ct = default) =>
            Task.FromResult(new ExtractResult(ExtractStatus.Ok, File.ReadAllText(path), false, null));
    }

    public ContentSearchProviderTests() => Directory.CreateDirectory(Docs);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private ContentSearchProvider Make(IReadOnlyList<string>? roots = null, bool native = false) => new(
        roots ?? [Docs], ["node_modules"], enabled: true, directory: Path.Combine(_dir, "index"),
        openIndex: native ? () => NativeContentIndex.Open(Path.Combine(_dir, "index")) : () => new InMemoryContentIndex(),
        createExtractor: () => new ReadingExtractor(), debounce: TimeSpan.FromMilliseconds(50));

    private static async Task<IReadOnlyList<LaunchResult>> Until(ContentSearchProvider p, string query, int count)
    {
        IReadOnlyList<LaunchResult> r = [];
        for (int i = 0; i < 400; i++)
        {
            r = await p.QueryAsync(query, default);
            if (r.Count == count && !p.Status().Working) return r;
            await Task.Delay(25);
        }
        Assert.Fail($"'{query}': {r.Count} sonuç, beklenen {count}; hata: {p.Status().Error}");
        return r;
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(Docs, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndexesFoldersAndFollowsChanges(bool native)
    {
        if (native && !NativeContentIndex.IsAvailable()) return;
        var kept = Write("a.txt", "teslimat şartnamesi");
        Write(@"node_modules\x.txt", "teslimat");
        Write("resim.png", "teslimat");
        await using var p = Make(native: native);
        p.Start();

        var first = await Until(p, "sartname", 1);
        Assert.Equal(kept, first[0].Target);
        Assert.Single(await Until(p, "içerik teslimat", 1));

        var added = Write(@"alt\b.txt", "teslimat tarihi");
        await Until(p, "teslimat", 2);

        File.WriteAllText(added, "başka konu");
        await Until(p, "teslimat", 1);
        File.Delete(kept);
        await Until(p, "teslimat", 0);

        Directory.Move(Path.Combine(Docs, "alt"), Path.Combine(Docs, "tasinan"));
        for (int i = 0; ; i++)
        {
            var moved = await p.QueryAsync("başka", default);
            if (moved.Count == 1 && moved[0].Target.Contains("tasinan")) break;
            Assert.True(i < 400, "taşınan klasör yeni yoluyla bulunmadı");
            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task SkipsBuildOutputFoldersAndMachineOutputFiles()
    {
        Write("a.txt", "teslimat");
        Write(@"target\debug\b.txt", "teslimat");
        Write(@"proje\obj\c.txt", "teslimat");
        Write("veri.json", "teslimat");
        Write("veri.xml", "teslimat");
        await using var p = Make();
        p.Start();
        await Until(p, "teslimat", 1);

        Write(@"dist\d.txt", "teslimat"); // izleyici de atlamalı
        Write("yeni.txt", "teslimat");
        await Until(p, "teslimat", 2);
        Assert.DoesNotContain((await p.QueryAsync("teslimat", default)), r => r.Target.Contains(@"\dist\"));
    }

    [Fact]
    public async Task CodeFilesAreIndexedOnlyWhenEnabled()
    {
        Write("not.txt", "teslimat");
        Write("kaynak.cpp", "teslimat");
        Write("betik.py", "teslimat");
        await using var p = Make();
        p.Start();
        Assert.Single(await Until(p, "teslimat", 1));

        await p.ConfigureAsync(true, [Docs], ["node_modules"], includeCode: true);
        await Until(p, "teslimat", 3);

        await p.ConfigureAsync(true, [Docs], ["node_modules"], includeCode: false);
        await Until(p, "teslimat", 1);
    }

    [Fact]
    public async Task MissingRootDoesNotEraseWhatIsAlreadyIndexed()
    {
        if (!NativeContentIndex.IsAvailable()) return;
        Write("a.txt", "teslimat");
        await using (var p = Make(native: true))
        {
            p.Start();
            await Until(p, "teslimat", 1);
        }
        await using (var p = Make([Path.Combine(_dir, "yok")], native: true))
        {
            p.Start();
            for (int i = 0; i < 100 && p.Status().Working; i++) await Task.Delay(25);
        }
        using var index = NativeContentIndex.Open(Path.Combine(_dir, "index"));
        Assert.Single(index.ListDocIds());
    }

    [Fact]
    public async Task DisabledOrShortQueriesReturnNothing()
    {
        Write("a.txt", "teslimat");
        await using var p = Make();
        Assert.Empty(await p.QueryAsync("teslimat", default)); // henüz başlamadı
        p.Start();
        await Until(p, "teslimat", 1);
        Assert.Empty(await p.QueryAsync("te", default));
        Assert.Single(await p.QueryAsync("içerik te", default));
        await p.ConfigureAsync(false, [Docs], []);
        Assert.Empty(await p.QueryAsync("teslimat", default));
    }
}
