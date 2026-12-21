using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace Nesting.Quality;

/// <summary>Jobs for the quality comparison. Only uses the API that already existed at fa18db3, so the same file also
/// drives the "before" measurement against the old service.</summary>
public static class Shapes
{
    /// <summary>Long panel <paramref name="length"/> × <paramref name="width"/> (width includes the tabs): three tabs
    /// (50 × 10 mm) on the upper long edge, three notches (60 × 15 mm) on the lower one at the same places, so a tab
    /// fits into the neighbour's notch with 5 mm clearance.</summary>
    public static Part Panel(string name, double length, double width, int qty)
    {
        const double tabW = 50, tabH = 10, notchW = 60, notchD = 15;
        double[] at = { length / 7, length / 2, length * 6 / 7 };
        double body = width - tabH;
        var ring = new List<Point2D> { new(0, 0) };
        foreach (var c in at)
            ring.AddRange(new Point2D[] { new(c - notchW / 2, 0), new(c - notchW / 2, notchD), new(c + notchW / 2, notchD), new(c + notchW / 2, 0) });
        ring.Add(new(length, 0));
        ring.Add(new(length, body));
        foreach (var c in Enumerable.Reverse(at))
            ring.AddRange(new Point2D[] { new(c + tabW / 2, body), new(c + tabW / 2, width), new(c - tabW / 2, width), new(c - tabW / 2, body) });
        ring.Add(new(0, body));
        return new Part { Name = name, WidthMm = length, HeightMm = width, Quantity = qty, MaterialKey = "S355", ThicknessMm = 3,
            Outlines = new() { ring } };
    }

    public static List<Point2D> Circle(double cx, double cy, double r, int n = 72) => Enumerable.Range(0, n)
        .Select(i => new Point2D(cx + r * Math.Cos(i * 2 * Math.PI / n), cy + r * Math.Sin(i * 2 * Math.PI / n))).ToList();

    // tests/Nesting.Benchmark shapes (same outlines).
    public static Part Plate(int q)
    {
        var p = new Part { Name = "plate", WidthMm = 200, HeightMm = 100, Quantity = q, MaterialKey = "S355", ThicknessMm = 3 };
        p.Outlines = new() { new() { new(0, 0), new(200, 0), new(200, 100), new(0, 100) } };
        foreach (var x in new[] { 25, 100, 175 }) foreach (var y in new[] { 25, 75 }) p.Outlines.Add(Circle(x, y, 6));
        return p;
    }
    public static Part L(int q) => new() { Name = "L", WidthMm = 150, HeightMm = 150, Quantity = q, MaterialKey = "S355", ThicknessMm = 3,
        Outlines = new() { new() { new(0, 0), new(150, 0), new(150, 40), new(40, 40), new(40, 150), new(0, 150) } } };
    public static Part Disc(int q) => new() { Name = "disc", WidthMm = 120, HeightMm = 120, Quantity = q, MaterialKey = "S355", ThicknessMm = 3,
        Outlines = new() { Circle(60, 60, 60), Circle(60, 60, 20) } };
    public static Part Tri(int q) => new() { Name = "tri", WidthMm = 300, HeightMm = 120, Quantity = q, MaterialKey = "S355", ThicknessMm = 3,
        Outlines = new() { new() { new(0, 0), new(300, 0), new(60, 120) } } };
    /// <summary>Random star-shaped (concave) outline with 8–40 vertices, 120–400 mm across.</summary>
    public static Part Star(Random rnd, int qty)
    {
        int n = rnd.Next(8, 40); double r0 = 60 + rnd.NextDouble() * 140;
        var ring = Enumerable.Range(0, n).Select(i => { double a = i * 2 * Math.PI / n, r = r0 * (0.5 + 0.5 * rnd.NextDouble());
            return new Point2D(r0 + r * Math.Cos(a), r0 + r * Math.Sin(a)); }).ToList();
        return new Part { Name = "täht", WidthMm = 2 * r0, HeightMm = 2 * r0, Quantity = qty, MaterialKey = "S355", ThicknessMm = 3, Outlines = new() { ring } };
    }

    static Part Ring(string name, int qty, List<Point2D> ring)
        => new() { Name = name, Quantity = qty, MaterialKey = "S355", ThicknessMm = 3, Outlines = new() { ring },
            WidthMm = ring.Max(p => p.X) - ring.Min(p => p.X), HeightMm = ring.Max(p => p.Y) - ring.Min(p => p.Y) };

    /// <summary>L panel: <paramref name="length"/> × <paramref name="width"/> with a corner recess <paramref name="recess"/> long and
    /// <paramref name="depth"/> deep at one end (a smaller part fits into it).</summary>
    public static Part LPanel(string name, double length, double width, double recess, double depth, int qty)
        => Ring(name, qty, new() { new(0, 0), new(length, 0), new(length, width - depth), new(length - recess, width - depth), new(length - recess, width), new(0, width) });

    public static Part Strip(string name, double length, double width, int qty)
        => Ring(name, qty, new() { new(0, 0), new(length, 0), new(length, width), new(0, width) });

