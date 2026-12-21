using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ACadSharp;
using ACadSharp.IO;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.28 (rühm dwgtekst, punkt I): the texts of the single-file cleaner ("Joonise puhastus ja teisendamine nestinguks": the status line, the size line, the scale frame,
/// the contour list, the errors) follow the language of the interface too. Synthetic drawings only; the window is laid out off-screen and driven through its fields
/// and methods (reflection), nothing is shown and no dialog is opened. As for the batch cleaner (DwgTextsSmoke): the Estonian output is compared with a golden
/// snapshot (<c>Golden\dwg_texts_single_et.txt</c>, made from the code before the texts were made bilingual), the English output has no Estonian letter or word.
/// This file uses nothing of the 2.7.28 code, so that the golden snapshot could be made with the 2.7.27 program.
/// </summary>
sealed class DwgTextsSingleSmoke : ISmokeSection
{
    public string Title => "DWG cleaner 2728 single-file cleaner texts: Estonian golden snapshot, English interface without Estonian";

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-dwg2728s-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string oldLanguage = SharedState.Settings.Language;
        try
        {
            string et = Snapshot(ctx, Path.Combine(dir, "et"), "et");
            string? writeTo = Environment.GetEnvironmentVariable("CALCULAATOR_DWGTEXTS_SINGLE_WRITE_GOLDEN");
            if (!string.IsNullOrEmpty(writeTo))
            {
                File.WriteAllText(writeTo, et, new UTF8Encoding(false));
                check(true, "S0: the golden snapshot of the single-file cleaner was written to " + writeTo + " (" + et.Length + " characters)");
            }
            else
            {
                string path = Path.Combine(AppContext.BaseDirectory, "Golden", "dwg_texts_single_et.txt");
                if (!File.Exists(path)) check(false, "S1: the golden snapshot Golden\\dwg_texts_single_et.txt is next to the test");
                else
                {
                    var a = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n").Split('\n');
                    var b = et.Replace("\r\n", "\n").Split('\n');
                    var diffs = new List<string>();
                    for (int i = 0; i < Math.Max(a.Length, b.Length) && diffs.Count < 6; i++)
                    {
                        string x = i < a.Length ? a[i] : "<missing>", y = i < b.Length ? b[i] : "<missing>";
                        if (x != y) diffs.Add($"line {i + 1}: golden \"{x}\" ≠ now \"{y}\"");
                    }
                    check(diffs.Count == 0, $"S1: the Estonian texts of the single-file cleaner are byte for byte those of the golden snapshot ({a.Length - 1} lines)" + (diffs.Count > 0 ? " – " + string.Join(" || ", diffs) : ""));
                }
            }

            string en = Snapshot(ctx, Path.Combine(dir, "en"), "en");
            string? writeEnglish = Environment.GetEnvironmentVariable("CALCULAATOR_DWGTEXTS_SINGLE_WRITE_ENGLISH");
            if (!string.IsNullOrEmpty(writeEnglish)) File.WriteAllText(writeEnglish, en, new UTF8Encoding(false));
            var estonian = EstonianIn(en).ToList();
            check(estonian.Count == 0, $"S2: not one text of the single-file cleaner in the English interface has an Estonian letter or an Estonian word ({en.Split('\n').Length - 1} lines)"
                + (estonian.Count > 0 ? " – " + string.Join(" || ", estonian.Take(8)) + (estonian.Count > 8 ? $" … ({estonian.Count} in all)" : "") : ""));
            foreach (string phrase in new[]
            {
                "p06.nofile = Choose the input file first.", "p06.threshold = The threshold must be 1–254.", "p06.crop = Invalid number \"a\". Example: 12.5 or 12,5", "p06.page = Invalid integer \"x\".",
                "p06.estimate = The size model is available for a technical PDF only.", "p01.accept.unconfirmed = Confirm the contours and the scale.", "p01.export.unconfirmed = Saving the DXF failed: Confirm the contours and the scale.",
                "frame: Drawn 16.666667 × 8.333333 → real 50 × 25 mm (scale ×3). The suggestion was: Scale ×6", "size: Selected 2 / 3 contours. Selected width in the source: 16,667 → real 100 mm. Green = included; grey = removed.",
                "Closed contours found: 4", "Sheet frame removed. The operator chose the main view (view 2/3, contour #3)", "The drawing has several similar views. Choose the view to cut from the list on the left first.",
                "contour: #2 · area 4725 | The area is in source units until the scale is confirmed.", "confirm: Contours and real size are checked",
                "p07.damaged = status: DWG conversion failed: the file is truncated", "p09.emptydwg = status: The DWG model space is empty (DWG version AC1032).",
                "views: The drawing has several similar views: choose the view to cut. Nothing can be added or saved as DXF without a choice.", "Scale ×6 (3 dimensions, DIMLFAC 6) – confirm.",
                "Sheet frame removed. The largest (by real size) of the contours that carry dimensions was taken as the main view",
            })
                check(en.Contains(phrase), "S3: the English snapshot of the single-file cleaner has the phrase \"" + phrase + "\"");

            StaticLabels(ctx);
        }
        finally
        {
            SharedState.Settings.Language = oldLanguage;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── helpers ──────────────────────────────────────────────────────────────
    // ── the static texts of the window (translated by UiLanguage.Apply when the window is loaded) ──
    static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T found) yield return found;
            foreach (var inner in Logical<T>(child)) yield return inner;
        }
    }

    static void Layout(Window window, double width = 1600, double height = 1000)
    {
        var content = (FrameworkElement)window.Content;
        var size = new Size(width, height);
        content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout();
        foreach (var element in Logical<FrameworkElement>(content).ToList()) element.ApplyTemplate();
        content.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
    }

    static void StaticLabels(SmokeContext ctx)
    {
        string previous = SharedState.Settings.Language;
        SharedState.Settings.Language = "en";
        try
        {
            var window = new DrawingPreparationWindow();
            ctx.Exercise(window);
            Layout(window);
            UiLanguage.Apply((DependencyObject)window.Content, "en");
            var texts = new List<string>();
            foreach (var element in Logical<FrameworkElement>((DependencyObject)window.Content).Prepend((FrameworkElement)window.Content))
            {
                switch (element)
                {
                    case TextBlock t: texts.Add(t.Text); break;
                    case ContentControl c when c.Content is string s: texts.Add(s); break;
                    case HeaderedContentControl h when h.Header is string hs: texts.Add(hs); break;
                    case ComboBox combo: texts.AddRange(combo.Items.OfType<string>()); break;
                }
                if (element.ToolTip is string tip) texts.Add(tip);
            }
            var estonian = EstonianIn(string.Join("\n", texts.Where(t => t.Length > 0).Select((t, i) => "label" + i + " = " + t.Replace("\n", " ")))).ToList();
            ctx.Check(texts.Count > 25 && estonian.Count == 0, $"S4: the static labels, buttons, hints and list items of the single-file cleaner are English in the English interface ({texts.Count} texts)"
                + (estonian.Count > 0 ? " – " + string.Join(" || ", estonian.Take(8)) : ""));
            ctx.Check(texts.Contains("Choose file…") && texts.Contains("Clean / detect contours") && texts.Contains("Add to calculation") && texts.Contains("Vector lines") && texts.Contains("Install import engine"),
                "S4: ...for example \"Choose file…\", \"Clean / detect contours\", \"Add to calculation\", \"Vector lines\" and \"Install import engine\"");
            window.Close();
        }
        finally { SharedState.Settings.Language = previous; }
    }

    static readonly Regex EstonianLetters = new("[õäöüÕÄÖÜšž]", RegexOptions.CultureInvariant);
    static readonly Regex EstonianWords = new(@"\b(mõõtkava|mõõt\w*|joonis\w*|kontuur\w*|vaade\w*|fail|faili\w*|failid|vajab|detaili\w*|kiht\w*|kihil|leheraam|kirjanurk\w*|eeldatud|teadmata|vastuolu|ühik\w*|salvesta\w*|sisesta\w*|kontrolli|märgitud|paranda\w*|ebaõnnestus\w*|puhasta\w*|analüüs\w*|peatatud|töötlen|ootel|olemit|mudeliruum\w*|paberiruum\w*|lõike\w*|pind|valitud|laius\w*|päris|joonistatud|hinnang\w*|soovitus|kinnita\w*|lävi|vigane|arv|täisarv|näide|impordimootor\w*)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    static IEnumerable<string> EstonianIn(string snapshot)
    {
        foreach (string line in snapshot.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal)) continue;
            int at = line.IndexOf(" = ", StringComparison.Ordinal);
            string key = at < 0 ? line : line[..at], value = at < 0 ? "" : line[(at + 3)..];
            var letter = EstonianLetters.Match(value);
            var word = EstonianWords.Match(value);
            if (letter.Success) yield return $"{key}: \"{letter.Value}\" in …{Context(value, letter.Index)}…";
            else if (word.Success) yield return $"{key}: \"{word.Value}\" in …{Context(value, word.Index)}…";
        }
    }

    static string Context(string text, int index) => text.Substring(Math.Max(0, index - 30), Math.Min(text.Length - Math.Max(0, index - 30), 70));

    static CadDocument Doc(Action<CadDocument> build, string insUnits = "Millimeters")
    {
        var doc = NewDoc(insUnits);
        build(doc);
        return doc;
    }

    static string PartDrawing(string dir, string name, double k, string insUnits = "Millimeters", bool dxf = false)
    {
        var doc = NewDoc(insUnits);
        PartView(doc, k, 100, 50);
        SheetWithTitleBlock(doc, 1);
        if (!dxf) return Write(doc, Path.Combine(dir, name + ".dwg"));
        string path = Path.Combine(dir, name + ".dxf");
        DxfWriter.Write(path, doc, false, null, (_, _) => { });
        return path;
    }

    static string Stack(string dir, string name, params (double W, double H)[] bottomToTop)
    {
        var doc = NewDoc("Millimeters");
        double y = 10; int i = 0;
        foreach (var (w, h) in bottomToTop) { PartView(doc, 1, w, h, 0, y, "V" + i); y += h + 50; i++; }
        SheetWithTitleBlock(doc, 1);
        return Write(doc, Path.Combine(dir, name + ".dwg"));
    }

    static void Pump(Task task, TimeSpan limit)
    {
        var end = DateTime.UtcNow + limit;
        while (!task.IsCompleted && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }

    static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Flags)!.GetValue(owner)!;

    static void Analyze(DrawingPreparationWindow window, bool estimate = false)
    {
        var oldContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try { var run = (Task)typeof(DrawingPreparationWindow).GetMethod("Analyze", Flags)!.Invoke(window, new object[] { estimate })!; Pump(run, TimeSpan.FromMinutes(3)); }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
    }

    static string Dump(DrawingPreparationWindow window)
    {
        var parts = new List<string>
        {
            "status: " + Field<TextBlock>(window, "status").Text,
            "size: " + Field<TextBlock>(window, "size").Text,
            "width: " + Field<TextBox>(window, "width").Text + " scale: " + Field<TextBox>(window, "scale").Text,
            "frame: " + (Field<Border>(window, "scaleFrame").Visibility == Visibility.Visible ? Field<TextBlock>(window, "scaleInfo").Text : "<hidden>"),
            "confirm: " + Field<CheckBox>(window, "confirmed").Content,
            "views: " + (Field<Panel>(window, "viewPanel").Visibility == Visibility.Visible ? Field<TextBlock>(window, "viewNotice").Text : "<hidden>"),
        };
        foreach (var box in Field<StackPanel>(window, "list").Children.OfType<CheckBox>()) parts.Add("contour: " + box.Content + " | " + box.ToolTip);
        return string.Join(" || ", parts);
    }

    static string Call(DrawingPreparationWindow window, string method)
    {
        try { typeof(DrawingPreparationWindow).GetMethod(method, Flags)!.Invoke(window, null); return Field<TextBlock>(window, "status").Text; }
        catch (TargetInvocationException ex) { return "THROWN " + ex.InnerException!.GetType().Name + ": " + ex.InnerException.Message; }
    }

    // ── the scenario list ────────────────────────────────────────────────────
    static string Snapshot(SmokeContext ctx, string dir, string language)
    {
        Directory.CreateDirectory(dir);
        var snap = new StringBuilder();
        string Norm(string? text) => (text ?? "<null>").Replace(dir, "<dir>").Replace(Path.GetTempPath().TrimEnd('\\'), "<temp>").Replace("\r\n", "\\n").Replace("\n", "\\n");
        void Put(string key, string? value) => snap.Append(key).Append(" = ").Append(Norm(value)).Append('\n');
        string previous = SharedState.Settings.Language;
        SharedState.Settings.Language = language;
        try
        {
            DrawingPreparationWindow Open(string path) { var w = new DrawingPreparationWindow(path); ctx.Exercise(w); return w; }

            // 1:6 drawing: scale ×6, the frame is yellow; the operator types a scale and a width
            var sixth = Open(PartDrawing(dir, "p01-sixth", 6));
            Analyze(sixth);
            Put("p01.analysed", Dump(sixth));
            Field<TextBox>(sixth, "scale").Text = "3";
            Put("p01.scale3", Dump(sixth));
            Field<TextBox>(sixth, "width").Text = "12,5";
            Put("p01.width12_5", Dump(sixth));
            Field<TextBox>(sixth, "scale").Text = "x6";
            Put("p01.scale6", Dump(sixth));
            Put("p01.accept.unconfirmed", Call(sixth, "Accept"));
            Put("p01.export.unconfirmed", Call(sixth, "Export"));
            Field<CheckBox>(sixth, "confirmed").IsChecked = true;
            Put("p01.makeparts.confirmed", Call(sixth, "MakeParts"));
            // opt-in picture (CALCULAATOR_DWG_SCREENSHOT = folder): the window as the operator sees it in the language of the interface
            if (language == "en") { Layout(sixth); UiLanguage.Apply((DependencyObject)sixth.Content, "en"); }
            DwgFixtureCheck.Screenshot(sixth, "dwgtekst-single-" + language + ".png", 1300, 900);
            sixth.Close();

            var unknown = Open(Write(Doc(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); SheetWithTitleBlock(d, 1); }, "Unitless"), Path.Combine(dir, "p02-unknown.dwg")));
            Analyze(unknown);
            Put("p02.unknown", Dump(unknown));
            unknown.Close();

            var assumed = Open(Write(Doc(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); SheetWithTitleBlock(d, 1); }), Path.Combine(dir, "p03-assumed.dwg")));
            Analyze(assumed);
            Put("p03.assumed", Dump(assumed));
            assumed.Close();

            var inches = Open(PartDrawing(dir, "p04-inches", 1, "Inches", dxf: true));
            Analyze(inches);
            Put("p04.inches", Dump(inches));
            inches.Close();

            // several similar views: the list of views, the notice, the refusal to add before a choice
            var stack = Open(Stack(dir, "p05-stack", (150, 50), (150, 45), (150, 40)));
            Analyze(stack);
            Put("p05.stack", Dump(stack));
            Put("p05.stack.makeparts", Call(stack, "MakeParts"));
            Put("p05.stack.accept", Call(stack, "Accept"));
            Field<ListBox>(stack, "viewList").SelectedIndex = 1;
            Put("p05.stack.chosen", Dump(stack));
            stack.Close();

            // the refusals before anything is analysed
            var empty = new DrawingPreparationWindow(); ctx.Exercise(empty);
            Analyze(empty);
            Put("p06.nofile", Field<TextBlock>(empty, "status").Text);
            string good = PartDrawing(dir, "p06-good", 1);
            Field<TextBox>(empty, "file").Text = good;
            Field<TextBox>(empty, "threshold").Text = "999"; Analyze(empty);
            Put("p06.threshold", Field<TextBlock>(empty, "status").Text);
            Field<TextBox>(empty, "threshold").Text = "160"; Field<TextBox>(empty, "crop").Text = "a;b;c;d"; Analyze(empty);
            Put("p06.crop", Field<TextBlock>(empty, "status").Text);
            Field<TextBox>(empty, "crop").Text = "0;0;100;100"; Field<TextBox>(empty, "page").Text = "x"; Analyze(empty);
            Put("p06.page", Field<TextBlock>(empty, "status").Text);
            Field<TextBox>(empty, "page").Text = "1"; Analyze(empty, estimate: true);
            Put("p06.estimate", Field<TextBlock>(empty, "status").Text);
            empty.Close();

            string damaged = Path.Combine(dir, "p07-damaged.dwg"); File.WriteAllBytes(damaged, File.ReadAllBytes(good)[..6000]);
            var broken = Open(damaged);
            Analyze(broken);
            Put("p07.damaged", Dump(broken));
            broken.Close();

            string text = Path.Combine(dir, "p08-text.dwg"); File.WriteAllText(text, "this is not a drawing");
            var notDwg = Open(text);
            Analyze(notDwg);
            Put("p08.notdwg", Dump(notDwg));
            notDwg.Close();

            var emptyDwg = Open(Write(NewDoc(), Path.Combine(dir, "p09-empty.dwg")));
            Analyze(emptyDwg);
            Put("p09.emptydwg", Dump(emptyDwg));
            emptyDwg.Close();
        }
        finally { SharedState.Settings.Language = previous; }
        return snap.ToString();
    }
}
