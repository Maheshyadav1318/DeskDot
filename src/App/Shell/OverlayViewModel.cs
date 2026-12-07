using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Engine;
using DeskDot.Core.Models;
using DeskDot.Core.Modules;

namespace DeskDot.App.Shell;

public sealed partial class OverlayViewModel : ObservableObject
{
    private readonly HomeShellModule _homeModule;
    private readonly SystemMonitorModule _systemModule;
    private readonly ClockModule _clockModule;
    private readonly TimersModule _timersModule;
    private readonly CalendarModule _calendarModule;
    private readonly WeatherModule _weatherModule;
    private readonly ClipboardHistoryModule _clipboardModule;
    private readonly NotesModule _notesModule;
    private readonly FileShelfModule _shelfModule;
    private readonly ConvertersModule _convertersModule;
    private readonly LinksModule _linksModule;
    private readonly MediaModule _mediaModule;
    private readonly ScreenTimeModule _screenTimeModule;
    private readonly IReadOnlyList<IModule> _allImplementedModules;
    private readonly LiveActivityQueue _liveActivityQueue = new();
    private readonly DispatcherTimer _liveActivityTimer;

    private LiveActivityPreferences _liveActivityPrefs = new();
    private bool? _lastOnAcPower;
    private bool _lowBatteryAlerted;
    private bool _hasMediaToastBaseline;
    private string? _lastMediaTitle;
    private string? _lastMediaArtist;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isOverlayVisible = true;

    [ObservableProperty]
    private double _collapsedWidth = 200;

    [ObservableProperty]
    private double _collapsedHeight = 32;

    [ObservableProperty]
    private double _expandedWidth = 640;

    [ObservableProperty]
    private double _expandedHeight = 224;

    [ObservableProperty]
    private double _hostCanvasWidth = 704;

    [ObservableProperty]
    private double _hostCanvasHeight = 244;

    [ObservableProperty]
    private string _collapsedClockText = DateTimeOffset.Now.ToString("HH:mm", CultureInfo.CurrentCulture);

    [ObservableProperty]
    private bool _isMonitoringPaused;

    [ObservableProperty]
    private IModule _selectedModule;

    [ObservableProperty]
    private bool _showCollapsedMediaProgress;

    [ObservableProperty]
    private double _collapsedMediaProgressFraction;

    [ObservableProperty]
    private string _collapsedLeftLabel = "DeskDot";

    [ObservableProperty]
    private string _clipboardStatusText = "Clipboard listener ready";

    [ObservableProperty]
    private bool _isLiveActivityVisible;

    [ObservableProperty]
    private string _liveActivityGlyph = "\uE7E7";

    [ObservableProperty]
    private string _liveActivityTitle = string.Empty;

    [ObservableProperty]
    private string? _liveActivitySubtitle;

    [ObservableProperty]
    private bool _hasLiveActivitySubtitle;

    private MediaSessionSnapshot _lastMedia = MediaSessionSnapshot.Empty;

