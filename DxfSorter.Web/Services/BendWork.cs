using System.Globalization;
using System.Text;
using DxfSorter.Bending;
using DxfSorter.Import;
using DxfSorter.StepImport;

namespace DxfSorter.Web.Services;

/// <summary>Joonisest loetud detail: laotus (lõikekontuur ja avad), paindejooned märgetega ja joonise andmed.</summary>
public sealed class LoadedPart
{
    public string Name = "detail";
    public string Pdf;
    public string Cad;
    public FlatBlank Blank;
    public List<DrawingBendMark> Marks = new();
    public DrawingFacts Facts = new();
    public string DrawingText = "";
    public string Source = "";
    public List<string> Notes = new();
}

/// <summary>Painutatud detaili arvutus valitud pingi, materjali ja tööriistadega.</summary>
public sealed class BendResult
{
    public StepShopResult Check;
    public StepShopResult Shop;
    /// <summary>Joonisest tehtud painutatud mudel (nurgaaruandega): „Kontrolli“ arvutab sellest teiste paaride lahtilaotuse.</summary>
    public SheetMetalModel Model;
    public BentMesh Mesh;
    public string StepFile;
    public int StepFaces;
    public List<string> Problems = new();
    public List<string> Notes = new();
    /// <summary>Töökoja lahtilaotuse nurki ei saanud taastada: laseri DXF-i ei pakuta.</summary>
    public bool ShopDxfBlocked;
    /// <summary>1.20.0: teravate nurgasälkude arv, kuhu saab nurga leevenduse pakkuda (0 = pakkumist ei ole).</summary>
    public int SharpCorners;
    /// <summary>Leevenduse ruudu külg mm (kahe painde ühine tsoon).</summary>
    public double ReliefSide;
}

/// <summary>
/// Sama tee mis Windowsi programmi "Ava joonis…" (BendCheckForm.DrawingFlat): PDF + laotuse DXF (märked PDF-ist, kontuur DXF-ist)
/// või DWG/DXF joonisleht (märked, paindejooned ja laotuse vaade joonisest endast, DrawingSheetBends). Failid on brauseri mälus.
/// </summary>
public static class BendWork
{
    public static string Fmt(double value) =>
        double.IsFinite(value) ? value.ToString("0.##", CultureInfo.CurrentCulture) : "";

    public static bool TryNumber(object value, out double number)
    {
        var text = (value?.ToString() ?? "").Trim().Replace("°", "").Replace(',', '.');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
    }

    public static string SafeName(string name)
    {
        var raw = string.IsNullOrWhiteSpace(name) ? "detail" : name.Trim();
        return string.Join("_", raw.Split(Path.GetInvalidFileNameChars()));
    }

    // ---- Joonise lugemine ----

