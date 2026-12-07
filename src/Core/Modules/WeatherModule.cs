using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Engine;
using DeskDot.Core.Models;
using DeskDot.Core.Network;
using DeskDot.Core.Storage;

namespace DeskDot.Core.Modules;

public sealed class WeatherCacheData
{
    public int SchemaVersion { get; set; } = 1;

    public string TownLabel { get; set; } = string.Empty;

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public DateTimeOffset FetchedAtUtc { get; set; }

    public DateTimeOffset FetchedAtLocal { get; set; }

    public WeatherForecastPayload? Forecast { get; set; }
}

public sealed record HourlyChartPointViewModel(
    string HourLabel,
    string TempLabel,
    string Glyph,
    double ScaledHeightPx,
    string TooltipText);

public sealed record DailyForecastViewModel(
    string DayName,
    string Glyph,
    string ConditionLabel,
    string LowText,
    string HighText);

public sealed partial class WeatherModule : ObservableObject, IModule, IDisposable
{
    private const double MaxHourlyBarHeightPx = 30.0;

    private readonly SettingsStore _settingsStore;
    private readonly JsonFileStore<WeatherCacheData> _cacheStore;
    private readonly IWeatherClient _weatherClient;
    private readonly WeatherRefreshTracker _refreshTracker;
    private readonly Func<DateTimeOffset> _utcNow;

    private WeatherCacheData? _cachedData;
    private bool _isOnline = true;
    private bool _isRefreshing;
    private bool _disposed;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 5;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private bool _useFahrenheit;

    [ObservableProperty]
    private bool _hasForecast;

    [ObservableProperty]
    private bool _hasTownConfigured;

    [ObservableProperty]
    private bool _hasCandidates;

    [ObservableProperty]
    private string _townDisplayName = "No town selected";

    [ObservableProperty]
    private string _currentTempText = "--";

    [ObservableProperty]
    private string _feelsLikeText = "--";

    [ObservableProperty]
    private string _conditionText = "Search for a town to view weather";

    [ObservableProperty]
    private string _conditionGlyph = "\uE753";

    [ObservableProperty]
    private string _detailsLineText = string.Empty;

    [ObservableProperty]
    private string _sunTimesText = string.Empty;

    [ObservableProperty]
    private string _updatedLabelText = "Not updated yet";

    [ObservableProperty]
    private bool _isStale;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string _homeSummaryText = "Choose a town in Weather";

    public WeatherModule(
        AppPaths paths,
        SettingsStore settingsStore,
        IWeatherClient weatherClient,
        WeatherRefreshTracker? refreshTracker = null,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _weatherClient = weatherClient ?? throw new ArgumentNullException(nameof(weatherClient));
        _cacheStore = new JsonFileStore<WeatherCacheData>(paths.WeatherCacheFilePath);
        _refreshTracker = refreshTracker ?? new WeatherRefreshTracker();
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

        Candidates = [];
        HourlyPoints = [];
        DailyForecasts = [];
    }

    public string Id => ModuleIds.Weather;

    public string DisplayName => "Weather";

    public string IconGlyph => "\uE753";

    public string UnitToggleLabel => UseFahrenheit ? "°F" : "°C";

    public ObservableCollection<GeocodingPlace> Candidates { get; }

    public ObservableCollection<HourlyChartPointViewModel> HourlyPoints { get; }

    public ObservableCollection<DailyForecastViewModel> DailyForecasts { get; }

