using System;
using System.Threading;
using System.Threading.Tasks;
using DeskDot.Core.Storage;

namespace DeskDot.Core.Models;

public sealed class SettingsStore : IDisposable
{
    private readonly JsonFileStore<AppSettings> _fileStore;
    private AppSettings _current = AppSettings.CreateDefault();
    private bool _disposed;

    public SettingsStore(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _fileStore = new JsonFileStore<AppSettings>(paths.SettingsFilePath);
    }

    public event EventHandler<AppSettings>? SettingsChanged;

    public AppSettings Current => _current;

    public string? LastLoadWarning { get; private set; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        JsonLoadResult<AppSettings> result = await _fileStore
            .LoadAsync(AppSettings.CreateDefault, cancellationToken)
            .ConfigureAwait(false);

        result.Value.Normalize();
        _current = result.Value;
        LastLoadWarning = result.WarningMessage;

        if (!result.LoadedFromDisk || result.RecoveredFromCorruption)
        {
            await _fileStore.SaveAsync(_current, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task UpdateAsync(Action<AppSettings> mutate, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(mutate);

        AppSettings updated = _current.Clone();
        mutate(updated);
        updated.Normalize();

        _current = updated;
        await _fileStore.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        SettingsChanged?.Invoke(this, updated);
    }

    public async Task ReplaceAsync(AppSettings newSettings, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(newSettings);

        AppSettings copy = newSettings.Clone();
        copy.Normalize();

        _current = copy;
        await _fileStore.SaveAsync(copy, cancellationToken).ConfigureAwait(false);
        SettingsChanged?.Invoke(this, copy);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _fileStore.Dispose();
    }
}
