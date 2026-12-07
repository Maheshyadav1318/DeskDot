using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskDot.Core.Storage;

namespace DeskDot.Core.Modules;

public sealed class ScreenTimeDailyRecord
{
    public string DateKey { get; set; } = string.Empty;

    public Dictionary<string, double> ProcessSeconds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ScreenTimeStoreData
{
    public int SchemaVersion { get; set; } = 1;

    public List<ScreenTimeDailyRecord> Days { get; set; } = [];
}

public sealed record TopAppUsageItem(
    string ProcessName,
    string DurationText,
    string ShareText,
    double ShareFraction);

public sealed record DailyUsageBarItem(
    string DayLabel,
    string DateKey,
    string DurationText,
    double TotalSeconds,
    double HeightRatio,
    double ScaledHeightPx);

public sealed partial class ScreenTimeModule : ObservableObject, IModule, IDisposable
{
    private const double MaxChartBarHeightPx = 44.0;
    private static readonly TimeSpan s_checkpointInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_maxSingleSegment = TimeSpan.FromHours(12);

    private readonly JsonFileStore<ScreenTimeStoreData> _store;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly TimeZoneInfo _timeZone;
    private readonly Dictionary<string, ScreenTimeDailyRecord> _daysByKey = new(StringComparer.Ordinal);

    private string? _activeProcessName;
    private DateTimeOffset? _segmentStartedUtc;
    private DateTimeOffset _lastSavedUtc = DateTimeOffset.MinValue;
    private bool _dirty;
    private bool _disposed;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 12;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private bool _isMonitoringPaused;

    [ObservableProperty]
    private string _todayTotalText = "0m";

    [ObservableProperty]
    private string _homeSummaryText = "Tracking foreground apps...";

    [ObservableProperty]
    private string _activeAppText = "Waiting for active window";

    [ObservableProperty]
    private bool _hasTodayUsage;

    [ObservableProperty]
    private string? _statusMessage;

    public ScreenTimeModule(
        AppPaths paths,
        Func<DateTimeOffset>? utcNowProvider = null,
        TimeZoneInfo? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _store = new JsonFileStore<ScreenTimeStoreData>(paths.ScreenTimeFilePath);
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _timeZone = timeZone ?? TimeZoneInfo.Local;
        TopApps = [];
        SevenDayBars = [];
    }

    public string Id => ModuleIds.ScreenTime;

    public string DisplayName => "Screen Time";

    public string IconGlyph => "\uE9D9";

    public ObservableCollection<TopAppUsageItem> TopApps { get; }

    public ObservableCollection<DailyUsageBarItem> SevenDayBars { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        JsonLoadResult<ScreenTimeStoreData> loaded = await _store
            .LoadAsync(static () => new ScreenTimeStoreData(), cancellationToken)
            .ConfigureAwait(true);

        _daysByKey.Clear();
        foreach (ScreenTimeDailyRecord day in loaded.Value.Days)
        {
            if (!string.IsNullOrWhiteSpace(day.DateKey))
            {
                day.ProcessSeconds ??= new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                _daysByKey[day.DateKey] = day;
            }
        }

        PruneOldDays();
        if (!string.IsNullOrEmpty(loaded.WarningMessage))
        {
            StatusMessage = loaded.WarningMessage;
        }

        RefreshVisualSummaries(_utcNow());
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        AdvanceTick(_utcNow(), refreshUi: true);
        return Task.CompletedTask;
    }

    public void OnForegroundAppChanged(string processName, DateTimeOffset timestampUtc)
    {
        if (_disposed || IsMonitoringPaused || string.IsNullOrWhiteSpace(processName))
        {
            return;
        }

        string normalized = processName.Trim();
        CommitActiveSegment(timestampUtc);

        _activeProcessName = normalized;
        _segmentStartedUtc = timestampUtc;
        ActiveAppText = normalized;
        RefreshVisualSummaries(timestampUtc);
    }

