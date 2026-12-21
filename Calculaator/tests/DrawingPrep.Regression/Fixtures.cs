using System.Globalization;
using System.Text;
using netDxf;
using netDxf.Blocks;
using netDxf.Entities;
using netDxf.Header;
using netDxf.Tables;
using netDxf.Units;

/// <summary>A directory for one test process, removed on dispose (also when a check throws, via "using").</summary>
sealed class TempDir : IDisposable
{
    public string Dir { get; }
    public TempDir(string dir) { Dir = dir; Directory.CreateDirectory(dir); }
    public void Dispose()
    {
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Console.WriteLine($"fixture directory not removed: {Dir} ({ex.Message})"); }
    }
}

/// <summary>Synthetic DXF fixtures with known true geometry (mm). Written with netDxf (R2000)
/// or by hand for R12/R14, which netDxf cannot write or read.</summary>
static class Fixtures
{
    public sealed record Expect(double W, double H, double Area, double Perimeter, int Closed);

    public static readonly Dictionary<string, Expect> Truth = new()
    {
        ["bulge_stadium"] = new(300, 100, 20000 + Math.PI * 2500, 400 + Math.PI * 100, 1),
        ["bulge_notch_negative"] = new(100, 50, 5000 - Math.PI * 200, 260 + Math.PI * 20, 1),
        ["ellipse_full"] = new(100, 50, Math.PI * 50 * 25, EllipsePerimeter(50, 25), 1),
        ["spline_arch"] = new(100, 67.5, BezierArea(), 100 + BezierLength(), 1),
        ["insert_nested"] = new(400 * Cos30 + 100 * 0.5, 400 * 0.5 + 100 * Cos30,
            40000 - Math.PI * 200 - Math.PI * 50, 1000 + EllipsePerimeter(20, 10) + EllipsePerimeter(10, 5), 3),
        ["block_only_plate"] = new(300, 200, 60000 - Math.PI * 225, 1000 + Math.PI * 30, 2),
        ["inch_header"] = new(10, 5, 50 - Math.PI, 30 + Math.PI * 2, 2),
        ["unitless"] = new(40, 30, 1200, 140, 1),
        ["open_u_inside"] = new(400, 400, 160000, 1600 + 600, 1),
        ["layers_dim_bend"] = new(200, 100, 20000, 600, 1),
        ["bend_on_layer0"] = new(200, 100, 20000, 600 + 100, 1),
        ["duplicate_overlap"] = new(100, 50, 5000, 300, 1),
        ["gaps_small"] = new(100, 50, 5000, 300, 1),
        ["overshoot_corners"] = new(100, 50, 5000, 300, 1),
        ["ocs_mirrored_arc"] = new(125, 50, 5000 + Math.PI * 625 / 2, 250 + Math.PI * 25, 1),
        ["r14_lwpoly_insert"] = new(300, 100, 20000 + Math.PI * 2500 - Math.PI * 100, 400 + Math.PI * 100 + Math.PI * 20, 2),
        ["r12_polyline_bulge"] = new(100, 20, 1600 + Math.PI * 100, 160 + Math.PI * 20, 1),
        ["r12_no_header_minsert"] = new(80, 60, 4800 - 6 * Math.PI * 25, 280 + 6 * Math.PI * 10, 7),
        ["sample_with_dimensions"] = new(100, 100, 8400 - Math.PI * 100, 400 + Math.PI * 20, 2),
        // Review fixes (2026-09-19): misnamed layers, MINSERT and spline-fit POLYLINE in AutoCAD 2000+, crossing contours.
        ["insert_nested_asym"] = new(AsymWidth(), AsymHeight(), 4 * (2800 - Math.PI * 25), 2 * (320 + Math.PI * 10), 2),
        ["layer_outline_moodud"] = new(150, 50, 7500 - Math.PI * 75, 400 + Math.PI * 30, 4),
        ["part_on_dim_only"] = new(80, 40, 3200 - Math.PI * 100, 240 + Math.PI * 20, 2),
        ["part_on_tekst_frame_on_raam"] = new(100, 50, 5000 - Math.PI * 100, 300 + Math.PI * 20, 2),
        ["border_on_dim_complete_part"] = new(100, 50, 5000 - Math.PI * 100, 300 + Math.PI * 20, 2),
        ["minsert_ac1015"] = new(80, 60, 4800 - 6 * Math.PI * 25, 280 + 6 * Math.PI * 10, 7),
        ["spline_fit_polyline_ac1015"] = new(100, 40, FitArea(), 100 + FitLength(), 1),
        ["spline_frame_only_ac1015"] = new(100, 40, 8000.0 / 3, 100 + ParabolaLength(), 1),
        ["spline_frame_only_binary"] = new(100, 40, 8000.0 / 3, 100 + ParabolaLength(), 1),
        ["circle_twice"] = new(100, 100, 10000 - Math.PI * 400, 400 + Math.PI * 40, 2),
        ["line_across_hole"] = new(100, 100, 10000 - Math.PI * 400, 400 + Math.PI * 40 + 60, 2),
        ["r12_bom"] = new(100, 20, 1600 + Math.PI * 100, 160 + Math.PI * 20, 1),
        ["insert_near_planar"] = new(100, 50, 5000, 300, 1),
    };

