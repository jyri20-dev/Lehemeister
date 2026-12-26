using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>2.7.33: tihedus, mis margiga ei sobi. Materjalitabelis oli vasel ja messingul terase tihedus (7,85): kaal ja kilohinnast arvutatud hind tulid
/// vasel umbes 12 % ja messingul 7 % liiga väikesed. Programm hoiatab ja pakub parandust (Materjalid), kuid ise tabelit ei muuda.</summary>
public static class MaterialDensity
{
    public const double Copper = 8.93, Brass = 8.44;
    private static readonly Regex BrassMark = new(@"messing|brass|cuzn|\bCW(5|6|7)\d\d[A-Z]\b|\bMS\s?(58|63)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CopperMark = new(@"\bvask\b|\bcopper\b|^\s*cu\b|\bcu-?(of|etp|dhp)\b|\bCW0\d\d[A-Z]\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Tihedus (g/cm³), mis margi järgi peaks olema; null = mark ei ütle seda.</summary>
    public static double? Expected(string? mark)
        => string.IsNullOrWhiteSpace(mark) ? null : BrassMark.IsMatch(mark) ? Brass : CopperMark.IsMatch(mark) ? Copper : null;

    /// <summary>Tabeli tihedus erineb margi omast üle 3 %.</summary>
    public static bool IsDoubtful(MaterialConfig material)
        => Expected(material.Mark) is double expected && (material.Density <= 0 || Math.Abs(material.Density / expected - 1) > 0.03);
}
