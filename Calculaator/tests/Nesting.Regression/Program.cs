using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using FinestSteelCalculator.Core.Services;
using System.IO.Compression;
using System.Text;

// The test exe doubles as a fake solver and as a stand-in app process (see StubSolver.cs, SolverRobustness.cs).
if (StubSolver.IsSolverCall(args)) return StubSolver.Run(args);
if (args.Length > 1 && args[0] == NestHost.Switch) return await NestHost.RunAsync(args);
if (args.Length > 0 && args[0] == SolverInternals.BigCertificateSwitch) return SolverInternals.BigCertificate(args);
// "--twinline": only the TwinLine checks (2.7.28 switch, 2.7.29 per part). "--twinline-measure [seconds] [jobs] [modes]": the measurement of block variants.
if (args.Length > 0 && args[0] == "--twinline-measure")
{
    string measureSolver = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName));
    await TwinLineMeasure.RunAsync(measureSolver, args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 30,
        args.Length > 2 && args[2] != "-" ? args[2].Split(',') : null, args.Length > 3 ? args[3].Split(',') : null);
    return 0;
}
if (args.Length > 0 && args[0] == "--twinline-kontroll")
{
    await TwinLineKontroll.RunAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)));
    return 0;
}
if (args.Length > 0 && args[0] == "--twinline")
{
    string twinSolver = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName));
    await TwinLine.RunAsync(twinSolver);
    await TwinLineKontroll.RunAsync(twinSolver);
    await TwinLineVastasjuhud.RunAsync(twinSolver);
    return 0;
}
// "--twinline-vastasjuhud": only the independent counter-cases of the 2.7.29 check. "--twinline-sweep [seconds] [jobs]": TwinLine on / off over random mixed jobs.
if (args.Length > 0 && args[0] == "--twinline-vastasjuhud")
{
    await TwinLineVastasjuhud.RunAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)));
    return 0;
}
if (args.Length > 0 && args[0] == "--twinline-bisect")
{
    await TwinLineVastasjuhud.BisectAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)), args.Length > 1 ? int.Parse(args[1]) : 3);
    return 0;
}
if (args.Length > 0 && args[0] == "--disc-crash")
{
    await DiscCrashProbe.RunAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)));
    return 0;
}
if (args.Length > 0 && args[0] == "--disc-retry")
{
    await DiscCrashRetry.RunAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)));
    return 0;
}
if (args.Length > 0 && args[0] == "--twinline-designed")
{
    await TwinLineVastasjuhud.DesignedJobsAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)),
        args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 20, args.Length > 2 && args[2] == "both");
    return 0;
}
if (args.Length > 0 && args[0] == "--twinline-sweep")
{
    await TwinLineVastasjuhud.SweepAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)),
        args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 6, args.Length > 2 ? int.Parse(args[2]) : 12, args.Length > 3 && args[3] == "both");
    return 0;
}
// "--robustness [section,...]": only the 2.7.17 solver robustness checks (the last part of the suite), optionally only the
// named sections (see SolverRobustness.Sections).
if (args.Length > 0 && args[0] == "--robustness")
{
    await SolverRobustness.RunAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)),
        args.Length > 1 ? args[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null);
    return 0;
}

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }
Part Rect(double w, double h, int qty=1) => new() { WidthMm=w, HeightMm=h, Quantity=qty, MaterialKey="DD11", ThicknessMm=3 };
Part Poly(params (double x,double y)[] points)
{
    var p=Rect(points.Max(p=>p.x)-points.Min(p=>p.x),points.Max(p=>p.y)-points.Min(p=>p.y));
    p.Outlines=new() { points.Select(p=>new Point2D(p.x,p.y)).ToList() }; return p;
}
var solver=new NestingService();
var result=await solver.BuildNestAsync(new[]{Rect(20,10,12)},100,100,2,5);
Check(result.Sum(s=>s.ProducedPartCount)==12,"quantity preserved");
var estimate=Rect(3793,243);
estimate.SourceMeta["estimate_only"]=true;
Check(estimate.IsEstimateOnly,"pricing envelope stays marked as not cut-ready");
estimate.SourceMeta["estimate_only"]=System.Text.Json.JsonSerializer.SerializeToElement(true);
Check(estimate.IsEstimateOnly,"pricing envelope flag survives project JSON serialization");
// Calculation results ride along with the nested copies (CloneSingle): cut time status (Monitor export) and LTT contours.
var carried=Rect(20,10,2);carried.CutTimeStatus="LTT";carried.Contours=new(){new ContourInfo{LengthMm=60,BBoxWMm=20,BBoxHMm=10,IsOuter=true,CornerCount=4}};
var carriedNest=await solver.BuildNestAsync(new[]{carried},100,100,2,5);
Check(carriedNest.SelectMany(s=>s.PlacedParts).Count()==2&&carriedNest.SelectMany(s=>s.PlacedParts).All(pp=>pp.Part.CutTimeStatus=="LTT"&&pp.Part.Contours.Count==1&&pp.Part.Contours[0].IsOuter&&pp.Part.Contours[0].LengthMm==60),
    "cut time status and contours carried to placed parts");
