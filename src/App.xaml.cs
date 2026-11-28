using System;
using System.Linq;
using System.Windows;

namespace FunctionRowRemapper.WpfPort;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try { AppStorage.MigrateLegacy(); }
        catch (Exception ex) { AppLog.Record("Legacy data migration", ex); }

        bool trayLaunch = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase) || a.Equals("--start-in-tray", StringComparison.OrdinalIgnoreCase));
        var window = new MainWindow(trayLaunch);
        MainWindow = window;
        if (!trayLaunch) window.Show();
    }
}
