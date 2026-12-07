using System;
using DeskDot.Core.Engine;
using DeskDot.Core.Models;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class LiveActivityQueueTests
{
    [Fact]
    public void TryEnqueue_QueuesInFifoOrderAndExpiresAfterThreeSeconds()
    {
        DateTimeOffset nowUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        LiveActivityQueue queue = new(() => nowUtc);
        LiveActivityPreferences prefs = new();

        Assert.True(queue.TryEnqueue(
            new(LiveActivityCategory.ClipboardCopied, "\uE77F", "Copied text", "notepad", nowUtc),
            prefs));
        Assert.NotNull(queue.ActiveItem);
        Assert.Equal("Copied text", queue.ActiveItem.Title);
        Assert.Equal(0, queue.PendingCount);

        nowUtc = nowUtc.AddSeconds(1);
        Assert.True(queue.TryEnqueue(
            new(LiveActivityCategory.TimerOrReminderDue, "\uE916", "Timer finished", "Focus", nowUtc),
            prefs));
        Assert.Equal("Copied text", queue.ActiveItem.Title);
        Assert.Equal(1, queue.PendingCount);

        // At +2.5s total: first item still active.
        nowUtc = nowUtc.AddSeconds(1.5);
        Assert.False(queue.Advance(nowUtc));
        Assert.Equal("Copied text", queue.ActiveItem?.Title);

        // At +3.1s: first expires and second promotes immediately for 3s.
        nowUtc = nowUtc.AddSeconds(0.6);
        Assert.True(queue.Advance(nowUtc));
        Assert.Equal("Timer finished", queue.ActiveItem?.Title);
        Assert.Equal(0, queue.PendingCount);

        // After second's 3s elapses: queue becomes idle.
        nowUtc = nowUtc.AddSeconds(3.1);
        Assert.True(queue.Advance(nowUtc));
        Assert.Null(queue.ActiveItem);
    }

    [Theory]
    [InlineData(LiveActivityCategory.ClipboardCopied)]
    [InlineData(LiveActivityCategory.ScreenshotSaved)]
    [InlineData(LiveActivityCategory.DeviceConnected)]
    [InlineData(LiveActivityCategory.TimerOrReminderDue)]
    [InlineData(LiveActivityCategory.PowerStateChanged)]
    [InlineData(LiveActivityCategory.MediaTrackChanged)]
    public void TryEnqueue_RespectsAllCategoryToggles(LiveActivityCategory category)
    {
        DateTimeOffset nowUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        LiveActivityQueue queue = new(() => nowUtc);

        LiveActivityPreferences disabled = new()
        {
            ClipboardCopied = category != LiveActivityCategory.ClipboardCopied,
            ScreenshotSaved = category != LiveActivityCategory.ScreenshotSaved,
            DeviceConnected = category != LiveActivityCategory.DeviceConnected,
            TimerOrReminderDue = category != LiveActivityCategory.TimerOrReminderDue,
            PowerStateChanged = category != LiveActivityCategory.PowerStateChanged,
            MediaTrackChanged = category != LiveActivityCategory.MediaTrackChanged,
        };

        Assert.False(queue.TryEnqueue(
            new(category, "\uE7E7", "Event", "Detail", nowUtc),
            disabled));
        Assert.Null(queue.ActiveItem);

        LiveActivityPreferences enabled = new();
        Assert.True(queue.TryEnqueue(
            new(category, "\uE7E7", "Event", "Detail", nowUtc),
            enabled));
        Assert.NotNull(queue.ActiveItem);
    }

    [Fact]
    public void TryEnqueue_CoalescesDuplicatesWithin500MsAndCapsQueue()
    {
        DateTimeOffset nowUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        LiveActivityQueue queue = new(() => nowUtc);
        LiveActivityPreferences prefs = new();

        Assert.True(queue.TryEnqueue(
            new(LiveActivityCategory.PowerStateChanged, "\uE83E", "Charger plugged in", "80%", nowUtc),
            prefs));
        // Same category + title within 500ms coalesces cleanly.
        Assert.False(queue.TryEnqueue(
            new(LiveActivityCategory.PowerStateChanged, "\uE83E", "Charger plugged in", "81%", nowUtc.AddMilliseconds(250)),
            prefs));

        for (int i = 0; i < 12; i++)
        {
            nowUtc = nowUtc.AddSeconds(1);
            Assert.True(queue.TryEnqueue(
                new(LiveActivityCategory.DeviceConnected, "\uE702", $"Device {i}", "Bluetooth", nowUtc),
                prefs));
        }

        Assert.Equal(LiveActivityQueue.MaxPendingItems, queue.PendingCount);
        queue.Clear();
        Assert.Null(queue.ActiveItem);
        Assert.Equal(0, queue.PendingCount);
    }
}
