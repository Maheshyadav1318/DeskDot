using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using DeskDot.Core.Engine;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Monitoring;

public sealed class SystemMetricsSampler : ISystemMetricsSampler, IDisposable
{
    private CpuTimesSample? _previousCpu;
    private PerformanceCounter? _diskIdleCounter;
    private bool _diskCounterWarmedUp;
    private DateTimeOffset _lastDiskCounterRetryUtc = DateTimeOffset.MinValue;
    private string? _diskUnavailableReason;

    private string? _lastNetworkAdapterId;
    private long _lastBytesReceived;
    private long _lastBytesSent;
    private long _lastNetworkTimestamp;
    private IReadOnlyList<DriveSpaceInfo> _cachedDrives = [];
    private DateTimeOffset _lastDrivesScanUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    public SystemMetricsSampler()
    {
        TryCaptureCpuSample(out _previousCpu);
    }

    public void ResetBaselines()
    {
        TryCaptureCpuSample(out _previousCpu);
        _lastNetworkAdapterId = null;
        _lastNetworkTimestamp = 0;
        _diskCounterWarmedUp = false;
    }

    public SystemSnapshot Sample(
        bool isOnline,
        RingBuffer<double> cpuHistory,
        RingBuffer<double> ramHistory,
        RingBuffer<double> diskHistory,
        RingBuffer<double> networkHistory)
    {
        ArgumentNullException.ThrowIfNull(cpuHistory);
        ArgumentNullException.ThrowIfNull(ramHistory);
        ArgumentNullException.ThrowIfNull(diskHistory);
        ArgumentNullException.ThrowIfNull(networkHistory);

        MetricReading<double> cpu = SampleCpu();
        if (cpu.IsAvailable)
        {
            cpuHistory.Add(cpu.Value);
        }

        MetricReading<MemorySnapshot> ram = SampleMemory();
        if (ram.IsAvailable && ram.Value is { } memVal)
        {
            ramHistory.Add(memVal.UsedPercent);
        }

        DiskSnapshot disk = SampleDisk();
        if (disk.ActivityPercent.IsAvailable)
        {
            diskHistory.Add(disk.ActivityPercent.Value);
        }

        NetworkSnapshot network = SampleNetwork(isOnline);
        if (network.IsOnline && string.IsNullOrEmpty(network.UnavailableReason))
        {
            double totalKbPerSec = (network.DownloadBytesPerSec + network.UploadBytesPerSec) / 1024.0;
            networkHistory.Add(totalKbPerSec);
        }

        MetricReading<BatterySnapshot> battery = PowerStatusReader.ReadBatterySnapshot();
        TimeSpan uptime = TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64));

        return new SystemSnapshot(
            CapturedAtUtc: DateTimeOffset.UtcNow,
            CpuPercent: cpu,
            Memory: ram,
            Disk: disk,
            Network: network,
            Battery: battery,
            SystemUptime: uptime,
            CpuHistory: cpuHistory.ToArray(),
            RamHistory: ramHistory.ToArray(),
            DiskHistory: diskHistory.ToArray(),
            NetworkHistory: networkHistory.ToArray());
    }

    private MetricReading<double> SampleCpu()
    {
        if (!TryCaptureCpuSample(out CpuTimesSample? current) || !current.HasValue)
        {
            int err = Marshal.GetLastPInvokeError();
            return MetricReading<double>.Unavailable($"GetSystemTimes error {err}");
        }

        if (!_previousCpu.HasValue)
        {
            _previousCpu = current;
            return MetricReading<double>.Unavailable("Warming up CPU baseline");
        }

        double? percent = CpuDeltaCalculator.ComputeUsagePercent(_previousCpu.Value, current.Value);
        _previousCpu = current;

        return percent.HasValue
            ? MetricReading<double>.Available(percent.Value)
            : MetricReading<double>.Unavailable("Waiting for valid CPU delta");
    }

    private static bool TryCaptureCpuSample(out CpuTimesSample? sample)
    {
        if (!Kernel32.GetSystemTimes(out Win32FileTime idle, out Win32FileTime kernel, out Win32FileTime user))
        {
            sample = null;
            return false;
        }

        sample = new CpuTimesSample(idle.ToUInt64(), kernel.ToUInt64(), user.ToUInt64());
        return true;
    }

    private static unsafe MetricReading<MemorySnapshot> SampleMemory()
    {
        Win32MemoryStatusEx status = default;
        status.dwLength = (uint)sizeof(Win32MemoryStatusEx);
        if (!Kernel32.GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
        {
            int err = Marshal.GetLastPInvokeError();
            return MetricReading<MemorySnapshot>.Unavailable($"GlobalMemoryStatusEx error {err}");
        }

        const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
        double totalGb = status.ullTotalPhys / bytesPerGb;
        ulong usedBytes = status.ullTotalPhys >= status.ullAvailPhys
            ? status.ullTotalPhys - status.ullAvailPhys
            : 0;
        double usedGb = usedBytes / bytesPerGb;
        double usedPercent = Math.Clamp((usedBytes * 100.0) / status.ullTotalPhys, 0.0, 100.0);

        return MetricReading<MemorySnapshot>.Available(new MemorySnapshot(usedPercent, usedGb, totalGb));
    }

    private DiskSnapshot SampleDisk()
    {
        MetricReading<double> activity = SampleDiskActivity();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (_cachedDrives.Count == 0 || (now - _lastDrivesScanUtc) >= TimeSpan.FromSeconds(15))
        {
            _cachedDrives = ReadDrives();
            _lastDrivesScanUtc = now;
        }

        return new DiskSnapshot(activity, _cachedDrives);
    }

    private MetricReading<double> SampleDiskActivity()
    {
        if (_diskIdleCounter is null)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            if ((now - _lastDiskCounterRetryUtc) < TimeSpan.FromSeconds(60))
            {
                return MetricReading<double>.Unavailable(_diskUnavailableReason ?? "Performance counter unavailable");
            }

            _lastDiskCounterRetryUtc = now;
            try
            {
                _diskIdleCounter = new PerformanceCounter("PhysicalDisk", "% Idle Time", "_Total", readOnly: true);
                _ = _diskIdleCounter.NextValue();
                _diskCounterWarmedUp = true;
                _diskUnavailableReason = null;
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                _diskIdleCounter?.Dispose();
                _diskIdleCounter = null;
                _diskCounterWarmedUp = false;
                _diskUnavailableReason = "PhysicalDisk counter disabled";
                return MetricReading<double>.Unavailable(_diskUnavailableReason);
            }
        }

        try
        {
            float idle = _diskIdleCounter.NextValue();
            if (!_diskCounterWarmedUp)
            {
                _diskCounterWarmedUp = true;
                return MetricReading<double>.Unavailable("Warming up disk counter");
            }

            double active = Math.Clamp(100.0 - idle, 0.0, 100.0);
            return MetricReading<double>.Available(active);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            _diskIdleCounter.Dispose();
            _diskIdleCounter = null;
            _diskCounterWarmedUp = false;
            _diskUnavailableReason = "PhysicalDisk counter error";
            return MetricReading<double>.Unavailable(_diskUnavailableReason);
        }
    }

    private static IReadOnlyList<DriveSpaceInfo> ReadDrives()
    {
        List<DriveSpaceInfo> results = [];
        try
        {
            const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.TotalSize <= 0)
                    {
                        continue;
                    }

                    double totalGb = drive.TotalSize / bytesPerGb;
                    double freeGb = drive.AvailableFreeSpace / bytesPerGb;
                    double usedPct = Math.Clamp(((drive.TotalSize - drive.AvailableFreeSpace) * 100.0) / drive.TotalSize, 0.0, 100.0);

                    results.Add(new DriveSpaceInfo(
                        drive.Name.TrimEnd('\\'),
                        drive.VolumeLabel,
                        freeGb,
                        totalGb,
                        usedPct));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip temporarily inaccessible drive.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Return whatever drives were enumerated cleanly.
        }

        return results;
    }

    private NetworkSnapshot SampleNetwork(bool isOnline)
    {
        if (!isOnline)
        {
            _lastNetworkAdapterId = null;
            _lastNetworkTimestamp = 0;
            return new NetworkSnapshot(
                IsOnline: false,
                ActiveAdapterName: null,
                DownloadBytesPerSec: 0,
                UploadBytesPerSec: 0,
                UnavailableReason: "Offline");
        }

        try
        {
            NetworkInterface? active = SelectActiveInterface();
            if (active is null)
            {
                _lastNetworkAdapterId = null;
                _lastNetworkTimestamp = 0;
                return new NetworkSnapshot(
                    IsOnline: false,
                    ActiveAdapterName: null,
                    DownloadBytesPerSec: 0,
                    UploadBytesPerSec: 0,
                    UnavailableReason: "No active network adapter");
            }

            IPv4InterfaceStatistics stats = active.GetIPv4Statistics();
            long nowTs = Stopwatch.GetTimestamp();
            long rx = stats.BytesReceived;
            long tx = stats.BytesSent;

            double dlPerSec = 0;
            double ulPerSec = 0;

            if (string.Equals(_lastNetworkAdapterId, active.Id, StringComparison.Ordinal) &&
                _lastNetworkTimestamp != 0 &&
                rx >= _lastBytesReceived &&
                tx >= _lastBytesSent)
            {
                double elapsedSec = Stopwatch.GetElapsedTime(_lastNetworkTimestamp, nowTs).TotalSeconds;
                if (elapsedSec > 0.05)
                {
                    dlPerSec = (rx - _lastBytesReceived) / elapsedSec;
                    ulPerSec = (tx - _lastBytesSent) / elapsedSec;
                }
            }

            _lastNetworkAdapterId = active.Id;
            _lastBytesReceived = rx;
            _lastBytesSent = tx;
            _lastNetworkTimestamp = nowTs;

            return new NetworkSnapshot(
                IsOnline: true,
                ActiveAdapterName: active.Name,
                DownloadBytesPerSec: dlPerSec,
                UploadBytesPerSec: ulPerSec,
                UnavailableReason: null);
        }
        catch (NetworkInformationException ex)
        {
            return new NetworkSnapshot(
                IsOnline: isOnline,
                ActiveAdapterName: null,
                DownloadBytesPerSec: 0,
                UploadBytesPerSec: 0,
                UnavailableReason: ex.Message);
        }
    }

    private static NetworkInterface? SelectActiveInterface()
    {
        NetworkInterface? best = null;
        long bestTraffic = -1;

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            if (!nic.Supports(NetworkInterfaceComponent.IPv4))
            {
                continue;
            }

            IPInterfaceProperties ipProps = nic.GetIPProperties();
            if (ipProps.GatewayAddresses.Count == 0)
            {
                continue;
            }

            IPv4InterfaceStatistics stats = nic.GetIPv4Statistics();
            long total = stats.BytesReceived + stats.BytesSent;
            if (best is null || total > bestTraffic)
            {
                best = nic;
                bestTraffic = total;
            }
        }

        if (best is not null)
        {
            return best;
        }

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus == OperationalStatus.Up &&
                nic.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel &&
                nic.Supports(NetworkInterfaceComponent.IPv4))
            {
                return nic;
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _diskIdleCounter?.Dispose();
        _diskIdleCounter = null;
    }
}
