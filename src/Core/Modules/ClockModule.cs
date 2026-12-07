using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Models;

namespace DeskDot.Core.Modules;

public sealed record TimeZoneOption(string Id, string DisplayName);

public sealed partial class WorldClockEntry : ObservableObject
{
    [ObservableProperty]
    private string _timeZoneId = string.Empty;

    [ObservableProperty]
    private string _label = string.Empty;

    [ObservableProperty]
    private string _timeText = "--:--";

    [ObservableProperty]
    private string _detailText = string.Empty;

    [ObservableProperty]
    private bool _isUnavailable;
}

public sealed partial class ClockModule : ObservableObject, IModule
{
    private readonly SettingsStore _settingsStore;
    private readonly List<TimeZoneOption> _availableZones;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 2;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private string _digitalTimeText = DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    [ObservableProperty]
    private string _dateText = DateTimeOffset.Now.ToString("dddd, dd MMM yyyy", CultureInfo.CurrentCulture);

    [ObservableProperty]
    private string _localZoneText = TimeZoneInfo.Local.StandardName;

    [ObservableProperty]
    private double _hourAngle;

    [ObservableProperty]
    private double _minuteAngle;

    [ObservableProperty]
    private double _secondAngle;

    [ObservableProperty]
    private TimeZoneOption? _selectedTimeZoneToAdd;

    [ObservableProperty]
    private bool _hasWorldClocks;

    public ClockModule(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _availableZones = TimeZoneInfo
            .GetSystemTimeZones()
            .Select(static tz => new TimeZoneOption(tz.Id, tz.DisplayName))
            .ToList();

        _selectedTimeZoneToAdd = _availableZones.FirstOrDefault(z =>
            string.Equals(z.Id, TimeZoneInfo.Local.Id, StringComparison.Ordinal))
            ?? _availableZones.FirstOrDefault();

        WorldClocks = [];
    }

    public string Id => ModuleIds.Clock;

    public string DisplayName => "Clock";

    public string IconGlyph => "\uE823";

    public IReadOnlyList<TimeZoneOption> AvailableTimeZones => _availableZones;

    public ObservableCollection<WorldClockEntry> WorldClocks { get; }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        SyncWorldClocksFromSettings(_settingsStore.Current);
        UpdateTime(DateTimeOffset.Now);
        return Task.CompletedTask;
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        UpdateTime(DateTimeOffset.Now);
        return Task.CompletedTask;
    }

    public void SyncWorldClocksFromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        WorldClocks.Clear();
        foreach (string zoneId in settings.WorldClockTimeZoneIds)
        {
            WorldClockEntry entry = BuildEntry(zoneId);
            WorldClocks.Add(entry);
        }

        HasWorldClocks = WorldClocks.Count > 0;
        UpdateWorldClocks(DateTimeOffset.UtcNow, DateTimeOffset.Now.Date);
    }

    public void UpdateTime(DateTimeOffset localNow)
    {
        string time = localNow.ToString("HH:mm:ss", CultureInfo.CurrentCulture);
        if (!string.Equals(DigitalTimeText, time, StringComparison.Ordinal))
        {
            DigitalTimeText = time;
        }

        string date = localNow.ToString("dddd, dd MMM yyyy", CultureInfo.CurrentCulture);
        if (!string.Equals(DateText, date, StringComparison.Ordinal))
        {
            DateText = date;
        }

        HourAngle = ((localNow.Hour % 12) * 30.0) + (localNow.Minute * 0.5);
        MinuteAngle = (localNow.Minute * 6.0) + (localNow.Second * 0.1);
        SecondAngle = localNow.Second * 6.0;

        UpdateWorldClocks(localNow.ToUniversalTime(), localNow.Date);
    }

    [RelayCommand]
    private async Task AddWorldClockAsync()
    {
        if (SelectedTimeZoneToAdd is null)
        {
            return;
        }

        string id = SelectedTimeZoneToAdd.Id;
        if (WorldClocks.Any(w => string.Equals(w.TimeZoneId, id, StringComparison.Ordinal)))
        {
            return;
        }

        await _settingsStore.UpdateAsync(s =>
        {
            if (!s.WorldClockTimeZoneIds.Contains(id, StringComparer.Ordinal))
            {
                s.WorldClockTimeZoneIds.Add(id);
            }
        }).ConfigureAwait(true);

        SyncWorldClocksFromSettings(_settingsStore.Current);
    }

    [RelayCommand]
    private async Task RemoveWorldClockAsync(WorldClockEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        await _settingsStore.UpdateAsync(s =>
            s.WorldClockTimeZoneIds.RemoveAll(id => string.Equals(id, entry.TimeZoneId, StringComparison.Ordinal)))
            .ConfigureAwait(true);

        SyncWorldClocksFromSettings(_settingsStore.Current);
    }

    private void UpdateWorldClocks(DateTimeOffset utcNow, DateTime localDate)
    {
        foreach (WorldClockEntry entry in WorldClocks)
        {
            try
            {
                TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(entry.TimeZoneId);
                DateTimeOffset zoned = TimeZoneInfo.ConvertTime(utcNow, tz);

                string time = zoned.ToString("HH:mm", CultureInfo.CurrentCulture);
                if (!string.Equals(entry.TimeText, time, StringComparison.Ordinal))
                {
                    entry.TimeText = time;
                }

                string dayDiff = (zoned.Date - localDate).Days switch
                {
                    0 => "Today",
                    1 => "Tomorrow",
                    -1 => "Yesterday",
                    int d when d > 1 => $"+{d}d",
                    int d => $"{d}d",
                };

                TimeSpan offset = tz.GetUtcOffset(utcNow);
                string sign = offset >= TimeSpan.Zero ? "+" : "-";
                string detail = $"{dayDiff} · UTC{sign}{Math.Abs(offset.Hours):D2}:{Math.Abs(offset.Minutes):D2}";
                if (!string.Equals(entry.DetailText, detail, StringComparison.Ordinal))
                {
                    entry.DetailText = detail;
                }

                entry.IsUnavailable = false;
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                entry.TimeText = "Unavailable";
                entry.DetailText = "Time zone not found";
                entry.IsUnavailable = true;
            }
        }
    }

    private static WorldClockEntry BuildEntry(string zoneId)
    {
        try
        {
            TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
            return new WorldClockEntry
            {
                TimeZoneId = zoneId,
                Label = SimplifyZoneName(tz),
                IsUnavailable = false,
            };
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return new WorldClockEntry
            {
                TimeZoneId = zoneId,
                Label = zoneId,
                TimeText = "Unavailable",
                DetailText = "Time zone not found",
                IsUnavailable = true,
            };
        }
    }

    private static string SimplifyZoneName(TimeZoneInfo tz)
    {
        // Strip leading "(UTC+XX:XX) " prefix if present so the city/region name stays readable.
        string name = tz.DisplayName;
        int closeParen = name.IndexOf(')');
        if (name.StartsWith('(') && closeParen > 0 && closeParen + 2 < name.Length)
        {
            return name[(closeParen + 1)..].Trim();
        }

        return tz.StandardName;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
