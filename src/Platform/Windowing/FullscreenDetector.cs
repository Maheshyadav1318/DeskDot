using System;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Windowing;

public sealed record FullscreenQueryResult(
    bool IsFullscreenOrBusy,
    QueryUserNotificationState State,
    int HResult);

public static class FullscreenDetector
{
    public static FullscreenQueryResult Query()
    {
        int hr = Shell32.SHQueryUserNotificationState(out QueryUserNotificationState state);
        if (hr != 0)
        {
            return new FullscreenQueryResult(
                IsFullscreenOrBusy: false,
                State: QueryUserNotificationState.NotPresent,
                HResult: hr);
        }

        if (state is QueryUserNotificationState.RunningD3DFullScreen or QueryUserNotificationState.PresentationMode)
        {
            return new FullscreenQueryResult(true, state, hr);
        }

        if (state == QueryUserNotificationState.Busy)
        {
            bool confirmedFullscreen = IsForegroundWindowCoveringMonitor();
            return new FullscreenQueryResult(confirmedFullscreen, state, hr);
        }

        return new FullscreenQueryResult(false, state, hr);
    }

    private static unsafe bool IsForegroundWindowCoveringMonitor()
    {
        nint fg = User32.GetForegroundWindow();
        if (fg == nint.Zero)
        {
            return false;
        }

        char[] classBuffer = new char[128];
        int len = User32.GetClassNameW(fg, classBuffer, classBuffer.Length);
        if (len > 0)
        {
            string className = new(classBuffer, 0, len);
            if (string.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(className, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(className, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!User32.GetWindowRect(fg, out Win32Rect fgRect))
        {
            return false;
        }

        nint hMonitor = User32.MonitorFromWindow(fg, User32.MonitorDefaultToNearest);
        if (hMonitor == nint.Zero)
        {
            return false;
        }

        Win32MonitorInfoEx info = default;
        info.cbSize = (uint)sizeof(Win32MonitorInfoEx);
        if (!User32.GetMonitorInfoW(hMonitor, ref info))
        {
            return false;
        }

        return fgRect.Left <= info.rcMonitor.Left &&
               fgRect.Top <= info.rcMonitor.Top &&
               fgRect.Right >= info.rcMonitor.Right &&
               fgRect.Bottom >= info.rcMonitor.Bottom;
    }
}
