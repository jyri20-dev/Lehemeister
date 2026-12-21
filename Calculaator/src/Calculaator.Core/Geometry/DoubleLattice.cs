using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Jüri 03.11 (kiire nesting, ühe tüübi muster): topeltvõre – detail A nurgaga a ja detail B nurgaga b (tavaliselt a + 180°) ühe
/// üksusena, mida korratakse kahe võrevektoriga (TruTops „Free geometry” hammasrattal 90 tk 6000×2500 lehel: naabrite hambad mõlemas suunas
/// teineteise vahedes). Otsing lihtsustatud kontuuridega (iga päris tipp on lihtsustatust kuni tol kaugusel, seega kontrollvahe = vahe + 2·tol):
/// <list type="number">
/// <item>B koht A suhtes: suund ψ ümber A (jäme samm, siis täpsustus), B lükatakse kaugelt A poole kuni esimese kokkupuuteni;</item>
/// <item>esimene võrevektor u piki lehe telge (X või Y – read või veerud): lähim samm, mille juures üksus ja selle koopia ei ole liiga lähedal;</item>
/// <item>teine vektor v = s·e + h·n: iga küljenihke s kohta lähim reavahe h kõigi eelmise rea naabrite suhtes;</item>
/// <item>hinne: mitu detaili mahub lehele parima faasiga (servavaru sees), viigi korral väiksem pind |u × v|;</item>
/// <item>lehele: parim faas, servaribadesse üksikud detailid lubatud nurkadega.</item>
/// </list>
/// Võre kontrollitakse naabruses (kõik võrepunktid, mis ulatuvad), lehe kandidaadid päris kontuuridega kutsuja juures (validaator).
/// Katkestus (<c>ct</c>) lõpetab kohe; siis tulevad seni leitud mustrid.</summary>
public static class DoubleLattice
{
    /// <summary>Üks lehe muster: detailide nurgad ja ümbrise alumised vasakud nurgad (nagu <see cref="PartPlacement"/>) ning kirjeldus logisse.</summary>
    public sealed record Layout(List<(int Angle, double X, double Y)> Places, string Kind);

    /// <summary>Leht: mõõdud, servavaru ja vahe (kutsuja annab need koos kaare kõõlu varuga).</summary>
    public readonly record struct Sheet(double Width, double Height, double Margin, double Gap);

    private readonly record struct Member(NestGeometry.Shape Shape, double X, double Y);

    private sealed record Unit(Member[] Members, double Ux, double Uy, double Vx, double Vy, double Area, double Psi, bool AlongX, int A, int B)
    {
        /// <summary>Detaile lehel parima faasiga (<see cref="Fit"/>).</summary>
        public int Count { get; init; }

        /// <summary>Küljenihe rea sammu osana (0…1).</summary>
        public double Shift { get; init; }
    }

    /// <summary>Parem võre: rohkem detaile lehel, siis väiksem pind.</summary>
    private static bool Beats(Unit a, Unit? b) => b == null || a.Count > b.Count || a.Count == b.Count && a.Area < b.Area - 1e-9;

    /// <summary>Jämeda otsingu suundade arv ümber A (15°), küljenihete arv rea sammu kohta ja täpsustatavate jämedate võrede arv.</summary>
    private const int CoarseDirections = 24, Shifts = 10, Refined = 3;

