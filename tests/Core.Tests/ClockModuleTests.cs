using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DeskDot.Core.Models;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class ClockModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.ClockTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task UpdateTime_ComputesAnalogAnglesAndDigitalTime()
    {
        AppPaths paths = new(_tempRoot);
        using SettingsStore store = new(paths);
        await store.InitializeAsync();

        await using ClockModule module = new(store);
        await module.InitializeAsync();

        DateTimeOffset sample = new(2026, 11, 28, 3, 30, 15, TimeSpan.Zero);
        module.UpdateTime(sample);

        Assert.Equal("03:30:15", module.DigitalTimeText);
        Assert.Equal(105.0, module.HourAngle, 3);
        Assert.Equal(181.5, module.MinuteAngle, 3);
        Assert.Equal(90.0, module.SecondAngle, 3);
    }

    [Fact]
    public async Task AddAndRemoveWorldClock_PersistsThroughSettingsStore()
    {
        AppPaths paths = new(_tempRoot);

        using (SettingsStore store = new(paths))
        {
            await store.InitializeAsync();
            await using ClockModule module = new(store);
            await module.InitializeAsync();

            TimeZoneOption utc = module.AvailableTimeZones.First(z =>
                string.Equals(z.Id, TimeZoneInfo.Utc.Id, StringComparison.Ordinal));
            module.SelectedTimeZoneToAdd = utc;

            await module.AddWorldClockCommand.ExecuteAsync(null);
            WorldClockEntry entry = Assert.Single(module.WorldClocks);
            Assert.Equal(TimeZoneInfo.Utc.Id, entry.TimeZoneId);
            Assert.False(entry.IsUnavailable);
            Assert.True(module.HasWorldClocks);
        }

        using (SettingsStore reloaded = new(paths))
        {
            await reloaded.InitializeAsync();
            Assert.Contains(TimeZoneInfo.Utc.Id, reloaded.Current.WorldClockTimeZoneIds);

            await using ClockModule moduleReloaded = new(reloaded);
            await moduleReloaded.InitializeAsync();
            WorldClockEntry restored = Assert.Single(moduleReloaded.WorldClocks);

            await moduleReloaded.RemoveWorldClockCommand.ExecuteAsync(restored);
            Assert.Empty(moduleReloaded.WorldClocks);
            Assert.Empty(reloaded.Current.WorldClockTimeZoneIds);
        }
    }

    [Fact]
    public async Task SyncWorldClocks_UnknownTimeZoneShowsUnavailableInsteadOfThrowing()
    {
        AppPaths paths = new(_tempRoot);
        using SettingsStore store = new(paths);
        await store.InitializeAsync();

        await using ClockModule module = new(store);
        await module.InitializeAsync();

        AppSettings custom = store.Current.Clone();
        custom.WorldClockTimeZoneIds.Add("Mars/OlympusMons");
        module.SyncWorldClocksFromSettings(custom);

        WorldClockEntry entry = Assert.Single(module.WorldClocks);
        Assert.True(entry.IsUnavailable);
        Assert.Equal("Unavailable", entry.TimeText);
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