foreach(var sheet in result)
for(int i=0;i<sheet.PlacedParts.Count;i++)
{
    var a=sheet.PlacedParts[i];var sa=NestGeometry.Build(a.Part,a.AngleDegrees);
    Check(NestGeometry.Fits(sa,a.X,a.Y,sheet.Width,sheet.Height,5),"within margin");
    for(int j=0;j<i;j++)
    {
        var b=sheet.PlacedParts[j];
        if(NestGeometry.Conflicts(sa,a.X,a.Y,NestGeometry.Build(b.Part,b.AngleDegrees),b.X,b.Y,2))
            throw new Exception("overlap in quantity test");
    }
}
var noRotate=await solver.BuildNestAsync(new[]{Rect(80,30)},40,90,1,0,rotStep:360);
var rotate=await solver.BuildNestAsync(new[]{Rect(80,30)},40,90,1,0,rotStep:90);
Check(noRotate.Count==0&&rotate.Sum(s=>s.ProducedPartCount)==1,"rotation step honored");
var diamond=Poly((0,10),(10,0),(20,10),(10,20));
Check((await solver.BuildNestAsync(new[]{diamond},15,15,0,0,rotStep:45)).Count==1,"45 degree fit");
Check((await solver.BuildNestAsync(new[]{diamond},15,15,0,0,rotStep:90)).Count==0,"square bbox does not suppress rotations");
var zero=Rect(10,10,0);
Check((await solver.BuildNestAsync(new[]{zero},100,100,1,1)).Count==0,"zero quantity stays zero");
Check((await solver.BuildNestAsync(new[]{Rect(.5,.7)},10,10,.1,.1)).Count==1,"submillimetre part retained");
var steel=Rect(20,20);var alu=Rect(20,20);alu.MaterialKey="AW5754";
var thick=Rect(20,20);thick.ThicknessMm=5;
Check((await solver.BuildNestAsync(new[]{steel,alu,thick},100,100,1,1)).Count==3,"materials and thickness separated");
var small=NestGeometry.Build(Rect(1,1),0);var large=NestGeometry.Build(Rect(100,10),0);
Check(NestGeometry.Conflicts(small,50,10.2,large,0,0,.5),"vertex to middle of long edge clearance");
Check(!NestGeometry.Conflicts(small,50,10.5,large,0,0,.5),"exact positive gap accepted");
Check(NestGeometry.Conflicts(small,50,5,large,0,0,0),"complete containment blocked");
Check(NestGeometry.Conflicts(large,0,0,large,0,0,0),"identical polygons blocked");
var l=Poly((0,0),(30,0),(30,10),(10,10),(10,30),(0,30));
Check(!NestGeometry.Conflicts(NestGeometry.Build(l,0),0,0,NestGeometry.Build(Rect(10,10),0),12,12,1),"concave free space retained");
Check((await solver.BuildNestAsync(new[]{l,Rect(10,10)},32,32,1,0)).Sum(s=>s.ProducedPartCount)==2,"concave placements not removed");
var ring=Poly((0,0),(40,0),(40,40),(0,40));
ring.Outlines.Add(new(){new(10,10),new(30,10),new(30,30),new(10,30)});
Check(!NestGeometry.Conflicts(NestGeometry.Build(ring,0,true,true),0,0,small,15,15,1),"hole allowed when enabled");
Check(NestGeometry.Conflicts(NestGeometry.Build(ring,0,true,false),0,0,small,15,15,1),"hole reserved when disabled");
Check(Math.Abs(NestGeometry.NetArea(ring)-1200)<1e-6,"net area subtracts holes");
var disconnected=Poly((0,0),(10,0),(10,10),(0,10));
disconnected.Outlines.Add(new(){new(20,0),new(30,0),new(30,10),new(20,10)});
Check(NestGeometry.Conflicts(NestGeometry.Build(disconnected,0),0,0,small,25,5,0),"second exterior retained");
Check(Math.Abs(NestGeometry.Build(Rect(10,20),45).Width-30/Math.Sqrt(2))<1e-6,"arbitrary rectangle rotation footprint");
var sheetArea=new NestSheet{Width=100,Height=100,PlacedParts=new(){new(){Part=Rect(10,20),Width=22,Height=22,AngleDegrees=45}}};
Check(Math.Abs(sheetArea.UsedArea-200)<1e-6,"rotation does not inflate utilization");
try { await solver.BuildNestAsync(new[]{Rect(10,10)},100,100,-1,1); throw new Exception("negative gap accepted"); }
catch(ArgumentException){Check(true,"invalid input rejected");}
using(var cts=new CancellationTokenSource())
{
    cts.Cancel();
    try{await solver.BuildNestAsync(new[]{Rect(10,10)},100,100,1,1,cts.Token);throw new Exception("cancellation ignored");}
    catch(OperationCanceledException){Check(true,"cancellation propagated");}
}
using(var cts=new CancellationTokenSource(TimeSpan.FromMilliseconds(30)))
{
    try{await solver.BuildNestAsync(new[]{Rect(10,10,10000)},100,100,1,1,cts.Token);throw new Exception("running cancellation ignored");}
    catch(OperationCanceledException){Check(true,"running cancellation propagated");}
}
string tmp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".box");
try
{
    string xml="""
    <Part Name="Circle" Thickness="3" EffectiveArea="314.1592653589793" xmlns:box="http://www.bystronic.com/bysoft7/scheme">
      <Material box:uri="box://System/Materials/DD11#test"/>
      <Geometries><Contour><Vertices>
      <Vertex Location="0 0" Bulge="1"/><Vertex Location="20 0" Bulge="1"/><Vertex Location="0 0"/>
      </Vertices></Contour></Geometries></Part>
    """;
    using(var f=File.Create(tmp))using(var zip=new GZipStream(f,CompressionLevel.Optimal))zip.Write(Encoding.UTF8.GetBytes(xml));
    var part=BoxImportService.Import(tmp);
    Check(Math.Abs(part.PerimeterMm-20*Math.PI)<1e-6&&part.MaterialKey=="DD11","BOX bulge and material");
    Check(Math.Abs(part.WidthMm-20)<.05&&Math.Abs(part.HeightMm-20)<.05,"BOX circle dimensions");
    using(var f=File.Create(tmp))using(var zip=new GZipStream(f,CompressionLevel.Optimal))zip.Write(Encoding.UTF8.GetBytes("<PartJob/>"));
    try{BoxImportService.Import(tmp);throw new Exception("PartJob accepted as part");}
    catch(InvalidDataException){Check(true,"PartJob explicitly rejected");}
}
finally{File.Delete(tmp);}
Console.WriteLine($"{passed} checks passed.");

