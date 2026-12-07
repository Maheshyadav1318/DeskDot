using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Parsing;
using DeskDot.Core.Storage;

namespace DeskDot.Core.Modules;

public sealed class CalendarItemRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = string.Empty;

    public DateTimeOffset DueAtUtc { get; set; }

    public bool IsCompleted { get; set; }

    public bool NotificationSent { get; set; }

    public bool IsImportedEvent { get; set; }

    public bool IsAllDay { get; set; }

    public string? Location { get; set; }

    public string? SourceUid { get; set; }
}

public sealed class ReminderStoreData
{
    public int SchemaVersion { get; set; } = 1;

    public List<CalendarItemRecord> Items { get; set; } = [];
}

public sealed partial class CalendarItemViewModel : ObservableObject
{
    public CalendarItemViewModel(CalendarItemRecord record)
    {
        Record = record;
        _title = record.Title;
        _isCompleted = record.IsCompleted;
        _isImported = record.IsImportedEvent;
        _location = record.Location;
        RefreshScheduleText(DateTimeOffset.Now);
    }

    public CalendarItemRecord Record { get; }

    public Guid Id => Record.Id;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private bool _isCompleted;

    [ObservableProperty]
    private bool _isImported;

    [ObservableProperty]
    private string? _location;

    [ObservableProperty]
    private string _dueText = string.Empty;

    [ObservableProperty]
    private bool _isOverdue;

    public void RefreshScheduleText(DateTimeOffset localNow)
    {
        DateTimeOffset localDue = Record.DueAtUtc.ToLocalTime();
        IsOverdue = !IsCompleted && localDue <= localNow;

        if (Record.IsAllDay)
        {
            DueText = localDue.Date == localNow.Date
                ? "Today (All day)"
                : localDue.ToString("ddd dd MMM", CultureInfo.CurrentCulture);
            return;
        }

        if (localDue.Date == localNow.Date)
        {
            DueText = $"Today {localDue.ToString("HH:mm", CultureInfo.CurrentCulture)}";
        }
        else if (localDue.Date == localNow.Date.AddDays(1))
        {
            DueText = $"Tomorrow {localDue.ToString("HH:mm", CultureInfo.CurrentCulture)}";
        }
        else
        {
            DueText = localDue.ToString("dd MMM HH:mm", CultureInfo.CurrentCulture);
        }
    }
}

public sealed partial class CalendarModule : ObservableObject, IModule, IDisposable
{
    private readonly JsonFileStore<ReminderStoreData> _store;
    private readonly List<CalendarItemRecord> _records = [];
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Action? _playAlertSound;
    private bool _disposed;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 4;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private string _newTitle = string.Empty;

    [ObservableProperty]
    private string _newTimeInput = string.Empty;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string? _dueAlertBanner;

    [ObservableProperty]
    private string _nextReminderSummary = "No upcoming reminders";

    public CalendarModule(
        AppPaths paths,
        Func<DateTimeOffset>? utcNowProvider = null,
        Action? playAlertSound = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _store = new JsonFileStore<ReminderStoreData>(paths.RemindersFilePath);
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _playAlertSound = playAlertSound;
        Items = [];
    }

    public event EventHandler<CalendarItemRecord>? ReminderDue;

    public string Id => ModuleIds.Calendar;

    public string DisplayName => "Calendar";

    public string IconGlyph => "\uE787";

    public ObservableCollection<CalendarItemViewModel> Items { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        JsonLoadResult<ReminderStoreData> loaded = await _store
            .LoadAsync(static () => new ReminderStoreData(), cancellationToken)
            .ConfigureAwait(true);

        _records.Clear();
        _records.AddRange(loaded.Value.Items);
        if (!string.IsNullOrEmpty(loaded.WarningMessage))
        {
            StatusMessage = loaded.WarningMessage;
        }

        RebuildView();
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        RefreshDisplayTimes();
        return Task.CompletedTask;
    }

    public async Task AddReminderAsync(string title, DateTimeOffset dueAtUtc, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            StatusMessage = "Enter a reminder title.";
            return;
        }

        CalendarItemRecord record = new()
        {
            Id = Guid.NewGuid(),
            Title = title.Trim(),
            DueAtUtc = dueAtUtc.ToUniversalTime(),
            IsCompleted = false,
            NotificationSent = false,
            IsImportedEvent = false,
        };

