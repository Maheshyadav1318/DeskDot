using System;
using System.Runtime.InteropServices;
using DeskDot.Core.Models;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Input;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x4444; // "DD"
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private nint _registeredHwnd;
    private bool _isRegistered;
    private bool _disposed;

    public int RegisteredId => HotkeyId;

    public bool IsRegistered => _isRegistered;

    public bool TryRegister(nint hwnd, HotkeyBinding binding, out string statusMessage)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(binding);

        if (hwnd == nint.Zero)
        {
            statusMessage = "Window handle is not ready.";
            return false;
        }

        if (!binding.IsValid)
        {
            statusMessage = "Hotkey requires at least one modifier key and a non-modifier key.";
            return false;
        }

        Unregister();

        uint modifiers = (uint)binding.Modifiers | User32.ModNoRepeat;
        bool ok = User32.RegisterHotKey(hwnd, HotkeyId, modifiers, binding.VirtualKey);
        if (!ok)
        {
            int error = Marshal.GetLastPInvokeError();
            statusMessage = error == ErrorHotkeyAlreadyRegistered
                ? $"Hotkey {binding.FormatDisplay()} is already registered by another app."
                : $"Failed to register {binding.FormatDisplay()} (Win32 error {error}).";
            return false;
        }

        _registeredHwnd = hwnd;
        _isRegistered = true;
        statusMessage = $"Registered ({binding.FormatDisplay()})";
        return true;
    }

    public void Unregister()
    {
        if (_isRegistered && _registeredHwnd != nint.Zero)
        {
            User32.UnregisterHotKey(_registeredHwnd, HotkeyId);
        }

        _isRegistered = false;
        _registeredHwnd = nint.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Unregister();
    }
}
