using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>
/// Jüri 18.11 (P-RL-005.DXF: perforeeritud leht 1209 × 1637 mm, 21 513 ava Ø6, 624 614 tippu): nestingu lõuendil ja lehe pisipildil
/// joonistatakse ainult see, mis ekraanil näha on. Varem läks iga paigutatud detail lõuendile kõigi kontuuridega (21 531 kujundit ühes
/// EvenOdd-täitega teekonnas, igal hiire liigutusel uuesti ehitatud tabamuse kontrolliks) – WPF-i joonistus jäi seisma või programm suleti.
/// <list type="bullet">
/// <item>Kontuur, mis on ekraanil alla <see cref="MinRingPx"/> px, jäetakse joonisest välja (seda poleks nagunii näha).</item>
/// <item>Väike kontuur (alla <see cref="FullDetailPx"/> px) joonistatakse vähemate tippudega – 2 px ava on 4 tipuga sama ring.</item>
/// <item>Lehe kohta on piir (<see cref="MaxRingsPerSheet"/> kontuuri, <see cref="MaxVerticesPerSheet"/> tippu): üle selle jäävad joonisele
///   suuremad kontuurid (detaili välisserv alati), väikseimad avad peidetakse. Suumides tulevad avad tagasi.</item>
/// </list>
/// Ainult joonis: nesting, kontroll, lõikeaeg, eksport (DXF/PDF/XML) ja kaal kasutavad alati kõiki kontuure.
/// </summary>
public static class CanvasDetail
{
    /// <summary>Väiksem kontuur (ümbritseva kasti pikem külg ekraanil) jääb joonisest välja.</summary>
    public const double MinRingPx = 0.8;
    /// <summary>Alates sellest suurusest joonistatakse kontuur kõigi tippudega.</summary>
    public const double FullDetailPx = 24;
    /// <summary>Nestingu lõuendi ühe lehe kontuuride piir (kõik detailid kokku).</summary>
    public const int MaxRingsPerSheet = 6000;
    /// <summary>Nestingu lõuendi ühe lehe tippude piir (kõik detailid kokku).</summary>
    public const int MaxVerticesPerSheet = 150_000;
    /// <summary>Lehe pisipildi piirid (76 × 48 px kaart).</summary>
    public const int MaxThumbnailRings = 1500;
    public const int MaxThumbnailVertices = 30_000;

    /// <param name="Rings">Joonistatavad kontuurid (algses järjekorras; väikesed võivad olla vähemate tippudega).</param>
    /// <param name="Hidden">Joonisest välja jäetud kontuurid (liiga väikesed või üle piiri).</param>
    /// <param name="Simplified">Vähemate tippudega joonistatud kontuurid.</param>
    public sealed record Result(List<List<Point2D>> Rings, int Hidden, int Simplified)
    {
        /// <summary>Nähtavast alast (<c>visibleMm</c>) väljas olevad kontuurid – neid ei joonistata ega loeta peidetuks (kerimisel joonistatakse uuesti).</summary>
        public int Offscreen { get; init; }
    }

    /// <summary>Ühe detaili osa lehe piirist: kui lehe kõik kontuurid mahuvad piiri sisse, siis piiranguta; muidu kontuuride ja tippude
    /// arvu järgi proportsionaalselt (vähemalt 16 kontuuri ja 2000 tippu, et detaili kuju jääks alati näha).</summary>
    public static (int MaxRings, int MaxVertices) PartBudget(int partRings, int partVertices, int sheetRings, int sheetVertices,
        int maxRingsPerSheet = MaxRingsPerSheet, int maxVerticesPerSheet = MaxVerticesPerSheet)
    {
        int rings = sheetRings <= maxRingsPerSheet ? int.MaxValue
            : Math.Max(16, (int)((long)maxRingsPerSheet * Math.Max(0, partRings) / Math.Max(1, sheetRings)));
        int vertices = sheetVertices <= maxVerticesPerSheet ? int.MaxValue
            : Math.Max(2000, (int)((long)maxVerticesPerSheet * Math.Max(0, partVertices) / Math.Max(1, sheetVertices)));
        return (rings, vertices);
    }

