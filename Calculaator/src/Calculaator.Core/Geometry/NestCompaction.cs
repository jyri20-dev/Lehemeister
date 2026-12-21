using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Kiri p 3.1 (27.10): valmis lehe detailide lükkamine lehe alguse poole (ladumise suunas), nii et jääk jääb valitud küljele.
/// Jüri 28.10: alguse nurk (<see cref="NestStartCorner"/>) – lükatakse ka X- või Y-telje lõpu poole (paremale / üles).
/// Iga detail liigub ainult siis, kui uus koht on kehtiv (servavaru, iga paari vahe <see cref="NestRules.PairGap"/>, päris kontuur) –
/// lehtede arv ja mõõdud ei muutu ning kasutatud pikkus liikumise suunas ei kasva kunagi.</summary>
public static class NestCompaction
{
    /// <summary>Lükkab lehe detailid jäägi vastasküljele: <paramref name="remnantAlongX"/> = jääk paremal (detailid X = 0 poole, siis alla),
    /// muidu jääk üleval (detailid Y = 0 poole, siis vasakule). Tagastab liigutuste arvu. <paramref name="budget"/>: ajapiir (null = piiranguta).</summary>
    public static int Compact(NestSheet sheet, NestRules rules, bool remnantAlongX, TimeSpan? budget = null, CancellationToken ct = default)
        => Push(sheet, rules, remnantAlongX, NestStartCorner.BottomLeft, budget, ct).Moves;

    /// <summary>Jüri 28.10: lükkab lehe detailid nurka <paramref name="corner"/> – esmalt jäägi telje suunas (<paramref name="remnantAlongX"/>),
    /// siis risti, kuni miski enam ei liigu. Finished = false, kui ajapiir katkestas (paigutus on ka siis kehtiv, ainult poolik).</summary>
    public static (int Moves, bool Finished) Push(NestSheet sheet, NestRules rules, bool remnantAlongX, NestStartCorner corner,
        TimeSpan? budget = null, CancellationToken ct = default)
    {
        var parts = sheet.PlacedParts;
        if (parts.Count == 0) return (0, true);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var shapes = new NestGeometry.Shape[parts.Count];
        for (int i = 0; i < parts.Count; i++)
        {
            try { shapes[i] = rules.ShapeOf(parts[i]); }
            catch (ArgumentException) { return (0, true); }   // vigane kontuur: leht jääb puutumata
        }
        int moves = 0;
        for (int round = 0; round < MaxRounds; round++)
        {
            int before = moves;
            // Peasuund (jäägi suund) ja siis risti; alustatakse sihtnurgale kõige lähemast detailist.
            foreach (bool alongX in new[] { remnantAlongX, !remnantAlongX })
            {
                bool toMax = alongX ? corner.FromRight() : corner.FromTop();
                var order = Enumerable.Range(0, parts.Count)
                    .OrderBy(i => Lead(parts[i], shapes[i], alongX, toMax)).ThenBy(i => Lead(parts[i], shapes[i], !alongX, toMax)).ToList();
                foreach (int i in order)
                {
                    ct.ThrowIfCancellationRequested();
                    if (budget is { } b && clock.Elapsed > b) return (moves, false);
                    if (Slide(sheet, rules, shapes, i, alongX, toMax)) moves++;
                }
            }
            if (moves == before) break;
        }
        return (moves, true);
    }

    /// <summary>Ülevaatus 28.10: lõpliku koha täpsus (mm) – detail jääb naabrist kuni nii palju kaugemale kui vaja (TwinLine'i kiir 0,125 mm,
    /// lubatud hälve <see cref="PartSpacingPolicy.TwinLineToleranceMm"/>). Varem 0,05 mm: pikkades ridades kogunes ja TwinLine'i vahe kasvas.</summary>
    public const double SlidePrecision = 0.0005;

    /// <summary>Lükkamisringide ülempiir (tavaliselt jääb kõik paigale 2–4 ringiga).</summary>
    private const int MaxRounds = 16;

