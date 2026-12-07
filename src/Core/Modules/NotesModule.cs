using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Storage;

namespace DeskDot.Core.Modules;

public sealed class ChecklistItemRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Text { get; set; } = string.Empty;

    public bool IsChecked { get; set; }
}

public sealed class NoteRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = "Untitled note";

    public string Body { get; set; } = string.Empty;

    public bool IsPinned { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public List<ChecklistItemRecord> Checklist { get; set; } = [];
}

public sealed class NotesStoreData
{
    public int SchemaVersion { get; set; } = 1;

    public List<NoteRecord> Notes { get; set; } = [];
}

public sealed partial class ChecklistItemViewModel : ObservableObject
{
    public ChecklistItemViewModel(ChecklistItemRecord record)
    {
        Record = record;
        _text = record.Text;
        _isChecked = record.IsChecked;
    }

    public ChecklistItemRecord Record { get; }

    [ObservableProperty]
    private string _text;

    [ObservableProperty]
    private bool _isChecked;
}

public sealed partial class NoteItemViewModel : ObservableObject
{
    private readonly Action _onEdited;

    public NoteItemViewModel(NoteRecord record, Action onEdited)
    {
        Record = record;
        _onEdited = onEdited;
        _title = record.Title;
        _body = record.Body;
        _isPinned = record.IsPinned;
        Checklist = [];

        foreach (ChecklistItemRecord item in record.Checklist)
        {
            Checklist.Add(new ChecklistItemViewModel(item));
        }
    }

    public NoteRecord Record { get; }

    public ObservableCollection<ChecklistItemViewModel> Checklist { get; }

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private string _body;

    [ObservableProperty]
    private bool _isPinned;

    partial void OnTitleChanged(string value)
    {
        Record.Title = value;
        Record.UpdatedAtUtc = DateTimeOffset.UtcNow;
        _onEdited();
    }

    partial void OnBodyChanged(string value)
    {
        Record.Body = value;
        Record.UpdatedAtUtc = DateTimeOffset.UtcNow;
        _onEdited();
    }

    partial void OnIsPinnedChanged(bool value)
    {
        Record.IsPinned = value;
        Record.UpdatedAtUtc = DateTimeOffset.UtcNow;
        _onEdited();
    }
}

public sealed partial class NotesModule : ObservableObject, IModule, IDisposable
{
    private readonly JsonFileStore<NotesStoreData> _store;
    private readonly List<NoteRecord> _records = [];
    private CancellationTokenSource? _saveDebounceCts;
    private bool _disposed;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 7;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private NoteItemViewModel? _selectedNote;

    [ObservableProperty]
    private bool _hasNotes;

    [ObservableProperty]
    private string _newChecklistText = string.Empty;

    [ObservableProperty]
    private string? _saveStatusMessage;

    [ObservableProperty]
    private string _pinnedNoteTitle = "No pinned note";

    [ObservableProperty]
    private string _pinnedNotePreview = "Pin any note to see it here.";

    public NotesModule(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _store = new JsonFileStore<NotesStoreData>(paths.NotesFilePath);
        Notes = [];
    }

    public string Id => ModuleIds.Notes;

    public string DisplayName => "Notes";

    public string IconGlyph => "\uE70B";

