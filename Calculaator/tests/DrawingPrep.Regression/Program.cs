using System.Diagnostics;
using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using netDxf;
using netDxf.Entities;

// DrawingPrep T2: --cleaner-checks ja --write-prep-fixtures (vt Cleaner/); ilma liputa jookseb Calculaatori DXF-impordi komplekt nagu originaalis.
if (args.Length == 1 && args[0] == "--document-checks") return DocumentChecks.Run();
if (args.Length == 1 && args[0] == "--role-checks") return RoleChecks.Run();
if (args.Length == 1 && args[0] == "--cleaner-checks") return CleanerChecks.Run();
if (args.Length == 2 && args[0] == "--write-prep-fixtures") return PrepFixtures.Write(args[1]);
if (args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal)) { Console.Error.WriteLine("Tundmatu lipp või puudulikud argumendid: " + string.Join(' ', args)); return 2; }

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }
bool Near(double actual, double expected, double relTol, double absTol = 0.05)
    => Math.Abs(actual - expected) <= Math.Max(absTol, Math.Abs(expected) * relTol);
bool Has(DxfParseResult r, string code) => r.Diagnostics.Any(d => d.Code == code);

// E4 (2.7.30): juurkaust leitakse ülespoole otsides (kaust, kus on examples/drawing_preparation): sama fail töötab Calculaatori ja korrastaja kaustapuus.
string? probeRoot = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
while (probeRoot != null && !Directory.Exists(Path.Combine(probeRoot, "examples", "drawing_preparation"))) probeRoot = Path.GetDirectoryName(probeRoot);
string root = probeRoot ?? throw new DirectoryNotFoundException("examples/drawing_preparation puudub testi kaustapuust.");
// Fixtures go to a directory of this process alone: two runs from different worktrees used to delete each other's files
// in the shared %TEMP%\dxf_import_fixtures. "using" removes the directory at the end, also when a check throws.
using var fixtureDir = new TempDir(Path.Combine(Path.GetTempPath(), "dxf_import_fixtures_" + Environment.ProcessId));
string dir = Fixtures.WriteAll(fixtureDir.Dir, Path.Combine(root, "examples", "drawing_preparation"));
Check(Path.GetFileName(dir) == "dxf_import_fixtures_" + Environment.ProcessId && Directory.Exists(dir), "fixtures are written to a per-process directory");
string F(string name) => Path.Combine(dir, name + ".dxf");
IDxfImportService svc = new DxfImportService();
// Scale must come from a linked model-space dimension, never unrelated annotation text.
string ScaleFixture(string name,string entities)
{
    string scaleDir=Path.Combine(dir,"scale-tests"); Directory.CreateDirectory(scaleDir);
    string path=Path.Combine(scaleDir,name+"-scale.dxf");
    File.WriteAllText(path,"0\nSECTION\n2\nENTITIES\n"+entities+"0\nENDSEC\n0\nEOF\n"); return path;
}
string Dim(string text,double end,int paper=0,int type=1) => FormattableString.Invariant($"0\nDIMENSION\n70\n{type}\n67\n{paper}\n1\n{text}\n13\n0\n23\n0\n14\n{end}\n24\n0\n");
var tenfold=DxfDimensionScaleService.Analyze(ScaleFixture("tenfold",Dim("100 mm",10)+Dim("200",20)));
Check(tenfold.SuggestedScale==10&&tenfold.EvidenceCount==2&&!tenfold.Conflict,"linked 100/10 and 200/20 dimensions suggest scale ten");
var conflicting=DxfDimensionScaleService.Analyze(ScaleFixture("conflicting",Dim("100",10)+Dim("100",20)));
Check(conflicting.Conflict&&conflicting.SuggestedScale==null,"conflicting dimensions do not produce a scale");
var paper=DxfDimensionScaleService.Analyze(ScaleFixture("paper",Dim("100",10,1)));
Check(paper.SuggestedScale==null,"paper-space dimensions never scale model-space contours");
var angle=DxfDimensionScaleService.Analyze(ScaleFixture("angular",Dim("100",10,0,2)));
Check(angle.SuggestedScale==null,"angular dimensions are not length evidence");
var tolerance=DxfDimensionScaleService.Analyze(ScaleFixture("tolerance",Dim("100 +/- 1",10)));
Check(tolerance.SuggestedScale==null,"ambiguous tolerance text requires manual review");
var freeText=DxfDimensionScaleService.Analyze(ScaleFixture("text","0\nTEXT\n1\n100\n10\n0\n20\n0\n"));
Check(freeText.SuggestedScale==null,"unlinked number annotation cannot alter scale");
using(var cancelScale=new CancellationTokenSource())
{
    cancelScale.Cancel(); bool canceled=false;
    try { DxfDimensionScaleService.Analyze(ScaleFixture("cancel",Dim("100",10)),cancelScale.Token); } catch(OperationCanceledException) { canceled=true; }
    Check(canceled,"dimension analysis respects cancellation");
}
// 2.7.27 (ülevaatus): mõõdutõendite puhtad kontrollid (tekstireeglid, DXF-i tõendid, mõõdu asukoht) eraldi failis.
DimensionEvidenceChecks.Run(Check, Path.Combine(dir, "evidence-tests"));
// 2.7.27 viimistlus: a DXF / BOX open in a CAD program (write handle) imports; a file the other program really locks gets one clear message, per file.
await LockedFileChecks.Run(Check, dir, Path.Combine(dir, "locked-tests"), svc);
var results = new Dictionary<string, DxfParseResult>();

