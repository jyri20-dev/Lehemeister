using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Jüri 02.11: lihtsustatud kontuurid AINULT nesting-mootori sisendiks. DXF-i kaared on tükeldatud 0,02 mm kõõluveaga
/// (CurveTessellation), nii et 18 kaarest koosnev 422 × 414 mm hammasratas on 513 tippu; mootori aeg kasvab tippude × eksemplaride
/// arvuga ja 143 eksemplari ei saanud 14,5 s jooksul ühtki paigutust. Lihtsustus (ahne või Douglas–Peucker, kumb jätab vähem tippe; 0,25 mm
/// juures 514 → 154 tippu) jätab alles ainult osa kontuuri ENDA tippudest
/// (sama järjekord, sama suund, sama koordinaadistik), nii et iga algne tipp ja serv on lihtsustatud kontuurist kuni
/// <c>tol</c> kaugusel. Seepärast annab mootorile vahe <c>gap + 2·tol</c> ja servavaru <c>margin + tol</c> pärisdetailidele
/// vähemalt <c>gap</c> ja <c>margin</c> – ka detailile, mis on teise detaili avas (ava piir nihkub samuti kuni <c>tol</c>).
/// Paigutus loetakse ja kontrollitakse alati pärisgeomeetriaga; lihtsustus muudab ainult mootori sisendit.</summary>
public static class SolverOutline
{
    /// <summary>Suletud kontuur lihtsustatud: algse kontuuri tippude alamhulk samas järjekorras; iga eemaldatud tipp on teda asendavast
    /// lõigust kuni <paramref name="tol"/> kaugusel (seega ka iga algne serv). <see cref="SimplifyGreedy"/> või <see cref="SimplifyDouglasPeucker"/>,
    /// kumb jätab vähem tippe. Vähem kui 5 tipuga, mittepositiivse tolerantsiga või kui alles jääks alla 3 tipu, tuleb tagasi algne loend ise.</summary>
    public static IReadOnlyList<Point2D> Simplify(IReadOnlyList<Point2D> ring, double tol)
    {
        var greedy = SimplifyGreedy(ring, tol);
        var dp = SimplifyDouglasPeucker(ring, tol);
        return greedy.Count <= dp.Count ? greedy : dp;
    }

    /// <summary>Ahne variant: tipust i ulatub lõik nii kaugele (tipuni j), kui kõik vahepealsed tipud jäävad lõigust kuni <paramref name="tol"/>
    /// kaugusele. Tihedalt tükeldatud kaarel ligikaudu minimaalne (Douglas–Peucker jagab ahela pooleks ja jätab kuni kaks korda rohkem tippe).</summary>
    public static IReadOnlyList<Point2D> SimplifyGreedy(IReadOnlyList<Point2D> ring, double tol)
    {
        int n = ring.Count;
        if (n < 5 || !(tol > 0) || !double.IsFinite(tol)) return ring;
        double tol2 = tol * tol;
        var result = new List<Point2D>();
        int i = 0;
        while (i < n)
        {
            result.Add(ring[i]);
            int j = i + 2, last = i + 1;
            // Pikim lõik i → j (j ≤ n, n = tipp 0), mille kõik vahepealsed tipud on tolerantsi piires; ahel pikemaks kui MaxRun ei lähe.
            for (; j <= n && j - i <= MaxRun; j++)
            {
                var a = ring[i]; var b = ring[j % n];
                bool ok = true;
                for (int k = i + 1; k < j && ok; k++) ok = SegmentDistanceSquared(ring[k], a, b) <= tol2;
                if (!ok) break;
                last = j;
            }
            i = last;
        }
        if (result.Count < 3 || result.Count == n) return ring;
        return result;
    }

    /// <summary>Ahne lõigu pikim ahel (tippe): piirab tööd väga pikkadel sirgetel ahelatel.</summary>
    private const int MaxRun = 4096;

    /// <summary>Douglas–Peucker suletud kontuuril (ankrud: tipp 0 ja sellest kõige kaugem tipp).</summary>
    public static IReadOnlyList<Point2D> SimplifyDouglasPeucker(IReadOnlyList<Point2D> ring, double tol)
    {
        int n = ring.Count;
        if (n < 5 || !(tol > 0) || !double.IsFinite(tol)) return ring;
        // Ankrud: tipp 0 ja sellest kõige kaugem tipp – kaks ahelat, mis kokku katavad kogu kontuuri.
        int far = 0;
        double best = -1;
        for (int i = 1; i < n; i++)
        {
            double d = Sq(ring[i].X - ring[0].X) + Sq(ring[i].Y - ring[0].Y);
            if (d > best) { best = d; far = i; }
        }
        if (far == 0 || best <= 0) return ring;
        var keep = new bool[n];
        keep[0] = keep[far] = true;
        double tol2 = tol * tol;
        var stack = new Stack<(int From, int To)>();
        stack.Push((0, far));
        stack.Push((far, n)); // indeks n = tipp 0 (kontuur on suletud)
        while (stack.Count > 0)
        {
            var (from, to) = stack.Pop();
            if (to - from < 2) continue;
            var a = ring[from];
            var b = ring[to % n];
            int worst = -1;
            double worstD = tol2;
            for (int k = from + 1; k < to; k++)
            {
                double d = SegmentDistanceSquared(ring[k], a, b);
                if (d > worstD) { worstD = d; worst = k; }
            }
            if (worst < 0) continue;
            keep[worst] = true;
            stack.Push((from, worst));
            stack.Push((worst, to));
        }
        int count = keep.Count(k => k);
        if (count < 3 || count == n) return ring;
        var result = new List<Point2D>(count);
        for (int i = 0; i < n; i++) if (keep[i]) result.Add(ring[i]);
        return result;
    }