// Drawing preparation: unit calibration, holes, independent parts and DXF export.
var outer=new List<Point2D>{new(0,0),new(100,0),new(100,50),new(0,50)};
var hole=new List<Point2D>{new(20,10),new(30,10),new(30,20),new(20,20)};
var prepared=DrawingContours.MakeParts(new[]{outer,hole},200,"prepared");
Check(prepared.Count==1&&prepared[0].Outlines.Count==2,"prepared holes stay with part");
Check(Math.Abs(prepared[0].WidthMm-200)<1e-6&&Math.Abs(prepared[0].HeightMm-100)<1e-6,"calibration preserves aspect ratio");
Check(Math.Abs(NestGeometry.NetArea(prepared[0])-19600)<1e-6,"calibrated net area");
var another=outer.Select(p=>new Point2D(p.X+150,p.Y)).ToList();
Check(DrawingContours.MakeParts(new[]{outer,another},250,"two").Count==2,"separate prepared parts");
var cleanedDxf=DrawingContours.ExportDxf(prepared);
Check(cleanedDxf.Contains("$INSUNITS")&&cleanedDxf.Split("LWPOLYLINE").Length-1==2,"DXF export includes holes and mm header");
try {DrawingContours.MakeParts(new[]{outer},0,"bad");throw new Exception("zero width accepted");}
catch(ArgumentException){Check(true,"invalid calibration rejected");}
var overlapping=outer.Select(p=>new Point2D(p.X+50,p.Y+10)).ToList();
try {DrawingContours.MakeParts(new[]{outer,overlapping},150,"overlap");throw new Exception("intersections accepted");}
catch(ArgumentException){Check(true,"intersecting contours rejected");}
Console.WriteLine($"Including drawing preparation: {passed} checks passed.");

