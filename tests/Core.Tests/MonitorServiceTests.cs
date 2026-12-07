using System.Collections.Generic;
using DeskDot.Core.Windowing;
using DeskDot.Platform.Windowing;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class MonitorServiceTests
{
    [Fact]
    public void GetMonitors_ReturnsAtLeastOneValidMonitor()
    {
        MonitorService service = new();
        IReadOnlyList<DisplayMonitorDescriptor> monitors = service.GetMonitors();

        Assert.NotEmpty(monitors);
        foreach (DisplayMonitorDescriptor monitor in monitors)
        {
            Assert.False(string.IsNullOrWhiteSpace(monitor.DeviceName));
            Assert.True(monitor.Bounds.Width > 0);
            Assert.True(monitor.Bounds.Height > 0);
            Assert.True(monitor.DpiX >= 96);
        }

        DisplayMonitorDescriptor? selected = service.SelectTargetMonitor(null);
        Assert.NotNull(selected);
    }
}
