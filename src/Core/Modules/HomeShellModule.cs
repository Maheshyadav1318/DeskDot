using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskDot.Core.Engine;

namespace DeskDot.Core.Modules;

public sealed partial class HomeShellModule : ObservableObject, IModule
{
    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private string _localTimeText = DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    [ObservableProperty]
    private string _localDateText = DateTimeOffset.Now.ToString("ddd, dd MMM yyyy", CultureInfo.CurrentCulture);

    [ObservableProperty]
    private string _activeMonitorText = "Detecting display...";

    [ObservableProperty]
    private string _hotkeyDisplay = "Ctrl+Alt+Space";

    [ObservableProperty]
    private bool _isHotkeyActive;

    [ObservableProperty]
    private string _hotkeyStatusText = "Pending registration";

    [ObservableProperty]
    private bool _isMonitoringPaused;

    [ObservableProperty]
    private bool _autoHideOnFullscreen = true;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private string _systemSummaryText = "Sampling live metrics...";

    [ObservableProperty]
    private string _networkSummaryText = "Checking network...";

    [ObservableProperty]
    private string _foregroundAppText = "Waiting for app switch...";

    [ObservableProperty]
    private string _mediaSummaryText = "No active media";

    [ObservableProperty]
    private string _focusTimerSummaryText = "No active focus timer";

    [ObservableProperty]
    private string _nextReminderSummaryText = "No upcoming reminders";

    [ObservableProperty]
    private string _pinnedNoteTitleText = "No pinned note";

    [ObservableProperty]
    private string _pinnedNoteBodyText = "Create or pin a note in Notes.";

    [ObservableProperty]
    private string _clipboardSummaryText = "Clipboard history is empty";

    [ObservableProperty]
    private string _screenTimeSummaryText = "No tracked screen time today";

    [ObservableProperty]
    private string _weatherSummaryText = "Choose a town in Weather";

    [ObservableProperty]
    private bool _isSystemCardVisible = true;

    [ObservableProperty]
    private bool _isTimersCardVisible = true;

    [ObservableProperty]
    private bool _isCalendarCardVisible = true;

    [ObservableProperty]
    private bool _isNotesCardVisible = true;

    [ObservableProperty]
    private bool _isClipboardCardVisible = true;

    [ObservableProperty]
    private bool _isScreenTimeCardVisible = true;

    [ObservableProperty]
    private bool _isWeatherCardVisible = true;

    public string Id => ModuleIds.Home;

    public string DisplayName => "Home";

