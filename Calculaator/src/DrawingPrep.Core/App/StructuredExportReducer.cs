using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using netDxf;
using netDxf.Entities;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.34 (Jüri 26.12.2026: „proovisin laadida calculaatorisse jooniseid see peaks automaatselt need puhastama aga ta ei teinud seda“).
/// Konstruktsiooniprogrammist eksporditud detailijoonis hoiab iga objekti omas plokis ja ploki nimi ütleb, mis see on ja mis vaatesse see
/// kuulub: <c>Part-… - 1177</c> (detaili servad), <c>Bolt-… - 1177</c> (avad koos keskristiga), <c>StraightDimension-…</c>,
/// <c>RadiusDimension-…</c>, <c>Mark-…</c>, <c>SectionMark-…</c>. Üldine puhastaja laotas kõik plokid laiali ja pidi kontuurid mõõtjoonte,
/// keskristide ja kõrvalvaadete seast ära arvama („ava kandidaadid puudutavad üksteise piiri“). Siin võetakse detail otse sellest, mida
/// fail ise ütleb: suurima detailiga vaate väliskontuur ja avad. Detaili sees olevad jooned (serv, paine) ja peitjooned jäävad välja ning
/// see öeldakse kasutajale. Kui fail sellise ülesehitusega ei ole või midagi on ebaselge, tagastatakse null ja kehtib senine tee.
/// </summary>
public static class StructuredExportReducer
{
    public sealed record Result(string DxfPath, int Views, string MainView, int InnerLines, int HiddenLines, int Holes, double Width, double Height,
        IReadOnlyList<double> Numbers, IReadOnlyList<DimensionEvidence> Dimensions, int DimensionBlocks);

    private static readonly Regex BlockName = new(@"^(?<kind>[A-Za-z]+)-\d+-\d+ - (?<view>\d+)$", RegexOptions.CultureInvariant);
    private const double Join = 0.03;
    private const int MaxSegments = 5000;

    public static Result? TryReduce(string dxfPath, string workspace)
    {
        try { return Reduce(dxfPath, workspace); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException or FormatException or NullReferenceException or netDxf.IO.DxfVersionNotSupportedException)
        {
            DrawingPrepLog.Log("Puhastaja", "Plokkide järgi puhastamine jäi vahele: " + ex.Message);
            return null;
        }
    }

