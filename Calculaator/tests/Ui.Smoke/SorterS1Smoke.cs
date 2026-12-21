using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// Sorteerija S1 (Jüri 21.10.2026 vastused 3, 6, 8, 9): „Lisa CAD” sildiga joonis (Jüri DxfSorter.Core, pin'itud koopia) → dialoog „Joonise detailid” →
/// mitu kalkulatsiooni rida. Sama nimega detailid POS1, POS2 …, nimi kuni 12 märki (Core'i reegel), sildi paksus rea oma paksusena, paksuseta 0,
/// loetamatu joonis ja toetamata kontuur selge põhjusega, Core lapsprotsessis (Calculaator.exe --sorter-host, aja- ja mälupiir), „Lisa ja ava Nesting”
/// ning iga paksus oma vahega (NestRules.AutomaticGapByThickness). Ainult jooksu ajal loodud sünteetilised failid ajutises kaustas.
/// </summary>
sealed class SorterS1Smoke : ISmokeSection
{
    public string Title => "sorter S1: labelled drawing to several calculation rows (DxfSorter.Core child process)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), "s1-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            Source(check);
            Naming(check);
            Host(check, dir);
            Child(check, dir);
            Spacing(check);
            Page(ctx, dir);
            Texts(check);
            RealFiles(ctx, dir);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── 0. The pinned copy of Jüri's Core ───────────────────────────────────────────────────────────────────────────────
    static void Source(Action<bool, string> check)
    {
        string? root = FindRepo();
        check(root != null, "the repository root is found from the test folder");
        if (root == null) return;
        string folder = Path.Combine(root, "third-party", "dxfsorter", "DxfSorter.Core");
        string manifest = Path.Combine(root, "third-party", "dxfsorter", "SORTER_SOURCE.md");
        check(File.Exists(manifest) && File.ReadAllText(manifest).Contains(SorterSource.Commit), "SORTER_SOURCE.md names the pinned commit of DxfSorter.Core");
        if (!File.Exists(manifest)) return;
        var listed = File.ReadAllLines(manifest).Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\| `([^`]+\.vb)` \| `([0-9a-f]{64})` \|")).Where(m => m.Success)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);
        var files = Directory.GetFiles(folder, "*.vb").Select(Path.GetFileName).ToList();
        var changed = files.Where(f => !listed.TryGetValue(f!, out string? hash) || hash != Sha256NoCr(Path.Combine(folder, f!))).ToList();
        check(files.Count > 30 && listed.Count == files.Count && changed.Count == 0,
            $"every vendored Core file has the SHA-256 of SORTER_SOURCE.md (byte-identical to Jüri's commit): {files.Count} files, {listed.Count} listed, changed: {string.Join(", ", changed)}");
        // Rules stay in Core: Calculaator's own code has no label parsing of its own.
        var own = Directory.GetFiles(Path.Combine(root, "src", "Calculaator.App"), "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("QUANTITY=", StringComparison.Ordinal) || File.ReadAllText(f).Contains("PART_NAME[", StringComparison.Ordinal)).ToList();
        check(own.Count == 0, $"no label rule of the sorter is copied into Calculaator (PART_NAME / QUANTITY patterns only in Core): {string.Join(", ", own.Select(Path.GetFileName))}");
    }

    static string? FindRepo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Calculaator.sln"))) return d.FullName;
        return null;
    }

    static string Sha256NoCr(string path)
    {
        var bytes = File.ReadAllBytes(path).Where(b => b != 13).ToArray();
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
    }

    // ── 1. Names: POS1 … for the same name, 12 characters (Core's rule), unique among the ticked parts ───────────────
    static void Naming(Action<bool, string> check)
    {
        SorterPartRow Row(string file, int index, string name, bool ready = true, string? thickness = "5") => SorterPartRow.From(file, new SorterPartInfo
        { Index = index, Name = name, Quantity = 2, Thickness = thickness, Status = ready ? "Valmis" : "Detaili kontuur on toetamata objekt: SPLINE", Ready = ready }, 1);
        var rows = new List<SorterPartRow> { Row("a.dxf", 0, "PLATE"), Row("a.dxf", 1, "POS1"), Row("a.dxf", 2, "plate"), Row("a.dxf", 3, "PLATE"), Row("a.dxf", 4, "X"),
            Row("b.dxf", 0, "PLATE"), Row("b.dxf", 1, "X"), Row("b.dxf", 2, "X") };
        SorterNaming.AssignAutomaticNames(rows);
        check(rows[0].Name == "POS2" && rows[2].Name == "POS3" && rows[3].Name == "POS4" && rows[1].Name == "POS1" && rows[4].Name == "X"
              && rows[5].Name == "PLATE" && rows[6].Name == "POS1" && rows[7].Name == "POS2" && rows[0].LabelName == "PLATE",
            $"same name in one drawing (case-insensitive): POS1, POS2 …, a POS number already used in the drawing is skipped, other drawings separately: {string.Join(",", rows.Select(r => r.Name))}");
        foreach (var r in rows) r.IsSelected = true;
        check(SorterNaming.Validate(rows) == 0 && rows.All(r => r.NameError == null), "the numbered names are valid and unique");
        rows[4].Name = "ABCDEFGHIJKLM"; rows[6].Name = "pos2";
        int errors = SorterNaming.Validate(rows);
        check(errors == 3 && rows[4].NameError!.Contains("13 märki") && rows[6].NameError != null && rows[7].NameError != null && rows[4].Kind == "error" && rows[4].StatusText.StartsWith("Nimi ei sobi"),
            $"13 characters is refused by Core's own rule (12 allowed, not shortened); two ticked parts of one drawing with one name are both red ({errors}: {rows[4].NameError})");
        rows[6].IsSelected = false;
        check(SorterNaming.Validate(rows) == 1 && rows[6].NameError == null && rows[7].NameError == null, "unticking one of the two clears the duplicate");
        rows[4].Name = "AB/CD"; check(SorterNaming.Validate(rows) == 0, "'/' is cleaned to '-' as in the sorter (02/21 → 02-21) and is allowed");
        var bad = Row("c.dxf", 0, "Z", ready: false);
        bad.IsSelected = true;
        check(!bad.CanSelect && !bad.IsSelected && bad.Kind == "error" && bad.StatusText.Contains("SPLINE"), "a part Core could not separate cannot be ticked and shows Core's reason");
        var none = Row("c.dxf", 1, "N", thickness: null);
        check(none.ThicknessMissing && none.TryThickness(out var t0) && t0 == null && !none.ThicknessEdited, "a label without a thickness: the cell is empty ('valimata'), nothing is chosen");
        none.ThicknessText = "6,5";
        check(!none.ThicknessMissing && none.TryThickness(out var t1) && t1 == 6.5 && none.ThicknessEdited, "a thickness typed in the dialog (6,5) is the part's own, marked as edited");
        none.ThicknessText = "abc";
        check(!none.TryThickness(out _), "a thickness that is not a positive number is refused");
        check(SortedPartsDialog.ThicknessSummary(new[] { Row("d", 0, "A", thickness: "5"), Row("d", 1, "B", thickness: "8"), Row("d", 2, "C", thickness: "5"), Row("d", 3, "D", thickness: null) })
              == "Paksused: 5 mm × 2, 8 mm × 1, paksuseta 1", "the footer sums the thicknesses of the ticked parts");

        // Quantities: a label without a quantity stays empty (not 1), the operator's quantity survives a new number of sets.
        var noQty = SorterPartRow.From("e.dxf", new SorterPartInfo { Index = 0, Name = "Q", Quantity = 0, Thickness = "5", Status = "Valmis", Ready = true }, 3);
        check(noQty.QuantityText == "" && noQty.QuantityMissing && !noQty.QuantityEdited, $"a label without a quantity: the cell is empty and red, not 1 ('{noQty.QuantityText}')");
        var qty = Row("e.dxf", 1, "R");
        qty.ApplyMultiplier(3);
        check(qty.QuantityText == "6" && !qty.QuantityMissing, $"label quantity 2 × 3 sets = 6 ({qty.QuantityText})");
        qty.QuantityText = "5"; qty.ApplyMultiplier(4);
        check(qty.QuantityText == "5" && qty.QuantityEdited, $"a quantity typed by the operator is kept when the number of sets changes ({qty.QuantityText})");
        qty.QuantityText = ""; qty.ApplyMultiplier(4);
        check(qty.QuantityText == "8" && !qty.QuantityEdited, $"an emptied cell follows the label again (2 × 4 = {qty.QuantityText})");
        qty.QuantityText = "0";
        check(qty.QuantityMissing, "quantity 0 is red (a whole number of at least 1 is needed)");
    }

    // ── 2. Core in this process: analyse, export, unreadable, without labels ─────────────────────────────────────────
    static void Host(Action<bool, string> check, string dir)
    {
        string labelled = Path.Combine(dir, "joonis.dxf");
        WriteLabelled(labelled);
        var analysis = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = labelled, Workspace = Path.Combine(dir, "ws") });
        string Describe(SorterResponse r) => string.Join("; ", r.Parts.Select(p => $"{p.Name}/{p.Quantity}/{p.Thickness ?? "-"}/{(p.Ready ? "ok" : p.Status)}"));
        check(analysis.Status == SorterFileStatus.Labelled && analysis.Parts.Count == 6, $"the labelled drawing: 6 labels ({analysis.Status}: {Describe(analysis)} {analysis.Error})");
        if (analysis.Parts.Count != 6) return;
        var p = analysis.Parts;
        check(p[0] is { Name: "A1", Quantity: 3, Thickness: "5", Ready: true } && p[1] is { Name: "SAME", Thickness: "8", Ready: true } && p[2] is { Name: "SAME", Ready: true }
              && p[3] is { Name: "NOTH", Thickness: null, Ready: true } && p[4] is { NameProblemOnly: true, Ready: false } && p[5] is { Ready: false }
              && p[0].Width > 39 && p[0].Width < 41 && p[0].Height > 19 && p[0].Height < 21 && p[0].Entities > 0,
            $"names, quantities and label thicknesses from Core; a missing thickness stays missing; a 13-character name is a name problem; a label without a contour is an error: {Describe(analysis)}");
        check(p[5].Status.Length > 0 && p[5].NeedsChoice, $"the part Core cannot separate has its reason ('{p[5].Status}')");

        string output = Path.Combine(dir, "out");
        var export = SorterHostChild.Execute(new SorterRequest
        {
            Op = SorterRequest.ExportOp, Source = labelled, Workspace = Path.Combine(dir, "ws"), OutputFolder = output,
            Parts = new() { new() { Index = 0, Name = "A1" }, new() { Index = 1, Name = "POS1" }, new() { Index = 2, Name = "POS2" }, new() { Index = 3, Name = "NOTH" },
                new() { Index = 4, Name = "SHORT" }, new() { Index = 5, Name = "ERR" } }
        });
        var files = export.Files.OrderBy(f => f.Index).ToList();
        check(files.Count == 5 && files.Select(f => f.Index).SequenceEqual(new[] { 0, 1, 2, 3, 4 })
              && files[0].Path.EndsWith(Path.Combine("5mm", "A1.dxf")) && files[1].Path.EndsWith(Path.Combine("8mm", "POS1.dxf")) && files[3].Path.EndsWith(Path.Combine("Paksuseta", "NOTH.dxf"))
              && files.All(f => File.Exists(f.Path)) && export.Failed.Count == 1 && export.Failed[0].Index == 5,
            $"export: one file per part in its thickness folder with the dialog's name (the corrected 13-character name too); the faulty part is reported, not exported ({files.Count}, failed {export.Failed.Count})");
        var renamed = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.ExportOp, Source = labelled, Workspace = Path.Combine(dir, "ws"), OutputFolder = Path.Combine(dir, "out2"),
            Parts = new() { new() { Index = 0, Name = "TOOLONGNAME13" } } });
        check(renamed.Files.Count == 0 && renamed.Failed.Count == 1 && renamed.Failed[0].Reason.Contains("13 märki"), "export refuses a name longer than 12 characters (Core's rule)");

        string junk = Path.Combine(dir, "rikutud.dxf");
        File.WriteAllText(junk, "see ei ole DXF\nüldse mitte\n");
        var bad = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = junk, Workspace = Path.Combine(dir, "ws") });
        check(bad.Status == SorterFileStatus.Unreadable && !string.IsNullOrWhiteSpace(bad.Error) && bad.Error!.Length < 400,
            $"an unreadable drawing gives a clear reason, not a crash ('{bad.Error}')");
        string plain = Path.Combine(dir, "plain.dxf");
        WritePlain(plain);
        var noLabels = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = plain, Workspace = Path.Combine(dir, "ws") });
        check(noLabels.Status == SorterFileStatus.NoLabels && noLabels.Parts.Count == 0, $"a drawing without labels goes the old way ({noLabels.Status})");
        var missing = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = Path.Combine(dir, "puudub.dxf"), Workspace = Path.Combine(dir, "ws") });
        check(missing.Status == SorterFileStatus.Unreadable && missing.Error!.Contains("puudub.dxf"), "a missing file is named in the reason");
    }

    // ── 3. Core in the child process (Calculaator.exe --sorter-host) ─────────────────────────────────────────────────
    static void Child(Action<bool, string> check, string dir)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "Calculaator.exe");
        check(File.Exists(exe), "Calculaator.exe is next to the test (the sorter host is the program itself)");
        if (!File.Exists(exe)) return;
        string labelled = Path.Combine(dir, "joonis.dxf");
        var request = new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = labelled, Workspace = Path.Combine(dir, "child") };
        var task = SorterHostChild.RunAsync(exe, request, 2048L * 1024 * 1024, TimeSpan.FromSeconds(120), CancellationToken.None);
        NestSmokeData.PumpUntil(() => task.IsCompleted, 150);
        var response = task.IsCompletedSuccessfully ? task.Result : null;
        check(response is { Status: SorterFileStatus.Labelled } && response.Parts.Count == 6 && response.Parts[0].Name == "A1" && response.Engine.Contains(SorterSource.Commit),
            $"the child process answers like the in-process call (6 parts, engine {response?.Engine}): {response?.Status} {response?.Error}");
        check(!Directory.EnumerateFiles(Path.Combine(dir, "child")).Any(), "the request and answer files are removed after the child has answered");
        var slow = SorterHostChild.RunAsync(exe, new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = labelled, Workspace = Path.Combine(dir, "child") },
            2048L * 1024 * 1024, TimeSpan.FromMilliseconds(1), CancellationToken.None);
        NestSmokeData.PumpUntil(() => slow.IsCompleted, 60);
        check(slow.IsCompletedSuccessfully && slow.Result.Status == SorterFileStatus.Failed && slow.Result.Error!.Contains("sekundiga"),
            $"a child over its time limit is killed and the reason says so ('{(slow.IsCompletedSuccessfully ? slow.Result.Error : slow.Exception?.Message)}')");
        var tiny = SorterHostChild.RunAsync(exe, new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = labelled, Workspace = Path.Combine(dir, "child") },
            1024, TimeSpan.FromSeconds(60), CancellationToken.None);
        NestSmokeData.PumpUntil(() => tiny.IsCompleted, 60);
        check(tiny.IsCompletedSuccessfully && tiny.Result.Status == SorterFileStatus.Failed && tiny.Result.Error!.Contains("MB"),
            $"a child over its memory limit is killed and the reason says so ('{(tiny.IsCompletedSuccessfully ? tiny.Result.Error : tiny.Exception?.Message)}')");
        using var cts = new CancellationTokenSource();
        var cancelled = SorterHostChild.RunAsync(exe, new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = labelled, Workspace = Path.Combine(dir, "child") },
            2048L * 1024 * 1024, TimeSpan.FromSeconds(60), cts.Token);
        cts.Cancel();
        NestSmokeData.PumpUntil(() => cancelled.IsCompleted, 60);
        check(cancelled.IsCanceled || cancelled.Exception?.InnerException is OperationCanceledException, "cancel kills the child and ends the call as cancelled");
    }

    // ── 4. Answer 9: every thickness with its own spacing ───────────────────────────────────────────────────────────
    static void Spacing(Action<bool, string> check)
    {
        double g3 = PartSpacingPolicy.AutomaticMm(3), g15 = PartSpacingPolicy.AutomaticMm(15);
        var rules = new NestRules(g15, 10, AutomaticGapByThickness: true);
        Part Thin(string name) => new() { Name = name, ThicknessMm = 3, WidthMm = 50, HeightMm = 50, Quantity = 1,
            Outlines = new() { new() { new(0, 0), new(50, 0), new(50, 50), new(0, 50) } } };
        Part thin = Thin("t1"), thick = new() { Name = "k", ThicknessMm = 15, WidthMm = 50, HeightMm = 50, Quantity = 1, Outlines = thin.Outlines };
        check(g3 < g15, $"the automatic spacing grows with the thickness ({g3} < {g15} mm)");
        check(rules.ForThickness(3).Gap == g3 && !rules.ForThickness(3).AutomaticGapByThickness && rules.ForThickness(15).Gap == g15
              && rules.PairGap(thin, Thin("t2")) == g3 && rules.PairGap(thin, thick) == g15,
            "blank spacing field: a 3 mm group runs with the 3 mm spacing, a 15 mm group with its own; a mixed pair (never on one sheet) needs the larger");
        var manual = new NestRules(g15, 10);
        check(manual.ForThickness(3).Gap == g15 && manual.PairGap(thin, Thin("t2")) == g15, "a spacing typed by the operator stays the same for every thickness");
        PlacedPart At(Part part, double x) => new() { Part = part, X = x, Y = 20, Width = 50, Height = 50, AngleDegrees = 0 };
        var sheet = new NestSheet { Index = 0, Width = 1000, Height = 500, PlacedParts = new() { At(thin, 20), At(Thin("t2"), 70 + g3 + 0.5) } };
        check(NestValidator.Validate(new[] { sheet }, rules).Count == 0 && NestValidator.Validate(new[] { sheet }, manual).Count > 0,
            "two 3 mm parts at the 3 mm spacing are valid by thickness, but too close for the largest thickness' spacing (the old rule)");
    }

    // ── 5. The calculation page: „Lisa CAD” with a labelled and a plain drawing ──────────────────────────────────────
    static void Page(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        var savedRows = SharedState.CalcRows.ToList();
        string savedMachine = SharedState.SelectedMachineId;
        using var log = NestSmokeData.TemporaryLog();
        SharedState.SelectedMachineId = string.Empty;
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        var rows = (ObservableCollection<CalcRowItem>)NestSmokeData.Get(calc, "_rows")!;
        rows.Clear();
        var messages = new List<string>();
        SortedPartsDialog? seen = null;
        int nestOpened = 0;
        calc.NavigateToNestingRequested += () => nestOpened++;
        StepImportHooks.Message = (text, title, icon) => messages.Add(text);
        StepImportHooks.ConfirmUnits = read => true;
        StepImportHooks.SorterRoot = Path.Combine(dir, "sorter-root");
        var import = typeof(CalcPage).GetMethod("ImportCadFilesAsync", NestSmokeData.Private)!;
        bool Import(params string[] files)
        {
            Task<bool>? started = null;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,
                new Action(() => started = (Task<bool>)import.Invoke(calc, new object[] { files })!));
            NestSmokeData.PumpUntil(() => started != null && started.IsCompleted, 180);
            return started is { IsCompletedSuccessfully: true } t && t.Result;
        }
        try
        {
            string labelled = Path.Combine(dir, "joonis.dxf"), plain = Path.Combine(dir, "plain.dxf");
            // Cancel in the dialog: nothing is added, the plain file is not imported either.
            StepImportHooks.ShowSorterParts = dialog => { seen = dialog; dialog.Choose(SorterDialogChoice.Cancel); return false; };
            check(!Import(labelled, plain) && rows.Count == 0 && seen != null, "cancel in the sorter dialog stops the whole selection (no rows)");
            check(seen!.Rows.Count == 6 && seen.Rows.Count(r => r.IsSelected) == 4 && seen.Rows[1].Name == "POS1" && seen.Rows[2].Name == "POS2" && seen.Rows[1].LabelName == "SAME"
                  && !seen.Rows[4].IsSelected && seen.Rows[4].CanSelect && !seen.Rows[5].CanSelect,
                $"the dialog: 6 rows, the 4 ready ones ticked (also the one without thickness), the same names numbered POS1/POS2, the name problem tickable after a fix, the error not: {string.Join(", ", seen.Rows.Select(r => $"{r.Name}{(r.IsSelected ? "✓" : "")}"))}");

            // Add and open Nesting: a fixed name, two sets, a thickness typed for the part without one.
            StepImportHooks.ShowSorterParts = dialog =>
            {
                seen = dialog;
                var r = dialog.Rows;
                r[4].IsSelected = true;
                bool refused = !dialog.Choose(SorterDialogChoice.AddAndNest);
                r[4].Name = "LONG";
                r[0].QuantityText = "5";
                dialog.MultiplierText = "3";
                check(r[0].QuantityText == "5" && r[1].QuantityText == (r[1].LabelQuantity * 3).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    $"a new number of sets keeps the operator's quantity and multiplies the others ({r[0].QuantityText}, {r[1].QuantityText})");
                r[0].QuantityText = "";
                string? reason = dialog.Confirm();
                check(!dialog.Choose(SorterDialogChoice.Add) && reason != null && reason.Contains("puudub kogus") && reason.Contains(r[0].Name),
                    $"a ticked part without a quantity blocks Add with a clear reason that names it ({reason})");
                dialog.MultiplierText = "2";
                check(refused && r[0].QuantityText == "6" && dialog.Confirm() == null, $"the 13-character name blocks Add until it is fixed; two sets double the quantities ({r[0].QuantityText})");
                return dialog.Choose(SorterDialogChoice.AddAndNest);
            };
            bool ok = Import(labelled, plain);
            CalcRowItem? Row(string name) => rows.FirstOrDefault(r => r.Name == name);
            var a1 = Row("A1"); var pos1 = Row("POS1"); var noth = Row("NOTH"); var longRow = Row("LONG"); var plainRow = Row("plain");
            check(ok && rows.Count == 6 && a1 != null && pos1 != null && Row("POS2") != null && noth != null && longRow != null && plainRow != null,
                $"5 parts of the drawing + the plain drawing as rows: {string.Join(", ", rows.Select(r => $"{r.Name}/{r.Quantity}/{r.Thickness}"))}");
            if (a1 == null || pos1 == null || noth == null || plainRow == null || longRow == null) return;
            check(a1.Quantity == 6 && a1.Thickness == 5 && FinalCheckInputBuilder.HasOwnThickness(a1)
                  && FinalCheckInputBuilder.MetaString(a1.SourceMeta, FinalCheckInputBuilder.OwnThicknessOriginKey) == FinalCheckInputBuilder.OwnThicknessLabel
                  && pos1.Thickness == 8 && pos1.Quantity == 2 && Math.Abs(a1.Width - 40) < 0.5 && Math.Abs(a1.Height - 20) < 0.5,
                $"label thickness is the row's own (origin label), quantity × sets, the part's own size: {a1.Quantity}/{a1.Thickness}/{a1.Width}×{a1.Height}");
            check(noth.Thickness == 0 && noth.ThicknessMissing && !FinalCheckInputBuilder.HasOwnThickness(noth) && noth.ImportDiagnostics.Contains("paksus puudub"),
                $"the part without a thickness stays 0 (red) with a note ('{noth.ImportDiagnostics}')");
            check(plainRow.Thickness == 0 && !plainRow.SourceMeta.ContainsKey("sorter_source") && a1.SourceMeta.TryGetValue("sorter_source", out var src) && (string)src == "joonis.dxf",
                "the drawing without labels is imported as before; sorted rows remember their drawing");
            check(nestOpened == 1, $"„Lisa ja ava Nesting” opens Nesting without machine, material and grade (answer 9) ({nestOpened})");
            check(messages.Count == 0, $"no problem message when every ticked part was added ({string.Join(" | ", messages)})");
            check(Directory.GetDirectories(Path.Combine(dir, "sorter-root")).All(d => !Path.GetFileName(d).StartsWith("work-")),
                "the work folder of the sorter is removed after the import");

            // „Kogu fail ühe detailina”: the drawing goes the old way (the routing only; the old import and its summary window are not run here).
            StepImportHooks.ShowSorterParts = dialog => dialog.Choose(SorterDialogChoice.WholeFile);
            var route = typeof(CalcPage).GetMethod("RouteThroughSorterAsync", NestSmokeData.Private)!;
            Task? routed = null;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,
                new Action(() => routed = (Task)route.Invoke(calc, new object[] { new[] { labelled, plain } })!));
            NestSmokeData.PumpUntil(() => routed != null && routed.IsCompleted, 120);
            var routing = routed is { IsCompletedSuccessfully: true } ? routed.GetType().GetProperty("Result")!.GetValue(routed) : null;
            var remaining = routing == null ? null : (List<string>)routing.GetType().GetProperty("Remaining")!.GetValue(routing)!;
            var exportedFiles = routing == null ? null : (System.Collections.IDictionary)routing.GetType().GetProperty("Exported")!.GetValue(routing)!;
            check(remaining != null && remaining.Count == 2 && remaining.Contains(labelled) && remaining.Contains(plain) && exportedFiles!.Count == 0,
                "„Impordi kogu fail ühe detailina” sends the labelled drawing the old way with the plain one, nothing is exported");
        }
        finally
        {
            StepImportHooks.Reset();
            SharedState.SelectedMachineId = savedMachine;
            rows.Clear();
            foreach (var r in savedRows) rows.Add(r);
        }
    }

    static void Texts(Action<bool, string> check)
    {
        var missing = typeof(SorterTexts).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetValue(null)!).Where(t => UiLanguage.Translate(t, "en") == t && t != "DWG: {0}").ToList();
        check(missing.Count == 0, $"every sorter text has an English translation: {string.Join(" | ", missing)}");
    }

    /// <summary>Jüri vastus 10: päris joonised ainult kohalikult (SORTER_REAL_DIR, kaust ei ole repos). Iga DXF/DWG: analüüs, kõigi valmis detailide eksport
    /// POS-nimedega ja iga eksporditud faili lugemine tavalise DXF-impordiga. Väljund ainult arvud (failinimesid ega nimesid ei näidata).</summary>
    static void RealFiles(SmokeContext ctx, string dir)
    {
        string? real = Environment.GetEnvironmentVariable("SORTER_REAL_DIR");
        if (string.IsNullOrWhiteSpace(real) || !Directory.Exists(real)) { Console.WriteLine("  NOT RUN: real drawings (set SORTER_REAL_DIR)"); return; }
        var dxf = (IDxfImportService)ctx.Services[typeof(IDxfImportService)];
        int n = 0;
        foreach (string file in Directory.GetFiles(real).Where(f => f.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f))
        {
            n++;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var analysis = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.AnalyzeOp, Source = file, Workspace = Path.Combine(dir, "real-ws") });
            double analyse = clock.Elapsed.TotalSeconds;
            if (analysis.Status != SorterFileStatus.Labelled) { ctx.Check(true, $"real #{n} {Path.GetExtension(file)}: {analysis.Status}"); continue; }
            var rows = analysis.Parts.Select(p => SorterPartRow.From(file, p, 1)).ToList();
            SorterNaming.AssignAutomaticNames(rows);
            foreach (var r in rows) r.IsSelected = r.Ready;
            int nameErrors = SorterNaming.Validate(rows);
            clock.Restart();
            var export = SorterHostChild.Execute(new SorterRequest { Op = SorterRequest.ExportOp, Source = file, Workspace = Path.Combine(dir, "real-ws"),
                OutputFolder = Path.Combine(dir, "real-out", n.ToString()), Parts = rows.Where(r => r.IsSelected).Select(r => new SorterExportChoice { Index = r.Index, Name = r.Name }).ToList() });
            double exported = clock.Elapsed.TotalSeconds;
            int parsed = 0, failed = 0;
            foreach (var f in export.Files)
            {
                try { var result = dxf.ParseAsync(f.Path, null, CancellationToken.None).GetAwaiter().GetResult(); if (result.Part.WidthMm > 0) parsed++; else failed++; }
                catch (Exception) { failed++; }
            }
            var thickness = rows.Where(r => r.Ready).GroupBy(r => r.LabelThicknessMm?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "-").OrderBy(g => g.Key)
                .Select(g => $"{g.Key}:{g.Count()}");
            ctx.Check(nameErrors == 0 && export.Files.Count == rows.Count(r => r.Ready) && failed == 0,
                $"real #{n} {Path.GetExtension(file)}: {rows.Count} parts, ready {rows.Count(r => r.Ready)}, pcs {rows.Where(r => r.Ready).Sum(r => r.LabelQuantity)}, POS-named {rows.Count(r => r.Name != r.LabelName)}, "
                + $"exported {export.Files.Count}, read {parsed}, failed {failed}, thickness [{string.Join(" ", thickness)}], {analyse:0.0}+{exported:0.0} s");
        }
    }

    // ── Synthetic drawings ──────────────────────────────────────────────────────────────────────────────────────────
    /// <summary>Six labels: A1 (5 mm, 3 pcs), SAME twice (8 mm), NOTH (no thickness), a 13-character name, and a label with no contour around it.</summary>
    static void WriteLabelled(string path)
    {
        var doc = new netDxf.DxfDocument();
        doc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
        void Part(double x, double y, double w, double h, string label, bool contour = true)
        {
            if (contour)
                doc.Entities.Add(new netDxf.Entities.Polyline2D(new[] { new netDxf.Entities.Polyline2DVertex(x, y), new netDxf.Entities.Polyline2DVertex(x + w, y),
                    new netDxf.Entities.Polyline2DVertex(x + w, y + h), new netDxf.Entities.Polyline2DVertex(x, y + h) }, true));
            doc.Entities.Add(new netDxf.Entities.MText(label, new netDxf.Vector2(x + 2, y + h - 2), 1.5));
        }
        Part(0, 0, 40, 20, "PART_NAME=A1\\PQUANTITY=3\\PTHICKNESS=5");
        Part(100, 0, 30, 30, "PART_NAME=SAME\\PQUANTITY=1\\PTHICKNESS=8");
        Part(200, 0, 35, 25, "PART_NAME=SAME\\PQUANTITY=1\\PTHICKNESS=8");
        Part(300, 0, 50, 20, "PART_NAME=NOTH\\PQUANTITY=1");
        Part(400, 0, 45, 30, "PART_NAME=ABCDEFGHIJKLM\\PQUANTITY=1\\PTHICKNESS=5");
        Part(500, 200, 45, 30, "PART_NAME=ERR\\PQUANTITY=1\\PTHICKNESS=5", contour: false);
        doc.Save(path);
    }

    static void WritePlain(string path)
    {
        var doc = new netDxf.DxfDocument();
        doc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
        doc.Entities.Add(new netDxf.Entities.Circle(new netDxf.Vector2(0, 0), 25));
        doc.Save(path);
    }
}
