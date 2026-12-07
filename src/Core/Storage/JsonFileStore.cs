using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace DeskDot.Core.Storage;

public sealed record JsonLoadResult<T>(
    T Value,
    bool LoadedFromDisk,
    bool RecoveredFromCorruption,
    string? WarningMessage);

public sealed class JsonFileStore<T> : IDisposable
{
    private readonly string _filePath;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public JsonFileStore(string filePath, JsonSerializerOptions? serializerOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
        _serializerOptions = serializerOptions ?? CreateDefaultOptions();
    }

    public string FilePath => _filePath;

    public static JsonSerializerOptions CreateDefaultOptions() => new()
    {
        WriteIndented = true,
        MaxDepth = 32,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<JsonLoadResult<T>> LoadAsync(Func<T> createDefault, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(createDefault);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath))
            {
                return new JsonLoadResult<T>(createDefault(), LoadedFromDisk: false, RecoveredFromCorruption: false, WarningMessage: null);
            }

            await using FileStream stream = new(
                _filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true);

            if (stream.Length == 0)
            {
                return new JsonLoadResult<T>(createDefault(), LoadedFromDisk: false, RecoveredFromCorruption: true, WarningMessage: "Settings file was empty; restored defaults.");
            }

            T? deserialized = await JsonSerializer.DeserializeAsync<T>(stream, _serializerOptions, cancellationToken).ConfigureAwait(false);
            if (deserialized is null)
            {
                return new JsonLoadResult<T>(createDefault(), LoadedFromDisk: false, RecoveredFromCorruption: true, WarningMessage: "File contained null JSON; restored defaults.");
            }

            return new JsonLoadResult<T>(deserialized, LoadedFromDisk: true, RecoveredFromCorruption: false, WarningMessage: null);
        }
        catch (JsonException)
        {
            TryBackupCorruptFile();
            return new JsonLoadResult<T>(
                createDefault(),
                LoadedFromDisk: false,
                RecoveredFromCorruption: true,
                WarningMessage: $"Corrupt JSON detected in {Path.GetFileName(_filePath)}; backed up and restored defaults.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(T value, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(value);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = _filePath + ".tmp";
            await using (FileStream stream = new(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, value, _serializerOptions, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(tempPath, _filePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                string backupPath = $"{_filePath}.corrupt.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
                File.Move(_filePath, backupPath, overwrite: true);
            }
        }
        catch (IOException)
        {
            // Ignore backup error if file is locked by another handle.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore backup error when permissions prevent rename.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }
}