    /// <summary>Järjestuse võti: kaugus sihtservast (väiksem = enne).</summary>
    private static double Lead(PlacedPart p, NestGeometry.Shape s, bool alongX, bool toMax)
        => alongX ? (toMax ? -(p.X + s.Width) : p.X) : (toMax ? -(p.Y + s.Height) : p.Y);

    /// <summary>Jüri 28.10: lehtede koopiad, mille detailid on lükatud alguse nurka (<see cref="NestCorner.Effective"/>: valitud jäägi suund võidab
    /// oma teljel). Jäägi telg: lehe oma <see cref="NestSheet.RemnantAlongX"/>, muidu <paramref name="direction"/> lehe kuju järgi. Kui peegeldatud
    /// nurgaga kasutatud pikkus jäägi suunas kasvaks (või ajapiir katkestas), lükatakse jäägi teljel senisele poolele (mootori leht: lehe algusesse) – kasutatud pikkus
    /// ei kasva kunagi. Lehtede arv, mõõdud ja detailid samad; iga koopia saab oma <see cref="NestSheet.StartCorner"/>. Lehed, milleni ajapiir ei
    /// jõua, jäävad muutmata. Koopiad, sest varem näidatud lehti loeb kasutajaliides.</summary>
    public static List<NestSheet> ToCorner(IReadOnlyList<NestSheet> sheets, NestRules rules, NestLayingDirection direction, NestStartCorner corner,
        double gap, TimeSpan budget, out int moves, CancellationToken ct = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = new List<NestSheet>(sheets.Count);
        moves = 0;
        var target = NestCorner.Effective(corner, direction);
        foreach (var original in sheets)
        {
            var left = budget - clock.Elapsed;
            if (left <= TimeSpan.Zero || original.PlacedParts.Count == 0) { result.Add(Copy(original)); continue; }
            bool alongX = original.RemnantAlongX ?? NestLayingScope.RemnantAlongX(original.Width, original.Height, direction);
            double usedBefore = SheetRemnant.Of(original, gap).UsedLength;
            // Ülevaatus 28.10: pikkuse võrdlus lubab iga detaili kohta kahendotsingu jäägi (Slide: ≤ SlidePrecision), muidu pikk rida kukuks tagavarale.
            double tolerance = 0.5 + 0.01 * original.PlacedParts.Count;
            NestSheet Fresh()
            {
                var c = Copy(original);
                if (direction != NestLayingDirection.Auto) c.RemnantAlongX ??= alongX;   // valitud suund kehtib ka jäägi arvestuses (nt vana heuristika lehed)
                return c;
            }
            TimeSpan Left() => budget - clock.Elapsed > TimeSpan.Zero ? budget - clock.Elapsed : TimeSpan.Zero;
            var s = Fresh();
            var (n, finished) = Push(s, rules, alongX, target, left, ct);
            bool fromFar = alongX ? original.StartCorner.FromRight() : original.StartCorner.FromTop();
            bool toFar = alongX ? target.FromRight() : target.FromTop();
            if (!finished && target != original.StartCorner)
            {
                // Ülevaatus 28.10: poolik lükkamine teise nurka (nt „Peata” 0,3 s) – detailid poleks kummaski nurgas ja jääk mõõdetaks valest
                // nurgast; leht jääb nagu oli (oma nurgaga).
                s = Fresh(); n = 0;
            }
            else if (fromFar != toFar && SheetRemnant.Of(WithCorner(s, target), gap).UsedLength > usedBefore + tolerance)
            {
                // Tagavara: jäägi teljel senisele poolele (sinna lükkamine ei saa pikkust kasvatada), risti teljel valitud pool.
                var safe = alongX ? NestCorner.Of(fromFar, target.FromTop()) : NestCorner.Of(target.FromRight(), fromFar);
                s = Fresh();
                (n, finished) = Push(s, rules, alongX, safe, Left(), ct);
                if (finished || safe == original.StartCorner) s.StartCorner = safe;
                else { s = Fresh(); n = 0; }
            }
            else s.StartCorner = target;
            moves += n;
            result.Add(s);
        }
        return result;
    }

