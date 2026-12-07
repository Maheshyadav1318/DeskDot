using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskDot.Core.Network;
using DeskDot.Core.Storage;

namespace DeskDot.Core.Modules;

public enum ConverterTabMode
{
    Units = 0,
    Currency = 1,
}

public sealed record UnitOption(string Id, string Symbol, string DisplayName, double FactorToBase);

public sealed record UnitCategoryOption(string Id, string Name, IReadOnlyList<UnitOption> Units);

public sealed class CurrencyCacheData
{
    public int SchemaVersion { get; set; } = 1;

    public string BaseCurrency { get; set; } = "EUR";

    public string AsOfDate { get; set; } = string.Empty;

    public DateTimeOffset FetchedAtUtc { get; set; }

    public Dictionary<string, decimal> Rates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class UnitConverterEngine
{
    public static IReadOnlyList<UnitCategoryOption> Categories { get; } =
    [
        new("length", "Length",
        [
            new("m", "m", "Meters (m)", 1.0),
            new("km", "km", "Kilometers (km)", 1000.0),
            new("cm", "cm", "Centimeters (cm)", 0.01),
            new("mm", "mm", "Millimeters (mm)", 0.001),
            new("mi", "mi", "Miles (mi)", 1609.344),
            new("yd", "yd", "Yards (yd)", 0.9144),
            new("ft", "ft", "Feet (ft)", 0.3048),
            new("in", "in", "Inches (in)", 0.0254),
        ]),
        new("mass", "Mass",
        [
            new("kg", "kg", "Kilograms (kg)", 1.0),
            new("g", "g", "Grams (g)", 0.001),
            new("mg", "mg", "Milligrams (mg)", 1e-6),
            new("lb", "lb", "Pounds (lb)", 0.45359237),
            new("oz", "oz", "Ounces (oz)", 0.028349523125),
        ]),
        new("temp", "Temperature",
        [
            new("c", "°C", "Celsius (°C)", 1.0),
            new("f", "°F", "Fahrenheit (°F)", 1.0),
            new("k", "K", "Kelvin (K)", 1.0),
        ]),
        new("data", "Data Storage",
        [
            new("b", "B", "Bytes (B)", 1.0),
            new("kb", "KB", "Kilobytes (10^3)", 1_000.0),
            new("mb", "MB", "Megabytes (10^6)", 1_000_000.0),
            new("gb", "GB", "Gigabytes (10^9)", 1_000_000_000.0),
            new("tb", "TB", "Terabytes (10^12)", 1_000_000_000_000.0),
            new("kib", "KiB", "Kibibytes (2^10)", 1024.0),
            new("mib", "MiB", "Mebibytes (2^20)", 1048576.0),
            new("gib", "GiB", "Gibibytes (2^30)", 1073741824.0),
        ]),
        new("speed", "Speed",
        [
            new("mps", "m/s", "Meters/sec (m/s)", 1.0),
            new("kmh", "km/h", "Kilometers/hr (km/h)", 1.0 / 3.6),
            new("mph", "mph", "Miles/hr (mph)", 0.44704),
            new("kn", "kn", "Knots (kn)", 1852.0 / 3600.0),
        ]),
        new("time", "Time",
        [
            new("ms", "ms", "Milliseconds (ms)", 0.001),
            new("s", "s", "Seconds (s)", 1.0),
            new("min", "min", "Minutes (min)", 60.0),
            new("h", "h", "Hours (h)", 3600.0),
            new("d", "d", "Days (d)", 86400.0),
        ]),
    ];

    public static double ConvertUnit(string categoryId, UnitOption from, UnitOption to, double inputValue)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        if (string.Equals(categoryId, "temp", StringComparison.Ordinal))
        {
            double celsius = from.Id switch
            {
                "f" => (inputValue - 32.0) * 5.0 / 9.0,
                "k" => inputValue - 273.15,
                _ => inputValue,
            };

            return to.Id switch
            {
                "f" => (celsius * 9.0 / 5.0) + 32.0,
                "k" => celsius + 273.15,
                _ => celsius,
            };
        }

        double inBase = inputValue * from.FactorToBase;
        return inBase / to.FactorToBase;
    }

