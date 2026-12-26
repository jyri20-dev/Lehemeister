using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ACadSharp;
using ACadSharp.IO;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.28 (rühm dwgtekst, Jüri 09.10): the dynamic texts of the DWG cleaner (rows, status line, scale decision, view choice, warnings, reasons, conversion errors,
/// DXF import diagnostics) follow the language of the interface. One scenario list runs in two languages on synthetic drawings only:
/// - Estonian: the whole output is compared with the golden snapshot <c>Golden\dwg_texts_et.txt</c>, made from the code BEFORE the texts were made bilingual:
///   the Estonian text must stay byte for byte the same (set <c>CALCULAATOR_DWGTEXTS_WRITE_GOLDEN=&lt;file&gt;</c> to write a new golden file instead of comparing);
/// - English: no line has an Estonian letter or an Estonian key word, and the key phrases are English.
/// The same output is also checked for completeness (every <c>DwgTexts</c> constant has a translation with the same placeholders).
/// </summary>
sealed class DwgTextsSmoke : ISmokeSection
{
    public string Title => "DWG cleaner 2728 texts: Estonian golden snapshot, English view without Estonian, completeness";

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-dwg2728-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string oldLanguage = SharedState.Settings.Language;
        try
        {
            string et = Snapshot(ctx, Path.Combine(dir, "et"), "et");
            string? writeTo = Environment.GetEnvironmentVariable("CALCULAATOR_DWGTEXTS_WRITE_GOLDEN");
            if (!string.IsNullOrEmpty(writeTo))
            {
                File.WriteAllText(writeTo, et, new UTF8Encoding(false));
                check(true, "G0: the golden snapshot was written to " + writeTo + " (" + et.Length + " characters)");
            }
            else CompareWithGolden(check, et);
            EnglishChecks(ctx, dir);
        }
        finally
        {
            SharedState.Settings.Language = oldLanguage;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── golden comparison ────────────────────────────────────────────────────
    static void CompareWithGolden(Action<bool, string> check, string et)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Golden", "dwg_texts_et.txt");
        if (!File.Exists(path)) { check(false, "G1: the golden snapshot Golden\\dwg_texts_et.txt is next to the test"); return; }
        string golden = File.ReadAllText(path, Encoding.UTF8);
        var a = golden.Replace("\r\n", "\n").Split('\n');
        var b = et.Replace("\r\n", "\n").Split('\n');
        var diffs = new List<string>();
        for (int i = 0; i < Math.Max(a.Length, b.Length) && diffs.Count < 6; i++)
        {
            string x = i < a.Length ? a[i] : "<missing>", y = i < b.Length ? b[i] : "<missing>";
            if (x != y) diffs.Add($"line {i + 1}: golden \"{x}\" ≠ now \"{y}\"");
        }
        check(diffs.Count == 0, $"G1: the Estonian texts of the DWG cleaner are byte for byte those of the golden snapshot ({a.Length - 1} lines)" + (diffs.Count > 0 ? " – " + string.Join(" || ", diffs) : ""));
    }

    // ── the scenario list ────────────────────────────────────────────────────
    /// <summary>All dynamic texts of the cleaner, one "key = text" line each, produced in <paramref name="language"/> from synthetic drawings.</summary>
    static string Snapshot(SmokeContext ctx, string dir, string language)
    {
        Directory.CreateDirectory(dir);
        var snap = new StringBuilder();
        string Norm(string? text) => (text ?? "<null>").Replace(dir, "<dir>").Replace(Path.GetTempPath().TrimEnd('\\'), "<temp>").Replace("\r\n", "\\n").Replace("\n", "\\n");
        void Put(string key, string? value) => snap.Append(key).Append(" = ").Append(Norm(value)).Append('\n');
        void Section(string title) => snap.Append("## ").Append(title).Append('\n');
        string previous = SharedState.Settings.Language;
        SharedState.Settings.Language = language;
        try
        {
            Section("A: BatchDrawingRow");
            RowTexts(ctx, dir, Put);
            Section("C: DwgScaleDecision");
            ScaleDecisions(Put);
            Section("E-G: files through the batch window");
            Window(ctx, dir, Put);
            Section("F: conversion messages");
            Conversion(dir, Put);
            Section("G: DXF import diagnostics");
            DxfDiagnostics(dir, Put);
            Section("H: saving and contour validation");
            Saving(dir, Put);
        }
        finally { SharedState.Settings.Language = previous; }
        return snap.ToString();
    }

    // ── helpers ──────────────────────────────────────────────────────────────
    static CadDocument Doc(Action<CadDocument> build, string insUnits = "Millimeters")
    {
        var doc = NewDoc(insUnits);
        build(doc);
        return doc;
    }

    static string PartDrawing(string dir, string name, double k, Action<CadDocument>? extra = null, string insUnits = "Millimeters", string? massNote = null, bool dxf = false)
    {
        var doc = NewDoc(insUnits);
        PartView(doc, k, 100, 50);
        SheetWithTitleBlock(doc, 1, massNote: massNote);
        extra?.Invoke(doc);
        if (!dxf) return Write(doc, Path.Combine(dir, name + ".dwg"));
        string path = Path.Combine(dir, name + ".dxf");
        DxfWriter.Write(path, doc, false, null, (_, _) => { });
        return path;
    }

    sealed record View(double RealW, double RealH, double K, bool Dimensioned = true);

    static string Stack(string dir, string name, params View[] bottomToTop)
    {
        var doc = NewDoc("Millimeters");
        double y = 10; int i = 0;
        foreach (var v in bottomToTop)
        {
            double w = v.RealW / v.K, h = v.RealH / v.K;
            if (v.Dimensioned) PartView(doc, v.K, v.RealW, v.RealH, 0, y, "V" + i);
            else { Rect(doc, 0, y, w, h); Hole(doc, w / 2, y + h / 2, Math.Min(v.RealW, v.RealH) / 10 / v.K); }
            y += h + 50; i++;
        }
        SheetWithTitleBlock(doc, 1);
        return Write(doc, Path.Combine(dir, name + ".dwg"));
    }

    static void Pump(Task task, TimeSpan limit)
    {
        var end = DateTime.UtcNow + limit;
        while (!task.IsCompleted && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }

    /// <summary>Runs an async method of a window on the test thread with the window's synchronization context, as in the running application.</summary>
    static Task RunOnWindowThread(object window, string method, params object[] arguments)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var run = (Task)window.GetType().GetMethod(method, Flags)!.Invoke(window, arguments)!;
            Pump(run, TimeSpan.FromMinutes(3));
            return run;
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
    }

    static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Flags)!.GetValue(owner)!;

    static PreparedDrawing AnalyzeFile(string path, string work)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None)).GetAwaiter().GetResult();
    }

    static string Join(IEnumerable<string> items, string separator = " || ") => string.Join(separator, items);

    /// <summary>Lays the content of a window that is never shown out (templates applied, the visual tree built), as the application's own load does before it translates a window.</summary>
    static void LayOut(Window window, double width = 1600, double height = 1000)
    {
        var content = (FrameworkElement)window.Content;
        var size = new Size(width, height);
        content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
    }

    static string Num(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    // ── A: the row ───────────────────────────────────────────────────────────
    static PreparedDrawing Manual(Action<PreparedDrawing>? setup = null, double width = 100, double height = 50)
    {
        var drawing = new PreparedDrawing();
        drawing.Contours.Add(new PreparedContour
        {
            Id = 0, Parent = -1, Area = width * height, Selected = true,
            Points = new() { new(0, 0), new(width, 0), new(width, height), new(0, height) }
        });
        setup?.Invoke(drawing);
        return drawing;
    }

    static void RowTexts(SmokeContext ctx, string dir, Action<string, string?> put)
    {
        put("row.initial.status", new BatchDrawingRow().Status);
        string Describe(BatchDrawingRow row) => $"{row.Level} | {row.Status} | {row.Detail} | size={row.SizeText} scale={row.ScaleText} real={row.RealWidthText} words={row.ScaleWords}";

        // the statistics of sources the dimension analysis does not cover (no scale decision): PDF, images, a DXF it could not read
        var plain = new BatchDrawingRow { FilePath = "n1.dxf" }; plain.Apply(Manual());
        put("row.nodecision.nothing", Describe(plain));
        var units = new BatchDrawingRow { FilePath = "n2.dxf" }; units.Apply(Manual(d => d.Stats["units_known"] = JsonSerializer.SerializeToElement(true)));
        put("row.nodecision.unitsknown", Describe(units));
        var proposed = new BatchDrawingRow { FilePath = "n3.dxf" };
        proposed.Apply(Manual(d => { d.Stats["units_known"] = JsonSerializer.SerializeToElement(true); d.Stats["dimension_scale"] = JsonSerializer.SerializeToElement(2.0); d.Stats["dimension_scale_message"] = JsonSerializer.SerializeToElement(DxfTextOf("proposed")); }));
        put("row.nodecision.proposed", Describe(proposed));
        var conflict = new BatchDrawingRow { FilePath = "n4.dxf" };
        conflict.Apply(Manual(d => { d.Stats["dimension_scale_conflict"] = JsonSerializer.SerializeToElement(true); d.Stats["dimension_scale_message"] = JsonSerializer.SerializeToElement(DxfTextOf("conflict")); }));
        put("row.nodecision.conflict", Describe(conflict));
        var framed = new BatchDrawingRow { FilePath = "n5.dxf" };
        framed.Apply(Manual(d => { d.Stats["frame_removed"] = JsonSerializer.SerializeToElement(true); d.Stats["warnings"] = JsonSerializer.SerializeToElement(new[] { "w1", "w2" }); }));
        put("row.nodecision.framed", Describe(framed));

        // the operator's own entries
        put("row.scale.text.set", Join(new[] { ManualScale(plain, "2"), ManualScale(plain, "") }));
        put("row.scale.invalid", Throws(() => plain.ScaleText = "abc"));
        put("row.realwidth.invalid", Throws(() => plain.RealWidthText = "-5"));
        put("row.choose.missing", Throws(() => plain.ChooseView(1)));

        // several similar views (candidates built by hand: the DWG fixtures do the same through the real analysis, see below)
        var choice = new BatchDrawingRow { FilePath = "views.dwg" };
        var multi = Manual(d =>
        {
            d.Hints = new DrawingHints { Source = "dwg" };
            d.ViewCandidates.Add(new ViewCandidate { Index = 0, ContourId = 0, DrawnWidth = 150, DrawnHeight = 40, Holes = 1, Dimensions = 3 });
            d.ViewCandidates.Add(new ViewCandidate { Index = 1, ContourId = 1, DrawnWidth = 150, DrawnHeight = 50, Holes = 1, Dimensions = 0, Recommended = true, Scale = AssumedScale() });
            d.ViewCandidates.Add(new ViewCandidate { Index = 2, ContourId = 2, DrawnWidth = 100, DrawnHeight = 30, Holes = 0, Dimensions = 3, Scale = MeasuredScale() });
            d.Contours.Add(new PreparedContour { Id = 1, Area = 7500, Points = new() { new(200, 0), new(350, 0), new(350, 50), new(200, 50) } });
            d.Contours.Add(new PreparedContour { Id = 2, Area = 3000, Points = new() { new(400, 0), new(500, 0), new(500, 30), new(400, 30) } });
            d.Stats["main_view_warning"] = JsonSerializer.SerializeToElement("guess");
        });
        choice.Apply(multi);
        put("row.views.open", Describe(choice));
        put("row.views.summary", choice.ViewChoiceSummary);
        var rejected = new List<string>();
        choice.Rejected += (_, message) => rejected.Add(message);
        choice.Reviewed = true;
        put("row.views.tick.rejected", Join(rejected));
        put("row.views.manualscale", ManualScale(choice, "2"));
        put("row.views.choose.range", Throws(() => choice.ChooseView(7)));
        put("row.views.candidates", Join(multi.ViewCandidates.Select(v => $"{v.SizeText} :: {v.SizeSentence}")));
        put("row.confirm", ConfirmText(plain));
    }

    static string ManualScale(BatchDrawingRow row, string text)
    {
        row.ScaleText = text;
        return $"{row.Level} | {row.Status} | {row.Detail}";
    }

    static string ConfirmText(BatchDrawingRow row)
    {
        var part = DrawingContours.MakeParts(new[] { new List<Point2D> { new(0, 0), new(10, 0), new(10, 5), new(0, 5) } }, 10, "c");
        row.Confirm(part);
        return $"{row.Level} | {row.Status} | {row.Detail}";
    }

    static string Throws(Action action)
    {
        try { action(); return "<no exception>"; }
        catch (Exception ex) { return ExceptionText(ex is TargetInvocationException { InnerException: { } inner } ? inner : ex); }
    }

    static DwgScaleDecision AssumedScale() => DwgScaleDecision.Evaluate(new DrawingHints(), new DwgScaleDecision.Box(0, 0, 150, 50), 5000, 4, null);

    static DwgScaleDecision MeasuredScale()
    {
        var hints = new DrawingHints();
        for (int i = 0; i < 3; i++) hints.Dimensions.Add(new DimensionEvidence("linear", 160, 80, 2, 10 + i, 10, 90 + i, 10, false));
        return DwgScaleDecision.Evaluate(hints, new DwgScaleDecision.Box(0, 0, 100, 30), 3000, 4, null);
    }

    // the message of the DXF-scale service for a few fixed cases (the service reads real files; here only the wording matters)
    static string DxfTextOf(string kind) => kind == "proposed" ? "dimension-scale-message-sample" : "dimension-conflict-message-sample";

    // ── C: scale decision ────────────────────────────────────────────────────
    static DimensionEvidence Dim(double shown, double geometry, double lfac = double.NaN, bool over = false, double x = 10)
        => new("linear", shown, geometry, lfac, x, 10, x + geometry, 10, over);

    static void ScaleDecisions(Action<string, string?> put)
    {
        var box = new DwgScaleDecision.Box(0, 0, 200, 100);
        void Case(string name, DrawingHints hints, int insUnits = 4, double netArea = 5000, (double, double)? sheet = null, DwgScaleDecision.Box? b = null)
        {
            var d = DwgScaleDecision.Evaluate(hints, b ?? box, netArea, insUnits, sheet);
            put("decision." + name, $"{d.State} | scale={d.Scale?.ToString("0.####", CultureInfo.InvariantCulture)} ev={d.Evidence} fills={d.FillsRealSize} | {d.Message} | W: {Join(d.Warnings)} | N: {Join(d.Notes)}");
        }
        DrawingHints H(Action<DrawingHints>? setup = null, params DimensionEvidence[] dims)
        {
            var h = new DrawingHints { Source = "dwg" };
            h.Dimensions.AddRange(dims);
            setup?.Invoke(h);
            return h;
        }
        var ones = new[] { Dim(50, 50), Dim(60, 60, x: 20), Dim(70, 70, x: 30) };
        Case("sheet.note", H(), sheet: (840, 594));
        Case("assumed.mass", H(h => { h.DimensionCount = 2; h.MassKg = 0.001; }));
        Case("unknown", H(), insUnits: 0);
        Case("unknown.unusable", H(null, Dim(1_000_000, 1)), insUnits: 0);
        Case("conflict", H(null, Dim(50, 50), Dim(60, 60, x: 20), Dim(300, 50, x: 30), Dim(360, 60, x: 40)));
        Case("ok", H(null, ones));
        Case("ok.dimlfac", H(null, Dim(300, 50, 6), Dim(360, 60, 6, x: 20), Dim(420, 70, 6, x: 30)));
        Case("check.few", H(null, Dim(50, 50), Dim(60, 60, x: 20)));
        Case("check.stray", H(null, Dim(50, 50), Dim(60, 60, x: 20), Dim(70, 70, x: 30), Dim(250, 50, x: 40)));
        Case("check.styles", H(h => h.StylesReadable = false, ones));
        Case("check.dimlfac", H(null, Dim(50, 50, 2), Dim(60, 60, 2, x: 20), Dim(70, 70, 2, x: 30)));
        Case("check.styleonly", H(null, Dim(double.NaN, 50, 3), Dim(double.NaN, 60, 3, x: 20), Dim(double.NaN, 70, 3, x: 30)));
        Case("check.mass", H(h => h.MassKg = 1000, Dim(300, 50, 6), Dim(360, 60, 6, x: 20), Dim(420, 70, 6, x: 30)), netArea: 100);
        Case("ok.assumedunit", H(h => h.MetricUnits = true, ones), insUnits: 0);
        Case("check.unitnotmm", H(null, ones), insUnits: 1);
        Case("check.overrides", H(null, Dim(50, 50, over: true), Dim(60, 60, over: true, x: 20), Dim(70, 70, over: true, x: 30)), insUnits: 1);
        Case("sheet.big", H(null, ones), sheet: (1260, 891));
    }

    // ── E-G: the files through the batch window ─────────────────────────────
    static void Window(SmokeContext ctx, string dir, Action<string, string?> put)
    {
        var files = new List<string>();
        string Add(string path) { files.Add(path); return path; }
        Add(PartDrawing(dir, "s01-good", 1));
        Add(PartDrawing(dir, "s02-sixth", 6));
        // (2.7.31: 20000 units wide, so that the scale stays unknown - a unitless drawing whose size fits millimetres gets mm proposed, see decision.unknown)
        Add(Write(Doc(d => { Rect(d, 0, 0, 20000, 10000); Hole(d, 10000, 5000, 1000); SheetWithTitleBlock(d, 100); }, "Unitless"), Path.Combine(dir, "s03-unknown.dwg")));
        Add(Write(Doc(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); SheetWithTitleBlock(d, 1); }), Path.Combine(dir, "s04-assumed.dwg")));
        Add(Write(Doc(d => { Rect(d, 0, 0, 10, 5); Hole(d, 5, 2.5, 1); SheetWithTitleBlock(d, 1); Linear(d, Style(d, "S1", 1), 0, 0, 10, 0, text: "100 mm"); }), Path.Combine(dir, "s05-weak.dwg")));
        Add(Write(Doc(d =>
        {
            Rect(d, 0, 0, 40, 20); Hole(d, 20, 10, 2); SheetWithTitleBlock(d, 1);
            var six = Style(d, "S6", 6); var one = Style(d, "S1", 1);
            Linear(d, six, 0, 0, 40, 0); Linear(d, six, 0, 0, 0, 20, vertical: true);
            Linear(d, one, 0, 10, 20, 10); Linear(d, one, 10, 0, 10, 20, vertical: true);
        }), Path.Combine(dir, "s06-conflict.dwg")));
        Add(PartDrawing(dir, "s07-unitless-metric", 1, insUnits: "Unitless"));
        Add(PartDrawing(dir, "s08-inches", 1, insUnits: "Inches"));
        Add(Write(Doc(d =>
        {
            PartView(d, 1, 1000 / 6.0, 400 / 6.0);
            SheetWithTitleBlock(d, 1, massNote: "Mass: 6.20 kg");
        }), Path.Combine(dir, "s09-mass.dwg")));
        Add(PartDrawing(dir, "s10-cross", 1, d => Rect(d, 345, -25, 30, 12)));
        Add(PartDrawing(dir, "s11-stray", 1, d => d.Entities.Add(new ACadSharp.Entities.Line { StartPoint = P(900, 900), EndPoint = P(950, 930) })));
        Add(Stack(dir, "s12-stack", new View(150, 50, 1), new View(150, 45, 1), new View(150, 40, 1)));
        Add(Stack(dir, "s13-gap", new View(150, 50, 1), new View(150, 45, 1, false), new View(150, 40, 1)));
        Add(Stack(dir, "s14-mixed", new View(150, 50, 1), new View(200, 60, 2), new View(150, 42, 1)));
        string damaged = Path.Combine(dir, "s15-damaged.dwg");
        File.WriteAllBytes(damaged, File.ReadAllBytes(files[0])[..6000]); Add(damaged);
        string text = Path.Combine(dir, "s16-text.dwg");
        File.WriteAllText(text, "this is not a drawing\r\n"); Add(text);
        Add(Write(NewDoc(), Path.Combine(dir, "s17-empty.dwg")));
        string huge = Path.Combine(dir, "s18-huge.dwg");
        using (var stream = new FileStream(huge, FileMode.Create)) stream.SetLength(DwgConversionService.MaxFileBytes + 1);
        Add(huge);
        Add(Path.Combine(dir, "s19-missing.dwg"));
        Add(PartDrawing(dir, "s20-dxf-good", 1, dxf: true));
        Add(PartDrawing(dir, "s21-dxf-inches", 1, insUnits: "Inches", dxf: true));
        Add(PartDrawing(dir, "s22-dxf-unitless", 1, insUnits: "Unitless", dxf: true));
        Add(PartDrawing(dir, "s23-dxf-cm", 1, insUnits: "Centimeters", dxf: true));
        string locked = PartDrawing(dir, "s24-dxf-locked", 1, dxf: true); Add(locked);
        Add(PartDrawing(dir, "s25-dxf-layers", 1, d =>
        {
            d.Layers.Add(new ACadSharp.Tables.Layer("Tekst"));
            var line = new ACadSharp.Entities.Line { StartPoint = P(0, 0), EndPoint = P(30, 30) };
            line.Layer = d.Layers["Tekst"];
            d.Entities.Add(line);
        }, dxf: true));

        var window = new DrawingBatchPreparationWindow(files);
        ctx.Exercise(window);
        var rows = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(window, "rows");
        var status = Field<TextBlock>(window, "status");
        string DumpRow(BatchDrawingRow r)
        {
            var parts = new List<string> { $"{r.Level}", r.Status, "D: " + r.Detail, $"size={r.SizeText} scale={r.ScaleText} real={r.RealWidthText} src={r.SourceWidthText} words={r.ScaleWords}" };
            if (r.NeedsViewChoice) parts.Add("summary=" + r.ViewChoiceSummary);
            return Join(parts);
        }

        string exclusiveNote;
        Task run;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))              // the file another program really locks
        {
            run = RunOnWindowThread(window, "Analyze");
            exclusiveNote = run.Status.ToString();
        }
        put("window.run", exclusiveNote + " | " + status.Text);
        foreach (var r in rows) put("file." + Path.GetFileNameWithoutExtension(r.FilePath), DumpRow(r));

        // the statistics lines the single cleaner shows (the analysis of the rows above)
        foreach (var r in rows.Where(r => r.Drawing != null))
        {
            var d = r.Drawing!;
            var lines = new List<string>();
            foreach (string key in new[] { "selection_note", "main_view_warning", "main_view_choice", "dimension_scale_message" })
                if (d.Stats.TryGetValue(key, out var v)) lines.Add(key + ": " + v.GetString());
            if (d.Stats.TryGetValue("dimension_scale_warnings", out var sw) && sw.ValueKind == JsonValueKind.Array) lines.Add("dimension_scale_warnings: " + Join(sw.EnumerateArray().Select(x => x.GetString() ?? "")));
            if (d.Stats.TryGetValue("warnings", out var w) && w.ValueKind == JsonValueKind.Array) lines.Add("warnings: " + Join(w.EnumerateArray().Select(x => x.GetString() ?? "")));
            put("stats." + Path.GetFileNameWithoutExtension(r.FilePath), Join(lines));
        }

        // what the operator does in the table
        var byName = rows.ToDictionary(r => Path.GetFileNameWithoutExtension(r.FilePath));
        var setReviewedAll = typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", Flags)!;
        setReviewedAll.Invoke(window, new object[] { true });
        put("window.tickall", status.Text);
        setReviewedAll.Invoke(window, new object[] { false });
        put("window.untick", status.Text);

        var table = Field<DataGrid>(window, "table");
        var beginEdit = typeof(DrawingBatchPreparationWindow).GetMethod("OnBeginningEdit", Flags)!;
        string Edit(BatchDrawingRow r)
        {
            var args = new DataGridBeginningEditEventArgs(table.Columns[4], new DataGridRow { Item = r }, null);
            status.Text = "";
            beginEdit.Invoke(window, new object?[] { table, args });
            return $"{args.Cancel} | {status.Text}";
        }
        put("window.edit.views", Edit(byName["s12-stack"]));
        var viewRow = byName["s12-stack"];
        byName["s01-good"].Confirm(DrawingContours.MakeParts(new[] { new List<Point2D> { new(0, 0), new(10, 0), new(10, 5), new(0, 5) } }, 10, "c"));
        put("window.edit.confirmed", Edit(byName["s01-good"]));

        table.SelectedItem = null;
        typeof(DrawingBatchPreparationWindow).GetMethod("Review", Flags)!.Invoke(window, null);
        put("window.review.nothing", status.Text);
        typeof(DrawingBatchPreparationWindow).GetMethod("PickView", Flags)!.Invoke(window, new object?[] { null });
        put("window.pick.nothing", status.Text);

        window.ApplyViewChoice(viewRow, 1);
        put("window.view.chosen", status.Text + " | " + DumpRow(viewRow));
        window.ApplyViewChoice(byName["s14-mixed"], 9);
        put("window.view.failed", status.Text);
        window.ApplyViewChoice(byName["s13-gap"], 1);                                    // a view that no dimension measures: its ×1 is only assumed
        put("window.view.assumed", status.Text + " | " + DumpRow(byName["s13-gap"]));
        window.ApplyViewChoice(byName["s14-mixed"], 1);                                  // another view of another scale
        put("window.view.mixed", status.Text + " | " + DumpRow(byName["s14-mixed"]));
        setReviewedAll.Invoke(window, new object[] { true });                            // no file waits for a view any more: the first forms of the sentences
        put("window.tickall.afterviews", status.Text);
        setReviewedAll.Invoke(window, new object[] { false });

        var confirmed = typeof(DrawingBatchPreparationWindow).GetMethod("ConfirmedParts", Flags)!;
        foreach (var r in rows) r.Reviewed = false;
        put("window.confirm.none", Throws(() => confirmed.Invoke(window, null)));
        byName["s03-unknown"].Reviewed = true;
        put("window.confirm.noscale", Throws(() => confirmed.Invoke(window, null)));
        byName["s03-unknown"].Reviewed = false;
        status.Text = "";

        var guarded = typeof(DrawingBatchPreparationWindow).GetMethod("Guarded", Flags)!;
        Pump((Task)guarded.Invoke(window, new object[] { "Puhasta kõik", (Func<Task>)(() => throw new InvalidOperationException("test failure")) })!, TimeSpan.FromSeconds(10));
        put("window.guarded", status.Text);
        // opt-in picture (CALCULAATOR_DWG_SCREENSHOT = folder): the window as the operator sees it in the language of the interface
        if (Lang == "en") { LayOut(window); UiLanguage.Apply((DependencyObject)window.Content, "en"); }
        DwgFixtureCheck.Screenshot(window, "dwgtekst-batch-" + Lang + ".png", 1500, 900);
        window.Close();

        // "Peata": the run is stopped while the first file is worked on
        var stopWindow = new DrawingBatchPreparationWindow(new[] { files[0], files[1] });
        ctx.Exercise(stopWindow);
        var stopRows = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(stopWindow, "rows");
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var stopRun = (Task)typeof(DrawingBatchPreparationWindow).GetMethod("Analyze", Flags)!.Invoke(stopWindow, null)!;
            Field<Button>(stopWindow, "stop").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Pump(stopRun, TimeSpan.FromMinutes(2));
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
        put("stop.status", Field<TextBlock>(stopWindow, "status").Text);
        foreach (var r in stopRows) put("stop.row." + r.Name, $"{r.Level} | {r.Status} | {r.Detail}");
        stopWindow.Close();
    }

    // ── F: conversion messages ───────────────────────────────────────────────
    static void Conversion(string dir, Action<string, string?> put)
    {
        string good = PartDrawing(dir, "f-good", 1);
        string text = Path.Combine(dir, "f-text.dwg"); File.WriteAllText(text, "not a drawing");
        put("failure.notdwg", DwgConversionService.FailureMessage(new EndOfStreamException(), text));
        put("failure.truncated", DwgConversionService.FailureMessage(new EndOfStreamException(), good));
        put("failure.damaged", DwgConversionService.FailureMessage(new ArgumentOutOfRangeException("x"), good));
        put("failure.unknown", DwgConversionService.FailureMessage(new NotSupportedException("English text of the library"), good));
        put("failure.locked", DwgConversionService.FailureMessage(new DrawingFileLockedException(good, null), good));
        string ConvertText(string path)
        {
            try { Task.Run(() => DwgConversionService.ConvertAsync(path, Path.Combine(dir, "w-" + Path.GetFileNameWithoutExtension(path)), CancellationToken.None)).GetAwaiter().GetResult(); return "<converted>"; }
            catch (Exception ex) { return ExceptionText(ex); }
        }
        put("convert.missing", ConvertText(Path.Combine(dir, "f-missing.dwg")));
        put("convert.empty", ConvertText(Write(NewDoc(), Path.Combine(dir, "f-empty.dwg"))));
        // the converter process stopped at a memory limit of 1 MB: the message names the limit and the file (this is the application program, run as the converter)
        string exe = Path.Combine(AppContext.BaseDirectory, "Calculaator.exe");
        var oldExecutable = DwgConversionService.ChildExecutable; var oldLimit = DwgConversionService.ChildMemoryLimitMb;
        try
        {
            DwgConversionService.ChildExecutable = exe; DwgConversionService.ChildMemoryLimitMb = 1;
            put("convert.memory.child", ConvertText(good));
            DwgConversionService.ChildMemoryLimitMb = 4000;
            string damaged = Path.Combine(dir, "f-damaged.dwg"); File.WriteAllBytes(damaged, File.ReadAllBytes(good)[..6000]);
            put("convert.damaged.child", ConvertText(damaged));
            string emptyChild = Write(NewDoc(), Path.Combine(dir, "f-empty-child.dwg"));
            put("convert.empty.child", ConvertText(emptyChild));
        }
        finally { DwgConversionService.ChildExecutable = oldExecutable; DwgConversionService.ChildMemoryLimitMb = oldLimit; }
    }

    // ── G: DXF import diagnostics ────────────────────────────────────────────
    static string Ascii(string dir, string name, string entities, int insUnits = 4, string tables = "", string blocks = "")
    {
        string path = Path.Combine(dir, name + ".dxf");
        var sb = new StringBuilder("0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n" + insUnits.ToString(CultureInfo.InvariantCulture) + "\n0\nENDSEC\n");
        if (tables.Length > 0) sb.Append("0\nSECTION\n2\nTABLES\n").Append(tables).Append("0\nENDSEC\n");
        if (blocks.Length > 0) sb.Append("0\nSECTION\n2\nBLOCKS\n").Append(blocks).Append("0\nENDSEC\n");
        sb.Append("0\nSECTION\n2\nENTITIES\n").Append(entities).Append("0\nENDSEC\n0\nEOF\n");
        File.WriteAllText(path, sb.ToString());
        return path;
    }

    static string Seg(double x1, double y1, double x2, double y2, string layer = "0")
        => FormattableString.Invariant($"0\nLINE\n8\n{layer}\n10\n{x1}\n20\n{y1}\n11\n{x2}\n21\n{y2}\n");

    static string Square(double x, double y, double size, string layer = "0")
        => Seg(x, y, x + size, y, layer) + Seg(x + size, y, x + size, y + size, layer) + Seg(x + size, y + size, x, y + size, layer) + Seg(x, y + size, x, y, layer);

    static void DxfDiagnostics(string dir, Action<string, string?> put)
    {
        void Case(string name, string path, DxfImportOptions? options = null)
        {
            try
            {
                var result = DxfImportService.Parse(path, options);
                put("dxf." + name, $"blocked={result.IsBlocked} | " + Join(result.Diagnostics.Select(d => $"{d.Severity}/{d.Code}: {DiagnosticText(d)}")));
            }
            catch (Exception ex) { put("dxf." + name, "REFUSED " + ex.GetType().Name + ": " + ExceptionText(ex)); }
        }
        Case("open", Ascii(dir, "g01", Seg(0, 0, 10, 0) + Seg(10, 0, 10, 5)));
        Case("stray", Ascii(dir, "g02", Square(0, 0, 100) + Seg(300, 300, 340, 320)));
        Case("openinside", Ascii(dir, "g03", Square(0, 0, 100) + Seg(20, 20, 60, 40)));
        Case("cross", Ascii(dir, "g04", Square(0, 0, 100) + Square(50, 50, 100)));
        Case("duplicates", Ascii(dir, "g05", Square(0, 0, 100) + Seg(0, 0, 100, 0)));
        Case("stub", Ascii(dir, "g06", Square(0, 0, 100) + Seg(50, 0, 50, -0.1)));
        Case("gap", Ascii(dir, "g07", Seg(0, 0, 100, 0) + Seg(100, 0, 100, 100) + Seg(100, 100, 0, 100) + Seg(0, 100, 0, 0.1)));
        Case("multiple", Ascii(dir, "g08", Square(0, 0, 100) + Square(300, 0, 100)));
        Case("island", Ascii(dir, "g09", Square(0, 0, 100) + Square(10, 10, 80) + Square(20, 20, 60)));
        Case("branched", Ascii(dir, "g10", Square(0, 0, 100) + Seg(100, 50, 150, 50)));
        Case("layers", Ascii(dir, "g11", Square(0, 0, 100, "CUT") + Seg(0, 0, 100, 100, "DIM") + Seg(0, 0, 50, 50, "XYZ") + Seg(5, 5, 6, 6, "HIDDEN"), 4,
            "0\nTABLE\n2\nLAYER\n0\nLAYER\n2\nHIDDEN\n70\n1\n62\n7\n0\nENDTAB\n"));
        Case("ignored", Ascii(dir, "g12", Square(0, 0, 100) + "0\nTEXT\n8\n0\n10\n0\n20\n0\n1\nabc\n" + "0\nFOOBAR\n8\n0\n"));
        Case("paper", Ascii(dir, "g13", Square(0, 0, 100) + "0\nLINE\n8\n0\n67\n1\n10\n0\n20\n0\n11\n5\n21\n5\n"));
        Case("blockmissing", Ascii(dir, "g14", Square(0, 0, 100) + "0\nINSERT\n8\n0\n2\nNOPE\n10\n0\n20\n0\n"));
        Case("blockself", Ascii(dir, "g15", Square(0, 0, 100) + "0\nINSERT\n8\n0\n2\nSELF\n10\n0\n20\n0\n", 4, "", "0\nBLOCK\n8\n0\n2\nSELF\n70\n0\n10\n0\n20\n0\n0\nINSERT\n8\n0\n2\nSELF\n10\n0\n20\n0\n0\nENDBLK\n"));
        Case("inches", Ascii(dir, "g16", Square(0, 0, 100), 1));
        Case("inches.confirmed", Ascii(dir, "g17", Square(0, 0, 100), 1), new DxfImportOptions(25.4, null));
        Case("unitless", Ascii(dir, "g18", Square(0, 0, 100), 0));
        Case("unusual", Ascii(dir, "g19", Square(0, 0, 1)));
        Case("onlytext", Ascii(dir, "g20", "0\nTEXT\n8\n0\n10\n0\n20\n0\n1\nabc\n"));
        Case("empty", Ascii(dir, "g21", ""));
        Case("tiny", Ascii(dir, "g22", Seg(0, 0, 0.01, 0) + Seg(0.01, 0, 0.01, 0.01)));
        Case("onlydim", Ascii(dir, "g23", Seg(0, 0, 10, 0, "DIM") + Seg(10, 0, 10, 5, "DIM")));
        string broken = Path.Combine(dir, "g24.dxf"); File.WriteAllText(broken, "0\nSECTION\n2\nENTITIES\nxyz\nLINE\n"); Case("badcode", broken);
        string noEntities = Path.Combine(dir, "g26.dxf"); File.WriteAllText(noEntities, "0\nSECTION\n2\nHEADER\n0\nENDSEC\n0\nEOF\n"); Case("noentitiessection", noEntities);
        string dimScale = Path.Combine(dir, "g27.dxf"); File.WriteAllText(dimScale, "0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n");
        put("dxf.dimscale.empty", DimensionScaleText(dimScale));
        string dimBinary = Path.Combine(dir, "g28.dxf"); File.WriteAllText(dimBinary, "garbage\nmore garbage\nx\n"); put("dxf.dimscale.unreadable", DimensionScaleText(dimBinary));
        string dimOne = Path.Combine(dir, "g29.dxf");
        File.WriteAllText(dimOne, "0\nSECTION\n2\nENTITIES\n0\nDIMENSION\n8\n0\n1\n100\n70\n0\n13\n0\n23\n0\n14\n10\n24\n0\n0\nDIMENSION\n8\n0\n1\n100\n70\n0\n13\n0\n23\n0\n14\n20\n24\n0\n0\nENDSEC\n0\nEOF\n");
        put("dxf.dimscale.conflict", DimensionScaleText(dimOne));
        string dimSame = Path.Combine(dir, "g30.dxf");
        File.WriteAllText(dimSame, "0\nSECTION\n2\nENTITIES\n0\nDIMENSION\n8\n0\n1\n100\n70\n0\n13\n0\n23\n0\n14\n10\n24\n0\n0\nDIMENSION\n8\n0\n1\n200\n70\n0\n13\n0\n23\n0\n14\n20\n24\n0\n0\nENDSEC\n0\nEOF\n");
        put("dxf.dimscale.proposed", DimensionScaleText(dimSame));
    }

    // ── H: saving and validation of contours ─────────────────────────────────
    static void Saving(string dir, Action<string, string?> put)
    {
        var square = new List<Point2D> { new(0, 0), new(10, 0), new(10, 10), new(0, 10) };
        Part Make() => DrawingContours.MakeParts(new[] { square }, 10, "h").Single();
        string path = Path.Combine(dir, "h.dxf");
        put("export.nopart", Throws(() => PreparedDxfExportService.Export(path, Array.Empty<Part>())));
        var estimate = Make(); estimate.SourceMeta["estimate_only"] = true;
        put("export.estimate", Throws(() => PreparedDxfExportService.Export(path, new[] { estimate })));
        var flat = Make(); flat.WidthMm = 0;
        put("export.nowidth", Throws(() => PreparedDxfExportService.Export(path, new[] { flat })));
        var broken = Make(); broken.Outlines[0] = new List<Point2D> { new(0, 0), new(1, 1) };
        put("export.badring", Throws(() => PreparedDxfExportService.Export(path, new[] { broken })));
        put("contours.none", Throws(() => DrawingContours.MakeParts(new List<List<Point2D>>(), 10, "h")));
        put("contours.nowidth", Throws(() => DrawingContours.MakeParts(new[] { square }, 0, "h")));
        var big = new List<Point2D>(); for (int i = 0; i < 30001; i++) big.Add(new(Math.Cos(i * 0.0002) * 100, Math.Sin(i * 0.0002) * 100));
        put("contours.complex", Throws(() => DrawingContours.MakeParts(new[] { big }, 10, "h")));
        put("contours.flat", Throws(() => DrawingContours.MakeParts(new[] { new List<Point2D> { new(0, 0), new(10, 0), new(20, 0) } }, 10, "h")));
        put("contours.cross", Throws(() => DrawingContours.MakeParts(new[] { square, new List<Point2D> { new(5, 5), new(15, 5), new(15, 15), new(5, 15) } }, 10, "h")));
    }

    // ── display helpers (the one place that knows how a text is shown in the language of the interface) ──
    static string Lang => SharedState.Settings.Language;
    static string ExceptionText(Exception ex) => DwgTexts.ExceptionText(ex, Lang);
    static string DiagnosticText(ImportDiagnostic d)
    {
        if (string.IsNullOrEmpty(d.MessageEn)) MissingEnglish.Add("diagnostic " + d.Code);
        return d.Text(Lang);
    }
    static string DimensionScaleText(string path)
    {
        var result = DxfDimensionScaleService.Analyze(path);
        if (string.IsNullOrEmpty(result.MessageEn)) MissingEnglish.Add("dimension scale: " + result.Message);
        return result.Text(Lang);
    }

    /// <summary>Findings of Core / Infrastructure that reached the snapshot without an English twin (filled while the snapshot is made).</summary>
    static readonly List<string> MissingEnglish = new();

    // ── English checks ───────────────────────────────────────────────────────
    static readonly Regex EstonianLetters = new("[õäöüÕÄÖÜšž]", RegexOptions.CultureInvariant);
    // words that only an Estonian text has (an English .NET message and file names never do)
    static readonly Regex EstonianWords = new(@"\b(mõõtkava|mõõt\w*|joonis\w*|kontuur\w*|vaade\w*|fail|faili\w*|failid|vajab|detaili\w*|kiht\w*|kihil|leheraam|kirjanurk\w*|eeldatud|teadmata|vastuolu|ühik\w*|salvesta\w*|sisesta\w*|kontrolli|märgitud|paranda\w*|ebaõnnestus\w*|puhasta\w*|analüüs\w*|peatatud|töötlen|ootel|olemit|mudeliruum\w*|paberiruum\w*|lõike\w*)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    static IEnumerable<string> EstonianIn(string snapshot)
    {
        foreach (string line in snapshot.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal)) continue;
            int at = line.IndexOf(" = ", StringComparison.Ordinal);
            string key = at < 0 ? line : line[..at], value = at < 0 ? "" : line[(at + 3)..];
            var letter = EstonianLetters.Match(value);
            var word = EstonianWords.Match(value);
            if (letter.Success) yield return $"{key}: \"{letter.Value}\" in …{Context(value, letter.Index)}…";
            else if (word.Success) yield return $"{key}: \"{word.Value}\" in …{Context(value, word.Index)}…";
        }
    }

    static string Context(string text, int index) => text.Substring(Math.Max(0, index - 30), Math.Min(text.Length - Math.Max(0, index - 30), 70));

    static readonly Regex Placeholder = new(@"\{(\d+)(?::[^}]*)?\}", RegexOptions.CultureInvariant);
    static string Placeholders(string text) => string.Join(",", Placeholder.Matches(text).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x, StringComparer.Ordinal));

    void EnglishChecks(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        MissingEnglish.Clear();
        string en = Snapshot(ctx, Path.Combine(dir, "en"), "en");
        string? writeEnglish = Environment.GetEnvironmentVariable("CALCULAATOR_DWGTEXTS_WRITE_ENGLISH");      // for the review of the wording: the English snapshot to a file
        if (!string.IsNullOrEmpty(writeEnglish)) File.WriteAllText(writeEnglish, en, new UTF8Encoding(false));
        var estonian = EstonianIn(en).ToList();
        check(estonian.Count == 0, $"E1: not one text of the DWG cleaner in the English interface has an Estonian letter or an Estonian word ({en.Split('\n').Length - 1} lines of rows, status lines, scale decisions, warnings, reasons and errors)"
            + (estonian.Count > 0 ? " – " + string.Join(" || ", estonian.Take(8)) + (estonian.Count > 8 ? $" … ({estonian.Count} in all)" : "") : ""));
        check(MissingEnglish.Count == 0, "E1: every DXF import finding that reached the snapshot has its English twin" + (MissingEnglish.Count > 0 ? " – missing: " + string.Join(", ", MissingEnglish.Distinct().Take(10)) : ""));

        // the key phrases are English
        foreach (string phrase in new[]
        {
            "row.initial.status = Pending", "SCALE UNKNOWN: ", "UNIT PROPOSED mm (the file has no unit). ", "SCALE ×1 ASSUMED (file unit mm).", "SCALE CONFLICT: ", "VIEW CHOICE NEEDED. ", "Scale ×1 (3 dimensions, DIMLFAC 1) – confirm. Drawn 100 × 50 → real 100 × 50 mm.",
            "Needs fixing: DWG conversion failed: the file is truncated (the end is missing, e.g. an interrupted copy). If needed, save a DXF from the CAD program.",
            "Needs fixing: The DWG model space is empty (DWG version AC1032).", "Needs fixing: The DWG file is too large (50 MB, limit 50 MB).",
            "Needs fixing: The file is locked by another program – close it there and try again", "Stopped, not analysed.", "Analysed 25/25. Check the previews, scales and sizes (green = fits, yellow = check, red = enter)",
            "The DWG was converted locally to DXF. Check the contours and the scale; the original was not changed.", "Sheet frame and extra views removed.", "Parts: 1 · contours selected: 2.",
            "Mass check: the note 6.2 kg gives a 71.984 mm sheet", "The sheet is ×2 A3 (frame 840 × 594)", "1 dimension differs from the others (×5).", "View 1 (contour #",
            "view 2/3 chosen, size 150 × 45 mm; the row is ticked as checked.", "Ticked 10/25 usable files.", "All files unticked.", "Stopped. Analysed 0/2; the results so far are kept.",
            "Clean all: unexpected error – test failure. Details are in the log (Logs).", "choose view", "? (drawn 100 × 50)", "The file header says inch ($INSUNITS = 1)", "The DXF unit is not millimetres ($INSUNITS = 5, cm)",
            "Crossings between closed contours: 2", "No closed contour was found (open lines: 1).", "The enclosing rectangle 10 × 5 mm is used in nesting.",
            "The contours of the sheet frame or title block cross each other", "The cleaner removed open lines and kept the real closed contours.",
            "Non-cut layers were left out (dimensions, text, bending, frame): DIM (1).", "Layers that are switched off or frozen were left out: HIDDEN (1).",
            "Part h_1 has no suitable cut contour.", "Choose at least one contour.", "The selected contours cross or touch each other.", "No such view. (Parameter 'index')",
            "DWG reading was stopped: processing the file needed more than 1 MB of memory (f-good.dwg).", "Scale entered by hand: ×2 → real 200 × 100 mm. Analysis: ",
            "Invalid scale \"abc\". Example: 12.5 or 12,5", "Suggestion from the dimensions ×10 (2 related dimensions). Check before use.",
            "The unit needs confirmation: $INSUNITS = 1 (inches).", "Unit confirmed: inches ($INSUNITS = 1 (inches)).", "No cut geometry was found in the DXF file. Found non-cut objects: TEXT (1).",
            "The file is empty."
        })
            check(en.Contains(phrase), "E2: the English snapshot has the phrase \"" + phrase + "\"");

        // the child process (the real program, started as the converter) writes its error texts in the language it is asked for; the older form of the arguments still works
        ChildProcess(ctx, dir);

        Completeness(check);
    }

    static void ChildProcess(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        string exe = Path.Combine(AppContext.BaseDirectory, "Calculaator.exe");
        check(File.Exists(exe), "E3: the application program (Calculaator.exe) is next to the test, so the converter child can be started");
        string good = PartDrawing(dir, "e3-good", 1);
        string damaged = Path.Combine(dir, "e3-damaged.dwg"); File.WriteAllBytes(damaged, File.ReadAllBytes(good)[..6000]);
        string empty = Write(NewDoc(), Path.Combine(dir, "e3-empty.dwg"));
        (int Code, string? Error, bool Converted) Run(string source, string work, params string[] extra)
        {
            Directory.CreateDirectory(work);
            var start = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe)! };
            foreach (string argument in new[] { "--dwg-convert", source, work, Environment.ProcessId.ToString(CultureInfo.InvariantCulture) }.Concat(extra)) start.ArgumentList.Add(argument);
            using var process = System.Diagnostics.Process.Start(start)!;
            _ = process.StandardOutput.ReadToEndAsync(); _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120000)) { try { process.Kill(true); } catch (InvalidOperationException) { } return (-1, "timeout", false); }
            string resultFile = Path.Combine(work, "dwg-result.json");
            if (!File.Exists(resultFile)) return (process.ExitCode, null, false);
            using var doc = JsonDocument.Parse(File.ReadAllText(resultFile));
            string? error = doc.RootElement.TryGetProperty("Error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            bool converted = doc.RootElement.TryGetProperty("Conversion", out var c) && c.ValueKind == JsonValueKind.Object;
            return (process.ExitCode, error, converted);
        }
        var oldForm = Run(damaged, Path.Combine(dir, "e3-w1"));
        check(oldForm.Code == 3 && oldForm.Error != null && oldForm.Error.StartsWith("DWG teisendamine ebaõnnestus: fail on kärbitud"), "E3: the older form of the arguments (no language) still works and the converter answers in Estonian (" + oldForm.Error + ")");
        var estonianForm = Run(damaged, Path.Combine(dir, "e3-w2"), "et");
        check(estonianForm.Code == 3 && estonianForm.Error == oldForm.Error, "E3: the language argument \"et\" gives the same Estonian answer");
        var english = Run(damaged, Path.Combine(dir, "e3-w3"), "en");
        check(english.Code == 3 && english.Error != null && english.Error.StartsWith("DWG conversion failed: the file is truncated") && !EstonianIn("e = " + english.Error).Any(), "E3: with the language argument \"en\" the converter answers in English (" + english.Error + ")");
        var emptyEnglish = Run(empty, Path.Combine(dir, "e3-w4"), "en");
        check(emptyEnglish.Code == 3 && emptyEnglish.Error != null && emptyEnglish.Error.StartsWith("The DWG model space is empty") && !EstonianIn("e = " + emptyEnglish.Error).Any(), "E3: the English converter names the empty model space in English (" + emptyEnglish.Error + ")");
        var emptyEstonian = Run(empty, Path.Combine(dir, "e3-w5"));
        check(emptyEstonian.Code == 3 && emptyEstonian.Error != null && emptyEstonian.Error.StartsWith("DWG mudeliruum on tühi"), "E3: and the Estonian one in Estonian (" + emptyEstonian.Error + ")");
        var okEnglish = Run(good, Path.Combine(dir, "e3-w6"), "en");
        check(okEnglish.Code == 0 && okEnglish.Converted && okEnglish.Error == null, "E3: a good drawing is converted with the language argument too");
        var unknownLanguage = Run(damaged, Path.Combine(dir, "e3-w7"), "xx");
        check(unknownLanguage.Error == oldForm.Error, "E3: an unknown language falls back to Estonian");

        // through the application's own path: the analysis of the English interface carries the converter's English text
        string language = SharedState.Settings.Language;
        var oldExecutable = DwgConversionService.ChildExecutable; var oldLimit = DwgConversionService.ChildMemoryLimitMb;
        try
        {
            DwgConversionService.ChildExecutable = exe; DwgConversionService.ChildMemoryLimitMb = 4000;
            SharedState.Settings.Language = "en";
            string message;
            try { AnalyzeFile(damaged, Path.Combine(dir, "e3-w8")); message = "<no refusal>"; } catch (Exception ex) { message = ex.Message; }
            check(message.StartsWith("DWG conversion failed: the file is truncated"), "E3: the analysis through the converter process refuses a truncated DWG in English when the interface is English (" + message + ")");
            SharedState.Settings.Language = "et";
            try { AnalyzeFile(damaged, Path.Combine(dir, "e3-w9")); message = "<no refusal>"; } catch (Exception ex) { message = ex.Message; }
            check(message.StartsWith("DWG teisendamine ebaõnnestus: fail on kärbitud"), "E3: ...and in Estonian when it is Estonian (" + message + ")");
        }
        finally { SharedState.Settings.Language = language; DwgConversionService.ChildExecutable = oldExecutable; DwgConversionService.ChildMemoryLimitMb = oldLimit; }
    }

    // ── completeness: every text has its translation ─────────────────────────
    static void Completeness(Action<bool, string> check)
    {
        var constants = typeof(DwgTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (Name: f.Name, Value: (string)f.GetRawConstantValue()!)).ToList();
        check(constants.Count >= 130, $"E4: DwgTexts has its templates as constants ({constants.Count})");
        var register = typeof(UiLanguage).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
            .Where(f => f.Name == "English2727DwgRows" && f.FieldType == typeof(Dictionary<string, string>)).Select(f => (Dictionary<string, string>)f.GetValue(null)!).FirstOrDefault();
        check(register != null, "E4: the translations are in UiLanguage.Dwg2727.cs (English2727DwgRows)");
        var missing = new List<string>(); var same = new List<string>(); var placeholders = new List<string>(); var estonianFree = new List<string>();
        var notRegistered = new List<string>(); var duplicates = constants.GroupBy(c => c.Value).Where(g => g.Count() > 1).Select(g => string.Join("=", g.Select(x => x.Name))).ToList();
        foreach (var (name, value) in constants)
        {
            string english = UiLanguage.Translate(value, "en");
            if (english == value) { missing.Add(name); continue; }
            if (UiLanguage.Translate(value, "et") != value) same.Add(name + " (Estonian changed)");
            if (Placeholders(value) != Placeholders(english)) placeholders.Add($"{name} ({Placeholders(value)} / {Placeholders(english)})");
            if (EstonianLetters.IsMatch(english) || EstonianWords.IsMatch(english)) estonianFree.Add(name);
            if (register != null && register.TryGetValue(value, out var own) && own != english) notRegistered.Add(name + " (another register answers first)");
        }
        check(missing.Count == 0, "E4: every DwgTexts constant has an English translation" + (missing.Count > 0 ? " – missing: " + string.Join(", ", missing) : ""));
        check(same.Count == 0 && duplicates.Count == 0, "E4: the Estonian side is unchanged by the register and no two constants share a text" + (same.Count + duplicates.Count > 0 ? " – " + string.Join(", ", same.Concat(duplicates)) : ""));
        check(placeholders.Count == 0, "E4: the placeholders {n} of every translation are those of the Estonian template" + (placeholders.Count > 0 ? " – " + string.Join(", ", placeholders) : ""));
        check(estonianFree.Count == 0, "E4: no English translation has an Estonian letter or word" + (estonianFree.Count > 0 ? " – " + string.Join(", ", estonianFree) : ""));
        check(notRegistered.Count == 0, "E4: the translation that is used is the one of English2727DwgRows" + (notRegistered.Count > 0 ? " – " + string.Join(", ", notRegistered) : ""));
        // formatting: every template and translation can be filled with enough arguments and keeps no stray brace
        var broken = new List<string>();
        foreach (var (name, value) in constants)
            foreach (string language in new[] { "et", "en" })
                try { DwgTexts.Fmt(value, language, Enumerable.Range(0, 9).Select(i => (object?)("A" + i)).ToArray()); }
                catch (FormatException) { broken.Add(name + "/" + language); }
        check(broken.Count == 0, "E4: every template and translation can be formatted" + (broken.Count > 0 ? " – " + string.Join(", ", broken) : ""));
        // the English twins of Core
        var diag = new ImportDiagnostic(ImportSeverity.Info, "X", "Eesti", "English");
        check(diag.Text("en") == "English" && diag.Text("et") == "Eesti" && diag.Text(null) == "Eesti" && diag.Message == "Eesti" && diag.ToString() == "ℹ Eesti" && new ImportDiagnostic(ImportSeverity.Info, "X", "Eesti").Text("en") == "Eesti",
            "E4: ImportDiagnostic.Text gives the English twin for \"en\"; Message and ToString stay Estonian; a finding without a twin stays Estonian");
        var ex = new InvalidDataException("Eesti").WithEnglish("English");
        check(BilingualText.Of(ex, "en") == "English" && BilingualText.Of(ex, "et") == "Eesti" && ex.Message == "Eesti" && BilingualText.Of(new InvalidDataException("Eesti"), "en") == "Eesti",
            "E4: BilingualText gives the English twin of an exception for \"en\" and leaves its Message Estonian");
        check(DwgTexts.ExceptionText(new DrawingFileLockedException("x", null), "en") == DrawingFileLockedException.MessageEn && DwgTexts.ExceptionText(new DrawingFileLockedException("x", null), "et") == DrawingFileLockedException.MessageEt,
            "E4: the locked-file exception has both languages");
    }
}