    public ObservableCollection<NoteItemViewModel> Notes { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        JsonLoadResult<NotesStoreData> loaded = await _store
            .LoadAsync(static () => new NotesStoreData(), cancellationToken)
            .ConfigureAwait(true);

        _records.Clear();
        _records.AddRange(loaded.Value.Notes);
        if (!string.IsNullOrEmpty(loaded.WarningMessage))
        {
            SaveStatusMessage = loaded.WarningMessage;
        }

        RebuildView(selectId: _records.FirstOrDefault()?.Id);
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    [RelayCommand]
    private async Task CreateNoteAsync()
    {
        NoteRecord record = new()
        {
            Id = Guid.NewGuid(),
            Title = $"Note {DateTimeOffset.Now:MMM dd HH:mm}",
            Body = string.Empty,
            IsPinned = _records.Count == 0,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };

        _records.Insert(0, record);
        RebuildView(selectId: record.Id);
        await PersistNowAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void SelectNote(NoteItemViewModel? note)
    {
        if (note is not null)
        {
            SelectedNote = note;
        }
    }

    [RelayCommand]
    private async Task TogglePinSelectedAsync()
    {
        if (SelectedNote is null)
        {
            return;
        }

        bool nextPin = !SelectedNote.IsPinned;
        foreach (NoteItemViewModel item in Notes)
        {
            if (item != SelectedNote && nextPin)
            {
                item.IsPinned = false;
            }
        }

        SelectedNote.IsPinned = nextPin;
        UpdatePinnedSummary();
        await PersistNowAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task DeleteSelectedNoteAsync()
    {
        if (SelectedNote is null)
        {
            return;
        }

        _records.Remove(SelectedNote.Record);
        RebuildView(selectId: _records.FirstOrDefault()?.Id);
        await PersistNowAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AddChecklistItemAsync()
    {
        if (SelectedNote is null || string.IsNullOrWhiteSpace(NewChecklistText))
        {
            return;
        }

        ChecklistItemRecord item = new()
        {
            Id = Guid.NewGuid(),
            Text = NewChecklistText.Trim(),
            IsChecked = false,
        };

        SelectedNote.Record.Checklist.Add(item);
        SelectedNote.Record.UpdatedAtUtc = DateTimeOffset.UtcNow;
        SelectedNote.Checklist.Add(new ChecklistItemViewModel(item));
        NewChecklistText = string.Empty;
        UpdatePinnedSummary();
        await PersistNowAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ToggleChecklistItemAsync(ChecklistItemViewModel? item)
    {
        if (SelectedNote is null || item is null)
        {
            return;
        }

        item.Record.IsChecked = item.IsChecked;
        SelectedNote.Record.UpdatedAtUtc = DateTimeOffset.UtcNow;
        UpdatePinnedSummary();
        await PersistNowAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RemoveChecklistItemAsync(ChecklistItemViewModel? item)
    {
        if (SelectedNote is null || item is null)
        {
            return;
        }

        SelectedNote.Record.Checklist.Remove(item.Record);
        SelectedNote.Checklist.Remove(item);
        SelectedNote.Record.UpdatedAtUtc = DateTimeOffset.UtcNow;
        UpdatePinnedSummary();
        await PersistNowAsync().ConfigureAwait(true);
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        _saveDebounceCts?.Cancel();
        _records.Clear();
        RebuildView(selectId: null);
        SaveStatusMessage = "Notes cleared.";
        await PersistNowAsync(cancellationToken).ConfigureAwait(true);
    }

    public async Task PersistNowAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _store.SaveAsync(new NotesStoreData { Notes = [.. _records] }, cancellationToken).ConfigureAwait(false);
            SaveStatusMessage = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveStatusMessage = $"Unable to save notes: {ex.Message}";
        }
    }

    private void OnNoteEdited()
    {
        UpdatePinnedSummary();
        ScheduleDebouncedSave();
    }

    private void ScheduleDebouncedSave()
    {
        _saveDebounceCts?.Cancel();
        _saveDebounceCts?.Dispose();
        _saveDebounceCts = new CancellationTokenSource();
        CancellationToken token = _saveDebounceCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(350, token).ConfigureAwait(false);
                await PersistNowAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Replaced by newer edit.
            }
        }, token);
    }

    private void RebuildView(Guid? selectId)
    {
        Notes.Clear();
        foreach (NoteRecord rec in _records.OrderByDescending(r => r.IsPinned).ThenByDescending(r => r.UpdatedAtUtc))
        {
            Notes.Add(new NoteItemViewModel(rec, OnNoteEdited));
        }

        HasNotes = Notes.Count > 0;
        SelectedNote = selectId.HasValue
            ? Notes.FirstOrDefault(n => n.Record.Id == selectId.Value) ?? Notes.FirstOrDefault()
            : Notes.FirstOrDefault();

        UpdatePinnedSummary();
    }

    private void UpdatePinnedSummary()
    {
        NoteRecord? pinned = _records.FirstOrDefault(n => n.IsPinned) ?? _records.FirstOrDefault();
        if (pinned is null)
        {
            PinnedNoteTitle = "No pinned note";
            PinnedNotePreview = "Create or pin a note in Notes.";
            return;
        }

        PinnedNoteTitle = pinned.Title;
        if (pinned.Checklist.Count > 0)
        {
            int done = pinned.Checklist.Count(c => c.IsChecked);
            PinnedNotePreview = $"{done}/{pinned.Checklist.Count} checklist done";
        }
        else if (!string.IsNullOrWhiteSpace(pinned.Body))
        {
            string firstLine = pinned.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
            PinnedNotePreview = firstLine.Length > 60 ? firstLine[..57] + "..." : firstLine;
        }
        else
        {
            PinnedNotePreview = "Empty note";
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _saveDebounceCts?.Cancel();
        _saveDebounceCts?.Dispose();
        _store.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
