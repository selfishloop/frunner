using Frunner.Core.Mail;
using Frunner.Launcher;
using Frunner.Plugins.Mail;

namespace Frunner.Tests;

public sealed class MailTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "frunner-mail-" + Guid.NewGuid().ToString("N"));
    string IndexPath => Path.Combine(_dir, "mail-index.bin");

    public MailTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static MailEntry M(string id, int day, string from, string subject, string body = "") =>
        new(id, new DateTime(2026, 9, day), from, subject, body);

    MailIndex Build(params MailEntry[] entries)
    {
        MailIndex.Write(IndexPath, entries, DateTime.UtcNow);
        return MailIndex.Load(IndexPath)!;
    }

    [Fact]
    public void RoundTrip_KeepsOriginalTextAndOrdersNewestFirst()
    {
        var index = Build(M("0A0B", 1, "Ayşe Yılmaz", "Fatura Mart"), M("0A0C", 5, "Ahmet", "Fatura Nisan"));
        var hits = index.Search("fatura");
        Assert.Equal(2, hits.Count);
        Assert.Equal("Fatura Nisan", hits[0].Subject); // aynı puan: yeni önde
        Assert.Equal("0A0C", hits[0].EntryId);
        Assert.Equal(new DateTime(2026, 9, 5), hits[0].Received);
        Assert.Equal("Ayşe Yılmaz", hits[1].From);
    }

    [Fact]
    public void Search_FoldsTurkishLetters_InQueryAndText()
    {
        var index = Build(M("01", 1, "Şirket Muhasebe", "ŞARTNAME görüşmesi"));
        Assert.Single(index.Search("sartname"));
        Assert.Single(index.Search("GÖRÜŞME"));
        Assert.Single(index.Search("sirket"));
    }

    [Fact]
    public void Search_MatchesWordStartsOnly_NotMiddleOfWords()
    {
        var index = Build(M("01", 1, "x", "Teklif ekte", "ortak çalışma"));
        Assert.Empty(index.Search("lif"));      // kelimenin ortası
        Assert.Single(index.Search("tek"));     // kelime başı
        Assert.Single(index.Search("çalış"));   // gövdede
    }

    [Fact]
    public void Search_RequiresAllWords_AnywhereInSubjectFromOrBody()
    {
        var index = Build(M("01", 1, "Mehmet Kaya", "Sipariş onayı", "kargo yarın"), M("02", 2, "Mehmet Kaya", "Toplantı"));
        Assert.Single(index.Search("mehmet sipariş"));
        Assert.Single(index.Search("mehmet kargo"));
        Assert.Empty(index.Search("mehmet sevkiyat"));
    }

    [Fact]
    public void Search_RanksSubjectAboveSenderAboveBody()
    {
        var index = Build(
            M("0A", 9, "x", "diğer", "rapor ekte"),      // gövde
            M("0B", 8, "Rapor Servisi", "diğer"),        // gönderen
            M("0C", 1, "x", "Rapor hazır"));             // konu (eski olsa da önde)
        Assert.Equal(["0C", "0B", "0A"], index.Search("rapor").Select(h => h.EntryId));
    }

    [Fact]
    public void Snapshot_RoundTripsRecordsAndFolderStates_AndSearchStillWorks()
    {
        var a = MailRecord.Create(M("0A0B", 1, "Ayşe", "Fatura Mart", "ödeme"), 0);
        var b = MailRecord.Create(M("0A0C", 2, "Ali", "Rapor"), 1);
        var folders = new[] { new MailFolderState("F1", 10, 111), new MailFolderState("F2", 20, 222) };
        MailIndex.WriteRecords(IndexPath, [a, b], folders, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc));

        var snap = MailIndex.ReadSnapshot(IndexPath)!;
        Assert.Equal(["0A0B", "0A0C"], snap.Records.Select(r => r.EntryId));
        Assert.Equal([0, 1], snap.Records.Select(r => r.Folder));
        Assert.Equal(["F1", "F2"], snap.Folders.Select(f => f.Id));
        Assert.Equal([10, 20], snap.Folders.Select(f => f.RowCount));
        Assert.Equal(new DateTime(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc), snap.LastFullCheckUtc);

        // geri yazılan ham kayıtlar aranabilir kalır
        MailIndex.WriteRecords(IndexPath, snap.Records, snap.Folders, snap.BuiltUtc, snap.LastFullCheckUtc);
        Assert.Single(MailIndex.Load(IndexPath)!.Search("odeme"));
        Assert.Null(MailIndex.ReadSnapshot(Path.Combine(_dir, "yok.bin")));
    }

    [Fact]
    public void Search_TooShortOrEmptyQuery_ReturnsNothing()
    {
        var index = Build(M("01", 1, "a", "abc"));
        Assert.Empty(index.Search("a"));
        Assert.Empty(index.Search("  "));
    }

    [Fact]
    public void Load_MissingOrCorruptFile_ReturnsNull()
    {
        Assert.Null(MailIndex.Load(IndexPath));
        File.WriteAllBytes(IndexPath, [1, 2, 3, 4, 5]);
        Assert.Null(MailIndex.Load(IndexPath));
        Build(M("01", 1, "a", "bcd"));
        var bytes = File.ReadAllBytes(IndexPath);
        File.WriteAllBytes(IndexPath, bytes[..^3]); // kesik dosya
        Assert.Null(MailIndex.Load(IndexPath));
    }

    // ---- sağlayıcı

    MailProvider Provider(string? syncExe = null) => new(IndexPath, syncExe ?? Path.Combine(_dir, "yok.exe"));
    static Task<IReadOnlyList<LaunchResult>> Ask(MailProvider p, string q) => p.QueryAsync(q, CancellationToken.None);

    [Theory]
    [InlineData("fatura")]
    [InlineData("mail")]
    [InlineData("mailbox kurulumu")] // önek ayrı sözcük olmalı
    public async Task Provider_IgnoresQueriesWithoutMailPrefixAndText(string q)
    {
        Build(M("01", 1, "a", "fatura"));
        Assert.Empty(await Ask(Provider(), q));
    }

    [Fact]
    public async Task Provider_ReturnsMailRows_WithEntryIdAsTarget()
    {
        Build(M("0A0B", 3, "Ayşe", "Fatura Mart"));
        var r = Assert.Single(await Ask(Provider(), "Mail fatura"));
        Assert.Equal(ResultKind.Mail, r.Kind);
        Assert.Equal("Fatura Mart", r.Title);
        Assert.Equal("Ayşe · 03.09.2026", r.Subtitle);
        Assert.Equal("0A0B", r.Target);
        Assert.Single(await Ask(Provider(), "posta fatura")); // ikinci önek
    }

    [Fact]
    public async Task Provider_WithoutIndex_ExplainsInsteadOfSilence()
    {
        var r = Assert.Single(await Ask(Provider(), "mail fatura"));
        Assert.Equal("", r.Target);
        Assert.Contains("frunner-mailsync.exe", r.Subtitle); // yan uygulama yok

        var exe = Path.Combine(_dir, "frunner-mailsync.exe");
        File.WriteAllText(exe, "");
        r = Assert.Single(await Ask(Provider(exe), "mail fatura"));
        Assert.Contains("Outlook", r.Subtitle);
    }

    [Fact]
    public async Task Provider_PrefixOnly_ShowsHintRow_AndIsMailQueryDetectsMode()
    {
        Build(M("01", 1, "a", "fatura"));
        var r = Assert.Single(await Ask(Provider(), "mail "));
        Assert.Equal("", r.Target);
        Assert.Equal("Outlook maillerinde ara", r.Title);
        Assert.True(MailProvider.IsMailQuery("mail "));
        Assert.True(MailProvider.IsMailQuery("Posta fa"));
        Assert.False(MailProvider.IsMailQuery("mail"));      // boşluk yazılmadan mod açılmaz
        Assert.False(MailProvider.IsMailQuery("mailbox x"));
    }

    [Fact]
    public async Task Provider_NoMatch_SaysSo()
    {
        Build(M("01", 1, "a", "fatura"));
        var r = Assert.Single(await Ask(Provider(), "mail sevkiyat"));
        Assert.Equal("", r.Target);
        Assert.Equal("Eşleşen mail yok", r.Title);
    }

    [Fact]
    public async Task Provider_ReloadsWhenIndexFileChanges()
    {
        var p = Provider();
        Build(M("01", 1, "a", "fatura"));
        Assert.Single(await Ask(p, "mail fatura"));
        Build(M("01", 1, "a", "fatura"), M("02", 2, "a", "fatura nisan"));
        File.SetLastWriteTimeUtc(IndexPath, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(2, (await Ask(p, "mail fatura")).Count);
    }

    [Fact]
    public void MailRows_AreNotWrittenToUsageHistory_AndOpenWithOutlookArguments()
    {
        Assert.Equal("/select \"outlook:0A0B\"", Launch.MailArguments("0A0B"));
        Assert.Equal("Konu", Launch.CopyText(new LaunchResult(ResultKind.Mail, "Konu", "", "0A0B", 1)));
    }
}

