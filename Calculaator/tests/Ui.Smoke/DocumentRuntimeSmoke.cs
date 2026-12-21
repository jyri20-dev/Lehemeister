using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

internal static class DocumentRuntimeSmoke
{
    public static void Run(Action<bool,string> check) => RunAsync(check).GetAwaiter().GetResult();
    private static async Task RunAsync(Action<bool,string> check)
    {
        string temp=Path.Combine(Path.GetTempPath(),"document õ (test) & "+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var runner=new DocumentProcessRunner();
            var limits=new DocumentProcessLimits(TimeSpan.FromSeconds(8),1L<<30,1024,1024);
            ProcessStartInfo Shell(string code)
            {
                var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe")){WorkingDirectory=temp};
                foreach(string arg in new[]{"-NoLogo","-NoProfile","-NonInteractive","-EncodedCommand",Convert.ToBase64String(Encoding.Unicode.GetBytes(code))})start.ArgumentList.Add(arg);
                return start;
            }
            Task<DocumentProcessResult> Run(string code,DocumentProcessLimits? policy=null,CancellationToken ct=default)=>runner.RunAsync(Shell(code),policy??limits,new DocumentDeadline(TimeProvider.System,TimeSpan.FromSeconds(10)),ct);
            var nonzero=await Run("[Console]::Out.Write('diagnostic');exit 7");
            check(nonzero.ExitCode==7&&!nonzero.Success&&nonzero.Stdout=="diagnostic","document runtime: nonzero child exit is unavailable with diagnostics");
            var oversized=await Run("[Console]::Out.Write(('x'*100000));Start-Sleep 10");
            check(oversized.OutputLimitExceeded&&Encoding.UTF8.GetByteCount(oversized.Stdout)<=1024,"document runtime: output budget kills child and bounds captured bytes");
            var largeErrors=await Run("[Console]::Error.Write(('e'*100000));Start-Sleep 10");
            check(largeErrors.OutputLimitExceeded&&Encoding.UTF8.GetByteCount(largeErrors.Stderr)<=1024,"document runtime: stderr budget independently bounds captured diagnostics");
            var invalid=await Run("$s=[Console]::OpenStandardOutput();$s.WriteByte(255)");
            check(invalid.InvalidUtf8&&!invalid.Success,"document runtime: invalid UTF-8 is unavailable, not replacement text");
            var timed=await Run("Start-Sleep 20",limits with{Timeout=TimeSpan.FromMilliseconds(300)});
            check(timed.TimedOut&&!timed.Success,"document runtime: worker timeout kills suspended-start job tree");
            using(var cancelled=new CancellationTokenSource())
            {
                cancelled.Cancel();var result=await Run("Start-Sleep 20",ct:cancelled.Token);
                check(result.Cancelled&&!result.Success,"document runtime: cancellation yields unavailable result without launching work");
            }
            using(var cancelled=new CancellationTokenSource(500))
            {
                var result=await Run("Start-Sleep 20",ct:cancelled.Token);
                check(result.Cancelled&&!result.Success,"document runtime: active cancellation terminates bounded child");
            }
            var memory=await Run("$ErrorActionPreference='Stop';$a=[byte[]]::new(350000000);[Console]::Out.Write($a.Length)",limits with{MemoryBytes=96L*1024*1024});
            check(!memory.Success&&memory.Stderr.Contains("OutOfMemoryException"),"document runtime: Job Object memory budget rejects child allocation");
            string marker=Path.Combine(temp,"late-child.txt");
            string childCode="Start-Sleep 2;[IO.File]::WriteAllText('"+marker.Replace("'","''")+"','escaped')";
            string encoded=Convert.ToBase64String(Encoding.Unicode.GetBytes(childCode));
            var tree=await Run("Start-Process -WindowStyle Hidden -FilePath powershell.exe -ArgumentList '-NoProfile','-NonInteractive','-EncodedCommand','"+encoded+"';Start-Sleep 20",limits with{Timeout=TimeSpan.FromMilliseconds(600)});
            await Task.Delay(2300);
            check(tree.TimedOut&&!File.Exists(marker),"document runtime: timeout prevents grandchild writing after parent termination");
            using(var foreignPipe=new AnonymousPipeServerStream(PipeDirection.In,HandleInheritability.Inheritable))
            using(var childStop=new CancellationTokenSource())
            {
                string alive=Path.Combine(temp,"restricted-handles-alive");
                var child=Run("[IO.File]::WriteAllText('"+alive.Replace("'","''")+"','alive');Start-Sleep 20",ct:childStop.Token);
                try
                {
                    var startup=Stopwatch.StartNew();while(!File.Exists(alive)&&!child.IsCompleted&&startup.Elapsed<TimeSpan.FromSeconds(5))await Task.Delay(20);
                    bool running=File.Exists(alive)&&!child.IsCompleted;
                    foreignPipe.DisposeLocalCopyOfClientHandle();
                    Task<int> eof=Task.Run(()=>foreignPipe.ReadByte());
                    bool closed=await Task.WhenAny(eof,Task.Delay(700))==eof&&await eof==-1;
                    check(running&&closed&&!child.IsCompleted,"document runtime R1: live child cannot retain an unrelated inheritable pipe writer");
                }
                finally{childStop.Cancel();await child;}
            }
            using(var unrelatedStop=new CancellationTokenSource())
            {
                string alive=Path.Combine(temp,"concurrent-child-alive");
                var unrelated=new DocumentProcessRunner().RunAsync(Shell("[IO.File]::WriteAllText('"+alive.Replace("'","''")+"','alive');Start-Sleep 20"),limits,new(TimeProvider.System,TimeSpan.FromSeconds(10)),unrelatedStop.Token);
                try
                {
                    var startup=Stopwatch.StartNew();while(!File.Exists(alive)&&!unrelated.IsCompleted&&startup.Elapsed<TimeSpan.FromSeconds(5))await Task.Delay(20);
                    using var cancelFast=new CancellationTokenSource(150);var elapsed=Stopwatch.StartNew();
                    var cancelledChild=await Run("Start-Sleep 20",ct:cancelFast.Token);
                    check(File.Exists(alive)&&!unrelated.IsCompleted&&cancelledChild.Cancelled&&elapsed.Elapsed<TimeSpan.FromSeconds(2),"document runtime R1: cancellation completes within cleanup bound while another runner child stays alive");
                }
                finally{unrelatedStop.Cancel();await unrelated;}
            }
            var clock=new ManualClock();var deadline=new DocumentDeadline(clock,TimeSpan.FromSeconds(90));clock.Advance(TimeSpan.FromSeconds(91));
            check(deadline.Remaining==TimeSpan.Zero,"document runtime: shared analysis deadline uses monotonic elapsed time");
            string tilePath=Path.Combine(temp,"Paksus õ & (3).png"); File.WriteAllBytes(tilePath,[0]);
            var tile=new DocumentAnalysisTile{ImagePath=tilePath,NativeWidth=300,NativeHeight=100,RequestId="r",PartId="p",SourceId="s",Revision=4,SourceSha256=new string('a',64)};
            var absent=new DocumentOcrEngine(runtimeRoot:Path.Combine(temp,"missing"));
            var unavailable=await absent.ReadAsync(tile,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            var draft=new DocumentPartDraft{Id="manual",Metadata=new("õpetaja pikk nimi",3,null,null)};
            check(!unavailable.Available&&unavailable.Reasons.Length>0&&(draft with{Metadata=draft.Metadata with{Quantity=2}}).Metadata.Quantity==2,"document runtime: missing OCR preserves editable manual metadata and null quantity");
            const string header="level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n";
            var parsed=DocumentOcrEngine.ParseTsv(header+"5\t1\t1\t1\t1\t1\t10\t20\t40\t15\t95.5\tõäöü\n",tile);
            check(parsed.Length==1&&parsed[0].OriginalText=="õäöü"&&parsed[0].Quad[2]==new Point2D(50,35),"document runtime: UTF-8 Estonian TSV and source quadrilateral survive parsing");
            bool malformed=false;try{DocumentOcrEngine.ParseTsv(header+"5\tbad\n",tile);}catch(FormatException){malformed=true;}
            check(malformed,"document runtime: malformed TSV fails closed");
            var lateClock=new ManualClock();var lateRunner=new FakeRunner(()=>{lateClock.Advance(TimeSpan.FromSeconds(91));return new(0,header+"5\t1\t1\t1\t1\t1\t10\t20\t40\t15\t95\t3\n","");});
            string fakeRoot=Path.Combine(temp,"locked model õ (x) &");Directory.CreateDirectory(Path.Combine(fakeRoot,"tessdata"));
            foreach(string path in new[]{"tesseract.exe","tessdata/eng.traineddata","tessdata/est.traineddata"})File.WriteAllBytes(Path.Combine(fakeRoot,path),[0]);
            var late=await new DocumentOcrEngine(lateRunner,fakeRoot).ReadAsync(tile,new(lateClock,TimeSpan.FromSeconds(90)),default);
            check(!late.Available&&late.TextSpans.Length==0&&late.PartId=="p"&&late.Revision==4,"document runtime: late OCR rejected with exact draft correlation retained");
            var badExit=await new DocumentOcrEngine(new FakeRunner(()=>new(7,"","failure")),fakeRoot).ReadAsync(tile,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            check(!badExit.Available&&badExit.Reasons.Length>0,"document runtime: OCR nonzero exit stays an actionable unavailable result");
            File.Delete(Path.Combine(fakeRoot,"tessdata/est.traineddata"));
            check(!(await new DocumentOcrEngine(runtimeRoot:fakeRoot).ReadAsync(tile,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default)).Available,"document runtime: missing locked language model never falls back to PATH");
            var missingDocument=await new DocumentImportEngine(pythonPath:Path.Combine(temp,"absent-python.exe")).AnalyzeAsync(new(){RequestId="req",PartId="part",Revision=9},temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            check(missingDocument.Issues.Length>0&&missingDocument.RequestId=="req"&&missingDocument.PartId=="part"&&missingDocument.Revision==9,"document runtime: missing document interpreter preserves failed request correlation");
            string interpreter=Path.Combine(temp,"python.exe"),script=Path.Combine(temp,"worker.py");File.WriteAllBytes(interpreter,[0]);File.WriteAllText(script,"# test boundary");
            var request=new DocumentAnalysisRequest{RequestId="r",SourceId="s",PartId="p",Revision=4,SourceSha256=new string('a',64),InputPath=tilePath,WorkArea=new(0,0,300,100)};
            var staleHost=new DocumentImportEngine(new CallbackRunner(start=>
            {
                File.WriteAllText(start.ArgumentList[^1],"""{"version":2,"operation":"document.analyze","ok":true,"request_id":"r","source_id":"s","part_id":"p","revision":3,"source_sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","result":{}}""");
                return new(0,"","");
            }),interpreter,script);
            var stale=await staleHost.AnalyzeAsync(request,temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            check(stale.Issues.Any(s=>s.Contains("Stale"))&&stale.ContourProposals.Length==0&&stale.Revision==4,"document runtime: stale worker envelope cannot install contours into a newer draft");
            var malformedHost=new DocumentImportEngine(new CallbackRunner(start=>{File.WriteAllBytes(start.ArgumentList[^1],[255]);return new(0,"","");}),interpreter,script);
            var malformedResult=await malformedHost.AnalyzeAsync(request,temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            check(malformedResult.Issues.Length>0&&malformedResult.ContourProposals.Length==0,"document runtime: malformed worker JSON UTF-8 becomes a bounded unavailable result");
            var hugeHost=new DocumentImportEngine(new CallbackRunner(start=>{using var file=File.Create(start.ArgumentList[^1]);file.SetLength(16*1024*1024+1);return new(0,"","");}),interpreter,script);
            check((await hugeHost.AnalyzeAsync(request,temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default)).Issues.Any(s=>s.Contains("JSON_BYTE_LIMIT")),"document runtime: JSON over16MiB is rejected before loading it");
            foreach(var numeric in new[]{("version","2147483648"),("version","2.5"),("revision","9223372036854775808"),("revision","4.5")})
            {
                var badNumberHost=new DocumentImportEngine(new CallbackRunner(start=>
                {
                    var envelope=JsonNode.Parse(File.ReadAllText(start.ArgumentList[^2]))!.AsObject();
                    envelope["ok"]=true;envelope["result"]=JsonSerializer.SerializeToNode(new DocumentAnalysisResult(),DocumentJson.Options);
                    envelope[numeric.Item1]=JsonNode.Parse(numeric.Item2);File.WriteAllText(start.ArgumentList[^1],envelope.ToJsonString());return new(0,"","");
                }),interpreter,script);
                DocumentAnalysisResult? invalidNumber=null;Exception? escaped=null;
                try{invalidNumber=await badNumberHost.AnalyzeAsync(request,temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);}catch(Exception error){escaped=error;}
                check(escaped==null&&invalidNumber?.Issues.Length>0&&invalidNumber.ContourProposals.Length==0&&invalidNumber.RequestId=="r"&&invalidNumber.PartId=="p"&&invalidNumber.Revision==4,$"document runtime R2: {numeric.Item1}={numeric.Item2} returns correlated issues instead of faulting");
            }
            var inspectNumberHost=new DocumentImportEngine(new CallbackRunner(start=>
            {
                var envelope=JsonNode.Parse(File.ReadAllText(start.ArgumentList[^2]))!.AsObject();envelope["ok"]=true;envelope["version"]=2147483648L;
                File.WriteAllText(start.ArgumentList[^1],envelope.ToJsonString());return new(0,"","");
            }),interpreter,script);
            DocumentPage? invalidPage=null;Exception? inspectEscaped=null;
            try{invalidPage=await inspectNumberHost.InspectAsync(tilePath,1,temp,default);}catch(Exception error){inspectEscaped=error;}
            check(inspectEscaped==null&&invalidPage?.Issues.Length>0&&invalidPage.PageNumber==1,"document runtime R2: out-of-range inspect version remains an unavailable page");
            var docProbe=new ChildProbe(Shell);
            var firstDocument=new DocumentImportEngine(docProbe,interpreter,script).AnalyzeAsync(request,temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            await docProbe.FirstEntered.Task;
            var secondDocument=new DocumentImportEngine(docProbe,interpreter,script).AnalyzeAsync(request with{RequestId="second"},temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            await Task.WhenAll(firstDocument,secondDocument);
            check(docProbe.Maximum==1&&docProbe.Calls==2,"document runtime R3: separate document adapters share one active child slot");
            var docQueueProbe=new ChildProbe(Shell);
            var occupiedDocument=new DocumentImportEngine(docQueueProbe,interpreter,script).AnalyzeAsync(request,temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            await docQueueProbe.FirstEntered.Task;
            using(var queueCancel=new CancellationTokenSource(75))
            {
                var queued=await new DocumentImportEngine(docQueueProbe,interpreter,script).AnalyzeAsync(request with{RequestId="queued"},temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),queueCancel.Token);
                await occupiedDocument;
                check(docQueueProbe.Calls==1&&queued.Issues.Length>0&&queued.RequestId=="queued","document runtime R3: queued document cancellation never starts a second child");
            }
            File.WriteAllBytes(Path.Combine(fakeRoot,"tessdata/est.traineddata"),[0]);
            var ocrProbe=new ChildProbe(Shell);
            var firstOcr=new DocumentOcrEngine(ocrProbe,fakeRoot).ReadAsync(tile,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            await ocrProbe.FirstEntered.Task;
            var secondOcr=new DocumentOcrEngine(ocrProbe,fakeRoot).ReadAsync(tile with{RequestId="second"},new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            await Task.WhenAll(firstOcr,secondOcr);
            check(ocrProbe.Maximum==1&&ocrProbe.Calls==2,"document runtime R3: separate OCR adapters share one active child slot");
            var ocrQueueProbe=new ChildProbe(Shell);
            var occupiedOcr=new DocumentOcrEngine(ocrQueueProbe,fakeRoot).ReadAsync(tile,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            await ocrQueueProbe.FirstEntered.Task;
            var queuedOcr=await new DocumentOcrEngine(ocrQueueProbe,fakeRoot).ReadAsync(tile with{RequestId="queued"},new(TimeProvider.System,TimeSpan.FromMilliseconds(75)),default);
            await occupiedOcr;
            check(ocrQueueProbe.Calls==1&&!queuedOcr.Available&&queuedOcr.RequestId=="queued","document runtime R3: queued OCR shares deadline and expires without starting a child");
            var separateProbe=new ChildProbe(Shell);
            var documentAlongside=new DocumentImportEngine(separateProbe,interpreter,script).AnalyzeAsync(request,temp,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            await separateProbe.FirstEntered.Task;
            var ocrAlongside=new DocumentOcrEngine(separateProbe,fakeRoot).ReadAsync(tile,new(TimeProvider.System,TimeSpan.FromSeconds(90)),default);
            await Task.WhenAll(documentAlongside,ocrAlongside);
            check(separateProbe.Maximum==2&&separateProbe.Calls==2,"document runtime R3: document and OCR use separate process-wide slots");
            // The pinned OCR runtime is an ignored, separately provisioned folder (tools/ocr/Build-OcrRuntime.ps1): a plain checkout has none, and then the real recognition cannot run.
            string ocrRoot=Path.Combine(AppContext.BaseDirectory,"ImportTools","Ocr","tesseract-5.5.3","win-x64");
            if(!new[]{"tesseract.exe","tessdata/eng.traineddata","tessdata/est.traineddata"}.All(f=>File.Exists(Path.Combine(ocrRoot,f))))
            {Console.WriteLine("NOT RUN: document runtime - the real pinned eng+est OCR checks (recognition across four rotations, numeric reread) were NOT run: the pinned OCR runtime is not provisioned ("+ocrRoot+"). Run tools/ocr/Build-OcrRuntime.ps1 and build again to run them.");return;}
            string realImage=Path.Combine(temp,"Päris õ (3) & kogus.png");
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White,null,new System.Windows.Rect(0,0,1500,400));
                dc.DrawText(new System.Windows.Media.FormattedText("Paksus 3 mm / Kogus 2 tk",System.Globalization.CultureInfo.InvariantCulture,System.Windows.FlowDirection.LeftToRight,new Typeface("Arial"),70,Brushes.Black,1),new System.Windows.Point(30,120));
            }
            var bitmap=new RenderTargetBitmap(1500,400,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
            using(var file=File.Create(realImage)){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));encoder.Save(file);}
            var realTile=tile with{ImagePath=realImage,NativeWidth=1500,NativeHeight=400,TileToSource=new(2,0,0,2,100,200),SourceToTile=new(.5,0,0,.5,-50,-100)};
            var realOcr=new DocumentOcrEngine();var realDeadline=new DocumentDeadline(TimeProvider.System,TimeSpan.FromSeconds(90));
            var recognized=await realOcr.ReadAsync(realTile,realDeadline,default);
            check(recognized.Available&&recognized.TextSpans.Any(s=>s.OriginalText=="3")&&recognized.TextSpans.Any(s=>s.OriginalText=="2")&&recognized.TextSpans.All(s=>s.Quad.Length==4),"document runtime: real pinned eng+est OCR finds3/2 and boxes across four rotations "+string.Join(";",recognized.Reasons));
            var number=recognized.TextSpans.FirstOrDefault(s=>s.OriginalText=="3");
            if(number!=null)
            {
                var verified=await realOcr.VerifyNumberAsync(realTile,number,realDeadline,default);
                check(verified.Available&&verified.Text.Trim()=="3"&&verified.PartId=="p"&&verified.Revision==4&&verified.VerificationToSource.Map(new(0,0)).X>=100,$"document runtime: numeric PSM7 reread uses bounded crop with separate source mapping (available={verified.Available}, text={verified.Text}, reasons={string.Join(";",verified.Reasons)},remaining={realDeadline.Remaining})");
            }
            else check(false,"document runtime: numeric reread cannot be accepted without recognized3");
        }
        finally{Directory.Delete(temp,true);}
    }
    private sealed class ManualClock:TimeProvider
    {
        private long ticks;public override long TimestampFrequency=>TimeSpan.TicksPerSecond;
        public override long GetTimestamp()=>ticks;
        public void Advance(TimeSpan time)=>ticks+=time.Ticks;
    }
    private sealed class FakeRunner(Func<DocumentProcessResult> produce):DocumentProcessRunner
    {
        public override Task<DocumentProcessResult> RunAsync(ProcessStartInfo start,DocumentProcessLimits limits,DocumentDeadline deadline,CancellationToken ct)=>Task.FromResult(produce());
    }
    private sealed class CallbackRunner(Func<ProcessStartInfo,DocumentProcessResult> produce):DocumentProcessRunner
    {
        public override Task<DocumentProcessResult> RunAsync(ProcessStartInfo start,DocumentProcessLimits limits,DocumentDeadline deadline,CancellationToken ct)=>Task.FromResult(produce(start));
    }
    private sealed class ChildProbe(Func<string,ProcessStartInfo> shell):DocumentProcessRunner
    {
        private int active,maximum,calls;
        public int Maximum=>maximum;
        public int Calls=>calls;
        public TaskCompletionSource FirstEntered {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async Task<DocumentProcessResult> RunAsync(ProcessStartInfo start,DocumentProcessLimits limits,DocumentDeadline deadline,CancellationToken ct)
        {
            Interlocked.Increment(ref calls);int current=Interlocked.Increment(ref active);
            int previous;do{previous=maximum;if(previous>=current)break;}while(Interlocked.CompareExchange(ref maximum,current,previous)!=previous);
            FirstEntered.TrySetResult();
            try{return await new DocumentProcessRunner().RunAsync(shell("Start-Sleep -Milliseconds 500;exit 7"),limits,deadline,ct);}
            finally{Interlocked.Decrement(ref active);}
        }
    }
}
