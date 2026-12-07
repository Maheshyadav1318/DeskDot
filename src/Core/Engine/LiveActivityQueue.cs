using System;
using System.Collections.Generic;
using DeskDot.Core.Models;

namespace DeskDot.Core.Engine;

public enum LiveActivityCategory
{
    ClipboardCopied = 0,
    ScreenshotSaved = 1,
    DeviceConnected = 2,
    TimerOrReminderDue = 3,
    PowerStateChanged = 4,
    MediaTrackChanged = 5,
}

public sealed record LiveActivityItem(
    LiveActivityCategory Category,
    string IconGlyph,
    string Title,
    string? Subtitle,
    DateTimeOffset QueuedAtUtc);

public sealed class LiveActivityQueue
{
    public const int MaxPendingItems = 8;
    public static readonly TimeSpan DisplayDuration = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan CoalesceWindow = TimeSpan.FromMilliseconds(500);

    private readonly Queue<LiveActivityItem> _pending = new();
    private readonly Func<DateTimeOffset> _utcNow;

    private LiveActivityItem? _activeItem;
    private DateTimeOffset _activeExpiresUtc;
    private LiveActivityCategory? _lastQueuedCategory;
    private string? _lastQueuedTitle;
    private DateTimeOffset _lastQueuedUtc;

    public LiveActivityQueue(Func<DateTimeOffset>? utcNowProvider = null)
    {
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
    }

    public LiveActivityItem? ActiveItem => _activeItem;

    public int PendingCount => _pending.Count;

    public TimeSpan? GetRemainingActiveDuration(DateTimeOffset utcNow)
    {
        if (_activeItem is null)
        {
            return null;
        }

        TimeSpan remaining = _activeExpiresUtc - utcNow;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    public static bool IsCategoryEnabled(LiveActivityCategory category, LiveActivityPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        return category switch
        {
            LiveActivityCategory.ClipboardCopied => preferences.ClipboardCopied,
            LiveActivityCategory.ScreenshotSaved => preferences.ScreenshotSaved,
            LiveActivityCategory.DeviceConnected => preferences.DeviceConnected,
            LiveActivityCategory.TimerOrReminderDue => preferences.TimerOrReminderDue,
            LiveActivityCategory.PowerStateChanged => preferences.PowerStateChanged,
            LiveActivityCategory.MediaTrackChanged => preferences.MediaTrackChanged,
            _ => true,
        };
    }

    public bool TryEnqueue(LiveActivityItem item, LiveActivityPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(preferences);

        if (!IsCategoryEnabled(item.Category, preferences))
        {
            return false;
        }

        DateTimeOffset nowUtc = item.QueuedAtUtc == default ? _utcNow() : item.QueuedAtUtc;
        if (_lastQueuedCategory == item.Category &&
            string.Equals(_lastQueuedTitle, item.Title, StringComparison.Ordinal) &&
            (nowUtc - _lastQueuedUtc) <= CoalesceWindow)
        {
            return false;
        }

        _lastQueuedCategory = item.Category;
        _lastQueuedTitle = item.Title;
        _lastQueuedUtc = nowUtc;

        if (_activeItem is null)
        {
            _activeItem = item;
            _activeExpiresUtc = nowUtc + DisplayDuration;
            return true;
        }

        if (_pending.Count >= MaxPendingItems)
        {
            _pending.Dequeue();
        }

        _pending.Enqueue(item);
        return true;
    }

    public bool Advance(DateTimeOffset utcNow)
    {
        bool changed = false;

        if (_activeItem is not null && utcNow >= _activeExpiresUtc)
        {
            _activeItem = null;
            changed = true;
        }

        if (_activeItem is null && _pending.Count > 0)
        {
            _activeItem = _pending.Dequeue();
            _activeExpiresUtc = utcNow + DisplayDuration;
            changed = true;
        }

        return changed;
    }

    public void Clear()
    {
        _pending.Clear();
        _activeItem = null;
        _activeExpiresUtc = default;
    }
}
