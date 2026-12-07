using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskDot.Setup;

public interface IShortcutWriter
{
    void CreateShortcut(ShortcutSpec spec);

    bool TryReadShortcutTarget(string shortcutPath, out string? targetPath);
}

public sealed record ShortcutSpec(
    string ShortcutPath,
    string TargetPath,
    string WorkingDirectory,
    string Arguments,
    string Description,
    string IconPath);

public sealed class ShellLinkHelper : IShortcutWriter
{
    public void CreateShortcut(ShortcutSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ShortcutPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.TargetPath);

        string? parentDir = Path.GetDirectoryName(spec.ShortcutPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        object linkObj = new ShellLinkComObject();
        try
        {
            IShellLinkW shellLink = (IShellLinkW)linkObj;
            shellLink.SetPath(spec.TargetPath);

            if (!string.IsNullOrWhiteSpace(spec.WorkingDirectory))
            {
                shellLink.SetWorkingDirectory(spec.WorkingDirectory);
            }

            if (!string.IsNullOrEmpty(spec.Arguments))
            {
                shellLink.SetArguments(spec.Arguments);
            }

            if (!string.IsNullOrWhiteSpace(spec.Description))
            {
                shellLink.SetDescription(spec.Description);
            }

            if (!string.IsNullOrWhiteSpace(spec.IconPath))
            {
                shellLink.SetIconLocation(spec.IconPath, 0);
            }

            IPersistFile persistFile = (IPersistFile)linkObj;
            persistFile.Save(spec.ShortcutPath, fRemember: true);
        }
        finally
        {
            if (Marshal.IsComObject(linkObj))
            {
                Marshal.ReleaseComObject(linkObj);
            }
        }
    }

    public bool TryReadShortcutTarget(string shortcutPath, out string? targetPath)
    {
        targetPath = null;
        if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath))
        {
            return false;
        }

        object linkObj = new ShellLinkComObject();
        try
        {
            IPersistFile persistFile = (IPersistFile)linkObj;
            persistFile.Load(shortcutPath, 0);

            IShellLinkW shellLink = (IShellLinkW)linkObj;
            StringBuilder buffer = new(520);
            shellLink.GetPath(buffer, buffer.Capacity, nint.Zero, 0);
            targetPath = buffer.ToString();
            return !string.IsNullOrWhiteSpace(targetPath);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (Marshal.IsComObject(linkObj))
            {
                Marshal.ReleaseComObject(linkObj);
            }
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLinkComObject
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, nint pfd, int fFlags);
        void GetIDList(out nint ppidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(nint hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
