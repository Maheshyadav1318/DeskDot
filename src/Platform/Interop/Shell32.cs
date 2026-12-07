using System;
using System.Runtime.InteropServices;

namespace DeskDot.Platform.Interop;

internal static unsafe partial class Shell32
{
    public static readonly Guid FolderIdScreenshots = new("B7BEDE81-DF94-4682-A7D8-57A52620B86F");

    [LibraryImport("shell32.dll")]
    public static partial int SHQueryUserNotificationState(out QueryUserNotificationState pquns);

    [LibraryImport("shell32.dll")]
    public static partial uint DragQueryFileW(nint hDrop, uint iFile, char* lpszFile, uint cch);

    [LibraryImport("shell32.dll")]
    public static partial int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, nint hToken, out nint ppszPath);
}
