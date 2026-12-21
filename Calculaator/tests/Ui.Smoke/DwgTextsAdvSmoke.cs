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
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.28 INDEPENDENT VERIFIER (group dwgtekst, check of the English texts of the DWG cleaner). Written by the verifier, not by the group, with its OWN drawings, so it
/// does not repeat the group's scenarios. This file compiles against 2.7.27 as well as against the branch (it uses only the API both have), so the SAME scenario list
/// can be run on the code before the change (<c>CALCULAATOR_ADV_WRITE_GOLDEN=&lt;file&gt;</c> writes the Estonian output) and on the branch (the Estonian output must be
/// byte for byte the golden <c>Golden\adv_dwg_texts_et.txt</c>; the English output must have no Estonian). Only synthetic drawings, no customer file.
/// Cases: A damaged / empty / locked / odd DWG and DXF, B 24 DXF unit codes, C layer names, D scale decisions (random hint sets, seed fixed), E view choice (2, 3, 5 views),
/// F operator edits of the scale, G error texts of the window operations.
/// </summary>
sealed class DwgTextsAdvSmoke : ISmokeSection
{
    public string Title => "DWG texts 2728 verifier: own corpus, Estonian differential, English leak search";

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static string Lang => SharedState.Settings.Language;

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        if (Environment.GetEnvironmentVariable("CALCULAATOR_ADV_ENGINE_ONLY") == "1") return;     // the run with the import engine looks at V6 only
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-adv2728-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string oldLanguage = SharedState.Settings.Language;
        try
        {
            string et = Snapshot(ctx, Path.Combine(dir, "et"), "et");
            string? writeTo = Environment.GetEnvironmentVariable("CALCULAATOR_ADV_WRITE_GOLDEN");
            if (!string.IsNullOrEmpty(writeTo))
            {
                File.WriteAllText(writeTo, et, new UTF8Encoding(false));
                check(true, "ADV0: the Estonian output was written to " + writeTo + " (" + et.Split('\n').Length + " lines)");
            }
            else CompareWithGolden(check, et);

            string en = Snapshot(ctx, Path.Combine(dir, "en"), "en");
            string? writeEn = Environment.GetEnvironmentVariable("CALCULAATOR_ADV_WRITE_ENGLISH");
            if (!string.IsNullOrEmpty(writeEn)) File.WriteAllText(writeEn, en, new UTF8Encoding(false));
            if (Environment.GetEnvironmentVariable("CALCULAATOR_ADV_SKIP_ENGLISH") != "1") EnglishChecks(check, et, en);

            // determinism: Estonian again after the English run (no state of the English run may stay behind)
            string etAgain = Snapshot(ctx, Path.Combine(dir, "et2"), "et");
            check(etAgain == et, "ADV5: Estonian -> English -> Estonian gives the same Estonian output (nothing of the English run stays behind)" + (etAgain == et ? "" : " – " + FirstDiff(et, etAgain)));
        }
        finally
        {
            SharedState.Settings.Language = oldLanguage;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── comparison ───────────────────────────────────────────────────────────
    static string FirstDiff(string a, string b)
    {
        var x = a.Replace("\r\n", "\n").Split('\n'); var y = b.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            string p = i < x.Length ? x[i] : "<missing>", q = i < y.Length ? y[i] : "<missing>";
            if (p != q) return $"line {i + 1}: golden \"{p}\" ≠ now \"{q}\"";
        }
        return "";
    }