    public static bool TryConvertCurrency(
        decimal amount,
        string fromCode,
        string toCode,
        CurrencyRateTable table,
        out decimal converted)
    {
        ArgumentNullException.ThrowIfNull(table);
        converted = 0m;

        if (!table.Rates.TryGetValue(fromCode, out decimal fromPerBase) || fromPerBase <= 0m ||
            !table.Rates.TryGetValue(toCode, out decimal toPerBase) || toPerBase <= 0m)
        {
            return false;
        }

        converted = amount * (toPerBase / fromPerBase);
        return true;
    }
}

public sealed partial class ConvertersModule : ObservableObject, IModule, IDisposable
{
    private readonly JsonFileStore<CurrencyCacheData> _currencyStore;
    private readonly ICurrencyRatesClient _ratesClient;
    private readonly Func<DateTimeOffset> _utcNow;

    private CurrencyCacheData? _cachedRates;
    private bool _isOnline = true;
    private bool _isRefreshingCurrency;
    private bool _disposed;

    [ObservableProperty]
    private bool _isEnabled = true;

    [ObservableProperty]
    private int _order = 9;

    [ObservableProperty]
    private ModuleAvailability _availability = ModuleAvailability.Available;

    [ObservableProperty]
    private string? _statusReason;

    [ObservableProperty]
    private ConverterTabMode _activeMode = ConverterTabMode.Units;

    [ObservableProperty]
    private UnitCategoryOption _selectedCategory;

    [ObservableProperty]
    private UnitOption? _fromUnit;

    [ObservableProperty]
    private UnitOption? _toUnit;

    [ObservableProperty]
    private string _unitInputText = "1";

    [ObservableProperty]
    private string _unitOutputText = "1";

    [ObservableProperty]
    private string _currencyInputText = "100";

    [ObservableProperty]
    private string _fromCurrency = "USD";

    [ObservableProperty]
    private string _toCurrency = "EUR";

    [ObservableProperty]
    private string _currencyOutputText = "--";

    [ObservableProperty]
    private string _currencyAsOfLabel = "ECB rates not loaded yet";

    [ObservableProperty]
    private string _currencyStateLabel = string.Empty;

    [ObservableProperty]
    private bool _hasCurrencyRates;

    public ConvertersModule(
        AppPaths paths,
        ICurrencyRatesClient ratesClient,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _currencyStore = new JsonFileStore<CurrencyCacheData>(paths.CurrencyCacheFilePath);
        _ratesClient = ratesClient ?? throw new ArgumentNullException(nameof(ratesClient));
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

        Categories = UnitConverterEngine.Categories;
        _selectedCategory = Categories[0];
        AvailableUnits = [];
        AvailableCurrencies = ["EUR", "USD", "GBP", "JPY", "INR", "CAD", "AUD", "CHF"];

        LoadUnitsForCategory(_selectedCategory);
        RecalculateUnit();
    }

    public string Id => ModuleIds.Converters;

    public string DisplayName => "Converters";

    public string IconGlyph => "\uE8EF";

    public IReadOnlyList<UnitCategoryOption> Categories { get; }

    public ObservableCollection<UnitOption> AvailableUnits { get; }

    public ObservableCollection<string> AvailableCurrencies { get; }

    public bool IsUnitsMode => ActiveMode == ConverterTabMode.Units;

    public bool IsCurrencyMode => ActiveMode == ConverterTabMode.Currency;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        JsonLoadResult<CurrencyCacheData> loaded = await _currencyStore
            .LoadAsync(static () => new CurrencyCacheData(), cancellationToken)
            .ConfigureAwait(true);

