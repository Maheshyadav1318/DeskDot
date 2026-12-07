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

public enum ShelvedImageFormat
{
    Png = 0,
    Jpeg = 1,
    Bmp = 2,
    Gif = 3,
    Tiff = 4,
}

public interface IImageConverter
{
    Task<string> ConvertAsync(
        string sourceFilePath,
        ShelvedImageFormat targetFormat,
        CancellationToken cancellationToken = default);
}

public sealed class ShelvedFileRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string OriginalPath { get; set; } = string.Empty;

    public DateTimeOffset AddedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class FileShelfGroupRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "Default";

    public List<ShelvedFileRecord> Files { get; set; } = [];
}

public sealed class ShelvesStoreData
{
    public int SchemaVersion { get; set; } = 1;

    public Guid? ActiveShelfId { get; set; }

    public List<FileShelfGroupRecord> Shelves { get; set; } = [];
}

public sealed partial class ShelvedFileViewModel : ObservableObject
{
    private static readonly HashSet<string> s_imageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".wdp", ".hdp",
    };

    public ShelvedFileViewModel(ShelvedFileRecord record)
    {
        Record = record;
        OriginalPath = record.OriginalPath;
        FileName = Path.GetFileName(OriginalPath);
        if (string.IsNullOrEmpty(FileName))
        {
            FileName = OriginalPath;
        }

        DirectorySummary = Path.GetDirectoryName(OriginalPath) ?? string.Empty;
        Extension = Path.GetExtension(OriginalPath);
        IsImage = s_imageExtensions.Contains(Extension);
        RefreshFileState();
    }

    public ShelvedFileRecord Record { get; }

    public Guid Id => Record.Id;

    public string OriginalPath { get; }

    public string FileName { get; }

    public string DirectorySummary { get; }

    public string Extension { get; }

    public bool IsImage { get; }

    [ObservableProperty]
    private bool _existsOnDisk;

    [ObservableProperty]
    private string _metadataText = string.Empty;

    public void RefreshFileState()
    {
        try
        {
            if (Directory.Exists(OriginalPath))
            {
                ExistsOnDisk = true;
                MetadataText = "Folder reference";
                return;
            }

            FileInfo info = new(OriginalPath);
            ExistsOnDisk = info.Exists;
            if (!info.Exists)
            {
                MetadataText = "Missing on disk";
                return;
            }

            string extLabel = string.IsNullOrEmpty(Extension)
                ? "File"
                : Extension.TrimStart('.').ToUpperInvariant();
            MetadataText = $"{extLabel} · {FormatSize(info.Length)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ExistsOnDisk = false;
            MetadataText = "Unavailable";
        }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        double kb = bytes / 1024.0;
        if (kb < 1024.0)
        {
            return $"{kb:F1} KB";
        }

        double mb = kb / 1024.0;
        return mb < 1024.0 ? $"{mb:F1} MB" : $"{mb / 1024.0:F2} GB";
    }
}

public sealed partial class FileShelfGroupViewModel : ObservableObject
{
    public FileShelfGroupViewModel(FileShelfGroupRecord record)
    {
        Record = record;
        _name = record.Name;
        Items = [];

        foreach (ShelvedFileRecord file in record.Files)
        {
            Items.Add(new ShelvedFileViewModel(file));
        }

        HasItems = Items.Count > 0;
    }

    public FileShelfGroupRecord Record { get; }

    public Guid Id => Record.Id;

    public ObservableCollection<ShelvedFileViewModel> Items { get; }

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private bool _hasItems;

    public void RefreshCounts()
    {
        HasItems = Items.Count > 0;
        foreach (ShelvedFileViewModel item in Items)
        {
            item.RefreshFileState();
        }
    }
}

public sealed partial class FileShelfModule : ObservableObject, IModule, IDisposable
{
    private readonly JsonFileStore<ShelvesStoreData> _store;
    private readonly IImageConverter? _imageConverter;
    private readonly List<FileShelfGroupRecord> _shelfRecords = [];
    private bool _disposed;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 8;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private FileShelfGroupViewModel? _selectedShelf;

    [ObservableProperty]
    private string _newShelfName = string.Empty;

    [ObservableProperty]
    private ShelvedImageFormat _selectedTargetFormat = ShelvedImageFormat.Png;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isBusy;

    public FileShelfModule(AppPaths paths, IImageConverter? imageConverter = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _store = new JsonFileStore<ShelvesStoreData>(paths.ShelvesFilePath);
        _imageConverter = imageConverter;
        Shelves = [];
        ImageFormats = Enum.GetValues<ShelvedImageFormat>();
    }

    public string Id => ModuleIds.Shelf;

    public string DisplayName => "File Shelf";

    public string IconGlyph => "\uE8B7";

    public ObservableCollection<FileShelfGroupViewModel> Shelves { get; }

    public IReadOnlyList<ShelvedImageFormat> ImageFormats { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        JsonLoadResult<ShelvesStoreData> loaded = await _store
            .LoadAsync(static () => new ShelvesStoreData(), cancellationToken)
            .ConfigureAwait(true);

        _shelfRecords.Clear();
        _shelfRecords.AddRange(loaded.Value.Shelves);

        if (_shelfRecords.Count == 0)
        {
            _shelfRecords.Add(new FileShelfGroupRecord
            {
                Id = Guid.NewGuid(),
                Name = "Default",
                Files = [],
            });
        }

        if (!string.IsNullOrEmpty(loaded.WarningMessage))
        {
            StatusMessage = loaded.WarningMessage;
        }

        RebuildView(loaded.Value.ActiveShelfId);
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        SelectedShelf?.RefreshCounts();
        return Task.CompletedTask;
    }

