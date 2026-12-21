using System.Globalization;
using System.IO.Compression;
using DxfSorter.Import;

namespace DxfSorter.Web.Services;

/// <summary>Veebiversiooni ühised seaded.</summary>
public static class WebApp
{
    /// <summary>Veebiversiooni number projektist (DxfSorter.Web.csproj Version, sama mis Windowsi programmil).</summary>
    public static readonly string Version = typeof(WebApp).Assembly.GetName().Version?.ToString(3) ?? "";
    /// <summary>Brauseri mälus olev kaust (WebAssembly failisüsteem): failid ei lahku brauserist.</summary>
    public const string WorkRoot = "/tmp/lehemeister";

    public static string NewFolder(string kind)
    {
        var folder = Path.Combine(WorkRoot, kind, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    public static string Ext(string file) => Path.GetExtension(file).ToLowerInvariant();

    /// <summary>Kausta failid ZIP-iks (alamkaustad, nt 12mm/, jäävad alles).</summary>
    public static byte[] Zip(string folder, IEnumerable<string> files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            foreach (var file in files)
            {
                var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var target = entry.Open();
                using var source = File.OpenRead(file);
                source.CopyTo(target);
            }
        }
        return memory.ToArray();
    }
}

/// <summary>Detailide eraldaja tulemus: tavaline eraldaja (PART_NAME, positsioonitabel, sildita) ja/või viidetega plaadid.</summary>
public sealed class SortJob
{
    public string Original = "";
    public string Prepared = "";
    public Drawing Drawing;
    public LeaderPlateDrawing Plates;
    public List<string> Notes = new();
    public string Error;
}

/// <summary>
/// Sama tee mis Windowsi peaaknas "Ava CAD-fail…": DWG teisendatakse ilma välise mootorita DXF-iks, DXF valmistatakse ette
/// (NativeDxfPreparation, muidu DxfNormalization), siis Drawing.FromSource. Lisaks loetakse viidetega plaadid (LeaderPlateDrawing).
/// </summary>
public static class SortWork
{
    public static SortJob Read(string file, double boltClearance)
    {
        var job = new SortJob { Original = file };
        try
        {
            job.Plates = LeaderPlateDrawing.TryRead(file, boltClearance);
        }
        catch (Exception ex)
        {
            job.Notes.Add("Viidetega plaate ei saanud lugeda: " + ex.Message);
        }

        try
        {
            var source = file;
            string originalFile = null;
            if (WebApp.Ext(file) == ".dwg")
            {
                var converted = Path.Combine(WebApp.NewFolder("dwg"), Path.GetFileNameWithoutExtension(file) + ".dxf");
                string reason = null, skipped = null, skippedGeometry = null;
                if (!NativeDwgConversion.TryConvertForExtraction(file, converted, ref reason, ref skipped, ref skippedGeometry))
                    throw new InvalidDataException("DWG-d ei saanud DXF-iks teisendada: " + reason);
                if (skipped != null || skippedGeometry != null) job.Notes.Add(NativeDwgConversion.DescribeSkipped(skipped, skippedGeometry));
                source = converted;
                originalFile = file;
            }
            if (DxfPreparation.NeedsPreparationForExtraction(source))
            {
                var output = Path.Combine(WebApp.NewFolder("prepared"), Path.GetFileNameWithoutExtension(file) + "_ettevalmistatud.dxf");
                if (!NativeDxfPreparation.TryPrepareFlatNormals(source, output))
                {
                    var result = DxfNormalization.Normalize(source, output);
                    job.Notes.AddRange(result.Warnings);
                }
                originalFile ??= file;
                source = output;
            }
            job.Prepared = source;
            job.Drawing = Drawing.FromSource(source, originalFile);
        }
        catch (Exception ex)
        {
            job.Error = ex.Message;
        }
        return job;
    }

    public static string ModeName(Drawing drawing) => drawing.Mode switch
    {
        DrawingMode.PartName => "infotekstid PART_NAME / QUANTITY / THICKNESS",
        DrawingMode.PositionTable => "positsioonitabel",
        DrawingMode.Unlabelled => "sildita joonis: kinnita nimi, kogus ja paksus",
        _ => drawing.Mode.ToString()
    };

