using System;
using DeskDot.Platform.Startup;

namespace DeskDot.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);

        bool openSettingsOnLaunch = false;
        bool startExpandedOnLaunch = false;
        foreach (string arg in args)
        {
            if (string.Equals(arg, "--settings", StringComparison.OrdinalIgnoreCase))
            {
                openSettingsOnLaunch = true;
            }
            else if (string.Equals(arg, "--show", StringComparison.OrdinalIgnoreCase))
            {
                startExpandedOnLaunch = true;
            }
        }

        using SingleInstanceGuard singleInstanceGuard = new();
        if (!singleInstanceGuard.TryAcquire())
        {
            SingleInstanceGuard.SignalExistingInstance(openSettingsOnLaunch);
            return 0;
        }

        App app = new();
        app.ConfigureLaunchContext(singleInstanceGuard, openSettingsOnLaunch, startExpandedOnLaunch);
        app.InitializeComponent();
        return app.Run();
    }
}
