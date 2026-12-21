using System.IO;
using System.Text.Json;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
static class MachiningExportGuardSmoke {
 public static void Run(Action<bool,string> check) {
  var part=new Part {Id="machining",Name="plate",Quantity=1,WidthMm=100,HeightMm=50,Outlines=new(){new(){new(0,0),new(100,0),new(100,50),new(0,50)}}};
  NestSheet Sheet(Part p)=>new(){Width=200,Height=100,PlacedParts=new(){new(){Part=p,X=5,Y=5,Width=100,Height=50}}};
  Part Copy(Part p)=>JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(p))!;
  var original=Copy(part);var sheets=new List<NestSheet>{Sheet(original)};
  check(LayoutRebuild.MatchesInput(sheets,new[]{part}),"machining guard: unchanged ordinary cut layout remains reusable");
  part.EngravingPaths.Add(new(){Id="mark",SourceObjectIds=new(){"source-mark"},Points=new(){new(10,10),new(20,15)}});
  check(!LayoutRebuild.MatchesInput(sheets,new[]{part}),"machining guard: adding engraving invalidates the previous nesting incumbent");
  original=Copy(part);sheets=new(){Sheet(original)};
  part.EngravingPaths[0].Points[1]=new(30,15);
  check(!LayoutRebuild.MatchesInput(sheets,new[]{part}),"machining guard: changed engraving coordinates invalidate prior nested geometry");
  original=Copy(part);sheets=new(){Sheet(original)};
  part.OpenCutPaths.Add(new(){Id="slot",Points=new(){new(40,10),new(40,20)}});
  check(!LayoutRebuild.MatchesInput(sheets,new[]{part}),"machining guard: added open cut invalidates prior nested geometry");
  string dir=Path.Combine(Path.GetTempPath(),"machining-guards-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
  try {
   foreach(bool engraving in new[]{true,false}) {
    var annotated=Copy(part);if(engraving)annotated.OpenCutPaths.Clear();else annotated.EngravingPaths.Clear();
    string file=Path.Combine(dir,engraving?"engraving.xml":"open-cut.xml");bool blocked=false;
    try{NestingXmlExportService.Export(file,new[]{Sheet(annotated)});}catch(InvalidDataException){blocked=true;}
    check(blocked&&!File.Exists(file),"machining guard: XML explicitly refuses unsupported "+(engraving?"engraving":"open cut")+" without partial output");
   }
   var ordinary=Copy(part);ordinary.OpenCutPaths.Clear();ordinary.EngravingPaths.Clear();string output=Path.Combine(dir,"ordinary.xml");NestingXmlExportService.Export(output,new[]{Sheet(ordinary)});
   check(File.Exists(output),"machining guard: ordinary cut-only XML remains available");
   foreach(bool engraving in new[]{true,false}) {
    var annotated=Copy(part);if(engraving)annotated.OpenCutPaths.Clear();else annotated.EngravingPaths.Clear();
    string file=Path.Combine(dir,engraving?"engraving.dxf":"open-cut.dxf");PreparedDxfExportService.Export(file,new[]{annotated});
    bool blocked=false;try{DxfImportService.Parse(file);}catch(InvalidDataException){blocked=true;}
    check(blocked,"machining guard: ordinary DXF reimport explicitly refuses confirmed "+(engraving?"engraving":"open cut")+" instead of dropping paths");
    check(DxfImportService.ReadSourceAsync(file).GetAwaiter().GetResult().Objects.Count>1,"machining guard: source cleaner can still read annotated DXF for role review");
   }
   string cutOnly=Path.Combine(dir,"cut-only.dxf");PreparedDxfExportService.Export(cutOnly,new[]{ordinary});
   check(DxfImportService.Parse(cutOnly).Part.Outlines.Count==1,"machining guard: own cut-only DXF remains ordinarily importable");
  }finally{Directory.Delete(dir,true);}
 }
}