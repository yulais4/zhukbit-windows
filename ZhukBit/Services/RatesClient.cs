using System.Globalization;
using System.Text.Json;
using BCalc.Core;

namespace BCalc.Services;

/// <summary>
/// Публичные API курсов без ключа. Источник выбирается в настройках, по умолчанию Coinbase —
/// тот же, что у https://www.coinbase.com/ru/converter/btc/rub
/// </summary>
public sealed class RatesClient
{
    private const string CoinbaseUrl = "https://api.coinbase.com/v2/exchange-rates?currency=";
    private const string CoinGeckoUrl = "https://api.coingecko.com/api/v3/simple/price?ids=bitcoin&vs_currencies=rub,usd";
    private const string BlockchainUrl = "https://blockchain.info/ticker";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ZhukBit/1.0");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return http;
    }

    public async Task<Rates> GetRatesAsync(RateSource source, CancellationToken ct = default)
    {
        switch (source)
        {
            case RateSource.CoinGecko:
                return ParseCoinGecko(await GetAsync(CoinGeckoUrl, ct), DateTimeOffset.Now);
            case RateSource.Blockchain:
                return ParseBlockchain(await GetAsync(BlockchainUrl, ct), DateTimeOffset.Now);
            default:
                var btc = GetAsync(CoinbaseUrl + "BTC", ct);
                var usd = GetAsync(CoinbaseUrl + "USD", ct);
                return ParseCoinbase(await btc, await usd, DateTimeOffset.Now);
        }
    }

    /// <summary>Coinbase: data.rates.RUB / data.rates.USD строками; RUB/USD — прямым запросом currency=USD.</summary>
    public static Rates ParseCoinbase(string btcJson, string usdJson, DateTimeOffset now)
    {
        using var btc = JsonDocument.Parse(btcJson);
        using var usd = JsonDocument.Parse(usdJson);
        var btcRates = btc.RootElement.GetProperty("data").GetProperty("rates");
        var usdRates = usd.RootElement.GetProperty("data").GetProperty("rates");
        return new Rates(Number(btcRates, "RUB"), Number(btcRates, "USD"), Number(usdRates, "RUB"), now);
    }

    /// <summary>CoinGecko: {"bitcoin":{"rub":…,"usd":…}} числами; RUB/USD — через BTC.</summary>
    public static Rates ParseCoinGecko(string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        var btc = doc.RootElement.GetProperty("bitcoin");
        return CrossRates(Number(btc, "rub"), Number(btc, "usd"), now);
    }

    /// <summary>Blockchain.com: {"RUB":{"last":…},"USD":{"last":…}} числами; RUB/USD — через BTC.</summary>
    public static Rates ParseBlockchain(string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return CrossRates(Number(root.GetProperty("RUB"), "last"), Number(root.GetProperty("USD"), "last"), now);
    }

    private static Rates CrossRates(decimal btcRub, decimal btcUsd, DateTimeOffset now) =>
        new(btcRub, btcUsd, Converter.CrossUsdRub(btcRub, btcUsd), now);

    private static async Task<string> GetAsync(string url, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
        return await response.Content.ReadAsStringAsync(ct);
    }

    /// <summary>
    /// Число из JSON без потери точности: значение берётся текстом (строка у Coinbase, число у остальных,
    /// в том числе в записи 7.7E7) и сразу переводится в decimal в инвариантной культуре.
    /// </summary>
    private static decimal Number(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var v))
            throw new InvalidDataException($"{key}: missing");
        var text = v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText();
        var value = decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (value <= 0)
            throw new InvalidDataException($"{key} = {text}");
        return value;
    }
}
