using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DeskDot.Setup;

public sealed class InstallEngine
{
    public const string ExecutableFileName = "DeskDot.exe";
    public const string UninstallerFileName = "DeskDot-Uninstall.exe";
    private const string ShutdownEventName = @"Local\DeskDot.Shutdown.Event";

    private readonly SetupEnvironment _environment;
    private readonly ISetupRegistryStore _registry;
    private readonly IShortcutWriter _shortcuts;

    public InstallEngine(
        SetupEnvironment? environment = null,
        ISetupRegistryStore? registry = null,
        IShortcutWriter? shortcuts = null)
    {
        _environment = environment ?? new SetupEnvironment();
        _registry = registry ?? new WindowsSetupRegistryStore();
        _shortcuts = shortcuts ?? new ShellLinkHelper();
    }

    public SetupEnvironment EnvironmentConfig => _environment;

    public ExistingInstallInfo DetectExistingInstall()
    {
        string? registeredLocation = _registry.GetStringValue(_environment.UninstallSubKey, "InstallLocation");
        string? registeredVersion = _registry.GetStringValue(_environment.UninstallSubKey, "DisplayVersion");

        string installDir = !string.IsNullOrWhiteSpace(registeredLocation)
            ? Path.GetFullPath(registeredLocation.Trim())
            : _environment.DefaultInstallDirectory;

        string exePath = Path.Combine(installDir, ExecutableFileName);
        bool isInstalled = File.Exists(exePath);

        string? runCommand = _registry.GetStringValue(_environment.StartupRunSubKey, _environment.StartupValueName);
        bool startupEnabled = !string.IsNullOrWhiteSpace(runCommand) &&
                              PathEquals(UnquoteExecutablePath(runCommand), exePath);

        return new ExistingInstallInfo(isInstalled, installDir, registeredVersion, startupEnabled);
    }