    public OverlayViewModel(
        HomeShellModule homeModule,
        SystemMonitorModule systemModule,
        ClockModule clockModule,
        TimersModule timersModule,
        CalendarModule calendarModule,
        WeatherModule weatherModule,
        ClipboardHistoryModule clipboardModule,
        NotesModule notesModule,
        FileShelfModule shelfModule,
        ConvertersModule convertersModule,
        LinksModule linksModule,
        MediaModule mediaModule,
        ScreenTimeModule screenTimeModule)
    {
        _homeModule = homeModule ?? throw new ArgumentNullException(nameof(homeModule));
        _systemModule = systemModule ?? throw new ArgumentNullException(nameof(systemModule));
        _clockModule = clockModule ?? throw new ArgumentNullException(nameof(clockModule));
        _timersModule = timersModule ?? throw new ArgumentNullException(nameof(timersModule));
        _calendarModule = calendarModule ?? throw new ArgumentNullException(nameof(calendarModule));
        _weatherModule = weatherModule ?? throw new ArgumentNullException(nameof(weatherModule));
        _clipboardModule = clipboardModule ?? throw new ArgumentNullException(nameof(clipboardModule));
        _notesModule = notesModule ?? throw new ArgumentNullException(nameof(notesModule));
        _shelfModule = shelfModule ?? throw new ArgumentNullException(nameof(shelfModule));
        _convertersModule = convertersModule ?? throw new ArgumentNullException(nameof(convertersModule));
        _linksModule = linksModule ?? throw new ArgumentNullException(nameof(linksModule));
        _mediaModule = mediaModule ?? throw new ArgumentNullException(nameof(mediaModule));
        _screenTimeModule = screenTimeModule ?? throw new ArgumentNullException(nameof(screenTimeModule));

        _allImplementedModules =
        [
            _homeModule,
            _systemModule,
            _clockModule,
            _timersModule,
            _calendarModule,
            _weatherModule,
            _clipboardModule,
            _notesModule,
            _shelfModule,
            _convertersModule,
            _linksModule,
            _mediaModule,
            _screenTimeModule,
        ];

        Modules = [.. _allImplementedModules];
        _selectedModule = _homeModule;

        _liveActivityTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = LiveActivityQueue.DisplayDuration,
        };
        _liveActivityTimer.Tick += OnLiveActivityTimerTick;
    }

    public event EventHandler? ExpandToggleRequested;

    public event EventHandler? CollapseRequested;

    public event EventHandler? OpenSettingsRequested;

    public event EventHandler? TogglePauseRequested;

    public event EventHandler? HideOverlayRequested;

    public event EventHandler? SelectIcsFileRequested;

    public event EventHandler? SelectShelfFilesRequested;

    public HomeShellModule HomeModule => _homeModule;

    public SystemMonitorModule SystemModule => _systemModule;

    public ClockModule ClockModule => _clockModule;

    public TimersModule TimersModule => _timersModule;

    public CalendarModule CalendarModule => _calendarModule;

    public WeatherModule WeatherModule => _weatherModule;

    public ClipboardHistoryModule ClipboardModule => _clipboardModule;

    public NotesModule NotesModule => _notesModule;

    public FileShelfModule ShelfModule => _shelfModule;

    public ConvertersModule ConvertersModule => _convertersModule;

    public LinksModule LinksModule => _linksModule;

    public MediaModule MediaModule => _mediaModule;

    public ScreenTimeModule ScreenTimeModule => _screenTimeModule;

    public ObservableCollection<IModule> Modules { get; }

    public string PauseButtonGlyph => IsMonitoringPaused ? "\uE768" : "\uE769";

    public string PauseButtonTooltip => IsMonitoringPaused ? "Resume monitoring" : "Pause monitoring";

    public string StatusBadgeText => IsMonitoringPaused ? "Paused" : CollapsedClockText;

    partial void OnIsMonitoringPausedChanged(bool value)
    {
        _homeModule.IsMonitoringPaused = value;
        OnPropertyChanged(nameof(PauseButtonGlyph));
        OnPropertyChanged(nameof(PauseButtonTooltip));
        OnPropertyChanged(nameof(StatusBadgeText));
    }

    partial void OnCollapsedClockTextChanged(string value)
    {
        OnPropertyChanged(nameof(StatusBadgeText));
    }

    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        CollapsedWidth = settings.CollapsedWidth;
        CollapsedHeight = settings.CollapsedHeight;
        ExpandedWidth = settings.ExpandedWidth;
        ExpandedHeight = settings.ExpandedHeight;
        HostCanvasWidth = Math.Max(settings.CollapsedWidth, settings.ExpandedWidth) + 64;
        HostCanvasHeight = Math.Max(settings.CollapsedHeight, settings.ExpandedHeight) + 20;

        IsOverlayVisible = settings.IsOverlayVisible;
        IsMonitoringPaused = settings.IsMonitoringPaused;
        _homeModule.HotkeyDisplay = settings.Hotkey.FormatDisplay();
        _homeModule.AutoHideOnFullscreen = settings.AutoHideOnFullscreen;
        _homeModule.StartWithWindows = settings.StartWithWindows;
        _homeModule.UpdateEnabledCards(settings.EnabledModules);
        _clockModule.SyncWorldClocksFromSettings(settings);
        _weatherModule.SyncFromSettings(settings);
        _clipboardModule.ApplySettings(settings);
        _screenTimeModule.IsMonitoringPaused = settings.IsMonitoringPaused;
        _liveActivityPrefs = new LiveActivityPreferences
        {
            ClipboardCopied = settings.LiveActivities.ClipboardCopied,
            ScreenshotSaved = settings.LiveActivities.ScreenshotSaved,
            DeviceConnected = settings.LiveActivities.DeviceConnected,
            TimerOrReminderDue = settings.LiveActivities.TimerOrReminderDue,
            PowerStateChanged = settings.LiveActivities.PowerStateChanged,
            MediaTrackChanged = settings.LiveActivities.MediaTrackChanged,
        };

        RebuildOrderedModules(settings);
        SyncModuleSummaries();
    }

    public void UpdateMonitorStatus(string summary)
    {
        _homeModule.ActiveMonitorText = summary;
    }

    public void UpdateHotkeyStatus(bool isRegistered, string statusText)
    {
        _homeModule.IsHotkeyActive = isRegistered;
        _homeModule.HotkeyStatusText = statusText;
    }

    public void ApplyClockTick(DateTimeOffset localNow)
    {
        string shortTime = localNow.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (!string.Equals(CollapsedClockText, shortTime, StringComparison.Ordinal))
        {
            CollapsedClockText = shortTime;
        }

        _timersModule.RefreshLiveCounters();
        _ = _calendarModule.EvaluateDueRemindersAsync();
        DateTimeOffset utcNow = DateTimeOffset.UtcNow;
        bool refreshScreenTimeCharts = IsExpanded && ReferenceEquals(SelectedModule, _screenTimeModule);
        _screenTimeModule.AdvanceTick(utcNow, refreshScreenTimeCharts);

        if (IsExpanded)
        {
            _homeModule.UpdateClock(localNow);
            _clockModule.UpdateTime(localNow);
            if (ReferenceEquals(SelectedModule, _mediaModule))
            {
                _mediaModule.RefreshProgress(utcNow);
            }
        }

        SyncModuleSummaries();
        UpdateCollapsedLeftBadge();
        UpdateCollapsedMediaProgress(utcNow);
    }

    public void ApplySystemSnapshot(SystemSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _systemModule.ApplySnapshot(snapshot);
        _homeModule.ApplySystemSnapshot(snapshot);
        EvaluatePowerLiveActivities(snapshot);
    }

    public void ApplyForegroundApp(ForegroundAppEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        _homeModule.UpdateForegroundApp(evt.ProcessName);
        _screenTimeModule.OnForegroundAppChanged(evt.ProcessName, evt.TimestampUtc);
        _homeModule.SyncActivitySummaries(_clipboardModule, _screenTimeModule);
    }

    public async Task ApplyClipboardCapturedAsync(ClipboardCapturedEvent captured)
    {
        ArgumentNullException.ThrowIfNull(captured);
        bool recorded = await _clipboardModule.RecordCaptureAsync(captured).ConfigureAwait(true);
        _homeModule.SyncActivitySummaries(_clipboardModule, _screenTimeModule);

        if (recorded)
        {
            (string glyph, string title, string? sub) = captured.Kind switch
            {
                ClipboardPayloadKind.Link => ("\uE71B", "Copied link", captured.SourceProcessName),
                ClipboardPayloadKind.Image => ("\uEB9F", "Copied image", captured.SourceProcessName),
                ClipboardPayloadKind.FileDrop => ("\uE8B7", $"Copied {captured.FilePaths?.Count ?? 0} file(s)", captured.SourceProcessName),
                _ => ("\uE77F", "Copied text", captured.SourceProcessName),
            };
            EnqueueLiveActivity(LiveActivityCategory.ClipboardCopied, glyph, title, sub);
        }
    }

    public void ApplyMediaSnapshot(MediaSessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        DateTimeOffset utcNow = DateTimeOffset.UtcNow;
        _lastMedia = snapshot;
        _homeModule.UpdateMediaSummary(snapshot);
        _mediaModule.ApplySnapshot(snapshot, utcNow);
        UpdateCollapsedLeftBadge();
        UpdateCollapsedMediaProgress(utcNow);
        EvaluateMediaLiveActivity(snapshot);
    }

    public void EnqueueLiveActivity(
        LiveActivityCategory category,
        string iconGlyph,
        string title,
        string? subtitle = null)
    {
        LiveActivityItem item = new(category, iconGlyph, title, subtitle, DateTimeOffset.UtcNow);
        if (_liveActivityQueue.TryEnqueue(item, _liveActivityPrefs))
        {
            SyncLiveActivityDisplay();
        }
    }

    public void ClearLiveActivities()
    {
        _liveActivityTimer.Stop();
        _liveActivityQueue.Clear();
        IsLiveActivityVisible = false;
    }

    private void OnLiveActivityTimerTick(object? sender, EventArgs e)
    {
        _liveActivityTimer.Stop();
        _liveActivityQueue.Advance(DateTimeOffset.UtcNow);
        SyncLiveActivityDisplay();
    }

    private void SyncLiveActivityDisplay()
    {
        LiveActivityItem? active = _liveActivityQueue.ActiveItem;
        if (active is null)
        {
            IsLiveActivityVisible = false;
            LiveActivityTitle = string.Empty;
            LiveActivitySubtitle = null;
            HasLiveActivitySubtitle = false;
            _liveActivityTimer.Stop();
            return;
        }

        LiveActivityGlyph = active.IconGlyph;
        LiveActivityTitle = active.Title;
        LiveActivitySubtitle = active.Subtitle;
        HasLiveActivitySubtitle = !string.IsNullOrWhiteSpace(active.Subtitle);
        IsLiveActivityVisible = true;

        TimeSpan remaining = _liveActivityQueue.GetRemainingActiveDuration(DateTimeOffset.UtcNow) ?? LiveActivityQueue.DisplayDuration;
        _liveActivityTimer.Interval = remaining > TimeSpan.FromMilliseconds(50)
            ? remaining
            : TimeSpan.FromMilliseconds(50);
        _liveActivityTimer.Start();
    }

    private void EvaluatePowerLiveActivities(SystemSnapshot snapshot)
    {
        if (!snapshot.Battery.IsAvailable || snapshot.Battery.Value is not { HasBattery: true } bat)
        {
            return;
        }

        if (_lastOnAcPower is null)
        {
            _lastOnAcPower = bat.IsOnAcPower;
            _lowBatteryAlerted = !bat.IsOnAcPower && bat.Percent is <= 20;
            return;
        }

        bool wasOnAc = _lastOnAcPower.Value;
        _lastOnAcPower = bat.IsOnAcPower;

        string percentText = bat.Percent.HasValue ? $"{bat.Percent.Value}%" : bat.StatusText;

        if (!wasOnAc && bat.IsOnAcPower)
        {
            _lowBatteryAlerted = false;
            EnqueueLiveActivity(LiveActivityCategory.PowerStateChanged, "\uE83E", "Charger plugged in", percentText);
            return;
        }

        if (wasOnAc && !bat.IsOnAcPower)
        {
            if (bat.Percent is <= 20)
            {
                _lowBatteryAlerted = true;
                EnqueueLiveActivity(LiveActivityCategory.PowerStateChanged, "\uE850", "Low battery", percentText);
            }
            else
            {
                EnqueueLiveActivity(LiveActivityCategory.PowerStateChanged, "\uE83F", "On battery", percentText);
            }

            return;
        }

        if (!bat.IsOnAcPower && bat.Percent is int pct)
        {
            if (pct <= 20 && !_lowBatteryAlerted)
            {
                _lowBatteryAlerted = true;
                EnqueueLiveActivity(LiveActivityCategory.PowerStateChanged, "\uE850", "Low battery", $"{pct}% remaining");
            }
            else if (pct >= 25)
            {
                _lowBatteryAlerted = false;
            }
        }
    }

    private void EvaluateMediaLiveActivity(MediaSessionSnapshot snapshot)
    {
        if (!_hasMediaToastBaseline)
        {
            _hasMediaToastBaseline = true;
            _lastMediaTitle = snapshot.Title;
            _lastMediaArtist = snapshot.Artist;
            return;
        }

        if (!snapshot.HasSession ||
            snapshot.State is not (MediaPlaybackState.Playing or MediaPlaybackState.Paused) ||
            string.IsNullOrWhiteSpace(snapshot.Title))
        {
            if (!snapshot.HasSession)
            {
                _lastMediaTitle = null;
                _lastMediaArtist = null;
            }

            return;
        }

        bool trackChanged = !string.Equals(_lastMediaTitle, snapshot.Title, StringComparison.Ordinal) ||
                            !string.Equals(_lastMediaArtist, snapshot.Artist, StringComparison.Ordinal);

        _lastMediaTitle = snapshot.Title;
        _lastMediaArtist = snapshot.Artist;

        if (trackChanged)
        {
            EnqueueLiveActivity(
                LiveActivityCategory.MediaTrackChanged,
                "\uE8D6",
                snapshot.Title,
                string.IsNullOrWhiteSpace(snapshot.Artist) ? "Now playing" : snapshot.Artist);
        }
    }

    public void ApplyNetworkAvailability(bool isOnline)
    {
        _weatherModule.SetOnline(isOnline);
        _convertersModule.SetOnline(isOnline);
        SyncModuleSummaries();
    }

    public async Task RefreshWeatherAsync()
    {
        await _weatherModule.RefreshForecastAsync().ConfigureAwait(true);
        SyncModuleSummaries();
    }

    public void ApplyClipboardStatus(string status)
    {
        if (!string.IsNullOrWhiteSpace(status))
        {
            ClipboardStatusText = status;
        }
    }

    public async Task ImportIcsFileAsync(string path)
    {
        await _calendarModule.ImportIcsFileAsync(path).ConfigureAwait(true);
        SyncModuleSummaries();
    }

    public async Task AddShelfFilesAsync(IEnumerable<string> paths)
    {
        await _shelfModule.AddFileReferencesAsync(paths).ConfigureAwait(true);
    }

    public void SyncModuleSummaries()
    {
        _homeModule.SyncModuleSummaries(_timersModule, _calendarModule, _notesModule);
        _homeModule.SyncActivitySummaries(_clipboardModule, _screenTimeModule);
        _homeModule.SyncWeatherSummary(_weatherModule);
    }

    private void UpdateCollapsedLeftBadge()
    {
        string leftLabel;
        if (_lastMedia.HasSession &&
            _lastMedia.State == MediaPlaybackState.Playing &&
            !string.IsNullOrWhiteSpace(_lastMedia.Title))
        {
            leftLabel = _lastMedia.Title;
        }
        else if (_timersModule.HasActiveTimer)
        {
            leftLabel = _timersModule.HomeFocusSummary;
        }
        else
        {
            leftLabel = "DeskDot";
        }

        if (!string.Equals(CollapsedLeftLabel, leftLabel, StringComparison.Ordinal))
        {
            CollapsedLeftLabel = leftLabel;
        }
    }

    private void UpdateCollapsedMediaProgress(DateTimeOffset utcNow)
    {
        if (!_lastMedia.HasSession ||
            _lastMedia.State != MediaPlaybackState.Playing ||
            _lastMedia.Duration <= TimeSpan.Zero)
        {
            ShowCollapsedMediaProgress = false;
            CollapsedMediaProgressFraction = 0.0;
            return;
        }

        TimeSpan elapsedSinceUpdate = utcNow > _lastMedia.LastUpdatedUtc
            ? utcNow - _lastMedia.LastUpdatedUtc
            : TimeSpan.Zero;
        TimeSpan estimatedPos = _lastMedia.Position + elapsedSinceUpdate;
        double fraction = Math.Clamp(estimatedPos.TotalSeconds / _lastMedia.Duration.TotalSeconds, 0.0, 1.0);

        ShowCollapsedMediaProgress = true;
        if (Math.Abs(CollapsedMediaProgressFraction - fraction) >= 0.005)
        {
            CollapsedMediaProgressFraction = fraction;
        }
    }

    private void RebuildOrderedModules(AppSettings settings)
    {
        List<IModule> ordered = [];

        foreach (string id in settings.ModuleOrder)
        {
            IModule? match = _allImplementedModules.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
            if (match is null)
            {
                continue;
            }

            bool enabled = !settings.EnabledModules.TryGetValue(id, out bool isEnabled) || isEnabled;
            match.IsEnabled = string.Equals(id, ModuleIds.Home, StringComparison.Ordinal) || enabled;
            if (match.IsEnabled)
            {
                match.Order = ordered.Count;
                ordered.Add(match);
            }
        }

        Modules.Clear();
        foreach (IModule module in ordered)
        {
            Modules.Add(module);
        }

        if (!Modules.Contains(SelectedModule))
        {
            SelectedModule = _homeModule;
        }
    }

    [RelayCommand]
    private void ToggleExpand() => ExpandToggleRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Collapse() => CollapseRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenSettings() => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void TogglePause() => TogglePauseRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void HideOverlay() => HideOverlayRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void RequestImportIcs() => SelectIcsFileRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void RequestAddShelfFiles() => SelectShelfFilesRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void SelectModule(IModule? module)
    {
        if (module is null || !module.IsEnabled)
        {
            return;
        }

        SelectedModule = module;
        SyncModuleSummaries();
        _ = module.OnActivatedAsync();
    }
}
