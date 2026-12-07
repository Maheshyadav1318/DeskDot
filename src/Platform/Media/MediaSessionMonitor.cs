using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DeskDot.Core.Engine;
using DeskDot.Core.Modules;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DeskDot.Platform.Media;

public sealed class MediaSessionMonitor : IMediaTransportController, IAsyncDisposable
{
    private const int MaxThumbnailBytes = 512 * 1024;

    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private MediaSessionSnapshot _latest = MediaSessionSnapshot.Empty;
    private bool _disposed;

    public event EventHandler<MediaSessionSnapshot>? MediaSessionChanged;

    public MediaSessionSnapshot Latest => _latest;

    public async Task InitializeAsync()
    {
        if (_disposed || _manager is not null)
        {
            return;
        }

        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            await AttachCurrentSessionAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _latest = MediaSessionSnapshot.Empty with
            {
                UnavailableReason = ex.Message,
                LastUpdatedUtc = DateTimeOffset.UtcNow,
            };
            MediaSessionChanged?.Invoke(this, _latest);
        }
    }

    public async Task<bool> TryTogglePlayPauseAsync()
    {
        GlobalSystemMediaTransportControlsSession? session = _currentSession;
        if (session is null)
        {
            return false;
        }

        try
        {
            return await session.TryTogglePlayPauseAsync();
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task<bool> TryNextAsync()
    {
        GlobalSystemMediaTransportControlsSession? session = _currentSession;
        if (session is null)
        {
            return false;
        }

        try
        {
            return await session.TrySkipNextAsync();
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task<bool> TryPreviousAsync()
    {
        GlobalSystemMediaTransportControlsSession? session = _currentSession;
        if (session is null)
        {
            return false;
        }

        try
        {
            return await session.TrySkipPreviousAsync();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        _ = AttachCurrentSessionAsync();
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        _ = RefreshSnapshotAsync(includeThumbnail: true);
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        _ = RefreshSnapshotAsync(includeThumbnail: false);
    }

    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
    {
        _ = RefreshSnapshotAsync(includeThumbnail: false);
    }

    private async Task AttachCurrentSessionAsync()
    {
        if (_disposed || _manager is null)
        {
            return;
        }

        await _refreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_currentSession is not null)
            {
                _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                _currentSession.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
            }

            _currentSession = _manager.GetCurrentSession();
            if (_currentSession is not null)
            {
                _currentSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
                _currentSession.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
            }
        }
        finally
        {
            _refreshGate.Release();
        }

        await RefreshSnapshotAsync(includeThumbnail: true).ConfigureAwait(false);
    }

    private async Task RefreshSnapshotAsync(bool includeThumbnail)
    {
        if (_disposed)
        {
            return;
        }

        await _refreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            GlobalSystemMediaTransportControlsSession? session = _currentSession;
            if (session is null)
            {
                _latest = MediaSessionSnapshot.Empty with { LastUpdatedUtc = DateTimeOffset.UtcNow };
                MediaSessionChanged?.Invoke(this, _latest);
                return;
            }

            GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
            try
            {
                props = await session.TryGetMediaPropertiesAsync();
            }
            catch (Exception)
            {
                // Some sessions briefly reject media properties during track transitions.
            }

            GlobalSystemMediaTransportControlsSessionPlaybackInfo playback = session.GetPlaybackInfo();
            GlobalSystemMediaTransportControlsSessionTimelineProperties timeline = session.GetTimelineProperties();

            byte[]? thumbBytes = includeThumbnail ? await ReadThumbnailAsync(props?.Thumbnail).ConfigureAwait(false) : _latest.ThumbnailBytes;

            MediaPlaybackState state = playback.PlaybackStatus switch
            {
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaPlaybackState.Playing,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaPlaybackState.Paused,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => MediaPlaybackState.Stopped,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => MediaPlaybackState.Changing,
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => MediaPlaybackState.Opened,
                _ => MediaPlaybackState.Closed,
            };

            DateTimeOffset updatedUtc = timeline.LastUpdatedTime != default
                ? timeline.LastUpdatedTime.ToUniversalTime()
                : DateTimeOffset.UtcNow;

            _latest = new MediaSessionSnapshot(
                HasSession: true,
                SourceAppId: session.SourceAppUserModelId,
                Title: props?.Title,
                Artist: props?.Artist,
                Album: props?.AlbumTitle,
                State: state,
                Position: timeline.Position,
                Duration: timeline.EndTime,
                LastUpdatedUtc: updatedUtc,
                ThumbnailBytes: thumbBytes,
                UnavailableReason: null);

            MediaSessionChanged?.Invoke(this, _latest);
        }
        catch (Exception ex)
        {
            _latest = MediaSessionSnapshot.Empty with
            {
                UnavailableReason = ex.Message,
                LastUpdatedUtc = DateTimeOffset.UtcNow,
            };
            MediaSessionChanged?.Invoke(this, _latest);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private static async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference? thumbnailRef)
    {
        if (thumbnailRef is null)
        {
            return null;
        }

        try
        {
            using IRandomAccessStreamWithContentType stream = await thumbnailRef.OpenReadAsync();
            using Stream netStream = stream.AsStreamForRead();
            using MemoryStream ms = new();
            byte[] buffer = new byte[8192];
            int total = 0;

            while (total < MaxThumbnailBytes)
            {
                int read = await netStream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, MaxThumbnailBytes - total))).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                ms.Write(buffer, 0, read);
                total += read;
            }

            return ms.Length > 0 ? ms.ToArray() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            _currentSession.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
            _currentSession = null;
        }

        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _manager = null;
        }

        _refreshGate.Dispose();
        return ValueTask.CompletedTask;
    }
}
