using System;
using System.Threading;

namespace DeskDot.Platform.Startup;

public sealed class SingleInstanceGuard : IDisposable
{
    public const string DefaultMutexName = @"Local\DeskDot.SingleInstance.Mutex";
    public const string DefaultShowOverlayEventName = @"Local\DeskDot.ShowOverlay.Event";
    public const string DefaultOpenSettingsEventName = @"Local\DeskDot.OpenSettings.Event";
    public const string DefaultShutdownEventName = @"Local\DeskDot.Shutdown.Event";

    private Mutex? _mutex;
    private EventWaitHandle? _showOverlayEvent;
    private EventWaitHandle? _openSettingsEvent;
    private EventWaitHandle? _shutdownEvent;
    private CancellationTokenSource? _listenerCts;
    private Thread? _listenerThread;
    private bool _disposed;

    public bool HasOwnership { get; private set; }

    public bool TryAcquire(string mutexName = DefaultMutexName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);

        if (HasOwnership)
        {
            return true;
        }

        Mutex candidate = new(initiallyOwned: true, mutexName, out bool createdNew);
        if (!createdNew)
        {
            candidate.Dispose();
            return false;
        }

        _mutex = candidate;
        HasOwnership = true;
        return true;
    }

    public void StartActivationListener(
        Action onShowOverlay,
        Action? onOpenSettings = null,
        Action? onShutdownRequested = null,
        string showOverlayEventName = DefaultShowOverlayEventName,
        string openSettingsEventName = DefaultOpenSettingsEventName,
        string shutdownEventName = DefaultShutdownEventName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(onShowOverlay);
        ArgumentException.ThrowIfNullOrWhiteSpace(showOverlayEventName);
        ArgumentException.ThrowIfNullOrWhiteSpace(openSettingsEventName);
        ArgumentException.ThrowIfNullOrWhiteSpace(shutdownEventName);

        if (!HasOwnership)
        {
            throw new InvalidOperationException("Cannot start activation listener without mutex ownership.");
        }

        if (_listenerThread is not null)
        {
            return;
        }

        _showOverlayEvent = new EventWaitHandle(initialState: false, mode: EventResetMode.AutoReset, name: showOverlayEventName);
        _openSettingsEvent = new EventWaitHandle(initialState: false, mode: EventResetMode.AutoReset, name: openSettingsEventName);
        _shutdownEvent = new EventWaitHandle(initialState: false, mode: EventResetMode.AutoReset, name: shutdownEventName);
        _listenerCts = new CancellationTokenSource();

        EventWaitHandle showEvent = _showOverlayEvent;
        EventWaitHandle settingsEvent = _openSettingsEvent;
        EventWaitHandle shutdownEvent = _shutdownEvent;
        CancellationToken token = _listenerCts.Token;

        _listenerThread = new Thread(() =>
        {
            WaitHandle[] waitHandles = [token.WaitHandle, showEvent, settingsEvent, shutdownEvent];
            while (!token.IsCancellationRequested)
            {
                int signaledIndex;
                try
                {
                    signaledIndex = WaitHandle.WaitAny(waitHandles);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                if (signaledIndex == 0)
                {
                    break;
                }

                try
                {
                    if (signaledIndex == 1)
                    {
                        onShowOverlay();
                    }
                    else if (signaledIndex == 2)
                    {
                        (onOpenSettings ?? onShowOverlay)();
                    }
                    else if (signaledIndex == 3)
                    {
                        onShutdownRequested?.Invoke();
                    }
                }
                catch
                {
                    // Activation callbacks must never terminate the background listener thread.
                }
            }
        })
        {
            IsBackground = true,
            Name = "DeskDot.ActivationListener",
        };
        _listenerThread.Start();
    }

    public static bool SignalExistingInstance(
        bool openSettings = false,
        string showOverlayEventName = DefaultShowOverlayEventName,
        string openSettingsEventName = DefaultOpenSettingsEventName)
    {
        string targetName = openSettings ? openSettingsEventName : showOverlayEventName;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (EventWaitHandle.TryOpenExisting(targetName, out EventWaitHandle? existing))
            {
                using (existing)
                {
                    return existing.Set();
                }
            }

            if (attempt < 2)
            {
                Thread.Sleep(40);
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _listenerCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignore duplicate disposal.
        }

        if (_listenerThread is not null && _listenerThread.IsAlive)
        {
            _listenerThread.Join(500);
        }

        _listenerThread = null;

        _showOverlayEvent?.Dispose();
        _showOverlayEvent = null;

        _openSettingsEvent?.Dispose();
        _openSettingsEvent = null;

        _shutdownEvent?.Dispose();
        _shutdownEvent = null;

        _listenerCts?.Dispose();
        _listenerCts = null;

        if (_mutex is not null)
        {
            if (HasOwnership)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // Ignore if thread affinity differed on shutdown.
                }
            }

            _mutex.Dispose();
            _mutex = null;
        }

        HasOwnership = false;
    }
}