// Candidate angles: coarse steps exhaustive, fine steps smart (multiples of step, hull-aligned).
Check(NestAngles.Candidates(new[]{Rect(10,10).Outlines.FirstOrDefault()??new(){new(0,0),new(1,0),new(1,1)}},45).Count==8,"45 degree step is exhaustive");
var triRing=new List<Point2D>{new(0,0),new(300,0),new(60,120)};
var fine=NestAngles.Candidates(new[]{triRing},1);
Check(fine.Contains(0)&&fine.Contains(90)&&fine.Contains(180)&&fine.Contains(270),"fine step keeps axis angles");
// Edge (300,0)-(60,120) points at 153.43 deg; rotating by 26.57 deg (mod 90) aligns it with an axis.
Check(fine.Count<=20&&fine.Contains(27)&&fine.Contains(117),"fine step adds hull-edge alignment");
Check(NestAngles.Candidates(new[]{triRing},7).All(a=>a%7==0),"angles are multiples of the step");

// PackingSolver adapter: same contract as the legacy solver.
string psExe=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../engines/packingsolver",PackingSolverNestingService.ExeName));
if(!File.Exists(psExe)) throw new Exception("FAIL: solver missing at "+psExe);
var ps=new PackingSolverNestingService(exePath:psExe){TimeLimitSeconds=_=>3};
async Task CheckValid(IReadOnlyList<NestSheet> sheets,double gap,double margin,bool holes,string name)
{
    foreach(var sheet in sheets)
    for(int i=0;i<sheet.PlacedParts.Count;i++)
    {
        var a=sheet.PlacedParts[i];var sa=NestGeometry.Build(a.Part,a.AngleDegrees,true,holes,a.MirrorX);
        if(!NestGeometry.Fits(sa,a.X,a.Y,sheet.Width,sheet.Height,margin-0.011)) throw new Exception("FAIL: "+name+" outside sheet");
        for(int j=0;j<i;j++)
        {
            var b=sheet.PlacedParts[j];
            if(NestGeometry.Conflicts(sa,a.X,a.Y,NestGeometry.Build(b.Part,b.AngleDegrees,true,holes,b.MirrorX),b.X,b.Y,gap-0.011))
                throw new Exception("FAIL: "+name+" overlap");
        }
    }
    await Task.CompletedTask; Check(true,name+" valid");
}
var psq=await ps.BuildNestAsync(new[]{Rect(20,10,12)},100,100,2,5);
Check(psq.Sum(s=>s.ProducedPartCount)==12,"ps quantity preserved");await CheckValid(psq,2,5,false,"ps quantity");
var psCarried=await ps.BuildNestAsync(new[]{carried},100,100,2,5);
Check(psCarried.SelectMany(s=>s.PlacedParts).Count()==2&&psCarried.SelectMany(s=>s.PlacedParts).All(pp=>pp.Part.CutTimeStatus=="LTT"&&pp.Part.Contours.Count==1&&pp.Part.Contours[0].LengthMm==60),
    "ps cut time status and contours carried to placed parts");
Check((await ps.BuildNestAsync(new[]{Rect(80,30)},40,90,1,0,rotStep:360)).Count==0,"ps rotation 360 means none");
var psRot=await ps.BuildNestAsync(new[]{Rect(80,30)},40,90,1,0,rotStep:90);
Check(psRot.Sum(s=>s.ProducedPartCount)==1&&psRot[0].PlacedParts[0].AngleDegrees%180==90,"ps rotation step honored");
Check((await ps.BuildNestAsync(new[]{diamond},15,15,0,0,rotStep:45)).Count==1,"ps 45 degree fit");
Check((await ps.BuildNestAsync(new[]{diamond},15,15,0,0,rotStep:1)).Count==1,"ps 1 degree finds 45 degree fit");
Check((await ps.BuildNestAsync(new[]{steel,alu,thick},100,100,1,1)).Count==3,"ps materials and thickness separated");
var psl=await ps.BuildNestAsync(new[]{l,Rect(10,10)},32,32,1,0);
Check(psl.Count==1&&psl[0].PlacedParts.Count==2,"ps concave free space used");await CheckValid(psl,1,0,false,"ps concave");
var ringPart=Poly((0,0),(40,0),(40,40),(0,40));ringPart.Outlines.Add(new(){new(10,10),new(30,10),new(30,30),new(10,30)});
var inHole=await ps.BuildNestAsync(new[]{ringPart,Rect(15,15)},40,40,1,0,rotStep:90,useHoles:true);
Check(inHole.Count==1&&inHole[0].PlacedParts.Count==2,"ps part placed inside hole");await CheckValid(inHole,1,0,true,"ps hole");
Check((await ps.BuildNestAsync(new[]{ringPart,Rect(15,15)},40,40,1,0,rotStep:90,useHoles:false)).Count==2,"ps hole reserved when disabled");
var psMulti=await ps.BuildNestAsync(new[]{Rect(45,45,9)},100,100,2,2,rotStep:90);
Check(psMulti.Sum(s=>s.ProducedPartCount)==9&&psMulti.Sum(s=>s.RepeatCount)==3,"ps repeated sheets counted");
using(var cts=new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))
{
    var sw=System.Diagnostics.Stopwatch.StartNew();
    try{await new PackingSolverNestingService(exePath:psExe){TimeLimitSeconds=_=>60}.BuildNestAsync(new[]{Rect(10,10,3000)},1000,1000,1,1,cts.Token);throw new Exception("ps cancellation ignored");}
    catch(OperationCanceledException){Check(sw.Elapsed.TotalSeconds<10,"ps cancellation kills solver");}
}
var fallback=new PackingSolverNestingService(exePath:null);
Check(fallback.SolverAvailable==(PackingSolverNestingService.FindExe()!=null),"ps fallback when solver missing");
Console.WriteLine($"Including PackingSolver adapter: {passed} checks passed.");

