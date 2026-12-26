using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using ACadSharp.Objects;
using CSMath;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.29 (DWG puhastaja parandused). A survey of 4736 real drawings showed that 98.7 % of the rows of the batch cleaner were red. Every check here reproduces one of the
/// mechanisms with a synthetic drawing (ACadSharp builds the document, nothing of the customer is used):
/// <list type="bullet">
/// <item>W1: the DXF writer reports the objects it cannot write (VisualStyle, ProxyObject, DimensionAssociation ...) as "Object not implemented"; the conversion took that for an error.
/// ACadSharp's own DWG writer does not write such objects, so <see cref="DwgConversionService.AfterReadHook"/> adds them to the document right after it was read.</item>
/// <item>W2: proxy and table entities are skipped with a warning, regions and 3D solids are refused with a text that names them.</item>
/// <item>R1/R2: table entries that exist twice and AutoCAD Mechanical part lists in the reader's notices are no reason to refuse a file.</item>
/// <item>D2/D3: contours that only touch each other at a point make parts; a crossing, or a shared stretch of line, does not; a drawing without a paper frame whose contours cross or
/// touch gets the principal view chosen (a guess, yellow) and the other outer contours as view candidates; selected contours that cannot be made into parts give a yellow row that
/// sends the operator to the single cleaner, not a red error.</item>
/// <item>D4: a drawing made of block references whose block contains a contour that crosses the part.</item>
/// <item>The same warning with only its handle different is merged into one line with a count.</item>
/// </list>
/// </summary>
sealed class DwgRepairs2729Smoke : ISmokeSection
{
    public string Title => "DWG cleaner 2729 repairs: objects the writer cannot write, touching contours, drawings without a frame, contour problems in the table";

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    public void Run(SmokeContext ctx)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-dwg2729-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var oldHook = DwgConversionService.AfterReadHook; var oldChild = DwgConversionService.ChildExecutable;
        var oldLanguage = SharedState.Settings?.Language ?? "et";
        try
        {
            DwgConversionService.ChildExecutable = null;       // in-process: the hook below lives in this process
            Writer(ctx.Check, dir);
            Notices(ctx.Check);
            TouchingContours(ctx.Check);
            PerforatedPlate(ctx.Check);
            NoFrame(ctx.Check, dir);
            BlockViews(ctx.Check, dir);
            BatchRows(ctx, dir);
        }
        finally
        {
            DwgConversionService.AfterReadHook = oldHook; DwgConversionService.ChildExecutable = oldChild;
            if (SharedState.Settings != null) SharedState.Settings.Language = oldLanguage;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── helpers ──────────────────────────────────────────────────────────────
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
        check(proxyWarningEn.Contains("skipped 2 proxy or table entities") && !EstonianLetters.IsMatch(proxyWarningEn), "W2: ... and in English (\"" + proxyWarningEn + "\")");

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
        check(regionEn == null && regionWarningEn.Contains("3D or region objects") && !EstonianLetters.IsMatch(regionWarningEn), "W2: ... in English (" + (regionEn?.Message ?? regionWarningEn) + ")");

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
        try { using var stream = new FileStream(AppLogger.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var reader = new StreamReader(stream); return reader.ReadToEnd(); }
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

        var list = Enumerable.Range(1, 40).Select(i => "Invalid entity ACadSharp.Entities.Wipeout with handle " + (1000 + i)).Concat(new[] { "Fewer than three of a kind 1", "Fewer than three of a kind 2", "Something else" }).ToList();
        var merged = (List<string>)typeof(DwgConversionService).GetMethod("MergeRepeated", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { list, "et" })!;
        check(merged.Count == 4 && merged[0] == "Invalid entity ACadSharp.Entities.Wipeout with handle N (kokku 40 sellist teadet)" && merged.Contains("Fewer than three of a kind 1") && merged.Contains("Something else"),
            "Warnings: 40 warnings that differ only in a handle are one line with a count; fewer than three are kept (" + string.Join(" | ", merged) + ")");
        var entries = Enumerable.Range(1, 12).Select(i => $"Entry not found layer-state-{i}$name{i} for dictionary |{i}").ToList();
        var mergedEntries = (List<string>)typeof(DwgConversionService).GetMethod("MergeRepeated", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { entries, "et" })!;
        check(mergedEntries.Count == 1 && mergedEntries[0] == "Entry not found N for dictionary N (kokku 12 sellist teadet)", "Warnings: \"Entry not found <name> for dictionary\" with a different name every time is one line too (" + string.Join(" | ", mergedEntries) + ")");
        var mergedEn = (List<string>)typeof(DwgConversionService).GetMethod("MergeRepeated", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { list, "en" })!;
        check(mergedEn[0].EndsWith("(40 such messages in all)"), "Warnings: ... and in English (" + mergedEn[0] + ")");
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

    // ── D3: a drawing without a paper frame ──────────────────────────────────
    /// <summary>Two outlines drawn side by side that touch at one corner (no sheet): the part and a second view of a similar size, or a small side view.</summary>
    static string TwoViews(string dir, string name, double w2, double h2, bool dimensioned)
    {
        var doc = NewDoc();
        if (dimensioned) PartView(doc, 1, 100, 50, 0, 0, "A");
        else { Rect(doc, 0, 0, 100, 50); Hole(doc, 50, 25, 5); }
        // the second outline starts in the upper right corner of the first
        Rect(doc, 100, 50, w2, h2);
        return Write(doc, Path.Combine(dir, name + ".dwg"));
    }

    void NoFrame(Action<bool, string> check, string dir)
    {
        // the side view is small: the principal view is clear, the drawing has no sheet and the contours touch
        var small = Analyze(TwoViews(dir, "nf-small", 30, 20, dimensioned: true), Path.Combine(dir, "w-small"));
        var smallSel = small.Contours.Where(c => c.Selected).ToList();
        double sw = smallSel.SelectMany(c => c.Points).Max(p => p.X) - smallSel.SelectMany(c => c.Points).Min(p => p.X);
        check(small.Stats.ContainsKey("selection_guess") && small.Sheet == null && !small.Stats.ContainsKey("frame_removed") && smallSel.Count == 2 && Near(sw, 100, .01) && small.ViewCandidates.Count == 0,
            $"D3: no frame and touching contours: the principal view (100 wide, with its hole) is selected, the side view is not, the choice is marked as a guess ({smallSel.Count} contours selected, width {sw:0.##})");
        var smallRow = new BatchDrawingRow { FilePath = "nf-small.dwg" }; smallRow.Apply(small);
        check(smallRow.Level == BatchRowLevel.Attention && smallRow.SelectionGuessed && !smallRow.NeedsContourChoice && !smallRow.NeedsViewChoice && smallRow.Status.Contains("Paberiraami ei leitud") && smallRow.Status.Contains("1 detaili"),
            $"D3: the row is orange (a DWG without a frame, 2.7.31), says that the frame was not found and that the choice is a guess, and makes one part ({smallRow.Level}: {smallRow.Status})");

        // the second view is nearly as large: the program cannot know which one is the part - the operator chooses (blue)
        var rival = Analyze(TwoViews(dir, "nf-rival", 90, 45, dimensioned: false), Path.Combine(dir, "w-rival"));
        check(rival.ViewCandidates.Count == 2 && rival.ViewChoiceOpen && rival.Stats.ContainsKey("selection_guess"),
            $"D3: two outlines of a similar size without a frame are two view candidates and the choice is open ({rival.ViewCandidates.Count} candidates)");
        var rivalRow = new BatchDrawingRow { FilePath = "nf-rival.dwg" }; rivalRow.Apply(rival);
        check(rivalRow.Level == BatchRowLevel.Choose && rivalRow.NeedsViewChoice, "D3: ... and the row is blue");
        rivalRow.ChooseView(rival.ViewCandidates.FindIndex(v => Near(v.DrawnWidth, 90, .01)));
        check(!rivalRow.NeedsViewChoice && !rivalRow.SelectionGuessed && Near(rivalRow.SourceWidth, 90, .01) && !rival.Stats.ContainsKey("selection_guess"),
            $"D3: after the operator's choice the selection is no guess any more (width {rivalRow.SourceWidth:0.##})");

        // a frame with a binding margin (277 × 190, proportion 1.46: outside the ±.04 of an A-series sheet) whose title block shares two edges with it: the usual frame search finds nothing,
        // "all contours" cannot be parts (shared lines), and the guess used to take the sheet itself for the part (the contours are given by hand: what the importer makes of shared edges is another matter)
        PreparedContour Ring(int id, List<Point2D> points) => new() { Id = id, Parent = -1, Selected = true, Points = points, Area = Math.Abs(NestGeometry.Area(points)) };
        var marginDrawing = new PreparedDrawing { Input = "margin.dxf" };
        marginDrawing.Contours.Add(Ring(0, Square(-20, -20, 277, 190)));       // the frame, proportion 1.458
        marginDrawing.Contours.Add(Ring(1, Square(157, -20, 100, 30)));         // the title block on the frame's lower right corner, sharing two edges with it
        marginDrawing.Contours.Add(Ring(2, Square(0, 10, 100, 50)));            // the part
        marginDrawing.Contours.Add(Ring(3, Square(40, 25, 10, 10)));            // its hole
        check(!DrawingContourSelection.Apply(marginDrawing, null, "et") && DrawingContours.Check(marginDrawing.Contours.Select(c => c.Points), out _) != null,
            "D3: fixture - the usual frame search finds no frame for a 277 × 190 sheet and the contours of the whole drawing cannot be parts");
        bool relaxed = DrawingContourSelection.Apply(marginDrawing, null, "et", guessWithoutFrame: true);
        var marginSel = marginDrawing.Contours.Where(c => c.Selected).Select(c => c.Id).OrderBy(i => i).ToList();
        check(relaxed && marginDrawing.Sheet is { } sheet && Near(sheet.Width, 277, .01) && marginSel.SequenceEqual(new[] { 2, 3 }) && marginDrawing.Stats.ContainsKey("frame_removed") && marginDrawing.Stats.ContainsKey("selection_guess"),
            $"D3: a frame with a binding margin is recognised as the sheet when the whole drawing does not make parts: the part is the 100 wide view and its hole ({string.Join(",", marginSel)}, sheet {marginDrawing.Sheet?.Width:0.#}), the choice is marked as a guess");
        check((marginDrawing.Stats["selection_note"].GetString() ?? "").Contains("Leheraam eemaldatud") && !marginDrawing.Contours.Any(c => c.Id == 0), "D3: the note says that the frame was removed and the frame is no contour to choose from");
        var plate = new PreparedDrawing { Input = "plate.dxf" };
        plate.Contours.Add(Ring(0, Square(0, 0, 140, 100)));
        plate.Contours.Add(Ring(1, Square(0, 40, 10, 10)));                    // a hole on the edge
        plate.Contours.Add(Ring(2, Square(60, 40, 10, 10))); plate.Contours.Add(Ring(3, Square(100, 40, 10, 10)));
        bool plateFramed = DrawingContourSelection.Apply(plate, null, "et", guessWithoutFrame: true);
        check(plateFramed && plate.Sheet == null && !plate.Stats.ContainsKey("frame_removed") && plate.Contours.Count(c => c.Selected) == 4 && plate.Contours.Count == 4,
            "D3: a plate of the same proportion whose holes are small is not taken for a sheet: no view lies inside it (the plate stays the part)");

        // control: contours that lie apart from each other are still all parts (a drawing with several parts): no guess
        var doc = NewDoc();
        Rect(doc, 0, 0, 100, 50); Rect(doc, 200, 0, 60, 30); Rect(doc, 400, 0, 40, 40);
        var apart = Analyze(Write(doc, Path.Combine(dir, "nf-apart.dwg")), Path.Combine(dir, "w-apart"));
        var apartRow = new BatchDrawingRow { FilePath = "nf-apart.dwg" }; apartRow.Apply(apart);
        check(!apart.Stats.ContainsKey("selection_guess") && apart.Contours.Count(c => c.Selected) == 3 && apartRow.Status.Contains("3 detaili") && apartRow.Level == BatchRowLevel.Ok,
            $"D3: three parts that lie apart are three parts, as before; the drawing holds nothing but the parts, so the frameless DWG is green (2.7.34; orange in 2.7.31) ({apartRow.Level}: {apartRow.Status})");

        // kontroll 2.7.29 (found in the real corpus, 2 of 300 sampled green rows): a sheet border of a proportion outside the A series (1385 × 950 = 1.46) with four marks that touch it, and a
        // plate of the proportion of a sheet (430 × 310 = 1.39) with small holes. The usual frame search takes the plate for the sheet and finds no principal view inside it, the guess gives
        // up for the same reason, and all contours stay selected. "Touching is no error" then turned this into a green row of 13 "parts" (the border, the marks, the holes ...) that
        // "Märgi kõik kasutatavad" ticked. The row is yellow and is left for the operator.
        var docB = NewDoc();
        Rect(docB, 0, 0, 1385, 950);
        Rect(docB, 400, 400, 430, 310);
        Hole(docB, 430, 430, 8); Hole(docB, 800, 430, 8); Hole(docB, 430, 680, 8); Hole(docB, 800, 680, 8);
        var styleB = Style(docB, "SB", 1);
        Linear(docB, styleB, 0, 0, 1385, 0); Linear(docB, styleB, 1385, 0, 1385, 950, vertical: true); Linear(docB, styleB, 0, 475, 692, 475, offset: -8);
        Triangle(docB, -25, 465, 0, 475, -25, 485); Triangle(docB, 1410, 465, 1385, 475, 1410, 485);
        Triangle(docB, 682, 975, 692, 950, 702, 975); Triangle(docB, 682, -25, 692, 0, 702, -25);
        var border = Analyze(Write(docB, Path.Combine(dir, "nf-border.dwg")), Path.Combine(dir, "w-border"));
        var borderRow = new BatchDrawingRow { FilePath = "nf-border.dwg" }; borderRow.Apply(border);
        var borderProblem = DrawingContours.Check(border.Contours.Select(c => c.Points), out int borderTouches);
        check(border.Contours.Count(c => c.Selected) == border.Contours.Count && border.Contours.Count >= 10 && borderProblem == null && borderTouches > 0,
            $"D3: fixture - the guess finds no principal view, all {border.Contours.Count(c => c.Selected)} contours stay selected, and the marks touch the border ({borderTouches} touching pairs)");
        check(borderRow.SelectionGuessed && borderRow.Level == BatchRowLevel.Attention && !borderRow.Reviewed && borderRow.Status.Contains("Paberiraami ei leitud"),
            $"D3: all contours selected although they touch each other and no frame was recognised: the row is orange (no frame, 2.7.31) and a guess ({borderRow.Level}: {borderRow.Status.Substring(0, Math.Min(150, borderRow.Status.Length))})");
        var borderWindow = new DrawingBatchPreparationWindow();
        ((ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows", Flags)!.GetValue(borderWindow)!).Add(borderRow);
        typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", Flags)!.Invoke(borderWindow, new object[] { true });
        check(!borderRow.Reviewed, "D3: \"tick all\" leaves that row for the operator");
        var borderEn = BatchDrawingRow.Compute(Analyze(Path.Combine(dir, "nf-border.dwg"), Path.Combine(dir, "w-border-en"), "en"), "en");
        check(borderEn.Level == BatchRowLevel.Attention && borderEn.Status.Contains("No paper frame was found and no principal view could be chosen") && !EstonianLetters.IsMatch(borderEn.Status.Replace("×", "")),
            "D3: ... and says so in English (" + borderEn.Status.Substring(0, Math.Min(150, borderEn.Status.Length)) + ")");

        // English view of the guess
        var english = Analyze(TwoViews(dir, "nf-en", 30, 20, dimensioned: true), Path.Combine(dir, "w-small-en"), "en");
        var englishRow = BatchDrawingRow.Compute(english, "en");
        check(englishRow.Status.Contains("No paper frame was found") && !EstonianLetters.IsMatch(englishRow.Status.Replace("×", "")) && englishRow.Level == BatchRowLevel.Attention,
            "D3: the English row says it in English (" + englishRow.Status.Substring(0, Math.Min(160, englishRow.Status.Length)) + ")");
    }

    // ── D4: a view drawn as a block reference whose block holds a contour that crosses the part ──
    void BlockViews(Action<bool, string> check, string dir)
    {
        var doc = NewDoc();
        var block = new BlockRecord("VIEW_A");
        block.Entities.Add(Closed(0, 0, 100, 50));
        block.Entities.Add(Closed(40, 20, 10, 10));           // a hole
        block.Entities.Add(Closed(80, 10, 60, 20));           // a drawing symbol (centre-line cell, dimension frame) that crosses the right edge of the part
        doc.BlockRecords.Add(block);
        doc.Entities.Add(new Insert(block) { InsertPoint = P(0, 0) });
        string path = Write(doc, Path.Combine(dir, "d4.dwg"));
        // ACadSharp's reader of the importer turns the crossing outlines into the faces of their arrangement (the union 140 × 50, the lens 20 × 20, the hole 10 × 10): the old code
        // refused the file ("välispiir lahti / kontuurid lõikuvad", no frame) without offering any of them.
        var d = Analyze(path, Path.Combine(dir, "w-d4"));
        var selected = d.Contours.Where(c => c.Selected).ToList();
        check(d.Contours.Count == 3 && selected.Count >= 1 && d.Stats.ContainsKey("selection_guess") && d.Sheet == null,
            $"D4: a block reference whose contents cross each other is not refused any more: the candidates are offered and the selection is marked as a guess ({d.Contours.Count} candidates, {selected.Count} selected)");
        var row = new BatchDrawingRow { FilePath = "d4.dwg" }; row.Apply(d);
        check(row.Level == BatchRowLevel.Attention && row.SelectionGuessed && !row.NeedsViewChoice && row.Status.Contains("Paberiraami ei leitud"),
            $"D4: the row is orange (no frame, 2.7.31) and is left unticked until the operator looks ({row.Level}, {row.SizeText})");
        check(Fails(() => BatchDrawingRow.Compute(d, "et")) == null, "D4: and the row can be computed (no exception)");

        // the same two outlines as plain closed polylines (not in a block), and one that crosses a view of a similar size: the old code refused these too
        var doc2 = NewDoc();
        doc2.Entities.Add(Closed(0, 0, 100, 50)); doc2.Entities.Add(Closed(80, 10, 60, 20));
        var d2 = Analyze(Write(doc2, Path.Combine(dir, "d4b.dwg")), Path.Combine(dir, "w-d4b"));
        check(d2.Contours.Count >= 2 && d2.Stats.ContainsKey("selection_guess"), $"D4: two overlapping outlines without a block or a frame are offered as well ({d2.Contours.Count} candidates)");

        // centre lines that run through the outline (open lines beyond the contours, INCOMPLETE_GEOMETRY): the part is the outline with its hole, as before
        var doc3 = NewDoc();
        var block3 = new BlockRecord("VIEW_B");
        block3.Entities.Add(Closed(0, 0, 100, 50));
        block3.Entities.Add(new ACadSharp.Entities.Circle { Center = P(50, 25), Radius = 8 });
        block3.Entities.Add(new Line { StartPoint = P(-10, 25), EndPoint = P(110, 25) });
        block3.Entities.Add(new Line { StartPoint = P(50, -10), EndPoint = P(50, 60) });
        doc3.BlockRecords.Add(block3);
        doc3.Entities.Add(new Insert(block3) { InsertPoint = P(0, 0) });
        var d3 = Analyze(Write(doc3, Path.Combine(dir, "d4c.dwg")), Path.Combine(dir, "w-d4c"));
        var sel3 = d3.Contours.Where(c => c.Selected).ToList();
        check(d3.Contours.Count == 2 && sel3.Count == 2 && !d3.Stats.ContainsKey("selection_guess") && Near(sel3.SelectMany(c => c.Points).Max(p => p.X) - sel3.SelectMany(c => c.Points).Min(p => p.X), 100, .01),
            "D4: centre lines through a block view change nothing: the outline with its hole, no guess");
    }

    static LwPolyline Triangle(CadDocument doc, double x1, double y1, double x2, double y2, double x3, double y3)
    {
        var pl = new LwPolyline { IsClosed = true };
        pl.Vertices.Add(new LwPolyline.Vertex(new XY(x1, y1))); pl.Vertices.Add(new LwPolyline.Vertex(new XY(x2, y2))); pl.Vertices.Add(new LwPolyline.Vertex(new XY(x3, y3)));
        doc.Entities.Add(pl);
        return pl;
    }

    static LwPolyline Closed(double x, double y, double w, double h)
    {
        var pl = new LwPolyline { IsClosed = true };
        pl.Vertices.Add(new LwPolyline.Vertex(new XY(x, y))); pl.Vertices.Add(new LwPolyline.Vertex(new XY(x + w, y)));
        pl.Vertices.Add(new LwPolyline.Vertex(new XY(x + w, y + h))); pl.Vertices.Add(new LwPolyline.Vertex(new XY(x, y + h)));
        return pl;
    }

    // ── the table: contour problems are a yellow row, not an exception ───────
    static PreparedDrawing Crossing()
    {
        var drawing = new PreparedDrawing { Input = "crossing.dxf" };
        drawing.Stats["units_known"] = JsonSerializer.SerializeToElement(true);
        drawing.Contours.Add(new PreparedContour { Id = 0, Parent = -1, Selected = true, Area = 5000, Points = Square(0, 0, 100, 50) });
        drawing.Contours.Add(new PreparedContour { Id = 1, Parent = -1, Selected = true, Area = 1200, Points = Square(80, 20, 60, 20) });
        return drawing;
    }

    void BatchRows(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        foreach (string language in new[] { "et", "en" })
        {
            if (SharedState.Settings != null) SharedState.Settings.Language = language;
            var drawing = Crossing();
            BatchDrawingRow.Analysis? analysis = null;
            var thrown = Fails(() => analysis = BatchDrawingRow.Compute(drawing, language));
            check(thrown == null && analysis != null, $"[{language}] D2: selected contours that cross each other do not make Compute throw" + (thrown == null ? "" : " - " + thrown.Message));
            if (analysis == null) continue;
            var row = new BatchDrawingRow { FilePath = "crossing.dxf" };
            string? rejected = null; row.Rejected += (_, m) => rejected = m;
            row.Assign(analysis);
            bool et = language == "et";
            check(row.Level == BatchRowLevel.Warn && row.NeedsContourChoice && row.ContourProblem.Length > 0 && (et ? row.Status.StartsWith("VAJAB KONTUURIDE VALIKUT") : row.Status.StartsWith("CONTOURS MUST BE CHOSEN")),
                $"[{language}] D2: the row is yellow and asks for the contours to be chosen in the single cleaner ({row.Status.Substring(0, Math.Min(150, row.Status.Length))})");
            check(et || (!EstonianLetters.IsMatch(row.Status.Replace("×", "")) && !EstonianLetters.IsMatch(row.Detail.Replace("×", ""))), $"[{language}] D2: the English row has no Estonian letters");
            row.Reviewed = true;
            check(!row.Reviewed && rejected != null && rejected.Contains("crossing.dxf") && (et ? rejected.Contains("üksikpuhastajas") : rejected.Contains("single cleaner")),
                $"[{language}] D2: it cannot be ticked - the row says why ({rejected})");

            // the single cleaner's confirmation takes the row over
            var part = DrawingContours.MakeParts(new[] { Square(0, 0, 100, 50) }, 100, "ok");
            row.Confirm(part);
            check(!row.NeedsContourChoice && row.Reviewed && row.Level == BatchRowLevel.Ok, $"[{language}] D2: after the operator confirmed the contours in the single cleaner the row is an ordinary confirmed row");
        }
        if (SharedState.Settings != null) SharedState.Settings.Language = "et";

        // "Märgi kõik kasutatavad": rows with a contour problem and rows with a guessed selection are left for the operator; the status line names them
        var problem = new BatchDrawingRow { FilePath = "p.dxf" }; problem.Assign(BatchDrawingRow.Compute(Crossing(), "et"));
        var guessDrawing = Analyze(TwoViews(dir, "br-guess", 30, 20, dimensioned: true), Path.Combine(dir, "w-br-guess"));
        var guess = new BatchDrawingRow { FilePath = "g.dwg" }; guess.Apply(guessDrawing);
        var ordinaryDrawing = Analyze(PartDwg(dir, "br-ok"), Path.Combine(dir, "w-br-ok"));
        var ordinary = new BatchDrawingRow { FilePath = "o.dwg" }; ordinary.Apply(ordinaryDrawing);
        foreach (string language in new[] { "et", "en" })
        {
            if (SharedState.Settings != null) SharedState.Settings.Language = language;
            var window = new DrawingBatchPreparationWindow();
            var rows = (ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows", Flags)!.GetValue(window)!;
            var status = (System.Windows.Controls.TextBlock)typeof(DrawingBatchPreparationWindow).GetField("status", Flags)!.GetValue(window)!;
            rows.Add(problem); rows.Add(guess); rows.Add(ordinary);
            typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", Flags)!.Invoke(window, new object[] { true });
            bool et = language == "et";
            check(!problem.Reviewed && !guess.Reviewed && ordinary.Reviewed, $"[{language}] D3: \"tick all\" ticks the ordinary row only, not the contour problem and not the guess");
            // 2.7.31: the guessed row is a DWG without a frame, so it is orange and counted as such
            check(status.Text.Contains("1/3") && (et ? status.Text.Contains("ei saa detailideks teha") && status.Text.Contains("1 on oranžid") : status.Text.Contains("cannot be made into parts") && status.Text.Contains("1 are orange")),
                $"[{language}] D3: the status line names both kinds of rows ({status.Text})");
            check(et || !EstonianLetters.IsMatch(status.Text.Replace("×", "")), $"[{language}] D3: the English status line has no Estonian letters");
            problem.Reviewed = false; guess.Reviewed = false; ordinary.Reviewed = false;
        }
        if (SharedState.Settings != null) SharedState.Settings.Language = "et";
        guess.Reviewed = true;
        check(guess.Reviewed, "D3: a guessed row can be ticked by the operator on purpose");
    }
}
