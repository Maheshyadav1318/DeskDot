using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using DeskDot.Core.Storage;

namespace DeskDot.Core.Engine;

public enum TimerKind
{
    Focus = 0,
    ShortBreak = 1,
    LongBreak = 2,
    Countdown = 3,
}

public sealed class PersistedTimerRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Label { get; set; } = "Timer";

    public TimerKind Kind { get; set; } = TimerKind.Countdown;

    public double TotalDurationSeconds { get; set; }

    public bool IsRunning { get; set; }

    public DateTimeOffset? TargetEndUtc { get; set; }

    public double RemainingSecondsWhenPaused { get; set; }
}

public sealed class TimerStoreState
{
    public int SchemaVersion { get; set; } = 1;

    public List<PersistedTimerRecord> Timers { get; set; } = [];
}

public sealed class ActiveTimerState
{
    private long _startTimestamp;
    private double _baselineRemainingSeconds;

    public ActiveTimerState(PersistedTimerRecord record, DateTimeOffset nowUtc, long currentTimestamp)
    {
        Id = record.Id;
        Label = record.Label;
        Kind = record.Kind;
        TotalDurationSeconds = Math.Max(1.0, record.TotalDurationSeconds);
        IsRunning = record.IsRunning;

        if (record.IsRunning && record.TargetEndUtc.HasValue)
        {
            double remaining = (record.TargetEndUtc.Value - nowUtc).TotalSeconds;
            TargetEndUtc = record.TargetEndUtc;
            _baselineRemainingSeconds = Math.Max(0.0, remaining);
            _startTimestamp = currentTimestamp;
            RemainingSecondsWhenPaused = _baselineRemainingSeconds;
        }
        else
        {
            TargetEndUtc = null;
            RemainingSecondsWhenPaused = Math.Clamp(record.RemainingSecondsWhenPaused, 0.0, TotalDurationSeconds);
            _baselineRemainingSeconds = RemainingSecondsWhenPaused;
            _startTimestamp = 0;
        }
    }

    public Guid Id { get; }

    public string Label { get; set; }

    public TimerKind Kind { get; }

    public double TotalDurationSeconds { get; }

    public bool IsRunning { get; private set; }

    public DateTimeOffset? TargetEndUtc { get; private set; }

    public double RemainingSecondsWhenPaused { get; private set; }

    public TimeSpan GetRemaining(long currentTimestamp)
    {
        if (!IsRunning)
        {
            return TimeSpan.FromSeconds(RemainingSecondsWhenPaused);
        }

        double elapsed = Stopwatch.GetElapsedTime(_startTimestamp, currentTimestamp).TotalSeconds;
        double remaining = Math.Max(0.0, _baselineRemainingSeconds - elapsed);
        return TimeSpan.FromSeconds(remaining);
    }

    public void StartOrResume(DateTimeOffset nowUtc, long currentTimestamp)
    {
        if (IsRunning)
        {
            return;
        }

        double remaining = RemainingSecondsWhenPaused > 0 ? RemainingSecondsWhenPaused : TotalDurationSeconds;
        _baselineRemainingSeconds = remaining;
        _startTimestamp = currentTimestamp;
        TargetEndUtc = nowUtc.AddSeconds(remaining);
        IsRunning = true;
    }

    public void Pause(long currentTimestamp)
    {
        if (!IsRunning)
        {
            return;
        }

        RemainingSecondsWhenPaused = GetRemaining(currentTimestamp).TotalSeconds;
        IsRunning = false;
        TargetEndUtc = null;
        _startTimestamp = 0;
    }

    public void Reset()
    {
        IsRunning = false;
        TargetEndUtc = null;
        RemainingSecondsWhenPaused = TotalDurationSeconds;
        _baselineRemainingSeconds = TotalDurationSeconds;
        _startTimestamp = 0;
    }

    public PersistedTimerRecord ToPersistedRecord(long currentTimestamp) => new()
    {
        Id = Id,
        Label = Label,
        Kind = Kind,
        TotalDurationSeconds = TotalDurationSeconds,
        IsRunning = IsRunning,
        TargetEndUtc = IsRunning ? TargetEndUtc : null,
        RemainingSecondsWhenPaused = IsRunning ? GetRemaining(currentTimestamp).TotalSeconds : RemainingSecondsWhenPaused,
    };
}

public sealed class HighPrecisionStopwatch
{
    private TimeSpan _accumulated = TimeSpan.Zero;
    private long _startedTimestamp;
    private bool _isRunning;

    public bool IsRunning => _isRunning;

    public TimeSpan GetElapsed(long? currentTimestamp = null)
    {
        if (!_isRunning)
        {
            return _accumulated;
        }

        long now = currentTimestamp ?? Stopwatch.GetTimestamp();
        return _accumulated + Stopwatch.GetElapsedTime(_startedTimestamp, now);
    }

    public void Start(long? currentTimestamp = null)
    {
        if (_isRunning)
        {
            return;
        }

        _startedTimestamp = currentTimestamp ?? Stopwatch.GetTimestamp();
        _isRunning = true;
    }

    public void Pause(long? currentTimestamp = null)
    {
        if (!_isRunning)
        {
            return;
        }

        long now = currentTimestamp ?? Stopwatch.GetTimestamp();
        _accumulated += Stopwatch.GetElapsedTime(_startedTimestamp, now);
        _isRunning = false;
    }

    public void Reset()
    {
        _accumulated = TimeSpan.Zero;
        _startedTimestamp = 0;
        _isRunning = false;
    }
}

public sealed class TimerEngine : IDisposable
{
    private readonly JsonFileStore<TimerStoreState> _store;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<long> _timestamp;
    private readonly List<ActiveTimerState> _timers = [];
    private readonly object _lock = new();
    private bool _disposed;

