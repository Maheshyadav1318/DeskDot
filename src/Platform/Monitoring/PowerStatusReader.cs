using System;
using System.Runtime.InteropServices;
using DeskDot.Core.Engine;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Monitoring;

public static class PowerStatusReader
{
    private const byte BatteryFlagCharging = 8;
    private const byte BatteryFlagNoSystemBattery = 128;

    public static MetricReading<BatterySnapshot> ReadBatterySnapshot()
    {
        if (!Kernel32.GetSystemPowerStatus(out Win32SystemPowerStatus status))
        {
            int error = Marshal.GetLastPInvokeError();
            return MetricReading<BatterySnapshot>.Unavailable($"GetSystemPowerStatus error {error}");
        }

        bool noBattery = (status.BatteryFlag & BatteryFlagNoSystemBattery) != 0;
        bool isOnAc = status.ACLineStatus == 1;

        if (noBattery)
        {
            BatterySnapshot desktopSnapshot = new(
                HasBattery: false,
                Percent: null,
                IsCharging: false,
                IsOnAcPower: isOnAc,
                RemainingTime: null,
                StatusText: isOnAc ? "AC Power (No battery)" : "No battery detected");
            return MetricReading<BatterySnapshot>.Available(desktopSnapshot);
        }

        int? percent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : null;
        bool isCharging = (status.BatteryFlag & BatteryFlagCharging) != 0;
        TimeSpan? remaining = status.BatteryLifeTime != uint.MaxValue
            ? TimeSpan.FromSeconds(status.BatteryLifeTime)
            : null;

        string pctText = percent.HasValue ? $"{percent.Value}%" : "Unknown %";
        string stateText;
        if (isCharging)
        {
            stateText = $"{pctText} · Charging";
        }
        else if (isOnAc)
        {
            stateText = $"{pctText} · Plugged in";
        }
        else if (remaining.HasValue && remaining.Value.TotalMinutes >= 1)
        {
            stateText = remaining.Value.TotalHours >= 1
                ? $"{pctText} · {(int)remaining.Value.TotalHours}h {remaining.Value.Minutes}m left"
                : $"{pctText} · {remaining.Value.Minutes}m left";
        }
        else
        {
            stateText = $"{pctText} · On battery";
        }

        BatterySnapshot snapshot = new(
            HasBattery: true,
            Percent: percent,
            IsCharging: isCharging,
            IsOnAcPower: isOnAc,
            RemainingTime: remaining,
            StatusText: stateText);

        return MetricReading<BatterySnapshot>.Available(snapshot);
    }
}