    public async Task<int> AddFileReferencesAsync(
        IEnumerable<string> paths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (SelectedShelf is null)
        {
            return 0;
        }

        int added = 0;
        foreach (string rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(rawPath.Trim());
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }

            if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
            {
                continue;
            }

            bool existsInShelf = SelectedShelf.Record.Files.Any(f =>
                string.Equals(f.OriginalPath, fullPath, StringComparison.OrdinalIgnoreCase));
            if (existsInShelf)
            {
                continue;
            }

            ShelvedFileRecord record = new()
            {
                Id = Guid.NewGuid(),
                OriginalPath = fullPath,
                AddedAtUtc = DateTimeOffset.UtcNow,
            };

            SelectedShelf.Record.Files.Insert(0, record);
            SelectedShelf.Items.Insert(0, new ShelvedFileViewModel(record));
            added++;
        }

        SelectedShelf.HasItems = SelectedShelf.Items.Count > 0;
        if (added > 0)
        {
            StatusMessage = $"Parked {added} reference(s) in {SelectedShelf.Name}.";
            await PersistAsync(cancellationToken).ConfigureAwait(true);
        }

        return added;
    }

    [RelayCommand]
    private async Task CreateShelfAsync()
    {
        string name = NewShelfName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            StatusMessage = "Enter a shelf name.";
            return;
        }

        if (_shelfRecords.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = $"Shelf '{name}' already exists.";
            return;
        }

        FileShelfGroupRecord record = new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Files = [],
        };

        _shelfRecords.Add(record);
        NewShelfName = string.Empty;
        StatusMessage = $"Created shelf '{name}'.";
        RebuildView(record.Id);
        await PersistAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task DeleteSelectedShelfAsync()
    {
        if (SelectedShelf is null)
        {
            return;
        }

        if (_shelfRecords.Count <= 1)
        {
            SelectedShelf.Record.Files.Clear();
            SelectedShelf.Items.Clear();
            SelectedShelf.HasItems = false;
            StatusMessage = $"Cleared '{SelectedShelf.Name}' (at least one shelf stays available).";
            await PersistAsync().ConfigureAwait(true);
            return;
        }

        string removedName = SelectedShelf.Name;
        _shelfRecords.Remove(SelectedShelf.Record);
        RebuildView(_shelfRecords.FirstOrDefault()?.Id);
        StatusMessage = $"Removed shelf '{removedName}'.";
        await PersistAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RemoveFileAsync(ShelvedFileViewModel? item)
    {
        if (SelectedShelf is null || item is null)
        {
            return;
        }

        SelectedShelf.Record.Files.Remove(item.Record);
        SelectedShelf.Items.Remove(item);
        SelectedShelf.HasItems = SelectedShelf.Items.Count > 0;
        await PersistAsync().ConfigureAwait(true);
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        _shelfRecords.Clear();
        _shelfRecords.Add(new FileShelfGroupRecord
        {
            Id = Guid.NewGuid(),
            Name = "Default",
            Files = [],
        });
        StatusMessage = "File shelves cleared.";
        RebuildView(_shelfRecords[0].Id);
        await PersistAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ConvertImageAsync(ShelvedFileViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (_imageConverter is null)
        {
            StatusMessage = "Image converter is unavailable.";
            return;
        }

        if (!item.IsImage)
        {
            StatusMessage = "Selected item is not a supported image.";
            return;
        }

        if (!File.Exists(item.OriginalPath))
        {
            item.RefreshFileState();
            StatusMessage = "Original file no longer exists on disk.";
            return;
        }

        IsBusy = true;
        try
        {
            string outputPath = await _imageConverter
                .ConvertAsync(item.OriginalPath, SelectedTargetFormat)
                .ConfigureAwait(true);
            StatusMessage = $"Converted to {Path.GetFileName(outputPath)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            StatusMessage = $"Conversion failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSelectedShelfChanged(FileShelfGroupViewModel? value)
    {
        value?.RefreshCounts();
    }

    public static string GetExtensionForFormat(ShelvedImageFormat format) => format switch
    {
        ShelvedImageFormat.Jpeg => ".jpg",
        ShelvedImageFormat.Bmp => ".bmp",
        ShelvedImageFormat.Gif => ".gif",
        ShelvedImageFormat.Tiff => ".tiff",
        _ => ".png",
    };

    public static string BuildUniqueOutputPath(string sourcePath, ShelvedImageFormat targetFormat)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        string directory = Path.GetDirectoryName(sourcePath) ?? Environment.CurrentDirectory;
        string stem = Path.GetFileNameWithoutExtension(sourcePath);
        string ext = GetExtensionForFormat(targetFormat);

        string candidate = Path.Combine(directory, $"{stem}_converted{ext}");
        int counter = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{stem}_converted_{counter}{ext}");
            counter++;
        }

        return candidate;
    }

    private void RebuildView(Guid? activeId)
    {
        Shelves.Clear();
        foreach (FileShelfGroupRecord record in _shelfRecords)
        {
            Shelves.Add(new FileShelfGroupViewModel(record));
        }

        SelectedShelf = activeId.HasValue
            ? Shelves.FirstOrDefault(s => s.Id == activeId.Value) ?? Shelves.FirstOrDefault()
            : Shelves.FirstOrDefault();
    }

    private async Task PersistAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            ShelvesStoreData data = new()
            {
                ActiveShelfId = SelectedShelf?.Id,
                Shelves = _shelfRecords,
            };
            await _store.SaveAsync(data, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Unable to save file shelves: {ex.Message}";
        }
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
