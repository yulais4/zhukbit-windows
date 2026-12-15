using System.Globalization;

namespace BCalc.Core;

/// <summary>Валюта и число знаков после запятой для округления.</summary>
public sealed record Currency(string Code, int Scale, string Symbol)
{
    public static readonly Currency Rub = new("RUB", 2, "₽");
    public static readonly Currency Usd = new("USD", 2, "$");
    public static readonly Currency Btc = new("BTC", 8, "BTC");
}

/// <summary>
/// Валютная пара в записи пользователя «котировка/актив»: RUB/BTC — сколько рублей стоит 1 BTC.
/// </summary>
public enum CurrencyPair { RubBtc, RubUsd, UsdBtc }

/// <summary>
/// Направление конвертации: шесть вариантов, по два на пару.
/// Порядок первых двух значений не менять — они сохранены в settings.json старых версий числами.
/// </summary>
public enum Direction { RubToBtc, BtcToRub, RubToUsd, UsdToRub, UsdToBtc, BtcToUsd }

/// <summary>Комиссия прибавляется к результату или вычитается из него.</summary>
public enum FeeMode { Add, Subtract }

/// <summary>
/// Источник курсов (выбирается в настройках, по умолчанию Coinbase).
/// Порядок не менять — значение хранится в settings.json числом.
/// </summary>
public enum RateSource { Coinbase, CoinGecko, Blockchain }

public static class RateSourceExtensions
{
    public static string Title(this RateSource s) => s switch
    {
        RateSource.CoinGecko => "CoinGecko",
        RateSource.Blockchain => "Blockchain.com",
        _ => "Coinbase",
    };

    public static string Host(this RateSource s) => s switch
    {
        RateSource.CoinGecko => "api.coingecko.com",
        RateSource.Blockchain => "blockchain.info",
        _ => "api.coinbase.com",
    };

    /// <summary>
    /// true — источник отдаёт RUB/USD напрямую; false — RUB/USD считается через BTC
    /// (<see cref="Converter.CrossUsdRub"/>): у CoinGecko и Blockchain.com прямого курса доллара к рублю нет.
    /// </summary>
    public static bool DirectUsdRub(this RateSource s) => s == RateSource.Coinbase;
}

public static class PairExtensions
{
    public static string Label(this CurrencyPair p) => p switch
    {
        CurrencyPair.RubBtc => "RUB/BTC",
        CurrencyPair.RubUsd => "RUB/USD",
        _ => "USD/BTC",
    };

    /// <summary>Валюта, в которой выражена цена.</summary>
    public static Currency Quote(this CurrencyPair p) => p == CurrencyPair.UsdBtc ? Currency.Usd : Currency.Rub;

    /// <summary>Актив, цена 1 единицы которого показывается.</summary>
    public static Currency Base(this CurrencyPair p) => p == CurrencyPair.RubUsd ? Currency.Usd : Currency.Btc;

    /// <summary>Цена 1 Base в Quote.</summary>
    public static decimal Price(this CurrencyPair p, Rates r) => p switch
    {
        CurrencyPair.RubBtc => r.BtcRub,
        CurrencyPair.RubUsd => r.UsdRub,
        _ => r.BtcUsd,
    };

    /// <summary>Направление пары: из котировки в актив (RUB → BTC) или обратно.</summary>
    public static Direction GetDirection(this CurrencyPair p, bool fromQuote) => p switch
    {
        CurrencyPair.RubBtc => fromQuote ? Direction.RubToBtc : Direction.BtcToRub,
        CurrencyPair.RubUsd => fromQuote ? Direction.RubToUsd : Direction.UsdToRub,
        _ => fromQuote ? Direction.UsdToBtc : Direction.BtcToUsd,
    };
}

public static class DirectionExtensions
{
    public static CurrencyPair Pair(this Direction d) => d switch
    {
        Direction.RubToBtc or Direction.BtcToRub => CurrencyPair.RubBtc,
        Direction.RubToUsd or Direction.UsdToRub => CurrencyPair.RubUsd,
        _ => CurrencyPair.UsdBtc,
    };

    /// <summary>Из котировки в актив (RUB → BTC, RUB → USD, USD → BTC).</summary>
    public static bool FromQuote(this Direction d) =>
        d is Direction.RubToBtc or Direction.RubToUsd or Direction.UsdToBtc;

