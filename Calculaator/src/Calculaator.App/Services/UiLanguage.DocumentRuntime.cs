namespace FinestSteelCalculator.App.Wpf.Services;

public static partial class UiLanguage
{
    // Jüri 4 (23.10): "Pildist / PDF-ist DXF" start check messages (DocumentRuntimeReadiness).
    private static readonly Dictionary<string,string> English27DocumentRuntime=new(StringComparer.Ordinal)
    {
        [DocumentRuntimeReadiness.PythonMissing]="The image / PDF to DXF import engine is missing. Reinstall Calculaator from the full package (including the import-runtime folder) or run Setup-Import.cmd.",
        [DocumentRuntimeReadiness.WorkerMissing]="The image / PDF to DXF tools are missing (ImportTools\\worker.py). Reinstall Calculaator from the full package.",
        [DocumentRuntimeReadiness.NativeLibraryMissing]="PDF reading does not start: a DLL file of the import engine is missing, damaged or blocked (for example by antivirus). Reinstall Calculaator from the full package or run Setup-Import.cmd.",
        [DocumentRuntimeReadiness.ModulesMissing]="The PDF and image reading modules are missing. Reinstall Calculaator from the full package or run Setup-Import.cmd.",
        [DocumentRuntimeReadiness.PdfBroken]="The PDF reading check failed. Reinstall Calculaator from the full package; if the error repeats, send the log file to the developer.",
        [DocumentRuntimeReadiness.OcrMissing]="Text recognition (OCR) is missing: the ImportTools\\Ocr folder is incomplete. Parts can be drawn, but names and dimensions are not read automatically. Reinstall Calculaator from the full package.",
        [DocumentRuntimeReadiness.OcrBroken]="Text recognition (OCR) does not start. Parts can be drawn, but names and dimensions are not read automatically. Reinstall Calculaator from the full package.",
        ["Kontrollin PDF-i lugemist ja tekstituvastust…"]="Checking PDF reading and text recognition…",
        ["Kas avada ilma tekstituvastuseta?"]="Open without text recognition?",
        ["Impordimootor"]="Import engine",
    };
}
