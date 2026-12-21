using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;

// Producer/consumer regressions: actual Python inspection/trace and actual OCR adapter,
// with only the external recognition process controlled for deterministic numeric rereads.
static class DocumentProducerSmoke
{
    static void Click(Window w,string name)=>((Button)w.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void Pump(Task task)
    {
        var timeout=Stopwatch.StartNew();
        while(!task.IsCompleted&&timeout.Elapsed<TimeSpan.FromSeconds(100))
        {var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(5);}
        if(!task.IsCompleted)throw new TimeoutException("Producer fixture exceeded its bounded wait.");
        task.GetAwaiter().GetResult();
    }
    public static void Run(Action<bool,string> check)
    {
        var previous=SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            RunWithDispatcher(check);
        }
        finally{SynchronizationContext.SetSynchronizationContext(previous);}
    }
    static void RunWithDispatcher(Action<bool,string> check)
    {
        string root=AppContext.BaseDirectory;
        while(!File.Exists(Path.Combine(root,"tools/drawing_import/worker.py")))root=Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar))??throw new DirectoryNotFoundException("Repository root");
        string? python=FindPython(root,out string reason);
        if(python==null){Console.WriteLine("NOT RUN: document producers - the producer checks (real PDF inspection, trace, OCR adapter, export) were NOT run: "+reason+". Set DOCUMENT_TEST_PYTHON to a python.exe that has pypdfium2, pdfminer.six, svgelements, numpy, Pillow and scipy to run them.");return;}
        string dir=Path.Combine(Path.GetTempPath(),"document-producers-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            string script=Path.Combine(root,"tests/drawing_import/make_document_producer_fixture.py");
            var start=new ProcessStartInfo(python){CreateNoWindow=true,WorkingDirectory=dir};
            foreach(string arg in new[]{"-I","-B",script,dir})start.ArgumentList.Add(arg);
            var made=new DocumentProcessRunner().RunAsync(start,new(TimeSpan.FromSeconds(20),1L<<30,65536,65536),new(TimeProvider.System,TimeSpan.FromSeconds(25)),default);
            Pump(made);if(!made.Result.Success)throw new InvalidOperationException(made.Result.Error+made.Result.Stderr);
            var importer=new DocumentImportEngine(pythonPath:python,workerPath:Path.Combine(root,"tools/drawing_import/worker.py"));
            var inspect=importer.InspectAsync(Path.Combine(dir,"vector.pdf"),1,dir,default);Pump(inspect);var page=inspect.Result;
            check(page.Bounds.Width==700&&page.RasterPlacements.IsEmpty&&page.ViewProposals.Length>0,"producer: actual vector PDF inspection retains preview components and no native raster");
            var request=new DocumentAnalysisRequest{RequestId="trace",SourceId=page.SourceId,SourceSha256=page.SourceSha256,PartId="trace-part",Revision=0,
                InputPath=Path.Combine(dir,"vector.pdf"),WorkArea=new(90,90,610,310),SeedPoint=new(150,150),ThresholdMode=DocumentThresholdMode.Manual,Threshold=128,SimplificationSourceUnits=.1};
            var traced=importer.AnalyzeAsync(request,dir,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);Pump(traced);
            var proposals=traced.Result.ContourProposals;
            check(proposals.Length>0&&proposals[0].Rings.Length>0&&proposals[0].Rings.All(r=>r.Role==DocumentRingRole.Unresolved),"producer: untouched worker emits unresolved real trace rings");
            if(proposals.IsEmpty)throw new InvalidOperationException(string.Join("; ",traced.Result.Issues));
            Admission(check,page,request,traced.Result);
            Views(check,page);
            Manual(check,page,proposals[0]);
            Closure(check,page,proposals[0],dir);
            Ocr(check,dir);
            ExportPreview(check,page,dir);
        }
        finally {Directory.Delete(dir,true);}
    }
    /// <summary>DOCUMENT_TEST_PYTHON is the explicit override (used as given). Otherwise the Python the application itself uses for the worker (<see cref="PythonImportEngine.Find"/>:
    /// %LOCALAPPDATA%\Calculaator\import-runtime, then next to the program), then the repository's validation runtime (ignored release\ folder, our machines only). A candidate counts only when it imports what the worker needs.</summary>
    static string? FindPython(string root,out string reason)
    {
        string? explicitPython=Environment.GetEnvironmentVariable("DOCUMENT_TEST_PYTHON");
        if(!string.IsNullOrWhiteSpace(explicitPython)){reason="";return explicitPython;}
        var rejected=new List<string>();
        foreach(string? candidate in new[]{PythonImportEngine.Find(),Path.Combine(root,"release/document-validation/publish-41d2071-win-x64/import-runtime/Scripts/python.exe")})
        {
            if(candidate==null||!File.Exists(candidate))continue;
            string? problem=Probe(candidate);
            if(problem==null){reason="";return candidate;}
            rejected.Add(candidate+" ("+problem+")");
        }
        reason=rejected.Count==0?"no Python import engine is installed (Setup-Import.cmd, %LOCALAPPDATA%\\Calculaator\\import-runtime) and DOCUMENT_TEST_PYTHON is not set":"the Python found cannot run the worker: "+string.Join("; ",rejected);
        return null;
    }
    static string? Probe(string python)
    {
        try
        {
            var start=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(string arg in new[]{"-I","-c","import pypdfium2,pdfminer,svgelements,numpy,PIL,scipy"})start.ArgumentList.Add(arg);
            using var process=Process.Start(start)!;
            var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(60000)){try{process.Kill(entireProcessTree:true);}catch(InvalidOperationException){}return "probe timed out";}
            if(process.ExitCode==0)return null;
            string text=(stdout.Result+stderr.Result).Trim().Replace('\n',' ');
            return "import pypdfium2,pdfminer,svgelements,numpy,PIL,scipy failed (exit "+process.ExitCode+"): "+(text.Length>300?text[^300..]:text);
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException){return "does not start: "+ex.Message;}
    }
    static void Admission(Action<bool,string> check,DocumentPage page,DocumentAnalysisRequest request,DocumentAnalysisResult result)
    {
        var w=new DocumentPreparationWindow();
        try
        {
            w.LoadPage(page);w.Session!.AddDraft(new(){Id=request.PartId,ViewId="selected",WorkArea=request.WorkArea,SeedPoint=request.SeedPoint});
            w.Session.RegisterAnalysisRequest(request);check(w.Session.ApplyAnalysis(request.PartId,0,result),"producer I1: real result enters correlated session");
            ((ComboBox)w.FindName("Proposals")).SelectedIndex=1;
            var draft=w.Session.GetDraft(request.PartId);
            check(draft.SelectedProposalId==result.ContourProposals[0].Id&&((ListBox)w.FindName("Rings")).Items.Count>0,
                "producer I1 RED/GREEN: selecting untouched worker proposal presents its identity and nonempty rings");
            check(draft.Proposals.Length==result.ContourProposals.Length&&!draft.HasValidConfirmation&&draft.Calibration==null,"producer I1: alternatives and approval gates retained");
            ((ListBox)w.FindName("Rings")).SelectedIndex=0;Click(w,"RoleOuter");
            check(w.Session.GetDraft(request.PartId).Outer is {Role:DocumentRingRole.Outer,Origin:DocumentOrigin.RasterTrace},
                "producer I1 RED/GREEN: explicit UI role assignment resolves admitted trace");
        }
        finally{w.Close();}
    }
    static void Views(Action<bool,string> check,DocumentPage page)
    {
        var session=new DocumentReviewSession(page);session.AddDraft(new(){Id="view-part",ViewId="selected",WorkArea=page.Bounds,Outer=Outer()});
        session.ApplyEdit("view-part",new DocumentEdit.SetWorkArea(new(90,30,610,310)));
        var draft=session.GetDraft("view-part");
        var text=page.TextSpans.Single(t=>t.OriginalText=="100.0 mm");
        var evidence=new DocumentDimensionAssociation().Associate(draft,page,[text],References());
        check(evidence.Count==1&&evidence[0].RejectionReasons.IsEmpty,"producer I2 RED/GREEN: actual inspect preview glyphs and own outline do not compete with selected work area");
        check(new DocumentMetadataService().Suggest(page,draft,page.TextSpans).Values.ThicknessMm==3,"producer I2 RED/GREEN: actual inspected metadata belongs to selected view");
        var competing=page with{ViewProposals=page.ViewProposals.Add(new(){Id="established-other",WorkArea=new(200,30,400,250)})};
        var competingDraft=draft with{SourceStateFingerprint=DocumentStateFingerprint.ComputePage(competing)};
        check(new DocumentDimensionAssociation().Associate(competingDraft,competing,[text],References())[0].RejectionReasons.Contains("TEXT_VIEW_AMBIGUOUS")
            &&new DocumentMetadataService().Suggest(competing,competingDraft,page.TextSpans).Values.ThicknessMm==null,"producer I2: genuine established competing view still rejects dimension and metadata");
        session.SetMetadata(draft.Id,new("First",3,null,null));
        var decision=new DocumentScaleService().CalibrateTwoPoints(session.GetDraft(draft.Id),new(100,100),new(600,100),100,DocumentScalePolicy.V1);
        session.SetCalibration(draft.Id,new(){Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint});session.Confirm(draft.Id);
        var independent=session.GetDraft(draft.Id);
        session.AddDraft(new(){Id="distant",ViewId="distant-view",WorkArea=page.Bounds});
        session.ApplyEdit("distant",new DocumentEdit.SetWorkArea(new(620,320,690,430)));
        check(ReferenceEquals(independent,session.GetDraft(draft.Id))&&session.GetDraft(draft.Id).HasValidConfirmation,
            "producer I2 RED/GREEN: establishing a disjoint view preserves the exact independent confirmed draft");
        session.ApplyEdit("distant",new DocumentEdit.SetWorkArea(new(630,330,690,440)));
        check(ReferenceEquals(independent,session.GetDraft(draft.Id))&&session.GetDraft(draft.Id).HasValidConfirmation,
            "producer I2 RED/GREEN: moving a disjoint view preserves independent approval and revision");
        // Establish a fresh approval for the separate overlap test below even during behavioral RED.
        decision=new DocumentScaleService().CalibrateTwoPoints(session.GetDraft(draft.Id),new(100,100),new(600,100),100,DocumentScalePolicy.V1);
        session.SetCalibration(draft.Id,new(){Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint});session.Confirm(draft.Id);
        session.AddDraft(new(){Id="second",ViewId="second-view",WorkArea=page.Bounds});
        check(session.GetDraft(draft.Id).HasValidConfirmation,"producer I2: unselected new draft does not invent competing full-page ownership");
        session.ApplyEdit("second",new DocumentEdit.SetWorkArea(new(200,30,400,250)));
        var changed=session.GetDraft(draft.Id);
        check(!changed.HasValidConfirmation&&changed.Calibration==null&&changed.EstablishedViews.Length==2
            &&new DocumentDimensionAssociation().Associate(changed,page,[text],References())[0].RejectionReasons.Contains("TEXT_VIEW_AMBIGUOUS"),
            "producer I2: actual operator work area establishes competing ownership and invalidates other draft approval");
        session.Undo("second");
        check(session.GetDraft(draft.Id).EstablishedViews.Length==1&&!session.GetDraft(draft.Id).HasValidConfirmation
            &&new DocumentDimensionAssociation().Associate(session.GetDraft(draft.Id),page,[text],References())[0].RejectionReasons.IsEmpty,
            "producer I2: undo removes competing selected view but never revives approval");
        session.Redo("second");
        check(new DocumentMetadataService().Suggest(page,session.GetDraft(draft.Id),page.TextSpans).Values.ThicknessMm==null,
            "producer I2: redo restores real competing ownership for metadata");
    }
    static void Manual(Action<bool,string> check,DocumentPage page,DocumentContourProposal proposal)
    {
        // Resolve roles explicitly for this independent I4 regression, retaining the untouched trace geometry/provenance.
        var ring=proposal.Rings.Single(r=>r.Reasons.Contains("OUTER_ROLE_SUGGESTED")) with{Role=DocumentRingRole.Outer};
        var session=new DocumentReviewSession(page);session.AddDraft(new(){Id="manual",ViewId="manual-view",WorkArea=page.Bounds,Outer=ring,Metadata=new("Vector trace",3,null,null)});
        var d=session.GetDraft("manual");var scale=new DocumentScaleService();
        var decision=scale.CalibrateTwoPoints(d,ring.Points[0],ring.Points[1],50,DocumentScalePolicy.V1);
        check(decision.Status==DocumentScaleStatus.Suggested&&decision.RasterPlacementId==null,"producer I4 RED/GREEN: vector-only real trace accepts manual physical PDF calibration");
        if(decision.Status==DocumentScaleStatus.Suggested)
        {
            session.SetCalibration(d.Id,new(){Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint});session.Confirm(d.Id);
            check(session.GetDraft(d.Id).HasValidConfirmation&&session.GetDraft(d.Id).Outer!.Origin==DocumentOrigin.RasterTrace,"producer I4: manual approval and final confirmation preserve raster approximation provenance");
        }
    }
    static void Closure(Action<bool,string> check,DocumentPage page,DocumentContourProposal proposal,string dir)
    {
        var ring=proposal.Rings.Single(r=>r.Reasons.Contains("OUTER_ROLE_SUGGESTED")) with{Role=DocumentRingRole.Outer};
        check(ring.Points[0]==ring.Points[^1],"producer I5: real worker closure repeats first endpoint");
        var session=new DocumentReviewSession(page);session.AddDraft(new(){Id="closure",ViewId="closure-view",WorkArea=page.Bounds});
        session.ApplyEdit("closure",new DocumentEdit.AddRing(ring));
        var original=session.GetDraft("closure").Outer!;
        check(original.Points.Length==ring.Points.Length-1&&original.Points[0]!=original.Points[^1],"producer I5 RED/GREEN: admission normalizes duplicate closure into logical vertices");
        var moved=new Point2D(original.Points[0].X+1,original.Points[0].Y+1);
        session.ApplyEdit("closure",new DocumentEdit.MoveVertex(ring.Id,0,moved));
        check(!session.GetDraft("closure").Outer!.Points.Contains(original.Points[0]),"producer I5 RED/GREEN: moving first logical corner leaves no phantom old closing corner");
        session.Undo("closure");check(session.GetDraft("closure").Outer!.Points.SequenceEqual(original.Points),"producer I5: undo restores logical geometry");
        session.Redo("closure");check(session.GetDraft("closure").Outer!.Points[0]==moved,"producer I5: redo restores moved logical corner");
        session.ApplyEdit("closure",new DocumentEdit.DeleteVertex(ring.Id,0));
        check(session.GetDraft("closure").Outer!.Points.Length==ring.Points.Length-2&&!session.GetDraft("closure").Outer!.Points.Contains(original.Points[0]),"producer I5 RED/GREEN: deletion removes one logical corner including closure alias");
        session.ApplyEdit("closure",new DocumentEdit.AddVertex(ring.Id,0,original.Points[0]));
        check(session.GetDraft("closure").Outer!.Points.SequenceEqual(original.Points),"producer I5: insertion restores original logical ring");
        session.Undo("closure");check(session.GetDraft("closure").Outer!.Points.Length==original.Points.Length-1,"producer I5: undo insertion restores deletion");
        session.Undo("closure");check(session.GetDraft("closure").Outer!.Points[0]==moved,"producer I5: undo deletion restores moved corner");
        session.Redo("closure");session.Redo("closure");
        session.SetMetadata("closure",new("Trace edited",3,null,null));
        var d=session.GetDraft("closure");var decision=new DocumentScaleService().CalibrateTwoPoints(d,original.Points[0],original.Points[1],50,DocumentScalePolicy.V1);
        session.SetCalibration(d.Id,new(){Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint});session.Confirm(d.Id);
        var service=new DocumentExportService();var export=service.ExportAsync(service.Plan(dir,[session.GetDraft(d.Id)]),default);Pump(export);
        check(export.Result.Completed&&export.Result.Results.Single().IndependentReadbackVerified,
            "producer I5: real trace move/delete/insert/undo/redo roundtrips with exact prepared geometry and independent native DXF reopen");
    }
    static DocumentRing Outer()=>new(){Id="outer",Role=DocumentRingRole.Outer,Origin=DocumentOrigin.Manual,Closed=true,Points=[new(100,100),new(600,100),new(600,300),new(100,300)]};
    static DocumentReferencePrimitive[] References()
    {
        DocumentReferencePrimitive R(string id,DocumentReferenceKind kind,params Point2D[] p)=>new(){Id=id,Kind=kind,Points=[..p],Origin=DocumentOrigin.PdfVector,VisibilityVerified=true};
        return [R("stem",DocumentReferenceKind.Stroke,new(100,80),new(600,80)),R("a",DocumentReferenceKind.ArrowTip,new(100,80),new(106,77),new(106,83)),
            R("b",DocumentReferenceKind.ArrowTip,new(600,80),new(594,77),new(594,83)),R("ea",DocumentReferenceKind.Extension,new(100,100),new(100,75)),R("eb",DocumentReferenceKind.Extension,new(600,100),new(600,75))];
    }
    static void Ocr(Action<bool,string> check,string dir)
    {
        string runtime=Path.Combine(dir,"controlled-ocr");Directory.CreateDirectory(Path.Combine(runtime,"tessdata"));
        foreach(string f in new[]{"tesseract.exe","tessdata/eng.traineddata","tessdata/est.traineddata"})File.WriteAllText(Path.Combine(runtime,f),"Controlled process boundary");
        string image=Path.Combine(dir,"ocr.png");var pixels=Enumerable.Repeat((byte)255,700*450).ToArray();
        using(var stream=File.Create(image)){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(700,450,96,96,PixelFormats.Gray8,null,pixels,700)));encoder.Save(stream);}
        var tile=new DocumentAnalysisTile{ImagePath=image,NativeWidth=700,NativeHeight=450,RequestId="ocr",SourceId="ocr-source",PartId="ocr-part",Revision=7,SourceSha256=new string('a',64)};
        var token=new DocumentTextSpan{Id="number",OriginalText="100.0 mm",Confidence=96,Origin=DocumentOrigin.Ocr,Quad=[new(300,55),new(350,55),new(350,70),new(300,70)]};
        var task=new DocumentOcrEngine(new NumericRunner(),runtime).VerifyNumberAsync(tile,token,new(TimeProvider.System,TimeSpan.FromSeconds(20)),default);Pump(task);
        check(task.Result.Available&&task.Result.Confidence>=90&&task.Result.Revision==7,"producer I3: real adapter returns independent mapped numeric reread");
        token=token with{Verification=task.Result};
        var placement=new DocumentRasterPlacement{Id="pixels",NativeWidth=700,NativeHeight=450,ClipPolygon=[new(0,0),new(700,0),new(700,450),new(0,450)]};
        var page=new DocumentPage{Id="ocr-page",SourceId=tile.SourceId,SourceSha256=tile.SourceSha256,SourceUnit=DocumentSourceUnit.ImagePixel,Bounds=new(0,0,700,450),RasterPlacements=[placement]};
        var d=new DocumentPartDraft{Id=tile.PartId,PageId=page.Id,ViewId="ocr-view",SourceId=page.SourceId,SourceSha256=page.SourceSha256,SourceUnit=page.SourceUnit,WorkArea=page.Bounds,
            SourceStateFingerprint=DocumentStateFingerprint.ComputePage(page),RasterPlacements=page.RasterPlacements,AnalysisRequestId=tile.RequestId,AnalysisRevision=tile.Revision,Outer=Outer()};
        var geometry=References().Select(r=>r with{Origin=DocumentOrigin.RasterTrace,RasterPlacementId="pixels",StartUncertaintyPx=.1,EndUncertaintyPx=.1}).ToArray();
        var evidence=new DocumentDimensionAssociation().Associate(d,page,[token],geometry).ToImmutableArray();
        d=d with{DimensionEvidence=evidence};
        check(evidence[0].RejectionReasons.IsEmpty&&evidence[0].Verification?.RasterPlacementId=="pixels"&&new DocumentScaleService().Evaluate(d,evidence,DocumentScalePolicy.V1).Status==DocumentScaleStatus.Suggested,
            "producer I3 RED/GREEN: actual adapter reread resolves unique native owner through association to Suggested");
        foreach(var placements in new ImmutableArray<DocumentRasterPlacement>[] {[],[placement,placement with{Id="overlap"}],[placement with{ClipPolygon=[]}],[placement,placement with{Id="unknown",ClipPolygon=[]}]})
        {
            var p=page with{RasterPlacements=placements};var draft=d with{RasterPlacements=placements,SourceStateFingerprint=DocumentStateFingerprint.ComputePage(p),DimensionEvidence=[]};
            check(new DocumentDimensionAssociation().Associate(draft,p,[token],geometry)[0].RejectionReasons.Length>0,"producer I3: absent, overlapping or unknown-clip ownership stays rejected");
        }
        foreach(var verification in new[]{task.Result with{RasterPlacementId="invented"},task.Result with{Revision=8},
            task.Result with{Confidence=89},task.Result with{VerificationToSource=new(1,0,0,1,600,350)},
            task.Result with{Text="1000 mm"}})
            check(new DocumentDimensionAssociation().Associate(d,page,[token with{Verification=verification}],geometry)[0].RejectionReasons.Length>0,
                "producer I3: claimed owner, correlation, confidence, mapped region and decimal disagreement cannot be repaired by owner binding");
        var contained=new DocumentRasterPlacement{Id="small",NativeWidth=2,NativeHeight=2,NativeToSource=new(1,0,0,1,320,60)};
        var overlapPage=page with{RasterPlacements=[placement,contained]};
        var overlapDraft=d with{RasterPlacements=overlapPage.RasterPlacements,SourceStateFingerprint=DocumentStateFingerprint.ComputePage(overlapPage)};
        check(new DocumentDimensionAssociation().Associate(overlapDraft,overlapPage,[token],geometry)[0].RejectionReasons.Length>0,
            "producer I3: small unknown owner wholly inside token region remains ambiguous");
    }
    sealed class NumericRunner:DocumentProcessRunner
    {
        public override Task<DocumentProcessResult> RunAsync(ProcessStartInfo start,DocumentProcessLimits limits,DocumentDeadline deadline,CancellationToken ct)
            =>Task.FromResult(new DocumentProcessResult(0,"level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n5\t1\t1\t1\t1\t1\t6\t6\t50\t15\t97\t100.0 mm\n",""));
    }
    static void ExportPreview(Action<bool,string> check,DocumentPage page,string dir)
    {
        var w=new DocumentPreparationWindow(null,new DocumentImportEngine(),new DocumentOcrEngine(),new DocumentExportService(new ObstructSecond()));
        try
        {
            w.LoadPage(page with{TextSpans=[],ReferencePrimitives=[],ViewProposals=[]});w.OutputDirectory=dir;
            void Add(string id,string name)
            {
                var s=w.Session!;s.AddDraft(new(){Id=id,ViewId=id,WorkArea=page.Bounds,Outer=Outer(),Metadata=new(name,3,null,null)});
                var decision=new DocumentScaleService().CalibrateTwoPoints(s.GetDraft(id),new(100,100),new(600,100),100,DocumentScalePolicy.V1);
                s.SetCalibration(id,new(){Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint});s.Confirm(id);
            }
            Add("export-a","Õsa/A");
            string text=(w.FindName("ExportPreview") as TextBlock)?.Text??"";
            check(text.Contains("Õsa/A")&&text.Contains("Õsa_A.dxf"),"producer I6 RED/GREEN: persistent UI mapping shows visible Unicode name and sanitized filename before writes");
            Add("export-b","Õsa?A");
            text=(w.FindName("ExportPreview") as TextBlock)?.Text??"";
            check(text.Contains("Õsa?A")&&(text.Contains("kokku",StringComparison.OrdinalIgnoreCase)||text.Contains("collision",StringComparison.OrdinalIgnoreCase)),
                "producer I6 RED/GREEN: actual UI identifies collision and mapping with actionable reason");
            var entries=Directory.EnumerateFileSystemEntries(dir,"*",SearchOption.AllDirectories).OrderBy(p=>p).ToArray();
            var saved=w.SaveDxfAsync();Pump(saved);
            check(saved.Result==null&&entries.SequenceEqual(Directory.EnumerateFileSystemEntries(dir,"*",SearchOption.AllDirectories).OrderBy(p=>p)),
                "producer I6: invalid mapping writes no DXFs, report or session directory");
            w.Session!.SelectDraft("export-b");
            ((TextBox)w.FindName("PartName")).Text="Corrected";Click(w,"ApplyMetadata");
            var draft=w.Session.GetDraft("export-b");
            var decision=new DocumentScaleService().CalibrateTwoPoints(draft,new(100,100),new(600,100),100,DocumentScalePolicy.V1);
            w.Session.SetCalibration(draft.Id,new(){Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint});Click(w,"ConfirmPart");
            text=((TextBlock)w.FindName("ExportPreview")).Text;
            check(text.Contains("Corrected.dxf")&&!text.Contains("langevad kokku"),"producer I6: corrective actual UI name edit refreshes mapping and clears collision");
            var partial=w.SaveDxfAsync();Pump(partial);
            var report=partial.Result!;
            string results=((TextBlock)w.FindName("ExportResults")).Text;
            check(!report.Completed&&report.Results[0].Status==DocumentExportPartStatus.Verified&&report.Results[1].Status==DocumentExportPartStatus.Failed
                &&results.Contains("export-b")&&results.Contains("Corrected.dxf")&&results.Contains(report.Results[1].Error!)&&results.Contains("Kontrolli kausta"),
                "producer I6: actual UI partial export retains successful file and presents failed item identity, path and actionable localized reason");
        }
        finally{w.Close();}
    }
    sealed class ObstructSecond:IProgress<DocumentExportPartResult>
    {
        public void Report(DocumentExportPartResult result)
        {
            if(result.Draft.Id=="export-a"&&result.Status==DocumentExportPartStatus.Verified)
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(result.FilePath)!,"Corrected.dxf"),"owned collision sentinel");
        }
    }
}
