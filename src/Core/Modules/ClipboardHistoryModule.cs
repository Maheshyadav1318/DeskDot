using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Engine;
using DeskDot.Core.Models;
using DeskDot.Core.Security;
using DeskDot.Core.Storage;

namespace DeskDot.Core.Modules;

public enum ClipboardFilterKind
{
    All = 0,
    Text = 1,
    Images = 2,
    Links = 3,
}

public interface IClipboardWriter
{
    bool TrySetClipboard(ClipboardHistoryItemViewModel item, out string? errorMessage);
}

public sealed class PersistedClipboardRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public ClipboardPayloadKind Kind { get; set; }

    public string? ProtectedTextPayload { get; set; }

    public string? ProtectedImageBase64 { get; set; }

    public string? SourceProcessName { get; set; }

    public DateTimeOffset CapturedAtUtc { get; set; }

    public bool IsPinned { get; set; }

    public int FileCount { get; set; }
}

public sealed class ClipboardStoreData
{
    public int SchemaVersion { get; set; } = 1;

    public List<PersistedClipboardRecord> Items { get; set; } = [];
}

public sealed partial class ClipboardHistoryItemViewModel : ObservableObject
{
    public ClipboardHistoryItemViewModel(
        PersistedClipboardRecord record,
        string? textContent,
        IReadOnlyList<string>? filePaths,
        byte[]? imageBytes,
        string contentHash)
    {
        Record = record;
        TextContent = textContent;
        FilePaths = filePaths ?? [];
        ImageBytes = imageBytes;
        ContentHash = contentHash;
        _isPinned = record.IsPinned;
        Kind = record.Kind;
        SourceProcessName = string.IsNullOrWhiteSpace(record.SourceProcessName) ? "Unknown" : record.SourceProcessName;
        CapturedAtUtc = record.CapturedAtUtc;

        PreviewText = BuildPreviewText(Kind, textContent, FilePaths, ImageBytes);
        KindLabel = Kind switch
        {
            ClipboardPayloadKind.Link => "Link",
            ClipboardPayloadKind.Image => "Image",
            ClipboardPayloadKind.FileDrop => FilePaths.Count == 1 ? "File" : $"{FilePaths.Count} Files",
            _ => "Text",
        };
        KindGlyph = Kind switch
        {
            ClipboardPayloadKind.Link => "\uE71B",
            ClipboardPayloadKind.Image => "\uEB9F",
            ClipboardPayloadKind.FileDrop => "\uE8B7",
            _ => "\uE8C8",
        };
        TimeLabel = record.CapturedAtUtc.ToLocalTime().ToString("HH:mm");
    }

    public PersistedClipboardRecord Record { get; }

    public Guid Id => Record.Id;

    public ClipboardPayloadKind Kind { get; }

    public string? TextContent { get; }

    public IReadOnlyList<string> FilePaths { get; }

    public byte[]? ImageBytes { get; }

    public string ContentHash { get; }

    public string SourceProcessName { get; }

    public DateTimeOffset CapturedAtUtc { get; }

    public string PreviewText { get; }

    public string KindLabel { get; }

    public string KindGlyph { get; }

    public string TimeLabel { get; }

    public bool HasImage => Kind == ClipboardPayloadKind.Image && ImageBytes is { Length: > 0 };

    public bool HasText => Kind is ClipboardPayloadKind.Text or ClipboardPayloadKind.Link && !string.IsNullOrEmpty(TextContent);

    public bool HasFiles => Kind == ClipboardPayloadKind.FileDrop && FilePaths.Count > 0;

    [ObservableProperty]
    private bool _isPinned;

    private static string BuildPreviewText(
        ClipboardPayloadKind kind,
        string? text,
        IReadOnlyList<string> files,
        byte[]? imageBytes)
    {
        switch (kind)
        {
            case ClipboardPayloadKind.Image:
                double kb = (imageBytes?.Length ?? 0) / 1024.0;
                return kb >= 1024 ? $"Image ({kb / 1024.0:F1} MB)" : $"Image ({Math.Max(1, (int)Math.Round(kb))} KB)";

            case ClipboardPayloadKind.FileDrop:
                if (files.Count == 0)
                {
                    return "File drop";
                }

                string firstName = Path.GetFileName(files[0]);
                if (string.IsNullOrEmpty(firstName))
                {
                    firstName = files[0];
                }

                return files.Count == 1 ? firstName : $"{firstName} (+{files.Count - 1} more)";

            default:
                if (string.IsNullOrWhiteSpace(text))
                {
                    return "(Empty)";
                }

                string flattened = text.ReplaceLineEndings(" ").Trim();
                return flattened.Length > 120 ? flattened[..117] + "..." : flattened;
        }
    }
}

