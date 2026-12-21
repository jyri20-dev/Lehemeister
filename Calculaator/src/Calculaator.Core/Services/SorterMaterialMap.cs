using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Korrastaja materjalikaust (Jüri 27.10: <c>Must S355</c>, <c>Corten</c>, <c>Roostevaba</c>, <c>Hardox</c>, <c>Alumiinium</c> …) materjalide tabeli kirjeks.
/// Korrastaja (DxfSorter.Core <c>PartMaterial</c>) annab materjali pere ja vajadusel täpsema margi (1.4301, S355J2); siin leitakse selle ja paksuse
/// järgi laokiri. Midagi ei oleta: kui pere ja mark ei vali ühte margirühma üheselt (nt „Roostevaba” ilma margita), on tulemus <c>null</c>
/// ja kutsuja küsib operaatorilt või kasutab tema enda valitud materjali.
/// </summary>
public static class SorterMaterialMap
{
    public const string BlackSteelPrefix = "Must ";

    private static readonly Regex Customer = new(@"\b(?:kliendimaterjal|kliendi|tellija|fortaco)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Materjalide tabeli rühma tunnus (<see cref="MaterialConfig.Group"/>), kuhu korrastaja materjalikaust kuulub; null = tundmatu (oma nimega) materjal.</summary>
    public static string? GroupOf(string? family)
    {
        string value = (family ?? "").Trim();
        if (value.Length == 0) return null;
        if (Is(value, "Roostevaba")) return "roostevaba";
        if (Is(value, "Alumiinium")) return "alumiinium";
        if (Is(value, "Vask") || Is(value, "Messing")) return "eri";
        if (value.StartsWith(BlackSteelPrefix, StringComparison.OrdinalIgnoreCase) || Is(value, "Corten") || Is(value, "Hardox") || Is(value, "Domex") || Is(value, "Armox"))
            return "must_teras";
        return null;
    }

    /// <summary>Kas see on korrastaja tuntud materjalikaust (vihje kaustapuu lugemiseks, kui valitud on paksuse kaust materjali kausta sees).</summary>
    public static bool IsKnownFamily(string? family) => GroupOf(family) != null;

    /// <summary>
    /// Laokiri selle materjali, margi ja paksuse jaoks. <paramref name="thicknessMm"/> null: paksust ei arvestata (valitakse väikseima paksusega kirje,
    /// et partii materjalirühm ja mark oleks õiged, paksus jääb operaatoril valida). <paramref name="preferred"/>: operaatori enda valik, mida kasutatakse
    /// ainult siis, kui mark jäi üheselt valimata ja kirje on samas rühmas (nt „Roostevaba” ilma margita ja operaator valis EN1.4301).
    /// </summary>
    public static MaterialConfig? Resolve(string? family, string? grade, double? thicknessMm, IEnumerable<MaterialConfig> materials, MaterialConfig? preferred = null)
    {
        string? group = GroupOf(family);
        if (group == null) return null;
        var inGroup = materials.Where(m => m.Group == group && (thicknessMm == null || Math.Abs(m.ThicknessMm - thicknessMm.Value) < 0.001)).ToList();
        if (inGroup.Count == 0) return null;
        string name = family!.Trim();

        List<MaterialConfig> matches;
        bool specific = true;   // false: mark ei valinud midagi, operaatori valik otsustab
        if (name.StartsWith(BlackSteelPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string code = name[BlackSteelPrefix.Length..].Trim();
            if (code.Equals("teras", StringComparison.OrdinalIgnoreCase)) { matches = inGroup; specific = false; }
            else matches = inGroup.Where(m => MaterialSelection.Alloy(m.Mark).StartsWith(Squash(code), StringComparison.OrdinalIgnoreCase) && !Squash(MaterialSelection.Alloy(m.Mark)).Contains("CORTEN", StringComparison.OrdinalIgnoreCase)).ToList();
        }
        else if (Is(name, "Corten")) matches = inGroup.Where(m => Squash(m.Mark).Contains("CORTEN", StringComparison.OrdinalIgnoreCase)).ToList();
        else if (Is(name, "Hardox") || Is(name, "Domex") || Is(name, "Armox"))
        {
            string alloyPrefix = name.ToUpperInvariant();
            var ofFamily = inGroup.Where(m => MaterialSelection.Alloy(m.Mark).StartsWith(alloyPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
            string wanted = Squash(grade);
            var exact = wanted.Length == 0 ? new List<MaterialConfig>() : ofFamily.Where(m => Squash(MaterialSelection.Alloy(m.Mark)).StartsWith(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            matches = exact.Count > 0 ? exact : ofFamily;
            if (exact.Count == 0) specific = ofFamily.Select(m => Squash(MaterialSelection.Alloy(m.Mark))).Distinct().Count() <= 1;   // mitu erinevat margi: operaator valib
        }
        else if (Is(name, "Roostevaba"))
        {
            string en = StainlessEn(grade);
            if (en.Length > 0) matches = inGroup.Where(m => Squash(m.Mark).Replace(',', '.').Contains(en, StringComparison.OrdinalIgnoreCase)).ToList();
            else { matches = inGroup; specific = false; }
        }
        else if (Is(name, "Alumiinium"))
        {
            string wanted = Squash(grade);
            if (wanted.Length > 0) matches = inGroup.Where(m => Squash(MaterialSelection.Alloy(m.Mark)).StartsWith(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            else { matches = inGroup; specific = false; }
        }
        else if (Is(name, "Vask")) matches = inGroup.Where(m => Regex.IsMatch(m.Mark, @"vask|\bcu\b|CW0(?:04|08|21|24)A|CW0", RegexOptions.IgnoreCase)).ToList();
        else if (Is(name, "Messing")) matches = inGroup.Where(m => Regex.IsMatch(m.Mark, @"messing|brass|CW50|CW612|CuZn", RegexOptions.IgnoreCase)).ToList();
        else return null;

        if (!specific)
        {
            // Mark jäi valimata: operaatori enda valik samast rühmast (sama margirühm), muidu ei valita midagi.
            if (preferred != null && preferred.Group == group)
            {
                var same = matches.Where(m => MaterialSelection.MatchesDisplay(m, MaterialSelection.DisplayGrade(preferred), MaterialSelection.Temper(preferred.Mark))).ToList();
                return Pick(same);
            }
            return null;
        }
        return Pick(matches);
    }

    private static MaterialConfig? Pick(IEnumerable<MaterialConfig> candidates)
        => candidates.OrderBy(m => Customer.IsMatch(m.Mark + " " + m.Name) ? 1 : 0).ThenBy(m => m.Mark.Length).ThenBy(m => m.ThicknessMm).FirstOrDefault();

    private static bool Is(string value, string name) => string.Equals(value, name, StringComparison.OrdinalIgnoreCase);

    private static string Squash(string? value) => Regex.Replace(value ?? "", @"[\s\-_]+", "");

    /// <summary>Roostevaba margi EN-number: <c>1.4301</c>, <c>1,4404</c> või AISI/SS 304, 304L, 316, 316L, 321, 430, 310S.</summary>
    internal static string StainlessEn(string? grade)
    {
        string value = Squash(grade).ToUpperInvariant().Replace(',', '.');
        if (value.Length == 0) return "";
        var en = Regex.Match(value, @"1\.4\d{3}");
        if (en.Success) return en.Value;
        var aisi = Regex.Match(value, @"(?:AISI|SUS|SS|AUS)?(\d{3}[A-Z]{0,2})");
        if (!aisi.Success) return "";
        return aisi.Groups[1].Value switch
        {
            "304" => "1.4301",
            "304L" => "1.4307",
            "316" => "1.4401",
            "316L" => "1.4404",
            "316TI" => "1.4571",
            "321" => "1.4541",
            "310S" => "1.4845",
            "430" => "1.4016",
            "309S" => "1.4833",
            _ => ""
        };
    }
}
