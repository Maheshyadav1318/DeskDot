using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DeskDot.Core.Windowing;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Windowing;

public sealed class MonitorService
{
    public unsafe IReadOnlyList<DisplayMonitorDescriptor> GetMonitors()
    {
        List<DisplayMonitorDescriptor> monitors = [];
        GCHandle handle = GCHandle.Alloc(monitors);
        try
        {
            User32.EnumDisplayMonitors(
                nint.Zero,
                nint.Zero,
                &OnMonitorEnumerated,
                GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        monitors.Sort(static (a, b) =>
        {
            int primaryOrder = b.IsPrimary.CompareTo(a.IsPrimary);
            return primaryOrder != 0
                ? primaryOrder
                : string.Compare(a.DeviceName, b.DeviceName, StringComparison.OrdinalIgnoreCase);
        });

        return monitors;
    }

    public DisplayMonitorDescriptor? SelectTargetMonitor(string? preferredDeviceName)
    {
        IReadOnlyList<DisplayMonitorDescriptor> monitors = GetMonitors();
        if (monitors.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(preferredDeviceName))
        {
            foreach (DisplayMonitorDescriptor monitor in monitors)
            {
                if (string.Equals(monitor.DeviceName, preferredDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return monitor;
                }
            }
        }

        foreach (DisplayMonitorDescriptor monitor in monitors)
        {
            if (monitor.IsPrimary)
            {
                return monitor;
            }
        }

        return monitors[0];
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe int OnMonitorEnumerated(nint hMonitor, nint hdcMonitor, Win32Rect* lprcMonitor, nint dwData)
    {
        GCHandle handle = GCHandle.FromIntPtr(dwData);
        if (handle.Target is not List<DisplayMonitorDescriptor> list)
        {
            return 1;
        }

        Win32MonitorInfoEx info = default;
        info.cbSize = (uint)sizeof(Win32MonitorInfoEx);
        if (!User32.GetMonitorInfoW(hMonitor, ref info))
        {
            return 1;
        }

        uint dpiX = 96;
        uint dpiY = 96;
        try
        {
            int hr = Shcore.GetDpiForMonitor(hMonitor, MonitorDpiType.EffectiveDpi, out uint x, out uint y);
            if (hr == 0 && x > 0 && y > 0)
            {
                dpiX = x;
                dpiY = y;
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Keep 96 DPI fallback if shcore API is unavailable.
        }
        catch (DllNotFoundException)
        {
            // Keep 96 DPI fallback if shcore.dll is unavailable.
        }

        list.Add(new DisplayMonitorDescriptor(
            DeviceName: info.GetDeviceName(),
            IsPrimary: (info.dwFlags & User32.MonitorInfoPrimary) != 0,
            Bounds: new PixelRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom),
            WorkArea: new PixelRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom),
            DpiX: dpiX,
            DpiY: dpiY));

        return 1;
    }
}