    private static NestSheet WithCorner(NestSheet s, NestStartCorner corner) { s.StartCorner = corner; return s; }

    /// <summary>Lehe koopia (detailid uued objektid, osad samad).</summary>
    public static NestSheet Copy(NestSheet s) => new()
    {
        Index = s.Index, Width = s.Width, Height = s.Height, RepeatCount = s.RepeatCount, SheetName = s.SheetName,
        RemnantAlongX = s.RemnantAlongX, StartCorner = s.StartCorner, StockRemnantId = s.StockRemnantId, StockRemnantNumber = s.StockRemnantNumber,
        PlacedParts = s.PlacedParts.Select(pp => new PlacedPart { Part = pp.Part, SheetIndex = pp.SheetIndex, X = pp.X, Y = pp.Y,
            Width = pp.Width, Height = pp.Height, AngleDegrees = pp.AngleDegrees, Rotated = pp.Rotated,
            MirrorX = pp.MirrorX, MirrorY = pp.MirrorY }).ToList()
    };

    /// <summary>Lükkab ühe detaili telje suunas (0 poole või <paramref name="toMax"/> korral lehe serva poole) nii kaugele kui võimalik
    /// (kahendotsing <see cref="SlidePrecision"/> täpsusega). Iga vastu võetud koht on eraldi kontrollitud, nii et ka üle teise detaili „hüpe” jätab kehtiva paigutuse.</summary>
    private static bool Slide(NestSheet sheet, NestRules rules, NestGeometry.Shape[] shapes, int i, bool alongX, bool toMax)
    {
        var list = sheet.PlacedParts;
        var p = list[i];
        var shape = shapes[i];
        double margin = Math.Max(0, rules.Margin);
        double room = toMax
            ? (alongX ? sheet.Width - margin - p.X - shape.Width : sheet.Height - margin - p.Y - shape.Height)
            : (alongX ? p.X : p.Y) - margin;
        if (room <= 2 * SlidePrecision) return false;
        // Takistused: detailid, mille ümbris on liikumise koridoris (risti teljega kattuv + vahe) ja sihtservale lähemal.
        double reach = Math.Max(rules.Gap, 0) + 1;
        var others = new List<int>();
        for (int j = 0; j < shapes.Length; j++)
        {
            if (j == i) continue;
            var o = list[j];
            bool across = alongX
                ? o.Y < p.Y + shape.Height + reach && o.Y + shapes[j].Height > p.Y - reach
                : o.X < p.X + shape.Width + reach && o.X + shapes[j].Width > p.X - reach;
            bool ahead = alongX
                ? (toMax ? o.X + shapes[j].Width > p.X - reach : o.X < p.X + shape.Width + reach)
                : (toMax ? o.Y + shapes[j].Height > p.Y - reach : o.Y < p.Y + shape.Height + reach);
            if (across && ahead) others.Add(j);
        }
        double sign = toMax ? 1 : -1;
        bool Free(double d)
        {
            double x = alongX ? p.X + sign * d : p.X, y = alongX ? p.Y : p.Y + sign * d;
            if (!NestGeometry.Fits(shape, x, y, sheet.Width, sheet.Height, margin)) return false;
            foreach (int j in others)
            {
                var o = list[j];
                if (NestGeometry.Conflicts(shape, x, y, shapes[j], o.X, o.Y, rules.PairGap(p.Part, o.Part))) return false;
            }
            return true;
        }
        double best = 0;
        if (Free(room)) best = room;
        else
        {
            double lo = 0, hi = room;
            while (hi - lo > SlidePrecision)
            {
                double mid = (lo + hi) / 2;
                if (Free(mid)) lo = mid; else hi = mid;
            }
            best = lo;
        }
        if (best <= 2 * SlidePrecision) return false;
        if (alongX) p.X += sign * best; else p.Y += sign * best;
        return true;
    }
}
