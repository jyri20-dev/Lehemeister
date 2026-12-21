using System.Globalization;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Common;

/// <summary>
/// Jüri 28.10: masina aja kordaja (machines.json time_multiplier) protsendina ja kordajana. Salvestub ainult kordaja;
/// protsent on sama asi teisiti kirjutatuna: kordaja = 1 + % / 100, % = (kordaja − 1) × 100 (1,38 = +38 %, 0,90 = −10 %).
/// Lubatud 0,2…5,0 = −80 % … +400 %. Kõik lugemised on lokaadist sõltumatud (<see cref="NumberInput"/>: koma või punkt).
/// </summary>
public static class TimeMultiplierText
{
    /// <summary>Lubatud aja muutus protsentides (= kordaja 0,2…5,0).</summary>
    public const double PercentMin = -80, PercentMax = 400;
    private const double Tolerance = 1e-9;
    private const char Minus = '−';

    /// <summary>Kordaja → protsent (1,38 → 38; 0,9 → −10), ümardatud 4 kohani, et 37,999… oleks 38.</summary>
    public static double ToPercent(double factor) => Math.Round((factor - 1.0) * 100.0, 4);

    /// <summary>Protsent → kordaja (38 → 1,38; −10 → 0,9), ümardatud 6 kohani (JSON-is ei teki 1.3800000000000001).</summary>
    public static double FromPercent(double percent) => Math.Round(1.0 + percent / 100.0, 6);

    /// <summary>Kordaja vahemikus 0,2…5,0 (väike ujukomaviga lubatud).</summary>
    public static bool InFactorRange(double factor)
        => double.IsFinite(factor) && factor >= MachineConfig.TimeMultiplierMin - Tolerance && factor <= MachineConfig.TimeMultiplierMax + Tolerance;

    /// <summary>Protsent vahemikus −80…+400.</summary>
    public static bool InPercentRange(double percent)
        => double.IsFinite(percent) && percent >= PercentMin - Tolerance && percent <= PercentMax + Tolerance;

    /// <summary>„+38”, „-10”, „−10”, „38 %”, „+12,5%”, „0” → protsent vahemikus −80…+400; muu = false.</summary>
    public static bool TryParsePercent(string? text, out double percent)
        => NumberInput.TryParse(text, out percent, "%") && InPercentRange(percent);

    /// <summary>„1,38”, „0.9”, „1” → kordaja vahemikus 0,2…5,0; muu = false.</summary>
    public static bool TryParseFactor(string? text, out double factor)
        => NumberInput.TryParse(text, out factor) && InFactorRange(factor);

    /// <summary>Kordaja kahest ajast: õige aeg / Calculaatori aeg, ümardatud 2 kohani (0,40 / 0,29 → 1,38). Mõlemad &gt; 0
    /// ja tulemus 0,2…5,0, muidu false (<paramref name="factor"/> = suhe ka siis, kui see on väljaspool vahemikku).</summary>
    public static bool TryFromTimes(double correctMin, double calculatedMin, out double factor)
    {
        factor = 0;
        if (!double.IsFinite(correctMin) || !double.IsFinite(calculatedMin) || correctMin <= 0 || calculatedMin <= 0) return false;
        factor = Math.Round(correctMin / calculatedMin, 2);
        return InFactorRange(factor);
    }

    /// <summary>Kordaja tekstina: „1,38” (en: „1.38”), alati vähemalt 2 komakohta.</summary>
    public static string Factor(double factor, bool english = false)
        => Dec(factor.ToString("0.00##", CultureInfo.InvariantCulture), english);

    /// <summary>Muutus tekstina: „+38 %”, „0 %”, „−10 %” (miinusmärk U+2212), kuni 2 komakohta.</summary>
    public static string Percent(double factor, bool english = false)
    {
        double p = Math.Round(ToPercent(factor), 2);
        if (Math.Abs(p) < 0.005) return "0 %";
        string abs = Dec(Math.Abs(p).ToString("0.##", CultureInfo.InvariantCulture), english);
        return (p > 0 ? "+" : Minus.ToString()) + abs + " %";
    }

    /// <summary>Kordaja ja muutus koos: „1,38 (+38 %)”, „1,00 (0 %)”, „0,90 (−10 %)” – Masinad tabel, Hinnajaotus, aja allikas.</summary>
    public static string Label(double factor, bool english = false) => $"{Factor(factor, english)} ({Percent(factor, english)})";

    /// <summary>Protsent sisestusväljale: „+38”, „-10”, „0”, „+12.5” (punkt nagu teistel Masinad lehe väljadel; ASCII miinus).</summary>
    public static string PercentField(double factor)
    {
        double p = Math.Round(ToPercent(factor), 2);
        if (Math.Abs(p) < 0.005) return "0";
        return (p > 0 ? "+" : "-") + Math.Abs(p).ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>Kordaja sisestusväljale: „1.38”, „1.00” (punkt; loetakse ka koma).</summary>
    public static string FactorField(double factor) => factor.ToString("0.00##", CultureInfo.InvariantCulture);

    private static string Dec(string invariant, bool english) => english ? invariant : invariant.Replace('.', ',');
}
