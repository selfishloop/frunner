using System.Diagnostics;
using Frunner.Core;
using Frunner.Launcher;
using Frunner.Launcher.Diagnostics;
using Frunner.Launcher.Icons;
using Frunner.Launcher.Platform;
using Frunner.Launcher.Providers;
using Frunner.Launcher.Settings;
using Frunner.Launcher.Usage;
using Frunner.Plugins.Assistant;
using Frunner.Plugins.Mail;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using WindowActivatedEventArgs = Microsoft.UI.Xaml.WindowActivatedEventArgs;

namespace Frunner.App;

public sealed record AppServices(SearchCoordinator Coordinator, FileSearchProvider Files, SettingsStore Store, AppSettings Settings,
    UsageStore Usage, Autostart Autostart, string ExePath, IconService Icons, MailProvider Mail, Frunner.Launcher.Content.ContentSearchProvider Content, Frunner.Launcher.Updates.UpdateCoordinator Updates);

public sealed partial class MainWindow : Window
{
    const int WidthDip = 600, MaxHeightDip = 560, CornerDip = 8, VisibleRows = 7, MaxResults = 30;

    readonly AppServices _services;
    readonly GlowWindow _glow = new();
    HotkeyListener _hotkey;
    readonly Action<long> _onHotkey;
    SettingsWindow? _settingsWindow;
    readonly TintedAcrylicBackdrop _backdrop;
    readonly DispatcherQueueTimer _saveTimer;
    readonly DispatcherQueueTimer _idleTimer; // gizlendikten 3 sn sonra: bellek ölçümü
    readonly nint _hwnd;
    IReadOnlyList<LaunchResult> _results = [];
    CancellationTokenSource? _searchCts;
    int _searchSeq, _selected;
    bool _visible;
    int _shownSeq;            // ekrandaki sonuçların ait olduğu arama
    string? _shownQuery;      // ekrandaki sonuçların ait olduğu metin
    (string Text, bool InFolder)? _openWhenReady; // #14: sonuçlar gelmeden basılan Enter (o anki metin, klasörde göster mi)
    PointInt32? _placedAt;    // #13: programın kendi yerleştirdiği konum (kaydedilmez)
    string _displayKey = "";

    public event Action? QuitRequested;
    /// <summary>Kullanıcı indirilmiş sürümü kurmak istedi (tepsi ya da Ayarlar → Hakkında).</summary>
    public event Action? UpdateRequested;

    public MainWindow(AppServices services, bool startHidden)
    {
        InitializeComponent();
        _visible = !startHidden; // --autostart: tepside gizli başla
        _services = services;
        Title = "Frunner";
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        SystemBackdrop = _backdrop = new TintedAcrylicBackdrop(services.Settings.GlassOpacity, Palette.Select(services.Settings.Theme));
        GlowWindow.StylePanel(_hwnd);
        _glow.Intensity = services.Settings.GlowIntensity;
        ApplyBorder();

        BuildHints();
        ResultRow.AddHover(GearButton, b => GearButton.Background = b);
        ResultRow.AddHover(ClearButton, b => ClearButton.Background = b);
        LocUi.Apply(Root); // XAML'deki sabit metinler seçili dilde
        Loc.Changed += () => DispatcherQueue.TryEnqueue(ApplyLanguage);
        // Tekerlekle kaydırma başlayınca altta bekleyen gerçek satırlar kurulur (ScrollViewer olayı işlemiş olsa da: handledEventsToo).
        ResultsScroll.AddHandler(UIElement.PointerWheelChangedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => BuildRemainingRows()), true);
        ApplyTheme();
        _saveTimer = DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(400);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => SavePosition();
        _idleTimer = DispatcherQueue.CreateTimer();
        _idleTimer.Interval = TimeSpan.FromSeconds(3);
        _idleTimer.IsRepeating = false;
        _idleTimer.Tick += (_, _) => OnIdle();
        // Donma bekçisi: arayüz saniyede bir nabız verir, ayrı iş parçacığı kesilmeyi izler (hang.log + minidump; bkz. HangReporter).
        var hang = HangMonitor.Current = new HangMonitor(HangReporter.Report);
        var beat = DispatcherQueue.CreateTimer();
        beat.Interval = TimeSpan.FromSeconds(1);
        beat.IsRepeating = true;
        beat.Tick += (_, _) => hang.Beat();
        beat.Start();
        hang.Start();
        AppWindow.Changed += OnAppWindowChanged;
        Activated += OnActivated;

