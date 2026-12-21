using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.27 (ülevaatuse parandus): the pure checks of the scale evidence of drawings. Until now the reading of dimension texts, of the evidence of an ASCII DXF
/// (<see cref="DxfDimensionScaleService.Collect"/>) and the placement of a dimension on a view (<see cref="DimensionEvidence.Within"/>) were exercised only by the
/// WPF section of Ui.Smoke, where a failure hides among the checks of that suite that are red anyway. Everything here is plain text and numbers: no CAD library, no window.
/// </summary>
static class DimensionEvidenceChecks
{
    private static bool Near(double a, double b, double tolerance = 1e-9) => Math.Abs(a - b) <= tolerance;

    public static void Run(Action<bool, string> check, string workDir)
    {
        Directory.CreateDirectory(workDir);
        Texts(check);
        Evidence(check);
        Placement(check);
        Collect(check, workDir);
    }

    // ── which dimension texts are evidence ───────────────────────────────────
    private static void Texts(Action<bool, string> check)
    {
        var plain = new[] { "", "<>", "(<>)", "<>(4x)", "%%c<>", "R<>", " <> ", "Ø<>", null };
        check(plain.All(t => DimensionText.Classify(t, out _) == DimensionText.Kind.Plain), "dimension text: empty, \"<>\" and its decorations (brackets, diameter or radius sign, a count) mean the dimension shows what it measures");
        bool numbers = DimensionText.Classify("100", out double a) == DimensionText.Kind.Number && a == 100
            && DimensionText.Classify("100,5 mm", out double b) == DimensionText.Kind.Number && Near(b, 100.5)
            && DimensionText.Classify("12.5 MM", out double c) == DimensionText.Kind.Number && Near(c, 12.5);
        check(numbers, "dimension text: a typed number (\"100\", \"100,5 mm\", \"12.5 MM\") is a claim about the real size, read the same on every locale");
        var others = new[] { "1500 max.", "TRUE <>", "100 +/- 1", "Ø20", "M8", "2x45°", "0", "0 mm" };
        check(others.All(t => DimensionText.Classify(t, out _) == DimensionText.Kind.Other), "dimension text: \"1500 max.\", a prefix, a tolerance, a thread, a chamfer and zero are no scale evidence");

        check(DimensionText.FirstNumber("\\fGDT;100\\P+0.1\\P-0.2") == 100 && DimensionText.FirstNumber("{\\H2.5x;2000}") == 2000 && DimensionText.FirstNumber("12,5 mm") == 12.5
              && DimensionText.FirstNumber("-30") == 30 && DimensionText.FirstNumber("abc") == null && DimensionText.FirstNumber(null) == null && DimensionText.FirstNumber("") == null,
            "displayed number: the first number of the display text; formatting codes and the rows of a tolerance stack are ignored, a comma is a decimal point, no number gives none");
        check(DimensionText.Clean("\\fGDT;100\\P+0.1") == "100 | +0.1" && DimensionText.Clean("{\\H2.5x;2000}") == "2000" && DimensionText.Clean(null) == "",
            "display text: formatting codes are removed, a paragraph break becomes \" | \"");

        check(DimensionText.MassNote("Mass: 12,5 kg") == 12.5 && DimensionText.MassNote("Kaal: 4.99 kg") == 4.99 && DimensionText.MassNote("weight = 3 kg") == 3
              && DimensionText.MassNote("Mass: 0 kg") == null && DimensionText.MassNote("Mass: 20") == null && DimensionText.MassNote("Material: S355") == null && DimensionText.MassNote(null) == null,
            "mass note: \"Mass/Kaal/Weight: x kg\" with a decimal point or comma; zero, no unit and other notes give none");
        check(DimensionText.CombineMass(new[] { 7.5, 7.5000001 }) == 7.5 && DimensionText.CombineMass(new[] { 1.0, 2.0 }) == null && DimensionText.CombineMass(Array.Empty<double>()) == null,
            "mass notes: the same value twice is one value, two different notes or none give none");
    }

    // ── the evidence of one dimension ────────────────────────────────────────
    private static void Evidence(Action<bool, string> check)
    {
        var shown = DimensionText.Evidence("linear", "", new[] { "600" }, 100, 6, 0, 0, 100, 0);
        check(shown != null && shown.HasDisplay && Near(shown.Ratio, 6) && Near(shown.Lfac, 6) && !shown.Override,
            "evidence: 600 displayed on 100 of geometry is ×6 and carries the style factor 6");
        var styleOnly = DimensionText.Evidence("linear", "<>", new List<string?>(), 100, 6, 0, 0, 100, 0);
        check(styleOnly != null && !styleOnly.HasDisplay && Near(styleOnly.Ratio, 6), "evidence: no display text, only the style: the ratio is the style factor and the dimension says so (HasDisplay false)");
        check(DimensionText.Evidence("linear", "", new List<string?>(), 100, double.NaN, 0, 0, 100, 0) == null, "evidence: neither display text nor a style factor says nothing");
        check(DimensionText.Evidence("linear", "1500 max.", new[] { "100" }, 100, 1, 0, 0, 100, 0) == null, "evidence: an overridden text that is not a number is left out even when the style is known");
        check(DimensionText.Evidence("linear", "", new[] { "100" }, 0, 1, 0, 0, 0, 0) == null, "evidence: a dimension without length measures nothing");
        var typed = DimensionText.Evidence("linear", "100 mm", new[] { "1" }, 10, 1, 0, 0, 10, 0);
        check(typed != null && typed.Override && Near(typed.Shown, 100) && Near(typed.Ratio, 10), "evidence: a typed real size wins over the display text (\"100 mm\" on 10 units is ×10, marked as an override)");
        var firstNumberOfBlock = DimensionText.Evidence("linear", "", new[] { null, "abc", "300 | +0.1" }, 50, 6, 0, 0, 50, 0);
        check(firstNumberOfBlock != null && Near(firstNumberOfBlock.Shown, 300), "evidence: the first display text that holds a number is the displayed value");
    }

