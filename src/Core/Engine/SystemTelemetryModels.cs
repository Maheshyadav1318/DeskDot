using System;
using System.Collections.Generic;

namespace DeskDot.Core.Engine;

public sealed record MetricReading<T>(
    T? Value,
    bool IsAvailable,
    string? UnavailableReason)
{
    public static MetricReading<T> Available(T value) => new(value, IsAvailable: true, UnavailableReason: null);

    public static MetricReading<T> Unavailable(string reason) => new(
        Value: default,
        IsAvailable: false,
        UnavailableReason: string.IsNullOrWhiteSpace(reason) ? "Unavailable" : reason);
}

public readonly record struct CpuTimesSample(ulong Idle, ulong Kernel, ulong User);

public static class CpuDeltaCalculator
{
    public static double? ComputeUsagePercent(CpuTimesSample previous, CpuTimesSample current)
    {
        if (current.Kernel < previous.Kernel ||
            current.User < previous.User ||
            current.Idle < previous.Idle)
        {
            return null;
        }

        ulong kernelDelta = current.Kernel - previous.Kernel;
        ulong userDelta = current.User - previous.User;
        ulong idleDelta = current.Idle - previous.Idle;
        ulong totalSystem = kernelDelta + userDelta;

        if (totalSystem == 0)
        {
            return null;
        }

        ulong busy = totalSystem >= idleDelta ? totalSystem - idleDelta : 0;
        double percent = (busy * 100.0) / totalSystem;
        return Math.Clamp(percent, 0.0, 100.0);
    }
}

public sealed record MemorySnapshot(
    double UsedPercent,
    double UsedGb,
    double TotalGb);

public sealed record DriveSpaceInfo(
    string Name,
    string? VolumeLabel,
    double FreeGb,
    double TotalGb,
    double UsedPercent);

public sealed record DiskSnapshot(
    MetricReading<double> ActivityPercent,
    IReadOnlyList<DriveSpaceInfo> Drives);

public sealed record NetworkSnapshot(
    bool IsOnline,
    string? ActiveAdapterName,
    double DownloadBytesPerSec,
    double UploadBytesPerSec,
    string? UnavailableReason);

public sealed record BatterySnapshot(
    bool HasBattery,
    int? Percent,
    bool IsCharging,
    bool IsOnAcPower,
    TimeSpan? RemainingTime,
    string StatusText);

public sealed record SystemSnapshot(
    DateTimeOffset CapturedAtUtc,
    MetricReading<double> CpuPercent,
    MetricReading<MemorySnapshot> Memory,
    DiskSnapshot Disk,
    NetworkSnapshot Network,
    MetricReading<BatterySnapshot> Battery,
    TimeSpan SystemUptime,
    IReadOnlyList<double> CpuHistory,
    IReadOnlyList<double> RamHistory,
    IReadOnlyList<double> DiskHistory,
    IReadOnlyList<double> NetworkHistory);
