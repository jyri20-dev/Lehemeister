using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.35 (Jüri 26.12.2026: „vaata et loeks ilusti detaili, vajadusel puhasta; tähtis on avade arv ja kontuur“). Viitejoon on joonisel märkus,
/// mitte lõige: lühike sirgetest lõikudest joon detaili kõrval, mille ots näitab detailile või mille juures on tekst („2 tk 3 mm“). Selline joon
/// ulatus suletud kontuuridest välja ja peatas faili („välispiir ei ole suletud“). Siin jäetakse välja ainult joon, mis ei saa olla detaili piir:
/// <list type="bullet">
/// <item><b>Viide detailile:</b> üks või kaks sirget lõiku; üks ots puutub suletud välispiiri, kõik muu on detailidest väljas; vaba ots on
/// igast välispiirist selgelt eemal (serva ette jääv sakk ei ole viide) ja vaba otsaga lõigu juures on tekst;</item>
/// <item><b>Tekstialune joon:</b> üks horisontaalne kuni 150 mm joon, mille juures on tekst ja mis ei puuduta ühtegi detaili;</item>
/// <item>joone otsad ei ole ühegi teise lahtise joone otsa lähedal (katkise kontuuri tükid on otsapidi koos);</item>
/// <item>ilma nende joonteta on suletud kontuurid täpselt samad.</item>
/// </list>
/// Välja jäetud joonte arv on impordi märkuses (LEADERS_EXCLUDED). Kõik muu lahtine jääb nagu enne kasutaja otsustada.
/// </summary>
internal static class DxfLeaderPolicy
{
    private const double Touch = 0.3;
    private const int MaxLeaders = 40;
    private const int MaxOpenChains = 400;

