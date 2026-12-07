using System;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Windowing;

public static class OverlayWindowNativeHelper
{
    public const int WmDisplayChange = (int)User32.WmDisplayChange;
    public const int WmSettingChange = (int)User32.WmSettingChange;
    public const int WmMouseActivate = (int)User32.WmMouseActivate;
    public const int WmPowerBroadcast = (int)User32.WmPowerBroadcast;
    public const int WmDpiChanged = (int)User32.WmDpiChanged;
    public const int WmHotKey = (int)User32.WmHotKey;
    public const int MaActivate = User32.MaActivate;
    public const int MaNoActivate = User32.MaNoActivate;

    public static void ApplyOverlayExtendedStyles(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        nint currentStyle = GetWindowLongPtrCompat(hwnd, User32.GwlExStyle);
        nint updatedStyle = currentStyle | User32.WsExToolWindow | User32.WsExNoActivate;
        SetWindowLongPtrCompat(hwnd, User32.GwlExStyle, updatedStyle);
    }

    public static void SetNoActivate(nint hwnd, bool noActivate)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        nint currentStyle = GetWindowLongPtrCompat(hwnd, User32.GwlExStyle);
        nint updatedStyle = noActivate
            ? currentStyle | User32.WsExNoActivate
            : currentStyle & ~User32.WsExNoActivate;

        if (updatedStyle != currentStyle)
        {
            SetWindowLongPtrCompat(hwnd, User32.GwlExStyle, updatedStyle);
        }
    }

    public static void PositionWindowPhysical(nint hwnd, int physicalX, int physicalY, int physicalWidth, int physicalHeight)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        User32.SetWindowPos(
            hwnd,
            User32.HwndTopMost,
            physicalX,
            physicalY,
            physicalWidth,
            physicalHeight,
            User32.SwpNoActivate);
    }

    public static void EnsureTopmost(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        User32.SetWindowPos(
            hwnd,
            User32.HwndTopMost,
            0,
            0,
            0,
            0,
            User32.SwpNoMove | User32.SwpNoSize | User32.SwpNoActivate);
    }

    public static uint RegisterWindowMessage(string messageName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageName);
        return User32.RegisterWindowMessageW(messageName);
    }

    public static bool DestroyNativeIcon(nint hIcon) =>
        hIcon != nint.Zero && User32.DestroyIcon(hIcon);

    private static nint GetWindowLongPtrCompat(nint hwnd, int index) =>
        Environment.Is64BitProcess
            ? User32.GetWindowLongPtrW(hwnd, index)
            : User32.GetWindowLongW(hwnd, index);

    private static nint SetWindowLongPtrCompat(nint hwnd, int index, nint value) =>
        Environment.Is64BitProcess
            ? User32.SetWindowLongPtrW(hwnd, index, value)
            : User32.SetWindowLongW(hwnd, index, unchecked((int)value));
}