        if (loaded.LoadedFromDisk && loaded.Value.Rates.Count > 1 && !string.IsNullOrWhiteSpace(loaded.Value.AsOfDate))
        {
            _cachedRates = loaded.Value;
            PopulateCurrenciesFromCache();
            RecalculateCurrency();
        }
        else
        {
            UpdateCurrencyStatusLabels();
        }
    }

    public async Task OnActivatedAsync(CancellationToken cancellationToken = default)
    {
        if (IsNeedsDailyRefresh() && _isOnline)
        {
            await RefreshRatesAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            UpdateCurrencyStatusLabels();
        }
    }

    public void SetOnline(bool isOnline)
    {
        _isOnline = isOnline;
        UpdateCurrencyStatusLabels();
    }

    partial void OnActiveModeChanged(ConverterTabMode value)
    {
        OnPropertyChanged(nameof(IsUnitsMode));
        OnPropertyChanged(nameof(IsCurrencyMode));
        if (value == ConverterTabMode.Currency && IsNeedsDailyRefresh() && _isOnline)
        {
            _ = RefreshRatesAsync();
        }
    }

    partial void OnSelectedCategoryChanged(UnitCategoryOption value)
    {
        LoadUnitsForCategory(value);
        RecalculateUnit();
    }

    partial void OnFromUnitChanged(UnitOption? value) => RecalculateUnit();

    partial void OnToUnitChanged(UnitOption? value) => RecalculateUnit();

    partial void OnUnitInputTextChanged(string value) => RecalculateUnit();

    partial void OnCurrencyInputTextChanged(string value) => RecalculateCurrency();

    partial void OnFromCurrencyChanged(string value) => RecalculateCurrency();

    partial void OnToCurrencyChanged(string value) => RecalculateCurrency();

    [RelayCommand]
    private void SetMode(ConverterTabMode mode)
    {
        ActiveMode = mode;
    }

    [RelayCommand]
    private void SwapUnits()
    {
        if (FromUnit is null || ToUnit is null)
        {
            return;
        }

        (FromUnit, ToUnit) = (ToUnit, FromUnit);
    }

    [RelayCommand]
    private void SwapCurrencies()
    {
        (FromCurrency, ToCurrency) = (ToCurrency, FromCurrency);
    }

    [RelayCommand]
    public async Task RefreshRatesAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _isRefreshingCurrency)
        {
            return;
        }

        if (!_isOnline)
        {
            UpdateCurrencyStatusLabels();
            return;
        }

        _isRefreshingCurrency = true;
        CurrencyStateLabel = "Fetching ECB rates...";
        try
        {
            CurrencyRateTable table = await _ratesClient.GetLatestEcbRatesAsync(cancellationToken).ConfigureAwait(true);
            _cachedRates = new CurrencyCacheData
            {
                BaseCurrency = table.BaseCurrency,
                AsOfDate = table.AsOfDate,
                FetchedAtUtc = _utcNow(),
                Rates = new Dictionary<string, decimal>(table.Rates, StringComparer.OrdinalIgnoreCase),
            };

            Availability = ModuleAvailability.Available;
            StatusReason = null;
            PopulateCurrenciesFromCache();
            await SaveCurrencyCacheAsync(cancellationToken).ConfigureAwait(true);
            RecalculateCurrency();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Availability = HasCurrencyRates ? ModuleAvailability.Degraded : ModuleAvailability.Unavailable;
            StatusReason = ex.Message;
            CurrencyStateLabel = HasCurrencyRates
                ? $"Update failed (using cached) · {ex.Message}"
                : $"Unavailable ({ex.Message})";
        }
        finally
        {
            _isRefreshingCurrency = false;
            UpdateCurrencyStatusLabels();
        }
    }

    private bool IsNeedsDailyRefresh()
    {
        if (_cachedRates is null || _cachedRates.Rates.Count <= 1)
        {
            return true;
        }

        return _cachedRates.FetchedAtUtc.UtcDateTime.Date < _utcNow().UtcDateTime.Date;
    }

    private void LoadUnitsForCategory(UnitCategoryOption category)
    {
        AvailableUnits.Clear();
        foreach (UnitOption unit in category.Units)
        {
            AvailableUnits.Add(unit);
        }

        FromUnit = AvailableUnits.FirstOrDefault();
        ToUnit = AvailableUnits.Count > 1 ? AvailableUnits[1] : AvailableUnits.FirstOrDefault();
    }

    private void PopulateCurrenciesFromCache()
    {
        if (_cachedRates is null || _cachedRates.Rates.Count == 0)
        {
            HasCurrencyRates = false;
            return;
        }

        string prevFrom = FromCurrency;
        string prevTo = ToCurrency;
        List<string> codes = _cachedRates.Rates.Keys
            .OrderBy(static c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        AvailableCurrencies.Clear();
        foreach (string code in codes)
        {
            AvailableCurrencies.Add(code);
        }

        FromCurrency = AvailableCurrencies.Contains(prevFrom) ? prevFrom : (AvailableCurrencies.Contains("USD") ? "USD" : codes[0]);
        ToCurrency = AvailableCurrencies.Contains(prevTo) ? prevTo : (AvailableCurrencies.Contains("EUR") ? "EUR" : codes[^1]);
        HasCurrencyRates = true;
    }

    private void RecalculateUnit()
    {
        if (FromUnit is null || ToUnit is null)
        {
            UnitOutputText = "--";
            return;
        }

        if (!double.TryParse(UnitInputText.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out double value) &&
            !double.TryParse(UnitInputText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            UnitOutputText = "Enter a number";
            return;
        }

        double result = UnitConverterEngine.ConvertUnit(SelectedCategory.Id, FromUnit, ToUnit, value);
        UnitOutputText = $"{Math.Round(result, 8).ToString("G10", CultureInfo.CurrentCulture)} {ToUnit.Symbol}";
    }

    private void RecalculateCurrency()
    {
        if (_cachedRates is null || _cachedRates.Rates.Count <= 1)
        {
            HasCurrencyRates = false;
            CurrencyOutputText = _isOnline ? "Click Refresh to load ECB rates" : "Offline (no cached rates)";
            UpdateCurrencyStatusLabels();
            return;
        }

        HasCurrencyRates = true;
        if (!decimal.TryParse(CurrencyInputText.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out decimal amount) &&
            !decimal.TryParse(CurrencyInputText.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
        {
            CurrencyOutputText = "Enter an amount";
            UpdateCurrencyStatusLabels();
            return;
        }

        CurrencyRateTable table = new()
        {
            BaseCurrency = _cachedRates.BaseCurrency,
            AsOfDate = _cachedRates.AsOfDate,
            Rates = _cachedRates.Rates,
        };

        if (UnitConverterEngine.TryConvertCurrency(amount, FromCurrency, ToCurrency, table, out decimal converted))
        {
            CurrencyOutputText = $"{Math.Round(converted, 4):N2} {ToCurrency}";
        }
        else
        {
            CurrencyOutputText = "Unavailable pair";
        }

        UpdateCurrencyStatusLabels();
    }

    private void UpdateCurrencyStatusLabels()
    {
        if (_cachedRates is not null && !string.IsNullOrWhiteSpace(_cachedRates.AsOfDate))
        {
            CurrencyAsOfLabel = $"As of {_cachedRates.AsOfDate} (ECB)";
            CurrencyStateLabel = _isOnline ? "Online · Daily cache ready" : "Offline · Cached ECB rates";
        }
        else
        {
            CurrencyAsOfLabel = "No ECB rates cached";
            CurrencyStateLabel = _isOnline ? "Click Refresh to fetch daily ECB rates" : "Offline · Connect to fetch ECB rates";
        }
    }

    private async Task SaveCurrencyCacheAsync(CancellationToken cancellationToken)
    {
        if (_cachedRates is null)
        {
            return;
        }

        try
        {
            await _currencyStore.SaveAsync(_cachedRates, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CurrencyStateLabel = $"Cache save failed: {ex.Message}";
        }
    }

    public async Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        _cachedRates = null;
        HasCurrencyRates = false;
        RecalculateCurrency();
        await _currencyStore.SaveAsync(new CurrencyCacheData(), cancellationToken).ConfigureAwait(true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _currencyStore.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
