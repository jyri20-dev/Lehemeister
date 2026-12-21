using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// STEP-import lehtmaterjalile (tulemas 2.7.27): dialoog „STEP-i detailid” (read, vaikevalik, kogused, korrutaja, liitmine, olekutekstid, valik,
/// kinnitamine, inglise keel) ja Kalkulatsiooni lehe voog <c>CalcPage.ImportStepFilesAsync</c> võltstöötajaga (StubWorker.cs, see exe
/// ise; Pythonit ei vaja): STEP-i enda paksus reale, lõppkontrolli lähteandmed, painutatud detail jääb lisamata, duplikaat liidetakse,
/// puuduv komponent annab selge teate, krahhinud fail ei maksa teisi, UI-lõim ei seisa töötaja ootamise ajal. Aknaid ega
/// dialooge ei avata: <see cref="StepImportHooks"/> asendab dialoogi ja sõnumikasti.
/// </summary>
sealed class StepImportSmoke : ISmokeSection
{
    sealed record FinalCheckIssueCodes(List<string> Codes) { public bool Has(string code) => Codes.Contains(code); }

    public string Title => "STEP import: parts dialog and calculation page flow";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), "step-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string? language = SharedState.Settings?.Language;
        try
        {
            Dialog(ctx, check, dir);
            Flow(ctx, check, dir);
        }
        finally
        {
            StepImportHooks.Reset();
            if (SharedState.Settings != null) SharedState.Settings.Language = language ?? "et";
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static string Golden(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", name + ".json"), Encoding.UTF8);

    static StepFileOutcome Outcome(string name, int index)
        => new() { Id = "f" + index, Path = $@"C:\synteetiline\{name}.step", Status = StepFileStatus.Ok, Result = StepJson.Deserialize<StepFileResult>(Golden(name))! };

    static T Field<T>(object target, string name) => (T)NestSmokeData.Get(target, name)!;

    static IEnumerable<object> Logical(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            yield return child;
            if (child is DependencyObject node)
                foreach (object nested in Logical(node)) yield return nested;
        }
    }

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static void Dialog(SmokeContext ctx, Action<bool, string> check, string dir)
    {
        var outcomes = new List<StepFileOutcome>
        {
            Outcome("p1_plate_holes", 0), Outcome("a2_mirror_pair", 1), Outcome("b1_bent_L", 2), Outcome("n4_round_tube", 3), Outcome("f1_face_2d", 4),
            new() { Id = "f5", Path = @"C:\synteetiline\kaputt.step", Status = StepFileStatus.Failed, Detail = "boom" },
            new() { Id = "f6", Path = @"C:\synteetiline\puudub.step", Status = StepFileStatus.NotFound },
        };
        if (SharedState.Settings != null) SharedState.Settings.Language = "et";
        var dialog = new StepPartsDialog();
        check(dialog.Rows.Count == 0 && dialog.MergeByGeometry && dialog.Multiplier == 1, "parts dialog: new StepPartsDialog() is an empty list (parameterless, no files, no network)");
        dialog.Load(outcomes, new StepEngineInfo { Name = "stub" });
        ctx.Exercise(dialog);
        var rows = dialog.Rows;
        StepPartRow Row(string name) => rows.First(r => r.Name.Contains(name));
        check(rows.Count == 8 && rows.Count(r => r.CanSelect) == 4 && rows.Count(r => r.Kind == "error") == 2,
            $"parts dialog: 8 rows (plate, merged left, right, bent, tube, 2D face, 2 files that failed), 4 can be added (rows {rows.Count})");
        check(rows.Where(r => r.IsSelected).Select(r => r.Name).OrderBy(n => n).SequenceEqual(new[] { "a2_mirror_pair – BracketL", "a2_mirror_pair – BracketR", "p1_plate_holes" }),
            "parts dialog: flat sheet parts are ticked by default, bent / tube / 2D face are not");
        check(!Row("b1_bent_L").CanSelect && !Row("n4_round_tube").CanSelect && Row("f1_face_2d").CanSelect && !Row("f1_face_2d").IsSelected,
            "parts dialog: a bent part and a tube cannot be ticked, a 2D face only by the user's choice");
        Row("b1_bent_L").IsSelected = true;
        check(!Row("b1_bent_L").IsSelected, "parts dialog: ticking a bent part has no effect");
        check(Row("BracketL").QuantityText == "5" && Row("BracketR").QuantityText == "1" && Row("p1_plate_holes").QuantityText == "1" && Row("BracketL").Instances == 5,
            "parts dialog: quantity = number in the file (BracketL 2 + CopyL 3 of the same shape = 5; the mirror image BracketR stays 1)");
        check(Row("b1_bent_L").StatusText.StartsWith("Painutatud detail – vajab lahtikäänamist") && Row("n4_round_tube").StatusText.StartsWith("Toru / profiil – toetus tulemas")
              && Row("p1_plate_holes").StatusText == "Lame detail" && Row("kaputt").StatusText.Contains("boom") && Row("puudub").StatusText == "Faili ei leitud",
            "parts dialog: statuses in Estonian: bent „vajab lahtikäänamist”, tube „toetus tulemas”, failed file with the reason");
        check(Row("p1_plate_holes").ThicknessText == "10" && Row("p1_plate_holes").SizeText == "200 × 100" && Row("p1_plate_holes").HolesText == "2" && Row("p1_plate_holes").CutText == "0.677"
              && Row("b1_bent_L").ThicknessText == "3" && Row("f1_face_2d").ThicknessText == "",
            $"parts dialog: thickness, size, holes and cut length columns ('{Row("p1_plate_holes").SizeText}', '{Row("p1_plate_holes").CutText}')");
        check(Logical(dialog).OfType<TextBlock>().Any(t => t.Text.StartsWith("Märgistusjooni STEP-ist ei tule") && t.Text.Contains("Märgistus lisa vajadusel käsitsi"))
              && !Row("p1_plate_holes").Tooltip.Contains("Märgistusjooni"),
            "parts dialog: one hint under the intro says that marking lines do not come from STEP (the row tooltips do not repeat it)");
        var summary = Field<TextBlock>(dialog, "_summary");
        var add = Field<Button>(dialog, "_add");
        check(summary.Text == "7 faili, 8 rida; valitud 3 rida, kokku 7 tk" && add.IsEnabled, $"parts dialog: summary '{summary.Text}', the add button is on");

        dialog.MultiplierText = "3";
        check(Row("BracketL").QuantityText == "15" && Row("BracketR").QuantityText == "3" && Row("p1_plate_holes").QuantityText == "3" && dialog.Multiplier == 3 && summary.Text.EndsWith("kokku 21 tk"),
            $"parts dialog: number of assemblies 3 multiplies every quantity (BracketL {Row("BracketL").QuantityText}, '{summary.Text}')");
        dialog.MultiplierText = "0";
        check(dialog.Multiplier == 1 && Row("BracketL").QuantityText == "15", "parts dialog: an invalid multiplier (0) changes nothing");
        dialog.MultiplierText = "1";

        Row("p1_plate_holes").QuantityText = "0";
        string? bad = dialog.Confirm();
        check(bad == "p1_plate_holes", $"parts dialog: Confirm names the first row with an invalid quantity ('{bad}')");
        Row("p1_plate_holes").QuantityText = "4";
        check(dialog.Confirm() == null && dialog.Selected.Count == 3 && dialog.Selected.Single(s => s.Group.Part.Name == "p1_plate_holes").Quantity == 4
              && dialog.Selected.Single(s => s.Group.Part.Name.EndsWith(" – BracketL")).Quantity == 5 && dialog.Selected.Single(s => s.Group.Part.Name.EndsWith(" – BracketL")).Group.Names.Count == 2,
            "parts dialog: Confirm fills Selected with the ticked rows and their quantities (the merged row carries both names)");

        Click(Field<Button>(dialog, "_selectNone"));
        check(rows.All(r => !r.IsSelected) && !add.IsEnabled && summary.Text.Contains("valitud 0 rida"), "parts dialog: „Tühjenda valik” unticks everything and switches the add button off");
        Click(Field<Button>(dialog, "_selectFlat"));
        check(rows.Count(r => r.IsSelected) == 4 && add.IsEnabled && !Row("b1_bent_L").IsSelected, "parts dialog: „Vali kõik lamedad” ticks every flat row (also the 2D face) and no other");
        dialog.MergeByGeometry = false;
        check(rows.Count == 9 && rows.Count(r => r.Name.EndsWith("CopyL")) == 1 && Row("BracketL").QuantityText == "2",
            "parts dialog: merging off lists BracketL, BracketR and CopyL on rows of their own");
        dialog.MergeByGeometry = true;
        check(rows.Count == 8, "parts dialog: merging on again");

        // English
        if (SharedState.Settings != null) SharedState.Settings.Language = "en";
        var english = new StepPartsDialog();
        english.Load(outcomes);
        ctx.Exercise(english);
        var grid = Field<DataGrid>(english, "_grid");
        var headers = grid.Columns.Select(c => c.Header as string).ToList();
        check(english.Title == "STEP parts" && headers.Contains("Thickness mm") && headers.Contains("Status") && !headers.Contains("Paksus mm"),
            $"parts dialog (English): title '{english.Title}' and the column headers are translated");
        var enRows = english.Rows;
        check(enRows.First(r => r.Name.Contains("b1_bent_L")).StatusText == "Bent part – needs unfolding; import the flat-pattern DXF"
              && enRows.First(r => r.Name.Contains("n4_round")).StatusText == "Tube / profile – support coming" && enRows.First(r => r.Name.Contains("puudub")).StatusText == "File not found"
              && Field<TextBlock>(english, "_summary").Text == "7 files, 8 rows; 3 rows selected, 7 pcs in total",
            "parts dialog (English): statuses and summary line are translated");
        var texts = Logical(english).OfType<TextBlock>().Select(t => t.Text).ToList();
        check(texts.Any(t => t.StartsWith("STEP carries no marking lines") && t.Contains("Add marking by hand when needed")), "parts dialog (English): the marking hint is in English");
        check(texts.Any(t => t.StartsWith("Choose the parts to add")) && !texts.Any(t => t.StartsWith("Vali detailid")) && Field<Button>(english, "_add").Content is string addText && addText.Contains("Add to calculation"),
            "parts dialog (English): the intro text and the add button are in English");
        if (SharedState.Settings != null) SharedState.Settings.Language = "et";
    }

    static void Flow(SmokeContext ctx, Action<bool, string> check, string dir)
    {
        var saved = SharedState.CalcRows.ToList();
        string savedMachine = SharedState.SelectedMachineId;
        SharedState.SelectedMachineId = string.Empty;
        using var log = NestSmokeData.TemporaryLog();
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        var rows = (ObservableCollection<CalcRowItem>)NestSmokeData.Get(calc, "_rows")!;
        rows.Clear();
        var messages = new List<(string Text, string Title, MessageBoxImage Icon)>();
        StepImportHooks.NoProgressWindow = true;
        StepImportHooks.Message = (text, title, icon) => messages.Add((text, title, icon));
        var import = typeof(CalcPage).GetMethod("ImportStepFilesAsync", NestSmokeData.Private)!;
        string File(string name, string content)
        {
            string path = Path.Combine(dir, name);
            System.IO.File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }
        StepImportService Service(StepImportSettings settings, params string[] scenario) => new(StepStubWorker.Command(scenario), settings);
        StepImportSettings Fast(StepImportSettings s) => new()
        {
            PollInterval = TimeSpan.FromMilliseconds(40), FileBaseTimeout = TimeSpan.FromSeconds(30), SecondsPerMegabyte = 0,
            StartupTimeout = TimeSpan.FromSeconds(60), MemoryCapBytes = s.MemoryCapBytes, Log = s.Log,
        };
        StepImportHooks.ServiceFactory = settings => (Service(Fast(settings)), new StepRuntimeStatus(StepRuntimeState.Ready, null, null));
        // As the click handler of the app does: started inside a dispatcher operation, so that the awaits continue on the UI thread (the parts
        // dialog is an STA object).
        Task Start(IReadOnlyList<string> files)
        {
            Task? started = null;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,
                new Action(() => started = (Task)import.Invoke(calc, new object?[] { files, null })!));
            NestSmokeData.PumpUntil(() => started != null, 10);
            return started ?? throw new InvalidOperationException("the import did not start");
        }
        object? RunImport(IReadOnlyList<string> files, out Task task, double seconds = 60)
        {
            var started = Start(files);
            NestSmokeData.PumpUntil(() => started.IsCompleted, seconds);
            task = started;
            return started.IsCompletedSuccessfully ? started.GetType().GetProperty("Result")!.GetValue(started) : null;
        }
        static T Get<T>(object? result, string property) => result == null ? default! : (T)result.GetType().GetProperty(property, NestSmokeData.Private)!.GetValue(result)!;

        try
        {
            // The dialog is replaced by a hook that ticks nothing extra: the default choice (flat parts) is added with the listed quantities.
            IReadOnlyList<StepPartRow>? shownRows = null;
            StepImportHooks.ShowParts = d => { shownRows = d.Rows.ToList(); return d.Confirm() == null; };
            string plate = File("näidis 10 mm.step", Golden("p1_plate_holes")), pair = File("paar.step", Golden("a2_mirror_pair")), bent = File("painutatud.step", Golden("b1_bent_L")),
                face = File("pind.step", Golden("f1_face_2d")), tube = File("toru.step", Golden("n4_round_tube"));
            var result = RunImport(new[] { plate, pair, bent, face, tube }, out var task);
            check(task.IsCompletedSuccessfully && Get<object>(result, "Outcome").ToString() == "Done" && Get<int>(result, "Added") == 3 && Get<int>(result, "Duplicates") == 0,
                "STEP import flow: plate, mirror pair, bent part, 2D face and tube: 3 rows added (the flat parts), nothing merged" + (task.IsFaulted ? ": " + task.Exception!.GetBaseException().Message : ""));
            check(shownRows != null && shownRows.Count == 6 && Get<int>(result, "SkippedBent") == 1 && Get<int>(result, "SkippedOther") == 1,
                $"STEP import flow: the dialog listed every part (6 rows), the bent part and the tube are counted as skipped ({shownRows?.Count})");
            var plateRow = rows.FirstOrDefault(r => r.Name == "p1_plate_holes");
            check(rows.Count == 3 && plateRow != null && plateRow.SourceType == "STEP" && plateRow.Thickness == 10 && plateRow.Quantity == 1 && plateRow.Outlines.Count == 3
                  && plateRow.Width == 200 && plateRow.Height == 100 && Math.Abs(plateRow.Perimeter - 677.08) < 0.01 && plateRow.PierceCount == 3 && Math.Abs(plateRow.Area - 19554.45) < 0.01,
                $"STEP import flow: the row has the STEP's own thickness 10 mm (like a BOX part), 3 contours, 200 × 100, exact cut length 677.08 and net area ({plateRow?.Thickness}, {plateRow?.Perimeter}, {plateRow?.Area})");
            check(plateRow != null && plateRow.SourceMeta.TryGetValue(FinalCheckInputBuilder.SourceThicknessKey, out var own) && Convert.ToDouble(own) == 10
                  && plateRow.ImportLevel == "ok" && plateRow.ImportDiagnostics.Contains("STEP-fail näidis 10 mm.step") && plateRow.SourceFile == plate,
                "STEP import flow: SourceMeta holds the part's own thickness for the final check (H4) and the Import column the source note");
            check(plateRow!.ImportDiagnostics.Contains("Märgistusjooni STEP-ist ei tule – märgistus lisa vajadusel käsitsi") && plateRow.ImportLevel == "ok" && plateRow.LiveImportNote.Length == 0,
                "STEP import flow: the Import column of every STEP row says that marking lines do not come from STEP (an info, the row stays ok)");
            // The row survives a project save and load (SourceMeta as JSON) and feeds the final check: H4 fires when the row thickness is changed away from the STEP's own.
            var roundTrip = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(System.Text.Json.JsonSerializer.Serialize(plateRow!.SourceMeta))!;
            double? ownBack = FinalCheckInputBuilder.MetaDouble(roundTrip, FinalCheckInputBuilder.SourceThicknessKey);
            check(ownBack == 10 && Math.Abs(FinalCheckInputBuilder.MetaDouble(roundTrip, "AreaMm2")!.Value - 19554.45) < 0.01 && FinalCheckInputBuilder.MetaString(roundTrip, "step_segments").Length > 100
                  && FinalCheckInputBuilder.MetaString(roundTrip, "step_class") == "flat",
                "STEP import flow: SourceMeta survives the project file (JSON): own thickness, exact area, exact segments");
            FinalCheckIssueCodes Codes(double rowThickness) => new(FinestSteelCalculator.Core.Services.FinalCheck.Evaluate(new FinalCheckInput
            {
                SelectedThicknessMm = rowThickness, SelectedMaterialThicknessMm = rowThickness, SelectedMaterialFound = true,
                Rows = new List<FinalCheckRow> { new() { RowId = "r1", Name = "p1_plate_holes", Quantity = 1, ThicknessMm = rowThickness, SourceThicknessMm = ownBack, MaterialMatchesSelected = true } },
            }).Select(i => i.Code).ToList());
            check(Codes(10).Has("H4") == false && Codes(8).Has("H4") && Codes(8).Has("H1") == false,
                "STEP import flow: final check H4 (the part's own thickness 10 mm against the row thickness 8 mm) fires from the STEP SourceMeta, and is quiet at 10 mm");
            var left = rows.FirstOrDefault(r => r.Name == "a2_mirror_pair – BracketL");
            var right = rows.FirstOrDefault(r => r.Name == "a2_mirror_pair – BracketR");
            check(left?.Quantity == 5 && right?.Quantity == 1 && left.Thickness == 5 && left.Outlines.Count == 1 && right!.Outlines.Count == 1,
                $"STEP import flow: BracketL + CopyL merge to 5 pcs, the mirrored BracketR is its own row ({left?.Quantity}, {right?.Quantity})");
            check(!rows.Any(r => r.Name.Contains("painutatud") || r.Name.Contains("toru") || r.Name.Contains("pind")), "STEP import flow: bent part, tube and (unticked) 2D face are not added");
            check(messages.Count == 1 && messages[0].Text.StartsWith("Lisatud 3 rida") && messages[0].Text.Contains("1 painutatud, 1 toru/profiil/muu, 0 faili") && messages[0].Title == "STEP import",
                $"STEP import flow: one summary message names the skipped parts ({messages.Count}: {messages.FirstOrDefault().Text})");
            // 2.7.27 viimistlus: the title of the message box says "STEP import" already; the text did too ("STEP import: lisatud 3 rida ...")
            check(messages.Count == 1 && !messages[0].Text.Contains("STEP import") && messages[0].Title == "STEP import",
                $"STEP import flow: the summary text does not repeat the title (title \"{messages.FirstOrDefault().Title}\", text starts \"{messages.FirstOrDefault().Text?[..Math.Min(40, messages.FirstOrDefault().Text?.Length ?? 0)]}\")");
            check(StepTexts.Fmt(StepTexts.SummaryAdded, "et", 3, 1) == "Lisatud 3 rida; 1 detaili kogus liideti olemasoleva rea kogusele."
                  && StepTexts.Fmt(StepTexts.SummaryAdded, "en", 3, 1) == "3 rows added; the quantity of 1 parts was added to an existing row."
                  && !StepTexts.SummaryAdded.Contains("STEP import") && !UiLanguage.Translate(StepTexts.SummaryAdded, "en").Contains("STEP import"),
                "STEP import flow: the summary line in Estonian and in English has no \"STEP import: \" prefix (the title carries it)");

            // The same files again: every part is the same row, the quantities add up.
            messages.Clear();
            result = RunImport(new[] { plate, pair }, out task);
            check(task.IsCompletedSuccessfully && Get<int>(result, "Added") == 0 && Get<int>(result, "Duplicates") == 3 && rows.Count == 3 && rows.First(r => r.Name == "p1_plate_holes").Quantity == 2
                  && rows.First(r => r.Name == "a2_mirror_pair – BracketL").Quantity == 10,
                $"STEP import flow: importing the same parts again adds to the quantities of the rows (duplicates {Get<int>(result, "Duplicates")}, plate x{rows.First(r => r.Name == "p1_plate_holes").Quantity})");

            // Price, weight and cut time of a STEP row come from the material entry of ITS OWN thickness (review round 1, finding 2), not from
            // the thickness selected on the page; a change of the thickness combo does not touch it, while rows without their own thickness follow it.
            var savedMachines = SharedState.Machines; var savedMaterials = SharedState.Materials; var savedSettings = SharedState.Settings;
            string savedGroup = SharedState.SelectedMaterialGroup, savedMark = SharedState.SelectedMaterialMark; double? savedThickness = SharedState.SelectedThicknessMm;
            try
            {
                var disc = new MachineConfig { Id = "disc", Name = "8kW Disc", SetupTimeMin = 0.3, HourlyRate = 120, GasHourlyRate = 10, ConsumablesHourlyRate = 5,
                    ActivityFactorPct = 100, BedWidthMm = 3000, BedHeightMm = 1500, RapidSpeedMmMin = 60000, Enabled = true, Visible = true };
                MaterialConfig Steel(double thickness, double pricePerKg) => new() { Key = $"must_teras__s355__{thickness:0.##}", Name = $"{thickness:0.##} S355", Group = "must_teras",
                    Mark = "S355", ThicknessMm = thickness, Density = 7.85, PricePerKg = pricePerKg };
                MaterialConfig s5 = Steel(5, 1.0), s8 = Steel(8, 1.5), s10 = Steel(10, 2.0), s12 = Steel(12, 2.5), s14 = Steel(14, 3.0);
                SharedState.Machines = new List<MachineConfig> { disc };
                SharedState.Materials = new List<MaterialConfig> { s5, s8, s10, s12 };
                SharedState.Settings = new AppSettings { OperatorHourlyRate = 0, OverheadPct = 10, MarginPct = 20, TotalTimeInPrice = false, ShowPricing = true };
                SharedState.SelectedMachineId = "disc";
                SharedState.SelectedMaterialGroup = s5.GroupLabel; SharedState.SelectedMaterialMark = "S355"; SharedState.SelectedThicknessMm = 5;
                calc.OnConfigLoaded();
                rows.Clear();
                messages.Clear();
                StepImportHooks.ShowParts = d => d.Confirm() == null;
                result = RunImport(new[] { plate }, out task);                                  // 10 mm plate with the 5 mm entry selected
                var step10 = rows.FirstOrDefault(r => r.Name == "p1_plate_holes")!;
                var contoursFor = typeof(CalcPage).GetMethod("ContoursFor", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!;
                double PriceWith(CalcRowItem row, MaterialConfig entry) => FinestSteelCalculator.Infrastructure.Services.PricingService.Calculate(row.Width, row.Height, row.Area, row.Perimeter,
                    row.Thickness, row.PierceCount, row.Quantity, entry, disc, SharedState.Settings, SharedState.Technologies, SharedState.CutTimeCalibration, SharedState.SelectedCutGas,
                    SharedState.CuttingParameters, (IReadOnlyList<ContourInfo>?)contoursFor.Invoke(null, new object[] { row }), SharedState.TruTopsRules).TotalPriceEur;
                check(task.IsCompletedSuccessfully && step10.Thickness == 10 && step10.MaterialKey == s10.Key && step10.LastResult != null,
                    $"STEP price: a 10 mm plate imported with the 5 mm entry selected is priced from the 10 mm entry of the selected material ({step10.MaterialKey})");
                double expected10 = PriceWith(step10, s10), mixed = PriceWith(step10, s5);
                check(expected10 > 0 && Math.Abs(step10.UnitPrice - expected10) < 1e-9 && Math.Abs(step10.UnitPrice - mixed) > 0.01,
                    $"STEP price: the unit price equals the price from the 10 mm entry ({step10.UnitPrice:0.00}), not the mixture of the 10 mm weight and the 5 mm entry ({mixed:0.00})");
                var viaBuilder = FinalCheckInputBuilder.MaterialFor(step10, s5.GroupLabel, "S355", 5);
                check(viaBuilder?.Key == s10.Key && FinalCheckInputBuilder.HasOwnThickness(step10) && step10.SourceMeta.ContainsKey(FinalCheckInputBuilder.SourceThicknessKey),
                    "STEP price: the final check resolves the row material the same way (entry of the row's own thickness)");

                var thicknessCombo = (ComboBox)calc.FindName("CbMaterialVariant")!;
                var plain = new CalcRowItem { Id = "plain", Name = "DXF-rida", SourceType = "DXF", Width = 100, Height = 100, Area = 10000, Perimeter = 400, PierceCount = 1, Quantity = 1, Thickness = 5 };
                rows.Add(plain);
                thicknessCombo.SelectedItem = "8 mm";
                check(step10.Thickness == 10 && step10.MaterialKey == s10.Key && Math.Abs(step10.UnitPrice - expected10) < 1e-9 && plain.Thickness == 8 && plain.MaterialKey == s8.Key,
                    $"STEP price: choosing 8 mm in the thickness combo leaves the STEP row at 10 mm and its price unchanged, a row without its own thickness follows (plain row {plain.Thickness} mm, {plain.MaterialKey})");

                // The Import column follows the CURRENT choice (review round 2): the info about the selected thickness was written once at import and went stale.
                check(step10.ImportLevel == "ok" && step10.ImportDiagnostics.Contains("erineb kalkulatsiooni valitud paksusest 8 mm") && !step10.SourceMeta["import_diagnostics"].ToString()!.Contains("erineb kalkulatsiooni")
                      && !plain.ImportDiagnostics.Contains("erineb"),
                    $"STEP note: after choosing 8 mm the Import column says that the STEP's 10 mm differs from the selected 8 mm (an info; nothing of it in the stored SourceMeta): {step10.ImportDiagnostics.Replace('\n', ' ')}");
                thicknessCombo.SelectedItem = "10 mm";
                check(step10.ImportLevel == "ok" && !step10.ImportDiagnostics.Contains("erineb") && step10.ImportDiagnostics.Contains("STEP-fail näidis 10 mm.step") && step10.MaterialKey == s10.Key,
                    "STEP note: choosing 10 mm again takes the note away (it does not go stale)");
                thicknessCombo.SelectedItem = "8 mm";

                // Edited by the user: the row follows its (new) thickness - the entry of that thickness - and H4 tells the part's own thickness differs.
                step10.Thickness = 12;
                var edited = FinalCheckInputBuilder.MaterialFor(step10, s5.GroupLabel, "S355", 8);
                check(edited?.Key == s12.Key, "STEP price: after the user edits the row thickness to 12 mm the entry of 12 mm is used (H4 reports the part's own 10 mm)");
                step10.Thickness = 10;

                // No entry of the STEP's thickness: Jüri's rule (2.7.19+, "unavailable thickness never uses another stock row") holds for a STEP row too -
                // it gets no price, no weight and no cutting time, and the Import column says why (the nearest entry is NOT a substitute).
                SharedState.Materials = new List<MaterialConfig> { s5, s8, s14 };
                calc.OnConfigLoaded();
                rows.Clear();
                result = RunImport(new[] { plate }, out task);
                var nearest = rows.FirstOrDefault();
                check(nearest != null && nearest.Thickness == 10 && nearest.MaterialKey.Length == 0 && nearest.LastResult == null && nearest.UnitPrice == 0 && nearest.CutTimeMin == 0 && nearest.WeightKg == 0
                      && nearest.ImportLevel == "warning" && nearest.ImportDiagnostics.Contains("10 mm kirjet ei ole") && nearest.ImportDiagnostics.Contains("hinda, kaalu ega lõikeaega ei arvutata"),
                    $"STEP price: no 10 mm entry for the selected material: no other entry prices the row (no material, price 0) and the Import column warns ({nearest?.MaterialKey}: {nearest?.ImportDiagnostics.Replace('\n', ' ')})");
                check(nearest != null && FinalCheckInputBuilder.MaterialFor(nearest, s5.GroupLabel, "S355", 5) == null && !nearest.SourceMeta["import_diagnostics"].ToString()!.Contains("kirjet ei ole") && nearest.LiveImportWarning,
                    "STEP note: the final check resolves no material either (no silent substitution); the warning is the page's live note, not part of the stored SourceMeta");

                // The warning follows the choice (review round 2): a material that has a 10 mm entry takes it away, the old one brings it back.
                var recalcAll = typeof(CalcPage).GetMethod("RecalcAll", NestSmokeData.Private)!;
                SharedState.Materials = new List<MaterialConfig> { s5, s8, s10, s14 };
                calc.OnConfigLoaded();
                recalcAll.Invoke(calc, null);
                check(nearest!.MaterialKey == s10.Key && nearest.LastResult != null && nearest.UnitPrice > 0 && nearest.ImportLevel == "ok" && !nearest.ImportDiagnostics.Contains("kirjet ei ole") && nearest.ImportDiagnostics.Contains("STEP-fail näidis 10 mm.step"),
                    $"STEP note: after the materials table gets a 10 mm entry the row is priced from it and the warning is gone ({nearest.MaterialKey}: {nearest.ImportDiagnostics.Replace('\n', ' ')})");
                SharedState.Materials = new List<MaterialConfig> { s5, s8, s14 };
                calc.OnConfigLoaded();
                recalcAll.Invoke(calc, null);
                check(nearest.MaterialKey.Length == 0 && nearest.UnitPrice == 0 && nearest.ImportLevel == "warning" && nearest.ImportDiagnostics.Contains("10 mm kirjet ei ole"), "STEP note: without the 10 mm entry the warning is back");

                // A project that has just been opened (review of the first port, minor 4): the rows come from the project file - SourceMeta read back as JSON,
                // no live notes (they are not saved) - and OnProjectLoaded (→ RefreshStepLiveNotes) judges them against the choice the project restored.
                var fromFile = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(System.Text.Json.JsonSerializer.Serialize(nearest.SourceMeta))!;
                rows.Clear();
                var reopened = new CalcRowItem { Id = "reopened", Name = "p1_plate_holes", SourceType = "STEP", SourceMeta = fromFile, Thickness = 10, Width = 200, Height = 100, Area = 19554.45,
                    Perimeter = 677.08, PierceCount = 3, Quantity = 1 };
                rows.Add(reopened);
                check(reopened.LiveImportNote.Length == 0 && reopened.ImportLevel == "ok" && FinalCheckInputBuilder.HasOwnThickness(reopened),
                    "STEP project open: a row read back from the project file has the stored notes only (no live note yet) and still knows its own thickness (SourceMeta is JSON)");
                SharedState.SelectedMaterialGroup = s5.GroupLabel; SharedState.SelectedMaterialMark = "S355"; SharedState.SelectedThicknessMm = 8;
                calc.OnProjectLoaded();
                check(reopened.ImportLevel == "warning" && reopened.LiveImportWarning && reopened.ImportDiagnostics.Contains("10 mm kirjet ei ole") && reopened.MaterialKey.Length == 0 && reopened.UnitPrice == 0,
                    $"STEP project open: OnProjectLoaded gives the row the warning of the restored choice (no 10 mm entry): {reopened.ImportDiagnostics.Replace('\n', ' ')}");
                SharedState.Materials = new List<MaterialConfig> { s5, s8, s10, s14 };
                calc.OnConfigLoaded();
                reopened.SetLiveImport("vana märge", true);                                       // what an earlier choice left behind
                calc.OnProjectLoaded();
                check(reopened.ImportLevel == "ok" && !reopened.ImportDiagnostics.Contains("vana märge") && !reopened.ImportDiagnostics.Contains("kirjet ei ole") && reopened.MaterialKey == s10.Key && reopened.UnitPrice > 0,
                    "STEP project open: after opening a project whose material has the 10 mm entry the stale note is gone and the row is priced from that entry");
                // RefreshStepLiveNotes itself (without the page's own recalculation): it takes a stale note away and brings the right one.
                var refresh = typeof(CalcPage).GetMethod("RefreshStepLiveNotes", NestSmokeData.Private)!;
                reopened.SetLiveImport("vana märge", true);
                refresh.Invoke(calc, null);
                check(reopened.ImportLevel == "ok" && !reopened.ImportDiagnostics.Contains("vana märge"), "STEP project open: RefreshStepLiveNotes replaces a stale live note with the one of the current choice");
                SharedState.Materials = new List<MaterialConfig> { s5, s8, s14 };
                calc.OnConfigLoaded();
                refresh.Invoke(calc, null);
                check(reopened.ImportLevel == "warning" && reopened.ImportDiagnostics.Contains("10 mm kirjet ei ole"), "STEP project open: RefreshStepLiveNotes shows the warning when the choice has no entry of the row's thickness");

            }
            finally
            {
                // The combos back to "nothing selected" (the thickness combo is emptied by the mark combo), then the state as it was.
                ((ComboBox)calc.FindName("CbMaterialMark")!).SelectedIndex = 0;
                ((ComboBox)calc.FindName("CbMaterialGroup")!).SelectedIndex = 0;
                ((ComboBox)calc.FindName("CbMachine")!).SelectedIndex = -1;
                SharedState.Machines = savedMachines; SharedState.Materials = savedMaterials; SharedState.Settings = savedSettings;
                SharedState.SelectedMaterialGroup = savedGroup; SharedState.SelectedMaterialMark = savedMark; SharedState.SelectedThicknessMm = savedThickness;
                SharedState.SelectedMachineId = string.Empty;
                rows.Clear();
            }

            // 2D face chosen by the user: no thickness, the row uses the selected thickness; without a selection (2.7.28: the program no longer picks 3 mm)
            // the row has 0 mm (not chosen) and warns; the operator chooses the thickness.
            rows.Clear();
            StepImportHooks.ShowParts = d => { foreach (var r in d.Rows.Where(r => r.CanSelect)) r.IsSelected = true; return d.Confirm() == null; };
            result = RunImport(new[] { face }, out task);
            var faceRow = rows.FirstOrDefault();
            check(task.IsCompletedSuccessfully && rows.Count == 1 && faceRow!.Thickness == 0 && !faceRow.SourceMeta.ContainsKey(FinalCheckInputBuilder.SourceThicknessKey) && faceRow.ImportLevel == "warning"
                  && faceRow.ImportDiagnostics.Contains("ainult 2D pind") && faceRow.ImportDiagnostics.Contains("kui paksus on valimata, vali see"),
                $"STEP import flow: a 2D face without a selected thickness has 0 mm (not chosen by the program) and a warning that asks for one, no source thickness for H4 (thickness {faceRow?.Thickness})");

            // A part the worker cannot read does not cost the others; the message lists it.
            rows.Clear();
            messages.Clear();
            StepImportHooks.ShowParts = d => d.Confirm() == null;
            result = RunImport(new[] { plate, File("krahh.step", "CRASH"), File("vigane.step", "FAIL"), pair }, out task);
            check(task.IsCompletedSuccessfully && Get<int>(result, "Added") == 3 && Get<int>(result, "FailedFiles") == 2 && rows.Count == 3,
                $"STEP import flow: a crashed and an unreadable file leave the other files intact (added {Get<int>(result, "Added")}, failed {Get<int>(result, "FailedFiles")})");
            check(messages.Count == 1 && messages[0].Icon == MessageBoxImage.Warning && messages[0].Text.Contains("krahh.step") && messages[0].Text.Contains("vigane.step") && messages[0].Text.Contains("2 faili ei õnnestunud lugeda"),
                $"STEP import flow: the message names both failed files ({messages.FirstOrDefault().Text?.Replace('\n', ' ')})");

            // Cancel in the dialog: nothing is added.
            rows.Clear();
            messages.Clear();
            StepImportHooks.ShowParts = _ => false;
            result = RunImport(new[] { plate }, out task);
            check(task.IsCompletedSuccessfully && Get<object>(result, "Outcome").ToString() == "Cancelled" && rows.Count == 0 && messages.Count == 0, "STEP import flow: „Katkesta” in the parts dialog adds nothing and says nothing");

            // Missing runtime: a clear message, no crash, nothing added.
            messages.Clear();
            StepImportHooks.ShowParts = d => d.Confirm() == null;
            foreach (var state in new[] { StepRuntimeState.PythonMissing, StepRuntimeState.ComponentMissing, StepRuntimeState.WorkerFilesMissing })
            {
                messages.Clear();
                StepImportHooks.ServiceFactory = _ => (null, new StepRuntimeStatus(state, null, null));
                result = RunImport(new[] { plate }, out task);
                bool setup = messages.Count == 1 && (state == StepRuntimeState.WorkerFilesMissing || messages[0].Text.Contains("Setup-Import.cmd step"));
                check(task.IsCompletedSuccessfully && Get<object>(result, "Outcome").ToString() == "RuntimeMissing" && rows.Count == 0 && setup && messages[0].Icon == MessageBoxImage.Warning,
                    $"STEP import flow: {state}: a warning that points to Setup-Import.cmd step, no rows, no exception");
            }
            StepImportHooks.ServiceFactory = settings => (Service(Fast(settings), "global:ocp_missing"), new StepRuntimeStatus(StepRuntimeState.Ready, null, null));
            messages.Clear();
            result = RunImport(new[] { plate }, out task);
            check(task.IsCompletedSuccessfully && Get<object>(result, "Outcome").ToString() == "RuntimeMissing" && messages.Count == 1 && messages[0].Text.Contains("Setup-Import.cmd step"),
                "STEP import flow: a worker that reports the missing OpenCascade component gets the same message");
            // 2.7.27 integrator: the same report while OCP IS installed (a library that does not load, here a path too long) shows the worker's reason
            StepImportHooks.ServiceFactory = settings => (Service(new StepImportSettings
                {
                    PollInterval = TimeSpan.FromMilliseconds(40), StartupTimeout = TimeSpan.FromSeconds(60), MemoryCapBytes = settings.MemoryCapBytes, Log = settings.Log,
                    ComponentInstalled = _ => true,
                }, "global:ocp_missing=DLL load failed while importing OCP: The filename or extension is too long. (the STEP component is not installed: run Setup-Import.cmd step)"),
                new StepRuntimeStatus(StepRuntimeState.Ready, null, null));
            messages.Clear();
            result = RunImport(new[] { plate }, out task);
            check(task.IsCompletedSuccessfully && Get<object>(result, "Outcome").ToString() == "Failed" && messages.Count == 1
                  && messages[0].Text.Contains("on paigaldatud, kuid ei käivitu: DLL load failed") && messages[0].Text.Contains("liiga pikk") && !messages[0].Text.Contains("laeb alla"),
                $"STEP import flow: ocp_missing while OpenCascade is installed shows the worker's real reason (path too long), not the install hint ({messages.FirstOrDefault().Text})");
            StepImportHooks.ServiceFactory = settings => (Service(Fast(settings), "silent-exit:7"), new StepRuntimeStatus(StepRuntimeState.Ready, null, null));
            messages.Clear();
            result = RunImport(new[] { plate }, out task);
            check(task.IsCompletedSuccessfully && Get<object>(result, "Outcome").ToString() == "Failed" && messages.Count == 1 && messages[0].Text.StartsWith("STEP-i analüüs ei õnnestunud") && messages[0].Text.Contains("7"),
                $"STEP import flow: a worker that dies before the first file: „STEP-i analüüs ei õnnestunud” with the exit code ({messages.FirstOrDefault().Text})");

            // English messages follow the language setting.
            if (SharedState.Settings != null) SharedState.Settings.Language = "en";
            StepImportHooks.ServiceFactory = _ => (null, new StepRuntimeStatus(StepRuntimeState.ComponentMissing, null, null));
            messages.Clear();
            RunImport(new[] { plate }, out task);
            check(messages.Count == 1 && messages[0].Text.StartsWith("STEP support is not installed") && messages[0].Title == "STEP import", "STEP import flow (English): the message and its title are translated");
            if (SharedState.Settings != null) SharedState.Settings.Language = "et";

            // The UI thread is free while the worker works (the hook pump counts the dispatcher's heartbeat).
            StepImportHooks.ServiceFactory = settings => (Service(Fast(settings)), new StepRuntimeStatus(StepRuntimeState.Ready, null, null));
            StepImportHooks.ShowParts = d => d.Confirm() == null;
            rows.Clear();
            messages.Clear();
            // The heartbeat is measured against a BASELINE taken on the same machine in the same state (a second of idle pumping): a loaded computer
            // (garbage collection, antivirus, another process) delays a dispatcher tick by a few hundred ms (one run showed 557 ms against the old fixed 500 ms;
            // under a full test run next to other builds the UI thread's own honest work - building the dialog, the first JIT - took over 1.2 s), but a UI thread
            // that really waits for the worker stands still for the whole time the worker takes. 2.7.27 integrator: the limit is the baseline + 2000 ms (at most
            // 3000 ms) and the worker takes 4 s, longer than any limit, so a UI thread that waits for it is still seen; the check is proved able to see a
            // freeze by blocking the dispatcher on purpose for as long as the worker takes.
            const int workerMs = 4000;
            var beat = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
            var stamps = new List<long>();
            beat.Tick += (_, _) => stamps.Add(Stopwatch.GetTimestamp());
            double Longest(List<long> s2) => s2.Count < 2 ? 9999 : s2.Zip(s2.Skip(1), (x, y) => (y - x) * 1000.0 / Stopwatch.Frequency).Max();
            beat.Start();
            var idleWatch = Stopwatch.StartNew();
            NestSmokeData.PumpUntil(() => idleWatch.Elapsed.TotalSeconds >= 1.0, 10);
            double idleGap = Longest(stamps);
            double gapLimit = Math.Min(workerMs - 1000, idleGap + 2000);
            stamps.Clear();
            var watch = Stopwatch.StartNew();
            var slowTask = Start(new[] { plate, File("aeglane.step", "SLOW:" + workerMs.ToString(System.Globalization.CultureInfo.InvariantCulture)), pair });
            NestSmokeData.PumpUntil(() => slowTask.IsCompleted, 60);
            double worstGap = Longest(stamps);
            int beats = stamps.Count;
            stamps.Clear();
            stamps.Add(Stopwatch.GetTimestamp());                  // the last heartbeat before the block (the block runs on the first pump, before any tick)
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() => System.Threading.Thread.Sleep(workerMs)));
            var frozen = Stopwatch.StartNew();
            NestSmokeData.PumpUntil(() => frozen.Elapsed.TotalSeconds >= workerMs / 1000.0 + 0.7, 15);
            double frozenGap = Longest(stamps);
            beat.Stop();
            check(slowTask.IsCompletedSuccessfully && watch.Elapsed.TotalSeconds >= workerMs / 1000.0 - 0.1 && beats >= 20 && worstGap < gapLimit,
                $"STEP import flow: while the worker works the UI thread keeps running ({beats} heartbeats in {watch.Elapsed.TotalSeconds:0.0} s, the longest gap {worstGap:0} ms, limit {gapLimit:0} ms = baseline {idleGap:0} ms + 2000 ms)");
            check(frozenGap >= workerMs - 100 && frozenGap > gapLimit, $"STEP import flow: the heartbeat check sees a real freeze (a dispatcher blocked for {workerMs} ms shows a gap of {frozenGap:0} ms against the limit {gapLimit:0} ms)");

            // A mixed selection (DWG + DXF + STEP) through the page's own entry point (ImportCadFilesAsync, which the "CAD fail" click calls): the DWG / DXF part
            // is done first (one pass, Jüri's cleaner and units dialog replaced by hooks), then the STEP part; cancelling the first part does not start the STEP worker.
            rows.Clear();
            messages.Clear();
            string cadDxf = Path.Combine(dir, "segavalik.dxf");
            var cadDoc = new netDxf.DxfDocument();
            cadDoc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
            cadDoc.Entities.Add(new netDxf.Entities.Polyline2D(new[] { new netDxf.Entities.Polyline2DVertex(0, 0), new netDxf.Entities.Polyline2DVertex(20, 0),
                new netDxf.Entities.Polyline2DVertex(20, 10), new netDxf.Entities.Polyline2DVertex(0, 10) }, true));
            cadDoc.Save(cadDxf);
            string cadSource = Path.Combine(dir, "segavalik-dwg.dxf");
            var dwgDoc = new netDxf.DxfDocument();
            dwgDoc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
            dwgDoc.Entities.Add(new netDxf.Entities.Polyline2D(new[] { new netDxf.Entities.Polyline2DVertex(0, 0), new netDxf.Entities.Polyline2DVertex(10, 0),
                new netDxf.Entities.Polyline2DVertex(10, 5), new netDxf.Entities.Polyline2DVertex(0, 5) }, true));
            dwgDoc.Entities.Add(new netDxf.Entities.AlignedDimension(new netDxf.Vector2(0, 0), new netDxf.Vector2(10, 0), 2) { UserText = "100 mm" });
            dwgDoc.Save(cadSource);
            string cadDwg = Path.Combine(dir, "segavalik.dwg");
            ACadSharp.IO.DwgWriter.Write(cadDwg, ACadSharp.IO.DxfReader.Read(cadSource));
            var dxfProbe = ((IDxfImportService)ctx.Services[typeof(IDxfImportService)]).ParseAsync(cadDxf).GetAwaiter().GetResult();   // a clean file: no summary message box may appear
            var cleanerCalls = new List<string[]>();
            Func<string[], List<Part>?> realCleaner = files =>
            {
                cleanerCalls.Add(files);
                var request = new Dictionary<string, object> { ["input"] = files[0], ["layers"] = "", ["join_tolerance"] = .1 };
                var analysed = Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, Path.Combine(dir, "cad-work"), CancellationToken.None)).GetAwaiter().GetResult();
                var made = DrawingContours.MakeParts(analysed.Contours.Select(c => c.Points), 10 * analysed.Stats["dimension_scale"].GetDouble(), "dwg");
                foreach (var made1 in made) made1.SourceMeta["prepared_source"] = files[0];
                return made;
            };
            int factoryCalls = 0, unitCalls = 0;
            StepImportHooks.ServiceFactory = settings => { factoryCalls++; return (Service(Fast(settings)), new StepRuntimeStatus(StepRuntimeState.Ready, null, null)); };
            StepImportHooks.ConfirmUnits = read => { unitCalls++; return true; };
            StepImportHooks.CleanDwg = realCleaner;
            var importCad = typeof(CalcPage).GetMethod("ImportCadFilesAsync", NestSmokeData.Private)!;
            Task<bool> StartCad(IReadOnlyList<string> files)
            {
                Task<bool>? started = null;
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,
                    new Action(() => started = (Task<bool>)importCad.Invoke(calc, new object?[] { files })!));
                NestSmokeData.PumpUntil(() => started != null, 10);
                var task2 = started ?? throw new InvalidOperationException("the CAD import did not start");
                NestSmokeData.PumpUntil(() => task2.IsCompleted, 120);
                return task2;
            }
            if (dxfProbe.NeedsAttention || dxfProbe.IsBlocked)
                check(false, "STEP import (mixed selection): the synthetic DXF needs attention, the page would show a message box - the test file is wrong");
            else
            {
                var mixed = StartCad(new[] { plate, cadDxf, pair, cadDwg });             // the order of the selection is deliberately STEP first
                bool mixedDone = mixed.IsCompletedSuccessfully && mixed.Result;
                var nonStep = rows.Where(r => r.SourceType != "STEP").ToList();
                var stepRows = rows.Where(r => r.SourceType == "STEP").ToList();
                check(mixedDone && cleanerCalls.Count == 1 && cleanerCalls[0].Length == 1 && cleanerCalls[0][0] == cadDwg && unitCalls == 1 && factoryCalls == 1 && messages.Count == 0,
                    $"STEP import (mixed selection DWG + DXF + STEP): the cleaner got only the DWG file, the units step only the DXF read, the STEP worker started once, no message ({cleanerCalls.Count} cleaner, {unitCalls} units, {factoryCalls} worker calls, {messages.Count} messages)"
                    + (mixed.IsFaulted ? ": " + mixed.Exception!.GetBaseException().Message : ""));
                check(rows.Count == 2 + 3 && nonStep.Count == 2 && stepRows.Count == 3 && rows.Take(2).All(r => r.SourceType != "STEP") && rows.Skip(2).All(r => r.SourceType == "STEP")
                      && nonStep.Any(r => Math.Abs(r.Width - 20) < .01 && Math.Abs(r.Height - 10) < .01) && nonStep.Any(r => Math.Abs(r.Width - 100) < .01 && Math.Abs(r.Height - 50) < .01),
                    $"STEP import (mixed selection): the DXF row and the cleaned DWG row come first, the 3 STEP rows after them ({string.Join(" | ", rows.Select(r => r.SourceType + ":" + r.Name + " " + r.Width + "x" + r.Height))})");

                // The user cancels Jüri's cleaner: nothing is added and the STEP worker is not started.
                rows.Clear(); cleanerCalls.Clear(); unitCalls = 0; factoryCalls = 0; messages.Clear();
                StepImportHooks.CleanDwg = files => { cleanerCalls.Add(files); return null; };
                var cancelled = StartCad(new[] { cadDwg, cadDxf, plate });
                check(cancelled.IsCompletedSuccessfully && !cancelled.Result && rows.Count == 0 && cleanerCalls.Count == 1 && factoryCalls == 0 && unitCalls == 0,
                    $"STEP import (mixed selection): cancelling the DWG cleaner adds nothing and does not start the STEP worker ({rows.Count} rows, {factoryCalls} worker calls)");

                // Without DWG the cleaner is not opened; without STEP the worker is not started; STEP alone needs neither.
                StepImportHooks.CleanDwg = realCleaner;
                rows.Clear(); cleanerCalls.Clear(); unitCalls = 0; factoryCalls = 0;
                var dxfOnly = StartCad(new[] { cadDxf });
                check(dxfOnly.IsCompletedSuccessfully && dxfOnly.Result && rows.Count == 1 && cleanerCalls.Count == 0 && factoryCalls == 0 && unitCalls == 1,
                    $"STEP import (mixed selection): a DXF alone opens no cleaner and no STEP worker ({rows.Count} rows)");
                rows.Clear(); unitCalls = 0;
                var stepOnly = StartCad(new[] { plate, pair });
                check(stepOnly.IsCompletedSuccessfully && stepOnly.Result && rows.Count == 3 && rows.All(r => r.SourceType == "STEP") && cleanerCalls.Count == 0 && unitCalls == 0 && factoryCalls == 1,
                    $"STEP import (mixed selection): STEP files alone open neither the cleaner nor the units step ({rows.Count} rows)");
                rows.Clear(); factoryCalls = 0;
                var dwgOnly = StartCad(new[] { cadDwg });
                check(dwgOnly.IsCompletedSuccessfully && dwgOnly.Result && rows.Count == 1 && cleanerCalls.Count == 1 && unitCalls == 0 && factoryCalls == 0,
                    $"STEP import (mixed selection): a DWG alone goes through Jüri's cleaner only ({rows.Count} rows, {unitCalls} units steps)");
            }
            StepImportHooks.CleanDwg = null;
            StepImportHooks.ConfirmUnits = null;
            StepImportHooks.ServiceFactory = settings => (Service(Fast(settings)), new StepRuntimeStatus(StepRuntimeState.Ready, null, null));
            rows.Clear();

            // File types.
            var isStep = typeof(CalcPage).GetMethod("IsStepFile", NestSmokeData.Private)!;
            check(new[] { "a.step", "A.STEP", "b.stp", @"C:\x\Y.Stp" }.All(p => (bool)isStep.Invoke(null, new object[] { p })!) && new[] { "a.dxf", "a.box", "step", "a.step.txt" }.All(p => !(bool)isStep.Invoke(null, new object[] { p })!),
                "STEP import: .step and .stp (any case) go to the STEP worker, .dxf and .box do not");
            check(StepTexts.PickFilter.Contains("*.dwg;*.dxf;*.box;*.step;*.stp") && UiLanguage.Translate(StepTexts.PickFilter, "en").Contains("Parts (*.dwg;*.dxf;*.box;*.step;*.stp)|*.dwg;*.dxf;*.box;*.step;*.stp")
                  && StepTexts.PickTitle.Contains("DWG") && UiLanguage.Translate(StepTexts.PickTitle, "en").Contains("DWG"),
                "STEP import: the CAD file dialog offers DWG (Jüri's batch cleaner), DXF, BOX and STEP together (Estonian and English)");
        }
        finally
        {
            StepImportHooks.Reset();
            rows.Clear();
            foreach (var r in saved) rows.Add(r);
            SharedState.SelectedMachineId = savedMachine;
            if (SharedState.Settings != null) SharedState.Settings.Language = "et";
        }
    }
}
