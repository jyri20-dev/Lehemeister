using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.17 (U3) impordi ridade lisamise tsükkel (CalcPage.AddImportedPartsAsync, mida BtnImportCad_Click pärast failide lugemist ja
/// ühikute dialoogi ootab). 2.7.16 lisas read ühe jutiga UI-lõimes: 1175 faili = aken 255–423 s külmunud. Nüüd töötab tsükkel
/// ajalõikudena ja annab lõime vahepeal dispetšerile. Kontrollitakse: tulemus (read failide järjekorras, korduva joonise kogus liidetud
/// esimesele reale, vigu pole) ja see, et ükski tsükli enda lõik ei hoia UI-lõime kinni (lõigud mõõdetakse dispetšeri konksudega).
/// Duplikaadiotsingu võrdsus 2.7.16 algoritmiga ja selle ajapiir on komplektis Input.Regression (ImportDuplicates.cs).
/// </summary>
sealed class ImportLoopSmoke : ISmokeSection
{
    public string Title => "import add loop does not hold the UI thread (2.7.17 U3)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var method = typeof(CalcPage).GetMethods(NestSmokeData.Private).FirstOrDefault(m => m.Name == "AddImportedPartsAsync");
        check(method != null, "CalcPage.AddImportedPartsAsync exists (the add loop of BtnImportCad_Click, awaitable and time-sliced)");
        if (method == null) return;

        var saved = SharedState.CalcRows.ToList();
        // Without a selected machine the other CalcPage instances of this process (earlier sections) do not recompute the job
        // time of all rows on every added row; the import itself is the same.
        string savedMachine = SharedState.SelectedMachineId;
        SharedState.SelectedMachineId = string.Empty;
        using var log = NestSmokeData.TemporaryLog();
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        var rows = (ObservableCollection<CalcRowItem>)typeof(CalcPage).GetField("_rows", NestSmokeData.Private)!.GetValue(calc)!;
        rows.Clear();
        try
        {
            const int n = 300, repeats = 20;
            var parsed = new List<(string File, DxfParseResult Result)>();
            for (int i = 0; i < n; i++)
            {
                var rings = NestSmokeData.Rings(4000 + i);
                double w = rings[0].Max(p => p.X), h = rings[0].Max(p => p.Y);
                parsed.Add(($@"C:\synteetiline\S-{i:000}.dxf", new DxfParseResult { Part = new Part { Name = $"S-{i:000}", WidthMm = w, HeightMm = h, ThicknessMm = 10,
                    Quantity = 1 + i % 3, MaterialKey = "S355", Outlines = rings, PerimeterMm = 2 * (w + h), PierceCount = rings.Count,
                    SourceMeta = new Dictionary<string, object> { ["AreaMm2"] = w * h } } }));
            }
            // The same drawing again later in the selection (another folder): its quantity is added to the first row.
            for (int k = 0; k < repeats; k++)
            {
                var first = parsed[k * 7].Result.Part;
                parsed.Add(($@"C:\synteetiline\kordus\S-{k * 7:000}.dxf", new DxfParseResult { Part = new Part { Name = first.Name, WidthMm = first.WidthMm, HeightMm = first.HeightMm,
                    ThicknessMm = 10, Quantity = 5, MaterialKey = "S355", Outlines = first.Outlines.Select(r => r.Select(p => new Point2D(p.X, p.Y)).ToList()).ToList(),
                    PerimeterMm = first.PerimeterMm, PierceCount = first.PierceCount, SourceMeta = new Dictionary<string, object>(first.SourceMeta) } }));
            }
            var failed = new List<(string File, string Error)>();
            var args = method.GetParameters().Select(p => p.ParameterType.IsInstanceOfType(parsed) ? (object?)parsed
                : p.ParameterType.IsInstanceOfType(failed) ? failed : p.HasDefaultValue ? p.DefaultValue : null).ToArray();

            // The loop's own slices: every continuation after a yield is one dispatcher operation at Background priority; the part
            // before the first yield is the call itself. Their duration is what the import holds the UI thread for.
            var ui = Dispatcher.CurrentDispatcher;
            ui.Invoke(() => { }, DispatcherPriority.SystemIdle);            // work queued by earlier sections is not the import's
            double longestSlice = 0; int slices = 0;
            var sliceStart = new Dictionary<DispatcherOperation, long>();
            DispatcherHookEventHandler started = (_, e) => { if (e.Operation.Priority == DispatcherPriority.Background) sliceStart[e.Operation] = Stopwatch.GetTimestamp(); };
            DispatcherHookEventHandler completed = (_, e) =>
            {
                if (!sliceStart.Remove(e.Operation, out long t0)) return;
                slices++;
                longestSlice = Math.Max(longestSlice, (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
            };
            ui.Hooks.OperationStarted += started;
            ui.Hooks.OperationCompleted += completed;
            var total = Stopwatch.StartNew();
            Task task;
            try
            {
                task = (Task)method.Invoke(calc, args)!;
                longestSlice = Math.Max(longestSlice, total.Elapsed.TotalMilliseconds);
                bool disabledWhileAdding = !task.IsCompleted && !calc.IsEnabled;
                // Pump below the loop's own priority, so that every Background operation counted above is a slice of the import.
                while (!task.IsCompleted && total.Elapsed.TotalSeconds < 120)
                {
                    var frame = new DispatcherFrame();
                    ui.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
                    Dispatcher.PushFrame(frame);
                }
                check(task.IsCompletedSuccessfully, "AddImportedPartsAsync completes" + (task.IsFaulted ? ": " + task.Exception!.GetBaseException().Message : ""));
                check(disabledWhileAdding && calc.IsEnabled, "the page is disabled while rows are being added (no edits half-way through an import) and enabled again afterwards");
            }
            finally
            {
                ui.Hooks.OperationStarted -= started;
                ui.Hooks.OperationCompleted -= completed;
            }
            if (!task.IsCompletedSuccessfully) return;

            int expectedQuantity = Enumerable.Range(0, n).Sum(i => 1 + i % 3) + repeats * 5;
            bool merged = Enumerable.Range(0, repeats).All(k => rows.Count > k * 7 && rows[k * 7].Name == $"S-{k * 7:000}" && rows[k * 7].Quantity == 1 + (k * 7) % 3 + 5);
            bool order = rows.Select(r => r.Name).SequenceEqual(Enumerable.Range(0, n).Select(i => $"S-{i:000}"));
            object result = task.GetType().GetProperty("Result")!.GetValue(task)!;
            int added = (int)result.GetType().GetProperty("Added")!.GetValue(result)!, duplicates = (int)result.GetType().GetProperty("Duplicates")!.GetValue(result)!;
            check(rows.Count == n && merged && order && rows.Sum(r => r.Quantity) == expectedQuantity && failed.Count == 0 && added == n && duplicates == repeats,
                $"import of {parsed.Count} parsed files: {rows.Count} rows in file order, {duplicates} repeated drawings merged into the first row's quantity (sum {rows.Sum(r => r.Quantity)} = {expectedQuantity}), no failures");
            check(slices >= 3 && longestSlice < 1000,
                $"import add loop gives the UI thread back: {slices} slices, the longest {longestSlice:0} ms (limit 1000 ms; whole loop {total.Elapsed.TotalSeconds:0.00} s)");

            rows.Clear();
            Interleaving(ctx, check, method, rows);
            rows.Clear();
            EditedInPlace(ctx, check, method, rows);
        }
        finally
        {
            rows.Clear();
            foreach (var r in saved) rows.Add(r);
            SharedState.SelectedMachineId = savedMachine;
        }
    }

    static (string File, DxfParseResult Result) Parsed(string name, List<List<Point2D>> rings, int quantity = 1)
    {
        double w = rings[0].Max(p => p.X), h = rings[0].Max(p => p.Y);
        return ($@"C:\synteetiline\{name}.dxf", new DxfParseResult { Part = new Part { Name = name, WidthMm = w, HeightMm = h, ThicknessMm = 10, Quantity = quantity,
            MaterialKey = "S355", Outlines = rings, PerimeterMm = 2 * (w + h), PierceCount = rings.Count, SourceMeta = new Dictionary<string, object> { ["AreaMm2"] = w * h } } });
    }

    static Task Start(MethodInfo method, CalcPage calc, List<(string File, DxfParseResult Result)> parsed, List<(string File, string Error)> failed)
        => (Task)method.Invoke(calc, method.GetParameters().Select(p => p.ParameterType.IsInstanceOfType(parsed) ? (object?)parsed
            : p.ParameterType.IsInstanceOfType(failed) ? failed : p.HasDefaultValue ? p.DefaultValue : null).ToArray())!;

    static T? Result<T>(Task task, string property)
    {
        object result = task.GetType().GetProperty("Result")!.GetValue(task)!;
        var info = result.GetType().GetProperty(property);
        return info == null ? default : (T?)info.GetValue(result);
    }

    /// <summary>Review round 1. While the add loop yields, 2.7.17 disabled only the Kalkulatsioon page: the menu (Uus projekt, Ava),
    /// the quote history and the Nesting page stayed usable, and a project cleared or opened during the add phase received the
    /// remaining rows of the old import (2.7.16: the window was frozen, nothing could interleave). Now the whole window is disabled
    /// for the add phase, and an import whose table is emptied under it stops instead of filling the new project.</summary>
    static void Interleaving(SmokeContext ctx, Action<bool, string> check, MethodInfo method, ObservableCollection<CalcRowItem> rows)
    {
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        var window = new Window { Content = calc };                       // never shown: only the page's owner window, as MainWindow is
        try
        {
            ctx.Exercise(window);                                         // the page is the window's content; an unshown window has no template, so the page itself does not inherit IsEnabled here (in the shown app it does)
            var parsed = Enumerable.Range(0, 400).Select(i => Parsed($"X-{i:000}", NestSmokeData.Rings(9000 + i))).ToList();
            var failed = new List<(string File, string Error)>();
            var task = Start(method, calc, parsed, failed);
            int atFirstYield = rows.Count;
            bool running = !task.IsCompleted, windowDisabled = !window.IsEnabled;
            // What "Uus projekt" and "Ava" of the main window do: empty the shared rows, then add the rows of the opened project.
            rows.Clear();
            var opened = NestSmokeData.Row("Avatud projekti rida", 1, 2);
            rows.Add(opened);
            NestSmokeData.PumpUntil(() => task.IsCompleted, 120);
            check(ReferenceEquals(Window.GetWindow(calc), window) && running && windowDisabled && window.IsEnabled && calc.IsEnabled,
                $"while rows are being added the whole window is disabled (menu, other pages), not only the page, and enabled again afterwards (running {running}, window disabled {windowDisabled}, window enabled after {window.IsEnabled})");
            bool interrupted = task.IsCompletedSuccessfully && Result<bool>(task, "Interrupted");
            int added = task.IsCompletedSuccessfully ? Result<int>(task, "Added") : -1;
            check(task.IsCompletedSuccessfully && atFirstYield > 0 && atFirstYield < parsed.Count && rows.Count == 1 && ReferenceEquals(rows[0], opened) && interrupted && added == atFirstYield && failed.Count == 0,
                $"rows emptied half-way through an import (new or opened project): the import stops and reports it – the new project holds {rows.Count} row(s) (its own 1), none of the {parsed.Count - atFirstYield} files the old import had not added yet (added {added}, interrupted {interrupted})");
        }
        finally { window.Content = null; window.Close(); }
    }

    /// <summary>Review round 1. The cached duplicate key of a row followed only a replaced contour list or a changed ring / point count:
    /// a ring replaced in place with the same counts kept the old key, so the next import answered differently from 2.7.16. No code
    /// does such an edit today; the cache now checks the coordinates themselves once per time slice.</summary>
    static void EditedInPlace(SmokeContext ctx, Action<bool, string> check, MethodInfo method, ObservableCollection<CalcRowItem> rows)
    {
        var calc = new CalcPage((IDxfImportService)ctx.Services[typeof(IDxfImportService)]);
        static List<List<Point2D>> Copy(List<List<Point2D>> rings) => rings.Select(r => r.Select(p => new Point2D(p.X, p.Y)).ToList()).ToList();
        var failed = new List<(string File, string Error)>();
        var first = Start(method, calc, Enumerable.Range(0, 10).Select(i => Parsed($"K-{i:00}", NestSmokeData.Rings(7000 + i))).ToList(), failed);
        NestSmokeData.PumpUntil(() => first.IsCompleted, 120);
        if (!first.IsCompletedSuccessfully || rows.Count != 10) { check(false, $"import of 10 parts before the in-place edit ({rows.Count} rows)"); return; }
        var edited = rows[3];
        var before = Copy(edited.Outlines);
        edited.Outlines[1] = edited.Outlines[1].Select(p => new Point2D(p.X + 5, p.Y)).ToList();              // a ring replaced in place, same counts
        edited.Outlines[2][0] = new Point2D(edited.Outlines[2][0].X, edited.Outlines[2][0].Y + 0.5);          // one point replaced in the same list
        var second = Start(method, calc, new List<(string File, DxfParseResult Result)> { Parsed("K-03", before, 4), Parsed("K-03", Copy(edited.Outlines), 7) }, failed);
        NestSmokeData.PumpUntil(() => second.IsCompleted, 120);
        // 2.7.16 (keys computed from the rows as they are): the old geometry is no row's duplicate → a new row; the new geometry is row 4's.
        check(second.IsCompletedSuccessfully && rows.Count == 11 && edited.Quantity == 1 + 7 && rows[10].Quantity == 4 && failed.Count == 0,
            $"a row whose contour was edited in place (same ring and point count): the next import compares with the row as it is now, as 2.7.16 did ({rows.Count} rows, edited row quantity {edited.Quantity}, expected 11 rows and 8)");
    }
}
