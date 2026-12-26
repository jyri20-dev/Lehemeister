using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.16 (w2-check-ui) lõppkontroll kasutajaliideses (D7, spetsifikatsiooni ptk 5): nupp „✔ Arvuta” on tööriistaribal ja seotud
/// käsitlejaga; FinalCheckWindow on loodav, laotav ja näitab sünteetilise sisendiga materjali ja paksust suure kirjaga; värav
/// (FinalCheckGate.TestDecision) avab esimesel korral, sama sõrmejäljega mitte, paksuse muutusel jälle, vigase sisendi korral keeldub;
/// aknata ja testiotsuseta laseb kohe edasi ilma sisendita ja kinnituseta, sisendi koostamise viga unustab eelmise kinnituse;
/// BtnCalculate_Click ja BtnBuildNest_Click aknata lehel ei ava testihostis akent (lisamärkus p 6); NestSheets omistus hoiab
/// NestOrigin-i (H11) loendi vahetusel, 0 lehega nest ja „Tühjenda” (BtnClear_Click) kustutavad nesti ja päritolu SharedState'ist (integraator,
/// laine 2); tabel 1 mahub akna MinWidth-i; MainWindow registreerib FinalCheckHooks.Gate; import salvestab detaili enda paksuse ja
/// allika materjali; CalcPage.IsLttFirst star12 (tarnitud seaded) false, disc true; olemasolev LttCoverageWarning star12-le muutmata;
/// Kalkulatsiooni Exceli värav (EnsureExcelExportChecked) testiotsusega; projekti kinnituse ülevõtt; kõik uued tekstid on tõlgitud.
/// Faile ei kirjutata; SharedState taastatakse.
/// </summary>
sealed class FinalCheckSmoke : ISmokeSection
{
    public string Title => "final check (lõppkontroll): button, window, gate, hooks, texts";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var dxf = (IDxfImportService)ctx.Services[typeof(IDxfImportService)];
        var repo = (SettingsRepository)ctx.Services[typeof(SettingsRepository)];
        var shippedSettings = repo.LoadSettingsAsync().GetAwaiter().GetResult();