public sealed class MailSettingTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("frunner-mailset-").FullName;
    string IndexPath => Path.Combine(_dir, "mail-index.bin");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    void BuildIndex() => Frunner.Core.Mail.MailIndex.Write(IndexPath, [new Frunner.Core.Mail.MailEntry("0A0B", new DateTime(2026, 9, 3), "Ayşe", "Fatura Mart", "")], new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task Disabled_AnswersNothing_EvenWithAnIndex()
    {
        BuildIndex();
        var provider = new Frunner.Plugins.Mail.MailProvider(IndexPath, Path.Combine(_dir, "yok.exe"), enabled: false);
        Assert.False(provider.Enabled);
        Assert.Empty(await provider.QueryAsync("mail fatura", CancellationToken.None));
        await provider.SetEnabledAsync(true);
        Assert.Single(await provider.QueryAsync("mail fatura", CancellationToken.None));
        await provider.SetEnabledAsync(false);
        Assert.Empty(await provider.QueryAsync("mail fatura", CancellationToken.None));
    }

    [Fact]
    public async Task SetEnabledAsync_StartsAndStopsTheSyncLoop()
    {
        var log = Path.Combine(_dir, "calisti.log");
        var cmd = Path.Combine(_dir, "sync.cmd");
        File.WriteAllText(cmd, $"@echo x>>\"{log}\"\r\n");
        await using var provider = new Frunner.Plugins.Mail.MailProvider(IndexPath, cmd, TimeSpan.FromMilliseconds(100), enabled: false);
        provider.Start();
        await Task.Delay(600);
        Assert.False(File.Exists(log));                       // kapalıyken yan uygulama hiç çalışmaz

        await provider.SetEnabledAsync(true);
        await WaitUntil(() => File.Exists(log) && File.ReadAllLines(log).Length >= 2);   // açılınca döngü başlar

        await provider.SetEnabledAsync(false);
        await Task.Delay(300);
        var count = File.ReadAllLines(log).Length;
        await Task.Delay(700);
        Assert.Equal(count, File.ReadAllLines(log).Length);   // kapatınca durur
    }

    static async Task WaitUntil(Func<bool> condition, int timeoutMs = 8000)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (!condition()) { if (Environment.TickCount64 > until) throw new TimeoutException("koşul sağlanmadı"); await Task.Delay(50); }
    }

    [Fact]
    public void Status_ReadsTheHeaderWithoutLoadingTheIndex_AndDeleteRemovesTheFile()
    {
        var provider = new Frunner.Plugins.Mail.MailProvider(IndexPath, Path.Combine(_dir, "yok.exe"));
        Assert.Equal(0, provider.Status().Count);
        Assert.False(provider.Status().HasSyncTool);

        BuildIndex();
        var status = provider.Status();
        Assert.Equal(1, status.Count);
        Assert.Equal(new DateTime(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc).ToLocalTime(), status.LastSync);

        Assert.True(provider.DeleteIndex());
        Assert.False(File.Exists(IndexPath));
        Assert.Equal(0, provider.Status().Count);
        Assert.True(provider.DeleteIndex());                  // dosya yokken de başarılı
    }

    [Fact]
    public void PeekHeader_RejectsGarbage()
    {
        File.WriteAllBytes(IndexPath, [1, 2, 3]);
        Assert.Null(Frunner.Core.Mail.MailIndex.PeekHeader(IndexPath));
        Assert.Null(Frunner.Core.Mail.MailIndex.PeekHeader(Path.Combine(_dir, "yok.bin")));
    }
}
