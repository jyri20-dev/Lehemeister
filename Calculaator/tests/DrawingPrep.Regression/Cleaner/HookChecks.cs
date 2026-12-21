using System.Text.Json;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Entities;
using static DwgScaleFixtures;

/// <summary>
/// E4 (2.7.30): the hooks of the library (preview renderer, Python fallback, log, texts, converter program, converter entry point) behave the way every host relies on:
/// with no hook the feature is off and says so, with a hook it is used, and a failing host hook never stops the analysis. Synthetic drawings only.
/// </summary>
sealed class HookChecks : ICleanerSection
{
    public string Title => "Library hooks (E4): preview, Python fallback, log, texts, converter program and its entry point";

    public void Run(SmokeContext ctx)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"drawingprep-hooks-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var oldRenderer = DrawingPreparationService.PreviewRenderer; var oldFallback = DrawingPreparationService.PythonFallback; var oldAdvice = DrawingPreparationService.OpenOutlineAdvice;
        var oldSink = DrawingPrepLog.Sink; var oldResolver = DrawingPrepLog.DirectoryResolver; var oldOom = DrawingPrepLog.OutOfMemorySink;
        var oldLanguage = DwgTexts.LanguageProvider; var oldTranslator = DwgTexts.Translator;
        try
        {
            Preview(ctx.Check, dir);
            Python(ctx.Check, dir);
            Log(ctx.Check, dir);
            Texts(ctx.Check);
            ConverterEntry(ctx.Check, dir);
        }
        finally
        {
            DrawingPreparationService.PreviewRenderer = oldRenderer; DrawingPreparationService.PythonFallback = oldFallback; DrawingPreparationService.OpenOutlineAdvice = oldAdvice;
            DrawingPrepLog.Sink = oldSink; DrawingPrepLog.DirectoryResolver = oldResolver; DrawingPrepLog.OutOfMemorySink = oldOom;
            DwgTexts.LanguageProvider = oldLanguage; DwgTexts.Translator = oldTranslator;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static Dictionary<string, object> Request(string path) => new() { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };

    static PreparedDrawing Analyze(string path, string work, string? language = null)
        => Task.Run(() => DrawingPreparationService.AnalyzeAsync(Request(path), work, CancellationToken.None, language)).GetAwaiter().GetResult();

    static Exception? Fails(Action action)
    {
        try { action(); return null; }
        catch (AggregateException ex) { return ex.GetBaseException(); }
        catch (Exception ex) { return ex; }
    }

    static string Rectangle(string dir, string name, bool closed)
    {
        var doc = new DxfDocument();
        var points = new List<netDxf.Vector2> { new(0, 0), new(100, 0), new(100, 50), new(0, 50) };
        if (closed) doc.Entities.Add(new Polyline2D(points, true));
        else { for (int i = 0; i < 3; i++) doc.Entities.Add(new Line(new netDxf.Vector2(points[i].X, points[i].Y), new netDxf.Vector2(points[i + 1].X, points[i + 1].Y))); }
        string path = Path.Combine(dir, name + ".dxf");
        doc.Save(path);
        return path;
    }

    // ── M1: the preview ──────────────────────────────────────────────────────
    static void Preview(Action<bool, string> check, string dir)
    {
        string dxf = Rectangle(dir, "m1", closed: true);
        DrawingPreparationService.PreviewRenderer = null;
        var none = Analyze(dxf, Path.Combine(dir, "m1-none"));
        var noneWarnings = none.Stats["warnings"].EnumerateArray().Select(w => w.GetString() ?? "").ToList();
        check(none.Contours.Count == 1 && none.Preview == "" && !File.Exists(Path.Combine(dir, "m1-none", "source.png")) && noneWarnings.All(w => !w.Contains("pildieelvaadet")),
            "M1: without a preview renderer the contours are found, Preview is empty, no picture is made and no warning is added");

        List<int>? seen = null;
        DrawingPreparationService.PreviewRenderer = (outlines, path) => { seen = new List<int> { outlines.Count, outlines[0].Count }; File.WriteAllText(path, "png"); return null; };
        var drawn = Analyze(dxf, Path.Combine(dir, "m1-draw"));
        check(seen != null && seen[0] == 1 && drawn.Preview == Path.Combine(dir, "m1-draw", "source.png") && File.Exists(drawn.Preview), "M1: a renderer gets the outlines and the path, and the result points at the picture it wrote");

        DrawingPreparationService.PreviewRenderer = (_, _) => new IOException("disk full");
        var failed = Analyze(dxf, Path.Combine(dir, "m1-fail"));
        check(failed.Preview == "" && failed.Contours.Count == 1 && failed.Stats["warnings"].EnumerateArray().Any(w => (w.GetString() ?? "").Contains("disk full")),
            "M1: a renderer that reports a failure only adds a warning; the contours are still there");

        DrawingPreparationService.PreviewRenderer = (_, _) => throw new InvalidOperationException("renderer broke");
        var thrown = Fails(() => Analyze(dxf, Path.Combine(dir, "m1-throw")));
        check(thrown == null, "M1: a renderer that throws does not stop the analysis" + (thrown == null ? "" : " - " + thrown.Message));
        DrawingPreparationService.PreviewRenderer = null;
    }

    // ── M2: the Python fallback ──────────────────────────────────────────────
    static void Python(Action<bool, string> check, string dir)
    {
        string pdf = Path.Combine(dir, "m2.pdf"); File.WriteAllText(pdf, "%PDF-1.4");
        string open = Rectangle(dir, "m2-open", closed: false);
        DrawingPreparationService.PythonFallback = null; DrawingPreparationService.OpenOutlineAdvice = null;
        var noPdf = Fails(() => Analyze(pdf, Path.Combine(dir, "m2-a")));
        check(noPdf is NotSupportedException && noPdf.Message.Contains("impordimootor") && !noPdf.Message.Contains("Setup-Import") && !noPdf.Message.Contains("Paigalda"),
            "M2: without a fallback a PDF is refused with a clear message that does not send the operator to Setup-Import (" + noPdf?.Message + ")");
        var byHand = new Dictionary<string, object> { ["input"] = Rectangle(dir, "m2-layer", true), ["layers"] = "CUT" };
        var layer = Fails(() => Task.Run(() => DrawingPreparationService.AnalyzeAsync(byHand, Path.Combine(dir, "m2-b"), CancellationToken.None)).GetAwaiter().GetResult());
        check(layer is NotSupportedException, "M2: a layer chosen by hand needs the fallback too and is refused without it");

        var noOpen = Fails(() => Analyze(open, Path.Combine(dir, "m2-c")));
        check(noOpen is InvalidDataException or IOException && !noOpen.Message.Contains("paigalda impordimootor") && !noOpen.Message.Contains("Python"),
            "M2: an open outline without a fallback is not sent to Python and the message does not advise installing it (" + noOpen?.Message + ")");
        DrawingPreparationService.OpenOutlineAdvice = "Kontrolli kontuure oma parandajas.";
        var advice = Fails(() => Analyze(open, Path.Combine(dir, "m2-d")));
        check(advice != null && advice.Message.EndsWith(" Kontrolli kontuure oma parandajas."), "M2: the advice of the host ends the message (" + advice?.Message + ")");
        DrawingPreparationService.OpenOutlineAdvice = " Kontrolli kontuure oma parandajas. ";   // a host that writes the space itself (the cleaner's M2 text had one) gets one space, not two
        var spaced = Fails(() => Analyze(open, Path.Combine(dir, "m2-d2")));
        check(spaced != null && spaced.Message.EndsWith(" Kontrolli kontuure oma parandajas.") && !spaced.Message.EndsWith("  Kontrolli kontuure oma parandajas."), "M2: advice with spaces around it is joined with exactly one space (" + spaced?.Message + ")");

        int analyses = 0;
        DrawingPreparationService.PythonFallback = new DrawingPreparationService.PythonFallbackHook(() => "python.exe",
            (request, workspace, ct, language) =>
            {
                analyses++;
                return Task.FromResult(new PreparedDrawing { Input = Convert.ToString(request["input"]) ?? "", Stats = new() { ["warnings"] = JsonSerializer.SerializeToElement(new[] { "engine" }) } });
            });
        var viaPdf = Analyze(pdf, Path.Combine(dir, "m2-e"));
        check(analyses == 1 && viaPdf.Input == pdf, "M2: with a fallback a PDF goes to it");
        var viaOpen = Analyze(open, Path.Combine(dir, "m2-f"));
        var openWarnings = viaOpen.Stats["warnings"].EnumerateArray().Select(w => w.GetString() ?? "").ToList();
        check(analyses == 2 && openWarnings.Count == 2 && openWarnings[0].Contains("Pythoni impordimootor") && openWarnings[1] == "engine",
            "M2: with a fallback that finds Python, an open outline goes to it and the result says so");

        DrawingPreparationService.PythonFallback = new DrawingPreparationService.PythonFallbackHook(() => null, (_, _, _, _) => throw new InvalidOperationException("must not run"));
        var notInstalled = Fails(() => Analyze(open, Path.Combine(dir, "m2-g")));
        check(notInstalled is InvalidDataException or IOException && notInstalled.Message.Contains("paigalda impordimootor"),
            "M2: a fallback that finds no Python keeps the old message that advises installing the import engine (" + notInstalled?.Message + ")");
        DrawingPreparationService.PythonFallback = new DrawingPreparationService.PythonFallbackHook(() => throw new IOException("probe failed"), (_, _, _, _) => throw new InvalidOperationException("must not run"));
        var brokenProbe = Fails(() => Analyze(open, Path.Combine(dir, "m2-h")));
        check(brokenProbe is InvalidDataException or IOException, "M2: a Find that throws counts as no Python (" + brokenProbe?.GetType().Name + ")");
        DrawingPreparationService.PythonFallback = null; DrawingPreparationService.OpenOutlineAdvice = null;
    }

    // ── M3: the log ──────────────────────────────────────────────────────────
    static void Log(Action<bool, string> check, string dir)
    {
        var lines = new List<(string Category, string Message)>();
        string folder = Path.Combine(dir, "log");
        DrawingPrepLog.SetLogDirectory(null); DrawingPrepLog.DirectoryResolver = null; DrawingPrepLog.Sink = (c, m) => lines.Add((c, m));
        DrawingPrepLog.Log("Puhastaja", "üks rida");
        check(lines.Count == 1 && lines[0] == ("Puhastaja", "üks rida") && !Directory.Exists(folder), "M3: a line goes to the Sink; with no folder set nothing is written to a file");
        DrawingPrepLog.SetLogDirectory(folder);
        DrawingPrepLog.LogException("Puhastaja", new InvalidOperationException("viga"), "fail.dwg");
        string text = File.Exists(Path.Combine(folder, "app.log")) ? File.ReadAllText(Path.Combine(folder, "app.log")) : "";
        check(DrawingPrepLog.LogFilePath == Path.Combine(folder, "app.log") && text.Contains("[Puhastaja] fail.dwg: InvalidOperationException: viga") && lines.Count == 2,
            "M3: after SetLogDirectory the line is in app.log in the format of Calculaator and also goes to the Sink");
        DrawingPrepLog.Sink = (_, _) => throw new InvalidOperationException("sink broke");
        var sinkFailure = Fails(() => DrawingPrepLog.Log("Puhastaja", "x"));
        check(sinkFailure == null, "M3: a Sink that throws does not stop the caller");
        string blocker = Path.Combine(dir, "not-a-folder"); File.WriteAllText(blocker, "x");
        DrawingPrepLog.SetLogDirectory(Path.Combine(blocker, "sub"));
        var badFolder = Fails(() => DrawingPrepLog.Log("Puhastaja", "y"));
        check(badFolder == null, "M3: a log folder that cannot be created does not stop the caller");
        DrawingPrepLog.SetLogDirectory(null);

        lines.Clear(); DrawingPrepLog.Sink = (c, m) => lines.Add((c, m));
        DrawingPrepLog.LogOutOfMemory("Puhastaja", new OutOfMemoryException("x"), "DWG lugemine");
        check(lines.Count == 1 && lines[0].Message.StartsWith("Mälu sai otsa (DWG lugemine)"), "M3: an out-of-memory line goes to the Sink by default");
        var hostSeen = new List<string>();
        DrawingPrepLog.OutOfMemorySink = (category, exception, context) => hostSeen.Add(category + "|" + exception.Message + "|" + context);
        DrawingPrepLog.LogOutOfMemory("Puhastaja", new OutOfMemoryException("x"), "ctx");
        check(hostSeen.SequenceEqual(new[] { "Puhastaja|x|ctx" }) && lines.Count == 1, "M3: a host that handles out-of-memory entries itself gets them instead of the plain line");
        DrawingPrepLog.OutOfMemorySink = null;
        check(DrawingPrepLog.IsOutOfMemory(new InvalidOperationException("a", new OutOfMemoryException())) && DrawingPrepLog.IsOutOfMemory(new AggregateException(new OutOfMemoryException()))
            && DrawingPrepLog.IsOutOfMemory(new InsufficientMemoryException()) && !DrawingPrepLog.IsOutOfMemory(new IOException()) && !DrawingPrepLog.IsOutOfMemory(null),
            "M3: IsOutOfMemory sees it wrapped and in an aggregate, and not in an ordinary exception");
        var memory = DrawingPrepLog.SystemMemory();
        check(memory is { TotalMb: > 0 } m && m.FreeMb > 0, $"M3: SystemMemory gives the memory of the computer ({memory?.TotalMb} MB, free {memory?.FreeMb} MB)");
        DrawingPrepLog.DirectoryResolver = () => folder;
        check(DrawingPrepLog.ConfiguredLogDirectory == folder && DrawingPrepLog.LogDirectory == folder, "M3: the host's DirectoryResolver gives the folder when none is set");
        DrawingPrepLog.SetLogDirectory(dir);
        check(DrawingPrepLog.LogDirectory == dir, "M3: a folder set by SetLogDirectory wins over the host's");
        DrawingPrepLog.SetLogDirectory(null); DrawingPrepLog.DirectoryResolver = () => throw new IOException("x");
        check(DrawingPrepLog.ConfiguredLogDirectory == null && DrawingPrepLog.LogDirectory.EndsWith("DrawingPrep"), "M3: a DirectoryResolver that throws gives the temporary folder, not an exception");
        DrawingPrepLog.DirectoryResolver = null; DrawingPrepLog.Sink = null;
    }

    // ── texts ────────────────────────────────────────────────────────────────
    static void Texts(Action<bool, string> check)
    {
        DwgTexts.LanguageProvider = null; DwgTexts.Translator = null;
        check(DwgTexts.Language == "et" && DwgTexts.T(DwgTexts.RowPending, "en") == DwgTexts.RowPending && DwgTexts.Fmt(DwgTexts.ScaleWordsKnown, "en", 6) == "mõõtkava ×6",
            "Texts: without hooks the language is Estonian and a template stays as it is");
        DwgTexts.LanguageProvider = () => "en"; DwgTexts.Translator = (template, language) => language == "en" ? "<" + template + ">" : template;
        check(DwgTexts.Language == "en" && DwgTexts.Fmt(DwgTexts.ScaleWordsKnown, "en", 6) == "<mõõtkava ×6>", "Texts: a translator and a language provider of the host are used (" + DwgTexts.Fmt(DwgTexts.ScaleWordsKnown, "en", 6) + ")");
        DwgTexts.LanguageProvider = () => throw new InvalidOperationException("x"); DwgTexts.Translator = (_, _) => throw new InvalidOperationException("x");
        check(DwgTexts.Language == "et" && DwgTexts.T(DwgTexts.RowPending, "en") == DwgTexts.RowPending, "Texts: hooks that throw give Estonian and the template");
        DwgTexts.LanguageProvider = null; DwgTexts.Translator = null;
    }

    // ── the converter: program and entry point ───────────────────────────────
    static void ConverterEntry(Action<bool, string> check, string dir)
    {
        check(DwgConversionService.ChildExecutable == null, "Converter: ChildExecutable is null until a host sets it (the conversion then runs in this process)");
        check(DwgConversionChild.Switch == "--dwg-convert", "Converter: the switch a host looks for is --dwg-convert");

        var doc = NewDoc();
        PartView(doc, 1, 100, 50);
        SheetWithTitleBlock(doc, 1);
        string dwg = Write(doc, Path.Combine(dir, "child.dwg"));
        string workspace = Path.Combine(dir, "child-ws");
        int code = DwgConversionChild.RunChild(dwg, workspace, 0, "et");
        string resultPath = Path.Combine(workspace, "dwg-result.json");
        using var result = File.Exists(resultPath) ? JsonDocument.Parse(File.ReadAllText(resultPath)) : null;
        string? dxf = result?.RootElement.TryGetProperty("Conversion", out var conversion) == true && conversion.TryGetProperty("DxfPath", out var path) ? path.GetString() : null;
        check(code == 0 && dxf != null && File.Exists(dxf), $"Converter: RunChild converts a DWG, writes the answer file and returns 0 (code {code})");

        string missingWorkspace = Path.Combine(dir, "child-ws-2");
        int failedCode = DwgConversionChild.RunChild(Path.Combine(dir, "missing.dwg"), missingWorkspace, 0, "en");
        string failedText = File.Exists(Path.Combine(missingWorkspace, "dwg-result.json")) ? File.ReadAllText(Path.Combine(missingWorkspace, "dwg-result.json")) : "";
        check(failedCode == 3 && failedText.Contains("\"Error\""), "Converter: a file that does not exist gives exit code 3 and the reason in the answer file");
    }
}
