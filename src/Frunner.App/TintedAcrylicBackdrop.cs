using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Frunner.App;

/// <summary>
/// Pencere zemini. Cam: tasarımdaki yarı saydam koyu cam (DesktopAcrylicBackdrop tonu ayarlanamadığı için controller elle kurulur;
/// düşük ton/parlaklık opaklığı → masaüstünün renkleri camdan sızar). Koyu/Açık tema: aynı controller tam opak tonla, yani düz zemin.
/// </summary>
sealed partial class TintedAcrylicBackdrop(double opacity, Palette palette) : SystemBackdrop
{
    DesktopAcrylicController? _controller;
    double _opacity = opacity; // yalnızca cam temada geçerli
    Palette _palette = palette;
    SystemBackdropConfiguration? _config;

    /// <summary>Canlı değişir (ayarlar penceresi). Parlaklık, eski tasarım oranıyla (0.22 / 0.30) tona bağlı.</summary>
    public double Opacity
    {
        get => _opacity;
        set { _opacity = value; Apply(); }
    }

    public Palette Palette
    {
        get => _palette;
        set { _palette = value; Apply(); }
    }

    double Tint => _palette.TintOpacity > 0 ? _palette.TintOpacity : _opacity;
    double Luminosity => _palette.TintOpacity > 0 ? _palette.TintOpacity : _opacity * 0.73;

    void Apply()
    {
        if (_controller is null) return;
        _controller.TintColor = _palette.BackdropTint;
        _controller.FallbackColor = _palette.BackdropFallback;
        _controller.TintOpacity = (float)Tint;
        _controller.LuminosityOpacity = (float)Luminosity;
        if (_config is not null) _config.Theme = _palette.Light ? SystemBackdropTheme.Light : SystemBackdropTheme.Dark;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        _controller = new DesktopAcrylicController();
        // Ayarlar penceresi açıkken Frunner etkin değil: varsayılan yapılandırma camı düz renge düşürürdü, canlı önizleme bozulurdu.
        _config = new SystemBackdropConfiguration { IsInputActive = true };
        _controller.AddSystemBackdropTarget(target);
        _controller.SetSystemBackdropConfiguration(_config);
        Apply();
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        _controller?.RemoveSystemBackdropTarget(target);
        _controller?.Dispose();
        _controller = null;
        _config = null;
    }
}