    /// <summary>Mustrid paaridele (a, b): mitu parimat, kõige rohkem detaile esimesena. <paramref name="fillAngles"/>: lubatud nurgad servaribade
    /// üksikdetailidele. <paramref name="tol"/>: lihtsustuse tolerants (kontrollvahe = vahe + 2·tol).</summary>
    public static List<Layout> Patterns(Part part, IReadOnlyList<(int A, int B)> pairs, Sheet sheet, double tol, IReadOnlyList<int> fillAngles,
        CancellationToken ct)
    {
        var layouts = new List<Layout>();
        if (pairs.Count == 0) return layouts;
        double fineTol = Math.Max(0.05, tol), coarseTol = Math.Max(2, fineTol);
        var fine = new Dictionary<int, NestGeometry.Shape>();
        var coarse = new Dictionary<int, NestGeometry.Shape>();
        NestGeometry.Shape Simple(int angle, double t, Dictionary<int, NestGeometry.Shape> cache)
        {
            if (cache.TryGetValue(angle, out var s)) return s;
            var real = PartPlacement.Shape(part, angle, false, false, true, false);
            s = new NestGeometry.Shape(SolverOutline.SimplifyRings(real.Rings, t, out _), real.Width, real.Height);
            cache[angle] = s;
            return s;
        }
        double uw = sheet.Width - 2 * sheet.Margin, uh = sheet.Height - 2 * sheet.Margin;
        double coarseGap = sheet.Gap + 2 * coarseTol + 1e-3, fineGap = sheet.Gap + 2 * fineTol + 1e-3;
        var found = new List<Unit>();
        try
        {
            // Jäme otsing kõigile paaridele: kõik suunad, mõlemad teljed (lehe hinne jämedate kontuuridega – ainult järjestuseks). Paaril a / a + 180°
            // annab suund ψ + 180° sama üksuse pööratult poole pöörde võrra – sama võre, sama hinne lehel: ainult ψ ∈ [0°, 180°).
            var rough = new List<Unit>();
            foreach (var (a, b) in pairs)
            {
                ct.ThrowIfCancellationRequested();
                var ra = PartPlacement.Shape(part, a, false, false, true, false);
                var rb = PartPlacement.Shape(part, b, false, false, true, false);
                if (Math.Max(ra.Width, rb.Width) > uw + 1e-9 || Math.Max(ra.Height, rb.Height) > uh + 1e-9) continue;
                var ca = Simple(a, coarseTol, coarse); var cb = Simple(b, coarseTol, coarse);
                int directions = ((b - a) % 360 + 360) % 360 == 180 ? CoarseDirections / 2 : CoarseDirections;
                foreach (bool alongX in new[] { true, false })
                    for (int k = 0; k < directions; k++)
                        if (Search(ca, cb, a, b, 360.0 * k / CoarseDirections, alongX, coarseGap, sheet, true, null, ct) is { } u) rough.Add(u);
            }
            // Täpsustus: parimad jämedad täpsete kontuuridega, ψ samm poolitades; jäme hinne, mis jääb leitust selgelt maha, ei ole täpsustamist väärt.
            foreach (var start in rough.OrderByDescending(u => u.Count).ThenBy(u => u.Area).Take(Refined))
            {
                ct.ThrowIfCancellationRequested();
                if (found.Count > 0 && start.Count < 0.97 * found.Max(u => u.Count)) continue;
                var fa = Simple(start.A, fineTol, fine); var fb = Simple(start.B, fineTol, fine);
                var best = Search(fa, fb, start.A, start.B, start.Psi, start.AlongX, fineGap, sheet, false, start.Shift, ct);
                double psi = start.Psi;
                for (double step = 4; step > 0.9; step /= 2)
                    foreach (double cand in new[] { psi - step, psi + step })
                        if (Search(fa, fb, start.A, start.B, cand, start.AlongX, fineGap, sheet, false, (best ?? start).Shift, ct) is { } u && Beats(u, best))
                        {
                            best = u;
                            psi = cand;
                        }
                if (best != null && Holds(best, fineGap, ct)) found.Add(best);
            }
        }
        catch (OperationCanceledException) { /* Stopp või ajapiir: seni leitud võred */ }
        // Lehele: iga leitud võre parima faasiga, servad üksikdetailidega (ka katkestuse järel – aritmeetika ja mõned kontrollid; servatäide katkeb ise).
        foreach (var unit in found.OrderByDescending(u => u.Count).ThenBy(u => u.Area).Take(3))
        {
            var places = Place(unit, sheet, out _);
            if (places.Count == 0) continue;
            try { FillEdges(places, sheet, fillAngles, a => Simple(a, fineTol, fine), fineGap, ct); }
            catch (OperationCanceledException) { }
            layouts.Add(new(places.Select(p => (p.Angle, p.X, p.Y)).ToList(),
                FormattableString.Invariant($"double lattice {unit.A}°/{unit.B}° {(unit.AlongX ? "rows" : "columns")}")));
        }
        return layouts.OrderByDescending(l => l.Places.Count).ToList();
    }

    /// <summary>Kas üksus ja nihutatud üksus on lähemal kui <paramref name="gap"/>.</summary>
    private static bool Clash(Member[] u, double ox, double oy, double gap, CancellationToken ct)
    {
        foreach (var p in u)
            foreach (var q in u)
                if (NestGeometry.Conflicts(p.Shape, p.X, p.Y, q.Shape, q.X + ox, q.Y + oy, gap, ct)) return true;
        return false;
    }