    public static (string Name, byte[] Data) ExportParts(SortJob job, string prefix, bool labels, bool quantity)
    {
        var folder = WebApp.NewFolder("export");
        var files = job.Drawing.Export(folder, prefix ?? "", labels, quantity);
        if (files.Count == 0) throw new InvalidOperationException("Salvestamiseks valmis detaile ei ole.");
        return (Stem(job) + "_detailid.zip", WebApp.Zip(folder, files));
    }

    public static (string Name, byte[] Data) ExportPlates(SortJob job, string prefix, bool quantity)
    {
        var folder = WebApp.NewFolder("plates");
        var files = job.Plates.Export(folder, prefix ?? "", quantity);
        if (files.Count == 0) throw new InvalidOperationException("Ühtegi plaati pole valitud.");
        return (Stem(job) + "_plaadid.zip", WebApp.Zip(folder, files));
    }

    public static string Stem(SortJob job) => Path.GetFileNameWithoutExtension(job.Original);

    public static string Fmt(double value) => double.IsFinite(value) ? value.ToString("0.##", CultureInfo.CurrentCulture) : "";

    /// <summary>Kas fail on PDF või pilt, mis loetakse enne eraldajat vektoriks (Windowsi ImportForm).</summary>
    public static bool NeedsImport(string file) => WebApp.Ext(file) == ".pdf" || ImageImporter.IsRaster(file);

    /// <summary>
    /// PDF või pilt → vektorjoonis samade seadetega mis Windowsi "PDF → DXF" aknas (ImportForm.RunPreview).
    /// Pildi laius mm (kontuuride kogulaius) skaleerib tulemuse; PDF-il mõõtkava tegur (1:2 → 2).
    /// </summary>
    public static VectorDrawing ImportVector(string file, ImportSettings settings)
    {
        var raster = new RasterOptions
        {
            Threshold = settings.AutoThreshold ? null : settings.Threshold,
            DarkIsMaterial = !settings.LightIsMaterial,
            FillOutlines = settings.Outline,
            MorphologyRadius = settings.Smoothing,
            SimplifyPixels = settings.Simplify,
            MinHoleAreaMm = settings.MinHole,
            MillimetresPerPixel = 1.0
        };
        VectorDrawing result;
        if (WebApp.Ext(file) == ".pdf")
        {
            result = PdfImporter.Import(file, new PdfImportOptions
            {
                Page = settings.Page,
                ScaleFactor = settings.PdfScale,
                IncludeTexts = settings.PdfTexts,
                BendingGeometry = false,
                Raster = raster
            });
        }
        else
        {
            result = ImageImporter.Import(ImageImporter.Load(file), raster);
            if (result.Bounds().HasValue) result.ScaleToWidth(settings.WidthMm);
        }
        result.MoveToOrigin();
        return result;
    }

    /// <summary>Pildi laius mm pildi DPI järgi (kui pildis on), muidu null.</summary>
    public static double? ImageWidthFromDpi(string file)
    {
        var image = ImageImporter.Load(file);
        var perPixel = ImageImporter.MillimetresPerPixelFromDpi(image);
        return perPixel.HasValue ? Math.Clamp(Math.Round(image.Width * perPixel.Value, 2), 1, 100000) : null;
    }

    /// <summary>Imporditud vektorjoonis DXF-iks ja eraldajasse (sildita režiim, nagu Windowsis pärast "Ava eraldajas").</summary>
    public static SortJob ReadImported(string original, VectorDrawing drawing, double boltClearance)
    {
        if (drawing.ClosedCount == 0) throw new InvalidDataException("Suletud kontuure ei leitud: muuda läve, režiimi või silumist.");
        var target = Path.Combine(WebApp.NewFolder("import"), Path.GetFileNameWithoutExtension(original) + ".dxf");
        drawing.SaveDxf(target);
        var job = Read(target, boltClearance);
        job.Notes.InsertRange(0, drawing.Notes);
        return job;
    }