        _onHotkey = ts => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.High, () => Toggle(ts));
        _hotkey = new HotkeyListener(HotkeySpec.Parse(services.Settings.Hotkey), _onHotkey);
        services.Files.StatusChanged += () => DispatcherQueue.TryEnqueue(UpdateStatus);

        PlaceWindow(recenter: false);
        UpdateStatus();
        OnNextFrame(() =>
        {
            PerfLog.Record("startup_ms", (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds);
            QueryBox.Focus(FocusState.Programmatic);
            RunSearch(); // boş kutu: son açılanlar
        });
    }

    // ---- gösterme / gizleme ----

    void Toggle(long pressedAt)
    {
        HangMonitor.MarkCurrent("kisayol");
        if (_visible) { HideLauncher(); return; }
        ShowLauncher();
        OnNextFrame(() => PerfLog.Record("hotkey_ms", Stopwatch.GetElapsedTime(pressedAt).TotalMilliseconds));
    }

    /// <summary>İkinci bir Frunner.exe başlatıldığında (SingleInstance uyandırması) pencereyi getirir.</summary>
    public void ShowFromOutside()
    {
        if (_visible) { Activate(); Win32.ForceForeground(_hwnd); QueryBox.Focus(FocusState.Programmatic); return; }
        ShowLauncher();
    }

    void ShowLauncher()
    {
        HangMonitor.MarkCurrent("pencere goster");
        if (_languageDirty) { _languageDirty = false; RunSearch(); } // pencere gizliyken dil değiştiyse sonuç metinleri yenilenir
        _idleTimer.Stop();
        _visible = true; // PlaceWindow → ShowGlow bu bayrağa bakar; önce ayarlanmazsa hale çizilmez
        if (Results.Children.Count == 0 && _results.Count > 0) Render(); // boştayken temizlenmişti
        PlaceWindow(recenter: false);
        AppWindow.Show(true);
        Activate();
        Win32.ForceForeground(_hwnd);
        QueryBox.Focus(FocusState.Programmatic);
        QueryBox.SelectAll();
        if (QueryBox.Text.Length == 0) RunSearch(); // son açılanlar güncel olsun
    }

    void HideLauncher()
    {
        HangMonitor.MarkCurrent("pencere gizle");
        _openWhenReady = null; // Enter'dan sonra Esc/odak kaybı: gizli pencereden bir şey açılmasın
        _glow.Hide();
        AppWindow.Hide();
        _visible = false;
        _idleTimer.Stop();
        _idleTimer.Start();
    }

    /// <summary>Gizli ve boşta: bellek ölçümü (FRUNNER_METRICS=1 iken dosyaya).</summary>
    void OnIdle()
    {
        HangMonitor.MarkCurrent("bosta bellek temizligi");
        if (_visible) return;
        Results.Children.Clear(); // satır öğeleri ve ikon bitmap'leri; gösterirken _results'tan yeniden çizilir
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true); // boşalanı OS'e iade
        Frunner.Core.WorkingSetTrimmer.Trim(); // GC'den sonra: boşalan ve kullanılmayan sayfalar fiziksel RAM'den çıkar (Görev Yöneticisi'ndeki sayı düşer)
        var m = MemoryProbe.Read();
        PerfLog.Record("mem_private_mb", m.PrivateMb);
        PerfLog.Record("mem_gc_heap_mb", m.GcHeapMb);
        PerfLog.Record("mem_gc_committed_mb", m.GcCommittedMb);
        PerfLog.Record("mem_native_mb", m.NativeMb);
        PerfLog.Record("mem_workingset_mb", m.WorkingSetMb);
    }

    void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        // Kısayol yoksa pencereyi geri getirecek bir yol da yok: odak kaybında gizleme (uyarı bandı görünür kalsın).
        // Ayarlar penceresi açıkken Frunner açık kalır: değişiklikler canlı görünsün.
        if (args.WindowActivationState == WindowActivationState.Deactivated && _visible && _hotkey.Registered && _settingsWindow is null) HideLauncher();
    }

    // ---- konum, boyut, hale ----

    double ContentHeightDip()
    {
        Root.Measure(new Windows.Foundation.Size(WidthDip, double.PositiveInfinity));
        return Math.Min(MaxHeightDip, Math.Ceiling(Root.DesiredSize.Height));
    }

    /// <summary>İmlecin olduğu ekranda, o ekran için kayıtlı konuma (sığdırarak) ya da ortaya yerleştirir.</summary>
    void PlaceWindow(bool recenter)
    {
        HangMonitor.MarkCurrent("pencere yerlestir");
        var (cx, cy) = Win32.CursorPosition();
        var display = DisplayArea.GetFromPoint(new PointInt32(cx, cy), DisplayAreaFallback.Primary);
        var monitor = Microsoft.UI.Win32Interop.GetMonitorFromDisplayId(display.DisplayId);
        _displayKey = Win32.MonitorKey(monitor);
        var area = display.WorkArea;
        var scale = Win32.GetMonitorScale(monitor); // hedef ekranın ölçeği (karışık DPI'da pencere henüz öbür ekranda olabilir)
        int w = (int)(WidthDip * scale), h = (int)Math.Ceiling(ContentHeightDip() * scale);

        int x = area.X + (area.Width - w) / 2, y = area.Y + (area.Height - h) / 4;
        if (!recenter && _services.Settings.PositionFor(_displayKey) is { } saved)
            (x, y) = WindowPlacement.ClampToArea(saved.X, saved.Y, w, h, area.X, area.Y, area.Width, area.Height);

        _placedAt = new PointInt32(x, y);
        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        ShowGlow();
    }

    /// <summary>İçerik değişince yalnızca yüksekliği ayarlar; sol üst köşe yerinde kalır.</summary>
    void ResizeToContent()
    {
        var scale = Win32.GetScale(_hwnd);
        int h = (int)Math.Ceiling(ContentHeightDip() * scale);
        if (h == AppWindow.Size.Height) return;
        AppWindow.Resize(new SizeInt32(AppWindow.Size.Width, h));
        ShowGlow();
    }

    void ShowGlow()
    {
        if (!_visible) return;
        var started = Stopwatch.GetTimestamp();
        if (_glow.Intensity <= 0) { _glow.Hide(); return; }
        var scale = Win32.GetScale(_hwnd);
        var visible = GlowWindow.VisibleBounds(_hwnd);
        _glow.Render(visible.Width, visible.Height, scale, (int)Math.Round(CornerDip * scale));
        _glow.ShowBehind(_hwnd, visible.X, visible.Y, scale);
        PerfLog.Record("glow_ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPositionChange || !_visible) return;
        ShowGlow(); // sürüklerken hale pencereyi izler
        if (_placedAt is { } placed && AppWindow.Position.X == placed.X && AppWindow.Position.Y == placed.Y) return; // #13
        _placedAt = null;
        _saveTimer.Stop();  // bırakınca (400 ms hareketsiz) konum kaydedilir
        _saveTimer.Start();
    }

    void SavePosition()
    {
        // Pencere başka ekrana sürüklenmiş olabilir: anahtar, pencerenin şu an bulunduğu ekrandan.
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        _displayKey = Win32.MonitorKey(Microsoft.UI.Win32Interop.GetMonitorFromDisplayId(display.DisplayId));
        var pos = AppWindow.Position;
        var key = _displayKey;
        UpdatePositions(p => p[key] = new WindowPosition(pos.X, pos.Y));
    }

    /// <summary>Konumları diske yazar (dosyadaki diğer ayarları ezmeden); disk hatası uygulamayı düşürmez.</summary>
    void UpdatePositions(Action<Dictionary<string, WindowPosition>> change)
    {
        try { _services.Settings.Positions = _services.Store.UpdatePositions(change).Positions; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            change(_services.Settings.Positions); // en azından bu oturumda hatırlansın
            Status.Text = Loc.T("Konum kaydedilemedi: ") + ex.Message;
        }
    }

    void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed) return;
        // Arama kutusu ve satırlar kendi tıklamalarını kullanır; geri kalan her yer sürükleme tutacağı.
        for (var node = e.OriginalSource as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, QueryBox)) return;
            if (ReferenceEquals(node, ClearButton)) return;
            if (node is FrameworkElement { Tag: LaunchResult }) return;
        }
        // Sürüklemeyi kendimiz yürütürüz: WM_NCLBUTTONDOWN ile Windows'a bırakınca WinUI bırakma olayını yutuyor,
        // pencere bir sonraki tıklamaya kadar fareye yapışık kalıyordu.
        _drag = (Win32.CursorPosition(), AppWindow.Position);
        Root.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    ((int X, int Y) Cursor, PointInt32 Window)? _drag;

    void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not { } drag) return;
        if (!e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed) { EndDrag(); return; }
        var (x, y) = Win32.CursorPosition(); // ekran koordinatı: pencere taşındıkça kaymaz
        AppWindow.Move(new PointInt32(drag.Window.X + x - drag.Cursor.X, drag.Window.Y + y - drag.Cursor.Y));
    }

    void Root_PointerReleased(object sender, PointerRoutedEventArgs e) => EndDrag();

    void Root_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndDrag();

    void EndDrag()
    {
        if (_drag is null) return;
        _drag = null;
        Root.ReleasePointerCaptures();
    }

    void Logo_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        var key = _displayKey;
        UpdatePositions(p => p.Remove(key));
        PlaceWindow(recenter: true);
    }

    // ---- arama ----

    void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // TextChanged tuştan sonra gecikmeli gelir; Enter'daki metin hâlâ aynıysa bekleyen açma sürer,
        // Enter'dan sonra yazmaya devam edildiyse iptal.
        if (_openWhenReady is { } pending && pending.Text != QueryBox.Text) _openWhenReady = null;
        ClearButton.Visibility = QueryBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateMode();
        RunSearch();
    }

    /// <summary>WinUI'nin hazır sil düğmesi kenardan uzak duruyordu: etkisiz bırakılır, yerine ClearButton (sağ kenara oturan) kullanılır.</summary>
    void QueryBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (FindByName<Button>(QueryBox, "DeleteButton") is { } b)
        {
            b.Width = 0; b.MinWidth = 0; b.Opacity = 0; b.IsHitTestVisible = false; b.Margin = new Thickness(0); b.Padding = new Thickness(0);
        }
    }

    static T? FindByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t && t.Name == name) return t;
            if (FindByName<T>(child, name) is { } found) return found;
        }
        return null;
    }

    void Clear_Tapped(object sender, TappedRoutedEventArgs e)
    {
        QueryBox.Text = "";
        QueryBox.Focus(FocusState.Programmatic);
        e.Handled = true;
    }

    async void RunSearch()
    {
        HangMonitor.MarkCurrent("arama");
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        var seq = ++_searchSeq;
        var started = Stopwatch.GetTimestamp();
        var query = QueryBox.Text;

        IReadOnlyList<LaunchResult> results;
        try { results = await _services.Coordinator.SearchAsync(query, string.IsNullOrWhiteSpace(query) ? VisibleRows : MaxResults, cts.Token); }
        catch (OperationCanceledException) { return; }
        if (seq != _searchSeq) return; // daha yeni bir tuş geldi
        PerfLog.Record("search_ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        var uiStarted = Stopwatch.GetTimestamp();
        _results = results;
        _selected = 0;
        ResultsScroll.ChangeView(null, 0, null, disableAnimation: true); // yeni sonuçlar hep tepeden başlar
        _shownSeq = seq;
        _shownQuery = query;
        Render();
        PerfLog.Record("rows_ms", Stopwatch.GetElapsedTime(uiStarted).TotalMilliseconds);
        UpdateStatus();
        ResizeToContent();
        PerfLog.Record("ui_ms", Stopwatch.GetElapsedTime(uiStarted).TotalMilliseconds);
        OnNextFrame(() => PerfLog.Record("type_ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds));

        if (_openWhenReady is { } pending && pending.Text == query) // #14: Enter bu metnin sonuçlarından önce basılmıştı
        {
            _openWhenReady = null;
            OpenSelected(pending.InFolder);
        }
    }

    /// <summary>Satırı kurar. İlk görünür satırların ikonu hemen yüklenir; sonrakiler kaydırılınca (EnsureVisibleIcons).</summary>
    FrameworkElement CreateRow(int i, bool loadIcon)
    {
        var row = ResultRow.Create(_results[i], QueryBox.Text, i == _selected, _services.Icons, loadIcon);
        // Seçili olmayan satıra tık seçer, seçili satıra tık açar (Enter ile aynı). Seçim satırı yeniden kurduğu için çift tık güvenilir değildi.
        row.Tapped += (_, _) =>
        {
            if (i == _selected) OpenSelected(showInFolder: false);
            else { Select(i); QueryBox.Focus(FocusState.Programmatic); }
        };
        return row;
    }

    void Render()
    {
        HangMonitor.MarkCurrent("sonuc satirlari");
        Results.Children.Clear();
        // Yazma gecikmesi: yalnızca görünür satırlar (+1) hemen kurulur; kalanı hemen ardından düşük öncelikle (kaydırmadan önce hazır olur).
        for (int i = 0; i < Math.Min(_results.Count, VisibleRows + 1); i++) Results.Children.Add(CreateRow(i, loadIcon: i < VisibleRows));
        _spacer = null;
        if (_results.Count > Results.Children.Count)
        {
            // Altı kaydırmayla görünecek satırlar: her harfte 30 satırı ölçmek yazma gecikmesini ~6 ms artırıyordu (StackPanel sanallaştırmaz).
            // Yerine aynı toplam yükseklikte boş yer tutucu; gerçek satırlar tekerlek/ok tuşu/kaydırma çubuğu kullanılınca kurulur (yükseklik değişmez).
            int remaining = _results.Count - Results.Children.Count;
            _spacer = new Border { Height = remaining * (ResultRow.Height + 4) - 4, IsHitTestVisible = false };
            Results.Children.Add(_spacer);
        }
        // Hepsi sığıyorsa çubuk hiç görünmez (yuvarlama payı yüzünden gereksiz çıkmasın).
        ResultsScroll.VerticalScrollBarVisibility = _results.Count > VisibleRows ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }

    /// <summary>Henüz kurulmamış (görünür alanın altındaki) satırları kurar; ikonları kaydırınca yüklenir.</summary>
    Border? _spacer; // henüz kurulmamış satırların yerini tutan boş öğe

    void BuildRemainingRows()
    {
        if (_spacer is null) return;
        Results.Children.Remove(_spacer);
        _spacer = null;
        for (int i = Results.Children.Count; i < _results.Count; i++) Results.Children.Add(CreateRow(i, loadIcon: false));
    }

    /// <summary>Yalnızca eski ve yeni seçili satır yeniden kurulur (30 satırın hepsini her ok tuşunda yeniden çizmeyiz).</summary>
    void Select(int index)
    {
        HangMonitor.MarkCurrent("secim");
        if (_results.Count == 0) return;
        int old = _selected;
        _selected = Math.Clamp(index, 0, _results.Count - 1);
        BuildRemainingRows(); // ok tuşu/sayfa tuşu: gerçek satırlar gerekiyor
        if (Results.Children.Count != _results.Count) { Render(); BuildRemainingRows(); }
        if (old != _selected && old < Results.Children.Count) Results.Children[old] = CreateRow(old, loadIcon: true);
        Results.Children[_selected] = CreateRow(_selected, loadIcon: true);
        ScrollToSelected();
    }

    /// <summary>
    /// Seçili satırı görünür alana alır. Satırlar sabit yükseklikli olduğundan konum hesaplanır (yeni kurulan satır henüz ölçülmediği için
    /// StartBringIntoView güvenilmez). Dış ışığın kesilmemesi için 6 dip pay bırakılır.
    /// </summary>
    void ScrollToSelected()
    {
        const double step = ResultRow.Height + 4, pad = 6;
        double top = pad + _selected * step, bottom = top + ResultRow.Height;
        double offset = ResultsScroll.VerticalOffset, view = ResultsScroll.ViewportHeight;
        double target = offset;
        if (top - pad < offset) target = top - pad;
        else if (bottom + pad > offset + view) target = bottom + pad - view;
        if (Math.Abs(target - offset) > 0.5) ResultsScroll.ChangeView(null, Math.Max(0, target), null, disableAnimation: true);
    }

    /// <summary>Kaydırınca ekrana giren satırların ikonları yüklenir (görünür satır + bir sayfa pay).</summary>
    void ResultsScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_spacer is not null && ResultsScroll.VerticalOffset > 0) BuildRemainingRows(); // kaydırma çubuğu sürüklendi
        EnsureVisibleIcons();
    }

    void EnsureVisibleIcons()
    {
        const double rowStep = ResultRow.Height + 4;
        int first = Math.Max(0, (int)(ResultsScroll.VerticalOffset / rowStep));
        int last = Math.Min(Results.Children.Count - 1, first + VisibleRows * 2);
        for (int i = first; i <= last; i++) ResultRow.EnsureIcon(Results.Children[i], _services.Icons);
    }

    /// <summary>"mail …" yazılınca arama kutusu Outlook modunu gösterir: logo yerine zarf, sağda etiket.</summary>
    void UpdateMode()
    {
        bool mail = _services.Mail.Enabled && MailProvider.IsMailQuery(QueryBox.Text);
        Logo.Visibility = mail ? Visibility.Collapsed : Visibility.Visible;
        MailIcon.Visibility = MailChip.Visibility = mail ? Visibility.Visible : Visibility.Collapsed;
        if (_folderHint is not null) _folderHint.Visibility = mail ? Visibility.Collapsed : Visibility.Visible;
        UpdateStatus();
    }

    void UpdateStatus()
    {
        var files = _services.Files;
        // İki uyarı birden olabilir: biri diğerini gizlemesin, alt alta gösterilir.
        var warnings = new List<string>();
        if (!_hotkey.Registered)
            warnings.Add(Loc.F("{0} kısayolu başka bir uygulamada. Ayarlar'dan (Ctrl + virgül) değiştir, Ctrl+Q ile kapatıp yeniden aç. Bu arada pencereyi getirmek için Frunner'ı tekrar çalıştır.", _hotkey.Spec.Text));
        if (files.Source == FileSource.Fallback)
            warnings.Add(Loc.T("Hızlı arama servisi kurulu ama çalışmıyor; şimdilik yalnızca kullanıcı klasörlerin aranıyor. Servisi başlat (services.msc → Frunner Index) ya da Ayarlar (Ctrl + virgül) → Dosya arama modu → \"Seçili klasörler\"."));
        if (warnings.Count > 0) ShowBand(string.Join("\n", warnings));
        else Band.Visibility = Visibility.Collapsed;

        if (_services.Mail.Enabled && MailProvider.IsMailQuery(QueryBox.Text))
            Status.Text = Loc.F("Outlook mailleri · {0} sonuç · Enter: Outlook'ta aç", Math.Max(0, _results.Count(r => r.Kind == ResultKind.Mail && r.Target.Length > 0)));
        else
        Status.Text = QueryBox.Text.Length == 0
            ? Loc.F("{0} · = hesap · Ctrl+Enter klasörü aç", files.StatusText)
            : Loc.F("{0} · {1} sonuç", files.StatusText, Math.Max(0, _results.Count(r => r.Kind != ResultKind.WebSearch)));
        ResizeToContent();
    }

    void ShowBand(string text)
    {
        BandText.Text = text;
        Band.Visibility = Visibility.Visible;
    }

    // ---- klavye ----

    /// <summary>Tuşlar bütün pencereden dinlenir: odak bir satıra ya da boşluğa geçse de Esc, ↑↓, Enter çalışır.</summary>
    void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        switch (e.Key)
        {
            case VirtualKey.Escape: HideLauncher(); break;
            // Donma bekçisi denemesi (yalnızca FRUNNER_HANG_TEST=1 iken): arayüzü 9 sn kilitler, hang.log + döküm yazılmalı.
            case VirtualKey.F12 when ctrl && shift && Environment.GetEnvironmentVariable("FRUNNER_HANG_TEST") == "1": HangMonitor.MarkCurrent("deneme-donmasi"); Thread.Sleep(9000); break;
            case VirtualKey.Down: Select(_selected + 1); break;
            case VirtualKey.Up: Select(_selected - 1); break;
            case VirtualKey.PageDown: Select(_selected + VisibleRows); break;
            case VirtualKey.PageUp: Select(_selected - VisibleRows); break;
            case VirtualKey.Enter when shift: OpenSelected(showInFolder: false, admin: true); break; // Shift+Enter: yönetici olarak (UAC sorar)
            case VirtualKey.Enter: OpenSelected(showInFolder: ctrl); break;
            // Metnin bir kısmı seçiliyse normal kopyalama; hiç seçim yoksa ya da tamamı seçiliyse (pencere her açılışta
            // metni seçili getirir) seçili sonucun yolu.
            case VirtualKey.C when ctrl && _results.Count > 0
                                 && (QueryBox.SelectionLength == 0 || QueryBox.SelectionLength == QueryBox.Text.Length): CopySelected(); break;
            case var k when ctrl && Win32.IsCommaKey((int)k): OpenSettings(); break; // Ctrl+, (Türkçe düzende de)
            case VirtualKey.Q when ctrl: Quit(); break;
            default: return;
        }
        e.Handled = true;
    }

    void OpenSelected(bool showInFolder, bool admin = false)
    {
        HangMonitor.MarkCurrent("ac");
        if (admin && (_shownSeq != _searchSeq || _shownQuery != QueryBox.Text)) return; // sonuçlar henüz hazır değil: yanlış satırı yönetici açmamak için bekleme yok
        // #14: ekrandaki sonuçlar kutudaki metne ait değilse (arama sürüyor ya da TextChanged henüz gelmedi) onları bekle.
        if (_shownSeq != _searchSeq || _shownQuery != QueryBox.Text) { _openWhenReady = (QueryBox.Text, showInFolder); return; }
        if (_results.Count == 0) return;
        var result = _results[_selected];
        try
        {
            if (result.Kind == ResultKind.Calculation) { CopySelected(); HideLauncher(); return; }
            if (admin) { if (!Launch.OpenAsAdmin(result)) { Status.Text = Loc.T("Yönetici olarak yalnızca programlar ve kısayollar açılır."); return; } }
            else if (showInFolder) Launch.ShowInFolder(result); else Launch.Open(result);
            _services.Usage.Record(result, QueryBox.Text);
            if (result.Kind == ResultKind.Web && _services.Settings.ChatGptAutoSend && BrowserWindow.IsPromptUrl(result.Target))
                _ = ChatGptAutoSubmit.RunAsync();
            HideLauncher();
        }
        catch (System.ComponentModel.Win32Exception ex) when (admin && ex.NativeErrorCode == 1223) // UAC penceresinde "Hayır"
        {
            Status.Text = Loc.T("Yönetici izni verilmedi.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Status.Text = Loc.F("Açılamadı: {0}", ex.Message);
        }
    }

    void CopySelected()
    {
        if (_results.Count == 0 || Launch.CopyText(_results[_selected]) is not { } text) return;
        var package = new DataPackage();
        package.SetText(text);
        try
        {
            Clipboard.SetContent(package);
            Status.Text = Loc.F("Kopyalandı: {0}", text);
        }
        catch (System.Runtime.InteropServices.COMException) // pano başka bir uygulamada açık (pano yöneticileri)
        {
            Status.Text = Loc.T("Pano meşgul, tekrar dene.");
        }
    }

    /// <summary>Ctrl+, ve tepsi: ayarlar penceresi (açıksa öne gelir).</summary>
    void OpenSettings()
    {
        if (_settingsWindow is null)
        {
            // Frunner penceresi açık kalır (ayarlar canlı görünsün); ayarlar penceresi yanına konur.
            if (!_visible) ShowLauncher();
            _settingsWindow = new SettingsWindow(_services, this);
            _settingsWindow.PlaceBeside(AppWindow.Position, AppWindow.Size);
            _settingsWindow.Closed += (_, _) => { _settingsWindow = null; if (_visible) HideLauncher(); };
        }
        _settingsWindow.Activate();
    }

    void Gear_Tapped(object sender, TappedRoutedEventArgs e)
    {
        OpenSettings();
        e.Handled = true;
    }

    public void SetGlassOpacity(double value) => _backdrop.Opacity = value;

    /// <summary>Temayı canlı değiştirir (ayarlar penceresi önizleme için de çağırır).</summary>
    public void SetTheme(string name)
    {
        Palette.Select(name);
        _backdrop.Palette = Palette.Current;
        ApplyTheme();
        ApplyBorder();
        Hints.Children.Clear();
        BuildHints();
        UpdateMode(); // yeniden kurulan ipuçlarında "Klasörü aç" mail modunda gizli kalsın
        if (_results.Count > 0 && Results.Children.Count > 0) Render();
    }

    bool _languageDirty;

    /// <summary>Dil canlı değişti: sabit metinler, ipuçları, durum çubuğu ve sonuç metinleri yeni dilde (pencereyi yeniden kurmadan).</summary>
    void ApplyLanguage()
    {
        HangMonitor.MarkCurrent("dil");
        LocUi.Apply(Root);
        Hints.Children.Clear();
        BuildHints();
        UpdateMode(); // durum çubuğunu da yeniler
        if (_visible) RunSearch(); else _languageDirty = true;
    }

    /// <summary>XAML'deki varsayılan (cam) renkleri geçerli temaya çevirir; satırlar ve ipuçları kendi çizimlerinde Palette'ten okur.</summary>
    void ApplyTheme()
    {
        HangMonitor.MarkCurrent("tema");
        var p = Palette.Current;
        // Root.RequestedTheme çalışırken değiştirilince XAML çöküyor (0xc000027b); yalnızca yazı kutusu temaya uyar, gerisi açık renklerle çiziliyor.
        QueryBox.RequestedTheme = p.ElementTheme;
        FieldBox.Background = Palette.B(p.FieldBg);
        FieldBox.BorderBrush = Palette.B(p.FieldBorder);
        QueryBox.Foreground = Palette.B(p.Text);
        QueryBox.PlaceholderForeground = Palette.B(p.Placeholder);
        foreach (var key in new[] { "TextControlForegroundFocused", "TextControlForegroundPointerOver" }) ((SolidColorBrush)QueryBox.Resources[key]).Color = p.Text;
        foreach (var key in new[] { "TextControlPlaceholderForegroundFocused", "TextControlPlaceholderForegroundPointerOver" }) ((SolidColorBrush)QueryBox.Resources[key]).Color = p.Placeholder;
        MailIcon.Background = MailChip.Background = Palette.B(p.MailBg);
        MailIcon.BorderBrush = MailChip.BorderBrush = Palette.B(p.MailBorder);
        MailIconGlyph.Foreground = Palette.B(p.MailIcon);
        MailChipText.Foreground = Palette.B(p.MailChipText);
        Band.Background = Palette.B(p.BandBg);
        Band.BorderBrush = Palette.B(p.BandBorder);
        BandIcon.Foreground = Palette.B(p.BandIcon);
        BandText.Foreground = Palette.B(p.BandText);
        Footer.BorderBrush = Palette.B(p.Divider);
        Status.Foreground = Palette.B(p.Sub);
        GearIcon.Foreground = Palette.B(p.Gear);
        ClearGlyph.Foreground = Palette.B(p.Gear);
    }

    public event Action<string>? HotkeyChanged; // tepsi ipucu güncellensin

    public bool ApplyHotkey(HotkeySpec spec)
    {
        _hotkey.Dispose();
        _hotkey = new HotkeyListener(spec, _onHotkey);
        UpdateStatus();
        if (_hotkey.Registered) HotkeyChanged?.Invoke(spec.Text);
        return _hotkey.Registered;
    }

    void ApplyBorder()
    {
        var c = Palette.Current.BackdropTint;
        GlowWindow.SetBorder(_hwnd, _glow.Intensity > 0, (uint)(c.B << 16 | c.G << 8 | c.R));
    }

    public void SetGlowIntensity(double value)
    {
        _glow.Intensity = value;
        ApplyBorder(); // 0: hale kapanır, DWM kenarı zemin rengine döner
        ShowGlow(); // ayarlar açıkken kaydırıcı canlı görünsün
    }

    public bool AutostartEnabled => _services.Autostart.IsEnabledFor(_services.ExePath);

    public void SetAutostart(bool enabled)
    {
        if (enabled == AutostartEnabled) return;
        ToggleAutostart();
    }

    public void OpenSettingsFile()
    {
        try
        {
            // Dosya yoksa varsayılanlarla oluştur; varsa bellekteki (eski olabilecek) ayarlarla ezme.
            if (!File.Exists(SettingsStore.DefaultPath)) _services.Store.Save(_services.Settings);
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{SettingsStore.DefaultPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Status.Text = Loc.T("Ayarlar açılamadı: ") + ex.Message;
            return;
        }
        if (_hotkey.Registered) HideLauncher();
    }

    public void Quit()
    {
        _hotkey.Dispose();
        _glow.Dispose();
        if (QuitRequested is { } quit) quit(); // App: tepsi, dosya sağlayıcı, veritabanı kapanır (#15)
        else Application.Current.Exit();
    }

    public void OnTrayCommand(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.Show: ShowFromOutside(); break;
            case TrayCommand.OpenSettings: OpenSettings(); break;
            case TrayCommand.ToggleAutostart: ToggleAutostart(); break;
            case TrayCommand.Quit: Quit(); break;
            case TrayCommand.Update: RequestUpdate(); break;
        }
    }

    public void RequestUpdate() => UpdateRequested?.Invoke();

    void ToggleAutostart()
    {
        var enable = !_services.Autostart.IsEnabledFor(_services.ExePath);
        try
        {
            _services.Autostart.Set(enable, _services.ExePath);
            _services.Settings.StartWithWindows = _services.Store.Update(s => s.StartWithWindows = enable).StartWithWindows;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Status.Text = Loc.T("Başlangıç ayarı değiştirilemedi: ") + ex.Message;
        }
    }

    Border? _folderHint; // "Ctrl+Enter Klasörü aç" ipucu: mail modunda anlamsız, gizlenir

    void BuildHints()
    {
        foreach (var (keys, label, folder) in new[] { (new[] { "Enter" }, "Aç", false), (new[] { "Ctrl", "Enter" }, "Klasörü aç", true) })
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var k in keys) panel.Children.Add(ResultRow.Keycap(k));
            panel.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12, Foreground = Palette.B(Palette.Current.Hint), VerticalAlignment = VerticalAlignment.Center });
            // Tıklanabilir: tuşa basmakla aynı iş.
            var button = new Border { Child = panel, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(-6, -3, -6, -3), CornerRadius = new CornerRadius(7), Background = ResultRow.Brush(0, 0, 0, 0) };
            ResultRow.AddHover(button, b => button.Background = b);
            button.Tapped += (_, e) => { OpenSelected(showInFolder: folder); e.Handled = true; };
            if (folder) _folderHint = button;
            Hints.Children.Add(button);
        }
    }

    static void OnNextFrame(Action action)
    {
        EventHandler<object>? handler = null;
        handler = (_, _) => { CompositionTarget.Rendering -= handler; action(); };
        CompositionTarget.Rendering += handler;
    }
}