public sealed partial class ClipboardHistoryModule : ObservableObject, IModule, IDisposable
{
    private readonly JsonFileStore<ClipboardStoreData> _store;
    private readonly IDataProtector _protector;
    private readonly IClipboardWriter? _clipboardWriter;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly List<ClipboardHistoryItemViewModel> _allItems = [];
    private string? _suppressedCopyHash;
    private DateTimeOffset _suppressedCopyExpiresUtc;
    private int _maxItems = 200;
    private int _retentionDays = 30;
    private bool _disposed;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 6;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private ClipboardFilterKind _activeFilter = ClipboardFilterKind.All;

    [ObservableProperty]
    private bool _isMonitoringPaused;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private bool _hasFilteredItems;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string _homeLatestSummary = "Clipboard history is empty";

    public ClipboardHistoryModule(
        AppPaths paths,
        IDataProtector protector,
        IClipboardWriter? clipboardWriter = null,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(protector);

        _store = new JsonFileStore<ClipboardStoreData>(paths.ClipboardFilePath);
        _protector = protector;
        _clipboardWriter = clipboardWriter;
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        FilteredItems = [];
        LatestItems = [];
    }

    public string Id => ModuleIds.Clipboard;

    public string DisplayName => "Clipboard";

    public string IconGlyph => "\uE77F";

    public ObservableCollection<ClipboardHistoryItemViewModel> FilteredItems { get; }

    public ObservableCollection<ClipboardHistoryItemViewModel> LatestItems { get; }

    public IReadOnlyList<ClipboardHistoryItemViewModel> AllItemsSnapshot => _allItems;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        JsonLoadResult<ClipboardStoreData> loaded = await _store
            .LoadAsync(static () => new ClipboardStoreData(), cancellationToken)
            .ConfigureAwait(true);

        _allItems.Clear();
        int unreadableCount = 0;

        foreach (PersistedClipboardRecord record in loaded.Value.Items)
        {
            if (TryHydrateViewModel(record, out ClipboardHistoryItemViewModel? vm) && vm is not null)
            {
                _allItems.Add(vm);
            }
            else
            {
                unreadableCount++;
            }
        }

        bool pruned = ApplyRetentionAndCapLocked();
        if (unreadableCount > 0)
        {
            StatusMessage = $"Skipped {unreadableCount} item(s) that could not be decrypted by this Windows user.";
            pruned = true;
        }
        else if (!string.IsNullOrEmpty(loaded.WarningMessage))
        {
            StatusMessage = loaded.WarningMessage;
        }

        if (pruned)
        {
            await PersistAsync(cancellationToken).ConfigureAwait(true);
        }