    /// <summary>
    /// Joonise eelvaade SVG-na (maailmakoordinaadid, y üles): kogu joonis hallilt, valitud detail rõhutatult.
    /// viewBox-i y on -Y, seega klõpsu punkt (x, y) on joonisel (x, -y).
    /// </summary>
    public static string PreviewSvg(Drawing drawing, Part selected, string id, bool zoomToSelected = false)
    {
        var extent = drawing.Extent;
        if (zoomToSelected && selected != null)
        {
            var box = ShapeBounds(drawing.PartShapes(selected));
            if (box.HasValue) extent = box.Value;
        }
        var w = Math.Max(extent.MaxX - extent.MinX, 1);
        var h = Math.Max(extent.MaxY - extent.MinY, 1);
        var pad = Math.Max(w, h) * (zoomToSelected ? 0.15 : 0.03);
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var sb = new System.Text.StringBuilder();
        sb.Append($"<svg id=\"{id}\" class=\"preview-svg-inner\" xmlns=\"http://www.w3.org/2000/svg\" preserveAspectRatio=\"xMidYMid meet\" viewBox=\"{N(extent.MinX - pad)} {N(-extent.MaxY - pad)} {N(w + 2 * pad)} {N(h + 2 * pad)}\">");
        sb.Append("<g transform=\"scale(1,-1)\" fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");
        sb.Append("<g stroke=\"#9aa9b8\" stroke-width=\"1\">");
        foreach (var shape in drawing.Shapes()) AppendShape(sb, shape, N);
        sb.Append("</g>");
        if (selected != null)
        {
            sb.Append("<g stroke=\"#006278\" stroke-width=\"2.5\">");
            foreach (var shape in drawing.PartShapes(selected)) AppendShape(sb, shape, N);
            sb.Append("</g>");
        }
        sb.Append("</g></svg>");
        return sb.ToString();
    }

    private static (double MinX, double MinY, double MaxX, double MaxY)? ShapeBounds(IEnumerable<DrawingShape> shapes)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        void Add(double x, double y)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y)) return;
            minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
        }
        foreach (var s in shapes)
        {
            switch (s.Kind)
            {
                case ShapeKind.Line: Add(s.X1, s.Y1); Add(s.X2, s.Y2); break;
                case ShapeKind.Circle:
                case ShapeKind.Arc: Add(s.CenterX - s.Radius, s.CenterY - s.Radius); Add(s.CenterX + s.Radius, s.CenterY + s.Radius); break;
                case ShapeKind.Polyline: foreach (var v in s.Vertices) Add(v.X, v.Y); break;
            }
        }
        return minX <= maxX ? (minX, minY, maxX, maxY) : null;
    }

    private static void AppendShape(System.Text.StringBuilder sb, DrawingShape shape, Func<double, string> n)
    {
        const string stroke = " vector-effect=\"non-scaling-stroke\"";
        switch (shape.Kind)
        {
            case ShapeKind.Line:
                sb.Append($"<line x1=\"{n(shape.X1)}\" y1=\"{n(shape.Y1)}\" x2=\"{n(shape.X2)}\" y2=\"{n(shape.Y2)}\"{stroke}/>");
                break;
            case ShapeKind.Circle:
                sb.Append($"<circle cx=\"{n(shape.CenterX)}\" cy=\"{n(shape.CenterY)}\" r=\"{n(shape.Radius)}\"{stroke}/>");
                break;
            case ShapeKind.Arc:
            {
                var a0 = shape.StartAngle * Math.PI / 180;
                var a1 = shape.EndAngle * Math.PI / 180;
                var sweep = a1 - a0;
                while (sweep <= 0) sweep += 2 * Math.PI;
                var x1 = shape.CenterX + shape.Radius * Math.Cos(a0); var y1 = shape.CenterY + shape.Radius * Math.Sin(a0);
                var x2 = shape.CenterX + shape.Radius * Math.Cos(a1); var y2 = shape.CenterY + shape.Radius * Math.Sin(a1);
                sb.Append($"<path d=\"M{n(x1)} {n(y1)} A{n(shape.Radius)} {n(shape.Radius)} 0 {(sweep > Math.PI ? 1 : 0)} 1 {n(x2)} {n(y2)}\"{stroke}/>");
                break;
            }
            case ShapeKind.Polyline:
            {
                var v = shape.Vertices;
                if (v.Count < 2) break;
                var d = new System.Text.StringBuilder($"M{n(v[0].X)} {n(v[0].Y)}");
                var count = shape.Closed ? v.Count : v.Count - 1;
                for (var i = 0; i < count; i++)
                {
                    var a = v[i];
                    var b = v[(i + 1) % v.Count];
                    if (Math.Abs(a.Bulge) < 1e-9)
                    {
                        d.Append($" L{n(b.X)} {n(b.Y)}");
                        continue;
                    }
                    var angle = 4 * Math.Atan(Math.Abs(a.Bulge));
                    var chord = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                    var r = chord / (2 * Math.Sin(angle / 2));
                    d.Append($" A{n(r)} {n(r)} 0 {(angle > Math.PI ? 1 : 0)} {(a.Bulge > 0 ? 1 : 0)} {n(b.X)} {n(b.Y)}");
                }
                if (shape.Closed) d.Append(" Z");
                sb.Append($"<path d=\"{d}\"{stroke}/>");
                break;
            }
        }
    }
}