    /// <summary>Plate with 20 mm chamfered corners.</summary>
    public static Part Chamfered(string name, double w, double h, int qty)
        => Ring(name, qty, new() { new(20, 0), new(w - 20, 0), new(w, 20), new(w, h - 20), new(w - 20, h), new(20, h), new(0, h - 20), new(0, 20) });

    public static Part Octagon(string name, double d, int qty)
    {
        double c = d * (1 - 1 / Math.Sqrt(2)) / 2;
        return Ring(name, qty, new() { new(c, 0), new(d - c, 0), new(d, c), new(d, d - c), new(d - c, d), new(c, d), new(0, d - c), new(0, c) });
    }

    /// <summary>Flange: outer circle, bore and 8 bolt holes, 72 vertices each (720 vertices).</summary>
    public static Part Flange(double r, int q)
    {
        var p = new Part { Name = $"flange{r:0}", WidthMm = 2 * r, HeightMm = 2 * r, Quantity = q, MaterialKey = "S355", ThicknessMm = 3 };
        p.Outlines = new() { Circle(r, r, r), Circle(r, r, r * 0.5) };
        for (int k = 0; k < 8; k++) { double a = k * Math.PI / 4; p.Outlines.Add(Circle(r + r * 0.75 * Math.Cos(a), r + r * 0.75 * Math.Sin(a), 8)); }
        return p;
    }
}

/// <param name="Angles">Default allowed angles of the job ("" = all).</param>
public sealed record Scenario(string Name, Func<IReadOnlyList<Part>> Parts, double SheetW, double SheetH, double Gap, double Margin,
    int Step, string Angles = "", bool Holes = true)
{
    public NestRules Rules => new(Gap, Margin, true, Holes, AngleRanges.ParseOrAll(Angles));
}

public static class Scenarios
{
    public static Part P520(int q) => Shapes.Panel("paneel 520", 1400, 520, q);
    public static Part P640(int q) => Shapes.Panel("paneel 640", 1400, 640, q);

    /// <summary>Replica of the planner's job: 3000×1500 sheet, gap 5, margin 10, two panel widths.</summary>
    public static readonly Scenario[] Planner =
    {
        new("paneelid 14×520 + 9×640, 90°", () => new[] { P520(14), P640(9) }, 3000, 1500, 5, 10, 90),
        new("paneelid 14×520 + 9×640, 1°", () => new[] { P520(14), P640(9) }, 3000, 1500, 5, 10, 1),
        new("paneelid 7×520 + 5×640, 90°", () => new[] { P520(7), P640(5) }, 3000, 1500, 5, 10, 90),
        new("paneelid 23×520, 90°", () => new[] { P520(23) }, 3000, 1500, 5, 10, 90),
        new("paneelid 23×520, 1°", () => new[] { P520(23) }, 3000, 1500, 5, 10, 1),
        new("paneelid 12×520 + 12×500, 90°", () => new[] { P520(12), Shapes.Panel("paneel 500", 1400, 500, 12) }, 3000, 1500, 5, 10, 90),
        new("paneelid 14×520 + 9×640, ainult 0/180°", () => new[] { P520(14), P640(9) }, 3000, 1500, 5, 10, 90, "0; 180"),
    };

    public static readonly Scenario[] Speed =
    {
        new("50 detaili: suured paneelid", () => new[] { P520(25), P640(25) }, 3000, 1500, 5, 10, 90),
        new("50 detaili: erinevad kontuurid", () => new[] { Shapes.Tri(15), Shapes.L(15), Shapes.Plate(10), Shapes.Disc(10) },
            1500, 1000, 5, 10, 1),
    };