// ── Phase 1: allowed angle ranges ─────────────────────────────────────────────
Check(AngleRanges.TryParse("0±25; 180±25", out var ar, out _) && ar.Count == 2 && ar[0].Start == -25 && ar[1].End == 205, "angle ranges parse ±");
Check(AngleRanges.TryParse("-25..25", out ar, out _) && ar[0].Contains(335) && ar[0].Contains(25) && !ar[0].Contains(26), "angle interval wraps through 0");
Check(AngleRanges.TryParse("", out ar, out _) && AngleRanges.IsAll(ar), "empty angle text means all");
Check(!AngleRanges.TryParse("kiud", out _, out var angleErr) && angleErr.Length > 0, "bad angle text rejected with message");
var grainAngles = NestAngles.Candidates(new[] { triRing }, 1, AngleRanges.ParseOrAll("0±25; 180±25"));
Check(grainAngles.All(a => AngleRanges.Contains(AngleRanges.ParseOrAll("0±25; 180±25"), a)) && grainAngles.Contains(335) && grainAngles.Contains(25) && grainAngles.Contains(0) && grainAngles.Contains(180),
    "candidates stay inside grain ranges and include end points");

// ── Phase 1: one rigid transform ──────────────────────────────────────────────
var tri200 = Poly((0, 0), (200, 0), (100, 100));
double Side(List<Point2D> r, int i) => Math.Sqrt(Math.Pow(r[i].X - r[(i + 1) % r.Count].X, 2) + Math.Pow(r[i].Y - r[(i + 1) % r.Count].Y, 2));
foreach (var ang in new[] { 0.0, 1, 27, 90, 153, 359 })
foreach (var mir in new[] { false, true })
{
    var rr = PartPlacement.SheetRings(new PlacedPart { Part = tri200, AngleDegrees = ang, MirrorX = mir, X = 17, Y = 23 })[0];
    var sides = Enumerable.Range(0, 3).Select(i => Side(rr, i)).OrderBy(x => x).ToArray();
    if (Math.Abs(sides[0] - Math.Sqrt(20000)) > 1e-6 || Math.Abs(sides[1] - Math.Sqrt(20000)) > 1e-6 || Math.Abs(sides[2] - 200) > 1e-6)
        throw new Exception($"FAIL: rigid transform angle={ang} mirror={mir}");
    if (Math.Abs(rr.Min(q => q.X) - 17) > 1e-9 || Math.Abs(rr.Min(q => q.Y) - 23) > 1e-9) throw new Exception("FAIL: X/Y is footprint corner");
}
Check(true, "rotation and mirroring keep side lengths 141.42/141.42/200 (1°, 27°, 153°, 359°)");
var ppApply = new PlacedPart { Part = tri200 };
PartPlacement.Apply(ppApply, 90, false, false);
Check(Math.Abs(ppApply.Width - 100) < 1e-9 && Math.Abs(ppApply.Height - 200) < 1e-9, "footprint follows geometry at 90°");

// ── Phase 1: independent validator ────────────────────────────────────────────
var vRules = new NestRules(5, 5, true, true);
NestSheet TwoSquares(double secondX) => new() { Width = 200, Height = 100, PlacedParts = new() {
    new PlacedPart { Part = Rect(20, 20), X = 10, Y = 10, Width = 20, Height = 20 },
    new PlacedPart { Part = Rect(20, 20), X = secondX, Y = 10, Width = 20, Height = 20 } } };