    public static DxfContourSet LeaveOutLeaders(DxfGeometryCollector collector, DxfContourSet all, DxfReadReport report, CancellationToken ct, double closeTol,
        Func<IReadOnlyList<Point2D>> textAnchors)
    {
        if (all.Rings.Count == 0 || all.OpenChains.Count == 0 || all.OpenChains.Count > MaxOpenChains || all.OpenInside.All(inside => inside)) return all;
        // ainult lühikesed sirged ahelad tulevad üldse kõne alla; enne seda ei arvutata midagi
        var shortChains = Enumerable.Range(0, all.OpenChains.Count).Where(i => !all.OpenInside[i] && all.OpenChains[i].Count is 2 or 3
            && Enumerable.Range(1, all.OpenChains[i].Count - 1).All(k => Distance(all.OpenChains[i][k - 1], all.OpenChains[i][k]) >= 1)).ToList();
        if (shortChains.Count == 0) return all;
        IReadOnlyList<Point2D>? anchors = null;
        var outers = Enumerable.Range(0, all.Rings.Count).Where(i => all.Depth[i] == 0).Select(i => all.Rings[i])
            .Select(r => (Ring: r, MinX: r.Min(p => p.X), MaxX: r.Max(p => p.X), MinY: r.Min(p => p.Y), MaxY: r.Max(p => p.Y))).ToList();
        double NearestOuter(Point2D p, double limit)
        {
            double best = double.MaxValue;
            foreach (var o in outers)
            {
                if (p.X < o.MinX - limit || p.X > o.MaxX + limit || p.Y < o.MinY - limit || p.Y > o.MaxY + limit) continue;
                best = Math.Min(best, ToRing(o.Ring, p));
            }
            return best;
        }
        bool InsideAny(Point2D p) => outers.Any(o => p.X >= o.MinX && p.X <= o.MaxX && p.Y >= o.MinY && p.Y <= o.MaxY && Inside(o.Ring, p));
        bool NearOtherEnd(List<Point2D> chain, Point2D end, double limit)
        {
            for (int i = 0; i < all.OpenChains.Count; i++)
            {
                var other = all.OpenChains[i];
                if (ReferenceEquals(other, chain) || all.OpenInside[i] || other.Count < 2) continue;
                if (Distance(end, other[0]) <= limit || Distance(end, other[^1]) <= limit) return true;
            }
            return false;
        }
        var leaders = new List<List<Point2D>>();
        foreach (int index in shortChains)
        {
            ct.ThrowIfCancellationRequested();
            var chain = all.OpenChains[index];
            double length = Enumerable.Range(1, chain.Count - 1).Sum(k => Distance(chain[k - 1], chain[k]));
            bool first = NearestOuter(chain[0], Touch) <= Touch, last = NearestOuter(chain[^1], Touch) <= Touch;
            if (first && last) continue;                                                       // mõlemad otsad piiril: võib sulgeda kuju
            if (first || last)
            {
                // viide detailile: vaba ots ja vahepunkt on detailidest väljas ja servast selgelt eemal
                var ordered = first ? chain : Enumerable.Reverse(chain).ToList();
                var free = ordered[^1];
                double clear = Math.Max(5, 0.1 * length);
                if (ordered.Skip(1).Any(p => InsideAny(p) || NearestOuter(p, clear) <= clear)) continue;
                bool crosses = false;
                for (int k = 1; k < ordered.Count && !crosses; k++)
                    crosses = InsideAny(new Point2D((ordered[k - 1].X + ordered[k].X) / 2, (ordered[k - 1].Y + ordered[k].Y) / 2));
                if (crosses || NearOtherEnd(chain, free, 5)) continue;
                // joon, mis jätkab detaili serva (kõrvaldetaili ühine külg), ei ole viide: punkt 2 mm puutekohast tagasi on samuti piiril
                double firstLength = Distance(ordered[0], ordered[1]);
                var back = new Point2D(ordered[0].X - 2 * (ordered[1].X - ordered[0].X) / firstLength, ordered[0].Y - 2 * (ordered[1].Y - ordered[0].Y) / firstLength);
                if (NearestOuter(back, Touch) <= Touch) continue;
                // murdega joon, mille vaba ots pöörab detaili poole tagasi (sakk, lahtine kolmnurk), ei ole viide
                if (ordered.Count == 3 && NearestOuter(free, double.MaxValue) < NearestOuter(ordered[1], double.MaxValue) - 0.5) continue;
                // tekst vaba otsaga lõigu juures (riiul või noole saba)
                double shelf = Distance(ordered[^2], free), reach = Math.Min(60, Math.Max(5, 0.5 * shelf));
                anchors ??= textAnchors();
                if (!anchors.Any(a => ToSegment(ordered[^2], free, a) <= reach)) continue;
                leaders.Add(chain);
            }
            else if (chain.Count == 2 && length <= 150 && Math.Abs(chain[1].Y - chain[0].Y) <= 0.01 * length)
            {
                // tekstialune joon: üksik horisontaalne joon, ei puuduta detaili, teisi lahtisi otsi lähedal ei ole
                double clear = Math.Max(5, 0.5 * length);
                if (chain.Any(p => InsideAny(p) || NearestOuter(p, 2) <= 2) || InsideAny(new Point2D((chain[0].X + chain[1].X) / 2, (chain[0].Y + chain[1].Y) / 2))) continue;
                if (NearOtherEnd(chain, chain[0], clear) || NearOtherEnd(chain, chain[1], clear)) continue;
                // teine horisontaalne lahtine joon sama x-ulatusega: need on lati või pilu kaks külge, mitte tekstialused jooned
                double x0 = Math.Min(chain[0].X, chain[1].X), x1 = Math.Max(chain[0].X, chain[1].X);
                bool paired = false;
                for (int i = 0; i < all.OpenChains.Count && !paired; i++)
                {
                    var other = all.OpenChains[i];
                    if (ReferenceEquals(other, chain) || other.Count != 2 || Math.Abs(other[1].Y - other[0].Y) > 0.01 * Math.Max(1, Distance(other[0], other[1]))) continue;
                    paired = Math.Abs(Math.Min(other[0].X, other[1].X) - x0) <= 2 && Math.Abs(Math.Max(other[0].X, other[1].X) - x1) <= 2;
                }
                if (paired) continue;
                anchors ??= textAnchors();
                double reach = Math.Min(30, Math.Max(5, 0.3 * length));
                if (!anchors.Any(a => ToSegment(chain[0], chain[1], a) <= reach)) continue;
                leaders.Add(chain);
            }
            if (leaders.Count > MaxLeaders) return all;
        }
        if (leaders.Count == 0) return all;
        // lähtejooned, mis tervenisti nende ahelate peal on
        var paths = collector.Paths.Where(p => !p.Closed && p.Points.Count is 2 or 3 && leaders.Any(l => p.Points.All(q => ToChain(l, q) <= 0.05))).ToList();
        if (paths.Count == 0) return all;
        var taken = new HashSet<DxfPath>(paths);
        var rest = DxfContourBuilder.Build(collector.Paths.Where(p => !taken.Contains(p)).ToList(), ct, closeTol);
        // suletud kontuurid peavad jääma täpselt samaks ja lahtisi jooni detailist väljas peab jääma vähem
        double before = all.Rings.Sum(r => Math.Abs(DxfContourBuilder.SignedArea(r))), after = rest.Rings.Sum(r => Math.Abs(DxfContourBuilder.SignedArea(r)));
        if (rest.Rings.Count != all.Rings.Count || Math.Abs(before - after) > 1e-6 * Math.Max(before, 1)
            || rest.OpenInside.Count(inside => !inside) >= all.OpenInside.Count(inside => !inside) || rest.OpenInside.Count(inside => inside) != all.OpenInside.Count(inside => inside)) return all;
        collector.Paths.RemoveAll(taken.Contains);
        report.LeaderLines = leaders.Count;
        return rest;
    }

    private static double Distance(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double ToSegment(Point2D a, Point2D b, Point2D p)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        double t = l2 < 1e-18 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    private static double ToChain(List<Point2D> chain, Point2D p)
    {
        double best = double.MaxValue;
        for (int k = 1; k < chain.Count; k++) best = Math.Min(best, ToSegment(chain[k - 1], chain[k], p));
        return best;
    }

    private static double ToRing(List<Point2D> ring, Point2D p)
    {
        double best = double.MaxValue;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) best = Math.Min(best, ToSegment(ring[j], ring[i], p));
        return best;
    }

    private static bool Inside(List<Point2D> ring, Point2D p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y) && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) inside = !inside;
        return inside;
    }
}
