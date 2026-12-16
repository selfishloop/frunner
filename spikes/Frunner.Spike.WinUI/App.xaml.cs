using Frunner.Spike.Shared;
using Microsoft.UI.Xaml;

namespace Frunner.Spike.WinUI;

public partial class App : Application
{
    MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => LogCrash(e.Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => LogCrash(e.Exception);
    }

    internal static void LogCrash(Exception ex)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Frunner", "spikes");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "winui-crash.log"), $"{DateTime.Now:O}\n{ex}\n\n");
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        // AOT yayını ayrı adla kaydedilir ki JIT sürümüyle karşılaştırılabilsin.
        Metrics.Init(System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "winui" : "winuiaot");
        _window = new MainWindow(AppOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToArray()));
        _window.Activate();
    }
}
