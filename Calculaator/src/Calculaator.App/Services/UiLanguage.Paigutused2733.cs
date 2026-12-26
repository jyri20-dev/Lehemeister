namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Jüri 18.11: Seadete vahekaart „Paigutused” (detailide nimekirja vaated kaartidena koos eelvaatega) inglise keeles.
/// UiLanguage leiab välja English27* peegeldusega (UiLanguage.cs lõpp). Eelvaate näidisread (detailide nimed, pingid, materjalid) jäävad tõlkimata.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2733Paigutused = new(StringComparer.Ordinal)
    {
        ["Paigutused"] = "Layouts",
        ["Detailide nimekirja vaade"] = "Parts list view",
        ["Vali, kuidas vasakul olev detailide nimekiri partiisid ja detaile kuvab. Eelvaade näitab sama nimekirja mõlemas vaates; valik salvestub automaatselt ja nimekiri muutub kohe pärast salvestamist."] =
            "Choose how the parts list on the left shows the batches and parts. The preview shows the same list in both views; the choice is saved automatically and the list changes as soon as it is saved.",
        ["Partiid (pink · materjal) on päistena, detailid nende all. Nool päise ees peidab või näitab partii detailid; täpp näitab nestingu olekut."] =
            "Batches (machine · material) are headers with their parts below. The arrow in front of a header hides or shows the batch parts; the dot shows the nesting state.",
        ["Üks nimekiri nagu TruTopsi kalkulaatoris: igal detailil on real oma pink ja materjal, partii päiseid pole."] =
            "One list like the TruTops calculator: each part shows its machine and material on its row, there are no batch headers.",
        ["Mõlemas vaates: Ctrl+Shift+klõps materjalil valib kõik sama materjaliga detailid, pingil kõik sama pingi ja materjaliga detailid. Parem klõps valikul: „Muuda materjali…” või „Muuda pinki…”."] =
            "In both views: Ctrl+Shift+click on a material selects all parts with the same material, on a machine all parts with the same machine and material. Right-click on the selection: „Change material…” or „Change machine…”.",
        ["Detailide nimekirja vaated (hübriid / nagu TruTops) koos eelvaatega"] = "Parts list views (hybrid / like TruTops) with a preview",
        ["3 det."] = "3 parts",
        ["1 det."] = "1 part",
    };
}
