using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Frunner.Spike.Shared;

namespace Frunner.Spike.Wpf;

public partial class MainWindow : Window
{
    readonly AppOptions _options;
    readonly HotkeyListener _hotkey;
    readonly DispatcherTimer _memoryTimer;
    IReadOnlyList<LaunchItem> _items = [];
    nint _hwnd;

    public MainWindow(AppOptions options)
    {
        InitializeComponent();
        _options = options;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Win32.RoundCorners(_hwnd);
        };

        // Soğuk açılış: süreç başlangıcından ilk çizilen kareye kadar.
        OnNextFrame(() =>
        {
            Metrics.Record("startup_ms", Metrics.MsSinceProcessStart());
            QueryBox.Focus();
            UpdateStatus();
        });

        _hotkey = new HotkeyListener(options.Hotkey,
            ts => Dispatcher.InvokeAsync(() => Toggle(ts), DispatcherPriority.Send));

        _memoryTimer = new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background,
            (_, _) => { Metrics.SampleMemory(); UpdateStatus(); }, Dispatcher);

        Loaded += async (_, _) =>
        {
            _items = await Task.Run(() => Catalog.Load(options.Stress));
            RunQuery();
            Metrics.SampleMemory();
            UpdateStatus();
        };
    }

    void Toggle(long pressedAt)
    {
        if (IsVisible)
        {
            HideLauncher();
            return;
        }

        Show();
        Activate();
        Win32.ForceForeground(_hwnd);
        QueryBox.Focus();
        QueryBox.SelectAll();
        OnNextFrame(() =>
        {
            Metrics.Record("hotkey_ms", Stopwatch.GetElapsedTime(pressedAt).TotalMilliseconds);
            UpdateStatus();
        });
    }

    void HideLauncher() => Hide();

    void QueryBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => RunQuery();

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

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                HideLauncher();
                e.Handled = true;
                break;
            case Key.Down:
                Move(+1);
                e.Handled = true;
                break;
            case Key.Up:
                Move(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                LaunchSelected();
                e.Handled = true;
                break;
            case Key.Q when Keyboard.Modifiers == ModifierKeys.Control:
                Quit();
                e.Handled = true;
                break;
        }
    }

    void Move(int delta)
    {
        if (Results.Items.Count == 0) return;
        var index = Math.Clamp(Results.SelectedIndex + delta, 0, Results.Items.Count - 1);
        Results.SelectedIndex = index;
        Results.ScrollIntoView(Results.SelectedItem);
    }

    void Results_MouseDoubleClick(object sender, MouseButtonEventArgs e) => LaunchSelected();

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

    void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_options.Pin) HideLauncher();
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
        Application.Current.Shutdown();
    }

    /// <summary>Bir sonraki kare çizilmeden hemen önce bir kez çalışır.</summary>
    static void OnNextFrame(Action action)
    {
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            CompositionTarget.Rendering -= handler;
            action();
        };
        CompositionTarget.Rendering += handler;
    }
}
