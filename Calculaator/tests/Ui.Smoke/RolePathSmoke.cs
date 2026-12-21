using System.Reflection;
using System.Text.Json;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using netDxf;
using netDxf.Entities;
using netDxf.Objects;
using netDxf.Units;

public static class RolePathSmoke
{
    public static void Run(Action<bool, string> check)
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "role-path-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        try
        {
            var part = MarkedPart();
            var copy = JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(part))!;
            check(copy.EngravingPaths.Count == 2 && copy.EngravingPaths[0].Id == "mark" && copy.EngravingPaths[0].SourceObjectIds.SequenceEqual(new[] { "source-42" }), "Part JSON retains engraving identity and source-relative path");
            check(copy.OpenCutPaths.Count == 1 && copy.OpenCutPaths[0].Id == "slot" && !copy.OpenCutPaths[0].Closed, "Part JSON retains open cut separately from area contours");
            var legacy = JsonSerializer.Deserialize<Part>("{\"Name\":\"old\"}")!;
            check(legacy.EngravingPaths.Count == 0 && legacy.OpenCutPaths.Count == 0, "old part JSON defaults to cut-only");
            var row = JsonSerializer.Deserialize<CalcRowItem>(JsonSerializer.Serialize(new { Name=part.Name, Width=100, Height=50, Outlines=part.Outlines, OpenCutPaths=part.OpenCutPaths, EngravingPaths=part.EngravingPaths }))!;
            check(row.ToPart().EngravingPaths.Count == 2 && row.ToPart().OpenCutPaths.Count == 1, "calculation row to part retains tool paths");
            foreach (var target in new[] { typeof(ProjectRow), typeof(ProjectPlacedPart) })
            {
                var saved = JsonSerializer.Serialize(JsonSerializer.Deserialize(JsonSerializer.Serialize(part), target), target);
                using var json = JsonDocument.Parse(saved);
                check(json.RootElement.TryGetProperty("EngravingPaths", out var paths) && paths.GetArrayLength() == 2 && json.RootElement.TryGetProperty("OpenCutPaths", out var cuts) && cuts.GetArrayLength() == 1, target.Name + " project JSON retains both roles");
            }
            foreach (var target in new[] { typeof(NestingService), typeof(PackingSolverNestingService), typeof(NestPage) })
            {
                var method = target.GetMethod(target == typeof(NestPage) ? "ClonePart" : "CloneSingle", BindingFlags.Static | BindingFlags.NonPublic)!;
                var cloned = (Part)method.Invoke(null, new object[] { part })!;
                check(cloned.EngravingPaths.Count == 2 && cloned.OpenCutPaths.Count == 1 && cloned.EngravingPaths[0].SourceObjectIds[0] == "source-42", target.Name + " clone preserves role paths");
            }
            var contoursFor=typeof(CalcPage).GetMethod("ContoursFor",BindingFlags.Static|BindingFlags.NonPublic)!;
            var cutContours=(IReadOnlyList<ContourInfo>)contoursFor.Invoke(null,new object[]{row})!;
            check(cutContours.Count==2 && cutContours.Count(c=>c.IsOpen)==1 && Math.Abs(cutContours.Sum(c=>c.LengthMm)-310)<1e-8,"LTT contour source includes the open cut once and excludes engraving");
            var dupKey=typeof(CalcPage).GetMethod("DupKey",BindingFlags.Static|BindingFlags.NonPublic)!;
            var keyBefore=(string)dupKey.Invoke(null,new object[]{row})!;
            row.EngravingPaths[0].Points[0]=new Point2D(111,210);
            var keyAfter=(string)dupKey.Invoke(null,new object[]{row})!;
            check(keyBefore!=keyAfter,"different engraving cannot merge as a duplicate cut-only part");
            var multi=MarkedPart(); multi.Outlines.Add(Rectangle(300,200,100,50));
            multi.EngravingPaths.Add(Path("right",false,new(310,210),new(320,210)));
            var split=MultiPartDxfDetector.Detect(multi);
            check(split.Count==2 && split.Sum(p=>p.EngravingPaths.Count)==3 && split.Sum(p=>p.OpenCutPaths.Count)==1,"multipart split retains each path on its own owner");
            multi.EngravingPaths.Add(Path("unowned",false,new(50,210),new(60,210)));
            Throws(()=>MultiPartDxfDetector.Detect(multi),check,"multipart split blocks unowned annotation instead of dropping it");
            var twin=MarkedPart();twin.Quantity=4;twin.TwinLineSetting=true;
            var plan=TwinLineBlocks.Plan(new[]{twin},new[]{(1000.0,1000.0,"sheet")},new NestRules(5,5,TwinLine:true));
            check(plan.Blocks.Count>0 && plan.Blocks.Values.All(b=>b.Part.EngravingPaths.Count==b.Members.Count*2&&b.Part.OpenCutPaths.Count==b.Members.Count),"TwinLine aggregate keeps all member engraving and open paths");
            Throws(()=>DrawingContours.ExportDxf(new[]{part}),check,"legacy string CAD output blocks annotated parts instead of losing paths");
            RoleFingerprintSmoke.Run(check);
            Ownership(check);
            var pp = new PlacedPart { Part=part, X=200, Y=300, Width=50, Height=100, AngleDegrees=90, MirrorX=true };
            var transform = typeof(PartPlacement).GetMethod("SheetPaths", BindingFlags.Public | BindingFlags.Static);
            check(transform != null, "placement exposes one owner-relative path transform");
            if (transform != null)
            {
                var placed = (List<PartPath>)transform.Invoke(null, new object?[] { pp, part.EngravingPaths, null, null })!;
                check(Point(placed[0].Points[0], 240, 390) && Point(placed[0].Points[1], 235, 380), "90 degree mirrored engraving follows nonzero-origin cut footprint");
                pp.MirrorY=true;
                placed = (List<PartPath>)transform.Invoke(null, new object?[] { pp, part.EngravingPaths, null, null })!;
                check(Point(placed[0].Points[0], 210, 390), "second mirror uses outline height instead of engraving bounds");
                check(placed[0].Id == "mark" && placed[0].SourceObjectIds[0] == "source-42" && !placed[0].Closed && placed[1].Closed, "placement retains identity and path closedness");
            }
            string prepared=System.IO.Path.Combine(directory,"prepared.dxf");
            PreparedDxfExportService.Export(prepared,new[] { part, MarkedPart() },"en");
            var doc=DxfDocument.Load(prepared)!;
            var cut=doc.Entities.All.OfType<Polyline2D>().Where(e=>e.Layer.Name=="CUT").ToList();
            var engrave=doc.Entities.All.OfType<Polyline2D>().Where(e=>e.Layer.Name=="ENGRAVE").ToList();
            check(cut.Count==4 && cut.Count(e=>!e.IsClosed)==2 && engrave.Count==4 && engrave.Count(e=>e.IsClosed)==2, "prepared DXF separates open CUT and open/closed ENGRAVE");
            check(doc.DrawingVariables.InsUnits==DrawingUnits.Millimeters && doc.Layers.Any(l=>l.Name=="CUT"&&l.Color.Index==3) && doc.Layers.Any(l=>l.Name=="ENGRAVE"&&l.Color.Index==2), "prepared roles have millimetres and explicit green/yellow layers");
            if(engrave.Count==4) check(Point(engrave[0].Vertexes[0].Position.X,engrave[0].Vertexes[0].Position.Y,110,210) && Point(engrave[2].Vertexes[0].Position.X,engrave[2].Vertexes[0].Position.Y,220,210), "prepared multi-part export moves marks only with their owner");
            string nest=System.IO.Path.Combine(directory,"nest.dxf");
            pp.MirrorY=false;
            var sheet=new NestSheet { Width=1000,Height=1000,PlacedParts=new() { pp } };
            NestingDxfExportService.Export(nest,new[] {sheet},"","",new DateTime(2026,10,19));
            doc=DxfDocument.Load(nest)!; doc.Entities.ActiveLayout="LEHT_001";
            engrave=doc.Entities.All.OfType<Polyline2D>().Where(e=>e.Layer.Name=="ENGRAVE").ToList();
            cut=doc.Entities.All.OfType<Polyline2D>().Where(e=>e.Layer.Name=="CUT").ToList();
            check(engrave.Count==2 && engrave.Count(e=>e.IsClosed)==1 && cut.Count==2 && cut.Count(e=>!e.IsClosed)==1, "nest layout exports both roles and open cuts");
            if(engrave.Count==2)check(Point(engrave[0].Vertexes[0].Position.X,engrave[0].Vertexes[0].Position.Y,240,390), "nest DXF engraving uses shared mirror/rotation transform");
            doc.Entities.ActiveLayout=Layout.ModelSpaceName;
            check(doc.Entities.All.OfType<Polyline2D>().Count(e=>e.Layer.Name=="ENGRAVE")==2, "nest combined model preserves engraving too");
            Throws(()=>SvgNestProjectSvgBuilder.BuildSvg(new[] {row},1000,1000),check,"unsupported SVG export blocks annotated parts instead of dropping roles");
            var invalid=MarkedPart(); invalid.EngravingPaths[0].Points[0]=new Point2D(double.NaN,0);
            Throws(()=>PreparedDxfExportService.Export(System.IO.Path.Combine(directory,"invalid.dxf"),new[]{invalid},"en"),check,"invalid engraving coordinates block prepared export");
            invalid=MarkedPart(); invalid.EngravingPaths[0].Points[0]=new Point2D(50,210);
            Throws(()=>PreparedDxfExportService.Export(System.IO.Path.Combine(directory,"invalid-owner.dxf"),new[]{invalid},"en"),check,"loaded path outside its stated owner blocks export");
            invalid=MarkedPart(); invalid.OpenCutPaths[0].Points=new(){new(130,210),new(140,210),new(140,220),new(130,210)};
            Throws(()=>PreparedDxfExportService.Export(System.IO.Path.Combine(directory,"closed-loop.dxf"),new[]{invalid},"en"),check,"geometrically closed loop cannot hide in the open-cut collection");
            invalid=MarkedPart(); invalid.OpenCutPaths[0].Closed=true;
            Throws(()=>PreparedDxfExportService.Export(System.IO.Path.Combine(directory,"invalid-open.dxf"),new[]{invalid},"en"),check,"closed path in internal-open-cut collection blocks export");
            check(Math.Abs(NestGeometry.NetArea(part)-5000)<1e-8 && part.PierceCount==1, "engraving does not change material area or closed-outline pierces");
        }
        finally { System.IO.Directory.Delete(directory,true); }
    }
    private static void Ownership(Action<bool,string> check)
    {
        var method=typeof(DrawingContours).GetMethods().FirstOrDefault(m=>m.Name=="MakeParts"&&m.GetParameters().Length==6);
        check(method!=null,"part preparation accepts separate source tool paths"); if(method==null)return;
        List<Part> Make(List<List<Point2D>> rings,List<PartPath> open,List<PartPath> mark,double width=300)
        { object?[] args={rings,width,"owner",open,mark,0}; try{return (List<Part>)method.Invoke(null,args)!;}catch(TargetInvocationException e){throw e.InnerException!;} }
        var rings=new List<List<Point2D>> { Rectangle(100,200,100,50), Rectangle(300,200,100,50) };
        var open=new List<PartPath> { Path("open",false,new(130,210),new(130,220)) };
        var marks=new List<PartPath> { Path("left",false,new(110,210),new(120,215)),Path("right",true,new(310,210),new(320,210),new(320,220)) };
        var parts=Make(rings,open,marks,600);
        check(parts.Count==2 && parts.All(p=>p.EngravingPaths.Count==1) && Point(parts[0].EngravingPaths[0].Points[0],20,20) && Point(parts[1].EngravingPaths[0].Points[0],20,20),"nonzero-origin multi-part paths use the same scale and per-owner origin");
        check(parts[0].OpenCutPaths.Count==1 && Math.Abs(parts[0].PerimeterMm-620)<1e-8 && parts[0].PierceCount==2 && Math.Abs(NestGeometry.NetArea(parts[0])-20000)<1e-8,"internal open cut adds length and a start without changing material area");
        Throws(()=>Make(rings,new(),new() {Path("outside",false,new(50,210),new(70,210))}),check,"path outside all parts cannot be silently omitted");
        Throws(()=>Make(rings,new(),new() {Path("bridge",false,new(110,210),new(310,210))}),check,"path crossing between two parts cannot acquire an arbitrary owner");
        var holed=new List<List<Point2D>> {Rectangle(0,0,100,100),Rectangle(40,40,20,20)};
        Throws(()=>Make(holed,new(),new(){Path("cross-hole",false,new(20,50),new(80,50))},100),check,"engraving crossing a cut hole is rejected even when endpoints are material");
        Throws(()=>Make(rings,new(){Path("closed",true,new(110,210),new(120,210),new(120,220))},new()),check,"internal open cut cannot silently become a closed hole");
    }
    private static Part MarkedPart()=>new() {Name="marked",WidthMm=100,HeightMm=50,PierceCount=1,Outlines=new(){Rectangle(100,200,100,50)},OpenCutPaths=new(){Path("slot",false,new(130,210),new(130,220))},EngravingPaths=new(){Path("mark",false,new(110,210),new(120,215)),Path("closed-mark",true,new(140,210),new(150,210),new(150,220))}};
    private static PartPath Path(string id,bool closed,params Point2D[] points)=>new(){Id=id,SourceObjectIds=new(){id=="mark"?"source-42":id},Closed=closed,Points=points.ToList()};
    private static List<Point2D> Rectangle(double x,double y,double w,double h)=>new(){new(x,y),new(x+w,y),new(x+w,y+h),new(x,y+h)};
    private static bool Point(Point2D p,double x,double y)=>Point(p.X,p.Y,x,y);
    private static bool Point(double px,double py,double x,double y)=>Math.Abs(px-x)<1e-7&&Math.Abs(py-y)<1e-7;
    private static void Throws(Action action,Action<bool,string> check,string name){bool threw=false;try{action();}catch(ArgumentException){threw=true;}catch(System.IO.InvalidDataException){threw=true;}catch(InvalidOperationException){threw=true;}check(threw,name);}
}
