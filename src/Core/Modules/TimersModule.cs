using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Engine;

namespace DeskDot.Core.Modules;

public sealed partial class TimerItemViewModel : ObservableObject
{
    public TimerItemViewModel(Guid id, string label, TimerKind kind)
    {
        Id = id;
        _label = label;
        Kind = kind;
    }

    public Guid Id { get; }

    public TimerKind Kind { get; }

    [ObservableProperty]
    private string _label;

    [ObservableProperty]
    private string _remainingText = "00:00";

    [ObservableProperty]
    private bool _isRunning;

    public string ToggleLabel => IsRunning ? "Pause" : "Start";

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(ToggleLabel));
    }
}

public sealed partial class TimersModule : ObservableObject, IModule
{
    private readonly TimerEngine _engine;
    private readonly Action? _playAlertSound;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 3;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private bool _hasTimers;

    [ObservableProperty]
    private string _customLabel = string.Empty;

    [ObservableProperty]
    private string _customMinutesText = "10";

    [ObservableProperty]
    private string? _inputErrorMessage;

    [ObservableProperty]
    private string _stopwatchText = "00:00.0";

    [ObservableProperty]
    private bool _isStopwatchRunning;

    [ObservableProperty]
    private string? _lastCompletedBanner;

    [ObservableProperty]
    private string _homeFocusSummary = "No active focus timer";

    [ObservableProperty]
    private bool _hasActiveTimer;

    public TimersModule(TimerEngine engine, Action? playAlertSound = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _playAlertSound = playAlertSound;

        Timers = [];
        StopwatchLaps = [];

        _engine.TimersChanged += (_, _) => SyncFromEngine();
        _engine.TimerCompleted += OnEngineTimerCompleted;
    }

    public event EventHandler<ActiveTimerState>? TimerCompletedAlert;

    public string Id => ModuleIds.Timers;

    public string DisplayName => "Timers";

    public string IconGlyph => "\uE916";

    public ObservableCollection<TimerItemViewModel> Timers { get; }

    public ObservableCollection<string> StopwatchLaps { get; }

    public string StopwatchToggleText => IsStopwatchRunning ? "Pause" : "Start";

