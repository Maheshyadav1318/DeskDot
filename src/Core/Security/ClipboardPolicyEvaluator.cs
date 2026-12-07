using System;
using System.Collections.Generic;
using System.IO;

namespace DeskDot.Core.Security;

public sealed record ClipboardCaptureMetadata(
    bool HasExcludeFromMonitorProcessing,
    bool? CanIncludeInClipboardHistory,
    string? SourceProcessName);

public enum ClipboardFilterDecision
{
    Allow = 0,
    SkipExcludedMarker = 1,
    SkipHistoryDisabled = 2,
    SkipBlocklistedProcess = 3,
}

public static class ClipboardPolicyEvaluator
{
    public static ClipboardFilterDecision Evaluate(
        ClipboardCaptureMetadata metadata,
        IEnumerable<string> blockedProcessNames)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(blockedProcessNames);

        if (metadata.HasExcludeFromMonitorProcessing)
        {
            return ClipboardFilterDecision.SkipExcludedMarker;
        }

        if (metadata.CanIncludeInClipboardHistory == false)
        {
            return ClipboardFilterDecision.SkipHistoryDisabled;
        }

        if (!string.IsNullOrWhiteSpace(metadata.SourceProcessName))
        {
            string stem = NormalizeProcessName(metadata.SourceProcessName);
            foreach (string blocked in blockedProcessNames)
            {
                if (string.IsNullOrWhiteSpace(blocked))
                {
                    continue;
                }

                string normalizedBlocked = NormalizeProcessName(blocked);
                if (string.Equals(stem, normalizedBlocked, StringComparison.OrdinalIgnoreCase))
                {
                    return ClipboardFilterDecision.SkipBlocklistedProcess;
                }
            }
        }

        return ClipboardFilterDecision.Allow;
    }

    public static string NormalizeProcessName(string processNameOrPath)
    {
        string trimmed = processNameOrPath.Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        string fileName = Path.GetFileName(trimmed);
        if (fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            fileName = fileName[..^4];
        }

        return fileName.ToLowerInvariant();
    }
}
