using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskDot.Core.Engine;

namespace DeskDot.Core.Modules;

public sealed record DriveUsageItem(string Name, string SummaryText, double UsedPercent);

public sealed partial class SystemMonitorModule : ObservableObject, IModule
{
    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 1;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private string _cpuText = "Sampling...";

    [ObservableProperty]
    private double _cpuNumericPercent;

    [ObservableProperty]
    private string _ramText = "Sampling...";

    [ObservableProperty]
    private string _ramDetailText = "Waiting for live sample";

    [ObservableProperty]
    private string _diskText = "Sampling...";

    [ObservableProperty]
    private string _networkSpeedText = "Sampling...";

    [ObservableProperty]
    private string _networkAdapterText = "Checking adapter...";

    [ObservableProperty]
    private string _batteryText = "Checking power...";

    [ObservableProperty]
    private string _uptimeText = "--";

    [ObservableProperty]
    private IReadOnlyList<double> _cpuHistory = [];

    [ObservableProperty]
    private IReadOnlyList<double> _ramHistory = [];

    [ObservableProperty]
    private IReadOnlyList<double> _diskHistory = [];

    [ObservableProperty]
    private IReadOnlyList<double> _networkHistory = [];

    [ObservableProperty]
    private IReadOnlyList<DriveUsageItem> _drives = [];

    public string Id => ModuleIds.System;

    public string DisplayName => "System";

    public string IconGlyph => "\uE950";

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task OnActivatedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public void ApplySnapshot(SystemSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // CPU
        if (snapshot.CpuPercent.IsAvailable)
        {
            double cpuVal = snapshot.CpuPercent.Value;
            CpuText = $"{cpuVal:F0}%";
            if (Math.Abs(CpuNumericPercent - cpuVal) >= 0.1)
            {
                CpuNumericPercent = cpuVal;
            }
        }
        else
        {
            CpuText = $"Unavailable ({snapshot.CpuPercent.UnavailableReason})";
        }

        // RAM
        if (snapshot.Memory.IsAvailable && snapshot.Memory.Value is { } mem)
        {
            RamText = $"{mem.UsedPercent:F0}%";
            RamDetailText = $"{mem.UsedGb:F1} / {mem.TotalGb:F1} GB";
        }
        else
        {
            RamText = "Unavailable";
            RamDetailText = snapshot.Memory.UnavailableReason ?? "Memory query failed";
        }

        // Disk
        DiskText = snapshot.Disk.ActivityPercent.IsAvailable
            ? $"{snapshot.Disk.ActivityPercent.Value:F0}%"
            : $"Unavailable ({snapshot.Disk.ActivityPercent.UnavailableReason})";

        List<DriveUsageItem> driveItems = [];
        foreach (DriveSpaceInfo drive in snapshot.Disk.Drives)
        {
            driveItems.Add(new DriveUsageItem(
                drive.Name,
                $"{drive.FreeGb:F0} GB free / {drive.TotalGb:F0} GB",
                drive.UsedPercent));
        }

        Drives = driveItems;

        // Network
        if (!snapshot.Network.IsOnline)
        {
            NetworkSpeedText = "Offline";
            NetworkAdapterText = snapshot.Network.UnavailableReason ?? "No active connection";
        }
        else if (!string.IsNullOrEmpty(snapshot.Network.UnavailableReason))
        {
            NetworkSpeedText = $"Unavailable ({snapshot.Network.UnavailableReason})";
            NetworkAdapterText = snapshot.Network.ActiveAdapterName ?? "No adapter";
        }
        else
        {
            string dl = FormatRate(snapshot.Network.DownloadBytesPerSec);
            string ul = FormatRate(snapshot.Network.UploadBytesPerSec);
            NetworkSpeedText = $"↓ {dl} · ↑ {ul}";
            NetworkAdapterText = snapshot.Network.ActiveAdapterName ?? "Connected";
        }

        // Battery
        BatteryText = snapshot.Battery.IsAvailable && snapshot.Battery.Value is { } bat
            ? bat.StatusText
            : $"Unavailable ({snapshot.Battery.UnavailableReason})";

        // Uptime
        TimeSpan up = snapshot.SystemUptime;
        UptimeText = up.TotalDays >= 1
            ? $"{(int)up.TotalDays}d {up.Hours}h {up.Minutes}m"
            : $"{up.Hours:D2}:{up.Minutes:D2}:{up.Seconds:D2}";

        // 60-sample sparkline series
        CpuHistory = snapshot.CpuHistory;
        RamHistory = snapshot.RamHistory;
        DiskHistory = snapshot.DiskHistory;
        NetworkHistory = snapshot.NetworkHistory;

        bool anyUnavailable = !snapshot.CpuPercent.IsAvailable || !snapshot.Memory.IsAvailable || !snapshot.Disk.ActivityPercent.IsAvailable;
        Availability = anyUnavailable ? ModuleAvailability.Degraded : ModuleAvailability.Available;
    }

    public static string FormatRate(double bytesPerSec)
    {
        if (bytesPerSec < 1024)
        {
            return $"{bytesPerSec:F0} B/s";
        }

        double kb = bytesPerSec / 1024.0;
        if (kb < 1024)
        {
            return $"{kb:F1} KB/s";
        }

        double mb = kb / 1024.0;
        return string.Create(CultureInfo.InvariantCulture, $"{mb:F2} MB/s");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
