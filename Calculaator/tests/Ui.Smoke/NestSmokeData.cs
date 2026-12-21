using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

/// <summary>Sünteetilised detailid ja paigutus nestingu lehe ümberjoonistuse ja olekuteksti kontrolliks (kliendifaile ei kasutata).</summary>
static class NestSmokeData
{
    public const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>Plate with corner notches and round holes (24-gons), about 500 points and 21 rings – the size of a real flat pattern.</summary>
    public static List<List<Point2D>> Rings(int seed, int vertices = 500)
    {
        var rnd = new Random(seed);
        double w = 150 + rnd.NextDouble() * 700, h = 100 + rnd.NextDouble() * 400, n = Math.Min(w, h) * 0.08;
        var outer = new List<Point2D> { new(n, 0), new(w - n, 0), new(w - n, n), new(w, n), new(w, h - n), new(w - n, h - n), new(w - n, h), new(n, h), new(n, h - n), new(0, h - n), new(0, n), new(n, n) };
        var rings = new List<List<Point2D>> { outer };
        int holes = Math.Max(0, (vertices - outer.Count) / 24);
        int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(holes * w / h))), rows = (int)Math.Ceiling((double)holes / cols);
        double dx = (w - 4 * n) / cols, dy = (h - 4 * n) / Math.Max(1, rows), r = Math.Max(1.5, Math.Min(dx, dy) * 0.3);
        for (int k = 0; k < holes; k++)
        {
            double cx = 2 * n + dx * (k % cols + 0.5), cy = 2 * n + dy * (k / cols + 0.5);
            var hole = new List<Point2D>();
            for (int s = 0; s < 24; s++) { double a = 2 * Math.PI * s / 24; hole.Add(new(cx + r * Math.Cos(a), cy + r * Math.Sin(a))); }
            rings.Add(hole);
        }
        return rings;
    }

    /// <summary>A row as the DXF import makes it (the importer stores the net area in SourceMeta).</summary>
    public static CalcRowItem Row(string name, int seed, int quantity)
    {
        var rings = Rings(seed);
        double w = rings[0].Max(p => p.X), h = rings[0].Max(p => p.Y);
        return new CalcRowItem { Name = name, Width = w, Height = h, Thickness = 10, Quantity = quantity, MaterialKey = "must_teras__s355__10", Outlines = rings,
            Perimeter = 2 * (w + h), PierceCount = rings.Count, Area = w * h * 0.9, SourceMeta = new() { ["AreaMm2"] = w * h * 0.9 } };
    }

    static Part Single(Part p) => new()
    {
        Id = p.Id, Name = p.Name, WidthMm = p.WidthMm, HeightMm = p.HeightMm, ThicknessMm = p.ThicknessMm, Quantity = 1, MaterialKey = p.MaterialKey,
        PerimeterMm = p.PerimeterMm, PierceCount = p.PierceCount, Outlines = p.Outlines, Contours = p.Contours, SourceMeta = p.SourceMeta, SourceType = p.SourceType
    };

    /// <summary>Bounding-box shelf layout of every copy on 3000×1500 sheets, 10 mm gap and margin (no solver): one Part per copy.</summary>
    public static List<NestSheet> Shelf(IEnumerable<Part> parts)
    {
        const double W = 3000, H = 1500, gap = 10, margin = 10;
        var sheets = new List<NestSheet>();
        NestSheet? sheet = null;
        double x = margin, y = margin, rowH = 0;
        foreach (var part in parts)
            for (int k = 0; k < part.Quantity; k++)
            {
                var (w, h) = PartPlacement.Footprint(part, 0);
                if (sheet != null && x + w > W - margin) { x = margin; y += rowH + gap; rowH = 0; }
                if (sheet == null || y + h > H - margin)
                {
                    sheet = new NestSheet { Index = sheets.Count, Width = W, Height = H, SheetName = "3000×1500 mm", RepeatCount = 1 };
                    sheets.Add(sheet);
                    x = margin; y = margin; rowH = 0;
                }
                var placed = new PlacedPart { Part = Single(part), X = x, Y = y, SheetIndex = sheet.Index };
                PartPlacement.Apply(placed, 0, false, false);
                sheet.PlacedParts.Add(placed);
                x += w + gap; rowH = Math.Max(rowH, h);
            }
        return sheets;
    }

    public static List<NestSheet> Copy(IEnumerable<NestSheet> sheets) => sheets.Select((s, i) => new NestSheet
    {
        Index = i, Width = s.Width, Height = s.Height, RepeatCount = s.RepeatCount, SheetName = s.SheetName,
        PlacedParts = s.PlacedParts.Select(pp => new PlacedPart { Part = pp.Part, SheetIndex = i, X = pp.X, Y = pp.Y, Width = pp.Width, Height = pp.Height,
            AngleDegrees = pp.AngleDegrees, Rotated = pp.Rotated, MirrorX = pp.MirrorX, MirrorY = pp.MirrorY }).ToList()
    }).ToList();

    public static object? Get(object target, string field) => target.GetType().GetField(field, Private)!.GetValue(target);
    public static void Set(object target, string field, object? value) => target.GetType().GetField(field, Private)!.SetValue(target, value);
    public static object? Invoke(object target, string method, params object?[] args)
    {
        var m = target.GetType().GetMethods(Private).First(x => x.Name == method && x.GetParameters().Length == args.Length);
        try { return m.Invoke(target, args); }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); throw; }
    }
    public static T Prop<T>(object item, string name) => (T)item.GetType().GetProperty(name, Private)!.GetValue(item)!;

    public static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Visuals(child)) yield return d;
        }
    }

    public static void PumpUntil(Func<bool> done, double seconds)
    {
        var sw = Stopwatch.StartNew();
        while (!done() && sw.Elapsed.TotalSeconds < seconds)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
    }

    /// <summary>Fills <see cref="SharedState.CalcRows"/> without a selected machine. Every CalcPage ever created in this process
    /// listens to that collection and recomputes the job time of all rows on each change when a machine is selected – with the
    /// dozens of pages earlier sections leave behind, adding 1175 rows one by one would take minutes.</summary>
    public static void FillRows(IEnumerable<CalcRowItem> newRows)
    {
        string machine = SharedState.SelectedMachineId;
        SharedState.SelectedMachineId = string.Empty;
        try
        {
            SharedState.CalcRows.Clear();
            foreach (var row in newRows) SharedState.CalcRows.Add(row);
        }
        finally { SharedState.SelectedMachineId = machine; }
    }

    /// <summary>The log of this section goes to a temporary folder when the app offers the override (2.7.17), not to the user's app.log.</summary>
    public static IDisposable TemporaryLog()
    {
        var set = typeof(AppLogger).GetMethod("SetLogDirectory", Private);
        if (set == null) return new Restore(() => { });
        string previous = AppLogger.LogDirectory;                           // the suite's own folder (Program.cs), restored afterwards
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-smoke-log-{Environment.ProcessId}-{Guid.NewGuid():N}");
        set.Invoke(null, new object?[] { dir });
        return new Restore(() => { set.Invoke(null, new object?[] { previous }); try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { } });
    }
    sealed class Restore(Action action) : IDisposable { public void Dispose() => action(); }
}
