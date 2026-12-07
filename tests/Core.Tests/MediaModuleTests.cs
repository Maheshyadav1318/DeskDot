using System;
using System.Threading.Tasks;
using DeskDot.Core.Engine;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class MediaModuleTests
{
    [Fact]
    public async Task ApplySnapshotProgressAndTransportControls_UpdateStateAccurately()
    {
        FakeMediaController controller = new();
        await using MediaModule module = new(controller);
        await module.InitializeAsync();

        DateTimeOffset t0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        MediaSessionSnapshot playing = new(
            HasSession: true,
            SourceAppId: "Spotify.exe",
            Title: "Midnight City",
            Artist: "M83",
            Album: "Hurry Up",
            State: MediaPlaybackState.Playing,
            Position: TimeSpan.FromSeconds(30),
            Duration: TimeSpan.FromSeconds(120),
            LastUpdatedUtc: t0,
            ThumbnailBytes: [0x89, 0x50, 0x4E, 0x47],
            UnavailableReason: null);

        module.ApplySnapshot(playing, t0.AddSeconds(30));

        Assert.True(module.HasSession);
        Assert.Equal("Midnight City", module.Title);
        Assert.Equal("M83", module.Artist);
        Assert.Equal("Spotify", module.SourceAppLabel);
        Assert.True(module.HasArtwork);
        Assert.Equal("\uE769", module.PlayPauseGlyph);
        Assert.Equal("01:00", module.PositionText);
        Assert.Equal("02:00", module.DurationText);
        Assert.Equal(0.5, module.ProgressFraction, 2);

        await module.TogglePlayPauseCommand.ExecuteAsync(null);
        await module.NextTrackCommand.ExecuteAsync(null);
        await module.PreviousTrackCommand.ExecuteAsync(null);
        Assert.Equal(1, controller.PlayPauseCount);
        Assert.Equal(1, controller.NextCount);
        Assert.Equal(1, controller.PrevCount);

        MediaSessionSnapshot unavailable = MediaSessionSnapshot.Empty with { UnavailableReason = "WinRT denied" };
        module.ApplySnapshot(unavailable, t0);
        Assert.True(module.HasUnavailableReason);
        Assert.Equal("Unavailable", module.Title);
    }

    private sealed class FakeMediaController : IMediaTransportController
    {
        public int PlayPauseCount { get; private set; }

        public int NextCount { get; private set; }

        public int PrevCount { get; private set; }

        public Task<bool> TryTogglePlayPauseAsync()
        {
            PlayPauseCount++;
            return Task.FromResult(true);
        }

        public Task<bool> TryNextAsync()
        {
            NextCount++;
            return Task.FromResult(true);
        }

        public Task<bool> TryPreviousAsync()
        {
            PrevCount++;
            return Task.FromResult(true);
        }
    }
}
