namespace BCalc.Core;

/// <summary>Язык интерфейса. Порядок не менять — хранится в settings.json числом. System — как язык интерфейса Windows.</summary>
public enum AppLanguage { Ru, En, System }

public static class AppLanguageExtensions
{
    /// <summary>Названия языков не переводятся — каждый подписан на самом себе; System — S.LanguageSystem.</summary>
    public static string Label(this AppLanguage l, Strings s) => l switch
    {
        AppLanguage.Ru => "Русский",
        AppLanguage.En => "English",
        _ => s.LanguageSystem,
    };

    /// <summary>Язык, на котором показывать тексты: System — русский, если Windows на русском, иначе английский.</summary>
    public static AppLanguage Resolve(this AppLanguage l) => l != AppLanguage.System ? l
        : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? AppLanguage.Ru : AppLanguage.En;
}

/// <summary>
/// Все тексты интерфейса. Хранятся в коде, а не в .resw, чтобы язык переключался в настройках сразу,
/// без перезапуска, и совпадал с Android-версией (ui/Strings.kt). Статичные тексты подставляются в XAML
/// через {x:Bind S.…} (после смены языка — Bindings.Update()), тексты с параметрами — из кода.
/// Числа в обоих языках форматируются одинаково — с точкой (MoneyFormat).
/// Свойства не required: генератор XAML создаёт тип пустым конструктором.
/// </summary>
public sealed class Strings
{
    public string AppTitle { get; init; } = "";
    public string Converter { get; init; } = "";
    public string Refresh { get; init; } = "";
    public string RefreshTooltip { get; init; } = "";
    public string Settings { get; init; } = "";
    public string Back { get; init; } = "";
    public Func<string, string> ErrorTitle { get; init; } = _ => "";
    public Func<string, string> FetchError { get; init; } = _ => "";
    public string PairHint { get; init; } = "";
    public Func<string, string> Updated { get; init; } = _ => "";
    public string LoadingRates { get; init; } = "";
    public string PerBtc { get; init; } = "";
    public string PerUsd { get; init; } = "";
    public Func<string, string> UsePair { get; init; } = _ => "";
    public Func<string, string> CopyRate { get; init; } = _ => "";
    public string Conversion { get; init; } = "";
    public string Swap { get; init; } = "";
    public Func<string, string> Amount { get; init; } = _ => "";
    public string Fee { get; init; } = "";
    public string CollapseFee { get; init; } = "";
    public string ExpandFee { get; init; } = "";
    public string FeePercent { get; init; } = "";
    /// <summary>Подпись над ползунком: (верхняя граница, шаг).</summary>
    public Func<string, string, string> FeeSlider { get; init; } = (_, _) => "";
    public string FeeModeHeader { get; init; } = "";
    public string FeeAdd { get; init; } = "";
    public string FeeSubtract { get; init; } = "";
    public string Result { get; init; } = "";
    public string EnterAmount { get; init; } = "";
    public string InvalidAmount { get; init; } = "";
    public Func<string, string> WaitingRates { get; init; } = _ => "";
    public string WithoutFee { get; init; } = "";
    public string WithFee { get; init; } = "";
    public string Total { get; init; } = "";
    public Func<string, string> CopyValue { get; init; } = _ => "";
    /// <summary>Подвал: источник и режим обновления.</summary>
    public Func<string, string, string> Footer { get; init; } = (_, _) => "";
    public Func<string, string> AutoRefresh { get; init; } = _ => "";
    public string ManualRefresh { get; init; } = "";
    /// <summary>Подпись интервала автообновления: 15 → «15 с», 60 → «1 мин», 0 → «Только вручную».</summary>
    public Func<int, string> Interval { get; init; } = _ => "";

    // Настройки
    public string Language { get; init; } = "";
    public string LanguageHint { get; init; } = "";
    public string LanguageSystem { get; init; } = "";
    public string Theme { get; init; } = "";
    public string ThemeHint { get; init; } = "";
    public string ThemeSystem { get; init; } = "";
    public string ThemeLight { get; init; } = "";
    public string ThemeDark { get; init; } = "";
    public string RateSource { get; init; } = "";
    public string RateSourceHint { get; init; } = "";
    /// <summary>Приписка к источнику по умолчанию: « · по умолчанию».</summary>
    public string DefaultSuffix { get; init; } = "";
    public string NoteCoinbase { get; init; } = "";
    public string NoteCoinGecko { get; init; } = "";
    public string NoteBlockchain { get; init; } = "";
    public string RefreshInterval { get; init; } = "";
    public string RefreshIntervalHint { get; init; } = "";
    public string FeeStep { get; init; } = "";
    public string FeeStepHint { get; init; } = "";
    public string SliderMax { get; init; } = "";
    public string SliderMaxHint { get; init; } = "";
    public string SliderMaxRange { get; init; } = "";

    public static Strings For(AppLanguage language) => language.Resolve() == AppLanguage.Ru ? Ru : En;

