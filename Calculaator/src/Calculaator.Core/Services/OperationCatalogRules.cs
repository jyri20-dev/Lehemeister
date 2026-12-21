namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Kiri v2 (Jüri 08.11): lisaoperatsioonide kataloog näitab ainult töökeskusi, mis Monitoris olemas on. Tarnitud part_operations.json-is
/// olid ka WELD (Keevitus) ja PAINT (Värvimine), mida Monitoris töökeskusena ei ole – need on vaikefailist eemaldatud. Konfiguratsiooni
/// uuendus kirjeid ei kustuta, seega vanas paigalduses jäävad need faili: kataloog peidab need, kui kood JA nimi on tarnitud kujul.
/// Kasutaja enda lisatud või ümbernimetatud kirje (nt „WELD – Keevitus Monitori koodiga”) jääb nähtavaks. Detailil juba olevaid
/// operatsioone ei muudeta.
/// </summary>
public static class OperationCatalogRules
{
    private static readonly (string Code, string Name)[] RetiredDefaults =
    {
        ("WELD", "Keevitus"),
        ("PAINT", "Värvimine"),
    };

    /// <summary>Eemaldatud vaikekirjete koodid (dokumentatsioon, testid).</summary>
    public static IReadOnlyList<string> RetiredDefaultCodes { get; } = RetiredDefaults.Select(r => r.Code).ToArray();

    /// <summary>Kas kirje on eemaldatud vaikekirje (kood ja nimi tõstutundetult, tühikud ümbert maha).</summary>
    public static bool IsRetiredDefault(string? code, string? name)
    {
        string c = (code ?? string.Empty).Trim(), n = (name ?? string.Empty).Trim();
        return RetiredDefaults.Any(r => string.Equals(r.Code, c, StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.Name, n, StringComparison.InvariantCultureIgnoreCase));
    }
}
