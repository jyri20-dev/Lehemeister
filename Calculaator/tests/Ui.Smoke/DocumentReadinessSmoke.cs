using System.Diagnostics;
using System.IO;
using FinestSteelCalculator.App.Wpf.Services;

/// <summary>Jüri 4 (23.10): the "Pildist / PDF-ist DXF" start check names the missing piece (VC++ runtime, modules, engine, OCR)
/// in Estonian and English instead of failing later with a cryptic DLL error.</summary>
internal sealed class DocumentReadinessSmoke:ISmokeSection
{
    public string Title=>"document readiness";
    public void Run(SmokeContext ctx) => Task.Run(()=>RunAsync(ctx.Check)).GetAwaiter().GetResult();
    static async Task RunAsync(Action<bool,string> check)
    {
        string dir=Path.Combine(Path.GetTempPath(),"readiness-"+Guid.NewGuid().ToString("N"));
        string python=Path.Combine(dir,"python.exe"),worker=Path.Combine(dir,"worker.py"),ocr=Path.Combine(dir,"ocr");
        Directory.CreateDirectory(Path.Combine(ocr,"tessdata"));
        foreach(string f in new[]{python,worker,Path.Combine(ocr,"tesseract.exe"),Path.Combine(ocr,"tessdata","eng.traineddata"),Path.Combine(ocr,"tessdata","est.traineddata")})File.WriteAllBytes(f,[0]);
        try
        {
            DocumentProcessResult Ok(string stdout)=>new(0,stdout,"");
            Func<ProcessStartInfo,DocumentProcessResult> healthy=s=>s.FileName.EndsWith("tesseract.exe",StringComparison.OrdinalIgnoreCase)
                ?Ok("List of available languages (3):\r\neng\r\nest\r\nosd\r\n"):Ok("DOCUMENT_RUNTIME_OK\r\n");
            Task<DocumentRuntimeStatus> Check(Func<ProcessStartInfo,DocumentProcessResult> produce,string? py=null,string? work=null,string? root=null)
                =>DocumentRuntimeReadiness.CheckAsync(new Runner(produce),py??python,work??worker,root??ocr);

            var good=await Check(healthy);
            check(good.PdfReady&&good.OcrReady&&good.Diagnostic==null,"document readiness: working PDF engine and eng+est OCR pass");
            ProcessStartInfo? probe=null;await Check(s=>{if(!s.FileName.EndsWith("tesseract.exe",StringComparison.OrdinalIgnoreCase))probe=s;return healthy(s);});
            check(probe!=null&&probe.ArgumentList.Contains("-I")&&probe.CreateNoWindow&&probe.ArgumentList.Any(a=>a.Contains("pdfium.PdfDocument(b.getvalue())",StringComparison.Ordinal)&&a.Contains("PDFPage.create_pages",StringComparison.Ordinal)),
                "document readiness: probe opens a real in-memory PDF with PDFium and pdfminer.six, isolated, without a console window");

            Func<ProcessStartInfo,DocumentProcessResult> Python(DocumentProcessResult bad)=>s=>s.FileName.EndsWith("tesseract.exe",StringComparison.OrdinalIgnoreCase)?healthy(s):bad;
            var vcrt=await Check(Python(new(1,"","ImportError: DLL load failed while importing _multiarray_umath: The specified module could not be found.")));
            check(vcrt.PdfProblem==DocumentRuntimeReadiness.NativeLibraryMissing&&vcrt.OcrReady&&vcrt.Diagnostic!.Contains("DLL load failed"),
                "document readiness: a native module that cannot load is named as a missing DLL, with the raw error kept for the log");
            var pdfium=await Check(Python(new(1,"","OSError: [WinError 126] The specified module could not be found")));
            check(pdfium.PdfProblem==DocumentRuntimeReadiness.NativeLibraryMissing,"document readiness: a blocked pdfium.dll (ctypes WinError 126) is named as a missing DLL");
            var loader=await Check(Python(new(unchecked((int)0xC0000135),"","")));
            check(loader.PdfProblem==DocumentRuntimeReadiness.NativeLibraryMissing,"document readiness: STATUS_DLL_NOT_FOUND exit is the missing DLL message");
            var modules=await Check(Python(new(1,"","ModuleNotFoundError: No module named 'pypdfium2'")));
            check(modules.PdfProblem==DocumentRuntimeReadiness.ModulesMissing,"document readiness: missing module names the reading modules");
            var other=await Check(Python(new(0,"","")));
            check(other.PdfProblem==DocumentRuntimeReadiness.PdfBroken,"document readiness: exit 0 without the OK marker is not accepted");
            var timeout=await Check(Python(new(null,"","") {TimedOut=true}));
            check(timeout.PdfProblem==DocumentRuntimeReadiness.PdfBroken,"document readiness: a hung probe is reported, not waited on forever");
            check((await Check(healthy,py:Path.Combine(dir,"absent.exe"))).PdfProblem==DocumentRuntimeReadiness.PythonMissing,"document readiness: missing python names the import engine");
            check((await Check(healthy,work:Path.Combine(dir,"absent.py"))).PdfProblem==DocumentRuntimeReadiness.WorkerMissing,"document readiness: missing worker names ImportTools");

            var noEst=await Check(s=>s.FileName.EndsWith("tesseract.exe",StringComparison.OrdinalIgnoreCase)?Ok("eng\r\nosd\r\n"):healthy(s));
            check(noEst.PdfReady&&noEst.OcrProblem==DocumentRuntimeReadiness.OcrBroken,"document readiness: OCR without the Estonian model is reported, PDF still ready");
            var ocrCrash=await Check(s=>s.FileName.EndsWith("tesseract.exe",StringComparison.OrdinalIgnoreCase)?new(unchecked((int)0xC0000135),"",""):healthy(s));
            check(ocrCrash.OcrProblem==DocumentRuntimeReadiness.OcrBroken,"document readiness: Tesseract that cannot start is reported");
            File.Delete(Path.Combine(ocr,"tessdata","est.traineddata"));
            check((await Check(healthy)).OcrProblem==DocumentRuntimeReadiness.OcrMissing,"document readiness: missing OCR model file names the OCR folder");

            string[] messages=[DocumentRuntimeReadiness.PythonMissing,DocumentRuntimeReadiness.WorkerMissing,DocumentRuntimeReadiness.NativeLibraryMissing,DocumentRuntimeReadiness.ModulesMissing,DocumentRuntimeReadiness.PdfBroken,DocumentRuntimeReadiness.OcrMissing,DocumentRuntimeReadiness.OcrBroken,"Kontrollin PDF-i lugemist ja tekstituvastust…","Kas avada ilma tekstituvastuseta?","Impordimootor"];
            check(messages.All(m=>UiLanguage.Translate(m,"en")!=m&&UiLanguage.Translate(m,"et")==m),"document readiness: every message has Estonian and English text");
            check(DocumentRuntimeReadiness.NativeLibraryMissing.Contains("DLL")&&UiLanguage.Translate(DocumentRuntimeReadiness.NativeLibraryMissing,"en").Contains("Reinstall"),
                "document readiness: the missing DLL message says what is missing and what to do");

            // Real engine when this PC has one (DOCUMENT_TEST_PYTHON or the installed import runtime); the fake checks above always run.
            string? real=Environment.GetEnvironmentVariable("DOCUMENT_TEST_PYTHON");if(string.IsNullOrWhiteSpace(real))real=PythonImportEngine.Find();
            string root=AppContext.BaseDirectory;
            while(!File.Exists(Path.Combine(root,"tools/drawing_import/worker.py"))&&Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar)) is {} up)root=up;
            if(real==null||!File.Exists(real))Console.WriteLine("NOT RUN: document readiness - the real PDF engine probe was NOT run: no import runtime on this PC. Set DOCUMENT_TEST_PYTHON to run it.");
            else
            {
                var actual=await DocumentRuntimeReadiness.CheckAsync(new DocumentProcessRunner(),real,Path.Combine(root,"tools/drawing_import/worker.py"),ocr);
                check(actual.PdfReady,"document readiness: the real import runtime opens a PDF ("+real+") "+actual.Diagnostic);
            }
        }
        finally{try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    sealed class Runner(Func<ProcessStartInfo,DocumentProcessResult> produce):DocumentProcessRunner
    {
        public override Task<DocumentProcessResult> RunAsync(ProcessStartInfo start,DocumentProcessLimits limits,DocumentDeadline deadline,CancellationToken ct)=>Task.FromResult(produce(start));
    }
}