    const double Cos30 = 0.86602540378443865;

    public static double EllipsePerimeter(double a, double b)
    {
        // Numerical arc length; Ramanujan is not exact enough for 0.1 % checks on elongated ellipses.
        double sum = 0; int n = 200000;
        for (int i = 0; i < n; i++)
        {
            double t0 = 2 * Math.PI * i / n, t1 = 2 * Math.PI * (i + 1) / n;
            sum += Math.Sqrt(Math.Pow(a * (Math.Cos(t1) - Math.Cos(t0)), 2) + Math.Pow(b * (Math.Sin(t1) - Math.Sin(t0)), 2));
        }
        return sum;
    }

    static (double X, double Y) Bezier(double t)
    {
        // P0=(100,0) P1=(66,90) P2=(33,90) P3=(0,0)
        double u = 1 - t;
        double x = u * u * u * 100 + 3 * u * u * t * 66 + 3 * u * t * t * 33 + 0;
        double y = 3 * u * u * t * 90 + 3 * u * t * t * 90;
        return (x, y);
    }

    static double BezierArea()
    {
        double area = 0; int n = 200000; var prev = Bezier(0);
        for (int i = 1; i <= n; i++) { var p = Bezier((double)i / n); area += (prev.X - p.X) * (prev.Y + p.Y) / 2; prev = p; }
        return area;
    }

    static double BezierLength()
    {
        double len = 0; int n = 200000; var prev = Bezier(0);
        for (int i = 1; i <= n; i++) { var p = Bezier((double)i / n); len += Math.Sqrt(Math.Pow(p.X - prev.X, 2) + Math.Pow(p.Y - prev.Y, 2)); prev = p; }
        return len;
    }

    /// <summary>World position of a point of the asymmetric L plate: inner INSERT at (10, 5), rotation 30°, scale
    /// (1, -1) inside block OUTER; OUTER inserted at (500, 300), rotation 90°, scale 2. Scale, then rotate, then move.</summary>
    public static (double X, double Y) AsymWorld(double x, double y)
    {
        y = -y;
        double qx = 10 + Cos30 * x - 0.5 * y, qy = 5 + 0.5 * x + Cos30 * y;
        qx *= 2; qy *= 2;
        return (500 - qy, 300 + qx);
    }

    public static (double X, double Y)[] AsymL => new[] { (0.0, 0.0), (100.0, 0.0), (100.0, 20.0), (20.0, 20.0), (20.0, 60.0), (0.0, 60.0) };

    static double AsymWidth() { var w = AsymL.Select(p => AsymWorld(p.X, p.Y)).ToList(); return w.Max(p => p.X) - w.Min(p => p.X); }
    static double AsymHeight() { var w = AsymL.Select(p => AsymWorld(p.X, p.Y)).ToList(); return w.Max(p => p.Y) - w.Min(p => p.Y); }

    /// <summary>Quadratic B-spline over the frame (0,0) (50,80) (100,0): the parabola y = 1.6x(1 - x/100), apex 40.</summary>
    static double Parabola(double x) => 1.6 * x * (1 - x / 100);

    /// <summary>Fitted points AutoCAD would write for the spline-fit POLYLINE (7 points on the parabola).</summary>
    public static (double X, double Y)[] FitPoints => Enumerable.Range(0, 7).Select(i => (100 - i * 100.0 / 6, Parabola(100 - i * 100.0 / 6))).ToArray();

    static double FitArea()
    {
        double area = 0;
        for (int i = 1; i < FitPoints.Length; i++) area += (FitPoints[i - 1].X - FitPoints[i].X) * (FitPoints[i - 1].Y + FitPoints[i].Y) / 2;
        return area;
    }

    static double FitLength()
    {
        double len = 0;
        for (int i = 1; i < FitPoints.Length; i++) len += Math.Sqrt(Math.Pow(FitPoints[i].X - FitPoints[i - 1].X, 2) + Math.Pow(FitPoints[i].Y - FitPoints[i - 1].Y, 2));
        return len;
    }

    static double ParabolaLength()
    {
        double len = 0; int n = 200000;
        for (int i = 0; i < n; i++) { double x0 = 100.0 * i / n, x1 = 100.0 * (i + 1) / n; len += Math.Sqrt(Math.Pow(x1 - x0, 2) + Math.Pow(Parabola(x1) - Parabola(x0), 2)); }
        return len;
    }

    static DxfDocument Doc(DrawingUnits units = DrawingUnits.Millimeters)
    {
        var doc = new DxfDocument(DxfVersion.AutoCad2000);
        doc.DrawingVariables.InsUnits = units;
        return doc;
    }

