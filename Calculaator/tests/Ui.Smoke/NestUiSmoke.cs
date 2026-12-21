using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Jüri 02.11 (nestingu töövoog; logi 02.11 read 655–813: ebaõnnestunud arvutuse järel sai uuesti arvutada ainult kogust muutes, lehe mõõdu
/// muutmiseks vajutati Stopp). Lõuendi märgil „Nesting ei ole ajakohane – põhjus” on nupud „Arvuta uuesti” (F5) ja „Täpsem nesting”
/// (Ctrl+F5 / Shift+F5), samad nupud olekupaneelis; ootekaart on ainult lõuendi lahtris (vasak nimekiri, lehe formaadid, Reeglid, suum jäävad
/// kasutatavaks), tume taust ei püüa hiirt; peatamisnupp „Katkesta” / „Kasuta parimat (x/y tk)”; F5/Esc käsitlejad. Jooksu käitumine
/// (Esc, uus arvutus sisendi muudatusel, „Kasuta parimat (60/60 tk)”) on NestRunWiringSmoke-is, puhtad otsused tests/Workspace-is.
/// </summary>
sealed class NestUiSmoke : ISmokeSection
{
    public string Title => "nesting workflow: recalculate badge, F5/Esc, busy card only over the canvas, stop button texts (Jüri 02.11)";

    static DependencyObject? Ancestor(DependencyObject start, Func<DependencyObject, bool> match)
    {
        for (var node = LogicalTreeHelper.GetParent(start); node != null; node = LogicalTreeHelper.GetParent(node))
            if (match(node)) return node;
        return null;
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var savedRows = SharedState.CalcRows.ToList();
        try
        {
            var page = (NestPage)ctx.Make(typeof(NestPage))!;
            ctx.Exercise(page);

            // ── Märk: põhjus + „Arvuta uuesti” / „Täpsem nesting”, klõpsatav ──
            var badge = page.FindName("AutoNestBadge") as Border;
            var badgeRecalc = page.FindName("BtnBadgeRecalc") as Button;
            var badgePrecise = page.FindName("BtnBadgePrecise") as Button;
            check(badge != null && badge.IsHitTestVisible && badgeRecalc != null && badgePrecise != null
                  && Ancestor(badgeRecalc, n => ReferenceEquals(n, badge)) != null && Ancestor(badgePrecise, n => ReferenceEquals(n, badge)) != null
                  && badgeRecalc.Content as string == "Arvuta uuesti" && badgeRecalc.ToolTip is string rt && rt.Contains("(F5)")
                  && badgePrecise.Content as string == "Täpsem nesting" && badgePrecise.ToolTip is string pt && pt.Contains("Ctrl+F5") && pt.Contains("Shift+F5"),
                "canvas badge is clickable and has „Arvuta uuesti” (F5) and „Täpsem nesting” (Ctrl+F5 / Shift+F5) buttons");
            var statusRecalc = page.FindName("BtnStatusRecalc") as Button;
            var statusPrecise = page.FindName("BtnStatusPrecise") as Button;
            var statusActions = page.FindName("StatusRecalcActions") as FrameworkElement;
            check(statusRecalc != null && statusPrecise != null && statusActions != null && statusActions.Visibility == Visibility.Collapsed
                  && Ancestor(statusRecalc, n => n is FrameworkElement { Name: "NestStatusPanel" }) != null,
                "status panel has „Arvuta uuesti” / „Täpsem nesting” (hidden until a run ends without a layout or with an error)");

            // Ridu on, nesting puudub: märk nimetab põhjuse ja nupud on nähtaval.
            NestSmokeData.FillRows(Enumerable.Range(0, 2).Select(i => NestSmokeData.Row($"UI-{i}", i, 3)));
            NestSmokeData.Invoke(page, "UpdateAutoNestState");
            string badgeText = ((TextBlock)page.FindName("TxtAutoNestState")).Text;
            check(badgeText.StartsWith("Nesting ei ole ajakohane – ", StringComparison.Ordinal) && ((TextBlock)page.FindName("TxtAutoNestState")).Visibility == Visibility.Visible
                  && ((FrameworkElement)page.FindName("AutoNestBadgeActions")).Visibility == Visibility.Visible,
                $"rows without a current nesting: the badge names the reason and shows the buttons („{badgeText}”)");

            // ── Ootekaart ainult lõuendi lahtris; tume taust ei püüa hiirt ──
            var overlay = page.FindName("BusyOverlay") as Grid;
            var dim = page.FindName("BusyDim") as Border;
            var canvasBorder = page.FindName("CanvasBorder") as Border;
            check(overlay != null && dim != null && canvasBorder != null && Ancestor(overlay, n => ReferenceEquals(n, canvasBorder)) != null
                  && Grid.GetRowSpan(overlay) == 1 && overlay.Background == null && !dim.IsHitTestVisible && Ancestor(dim, n => ReferenceEquals(n, overlay)) != null,
                "busy overlay is inside the canvas cell (not over the whole page), its dark background lets the mouse through to the canvas (zoom/pan)");

            // ── Peatamisnupp ──
            var stop = page.FindName("BtnStopNest") as Button;
            var stopText = page.FindName("TxtStopNest") as TextBlock;
            check(stop != null && ReferenceEquals(stop.Content, stopText) && stopText!.Text == "Katkesta" && stop.ToolTip is string st && st.Contains("(Esc)"),
                "stop button reads „Katkesta” before the first layout, its tooltip names Esc");
            check(NestRunStatus.StopButtonText(true, 87, 143, "et") == "Kasuta parimat (87/143 tk)" && NestRunStatus.StopButtonText(false, 0, 143, "en") == "Cancel",
                "stop button after the first layout: „Kasuta parimat (87/143 tk)”");

            // ── F5 / Esc käsitlejad ──
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var t = typeof(NestPage);
            check(t.GetMethod("Page_PreviewKeyDown", any, new[] { typeof(object), typeof(KeyEventArgs) }) != null
                  && t.GetMethod("HandleNestShortcut", any, new[] { typeof(KeyEventArgs) })?.ReturnType == typeof(bool)
                  && t.GetMethod("ExecuteNestShortcut", any, new[] { typeof(NestShortcut) }) != null
                  && t.GetMethod("RequestUserStop", any, Type.EmptyTypes)?.ReturnType == typeof(bool)
                  && t.GetMethod("RestartForInputChange", any, Type.EmptyTypes) != null
                  && t.GetMethod("BtnRecalcNow_Click", any, new[] { typeof(object), typeof(RoutedEventArgs) }) != null,
                "F5/Esc handling exists (Page_PreviewKeyDown → HandleNestShortcut → ExecuteNestShortcut), stop and input-change restart are separate");
            check(!(bool)NestSmokeData.Invoke(page, "RequestUserStop")!, "Esc/Stop does nothing when no calculation runs");
            NestSmokeData.Invoke(page, "ExecuteNestShortcut", NestShortcut.Stop);   // ei viska
            check(NestRunStatus.ShortcutFor(true, false, false, false, false, false, true, false) == NestShortcut.Recalculate
                  && NestRunStatus.ShortcutFor(false, true, false, false, false, true, true, false) == NestShortcut.None
                  && NestRunStatus.ShortcutFor(false, true, false, false, false, true, false, false) == NestShortcut.Stop,
                "F5 recalculates (also from a text box), Esc stops only outside a text box");

            // ── Inglise keel ──
            check(UiLanguage.Translate("Arvuta uuesti", "en") == "Recalculate"
                  && UiLanguage.Translate(badgeRecalc!.ToolTip as string ?? "", "en") == "Calculates the nesting again with the current data (F5)."
                  && UiLanguage.Translate(badgePrecise!.ToolTip as string ?? "", "en").Contains("Ctrl+F5 or Shift+F5")
                  && UiLanguage.Translate(stop!.ToolTip as string ?? "", "en") == "Cancels the calculation (Esc). The layout on screen stays as it is."
                  && UiLanguage.Translate("Otsin paigutust…", "en") == "Searching for a layout…"
                  && UiLanguage.Translate((page.FindName("BtnPreciseNest") as Button)?.ToolTip as string ?? "", "en").Contains("Shortcut: Ctrl+F5"),
                "new texts have English translations");
        }
        finally
        {
            NestSmokeData.FillRows(savedRows);
        }
    }
}