    /// <summary>Valib detaili kontuuridest joonistatavad (<paramref name="pxPerMm"/> = ekraani pikslit millimeetri kohta). Suurim kontuur
    /// (detaili välisserv) jääb alati täielikult joonisele; teised suuruse järgi kahanevalt, kuni piirid lubavad. <paramref name="visibleMm"/>
    /// (lehe koordinaatides): sellest väljas olevad kontuurid jäetakse vahele ja piir kehtib ainult nähtavatele – suumides tulevad avad tagasi.</summary>
    public static Result Select(IReadOnlyList<IReadOnlyList<Point2D>> rings, double pxPerMm, int maxRings = int.MaxValue,
        int maxVertices = int.MaxValue, double minPx = MinRingPx, (double MinX, double MinY, double MaxX, double MaxY)? visibleMm = null,
        (double MinX, double MinY, double MaxX, double MaxY)? focusMm = null)
    {
        if (rings.Count == 0) return new(new List<List<Point2D>>(), 0, 0);
        if (!(pxPerMm > 0) || double.IsInfinity(pxPerMm)) pxPerMm = 1;
        var box = new (double MinX, double MinY, double MaxX, double MaxY)[rings.Count];
        var size = new double[rings.Count];
        for (int i = 0; i < rings.Count; i++)
        {
            box[i] = RingBoxIndex.BoxOf(rings[i]);
            size[i] = rings[i].Count == 0 ? 0 : Math.Max(box[i].MaxX - box[i].MinX, box[i].MaxY - box[i].MinY) * pxPerMm;
        }

        static bool Meets((double MinX, double MinY, double MaxX, double MaxY) b, (double MinX, double MinY, double MaxX, double MaxY)? v)
            => v is not { } w || !(b.MaxX < w.MinX || b.MinX > w.MaxX || b.MaxY < w.MinY || b.MinY > w.MaxY);
        // Välisserv (suurim) esimesena; siis ekraanil (focusMm) olevad enne varuala omi – piir kulub kõigepealt sellele, mida näha on.
        var valid = Enumerable.Range(0, rings.Count).Where(i => rings[i].Count >= 3).ToList();
        int outer = valid.Count == 0 ? -1 : valid.OrderByDescending(i => size[i]).ThenBy(i => i).First();
        var order = valid.Where(i => i != outer).OrderByDescending(i => Meets(box[i], focusMm)).ThenByDescending(i => size[i]).ThenBy(i => i).ToList();
        if (outer >= 0) order.Insert(0, outer);
        var kept = new SortedDictionary<int, List<Point2D>>();
        int hidden = rings.Count - order.Count, simplified = 0, vertices = 0, offscreen = 0;
        bool full = false;
        for (int k = 0; k < order.Count; k++)
        {
            int i = order[k];
            var ring = rings[i];
            if (k == 0)
            {
                kept[i] = ring.ToList();   // välisserv alati täies detailis
                vertices += ring.Count;
                continue;
            }
            if (visibleMm is { } v && (box[i].MaxX < v.MinX || box[i].MinX > v.MaxX || box[i].MaxY < v.MinY || box[i].MinY > v.MaxY)) { offscreen++; continue; }
            bool seen = Meets(box[i], focusMm);   // peidetuks loetakse ainult ekraanil olevaid (märkus „N ava siin vaates peidetud”)
            if (full || size[i] < minPx) { if (seen) hidden++; continue; }
            // Kolmnurk (3 tippu) jääb kolmnurgaks: alampiir ei tohi ületada tippude arvu (Math.Clamp viskaks erindi).
            int target = size[i] >= FullDetailPx ? ring.Count : Math.Clamp((int)Math.Ceiling(size[i] * 1.5), Math.Min(4, ring.Count), ring.Count);
            if (kept.Count + 1 > maxRings || vertices + target > maxVertices) { full = true; if (seen) hidden++; continue; }
            kept[i] = target >= ring.Count ? ring.ToList() : Decimate(ring, target);
            if (target < ring.Count) simplified++;
            vertices += target;
        }
        return new(kept.Values.ToList(), hidden, simplified) { Offscreen = offscreen };
    }

    /// <summary>Ümbritseva kasti pikem külg (mm).</summary>
    public static double ExtentMm(IReadOnlyList<Point2D> ring)
    {
        if (ring.Count == 0) return 0;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in ring)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }
        return Math.Max(maxX - minX, maxY - minY);
    }

    /// <summary>Ühtlaselt valitud <paramref name="target"/> tippu (esimene alati kaasas).</summary>
    private static List<Point2D> Decimate(IReadOnlyList<Point2D> ring, int target)
    {
        var result = new List<Point2D>(target);
        double step = (double)ring.Count / target;
        for (int j = 0; j < target; j++) result.Add(ring[Math.Min(ring.Count - 1, (int)(j * step))]);
        return result;
    }
}
