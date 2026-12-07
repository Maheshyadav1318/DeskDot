using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DeskDot.Core.Engine;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class RealTimeCoordinatorTests
{
    private sealed class FakeSampler : ISystemMetricsSampler
    {
        public int SampleCalls { get; private set; }
        public int ResetCalls { get; private set; }

        public void ResetBaselines() => ResetCalls++;

        public SystemSnapshot Sample(
            bool isOnline,
            RingBuffer<double> cpuHistory,
            RingBuffer<double> ramHistory,
            RingBuffer<double> diskHistory,
            RingBuffer<double> networkHistory)
        {
            SampleCalls++;
            cpuHistory.Add(25);
            ramHistory.Add(50);
            diskHistory.Add(10);
            networkHistory.Add(100);

            return new SystemSnapshot(
                DateTimeOffset.UtcNow,
                MetricReading<double>.Available(25),
                MetricReading<MemorySnapshot>.Available(new MemorySnapshot(50, 8, 16)),
                new DiskSnapshot(MetricReading<double>.Available(10), new List<DriveSpaceInfo>()),
                new NetworkSnapshot(isOnline, "Eth", 1024, 512, null),
                MetricReading<BatterySnapshot>.Available(new BatterySnapshot(false, null, false, true, null, "AC")),
                TimeSpan.FromHours(1),
                cpuHistory.ToArray(),
                ramHistory.ToArray(),
                diskHistory.ToArray(),
                networkHistory.ToArray());
        }
    }

    [Fact]
    public async Task PollingPausedFlags_PauseAndResetBaselinesOnResume()
    {
        FakeSampler sampler = new();
        await using RealTimeCoordinator coordinator = new(sampler);

        Assert.False(coordinator.IsPollingPaused);

        coordinator.SetLocked(true);
        Assert.True(coordinator.IsPollingPaused);

        coordinator.SetLocked(false);
        Assert.False(coordinator.IsPollingPaused);
        Assert.True(sampler.ResetCalls >= 1);

        coordinator.SetVisible(false);
        Assert.True(coordinator.IsPollingPaused);

        coordinator.SetVisible(true);
        Assert.False(coordinator.IsPollingPaused);

        coordinator.SetMonitoringPaused(true);
        Assert.True(coordinator.IsPollingPaused);
    }

    [Fact]
    public void WeatherRefreshTracker_Governs15MinuteIntervalAndStaleMarkers()
    {
        WeatherRefreshTracker tracker = new();
        DateTimeOffset t0 = new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);

        Assert.True(tracker.ShouldRefreshOnExpand(t0, isOnline: true));
        Assert.False(tracker.ShouldRefreshOnExpand(t0, isOnline: false));

        tracker.RecordSuccess(t0, t0);
        Assert.False(tracker.ShouldRefreshOnExpand(t0.AddMinutes(5), isOnline: true));
        Assert.False(tracker.IsStale(t0.AddMinutes(5), isOnline: true));
        Assert.Equal("Updated 10:00", tracker.UpdatedLabel);

        Assert.True(tracker.ShouldRefreshScheduled(t0.AddMinutes(15), isOnline: true));
        Assert.True(tracker.IsStale(t0.AddMinutes(10), isOnline: false));
        Assert.True(tracker.IsStale(t0.AddMinutes(30), isOnline: true));
    }
}
