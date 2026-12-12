using System.Globalization;
using Windows.Globalization.NumberFormatting;

namespace BCalc.Core;

/// <summary>
/// Форматтер для NumberBox комиссии: показывает значение с точностью 0.01 и точкой
/// независимо от языка системы, а при вводе принимает и точку, и запятую.
/// </summary>
public sealed partial class FeeNumberFormatter : INumberFormatter2, INumberParser
{
    public string FormatDouble(double value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.0#", CultureInfo.InvariantCulture);

    public string FormatInt(long value) => FormatDouble(value);

    public string FormatUInt(ulong value) => FormatDouble(value);

    public double? ParseDouble(string text)
    {
        var cleaned = text.Trim().Replace(" ", "").Replace("%", "").Replace(',', '.');
        return double.TryParse(cleaned, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
    }

    public long? ParseInt(string text) => ParseDouble(text) is { } v ? (long)Math.Round(v) : null;

    public ulong? ParseUInt(string text) => ParseDouble(text) is { } v && v >= 0 ? (ulong)Math.Round(v) : null;
}
