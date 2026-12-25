using System.Globalization;

namespace BizAccounts.Domain;

/// <summary>Helpers for money held as integer minor units (paise). Never uses floating point.</summary>
public static class Money
{
    public static string Symbol { get; set; } = "₹";

    public static decimal ToDecimal(long minor) => minor / 100m;

    public static long FromDecimal(decimal value) =>
        (long)decimal.Round(value * 100m, 0, MidpointRounding.AwayFromZero);

    /// <summary>Formats using Windows regional number settings and the configured currency symbol (NFR-008).</summary>
    public static string Format(long minor, bool withSymbol = true)
    {
        var abs = ToDecimal(Math.Abs(minor)).ToString("N2", CultureInfo.CurrentCulture);
        var sign = minor < 0 ? "-" : "";
        return withSymbol ? $"{sign}{Symbol}{abs}" : $"{sign}{abs}";
    }

    public static bool TryParse(string? text, out long minor)
    {
        minor = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = text.Replace(Symbol, "").Trim();
        if (!decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.CurrentCulture, out var d) &&
            !decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out d))
            return false;
        if (decimal.Round(d, 2) != d) return false; // more than 2 decimals
        minor = FromDecimal(d);
        return true;
    }
}
