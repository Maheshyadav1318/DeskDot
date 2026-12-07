using System.Threading;
using DeskDot.Core.Engine;
using DeskDot.Platform.Monitoring;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class SystemMetricsSamplerTests
{
    [Fact]
    public void Sample_ProducesLiveCpuMemoryDrivesAndBatteryWithoutThrowing()
    {
        using SystemMetricsSampler sampler = new();
        RingBuffer<double> cpu = new(60);
        RingBuffer<double> ram = new(60);
        RingBuffer<double> disk = new(60);
        RingBuffer<double> net = new(60);

        // Wait briefly so GetSystemTimes yields a non-zero system delta.
        Thread.Sleep(150);
        SystemSnapshot snap = sampler.Sample(isOnline: true, cpu, ram, disk, net);

        Assert.True(snap.CpuPercent.IsAvailable, snap.CpuPercent.UnavailableReason);
        Assert.InRange(snap.CpuPercent.Value, 0.0, 100.0);

        Assert.True(snap.Memory.IsAvailable, snap.Memory.UnavailableReason);
        Assert.NotNull(snap.Memory.Value);
        Assert.True(snap.Memory.Value.TotalGb > 0);
        Assert.InRange(snap.Memory.Value.UsedPercent, 0.1, 100.0);

        Assert.NotEmpty(snap.Disk.Drives);
        Assert.True(snap.Battery.IsAvailable);
        Assert.NotNull(snap.Battery.Value);
        Assert.True(snap.SystemUptime.TotalSeconds > 0);
    }
}