    public void AdvanceTick(DateTimeOffset utcNow, bool refreshUi)
    {
        if (_disposed)
        {
            return;
        }

        if (!IsMonitoringPaused && _activeProcessName is not null && _segmentStartedUtc.HasValue)
        {
            CommitActiveSegment(utcNow);
            _segmentStartedUtc = utcNow;
        }

        if (_dirty && (utcNow - _lastSavedUtc) >= s_checkpointInterval)
        {
            _lastSavedUtc = utcNow;
            _ = SaveNowAsync();
        }

        if (refreshUi)
        {
            RefreshVisualSummaries(utcNow);
        }
        else
        {
            UpdateHomeSummaryOnly(utcNow);
        }
    }

    public async Task PauseTrackingAsync(DateTimeOffset utcNow, CancellationToken cancellationToken = default)
    {
        CommitActiveSegment(utcNow);
        _activeProcessName = null;
        _segmentStartedUtc = null;
        ActiveAppText = IsMonitoringPaused ? "Tracking paused" : "Session inactive";
        RefreshVisualSummaries(utcNow);
        await SaveNowAsync(cancellationToken).ConfigureAwait(true);
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        _daysByKey.Clear();
        _activeProcessName = null;
        _segmentStartedUtc = null;
        _dirty = false;
        ActiveAppText = IsMonitoringPaused ? "Tracking paused" : "Waiting for active window";
        RefreshVisualSummaries(_utcNow());
        await SaveNowAsync(cancellationToken).ConfigureAwait(true);
    }

