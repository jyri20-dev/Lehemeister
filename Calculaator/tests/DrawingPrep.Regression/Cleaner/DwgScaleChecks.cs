using System.IO;
using System.Reflection;
using System.Text.Json;
using ACadSharp;
using ACadSharp.IO;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.27 (rühm dwg), Jüri 07.10 kaebus „kõik Puhastamata joonised”: R13/R14 DWG teisendus (ENTITIES ei tohi jääda tühjaks), mõõtkava tõendid mõõtude
/// ekraaniplokist ja DIMLFAC-ist, kirjanurk ei ole detail, lõikuvad leheraami kontuurid ei blokeeri, rikutud DWG annab arusaadava vea, hulgipuhastaja
/// tabel näitab mõõtkava ja vea. Ainult sünteetilised failid (ACadSharp + DwgWriter); kliendi jooniseid ei kasutata.
/// DrawingPrep: ainult teenustaseme osa, ilma akna ja Calculaator.exe alamprotsessita (mis on välja jäetud ja miks: ../../SOURCE.md).
/// </summary>
sealed class DwgScaleChecks : ICleanerSection
{
    public string Title => "DWG cleaner 2727: R14 conversion, scale evidence, title block, crossing contours, damaged files";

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
            LockedDxfFiles(check, dir);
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
        try { using var stream = new FileStream(DrawingPrepLog.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var reader = new StreamReader(stream); return reader.ReadToEnd(); }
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
        check(unitless.Stats["units_known"].ValueKind == JsonValueKind.False && unitless.Stats["units_assumed_mm"].ValueKind == JsonValueKind.True
              && ScaleOf(unitless) == 1,
            "T4: a unitless metric DWG with matching dimensions: scale ×1, unit assumed mm");
        var noDims = Analyze(Write(Doc(d => { Rect(d, 0, 0, 100, 50); SheetWithTitleBlock(d, 1); Hole(d, 50, 25, 5); }, "Millimeters"), Path.Combine(dir, "t4-nodims.dwg")), Path.Combine(dir, "w-t4b"));
        check(State(noDims) == "assumed",
            "T4: a millimetre DWG without dimensions: ×1 is assumed and marked so the operator checks the size shown");
        var unknown = Analyze(Write(Doc(d => { Rect(d, 0, 0, 100, 50); SheetWithTitleBlock(d, 1); Hole(d, 50, 25, 5); }, "Unitless"), Path.Combine(dir, "t4-unknown.dwg")), Path.Combine(dir, "w-t4c"));
        // 2.7.31 (Jüri 21.10, vastus 15): a unitless DWG without dimensions whose size fits millimetres: mm is proposed (×1, the operator confirms or changes the unit) instead of "unknown"
        check(State(unknown) == "assumed" && unknown.Scale is { UnitProposed: true, UnitsAssumedMm: true, FillsRealSize: true } && unknown.Stats["unit_proposed"].ValueKind == JsonValueKind.True
              && unknown.Scale.EffectiveScale == 1 && unknown.Scale.Message.Contains("ÜHIK PAKUTUD mm"),
            "T4: a unitless DWG without dimensions, 100 × 50: mm proposed (×1, state assumed, message says the unit is proposed) - " + unknown.Scale?.Message);
        var tiny = Analyze(Write(Doc(d => { Rect(d, 0, 0, 4, 2); Hole(d, 2, 1, .5); }, "Unitless"), Path.Combine(dir, "t4-tiny.dwg")), Path.Combine(dir, "w-t4d"));
        check(State(tiny) == "unknown" && tiny.Scale is { UnitProposed: false },
            "T4: a unitless DWG without dimensions only 4 units wide does not fit millimetres: scale unknown, no unit proposed (" + State(tiny) + ")");
        var huge = DwgScaleDecision.Evaluate(new DrawingHints(), new DwgScaleDecision.Box(0, 0, 20000, 500), 1e6, 0, null, "et");
        var edge = DwgScaleDecision.Evaluate(new DrawingHints(), new DwgScaleDecision.Box(0, 0, 12000, 500), 1e6, 0, null, "et");
        var inches = DwgScaleDecision.Evaluate(new DrawingHints(), new DwgScaleDecision.Box(0, 0, 100, 50), 5000, 1, null, "et");
        // 2.7.34 (Jüri 26.12.2026: joonise ühik on alati mm): päise „toll“ on vanade jooniste vaikeseade – sobiva suurusega fail loetakse millimeetritena nagu
        // ühikuta fail ja teade ütleb, et päises on toll; muu ühik (cm) ja sobimatu suurus jäävad kasutaja sisestada.
        var centimetres = DwgScaleDecision.Evaluate(new DrawingHints(), new DwgScaleDecision.Box(0, 0, 100, 50), 5000, 5, null, "et");
        var inchHuge = DwgScaleDecision.Evaluate(new DrawingHints(), new DwgScaleDecision.Box(0, 0, 20000, 500), 1e6, 1, null, "et");
        check(huge.State == DwgScaleState.Unknown && !huge.UnitProposed && edge.State == DwgScaleState.Assumed && edge.UnitProposed
            && inches.State == DwgScaleState.Assumed && inches.UnitProposed && inches.FillsRealSize && inches.Message.Contains("faili päises on toll")
            && centimetres.State == DwgScaleState.Unknown && !centimetres.UnitProposed && inchHuge.State == DwgScaleState.Unknown,
            $"T4: mm is proposed only up to 12000 units, for a unitless file and (2.7.34) for a file whose header says inch (20000: {huge.State}, 12000: {edge.State}, inch file: {inches.State}, cm file: {centimetres.State}, inch file 20000: {inchHuge.State})");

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
        check(State(conflict) == "conflict" && conflict.Stats["dimension_scale_conflict"].ValueKind == JsonValueKind.True && ScaleOf(conflict) == null,
            "T5: 2 dimensions at ×6 and 2 at ×1 on one view: conflict, no scale");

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
        // DrawingPrep: the checks that start Calculaator.exe as that child are left out (../../SOURCE.md); the one that needs no child stays.
        var oldExecutable = DwgConversionService.ChildExecutable;
        try
        {
            string good = PartDrawing(dir, "t11-good", 1);
            // a converter that cannot be started is no reason to give the file up: the conversion runs in this process then
            DwgConversionService.ChildExecutable = Path.Combine(dir, "missing", "Calculaator.exe");
            var fallback = Fails(() => DwgConversionService.ConvertAsync(good, Path.Combine(dir, "w-t11-fallback"), CancellationToken.None).GetAwaiter().GetResult());
            check(fallback == null, "T11: when the converter process cannot be started the conversion runs in this process (" + fallback?.Message + ")");
        }
        finally { DwgConversionService.ChildExecutable = oldExecutable; }
    }

