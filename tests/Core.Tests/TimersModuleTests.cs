using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using DeskDot.Core.Engine;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class TimersModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.TimersModuleTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task PresetsStopwatchAndHomeSummary_UpdateCleanly()
    {
        DateTimeOffset nowUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        long freq = Stopwatch.Frequency;
        long ts = 100 * freq;
        int alerts = 0;

        AppPaths paths = new(_tempRoot);
        using TimerEngine engine = new(paths, () => nowUtc, () => ts);
        await engine.InitializeAsync();

        await using TimersModule timers = new(engine, () => alerts++);
        await timers.InitializeAsync();
        await timers.StartFocus25Command.ExecuteAsync(null);

        TimerItemViewModel item = Assert.Single(timers.Timers);
        Assert.Equal("Focus (25m)", item.Label);
        Assert.True(item.IsRunning);
        Assert.True(timers.HasActiveTimer);
        Assert.Contains("Focus (25m)", timers.HomeFocusSummary, StringComparison.Ordinal);

        ts += 25 * 60 * freq + freq;
        await engine.EvaluateCompletionsAsync();

        Assert.Equal(1, alerts);
        Assert.NotNull(timers.LastCompletedBanner);

        timers.ToggleStopwatchCommand.Execute(null);
        Assert.True(timers.IsStopwatchRunning);
        timers.LapStopwatchCommand.Execute(null);
        timers.ResetStopwatchCommand.Execute(null);
        Assert.False(timers.IsStopwatchRunning);
        Assert.Empty(timers.StopwatchLaps);
    }

    [Fact]
    public async Task HomeShellModule_HidesDisabledModuleCardsAndSyncsSummaries()
    {
        AppPaths paths = new(_tempRoot);
        using TimerEngine engine = new(paths);
        await engine.InitializeAsync();

        await using TimersModule timers = new(engine);
        await timers.InitializeAsync();
        using CalendarModule calendar = new(paths);
        await calendar.InitializeAsync();
        using NotesModule notes = new(paths);
        await notes.InitializeAsync();

        await using HomeShellModule home = new();
        await home.InitializeAsync();

        home.UpdateEnabledCards(new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            [ModuleIds.System] = false,
            [ModuleIds.Timers] = true,
            [ModuleIds.Calendar] = false,
            [ModuleIds.Notes] = true,
        });

        Assert.False(home.IsSystemCardVisible);
        Assert.True(home.IsTimersCardVisible);
        Assert.False(home.IsCalendarCardVisible);
        Assert.True(home.IsNotesCardVisible);

        await calendar.AddReminderAsync("Prepare release tag", DateTimeOffset.UtcNow.AddHours(2));
        home.SyncModuleSummaries(timers, calendar, notes);

        Assert.Equal(timers.HomeFocusSummary, home.FocusTimerSummaryText);
        Assert.Contains("Prepare release tag", home.NextReminderSummaryText, StringComparison.Ordinal);
        Assert.Equal("No pinned note", home.PinnedNoteTitleText);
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
