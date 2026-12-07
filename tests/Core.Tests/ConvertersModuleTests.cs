using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DeskDot.Core.Modules;
using DeskDot.Core.Network;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class ConvertersModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.ConvertersTests",
        Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("length", "km", "m", 2.5, 2500.0)]
    [InlineData("length", "mi", "km", 1.0, 1.609344)]
    [InlineData("mass", "kg", "lb", 1.0, 2.20462262185)]
    [InlineData("temp", "c", "f", 100.0, 212.0)]
    [InlineData("temp", "f", "c", 32.0, 0.0)]
    [InlineData("temp", "c", "k", 0.0, 273.15)]
    [InlineData("data", "kib", "b", 1.0, 1024.0)]
    [InlineData("speed", "kmh", "mps", 36.0, 10.0)]
    [InlineData("time", "h", "min", 1.5, 90.0)]
    public void UnitConverterEngine_ComputesExactConversions(
        string categoryId,
        string fromId,
        string toId,
        double input,
        double expected)
    {
        UnitCategoryOption category = UnitConverterEngine.Categories.First(c => c.Id == categoryId);
        UnitOption from = category.Units.First(u => u.Id == fromId);
        UnitOption to = category.Units.First(u => u.Id == toId);

        double actual = UnitConverterEngine.ConvertUnit(categoryId, from, to, input);
        Assert.Equal(expected, actual, 5);
    }

    [Fact]
    public async Task FrankfurterCurrency_CachesDailyDisplaysAsOfDateAndHandlesOffline()
    {
        const string ecbJson = """
            {
              "amount": 1.0,
              "base": "EUR",
              "date": "2026-11-27",
              "rates": {
                "USD": 1.10,
                "GBP": 0.85,
                "JPY": 165.0
              }
            }
            """;

        CurrencyRateTable parsed = FrankfurterClient.ParseLatestJson(ecbJson);
        Assert.Equal("EUR", parsed.BaseCurrency);
        Assert.Equal("2026-11-27", parsed.AsOfDate);
        Assert.Equal(1.0m, parsed.Rates["EUR"]);
        Assert.True(UnitConverterEngine.TryConvertCurrency(110m, "USD", "JPY", parsed, out decimal jpy));
        Assert.Equal(16500m, jpy, 2);

        AppPaths paths = new(_tempRoot);
        DateTimeOffset nowUtc = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        FakeCurrencyClient client = new(parsed);

        using (ConvertersModule module = new(paths, client, () => nowUtc))
        {
            await module.InitializeAsync();
            await module.OnActivatedAsync(); // Same day activation fetches once.
            await module.OnActivatedAsync(); // Same day second open uses daily cache without refetching.

            Assert.Equal(1, client.FetchCount);
            Assert.True(module.HasCurrencyRates);
            Assert.Contains("2026-11-27", module.CurrencyAsOfLabel, StringComparison.Ordinal);

            module.CurrencyInputText = "100";
            module.FromCurrency = "USD";
            module.ToCurrency = "EUR";
            Assert.Contains("90.91", module.CurrencyOutputText, StringComparison.Ordinal);
        }

        // Restart offline same day: loads cached rates and displays explicit offline state.
        using (ConvertersModule offlineModule = new(paths, client, () => nowUtc.AddHours(2)))
        {
            offlineModule.SetOnline(false);
            await offlineModule.InitializeAsync();
            await offlineModule.OnActivatedAsync();

            Assert.Equal(1, client.FetchCount);
            Assert.True(offlineModule.HasCurrencyRates);
            Assert.Contains("Offline", offlineModule.CurrencyStateLabel, StringComparison.Ordinal);
            Assert.Contains("2026-11-27", offlineModule.CurrencyAsOfLabel, StringComparison.Ordinal);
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

    private sealed class FakeCurrencyClient : ICurrencyRatesClient
    {
        private readonly CurrencyRateTable _table;

        public FakeCurrencyClient(CurrencyRateTable table)
        {
            _table = table;
        }

        public int FetchCount { get; private set; }

        public Task<CurrencyRateTable> GetLatestEcbRatesAsync(CancellationToken cancellationToken = default)
        {
            FetchCount++;
            return Task.FromResult(_table);
        }
    }
}