    public string IconGlyph => "\uE80F";

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        UpdateClock(DateTimeOffset.Now);
        return Task.CompletedTask;
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        UpdateClock(DateTimeOffset.Now);
        return Task.CompletedTask;
    }

    public void UpdateClock(DateTimeOffset localNow)
    {
        string time = localNow.ToString("HH:mm:ss", CultureInfo.CurrentCulture);
        if (!string.Equals(LocalTimeText, time, StringComparison.Ordinal))
        {
            LocalTimeText = time;
        }

        string date = localNow.ToString("ddd, dd MMM yyyy", CultureInfo.CurrentCulture);
        if (!string.Equals(LocalDateText, date, StringComparison.Ordinal))
        {
            LocalDateText = date;
        }
    }

    public void UpdateEnabledCards(IReadOnlyDictionary<string, bool> enabledModules)
    {
        ArgumentNullException.ThrowIfNull(enabledModules);

        IsSystemCardVisible = !enabledModules.TryGetValue(ModuleIds.System, out bool sys) || sys;
        IsTimersCardVisible = !enabledModules.TryGetValue(ModuleIds.Timers, out bool tim) || tim;
        IsCalendarCardVisible = !enabledModules.TryGetValue(ModuleIds.Calendar, out bool cal) || cal;
        IsNotesCardVisible = !enabledModules.TryGetValue(ModuleIds.Notes, out bool not) || not;
        IsClipboardCardVisible = !enabledModules.TryGetValue(ModuleIds.Clipboard, out bool clip) || clip;
        IsScreenTimeCardVisible = !enabledModules.TryGetValue(ModuleIds.ScreenTime, out bool st) || st;
        IsWeatherCardVisible = !enabledModules.TryGetValue(ModuleIds.Weather, out bool wx) || wx;
    }

    public void ApplySystemSnapshot(SystemSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        string cpu = snapshot.CpuPercent.IsAvailable ? $"CPU {snapshot.CpuPercent.Value:F0}%" : "CPU Unavailable";
        string ram = snapshot.Memory.IsAvailable && snapshot.Memory.Value is { } m
            ? $"RAM {m.UsedPercent:F0}%"
            : "RAM Unavailable";
        string disk = snapshot.Disk.ActivityPercent.IsAvailable
            ? $"Disk {snapshot.Disk.ActivityPercent.Value:F0}%"
            : "Disk Unavailable";

        string combined = $"{cpu} · {ram} · {disk}";
        if (!string.Equals(SystemSummaryText, combined, StringComparison.Ordinal))
        {
            SystemSummaryText = combined;
        }

        string net = snapshot.Network.IsOnline
            ? $"↓ {SystemMonitorModule.FormatRate(snapshot.Network.DownloadBytesPerSec)} · ↑ {SystemMonitorModule.FormatRate(snapshot.Network.UploadBytesPerSec)}"
            : "Offline";
        if (!string.Equals(NetworkSummaryText, net, StringComparison.Ordinal))
        {
            NetworkSummaryText = net;
        }
    }

    public void UpdateForegroundApp(string processName)
    {
        string value = string.IsNullOrWhiteSpace(processName) ? "Unknown" : processName;
        if (!string.Equals(ForegroundAppText, value, StringComparison.Ordinal))
        {
            ForegroundAppText = value;
        }
    }

    public void UpdateMediaSummary(MediaSessionSnapshot media)
    {
        ArgumentNullException.ThrowIfNull(media);

        string summary;
        if (!string.IsNullOrEmpty(media.UnavailableReason))
        {
            summary = $"Media Unavailable ({media.UnavailableReason})";
        }
        else if (!media.HasSession || string.IsNullOrWhiteSpace(media.Title))
        {
            summary = "No active media";
        }
        else
        {
            summary = string.IsNullOrWhiteSpace(media.Artist)
                ? media.Title
                : $"{media.Title} — {media.Artist}";
        }

        if (!string.Equals(MediaSummaryText, summary, StringComparison.Ordinal))
        {
            MediaSummaryText = summary;
        }
    }

    public void SyncModuleSummaries(TimersModule timers, CalendarModule calendar, NotesModule notes)
    {
        if (!string.Equals(FocusTimerSummaryText, timers.HomeFocusSummary, StringComparison.Ordinal))
        {
            FocusTimerSummaryText = timers.HomeFocusSummary;
        }

        if (!string.Equals(NextReminderSummaryText, calendar.NextReminderSummary, StringComparison.Ordinal))
        {
            NextReminderSummaryText = calendar.NextReminderSummary;
        }

        if (!string.Equals(PinnedNoteTitleText, notes.PinnedNoteTitle, StringComparison.Ordinal))
        {
            PinnedNoteTitleText = notes.PinnedNoteTitle;
        }

        if (!string.Equals(PinnedNoteBodyText, notes.PinnedNotePreview, StringComparison.Ordinal))
        {
            PinnedNoteBodyText = notes.PinnedNotePreview;
        }
    }

    public void SyncActivitySummaries(ClipboardHistoryModule clipboard, ScreenTimeModule screenTime)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(screenTime);

        if (!string.Equals(ClipboardSummaryText, clipboard.HomeLatestSummary, StringComparison.Ordinal))
        {
            ClipboardSummaryText = clipboard.HomeLatestSummary;
        }

        if (!string.Equals(ScreenTimeSummaryText, screenTime.HomeSummaryText, StringComparison.Ordinal))
        {
            ScreenTimeSummaryText = screenTime.HomeSummaryText;
        }
    }

    public void SyncWeatherSummary(WeatherModule weather)
    {
        ArgumentNullException.ThrowIfNull(weather);

        if (!string.Equals(WeatherSummaryText, weather.HomeSummaryText, StringComparison.Ordinal))
        {
            WeatherSummaryText = weather.HomeSummaryText;
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