/// <summary>PDF/pildi impordi seaded (Windowsi ImportForm vaikeväärtused).</summary>
public sealed class ImportSettings
{
    public int Page { get; set; } = 1;
    public double PdfScale { get; set; } = 1;
    public bool PdfTexts { get; set; } = true;
    public double WidthMm { get; set; } = 100;
    public bool Outline { get; set; } = true;
    public bool LightIsMaterial { get; set; }
    public bool AutoThreshold { get; set; } = true;
    public int Threshold { get; set; } = 128;
    public int Smoothing { get; set; } = 1;
    public double Simplify { get; set; } = 1;
    public double MinHole { get; set; } = 1;
}

/// <summary>Joonise puhastaja (DrawingCleaner): sama kontroll ja väljund mis Windowsi programmis.</summary>
public sealed class CleanJob
{
    public string File = "";
    public CleaningPlan Plan;
    public string Error;
    // Lõikepikkus ja sisselõiked tabelisse (1.13.11); null, kui eelvaadet ei saa lugeda.
    public SceneSummary Total;
    // Algne joonis vaatamiseks (tekstiotsing, mõõtmine): loetakse esimesel vajadusel.
    public DrawingScene Source;
    public string SourceNote;
}

public static class CleanWork
{
    public static CleanJob Analyze(string file, CleaningOptions options)
    {
        var job = new CleanJob { File = file };
        try { job.Plan = DrawingCleaner.Analyze(file, options); }
        catch (Exception ex) { job.Error = ex.Message; }
        if (job.Plan != null && job.Plan.KeptCount > 0)
        {
            try { job.Total = job.Plan.Scene().Summary(contours: false); }
            catch (Exception) { job.Total = null; }
        }
        return job;
    }

    /// <summary>Algne joonis ilma midagi eemaldamata (sama mis Windowsi vaataja "Algne joonis").</summary>
    public static DrawingScene SourceScene(CleanJob job)
    {
        if (job.Source == null)
        {
            string note = null;
            job.Source = DrawingCleaner.AnalyzeForViewing(job.File, ref note).Scene();
            job.SourceNote = note;
        }
        return job.Source;
    }

