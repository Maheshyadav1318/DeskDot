using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DeskDot.Core.Engine;
using DeskDot.Core.Models;
using DeskDot.Core.Modules;
using DeskDot.Core.Network;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class WeatherModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.WeatherTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public void OpenMeteoParsers_ParseGeocodingAndForecastPayloads()
    {
        const string geoJson = """
            {
              "results": [
                { "name": "Reykjavik", "admin1": "Capital Region", "country": "Iceland", "latitude": 64.1466, "longitude": -21.9426 },
                { "name": "Reykjavik", "country": "Canada", "latitude": 51.0, "longitude": -98.0 }
              ]
            }
            """;

        IReadOnlyList<GeocodingPlace> places = OpenMeteoClient.ParseGeocodingJson(geoJson);
        Assert.Equal(2, places.Count);
        Assert.Equal("Reykjavik, Capital Region, Iceland", places[0].DisplayName);

        const string forecastJson = """
            {
              "current": {
                "time": "2026-11-28T15:00",
                "temperature_2m": 4.2,
                "apparent_temperature": 0.5,
                "relative_humidity_2m": 82,
                "wind_speed_10m": 19.4,
                "weather_code": 2
              },
              "hourly": {
                "time": ["2026-11-28T14:00", "2026-11-28T15:00", "2026-11-28T16:00", "2026-11-28T17:00"],
                "temperature_2m": [3.8, 4.2, 4.0, 3.1],
                "weather_code": [2, 2, 3, 61]
              },
              "daily": {
                "time": ["2026-11-28", "2026-11-29"],
                "weather_code": [2, 61],
                "temperature_2m_max": [5.1, 3.4],
                "temperature_2m_min": [-1.2, -2.0],
                "uv_index_max": [0.8, 0.5],
                "sunrise": ["2026-11-28T10:42", "2026-11-29T10:45"],
                "sunset": ["2026-11-28T15:52", "2026-11-29T15:49"]
              }
            }
            """;

        WeatherForecastPayload payload = OpenMeteoClient.ParseForecastJson(forecastJson);
        Assert.Equal(4.2, payload.CurrentTempC, 2);
        Assert.Equal(82, payload.RelativeHumidityPercent, 1);
        Assert.Equal(19.4, payload.WindSpeedKmh, 1);
        Assert.Equal(0.8, payload.TodayUvMax, 1);
        Assert.Equal("10:42", payload.TodaySunrise);
        Assert.Equal("15:52", payload.TodaySunset);
        Assert.Equal(4, payload.Hourly.Count);
        Assert.Equal(2, payload.Daily.Count);
        Assert.Equal(3, payload.Hourly.Count - 1);
    }

    [Fact]
    public async Task SearchTownToggleUnitsCacheAndOfflineStale_WorkWithoutFakeData()
    {
        AppPaths paths = new(_tempRoot);
        DateTimeOffset nowUtc = new(2026, 11, 28, 15, 0, 0, TimeSpan.Zero);
        FakeWeatherClient fakeClient = new();

        using (SettingsStore settingsStore = new(paths))
        {
            await settingsStore.InitializeAsync();
            WeatherRefreshTracker tracker = new();

            using WeatherModule module = new(paths, settingsStore, fakeClient, tracker, () => nowUtc);
            await module.InitializeAsync();
            Assert.False(module.HasForecast);
            Assert.False(module.HasTownConfigured);

            module.SearchQuery = "Kyoto";
            await module.SearchTownCommand.ExecuteAsync(null);

            Assert.Equal("Kyoto", fakeClient.LastSearchedTown);
            Assert.True(module.HasTownConfigured);
            Assert.True(module.HasForecast);
            Assert.Equal("20°C", module.CurrentTempText);
            Assert.Equal("Kyoto, Japan", module.TownDisplayName);
            Assert.False(module.IsStale);
            Assert.Equal(1, fakeClient.ForecastCalls);

            // Toggle to Fahrenheit without an extra API request.
            await module.ToggleTemperatureUnitCommand.ExecuteAsync(null);
            Assert.True(module.UseFahrenheit);
            Assert.Equal("68°F", module.CurrentTempText);
            Assert.Equal(1, fakeClient.ForecastCalls);

            // Going offline marks cached data stale instead of wiping or faking 0.
            nowUtc = nowUtc.AddMinutes(30);
            module.SetOnline(false);
            Assert.True(module.IsStale);
            Assert.Contains("Stale", module.UpdatedLabelText, StringComparison.Ordinal);
        }

        // Chosen city and unit preference persist across restart with cached forecast.
        using (SettingsStore reloadedStore = new(paths))
        {
            await reloadedStore.InitializeAsync();
            Assert.Equal("Kyoto, Japan", reloadedStore.Current.SelectedWeatherCity);
            Assert.True(reloadedStore.Current.WeatherUseFahrenheit);

            using WeatherModule reloaded = new(paths, reloadedStore, fakeClient, new WeatherRefreshTracker(), () => nowUtc);
            await reloaded.InitializeAsync();
            Assert.True(reloaded.HasTownConfigured);
            Assert.True(reloaded.HasForecast);
            Assert.Equal("68°F", reloaded.CurrentTempText);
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

    private sealed class FakeWeatherClient : IWeatherClient
    {
        public string? LastSearchedTown { get; private set; }

        public int ForecastCalls { get; private set; }

        public Task<IReadOnlyList<GeocodingPlace>> SearchTownAsync(string townName, CancellationToken cancellationToken = default)
        {
            LastSearchedTown = townName;
            IReadOnlyList<GeocodingPlace> places =
            [
                new("Kyoto", null, "Japan", 35.0116, 135.7681),
            ];
            return Task.FromResult(places);
        }

        public Task<WeatherForecastPayload> GetForecastAsync(double latitude, double longitude, CancellationToken cancellationToken = default)
        {
            ForecastCalls++;
            WeatherForecastPayload payload = new()
            {
                CityCurrentLocalTime = new DateTime(2026, 11, 28, 15, 0, 0),
                CurrentTempC = 20.0,
                ApparentTempC = 19.0,
                RelativeHumidityPercent = 55.0,
                WindSpeedKmh = 12.0,
                CurrentWeatherCode = 1,
                TodayUvMax = 4.2,
                TodaySunrise = "06:40",
                TodaySunset = "16:50",
                Hourly =
                [
                    new() { LocalTime = new DateTimeOffset(2026, 11, 28, 15, 0, 0, TimeSpan.Zero), TemperatureC = 20.0, WeatherCode = 1 },
                    new() { LocalTime = new DateTimeOffset(2026, 11, 28, 16, 0, 0, TimeSpan.Zero), TemperatureC = 18.0, WeatherCode = 2 },
                ],
                Daily =
                [
                    new() { LocalDate = new DateTime(2026, 11, 28), WeatherCode = 1, TempMinC = 10.0, TempMaxC = 21.0, UvIndexMax = 4.2, SunriseTime = "06:40", SunsetTime = "16:50" },
                ],
            };
            return Task.FromResult(payload);
        }
    }
}
