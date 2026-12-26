using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>Display grouping only: source keys, prices and stock records remain intact.</summary>
public static class MaterialSelection
{
    public static bool HasFilm(MaterialConfig material)
        => Regex.IsMatch(material.Mark + " " + material.Name, @"\b(kilega|kiletatud|kile|film|pvc)\b", RegexOptions.IgnoreCase);

    public static string Grade(string? mark)
    {
        string value = (mark ?? "").Trim();
        var alloy = Regex.Match(value, @"AW\s*[-]?\s*(\d{4})(?:\s*[-]?\s*(H\d+(?:/\d+|/H\d+)?))?", RegexOptions.IgnoreCase);
        if (!alloy.Success)
            return Regex.Replace(value, @"\b(kilega|kiletatud|kile|film|pvc)\b", "", RegexOptions.IgnoreCase).Trim();
        string grade = "AW" + alloy.Groups[1].Value;
        if (alloy.Groups[2].Success) grade += " " + alloy.Groups[2].Value.ToUpperInvariant();
        // Ribbed, perforated and coated material are physically different products.
        if (Regex.IsMatch(value, "rihvel", RegexOptions.IgnoreCase)) grade += " rihvel";
        if (Regex.IsMatch(value, "perfo", RegexOptions.IgnoreCase)) grade += " perfo";
        if (Regex.IsMatch(value, "PVDF", RegexOptions.IgnoreCase)) grade += " PVDF";
        return grade;
    }

    public static bool IsAnodized(MaterialConfig material)
    {
        string text = material.Mark + " " + material.Name;
        return !Regex.IsMatch(text, @"(?:pole|ei ole|mitte)\s+anod", RegexOptions.IgnoreCase)
            && Regex.IsMatch(text, @"\banod", RegexOptions.IgnoreCase);
    }

    public static string Temper(string? mark)
        => Regex.Match(mark ?? "", @"H\d+(?:/H?\d+)?", RegexOptions.IgnoreCase).Value.ToUpperInvariant();

    public static string Alloy(string? mark)
    {
        string grade = Grade(mark);
        if (Regex.IsMatch(grade, @"^AW\d{4}"))
            return Regex.Replace(grade, @"\s+H\d+(?:/H?\d+)?", "");
        return Canonical(Regex.Replace(grade, @"\b(?:pole\s+anodeeritud|anodeeritud|anod\.?)\b", "", RegexOptions.IgnoreCase).Trim());
    }

    // ── Margi nimekiri korda (Jüri 27.10): üks nimi iga terase kohta, mitte 10 erinevat 355 kirjet ──
    // Ainult kuvamise rühmitus: laokirjed, hinnad ja võtmed jäävad endiseks; hinnastamisel eelistatakse endiselt kliendivabu ja lühima margiga kirjeid.
    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex CustomerMarker = new(@"\b(?:kliendimaterjal|kliendi|tellija|fortaco)\b", Ci);
    private static readonly Regex Ribbed = new(@"rihvel", Ci);
    private static readonly Regex Noise = new(
        @"\b(?:fortaco\s+materjal|fortaco|kliendimaterjal|kliendi\s+mat(?:erjal)?\.?|kliendi\s+leht|kliendi|tellija|tarmetec|urmetis|erimõõt|erim|formaat|tükk|jalaxile|leht)\b"
        + @"|\b\d{3,4}\s*x\s*\d{3,4}(?:\s*x\s*\d+)?\b|\b\d+\s*x\s*\d+\s*m\b|\b\d{3,4}\s*laius\b", Ci);
    private static readonly (Regex Pattern, Func<Match, string> Name)[] SteelFamilies =
    {
        (new(@"^(?:SSAB\s+)?LASER\s*355", Ci), _ => "S355"),
        (new(@"^DOMEX\s*(\d{3})", Ci), m => "DOMEX" + m.Groups[1].Value),
        (new(@"^S\s*(355|235|420|460|500|550|690)", Ci), m => "S" + m.Groups[1].Value),
        (new(@"^P355", Ci), _ => "P355NL2"),
        (new(@"^HARDOX[\s-]*HI[\s-]*ACE", Ci), _ => "HARDOX HIACE"),
        (new(@"^HARDOX\s*(\d{3})", Ci), m => "HARDOX" + m.Groups[1].Value),
        (new(@"^STRENX\s*(\d{3})", Ci), m => "STRENX" + m.Groups[1].Value),
        (new(@"^CORTEN", Ci), _ => "CORTEN"),
        (new(@"^ALFORM\s*(\d{3})", Ci), m => "ALFORM" + m.Groups[1].Value),
        (new(@"^ARMOX\s*(\d{3}T?)?", Ci), m => "ARMOX" + m.Groups[1].Value.ToUpperInvariant()),
        (new(@"^RAEX\s*(\d{3})", Ci), m => "RAEX" + m.Groups[1].Value),
        (new(@"^RAMOR\s*(\d{3})", Ci), m => "RAMOR" + m.Groups[1].Value),
        (new(@"^DC01(?!\s*\+)", Ci), _ => "DC01"),
        (new(@"^253\s*MA", Ci), _ => "253MA"),
        (new(@"^16\s*MO3", Ci), _ => "16MO3"),
        (new(@"^DILLIMAX", Ci), _ => "DILLIMAX690"),
    };

