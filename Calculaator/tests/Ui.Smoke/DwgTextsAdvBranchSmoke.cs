using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ACadSharp;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.28 INDEPENDENT VERIFIER, part that needs the new API (explicit language, the converter child, language flips). Own drawings only, no customer file.
/// V1 a language flip after the analysis does not break anything and a new run in the other language leaves no leftovers;
/// V2 the explicit language wins over the setting (this is what the converter child relies on: its setting is always Estonian);
/// V3 the converter child: a crash, a lock, a memory limit, the old and the new form of the arguments, a path with Estonian letters;
/// V4 parallel analyses in both languages do not mix;
/// V5 the English texts of the Core exceptions that reach a row.
/// </summary>
sealed class DwgTextsAdvBranchSmoke : ISmokeSection
{
    public string Title => "DWG texts 2728 verifier: language flips, explicit language, converter child, parallel runs";

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Regex EstonianLetters = new("[õäöüÕÄÖÜšž]", RegexOptions.CultureInvariant);
    static readonly Regex EstonianWords = new(@"\b(mõõtkava|mõõt\w*|joonis\w*|kontuur\w*|vaade\w*|fail|faili\w*|failid|vajab|detaili\w*|kiht\w*|kihil|leheraam|kirjanurk\w*|eeldatud|teadmata|vastuolu|ühik\w*|salvesta\w*|sisesta\w*|kontrolli|märgitud|paranda\w*|ebaõnnestus\w*|puhasta\w*|analüüs\w*|peatatud|töötlen|ootel|olemit|mudeliruum\w*|paberiruum\w*|lõike\w*|puudub|alles|või|ning|kuid|siis|selle|enne|pärast|proovi|sulge|programm\w*|vaat\w*|valitud|kontrollitud|tegelik\w*|kinnita\w*|tühista|lisa|vali|kogu|tulemus\w*|põhjus\w*|hoiatus\w*|veerg\w*|kihid)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    static bool Estonian(string text) => EstonianLetters.IsMatch(text) || EstonianWords.IsMatch(text);
    static string Show(string text) => text.Length > 160 ? text[..160] + "…" : text;

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-adv2728b-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string oldLanguage = SharedState.Settings.Language;
        var oldExe = DwgConversionService.ChildExecutable; var oldLimit = DwgConversionService.ChildMemoryLimitMb;
        try
        {
            DwgConversionService.ChildExecutable = null;                       // in-process unless a case says otherwise
            if (Environment.GetEnvironmentVariable("CALCULAATOR_ADV_ENGINE_ONLY") == "1") { ImportEngine(check, dir); return; }   // the engine run: only V6 (the rest is for a run without import-runtime)
            Flip(ctx, dir);
            ExplicitLanguage(check, dir);
            Child(check, dir);
            Parallel(check, dir);
            CoreExceptions(check);
            StaticScan(ctx, dir);
            ImportEngine(check, dir);
        }
        finally
        {
            SharedState.Settings.Language = oldLanguage;
            DwgConversionService.ChildExecutable = oldExe; DwgConversionService.ChildMemoryLimitMb = oldLimit;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── helpers ──────────────────────────────────────────────────────────────
    static string Dwg(CadDocument doc, string dir, string name) => Write(doc, Path.Combine(dir, name + ".dwg"));

    static string Views(string dir, string name, params (double W, double H, double K, bool Dim)[] views)
    {
        var doc = NewDoc();
        double y = 10; int i = 0;
        foreach (var v in views)
        {
            double w = v.W / v.K, h = v.H / v.K;
            if (v.Dim) PartView(doc, v.K, v.W, v.H, 0, y, "V" + i);
            else { Rect(doc, 0, y, w, h); Hole(doc, w / 2, y + h / 2, Math.Min(v.W, v.H) / 10 / v.K); }
            y += h + 50; i++;
        }
        SheetWithTitleBlock(doc, 1);
        return Dwg(doc, dir, name);
    }

    static string Conflict(string dir, string name)
    {
        var d = NewDoc(); Rect(d, 0, 0, 60, 30); Hole(d, 30, 15, 3); SheetWithTitleBlock(d, 1);
        var three = Style(d, "T3", 3); var one = Style(d, "T1", 1);
        Linear(d, three, 0, 0, 60, 0); Linear(d, three, 60, 0, 60, 30, vertical: true); Linear(d, one, 0, 15, 30, 15); Linear(d, one, 15, 0, 15, 30, vertical: true);
        return Dwg(d, dir, name);
    }

    static string Ascii(string dir, string name, string entities, int insUnits = 4)
    {
        string path = Path.Combine(dir, name + ".dxf");
        File.WriteAllText(path, "0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n" + insUnits.ToString(CultureInfo.InvariantCulture) + "\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n");
        return path;
    }

    static string Seg(double x1, double y1, double x2, double y2, string layer = "0")
        => FormattableString.Invariant($"0\nLINE\n8\n{layer}\n10\n{x1}\n20\n{y1}\n11\n{x2}\n21\n{y2}\n");

    static string Square(double x, double y, double size, string layer = "0")
        => Seg(x, y, x + size, y, layer) + Seg(x + size, y, x + size, y + size, layer) + Seg(x + size, y + size, x, y + size, layer) + Seg(x, y + size, x, y, layer);

    static void Pump(Task task, TimeSpan limit)
    {
        var end = DateTime.UtcNow + limit;
        while (!task.IsCompleted && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }

    static Task RunOnWindowThread(object window, string method, params object[] arguments)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var run = (Task)window.GetType().GetMethod(method, Flags)!.Invoke(window, arguments)!;
            Pump(run, TimeSpan.FromMinutes(5));
            return run;
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
    }

    static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Flags)!.GetValue(owner)!;

    static Dictionary<string, object> Request(string path) => new() { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };

    /// <summary>Everything the analysis puts into the statistics and the scale decision, as one string (or the refusal).</summary>
    static string Describe(string path, string work, string? language)
    {
        try
        {
            var d = Task.Run(() => DrawingPreparationService.AnalyzeAsync(Request(path), work, CancellationToken.None, language)).GetAwaiter().GetResult();
            var parts = new List<string>();
            foreach (string key in new[] { "selection_note", "main_view_warning", "main_view_choice", "dimension_scale_message" })
                if (d.Stats.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String) parts.Add(key + ": " + v.GetString());
            foreach (string key in new[] { "dimension_scale_warnings", "warnings" })
                if (d.Stats.TryGetValue(key, out var w) && w.ValueKind == JsonValueKind.Array) parts.Add(key + ": " + string.Join(" | ", w.EnumerateArray().Select(x => x.GetString() ?? "")));
            if (d.Scale != null) parts.Add("decision: " + d.Scale.Message);
            string shown = language ?? DwgTexts.Language;             // SizeTextIn(null) is Estonian by itself; the properties of the row use the setting
            foreach (var c in d.ViewCandidates) parts.Add($"view{c.Index}: {c.SizeTextIn(shown)} :: {c.SizeSentenceIn(shown)}");
            // the row text the batch window would make of it
            var analysis = BatchDrawingRow.Compute(d, language);
            parts.Add($"row: {analysis.Level} | {analysis.Status} | {analysis.Detail}");
            return string.Join(" || ", parts);
        }
        catch (Exception ex) { return "REFUSED " + ex.GetType().Name + ": " + DwgTexts.ExceptionText(ex, language); }
    }

    // ── V1: a language flip ──────────────────────────────────────────────────
    static void Flip(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        var files = new List<string>
        {
            Views(dir, "v1-stack3", (150, 50, 1, true), (150, 46, 1, true), (150, 42, 1, false)),
            Conflict(dir, "v1-conflict"),
        };
        { var d = NewDoc(); PartView(d, 1, 100, 50); SheetWithTitleBlock(d, 1); files.Add(Dwg(d, dir, "v1-ok")); }
        string bad = Path.Combine(dir, "v1-damaged.dwg"); File.WriteAllBytes(bad, File.ReadAllBytes(files[2])[..3000]); files.Add(bad);
        files.Add(Ascii(dir, "v1-inches", Square(0, 0, 100), 1));

        string Dump(DrawingBatchPreparationWindow window)
        {
            var rows = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(window, "rows");
            return string.Join("\n", rows.Select(r => $"{r.Name}: {r.Level} | {r.Status} | {r.Detail} | {r.SizeText} | {r.ScaleWords}")) + "\nSTATUS: " + Field<TextBlock>(window, "status").Text;
        }

        SharedState.Settings.Language = "et";
        var window = new DrawingBatchPreparationWindow(files);
        ctx.Exercise(window);
        RunOnWindowThread(window, "Analyze");
        string firstEt = Dump(window);
        var rowsOf = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(window, "rows");

        // the language changes while the rows exist (the operator cannot do it with the window open, but the code must survive it)
        SharedState.Settings.Language = "en";
        var stack = rowsOf.First(r => r.Name.StartsWith("v1-stack3"));
        string note;
        try
        {
            stack.ScaleText = "2";
            window.ApplyViewChoice(stack, 1);
            rowsOf.First(r => r.Name.StartsWith("v1-ok")).RealWidthText = "abc";
            note = "no exception";
        }
        catch (ArgumentException ex) { note = "ArgumentException (expected for the invalid number): " + ex.Message; }
        check(note.StartsWith("ArgumentException") && note.Contains("Invalid real width"), "V1: after a flip to English an invalid number is refused in English (" + Show(note) + ")");
        string afterFlip = Field<TextBlock>(window, "status").Text;
        check(!Estonian(afterFlip), "V1: the status line after a view choice in the English interface is English (" + Show(afterFlip) + ")");
        string mixed = stack.Status;
        check(!Estonian(mixed.Split(" Analysis: ")[0]), "V1: the part of a row the operator's own edit writes is English after the flip (" + Show(mixed) + ")");

        // a new run in English: nothing Estonian is left in any row
        RunOnWindowThread(window, "Analyze");
        string english = Dump(window);
        var estonian = english.Split('\n').Where(l => Estonian(l.Replace("v1-", ""))).ToList();
        check(estonian.Count == 0, "V1: a new run in the English interface leaves no Estonian row or status line" + (estonian.Count > 0 ? " – " + string.Join(" || ", estonian.Take(4).Select(Show)) : ""));
        window.Close();

        // and back: the Estonian run after the English one is the Estonian run before it (rows are fresh objects, no cache of the other language)
        SharedState.Settings.Language = "et";
        var window2 = new DrawingBatchPreparationWindow(files);
        ctx.Exercise(window2);
        RunOnWindowThread(window2, "Analyze");
        string secondEt = Dump(window2);
        check(secondEt == firstEt, "V1: Estonian -> English -> Estonian gives the same rows" + (secondEt == firstEt ? "" : " – differs"));
        window2.Close();
    }

    // ── V2: the explicit language wins over the setting ──────────────────────
    static void ExplicitLanguage(Action<bool, string> check, string dir)
    {
        var cases = new List<(string Name, string Path)>
        {
            ("stack", Views(dir, "v2-stack", (150, 50, 1, true), (150, 46, 1, false), (200, 60, 2, true))),
            ("conflict", Conflict(dir, "v2-conflict")),
            ("inches-dxf", Ascii(dir, "v2-inches", Square(0, 0, 100), 1)),
            ("open-dxf", Ascii(dir, "v2-open", Seg(0, 0, 40, 0) + Seg(40, 0, 40, 20))),
            ("cross-dxf", Ascii(dir, "v2-cross", Square(0, 0, 100) + Square(60, 60, 100))),
            ("layers-dxf", Ascii(dir, "v2-layers", Square(0, 0, 100, "CUT") + Seg(0, 0, 100, 100, "DIM") + Seg(3, 3, 9, 9, "XYZ"))),
        };
        int n = 0;
        foreach (var (name, path) in cases)
        {
            SharedState.Settings.Language = "et";
            string etPlain = Describe(path, Path.Combine(dir, "x" + n++), null);
            string enUnderEt = Describe(path, Path.Combine(dir, "x" + n++), "en");
            SharedState.Settings.Language = "en";
            string enPlain = Describe(path, Path.Combine(dir, "x" + n++), null);
            string etUnderEn = Describe(path, Path.Combine(dir, "x" + n++), "et");
            check(enUnderEt == enPlain, $"V2 {name}: explicit \"en\" under an Estonian setting gives what the English setting gives" + (enUnderEt == enPlain ? "" : " – " + FirstDiff(enPlain, enUnderEt)));
            check(etUnderEn == etPlain, $"V2 {name}: explicit \"et\" under an English setting gives what the Estonian setting gives" + (etUnderEn == etPlain ? "" : " – " + FirstDiff(etPlain, etUnderEn)));
            check(!Estonian(enUnderEt.Replace("v2-", "")), $"V2 {name}: the English text has no Estonian" + (Estonian(enUnderEt) ? " – " + Show(enUnderEt) : ""));
            check(etPlain != enPlain, $"V2 {name}: the two languages differ (the test is not blind)");
        }
        SharedState.Settings.Language = "et";
    }

    static string FirstDiff(string a, string b)
    {
        var x = a.Split(" || "); var y = b.Split(" || ");
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            string p = i < x.Length ? x[i] : "<missing>", q = i < y.Length ? y[i] : "<missing>";
            if (p != q) return $"part {i + 1}: \"{Show(p)}\" ≠ \"{Show(q)}\"";
        }
        return "";
    }