    /// <summary>Ühe detaili kõik kontuurid (välis-, ava- ja saarekontuurid) lihtsustatud koos. Kontuur, mis muudaks suunda (pindala märki) või
    /// pindala rohkem kui <c>tol × ümbermõõt</c> (geomeetriliselt võimatu – ainult kaitse), jääb algseks, teised lihtsustatakse edasi (ülevaatus
    /// 02.11: varem langes 5 % piiri tõttu kogu detail välja, nt iga ava r ≤ 3,5 mm juures 0,25 mm tolerantsiga; pindala piir pole ohutuse
    /// jaoks vajalik – ohutuse annab Hausdorffi kaugus ≤ tol). Kui mõni lihtsustatud kontuur lõikub või puutub iseennast või teist kontuuri,
    /// tuleb tagasi algne loend (<paramref name="changed"/> = false): mootor saab siis sama sisendi nagu enne.</summary>
    public static List<List<Point2D>> SimplifyRings(List<List<Point2D>> rings, double tol, out bool changed)
    {
        changed = false;
        if (!(tol > 0) || rings.Count == 0) return rings;
        var result = new List<List<Point2D>>(rings.Count);
        foreach (var ring in rings)
        {
            var simple = Simplify(ring, tol);
            if (ReferenceEquals(simple, ring)) { result.Add(ring); continue; }
            double before = NestGeometry.Area(ring), after = NestGeometry.Area(simple), perimeter = 0;
            for (int i = 0; i < ring.Count; i++)
                perimeter += Math.Sqrt(Sq(ring[(i + 1) % ring.Count].X - ring[i].X) + Sq(ring[(i + 1) % ring.Count].Y - ring[i].Y));
            if (Math.Sign(before) != Math.Sign(after) || Math.Abs(after - before) > tol * perimeter + 1e-9) { result.Add(ring); continue; }
            result.Add(simple as List<Point2D> ?? simple.ToList());
            changed = true;
        }
        if (!changed) return rings;
        if (Crossing(result)) { changed = false; return rings; }
        return result;
    }

    /// <summary>Suurim kaugus algse kontuuri tipust lihtsustatud kontuuri servani (kontroll ja testid).</summary>
    public static double Deviation(IReadOnlyList<Point2D> original, IReadOnlyList<Point2D> simplified)
    {
        double worst = 0;
        int m = simplified.Count;
        foreach (var p in original)
        {
            double nearest = double.MaxValue;
            for (int i = 0; i < m; i++)
                nearest = Math.Min(nearest, SegmentDistanceSquared(p, simplified[i], simplified[(i + 1) % m]));
            worst = Math.Max(worst, nearest);
        }
        return Math.Sqrt(worst);
    }

    /// <summary>Kas kaks mitte-naaberserva (sama või eri kontuuridel) lõikuvad või puutuvad. Servad sorditakse X järgi, iga serva
    /// võrreldakse ainult nendega, mille X-vahemik kattub.</summary>
    public static bool Crossing(IReadOnlyList<IReadOnlyList<Point2D>> rings)
    {
        var edges = new List<(int Ring, int Index, double MinX, double MaxX)>();
        for (int r = 0; r < rings.Count; r++)
        {
            var ring = rings[r];
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % ring.Count];
                edges.Add((r, i, Math.Min(a.X, b.X), Math.Max(a.X, b.X)));
            }
        }
        edges.Sort((p, q) => p.MinX.CompareTo(q.MinX));
        for (int e = 0; e < edges.Count; e++)
        {
            var (ra, ia, _, maxX) = edges[e];
            var ringA = rings[ra];
            int na = ringA.Count;
            Point2D a1 = ringA[ia], a2 = ringA[(ia + 1) % na];
            for (int f = e + 1; f < edges.Count && edges[f].MinX <= maxX + Eps; f++)
            {
                var (rb, ib, _, _) = edges[f];
                if (ra == rb && (ib == (ia + 1) % na || ia == (ib + 1) % na)) continue; // naabrid jagavad tippu
                var ringB = rings[rb];
                if (SegmentsTouch(a1, a2, ringB[ib], ringB[(ib + 1) % ringB.Count])) return true;
            }
        }
        return false;
    }

    private const double Eps = 1e-9;

    private static double Sq(double v) => v * v;

    private static double SegmentDistanceSquared(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
        double t = len <= 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
        return Sq(p.X - (a.X + t * dx)) + Sq(p.Y - (a.Y + t * dy));
    }

    private static double Cross(Point2D a, Point2D b, Point2D c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    /// <summary>Lõigud lõikuvad või puutuvad (ka otspunkti või kollineaarse kattuvusega), tolerantsiga <see cref="Eps"/>.</summary>
    private static bool SegmentsTouch(Point2D p1, Point2D p2, Point2D q1, Point2D q2)
    {
        double d1 = Cross(p1, p2, q1), d2 = Cross(p1, p2, q2), d3 = Cross(q1, q2, p1), d4 = Cross(q1, q2, p2);
        if (((d1 > Eps && d2 < -Eps) || (d1 < -Eps && d2 > Eps)) && ((d3 > Eps && d4 < -Eps) || (d3 < -Eps && d4 > Eps))) return true;
        const double touch = Eps * Eps;
        return SegmentDistanceSquared(q1, p1, p2) <= touch || SegmentDistanceSquared(q2, p1, p2) <= touch
            || SegmentDistanceSquared(p1, q1, q2) <= touch || SegmentDistanceSquared(p2, q1, q2) <= touch;
    }
}
