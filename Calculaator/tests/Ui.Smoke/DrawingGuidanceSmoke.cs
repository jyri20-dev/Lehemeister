using System.Text.Json;
using System.Reflection;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
static class DrawingGuidanceSmoke {
public static void Run(Action<bool,string> check) {
var d=new PreparedDrawing { Scale=new DwgScaleDecision {State=DwgScaleState.Ok,Scale=1,FillsRealSize=true,Evidence=3}, Contours=new() {new PreparedContour {Id=0,Area=5000,Selected=true,Points=new() {new(0,0),new(100,0),new(100,50),new(0,50)}}} };
d.Stats["geometry_review_required"]=JsonSerializer.SerializeToElement(true);
d.Stats["geometry_review_reason"]=JsonSerializer.SerializeToElement("Ava kuju vajab kontrolli.");
var row=new BatchDrawingRow(); row.Assign(BatchDrawingRow.Compute(d,"et"));
check(row.Level==BatchRowLevel.Warn,"guidance: strong scale cannot hide unsafe hole geometry");
check(row.NeedsContourChoice,"guidance: unsafe geometry requires explicit contour review");
row.Reviewed=true; check(!row.Reviewed,"guidance: checkbox cannot bypass contour review");
row.RealWidth=200; check(row.NeedsContourChoice&&row.Level!=BatchRowLevel.Ok,"guidance: editing size does not approve unsafe geometry");
row.Confirm(new(){new Part {WidthMm=100,HeightMm=50,Outlines=d.Contours.Select(c=>c.Points).ToList()}});
check(!row.NeedsContourChoice&&row.Reviewed,"guidance: explicit manual part confirmation resolves the review");
// A measured-looking framed fixture with two nested hole alternatives sharing boundary vertices.
PreparedContour Ring(int id, params Point2D[] p)=>new(){Id=id,Selected=true,Points=p.ToList(),Area=NestGeometry.Area(p.ToList())};
var framed=new PreparedDrawing {Contours=new(){
 Ring(0,new(0,0),new(420,0),new(420,297),new(0,297)),
 Ring(1,new(50,50),new(250,50),new(250,150),new(50,150)),
 Ring(2,new(90,90),new(110,90),new(110,110),new(90,110)),
 Ring(3,new(100,90),new(105,100),new(100,110))}};
check(DrawingContourSelection.Apply(framed),"guidance: synthetic frame and principal view are recognized");
var made=DrawingContours.MakeParts(framed.Contours.Where(c=>c.Selected).Select(c=>c.Points),200,"boundary");
check(made.Count==1&&Math.Abs(made[0].WidthMm-200)<1e-6,"guidance: boundary alternatives do not create an extra material island");
framed.Scale=new DwgScaleDecision {State=DwgScaleState.Ok,Scale=1,FillsRealSize=true,Evidence=3};
var actual=new BatchDrawingRow(); actual.Assign(BatchDrawingRow.Compute(framed,"en"));
check(actual.NeedsContourChoice&&actual.Level==BatchRowLevel.Warn,"guidance: actual touching-hole selection cannot become green with strong scale");
foreach(var touch in new[]{new[]{new Point2D(90,100),new Point2D(100,95),new Point2D(100,105)},new[]{new Point2D(110,100),new Point2D(100,105),new Point2D(100,95)},new[]{new Point2D(100,90),new Point2D(105,100),new Point2D(95,100)},new[]{new Point2D(100,110),new Point2D(95,100),new Point2D(105,100)}}) {
 var mirrored=new PreparedDrawing {Contours=new(){Ring(0,new(0,0),new(420,0),new(420,297),new(0,297)),Ring(1,new(50,50),new(250,50),new(250,150),new(50,150)),Ring(2,new(90,90),new(110,90),new(110,110),new(90,110)),Ring(3,touch)}};
 DrawingContourSelection.Apply(mirrored);mirrored.Scale=new(){State=DwgScaleState.Ok,Scale=1,FillsRealSize=true,Evidence=3};var tested=new BatchDrawingRow();tested.Assign(BatchDrawingRow.Compute(mirrored,"en"));
 check(tested.NeedsContourChoice&&tested.Level==BatchRowLevel.Warn,$"guidance: hole contact at ({touch[0].X},{touch[0].Y}) always requires review");
}
var window=new DrawingBatchPreparationWindow();
try {
 const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
 var wt=window.GetType();var add=wt.GetMethod("AddRow",flags)!;var offer=wt.GetMethod("OfferGuidance",flags)!;
 add.Invoke(window,new object[]{"queue-a.dxf"});add.Invoke(window,new object[]{"queue-b.dxf"});
 var rows=(System.Collections.IList)wt.GetField("rows",flags)!.GetValue(window)!;
 foreach(BatchDrawingRow pending in rows) {pending.Assign(BatchDrawingRow.Compute(framed,"et"));offer.Invoke(window,new object[]{pending});offer.Invoke(window,new object[]{pending});}
 var queue=(System.Collections.ICollection)wt.GetField("guidanceQueue",flags)!.GetValue(window)!;
 check(queue.Count==2,"guidance: ambiguous files queue once per revision without opening multiple editors");
 check(wt.GetField("activeGuidance",flags)!.GetValue(window)==null,"guidance: a hidden batch never steals focus with automatic modal review");
 wt.GetMethod("ResetBatch",flags)!.Invoke(window,null);
 var session=(DrawingRoleSession)wt.GetField("roleSession",flags)!.GetValue(window)!;
 check(rows.Count==0&&queue.Count==0&&session.FilePaths.Count==0&&session.Rules.Count==0,"guidance: new batch resets rows, review queue and rule scope together");
} finally {window.Close();}
}
}