    /// <summary>
    /// Vaataja SVG (1.13.11): nähtavate kihtide jooned, tekstid, otsingu vasted ja mõõtmise märgid. viewBox-i y on -Y, seega klõpsu
    /// punkt (x, y) on joonisel (x, -y). SnapRadius = haaramise raadius joonise ühikutes.
    /// </summary>
    public static string SceneSvg(DrawingScene scene, ICollection<string> hidden, string id, IList<SceneText> hits, SceneSnap a, SceneSnap b, SceneContour contour, ScenePick pick, out double snapRadius, SceneDifference difference = null)
    {
        snapRadius = 1;
        var curves = scene.Entities.SelectMany(e => e.Curves).ToList();
        // Võrdluse korral peab mahtuma ka teise joonise osa, mida selles joonises ei ole.
        if (difference != null) curves.AddRange(difference.OnlySecond);
        double minX, minY, maxX, maxY;
        if (curves.Count > 0)
        {
            var boxes = curves.Select(c => c.Bounds()).ToList();
            minX = boxes.Min(v => v.MinX); maxX = boxes.Max(v => v.MaxX); minY = boxes.Min(v => v.MinY); maxY = boxes.Max(v => v.MaxY);
        }
        else if (scene.Texts.Count > 0)
        {
            minX = scene.Texts.Min(t => t.X); maxX = scene.Texts.Max(t => t.X); minY = scene.Texts.Min(t => t.Y); maxY = scene.Texts.Max(t => t.Y);
        }
        else return "";
        var w = Math.Max(maxX - minX, 1); var h = Math.Max(maxY - minY, 1); var pad = Math.Max(w, h) * 0.03;
        var unit = Math.Max(w, h);
        snapRadius = unit * 0.012;
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        const string thin = " vector-effect=\"non-scaling-stroke\"";
        void Append(System.Text.StringBuilder d, Laser.LaserCurve c)
        {
            switch (c.Kind)
            {
                case Laser.LaserCurveKind.Line:
                    d.Append($"M{N(c.X1)} {N(c.Y1)}L{N(c.X2)} {N(c.Y2)}");
                    break;
                case Laser.LaserCurveKind.Circle:
                    d.Append($"M{N(c.CX + c.Radius)} {N(c.CY)}A{N(c.Radius)} {N(c.Radius)} 0 1 1 {N(c.CX - c.Radius)} {N(c.CY)}A{N(c.Radius)} {N(c.Radius)} 0 1 1 {N(c.CX + c.Radius)} {N(c.CY)}");
                    break;
                default:
                    d.Append($"M{N(c.X1)} {N(c.Y1)}A{N(c.Radius)} {N(c.Radius)} 0 {(Math.Abs(c.Sweep()) > Math.PI ? 1 : 0)} {(c.Ccw ? 1 : 0)} {N(c.X2)} {N(c.Y2)}");
                    break;
            }
        }
        var sb = new System.Text.StringBuilder();
        sb.Append($"<svg id=\"{id}\" xmlns=\"http://www.w3.org/2000/svg\" preserveAspectRatio=\"xMidYMid meet\" viewBox=\"{N(minX - pad)} {N(-maxY - pad)} {N(w + 2 * pad)} {N(h + 2 * pad)}\">");
        sb.Append("<g transform=\"scale(1,-1)\" fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");
        if (contour != null && contour.Outline.Points.Count >= 3)
        {
            var d = new System.Text.StringBuilder();
            foreach (var loop in new[] { contour.Outline }.Concat(contour.Outline.Children))
                d.Append('M').Append(string.Join("L", loop.Points.Select(p => N(p.X) + " " + N(p.Y)))).Append('Z');
            sb.Append($"<path d=\"{d}\" fill=\"#ffaa00\" fill-opacity=\"0.25\" fill-rule=\"evenodd\" stroke=\"none\"/>");
        }
        var all = new System.Text.StringBuilder();
        if (difference == null)
        {
            foreach (var curve in scene.Visible(hidden).SelectMany(e => e.Curves)) Append(all, curve);
            sb.Append($"<path d=\"{all}\" stroke=\"#12263b\" stroke-width=\"1\"{thin}/>");
        }
        else
        {
            // Võrdlus: ühised jooned hallid, ainult selles joonises punased, ainult teises rohelised.
            var first = new System.Text.StringBuilder(); var second = new System.Text.StringBuilder();
            foreach (var curve in difference.Common) Append(all, curve);
            foreach (var curve in difference.OnlyFirst) Append(first, curve);
            foreach (var curve in difference.OnlySecond) Append(second, curve);
            sb.Append($"<path d=\"{all}\" stroke=\"#a5aab2\" stroke-width=\"1\"{thin}/>");
            sb.Append($"<path d=\"{first}\" stroke=\"#d71919\" stroke-width=\"2.5\"{thin}/>");
            sb.Append($"<path d=\"{second}\" stroke=\"#00963c\" stroke-width=\"2.5\"{thin}/>");
        }
        if (contour != null)
        {
            var d = new System.Text.StringBuilder();
            foreach (var curve in contour.Outline.Curves) Append(d, curve);
            sb.Append($"<path d=\"{d}\" stroke=\"#e07800\" stroke-width=\"2.5\"{thin}/>");
        }
        if (pick != null)
        {
            var d = new System.Text.StringBuilder();
            foreach (var curve in pick.Entity.Curves) Append(d, curve);
            sb.Append($"<path d=\"{d}\" stroke=\"#e07800\" stroke-width=\"3.5\"{thin}/>");
        }
        if (a != null)
        {
            if (b != null) sb.Append($"<line x1=\"{N(a.X)}\" y1=\"{N(a.Y)}\" x2=\"{N(b.X)}\" y2=\"{N(b.Y)}\" stroke=\"#d61f45\" stroke-width=\"2\"{thin}/>");
            foreach (var point in new[] { a, b })
                if (point != null) sb.Append($"<circle cx=\"{N(point.X)}\" cy=\"{N(point.Y)}\" r=\"{N(unit * 0.006)}\" stroke=\"#d61f45\" stroke-width=\"2\"{thin}/>");
        }
        sb.Append("</g>");
        // Tekstid peegeldamata rühmas (y = -Y); kuni 3000, et suur joonis brauserit ei koormaks.
        sb.Append("<g fill=\"#7b8794\" font-family=\"Segoe UI, Arial, sans-serif\">");
        var marked = hits == null ? new HashSet<SceneText>() : new HashSet<SceneText>(hits);
        foreach (var text in scene.VisibleTexts(hidden).Take(3000))
        {
            var size = text.Height > 0 ? text.Height : unit * 0.01;
            var rotate = Math.Abs(text.Angle) > 0.01 ? $" transform=\"rotate({N(-text.Angle)} {N(text.X)} {N(-text.Y)})\"" : "";
            if (marked.Contains(text))
            {
                sb.Append($"<circle cx=\"{N(text.X)}\" cy=\"{N(-text.Y)}\" r=\"{N(unit * 0.008)}\" fill=\"#ffd200\" fill-opacity=\"0.5\" stroke=\"#e07800\" stroke-width=\"2\"{thin}/>");
                sb.Append($"<text x=\"{N(text.X)}\" y=\"{N(-text.Y)}\" font-size=\"{N(size)}\" fill=\"#000\"{rotate}>{System.Net.WebUtility.HtmlEncode(text.Value)}</text>");
            }
            else sb.Append($"<text x=\"{N(text.X)}\" y=\"{N(-text.Y)}\" font-size=\"{N(size)}\"{rotate}>{System.Net.WebUtility.HtmlEncode(text.Value)}</text>");
        }
        sb.Append("</g></svg>");
        if (scene.Omitted > 0) sb.Append($"<div class=\"muted\">Eelvaates ei näidata {scene.Omitted} objekti.</div>");
        return sb.ToString();
    }

