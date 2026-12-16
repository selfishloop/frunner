using Frunner.Spike.Shared;
using Microsoft.UI.Xaml;

namespace Frunner.Spike.Glow;

public partial class App : Application
{
    MainWindow? _window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Metrics.Init("glow");
        var options = AppOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToArray());
        _window = new MainWindow(options.Hotkey);
        _window.Activate();
    }
}