    /// <summary>Väikseim t ∈ [lo, far], mille juures pole põrget, tulles kaugelt (<paramref name="far"/>, peab olema vaba) sammuga alla ja poolitades
    /// viimase vaba ja esimese põrkava vahel (täpsusega <paramref name="precision"/>).</summary>
    private static double Least(Func<double, bool> clash, double lo, double far, double step, double precision)
    {
        double free = far;
        while (true)
        {
            double next = Math.Max(lo, free - step);
            if (clash(next))
            {
                double bad = next;
                while (free - bad > precision) { double mid = (bad + free) / 2; if (clash(mid)) bad = mid; else free = mid; }
                return free;
            }
            free = next;
            if (free <= lo) return lo;
        }
    }

    /// <summary>Üks võre: B suunas ψ A-st kokkupuuteni, u piki telge, iga küljenihke lähim reavahe; parim lehe hinde järgi. Null, kui midagi ei
    /// leitud.</summary>
    /// <param name="coarse">Jäme otsing (ainult järjestuseks): suurem samm ja 0,5 mm täpsus; täpne: väiksem samm, 0,01 mm.</param>
    /// <param name="shiftHint">Täpsustusel jämeda otsingu küljenihe rea sammu osana: nihked ainult selle ümber.</param>
    private static Unit? Search(NestGeometry.Shape sa, NestGeometry.Shape sb, int a, int b, double psiDeg, bool alongX, double gap, Sheet sheet,
        bool coarse, double? shiftHint, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        double size = Math.Max(Math.Max(sa.Width, sa.Height), Math.Max(sb.Width, sb.Height)), step = Math.Max(1, (coarse ? 0.07 : 0.05) * size);
        double precision = coarse ? 0.5 : 0.01;
        double psi = psiDeg * Math.PI / 180, cx = Math.Cos(psi), cy = Math.Sin(psi);
        double ox = sa.Width / 2 - sb.Width / 2, oy = sa.Height / 2 - sb.Height / 2;
        // B kaugelt A poole: alustatakse ümbritsevate ringide kokkupuutest.
        double reach = (Math.Sqrt(sa.Width * sa.Width + sa.Height * sa.Height) + Math.Sqrt(sb.Width * sb.Width + sb.Height * sb.Height)) / 2 + gap + 1;
        double t = Least(t => NestGeometry.Conflicts(sa, 0, 0, sb, ox + t * cx, oy + t * cy, gap, ct), 0, reach, step, precision);
        var members = new[] { new Member(sa, 0, 0), new Member(sb, ox + t * cx, oy + t * cy) };
        // Üksuse ulatus telje (e) ja risti (n) suunas.
        double minE = members.Min(m => alongX ? m.X : m.Y), maxE = members.Max(m => alongX ? m.X + m.Shape.Width : m.Y + m.Shape.Height);
        double minN = members.Min(m => alongX ? m.Y : m.X), maxN = members.Max(m => alongX ? m.Y + m.Shape.Height : m.X + m.Shape.Width);
        double extE = maxE - minE, extN = maxN - minN;
        (double X, double Y) At(double e, double n) => alongX ? (e, n) : (n, e);
        // u: alustatakse ühe detaili laiusest (lähemal põrkavad üksuse samad detailid alati).
        double ux = Least(d => { var (x, y) = At(d, 0); return Clash(members, x, y, gap, ct); }, 0, extE + gap + 1, step, precision);
        if (ux <= 1e-6) return null;
        { var (x, y) = At(2 * ux, 0); if (Clash(members, x, y, gap, ct)) return null; }
        var (uX, uY) = At(ux, 0);
        double RowStep(double s)
        {
            // Kõik eelmise rea koopiad, mis ulatuvad: s + k·ux ∈ [−extE − gap, extE + gap].
            int k0 = (int)Math.Floor((-extE - gap - s) / ux), k1 = (int)Math.Ceiling((extE + gap - s) / ux);
            return Least(h =>
            {
                for (int k = k0; k <= k1; k++)
                {
                    var (x, y) = At(s + k * ux, h);
                    if (Clash(members, x, y, gap, ct)) return true;
                }
                return false;
            }, 0, extN + gap + 1, step, precision);
        }
        Unit? best = null;
        Unit? Try(double s)
        {
            double h = RowStep(s);
            if (!(h > 1e-6)) return null;
            var (vX, vY) = At(s, h);
            var u = new Unit(members, uX, uY, vX, vY, ux * h, psiDeg, alongX, a, b) { Shift = s / ux - Math.Floor(s / ux) };
            return u with { Count = Fit(u, sheet) };
        }
        double bestS = 0;
        var shifts = shiftHint is { } hint ? new[] { -1, 0, 1 }.Select(i => ux * (hint + (double)i / Shifts)) : Enumerable.Range(0, Shifts).Select(i => ux * i / Shifts);
        foreach (double s in shifts)
            if (Try(s) is { } u && Beats(u, best)) { best = u; bestS = s; }
        for (double d = ux / Shifts / 2; !coarse && d > ux / Shifts / 5; d /= 2)
            foreach (double s in new[] { bestS - d, bestS + d })
                if (Try(s) is { } u && Beats(u, best)) { best = u; bestS = s; }
        return best;
    }