        RebuildViews();
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        _ = PruneExpiredAsync(cancellationToken);
        return Task.CompletedTask;
    }

    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _maxItems = Math.Clamp(settings.ClipboardMaxItems, 20, 2000);
        _retentionDays = Math.Clamp(settings.ClipboardRetentionDays, 1, 365);
        IsMonitoringPaused = settings.IsMonitoringPaused;
    }

    public async Task<bool> RecordCaptureAsync(ClipboardCapturedEvent captured, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(captured);
        if (_disposed || IsMonitoringPaused)
        {
            return false;
        }

        string hash = ComputeContentHash(captured.Kind, captured.TextContent, captured.ImagePngBytes, captured.FilePaths);
        DateTimeOffset nowUtc = captured.CapturedAtUtc == default ? _utcNow() : captured.CapturedAtUtc;

        if (_suppressedCopyHash is not null &&
            string.Equals(_suppressedCopyHash, hash, StringComparison.Ordinal) &&
            nowUtc <= _suppressedCopyExpiresUtc)
        {
            _suppressedCopyHash = null;
            return false;
        }

        int existingIdx = _allItems.FindIndex(item => string.Equals(item.ContentHash, hash, StringComparison.Ordinal));
        if (existingIdx >= 0)
        {
            ClipboardHistoryItemViewModel existing = _allItems[existingIdx];
            bool wasPinned = existing.IsPinned;
            _allItems.RemoveAt(existingIdx);

            PersistedClipboardRecord promotedRecord = CreateEncryptedRecord(captured, wasPinned);
            if (!TryHydrateViewModel(promotedRecord, out ClipboardHistoryItemViewModel? promotedVm) || promotedVm is null)
            {
                return false;
            }

            _allItems.Insert(0, promotedVm);
            ApplyRetentionAndCapLocked();
            RebuildViews();
            await PersistAsync(cancellationToken).ConfigureAwait(true);
            return true;
        }

        PersistedClipboardRecord record = CreateEncryptedRecord(captured, isPinned: false);
        if (!TryHydrateViewModel(record, out ClipboardHistoryItemViewModel? vm) || vm is null)
        {
            return false;
        }

        _allItems.Insert(0, vm);
        ApplyRetentionAndCapLocked();
        RebuildViews();
        await PersistAsync(cancellationToken).ConfigureAwait(true);
        return true;
    }

    public async Task PruneExpiredAsync(CancellationToken cancellationToken = default)
    {
        if (ApplyRetentionAndCapLocked())
        {
            RebuildViews();
            await PersistAsync(cancellationToken).ConfigureAwait(true);
        }
    }

    public void RegisterSelfCopySuppression(string contentHash)
    {
        _suppressedCopyHash = contentHash;
        _suppressedCopyExpiresUtc = _utcNow().AddSeconds(3);
    }

    [RelayCommand]
    private void SetFilter(ClipboardFilterKind filter)
    {
        ActiveFilter = filter;
    }

    [RelayCommand]
    private async Task TogglePinItemAsync(ClipboardHistoryItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsPinned = !item.IsPinned;
        item.Record.IsPinned = item.IsPinned;
        RebuildViews();
        await PersistAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task DeleteItemAsync(ClipboardHistoryItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (_allItems.Remove(item))
        {
            RebuildViews();
            await PersistAsync().ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void CopyBack(ClipboardHistoryItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (_clipboardWriter is null)
        {
            StatusMessage = "Clipboard writer is unavailable.";
            return;
        }

        RegisterSelfCopySuppression(item.ContentHash);
        if (_clipboardWriter.TrySetClipboard(item, out string? error))
        {
            StatusMessage = $"Copied {item.KindLabel.ToLowerInvariant()} back to clipboard.";
        }
        else
        {
            _suppressedCopyHash = null;
            StatusMessage = string.IsNullOrWhiteSpace(error) ? "Unable to write to Windows clipboard." : error;
        }
    }

    [RelayCommand]
    public async Task ClearAllAsync()
    {
        _allItems.Clear();
        RebuildViews();
        StatusMessage = "Clipboard history cleared.";
        await PersistAsync().ConfigureAwait(true);
    }

    partial void OnSearchQueryChanged(string value) => RebuildViews();

    partial void OnActiveFilterChanged(ClipboardFilterKind value) => RebuildViews();

    private PersistedClipboardRecord CreateEncryptedRecord(ClipboardCapturedEvent captured, bool isPinned)
    {
        string? protectedText = null;
        string? protectedImg = null;
        int fileCount = 0;

        if (captured.Kind == ClipboardPayloadKind.Image && captured.ImagePngBytes is { Length: > 0 })
        {
            byte[] encryptedImg = _protector.ProtectBytes(captured.ImagePngBytes);
            protectedImg = Convert.ToBase64String(encryptedImg);
        }
        else if (captured.Kind == ClipboardPayloadKind.FileDrop && captured.FilePaths is { Count: > 0 })
        {
            string joined = string.Join('\n', captured.FilePaths);
            protectedText = _protector.ProtectText(joined);
            fileCount = captured.FilePaths.Count;
        }
        else if (captured.TextContent is not null)
        {
            protectedText = _protector.ProtectText(captured.TextContent);
        }

        return new PersistedClipboardRecord
        {
            Id = Guid.NewGuid(),
            Kind = captured.Kind,
            ProtectedTextPayload = protectedText,
            ProtectedImageBase64 = protectedImg,
            SourceProcessName = captured.SourceProcessName,
            CapturedAtUtc = captured.CapturedAtUtc == default ? _utcNow() : captured.CapturedAtUtc,
            IsPinned = isPinned,
            FileCount = fileCount,
        };
    }

    private bool TryHydrateViewModel(PersistedClipboardRecord record, out ClipboardHistoryItemViewModel? vm)
    {
        vm = null;

        try
        {
            string? text = null;
            IReadOnlyList<string>? files = null;
            byte[]? imageBytes = null;

            if (record.Kind == ClipboardPayloadKind.Image)
            {
                if (string.IsNullOrWhiteSpace(record.ProtectedImageBase64))
                {
                    return false;
                }

                byte[] cipher = Convert.FromBase64String(record.ProtectedImageBase64);
                if (!_protector.TryUnprotectBytes(cipher, out byte[] rawImg) || rawImg.Length == 0)
                {
                    return false;
                }

                imageBytes = rawImg;
            }
            else if (record.Kind == ClipboardPayloadKind.FileDrop)
            {
                if (string.IsNullOrWhiteSpace(record.ProtectedTextPayload) ||
                    !_protector.TryUnprotectText(record.ProtectedTextPayload, out string joinedPaths))
                {
                    return false;
                }

                files = joinedPaths
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .ToList();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(record.ProtectedTextPayload) ||
                    !_protector.TryUnprotectText(record.ProtectedTextPayload, out string plain))
                {
                    return false;
                }

                text = plain;
            }

            string hash = ComputeContentHash(record.Kind, text, imageBytes, files);
            vm = new ClipboardHistoryItemViewModel(record, text, files, imageBytes, hash);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private bool ApplyRetentionAndCapLocked()
    {
        bool changed = false;
        DateTimeOffset cutoffUtc = _utcNow().AddDays(-_retentionDays);

        for (int i = _allItems.Count - 1; i >= 0; i--)
        {
            if (!_allItems[i].IsPinned && _allItems[i].CapturedAtUtc < cutoffUtc)
            {
                _allItems.RemoveAt(i);
                changed = true;
            }
        }

        while (_allItems.Count > _maxItems)
        {
            int removeIdx = -1;
            for (int i = _allItems.Count - 1; i >= 0; i--)
            {
                if (!_allItems[i].IsPinned)
                {
                    removeIdx = i;
                    break;
                }
            }

            if (removeIdx < 0)
            {
                removeIdx = _allItems.Count - 1;
            }

            _allItems.RemoveAt(removeIdx);
            changed = true;
        }

        return changed;
    }

    private void RebuildViews()
    {
        IEnumerable<ClipboardHistoryItemViewModel> ordered = _allItems
            .OrderByDescending(i => i.IsPinned)
            .ThenByDescending(i => i.CapturedAtUtc);

        string query = SearchQuery.Trim();
        FilteredItems.Clear();
        foreach (ClipboardHistoryItemViewModel item in ordered)
        {
            if (!MatchesFilter(item, ActiveFilter))
            {
                continue;
            }

            if (query.Length > 0 && !MatchesSearch(item, query))
            {
                continue;
            }

            FilteredItems.Add(item);
        }

        LatestItems.Clear();
        foreach (ClipboardHistoryItemViewModel recent in _allItems
            .OrderByDescending(i => i.CapturedAtUtc)
            .Take(2))
        {
            LatestItems.Add(recent);
        }

        HasItems = _allItems.Count > 0;
        HasFilteredItems = FilteredItems.Count > 0;
        HomeLatestSummary = LatestItems.Count > 0
            ? string.Join(" · ", LatestItems.Select(i => i.PreviewText))
            : "Clipboard history is empty";
    }

    private static bool MatchesFilter(ClipboardHistoryItemViewModel item, ClipboardFilterKind filter) => filter switch
    {
        ClipboardFilterKind.Text => item.Kind == ClipboardPayloadKind.Text,
        ClipboardFilterKind.Images => item.Kind == ClipboardPayloadKind.Image,
        ClipboardFilterKind.Links => item.Kind == ClipboardPayloadKind.Link,
        _ => true,
    };

    private static bool MatchesSearch(ClipboardHistoryItemViewModel item, string query)
    {
        if (item.PreviewText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            item.SourceProcessName.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (item.TextContent is not null &&
            item.TextContent.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string path in item.FilePaths)
        {
            if (path.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ComputeContentHash(
        ClipboardPayloadKind kind,
        string? text,
        byte[]? imageBytes,
        IReadOnlyList<string>? files)
    {
        using IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData([(byte)kind]);

        if (imageBytes is { Length: > 0 })
        {
            sha.AppendData(imageBytes);
        }
        else if (files is { Count: > 0 })
        {
            foreach (string f in files)
            {
                sha.AppendData(Encoding.UTF8.GetBytes(f));
                sha.AppendData([(byte)'\n']);
            }
        }
        else if (text is not null)
        {
            sha.AppendData(Encoding.UTF8.GetBytes(text));
        }

        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private async Task PersistAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            ClipboardStoreData payload = new()
            {
                Items = _allItems.Select(static i => i.Record).ToList(),
            };
            await _store.SaveAsync(payload, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Unable to save clipboard history: {ex.Message}";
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
