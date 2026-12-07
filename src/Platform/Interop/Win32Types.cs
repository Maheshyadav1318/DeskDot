using System.Runtime.InteropServices;

namespace DeskDot.Platform.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct Win32Rect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Win32Point
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Win32FileTime
{
    public uint dwLowDateTime;
    public uint dwHighDateTime;

    public readonly ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Win32MemoryStatusEx
{
    public uint dwLength;
    public uint dwMemoryLoad;
    public ulong ullTotalPhys;
    public ulong ullAvailPhys;
    public ulong ullTotalPageFile;
    public ulong ullAvailPageFile;
    public ulong ullTotalVirtual;
    public ulong ullAvailVirtual;
    public ulong ullAvailExtendedVirtual;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Win32SystemPowerStatus
{
    public byte ACLineStatus;
    public byte BatteryFlag;
    public byte BatteryLifePercent;
    public byte SystemStatusFlag;
    public uint BatteryLifeTime;
    public uint BatteryFullLifeTime;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Win32Msg
{
    public nint hwnd;
    public uint message;
    public nint wParam;
    public nint lParam;
    public uint time;
    public Win32Point pt;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Win32WndClassExW
{
    public uint cbSize;
    public uint style;
    public nint lpfnWndProc;
    public int cbClsExtra;
    public int cbWndExtra;
    public nint hInstance;
    public nint hIcon;
    public nint hCursor;
    public nint hbrBackground;
    public char* lpszMenuName;
    public char* lpszClassName;
    public nint hIconSm;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal unsafe struct Win32MonitorInfoEx
{
    public const int CchDeviceName = 32;

    public uint cbSize;
    public Win32Rect rcMonitor;
    public Win32Rect rcWork;
    public uint dwFlags;
    public fixed char szDevice[CchDeviceName];

    public readonly string GetDeviceName()
    {
        fixed (char* ptr = szDevice)
        {
            return new string(ptr);
        }
    }
}

public enum QueryUserNotificationState
{
    NotPresent = 1,
    Busy = 2,
    RunningD3DFullScreen = 3,
    PresentationMode = 4,
    AcceptsNotifications = 5,
    QuietTime = 6,
    App = 7,
}

internal enum MonitorDpiType
{
    EffectiveDpi = 0,
    AngularDpi = 1,
    RawDpi = 2,
}
