using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>2.7.31 (kiri p 3.1): detailide ladumise suund. <see cref="Auto"/> = senine: piki lehe pikka külge (laial lehel veergudena alt üles ja
/// siis paremale – TruTopsis „Y”). <see cref="X"/> = read vasakult paremale ja siis üles (pikad detailid lamavad piki lehte, jääk on ülemine riba).
/// <see cref="Y"/> = veerud alt üles ja siis paremale (jääk on parempoolne riba).</summary>
public enum NestLayingDirection { Auto, X, Y }

/// <summary>Jüri 28.10: alguse nurk – kust detailide ladumine lehel algab, nagu lõuendil näha (lehe Y = 0 on all). Vaikimisi alt vasakult
/// (lehe nullpunkt, ka DXF-is ja masinal). Valmis lehe detailid lükatakse sellesse nurka (<see cref="NestCompaction.ToCorner"/>); jääk jääb vastasküljele.</summary>
public enum NestStartCorner { BottomLeft, TopLeft, BottomRight, TopRight }

/// <summary>Alguse nurga abi: nurga teljed, ladumise suunaga kokku sobitamine ja lehe koordinaadid nurga raamistikus (alguse nurk = 0, 0).</summary>
public static class NestCorner
{
    public static bool FromRight(this NestStartCorner corner) => corner is NestStartCorner.BottomRight or NestStartCorner.TopRight;
    public static bool FromTop(this NestStartCorner corner) => corner is NestStartCorner.TopLeft or NestStartCorner.TopRight;

    public static NestStartCorner Of(bool fromRight, bool fromTop)
        => fromRight ? (fromTop ? NestStartCorner.TopRight : NestStartCorner.BottomRight) : (fromTop ? NestStartCorner.TopLeft : NestStartCorner.BottomLeft);

    /// <summary>Nurk, kuhu detailid tegelikult lükatakse. Valitud jäägi suund võidab oma teljel: „Paremale” (Y) – detailid vasakul, nurk otsustab
    /// ainult üleval/all; „Üles” (X) – detailid all, nurk otsustab ainult vasakul/paremal. Automaatne: nurk kehtib täielikult (jäägi telg lehe kuju järgi,
    /// jäägi pool nurga vastas).</summary>
    public static NestStartCorner Effective(NestStartCorner corner, NestLayingDirection direction) => direction switch
    {
        NestLayingDirection.Y => Of(false, corner.FromTop()),
        NestLayingDirection.X => Of(corner.FromRight(), false),
        _ => corner,
    };

    /// <summary>Ümbris (x, y, w, h) lehe <see cref="NestSheet.StartCorner"/> raamistikus: kaugus alguse nurgast mõlemal teljel.</summary>
    public static (double X0, double Y0, double X1, double Y1) Box(NestSheet sheet, double x, double y, double w, double h)
    {
        double x0 = sheet.StartCorner.FromRight() ? sheet.Width - x - w : x;
        double y0 = sheet.StartCorner.FromTop() ? sheet.Height - y - h : y;
        return (x0, y0, x0 + w, y0 + h);
    }

    /// <summary>Ristkülik nurga raamistikust lehe koordinaatidesse (sama peegeldus tagasi).</summary>
    public static (double X, double Y, double Width, double Height) ToSheet(NestSheet sheet, (double X, double Y, double Width, double Height) r)
    {
        var (x0, y0, _, _) = Box(sheet, r.X, r.Y, r.Width, r.Height);
        return (x0, y0, r.Width, r.Height);
    }

    /// <summary>Nurga nimi kasutajale (sama mis Reeglite valikus „Alguse nurk”).</summary>
    public static string Label(NestStartCorner corner, bool english = false) => corner switch
    {
        NestStartCorner.TopLeft => english ? "Top left" : "Üleval vasak",
        NestStartCorner.BottomRight => english ? "Bottom right" : "Alt parem",
        NestStartCorner.TopRight => english ? "Top right" : "Üleval parem",
        _ => english ? "Bottom left" : "Alt vasak",
    };

    /// <summary>Salvestatud nimi → nurk; puuduv või tundmatu (vana projekt) = alt vasak.</summary>
    public static NestStartCorner Parse(string? text)
        => Enum.TryParse<NestStartCorner>(text, true, out var corner) && Enum.IsDefined(corner) ? corner : NestStartCorner.BottomLeft;
}

/// <summary>2.7.31 (kiri p 3.3): kuidas arvestatakse lehelt kuluv materjal (TruTops „Remainder sheet determination”). Hall ala = materjal, mis
/// läheb jäägi/praagi alla; ülejäänu on kasutatav jääk.</summary>
public enum TrimMode
{
    /// <summary>Üks sirge lõige – X või Y suunas, kumb jätab suurema jäägi (vaikimisi).</summary>
    OneCommonCut,
    /// <summary>Kaks sirget lõiget (X ja Y): kulu = ristkülik nurgast kuni kaugeima detaili servani mõlemas suunas.</summary>
    TwoCommonCuts,
    /// <summary>Astmeline: iga rea/veeru kulu ulatub selle kaugeima detaili servani (detaili ümbritsev ristkülik + vahe). Kõige täpsem.</summary>
    Graded,
    /// <summary>Jääki ei arvestata: kogu leht on kulu.</summary>
    NoRemainder,
}

/// <summary>Ühe lehe materjalikulu valitud lõikeviisiga.</summary>
/// <param name="ConsumedArea">Kuluv materjal mm² (detailid + nende vahel olev praak + kitsas jääk).</param>
/// <param name="RemnantArea">Kasutatav jääk mm² (lehe pind − kulu); kitsam kui jäägi miinimum laius ei ole jääk, vaid kulu.</param>
/// <param name="ScrapArea">Praak mm² (kulu − detailide netopind; augud on praak).</param>
/// <param name="CutAlongX">Ühe lõike korral: lõige on X-teljega risti (jääk paremal); false = jääk üleval. Muul juhul null.</param>
public readonly record struct SheetConsumption(double ConsumedArea, double RemnantArea, double ScrapArea, double UsedX, double UsedY, bool? CutAlongX)
{
    /// <summary>Kiri v2 (Jüri 08.11): vaikimisi jäägi miinimum laius mm (Seaded → Nesting, settings.json <c>nest_min_remnant_mm</c>).
    /// Kitsam jäägi tükk on praak (läheb kulu sisse), mitte kasutatav jääk.</summary>
    public const double DefaultMinRemnantMm = 300;

    /// <summary>Kiri v2: jääk, mis jäi kitsamaks kui miinimum laius ja arvestati seetõttu kulu (praagi) sisse, mm².</summary>
    public double NarrowRemnantArea { get; init; }

    /// <summary>Detailide netopind mm² (ümbris miinus augud) – <see cref="NestSheet.UsedArea"/>, piiratud kuluga.</summary>
    public double PartArea => Math.Max(0, ConsumedArea - ScrapArea);

    /// <summary>
    /// Kiri v2 (Jüri 08.11): praagi protsent – AINUS definitsioon (Tulemus, lehe kaardid, lõuendi märk, Kalkulatsiooni Exceli leht „Nesting”):
    /// <code>praak % = (kuluv materjal − detailide netopind) / kuluv materjal × 100</code>
    /// Kuluv materjal = lehe osa, mis valitud „Jäägi äralõikega” läheb kulu alla (üks lõige: riba; kaks lõiget: ristkülik nurgast kaugeima
    /// detaili + vaheni; astmeline: trepp; ei eraldata: kogu leht), millele lisandub jääk, mis on kitsam kui jäägi miinimum laius.
    /// Detailide netopind = välisõõtmise pind miinus augud (augud on praak). Alati 0…100 (tühi leht = 0).
    /// Näited (testid/Workspace): 500 × 500 detail 3000 × 1500 lehel, vahe 10, kaks lõiget → kulu 520 × 520 = 0,2704 m²:
    /// täis detail (0,25 m²) 7,5 %, 400 × 400 auguga (0,09 m²) 66,7 %. Kirja esimene paigutus (kaks lõiget, kulu 0,187 m², praak
    /// 0,075 m²) ≈ 40 % (TruTops 41,6 %). Kirja „scrap 6,08 / 355,5” olid Monitori „Table p. 1” veeru B täislehe kaalud kg
    /// (3000 × 1500 × 0,5 mm × 2,7; 3000 × 1500 × 10 mm × 7,9) – kuni 2.7.36 jäi see veerg kaaluks (otsus 08.11); alates 2.7.37 kirjutatakse sinna sama praak % nagu TruTops (Jüri 26.12).
    /// </summary>
    public double ScrapPct => ConsumedArea <= 0 ? 0 : Math.Clamp(ScrapArea / ConsumedArea * 100.0, 0, 100);

    /// <summary>Ühe lehe kulu. <paramref name="minRemnantMm"/> = jäägi miinimum laius (0 = iga jääk on kasutatav, senine käitumine);
    /// jäägi osa, mis ei mahu ühtegi ristkülikusse, mille mõlemad küljed on ≥ miinimum, on praak.</summary>
    public static SheetConsumption Of(NestSheet sheet, double gap, TrimMode mode, double minRemnantMm = 0)
    {
        double w = sheet.Width, h = sheet.Height, sheetArea = Math.Max(0, w * h);
        double partArea = sheet.UsedArea;
        if (sheet.PlacedParts.Count == 0 || sheetArea <= 0) return new(0, sheetArea, 0, 0, 0, null);
        double g = Math.Max(0, gap);
        // Jüri 28.10: alguse nurga raamistikus (UsedX/UsedY = ulatus alguse nurgast); vaikimisi nurk on lehe nullpunkt.
        var boxes = sheet.PlacedParts.Select(p => NestCorner.Box(sheet, p.X, p.Y, p.Width, p.Height)).ToList();
        double usedX = Math.Clamp(boxes.Max(b => b.X1) + g, 0, w), usedY = Math.Clamp(boxes.Max(b => b.Y1) + g, 0, h);
        double consumed;
        bool? cutAlongX = null;
        switch (mode)
        {
            case TrimMode.NoRemainder:
                consumed = sheetArea;
                break;
            case TrimMode.TwoCommonCuts:
                consumed = usedX * usedY;
                break;
            case TrimMode.Graded:
                consumed = Graded(boxes, g, w, h, RowsAlongX(sheet));
                break;
            default:
                // Üks lõige: suurem KASUTATAV jääk võidab; viigi korral ladumise suund (senine jääk). Kiri v2 (ülevaatus): kitsam riba kui
                // jäägi miinimum laius on praak, seega suund valitakse pärast kitsa jäägi reeglit (1500 × 3000 lehel 290 mm riba ei võida
                // kasutatavat 1500 × 500 riba).
                double stripX = usedX * h, stripY = w * usedY;
                double remX = sheetArea - stripX, remY = sheetArea - stripY;
                if (minRemnantMm > 0)
                {
                    if (Math.Min(w - usedX, h) < minRemnantMm - 1e-6) remX = 0;
                    if (Math.Min(h - usedY, w) < minRemnantMm - 1e-6) remY = 0;
                }
                // Viik (ka siis, kui mõlemad ribad on kitsad): senine reegel – suurem riba, siis ladumise suund.
                cutAlongX = Math.Abs(remX - remY) >= 1e-6 ? remX > remY
                    : Math.Abs(stripX - stripY) < 1e-6 ? !RowsAlongX(sheet) : stripX < stripY;
                consumed = cutAlongX.Value ? stripX : stripY;
                break;
        }
        double narrow = 0;
        if (mode != TrimMode.NoRemainder && minRemnantMm > 0)
        {
            // Kiri v2: kitsas jääk (riba < miinimum laius) ei ole kasutatav – see läheb kulu (praagi) alla.
            var hist = Histogram(sheet, boxes, g, mode, usedX, usedY, cutAlongX);
            double usable = UsableDepths(hist.Bands, hist.Along, minRemnantMm).Select((d, i) => d * (hist.Bands[i].A1 - hist.Bands[i].A0)).Sum();
            double remnant = Math.Max(0, sheetArea - consumed);
            narrow = Math.Max(0, remnant - usable);
            consumed += narrow;
        }
        double clamped = Math.Clamp(consumed, Math.Min(partArea, sheetArea), sheetArea);
        return new(clamped, sheetArea - clamped, Math.Max(0, clamped - partArea), usedX, usedY, cutAlongX) { NarrowRemnantArea = narrow };
    }

    /// <summary>Kiri v2: jääk tulbadiagrammina (alguse nurga raamistikus): ribad risti ladumise suunaga (A0…A1), igaühe jääk ulatub
    /// riba kulu lõpust (Reach) lehe servani (Along). Kõigis lõikeviisides on jääk selline „trepp” – iga riba jääk puudutab kaugemat serva.
    /// RowsAlongX = ribad on y-vahemikud ja Reach mõõdetakse X-telge mööda.</summary>
    private static (List<(double A0, double A1, double Reach)> Bands, double Along, bool RowsAlongX) Histogram(NestSheet sheet,
        IReadOnlyList<(double X0, double Y0, double X1, double Y1)> boxes, double g, TrimMode mode, double usedX, double usedY, bool? cutAlongX)
    {
        double w = sheet.Width, h = sheet.Height;
        switch (mode)
        {
            case TrimMode.TwoCommonCuts:   // L: alumine riba ulatub usedX-ni, ülemine on kogu pikkuses jääk
                return (new() { (0, usedY, usedX), (usedY, h, 0) }, w, true);
            case TrimMode.Graded:
            {
                bool rows = RowsAlongX(sheet);
                double across = rows ? h : w, along = rows ? w : h;
                var bands = GradedBands(boxes, g, w, h, rows);
                double end = bands.Count == 0 ? 0 : bands[^1].A1;
                if (end < across - 1e-9) bands.Add((end, across, 0));
                return (bands, along, rows);
            }
            default:
                return cutAlongX == true ? (new() { (0, h, usedX) }, w, true) : (new() { (0, w, usedY) }, h, false);
        }
    }

    /// <summary>Kiri v2: iga riba kasutatava jäägi sügavus lehe kaugemast servast. Jäägi punkt on kasutatav, kui see mahub jäägi sisse
    /// jäävasse ristkülikusse, mille mõlemad küljed on ≥ <paramref name="minMm"/> (kõik sellised ristkülikud puudutavad kaugemat serva:
    /// järjestikused ribad W, sügavus = Along − max Reach(W)). minMm ≤ 0 → kogu jääk (Along − Reach).</summary>
    internal static double[] UsableDepths(IReadOnlyList<(double A0, double A1, double Reach)> bands, double along, double minMm)
    {
        int n = bands.Count;
        var depth = new double[n];
        if (minMm <= 0)
        {
            for (int k = 0; k < n; k++) depth[k] = bands[k].A1 - bands[k].A0 > 1e-9 ? Math.Max(0, along - bands[k].Reach) : 0;
            return depth;
        }
        const double eps = 1e-6;
        for (int i = 0; i < n; i++)
        {
            // Aken algab ribast i: kõigepealt laiendada, kuni kõrgus ≥ miinimum (jmin), siis iga järgmine k lisab oma riba.
            double height = 0, maxReach = 0;
            int j = i;
            for (; j < n; j++)
            {
                height += bands[j].A1 - bands[j].A0;
                maxReach = Math.Max(maxReach, bands[j].Reach);
                if (height >= minMm - eps) break;
            }
            if (j >= n) break;   // ülejäänud ribad kokku on kitsamad kui miinimum
            double d = along - maxReach;
            if (d < minMm - eps) continue;
            for (int k = i; k <= j; k++) depth[k] = Math.Max(depth[k], d);
            for (int k = j + 1; k < n; k++)
            {
                maxReach = Math.Max(maxReach, bands[k].Reach);
                d = along - maxReach;
                if (d < minMm - eps) break;
                depth[k] = Math.Max(depth[k], d);
            }
        }
        return depth;
    }

    /// <summary>Kiri v2: kasutatav jääk tulbadiagrammist ristkülikuteks (alguse nurga raamistikus): kõigepealt kogu laiuse ulatuses
    /// madalaim sügavus (nt kahe lõike korral täiskõrgusega parem riba), siis ülejäänu samamoodi. Ribad ilma kasutatava jäägita jäävad välja.</summary>
    private static void Decompose(IReadOnlyList<(double A0, double A1, double Reach)> bands, double[] depth, double along, bool rows,
        int from, int to, double done, List<(double X, double Y, double Width, double Height)> output)
    {
        int k = from;
        while (k < to)
        {
            if (depth[k] - done <= 1e-9) { k++; continue; }
            int end = k;
            while (end < to && depth[end] - done > 1e-9) end++;
            double min = double.MaxValue;
            for (int i = k; i < end; i++) min = Math.Min(min, depth[i]);
            double a0 = bands[k].A0, a1 = bands[end - 1].A1;
            double r0 = along - min, len = min - done;
            output.Add(rows ? (r0, a0, len, a1 - a0) : (a0, r0, a1 - a0, len));
            Decompose(bands, depth, along, rows, k, end, min, output);
            k = end;
        }
    }

    /// <summary>Kas detailid on laotud ridadena piki X-telge (jääk üleval). Lehe oma suund (<see cref="NestSheet.RemnantAlongX"/>), muidu
    /// lehe kuju: laial lehel veerud (jääk paremal).</summary>
    public static bool RowsAlongX(NestSheet sheet) => !(sheet.RemnantAlongX ?? sheet.Width >= sheet.Height);

    /// <summary>Astmeline kulu: ridade kaupa (ridadena laotud lehel y-ribad, iga riba kulu = selle kaugeima detaili parem serv + vahe, alates
    /// lehe servast) või veergude kaupa. Ribade piirid tulevad detailide ümbrisest ± vahe.</summary>
    internal static double Graded(IReadOnlyList<(double X0, double Y0, double X1, double Y1)> boxes, double g, double w, double h, bool rowsAlongX)
        => GradedBands(boxes, g, w, h, rowsAlongX).Sum(b => (b.A1 - b.A0) * b.Reach);

    /// <summary>Astmelise kulu ribad: (A0, A1) = riba piirid risti ladumise suunaga, Reach = riba kulu pikkus lehe servast (0 = tühi riba).
    /// Ribad katavad 0 … viimase detaili serv + vahe; ülejäänu (kuni lehe servani) on kogu ulatuses jääk.</summary>
    internal static List<(double A0, double A1, double Reach)> GradedBands(IReadOnlyList<(double X0, double Y0, double X1, double Y1)> boxes,
        double g, double w, double h, bool rowsAlongX)
    {
        // Ridadena: riba = y-vahemik, pikkus x-suunas. Veergudena sama vahetatud telgedega.
        var items = rowsAlongX
            ? boxes.Select(b => (A0: b.Y0 - g, A1: b.Y1 + g, Reach: b.X1 + g)).ToList()
            : boxes.Select(b => (A0: b.X0 - g, A1: b.X1 + g, Reach: b.Y1 + g)).ToList();
        double across = rowsAlongX ? h : w, along = rowsAlongX ? w : h;
        var cuts = items.SelectMany(i => new[] { Math.Clamp(i.A0, 0, across), Math.Clamp(i.A1, 0, across) }).Append(0).Distinct().OrderBy(v => v).ToList();
        var bands = new List<(double A0, double A1, double Reach)>();
        for (int k = 0; k + 1 < cuts.Count; k++)
        {
            double a0 = cuts[k], a1 = cuts[k + 1], mid = (a0 + a1) / 2;
            double reach = 0;
            foreach (var i in items)
                if (i.A0 <= mid && mid <= i.A1) reach = Math.Max(reach, i.Reach);
            bands.Add((a0, a1, Math.Clamp(reach, 0, along)));
        }
        // Servavaru detailide ja lehe serva vahel (0 … esimene riba) ei ole kulu: seal detaile pole.
        return bands;
    }

    /// <summary>3.3 (kiri): astmelise jäägi ristkülikud lehe koordinaatides (Y üles) – iga riba osa tema kulu lõpust lehe servani ja tühjad
    /// ribad kogu pikkuses; sama sügavusega naaberribad liidetakse. Pindala kokku = <see cref="Of"/>(…, Graded, minRemnantMm).RemnantArea (kui kulu
    /// pole detailide pinnaga piiratud). Joonistamiseks: ei kattu ühegi detaili ümbrise + vahega. Kiri v2: <paramref name="minRemnantMm"/> &gt; 0 →
    /// kitsad tükid (ei mahu miinimum × miinimum ristkülikusse) jäävad välja – need on praak.</summary>
    public static List<(double X, double Y, double Width, double Height)> GradedRemnant(NestSheet sheet, double gap, double minRemnantMm = 0)
    {
        double w = sheet.Width, h = sheet.Height;
        var result = new List<(double X, double Y, double Width, double Height)>();
        if (w <= 0 || h <= 0) return result;
        if (sheet.PlacedParts.Count == 0) { result.Add((0, 0, w, h)); return result; }
        var boxes = sheet.PlacedParts.Select(p => NestCorner.Box(sheet, p.X, p.Y, p.Width, p.Height)).ToList();
        var (bands, along, rows) = Histogram(sheet, boxes, Math.Max(0, gap), TrimMode.Graded, 0, 0, null);
        var depth = UsableDepths(bands, along, minRemnantMm);
        var merged = new List<(double A0, double A1, double Depth)>();
        for (int k = 0; k < bands.Count; k++)
        {
            var (a0, a1, _) = bands[k];
            if (a1 - a0 <= 1e-9) continue;
            if (merged.Count > 0 && Math.Abs(merged[^1].Depth - depth[k]) < 1e-9 && Math.Abs(merged[^1].A1 - a0) < 1e-9)
                merged[^1] = (merged[^1].A0, a1, depth[k]);
            else merged.Add((a0, a1, depth[k]));
        }
        foreach (var (a0, a1, d) in merged)
        {
            if (d <= 1e-9) continue;
            double reach = along - d;
            result.Add(NestCorner.ToSheet(sheet, rows ? (reach, a0, d, a1 - a0) : (a0, reach, a1 - a0, d)));
        }
        return result;
    }

    /// <summary>Jüri 28.10: kasutatava jäägi ristkülikud lehe koordinaatides (Y üles) valitud lõikeviisiga – jääk on alguse nurga
    /// (<see cref="NestSheet.StartCorner"/>) vastasküljel. Lõuendi joonis ja testid kasutavad sama arvestust. Ei kattu detailide ümbrise + vahega.
    /// Kiri v2: <paramref name="minRemnantMm"/> &gt; 0 → kitsamad tükid kui jäägi miinimum laius jäävad välja (need on kulu/praak); pindala
    /// kokku = <see cref="Of"/>(…, minRemnantMm).RemnantArea.</summary>
    public static List<(double X, double Y, double Width, double Height)> RemnantRects(NestSheet sheet, double gap, TrimMode mode, double minRemnantMm = 0)
    {
        var result = new List<(double X, double Y, double Width, double Height)>();
        var c = Of(sheet, gap, mode, minRemnantMm);
        double w = sheet.Width, h = sheet.Height;
        if (mode == TrimMode.NoRemainder || c.RemnantArea <= 0) return result;
        if (sheet.PlacedParts.Count == 0) { result.Add((0, 0, w, h)); return result; }
        if (mode == TrimMode.Graded) return GradedRemnant(sheet, gap, minRemnantMm);
        // Üks lõige = riba; kaks lõiget = L-kujuline jääk (täiskõrgusega parem riba + ülemine tükk), nagu enne.
        var boxes = sheet.PlacedParts.Select(p => NestCorner.Box(sheet, p.X, p.Y, p.Width, p.Height)).ToList();
        var (bands, along, rows) = Histogram(sheet, boxes, Math.Max(0, gap), mode, c.UsedX, c.UsedY, c.CutAlongX);
        var depth = UsableDepths(bands, along, minRemnantMm);
        Decompose(bands, depth, along, rows, 0, bands.Count, 0, result);
        return result.Where(r => r.Width > 1e-9 && r.Height > 1e-9).Select(r => NestCorner.ToSheet(sheet, r)).ToList();
    }

    /// <summary>Režiimi nimi kasutajale.</summary>
    public static string Label(TrimMode mode, bool english = false) => mode switch
    {
        // 27.10 disain: samad nimed mis Reeglite valikus „Jäägi äralõige”.
        TrimMode.TwoCommonCuts => english ? "Two common cuts" : "Kaks lõiget",
        TrimMode.Graded => english ? "Graded" : "Astmeline",
        TrimMode.NoRemainder => english ? "No remainder sheet" : "Ei eraldata",
        _ => english ? "One common cut" : "Üks sirge lõige",
    };
}

/// <summary>Ladumise suuna kandja nestingu mootorile (AsyncLocal: kehtib NestAsync sees ja selle käivitatud ülesannetes).</summary>
public static class NestLayingScope
{
    private static readonly AsyncLocal<NestLayingDirection> Current = new();
    public static NestLayingDirection Direction { get => Current.Value; set => Current.Value = value; }

    /// <summary>Lehe jäägi suund (true = jääk paremal, mõõdetakse X-telge mööda) praeguse suunaga; Auto = lehe kuju järgi.</summary>
    public static bool RemnantAlongX(double width, double height, NestLayingDirection direction) => direction switch
    {
        NestLayingDirection.X => false,
        NestLayingDirection.Y => true,
        _ => width >= height,
    };
}
