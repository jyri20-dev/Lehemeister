using System.Diagnostics;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

namespace WorkspaceTests;

/// <summary>
/// Jüri 18.11 (P-RL-005.DXF – perforeeritud leht 1209 × 1637 mm, 21 513 ava Ø6): kontuuride sügavus kastide ruudustikuga
/// (<see cref="RingBoxIndex"/>; aukudega nestingu ettevalmistus 2 × 23,7 s → < 1 s) ja lõuendi joonis ainult nähtavate kontuuridega
/// (<see cref="CanvasDetail"/>). Kutsutakse Program.cs-ist.
/// </summary>
public static class SuurDetailTests
{
    private static List<Point2D> Circle(double cx, double cy, double r, int n = 29)
        => Enumerable.Range(0, n).Select(i => new Point2D(cx + r * Math.Cos(2 * Math.PI * i / n), cy + r * Math.Sin(2 * Math.PI * i / n))).ToList();

    private static List<Point2D> Rect(double x, double y, double w, double h)
        => new() { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) };

    /// <summary>Perforeeritud leht: välisserv + <paramref name="nx"/> × <paramref name="ny"/> ava Ø6 sammuga 8 mm.</summary>
    public static List<List<Point2D>> Perforated(int nx, int ny)
    {
        var rings = new List<List<Point2D>> { Rect(0, 0, 20 + nx * 8, 20 + ny * 8) };
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
                rings.Add(Circle(14 + i * 8, 14 + j * 8, 3));
        return rings;
    }

    public static void Run(Action<bool, string> check)
    {
        // ── RingBoxIndex: sama tulemus mis kõigi kastide läbivaatus ──
        var rnd = new Random(18);
        var boxes = Enumerable.Range(0, 3000).Select(_ =>
        {
            double x = rnd.NextDouble() * 1000, y = rnd.NextDouble() * 600, w = rnd.NextDouble() * (rnd.Next(10) == 0 ? 900 : 30), h = rnd.NextDouble() * (rnd.Next(10) == 0 ? 500 : 30);
            return (x, y, x + w, y + h);
        }).ToList();
        var index = new RingBoxIndex(boxes);
        bool same = true;
        for (int k = 0; k < 2000 && same; k++)
        {
            double px = rnd.NextDouble() * 1100 - 50, py = rnd.NextDouble() * 700 - 50;
            var brute = Enumerable.Range(0, boxes.Count).Where(i => px >= boxes[i].Item1 && px <= boxes[i].Item3 && py >= boxes[i].Item2 && py <= boxes[i].Item4).ToList();
            same = brute.SequenceEqual(index.Covering(px, py));
        }
        check(same, "kastide ruudustik: 2000 juhuslikku punkti – samad kastid mis kõigi kastide läbivaatusel (ka suured kastid, punktid väljaspool)");
        check(new RingBoxIndex(new List<(double, double, double, double)>()).Covering(1, 1).Count == 0
              && new RingBoxIndex(new[] { (5.0, 5.0, 5.0, 5.0) }).Covering(5, 5).SequenceEqual(new[] { 0 }),
            "kastide ruudustik: tühi loend ja nullsuurusega kast (punkt täpselt kastil)");

        // ── Aukude sügavus: perforeeritud leht 100 × 60 = 6000 ava; saar augu sees ja auk saare sees ──
        var plate = Perforated(100, 60);
        var clock = Stopwatch.StartNew();
        var shapes = PackingSolverNestingService.ClassifyDepth(plate.Select(r => r.ToList()).ToList());
        double seconds = clock.Elapsed.TotalSeconds;
        check(shapes.Count == 1 && shapes[0].Holes.Count == 6000 && shapes[0].Depth == 0,
            $"perforeeritud leht 6000 avaga: üks kuju, 6000 auku ({shapes.Count} kuju, {shapes.FirstOrDefault().Holes?.Count} auku)");
        check(seconds < 3, FormattableString.Invariant($"perforeeritud leht: aukude sügavus kastide ruudustikuga kiiresti ({seconds:0.00} s; varem paaride kaupa ~2 s 6000-ga, 23,7 s 21 531-ga)"));

        var nested = new List<List<Point2D>> { Rect(0, 0, 400, 400), Rect(50, 50, 300, 300), Rect(100, 100, 200, 200), Rect(150, 150, 100, 100) };
        nested.AddRange(Enumerable.Range(0, 40).Select(i => Circle(370, 20 + i * 9, 3)));   // 40 väikest ava välisservas (> 32 → ruudustik)
        var depth = PackingSolverNestingService.ClassifyDepth(nested);
        check(depth.Count == 2 && depth.Count(d => d.Depth == 0) == 1 && depth.Count(d => d.Depth == 2) == 1
              && depth.Single(d => d.Depth == 0).Holes.Count == 41 && depth.Single(d => d.Depth == 2).Holes.Count == 1
              && depth.Single(d => d.Depth == 2).Window != null,
            "aukude sügavus: leht (41 auku: aken + 40 ava), aknas saar oma avaga – sama mis enne ruudustikku");

        var contours = ContourGeometry.FromOutlines(Perforated(40, 30));
        check(contours.Count == 1201 && contours.Count(c => c.IsOuter) == 1, $"kontuuride info: 1200 ava on augud, välisserv välispiir ({contours.Count(c => c.IsOuter)} välispiiri)");

        // ── Lõuendi joonis: ainult nähtav ──
        var big = Perforated(150, 140);   // 21 000 ava nagu P-RL-005
        int rings = big.Count, vertices = big.Sum(r => r.Count);
        var far = CanvasDetail.Select(big, 0.1);   // ava 0,6 px
        check(far.Rings.Count == 1 && far.Hidden == 21000 && far.Rings[0].Count == 4,
            $"lõuend kaugelt: 0,6 px avad peidetud, välisserv alles ({far.Rings.Count} kontuuri, {far.Hidden} peidetud)");
        var (maxRings, maxVertices) = CanvasDetail.PartBudget(rings, vertices, rings, vertices);
        var near = CanvasDetail.Select(big, 0.6, maxRings, maxVertices);   // ava 3,6 px
        check(near.Rings.Count == CanvasDetail.MaxRingsPerSheet && near.Hidden == rings - CanvasDetail.MaxRingsPerSheet
              && near.Rings.Sum(r => r.Count) <= CanvasDetail.MaxVerticesPerSheet && near.Rings.Skip(1).All(r => r.Count < 29) && near.Simplified > 0,
            $"lõuend: lehe piir {CanvasDetail.MaxRingsPerSheet} kontuuri, väikesed avad vähemate tippudega ({near.Rings.Count} kontuuri, {near.Rings.Sum(r => r.Count)} tippu)");
        check(near.Rings[0].Count == 4 && CanvasDetail.ExtentMm(near.Rings[0]) == CanvasDetail.ExtentMm(big[0]), "lõuend: välisserv alati täies detailis");

        var normal = new List<List<Point2D>> { Rect(0, 0, 300, 200), Circle(50, 50, 20, 72), Circle(250, 150, 10, 72) };
        var plain = CanvasDetail.Select(normal, 1.0, int.MaxValue, int.MaxValue);
        check(plain.Hidden == 0 && plain.Rings.Count == 3 && plain.Rings[1].Count == 72 && plain.Simplified == 1 && plain.Rings[2].Count < 72,
            "lõuend: tavaline detail – kõik kontuurid, ainult väike (20 px) ava vähemate tippudega");
        // Ülevaatus 18.11 (H1): kolmnurkne ava 0,8…24 px – Math.Clamp(…, 4, 3) viskas erindi (hiire liigutusel veateade).
        var tri = new List<List<Point2D>> { Rect(0, 0, 300, 200), new() { new(50, 50), new(70, 50), new(60, 65) } };
        var triShown = CanvasDetail.Select(tri, 0.5);
        check(triShown.Rings.Count == 2 && triShown.Rings[1].Count == 3, "lõuend: kolmnurkne väike ava jääb kolmnurgaks (erindit pole)");
        // Ülevaatus 18.11 (M1): nähtavast alast väljas olevad avad ei loe piiri hulka – suumides on kõik nähtava ala avad joonisel.
        var view = CanvasDetail.Select(big, 8, maxRings, maxVertices, visibleMm: (0, 0, 200, 150));
        int inView = big.Skip(1).Count(r => r.Max(q => q.X) >= 0 && r.Min(q => q.X) <= 200 && r.Max(q => q.Y) >= 0 && r.Min(q => q.Y) <= 150);
        check(view.Rings.Count == 1 + inView && view.Hidden == 0 && view.Offscreen == rings - 1 - inView,
            $"lõuend suumituna: kõik nähtava ala avad joonisel ({view.Rings.Count - 1}/{inView}), väljaspool olevaid ei loeta peidetuks ({view.Offscreen})");
        // Ülevaatus 18.11 (M1, 2. voor): ekraanil olevad avad saavad piiri enne varuala omi; peidetuks loetakse ainult ekraanil olevaid.
        var focused = CanvasDetail.Select(big, 2, 600, int.MaxValue, visibleMm: (0, 0, 1220, 1140), focusMm: (400, 400, 560, 520));
        int inFocus = big.Skip(1).Count(r => r.Max(q => q.X) >= 400 && r.Min(q => q.X) <= 560 && r.Max(q => q.Y) >= 400 && r.Min(q => q.Y) <= 520);
        check(focused.Rings.Skip(1).Count(r => r.Max(q => q.X) >= 400 && r.Min(q => q.X) <= 560 && r.Max(q => q.Y) >= 400 && r.Min(q => q.Y) <= 520) == inFocus
              && focused.Rings.Count == 600 && focused.Hidden == 0,
            $"lõuend: ekraanil olevad {inFocus} ava kõik joonisel enne varuala avasid (piir 600), ekraanil midagi peidetud pole");
        check(CanvasDetail.PartBudget(3, 148, 300, 14_800) == (int.MaxValue, int.MaxValue),
            "lõuend: lehe piiri sees pole detailil piirangut");
        var shared = CanvasDetail.PartBudget(21_001, 609_004, 42_002, 1_218_008);
        check(shared.MaxRings == CanvasDetail.MaxRingsPerSheet / 2 && shared.MaxVertices == CanvasDetail.MaxVerticesPerSheet / 2,
            "lõuend: kaks perforeeritud lehte samal lehel jagavad piiri pooleks");
    }
}
