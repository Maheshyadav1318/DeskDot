using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DeskDot.Core.Network;

public sealed record GeocodingPlace(
    string Name,
    string? Admin1,
    string? Country,
    double Latitude,
    double Longitude)
{
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Admin1) && !string.IsNullOrWhiteSpace(Country))
            {
                return $"{Name}, {Admin1}, {Country}";
            }

            if (!string.IsNullOrWhiteSpace(Country))
            {
                return $"{Name}, {Country}";
            }

            return Name;
        }
    }
}

public sealed class HourlyWeatherPoint
{
    public DateTimeOffset LocalTime { get; set; }

    public double TemperatureC { get; set; }

    public int WeatherCode { get; set; }
}

public sealed class DailyWeatherPoint
{
    public DateTime LocalDate { get; set; }

    public int WeatherCode { get; set; }

    public double TempMinC { get; set; }

    public double TempMaxC { get; set; }

    public double UvIndexMax { get; set; }

    public string? SunriseTime { get; set; }

    public string? SunsetTime { get; set; }
}

public sealed class WeatherForecastPayload
{
    public DateTime? CityCurrentLocalTime { get; set; }

    public double CurrentTempC { get; set; }

    public double ApparentTempC { get; set; }

    public double RelativeHumidityPercent { get; set; }

    public double WindSpeedKmh { get; set; }

    public int CurrentWeatherCode { get; set; }

    public double TodayUvMax { get; set; }

    public string? TodaySunrise { get; set; }

    public string? TodaySunset { get; set; }

    public List<HourlyWeatherPoint> Hourly { get; set; } = [];

    public List<DailyWeatherPoint> Daily { get; set; } = [];
}

public interface IWeatherClient
{
    Task<IReadOnlyList<GeocodingPlace>> SearchTownAsync(string townName, CancellationToken cancellationToken = default);

    Task<WeatherForecastPayload> GetForecastAsync(double latitude, double longitude, CancellationToken cancellationToken = default);
}

