using System.Threading.Tasks;
using DeskDot.Platform.Devices;
using DeskDot.Platform.Input;
using DeskDot.Platform.Media;
using DeskDot.Platform.Monitoring;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class PlatformMonitorsSmokeTests
{
    [Fact]
    public void ClipboardMonitorService_StartsAndStopsMessageOnlyWindowCleanly()
    {
        string status = string.Empty;
        using ClipboardMonitorService monitor = new(["keepass", "bitwarden"]);
        monitor.ListenerStatusChanged += (_, msg) => status = msg;

        monitor.Start();
        monitor.IsPaused = true;
        monitor.UpdateBlocklist(["keepass", "1password"]);

        Assert.False(string.IsNullOrWhiteSpace(status));
    }

    [Fact]
    public void DeviceAndScreenshotMonitors_StartAndDisposeCleanly()
    {
        using DeviceMonitorService devices = new();
        devices.Start();

        using ScreenshotWatcherService screenshots = new();
        screenshots.Start();

        using NetworkMonitorService network = new();
        _ = network.IsOnline;
    }

    [Fact]
    public async Task MediaSessionMonitor_InitializesWithoutThrowing()
    {
        await using MediaSessionMonitor media = new();
        await media.InitializeAsync();
        Assert.NotNull(media.Latest);
    }
}
