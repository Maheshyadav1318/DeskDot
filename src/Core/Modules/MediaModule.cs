using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Engine;

namespace DeskDot.Core.Modules;

public interface IMediaTransportController
{
    Task<bool> TryTogglePlayPauseAsync();

    Task<bool> TryNextAsync();

    Task<bool> TryPreviousAsync();
}

public sealed partial class MediaModule : ObservableObject, IModule
{
    private readonly IMediaTransportController? _controller;
    private MediaSessionSnapshot _snapshot = MediaSessionSnapshot.Empty;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 11;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private bool _hasSession;

    [ObservableProperty]
    private bool _hasUnavailableReason;

    [ObservableProperty]
    private string _title = "No active media";

    [ObservableProperty]
    private string _artist = "Play music or video in a supported app.";

    [ObservableProperty]
    private string _album = string.Empty;

    [ObservableProperty]
    private string _sourceAppLabel = string.Empty;

    [ObservableProperty]
    private byte[]? _thumbnailBytes;

    [ObservableProperty]
    private bool _hasArtwork;

    [ObservableProperty]
    private string _playPauseGlyph = "\uE768";

    [ObservableProperty]
    private string _stateLabel = "Idle";

    [ObservableProperty]
    private string _positionText = "00:00";

    [ObservableProperty]
    private string _durationText = "00:00";

    [ObservableProperty]
    private double _progressFraction;

    public MediaModule(IMediaTransportController? controller = null)
    {
        _controller = controller;
    }

    public string Id => ModuleIds.Media;

    public string DisplayName => "Media";

    public string IconGlyph => "\uE8D6";

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        RefreshProgress(DateTimeOffset.UtcNow);
        return Task.CompletedTask;
    }

    public void ApplySnapshot(MediaSessionSnapshot snapshot, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _snapshot = snapshot;

        if (!string.IsNullOrWhiteSpace(snapshot.UnavailableReason))
        {
            Availability = ModuleAvailability.Unavailable;
            StatusReason = snapshot.UnavailableReason;
            HasUnavailableReason = true;
            HasSession = false;
            Title = "Unavailable";
            Artist = snapshot.UnavailableReason;
            Album = string.Empty;
            SourceAppLabel = string.Empty;
            ThumbnailBytes = null;
            HasArtwork = false;
            StateLabel = "Unavailable";
            PlayPauseGlyph = "\uE768";
            PositionText = "00:00";
            DurationText = "00:00";
            ProgressFraction = 0.0;
            return;
        }

        Availability = ModuleAvailability.Available;
        StatusReason = null;
        HasUnavailableReason = false;

        if (!snapshot.HasSession)
        {
            HasSession = false;
            Title = "No active media";
            Artist = "Play audio or video in any media app to control it here.";
            Album = string.Empty;
            SourceAppLabel = string.Empty;
            ThumbnailBytes = null;
            HasArtwork = false;
            StateLabel = "Idle";
            PlayPauseGlyph = "\uE768";
            PositionText = "00:00";
            DurationText = "00:00";
            ProgressFraction = 0.0;
            return;
        }

        HasSession = true;
        Title = string.IsNullOrWhiteSpace(snapshot.Title) ? "Untitled track" : snapshot.Title;
        Artist = string.IsNullOrWhiteSpace(snapshot.Artist) ? "Unknown artist" : snapshot.Artist;
        Album = snapshot.Album ?? string.Empty;
        SourceAppLabel = SimplifySourceApp(snapshot.SourceAppId);
        ThumbnailBytes = snapshot.ThumbnailBytes;
        HasArtwork = snapshot.ThumbnailBytes is { Length: > 0 };
        PlayPauseGlyph = snapshot.State == MediaPlaybackState.Playing ? "\uE769" : "\uE768";
        StateLabel = snapshot.State.ToString();

        RefreshProgress(utcNow);
    }

    public void RefreshProgress(DateTimeOffset utcNow)
    {
        if (!_snapshot.HasSession)
        {
            return;
        }

        TimeSpan estimatedPos = _snapshot.Position;
        if (_snapshot.State == MediaPlaybackState.Playing && utcNow > _snapshot.LastUpdatedUtc)
        {
            estimatedPos += utcNow - _snapshot.LastUpdatedUtc;
        }

        if (_snapshot.Duration > TimeSpan.Zero)
        {
            if (estimatedPos > _snapshot.Duration)
            {
                estimatedPos = _snapshot.Duration;
            }
            else if (estimatedPos < TimeSpan.Zero)
            {
                estimatedPos = TimeSpan.Zero;
            }

            double fraction = Math.Clamp(estimatedPos.TotalSeconds / _snapshot.Duration.TotalSeconds, 0.0, 1.0);
            if (Math.Abs(ProgressFraction - fraction) >= 0.002)
            {
                ProgressFraction = fraction;
            }

            string duration = FormatMediaSpan(_snapshot.Duration);
            if (!string.Equals(DurationText, duration, StringComparison.Ordinal))
            {
                DurationText = duration;
            }
        }
        else
        {
            ProgressFraction = 0.0;
            DurationText = "--:--";
        }

        string posText = FormatMediaSpan(estimatedPos);
        if (!string.Equals(PositionText, posText, StringComparison.Ordinal))
        {
            PositionText = posText;
        }
    }

    [RelayCommand]
    private async Task TogglePlayPauseAsync()
    {
        if (_controller is not null)
        {
            await _controller.TryTogglePlayPauseAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task NextTrackAsync()
    {
        if (_controller is not null)
        {
            await _controller.TryNextAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task PreviousTrackAsync()
    {
        if (_controller is not null)
        {
            await _controller.TryPreviousAsync().ConfigureAwait(true);
        }
    }

    private static string SimplifySourceApp(string? sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId))
        {
            return string.Empty;
        }

        int bang = sourceAppId.IndexOf('!');
        string clean = bang > 0 ? sourceAppId[..bang] : sourceAppId;
        return Path.GetFileNameWithoutExtension(clean);
    }

    private static string FormatMediaSpan(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        return span.TotalHours >= 1.0
            ? $"{(int)span.TotalHours}:{span.Minutes:D2}:{span.Seconds:D2}"
            : $"{span.Minutes:D2}:{span.Seconds:D2}";
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
