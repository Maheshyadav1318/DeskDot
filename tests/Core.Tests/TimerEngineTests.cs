using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using DeskDot.Core.Engine;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class TimerEngineTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.TimerTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CreateAndRestart_PreservesRemainingTimeViaAbsoluteUtcEndTime()
    {
        DateTimeOffset t0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        long freq = Stopwatch.Frequency;
        long ts = 100 * freq;

        AppPaths paths = new(_tempRoot);
        Guid createdId;

        using (TimerEngine engine = new(paths, () => t0, () => ts))
        {
            await engine.InitializeAsync();
            ActiveTimerState timer = await engine.CreateAndStartAsync("Focus", TimerKind.Focus, TimeSpan.FromMinutes(25));
            createdId = timer.Id;
            Assert.Equal(t0.AddMinutes(25), timer.TargetEndUtc);
        }

        // Simulate restart 10 minutes later.
        DateTimeOffset tAfterRestart = t0.AddMinutes(10);
        long tsRestart = 500 * freq;
        using (TimerEngine restarted = new(paths, () => tAfterRestart, () => tsRestart))
        {
            await restarted.InitializeAsync();
            ActiveTimerState? restored = restarted.GetPrimaryRunningTimer();
            Assert.NotNull(restored);
            Assert.Equal(createdId, restored.Id);
            Assert.True(restored.IsRunning);

            TimeSpan remaining = restored.GetRemaining(tsRestart);
            Assert.InRange(remaining.TotalMinutes, 14.99, 15.01);
        }
    }

    [Fact]
    public async Task RestartAfterExpiry_FiresTimerCompletedAndResets()
    {
        DateTimeOffset t0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        long freq = Stopwatch.Frequency;
        long ts = 10 * freq;
        AppPaths paths = new(_tempRoot);

        using (TimerEngine engine = new(paths, () => t0, () => ts))
        {
            await engine.InitializeAsync();
            await engine.CreateAndStartAsync("Tea", TimerKind.Countdown, TimeSpan.FromMinutes(5));
        }

        DateTimeOffset tExpired = t0.AddMinutes(6);
        using TimerEngine restarted = new(paths, () => tExpired, () => ts);
        ActiveTimerState? completedTimer = null;
        restarted.TimerCompleted += (_, timer) => completedTimer = timer;

        await restarted.InitializeAsync();

        Assert.NotNull(completedTimer);
        Assert.Equal("Tea", completedTimer.Label);
        Assert.False(completedTimer.IsRunning);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
