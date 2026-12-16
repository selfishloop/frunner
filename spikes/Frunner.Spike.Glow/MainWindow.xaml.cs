using System.Diagnostics;
using Frunner.Spike.Shared;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using WindowActivatedEventArgs = Microsoft.UI.Xaml.WindowActivatedEventArgs;

namespace Frunner.Spike.Glow;

/// <summary>
/// Tasarım denemesi: yarı saydam Acrylic panel + arkasında ışık halesi penceresi + ışıyan seçili satır.
/// Veriler sabit örnek; amaç görünümü ve kısayoldan açılış süresini gerçek masaüstünde görmek.
/// </summary>
public sealed partial class MainWindow : Window
{
    const int WidthDip = 600, HeightDip = 468, CornerDip = 8; // DWM yuvarlak köşesi 8 DIP

    sealed record Item(string Name, string Path, string Kind);

    static readonly Item[] Sample =
    [
        new("Teklif_Karşılaştırma_Ekim.xlsx", @"C:\…\Belgeler\Satınalma\2026", "xlsx"),
        new("Teklif - Demirci Makina - CNC tezgah.pdf", @"C:\Users\Serkan\Downloads", "pdf"),
        new("Teklifler", @"D:\Satınalma\Arşiv", "folder"),
        new("Fiyat teklifi şablonu.docx", @"C:\…\Belgeler\Şablonlar", "docx"),
        new("Teklif_Karşılaştırma_Eylül.xlsx", @"C:\…\Satınalma\2026", "xlsx"),
        new("Şartname_CNC_Tezgah_v3.docx", @"C:\…\Satınalma\2026\Q4", "docx"),
        new("Satınalma", @"C:\Users\Serkan\Belgeler", "folder"),
        new("Excel", "Uygulama", "app"),
    ];

    readonly GlowWindow _glow = new();
    readonly HotkeyListener _hotkey;
    readonly nint _hwnd;
    List<Item> _shown = [];
    int _selected;
    bool _visible = true;

    public MainWindow(HotkeySpec hotkey)
    {
        InitializeComponent();
        Title = "Frunner (ışık denemesi)";
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        SystemBackdrop = new TintedAcrylicBackdrop();
        GlowWindow.StylePanel(_hwnd);

        BuildHints();
        Filter();
        PlaceAndShowGlow();

        Activated += OnActivated;
        _hotkey = new HotkeyListener(hotkey, ts => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.High, () => Toggle(ts)));
        OnNextFrame(() =>
        {
            Metrics.Record("startup_ms", Metrics.MsSinceProcessStart());
            QueryBox.Focus(FocusState.Programmatic);
            QueryBox.SelectionStart = QueryBox.Text.Length;
        });
    }

    /// <summary>Pencere yüksekliği içeriğe göre: sonuç sayısı değişince pencere kısalır/uzar, altta boşluk kalmaz.</summary>
    double ContentHeightDip()
    {
        var root = (FrameworkElement)Content;
        root.Measure(new Windows.Foundation.Size(WidthDip, double.PositiveInfinity));
        return Math.Min(HeightDip, Math.Ceiling(root.DesiredSize.Height));
    }

    void PlaceAndShowGlow()
    {
        var scale = Win32.GetScale(_hwnd);
        int w = (int)(WidthDip * scale), h = (int)Math.Ceiling(ContentHeightDip() * scale);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int x = area.X + (area.Width - w) / 2, y = area.Y + (area.Height - h) / 4;
        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
        // Hale, GÖRÜNEN kenara göre (görünmeyen kenarlık payları hariç) çizilir ve konur.
        var visible = GlowWindow.VisibleBounds(_hwnd);
        _glow.Render(visible.Width, visible.Height, scale, (int)Math.Round(CornerDip * scale));
        _glow.ShowBehind(_hwnd, visible.X, visible.Y, scale);
    }

    void Toggle(long pressedAt)
    {
        if (_visible) { HideLauncher(); return; }
        PlaceAndShowGlow();
        AppWindow.Show(true);
        Activate();
        Win32.ForceForeground(_hwnd);
        _visible = true;
        QueryBox.Focus(FocusState.Programmatic);
        QueryBox.SelectAll();
        OnNextFrame(() => Metrics.Record("hotkey_ms", Stopwatch.GetElapsedTime(pressedAt).TotalMilliseconds));
    }

    void HideLauncher()
    {
        _glow.Hide();
        AppWindow.Hide();
        _visible = false;
    }

    void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated && _visible) HideLauncher();
    }

    void QueryBox_TextChanged(object sender, TextChangedEventArgs e) => Filter();

    void QueryBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape: HideLauncher(); e.Handled = true; break;
            case VirtualKey.Up or VirtualKey.Down when InputKeyboardSourceIsCtrl():
                // Deneme: hale yoğunluğunu canlı ayarla (Ctrl+↑ / Ctrl+↓), değeri alt çubukta göster.
                _glow.Intensity += e.Key == VirtualKey.Up ? 0.1 : -0.1;
                PlaceAndShowGlow();
                Status.Text = $"Işık: {_glow.Intensity:0.0}  (Ctrl+↑ / Ctrl+↓)";
                Metrics.Record("glow_level", _glow.Intensity);
                e.Handled = true;
                break;
            case VirtualKey.Down: Select(_selected + 1); e.Handled = true; break;
            case VirtualKey.Up: Select(_selected - 1); e.Handled = true; break;
            case VirtualKey.Q when (InputKeyboardSourceIsCtrl()):
                _hotkey.Dispose(); _glow.Dispose(); Application.Current.Exit(); e.Handled = true; break;
        }
    }

    static bool InputKeyboardSourceIsCtrl() =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    void Filter()
    {
        var q = TurkishText.Fold(QueryBox.Text.Trim());
        _shown = [.. Sample.Where(i => q.Length == 0 || TurkishText.Fold(i.Name).Contains(q)).Take(6)];
        _selected = 0;
        Render();
        Status.Text = $"C: D: · 1.559.367 dosya · {_shown.Count} sonuç";
        if (_visible && Content is not null) PlaceAndShowGlow();
    }

    void Select(int index)
    {
        if (_shown.Count == 0) return;
        _selected = Math.Clamp(index, 0, _shown.Count - 1);
        Render();
    }

    void Render()
    {
        Results.Children.Clear();
        var q = TurkishText.Fold(QueryBox.Text.Trim());
        for (int i = 0; i < _shown.Count; i++) Results.Children.Add(Row(_shown[i], q, i == _selected));
    }

    static UIElement Row(Item item, string foldedQuery, bool selected)
    {
        var grid = new Grid { Height = 52, Padding = new Thickness(9, 0, 11, 0), ColumnSpacing = 13 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(Icon(item.Kind));

        var name = new TextBlock { FontSize = 14, Foreground = Brush(0xF1, 0xF5, 0xFF), TextTrimming = TextTrimming.CharacterEllipsis };
        int at = foldedQuery.Length == 0 ? -1 : TurkishText.Fold(item.Name).IndexOf(foldedQuery, StringComparison.Ordinal);
        if (at < 0) name.Inlines.Add(new Run { Text = item.Name });
        else
        {
            if (at > 0) name.Inlines.Add(new Run { Text = item.Name[..at] });
            name.Inlines.Add(new Run { Text = item.Name.Substring(at, foldedQuery.Length), FontWeight = FontWeights.SemiBold, Foreground = Brush(0xFF, 0xFF, 0xFF) });
            name.Inlines.Add(new Run { Text = item.Name[(at + foldedQuery.Length)..] });
        }
        var path = new TextBlock
        {
            Text = item.Path, FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0),
            Foreground = selected ? Brush(0xA8, 0xB4, 0xD6) : Brush(0x7C, 0x89, 0xAD), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, path } };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (!selected) return grid;

        var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        hint.Children.Add(Keycap("↵"));
        hint.Children.Add(new TextBlock { Text = "Aç", FontSize = 12, Foreground = Brush(0xA8, 0xB4, 0xD6), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(hint, 2);
        grid.Children.Add(hint);

        // Işıyan seçili satır: iki yumuşak dış katman + parlak 2px çerçeve + mavi iç ton.
        return new Grid
        {
            Children =
            {
                new Border { Margin = new Thickness(-4), CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(3), BorderBrush = Brush(0x60, 0xA5, 0xFA, 0x14) },
                new Border { Margin = new Thickness(-2), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2), BorderBrush = Brush(0x60, 0xA5, 0xFA, 0x30) },
                new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5), BorderBrush = Brush(0x60, 0xA5, 0xFA), Background = Brush(0x3B, 0x82, 0xF6, 0x29), Child = grid },
            },
        };
    }

    static UIElement Icon(string kind)
    {
        if (kind is "folder" or "app")
        {
            return new FontIcon
            {
                Glyph = kind == "folder" ? "\uE8B7" : "\uE737", FontSize = 26,
                Foreground = kind == "folder" ? Brush(0xFB, 0xBF, 0x24) : Brush(0x93, 0xC5, 0xFD),
            };
        }
        var (label, bg) = kind switch
        {
            "xlsx" => ("X", Brush(0x10, 0x7C, 0x41)),
            "docx" => ("W", Brush(0x18, 0x5A, 0xBD)),
            _ => ("PDF", Brush(0xD9, 0x30, 0x25)),
        };
        return new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(6), Background = bg,
            Child = new TextBlock
            {
                Text = label, FontSize = label.Length > 1 ? 10 : 14, FontWeight = FontWeights.Bold,
                Foreground = Brush(0xFF, 0xFF, 0xFF), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    void BuildHints()
    {
        foreach (var (keys, label) in new[] { (new[] { "↵" }, "Aç"), (new[] { "Ctrl", "↵" }, "Klasörü aç") })
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var k in keys) panel.Children.Add(Keycap(k));
            panel.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Brush(0xA8, 0xB4, 0xD6), VerticalAlignment = VerticalAlignment.Center });
            Hints.Children.Add(panel);
        }
    }

    static Border Keycap(string text) => new()
    {
        Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
        Background = Brush(0xFF, 0xFF, 0xFF, 0x1A), BorderBrush = Brush(0xFF, 0xFF, 0xFF, 0x2E),
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = Brush(0xE2, 0xE8, 0xF0) },
    };

    static SolidColorBrush Brush(byte r, byte g, byte b, byte a = 0xFF) => new(Color.FromArgb(a, r, g, b));

    static void OnNextFrame(Action action)
    {
        EventHandler<object>? handler = null;
        handler = (_, _) => { CompositionTarget.Rendering -= handler; action(); };
        CompositionTarget.Rendering += handler;
    }
}