    public static LoadedPart Read(IReadOnlyList<string> files)
    {
        var part = new LoadedPart();
        var pdf = files.FirstOrDefault(f => Ext(f) == ".pdf");
        var cads = files.Where(f => Ext(f) == ".dxf").Concat(files.Where(f => Ext(f) == ".dwg")).ToList();
        part.Pdf = pdf;
        part.Name = Path.GetFileNameWithoutExtension(pdf ?? cads.FirstOrDefault() ?? "detail");
        if (pdf == null && cads.Count == 0)
        {
            part.Notes.Add("Vali PDF, DXF või DWG.");
            return part;
        }

        var pdfText = "";
        if (pdf != null)
        {
            try { pdfText = PdfImporter.PlainText(pdf); }
            catch (Exception ex) { part.Notes.Add("PDF-i teksti ei saanud lugeda: " + ex.Message); }
        }

        // 1) PDF + laotuse DXF/DWG: märked PDF-ist, täpne kontuur CAD-failist.
        if (pdf != null && cads.Count > 0)
        {
            PdfBendMarks pdfMarks = null;
            try { pdfMarks = PdfBendMarks.Read(pdf); }
            catch (Exception ex) { part.Notes.Add("PDF-i paindemärkeid ei saanud lugeda: " + ex.Message); }
            if (pdfMarks != null && pdfMarks.Marks.Any(m => !double.IsNaN(m.Angle)))
            {
                foreach (var cad in cads)
                {
                    FlatBlank blank;
                    try { blank = FlatBlank.Load(cad); }
                    catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException)
                    {
                        part.Notes.Add(Path.GetFileName(cad) + " ei ole lahtilaotus: " + ex.Message);
                        continue;
                    }
                    var marks = MapPdfMarks(pdfMarks, blank, part.Notes);
                    if (marks == null || marks.Count == 0) continue;
                    part.Cad = cad;
                    part.Blank = blank;
                    part.Marks = marks;
                    part.DrawingText = pdfText + Environment.NewLine + SafeText(blank);
                    part.Facts = DrawingFacts.FromText(part.DrawingText);
                    part.Source = Path.GetFileName(pdf) + " + " + Path.GetFileName(cad);
                    part.Notes.AddRange(pdfMarks.Notes);
                    return part;
                }
            }
            else if (pdfMarks != null)
            {
                part.Notes.AddRange(pdfMarks.Notes);
            }
        }

        // 2) DWG/DXF joonisleht: märked ja lahtilaotuse vaade joonisest endast.
        foreach (var cad in cads)
        {
            DrawingSheetBends sheet;
            try { sheet = DrawingSheetBends.Read(cad, pdfText); }
            catch (Exception ex)
            {
                part.Notes.Add(Path.GetFileName(cad) + ": " + ex.Message);
                continue;
            }
            part.Notes.AddRange(sheet.Notes);
            if (sheet.Blank == null || sheet.Marks.Count == 0) continue;
            part.Cad = cad;
            part.Blank = sheet.Blank;
            part.Marks = sheet.Marks.ToList();
            part.DrawingText = pdfText + Environment.NewLine + SafeText(sheet.Blank);
            part.Facts = sheet.Facts ?? DrawingFacts.FromText(part.DrawingText);
            part.Source = Path.GetFileName(cad) + (pdf != null ? " (+ " + Path.GetFileName(pdf) + ")" : "");
            return part;
        }

        // 3) Ainult PDF, mis on profiilijoonis (lõige + eestvaade): lahtilaotus, avad ja painded joonisest, edasi nagu STEP
        //    (kasutaja soov 11.12.2026: PDF sama moodi kui STEP, info kohe olemas).
        // 1.13.95: ka siis, kui kaasa valitud DXF/DWG-st ei saanud midagi (kõrvalfail ei tohi PDF-i lugemist ära jätta).
        if (pdf != null)
        {
            var facts = DrawingFacts.FromText(pdfText);
            var profile = ReadProfileDrawing(pdf, pdfText, facts, part.Notes);
            if (profile != null)
            {
                part.Blank = profile.Blank;
                part.Marks = profile.Marks.ToList();
                part.DrawingText = pdfText;
                part.Facts = facts;
                if (!(part.Facts.Thickness > 0) && profile.Thickness > 0) part.Facts.Thickness = profile.Thickness;
                part.Source = Path.GetFileName(pdf) + " (profiilijoonis)";
                part.Notes.AddRange(profile.Notes);
                if (cads.Count > 0) part.Notes.Add("Kaasa valitud DXF/DWG-d ei kasutatud: detail on loetud PDF-ist. Võrdle mõõte selle failiga.");
                return part;
            }
        }

        // 4) Ainult PDF lahtilaotuse joonisega (DOWN/UP märked + PL-rida): lõikekontuur PDF-i lahtilaotuse vaatest.
        if (pdf != null && cads.Count == 0)
        {
            var view = ReadPdfView(pdf, pdfText, part.Notes);
            if (view.Blank != null)
            {
                part.Blank = view.Blank;
                part.Marks = view.Marks;
                part.DrawingText = pdfText;
                part.Facts = DrawingFacts.FromText(pdfText);
                part.Source = Path.GetFileName(pdf) + " (lahtilaotuse vaade)";
                return part;
            }
        }

