using System.IO;
using ACadSharp;
using ACadSharp.IO;
using FinestSteelCalculator.App.Wpf.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.27 (rühm dwg), Jüri 08.10: a drawing with several similar dimensioned views "comes out separately" and the operator chooses the view. Synthetic
/// DWGs only (ACadSharp + DwgWriter): a stack of three views of one part, the same with a view that carries no dimension, a stack at different scales, and a
/// drawing with one clear main view for the regression.
/// DrawingPrep: only the service-level part (V1-V6, <c>DrawingContourSelection.ChooseView</c> and the analysis), without the windows (batch cleaner, picker,
/// single cleaner, English texts) and without the row model of the batch window; what was left out and why: ../../SOURCE.md.
/// </summary>
sealed class DwgViewChoiceChecks : ICleanerSection
{
    public string Title => "DWG cleaner 2727 view choice: several similar views are listed separately and chosen at the service level";

    public void Run(SmokeContext ctx)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-dwg2727-views-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var check = ctx.Check;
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
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    // ── fixtures and helpers ─────────────────────────────────────────────────
    internal sealed record View(double RealW, double RealH, double K, bool Dimensioned = true);

    static CadDocument Doc(Action<CadDocument> build)
    {
        var doc = NewDoc("Millimeters");
        build(doc);
        return doc;
    }

    /// <summary>Views one above the other (the first of <paramref name="bottomToTop"/> lowest) on an A3 sheet with a title block. A dimensioned view has its
    /// rectangle, a hole and three dimensions at the scale 1:K; the others rectangle and hole only.</summary>
    internal static CadDocument StackDoc(View[] bottomToTop, string units = "Millimeters")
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
        // DrawingPrep: the service half of the original third V2b check (the row's yellow, unticked state is left out with the row model: ../../SOURCE.md)
        var chosenGap = Analyze(gap, Path.Combine(dir, "w-gap-choice"));
        DrawingContourSelection.ChooseView(chosenGap, 1);
        string gapChoice = chosenGap.Stats["main_view_choice"].GetString() ?? "";
        check(!chosenGap.ViewChoiceOpen && chosenGap.ViewChosenByOperator && Near(Selected(chosenGap).Width, 150, .01) && Near(Selected(chosenGap).Height, 45, .01)
              && gapChoice.Contains("mõõtkava ×1 on eeldatud") && gapChoice.Contains("vaade 2/3"),   // the sentence of the ScaleAssumed branch; SizeText alone also starts with "eeldatud"
            $"V2b: choosing that view gives its 150 × 45 geometry and the decision says the scale is assumed ({gapChoice})");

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

        // different scales: the scale follows the view
        var m = Analyze(mixed, Path.Combine(dir, "w-choose-mixed"));
        DrawingContourSelection.ChooseView(m, 0);
        double topScale = m.Scale?.EffectiveScale ?? 0;
        DrawingContourSelection.ChooseView(m, 1);
        double middleScale = m.Scale?.EffectiveScale ?? 0;
        check(Near(topScale, 1, 1e-3) && Near(middleScale, 2, 1e-3),
            $"V6: the scale follows the chosen view: view 1 ×{topScale:0.##}, view 2 ×{middleScale:0.##}");
    }
}
