using System;
using System.IO;
using DeskDot.Core.Diagnostics;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class OperationalLoggerTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.Tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public void LogException_WritesSingleLineSanitizedEntryAndRotatesAtThreshold()
    {
        AppPaths paths = new(_tempRoot);
        OperationalLogger logger = new(paths, maxFileBytes: 4_096);

        logger.LogException("Startup", new InvalidOperationException("Line1\r\nLine2\tDetails", new ArgumentException("Bad arg")));

        Assert.True(File.Exists(paths.OperationalLogFilePath));
        string content = File.ReadAllText(paths.OperationalLogFilePath);
        Assert.Contains("[ERROR] [Startup]", content);
        Assert.Contains("InvalidOperationException", content);
        Assert.Contains("Line1 Line2 Details", content);
        Assert.Contains("Inner: ArgumentException", content);

        for (int i = 0; i < 60; i++)
        {
            logger.LogInfo("Stress", $"Operational entry number {i:D3} padding to trigger bounded rotation cleanly.");
        }

        Assert.True(File.Exists(paths.OperationalLogFilePath + ".1"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
