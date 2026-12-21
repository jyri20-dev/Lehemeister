using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.29 kontroll (sõltumatu kontrollija): TwinLine on lubatud ainult Laser 1 ja Star 12 masinal – ka siis, kui TwinLine'iga arvutatud paigutus on lehel
/// ja masin vahetatakse (Kalkulatsioon, projekti avamine, Masinad leht). Paigutus säilitab oma reeglid (kiir 0,125 mm kahe TwinLine-detaili vahel);
/// ilma selle kontrollita sai seda masinal Disc veel käsitsi muuta, valitud lehti uuesti arvutada (kiirega) ja eksportida.
/// Ainult mälus, aknaid ei näidata.
/// </summary>
sealed class TwinLineKontrollMasinSmoke : ISmokeSection
{
    public string Title => "TwinLine kontroll: a TwinLine layout is stopped on a machine that does not allow TwinLine (2.7.29)";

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
        Id = name, Name = name, WidthMm = w, HeightMm = h, ThicknessMm = 10, Quantity = 1, MaterialKey = "must_teras__s355__10", TwinLineSetting = twin,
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
            var laser = new MachineConfig { Id = "laser1", Name = "24kW Laser 1", MonitorCode = "LASER1", TwinLine = true };
            var disc = new MachineConfig { Id = "disc", Name = "8kW Disc", MonitorCode = "DISCL1", TwinLine = false };
            SharedState.Machines = new List<MachineConfig> { laser, disc };
            SharedState.SelectedMachineId = "laser1";
            NestSmokeData.FillRows(Enumerable.Range(0, 2).Select(i => NestSmokeData.Row($"TM-{i}", i, 3)));
            var engine = new StubEngine();
            var page = new NestPage(engine);
            ctx.Exercise(page);
            NestSmokeData.Invoke(page, "ApplySharedSheetPreset");
            var twin = (CheckBox)page.FindName("ChkTwinLine");
            var status = (TextBlock)page.FindName("TxtStatus");

            var a = Rect("A", 20, 20, true); var b = Rect("B", 20, 20, true);
            NestSheet Layout() => new() { Index = 0, Width = 400, Height = 100, RepeatCount = 1, PlacedParts = new() { Place(a, 10, 10), Place(b, 30.125, 10) } };
            var twinRules = new NestRules(5, 5, TwinLine: true);
            var plainRules = new NestRules(5, 5);
            NestSheet sheet = Layout();
            void Show(NestSheet s, NestRules rules)
            {
                NestSmokeData.Set(page, "_sheets", (IReadOnlyList<NestSheet>)new List<NestSheet> { s });
                NestSmokeData.Set(page, "_currentSheetIdx", 0);
                NestSmokeData.Set(page, "_layoutRules", rules);
                NestSmokeData.Set(page, "_selected", s.PlacedParts[1]);
                engine.Request = null;
                status.Text = string.Empty;
            }
            bool Blocked() => (bool)NestSmokeData.Invoke(page, "StopForTwinLineMachine")!;
            Task Rebuild()
            {
                NestSmokeData.Set(page, "_rebuildSelection", new HashSet<int> { 0 });
                try
                {
                    var task = (Task)NestSmokeData.Invoke(page, "BuildNestAsync")!;
                    NestSmokeData.PumpUntil(() => task.IsCompleted, 30);
                    NestSmokeData.PumpUntil(() => !(bool)NestSmokeData.Get(page, "_isBusy")!, 30);
                    return task;
                }
                finally { NestSmokeData.Set(page, "_rebuildSelection", null); }
            }

            // ── Laser 1: kõik töötab nagu varem ──
            Show(sheet, twinRules);
            check(!Blocked() && status.Text.Length == 0, "Laser 1, TwinLine layout: nothing is stopped");
            NestSmokeData.Invoke(page, "MoveSelectedBy", 5.0, 0.0);
            check(Math.Abs(sheet.PlacedParts[1].X - 35.125) < 1e-9, "Laser 1, TwinLine layout: a manual move is accepted");
            NestSmokeData.Invoke(page, "MoveSelectedBy", -5.0, 0.0);
            Rebuild();
            check(engine.Request?.Rules is { IsTwinLine: true }, "Laser 1, TwinLine layout: recalculating the chosen sheet runs with the layout's TwinLine rules");