public sealed class OpenMeteoClient : IWeatherClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private bool _disposed;

    public OpenMeteoClient(HttpClient? httpClient = null)
    {
        if (httpClient is null)
        {
            _httpClient = BoundedHttpClient.CreateDefault();
            _ownsClient = true;
        }
        else
        {
            _httpClient = httpClient;
            _ownsClient = false;
        }
    }

    public async Task<IReadOnlyList<GeocodingPlace>> SearchTownAsync(
        string townName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(townName);
        string escaped = Uri.EscapeDataString(townName.Trim());
        Uri uri = new($"https://geocoding-api.open-meteo.com/v1/search?name={escaped}&count=6&language=en&format=json");

        string json = await BoundedHttpClient.GetBoundedStringAsync(_httpClient, uri, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return ParseGeocodingJson(json);
    }

    public async Task<WeatherForecastPayload> GetForecastAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        string latStr = latitude.ToString("F4", CultureInfo.InvariantCulture);
        string lonStr = longitude.ToString("F4", CultureInfo.InvariantCulture);
        Uri uri = new(
            $"https://api.open-meteo.com/v1/forecast?latitude={latStr}&longitude={lonStr}" +
            "&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m" +
            "&hourly=temperature_2m,weather_code" +
            "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,uv_index_max" +
            "&timezone=auto&forecast_days=5");

        string json = await BoundedHttpClient.GetBoundedStringAsync(_httpClient, uri, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return ParseForecastJson(json);
    }

    public static IReadOnlyList<GeocodingPlace> ParseGeocodingJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<GeocodingPlace> list = [];
        foreach (JsonElement item in results.EnumerateArray())
        {
            if (!item.TryGetProperty("name", out JsonElement nameEl) ||
                !item.TryGetProperty("latitude", out JsonElement latEl) ||
                !item.TryGetProperty("longitude", out JsonElement lonEl))
            {
                continue;
            }

            string? name = nameEl.GetString();
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            string? admin1 = item.TryGetProperty("admin1", out JsonElement adminEl) ? adminEl.GetString() : null;
            string? country = item.TryGetProperty("country", out JsonElement countryEl) ? countryEl.GetString() : null;
            list.Add(new GeocodingPlace(name, admin1, country, latEl.GetDouble(), lonEl.GetDouble()));
        }

        return list;
    }

    public static WeatherForecastPayload ParseForecastJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        if (!root.TryGetProperty("current", out JsonElement current))
        {
            throw new InvalidOperationException("Open-Meteo response missing 'current' object.");
        }

        WeatherForecastPayload payload = new()
        {
            CityCurrentLocalTime = current.TryGetProperty("time", out JsonElement ctEl) &&
                                   DateTime.TryParse(ctEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime ctDt)
                ? ctDt
                : null,
            CurrentTempC = ReadDouble(current, "temperature_2m"),
            ApparentTempC = ReadDouble(current, "apparent_temperature"),
            RelativeHumidityPercent = ReadDouble(current, "relative_humidity_2m"),
            WindSpeedKmh = ReadDouble(current, "wind_speed_10m"),
            CurrentWeatherCode = ReadInt(current, "weather_code"),
        };

        if (root.TryGetProperty("hourly", out JsonElement hourly) &&
            hourly.TryGetProperty("time", out JsonElement hTimes) &&
            hourly.TryGetProperty("temperature_2m", out JsonElement hTemps) &&
            hTimes.ValueKind == JsonValueKind.Array &&
            hTemps.ValueKind == JsonValueKind.Array)
        {
            hourly.TryGetProperty("weather_code", out JsonElement hCodes);
            int count = Math.Min(hTimes.GetArrayLength(), hTemps.GetArrayLength());
            for (int i = 0; i < count; i++)
            {
                string? timeStr = hTimes[i].GetString();
                if (!DateTimeOffset.TryParse(timeStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset parsedTime))
                {
                    continue;
                }

                if (hTemps[i].ValueKind != JsonValueKind.Number)
                {
                    continue;
                }

                int code = hCodes.ValueKind == JsonValueKind.Array && i < hCodes.GetArrayLength() && hCodes[i].ValueKind == JsonValueKind.Number
                    ? hCodes[i].GetInt32()
                    : payload.CurrentWeatherCode;

                payload.Hourly.Add(new HourlyWeatherPoint
                {
                    LocalTime = parsedTime,
                    TemperatureC = hTemps[i].GetDouble(),
                    WeatherCode = code,
                });
            }
        }

        if (root.TryGetProperty("daily", out JsonElement daily) &&
            daily.TryGetProperty("time", out JsonElement dTimes) &&
            dTimes.ValueKind == JsonValueKind.Array)
        {
            daily.TryGetProperty("weather_code", out JsonElement dCodes);
            daily.TryGetProperty("temperature_2m_max", out JsonElement dMax);
            daily.TryGetProperty("temperature_2m_min", out JsonElement dMin);
            daily.TryGetProperty("uv_index_max", out JsonElement dUv);
            daily.TryGetProperty("sunrise", out JsonElement dSunrise);
            daily.TryGetProperty("sunset", out JsonElement dSunset);

            int count = dTimes.GetArrayLength();
            for (int i = 0; i < count; i++)
            {
                string? dayStr = dTimes[i].GetString();
                if (!DateTime.TryParseExact(dayStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDay))
                {
                    continue;
                }

                DailyWeatherPoint day = new()
                {
                    LocalDate = parsedDay,
                    WeatherCode = ReadArrayInt(dCodes, i),
                    TempMaxC = ReadArrayDouble(dMax, i),
                    TempMinC = ReadArrayDouble(dMin, i),
                    UvIndexMax = ReadArrayDouble(dUv, i),
                    SunriseTime = ExtractClockPart(ReadArrayString(dSunrise, i)),
                    SunsetTime = ExtractClockPart(ReadArrayString(dSunset, i)),
                };
                payload.Daily.Add(day);
            }

            if (payload.Daily.Count > 0)
            {
                payload.TodayUvMax = payload.Daily[0].UvIndexMax;
                payload.TodaySunrise = payload.Daily[0].SunriseTime;
                payload.TodaySunset = payload.Daily[0].SunsetTime;
            }
        }

        return payload;
    }

    public static string DescribeWeatherCode(int code) => code switch
    {
        0 => "Clear sky",
        1 => "Mainly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle",
        56 or 57 => "Freezing drizzle",
        61 or 63 or 65 => "Rain",
        66 or 67 => "Freezing rain",
        71 or 73 or 75 => "Snow",
        77 => "Snow grains",
        80 or 81 or 82 => "Rain showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorm",
        96 or 99 => "Thunderstorm with hail",
        _ => "Mixed conditions",
    };

    public static string GlyphForWeatherCode(int code) => code switch
    {
        0 or 1 => "\uE706",
        2 or 3 => "\uE753",
        45 or 48 => "\uE9C0",
        51 or 53 or 55 or 56 or 57 or 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => "\uE9BE",
        71 or 73 or 75 or 77 or 85 or 86 => "\uE9C2",
        95 or 96 or 99 => "\uE945",
        _ => "\uE753",
    };

    private static double ReadDouble(JsonElement parent, string prop) =>
        parent.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number
            ? el.GetDouble()
            : 0.0;

    private static int ReadInt(JsonElement parent, string prop) =>
        parent.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Number
            ? el.GetInt32()
            : 0;

    private static double ReadArrayDouble(JsonElement arr, int index) =>
        arr.ValueKind == JsonValueKind.Array && index < arr.GetArrayLength() && arr[index].ValueKind == JsonValueKind.Number
            ? arr[index].GetDouble()
            : 0.0;

    private static int ReadArrayInt(JsonElement arr, int index) =>
        arr.ValueKind == JsonValueKind.Array && index < arr.GetArrayLength() && arr[index].ValueKind == JsonValueKind.Number
            ? arr[index].GetInt32()
            : 0;

    private static string? ReadArrayString(JsonElement arr, int index) =>
        arr.ValueKind == JsonValueKind.Array && index < arr.GetArrayLength()
            ? arr[index].GetString()
            : null;

    private static string? ExtractClockPart(string? isoDateTime)
    {
        if (string.IsNullOrWhiteSpace(isoDateTime))
        {
            return null;
        }

        int tIdx = isoDateTime.IndexOf('T');
        return tIdx >= 0 && tIdx + 6 <= isoDateTime.Length
            ? isoDateTime.Substring(tIdx + 1, 5)
            : isoDateTime;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }
}