    /// <summary>laserReady: väljund nagu käsitsi puhastatud tootmisfailides (LaserReady: kiht WHITE, nullpunkt nurgas, painded kihil YELLOW).</summary>
    public static (string Name, byte[] Data) Export(CleanJob job, bool laserReady = false, List<string> notes = null)
    {
        var target = Path.Combine(WebApp.NewFolder("clean"), Path.GetFileNameWithoutExtension(job.File) + (OutputNaming.KeepOriginalName ? ".dxf" : laserReady ? "_laser.dxf" : "_puhastatud.dxf"));
        if (laserReady) notes?.Add(Path.GetFileName(target) + ": " + LaserReady.Export(job.Plan, target).Text()); else job.Plan.Export(target);
        return (Path.GetFileName(target), File.ReadAllBytes(target));
    }

    public static (string Name, byte[] Data) ExportAll(IEnumerable<CleanJob> jobs, bool laserReady = false, List<string> notes = null)
    {
        var folder = WebApp.NewFolder("clean");
        var files = new List<string>();
        foreach (var job in jobs.Where(j => j.Plan != null && j.Plan.KeptCount > 0))
        {
            var target = Path.Combine(folder, Path.GetFileNameWithoutExtension(job.File) + (OutputNaming.KeepOriginalName ? ".dxf" : laserReady ? "_laser.dxf" : "_puhastatud.dxf"));
            // Originaalnimega võivad a.dxf ja a.dwg anda sama nime: teine saab _2.
            for (var n = 2; files.Contains(target, StringComparer.OrdinalIgnoreCase); n++)
                target = Path.Combine(folder, Path.GetFileNameWithoutExtension(job.File) + "_" + n.ToString(CultureInfo.InvariantCulture) + ".dxf");
            if (laserReady) notes?.Add(Path.GetFileName(target) + ": " + LaserReady.Export(job.Plan, target).Text()); else job.Plan.Export(target);
            files.Add(target);
        }
        if (files.Count == 0) throw new InvalidOperationException("Puhastatud jooniseid ei ole.");
        return ("puhastatud_joonised.zip", WebApp.Zip(folder, files));
    }

