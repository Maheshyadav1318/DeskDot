using System;
using System.Windows;

namespace DeskDot.Setup;

public partial class SetupApp : Application
{
    private SetupCliOptions? _cliOptions;

    internal void ConfigureOptions(SetupCliOptions options)
    {
        _cliOptions = options ?? throw new ArgumentNullException(nameof(options));
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        InstallEngine engine = new();
        SetupCliOptions options = _cliOptions ?? SetupCliParser.Parse(e.Args, Environment.ProcessPath);
        SetupWindow window = new(engine, options);
        MainWindow = window;
        window.Show();
    }
}
