using System;

namespace DeskDot.Setup;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        SetupCliOptions options = SetupCliParser.Parse(args, Environment.ProcessPath);
        if (options.Silent)
        {
            InstallEngine engine = new();
            InstallResult result;
            if (options.Mode == SetupMode.Uninstall)
            {
                result = engine.UninstallAsync(
                    new UninstallRequest(options.InstallDirectory, options.PurgeUserData)).GetAwaiter().GetResult();
            }
            else
            {
                ExistingInstallInfo existing = engine.DetectExistingInstall();
                string targetDir = !string.IsNullOrWhiteSpace(options.InstallDirectory)
                    ? options.InstallDirectory
                    : existing.InstallDirectory;

                result = engine.InstallAsync(
                    new InstallRequest(
                        targetDir,
                        options.CreateDesktopShortcut,
                        options.StartWithWindows,
                        options.LaunchAfterInstall)).GetAwaiter().GetResult();
            }

            if (!result.Succeeded)
            {
                Console.Error.WriteLine(result.Message);
                return 1;
            }

            return 0;
        }

        SetupApp app = new();
        app.ConfigureOptions(options);
        app.InitializeComponent();
        return app.Run();
    }
}
