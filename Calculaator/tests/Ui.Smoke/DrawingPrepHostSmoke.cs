using System.IO;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.30 independent check of E4: Calculaator's side of the hooks of the shared drawing cleaner library (<c>DrawingPrepHost.Configure</c>, run by the module initializer of Calculaator.App).
/// The library tests (tests\DrawingPrep.Regression, HookChecks) prove what the library does with and without a hook; here: Calculaator really plugs every hook in, so the cleaner behaves
/// as it did in 2.7.29 (picture preview, Python import engine, log in the usual app.log, interface language and English texts, DWG converter program). Synthetic data only,
/// the log goes to a temporary folder (the log folder in use is restored).
/// </summary>
sealed class DrawingPrepHostSmoke : ISmokeSection
{
    public string Title => "Drawing cleaner library hooks plugged in by Calculaator (2.7.30 check)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        DrawingPrepHost.Configure();   // safe to repeat: the state after it is the state the program is in

        check(DrawingPreparationService.PreviewRenderer != null, "H1: the picture preview (M1) is plugged in: the cleaner draws the original's tab");
        var fallback = DrawingPreparationService.PythonFallback;
        check(fallback != null && fallback.Find() == PythonImportEngine.Find(), "H2: the Python import engine (M2) is plugged in: PDF, pictures and a chosen layer go to it, Find is the engine's own");
        check(DrawingPreparationService.OpenOutlineAdvice == null, "H3: Calculaator gives no open-outline advice of its own (with the engine plugged in the old hint about installing it stays)");

        // M3: the library's log lines land in the usual app.log
        string previous = AppLogger.LogDirectory;
        string dir = Path.Combine(Path.GetTempPath(), $"drawingprep-host-{Guid.NewGuid():N}");
        try
        {
            AppLogger.SetLogDirectory(dir);
            string marker = "host-wiring-" + Guid.NewGuid().ToString("N");
            DrawingPrepLog.Log("Puhastaja", marker);
            DrawingPrepLog.LogException("Puhastaja", new InvalidOperationException("viga"), marker + "-ex");
            AppLogger.FlushPending();
            string text = File.Exists(AppLogger.LogFilePath) ? File.ReadAllText(AppLogger.LogFilePath) : "";
            check(text.Contains("[Puhastaja] " + marker) && text.Contains(marker + "-ex: InvalidOperationException: viga"), "H4: a library log line goes to Calculaator's app.log in the format [category] text");
            check(DrawingPrepLog.ConfiguredLogDirectory == AppLogger.LogDirectory && DrawingPrepLog.LogDirectory == dir,
                "H5: the folder the library hands to the DWG converter process is the one Calculaator logs to");
            check(DrawingPrepLog.OutOfMemorySink != null && DrawingPrepLog.SystemMemory() is { TotalMb: > 0 }, "H6: out-of-memory entries go the way Calculaator writes them (with the emergency reserve); the memory of the PC comes from the library");
        }
        finally
        {
            AppLogger.SetLogDirectory(previous);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // texts: the language of the interface and the English table
        string before = SharedState.Settings.Language;
        try
        {
            SharedState.Settings.Language = "en";
            check(DwgTexts.Language == "en" && DwgTexts.T(DwgTexts.NoImportEngine, "en").StartsWith("This drawing cannot be analysed", StringComparison.Ordinal),
                "H7: the language of the interface and the English table of the cleaner texts are plugged in");
            SharedState.Settings.Language = "et";
            check(DwgTexts.Language == "et" && DwgTexts.T(DwgTexts.NoImportEngine, "et") == DwgTexts.NoImportEngine, "H8: the Estonian text is the template itself");
        }
        finally { SharedState.Settings.Language = before; }

        // DWG converter program: only when this program is Calculaator.exe (a test host converts in its own process)
        check(DwgConversionService.ChildExecutable == null, "H9: in a test host (not Calculaator.exe) the DWG conversion runs in this process");
        check(DwgConversionChild.Switch == "--dwg-convert", "H10: Calculaator.exe is started as the converter with the switch the library names");
    }
}