Check(NestValidator.Validate(new[] { TwoSquares(35) }, vRules).Count == 0, "exact 5 mm gap is valid");
Check(NestValidator.Validate(new[] { TwoSquares(34) }, vRules).Any(v => v.Kind == NestViolationKind.TooClose), "4 mm gap rejected");
var grainPart = Rect(20, 20); grainPart.AllowedAngles = "0±25";
var badAngle = new NestSheet { Width = 200, Height = 100, PlacedParts = new() { new PlacedPart { Part = grainPart, X = 10, Y = 10, AngleDegrees = 90, Width = 20, Height = 20 } } };
Check(NestValidator.Validate(new[] { badAngle }, vRules).Any(v => v.Kind == NestViolationKind.AngleNotAllowed), "disallowed angle rejected");
var repairList = new List<NestSheet> { TwoSquares(25) };
var repaired = NestValidator.RemoveInvalid(repairList, vRules);
Check(repaired.Count == 1 && repairList[0].PlacedParts.Count == 1 && NestValidator.Validate(repairList, vRules).Count == 0, "validator removes one part instead of discarding the nest");

// ── Phase 1: solver honours per-part angle ranges and hole permission ─────────
var grainPlate = Poly((0, 0), (300, 0), (300, 40), (0, 40)); grainPlate.Quantity = 12; grainPlate.AllowedAngles = "0±25; 180±25";
var gr = await ps.BuildNestAsync(new[] { grainPlate }, 1000, 500, 5, 5, rotStep: 1);
Check(gr.Sum(s => s.ProducedPartCount) == 12 && gr.SelectMany(s => s.PlacedParts).All(pp => AngleRanges.Contains(AngleRanges.ParseOrAll("0±25; 180±25"), pp.AngleDegrees)),
    "solver keeps grain-direction angles");
var closedRing = Poly((0, 0), (40, 0), (40, 40), (0, 40)); closedRing.Outlines.Add(new() { new(10, 10), new(30, 10), new(30, 30), new(10, 30) });
closedRing.AllowPartsInHoles = false;
Check((await ps.BuildNestAsync(new[] { closedRing, Rect(15, 15) }, 40, 40, 1, 0, rotStep: 90, useHoles: true)).Count == 2, "part forbids nesting in its hole");

// ── Phase 1: anytime results, stop keeps best, hard time limit ────────────────
var many = new[] { Poly((0, 0), (200, 0), (100, 100)), Poly((0, 0), (150, 0), (150, 40), (40, 40), (40, 150), (0, 150)) };
many[0].Quantity = 250; many[1].Quantity = 250;
var anyReq = new NestRequest(many, new[] { (3000.0, 1500.0, "3000x1500") }, new NestRules(5, 5, true, true), 1, 6, UseFullTime: true);
var seen = new List<NestProgress>();
var swAny = System.Diagnostics.Stopwatch.StartNew();
var anyOut = await ps.NestAsync(anyReq, new SyncProgress<NestProgress>(seen.Add), CancellationToken.None, CancellationToken.None);
Check(swAny.Elapsed.TotalSeconds < 6 + 8, $"time limit respected ({swAny.Elapsed.TotalSeconds:0.0}s for 6 s budget)");
Check(seen.Count >= 1 && seen.All(p => NestValidator.Validate(p.Sheets, anyReq.Rules).Count == 0), $"intermediate results are reported and valid ({seen.Count})");
Check(anyOut.Sheets.Sum(s => s.ProducedPartCount) + anyOut.Removed.Count <= 500 && NestValidator.Validate(anyOut.Sheets, anyReq.Rules).Count == 0, "final anytime result is valid");
using (var stopCts = new CancellationTokenSource())
{
    var firstSeen = new List<NestProgress>();
    var req2 = anyReq with { TimeLimitSeconds = 120 };
    var sw2 = System.Diagnostics.Stopwatch.StartNew();
    var run = ps.NestAsync(req2, new SyncProgress<NestProgress>(p => { firstSeen.Add(p); stopCts.Cancel(); }), stopCts.Token, CancellationToken.None);
    var stopped = await run;
    // The first layout can already reach the sheet-area lower bound; the job then ends complete before the stop
    // arrives, which is also correct. Either way the best layout must come back quickly and be valid.
    int placedAfterStop = stopped.Sheets.Sum(s => s.ProducedPartCount);
    Check((stopped.Stopped || placedAfterStop == 500) && stopped.Sheets.Count > 0 && sw2.Elapsed.TotalSeconds < 60
        && NestValidator.Validate(stopped.Sheets, req2.Rules).Count == 0,
        $"stop returns best layout so far ({placedAfterStop} parts, stopped={stopped.Stopped}, {sw2.Elapsed.TotalSeconds:0.0}s)");
}

