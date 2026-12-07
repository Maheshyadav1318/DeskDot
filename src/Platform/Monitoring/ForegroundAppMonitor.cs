using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DeskDot.Core.Engine;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Monitoring;

public sealed class ForegroundAppMonitor : IDisposable
{
    private static readonly ConcurrentDictionary<nint, ForegroundAppMonitor> s_hooks = new();

    private nint _hookHandle;
    private volatile bool _isPaused;
    private bool _disposed;

    public event EventHandler<ForegroundAppEvent>? ForegroundAppChanged;

    public bool IsPaused
    {
        get => _isPaused;
        set => _isPaused = value;
    }

    public unsafe bool Start(out string? errorMessage)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        errorMessage = null;

        if (_hookHandle != nint.Zero)
        {
            return true;
        }

        _hookHandle = User32.SetWinEventHook(
            User32.EventSystemForeground,
            User32.EventSystemForeground,
            nint.Zero,
            &OnWinEventCallback,
            0,
            0,
            User32.WinEventOutOfContext);

        if (_hookHandle == nint.Zero)
        {
            int err = Marshal.GetLastPInvokeError();
            errorMessage = $"SetWinEventHook failed (error {err})";
            return false;
        }

        s_hooks[_hookHandle] = this;
        SampleCurrentForeground();
        return true;
    }

    public void SampleCurrentForeground()
    {
        if (_isPaused || _disposed)
        {
            return;
        }

        nint fg = User32.GetForegroundWindow();
        EmitForWindow(fg);
    }

    private void EmitForWindow(nint hwnd)
    {
        if (_isPaused || _disposed || hwnd == nint.Zero)
        {
            return;
        }

        string? processStem = ProcessNameResolver.ResolveProcessStem(hwnd);
        if (!string.IsNullOrWhiteSpace(processStem))
        {
            ForegroundAppChanged?.Invoke(this, new ForegroundAppEvent(processStem, DateTimeOffset.UtcNow));
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnWinEventCallback(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint idEventThread,
        uint dwmsEventTime)
    {
        if (eventType == User32.EventSystemForeground &&
            s_hooks.TryGetValue(hWinEventHook, out ForegroundAppMonitor? monitor))
        {
            monitor.EmitForWindow(hwnd);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hookHandle != nint.Zero)
        {
            s_hooks.TryRemove(_hookHandle, out _);
            User32.UnhookWinEvent(_hookHandle);
            _hookHandle = nint.Zero;
        }
    }
}
