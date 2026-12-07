using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace DeskDot.Core.Engine;

public interface ISystemMetricsSampler
{
    void ResetBaselines();

    SystemSnapshot Sample(bool isOnline, RingBuffer<double> cpuHistory, RingBuffer<double> ramHistory, RingBuffer<double> diskHistory, RingBuffer<double> networkHistory);
}

public sealed class WeatherRefreshTracker
{
    private static readonly TimeSpan s_refreshInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_staleThreshold = TimeSpan.FromMinutes(25);

    public DateTimeOffset? LastSuccessUtc { get; private set; }

    public DateTimeOffset? LastSuccessLocal { get; private set; }

    public bool LastFetchFailed { get; private set; }

    public string UpdatedLabel => LastSuccessLocal.HasValue
        ? $"Updated {LastSuccessLocal.Value.ToString("HH:mm", CultureInfo.CurrentCulture)}"
        : "Not updated yet";

    public bool IsStale(DateTimeOffset utcNow, bool isOnline)
    {
        if (!LastSuccessUtc.HasValue)
        {
            return false;
        }

        if (!isOnline || LastFetchFailed)
        {
            return true;
        }

        return (utcNow - LastSuccessUtc.Value) >= s_staleThreshold;
    }

    public bool ShouldRefreshOnExpand(DateTimeOffset utcNow, bool isOnline)
    {
        if (!isOnline)
        {
            return false;
        }

        if (!LastSuccessUtc.HasValue)
        {
            return true;
        }

        return (utcNow - LastSuccessUtc.Value) >= s_refreshInterval;
    }

    public bool ShouldRefreshScheduled(DateTimeOffset utcNow, bool isOnline)
    {
        if (!isOnline || !LastSuccessUtc.HasValue)
        {
            return false;
        }

        return (utcNow - LastSuccessUtc.Value) >= s_refreshInterval;
    }

    public void RecordSuccess(DateTimeOffset utcNow, DateTimeOffset localNow)
    {
        LastSuccessUtc = utcNow;
        LastSuccessLocal = localNow;
        LastFetchFailed = false;
    }

    public void RecordFailure()
    {
        LastFetchFailed = true;
    }
}