    /// <summary>Terase ja muu mitte-alumiiniumi margi kuvanimi: sulgudes märkused, mõõdud ja tarnija nimed ära, terasepere ühe nimena
    /// (<c>S355 J2+N</c>, <c>Domex355 MCD PE</c> → <c>S355</c>, <c>DOMEX355</c>); kliendi materjal jääb oma reaks „… kliendi” (selle hind on teine),
    /// rihvelleht „… RIHVEL”. Tulemus on püsipunkt (<c>Canonical(Canonical(x)) == Canonical(x)</c>), et vana projekti salvestatud mark leiaks sama nime.</summary>
    private static string Canonical(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        value = value.Replace('_', ' ');   // „Armox500T_Kliendi materjal”: alakriips ei ole sõnapiir
        bool customer = CustomerMarker.IsMatch(value), ribbed = Ribbed.IsMatch(value);
        string cleaned = Regex.Replace(Noise.Replace(value, " "), @"\s+", " ").Trim(' ', '-', '–', '_', '/', ',');
        string name = cleaned;
        string bare = Regex.Replace(Regex.Replace(cleaned, @"\([^)]*\)", " "), @"\s+", " ").Trim(' ', '-', '–', '_', '/', ',');
        foreach (var (pattern, family) in SteelFamilies)
        {
            var match = pattern.Match(bare);
            if (!match.Success) continue;
            name = family(match);
            if (ribbed) name += " RIHVEL";
            break;
        }
        if (customer) name += " kliendi";
        return name.Length == 0 ? value : name;
    }

    // User-facing variant name: film and anodized stock share one catalog option.
    // Stock keys, physical finish and prices remain independent source records.
    public static string DisplayGrade(MaterialConfig material)
        => Alloy(material.Mark) + (HasFilm(material) || IsAnodized(material) ? " anodeeritud" : "");

    public static bool MatchesDisplay(MaterialConfig material, string? grade, string? temper = null)
    {
        bool coated = (grade ?? "").EndsWith(" anodeeritud", StringComparison.OrdinalIgnoreCase);
        return string.Equals(Alloy(material.Mark), Alloy(grade), StringComparison.OrdinalIgnoreCase)
            && (HasFilm(material) || IsAnodized(material)) == coated
            && (string.IsNullOrWhiteSpace(temper) || string.Equals(Temper(material.Mark), temper, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Sama kuvanime ja paksusega laokirjed järjekorras: kõigepealt kasutaja valitud kirje ise (<paramref name="chosen"/>), siis sama täpse
    /// margiga kirje (muu paksus), siis tavaline kirje enne kliendi oma ja lühim mark. Kuvanimi „S355” katab mitut artiklit (S355 JR, S355 J2, …):
    /// ilma valitud kirjeta läks impordiaknas valitud „3,0 S355 J2” asemel ridadele ja Monitori esimene ehk „3,0 S355 JR”.</summary>
    public static IEnumerable<MaterialConfig> Ranked(IEnumerable<MaterialConfig> candidates, MaterialConfig? chosen)
        => candidates.OrderBy(m => chosen == null ? 0 : m.Key == chosen.Key ? 0 : string.Equals(m.Mark, chosen.Mark, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(m => m.Mark.Contains("kliendi", StringComparison.OrdinalIgnoreCase) ? 1 : 0).ThenBy(m => m.Mark.Length);

    public static bool Matches(MaterialConfig material, string? grade, bool film, bool anodized = false, string? temper = null)
    {
        // An explicit legacy grade (AW5754 H111) remains a precise selection.
        string condition = string.IsNullOrWhiteSpace(temper) ? Temper(grade) : temper;
        return string.Equals(Alloy(material.Mark), Alloy(grade), StringComparison.OrdinalIgnoreCase)
            && HasFilm(material) == film && IsAnodized(material) == anodized
            && (string.IsNullOrEmpty(condition) || string.Equals(Temper(material.Mark), condition, StringComparison.OrdinalIgnoreCase));
    }
}