    public async Task SaveNowAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            PruneOldDays();
            ScreenTimeStoreData data = new()
            {
                Days = _daysByKey.Values
                    .OrderBy(static d => d.DateKey, StringComparer.Ordinal)
                    .ToList(),
            };
            await _store.SaveAsync(data, cancellationToken).ConfigureAwait(false);
            _dirty = false;
            _lastSavedUtc = _utcNow();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Unable to save screen time: {ex.Message}";
        }
    }

    private void CommitActiveSegment(DateTimeOffset endUtc)
    {
        if (_activeProcessName is null || !_segmentStartedUtc.HasValue)
        {
            return;
        }

        DateTimeOffset startUtc = _segmentStartedUtc.Value;
        if (endUtc <= startUtc)
        {
            return;
        }

        TimeSpan elapsed = endUtc - startUtc;
        if (elapsed > s_maxSingleSegment)
        {
            startUtc = endUtc - s_maxSingleSegment;
        }

        DateTimeOffset cursor = startUtc;
        while (cursor < endUtc)
        {
            DateTimeOffset localCursor = TimeZoneInfo.ConvertTime(cursor, _timeZone);
            DateTime nextLocalMidnight = localCursor.Date.AddDays(1);
            if (_timeZone.IsInvalidTime(nextLocalMidnight))
            {
                nextLocalMidnight = nextLocalMidnight.AddHours(1);
            }

            DateTimeOffset nextBoundaryUtc = new(
                TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(nextLocalMidnight, DateTimeKind.Unspecified), _timeZone),
                TimeSpan.Zero);

            DateTimeOffset sliceEnd = endUtc < nextBoundaryUtc ? endUtc : nextBoundaryUtc;
            double seconds = (sliceEnd - cursor).TotalSeconds;
            if (seconds > 0.0)
            {
                string key = localCursor.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!_daysByKey.TryGetValue(key, out ScreenTimeDailyRecord? record))
                {
                    record = new ScreenTimeDailyRecord { DateKey = key };
                    _daysByKey[key] = record;
                }

                record.ProcessSeconds.TryGetValue(_activeProcessName, out double prev);
                record.ProcessSeconds[_activeProcessName] = prev + seconds;
                _dirty = true;
            }

            if (sliceEnd <= cursor)
            {
                break;
            }

            cursor = sliceEnd;
        }
    }

    private void UpdateHomeSummaryOnly(DateTimeOffset utcNow)
    {
        DateTime localDate = TimeZoneInfo.ConvertTime(utcNow, _timeZone).Date;
        string todayKey = localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (_daysByKey.TryGetValue(todayKey, out ScreenTimeDailyRecord? today) && today.ProcessSeconds.Count > 0)
        {
            double total = today.ProcessSeconds.Values.Sum();
            KeyValuePair<string, double> top = today.ProcessSeconds.OrderByDescending(static kv => kv.Value).First();

            string totalFormatted = FormatDuration(total);
            if (!string.Equals(TodayTotalText, totalFormatted, StringComparison.Ordinal))
            {
                TodayTotalText = totalFormatted;
            }

            string summary = $"{totalFormatted} · Top: {top.Key} ({FormatDuration(top.Value)})";
            if (!string.Equals(HomeSummaryText, summary, StringComparison.Ordinal))
            {
                HomeSummaryText = summary;
            }

            HasTodayUsage = true;
        }
        else
        {
            if (!string.Equals(TodayTotalText, "0m", StringComparison.Ordinal))
            {
                TodayTotalText = "0m";
            }

            if (!string.Equals(HomeSummaryText, "No tracked screen time today", StringComparison.Ordinal))
            {
                HomeSummaryText = "No tracked screen time today";
            }

            HasTodayUsage = false;
        }
    }

    private void RefreshVisualSummaries(DateTimeOffset utcNow)
    {
        UpdateHomeSummaryOnly(utcNow);

        DateTime localToday = TimeZoneInfo.ConvertTime(utcNow, _timeZone).Date;
        string todayKey = localToday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        TopApps.Clear();
        if (_daysByKey.TryGetValue(todayKey, out ScreenTimeDailyRecord? today) && today.ProcessSeconds.Count > 0)
        {
            double total = Math.Max(1.0, today.ProcessSeconds.Values.Sum());
            foreach (KeyValuePair<string, double> pair in today.ProcessSeconds
                .OrderByDescending(static kv => kv.Value)
                .Take(6))
            {
                double fraction = Math.Clamp(pair.Value / total, 0.0, 1.0);
                TopApps.Add(new TopAppUsageItem(
                    pair.Key,
                    FormatDuration(pair.Value),
                    $"{Math.Round(fraction * 100.0):F0}%",
                    fraction));
            }
        }

        List<(DateTime Date, string Key, double Seconds)> window = [];
        double maxDaySeconds = 0.0;
        for (int offset = 6; offset >= 0; offset--)
        {
            DateTime date = localToday.AddDays(-offset);
            string key = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            double secs = _daysByKey.TryGetValue(key, out ScreenTimeDailyRecord? dayRec)
                ? dayRec.ProcessSeconds.Values.Sum()
                : 0.0;
            window.Add((date, key, secs));
            if (secs > maxDaySeconds)
            {
                maxDaySeconds = secs;
            }
        }

        SevenDayBars.Clear();
        foreach ((DateTime date, string key, double secs) in window)
        {
            double ratio = maxDaySeconds > 0.0 ? Math.Clamp(secs / maxDaySeconds, 0.0, 1.0) : 0.0;
            double barHeightPx = secs > 0.0 ? Math.Max(3.0, ratio * MaxChartBarHeightPx) : 2.0;
            SevenDayBars.Add(new DailyUsageBarItem(
                date.ToString("ddd", CultureInfo.CurrentCulture),
                key,
                FormatDuration(secs),
                secs,
                ratio,
                barHeightPx));
        }
    }

    private void PruneOldDays()
    {
        DateTime cutoffDate = TimeZoneInfo.ConvertTime(_utcNow(), _timeZone).Date.AddDays(-60);
        string cutoffKey = cutoffDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        List<string> stale = _daysByKey.Keys
            .Where(k => string.Compare(k, cutoffKey, StringComparison.Ordinal) < 0)
            .ToList();

        foreach (string key in stale)
        {
            _daysByKey.Remove(key);
            _dirty = true;
        }
    }

    public static string FormatDuration(double totalSeconds)
    {
        if (totalSeconds < 1.0)
        {
            return "0m";
        }

        TimeSpan span = TimeSpan.FromSeconds(totalSeconds);
        if (span.TotalHours >= 1.0)
        {
            return $"{(int)span.TotalHours}h {span.Minutes}m";
        }

        if (span.TotalMinutes >= 1.0)
        {
            return $"{span.Minutes}m {span.Seconds}s";
        }

        return $"{span.Seconds}s";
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

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
