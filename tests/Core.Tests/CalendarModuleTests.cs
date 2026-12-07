using System;
using System.IO;
using System.Threading.Tasks;
using DeskDot.Core.Modules;
using DeskDot.Core.Parsing;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class CalendarModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.CalendarTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AddSnoozeComplete_PersistsAcrossReload()
    {
        DateTimeOffset nowUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        AppPaths paths = new(_tempRoot);

        using (CalendarModule module = new(paths, () => nowUtc))
        {
            await module.InitializeAsync();
            await module.AddReminderAsync("Submit status report", nowUtc.AddMinutes(30));

            CalendarItemViewModel item = Assert.Single(module.Items);
            Assert.False(item.IsCompleted);
            Assert.Equal(nowUtc.AddMinutes(30), item.Record.DueAtUtc);

            await module.Snooze10MinCommand.ExecuteAsync(item);
            Assert.Equal(nowUtc.AddMinutes(10), module.Items[0].Record.DueAtUtc);

            await module.ToggleCompleteCommand.ExecuteAsync(module.Items[0]);
            Assert.True(module.Items[0].IsCompleted);
        }

        using (CalendarModule reloaded = new(paths, () => nowUtc))
        {
            await reloaded.InitializeAsync();
            CalendarItemViewModel restored = Assert.Single(reloaded.Items);
            Assert.Equal("Submit status report", restored.Title);
            Assert.True(restored.IsCompleted);
        }
    }

    [Fact]
    public async Task EvaluateDueReminders_FiresSoundAndEventOnce()
    {
        DateTimeOffset currentUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        int alertSounds = 0;
        int dueEvents = 0;
        AppPaths paths = new(_tempRoot);

        using CalendarModule module = new(paths, () => currentUtc, () => alertSounds++);
        module.ReminderDue += (_, _) => dueEvents++;
        await module.InitializeAsync();
        await module.AddReminderAsync("Join architecture call", currentUtc.AddMinutes(5));

        await module.EvaluateDueRemindersAsync();
        Assert.Equal(0, alertSounds);
        Assert.Equal(0, dueEvents);

        currentUtc = currentUtc.AddMinutes(6);
        await module.EvaluateDueRemindersAsync();
        Assert.Equal(1, alertSounds);
        Assert.Equal(1, dueEvents);
        Assert.NotNull(module.DueAlertBanner);

        currentUtc = currentUtc.AddMinutes(1);
        await module.EvaluateDueRemindersAsync();
        Assert.Equal(1, alertSounds);
        Assert.Equal(1, dueEvents);
    }

    [Fact]
    public async Task ImportIcsFile_DeduplicatesByUidAndRejectsOversizedFile()
    {
        Directory.CreateDirectory(_tempRoot);
        string icsPath = Path.Combine(_tempRoot, "team.ics");
        const string icsContent =
            "BEGIN:VCALENDAR\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:ics-1\r\n" +
            "DTSTART:20990101T100000Z\r\n" +
            "SUMMARY:Event One\r\n" +
            "END:VEVENT\r\n" +
            "BEGIN:VEVENT\r\n" +
            "UID:ics-2\r\n" +
            "DTSTART:20990102T100000Z\r\n" +
            "SUMMARY:Event Two\r\n" +
            "END:VEVENT\r\n" +
            "END:VCALENDAR\r\n";
        await File.WriteAllTextAsync(icsPath, icsContent);

        AppPaths paths = new(_tempRoot);
        using CalendarModule module = new(paths);
        await module.InitializeAsync();

        (int imported1, int skipped1) = await module.ImportIcsFileAsync(icsPath);
        Assert.Equal(2, imported1);
        Assert.Equal(0, skipped1);
        Assert.Equal(2, module.Items.Count);

        (int imported2, int skipped2) = await module.ImportIcsFileAsync(icsPath);
        Assert.Equal(0, imported2);
        Assert.Equal(2, skipped2);
        Assert.Equal(2, module.Items.Count);

        string bigPath = Path.Combine(_tempRoot, "oversized.ics");
        using (FileStream fs = new(bigPath, FileMode.Create, FileAccess.Write))
        {
            fs.SetLength(IcsParser.MaxFileSizeBytes + 1024);
        }

        (int bigImported, _) = await module.ImportIcsFileAsync(bigPath);
        Assert.Equal(0, bigImported);
        Assert.Contains("5 MB", module.StatusMessage, StringComparison.OrdinalIgnoreCase);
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
}