        if (pdf != null && cads.Count == 0)
            part.Notes.Add("Lisa sama detaili DXF või DWG: ainult PDF-ist täpset lõikekontuuri ei saa.");
        else
            part.Notes.Add("Paindemärkeid (DOWN/UP 89° R 12) koos lahtilaotuse vaatega ei leitud.");
        return part;
    }

    /// <summary>PDF-joonisest detail; lugemise järjekord on Windowsiga ühine (PdfPartReader). Nothing, kui painetega detaili ei leitud.</summary>
    public static ProfileDrawingResult ReadProfileDrawing(string pdf, string pdfText, DrawingFacts facts, List<string> notes)
    {
        var reading = PdfPartReader.ReadPdfPart(pdf, facts, pdfText);
        if (reading.Result != null && !reading.Plate && reading.Result.Marks.Count > 0) return reading.Result;
        if (reading.Problem != "") notes.Add("PDF-profiilijoonis: " + reading.Problem);
        foreach (var error in reading.Errors) notes.Add("PDF-i lugemine: " + error.Split('\n')[0].Trim());
        return null;
    }

    private static string Ext(string file) => Path.GetExtension(file).ToLowerInvariant();

    private static string SafeText(FlatBlank blank)
    {
        try { return DrawingFacts.TextFromDocument(blank.Document); }
        catch (Exception) { return ""; }
    }

    /// <summary>PDF-i lahtilaotuse vaate kast seotakse DXF-i kontuuri kastiga (sama suurus mõlemas suunas), paindejooned lõigatakse kontuuriga.</summary>
    /// <summary>Ainult PDF: lahtilaotuse vaate kontuur (PdfBendMarks.ViewDocument) ja märked selle koordinaatides
    /// (Windowsis BendCheckForm.RunFlatDrawing sama haru).</summary>
    private static (FlatBlank Blank, List<DrawingBendMark> Marks) ReadPdfView(string pdf, string pdfText, List<string> notes)
    {
        PdfBendMarks pdfMarks;
        try { pdfMarks = PdfBendMarks.Read(pdf); }
        catch (Exception ex) { notes.Add("PDF-i paindemärkeid ei saanud lugeda: " + ex.Message); return (null, null); }
        if (!pdfMarks.HasBox || !pdfMarks.Marks.Any(m => !double.IsNaN(m.Angle))) return (null, null);
        var facts = DrawingFacts.FromText(pdfText ?? "");
        FlatBlank blank;
        try
        {
            var doc = pdfMarks.ViewDocument(pdfMarks.ViewScale(facts.DrawingScale, facts.FlatLength, facts.FlatWidth));
            if (doc == null) return (null, null);
            blank = FlatBlank.FromDocument(doc);
        }
        catch (InvalidDataException ex)
        {
            notes.Add("PDF-i lahtilaotuse vaatest ei saanud lõikekontuuri: " + ex.Message);
            return (null, null);
        }
        var marks = MapPdfMarks(pdfMarks, blank, notes);
        if (marks == null || marks.Count == 0) return (null, null);
        notes.AddRange(pdfMarks.Notes);
        notes.AddRange(pdfMarks.ViewNotes);
        notes.Add("Lõikekontuur on PDF-i lahtilaotuse vaatest: kontrolli mõõdud joonisega.");
        return (blank, marks);
    }

    private static List<DrawingBendMark> MapPdfMarks(PdfBendMarks pdfMarks, FlatBlank blank, List<string> notes)
    {
        if (!pdfMarks.HasBox)
        {
            notes.Add("PDF-is ei leitud lahtilaotuse vaadet (paksu joonega kontuuri).");
            return null;
        }
        var b = Bounds(blank);
        double boxW = pdfMarks.BoxMaxX - pdfMarks.BoxMinX, boxH = pdfMarks.BoxMaxY - pdfMarks.BoxMinY;
        if (boxW <= 1 || boxH <= 1 || b.W <= 1 || b.H <= 1) return null;
        double sx = b.W / boxW, sy = b.H / boxH;
        if (Math.Abs(sx - sy) / sx >= 0.02)
        {
            notes.Add("PDF-i lahtilaotuse vaate kuju ei klapi DXF-i kontuuriga (" + Fmt(b.W) + " × " + Fmt(b.H) + " mm).");
            return null;
        }
        var s = (sx + sy) / 2;
        var marks = new List<DrawingBendMark>();
        foreach (var m in pdfMarks.Marks.Where(q => !double.IsNaN(q.Angle))
                     .OrderBy(q => Math.Min(q.X1, q.X2)).ThenBy(q => Math.Min(q.Y1, q.Y2)))
        {
            var mark = new DrawingBendMark
            {
                Angle = m.Angle,
                Up = m.Up,
                Radius = m.Radius,
                Length = m.Length * s,
                X1 = b.MinX + (m.X1 - pdfMarks.BoxMinX) * s,
                Y1 = b.MinY + (m.Y1 - pdfMarks.BoxMinY) * s,
                X2 = b.MinX + (m.X2 - pdfMarks.BoxMinX) * s,
                Y2 = b.MinY + (m.Y2 - pdfMarks.BoxMinY) * s,
            };
            DrawingBendCheck.ClipToContour(mark, blank.Contour, pdfMarks.CompleteLines);
            marks.Add(mark);
        }
        return marks;
    }

    private static (double MinX, double MinY, double W, double H) Bounds(FlatBlank blank)
    {
        var xs = new List<double>();
        var ys = new List<double>();
        foreach (var segment in blank.Contour)
        {
            if (segment.IsArc)
            {
                var sweep = segment.A1 - segment.A0;
                if (sweep <= 0) sweep += 2 * Math.PI;
                for (var k = 0; k <= 36; k++)
                {
                    xs.Add(segment.CX + segment.R * Math.Cos(segment.A0 + sweep * k / 36));
                    ys.Add(segment.CY + segment.R * Math.Sin(segment.A0 + sweep * k / 36));
                }
            }
            else
            {
                xs.Add(segment.X1); xs.Add(segment.X2); ys.Add(segment.Y1); ys.Add(segment.Y2);
            }
        }
        if (xs.Count == 0) return (0, 0, 0, 0);
        return (xs.Min(), ys.Min(), xs.Max() - xs.Min(), ys.Max() - ys.Min());
    }

    // ---- Materjal ja tööriistad ----

    /// <summary>Joonise siseraadius: kõige sagedasem (0,1 mm täpsusega).</summary>
    public static double DrawingRadius(IEnumerable<DrawingBendMark> marks)
    {
        var radii = marks.Select(m => m.Radius).Where(r => double.IsFinite(r) && r > 0).Select(r => Math.Round(r, 1)).ToList();
        if (radii.Count == 0) return double.NaN;
        return radii.GroupBy(r => r).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
    }

    /// <summary>Joonise siseraadiusele lähim pingil lubatud paar (sama järjestus mis Windowsi programmi automaatvalikul).</summary>
    public static RadiusChoice ChooseTools(BystronicData data, BendSetup setup, double target)
    {
        if (data == null || setup.Material == null || !(setup.Thickness > 0) || !(target > 0)) return null;
        return BendAdvisor.RadiusChoices(data, setup.Material, setup.Thickness, target, setup.Die, setup.Punch, setup.Machine,
            false, 90, true).FirstOrDefault();
    }

    // ---- Arvutus ----

    public static BendResult Compute(LoadedPart part, BendSetup setup, string workFolder, bool cornerRelief = false)
    {
        var result = new BendResult();
        if (part?.Blank == null || part.Marks.Count == 0) return result;
        if (setup.Material == null || setup.Die == null || setup.Punch == null || !(setup.Thickness > 0))
        {
            result.Problems.Add("Vali materjal, paksus, matriits ja tempel.");
            return result;
        }
        result.Check = DrawingBendCheck.Check(part.Marks, setup, Workshop.Verified, part.Blank);

        // Painutatud tahkis STEP-iks ja selle lahtilaotus töökoja mahaarvamistega (nagu Windowsi programmi Painutuses).
        Directory.CreateDirectory(workFolder);
        var stepFile = Path.Combine(workFolder, SafeName(part.Name) + ".step");
        try
        {
            if (File.Exists(stepFile)) File.Delete(stepFile);
            // Kandik/kast nurgasälkudega: ristuvate painete kattuv nurk lõigatakse mudelist välja ja pannakse lahtilaotuses tagasi.
            var report = new BentSolidReport { SimplifyCorners = true };
            result.StepFaces = BentSolidStep.Write(stepFile, SafeName(part.Name), part.Blank.Contour, part.Blank.Holes, part.Marks, setup.Thickness, report, part.Blank.Cutouts);
            result.StepFile = stepFile;
            result.Notes.AddRange(report.Notes);
            // 1.20.0: nurga leevendus on kasutaja valik (pakkumine); linnukesega jääb see lahtilaotusse ja lõike-DXF-i.
            result.SharpCorners = report.SharpCornerCount;
            result.ReliefSide = report.ReliefSide;
            report.KeepCornerRelief = cornerRelief && report.SharpCornerCount > 0;
            var model = SheetMetalModel.Load(stepFile);
            model.Corners = report;
            result.Model = model;
            result.Shop = StepBending.ShopPattern(model, setup, Workshop.Verified, null);
            result.ShopDxfBlocked = result.Shop.CornersMissing;
        }
        catch (Exception ex)
        {
            result.Problems.Add("Painutatud mudelit ei saanud teha: " + ex.Message);
        }
        try
        {
            result.Mesh = BentModelBuilder.Build(part.Blank.Contour, part.Blank.Holes, part.Marks, setup.Thickness, part.Blank.Cutouts);
        }
        catch (Exception ex)
        {
            result.Notes.Add("3D-vaadet ei saanud teha: " + ex.Message);
        }
        return result;
    }

    /// <summary>Simulatsiooni kaadrid: painded ükshaaval tabeli järjekorras (eelmised valmis, see 0 → lõppnurk, järgmised sirged).</summary>
    public static List<SimStep> BuildSimulation(LoadedPart part, double thickness, int framesPerBend)
    {
        var steps = new List<SimStep>();
        if (part?.Blank == null) return steps;
        var order = Enumerable.Range(0, part.Marks.Count).Where(i => double.IsFinite(part.Marks[i].Angle) && part.Marks[i].Angle > 0).ToList();
        for (var stepNumber = 0; stepNumber < order.Count; stepNumber++)
        {
            var source = part.Marks[order[stepNumber]];
            var step = new SimStep
            {
                Label = "P" + (order[stepNumber] + 1).ToString(CultureInfo.InvariantCulture) + " " + (source.Up ? "üles" : "alla") +
                        " · R" + Fmt(source.Radius),
                Angle = source.Angle,
            };
            for (var k = 0; k <= framesPerBend; k++)
            {
                var fraction = k / (double)framesPerBend;
                var stepMarks = new List<DrawingBendMark>();
                for (var o = 0; o <= stepNumber; o++)
                {
                    var m = part.Marks[order[o]];
                    stepMarks.Add(new DrawingBendMark
                    {
                        X1 = m.X1, Y1 = m.Y1, X2 = m.X2, Y2 = m.Y2, Up = m.Up, Radius = m.Radius, Length = m.Length,
                        Angle = o < stepNumber ? m.Angle : Math.Max(0.5, m.Angle * fraction),
                    });
                }
                step.Frames.Add(MeshData.From(BentModelBuilder.Build(part.Blank.Contour, part.Blank.Holes, stepMarks, thickness, part.Blank.Cutouts)));
            }
            steps.Add(step);
        }
        return steps;
    }

    // ---- Failid allalaadimiseks ----

    public static (string Name, byte[] Data) CutDxf(LoadedPart part, string workFolder)
    {
        var folder = Path.Combine(workFolder, "out-" + Guid.NewGuid().ToString("N"));
        var file = part.Blank.WriteCutDxf(folder, SafeName(part.Name));
        return (Path.GetFileName(file), File.ReadAllBytes(file));
    }

    public static (string Name, byte[] Data) ShopDxf(LoadedPart part, BendResult result, string workFolder, bool markings = false)
    {
        var folder = Path.Combine(workFolder, "out-" + Guid.NewGuid().ToString("N"));
        var file = StepFlatExport.Export(result.Shop.Pattern, folder, SafeName(part.Name), markings);
        return (Path.GetFileName(file), File.ReadAllBytes(file));
    }

    public static (string Name, byte[] Data) StepModel(LoadedPart part, BendResult result) =>
        (SafeName(part.Name) + "_painutatud.step", File.ReadAllBytes(result.StepFile));

    // ---- Lahtilaotuse pilt (SVG) ----

    public static string FlatSvg(LoadedPart part, BendResult result)
    {
        var lines = new List<(double X1, double Y1, double X2, double Y2, string Label, bool Up)>();
        var loops = new List<List<(double X, double Y)>>();
        var circles = new List<(double X, double Y, double R)>();
        var pattern = result?.Shop?.Pattern;
        if (pattern != null && pattern.Contours.Count > 0)
        {
            foreach (var loop in pattern.Contours.Concat(pattern.Holes))
                loops.Add(loop.ToPoints(0.05).Select(p => (p.X, p.Y)).ToList());
            var i = 0;
            foreach (var line in pattern.BendLines)
            {
                i++;
                lines.Add((line.X1, line.Y1, line.X2, line.Y2, "P" + i.ToString(CultureInfo.InvariantCulture) + " " + Fmt(line.Angle) + "°", line.Up));
            }
        }
        else if (part?.Blank != null)
        {
            var points = new List<(double X, double Y)>();
            foreach (var segment in part.Blank.Contour)
            {
                if (!segment.IsArc) { points.Add((segment.X1, segment.Y1)); continue; }
                var sweep = segment.A1 - segment.A0;
                if (sweep <= 0) sweep += 2 * Math.PI;
                var flipped = Math.Abs(segment.X1 - (segment.CX + segment.R * Math.Cos(segment.A0))) > 1e-6 ||
                              Math.Abs(segment.Y1 - (segment.CY + segment.R * Math.Sin(segment.A0))) > 1e-6;
                for (var k = 0; k < 24; k++)
                {
                    var a = flipped ? segment.A1 - sweep * k / 24 : segment.A0 + sweep * k / 24;
                    points.Add((segment.CX + segment.R * Math.Cos(a), segment.CY + segment.R * Math.Sin(a)));
                }
            }
            loops.Add(points);
            foreach (var hole in part.Blank.Holes) circles.Add((hole.X, hole.Y, hole.Diameter / 2));
            for (var i = 0; i < part.Marks.Count; i++)
            {
                var m = part.Marks[i];
                lines.Add((m.X1, m.Y1, m.X2, m.Y2, "P" + (i + 1).ToString(CultureInfo.InvariantCulture) + " " + Fmt(m.Angle) + "°", m.Up));
            }
        }
        if (loops.Count == 0) return "";
        var all = loops.SelectMany(l => l).ToList();
        double minX = all.Min(p => p.X), maxX = all.Max(p => p.X), minY = all.Min(p => p.Y), maxY = all.Max(p => p.Y);
        var w = Math.Max(1, maxX - minX);
        var h = Math.Max(1, maxY - minY);
        var pad = Math.Max(w, h) * 0.06;
        var inv = CultureInfo.InvariantCulture;
        string X(double x) => (x - minX + pad).ToString("0.###", inv);
        string Y(double y) => (maxY - y + pad).ToString("0.###", inv);
        var stroke = (Math.Max(w, h) / 600).ToString("0.###", inv);
        var font = (Math.Max(w, h) / 45).ToString("0.###", inv);
        var svg = new StringBuilder();
        svg.Append("<svg xmlns='http://www.w3.org/2000/svg' class='flat-svg' viewBox='0 0 ")
            .Append((w + 2 * pad).ToString("0.###", inv)).Append(' ').Append((h + 2 * pad).ToString("0.###", inv)).Append("'>");
        foreach (var loop in loops)
        {
            svg.Append("<polygon fill='none' stroke='#26323f' stroke-width='").Append(stroke).Append("' points='");
            foreach (var p in loop) svg.Append(X(p.X)).Append(',').Append(Y(p.Y)).Append(' ');
            svg.Append("'/>");
        }
        foreach (var c in circles)
            svg.Append("<circle fill='none' stroke='#26323f' stroke-width='").Append(stroke).Append("' cx='").Append(X(c.X)).Append("' cy='")
               .Append(Y(c.Y)).Append("' r='").Append(c.R.ToString("0.###", inv)).Append("'/>");
        foreach (var l in lines)
        {
            svg.Append("<line stroke='").Append(l.Up ? "#c0392b" : "#2563eb").Append("' stroke-dasharray='").Append(font).Append(' ')
               .Append((Math.Max(w, h) / 90).ToString("0.###", inv)).Append("' stroke-width='").Append(stroke).Append("' x1='").Append(X(l.X1))
               .Append("' y1='").Append(Y(l.Y1)).Append("' x2='").Append(X(l.X2)).Append("' y2='").Append(Y(l.Y2)).Append("'/>");
            svg.Append("<text font-size='").Append(font).Append("' fill='#26323f' x='").Append(X((l.X1 + l.X2) / 2)).Append("' y='")
               .Append(Y(Math.Max(l.Y1, l.Y2))).Append("' dy='-0.4em'>").Append(System.Net.WebUtility.HtmlEncode(l.Label + (l.Up ? " ↑" : " ↓"))).Append("</text>");
        }
        svg.Append("</svg>");
        return svg.ToString();
    }
}

/// <summary>Võrk JavaScripti 3D-vaatele: punktid (x, y, z järjest) ja kolmnurgad (indeksid järjest).</summary>
public sealed class MeshData
{
    public float[] P { get; set; } = Array.Empty<float>();
    public int[] T { get; set; } = Array.Empty<int>();

    public static MeshData From(BentMesh mesh)
    {
        if (mesh == null) return new MeshData();
        var points = new float[mesh.Vertices.Count * 3];
        for (var i = 0; i < mesh.Vertices.Count; i++)
        {
            var v = mesh.Vertices[i];
            points[3 * i] = (float)v[0];
            points[3 * i + 1] = (float)v[1];
            points[3 * i + 2] = (float)v[2];
        }
        var triangles = new int[mesh.Triangles.Count * 3];
        for (var i = 0; i < mesh.Triangles.Count; i++)
        {
            var t = mesh.Triangles[i];
            triangles[3 * i] = t[0];
            triangles[3 * i + 1] = t[1];
            triangles[3 * i + 2] = t[2];
        }
        return new MeshData { P = points, T = triangles };
    }
}

public sealed class SimStep
{
    public string Label { get; set; } = "";
    public double Angle { get; set; }
    public List<MeshData> Frames { get; set; } = new();
}
