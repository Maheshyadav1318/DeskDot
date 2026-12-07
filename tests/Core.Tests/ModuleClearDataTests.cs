using System;
using System.IO;
using System.Threading.Tasks;
using DeskDot.Core.Engine;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class ModuleClearDataTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.ClearTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ClearAllAsync_ResetsPersistedModuleStoresCleanly()
    {
        AppPaths paths = new(_tempRoot);

        using TimerEngine timers = new(paths);
        await timers.InitializeAsync();
        await timers.CreateAndStartAsync("Temp", TimerKind.Countdown, TimeSpan.FromMinutes(5));
        await timers.ClearAllAsync();
        Assert.Empty(timers.GetSnapshot());

        using CalendarModule calendar = new(paths);
        await calendar.InitializeAsync();
        await calendar.AddReminderAsync("Call", DateTimeOffset.UtcNow.AddHours(1));
        await calendar.ClearAllAsync();
        Assert.Empty(calendar.Items);

        using NotesModule notes = new(paths);
        await notes.InitializeAsync();
        await notes.CreateNoteCommand.ExecuteAsync(null);
        await notes.ClearAllAsync();
        Assert.Empty(notes.Notes);

        using LinksModule links = new(paths);
        await links.InitializeAsync();
        links.NewTitle = "Example";
        links.NewUrl = "https://example.com";
        await links.AddLinkCommand.ExecuteAsync(null);
        await links.ClearAllAsync();
        Assert.Empty(links.Links);

        using ScreenTimeModule screenTime = new(paths);
        await screenTime.InitializeAsync();
        DateTimeOffset t0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        screenTime.OnForegroundAppChanged("code", t0);
        screenTime.AdvanceTick(t0.AddMinutes(5), refreshUi: true);
        Assert.True(screenTime.HasTodayUsage);
        await screenTime.ClearAllAsync();
        Assert.False(screenTime.HasTodayUsage);
        Assert.Empty(screenTime.TopApps);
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