    // ── V3: the converter child ──────────────────────────────────────────────
    static void Child(Action<bool, string> check, string dir)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "Calculaator.exe");
        string where = Path.Combine(Environment.SystemDirectory, "where.exe");
        check(File.Exists(exe) && File.Exists(where), "V3: the application program and a program that ends at once (where.exe) exist");

        var d = NewDoc(); PartView(d, 1, 100, 50); SheetWithTitleBlock(d, 1);
        string good = Dwg(d, dir, "v3-good");
        string estonianName = Path.Combine(dir, "v3 Põhi ä ö ü.dwg"); File.Copy(good, estonianName);
        string damaged = Path.Combine(dir, "v3-damaged.dwg"); File.WriteAllBytes(damaged, File.ReadAllBytes(good)[..4000]);
        string locked = Dwg(d, dir, "v3-locked");

        string Convert(string path, string? language, string tag)
        {
            try { Task.Run(() => DwgConversionService.ConvertAsync(path, Path.Combine(dir, "w-" + tag), CancellationToken.None, language)).GetAwaiter().GetResult(); return "<converted>"; }
            catch (Exception ex) { return ex.GetType().Name + ": " + DwgTexts.ExceptionText(ex, language); }
        }

        // (1) a child that ends at once without an answer
        DwgConversionService.ChildExecutable = where;
        string crashEn = Convert(good, "en", "c1"), crashEt = Convert(good, "et", "c2");
        check(crashEn.Contains("DWG reading stopped unexpectedly (code 0x") && !Estonian(crashEn), "V3: a child that ends without an answer: English text when English is asked (" + Show(crashEn) + ")");
        check(crashEt.Contains("DWG lugemine katkes ootamatult (kood 0x"), "V3: ... and Estonian when Estonian is asked (" + Show(crashEt) + ")");

        // (2) the real child: damaged, locked, memory limit, Estonian path, the old argument form
        DwgConversionService.ChildExecutable = exe; DwgConversionService.ChildMemoryLimitMb = 4000;
        string dmgEn = Convert(damaged, "en", "c3"), dmgEt = Convert(damaged, "et", "c4");
        check(dmgEn.StartsWith("InvalidDataException: DWG conversion failed:") && !Estonian(dmgEn), "V3: a damaged file through the child, English (" + Show(dmgEn) + ")");
        check(dmgEt.StartsWith("InvalidDataException: DWG teisendamine ebaõnnestus:"), "V3: ... Estonian (" + Show(dmgEt) + ")");
        string okName = Convert(estonianName, "en", "c5");
        check(okName == "<converted>", "V3: a path with Estonian letters and spaces is passed to the child and converted (" + Show(okName) + ")");

        string lockedEn, lockedEt, lockedEnInProcess;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            lockedEn = Convert(locked, "en", "c6"); lockedEt = Convert(locked, "et", "c7");
            DwgConversionService.ChildExecutable = null;
            // through the analysis, as the cleaner calls it: the conversion refusal is turned into the text of the row there
            try { Task.Run(() => DrawingPreparationService.AnalyzeAsync(Request(locked), Path.Combine(dir, "w-c8"), CancellationToken.None, "en")).GetAwaiter().GetResult(); lockedEnInProcess = "<analysed>"; }
            catch (Exception ex) { lockedEnInProcess = ex.GetType().Name + ": " + DwgTexts.ExceptionText(ex, "en"); }
            DwgConversionService.ChildExecutable = exe;
        }
        check(lockedEn.Contains(DrawingFileLockedException.MessageEn) && !Estonian(lockedEn), "V3: a locked file through the child, English (" + Show(lockedEn) + ")");
        check(lockedEt.Contains(DrawingFileLockedException.MessageEt), "V3: ... Estonian (" + Show(lockedEt) + ")");
        check(lockedEnInProcess.Contains(DrawingFileLockedException.MessageEn), "V3: a locked file in this process, English (" + Show(lockedEnInProcess) + ")");

        DwgConversionService.ChildMemoryLimitMb = 1;
        string memEn = Convert(good, "en", "c9"), memEt = Convert(good, "et", "c10");
        check(memEn.Contains("DWG reading was stopped: processing the file needed more than 1 MB of memory (v3-good.dwg)") && !Estonian(memEn.Replace("v3-good", "")), "V3: the memory limit of the child, English (" + Show(memEn) + ")");
        check(memEt.Contains("DWG lugemine peatati: faili töötlemine vajas üle 1 MB mälu (v3-good.dwg)"), "V3: ... Estonian (" + Show(memEt) + ")");
        DwgConversionService.ChildMemoryLimitMb = 4000;

        // (3) the null language means the setting of the moment
        SharedState.Settings.Language = "en";
        string viaSetting = Convert(damaged, null, "c11");
        SharedState.Settings.Language = "et";
        string viaSettingEt = Convert(damaged, null, "c12");
        check(viaSetting.Contains("DWG conversion failed") && viaSettingEt.Contains("DWG teisendamine ebaõnnestus"), "V3: no language given = the language of the settings (" + Show(viaSetting) + " / " + Show(viaSettingEt) + ")");
        DwgConversionService.ChildExecutable = null;
    }

    // ── V4: parallel analyses ────────────────────────────────────────────────
    static void Parallel(Action<bool, string> check, string dir)
    {
        var paths = new[]
        {
            Views(dir, "v4-stack", (150, 50, 1, true), (150, 46, 1, false), (200, 60, 2, true)),
            Conflict(dir, "v4-conflict"),
            Ascii(dir, "v4-inches", Square(0, 0, 100), 1),
            Ascii(dir, "v4-cross", Square(0, 0, 100) + Square(60, 60, 100)),
        };
        SharedState.Settings.Language = "et";
        var expected = new Dictionary<(string, string), string>();
        int n = 0;
        foreach (string p in paths) foreach (string lang in new[] { "et", "en" }) expected[(p, lang)] = Describe(p, Path.Combine(dir, "p" + n++), lang);
        var jobs = new List<Task<(string, string, string)>>();
        for (int round = 0; round < 3; round++)
            foreach (string p in paths)
                foreach (string lang in new[] { "en", "et" })
                {
                    string path = p, language = lang; int id = n++;
                    jobs.Add(Task.Run(() => (path, language, Describe(path, Path.Combine(dir, "p" + id), language))));
                }
        Task.WaitAll(jobs.ToArray());
        var wrong = jobs.Select(j => j.Result).Where(r => r.Item3 != expected[(r.Item1, r.Item2)]).ToList();
        check(wrong.Count == 0, $"V4: {jobs.Count} parallel analyses in both languages give the same texts as the sequential ones" + (wrong.Count > 0 ? " – " + string.Join(" || ", wrong.Take(3).Select(w => $"{Path.GetFileName(w.Item1)}/{w.Item2}: {FirstDiff(expected[(w.Item1, w.Item2)], w.Item3)}")) : ""));
    }

    // ── V7: every text a window of the cleaner shows in the English interface ──
    static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var d in Logical(child)) yield return d;
    }

    static List<string> TextsOf(Window window)
    {
        var texts = new List<string> { UiLanguage.Translate(window.Title, SharedState.Settings.Language) };
        foreach (var d in Logical((DependencyObject)window.Content))
        {
            switch (d)
            {
                case TextBlock t: texts.Add(t.Text); break;
                case HeaderedContentControl h when h.Header is string hs: texts.Add(hs); break;
                case HeaderedItemsControl hi when hi.Header is string his: texts.Add(his); break;
                case ContentControl c when c.Content is string s: texts.Add(s); break;
                case ComboBox combo: texts.AddRange(combo.Items.OfType<string>()); break;
                case DataGrid grid: foreach (var column in grid.Columns) if (column.Header is string ch) texts.Add(ch); break;
            }
            if (d is FrameworkElement fe && fe.ToolTip is string tip) texts.Add(tip);
        }
        return texts.Where(t => t.Length > 0).ToList();
    }

    static void LayOut(Window window)
    {
        var content = (FrameworkElement)window.Content;
        var size = new Size(1600, 1000);
        content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
        foreach (var element in Logical(content).OfType<FrameworkElement>().ToList()) element.ApplyTemplate();
        content.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
    }

    static void StaticScan(SmokeContext ctx, string dir)
    {
        var check = ctx.Check;
        string previous = SharedState.Settings.Language;
        SharedState.Settings.Language = "en";
        var dump = new StringBuilder();
        try
        {
            string stack = Views(dir, "v7-stack", (150, 50, 1, true), (150, 46, 1, true), (150, 42, 1, false));
            var drawing = Task.Run(() => DrawingPreparationService.AnalyzeAsync(Request(stack), Path.Combine(dir, "v7a"), CancellationToken.None, "en")).GetAwaiter().GetResult();
            // The application translates a window with UiLanguage.Apply(window) when it is loaded (App.xaml.cs, class handler of Window.Loaded) and nothing else
            // afterwards: so the window is SHOWN (on the hidden desktop of the test run), the handler is emulated, and only then is the analysis run.
            void Scan(string name, Window window, int minimum, Action? afterLoaded = null, bool expectAutomaticReview = false)
            {
                // Analysing an ambiguous row now offers the source editor automatically. Cancel only this test
                // batch's own review, while its modal dispatcher runs, so the static language scan can continue.
                var seenReviews = new HashSet<DrawingRoleEditorWindow>();
                DispatcherTimer? dismissReview = null;
                EventHandler? dismissTick = null;
                IEnumerable<DrawingRoleEditorWindow> OwnedReviews() => Application.Current.Windows.OfType<DrawingRoleEditorWindow>()
                    .Where(editor => ReferenceEquals(editor.Owner, window) && editor.IsVisible).ToArray();
                try
                {
                    if (window is DrawingBatchPreparationWindow)
                    {
                        dismissReview = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(25) };
                        dismissTick = (_, _) =>
                        {
                            foreach (var editor in OwnedReviews())
                            {
                                seenReviews.Add(editor);
                                editor.Close();
                            }
                        };
                        dismissReview.Tick += dismissTick;
                        dismissReview.Start();
                    }
                    window.Show();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    UiLanguage.Apply(window, "en");
                    afterLoaded?.Invoke();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    var texts = TextsOf(window);
                    dump.AppendLine("## " + name);
                    foreach (string t in texts) dump.AppendLine(t.Replace("\r", " ").Replace("\n", " ⏎ "));
                    var bad = texts.Where(Estonian).ToList();
                    check(texts.Count >= minimum && bad.Count == 0, $"VS {name}: all {texts.Count} texts of the window are English in the English interface" + (bad.Count > 0 ? " – " + string.Join(" || ", bad.Take(6).Select(Show)) : ""));
                    if (expectAutomaticReview)
                        check(seenReviews.Count == 1, $"VS {name}: the ambiguous drawing automatically offered one owned source review ({seenReviews.Count})");
                }
                finally
                {
                    if (dismissReview != null)
                    {
                        dismissReview.Stop();
                        if (dismissTick != null) dismissReview.Tick -= dismissTick;
                    }
                    foreach (var editor in OwnedReviews()) editor.Close();
                    window.Close();
                }
            }
            Scan("batch window, no files", new DrawingBatchPreparationWindow(), 8);
            var batch = new DrawingBatchPreparationWindow();
            Scan("batch window, after a run with a view choice open", batch, 12, () =>
            {
                typeof(DrawingBatchPreparationWindow).GetMethod("AddRow", Flags)!.Invoke(batch, new object[] { stack });
                RunOnWindowThread(batch, "Analyze");
            }, expectAutomaticReview: true);
            Scan("view picker", new DrawingViewChoiceWindow(drawing, "v7-stack.dwg"), 8);
            Scan("single window, empty", new DrawingPreparationWindow(), 25);
            var singleFile = new DrawingPreparationWindow();
            Scan("single window, after an analysis with a view choice open", singleFile, 25, () =>
            {
                Field<TextBox>(singleFile, "file").Text = stack;
                RunOnWindowThread(singleFile, "Analyze", false);
            });
        }
        finally
        {
            SharedState.Settings.Language = previous;
            string? dumpTo = Environment.GetEnvironmentVariable("CALCULAATOR_ADV_DUMP");
            if (!string.IsNullOrEmpty(dumpTo)) File.WriteAllText(dumpTo, dump.ToString(), new UTF8Encoding(false));
        }
    }

    // ── V6: the Python import engine as the second chance for an outline the built-in reader cannot close ──
    /// <summary>Runs only when an import engine sits next to the test (<c>import-runtime\Scripts\python.exe</c>; the verifier made a venv there with a stand-in <c>ezdxf</c>, no download).
    /// The real <c>ImportTools\worker.py</c> then answers for an open DXF outline, and its texts are Estonian only.</summary>
    static void ImportEngine(Action<bool, string> check, string dir)
    {
        string python = Path.Combine(AppContext.BaseDirectory, "import-runtime", "Scripts", "python.exe");
        if (!File.Exists(python)) return;
        string open = Ascii(dir, "v6-open", Seg(0, 0, 40, 0) + Seg(40, 0, 40, 20));
        string closes = Ascii(dir, "v6-closes", Seg(0, 0, 40, 0) + Seg(40, 0, 40, 20));
        SharedState.Settings.Language = "en";
        string refused = Describe(open, Path.Combine(dir, "e1"), "en");
        string accepted = Describe(closes, Path.Combine(dir, "e2"), "en");
        check(refused.Contains("REFUSED") && !Estonian(refused), "V6: an open outline refused by the import engine is refused in English (" + refused + ")");
        check(!accepted.Contains("REFUSED") && !Estonian(accepted.Replace("v6-closes", "")), "V6: the warnings of an outline closed by the import engine are English (" + accepted + ")");
        SharedState.Settings.Language = "et";
    }

    // ── V5: the English texts of Core exceptions ─────────────────────────────
    static void CoreExceptions(Action<bool, string> check)
    {
        SharedState.Settings.Language = "en";
        var square = new List<Point2D> { new(0, 0), new(10, 0), new(10, 10), new(0, 10) };
        string shownIn = "en";
        string Try(Action a) { try { a(); return "<none>"; } catch (Exception ex) { return DwgTexts.ExceptionText(ex, shownIn); } }
        var texts = new Dictionary<string, string>
        {
            ["none"] = Try(() => DrawingContours.MakeParts(new List<List<Point2D>>(), 10, "x")),
            ["width0"] = Try(() => DrawingContours.MakeParts(new[] { square }, 0, "x")),
            ["widthNaN"] = Try(() => DrawingContours.MakeParts(new[] { square }, double.NaN, "x")),
            ["flat"] = Try(() => DrawingContours.MakeParts(new[] { new List<Point2D> { new(0, 0), new(10, 0), new(20, 0) } }, 10, "x")),
            ["cross"] = Try(() => DrawingContours.MakeParts(new[] { square, new List<Point2D> { new(5, 5), new(15, 5), new(15, 15), new(5, 15) } }, 10, "x")),
            ["touch"] = Try(() => DrawingContours.MakeParts(new[] { square, new List<Point2D> { new(10, 0), new(20, 0), new(20, 10), new(10, 10) } }, 10, "x")),
            ["export-empty"] = Try(() => PreparedDxfExportService.Export(Path.Combine(Path.GetTempPath(), "adv.dxf"), Array.Empty<Part>(), "en")),
        };
        foreach (var (key, text) in texts)
            check(text != "<none>" && !Estonian(text), $"V5 {key}: the English text of the refusal has no Estonian ({Show(text)})");
        SharedState.Settings.Language = "et"; shownIn = "et";
        check(Try(() => DrawingContours.MakeParts(new List<List<Point2D>>(), 10, "x")) == "Vali vähemalt üks kontuur.", "V5: and the Estonian one is unchanged");
        // the exception the language does not know stays what it is
        check(DwgTexts.ExceptionText(new InvalidDataException("Eesti"), "en") == "Eesti" && BilingualText.Of(new Exception("x"), null) == "x", "V5: an exception without an English twin keeps its message");
    }
}
