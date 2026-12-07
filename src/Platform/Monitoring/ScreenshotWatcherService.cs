using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using DeskDot.Core.Engine;
using DeskDot.Platform.Interop;

namespace DeskDot.Platform.Monitoring;

public sealed class ScreenshotWatcherService : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly object _debounceLock = new();
    private Timer? _debounceTimer;
    private string? _pendingExtension;
    private volatile bool _isPaused;
    private bool _disposed;

    public event EventHandler<ScreenshotCapturedEvent>? ScreenshotSaved;

    public bool IsPaused
    {
        get => _isPaused;
        set => _isPaused = value;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_watchers.Count > 0)
        {
            return;
        }

        foreach (string folder in DiscoverScreenshotFolders())
        {
            try
            {
                FileSystemWatcher watcher = new(folder)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
                    EnableRaisingEvents = true,
                };
                watcher.Created += OnFileCreated;
                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Skip inaccessible folder without failing startup.
            }
        }
    }

    private void OnFileCreated(object sender, FileSystemEventArgs e)
    {
        if (_isPaused || _disposed)
        {
            return;
        }

        string ext = Path.GetExtension(e.Name ?? string.Empty);
        if (!IsSupportedScreenshotExtension(ext))
        {
            return;
        }

        lock (_debounceLock)
        {
            if (_disposed)
            {
                return;
            }

            _pendingExtension = ext.TrimStart('.').ToUpperInvariant();
            _debounceTimer ??= new Timer(OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
            _debounceTimer.Change(300, Timeout.Infinite);
        }
    }

    private void OnDebounceElapsed(object? state)
    {
        string? ext;
        lock (_debounceLock)
        {
            if (_disposed || _isPaused || string.IsNullOrEmpty(_pendingExtension))
            {
                return;
            }

            ext = _pendingExtension;
            _pendingExtension = null;
        }

        ScreenshotSaved?.Invoke(this, new ScreenshotCapturedEvent(ext, DateTimeOffset.UtcNow));
    }

    private static bool IsSupportedScreenshotExtension(string extension) =>
        string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(extension, ".webp", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> DiscoverScreenshotFolders()
    {
        HashSet<string> folders = new(StringComparer.OrdinalIgnoreCase);

        Guid knownId = Shell32.FolderIdScreenshots;
        if (Shell32.SHGetKnownFolderPath(ref knownId, 0, nint.Zero, out nint pathPtr) == 0 && pathPtr != nint.Zero)
        {
            try
            {
                string? knownPath = Marshal.PtrToStringUni(pathPtr);
                if (!string.IsNullOrWhiteSpace(knownPath) && Directory.Exists(knownPath))
                {
                    folders.Add(Path.GetFullPath(knownPath));
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(pathPtr);
            }
        }

        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (!string.IsNullOrWhiteSpace(pictures))
        {
            string localScreenshots = Path.Combine(pictures, "Screenshots");
            if (Directory.Exists(localScreenshots))
            {
                folders.Add(Path.GetFullPath(localScreenshots));
            }
        }

        string? oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrWhiteSpace(oneDrive))
        {
            string oneDriveScreenshots = Path.Combine(oneDrive, "Pictures", "Screenshots");
            if (Directory.Exists(oneDriveScreenshots))
            {
                folders.Add(Path.GetFullPath(oneDriveScreenshots));
            }
        }

        return [.. folders];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_debounceLock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }

        foreach (FileSystemWatcher watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Created -= OnFileCreated;
            watcher.Dispose();
        }

        _watchers.Clear();
    }
}