            // ── Masin vahetatakse Disc'i vastu, paigutus jääb lehele ──
            Show(sheet, twinRules);
            twin.IsChecked = true; NestSmokeData.PumpUntil(() => false, 0.05);
            SharedState.SelectedMachineId = "disc"; NestSmokeData.PumpUntil(() => false, 0.1);
            check(!twin.IsEnabled && twin.IsChecked == false, "machine changed to Disc: the check box is disabled and off (as before)");
            check(status.Text.Contains("Paigutus on tehtud TwinLine'iga") && status.Text.Contains("8kW Disc") && status.Text.Contains("TwinLine lülitati välja"),
                $"machine changed to Disc with a TwinLine layout on the page: the status names the layout and the machine („{status.Text}”)");
            double xBefore = sheet.PlacedParts[1].X;
            status.Text = string.Empty;
            NestSmokeData.Invoke(page, "MoveSelectedBy", 5.0, 0.0);
            check(Math.Abs(sheet.PlacedParts[1].X - xBefore) < 1e-12 && status.Text.Contains("Paigutus on tehtud TwinLine'iga"),
                "Disc: a manual move of a TwinLine layout is refused with the reason");
            status.Text = string.Empty;
            Rebuild();
            check(engine.Request == null && status.Text.Contains("Paigutus on tehtud TwinLine'iga"),
                "Disc: recalculating chosen sheets of a TwinLine layout is not started (no TwinLine rules reach the engine)");
            status.Text = string.Empty;
            bool ready = (bool)NestSmokeData.Invoke(page, "TryEnsureExportReady", FinalCheckTrigger.ExportXml)!;
            check(!ready && status.Text.Contains("Paigutus on tehtud TwinLine'iga"), "Disc: XML / XLSX export of a TwinLine layout is stopped with the reason");
            status.Text = string.Empty;
            check(Blocked() && status.Text.Contains("Paigutus on tehtud TwinLine'iga"), "Disc: the PDF and DXF exports use the same stop (status says why)");

            // ── Ilma TwinLine'ita paigutus ei ole mõjutatud ──
            var plainSheet = Layout();
            plainSheet.PlacedParts[1].X = 35;
            Show(plainSheet, plainRules);
            check(!Blocked() && status.Text.Length == 0, "Disc, layout without TwinLine: nothing is stopped");
            NestSmokeData.Invoke(page, "MoveSelectedBy", 5.0, 0.0);
            check(Math.Abs(plainSheet.PlacedParts[1].X - 40) < 1e-9, "Disc, layout without TwinLine: a manual move is accepted");
            NestSmokeData.Set(page, "_sheets", (IReadOnlyList<NestSheet>)Array.Empty<NestSheet>());
            NestSmokeData.Set(page, "_layoutRules", twinRules);
            check(!Blocked(), "Disc, TwinLine rules but no placed parts (nothing to stop): not stopped");

            // ── Masin tagasi Laser 1: kõik lubatud ──
            Show(sheet, twinRules);
            SharedState.SelectedMachineId = "laser1"; NestSmokeData.PumpUntil(() => false, 0.05);
            check(!Blocked() && twin.IsEnabled, "Laser 1 selected again: the TwinLine layout is editable and exportable again");
            // Masinad lehel lülitatakse Laser 1 TwinLine välja
            laser.TwinLine = false; SharedState.RaiseMachinesChanged(); NestSmokeData.PumpUntil(() => false, 0.1);
            check(Blocked(), "TwinLine switched off for the machine on the Machines page: the layout built with it is stopped too");
            laser.TwinLine = true; SharedState.RaiseMachinesChanged(); NestSmokeData.PumpUntil(() => false, 0.05);
            check(!Blocked(), "…and free again when the machine allows TwinLine");

            // ── Projekti avamine: TwinLine paigutus, kuid projekti masin ei luba TwinLine'i ──
            ProjectPlacedPart Saved(string id, double x) => new() { Id = id, Name = id, WidthMm = 20, HeightMm = 20, ThicknessMm = 10, MaterialKey = "must_teras__s355__10",
                Outlines = new() { new() { new(0, 0), new(20, 0), new(20, 20), new(0, 20) } }, X = x, Y = 10, Width = 20, Height = 20, TwinLine = true };
            ProjectNestingState Project() => new()
            {
                Gap = 5, Margin = 5, TwinLine = true,
                LayoutRules = new ProjectNestRules { Gap = 5, Margin = 5, TrueShape = true, TwinLine = true, TwinLineBeamMm = 0.125, TwinLinePerPart = true },
                Sheets = new() { new() { Index = 0, Width = 400, Height = 100, PlacedParts = new() { Saved("A", 10), Saved("B", 30.125) } } }
            };
            SharedState.SelectedMachineId = "disc"; NestSmokeData.PumpUntil(() => false, 0.05);
            status.Text = string.Empty;
            page.ImportProjectNestingState(Project());
            NestSmokeData.PumpUntil(() => false, 0.05);
            check(status.Text.Contains("Paigutus on tehtud TwinLine'iga") && status.Text.Contains("8kW Disc") && twin.IsChecked == false,
                $"opening a TwinLine project with Disc selected: the check box is off and the status says the layout is stopped („{status.Text}”)");
            check(Blocked(), "…and manual editing / rebuilding / export of it are stopped");
            SharedState.SelectedMachineId = "laser1"; NestSmokeData.PumpUntil(() => false, 0.05);
            page.ImportProjectNestingState(Project());
            check(!Blocked() && twin.IsChecked == true, "opening the same project with Laser 1 selected: the switch is on and nothing is stopped");

            // ── Inglise vaade ──
            settings.Language = "en";
            SharedState.SelectedMachineId = "disc"; NestSmokeData.PumpUntil(() => false, 0.1);
            status.Text = string.Empty;
            check(Blocked() && status.Text.StartsWith("The layout was built with TwinLine") && status.Text.Contains("8kW Disc"), $"English view: the stop message is in English („{status.Text}”)");
            settings.Language = "et";
            SharedState.SelectedMachineId = "laser1"; NestSmokeData.PumpUntil(() => false, 0.05);
            page.ImportProjectNestingState(null);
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