    public static readonly Strings Ru = new()
    {
        AppTitle = "ZhukBit — конвертер RUB · USD · BTC",
        Converter = "Конвертер",
        Refresh = "Обновить",
        RefreshTooltip = "Обновить курс (F5)",
        Settings = "Настройки",
        Back = "Назад",
        ErrorTitle = s => $"Нет связи с {s}",
        FetchError = s => $"Не удалось получить курс {s}",
        PairHint = "Нажмите на пару, чтобы считать по ней",
        Updated = t => $"Обновлено в {t}",
        LoadingRates = "Загрузка курса…",
        PerBtc = "за 1 BTC",
        PerUsd = "за 1 USD",
        UsePair = p => $"Считать по паре {p}",
        CopyRate = p => $"Копировать курс {p}",
        Conversion = "Конвертация",
        Swap = "Поменять направление",
        Amount = c => $"Сумма, {c}",
        Fee = "Комиссия",
        CollapseFee = "Свернуть комиссию",
        ExpandFee = "Развернуть комиссию",
        FeePercent = "Процент, %",
        FeeSlider = (max, step) => $"0–{max} %, шаг {step} %",
        FeeModeHeader = "Комиссию",
        FeeAdd = "Прибавить",
        FeeSubtract = "Вычесть",
        Result = "Результат",
        EnterAmount = "Введите сумму",
        InvalidAmount = "Некорректная сумма",
        WaitingRates = s => $"Ждём курс {s}…",
        WithoutFee = "Без комиссии",
        WithFee = "С комиссией",
        Total = "Итог",
        CopyValue = v => $"Копировать {v}",
        Footer = (h, r) => $"Источник курсов: {h} · {r}",
        AutoRefresh = i => $"автообновление: {i}",
        ManualRefresh = "обновление вручную",
        Interval = s => s <= 0 ? "Только вручную" : s < 60 ? $"{s} с" : $"{s / 60} мин",
        Language = "Язык",
        LanguageHint = "Язык интерфейса",
        LanguageSystem = "Как в системе",
        Theme = "Тема",
        ThemeHint = "Оформление приложения",
        ThemeSystem = "Как в системе",
        ThemeLight = "Светлая",
        ThemeDark = "Тёмная",
        RateSource = "Источник курса",
        RateSourceHint = "Откуда берутся курсы RUB/BTC, RUB/USD и USD/BTC",
        DefaultSuffix = " · по умолчанию",
        NoteCoinbase = "api.coinbase.com · RUB/USD — прямой курс",
        NoteCoinGecko = "api.coingecko.com · средняя цена по биржам, RUB/USD — через BTC",
        NoteBlockchain = "blockchain.info · RUB/USD — через BTC",
        RefreshInterval = "Частота обновления",
        RefreshIntervalHint = "Как часто запрашивать курс",
        FeeStep = "Шаг комиссии",
        FeeStepHint = "Шаг кнопок ± и ползунка. Вручную можно ввести с точностью до 0.01 %",
        SliderMax = "Диапазон ползунка",
        SliderMaxHint = "Ползунок комиссии идёт от 0 до этого значения. Комиссию больше можно ввести вручную",
        SliderMaxRange = "Целое число, от 1 %",
    };

    public static readonly Strings En = new()
    {
        AppTitle = "ZhukBit — RUB · USD · BTC converter",
        Converter = "Converter",
        Refresh = "Refresh",
        RefreshTooltip = "Refresh rates (F5)",
        Settings = "Settings",
        Back = "Back",
        ErrorTitle = s => $"Can't reach {s}",
        FetchError = s => $"Couldn't get {s} rates",
        PairHint = "Click a pair to convert with it",
        Updated = t => $"Updated at {t}",
        LoadingRates = "Loading rates…",
        PerBtc = "per 1 BTC",
        PerUsd = "per 1 USD",
        UsePair = p => $"Convert with {p}",
        CopyRate = p => $"Copy {p} rate",
        Conversion = "Conversion",
        Swap = "Swap direction",
        Amount = c => $"Amount, {c}",
        Fee = "Fee",
        CollapseFee = "Collapse fee",
        ExpandFee = "Expand fee",
        FeePercent = "Percent, %",
        FeeSlider = (max, step) => $"0–{max} %, step {step} %",
        FeeModeHeader = "Fee is",
        FeeAdd = "Added",
        FeeSubtract = "Subtracted",
        Result = "Result",
        EnterAmount = "Enter an amount",
        InvalidAmount = "Invalid amount",
        WaitingRates = s => $"Waiting for {s} rates…",
        WithoutFee = "Without fee",
        WithFee = "With fee",
        Total = "Total",
        CopyValue = v => $"Copy {v}",
        Footer = (h, r) => $"Rates from {h} · {r}",
        AutoRefresh = i => $"auto-refresh: {i}",
        ManualRefresh = "manual refresh",
        Interval = s => s <= 0 ? "Manual only" : s < 60 ? $"{s} s" : $"{s / 60} min",
        Language = "Language",
        LanguageHint = "Interface language",
        LanguageSystem = "System default",
        Theme = "Theme",
        ThemeHint = "App appearance",
        ThemeSystem = "System default",
        ThemeLight = "Light",
        ThemeDark = "Dark",
        RateSource = "Rate source",
        RateSourceHint = "Where RUB/BTC, RUB/USD and USD/BTC rates come from",
        DefaultSuffix = " · default",
        NoteCoinbase = "api.coinbase.com · direct RUB/USD rate",
        NoteCoinGecko = "api.coingecko.com · aggregated price, RUB/USD via BTC",
        NoteBlockchain = "blockchain.info · RUB/USD via BTC",
        RefreshInterval = "Refresh interval",
        RefreshIntervalHint = "How often rates are requested",
        FeeStep = "Fee step",
        FeeStepHint = "Step of the ± buttons and the slider. You can type any value down to 0.01 %",
        SliderMax = "Slider range",
        SliderMaxHint = "The fee slider goes from 0 to this value. Larger fees can be typed in",
        SliderMaxRange = "Whole number, from 1 %",
    };
}