    /// <summary>
    /// Puhastatud joonise eelvaade SVG-na: sama mis Windowsi "Vaata kontuure" (DrawingPreviewForm.Gather) — sirged, kaared, ringid,
    /// polüjooned, ellipsid, splainid ja plokid lahti; tekst, mõõdud ja täited ei ole lõikegeomeetria.
    /// </summary>
    public static string PreviewSvg(CleanJob job)
    {
        var document = job.Plan.CreatePreviewDocument();
        document.Entities.ActiveLayout = "Model";
        var paths = new List<netDxf.Vector3[]>();
        var omitted = 0;
        Gather(document.Entities.All, 0, paths, ref omitted);
        if (paths.Count == 0) return "";
        double minX = paths.SelectMany(p => p).Min(p => p.X), maxX = paths.SelectMany(p => p).Max(p => p.X);
        double minY = paths.SelectMany(p => p).Min(p => p.Y), maxY = paths.SelectMany(p => p).Max(p => p.Y);
        var w = Math.Max(maxX - minX, 1); var h = Math.Max(maxY - minY, 1); var pad = Math.Max(w, h) * 0.03;
        string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        var sb = new System.Text.StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" preserveAspectRatio=\"xMidYMid meet\" viewBox=\"{N(minX - pad)} {N(-maxY - pad)} {N(w + 2 * pad)} {N(h + 2 * pad)}\">");
        sb.Append("<g transform=\"scale(1,-1)\" fill=\"none\" stroke=\"#12263b\" stroke-width=\"1\" stroke-linejoin=\"round\">");
        foreach (var path in paths)
            sb.Append("<polyline vector-effect=\"non-scaling-stroke\" points=\"").Append(string.Join(" ", path.Select(p => N(p.X) + "," + N(p.Y)))).Append("\"/>");
        sb.Append("</g></svg>");
        if (omitted > 0) sb.Append($"<div class=\"muted\">Eelvaates ei näidata {omitted} objekti.</div>");
        return sb.ToString();
    }

    private static void Gather(IEnumerable<netDxf.Entities.EntityObject> entities, int depth, List<netDxf.Vector3[]> paths, ref int omitted)
    {
        foreach (var entity in entities)
        {
            if (paths.Count >= 20000 || depth > 12) { omitted++; continue; }
            netDxf.Vector3[] points = null;
            switch (entity)
            {
                case netDxf.Entities.Line line: points = new[] { line.StartPoint, line.EndPoint }; break;
                case netDxf.Entities.Circle circle: points = PolyPoints(circle.ToPolyline2D(128)); break;
                case netDxf.Entities.Arc arc: points = PolyPoints(arc.ToPolyline2D(96)); break;
                case netDxf.Entities.Polyline2D poly: points = PolyPoints(poly); break;
                case netDxf.Entities.Polyline3D poly3:
                    points = poly3.PolygonalVertexes(96).ToArray();
                    if (poly3.IsClosed && points.Length > 0) points = points.Append(points[0]).ToArray();
                    break;
                case netDxf.Entities.Ellipse ellipse: points = PolyPoints(ellipse.ToPolyline2D(128)); break;
                case netDxf.Entities.Spline spline: points = spline.PolygonalVertexes(160).ToArray(); break;
                case netDxf.Entities.Insert insert: Gather(insert.Explode(), depth + 1, paths, ref omitted); break;
                default:
                    if (!(entity is netDxf.Entities.Text || entity is netDxf.Entities.MText || entity is netDxf.Entities.Dimension || entity is netDxf.Entities.Leader || entity is netDxf.Entities.Hatch)) omitted++;
                    break;
            }
            if (points == null || points.Length < 2) continue;
            if (points.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y))) paths.Add(points); else omitted++;
        }
    }

    private static netDxf.Vector3[] PolyPoints(netDxf.Entities.Polyline2D poly)
    {
        var points = netDxf.MathHelper.Transform(poly.PolygonalVertexes(96), poly.Normal, poly.Elevation).ToArray();
        if (poly.IsClosed && points.Length > 0) points = points.Append(points[0]).ToArray();
        return points;
    }
}
