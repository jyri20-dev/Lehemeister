using System.IO;
using System.Runtime.CompilerServices;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.30 (E4): the joins between Calculaator and the shared drawing cleaner library (DrawingPrep.Core). The library has no WPF, no settings, no logger and
/// no import engine of its own; Calculaator plugs its own in here: the language and the English table of the cleaner texts (<see cref="DwgTexts"/>), the log
/// (<see cref="DrawingPrepLog"/> to <see cref="AppLogger"/>), the picture preview (WPF), the Python import engine and the converter program of DWG files
/// (<c>Calculaator.exe --dwg-convert</c>). It runs when the program's module is loaded (<see cref="Initialize"/>, so also for tests that load it), and can be
/// called again (<see cref="Configure"/>) after a test has changed a hook.
/// <para>When the sorter library (<c>DxfSorter.Core</c>, later) is referenced, its <c>ToolIdentity.Name</c> / <c>Version</c> / <c>Commit</c> are set here to Calculaator's
/// (otherwise its data files say "DXF korrastaja" with Calculaator's version).</para></summary>
public static class DrawingPrepHost
{
    /// <summary>Runs when the module is loaded, before the program's own entry point: plugs the hooks in and, when the program was started as the DWG converter
    /// (<c>--dwg-convert &lt;source&gt; &lt;workspace&gt; &lt;parent process id&gt; [&lt;language&gt;]</c>), converts and ends here, before any window, application
    /// object or license code exists. Any other start is untouched.</summary>
    [ModuleInitializer]
    internal static void Initialize()
    {
        try { Configure(); } catch (Exception) { /* a missing hook never stops the program */ }
        string[] args;
        try { args = Environment.GetCommandLineArgs(); } catch (Exception) { return; }
        if (args.Length > 1 && IsWorkerCommand(args[1])) Environment.Exit(RunWorker(args[1..]));
    }

    public static int RunWorker(string[] args)
    {
        if (args.Length >= 3 && args[0] == SorterHostChild.Switch)                 // S1: the sorter engine (Jüri's DxfSorter.Core) in a child process
        {
            int sorterCode;
            int sorterParent = int.TryParse(args[2], out int parsed) ? parsed : 0;
            try { sorterCode = args[1] == SorterHostChild.SessionSwitch ? SorterHostChild.RunSession(sorterParent) : SorterHostChild.RunChild(args[1], sorterParent); }
            catch (Exception) { sorterCode = 9; }
            return sorterCode;
        }
        if (args.Length < 4 || args[0] != DwgConversionChild.Switch) return 9;
        int code;
        try { code = DwgConversionChild.RunChild(args[1], args[2], int.TryParse(args[3], out int parent) ? parent : 0, args.Length > 4 ? args[4] : null); }
        catch (Exception) { code = 9; }
        return code;
    }

    public static bool IsWorkerCommand(string command) =>
        command == SorterHostChild.Switch || command == DwgConversionChild.Switch;

    /// <summary>Plugs Calculaator into the library. Safe to call again.</summary>
    public static void Configure(string? hostedExecutable = null)
    {
        DwgTexts.LanguageProvider = () => SharedState.Settings?.Language ?? "et";
        DwgTexts.Translator = UiLanguage.Translate;
        DrawingPrepLog.Sink = (category, message) => AppLogger.Log(category, message);
        DrawingPrepLog.DirectoryResolver = () => AppLogger.LogDirectory;
        DrawingPrepLog.OutOfMemorySink = (category, exception, context) => AppLogger.LogOutOfMemory(category, exception, context);
        DrawingPreparationService.PreviewRenderer = DrawingPreview.Render;
        DrawingPreparationService.PythonFallback = new DrawingPreparationService.PythonFallbackHook(PythonImportEngine.Find, PythonImportEngine.AnalyzeAsync);
        DwgConversionService.ChildExecutable = hostedExecutable ?? ChildExecutable();
    }

    /// <summary>The program itself when this code runs in it (Calculaator.exe), null elsewhere (tests, tools), where the DWG conversion runs in-process.</summary>
    private static string? ChildExecutable()
    {
        try
        {
            var entry = System.Reflection.Assembly.GetEntryAssembly();
            string? path = Environment.ProcessPath;
            return entry != null && entry == typeof(DrawingPrepHost).Assembly && path != null && File.Exists(path) ? path : null;
        }
        catch (Exception) { return null; }
    }
}
