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
/// 2.7.28 (Jüri 09.10.2026): „paksust ei tohi vaikimisi valida”. Programm ei vali paksust kunagi ise: import ilma valikuta annab read paksusega 0 ja combo
/// jääb „— paksus —”; margi, materjali ja seisundi vahetus nullib valiku, kui uues valikus seda paksust ei ole (2.7.30: muidu jääb alles); operaatori valik täidab read; projekti avamine, seadete ja konfi uuesti
/// laadimine taastavad salvestatud valiku (andmed, mitte vaikevalik); vana projekt ilma paksuseta jääb valimata. Nestingu leht ei lase paksuseta
/// ridadega nestida ega eksportida – XLSX, XML, PDF ega DXF (ka siis, kui lõppkontrolli küsimus on välja lülitatud). Kliendifaile ei kasutata (sünteetilised detailid).
/// </summary>
sealed class ThicknessSmoke : ISmokeSection
{
    public string Title => "thickness is never chosen by the program (2.7.28)";

    const string NoThickness = "— paksus —";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var addLoop = typeof(CalcPage).GetMethods(NestSmokeData.Private).FirstOrDefault(m => m.Name == "AddImportedPartsAsync");
        check(addLoop != null, "CalcPage.AddImportedPartsAsync exists");
        if (addLoop == null) return;

        var savedRows = SharedState.CalcRows.ToList();
        var savedMachines = SharedState.Machines; var savedMaterials = SharedState.Materials; var savedSettings = SharedState.Settings;
        var savedHumanFactor = SharedState.HumanFactor;
        string savedMachine = SharedState.SelectedMachineId, savedGroup = SharedState.SelectedMaterialGroup, savedMark = SharedState.SelectedMaterialMark;
        string savedTemper = SharedState.SelectedMaterialTemper;
        double? savedThickness = SharedState.SelectedThicknessMm;
        using var log = NestSmokeData.TemporaryLog();
        // No selected machine: the CalcPage instances of earlier sections do not recompute the job time on every change (see NestSmokeData.FillRows).
        SharedState.SelectedMachineId = string.Empty;
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        var rows = (ObservableCollection<CalcRowItem>)NestSmokeData.Get(calc, "_rows")!;
        rows.Clear();
        try
        {
            MaterialConfig Mat(string group, string mark, double thickness) => new() { Key = $"{group}__{mark}__{thickness:0.##}".ToLowerInvariant(), Name = $"{thickness:0.##} {mark}",
                Group = group, Mark = mark, ThicknessMm = thickness, Density = group == "alumiinium" ? 2.7 : 7.85, PricePerKg = 1.5 };
            SharedState.Machines = new List<MachineConfig> { new() { Id = "disc", Name = "8kW Disc", SetupTimeMin = 0.3, HourlyRate = 120, BedWidthMm = 3000, BedHeightMm = 1500, Enabled = true, Visible = true } };
            SharedState.Materials = new List<MaterialConfig> { Mat("must_teras", "S355", 5), Mat("must_teras", "S355", 8), Mat("must_teras", "S355", 10),
                Mat("must_teras", "S235", 5), Mat("must_teras", "S235", 8), Mat("alumiinium", "AlMg3", 5), Mat("alumiinium", "AlMg3", 8) };
            SharedState.Settings = new AppSettings { OperatorHourlyRate = 0, OverheadPct = 10, MarginPct = 20, TotalTimeInPrice = false, ShowPricing = true };
            SharedState.SelectedMaterialTemper = string.Empty;
            SharedState.SelectedMaterialGroup = "Must teras"; SharedState.SelectedMaterialMark = "S355"; SharedState.SelectedThicknessMm = null;

            var groupCombo = (ComboBox)calc.FindName("CbMaterialGroup")!;
            var markCombo = (ComboBox)calc.FindName("CbMaterialMark")!;
            var thicknessCombo = (ComboBox)calc.FindName("CbMaterialVariant")!;
            string Selected() => thicknessCombo.SelectedItem as string ?? "";

            // ── 1. The combo is not filled by the program ───────────────────────────────────────────────────────────────
            calc.OnConfigLoaded();
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && (markCombo.SelectedItem as string) == "S355" && thicknessCombo.Items.Count == 4,
                $"configuration loaded with a material and no thickness: the thickness combo stays '{NoThickness}' (it used to pick the smallest, 5 mm): '{Selected()}', shared {SharedState.SelectedThicknessMm?.ToString() ?? "none"}, mark '{markCombo.SelectedItem}'");