    public TimerEngine(
        AppPaths paths,
        Func<DateTimeOffset>? utcNowProvider = null,
        Func<long>? timestampProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _store = new JsonFileStore<TimerStoreState>(paths.TimersFilePath);
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _timestamp = timestampProvider ?? Stopwatch.GetTimestamp;
    }

    public event EventHandler<ActiveTimerState>? TimerCompleted;

    public event EventHandler? TimersChanged;

    public HighPrecisionStopwatch StopwatchSession { get; } = new();

    public IReadOnlyList<ActiveTimerState> GetSnapshot()
    {
        lock (_lock)
        {
            return [.. _timers];
        }
    }

    public ActiveTimerState? GetPrimaryRunningTimer()
    {
        lock (_lock)
        {
            foreach (ActiveTimerState timer in _timers)
            {
                if (timer.IsRunning)
                {
                    return timer;
                }
            }

            return _timers.Count > 0 ? _timers[0] : null;
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        JsonLoadResult<TimerStoreState> loaded = await _store
            .LoadAsync(static () => new TimerStoreState(), cancellationToken)
            .ConfigureAwait(true);

        DateTimeOffset nowUtc = _utcNow();
        long ts = _timestamp();
        List<ActiveTimerState> completedOnRestore = [];

        lock (_lock)
        {
            _timers.Clear();
            foreach (PersistedTimerRecord record in loaded.Value.Timers)
            {
                ActiveTimerState state = new(record, nowUtc, ts);
                if (state.IsRunning && state.GetRemaining(ts) <= TimeSpan.Zero)
                {
                    state.Pause(ts);
                    state.Reset();
                    completedOnRestore.Add(state);
                }

                _timers.Add(state);
            }
        }

        if (completedOnRestore.Count > 0)
        {
            await PersistAsync(cancellationToken).ConfigureAwait(true);
            foreach (ActiveTimerState finished in completedOnRestore)
            {
                TimerCompleted?.Invoke(this, finished);
            }
        }

        TimersChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<ActiveTimerState> CreateAndStartAsync(
        string label,
        TimerKind kind,
        TimeSpan duration,
        bool autoStart = true,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        double seconds = Math.Max(1.0, duration.TotalSeconds);
        DateTimeOffset nowUtc = _utcNow();
        long ts = _timestamp();

        PersistedTimerRecord record = new()
        {
            Id = Guid.NewGuid(),
            Label = string.IsNullOrWhiteSpace(label) ? kind.ToString() : label.Trim(),
            Kind = kind,
            TotalDurationSeconds = seconds,
            IsRunning = autoStart,
            TargetEndUtc = autoStart ? nowUtc.AddSeconds(seconds) : null,
            RemainingSecondsWhenPaused = seconds,
        };

        ActiveTimerState state = new(record, nowUtc, ts);
        lock (_lock)
        {
            _timers.Add(state);
        }

        await PersistAsync(cancellationToken).ConfigureAwait(true);
        TimersChanged?.Invoke(this, EventArgs.Empty);
        return state;
    }

    public async Task StartOrResumeAsync(Guid timerId, CancellationToken cancellationToken = default)
    {
        DateTimeOffset nowUtc = _utcNow();
        long ts = _timestamp();

        lock (_lock)
        {
            ActiveTimerState? target = FindLocked(timerId);
            target?.StartOrResume(nowUtc, ts);
        }

        await PersistAsync(cancellationToken).ConfigureAwait(true);
        TimersChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task PauseAsync(Guid timerId, CancellationToken cancellationToken = default)
    {
        long ts = _timestamp();
        lock (_lock)
        {
            ActiveTimerState? target = FindLocked(timerId);
            target?.Pause(ts);
        }

        await PersistAsync(cancellationToken).ConfigureAwait(true);
        TimersChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ResetAsync(Guid timerId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            ActiveTimerState? target = FindLocked(timerId);
            target?.Reset();
        }

        await PersistAsync(cancellationToken).ConfigureAwait(true);
        TimersChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task RemoveAsync(Guid timerId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            _timers.RemoveAll(t => t.Id == timerId);
        }

        await PersistAsync(cancellationToken).ConfigureAwait(true);
        TimersChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            _timers.Clear();
        }

        StopwatchSession.Reset();
        await PersistAsync(cancellationToken).ConfigureAwait(true);
        TimersChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task EvaluateCompletionsAsync(CancellationToken cancellationToken = default)
    {
        long ts = _timestamp();
        List<ActiveTimerState> newlyCompleted = [];

        lock (_lock)
        {
            foreach (ActiveTimerState timer in _timers)
            {
                if (timer.IsRunning && timer.GetRemaining(ts) <= TimeSpan.Zero)
                {
                    timer.Pause(ts);
                    timer.Reset();
                    newlyCompleted.Add(timer);
                }
            }
        }

        if (newlyCompleted.Count > 0)
        {
            await PersistAsync(cancellationToken).ConfigureAwait(true);
            foreach (ActiveTimerState completed in newlyCompleted)
            {
                TimerCompleted?.Invoke(this, completed);
            }

            TimersChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private ActiveTimerState? FindLocked(Guid id)
    {
        foreach (ActiveTimerState timer in _timers)
        {
            if (timer.Id == id)
            {
                return timer;
            }
        }

        return null;
    }

    private async Task PersistAsync(CancellationToken cancellationToken)
    {
        long ts = _timestamp();
        TimerStoreState data = new();
        lock (_lock)
        {
            foreach (ActiveTimerState timer in _timers)
            {
                data.Timers.Add(timer.ToPersistedRecord(ts));
            }
        }

        await _store.SaveAsync(data, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _store.Dispose();
    }
}
