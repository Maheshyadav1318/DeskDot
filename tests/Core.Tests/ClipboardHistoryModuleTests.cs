using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using DeskDot.Core.Engine;
using DeskDot.Core.Models;
using DeskDot.Core.Modules;
using DeskDot.Core.Security;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class ClipboardHistoryModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.ClipboardModuleTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RecordCapture_EncryptsPerItemWithDpapiAndReloadsCleanly()
    {
        AppPaths paths = new(_tempRoot);
        DpapiDataProtector protector = new();
        FakeClipboardWriter writer = new();
        DateTimeOffset nowUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

        const string secretText = "ConfidentialToken_DeskDot_98765";
        const string linkUrl = "https://example.org/docs/guide";
        byte[] samplePngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        using (ClipboardHistoryModule module = new(paths, protector, writer, () => nowUtc))
        {
            await module.InitializeAsync();
            await module.RecordCaptureAsync(new ClipboardCapturedEvent(
                ClipboardPayloadKind.Text,
                secretText,
                null,
                null,
                "notepad",
                nowUtc));

            await module.RecordCaptureAsync(new ClipboardCapturedEvent(
                ClipboardPayloadKind.Link,
                linkUrl,
                null,
                null,
                "msedge",
                nowUtc.AddSeconds(1)));

            await module.RecordCaptureAsync(new ClipboardCapturedEvent(
                ClipboardPayloadKind.Image,
                null,
                samplePngHeader,
                null,
                "mspaint",
                nowUtc.AddSeconds(2)));

            await module.RecordCaptureAsync(new ClipboardCapturedEvent(
                ClipboardPayloadKind.FileDrop,
                null,
                null,
                [@"C:\Users\Public\report.txt"],
                "explorer",
                nowUtc.AddSeconds(3)));

            Assert.Equal(4, module.AllItemsSnapshot.Count);
        }

        string rawJson = await File.ReadAllTextAsync(paths.ClipboardFilePath);
        Assert.DoesNotContain(secretText, rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain(linkUrl, rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain("report.txt", rawJson, StringComparison.Ordinal);

        using (ClipboardHistoryModule reloaded = new(paths, protector, writer, () => nowUtc.AddMinutes(5)))
        {
            await reloaded.InitializeAsync();
            Assert.Equal(4, reloaded.AllItemsSnapshot.Count);
            Assert.Contains(reloaded.AllItemsSnapshot, i => i.TextContent == secretText);
            Assert.Contains(reloaded.AllItemsSnapshot, i => i.TextContent == linkUrl && i.Kind == ClipboardPayloadKind.Link);
            Assert.Contains(reloaded.AllItemsSnapshot, i => i.Kind == ClipboardPayloadKind.Image && i.ImageBytes?.Length == samplePngHeader.Length);
            Assert.Contains(reloaded.AllItemsSnapshot, i => i.Kind == ClipboardPayloadKind.FileDrop && i.FilePaths.Count == 1);
        }
    }

    [Fact]
    public async Task FiltersSearchPinCopySuppressionCapAndClearAll_WorkAsExpected()
    {
        AppPaths paths = new(_tempRoot);
        DpapiDataProtector protector = new();
        FakeClipboardWriter writer = new();
        DateTimeOffset nowUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

        using ClipboardHistoryModule module = new(paths, protector, writer, () => nowUtc);
        await module.InitializeAsync();

        AppSettings settings = AppSettings.CreateDefault();
        settings.ClipboardMaxItems = 20;
        settings.ClipboardRetentionDays = 2;
        module.ApplySettings(settings);

        // Capture both items fresh, pin one, then advance clock 5 days beyond retention.
        await module.RecordCaptureAsync(new ClipboardCapturedEvent(
            ClipboardPayloadKind.Text,
            "Expired Invoice Draft",
            null,
            null,
            "notepad",
            nowUtc));

        await module.RecordCaptureAsync(new ClipboardCapturedEvent(
            ClipboardPayloadKind.Text,
            "Pinned Reference Key",
            null,
            null,
            "code",
            nowUtc.AddSeconds(1)));

        await module.TogglePinItemCommand.ExecuteAsync(module.AllItemsSnapshot[0]);
        nowUtc = nowUtc.AddDays(5);
        await module.PruneExpiredAsync();

        Assert.Single(module.AllItemsSnapshot);
        Assert.Equal("Pinned Reference Key", module.AllItemsSnapshot[0].TextContent);

        await module.RecordCaptureAsync(new ClipboardCapturedEvent(
            ClipboardPayloadKind.Link,
            "https://deskdot.local/invoice-42",
            null,
            null,
            "msedge",
            nowUtc));

        await module.RecordCaptureAsync(new ClipboardCapturedEvent(
            ClipboardPayloadKind.Image,
            null,
            Encoding.UTF8.GetBytes("PNGDATA"),
            null,
            "snippingtool",
            nowUtc.AddSeconds(1)));

        module.SetFilterCommand.Execute(ClipboardFilterKind.Links);
        Assert.Single(module.FilteredItems);
        Assert.Equal(ClipboardPayloadKind.Link, module.FilteredItems[0].Kind);

        module.SetFilterCommand.Execute(ClipboardFilterKind.All);
        module.SearchQuery = "invoice";
        Assert.Single(module.FilteredItems);

        // Copy back should suppress immediate re-capture of same content.
        module.CopyBackCommand.Execute(module.FilteredItems[0]);
        Assert.Equal(1, writer.WriteCount);

        bool recordedDuplicate = await module.RecordCaptureAsync(new ClipboardCapturedEvent(
            ClipboardPayloadKind.Link,
            "https://deskdot.local/invoice-42",
            null,
            null,
            "deskdot",
            nowUtc.AddSeconds(1)));
        Assert.False(recordedDuplicate);

        await module.ClearAllCommand.ExecuteAsync(null);
        Assert.Empty(module.AllItemsSnapshot);
        Assert.Empty(module.FilteredItems);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class FakeClipboardWriter : IClipboardWriter
    {
        public int WriteCount { get; private set; }

        public bool TrySetClipboard(ClipboardHistoryItemViewModel item, out string? errorMessage)
        {
            WriteCount++;
            errorMessage = null;
            return true;
        }
    }
}
