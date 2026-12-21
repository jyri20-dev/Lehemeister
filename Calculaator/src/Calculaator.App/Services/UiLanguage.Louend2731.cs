namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 27.10 disain: nestingu lõuendi ja detailide nimekirja staatiliste tekstide ingliskeelsed tõlked.
/// UiLanguage leiab väljad English27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Louend = new(StringComparer.Ordinal)
    {
        ["LEHE FORMAADID"] = "SHEET FORMATS",
        ["PAIGUTUSED"] = "LAYOUTS",
        ["Klõps: sobita vaatesse. Ctrl + hiireratas: suum."] = "Click: fit to view. Ctrl + mouse wheel: zoom.",
        ["Paigutatud / vajalik kogus (kõigil lehtedel)"] = "Placed / required quantity (on all sheets)",
    };
}