// ── Measurement table (area = SourceMeta AreaMm2, perimeter = cut length, rings = closed outlines) ──
Console.WriteLine("fixture | W x H | perimeter | area | nest net area | rings/open | pierce | status | ms | true W x H | true perimeter | true area");
foreach (var file in Directory.GetFiles(dir, "*.dxf").OrderBy(f => f))
{
    string name = Path.GetFileNameWithoutExtension(file);
    var sw = Stopwatch.StartNew();
    try
    {
        var r = await svc.ParseAsync(file);
        sw.Stop();
        results[name] = r;
        var p = r.Part;
        string nest; try { nest = NestGeometry.NetArea(p).ToString("0.##"); } catch (Exception ex) { nest = "THROWS " + ex.Message; }
        string truth = Fixtures.Truth.TryGetValue(name, out var t) ? $"{t.W:0.##} x {t.H:0.##} | {t.Perimeter:0.##} | {t.Area:0.##}" : "- | - | -";
        Console.WriteLine($"{name} | {p.WidthMm:0.##} x {p.HeightMm:0.##} | {p.PerimeterMm:0.##} | {p.SourceMeta["AreaMm2"]} | {nest} | {p.SourceMeta["ClosedContourCount"]}/{p.SourceMeta["OpenContourCount"]} | {p.PierceCount} | {p.SourceMeta["import_status"]} [{string.Join(",", r.Diagnostics.Select(d => d.Code))}] | {sw.ElapsedMilliseconds} | {truth}");
    }
    catch (Exception ex) { Console.WriteLine($"{name} | ERROR {ex.GetType().Name}: {ex.Message}"); }
}
Console.WriteLine();

// ── True geometry on every fixture with a known answer ──
foreach (var (name, t) in Fixtures.Truth)
{
    var r = results[name];
    var p = r.Part;
    double area = (double)p.SourceMeta["AreaMm2"];
    Check(Near(p.WidthMm, t.W, 0.001) && Near(p.HeightMm, t.H, 0.001), $"{name}: size {p.WidthMm:0.##} x {p.HeightMm:0.##} = {t.W:0.##} x {t.H:0.##}");
    Check(Near(area, t.Area, 0.003), $"{name}: area {area:0.##} ≈ {t.Area:0.##}");
    Check(Near(p.PerimeterMm, t.Perimeter, 0.002), $"{name}: perimeter {p.PerimeterMm:0.##} ≈ {t.Perimeter:0.##}");
    Check((int)p.SourceMeta["ClosedContourCount"] == t.Closed, $"{name}: {t.Closed} closed contour(s)");
    var shape = NestGeometry.Build(p, 0, true, true);
    Check(Near(NestGeometry.NetArea(p), t.Area, 0.003), $"{name}: nesting shape has the true net area");
    Check(Near(shape.Width, t.W, 0.001) && Near(shape.Height, t.H, 0.001), $"{name}: nesting shape has the true size");
}

// ── Contour areas (LTT class by TruTops rule area): shoelace per closed contour; outers − holes = the part area ──
foreach (var (name, r) in results)
{
    var p = r.Part;
    if (p.Outlines.Count == 0 || p.Contours.Count == 0) continue;
    double net = p.Contours.Where(c => !c.IsOpen).Sum(c => c.IsOuter ? c.AreaMm2 : -c.AreaMm2);
    Check(p.Contours.Where(c => !c.IsOpen).All(c => c.AreaMm2 > 0) && p.Contours.Where(c => c.IsOpen).All(c => c.AreaMm2 == 0) && Near(net, (double)p.SourceMeta["AreaMm2"], 1e-6, 0.01),
        $"{name}: contour areas (outers − holes = {net:0.##} mm²) match the part area");
}
var rectPart = results["duplicate_overlap"].Part;
Check(rectPart.Contours.Count == 1 && rectPart.Contours[0].IsOuter && Near(rectPart.Contours[0].AreaMm2, 5000, 1e-9), "rectangle 100 x 50: contour AreaMm2 = 5000");
var samplePart = results["sample_with_dimensions"].Part;
Check(samplePart.Contours.Count == 2 && Near(samplePart.Contours.Single(c => c.IsOuter).AreaMm2, 8400, 0.003) && Near(samplePart.Contours.Single(c => !c.IsOuter).AreaMm2, Math.PI * 100, 0.003),
    "repo example: outer contour 8400 mm², Ø20 hole 314 mm²");