    // ── T11b: the row text of a damaged DWG (2.7.27 viimistlus) ──────────────
    /// <summary>Until now the row of a damaged DWG ended with the raw English message of the .NET exception ("Attempted to read past the end of the stream.").
    /// Now it says in Estonian what is wrong with the file (kärbitud / vigane / ei ole DWG-fail) and what to do; the exception itself - type, English text, stack -
    /// is in app.log (converter process: the parent logs what the child sends as Details; in-process: the exception travels as InnerException to whoever logs it).</summary>
    void DamagedReasons(Action<bool, string> check, string dir)
    {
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
            // DrawingPrep: only the in-process pass; the pass through the converter process (Calculaator.exe) and the app.log check of its child are left out (../../SOURCE.md)
            DwgConversionService.ChildExecutable = null;
            foreach (var (name, data, reason) in cases)
            {
                string path = Path.Combine(dir, "t11b-" + name + ".dwg");
                File.WriteAllBytes(path, data);
                var failure = Fails(() => Analyze(path, Path.Combine(dir, $"w-t11b-p-{name}")));
                string message = failure?.Message ?? "";
                check(failure is InvalidDataException && message.StartsWith("DWG teisendamine ebaõnnestus: ") && message.Contains(reason) && message.Contains("salvesta CAD-programmist DXF")
                      && !english.Any(e => message.Contains(e, StringComparison.OrdinalIgnoreCase)),
                    $"T11b (in this process): a damaged DWG of kind \"{name}\" gives a short Estonian reason \"{reason}\" in the row and no .NET text ({message})");
                check(failure?.InnerException is { } inner && inner.Message.Length > 0 && !message.Contains(inner.Message),
                    $"T11b (in this process): {name}: the exception stays as InnerException for the log ({failure?.InnerException?.GetType().Name}: {failure?.InnerException?.Message})");
            }

            // a DWG that another program really locks is not "vigane": the same clear message as for a DXF (a DWG held with a write handle is read: ACadSharp shares it)
            {
                Exception? failure;
                using (new FileStream(good, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    failure = Fails(() => Analyze(good, Path.Combine(dir, "w-t11b-lock-p")));
                check(failure is InvalidDataException && failure.Message == DrawingFileLockedException.MessageEt,
                    $"T11b (in this process): a DWG that another program locks gets the clear \"lukus\" message, not \"vigane\" ({failure?.GetType().Name}: {failure?.Message})");
            }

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

    // ── T12d: DXF files that are open in a CAD program (2.7.27 viimistlus), service level ──
    /// <summary>The original T12d runs four DXF files through the batch cleaner window. DrawingPrep: the same two special files through
    /// <see cref="DrawingPreparationService.AnalyzeAsync"/> without the window: one that a CAD program holds open for writing (it lets others read) is cleaned like
    /// any other, one that the other program really locks (share mode none) is refused with the one clear Estonian message (../../SOURCE.md, T5).</summary>
    void LockedDxfFiles(Action<bool, string> check, string dir)
    {
        string Dxf(string name)
        {
            var doc = NewDoc();
            PartView(doc, 1, 100, 50);
            SheetWithTitleBlock(doc, 1);
            string path = Path.Combine(dir, name + ".dxf");
            DxfWriter.Write(path, doc, false, null, (_, _) => { });
            return path;
        }
        string ordinary = Dxf("t12d-a"), cad = Dxf("t12d-cad"), locked = Dxf("t12d-locked");
        var free = Analyze(ordinary, Path.Combine(dir, "w-t12d-a"));
        PreparedDrawing? held = null;
        Exception? heldFailure;
        using (new FileStream(cad, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))         // the CAD program: write access, others may read
            heldFailure = Fails(() => { held = Analyze(cad, Path.Combine(dir, "w-t12d-cad")); return null; });
        check(heldFailure == null && held != null && Near(Selected(held).Width, 100, .01) && Near(Selected(held).Height, 50, .01) && State(held) == State(free) && Near(ScaleOf(held) ?? 0, ScaleOf(free) ?? -1)
              && held.Contours.Count(c => c.Selected) == free.Contours.Count(c => c.Selected),
            heldFailure != null ? $"T12d: a DXF that a CAD program holds open for writing is cleaned like any other ({heldFailure.GetType().Name}: {heldFailure.Message})"
                : $"T12d: a DXF that a CAD program holds open for writing is cleaned like any other: {Selected(held!).Width:0.##} × {Selected(held!).Height:0.##} mm, scale ×{ScaleOf(held!)}, state {State(held!)}");

        Exception? failure;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))      // a program that excludes every reader
            failure = Fails(() => Analyze(locked, Path.Combine(dir, "w-t12d-locked")));
        check(failure is DrawingFileLockedException && failure.Message == DrawingFileLockedException.MessageEt && !failure.Message.Contains("process cannot access") && failure.InnerException is IOException,
            $"T12d: the DXF that is really locked is refused with the one clear message and nothing else ({failure?.GetType().Name}: {failure?.Message})");
    }
}
