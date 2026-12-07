using System;
using System.IO;
using System.Threading.Tasks;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class ScreenTimeModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.ScreenTimeTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ForegroundAppTracking_SplitsAcrossMidnightAggregatesTopAppsAndPersists()
    {
        AppPaths paths = new(_tempRoot);
        DateTimeOffset nowUtc = new(2026, 11, 28, 23, 55, 0, TimeSpan.Zero);

        using (ScreenTimeModule module = new(paths, () => nowUtc, TimeZoneInfo.Utc))
        {
            await module.InitializeAsync();
            module.OnForegroundAppChanged("code", nowUtc);

            // Advance 10 minutes across UTC midnight: 5 min on Nov 28 + 5 min on Nov 29.
            nowUtc = new DateTimeOffset(2026, 11, 29, 0, 5, 0, TimeSpan.Zero);
            module.OnForegroundAppChanged("msedge", nowUtc);

            // Switch to 10 minutes in msedge on Nov 29.
            nowUtc = new DateTimeOffset(2026, 11, 29, 0, 15, 0, TimeSpan.Zero);
            await module.PauseTrackingAsync(nowUtc);

            Assert.Equal("15m 0s", module.TodayTotalText);
            Assert.Equal(2, module.TopApps.Count);
            Assert.Equal("msedge", module.TopApps[0].ProcessName);
            Assert.Equal("67%", module.TopApps[0].ShareText);
            Assert.Equal("code", module.TopApps[1].ProcessName);
            Assert.Equal("33%", module.TopApps[1].ShareText);

            Assert.Equal(7, module.SevenDayBars.Count);
            DailyUsageBarItem yesterdayBar = module.SevenDayBars[5];
            DailyUsageBarItem todayBar = module.SevenDayBars[6];
            Assert.Equal("2026-11-28", yesterdayBar.DateKey);
            Assert.Equal(300.0, yesterdayBar.TotalSeconds, 1);
            Assert.Equal("2026-11-29", todayBar.DateKey);
            Assert.Equal(900.0, todayBar.TotalSeconds, 1);
        }

        using (ScreenTimeModule reloaded = new(paths, () => nowUtc, TimeZoneInfo.Utc))
        {
            await reloaded.InitializeAsync();
            Assert.Equal("15m 0s", reloaded.TodayTotalText);
            Assert.Equal(7, reloaded.SevenDayBars.Count);
            Assert.Equal(300.0, reloaded.SevenDayBars[5].TotalSeconds, 1);
            Assert.Equal(900.0, reloaded.SevenDayBars[6].TotalSeconds, 1);
        }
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
