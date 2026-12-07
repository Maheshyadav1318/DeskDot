using DeskDot.Core.Engine;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class CpuDeltaCalculatorTests
{
    [Fact]
    public void ComputeUsagePercent_ComputesAccurateBusyOverTotalSystem()
    {
        // GetSystemTimes Kernel includes Idle.
        CpuTimesSample prev = new(Idle: 1000, Kernel: 2000, User: 500);
        CpuTimesSample curr = new(Idle: 1500, Kernel: 2800, User: 700);
        // kernelDelta=800, userDelta=200 => total=1000, idleDelta=500 => busy=500 => 50%

        double? usage = CpuDeltaCalculator.ComputeUsagePercent(prev, curr);

        Assert.NotNull(usage);
        Assert.Equal(50.0, usage.Value, precision: 4);
    }

    [Fact]
    public void ComputeUsagePercent_AllIdle_ReturnsZeroPercent()
    {
        CpuTimesSample prev = new(Idle: 1000, Kernel: 2000, User: 500);
        CpuTimesSample curr = new(Idle: 2000, Kernel: 3000, User: 500);

        double? usage = CpuDeltaCalculator.ComputeUsagePercent(prev, curr);

        Assert.NotNull(usage);
        Assert.Equal(0.0, usage.Value, precision: 4);
    }

    [Fact]
    public void ComputeUsagePercent_ZeroDeltaOrCounterRegression_ReturnsNull()
    {
        CpuTimesSample same = new(Idle: 100, Kernel: 200, User: 50);
        Assert.Null(CpuDeltaCalculator.ComputeUsagePercent(same, same));

        CpuTimesSample earlier = new(Idle: 50, Kernel: 200, User: 50);
        Assert.Null(CpuDeltaCalculator.ComputeUsagePercent(same, earlier));
    }
}
