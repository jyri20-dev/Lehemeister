using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;

/// <summary>
/// Kiri v2 (Jüri 08.11): praagi protsent Nestingu „Tulemus” paanil. Suur kaart „PRAAK / SCRAP” (TxtStatScrapTotal, ScrapBar) kasutuse asemel,
/// „Statistika” → „PAIGUTUS” koos ridadega Detailide pind / Kulu / Jääk / Praak m², „Aktiivne leht” samas ridade vormingus (TxtAct*), endine
/// topelt tekstiplokk (TxtStatConsumption, TxtStatFormats) eemaldatud; kokkuvõtte paan „Praak”; Seaded → „Jäägi miinimum laius (mm)”
/// (TxtMinRemnant, vaikimisi 300); inglise tõlked.
/// </summary>
sealed class PraakSmoke : ISmokeSection
{
    public string Title => "scrap % in the Nesting result pane, „Paigutus” and the minimum remnant width setting (kiri v2, Jüri 08.11)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var page = (NestPage)ctx.Make(typeof(NestPage))!;
        ctx.Exercise(page);
        var texts = Descendants(page).OfType<TextBlock>().Select(t => t.Text).ToList();
        check(page.FindName("TxtStatScrapTotal") is TextBlock && page.FindName("ScrapBar") is Border
              && page.FindName("TxtStatUtil") == null && page.FindName("UtilBar") == null && texts.Contains("PRAAK / SCRAP") && !texts.Contains("KASUTUS / UTILISATSIOON"),
            "result pane: the big card is „PRAAK / SCRAP” (TxtStatScrapTotal, ScrapBar), not utilisation");
        check(texts.Contains("PAIGUTUS") && !texts.Contains("STATISTIKA") && texts.Contains("AKTIIVNE LEHT"),
            "result pane: „Statistika” renamed to „PAIGUTUS”, „AKTIIVNE LEHT” stays");
        check(new[] { "TxtStatConsumed", "TxtStatRemnant", "TxtStatScrapArea", "TxtStatPartArea", "LblStatScrapArea" }.All(n => page.FindName(n) is TextBlock)
              && (page.FindName("LblStatScrapArea") as TextBlock)?.Text == "Praak m²" && page.FindName("TxtStatScrapPct") == null
              && page.FindName("TxtStatUsedArea") == null && page.FindName("TxtStatUnusedArea") == null,
            "„Paigutus”: rows Detailide pind, Kulu, Jääk, Praak m² (total scrap % only on the big card, not twice); used/unused area rows removed");
        check(page.FindName("TxtStatConsumption") == null && page.FindName("TxtStatFormats") == null,
            "the duplicated text block under the statistics (remnant cut-off, consumption, sheet sizes) is removed");
        check(page.FindName("ActiveSheetGrid") is Grid && page.FindName("TxtToolpathInfo") == null
              && new[] { "TxtActLayout", "TxtActSize", "TxtActParts", "TxtActUsedLength", "TxtActConsumed", "TxtActRemnant", "TxtActScrapArea", "TxtActScrapPct" }.All(n => (page.FindName(n) as TextBlock)?.Text == "—"),
            "„Aktiivne leht” uses the same label/value rows as „Paigutus” (— before a layout)");
        check(texts.Contains("Praak") && !texts.Contains("Täituvus"), "summary tiles: „Praak” instead of „Täituvus”");
        check(NestTrimState.MinRemnantMm() == SharedState.Settings.NestMinRemnantMm && SheetConsumption.DefaultMinRemnantMm == 300,
            "the minimum remnant width comes from the settings (default 300 mm) and reaches the export rule");

        var settingsPage = ctx.Make(typeof(SettingsPage)) as FrameworkElement;
        if (settingsPage != null)
        {
            ctx.Exercise(settingsPage);
            check(settingsPage.FindName("TxtMinRemnant") is TextBox && Descendants(settingsPage).OfType<TextBlock>().Any(t => t.Text == "Jäägi miinimum laius (mm)"),
                "Settings → Nesting ja eksport: „Jäägi miinimum laius (mm)” field TxtMinRemnant");
        }
        check(UiLanguage.Translate("PAIGUTUS", "en") == "LAYOUT" && UiLanguage.Translate("Praak %", "en") == "Scrap %"
              && UiLanguage.Translate("PRAAK / SCRAP", "en") == "SCRAP" && UiLanguage.Translate("Jäägi miinimum laius (mm)", "en") == "Minimum remnant width (mm)"
              && UiLanguage.Translate("Praak", "en") == "Scrap" && UiLanguage.Translate("Kulu", "en") == "Consumed",
            "English: LAYOUT, Scrap %, SCRAP, Minimum remnant width (mm), Scrap, Consumed");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
