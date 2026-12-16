using System.Diagnostics;
using Frunner.Spike.Shared;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using WindowActivatedEventArgs = Microsoft.UI.Xaml.WindowActivatedEventArgs;

namespace Frunner.Spike.WinUI;

public sealed partial class MainWindow : Window
{
    const int WidthDip = 680, HeightDip = 460;

    readonly AppOptions _options;
    readonly HotkeyListener _hotkey;
    readonly DispatcherQueueTimer _memoryTimer;
    readonly nint _hwnd;
    IReadOnlyList<LaunchItem> _items = [];
    bool _visible = true;

    public MainWindow(AppOptions options)
    {
        InitializeComponent();
        _options = options;
        Title = "Frunner (WinUI spike)";
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        SystemBackdrop = new DesktopAcrylicBackdrop();
        PlaceWindow();

        Activated += OnActivated;

        // Soğuk açılış: süreç başlangıcından ilk çizilen kareye kadar.
        OnNextFrame(() =>
        {
            Metrics.Record("startup_ms", Metrics.MsSinceProcessStart());
            QueryBox.Focus(FocusState.Programmatic);
            UpdateStatus();
        });

        _hotkey = new HotkeyListener(options.Hotkey,
            ts => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.High, () => Toggle(ts)));

        _memoryTimer = DispatcherQueue.CreateTimer();
        _memoryTimer.Interval = TimeSpan.FromSeconds(10);
        _memoryTimer.Tick += (_, _) => { Metrics.SampleMemory(); UpdateStatus(); };
        _memoryTimer.Start();

        _ = LoadCatalogAsync();
    }

    async Task LoadCatalogAsync()
    {
        _items = await Task.Run(() => Catalog.Load(_options.Stress));
        try { RunQuery(); }
        catch (Exception ex) { App.LogCrash(ex); Status.Text = ex.Message; }
        Metrics.SampleMemory();
        UpdateStatus();
    }

    void PlaceWindow()
    {
        var scale = Win32.GetScale(_hwnd);
        int w = (int)(WidthDip * scale), h = (int)(HeightDip * scale);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 3, w, h));
    }

    void Toggle(long pressedAt)
    {
        if (_visible)
        {
            HideLauncher();
            return;
        }

        AppWindow.Show(true);
        Activate();
        Win32.ForceForeground(_hwnd);
        _visible = true;
        QueryBox.Focus(FocusState.Programmatic);
        QueryBox.SelectAll();
        OnNextFrame(() =>
        {
            Metrics.Record("hotkey_ms", Stopwatch.GetElapsedTime(pressedAt).TotalMilliseconds);
            UpdateStatus();
        });
    }

    void HideLauncher()
    {
        AppWindow.Hide();
        _visible = false;
    }

    void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated && !_options.Pin && _visible)
            HideLauncher();
    }

    void QueryBox_TextChanged(object sender, TextChangedEventArgs e) => RunQuery();

    void RunQuery()
    {
        var started = Stopwatch.GetTimestamp();
        var results = Matcher.Filter(_items, QueryBox.Text);
        Metrics.Record("filter_ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        Results.ItemsSource = results;
        if (results.Count > 0) Results.SelectedIndex = 0;

        OnNextFrame(() =>
        {
            Metrics.Record("type_ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            UpdateStatus();
        });
    }

    void QueryBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                HideLauncher();
                e.Handled = true;
                break;
            case VirtualKey.Down:
                Move(+1);
                e.Handled = true;
                break;
            case VirtualKey.Up:
                Move(-1);
                e.Handled = true;
                break;
            case VirtualKey.Enter:
                LaunchSelected();
                e.Handled = true;
                break;
            case VirtualKey.Q when IsCtrlDown():
                Quit();
                e.Handled = true;
                break;
        }
    }

    static bool IsCtrlDown() =>
        InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);

    void Move(int delta)
    {
        if (Results.Items.Count == 0) return;
        var index = Math.Clamp(Results.SelectedIndex + delta, 0, Results.Items.Count - 1);
        Results.SelectedIndex = index;
        Results.ScrollIntoView(Results.SelectedItem);
    }

    void Results_ItemClick(object sender, ItemClickEventArgs e)
    {
        Results.SelectedItem = e.ClickedItem;
        LaunchSelected();
    }

    void LaunchSelected()
    {
        if (Results.SelectedItem is not LaunchItem item) return;
        try
        {
            Catalog.Launch(item);
            HideLauncher();
        }
        catch (Exception ex)
        {
            Status.Text = $"Açılamadı: {ex.Message}";
        }
    }

    void UpdateStatus()
    {
        Status.Text = _hotkey.Registered
            ? $"{Metrics.StatusLine(_items.Count)} · {_options.Hotkey.Text} · Ctrl+Q çıkış"
            : $"Kısayol alınamadı ({_options.Hotkey.Text} başka bir uygulamada). --hotkey ile değiştir.";
    }

    void Quit()
    {
        _memoryTimer.Stop();
        _hotkey.Dispose();
        Application.Current.Exit();
    }

    /// <summary>Bir sonraki kare çizilmeden hemen önce bir kez çalışır.</summary>
    static void OnNextFrame(Action action)
    {
        EventHandler<object>? handler = null;
        handler = (_, _) =>
        {
            CompositionTarget.Rendering -= handler;
            action();
        };
        CompositionTarget.Rendering += handler;
    }
}
