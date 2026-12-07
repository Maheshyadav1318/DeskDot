using System;
using System.Collections.Generic;

namespace DeskDot.Core.Engine;

public enum ClipboardPayloadKind
{
    Text = 0,
    Link = 1,
    Image = 2,
    FileDrop = 3,
}

public sealed record ClipboardCapturedEvent(
    ClipboardPayloadKind Kind,
    string? TextContent,
    byte[]? ImagePngBytes,
    IReadOnlyList<string>? FilePaths,
    string? SourceProcessName,
    DateTimeOffset CapturedAtUtc);

public sealed record ForegroundAppEvent(
    string ProcessName,
    DateTimeOffset TimestampUtc);

public enum MediaPlaybackState
{
    Closed = 0,
    Opened = 1,
    Changing = 2,
    Stopped = 3,
    Playing = 4,
    Paused = 5,
}

public sealed record MediaSessionSnapshot(
    bool HasSession,
    string? SourceAppId,
    string? Title,
    string? Artist,
    string? Album,
    MediaPlaybackState State,
    TimeSpan Position,
    TimeSpan Duration,
    DateTimeOffset LastUpdatedUtc,
    byte[]? ThumbnailBytes,
    string? UnavailableReason)
{
    public static MediaSessionSnapshot Empty { get; } = new(
        HasSession: false,
        SourceAppId: null,
        Title: null,
        Artist: null,
        Album: null,
        State: MediaPlaybackState.Closed,
        Position: TimeSpan.Zero,
        Duration: TimeSpan.Zero,
        LastUpdatedUtc: DateTimeOffset.UtcNow,
        ThumbnailBytes: null,
        UnavailableReason: null);
}

public sealed record DeviceConnectionEvent(
    string DeviceId,
    string DeviceName,
    string TransportKind,
    int? BatteryPercent,
    bool IsConnected,
    DateTimeOffset TimestampUtc);

public sealed record ScreenshotCapturedEvent(
    string FileExtension,
    DateTimeOffset TimestampUtc);

public sealed record PowerStateEvent(
    bool IsSuspended,
    bool IsResumed,
    BatterySnapshot? Battery,
    DateTimeOffset TimestampUtc);

public sealed record NetworkAvailabilityEvent(
    bool IsOnline,
    DateTimeOffset TimestampUtc);