    partial void OnUseFahrenheitChanged(bool value)
    {
        OnPropertyChanged(nameof(UnitToggleLabel));
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        UseFahrenheit = _settingsStore.Current.WeatherUseFahrenheit;

        JsonLoadResult<WeatherCacheData> loaded = await _cacheStore
            .LoadAsync(static () => new WeatherCacheData(), cancellationToken)
            .ConfigureAwait(true);

        AppSettings currentSettings = _settingsStore.Current;
        HasTownConfigured = !string.IsNullOrWhiteSpace(currentSettings.SelectedWeatherCity) &&
                            currentSettings.SelectedWeatherLatitude.HasValue &&
                            currentSettings.SelectedWeatherLongitude.HasValue;

        if (HasTownConfigured)
        {
            TownDisplayName = currentSettings.SelectedWeatherCity!;
            SearchQuery = currentSettings.SelectedWeatherCity!;
        }

        if (loaded.LoadedFromDisk &&
            loaded.Value.Forecast is not null &&
            HasTownConfigured &&
            Math.Abs(loaded.Value.Latitude - currentSettings.SelectedWeatherLatitude!.Value) < 0.01 &&
            Math.Abs(loaded.Value.Longitude - currentSettings.SelectedWeatherLongitude!.Value) < 0.01)
        {
            _cachedData = loaded.Value;
            _refreshTracker.RecordSuccess(loaded.Value.FetchedAtUtc, loaded.Value.FetchedAtLocal);
            RenderForecast();
        }
        else if (HasTownConfigured)
        {
            HomeSummaryText = $"{TownDisplayName} · Pending refresh";
        }
    }