// ── Bulges, curves, blocks ──
Check(results["bulge_stadium"].Part.Outlines.Count == 1 && results["bulge_stadium"].Part.Outlines[0].Count > 50, "bulge arcs are tessellated, not chords");
Check(results["bulge_stadium"].Part.SourceMeta["import_status"].Equals("ok"), "clean mm file imports without findings");
var arch = results["spline_arch"].Part.Outlines[0];
Check(arch.Max(q => q.Y) is > 67.4 and <= 67.5 + 1e-9, "spline evaluated on the curve (apex 67.5), not the control polygon (90)");
Check(results["insert_nested"].Part.Outlines.Count == 3, "nested INSERT: plate and both holes exploded");
Check(!Has(results["block_only_plate"], "NO_CLOSED_CONTOUR") && results["block_only_plate"].Part.WidthMm == 300, "block-only file is not a 100 x 100 placeholder");
Check(results["r14_lwpoly_insert"].Part.Outlines.Count == 2 && Has(results["r14_lwpoly_insert"], "OLD_VERSION"), "R14: LWPOLYLINE bulges and INSERT read by the ASCII reader");
Check(Has(results["r14_unsupported"], "UNSUPPORTED_ENTITY") && results["r14_unsupported"].Diagnostics.Any(d => d.Message.Contains("REGION")), "R14: unsupported REGION reported, not dropped");

// ── Layers, duplicates, gaps, open contours ──
var layers = results["layers_dim_bend"];
string excluded = layers.Diagnostics.First(d => d.Code == "LAYER_EXCLUDED").Message;
Check(new[] { "DIM", "BENDLINE", "Z-DIMENSIONS", "RAAM" }.All(excluded.Contains), "dimension, bend and frame layers excluded and listed");
Check(Has(layers, "LAYER_HIDDEN") && Has(layers, "IGNORED_ENTITIES") && !layers.NeedsAttention, "hidden layer and TEXT reported as info only");
var bend0 = results["bend_on_layer0"];
Check(bend0.Part.Outlines.Count == 1 && Has(bend0, "OPEN_CONTOUR") && Has(bend0, "BRANCHED_CONTOUR") && !bend0.IsBlocked,
    "bend line on layer 0: outline kept, line reported as open geometry inside");
