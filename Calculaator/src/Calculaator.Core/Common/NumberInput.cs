using System.Globalization;

namespace FinestSteelCalculator.Core.Common;

/// <summary>
/// Numbers typed by a person, read the same way on every Windows locale (et-EE, en-US, with or without user overrides).
/// <list type="bullet">
/// <item>',' and '.' both mean the decimal point: "1,5" = "1.5" = 1.5 and "0,180" = 0.18.
/// A single separator is always the decimal point, so "1,500" is 1.5, never 1500.</item>
/// <item>Thousands may be grouped only with spaces (also non-breaking ones) in groups of three: "1 500" = 1500, "1 500,5" = 1500.5.</item>
/// <item>Two or more '.'/',' ("1.500,5", "1,500.5", "1.000.000") are refused instead of guessing which one groups thousands.</item>
/// <item>Optional leading sign ('-', '+' or the minus sign U+2212). No exponent, currency, hexadecimal, NaN or infinity.</item>
/// <item>A trailing unit is accepted only when the caller names it ("12mm", "12 mm" with unit "mm"). Units are never converted.</item>
/// </list>
/// </summary>
public static class NumberInput
{
    private static readonly char[] DecimalSeparators = { '.', ',' };
    private static readonly char[] GroupSeparators = { ' ', '\u00A0', '\u202F', '\u2009' };

    /// <summary>Parses a typed decimal number. False for empty, ambiguous or malformed text; <paramref name="value"/> is then 0.</summary>
    public static bool TryParse(string? text, out double value, params string[] units)
    {
        value = 0;
        if (!TrySplit(text, units, allowDecimal: true, out bool negative, out string digits, out string fraction))
            return false;

        string invariant = (negative ? "-" : string.Empty) + (digits.Length == 0 ? "0" : digits)
            + (fraction.Length == 0 ? string.Empty : "." + fraction);
        if (!double.TryParse(invariant, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value) || !double.IsFinite(value))
        {
            value = 0;
            return false;
        }
        if (value == 0) value = 0; // "-0" is 0
        return true;
    }

    /// <summary>Parses a typed whole number. Any '.' or ',' is refused: in a count "1.000" could mean 1 or 1000.</summary>
    public static bool TryParseInt(string? text, out int value, params string[] units)
    {
        value = 0;
        if (!TrySplit(text, units, allowDecimal: false, out bool negative, out string digits, out _))
            return false;
        if (!int.TryParse((negative ? "-" : string.Empty) + digits, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out value))
        {
            value = 0;
            return false;
        }
        return true;
    }

    private static bool TrySplit(string? text, string[]? units, bool allowDecimal,
        out bool negative, out string digits, out string fraction)
    {
        negative = false;
        digits = fraction = string.Empty;
        string s = text?.Trim() ?? string.Empty;
        if (s.Length == 0)
            return false;

        foreach (var unit in (units ?? Array.Empty<string>()).Where(u => !string.IsNullOrWhiteSpace(u)).OrderByDescending(u => u.Length))
        {
            if (s.Length > unit.Length && s.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
            {
                s = s[..^unit.Length].TrimEnd();
                break;
            }
        }

        if (s.Length > 0 && s[0] is '-' or '+' or '\u2212')
        {
            negative = s[0] != '+';
            s = s[1..];
        }
        if (s.Length == 0)
            return false;

        string integer = s;
        int separator = s.IndexOfAny(DecimalSeparators);
        if (separator >= 0)
        {
            if (!allowDecimal || s.IndexOfAny(DecimalSeparators, separator + 1) >= 0)
                return false;
            integer = s[..separator];
            fraction = s[(separator + 1)..];
        }
        if (!fraction.All(char.IsAsciiDigit))
            return false;

        var groups = integer.Split(GroupSeparators);
        if (groups.Length > 1 && (groups[0].Length is < 1 or > 3 || groups.Skip(1).Any(g => g.Length != 3)))
            return false;
        if (!groups.All(g => g.All(char.IsAsciiDigit)))
            return false;

        digits = string.Concat(groups);
        return digits.Length > 0 || fraction.Length > 0;
    }
}
