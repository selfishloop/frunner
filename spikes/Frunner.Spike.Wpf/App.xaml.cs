using System.Windows;
using Frunner.Spike.Shared;

namespace Frunner.Spike.Wpf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Metrics.Init("wpf");
        var window = new MainWindow(AppOptions.Parse(e.Args));
        window.Show();
    }
}