        // Eelmise seisu meeldejätmine: jaotis muudab SharedState'i ja väravat.
        var savedMachines = SharedState.Machines; var savedMaterials = SharedState.Materials; var savedSettings = SharedState.Settings;
        string savedMachineId = SharedState.SelectedMachineId, savedGroup = SharedState.SelectedMaterialGroup, savedMark = SharedState.SelectedMaterialMark;
        double? savedThickness = SharedState.SelectedThicknessMm; var savedRows = SharedState.CalcRows.ToList();
        var savedState = SharedState.FinalCheck; var savedPending = SharedState.PendingProject; var savedChange = SharedState.ProjectCutTimeChange;
        var savedHf = SharedState.HumanFactor; var savedSheets = SharedState.NestSheets; var savedOrigin = SharedState.NestOrigin;
        var savedBuilder = FinalCheckGate.InputBuilder; var savedDecision = FinalCheckGate.TestDecision;
        var savedGate = FinalCheckHooks.Gate; var savedManual = FinalCheckHooks.ManualOpen;
        try
        {
            SharedState.Settings = new AppSettings();
            SharedState.HumanFactor = null;
            SharedState.NestSheets = Array.Empty<NestSheet>();
            SharedState.NestOrigin = null;
            SharedState.FinalCheck = null;
            SharedState.PendingProject = null;
            SharedState.ProjectCutTimeChange = null;
            FinalCheckGate.TestDecision = null;
            FinalCheckGate.InputBuilder = null;

            // ── 1. Nupp „✔ Arvuta” tööriistaribal, käsitleja seotud (klõps jõuab väravani) ──
            SharedState.CalcRows.Clear();
            var calc = new CalcPage(dxf);
            ctx.Exercise(calc);
            var button = calc.FindName("BtnCalculate") as Button;
            var toolbar = button == null ? null : Ancestors(button).OfType<StackPanel>().FirstOrDefault(p => p.Children.Contains((UIElement)calc.FindName("BtnImportCad")));
            // 2.7.21+ (Jüri, compact toolbar): „✔ Arvuta” is still there (name, text, hint, handler) but Visibility=Collapsed in CalcPage.xaml;
            // the final check opens from the gates (→ Nesting, exports, quotes) and from the settings navigation button „Kalkulatsiooni kontroll”.
            // Confirmed by Jüri (2.7.27): the button stays hidden. His older notes (MUUDATUSTE_LOGI.md K3/D7, KONTROLL_JA_PIIRANGUD.md) still describe it as
            // visible; if he ever wants it back, revert CalcPage.xaml (Visibility="Collapsed") and this assertion together.
            check(button != null && button.Visibility == Visibility.Collapsed && (button.Content as string) == "✔ Arvuta" && toolbar != null
                  && button.ToolTip is string tip && tip.StartsWith("Arvuta kõik read ümber ja ava lõppkontroll"),
                "calculation toolbar: button BtnCalculate „✔ Arvuta” beside the CAD import button keeps its hint but is hidden (Visibility=Collapsed)");
            check(typeof(CalcPage).GetMethod("BtnCalculate_Click", BindingFlags.Instance | BindingFlags.NonPublic) != null
                  && XamlContains("CalcPage.xaml", @"x:Name=""BtnCalculate""[^>]*Click=""BtnCalculate_Click"""),
                "calculation toolbar: BtnCalculate is bound to BtnCalculate_Click in CalcPage.xaml");

            // Sünteetiline seadistus: disc (2.7.15 profiil, LTT esimene), üks materjal, valik SharedState-is.
            var disc = new MachineConfig { Id = "disc", Name = "Disc", Vendor = "TRUMPF", LttGroup = "TC30", LttPowerW = 8000, BedWidthMm = 3000, BedHeightMm = 1500 };
            var star12 = new MachineConfig { Id = "star12", Name = "Star 12", Vendor = "Bystronic", LttGroup = "TC30", LttPowerW = 8000 };
            var s355 = new MaterialConfig { Key = "must_teras__5__s355", Name = "5,0 S355J2+N", Group = "must_teras", Mark = "S355J2+N", ThicknessMm = 5, Density = 7.85, PricePerKg = 1.2 };
            var s355t6 = new MaterialConfig { Key = "must_teras__6__s355", Name = "6,0 S355J2+N", Group = "must_teras", Mark = "S355J2+N", ThicknessMm = 6, Density = 7.85, PricePerKg = 1.2 };
            SharedState.Machines = new List<MachineConfig> { disc, star12 };
            SharedState.Materials = new List<MaterialConfig> { s355, s355t6 };
            SharedState.SelectedMachineId = "disc";
            SharedState.SelectedMaterialGroup = s355.GroupLabel; SharedState.SelectedMaterialMark = s355.Mark; SharedState.SelectedThicknessMm = 5;
            void FillRows()
            {
                SharedState.CalcRows.Clear();
                SharedState.CalcRows.Add(new CalcRowItem { Id = "r1", Name = "Kronstein A", Width = 300, Height = 200, Thickness = 5, Quantity = 2, CutTimeMin = 1.2, WeightKg = 2.3, MaterialKey = s355.Key });
                SharedState.CalcRows.Add(new CalcRowItem { Id = "r2", Name = "Plaat B", Width = 500, Height = 250, Thickness = 5, Quantity = 3, CutTimeMin = 2.0, WeightKg = 4.9, MaterialKey = s355.Key });
            }
            FillRows();

            var calls = new List<(FinalCheckTrigger Trigger, string Codes)>();
            bool? answer = true;
            FinalCheckGate.TestDecision = (input, issues) => { calls.Add((input.Trigger, string.Join(",", issues.Select(i => i.Code)))); return answer; };
            button?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));   // puuduv nupp: kontroll ülal kukub, siin ei erindata
            check(calls.Count == 1 && calls[0].Trigger == FinalCheckTrigger.Calculate && SharedState.FinalCheck != null,
                $"„✔ Arvuta” click reaches the gate with the Calculate trigger and the test decision confirms (calls {calls.Count}, codes '{(calls.Count > 0 ? calls[0].Codes : "")}')");
            SharedState.FinalCheck = null;
            calls.Clear();
            // Since 2.7.19 (Jüri: the machine is always required) the page's recalculation without a machine or material in ITS combos (this page was built
            // before the machines above existed) resets the rows' computed times and weights to 0: the click did that, so the rows start fresh here.
            check(SharedState.CalcRows.All(r => r.CutTimeMin == 0 && r.WeightKg == 0),
                "„✔ Arvuta” click on a page without a machine resets the rows' computed cut time and weight (no stale values reach the check)");
            FillRows();

            // ── 2. Sisend rakenduse andmetest (SharedState valik) ──
            var built = FinalCheckInputBuilder.Build(FinalCheckTrigger.Calculate, FinalCheckInputBuilder.SelectionFromSharedState());
            check(built.MachineId == "disc" && built.MachineCode == "DISC" && built.SelectedMaterialKey == s355.Key && built.SelectedMaterialFound
                  && built.SelectedThicknessMm == 5 && built.SelectedMaterialThicknessMm == 5 && built.SelectedMaterialMark == "S355J2+N"
                  && built.Rows.Count == 2 && built.Rows[0].RowId == "r1" && built.Rows[0].Quantity == 2 && Math.Abs(built.Rows[0].CutTimeMin - 1.2) < 1e-9
                  && built.SourceOrder.SequenceEqual(new[] { "ltt", "calibration", "rules" }) && built.CutTimeProfile == "2.7.15"
                  && built.MachineBedWidthMm == 3000 && built.Nest == null && built.MachineTimeFieldsHash.Length == 16,
                $"input builder: machine, material, thickness, rows, source order and profile from the application state (profile {built.CutTimeProfile}, order {string.Join(",", built.SourceOrder)})");
            // Round 1 review (gas rule L7, Jüri 2.7.26: the operator chooses the gas, the program only suggests by material): real PricingService results keep
            // the selected gas, so the row's used gas always equals the selection and rule H14 („Valitud gaas ei sobi materjalile”) cannot fire from the app any more.
            // This pins that consequence (open question 7 of 2727_tests.md): if H14 is repurposed (selection differs from CutGasRecommendation.For), change this check with it.
            string savedCutGas = SharedState.SelectedCutGas;
            var firstRow = SharedState.CalcRows[0];
            try
            {
                var stainless = new MaterialConfig { Key = "roostevaba__5__1.4301", Name = "5,0 1.4301", Group = "roostevaba", Mark = "1.4301", ThicknessMm = 5, Density = 7.9, PricePerKg = 3.0 };
                var chosenO2 = FinestSteelCalculator.Infrastructure.Services.PricingService.Calculate(300, 200, 60000, 1000, 5, 2, 1, stainless, disc, SharedState.Settings!, null, null, "O2");
                var suggested = FinestSteelCalculator.Infrastructure.Services.PricingService.Calculate(300, 200, 60000, 1000, 5, 2, 1, stainless, disc, SharedState.Settings!, null, null, "");
                firstRow.LastResult = chosenO2;
                SharedState.SelectedCutGas = "O2";
                var l7 = FinalCheckInputBuilder.Build(FinalCheckTrigger.Calculate, FinalCheckInputBuilder.SelectionFromSharedState());
                check(CutGasRecommendation.For(stainless) == "N2" && suggested.CutGas == "N2" && chosenO2.CutGas == "O2"
                      && l7.Rows[0].GasMismatch == false && !FinestSteelCalculator.Core.Services.FinalCheck.Evaluate(l7).Any(i => i.Code == "H14"),
                    $"gas rule L7 and H14: stainless with the operator's O2 keeps O2 (suggestion N2, empty selection gives {suggested.CutGas}), the input builder sets no GasMismatch and H14 stays silent");
            }
            finally { firstRow.LastResult = null; SharedState.SelectedCutGas = savedCutGas; }

            SharedState.SelectedMaterialGroup = string.Empty;
            var noMaterial = FinalCheckInputBuilder.Build(FinalCheckTrigger.Calculate, FinalCheckInputBuilder.SelectionFromSharedState());
            SharedState.SelectedMaterialGroup = s355.GroupLabel;
            check(noMaterial.SelectedMaterialKey.Length == 0 && !noMaterial.SelectedMaterialFound
                  && FinestSteelCalculator.Core.Services.FinalCheck.Evaluate(noMaterial).Any(i => i.Code == "REQ" && i.Level == FinalCheckLevel.Error),
                "input builder: material not selected → empty key → REQ error");
            var sheets = new List<NestSheet> { new() { Width = 6000, Height = 2000, RepeatCount = 2, PlacedParts = { new PlacedPart { Part = SharedState.CalcRows[0].ToPart() } } },
                                               new() { Width = 3000, Height = 1500, RepeatCount = 1, PlacedParts = { new PlacedPart { Part = SharedState.CalcRows[1].ToPart() } } } };
            SharedState.NestSheets = sheets;
            SharedState.NestOrigin = new NestOrigin(sheets, "laser1", 6);
            var withNest = FinalCheckInputBuilder.Build(FinalCheckTrigger.BuildNest, FinalCheckInputBuilder.SelectionFromSharedState());
            // 2.7.21 (Jüri): sheet fit is judged against the SELECTED sheet sizes (SharedState primary/secondary/…), not against the sheets of the nest or the
            // human-factor default sheet: the default selection 3000×1500 is the largest known sheet here. Without a selection the nest's largest single
            // sheet by area (6000×2000, not the 6000×1500 envelope) is used as before.
            check(withNest.Nest is { PhysicalSheets: 3, MachineId: "laser1", ThicknessMm: 6 } && withNest.MaxSheetWidthMm == 3000 && withNest.MaxSheetHeightMm == 1500
                  && withNest.SelectedSheetFitCalculated && withNest.SelectedSheetFormats == "3000 × 1500 mm"
                  && FinestSteelCalculator.Core.Services.FinalCheck.Evaluate(withNest).Any(i => i.Code == "H11"),
                "input builder: nest → physical sheets (RepeatCount), origin machine/thickness (H11), largest sheet = the largest selected sheet (3000×1500)");
            string savedPrimary = SharedState.PrimarySheetSizeText; bool savedSecondary = SharedState.UseSecondarySheet; string savedSecondaryText = SharedState.SecondarySheetSizeText;
            try
            {
                SharedState.PrimarySheetSizeText = string.Empty;
                var noSelection = FinalCheckInputBuilder.Build(FinalCheckTrigger.BuildNest, FinalCheckInputBuilder.SelectionFromSharedState());
                SharedState.PrimarySheetSizeText = "3000x1500"; SharedState.SecondarySheetSizeText = "6000x2000"; SharedState.UseSecondarySheet = true;
                var twoSizes = FinalCheckInputBuilder.Build(FinalCheckTrigger.BuildNest, FinalCheckInputBuilder.SelectionFromSharedState());
                check(noSelection.MaxSheetWidthMm == 6000 && noSelection.MaxSheetHeightMm == 2000 && !noSelection.SelectedSheetFitCalculated
                      && twoSizes.MaxSheetWidthMm == 6000 && twoSizes.MaxSheetHeightMm == 2000 && twoSizes.SelectedSheetFitCalculated && twoSizes.SelectedSheetFormats == "3000 × 1500 mm / 6000 × 2000 mm",
                    "input builder: without selected sheets the nest's largest single sheet by area (6000×2000) is used; with two selected sizes the larger one and both formats");
            }
            finally { SharedState.PrimarySheetSizeText = savedPrimary; SharedState.UseSecondarySheet = savedSecondary; SharedState.SecondarySheetSizeText = savedSecondaryText; }
            // Loendi eksemplari vahetus (käsitsi paigutus, projekti taastamine – NestPage_additions ei puuduta päritolu): SharedState.NestSheets
            // kannab päritolu uuele loendile; tühi loend kustutab; päritoluta uus loend eeldab hetke valikut (disc, 5 mm → H11 ei teki).
            var replaced = sheets.ToList();
            SharedState.NestSheets = replaced;
            var afterReplace = FinalCheckInputBuilder.Build(FinalCheckTrigger.BuildNest, FinalCheckInputBuilder.SelectionFromSharedState());
            bool carried = afterReplace.Nest is { MachineId: "laser1", ThicknessMm: 6 } && ReferenceEquals(SharedState.NestOrigin?.Sheets, replaced);
            SharedState.NestSheets = Array.Empty<NestSheet>();
            bool cleared = SharedState.NestOrigin == null;
            SharedState.NestSheets = sheets;
            var assumed = FinalCheckInputBuilder.Build(FinalCheckTrigger.BuildNest, FinalCheckInputBuilder.SelectionFromSharedState());
            check(carried && cleared && assumed.Nest is { MachineId: "disc", ThicknessMm: 5 }
                  && !FinestSteelCalculator.Core.Services.FinalCheck.Evaluate(assumed).Any(i => i.Code == "H11"),
                "nest origin (H11): a replaced sheet list keeps the nesting machine/thickness, an empty list clears it, a list without an origin assumes the current selection");
            SharedState.NestSheets = Array.Empty<NestSheet>();
            SharedState.NestOrigin = null;

            // ── 3. Aken: loodav, laotav, paksus suure kirjaga (punane erinevusel), koguaeg, kontrollid, nupud ──
            var plain = new FinalCheckWindow();
            ctx.Exercise(plain);
            check(plain.Decision == null && !((Button)plain.FindName("BtnConfirm")).IsEnabled, "FinalCheckWindow: constructible without content; „Kinnita” disabled until content is set");
            var input = FinalCheckInputBuilder.Build(FinalCheckTrigger.Calculate, FinalCheckInputBuilder.SelectionFromSharedState());
            input.SelectedThicknessMm = 6;                                       // read 5 mm vs valitud 6 mm → H1 hoiatus, paksus punane
            input.SelectedMaterialThicknessMm = 6;
            input.ShowLegacyTime = true;
            input.CutTimeProfile = CutTimeProfile.V2716;                          // sünteetiline disc on võtmeta (2.7.15): võrdlusrida vajab 2.7.16 profiili
            foreach (var r in input.Rows) r.LegacyCutTimeMin = r.CutTimeMin * 1.5;
            var issues = FinestSteelCalculator.Core.Services.FinalCheck.Evaluate(input);
            var job = JobTimeService.For(null, SharedState.CalcRows, disc);
            var content = FinalCheckContent.Create(input, issues, null, FinalCheckMode.OnChange, job, new ProjectCutTimeChange(10, 12, 2, "2.7.15"));
            var window = new FinalCheckWindow();
            window.SetContent(content);
            var root = (FrameworkElement)window.Content;
            var source = new OffscreenSource { RootVisual = root };
            try
            {
                ctx.Exercise(root);
                var grid = (DataGrid)window.FindName("GridMaterials");
                var rows = grid.ItemsSource as IList<FinalCheckWindow.MaterialGroupRow>;
                var red = Application.Current.TryFindResource("Theme.Foreground.DC2626") as Brush;
                check(rows != null && rows.Count == 1 && rows[0].Material == "5,0 S355J2+N" && rows[0].Thickness == "5 mm" && rows[0].Rows == "2" && rows[0].Pieces == "5"
                      && rows[0].Weight == "19,3" && ReferenceEquals(rows[0].ThicknessBrush, red),
                    $"window table 1: one material group „5,0 S355J2+N” 5 mm, 2 rows, 5 parts, 19,3 kg, thickness red because the selected thickness is 6 mm ({rows?.Count} groups)");
                var bigThickness = VisualDescendants(grid).OfType<TextBlock>().FirstOrDefault(t => t.Text == "5 mm" && t.FontSize >= 20);
                check(bigThickness != null && bigThickness.FontWeight == FontWeights.Bold, "window table 1: the thickness is rendered in a large bold font");
                var narrow = new List<string>();
                var headers = VisualDescendants(grid).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().ToList();
                foreach (var column in grid.Columns)
                {
                    if (column.Header is not string text) continue;
                    var header = headers.FirstOrDefault(h => h.Column == column) ?? new System.Windows.Controls.Primitives.DataGridColumnHeader();
                    var typeface = new Typeface(header.FontFamily, header.FontStyle, header.FontWeight, header.FontStretch);
                    double width = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, header.FontSize, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace;
                    double needed = Math.Ceiling(width + header.Padding.Left + header.Padding.Right + header.BorderThickness.Left + header.BorderThickness.Right);
                    if (column.MinWidth < needed) narrow.Add($"'{text}' needs {needed:0} px (MinWidth {column.MinWidth:0})");
                }
                check(narrow.Count == 0 && grid.Columns.Count == 9, "window table 1: every column's MinWidth covers its header text" + (narrow.Count == 0 ? "" : ": " + string.Join("; ", narrow)));
                // Horisontaalset kerimist tabelil ei ole: veergude MinWidth summa peab mahtuma akna vähimasse laiusesse (raam, ääred, kerimisriba maha).
                var frame = SystemParameters.WindowNonClientFrameThickness;
                double clientW = window.MinWidth - Math.Max(16, frame.Left + frame.Right), clientH = window.MinHeight - Math.Max(40, frame.Top + frame.Bottom);
                root.Measure(new Size(clientW, clientH)); root.Arrange(new Rect(0, 0, clientW, clientH)); root.UpdateLayout();
                var scroller = Ancestors(grid).OfType<ScrollViewer>().First();
                double available = grid.ActualWidth - grid.BorderThickness.Left - grid.BorderThickness.Right
                                   - (scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 0 : SystemParameters.VerticalScrollBarWidth);
                // 2.7.26 (Jüri): the two wide technical columns („LTT tabel / PAR / kiht, v_GK” 200 px and „Allikate jaotus” 120 px) are Visibility=Collapsed,
                // so only the visible columns count: they fit the window's MinWidth without a horizontal scroll bar (which is still allowed as Auto).
                double minSum = grid.Columns.Where(c => c.Visibility == Visibility.Visible).Sum(c => c.MinWidth);
                var hidden = grid.Columns.Where(c => c.Visibility != Visibility.Visible).Select(c => c.Header as string).ToList();
                var gridScroll = VisualDescendants(grid).OfType<ScrollViewer>().FirstOrDefault();
                check(minSum <= available && hidden.Count == 2 && grid.Columns.Count == 9 && gridScroll != null && gridScroll.ComputedHorizontalScrollBarVisibility != Visibility.Visible,
                    $"window table 1 fits the window's MinWidth {window.MinWidth:0}: Σ visible column MinWidth {minSum:0} px ≤ {available:0} px available, the table has no horizontal scroll bar "
                    + $"(hidden columns: {string.Join(", ", hidden)}; table scrollable {gridScroll?.ScrollableWidth:0} px, page scrollable {scroller.ScrollableWidth:0} px)");

                var timeTable = (Grid)window.FindName("TimeTable");
                var timeLabels = timeTable.Children.OfType<TextBlock>().Where(t => Grid.GetColumn(t) == 0).Select(t => t.Text).ToList();
                check(timeLabels.Contains("Masina lõikeaeg") && timeLabels.Contains("Koguaeg") && timeLabels.Count >= 4,
                    $"window table 2: machine cutting time and TOTAL rows from JobTimeService (2.7.15 facade without human_factor.json): {string.Join(" | ", timeLabels)}");
                var legacyText = ((TextBlock)window.FindName("TxtLegacyTime")).Text;
                var changeText = ((TextBlock)window.FindName("TxtCutTimeChange")).Text;
                check(legacyText.StartsWith("2.7.15 aeg / uus aeg: 12,6 / 8,4 min (−33 %)") && changeText.Contains("vana 10,0 → uus 12,0 min") && changeText.Contains("+20 %"),
                    $"window table 2: „2.7.15 aeg / uus aeg” = Σ q·legacy vs Σ q·new, and the old project note (ptk 6.2) ('{legacyText}' | '{changeText}')");

                var boxes = VisualDescendants((StackPanel)window.FindName("IssuesPanel")).OfType<CheckBox>().ToList();
                var confirm = (Button)window.FindName("BtnConfirm");
                bool disabledBefore = !confirm.IsEnabled;
                check(issues.Any(i => i.Code == "H1" && i.Level == FinalCheckLevel.Warning) && boxes.Count == issues.Count(i => i.Level == FinalCheckLevel.Warning) && disabledBefore
                      && ((TextBlock)window.FindName("TxtStatus")).Text.Contains("Olen kontrollinud"),
                    $"window table 3: one „Olen kontrollinud” box per warning ({boxes.Count}), „Kinnita” disabled until they are ticked (issues: {string.Join(",", issues.Select(i => i.Code))})");
                foreach (var box in boxes) box.IsChecked = true;
                ((CheckBox)window.FindName("ChkSuppress")).IsChecked = true;
                check(confirm.IsEnabled && window.CanConfirm, "window: ticking every warning enables „Kinnita”");
                confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                check(window.Decision is { SuppressUntilChange: true, OverrideReason: null } d && d.AcknowledgedCodes.Contains("H1"),
                    "window: „Kinnita” returns the decision with the suppression tick and the acknowledged warning codes");
                check(((CheckBox)window.FindName("ChkSuppress")).Visibility == Visibility.Visible, "window: the suppression box is visible in the on_change mode");
            }
            finally { source.RootVisual = null; }

            // Režiim always: märkeruut peidetud (lisamärkus p 3). H9: „Kirjuta üle põhjendusega…” ja põhjendus otsuses.
            var always = new FinalCheckWindow();
            always.SetContent(FinalCheckContent.Create(input, issues, null, FinalCheckMode.Always, job, null));
            check(((CheckBox)always.FindName("ChkSuppress")).Visibility == Visibility.Collapsed, "window: the suppression box is hidden in the always mode");
            var blockedInput = FinalCheckInputBuilder.Build(FinalCheckTrigger.SendToNesting, FinalCheckInputBuilder.SelectionFromSharedState());
            blockedInput.Rows[0].ImportBlocked = true;
            var blockedIssues = FinestSteelCalculator.Core.Services.FinalCheck.Evaluate(blockedInput);
            var h9 = new FinalCheckWindow();
            h9.SetContent(FinalCheckContent.Create(blockedInput, blockedIssues, null, FinalCheckMode.OnChange, job, null));
            var overrideButton = (Button)h9.FindName("BtnOverride");
            check(blockedIssues.Any(i => i.Code == "H9" && i.Level == FinalCheckLevel.Error) && overrideButton.Visibility == Visibility.Visible && !((Button)h9.FindName("BtnConfirm")).IsEnabled,
                "window H9: the override button is shown and „Kinnita” stays disabled");
            overrideButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            // Lõppülevaatus 5.5: 1366×768 aknas (sisu 1120×708, nagu renderi harness) jääb kontrollide loend H9 ülekirjutuse paneeliga
            // nähtavaks – vähemalt 120 px, H9 rida loendi vaateaknas; tabelid 1–2 kerivad omaette ScrollVieweris.
            {
                var h9Root = (FrameworkElement)h9.Content;
                var h9Source = new OffscreenSource { RootVisual = h9Root };
                try
                {
                    h9Root.Measure(new Size(1120, 708)); h9Root.Arrange(new Rect(0, 0, 1120, 708)); h9Root.UpdateLayout();
                    var issuesScroll = (ScrollViewer)h9.FindName("IssuesScroll");
                    var issuesPanel = (StackPanel)h9.FindName("IssuesPanel");
                    var h9Row = issuesPanel.Children.OfType<Border>().FirstOrDefault(b => VisualDescendants(b).OfType<TextBlock>().Any(t => t.Text == "H9"));
                    double top = h9Row == null ? -1 : h9Row.TransformToAncestor(issuesScroll).Transform(new Point(0, 0)).Y;
                    var upperScroll = Ancestors((DataGrid)h9.FindName("GridMaterials")).OfType<ScrollViewer>().First();
                    check(issuesScroll.MinHeight >= 120 && issuesScroll.ActualHeight >= 120 && issuesScroll.ViewportHeight >= 100 && h9Row != null
                          && top >= 0 && top + 20 <= issuesScroll.ViewportHeight && !ReferenceEquals(upperScroll, issuesScroll)
                          && ((Border)h9.FindName("OverridePanel")).Visibility == Visibility.Visible,
                        $"window H9 at 1366×768 (content 1120×708): the checks list keeps ≥ 120 px with the override panel open (list {issuesScroll.ActualHeight:0} px, viewport {issuesScroll.ViewportHeight:0} px, H9 row at {top:0} px) and tables 1–2 scroll separately");
                }
                finally { h9Source.RootVisual = null; }
            }
            foreach (var box in VisualDescendants((StackPanel)h9.FindName("IssuesPanel")).OfType<CheckBox>()) box.IsChecked = true;
            var reasonBox = (TextBox)h9.FindName("TxtOverrideReason");
            var overrideConfirm = (Button)h9.FindName("BtnOverrideConfirm");
            overrideConfirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            bool refusedEmpty = h9.Decision == null;
            reasonBox.Text = "joonis kontrollitud käsitsi";
            overrideConfirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            check(((Border)h9.FindName("OverridePanel")).Visibility == Visibility.Visible && refusedEmpty && h9.Decision is { OverrideReason: "joonis kontrollitud käsitsi" },
                "window H9: an empty reason is refused, a written reason is returned in the decision");

            // Kaalupõhine inimfaktor (Defaults): lehe mahavõtu real vihje „detailid korjatakse paletilt …”, lehtede arv hinnanguline.
            SharedState.HumanFactor = HumanFactorConfig.Defaults();
            var weightedJob = JobTimeService.For(null, SharedState.CalcRows, disc);
            var weighted = new FinalCheckWindow();
            weighted.SetContent(FinalCheckContent.Create(input, issues, null, FinalCheckMode.OnChange, weightedJob, null));
            var weightedTable = (Grid)weighted.FindName("TimeTable");
            var unloadRow = weightedTable.Children.OfType<TextBlock>().Where(t => Grid.GetColumn(t) == 0).FirstOrDefault(t => t.Text == "Lehe mahavõtt");
            var unloadNote = unloadRow == null ? null : weightedTable.Children.OfType<TextBlock>().First(t => Grid.GetRow(t) == Grid.GetRow(unloadRow) && Grid.GetColumn(t) == 2);
            var unloadMin = unloadRow == null ? null : weightedTable.Children.OfType<TextBlock>().First(t => Grid.GetRow(t) == Grid.GetRow(unloadRow) && Grid.GetColumn(t) == 1);
            var sheetsNote = ((TextBlock)weighted.FindName("TxtSheetsNote")).Text;
            check(weightedJob is { SheetsEstimated: true } && unloadNote?.Text == HumanFactorModel.NotePickOnPallet && unloadMin?.Text == "–" && sheetsNote.StartsWith("≈ lehtede arv hinnanguline (3000×1500)"),
                $"window table 2 (weighted): pick_on_pallet hint instead of an empty 0 on the unload row, „≈ lehtede arv hinnanguline (<format>)” ('{sheetsNote}')");
            SharedState.HumanFactor = null;

            // ── 4. Värav testiotsusega: avab esimesel korral, sama sõrmejäljega mitte, paksuse muutusel jälle, vigase sisendiga keeldub ──
            calls.Clear();
            SharedState.FinalCheck = null;
            answer = true;
            bool first = FinalCheckGate.Ensure(null, FinalCheckTrigger.Calculate);
            bool second = FinalCheckGate.Ensure(null, FinalCheckTrigger.Calculate);
            check(first && second && calls.Count == 1 && SharedState.FinalCheck != null && FinalCheckGate.ConfirmedForCurrentInput,
                $"gate: the first Ensure(Calculate) asks the decision and confirms; the same input again asks nothing (calls {calls.Count})");
            SharedState.SelectedThicknessMm = 6;
            bool third = FinalCheckGate.Ensure(null, FinalCheckTrigger.Calculate);
            check(third && calls.Count == 2 && calls[1].Codes.Contains("H1"), $"gate: a thickness change opens again (H1 warning listed: '{calls[1 < calls.Count ? 1 : 0].Codes}')");
            SharedState.SelectedThicknessMm = 5;
            answer = false;
            SharedState.FinalCheck = null;
            bool back = FinalCheckGate.Ensure(null, FinalCheckTrigger.SendToNesting);
            check(!back && !FinalCheckGate.ConfirmedForCurrentInput, "gate: „Tagasi” (decision false) stops the action and confirms nothing");
            answer = true;
            SharedState.SelectedMaterialGroup = string.Empty;
            bool invalid = FinalCheckGate.Ensure(null, FinalCheckTrigger.Calculate);
            SharedState.SelectedMaterialGroup = s355.GroupLabel;
            check(!invalid && calls[^1].Codes.StartsWith("REQ"), "gate: invalid input (material not selected) → REQ error → refused even when the decision says confirm");
            // Sisendi koostamise viga: värav laseb edasi (true), kuid eelmine kinnitus ei jää kehtima (LastEnsure = null) – kutsujate vanad
            // küsimused (blokeeritud impordiread, LTT katvus, osaline nest) jäävad alles, sest praegust sisendit ei hinnatud.
            SharedState.FinalCheck = null;
            bool confirmedBefore = FinalCheckGate.Ensure(null, FinalCheckTrigger.Calculate) && FinalCheckGate.ConfirmedForCurrentInput;
            FinalCheckGate.InputBuilder = (t, j) => throw new InvalidOperationException("smoke: input builder failure");
            bool faulted = FinalCheckGate.Ensure(null, FinalCheckTrigger.SendToNesting);
            FinalCheckGate.InputBuilder = null;
            // 2.7.19 (Jüri): „Kontrolli sisendi viga peatab jätkamise” – a failing input builder now stops the action (Ensure = false, with an error box when a
            // window owns it) and, as before, forgets the previous confirmation. (2.7.16: let the action continue so the legacy questions stayed.)
            check(confirmedBefore && !faulted && FinalCheckGate.LastEnsure == null && !FinalCheckGate.ConfirmedForCurrentInput,
                "gate: an input builder failure stops the action and forgets the previous confirmation");
            FinalCheckGate.TestDecision = null;
            calls.Clear();
            int builds = 0;
            FinalCheckGate.InputBuilder = (t, j) => { builds++; return FinalCheckInputBuilder.Build(t, FinalCheckInputBuilder.SelectionFromSharedState(), j); };
            bool headless = FinalCheckGate.Ensure(null, FinalCheckTrigger.Calculate) && FinalCheckGate.Ensure(null, FinalCheckTrigger.ExportXlsx);
            FinalCheckGate.InputBuilder = null;
            check(headless && builds == 0 && FinalCheckGate.LastEnsure == null && !FinalCheckGate.ConfirmedForCurrentInput && Application.Current.MainWindow is not { IsLoaded: true },
                "gate: without a test decision and without a loaded owner window Ensure returns true at once, builds no input and confirms nothing");
            // Leht ilma aknata ei tohi peaakent varuks võtta (Nesting.Quality näitab peaakent ja kutsub eraldi lehe BtnBuildNest_Click-i).
            var pageOwner = typeof(CalcPage).GetProperty("FinalCheckOwner", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(new CalcPage(dxf));
            var nestOwner = typeof(NestPage).GetProperty("FinalCheckOwner", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Activator.CreateInstance(typeof(NestPage), ServiceLocator.Get<INestingService>()));
            check(pageOwner == null && nestOwner == null, "gate owner: a page outside a window passes null (its own window only), never Application.Current.MainWindow");

            // ── 4b. Testihost (lisamärkus p 6): „✔ Arvuta” ja „Tee nesting” aknata lehel ei ava ühtegi akent ──
            // Nesting.Quality kutsub eraldi NestPage'i BtnBuildNest_Click-i, samal ajal kui App-i peaaken võib olla nähtav; Ui.Smoke „calculation
            // grid” kutsub BtnCalculate_Click-i. Kumbki ei tohi testiotsuseta akent avada ega midagi kinnitada – muidu jääb komplekt modaalset ootama.
            int windowsBefore = Application.Current.Windows.Count;
            SharedState.FinalCheck = null;
            var calcNoWindow = new CalcPage(dxf);
            ctx.Exercise(calcNoWindow);
            typeof(CalcPage).GetMethod("BtnCalculate_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(calcNoWindow, new object?[] { null, null });
            check(Application.Current.Windows.Count == windowsBefore && FinalCheckGate.LastEnsure == null && SharedState.FinalCheck == null,
                "test host: BtnCalculate_Click on a page outside a window (no test decision) opens no window and confirms nothing");
            var nestNoWindow = new NestPage(new StubNestingService());
            ctx.Exercise(nestNoWindow);
            string nestLog = Path.Combine(Path.GetTempPath(), $"finalcheck_smoke_nest_{Guid.NewGuid():N}.log");
            typeof(NestPage).GetField("_activeNestLogFile", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(nestNoWindow, nestLog);
            ((TextBox)nestNoWindow.FindName("TxtSheetW")).Text = "3000"; ((TextBox)nestNoWindow.FindName("TxtSheetH")).Text = "1500";
            ((TextBox)nestNoWindow.FindName("TxtMargin")).Text = "10"; ((TextBox)nestNoWindow.FindName("TxtGap")).Text = "5";
            ((TextBox)nestNoWindow.FindName("TxtAllowedAngles")).Text = ""; ((CheckBox)nestNoWindow.FindName("ChkAllowMirror")).IsChecked = false;
            bool Busy() => (bool)typeof(NestPage).GetField("_isBusy", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(nestNoWindow)!;
            var buildNest = typeof(NestPage).GetMethod("BtnBuildNest_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
            try
            {
                // a) testiotsus „Tagasi”: värav on teel (päästik BuildNest) ja nestingut ei alustata.
                calls.Clear(); answer = false;
                FinalCheckGate.TestDecision = (i, iss) => { calls.Add((i.Trigger, string.Join(",", iss.Select(x => x.Code)))); return answer; };
                buildNest.Invoke(nestNoWindow, new object?[] { null, null });
                bool refused = !Busy() && calls.Count == 1 && calls[0].Trigger == FinalCheckTrigger.BuildNest && FinalCheckGate.LastEnsure is { Continued: false };
                // b) testiotsuseta: aknata leht läbib värava kohe, akent ei avane, nesting algab (asendusteenus → tühi tulemus) ja lõpeb.
                //    Enne on SharedState'is eelmine nest päritoluga (laser1, 6 mm): 0 lehte katkestuseta → tühi loend, päritolu kustub (H11 ei jää).
                FinalCheckGate.TestDecision = null;
                SharedState.NestSheets = sheets;
                SharedState.NestOrigin = new NestOrigin(sheets, "laser1", 6);
                buildNest.Invoke(nestNoWindow, new object?[] { null, null });
                bool started = Busy();
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (Busy() && wait.Elapsed.TotalSeconds < 15) { System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle); Thread.Sleep(10); }
                check(refused && started && !Busy() && Application.Current.Windows.Count == windowsBefore && FinalCheckGate.LastEnsure == null && SharedState.FinalCheck == null,
                    $"test host: BtnBuildNest_Click stops on „Tagasi” and, without a test decision, runs the nest without opening a window (busy {started}→{Busy()}, windows {Application.Current.Windows.Count - windowsBefore:+0;-0;0})");
                check(SharedState.NestSheets.Count == 0 && SharedState.NestOrigin == null
                      && FinalCheckInputBuilder.Build(FinalCheckTrigger.BuildNest, FinalCheckInputBuilder.SelectionFromSharedState()).Nest == null,
                    "nest origin (H11): a nest that ends with 0 sheets (not cancelled) leaves no NestOrigin for the empty list and no nest in the final check input");
                // c) „Tühjenda” (BtnClear_Click): lehe tühjendus jõuab SharedState'i – lõppkontroll ei näe enam vana nesti, päritolu kustub.
                SharedState.NestSheets = sheets;
                SharedState.NestOrigin = new NestOrigin(sheets, "laser1", 6);
                typeof(NestPage).GetField("_sheets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(nestNoWindow, sheets);
                typeof(NestPage).GetMethod("BtnClear_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(nestNoWindow, new object?[] { null, null });
                check(SharedState.NestSheets.Count == 0 && SharedState.NestOrigin == null
                      && FinalCheckInputBuilder.Build(FinalCheckTrigger.Calculate, FinalCheckInputBuilder.SelectionFromSharedState()).Nest == null
                      && Application.Current.Windows.Count == windowsBefore,
                    "nesting page „Tühjenda”: BtnClear_Click clears SharedState.NestSheets and NestOrigin, so the final check no longer reports the cleared nest");
            }
            finally { try { File.Delete(nestLog); } catch (Exception) { } }
            SharedState.NestSheets = Array.Empty<NestSheet>();
            SharedState.NestOrigin = null;

            // ── 5. MainWindow registreerib värava (FinalCheckHooks) ja sisendi koostaja; menüü „Töö → Lõppkontroll…” ──
            FinalCheckHooks.Gate = null; FinalCheckHooks.ManualOpen = null; FinalCheckGate.InputBuilder = null;
            var main = new MainWindow();
            ctx.Exercise(main);
            // 2.7.22 (Jüri): the „Töö” menu is gone; the manual final check opens from the settings navigation button „Kalkulatsiooni kontroll”
            // (group „Paigutus ja arvutus”, Click = MenuFinalCheck_Click → FinalCheckHooks.ManualOpen).
            main.EnterSettingsMode();
            var settingsNav = (StackPanel)main.FindName("SettingsNav");
            var menu = settingsNav.Children.OfType<Button>().FirstOrDefault(b => (b.Content as string) == "Kalkulatsiooni kontroll");
            check(FinalCheckHooks.Gate != null && FinalCheckHooks.ManualOpen != null && FinalCheckGate.InputBuilder != null,
                "MainWindow: FinalCheckHooks.Gate, ManualOpen and the calculation page input builder are registered after construction");
            int windowsBeforeManual = Application.Current.Windows.Count;
            bool shownInSettingsNav = menu != null && menu.Visibility == Visibility.Visible && settingsNav.Visibility == Visibility.Visible;
            menu?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));   // headless: no window, nothing confirmed
            // The button leaves the settings navigation for the Kalkulatsioon page (MenuFinalCheck_Click → SetActivePage(BtnKalkulatsioon)) and asks for the manual check.
            check(shownInSettingsNav && settingsNav.Visibility == Visibility.Collapsed && ((FrameworkElement)main.FindName("ProductionNav")).Visibility == Visibility.Visible
                  && FinalCheckHooks.Ensure(FinalCheckTrigger.QuoteSave) && Application.Current.Windows.Count == windowsBeforeManual && FinalCheckGate.LastEnsure == null,
                "MainWindow: the settings navigation button „Kalkulatsiooni kontroll” returns to Kalkulatsioon and opens nothing headlessly; FinalCheckHooks.Ensure(QuoteSave) passes headlessly");
            FinalCheckGate.InputBuilder = null;

            // ── 6. Import salvestab detaili enda paksuse ja allika materjali (H4, H20) ──
            var boxRow = new CalcRowItem { Name = "BOX", SourceType = "BOX", Thickness = 5 };
            var boxPart = new Part { Name = "BOX", SourceType = "BOX", ThicknessMm = 6, MaterialKey = "S235JR", SourceMeta = { ["box_material"] = "S235JR" } };
            typeof(CalcPage).GetMethod("StoreFinalCheckSourceMeta", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { boxRow, boxPart, @"C:\dxf\box.box" });
            check(FinalCheckInputBuilder.MetaDouble(boxRow.SourceMeta, "source_thickness_mm") == 6 && FinalCheckInputBuilder.MetaString(boxRow.SourceMeta, "source_material") == "S235JR",
                "import: a BOX row keeps its own thickness (6 mm) and material text in SourceMeta before the selected thickness overwrites the row");
            var patterns = new List<HumanFactorFilenamePattern> { new() { Regex = @"_([A-Z]+\d+[A-Z0-9+]*)_", Kind = "material" }, new() { Regex = @"_t(\d+(?:[.,]\d+)?)", Kind = "thickness" } };
            SharedState.HumanFactor = HumanFactorConfig.Defaults();
            SharedState.HumanFactor.FinalCheck.FilenamePatterns = patterns;
            var dxfRow = new CalcRowItem { Name = "D", SourceType = "DXF", Thickness = 5 };
            FinalCheckInputBuilder.StoreSourceMeta(dxfRow, 0, null, @"C:\dxf\det_S355J2_t2,5.dxf");
            var pdfRow = new CalcRowItem { Name = "P", SourceType = "PDF_ESTIMATE", Thickness = 5 };
            typeof(CalcPage).GetMethod("StoreFinalCheckSourceMeta", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { pdfRow,
                new Part { SourceType = "PDF_ESTIMATE", ThicknessMm = 8, SourceMeta = { ["estimate_only"] = true, ["suggested_material"] = "AISI 304" } }, null });
            SharedState.HumanFactor = null;
            check(FinalCheckInputBuilder.MetaString(dxfRow.SourceMeta, "source_material") == "S355J2" && FinalCheckInputBuilder.MetaDouble(dxfRow.SourceMeta, "source_thickness_mm") == 2.5
                  && FinalCheckInputBuilder.MetaDouble(pdfRow.SourceMeta, "source_thickness_mm") == 8 && FinalCheckInputBuilder.MetaString(pdfRow.SourceMeta, "source_material") == "AISI 304",
                "import: filename patterns (final_check.filename_patterns) give the material and thickness; a PDF estimate keeps its drawing thickness and material");
            var fromJson = new CalcRowItem { Id = "j", Name = "J", Thickness = 5, Quantity = 1,
                SourceMeta = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>("{\"source_thickness_mm\":4.5,\"dxf_insunits\":1,\"units_confirmed\":false,\"source_material\":\"S235\"}")! };
            SharedState.CalcRows.Add(fromJson);
            var fromProject = FinalCheckInputBuilder.Build(FinalCheckTrigger.Calculate, FinalCheckInputBuilder.SelectionFromSharedState()).Rows.Single(r => r.RowId == "j");
            SharedState.CalcRows.Remove(fromJson);
            check(fromProject.SourceThicknessMm == 4.5 && fromProject.DxfInches && fromProject.DxfUnitsUnconfirmed && fromProject.SourceMaterialText == "S235",
                "input builder: SourceMeta values read back from a project file (JsonElement) are understood");

            // ── 7. LTT katvus: IsLttFirst star12 (tarnitud seaded) false, disc true; staatiline LttCoverageWarning muutmata ──
            var statuses = new[] { CutTimeStatuses.Ltt, CutTimeStatuses.Calibrated };
            check(!CalcPage.IsLttFirst(star12, shippedSettings) && CalcPage.IsLttFirst(disc, shippedSettings) && !CalcPage.IsLttFirst(null, shippedSettings)
                  && CalcPage.IsLttFirst(disc, null) && !CalcPage.IsLttFirst(star12, new AppSettings { CutTimeSource = CutTimeSources.Calibration }),
                $"IsLttFirst: star12 with the shipped order false, disc true (shipped order star12 = {string.Join(",", CutTimeSources.Order(shippedSettings, star12))})");
            check(CalcPage.LttCoverageWarning(star12, statuses) == "1 detaili lõikeaeg ei ole TruTops LTT tabelist (LTT tabel importimata / rida puudub)",
                "LttCoverageWarning(star12, …) still warns unchanged (the filter lives at the call sites)");
            var noWarning = LttCoverageSuffix(star12, shippedSettings);
            var withWarning = LttCoverageSuffix(disc, shippedSettings);
            check(noWarning.Length == 0 && withWarning.Contains("ei ole TruTops LTT tabelist"),
                $"nesting export status: no LTT coverage suffix for star12, a suffix for disc ('{withWarning}')");

            // ── 8. Kalkulatsiooni Exceli värav: EnsureExcelExportChecked testiotsusega (päästik ExportExcel, otsus false → false) ──
            calls.Clear();
            SharedState.FinalCheck = null;
            answer = false;
            FinalCheckGate.TestDecision = (i, iss) => { calls.Add((i.Trigger, string.Join(",", iss.Select(x => x.Code)))); return answer; };
            var excelCalc = new CalcPage(dxf);
            bool excel = (bool)typeof(CalcPage).GetMethod("EnsureExcelExportChecked", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(excelCalc, null)!;
            check(!excel && calls.Count == 1 && calls[0].Trigger == FinalCheckTrigger.ExportExcel, "Excel export gate: Ensure(ExportExcel) with decision false → false");
            answer = true;
            bool excelOk = (bool)typeof(CalcPage).GetMethod("EnsureExcelExportChecked", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(excelCalc, null)!;
            check(excelOk && SharedState.FinalCheck != null && FinalCheckGate.ConfirmedForCurrentInput, "Excel export gate: decision true → confirmed and the LTT coverage popup is covered");
            FinalCheckGate.TestDecision = null;

            // ── 9. Projekti kinnitus: OnProjectLoaded võtab ootel projekti üle; uus projekt alustab kinnitamata ──
            var savedProjectState = new FinalCheckState { Fingerprint = "ABCDEF0123456789", ConfirmedAt = DateTime.Now, SuppressKey = "disc|k|5" };
            SharedState.PendingProject = new PendingProjectLoad(savedProjectState, "2.7.15");
            var projectCalc = new CalcPage(dxf);
            projectCalc.OnProjectLoaded();                                        // masin disc on olemas: read arvutatakse ümber (salvestatud 8,4 min)
            var change = SharedState.ProjectCutTimeChange;
            bool restored = ReferenceEquals(SharedState.FinalCheck, savedProjectState) && SharedState.PendingProject == null;
            bool changeOk = change == null || (Math.Abs(change.OldMin - 8.4) < 1e-9 && change.Rows == 2 && change.SavedModel == "2.7.15" && Math.Abs(change.NewMin / change.OldMin - 1) > 0.05);
            projectCalc.OnProjectLoaded();
            check(restored && changeOk && SharedState.FinalCheck == null && SharedState.ProjectCutTimeChange == null,
                $"project: OnProjectLoaded restores the saved confirmation once and compares the saved cut time with the recalculated one (ptk 6.2: {(change == null ? "within 5 %" : $"{change.OldMin:0.00} → {change.NewMin:0.00} min")}); a new project starts unconfirmed");
            check(FinalCheckInputBuilder.CutTimeModelOf(disc) == "2.7.15" && FinalCheckInputBuilder.CutTimeModelOf(null) == "",
                "project: ProjectFile.CutTimeModel = the selected machine's profile (disc without keys = 2.7.15)");
            var roundTrip = System.Text.Json.JsonSerializer.Deserialize<ProjectFile>(System.Text.Json.JsonSerializer.Serialize(new ProjectFile { FinalCheck = savedProjectState, CutTimeModel = "2.7.16" }));
            check(roundTrip?.FinalCheck?.Fingerprint == "ABCDEF0123456789" && roundTrip.CutTimeModel == "2.7.16"
                  && System.Text.Json.JsonSerializer.Deserialize<ProjectFile>("{\"Rows\":[]}")!.FinalCheck == null,
                "project file: FinalCheck and CutTimeModel round-trip through JSON; an old file without them reads as unconfirmed");

            // ── 10. Kõik uued tekstid on tõlgitud ──
            var texts = new List<string> { "✔ Arvuta", "Lõppkontroll...", "_Töö", "Lõppkontroll", "Olen kontrollinud", "Kinnita", "Tagasi", "Koguaeg", "Lehe mahavõtt" };
            var untranslated = texts.Where(t => UiLanguage.Translate(t, "en") == t).ToList();
            var fresh = new FinalCheckWindow();
            foreach (var element in LogicalDescendants(fresh).OfType<FrameworkElement>())
            {
                if (element is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text) && !tb.Name.StartsWith("Txt", StringComparison.Ordinal) && UiLanguage.Translate(tb.Text, "en") == tb.Text) untranslated.Add(tb.Text);
                if (element is ContentControl cc && cc.Content is string c && c.Length > 0 && UiLanguage.Translate(c, "en") == c) untranslated.Add(c);
                if (element.ToolTip is string tt && tt.Length > 0 && UiLanguage.Translate(tt, "en") == tt) untranslated.Add(tt);
                if (element is DataGrid dg) untranslated.AddRange(dg.Columns.Select(col => col.Header as string).Where(h => h != null && h != "kg" && UiLanguage.Translate(h, "en") == h)!);   // „kg” on mõlemas keeles sama
            }
            check(untranslated.Count == 0, "every static final check text has an English translation" + (untranslated.Count == 0 ? "" : ": " + string.Join(" | ", untranslated.Distinct())));
            check(UiLanguage.Translate("Ära näita selle projekti puhul, kuni materjal, paksus või masin muutub", "en") == "Do not show for this project until the material, thickness or machine changes"
                  && new FinalCheckIssue("H1", FinalCheckLevel.Warning, "et", "en", Array.Empty<string>()).TextFor("en") == "en",
                "final check texts: the suppression box is translated; issue messages come from Core in both languages");
        }
        finally
        {
            SharedState.Machines = savedMachines; SharedState.Materials = savedMaterials; SharedState.Settings = savedSettings;
            SharedState.SelectedMachineId = savedMachineId; SharedState.SelectedMaterialGroup = savedGroup; SharedState.SelectedMaterialMark = savedMark;
            SharedState.SelectedThicknessMm = savedThickness;
            SharedState.CalcRows.Clear(); foreach (var r in savedRows) SharedState.CalcRows.Add(r);
            SharedState.FinalCheck = savedState; SharedState.PendingProject = savedPending; SharedState.ProjectCutTimeChange = savedChange;
            SharedState.HumanFactor = savedHf; SharedState.NestSheets = savedSheets; SharedState.NestOrigin = savedOrigin;
            FinalCheckGate.InputBuilder = savedBuilder; FinalCheckGate.TestDecision = savedDecision;
            FinalCheckHooks.Gate = savedGate; FinalCheckHooks.ManualOpen = savedManual;
        }
    }

    /// <summary>Nestingu ekspordi LTT katvuse lause (NestPage.LttCoverageWarningSuffix) antud masina ja seadetega: üks LTT rida, üks kalibreeritud.</summary>
    private static string LttCoverageSuffix(MachineConfig machine, AppSettings settings)
    {
        var machines = SharedState.Machines; string id = SharedState.SelectedMachineId; var cfg = SharedState.Settings; var rows = SharedState.CalcRows.ToList();
        try
        {
            SharedState.Machines = new List<MachineConfig> { machine }; SharedState.SelectedMachineId = machine.Id; SharedState.Settings = settings;
            SharedState.CalcRows.Clear();
            SharedState.CalcRows.Add(new CalcRowItem { Id = "L", Name = "L", Thickness = 5, Quantity = 1, CutTimeStatus = CutTimeStatuses.Ltt });
            SharedState.CalcRows.Add(new CalcRowItem { Id = "C", Name = "C", Thickness = 5, Quantity = 1, CutTimeStatus = CutTimeStatuses.Calibrated });
            var nest = (NestPage)Activator.CreateInstance(typeof(NestPage), ServiceLocator.Get<INestingService>())!;
            var sheets = new List<NestSheet> { new() { Width = 3000, Height = 1500, PlacedParts = SharedState.CalcRows.Select(r => new PlacedPart { Part = r.ToPart() }).ToList() } };
            typeof(NestPage).GetField("_sheets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(nest, sheets);
            return (string)typeof(NestPage).GetMethod("LttCoverageWarningSuffix", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(nest, new object?[] { false, true })!;
        }
        finally
        {
            SharedState.Machines = machines; SharedState.SelectedMachineId = id; SharedState.Settings = cfg;
            SharedState.CalcRows.Clear(); foreach (var r in rows) SharedState.CalcRows.Add(r);
        }
    }

    /// <summary>Nestimisteenuse asendus: tagastab kohe tühja tulemuse, et BtnBuildNest_Click läbiks värava ja lõpetaks ilma lahendajata.</summary>
    private sealed class StubNestingService : INestingService
    {
        public Task<IReadOnlyList<NestSheet>> BuildNestAsync(IEnumerable<Part> parts, double sheetWidth, double sheetHeight, double gap, double margin,
            CancellationToken cancellationToken = default, int rotationStepDeg = 90, bool trueShape = true, bool useHoles = false)
            => Task.FromResult<IReadOnlyList<NestSheet>>(Array.Empty<NestSheet>());

        public Task<IReadOnlyList<NestSheet>> BuildNestMultiAsync(IEnumerable<Part> parts, IReadOnlyList<(double Width, double Height, string Name)> sheetOptions,
            double gap, double margin, CancellationToken cancellationToken = default, int rotationStepDeg = 90, bool trueShape = true, bool useHoles = false)
            => Task.FromResult<IReadOnlyList<NestSheet>>(Array.Empty<NestSheet>());
    }

    private static bool XamlContains(string viewFile, string pattern)
        => Regex.IsMatch(File.ReadAllText(Path.Combine(SourceRoot(), "src", "Calculaator.App", "Views", viewFile)), pattern, RegexOptions.Singleline);

    private static string SourceRoot([CallerFilePath] string thisFile = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject node)
    {
        for (var parent = LogicalTreeHelper.GetParent(node) ?? VisualTreeHelper.GetParent(node); parent != null;
             parent = LogicalTreeHelper.GetParent(parent) ?? VisualTreeHelper.GetParent(parent))
            yield return parent;
    }

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in LogicalDescendants(child)) yield return d;
        }
    }

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in VisualDescendants(child)) yield return d;
        }
    }
}
