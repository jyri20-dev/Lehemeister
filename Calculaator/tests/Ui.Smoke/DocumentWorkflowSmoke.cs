using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Immutable;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

static class DocumentWorkflowSmoke
{
    static void Click(Window window, string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    public static void Run(Action<bool,string> check)
    {
        var previous=SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            RunWithDispatcher(check);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
    static void RunWithDispatcher(Action<bool,string> check)
    {
        var type=typeof(DrawingPreparationWindow).Assembly.GetType("FinestSteelCalculator.App.Wpf.Views.DocumentPreparationWindow");
        check(type!=null,"document workflow: unified review window exists");
        if(type==null)return;
        dynamic window=Activator.CreateInstance(type,new object?[]{null})!;
        Window w=(Window)window;
        var page=Fixture();
        window.LoadPage(page);
        DocumentReviewSession session=window.Session;
        check(w.Width==1280&&w.Height==860&&w.MinWidth==1000&&w.MinHeight==650,"document workflow: approved window dimensions");
        Click(w,"AddDetail");
        string a=session.ActiveDraftId!;
        Draw(w,(DocumentDetailCanvas)window.Canvas,10,80,500,200);
        Click(w,"ModeDrawHole");
        var canvas=(DocumentDetailCanvas)window.Canvas;
        foreach(var p in new[]{new Point2D(80,120),new Point2D(100,120),new Point2D(100,140),new Point2D(80,140)})canvas.PointerDown(canvas.SourceToViewport(p));
        canvas.CompleteRing();
        var ringList=(ListBox)w.FindName("Rings");ringList.SelectedIndex=1;Click(w,"RoleExclude");
        check(session.GetDraft(a).HoleCandidates.Single().Role==DocumentRingRole.Exclude,"document workflow: wrong hole is explicitly excluded with real role button");
        ((TextBox)w.FindName("PartName")).Text="Põhidetail A";
        ((TextBox)w.FindName("Thickness")).Text="3";
        Click(w,"ApplyMetadata");
        check(((DocumentScaleDecision)window.ActiveDecision).Status==DocumentScaleStatus.Suggested&&((DocumentScaleDecision)window.ActiveDecision).MmPerSourceUnit==.2,"document workflow: real associated 100 mm proposal is offered without retyping");
        check(((TextBox)w.FindName("ManualLength")).Text=="","document workflow: automatic approval needs no manual value");
        Click(w,"ApproveScale");Click(w,"ConfirmPart");
        check(session.GetDraft(a).HasValidConfirmation,"document workflow: real canvas, metadata and automatic scale buttons confirm A");
        var savedA=session.GetDraft(a);
        Click(w,"AddDetail");string b=session.ActiveDraftId!;
        Draw(w,(DocumentDetailCanvas)window.Canvas,20,300,300,100);
        ((TextBox)w.FindName("PartName")).Text="Teine B";
        ((TextBox)w.FindName("Thickness")).Text="5";
        ((TextBox)w.FindName("Quantity")).Text="2";
        Click(w,"ApplyMetadata");
        Calibrate(w,(DocumentDetailCanvas)window.Canvas,new(20,300),new(320,300),"150");
        Click(w,"ApproveScale");Click(w,"ConfirmPart");
        check(session.GetDraft(b).HasValidConfirmation&&ReferenceEquals(savedA,session.GetDraft(a)),"document workflow: B confirmation preserves A");
        check(session.GetDraft(a).Metadata.Quantity==null&&session.GetDraft(b).Metadata.Quantity==2,"document workflow: absent quantity stays null");
        check(((System.Collections.ICollection)window.ResultParts).Count==0,"document workflow: review does not add calculation parts");
        var folderControl=type.GetField("outputFolder",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(w)!;
        folderControl.GetType().GetProperty("FolderPicker",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(folderControl,(Func<Window,string,string?>)((_,_)=>null));
        var cancelled=(Task<DocumentExportReport?>)window.SaveDxfAsync();Pump(cancelled);
        check(cancelled.Result==null&&((System.Collections.ICollection)window.ResultParts).Count==0&&session.Drafts.All(d=>d.HasValidConfirmation),"document workflow: cancelled destination writes nothing, adds nothing and preserves confirmations");
        Visuals(check,page);
        string folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../release/document-validation","task9-export-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(folder);
        try
        {
            window.OutputDirectory=folder;
            Task<DocumentExportReport?> task=(Task<DocumentExportReport?>)window.SaveDxfAsync();
            Pump(task);
            var report=task.Result!;
            check(report.Completed&&report.Results.Length==2,"document workflow: two confirmed DXFs independently verified; "+string.Join("; ",report.Errors.Concat(report.Results.Where(r=>r.Error!=null).Select(r=>r.FilePath+": "+r.Error))));
            check(report.Results.Any(r=>r.FilePath!.Contains("3mm"))&&report.Results.Any(r=>r.FilePath!.Contains("5mm")),"document workflow: thickness folders preserved");
            check(((System.Collections.ICollection)window.ResultParts).Count==0,"document workflow: saving DXF never adds calculation parts");
            Click(w,"AddCalculation");
            check(((System.Collections.ICollection)window.ResultParts).Count==2,"document workflow: separate Add action returns confirmed parts");
        }
        finally{w.Close();Directory.Delete(folder,true);}
        UnknownClip(check);
        Analysis(check);
        HashBoundaries(check);
        MetadataProvenance(check);
        PendingDecisions(check);
        JyriAnswers(check);
    }
    /// <summary>Jüri vastused 21.10, read 3, 11, 12, 14: nimereegel, paksuseta kinnitus, koguse linnuke, pildi väljajätmine.</summary>
    static void JyriAnswers(Action<bool,string> check)
    {
        var page=Fixture() with{TextSpans=[],ReferencePrimitives=[],RasterPlacements=[]};
        var w=new DocumentPreparationWindow();w.LoadPage(page);Click(w,"AddDetail");Draw(w,w.Canvas,10,80,500,200);
        var status=(TextBlock)typeof(DocumentPreparationWindow).GetField("status",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(w)!;
        var warning=(TextBlock)w.FindName("FieldWarning");
        string folder=Path.Combine(Path.GetTempPath(),"jyri-answers-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            // 3: 13 märki ei rakendu ega lühendata; 12 märki sobib.
            ((TextBox)w.FindName("PartName")).Text="ABCDEFGHIJKLM";((TextBox)w.FindName("Thickness")).Text="";
            check(warning.Visibility==Visibility.Visible&&warning.Text.Contains(UiLanguage.Translate("Nimi ei sobi",DwgTexts.Language)),"Jüri 3: 13-character name is shown red before applying");
            Click(w,"ApplyMetadata");
            check(w.Session!.Drafts[0].Metadata.Name==""&&status.Text.Contains(UiLanguage.Translate("Nimi ei sobi",DwgTexts.Language)),"Jüri 3: 13-character name is refused, not shortened");
            ((TextBox)w.FindName("PartName")).Text="ABCDEFGHIJKL";
            check(!warning.Text.Contains(UiLanguage.Translate("Nimi ei sobi",DwgTexts.Language)),"Jüri 3: 12-character name passes the sorter rule");
            // 11: paksuseta detail kinnitub, on punane, salvestub kausta Paksuseta, kalkulatsiooni ei lähe.
            ((TextBox)w.FindName("Quantity")).Text="2";Click(w,"ApplyMetadata");
            check(w.Session.Drafts[0].Metadata is {Name:"ABCDEFGHIJKL",ThicknessMm:null,Quantity:2}&&warning.Visibility==Visibility.Visible,"Jüri 11: empty thickness is applied with a red warning");
            Calibrate(w,w.Canvas,new(10,80),new(510,80),"100");Click(w,"ApproveScale");Click(w,"ConfirmPart");
            check(w.Session.Drafts[0].HasValidConfirmation,"Jüri 11: part without thickness can be confirmed");
            var row=(ListBoxItem)((ListBox)w.FindName("Parts")).Items[0];
            check(((TextBlock)row.Content).Text.Contains(UiLanguage.Translate("paksuseta",DwgTexts.Language)),"Jüri 11: part list marks the part without thickness");
            Click(w,"AddCalculation");
            check(w.ResultParts.Count==0&&status.Text.Contains(UiLanguage.Translate("Määra paksus enne kalkulatsiooni",DwgTexts.Language)),"Jüri 11: calculation still requires thickness");
            // 12: linnuke vaikimisi väljas; sisse lülitatult _2TK.
            w.OutputDirectory=folder;
            check(!w.QuantityInFileName,"Jüri 12: quantity-in-filename checkbox is off by default");
            var off=w.SaveDxfAsync();Pump(off);
            check(off.Result is {Completed:true}&&off.Result.Results[0].FilePath.EndsWith(Path.Combine("Paksuseta","ABCDEFGHIJKL.dxf"),StringComparison.Ordinal),
                "Jüri 11/12: part without thickness is saved to Paksuseta without a quantity suffix: "+off.Result?.Results.FirstOrDefault()?.FilePath);
            w.QuantityInFileName=true;
            var on=w.SaveDxfAsync();Pump(on);
            check(on.Result is {Completed:true}&&on.Result.Results[0].FilePath.EndsWith("ABCDEFGHIJKL_2TK.dxf",StringComparison.Ordinal),"Jüri 3/12: checkbox adds _2TK and the suffix does not count toward 12 characters");
            ((TextBox)w.FindName("Thickness")).Text="4";Click(w,"ApplyMetadata");
            Calibrate(w,w.Canvas,new(10,80),new(510,80),"100");Click(w,"ApproveScale");Click(w,"ConfirmPart");Click(w,"AddCalculation");
            check(w.ResultParts.Count==1&&w.ResultParts[0].ThicknessMm==4&&warning.Visibility==Visibility.Collapsed,"Jüri 11: after setting thickness the part goes to calculation");
        }
        finally{w.Close();Directory.Delete(folder,true);}

        // 14: logo väljaspool tööala ei ole detaili pilt; logo tööalas blokeerib käsimõõdu, kuni operaator selle välja jätab.
        var logo=new DocumentRasterPlacement{Id="logo",NativeWidth=100,NativeHeight=40,NativeToSource=new(1,0,0,1,20,230)};
        var imagePage=Fixture() with{TextSpans=[],ReferencePrimitives=[],RasterPlacements=[logo]};
        var v=new DocumentPreparationWindow();v.LoadPage(imagePage);Click(v,"AddDetail");
        try
        {
            string id=v.Session!.ActiveDraftId!;
            v.Session.ApplyEdit(id,new DocumentEdit.SetWorkArea(new(0,0,700,200)));
            check(v.Session.GetDraft(id).RasterPlacements.IsEmpty&&((ListBox)v.FindName("Images")).Items.Count==0,"Jüri 14: image outside the work area is kept apart automatically");
            v.Session.ApplyEdit(id,new DocumentEdit.SetWorkArea(new(0,0,700,450)));
            Draw(v,v.Canvas,10,80,500,200);
            ((TextBox)v.FindName("PartName")).Text="Logoga";((TextBox)v.FindName("Thickness")).Text="3";Click(v,"ApplyMetadata");
            Calibrate(v,v.Canvas,new(10,80),new(510,80),"100");
            check(v.ActiveDecision?.Status!=DocumentScaleStatus.Suggested&&((ListBox)v.FindName("Images")).Items.Count==1&&((Button)v.FindName("ToggleImage")).IsEnabled,
                "Jüri 14: logo in the work area is listed and can be excluded");
            ((ListBox)v.FindName("Images")).SelectedIndex=0;Click(v,"ToggleImage");
            check(v.Session.GetDraft(id).ExcludedRasterPlacementIds.SequenceEqual(["logo"])&&v.Session.GetDraft(id).RasterPlacements.IsEmpty,"Jüri 14: operator excludes the logo from the part");
            Calibrate(v,v.Canvas,new(10,80),new(510,80),"100");Click(v,"ApproveScale");Click(v,"ConfirmPart");
            check(v.Session.GetDraft(id).HasValidConfirmation,"Jüri 14: excluded logo no longer blocks manual scale calibration");
            ((ListBox)v.FindName("Images")).SelectedIndex=0;Click(v,"ToggleImage");
            check(v.Session.GetDraft(id).RasterPlacements.Length==1&&!v.Session.GetDraft(id).HasValidConfirmation,"Jüri 14: including the image again revokes approval");
        }
        finally{v.Close();}
    }
    static DocumentPage Fixture()
    {
        DocumentReferencePrimitive Ref(string id,DocumentReferenceKind kind,params Point2D[] points)=>new(){Id=id,Kind=kind,Points=points.ToImmutableArray(),Origin=DocumentOrigin.PdfVector,VisibilityVerified=true};
        return new(){Id="sheet",SourceId="source",SourceSha256=new string('a',64),Bounds=new(0,0,700,450),SourceUnit=DocumentSourceUnit.PdfPoint,
            TextSpans=[new(){Id="dimension",OriginalText="100.0 mm",Origin=DocumentOrigin.PdfText,Quad=[new(230,40),new(290,40),new(290,50),new(230,50)]}],
            ReferencePrimitives=[Ref("stem",DocumentReferenceKind.Stroke,new(10,60),new(510,60)),Ref("arrow-a",DocumentReferenceKind.ArrowTip,new(10,60),new(16,57),new(16,63)),Ref("arrow-b",DocumentReferenceKind.ArrowTip,new(510,60),new(504,57),new(504,63)),Ref("ext-a",DocumentReferenceKind.Extension,new(10,80),new(10,55)),Ref("ext-b",DocumentReferenceKind.Extension,new(510,80),new(510,55))]};
    }
    static void PendingDecisions(Action<bool,string> check)
    {
        // Another part's pending manual scale must survive edits/undo/redo of this part, and only a genuine change of that part may drop it.
        var w=new DocumentPreparationWindow();w.LoadPage(Fixture() with{TextSpans=[],ReferencePrimitives=[]});
        try
        {
            Click(w,"AddDetail");string a=w.Session!.ActiveDraftId!;Draw(w,w.Canvas,10,80,500,200);
            Click(w,"AddDetail");string b=w.Session.ActiveDraftId!;Draw(w,w.Canvas,20,300,300,100);
            Click(w,"ModeWorkArea");w.Canvas.PointerDown(w.Canvas.SourceToViewport(new(20,300)));w.Canvas.PointerUp(w.Canvas.SourceToViewport(new(320,400)));
            Calibrate(w,w.Canvas,new(20,300),new(320,300),"150");
            bool Pending()=>w.Session.ActiveDraftId==b&&((Button)w.FindName("ApproveScale")).IsEnabled&&w.ActiveDecision is {Status:DocumentScaleStatus.Suggested,ManualLengthMm:150}&&((TextBox)w.FindName("ManualLength")).Text=="150";
            var measured=w.Session.GetDraft(b);
            check(Pending()&&measured.WorkAreaEstablished,"fix I2b: part B holds a pending, not yet approved manual measurement");
            void Edit(Action action,string title)
            {
                w.Session.SelectDraft(a);action();w.Session.SelectDraft(b);
                check(ReferenceEquals(measured,w.Session.GetDraft(b))&&Pending(),$"fix I2b RED/GREEN: {title} of A keeps B's unchanged pending manual decision and enabled approval");
            }
            Edit(()=>{Click(w,"ModeEditVertices");w.Canvas.PointerDown(w.Canvas.SourceToViewport(new(10,80)));w.Canvas.PointerUp(w.Canvas.SourceToViewport(new(15,80)));},"moving a vertex");
            Edit(()=>Click(w,"Undo"),"Undo");
            Edit(()=>Click(w,"Redo"),"Redo");
            Edit(()=>{Click(w,"ModeMaterialSeed");w.Canvas.PointerDown(w.Canvas.SourceToViewport(new(100,150)));},"picking a material seed");
            w.Session.SelectDraft(a);
            Click(w,"ModeWorkArea");w.Canvas.PointerDown(w.Canvas.SourceToViewport(new(10,80)));w.Canvas.PointerUp(w.Canvas.SourceToViewport(new(500,350)));
            w.Session.SelectDraft(b);
            check(!ReferenceEquals(measured,w.Session.GetDraft(b))&&w.ActiveDecision is not {ManualLengthMm:150}&&!((Button)w.FindName("ApproveScale")).IsEnabled,
                "fix I2b: an overlapping established work area on A genuinely changes B and drops its pending manual decision");
        }
        finally{w.Close();}
    }
    static void UnknownClip(Action<bool,string> check)
    {
        var page=Fixture() with{TextSpans=[],ReferencePrimitives=[],RasterPlacements=[new(){Id="pdf-raster",NativeWidth=700,NativeHeight=450,NativeToSource=Affine2D.Identity}]};
        var w=new DocumentPreparationWindow();w.LoadPage(page);Click(w,"AddDetail");Draw(w,w.Canvas,10,80,500,200);
        ((TextBox)w.FindName("PartName")).Text="Manual";((TextBox)w.FindName("Thickness")).Text="3";Click(w,"ApplyMetadata");
        Calibrate(w,w.Canvas,new(10,80),new(50,80),"10");
        check(w.ActiveDecision!.Reasons.Contains("MANUAL_ORIGINAL_PIXEL_SPAN_BELOW_100"),"document workflow: manual fallback preserves 100 original-pixel floor");
        Calibrate(w,w.Canvas,new(10,80),new(510,80),"100");
        check(w.ActiveDecision!.Reasons.Contains("MANUAL_VISIBLE_ANCHORS_REVIEW_REQUIRED")&&w.Session!.Drafts[0].Calibration==null,"document workflow: unknown PDF clip stays pending explicit visible-anchor approval");
        Click(w,"ApproveScale");Click(w,"ConfirmPart");
        check(w.Session!.Drafts[0].HasValidConfirmation&&w.Session.Drafts[0].Calibration!.Decision.Reasons.Contains("MANUAL_VISIBLE_ANCHORS_REVIEW_REQUIRED"),"document workflow: explicit approval retains unknown-clip provenance");
        ((TextBox)w.FindName("ManualLength")).Text="200";
        check(w.Session.Drafts[0].Calibration==null&&!w.Session.Drafts[0].HasValidConfirmation
            &&!((Button)w.FindName("SaveDxf")).IsEnabled&&!((Button)w.FindName("AddCalculation")).IsEnabled,
            "fix I1: editing only approved manual length immediately revokes Save and Add");
        string rejectedFolder=Path.Combine(Path.GetTempPath(),"task9-unapproved-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(rejectedFolder);w.OutputDirectory=rejectedFolder;
        var unapprovedSave=w.SaveDxfAsync();Pump(unapprovedSave);Click(w,"AddCalculation");
        check(unapprovedSave.Result==null&&w.ResultParts.Count==0,"fix I1: actual Save and Add cannot consume stale measurement approval");
        Click(w,"MeasureScale");
        check(((Button)w.FindName("ApproveScale")).IsEnabled&&w.ActiveDecision?.ManualLengthMm==200,"fix I1: retained anchors and typed length produce a fresh approvable decision");
        if(((Button)w.FindName("ApproveScale")).IsEnabled)Click(w,"ApproveScale");
        if(((Button)w.FindName("ConfirmPart")).IsEnabled)Click(w,"ConfirmPart");
        check(w.Session.Drafts[0].HasValidConfirmation&&w.Session.Drafts[0].Calibration?.Decision.ManualLengthMm==200,"fix I1: length-only remeasurement explicitly confirms 200 mm");
        Calibrate(w,w.Canvas,new(10,80),new(510,80),"200");
        check(w.Session.Drafts[0].Calibration==null&&!w.Session.Drafts[0].HasValidConfirmation,"document workflow: choosing a replacement measurement invalidates prior approvals");
        Click(w,"ApproveScale");Click(w,"ConfirmPart");
        check(w.Session.Drafts[0].Calibration?.Decision.ManualLengthMm==200,"document workflow: remeasurement can be explicitly approved");
        ((TextBox)w.FindName("PartName")).Text="Renamed";
        check(!w.Session.Drafts[0].HasValidConfirmation&&!((Button)w.FindName("SaveDxf")).IsEnabled,"document workflow: typing changed metadata immediately removes export eligibility");
        Click(w,"ApplyMetadata");
        var status=(TextBlock)typeof(DocumentPreparationWindow).GetField("status",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(w)!;
        check(status.Text==UiLanguage.Translate("Väljad rakendatud. Kontrolli mõõtkava ja kinnita detail.",DwgTexts.Language),"fix M1: successful field application replaces the pending-fields hint");
        Click(w,"ModeEditVertices");w.Canvas.PointerDown(w.Canvas.SourceToViewport(new(10,80)));w.Canvas.PointerUp(w.Canvas.SourceToViewport(new(15,80)));
        Click(w,"Undo");
        check(w.Session.Drafts[0].Outer!.Points[0]==new Point2D(10,80),"document workflow: one Undo reverses the geometry action, including derived evidence updates");
        Click(w,"Redo");
        check(w.Session.Drafts[0].Outer!.Points[0]==new Point2D(15,80),"document workflow: one Redo restores the whole geometry action");
        w.Close();Directory.Delete(rejectedFolder,true);
    }
    static void SetIo(DocumentPreparationWindow w,TimeProvider clock,Func<string,CancellationToken,Task<Stream>> open)
    {
        typeof(DocumentPreparationWindow).GetProperty("AnalysisClock",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(w,clock);
        typeof(DocumentPreparationWindow).GetProperty("OpenAnalysisSource",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(w,open);
    }
    static void HashBoundaries(Action<bool,string> check)
    {
        string dir=Path.Combine(Path.GetTempPath(),"task9-hash-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        string image=Path.Combine(dir,"tile.png");SourceImage(image);byte[] bytes="hash-boundary"u8.ToArray();
        var page=Fixture() with{SourceSha256=Convert.ToHexString(SHA256.HashData(bytes))};
        try
        {
            foreach(string action in new[]{"cancel","close","replace"})
            {
                var runner=new WorkflowRunner(image){OcrUnavailable=true};
                var w=new DocumentPreparationWindow(null,new(runner,Environment.ProcessPath,Environment.ProcessPath),new(runner,dir));
                w.LoadPage(page,"virtual-source");Click(w,"AddDetail");var session=w.Session!;string id=session.ActiveDraftId!;int calls=0;
                SetIo(w,TimeProvider.System,(_,_)=>Task.FromResult<Stream>(new HashStream(bytes,++calls==2?()=>
                {if(action=="cancel")Click(w,"CancelAnalysis");else if(action=="close")w.Close();else w.LoadPage(page,"replacement");}:null)));
                Pump(w.AnalyzeActiveAsync());
                check(session.GetAnalysis(id)==null,$"fix I2: {action} after final hash completion prevents aggregate commit");
                w.Close();
            }
            foreach(string stall in new[]{"open","read","final"})
            {
                var clock=new ManualClock();var runner=new WorkflowRunner(image){OcrUnavailable=true};
                var w=new DocumentPreparationWindow(null,new(runner,Environment.ProcessPath,Environment.ProcessPath),new(runner,dir));
                w.LoadPage(page,"virtual-source");Click(w,"AddDetail");var session=w.Session!;string id=session.ActiveDraftId!;int calls=0;bool waiting=false;CancellationToken hashToken=default;
                SetIo(w,clock,(_,ct)=>
                {
                    calls++;hashToken=ct;
                    if(stall=="final"&&calls==1)return Task.FromResult<Stream>(new HashStream(bytes,()=>clock.Advance(TimeSpan.FromSeconds(60))));
                    waiting=true;
                    if(stall=="read")return Task.FromResult<Stream>(new StalledReadStream(bytes));
                    var completion=new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
                    ct.Register(()=>completion.TrySetCanceled(ct));return completion.Task;
                });
                var run=w.AnalyzeActiveAsync();PumpUntil(()=>waiting);
                clock.Advance(TimeSpan.FromSeconds(stall=="final"?31:91));Pump(Task.Delay(30));
                check(run.IsCompleted&&hashToken.IsCancellationRequested&&session.GetAnalysis(id)==null,$"fix I3: stalled {stall} expires within original 90-second budget");
                if(stall=="final")check(runner.Deadlines.Single().Remaining==TimeSpan.Zero&&calls==2,"fix I3: second hash receives only remaining request budget");
                if(!run.IsCompleted)Click(w,"CancelAnalysis");Pump(run);w.Close();
            }
        }
        finally{Directory.Delete(dir,true);}
    }
    sealed class HashStream(byte[] bytes,Action? disposed):MemoryStream(bytes)
    {
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)disposed?.Invoke();}
    }
    sealed class StalledReadStream(byte[] bytes):MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default){await Task.Delay(Timeout.Infinite,ct);return 0;}
        public override async Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken ct){await Task.Delay(Timeout.Infinite,ct);return 0;}
    }
    sealed class ManualClock:TimeProvider
    {
        long now;readonly List<ClockTimer> timers=[];
        public override long TimestampFrequency=>TimeSpan.TicksPerSecond;
        public override long GetTimestamp()=>now;
        public void Advance(TimeSpan duration){now+=duration.Ticks;foreach(var timer in timers.ToArray())timer.Fire(now);}
        public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
        {var timer=new ClockTimer(this,callback,state);timers.Add(timer);timer.Change(dueTime,period);return timer;}
        sealed class ClockTimer(ManualClock clock,TimerCallback callback,object? state):ITimer
        {
            long due=long.MaxValue;
            public bool Change(TimeSpan delay,TimeSpan period){due=delay==Timeout.InfiniteTimeSpan?long.MaxValue:clock.now+delay.Ticks;return true;}
            public void Fire(long instant){if(instant<due)return;due=long.MaxValue;callback(state);}
            public void Dispose(){due=long.MaxValue;clock.timers.Remove(this);}
            public ValueTask DisposeAsync(){Dispose();return ValueTask.CompletedTask;}
        }
    }
    static void MetadataProvenance(Action<bool,string> check)
    {
        var prior=DwgTexts.LanguageProvider;
        try
        {
            foreach(string language in new[]{"et","en"})
            {
                DwgTexts.LanguageProvider=()=>language;
                DocumentTextSpan Span(string id,string text,double y)=>new(){Id=id,OriginalText=text,Origin=DocumentOrigin.PdfText,Quad=[new(30,y),new(220,y),new(220,y+15),new(30,y+15)]};
                var page=Fixture() with{TextSpans=[Span("name","Name: Panel A",100),Span("t3","Thickness: 3 mm",130),Span("t5","Thickness: 5 mm",160)],ReferencePrimitives=[]};
                string? captureDir=Environment.GetEnvironmentVariable("CALCULAATOR_METADATA_SCREENSHOTS");
                if(!string.IsNullOrWhiteSpace(captureDir))
                {Directory.CreateDirectory(captureDir);string preview=Path.Combine(captureDir,"metadata-source.png");SourceImage(preview,true);page=page with{PreviewPath=preview};}
                var w=new DocumentPreparationWindow();w.LoadPage(page);Click(w,"AddDetail");Draw(w,w.Canvas,10,80,500,200);
                var list=w.FindName("MetadataEvidence") as ListBox;
                check(list!=null,$"fix I4 {language}: per-field metadata provenance is inspectable");
                if(list!=null)
                {
                    string AllText()=>string.Join("\n",list.Items.Cast<ListBoxItem>().Select(i=>(i.Content as TextBlock)?.Text));
                    check(AllText().Contains("Panel A")&&AllText().Contains("Thickness: 3 mm")&&AllText().Contains("Thickness: 5 mm")
                        &&AllText().Contains(UiLanguage.Translate("Ebaselge ettepanek. Kontrolli allikaid ja sisesta väärtus käsitsi.",language)),$"fix I4 {language}: valid name and competing thickness sources are shown with localized recovery");
                    Layout(w,1280,860);
                    var thicknessText=(TextBlock)((ListBoxItem)list.Items[1]).Content;
                    check(ScrollViewer.GetHorizontalScrollBarVisibility(list)==ScrollBarVisibility.Disabled&&thicknessText.ActualWidth<=list.ActualWidth&&thicknessText.ActualHeight>65,
                        $"fix I4 {language}: source explanation wraps within the review list");
                    var overlay=(System.Windows.Controls.Canvas)typeof(DocumentPreparationWindow).GetField("evidenceOverlay",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(w)!;
                    list.SelectedIndex=0;
                    check(overlay.Children.OfType<System.Windows.Shapes.Rectangle>().Count()==1,$"fix I4 {language}: selecting valid name highlights its source span");
                    list.SelectedIndex=1;
                    check(overlay.Children.OfType<System.Windows.Shapes.Rectangle>().Count()==2,$"fix I4 {language}: selecting ambiguous thickness highlights both source spans");
                    if(!string.IsNullOrWhiteSpace(captureDir))
                    {
                        Layout(w,1280,860);list.BringIntoView();Layout(w,1280,860);
                        Capture((FrameworkElement)w.Content,Path.Combine(captureDir,$"{language}-metadata-provenance.png"),1);
                    }
                    Click(w,"UseMetadata");
                    check(((TextBox)w.FindName("PartName")).Text=="Panel A"&&((TextBox)w.FindName("Thickness")).Text=="",$"fix I4 {language}: applying suggestions does not fabricate ambiguous thickness");
                    ((TextBox)w.FindName("Thickness")).Text="4";Click(w,"ApplyMetadata");
                    check(w.Session!.Drafts[0].Metadata.ThicknessMm==4&&w.Session.Drafts[0].Metadata.Quantity==null,$"fix I4 {language}: manual recovery preserves absent quantity");
                }
                w.Close();
            }
        }
        finally{DwgTexts.LanguageProvider=prior;}
    }
    static void Analysis(Action<bool,string> check)
    {
        string dir=Path.Combine(Path.GetTempPath(),"document-pipeline-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        string source=Path.Combine(dir,"source.pdf");File.WriteAllText(source,"synthetic source");
        string image=Path.Combine(dir,"tile.png");SourceImage(image);
        string runtime=Path.Combine(dir,"ocr");Directory.CreateDirectory(Path.Combine(runtime,"tessdata"));
        foreach(string relative in new[]{"tesseract.exe","tessdata/eng.traineddata","tessdata/est.traineddata"})File.WriteAllText(Path.Combine(runtime,relative),"test runner boundary");
        var runner=new WorkflowRunner(image);
        var importer=new DocumentImportEngine(runner,Environment.ProcessPath,Environment.ProcessPath);
        var ocr=new DocumentOcrEngine(runner,runtime);
        var page=Fixture() with{SourceSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))).ToLowerInvariant()};
        var w=new DocumentPreparationWindow(null,importer,ocr);
        try
        {
            w.LoadPage(page,source);Click(w,"AddDetail");
            string id=w.Session!.ActiveDraftId!;
            long n=w.Session.GetDraft(id).Revision;
            Pump(w.AnalyzeActiveAsync());
            var draft=w.Session.GetDraft(id);var raw=w.Session.GetAnalysis(id)!;
            check(raw!=null&&draft.AnalysisRevision==n&&draft.Revision>n,"document workflow: aggregate analysis preserves original analysis revision N");
            check(raw!.TextSpans.Any(t=>t.Origin==DocumentOrigin.Ocr&&t.Verification is{Available:true} v&&v.Revision==n),"document workflow: bounded numeric control read keeps original revision");
            check(runner.Deadlines.Count==1&&runner.Calls>=6,"document workflow: trace, OCR rotations and numeric reread share one 90-second deadline");
            check(draft.SelectedProposalId==null&&draft.Proposals.Length==2,"document workflow: multiple proposals await real operator selection");
            ((ComboBox)w.FindName("Proposals")).SelectedIndex=1;
            check(w.Session.GetDraft(id).SelectedProposalId==draft.Proposals[0].Id&&((ListBox)w.FindName("Rings")).Items.Count>0,
                "document workflow: proposal selection actually admits the selected identity and rings");
            ((ListBox)w.FindName("Rings")).SelectedIndex=0;Click(w,"RoleOuter");
            check(w.Session.GetDraft(id).Outer!=null&&w.Session.GetDraft(id).DimensionEvidence.Length>0&&w.Session.GetDraft(id).DimensionEvidence.All(e=>e.AssociationFingerprint==DocumentStateFingerprint.ComputeAssociationInputs(w.Session.GetDraft(id))),"document workflow: selecting proposal and role genuinely reassociates retained raw evidence");
            check(ReferenceEquals(w.Session.Page,page),"document workflow: per-part OCR never rewrites immutable page");
            var before=w.Session.GetAnalysis(id);
            var held=runner.BlockNext();var old=w.AnalyzeActiveAsync();PumpUntil(()=>runner.Waiting);
            var latest=w.AnalyzeActiveAsync();held.SetResult(true);Pump(Task.WhenAll(old,latest));
            check(w.Session.GetAnalysis(id)!.RequestId==runner.LastRequest!.RequestId,"document workflow: latest same-revision generation wins over delayed request");
            held=runner.BlockNext();old=w.AnalyzeActiveAsync();PumpUntil(()=>runner.Waiting);
            File.AppendAllText(source," changed");held.SetResult(true);Pump(old);
            check(w.Session.GetAnalysis(id)!.RequestId!=runner.LastRequest!.RequestId,"document workflow: source-hash change rejects otherwise correlated completed analysis");
            File.WriteAllText(source,"synthetic source");
            held=runner.BlockNext();old=w.AnalyzeActiveAsync();PumpUntil(()=>runner.Waiting);
            Click(w,"ModeDrawHole");foreach(var p in new[]{new Point2D(100,100),new Point2D(110,100),new Point2D(110,110)})w.Canvas.PointerDown(w.Canvas.SourceToViewport(p));w.Canvas.CompleteRing();
            before=w.Session.GetAnalysis(id);held.SetResult(true);Pump(old);
            check(ReferenceEquals(before,w.Session.GetAnalysis(id)),"document workflow: delayed analysis cannot overwrite geometry edit");
            runner.TraceFailure=true;runner.OcrUnavailable=true;Pump(w.AnalyzeActiveAsync());
            check(w.Session.GetAnalysis(id)!.Issues.Any(i=>i.Contains("OCR"))&&w.Session.GetAnalysis(id)!.ContourProposals.IsEmpty,"document workflow: missing OCR and trace failure remain reviewable");
            Click(w,"ModeSelect");((ListBox)w.FindName("Rings")).SelectedIndex=0;Click(w,"DeleteSelection");
            Draw(w,w.Canvas,10,80,500,200);
            ((TextBox)w.FindName("PartName")).Text="Recovered";((TextBox)w.FindName("Thickness")).Text="3";Click(w,"ApplyMetadata");
            Calibrate(w,w.Canvas,new(10,80),new(510,80),"100");Click(w,"ApproveScale");Click(w,"ConfirmPart");
            check(w.Session.GetDraft(id).HasValidConfirmation,"document workflow: trace failure and absent OCR still reach final confirmation with manual inputs");
            held=runner.BlockNext();old=w.AnalyzeActiveAsync();PumpUntil(()=>runner.Waiting);before=w.Session.GetAnalysis(id);w.Close();held.SetResult(true);Pump(old);
            check(ReferenceEquals(before,w.Session.GetAnalysis(id)),"document workflow: close cancels and prevents late apply");
        }
        finally{w.Close();Directory.Delete(dir,true);}
    }
    sealed class WorkflowRunner(string image):DocumentProcessRunner
    {
        TaskCompletionSource<bool>? gate;
        public bool Waiting,TraceFailure,OcrUnavailable;
        public int Calls;
        public DocumentAnalysisRequest? LastRequest;
        public HashSet<DocumentDeadline> Deadlines {get;}=[];
        public TaskCompletionSource<bool> BlockNext(){Waiting=false;return gate=new(TaskCreationOptions.RunContinuationsAsynchronously);}
        public override async Task<DocumentProcessResult> RunAsync(ProcessStartInfo start,DocumentProcessLimits limits,DocumentDeadline deadline,CancellationToken ct)
        {
            Deadlines.Add(deadline);Calls++;
            if(Path.GetFileName(start.FileName)=="tesseract.exe")
            {
                if(OcrUnavailable)return new(1,"","missing OCR");
                const string header="level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n";
                bool verify=start.ArgumentList.Contains("7");
                // Rotation images are a distinct file; only the source orientation contains text.
                bool original=start.ArgumentList[0].EndsWith("tile.png",StringComparison.OrdinalIgnoreCase);
                return new(0,header+(verify?"5\t1\t1\t1\t1\t1\t6\t6\t60\t10\t96\t100.0mm\n":original?"5\t1\t1\t1\t1\t1\t230\t40\t60\t10\t96\t100.0mm\n":""),"");
            }
            string requestFile=start.ArgumentList[^2],responseFile=start.ArgumentList[^1];
            var request=JsonSerializer.Deserialize<DocumentAnalysisRequest>(File.ReadAllText(requestFile),DocumentJson.Options)!;
            LastRequest=request;
            if(gate is {} block){gate=null;Waiting=true;await block.Task.ConfigureAwait(false);Waiting=false;}
            string tilePath=Path.Combine(Path.GetDirectoryName(responseFile)!,"tile.png");File.Copy(image,tilePath,true);
            var outer=DocumentRing.Create("outer",[new(10,80),new(510,80),new(510,280),new(10,280)],true,DocumentRingRole.Unresolved,DocumentOrigin.RasterTrace,["OUTER_ROLE_SUGGESTED"]);
            var result=new DocumentAnalysisResult{RequestId=request.RequestId,SourceId=request.SourceId,PartId=request.PartId,Revision=request.Revision,SourceSha256=request.SourceSha256,
                Tile=new(){RequestId=request.RequestId,SourceId=request.SourceId,PartId=request.PartId,Revision=request.Revision,SourceSha256=request.SourceSha256,ImagePath="tile.png",NativeWidth=700,NativeHeight=450},
                ContourProposals=TraceFailure?[]:[new(){Id="p1",Rings=[outer]},new(){Id="p2",Rings=[outer with{Id="outer2"}]}],
                ReferencePrimitives=Fixture().ReferencePrimitives,Issues=TraceFailure?["SEED_REGION_OPEN"]:[]};
            var response=new{version=2,operation="document.analyze",request_id=request.RequestId,source_id=request.SourceId,part_id=request.PartId,revision=request.Revision,source_sha256=request.SourceSha256,ok=true,result};
            File.WriteAllText(responseFile,JsonSerializer.Serialize(response,DocumentJson.Options));
            return new(0,"","");
        }
    }
    static void PumpUntil(Func<bool> done)
    {
        var watch=Stopwatch.StartNew();
        while(!done()){if(watch.Elapsed>TimeSpan.FromSeconds(15))throw new TimeoutException("workflow fixture did not enter its runner");Pump(Task.Delay(5));}
    }
    static void Visuals(Action<bool,string> check,DocumentPage page)
    {
        var dictionary=(Dictionary<string,string>)typeof(UiLanguage).GetField("English27Documents",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        foreach(var pair in dictionary)
            check(UiLanguage.Translate(pair.Key,"en")==pair.Value&&UiLanguage.Translate(pair.Key,"et")==pair.Key,"document workflow language: "+pair.Key);
        string? dir=Environment.GetEnvironmentVariable("CALCULAATOR_DOCUMENT_SCREENSHOTS");if(string.IsNullOrWhiteSpace(dir))return;
        Directory.CreateDirectory(dir);string preview=Path.Combine(dir,"synthetic-sheet.png");SourceImage(preview);
        var priorLanguage=DwgTexts.LanguageProvider;
        try
        {
            foreach(string language in new[]{"et","en"})
            foreach(string theme in new[]{"light","dark"})
            foreach(var (width,height,scale) in new[]{(1280,860,1d),(1000,650,1.25),(1000,650,1.5)})
            {
                DwgTexts.LanguageProvider=()=>language;ThemeService.Apply(theme);
                var w=new DocumentPreparationWindow{Width=width,Height=height};
                if(scale==1){Layout(w,width,height);Capture((FrameworkElement)w.Content,Path.Combine(dir,$"{language}-{theme}-empty.png"),scale);}
                w.LoadPage(page with{PreviewPath=preview});Click(w,"AddDetail");
                Draw(w,w.Canvas,10,80,500,200);
                ((TextBox)w.FindName("PartName")).Text=language=="et"?"Põhidetail A – ülevaatus":"Main part A – review";
                ((TextBox)w.FindName("Thickness")).Text="3";Click(w,"ApplyMetadata");
                var content=(FrameworkElement)w.Content;Layout(w,width,height);
                check(w.Canvas.ActualWidth>=320&&w.Canvas.ActualHeight>=240,$"document workflow: {language}/{theme}/{scale*100}% minimum canvas");
                var controls=Descendants(content).OfType<Control>().Where(c=>c.Focusable&&c.Visibility==Visibility.Visible).ToArray();
                check(controls.Where(c=>!string.IsNullOrEmpty(c.Name)).All(c=>!string.IsNullOrWhiteSpace(AutomationProperties.GetName(c))),$"document workflow: {language}/{theme}/{scale*100}% accessible named controls");
                check(KeyboardNavigation.GetTabIndex((TextBox)w.FindName("PartName"))<KeyboardNavigation.GetTabIndex((Button)w.FindName("ApproveScale"))&&KeyboardNavigation.GetTabIndex((Button)w.FindName("ConfirmPart"))<KeyboardNavigation.GetTabIndex((Button)w.FindName("AddCalculation")),$"document workflow: {language}/{theme}/{scale*100}% review-before-final-action tab order");
                var proposalSelector=(ComboBox)w.FindName("Proposals");proposalSelector.BringIntoView();content.UpdateLayout();
                double selectorBottom=proposalSelector.TransformToAncestor(content).Transform(new Point(0,proposalSelector.ActualHeight)).Y;
                var viewport=(FrameworkElement)VisualTreeHelper.GetParent(w.Canvas);
                double reviewBottom=viewport.TransformToAncestor(content).Transform(new Point(0,viewport.ActualHeight)).Y;
                check(proposalSelector.ActualHeight>=20&&selectorBottom<=reviewBottom+1&&viewport.ActualHeight>=240,$"document workflow: {language}/{theme}/{scale*100}% proposal selector and 240px canvas fit the actual unclipped review viewport (selector bottom {selectorBottom}, limit {reviewBottom}, viewport height {viewport.ActualHeight})");
                Capture(content,Path.Combine(dir,$"{language}-{theme}-{width}-{scale*100:0}.png"),scale);
                if(scale==1.5)
                {
                    w.LoadPage(page with{PreviewPath=preview,TextSpans=[],ReferencePrimitives=[],RasterPlacements=[new(){Id="pdf-image",NativeWidth=700,NativeHeight=450,NativeToSource=Affine2D.Identity}]});
                    Click(w,"AddDetail");Draw(w,w.Canvas,10,80,500,200);((TextBox)w.FindName("PartName")).Text="A";((TextBox)w.FindName("Thickness")).Text="3";Click(w,"ApplyMetadata");
                    Calibrate(w,w.Canvas,new(10,80),new(510,80),"100");
                    // Bring the real scale approval and its warning into the scrolling review viewport.
                    ((Button)w.FindName("ApproveScale")).BringIntoView();Layout(w,width,height);
                    Capture(content,Path.Combine(dir,$"{language}-{theme}-manual-150.png"),scale);
                }
                w.Close();
            }
        }
        finally{DwgTexts.LanguageProvider=priorLanguage;ThemeService.Apply("light");}
    }
    static void Layout(DocumentPreparationWindow w,int width,int height)
    {
        // Render isolated window content: reserve the real margins, without applying their visual offset twice.
        var content=(FrameworkElement)w.Content;content.Margin=new Thickness(0);
        content.Measure(new Size(width-32,height-72));content.Arrange(new Rect(0,0,width-32,height-72));
        content.UpdateLayout();w.Canvas.Fit();content.UpdateLayout();
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Descendants(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    static void Capture(FrameworkElement element,string path,double scale)
    {
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth*scale),(int)Math.Ceiling(element.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);bitmap.Render(element);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(path);encoder.Save(output);
    }
    static void SourceImage(string path,bool metadata=false)
    {
        var visual=new DrawingVisual();using(var dc=visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,700,450));
            var pen=new Pen(Brushes.Black,1.5);dc.DrawRectangle(null,pen,new Rect(10,80,500,200));dc.DrawRectangle(null,pen,new Rect(20,300,300,100));
            dc.DrawLine(pen,new(10,60),new(510,60));dc.DrawLine(pen,new(10,55),new(10,80));dc.DrawLine(pen,new(510,55),new(510,80));
            dc.DrawText(new FormattedText("100.0 mm",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),15,Brushes.Black,1),new(230,35));
            dc.DrawText(new FormattedText("A",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),25,Brushes.Black,1),new(250,160));
            dc.DrawText(new FormattedText("B",System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),25,Brushes.Black,1),new(160,330));
            if(metadata)
                foreach(var (text,y) in new[]{("Name: Panel A",100),("Thickness: 3 mm",130),("Thickness: 5 mm",160)})
                    dc.DrawText(new FormattedText(text,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),15,Brushes.Black,1),new(30,y));
        }
        var bitmap=new RenderTargetBitmap(700,450,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(path);encoder.Save(output);
    }
    static void Draw(Window w,DocumentDetailCanvas canvas,double x,double y,double width,double height)
    {
        Click(w,"ModeDrawOuter");
        foreach(var p in new[]{new Point2D(x,y),new Point2D(x+width,y),new Point2D(x+width,y+height),new Point2D(x,y+height)})
            canvas.PointerDown(canvas.SourceToViewport(p));
        var source=new KeyboardSource{RootVisual=canvas};
        canvas.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});source.RootVisual=null;
    }
    static void Calibrate(Window w,DocumentDetailCanvas canvas,Point2D a,Point2D b,string value)
    {
        Click(w,"ModeCalibration");
        canvas.PointerDown(canvas.SourceToViewport(a));canvas.PointerDown(canvas.SourceToViewport(b));
        ((TextBox)w.FindName("ManualLength")).Text=value;
        Click(w,"MeasureScale");
    }
    static void Pump(Task task)
    {
        while(!task.IsCompleted)
        {
            var frame=new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>frame.Continue=false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Thread.Sleep(1);
        }
        task.GetAwaiter().GetResult();
    }
    sealed class KeyboardSource:PresentationSource
    {
        Visual? root;
        public override Visual? RootVisual{get=>root;set{var old=root;root=value;RootChanged(old,value);}}
        public override bool IsDisposed=>false;
        protected override CompositionTarget? GetCompositionTargetCore()=>null;
    }
}