    // ── on which view a dimension sits ───────────────────────────────────────
    private static void Placement(Action<bool, string> check)
    {
        var linear = new DimensionEvidence("linear", 100, 100, 1, 0, 0, 100, 0, false);
        check(linear.Within((x, y) => x >= -1 && x <= 101 && y >= -1 && y <= 1) && !linear.Within((x, y) => x <= 50), "placement: a linear dimension sits on a region when both anchor points do");
        // an ordinate dimension measures from a datum that can lie anywhere (another view, outside the part): only the measured feature (B) has to be on the region
        var ordinate = new DimensionEvidence("ordinate", 200, 200, 1, -500, 900, 20, 30, false);
        bool OnPart(double x, double y) => x >= 0 && x <= 50 && y >= 0 && y <= 50;
        check(ordinate.Within(OnPart) && !new DimensionEvidence("linear", 200, 200, 1, -500, 900, 20, 30, false).Within(OnPart),
            "placement: an ordinate dimension sits on a region by its feature point alone; the same anchors as a linear dimension do not");
        check(Near(linear.Ratio, 1) && !new DimensionEvidence("linear", double.NaN, 100, 6, 0, 0, 100, 0, false).HasDisplay && Near(new DimensionEvidence("linear", double.NaN, 100, 6, 0, 0, 100, 0, false).Ratio, 6),
            "placement: the ratio of a dimension is displayed ÷ measured, the style factor when nothing is displayed");
    }

    // ── an ASCII DXF written by hand: styles (group 144), display blocks (*D…), texts, mass note ──
    private static string G(int code, string value) => code + "\n" + value + "\n";
    private static string Rec(string type, params (int Code, string Value)[] fields) => G(0, type) + string.Concat(fields.Select(f => G(f.Code, f.Value)));

