using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Threading;
using ACadSharp;
using ACadSharp.IO;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.27 (rühm dwg), Jüri 07.10 kaebus „kõik Puhastamata joonised”: R13/R14 DWG teisendus (ENTITIES ei tohi jääda tühjaks), mõõtkava tõendid mõõtude
/// ekraaniplokist ja DIMLFAC-ist, kirjanurk ei ole detail, lõikuvad leheraami kontuurid ei blokeeri, rikutud DWG annab arusaadava vea, hulgipuhastaja
/// tabel näitab mõõtkava ja vea. Ainult sünteetilised failid (ACadSharp + DwgWriter); kliendi jooniseid ei kasutata.
/// </summary>
sealed class DwgScaleSmoke : ISmokeSection
{
    public string Title => "DWG cleaner 2727: R14 conversion, scale evidence, title block, crossing contours, damaged files, batch table";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-dwg2727-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            ConversionAndEmptyGuards(check, dir);
            ConversionRepairs(check, dir);
            ScaleEvidence(check, dir);
            ViewSelection(check, dir);
            CrossingContours(check, dir);
            StyleNotices(check);
            MassCheck(check, dir);
            DamagedFiles(check, dir);
            DamagedReasons(check, dir);
            BatchTable(ctx, dir);
            BatchStop(ctx, dir);
            LockedDxfFiles(ctx, dir);
            SingleCleaner(ctx, dir);
            FolderOfDrawings(check, dir);
            FolderCheckIsStrict(check, dir);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    // ── helpers ──────────────────────────────────────────────────────────────
    static PreparedDrawing Analyze(string path, string work)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None)).GetAwaiter().GetResult();
    }

    static Exception? Fails(Func<object?> action)
    {
        try { action(); return null; }
        catch (AggregateException ex) { return ex.GetBaseException(); }
        catch (Exception ex) { return ex; }
    }

    static (double Width, double Height) Selected(PreparedDrawing d)
    {
        var points = d.Contours.Where(c => c.Selected).SelectMany(c => c.Points).ToList();
        return points.Count == 0 ? (0, 0) : (points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
    }

    static DwgConversion ConvertDwg(string path, string work)
        => Task.Run(() => DwgConversionService.ConvertAsync(path, work, CancellationToken.None)).GetAwaiter().GetResult();

    /// <summary>The whole app.log of the suite so far; what a step added is the part after the length read before it.</summary>
    static string ReadLog()
    {
        try { using var stream = new FileStream(AppLogger.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var reader = new StreamReader(stream); return reader.ReadToEnd(); }
        catch (IOException) { return ""; }
    }

    static string State(PreparedDrawing d) => d.Stats.TryGetValue("dimension_scale_state", out var s) ? s.GetString() ?? "" : "";
    static double? ScaleOf(PreparedDrawing d) => d.Stats.TryGetValue("dimension_scale", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : null;
    static bool Near(double a, double b, double tolerance = 1e-3) => Math.Abs(a - b) <= tolerance;

    /// <summary>Detail 100 × 50 mm vaates 1:k koos lehe ja kirjanurgaga (A3, 5 teksti); tagastab DWG tee.</summary>
    static string PartDrawing(string dir, string name, double k, Action<CadDocument>? extra = null, string insUnits = "Millimeters", string? massNote = null, bool r14 = false, bool title = true)
    {
        var doc = NewDoc(insUnits);
        PartView(doc, k, 100, 50);
        if (title) SheetWithTitleBlock(doc, 1, massNote: massNote);
        extra?.Invoke(doc);
        if (r14) UseR14ModelSpaceName(doc, alsoPaperSpace: true);
        return Write(doc, Path.Combine(dir, name + ".dwg"));
    }

    // ── T1, T2: R13/R14 model space name, empty guards ───────────────────────
    void ConversionAndEmptyGuards(Action<bool, string> check, string dir)
    {
        string standard = PartDrawing(dir, "t1-standard", 1);
        string r14 = PartDrawing(dir, "t1-r14", 1, r14: true);
        check(DwgReader.Read(r14).ModelSpace.Name == "*MODEL_SPACE" && DwgReader.Read(standard).ModelSpace.Name == "*Model_Space",
            "T1 fixture: the R14 DWG carries the model space block name *MODEL_SPACE, the normal one *Model_Space");
        var countEntities = typeof(DwgConversionService).GetMethod("CountEntities", BindingFlags.Static | BindingFlags.NonPublic);
        var viaStandard = Analyze(standard, Path.Combine(dir, "w-t1-standard"));
        var failure = Fails(() => Analyze(r14, Path.Combine(dir, "w-t1-r14")));
        check(failure == null && Analyze(r14, Path.Combine(dir, "w-t1-r14b")) is { } d1 && Near(Selected(d1).Width, 100, .01) && Near(Selected(d1).Height, 50, .01),
            "T1: an R13/R14 style DWG (model space block *MODEL_SPACE) reaches its contours: the part is 100 × 50 mm" + (failure == null ? "" : " – " + failure.Message));
        var parts = DrawingContours.MakeParts(viaStandard.Contours.Where(c => c.Selected).Select(c => c.Points), 100, "t1");
        check(parts.Count == 1 && parts[0].Outlines.Count == 2, "T1: the part keeps its hole (1 part, 2 outlines)");
        if (countEntities != null)
        {
            var conversion = Task.Run(() => DwgConversionService.ConvertAsync(r14, Path.Combine(dir, "w-t1-conv"), CancellationToken.None)).GetAwaiter().GetResult();
            int written = (int)countEntities.Invoke(null, new object?[] { conversion.DxfPath, CancellationToken.None })!;
            check(written >= 8, $"T1: ENTITIES of the converted DXF holds the model space entities ({written} records, was 1, a viewport only, before the fix)");
        }
        else check(false, "T1: DwgConversionService.CountEntities exists");

        // an R14 drawing also keeps a second set of views in paper space (*PAPER_SPACE): they must not leak into ENTITIES with the model space
        string withPaper = PartDrawing(dir, "t1-paper", 1, d => { PaperRect(d, 5000, 5000, 77, 33); d.PaperSpace.Entities.Add(new ACadSharp.Entities.Circle { Center = P(10, 10), Radius = 3 }); }, r14: true);
        var paperDoc = DwgReader.Read(withPaper);
        var viaPaper = Analyze(withPaper, Path.Combine(dir, "w-t1-paper"));
        check(viaPaper.Contours.Count == 3 && Near(Selected(viaPaper).Width, 100, .01) && !viaPaper.Contours.Any(c => Near(c.Points.Max(p => p.X) - c.Points.Min(p => p.X), 77, .01)),
            $"T1: the paper space of an R14 drawing (here {paperDoc.PaperSpace.Entities.Count} entities, one of them a 77 × 33 rectangle) stays out of the cut contours ({viaPaper.Contours.Count} contours: title block, part, hole; the frame is taken off)");

        // T2: nothing to convert must say so; a DXF whose ENTITIES is empty is counted as empty
        var empty = Write(NewDoc(), Path.Combine(dir, "t2-empty.dwg"));
        var emptyFailure = Fails(() => Analyze(empty, Path.Combine(dir, "w-t2")));
        check(emptyFailure is InvalidDataException && !emptyFailure.Message.Contains("Fail on tühi") && emptyFailure.Message.Contains("DWG"),
            "T2: a DWG without model space geometry is refused with a DWG message, not with \"Fail on tühi\" (" + emptyFailure?.Message + ")");
        string emptyDxf = AsciiDxf(Path.Combine(dir, "t2-empty.dxf")), threeLines = AsciiDxf(Path.Combine(dir, "t2-lines.dxf"), (0, 0, 10, 0), (10, 0, 10, 5), (10, 5, 0, 0));
        check(countEntities != null && (int)countEntities.Invoke(null, new object?[] { emptyDxf, CancellationToken.None })! == 0
              && (int)countEntities.Invoke(null, new object?[] { threeLines, CancellationToken.None })! == 3,
            "T2: the ENTITIES record counter reads 0 for an empty section and 3 for three lines");
        string huge = Path.Combine(dir, "t2-huge.dwg");
        using (var stream = new FileStream(huge, FileMode.Create)) stream.SetLength(DwgConversionService.MaxFileBytes + 1);
        var hugeFailure = Fails(() => Analyze(huge, Path.Combine(dir, "w-t2-huge")));
        check(hugeFailure is InvalidDataException && hugeFailure.Message.Contains("liiga suur"), "T2: a DWG over the size limit is refused before it is read (" + hugeFailure?.Message + ")");
    }

    // ── T1b: an ordinary file needs no repair ────────────────────────────────
    void ConversionRepairs(Action<bool, string> check, string dir)
    {
        // A POLYLINE is written with one ENTITIES record per vertex and a SEQEND, an INSERT with one per attribute and a SEQEND: they belong to the
        // entity before them. Counting them as entities made every such file look as if "another space leaked into ENTITIES": the file took the
        // copy path (a new document without its dimensions) and the log named a non-standard model space name that was not there.
        CadDocument Build(bool dimension = false)
        {
            var d = NewDoc();
            OldPolyline(d, 0, 0, 100, 50, vertices: 40); Hole(d, 50, 25, 5); StampWithAttributes(d, "STAMP", 300, 300);
            if (dimension) Linear(d, Style(d, "S1", 1), 0, 0, 100, 0);
            return d;
        }
        string normal = Write(Build(), Path.Combine(dir, "t1b-normal.dwg"));
        string before = ReadLog();
        var plain = ConvertDwg(normal, Path.Combine(dir, "w-t1b"));
        string all = ReadLog(), added = all.Length >= before.Length ? all[before.Length..] : all;
        check(plain.Repair == "" && plain.ModelEntities == 3 && plain.DxfEntities == 3,
            $"T1b: a normal DWG with a 40-vertex polyline and an insert with 6 attributes needs no repair: {plain.ModelEntities} model space entities, {plain.DxfEntities} ENTITIES entities, repair \"{plain.Repair}\" (the records of the 40 vertices and 6 attributes are not entities)");
        check(!added.Contains("parandus") && !added.Contains("ei ole standardne"),
            "T1b: nothing is logged about a repair or a non-standard model space name for it (" + added.Trim() + ")");
        var drawing = Analyze(normal, Path.Combine(dir, "w-t1b-analyze"));
        var parts = DrawingContours.MakeParts(drawing.Contours.Where(c => c.Selected).Select(c => c.Points), 100, "t1b");
        check(Near(Selected(drawing).Width, 100, .01) && Near(Selected(drawing).Height, 50, .01) && parts.Count == 1 && parts[0].Outlines.Count == 2,
            $"T1b: its polyline part reaches the cleaner as 100 × 50 mm with its hole ({Selected(drawing).Width:0.##} × {Selected(drawing).Height:0.##}, {parts.Count} part)");

        // a dimension next to the polyline is no reason for the copy path either: the copy leaves dimensions out
        var withDimension = ConvertDwg(Write(Build(dimension: true), Path.Combine(dir, "t1b-dimension.dwg")), Path.Combine(dir, "w-t1b-dim"));
        check(withDimension.Repair == "" && withDimension.ModelEntities == 4 && withDimension.DxfEntities == 4 && withDimension.Hints?.Dimensions.Count == 1,
            $"T1b: a dimension beside the polyline stays in the DXF (repair \"{withDimension.Repair}\", {withDimension.DxfEntities}/{withDimension.ModelEntities} entities)");

        // the R13/R14 spelling of the same drawing: the model space name is replaced, the log says so, and there is no copy
        var r14doc = Build(); UseR14ModelSpaceName(r14doc, alsoPaperSpace: true);
        before = ReadLog();
        var r14 = ConvertDwg(Write(r14doc, Path.Combine(dir, "t1b-r14.dwg")), Path.Combine(dir, "w-t1b-r14"));
        all = ReadLog(); added = all.Length >= before.Length ? all[before.Length..] : all;
        check(r14.Repair == "standardnimi" && r14.DxfEntities == r14.ModelEntities && r14.ModelEntities == 3 && added.Contains("*MODEL_SPACE") && added.Contains("standardnimi") && !added.Contains("koopia"),
            $"T1b: the R14 spelling is repaired by its name alone: repair \"{r14.Repair}\", {r14.DxfEntities}/{r14.ModelEntities} entities, the log names '*MODEL_SPACE' and the repair");

        // the real "another space leaked into ENTITIES": a file with a name that is already standard and geometry in paper space (the writer puts the
        // paper space entities into ENTITIES as well). The copy takes the model space alone, and the log says why it was needed
        var paperDoc = Build(); PaperRect(paperDoc, 5000, 5000, 77, 33);
        string paperPath = Write(paperDoc, Path.Combine(dir, "t1b-paper.dwg"));
        before = ReadLog();
        var leaked = ConvertDwg(paperPath, Path.Combine(dir, "w-t1b-paper"));
        all = ReadLog(); added = all.Length >= before.Length ? all[before.Length..] : all;
        var leakedDrawing = Analyze(paperPath, Path.Combine(dir, "w-t1b-paper-analyze"));
        check(leaked.Repair == "koopia" && leaked.DxfEntities == leaked.ModelEntities && added.Contains("on standardne") && added.Contains("teise ruumi olemid") && !added.Contains("ei ole standardne")
              && !leakedDrawing.Contours.Any(c => Near(c.Points.Max(p => p.X) - c.Points.Min(p => p.X), 77, .01)),
            $"T1b: paper space entities in ENTITIES of a standard file are the leak the copy is for: repair \"{leaked.Repair}\", {leaked.DxfEntities}/{leaked.ModelEntities} entities, the log names the reason without blaming the name; the 77 × 33 rectangle stays out of the contours");

        // the fallback itself (a new document with the model space entities, dimensions left out) keeps working: it is not reached by any ordinary file
        var copy = typeof(DwgConversionService).GetMethod("CopyModelSpace", BindingFlags.Static | BindingFlags.NonPublic);
        var countEntities = typeof(DwgConversionService).GetMethod("CountEntities", BindingFlags.Static | BindingFlags.NonPublic);
        if (copy != null && countEntities != null)
        {
            var fresh = (CadDocument)copy.Invoke(null, new object[] { DwgReader.Read(Path.Combine(dir, "t1b-dimension.dwg")), CancellationToken.None })!;
            string copyDxf = Path.Combine(dir, "t1b-copy.dxf");
            DxfWriter.Write(copyDxf, fresh, false, null, (_, _) => { });
            check(fresh.ModelSpace.Entities.Count == 3 && (int)countEntities.Invoke(null, new object?[] { copyDxf, CancellationToken.None })! == 3,
                "T1b: the copy fallback keeps the polyline, the hole and the insert and leaves the dimension out (3 entities, counted without the vertex and attribute records)");
        }
        else check(false, "T1b: DwgConversionService.CopyModelSpace and CountEntities exist");
    }

    // ── T3–T6: scale evidence ────────────────────────────────────────────────
    void ScaleEvidence(Action<bool, string> check, string dir)
    {
        // T3: a 1:6 drawing: geometry 100/6 × 50/6, DIMLFAC 6, dimensions showing 100, 50, ...
        var sixth = Analyze(PartDrawing(dir, "t3-sixth", 6), Path.Combine(dir, "w-t3"));
        var (w3, _) = Selected(sixth);
        check(Near(w3, 100.0 / 6, .01) && ScaleOf(sixth) is double s3 && Near(s3, 6, 1e-6) && State(sixth) == "ok",
            $"T3: a 1:6 drawing: drawn {w3:0.##} mm wide, scale ×{ScaleOf(sixth)} from the dimensions' displayed values, state {State(sixth)}");
        var row3 = new BatchDrawingRow { FilePath = "t3.dwg" };
        row3.Apply(sixth);
        check(Near(row3.RealWidth, 100, .01) && Near(row3.Scale, 6, 1e-6) && !row3.Reviewed && row3.Level == BatchRowLevel.Ok && row3.Status.Contains("×6"),
            $"T3: the row shows ×6 and real width {row3.RealWidth:0.##} (not 16.67 silently), waits for the operator's confirmation, status: {row3.Status}");
        check(Near(row3.SourceWidth, 100.0 / 6, .01) && row3.SizeText.Contains("100") && row3.SizeText.Contains("50"), $"T3: the size column shows the real size ({row3.SizeText})");

        // T3, DXF: the same drawing saved as DXF (dimension styles with DIMLFAC, display blocks *D…): the DXF reader gets the same evidence
        var dxfDoc = NewDoc(); PartView(dxfDoc, 6, 100, 50); SheetWithTitleBlock(dxfDoc, 1);
        string sixthDxfPath = Path.Combine(dir, "t3-sixth.dxf");
        DxfWriter.Write(sixthDxfPath, dxfDoc, false, null, (_, _) => { });
        var sixthDxf = Analyze(sixthDxfPath, Path.Combine(dir, "w-t3-dxf"));
        check(ScaleOf(sixthDxf) == 6 && State(sixthDxf) == "ok" && Near(Selected(sixthDxf).Width, 100.0 / 6, .01),
            $"T3: the same 1:6 drawing as a DXF file: scale ×{ScaleOf(sixthDxf)} from DIMLFAC and the displayed values of the dimension blocks, state {State(sixthDxf)} (drawn {Selected(sixthDxf).Width:0.##})");
        var hintsDxf = DxfDimensionScaleService.Collect(sixthDxfPath);
        check(hintsDxf != null && hintsDxf.Dimensions.Count == 3 && hintsDxf.Dimensions.All(d => Near(d.Ratio, 6, 1e-3) && Near(d.Lfac, 6, 1e-9) && d.HasDisplay) && hintsDxf.TextAnchors.Count == 5,
            $"T3: the DXF evidence holds 3 dimensions (displayed ÷ measured = 6, DIMLFAC 6) and the 5 texts of the title block ({hintsDxf?.Dimensions.Count} / {hintsDxf?.TextAnchors.Count})");

        // T4: unitless + metric header + evidence ×1: unit assumed mm, with a note; no evidence: unknown unit blocks, mm file is assumed ×1 and shown
        var unitless = Analyze(PartDrawing(dir, "t4-unitless", 1, insUnits: "Unitless"), Path.Combine(dir, "w-t4"));
        var rowUnitless = new BatchDrawingRow { FilePath = "t4.dwg" }; rowUnitless.Apply(unitless);
        check(unitless.Stats["units_known"].ValueKind == JsonValueKind.False && unitless.Stats["units_assumed_mm"].ValueKind == JsonValueKind.True
              && ScaleOf(unitless) == 1 && Near(rowUnitless.RealWidth, 100, .01) && rowUnitless.Status.Contains("ühik eeldatud mm"),
            "T4: a unitless metric DWG with matching dimensions: scale ×1, unit assumed mm with a warning, real width filled in (" + rowUnitless.Status + ")");
        var noDims = Analyze(Write(Doc(d => { Rect(d, 0, 0, 100, 50); SheetWithTitleBlock(d, 1); Hole(d, 50, 25, 5); }, "Millimeters"), Path.Combine(dir, "t4-nodims.dwg")), Path.Combine(dir, "w-t4b"));
        var rowNoDims = new BatchDrawingRow { FilePath = "t4b.dwg" }; rowNoDims.Apply(noDims);
        check(State(noDims) == "assumed" && Near(rowNoDims.RealWidth, 100, .01) && rowNoDims.Level == BatchRowLevel.Warn && rowNoDims.Status.Contains("EELDATUD"),
            "T4: a millimetre DWG without dimensions: ×1 is assumed and marked (yellow) so the operator checks the size shown (" + rowNoDims.Status + ")");
        var unknown = Analyze(Write(Doc(d => { Rect(d, 0, 0, 100, 50); SheetWithTitleBlock(d, 1); Hole(d, 50, 25, 5); }, "Unitless"), Path.Combine(dir, "t4-unknown.dwg")), Path.Combine(dir, "w-t4c"));
        var rowUnknown = new BatchDrawingRow { FilePath = "t4c.dwg" }; rowUnknown.Apply(unknown);
        // 2.7.31 (Jüri 21.10, vastus 15): until 2.7.30 red "TEADMATA"; now mm is proposed and the row is orange until the operator confirms or changes the unit
        check(State(unknown) == "assumed" && Near(rowUnknown.RealWidth, 100, .01) && !rowUnknown.ScaleBlocked && rowUnknown.NeedsLook && rowUnknown.UnitProposed && rowUnknown.Level == BatchRowLevel.Attention
              && rowUnknown.Status.StartsWith("KONTROLLI ÜHIKUT") && rowUnknown.UnitText == "mm",
            "T4: a unitless DWG without dimensions: mm proposed, the row is orange with the real width 100 filled in and the unit column \"mm\" (" + rowUnknown.Status + ")");

        // T5: several views: the main view ×6 and a detail ×1 do not disturb each other; 2 + 2 in one view is a conflict
        var views = Analyze(Write(Doc(d =>
        {
            PartView(d, 6, 100, 50);                                         // 3 dimensions on the main view (×6)
            PartView(d, 1, 30, 20, x: 200, y: 100, styleName: "S1");        // the detail at ×1, drawn larger than the main view
            SheetWithTitleBlock(d, 1);
        }, "Millimeters"), Path.Combine(dir, "t5-views.dwg")), Path.Combine(dir, "w-t5"));
        check(ScaleOf(views) == 6 && Near(Selected(views).Width, 100.0 / 6, .01) && State(views) != "conflict",
            $"T5: main view ×6 (3 dimensions) next to a detail ×1 (3 dimensions): the main view is chosen by its real size, scale ×{ScaleOf(views)} (drawn {Selected(views).Width:0.##})");
        var conflict = Analyze(Write(Doc(d =>
        {
            Rect(d, 0, 0, 40, 20); Hole(d, 20, 10, 2); SheetWithTitleBlock(d, 1);
            var six = Style(d, "S6", 6); var one = Style(d, "S1", 1);
            Linear(d, six, 0, 0, 40, 0); Linear(d, six, 0, 0, 0, 20, vertical: true);
            Linear(d, one, 0, 10, 20, 10); Linear(d, one, 10, 0, 10, 20, vertical: true);
        }, "Millimeters"), Path.Combine(dir, "t5-conflict.dwg")), Path.Combine(dir, "w-t5b"));
        var rowConflict = new BatchDrawingRow { FilePath = "t5b.dwg" }; rowConflict.Apply(conflict);
        check(State(conflict) == "conflict" && conflict.Stats["dimension_scale_conflict"].ValueKind == JsonValueKind.True && ScaleOf(conflict) == null
              && rowConflict.RealWidth == 0 && rowConflict.ScaleBlocked && rowConflict.Status.Contains("VASTUOLU"),
            "T5: 2 dimensions at ×6 and 2 at ×1 on one view: conflict, no scale, real width empty (" + rowConflict.Status + ")");

        // T6: which dimension texts are evidence (pure functions of the text)
        var plain = new[] { "", "<>", "(<>)", "<>(4x)", "%%c<>", "R<>", " <> " }.All(t => DimensionText.Classify(t, out _) == DimensionText.Kind.Plain);
        var numbers = new[] { "100", "100 mm", "100,5", "12.5 MM" }.All(t => DimensionText.Classify(t, out double v) == DimensionText.Kind.Number && v > 0);
        var others = new[] { "1500 max.", "TRUE <>", "100 +/- 1", "Ø20", "M8", "2x45°" }.All(t => DimensionText.Classify(t, out _) == DimensionText.Kind.Other);
        check(plain && numbers && others, $"T6: dimension texts: <> and its decorations are plain, typed numbers are real sizes, \"1500 max.\", tolerances and prefixes are no evidence ({plain}/{numbers}/{others})");
        check(DimensionText.FirstNumber("\\fGDT;100\\P+0.1\\P-0.2") == 100 && DimensionText.FirstNumber("{\\H2.5x;2000}") == 2000 && DimensionText.MassNote("Mass: 12,5 kg") == 12.5
              && DimensionText.MassNote("Kaal: 4.99 kg") == 4.99 && DimensionText.MassNote("Mass: 0 kg") == null && DimensionText.CombineMass(new[] { 1.0, 2.0 }) == null,
            "T6: the displayed number is the first number of the display text (formatting codes and tolerance rows are ignored); the mass note is read with a decimal comma too, two different notes give none");

        // T6: overridden texts ("1500 max.") are no evidence; only overrides: nothing to go by
        var overrides = Analyze(Write(Doc(d =>
        {
            Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); SheetWithTitleBlock(d, 1);
            var one = Style(d, "S1", 1);
            Linear(d, one, 0, 0, 100, 0); Linear(d, one, 0, 0, 0, 50, vertical: true); Linear(d, one, 0, 25, 50, 25); Linear(d, one, 50, 0, 50, 50, vertical: true);
            for (int i = 0; i < 3; i++) Linear(d, one, 10 * i, 0, 10 * i + 5, 0, text: "1500 max.", offset: 12);
        }, "Millimeters"), Path.Combine(dir, "t6-overrides.dwg")), Path.Combine(dir, "w-t6"));
        check(ScaleOf(overrides) == 1 && overrides.Scale?.Evidence == 4 && State(overrides) == "ok",
            $"T6: 3 overridden texts (\"1500 max.\") are left out, the 4 plain dimensions give ×1 (evidence {overrides.Scale?.Evidence})");
        var onlyOverrides = Analyze(Write(Doc(d =>
        {
            Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); SheetWithTitleBlock(d, 1);
            var one = Style(d, "S1", 1);
            for (int i = 0; i < 3; i++) Linear(d, one, 10 * i, 0, 10 * i + 5, 0, text: "1500 max.", offset: 12);
        }, "Millimeters"), Path.Combine(dir, "t6-only.dwg")), Path.Combine(dir, "w-t6b"));
        check(ScaleOf(onlyOverrides) == null && State(onlyOverrides) == "assumed", $"T6: only overridden dimensions: no scale evidence (state {State(onlyOverrides)})");
        var typed = Analyze(Write(Doc(d =>
        {
            Rect(d, 0, 0, 10, 5); Hole(d, 5, 2.5, 1); SheetWithTitleBlock(d, 1);
            var one = Style(d, "S1", 1);
            Linear(d, one, 0, 0, 10, 0, text: "100 mm");
        }, "Millimeters"), Path.Combine(dir, "t6-typed.dwg")), Path.Combine(dir, "w-t6c"));
        check(ScaleOf(typed) == 10 && State(typed) == "check", $"T6: a typed real size (\"100 mm\" on 10 units) still suggests ×10, with a request to check (state {State(typed)})");
    }

    static CadDocument Doc(Action<CadDocument> build, string insUnits)
    {
        var doc = NewDoc(insUnits);
        build(doc);
        return doc;
    }

    // ── T7: title block, main view ───────────────────────────────────────────
    void ViewSelection(Action<bool, string> check, string dir)
    {
        // by hand: frame 2100 × 1485 (5 × A3), title block 800 × 130 (5 texts), strip 1500 × 40 (4 dimensions), a small cell
        PreparedContour Ring(int id, double x, double y, double w, double h) => new()
        {
            Id = id, Parent = -1, Area = w * h, Selected = true,
            Points = new() { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) }
        };
        PreparedDrawing Drawing(DrawingHints? hints)
        {
            var d = new PreparedDrawing { Hints = hints };
            d.Contours.AddRange(new[] { Ring(0, 0, 0, 2100, 1485), Ring(1, 1100, 40, 800, 130), Ring(2, 50, 600, 1500, 40), Ring(3, 1500, 80, 360, 42), Ring(4, 300, 300, 30, 30) });
            return d;
        }
        var hints7 = new DrawingHints { Source = "dwg" };
        for (int i = 0; i < 5; i++) hints7.TextAnchors.Add(new Point2D(1120 + i * 40, 60 + i * 10));
        foreach (double x in new[] { 150, 600, 1100, 1400 }) hints7.Dimensions.Add(new DimensionEvidence("linear", x, x, 1, 52, 640, 52 + x, 640, false));
        var legacy = Drawing(null);
        bool legacyFramed = DrawingContourSelection.Apply(legacy, null);
        check(legacyFramed && legacy.Contours.Single(c => c.Selected && c.Area > 100000).Id == 1,
            "T7: without hints the old rule (largest inner contour) still picks the title block, as before");
        // an ordinate dimension measures from a datum that can lie anywhere: only its feature point (B) has to be on the view
        var ordinateHints = new DrawingHints { Source = "dwg" };
        foreach (var anchor in hints7.TextAnchors) ordinateHints.TextAnchors.Add(anchor);
        foreach (double x in new[] { 300, 900 }) ordinateHints.Dimensions.Add(new DimensionEvidence("ordinate", x, x, 1, -400, 2000, 50 + x, 620, false));
        var byFeature = Drawing(ordinateHints);
        DrawingContourSelection.Apply(byFeature, ordinateHints);
        check(byFeature.Contours.Single(c => c.Selected).Id == 2 && byFeature.Stats["main_view_basis"].GetString() == "dimensions",
            "T7: two ordinate dimensions whose datum lies outside the drawing still anchor the view by their feature points");
        var withHints = Drawing(hints7);
        bool framed = DrawingContourSelection.Apply(withHints, hints7);
        var picked = withHints.Contours.Where(c => c.Selected).ToList();
        check(framed && picked.Count == 1 && picked[0].Id == 2 && withHints.TitleBlocks.Contains(1),
            $"T7: the title block (5 texts) is recognised and the dimensioned strip 1500 × 40 is the main view (selected {string.Join(",", picked.Select(c => c.Id))}, title blocks {string.Join(",", withHints.TitleBlocks)})");

        // through the whole chain: a DWG with a sheet of 5 × A3, title block 875 × 135, strip 1500 × 40 with dimensions
        var strip = Analyze(Write(Doc(d =>
        {
            var style = Style(d, "S1", 1);
            Rect(d, -150, 500, 1500, 40); Hole(d, -100, 520, 8);
            foreach (double x in new[] { 150.0, 600, 1100, 1500 }) Linear(d, style, -150, 500, -150 + x, 500);
            SheetWithTitleBlock(d, 5);
        }, "Unitless"), Path.Combine(dir, "t7-strip.dwg")), Path.Combine(dir, "w-t7"));
        var (sw, sh) = Selected(strip);
        check(Near(sw, 1500, .01) && Near(sh, 40, .01) && strip.Stats["main_view_basis"].GetString() == "dimensions",
            $"T7: DWG with a title block bigger than the detail: the 1500 × 40 strip is chosen ({sw:0.##} × {sh:0.##}); the title block would have been 875 × 135");
        check(strip.Scale?.SheetFactor is double k && Near(k, 5, .05) && strip.Scale.Notes.Any(n => n.Contains("A3")),
            $"T7: the sheet factor ×5 (5 × A3) is a hint only (sheet factor {strip.Scale?.SheetFactor:0.##})");
    }

    // ── T8: CONTOURS_CROSS between title block and its cell ──────────────────
    void CrossingContours(Action<bool, string> check, string dir)
    {
        string path = PartDrawing(dir, "t8-cross", 1, d =>
        {
            // title block: x 195..370, y -30..-3; the cell crosses its right edge
            Rect(d, 345, -25, 30, 12);
        });
        PreparedDrawing? drawing = null;
        var failure = Fails(() => drawing = Analyze(path, Path.Combine(dir, "w-t8")));
        check(failure == null && drawing != null && Near(Selected(drawing).Width, 100, .01),
            "T8: crossing contours of the title block and its cell do not block the cleaner; the part is chosen" + (failure == null ? "" : " – " + failure.Message));
        if (drawing != null)
        {
            var parts = Fails(() => DrawingContours.MakeParts(drawing.Contours.Where(c => c.Selected).Select(c => c.Points), 100, "t8"));
            check(parts == null, "T8: the final guard (MakeParts) accepts the chosen contours");
            check(drawing.Stats["warnings"].EnumerateArray().Any(w => (w.GetString() ?? "").Contains("lõikuvad")), "T8: the crossing is reported as a warning");
        }
        // 2.7.29: without a sheet frame the program no longer refuses overlapping outlines (until 2.7.28 they "stayed blocked"): it chooses the principal view as a guess, leaves
        // the other contours out and says so; the row is yellow and the operator looks at it (the drawing is shown in the single cleaner)
        var overlapping = Write(Doc(d => { Rect(d, 0, 0, 100, 50); Rect(d, 50, 25, 100, 50); }, "Millimeters"), Path.Combine(dir, "t8-overlap.dwg"));
        PreparedDrawing? guessed = null;
        var blocked = Fails(() => guessed = Analyze(overlapping, Path.Combine(dir, "w-t8b")));
        check(blocked == null && guessed != null && guessed.Stats.ContainsKey("selection_guess") && guessed.Sheet == null && (guessed.Stats["selection_note"].GetString() ?? "").Contains("lõikuvad"),
            "T8: overlapping outlines without a sheet frame give a guess of the principal view instead of a refusal (" + blocked?.Message + ")");
    }

    // ── T9: which style failures matter ──────────────────────────────────────
    void StyleNotices(Action<bool, string> check)
    {
        var affects = typeof(DwgConversionService).GetMethod("DimensionStyleFailureAffectsDimensions", BindingFlags.Static | BindingFlags.NonPublic);
        bool Affects(params string[] notices) => affects != null && (bool)affects.Invoke(null, new object[] { notices })!;
        const string failed = "Could not read DIMSTYLE with handle: 401";
        check(affects != null && !Affects(failed, "ACadSharp.Tables.DimensionStyle table reference with handle: 401 | name:  not found for ACadSharp.Entities.Leader"),
            "T9: an unreadable dimension style used only by leaders leaves the dimensions reliable");
        check(Affects(failed, "ACadSharp.Tables.DimensionStyle table reference with handle: 401 | name:  not found for ACadSharp.Entities.DimensionLinear"),
            "T9: an unreadable dimension style used by a dimension makes the dimensions unreliable");
        check(!Affects(failed) && !Affects("ACadSharp.Tables.DimensionStyle table reference with handle: 7 | name:  not found for ACadSharp.Entities.DimensionLinear"),
            "T9: an unreadable style nobody refers to, or a reference to another style, does not");
    }

    // ── T10: mass note ───────────────────────────────────────────────────────
    void MassCheck(Action<bool, string> check, string dir)
    {
        // 1000 × 400 mm part drawn 1:6 (10 971 mm² drawn): 2 mm sheet = 6.2 kg
        PreparedDrawing Mass(string name, double k, string note)
        {
            var doc = NewDoc();
            PartView(doc, k, 1000 / (6 / k), 400 / (6 / k));
            SheetWithTitleBlock(doc, 1, massNote: note);
            return Analyze(Write(doc, Path.Combine(dir, name + ".dwg")), Path.Combine(dir, "w-" + name));
        }
        var good = Mass("t10-good", 6, "Mass: 6.20 kg");
        check(good.Scale is { } g && g.ImpliedThicknessMm is double t && Near(t, 2.0, .06) && g.Warnings.Count == 0 && State(good) == "ok",
            $"T10: ×6 and \"Mass: 6.20 kg\" give a 2 mm sheet ({good.Scale?.ImpliedThicknessMm:0.##} mm), no warning");
        // the same note on a drawing whose dimensions claim ×1 (real size 167 × 67 mm): 72 mm sheet, check
        var bad = Mass("t10-bad", 1, "Mass: 6.20 kg");
        check(bad.Scale is { } b && b.ImpliedThicknessMm is double t2 && t2 > 30 && b.Warnings.Any(w => w.Contains("Massikontroll")) && State(bad) == "check",
            $"T10: the same note with ×1 gives {bad.Scale?.ImpliedThicknessMm:0.#} mm: the mass check warns and the state is \"check\"");
    }

    // ── T11: damaged DWG files ───────────────────────────────────────────────
    void DamagedFiles(Action<bool, string> check, string dir)
    {
        // A damaged DWG can make the reader allocate gigabytes (a 12 KB file with one flipped bit pattern: 4 GB, 28 s in-process). In the
        // application the conversion runs in a child process that is stopped at a memory limit, so the program itself never grows.
        string exe = Path.Combine(AppContext.BaseDirectory, "Calculaator.exe");
        check(File.Exists(exe), "T11: the application program (Calculaator.exe) is next to the test, so the converter child can be started");
        var oldExecutable = DwgConversionService.ChildExecutable; var oldLimit = DwgConversionService.ChildMemoryLimitMb;
        DwgConversionService.ChildExecutable = exe; DwgConversionService.ChildMemoryLimitMb = 300;
        try
        {
            string good = PartDrawing(dir, "t11-good", 1);
            byte[] bytes = File.ReadAllBytes(good);
            var cases = new List<(string Name, byte[] Data)>();
            foreach (int percent in new[] { 25, 50, 75, 95 }) cases.Add(($"cut{percent}", bytes[..(bytes.Length * percent / 100)]));
            for (int seed = 1; seed <= 6; seed++)
            {
                var copy = (byte[])bytes.Clone();
                var random = new Random(seed);
                for (int i = 0; i < 40; i++) copy[random.Next(copy.Length)] ^= (byte)(1 << random.Next(8));
                cases.Add(($"flip{seed}", copy));
            }
            long peakBefore = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64;
            int handled = 0, succeeded = 0, slow = 0, memoryStops = 0;
            var unexpected = new List<string>();
            foreach (var (name, data) in cases)
            {
                string path = Path.Combine(dir, "t11-" + name + ".dwg");
                File.WriteAllBytes(path, data);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var failure = Fails(() => Analyze(path, Path.Combine(dir, "w-t11-" + name)));
                if (watch.Elapsed > TimeSpan.FromSeconds(10)) slow++;
                if (failure == null) succeeded++;
                else if (failure is InvalidDataException && failure.Message.Length > 0) { handled++; if (failure.Message.Contains("peatati")) memoryStops++; }
                else unexpected.Add($"{name}: {failure.GetType().Name}");
            }
            long grown = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 - peakBefore;
            check(unexpected.Count == 0 && slow == 0 && handled + succeeded == cases.Count,
                $"T11: {cases.Count} damaged DWG files (cut at 25/50/75/95 %, 40 flipped bits ×6): {handled} refused with a readable message ({memoryStops} stopped at the memory limit), {succeeded} still readable, none slower than 10 s{(unexpected.Count > 0 ? ", unexpected: " + string.Join("; ", unexpected) : "")}");
            check(grown < 500L * 1024 * 1024, $"T11: the program itself did not grow with them (peak working set +{grown / 1048576} MB; the converter child used the memory)");

            // the child gives the same answer as the conversion in this process
            var viaChild = Task.Run(() => DwgConversionService.ConvertAsync(good, Path.Combine(dir, "w-t11-child"), CancellationToken.None)).GetAwaiter().GetResult();
            DwgConversionService.ChildExecutable = null;
            var inProcess = Task.Run(() => DwgConversionService.ConvertAsync(good, Path.Combine(dir, "w-t11-inproc"), CancellationToken.None)).GetAwaiter().GetResult();
            check(viaChild.ModelEntities == inProcess.ModelEntities && viaChild.DxfEntities == inProcess.DxfEntities && viaChild.Version == inProcess.Version
                  && viaChild.Hints != null && inProcess.Hints != null && viaChild.Hints.Dimensions.Count == inProcess.Hints.Dimensions.Count && viaChild.Hints.TextAnchors.Count == inProcess.Hints.TextAnchors.Count
                  && viaChild.Hints.Dimensions.Zip(inProcess.Hints.Dimensions).All(p => Near(p.First.Shown, p.Second.Shown, 1e-9) && Near(p.First.Geometry, p.Second.Geometry, 1e-9)),
                $"T11: the converter child returns what the in-process conversion returns ({viaChild.DxfEntities} entities, {viaChild.Hints?.Dimensions.Count} dimensions, {viaChild.Hints?.TextAnchors.Count} text anchors)");

            // the child's own log lines (the R13/R14 repair, style notes, failures) go into the folder of the parent's log, also when the parent was given
            // that folder in code (tests, tools): the child inherits only environment variables, so the parent hands the folder over
            string suiteLogDir = AppLogger.LogDirectory;
            AppLogger.SetLogDirectory(Path.Combine(dir, "child-log"));
            try
            {
                DwgConversionService.ChildExecutable = exe;
                var r14Child = ConvertDwg(PartDrawing(dir, "t11-r14-log", 1, r14: true), Path.Combine(dir, "w-t11-childlog"));
                string childLog = ReadLog();
                check(r14Child.Repair == "standardnimi" && childLog.Contains("[Puhastaja]") && childLog.Contains("standardnimi"),
                    $"T11: the converter child writes its log lines into the parent's log folder (repair \"{r14Child.Repair}\", {childLog.Length} characters in that folder)");
            }
            finally { AppLogger.SetLogDirectory(suiteLogDir); }

            // a converter that cannot be started is no reason to give the file up: the conversion runs in this process then
            DwgConversionService.ChildExecutable = Path.Combine(dir, "missing", "Calculaator.exe");
            var fallback = Fails(() => DwgConversionService.ConvertAsync(good, Path.Combine(dir, "w-t11-fallback"), CancellationToken.None).GetAwaiter().GetResult());
            check(fallback == null, "T11: when the converter process cannot be started the conversion runs in this process (" + fallback?.Message + ")");
            // a converter that uses more memory than allowed is stopped (1 MB is below what any process holds)
            DwgConversionService.ChildExecutable = exe; DwgConversionService.ChildMemoryLimitMb = 1;
            var tooBig = Fails(() => DwgConversionService.ConvertAsync(good, Path.Combine(dir, "w-t11-memory"), CancellationToken.None).GetAwaiter().GetResult());
            check(tooBig is InvalidDataException && tooBig.Message.Contains("peatati") && tooBig.Message.Contains("MB"), "T11: a converter over its memory limit is stopped with a message that names the limit (" + tooBig?.Message + ")");
            // "Peata" stops the child at once: it is cancelled while it is still reading
            DwgConversionService.ChildExecutable = exe; DwgConversionService.ChildMemoryLimitMb = 4000;
            string slowFile = good;
            int before = System.Diagnostics.Process.GetProcessesByName("Calculaator").Length;
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
            var watchCancel = System.Diagnostics.Stopwatch.StartNew();
            var canceled = Fails(() => DwgConversionService.ConvertAsync(slowFile, Path.Combine(dir, "w-t11-cancel"), cancel.Token).GetAwaiter().GetResult());
            Thread.Sleep(300);
            int after = System.Diagnostics.Process.GetProcessesByName("Calculaator").Length;
            check(canceled is OperationCanceledException && watchCancel.Elapsed < TimeSpan.FromSeconds(5) && after <= before,
                $"T11: cancelling stops the converter child ({watchCancel.ElapsedMilliseconds} ms, converter processes {before} → {after}, {canceled?.GetType().Name}: {canceled?.Message})");
        }
        finally { DwgConversionService.ChildExecutable = oldExecutable; DwgConversionService.ChildMemoryLimitMb = oldLimit; }
    }

    // ── T11b: the row text of a damaged DWG (2.7.27 viimistlus) ──────────────
    /// <summary>Until now the row of a damaged DWG ended with the raw English message of the .NET exception ("Attempted to read past the end of the stream.").
    /// Now it says in Estonian what is wrong with the file (kärbitud / vigane / ei ole DWG-fail) and what to do; the exception itself - type, English text, stack -
    /// is in app.log (converter process: the parent logs what the child sends as Details; in-process: the exception travels as InnerException to whoever logs it).</summary>
    void DamagedReasons(Action<bool, string> check, string dir)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "Calculaator.exe");
        var oldExecutable = DwgConversionService.ChildExecutable;
        try
        {
            string good = PartDrawing(dir, "t11b-good", 1);
            byte[] bytes = File.ReadAllBytes(good);
            var headerOnly = new byte[3000]; Array.Copy(bytes, headerOnly, 6);                       // a valid version mark and nothing else
            var cases = new (string Name, byte[] Data, string Reason)[]
            {
                ("cut", bytes[..(bytes.Length / 2)], "kärbitud"),
                ("text", System.Text.Encoding.ASCII.GetBytes("see ei ole joonis, lihtsalt tekst\r\n"), "ei ole DWG-fail"),
                ("empty", Array.Empty<byte>(), "ei ole DWG-fail"),
                ("short", System.Text.Encoding.ASCII.GetBytes("AC101"), "ei ole DWG-fail"),
                ("header", headerOnly, "vigane"),
            };
            string[] english = { "Attempted to read", "Parameter", "must be", "Object reference", "Non-negative", "Index was", "out of range", "File version" };
            foreach (bool child in new[] { true, false })
            {
                string mode = child ? "converter process" : "in this process";
                DwgConversionService.ChildExecutable = child ? exe : null;
                string before = ReadLog();
                foreach (var (name, data, reason) in cases)
                {
                    string path = Path.Combine(dir, "t11b-" + name + ".dwg");
                    File.WriteAllBytes(path, data);
                    var failure = Fails(() => Analyze(path, Path.Combine(dir, $"w-t11b-{(child ? "c" : "p")}-{name}")));
                    string message = failure?.Message ?? "";
                    check(failure is InvalidDataException && message.StartsWith("DWG teisendamine ebaõnnestus: ") && message.Contains(reason) && message.Contains("salvesta CAD-programmist DXF")
                          && !english.Any(e => message.Contains(e, StringComparison.OrdinalIgnoreCase)),
                        $"T11b ({mode}): a damaged DWG of kind \"{name}\" gives a short Estonian reason \"{reason}\" in the row and no .NET text ({message})");
                    if (!child)
                        check(failure?.InnerException is { } inner && inner.Message.Length > 0 && !message.Contains(inner.Message),
                            $"T11b ({mode}): {name}: the exception stays as InnerException for the log ({failure?.InnerException?.GetType().Name}: {failure?.InnerException?.Message})");
                }
                if (child)
                {
                    string added = ReadLog(); added = added.Length >= before.Length ? added[before.Length..] : added;
                    check(added.Contains("t11b-cut.dwg") && added.Contains("EndOfStreamException") && added.Contains("Attempted to read past the end of the stream"),
                        "T11b (converter process): the exception text of the truncated file - type and English message - is in app.log, only there");
                }
            }

            // a DWG that another program really locks is not "vigane": the same clear message as for a DXF (a DWG held with a write handle is read: ACadSharp shares it)
            foreach (bool child in new[] { true, false })
            {
                DwgConversionService.ChildExecutable = child ? exe : null;
                Exception? failure;
                using (new FileStream(good, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    failure = Fails(() => Analyze(good, Path.Combine(dir, $"w-t11b-lock-{(child ? "c" : "p")}")));
                check(failure is InvalidDataException && failure.Message == DrawingFileLockedException.MessageEt,
                    $"T11b ({(child ? "converter process" : "in this process")}): a DWG that another program locks gets the clear \"lukus\" message, not \"vigane\" ({failure?.GetType().Name}: {failure?.Message})");
            }
            DwgConversionService.ChildExecutable = oldExecutable;

            // the classification itself
            var ex = DwgConversionService.ClassifyFailure;
            string text = Path.Combine(dir, "t11b-text.dwg");
            check(ex(new EndOfStreamException(), good) == DwgConversionService.DwgDamage.Truncated
                  && ex(new ArgumentOutOfRangeException("x"), good) == DwgConversionService.DwgDamage.Damaged
                  && ex(new NullReferenceException(), good) == DwgConversionService.DwgDamage.Damaged
                  && ex(new NotSupportedException(), good) == DwgConversionService.DwgDamage.Unknown
                  && ex(new EndOfStreamException(), text) == DwgConversionService.DwgDamage.NotDwg
                  && ex(new EndOfStreamException(), Path.Combine(dir, "t11b-missing.dwg")) == DwgConversionService.DwgDamage.Truncated,
                "T11b: a cut-off read is \"kärbitud\", impossible numbers are \"vigane\", a file without the version mark is \"ei ole DWG\" whatever the exception says, an unknown failure stays unknown");
            string unknown = DwgConversionService.FailureMessage(new NotSupportedException("English text of the library"), good);
            check(unknown.StartsWith("DWG teisendamine ebaõnnestus: ") && !unknown.Contains("English text") && unknown.Contains("toetamata CAD-objekte"),
                "T11b: an unknown failure keeps the general Estonian sentence (damaged or unsupported objects) and no library text (" + unknown + ")");
        }
        finally { DwgConversionService.ChildExecutable = oldExecutable; }
    }

    // ── T12: batch table ─────────────────────────────────────────────────────
    static void Pump(Task task, TimeSpan limit)
    {
        var end = DateTime.UtcNow + limit;
        while (!task.IsCompleted && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }

    void BatchTable(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string good = PartDrawing(dir, "t12-good", 1);
        // 2.7.31: a unitless drawing without dimensions whose size fits millimetres gets mm proposed (orange, DwgAttentionSmoke); one 20000 units wide cannot be millimetres and stays red
        string noDims = Write(Doc(d => { Rect(d, 0, 0, 20000, 10000); Hole(d, 10000, 5000, 1000); SheetWithTitleBlock(d, 100); }, "Unitless"), Path.Combine(dir, "t12-unknown.dwg"));
        string damaged = Path.Combine(dir, "t12-damaged.dwg");
        File.WriteAllBytes(damaged, File.ReadAllBytes(good)[..6000]);
        // a typed real size on one dimension only: a suggestion with weak ground (state check)
        // (2.7.31: drawn 100 wide so that the sheet is recognised as the frame; a 10 wide part was too small for the frame logic and made a frameless, now orange, row)
        string weak = Write(Doc(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 10); SheetWithTitleBlock(d, 1); Linear(d, Style(d, "S1", 1), 0, 0, 100, 0, text: "1000 mm"); }, "Millimeters"), Path.Combine(dir, "t12-weak.dwg"));
        // a millimetre drawing without any dimension: the scale ×1 is assumed (yellow "EELDATUD"), nothing confirms it
        string assumed = Write(Doc(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); SheetWithTitleBlock(d, 1); }, "Millimeters"), Path.Combine(dir, "t12-assumed.dwg"));
        var window = new DrawingBatchPreparationWindow(new[] { good, noDims, damaged, weak, assumed });
        ctx.Exercise(window);
        var rows = (System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows", flags)!.GetValue(window)!;
        var table = (DataGrid)typeof(DrawingBatchPreparationWindow).GetField("table", flags)!.GetValue(window)!;
        var statusBox = (TextBlock)typeof(DrawingBatchPreparationWindow).GetField("status", flags)!.GetValue(window)!;
        var headers = table.Columns.Select(c => c.Header is TextBlock tb ? tb.Text : c.Header?.ToString() ?? "").ToList();
        check(new[] { "Olek", "Mõõtkava ×", "Tegelik laius mm", "Suurus mm", "Tulemus / kontrolli põhjus" }.All(headers.Contains),
            "T12: the batch table has the columns Olek, Mõõtkava ×, Tegelik laius mm, Suurus mm and Tulemus (" + string.Join(" | ", headers) + ")");
        var resultColumn = (DataGridTextColumn)table.Columns.Last();
        check(resultColumn.ElementStyle.Triggers.Count == 5, "T12: the result cell is coloured by the row level (green / yellow / red triggers, blue for a drawing that needs a view choice and orange for a row to review, 2.7.31)");

        // "Puhasta kõik": the analysis the button runs
        var analyze = typeof(DrawingBatchPreparationWindow).GetMethod("Analyze", flags)!;
        // the window continues on the thread it was started on, as in the running application (a bare test thread has no synchronization context yet)
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Task run;
        try { run = (Task)analyze.Invoke(window, null)!; Pump(run, TimeSpan.FromMinutes(2)); }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
        check(run.IsCompletedSuccessfully && rows.Count == 5, "T12: \"Puhasta kõik\" finishes with all five rows (" + run.Status + (run.Exception == null ? "" : ": " + run.Exception.GetBaseException()) + ")");
        var (rGood, rUnknown, rDamaged, rWeak, rAssumed) = (rows[0], rows[1], rows[2], rows[3], rows[4]);
        check(rGood.Level == BatchRowLevel.Ok && Near(rGood.RealWidth, 100, .01) && Near(rGood.Scale, 1, 1e-6) && rGood.SizeText == "100 × 50",
            $"T12: a good file is green, ×1, real size {rGood.SizeText} ({rGood.Status})");
        check(rUnknown.Level == BatchRowLevel.Error && rUnknown.RealWidth == 0 && rUnknown.ScaleBlocked && rUnknown.Status.Contains("TEADMATA"),
            $"T12: a unitless file without dimensions is red, its scale unknown and its real width empty ({rUnknown.Status})");
        check(rDamaged.Level == BatchRowLevel.Error && rDamaged.Status.StartsWith("Vajab parandamist") && rDamaged.Detail.Contains(Path.GetFileName(damaged)),
            $"T12: a damaged file is red with its reason and the file name in the tooltip ({rDamaged.Status})");
        string log = "";
        try { using var stream = new FileStream(AppLogger.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var reader = new StreamReader(stream); log = reader.ReadToEnd(); } catch (IOException) { }
        check(log.Contains("t12-damaged.dwg") && log.Contains("[Puhastaja]"), "T12: the failure of the damaged file is in app.log ([Puhastaja] with the file name); until 2.7.26 nothing was logged");
        check(log.Contains("t12-good.dwg: Ok, mõõtkava ×1, suurus 100 × 50 mm"), "T12: the decision about a good file is in app.log too (file, level, scale, size): the log tells what the program decided");
        check(log.Contains("t12-unknown.dwg: Error, mõõtkava teadmata, suurus") && !log.Contains("t12-unknown.dwg: Error, mõõtkava ×"),
            "T12: and a file without any scale says \"mõõtkava teadmata\" there, not an empty \"mõõtkava ×,\" (2.7.27 viimistlus)");

        // "Märgi kõik kasutatavad": the unknown scale stays unticked; the scale of the operator releases it
        var setReviewedAll = typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", flags)!;
        setReviewedAll.Invoke(window, new object[] { true });
        check(rWeak.Level == BatchRowLevel.Warn && rWeak.NeedsLook && Near(rWeak.Scale, 10, 1e-6), $"T12: a scale from one typed dimension is yellow and needs a look ({rWeak.Status})");
        check(rAssumed.ScaleState == DwgScaleState.Assumed && rAssumed.Level == BatchRowLevel.Warn && rAssumed.Status.Contains("EELDATUD") && Near(rAssumed.RealWidth, 100, .01) && rAssumed.NeedsLook && !rAssumed.ScaleBlocked,
            $"T12: a millimetre drawing without dimensions is yellow \"EELDATUD\" with ×1 shown, and it needs a look like every yellow row ({rAssumed.Status})");
        check(rGood.Reviewed && !rUnknown.Reviewed && !rDamaged.Reviewed && !rWeak.Reviewed && !rAssumed.Reviewed && statusBox.Text.Contains("mõõtkava teadmata") && statusBox.Text.Contains("2 kollast"),
            "T12: \"Märgi kõik kasutatavad\" ticks the good file only; the row without scale and the yellow rows (weak evidence, assumed ×1) are left and the status line says why (" + statusBox.Text + ")");
        rWeak.Reviewed = true;
        check(rWeak.Reviewed, "T12: the operator ticks the yellow row on purpose");
        rUnknown.ScaleText = "2";
        check(rUnknown.Status.StartsWith("Mõõtkava käsitsi: ×2") && rUnknown.Level == BatchRowLevel.Ok && rUnknown.Status.Contains("TEADMATA"),
            $"T12: after the scale of the operator the row says so and no longer looks like the analysis (it keeps its words after \"Analüüs:\"): {rUnknown.Status}");
        check(Near(rUnknown.RealWidth, 40000, .01) && !rUnknown.ScaleBlocked && !rUnknown.Reviewed && rUnknown.SizeText == "40000 × 20000",
            $"T12: entering the scale ×2 gives the real width {rUnknown.RealWidth:0.##} and the size {rUnknown.SizeText}; the confirmation is not set by itself");
        setReviewedAll.Invoke(window, new object[] { true });
        check(rUnknown.Reviewed, "T12: with the scale of the operator the row is ticked by \"Märgi kõik kasutatavad\"");
        rGood.RealWidthText = "12,5";
        check(Near(rGood.RealWidth, 12.5, 1e-9) && !rGood.Reviewed && Near(rGood.Scale, 0.125, 1e-9), "T12: the real width \"12,5\" is 12.5 mm on every locale (not 125); the confirmation is cancelled and the scale follows");
        rGood.ScaleText = "0,5";
        check(Near(rGood.RealWidth, 50, .01) && rGood.RealWidthText == "50", "T12: the scale \"0,5\" gives the real width 50 mm (scale and width calculate each other)");
        var invalid = Fails(() => { rGood.ScaleText = "kuus"; return null; });
        check(invalid is ArgumentException && Near(rGood.RealWidth, 50, .01), "T12: an invalid scale text is refused with a message and leaves the row as it was");
        rGood.Reviewed = true;
        var confirmed = (List<(BatchDrawingRow Row, List<Part> Parts)>)typeof(DrawingBatchPreparationWindow).GetMethod("ConfirmedParts", flags)!.Invoke(window, null)!;
        var part = confirmed.Single(x => x.Row == rGood).Parts.Single();
        DwgFixtureCheck.Screenshot(window, "batch-synthetic.png");
        check(Near(part.WidthMm, 50, .01) && part.SourceMeta.TryGetValue("drawing_scale", out var applied) && Near(Convert.ToDouble(applied, CultureInfo.InvariantCulture), 0.5, 1e-6),
            "T12: the confirmed part has the width of the table and carries the scale it was made with");
        window.Close();
    }

    // ── T12c: "Peata" ────────────────────────────────────────────────────────
    void BatchStop(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, flags)!.GetValue(owner)!;
        var window = new DrawingBatchPreparationWindow(new[] { PartDrawing(dir, "t12c-a", 1), PartDrawing(dir, "t12c-b", 1) });
        ctx.Exercise(window);
        var rows = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(window, "rows");
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Task run;
        string before = ReadLog();
        try
        {
            run = (Task)typeof(DrawingBatchPreparationWindow).GetMethod("Analyze", flags)!.Invoke(window, null)!;
            // "Peata" while the first file is being worked on: the continuation of the window waits for its thread, so the click comes before any result is taken
            Field<Button>(window, "stop").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Pump(run, TimeSpan.FromMinutes(2));
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
        string all = ReadLog(), added = all.Length >= before.Length ? all[before.Length..] : all;
        var (first, second) = (rows[0], rows[1]);
        check(run.IsCompletedSuccessfully && Field<TextBlock>(window, "status").Text.StartsWith("Peatatud") && Field<Button>(window, "analyze").IsEnabled && !Field<Button>(window, "stop").IsEnabled,
            $"T12c: \"Peata\" ends the run and the window is idle again ({run.Status}: {Field<TextBlock>(window, "status").Text})");
        check(first.Status.StartsWith("Peatatud") && !first.Status.Contains("Töötlen") && first.Level == BatchRowLevel.Neutral && first.Drawing == null,
            $"T12c: the file that was being worked on says that it was stopped, it does not stay on \"Töötlen…\" ({first.Status})");
        check(second.Status == "Ootel", $"T12c: the file that was not reached is still waiting ({second.Status})");
        check(added.Contains("t12c-a.dwg") && added.Contains("peatatud"), "T12c: the stop is in app.log with the file name");
        window.Close();
    }

    // ── T12d: DXF files that are open in a CAD program (2.7.27 viimistlus) ────
    /// <summary>Four DXF files in the batch cleaner: two ordinary, one that a CAD program holds open for writing (it lets others read) and one that the other
    /// program really locks (share mode none). The first used to fail like the locked one with the raw English IOException; now it is cleaned like any other and the locked
    /// one gets its own red row with one clear Estonian message, without stopping the run: the whole run finishes with a result for every file.</summary>
    void LockedDxfFiles(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        string Dxf(string name)
        {
            var doc = NewDoc();
            PartView(doc, 1, 100, 50);
            SheetWithTitleBlock(doc, 1);
            string path = Path.Combine(dir, name + ".dxf");
            DxfWriter.Write(path, doc, false, null, (_, _) => { });
            return path;
        }
        string a = Dxf("t12d-a"), cad = Dxf("t12d-cad"), locked = Dxf("t12d-locked"), b = Dxf("t12d-b");
        var window = new DrawingBatchPreparationWindow(new[] { a, cad, locked, b });
        ctx.Exercise(window);
        var rows = (System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows", flags)!.GetValue(window)!;
        var statusBox = (TextBlock)typeof(DrawingBatchPreparationWindow).GetField("status", flags)!.GetValue(window)!;
        string logBefore = ReadLog();
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Task run;
        try
        {
            using var cadProgram = new FileStream(cad, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);          // the CAD program: write access, others may read
            using var exclusive = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);         // a program that excludes every reader
            run = (Task)typeof(DrawingBatchPreparationWindow).GetMethod("Analyze", flags)!.Invoke(window, null)!;
            Pump(run, TimeSpan.FromMinutes(2));
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
        var (rA, rCad, rLocked, rB) = (rows[0], rows[1], rows[2], rows[3]);
        string log = ReadLog(), added = log.Length >= logBefore.Length ? log[logBefore.Length..] : log;
        check(run.IsCompletedSuccessfully && rows.Count == 4 && statusBox.Text.StartsWith("Analüüsitud 4/4"),
            "T12d: the run with a locked DXF in the middle finishes with a result for every file (" + run.Status + ": " + statusBox.Text + ")");
        check(rA.Level == BatchRowLevel.Ok && rB.Level == BatchRowLevel.Ok && Near(rA.RealWidth, 100, .01) && Near(rB.RealWidth, 100, .01),
            $"T12d: the ordinary DXF files before and after are cleaned as always ({rA.Status} / {rB.Status})");
        check(rCad.Level == BatchRowLevel.Ok && Near(rCad.RealWidth, 100, .01) && rCad.SizeText == "100 × 50",
            $"T12d: a DXF that a CAD program holds open for writing is cleaned like any other: {rCad.SizeText} mm, {rCad.Level} ({rCad.Status})");
        check(rLocked.Level == BatchRowLevel.Error && rLocked.Status == "Vajab parandamist: " + DrawingFileLockedException.MessageEt && !rLocked.Status.Contains("process cannot access"),
            $"T12d: the DXF that is really locked is red with one clear message and nothing else: \"{rLocked.Status}\"");
        check(rLocked.Detail.Contains("t12d-locked.dxf") && added.Contains("t12d-locked.dxf") && added.Contains("DrawingFileLockedException") && added.Contains("being used by another process"),
            "T12d: the exception of the locked file - with the original .NET text - is in app.log, the tooltip names the file");
        check(UiLanguage.Translate(DrawingFileLockedException.MessageEt, "en") == DrawingFileLockedException.MessageEn && UiLanguage.Translate(DrawingFileLockedException.MessageEt, "et") == DrawingFileLockedException.MessageEt
              && DrawingFileLockedException.MessageEn.StartsWith("The file is locked by another program"),
            "T12d: the message has its English twin in the language register (" + UiLanguage.Translate(DrawingFileLockedException.MessageEt, "en") + ")");
        window.Close();
    }

    // ── T12b: the single-file cleaner ────────────────────────────────────────
    void SingleCleaner(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, flags)!.GetValue(owner)!;
        void Analyze(DrawingPreparationWindow window)
        {
            var oldContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try { var run = (Task)typeof(DrawingPreparationWindow).GetMethod("Analyze", flags)!.Invoke(window, new object[] { false })!; Pump(run, TimeSpan.FromMinutes(2)); run.GetAwaiter().GetResult(); }
            finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
        }
        // the border brush is the theme brush of the level: found again by its colour (the resource reference itself is not public API)
        string Key(Border frame)
        {
            var color = (frame.BorderBrush as System.Windows.Media.SolidColorBrush)?.Color;
            foreach (string key in new[] { "Theme.Named.SuccessBrush", "Theme.Named.WarningBrush", "Theme.Named.DangerBrush", "Theme.Named.AttentionBrush" })
                if (System.Windows.Application.Current.TryFindResource(key) is System.Windows.Media.SolidColorBrush brush && brush.Color == color) return key;
            return "?";
        }

        var window = new DrawingPreparationWindow(PartDrawing(dir, "t12b-sixth", 6));
        ctx.Exercise(window);
        Analyze(window);
        var width = Field<TextBox>(window, "width"); var scale = Field<TextBox>(window, "scale");
        var frame = Field<Border>(window, "scaleFrame"); var info = Field<TextBlock>(window, "scaleInfo"); var status = Field<TextBlock>(window, "status");
        check(width.Text == "100" && scale.Text == "6" && frame.Visibility == System.Windows.Visibility.Visible && Key(frame) == "Theme.Named.WarningBrush" && info.Text.Contains("×6") && info.Text.Contains("100 × 50"),
            $"T12b: the single cleaner shows the 1:6 drawing as width {width.Text} mm, scale ×{scale.Text}, a yellow frame (a scale other than 1 is never quiet) and \"{info.Text}\"");
        DwgFixtureCheck.Screenshot(window, "single-sixth.png", 1300, 900);
        check(status.Text.Contains("Mõõtkava ×6"), "T12b: the status line carries the scale message too");
        scale.Text = "3";
        check(Near(double.Parse(width.Text, CultureInfo.InvariantCulture), 50, .01) && Key(frame) == "Theme.Named.WarningBrush" && info.Text.Contains("Soovitus oli"),
            $"T12b: typing the scale 3 gives the width {width.Text} mm; the frame turns yellow and remembers the suggestion ({info.Text})");
        width.Text = "12,5";
        check(Near(double.Parse(scale.Text, CultureInfo.InvariantCulture), 12.5 / (100.0 / 6), 1e-3), $"T12b: typing the width \"12,5\" gives the scale ×{scale.Text} (12.5 mm, not 125)");
        DwgFixtureCheck.Screenshot(window, "single-sixth-edited.png", 1300, 900);
        scale.Text = "x6";
        check(Near(double.Parse(width.Text, CultureInfo.InvariantCulture), 100, .01) && Key(frame) == "Theme.Named.WarningBrush" && !info.Text.Contains("Soovitus oli"), "T12b: back at ×6 (typed \"x6\") the suggestion is followed again: the text is the suggestion's own");
        window.Close();

        // a drawing at 1:1 with agreeing dimensions: green
        var plainWindow = new DrawingPreparationWindow(PartDrawing(dir, "t12b-plain", 1));
        ctx.Exercise(plainWindow);
        Analyze(plainWindow);
        check(Field<TextBox>(plainWindow, "width").Text == "100" && Field<TextBox>(plainWindow, "scale").Text == "1" && Key(Field<Border>(plainWindow, "scaleFrame")) == "Theme.Named.SuccessBrush",
            "T12b: a 1:1 drawing with agreeing dimensions: width 100, scale ×1, green frame");
        plainWindow.Close();

        // a unitless drawing without dimensions: until 2.7.30 width and scale stayed empty and the frame was red; since 2.7.31 mm is proposed and the frame is orange (Jüri 21.10, vastus 15)
        var unknownWindow = new DrawingPreparationWindow(Write(Doc(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); SheetWithTitleBlock(d, 1); }, "Unitless"), Path.Combine(dir, "t12b-unknown.dwg")));
        ctx.Exercise(unknownWindow);
        Analyze(unknownWindow);
        var uWidth = Field<TextBox>(unknownWindow, "width"); var uScale = Field<TextBox>(unknownWindow, "scale"); var uFrame = Field<Border>(unknownWindow, "scaleFrame");
        check(uWidth.Text == "100" && uScale.Text == "1" && Key(uFrame) == "Theme.Named.AttentionBrush" && Field<TextBlock>(unknownWindow, "scaleInfo").Text.Contains("ÜHIK PAKUTUD mm"),
            $"T12b: a unitless drawing without dimensions gets mm proposed: width 100, scale ×1 and an orange frame ({Key(uFrame)}: {Field<TextBlock>(unknownWindow, "scaleInfo").Text})");
        uScale.Text = "10";
        check(uWidth.Text == "1000" && Key(uFrame) == "Theme.Named.WarningBrush", $"T12b: the operator's own scale ×10 replaces the proposal: width 1000, the frame is no longer orange ({Key(uFrame)})");
        unknownWindow.Close();

        // a damaged file: the reason is on the status line and in the log
        string damaged = Path.Combine(dir, "t12b-damaged.dwg");
        File.WriteAllBytes(damaged, File.ReadAllBytes(PartDrawing(dir, "t12b-source", 1))[..5000]);
        var damagedWindow = new DrawingPreparationWindow(damaged);
        ctx.Exercise(damagedWindow);
        Analyze(damagedWindow);
        string log = "";
        try { using var stream = new FileStream(AppLogger.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var reader = new StreamReader(stream); log = reader.ReadToEnd(); } catch (IOException) { }
        check(Field<TextBlock>(damagedWindow, "status").Text.Contains("DWG") && log.Contains("t12b-damaged.dwg"), $"T12b: a damaged file gives a reason on the status line and a line in app.log ({Field<TextBlock>(damagedWindow, "status").Text})");
        damagedWindow.Close();
    }

    // ── T13: a folder of drawings, part of them blocked as expected ──────────
    void FolderOfDrawings(Action<bool, string> check, string dir)
    {
        string folder = Path.Combine(dir, "t13"); Directory.CreateDirectory(folder);
        byte[] good = File.ReadAllBytes(PartDrawing(dir, "t13-source", 1));
        File.WriteAllBytes(Path.Combine(folder, "a-damaged.dwg"), good[..5000]);
        Write(NewDoc(), Path.Combine(folder, "b-empty.dwg"));
        Write(Doc(d => { Text(d, "Only a note, no cut line", 0, 0); }, "Millimeters"), Path.Combine(folder, "c-textonly.dwg"));
        Write(Doc(d => { Rect(d, 0, 0, 100, 50); Rect(d, 50, 25, 100, 50); }, "Millimeters"), Path.Combine(folder, "c2-overlap.dwg"));       // 2.7.29: no longer refused: the principal view is a guess
        PartDrawing(folder, "d-r14", 1, r14: true);
        PartDrawing(folder, "e-sixth", 6);
        PartDrawing(folder, "z-last", 1);
        var results = new List<(bool Ok, string Name)>();
        var window = new DrawingBatchPreparationWindow();
        // the three refusals are named: any other refusal of this folder would fail the section
        DwgFixtureCheck.Run((ok, name) => results.Add((ok, name)), folder, Path.Combine(dir, "w-t13"), window, "batch-synthetic-folder.png",
            DwgFixtureCheck.ParseExpected("a-damaged.dwg, b-empty.dwg; c-textonly.dwg"));
        foreach (var (ok, name) in results) check(ok, "T13 " + name);
        check(results.Count >= 9 && results.All(r => r.Ok), $"T13: every file of the folder is either confirmed or refused with a named diagnostic ({results.Count} checks, {results.Count(r => !r.Ok)} failed)");
        check(results.Count(r => r.Name.Contains("refused with a named diagnostic")) == 3 && results.Any(r => r.Name.Contains("z-last.dwg")),
            "T13: the three expected refusals (damaged, empty, text only) do not stop the section: the last file is still checked");
        check(results.Any(r => r.Name.Contains("c2-overlap.dwg") && r.Name.Contains("batch confirmation")), "T13: the overlapping file is not refused any more (2.7.29): it reaches batch confirmation as a guess");
        check(results.Any(r => r.Name.Contains("d-r14.dwg") && r.Name.Contains("batch confirmation")), "T13: the R14 file reaches batch confirmation (it was \"Fail on tühi\" in 2.7.26)");
        window.Close();
    }

    // ── T14: the folder check does not let an unexpected refusal pass ────────
    void FolderCheckIsStrict(Action<bool, string> check, string dir)
    {
        // until now any refusal whose message held a word like "DWG", "DXF" or "mõõt" passed, so a real file that regressed to "DWG teisendus ei andnud
        // geomeetriat" still counted as checked; the folder run only said "8/8" because of what was measured, not because of the test
        check(!DwgFixtureCheck.IsDiagnostic(new InvalidDataException("DWG teisendus ei andnud geomeetriat (DWG versioon AC1032: mudeliruumis 9 olemit, DXF-i jõudis 1). Salvesta CAD-programmist DXF."))
              && !DwgFixtureCheck.IsDiagnostic(new InvalidDataException("Fail on tühi.")) && DwgFixtureCheck.IsDiagnostic(new InvalidDataException("DWG mudeliruum on tühi (DWG versioon AC1032).")),
            "T14: a refusal that says the conversion lost the geometry, or that the file is empty, is no named diagnostic; an empty model space is");
        var parsed = DwgFixtureCheck.ParseExpected(" A.dwg; b.DWG,, c.dwg ");
        check(parsed.Count == 3 && parsed.Contains("a.DWG") && parsed.Contains("B.dwg") && DwgFixtureCheck.ParseExpected(null).Count == 0, "T14: the list of expected refusals is read from names separated by commas or semicolons, in any letter case");

        string folder = Path.Combine(dir, "t14"); Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "a-damaged.dwg"), File.ReadAllBytes(PartDrawing(dir, "t14-source", 1))[..5000]);
        PartDrawing(folder, "b-good", 1);
        List<(bool Ok, string Name)> RunFolder(string path, IReadOnlySet<string>? expected, string tag)
        {
            var results = new List<(bool Ok, string Name)>();
            var window = new DrawingBatchPreparationWindow();
            DwgFixtureCheck.Run((ok, name) => results.Add((ok, name)), path, Path.Combine(dir, "w-t14-" + tag), window, "batch-synthetic-t14.png", expected);
            window.Close();
            return results;
        }
        var unexpected = RunFolder(folder, null, "none");
        check(unexpected.Count(r => !r.Ok) == 1 && unexpected.Any(r => !r.Ok && r.Name.Contains("a-damaged.dwg") && r.Name.Contains("not expected")) && unexpected.Any(r => r.Ok && r.Name.Contains("b-good.dwg")),
            "T14: a refusal that is not on the list of expected refusals fails the folder check, and the next file is still checked");
        var listed = RunFolder(folder, DwgFixtureCheck.ParseExpected("A-DAMAGED.dwg"), "listed");
        check(listed.All(r => r.Ok) && listed.Any(r => r.Name.Contains("a-damaged.dwg") && r.Name.Contains("expected refusal")), "T14: the same refusal passes when the file is listed as expected");

        string empty = Path.Combine(dir, "t14-empty"); Directory.CreateDirectory(empty);
        var none = RunFolder(empty, null, "empty");
        check(none.Count == 1 && !none[0].Ok && none[0].Name.Contains("no *.dwg"), "T14: a folder without DWG files fails instead of passing without checking anything");
    }
}
