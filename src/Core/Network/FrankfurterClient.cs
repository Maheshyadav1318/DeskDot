using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DeskDot.Core.Network;

public sealed class CurrencyRateTable
{
    public string BaseCurrency { get; set; } = "EUR";

    public string AsOfDate { get; set; } = string.Empty;

    public Dictionary<string, decimal> Rates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public interface ICurrencyRatesClient
{
    Task<CurrencyRateTable> GetLatestEcbRatesAsync(CancellationToken cancellationToken = default);
}

public sealed class FrankfurterClient : ICurrencyRatesClient, IDisposable
{
    private static readonly Uri s_latestUri = new("https://api.frankfurter.dev/v1/latest");

    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private bool _disposed;

    public FrankfurterClient(HttpClient? httpClient = null)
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

    public async Task<CurrencyRateTable> GetLatestEcbRatesAsync(CancellationToken cancellationToken = default)
    {
        string json = await BoundedHttpClient
            .GetBoundedStringAsync(_httpClient, s_latestUri, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return ParseLatestJson(json);
    }

    public static CurrencyRateTable ParseLatestJson(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string baseCurrency = root.TryGetProperty("base", out JsonElement baseEl) && !string.IsNullOrWhiteSpace(baseEl.GetString())
            ? baseEl.GetString()!.Trim().ToUpperInvariant()
            : "EUR";

        string asOfDate = root.TryGetProperty("date", out JsonElement dateEl) && !string.IsNullOrWhiteSpace(dateEl.GetString())
            ? dateEl.GetString()!.Trim()
            : string.Empty;

        if (!root.TryGetProperty("rates", out JsonElement ratesEl) || ratesEl.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Frankfurter response missing 'rates' object.");
        }

        Dictionary<string, decimal> map = new(StringComparer.OrdinalIgnoreCase)
        {
            [baseCurrency] = 1.0m,
        };

        foreach (JsonProperty prop in ratesEl.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDecimal(out decimal rate) && rate > 0m)
            {
                map[prop.Name.Trim().ToUpperInvariant()] = rate;
            }
        }

        return new CurrencyRateTable
        {
            BaseCurrency = baseCurrency,
            AsOfDate = asOfDate,
            Rates = map,
        };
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
