using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.29 (Jüri 14.10): TwinLine (ühislõige) detaili kaupa ja masina järgi. Ainult Laser 1 ja Star 12 saavad seda kasutada (machines.json "twinline"):
/// Nestingu lehe märkeruut on teiste masinatega keelatud ja lülitub masina vahetusel selge teatega välja. Kahe TwinLine-detaili vahel on kiire laius,
/// kõigil teistel paaridel tavaline vahe – vahe väli ei ole enam lukus. Detaili TwinLine on Kalkulatsiooni tabeli veerg (vaikimisi ristkülik sees,
/// muu väljas), salvestub projekti. 0 mm ei ole enam vahe (kinnitust ei küsita, väli läheb punaseks); vana projekt, kus vahe oli 0, avaneb automaatse vahega.
/// Ainult mälus ja ajutises kaustas, aknaid ei näidata.
/// </summary>
sealed class TwinLineSmoke : ISmokeSection
{
    public string Title => "TwinLine: per part, only Laser 1 and Star 12, no 0 mm (2.7.29)";

    sealed class CapturingEngine : INestingService, IAnytimeNestingService
    {
        public NestRequest? Request { get; set; }
        public Task<IReadOnlyList<NestSheet>> BuildNestAsync(IEnumerable<Part> parts, double sheetWidth, double sheetHeight, double gap, double margin,
            CancellationToken cancellationToken = default, int rotationStepDeg = 90, bool trueShape = true, bool useHoles = false)
            => Task.FromResult<IReadOnlyList<NestSheet>>(Array.Empty<NestSheet>());
        public Task<IReadOnlyList<NestSheet>> BuildNestMultiAsync(IEnumerable<Part> parts, IReadOnlyList<(double Width, double Height, string Name)> sheetOptions,
            double gap, double margin, CancellationToken cancellationToken = default, int rotationStepDeg = 90, bool trueShape = true, bool useHoles = false)
            => Task.FromResult<IReadOnlyList<NestSheet>>(Array.Empty<NestSheet>());
        public Task<NestOutcome> NestAsync(NestRequest request, IProgress<NestProgress>? progress, CancellationToken stop, CancellationToken cancel)
        {
            Request = request;
            return Task.FromResult(new NestOutcome(Array.Empty<NestSheet>(), Array.Empty<NestViolation>(), false, TimeSpan.FromSeconds(1), "Stub") { Rules = request.Rules });
        }
    }

