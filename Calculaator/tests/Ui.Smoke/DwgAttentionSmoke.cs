using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using ACadSharp;
using ACadSharp.Entities;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using static DwgScaleFixtures;

/// <summary>
/// 2.7.31 (Jüri 21.10, vastused 15–18): the orange rows of the batch cleaner. Yellow disappears on the screen, so one clearly visible warning colour (orange, symbol "!") marks
/// what the program went on with although it may not be right: a unitless drawing without dimensions (mm proposed, the operator confirms or changes the unit), 3D or region objects left
/// out (until 2.7.30 the file was refused), a DWG without a paper frame (was green) and proxy objects or tables skipped (was green with a warning). Green means no problem was found.
/// An orange row is never ticked by "Märgi kõik kasutatavad"; blue and red keep their colour. Synthetic drawings only.
/// </summary>
sealed class DwgAttentionSmoke : ISmokeSection
{
    public string Title => "DWG cleaner 2731: orange rows (unit proposed, 3D objects, no frame, skipped objects), unit column, \"tick all\"";

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Regex EstonianLetters = new("[õäöüÕÄÖÜšž]", RegexOptions.Compiled);

    static PreparedDrawing Analyze(string path, string work, string? language = null)
    {
        var request = new Dictionary<string, object> { ["input"] = path, ["layers"] = "", ["join_tolerance"] = .1, ["tolerance"] = .05 };
        return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, work, CancellationToken.None, language)).GetAwaiter().GetResult();
    }

    static CadDocument Build(Action<CadDocument> build, string insUnits = "Millimeters")
    {
        var doc = NewDoc(insUnits);
        build(doc);
        return doc;
    }

    static bool Near(double a, double b, double tolerance = .01) => Math.Abs(a - b) <= tolerance;

    static BatchDrawingRow Row(string name, PreparedDrawing drawing) { var row = new BatchDrawingRow { FilePath = name }; row.Apply(drawing); return row; }

    static string TickAll(params BatchDrawingRow[] rows)
    {
        var window = new DrawingBatchPreparationWindow();
        var list = (ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows", Flags)!.GetValue(window)!;
        foreach (var row in rows) list.Add(row);
        typeof(DrawingBatchPreparationWindow).GetMethod("SetReviewedAll", Flags)!.Invoke(window, new object[] { true });
        string text = ((TextBlock)typeof(DrawingBatchPreparationWindow).GetField("status", Flags)!.GetValue(window)!).Text;
        window.Close();
        return text;
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string dir = Path.Combine(Path.GetTempPath(), $"fscc-dwg2731-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var oldHook = DwgConversionService.AfterReadHook; var oldChild = DwgConversionService.ChildExecutable;
        var oldLanguage = SharedState.Settings?.Language ?? "et";
        try
        {
            DwgConversionService.ChildExecutable = null;       // in-process: the hook below lives in this process
            Colours(check);
            Unit(check, dir);
            Geometry(check, dir);
        }
        finally
        {
            DwgConversionService.AfterReadHook = oldHook; DwgConversionService.ChildExecutable = oldChild;
            if (SharedState.Settings != null) SharedState.Settings.Language = oldLanguage;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>One orange of its own in both themes, clearly apart from the yellow of a "check" row; the symbol and the header tooltip say it.</summary>
    static void Colours(Action<bool, string> check)
    {
        foreach (string theme in new[] { "Light", "Dark" })
        {
            var palette = new System.Windows.ResourceDictionary { Source = new Uri($"pack://application:,,,/Calculaator;component/Themes/Theme.Palette.{theme}.xaml") };
            Color C(string key) => ((SolidColorBrush)palette[key]).Color;
            Color bg = C("Theme.Named.AttentionBgBrush"), fg = C("Theme.Named.AttentionBrush"), warnBg = C("Theme.Named.WarningBgBrush");
            double Lum(Color c) { double L(byte v) { double s = v / 255.0; return s <= .03928 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); } return .2126 * L(c.R) + .7152 * L(c.G) + .0722 * L(c.B); }
            double contrast = (Math.Max(Lum(bg), Lum(fg)) + .05) / (Math.Min(Lum(bg), Lum(fg)) + .05);
            int distance = Math.Abs(bg.R - warnBg.R) + Math.Abs(bg.G - warnBg.G) + Math.Abs(bg.B - warnBg.B);
            check(contrast >= 4.5 && distance >= 60 && bg.R > bg.B && fg != C("Theme.Named.WarningBrush"),
                $"Colours [{theme}]: the orange of an attention row has its own brushes (text on background contrast {contrast:0.0} ≥ 4.5, {distance} apart from the yellow background)");
        }
        var row = new BatchDrawingRow { Level = BatchRowLevel.Attention };
        check(row.LevelSymbol == "!", "Colours: an orange row has the symbol \"!\" (not the ⚠ of a yellow one)");
    }

    /// <summary>15: a unitless drawing without dimensions - mm proposed, orange, the operator confirms (tick) or changes the unit (column); a size that cannot be millimetres stays red.</summary>
    static void Unit(Action<bool, string> check, string dir)
    {
        string path = Write(Build(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); SheetWithTitleBlock(d, 1); }, "Unitless"), Path.Combine(dir, "u-unitless.dwg"));
        var row = Row("u.dwg", Analyze(path, Path.Combine(dir, "w-u")));
        check(row.Level == BatchRowLevel.Attention && row.UnitProposed && row.UnitSelectable && row.UnitText == "mm" && Near(row.RealWidth, 100) && row.Status.StartsWith("KONTROLLI ÜHIKUT") && row.Status.Contains("ÜHIK PAKUTUD mm"),
            $"15: a unitless DWG without dimensions is orange, mm is proposed (real width 100, unit column \"{row.UnitText}\"): {row.Status}");
        string tick = TickAll(row);
        check(!row.Reviewed && tick.Contains("oranžid"), "15: \"tick all\" leaves the row with the proposed unit for the operator and says so (" + tick + ")");
        row.Reviewed = true;
        check(row.Reviewed, "15: the operator can confirm the proposed mm by ticking the row");

        row.UnitText = "cm";
        check(Near(row.RealWidth, 1000) && Near(row.Scale, 10) && row.UnitText == "cm" && !row.UnitProposed && !row.Reviewed && row.Level == BatchRowLevel.Ok,
            $"15: choosing cm sets ×10 (real width {row.RealWidth}), is the operator's decision, clears the tick and turns the row green ({row.Level})");
        row.UnitText = "in";
        check(Near(row.RealWidth, 2540) && row.UnitText == "in", $"15: choosing in sets ×25.4 (real width {row.RealWidth})");
        row.UnitText = "mm";
        check(Near(row.RealWidth, 100) && row.Level == BatchRowLevel.Ok, "15: and back to mm, ×1");
        string again = TickAll(row);
        check(row.Reviewed, "15: after the operator's unit \"tick all\" ticks the row (" + again + ")");

        var known = Row("k.dwg", Analyze(Write(Build(d => { PartView(d, 1, 100, 50); SheetWithTitleBlock(d, 1); }), Path.Combine(dir, "u-known.dwg")), Path.Combine(dir, "w-k")));
        known.UnitText = "cm";
        check(!known.UnitSelectable && known.UnitText == "" && Near(known.RealWidth, 100) && known.Level == BatchRowLevel.Ok,
            $"15: a millimetre DWG with dimensions has no unit to choose and stays green ({known.Level}, unit \"{known.UnitText}\")");

        var tiny = Row("t.dwg", Analyze(Write(Build(d => { Rect(d, 0, 0, 4, 2); Hole(d, 2, 1, .5); }, "Unitless"), Path.Combine(dir, "u-tiny.dwg")), Path.Combine(dir, "w-t")));
        check(tiny.Level == BatchRowLevel.Error && !tiny.UnitProposed && tiny.ScaleBlocked, $"15: a unitless drawing whose size cannot be millimetres stays red ({tiny.Level})");

        if (SharedState.Settings != null)
        {
            SharedState.Settings.Language = "en";
            try
            {
                var en = BatchDrawingRow.Compute(Analyze(path, Path.Combine(dir, "w-u-en"), "en"), "en");
                check(en.Level == BatchRowLevel.Attention && en.Status.StartsWith("CHECK THE UNIT") && en.Status.Contains("UNIT PROPOSED mm") && !EstonianLetters.IsMatch(en.Status.Replace("×", "")),
                    "15: in English (" + en.Status + ")");
                var enRow = Row("u.dwg", Analyze(path, Path.Combine(dir, "w-u-en2"), "en"));
                check(TickAll(enRow).Contains("are orange"), "15: the \"tick all\" sentence in English");
            }
            finally { SharedState.Settings.Language = "et"; }
        }
    }

    /// <summary>16–18: 3D objects left out, no frame, skipped proxy objects - orange, never green; the operator's scale does not settle them, the single cleaner's confirmation does.</summary>
    static void Geometry(Action<bool, string> check, string dir)
    {
        string framed = Write(Build(d => { PartView(d, 1, 100, 50); SheetWithTitleBlock(d, 1); }), Path.Combine(dir, "g-framed.dwg"));
        var green = Row("g.dwg", Analyze(framed, Path.Combine(dir, "w-g")));
        check(green.Level == BatchRowLevel.Ok && !green.GeometryAttention && !green.Status.Contains("KONTROLLI"), $"green: a framed DWG with dimensions and nothing skipped stays green ({green.Level})");

        // 18: proxy objects skipped - was green with a warning
        DwgConversionService.AfterReadHook = doc => { doc.Entities.Add(new ProxyEntity()); doc.Entities.Add(new ProxyEntity()); };
        var proxy = Row("p.dwg", Analyze(framed, Path.Combine(dir, "w-p")));
        check(proxy.Level == BatchRowLevel.Attention && proxy.GeometryAttention && proxy.Status.StartsWith("KONTROLLI: 2 proxy-objekti või tabelit jäeti vahele"),
            $"18: skipped proxy objects make the row orange, not green ({proxy.Level}: {proxy.Status})");

        // 16: a region / 3D solid - was refused
        DwgConversionService.AfterReadHook = doc => { doc.Entities.Add(new Solid3D()); doc.Entities.Add(new Region()); };
        PreparedDrawing? solidDrawing = null; Exception? refused = null;
        try { solidDrawing = Analyze(framed, Path.Combine(dir, "w-s")); } catch (Exception ex) { refused = ex.GetBaseException(); }
        var solid = solidDrawing == null ? null : Row("s.dwg", solidDrawing);
        check(solid != null && solid.Level == BatchRowLevel.Attention && solid.Status.StartsWith("KONTROLLI: joonisel on 3D-objekte, need jäeti välja (2)") && Near(solid.RealWidth, 100),
            $"16: a DWG with a 3D solid and a region is not refused: the 2D part (100) is taken and the row is orange ({refused?.Message ?? solid?.Status})");
        DwgConversionService.AfterReadHook = null;

        // 17: no frame - was green
        // 2.7.34 (Jüri 26.12.2026): a frameless DWG that holds nothing but the part is green (below); the frame matters when something was left aside -
        // here a loose line beside the part, which may be a leader or an unclosed contour
        string frameless = Write(Build(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); d.Entities.Add(new ACadSharp.Entities.Line { StartPoint = P(150, 0), EndPoint = P(190, 30) }); }), Path.Combine(dir, "g-frameless.dwg"));
        var open = Row("f.dwg", Analyze(frameless, Path.Combine(dir, "w-f")));
        string plainFile = Write(Build(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); }), Path.Combine(dir, "g-plain.dwg"));
        var plain = Row("plain.dwg", Analyze(plainFile, Path.Combine(dir, "w-plain")));
        check(plain.Level == BatchRowLevel.Ok && !plain.GeometryAttention && !plain.NeedsLook && !plain.Status.Contains("KONTROLLI") && Near(plain.RealWidth, 100),
            $"2.7.34: a frameless DWG that holds nothing but the part (all contours selected, nothing left aside) is green and needs no look ({plain.Level}: {plain.Status})");
        string plainTick = TickAll(plain);
        check(plain.Reviewed, "2.7.34: \"tick all\" ticks such a row (" + plainTick + ")");
        string inchFile = Write(Build(d => { Rect(d, 0, 0, 100, 50); Hole(d, 50, 25, 5); }, "Inches"), Path.Combine(dir, "g-inch.dwg"));
        var inch = Row("inch.dwg", Analyze(inchFile, Path.Combine(dir, "w-inch")));
        check(inch.Level == BatchRowLevel.Ok && Near(inch.RealWidth, 100) && inch.Status.Contains("ÜHIK mm (faili päises on toll"),
            $"2.7.34: a DWG whose header says inch is read as millimetres (the unit of a drawing is always mm): green, 100 wide ({inch.Level}, {inch.RealWidth:0.#}: {inch.Status})");
        check(open.Level == BatchRowLevel.Attention && open.Status.StartsWith("KONTROLLI: raami ega kirjanurka ei leitud"),
            $"17: a DWG without a frame is orange, not green ({open.Level}: {open.Status})");
        string ticked = TickAll(open, proxy, green);
        check(!open.Reviewed && !proxy.Reviewed && green.Reviewed && ticked.Contains("2 on oranžid"),
            "17/18: \"tick all\" ticks the green row and leaves both orange rows (" + ticked + ")");
        open.ScaleText = "2";
        check(open.Level == BatchRowLevel.Attention, $"17: the operator's scale does not settle the frame: the row stays orange ({open.Level})");
        open.RealWidthText = "";
        check(open.Level == BatchRowLevel.Error, $"17: without a real width the row is red, red wins over orange ({open.Level})");
        open.Reviewed = true;
        open.Confirm(new List<FinestSteelCalculator.Core.Models.Part> { new() { Name = "f", WidthMm = 100, HeightMm = 50 } });
        check(open.Level == BatchRowLevel.Ok && !open.GeometryAttention && open.Reviewed, $"17: confirmed in the single cleaner, the row is green ({open.Level})");

        // an open view choice keeps its blue: an attention reason does not hide that the operator must choose the view (it is only named in the text)
        var stack = Analyze(Write(Build(d => { PartView(d, 1, 150, 50, 0, 10, "V0"); PartView(d, 1, 150, 45, 0, 110, "V1"); PartView(d, 1, 150, 40, 0, 205, "V2"); SheetWithTitleBlock(d, 1); }), Path.Combine(dir, "g-stack.dwg")), Path.Combine(dir, "w-st"));
        stack.Stats["skipped_entities"] = System.Text.Json.JsonSerializer.SerializeToElement(1);
        var stackRow = Row("st.dwg", stack);
        check(stack.ViewChoiceOpen && stackRow.Level == BatchRowLevel.Choose && stackRow.Status.StartsWith("KONTROLLI: 1 proxy-objekti"),
            $"blue: a drawing that needs a view choice stays blue with an attention reason, the reason is named in the text ({stackRow.Level}: {stackRow.Status})");

        // the English texts
        if (SharedState.Settings != null)
        {
            SharedState.Settings.Language = "en";
            try
            {
                var en = BatchDrawingRow.Compute(Analyze(frameless, Path.Combine(dir, "w-f-en"), "en"), "en");
                check(en.Level == BatchRowLevel.Attention && en.Status.StartsWith("CHECK: no frame or title block was found") && !EstonianLetters.IsMatch(en.Status.Replace("×", "")), "17: in English (" + en.Status + ")");
                DwgConversionService.AfterReadHook = doc => { doc.Entities.Add(new ProxyEntity()); doc.Entities.Add(new Region()); };
                var both = BatchDrawingRow.Compute(Analyze(framed, Path.Combine(dir, "w-b-en"), "en"), "en");
                check(both.Status.Contains("CHECK: the drawing has 3D objects, they were left out (1).") && both.Status.Contains("CHECK: 1 proxy objects or tables were skipped.") && !EstonianLetters.IsMatch(both.Status.Replace("×", "")),
                    "16/18: in English (" + both.Status + ")");
            }
            finally { SharedState.Settings.Language = "et"; DwgConversionService.AfterReadHook = null; }
        }
    }
}