            // ── 2. Import without a choice: rows 0 mm, the combo stays, the page says so ──────────────────────────────────
            check(new Part().ThicknessMm == 0 && new DxfParseResult().Part.ThicknessMm == 0, "a Part has no default thickness (it was 3): a DXF or a cleaned DWG part carries 0");
            var parsed = new List<(string File, DxfParseResult Result)> { Parsed("A-01", 1), Parsed("A-02", 2) };
            var failed = new List<(string File, string Error)>();
            var task = Start(addLoop, calc, parsed, failed);
            NestSmokeData.PumpUntil(() => task.IsCompleted, 60);
            check(task.IsCompletedSuccessfully && rows.Count == 2 && rows.All(r => r.Thickness == 0) && Selected() == NoThickness && SharedState.SelectedThicknessMm == null,
                $"import without a selected thickness: both rows get thickness 0, the combo stays '{NoThickness}' and nothing is chosen ({string.Join(", ", rows.Select(r => r.Thickness))}; '{Selected()}')");
            check(rows.All(r => !r.SourceMeta.ContainsKey(FinalCheckInputBuilder.SourceThicknessKey)),
                "import without a selected thickness: the rows carry no \"own thickness\" for the final check (it used to be a false 3 mm, so H4 warned)");
            // Jüri 03.11: punane on teema võti Theme.Named.DangerBrush (enne koodis Crimson – tumedas teemas tume punane tumedal taustal).
            static bool IsDanger(Brush? brush) => brush is SolidColorBrush b && Application.Current.TryFindResource("Theme.Named.DangerBrush") is SolidColorBrush danger && b.Color == danger.Color;
            check(IsDanger(thicknessCombo.BorderBrush) && thicknessCombo.ToolTip as string == "Vali paksus",
                "import without a selected thickness: the combo gets a red border and the hint 'Vali paksus'");
            var thicknessColumn = ((DataGrid)calc.FindName("PartsGrid")!).Columns.OfType<DataGridTextColumn>().First(c => (c.Header as string) == "Paksus mm");
            string format = ((System.Windows.Data.Binding)thicknessColumn.Binding).StringFormat;
            check(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, 0.0) == "—" && string.Format(System.Globalization.CultureInfo.InvariantCulture, format, 8.0) == "8"
                  && string.Format(System.Globalization.CultureInfo.InvariantCulture, format, 2.5) == "2.5",
                $"the thickness column shows '—' for 0 and the number otherwise (format '{format}')");

            // The import summary names the missing thickness (only when the summary is shown at all).
            var attention = new List<(string File, DxfParseResult Result)> { (@"C:\synteetiline\x.dxf", new DxfParseResult { Diagnostics = { new ImportDiagnostic(ImportSeverity.Warning, "T", "märkus") } }) };
            var summaryMissing = ((string Text, bool Serious)?)typeof(CalcPage).GetMethod("ImportSummary", NestSmokeData.Private)!.Invoke(null, new object[] { attention, new List<(string, string)>(), true });
            var summaryChosen = ((string Text, bool Serious)?)typeof(CalcPage).GetMethod("ImportSummary", NestSmokeData.Private)!.Invoke(null, new object[] { attention, new List<(string, string)>(), false });
            var summaryNone = typeof(CalcPage).GetMethod("ImportSummary", NestSmokeData.Private)!.Invoke(null, new object[] { new List<(string, DxfParseResult)>(), new List<(string, string)>(), true });
            check(summaryMissing is { } m1 && m1.Text.Contains("Paksus on valimata") && summaryChosen is { } m2 && !m2.Text.Contains("Paksus on valimata") && summaryNone == null,
                "the import summary says 'Paksus on valimata' while no thickness is selected; no summary when nothing needs attention");
            // 2.7.28 integrator (independent check): the new thickness line follows the language of the interface (the rest of this summary is older and Estonian).
            string summaryLanguage = SharedState.Settings.Language;
            try
            {
                SharedState.Settings.Language = "en";
                var summaryEnglish = ((string Text, bool Serious)?)typeof(CalcPage).GetMethod("ImportSummary", NestSmokeData.Private)!.Invoke(null, new object[] { attention, new List<(string, string)>(), true });
                check(summaryEnglish is { } m3 && m3.Text.Contains("The thickness is not selected") && !m3.Text.Contains("Paksus on valimata"),
                    "English interface: the import summary says 'The thickness is not selected', not the Estonian line");
            }
            finally { SharedState.Settings.Language = summaryLanguage; }

            // ── 3. The operator's choice fills the rows ──────────────────────────────────────────────────────────────────
            thicknessCombo.SelectedItem = "8 mm";
            check(SharedState.SelectedThicknessMm == 8 && rows.All(r => r.Thickness == 8) && !IsDanger(thicknessCombo.BorderBrush),
                "choosing 8 mm in the combo writes 8 mm into the rows, shares it and takes the red border away");

            // A row added with a choice made: that thickness; added without one: 0.
            NestSmokeData.Invoke(calc, "BtnAddRow_Click", null, new RoutedEventArgs());
            check(rows.Count == 3 && rows[2].Thickness == 8, "'Lisa rida' with 8 mm selected: the new row has 8 mm");

            // ── 4. 2.7.30 (Jüri 21.10, answer 20): a change of grade, material or temper keeps the previous thickness when the new selection has it;
            //       otherwise the thickness is cleared and the page says a new thickness must be chosen (5 mm steel and 5 mm aluminium are different prices) ──
            var notice = (TextBlock)calc.FindName("TxtThicknessNotice")!;
            markCombo.SelectedItem = "S235";
            check(Selected() == "8 mm" && SharedState.SelectedThicknessMm == 8 && rows.All(r => r.Thickness == 8) && (markCombo.SelectedItem as string) == "S235"
                  && notice.Visibility != Visibility.Visible,
                $"another grade (S235) that has 8 mm: the 8 mm stays ('{Selected()}', shared {SharedState.SelectedThicknessMm?.ToString() ?? "none"}, rows {string.Join("/", rows.Select(r => r.Thickness))})");
            markCombo.SelectedItem = "S355";
            thicknessCombo.SelectedItem = "10 mm";
            check(SharedState.SelectedThicknessMm == 10 && rows.All(r => r.Thickness == 10), "S355 10 mm chosen");
            markCombo.SelectedItem = "S235";
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && rows.All(r => r.Thickness == 0) && (markCombo.SelectedItem as string) == "S235",
                $"another grade (S235) without 10 mm: the thickness is cleared, the program does not pick another one ('{Selected()}', rows {string.Join("/", rows.Select(r => r.Thickness))})");
            check(notice.Visibility == Visibility.Visible && notice.ToolTip is string noticeTip && noticeTip.Contains("10 mm")
                  && IsDanger(thicknessCombo.BorderBrush),
                $"the cleared thickness is shown: 'Vali uus paksus' next to the red thickness combo names the previous 10 mm ('{notice.ToolTip}')");
            NestSmokeData.Invoke(calc, "BtnAddRow_Click", null, new RoutedEventArgs());
            check(rows.Count == 4 && rows[3].Thickness == 0, "'Lisa rida' without a selected thickness: the new row has 0 (it used to be 3)");
            thicknessCombo.SelectedItem = "5 mm";
            check(SharedState.SelectedThicknessMm == 5 && rows.All(r => r.Thickness == 5) && notice.Visibility != Visibility.Visible,
                "choosing 5 mm after the grade change fills all rows again and takes the notice away");
            groupCombo.SelectedItem = "Alumiinium";
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && rows.All(r => r.Thickness == 0),
                $"another material (aluminium): no thickness while the mark is not chosen ('{Selected()}', mark '{markCombo.SelectedItem}')");
            markCombo.SelectedItem = "AlMg3";
            check(Selected() == "5 mm" && SharedState.SelectedThicknessMm == 5 && rows.All(r => r.Thickness == 5) && notice.Visibility != Visibility.Visible,
                $"aluminium AlMg3 has 5 mm: the previous 5 mm comes back once the new selection is complete ('{Selected()}')");
            groupCombo.SelectedItem = "Must teras";
            markCombo.SelectedItem = "S355";
            check(Selected() == "5 mm" && SharedState.SelectedThicknessMm == 5, $"back to steel S355: 5 mm stays ('{Selected()}')");
            // "— paksus —" chosen by the operator is a choice: the next grade change has nothing to keep (the program does not choose).
            thicknessCombo.SelectedIndex = 0;
            markCombo.SelectedItem = "S235";
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && notice.Visibility != Visibility.Visible,
                "after the operator chose '— paksus —', a grade change keeps no thickness and shows no 'new thickness' notice");
            markCombo.SelectedItem = "S355";
            thicknessCombo.SelectedItem = "8 mm";
            check(SharedState.SelectedThicknessMm == 8 && rows.All(r => r.Thickness == 8), "8 mm chosen again");

            // The same grade picked again does not clear (a re-selection is not a change).
            markCombo.SelectedItem = "S355";
            check(Selected() == "8 mm" && SharedState.SelectedThicknessMm == 8, "the same grade selected again keeps the chosen thickness");

            // "— paksus —" chosen by the operator: no thickness and no stale value in the rows.
            thicknessCombo.SelectedIndex = 0;
            check(SharedState.SelectedThicknessMm == null && rows.All(r => r.Thickness == 0), "'— paksus —' chosen by the operator: no thickness, rows 0");
            thicknessCombo.SelectedItem = "8 mm";

            // ── 5. Restoring is data, not a default: configuration reload, settings change, project open ─────────────────────
            calc.OnConfigLoaded();
            check(Selected() == "8 mm" && SharedState.SelectedThicknessMm == 8 && rows.All(r => r.Thickness == 8) && (markCombo.SelectedItem as string) == "S355",
                $"configuration reload keeps the chosen 8 mm and the rows ('{Selected()}', shared {SharedState.SelectedThicknessMm?.ToString() ?? "none"}, mark '{markCombo.SelectedItem}')");
            calc.OnSettingsChanged();
            check(Selected() == "8 mm" && SharedState.SelectedThicknessMm == 8 && rows.All(r => r.Thickness == 8), "a settings change keeps the chosen 8 mm");

            // Project opened: the saved choice comes back and the saved row thicknesses stay (a row edited to another thickness is not overwritten).
            rows.Clear();
            rows.Add(Row("P-01", 5)); rows.Add(Row("P-02", 10));
            SharedState.SelectedMaterialGroup = "Must teras"; SharedState.SelectedMaterialMark = "S355"; SharedState.SelectedThicknessMm = 10;
            calc.OnProjectLoaded();
            check(Selected() == "10 mm" && SharedState.SelectedThicknessMm == 10 && rows[0].Thickness == 5 && rows[1].Thickness == 10,
                $"opening a project restores the saved 10 mm and leaves the saved row thicknesses alone ('{Selected()}', rows {rows[0].Thickness}/{rows[1].Thickness})");
            // An old project without a saved thickness: nothing is chosen, the rows keep their saved thicknesses.
            SharedState.SelectedThicknessMm = null;
            calc.OnProjectLoaded();
            check(Selected() == NoThickness && SharedState.SelectedThicknessMm == null && rows[0].Thickness == 5 && rows[1].Thickness == 10,
                $"an old project without a thickness stays unselected, the rows keep theirs ('{Selected()}', rows {rows[0].Thickness}/{rows[1].Thickness})");
            // A saved thickness the material has no entry of: nothing is invented.
            SharedState.SelectedThicknessMm = 12;
            calc.OnProjectLoaded();
            check(Selected() == NoThickness && rows[0].Thickness == 5, "a saved thickness without a material entry (12 mm): not replaced by another one");

            // ── 6. DXF rows and the final check: no false \"own thickness\" 3 mm, the file name pattern works ─────────────────────
            SharedState.HumanFactor = new HumanFactorConfig { FinalCheck = new HumanFactorFinalCheck { FilenamePatterns = new List<HumanFactorFilenamePattern> { new() { Regex = @"(\d+(?:[.,]\d+)?)\s*mm", Kind = "thickness" } } } };
            rows.Clear();
            SharedState.SelectedThicknessMm = null;
            calc.OnProjectLoaded();
            thicknessCombo.SelectedItem = "8 mm";
            var named = new List<(string File, DxfParseResult Result)> { Parsed("N-01", 11, @"C:\synteetiline\osa 5mm.dxf"), Parsed("N-02", 12, @"C:\synteetiline\osa.dxf") };
            task = Start(addLoop, calc, named, failed);
            NestSmokeData.PumpUntil(() => task.IsCompleted, 60);
            var withName = rows.FirstOrDefault(r => r.Name == "N-01"); var plain = rows.FirstOrDefault(r => r.Name == "N-02");
            check(task.IsCompletedSuccessfully && withName != null && plain != null && withName.Thickness == 8 && plain.Thickness == 8
                  && FinalCheckInputBuilder.MetaDouble(withName.SourceMeta, FinalCheckInputBuilder.SourceThicknessKey) == 5 && !plain.SourceMeta.ContainsKey(FinalCheckInputBuilder.SourceThicknessKey),
                "DXF import: the file name 'osa 5mm' gives the part's own thickness 5 mm (the pattern now works), a file without a thickness in its name carries none");
            var issues = FinalCheck.Evaluate(FinalCheckInputBuilder.Build(FinalCheckTrigger.Calculate, FinalCheckInputBuilder.SelectionFromSharedState()));
            var h4 = issues.FirstOrDefault(i => i.Code == "H4");
            check(h4 != null && h4.RowIds.SequenceEqual(new[] { withName!.Id }),
                $"the final check warns H4 only for the file whose name says 5 mm while the row is 8 mm, not for the other DXF row ({string.Join(", ", issues.Select(i => i.Code))})");
            check(issues.All(i => i.Code != "REQ" || !i.Message.Contains("paksus")), "the final check has no thickness REQ error when the thickness is chosen and every row has one");

            // The final check with a row without a thickness (the program did not choose one): REQ lists the row.
            plain!.Thickness = 0;
            issues = FinalCheck.Evaluate(FinalCheckInputBuilder.Build(FinalCheckTrigger.ExportXlsx, FinalCheckInputBuilder.SelectionFromSharedState()));
            var req = issues.FirstOrDefault(i => i.Code == "REQ");
            check(req != null && req.Level == FinalCheckLevel.Error && req.RowIds.Contains(plain.Id) && req.Message.Contains("paksus") && req.Message.Contains("N-02"),
                $"a row without a thickness is a REQ error that names the row ({req?.Message})");

            // ── 7. CAD into nesting: the chosen thickness or 0, never 3 ─────────────────────────────────────────────────────
            var nestType = typeof(NestPage);
            var imported = nestType.GetMethod("ImportedPartThickness", NestSmokeData.Private)!;
            SharedState.SelectedThicknessMm = null;
            double none = (double)imported.Invoke(null, new object[] { 0.0 })!;
            double own = (double)imported.Invoke(null, new object[] { 3.0 })!;
            SharedState.SelectedThicknessMm = 8;
            double chosen = (double)imported.Invoke(null, new object[] { 0.0 })!;
            double ownWins = (double)imported.Invoke(null, new object[] { 2.5 })!;
            check(none == 0 && chosen == 8 && own == 3 && ownWins == 2.5, $"CAD into nesting: no choice → 0, a choice → that thickness, a part's own thickness (BOX) stays (none {none}, chosen {chosen}, own {own}/{ownWins})");
            var rings = NestSmokeData.Rings(77);
            var split = MultiPartDxfDetector.Detect(new Part { Name = "S-77", Outlines = rings, WidthMm = rings[0].Max(p => p.X), HeightMm = rings[0].Max(p => p.Y), Quantity = 1 });
            check(split.Count > 0 && split.All(p => p.ThicknessMm == 0), "a DXF split by the multi-part detector carries 0 mm (the source's thickness), not 3");
            var dialogEmpty = new AddManualPartDialog(null); var dialogChosen = new AddManualPartDialog(8);
            check(((TextBox)dialogEmpty.FindName("TxtThickness")!).Text.Length == 0 && ((TextBox)dialogChosen.FindName("TxtThickness")!).Text == "8",
                "the manual part dialog has no '3' in the thickness field; it takes the operator's choice if there is one");

            // ── 8. Nesting and its exports stop with a clear message, not with a solver exception ─────────────────────────────
            var page = new NestPage((INestingService)ctx.Services[typeof(INestingService)]);
            ctx.Exercise(page);
            var status = (TextBlock)page.FindName("TxtStatus")!;
            const string message = "Mõnel real on paksus valimata: vali Kalkulatsioonis paksus.";
            SharedState.SelectedThicknessMm = 8;
            NestSmokeData.FillRows(new[] { RowT("G-01", 8), RowT("G-02", 0) });
            NestSmokeData.Invoke(page, "BtnBuildNest_Click", null, null);
            check(status.Text == message, $"nesting with one row at 0 mm (8 mm selected): the message 'Mõnel real on paksus valimata' instead of a solver error ('{status.Text}')");
            var exportSheets = NestSmokeData.Shelf(SharedState.CalcRows.Select(r => r.ToNormalizedPart()).ToList());
            NestSmokeData.Set(page, "_sheets", exportSheets);
            SharedState.Settings.SkipFinalCheckPrompt = true;     // the final check is switched off in the settings: the page's own gate still stops the export
            status.Text = "";
            bool ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXlsx)!;
            check(!ready && status.Text.StartsWith(message) && status.Text.Contains("G-02") && !status.Text.Contains("G-01"),
                $"export with a row at 0 mm stops with the same message, naming the row, although the final check is off ('{status.Text}')");
            ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXml)!;
            check(!ready, "the XML export stops the same way");
            // 2.7.30 (Jüri 21.10, answer 21): PDF and DXF check the thickness like XLSX and XML – the incomplete part does not go into a production file.
            string savedClient = SharedState.SelectedClientName;
            SharedState.SelectedClientName = "Test";
            foreach (var (handler, kind) in new[] { ("BtnExportPdf_Click", "PDF"), ("BtnExportDxf_Click", "DXF") })
            {
                status.Text = "";
                NestSmokeData.Invoke(page, handler, null, new RoutedEventArgs());
                check(status.Text.StartsWith(message) && status.Text.Contains("Eksport peatatud") && status.Text.Contains("G-02") && !status.Text.Contains("G-01")
                      && NestSmokeData.Get(page, "_statusKind") is StatusKind.Error,
                    $"{kind} export with a row at 0 mm stops before any dialog with a red message naming the row ('{status.Text}')");
            }
            var missingRow = SharedState.CalcRows.First(r => r.Name == "G-02");
            var calcGrid = (DataGrid)calc.FindName("PartsGrid")!;
            check(missingRow.ThicknessMissing && calcGrid.RowStyle?.Triggers.OfType<DataTrigger>().Any(t => (t.Binding as System.Windows.Data.Binding)?.Path.Path == nameof(CalcRowItem.ThicknessMissing)
                      && t.Setters.OfType<Setter>().Any(s => s.Property == Control.BorderBrushProperty && s.Value is DynamicResourceExtension rb && Equals(rb.ResourceKey, "Theme.Named.DangerBrush"))) == true,
                "the Calculation table marks a row without thickness red (row style on ThicknessMissing)");
            // A placed part without a thickness stops the export even when every Calculation row has one; complete data passes the gate.
            NestSmokeData.FillRows(new[] { RowT("G-01", 8), RowT("G-02", 8) });
            var placedWithout = NestSmokeData.Shelf(new List<Part> { RowT("G-01", 8).ToNormalizedPart(), RowT("N-09", 0).ToNormalizedPart() });
            NestSmokeData.Set(page, "_sheets", placedWithout);
            status.Text = "";
            bool stopped = (bool)NestSmokeData.Invoke(page, "StopForMissingThickness", "PDF eksport")!;
            check(stopped && status.Text.Contains("N-09") && !status.Text.Contains("G-0"), $"a placed part at 0 mm (Calculation complete) stops the export and is named ('{status.Text}')");
            NestSmokeData.Set(page, "_sheets", NestSmokeData.Shelf(SharedState.CalcRows.Select(r => r.ToNormalizedPart()).ToList()));
            stopped = (bool)NestSmokeData.Invoke(page, "StopForMissingThickness", "PDF eksport")!;
            check(!stopped, "every row and placed part has a thickness: the PDF/DXF gate lets the export go on");
            NestSmokeData.FillRows(new[] { RowT("G-01", 8), RowT("G-02", 0) });
            SharedState.SelectedClientName = savedClient;
            SharedState.Settings.SkipFinalCheckPrompt = false;
            SharedState.Settings.Language = "en";
            status.Text = "";
            NestSmokeData.Invoke(page, "BtnBuildNest_Click", null, null);
            check(status.Text == "Some rows have no thickness selected: select the thickness in Calculation.", $"the English message of the nesting gate ('{status.Text}')");
            SharedState.Settings.Language = "et";

            // ── 9. STEP 2D face: the text says there is no thickness and asks for one (English translated) ───────────────────────
            check(StepTexts.StatusSurface.Contains("vali paksus")
                  && UiLanguage.Translate(StepTexts.StatusSurface, "en") != StepTexts.StatusSurface && UiLanguage.Translate(StepTexts.StatusSurface, "en").Contains("select the thickness")
                  && UiLanguage.Translate(StepTexts.NoteSurface, "en") != StepTexts.NoteSurface && UiLanguage.Translate(StepTexts.NoteSurface, "en").Contains("no thickness is selected")
                  && StepTexts.NoteSurface.Contains("paksus on valimata") && StepTexts.NoteSurface.Contains("ainult 2D pind"),
                "STEP 2D face texts: Estonian asks to choose a thickness, both texts have an English translation");
            check(UiLanguage.Translate("Vali paksus", "en") == "Select the thickness" && UiLanguage.Translate("Vali paksus millimeetrites.", "en") == "Select the thickness in millimetres."
                  && UiLanguage.Translate("Vali uus paksus", "en") == "Select a new thickness",
                "the thickness hints have English translations");
        }
        finally
        {
            ((ComboBox)calc.FindName("CbMaterialMark")!).SelectedIndex = 0;
            ((ComboBox)calc.FindName("CbMaterialGroup")!).SelectedIndex = 0;
            SharedState.Settings = savedSettings; SharedState.Machines = savedMachines; SharedState.Materials = savedMaterials; SharedState.HumanFactor = savedHumanFactor;
            SharedState.SelectedMaterialGroup = savedGroup; SharedState.SelectedMaterialMark = savedMark; SharedState.SelectedMaterialTemper = savedTemper;
            SharedState.SelectedThicknessMm = savedThickness; SharedState.SelectedMachineId = savedMachine;
            rows.Clear();
            foreach (var r in savedRows) rows.Add(r);
        }
    }

    /// <summary>A parsed DXF as the importer returns it: no thickness (0).</summary>
    static (string File, DxfParseResult Result) Parsed(string name, int seed, string? file = null)
    {
        var rings = NestSmokeData.Rings(8000 + seed);
        double w = rings[0].Max(p => p.X), h = rings[0].Max(p => p.Y);
        return (file ?? $@"C:\synteetiline\{name}.dxf", new DxfParseResult { Part = new Part { Name = name, WidthMm = w, HeightMm = h, Quantity = 1, MaterialKey = "S355",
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