    static void CompareWithGolden(Action<bool, string> check, string et)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Golden", "adv_dwg_texts_et.txt");
        if (!File.Exists(path)) { check(false, "ADV1: the golden file Golden\\adv_dwg_texts_et.txt is next to the test"); return; }
        string golden = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        string now = et.Replace("\r\n", "\n");
        int lines = golden.Split('\n').Length - 1;
        check(golden == now, $"ADV1: the Estonian output of {lines} lines of the verifier's own corpus is byte for byte what 2.7.27 gives" + (golden == now ? "" : " – " + FirstDiff(golden, now)));
    }

    // ── the corpus ───────────────────────────────────────────────────────────
    static string Dwg(CadDocument doc, string dir, string name) => Write(doc, Path.Combine(dir, name + ".dwg"));

    static string Ascii(string dir, string name, string entities, int insUnits = 4, string tables = "", string blocks = "", bool header = true)
    {
        string path = Path.Combine(dir, name + ".dxf");
        var sb = new StringBuilder();
        if (header) sb.Append("0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n" + insUnits.ToString(CultureInfo.InvariantCulture) + "\n0\nENDSEC\n");
        if (tables.Length > 0) sb.Append("0\nSECTION\n2\nTABLES\n").Append(tables).Append("0\nENDSEC\n");
        if (blocks.Length > 0) sb.Append("0\nSECTION\n2\nBLOCKS\n").Append(blocks).Append("0\nENDSEC\n");
        sb.Append("0\nSECTION\n2\nENTITIES\n").Append(entities).Append("0\nENDSEC\n0\nEOF\n");
        File.WriteAllText(path, sb.ToString());
        return path;
    }

    static string Seg(double x1, double y1, double x2, double y2, string layer = "0")
        => FormattableString.Invariant($"0\nLINE\n8\n{layer}\n10\n{x1}\n20\n{y1}\n11\n{x2}\n21\n{y2}\n");

    static string Square(double x, double y, double size, string layer = "0")
        => Seg(x, y, x + size, y, layer) + Seg(x + size, y, x + size, y + size, layer) + Seg(x + size, y + size, x, y + size, layer) + Seg(x, y + size, x, y, layer);

    static string Layer(string name, int flags) => $"0\nLAYER\n2\n{name}\n70\n{flags}\n62\n7\n";

    /// <summary>Several similar views stacked one above the other; a view is dimensioned (scale k) or bare.</summary>
    static string Stack(string dir, string name, params (double W, double H, double K, bool Dim)[] views)
    {
        var doc = NewDoc();
        double y = 10; int i = 0;
        foreach (var v in views)
        {
            double w = v.W / v.K, h = v.H / v.K;
            if (v.Dim) PartView(doc, v.K, v.W, v.H, 0, y, "ADV" + i);
            else { Rect(doc, 0, y, w, h); Hole(doc, w / 2, y + h / 2, Math.Min(v.W, v.H) / 10 / v.K); }
            y += h + 50; i++;
        }
        SheetWithTitleBlock(doc, 1);
        return Dwg(doc, dir, name);
    }

    static List<string> BuildCorpus(string dir, out string lockedDwg, out string lockedDxf)
    {
        var f = new List<string>();
        string Add(string p) { f.Add(p); return p; }
        // good and ordinary drawings (the control group)
        { var d = NewDoc(); PartView(d, 1, 120, 60); SheetWithTitleBlock(d, 1); Add(Dwg(d, dir, "a01-ok1")); }
        { var d = NewDoc(); PartView(d, 4, 200, 90); SheetWithTitleBlock(d, 1); Add(Dwg(d, dir, "a02-ok4")); }
        { var d = NewDoc(); Rect(d, 0, 0, 80, 40); Hole(d, 40, 20, 4); SheetWithTitleBlock(d, 1); Add(Dwg(d, dir, "a03-nodims-mm")); }
        { var d = NewDoc("Unitless"); Rect(d, 0, 0, 80, 40); Hole(d, 40, 20, 4); SheetWithTitleBlock(d, 1); Add(Dwg(d, dir, "a04-nodims-unitless")); }
        { var d = NewDoc("Inches"); PartView(d, 1, 12, 6); SheetWithTitleBlock(d, 1); Add(Dwg(d, dir, "a05-inches-dims")); }
        { var d = NewDoc("Centimeters"); PartView(d, 1, 12, 6); SheetWithTitleBlock(d, 1); Add(Dwg(d, dir, "a06-cm-dims")); }
        {
            var d = NewDoc(); Rect(d, 0, 0, 60, 30); Hole(d, 30, 15, 3); SheetWithTitleBlock(d, 1);
            var three = Style(d, "T3", 3); var one = Style(d, "T1", 1);
            Linear(d, three, 0, 0, 60, 0); Linear(d, three, 60, 0, 60, 30, vertical: true); Linear(d, one, 0, 15, 30, 15); Linear(d, one, 15, 0, 15, 30, vertical: true);
            Add(Dwg(d, dir, "a07-conflict-3-1"));
        }
        { var d = NewDoc(); PartView(d, 1, 100, 50); SheetWithTitleBlock(d, 1, massNote: "Mass: 0.04 kg"); Add(Dwg(d, dir, "a08-mass-thin")); }
        { var d = NewDoc(); PartView(d, 1, 100, 50); SheetWithTitleBlock(d, 1, massNote: "Mass: 950 kg"); Add(Dwg(d, dir, "a09-mass-thick")); }
        { var d = NewDoc(); PartView(d, 5, 500, 250); SheetWithTitleBlock(d, 2, massNote: "Mass: 30 kg"); Add(Dwg(d, dir, "a10-big-sheet-x2")); }
        { var d = NewDoc(); Rect(d, 0, 0, 50, 25); Hole(d, 25, 12, 3); SheetWithTitleBlock(d, 1); var st = Style(d, "ONLYSTYLE", 4); Linear(d, st, 0, 0, 50, 0, text: "x"); Add(Dwg(d, dir, "a11-override-text")); }
        // several similar views
        Add(Stack(dir, "b01-stack2", (150, 50, 1, true), (150, 45, 1, true)));
        Add(Stack(dir, "b02-stack3-bare", (150, 50, 1, false), (150, 45, 1, false), (150, 40, 1, false)));
        Add(Stack(dir, "b03-stack5", (150, 50, 1, true), (150, 48, 1, true), (150, 46, 1, false), (150, 44, 1, true), (150, 42, 1, false)));
        Add(Stack(dir, "b04-stack-scales", (120, 40, 1, true), (240, 80, 2, true), (120, 38, 1, false)));
        // damaged and odd DWG
        string zero = Path.Combine(dir, "c01-zero.dwg"); File.WriteAllBytes(zero, Array.Empty<byte>()); Add(zero);
        string header = Path.Combine(dir, "c02-header-only.dwg"); File.WriteAllBytes(header, Encoding.ASCII.GetBytes("AC1032").Concat(new byte[300]).ToArray()); Add(header);
        byte[] good = File.ReadAllBytes(f[0]);
        foreach (int cut in new[] { 100, 1500, 3000, good.Length - 1 })
        {
            string p = Path.Combine(dir, $"c03-trunc{(cut == good.Length - 1 ? "last" : cut.ToString())}.dwg"); File.WriteAllBytes(p, good[..Math.Min(cut, good.Length)]); Add(p);
        }
        var rnd = new Random(2728); var noise = new byte[30000]; rnd.NextBytes(noise);
        string noisePath = Path.Combine(dir, "c04-noise.dwg"); File.WriteAllBytes(noisePath, noise); Add(noisePath);
        string flipped = Path.Combine(dir, "c05-flipped.dwg"); var fl = (byte[])good.Clone(); for (int i = 200; i < fl.Length; i += 97) fl[i] ^= 0x5A; File.WriteAllBytes(flipped, fl); Add(flipped);
        string upper = Path.Combine(dir, "c06-UPPER.DWG"); File.WriteAllBytes(upper, good); Add(upper);
        string dirDwg = Path.Combine(dir, "c07-folder.dwg"); Directory.CreateDirectory(dirDwg); Add(dirDwg);
        Add(Path.Combine(dir, "c08-missing.dwg"));
        string estName = Path.Combine(dir, "c09 Põhi ä ö ü.dwg"); File.WriteAllBytes(estName, good[..800]); Add(estName);
        { var d = NewDoc(); Add(Dwg(d, dir, "c10-empty-model")); }
        { var d = NewDoc(); PaperRect(d, 0, 0, 100, 50); Add(Dwg(d, dir, "c11-paper-only")); }
        { var d = NewDoc(); d.Entities.Add(new ACadSharp.Entities.TextEntity { Value = "only text", InsertPoint = P(0, 0), Height = 3 }); Add(Dwg(d, dir, "c12-text-only")); }
        { var d = NewDoc(); d.Entities.Add(new ACadSharp.Entities.Line { StartPoint = P(0, 0), EndPoint = P(50, 0) }); d.Entities.Add(new ACadSharp.Entities.Line { StartPoint = P(50, 0), EndPoint = P(50, 20) }); Add(Dwg(d, dir, "c13-open-lines")); }
        { var d = NewDoc(); Rect(d, 0, 0, 50, 50); Rect(d, 25, 25, 50, 50); Add(Dwg(d, dir, "c14-crossing")); }
        lockedDwg = Add(Dwg(DocOk(), dir, "c15-locked"));
        // DXF: the unit codes of $INSUNITS (0..21) and an unknown one
        for (int code = 0; code <= 21; code++) Add(Ascii(dir, $"d{code:00}-units", Square(0, 0, 100), code));
        Add(Ascii(dir, "d99-units-unknown", Square(0, 0, 100), 99));
        Add(Ascii(dir, "d98-no-header", Square(0, 0, 100), header: false));
        // DXF: layers
        Add(Ascii(dir, "e01-layers-est", Square(0, 0, 100, "LÕIKE") + Seg(0, 0, 100, 100, "Mõõdud") + Seg(0, 0, 50, 50, "Tekst") + Seg(5, 5, 6, 6, "Painutus")));
        Add(Ascii(dir, "e02-layers-frozen", Square(0, 0, 100, "CUT") + Seg(1, 1, 99, 99, "OFF") + Seg(2, 2, 98, 98, "FROZEN"), 4,
            Layer("OFF", -1) + Layer("FROZEN", 1) + Layer("CUT", 0)));
        Add(Ascii(dir, "e03-only-dim-layer", Square(0, 0, 100, "DIM")));
        Add(Ascii(dir, "e04-outer-on-dim-layer", Square(0, 0, 100, "MÕÕT") + Square(20, 20, 20, "CUT")));
        Add(Ascii(dir, "e05-unknown-layers", Square(0, 0, 100, "XYZ") + Seg(0, 0, 50, 50, "Q1")));
        // DXF: geometry problems
        Add(Ascii(dir, "f01-open", Seg(0, 0, 40, 0) + Seg(40, 0, 40, 20)));
        Add(Ascii(dir, "f02-gap", Seg(0, 0, 100, 0) + Seg(100, 0, 100, 100) + Seg(100, 100, 0, 100) + Seg(0, 100, 0, 0.3)));
        Add(Ascii(dir, "f03-cross", Square(0, 0, 100) + Square(60, 60, 100)));
        Add(Ascii(dir, "f04-double", Square(0, 0, 100) + Square(0, 0, 100)));
        Add(Ascii(dir, "f05-stub-and-branch", Square(0, 0, 100) + Seg(50, 0, 50, -0.05) + Seg(100, 50, 160, 50)));
        Add(Ascii(dir, "f06-many-outer", Square(0, 0, 100) + Square(200, 0, 100) + Square(400, 0, 100)));
        Add(Ascii(dir, "f07-islands", Square(0, 0, 100) + Square(10, 10, 80) + Square(20, 20, 60) + Square(30, 30, 40)));
        Add(Ascii(dir, "f08-tiny", Square(0, 0, 0.5)));
        Add(Ascii(dir, "f09-huge", Square(0, 0, 40000)));
        Add(Ascii(dir, "f10-paper", Square(0, 0, 100) + "0\nLINE\n8\n0\n67\n1\n10\n0\n20\n0\n11\n9\n21\n9\n"));
        Add(Ascii(dir, "f11-3d", Square(0, 0, 100) + "0\nLINE\n8\n0\n10\n0\n20\n0\n30\n5\n11\n10\n21\n10\n31\n9\n"));
        Add(Ascii(dir, "f12-unsupported", Square(0, 0, 100) + "0\n3DFACE\n8\n0\n10\n0\n20\n0\n30\n0\n11\n10\n21\n0\n31\n0\n12\n10\n22\n10\n32\n0\n13\n0\n23\n10\n33\n0\n"));
        Add(Ascii(dir, "f13-missing-block", Square(0, 0, 100) + "0\nINSERT\n8\n0\n2\nNO_SUCH\n10\n0\n20\n0\n"));
        Add(Ascii(dir, "f14-self-block", Square(0, 0, 100) + "0\nINSERT\n8\n0\n2\nLOOP\n10\n0\n20\n0\n", 4, "",
            "0\nBLOCK\n8\n0\n2\nLOOP\n70\n0\n10\n0\n20\n0\n0\nINSERT\n8\n0\n2\nLOOP\n10\n0\n20\n0\n0\nENDBLK\n"));
        Add(Ascii(dir, "f15-circle-arc", "0\nCIRCLE\n8\n0\n10\n0\n20\n0\n40\n30\n0\nARC\n8\n0\n10\n0\n20\n0\n40\n10\n50\n0\n51\n90\n"));
        Add(Ascii(dir, "f16-empty-entities", ""));
        // DXF: broken files
        string dz = Path.Combine(dir, "g01-zero.dxf"); File.WriteAllBytes(dz, Array.Empty<byte>()); Add(dz);
        string dbin = Path.Combine(dir, "g02-binary.dxf"); File.WriteAllBytes(dbin, Encoding.ASCII.GetBytes("AutoCAD Binary DXF\r\n").Concat(new byte[] { 0x1A, 0 }).Concat(new byte[500]).ToArray()); Add(dbin);
        string dcut = Path.Combine(dir, "g03-cut.dxf"); File.WriteAllText(dcut, "0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\n0\n20"); Add(dcut);
        string dtext = Path.Combine(dir, "g04-text.dxf"); File.WriteAllText(dtext, "this is\nnot a drawing\nat all\n"); Add(dtext);
        string dnoend = Path.Combine(dir, "g05-no-entities.dxf"); File.WriteAllText(dnoend, "0\nSECTION\n2\nHEADER\n0\nENDSEC\n0\nEOF\n"); Add(dnoend);
        string dbom = Path.Combine(dir, "g06-bom.dxf"); File.WriteAllBytes(dbom, new byte[] { 0xEF, 0xBB, 0xBF }.Concat(File.ReadAllBytes(Ascii(dir, "g06-src", Square(0, 0, 100)))).ToArray()); Add(dbom);
        lockedDxf = Add(Ascii(dir, "g07-locked", Square(0, 0, 100)));
        Add(Ascii(dir, "g08-bad-number", "0\nLINE\n8\n0\n10\nabc\n20\n0\n11\n50\n21\n50\n" + Square(0, 0, 100)));
        Add(Path.Combine(dir, "g09-missing.dxf"));
        Add(Ascii(dir, "g10-spline-nopoints", "0\nSPLINE\n8\n0\n70\n8\n71\n3\n72\n0\n73\n0\n74\n0\n" + Square(0, 0, 100)));
        Add(Ascii(dir, "g11-bad-int", "0\nLINE\n8\n0\n62\nxx\n10\n0\n20\n0\n11\n50\n21\n50\n" + Square(0, 0, 100)));
        Add(Ascii(dir, "g12-nan", "0\nLINE\n8\n0\n10\nNaN\n20\n0\n11\n50\n21\n50\n" + Square(0, 0, 100)));
        Add(Ascii(dir, "g13-minsert-huge", "0\nINSERT\n8\n0\n2\nB1\n10\n0\n20\n0\n70\n1000\n71\n1000\n44\n10\n45\n10\n" + Square(0, 0, 100), 4, "",
            "0\nBLOCK\n8\n0\n2\nB1\n70\n0\n10\n0\n20\n0\n" + Square(0, 0, 5) + "0\nENDBLK\n"));
        return f;

        static CadDocument DocOk() { var d = NewDoc(); PartView(d, 1, 100, 50); SheetWithTitleBlock(d, 1); return d; }
    }

    // ── helpers ──────────────────────────────────────────────────────────────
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
            Pump(run, TimeSpan.FromMinutes(6));
            return run;
        }
        finally { SynchronizationContext.SetSynchronizationContext(oldContext); }
    }

    static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Flags)!.GetValue(owner)!;
    static string Join(IEnumerable<string> items, string separator = " || ") => string.Join(separator, items);

    /// <summary>Calls a method that has an optional language parameter in the branch and none in 2.7.27 (the language is then the one of the settings).</summary>
    static object? CallAnyArity(Type type, string name, params object?[] required)
    {
        foreach (var m in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(m => m.Name == name))
        {
            var ps = m.GetParameters();
            if (ps.Length < required.Length) continue;
            if (ps.Skip(required.Length).Any(p => !p.IsOptional)) continue;
            var args = required.Concat(ps.Skip(required.Length).Select(_ => Type.Missing)).ToArray();
            return m.Invoke(null, args);
        }
        throw new MissingMethodException(type.Name + "." + name);
    }

    static string Describe(Exception ex)
        => (string)CallAnyArity(typeof(DrawingBatchPreparationWindow), "Describe", ex)!;

    /// <summary>The text of an exception the way the application shows it in the language of the interface (branch: through DwgTexts.ExceptionText by reflection; 2.7.27: the message).</summary>
    static string ShownException(Exception ex)
    {
        var texts = typeof(DrawingPreparationService).Assembly.GetType("FinestSteelCalculator.App.Wpf.Services.DwgTexts");
        var m = texts?.GetMethod("ExceptionText", BindingFlags.Public | BindingFlags.Static);
        return m != null ? (string)m.Invoke(null, new object?[] { ex, Lang })! : ex.Message;
    }

    static string DiagnosticShown(ImportDiagnostic d)
    {
        var m = typeof(ImportDiagnostic).GetMethod("Text", new[] { typeof(string) });
        return m != null ? (string)m.Invoke(d, new object?[] { Lang })! : d.Message;
    }

    static PreparedDrawing AnalyzeFile(string path, string work)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None)).GetAwaiter().GetResult();
    }

    // ── the snapshot ─────────────────────────────────────────────────────────
    static string Snapshot(SmokeContext ctx, string dir, string language)
    {
        Directory.CreateDirectory(dir);
        var snap = new StringBuilder();
        string Norm(string? text) => (text ?? "<null>").Replace(dir, "<dir>").Replace(Path.GetTempPath().TrimEnd('\\'), "<temp>").Replace("\r\n", "\\n").Replace("\n", "\\n");
        void Put(string key, string? value) => snap.Append(key).Append(" = ").Append(Norm(value)).Append('\n');
        void Section(string title) => snap.Append("## ").Append(title).Append('\n');
        string previous = SharedState.Settings.Language;
        SharedState.Settings.Language = language;
        try
        {
            var files = BuildCorpus(dir, out string lockedDwg, out string lockedDxf);
            Section("A: direct analysis of every file (what the cleaner would show for it)");
            DirectAnalysis(files, dir, lockedDwg, lockedDxf, Put);
            Section("B: the batch window over the whole corpus");
            Window(ctx, files, dir, lockedDwg, lockedDxf, Put);
            Section("H: the single-file cleaner over the corpus");
            SingleWindow(ctx, files, dir, lockedDwg, lockedDxf, Put);
            Section("D: scale decisions of random hint sets");
            ScaleFuzz(Put);
            Section("F: DXF import findings in the shown language");
            DxfFindings(files.Where(p => p.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase)).ToList(), Put);
        }
        finally { SharedState.Settings.Language = previous; }
        return snap.ToString();
    }

    static string Key(string path) => Path.GetFileNameWithoutExtension(path);

    static void DirectAnalysis(List<string> files, string dir, string lockedDwg, string lockedDxf, Action<string, string?> put)
    {
        int n = 0;
        foreach (string path in files)
        {
            FileStream? hold = null;
            if (path == lockedDwg || path == lockedDxf) hold = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            try
            {
                string key = "analyze." + Key(path);
                try
                {
                    var d = AnalyzeFile(path, Path.Combine(dir, "w" + (n++)));
                    var parts = new List<string> { $"contours={d.Contours.Count} selected={d.Contours.Count(c => c.Selected)} views={d.ViewCandidates.Count} choiceOpen={d.ViewChoiceOpen}" };
                    foreach (string statKey in new[] { "selection_note", "main_view_warning", "main_view_choice", "dimension_scale_message" })
                        if (d.Stats.TryGetValue(statKey, out var v) && v.ValueKind == JsonValueKind.String) parts.Add(statKey + ": " + v.GetString());
                    foreach (string statKey in new[] { "dimension_scale_warnings", "warnings" })
                        if (d.Stats.TryGetValue(statKey, out var w) && w.ValueKind == JsonValueKind.Array) parts.Add(statKey + ": " + Join(w.EnumerateArray().Select(x => x.GetString() ?? "")));
                    if (d.Scale != null) parts.Add($"decision: {d.Scale.State} | {d.Scale.Message}");
                    foreach (var v in d.ViewCandidates) parts.Add($"view{v.Index}: {v.SizeText} :: {v.SizeSentence}");
                    put(key, Join(parts));
                }
                catch (Exception ex)
                {
                    put(key, "REFUSED " + ex.GetType().Name + ": " + ShownException(ex) + " || described: " + Describe(ex));
                }
            }
            finally { hold?.Dispose(); }
        }
    }

    static void Window(SmokeContext ctx, List<string> files, string dir, string lockedDwg, string lockedDxf, Action<string, string?> put)
    {
        var window = new DrawingBatchPreparationWindow(files);
        ctx.Exercise(window);
        var rows = Field<System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>>(window, "rows");
        var status = Field<TextBlock>(window, "status");
        string DumpRow(BatchDrawingRow r)
        {
            var parts = new List<string> { $"{r.Level}", r.Status, "D: " + r.Detail, $"size={r.SizeText} scale={r.ScaleText} real={r.RealWidthText} src={r.SourceWidthText} words={r.ScaleWords}" };
            if (r.NeedsViewChoice) parts.Add("summary=" + r.ViewChoiceSummary);
            return Join(parts);
        }

        FileStream hold1 = new(lockedDwg, FileMode.Open, FileAccess.ReadWrite, FileShare.None), hold2 = new(lockedDxf, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        try { RunOnWindowThread(window, "Analyze"); }
        finally { hold1.Dispose(); hold2.Dispose(); }
        put("window.status.afterrun", status.Text);
        foreach (var r in rows) put("row." + Key(r.FilePath), DumpRow(r));

        var setReviewedAll = typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", Flags)!;
        setReviewedAll.Invoke(window, new object[] { true });
        put("window.tickall", status.Text);
        setReviewedAll.Invoke(window, new object[] { false });
        put("window.untick", status.Text);

        // F: the operator edits scale and width of rows
        var byName = rows.ToDictionary(r => Key(r.FilePath));
        string Edit(Action action)
        {
            try { action(); return "<ok>"; } catch (Exception ex) { return "REFUSED " + ex.GetType().Name + ": " + ShownException(ex); }
        }
        foreach (string name in new[] { "a01-ok1", "a03-nodims-mm", "a07-conflict-3-1", "a09-mass-thick", "d01-units", "b01-stack2" })
        {
            var row = byName[name];
            put($"edit.{name}.scale2", Edit(() => row.ScaleText = "2") + " | " + DumpRow(row));
            put($"edit.{name}.scale-comma", Edit(() => row.ScaleText = "2,5") + " | " + DumpRow(row));
            put($"edit.{name}.scale-bad", Edit(() => row.ScaleText = "two") + " | " + DumpRow(row));
            put($"edit.{name}.scale-neg", Edit(() => row.ScaleText = "-1") + " | " + DumpRow(row));
            put($"edit.{name}.width-bad", Edit(() => row.RealWidthText = "1e") + " | " + DumpRow(row));
            put($"edit.{name}.width250", Edit(() => row.RealWidthText = "250") + " | " + DumpRow(row));
            put($"edit.{name}.cleared", Edit(() => { row.ScaleText = ""; }) + " | " + DumpRow(row));
            put($"edit.{name}.cleared-both", Edit(() => { row.RealWidthText = ""; }) + " | " + DumpRow(row));
            put($"edit.{name}.tick", Edit(() => row.Reviewed = true) + " | " + DumpRow(row));
        }
        // E: the view choice, every candidate of every multi-view row
        foreach (string name in new[] { "b01-stack2", "b02-stack3-bare", "b03-stack5", "b04-stack-scales" })
        {
            var row = byName[name];
            int count = row.Drawing?.ViewCandidates.Count ?? 0;
            put($"views.{name}.count", count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < count; i++)
            {
                window.ApplyViewChoice(row, i);
                put($"views.{name}.choose{i}", status.Text + " | " + DumpRow(row) + " | stats: " + Join(new[] { "main_view_choice", "selection_note", "main_view_warning" }
                    .Select(k => row.Drawing!.Stats.TryGetValue(k, out var v) ? k + "=" + v.GetString() : k + "=<none>")));
            }
            window.ApplyViewChoice(row, count + 3);
            put($"views.{name}.out-of-range", status.Text);
            window.ApplyViewChoice(row, -1);
            put($"views.{name}.negative", status.Text);
        }
        // G: the operations of the window with nothing / the wrong thing selected
        var confirmed = typeof(DrawingBatchPreparationWindow).GetMethod("ConfirmedParts", Flags)!;
        foreach (var r in rows) r.Reviewed = false;
        string Throws(Action a) { try { a(); return "<no exception>"; } catch (TargetInvocationException t) { return ShownException(t.InnerException!); } catch (Exception ex) { return ShownException(ex); } }
        put("window.confirm.none", Throws(() => confirmed.Invoke(window, null)));
        foreach (string name in new[] { "c14-crossing", "a04-nodims-unitless", "d00-units", "f08-tiny" })
        {
            if (!byName.TryGetValue(name, out var row)) continue;
            foreach (var r in rows) r.Reviewed = false;
            row.Reviewed = true;
            put($"window.confirm.{name}", Throws(() => confirmed.Invoke(window, null)) + " | reviewed=" + row.Reviewed);
        }
        foreach (var r in rows) r.Reviewed = false;
        table(window).SelectedItem = null;
        typeof(DrawingBatchPreparationWindow).GetMethod("Review", Flags)!.Invoke(window, null);
        put("window.review.nothing", status.Text);
        typeof(DrawingBatchPreparationWindow).GetMethod("PickView", Flags)!.Invoke(window, new object?[] { null });
        put("window.pick.nothing", status.Text);
        table(window).SelectedItem = byName["a01-ok1"];
        typeof(DrawingBatchPreparationWindow).GetMethod("PickView", Flags)!.Invoke(window, new object?[] { null });
        put("window.pick.single-view", status.Text);
        var guarded = typeof(DrawingBatchPreparationWindow).GetMethod("Guarded", Flags)!;
        Pump((Task)guarded.Invoke(window, new object[] { "Puhasta kõik", (Func<Task>)(() => throw new IOException("disk gone")) })!, TimeSpan.FromSeconds(10));
        put("window.guarded.io", status.Text);
        Pump((Task)guarded.Invoke(window, new object[] { "Lisa CAD", (Func<Task>)(() => throw new InvalidOperationException("English text of a .NET exception")) })!, TimeSpan.FromSeconds(10));
        put("window.guarded.invalidoperation", status.Text);
        window.Close();

        static DataGrid table(object w) => Field<DataGrid>(w, "table");
    }

    /// <summary>The single-file cleaner (DrawingPreparationWindow): analysis, the operator's edits of width and scale, MakeParts refusals, errors of the inputs.
    /// Only private fields and methods that 2.7.27 has too (found by name), so this runs on the old code for the golden.</summary>
    static void SingleWindow(SmokeContext ctx, List<string> files, string dir, string lockedDwg, string lockedDxf, Action<string, string?> put)
    {
        var byName = files.ToDictionary(Key);
        string[] pick =
        {
            "a01-ok1", "a02-ok4", "a03-nodims-mm", "a04-nodims-unitless", "a05-inches-dims", "a06-cm-dims", "a07-conflict-3-1", "a08-mass-thin", "a09-mass-thick", "a10-big-sheet-x2", "a11-override-text",
            "b01-stack2", "b02-stack3-bare", "b03-stack5", "b04-stack-scales", "c01-zero", "c02-header-only", "c03-trunc1500", "c03-trunc3000", "c04-noise", "c05-flipped", "c07-folder", "c08-missing",
            "c10-empty-model", "c11-paper-only", "c12-text-only", "c13-open-lines", "c14-crossing", "c15-locked", "d00-units", "d01-units", "d04-units", "d05-units", "d14-units", "d99-units-unknown",
            "e01-layers-est", "e02-layers-frozen", "e03-only-dim-layer", "e04-outer-on-dim-layer", "e05-unknown-layers", "f01-open", "f02-gap", "f03-cross", "f04-double", "f05-stub-and-branch",
            "f06-many-outer", "f07-islands", "f08-tiny", "f09-huge", "f10-paper", "f11-3d", "f12-unsupported", "f13-missing-block", "f14-self-block", "g01-zero", "g02-binary", "g03-cut", "g04-text",
            "g05-no-entities", "g07-locked", "g08-bad-number", "g09-missing", "g10-spline-nopoints", "g13-minsert-huge"
        };
        string Txt(object window, string field) => Field<TextBlock>(window, field).Text;
        // what the Loaded handler of the application does in the English interface: the static texts of the window are translated before anything is analysed
        void Open(DrawingPreparationWindow window)
        {
            // This verifier calls Analyze directly. Supply its own temporary destination before Show/Loaded,
            // so the new user-start folder picker cannot block a headless language test. Reflection keeps
            // the same verifier compatible with the pre-folder-picker baseline.
            var destination = window.GetType().GetField("outputFolder", Flags)?.GetValue(window);
            destination?.GetType().GetProperty("SelectedFolder")?.SetValue(destination, dir);
            ctx.Exercise(window);
            if (Lang == "en") { window.Show(); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); UiLanguage.Apply(window, "en"); }
        }
        string Throws(Func<object?> a) { try { a(); return "<no exception>"; } catch (TargetInvocationException t) { return t.InnerException!.GetType().Name + ": " + ShownException(t.InnerException!); } catch (Exception ex) { return ex.GetType().Name + ": " + ShownException(ex); } }
        void Show(object window, string key)
        {
            var list = Field<StackPanel>(window, "list");
            put(key + ".status", Txt(window, "status"));
            put(key + ".size", Txt(window, "size"));
            put(key + ".scaleinfo", Txt(window, "scaleInfo"));
            put(key + ".fields", $"width={Field<TextBox>(window, "width").Text} scale={Field<TextBox>(window, "scale").Text} confirmed=\"{Field<CheckBox>(window, "confirmed").Content}\"");
            put(key + ".contours", Join(list.Children.OfType<CheckBox>().Select(c => $"{c.Content} | {c.ToolTip}"), " ;; "));
            put(key + ".viewnotice", Txt(window, "viewNotice") + " | " + Field<TextBlock>(window, "viewTitle").Text + " | partial=\"" + Txt(window, "partialView").Substring(0, Math.Min(40, Txt(window, "partialView").Length)) + "\"");
        }
        int n = 0;
        foreach (string name in pick)
        {
            if (!byName.TryGetValue(name, out string? path)) continue;
            FileStream? hold = null;
            if (path == lockedDwg || path == lockedDxf) hold = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            try
            {
                var w = new DrawingPreparationWindow(path);
                Open(w);
                RunOnWindowThread(w, "Analyze", false);
                string k = "single." + name;
                Show(w, k);
                var width = Field<TextBox>(w, "width"); var scale = Field<TextBox>(w, "scale"); var confirmed = Field<CheckBox>(w, "confirmed");
                foreach (string typed in new[] { "250", "12,5", "abc", "-3", "" })
                { width.Text = typed; put($"{k}.width[{typed}]", Txt(w, "scaleInfo") + " || " + Txt(w, "size") + " || scale=" + scale.Text); }
                foreach (string typed in new[] { "2", "0,5", "x", "0" })
                { scale.Text = typed; put($"{k}.scale[{typed}]", Txt(w, "scaleInfo") + " || " + Txt(w, "size") + " || width=" + width.Text); }
                var make = typeof(DrawingPreparationWindow).GetMethod("MakeParts", Flags)!;
                confirmed.IsChecked = false;
                put(k + ".make.unconfirmed", Throws(() => make.Invoke(w, null)));
                confirmed.IsChecked = true;
                width.Text = "100";
                put(k + ".make.confirmed100", Throws(() => make.Invoke(w, null)));
                width.Text = "nonsense";
                put(k + ".make.badwidth", Throws(() => make.Invoke(w, null)));
                w.Close();
                n++;
            }
            finally { hold?.Dispose(); }
        }
        // the inputs of the window itself
        var good = byName["a01-ok1"];
        var empty = new DrawingPreparationWindow(); Open(empty);
        RunOnWindowThread(empty, "Analyze", false); put("single.input.nofile", Txt(empty, "status"));
        Field<TextBox>(empty, "file").Text = good;
        foreach (var (field, value) in new[] { ("threshold", "999"), ("threshold", "0"), ("threshold", "x"), ("threshold", "160"), ("crop", "a;b;c;d"), ("crop", "10;10;5;5"), ("crop", "0;0;100;100"), ("page", "x"), ("page", "1"), ("join", "1e"), ("join", "0.1") })
        {
            Field<TextBox>(empty, field).Text = value;
            RunOnWindowThread(empty, "Analyze", false);
            put($"single.input.{field}[{value}]", Txt(empty, "status"));
        }
        RunOnWindowThread(empty, "Analyze", true); put("single.input.estimate-dwg", Txt(empty, "status"));
        Field<TextBox>(empty, "file").Text = byName["f01-open"];
        RunOnWindowThread(empty, "Analyze", true); put("single.input.estimate-dxf", Txt(empty, "status"));
        empty.Close();
    }

    /// <summary>Random hint sets with a fixed seed: every branch of the scale decision should be hit by some of them.</summary>
    static void ScaleFuzz(Action<string, string?> put)
    {
        var rnd = new Random(27280);
        double[] ratios = { 1, 2, 2.5, 4, 5, 6, 10, 0.5, 1.07 };
        int[] units = { 4, 4, 4, 0, 1, 5, 6 };
        double?[] masses = { null, null, 0.001, 0.3, 6.2, 90, 900 };
        (double, double)?[] sheets = { null, null, (420, 297), (840, 594), (1260, 891), (297, 210) };
        for (int i = 0; i < 300; i++)
        {
            var hints = new DrawingHints { Source = "dwg" };
            int count = rnd.Next(0, 7);
            double main = ratios[rnd.Next(ratios.Length)];
            for (int d = 0; d < count; d++)
            {
                double ratio = rnd.Next(10) < 7 ? main : ratios[rnd.Next(ratios.Length)];
                double geometry = 10 + rnd.Next(1, 150);
                double shown = rnd.Next(12) == 0 ? double.NaN : geometry * ratio;
                double lfac = rnd.Next(3) == 0 ? double.NaN : rnd.Next(4) == 0 ? ratios[rnd.Next(ratios.Length)] : ratio;
                double x = rnd.Next(15) == 0 ? 5000 : 10 + d * 12;
                hints.Dimensions.Add(new DimensionEvidence("linear", shown, geometry, lfac, x, 10, x + geometry, 10, rnd.Next(8) == 0));
            }
            hints.DimensionCount = count + rnd.Next(0, 3);
            hints.MassKg = masses[rnd.Next(masses.Length)];
            hints.StylesReadable = rnd.Next(6) != 0;
            hints.MetricUnits = rnd.Next(3) switch { 0 => null, 1 => true, _ => false };
            int insUnits = units[rnd.Next(units.Length)];
            double w = 20 + rnd.Next(1, 400), h = 10 + rnd.Next(1, 200);
            var sheet = sheets[rnd.Next(sheets.Length)];
            var decision = DwgScaleDecision.Evaluate(hints, new DwgScaleDecision.Box(0, 0, w, h), rnd.Next(5) == 0 ? 0 : w * h * 0.6, insUnits, sheet);
            put($"fuzz.{i:000}", $"{decision.State} | scale={decision.Scale?.ToString("0.####", CultureInfo.InvariantCulture)} | {decision.Message} | W: {Join(decision.Warnings)} | N: {Join(decision.Notes)}");
        }
    }

    static void DxfFindings(List<string> dxfFiles, Action<string, string?> put)
    {
        foreach (string path in dxfFiles)
        {
            try
            {
                var result = DxfImportService.Parse(path, null);
                put("dxf." + Key(path), $"blocked={result.IsBlocked} | " + Join(result.Diagnostics.Select(d => $"{d.Severity}/{d.Code}: {DiagnosticShown(d)}")));
            }
            catch (Exception ex) { put("dxf." + Key(path), "REFUSED " + ex.GetType().Name + ": " + ShownException(ex)); }
            try
            {
                var scale = DxfDimensionScaleService.Analyze(path);
                var m = typeof(DxfDimensionScale).GetMethod("Text", new[] { typeof(string) });
                put("dxfscale." + Key(path), m != null ? (string)m.Invoke(scale, new object?[] { Lang })! : scale.Message);
            }
            catch (Exception ex) { put("dxfscale." + Key(path), "REFUSED " + ex.GetType().Name + ": " + ShownException(ex)); }
        }
    }

    // ── English search ───────────────────────────────────────────────────────
    static readonly Regex EstonianLetters = new("[õäöüÕÄÖÜšž]", RegexOptions.CultureInvariant);
    static readonly Regex Word = new(@"[A-Za-zÕÄÖÜõäöüŠšŽž]{3,}", RegexOptions.CultureInvariant);

    static IEnumerable<(string Key, string Value)> Lines(string snapshot)
    {
        foreach (string line in snapshot.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal)) continue;
            int at = line.IndexOf(" = ", StringComparison.Ordinal);
            yield return at < 0 ? (line, "") : (line[..at], line[(at + 3)..]);
        }
    }

    static void EnglishChecks(Action<bool, string> check, string et, string en)
    {
        var etLines = Lines(et).ToDictionary(l => l.Key, l => l.Value);
        var enLines = Lines(en).ToList();
        check(enLines.Count == etLines.Count && enLines.All(l => etLines.ContainsKey(l.Key)), $"ADV2: the English run has the same {etLines.Count} keys as the Estonian run");

        // 1) an Estonian letter in an English text (file names of the corpus are written without them, except the one that is meant to keep its letters)
        var letters = new List<string>();
        foreach (var (key, value) in enLines)
        {
            string clean = value.Replace("c09 Põhi ä ö ü", "<est-name>").Replace("LÕIKE", "<layer>").Replace("Mõõdud", "<layer>").Replace("MÕÕT", "<layer>");
            var m = EstonianLetters.Match(clean);
            if (m.Success) letters.Add($"{key}: \"{m.Value}\" in …{Context(clean, m.Index)}…");
        }
        check(letters.Count == 0, "ADV3: no English text has an Estonian letter" + (letters.Count > 0 ? " – " + string.Join(" || ", letters.Take(8)) + (letters.Count > 8 ? $" … ({letters.Count})" : "") : ""));

        // 2) a word that an English text shares with the Estonian text of the same key and that is not language neutral = an Estonian leftover
        var neutral = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "dwg", "dxf", "mm", "kg", "dimlfac", "insunits", "python", "worker", "log", "app", "cmd", "setup", "import", "text", "mtext", "line", "arc", "circle", "insert", "block", "polyline",
            "lwpolyline", "spline", "dimension", "layer", "layers", "cut", "off", "frozen", "xyz", "dim", "hidden", "tools", "none", "ascii", "cad", "pdf", "svg", "netdxf", "entities", "section",
            "autocad", "binary", "mass", "view", "scale", "mtext", "attrib", "seqend", "face", "net", "system", "exception", "argument", "invalid", "data", "the", "and",
            "mpart", "ok", "warn", "error", "choose", "attention", "check", "info", "blocking", "warning", "true", "false", "null", "missing", "loop", "hatch", "solid", "ellipse", "point", "viewport", "leader", "image", "wipeout",
            "minsert", "pedit", "fit", "ray", "xline", "mline", "region", "body", "tolerance", "table", "ole", "proxy", "shape", "trace", "attdef", "unnamed", "xxx", "stack", "flipped", "noise", "upper", "header",
            "only", "units", "unknown", "assumed", "conflict", "open", "gap", "cross", "double", "stub", "branch", "many", "outer", "islands", "tiny", "huge", "paper", "unsupported", "self", "empty", "zero", "cut",
            "locked", "good", "crossing", "lines", "text", "model", "thin", "thick", "big", "sheet", "override", "bare", "scales", "nodims", "dims", "inches", "est", "name", "layers", "folder", "trunc", "bom", "src"
        };
        // words that the snapshot itself writes (the names of its fields and of the exceptions), English words of the CAD library and names of layers / files of the corpus
        neutral.UnionWith(new[]
        {
            "analyze", "contours", "selected", "views", "choiceopen", "decision", "described", "dir", "blocked", "summary", "stats", "reviewed", "size", "real", "src", "words", "selection", "refused",
            "window", "edit", "status", "ticked", "guarded", "fuzz", "single", "count", "range", "negative", "nothing", "confirm", "tickall", "untick", "afterrun", "choice", "acadsharp", "nacadsharp",
            "cellstyle", "tablestyle", "textstyle", "tables", "handle", "reference", "name", "found", "for", "with", "not", "note", "objects", "message", "parameter", "index", "main", "closed",
            "contour", "could", "dam", "disk", "gone", "file", "find", "false", "true", "ndxf", "stack", "stubs", "taken", "bare", "bad", "nodims", "nopoints", "number", "outer", "removed", "scales",
            "self", "space", "trunc", "two", "unitless", "unusual", "version", "zero", "huge", "flipped", "folder", "header", "noise", "nan", "empty", "entities", "block", "lines", "locked", "missing",
            "paper", "model", "text", "this", "units", "only", "open", "info", "log", "app", "check", "conflict", "unknown", "assumed", "blocking", "warning", "dimension", "cross", "crossing", "cut",
            "layer", "gap", "binary", "autocad", "dwg", "minsert", "spline", "python", "english", "warnings", "invalidoperation",
            // layer and file names of the corpus that carry Estonian letters on purpose
            "mõõdud", "painutus", "tekst", "põhi", "mõõt", "lõike",
            // words that the snapshot of the single-file cleaner writes itself
            "width", "scale", "confirmed", "partial"
        });
        var shared = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in enLines)
        {
            if (!etLines.TryGetValue(key, out var etValue)) continue;
            var etWords = new HashSet<string>(Word.Matches(etValue).Select(m => m.Value), StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Word.Matches(value))
            {
                string w = m.Value;
                if (w.All(char.IsUpper) || w.EndsWith("Exception", StringComparison.Ordinal)) continue;           // diagnostic codes and exception type names
                if (neutral.Contains(w) || !etWords.Contains(w)) continue;
                // a name made by the corpus (file name part of the key) or a word of the key itself is not text
                if (key.Contains(w, StringComparison.OrdinalIgnoreCase)) continue;
                if (!shared.TryGetValue(w, out var where)) shared[w] = where = new List<string>();
                if (where.Count < 3) where.Add(key);
            }
        }
        string missingDxfRow = enLines.FirstOrDefault(l => l.Key == "row.g09-missing").Value ?? "";
        check(missingDxfRow.Length > 0 && !missingDxfRow.Contains("faili ei leitud"), "ADV6: a DXF that has vanished before the analysis is refused in English in the row of the cleaner (" + (missingDxfRow.Length > 100 ? missingDxfRow[..100] : missingDxfRow) + "…)");
        check(shared.Count == 0, "ADV4: no word is shared by the English and the Estonian text of the same line other than language neutral ones" + (shared.Count > 0
            ? " – " + string.Join(" || ", shared.Take(25).Select(kv => $"\"{kv.Key}\" in {string.Join(",", kv.Value)}")) + (shared.Count > 25 ? $" … ({shared.Count} words)" : "") : ""));
    }

    static string Context(string text, int index) => text.Substring(Math.Max(0, index - 30), Math.Min(text.Length - Math.Max(0, index - 30), 70));
}