    private static void Collect(Action<bool, string> check, string workDir)
    {
        string dxf = G(0, "SECTION") + G(2, "HEADER") + G(9, "$MEASUREMENT") + G(70, "1") + G(0, "ENDSEC")
            + G(0, "SECTION") + G(2, "TABLES") + G(0, "TABLE") + G(2, "DIMSTYLE")
            + Rec("DIMSTYLE", (2, "S6"), (144, "6")) + Rec("DIMSTYLE", (2, "S1"), (144, "1")) + G(0, "ENDTAB") + G(0, "ENDSEC")
            + G(0, "SECTION") + G(2, "BLOCKS")
            + Rec("BLOCK", (2, "*D1")) + Rec("MTEXT", (10, "50"), (20, "-6"), (1, "600")) + G(0, "ENDBLK")
            + Rec("BLOCK", (2, "*D2")) + Rec("MTEXT", (10, "5"), (20, "25"), (3, "\\fGDT;300\\P"), (1, "+0.1")) + G(0, "ENDBLK")
            + Rec("BLOCK", (2, "STAMP")) + Rec("TEXT", (10, "0"), (20, "0"), (1, "Mass: 7,5 kg")) + G(0, "ENDBLK")
            + G(0, "ENDSEC")
            + G(0, "SECTION") + G(2, "ENTITIES")
            // ×6 from the display block (600 on 100) and DIMLFAC 6
            + Rec("DIMENSION", (2, "*D1"), (3, "S6"), (70, "0"), (13, "0"), (23, "0"), (14, "100"), (24, "0"), (50, "0"), (1, ""))
            // aligned, display block "300" on a length of 50: ×6
            + Rec("DIMENSION", (2, "*D2"), (3, "S6"), (70, "1"), (13, "0"), (23, "0"), (14, "0"), (24, "50"), (1, "<>"))
            // no display block: only the style (×1)
            + Rec("DIMENSION", (3, "S1"), (70, "0"), (13, "0"), (23, "0"), (14, "40"), (24, "0"))
            // a style that is not in the file: the display is there, the style factor is not
            + Rec("DIMENSION", (2, "*D1"), (3, "NOSUCH"), (70, "0"), (13, "0"), (23, "0"), (14, "100"), (24, "0"))
            // ordinate (X datum: type 6 + 64): origin (0,0), feature (200,30), geometry 200; style only
            + Rec("DIMENSION", (3, "S6"), (70, "70"), (10, "0"), (20, "0"), (13, "200"), (23, "30"))
            // an overridden text that is no number: counted as a dimension, no evidence
            + Rec("DIMENSION", (2, "*D1"), (3, "S6"), (70, "0"), (13, "0"), (23, "0"), (14, "100"), (24, "0"), (1, "1500 max."))
            // angular: counted, no evidence
            + Rec("DIMENSION", (3, "S6"), (70, "2"), (13, "0"), (23, "0"), (14, "100"), (24, "0"))
            // paper space and another layout: not model space dimensions
            + Rec("DIMENSION", (2, "*D1"), (3, "S6"), (67, "1"), (70, "0"), (13, "0"), (23, "0"), (14, "100"), (24, "0"))
            + Rec("DIMENSION", (2, "*D1"), (3, "S6"), (70, "0"), (410, "Layout1"), (13, "0"), (23, "0"), (14, "100"), (24, "0"))
            // texts: a text, a text with the mass note, an insert of a block that holds text; the insert of a display block and a text of paper space are no anchors
            + Rec("TEXT", (10, "150"), (20, "-30"), (1, "Title"))
            + Rec("MTEXT", (10, "160"), (20, "-30"), (1, "Mass: 7,5 kg"))
            + Rec("INSERT", (2, "STAMP"), (10, "170"), (20, "-30"))
            + Rec("INSERT", (2, "*D1"), (10, "0"), (20, "0"))
            + Rec("TEXT", (67, "1"), (10, "5000"), (20, "5000"), (1, "Paper"))
            + G(0, "ENDSEC") + G(0, "EOF");
        string path = Path.Combine(workDir, "evidence.dxf");
        File.WriteAllText(path, dxf);
        var hints = DxfDimensionScaleService.Collect(path);
        check(hints != null && hints.Source == "dxf" && hints.MetricUnits == true, "DXF evidence: an ASCII DXF is read; $MEASUREMENT 1 is metric");
        if (hints == null) return;
        check(hints.DimensionCount == 7, $"DXF evidence: the model space holds 7 dimensions (paper space and the other layout are left out): {hints.DimensionCount}");
        check(hints.Dimensions.Count == 5, $"DXF evidence: 5 of them are evidence (the overridden text and the angular dimension are not): {hints.Dimensions.Count}");
        var d1 = hints.Dimensions[0];
        check(d1.Kind == "linear" && Near(d1.Shown, 600) && Near(d1.Geometry, 100) && Near(d1.Lfac, 6) && Near(d1.Ratio, 6) && d1.HasDisplay && !d1.Override,
            "DXF evidence: a linear dimension: displayed 600 from its *D block on 100, DIMLFAC 6 from the style (group 144), ratio 6");
        var d2 = hints.Dimensions[1];
        check(d2.Kind == "aligned" && Near(d2.Shown, 300) && Near(d2.Geometry, 50) && Near(d2.Ratio, 6), "DXF evidence: an aligned dimension: displayed 300 (the first number of the block text, its tolerance row ignored) on 50, ratio 6");
        var d3 = hints.Dimensions[2];
        check(!d3.HasDisplay && Near(d3.Lfac, 1) && Near(d3.Ratio, 1), "DXF evidence: a dimension without a display block has only its style factor");
        var d4 = hints.Dimensions[3];
        check(d4.HasDisplay && double.IsNaN(d4.Lfac) && Near(d4.Ratio, 6), "DXF evidence: a style that is not in the file leaves the factor unknown, the displayed value still counts");
        var d5 = hints.Dimensions[4];
        check(d5.Kind == "ordinate" && Near(d5.Geometry, 200) && Near(d5.Bx, 200) && Near(d5.Ax, 0) && Near(d5.Lfac, 6), "DXF evidence: an ordinate dimension: the X datum gives geometry 200 (feature 200, origin 0)");
        check(hints.TextAnchors.Count == 3 && hints.TextAnchors.Any(p => Near(p.X, 150) && Near(p.Y, -30)) && hints.TextAnchors.Any(p => Near(p.X, 170) && Near(p.Y, -30)) && !hints.TextAnchors.Any(p => p.X > 1000),
            $"DXF evidence: three text anchors (a text, an mtext, an insert of a block that holds text); the display block insert and the paper space text are none ({hints.TextAnchors.Count})");
        check(hints.MassKg == 7.5, "DXF evidence: the mass note of the mtext and of the block text agree: 7.5 kg");

        // what is not an ASCII DXF, a missing file and a cancelled read
        string garbage = Path.Combine(workDir, "garbage.dxf");
        File.WriteAllText(garbage, "not a dxf\nat all\n");
        check(DxfDimensionScaleService.Collect(garbage) == null && DxfDimensionScaleService.Collect(Path.Combine(workDir, "missing.dxf")) == null,
            "DXF evidence: a file that is not an ASCII DXF or does not exist gives none (the caller keeps the older analysis)");
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        bool cancelled = false;
        try { DxfDimensionScaleService.Collect(path, cancel.Token); } catch (OperationCanceledException) { cancelled = true; }
        check(cancelled, "DXF evidence: a cancelled read stops with OperationCanceledException");
    }
}