// ── Mirror on/off ─────────────────────────────────────────────────────────────
var chiral = Poly((0, 0), (120, 0), (120, 20), (30, 20), (30, 60), (0, 60)); // L-shape: mirror image differs from any rotation
var mirroredSheet = new NestSheet { Width = 300, Height = 200, PlacedParts = new() { new PlacedPart { Part = chiral, X = 10, Y = 10 } } };
PartPlacement.Apply(mirroredSheet.PlacedParts[0], 0, true, false);
Check(NestValidator.Validate(new[] { mirroredSheet }, new NestRules(5, 5)).Any(v => v.Kind == NestViolationKind.MirrorNotAllowed), "mirror off: mirrored part rejected");
Check(NestValidator.Validate(new[] { mirroredSheet }, new NestRules(5, 5, AllowMirror: true)).Count == 0, "mirror on (job): mirrored part valid");
chiral.Mirrorable = true;
Check(NestValidator.Validate(new[] { mirroredSheet }, new NestRules(5, 5)).Count == 0, "mirror on (part column): mirrored part valid");
chiral.Mirrorable = false;
var chiralRings = NestGeometry.Build(chiral, 0).Rings;
string jsonOff = PackingSolverNestingService.BuildInstanceJson(new[] { new PackingSolverNestingService.ItemType(chiral, chiralRings, new[] { 0, 90 }, false) }, new[] { (300.0, 200.0, "s") }, 5, 5, 1);
string jsonOn = PackingSolverNestingService.BuildInstanceJson(new[] { new PackingSolverNestingService.ItemType(chiral, chiralRings, new[] { 0, 90 }, true) }, new[] { (300.0, 200.0, "s") }, 5, 5, 1);
Check(!jsonOff.Contains("\"mirror\"") && jsonOn.Split("\"mirror\":true").Length - 1 == 2, "solver gets mirrored orientations only when allowed");
var chiralMany = Poly((0, 0), (120, 0), (120, 20), (30, 20), (30, 60), (0, 60)); chiralMany.Quantity = 40;
var mOff = await ps.NestAsync(new NestRequest(new[] { chiralMany }, new[] { (800.0, 400.0, "s") }, new NestRules(5, 5), 90, 5), null, CancellationToken.None, CancellationToken.None);
Check(mOff.Sheets.SelectMany(s => s.PlacedParts).All(pp => !pp.MirrorX), "mirror off: solver never mirrors");
var mOnRules = new NestRules(5, 5, AllowMirror: true);
var mOn = await ps.NestAsync(new NestRequest(new[] { chiralMany }, new[] { (800.0, 400.0, "s") }, mOnRules, 90, 5), null, CancellationToken.None, CancellationToken.None);
Check(mOn.Sheets.Sum(s => s.ProducedPartCount) == 40 && NestValidator.Validate(mOn.Sheets, mOnRules).Count == 0,
    $"mirror on: all placed and valid ({mOn.Sheets.SelectMany(s => s.PlacedParts).Count(pp => pp.MirrorX)} mirrored)");
Console.WriteLine($"Including phase 1: {passed} checks passed.");

