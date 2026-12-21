using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ACadSharp;
using ACadSharp.IO;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using static DwgScaleFixtures;
using WpfPath = System.Windows.Shapes.Path;

/// <summary>
/// 2.7.27 (rühm dwg), Jüri 08.10: a drawing with several similar dimensioned views "comes out separately" and the operator chooses the view. Synthetic
/// DWGs only (ACadSharp + DwgWriter): a stack of three views of one part, the same with a view that carries no dimension, a stack at different scales, and a
/// drawing with one clear main view for the regression. The checks go through the real windows, laid out off-screen and never shown: no dialog is opened
/// (the picker's confirming button is clicked as an event, <c>ShowDialog</c> is never called).
/// </summary>
sealed class DwgViewChoiceSmoke : ISmokeSection
{
    public string Title => "DWG cleaner 2727 view choice: several similar views are listed separately, chosen in the picker and in the single cleaner";

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    public void Run(SmokeContext ctx)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-dwg2727-views-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var check = ctx.Check;
            var visibleBefore = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).ToList();
            // 1. a stack of three views of one part, all dimensioned, at the same scale (bottom to top: 50, 45 and 40 mm high)
            string stack = Stack(dir, "v-stack", new View(150, 50, 1), new View(150, 45, 1), new View(150, 40, 1));
            // 2. the same, but the middle one carries no dimension (the shape of the customer's three stacked views)
            string gap = Stack(dir, "v-gap", new View(150, 50, 1), new View(150, 45, 1, false), new View(150, 40, 1));
            // 3. three views at different scales: the bottom one 1:1, the middle one 1:2 (drawn 100 × 30, real 200 × 60), the top one 1:1
            string mixed = Stack(dir, "v-mixed", new View(150, 50, 1), new View(200, 60, 2), new View(150, 42, 1));
            // 4. one clear main view with a small side view (A1–A4 style): no choice
            string single = Write(Doc(d => { PartView(d, 1, 150, 50, 0, 10, "M"); PartView(d, 1, 20, 40, 170, 10, "Side"); SheetWithTitleBlock(d, 1); }), Path.Combine(dir, "v-single.dwg"));

            Candidates(check, dir, stack, gap, mixed, single);
            Choosing(check, dir, stack, mixed);
            Batch(ctx, dir, stack, mixed, single);
            UnknownScaleChoice(ctx, dir);
            Picker(ctx, dir, stack, gap);
            SingleCleaner(ctx, dir, mixed, single);
            Translations(ctx, dir, stack, gap);
            var shown = Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && !visibleBefore.Contains(w)).Select(w => w.GetType().Name).ToList();
            check(shown.Count == 0, "V11: nothing of this section reached a screen: no window was shown and no dialog was opened (the windows were laid out off-screen, ShowDialog was never called)" + (shown.Count > 0 ? " – visible: " + string.Join(", ", shown) : ""));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    // ── fixtures and helpers ─────────────────────────────────────────────────
    sealed record View(double RealW, double RealH, double K, bool Dimensioned = true);

    static CadDocument Doc(Action<CadDocument> build)
    {
        var doc = NewDoc("Millimeters");
        build(doc);
        return doc;
    }

    /// <summary>Views one above the other (the first of <paramref name="bottomToTop"/> lowest) on an A3 sheet with a title block. A dimensioned view has its
    /// rectangle, a hole and three dimensions at the scale 1:K; the others rectangle and hole only.</summary>
    static CadDocument StackDoc(View[] bottomToTop, string units = "Millimeters")
    {
        var doc = NewDoc(units);
        double y = 10; int i = 0;
        foreach (var v in bottomToTop)
        {
            double w = v.RealW / v.K, h = v.RealH / v.K;
            if (v.Dimensioned) PartView(doc, v.K, v.RealW, v.RealH, 0, y, "V" + i);
            else { Rect(doc, 0, y, w, h); Hole(doc, w / 2, y + h / 2, Math.Min(v.RealW, v.RealH) / 10 / v.K); }
            y += h + 50; i++;
        }
        SheetWithTitleBlock(doc, 1);
        return doc;
    }

    static string Stack(string dir, string name, params View[] bottomToTop) => Write(StackDoc(bottomToTop), Path.Combine(dir, name + ".dwg"));

    /// <summary>The same drawing saved as a DXF file: its dimension evidence comes from the DXF text, not from the DWG reader.</summary>
    static string StackDxf(string dir, string name, params View[] bottomToTop)
    {
        string path = Path.Combine(dir, name + ".dxf");
        DxfWriter.Write(path, StackDoc(bottomToTop), false, null, (_, _) => { });
        return path;
    }

    static PreparedDrawing Analyze(string path, string work)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None)).GetAwaiter().GetResult();
    }

    static (double Width, double Height) Selected(PreparedDrawing d)
    {
        var points = d.Contours.Where(c => c.Selected).SelectMany(c => c.Points).ToList();
        return points.Count == 0 ? (0, 0) : (points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
    }

    static bool Near(double a, double b, double tolerance = 1e-3) => Math.Abs(a - b) <= tolerance;
    static string Sizes(PreparedDrawing d) => string.Join(" | ", d.ViewCandidates.Select(v => $"{v.DrawnWidth:0.##}×{v.DrawnHeight:0.##}"));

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
    static void RunOnWindowThread(object window, string method, params object[] arguments)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var run = (Task)window.GetType().GetMethod(method, Flags)!.Invoke(window, arguments)!;
            Pump(run, TimeSpan.FromMinutes(2));
            run.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
    }

    static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Flags)!.GetValue(owner)!;

    static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T found) yield return found;
            foreach (var inner in Logical<T>(child)) yield return inner;
        }
    }

    static string ReadLog()
    {
        try { using var stream = new FileStream(AppLogger.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var reader = new StreamReader(stream); return reader.ReadToEnd(); }
        catch (IOException) { return ""; }
    }

    /// <summary>Lays the content of a window that is never shown out at 1600 × 1000: its templates are applied and the controls get their sizes (the window's own chrome is not needed).</summary>
    static void Layout(Window window, double width = 1600, double height = 1000)
    {
        var content = (FrameworkElement)window.Content;
        var size = new Size(width, height);
        content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
        foreach (var element in Logical<FrameworkElement>(content).ToList()) element.ApplyTemplate();
        content.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
    }

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    // ── V1–V4: what the analysis finds ───────────────────────────────────────
    void Candidates(Action<bool, string> check, string dir, string stack, string gap, string mixed, string single)
    {
        var d = Analyze(stack, Path.Combine(dir, "w-stack"));
        check(d.ViewCandidates.Count == 3 && d.ViewChoiceOpen && !d.ViewChosenByOperator,
            $"V1: three similar dimensioned views are three candidates and the choice is open ({d.ViewCandidates.Count} candidates: {Sizes(d)})");
        check(d.ViewCandidates.Select(v => Math.Round(v.DrawnHeight)).SequenceEqual(new[] { 40.0, 45, 50 }) && d.ViewCandidates.All(v => Near(v.DrawnWidth, 150, .01)),
            $"V1: the candidates are in the reading order of the sheet, top view first ({Sizes(d)})");
        check(d.ViewCandidates.All(v => v.Dimensions == 3 && v.Holes == 1 && v.SelectedIds.Count == 2 && Near(v.ScaleFactor, 1) && Near(v.RealWidth, 150, .01)),
            "V1: every candidate says its dimensions (3), holes (1), contours (outline + hole), scale ×1 and real size");
        check(d.ViewCandidates.Count(v => v.Recommended) == 1 && d.ViewCandidates[d.ActiveView].Recommended && Near(d.ViewCandidates[d.ActiveView].DrawnHeight, 50, .01),
            "V1: the program would have taken the largest view (150 × 50) and says so, but the contours selected now are only its guess");
        check(Near(Selected(d).Height, 50, .01) && d.Contours.Count(c => c.Selected) == 2,
            "V1: until the operator chooses, the guess (the largest view with its hole) is what is selected");
        check(d.Stats.TryGetValue("main_view_warning", out var warning) && (warning.GetString() ?? "").Contains("3 sarnast vaadet") && (warning.GetString() ?? "").Contains("vali vaade ise"),
            "V1: the statistics carry the warning that asks the operator to choose");

        // the same stack saved as a DXF file reads the same candidates (the dimension evidence comes from the DXF text)
        var dxf = Analyze(StackDxf(dir, "v-stack-dxf", new View(150, 50, 1), new View(150, 45, 1), new View(150, 40, 1)), Path.Combine(dir, "w-stack-dxf"));
        check(dxf.ViewCandidates.Count == 3 && dxf.ViewChoiceOpen && dxf.ViewCandidates.Select(v => Math.Round(v.DrawnHeight)).SequenceEqual(new[] { 40.0, 45, 50 }) && dxf.ViewCandidates.All(v => v.Dimensions == 3 && Near(v.ScaleFactor, 1)),
            $"V1: the same three views saved as a DXF file are three candidates too ({dxf.ViewCandidates.Count} candidates: {Sizes(dxf)})");
        DrawingContourSelection.ChooseView(dxf, 1);
        check(Near(Selected(dxf).Height, 45, .01) && Near(Selected(dxf).Width, 150, .01) && dxf.Scale != null && Near(dxf.Scale.EffectiveScale, 1), "V1: and view 2 of the DXF gives 150 × 45 at ×1");

        var holes = Analyze(gap, Path.Combine(dir, "w-gap"));
        check(holes.ViewCandidates.Count == 3 && holes.ViewCandidates.Select(v => v.Dimensions).SequenceEqual(new[] { 3, 0, 3 }) && holes.ViewChoiceOpen,
            $"V2: a large view without any dimension between two dimensioned ones is listed too, with 0 dimensions (the dimensions: {string.Join(",", holes.ViewCandidates.Select(v => v.Dimensions))})");
        check(holes.ViewCandidates[1].Scale != null && Near(holes.ViewCandidates[1].DrawnHeight, 45, .01) && !holes.ViewCandidates[1].Recommended && holes.ViewCandidates.Single(v => v.Recommended).Dimensions == 3,
            "V2: the view without dimensions is never the program's own choice");
        // review round 1, finding 1: a view that no dimension measures has no scale of its own: ×1 is only assumed from the unit of the file and says so,
        // it is not shown as a measured real size next to the measured views
        var unmeasured = holes.ViewCandidates[1];
        check(unmeasured.Scale is { State: DwgScaleState.Assumed } && unmeasured.ScaleFactor == 0 && unmeasured.SizeText.StartsWith("eeldatud") && unmeasured.SizeText.Contains("150 × 45")
              && holes.ViewCandidates.Where(v => v.Dimensions == 3).All(v => Near(v.ScaleFactor, 1) && !v.SizeText.StartsWith("eeldatud") && !v.SizeText.Contains("?")),
            $"V2b: the unmeasured view of a millimetre file has no measured scale (×1 is only assumed, size \"{unmeasured.SizeText}\"), the measured ones keep ×1 and their real size");
        var gapRow = new BatchDrawingRow { FilePath = gap }; gapRow.Apply(Analyze(gap, Path.Combine(dir, "w-gap-row")));
        string gapLine = gapRow.Detail.Split(Environment.NewLine).Single(l => l.StartsWith("Vaade 2 (kontuur"));
        check(gapLine.Contains("eeldatud ×1") && !gapLine.Contains("päris 150 × 45") && !gapLine.Contains("teadmata") && gapRow.NeedsViewChoice && gapRow.ViewChoiceSummary.Contains("eeldatud 150 × 45"),
            $"V2b: the row's tooltip and file list say it as well ({gapLine})");
        gapRow.ChooseView(1);
        check(!gapRow.NeedsViewChoice && gapRow.Level == BatchRowLevel.Warn && !gapRow.Reviewed && gapRow.SizeText == "150 × 45" && (gapRow.Drawing!.Stats["main_view_choice"].GetString() ?? "").Contains("eeldatud"),
            $"V2b: choosing that view gives a yellow, unticked row (the weak scale still wants a look) and the decision says the scale is assumed ({gapRow.Drawing!.Stats["main_view_choice"].GetString()})");

        var scales = Analyze(mixed, Path.Combine(dir, "w-mixed"));
        check(scales.ViewCandidates.Count == 3 && scales.ViewCandidates.Select(v => Math.Round(v.ScaleFactor, 3)).SequenceEqual(new[] { 1.0, 2.0, 1.0 })
              && Near(scales.ViewCandidates[1].RealWidth, 200, .05) && Near(scales.ViewCandidates[1].RealHeight, 60, .05),
            $"V3: every candidate has the scale of its own dimensions: ×1, ×2 (real 200 × 60), ×1 ({string.Join(", ", scales.ViewCandidates.Select(v => v.SizeText))})");
        check(scales.ViewCandidates[1].Recommended && Near(scales.Scale?.EffectiveScale ?? 0, 2, 1e-3), "V3: the guess is the view with the largest real size (the 1:2 one) and the scale in force is its ×2");
        // review round 1, finding 2: the warning lists the candidates by drawn size; the recommendation is "the largest" by real size, so it says the real size
        string mixedWarning = scales.Stats["main_view_warning"].GetString() ?? "";
        string recommendation = mixedWarning.Contains("soovitus oli") ? mixedWarning.Substring(mixedWarning.IndexOf("soovitus oli", StringComparison.Ordinal)) : "";
        check(mixedWarning.Contains("joonistatud suurus") && recommendation.Contains("100 × 30") && recommendation.Contains("päris 200 × 60 mm") && recommendation.Contains("suurim päris suuruse järgi") && !recommendation.Contains("suurim)"),
            "V3: the warning names the drawn sizes of the candidates and says that the recommended view is the largest by real size (200 × 60 mm), not by drawn size (" + recommendation + ")");

        // the regression: one clear main view, even with a smaller dimensioned side view and the title block
        var one = Analyze(single, Path.Combine(dir, "w-single"));
        check(one.ViewCandidates.Count == 0 && !one.ViewChoiceOpen && one.ActiveView == -1 && !one.Stats.ContainsKey("main_view_warning")
              && Near(Selected(one).Width, 150, .01) && Near(Selected(one).Height, 50, .01) && one.Contours.Count(c => c.Selected) == 2,
            $"V4: a drawing with one clear main view and a small side view has no candidates and no choice; the part is the 150 × 50 view with its hole ({one.ViewCandidates.Count} candidates)");
        var plain = Analyze(PartDrawingPath(dir), Path.Combine(dir, "w-plain"));
        check(plain.ViewCandidates.Count == 0 && !plain.ViewChoiceOpen && plain.Stats.ContainsKey("frame_removed") && Near(Selected(plain).Width, 100, .01),
            "V4: the ordinary part drawing with a title block (100 × 50) is unchanged: no candidates, no choice, frame removed");
        var row = new BatchDrawingRow { FilePath = single }; row.Apply(one);
        check(!row.NeedsViewChoice && row.Level == BatchRowLevel.Ok && row.SizeText == "150 × 50", $"V4: its row is as before: green, size {row.SizeText}");
    }

    static string PartDrawingPath(string dir)
    {
        var doc = NewDoc();
        PartView(doc, 1, 100, 50);
        SheetWithTitleBlock(doc, 1);
        return Write(doc, Path.Combine(dir, "v-plain.dwg"));
    }

    // ── V5: the choice itself (service level) ────────────────────────────────
    void Choosing(Action<bool, string> check, string dir, string stack, string mixed)
    {
        var d = Analyze(stack, Path.Combine(dir, "w-choose"));
        var middle = d.ViewCandidates[1];
        string before0 = d.Stats["selection_note"].GetString() ?? "";
        check(before0.Contains("suurim"), "V5: until the operator chooses, the status line says the program took the largest view (" + before0 + ")");
        check(DrawingContourSelection.ChooseView(d, 1), "V5: choosing view 2 succeeds");
        // review round 1, finding 3: after the operator's choice the program's own note about the largest view is not true any more
        string chosenNote = d.Stats["selection_note"].GetString() ?? "";
        check(chosenNote.Contains("valis operaator") && chosenNote.Contains("vaade 2/3") && chosenNote.Contains("Leheraam eemaldatud") && !chosenNote.Contains("suurim") && !chosenNote.Contains("valiti"),
            "V5: the note about the selection says the operator chose the view and no longer claims the largest one (" + chosenNote + ")");
        var picked = d.Contours.Where(c => c.Selected).Select(c => c.Id).OrderBy(i => i).ToList();
        check(picked.SequenceEqual(middle.SelectedIds.OrderBy(i => i)) && Near(Selected(d).Width, 150, .01) && Near(Selected(d).Height, 45, .01) && d.ActiveView == 1,
            $"V5: view 2 gives view 2's geometry: its outline and hole are selected and nothing else, size {Selected(d).Width:0.##} × {Selected(d).Height:0.##}");
        check(!d.ViewChoiceOpen && d.ViewChosenByOperator && !d.Stats.ContainsKey("main_view_warning") && d.Stats["main_view_choice"].GetString()!.Contains("vaade 2/3"),
            "V5: the guess is replaced by the decision: the choice is not open any more, the warning is gone, the statistics say which view was chosen");
        check(!d.Stats["warnings"].EnumerateArray().Any(w => (w.GetString() ?? "").Contains("sarnast vaadet")) && d.Stats["warnings"].EnumerateArray().Any(w => (w.GetString() ?? "").Contains("Vaade valitud")),
            "V5: the warning list lost the guess and carries the decision");
        check(d.Scale != null && Near(d.Scale.EffectiveScale, 1) && d.Scale.State == DwgScaleState.Ok && d.Scale.Evidence >= 3 && d.Stats["dimension_scale_state"].GetString() == "ok",
            "V5: the scale is worked out again from the dimensions of the chosen view (state Ok, ≥ 3 dimensions)");
        DrawingContourSelection.ChooseView(d, 2);
        var latest = d.Stats["warnings"].EnumerateArray().Select(w => w.GetString() ?? "").ToList();
        check(latest.Count(w => w.StartsWith("Vaade valitud")) == 1 && latest.Any(w => w.Contains("vaade 3/3")) && !latest.Any(w => w.Contains("vaade 2/3")) && d.ActiveView == 2 && Near(Selected(d).Height, 50, .01),
            "V5: choosing another view afterwards replaces the earlier decision in the warnings (only \"vaade 3/3\" is left)");
        DrawingContourSelection.ChooseView(d, 1);
        var before = d.Contours.Where(c => c.Selected).Select(c => c.Id).ToList();
        check(!DrawingContourSelection.ChooseView(d, 3) && !DrawingContourSelection.ChooseView(d, -1) && d.Contours.Where(c => c.Selected).Select(c => c.Id).SequenceEqual(before),
            "V5: a view that does not exist is refused and the selection stays as it was");
        var row = new BatchDrawingRow { FilePath = stack }; row.Apply(Analyze(stack, Path.Combine(dir, "w-choose-row")));
        check(row.NeedsViewChoice && row.Level == BatchRowLevel.Choose && row.LevelSymbol == "⇄" && row.SizeText == "vali vaade" && row.Status.StartsWith("VAJAB VAATE VALIKUT")
              && row.Detail.Contains("Vaade 1 (kontuur") && row.Detail.Contains("soovitus") && row.ViewChoiceSummary.Contains("3 sarnast vaadet"),
            $"V5: the row of such a drawing is blue with the symbol ⇄, asks for the choice instead of a size and lists the candidates in its tooltip ({row.Status})");
        row.ChooseView(1);
        check(!row.NeedsViewChoice && row.Level == BatchRowLevel.Ok && row.SizeText == "150 × 45" && row.Reviewed && Near(row.Scale, 1, 1e-6) && row.Status.Contains("Vaade valitud"),
            $"V5: row.ChooseView(1): the row has the size of view 2 ({row.SizeText}), is green and ticked by the confirmation ({row.Status})");

        // different scales: the scale follows the view
        var m = Analyze(mixed, Path.Combine(dir, "w-choose-mixed"));
        DrawingContourSelection.ChooseView(m, 0);
        double topScale = m.Scale?.EffectiveScale ?? 0;
        var topRow = new BatchDrawingRow { FilePath = mixed }; topRow.Apply(m);
        DrawingContourSelection.ChooseView(m, 1);
        double middleScale = m.Scale?.EffectiveScale ?? 0;
        var middleRow = new BatchDrawingRow { FilePath = mixed }; middleRow.Apply(m);
        check(Near(topScale, 1, 1e-3) && Near(middleScale, 2, 1e-3) && topRow.SizeText == "150 × 42" && middleRow.SizeText == "200 × 60" && Near(middleRow.RealWidth, 200, .05),
            $"V6: the scale follows the chosen view: view 1 ×{topScale:0.##} → {topRow.SizeText} mm, view 2 ×{middleScale:0.##} → {middleRow.SizeText} mm");
    }

    // ── V7: the batch cleaner ────────────────────────────────────────────────
    void Batch(SmokeContext ctx, string dir, string stack, string mixed, string single)
    {
        var check = ctx.Check;
        var window = new DrawingBatchPreparationWindow(new[] { stack, single, mixed });
        ctx.Exercise(window);
        var rows = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(window, "rows");
        var table = Field<DataGrid>(window, "table");
        var statusBox = Field<TextBlock>(window, "status");
        var viewPanel = Field<Border>(window, "viewPanel");
        var viewRows = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(window, "viewRows");
        var pickView = Field<Button>(window, "pickView");
        check(viewPanel.Visibility == Visibility.Collapsed && Field<DataGrid>(window, "table").Columns.Count > 0 && ((DataGridTextColumn)table.Columns.Last()).ElementStyle.Triggers.Count == 5,
            "V7: before the analysis the list of files that need a view choice is hidden; the result cell has a blue colour among its five (orange since 2.7.31)");

        RunOnWindowThread(window, "Analyze");
        var (multi, ordinary, scales) = (rows[0], rows[1], rows[2]);
        check(multi.NeedsViewChoice && scales.NeedsViewChoice && !ordinary.NeedsViewChoice && multi.Level == BatchRowLevel.Choose && ordinary.Level == BatchRowLevel.Ok,
            $"V7: after \"Puhasta kõik\" the two files with several similar views need a choice (blue), the ordinary one is green ({multi.Level}/{ordinary.Level}/{scales.Level})");
        check(viewPanel.Visibility == Visibility.Visible && viewRows.SequenceEqual(new[] { multi, scales }) && Field<TextBlock>(window, "viewPanelTitle").Text.Contains("(2)"),
            $"V7: they are listed separately under \"Vajab vaate valikut\" ({Field<TextBlock>(window, "viewPanelTitle").Text}), the ordinary file is not in that list");
        check(statusBox.Text.Contains("2 failil on mitu sarnast vaadet") && statusBox.Text.Contains("Vajab vaate valikut"), "V7: the status line of the run names them (" + statusBox.Text + ")");
        Layout(window);
        DwgFixtureCheck.Screenshot(window, "batch-view-choice-open.png", 1500, 800);
        string log = ReadLog();
        check(log.Contains("v-stack.dwg") && log.Contains("vajab vaate valikut (3 vaadet"), "V7: the decision about each such file is in app.log: it needs a view choice and lists the sizes");

        // review round 1, finding 4: a row that waits for the view shows no number of the program's guess (drawn width, scale, real width) and those cells cannot be edited
        string? Cell(BatchDrawingRow r, string name) => typeof(BatchDrawingRow).GetProperty(name)?.GetValue(r) as string;
        check(Cell(multi, "SourceWidthText") == "" && multi.ScaleText == "" && multi.RealWidthText == "" && multi.SizeText == "vali vaade"
              && Cell(scales, "SourceWidthText") == "" && scales.ScaleText == "" && scales.RealWidthText == ""
              && Cell(ordinary, "SourceWidthText") == "150" && ordinary.ScaleText == "1" && ordinary.RealWidthText == "150",
            $"V7: the rows that wait for a view choice show no drawn width, scale or real width (guess: \"{Cell(multi, "SourceWidthText")}\"/\"{multi.ScaleText}\"/\"{multi.RealWidthText}\"), the ordinary file shows 150 / 1 / 150");
        var beginEdit = typeof(DrawingBatchPreparationWindow).GetMethod("OnBeginningEdit", Flags);
        bool EditCancelled(BatchDrawingRow r, int column)
        {
            var args = new DataGridBeginningEditEventArgs(table.Columns[column], new DataGridRow { Item = r }, null);
            beginEdit!.Invoke(window, new object?[] { table, args });
            return args.Cancel;
        }
        check(beginEdit != null && EditCancelled(multi, 4) && EditCancelled(multi, 5) && !EditCancelled(ordinary, 4) && !EditCancelled(ordinary, 5) && statusBox.Text.Contains(multi.Name) && statusBox.Text.Contains("Vali vaade"),
            "V7: the scale and real width cells of such a row cannot be edited (the status line says to choose the view first), those of an ordinary row can (" + statusBox.Text + ")");

        // "Märgi kõik kasutatavad" leaves them, says why, and a tick on the row is refused
        Field<CheckBox>(window, "markAll").IsChecked = true;
        check(ordinary.Reviewed && !multi.Reviewed && !scales.Reviewed && statusBox.Text.Contains("2 vajab vaate valikut"),
            $"V7: \"Märgi kõik kasutatavad\" ticks the ordinary file only and the status line says that 2 files need a view choice ({statusBox.Text})");
        string refused = "";
        multi.Rejected += (_, message) => refused = message;
        multi.Reviewed = true;
        check(!multi.Reviewed && refused.Contains("Vali vaade") && statusBox.Text.Contains("Vali vaade"), "V7: ticking such a file by hand does nothing and says what to do: a tick does not stand in for the choice");
        multi.ScaleText = "3";
        check(multi.NeedsViewChoice && multi.Level == BatchRowLevel.Choose && !multi.Reviewed && multi.Status.StartsWith("Mõõtkava käsitsi") && multi.SizeText == "vali vaade" && !multi.Status.Contains("päris vali vaade"),
            "V7: a scale typed into the row of such a file does not settle the view: the row stays blue and still asks for the choice (" + multi.Status.Substring(0, Math.Min(90, multi.Status.Length)) + "…)");
        typeof(BatchDrawingRow).GetField("reviewed", Flags)!.SetValue(multi, true);
        var guard = Fails(() => ConfirmedParts(window));
        check(guard is InvalidOperationException && guard.Message.Contains("vali vaade") && guard.Message.Contains(Path.GetFileName(stack)),
            "V7: even if such a row were ticked, adding to the calculation and saving refuse it and name the file (" + guard?.Message + ")");
        typeof(BatchDrawingRow).GetField("reviewed", Flags)!.SetValue(multi, false);
        var good = ConfirmedParts(window);
        check(good.Count == 1 && good[0].Row == ordinary, "V7: only the ordinary file goes on to the calculation");

        // the button follows the selected file
        table.SelectedItem = ordinary;
        bool offForOrdinary = !pickView.IsEnabled;
        table.SelectedItem = multi;
        check(offForOrdinary && pickView.IsEnabled, "V7: \"Vali vaade…\" is enabled for a file with several views and not for an ordinary one");

        // the confirmation of the picker: view 2 of the same-scale stack
        window.ApplyViewChoice(multi, 1);
        var chosen = multi.Drawing!.Contours.Where(c => c.Selected).ToList();
        check(!multi.NeedsViewChoice && multi.Reviewed && multi.Level == BatchRowLevel.Ok && multi.SizeText == "150 × 45" && Near(multi.SourceHeight, 45, .01) && Near(multi.Scale, 1, 1e-6) && chosen.Count == 2,
            $"V7: choosing view 2 gives view 2's part and size: {multi.SizeText} mm, ×{multi.ScaleText}, {chosen.Count} contours, the row is green and ticked by that confirmation ({multi.Status})");
        check(viewRows.SequenceEqual(new[] { scales }) && viewPanel.Visibility == Visibility.Visible && Field<TextBlock>(window, "viewPanelTitle").Text.Contains("(1)")
              && statusBox.Text.Contains("vaade 2/3 valitud") && ReadLog().Contains("vaade 2/3 valitud") && Field<Button>(window, "pickView").IsEnabled,
            "V7: the file leaves the list of files that need a choice (one is left), the status line and app.log say which view was chosen");
        var accepted = ConfirmedParts(window);
        var part = accepted.Single(x => x.Row == multi).Parts.Single();
        check(accepted.Count == 2 && Near(part.WidthMm, 150, .01) && Near(part.HeightMm, 45, .01) && part.Outlines.Count == 2 && part.SourceMeta.TryGetValue("drawing_scale", out var applied) && Near(Convert.ToDouble(applied, CultureInfo.InvariantCulture), 1, 1e-6),
            $"V7: the part that goes to the calculation is view 2: {part.WidthMm:0.##} × {part.HeightMm:0.##} mm with its hole");
        check(JsonSerializer.Serialize(multi.Drawing.Stats).Contains("main_view_choice"), "V7: the saved statistics of the part carry the decision (main_view_choice)");

        // the scales of the other file: the choice changes the size and the scale; choosing again replaces the earlier choice
        window.ApplyViewChoice(scales, 0);
        check(scales.SizeText == "150 × 42" && Near(scales.Scale, 1, 1e-6) && scales.Reviewed && scales.Level == BatchRowLevel.Ok, $"V7: file 2, view 1 (the top one): {scales.SizeText} mm at ×{scales.ScaleText}");
        scales.RealWidthText = "100";
        check(!scales.Reviewed && Near(scales.Scale, 100.0 / 150, 1e-6), "V7: the operator's own width afterwards cancels the confirmation as before");
        window.ApplyViewChoice(scales, 1);
        check(scales.SizeText == "200 × 60" && Near(scales.Scale, 2, 1e-6) && scales.Reviewed && statusBox.Text.Contains("vaade 2/3 valitud"),
            $"V7: choosing view 2 of that file (drawn at 1:2) gives {scales.SizeText} mm at ×{scales.ScaleText}; the scale typed for the other view is gone, the new choice confirms the row");
        check(viewPanel.Visibility == Visibility.Collapsed && viewRows.Count == 0, "V7: when no file needs a choice any more the separate list disappears");

        // a view that does not exist, and a view that cannot be made into a part, leave the row as it was
        var intact = new BatchDrawingRow { FilePath = stack }; intact.Apply(Analyze(stack, Path.Combine(dir, "w-intact")));
        var missing = Fails(() => { intact.ChooseView(9); return null; });
        check(missing is ArgumentOutOfRangeException && intact.NeedsViewChoice && intact.Drawing!.ActiveView == 2 && Near(intact.SourceHeight, 50, .01),
            "V7: a view that does not exist is refused and the row stays as it was (still asking for the choice, the guess still selected)");
        PreparedContour Ring(int id, params (double X, double Y)[] points) => new() { Id = id, Parent = -1, Area = 100, Points = points.Select(p => new Point2D(p.X, p.Y)).ToList() };
        var hand = new PreparedDrawing();
        hand.Contours.Add(Ring(0, (0, 0), (100, 0), (100, 50), (0, 50)));
        hand.Contours.Add(Ring(1, (0, 100), (100, 200), (100, 100), (0, 200)));   // a bow tie: crosses itself, no part can be made of it
        hand.Contours[0].Selected = true;
        hand.ViewCandidates.Add(new ViewCandidate { Index = 0, ContourId = 0, SelectedIds = new[] { 0 }, DrawnWidth = 100, DrawnHeight = 50, Recommended = true });
        hand.ViewCandidates.Add(new ViewCandidate { Index = 1, ContourId = 1, SelectedIds = new[] { 1 }, DrawnWidth = 100, DrawnHeight = 100 });
        hand.ActiveView = 0;
        hand.Stats["main_view_warning"] = JsonSerializer.SerializeToElement("arvamus");
        var handRow = new BatchDrawingRow { FilePath = "hand.dwg" }; handRow.Apply(hand);
        string handBefore = handRow.Status;
        var unusable = Fails(() => { handRow.ChooseView(1); return null; });
        check(unusable is ArgumentException && handRow.NeedsViewChoice && !handRow.Reviewed && hand.ActiveView == 0 && hand.Contours[0].Selected && !hand.Contours[1].Selected
              && !hand.ViewChosenByOperator && hand.Stats.ContainsKey("main_view_warning") && !hand.Stats.ContainsKey("main_view_choice") && handRow.Status == handBefore,
            "V7: a view that cannot be made into a part (here a bow tie) is refused with the reason; the row, the selection and the statistics are as they were " + unusable?.Message);
        DwgFixtureCheck.Screenshot(window, "batch-view-choice.png", 1500, 800);
        window.Close();
    }

    /// <summary>2.7.27 viimistlus: the operator chooses a view that no dimension measures, in a drawing without a unit. The row then has no scale (real width 0, the scale cell is
    /// empty) and the log line and the status line of the choice used to print the empty cell: "mõõtkava ×, kontrollitud: ei". Now they say "mõõtkava teadmata".</summary>
    void UnknownScaleChoice(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        string path = Write(StackDoc(new[] { new View(150, 50, 1), new View(150, 45, 1, false), new View(150, 40, 1) }, "Unitless"), Path.Combine(dir, "v-unknown.dwg"));
        var window = new DrawingBatchPreparationWindow(new[] { path });
        ctx.Exercise(window);
        var rows = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(window, "rows");
        var statusBox = Field<TextBlock>(window, "status");
        RunOnWindowThread(window, "Analyze");
        var row = rows[0];
        int unmeasured = row.Drawing!.ViewCandidates.FindIndex(v => v.Dimensions == 0);
        check(row.NeedsViewChoice && row.Drawing.ViewCandidates.Count == 3 && unmeasured >= 0,
            $"V7b: a unitless stack of three views, one of them without dimensions, asks for the view choice ({row.Drawing.ViewCandidates.Count} candidates, unmeasured view {unmeasured + 1})");
        string before = ReadLog();
        window.ApplyViewChoice(row, unmeasured);
        string all = ReadLog(), added = all.Length >= before.Length ? all[before.Length..] : all;
        // 2.7.31 (Jüri 21.10, vastus 15): the unitless view without dimensions gets mm proposed (×1, the row is orange) - until 2.7.30 its scale was unknown ("mõõtkava teadmata", T12 keeps that case)
        check(!row.NeedsViewChoice && row.ScaleText == "1" && Near(row.RealWidth, 150) && row.ScaleWords == "mõõtkava ×1" && row.UnitProposed && row.Level == BatchRowLevel.Attention,
            $"V7b: the chosen view has no dimensions: mm is proposed, the row says \"{row.ScaleWords}\" and is orange ({row.Level})");
        string logLine = added.Split('\n').FirstOrDefault(l => l.Contains("v-unknown.dwg: vaade")) ?? "";
        check(logLine.Contains($"vaade {unmeasured + 1}/3 valitud") && logLine.Contains("mõõtkava ×1,") && !logLine.Contains("×,"),
            $"V7b: the log line of the choice says \"mõõtkava ×1\", never an empty \"mõõtkava ×,\" ({logLine.Trim()})");
        check(statusBox.Text.Contains($"vaade {unmeasured + 1}/3 valitud") && !statusBox.Text.Contains("×,"),
            $"V7b: and the status line names the choice ({statusBox.Text})");
        // a view with a measured scale keeps both lines as they were: "mõõtkava ×1" in the log, nothing about the scale in the status line
        int measured = row.Drawing.ViewCandidates.FindIndex(v => v.Dimensions == 3);
        before = ReadLog();
        window.ApplyViewChoice(row, measured);
        all = ReadLog(); added = all.Length >= before.Length ? all[before.Length..] : all;
        logLine = added.Split('\n').FirstOrDefault(l => l.Contains("v-unknown.dwg: vaade")) ?? "";
        check(row.ScaleText == "1" && row.ScaleWords == "mõõtkava ×1" && logLine.Contains("mõõtkava ×1,") && !logLine.Contains("teadmata") && !statusBox.Text.Contains("teadmata") && statusBox.Text.Contains($"vaade {measured + 1}/3 valitud"),
            $"V7b: a measured view prints its scale as before (\"{row.ScaleWords}\" in the log, nothing about the scale in the status line): {logLine.Trim()} | {statusBox.Text}");
        window.Close();
    }

    static Exception? Fails(Func<object?> action)
    {
        try { action(); return null; }
        catch (Exception ex) { return ex; }
    }

    static List<(BatchDrawingRow Row, List<Part> Parts)> ConfirmedParts(DrawingBatchPreparationWindow window)
    {
        try { return (List<(BatchDrawingRow Row, List<Part> Parts)>)typeof(DrawingBatchPreparationWindow).GetMethod("ConfirmedParts", Flags)!.Invoke(window, null)!; }
        catch (TargetInvocationException ex) { throw ex.InnerException!; }
    }

    // ── V8: the picker window ────────────────────────────────────────────────
    void Picker(SmokeContext ctx, string dir, string stack, string gap)
    {
        var check = ctx.Check;
        // review round 1, finding 1: the card of a view without dimensions says that ×1 is only assumed; the measured cards state their scale as before
        var gapDrawing = Analyze(gap, Path.Combine(dir, "w-picker-gap"));
        var gapPicker = new DrawingViewChoiceWindow(gapDrawing, "v-gap.dwg");
        ctx.Exercise(gapPicker); Layout(gapPicker);
        var gapCards = Field<ListBox>(gapPicker, "list").Items.OfType<ListBoxItem>().Select(i => string.Join(" ", Logical<TextBlock>((Border)i.Content).Select(t => t.Text))).ToList();
        check(gapCards[1].Contains("150 × 45 mm") && gapCards[1].Contains("eeldatud ×1") && gapCards[1].Contains("Mõõte: 0") && !gapCards[1].Contains("(×1)")
              && gapCards[0].Contains("(×1)") && !gapCards[0].Contains("eeldatud") && gapCards[2].Contains("(×1)") && !gapCards[2].Contains("eeldatud"),
            "V8: the card of the view without dimensions says \"eeldatud ×1\" (assumed), the measured cards say their scale (" + gapCards[1] + ")");
        // the reason after an assumed scale is long: it must wrap inside the card, not run out of it (it was cut off at the card's edge)
        var gapCard = (Border)Field<ListBox>(gapPicker, "list").Items.OfType<ListBoxItem>().ElementAt(1).Content;
        var assumedValue = Logical<TextBlock>(gapCard).Single(t => t.Text.Contains("eeldatud ×1"));
        var cardPoint = assumedValue.TranslatePoint(new System.Windows.Point(assumedValue.ActualWidth, 0), gapCard);
        check(assumedValue.TextWrapping == TextWrapping.Wrap && cardPoint.X <= gapCard.ActualWidth + .5 && assumedValue.ActualHeight > 20,
            $"V8: that long text wraps inside its card ({assumedValue.ActualWidth:0} px wide from the card's left edge to {cardPoint.X:0}, card {gapCard.ActualWidth:0} px, {assumedValue.ActualHeight:0} px high)");
        Field<ListBox>(gapPicker, "list").SelectedIndex = 1;
        DwgFixtureCheck.Screenshot(gapPicker, "view-picker-assumed.png", 1040, 660);
        gapPicker.Close();
        var drawing = Analyze(stack, Path.Combine(dir, "w-picker"));
        var window = new DrawingViewChoiceWindow(drawing, "v-stack.dwg");
        ctx.Exercise(window); Layout(window);
        var list = Field<ListBox>(window, "list"); var confirm = Field<Button>(window, "confirm"); var cancel = Field<Button>(window, "cancel");
        var info = Field<TextBlock>(window, "info"); var overview = Field<Canvas>(window, "overview");
        check(list.Items.Count == 3 && list.SelectedIndex == -1 && !confirm.IsEnabled && window.ChosenIndex == -1 && window.Title.Contains("v-stack.dwg"),
            "V8: the picker lists the three candidates, nothing is selected and the confirming button is off: the confirmation is the operator's act");
        var cards = list.Items.OfType<ListBoxItem>().Select(i => (Border)i.Content).ToList();
        check(cards.All(c => Logical<WpfPath>(c).Count() >= 2) && cards.Select(c => ((ViewCandidate)c.Tag).Index).SequenceEqual(new[] { 0, 1, 2 }),
            "V8: every candidate has a thumbnail with its outline and its hole");
        var texts = cards.Select(c => string.Join(" ", Logical<TextBlock>(c).Select(t => t.Text))).ToList();
        check(texts[1].Contains("Vaade") && texts[1].Contains("2") && texts[1].Contains("150 × 45") && texts[1].Contains("Mõõte:") && texts[1].Contains("3") && texts[1].Contains("Auke") && texts[1].Contains("×1")
              && texts[2].Contains("soovitus") && !texts[0].Contains("soovitus"),
            "V8: every card says the drawn size, the real size and scale, the dimensions and holes; the program's choice is marked \"soovitus\" (" + texts[1] + ")");
        check(overview.Children.OfType<WpfPath>().Count() == drawing.Contours.Count && overview.Children.OfType<TextBlock>().Count() == 3,
            $"V8: the sheet beside the list shows every contour and the three numbered views ({overview.Children.OfType<WpfPath>().Count()} outlines, {overview.Children.OfType<TextBlock>().Count()} numbers)");
        list.SelectedIndex = 1;
        Layout(window);
        check(confirm.IsEnabled && info.Text.Contains("Valitud vaade 2") && info.Text.Contains("150 × 45 mm")
              && overview.Children.OfType<WpfPath>().Count(p => p.Stroke == System.Windows.Media.Brushes.DarkGreen) == 2,
            $"V8: selecting view 2 enables the button, names the view and its size ({info.Text}) and draws exactly its two contours in green on the sheet");
        DwgFixtureCheck.Screenshot(window, "view-picker.png", 1040, 660);
        Click(confirm);
        check(window.ChosenIndex == 1, "V8: the confirming button hands over the index of view 2 (without a dialog: the window was never shown)");

        var cancelled = new DrawingViewChoiceWindow(drawing, "v-stack.dwg");
        ctx.Exercise(cancelled);
        Field<ListBox>(cancelled, "list").SelectedIndex = 2;
        Click(Field<Button>(cancelled, "cancel"));
        check(cancelled.ChosenIndex == -1, "V8: \"Tühista\" chooses nothing, even with a view selected");

        // a file whose view was chosen earlier opens on that choice
        DrawingContourSelection.ChooseView(drawing, 0);
        var again = new DrawingViewChoiceWindow(drawing, "v-stack.dwg");
        ctx.Exercise(again);
        check(Field<ListBox>(again, "list").SelectedIndex == 0 && Field<Button>(again, "confirm").IsEnabled, "V8: a file whose view has been chosen opens the picker on that view");
        window.Close(); cancelled.Close(); again.Close();
    }

    // ── V9: the single cleaner ───────────────────────────────────────────────
    void SingleCleaner(SmokeContext ctx, string dir, string mixed, string single)
    {
        var check = ctx.Check;
        var window = new DrawingPreparationWindow(mixed);
        ctx.Exercise(window);
        RunOnWindowThread(window, "Analyze", false);
        var viewPanel = Field<Panel>(window, "viewPanel"); var viewList = Field<ListBox>(window, "viewList"); var viewNotice = Field<TextBlock>(window, "viewNotice");
        var width = Field<TextBox>(window, "width"); var scale = Field<TextBox>(window, "scale"); var confirmed = Field<CheckBox>(window, "confirmed");
        var add = Field<Button>(window, "add"); var export = Field<Button>(window, "export"); var status = Field<TextBlock>(window, "status");
        var drawing = Field<PreparedDrawing>(window, "drawing");
        check(viewPanel.Visibility == Visibility.Visible && viewList.Items.Count == 3 && viewList.SelectedIndex == -1 && viewNotice.Text.Contains("mitu sarnast vaadet") && drawing.ViewChoiceOpen,
            $"V9: the single cleaner lists the same three candidates and asks for the choice ({viewNotice.Text})");
        // review round 1, finding 4: the list of views must not push the list of contours out of the left column (the window's default size is 1220 × 860)
        Layout(window, 1220, 860);
        var contourScroll = LogicalTreeHelper.GetParent(Field<StackPanel>(window, "list")) as ScrollViewer;
        check(contourScroll != null && contourScroll.ActualHeight >= 100 && viewList.ActualHeight >= 100 && viewList.ActualHeight <= 240,
            $"V9: at the default window size the list of contours keeps at least 100 px ({contourScroll?.ActualHeight:0} px) next to the list of views ({viewList.ActualHeight:0} px)");
        // integrator 2.7.27: at the window's minimum size (client area about MinWidth − 16 × MinHeight − 39) the list of views still shows one
        // whole card (it was about 22 px) and the contours keep two rows; whatever does not fit scrolls, nothing is cut off
        Layout(window, window.MinWidth - 16, window.MinHeight - 39);
        var firstCard = viewList.Items.Count > 0 ? viewList.Items[0] as FrameworkElement : null;
        double cardHeight = firstCard?.ActualHeight ?? 0;
        check(cardHeight > 30 && viewList.ActualHeight >= cardHeight + 2 && contourScroll != null && contourScroll.ActualHeight >= 44,
            $"V9: at the minimum window size the list of views shows one whole card ({viewList.ActualHeight:0} px for a {cardHeight:0} px card) and the contours keep {contourScroll?.ActualHeight:0} px");
        DwgFixtureCheck.Screenshot(window, "single-view-choice-min.png", window.MinWidth - 16, window.MinHeight - 39);
        Layout(window, 1220, 860);
        check(!confirmed.IsEnabled && !add.IsEnabled && !export.IsEnabled, "V9: until a view is chosen the confirmation, \"Lisa kalkulatsiooni\" and the DXF export are off");
        confirmed.IsChecked = true;
        window.GetType().GetMethod("Accept", Flags)!.Invoke(window, null);
        check(!add.IsEnabled && window.ResultParts.Count == 0 && status.Text.Contains("Vali vasakult loendist"),
            "V9: even a confirmation set by force does not let the unchosen drawing through (" + status.Text + ")");
        DwgFixtureCheck.Screenshot(window, "single-view-choice.png", 1300, 900);

        // view 3 of the list (the bottom one, 150 × 50), then view 2 (drawn at 1:2): the preview, the fields and the contours follow
        viewList.SelectedIndex = 2;
        var bottom = drawing.ViewCandidates[2];
        check(drawing.ActiveView == 2 && !drawing.ViewChoiceOpen && width.Text == "150" && scale.Text == "1" && drawing.Contours.Where(c => c.Selected).Select(c => c.Id).OrderBy(i => i).SequenceEqual(bottom.SelectedIds.OrderBy(i => i))
              && confirmed.IsEnabled && !add.IsEnabled && viewNotice.Text.Contains("3/3"),
            $"V9: choosing view 3 selects its contours, the width is {width.Text} mm at ×{scale.Text}, the confirmation is available again ({viewNotice.Text})");
        check(Field<Canvas>(window, "canvas").Children.OfType<WpfPath>().Count(p => p.Stroke == System.Windows.Media.Brushes.DarkGreen) == 2 && status.Text.Contains("Vaade valitud"),
            "V9: the preview draws the two contours of the chosen view in green and the status line carries the decision");
        check(status.Text.Contains("valis operaator") && !status.Text.Contains("Põhivaateks valiti") && !status.Text.Contains("suurim"),
            "V9: the status line says that the operator chose the view, not that the program took the largest (" + status.Text.Substring(0, Math.Min(120, status.Text.Length)) + "…)");
        confirmed.IsChecked = true;
        check(add.IsEnabled && export.IsEnabled, "V9: after the choice and the confirmation the file can be added");
        viewList.SelectedIndex = 1;
        check(drawing.ActiveView == 1 && width.Text == "200" && scale.Text == "2" && confirmed.IsChecked == false && !add.IsEnabled && drawing.Contours.Count(c => c.Selected) == 2
              && Field<TextBlock>(window, "size").Text.Contains("200"),
            $"V9: switching to view 2 (drawn at 1:2) puts the size and scale of that view in the fields: {width.Text} mm at ×{scale.Text}; the confirmation of the other view is cancelled");
        confirmed.IsChecked = true;
        var parts = (List<Part>)window.GetType().GetMethod("MakeParts", Flags)!.Invoke(window, null)!;
        check(parts.Count == 1 && Near(parts[0].WidthMm, 200, .05) && Near(parts[0].HeightMm, 60, .05) && parts[0].Outlines.Count == 2,
            $"V9: the part made from view 2 is {parts[0].WidthMm:0.##} × {parts[0].HeightMm:0.##} mm with its hole");
        viewList.SelectedIndex = 0;
        check(width.Text == "150" && scale.Text == "1" && Near(Selected(drawing).Height, 42, .01), "V9: and back to view 1 (the top one): 150 mm at ×1, 42 mm high");
        DwgFixtureCheck.Screenshot(window, "single-view-chosen.png", 1300, 900);

        // editing the contours by hand does not choose a view; after a choice it leaves the list with no view selected
        var manual = new DrawingPreparationWindow(mixed);
        ctx.Exercise(manual);
        RunOnWindowThread(manual, "Analyze", false);
        var manualDrawing = Field<PreparedDrawing>(manual, "drawing");
        manual.GetType().GetMethod("SelectAll", Flags)!.Invoke(manual, new object[] { false });
        check(manualDrawing.ViewChoiceOpen && !Field<CheckBox>(manual, "confirmed").IsEnabled && !Field<Button>(manual, "add").IsEnabled && Field<TextBlock>(manual, "viewNotice").Text.Contains("mitu sarnast vaadet"),
            "V9: taking the contours off by hand does not settle the view: the choice stays open and nothing can be added");
        Field<ListBox>(manual, "viewList").SelectedIndex = 0;
        manual.GetType().GetMethod("SelectAll", Flags)!.Invoke(manual, new object[] { true });
        check(!manualDrawing.ViewChoiceOpen && manualDrawing.ActiveView == -1 && Field<ListBox>(manual, "viewList").SelectedIndex == -1 && Field<TextBlock>(manual, "viewNotice").Text.Contains("käsitsi") && Field<CheckBox>(manual, "confirmed").IsEnabled,
            "V9: after a view was chosen, hand-picking the contours leaves no view selected in the list and the notice says the contours were chosen by hand");

        // opened from the batch cleaner on a view that was chosen there
        int topId = Analyze(mixed, Path.Combine(dir, "w-initial")).ViewCandidates[0].ContourId;
        var opened = new DrawingPreparationWindow(mixed, topId);
        ctx.Exercise(opened);
        RunOnWindowThread(opened, "Analyze", false);
        var openedDrawing = Field<PreparedDrawing>(opened, "drawing");
        check(openedDrawing.ViewChosenByOperator && openedDrawing.ActiveView == 0 && Field<ListBox>(opened, "viewList").SelectedIndex == 0 && Field<TextBox>(opened, "width").Text == "150"
              && !openedDrawing.ViewChoiceOpen && Field<CheckBox>(opened, "confirmed").IsEnabled,
            "V9: \"Vaata / paranda valitut\" opens the single cleaner on the view that was chosen in the batch cleaner");

        // regression: one clear main view - no list, nothing to choose
        var plain = new DrawingPreparationWindow(single);
        ctx.Exercise(plain);
        RunOnWindowThread(plain, "Analyze", false);
        var plainConfirmed = Field<CheckBox>(plain, "confirmed");
        check(Field<Panel>(plain, "viewPanel").Visibility == Visibility.Collapsed && plainConfirmed.IsEnabled && Field<TextBox>(plain, "width").Text == "150",
            "V9: a drawing with one clear main view shows no view list and needs no choice");
        plainConfirmed.IsChecked = true;
        check(Field<Button>(plain, "add").IsEnabled, "V9: ...and can be confirmed and added at once, as before");
        window.Close(); manual.Close(); opened.Close(); plain.Close();
    }

    // ── V10: English texts ───────────────────────────────────────────────────
    void Translations(SmokeContext ctx, string dir, string stack, string gap)
    {
        var check = ctx.Check;
        // the real size of a card is composed when the window is made, in the language of the settings (as in the running application)
        var gapDrawing = Analyze(gap, Path.Combine(dir, "w-en-gap"));
        string language = SharedState.Settings.Language;
        DrawingViewChoiceWindow gapPicker;
        SharedState.Settings.Language = "en";
        try { gapPicker = new DrawingViewChoiceWindow(gapDrawing, "v-gap.dwg"); ctx.Exercise(gapPicker); Layout(gapPicker); UiLanguage.Apply((DependencyObject)gapPicker.Content, "en"); }
        finally { SharedState.Settings.Language = language; }
        var gapTexts = Logical<TextBlock>(gapPicker).Select(t => t.Text).ToList();
        check(gapTexts.Any(t => t.Contains("assumed ×1, the view has no dimensions")) && !gapTexts.Any(t => t.Contains("eeldatud")),
            "V10: the card of a view without dimensions is English too (" + string.Join(" | ", gapTexts.Where(t => t.Contains("mm")).Take(4)) + ")");
        gapPicker.Close();
        var drawing = Analyze(stack, Path.Combine(dir, "w-en"));
        var picker = new DrawingViewChoiceWindow(drawing, "v-stack.dwg");
        ctx.Exercise(picker); Layout(picker);
        UiLanguage.Apply((DependencyObject)picker.Content, "en");   // what the running application does when a window is loaded, on the laid-out content
        var texts = Logical<TextBlock>(picker).Select(t => t.Text).ToList();
        check(Field<Button>(picker, "confirm").Content as string == "Confirm this view" && Field<Button>(picker, "cancel").Content as string == "Cancel" && texts.Contains("Choose the view to cut")
              && texts.Any(t => t.StartsWith("The drawing has several similar dimensioned views")) && texts.Contains("View") && texts.Contains("Real size:") && texts.Contains("Drawn:") && texts.Contains("Holes:") && texts.Contains("suggested"),
            "V10: the picker's static texts are English on the English interface (" + string.Join(" | ", texts.Where(t => t.Length > 0).Take(8)) + ")");

        var batch = new DrawingBatchPreparationWindow();
        ctx.Exercise(batch); Layout(batch);
        UiLanguage.Apply((DependencyObject)batch.Content, "en");
        check(Field<Button>(batch, "pickView").Content as string == "Choose view…" && Field<TextBlock>(batch, "viewPanelTitle").Text == "Needs a view choice"
              && Logical<TextBlock>(batch).Any(t => t.Text.StartsWith("The drawing has several similar dimensioned views. \"Tick all usable\"")) && Logical<TextBlock>(batch).Any(t => t.Text.Contains("a separate list")),
            "V10: the batch cleaner's button, list title and hints are English");
        var single = new DrawingPreparationWindow(Path.Combine(dir, "v-mixed.dwg"));
        ctx.Exercise(single);
        RunOnWindowThread(single, "Analyze", false);
        Layout(single);
        UiLanguage.Apply((DependencyObject)single.Content, "en");
        var singleTexts = Logical<TextBlock>(Field<Panel>(single, "viewPanel")).Select(t => t.Text).ToList();
        check(singleTexts.Contains("Views") && singleTexts.Contains("Real size:") && singleTexts.Any(t => t.StartsWith("The drawing has several similar views: choose the view to cut")),
            "V10: the single cleaner's view list is English (" + string.Join(" | ", singleTexts.Take(6)) + ")");
        picker.Close(); batch.Close(); single.Close();
    }
}