    public async Task<InstallResult> InstallAsync(
        InstallRequest request,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.InstallDirectory))
        {
            return new InstallResult(false, string.Empty, string.Empty, "Please select a valid installation folder.");
        }

        string installDir = Path.GetFullPath(request.InstallDirectory.Trim());
        string? root = Path.GetPathRoot(installDir);
        if (!string.IsNullOrWhiteSpace(root) &&
            string.Equals(installDir.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return new InstallResult(false, installDir, string.Empty, "Installing directly to a drive root is not allowed. Choose a subfolder such as Programs\\DeskDot.");
        }

        string targetExePath = Path.Combine(installDir, ExecutableFileName);
        string uninstallerExePath = Path.Combine(installDir, UninstallerFileName);

        try
        {
            progress?.Report(new InstallProgress(10, "Stopping running DeskDot instances..."));
            await Task.Run(() => _environment.StopRunningApp(installDir), cancellationToken).ConfigureAwait(false);

            progress?.Report(new InstallProgress(25, "Creating installation folder..."));
            Directory.CreateDirectory(installDir);

            progress?.Report(new InstallProgress(45, "Installing DeskDot application..."));
            await WritePayloadExecutableAsync(targetExePath, cancellationToken).ConfigureAwait(false);

            progress?.Report(new InstallProgress(65, "Installing DeskDot Uninstaller..."));
            InstallUninstallerCopy(uninstallerExePath);

            progress?.Report(new InstallProgress(80, "Creating Start Menu and Desktop shortcuts..."));
            CreateShortcuts(installDir, targetExePath, uninstallerExePath, request.CreateDesktopShortcut);

            progress?.Report(new InstallProgress(90, "Updating Windows Apps registration..."));
            UpdateStartupRegistry(targetExePath, request.StartWithWindows);
            WriteUninstallRegistration(installDir, targetExePath, uninstallerExePath);

            progress?.Report(new InstallProgress(100, "DeskDot is installed and ready."));

            if (request.LaunchAfterInstall)
            {
                _environment.LaunchExecutable(targetExePath, installDir);
            }

            return new InstallResult(true, installDir, targetExePath, "DeskDot installed successfully.");
        }
        catch (OperationCanceledException)
        {
            return new InstallResult(false, installDir, targetExePath, "Installation was canceled.");
        }
        catch (Exception ex)
        {
            return new InstallResult(false, installDir, targetExePath, $"Installation failed: {ex.Message}");
        }
    }

    public async Task<InstallResult> UninstallAsync(
        UninstallRequest request,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        ExistingInstallInfo existing = DetectExistingInstall();
        string installDir = !string.IsNullOrWhiteSpace(request.InstallDirectory)
            ? Path.GetFullPath(request.InstallDirectory.Trim())
            : existing.InstallDirectory;

        string targetExePath = Path.Combine(installDir, ExecutableFileName);
        string uninstallerExePath = Path.Combine(installDir, UninstallerFileName);

        try
        {
            progress?.Report(new InstallProgress(15, "Stopping running DeskDot instances..."));
            await Task.Run(() => _environment.StopRunningApp(installDir), cancellationToken).ConfigureAwait(false);

            progress?.Report(new InstallProgress(35, "Removing startup and Installed Apps entries..."));
            RemoveStartupRegistrationIfMatches(targetExePath);
            _registry.DeleteKeyTree(_environment.UninstallSubKey);

            progress?.Report(new InstallProgress(55, "Removing Start Menu and Desktop shortcuts..."));
            RemoveShortcuts(targetExePath);

            progress?.Report(new InstallProgress(75, "Removing DeskDot executable..."));
            await DeleteFileWithRetryAsync(targetExePath, cancellationToken).ConfigureAwait(false);
            await DeleteFileWithRetryAsync(targetExePath + ".tmp", cancellationToken).ConfigureAwait(false);

            if (request.PurgeUserData)
            {
                progress?.Report(new InstallProgress(88, "Removing saved DeskDot settings and local data..."));
                if (Directory.Exists(_environment.UserDataDirectory))
                {
                    Directory.Delete(_environment.UserDataDirectory, recursive: true);
                }
            }

            progress?.Report(new InstallProgress(95, "Finalizing uninstallation..."));
            string? selfExe = _environment.GetSelfExecutablePath();
            if (!string.IsNullOrWhiteSpace(selfExe) && PathEquals(selfExe, uninstallerExePath))
            {
                _environment.ScheduleSelfDelete(uninstallerExePath);
            }
            else
            {
                await DeleteFileWithRetryAsync(uninstallerExePath, cancellationToken).ConfigureAwait(false);
                TryDeleteDirectoryIfEmpty(installDir);
            }

            progress?.Report(new InstallProgress(100, "DeskDot has been uninstalled."));
            return new InstallResult(true, installDir, targetExePath, "DeskDot uninstalled successfully.");
        }
        catch (OperationCanceledException)
        {
            return new InstallResult(false, installDir, targetExePath, "Uninstallation was canceled.");
        }
        catch (Exception ex)
        {
            return new InstallResult(false, installDir, targetExePath, $"Uninstallation failed: {ex.Message}");
        }
    }

    public static bool StopRunningDeskDotProcesses(string installDirectory)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShutdownEventName, out EventWaitHandle? shutdownSignal))
            {
                using (shutdownSignal)
                {
                    shutdownSignal.Set();
                }

                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 2500)
                {
                    Process[] remaining = Process.GetProcessesByName("DeskDot");
                    bool anyAlive = remaining.Length > 0;
                    foreach (Process p in remaining)
                    {
                        p.Dispose();
                    }

                    if (!anyAlive)
                    {
                        return true;
                    }

                    Thread.Sleep(100);
                }
            }
        }
        catch
        {
            // Fall back to direct process termination below if shutdown signal was unavailable.
        }

        string targetExe = Path.Combine(installDirectory, ExecutableFileName);
        int currentSessionId = Process.GetCurrentProcess().SessionId;
        Process[] processes = Process.GetProcessesByName("DeskDot");
        foreach (Process proc in processes)
        {
            try
            {
                if (proc.SessionId != currentSessionId)
                {
                    continue;
                }

                bool matchesTarget = false;
                try
                {
                    string? path = proc.MainModule?.FileName;
                    matchesTarget = string.IsNullOrWhiteSpace(path) || PathEquals(path, targetExe);
                }
                catch
                {
                    matchesTarget = true;
                }

                if (matchesTarget && !proc.HasExited)
                {
                    proc.Kill(entireProcessTree: false);
                    proc.WaitForExit(3000);
                }
            }
            catch
            {
                // Best effort stop; WritePayload retry checks file unlock afterward.
            }
            finally
            {
                proc.Dispose();
            }
        }

        return true;
    }

    public static void ScheduleDeferredUninstallerCleanup(string uninstallerExePath)
    {
        string? installDir = Path.GetDirectoryName(uninstallerExePath);
        string command = string.IsNullOrWhiteSpace(installDir)
            ? $"/c choice /t 2 /d y >nul & del /f /q \"{uninstallerExePath}\""
            : $"/c choice /t 2 /d y >nul & del /f /q \"{uninstallerExePath}\" & rmdir \"{installDir}\"";

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = command,
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        });
    }

    private async Task WritePayloadExecutableAsync(string targetExePath, CancellationToken cancellationToken)
    {
        using Stream? payloadStream = _environment.OpenPayloadStream();
        if (payloadStream is null)
        {
            throw new InvalidOperationException(
                "Embedded DeskDot application binary was not found in this installer package.");
        }

        string tempPath = targetExePath + ".tmp";
        await using (FileStream fs = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await payloadStream.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
            await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        for (int attempt = 0; attempt < 5; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(tempPath, targetExePath, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < 4 && ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private void InstallUninstallerCopy(string uninstallerExePath)
    {
        string? selfExe = _environment.GetSelfExecutablePath();
        if (string.IsNullOrWhiteSpace(selfExe) || !File.Exists(selfExe))
        {
            return;
        }

        if (PathEquals(selfExe, uninstallerExePath))
        {
            return;
        }

        File.Copy(selfExe, uninstallerExePath, overwrite: true);
    }

    private void CreateShortcuts(
        string installDir,
        string targetExePath,
        string uninstallerExePath,
        bool createDesktopShortcut)
    {
        Directory.CreateDirectory(_environment.StartMenuProgramsDirectory);

        string appStartMenuLink = Path.Combine(_environment.StartMenuProgramsDirectory, "DeskDot.lnk");
        _shortcuts.CreateShortcut(new ShortcutSpec(
            appStartMenuLink,
            targetExePath,
            installDir,
            string.Empty,
            "DeskDot productivity overlay",
            targetExePath));

        if (File.Exists(uninstallerExePath))
        {
            string uninstallStartMenuLink = Path.Combine(_environment.StartMenuProgramsDirectory, "Uninstall DeskDot.lnk");
            _shortcuts.CreateShortcut(new ShortcutSpec(
                uninstallStartMenuLink,
                uninstallerExePath,
                installDir,
                "--uninstall",
                "Uninstall DeskDot",
                uninstallerExePath));
        }

        if (createDesktopShortcut && !string.IsNullOrWhiteSpace(_environment.DesktopDirectory))
        {
            Directory.CreateDirectory(_environment.DesktopDirectory);
            string desktopLink = Path.Combine(_environment.DesktopDirectory, "DeskDot.lnk");
            _shortcuts.CreateShortcut(new ShortcutSpec(
                desktopLink,
                targetExePath,
                installDir,
                string.Empty,
                "DeskDot productivity overlay",
                targetExePath));
        }
    }

    private void UpdateStartupRegistry(string targetExePath, bool startWithWindows)
    {
        if (startWithWindows)
        {
            _registry.SetStringValue(_environment.StartupRunSubKey, _environment.StartupValueName, $"\"{targetExePath}\"");
            return;
        }

        RemoveStartupRegistrationIfMatches(targetExePath);
    }

    private void RemoveStartupRegistrationIfMatches(string targetExePath)
    {
        string? current = _registry.GetStringValue(_environment.StartupRunSubKey, _environment.StartupValueName);
        if (string.IsNullOrWhiteSpace(current))
        {
            return;
        }

        if (PathEquals(UnquoteExecutablePath(current), targetExePath))
        {
            _registry.DeleteValue(_environment.StartupRunSubKey, _environment.StartupValueName);
        }
    }

    private void WriteUninstallRegistration(string installDir, string targetExePath, string uninstallerExePath)
    {
        long totalBytes = 0;
        if (File.Exists(targetExePath))
        {
            totalBytes += new FileInfo(targetExePath).Length;
        }

        if (File.Exists(uninstallerExePath))
        {
            totalBytes += new FileInfo(uninstallerExePath).Length;
        }

        int estimatedSizeKb = (int)Math.Max(1L, totalBytes / 1024L);
        string uninstallExeForCmd = File.Exists(uninstallerExePath) ? uninstallerExePath : targetExePath;

        _registry.SetStringValue(_environment.UninstallSubKey, "DisplayName", "DeskDot");
        _registry.SetStringValue(_environment.UninstallSubKey, "DisplayVersion", _environment.AppVersion);
        _registry.SetStringValue(_environment.UninstallSubKey, "Publisher", "DeskDot");
        _registry.SetStringValue(_environment.UninstallSubKey, "DisplayIcon", $"{targetExePath},0");
        _registry.SetStringValue(_environment.UninstallSubKey, "InstallLocation", installDir);
        _registry.SetStringValue(_environment.UninstallSubKey, "UninstallString", $"\"{uninstallExeForCmd}\" --uninstall");
        _registry.SetStringValue(_environment.UninstallSubKey, "QuietUninstallString", $"\"{uninstallExeForCmd}\" --uninstall --silent");
        _registry.SetStringValue(_environment.UninstallSubKey, "InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        _registry.SetDwordValue(_environment.UninstallSubKey, "EstimatedSize", estimatedSizeKb);
        _registry.SetDwordValue(_environment.UninstallSubKey, "NoModify", 1);
        _registry.SetDwordValue(_environment.UninstallSubKey, "NoRepair", 1);
    }

    private void RemoveShortcuts(string targetExePath)
    {
        if (Directory.Exists(_environment.StartMenuProgramsDirectory))
        {
            Directory.Delete(_environment.StartMenuProgramsDirectory, recursive: true);
        }

        if (!string.IsNullOrWhiteSpace(_environment.DesktopDirectory))
        {
            string desktopLink = Path.Combine(_environment.DesktopDirectory, "DeskDot.lnk");
            if (File.Exists(desktopLink) &&
                _shortcuts.TryReadShortcutTarget(desktopLink, out string? shortcutTarget) &&
                PathEquals(shortcutTarget, targetExePath))
            {
                File.Delete(desktopLink);
            }
        }
    }

    private static async Task DeleteFileWithRetryAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return;
        }

        for (int attempt = 0; attempt < 5; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return;
            }
            catch (Exception ex) when (attempt < 4 && ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void TryDeleteDirectoryIfEmpty(string directoryPath)
    {
        try
        {
            if (Directory.Exists(directoryPath) && !Directory.EnumerateFileSystemEntries(directoryPath).Any())
            {
                Directory.Delete(directoryPath, recursive: false);
            }
        }
        catch
        {
            // Ignore locked directory on uninstall; deferred cleanup removes empty parent when needed.
        }
    }

    private static string UnquoteExecutablePath(string command)
    {
        string trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            int closing = trimmed.IndexOf('"', 1);
            if (closing > 1)
            {
                return trimmed[1..closing];
            }
        }

        int firstSpace = trimmed.IndexOf(' ');
        return firstSpace > 0 ? trimmed[..firstSpace] : trimmed;
    }

    private static bool PathEquals(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
