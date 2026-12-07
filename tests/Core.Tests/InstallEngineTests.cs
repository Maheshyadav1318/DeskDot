using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using DeskDot.Setup;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class InstallEngineTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.SetupTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public void SetupCliParser_ParsesSilentInstallAndUninstallFlags()
    {
        SetupCliOptions silentInstall = SetupCliParser.Parse(
            ["/S", "--install-dir", @"C:\Apps\DeskDot", "--startup", "--no-desktop"],
            @"C:\Downloads\DeskDot-Setup-v3.0.0-win-x64.exe");

        Assert.Equal(SetupMode.Install, silentInstall.Mode);
        Assert.True(silentInstall.Silent);
        Assert.Equal(@"C:\Apps\DeskDot", silentInstall.InstallDirectory);
        Assert.True(silentInstall.StartWithWindows);
        Assert.False(silentInstall.CreateDesktopShortcut);
        Assert.False(silentInstall.LaunchAfterInstall);

        SetupCliOptions uninstallFromBinaryName = SetupCliParser.Parse(
            ["--silent", "--purge-data"],
            @"C:\Users\Test\AppData\Local\Programs\DeskDot\DeskDot-Uninstall.exe");

        Assert.Equal(SetupMode.Uninstall, uninstallFromBinaryName.Mode);
        Assert.True(uninstallFromBinaryName.Silent);
        Assert.True(uninstallFromBinaryName.PurgeUserData);
    }

    [Fact]
    public async Task InstallAndUninstall_CreatesArtifactsAndCleansUpCleanly()
    {
        string installDir = Path.Combine(_tempRoot, "Programs", "DeskDot");
        string startMenuDir = Path.Combine(_tempRoot, "StartMenu", "DeskDot");
        string desktopDir = Path.Combine(_tempRoot, "Desktop");
        string userDataDir = Path.Combine(_tempRoot, "LocalAppData", "DeskDot");
        string selfSetupExe = Path.Combine(_tempRoot, "Downloads", "DeskDot-Setup.exe");

        Directory.CreateDirectory(Path.GetDirectoryName(selfSetupExe)!);
        Directory.CreateDirectory(userDataDir);
        await File.WriteAllTextAsync(Path.Combine(userDataDir, "settings.json"), "{}");
        await File.WriteAllBytesAsync(selfSetupExe, Encoding.UTF8.GetBytes("SETUP_EXE_BYTES"));

        byte[] payloadBytes = Encoding.UTF8.GetBytes("DESKDOT_APP_PAYLOAD_BYTES");
        FakeRegistryStore registry = new();
        FakeShortcutWriter shortcuts = new();
        bool launched = false;

        SetupEnvironment env = new()
        {
            DefaultInstallDirectory = installDir,
            StartMenuProgramsDirectory = startMenuDir,
            DesktopDirectory = desktopDir,
            UserDataDirectory = userDataDir,
            AppVersion = "3.0.0",
            OpenPayloadStream = () => new MemoryStream(payloadBytes, writable: false),
            GetSelfExecutablePath = () => selfSetupExe,
            StopRunningApp = _ => true,
            ScheduleSelfDelete = _ => { },
            LaunchExecutable = (_, _) => launched = true,
        };

        InstallEngine engine = new(env, registry, shortcuts);

        InstallResult installResult = await engine.InstallAsync(new InstallRequest(
            installDir,
            CreateDesktopShortcut: true,
            StartWithWindows: true,
            LaunchAfterInstall: true));

        Assert.True(installResult.Succeeded, installResult.Message);
        Assert.True(launched);
        Assert.Equal(payloadBytes, await File.ReadAllBytesAsync(Path.Combine(installDir, InstallEngine.ExecutableFileName)));
        Assert.True(File.Exists(Path.Combine(installDir, InstallEngine.UninstallerFileName)));
        Assert.True(shortcuts.Shortcuts.ContainsKey(Path.Combine(startMenuDir, "DeskDot.lnk")));
        Assert.True(shortcuts.Shortcuts.ContainsKey(Path.Combine(startMenuDir, "Uninstall DeskDot.lnk")));
        Assert.True(shortcuts.Shortcuts.ContainsKey(Path.Combine(desktopDir, "DeskDot.lnk")));

        string targetExe = Path.Combine(installDir, InstallEngine.ExecutableFileName);
        Assert.Equal($"\"{targetExe}\"", registry.GetStringValue(env.StartupRunSubKey, env.StartupValueName));
        Assert.Equal("DeskDot", registry.GetStringValue(env.UninstallSubKey, "DisplayName"));
        Assert.Equal(installDir, registry.GetStringValue(env.UninstallSubKey, "InstallLocation"));

        ExistingInstallInfo detected = engine.DetectExistingInstall();
        Assert.True(detected.IsInstalled);
        Assert.True(detected.IsStartupEnabled);
        Assert.Equal("3.0.0", detected.InstalledVersion);

        // Uninstall keeping user data first.
        InstallResult uninstallKeepData = await engine.UninstallAsync(new UninstallRequest(installDir, PurgeUserData: false));
        Assert.True(uninstallKeepData.Succeeded, uninstallKeepData.Message);
        Assert.False(File.Exists(targetExe));
        Assert.Null(registry.GetStringValue(env.StartupRunSubKey, env.StartupValueName));
        Assert.Null(registry.GetStringValue(env.UninstallSubKey, "DisplayName"));
        Assert.False(Directory.Exists(startMenuDir));
        Assert.False(File.Exists(Path.Combine(desktopDir, "DeskDot.lnk")));
        Assert.True(Directory.Exists(userDataDir));

        // Re-install and uninstall with PurgeUserData = true.
        InstallResult reinstallResult = await engine.InstallAsync(new InstallRequest(installDir, false, false, false));
        Assert.True(reinstallResult.Succeeded, reinstallResult.Message);

        InstallResult uninstallPurge = await engine.UninstallAsync(new UninstallRequest(installDir, PurgeUserData: true));
        Assert.True(uninstallPurge.Succeeded, uninstallPurge.Message);
        Assert.False(Directory.Exists(userDataDir));
    }

    [Fact]
    public async Task Install_DriveRoot_IsRejected()
    {
        SetupEnvironment env = new()
        {
            OpenPayloadStream = () => new MemoryStream([1, 2, 3]),
            StopRunningApp = _ => true,
        };
        InstallEngine engine = new(env, new FakeRegistryStore(), new FakeShortcutWriter());

        InstallResult result = await engine.InstallAsync(new InstallRequest(@"C:\", false, false, false));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public void ShellLinkHelper_CreatesAndReadsShortcutTarget()
    {
        Directory.CreateDirectory(_tempRoot);
        string dummyExe = Path.Combine(_tempRoot, "DeskDot.exe");
        string lnkPath = Path.Combine(_tempRoot, "DeskDot.lnk");
        File.WriteAllText(dummyExe, string.Empty);

        ShellLinkHelper helper = new();
        helper.CreateShortcut(new ShortcutSpec(
            lnkPath,
            dummyExe,
            _tempRoot,
            "--show",
            "DeskDot shortcut test",
            dummyExe));

        Assert.True(File.Exists(lnkPath));
        Assert.True(helper.TryReadShortcutTarget(lnkPath, out string? readTarget));
        Assert.Equal(Path.GetFullPath(dummyExe), Path.GetFullPath(readTarget!), ignoreCase: true);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private sealed class FakeRegistryStore : ISetupRegistryStore
    {
        private readonly Dictionary<string, Dictionary<string, object>> _keys = new(StringComparer.OrdinalIgnoreCase);

        public string? GetStringValue(string subKeyPath, string valueName)
        {
            if (_keys.TryGetValue(subKeyPath, out Dictionary<string, object>? values) &&
                values.TryGetValue(valueName, out object? raw))
            {
                return raw as string;
            }

            return null;
        }

        public void SetStringValue(string subKeyPath, string valueName, string value)
        {
            GetOrCreate(subKeyPath)[valueName] = value;
        }

        public void SetDwordValue(string subKeyPath, string valueName, int value)
        {
            GetOrCreate(subKeyPath)[valueName] = value;
        }

        public void DeleteValue(string subKeyPath, string valueName)
        {
            if (_keys.TryGetValue(subKeyPath, out Dictionary<string, object>? values))
            {
                values.Remove(valueName);
            }
        }

        public void DeleteKeyTree(string subKeyPath)
        {
            _keys.Remove(subKeyPath);
        }

        private Dictionary<string, object> GetOrCreate(string subKeyPath)
        {
            if (!_keys.TryGetValue(subKeyPath, out Dictionary<string, object>? values))
            {
                values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                _keys[subKeyPath] = values;
            }

            return values;
        }
    }

    private sealed class FakeShortcutWriter : IShortcutWriter
    {
        public Dictionary<string, ShortcutSpec> Shortcuts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void CreateShortcut(ShortcutSpec spec)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(spec.ShortcutPath)!);
            File.WriteAllText(spec.ShortcutPath, spec.TargetPath);
            Shortcuts[spec.ShortcutPath] = spec;
        }

        public bool TryReadShortcutTarget(string shortcutPath, out string? targetPath)
        {
            if (Shortcuts.TryGetValue(shortcutPath, out ShortcutSpec? spec))
            {
                targetPath = spec.TargetPath;
                return true;
            }

            targetPath = null;
            return false;
        }
    }
}