// 2.7.33: a dashed line is a bend line or a hidden edge whatever its layer is called; it must not reach the cut length, the pierces and so Monitor.
{
    string dashDir = Path.Combine(dir, "dashed-tests"); Directory.CreateDirectory(dashDir);
    Polyline2D Plate(double w, double h) => new(new[] { new Polyline2DVertex(0, 0), new Polyline2DVertex(w, 0), new Polyline2DVertex(w, h), new Polyline2DVertex(0, h) }, true);
    async Task<DxfParseResult> Read(string name, params EntityObject[] items)
    {
        var doc = new DxfDocument(); doc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
        foreach (var item in items) doc.Entities.Add(item);
        string path = Path.Combine(dashDir, name + ".dxf"); doc.Save(path); return await svc.ParseAsync(path);
    }
    var yellow = new netDxf.Tables.Layer("YELLOW") { Linetype = netDxf.Tables.Linetype.Dashed };
    var byEntity = await Read("entity", Plate(200, 100), new Circle(new Vector2(30, 30), 5), new Line(new Vector2(100, 0), new Vector2(100, 100)) { Layer = new netDxf.Tables.Layer("YELLOW"), Linetype = netDxf.Tables.Linetype.Dashed });
    Check(Near(byEntity.Part.PerimeterMm, 600 + Math.PI * 10, 0.002) && byEntity.Part.PierceCount == 2 && Has(byEntity, "DASHED_EXCLUDED") && !Has(byEntity, "OPEN_CONTOUR") && !Has(byEntity, "BRANCHED_CONTOUR") && !byEntity.NeedsAttention,
        "dashed bend line: not in the cut length or pierces, reported");
    var byLayer = await Read("layer", Plate(200, 100), new Line(new Vector2(60, 1), new Vector2(60, 99)) { Layer = yellow }, new Line(new Vector2(140, 1), new Vector2(140, 99)) { Layer = yellow });
    Check(Near(byLayer.Part.PerimeterMm, 600, 1e-6) && byLayer.Part.PierceCount == 1 && byLayer.Diagnostics.Any(d => d.Code == "DASHED_EXCLUDED" && d.Message.Contains("2 joont, kokku 196 mm")),
        "dashed layer: the lines follow the linetype of the layer");
    var solid = await Read("solid", Plate(200, 100), new Line(new Vector2(60, 10), new Vector2(60, 90)) { Layer = new netDxf.Tables.Layer("YELLOW") });
    Check(Near(solid.Part.PerimeterMm, 680, 1e-6) && solid.Part.PierceCount == 2 && Has(solid, "OPEN_CONTOUR"), "a continuous line on the same layer stays a cut");
    var outline = Plate(200, 100); outline.Linetype = netDxf.Tables.Linetype.Dashed;
    var dashedOutline = await Read("outline", outline, new Circle(new Vector2(30, 30), 5));
    Check(Near(dashedOutline.Part.PerimeterMm, 600 + Math.PI * 10, 0.002) && dashedOutline.Part.Outlines.Count == 2 && !Has(dashedOutline, "DASHED_EXCLUDED"), "a dashed outline is still the outline of the part");
    var dashedHole = await Read("hole", Plate(200, 100), new Circle(new Vector2(100, 50), 10) { Linetype = netDxf.Tables.Linetype.Dashed });
    Check(Near(dashedHole.Part.PerimeterMm, 600, 1e-6) && dashedHole.Part.PierceCount == 1 && dashedHole.Diagnostics.Any(d => d.Code == "DASHED_CONTOUR" && d.Severity == ImportSeverity.Warning && d.Message.Contains("1 tk, kokku 62.8 mm"))
          && !Has(byEntity, "DASHED_CONTOUR") && !Has(byLayer, "DASHED_CONTOUR"), "a closed dashed contour is left out of the cut with a warning, a bend line without one");
    string old = Path.Combine(dashDir, "r12.dxf");
    string Seg(double x1, double y1, double x2, double y2, string layer) => FormattableString.Invariant($"0\nLINE\n8\n{layer}\n10\n{x1}\n20\n{y1}\n11\n{x2}\n21\n{y2}\n");
    File.WriteAllText(old, "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLAYER\n70\n1\n0\nLAYER\n2\nYELLOW\n70\n0\n62\n2\n6\nHIDDEN\n0\nENDTAB\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n"
        + Seg(0, 0, 200, 0, "WHITE") + Seg(200, 0, 200, 100, "WHITE") + Seg(200, 100, 0, 100, "WHITE") + Seg(0, 100, 0, 0, "WHITE") + Seg(50, 0, 50, 100, "YELLOW") + "0\nENDSEC\n0\nEOF\n");
    var r12 = await svc.ParseAsync(old);
    Check(Near(r12.Part.PerimeterMm, 600, 1e-6) && r12.Part.PierceCount == 1 && Has(r12, "DASHED_EXCLUDED"), "R12 file cleaned by Lehemeister (WHITE cut, YELLOW hidden): bend line is not cut");
}
Check(Has(results["duplicate_overlap"], "DUPLICATES_REMOVED") && !results["duplicate_overlap"].NeedsAttention, "duplicate and overlapping lines merged");
Check(Has(results["gaps_small"], "GAPS_CLOSED"), "0.05 mm gaps closed and reported");
Check(Has(results["overshoot_corners"], "STUBS_REMOVED") && !results["overshoot_corners"].NeedsAttention, "0.1 mm corner overshoots trimmed, not an open outline");
var open = results["open_u_inside"];
Check(open.Part.Outlines.Count == 1 && Has(open, "OPEN_CONTOUR") && !open.IsBlocked, "open U inside the plate is not a hole in nesting");
var broken = results["broken_outline"];
Check(broken.IsBlocked && Has(broken, "INCOMPLETE_GEOMETRY") && broken.Part.Outlines.Count == 0, "open outline blocks and falls back to the bounding box");
var brokenShape = NestGeometry.Build(broken.Part, 0, true, true);
Check(brokenShape.Rings.Count == 1 && Near(brokenShape.Width, 200, 0) && Near(brokenShape.Height, 100, 0), "open outline nests as its conservative box");
var sample = results["sample_with_dimensions"];
Check(sample.Part.PierceCount == 2 && sample.Diagnostics.First(d => d.Code == "LAYER_EXCLUDED").Message.Contains("DIM"), "repo example: 2 pierces, DIM layer excluded");

// ── Units: never rescaled silently ──
var inch = results["inch_header"];
Check(inch.Units!.NeedsConfirmation && !inch.Units.Confirmed && inch.Units.InsUnits == 1 && inch.IsBlocked && Has(inch, "UNITS_UNCONFIRMED"),
    "inch header needs confirmation and blocks until confirmed");
Check(inch.Part.WidthMm == 10 && inch.Units.SizeText(inch.Units.AlternativeScaleToMm) == "254 × 127 mm" && inch.Units.SuggestedScaleToMm == 1,
    "inch header: read as mm until confirmed, offers 254 × 127 mm");
var inchConfirmed = await svc.ParseAsync(F("inch_header"), new DxfImportOptions(25.4));
Check(Near(inchConfirmed.Part.WidthMm, 254, 0) && Near((double)inchConfirmed.Part.SourceMeta["AreaMm2"], (50 - Math.PI) * 645.16, 0.003)
    && !inchConfirmed.IsBlocked && Has(inchConfirmed, "UNITS_CONFIRMED"), "confirmed inches scale geometry and tolerances in mm");
