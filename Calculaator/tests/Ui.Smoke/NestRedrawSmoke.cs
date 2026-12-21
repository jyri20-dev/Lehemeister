using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.17 (U4) nestingu vahetulemuse ümberjoonistus. 27.10 disain: detailisalv on eemaldatud – kontrollitakse paigutatud koguseid rea
/// kaupa (vasaku nimekirja loendur), mitte salve kaarte. 2.7.16: iga vahetulemus (ShowPendingProgress → RefreshSheetList) ehitas detailisalve
/// nullist (rea kohta kaks kontuuride süvakoopiat, eelvaate geomeetria, kõigi paigutatud detailide läbikäik) ja mõlemad loendid lõid
/// kõik kaardid uuesti: 150 rea / 1500 detailiga 0,75–2,3 s + paigutuskäik, 1175 rea / 11 750 detailiga 3,8–10,2 s + paigutuskäik.
/// Kontrollitakse sünteetilise lehega (päris NestPage, aknata): salve sisu ja arvud on samad mis 2.7.16 loendusel, vahetulemusel salve
/// ei ehitata ümber (samad kirjed, samad eelvaated), ridade muutus jõuab salve, loendid loovad ainult nähtavad kaardid, ajapiirid.
/// </summary>
sealed class NestRedrawSmoke : ISmokeSection
{
    public string Title => "nesting page intermediate redraw and placed counts (2.7.17 U4, 27.10 disain)";

