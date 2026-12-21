using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.28 sõltumatu kontroll (paksus): vastasjuhtumid, mida rühma enda ThicknessSmoke ei kata. Masin on valitud (nagu päris töös, mitte tühi masin);
/// STEP-rida oma paksusega koos DXF-iga; projekti avamine seansis, kus on juba teine paksus valitud; vana projekt ilma paksuseta; marki vahetus pärast
/// paksuse valikut ja nesti eksport sellele järgnevalt (SkipFinalCheckPrompt sees); taastatud nesti detail paksusega 0. Sünteetilised detailid,
/// kliendifaile ei kasutata.
/// </summary>
sealed class ThicknessAdversarialSmoke : ISmokeSection
{
    public string Title => "thickness adversarial cases (2.7.28 independent check)";

    const string NoThickness = "— paksus —";
    const string GateMessage = "Mõnel real on paksus valimata: vali Kalkulatsioonis paksus.";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var addLoop = typeof(CalcPage).GetMethods(NestSmokeData.Private).FirstOrDefault(m => m.Name == "AddImportedPartsAsync");
        check(addLoop != null, "adversarial: CalcPage.AddImportedPartsAsync exists");
        if (addLoop == null) return;

        var savedRows = SharedState.CalcRows.ToList();
        var savedMachines = SharedState.Machines; var savedMaterials = SharedState.Materials; var savedSettings = SharedState.Settings;
        var savedHumanFactor = SharedState.HumanFactor;
        string savedMachine = SharedState.SelectedMachineId, savedGroup = SharedState.SelectedMaterialGroup, savedMark = SharedState.SelectedMaterialMark;
        string savedTemper = SharedState.SelectedMaterialTemper;
        double? savedThickness = SharedState.SelectedThicknessMm;
        using var log = NestSmokeData.TemporaryLog();
        SharedState.SelectedMachineId = string.Empty;
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        var rows = (ObservableCollection<CalcRowItem>)NestSmokeData.Get(calc, "_rows")!;
        rows.Clear();
        try
        {
            MaterialConfig Mat(string group, string mark, double thickness) => new() { Key = $"{group}__{mark}__{thickness:0.##}".ToLowerInvariant(), Name = $"{thickness:0.##} {mark}",
                Group = group, Mark = mark, ThicknessMm = thickness, Density = group == "alumiinium" ? 2.7 : 7.85, PricePerKg = 1.5 };
            SharedState.Machines = new List<MachineConfig>
            {
                new() { Id = "disc", Name = "8kW Disc", SetupTimeMin = 0.3, HourlyRate = 120, BedWidthMm = 3000, BedHeightMm = 1500, Enabled = true, Visible = true },
                new() { Id = "star", Name = "Star 12", SetupTimeMin = 0.3, HourlyRate = 100, BedWidthMm = 3000, BedHeightMm = 1500, Enabled = true, Visible = true },
            };
            SharedState.Materials = new List<MaterialConfig> { Mat("must_teras", "S355", 5), Mat("must_teras", "S355", 6), Mat("must_teras", "S355", 8), Mat("must_teras", "S355", 10),
                Mat("must_teras", "S235", 5), Mat("must_teras", "S235", 6), Mat("must_teras", "S235", 8), Mat("alumiinium", "AlMg3", 5), Mat("alumiinium", "AlMg3", 8) };
            SharedState.Settings = new AppSettings { OperatorHourlyRate = 0, OverheadPct = 10, MarginPct = 20, TotalTimeInPrice = false, ShowPricing = true };
            SharedState.SelectedMaterialTemper = string.Empty;
            SharedState.SelectedMaterialGroup = "Must teras"; SharedState.SelectedMaterialMark = "S355"; SharedState.SelectedThicknessMm = null;

            var groupCombo = (ComboBox)calc.FindName("CbMaterialGroup")!;
            var markCombo = (ComboBox)calc.FindName("CbMaterialMark")!;
            var thicknessCombo = (ComboBox)calc.FindName("CbMaterialVariant")!;
            string Selected() => thicknessCombo.SelectedItem as string ?? "";
            string Shared() => SharedState.SelectedThicknessMm?.ToString() ?? "none";
            string Th() => string.Join("/", rows.Select(r => r.Thickness));

            SharedState.SelectedMachineId = "disc";                 // a machine is chosen, as in real work: every change recalculates the rows
            calc.OnConfigLoaded();
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && (markCombo.SelectedItem as string) == "S355",
                $"adversarial: machine chosen, configuration loaded: the thickness stays unselected ('{Selected()}', shared {Shared()})");

