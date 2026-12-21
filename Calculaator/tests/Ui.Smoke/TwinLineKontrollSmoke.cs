using System.IO;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.29 TwinLine nestingu lehe vastasjuhtumid (2.7.28 kontrolli järg): käsitsi nihutamine paarireegliga (kaks TwinLine-detaili 0,125 mm piir ilma
/// 0,01 mm lõtkuta, TwinLine-detail ja muu detail ning kaks muud 5 mm piir lõtkuga 0,01 mm), dubleerimine, paigutuse enda reeglid ka siis, kui märkeruut
/// on väljas, 2.7.27 vormingus projekt, jooksu logirida.
/// </summary>
sealed class TwinLineKontrollSmoke : ISmokeSection
{
    public string Title => "TwinLine kontroll: manual moves by pair, duplicate, 2.7.27 project, log line (2.7.29)";

    sealed class StubEngine : INestingService, IAnytimeNestingService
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

    static Part Rect(string name, double w, double h, bool twin) => new()
    {
        Id = name, Name = name, WidthMm = w, HeightMm = h, ThicknessMm = 10, Quantity = 1, MaterialKey = "S355", TwinLineSetting = twin,
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } }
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
        var settings = SharedState.Settings;
        double savedBeam = settings.TwinLineBeamMm; string savedLanguage = settings.Language;
        var savedRows = SharedState.CalcRows.ToList(); double? savedThickness = SharedState.SelectedThicknessMm;
        bool savedNestTwinLine = SharedState.NestTwinLine;
        var savedMachines = SharedState.Machines; string savedMachine = SharedState.SelectedMachineId;
        try
        {
            settings.Language = "et"; SharedState.SelectedThicknessMm = 10; settings.TwinLineBeamMm = 0.125;
            SharedState.Machines = new List<MachineConfig> { new() { Id = "laser1", Name = "24kW Laser 1", TwinLine = true } };
            SharedState.SelectedMachineId = "laser1";
            NestSmokeData.FillRows(Enumerable.Range(0, 2).Select(i => NestSmokeData.Row($"TK-{i}", i, 3)));
            var engine = new StubEngine();
            var page = new NestPage(engine);
            ctx.Exercise(page);
            NestSmokeData.Invoke(page, "ApplySharedSheetPreset");
            var twin = (CheckBox)page.FindName("ChkTwinLine");
            var gapBox = (TextBox)page.FindName("TxtGap");
            var statusBox = (TextBlock)page.FindName("TxtStatus");

            // ── 1. Käsitsi nihutamine: paar otsustab ──
            var tA = Rect("A", 20, 20, true); var tB = Rect("B", 20, 20, true); var xB = Rect("XB", 20, 20, false); var xC = Rect("XC", 20, 20, false);
            NestSheet Layout(Part left, Part right, double rx) => new() { Index = 0, Width = 400, Height = 100, RepeatCount = 1, PlacedParts = new() { Place(left, 10, 10), Place(right, rx, 10) } };
            void Select(NestSheet sheet, NestRules rules, PlacedPart selected)
            {
                NestSmokeData.Set(page, "_sheets", (IReadOnlyList<NestSheet>)new List<NestSheet> { sheet });
                NestSmokeData.Set(page, "_currentSheetIdx", 0);
                NestSmokeData.Set(page, "_layoutRules", rules);
                NestSmokeData.Set(page, "_selected", selected);
            }
            var rules5 = new NestRules(5, 5, TwinLine: true);
            var tt = Layout(tA, tB, 30.125);
            Select(tt, rules5, tt.PlacedParts[1]);
            NestSmokeData.Invoke(page, "MoveSelectedBy", -0.01, 0.0);
            check(Math.Abs(tt.PlacedParts[1].X - 30.125) < 1e-12, "manual move, two TwinLine parts: 0.115 mm to the neighbour is refused (the beam is not shortened); the part stays at 30.125");
            NestSmokeData.Invoke(page, "MoveSelectedBy", -0.0004, 0.0);
            check(Math.Abs(tt.PlacedParts[1].X - 30.1246) < 1e-12, "manual move, two TwinLine parts: 0.1246 mm (within the 0.001 numerical slack) is accepted");
            NestSmokeData.Invoke(page, "MoveSelectedBy", 5.0, 0.0);
            check(Math.Abs(tt.PlacedParts[1].X - 35.1246) < 1e-12, "manual move, two TwinLine parts: away from the neighbour is accepted");
            NestSmokeData.Invoke(page, "MoveSelectedBy", -5.0016, 0.0);
            check(Math.Abs(tt.PlacedParts[1].X - 35.1246) < 1e-12, "manual move, two TwinLine parts: back to 0.123 mm is refused");

            var tx = Layout(tA, xB, 35);
            Select(tx, rules5, tx.PlacedParts[1]);
            NestSmokeData.Invoke(page, "MoveSelectedBy", -4.0, 0.0);
            check(Math.Abs(tx.PlacedParts[1].X - 35) < 1e-12, "manual move, a TwinLine part and another part: 1 mm to the neighbour is refused (the pair needs 5 mm – the beam does not apply)");
            NestSmokeData.Invoke(page, "MoveSelectedBy", -0.005, 0.0);
            check(Math.Abs(tx.PlacedParts[1].X - 34.995) < 1e-12, "manual move, a TwinLine part and another part: 4.995 mm is accepted (the ordinary 0.01 mm slack)");
            var xt = Layout(xB, tA, 35);
            Select(xt, rules5, xt.PlacedParts[1]);
            NestSmokeData.Invoke(page, "MoveSelectedBy", -1.0, 0.0);
            check(Math.Abs(xt.PlacedParts[1].X - 35) < 1e-12, "manual move, the other way round (the TwinLine part moves towards the other part): refused at 4 mm");
            var xx = Layout(xB, xC, 35);
            Select(xx, rules5, xx.PlacedParts[1]);
            NestSmokeData.Invoke(page, "MoveSelectedBy", -0.5, 0.0);
            check(Math.Abs(xx.PlacedParts[1].X - 35) < 1e-12, "manual move, two parts without TwinLine: 4.5 mm is refused");
            var off = new NestRules(5, 5);
            var offSheet = Layout(tA, tB, 35);
            Select(offSheet, off, offSheet.PlacedParts[1]);
            NestSmokeData.Invoke(page, "MoveSelectedBy", -4.5, 0.0);
            check(Math.Abs(offSheet.PlacedParts[1].X - 35) < 1e-12, "manual move, TwinLine off: two TwinLine-capable parts still keep the ordinary 5 mm");
            // Paigutuse enda reeglid kehtivad, ka kui märkeruut on väljas ja väli ütleb 9
            twin.IsChecked = false; NestSmokeData.PumpUntil(() => false, 0.05); gapBox.Text = "9";
            var kept = Layout(tA, tB, 30.125);
            Select(kept, rules5, kept.PlacedParts[1]);
            NestSmokeData.Invoke(page, "MoveSelectedBy", -0.01, 0.0);
            check(Math.Abs(kept.PlacedParts[1].X - 30.125) < 1e-12, "a TwinLine layout is edited with the layout's own rules (0.125 mm between two TwinLine parts) even if the check box is off and the field says 9");

            // ── 2. Dubleerimine: klooni kaugus naabrist on vähemalt tavaline vahe, paigutus kehtib ──
            var lonely = new NestSheet { Index = 0, Width = 400, Height = 100, RepeatCount = 1, PlacedParts = new() { Place(tA, 10, 10) } };
            Select(lonely, rules5, lonely.PlacedParts[0]);
            NestSmokeData.Invoke(page, "DuplicatePart", lonely.PlacedParts[0]);
            var after = ((IReadOnlyList<NestSheet>)NestSmokeData.Get(page, "_sheets")!)[0];
            if (after.PlacedParts.Count == 2)
            {
                double measured = after.PlacedParts[1].X - (after.PlacedParts[0].X + after.PlacedParts[0].Width);
                check(measured >= 0.125 - 1e-9 && NestValidator.Validate(new[] { after }, rules5).Count == 0,
                    $"duplicate with TwinLine on: the clone sits {measured:0.######} mm from the original (not closer than the beam, the layout is valid)");
            }
            else check(false, $"duplicate with TwinLine on: expected a clone next to the original, sheet has {after.PlacedParts.Count} parts ({statusBox.Text})");

            // ── 3. 2.7.27 vormingus projekt: paigutuse reeglid ilma TwinLine väljadeta ──
            const string oldJson = "{\"Nesting\":{\"Gap\":7.5,\"GapAutomatic\":false,\"Margin\":10,\"RotationStepDeg\":45,\"AllowedAngles\":\"\",\"AllowMirror\":false," +
                "\"LayoutRules\":{\"Gap\":7.5,\"Margin\":10,\"TrueShape\":true,\"UseHoles\":true,\"AllowedAngles\":\"\",\"AllowMirror\":false}," +
                "\"Sheets\":[{\"Index\":0,\"Width\":3000,\"Height\":1500}]}}";
            var project = System.Text.Json.JsonSerializer.Deserialize<ProjectFile>(oldJson)!;
            check(project.Nesting is { TwinLine: false, LayoutRules: { TwinLine: false, TwinLinePerPart: false } }, "a 2.7.27 project file has no TwinLine fields: all default to off");
            twin.IsChecked = true; NestSmokeData.PumpUntil(() => false, 0.05);
            page.ImportProjectNestingState(project.Nesting);
            NestSmokeData.PumpUntil(() => false, 0.05);
            var restored = NestSmokeData.Get(page, "_layoutRules") as NestRules;
            check(twin.IsChecked == false && gapBox.IsEnabled && gapBox.Text == "7.5".Replace('.', System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator[0]),
                $"opening a 2.7.27 project while TwinLine was on: the switch goes off and the field shows its 7.5 mm (got „{gapBox.Text}”, on={twin.IsChecked})");
            check(restored != null && !restored.IsTwinLine && restored.Gap == 7.5 && restored.PairGap(tA, tB) == 7.5 && restored.PairToleranceMm(tA, tB) == 0.01,
                "a 2.7.27 project's layout rules: ordinary 7.5 mm for every pair, no TwinLine, ordinary slack");
            page.ImportProjectNestingState(null);

            // ── 4. Jooksu logirida näitab vahe täpselt ──
            string startLine = FinestSteelCalculator.App.Wpf.Services.NestRunReport.RunStartDetails(1, 1, new[] { "3000×1500 mm" }, 0.125, 10, 90, true, false, 0, "Engine", "limits", 0, null);
            check(startLine.Contains("gap=0.125 ") && !startLine.Contains("gap=0.13"), $"the run start log line shows 0.125 as 0.125 („{startLine[..Math.Min(120, startLine.Length)]}”)");
            check(FinestSteelCalculator.App.Wpf.Services.NestRunReport.RunStartDetails(1, 1, new[] { "x" }, 7.5, 10, 90, true, false, 0, "E", "l", 0, null).Contains("gap=7.5 "),
                "the run start log line keeps the ordinary spacing format (7.5)");

            // ── 5. Inglise vaade: märkeruut ja vihje ──
            settings.Language = "en";
            FinestSteelCalculator.App.Wpf.Services.UiLanguage.Apply(page, "en");
            page.ApplyTwinLineMachine();
            check((string)twin.Content == "TwinLine (common cut)" && twin.ToolTip is string tip && tip.StartsWith("On: the spacing between two TwinLine parts is the beam width") && tip.Contains("\nOff: every pair keeps the ordinary part spacing."),
                $"English view: the TwinLine checkbox and its tooltip are in English („{twin.Content}” / „{twin.ToolTip}”)");
            settings.Language = "et";
            FinestSteelCalculator.App.Wpf.Services.UiLanguage.Apply(page, "et");
            page.ApplyTwinLineMachine();
            check((string)twin.Content == "TwinLine (ühislõige)", "Estonian view again: the checkbox reads „TwinLine (ühislõige)”");
        }
        finally
        {
            settings.TwinLineBeamMm = savedBeam; settings.Language = savedLanguage; SharedState.NestTwinLine = savedNestTwinLine; SharedState.SelectedThicknessMm = savedThickness;
            SharedState.Machines = savedMachines; SharedState.SelectedMachineId = savedMachine;
            SharedState.CalcRows.Clear();
            foreach (var row in savedRows) SharedState.CalcRows.Add(row);
        }
    }
}