    static CalcRowItem RectRow(string name, double w, double h, int qty) => new()
    {
        Name = name, Width = w, Height = h, Thickness = 10, Quantity = qty, MaterialKey = "must_teras__s355__10",
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } },
        Perimeter = 2 * (w + h), PierceCount = 1, Area = w * h, SourceMeta = new() { ["AreaMm2"] = w * h }
    };

    static CalcRowItem LRow(string name, int qty) => new()
    {
        Name = name, Width = 180, Height = 150, Thickness = 10, Quantity = qty, MaterialKey = "must_teras__s355__10",
        Outlines = new() { new() { new(0, 0), new(180, 0), new(180, 45), new(45, 45), new(45, 150), new(0, 150) } },
        Perimeter = 700, PierceCount = 1, Area = 180 * 45 + 45 * 105, SourceMeta = new() { ["AreaMm2"] = 180.0 * 45 + 45 * 105 }
    };

    static PlacedPart Place(Part part, double x, double y)
    {
        var pp = new PlacedPart { Part = part, X = x, Y = y };
        PartPlacement.Apply(pp, 0, false, false);
        return pp;
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string beam = 0.125.ToString("0.###");

        var settings = SharedState.Settings;
        double savedBeam = settings.TwinLineBeamMm; string savedLanguage = settings.Language;
        var savedRows = SharedState.CalcRows.ToList(); double? savedThickness = SharedState.SelectedThicknessMm;
        bool savedNestTwinLine = SharedState.NestTwinLine;
        var savedMachines = SharedState.Machines; string savedMachine = SharedState.SelectedMachineId;
        try
        {
            settings.Language = "et"; SharedState.SelectedThicknessMm = 10;
            settings.TwinLineBeamMm = 0.125;
            var laser = new MachineConfig { Id = "laser1", Name = "24kW Laser 1", MonitorCode = "LASER1", TwinLine = true };
            var star = new MachineConfig { Id = "star12", Name = "Star 12", MonitorCode = "STAR12", TwinLine = true };
            var disc = new MachineConfig { Id = "disc", Name = "8kW Disc", MonitorCode = "DISCL1", TwinLine = false };
            SharedState.Machines = new List<MachineConfig> { laser, disc, star };
            SharedState.SelectedMachineId = "laser1";

            // ── Detaili TwinLine: vaikimisi ristkülik sees, muu väljas; kasutaja valik jääb ──
            var rectRow = RectRow("TW-R", 200, 100, 3); var lRow = LRow("TW-L", 2); var rect2 = RectRow("TW-R2", 120, 80, 2);
            check(rectRow.TwinLine && rectRow.TwinLineSetting == null && !lRow.TwinLine && lRow.TwinLineSetting == null,
                "calculation row: a rectangle is TwinLine by default, an L-shape is not; nobody has set either (automatic)");
            var raised = new List<string>();
            lRow.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");
            // 2.7.30 (Jüri 22.10): TwinLine ainult kandilistel detailidel – mitte-ristkülikut ei saa ka käsitsi sisse lülitada.
            lRow.TwinLine = true; rect2.TwinLine = false;
            check(!lRow.TwinLine && lRow.TwinLineSetting == null && !lRow.TwinLineEditable && rectRow.TwinLineEditable
                  && !rect2.TwinLine && rect2.TwinLineSetting == false && raised.Contains("TwinLine"),
                "the L-shape cannot be switched on (the check box goes back, the table is told); a rectangle can be switched off");
            rect2.TwinLine = true;
            check(rect2.TwinLine && rect2.TwinLineSetting == true, "a rectangle switched off can be switched on again");
            lRow.TwinLineSetting = true;   // e.g. an older project saved TwinLine=true for an L-shape
            check(!lRow.TwinLine && !lRow.ToPart().TwinLineAllowed && !lRow.ToNormalizedPart().TwinLineAllowed && rect2.ToPart().TwinLineAllowed
                  && rectRow.ToPart().TwinLineAllowed && rectRow.ToPart().TwinLineSetting == null,
                "the nesting part carries the row's TwinLine; an L-shape saved as TwinLine=true in an older project is still not a TwinLine part");
            lRow.TwinLineSetting = null;
            check(!lRow.TwinLine, "a row put back to automatic follows its shape again");
            // Projekt: salvestub ja taastub; vana fail ilma väljata = automaatne
            var savedRow = new ProjectRow { Name = "x", TwinLine = true };
            var reread = System.Text.Json.JsonSerializer.Deserialize<ProjectRow>(System.Text.Json.JsonSerializer.Serialize(savedRow))!;
            var rereadFalse = System.Text.Json.JsonSerializer.Deserialize<ProjectRow>(System.Text.Json.JsonSerializer.Serialize(new ProjectRow { Name = "y", TwinLine = false }))!;
            var oldRow = System.Text.Json.JsonSerializer.Deserialize<ProjectRow>("{\"Name\":\"z\",\"Width\":10,\"Height\":10,\"Quantity\":1}")!;
            check(reread.TwinLine == true && rereadFalse.TwinLine == false && oldRow.TwinLine == null, "project row: the choice is saved (true / false) and an old project row without it is automatic");

            // Kalkulatsiooni tabelis on veerg „TwinLine”
            var calcPage = (FrameworkElement)ctx.Make(typeof(CalcPage))!;
            ctx.Exercise(calcPage);
            var grid = Logical(calcPage).OfType<DataGrid>().FirstOrDefault(g => g.Name == "PartsGrid");
            var column = grid?.Columns.FirstOrDefault(c => c.Header as string == "TwinLine");
            check(column is DataGridCheckBoxColumn && column.MinWidth >= 60, "calculation table: a check box column „TwinLine” next to „Peegeldus”");
            var lock2730 = column?.CellStyle?.Triggers.OfType<DataTrigger>().FirstOrDefault(t => (t.Binding as System.Windows.Data.Binding)?.Path.Path == nameof(CalcRowItem.TwinLineEditable));
            check(lock2730 != null && lock2730.Value?.ToString() == "False" && lock2730.Setters.OfType<Setter>().Any(st => st.Property == UIElement.IsEnabledProperty && Equals(st.Value, false))
                  && UiLanguage.Translate("TwinLine ainult kandilistel detailidel: kaarjale või ümarale detailile ei saa TwinLine'i sisse lülitada", "en").StartsWith("TwinLine only for rectangular"),
                "2.7.30: the TwinLine cell of a non-rectangular row is disabled with an explanation (translated)");

            // ── Nestingu leht ──
            var engine = new CapturingEngine();
            NestSmokeData.FillRows(new[] { RectRow("TW-A", 200, 100, 3), RectRow("TW-B", 120, 80, 2), LRow("TW-L", 2) });
            SharedState.CalcRows.First(r => r.Name == "TW-B").TwinLine = false;
            var page = new NestPage(engine);
            ctx.Exercise(page);
            NestSmokeData.Invoke(page, "ApplySharedSheetPreset");
            var twin = (CheckBox)page.FindName("ChkTwinLine");
            var gapBox = (TextBox)page.FindName("TxtGap");
            var hint = (TextBlock)page.FindName("TxtGapRecommendation");
            var status = (TextBlock)page.FindName("TxtStatus");
            ((TextBox)page.FindName("TxtSheetW")).Text = "3000"; ((TextBox)page.FindName("TxtSheetH")).Text = "1500";
            ((CheckBox)page.FindName("ChkUseSecondSheet")).IsChecked = false; ((CheckBox)page.FindName("ChkUseThirdSheet")).IsChecked = false;
            void RunNest()
            {
                engine.Request = null;
                NestSmokeData.Invoke(page, "BtnBuildNest_Click", null, null);
                NestSmokeData.PumpUntil(() => !(bool)NestSmokeData.Get(page, "_isBusy")!, 60);
                NestSmokeData.PumpUntil(() => false, 0.1);
            }

            check(twin.IsChecked == false && (string)twin.Content == "TwinLine (ühislõige)" && twin.IsEnabled, "nesting page, Laser 1: the check box „TwinLine (ühislõige)” exists, is enabled and off by default");
            check(gapBox.IsEnabled && hint.Text.Contains("0 mm ei ole lubatud") && !hint.Text.Contains("TwinLine on sees"), $"nesting page, switch off: the hint is the ordinary one („{hint.Text}”)");
            // sees, Laser 1: vahe väli EI ole lukus, mootor saab tavalise vahe + lüliti + detailide TwinLine
            gapBox.Text = "10";
            twin.IsChecked = true; NestSmokeData.PumpUntil(() => false, 0.05);
            check(gapBox.IsEnabled && gapBox.Text == "10", "nesting page, TwinLine on: the spacing field stays open and keeps its 10 – it is the spacing of every other pair");
            check(hint.Text.Contains("TwinLine on sees") && hint.Text.Contains(beam + " mm") && hint.Text.Contains("kõigil teistel paaridel tavaline vahe"), $"nesting page, TwinLine on: the hint names the beam and the ordinary spacing („{hint.Text}”)");
            check(SharedState.NestTwinLine, "the shared state knows about the switch (SvgNest window)");
            RunNest();
            var onRules = engine.Request?.Rules;
            check(onRules != null && onRules.IsTwinLine && onRules.Gap == 10 && onRules.EffectiveGap == 10 && Math.Abs(onRules.BeamMm - 0.125) < 1e-12 && Math.Abs(onRules.Margin - 10) < 1e-12,
                $"nesting page, TwinLine on: the engine gets TwinLine, the ordinary spacing 10 and the beam 0.125 (rules: {onRules})");
            var parts = engine.Request?.Parts ?? new List<Part>();
            check(parts.Count == 3 && parts.First(p => p.Name == "TW-A").TwinLineAllowed && !parts.First(p => p.Name == "TW-B").TwinLineAllowed && !parts.First(p => p.Name == "TW-L").TwinLineAllowed,
                "the engine's parts carry the rows' TwinLine: rectangle A on, B switched off by the user, the L-shape off");
            check(onRules != null && onRules.PairGap(parts[0], parts[0]) == 0.125 && onRules.PairGap(parts[0], parts[1]) == 10 && onRules.PairGap(parts[1], parts[2]) == 10,
                "pair spacing from these parts: A-A 0.125, A-B 10, B-L 10");
            // Seade kiire laius 0,2
            settings.TwinLineBeamMm = 0.2;
            RunNest();
            check(engine.Request?.Rules is { } r02 && Math.Abs(r02.BeamMm - 0.2) < 1e-12 && r02.Gap == 10, "the setting 0.2 mm reaches the engine as the beam; the ordinary spacing stays 10");
            settings.TwinLineBeamMm = 0.125;

            // Masina vahetus: Disc ei luba TwinLine'i → märkeruut keelatud ja välja lülitatud, selge teade
            SharedState.SelectedMachineId = "disc";
            NestSmokeData.PumpUntil(() => false, 0.1);
            check(!twin.IsEnabled && twin.IsChecked == false, "machine changed to Disc (no TwinLine): the check box is disabled and switched off");
            check(status.Text.Contains("TwinLine lülitati välja") && status.Text.Contains("8kW Disc") && status.Text.Contains("Laser 1 ja Star 12"), $"…with a clear message („{status.Text}”)");
            check(twin.ToolTip is string tipOff && tipOff.Contains("ainult Laser 1 ja Star 12"), "…and a tooltip that says why");
            check(!hint.Text.Contains("TwinLine on sees"), "…the hint is the ordinary one again");
            check(!SharedState.NestTwinLine, "…and the shared state knows it is off");
            RunNest();
            check(engine.Request?.Rules is { IsTwinLine: false, Gap: 10 }, "building a nest with Disc: no TwinLine reaches the engine, the ordinary spacing 10");
            // Star 12 lubab, Laser 1 samuti; masinata ei luba
            SharedState.SelectedMachineId = "star12"; NestSmokeData.PumpUntil(() => false, 0.05);
            check(twin.IsEnabled && twin.IsChecked == false, "machine changed to Star 12: the check box is enabled again (the switch stays off until the user turns it on)");
            twin.IsChecked = true; NestSmokeData.PumpUntil(() => false, 0.05);
            RunNest();
            check(engine.Request?.Rules is { IsTwinLine: true }, "Star 12: TwinLine on reaches the engine");
            SharedState.SelectedMachineId = string.Empty; NestSmokeData.PumpUntil(() => false, 0.1);
            check(!twin.IsEnabled && twin.IsChecked == false, "no machine selected: TwinLine is not allowed");
            SharedState.SelectedMachineId = "laser1"; NestSmokeData.PumpUntil(() => false, 0.05);
            check(twin.IsEnabled, "Laser 1 selected again: enabled");
            // Masinate loend muutub (Masinad leht: TwinLine märkeruut): Laser 1 kaotab loa → välja
            twin.IsChecked = true; NestSmokeData.PumpUntil(() => false, 0.05);
            laser.TwinLine = false; SharedState.RaiseMachinesChanged(); NestSmokeData.PumpUntil(() => false, 0.1);
            check(!twin.IsEnabled && twin.IsChecked == false, "the machine's TwinLine is switched off on the Machines page: the nesting check box follows (disabled, off)");
            laser.TwinLine = true; SharedState.RaiseMachinesChanged(); NestSmokeData.PumpUntil(() => false, 0.05);
            check(twin.IsEnabled, "…and back on");

            // ── 0 mm ei ole enam vahe ──
            twin.IsChecked = false; NestSmokeData.PumpUntil(() => false, 0.05);
            gapBox.Text = "0";
            RunNest();
            check(engine.Request == null && InputFeedback.IsMarked(gapBox), "spacing 0 mm: the field turns red and the nest is not started – no confirmation question, no engine call");
            check(status.Text.Contains("punasega märgitud"), $"…the status says to check the red field („{status.Text}”)");
            check(hint.Text.Contains("0 mm ei ole lubatud"), "…and the hint says 0 mm is not allowed");
            twin.IsChecked = true; NestSmokeData.PumpUntil(() => false, 0.05);
            RunNest();
            check(engine.Request == null && InputFeedback.IsMarked(gapBox), "spacing 0 mm with TwinLine on: still refused – the 0 mm exception is gone, the ordinary spacing must be valid");
            gapBox.Text = "3";
            RunNest();
            check(engine.Request == null && InputFeedback.IsMarked(gapBox), "spacing 3 mm at 10 mm thickness (minimum 7.5): refused");
            gapBox.Text = "7,5";
            RunNest();
            check(engine.Request?.Rules is { Gap: 7.5 } && !InputFeedback.IsMarked(gapBox), "spacing 7.5 mm (the minimum at 10 mm): accepted");
            gapBox.Text = "";
            RunNest();
            check(engine.Request?.Rules is { } autoRules && autoRules.Gap == PartSpacingPolicy.AutomaticMm(10), $"blank spacing: the automatic {PartSpacingPolicy.AutomaticMm(10)} mm by thickness, as before");
            twin.IsChecked = false; NestSmokeData.PumpUntil(() => false, 0.05);

            // ── Projekt: lüliti salvestub, vana projekt käitub loogiliselt ──
            gapBox.Text = "12";
            twin.IsChecked = true; NestSmokeData.PumpUntil(() => false, 0.05);
            var captured = page.CaptureProjectNestingState();
            check(captured.TwinLine && captured.Gap == 12 && !captured.GapAutomatic, "project state: the TwinLine switch and the ordinary spacing (12) are saved");
            var rereadState = System.Text.Json.JsonSerializer.Deserialize<ProjectNestingState>(System.Text.Json.JsonSerializer.Serialize(captured))!;
            var loadedPage = new NestPage(new CapturingEngine());
            ctx.Exercise(loadedPage);
            var loadedTwin = (CheckBox)loadedPage.FindName("ChkTwinLine"); var loadedGap = (TextBox)loadedPage.FindName("TxtGap"); var loadedStatus = (TextBlock)loadedPage.FindName("TxtStatus");
            rereadState.Sheets = new List<ProjectNestingSheet> { new() { Index = 0, Width = 3000, Height = 1500 } };
            loadedPage.ImportProjectNestingState(rereadState);
            NestSmokeData.PumpUntil(() => false, 0.05);
            check(loadedTwin.IsChecked == true && loadedGap.IsEnabled && loadedGap.Text == "12", "opening the project on Laser 1: the switch is on and the spacing field shows its 12");
            // sama projekt masinaga, mis TwinLine'i ei luba
            SharedState.SelectedMachineId = "disc"; NestSmokeData.PumpUntil(() => false, 0.1);
            loadedPage.ImportProjectNestingState(rereadState);
            NestSmokeData.PumpUntil(() => false, 0.05);
            check(loadedTwin.IsChecked == false && !loadedTwin.IsEnabled && loadedStatus.Text.Contains("TwinLine lülitati välja"), "opening the project with Disc selected: TwinLine is switched off with the message");
            SharedState.SelectedMachineId = "laser1"; NestSmokeData.PumpUntil(() => false, 0.05);

            // 2.7.28 projekt: TwinLine kogu tööle, vahe 0,125 salvestatud; paigutus on tehtud kõigi detailide kiirega
            var rectPart = new Part { Id = "P1", Name = "R1", WidthMm = 100, HeightMm = 50, ThicknessMm = 10, MaterialKey = "S355", Quantity = 2, Outlines = new() { new() { new(0, 0), new(100, 0), new(100, 50), new(0, 50) } } };
            ProjectPlacedPart SavedPart(bool? twinLine, double x) => new() { Id = "P1", Name = "R1", WidthMm = 100, HeightMm = 50, ThicknessMm = 10, MaterialKey = "S355",
                Outlines = new() { new() { new(0, 0), new(100, 0), new(100, 50), new(0, 50) } }, X = x, Y = 10, Width = 100, Height = 50, TwinLine = twinLine };
            var legacy = new ProjectNestingState { Gap = 0.125, Margin = 10, TwinLine = true,
                LayoutRules = new ProjectNestRules { Gap = 0.125, Margin = 10, TrueShape = true, TwinLine = true, TwinLineBeamMm = 0.125 },
                Sheets = new() { new() { Index = 0, Width = 3000, Height = 1500, PlacedParts = new() { SavedPart(null, 10), SavedPart(null, 110.125) } } } };
            loadedPage.ImportProjectNestingState(legacy);
            var legacySheets = (IReadOnlyList<NestSheet>)NestSmokeData.Get(loadedPage, "_sheets")!;
            var legacyRules = (NestRules)NestSmokeData.Get(loadedPage, "_layoutRules")!;
            check(legacySheets.Count == 1 && legacySheets[0].PlacedParts.All(p => p.Part.TwinLineAllowed) && NestValidator.Validate(legacySheets, legacyRules).Count == 0,
                "a 2.7.28 project layout (TwinLine for the whole job): its placed parts count as TwinLine parts, so the saved layout stays valid");
            var perPart = new ProjectNestingState { Gap = 10, Margin = 10, TwinLine = true,
                LayoutRules = new ProjectNestRules { Gap = 10, Margin = 10, TrueShape = true, TwinLine = true, TwinLineBeamMm = 0.125, TwinLinePerPart = true },
                Sheets = new() { new() { Index = 0, Width = 3000, Height = 1500, PlacedParts = new() { SavedPart(true, 10), SavedPart(false, 110.125) } } } };
            loadedPage.ImportProjectNestingState(perPart);
            var perSheets = (IReadOnlyList<NestSheet>)NestSmokeData.Get(loadedPage, "_sheets")!;
            var perRules = (NestRules)NestSmokeData.Get(loadedPage, "_layoutRules")!;
            check(perSheets[0].PlacedParts[0].Part.TwinLineAllowed && !perSheets[0].PlacedParts[1].Part.TwinLineAllowed && NestValidator.Validate(perSheets, perRules).Any(v => v.Kind == NestViolationKind.TooClose),
                "a 2.7.29 project layout keeps each placed part's TwinLine: a TwinLine part 0.125 mm from a non-TwinLine one is a violation (needs 10)");
            var back = loadedPage.CaptureProjectNestingState();
            check(back.LayoutRules is { TwinLinePerPart: true } && back.Sheets[0].PlacedParts[0].TwinLine == true && back.Sheets[0].PlacedParts[1].TwinLine == false, "saving writes the per part flags and the per part marker");
            // Vana projekt, vahe 0: automaatne vahe + teade + logi
            var oldZero = new ProjectNestingState { Gap = 0, GapAutomatic = false, Margin = 10,
                LayoutRules = new ProjectNestRules { Gap = 0, Margin = 10, TrueShape = true },
                Sheets = new() { new() { Index = 0, Width = 3000, Height = 1500 } } };
            loadedPage.ImportProjectNestingState(oldZero);
            NestSmokeData.PumpUntil(() => false, 0.05);
            var zeroRules = (NestRules)NestSmokeData.Get(loadedPage, "_layoutRules")!;
            check(loadedGap.Text == "" && loadedGap.IsEnabled && loadedStatus.Text.Contains("0 mm") && loadedStatus.Text.Contains("automaatne") && zeroRules.Gap == PartSpacingPolicy.AutomaticMm(10),
                $"an old project with spacing 0: opens with the automatic spacing ({PartSpacingPolicy.AutomaticMm(10)} mm), the field blank, and says so („{loadedStatus.Text}”)");
            var oldPlain = new ProjectNestingState { Gap = 5, Margin = 10, Sheets = new() { new() { Index = 0, Width = 3000, Height = 1500 } } };
            loadedPage.ImportProjectNestingState(oldPlain);
            check(loadedTwin.IsChecked == false && loadedGap.Text == "5", "an old project with spacing 5 and no switch: TwinLine off, 5 mm");
            loadedPage.ImportProjectNestingState(null);
            twin.IsChecked = false; NestSmokeData.PumpUntil(() => false, 0.05);

            // ── Inglise vaade ──
            check(UiLanguage.Translate("TwinLine (ühislõige)", "en") == "TwinLine (common cut)", "the checkbox has an English translation");
            check(UiLanguage.Translate("TwinLine kiire laius (mm)", "en") == "TwinLine beam width (mm)", "the settings label has an English translation");
            check(UiLanguage.Translate("Masin tohib TwinLine'i (ühislõiget)", "en").StartsWith("Machine allows TwinLine"), "the Machines page check box has an English translation");
            settings.Language = "en";
            twin.IsChecked = true; NestSmokeData.PumpUntil(() => false, 0.05);
            check(hint.Text.Contains("TwinLine is on") && hint.Text.Contains("0 mm is not allowed"), $"English view: the hint is in English („{hint.Text}”)");
            SharedState.SelectedMachineId = "disc"; NestSmokeData.PumpUntil(() => false, 0.1);
            check(status.Text.StartsWith("TwinLine was switched off") && status.Text.Contains("does not allow TwinLine"), $"English view: the switched-off message is in English („{status.Text}”)");
            SharedState.SelectedMachineId = "laser1"; NestSmokeData.PumpUntil(() => false, 0.05);
            settings.Language = "et";

            // ── PDF: „Detailide vahe” tekst ──
            var part = new Part { Id = "TW-PDF", Name = "Kontroll", WidthMm = 100, HeightMm = 60, ThicknessMm = 3, MaterialKey = "S355", CutTimeMin = 1 };
            var placed = new PlacedPart { Part = part, X = 20, Y = 30 };
            PartPlacement.Apply(placed, 0, false, false);
            var sheet = new NestSheet { Width = 300, Height = 200, PlacedParts = new List<PlacedPart> { placed } };
            string path = Path.Combine(Path.GetTempPath(), $"fscc-twinline-{Guid.NewGuid():N}.pdf");
            var drawn = new List<string>();
            NestingPdfExportService.DrawnTextSink = drawn;
            try
            {
                NestingPdfExportService.Export(path, new[] { sheet }, "Näidisklient", "Laser", 5, 10, false, settings, twinLine: true, twinLineBeamMm: 0.125);
                check(drawn.Any(t => t.StartsWith($"Detailide vahe 5 mm; TwinLine {beam} mm   ·   Äär 10 mm   ·   ")),
                    $"PDF with TwinLine on: „Detailide vahe 5 mm; TwinLine {beam} mm” – drawn lines: {string.Join(" | ", drawn.Where(t => t.Contains("vahe")))}");
                check(!drawn.Any(t => t.StartsWith("OHTLIK DETAILIDE VAHE")), "PDF with TwinLine on: no red 0 mm warning");
                drawn.Clear();
                NestingPdfExportService.Export(path, new[] { sheet }, "Customer", "Laser", 5, 10, false, new AppSettings { Language = "en", TwinLineBeamMm = 0.125 }, twinLine: true, twinLineBeamMm: 0.125);
                check(drawn.Any(t => t.StartsWith($"Part spacing 5 mm; TwinLine {beam} mm")), "PDF with TwinLine on, English: „Part spacing 5 mm; TwinLine 0.125 mm”");
                drawn.Clear();
                NestingPdfExportService.Export(path, new[] { sheet }, "Näidisklient", "Laser", 5, 10, false, settings, twinLineBeamMm: 0.3);
                check(drawn.Any(t => t.StartsWith("Detailide vahe 5 mm   ·   Äär 10 mm")) && !drawn.Any(t => t.Contains("TwinLine")), "PDF with TwinLine off at 5 mm: the spacing text is as before and has no TwinLine");
                drawn.Clear();
                NestingPdfExportService.Export(path, new[] { sheet }, "Näidisklient", "Laser", 5, 10, false, settings, new NestingPdfExportOptions(HidePartSpacing: true), twinLine: true);
                check(!drawn.Any(t => t.Contains("TwinLine") || t.Contains("Detailide vahe")), "hidden part spacing: the TwinLine text is hidden with the spacing");
            }
            finally
            {
                NestingPdfExportService.DrawnTextSink = null;
                if (File.Exists(path)) File.Delete(path);
            }

            // ── Nesti DXF / XML: detailid oma õige geomeetriaga, asukohad 0,125 mm vahega ──
            var first = new PlacedPart { Part = rectPart, X = 10, Y = 10 };
            var second = new PlacedPart { Part = rectPart, X = 110.125, Y = 10 };
            PartPlacement.Apply(first, 0, false, false); PartPlacement.Apply(second, 0, false, false);
            var dxfSheet = new NestSheet { Width = 300, Height = 100, PlacedParts = new List<PlacedPart> { first, second } };
            check(NestValidator.Validate(new[] { dxfSheet }, new NestRules(5, 5, TwinLine: true)).Count == 0, "the 0.125 mm layout of the DXF example is valid with TwinLine on (two rectangles)");
            check(NestValidator.Validate(new[] { dxfSheet }, new NestRules(5, 5)).Count > 0, "…and refused with TwinLine off");
            string dxfPath = Path.Combine(Path.GetTempPath(), $"fscc-twinline-{Guid.NewGuid():N}.dxf");
            try
            {
                NestingDxfExportService.Export(dxfPath, new[] { dxfSheet }, "Näidisklient", "Teras", DateTime.Today);
                var doc = netDxf.DxfDocument.Load(dxfPath);
                var shapes = doc.Entities.Polylines2D.Where(p => p.Layer.Name == "DETAILID")
                    .Select(p => (MinX: p.Vertexes.Min(v => v.Position.X), MaxX: p.Vertexes.Max(v => v.Position.X), MinY: p.Vertexes.Min(v => v.Position.Y), MaxY: p.Vertexes.Max(v => v.Position.Y)))
                    .OrderBy(s => s.MinX).ToList();
                check(shapes.Count >= 2 && shapes.All(s => Math.Abs(s.MaxX - s.MinX - 100) < 1e-9 && Math.Abs(s.MaxY - s.MinY - 50) < 1e-9)
                      && Math.Abs(shapes[1].MinX - shapes[0].MaxX - 0.125) < 1e-9,
                    $"DXF: every part outline is exactly 100 × 50 (no beam added to the contour) and the second part starts 0.125 mm after the first ({string.Join("; ", shapes.Select(s => $"{s.MaxX - s.MinX:0.###}×{s.MaxY - s.MinY:0.###}"))})");
            }
            finally { if (File.Exists(dxfPath)) File.Delete(dxfPath); }
            string xmlPath = Path.Combine(Path.GetTempPath(), $"fscc-twinline-{Guid.NewGuid():N}.xml");
            try
            {
                NestingXmlExportService.Export(xmlPath, new[] { dxfSheet });
                var root = System.Xml.Linq.XDocument.Load(xmlPath).Root!;
                var loops = root.Descendants("placed_part").Select(p => new
                {
                    Width = double.Parse((string)p.Attribute("width_mm")!, System.Globalization.CultureInfo.InvariantCulture),
                    X = double.Parse((string)p.Attribute("x_mm")!, System.Globalization.CultureInfo.InvariantCulture),
                    Xs = p.Descendants("pt").Select(q => double.Parse((string)q.Attribute("x")!, System.Globalization.CultureInfo.InvariantCulture)).ToList()
                }).OrderBy(p => p.X).ToList();
                check(loops.Count == 2 && loops.All(p => Math.Abs(p.Width - 100) < 1e-9 && Math.Abs(p.Xs.Max() - p.Xs.Min() - 100) < 1e-9)
                      && Math.Abs(loops[1].Xs.Min() - loops[0].Xs.Max() - 0.125) < 1e-9,
                    "XML: the part contours are 100 mm wide (real geometry), the second starts 0.125 mm after the first");
            }
            finally { if (File.Exists(xmlPath)) File.Delete(xmlPath); }

            // ── Seaded-leht: väli, laadimine, salvestus, vahemik 0–2 ──
            SettingsFieldChecks(ctx);
        }
        finally
        {
            settings.TwinLineBeamMm = savedBeam; settings.Language = savedLanguage; SharedState.NestTwinLine = savedNestTwinLine; SharedState.SelectedThicknessMm = savedThickness;
            SharedState.Machines = savedMachines; SharedState.SelectedMachineId = savedMachine;
            SharedState.CalcRows.Clear();
            foreach (var row in savedRows) SharedState.CalcRows.Add(row);
        }
    }

    private static void SettingsFieldChecks(SmokeContext ctx)
    {
        var check = ctx.Check;
        string temp = Path.Combine(Path.GetTempPath(), "ui-smoke-twinline-" + Guid.NewGuid().ToString("N"));
        string configDir = Path.Combine(temp, "ConfigData");
        Directory.CreateDirectory(configDir);
        foreach (var f in Directory.GetFiles(ctx.ConfigDir, "*.json")) File.Copy(f, Path.Combine(configDir, Path.GetFileName(f)));
        var savedSettings = SharedState.Settings; var savedMachines = SharedState.Machines; var savedHf = SharedState.HumanFactor;
        var savedCal = SharedState.CutTimeCalibration; var savedLtt = SharedState.CuttingParameters;
        var previousContext = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var repo = new SettingsRepository(configDir);
            var page = new SettingsPage(repo) { ConfigDir = configDir };
            ctx.Exercise(page);
            Await(() => (Task)typeof(SettingsPage).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!);
            var box = page.FindName("TxtTwinLineBeam") as TextBox;
            check(box != null && Ancestors(box).OfType<TabItem>().FirstOrDefault()?.Header as string == "Nesting ja eksport",
                "settings page: the field TxtTwinLineBeam is on „Nesting ja eksport”");
            check(box != null && box.Text == 0.125.ToString("0.###"), $"settings page: the shipped default 0,125 is shown („{box?.Text}”)");
            var saveNow = typeof(SettingsPage).GetMethod("SaveNowAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

            box!.Text = "0,2";
            bool saved = Await(() => (Task<bool>)saveNow.Invoke(page, null)!);
            var file = Await(() => repo.LoadSettingsAsync());
            string json = File.ReadAllText(Path.Combine(configDir, "settings.json"));
            check(saved && Math.Abs(file.TwinLineBeamMm - 0.2) < 1e-12 && json.Contains("\"twinline_beam_mm\": 0.2"),
                "settings page: 0,2 is saved to settings.json as twinline_beam_mm 0.2");

            foreach (var bad in new[] { "3", "-0,1", "abc" })
            {
                box.Text = bad;
                bool refused = !Await(() => (Task<bool>)saveNow.Invoke(page, null)!);
                check(refused && InputFeedback.IsMarked(box) && File.ReadAllText(Path.Combine(configDir, "settings.json")) == json,
                    $"settings page: „{bad}” is outside 0–2 mm – the field turns red and the file is not changed");
            }
            box.Text = "0";
            bool savedZero = Await(() => (Task<bool>)saveNow.Invoke(page, null)!);
            check(savedZero && Await(() => repo.LoadSettingsAsync()).TwinLineBeamMm == 0, "settings page: a beam of 0 mm (two TwinLine parts touch) can be saved");
            box.Text = "2";
            check(Await(() => (Task<bool>)saveNow.Invoke(page, null)!) && Await(() => repo.LoadSettingsAsync()).TwinLineBeamMm == 2, "settings page: the upper limit 2 mm can be saved");
            check(UiLanguage.Translate("TwinLine kiire laius (mm)", "en") == "TwinLine beam width (mm)", "the settings label has an English translation");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            SharedState.Settings = savedSettings; SharedState.Machines = savedMachines; SharedState.HumanFactor = savedHf;
            SharedState.CutTimeCalibration = savedCal; SharedState.CuttingParameters = savedLtt;
            try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Logical(child)) yield return deeper;
        }
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject node)
    {
        for (var parent = LogicalTreeHelper.GetParent(node) ?? VisualTreeHelper.GetParent(node); parent != null;
             parent = LogicalTreeHelper.GetParent(parent) ?? (parent is Visual ? VisualTreeHelper.GetParent(parent) : null))
            yield return parent;
    }

    private static T Await<T>(Func<Task<T>> action) { var task = action(); Pump(task); return task.GetAwaiter().GetResult(); }
    private static void Await(Func<Task> action) { var task = action(); Pump(task); task.GetAwaiter().GetResult(); }
    private static void Pump(Task task)
    {
        var sw = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            if (!task.IsCompleted) Thread.Sleep(5);
            if (sw.Elapsed.TotalSeconds > 120) throw new TimeoutException("async work did not complete in 120 s");
        }
    }
}