Check(inchConfirmed.Part.SourceMeta["import_status"].Equals("ok") && inchConfirmed.Part.SourceMeta["unit_scale"].Equals("25.4")
    && Near(inchConfirmed.Part.PerimeterMm, inch.Part.PerimeterMm * 25.4, 1e-2, 0.5)
    && Near(inchConfirmed.Part.Outlines.SelectMany(o => o).Max(p => p.X) - inchConfirmed.Part.Outlines.SelectMany(o => o).Min(p => p.X), 254, 1e-9),
    $"confirmed inches: outline coordinates and perimeter are scaled ×25,4 and the import status is ok ({inchConfirmed.Part.SourceMeta["import_status"]}, ×{inchConfirmed.Part.SourceMeta.GetValueOrDefault("unit_scale")}, {inchConfirmed.Part.PerimeterMm:0.##} vs {inch.Part.PerimeterMm * 25.4:0.##} mm)");
var unitless = results["unitless"];
Check(unitless.Units!.InsUnits == 0 && unitless.Units.NeedsConfirmation && unitless.Units.SuggestedScaleToMm == 1
    && unitless.Units.AlternativeUnit == "tollid" && unitless.Part.WidthMm == 40, "unitless: 40 x 30 kept, default mm, inches offered");
var mmConfirmed = await svc.ParseAsync(F("unitless"), new DxfImportOptions(1));
Check(!mmConfirmed.IsBlocked && mmConfirmed.Units!.Confirmed, "unitless confirmed as mm is no longer blocked");
Check(DxfUnitsDecision.Create(1, 1800, 500, null).SuggestedScaleToMm == 1, "INSUNITS=1 on 1800 x 500: mm preselected (inch reading 45 m)");
Check(DxfUnitsDecision.Create(1, 3.9, 3.9, null).SuggestedScaleToMm == 25.4, "INSUNITS=1 on 3.9 x 3.9: inches preselected");
Check(DxfUnitsDecision.Create(6, 175, 104, null).SuggestedScaleToMm == 1, "INSUNITS=6 on 175 x 104: mm preselected (metre reading 175 m)");
Check(DxfUnitsDecision.Create(0, 3.9, 3.9, null).SuggestedScaleToMm == 1, "unitless default stays mm");
Check(!DxfUnitsDecision.Create(4, 100, 50, null).NeedsConfirmation, "mm header needs no confirmation");

// ── Drawing cleaner options: drawing units read as mm at scale 1 never block; the join tolerance is the caller's ──
var inchAsMm = await svc.ParseAsync(F("inch_header"), new DxfImportOptions(1.0));
Check(!inchAsMm.IsBlocked && inchAsMm.Units!.InsUnits == 1 && inchAsMm.Part.WidthMm == 10 && Has(inchAsMm, "UNITS_CONFIRMED"),
    "inch header read at scale 1 (cleaner): not blocked, INSUNITS kept for the width prompt");
{
    // 100 x 50 rectangle with two 0.5 mm corner gaps: open at the default 0.25 mm, closed at 1 mm.
    string path = Path.Combine(dir, "gaps_half_mm.dxf");
    var doc = new DxfDocument(); doc.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
    doc.Entities.Add(new Line(new Vector2(0, 0), new Vector2(100, 0)));
    doc.Entities.Add(new Line(new Vector2(100, 0.5), new Vector2(100, 50)));
    doc.Entities.Add(new Line(new Vector2(100, 50), new Vector2(0, 50)));
    doc.Entities.Add(new Line(new Vector2(0, 50), new Vector2(0, 0.5)));
    doc.Save(path);
    var gapOpen = await svc.ParseAsync(path);
    Check(gapOpen.IsBlocked && Has(gapOpen, "NO_CLOSED_CONTOUR") && gapOpen.Part.Outlines.Count == 0, "0.5 mm gaps stay open at the default 0.25 mm tolerance");
    var gapExplicit = await svc.ParseAsync(path, new DxfImportOptions(null, 0.25));
    Check(gapExplicit.IsBlocked && Has(gapExplicit, "NO_CLOSED_CONTOUR"), "JoinToleranceMm 0.25 (the default, explicit) leaves 0.5 mm gaps open");
    var gapJoined = await svc.ParseAsync(path, new DxfImportOptions(1.0, 1.0));
    Check(!gapJoined.IsBlocked && gapJoined.Part.Outlines.Count == 1 && Near(gapJoined.Part.WidthMm, 100, 0) && Near(gapJoined.Part.HeightMm, 50, 0)
        && Near((double)gapJoined.Part.SourceMeta["AreaMm2"], 5000, 0) && gapJoined.Diagnostics.First(d => d.Code == "GAPS_CLOSED").Message.Contains("lubatud kuni 1 mm"),
        "JoinToleranceMm 1.0 closes 0.5 mm gaps into the 100 x 50 outline and reports the tolerance");
    try { await svc.ParseAsync(path, new DxfImportOptions(null, 0)); Check(false, "a zero join tolerance must be refused"); }
    catch (ArgumentOutOfRangeException) { Check(true, "a zero join tolerance is refused"); }
    File.Delete(path);
}

