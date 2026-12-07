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
using DeskDot.Core.Storage;

namespace DeskDot.Core.Modules;

public interface IExternalUriLauncher
{
    bool TryOpenHttpUri(Uri uri, out string? errorMessage);
}

public sealed record SearchEngineOption(
    string Id,
    string Name,
    string QueryUrlTemplate);

public sealed class SavedLinkRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class LinksStoreData
{
    public int SchemaVersion { get; set; } = 1;

    public string SelectedEngineId { get; set; } = "duckduckgo";

    public List<SavedLinkRecord> Links { get; set; } = [];
}

public sealed partial class SavedLinkViewModel : ObservableObject
{
    public SavedLinkViewModel(SavedLinkRecord record)
    {
        Record = record;
        _title = record.Title;
        _url = record.Url;
        HostLabel = TryExtractHost(record.Url);
    }

    public SavedLinkRecord Record { get; }

    public Guid Id => Record.Id;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private string _url;

    [ObservableProperty]
    private string _hostLabel;

    public void UpdateFromRecord()
    {
        Title = Record.Title;
        Url = Record.Url;
        HostLabel = TryExtractHost(Record.Url);
    }

    private static string TryExtractHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : url;
}

public sealed partial class LinksModule : ObservableObject, IModule, IDisposable
{
    private readonly JsonFileStore<LinksStoreData> _store;
    private readonly IExternalUriLauncher? _uriLauncher;
    private readonly List<SavedLinkRecord> _records = [];
    private string _selectedEngineId = "duckduckgo";
    private bool _disposed;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 10;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private SearchEngineOption _selectedEngine;

    [ObservableProperty]
    private string _newTitle = string.Empty;

    [ObservableProperty]
    private string _newUrl = string.Empty;

    [ObservableProperty]
    private bool _hasLinks;

    [ObservableProperty]
    private string? _statusMessage;

    public LinksModule(AppPaths paths, IExternalUriLauncher? uriLauncher = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _store = new JsonFileStore<LinksStoreData>(paths.LinksFilePath);
        _uriLauncher = uriLauncher;
        Engines =
        [
            new("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q={0}"),
            new("google", "Google", "https://www.google.com/search?q={0}"),
            new("bing", "Bing", "https://www.bing.com/search?q={0}"),
            new("wikipedia", "Wikipedia", "https://en.wikipedia.org/wiki/Special:Search?search={0}"),
            new("github", "GitHub", "https://github.com/search?q={0}"),
        ];
        _selectedEngine = Engines[0];
        Links = [];
    }

    public string Id => ModuleIds.Links;

    public string DisplayName => "Links";

    public string IconGlyph => "\uE71B";

    public IReadOnlyList<SearchEngineOption> Engines { get; }

    public ObservableCollection<SavedLinkViewModel> Links { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        JsonLoadResult<LinksStoreData> loaded = await _store
            .LoadAsync(static () => new LinksStoreData(), cancellationToken)
            .ConfigureAwait(true);

        _records.Clear();
        _records.AddRange(loaded.Value.Links);
        _selectedEngineId = string.IsNullOrWhiteSpace(loaded.Value.SelectedEngineId)
            ? Engines[0].Id
            : loaded.Value.SelectedEngineId;

        SelectedEngine = Engines.FirstOrDefault(e =>
            string.Equals(e.Id, _selectedEngineId, StringComparison.OrdinalIgnoreCase)) ?? Engines[0];

        if (!string.IsNullOrEmpty(loaded.WarningMessage))
        {
            StatusMessage = loaded.WarningMessage;
        }

        RebuildView();
    }

    public Task OnActivatedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    [RelayCommand]
    private async Task SelectEngineAsync(SearchEngineOption? engine)
    {
        if (engine is null)
        {
            return;
        }

        SelectedEngine = engine;
        _selectedEngineId = engine.Id;
        await PersistAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void ExecuteWebSearch()
    {
        string trimmed = SearchQuery.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            StatusMessage = "Type a search term first.";
            return;
        }

        string urlText = string.Format(
            CultureInfo.InvariantCulture,
            SelectedEngine.QueryUrlTemplate,
            Uri.EscapeDataString(trimmed));

        if (!Uri.TryCreate(urlText, UriKind.Absolute, out Uri? searchUri))
        {
            StatusMessage = "Could not build search URL.";
            return;
        }

        OpenExternalUri(searchUri);
    }

    [RelayCommand]
    private async Task AddLinkAsync()
    {
        if (!TryNormalizeHttpUri(NewUrl, out Uri? normalized))
        {
            StatusMessage = "Enter a valid http:// or https:// URL.";
            return;
        }

        string title = string.IsNullOrWhiteSpace(NewTitle)
            ? normalized!.Host
            : NewTitle.Trim();

        SavedLinkRecord record = new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Url = normalized!.AbsoluteUri,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };

        _records.Insert(0, record);
        NewTitle = string.Empty;
        NewUrl = string.Empty;
        StatusMessage = $"Saved link '{title}'.";
        RebuildView();
        await PersistAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void OpenLink(SavedLinkViewModel? link)
    {
        if (link is null)
        {
            return;
        }

        if (!TryNormalizeHttpUri(link.Url, out Uri? uri) || uri is null)
        {
            StatusMessage = "Saved link has an invalid URL scheme.";
            return;
        }

        OpenExternalUri(uri);
    }

    [RelayCommand]
    private async Task DeleteLinkAsync(SavedLinkViewModel? link)
    {
        if (link is null)
        {
            return;
        }

        _records.Remove(link.Record);
        RebuildView();
        await PersistAsync().ConfigureAwait(true);
    }

    public async Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        _records.Clear();
        StatusMessage = "Saved links cleared.";
        RebuildView();
        await PersistAsync().ConfigureAwait(true);
    }

    public static bool TryNormalizeHttpUri(string? rawInput, out Uri? normalizedUri)
    {
        normalizedUri = null;
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        string candidate = rawInput.Trim();
        if (candidate.Contains(' ', StringComparison.Ordinal) ||
            candidate.Contains('\n', StringComparison.Ordinal) ||
            candidate.Contains('\r', StringComparison.Ordinal))
        {
            return false;
        }

        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            if (candidate.Contains(':', StringComparison.Ordinal))
            {
                return false;
            }

            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? parsed))
        {
            return false;
        }

        bool isHttp = string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

        if (!isHttp || string.IsNullOrWhiteSpace(parsed.Host) || parsed.HostNameType == UriHostNameType.Unknown)
        {
            return false;
        }

        normalizedUri = parsed;
        return true;
    }

    private void OpenExternalUri(Uri uri)
    {
        if (_uriLauncher is null)
        {
            StatusMessage = "Browser launcher is unavailable.";
            return;
        }

        if (_uriLauncher.TryOpenHttpUri(uri, out string? error))
        {
            StatusMessage = $"Opened {uri.Host}";
        }
        else
        {
            StatusMessage = string.IsNullOrWhiteSpace(error) ? "Unable to open URL." : error;
        }
    }

    private void RebuildView()
    {
        Links.Clear();
        foreach (SavedLinkRecord rec in _records)
        {
            Links.Add(new SavedLinkViewModel(rec));
        }

        HasLinks = Links.Count > 0;
    }

    private async Task PersistAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            LinksStoreData data = new()
            {
                SelectedEngineId = _selectedEngineId,
                Links = [.. _records],
            };
            await _store.SaveAsync(data, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Unable to save links: {ex.Message}";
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
