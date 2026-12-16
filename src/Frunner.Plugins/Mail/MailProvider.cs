using System.Diagnostics;
using Frunner.Core;
using Frunner.Core.Mail;
using Frunner.Launcher;
using Frunner.Launcher.Providers;

namespace Frunner.Plugins.Mail;

/// <summary>
/// "mail fatura" (ya da "posta …"): Outlook maillerinde konu, gönderen ve gövde başında arar; Enter maili Outlook'ta açar.
/// İndeksi frunner-mailsync.exe (klasik Outlook COM, AOT dışı yan uygulama) yazar; bu sınıf onu başlatır, dosyayı bellekte tutar
/// ve değişince yeniden yükler. Outlook kapalıyken yan uygulama bir şey yapmaz, eski indeks cevap vermeye devam eder.
/// </summary>
public sealed class MailProvider : IResultProvider, IAsyncDisposable
{
    public const int Score = 700_000;
    static readonly string[] Prefixes = ["mail", "posta"];
    static readonly IReadOnlyList<LaunchResult> None = [];

    readonly string _indexPath, _syncExe;
    readonly TimeSpan _interval;
    readonly CancellationTokenSource _life = new();
    readonly object _gate = new();
    Task? _loop;
    CancellationTokenSource? _run;   // eşitleme döngüsünün ömrü: kapatılınca iptal edilir
    DateTime? _lastRunUtc;
    int _lastExitCode = -1;
    volatile bool _enabled;
    MailIndex? _index;
    DateTime _loadedStamp;

    public MailProvider(string? indexPath = null, string? syncExe = null, TimeSpan? interval = null, bool enabled = true)
    {
        _enabled = enabled;
        _indexPath = indexPath ?? Path.Combine(Frunner.Core.FrunnerPaths.LocalAppData, "Frunner", "mail-index.bin");
        _syncExe = syncExe ?? Path.Combine(AppContext.BaseDirectory, "frunner-mailsync.exe");
        _interval = interval ?? TimeSpan.FromMinutes(2); // artımlı eşitleme: değişiklik yoksa milisaniyeler
    }

    /// <summary>"mail " / "posta " ile başlıyor mu (önek + boşluk): arayüz Outlook modunu bununla gösterir.</summary>
    public static bool IsMailQuery(string query)
    {
        var t = query.TrimStart();
        int space = t.IndexOfAny([' ', '\t']);
        return space > 0 && Prefixes.Contains(TurkishText.Fold(t[..space]));
    }

    public bool HasSyncTool => File.Exists(_syncExe);

    /// <summary>Ayarlardan açılıp kapatılır. Kapalıyken sorgulara cevap vermez, eşitleme yan uygulaması çalışmaz.</summary>
    public bool Enabled => _enabled;

    /// <summary>Çalışırken aç/kapat: açınca eşitleme döngüsü başlar; kapatınca durur, çalışan yan uygulama sonlandırılır, bellekteki indeks bırakılır.</summary>
    public async Task SetEnabledAsync(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        if (enabled) { Start(); return; }
        await StopAsync();
        Trim();
    }

    async Task StopAsync()
    {
        var run = _run;
        run?.Cancel();
        if (_loop is not null) { try { await _loop; } catch (Exception) { } }
        _loop = null;
        _run = null;
        run?.Dispose();
    }