    /// <summary>Võre naabruse kontroll: iga võrepunkt i·u + j·v (poolruum j ≥ 0), mille üksus ulatub, ei ole liiga lähedal.</summary>
    private static bool Holds(Unit u, double gap, CancellationToken ct)
    {
        double ext = u.Members.Max(m => Math.Max(m.X + m.Shape.Width, m.Y + m.Shape.Height)) - u.Members.Min(m => Math.Min(m.X, m.Y)) + gap;
        double ul = Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy), h = u.Area / ul;
        int J = (int)Math.Ceiling(ext / h) + 1, I = (int)Math.Ceiling((ext + J * Math.Sqrt(u.Vx * u.Vx + u.Vy * u.Vy)) / ul) + 1;
        for (int j = 0; j <= J; j++)
            for (int i = -I; i <= I; i++)
            {
                if (j == 0 && i <= 0) continue;
                double ox = i * u.Ux + j * u.Vx, oy = i * u.Uy + j * u.Vy;
                if (Math.Abs(ox) > ext || Math.Abs(oy) > ext) continue;
                if (Clash(u.Members, ox, oy, gap, ct)) return false;
            }
        return true;
    }

    private readonly record struct Placed(int Angle, NestGeometry.Shape Shape, double X, double Y);

    /// <summary>Faaside arv ühe võreraku sees telje suunas ja risti.</summary>
    private const int PhasesE = 12, PhasesN = 6;

    /// <summary>Mitu üksuse liiget mahub servavaru sisse parima faasiga.</summary>
    private static int Fit(Unit u, Sheet sheet)
    {
        int best = 0;
        for (int pe = 0; pe < PhasesE; pe++)
            for (int pn = 0; pn < PhasesN; pn++)
                best = Math.Max(best, Lay(u, sheet, pe, pn, null));
        return best;
    }

    /// <summary>Võre lehele parima faasiga, tervikuna lehe vasakusse alumisse nurka.</summary>
    private static List<Placed> Place(Unit u, Sheet sheet, out int count)
    {
        int bestE = 0, bestN = 0;
        count = -1;
        for (int pe = 0; pe < PhasesE; pe++)
            for (int pn = 0; pn < PhasesN; pn++)
            {
                int c = Lay(u, sheet, pe, pn, null);
                if (c > count) { count = c; bestE = pe; bestN = pn; }
            }
        var list = new List<Placed>();
        Lay(u, sheet, bestE, bestN, list);
        if (list.Count == 0) return list;
        // Tervikuna alguse nurka (vasak alumine; muud nurgad teeb lehe nurka lükkamine): nihe servavaru poole hoiab iga vahe ja servavaru.
        double dx = list.Min(p => p.X) - sheet.Margin, dy = list.Min(p => p.Y) - sheet.Margin;
        return list.Select(p => p with { X = p.X - Math.Max(0, dx), Y = p.Y - Math.Max(0, dy) }).ToList();
    }

    /// <summary>Võre faasiga (pe, pn) lehele: loendab (ja lisab <paramref name="into"/>, kui antud) servavaru sisse jäävad liikmed.</summary>
    private static int Lay(Unit u, Sheet sheet, int pe, int pn, List<Placed>? into)
    {
        const double eps = 1e-9;
        double m = sheet.Margin, W = sheet.Width, H = sheet.Height;
        double minX = double.MaxValue, minY = double.MaxValue, ext = 0;
        foreach (var p in u.Members) { minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); }
        foreach (var p in u.Members) ext = Math.Max(ext, Math.Max(p.X + p.Shape.Width - minX, p.Y + p.Shape.Height - minY));
        double ul = Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy), h = u.Area / ul;
        bool alongX = u.AlongX;
        double lenE = alongX ? W : H, lenN = alongX ? H : W;
        double phE = ul * pe / PhasesE, phN = h * pn / PhasesN;
        double baseX = m - minX + (alongX ? phE : phN), baseY = m - minY + (alongX ? phN : phE);
        double vE = alongX ? u.Vx : u.Vy;
        int jMax = (int)Math.Ceiling(lenN / h) + 1, count = 0;
        for (int j = -(int)Math.Ceiling(ext / h) - 1; j <= jMax; j++)
        {
            double shiftE = j * vE;
            if (into == null)
            {
                // Only counting: u lies along the axis, so in row j each member's cross position is fixed and its copies along the axis form an
                // interval of i – counted at once.
                for (int k = 0; k < u.Members.Length; k++)
                {
                    var p = u.Members[k];
                    double e0 = (alongX ? baseX + p.X : baseY + p.Y) + shiftE, n0 = (alongX ? baseY + j * u.Vy + p.Y : baseX + j * u.Vx + p.X);
                    double wE = alongX ? p.Shape.Width : p.Shape.Height, wN = alongX ? p.Shape.Height : p.Shape.Width;
                    if (n0 < m - eps || n0 + wN > lenN - m + eps) continue;
                    long lo = (long)Math.Ceiling((m - eps - e0) / ul), hi = (long)Math.Floor((lenE - m + eps - wE - e0) / ul);
                    if (hi >= lo) count += (int)(hi - lo + 1);
                }
                continue;
            }
            int i0 = (int)Math.Floor((-ext - shiftE) / ul) - 1, i1 = (int)Math.Ceiling((lenE - shiftE) / ul) + 1;
            for (int i = i0; i <= i1; i++)
            {
                double ox = baseX + i * u.Ux + j * u.Vx, oy = baseY + i * u.Uy + j * u.Vy;
                for (int k = 0; k < u.Members.Length; k++)
                {
                    var p = u.Members[k];
                    double x = ox + p.X, y = oy + p.Y;
                    if (x < m - eps || y < m - eps || x + p.Shape.Width > W - m + eps || y + p.Shape.Height > H - m + eps) continue;
                    count++;
                    into.Add(new(k == 0 ? u.A : u.B, p.Shape, x, y));
                }
            }
        }
        return count;
    }

    /// <summary>Servaribad: üksikdetailid lubatud nurkadega lehe servade vastu (10 mm sammuga), kui need ei ole ühegi paigutatud detailiga liiga
    /// lähedal. Lisab otse <paramref name="placed"/> loendisse.</summary>
    private static void FillEdges(List<Placed> placed, Sheet sheet, IReadOnlyList<int> angles, Func<int, NestGeometry.Shape> shapeOf, double gap,
        CancellationToken ct)
    {
        double m = sheet.Margin, W = sheet.Width, H = sheet.Height;
        const double step = 10;
        bool Free(NestGeometry.Shape s, double x, double y)
        {
            // Eelvalik (ainult kiiruseks, võib mõne võimaliku koha vahele jätta): ümbriste keskmised pooled kattuvad = ei sobi.
            foreach (var p in placed)
                if (Math.Abs(p.X + p.Shape.Width / 2 - x - s.Width / 2) < (p.Shape.Width + s.Width) / 4
                    && Math.Abs(p.Y + p.Shape.Height / 2 - y - s.Height / 2) < (p.Shape.Height + s.Height) / 4) return false;
            foreach (var p in placed)
            {
                if (p.X > x + s.Width + gap || x > p.X + p.Shape.Width + gap || p.Y > y + s.Height + gap || y > p.Y + p.Shape.Height + gap) continue;
                if (NestGeometry.Conflicts(s, x, y, p.Shape, p.X, p.Y, gap, ct)) return false;
            }
            return true;
        }
        foreach (int a in angles)
        {
            ct.ThrowIfCancellationRequested();
            var s = shapeOf(a);
            if (s.Width > W - 2 * m + 1e-9 || s.Height > H - 2 * m + 1e-9) continue;
            double xr = W - m - s.Width, yt = H - m - s.Height;
            var spots = new List<(double X, double Y)>();
            for (double y = m; y <= yt + 1e-9; y += step) { spots.Add((xr, y)); spots.Add((m, y)); }
            for (double x = m; x <= xr + 1e-9; x += step) { spots.Add((x, yt)); spots.Add((x, m)); }
            spots.Add((xr, yt));
            foreach (var (x, y) in spots)
                if (Free(s, x, y)) placed.Add(new(a, s, x, y));
        }
    }
}
