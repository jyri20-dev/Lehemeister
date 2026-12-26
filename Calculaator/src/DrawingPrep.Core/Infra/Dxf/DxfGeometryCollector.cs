using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>What the readers skipped or could not use; turned into import diagnostics.</summary>
internal sealed class DxfReadReport
{
    public Dictionary<string, int> ExcludedLayers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> HiddenLayers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> UnknownLayers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> IgnoredEntities { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> UnsupportedEntities { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> FailedEntities { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ImportDiagnostic> Extra { get; } = new();
    /// <summary>Entities on non-cut layers that could not be read, per layer; they matter only if the layer is taken back.</summary>
    public Dictionary<string, int> ExcludedFailed { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int NonPlanar { get; set; }
    public int SmoothedPolylines { get; set; }
    public int HiddenEntities { get; set; }
    public int PaperSpace { get; set; }
    public int FitPointSplines { get; set; }
    public int Vertices { get; set; }
    /// <summary>2.7.33: dashed lines (bend lines, hidden edges) left out of the cut, and their length in mm.</summary>
    public int DashedLines { get; set; }
    /// <summary>2.7.35: viitejooned (märkus, mitte lõige), mis jäeti lõikest välja (<see cref="DxfLeaderPolicy"/>).</summary>
    public int LeaderLines { get; set; }
    public double DashedLength { get; set; }
    /// <summary>Closed contours made of dashed lines only: a hole drawn with the wrong linetype would go missing from the cut.</summary>
    public int DashedRings { get; set; }
    public double DashedRingLength { get; set; }

    public static void Add(Dictionary<string, int> counts, string key, int n = 1)
        => counts[key] = counts.TryGetValue(key, out var c) ? c + n : n;

    /// <summary>Entities that were counted per layer: the key is the Estonian text <c>kihil „name”</c>.</summary>
    private const string OnLayerPrefix = "kihil „";

    public static string List(Dictionary<string, int> counts, bool english = false)
        => string.Join(", ", counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{(kv.Key.Length == 0 ? (english ? "(unnamed)" : "(nimetu)") : english ? EnglishKey(kv.Key) : kv.Key)} ({kv.Value})"));

    private static string EnglishKey(string key)
        => key.StartsWith(OnLayerPrefix, StringComparison.Ordinal) && key.EndsWith('”') ? "on layer \"" + key[OnLayerPrefix.Length..^1] + "\"" : key;
}

/// <summary>Thrown when a drawing is too large to import safely.</summary>
internal sealed class DxfTooComplexException : IOException
{
    /// <param name="message">The Estonian message.</param>
    /// <param name="english">Its English twin (see <see cref="BilingualText"/>), for the cleaner in the English interface.</param>
    public DxfTooComplexException(string message, string? english = null) : base(message)
    {
        if (english != null) Data[BilingualText.EnglishKey] = english;
    }
}

/// <summary>Turns netDxf entities (model space, recursively through INSERT) into millimetre polylines.
/// Block references get their full transform (position, rotation, non-uniform or negative scale, nested
/// blocks); curves are tessellated in their own frame and then mapped, so the chord bound survives scaling.
/// Entities on layer 0 inside a block take the INSERT's layer. Geometry on non-cut layers goes to
/// <see cref="Excluded"/> (the layer policy may take it back); hidden layers, annotation and unsupported
/// entities are counted in the report, never silently dropped.</summary>
internal sealed class DxfGeometryCollector
{
    public const int MaxBlockDepth = 16;
    /// <summary>Hard limit on imported vertices per file (a 3000 × 1500 sheet with 10 000 holes stays below it).</summary>
    public const int MaxVertices = 1_000_000;
    public const int MaxSplinePoints = 16_384;

    private readonly double _scale;
    private readonly DxfReadReport _report;
    private readonly CancellationToken _ct;
    private bool _dashed;

    public List<DxfPath> Paths { get; } = new();
    /// <summary>Geometry on layers whose name says they are not cut (dimensions, text, frame, ...).</summary>
    public List<DxfPath> Excluded { get; } = new();

    public DxfGeometryCollector(double scaleToMm, DxfReadReport report, CancellationToken ct)
    {
        _scale = scaleToMm;
        _report = report;
        _ct = ct;
    }

    public void AddModelSpace(IEnumerable<EntityObject> entities)
        => AddEntities(entities, Affine2.Scale(_scale), null, new List<string>());

    private sealed class NonPlanarException : Exception { }

    private void AddEntities(IEnumerable<EntityObject> entities, Affine2 xf, Layer? inherited, List<string> blockStack)
    {
        foreach (var entity in entities)
        {
            _ct.ThrowIfCancellationRequested();
            if (entity == null) continue;
            if (!entity.IsVisible) { _report.HiddenEntities++; continue; }
            var layer = entity.Layer;
            if (inherited != null && (layer == null || string.Equals(layer.Name, "0", StringComparison.OrdinalIgnoreCase)))
                layer = inherited;
            string layerName = layer?.Name ?? "0";
            bool hidden = layer != null && (layer.IsFrozen || !layer.IsVisible);

            if (entity is Insert insert)
            {
                AddInsert(insert, xf, layer, blockStack);
                continue;
            }

            string kind = KindName(entity);
            if (entity is not (Line or Arc or Circle or Ellipse or Polyline2D or Polyline3D or Spline))
            {
                DxfReadReport.Add(entity is MLine or Mesh or PolyfaceMesh or PolygonMesh
                    ? _report.UnsupportedEntities : _report.IgnoredEntities, kind);
                continue;
            }
            if (hidden) { DxfReadReport.Add(_report.HiddenLayers, layerName); continue; }
            bool excluded = false;
            switch (DxfLayerPolicy.Classify(layerName))
            {
                case DxfLayerPolicy.Kind.NonCut: DxfReadReport.Add(_report.ExcludedLayers, layerName); excluded = true; break;
                case DxfLayerPolicy.Kind.UnknownCut: DxfReadReport.Add(_report.UnknownLayers, layerName); break;
            }
            _dashed = DxfLinetypePolicy.IsDashed(entity, layer);
            try { AddGeometry(entity, xf, layerName, kind, excluded ? Excluded : Paths); }
            catch (DxfTooComplexException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception) when (excluded) { DxfReadReport.Add(_report.ExcludedFailed, layerName); }
            catch (NonPlanarException) { _report.NonPlanar++; }
            catch (Exception) { DxfReadReport.Add(_report.FailedEntities, kind); }
        }
    }

    private void AddInsert(Insert insert, Affine2 xf, Layer? layer, List<string> blockStack)
    {
        var block = insert.Block;
        if (block == null) return;
        if (layer?.IsFrozen == true)
        {
            DxfReadReport.Add(_report.HiddenLayers, layer.Name, Math.Max(1, block.Entities.Count));
            return;
        }
        if (blockStack.Count >= MaxBlockDepth || blockStack.Contains(block.Name, StringComparer.OrdinalIgnoreCase))
        {
            _report.Extra.Add(new(ImportSeverity.Blocking, "BLOCK_DEPTH",
                $"Ploki „{block.Name}” pesastus on liiga sügav või tsükliline; see jäi importimata.",
                $"The nesting of the block \"{block.Name}\" is too deep or circular; it was not imported."));
            return;
        }
        var m = insert.GetTransformation();
        // Same relative 1e-6 planarity tolerance as for arc and circle normals, scaled by the block's own scale.
        double tilt = 1e-6 * Math.Max(1e-12, Math.Max(Math.Abs(m.M11) + Math.Abs(m.M12), Math.Max(Math.Abs(m.M21) + Math.Abs(m.M22), Math.Abs(m.M33))));
        if (Math.Abs(m.M13) > tilt || Math.Abs(m.M23) > tilt || Math.Abs(m.M31) > tilt || Math.Abs(m.M32) > tilt)
        {
            // Block reference tilted out of the XY plane.
            _report.NonPlanar += Math.Max(1, block.Entities.Count);
            return;
        }
        double ox = block.Origin.X, oy = block.Origin.Y;
        var local = new Affine2(m.M11, m.M12, m.M21, m.M22,
            insert.Position.X - (m.M11 * ox + m.M12 * oy), insert.Position.Y - (m.M21 * ox + m.M22 * oy));
        blockStack.Add(block.Name);
        AddEntities(block.Entities, xf.After(local), layer, blockStack);
        blockStack.RemoveAt(blockStack.Count - 1);
    }

    internal void AddGeometry(EntityObject entity, Affine2 xf, string layer, string kind, List<DxfPath> target)
    {
        // Chord tolerance in the entity's own units, so the bound holds after block scaling and unit scale.
        double tol = CurveTessellation.ChordToleranceMm / Math.Max(1e-12, xf.MaxStretch);
        switch (entity)
        {
            case Line line:
                RequireFlat(line.StartPoint.Z, line.EndPoint.Z, Math.Max(1, (line.EndPoint - line.StartPoint).Modulus()));
                Emit(new List<(double, double)> { (line.StartPoint.X, line.StartPoint.Y), (line.EndPoint.X, line.EndPoint.Y) },
                    false, xf, layer, kind, target);
                break;
            case Arc arc:
            {
                var (sx, cx, cy) = Ocs(arc.Normal, arc.Center);
                double sweep = ((arc.EndAngle - arc.StartAngle) % 360 + 360) % 360;
                if (sweep < 1e-9) sweep = 360;
                var pts = CurveTessellation.Arc(0, 0, arc.Radius, arc.StartAngle * Math.PI / 180, sweep * Math.PI / 180, tol);
                Emit(pts.Select(p => (cx + sx * p.X, cy + p.Y)).ToList(), false, xf, layer, kind, target);
                break;
            }
            case Circle circle:
            {
                var (sx, cx, cy) = Ocs(circle.Normal, circle.Center);
                var pts = CurveTessellation.Arc(0, 0, circle.Radius, 0, 2 * Math.PI, tol);
                pts.RemoveAt(pts.Count - 1);
                Emit(pts.Select(p => (cx + sx * p.X, cy + p.Y)).ToList(), true, xf, layer, kind, target);
                break;
            }
            case Ellipse ellipse:
            {
                var (sx, cx, cy) = Ocs(ellipse.Normal, ellipse.Center);
                // netDxf axes are full lengths; start/end are polar angles from the major axis.
                double a = ellipse.MajorAxis / 2, b = ellipse.MinorAxis / 2;
                double rot = ellipse.Rotation * Math.PI / 180, cr = Math.Cos(rot), sr = Math.Sin(rot);
                bool full = ellipse.IsFullEllipse;
                double t0 = full ? 0 : Param(ellipse.StartAngle, a, b), t1 = full ? 2 * Math.PI : Param(ellipse.EndAngle, a, b);
                double sweep = full ? 2 * Math.PI : ((t1 - t0) % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
                if (sweep < 1e-12) sweep = 2 * Math.PI;
                var pts = CurveTessellation.Ellipse(a, b, t0, sweep, tol);
                if (full) pts.RemoveAt(pts.Count - 1);
                Emit(pts.Select(p => (cx + sx * (p.X * cr - p.Y * sr), cy + (p.X * sr + p.Y * cr))).ToList(), full, xf, layer, kind, target);
                break;
            }
            case Polyline2D poly:
            {
                var (sx, _, _) = Ocs(poly.Normal, Vector3.Zero);
                var verts = poly.Vertexes;
                if (verts.Count < 2) break;
                bool closed = poly.IsClosed;
                if (poly.SmoothType != PolylineSmoothType.NoSmooth)
                {
                    var curve = FrameSpline(verts.Select(v => new Vector3(v.Position.X, v.Position.Y, 0)).ToList(), poly.SmoothType, closed, tol, out bool curveClosed);
                    Emit(curve.Select(p => (sx * p.X, p.Y)).ToList(), curveClosed, xf, layer, kind, target);
                    break;
                }
                var pts = new List<(double X, double Y)>();
                for (int i = 0; i < verts.Count; i++)
                {
                    var a = (verts[i].Position.X, verts[i].Position.Y);
                    pts.Add(a);
                    if (i == verts.Count - 1 && !closed) break;
                    var next = verts[(i + 1) % verts.Count];
                    // The bulge of a vertex describes the segment to the next vertex, including the closing one.
                    pts.AddRange(CurveTessellation.BulgeInterior(a, (next.Position.X, next.Position.Y), verts[i].Bulge, tol));
                }
                Emit(pts.Select(p => (sx * p.X, p.Y)).ToList(), closed, xf, layer, kind, target);
                break;
            }
            case Polyline3D poly3:
            {
                var verts = poly3.Vertexes;
                if (verts.Count < 2) break;
                RequireFlat(verts.Min(v => v.Z), verts.Max(v => v.Z), 1);
                if (poly3.SmoothType != PolylineSmoothType.NoSmooth)
                {
                    var curve = FrameSpline(verts.ToList(), poly3.SmoothType, poly3.IsClosed, tol, out bool curveClosed);
                    Emit(curve, curveClosed, xf, layer, kind, target);
                    break;
                }
                Emit(verts.Select(v => (v.X, v.Y)).ToList(), poly3.IsClosed, xf, layer, kind, target);
                break;
            }
            case Spline spline:
            {
                var pts = SplinePoints(spline, tol, out bool closed);
                Emit(pts, closed, xf, layer, kind, target);
                break;
            }
        }
    }

    /// <summary>netDxf keeps arc/circle/ellipse centres in world coordinates and angles in the object
    /// coordinate system. Only normals along ±Z are planar; for -Z the OCS x axis points to -X.</summary>
    private static (double SignX, double Cx, double Cy) Ocs(Vector3 normal, Vector3 center)
    {
        double len = normal.Modulus();
        if (!(len > 0)) return (1, center.X, center.Y);
        if (Math.Abs(normal.X / len) > 1e-6 || Math.Abs(normal.Y / len) > 1e-6) throw new NonPlanarException();
        return (normal.Z < 0 ? -1 : 1, center.X, center.Y);
    }

    private static void RequireFlat(double zMin, double zMax, double size)
    {
        if (Math.Abs(zMax - zMin) > 1e-6 * Math.Max(1, size)) throw new NonPlanarException();
    }

    /// <summary>Ellipse parameter of a polar angle (degrees) measured from the major axis.</summary>
    private static double Param(double polarDeg, double a, double b)
    {
        double phi = polarDeg * Math.PI / 180;
        double t = Math.Atan2(a * Math.Sin(phi), b * Math.Cos(phi));
        return t < 0 ? t + 2 * Math.PI : t;
    }

    /// <summary>A PEDIT spline-fit polyline as netDxf loads it: only the frame. The curve is the quadratic or cubic
    /// B-spline over the frame vertices, clamped when open and periodic when closed; never the frame polygon.</summary>
    private List<(double X, double Y)> FrameSpline(List<Vector3> frame, PolylineSmoothType smooth, bool closed, double tol, out bool curveClosed)
    {
        _report.SmoothedPolylines++;
        int degree = Math.Min(smooth == PolylineSmoothType.Quadratic ? 2 : 3, frame.Count - 1);
        if (degree < 2)
        {
            curveClosed = closed;
            return frame.Select(v => (v.X, v.Y)).ToList();
        }
        return SplinePoints(new Spline(frame, null, (short)degree, closed), tol, out curveClosed);
    }

    /// <summary>Evaluates the NURBS with netDxf and doubles the sample count until the chord error
    /// (midpoint deviation) is within tol. Never uses the control polygon.</summary>
    private List<(double X, double Y)> SplinePoints(Spline spline, double tol, out bool closed)
    {
        var cps = spline.ControlPoints;
        if (cps == null || cps.Length < 2)
        {
            var fit = spline.FitPoints;
            if (fit == null || fit.Count < 2) throw new InvalidDataException("SPLINE ilma punktideta.");
            RequireFlat(fit.Min(p => p.Z), fit.Max(p => p.Z), 1);
            _report.FitPointSplines++;
            closed = spline.IsClosed || spline.IsClosedPeriodic;
            return fit.Select(p => (p.X, p.Y)).ToList();
        }
        RequireFlat(cps.Min(p => p.Z), cps.Max(p => p.Z), 1);
        bool periodic = spline.IsClosedPeriodic;
        int n = Math.Clamp(cps.Length * 8, 16, MaxSplinePoints);
        var coarse = Sample(spline, n);
        while (true)
        {
            _ct.ThrowIfCancellationRequested();
            // Periodic: n points at i/n. Open: n points at i/(n-1). Doubling keeps the coarse points.
            int fineCount = periodic ? 2 * n : 2 * n - 1;
            if (fineCount > MaxSplinePoints) break;
            var fine = Sample(spline, fineCount);
            double error = 0;
            int segments = periodic ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                var a = fine[2 * i]; var mid = fine[2 * i + 1]; var b = fine[(2 * i + 2) % fine.Count];
                error = Math.Max(error, SegmentDistance(mid, a, b));
            }
            coarse = fine; n = fineCount;
            if (error <= tol) break;
        }
        closed = periodic || spline.IsClosed;
        if (!closed && coarse.Count > 2 && SamePoint(coarse[0], coarse[^1], tol)) closed = true;
        if (closed && coarse.Count > 2 && SamePoint(coarse[0], coarse[^1], tol)) coarse.RemoveAt(coarse.Count - 1);
        return coarse;
    }

    private static List<(double X, double Y)> Sample(Spline spline, int count)
        => spline.PolygonalVertexes(count).Select(v => (v.X, v.Y)).ToList();

    private static bool SamePoint((double X, double Y) a, (double X, double Y) b, double tol)
        => Math.Abs(a.X - b.X) <= tol && Math.Abs(a.Y - b.Y) <= tol;

    private static double SegmentDistance((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
        double t = len < 1e-24 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
        double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    private void Emit(List<(double X, double Y)> local, bool closed, Affine2 xf, string layer, string kind, List<DxfPath> target)
    {
        var path = new DxfPath { Closed = closed, Layer = layer, Kind = kind, Dashed = _dashed };
        foreach (var (x, y) in local)
        {
            var (wx, wy) = xf.Apply(x, y);
            if (!double.IsFinite(wx) || !double.IsFinite(wy)) throw new InvalidDataException("Vigane koordinaat.");
            path.Points.Add(new Point2D(wx, wy));
        }
        if (closed && path.Points.Count > 2 && path.Points[0] == path.Points[^1]) path.Points.RemoveAt(path.Points.Count - 1);
        if (path.Points.Count < 2) return;
        _report.Vertices += path.Points.Count;
        if (_report.Vertices > MaxVertices)
            throw new DxfTooComplexException($"Joonis on liiga keerukas (üle {MaxVertices:N0} tipu). Puhasta joonis või vali ainult detaili kiht.",
                FormattableString.Invariant($"The drawing is too complex (more than {MaxVertices:N0} vertices). Clean the drawing or choose only the layer of the part."));
        target.Add(path);
    }

    internal static string KindName(EntityObject entity) => entity switch
    {
        Polyline2D => "LWPOLYLINE",
        Polyline3D => "POLYLINE",
        Face3D => "3DFACE",
        MText => "MTEXT",
        PolyfaceMesh => "POLYFACE",
        _ => entity.Type.ToString().ToUpperInvariant(),
    };
}
