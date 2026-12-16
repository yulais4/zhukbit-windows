using System.Text.Json;
using Microsoft.Win32;
using System.Text.Json.Serialization;
using BCalc.Core;

namespace BCalc.Services;

/// <summary>
/// Настройки пользователя, сохраняются в %LOCALAPPDATA%\ZhukBit\settings.json,
/// а в portable-версии — в settings.json рядом с программой (см. SettingsStore.IsPortable).
/// </summary>
public sealed class AppSettings
{
    /// <summary>Комиссия в сотых долях процента (150 = 1.5 %). −1 — файл от старой версии, см. FeeTenths.</summary>
    public int FeeHundredths { get; set; } = -1;

    /// <summary>Старые версии хранили комиссию в десятых долях процента; переносится в FeeHundredths при загрузке.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int FeeTenths { get; set; }

    /// <summary>Шаг кнопок ± и ползунка, в сотых долях процента (Converter.FeeSteps).</summary>
    public int FeeStep { get; set; } = Converter.DefaultFeeStep;

    /// <summary>Верхняя граница ползунка комиссии, в сотых долях процента (вводится вручную, целые проценты от 1); нижняя — 0.</summary>
    public int SliderMax { get; set; } = Converter.DefaultSliderMax;

    /// <summary>Интервал автообновления в секундах; 0 — только вручную (RefreshIntervals).</summary>
    public int RefreshSeconds { get; set; } = DefaultRefreshSeconds;

    /// <summary>Варианты интервала; чаще 15 с не надо — CoinGecko ограничивает частоту запросов.</summary>
    public static readonly int[] RefreshIntervals = [15, 30, 60, 300, 900, 0];
    public const int DefaultRefreshSeconds = 30;
    public FeeMode FeeMode { get; set; } = FeeMode.Add;
    public Direction Direction { get; set; } = Direction.RubToBtc;
    public bool FeeExpanded { get; set; } = true;

    /// <summary>Язык интерфейса; null — ещё не выбран (тогда русский).</summary>
    public AppLanguage? Language { get; set; }

    /// <summary>Установка .msi, чей выбор языка уже применён (см. SettingsStore.ApplyInstallerLanguage).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InstallId { get; set; }
    public AppTheme Theme { get; set; } = AppTheme.System;
    public RateSource Source { get; set; } = RateSource.Coinbase;
}

/// <summary>Тема оформления. Порядок не менять — хранится в settings.json числом.</summary>
public enum AppTheme { System, Light, Dark }

public static class SettingsStore
{
    private static readonly string LocalAppData =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>
    /// Portable-режим: рядом с ZhukBit.exe лежит файл-метка portable.txt (он есть только в portable-архиве,
    /// установщик .msi его не ставит). Тогда настройки хранятся в папке программы, а не в профиле пользователя.
    /// </summary>
    public static bool IsPortable { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, PortableMarker));

    public const string PortableMarker = "portable.txt";

    private static readonly string FilePath = IsPortable
        ? Path.Combine(AppContext.BaseDirectory, "settings.json")
        : Path.Combine(LocalAppData, "ZhukBit", "settings.json");

    /// <summary>Файл от версий под старым названием BCalc — читаем один раз, если нового ещё нет.</summary>
    private static readonly string LegacyFilePath = Path.Combine(LocalAppData, "BCalc", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            // Portable-версия не заглядывает в профиль пользователя — у неё свои настройки
            var path = File.Exists(FilePath) || IsPortable ? FilePath : LegacyFilePath;
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
                if (settings.FeeHundredths < 0)
                {
                    settings.FeeHundredths = settings.FeeTenths * 10;
                    settings.FeeTenths = 0;
                }
                ApplyInstallerLanguage(settings);
                return settings;
            }
        }
        catch
        {
            // Повреждённый файл — просто начинаем с настроек по умолчанию
        }
        var defaults = new AppSettings();
        ApplyInstallerLanguage(defaults);
        return defaults;
    }

    /// <summary>
    /// Язык программы, выбранный в установщике .msi. Установщик пишет в Software\ZhukBit значения Language
    /// (ru / en / system) и InstallId (ProductCode установки): в HKCU при установке «только для меня», в HKLM — «для всех».
    /// Выбор применяется один раз для каждой установки (в том числе обновления), дальше язык меняется в настройках.
    /// </summary>
    private static void ApplyInstallerLanguage(AppSettings settings)
    {
        if (IsPortable) return;
        try
        {
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using var key = root.OpenSubKey(@"Software\ZhukBit");
                if (key?.GetValue("InstallId") is not string id || key.GetValue("Language") is not string value) continue;
                if (id == settings.InstallId) return;
                AppLanguage? language = value switch
                {
                    "ru" => AppLanguage.Ru,
                    "en" => AppLanguage.En,
                    "system" => AppLanguage.System,
                    _ => null,
                };
                if (language is null) return;
                settings.Language = language;
                settings.InstallId = id;
                Save(settings);
                return;
            }
        }
        catch
        {
            // Реестр недоступен — остаётся язык из настроек
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings));
        }
        catch
        {
            // Настройки не критичны — не роняем приложение
        }
    }
}
