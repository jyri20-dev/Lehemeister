namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 02.11 (nestingu töövoog): lõuendi märgi ja olekupaneeli nupud „Arvuta uuesti” / „Täpsem nesting”, nende vihjed kiirklahvidega ning
/// ootekaardi XAML-i vaikimisi tekstid inglise keeles (UiLanguage leiab välja English27* peegeldusega; „Arvuta uuesti” ja „Katkesta” on juba UiLanguage.Settings2716.cs-is). Koodist tulevad tekstid (märgi põhjus,
/// peatamisnupp „Katkesta” / „Kasuta parimat (x/y tk)”, ootekaardi etapp, ajalimiidi tekst) on <see cref="NestRunStatus"/> ja
/// <see cref="NestRunReport"/> kahes keeles.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2732NestUi = new(StringComparer.Ordinal)
    {
        ["Arvutab nestingu praeguste andmetega uuesti (F5)."] = "Calculates the nesting again with the current data (F5).",
        ["Täis otsing: kõik lubatud nurgad ja täpsem kontuur, kuni „Arvutusaja” lõpuni (Ctrl+F5 või Shift+F5)."] =
            "Full search: every allowed angle and a finer outline, up to the end of the “Calculation time” (Ctrl+F5 or Shift+F5).",
        ["Katkestab arvutuse (Esc). Ekraanil olev paigutus jääb alles."] = "Cancels the calculation (Esc). The layout on screen stays as it is.",
        ["Otsin paigutust…"] = "Searching for a layout…",
    };
}
