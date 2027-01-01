using Frunner.Launcher.Platform;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace Frunner.App;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Kurucu/güncelleyici exe'yi özel parametrelerle çağırır: her şeyden önce. İndirilen sürüm kendiliğinden kurulmaz.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ => new Autostart().Set(false, Environment.ProcessPath ?? ""))
            .Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}