    public static Currency From(this Direction d) => d.FromQuote() ? d.Pair().Quote() : d.Pair().Base();
    public static Currency To(this Direction d) => d.FromQuote() ? d.Pair().Base() : d.Pair().Quote();
    public static Direction Reversed(this Direction d) => d.Pair().GetDirection(!d.FromQuote());

    public static Direction? Of(Currency from, Currency to)
    {
        foreach (var d in Enum.GetValues<Direction>())
            if (d.From() == from && d.To() == to) return d;
        return null;
    }
}

/// <summary>
/// Курсы выбранного источника.
/// BtcRub — цена 1 BTC в рублях (пара RUB/BTC),
/// BtcUsd — цена 1 BTC в долларах (пара USD/BTC),
/// UsdRub — цена 1 USD в рублях (пара RUB/USD).
/// </summary>
public sealed record Rates(decimal BtcRub, decimal BtcUsd, decimal UsdRub, DateTimeOffset FetchedAt);

/// <summary>Результат расчёта. Все суммы, кроме FeeInSource, — в валюте Direction.To().</summary>
public sealed record Conversion(
    Direction Direction,
    decimal Amount,
    decimal FeePercent,
    FeeMode FeeMode,
    decimal WithoutFee,
    decimal Fee,
    decimal WithFee,
    decimal FeeInSource,
    decimal WithFeeInSource)
{
    /// <summary>Комиссия 0 % — в результате показывается только итог, без строк о комиссии.</summary>
    public bool HasFee => FeePercent != 0;
}

