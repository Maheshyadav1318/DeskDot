using System;
using System.IO;
using System.Text;

namespace DeskDot.Core.Diagnostics;

public sealed class OperationalLogger
{
    public const long DefaultMaxFileBytes = 262_144;

    private readonly object _syncLock = new();
    private readonly string _logFilePath;
    private readonly long _maxFileBytes;

    public OperationalLogger(AppPaths paths, long maxFileBytes = DefaultMaxFileBytes)
        : this(
            (paths ?? throw new ArgumentNullException(nameof(paths))).OperationalLogFilePath,
            maxFileBytes)
    {
    }

    public OperationalLogger(string logFilePath, long maxFileBytes = DefaultMaxFileBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logFilePath);
        _logFilePath = Path.GetFullPath(logFilePath);
        _maxFileBytes = Math.Max(4_096, maxFileBytes);
    }

    public string LogFilePath => _logFilePath;

    public void LogInfo(string category, string message)
    {
        WriteLine("INFO", category, message);
    }

    public void LogWarning(string category, string message)
    {
        WriteLine("WARN", category, message);
    }

    public void LogException(string context, Exception? exception)
    {
        if (exception is null)
        {
            WriteLine("ERROR", context, "Unknown exception (null).");
            return;
        }

        StringBuilder sb = new();
        Exception? current = exception;
        int depth = 0;
        while (current is not null && depth < 4)
        {
            if (depth > 0)
            {
                sb.Append(" | Inner: ");
            }

            sb.Append(current.GetType().Name);
            if (current.HResult != 0)
            {
                sb.Append($"(0x{current.HResult:X8})");
            }

            string? site = current.TargetSite is not null
                ? $"{current.TargetSite.DeclaringType?.Name}.{current.TargetSite.Name}"
                : null;
            if (!string.IsNullOrWhiteSpace(site))
            {
                sb.Append($" at {site}");
            }

            string cleanMessage = SanitizeSingleLine(current.Message, 320);
            if (!string.IsNullOrWhiteSpace(cleanMessage))
            {
                sb.Append($": {cleanMessage}");
            }

            current = current.InnerException;
            depth++;
        }

        WriteLine("ERROR", context, sb.ToString());
    }

    private void WriteLine(string level, string category, string message)
    {
        string cleanCategory = SanitizeSingleLine(string.IsNullOrWhiteSpace(category) ? "General" : category, 48);
        string cleanMessage = SanitizeSingleLine(message, 600);
        string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{level}] [{cleanCategory}] {cleanMessage}{Environment.NewLine}";

        lock (_syncLock)
        {
            try
            {
                string? directory = Path.GetDirectoryName(_logFilePath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                RotateIfNeeded();
                File.AppendAllText(_logFilePath, line, Encoding.UTF8);
            }
            catch
            {
                // Operational logging is best-effort and must never throw back into callers.
            }
        }
    }

    private void RotateIfNeeded()
    {
        FileInfo info = new(_logFilePath);
        if (!info.Exists || info.Length < _maxFileBytes)
        {
            return;
        }

        string archivePath = _logFilePath + ".1";
        File.Move(_logFilePath, archivePath, overwrite: true);
    }

    private static string SanitizeSingleLine(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string singleLine = value
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace('\t', ' ')
            .Trim();

        return singleLine.Length <= maxLength
            ? singleLine
            : string.Concat(singleLine.AsSpan(0, maxLength - 3), "...");
    }
}
