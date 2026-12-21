using System.Globalization;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Closed interval of allowed rotation angles in degrees, counter-clockwise.
/// Start may be negative (e.g. -25..25); End - Start is at most 360.</summary>
public readonly record struct AngleRange(double Start, double End)
{
    public static readonly AngleRange Full = new(0, 360);
    public static readonly IReadOnlyList<AngleRange> All = new[] { Full };

    public bool IsFull => End - Start >= 360 - 1e-9;

    public bool Contains(double angle, double tolerance = 1e-6)
    {
        if (IsFull) return true;
        double a = Normalize(angle - Start);
        return a <= End - Start + tolerance || a >= 360 - tolerance;
    }

    public static double Normalize(double angle) => ((angle % 360) + 360) % 360;

    public override string ToString()
    {
        var ci = CultureInfo.InvariantCulture;
        if (IsFull) return "0-360";
        if (Math.Abs(Start - End) < 1e-9) return Start.ToString("0.##", ci);
        double mid = (Start + End) / 2, half = (End - Start) / 2;
        return $"{mid.ToString("0.##", ci)}±{half.ToString("0.##", ci)}";
    }
}

public static class AngleRanges
{
    private static readonly Regex PlusMinus = new(@"^(-?\d+(?:[.,]\d+)?)\s*(?:±|\+-|\+/-)\s*(\d+(?:[.,]\d+)?)$");
    private static readonly Regex Interval = new(@"^(-?\d+(?:[.,]\d+)?)\s*(?:\.\.|–|—|-)\s*(-?\d+(?:[.,]\d+)?)$");
    private static readonly Regex Single = new(@"^(-?\d+(?:[.,]\d+)?)$");

    /// <summary>Parses e.g. "0±25; 180±25", "-25..25", "0-360", "90". Empty text means all angles.</summary>
    public static bool TryParse(string? text, out IReadOnlyList<AngleRange> ranges, out string error)
    {
        ranges = AngleRange.All; error = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var list = new List<AngleRange>();
        foreach (var raw in text.Split(new[] { ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string token = raw.Replace("°", string.Empty).Trim();
            Match m;
            if ((m = PlusMinus.Match(token)).Success)
            {
                double mid = Num(m.Groups[1].Value), half = Num(m.Groups[2].Value);
                list.Add(new(mid - half, mid + half));
            }
            else if ((m = Interval.Match(token)).Success)
            {
                double a = Num(m.Groups[1].Value), b = Num(m.Groups[2].Value);
                if (b < a) { error = $"Vahemik '{raw}': lõpp peab olema algusest suurem."; return false; }
                list.Add(new(a, b));
            }
            else if ((m = Single.Match(token)).Success)
            {
                double a = Num(m.Groups[1].Value);
                list.Add(new(a, a));
            }
            else { error = $"Ei saa aru nurgavahemikust '{raw}'. Näide: 0±25; 180±25 või -25..25."; return false; }
            if (list[^1].End - list[^1].Start > 360) { error = $"Vahemik '{raw}' on üle 360°."; return false; }
        }
        ranges = list.Count == 0 || list.Any(r => r.IsFull) ? AngleRange.All : list;
        return true;
    }

    public static IReadOnlyList<AngleRange> ParseOrAll(string? text)
        => TryParse(text, out var r, out _) ? r : AngleRange.All;

    public static bool Contains(IReadOnlyList<AngleRange> ranges, double angle)
        => ranges.Count == 0 || ranges.Any(r => r.Contains(angle));

    public static bool IsAll(IReadOnlyList<AngleRange> ranges) => ranges.Count == 0 || ranges.Any(r => r.IsFull);

    public static string Format(IReadOnlyList<AngleRange> ranges)
        => IsAll(ranges) ? string.Empty : string.Join("; ", ranges.Select(r => r.ToString()));

    private static double Num(string s) => double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);
}
