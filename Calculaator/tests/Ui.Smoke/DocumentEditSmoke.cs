using System.IO;
using FinestSteelCalculator.App.Wpf.Views;
using System.Collections.Immutable;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

static class DocumentEditSmoke
{
    static DocumentPartDraft Draft(DocumentReviewSession session, string id = "a") => session.GetDraft(id);
    static bool Throws(Action action) { try { action(); return false; } catch (InvalidOperationException) { return true; } catch (ArgumentException) { return true; } }
    public static void Run(Action<bool,string> check)
    {
        var page = new DocumentPage { Id="p", SourceId="source", SourceSha256="hash", Bounds=new(0,0,600,400), SourceUnit=DocumentSourceUnit.PdfPoint };
        var session = new DocumentReviewSession(page);
        session.AddDraft(new DocumentPartDraft { Id="a", ViewId="va", WorkArea=page.Bounds });
        session.AddDraft(new DocumentPartDraft { Id="b", ViewId="vb", WorkArea=page.Bounds });
        session.SelectDraft("a");
        var points = new List<Point2D> { new(10,10),new(310,10),new(310,210),new(10,210) };
        var outer = DocumentRing.Create("outer", points, false, DocumentRingRole.Outer, DocumentOrigin.Manual);
        session.ApplyEdit("a", new DocumentEdit.AddRing(outer)); points[0]=new(999,999);
        check(Draft(session).Outer!.Points[0]==new Point2D(10,10), "document edit: caller-owned points cannot change history snapshots");
        session.ApplyEdit("a", new DocumentEdit.CloseRing("outer"));
        session.ApplyEdit("a", new DocumentEdit.AddVertex("outer",1,new Point2D(160,10)));
        check(Draft(session).Outer!.Closed && Draft(session).Outer!.Points.Length==5, "document edit: close manual ring and insert vertex");
        session.ApplyEdit("a", new DocumentEdit.MoveVertex("outer",1,new Point2D(160,5)));
        check(Draft(session).Outer!.Points[1]==new Point2D(160,5), "document edit: move vertex preserves source precision");
        session.ApplyEdit("a", new DocumentEdit.DeleteVertex("outer",1));
        check(Draft(session).Outer!.Points.Length==4, "document edit: delete selected vertex");
        var hole=DocumentRing.Create("hole",new[]{new Point2D(50,50),new Point2D(80,50),new Point2D(80,80),new Point2D(50,80)},true,DocumentRingRole.Hole,DocumentOrigin.Manual);
        session.ApplyEdit("a",new DocumentEdit.AddRing(hole));
        session.ApplyEdit("a",new DocumentEdit.AddRing(hole with {Id="text",Role=DocumentRingRole.Unresolved}));
        session.ApplyEdit("a",new DocumentEdit.SetRole("text",DocumentRingRole.Exclude));
        check(Draft(session).HoleCandidates.Count(r=>r.Role==DocumentRingRole.Hole)==1 && Draft(session).HoleCandidates.Any(r=>r.Id=="text"&&r.Role==DocumentRingRole.Exclude), "document edit: genuine hole retained while text candidate explicitly excluded");
        session.ApplyEdit("a",new DocumentEdit.DeleteRing("text"));
        session.Undo("a");
        check(Draft(session).HoleCandidates.Length==2, "document edit: undo restores deleted candidate");
        session.Redo("a");
        check(Draft(session).HoleCandidates.Length==1, "document edit: redo deletes candidate on a new revision");
        session.SetMetadata("a",new DocumentPartMetadata("Õõnes detail",3,null,null));
        session.SetEvidence("a",Array.Empty<DocumentDimensionEvidence>());
        Calibrate(session,"a"); session.Confirm("a");
        check(Draft(session).HasValidConfirmation, "document edit: closed manual outline and hole calibrate and confirm without OCR");
        session.ApplyEdit("b",new DocumentEdit.AddRing(outer with {Closed=true}));
        session.SetMetadata("b",new DocumentPartMetadata("B",4,2,null));
        Calibrate(session,"b"); session.Confirm("b");
        var b=Draft(session,"b"); var confirmed=Draft(session);
        var request=new DocumentAnalysisRequest {RequestId="old",SourceId=page.SourceId,PartId="a",Revision=confirmed.Revision,SourceSha256=page.SourceSha256,PageNumber=1,WorkArea=page.Bounds};
        session.RegisterAnalysisRequest(request);
        session.ApplyEdit("a",new DocumentEdit.MoveVertex("outer",0,new Point2D(9,10)));
        check(Draft(session).Confirmation==null && ReferenceEquals(b,Draft(session,"b")) && b.HasValidConfirmation, "document edit: edit invalidates only A and preserves B exact confirmed snapshot");
        var oldResult=new DocumentAnalysisResult {RequestId="old",SourceId=page.SourceId,PartId="a",Revision=confirmed.Revision,SourceSha256=page.SourceSha256};
        check(!(bool)session.ApplyAnalysis("a",confirmed.Revision,oldResult), "document edit: late pre-edit OCR/trace is rejected");
        var editedRevision=Draft(session).Revision;
        session.Undo("a");
        check(Draft(session).Revision>editedRevision && Draft(session).Outer!.Points[0]==new Point2D(10,10) && Draft(session).Confirmation==null && Draft(session).Calibration==null, "document edit: undo restores geometry with a fresh revision, never stale confirmation or calibration");
        session.Redo("a");
        check(Draft(session).Outer!.Points[0]==new Point2D(9,10) && Draft(session).Revision>editedRevision+1, "document edit: redo restores geometry with a fresh revision");
        var beforeFailure=Draft(session);
        check(Throws(()=>session.ApplyEdit("a",new DocumentEdit.MoveVertex("missing",0,new Point2D(0,0)))) && ReferenceEquals(beforeFailure,Draft(session)), "document edit: failed edit preserves complete draft");
        check(Throws(()=>session.Confirm("a")) && ReferenceEquals(beforeFailure,Draft(session)), "document edit: uncalibrated confirmation fails without erasing draft");
        long n=Draft(session).Revision;
        var fresh=request with {RequestId="fresh",Revision=n}; session.RegisterAnalysisRequest(fresh);
        var verification=new DocumentTextVerification {RequestId="fresh",SourceId=page.SourceId,PartId="a",Revision=n,SourceSha256=page.SourceSha256};
        var result=oldResult with {RequestId="fresh",Revision=n,TextSpans=[new DocumentTextSpan {Id="ocr",OriginalText="200",Verification=verification}]};
        check(!(bool)session.ApplyAnalysis("a",n,result with {RequestId="wrong"}) && !(bool)session.ApplyAnalysis("a",n,result with {SourceSha256="wrong"}) && !(bool)session.ApplyAnalysis("b",n,result), "document edit: request/source/part tuple mismatch rejected");
        check((bool)session.ApplyAnalysis("a",n,result) && Draft(session).AnalysisRevision==n && Draft(session).Revision==n+1, "document edit: accepted analysis retains original N while editor advances to N+1");
        DocumentAnalysisResult raw=session.GetAnalysis("a")!;
        check(raw.TextSpans[0].Verification!.Revision==n && ReferenceEquals(page,session.Page) && ReferenceEquals(b,Draft(session,"b")), "document edit: OCR correlation and page/B snapshots stay immutable");
        check(!(bool)session.ApplyAnalysis("a",n,result), "document edit: duplicate result cannot apply twice");
        var evidence=new DocumentDimensionEvidence{Id="e",PartId="a",ViewId="va",OriginalText="ambiguous",RejectionReasons=["unreadable"]};
        session.SetEvidence("a",new[]{evidence});
        session.ApplyEdit("a",new DocumentEdit.ExcludeEvidence("e","This is text, not a dimension"));
        check(Draft(session).DimensionEvidence.Length==1 && Draft(session).EvidenceSelections.Single().OperatorReason!.Length>0, "document edit: evidence exclusions retain original evidence and reason");
        check(Throws(()=>session.ApplyEdit("a",new DocumentEdit.ExcludeEvidence("e"," "))), "document edit: blank exclusion reason refused");
        session.SetMillimetresConfirmed("a",true);
        var decision=new DocumentScaleService().CalibrateTwoPoints(Draft(session),new(10,10),new(310,10),600,DocumentScalePolicy.V1);
        session.SetMetadataSuggestions("a",new DocumentMetadataSuggestions());
        check(Throws(()=>session.SetCalibration("a",new DocumentCalibration {Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint})), "document edit: metadata suggestion revision rejects a stale scale decision");
        Canvas(check,page,session);
        EdgeCases(check,page);
    }
    static void Calibrate(DocumentReviewSession session,string id)
    {
        var decision=new DocumentScaleService().CalibrateTwoPoints(Draft(session,id),new(10,10),new(310,10),600,DocumentScalePolicy.V1);
        session.SetCalibration(id,new DocumentCalibration {Decision=decision,OperatorConfirmed=true,EvidenceFingerprint=decision.StateFingerprint});
    }
    static void Canvas(Action<bool,string> check,DocumentPage page,DocumentReviewSession session)
    {
        var canvas=new DocumentDetailCanvas();
        var element=(FrameworkElement)canvas; element.Measure(new Size(640,480)); element.Arrange(new Rect(0,0,640,480));
        var viewport=new Affine2D(-2,0,0,2,650,-30); // reflected native view + crop offset + zoom/pan
        canvas.SetContext(page,Draft(session),viewport);
        Point2D source=canvas.ViewportToSource(new Point(450,170));
        check(source==new Point2D(100,100), "document edit: crop/zoom/pan/reflection share one inverse source map");
        canvas.ZoomAt(new Point(450,170),1.5);
        Point2D zoomed=canvas.ViewportToSource(new Point(450,170));
        check(Math.Abs(zoomed.X-100)<1e-10 && Math.Abs(zoomed.Y-100)<1e-10, "document edit: zoom keeps exact source point under pointer");
        int edits=0, calibration=0; Point2D? measured=null; DocumentRect? area=null; Point2D? seed=null;
        Action<DocumentEdit> edit = e=> { edits++; session.ApplyEdit("a",e); canvas.SetContext(page,Draft(session),canvas.Viewport); };
        canvas.RingEdited += edit;
        Action<Point2D,Point2D> measure=(a,b)=>{calibration++; measured=b;}; canvas.CalibrationPointsPicked+=measure;
        Action<DocumentRect> work=r=>area=r; canvas.WorkAreaSelected+=work;
        Action<Point2D> pick=p=>seed=p; canvas.MaterialSeedPicked+=pick;
        void Mode(string value)=> canvas.Mode=Enum.Parse<DocumentCanvasMode>(value);
        Point Screen(double x,double y)=>canvas.SourceToViewport(new Point2D(x,y));
        Mode("Calibration"); canvas.PointerDown(Screen(20,30)); canvas.PointerUp(Screen(20,30)); canvas.PointerDown(Screen(120,30)); canvas.PointerUp(Screen(120,30));
        check(calibration==1 && Near(measured,120,30) && edits==0, "document edit: calibration clicks emit native anchors without geometry edits");
        Mode("WorkArea"); canvas.PointerDown(Screen(30,40)); canvas.PointerUp(Screen(130,140));
        check(area is { } bounds && Near(new(bounds.X0,bounds.Y0),30,40) && Near(new(bounds.X1,bounds.Y1),130,140), "document edit: dragged work area emits source bounds");
        Mode("MaterialSeed"); canvas.PointerDown(Screen(45,55)); canvas.PointerUp(Screen(45,55));
        check(Near(seed,45,55), "document edit: material seed emits source position");
        Mode("DrawHole"); canvas.PointerDown(Screen(120,100)); canvas.PointerDown(Screen(160,100)); canvas.PointerDown(Screen(160,140)); canvas.CompleteRing();
        check(edits==1 && Draft(session).HoleCandidates.Last().Closed && Draft(session).HoleCandidates.Last().Role==DocumentRingRole.Hole, "document edit: draw mode emits a real closed manual hole");
        Mode("DrawOuter"); canvas.PointerDown(Screen(20,20)); canvas.PointerDown(Screen(50,20)); canvas.CancelOperation(); canvas.CompleteRing();
        check(edits==1, "document edit: Escape-style cancellation discards unfinished ring");
        Mode("EditVertices"); canvas.PointerDown(Screen(9,10)); canvas.PointerUp(Screen(12,13));
        check(Near(Draft(session).Outer!.Points[0],12,13), "document edit: vertex drag emits native move command");
        canvas.PointerDown(Screen(12,13)); canvas.PointerUp(Screen(12,13)); canvas.DeleteSelection();
        check(Draft(session).Outer!.Points.Length==3, "document edit: selected vertex Delete is scoped to active draft");
        var other=Draft(session,"b"); canvas.SetContext(page,other,canvas.Viewport); canvas.DeleteSelection();
        check(ReferenceEquals(other,Draft(session,"b")) && other.HasValidConfirmation, "document edit: switching drafts clears destructive selection");
        Mode("Select"); canvas.PointerDown(Screen(50,50)); canvas.PointerUp(Screen(50,50));
        Mode("Calibration"); canvas.DeleteSelection();
        check(edits==3, "document edit: calibration mode disables geometry Delete");
        element.UpdateLayout(); var bitmap=new RenderTargetBitmap(640,480,96,96,PixelFormats.Pbgra32); bitmap.Render(element);
        check(bitmap.PixelWidth==640 && element.Focusable, "document edit: canvas renders offscreen and supports keyboard focus");
    }
    static bool Near(Point2D? p,double x,double y)=>p!=null&&Math.Abs(p.X-x)<1e-10&&Math.Abs(p.Y-y)<1e-10;
    static void EdgeCases(Action<bool,string> check,DocumentPage page)
    {
        var session=new DocumentReviewSession(page);
        session.AddDraft(new(){Id="edge",ViewId="edgeview",WorkArea=page.Bounds});
        var before=session.GetDraft("edge");
        check(Throws(()=>session.ApplyEdit("edge",new DocumentEdit.SetSeed(new Point2D(700,1)))) && ReferenceEquals(before,session.GetDraft("edge")), "document edit: seed outside selected work area refused without mutation");
        session=new DocumentReviewSession(page);session.AddDraft(new(){Id="edge",ViewId="edgeview",WorkArea=page.Bounds});
        session.ApplyEdit("edge",new DocumentEdit.SetWorkArea(new(10,10,400,300)));
        check(session.GetDraft("edge").WorkArea==new DocumentRect(10,10,400,300)&&session.GetDraft("edge").Revision==1,"document edit: work area edits make a fresh independent revision");
        var canvas=new DocumentDetailCanvas(); canvas.Measure(new Size(640,480));canvas.Arrange(new Rect(0,0,640,480));canvas.SetContext(page,session.GetDraft("edge"),Affine2D.Identity);
        int editCount=0;
        canvas.RingEdited+=_=>editCount++;
        canvas.Mode=DocumentCanvasMode.DrawHole;
        canvas.PointerDown(new(30,30));canvas.PointerDown(new(60,30));canvas.PointerDown(new(60,60));
        session.SetMetadata("edge",new("Changed while drawing",3,null,null));canvas.SetContext(page,session.GetDraft("edge"),canvas.Viewport);canvas.CompleteRing();
        check(editCount==0,"document edit: external draft revision cancels pending geometry gesture");
        int countBeforeEscape=editCount;
        var source=new KeyboardSource {RootVisual=canvas};
        canvas.PointerDown(new(30,30));canvas.PointerDown(new(60,30));canvas.PointerDown(new(60,60));
        var escape=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent};canvas.RaiseEvent(escape);canvas.CompleteRing();
        check(escape.Handled&&editCount==countBeforeEscape,"document edit: actual Escape routed key cancels partial drawing");
        source.RootVisual=null;
        var request=new DocumentAnalysisRequest {RequestId="r",SourceId=page.SourceId,SourceSha256=page.SourceSha256,PartId="edge",Revision=session.GetDraft("edge").Revision,WorkArea=session.GetDraft("edge").WorkArea};
        check(Throws(()=>session.RegisterAnalysisRequest(request with {PageNumber=2})),"document edit: wrong page number cannot register analysis");
        session.RegisterAnalysisRequest(request);
        var result=new DocumentAnalysisResult {RequestId="r",SourceId=page.SourceId,SourceSha256=page.SourceSha256,PartId="edge",Revision=request.Revision,Tile=new(){RequestId="r",SourceId="other",SourceSha256=page.SourceSha256,PartId="edge",Revision=request.Revision}};
        check(!session.ApplyAnalysis("edge",request.Revision,result),"document edit: mismatched tile source tuple is rejected");
        var proposal=new DocumentContourProposal {Id="proposal",Rings=[DocumentRing.Create("outer",new[]{new Point2D(20,20),new Point2D(300,20),new Point2D(300,200)},true,DocumentRingRole.Outer,DocumentOrigin.RasterTrace)]};
        check(session.ApplyAnalysis("edge",request.Revision,result with {Tile=null,ContourProposals=[proposal]})&&session.GetDraft("edge").Outer==null,"document edit: analysis retains proposals for explicit operator selection");
        session.ApplyEdit("edge",new DocumentEdit.SelectProposal("proposal"));
        check(session.GetDraft("edge").Outer?.Id=="outer"&&session.GetDraft("edge").SelectedProposalId=="proposal","document edit: selection installs one proposal without merging thresholds");
        session.Undo("edge");
        check(session.GetDraft("edge").Outer==null&&session.CanRedo("edge"),"document edit: undo proposal selection restores prior manual state");
        session.SetMetadata("edge",new("New branch",3,null,null));
        check(!session.CanRedo("edge"),"document edit: new edit clears redo branch");
        ManualCanvasWorkflow(check,page);
        Preview(check,page);
    }
    static void ManualCanvasWorkflow(Action<bool,string> check,DocumentPage page)
    {
        var session=new DocumentReviewSession(page);session.AddDraft(new(){Id="manual",ViewId="manual-view",WorkArea=page.Bounds});
        var canvas=new DocumentDetailCanvas();canvas.SetContext(page,session.GetDraft("manual"),Affine2D.Identity);
        canvas.RingEdited+=edit=>{session.ApplyEdit("manual",edit);canvas.SetContext(page,session.GetDraft("manual"),canvas.Viewport);};
        canvas.Mode=DocumentCanvasMode.DrawOuter;
        foreach(var point in new[]{new Point(10,10),new Point(310,10),new Point(310,210),new Point(10,210)})canvas.PointerDown(point);
        canvas.CompleteRing();canvas.Mode=DocumentCanvasMode.DrawHole;
        foreach(var point in new[]{new Point(50,50),new Point(80,50),new Point(80,80),new Point(50,80)})canvas.PointerDown(point);
        canvas.CompleteRing();session.SetMetadata("manual",new("Käsitsi detail",3,null,null));Calibrate(session,"manual");session.Confirm("manual");
        check(session.GetDraft("manual").HasValidConfirmation&&session.GetDraft("manual").HoleCandidates.Length==1,"document edit: canvas draws outer plus hole through real events and confirms with manual calibration only");
        session.SetEvidence("manual",Array.Empty<DocumentDimensionEvidence>());
        check(session.GetDraft("manual").Calibration==null&&session.GetDraft("manual").Confirmation==null,"document edit: replacing retained evidence invalidates existing scale and final confirmation");
        canvas.Mode=DocumentCanvasMode.Select;canvas.PointerDown(new(60,50));canvas.PointerUp(new(60,50));
        var source=new KeyboardSource{RootVisual=canvas};var delete=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.Delete){RoutedEvent=Keyboard.KeyDownEvent};canvas.RaiseEvent(delete);source.RootVisual=null;
        check(delete.Handled&&session.GetDraft("manual").HoleCandidates.Length==0&&session.GetDraft("manual").Outer!=null,"document edit: actual Delete routed key removes only selected hole");
    }
    static void Preview(Action<bool,string> check,DocumentPage page)
    {
        string path=Path.Combine(Path.GetTempPath(),"document-preview-"+Guid.NewGuid().ToString("N")+".png");
        try
        {
            byte[] pixels=new byte[16*16*4];for(int i=0;i<pixels.Length;i+=4){pixels[i+2]=255;pixels[i+3]=255;}
            var image=BitmapSource.Create(16,16,96,96,PixelFormats.Bgra32,null,pixels,64);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var file=File.Create(path))encoder.Save(file);
            var canvas=new DocumentDetailCanvas();canvas.Measure(new Size(300,200));canvas.Arrange(new Rect(0,0,300,200));
            canvas.Resources["Theme.Background.FFFFFF"]=Brushes.Magenta;
            canvas.SetContext(page with {PreviewPath=path,PreviewToSource=new(2,0,0,2,30,20)},null,new(-2,0,0,2,250,10));
            canvas.UpdateLayout();
            var output=new RenderTargetBitmap(300,200,96,96,PixelFormats.Pbgra32);output.Render(canvas);byte[] color=new byte[4];output.CopyPixels(new Int32Rect(158,82,1,1),color,4,0);
            check(color[2]>240&&color[0]<20,"document edit: native preview crop/placement/reflection rendered through shared viewport");
            output.CopyPixels(new Int32Rect(5,5,1,1),color,4,0);
            check(color[2]>240&&color[0]>240&&color[1]<20,"document edit: canvas background uses incumbent dynamic theme resource");
            File.Delete(path);check(!File.Exists(path),"document edit: preview decoder releases input file handle after loading");
        }
        finally {if(File.Exists(path))File.Delete(path);}
    }
    sealed class KeyboardSource:PresentationSource
    {
        Visual? root;
        public override Visual? RootVisual {get=>root;set {var old=root;root=value;RootChanged(old,value);}}
        public override bool IsDisposed=>false;
        protected override CompositionTarget? GetCompositionTargetCore()=>null;
    }
}
