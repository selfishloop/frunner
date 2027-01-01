using Frunner.Core;
using Frunner.Launcher.Platform;
using Frunner.Launcher.Providers;
using Frunner.Launcher.Updates;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;

namespace Frunner.App;

/// <summary>
/// Ayarlar penceresi: her açılışta oluşturulur, kapanınca bırakılır (arama penceresinin belleğine eklenmez).
/// Değişiklikler Kaydet'e basılana kadar yalnızca pencerede durur; ışık ve cam kaydırıcıları ise arkadaki Frunner'da canlı önizlenir.
/// İptal, Esc ya da kapatma önizlemeleri eski değerlere döndürür.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    readonly AppServices _services;
    readonly MainWindow _main;
    bool _capturing, _loading = true;
    string _pendingHotkey;

    public SettingsWindow(AppServices services, MainWindow main)
    {
        InitializeComponent();
        _services = services;
        _main = main;
        Title = Loc.T("Frunner Ayarları");
        SystemBackdrop = new MicaBackdrop();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false; // tam ekran bu pencerede anlamsız
            presenter.IsAlwaysOnTop = true;  // Frunner penceresi hep üstte; normal bir pencere onun altında kalırdı
        }
        var scale = Win32.GetScale(WinRT.Interop.WindowNative.GetWindowHandle(this));
        AppWindow.Resize(new SizeInt32((int)(520 * scale), (int)(640 * scale)));

        _pendingHotkey = services.Settings.Hotkey;
        HotkeyButton.Content = _pendingHotkey;
        GlowSlider.Value = services.Settings.GlowIntensity;
        GlassSlider.Value = services.Settings.GlassOpacity;
        AutostartSwitch.IsOn = main.AutostartEnabled;
        SmartSwitch.IsOn = services.Settings.SmartSearch;
        OutlookSwitch.IsOn = services.Settings.OutlookSearch;
        ContentSwitch.IsOn = services.Settings.ContentSearch;
        ContentCodeSwitch.IsOn = services.Settings.ContentSearchCode;
        RefreshContentStatus();
        UpdateSliderLabels();
        SetTheme(ThemeNames.Normalize(services.Settings.Theme), preview: false);
        SetLanguage(NormalizeLanguage(services.Settings.Language), preview: false);
        SelectTab(0);
        _serviceInstalled = ServiceInstall.IsInstalled();
        _initialFolders = !services.Files.UseService;
        if (!_serviceInstalled) DisableServiceChoice();
        SetMode(_initialFolders);
        AutoUpdateSwitch.IsOn = services.Settings.AutoUpdate;
        Action onUpdate = () => DispatcherQueue.TryEnqueue(RefreshUpdate);
        services.Updates.Changed += onUpdate;
        RefreshUpdate();
        FillAbout(); // servis kurulu bilgisi hazır olduktan sonra
        foreach (var folder in services.Settings.ExtraFolders) ExtraList.Items.Add(folder);
        foreach (var name in services.Settings.ExcludedFolderNames) ExcludeList.Items.Add(name);
        RefreshServiceText();
        Action onStatus = () => DispatcherQueue.TryEnqueue(RefreshServiceText);
        services.Files.StatusChanged += onStatus;
        Action onLanguage = () => DispatcherQueue.TryEnqueue(ApplyLanguage); // dil canlı değişir (bu pencere de dahil)
        Loc.Changed += onLanguage;
        LocUi.Apply(Root);
        _loading = false;

        Closed += (_, _) =>
        {
            services.Files.StatusChanged -= onStatus;
            services.Updates.Changed -= onUpdate;
            Loc.Changed -= onLanguage;
            Loc.Set(services.Settings.Language); // kaydedilmediyse önizlenen dil eski haline döner
            // Kaydedilmediyse önizlemeler geri alınır; kaydedildiyse zaten aynı değerler.
            _main.SetGlowIntensity(services.Settings.GlowIntensity);
            _main.SetGlassOpacity(services.Settings.GlassOpacity);
            _main.SetTheme(services.Settings.Theme);
        };
    }

    /// <summary>Frunner penceresinin sağına (sığmazsa soluna) koyar; ekran dışına taşmaz.</summary>
    public void PlaceBeside(PointInt32 launcherPos, SizeInt32 launcherSize)
    {
        var area = DisplayArea.GetFromPoint(launcherPos, DisplayAreaFallback.Nearest).WorkArea;
        var size = AppWindow.Size;
        int gap = 16;
        int x = launcherPos.X + launcherSize.Width + gap;
        if (x + size.Width > area.X + area.Width) x = launcherPos.X - size.Width - gap;
        x = Math.Clamp(x, area.X, Math.Max(area.X, area.X + area.Width - size.Width));
        int y = Math.Clamp(launcherPos.Y, area.Y, Math.Max(area.Y, area.Y + area.Height - size.Height));
        AppWindow.Move(new PointInt32(x, y));
    }

    // ---- kaydet / iptal

    void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && !_capturing) { e.Handled = true; Close(); }
    }

    void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

    async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        bool done = false;
        try { done = await SaveAsync(); }
        finally { SaveButton.IsEnabled = CancelButton.IsEnabled = true; }
        if (done) Close();
    }

    /// <summary>Değişiklikleri uygular ve ayar dosyasına yazar. false: pencere açık kalır, SaveNote nedenini söyler.</summary>
    async Task<bool> SaveAsync()
    {
        var settings = _services.Settings;
        SaveNote.Text = "";

        if (_pendingHotkey != settings.Hotkey)
        {
            var chosen = HotkeySpec.Parse(_pendingHotkey);
            if (!_main.ApplyHotkey(chosen))
            {
                _main.ApplyHotkey(HotkeySpec.Parse(settings.Hotkey)); // eski kısayol çalışmaya devam etsin
                _pendingHotkey = settings.Hotkey;
                HotkeyButton.Content = _pendingHotkey;
                SaveNote.Text = Loc.F("{0} başka bir uygulamada; eski kısayol korundu. Başka bir tuş seç.", chosen.Text);
                return false;
            }
        }

        var (hotkey, glow, glass, filesOnly) = (_pendingHotkey, GlowSlider.Value, GlassSlider.Value, _foldersMode);
        var extras = ExtraList.Items.Cast<string>().ToList();
        bool modeChanged = filesOnly == _services.Files.UseService; // şu an servis kullanılıyorken klasör seçildi ya da tersi
        bool? choice = filesOnly != _initialFolders ? filesOnly : settings.FoldersOnly; // dokunulmadıysa "otomatik" kalır
        (settings.Hotkey, settings.GlowIntensity, settings.GlassOpacity) = (hotkey, glow, glass);
        var theme = _theme;
        settings.Theme = theme;
        var language = _language;
        settings.Language = language;
        settings.FoldersOnly = choice;
        settings.ExtraFolders = extras;
        var excluded = ExcludeList.Items.Cast<string>().ToList();
        settings.ExcludedFolderNames = excluded;
        settings.SmartSearch = SmartSwitch.IsOn;
        settings.OutlookSearch = OutlookSwitch.IsOn;
        settings.ContentSearch = ContentSwitch.IsOn;
        settings.ContentSearchCode = ContentCodeSwitch.IsOn;
        var autoUpdate = AutoUpdateSwitch.IsOn;
        settings.AutoUpdate = autoUpdate;
        bool written = true;
        try
        {
            _services.Store.Update(s =>
            {
                (s.Hotkey, s.GlowIntensity, s.GlassOpacity) = (hotkey, glow, glass);
                s.Theme = theme;
                s.Language = language;
                s.FoldersOnly = choice;
                s.ExtraFolders = [.. extras];
                s.ExcludedFolderNames = [.. excluded];
                s.SmartSearch = SmartSwitch.IsOn;
                s.OutlookSearch = OutlookSwitch.IsOn;
                s.ContentSearch = ContentSwitch.IsOn;
                s.ContentSearchCode = ContentCodeSwitch.IsOn;
                s.AutoUpdate = autoUpdate;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { written = false; } // dosya kilitli: bu oturumda uygulanmış kalır

        _main.SetAutostart(AutostartSwitch.IsOn);
        await _services.Mail.SetEnabledAsync(OutlookSwitch.IsOn);
        await _services.Files.SetExcludedNamesAsync(excluded);
        await _services.Files.SetExtraFoldersAsync(extras);
        if (modeChanged) await _services.Files.SetUseServiceAsync(!filesOnly);
        await _services.Content.ConfigureAsync(ContentSwitch.IsOn, [.. Frunner.Launcher.Providers.FileSearchProvider.DefaultFallbackRoots(), .. extras], excluded, ContentCodeSwitch.IsOn);

        if (!written) { SaveNote.Text = Loc.T("Ayar dosyasına yazılamadı (kilitli); değişiklikler bu oturum için uygulandı."); return false; }
        return true;
    }

    // ---- kısayol yakalama (yeni tuş burada yalnızca seçilir; Kaydet'te devreye girer)

    void HotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _capturing = true;
        HotkeyButton.Content = Loc.T("Tuşlara bas…");
        HotkeyNote.Text = Loc.T("Tuş tepki vermezse başka bir uygulama kullanıyordur; Esc ile vazgeç.");
    }

    void HotkeyButton_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_capturing) return;
        e.Handled = true;
        if (e.Key == VirtualKey.Escape) { EndCapture(_pendingHotkey, ""); return; }
        if (e.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl or VirtualKey.Shift or VirtualKey.LeftShift
            or VirtualKey.RightShift or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu or VirtualKey.LeftWindows
            or VirtualKey.RightWindows) return; // değiştirici tek başına: asıl tuşu bekle

        var spec = HotkeySpec.FromKeys(Down(VirtualKey.Control), Down(VirtualKey.Menu), Down(VirtualKey.Shift),
            Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows), (uint)e.Key);
        if (spec is not { } chosen) { EndCapture(_pendingHotkey, Loc.T("Bu tuş kullanılamaz (Ctrl, Alt ya da Win ile birlikte olmalı).")); return; }

        _pendingHotkey = chosen.Text;
        EndCapture(chosen.Text, chosen.Text == _services.Settings.Hotkey ? "" : Loc.T("Kaydet'e basınca geçerli olur."));
    }

    void EndCapture(string text, string note)
    {
        _capturing = false;
        HotkeyButton.Content = text;
        HotkeyNote.Text = note;
    }

    static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    // ---- canlı önizleme (kalıcı değil)

    void GlowSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        UpdateSliderLabels();
        if (!_loading) _main.SetGlowIntensity(e.NewValue);
    }

    /// <summary>Kaydırıcı değerleri ham sayı (0,75) değil yüzde: ışık en parlak ayarın yüzdesi, cam matlığı doğrudan yüzde.</summary>
    void UpdateSliderLabels()
    {
        GlowValue.Text = Loc.F("%{0}", Math.Round(GlowSlider.Value / GlowSlider.Maximum * 100));
        GlassValue.Text = Loc.F("%{0}", Math.Round(GlassSlider.Value * 100));
    }

    // ---- Outlook

    void RefreshOutlookStatus()
    {
        var status = _services.Mail.Status();
        OutlookStatus.Text = !status.HasSyncTool
            ? Loc.T("Mail eşitleme aracı (frunner-mailsync.exe) bulunamadı.")
            : !status.OutlookInstalled
            ? Loc.T("Klasik Outlook bulunamadı (yeni Outlook desteklenmez).")
            : status.Count > 0
            ? Loc.F("İndekste {0} mail · ", Loc.Integer(status.Count)) + (status.LastCheck is { } check
                ? Loc.F("son kontrol {0}", check.ToString("HH:mm")) + (status.LastExitCode == 3 ? Loc.T(" (Outlook açık değildi)") : "")
                : Loc.T("kontrol henüz yapılmadı")) + Loc.F(" · son değişiklik {0}", status.LastSync is { } sync ? Loc.DateTimeText(sync) : "—")
            : Loc.T("Henüz indeks yok; Outlook açıkken birkaç dakikada oluşur.");
    }

    void RefreshContentStatus()
    {
        var s = _services.Content.Status();
        ContentStatusText.Text = !s.Available ? Loc.T("İçerik araması için gereken dosyalar (frunner-extract.exe, siftwake_capi.dll) bulunamadı.")
            : !_services.Content.Enabled ? ""
            : s.Error is not null ? Loc.F("İndeksleme hatası: {0}", s.Error)
            : s.Working ? Loc.F("İndeksleniyor: {0} / {1} dosya", Loc.Integer(s.Indexed), Loc.Integer(s.Files))
            : Loc.F("İndekste {0} / {1} dosya", Loc.Integer(s.Indexed), Loc.Integer(s.Files));
    }

    async void ContentDeleteButton_Click(object sender, RoutedEventArgs e)
    {
        ContentDeleteButton.IsEnabled = false;
        ContentNote.Text = await _services.Content.DeleteIndexAsync() ? Loc.T("İndeks silindi.") : Loc.T("İndeks dosyası silinemedi (kullanımda olabilir).");
        ContentDeleteButton.IsEnabled = true;
        RefreshContentStatus();
    }

    void MailDeleteButton_Click(object sender, RoutedEventArgs e)
    {
        MailNote.Text = _services.Mail.DeleteIndex() ? Loc.T("İndeks silindi.") : Loc.T("İndeks dosyası silinemedi (kullanımda olabilir).");
        RefreshOutlookStatus();
    }

    string _language = "auto";

    static string NormalizeLanguage(string? value) => Loc.Languages.Any(l => l.Code == value?.ToLowerInvariant()) ? value!.ToLowerInvariant() : "auto";

    bool _selectingLanguage;

    /// <summary>Dil seçimi; hemen uygulanır (hem bu pencere hem arkadaki Frunner), Kaydet'e basılmazsa pencere kapanınca eski dile dönülür.</summary>
    void SetLanguage(string language, bool preview)
    {
        _language = language;
        if (LanguageBox.Items.Count == 0)
        {
            LanguageBox.Items.Add(new ComboBoxItem { Content = Loc.T("Otomatik"), Tag = "auto" });
            foreach (var (code, name, _) in Loc.Languages) LanguageBox.Items.Add(new ComboBoxItem { Content = name, Tag = code });
        }
        SelectLanguage();
        if (preview) Loc.Set(language);
    }

    void SelectLanguage()
    {
        _selectingLanguage = true;
        LanguageBox.SelectedItem = LanguageBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == _language);
        _selectingLanguage = false;
    }

    /// <summary>"Otomatik" çevrilir; kapalı kutu eski metni göstermesin diye seçim yeniden yapılır.</summary>
    void RefreshLanguageBox()
    {
        ((ComboBoxItem)LanguageBox.Items[0]).Content = Loc.T("Otomatik");
        _selectingLanguage = true;
        LanguageBox.SelectedItem = null;
        SelectLanguage();
    }

    void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_selectingLanguage && LanguageBox.SelectedItem is ComboBoxItem { Tag: string language }) SetLanguage(language, preview: true);
    }

    /// <summary>Dil değişti: sabit metinler ve kodla üretilen yazılar bu pencerede yeni dilde (alanlardaki seçimler korunur).</summary>
    void ApplyLanguage()
    {
        RefreshLanguageBox();
        RefreshUpdate();
        Title = Loc.T("Frunner Ayarları");
        LocUi.Apply(Root);
        UpdateSliderLabels();
        RefreshOutlookStatus();
        RefreshContentStatus();
        RefreshServiceText();
        FillAbout();
        if (!_serviceInstalled) DisableServiceChoice();
        if (_capturing) HotkeyButton.Content = Loc.T("Tuşlara bas…");
    }

    string _theme = ThemeNames.Glass;

    /// <summary>Tema seçimi; arkadaki Frunner'da canlı önizlenir, Kaydet'e kadar kalıcı değildir. Ayarlar penceresi de temaya uyar.</summary>
    void SetTheme(string theme, bool preview)
    {
        _theme = theme;
        ThemeGlassCheck.Visibility = theme == ThemeNames.Glass ? Visibility.Visible : Visibility.Collapsed;
        ThemeDarkCheck.Visibility = theme == ThemeNames.Dark ? Visibility.Visible : Visibility.Collapsed;
        ThemeLightCheck.Visibility = theme == ThemeNames.Light ? Visibility.Visible : Visibility.Collapsed;
        var selected = new SolidColorBrush(Windows.UI.Color.FromArgb(0x30, 0x4C, 0xC2, 0xFF));
        var none = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        ThemeGlass.Background = theme == ThemeNames.Glass ? selected : none;
        ThemeDark.Background = theme == ThemeNames.Dark ? selected : none;
        ThemeLight.Background = theme == ThemeNames.Light ? selected : none;
        GlassPanel.Visibility = theme == ThemeNames.Glass ? Visibility.Visible : Visibility.Collapsed; // matlık yalnızca camda anlamlı
        // Ayarlar penceresi kendi temasını yalnızca açılırken alır (önizleme yalnızca arkadaki Frunner penceresini değiştirir).
        if (!preview) Root.RequestedTheme = theme == ThemeNames.Light ? ElementTheme.Light : ElementTheme.Dark;
        if (preview) _main.SetTheme(theme);
    }

    void Theme_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string theme }) SetTheme(ThemeNames.Normalize(theme), preview: true);
    }

    void GlassSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        UpdateSliderLabels();
        if (!_loading) _main.SetGlassOpacity(e.NewValue);
    }

    void RefreshServiceText()
    {
        var files = _services.Files;
        ServiceText.Text = files.Source == FileSource.Folders
            ? Loc.T("Şu an yalnızca seçili klasörler aranıyor (Masaüstü, Belgeler, İndirilenler, Resimler, Müzik, Videolar, OneDrive ve eklediğin klasörler). Yeni, silinen ve adı değişen dosyalar anında yansır. ") + files.StatusText
            : files.Source == FileSource.Service
            ? Loc.T("Şu an hızlı arama servisi çalışıyor: ") + files.StatusText
            : files.UseService
            ? Loc.T("Hızlı arama servisi kurulu ama çalışmıyor; şimdilik yalnızca kullanıcı klasörlerin aranıyor. Servisi başlat (services.msc → Frunner Index) ya da yukarıdan \"Seçili klasörler\" modunu seç. ") + files.StatusText
            : files.StatusText;
    }

    // ---- güncelleme

    void RefreshUpdate()
    {
        var status = _services.Updates.Status;
        UpdateText.Text = status.State switch
        {
            UpdateState.Unsupported => Loc.T("Bu kopya kurulum paketiyle kurulmadı; yeni sürümü GitHub'dan indirmen gerekir."),
            UpdateState.Checking => Loc.T("Denetleniyor…"),
            UpdateState.Downloading => Loc.F("{0} indiriliyor…", status.Version),
            UpdateState.Ready => Loc.F("{0} indirildi, kurulmayı bekliyor.", status.Version),
            UpdateState.UpToDate => Loc.T("En yeni sürümü kullanıyorsun."),
            UpdateState.Failed => Loc.T("Denetlenemedi. İnternet bağlantısını kontrol edip yeniden dene."),
            _ => Loc.T("Yeni sürümler GitHub'dan alınır."),
        };
        UpdateCheckButton.IsEnabled = status.State is UpdateState.Idle or UpdateState.UpToDate or UpdateState.Failed;
        var ready = status.State == UpdateState.Ready; // tek düğme: ya denetle ya kur
        UpdateApplyButton.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        UpdateCheckButton.Visibility = ready || status.State == UpdateState.Unsupported ? Visibility.Collapsed : Visibility.Visible;
    }

    async void UpdateCheckButton_Click(object sender, RoutedEventArgs e) => await _services.Updates.CheckAsync();

    void UpdateApplyButton_Click(object sender, RoutedEventArgs e) => _main.RequestUpdate();

    // ---- hakkında

    string _aboutText = "";

    void FillAbout()
    {
        var info = Frunner.Launcher.AppInfo.From(typeof(SettingsWindow).Assembly);
        var dataFolder = Path.GetDirectoryName(Frunner.Launcher.Settings.SettingsStore.DefaultPath) ?? "";
        string Or(string s, string fallback = "—") => s.Length > 0 ? s : fallback;

        AboutVersion.Text = Loc.F("Sürüm {0} · {1}", info.Version, Or(info.Developer, "Selfishloop"));
        AboutBuild.Text = info.BuildNumber.Length > 0 && info.BuildNumber != "0"
            ? (info.Revision.Length > 0 ? $"{info.BuildNumber} · {info.Revision}" : info.BuildNumber)
            : Or(info.Revision);
        AboutDate.Text = DateTime.TryParseExact(info.BuildDateUtc, "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var built)
            ? Loc.DateTimeText(built.ToLocalTime()) : "—"; // derleme zamanı UTC saklanır, yerel saatle gösterilir
        AboutRuntime.Text = $"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} · {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} · Native AOT";
        AboutOs.Text = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        AboutDataFolder.Text = dataFolder;
        AboutCopyright.Text = Loc.F("© 2026 {0}. Tüm hakları saklıdır.", Or(info.Developer, "Frunner"));

        // Hata bildirirken yapıştırılacak özet: kişisel yol ve içerik yok.
        _aboutText = string.Join("\n",
            $"Frunner {info.Summary}",
            Loc.F("Derleme tarihi: {0}", AboutDate.Text),
            Loc.F("Çalışma zamanı: {0}", AboutRuntime.Text),
            Loc.F("İşletim sistemi: {0}", AboutOs.Text));
    }

    void AboutDetails_Click(object sender, RoutedEventArgs e) =>
        AboutDetails.Visibility = AboutDetails.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    void AboutCopyButton_Click(object sender, RoutedEventArgs e)
    {
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(_aboutText);
        try
        {
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            AboutNote.Text = Loc.T("Kopyalandı.");
        }
        catch (System.Runtime.InteropServices.COMException) { AboutNote.Text = Loc.T("Pano şu an başka bir uygulamada açık, yeniden dene."); }
    }

    /// <summary>Servis bu bilgisayarda kurulu değil: "Hızlı servis" soluk görünür, seçilemez ve nedenini söyler.</summary>
    void DisableServiceChoice()
    {
        ModeService.Opacity = 0.45;
        ModeServiceCheck.Visibility = Visibility.Collapsed;
        ModeServiceDesc.Text = Loc.T("Bu bilgisayarda kurulu değil, bu yüzden seçilemiyor. Kurmak için yönetici PowerShell'de tools\\install-service-rust.ps1 çalıştır; kurulunca burada seçilebilir.");
    }

    // ---- sekmeler (Genel / Görünüm / Dosya araması)

    void Tab_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, out var index)) SelectTab(index);
    }

    void SelectTab(int index)
    {
        PageGeneral.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageLook.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageFiles.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageOutlook.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        PageAbout.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        if (index == 3) RefreshOutlookStatus();
        var accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var none = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        (Border Tab, TextBlock Text)[] tabs = [(TabGeneral, TabGeneralText), (TabLook, TabLookText), (TabFiles, TabFilesText), (TabOutlook, TabOutlookText), (TabAbout, TabAboutText)];
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Tab.BorderBrush = i == index ? accent : none;
            tabs[i].Text.FontWeight = i == index ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            tabs[i].Text.Opacity = i == index ? 1 : 0.7;
        }
    }

    // ---- dosya arama modu (iki satırlı seçici; Kaydet'e kadar yalnızca pencerede)

    bool _foldersMode, _initialFolders, _serviceInstalled;

    void SetMode(bool filesOnly)
    {
        _foldersMode = filesOnly;
        ExtraPanel.Visibility = filesOnly ? Visibility.Visible : Visibility.Collapsed; // ek klasörler yalnızca "Seçili klasörler" modunda anlamlı
        ModeServiceCheck.Visibility = filesOnly ? Visibility.Collapsed : Visibility.Visible;
        ModeFoldersCheck.Visibility = filesOnly ? Visibility.Visible : Visibility.Collapsed;
        var selected = new SolidColorBrush(Windows.UI.Color.FromArgb(0x30, 0x4C, 0xC2, 0xFF));
        var none = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        ModeService.Background = filesOnly ? none : selected;
        ModeFolders.Background = filesOnly ? selected : none;
    }

    void ModeService_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (_serviceInstalled) SetMode(filesOnly: false); // kurulu değilse seçilemez
    }

    void ModeFolders_Tapped(object sender, TappedRoutedEventArgs e) => SetMode(filesOnly: true);

    // ---- ek klasörler (liste Kaydet'e kadar yalnızca pencerede)

    void AddExtraFolder(string path)
    {
        path = path.Trim().Trim('"').TrimEnd('\\');
        ExtraNote.Text = "";
        if (path.Length == 0) return;
        if (!Directory.Exists(path)) { ExtraNote.Text = Loc.T("Bu klasör bulunamadı."); return; }
        if (ExtraList.Items.Cast<string>().Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase))) { ExtraNote.Text = Loc.T("Zaten listede."); return; }
        ExtraList.Items.Add(path);
        ExtraBox.Text = "";

    }

    void ExtraAddButton_Click(object sender, RoutedEventArgs e) => AddExtraFolder(ExtraBox.Text);

    void ExtraBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        AddExtraFolder(ExtraBox.Text);
    }

    void ExtraItemRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) ExtraList.Items.Remove(path);
        ExtraNote.Text = "";
    }
    async void ExtraBrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null) AddExtraFolder(folder.Path);
    }

    // ---- dışlanan klasör adları (liste Kaydet'e kadar yalnızca pencerede)

    void AddExcludedName(string name)
    {
        name = name.Trim().Trim('"');
        ExcludeNote.Text = "";
        if (name.Length == 0) return;
        if (name.Contains('\\') || name.Contains('/')) { ExcludeNote.Text = Loc.T("Yol değil, yalnızca klasör adı yaz (ör. node_modules)."); return; }
        if (ExcludeList.Items.Cast<string>().Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) { ExcludeNote.Text = Loc.T("Zaten listede."); return; }
        ExcludeList.Items.Add(name);
        ExcludeBox.Text = "";
    }

    void ExcludeAddButton_Click(object sender, RoutedEventArgs e) => AddExcludedName(ExcludeBox.Text);

    void ExcludeBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        AddExcludedName(ExcludeBox.Text);
    }

    void ExcludeItemRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string name }) ExcludeList.Items.Remove(name);
        ExcludeNote.Text = "";
    }
    void ExcludeResetButton_Click(object sender, RoutedEventArgs e)
    {
        ExcludeList.Items.Clear();
        foreach (var name in Frunner.Launcher.Native.FolderDefaults.ExcludedNames) ExcludeList.Items.Add(name);
        ExcludeNote.Text = Loc.T("Varsayılan liste geri yüklendi.");
    }

    void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        HistoryNote.Text = _services.Usage.Clear() ? Loc.T("Temizlendi.") : Loc.T("Dosyaya yazılamadı (kilitli); yeniden başlatınca geri gelebilir.");
    }

}