        _records.Add(record);
        await PersistAndRefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AddQuick15MinAsync()
    {
        await AddReminderFromInputAsync(_utcNow().AddMinutes(15)).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AddQuick1HourAsync()
    {
        await AddReminderFromInputAsync(_utcNow().AddHours(1)).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AddCustomReminderAsync()
    {
        if (string.IsNullOrWhiteSpace(NewTitle))
        {
            StatusMessage = "Enter a reminder title.";
            return;
        }

        DateTimeOffset nowLocal = _utcNow().ToLocalTime();
        DateTimeOffset targetLocal;

        if (string.IsNullOrWhiteSpace(NewTimeInput))
        {
            targetLocal = nowLocal.AddMinutes(30);
        }
        else if (TimeSpan.TryParseExact(NewTimeInput.Trim(), ["hh\\:mm", "h\\:mm"], CultureInfo.InvariantCulture, out TimeSpan tod))
        {
            DateTime candidate = nowLocal.Date.Add(tod);
            if (candidate <= nowLocal.DateTime)
            {
                candidate = candidate.AddDays(1);
            }

            targetLocal = new DateTimeOffset(candidate, TimeZoneInfo.Local.GetUtcOffset(candidate));
        }
        else if (DateTimeOffset.TryParse(NewTimeInput.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset parsedDto))
        {
            targetLocal = parsedDto;
        }
        else
        {
            StatusMessage = "Enter time as HH:mm (e.g. 14:30) or leave blank for +30m.";
            return;
        }

        StatusMessage = null;
        await AddReminderAsync(NewTitle, targetLocal.ToUniversalTime()).ConfigureAwait(true);
        NewTitle = string.Empty;
        NewTimeInput = string.Empty;
    }

    [RelayCommand]
    private async Task ToggleCompleteAsync(CalendarItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        item.Record.IsCompleted = !item.Record.IsCompleted;
        await PersistAndRefreshAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task Snooze10MinAsync(CalendarItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        item.Record.DueAtUtc = _utcNow().AddMinutes(10);
        item.Record.NotificationSent = false;
        item.Record.IsCompleted = false;
        DueAlertBanner = null;
        await PersistAndRefreshAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task DeleteItemAsync(CalendarItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        _records.Remove(item.Record);
        await PersistAndRefreshAsync().ConfigureAwait(true);
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        _records.Clear();
        DueAlertBanner = null;
        StatusMessage = "Reminders cleared.";
        await PersistAndRefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    public async Task<(int Imported, int Skipped)> ImportIcsFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        FileInfo fileInfo = new(filePath);
        if (!fileInfo.Exists)
        {
            StatusMessage = "Selected .ics file does not exist.";
            return (0, 0);
        }

        if (fileInfo.Length > IcsParser.MaxFileSizeBytes)
        {
            StatusMessage = "Selected .ics file exceeds the 5 MB size limit.";
            return (0, 0);
        }

        string rawText = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(true);
        IcsParseResult parsed = IcsParser.Parse(rawText);

        DateTimeOffset nowUtc = _utcNow();
        int imported = 0;
        int skipped = parsed.SkippedCount;

        foreach (ParsedIcsEvent evt in parsed.Events)
        {
            if (!string.IsNullOrWhiteSpace(evt.Uid) &&
                _records.Any(r => string.Equals(r.SourceUid, evt.Uid, StringComparison.Ordinal)))
            {
                skipped++;
                continue;
            }

            DateTimeOffset dueUtc = evt.StartLocal.ToUniversalTime();
            _records.Add(new CalendarItemRecord
            {
                Id = Guid.NewGuid(),
                Title = evt.Summary,
                DueAtUtc = dueUtc,
                IsCompleted = false,
                NotificationSent = dueUtc <= nowUtc,
                IsImportedEvent = true,
                IsAllDay = evt.IsAllDay,
                Location = evt.Location,
                SourceUid = evt.Uid,
            });
            imported++;
        }

        await PersistAndRefreshAsync(cancellationToken).ConfigureAwait(true);
        StatusMessage = $"Imported {imported} event(s)" + (skipped > 0 ? $" ({skipped} skipped)." : ".");
        return (imported, skipped);
    }

    public async Task EvaluateDueRemindersAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset nowUtc = _utcNow();
        List<CalendarItemRecord> newlyDue = [];

        foreach (CalendarItemRecord record in _records)
        {
            if (!record.IsCompleted && !record.NotificationSent && record.DueAtUtc <= nowUtc)
            {
                record.NotificationSent = true;
                newlyDue.Add(record);
            }
        }

        if (newlyDue.Count > 0)
        {
            await PersistAndRefreshAsync(cancellationToken).ConfigureAwait(true);
            _playAlertSound?.Invoke();

            foreach (CalendarItemRecord due in newlyDue)
            {
                DueAlertBanner = $"Reminder due: {due.Title}";
                ReminderDue?.Invoke(this, due);
            }
        }
        else
        {
            RefreshDisplayTimes();
        }
    }

    public void RefreshDisplayTimes()
    {
        DateTimeOffset localNow = _utcNow().ToLocalTime();
        foreach (CalendarItemViewModel item in Items)
        {
            item.RefreshScheduleText(localNow);
        }

        UpdateNextSummary();
    }

    private async Task AddReminderFromInputAsync(DateTimeOffset dueUtc)
    {
        if (string.IsNullOrWhiteSpace(NewTitle))
        {
            StatusMessage = "Enter a reminder title first.";
            return;
        }

        StatusMessage = null;
        await AddReminderAsync(NewTitle, dueUtc).ConfigureAwait(true);
        NewTitle = string.Empty;
    }

    private async Task PersistAndRefreshAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _store.SaveAsync(new ReminderStoreData { Items = [.. _records] }, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Unable to save reminders: {ex.Message}";
        }

        RebuildView();
    }

    private void RebuildView()
    {
        Items.Clear();
        foreach (CalendarItemRecord rec in _records
            .OrderBy(r => r.IsCompleted)
            .ThenBy(r => r.DueAtUtc))
        {
            Items.Add(new CalendarItemViewModel(rec));
        }

        HasItems = Items.Count > 0;
        UpdateNextSummary();
    }

    private void UpdateNextSummary()
    {
        CalendarItemViewModel? next = Items.FirstOrDefault(i => !i.IsCompleted);
        NextReminderSummary = next is not null
            ? $"{next.Title} · {next.DueText}"
            : "No upcoming reminders";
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
