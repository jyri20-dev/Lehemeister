using System.Security.Cryptography;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using netDxf;
using netDxf.Blocks;
using netDxf.Entities;
using netDxf.Tables;

static class RoleChecks
{
    public static int Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "drawingprep-roles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        int passed = 0, failed = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); passed++; Console.WriteLine("PASS: " + name); }
        void Scenario(string name, Action test) { try { test(); } catch (Exception ex) { failed++; Console.WriteLine("FAIL: " + name + ": " + ex.Message); } }
        try
        {
            string legacy = Path.Combine(dir, "legacy.dxf");
            File.WriteAllText(legacy, Legacy());
            Scenario("legacy source metadata and raw preview", () =>
            {
                var source = DxfImportService.ReadSourceAsync(legacy).GetAwaiter().GetResult();
                Check(source.Objects.Count >= 11, "legacy captures cut, open marking, hidden and reference source objects");
                Check(source.Objects.Single(o => o.Handle == "10").EffectiveRgb == 0x00ff00, "legacy ByLayer resolves green");
                Check(source.Objects.Single(o => o.Handle == "11").EffectiveRgb == 0xffff00, "legacy ByLayer resolves yellow");
                var trueColor = source.Objects.Single(o => o.Handle == "12");
                Check(trueColor.ColorMode == SourceColorMode.TrueColor && trueColor.EffectiveRgb == 0x123456, "legacy TrueColor takes priority over ACI");
                Check(!source.Objects.Single(o => o.Handle == "13").IsVisible, "legacy hidden geometry retained without becoming active");
                Check(source.Objects.Any(o => o.Kind == "TEXT" && o.ReferenceText == "100 mm" && o.Points.Count > 0), "legacy text anchor retained for source view");
                Check(source.Objects.Any(o => o.Kind == "DIMENSION" && o.Points.Count >= 2 && !o.GeometrySupported), "legacy dimension anchors retained as reference only");
                var repeated = source.Objects.Where(o => o.Handle == "B1").ToList();
                Check(repeated.Count == 2 && repeated.Select(o => o.Id).Distinct().Count() == 2, "repeated INSERT instance IDs are distinct");
                Check(repeated.Select(o => o.EffectiveRgb).ToHashSet().SetEquals(new int?[] { 0xffff00, 0x0000ff }), "ByBlock resolves through each INSERT color");
                Check(source.Objects.Where(o => o.Handle == "B2").All(o => o.Layer == "CUT" && o.EffectiveRgb == 0x00ff00), "block layer 0 inherits effective layer before ByLayer color");
                Check(source.ContentHash == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(legacy))), "source hash records original file");
                var again = DxfImportService.ReadSourceAsync(legacy).GetAwaiter().GetResult();
                Check(source.Objects.Select(o => o.Id).SequenceEqual(again.Objects.Select(o => o.Id)), "source IDs are stable across rereading identical file");
            });
            Scenario("modern source metadata and nested inserts", () =>
            {
                string path = Path.Combine(dir, "modern.dxf");
                var doc = new DxfDocument();
                var layer = new Layer("MARK") { Color = AciColor.Yellow };
                var inner = new Block("INNER");
                inner.Entities.Add(new Line(new Vector2(0,0), new Vector2(10,0)) { Color = AciColor.ByBlock });
                var outer = new Block("OUTER");
                outer.Entities.Add(new Insert(inner, new Vector3(5,0,0)) { Color = AciColor.ByBlock });
                doc.Entities.Add(new Insert(outer, new Vector3(20,30,0)) { Layer = layer, Color = AciColor.Green, Rotation = 90 });
                doc.Entities.Add(new Circle(new Vector2(1,2), 3) { Color = new AciColor(18,52,86) });
                doc.Entities.Add(new Text("source", new Vector2(7,9), 2));
                doc.Save(path);
                var source = DxfImportService.ReadSourceAsync(path).GetAwaiter().GetResult();
                var line = source.Objects.Single(o => o.Kind == "LINE");
                Check(line.Layer == "MARK" && line.EffectiveRgb == 0x00ff00 && line.BlockPath.Contains("/"), "nested ByBlock color and layer propagation");
                Check(Math.Abs(line.Points[0].X-20)<1e-6 && Math.Abs(line.Points[0].Y-35)<1e-6, "nested geometry uses world transform");
                Check(source.Objects.Single(o => o.Kind == "CIRCLE").EffectiveRgb == 0x123456, "modern true color captured");
                Check(source.Objects.Any(o => o.Kind == "TEXT" && o.ReferenceText == "source"), "modern annotation retained");
            });
            var item = new SourceObject { Id="one", Layer="CUT", EffectiveRgb=0x00ff00, IsVisible=true, GeometrySupported=true,
                Closed=true, Points=Array.AsReadOnly(new[] {new Point2D(10,20),new Point2D(110,20),new Point2D(110,70),new Point2D(10,70)}), DefaultRole=DrawingObjectRole.Cut, SuggestedRole=DrawingObjectRole.Cut };
            var mark = new SourceObject { Id="mark",Layer="MARK",EffectiveRgb=0xffff00,IsVisible=true,GeometrySupported=true,
                Points=Array.AsReadOnly(new[] {new Point2D(20,30),new Point2D(30,30)}),DefaultRole=DrawingObjectRole.Exclude,SuggestedRole=DrawingObjectRole.Engrave };
            var docSource = new SourceDrawing { SourcePath=legacy,InsUnits=4,Objects=Array.AsReadOnly(new[] {item,mark}) };
            Scenario("rule conflicts and overrides", () =>
            {
                var rules = new[] {new SourceRoleRule("cut",Layer:"CUT",Role:DrawingObjectRole.Cut),new SourceRoleRule("engrave",Rgb:0x00ff00,Role:DrawingObjectRole.Engrave)};
                var conflict = SourceRoleEvaluator.Evaluate(docSource,new DrawingRoleSelection { Rules=rules });
                Check(conflict.IsBlocked && conflict.Conflicts.Contains("one"), "equal-priority different role rules block");
                var fixedSelection = new DrawingRoleSelection { Rules=rules,ObjectOverrides=new Dictionary<string,DrawingObjectRole>{{"one",DrawingObjectRole.Cut}} };
                Check(!SourceRoleEvaluator.Evaluate(docSource,fixedSelection).IsBlocked, "manual object override takes priority over conflicting rules");
                var defaults = SourceRoleEvaluator.Evaluate(docSource,new DrawingRoleSelection());
                Check(defaults.Roles["mark"]==DrawingObjectRole.Exclude, "yellow is a suggestion until the operator confirms it");
                Check(item.Layer=="CUT" && mark.DefaultRole==DrawingObjectRole.Exclude, "evaluation leaves source snapshot unchanged");
            });
            Scenario("unsupported roles and hidden geometry", () =>
            {
                var refs = docSource with {Objects=Array.AsReadOnly(new[] {item,mark with {Id="text",Kind="TEXT",GeometrySupported=false},mark with {Id="hidden",IsVisible=false}})};
                var evaluated=SourceRoleEvaluator.Evaluate(refs,new DrawingRoleSelection {Rules=new[]{new SourceRoleRule("mark",Layer:"MARK",Role:DrawingObjectRole.Engrave)}});
                Check(evaluated.IsBlocked && evaluated.Diagnostics.Any(d=>d.Code=="ROLE_UNSUPPORTED"), "unsupported selected engraving blocks rather than disappearing");
                Check(evaluated.Roles["hidden"]==DrawingObjectRole.Exclude, "batch color/layer rule cannot turn hidden source into cut or engraving");
                var unknown=SourceRoleEvaluator.Evaluate(docSource,new DrawingRoleSelection { ObjectOverrides=new Dictionary<string,DrawingObjectRole>{{"missing",DrawingObjectRole.Cut}} });
                Check(unknown.IsBlocked, "stale object IDs block changed-source analysis");
            });
            Scenario("role geometry separation and open cut confirmation", () =>
            {
                var selection = new DrawingRoleSelection {Revision=7,Rules=new[]{new SourceRoleRule("yellow",Layer:"MARK",Role:DrawingObjectRole.Engrave)}};
                var result=DrawingRoleService.AnalyzeAsync(docSource,selection,dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(!result.IsBlocked && result.Drawing.Contours.Count==1 && result.Engravings.Count==1 && result.OpenCuts.Count==0, "engraving stays out of cut contour assembly");
                Check(result.Revision==7 && ReferenceEquals(result.Drawing.Source,docSource), "analysis returns revision and unchanged source");
                Check(Math.Abs(result.Drawing.Contours[0].Area-5000)<1e-6, "open engraving leaves cut material area unchanged");
                var cutSelection=selection with {ObjectOverrides=new Dictionary<string,DrawingObjectRole>{{"mark",DrawingObjectRole.Cut}}};
                var unconfirmed=DrawingRoleService.AnalyzeAsync(docSource,cutSelection,dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(unconfirmed.IsBlocked && unconfirmed.Evaluation.Diagnostics.Any(d=>d.Code=="OPEN_CUT_UNCONFIRMED"), "open source cut requires explicit confirmation");
                var confirmed=DrawingRoleService.AnalyzeAsync(docSource,cutSelection with {ConfirmedOpenCutIds=new HashSet<string>{"mark"}},dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(!confirmed.IsBlocked && confirmed.OpenCuts.Single().Id=="mark" && confirmed.Drawing.Contours.Count==1, "confirmed internal open cut returned separately");
                var closedMark=docSource with {Objects=Array.AsReadOnly(new[]{item,mark with {Closed=true,Points=Array.AsReadOnly(new[]{new Point2D(20,30),new Point2D(30,30),new Point2D(30,40),new Point2D(20,40)})}})};
                var closed=DrawingRoleService.AnalyzeAsync(closedMark,selection,dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(closed.Drawing.Contours.Count==1 && closed.Engravings.Single().Closed, "closed engraving is not converted to a cut hole or material island");
            });
            Scenario("legacy preparation attaches source", () =>
            {
                string path=Path.Combine(dir,"prepared.dxf");
                var doc=new DxfDocument();doc.DrawingVariables.InsUnits=netDxf.Units.DrawingUnits.Millimeters;
                doc.Entities.Add(new Polyline2D(new[]{new Vector2(0,0),new Vector2(100,0),new Vector2(100,50),new Vector2(0,50)},true));
                doc.Entities.Add(new Line(new Vector2(20,20),new Vector2(30,20)){Layer=new Layer("BEND") {Color=AciColor.Yellow}});doc.Save(path);
                var prepared=DrawingPreparationService.AnalyzeAsync(new Dictionary<string,object>{{"input",path}},dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(prepared.Source!=null && prepared.Source.Objects.Any(o=>o.Layer=="BEND"&&!o.Closed),"legacy cleaner attaches unfiltered source alongside unchanged selected contours");
                Check(prepared.Contours.Count==1,"legacy default keeps existing cut-only output");
            });
            Scenario("provenance survives line stitching and duplicates", () =>
            {
                SourceObject Line(string id,double x1,double y1,double x2,double y2)=>new(){Id=id,Kind="LINE",Layer="CUT",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,
                    Points=Array.AsReadOnly(new[]{new Point2D(x1,y1),new Point2D(x2,y2)})};
                var lines=new[]{Line("a",0,0,100,0),Line("b",100,0,100,50),Line("c",100,50,0,50),Line("d",0,50,0,0),Line("duplicate",0,0,100,0)};
                var source=docSource with {Objects=Array.AsReadOnly(lines)};
                var result=DrawingRoleService.AnalyzeAsync(source,new DrawingRoleSelection(),dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(!result.IsBlocked && result.OpenCuts.Count==0,"open LINE entities that assemble a closed outer do not require internal-cut confirmation");
                Check(result.Drawing.Contours.Single().SourceObjectIds.ToHashSet().SetEquals(lines.Select(o=>o.Id)),"stitched closed contour preserves all original IDs including duplicate edges");
                var split=source with {Objects=Array.AsReadOnly(lines.Append(Line("inside-a",20,20,30,20)).Append(Line("inside-b",30,20,30,30)).ToArray())};
                var confirmed=new DrawingRoleSelection{ConfirmedOpenCutIds=new HashSet<string>{"inside-a","inside-b"}};
                var open=DrawingRoleService.AnalyzeAsync(split,confirmed,dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(!open.IsBlocked&&open.OpenCuts.Count==1&&open.OpenCuts[0].SourceObjectIds.ToHashSet().SetEquals(new[]{"inside-a","inside-b"}),"stitched internal open path preserves contributors and needs one combined pierce path");
                var outside=source with {Objects=Array.AsReadOnly(lines.Append(Line("outside",90,20,110,20)).ToArray())};
                var outsideResult=DrawingRoleService.AnalyzeAsync(outside,new DrawingRoleSelection{ConfirmedOpenCutIds=new HashSet<string>{"outside"}},dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(outsideResult.IsBlocked&&outsideResult.Evaluation.Diagnostics.Any(d=>d.Code=="OPEN_CUT_OUTSIDE"),"operator cannot confirm broken exterior as internal open cut");
            });
            Scenario("failed geometry source rescue and original evidence", () =>
            {
                var read=DrawingPreparationService.ReadSourceAsync(legacy,dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(read.Objects.Any(o=>o.Kind=="LINE")&&read.Objects.Any(o=>o.Kind=="DIMENSION"),"source rescue works without closed geometry and keeps dimensions");
                var evidence=new DrawingHints{Source="dxf"};
                evidence.Dimensions.Add(new DimensionEvidence("linear",100,100,1,10,20,110,20,true));
                var withHints=docSource with {Hints=evidence};
                var analyzed=DrawingRoleService.AnalyzeAsync(withHints,new DrawingRoleSelection(),dir,CancellationToken.None).GetAwaiter().GetResult();
                Check(ReferenceEquals(analyzed.Drawing.Hints,evidence),"role reanalysis preserves original per-file scale evidence");
                string json=System.Text.Json.JsonSerializer.Serialize(analyzed.Drawing);
                Check(!json.Contains("ContentHash")&&!json.Contains("EffectiveRgb"),"prepared drawing history does not serialize full source snapshots");
                using var cts=new CancellationTokenSource();cts.Cancel();
                bool canceled=false;
                try{DxfImportService.ReadSourceAsync(legacy,cancellationToken:cts.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){canceled=true;}
                Check(canceled,"source loading respects cancellation");
                canceled=false;try{DrawingRoleService.AnalyzeAsync(docSource,new DrawingRoleSelection(),dir,cts.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){canceled=true;}
                Check(canceled,"role analysis respects cancellation");
            });
            Scenario("binary source fidelity must be explicit", () =>
            {
                string path=Path.Combine(dir,"binary-region.dxf");var doc=new DxfDocument();
                doc.Entities.Add(new Polyline2D(new[]{new Vector2(0,0),new Vector2(100,0),new Vector2(100,50),new Vector2(0,50)},true));
                Check(doc.Save(path,true),"binary source fixture saves");
                byte[] data=File.ReadAllBytes(path);
                int Find(string text,int start) {var needle=System.Text.Encoding.ASCII.GetBytes(text+"\0");for(int i=start;i<=data.Length-needle.Length;i++)if(data.AsSpan(i,needle.Length).SequenceEqual(needle))return i;throw new Exception("Missing binary token "+text);}
                int entitySection=Find("ENTITIES",0),endSection=Find("ENDSEC",entitySection);
                using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream)) {
                    void Pair(ushort code,string value){writer.Write(code);writer.Write(System.Text.Encoding.ASCII.GetBytes(value));writer.Write((byte)0);}
                    writer.Write(data,0,endSection-2);Pair(0,"REGION");Pair(5,"FF1");Pair(8,"0");Pair(100,"AcDbEntity");Pair(100,"AcDbModelerGeometry");Pair(1,"ABCDEF");
                    writer.Write(data,endSection-2,data.Length-endSection+2);File.WriteAllBytes(path,stream.ToArray());
                }
                var source=DxfImportService.ReadSourceAsync(path).GetAwaiter().GetResult();
                Check(source.Objects.Any(o=>o.GeometrySupported),"binary source keeps readable cut geometry");
                Check(source.Diagnostics.Any(d=>d.Code=="SOURCE_BINARY_FIDELITY"&&d.Severity==ImportSeverity.Blocking),"binary source explicitly blocks incomplete unsupported-object inventory");
                Check(SourceRoleEvaluator.Evaluate(source,new()).IsBlocked,"binary source fidelity cannot be confirmed by assigning visible roles");
                Check(!DxfImportService.Parse(path).Diagnostics.Any(d=>d.Code=="SOURCE_BINARY_FIDELITY"),"ordinary legacy binary import is unchanged by source-preview gate");
            });
            Scenario("source fidelity for unusual layers and lost modern entities", () =>
            {
                string unusual=Path.Combine(dir,"unusual-layer.dxf");
                File.WriteAllText(unusual,Legacy().Replace("CUT","CUT/RAW"));
                var parsed=DxfImportService.ReadSourceAsync(unusual).GetAwaiter().GetResult();
                Check(parsed.Objects.Where(o=>o.Handle=="10"||o.Handle=="B2").All(o=>o.Layer=="CUT/RAW"),"legacy original layer names survive safe netDxf name mapping and block inheritance");
                string missing=Path.Combine(dir,"modern-unreadable.dxf");
                var regionDoc=new DxfDocument();regionDoc.Entities.Add(new Line(new Vector2(0,0),new Vector2(100,0)){Layer=new Layer("CUT")});regionDoc.Save(missing);
                var rawLines=File.ReadAllLines(missing).ToList();
                int entitySection=rawLines.FindIndex(line=>line.Trim()=="ENTITIES");
                int endSection=rawLines.FindIndex(entitySection+1,line=>line.Trim()=="ENDSEC");
                rawLines.InsertRange(endSection-1,new[]{"0","REGION","5","FF1","8","CUT","10","3","20","4"});
                File.WriteAllLines(missing,rawLines);
                var unknown=DxfImportService.ReadSourceAsync(missing).GetAwaiter().GetResult();
                Check(unknown.Objects.Any(o=>o.Kind=="REGION"&&!o.GeometrySupported),"unsupported modern source entities remain represented for manual exclusion");
            });            Scenario("selected CUT segment preservation",()=>RoleLossChecks.Run(Check));
            Console.WriteLine($"Roles: {passed} checks passed, {failed} scenarios failed.");
            return failed==0?0:1;
        }
        finally { try { Directory.Delete(dir,true); } catch(IOException) {} }
    }

    private static string Legacy()
    {
        string Pair(int c, object v)=>c+"\n"+v+"\n";
        string Line(string h,string layer,int color,double y)=>"0\nLINE\n5\n"+h+"\n8\n"+layer+"\n62\n"+color+"\n10\n0\n20\n"+y+"\n11\n10\n21\n"+y+"\n";
        return "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLAYER\n"+
            "0\nLAYER\n2\nCUT\n62\n3\n0\nLAYER\n2\nMARK\n62\n2\n0\nLAYER\n2\nHIDDEN\n62\n-3\n0\nENDTAB\n0\nENDSEC\n"+
            "0\nSECTION\n2\nBLOCKS\n0\nBLOCK\n2\nUNIT\n10\n0\n20\n0\n"+Line("B1","0",0,0)+Line("B2","0",256,5)+"0\nENDBLK\n0\nENDSEC\n"+
            "0\nSECTION\n2\nENTITIES\n"+Line("10","CUT",256,0)+Line("11","MARK",256,10)+Line("12","CUT",1,20)+Pair(420,0x123456)+Line("13","HIDDEN",256,30)+
            "0\nTEXT\n5\n14\n8\nMARK\n1\n100 mm\n10\n2\n20\n40\n40\n2\n"+
            "0\nDIMENSION\n5\n15\n8\nMARK\n1\n100\n10\n0\n20\n45\n13\n0\n23\n40\n14\n100\n24\n40\n"+
            "0\nINSERT\n5\n20\n2\nUNIT\n8\nCUT\n62\n2\n10\n0\n20\n50\n0\nINSERT\n5\n21\n2\nUNIT\n8\nCUT\n62\n5\n10\n100\n20\n50\n"+
            Line("16","MARK",2,60)+"0\nENDSEC\n0\nEOF\n";
    }
}
