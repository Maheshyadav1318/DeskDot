using System.Runtime.InteropServices;

namespace DeskDot.Platform.Interop;

internal static partial class Shcore
{
    [LibraryImport("shcore.dll")]
    public static partial int GetDpiForMonitor(
        nint hmonitor,
        MonitorDpiType dpiType,
        out uint dpiX,
        out uint dpiY);
}
