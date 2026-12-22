using FinestSteelCalculator.Infrastructure.Persistence;
using System.Diagnostics;
using System.IO;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Jüri 4 (23.10): result of the "Pildist / PDF-ist DXF" start check. Pdf* = the Python engine can open a PDF with PDFium and pdfminer.six
/// (everything in the window needs it); Ocr* = Tesseract starts and has the eng+est models (only text reading needs it).
/// Problems are Estonian UI keys (translated with UiLanguage); Diagnostic is the raw child output for the trace log.</summary>
public sealed record DocumentRuntimeStatus(string? PdfProblem,string? OcrProblem,string? Diagnostic=null)
{
    public bool PdfReady=>PdfProblem==null;
    public bool OcrReady=>OcrProblem==null;
}

/// <summary>Checks once per program run that PDF reading and OCR really start on this PC, instead of failing later with a cryptic
/// DLL or module error. A passing result is cached; a failing one is checked again on the next opening (the user may have repaired it).</summary>
public static class DocumentRuntimeReadiness
{
    public const string PythonMissing="Pildist / PDF-ist DXF impordimootor puudub. Paigalda Calculaator uuesti täispaketist (koos kaustaga import-runtime) või käivita Setup-Import.cmd.";
    public const string WorkerMissing="Pildist / PDF-ist DXF tööriistad puuduvad (ImportTools\\worker.py). Paigalda Calculaator uuesti täispaketist.";
    public const string NativeLibraryMissing="PDF-i lugemine ei käivitu: impordimootori mõni DLL-fail puudub, on vigane või blokeeritud (nt viirusetõrje poolt). Paigalda Calculaator uuesti täispaketist või käivita Setup-Import.cmd.";
    public const string ModulesMissing="PDF-i ja piltide lugemise moodulid puuduvad. Paigalda Calculaator uuesti täispaketist või käivita Setup-Import.cmd.";
    public const string PdfBroken="PDF-i lugemise kontroll ebaõnnestus. Paigalda Calculaator uuesti täispaketist; kui viga kordub, saada logifail arendajale.";
    public const string OcrMissing="Tekstituvastus (OCR) puudub: kaust ImportTools\\Ocr ei ole täielik. Detaile saab joonistada, kuid nimesid ja mõõte ei loeta automaatselt. Paigalda Calculaator uuesti täispaketist.";
    public const string OcrBroken="Tekstituvastus (OCR) ei käivitu. Detaile saab joonistada, kuid nimesid ja mõõte ei loeta automaatselt. Paigalda Calculaator uuesti täispaketist.";
    // Writes and reopens a real (in-memory) PDF with PDFium and pdfminer.six, so a missing or blocked native DLL shows up here, not in the first analysis.
    internal const string PythonProbe="import io, numpy, PIL, scipy, ezdxf, svgelements, matplotlib\nimport pypdfium2 as pdfium\nfrom pdfminer.pdfparser import PDFParser\nfrom pdfminer.pdfdocument import PDFDocument\nfrom pdfminer.pdfpage import PDFPage\nd = pdfium.PdfDocument.new()\nd.new_page(100, 100)\nb = io.BytesIO()\nd.save(b)\nassert len(pdfium.PdfDocument(b.getvalue())) == 1\nassert len(list(PDFPage.create_pages(PDFDocument(PDFParser(io.BytesIO(b.getvalue())))))) == 1\nprint('DOCUMENT_RUNTIME_OK')";
    static DocumentRuntimeStatus? passed;

    public static async Task<DocumentRuntimeStatus> CheckAsync(DocumentProcessRunner? runner=null,string? python=null,string? worker=null,string? tesseractRoot=null,CancellationToken ct=default)
    {
        bool defaults=runner==null&&python==null&&worker==null&&tesseractRoot==null;
        if(defaults&&passed!=null)return passed;
        runner??=new();python??=PythonImportEngine.Find();
        worker??=Path.Combine(WorkspacePaths.Assets,"ImportTools","worker.py");
        tesseractRoot??=Path.Combine(WorkspacePaths.Assets,"ImportTools","Ocr","tesseract-5.5.3","win-x64");
        var limits=new DocumentProcessLimits(TimeSpan.FromSeconds(30),1L<<30,64*1024,64*1024);
        var diagnostics=new List<string>();
        string? pdf=null,ocr=null;
        if(python==null||!File.Exists(python))pdf=PythonMissing;
        else if(!File.Exists(worker))pdf=WorkerMissing;
        else
        {
            var start=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(python)!};
            foreach(string arg in new[]{"-I","-X","utf8","-c",PythonProbe})start.ArgumentList.Add(arg);
            start.Environment["PYTHONUTF8"]="1";
            var result=await runner.RunAsync(start,limits,new DocumentDeadline(TimeProvider.System,limits.Timeout),ct).ConfigureAwait(false);
            if(!result.Success||!result.Stdout.Contains("DOCUMENT_RUNTIME_OK",StringComparison.Ordinal))
            {pdf=ClassifyPython(result);diagnostics.Add($"python {python}: exit {result.ExitCode} {result.Error} {result.Stderr}".Trim());}
        }
        string tesseract=Path.Combine(tesseractRoot,"tesseract.exe"),tessdata=Path.Combine(tesseractRoot,"tessdata");
        if(!File.Exists(tesseract)||!File.Exists(Path.Combine(tessdata,"eng.traineddata"))||!File.Exists(Path.Combine(tessdata,"est.traineddata")))ocr=OcrMissing;
        else
        {
            var start=new ProcessStartInfo(tesseract){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=tesseractRoot};
            foreach(string arg in new[]{"--tessdata-dir",tessdata,"--list-langs"})start.ArgumentList.Add(arg);
            var result=await runner.RunAsync(start,limits,new DocumentDeadline(TimeProvider.System,limits.Timeout),ct).ConfigureAwait(false);
            var languages=result.Stdout.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            if(!result.Success||!languages.Contains("eng")||!languages.Contains("est"))
            {ocr=OcrBroken;diagnostics.Add($"tesseract {tesseract}: exit {result.ExitCode} {result.Error} {result.Stderr}".Trim());}
        }
        var status=new DocumentRuntimeStatus(pdf,ocr,diagnostics.Count==0?null:string.Join(Environment.NewLine,diagnostics));
        if(defaults&&status.PdfReady&&status.OcrReady)passed=status;
        return status;
    }

    internal static string ClassifyPython(DocumentProcessResult result)
    {
        string text=result.Stderr+"\n"+result.Stdout;
        // Windows reports a missing dependent DLL as "DLL load failed" (extension modules) or WinError 126 (ctypes, as PDFium
        // loads); at process level as STATUS_DLL_NOT_FOUND (0xC0000135).
        if(text.Contains("DLL load failed",StringComparison.OrdinalIgnoreCase)||text.Contains("WinError 126",StringComparison.OrdinalIgnoreCase)||text.Contains("MSVCP140",StringComparison.OrdinalIgnoreCase)||result.ExitCode==unchecked((int)0xC0000135))return NativeLibraryMissing;
        if(text.Contains("No module named",StringComparison.OrdinalIgnoreCase))return ModulesMissing;
        return PdfBroken;
    }
}