public static class Converter
{
    /// <summary>Кросс-курс RUB/USD через BTC: (₽ за 1 BTC) / ($ за 1 BTC). Для источников без прямого курса.</summary>
    public static decimal CrossUsdRub(decimal btcRub, decimal btcUsd) =>
        Math.Round(btcRub / btcUsd, 10, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Комиссия хранится целым числом в сотых долях процента: 150 = 1.5 %. Это точность ввода (0.01 %);
    /// шаг кнопок ± и ползунка выбирается в настройках (FeeSteps).
    /// </summary>
    /// <remarks>Верхнего предела для пользователя нет; это только защита от переполнения int.</remarks>
    public const int FeeMaxHundredths = 1_000_000_000; // 10 000 000 %

    /// <summary>Шаги комиссии для настроек, в сотых долях процента: 0.01, 0.05, 0.1, 0.25, 0.5 и 1 %.</summary>
    public static readonly int[] FeeSteps = [1, 5, 10, 25, 50, 100];
    public const int DefaultFeeStep = 10; // 0.1 %

    /// <summary>
    /// Верхняя граница ползунка комиссии вводится в настройках вручную — целым числом процентов от 1, без верхнего предела;
    /// хранится, как и комиссия, в сотых долях (1000 = 10 %). Нижняя граница — всегда 0.
    /// Все шаги из FeeSteps делят 1 % без остатка, поэтому граница всегда кратна шагу.
    /// </summary>
    public const int SliderMaxMin = 100; // 1 %
    public const int DefaultSliderMax = 1_000; // 10 %

    /// <summary>Граница ползунка: округление до целого процента (половина вверх), не меньше 1 %.</summary>
    public static int ClampSliderMax(int hundredths) => Math.Clamp((hundredths + 50) / 100 * 100, SliderMaxMin, FeeMaxHundredths);

    /// <summary>Граница ползунка текстом, в целых процентах: 1000 → «10».</summary>
    public static string LimitText(int hundredths) =>
        (hundredths / 100).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Сотые доли процента → проценты (150 → 1.50).</summary>
    public static decimal HundredthsToPercent(int hundredths) => hundredths / 100m;

    /// <summary>Проценты → сотые доли с округлением до 0.01 % и ограничением 0…100 %.</summary>
    public static int PercentToHundredths(decimal percent) =>
        (int)Math.Clamp(Math.Round(percent * 100m, 0, MidpointRounding.AwayFromZero), 0, FeeMaxHundredths);

    /// <summary>
    /// Нажатие ± при шаге step: к соседнему кратному шагу в нужную сторону.
    /// 1.55 % при шаге 1 %: «+» → 2 %, «−» → 1 % (а не 2.55 / 0.55).
    /// </summary>
    public static int StepFee(int hundredths, int step, bool up)
    {
        var next = up ? (hundredths / step + 1) * step : ((hundredths + step - 1) / step - 1) * step;
        return Math.Clamp(next, 0, FeeMaxHundredths);
    }

    /// <summary>Разбор ввода: допускаются пробелы и запятая или точка как разделитель.</summary>
    public static decimal? ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cleaned = text.Trim()
            .Replace(" ", "")
            .Replace(" ", "")
            .Replace(',', '.');
        return decimal.TryParse(cleaned, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
    }

    /// <summary>Пересчёт по курсу без комиссии и без округления.</summary>
    public static decimal Exchange(decimal amount, Direction direction, Rates rates)
    {
        var price = direction.Pair().Price(rates);
        return direction.FromQuote()
            ? amount / price   // RUB → BTC: делим на цену 1 BTC
            : amount * price;  // BTC → RUB: умножаем на цену
    }

    /// <summary>
    /// Сумма в валюте from, пересчитанная в to и округлённая до знаков to.
    /// Нужна при смене пары, чтобы подставить в поле ту же сумму в новой валюте.
    /// </summary>
    public static decimal Exchange(decimal amount, Currency from, Currency to, Rates rates)
    {
        if (from == to) return amount;
        var direction = DirectionExtensions.Of(from, to) ?? throw new ArgumentException($"Нет пары {from.Code}/{to.Code}");
        return Round(Exchange(amount, direction, rates), to.Scale);
    }

    public static Conversion Convert(decimal amount, Direction direction, int feeHundredths, FeeMode feeMode, Rates rates)
    {
        var percent = HundredthsToPercent(Math.Clamp(feeHundredths, 0, FeeMaxHundredths));
        var scale = direction.To().Scale;

        var raw = Exchange(amount, direction, rates);

        // Сначала округляем базу и комиссию, итог считаем из округлённых —
        // так «без комиссии ± комиссия = с комиссией» сходится до последнего знака.
        var withoutFee = Round(raw, scale);
        var fee = Round(raw * percent / 100m, scale);
        var withFee = feeMode == FeeMode.Add ? withoutFee + fee : withoutFee - fee;
        var feeInSource = Round(amount * percent / 100m, direction.From().Scale);
        // Итог в исходной валюте: введённая сумма ± комиссия в исходной валюте (≈ WithFee по курсу).
        // При вычитании комиссии больше 100 % итог отрицательный.
        var withFeeInSource = Round(feeMode == FeeMode.Add ? amount + feeInSource : amount - feeInSource, direction.From().Scale);

        return new Conversion(direction, amount, percent, feeMode, withoutFee, fee, withFee, feeInSource, withFeeInSource);
    }

    private static decimal Round(decimal v, int scale) => Math.Round(v, scale, MidpointRounding.AwayFromZero);
}

public static class MoneyFormat
{
    /// <summary>Разряды — неразрывный пробел, дробная часть — точка: «3 860 111.80».</summary>
    private static readonly NumberFormatInfo Display = CreateDisplayFormat();

    private static NumberFormatInfo CreateDisplayFormat()
    {
        var f = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        f.NumberDecimalSeparator = ".";
        f.NumberGroupSeparator = " ";
        f.NumberGroupSizes = [3];
        return f;
    }

    /// <summary>Для экрана: 3860111.8 → «3 860 111.80 ₽».</summary>
    public static string Format(decimal value, Currency currency) =>
        value.ToString("N" + currency.Scale, Display) + " " + currency.Symbol;

    /// <summary>Для буфера обмена: только число, без разрядов и символа валюты — «3860111.80», «0.02629123».</summary>
    public static string Plain(decimal value, Currency currency) =>
        value.ToString("F" + currency.Scale, CultureInfo.InvariantCulture);

    /// <summary>Без лишних нулей, но хотя бы один знак после точки: 0 → «0.0», 1.5 → «1.5», 1.25 → «1.25».</summary>
    public static string Percent(decimal percent) => percent.ToString("0.0#", CultureInfo.InvariantCulture);
}