// ── Kiri p 3.1 (27.10): ladumise suund kehtib ka mitme lehemõõduga; Jüri 27.10: pikad ribad esimesena ühe vööna ──
Part Named(string name, double w, double h, int qty) { var p = Rect(w, h, qty); p.Name = name; p.Id = name; return p; }
var ps12 = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 12 };
var stripJob = new List<Part> { Named("riba", 2900, 40, 6), Named("ruut", 100, 100, 10) };
foreach (var stripDir in new[] { NestLayingDirection.Auto, NestLayingDirection.X })
{
    var stripRules = new NestRules(10, 10, LayingDirection: stripDir);
    var so = await ps12.NestAsync(new NestRequest(stripJob, new[] { (3000.0, 1500.0, "3000x1500") }, stripRules, 90, 12), null, CancellationToken.None, CancellationToken.None);
    var withStrips = so.Sheets.Where(s => s.PlacedParts.Any(p => p.Part.Name == "riba")).ToList();
    Check(so.Sheets.Sum(s => s.ProducedPartCount) == 16 && NestValidator.Validate(so.Sheets, stripRules).Count == 0 && withStrips.Count == 1
        && StripBand.IsCompactBand(withStrips[0], p => p.Part.Name == "riba", 10, 10),
        $"pikad ribad ({stripDir}): kõik 6 riba ühes vöös lehe alumises servas, ruudud kõrval");
}
var dirJob = new List<Part> { Named("a", 400, 300, 40), Named("b", 250, 120, 20), Named("c", 600, 90, 10) };
var twoSizes = new[] { (3000.0, 1500.0, "3000x1500"), (2000.0, 1000.0, "2000x1000") };
foreach (var (sizeDir, remnantX) in new[] { (NestLayingDirection.X, false), (NestLayingDirection.Y, true) })
{
    var sizeRules = new NestRules(10, 10, LayingDirection: sizeDir);
    var sizeOut = await ps12.NestAsync(new NestRequest(dirJob, twoSizes, sizeRules, 90, 12), null, CancellationToken.None, CancellationToken.None);
    PackingSolverNestingService.OrientSheets(sizeOut.Sheets, sizeRules, sizeDir, TimeSpan.FromSeconds(20), out int more);
    Check(sizeOut.Sheets.Sum(s => s.ProducedPartCount) == 70 && NestValidator.Validate(sizeOut.Sheets, sizeRules).Count == 0
        && sizeOut.Sheets.All(s => s.RemnantAlongX == remnantX && SheetRemnant.Of(s, 10).AlongX == remnantX) && more == 0,
        $"kaks lehemõõtu, suund {sizeDir}: igal lehel jääk {(remnantX ? "paremal" : "üleval")}, detailid lükatud lehe algusesse ({sizeOut.Sheets.Count} lehte, lisaliigutusi {more})");
}
// ── Jüri 28.10: alguse nurk – vaikimisi alt vasak (mootor alustas sageli ülevalt), muu nurk valikuga; lehtede arv ja paigutus kehtivad ──
var cornerJob = new List<Part> { Named("a", 400, 300, 12), Named("b", 250, 120, 15), Named("c", 900, 90, 6) };
foreach (var corner in new[] { NestStartCorner.BottomLeft, NestStartCorner.TopRight })
{
    var cornerRules = new NestRules(10, 10, StartCorner: corner);
    var co = await ps12.NestAsync(new NestRequest(cornerJob, new[] { (3000.0, 1500.0, "3000x1500") }, cornerRules, 90, 12), null, CancellationToken.None, CancellationToken.None);
    // Jäägi teljel (laial lehel X) võib leht jääda vasakule, kui paremale lükkamine pikendaks kasutatud pikkust (tagavara) – siis StartCorner ütleb seda.
    bool inCorner = co.Sheets.All(s => s.StartCorner.FromTop() == corner.FromTop() && (corner.FromRight() || s.StartCorner == corner)
        && (corner.FromTop() ? Math.Abs(s.PlacedParts.Max(p => p.Y + p.Height) - (s.Height - 10)) < 0.5 : Math.Abs(s.PlacedParts.Min(p => p.Y) - 10) < 0.5)
        && (s.StartCorner.FromRight() ? Math.Abs(s.PlacedParts.Max(p => p.X + p.Width) - (s.Width - 10)) < 0.5 : Math.Abs(s.PlacedParts.Min(p => p.X) - 10) < 0.5));
    // Teine lükkamine võib harva veel nihutada (ringide piir), kuid lehe ulatus nurgast ei muutu ja paigutus jääb kehtivaks.
    var cornered = co.Sheets.Where(s => s.StartCorner == corner).ToList();
    var again = PackingSolverNestingService.OrientSheets(cornered, cornerRules, NestLayingDirection.Auto, corner, TimeSpan.FromSeconds(20), out int cornerMore);
    (double, double) Extent(NestSheet s) => (SheetConsumption.Of(s, 10, TrimMode.TwoCommonCuts).UsedX, SheetConsumption.Of(s, 10, TrimMode.TwoCommonCuts).UsedY);
    bool stable = cornered.Sum(s => Extent(s).Item1 + Extent(s).Item2) + 0.01 >= again.Sum(s => Extent(s).Item1 + Extent(s).Item2)
        && NestValidator.Validate(again, cornerRules).Count == 0;
    Check(co.Sheets.Sum(s => s.ProducedPartCount) == 33 && NestValidator.Validate(co.Sheets, cornerRules).Count == 0 && inCorner && stable,
        $"alguse nurk {corner}: kõik 33 detaili, kehtiv, iga leht algab valitud nurgast ({co.Sheets.Count} lehte, teisel läbimisel {cornerMore} liigutust, ulatus ei kasva)");
}
Console.WriteLine($"Including laying direction and long strips: {passed} checks passed.");

// ── 2.7.17: solver robustness (late certificate, useless holes, memory, reasons, diagnostics) ──
// ── 2.7.29: TwinLine detaili kaupa: kahe TwinLine-detaili vahe = kiire laius, kõigil teistel paaridel tavaline vahe ──
await TwinLine.RunAsync(psExe);
await TwinLineKontroll.RunAsync(psExe);
await TwinLineVastasjuhud.RunAsync(psExe);
await SolverRobustness.RunAsync(psExe);
// ── 2.7.29: lahendaja kokkukukkumine ühesuguste ketastega: sama rühm uuesti veidi suuremate kontuuridega ──
// (viimasena: Windows hoiab kokkukukkunud lahendajaid veateate aruandluses elus ja see koormab ajatundlikke kontrolle enne)
await DiscCrashRetry.RunAsync(psExe);
return 0;

sealed class SyncProgress<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }
