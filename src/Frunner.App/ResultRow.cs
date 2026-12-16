using System.Runtime.InteropServices.WindowsRuntime;
using Frunner.Core;
using Frunner.Launcher;
using Frunner.Launcher.Icons;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Frunner.App;

/// <summary>
/// Bir sonuç satırını çizer (ölçüler: .superdesign/design-system.md "UYGULAMA ÖLÇÜLERİ").
/// Seçili satır: 1.5px mavi çerçeve + iki yumuşak dış katman + mavi iç ton; eşleşen harfler kalın.
/// </summary>
static class ResultRow
{
    public const double Height = 52;

    /// <summary>İkonu henüz yüklenmemiş (listede görünür alanın dışında) satırın yer tutucusu; kaydırınca <see cref="EnsureIcon"/> yükler.</summary>
    sealed record LazyIcon(IconRequest Request);

    /// <summary>loadIcon=false: ikon yükleme başlatılmaz (kaydırılmayı bekleyen satır), glif görünür.</summary>
    public static FrameworkElement Create(LaunchResult result, string query, bool selected, IconService icons, bool loadIcon = true)
    {
        bool calc = result.Kind == ResultKind.Calculation;
        var p = Palette.Current;
        var grid = new Grid { Height = Height, Padding = new Thickness(9, 0, 11, 0), ColumnSpacing = 13, Tag = result, Background = Brush(0, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(Icon(result, icons, loadIcon));

        var title = new TextBlock
        {
            FontSize = calc ? 20 : 14, FontWeight = calc ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = Palette.B(p.Text), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AddHighlighted(title, result.Title, calc || result.Kind is ResultKind.WebSearch or ResultKind.Web or ResultKind.Mail ? "" : query);
        var subtitleText = result.Kind is ResultKind.File or ResultKind.Folder ? PathDisplay.Shorten(result.Subtitle, 72) : result.Subtitle;
        var subtitle = new TextBlock
        {
            Text = subtitleText, FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Palette.B(selected ? p.SubSelected : p.Sub),
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (!selected)
        {
            grid.CornerRadius = new CornerRadius(9);
            AddHover(grid, b => grid.Background = b, p.Light ? (byte)0x0E : (byte)0x12);
            return grid;
        }

        var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        hint.Children.Add(Keycap("Enter"));
        hint.Children.Add(new TextBlock { Text = calc ? Loc.T("Kopyala") : Loc.T("Aç"), FontSize = 12, Foreground = Palette.B(p.SubSelected), VerticalAlignment = VerticalAlignment.Center });
        if (Launch.CanRunAsAdmin(result)) // Shift+Enter: yönetici olarak aç (yalnızca programlar/kısayollar)
        {
            var shift = Keycap("Shift"); shift.Margin = new Thickness(8, 0, 0, 0);
            hint.Children.Add(shift);
            hint.Children.Add(Keycap("Enter"));
            hint.Children.Add(new TextBlock { Text = Loc.T("Yönetici"), FontSize = 12, Foreground = Palette.B(p.SubSelected), VerticalAlignment = VerticalAlignment.Center });
        }
        Grid.SetColumn(hint, 2);
        grid.Children.Add(hint);

        return new Grid
        {
            Tag = result,
            Children =
            {
                new Border { Margin = new Thickness(-4), CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(3), BorderBrush = Palette.B(Color.FromArgb(0x14, p.SelectedBorder.R, p.SelectedBorder.G, p.SelectedBorder.B)) },
                new Border { Margin = new Thickness(-2), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2), BorderBrush = Palette.B(Color.FromArgb(0x30, p.SelectedBorder.R, p.SelectedBorder.G, p.SelectedBorder.B)) },
                new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5), BorderBrush = Palette.B(p.SelectedBorder), Background = Palette.B(p.SelectedBg), Child = grid },
            },
        };
    }

    /// <summary>İlk sorgu teriminin adda geçtiği yeri kalın yazar (TurkishText.Fold uzunluğu korur, konumlar eşleşir).</summary>
    static void AddHighlighted(TextBlock block, string text, string query)
    {
        var term = TurkishText.Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        int at = term.Length == 0 ? -1 : TurkishText.Fold(text).IndexOf(term, StringComparison.Ordinal);
        if (at < 0) { block.Inlines.Add(new Run { Text = text }); return; }
        if (at > 0) block.Inlines.Add(new Run { Text = text[..at] });
        block.Inlines.Add(new Run { Text = text.Substring(at, term.Length), FontWeight = FontWeights.SemiBold, Foreground = Palette.B(Palette.Current.TextStrong) });
        block.Inlines.Add(new Run { Text = text[(at + term.Length)..] });
    }

    /// <summary>
    /// Önbellekte hazırsa gerçek ikon; değilse önce glif (yazma beklemez), yükleme bitince satır hâlâ ekrandaysa
    /// gerçek ikon yerine konur. Okunamayan hedefte glif kalır.
    /// </summary>
    static UIElement Icon(LaunchResult result, IconService icons, bool loadIcon)
    {
        if (IconKey.For(result) is not { } request) return Fallback(result);
        if (icons.TryGet(request) is { } ready) return Picture(ready);
        var host = new Grid { Width = 32, Height = 32, Children = { Fallback(result) } };
        if (loadIcon) _ = ReplaceWhenLoadedAsync(host, icons.LoadAsync(request));
        else host.Tag = new LazyIcon(request); // görünür alana kayınca EnsureIcon yükler
        return host;
    }

    /// <summary>Kaydırmayla görünür olan satırın ikonunu (henüz yüklenmediyse) yükler.</summary>
    public static void EnsureIcon(UIElement row, IconService icons)
    {
        var inner = row is Grid { Children: [Border, Border, Border { Child: Grid selected }, ..] } ? selected : row as Grid; // seçili satır sarmalanmış
        if (inner is { Children.Count: > 0 } && inner.Children[0] is Grid { Tag: LazyIcon lazy } host)
        {
            host.Tag = null;
            _ = ReplaceWhenLoadedAsync(host, icons.LoadAsync(lazy.Request));
        }
    }

    static async Task ReplaceWhenLoadedAsync(Grid host, Task<IconPixels?> load)
    {
        var pixels = await load; // UI eşitleme bağlamına döner
        if (pixels is null || host.XamlRoot is null) return; // satır artık ekranda değil (yeniden çizildi / gizlenirken temizlendi)
        host.Children.Clear();
        host.Children.Add(Picture(pixels));
    }

    static Image Picture(IconPixels pixels)
    {
        var bitmap = new WriteableBitmap(pixels.Width, pixels.Height);
        pixels.Bgra.CopyTo(bitmap.PixelBuffer);
        bitmap.Invalidate();
        return new Image { Source = bitmap, Width = 30, Height = 30, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
    }

    static UIElement Fallback(LaunchResult result)
    {
        switch (result.Kind)
        {
            case ResultKind.Calculation when result.Badge is { Length: > 0 } badge: return CurrencyTile(badge); // kur sat\u0131r\u0131: para simgesi
            case ResultKind.Calculation: return Glyph("\uE8EF", Palette.B(Palette.Current.Accent));
            case ResultKind.WebSearch: return Glyph("\uE774", Palette.B(Palette.Current.Accent));
            case ResultKind.Web: return Glyph("\uE8BD", Palette.B(Palette.Current.Accent)); // sohbet balonu
            case ResultKind.Mail: return Glyph("", Palette.B(Palette.Current.Accent)); // zarf
            case ResultKind.Folder: return Glyph("\uE8B7", Palette.B(Palette.Current.Folder));
            case ResultKind.App: return Glyph("\uE71D", Palette.B(Palette.Current.Accent));
        }
        var ext = Path.GetExtension(result.Target).ToLowerInvariant();
        (string Label, SolidColorBrush Bg)? tile = ext switch
        {
            ".xlsx" or ".xls" or ".xlsm" or ".csv" => ("X", Brush(0x10, 0x7C, 0x41)),
            ".docx" or ".doc" or ".rtf" => ("W", Brush(0x18, 0x5A, 0xBD)),
            ".pptx" or ".ppt" => ("P", Brush(0xC4, 0x3E, 0x1C)),
            ".pdf" => ("PDF", Brush(0xD9, 0x30, 0x25)),
            _ => null,
        };
        if (tile is not { } t) return Glyph("\uE8A5", Palette.B(Palette.Current.Gear));
        return new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(6), Background = t.Bg,
            Child = new TextBlock
            {
                Text = t.Label, FontSize = t.Label.Length > 1 ? 10 : 14, FontWeight = FontWeights.Bold,
                Foreground = Brush(0xFF, 0xFF, 0xFF), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    /// <summary>Kur satırı ikonu: hesap makinesi yerine para simgesi ($, €, £, ₺…) yumuşak mavi bir karoda.</summary>
    static UIElement CurrencyTile(string symbol)
    {
        var accent = Palette.Current.Accent;
        return new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8),
            Background = Palette.B(Color.FromArgb(0x30, accent.R, accent.G, accent.B)),
            BorderBrush = Palette.B(Color.FromArgb(0x70, accent.R, accent.G, accent.B)), BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = symbol, FontSize = symbol.Length > 1 ? 11 : 17, FontWeight = FontWeights.SemiBold, Foreground = Palette.B(accent),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    static FontIcon Glyph(string glyph, Brush color) => new() { Glyph = glyph, FontSize = 24, Foreground = color };

    /// <summary>Tuş simgesi. "Enter" için çizilmiş dönüş oku (yazı ya da "↵" karakteri küçükte okunmuyordu), diğerleri yazı.</summary>
    public static Border Keycap(string text) => new()
    {
        Padding = text == "Enter" ? new Thickness(6, 4, 6, 4) : new Thickness(7, 2, 7, 3), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
        Background = Palette.B(Palette.Current.KeycapBg), BorderBrush = Palette.B(Palette.Current.KeycapBorder),
        Child = text == "Enter" ? EnterArrow() : new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Palette.B(Palette.Current.Text) },
    };

    /// <summary>Klavyedeki Enter simgesi: aşağı inip sola dönen çizgi ve ok ucu (12x12, çizgi 1,6 px, yuvarlak uçlu).</summary>
    static Canvas EnterArrow()
    {
        var stroke = Palette.B(Palette.Current.Text);
        Microsoft.UI.Xaml.Shapes.Polyline Line(params (double X, double Y)[] points)
        {
            var line = new Microsoft.UI.Xaml.Shapes.Polyline { Stroke = stroke, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            foreach (var (x, y) in points) line.Points.Add(new Windows.Foundation.Point(x, y));
            return line;
        }
        return new Canvas { Width = 12, Height = 12, Children = { Line((10.5, 1), (10.5, 7), (2, 7)), Line((5.5, 3.5), (2, 7), (5.5, 10.5)) } };
    }

    /// <summary>Fare üstüne gelince zemin açılır (tıklanabilir her öğe için ortak ufak geri bildirim).</summary>
    public static void AddHover(FrameworkElement element, Action<Brush> setBackground, byte hoverAlpha = 0x1C)
    {
        var normal = Brush(0, 0, 0, 0);
        // Tema canlı değişebildiği için hover rengi üzerine gelinirken okunur.
        element.PointerEntered += (_, _) => { var b = Palette.Current.HoverBase; setBackground(Brush(b, b, b, hoverAlpha)); };
        element.PointerExited += (_, _) => setBackground(normal);
    }

    public static SolidColorBrush Brush(byte r, byte g, byte b, byte a = 0xFF) => new(Color.FromArgb(a, r, g, b));
}