            // ── A1. STEP row (own thickness 6) beside a DXF row; grade change after the choice ───────────────────────────────
            var failed = new List<(string File, string Error)>();
            var mixed = new List<(string File, DxfParseResult Result)> { Parsed("D-01", 1), ParsedStep("T-01", 2, 6) };
            var task = Start(addLoop, calc, mixed, failed);
            NestSmokeData.PumpUntil(() => task.IsCompleted, 60);
            var dxf = rows.FirstOrDefault(r => r.Name == "D-01"); var step = rows.FirstOrDefault(r => r.Name == "T-01");
            check(task.IsCompletedSuccessfully && dxf != null && step != null && dxf.Thickness == 0 && step.Thickness == 6 && Selected() == NoThickness && SharedState.SelectedThicknessMm == null,
                $"A1 STEP+DXF import with nothing selected: DXF row 0, STEP row keeps its own 6 mm, the combo stays unselected ({Th()}, '{Selected()}')");
            if (dxf == null || step == null) return;
            check(dxf.UnitPrice == 0, $"A1 the DXF row without a thickness has no price ({dxf.UnitPrice})");
            thicknessCombo.SelectedItem = "8 mm";
            check(dxf.Thickness == 8 && step.Thickness == 6 && SharedState.SelectedThicknessMm == 8,
                $"A1 choosing 8 mm fills the DXF row only, the STEP row keeps 6 mm ({Th()})");
            check(dxf.UnitPrice > 0, $"A1 control: the DXF row is priced once 8 mm is chosen (machine chosen) ({dxf.UnitPrice})");
            // A11. The thickness combo's border is a theme resource in the XAML (ThemeService swaps palettes at run time): after the
            // red-border/hint cycle it must be a resource reference again, not a frozen brush of the theme of that moment.
            check(thicknessCombo.ReadLocalValue(Control.BorderBrushProperty) is not Brush,
                $"A11 with a thickness chosen the combo's border is a theme resource again, not a frozen brush ({thicknessCombo.ReadLocalValue(Control.BorderBrushProperty)?.GetType().Name})");
            // 2.7.30 (Jüri 21.10, answer 20): S235 has 8 mm too – the chosen 8 mm stays; 10 mm (S355 only) is cleared on the grade change.
            markCombo.SelectedItem = "S235";
            check(Selected() == "8 mm" && SharedState.SelectedThicknessMm == 8 && dxf.Thickness == 8 && step.Thickness == 6,
                $"A1 grade change to a grade that has 8 mm: 8 mm stays on the DXF row, STEP row keeps 6 mm ({Th()}, '{Selected()}')");
            markCombo.SelectedItem = "S355";
            thicknessCombo.SelectedItem = "10 mm";
            markCombo.SelectedItem = "S235";
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && dxf.Thickness == 0 && step.Thickness == 6 && dxf.UnitPrice == 0,
                $"A1 grade change after the choice (10 mm, not in S235): combo unselected, DXF row 0 and unpriced, STEP row keeps 6 mm ({Th()}, '{Selected()}', shared {Shared()}, DXF price {dxf.UnitPrice})");
            thicknessCombo.SelectedItem = "5 mm";
            check(dxf.Thickness == 5 && step.Thickness == 6 && SharedState.SelectedThicknessMm == 5, $"A1 choosing 5 mm for S235 again: DXF 5, STEP 6 ({Th()})");
            markCombo.SelectedIndex = 0;                              // "— mark —"
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && dxf.Thickness == 0 && step.Thickness == 6,
                $"A1 back to the '— mark —' placeholder clears the choice as well ('{Selected()}', {Th()})");
            markCombo.SelectedItem = "S355";
            check(Selected() == "5 mm" && SharedState.SelectedThicknessMm == 5,
                $"A1 S355 chosen after the placeholder: the previous 5 mm comes back, it is in the S355 list (2.7.30) ('{Selected()}')");
            thicknessCombo.SelectedIndex = 0;
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null, "A1 the operator's '— paksus —': nothing chosen");

            // ── A4. Final check with the mixed rows, nothing selected, then selected ─────────────────────────────────────────
            var issues = FinalCheck.Evaluate(FinalCheckInputBuilder.Build(FinalCheckTrigger.ExportXlsx, FinalCheckInputBuilder.SelectionFromSharedState()));
            var req = issues.FirstOrDefault(i => i.Code == "REQ");
            check(req != null && req.RowIds.SequenceEqual(new[] { dxf.Id }) && issues.All(i => i.Code != "H4"),
                $"A4 nothing selected: REQ names the DXF row only (not the STEP row) and there is no false H4 ({string.Join(",", issues.Select(i => i.Code))}, rows {req?.RowIds.Count})");
            thicknessCombo.SelectedItem = "8 mm";
            issues = FinalCheck.Evaluate(FinalCheckInputBuilder.Build(FinalCheckTrigger.ExportXlsx, FinalCheckInputBuilder.SelectionFromSharedState()));
            check(issues.All(i => i.Code != "REQ" || !i.Message.Contains("paksus")), $"A4 8 mm selected, every row has a thickness: no thickness REQ error ({string.Join(",", issues.Select(i => i.Code))})");

            // ── A10. Configuration reload and settings change with a machine chosen: the choice, the STEP row and the prices stay ───────────────
            double priceBefore = dxf.UnitPrice;
            calc.OnConfigLoaded();
            check(Selected() == "8 mm" && SharedState.SelectedThicknessMm == 8 && dxf.Thickness == 8 && step.Thickness == 6 && (markCombo.SelectedItem as string) == "S355" && dxf.UnitPrice > 0,
                $"A10 configuration reload with a machine chosen keeps 8 mm, the STEP row's 6 mm and the price ('{Selected()}', mark '{markCombo.SelectedItem}', {Th()}, price {priceBefore} -> {dxf.UnitPrice})");
            calc.OnSettingsChanged();
            check(Selected() == "8 mm" && SharedState.SelectedThicknessMm == 8 && dxf.Thickness == 8 && step.Thickness == 6 && dxf.UnitPrice > 0,
                $"A10 settings change with a machine chosen keeps 8 mm, 6 mm of the STEP row and the price ('{Selected()}', {Th()}, price {dxf.UnitPrice})");

            // ── A2. Project opened in a session that has another thickness chosen, other machine chosen ───────────────────────────────
            // MainWindow order: rows, machine, group, mark, temper, thickness, then CalcPage.OnProjectLoaded.
            rows.Clear();
            rows.Add(Row("P-01", 5)); rows.Add(Row("P-02", 10));
            SharedState.SelectedMachineId = "star";
            SharedState.SelectedMaterialGroup = "Must teras"; SharedState.SelectedMaterialMark = "S355"; SharedState.SelectedMaterialTemper = string.Empty;
            SharedState.SelectedThicknessMm = 10;
            calc.OnProjectLoaded();
            check(Selected() == "10 mm" && SharedState.SelectedThicknessMm == 10 && rows[0].Thickness == 5 && rows[1].Thickness == 10 && (markCombo.SelectedItem as string) == "S355",
                $"A2 project opened while 8 mm was chosen and another machine selected: the saved 10 mm comes back, saved rows stay ('{Selected()}', shared {Shared()}, {Th()})");
            // The same with another grade than the session's (saved S235 5 mm).
            SharedState.SelectedMaterialMark = "S235"; SharedState.SelectedThicknessMm = 5; SharedState.SelectedMachineId = "disc";
            calc.OnProjectLoaded();
            check(Selected() == "5 mm" && SharedState.SelectedThicknessMm == 5 && (markCombo.SelectedItem as string) == "S235" && rows[0].Thickness == 5 && rows[1].Thickness == 10,
                $"A2 project with another grade (S235 5 mm): saved choice and rows restored ('{Selected()}', mark '{markCombo.SelectedItem}', {Th()})");

            // ── A3. Old project without a thickness while the session has one chosen ─────────────────────────────────────────────────
            thicknessCombo.SelectedItem = "8 mm";                     // the session chooses 8 mm (this overwrites the rows: they are the session's)
            rows.Clear();
            rows.Add(Row("O-01", 5)); rows.Add(Row("O-02", 10));
            SharedState.SelectedMaterialMark = "S355"; SharedState.SelectedThicknessMm = null;
            calc.OnProjectLoaded();
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && rows[0].Thickness == 5 && rows[1].Thickness == 10,
                $"A3 old project without a thickness opened over an 8 mm session: nothing chosen (not the session's 8 mm, not a row's), rows keep theirs ('{Selected()}', shared {Shared()}, {Th()})");
            issues = FinalCheck.Evaluate(FinalCheckInputBuilder.Build(FinalCheckTrigger.ExportXlsx, FinalCheckInputBuilder.SelectionFromSharedState()));
            check(issues.Any(i => i.Code == "REQ" && i.Level == FinalCheckLevel.Error && i.Message.Contains("paksus")), "A3 the final check asks for the thickness of the old project");

            // ── A5. Mark change in Calculation, then the nest export with the final check switched off ───────────────────────────────
            var page = new NestPage((INestingService)ctx.Services[typeof(INestingService)]);
            ctx.Exercise(page);
            var status = (TextBlock)page.FindName("TxtStatus")!;
            SharedState.SelectedMachineId = string.Empty;
            thicknessCombo.SelectedItem = "10 mm";                                         // 2.7.30: S235 has no 10 mm, so the grade change clears it
            NestSmokeData.FillRows(new[] { RowT("G-01", 10), RowT("G-02", 10) });        // the page's own row collection is SharedState.CalcRows
            check(rows.Count == 2 && rows.All(r => r.Thickness == 10), "A5 setup: two rows of 10 mm");
            var exportSheets = NestSmokeData.Shelf(SharedState.CalcRows.Select(r => r.ToNormalizedPart()).ToList());
            NestSmokeData.Set(page, "_sheets", exportSheets);
            SharedState.Settings.SkipFinalCheckPrompt = true;
            status.Text = "";
            bool ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXlsx)!;
            check(ready, $"A5 control: every row has 10 mm, the final check is off: the export gate lets it through ('{status.Text}')");
            markCombo.SelectedItem = "S235";                                              // the operator changes the grade in Calculation
            check(rows.All(r => r.Thickness == 0) && Selected() == NoThickness, $"A5 the grade change takes the rows' thickness away ({Th()})");
            status.Text = "";
            ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXlsx)!;
            check(!ready && status.Text.StartsWith(GateMessage), $"A5 Monitor XLSX export stops after the grade change although the layout still holds 10 mm parts ('{status.Text}')");
            status.Text = "";
            ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXml)!;
            check(!ready && status.Text.StartsWith(GateMessage), $"A5 XML export stops the same way ('{status.Text}')");
            status.Text = "";
            NestSmokeData.Invoke(page, "BtnBuildNest_Click", null, null);
            check(status.Text.StartsWith(GateMessage) || status.Text == "Detailide paksus on teadmata: vali Kalkulatsioonis paksus.",
                $"A5 building a nest stops with a thickness message, no solver exception ('{status.Text}')");
            thicknessCombo.SelectedItem = "8 mm";                                          // operator chooses again (S235 8 mm exists)
            check(rows.All(r => r.Thickness == 8), $"A5 the operator's new choice fills the rows ({Th()})");
            status.Text = "";
            ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXlsx)!;
            check(ready, $"A5 after the new choice the export gate lets it through again ('{status.Text}')");

            // ── A6. A restored layout whose placed part has no thickness while the rows have one ────────────────────────────────────────
            exportSheets[0].PlacedParts[0].Part.ThicknessMm = 0;
            status.Text = "";
            ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXlsx)!;
            check(!ready && status.Text.StartsWith(GateMessage), $"A6 a placed part with 0 mm stops the export although the rows have thickness ('{status.Text}')");
            exportSheets[0].PlacedParts[0].Part.ThicknessMm = double.NaN;
            status.Text = "";
            ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXml)!;
            check(!ready && status.Text.StartsWith(GateMessage), $"A6 a placed part with NaN thickness stops the export ('{status.Text}')");
            exportSheets[0].PlacedParts[0].Part.ThicknessMm = 8;

            // ── A7. English view of the gates ───────────────────────────────────────────────────────────────────────────────
            SharedState.Settings.Language = "en";
            rows[0].Thickness = 0;
            status.Text = "";
            ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXlsx)!;
            check(!ready && status.Text.StartsWith("Some rows have no thickness selected: select the thickness in Calculation."), $"A7 English export gate message ('{status.Text}')");
            SharedState.Settings.Language = "et";
            rows[0].Thickness = 8;

            // ── A8. A row of the nesting page's CAD import carries nothing of the program's own: chosen thickness or 0 ──────────────────────
            var imported = typeof(NestPage).GetMethod("ImportedPartThickness", NestSmokeData.Private)!;
            SharedState.SelectedThicknessMm = null;
            check((double)imported.Invoke(null, new object[] { 0.0 })! == 0 && (double)imported.Invoke(null, new object[] { double.NaN })! == 0 && (double)imported.Invoke(null, new object[] { -2.0 })! == 0,
                "A8 CAD into nesting without a choice gives 0 (a NaN or negative own thickness is not trusted as a choice)");

            // ── A12. The final check window with no thickness selected: the header says so, it does not print an empty value ──────────────────
            SharedState.SelectedThicknessMm = null;
            var noSelection = FinalCheckInputBuilder.Build(FinalCheckTrigger.Calculate, FinalCheckInputBuilder.SelectionFromSharedState());
            var noSelectionIssues = FinalCheck.Evaluate(noSelection);
            var noSelectionWindow = new FinalCheckWindow();
            noSelectionWindow.SetContent(FinalCheckContent.Create(noSelection, noSelectionIssues, null, FinalCheckMode.OnChange, null, null));
            string headerText = (noSelectionWindow.FindName("TxtHeader") as TextBlock)?.Text ?? "";
            check(headerText.Contains("Valitud paksus") && !headerText.Contains(":  mm") && !headerText.TrimEnd().EndsWith(": mm"),
                $"A12 final check window header without a selected thickness does not print an empty value ('{headerText}')");

            // ── A9. The program never picks a thickness: several full cycles, a settings change and a config reload in between ───────────────
            rows.Clear();
            SharedState.SelectedThicknessMm = null;
            SharedState.SelectedMachineId = "disc";
            groupCombo.SelectedItem = "Alumiinium";
            markCombo.SelectedItem = "AlMg3";
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null, $"A9 aluminium AlMg3 chosen: no thickness chosen ('{Selected()}')");
            calc.OnSettingsChanged(); calc.OnConfigLoaded();
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null, $"A9 settings change and configuration reload do not pick a thickness ('{Selected()}')");
            var oneRow = new List<(string File, DxfParseResult Result)> { Parsed("Z-01", 5) };
            task = Start(addLoop, calc, oneRow, failed);
            NestSmokeData.PumpUntil(() => task.IsCompleted, 60);
            check(rows.Count == 1 && rows[0].Thickness == 0 && Selected() == NoThickness, $"A9 import into aluminium without a choice: row 0 ({Th()}, '{Selected()}')");
            thicknessCombo.SelectedItem = "5 mm";
            check(Selected() == "5 mm" && SharedState.SelectedThicknessMm == 5 && rows[0].Thickness == 5, $"A9 setup: 5 mm chosen for aluminium AlMg3 ({Th()}, '{Selected()}', mark '{markCombo.SelectedItem}')");
            groupCombo.SelectedItem = "Must teras";
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && rows[0].Thickness == 0, $"A9 material group change after the choice takes it away ({Th()}, '{Selected()}')");
        }
        finally
        {
            SharedState.Settings = savedSettings;
            rows.Clear();                                              // before the machine is dropped: no recalculation of the leftover rows
            ((ComboBox)calc.FindName("CbMachine")!).SelectedIndex = -1;   // this page stays alive in the process: it must not recalculate later sections' rows
            ((ComboBox)calc.FindName("CbMaterialMark")!).SelectedIndex = 0;
            ((ComboBox)calc.FindName("CbMaterialGroup")!).SelectedIndex = 0;
            SharedState.Machines = savedMachines; SharedState.Materials = savedMaterials; SharedState.HumanFactor = savedHumanFactor;
            SharedState.SelectedMaterialGroup = savedGroup; SharedState.SelectedMaterialMark = savedMark; SharedState.SelectedMaterialTemper = savedTemper;
            SharedState.SelectedThicknessMm = savedThickness; SharedState.SelectedMachineId = savedMachine;
            rows.Clear();
            foreach (var r in savedRows) rows.Add(r);
        }
    }

    /// <summary>A parsed DXF as the importer returns it: no thickness (0).</summary>
    static (string File, DxfParseResult Result) Parsed(string name, int seed)
    {
        var rings = NestSmokeData.Rings(9000 + seed);
        double w = rings[0].Max(p => p.X), h = rings[0].Max(p => p.Y);
        return ($@"C:\synteetiline\{name}.dxf", new DxfParseResult { Part = new Part { Name = name, WidthMm = w, HeightMm = h, Quantity = 1,
            Outlines = rings, PerimeterMm = 2 * (w + h), PierceCount = rings.Count, SourceMeta = new Dictionary<string, object> { ["AreaMm2"] = w * h } } });
    }

    /// <summary>A STEP plate with its own thickness (what the STEP importer returns).</summary>
    static (string File, DxfParseResult Result) ParsedStep(string name, int seed, double ownThickness)
    {
        var rings = NestSmokeData.Rings(9500 + seed);
        double w = rings[0].Max(p => p.X), h = rings[0].Max(p => p.Y);
        return ($@"C:\synteetiline\{name}.step", new DxfParseResult { Part = new Part { Name = name, WidthMm = w, HeightMm = h, Quantity = 1, SourceType = "STEP", ThicknessMm = ownThickness,
            Outlines = rings, PerimeterMm = 2 * (w + h), PierceCount = rings.Count, SourceMeta = new Dictionary<string, object> { ["AreaMm2"] = w * h } } });
    }

    static CalcRowItem Row(string name, double thickness)
    {
        var row = NestSmokeData.Row(name, 5, 1);
        row.Thickness = thickness;
        return row;
    }

    static CalcRowItem RowT(string name, double thickness)
    {
        var row = NestSmokeData.Row(name, name.GetHashCode() & 0xff, 2);
        row.Thickness = thickness;
        return row;
    }

    static Task Start(MethodInfo method, CalcPage calc, List<(string File, DxfParseResult Result)> parsed, List<(string File, string Error)> failed)
        => (Task)method.Invoke(calc, method.GetParameters().Select(p => p.ParameterType.IsInstanceOfType(parsed) ? (object?)parsed
            : p.ParameterType.IsInstanceOfType(failed) ? failed : p.HasDefaultValue ? p.DefaultValue : null).ToArray())!;
}
