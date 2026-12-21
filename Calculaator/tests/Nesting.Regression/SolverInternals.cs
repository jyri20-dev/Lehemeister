// Lahendaja teenuse siseosade ühiktestid (2.7.17): kasutute aukude reegel, voona loetav sertifikaat, ajavarud, mälupiir.
using System.Diagnostics;
using System.Text;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

static class SolverInternals
{
    private static void Check(bool condition, string name) => SolverRobustness.Check(condition, name);

    private static List<Point2D> Box(double x, double y, double w, double h) => new() { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) };

    private static List<Point2D> Circle(double cx, double cy, double r, int n = 24) => Enumerable.Range(0, n)
        .Select(i => new Point2D(cx + r * Math.Cos(i * 2 * Math.PI / n), cy + r * Math.Sin(i * 2 * Math.PI / n))).ToList();

    private static List<Point2D> Turn(List<Point2D> ring, double degrees, double cx, double cy)
    {
        double rad = degrees * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
        return ring.Select(p => new Point2D(cx + (p.X - cx) * c - (p.Y - cy) * s, cy + (p.X - cx) * s + (p.Y - cy) * c)).ToList();
    }

    private static PackingSolverNestingService.ItemType Item(string name, int qty, params List<Point2D>[] rings)
    {
        var all = rings.SelectMany(r => r).ToList();
        var part = new Part { Name = name, Quantity = qty, MaterialKey = "S355", ThicknessMm = 10, Outlines = rings.ToList(),
            WidthMm = all.Max(p => p.X) - all.Min(p => p.X), HeightMm = all.Max(p => p.Y) - all.Min(p => p.Y) };
        return new(part, NestGeometry.Build(part, 0, true, true).Rings, new[] { 0, 90 }, false);
    }

    /// <summary>Holes the solver gets for the first item when it is nested together with <paramref name="others"/>.</summary>
    private static int HolesLeft(PackingSolverNestingService.ItemType plate, params PackingSolverNestingService.ItemType[] others)
    {
        var result = PackingSolverNestingService.WithoutUselessHoles(new[] { plate }.Concat(others).ToList());
        return PackingSolverNestingService.Classify(result[0].Rings).Sum(s => s.Holes.Count);
    }

    public static void Run(string dir)
    {
        SparseRotations();
        UselessHoles();
        StreamedCertificate(dir);
        Budgets();
    }

    private static void SparseRotations()
    {
        var dense = Item("dense-window", 6, Box(0, 0, 81, 100));
        var denseSheets = new List<NestSheet>
        {
            new() { Width = 100, Height = 100, RepeatCount = 6,
                PlacedParts = { new() { Part = dense.Part, Width = 81, Height = 100 } } }
        };
        int windowSize = PackingSolverNestingService.SparseWindowSize(denseSheets, new[] { dense },
            new[] { (100d, 100d, "stock") }, new NestRules(0, 0));
        Check(windowSize == 6, "81% filled sheets: expand from five (405% cannot fit four) to six physical sheets");
        var selected = LayoutRebuild.SparseWindow(denseSheets, windowSize);
        Check(selected.Selected.Sum(s => s.ProducedPartCount) == 6 && selected.Retained.Count == 0,
            "adaptive window counts repeated physical sheets without losing copies");
        Check(denseSheets[0].RepeatCount == 6 && dense.Part.Quantity == 6,
            "adaptive window leaves the accepted layout and requested quantities untouched");
        // 2.7.27: Jüri's VerticalVariant (every part at 90/270° relative to its drawing; on the TB Works job 16 sheets instead of
        // 15) is replaced by the rule of the save-sheet search: only long parts are turned, and "across" is measured on the sheet.
        // (Review 1: round sizes, not those of the customer's parts.)
        var panel=Item("vertical-panel",20,Box(0,0,1400,600)) with {Angles=new[]{0,45,90,180,270}};
        var grain=Item("grain-locked",1,Box(0,0,80,30)) with {Angles=new[]{0,180}};
        var source=new[]{panel,grain};
        var landscape=(3000d,1500d,"stock");
        var rules=new NestRules(5,10);
        var variant=PackingSolverNestingService.AcrossVariant(source,landscape,rules,out int turned);
        Check(variant.All(v=>v.Angles.All(a=>source.Single(i=>i.Part.Id==v.Part.Id).Angles.Contains(a))),
            "the across variant cannot introduce a forbidden rotation");
        Check(variant[1].Angles.SequenceEqual(grain.Angles) && variant[1].Mirror==grain.Mirror,
            "grain-locked rotations and mirror permission survive the across variant");
        Check(panel.Angles.Count==5 && panel.Part.Quantity==20 && variant[0].Part.Quantity==20,
            "the across variant does not mutate original angles or quantities");
        Check(turned==1 && variant[0].Angles.SequenceEqual(new[]{90,270}),
            $"a long panel (1400 of the 1480 mm usable width) stands across a landscape sheet ({string.Join("/",variant[0].Angles)}°)");
        var upright=Item("upright-panel",5,Box(0,0,600,1400)) with {Angles=new[]{0,90,180,270}};
        var portrait=(1500d,3000d,"portrait");
        Check(PackingSolverNestingService.AcrossVariant(new[]{upright},landscape,rules,out _)[0].Angles.SequenceEqual(new[]{0,180})
              && PackingSolverNestingService.AcrossVariant(new[]{panel with {Angles=new[]{0,90,180,270}}},portrait,rules,out _)[0].Angles.SequenceEqual(new[]{0,180}),
            "across is measured on the sheet, not on the drawing (a panel drawn upright keeps 0/180° on a landscape sheet, one drawn wide keeps 0/180° on a portrait sheet)");
        var strip=Item("strip",3,Box(0,0,2500,300)) with {Angles=new[]{0,45,90,135,180}};
        var odd=Item("odd",3,Box(0,0,100,50)) with {Angles=new[]{15,30}};
        var others=PackingSolverNestingService.AcrossVariant(new[]{strip,odd},landscape,rules,out int none);
        Check(none==0 && others[0].Angles.SequenceEqual(new[]{0,90,180}) && others[1].Angles.SequenceEqual(new[]{15,30}),
            "parts that are not turned across keep only their right angles; a part without right angles keeps its own");
        using var json=System.Text.Json.JsonDocument.Parse(PackingSolverNestingService.BuildInstanceJson(variant,new[]{(3000d,1500d,"stock")},5,10,4));
        Check(json.RootElement.GetProperty("bin_types")[0].GetProperty("copies").GetInt32()==4 &&
              json.RootElement.GetProperty("item_types")[0].GetProperty("copies").GetInt32()==20,
            "one-sheet-less solver request has four sheets and all twenty panels");
    }

    private static void UselessHoles()
    {
        // Extent: least width and diameter of the convex hull, the same at every angle.
        var (w, d) = PackingSolverNestingService.Extent(Box(0, 0, 30, 10));
        var (wt, dt) = PackingSolverNestingService.Extent(Turn(Box(0, 0, 30, 10), 37, 5, 5));
        var (wl, dl) = PackingSolverNestingService.Extent(new List<Point2D> { new(0, 0), new(40, 0), new(40, 10), new(10, 10), new(10, 40), new(0, 40) });
        Check(Math.Abs(w - 10) < 1e-9 && Math.Abs(d - Math.Sqrt(1000)) < 1e-9 && Math.Abs(wt - 10) < 1e-9 && Math.Abs(dt - d) < 1e-9
            && Math.Abs(wl - 50 / Math.Sqrt(2)) < 1e-9 && Math.Abs(dl - Math.Sqrt(3200)) < 1e-9,
            $"extent of a ring: least width and diameter of its hull, unchanged by turning (30×10: {w:0.##}/{d:0.##}, L 40: {wl:0.##}/{dl:0.##})");

        var plate = Item("plaat", 2, Box(0, 0, 600, 400), Box(100, 100, 100, 50));               // hole 100 × 50 = 5000 mm²
        Check(HolesLeft(plate, Item("suur", 4, Box(0, 0, 90, 60))) == 0, "area: a 90×60 part (5400 mm²) does not fit a 100×50 hole (5000 mm²)");
        Check(HolesLeft(plate, Item("väike", 4, Box(0, 0, 80, 40))) == 1, "a hole a part fits into stays (80×40 in 100×50)");
        Check(HolesLeft(plate, Item("täpne", 4, Box(0, 0, 100, 50))) == 1, "a part exactly as large as the hole (its cut-out) keeps the hole");
        Check(HolesLeft(plate) == 0, "a plate alone: its own hole is useless");
        // Least width: a 60×60 square (3600 mm²) has room by area in a 500×10 slot (5000 mm²) but is wider than the slot.
        var slotted = Item("piluga", 2, Box(0, 0, 600, 400), Box(50, 100, 500, 10));
        Check(HolesLeft(slotted, Item("ruut", 4, Box(0, 0, 60, 60))) == 0, "least width: a 60×60 square does not fit a 500×10 slot");
        Check(HolesLeft(slotted, Item("riba", 4, Box(0, 0, 400, 8))) == 1, "a 400×8 strip fits the 500×10 slot: the slot stays");
        var slanted = Item("kaldpiluga", 2, Box(0, 0, 600, 600), Turn(Box(50, 295, 500, 10), 45, 300, 300));
        Check(HolesLeft(slanted, Item("ruut", 4, Box(0, 0, 60, 60))) == 0 && HolesLeft(slanted, Item("riba", 4, Box(0, 0, 400, 8))) == 1,
            "the rule does not depend on how the hole is turned (slot at 45°)");
        // Diameter: a 150×5 strip (750 mm²) is narrow and small enough for a Ø100 hole (7850 mm²) but longer than it.
        var bored = Item("avaga", 2, Box(0, 0, 600, 400), Circle(300, 200, 50, 72));
        Check(HolesLeft(bored, Item("pikk riba", 4, Box(0, 0, 150, 5))) == 0 && HolesLeft(bored, Item("lühike riba", 4, Box(0, 0, 90, 5))) == 1,
            "diameter: a 150 mm strip does not fit a Ø100 hole, a 90 mm strip does");
        // A part of two separate pieces: one piece alone may lie in the hole, so the piece decides, not the whole part.
        var twin = Item("kaksik", 4, Box(0, 0, 30, 30), Box(200, 0, 30, 30));                     // 2 × 900 mm²
        var windowed = Item("aknaga", 2, Box(0, 0, 600, 400), Box(100, 100, 40, 40));             // hole 1600 mm² < 1800 mm²
        Check(HolesLeft(windowed, twin) == 1, "a part of separate pieces: the hole stays when one piece fits (30×30 in 40×40)");
        // Several parts: every one fails a different test, so the hole goes; one that passes all three keeps it.
        Check(HolesLeft(slotted, Item("ruut", 4, Box(0, 0, 60, 60)), Item("pikk", 4, Box(0, 0, 700, 5)), Item("suur", 2, Box(0, 0, 300, 300))) == 0
            && HolesLeft(slotted, Item("ruut", 4, Box(0, 0, 60, 60)), Item("pikk", 4, Box(0, 0, 700, 5)), Item("riba", 2, Box(0, 0, 300, 9))) == 1,
            "with several parts a hole is useless only when no part passes all three tests");

        // An island inside a useless hole goes with the hole; the outer ring and the footprint stay.
        var island = Item("saarega", 2, Box(0, 0, 600, 400), Box(100, 100, 100, 50), Box(120, 110, 20, 20), Box(125, 115, 5, 5), Box(300, 100, 200, 200));
        var cleaned = PackingSolverNestingService.WithoutUselessHoles(new[] { island, Item("keskmine", 4, Box(0, 0, 150, 150)) })[0];
        var shapes = PackingSolverNestingService.Classify(cleaned.Rings);
        Check(shapes.Count == 1 && shapes[0].Holes.Count == 1 && Math.Abs(Math.Abs(NestGeometry.Area(shapes[0].Holes[0])) - 40000) < 1e-6
            && cleaned.HolesDropped == 2 && cleaned.VerticesDropped == 12,
            $"an island in a useless hole is left out with it; the useful 200×200 hole stays ({cleaned.HolesDropped} holes, {cleaned.VerticesDropped} vertices left out)");
        Check(cleaned.Rings.SelectMany(r => r).Min(p => p.X) == 0 && cleaned.Rings.SelectMany(r => r).Max(p => p.X) == 600
            && cleaned.Rings.SelectMany(r => r).Max(p => p.Y) == 400 && ReferenceEquals(cleaned.Part, island.Part),
            "the outer ring, the footprint and the part itself are untouched");
        // An island of one part can lie in another part's hole while that part sits in the window around the island: the
        // 300×300 ring (net 50 000 mm², more than its 200×200 hole) around the 60×60 island of the frame's 400×400 window.
        var frame = Item("raam", 2, Box(0, 0, 600, 600), Box(100, 100, 400, 400), Box(270, 270, 60, 60));
        var ring = Item("rõngas", 2, Box(0, 0, 300, 300), Box(50, 50, 200, 200));
        Check(HolesLeft(ring, frame) == 1, "an island of another part can lie in a hole (the ring around the frame's island): the hole stays");
        // The same island keeps no hole whose part cannot lie in the window around it (a 450×450 ring in a 400×400 window).
        var wide = Item("lai rõngas", 2, Box(0, 0, 450, 450), Box(50, 50, 350, 350));
        Check(HolesLeft(wide, frame) == 0, "an island keeps a hole only when the hole's part fits the window around the island");
        // A frame alone: its own island lies in its own window, which no part fits into.
        Check(HolesLeft(frame) == 0, "a frame alone: its window with the island is useless");
        var solid = Item("täis", 3, Box(0, 0, 50, 50));
        Check(ReferenceEquals(PackingSolverNestingService.WithoutUselessHoles(new[] { solid })[0], solid), "parts without holes are passed on as they are");

        // The instance the solver gets: no "holes" for the perforated plate, the window kept.
        var perforated = Item("auguplaat", 2, new[] { Box(0, 0, 600, 400) }.Concat(Enumerable.Range(0, 200).Select(i => Circle(15 + i % 20 * 30, 15 + i / 20 * 38, 5, 12))).ToArray());
        var small = Item("väike", 20, Box(0, 0, 60, 40));
        var two = new[] { (1500.0, 3000.0, "a"), (2000.0, 6000.0, "b") };
        string before = PackingSolverNestingService.BuildInstanceJson(new[] { perforated, small }, two, 10, 10, 22);
        string after = PackingSolverNestingService.BuildInstanceJson(PackingSolverNestingService.WithoutUselessHoles(new[] { perforated, small }), two, 10, 10, 22);
        Check(before.Contains("\"holes\"") && !after.Contains("\"holes\"") && after.Length < before.Length / 20,
            $"instance JSON of a plate with 200 small holes: no holes left ({before.Length} → {after.Length} bytes)");
    }

    /// <summary>A certificate like the solver's: every placed item carries its whole outline (here padding), pretty-printed.</summary>
    private static void WriteCertificate(string file, int bins, int perBin, int pad)
    {
        string padding = string.Concat(Enumerable.Repeat("{ \"type\": \"LineSegment\", \"xs\": 1234.567891, \"ys\": 2345.678912, \"xe\": 3456.789123, \"ye\": 4567.891234 }, ", pad / 100));
        using var w = new StreamWriter(file, false, new UTF8Encoding(true), 1 << 16);
        w.Write("{\n  \"other\": [1, {\"a\": null}],\n  \"bins\": [");
        for (int b = 0; b < bins; b++)
        {
            w.Write(b == 0 ? "\n" : ",\n");
            w.Write(FormattableString.Invariant($"    {{ \"copies\": {1 + b % 3}, \"id\": {b % 2}, \"items\": ["));
            for (int k = 0; k < perBin; k++)
                w.Write(FormattableString.Invariant($"{(k == 0 ? "" : ",")}\n      {{ \"angle\": {(k % 4) * 90}, \"id\": {k % 2}, \"mirror\": false, \"item_shapes\": [ {padding}null ], \"x\": {10 + k * 140.25}, \"y\": {10 + b % 1000 * 0.5} }}"));
            w.Write("\n    ] }");
        }
        w.Write("\n  ],\n  \"number_of_items\": 0\n}\n");
    }

    private static (List<PackingSolverNestingService.ItemType> Items, (double, double, string)[] Sheets) CertificateJob()
        => (new() { Item("plaat", 1, Box(0, 0, 200, 100)), Item("kolmnurk", 1, new List<Point2D> { new(0, 0), new(300, 0), new(60, 120) }) },
            new[] { (3000.0, 1500.0, "3000×1500 mm"), (6000.0, 2000.0, "6000×2000 mm") });

    /// <summary>Measurement, not part of the suite: <c>Nesting.Regression.exe --big-certificate [megabytes] [folder]</c> writes a
    /// certificate of that size (default 2300 MB, larger than the 2 GB an array holds) and reads it as the service does.</summary>
    public const string BigCertificateSwitch = "--big-certificate";

    public static int BigCertificate(string[] args)
    {
        long megabytes = args.Length > 1 ? long.Parse(args[1]) : 2300;
        string dir = args.Length > 2 ? args[2] : Path.GetTempPath();
        string file = Path.Combine(dir, $"finest-big-certificate-{Guid.NewGuid():N}.json");
        var (items, opts) = CertificateJob();
        try
        {
            const int perBin = 25, pad = 180_000; // about 190 kB per placed part, as the solver writes for a real plate part
            int bins = (int)(megabytes * 1024 * 1024 / ((long)perBin * (pad * 104 / 100 + 120)));
            var sw = Stopwatch.StartNew();
            WriteCertificate(file, bins, perBin, pad);
            long size = new FileInfo(file).Length;
            Console.WriteLine($"written: {size / 1048576} MB, {bins * perBin} placements, {sw.Elapsed.TotalSeconds:0.0} s");
            GC.Collect();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            var reader = new PackingSolverNestingService.CertificateReader(file, items, opts, new NestRules(0, 0, true, true));
            var layout = reader.TryRead(CancellationToken.None, final: true);
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            using var self = Process.GetCurrentProcess();
            Console.WriteLine($"read and checked: state={reader.State} sheets={layout?.Sheets.Count} placements={layout?.Sheets.Sum(s => s.PlacedParts.Count) + layout?.Removed.Count} "
                + $"in {sw.Elapsed.TotalSeconds:0.0} s, allocated {allocated / 1048576} MB, peak working set {self.PeakWorkingSet64 / 1048576} MB {reader.Problem}");
            return layout != null && layout.Sheets.Sum(s => s.PlacedParts.Count) + layout.Removed.Count == bins * perBin ? 0 : 1;
        }
        finally { File.Delete(file); }
    }

    private static void StreamedCertificate(string dir)
    {
        var (items, opts) = CertificateJob();
        string file = Path.Combine(dir, "large-certificate.json");
        const int bins = 400, perBin = 20;
        WriteCertificate(file, bins, perBin, 9000);
        long size = new FileInfo(file).Length;
        var fromMemory = PackingSolverNestingService.ReadCertificate(File.ReadAllBytes(file), items, opts, CancellationToken.None);
        GC.Collect();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        List<NestSheet> streamed;
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            streamed = PackingSolverNestingService.ReadCertificate(stream, items, opts, CancellationToken.None);
        double seconds = sw.Elapsed.TotalSeconds;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        bool Same(List<NestSheet> a, List<NestSheet> b) => a.Count == b.Count && a.Zip(b).All(z => z.First.Width == z.Second.Width
            && z.First.RepeatCount == z.Second.RepeatCount && z.First.PlacedParts.Count == z.Second.PlacedParts.Count
            && z.First.PlacedParts.Zip(z.Second.PlacedParts).All(q => q.First.Part.Id == q.Second.Part.Id && q.First.X == q.Second.X
                && q.First.Y == q.Second.Y && q.First.AngleDegrees == q.Second.AngleDegrees));
        Console.WriteLine($"  streamed certificate: {size / 1048576.0:0.0} MB, {streamed.Sum(s => s.PlacedParts.Count)} placements, {seconds:0.00} s, {allocated / 1048576.0:0.0} MB allocated");
        Check(size > 60 * 1048576 && streamed.Count == bins && streamed.Sum(s => s.PlacedParts.Count) == bins * perBin && Same(streamed, fromMemory),
            $"a {size / 1048576} MB certificate read as a stream gives the same placements as read from memory");
        Check(allocated < 24 * 1048576, $"streamed reading does not load the file: {allocated / 1048576.0:0.0} MB allocated for a {size / 1048576} MB file");

        // Block boundaries anywhere: a stream that hands out 1–7 bytes at a time, and a value longer than the read buffer.
        var small = Encoding.UTF8.GetBytes("﻿{\"x\":[1,{\"a\":null}],\"bins\":[{\"items\":[{\"item_shapes\":[\"" + new string('s', 600_000)
            + "\"],\"mirror\":true,\"y\":200.25,\"x\":500.5,\"id\":1,\"angle\":90.0},{\"id\":0,\"angle\":27,\"x\":10,\"y\":10,\"mirror\":false,\"extra\":{\"b\":[1,2,3]}}],\"id\":1,\"copies\":3}]}");
        var whole = PackingSolverNestingService.ReadCertificate(small, items, opts, CancellationToken.None);
        var trickled = PackingSolverNestingService.ReadCertificate(new Trickle(small), items, opts, CancellationToken.None);
        Check(whole.Count == 1 && whole[0].RepeatCount == 3 && whole[0].Width == 6000 && whole[0].PlacedParts.Count == 2 && whole[0].PlacedParts[0].MirrorX
            && Same(whole, trickled), "streamed reading: byte-order mark, field order, values split across blocks");
        try
        {
            PackingSolverNestingService.ReadCertificate(new Trickle(small.AsSpan(0, small.Length - 40).ToArray()), items, opts, CancellationToken.None);
            Check(false, "streamed reading rejects a certificate that is cut off");
        }
        catch (System.Text.Json.JsonException) { Check(true, "streamed reading rejects a certificate that is cut off"); }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            PackingSolverNestingService.ReadCertificate(stream, items, opts, cancelled.Token);
            Check(false, "a stop request interrupts streamed reading");
        }
        catch (OperationCanceledException) { Check(true, "a stop request interrupts streamed reading"); }
        File.Delete(file);
    }

    private static void Budgets()
    {
        double Reserve(double limit, double megabytes) => PackingSolverNestingService.CertificateReserveSeconds(limit, megabytes * 1e6);
        Check(Math.Abs(Reserve(3, 0.1) - 0.3) < 1e-9 && Reserve(60, 1) == 5 && Reserve(300, 5) == 5, "small certificates: the reserve stays min(5 s, 10 % of the limit)");
        Check(Reserve(120, 270) > 30 && Reserve(120, 270) <= 60 && Reserve(60, 2000) == 30, "a large certificate gets a longer reserve, at most half the limit");
        Check(PackingSolverNestingService.CertificateGraceSeconds(1e6) == 15 && PackingSolverNestingService.CertificateGraceSeconds(270e6) > 60
            && PackingSolverNestingService.CertificateGraceSeconds(5e9) == 120, "wait after the deadline: 15 s for a small certificate, at most 120 s");
        const long gb = 1024L * 1024 * 1024;
        Check(PackingSolverNestingService.AutomaticMemoryLimitBytes(32 * gb, 7 * gb) == 6 * gb && PackingSolverNestingService.AutomaticMemoryLimitBytes(16 * gb, 14 * gb) == 8 * gb
            && PackingSolverNestingService.AutomaticMemoryLimitBytes(8 * gb, gb) == 4 * gb && PackingSolverNestingService.AutomaticMemoryLimitBytes(32 * gb, 2 * gb) == 4 * gb
            && PackingSolverNestingService.AutomaticMemoryLimitBytes(2 * gb + gb / 2, gb) == 640L * 1024 * 1024
            && PackingSolverNestingService.AutomaticMemoryLimitBytes(1 * gb, 0) == gb / 2,
            "automatic memory limit: min(half the memory, free memory − 1 GB), current 4 GB floor on PCs with 8 GB or more "
            + "(a 2.5 GB job object 640 MB) – the same formula as Seaded → Jõudlus");
        var budget = PackingSolverNestingService.MemoryBudget();
        Check(budget.TotalBytes > gb && budget.AvailableBytes >= 0 && budget.AvailableBytes <= budget.TotalBytes,
            $"MemoryBudget for the page: {budget.TotalBytes / gb} GB, {budget.AvailableBytes / (1024 * 1024)} MB free{(budget.InJob ? " (job object)" : string.Empty)}");
        Check(PackingSolverNestingService.SystemMemory.TryPhysical(out long total, out long free) && total > gb && free > 0 && free <= total,
            $"the PC's memory is known ({total / gb} GB, {free / gb} GB free)");
    }

    /// <summary>A stream that hands out a few bytes per read.</summary>
    private sealed class Trickle(byte[] data) : Stream
    {
        private int _position, _step;
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = Math.Min(Math.Min(count, 1 + _step++ % 7), data.Length - _position);
            Array.Copy(data, _position, buffer, offset, n);
            _position += n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
