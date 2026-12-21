using System.Reflection;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Objects;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.29 DWG repairs, service level (the part of Calculaator's <c>DwgRepairs2729Smoke</c> that needs no window and no batch table row; the window and row checks
/// stay in Calculaator's Ui.Smoke). Every check reproduces one mechanism with a synthetic drawing (ACadSharp builds the document, nothing of a customer is used):
/// W1/W2 (objects and entities the DXF writer cannot write), R1/R2 (how the reader's notices are sorted; repeated warnings merged), D2 (contours that only touch each other,
/// crossing contours still refused) and the speed of the "inside" test on a perforated plate.
/// E4 (2.7.30): the same file is run by the cleaner repository.
/// </summary>
sealed class DwgRepairsChecks : ICleanerSection
{
    public string Title => "DWG cleaner 2729 repairs at the service level: objects the writer cannot write, notices, touching contours, perforated plate";

    public void Run(SmokeContext ctx)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"drawingprep-dwg2729-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var oldHook = DwgConversionService.AfterReadHook; var oldChild = DwgConversionService.ChildExecutable;
        try
        {
            DwgConversionService.ChildExecutable = null;       // in-process: the hook below lives in this process
            Writer(ctx.Check, dir);
            Notices(ctx.Check);
            TouchingContours(ctx.Check);
            PerforatedPlate(ctx.Check);
        }
        finally
        {
            DwgConversionService.AfterReadHook = oldHook; DwgConversionService.ChildExecutable = oldChild;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    /// <summary>The English texts come from the host's table (<see cref="DwgTexts.Translator"/>; Calculaator has one, the cleaner may have none): the checks of the English wording run only when there is a table.</summary>
    static bool English => DwgTexts.Translator != null;
    static bool Near(double a, double b, double tolerance = 1e-3) => Math.Abs(a - b) <= tolerance;
    static readonly Regex EstonianLetters = new("[õäöüÕÄÖÜšž]", RegexOptions.Compiled);

    static PreparedDrawing Analyze(string path, string work, string? language = null)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None, language)).GetAwaiter().GetResult();
    }

    static Exception? Fails(Action action)
    {
        try { action(); return null; }
        catch (AggregateException ex) { return ex.GetBaseException(); }
        catch (Exception ex) { return ex; }
    }

    static DwgConversion Convert(string path, string work, string language = "et")
        => Task.Run(() => DwgConversionService.ConvertAsync(path, work, CancellationToken.None, language)).GetAwaiter().GetResult();

    static string PartDwg(string dir, string name)
    {
        var doc = NewDoc();
        PartView(doc, 1, 100, 50);
        SheetWithTitleBlock(doc, 1);
        return Write(doc, Path.Combine(dir, name + ".dwg"));
    }

    static List<Point2D> Square(double x, double y, double w, double h) => new() { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) };

    // ── W1, W2: what the DXF writer reports ──────────────────────────────────
    void Writer(Action<bool, string> check, string dir)
    {
        string dwg = PartDwg(dir, "w1");
        // control: the mechanism. The same document with a VisualStyle in it makes ACadSharp's DXF writer say "Object not implemented" (the old conversion took that for an error)
        var control = new List<string>();
        var controlDoc = DwgReader.Read(dwg);
        controlDoc.RootDictionary.Add("TEST_VS", new VisualStyle());
        ACadSharp.IO.DxfWriter.Write(Path.Combine(dir, "w1-control.dxf"), controlDoc, false, null, (_, e) => control.Add(e.NotificationType + ": " + e.Message));
        check(control.Any(m => m.Contains("Object not implemented") && m.Contains("VisualStyle")),
            "W1: fixture - the DXF writer reports a VisualStyle as \"Object not implemented\" (" + string.Join(" | ", control) + ")");

        DwgConversionService.AfterReadHook = doc =>
        {
            doc.RootDictionary.Add("TEST_VS", new VisualStyle());
            doc.RootDictionary.Add("TEST_PO", new ProxyObject());
            doc.RootDictionary.Add("TEST_DA", new DimensionAssociation());
        };
        var failure = Fails(() => Convert(dwg, Path.Combine(dir, "w1-a")));
        check(failure == null, "W1: a DWG that carries a VisualStyle, a ProxyObject and a DimensionAssociation is converted, not refused" + (failure == null ? "" : " - " + failure.Message));
        var conversion = failure == null ? Convert(dwg, Path.Combine(dir, "w1-b")) : null;
        check(conversion != null && conversion.DxfEntities >= 8 && conversion.Warnings.All(w => !w.Contains("VisualStyle") && !w.Contains("Object not implemented")),
            $"W1: the converted DXF holds the geometry ({conversion?.DxfEntities} entities) and the skipped objects are no warning on the row (they carry no geometry)");
        var drawing = Analyze(dwg, Path.Combine(dir, "w1-c"));
        check(drawing.Contours.Count > 0 && Near(drawing.Contours.Where(c => c.Selected).SelectMany(c => c.Points).Max(p => p.X) - drawing.Contours.Where(c => c.Selected).SelectMany(c => c.Points).Min(p => p.X), 100, .01),
            "W1: and the whole analysis reaches the part (100 wide) as for a drawing without such objects");
        string log = ReadLog();
        check(log.Contains("mitte-geomeetria objekti vahele") && log.Contains("VisualStyle"), "W1: app.log says which objects were left out (the Estonian log line names the types)");
        var en = Fails(() => Convert(dwg, Path.Combine(dir, "w1-en"), "en"));
        check(en == null, "W1: the same in the English view");

        // W2: proxy entity - skipped with a warning; a region - refused with a text that names it
        DwgConversionService.AfterReadHook = doc => { doc.Entities.Add(new ProxyEntity()); doc.Entities.Add(new ProxyEntity()); };
        var proxy = Fails(() => Convert(dwg, Path.Combine(dir, "w2-a")));
        var proxyConversion = proxy == null ? Convert(dwg, Path.Combine(dir, "w2-b")) : null;
        string proxyWarning = proxyConversion?.Warnings.FirstOrDefault(w => w.Contains("ProxyEntity")) ?? "";
        check(proxy == null && proxyWarning.Contains("2 proxy- või tabeliolemit") && proxyWarning.Contains("ProxyEntity ×2") && proxyWarning.Contains("Kontrolli"),
            "W2: proxy entities are skipped, the row warns (\"" + proxyWarning + "\")" + (proxy == null ? "" : " - " + proxy.Message));
        var proxyEn = Convert(dwg, Path.Combine(dir, "w2-en"), "en");
        string proxyWarningEn = proxyEn.Warnings.FirstOrDefault(w => w.Contains("ProxyEntity")) ?? "";
        if (English) check(proxyWarningEn.Contains("skipped 2 proxy or table entities") && !EstonianLetters.IsMatch(proxyWarningEn), "W2: ... and in English (\"" + proxyWarningEn + "\")");

        check(proxyConversion is { SkippedEntities: 2, SkippedSolids: 0 }, $"W2: the conversion counts the skipped proxy entities for the orange row ({proxyConversion?.SkippedEntities})");

        // 2.7.31 (Jüri 21.10, vastus 16): a region is no longer refused - it is left out, the 2D contours of the rest are taken and the row warns (until 2.7.30: refused)
        DwgConversionService.AfterReadHook = doc => doc.Entities.Add(new Region());
        var region = Fails(() => Convert(dwg, Path.Combine(dir, "w2-c")));
        var regionConversion = region == null ? Convert(dwg, Path.Combine(dir, "w2-c2")) : null;
        string regionWarning = regionConversion?.Warnings.FirstOrDefault(w => w.Contains("Region")) ?? "";
        check(region == null && regionConversion is { SkippedSolids: 1 } && regionWarning.Contains("3D- või Region-objekti") && regionWarning.Contains("kontrolli") && !regionWarning.Contains("Entity type not implemented"),
            "W2: a region is left out with a warning that names it, the file is converted (\"" + regionWarning + "\")" + (region == null ? "" : " - " + region.Message));
        var regionEn = Fails(() => Convert(dwg, Path.Combine(dir, "w2-d"), "en"));
        string regionWarningEn = regionEn == null ? Convert(dwg, Path.Combine(dir, "w2-d2"), "en").Warnings.FirstOrDefault(w => w.Contains("Region")) ?? "" : "";
        if (English) check(regionEn == null && regionWarningEn.Contains("3D or region objects") && !EstonianLetters.IsMatch(regionWarningEn), "W2: ... in English (" + (regionEn?.Message ?? regionWarningEn) + ")");

        // a 3D solid and a proxy together: both left out, counted apart
        DwgConversionService.AfterReadHook = doc => { doc.Entities.Add(new ProxyEntity()); doc.Entities.Add(new Solid3D()); };
        var mixed = Fails(() => Convert(dwg, Path.Combine(dir, "w2-e")));
        var mixedConversion = mixed == null ? Convert(dwg, Path.Combine(dir, "w2-e2")) : null;
        check(mixed == null && mixedConversion is { SkippedEntities: 1, SkippedSolids: 1 } && mixedConversion.Warnings.Any(w => w.Contains("Solid3D")),
            "W2: a proxy entity next to a 3D solid: both are left out and counted apart" + (mixed == null ? "" : " - " + mixed.Message));
        var mixedDrawing = Analyze(dwg, Path.Combine(dir, "w2-f"));
        check(mixedDrawing.Stats.TryGetValue("three_d_objects", out var solids) && solids.GetInt32() == 1 && mixedDrawing.Stats.TryGetValue("skipped_entities", out var skipped) && skipped.GetInt32() == 1
              && Near(mixedDrawing.Contours.Where(c => c.Selected).SelectMany(c => c.Points).Max(p => p.X) - mixedDrawing.Contours.Where(c => c.Selected).SelectMany(c => c.Points).Min(p => p.X), 100, .01),
            "W2: the analysis reaches the part (100 wide) and records 1 3D object and 1 skipped proxy entity for the orange row");
        DwgConversionService.AfterReadHook = null;
    }

    static string ReadLog()
    {
        try { using var stream = new FileStream(DrawingPrepLog.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var reader = new StreamReader(stream); return reader.ReadToEnd(); }
        catch (IOException) { return ""; }
    }

    // ── R1, R2: how the notices are sorted; the repeated warnings ────────────
    void Notices(Action<bool, string> check)
    {
        DwgConversionService.Notices Sorted(bool writing, params string[] messages)
        {
            var notices = new DwgConversionService.Notices(CancellationToken.None) { Writing = writing };
            foreach (string m in messages) notices.Sort(m);
            return notices;
        }
        var read = Sorted(false, "[AcDbSymbolTable] the entry ByBlock already exists", "[AcDbSymbolTable] the entry ByLayer already exists",
            "Could not read ACMPARTREF number 1 with handle: 1234", "Could not read ACMPARTLIST number 2 with handle: 77");
        check(read.Errors.Count == 0 && read.ReadSkipped.Count == 4, $"R1/R2: duplicate table entries and AutoCAD Mechanical part lists in the reader are not errors ({read.ReadSkipped.Count} skipped, {read.Errors.Count} errors)");
        var readOther = Sorted(false, "Could not read LINE with handle: 55", "[AcDbSymbolTable] the entry ByBlock already exists", "The file is damaged");
        check(readOther.Errors.Count == 2 && readOther.ReadSkipped.Count == 1,
            $"R1/R2: any other reader error still stops the file ({string.Join(" | ", readOther.Errors)})");
        var write = Sorted(true, "Object not implemented : ACadSharp.Objects.VisualStyle", "Object not implemented : ACadSharp.Objects.Aec.AecWallStyle", "Entity type not implemented ACadSharp.Entities.TableEntity",
            "Entity type not implemented ACadSharp.Entities.ProxyEntity");
        check(write.Errors.Count == 0 && write.SkippedObjects.Count == 2 && write.SkippedEntities.Count == 2, $"W1/W2: in the writer, objects and table/proxy entities are skipped ({write.SkippedObjects.Count} objects, {write.SkippedEntities.Count} entities)");
        var writeBad = Sorted(true, "Entity type not implemented ACadSharp.Entities.Region", "Entity type not implemented ACadSharp.Entities.Solid3D", "Object not implemented : System.Something", "Some other writer error");
        // 2.7.31: regions and 3D solids are left out and counted apart (the row is orange); objects of another kind and unknown notices stay errors
        check(writeBad.Errors.Count == 2 && writeBad.SkippedSolids.Count == 2, $"W2: regions and 3D solids are left out apart ({writeBad.SkippedSolids.Count} of 2), objects of another kind and unknown notices stay errors ({writeBad.Errors.Count} of 2)");
        var readInWriter = Sorted(false, "Object not implemented : ACadSharp.Objects.VisualStyle", "Entity type not implemented ACadSharp.Entities.ProxyEntity");
        check(readInWriter.Errors.Count == 2, "W1: the same words in the reader are still errors (the rule is for the writer only)");

        // E4 check (ACadSharp 3.8.0): the writer's remark about a missing class record is a log line, not a warning on the row; other warnings stay warnings
        check(DwgConversionService.Notices.IsClassRecordNotice("ACadSharp.Entities.Hatch does not implement IDxfClassDefined") && DwgConversionService.Notices.IsClassRecordNotice("ACadSharp.Objects.XRecord does not implement IDxfClassDefined")
            && DwgConversionService.Notices.IsClassRecordNotice("ACadSharp.Entities.LwPolyline does not implement IDxfClassDefined")
            && !DwgConversionService.Notices.IsClassRecordNotice("Invalid entity ACadSharp.Entities.Wipeout with handle 1001") && !DwgConversionService.Notices.IsClassRecordNotice("Entry not found ACAD_WIPEOUT_VARS|1 for dictionary |2")
            && !DwgConversionService.Notices.IsClassRecordNotice("Some other writer warning does not implement IDxfClassDefined") && !DwgConversionService.Notices.IsClassRecordNotice("ACadSharp.Entities.Hatch does not implement IDxfClassDefined and then more"),
            "R3: \"<type> does not implement IDxfClassDefined\" (a class record the writer does not write) is recognised, and nothing else is");
        var list = Enumerable.Range(1, 40).Select(i => "Invalid entity ACadSharp.Entities.Wipeout with handle " + (1000 + i)).Concat(new[] { "Fewer than three of a kind 1", "Fewer than three of a kind 2", "Something else" }).ToList();
        var merged = (List<string>)typeof(DwgConversionService).GetMethod("MergeRepeated", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { list, "et" })!;
        check(merged.Count == 4 && merged[0] == "Invalid entity ACadSharp.Entities.Wipeout with handle N (kokku 40 sellist teadet)" && merged.Contains("Fewer than three of a kind 1") && merged.Contains("Something else"),
            "Warnings: 40 warnings that differ only in a handle are one line with a count; fewer than three are kept (" + string.Join(" | ", merged) + ")");
        var entries = Enumerable.Range(1, 12).Select(i => $"Entry not found layer-state-{i}$name{i} for dictionary |{i}").ToList();
        var mergedEntries = (List<string>)typeof(DwgConversionService).GetMethod("MergeRepeated", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { entries, "et" })!;
        check(mergedEntries.Count == 1 && mergedEntries[0] == "Entry not found N for dictionary N (kokku 12 sellist teadet)", "Warnings: \"Entry not found <name> for dictionary\" with a different name every time is one line too (" + string.Join(" | ", mergedEntries) + ")");
        var mergedEn = (List<string>)typeof(DwgConversionService).GetMethod("MergeRepeated", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { list, "en" })!;
        if (English) check(mergedEn[0].EndsWith("(40 such messages in all)"), "Warnings: ... and in English (" + mergedEn[0] + ")");
    }

    // ── D2: touching contours ────────────────────────────────────────────────
    void TouchingContours(Action<bool, string> check)
    {
        var outer = Square(0, 0, 100, 100);
        // a hole whose corner lies on the outline (its first vertex is the touching one)
        var holeOnEdge = new List<Point2D> { new(0, 40), new(20, 30), new(30, 50), new(10, 60) };
        var problem = DrawingContours.Check(new[] { outer, holeOnEdge }, out int touches);
        check(problem == null && touches == 1, $"D2: a hole that touches the outline at one point can be made into parts ({touches} touching pair)");
        var parts = DrawingContours.MakeParts(new[] { outer, holeOnEdge }, 100, "touch", out int made);
        check(parts.Count == 1 && parts[0].Outlines.Count == 2 && made == 1, $"D2: ... and is a hole of the part, not a part of its own ({parts.Count} part, {parts.FirstOrDefault()?.Outlines.Count} outlines)");
        var partsReversed = DrawingContours.MakeParts(new[] { holeOnEdge, outer }, 100, "touch");
        check(partsReversed.Count == 1 && partsReversed[0].Outlines.Count == 2, "D2: the order of the contours does not matter");
        // a hole whose vertex is on the outline and an edge ends on another hole
        var holeInside = Square(60, 60, 10, 10);
        var inner = new List<Point2D> { new(65, 60), new(70, 65), new(65, 70), new(60, 65) };      // its corners lie on the edges of holeInside
        var chain = DrawingContours.Check(new[] { outer, holeInside, inner }, out int chainTouches);
        check(chain == null && chainTouches == 1, $"D2: touching pairs are counted once per pair ({chainTouches})");

        var crossing = DrawingContours.Check(new[] { outer, Square(80, 20, 60, 30) }, out _);
        check(crossing != null && crossing.Message.Contains("lõikuvad") && crossing.GetType() == typeof(ArgumentException), "D2: contours that cross are still refused (" + crossing?.Message + ")");
        var sharedEdge = DrawingContours.Check(new[] { outer, Square(100, 20, 30, 30) }, out _);
        check(sharedEdge != null, "D2: contours that share a stretch of line are still refused");
        var overlap = DrawingContours.Check(new[] { outer, Square(100, 0, 40, 40), Square(100, 0, 40, 40) }, out _);
        check(overlap != null, "D2: the same contour twice is refused");
        var cornerOnly = DrawingContours.Check(new[] { outer, Square(100, 100, 30, 30) }, out int cornerTouches);
        check(cornerOnly == null && cornerTouches == 1, "D2: two parts that meet at one corner are two parts");
        // kontroll 2.7.29: a contour can pass through another one at two vertices without a single pair of edges crossing - every contact is a point contact
        var diamondOnEdge = new List<Point2D> { new(100, 30), new(120, 50), new(100, 70), new(80, 50) };      // corners on the right edge of the plate, half inside, half outside
        var straddle = DrawingContours.Check(new[] { outer, diamondOnEdge }, out _);
        check(straddle != null && straddle.Message.Contains("lõikuvad") && Fails(() => DrawingContours.MakeParts(new[] { outer, diamondOnEdge }, 100, "x")) is ArgumentException,
            "D2: a diamond centred on the edge of the plate (two corners on the edge, half of it outside) crosses it: refused, MakeParts too (" + straddle?.Message + ")");
        var hexagon = new List<Point2D> { new(100, 50), new(60, 40), new(60, 60), new(100, 70), new(150, 60), new(150, 40) };
        check(DrawingContours.Check(new[] { outer, hexagon }, out _) != null && DrawingContours.Check(new[] { hexagon, outer }, out _) != null,
            "D2: a hexagon that starts inside the plate and leaves it through two vertices on its edge crosses it: refused in either order");
        var inscribed = DrawingContours.Check(new[] { outer, new List<Point2D> { new(50, 0), new(100, 50), new(50, 100), new(0, 50) } }, out int inscribedTouches);
        check(inscribed == null && inscribedTouches == 1, "D2: a ring all of whose corners are on the outline and that lies entirely inside is a touch, not a crossing (unchanged)");
        var tipOutside = DrawingContours.Check(new[] { outer, new List<Point2D> { new(100, 50), new(140, 40), new(140, 60) } }, out int tipTouches);
        check(tipOutside == null && tipTouches == 1, "D2: a triangle outside the plate with its tip on the edge is a touch (unchanged)");
        var bowtie = DrawingContours.Check(new[] { new List<Point2D> { new(0, 0), new(10, 10), new(10, 0), new(0, 10) } }, out _);
        check(bowtie != null, "D2: a contour that crosses itself is still refused");
        var none = DrawingContours.Check(Array.Empty<List<Point2D>>(), out _);
        check(none != null && none.Message.StartsWith("Vali vähemalt"), "D2: no contours is a problem, with the usual text");
        var clean = DrawingContours.Check(new[] { outer, holeInside }, out int cleanTouches);
        check(clean == null && cleanTouches == 0, "D2: a part with a hole inside it has no touching pair");
        check(DrawingContours.RingInside(outer, holeOnEdge) && !DrawingContours.RingInside(holeOnEdge, outer) && !DrawingContours.RingInside(outer, outer) && !DrawingContours.RingInside(outer, Square(80, 20, 60, 30)),
            "D2: RingInside: a ring touching the outline is inside, the outline is not inside it, a ring is not inside itself, a crossing ring is not inside");
    }

    /// <summary>A perforated plate: an outline of 20000 vertices and 800 holes of 300 vertices each (a real drawing of this kind took two minutes to choose the principal view, because every
    /// vertex of every hole was tested against every edge of the outline).</summary>
    void PerforatedPlate(Action<bool, string> check)
    {
        List<Point2D> Circle(double cx, double cy, double r, int n) => Enumerable.Range(0, n).Select(i => new Point2D(cx + r * Math.Cos(2 * Math.PI * i / n), cy + r * Math.Sin(2 * Math.PI * i / n))).ToList();
        var outline = Circle(0, 0, 5000, 20000);
        var holes = new List<List<Point2D>>();
        for (int gx = -14; gx <= 14 && holes.Count < 800; gx++)
            for (int gy = -14; gy <= 14 && holes.Count < 800; gy++)
                if (Math.Sqrt(gx * gx + gy * gy) < 13) holes.Add(Circle(gx * 300, gy * 300, 40, 300));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int inside = holes.Count(h => DrawingContours.RingInside(outline, h));
        long ms = clock.ElapsedMilliseconds;
        check(inside == holes.Count && ms < 5000, $"D3: {holes.Count} holes of 300 vertices inside an outline of 20000 vertices are found inside in {ms} ms (every vertex against every edge took minutes)");
        var outside = Circle(9000, 0, 40, 300);
        check(!DrawingContours.RingInside(outline, outside), "D3: a ring that lies outside is not inside");
    }
}