    static IEnumerable<Line> Rect(double x, double y, double w, double h, Layer? layer = null)
    {
        var pts = new[] { new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h) };
        for (int i = 0; i < 4; i++)
        {
            var l = new Line(pts[i], pts[(i + 1) % 4]);
            if (layer != null) l.Layer = layer;
            yield return l;
        }
    }

    public static string WriteAll(string dir, string examplesDir)
    {
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "*.dxf")) File.Delete(old);

        // Stadium: 200 mm straights, R50 ends as bulge=1; the second bulge sits on the closing segment.
        var d = Doc();
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(0, 0, 0), new Polyline2DVertex(200, 0, 1),
            new Polyline2DVertex(200, 100, 0), new Polyline2DVertex(0, 100, 1) }, true));
        d.Save(Path.Combine(dir, "bulge_stadium.dxf"));

        // Rectangle 100x50 with a R20 semicircular notch cut into the top edge (negative bulge).
        d = Doc();
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(0, 0), new Polyline2DVertex(100, 0),
            new Polyline2DVertex(100, 50), new Polyline2DVertex(70, 50, -1), new Polyline2DVertex(30, 50),
            new Polyline2DVertex(0, 50) }, true));
        d.Save(Path.Combine(dir, "bulge_notch_negative.dxf"));

        // Full ellipse: netDxf axes are full lengths (100 x 50).
        d = Doc();
        d.Entities.Add(new Ellipse(new Vector2(50, 25), 100, 50));
        d.Save(Path.Combine(dir, "ellipse_full.dxf"));

        // Arch: base line plus a cubic Bezier spline (control polygon apex 90, true apex 67.5).
        d = Doc();
        d.Entities.Add(new Line(new Vector2(0, 0), new Vector2(100, 0)));
        d.Entities.Add(new Spline(new[] { new Vector3(100, 0, 0), new Vector3(66, 90, 0), new Vector3(33, 90, 0), new Vector3(0, 0, 0) },
            null, new double[] { 0, 0, 0, 0, 1, 1, 1, 1 }, 3, false));
        d.Save(Path.Combine(dir, "spline_arch.dxf"));

        // Nested INSERT: PLATE (200x100 + two HOLE inserts) inserted with rotation 30, scale (2,-1).
        d = Doc();
        var hole = new Block("HOLE");
        hole.Entities.Add(new Circle(new Vector2(0, 0), 10));
        var plate = new Block("PLATE");
        foreach (var l in Rect(0, 0, 200, 100)) plate.Entities.Add(l);
        plate.Entities.Add(new Insert(hole, new Vector2(50, 50)));
        plate.Entities.Add(new Insert(hole, new Vector2(150, 50)) { Scale = new Vector3(0.5, 0.5, 1) });
        d.Entities.Add(new Insert(plate, new Vector2(1000, 500)) { Rotation = 30, Scale = new Vector3(2, -1, 1) });
        d.Save(Path.Combine(dir, "insert_nested.dxf"));

        // Plate only via a block reference (the old importer made this a 100x100 placeholder).
        d = Doc();
        var only = new Block("ONLY");
        foreach (var l in Rect(0, 0, 300, 200)) only.Entities.Add(l);
        only.Entities.Add(new Circle(new Vector2(150, 100), 15));
        d.Entities.Add(new Insert(only, new Vector2(10, 10)));
        d.Save(Path.Combine(dir, "block_only_plate.dxf"));

        // Inch header: 10 x 5 units with an R1 hole.
        d = Doc(DrawingUnits.Inches);
        foreach (var l in Rect(0, 0, 10, 5)) d.Entities.Add(l);
        d.Entities.Add(new Circle(new Vector2(5, 2.5), 1));
        d.Save(Path.Combine(dir, "inch_header.dxf"));

        // Unitless 40 x 30 rectangle (old heuristic turned it into 1016 x 762 mm).
        d = Doc(DrawingUnits.Unitless);
        foreach (var l in Rect(0, 0, 40, 30)) d.Entities.Add(l);
        d.Save(Path.Combine(dir, "unitless.dxf"));

        // Plate with an open U-shaped marking line inside it.
        d = Doc();
        foreach (var l in Rect(0, 0, 400, 400)) d.Entities.Add(l);
        d.Entities.Add(new Line(new Vector2(100, 300), new Vector2(100, 100)));
        d.Entities.Add(new Line(new Vector2(100, 100), new Vector2(300, 100)));
        d.Entities.Add(new Line(new Vector2(300, 100), new Vector2(300, 300)));
        d.Save(Path.Combine(dir, "open_u_inside.dxf"));

        // Outline with a 1 mm gap in one corner and a closed hole: the outline is not closed.
        d = Doc();
        d.Entities.Add(new Line(new Vector2(0, 0), new Vector2(200, 0)));
        d.Entities.Add(new Line(new Vector2(200, 0), new Vector2(200, 100)));
        d.Entities.Add(new Line(new Vector2(200, 100), new Vector2(0, 100)));
        d.Entities.Add(new Line(new Vector2(0, 100), new Vector2(0, 1)));
        d.Entities.Add(new Circle(new Vector2(100, 50), 20));
        d.Save(Path.Combine(dir, "broken_outline.dxf"));

        // Cut outline plus dimension, bend, text, frame and hidden-layer geometry.
        d = Doc();
        foreach (var l in Rect(0, 0, 200, 100)) d.Entities.Add(l);
        var dim = new Layer("DIM"); var bend = new Layer("BENDLINE"); var zdim = new Layer("Z-DIMENSIONS");
        var raam = new Layer("RAAM"); var off = new Layer("VANA") { IsVisible = false };
        d.Entities.Add(new Line(new Vector2(0, -15), new Vector2(200, -15)) { Layer = dim });
        d.Entities.Add(new Line(new Vector2(0, -20), new Vector2(0, -10)) { Layer = dim });
        d.Entities.Add(new Line(new Vector2(60, 0), new Vector2(60, 100)) { Layer = bend });
        d.Entities.Add(new Line(new Vector2(-10, 120), new Vector2(210, 120)) { Layer = zdim });
        foreach (var l in Rect(-50, -50, 300, 200, raam)) d.Entities.Add(l);
        d.Entities.Add(new Circle(new Vector2(100, 50), 30) { Layer = off });
        d.Entities.Add(new Text("PLAAT 200x100", new Vector2(10, 110), 5) { Layer = new Layer("TEXT") });
        d.Save(Path.Combine(dir, "layers_dim_bend.dxf"));

        // The same bend line, but on layer 0: it touches the outline at both ends (T-junctions).
        d = Doc();
        foreach (var l in Rect(0, 0, 200, 100)) d.Entities.Add(l);
        d.Entities.Add(new Line(new Vector2(60, 0), new Vector2(60, 100)));
        d.Save(Path.Combine(dir, "bend_on_layer0.dxf"));

        // Outline drawn twice (one copy reversed) plus a short line overlapping the bottom edge.
        d = Doc();
        foreach (var l in Rect(0, 0, 100, 50)) d.Entities.Add(l);
        foreach (var l in Rect(0, 0, 100, 50)) { var r = new Line(l.EndPoint, l.StartPoint); d.Entities.Add(r); }
        d.Entities.Add(new Line(new Vector2(20, 0), new Vector2(60, 0)));
        d.Entities.Add(new Line(new Vector2(80, 0), new Vector2(100, 0)));
        d.Save(Path.Combine(dir, "duplicate_overlap.dxf"));

        // Two 0.05 mm gaps: below the 0.25 mm closing tolerance, must close with a warning.
        d = Doc();
        d.Entities.Add(new Line(new Vector2(0, 0), new Vector2(100, 0)));
        d.Entities.Add(new Line(new Vector2(100, 0.05), new Vector2(100, 50)));
        d.Entities.Add(new Line(new Vector2(100, 50), new Vector2(0, 50)));
        d.Entities.Add(new Line(new Vector2(0, 50), new Vector2(0, 0.05)));
        d.Save(Path.Combine(dir, "gaps_small.dxf"));

        // Every edge overshoots both corners by 0.1 mm (common CAD sloppiness): the stubs are not cut.
        d = Doc();
        d.Entities.Add(new Line(new Vector2(-0.1, 0), new Vector2(100.1, 0)));
        d.Entities.Add(new Line(new Vector2(100, -0.1), new Vector2(100, 50.1)));
        d.Entities.Add(new Line(new Vector2(100.1, 50), new Vector2(-0.1, 50)));
        d.Entities.Add(new Line(new Vector2(0, 50.1), new Vector2(0, -0.1)));
        d.Save(Path.Combine(dir, "overshoot_corners.dxf"));

        // Arc with extrusion (0,0,-1): OCS angles 90..270 bulge to +X in WCS.
        d = Doc();
        d.Entities.Add(new Line(new Vector2(100, 0), new Vector2(0, 0)));
        d.Entities.Add(new Line(new Vector2(0, 0), new Vector2(0, 50)));
        d.Entities.Add(new Line(new Vector2(0, 50), new Vector2(100, 50)));
        d.Entities.Add(new Arc(new Vector3(100, 25, 0), 25, 90, 270) { Normal = new Vector3(0, 0, -1) });
        d.Save(Path.Combine(dir, "ocs_mirrored_arc.dxf"));

        // The part drawn only on a paper-space layout (drawing sheet), model space empty.
        d = Doc();
        d.Layouts.Add(new netDxf.Objects.Layout("Leht1"));
        d.Entities.ActiveLayout = "Leht1";
        foreach (var l in Rect(0, 0, 100, 50)) d.Entities.Add(l);
        d.Entities.ActiveLayout = "Model";
        d.Save(Path.Combine(dir, "paper_space_only.dxf"));

        // Only a TEXT entity: there is no geometry at all.
        d = Doc();
        d.Entities.Add(new Text("TUHI", new Vector2(0, 0), 5));
        d.Save(Path.Combine(dir, "text_only.dxf"));

        File.WriteAllText(Path.Combine(dir, "r14_lwpoly_insert.dxf"), R14LwPolyInsert(), Encoding.ASCII);
        File.WriteAllText(Path.Combine(dir, "r12_polyline_bulge.dxf"), R12PolylineBulge(), Encoding.ASCII);
        File.WriteAllText(Path.Combine(dir, "r14_unsupported.dxf"), R14Unsupported(), Encoding.ASCII);
        File.WriteAllText(Path.Combine(dir, "r12_no_header_minsert.dxf"), R12NoHeaderMinsert(), Encoding.ASCII);

        File.Copy(Path.Combine(examplesDir, "sample_with_dimensions.dxf"), Path.Combine(dir, "sample_with_dimensions.dxf"), true);
        WriteReviewFixtures(dir);
        return dir;
    }

    /// <summary>Fixtures for the review of the DXF import fix (2026-09-19).</summary>
    static void WriteReviewFixtures(string dir)
    {
        // Asymmetric L plate with an off-centre hole in nested blocks, mirrored and rotated: a mirror or a rotation in the
        // wrong direction moves the vertices even where the bounding box, area and perimeter stay the same.
        var d = Doc();
        var lplate = new Block("LPLATE");
        lplate.Entities.Add(new Polyline2D(AsymL.Select(p => new Polyline2DVertex(p.X, p.Y)), true));
        lplate.Entities.Add(new Circle(new Vector2(60, 10), 5));
        var outer = new Block("OUTER");
        outer.Entities.Add(new Insert(lplate, new Vector2(10, 5)) { Rotation = 30, Scale = new Vector3(1, -1, 1) });
        d.Entities.Add(new Insert(outer, new Vector2(500, 300)) { Rotation = 90, Scale = new Vector3(2, 2, 1) });
        d.Save(Path.Combine(dir, "insert_nested_asym.dxf"));

        // Customer case: part outline as a closed polyline on MÕÕDUD, holes on 0, a dimension line on MÕÕDUD.
        d = Doc();
        var moodud = new Layer("MÕÕDUD");
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(0, 0), new Polyline2DVertex(150, 0), new Polyline2DVertex(150, 50),
            new Polyline2DVertex(0, 50) }, true) { Layer = moodud });
        foreach (double x in new[] { 25.0, 75, 125 }) d.Entities.Add(new Circle(new Vector2(x, 25), 5));
        d.Entities.Add(new Line(new Vector2(0, -10), new Vector2(150, -10)) { Layer = moodud });
        d.Save(Path.Combine(dir, "layer_outline_moodud.dxf"));

        // Customer case: the whole part, lines and a hole, on layer "dim".
        d = Doc();
        var dimLayer = new Layer("dim");
        foreach (var l in Rect(0, 0, 80, 40, dimLayer)) d.Entities.Add(l);
        d.Entities.Add(new Circle(new Vector2(40, 20), 10) { Layer = dimLayer });
        d.Entities.Add(new Text("pos 1", new Vector2(0, 50), 5));
        d.Save(Path.Combine(dir, "part_on_dim_only.dxf"));

        // Nothing on cut layers: the part on "Tekst", a drawing frame on "RAAM". Only the part comes back.
        d = Doc();
        var tekst = new Layer("Tekst");
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(0, 0), new Polyline2DVertex(100, 0), new Polyline2DVertex(100, 50),
            new Polyline2DVertex(0, 50) }, true) { Layer = tekst });
        d.Entities.Add(new Circle(new Vector2(50, 25), 10) { Layer = tekst });
        foreach (var l in Rect(-100, -100, 300, 250, new Layer("RAAM"))) d.Entities.Add(l);
        d.Save(Path.Combine(dir, "part_on_tekst_frame_on_raam.dxf"));

        // Complete part on 0 and a closed border on DIM around it: the border stays out, with a warning.
        d = Doc();
        foreach (var l in Rect(0, 0, 100, 50)) d.Entities.Add(l);
        d.Entities.Add(new Circle(new Vector2(50, 25), 10));
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(-10, -10), new Polyline2DVertex(110, -10), new Polyline2DVertex(110, 60),
            new Polyline2DVertex(-10, 60) }, true) { Layer = new Layer("DIM") });
        d.Save(Path.Combine(dir, "border_on_dim_complete_part.dxf"));

        // Sheet layout: two plates with holes on 0 inside a closed frame on Defpoints. The plates are complete, so the
        // frame stays out.
        d = Doc();
        foreach (var x in new[] { 0.0, 150 })
        {
            foreach (var l in Rect(x, 0, 100, 50)) d.Entities.Add(l);
            d.Entities.Add(new Circle(new Vector2(x + 50, 25), 10));
        }
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(-20, -20), new Polyline2DVertex(270, -20), new Polyline2DVertex(270, 70),
            new Polyline2DVertex(-20, 70) }, true) { Layer = new Layer("Defpoints") });
        d.Save(Path.Combine(dir, "sheet_in_defpoints_frame.dxf"));

        // Two holes on 0 and dimension lines on "Dimension" that close a ring around them (Tekla): never an outline.
        d = Doc();
        d.Entities.Add(new Circle(new Vector2(20, 20), 5));
        d.Entities.Add(new Circle(new Vector2(80, 20), 5));
        foreach (var l in Rect(0, 0, 100, 40, new Layer("Dimension"))) d.Entities.Add(l);
        d.Save(Path.Combine(dir, "dimension_lines_ring.dxf"));

        // AutoCAD 2000 file with a 3 x 2 MINSERT of R5 holes (20 mm pitch) in an 80 x 60 plate. netDxf keeps one copy.
        d = Doc();
        foreach (var l in Rect(0, 0, 80, 60)) d.Entities.Add(l);
        var hole = new Block("AUK5");
        hole.Entities.Add(new Circle(new Vector2(0, 0), 5));
        d.Entities.Add(new Insert(hole, new Vector2(20, 20)));
        string minsert = Path.Combine(dir, "minsert_ac1015.dxf");
        d.Save(minsert);
        InjectAfter(minsert, "INSERT", "AcDbBlockReference", Pairs(70, 3, 71, 2, 44, 20.0, 45, 20.0));

        // AutoCAD 2000 file with a spline-fit POLYLINE (PEDIT Spline) over the base line: fitted points on the curve,
        // frame points (apex 80) off it. netDxf keeps only the frame.
        d = Doc();
        d.Entities.Add(new Line(new Vector2(0, 0), new Vector2(100, 0)));
        string fit = Path.Combine(dir, "spline_fit_polyline_ac1015.dxf");
        d.Save(fit);
        var poly = new StringBuilder(Pairs(0, "POLYLINE", 100, "AcDbEntity", 8, "0", 100, "AcDb2dPolyline", 66, 1, 10, 0.0, 20, 0.0, 30, 0.0, 70, 4, 75, 5));
        foreach (var (x, y) in new[] { (0.0, 0.0), (50.0, 80.0), (100.0, 0.0) })
            poly.Append(Pairs(0, "VERTEX", 100, "AcDbEntity", 8, "0", 100, "AcDbVertex", 100, "AcDb2dVertex", 10, x, 20, y, 30, 0.0, 70, 16));
        foreach (var (x, y) in FitPoints)
            poly.Append(Pairs(0, "VERTEX", 100, "AcDbEntity", 8, "0", 100, "AcDbVertex", 100, "AcDb2dVertex", 10, x, 20, y, 30, 0.0, 70, 8));
        poly.Append(Pairs(0, "SEQEND", 100, "AcDbEntity", 8, "0"));
        InjectEntity(fit, poly.ToString());

        // The same spline-fit polyline with only its frame: binary as netDxf loads it (fitted points dropped), and text
        // with the fitted VERTEX records removed. Both must give the B-spline itself.
        d = Doc();
        d.Entities.Add(new Line(new Vector2(0, 0), new Vector2(100, 0)));
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(100, 0), new Polyline2DVertex(50, 80), new Polyline2DVertex(0, 0) }, false)
            { SmoothType = PolylineSmoothType.Quadratic });
        d.Save(Path.Combine(dir, "spline_frame_only_binary.dxf"), true);
        string frameOnly = Path.Combine(dir, "spline_frame_only_ac1015.dxf");
        d.Save(frameOnly);
        DropFittedVertices(frameOnly);

        // Overlapping closed contours, as polylines and as lines, and a self-crossing (figure-eight) polyline.
        d = Doc();
        foreach (var (x, y) in new[] { (0.0, 0.0), (50.0, 25.0) })
            d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(x, y), new Polyline2DVertex(x + 100, y), new Polyline2DVertex(x + 100, y + 50),
                new Polyline2DVertex(x, y + 50) }, true));
        d.Save(Path.Combine(dir, "overlap_rectangles.dxf"));
        d = Doc();
        foreach (var l in Rect(0, 0, 100, 50).Concat(Rect(50, 25, 100, 50))) d.Entities.Add(l);
        d.Save(Path.Combine(dir, "overlap_rectangles_lines.dxf"));
        d = Doc();
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(0, 0), new Polyline2DVertex(100, 50), new Polyline2DVertex(100, 0),
            new Polyline2DVertex(0, 50) }, true));
        d.Save(Path.Combine(dir, "figure_eight.dxf"));

        // The same hole drawn twice with different tessellations (CIRCLE and a two-bulge polyline turned by 45°): the
        // chords cross, but it is one contour, not crossing contours.
        d = Doc();
        foreach (var l in Rect(0, 0, 100, 100)) d.Entities.Add(l);
        d.Entities.Add(new Circle(new Vector2(50, 50), 20));
        double c45 = 20 * Math.Cos(Math.PI / 4);
        d.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(50 + c45, 50 + c45, 1), new Polyline2DVertex(50 - c45, 50 - c45, 1) }, true));
        d.Save(Path.Combine(dir, "circle_twice.dxf"));

        // A centre line on 0 across a hole: an open line crossing a contour is not a contour crossing.
        d = Doc();
        foreach (var l in Rect(0, 0, 100, 100)) d.Entities.Add(l);
        d.Entities.Add(new Circle(new Vector2(50, 50), 20));
        d.Entities.Add(new Line(new Vector2(20, 50), new Vector2(80, 50)));
        d.Save(Path.Combine(dir, "line_across_hole.dxf"));

        // Periodic closed spline written by netDxf (wrapped control points), and the same text with an R14 header.
        d = Doc();
        d.Entities.Add(new Spline(new[] { new Vector3(0, 0, 0), new Vector3(100, 0, 0), new Vector3(100, 60, 0), new Vector3(0, 60, 0) }, null, 3, true));
        string periodic = Path.Combine(dir, "spline_periodic_ac1015.dxf");
        d.Save(periodic);
        string text = File.ReadAllText(periodic);
        int at = text.IndexOf("AC1015", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(dir, "spline_periodic_r14.dxf"), text.Substring(0, at) + "AC1014" + text.Substring(at + 6), Encoding.ASCII);

        // R12 file saved with a UTF-8 byte order mark.
        File.WriteAllText(Path.Combine(dir, "r12_bom.dxf"), R12PolylineBulge(), new UTF8Encoding(true));

        // R12 file whose only entity is an INSERT of a block that does not exist.
        File.WriteAllText(Path.Combine(dir, "r12_missing_block.dxf"), Pairs(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1009", 0, "ENDSEC")
            + Pairs(0, "SECTION", 2, "ENTITIES", 0, "INSERT", 8, "0", 2, "PUUDU", 10, 0.0, 20, 0.0, 30, 0.0, 0, "ENDSEC", 0, "EOF"), Encoding.ASCII);

        // R14 file with four paper-space lines and the layout's own viewport.
        var paper = new StringBuilder(Pairs(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1014", 0, "ENDSEC", 0, "SECTION", 2, "ENTITIES",
            0, "VIEWPORT", 8, "0", 67, 1, 10, 0.0, 20, 0.0, 30, 0.0, 40, 297.0, 41, 210.0, 68, 1, 69, 1));
        foreach (var (x0, y0, x1, y1) in new[] { (0.0, 0.0, 100.0, 0.0), (100.0, 0.0, 100.0, 50.0), (100.0, 50.0, 0.0, 50.0), (0.0, 50.0, 0.0, 0.0) })
            paper.Append(Pairs(0, "LINE", 8, "0", 67, 1, 10, x0, 20, y0, 11, x1, 21, y1));
        paper.Append(Pairs(0, "ENDSEC", 0, "EOF"));
        File.WriteAllText(Path.Combine(dir, "r14_paper_viewport.dxf"), paper.ToString(), Encoding.ASCII);

        // Block reference whose extrusion is off +Z by 1e-7 (rounding in the exporter): planar within 1e-6.
        d = Doc();
        var rect = new Block("RECT");
        rect.Entities.Add(new Polyline2D(new[] { new Polyline2DVertex(0, 0), new Polyline2DVertex(100, 0), new Polyline2DVertex(100, 50),
            new Polyline2DVertex(0, 50) }, true));
        d.Entities.Add(new Insert(rect, new Vector2(0, 0)) { Normal = new Vector3(0, 1e-7, 1) });
        d.Save(Path.Combine(dir, "insert_near_planar.dxf"));
    }

    /// <summary>Tiny text-like strokes: an open spiral of 20 000 segments (0.003 to 0.06 mm) inside a 50 x 50 plate,
    /// all within one 4 mm grid cell.</summary>
    public static string DenseSpiral(string dir)
    {
        var d = Doc();
        foreach (var l in Rect(0, 0, 50, 50)) d.Entities.Add(l);
        var pts = new List<Polyline2DVertex>();
        for (int i = 0; i <= 20000; i++)
        {
            double t = 200 * Math.PI * i / 20000, r = 0.1 + 1.9 * i / 20000.0;
            pts.Add(new Polyline2DVertex(25 + r * Math.Cos(t), 25 + r * Math.Sin(t)));
        }
        d.Entities.Add(new Polyline2D(pts, false));
        string path = Path.Combine(dir, "dense_spiral.dxf");
        d.Save(path);
        return path;
    }

    /// <summary>Inserts group code pairs into the first <paramref name="entity"/> of the ENTITIES section, after the line
    /// holding <paramref name="marker"/> (netDxf cannot write MINSERT columns and rows).</summary>
    static void InjectAfter(string path, string entity, string marker, string pairs)
    {
        var lines = File.ReadAllLines(path).ToList();
        int start = lines.FindIndex(l => l.Trim() == "ENTITIES");
        int at = lines.FindIndex(start, l => l.Trim() == entity);
        int after = lines.FindIndex(at, l => l.Trim() == marker);
        lines.InsertRange(after + 1, pairs.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        File.WriteAllLines(path, lines);
    }

    /// <summary>Drops the fitted VERTEX records (flag 8), so only the spline frame (flag 16) remains.</summary>
    static void DropFittedVertices(string path)
    {
        var lines = File.ReadAllLines(path);
        var kept = new List<string>();
        for (int i = 0; i + 1 < lines.Length;)
        {
            int end = i + 2;
            if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "VERTEX")
            {
                while (end + 1 < lines.Length && lines[end].Trim() != "0") end += 2;
                bool fitted = false;
                for (int k = i + 2; k + 1 < end; k += 2)
                    if (lines[k].Trim() == "70" && lines[k + 1].Trim() == "8") fitted = true;
                if (fitted) { i = end; continue; }
            }
            kept.AddRange(lines[i..end]);
            i = end;
        }
        File.WriteAllLines(path, kept);
    }

    /// <summary>Appends raw entity text at the end of the ENTITIES section.</summary>
    static void InjectEntity(string path, string entityPairs)
    {
        var lines = File.ReadAllLines(path).ToList();
        int start = lines.FindIndex(l => l.Trim() == "ENTITIES");
        int end = lines.FindIndex(start, l => l.Trim() == "ENDSEC");
        lines.InsertRange(end - 1, entityPairs.Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
        File.WriteAllLines(path, lines);
    }

    /// <summary>Perforated 3000x1500 sheet with n holes (R5), for timing.</summary>
    public static string Perforated(string dir, int holes)
    {
        var d = Doc();
        foreach (var l in Rect(0, 0, 3000, 1500)) d.Entities.Add(l);
        int cols = (int)Math.Ceiling(Math.Sqrt(holes * 2.0)), rows = (int)Math.Ceiling(holes / (double)cols);
        int n = 0;
        for (int r = 0; r < rows && n < holes; r++)
            for (int c = 0; c < cols && n < holes; c++, n++)
                d.Entities.Add(new Circle(new Vector2(20 + c * (2960.0 / cols), 20 + r * (1460.0 / rows)), 5));
        string path = Path.Combine(dir, $"perforated_{holes}.dxf");
        d.Save(path);
        return path;
    }

    static string Pairs(params object[] items)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < items.Length; i += 2)
            sb.Append(Convert.ToString(items[i], CultureInfo.InvariantCulture)).Append("\r\n")
              .Append(Convert.ToString(items[i + 1], CultureInfo.InvariantCulture)).Append("\r\n");
        return sb.ToString();
    }

    // AC1014: stadium as LWPOLYLINE with bulges and an R10 hole placed through an INSERT.
    static string R14LwPolyInsert() =>
        Pairs(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1014", 9, "$INSUNITS", 70, 4, 0, "ENDSEC")
        + Pairs(0, "SECTION", 2, "TABLES", 0, "TABLE", 2, "LAYER", 70, 2,
            0, "LAYER", 2, "0", 70, 0, 62, 7, 6, "CONTINUOUS",
            0, "LAYER", 2, "CUT", 70, 0, 62, 1, 6, "CONTINUOUS", 0, "ENDTAB", 0, "ENDSEC")
        + Pairs(0, "SECTION", 2, "BLOCKS",
            0, "BLOCK", 8, "0", 2, "AUK", 70, 0, 10, 0.0, 20, 0.0, 30, 0.0, 3, "AUK",
            0, "CIRCLE", 8, "0", 10, 0.0, 20, 0.0, 30, 0.0, 40, 10.0,
            0, "ENDBLK", 8, "0", 0, "ENDSEC")
        + Pairs(0, "SECTION", 2, "ENTITIES",
            0, "LWPOLYLINE", 100, "AcDbEntity", 8, "CUT", 100, "AcDbPolyline", 90, 4, 70, 1,
            10, 0.0, 20, 0.0, 10, 200.0, 20, 0.0, 42, 1.0, 10, 200.0, 20, 100.0, 10, 0.0, 20, 100.0, 42, 1.0,
            0, "INSERT", 8, "CUT", 2, "AUK", 10, 100.0, 20, 50.0, 30, 0.0,
            0, "ENDSEC", 0, "EOF");

    // AC1009: slot 100 x 20 as POLYLINE/VERTEX with bulge=1 ends.
    static string R12PolylineBulge() =>
        Pairs(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1009", 0, "ENDSEC")
        + Pairs(0, "SECTION", 2, "ENTITIES",
            0, "POLYLINE", 8, "0", 66, 1, 10, 0.0, 20, 0.0, 30, 0.0, 70, 1,
            0, "VERTEX", 8, "0", 10, 10.0, 20, 0.0, 30, 0.0,
            0, "VERTEX", 8, "0", 10, 90.0, 20, 0.0, 30, 0.0, 42, 1.0,
            0, "VERTEX", 8, "0", 10, 90.0, 20, 20.0, 30, 0.0,
            0, "VERTEX", 8, "0", 10, 10.0, 20, 20.0, 30, 0.0, 42, 1.0,
            0, "SEQEND", 8, "0",
            0, "ENDSEC", 0, "EOF");

    // No HEADER section (some CAM exporters): 80 x 60 plate and a 3 x 2 MINSERT of R5 holes, 20 mm pitch.
    static string R12NoHeaderMinsert() =>
        Pairs(0, "SECTION", 2, "BLOCKS",
            0, "BLOCK", 8, "0", 2, "AUK5", 70, 0, 10, 0.0, 20, 0.0, 30, 0.0,
            0, "CIRCLE", 8, "0", 10, 0.0, 20, 0.0, 30, 0.0, 40, 5.0,
            0, "ENDBLK", 8, "0", 0, "ENDSEC")
        + Pairs(0, "SECTION", 2, "ENTITIES",
            0, "LINE", 8, "0", 10, 0.0, 20, 0.0, 11, 80.0, 21, 0.0,
            0, "LINE", 8, "0", 10, 80.0, 20, 0.0, 11, 80.0, 21, 60.0,
            0, "LINE", 8, "0", 10, 80.0, 20, 60.0, 11, 0.0, 21, 60.0,
            0, "LINE", 8, "0", 10, 0.0, 20, 60.0, 11, 0.0, 21, 0.0,
            0, "INSERT", 8, "0", 2, "AUK5", 10, 20.0, 20, 20.0, 30, 0.0, 70, 3, 71, 2, 44, 20.0, 45, 20.0,
            0, "ENDSEC", 0, "EOF");

    // AC1014 with a closed LWPOLYLINE and a REGION the reader cannot interpret.
    static string R14Unsupported() =>
        Pairs(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1014", 9, "$INSUNITS", 70, 4, 0, "ENDSEC")
        + Pairs(0, "SECTION", 2, "ENTITIES",
            0, "LWPOLYLINE", 8, "0", 90, 4, 70, 1, 10, 0.0, 20, 0.0, 10, 50.0, 20, 0.0, 10, 50.0, 20, 50.0, 10, 0.0, 20, 50.0,
            0, "REGION", 8, "0", 70, 1, 1, "ABCDEF",
            0, "ENDSEC", 0, "EOF");
}
