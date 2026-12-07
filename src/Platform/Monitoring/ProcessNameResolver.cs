using System;
using System.IO;
using System.Runtime.InteropServices;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Monitoring;

public static class ProcessNameResolver
{
    private const int ErrorAccessDenied = 5;

    public static unsafe string? ResolveProcessStem(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return null;
        }

        _ = User32.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return null;
        }

        nint hProcess = Kernel32.OpenProcess(Kernel32.ProcessQueryLimitedInformation, false, pid);
        if (hProcess == nint.Zero)
        {
            int err = Marshal.GetLastPInvokeError();
            return err == ErrorAccessDenied ? "Protected System App" : null;
        }

        try
        {
            char* buffer = stackalloc char[512];
            uint size = 512;
            if (!Kernel32.QueryFullProcessImageNameW(hProcess, 0, buffer, ref size) || size == 0)
            {
                return null;
            }

            ReadOnlySpan<char> fullPath = new(buffer, (int)size);
            ReadOnlySpan<char> fileName = Path.GetFileNameWithoutExtension(fullPath);
            return fileName.IsEmpty ? null : new string(fileName);
        }
        finally
        {
            Kernel32.CloseHandle(hProcess);
        }
    }
}