public sealed class RealTimeCoordinator : IAsyncDisposable
{
    private readonly ISystemMetricsSampler _sampler;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly RingBuffer<double> _cpuHistory = new(60);
    private readonly RingBuffer<double> _ramHistory = new(60);
    private readonly RingBuffer<double> _diskHistory = new(60);
    private readonly RingBuffer<double> _networkHistory = new(60);
    private readonly object _sampleLock = new();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);

    private CancellationTokenSource? _cts;
    private Task? _telemetryTask;
    private Task? _clockTask;

    private volatile bool _isExpanded;
    private volatile bool _isVisible = true;
    private volatile bool _isLocked;
    private volatile bool _isSuspended;
    private volatile bool _isMonitoringPaused;
    private volatile bool _isOnline = true;
    private bool _disposed;

    public RealTimeCoordinator(
        ISystemMetricsSampler sampler,
        bool initialOnlineState = true,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _sampler = sampler ?? throw new ArgumentNullException(nameof(sampler));
        _isOnline = initialOnlineState;
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
    }

    public event EventHandler<SystemSnapshot>? SystemSnapshotUpdated;

    public event EventHandler<DateTimeOffset>? ClockSecondTicked;

    public event EventHandler? WeatherRefreshRequested;

    public WeatherRefreshTracker WeatherTracker { get; } = new();

    public bool IsPollingPaused => !_isVisible || _isLocked || _isSuspended || _isMonitoringPaused;

    public bool IsExpanded => _isExpanded;

    public bool IsOnline => _isOnline;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_cts is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _telemetryTask = Task.Run(() => RunTelemetryLoopAsync(_cts.Token));
        _clockTask = Task.Run(() => RunClockLoopAsync(_cts.Token));
    }

    public void SetExpanded(bool expanded)
    {
        bool changed = _isExpanded != expanded;
        _isExpanded = expanded;
        if (changed)
        {
            if (expanded && WeatherTracker.ShouldRefreshOnExpand(_utcNow(), _isOnline))
            {
                WeatherRefreshRequested?.Invoke(this, EventArgs.Empty);
            }

            WakeTelemetryLoop();
        }
    }

    public void SetVisible(bool visible)
    {
        bool wasPaused = IsPollingPaused;
        _isVisible = visible;
        if (wasPaused && !IsPollingPaused)
        {
            _sampler.ResetBaselines();
            WakeTelemetryLoop();
        }
    }

    public void SetLocked(bool locked)
    {
        bool wasPaused = IsPollingPaused;
        _isLocked = locked;
        if (wasPaused && !IsPollingPaused)
        {
            _sampler.ResetBaselines();
            WakeTelemetryLoop();
        }
    }

    public void SetSuspended(bool suspended)
    {
        bool wasPaused = IsPollingPaused;
        _isSuspended = suspended;
        if (suspended)
        {
            _sampler.ResetBaselines();
        }
        else if (wasPaused && !IsPollingPaused)
        {
            _sampler.ResetBaselines();
            WakeTelemetryLoop();
        }
    }

    public void SetMonitoringPaused(bool paused)
    {
        bool wasPaused = IsPollingPaused;
        _isMonitoringPaused = paused;
        if (wasPaused && !IsPollingPaused)
        {
            _sampler.ResetBaselines();
            WakeTelemetryLoop();
        }
    }

    public void SetOnline(bool isOnline)
    {
        bool becameOnline = !_isOnline && isOnline;
        _isOnline = isOnline;
        _sampler.ResetBaselines();
        if (!IsPollingPaused)
        {
            WakeTelemetryLoop();
        }

        if (becameOnline && WeatherTracker.ShouldRefreshOnExpand(_utcNow(), isOnline: true))
        {
            WeatherRefreshRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    public SystemSnapshot CaptureSingleSampleNow()
    {
        lock (_sampleLock)
        {
            return _sampler.Sample(_isOnline, _cpuHistory, _ramHistory, _diskHistory, _networkHistory);
        }
    }

    private void WakeTelemetryLoop()
    {
        try
        {
            if (_wakeSignal.CurrentCount == 0)
            {
                _wakeSignal.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // Already signaled.
        }
        catch (ObjectDisposedException)
        {
            // Disposing.
        }
    }

    private async Task RunTelemetryLoopAsync(CancellationToken cancellationToken)
    {
        // Initial delay allows baseline deltas to settle cleanly.
        try
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            if (!IsPollingPaused)
            {
                SystemSnapshot snapshot = CaptureSingleSampleNow();
                SystemSnapshotUpdated?.Invoke(this, snapshot);

                if (WeatherTracker.ShouldRefreshScheduled(_utcNow(), _isOnline))
                {
                    WeatherRefreshRequested?.Invoke(this, EventArgs.Empty);
                }
            }

            int intervalMs = IsPollingPaused
                ? 5000
                : (_isExpanded ? 1000 : 5000);

            try
            {
                await _wakeSignal.WaitAsync(intervalMs, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunClockLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            DateTimeOffset utcNow = _utcNow();
            int msUntilNextSecond = 1000 - utcNow.Millisecond;
            if (msUntilNextSecond < 25)
            {
                msUntilNextSecond += 1000;
            }

            try
            {
                await Task.Delay(msUntilNextSecond, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (!_isLocked && !_isSuspended)
            {
                ClockSecondTicked?.Invoke(this, _utcNow().ToLocalTime());
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            WakeTelemetryLoop();

            if (_telemetryTask is not null)
            {
                try
                {
                    await _telemetryTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected on shutdown.
                }
            }

            if (_clockTask is not null)
            {
                try
                {
                    await _clockTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected on shutdown.
                }
            }

            _cts.Dispose();
            _cts = null;
        }

        _wakeSignal.Dispose();
    }
}
