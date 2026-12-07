using System;
using System.IO;
using Microsoft.Win32;

namespace DeskDot.Setup;

public enum SetupMode
{
    Install,
    Uninstall,
}

public sealed record SetupCliOptions(
    SetupMode Mode,
    bool Silent,
    string? InstallDirectory,
    bool CreateDesktopShortcut,
    bool StartWithWindows,
    bool LaunchAfterInstall,
    bool PurgeUserData);

public sealed record InstallRequest(
    string InstallDirectory,
    bool CreateDesktopShortcut,
    bool StartWithWindows,
    bool LaunchAfterInstall);

public sealed record UninstallRequest(
    string? InstallDirectory,
    bool PurgeUserData);

public sealed record InstallProgress(int Percent, string StatusMessage);

public sealed record InstallResult(
    bool Succeeded,
    string InstallDirectory,
    string ExecutablePath,
    string Message);

public sealed record ExistingInstallInfo(
    bool IsInstalled,
    string InstallDirectory,
    string? InstalledVersion,
    bool IsStartupEnabled);

public interface ISetupRegistryStore
{
    string? GetStringValue(string subKeyPath, string valueName);

    void SetStringValue(string subKeyPath, string valueName, string value);

    void SetDwordValue(string subKeyPath, string valueName, int value);

    void DeleteValue(string subKeyPath, string valueName);

    void DeleteKeyTree(string subKeyPath);
}

public sealed class WindowsSetupRegistryStore : ISetupRegistryStore
{
    public string? GetStringValue(string subKeyPath, string valueName)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    public void SetStringValue(string subKeyPath, string valueName, string value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true)
            ?? throw new InvalidOperationException($"Unable to open registry key HKCU\\{subKeyPath}.");
        key.SetValue(valueName, value, RegistryValueKind.String);
    }

    public void SetDwordValue(string subKeyPath, string valueName, int value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true)
            ?? throw new InvalidOperationException($"Unable to open registry key HKCU\\{subKeyPath}.");
        key.SetValue(valueName, value, RegistryValueKind.DWord);
    }

    public void DeleteValue(string subKeyPath, string valueName)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: true);
        if (key?.GetValue(valueName) is not null)
        {
            key.DeleteValue(valueName, throwOnMissingValue: false);
        }
    }

    public void DeleteKeyTree(string subKeyPath)
    {
        Registry.CurrentUser.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
    }
}

public sealed class SetupEnvironment
{
    public string DefaultInstallDirectory { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs",
        "DeskDot");

    public string StartMenuProgramsDirectory { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        "Programs",
        "DeskDot");

    public string DesktopDirectory { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public string UserDataDirectory { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeskDot");

    public string StartupRunSubKey { get; init; } = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public string StartupValueName { get; init; } = "DeskDot";

    public string UninstallSubKey { get; init; } = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DeskDot";

    public string AppVersion { get; init; } = typeof(SetupEnvironment).Assembly.GetName().Version?.ToString(3) ?? "3.0.0";

    public Func<Stream?> OpenPayloadStream { get; init; } = DefaultOpenPayloadStream;

    public Func<string?> GetSelfExecutablePath { get; init; } = () => Environment.ProcessPath;

    public Action<string> ScheduleSelfDelete { get; init; } = DefaultScheduleSelfDelete;

    public Func<string, bool> StopRunningApp { get; init; } = DefaultStopRunningApp;

    public Action<string, string> LaunchExecutable { get; init; } = DefaultLaunchExecutable;

    private static Stream? DefaultOpenPayloadStream() =>
        typeof(SetupEnvironment).Assembly.GetManifestResourceStream("DeskDot.Payload.exe");

    private static void DefaultScheduleSelfDelete(string uninstallExePath)
    {
        InstallEngine.ScheduleDeferredUninstallerCleanup(uninstallExePath);
    }

    private static bool DefaultStopRunningApp(string installDirectory) =>
        InstallEngine.StopRunningDeskDotProcesses(installDirectory);

    private static void DefaultLaunchExecutable(string exePath, string workingDirectory)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = true,
        });
    }
}

public static class SetupCliParser
{
    public static SetupCliOptions Parse(string[] args, string? currentExecutablePath = null)
    {
        string exeName = string.IsNullOrWhiteSpace(currentExecutablePath)
            ? string.Empty
            : Path.GetFileName(currentExecutablePath);

        SetupMode mode = exeName.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)
            ? SetupMode.Uninstall
            : SetupMode.Install;

        bool silent = false;
        string? installDir = null;
        bool desktopShortcut = true;
        bool startWithWindows = false;
        bool launchSpecified = false;
        bool launchAfterInstall = true;
        bool purgeUserData = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--uninstall", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "/U", StringComparison.OrdinalIgnoreCase))
            {
                mode = SetupMode.Uninstall;
            }
            else if (string.Equals(arg, "--install", StringComparison.OrdinalIgnoreCase))
            {
                mode = SetupMode.Install;
            }
            else if (string.Equals(arg, "/S", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(arg, "--silent", StringComparison.OrdinalIgnoreCase))
            {
                silent = true;
            }
            else if (string.Equals(arg, "--install-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                installDir = args[++i];
            }
            else if (arg.StartsWith("--install-dir=", StringComparison.OrdinalIgnoreCase))
            {
                installDir = arg["--install-dir=".Length..];
            }
            else if (string.Equals(arg, "--desktop", StringComparison.OrdinalIgnoreCase))
            {
                desktopShortcut = true;
            }
            else if (string.Equals(arg, "--no-desktop", StringComparison.OrdinalIgnoreCase))
            {
                desktopShortcut = false;
            }
            else if (string.Equals(arg, "--startup", StringComparison.OrdinalIgnoreCase))
            {
                startWithWindows = true;
            }
            else if (string.Equals(arg, "--no-startup", StringComparison.OrdinalIgnoreCase))
            {
                startWithWindows = false;
            }
            else if (string.Equals(arg, "--launch", StringComparison.OrdinalIgnoreCase))
            {
                launchSpecified = true;
                launchAfterInstall = true;
            }
            else if (string.Equals(arg, "--no-launch", StringComparison.OrdinalIgnoreCase))
            {
                launchSpecified = true;
                launchAfterInstall = false;
            }
            else if (string.Equals(arg, "--purge-data", StringComparison.OrdinalIgnoreCase))
            {
                purgeUserData = true;
            }
        }

        if (silent && !launchSpecified)
        {
            launchAfterInstall = false;
        }

        return new SetupCliOptions(
            mode,
            silent,
            installDir,
            desktopShortcut,
            startWithWindows,
            launchAfterInstall,
            purgeUserData);
    }
}
