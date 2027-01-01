using Frunner.Launcher;
using Frunner.Launcher.Content;
using Frunner.Launcher.Platform;
using Frunner.Launcher.Providers;
using Frunner.Launcher.Settings;
using Frunner.Launcher.Updates;
using Frunner.Launcher.Usage;
using Frunner.Plugins.Assistant;
using Frunner.Plugins.Exchange;
using Frunner.Plugins.Mail;
using Frunner.Plugins.Smart;
using Microsoft.UI.Xaml;

namespace Frunner.App;

public partial class App : Application
{
    MainWindow? _window;
    SingleInstance? _single;
    TrayIcon? _tray;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => CrashLog.Write(e.Exception);
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // İkinci başlatma: çalışan örneğin penceresini getirir (kısayol alınamadıysa tek yol bu) ve çıkar.
        _single = new SingleInstance(Environment.GetEnvironmentVariable("FRUNNER_DATA_DIR") is { Length: > 0 } ? "Frunner.App.Demo" : "Frunner.App", () => _window?.DispatcherQueue.TryEnqueue(() => _window.ShowFromOutside()));
        if (!_single.IsFirst) { _single.WakeFirst(); Exit(); return; }

        PerfLog.Init(Path.Combine(Frunner.Core.FrunnerPaths.LocalAppData, "Frunner", "perf"),
            PerfLog.EnabledFromEnvironment);
        var store = new SettingsStore(SettingsStore.DefaultPath);
        var settings = store.Load();
        Frunner.Core.Loc.Set(settings.Language); // arayüz dili (auto: Windows dili) pencereler ve sağlayıcılar kurulmadan önce
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Frunner.exe");
        var autostart = new Autostart();
        try { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FRUNNER_DATA_DIR"))) autostart.Set(settings.StartWithWindows, exe); } // exe taşındıysa kayıt güncel yolu gösterir
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { CrashLog.Write(ex); }

        UsageStore usage;
        try { usage = new UsageStore(UsageStore.DefaultPath); }
        catch (Exception ex) // SQLite yerel kitaplığı yüklenemedi vb.: geçmiş yüzünden Frunner açılmamazlık etmesin
        {
            CrashLog.Write(ex);
            usage = new UsageStore(null);
        }
        var apps = new AppCatalogProvider(PackagedApps.Enumerate);
        var files = new FileSearchProvider(useService: ServiceInstall.ShouldUseService(settings.FoldersOnly, ServiceInstall.IsInstalled()), extraFolders: settings.ExtraFolders, excludedNames: settings.ExcludedFolderNames); // mod ayarlardan seçilir (Ayarlar → Dosya arama)
        var rates = new ExchangeRateProvider(new EvdsClient(EvdsClient.DefaultGet), () => EvdsKey.Value,
            Path.Combine(Frunner.Core.FrunnerPaths.LocalAppData, "Frunner", "tcmb-kur.json"));
        var mail = new MailProvider(enabled: settings.OutlookSearch); // Outlook mail araması: yan uygulama varsa (frunner-mailsync.exe) başlatılır
        var content = new ContentSearchProvider([.. FileSearchProvider.DefaultFallbackRoots(), .. settings.ExtraFolders], settings.ExcludedFolderNames, settings.ContentSearch, includeCode: settings.ContentSearchCode);
        var coordinator = new SearchCoordinator([new CalculatorProvider(), rates, new AssistantProvider(), mail, new SmartProvider(new IntentRouter(), rates, mail, apps, new CalculatorProvider(), () => settings.SmartSearch), apps, new SystemToolsProvider(), files, content], usage);
        bool startHidden = Environment.GetCommandLineArgs().Contains(Autostart.Flag, StringComparer.OrdinalIgnoreCase);

        var icons = new IconService(new ShellIconLoader());
        var updates = new UpdateCoordinator(new VelopackEngine(), () => settings.AutoUpdate);
        var window = _window = new MainWindow(new AppServices(coordinator, files, store, settings, usage, autostart, exe, icons, mail, content, updates), startHidden);
        _tray = new TrayIcon(window.OnTrayCommand, () => autostart.IsEnabledFor(exe), $"Frunner ({settings.Hotkey})",
            () => updates.Status is { State: UpdateState.Ready, Version: { } v } ? v : null);
        string? announced = null;
        void AnnounceUpdate()
        {
            if (updates.Status is not { State: UpdateState.Ready, Version: { } v } || v == announced) return;
            announced = v;
            _tray?.ShowBalloon("Frunner", Frunner.Core.Loc.F("Frunner {0} hazır. Kurmak için simgeye sağ tıkla.", v));
        }
        updates.Changed += () => window.DispatcherQueue.TryEnqueue(AnnounceUpdate);
        window.UpdateRequested += () => { if (updates.ApplyAfterExit()) window.Quit(); };
        window.HotkeyChanged += text => _tray?.SetTooltip($"Frunner ({text})");
        window.QuitRequested += async () =>
        {
            _tray?.Dispose();
            try { await files.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1)); }
            catch (TimeoutException) { } // yedek tarama sürüyor olabilir: çıkışı bekletme
            try { await mail.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1)); } catch (TimeoutException) { }
            try { await content.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)); } catch (TimeoutException) { } // commit atomik: yarım yazma kalmaz
            icons.Dispose();
            usage.Dispose();
            updates.Dispose();
            Exit(); // güncelleme istendiyse kurucu bu sürecin kapanmasını bekliyor
        };
        if (!startHidden) window.Activate();
        mail.Start();
        content.Start();
        _ = apps.WarmUpAsync();
        _ = rates.WarmUpAsync();
        updates.Start();
        AnnounceUpdate(); // önceki açılışta indirilmiş sürüm
        await files.StartAsync();
    }
}

/// <summary>Yakalanmamış hata: %LOCALAPPDATA%\Frunner\crash.log (süreç sessizce ölmesin, iz kalsın).</summary>
static class CrashLog
{
    public static void Write(Exception ex)
    {
        try
        {
            var path = Path.Combine(Frunner.Core.FrunnerPaths.LocalAppData, "Frunner", "crash.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex}\r\n\r\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
