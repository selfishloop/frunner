using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Frunner.Spike.Glow;

/// <summary>
/// Tasarımdaki yarı saydam koyu cam: DesktopAcrylicBackdrop tonu ayarlanamadığı için controller elle kurulur.
/// Düşük ton/parlaklık opaklığı → masaüstünün renkleri camdan sızar.
/// </summary>
sealed partial class TintedAcrylicBackdrop : SystemBackdrop
{
    DesktopAcrylicController? _controller;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        _controller = new DesktopAcrylicController
        {
            TintColor = Color.FromArgb(255, 20, 28, 60),
            TintOpacity = 0.30f,
            LuminosityOpacity = 0.22f,
            FallbackColor = Color.FromArgb(255, 18, 24, 52),
        };
        _controller.AddSystemBackdropTarget(target);
        _controller.SetSystemBackdropConfiguration(GetDefaultSystemBackdropConfiguration(target, xamlRoot));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        _controller?.RemoveSystemBackdropTarget(target);
        _controller?.Dispose();
        _controller = null;
    }
}