    /// <summary>2.7.27, a job of the kind of Jüri's TB Works case (07.10.2026), synthetic with round sizes chosen here (review 1: the
    /// first version was the customer's part list scaled by 0.5–1.5 %): 20 part types × 7 sets on 3000×1500 – six L panels 1440 long
    /// (they stand across the usable width 1480 with 40 mm to spare), a wide panel, three strips, chamfered plates, an octagon and
    /// two small L corners; exact fits along the usable length 2980 (gap 5): strip 2500 + plate 475, strip 2200 + panel 775, four
    /// upright panels 620 + plate 475. 140 parts, own area 16.6 usable sheets. At 45° the main search gives 20 sheets with a sparse
    /// last one (every run on 08.10.2026, 2.7.26 included); the save-sheet search gives 19 ("save sheet: 20 -> 19 sheets
    /// accepted"; its solver finds 19 4.5–9.8 s into the run, after two 20-sheet layouts – hence the 10 s floor of its give-up
    /// rule). Unlike Jüri's TB Works job, Jüri's sparse-sheet pass also finds 19 here (2.7.26 and SaveSheetSearch = false).</summary>
    public static readonly Scenario SaveSheet = new("L-paneelid ja ribad 20 tüüpi × 7, 45°", () => new[]
    {
        Shapes.LPanel("paneel A", 1440, 620, 400, 250, 7), Shapes.LPanel("paneel B", 1440, 620, 400, 250, 7),
        Shapes.LPanel("paneel C", 1440, 620, 400, 350, 7), Shapes.LPanel("paneel D", 1440, 620, 400, 350, 7),
        Shapes.LPanel("paneel E", 1440, 620, 450, 350, 7), Shapes.LPanel("paneel F", 1440, 620, 450, 350, 7),
        Shapes.LPanel("paneel G", 1200, 775, 300, 200, 7),
        Shapes.Strip("riba 1", 2500, 330, 7), Shapes.Strip("riba 2", 2200, 330, 7), Shapes.Strip("riba 3", 1600, 330, 7),
        Shapes.Chamfered("plaat 1", 850, 650, 7), Shapes.Chamfered("plaat 2", 475, 1150, 7), Shapes.Chamfered("plaat 3", 850, 500, 7),
        Shapes.Chamfered("plaat 4", 850, 400, 7), Shapes.Chamfered("plaat 5", 850, 250, 7), Shapes.Chamfered("plaat 6", 600, 300, 7),
        Shapes.Octagon("kaheksanurk", 300, 7), Shapes.Chamfered("plaat 7", 300, 150, 7),
        Shapes.LPanel("nurk 1", 700, 620, 400, 350, 7), Shapes.LPanel("nurk 2", 700, 620, 400, 350, 7),
    }, 3000, 1500, 5, 10, 45);

    /// <summary>Mixed jobs from the tests/Nesting.Benchmark shapes.</summary>
    public static readonly Scenario[] Mixed =
    {
        new("segu 4×40, 1°, 3000×1500", () => new[] { Shapes.Tri(40), Shapes.L(40), Shapes.Plate(40), Shapes.Disc(40) }, 3000, 1500, 5, 5, 1),
        new("segu 4×100, 1°, 1500×1000", () => new[] { Shapes.Tri(100), Shapes.L(100), Shapes.Plate(100), Shapes.Disc(100) }, 1500, 1000, 5, 5, 1),
        new("segu 4×20, 45°, 1500×1000", () => new[] { Shapes.Tri(20), Shapes.L(20), Shapes.Plate(20), Shapes.Disc(20) }, 1500, 1000, 5, 5, 45),
        new("äärikud 12 tüüpi × 4, 1°", () => Enumerable.Range(0, 12).Select(i => Shapes.Flange(120 + i * 10, 4)).ToArray(), 3000, 1500, 5, 5, 1),
        new("tähed 30 tüüpi × 5, 1°", () => { var rnd = new Random(7); return Enumerable.Range(0, 30).Select(_ => Shapes.Star(rnd, 5)).ToArray(); }, 3000, 1500, 5, 5, 1),
    };
}

/// <summary>What the before/after table shows for one run.</summary>
public sealed record Row(string Scenario, string Variant, int Sheets, int Placed, int Required, double LastUsed, double RemnantW,
    double RemnantH, int Layouts, double FirstValid, double Total, bool Valid, string Repeats)
{
    /// <summary>Free text for the measurement output (the service's final stage text).</summary>
    public string Note { get; init; } = string.Empty;

    public static string Header => "| Töö | Variant | Lehti | Detaile | Viimase lehe kasutatud pikkus | Jääk | Erinevaid paigutusi | Esimene kontrollitud | Kokku |";

    public string Markdown => $"| {Scenario} | {Variant} | {Sheets} | {Placed}/{Required} | {LastUsed:0} mm | {RemnantW:0}×{RemnantH:0} mm | {Layouts} ({Repeats}) | {FirstValid:0.0} s | {Total:0.0} s |";

    /// <summary>Used length of the least used sheet along the sheet's long side (max footprint X + gap), measured the
    /// same way for the old and the new service.</summary>
    public static Row Of(string scenario, string variant, IReadOnlyList<NestSheet> sheets, int required, double gap,
        double firstValid, double total, bool valid)
    {
        double lastUsed = double.PositiveInfinity, remW = 0, remH = 0;
        foreach (var s in sheets)
        {
            bool alongX = s.Width >= s.Height;
            double max = s.PlacedParts.Count == 0 ? 0 : s.PlacedParts.Max(p => alongX ? p.X + p.Width : p.Y + p.Height);
            double length = alongX ? s.Width : s.Height;
            double used = Math.Min(length, max + gap);
            if (used < lastUsed)
            {
                lastUsed = used;
                remW = alongX ? s.Width - used : s.Width;
                remH = alongX ? s.Height : s.Height - used;
            }
        }
        return new(scenario, variant, sheets.Sum(s => Math.Max(1, s.RepeatCount)), sheets.Sum(s => s.ProducedPartCount), required,
            double.IsInfinity(lastUsed) ? 0 : lastUsed, remW, remH, sheets.Count, firstValid, total, valid,
            string.Join(" ", sheets.Select(s => $"{s.PlacedParts.Count}×{Math.Max(1, s.RepeatCount)}")));
    }
}