// ── Errors instead of placeholders ──
try { await svc.ParseAsync(F("text_only")); Check(false, "text-only file must fail"); }
catch (InvalidDataException ex) { Check(ex.Message.Contains("TEXT"), "text-only file fails and names what it found"); }
try { await svc.ParseAsync(F("paper_space_only")); Check(false, "paper-space-only file must fail"); }
catch (InvalidDataException ex) { Check(ex.Message.Contains("paberiruumis"), "paper-space-only file fails and says the geometry is on the drawing sheet"); }

// ── Legacy Part API carries the findings ──
var legacy = await svc.ImportAsync(F("broken_outline"));
Check(legacy.SourceMeta["import_status"].Equals("blocked") && ((string)legacy.SourceMeta["import_diagnostics"]).Contains("välispiir"), "ImportAsync keeps diagnostics in SourceMeta");
Check(!(await svc.ImportAsync(F("unitless"))).SourceMeta.ContainsKey("unit_scale"), "ImportAsync does not rescale unitless files");

// ── Chord tolerance and vertex cap ──
foreach (var radius in new[] { 0.5, 5, 100, 1000, 4000 })
{
    string path = Path.Combine(dir, $"circle_{radius}.dxf");
    var d = new DxfDocument(); d.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
    d.Entities.Add(new Circle(new Vector2(0, 0), radius)); d.Save(path);
    var ring = (await svc.ParseAsync(path)).Part.Outlines[0];
    double worst = 0;
    for (int i = 1; i < ring.Count; i++)
        worst = Math.Max(worst, radius - Math.Sqrt(Math.Pow((ring[i - 1].X + ring[i].X) / 2, 2) + Math.Pow((ring[i - 1].Y + ring[i].Y) / 2, 2)));
    Check(worst <= 0.02 + 1e-9 && ring.Count - 1 <= 1024, $"R{radius}: chord error {worst:0.0000} mm <= 0.02 with {ring.Count - 1} vertices");
    File.Delete(path);
}
{
    // Nearly straight edge drawn as an arc of R = 100 m (sagitta 0.05 mm): the cap must not make it one chord.
    string path = Path.Combine(dir, "flat_arc.dxf");
    const double R = 100_000; double cx = 100 - R;
    var d = new DxfDocument(); d.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
    double half = Math.Asin(100 / R) * 180 / Math.PI;
    d.Entities.Add(new Arc(new Vector2(cx, 0), R, -half, half));
    double yEnd = R * Math.Sin(half * Math.PI / 180), xEnd = cx + R * Math.Cos(half * Math.PI / 180);
    d.Entities.Add(new Line(new Vector2(xEnd, yEnd), new Vector2(0, yEnd)));
    d.Entities.Add(new Line(new Vector2(0, yEnd), new Vector2(0, -yEnd)));
    d.Entities.Add(new Line(new Vector2(0, -yEnd), new Vector2(xEnd, -yEnd)));
    d.Save(path);
    var ring = (await svc.ParseAsync(path)).Part.Outlines[0];
    var edge = ring.Where(p => p.X > 99).OrderBy(p => p.Y).ToList();
    double worst = 0;
    for (int i = 1; i < edge.Count; i++)
        worst = Math.Max(worst, R - Math.Sqrt(Math.Pow((edge[i - 1].X + edge[i].X) / 2 - cx, 2) + Math.Pow((edge[i - 1].Y + edge[i].Y) / 2, 2)));
    Check(edge.Count >= 3 && worst <= 0.02 + 1e-9, $"R100 m arc over 200 mm: chord error {worst:0.0000} mm with {edge.Count - 1} segments");
    File.Delete(path);
}
{
    string path = Path.Combine(dir, "circle_10000.dxf");
    var d = new DxfDocument(); d.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters;
    d.Entities.Add(new Circle(new Vector2(0, 0), 10000)); d.Save(path);
    Check((await svc.ParseAsync(path)).Part.Outlines[0].Count - 1 == 1024, "R10000: capped at 1024 vertices per turn");
    File.Delete(path);
}