    public async Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        if (HasTownConfigured && _refreshTracker.ShouldRefreshOnExpand(_utcNow(), _isOnline))
        {
            await RefreshForecastAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            UpdateFreshnessIndicators();
        }
    }

    public void SetOnline(bool isOnline)
    {
        _isOnline = isOnline;
        UpdateFreshnessIndicators();
    }

    public void SyncFromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (UseFahrenheit != settings.WeatherUseFahrenheit)
        {
            UseFahrenheit = settings.WeatherUseFahrenheit;
            RenderForecast();
        }
    }

    [RelayCommand]
    private async Task SearchTownAsync()
    {
        string trimmed = SearchQuery.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            StatusMessage = "Enter a town or city name.";
            return;
        }

        if (!_isOnline)
        {
            StatusMessage = "Offline — connect to search for a town.";
            return;
        }

        StatusMessage = $"Searching '{trimmed}'...";
        try
        {
            IReadOnlyList<GeocodingPlace> matches = await _weatherClient.SearchTownAsync(trimmed).ConfigureAwait(true);
            Candidates.Clear();
            foreach (GeocodingPlace place in matches)
            {
                Candidates.Add(place);
            }

            HasCandidates = Candidates.Count > 1;
            if (matches.Count == 0)
            {
                StatusMessage = $"No town found matching '{trimmed}'.";
                return;
            }

            await SelectTownAsync(matches[0]).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusMessage = $"Geocoding unavailable: {ex.Message}";
            Availability = HasForecast ? ModuleAvailability.Degraded : ModuleAvailability.Unavailable;
            StatusReason = ex.Message;
        }
    }

    [RelayCommand]
    private async Task SelectTownAsync(GeocodingPlace? place)
    {
        if (place is null)
        {
            return;
        }

        HasTownConfigured = true;
        TownDisplayName = place.DisplayName;
        SearchQuery = place.Name;

        await _settingsStore.UpdateAsync(s =>
        {
            s.SelectedWeatherCity = place.DisplayName;
            s.SelectedWeatherLatitude = place.Latitude;
            s.SelectedWeatherLongitude = place.Longitude;
        }).ConfigureAwait(true);

        await RefreshForecastAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task RefreshForecastAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _isRefreshing)
        {
            return;
        }

        AppSettings s = _settingsStore.Current;
        if (string.IsNullOrWhiteSpace(s.SelectedWeatherCity) ||
            !s.SelectedWeatherLatitude.HasValue ||
            !s.SelectedWeatherLongitude.HasValue)
        {
            HasTownConfigured = false;
            HasForecast = false;
            HomeSummaryText = "Choose a town in Weather";
            return;
        }

        if (!_isOnline)
        {
            _refreshTracker.RecordFailure();
            StatusMessage = "Offline — unable to reach Open-Meteo.";
            UpdateFreshnessIndicators();
            return;
        }

        _isRefreshing = true;
        StatusMessage = "Updating forecast...";
        try
        {
            WeatherForecastPayload payload = await _weatherClient
                .GetForecastAsync(s.SelectedWeatherLatitude.Value, s.SelectedWeatherLongitude.Value, cancellationToken)
                .ConfigureAwait(true);

            DateTimeOffset utcNow = _utcNow();
            DateTimeOffset localNow = utcNow.ToLocalTime();

            _cachedData = new WeatherCacheData
            {
                TownLabel = s.SelectedWeatherCity,
                Latitude = s.SelectedWeatherLatitude.Value,
                Longitude = s.SelectedWeatherLongitude.Value,
                FetchedAtUtc = utcNow,
                FetchedAtLocal = localNow,
                Forecast = payload,
            };

            _refreshTracker.RecordSuccess(utcNow, localNow);
            Availability = ModuleAvailability.Available;
            StatusReason = null;
            StatusMessage = null;

            await SaveCacheAsync(cancellationToken).ConfigureAwait(true);
            RenderForecast();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _refreshTracker.RecordFailure();
            Availability = HasForecast ? ModuleAvailability.Degraded : ModuleAvailability.Unavailable;
            StatusReason = ex.Message;
            StatusMessage = $"Weather Unavailable: {ex.Message}";
            UpdateFreshnessIndicators();
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    [RelayCommand]
    private async Task ToggleTemperatureUnitAsync()
    {
        bool next = !UseFahrenheit;
        UseFahrenheit = next;
        await _settingsStore.UpdateAsync(s => s.WeatherUseFahrenheit = next).ConfigureAwait(true);
        RenderForecast();
    }

    public static double ConvertCelsius(double tempC, bool toFahrenheit) =>
        toFahrenheit ? (tempC * 9.0 / 5.0) + 32.0 : tempC;

    private string FormatTemp(double tempC)
    {
        double value = ConvertCelsius(tempC, UseFahrenheit);
        string unit = UseFahrenheit ? "°F" : "°C";
        return $"{Math.Round(value):F0}{unit}";
    }

    private void RenderForecast()
    {
        if (_cachedData?.Forecast is null)
        {
            HasForecast = false;
            UpdateFreshnessIndicators();
            return;
        }

        WeatherForecastPayload f = _cachedData.Forecast;
        TownDisplayName = _cachedData.TownLabel;
        CurrentTempText = FormatTemp(f.CurrentTempC);
        FeelsLikeText = $"Feels {FormatTemp(f.ApparentTempC)}";
        ConditionText = OpenMeteoClient.DescribeWeatherCode(f.CurrentWeatherCode);
        ConditionGlyph = OpenMeteoClient.GlyphForWeatherCode(f.CurrentWeatherCode);
        DetailsLineText = $"Humidity {f.RelativeHumidityPercent:F0}% · Wind {f.WindSpeedKmh:F0} km/h · UV {f.TodayUvMax:F1}";

        SunTimesText = !string.IsNullOrEmpty(f.TodaySunrise) && !string.IsNullOrEmpty(f.TodaySunset)
            ? $"Sunrise {f.TodaySunrise} · Sunset {f.TodaySunset}"
            : string.Empty;

        BuildHourlyChart(f);
        BuildDailyForecasts(f);

        HasForecast = true;
        UpdateFreshnessIndicators();
    }

    private void BuildHourlyChart(WeatherForecastPayload payload)
    {
        HourlyPoints.Clear();
        if (payload.Hourly.Count == 0)
        {
            return;
        }

        DateTime cutoffLocal = payload.CityCurrentLocalTime?.AddMinutes(-59) ?? DateTime.Now.AddMinutes(-59);
        List<HourlyWeatherPoint> slice = [];
        foreach (HourlyWeatherPoint pt in payload.Hourly)
        {
            if (pt.LocalTime.DateTime >= cutoffLocal)
            {
                slice.Add(pt);
                if (slice.Count == 8)
                {
                    break;
                }
            }
        }

        if (slice.Count == 0)
        {
            for (int i = 0; i < Math.Min(8, payload.Hourly.Count); i++)
            {
                slice.Add(payload.Hourly[i]);
            }
        }

        double minTemp = double.MaxValue;
        double maxTemp = double.MinValue;
        foreach (HourlyWeatherPoint pt in slice)
        {
            minTemp = Math.Min(minTemp, pt.TemperatureC);
            maxTemp = Math.Max(maxTemp, pt.TemperatureC);
        }

        double range = Math.Max(1.0, maxTemp - minTemp);
        foreach (HourlyWeatherPoint pt in slice)
        {
            double normalized = (pt.TemperatureC - minTemp) / range;
            double heightPx = 6.0 + (normalized * (MaxHourlyBarHeightPx - 6.0));
            string hourStr = pt.LocalTime.ToString("HH", CultureInfo.InvariantCulture);
            string tempStr = FormatTemp(pt.TemperatureC);
            HourlyPoints.Add(new HourlyChartPointViewModel(
                hourStr,
                tempStr,
                OpenMeteoClient.GlyphForWeatherCode(pt.WeatherCode),
                heightPx,
                $"{pt.LocalTime:HH:mm}: {tempStr}"));
        }
    }

    private void BuildDailyForecasts(WeatherForecastPayload payload)
    {
        DailyForecasts.Clear();
        int count = Math.Min(5, payload.Daily.Count);
        for (int i = 0; i < count; i++)
        {
            DailyWeatherPoint day = payload.Daily[i];
            string dayName = i == 0
                ? "Today"
                : day.LocalDate.ToString("ddd", CultureInfo.CurrentCulture);

            DailyForecasts.Add(new DailyForecastViewModel(
                dayName,
                OpenMeteoClient.GlyphForWeatherCode(day.WeatherCode),
                OpenMeteoClient.DescribeWeatherCode(day.WeatherCode),
                FormatTemp(day.TempMinC),
                FormatTemp(day.TempMaxC)));
        }
    }

    private void UpdateFreshnessIndicators()
    {
        DateTimeOffset nowUtc = _utcNow();
        bool stale = _refreshTracker.IsStale(nowUtc, _isOnline);
        IsStale = stale;

        string baseLabel = _refreshTracker.UpdatedLabel;
        UpdatedLabelText = stale ? $"{baseLabel} · Stale" : baseLabel;

        if (!HasTownConfigured)
        {
            HomeSummaryText = "Choose a town in Weather";
        }
        else if (!HasForecast)
        {
            HomeSummaryText = _isOnline
                ? $"{TownDisplayName} · Unavailable"
                : $"{TownDisplayName} · Offline";
        }
        else
        {
            string cityShort = TownDisplayName.Split(',')[0].Trim();
            HomeSummaryText = stale
                ? $"{cityShort}: {CurrentTempText} · {ConditionText} (Stale)"
                : $"{cityShort}: {CurrentTempText} · {ConditionText}";
        }
    }

    private async Task SaveCacheAsync(CancellationToken cancellationToken)
    {
        if (_cachedData is null)
        {
            return;
        }

        try
        {
            await _cacheStore.SaveAsync(_cachedData, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Unable to cache weather: {ex.Message}";
        }
    }

    public async Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        _cachedData = null;
        HasForecast = false;
        HourlyPoints.Clear();
        DailyForecasts.Clear();
        CurrentTempText = "--";
        FeelsLikeText = "--";
        ConditionText = "Weather cache cleared";
        DetailsLineText = string.Empty;
        SunTimesText = string.Empty;
        StatusMessage = "Cached forecast removed.";
        UpdateFreshnessIndicators();
        await _cacheStore.SaveAsync(new WeatherCacheData(), cancellationToken).ConfigureAwait(true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cacheStore.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
