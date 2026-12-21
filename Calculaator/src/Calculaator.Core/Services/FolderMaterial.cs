using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Materjal kausta nimest (Jüri 27.10): „S355 3mm”, „Roostevaba 2 mm”, „Hardox 450 10mm”, „AISI304 1.5mm”, „Corten 8mm”, „Alu 5754 3mm”.
/// Tulemus on sama kuju mis korrastaja materjalikaustal (<see cref="SorterMaterialMap"/> pered: Roostevaba, Corten, Hardox, Domex, Armox,
/// Alumiinium, Vask, Messing, Must S355 …, Must teras) + täpsem mark, kui nimes on. Midagi ei oletata: tundmatu nimi annab null.
/// </summary>
public static class FolderMaterial
{
    private static readonly Regex Stainless = new(@"\b(rst|roostevaba|stainless|inox|nirosta|ss)\b|\baisi\s*\d{3}[a-z]?\b|\b1[.,]4\d{3}\b|\b(304|316|321|430)l?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex StainlessGrade = new(@"(1[.,]4\d{3}|(?:aisi\s*)?(?:304|316|321|430|310)(?:l|ti|s)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Corten = new(@"\bcor-?ten\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Hardox = new(@"\bhardox\s*(\d{3})?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Domex = new(@"\bdomex\s*(\d{3}\w*)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Armox = new(@"\barmox\s*(\d{3}\w*)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Aluminium = new(@"\b(alumiinium|aluminium|aluminum|alu|al|aw)\b|\b(5754|5083|6082|6061|1050|3003)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex AluminiumGrade = new(@"\b(5754|5083|6082|6061|1050|3003)(?:[-\s]?(h\d{2,3}|t\d))?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Copper = new(@"\b(vask|copper|cu)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Brass = new(@"\b(messing|brass|cuzn\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BlackGrade = new(@"\b(s\s?(?:235|275|355|420|460)(?:\s?(?:j0|j2|jr|k2|mc|ml|n|nl|\+n|\+ar)\w*)?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Black = new(@"\b(must|ms|teras|steel|dc01|dc04|dd11|st37|st52)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Thickness = new(@"(?:^|[\s_\-=(])\d{1,3}(?:[.,]\d{1,2})?\s*mm\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Materjali pere (korrastaja kausta nimi) ja mark kausta nimest; (null, null) = nimes materjali ei ole.</summary>
    public static (string? Family, string? Grade) Parse(string? folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName)) return (null, null);
        string text = Thickness.Replace(folderName, " ").Replace('_', ' ').Replace('-', ' ').Trim();   // paksus välja, et „3mm” ei loeks margiks
        if (text.Length == 0) return (null, null);
        // Korrastaja enda kausta nimed (Must S355, Roostevaba, Corten …) sellistena.
        if (SorterMaterialMap.IsKnownFamily(text)) return (text, null);

        if (Corten.IsMatch(text)) return ("Corten", null);
        var hardox = Hardox.Match(text); if (hardox.Success) return ("Hardox", hardox.Groups[1].Success ? hardox.Groups[1].Value : null);
        var domex = Domex.Match(text); if (domex.Success) return ("Domex", domex.Groups[1].Success ? domex.Groups[1].Value.ToUpperInvariant() : null);
        var armox = Armox.Match(text); if (armox.Success) return ("Armox", armox.Groups[1].Success ? armox.Groups[1].Value.ToUpperInvariant() : null);
        if (Stainless.IsMatch(text))
        {
            var g = StainlessGrade.Match(text);
            return ("Roostevaba", g.Success ? g.Value.Replace(',', '.').ToUpperInvariant().Replace("AISI ", "AISI") : null);
        }
        if (Aluminium.IsMatch(text))
        {
            var g = AluminiumGrade.Match(text);
            return ("Alumiinium", g.Success ? g.Value.ToUpperInvariant() : null);
        }
        if (Brass.IsMatch(text)) return ("Messing", null);
        if (Copper.IsMatch(text)) return ("Vask", null);
        var black = BlackGrade.Match(text);
        if (black.Success)
        {
            string code = black.Groups[1].Value.ToUpperInvariant().Replace(" ", "");
            string number = code.Substring(1, 3);
            return ("Must S" + number, code.Length > 4 ? code : null);
        }
        if (Black.IsMatch(text)) return ("Must teras", null);
        return (null, null);
    }
}