// ── Review fixes (2026-09-19) ──
{
    // Asymmetric nested blocks (mirror, both rotations, scale): every vertex and the hole centre where the hand transform puts them.
    var asym = results["insert_nested_asym"].Part;
    var outline = asym.Outlines.First(o => o.Count <= 8);
    var expected = Fixtures.AsymL.Select(q => Fixtures.AsymWorld(q.X, q.Y)).ToList();
    double worst = expected.Max(e => outline.Min(q => Math.Sqrt(Math.Pow(q.X - e.X, 2) + Math.Pow(q.Y - e.Y, 2))));
    Check(outline.Count == 7 && worst < 1e-6, $"nested asymmetric INSERT: all 6 L vertices at their world position (worst {worst:0.#########} mm)");
    var hole = asym.Outlines.First(o => o.Count > 8);
    var ring = hole.Take(hole.Count - 1).ToList();
    var c = Fixtures.AsymWorld(60, 10);
    double cx = ring.Average(q => q.X), cy = ring.Average(q => q.Y), radius = ring.Average(q => Math.Sqrt(Math.Pow(q.X - c.X, 2) + Math.Pow(q.Y - c.Y, 2)));
    Check(Math.Abs(cx - c.X) < 0.01 && Math.Abs(cy - c.Y) < 0.01 && Math.Abs(radius - 10) < 0.02, "nested asymmetric INSERT: off-centre hole at its world position, radius 2 x 5");
    // The same vertex without the mirror lands elsewhere, so the vertex check tells a mirror bug apart.
    double qx = 10 + 0.8660254037844386 * 100 - 0.5 * 20, qy = 5 + 0.5 * 100 + 0.8660254037844386 * 20;
    Check(outline.Min(q => Math.Sqrt(Math.Pow(q.X - (500 - 2 * qy), 2) + Math.Pow(q.Y - (300 + 2 * qx), 2))) > 1, "nested asymmetric INSERT: the unmirrored position is not in the outline");
}
var moodud = results["layer_outline_moodud"];
Check(Has(moodud, "LAYER_TAKEN_BACK") && !moodud.IsBlocked && moodud.Diagnostics.First(d => d.Code == "LAYER_EXCLUDED").Message.Contains("DUD (1)"),
    "outline on MÕÕDUD taken back as cut with a warning; the dimension line on MÕÕDUD stays out");
var dimOnly = results["part_on_dim_only"];
Check(Has(dimOnly, "LAYER_TAKEN_BACK") && dimOnly.Diagnostics.First(d => d.Code == "LAYER_TAKEN_BACK").Message.Contains("„dim”"),
    "part only on layer dim: taken back as cut with a warning, not an error");
var tekst = results["part_on_tekst_frame_on_raam"];
Check(Has(tekst, "LAYER_TAKEN_BACK") && tekst.Diagnostics.First(d => d.Code == "LAYER_EXCLUDED").Message.Contains("RAAM"),
    "nothing on cut layers: the part layer comes back, the frame layer stays out");
var border = results["border_on_dim_complete_part"];
Check(Has(border, "LAYER_OUTLINE_EXCLUDED") && !Has(border, "LAYER_TAKEN_BACK"), "closed border on DIM around a complete part stays out, with a warning");
var sheet = results["sheet_in_defpoints_frame"];
Check(Has(sheet, "LAYER_OUTLINE_EXCLUDED") && !Has(sheet, "LAYER_TAKEN_BACK") && sheet.Part.WidthMm == 250 && sheet.Part.Outlines.Count == 4,
    "plates with their own holes inside a closed Defpoints frame: the frame stays out, with a warning");
var dimRing = results["dimension_lines_ring"];
Check(!Has(dimRing, "LAYER_TAKEN_BACK") && !Has(dimRing, "LAYER_OUTLINE_EXCLUDED") && dimRing.Part.WidthMm == 70,
    "dimension lines that close a ring are never taken back as an outline");
Check(!Has(results["layers_dim_bend"], "LAYER_OUTLINE_EXCLUDED") && !Has(results["layers_dim_bend"], "LAYER_TAKEN_BACK"), "RAAM frame around a part: no take-back, no warning");

Check(Has(results["minsert_ac1015"], "BUILTIN_READER") && results["minsert_ac1015"].Part.Outlines.Count == 7,
    "AutoCAD 2000 MINSERT: all 6 copies imported (read by the built-in reader)");
Check(Has(results["spline_fit_polyline_ac1015"], "BUILTIN_READER") && Near(results["spline_fit_polyline_ac1015"].Part.HeightMm, 40, 0, 0.001),
    "AutoCAD 2000 spline-fit POLYLINE: fitted points (apex 40), not the frame (80)");
foreach (var name in new[] { "spline_frame_only_ac1015", "spline_frame_only_binary" })
    Check(Has(results[name], "SMOOTHED_POLYLINE") && !results[name].NeedsAttention, $"{name}: spline-fit polyline without fitted points evaluated as its B-spline");