    private static Result? Reduce(string dxfPath, string workspace)
    {
        if (!LooksStructured(dxfPath)) return null;
        DxfDocument doc;
        using (var stream = DrawingFileAccess.OpenRead(dxfPath)) doc = DxfDocument.Load(stream);
        if (doc == null) return null;
        var inserts = doc.Entities.Inserts.ToList();
        if (inserts.Count < 2) return null;
        var named = inserts.Select(i => (Insert: i, Name: BlockName.Match(i.Block.Name))).Where(i => i.Name.Success).ToList();
        // Fail peab olema just sellise ülesehitusega: peaaegu kõik on nimelised plokid ja mudeliruumis lahtist geomeetriat ei ole.
        if (named.Count < 2 || named.Count < 0.8 * inserts.Count || doc.Entities.All.Count() - inserts.Count > 0) return null;
        // Plokid on paigutatud nihketa ja mõõtkavata; muu paigutus jääb üldise puhastaja teha.
        if (named.Any(i => Math.Abs(i.Insert.Position.X) > 1e-6 || Math.Abs(i.Insert.Position.Y) > 1e-6 || Math.Abs(i.Insert.Rotation) > 1e-9
            || Math.Abs(i.Insert.Scale.X - 1) > 1e-9 || Math.Abs(i.Insert.Scale.Y - 1) > 1e-9 || Math.Abs(i.Insert.Normal.Z - 1) > 1e-9)) return null;

        var views = named.GroupBy(i => i.Name.Groups["view"].Value).ToDictionary(g => g.Key, g => g.ToList());
        string? main = null; double best = 0;
        foreach (var view in views)
        {
            var box = Box(view.Value.Where(i => i.Name.Groups["kind"].Value == "Part").SelectMany(i => i.Insert.Block.Entities).Where(Visible).SelectMany(Ends));
            double area = box == null ? 0 : (box.Value.MaxX - box.Value.MinX) * (box.Value.MaxY - box.Value.MinY);
            if (area > best) { best = area; main = view.Key; }
        }
        if (main == null) return null;

        // Detailijoonisel on vaates üks detailiplokk (avad ja väljalõiked on selle sees). Mitu plokki on koostejoonis: teise detaili
        // kontuur esimese sees ei ole ava, seega otsus jääb üldisele puhastajale ja kasutajale.
        if (views[main].Count(i => i.Name.Groups["kind"].Value == "Part") != 1) return null;
        var partEntities = views[main].Where(i => i.Name.Groups["kind"].Value == "Part").SelectMany(i => i.Insert.Block.Entities).ToList();
        var boltEntities = views[main].Where(i => i.Name.Groups["kind"].Value == "Bolt").SelectMany(i => i.Insert.Block.Entities).ToList();
        if (partEntities.Concat(boltEntities).Any(e => e is not (Line or Arc or Circle) || e.Normal.Z < 0.999)) return null;
        int hidden = partEntities.Count(e => !Visible(e));

        var kept = new List<EntityObject>();
        var partLoops = Loops(partEntities.Where(Visible).ToList(), out int partInner);
        if (partLoops == null || partLoops.Count == 0) return null;
        var outer = partLoops.OrderByDescending(l => l.Area).First();
        if (outer.Area < 1) return null;
        // Väliskontuur peab katma kõik detaili nähtavad jooned: muidu on „suurim silmus“ ainult osa detailist (lahtine välispiir, väljalõige).
        var whole = Box(partEntities.Where(Visible).SelectMany(Ends));
        if (whole == null || Math.Abs(whole.Value.MinX - outer.MinX) > 2 * Join || Math.Abs(whole.Value.MaxX - outer.MaxX) > 2 * Join
            || Math.Abs(whole.Value.MinY - outer.MinY) > 2 * Join || Math.Abs(whole.Value.MaxY - outer.MaxY) > 2 * Join) return null;
        kept.AddRange(outer.Sources);
        int holes = 0, outside = 0;
        foreach (var loop in partLoops.Where(l => !ReferenceEquals(l, outer)))
        {
            if (Inside(loop, outer)) { kept.AddRange(loop.Sources); holes++; } else outside++;
        }
        var boltLoops = Loops(boltEntities, out _);
        if (boltLoops == null) return null;
        var taken = partLoops.Where(l => !ReferenceEquals(l, outer)).ToList();
        foreach (var loop in boltLoops)
        {
            // Sama ava kaks korda (kaks polti ühes kohas) on üks ava.
            if (taken.Any(o => Math.Abs(o.MinX - loop.MinX) <= Join && Math.Abs(o.MaxX - loop.MaxX) <= Join && Math.Abs(o.MinY - loop.MinY) <= Join && Math.Abs(o.MaxY - loop.MaxY) <= Join
                && Math.Abs(o.Area - loop.Area) <= 1e-3 * Math.Max(1, loop.Area))) continue;
            taken.Add(loop);
            if (Inside(loop, outer)) { kept.AddRange(loop.Sources); holes++; } else outside++;
        }
        // Detailist väljas olev kinnine kuju tähendab, et pilt ei ole nii lihtne, kui plokkide nimed lubavad: üldine puhastaja küsib kasutajalt.
        if (outside > 0) return null;

        double width = outer.MaxX - outer.MinX, height = outer.MaxY - outer.MinY;
        var numbers = views[main].Where(i => i.Name.Groups["kind"].Value == "StraightDimension").SelectMany(i => i.Insert.Block.Entities).OfType<Text>()
            .Select(t => double.TryParse((t.Value ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN).Where(v => v > 0).ToList();

        // Põhivaate sirgmõõdud mõõtkava tõendiks: näidatud arv ja mõõtjoone tegelik pikkus. Mõõt kuulub vaatesse ploki nime järgi.
        var dimensionBlocks = views[main].Where(i => i.Name.Groups["kind"].Value == "StraightDimension").ToList();
        var evidence = new List<DimensionEvidence>();
        foreach (var block in dimensionBlocks) evidence.AddRange(Measured(block.Insert.Block.Entities, outer));

        Directory.CreateDirectory(workspace);
        string target = Path.Combine(workspace, "plokkidest.dxf");
        var reduced = new DxfDocument();
        reduced.DrawingVariables.InsUnits = doc.DrawingVariables.InsUnits;
        foreach (var entity in kept.Distinct())
        {
            EntityObject copy = entity switch
            {
                Line line => new Line(new Vector2(line.StartPoint.X, line.StartPoint.Y), new Vector2(line.EndPoint.X, line.EndPoint.Y)),
                Arc arc => new Arc(new Vector2(arc.Center.X, arc.Center.Y), arc.Radius, arc.StartAngle, arc.EndAngle),
                Circle circle => new Circle(new Vector2(circle.Center.X, circle.Center.Y), circle.Radius),
                _ => throw new InvalidOperationException("tundmatu objekt")
            };
            reduced.Entities.Add(copy);
        }
        if (!reduced.Save(target)) throw new IOException("Puhastatud joonist ei saanud kirjutada.");
        return new Result(target, views.Count, main, partInner, hidden, holes, width, height, numbers, evidence, dimensionBlocks.Count);
    }

    /// <summary>Odav eelkontroll enne joonise teistkordset lugemist: kas failis on üldse sellise nimega detailiplokk.</summary>
    private static bool LooksStructured(string dxfPath)
    {
        // Loeb ainult ENTITIES-osa INSERT-e: ploki definitsioon võib failis alles olla ka siis, kui joonis on juba käsitsi puhastatud ja
        // plokke mudeliruumi enam paigutatud ei ole.
        var partBlock = new Regex(@"^Part-\d+-\d+ - \d+$", RegexOptions.CultureInvariant);
        using var stream = DrawingFileAccess.OpenRead(dxfPath);
        using var reader = new StreamReader(stream);
        bool entities = false, insert = false; string? previousValue = null;
        while (reader.ReadLine() is { } code && reader.ReadLine() is { } value)
        {
            code = code.Trim(); value = value.Trim();
            if (code == "0")
            {
                if (value == "ENDSEC" && entities) return false;
                insert = entities && value == "INSERT";
            }
            else if (code == "2")
            {
                if (previousValue == "SECTION") entities = value == "ENTITIES";
                else if (insert && partBlock.IsMatch(value)) return true;
            }
            previousValue = code == "0" ? value : null;
        }
        return false;
    }

    /// <summary>Kas DXF on sellise ülesehitusega eksport (kalkulatsiooni „Lisa CAD“ saadab sellise faili puhastajasse, mitte otse tabelisse:
    /// otse lugedes satuksid detaili hulka ka mõõdud, märgised ja teised vaated). Faili, mida ei saa lugeda, see ei otsusta: false.</summary>
    public static bool IsNamedBlockExport(string dxfPath)
    {
        try { return string.Equals(Path.GetExtension(dxfPath), ".dxf", StringComparison.OrdinalIgnoreCase) && LooksStructured(dxfPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>Mida tulemus kasutajale ütleb: mis jäeti välja ja kas välismõõdud on joonise mõõtudega kinnitatud.</summary>
    public static void Annotate(PreparedDrawing drawing, Result result, string? language)
    {
        // Välismõõt päris suuruses (mõõtkava otsus tuleb samadest mõõtudest) peab olema joonise mõõtude seas: nii on ka kogu detaili suurus kinnitatud.
        double scale = drawing.Scale is { } decision && decision.EffectiveScale > 0 ? decision.EffectiveScale : 1;
        double width = result.Width * scale, height = result.Height * scale;
        bool sized = result.Numbers.Any(v => Math.Abs(v - width) <= Math.Max(0.5, 0.002 * width)) && result.Numbers.Any(v => Math.Abs(v - height) <= Math.Max(0.5, 0.002 * height));
        string size = width.ToString("0.##", CultureInfo.InvariantCulture) + " × " + height.ToString("0.##", CultureInfo.InvariantCulture);
        var notes = new List<string> { DwgTexts.Fmt(DwgTexts.BlocksUsed, language, result.Views, result.Holes) };
        if (result.InnerLines > 0) notes.Add(DwgTexts.Fmt(DwgTexts.BlocksInnerLines, language, result.InnerLines));
        if (result.HiddenLines > 0) notes.Add(DwgTexts.Fmt(DwgTexts.BlocksHiddenLines, language, result.HiddenLines));
        notes.Add(DwgTexts.Fmt(sized ? DwgTexts.BlocksSizeConfirmed : DwgTexts.BlocksSizeNotFound, language, size));
        var warnings = drawing.Stats.TryGetValue("warnings", out var existing) && existing.ValueKind == JsonValueKind.Array
            ? existing.EnumerateArray().Select(w => w.GetString() ?? "").ToList() : new List<string>();
        warnings.InsertRange(0, notes);
        drawing.Stats["warnings"] = JsonSerializer.SerializeToElement(warnings);
        drawing.Stats["structured_export"] = JsonSerializer.SerializeToElement(true);
        drawing.Stats["structured_views"] = JsonSerializer.SerializeToElement(result.Views);
        drawing.Stats["structured_inner_lines"] = JsonSerializer.SerializeToElement(result.InnerLines);
        drawing.Stats["structured_hidden_lines"] = JsonSerializer.SerializeToElement(result.HiddenLines);
        drawing.Stats["structured_size_dimensioned"] = JsonSerializer.SerializeToElement(sized);
        var look = new List<string>();
        if (result.InnerLines > 0) look.Add(DwgTexts.Fmt(DwgTexts.BlocksInnerLines, language, result.InnerLines));
        if (result.HiddenLines > 0) look.Add(DwgTexts.Fmt(DwgTexts.BlocksHiddenLines, language, result.HiddenLines));
        if (look.Count > 0) drawing.Stats["structured_note"] = JsonSerializer.SerializeToElement(string.Join(" ", look));
        // Selge (roheline, „Lisa CAD“ võtab ise) on plokkidest võetud detail ainult siis, kui välismõõt on joonise mõõtudega kinnitatud ja detaili
        // seest ei jäänud jooni välja (paine!) ega ole peitjooni (teise külje serv, faas, allapoole painutatud serv). Muidu vaatab kasutaja rea üle:
        // vale vaade, painutatud detail, mõõtudeta joonis.
        if (!sized || result.InnerLines > 0 || result.HiddenLines > 0) drawing.Stats["structured_review"] = JsonSerializer.SerializeToElement(true);
    }

    /// <summary>Mõõtkava vihjed puhastatud joonise jaoks: põhivaate mõõdud ploki seest; kirjanurka sellisel joonisel ei ole.</summary>
    public static DrawingHints HintsOf(Result result, DrawingHints? original, string source)
        => new()
        {
            Source = original?.Source ?? source, Version = original?.Version ?? "", Dimensions = result.Dimensions.ToList(), MassKg = original?.MassKg,
            MetricUnits = original?.MetricUnits, DimensionCount = result.DimensionBlocks, StylesReadable = true
        };

    /// <summary>Ühe mõõduploki mõõtjooned: joon, mille kummaski otsas on sellega risti abijoon, ja selle kõrval joonega paralleelne arv.
    /// Abijoone otsa kirjutatud jooksev mõõt (risti mõõtjoonega) ei ole selle joone pikkus ja jääb välja.</summary>
    private static IEnumerable<DimensionEvidence> Measured(IEnumerable<EntityObject> entities, Loop outer)
    {
        var all = entities.ToList();
        var lines = all.OfType<Line>().Select(l => (Ax: l.StartPoint.X, Ay: l.StartPoint.Y, Bx: l.EndPoint.X, By: l.EndPoint.Y)).Where(l => double.Hypot(l.Bx - l.Ax, l.By - l.Ay) > 1e-6).ToList();
        var texts = all.OfType<Text>().ToList();
        var taken = new HashSet<Text>();
        foreach (var d in lines)
        {
            double length = double.Hypot(d.Bx - d.Ax, d.By - d.Ay), ux = (d.Bx - d.Ax) / length, uy = (d.By - d.Ay) / length;
            bool Stopped(double x, double y) => lines.Any(e =>
            {
                double el = double.Hypot(e.Bx - e.Ax, e.By - e.Ay), ex = (e.Bx - e.Ax) / el, ey = (e.By - e.Ay) / el;
                if (Math.Abs(ex * ux + ey * uy) > 0.035) return false;                                       // risti (±2°)
                double along = (x - e.Ax) * ex + (y - e.Ay) * ey, off = Math.Abs((x - e.Ax) * ey - (y - e.Ay) * ex);
                return off <= Join && along >= -Join && along <= el + Join;
            });
            if (!Stopped(d.Ax, d.Ay) || !Stopped(d.Bx, d.By)) continue;
            // Ahelmõõt (üks pikk mõõtjoon, vahepeal abijooned ja mitu arvu): arvu ei saa kindlalt selle joone pikkusega siduda – jääb välja.
            bool chained = lines.Any(e =>
            {
                double el = Math.Sqrt((e.Bx - e.Ax) * (e.Bx - e.Ax) + (e.By - e.Ay) * (e.By - e.Ay)), ex = (e.Bx - e.Ax) / el, ey = (e.By - e.Ay) / el;
                if (Math.Abs(ex * ux + ey * uy) > 0.035) return false;
                // abijoone ja mõõtjoone lõikepunkt mõõtjoonel
                double cross = ux * ey - uy * ex;
                if (Math.Abs(cross) < 1e-9) return false;
                double t = ((e.Ax - d.Ax) * ey - (e.Ay - d.Ay) * ex) / cross, s = ((e.Ax - d.Ax) * uy - (e.Ay - d.Ay) * ux) / cross;
                return t > 0.02 * length && t < 0.98 * length && s >= -Join && s <= el + Join;
            });
            if (chained) continue;
            int candidates = 0;
            Text? best = null; double bestOff = double.MaxValue, shown = 0;
            foreach (var text in texts)
            {
                if (taken.Contains(text) || text.Height <= 0) continue;
                string raw = (text.Value ?? "").Trim().Replace(',', '.');
                if (!double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value) || value <= 0) continue;
                double angle = text.Rotation * Math.PI / 180, tx = Math.Cos(angle), ty = Math.Sin(angle);
                if (Math.Abs(tx * uy - ty * ux) > 0.035) continue;                                           // paralleelne mõõtjoonega
                // Teksti keskkoht: kirja algus + pool laiust piki kirja + pool kõrgust risti.
                double half = 0.5 * raw.Length * text.Height * 0.8;
                double cx = text.Position.X + tx * half - ty * text.Height / 2, cy = text.Position.Y + ty * half + tx * text.Height / 2;
                double along = (cx - d.Ax) * ux + (cy - d.Ay) * uy, off = Math.Abs((cx - d.Ax) * uy - (cy - d.Ay) * ux);
                if (along < 0 || along > length) { if (length > 2 * half || along < -half || along > length + half) continue; }
                if (off > 3 * text.Height) continue;
                candidates++;
                if (off >= bestOff) continue;
                best = text; bestOff = off; shown = value;
            }
            if (best == null || candidates != 1) continue;
            taken.Add(best);
            double Clamp(double v, double low, double high) => Math.Min(Math.Max(v, low), high);
            yield return new DimensionEvidence("linear", shown, length, double.NaN, Clamp(d.Ax, outer.MinX, outer.MaxX), Clamp(d.Ay, outer.MinY, outer.MaxY),
                Clamp(d.Bx, outer.MinX, outer.MaxX), Clamp(d.By, outer.MinY, outer.MaxY), false);
        }
    }

    // Peitjoon (teise külje serv, faas) on punkt- või kriipsjoonega.
    private static bool Visible(EntityObject entity)
    {
        string name = entity.Linetype?.Name ?? "";
        if (name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase)) name = entity.Layer?.Linetype?.Name ?? "";
        return !(name.Contains("DOT", StringComparison.OrdinalIgnoreCase) || name.Contains("DASH", StringComparison.OrdinalIgnoreCase)
            || name.Contains("HIDDEN", StringComparison.OrdinalIgnoreCase) || name.Contains("CENTER", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<(double X, double Y)> Ends(EntityObject entity) => Flatten(entity);

    private static (double MinX, double MinY, double MaxX, double MaxY)? Box(IEnumerable<(double X, double Y)> points)
    {
        var all = points.ToList();
        return all.Count == 0 ? null : (all.Min(p => p.X), all.Min(p => p.Y), all.Max(p => p.X), all.Max(p => p.Y));
    }

    private static List<(double X, double Y)> Flatten(EntityObject entity)
    {
        switch (entity)
        {
            case Line line: return new() { (line.StartPoint.X, line.StartPoint.Y), (line.EndPoint.X, line.EndPoint.Y) };
            case Arc arc:
            {
                double start = arc.StartAngle * Math.PI / 180, sweep = (arc.EndAngle - arc.StartAngle) * Math.PI / 180;
                while (sweep <= 1e-12) sweep += 2 * Math.PI;
                int steps = Math.Max(2, (int)Math.Ceiling(sweep / (Math.PI / 36)));
                var points = new List<(double X, double Y)>();
                for (int i = 0; i <= steps; i++) points.Add((arc.Center.X + arc.Radius * Math.Cos(start + sweep * i / steps), arc.Center.Y + arc.Radius * Math.Sin(start + sweep * i / steps)));
                return points;
            }
            case Circle circle:
            {
                var points = new List<(double X, double Y)>();
                for (int i = 0; i < 72; i++) points.Add((circle.Center.X + circle.Radius * Math.Cos(2 * Math.PI * i / 72), circle.Center.Y + circle.Radius * Math.Sin(2 * Math.PI * i / 72)));
                return points;
            }
            default: return new();
        }
    }

    private sealed class Loop
    {
        public List<EntityObject> Sources = new();
        public List<(double X, double Y)> Points = new();
        public double Area, MinX, MinY, MaxX, MaxY;
    }

    private static bool Inside(Loop inner, Loop outer)
    {
        if (inner.MinX < outer.MinX - Join || inner.MaxX > outer.MaxX + Join || inner.MinY < outer.MinY - Join || inner.MaxY > outer.MaxY + Join) return false;
        var p = inner.Points[0];
        bool inside = false;
        for (int i = 0, j = outer.Points.Count - 1; i < outer.Points.Count; j = i++)
        {
            var a = outer.Points[i]; var b = outer.Points[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    /// <summary>Iga omavahel ühendatud joonte rühma välispiir. Lahtised otsad (keskristid) kaovad; rühma sees olevad jooned (inner) ei kuulu
    /// välispiiri hulka. null: pilt on liiga suur või rühma sisse jääb veel mõni kinnine kuju (ava, mida läbib joon) – siis ei ole plokkide järgi
    /// üheselt selge, mis on ava ja mis detaili sees olev joon, ning otsus jääb üldisele puhastajale ja kasutajale.</summary>
    private static List<Loop>? Loops(List<EntityObject> entities, out int inner)
    {
        inner = 0;
        var loops = new List<Loop>();
        foreach (var circle in entities.OfType<Circle>())
        {
            var points = Flatten(circle);
            loops.Add(new Loop { Sources = { circle }, Points = points, Area = Math.PI * circle.Radius * circle.Radius, MinX = circle.Center.X - circle.Radius, MaxX = circle.Center.X + circle.Radius, MinY = circle.Center.Y - circle.Radius, MaxY = circle.Center.Y + circle.Radius });
        }
        // Lõigud: sirge on üks lõik, kaar mitu; iga lõik teab oma algobjekti.
        var nodes = new List<(double X, double Y)>();
        var cells = new Dictionary<(long, long), List<int>>();
        int Node((double X, double Y) p)
        {
            long cx = (long)Math.Floor(p.X / Join), cy = (long)Math.Floor(p.Y / Join);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((cx + dx, cy + dy), out var near))
                        foreach (int id in near)
                            if (Math.Abs(nodes[id].X - p.X) <= Join && Math.Abs(nodes[id].Y - p.Y) <= Join) return id;
            nodes.Add(p);
            if (!cells.TryGetValue((cx, cy), out var list)) cells[(cx, cy)] = list = new List<int>();
            list.Add(nodes.Count - 1);
            return nodes.Count - 1;
        }
        var segments = new List<(int A, int B, EntityObject Source)>();
        var seen = new HashSet<(int, int)>();
        var raw = new List<((double X, double Y) A, (double X, double Y) B, EntityObject Source, bool Straight)>();
        foreach (var entity in entities.Where(e => e is Line or Arc))
        {
            var points = Flatten(entity);
            for (int i = 1; i < points.Count; i++) raw.Add((points[i - 1], points[i], entity, entity is Line));
        }
        if (raw.Count > MaxSegments) return null;
        foreach (var piece in raw) { Node(piece.A); Node(piece.B); }
        foreach (var piece in raw)
        {
            int a = Node(piece.A), b = Node(piece.B);
            if (a == b) continue;
            var stops = new List<(double T, int Id)> { (0, a), (1, b) };
            if (piece.Straight)
            {
                // Teise joone ots keset seda joont: joon jagatakse seal, muidu ei oleks ühenduskoht sõlm.
                double dx = piece.B.X - piece.A.X, dy = piece.B.Y - piece.A.Y, length2 = dx * dx + dy * dy;
                for (int id = 0; id < nodes.Count; id++)
                {
                    if (id == a || id == b) continue;
                    double t = ((nodes[id].X - piece.A.X) * dx + (nodes[id].Y - piece.A.Y) * dy) / length2;
                    if (t <= 0 || t >= 1) continue;
                    double px = piece.A.X + t * dx - nodes[id].X, py = piece.A.Y + t * dy - nodes[id].Y;
                    if (px * px + py * py <= Join * Join) stops.Add((t, id));
                }
                stops.Sort((x, y) => x.T.CompareTo(y.T));
            }
            for (int i = 1; i < stops.Count; i++)
            {
                int from = stops[i - 1].Id, to = stops[i].Id;
                if (from == to || !seen.Add((Math.Min(from, to), Math.Max(from, to)))) continue;
                segments.Add((from, to, piece.Source));
            }
        }
        // Lahtised otsad ära, kuni neid enam ei ole.
        var alive = Enumerable.Repeat(true, segments.Count).ToArray();
        var degree = new int[nodes.Count];
        foreach (var s in segments) { degree[s.A]++; degree[s.B]++; }
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < segments.Count; i++)
            {
                if (!alive[i] || (degree[segments[i].A] > 1 && degree[segments[i].B] > 1)) continue;
                alive[i] = false; degree[segments[i].A]--; degree[segments[i].B]--; changed = true;
            }
        }
        var at = new Dictionary<int, List<int>>();
        for (int i = 0; i < segments.Count; i++)
        {
            if (!alive[i]) continue;
            foreach (int node in new[] { segments[i].A, segments[i].B })
            {
                if (!at.TryGetValue(node, out var list)) at[node] = list = new List<int>();
                list.Add(i);
            }
        }
        var group = new int[segments.Count];
        Array.Fill(group, -1);
        int groups = 0;
        for (int i = 0; i < segments.Count; i++)
        {
            if (!alive[i] || group[i] >= 0) continue;
            var queue = new Queue<int>(); queue.Enqueue(i); group[i] = groups;
            while (queue.Count > 0)
            {
                int s = queue.Dequeue();
                foreach (int node in new[] { segments[s].A, segments[s].B })
                    foreach (int next in at[node])
                        if (group[next] < 0) { group[next] = groups; queue.Enqueue(next); }
            }
            groups++;
        }
        for (int g = 0; g < groups; g++)
        {
            var own = Enumerable.Range(0, segments.Count).Where(i => group[i] == g).ToList();
            int start = own.SelectMany(i => new[] { segments[i].A, segments[i].B }).OrderBy(n => nodes[n].X).ThenBy(n => nodes[n].Y).First();
            // Välispiir: vasakpoolseimast sõlmest, igas sõlmes kõige välimine pööre.
            var loop = new Loop();
            var used = new HashSet<int>();
            int node = start, previous = -1, first = -1;
            double backX = -1, backY = 0;
            for (int step = 0; step <= own.Count + 2; step++)
            {
                int chosen = -1; double bestAngle = -1;
                foreach (int s in at[node])
                {
                    if (s == previous && at[node].Count > 1) continue;
                    int other = segments[s].A == node ? segments[s].B : segments[s].A;
                    double dx = nodes[other].X - nodes[node].X, dy = nodes[other].Y - nodes[node].Y;
                    double angle = Math.Atan2(backX * dy - backY * dx, backX * dx + backY * dy);
                    if (angle <= 1e-9) angle += 2 * Math.PI;
                    if (angle > bestAngle) { bestAngle = angle; chosen = s; }
                }
                if (chosen < 0) break;
                if (first < 0) first = chosen; else if (node == start && chosen == first) break;
                used.Add(chosen);
                loop.Points.Add(nodes[node]);
                int next = segments[chosen].A == node ? segments[chosen].B : segments[chosen].A;
                backX = nodes[node].X - nodes[next].X; backY = nodes[node].Y - nodes[next].Y;
                previous = chosen; node = next;
            }
            // Piirikäik, mis ei jõua algusesse tagasi (kujusid ühendav joon, pilu kontuuris): rühma ei tohi vaikselt vahele jätta – siis kaoks ava
            // või saaks detailiks väljalõige. Otsus jääb üldisele puhastajale.
            if (node != start || loop.Points.Count < 3) return null;
            loop.Sources = used.Select(s => segments[s].Source).Distinct().ToList();
            double area = 0;
            for (int i = 0, j = loop.Points.Count - 1; i < loop.Points.Count; j = i++) area += loop.Points[j].X * loop.Points[i].Y - loop.Points[i].X * loop.Points[j].Y;
            loop.Area = Math.Abs(area) / 2;
            loop.MinX = loop.Points.Min(p => p.X); loop.MaxX = loop.Points.Max(p => p.X); loop.MinY = loop.Points.Min(p => p.Y); loop.MaxY = loop.Points.Max(p => p.Y);
            var left = own.Where(s => !used.Contains(s)).ToList();
            var root = new Dictionary<int, int>();
            int Find(int n) { while (root.TryGetValue(n, out int up) && up != n) n = up; return n; }
            foreach (int s in left)
            {
                int a = Find(segments[s].A), b = Find(segments[s].B);
                if (a == b) return null;
                root[a] = b; root.TryAdd(b, b);
            }
            inner += left.Select(s => segments[s].Source).Distinct().Count(source => !loop.Sources.Contains(source));
            loops.Add(loop);
        }
        return loops;
    }
}