    /// <summary>The 2.7.16 count: CountPlacedPartsFor + AreSamePart, one scan of every placed part per row.</summary>
    static int ReferencePlaced(Part row, IReadOnlyList<NestSheet> sheets) => sheets.Sum(sheet => Math.Max(1, sheet.RepeatCount) * sheet.PlacedParts.Count(pp =>
        string.Equals(pp.Part.Name?.Trim(), row.Name?.Trim(), StringComparison.OrdinalIgnoreCase) && Math.Abs(pp.Part.WidthMm - row.WidthMm) < 0.1
        && Math.Abs(pp.Part.HeightMm - row.HeightMm) < 0.1 && Math.Abs(pp.Part.ThicknessMm - row.ThicknessMm) < 0.1));

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var savedRows = SharedState.CalcRows.ToList();
        var savedSheets = SharedState.NestSheets;
        var savedMachines = SharedState.Machines;
        var savedMaterials = SharedState.Materials;
        string savedMachineId = SharedState.SelectedMachineId;
        double? savedThickness = SharedState.SelectedThicknessMm;
        using var log = NestSmokeData.TemporaryLog();
        try
        {
            SharedState.Machines = new List<MachineConfig> { new() { Id = "smoke-redraw", Name = "Smoke", HourlyRate = 100, BedWidthMm = 3000, BedHeightMm = 1500, Enabled = true, Visible = true } };
            SharedState.Materials = new List<MaterialConfig> { new() { Key = "must_teras__s355__10", Name = "10 S355", Group = "must_teras", Mark = "S355", ThicknessMm = 10, Density = 7.85, PricePerKg = 1.2 } };
            SharedState.SelectedMachineId = "smoke-redraw";
            SharedState.SelectedThicknessMm = 10;
            SharedState.NestSheets = Array.Empty<NestSheet>();
            // Limits: the 2.7.17 target is 300 ms (150 rows) and 1,5 s (1175 rows) on an ordinary PC – measured 90 ms and 75 ms here,
            // 220–360 ms when the PC is fully loaded by other work. 2.7.16 needed 1,1–2,2 s and 11–18 s. The 150-row guard is
            // twice the target so that a loaded build machine does not fail the suite.
            Scenario(ctx, check, rowCount: 150, copies: 10, limitMs: 600, contents: true);
            Scenario(ctx, check, rowCount: 1175, copies: 10, limitMs: 1500, contents: false);
        }
        finally
        {
            SharedState.CalcRows.Clear();
            foreach (var r in savedRows) SharedState.CalcRows.Add(r);
            SharedState.NestSheets = savedSheets;
            SharedState.Machines = savedMachines;
            SharedState.Materials = savedMaterials;
            SharedState.SelectedMachineId = savedMachineId;
            SharedState.SelectedThicknessMm = savedThickness;
        }
    }

    /// <summary>Opens a NestPage off-screen the way the app does (Loaded, placed counts, layout) and returns the time in ms.</summary>
    static double OpenPage(SmokeContext ctx)
    {
        var page = (NestPage)ctx.Make(typeof(NestPage))!;
        var host = new OffscreenSource { RootVisual = page };
        var watch = Stopwatch.StartNew();
        ctx.Exercise(page);
        var size = new Size(1600, 1000);
        page.Measure(size); page.Arrange(new Rect(size)); page.UpdateLayout();
        double ms = watch.Elapsed.TotalMilliseconds;
        host.RootVisual = null;
        return ms;
    }

    static void Scenario(SmokeContext ctx, Action<bool, string> check, int rowCount, int copies, double limitMs, bool contents)
    {
        string tag = $"{rowCount} rows / {rowCount * copies} parts";
        var rows = SharedState.CalcRows;
        var newRows = Enumerable.Range(0, rowCount).Select(i => NestSmokeData.Row($"R-{i:0000}", i, copies)).ToList();
        if (contents)
        {
            // Rows the 2.7.16 count treats specially: one name with two sizes, one name with sizes 0,05 mm apart (counted together).
            newRows[3].Name = newRows[2].Name;
            var near = NestSmokeData.Row(newRows[5].Name, 5, copies);
            near.Outlines = near.Outlines.Select(r => r.Select(p => new Point2D(p.X * 1.00005, p.Y)).ToList()).ToList();
            newRows.Add(near);
        }
        // The page's own cost of opening (XAML, templates, theme, Loaded, the first cards and their first previews) is the same with any
        // number of rows; it is measured on a job of eight rows so that the guard below limits only what the other rows add (and does
        // not depend on how busy this PC is or on what the first page of the run had to compile).
        NestSmokeData.FillRows(newRows.Take(8).ToList());
        double baselineMs = Enumerable.Range(0, 3).Min(_ => OpenPage(ctx));    // best of three: this PC is shared with other work, one slow open must not decide
        NestSmokeData.FillRows(newRows);

        // Opening the Nesting page (review round 1). 27.10 disain: the parts tray is gone – the page now only keeps the placed count per row
        // (RefreshAvailablePartsTray → PlacedCountFor) for the left parts list. (a) the first count on a page that is not shown yet,
        // (b) the page opened the normal way.
        var unopened = (NestPage)ctx.Make(typeof(NestPage))!;
        var fill = Stopwatch.StartNew();
        NestSmokeData.Invoke(unopened, "RefreshAvailablePartsTray");
        double fillMs = fill.Elapsed.TotalMilliseconds;
        check(fillMs < 1000, $"{tag}: the first placed-count refresh takes {fillMs:0} ms (limit 1000 ms)");

        double otherOpensMs = Enumerable.Range(0, 2).Min(_ => OpenPage(ctx));    // two more openings with all rows; the page used below is the third
        var open = Stopwatch.StartNew();
        var nest = (NestPage)ctx.Make(typeof(NestPage))!;
        double makeMs = open.Elapsed.TotalMilliseconds;                   // building the page object (XAML) is not part of opening it
        var source = new OffscreenSource { RootVisual = nest };
        open.Restart();
        ctx.Exercise(nest);                                               // Loaded → placed counts as when the page opens; layout, templates
        var size = new Size(1600, 1000);
        void Layout() { nest.Measure(size); nest.Arrange(new Rect(size)); nest.UpdateLayout(); }
        double openMs = Math.Min(open.Elapsed.TotalMilliseconds, otherOpensMs);
        check(openMs < baselineMs * 2 + 1500,
            $"{tag}: opening the Nesting page (Loaded, placed counts, layout) takes {openMs:0} ms at best of 3, the same page with eight rows {baselineMs:0} ms (limit: twice that plus 1500 ms, so a busy PC does not decide; building the page object {makeMs:0} ms is not counted)");
        check(nest.FindName("AvailablePartsTray") == null && nest.FindName("TxtTraySummary") == null,
            $"{tag}: 27.10 disain – the parts tray and its summary are no longer on the Nesting page");
        var sheetsList = (ListBox)nest.FindName("SheetsList");
        int changes = 0;
        nest.PlacedCountsChanged += () => changes++;
        var rules = new NestRules(10, 10, true, true);
        var parts = rows.Select(r => r.ToNormalizedPart()).ToList();
        var full = NestSmokeData.Shelf(parts);
        int required = parts.Sum(p => p.Quantity);
        int Remaining() => rows.Sum(r => nest.PlacedCountFor(r) is int placed ? Math.Max(0, Math.Max(1, r.Quantity) - placed) : Math.Max(1, r.Quantity));

        if (contents)
            check(rows.All(r => nest.PlacedCountFor(r) == null), $"{tag}: the opened page has no layout, so no row shows a placed count");

        // Intermediate redraws exactly as ShowIntermediate → ShowPendingProgress does them during a run.
        NestSmokeData.Set(nest, "_runningRules", rules);
        NestSmokeData.Set(nest, "_isBusy", true);
        NestSmokeData.Set(nest, "_intermediateCount", 0);
        double Redraw(List<NestSheet> sheets)
        {
            NestSmokeData.Set(nest, "_pendingProgress", new NestProgress(sheets, sheets.Sum(s => s.PlacedParts.Count * Math.Max(1, s.RepeatCount)), required, TimeSpan.FromSeconds(1), "smoke"));
            var sw = Stopwatch.StartNew();
            NestSmokeData.Invoke(nest, "ShowPendingProgress");
            Layout();
            return sw.Elapsed.TotalMilliseconds;
        }
        bool CountsMatch(IReadOnlyList<NestSheet> sheets, out string firstWrong)
        {
            firstWrong = "";
            foreach (var row in rows)
            {
                var part = row.ToNormalizedPart();
                int? expected = part.WidthMm > 0 && part.HeightMm > 0 ? ReferencePlaced(part, sheets) : null;
                if (nest.PlacedCountFor(row) != expected)
                { firstWrong = $"{part.Name}: {nest.PlacedCountFor(row)?.ToString() ?? "–"}, expected {expected?.ToString() ?? "–"}"; return false; }
            }
            return true;
        }

        var half = NestSmokeData.Copy(full.Take(Math.Max(1, full.Count / 2)));
        if (contents) { half[0].RepeatCount = 3; half[0].PlacedParts[0].Part.Name = "  " + half[0].PlacedParts[0].Part.Name.ToLowerInvariant() + " "; }
        double first = Redraw(half);
        if (contents)
        {
            bool ok = CountsMatch(half, out string wrong);
            int leftNow = Remaining();
            check(ok && leftNow > 0 && leftNow < required && changes > 0,
                $"{tag}: after the first intermediate layout every row has the placed count the 2.7.16 scan gives (repeat ×3, same name in two sizes, name case) – {leftNow} of {required} left" + (ok ? "" : " – " + wrong));
        }
        // Best of five: the limit is the plan's target for an ordinary PC, and the suite also runs on loaded build machines.
        var times = new List<double>();
        for (int k = 0; k < 5; k++)
            times.Add(Redraw(NestSmokeData.Copy(k % 2 == 0 ? full : full.AsEnumerable().Reverse())));
        check(times.Min() < limitMs, $"{tag}: one intermediate redraw (ShowPendingProgress + layout pass) takes {times.Min():0} ms at best of 5 (limit {limitMs:0} ms; first layout {first:0} ms, then {string.Join(" / ", times.Select(t => t.ToString("0")))} ms)");
        int changesBefore = changes;
        Redraw(NestSmokeData.Copy(full));
        check(changes == changesBefore, $"{tag}: a redraw with the same counts does not notify the parts list again");
        if (contents)
        {
            bool ok = CountsMatch(full, out string wrong);
            check(ok && Remaining() == 0, $"{tag}: all placed – every row shows its full quantity placed" + (ok ? "" : " – " + wrong));
        }
        int sheetCards = NestSmokeData.Visuals(sheetsList).OfType<ListBoxItem>().Count();
        check(sheetsList.Items.Count == full.Count && sheetCards <= 40,
            $"{tag}: the sheet list builds only the visible cards ({sheetCards} of {sheetsList.Items.Count} sheet cards)");

        // The end of a run (BtnBuildNest_Click after the solver): stats, sheet list, placed counts, first sheet.
        NestSmokeData.Set(nest, "_isBusy", false);
        var final = NestSmokeData.Copy(full);
        var swFinal = Stopwatch.StartNew();
        NestSmokeData.Set(nest, "_sheets", (IReadOnlyList<NestSheet>)final);
        NestSmokeData.Set(nest, "_layoutRules", rules);
        NestSmokeData.Set(nest, "_currentSheetIdx", 0);
        NestSmokeData.Invoke(nest, "UpdateStats", required);
        NestSmokeData.Invoke(nest, "RefreshSheetList");
        NestSmokeData.Invoke(nest, "RefreshAvailablePartsTray");
        NestSmokeData.Invoke(nest, "DrawSheet", 0);
        Layout();
        double finalMs = swFinal.Elapsed.TotalMilliseconds;
        check(finalMs < limitMs * 2, $"{tag}: the final redraw (stats, sheet list, placed counts, sheet 1, layout) takes {finalMs:0} ms (limit {limitMs * 2:0} ms)");

        if (contents) RowChanges(check, nest, rows, final, copies, Layout);
        source.RootVisual = null;
        rows.Clear();
    }

    /// <summary>The placed counts follow the rows: quantity, name, new and removed rows; adding from the parts list places a deep copy with the
    /// row's values (27.10 disain: „Lisa aktiivsele lehele” in the left list replaces the tray button).</summary>
    static void RowChanges(Action<bool, string> check, NestPage nest, System.Collections.ObjectModel.ObservableCollection<CalcRowItem> rows,
        List<NestSheet> sheets, int copies, Action layout)
    {
        void Refresh() { NestSmokeData.Invoke(nest, "RefreshAvailablePartsTray"); layout(); }

        var row = rows.First(r => r.Name == "R-0010");
        row.Quantity = copies + 2;
        row.UnitPrice = 12.34;
        row.CutTimeMin = 5.6;
        Refresh();
        check(nest.PlacedCountFor(row) == copies, "placed counts: a changed row quantity keeps the placed count (the list shows it against the new quantity)");

        // Placing from the parts list: the placed part is a deep copy with the row's current values.
        var sheet = sheets[^1];
        NestSmokeData.Set(nest, "_currentSheetIdx", sheets.Count - 1);
        int before = sheet.PlacedParts.Count;
        nest.AddRowToActiveSheet(row);
        layout();
        var placed = sheet.PlacedParts.Count == before + 1 ? sheet.PlacedParts[^1] : null;
        check(placed != null && placed.Part.Name == "R-0010" && placed.Part.UnitPrice == 12.34 && placed.Part.CutTimeMin == 5.6 && !ReferenceEquals(placed.Part.Outlines, row.Outlines)
              && placed.Part.Outlines.Count == row.Outlines.Count && !ReferenceEquals(placed.Part.Outlines[0], row.Outlines[0])
              && placed.Part.Outlines[0].Zip(row.Outlines[0]).All(p => p.First.X == p.Second.X && p.First.Y == p.Second.Y)
              && nest.PlacedCountFor(row) == copies + 1,
            "parts list: a part added to the active sheet is a deep copy with the row's values; the row then shows one more placed"
            + (placed == null ? $" – nothing was placed ({((TextBlock)nest.FindName("TxtStatus")).Text})" : ""));

        var renamed = rows.First(r => r.Name == "R-0011");
        renamed.Name = "Uus nimi";
        var added = NestSmokeData.Row("Lisatud rida", 8888, 4);
        rows.Add(added);
        var removedRow = rows.First(r => r.Name == "R-0013");
        rows.Remove(removedRow);
        Refresh();
        check(nest.PlacedCountFor(renamed) == 0 && nest.PlacedCountFor(added) == 0 && nest.PlacedCountFor(removedRow) == null,
            "placed counts: renamed, added and removed rows are followed (a renamed row no longer matches its placed parts, as in 2.7.16)");
    }
}