foreach (var (name, w, h) in new[] { ("overlap_rectangles", 150.0, 75.0), ("overlap_rectangles_lines", 150.0, 75.0), ("figure_eight", 100.0, 50.0) })
{
    var r = results[name];
    var box = NestGeometry.Build(r.Part, 0, true, true);
    Check(r.IsBlocked && Has(r, "CONTOURS_CROSS") && r.Part.Outlines.Count == 0 && Near((double)r.Part.SourceMeta["AreaMm2"], w * h, 0)
        && box.Rings.Count == 1 && Near(box.Width, w, 0) && Near(box.Height, h, 0), $"{name}: crossing contours block and nest as the {w:0} x {h:0} box");
}
Check(!Has(results["circle_twice"], "CONTOURS_CROSS") && Has(results["circle_twice"], "DUPLICATES_REMOVED") && !results["circle_twice"].IsBlocked,
    "the same hole drawn twice with another tessellation is one contour, not a crossing");
Check(!Has(results["line_across_hole"], "CONTOURS_CROSS") && Has(results["line_across_hole"], "OPEN_CONTOUR") && !results["line_across_hole"].IsBlocked,
    "an open line across a hole is not a contour crossing");

var p15 = results["spline_periodic_ac1015"].Part; var p14 = results["spline_periodic_r14"].Part;
Check(p14.Outlines.Count == 1 && Near(p14.PerimeterMm, p15.PerimeterMm, 1e-6, 0.01) && Near((double)p14.SourceMeta["AreaMm2"], (double)p15.SourceMeta["AreaMm2"], 1e-6, 0.01),
    $"R14 periodic spline with wrapped control points matches the AutoCAD 2000 reading ({p14.PerimeterMm} / {p15.PerimeterMm} mm)");
try { await svc.ParseAsync(F("r12_missing_block")); Check(false, "a file with only a missing block must fail"); }
catch (InvalidDataException ex) { Check(ex.Message.Contains("puuduvale plokile") && !ex.Message.Contains("Fail on tühi"), "only a missing block: the error names the block, not an empty file"); }
try { await svc.ParseAsync(F("r14_paper_viewport")); Check(false, "a paper-space-only R14 file must fail"); }
catch (InvalidDataException ex) { Check(ex.Message.Contains("objekte: 4."), "R14 paper space: the layout viewport is not counted as a drawn object"); }
Check(!Has(results["insert_near_planar"], "NON_PLANAR") && results["insert_near_planar"].Part.Outlines.Count == 1, "INSERT extrusion 1e-7 off +Z is planar (same 1e-6 tolerance as arcs)");

// Units confirmed as mm reuse the parse; another unit needs a new read because tolerances are in mm.
var reuse = await svc.ParseAsync(F("unitless"));
Check(DxfImportService.TryConfirmUnits(reuse, 1) && !reuse.IsBlocked && reuse.Units!.Confirmed && reuse.Part.SourceMeta["units_confirmed"] is true
    && reuse.Diagnostics.Select(d => d.Code).SequenceEqual(mmConfirmed.Diagnostics.Select(d => d.Code)), "mm confirmed without a second read gives the same findings");
var inchAgain = await svc.ParseAsync(F("inch_header"));
Check(!DxfImportService.TryConfirmUnits(inchAgain, 25.4) && inchAgain.IsBlocked, "inches confirmed: the file is read again");
using (var cancelled = new CancellationTokenSource())
{
    cancelled.Cancel();
    try { await svc.ParseAsync(F("bulge_stadium"), null, cancelled.Token); Check(false, "a cancelled import must stop"); }
    catch (OperationCanceledException) { Check(true, "a cancelled import stops with OperationCanceledException"); }
}

// ── Performance: perforated sheets were quadratic ──
foreach (int holes in new[] { 900, 3600, 10010 })
{
    string path = Fixtures.Perforated(dir, holes);
    var sw = Stopwatch.StartNew();
    var r = await svc.ParseAsync(path);
    sw.Stop();
    Console.WriteLine($"perforated_{holes}: {sw.ElapsedMilliseconds} ms, {r.Part.Outlines.Count} rings, perimeter {r.Part.PerimeterMm:0.#}");
    Check(r.Part.Outlines.Count == holes + 1 && sw.Elapsed.TotalSeconds < 15, $"perforated sheet with {holes} holes: {holes + 1} rings in {sw.Elapsed.TotalSeconds:0.0} s");
    File.Delete(path);
}
{
    // Tiny strokes packed into one grid cell: the import must stay fast and keep the plate.
    string path = Fixtures.DenseSpiral(dir);
    var sw = Stopwatch.StartNew();
    var r = await svc.ParseAsync(path);
    sw.Stop();
    Console.WriteLine($"dense_spiral: {sw.ElapsedMilliseconds} ms, {r.Part.Outlines.Count} rings, {r.Part.SourceMeta["OpenContourCount"]} open");
    Check(r.Part.Outlines.Count == 1 && sw.Elapsed.TotalSeconds < 10, $"20 000 tiny strokes in one grid cell: plate kept, {sw.Elapsed.TotalSeconds:0.0} s");
    File.Delete(path);
}

Console.WriteLine($"DXF import: {passed} checks passed.");
return 0;   // DrawingPrep T2: --cleaner-checks ja --write-prep-fixtures tagastavad int, seega peab ka komplekti lõpp