    partial void OnIsStopwatchRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(StopwatchToggleText));
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        SyncFromEngine();
        RefreshLiveCounters();
        return Task.CompletedTask;
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        RefreshLiveCounters();
        return Task.CompletedTask;
    }

    public void RefreshLiveCounters()
    {
        long nowTs = Stopwatch.GetTimestamp();
        var states = _engine.GetSnapshot();

        foreach (TimerItemViewModel vm in Timers)
        {
            foreach (ActiveTimerState state in states)
            {
                if (state.Id == vm.Id)
                {
                    vm.IsRunning = state.IsRunning;
                    vm.RemainingText = FormatDuration(state.GetRemaining(nowTs));
                    break;
                }
            }
        }

        TimeSpan swElapsed = _engine.StopwatchSession.GetElapsed(nowTs);
        string swText = FormatStopwatch(swElapsed);
        if (!string.Equals(StopwatchText, swText, StringComparison.Ordinal))
        {
            StopwatchText = swText;
        }

        IsStopwatchRunning = _engine.StopwatchSession.IsRunning;
        UpdateHomeSummary(states, nowTs);
    }

    [RelayCommand]
    private async Task StartFocus25Async()
    {
        InputErrorMessage = null;
        await _engine.CreateAndStartAsync("Focus (25m)", TimerKind.Focus, TimeSpan.FromMinutes(25)).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task StartBreak5Async()
    {
        InputErrorMessage = null;
        await _engine.CreateAndStartAsync("Short Break", TimerKind.ShortBreak, TimeSpan.FromMinutes(5)).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task StartLong15Async()
    {
        InputErrorMessage = null;
        await _engine.CreateAndStartAsync("Long Break", TimerKind.LongBreak, TimeSpan.FromMinutes(15)).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AddCustomTimerAsync()
    {
        if (!double.TryParse(CustomMinutesText, NumberStyles.Float, CultureInfo.CurrentCulture, out double minutes) ||
            minutes <= 0 ||
            minutes > 1440)
        {
            InputErrorMessage = "Enter minutes between 0.1 and 1440.";
            return;
        }

        InputErrorMessage = null;
        string label = string.IsNullOrWhiteSpace(CustomLabel)
            ? $"Countdown ({minutes:G}m)"
            : CustomLabel.Trim();

        await _engine.CreateAndStartAsync(label, TimerKind.Countdown, TimeSpan.FromMinutes(minutes)).ConfigureAwait(true);
        CustomLabel = string.Empty;
    }

    [RelayCommand]
    private async Task ToggleTimerAsync(TimerItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.IsRunning)
        {
            await _engine.PauseAsync(item.Id).ConfigureAwait(true);
        }
        else
        {
            await _engine.StartOrResumeAsync(item.Id).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task ResetTimerAsync(TimerItemViewModel? item)
    {
        if (item is not null)
        {
            await _engine.ResetAsync(item.Id).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task RemoveTimerAsync(TimerItemViewModel? item)
    {
        if (item is not null)
        {
            await _engine.RemoveAsync(item.Id).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void ToggleStopwatch()
    {
        if (_engine.StopwatchSession.IsRunning)
        {
            _engine.StopwatchSession.Pause();
        }
        else
        {
            _engine.StopwatchSession.Start();
        }

        RefreshLiveCounters();
    }

    [RelayCommand]
    private void LapStopwatch()
    {
        if (_engine.StopwatchSession.IsRunning || _engine.StopwatchSession.GetElapsed() > TimeSpan.Zero)
        {
            StopwatchLaps.Insert(0, $"Lap {StopwatchLaps.Count + 1}: {FormatStopwatch(_engine.StopwatchSession.GetElapsed())}");
            if (StopwatchLaps.Count > 12)
            {
                StopwatchLaps.RemoveAt(StopwatchLaps.Count - 1);
            }
        }
    }

    [RelayCommand]
    private void ResetStopwatch()
    {
        _engine.StopwatchSession.Reset();
        StopwatchLaps.Clear();
        RefreshLiveCounters();
    }

    [RelayCommand]
    private void DismissCompletionBanner()
    {
        LastCompletedBanner = null;
    }

    public void SyncFromEngine()
    {
        var states = _engine.GetSnapshot();
        long nowTs = Stopwatch.GetTimestamp();

        Timers.Clear();
        foreach (ActiveTimerState state in states)
        {
            TimerItemViewModel vm = new(state.Id, state.Label, state.Kind)
            {
                IsRunning = state.IsRunning,
                RemainingText = FormatDuration(state.GetRemaining(nowTs)),
            };
            Timers.Add(vm);
        }

        HasTimers = Timers.Count > 0;
        UpdateHomeSummary(states, nowTs);
    }

    private void OnEngineTimerCompleted(object? sender, ActiveTimerState completed)
    {
        _playAlertSound?.Invoke();
        LastCompletedBanner = $"Completed: {completed.Label} ({DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture)})";
        TimerCompletedAlert?.Invoke(this, completed);
        SyncFromEngine();
    }

    private void UpdateHomeSummary(System.Collections.Generic.IReadOnlyList<ActiveTimerState> states, long nowTs)
    {
        ActiveTimerState? running = null;
        foreach (ActiveTimerState state in states)
        {
            if (state.IsRunning)
            {
                running = state;
                break;
            }
        }

        if (running is not null)
        {
            HasActiveTimer = true;
            HomeFocusSummary = $"{running.Label}: {FormatDuration(running.GetRemaining(nowTs))}";
        }
        else if (states.Count > 0)
        {
            HasActiveTimer = false;
            HomeFocusSummary = $"{states[0].Label} (paused)";
        }
        else
        {
            HasActiveTimer = false;
            HomeFocusSummary = "No active focus timer";
        }
    }

    public static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        int totalSeconds = (int)Math.Ceiling(span.TotalSeconds);
        TimeSpan rounded = TimeSpan.FromSeconds(totalSeconds);
        return rounded.TotalHours >= 1
            ? $"{(int)rounded.TotalHours:D2}:{rounded.Minutes:D2}:{rounded.Seconds:D2}"
            : $"{rounded.Minutes:D2}:{rounded.Seconds:D2}";
    }

    private static string FormatStopwatch(TimeSpan elapsed)
    {
        int tenths = elapsed.Milliseconds / 100;
        return elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}.{tenths}"
            : $"{elapsed.Minutes:D2}:{elapsed.Seconds:D2}.{tenths}";
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