    /// <summary>İndeks dosyasını siler (gizlilik: mail başlıkları/gönderenler diskten kalksın). Eşitleme açıksa bir sonraki çalışmada baştan kurulur.</summary>
    public bool DeleteIndex()
    {
        Trim();
        try
        {
            File.Delete(_indexPath);
            File.Delete(_indexPath + ".tmp");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Ayarlar penceresi için durum: yan uygulama var mı, klasik Outlook kayıtlı mı, indekste kaç mail var ve ne zaman eşitlendi.</summary>
    public MailStatus Status()
    {
        var header = MailIndex.PeekHeader(_indexPath);
        return new MailStatus(HasSyncTool, OutlookInstalled(), header?.Count ?? 0, header is { } h ? h.BuiltUtc.ToLocalTime() : null,
            _lastRunUtc?.ToLocalTime(), _lastExitCode);
    }

    /// <param name="LastSync">İndeks dosyasının son DEĞİŞİKLİK zamanı (eşitleme değişiklik yoksa dosyayı yazmaz).</param>
    /// <param name="LastCheck">Eşitleme aracının son çalışma zamanı (bu oturumda; henüz çalışmadıysa null).</param>
    /// <param name="LastExitCode">0 tamam, 3 Outlook açık değildi, 1 hata, -1 henüz çalışmadı.</param>
    public sealed record MailStatus(bool HasSyncTool, bool OutlookInstalled, int Count, DateTime? LastSync, DateTime? LastCheck = null, int LastExitCode = -1);

    /// <summary>Klasik Outlook (COM sınıfı Outlook.Application) kayıtlı mı? Yeni Outlook COM sunmaz: yalnızca klasik sayılır.</summary>
    public static bool OutlookInstalled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey("Outlook.Application");
            return key is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    /// <summary>Yan uygulama varsa hemen ve sonra her 2 dakikada çalıştırır (gizli, düşük öncelik). Artımlıdır: yalnızca değişen klasörleri okur.</summary>
    public void Start()
    {
        if (!_enabled || _loop is not null || !HasSyncTool) return;
        var run = _run = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        _loop = Task.Run(async () =>
        {
            while (!run.IsCancellationRequested)
            {
                await RunSyncAsync(run.Token);
                try { await Task.Delay(_interval, run.Token); } catch (OperationCanceledException) { return; }
            }
        });
    }

    async Task RunSyncAsync(CancellationToken ct)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(_syncExe, "--quiet") { UseShellExecute = false, CreateNoWindow = true });
            if (p is null) return;
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
            try { await p.WaitForExitAsync(ct); (_lastRunUtc, _lastExitCode) = (DateTime.UtcNow, p.ExitCode); }
            catch (OperationCanceledException)
            {
                try { if (!p.HasExited) p.Kill(); } catch (Exception) { } // kapatıldı: yarım kalan eşitleme dursun
                throw;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        catch (OperationCanceledException) { }
    }

    /// <summary>Boşta bellek tasarrufu: indeks bırakılır, sonraki aramada dosyadan yeniden yüklenir.</summary>
    public void Trim() { lock (_gate) { _index = null; _loadedStamp = default; } }

    MailIndex? Current()
    {
        lock (_gate)
        {
            var stamp = File.Exists(_indexPath) ? File.GetLastWriteTimeUtc(_indexPath) : default;
            if (stamp == default) return _index = null;
            if (_index is null || stamp != _loadedStamp) { _index = MailIndex.Load(_indexPath); _loadedStamp = stamp; }
            return _index;
        }
    }

    public Task<IReadOnlyList<LaunchResult>> QueryAsync(string query, CancellationToken ct)
    {
        if (!_enabled) return Task.FromResult(None);
        var trimmed = query.Trim();
        int space = trimmed.IndexOfAny([' ', '	']);
        if (!IsMailQuery(query)) return Task.FromResult(None);
        var text = space < 0 ? "" : trimmed[(space + 1)..].Trim();
        if (text.Length == 0)
            return Task.FromResult<IReadOnlyList<LaunchResult>>([new LaunchResult(ResultKind.Mail, Loc.T("Outlook maillerinde ara"), Loc.T("Konu, gönderen ya da metin yaz"), "", Score)]);

        var index = Current();
        if (index is null)
        {
            var why = HasSyncTool
                ? Loc.T("Mail indeksi henüz hazır değil · Outlook (klasik) açıkken birkaç dakika içinde oluşur")
                : Loc.T("Mail araması için frunner-mailsync.exe Frunner.exe'nin yanında olmalı");
            return Task.FromResult<IReadOnlyList<LaunchResult>>([new LaunchResult(ResultKind.Mail, Loc.T("Mail araması hazır değil"), why, "", Score)]);
        }

        var hits = index.Search(text, 8);
        if (hits.Count == 0) return Task.FromResult<IReadOnlyList<LaunchResult>>([new LaunchResult(ResultKind.Mail, Loc.T("Eşleşen mail yok"), Loc.F("{0} mail arandı", Loc.Integer(index.Count)), "", Score)]);

        var results = new List<LaunchResult>(hits.Count);
        for (int i = 0; i < hits.Count; i++)
        {
            var h = hits[i];
            var from = h.From.Length == 0 ? Loc.T("(gönderen yok)") : h.From;
            results.Add(new LaunchResult(ResultKind.Mail, h.Subject.Length == 0 ? Loc.T("(konu yok)") : h.Subject,
                $"{from} · {Loc.DateText(h.Received)}", h.EntryId, Score - i));
        }
        return Task.FromResult<IReadOnlyList<LaunchResult>>(results);
    }

    public async ValueTask DisposeAsync()
    {
        _life.Cancel();
        if (_loop is not null) { try { await _loop; } catch (Exception) { } }
        _run?.Dispose();
        _life.Dispose();
    }
}
