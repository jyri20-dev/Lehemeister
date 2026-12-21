using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Entities;
using netDxf.Units;

namespace FinestSteelCalculator.App.Wpf.Services;

public sealed record DocumentDxfTolerancePolicy
{
    public double CoordinateAbsoluteMm { get; init; } = 1e-7;
    public double CoordinateRelative { get; init; } = 1e-12;
    public double BoundsAbsoluteMm { get; init; } = 1e-6;
    public double BoundsRelative { get; init; } = 1e-10;
    public double AreaAbsoluteMm2 { get; init; } = 1e-5;
    public double AreaRelative { get; init; } = 1e-10;
}

public static class DocumentDxfVerification
{
    /// <summary>Reopens the saved file without using the writer's expectations or import repairs.</summary>
    public static Part Read(string path)
    {
        var document = DxfDocument.Load(path) ?? throw new InvalidDataException("Cannot reopen document DXF.");
        if (document.DrawingVariables.InsUnits != DrawingUnits.Millimeters)
            throw new InvalidDataException("Document DXF units are not millimetres.");
        if (document.Layouts.Any(layout => layout.IsPaperSpace && layout.AssociatedBlock is { } block
            && block.Entities.Any(entity => entity is not Viewport)))
            throw new InvalidDataException("Unexpected paper-space document DXF geometry.");
        var part = new Part { FilePath = path };
        foreach (var entity in document.Entities.All)
        {
            if (entity is not Polyline2D polyline || polyline.Vertexes.Any(v => v.Bulge != 0)
                || polyline.Elevation != 0 || polyline.Normal != Vector3.UnitZ)
                throw new InvalidDataException("Unexpected document DXF geometry.");
            var points = polyline.Vertexes.Select(v => new Point2D(v.Position.X, v.Position.Y)).ToList();
            if (polyline.Layer.Name == "CUT")
            {
                if (polyline.IsClosed) part.Outlines.Add(points);
                else part.OpenCutPaths.Add(new() { Points = points, Closed = false });
            }
            else if (polyline.Layer.Name == "ENGRAVE")
                part.EngravingPaths.Add(new() { Points = points, Closed = polyline.IsClosed });
            else throw new InvalidDataException("Unexpected document DXF layer: " + polyline.Layer.Name);
        }
        var bounds = Bounds(part);
        part.WidthMm = bounds.Width; part.HeightMm = bounds.Height;
        return part;
    }

    public static void Verify(Part expected, Part reopened, DocumentDxfTolerancePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(reopened);
        ArgumentNullException.ThrowIfNull(policy);
        foreach (double tolerance in new[] { policy.CoordinateAbsoluteMm, policy.CoordinateRelative,
                     policy.BoundsAbsoluteMm, policy.BoundsRelative, policy.AreaAbsoluteMm2, policy.AreaRelative })
            if (!double.IsFinite(tolerance) || tolerance < 0)
                throw new ArgumentOutOfRangeException(nameof(policy), "Tolerances must be finite and nonnegative.");
        ValidateFinite(expected); ValidateFinite(reopened);
        if (expected.Outlines.Count == 0 || expected.Outlines.Count != reopened.Outlines.Count)
            throw new InvalidDataException("DXF outer/hole ring count changed.");
        for (int i = 0; i < expected.Outlines.Count; i++)
            ComparePoints(expected.Outlines[i], reopened.Outlines[i], true, policy);
        ComparePaths(expected.OpenCutPaths, reopened.OpenCutPaths, policy);
        ComparePaths(expected.EngravingPaths, reopened.EngravingPaths, policy);
        var a = Bounds(expected); var b = Bounds(reopened);
        if (!Near(a.Width, b.Width, policy.BoundsAbsoluteMm, policy.BoundsRelative)
            || !Near(a.Height, b.Height, policy.BoundsAbsoluteMm, policy.BoundsRelative))
            throw new InvalidDataException("DXF bounding-box dimensions changed.");
        if (!Near(NetArea(expected), NetArea(reopened), policy.AreaAbsoluteMm2, policy.AreaRelative))
            throw new InvalidDataException("DXF net material area changed.");
    }

    private static void ComparePaths(IReadOnlyList<PartPath> a, IReadOnlyList<PartPath> b, DocumentDxfTolerancePolicy policy)
    {
        if (a.Count != b.Count) throw new InvalidDataException("DXF CUT/ENGRAVE path count changed.");
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Closed != b[i].Closed) throw new InvalidDataException("DXF path closure changed.");
            ComparePoints(a[i].Points, b[i].Points, a[i].Closed, policy);
        }
    }

    private static void ComparePoints(IReadOnlyList<Point2D> a, IReadOnlyList<Point2D> b, bool closed,
        DocumentDxfTolerancePolicy policy)
    {
        int na = VertexCount(a, closed), nb = VertexCount(b, closed);
        if (na != nb || na < (closed ? 3 : 2)) throw new InvalidDataException("DXF vertex count changed.");
        for (int i = 0; i < na; i++)
            if (!Near(a[i].X, b[i].X, policy.CoordinateAbsoluteMm, policy.CoordinateRelative)
                || !Near(a[i].Y, b[i].Y, policy.CoordinateAbsoluteMm, policy.CoordinateRelative))
                throw new InvalidDataException("DXF unrounded vertex coordinates changed.");
    }

    private static int VertexCount(IReadOnlyList<Point2D> points, bool closed)
        => closed && points.Count > 1 && points[0] == points[^1] ? points.Count - 1 : points.Count;

    private static void ValidateFinite(Part part)
    {
        if (part.Outlines.SelectMany(r => r).Concat(part.OpenCutPaths.SelectMany(p => p.Points))
            .Concat(part.EngravingPaths.SelectMany(p => p.Points)).Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)))
            throw new InvalidDataException("DXF coordinates are nonfinite.");
    }

    private static (double Width, double Height) Bounds(Part part)
    {
        var points = part.Outlines.SelectMany(r => r).ToArray();
        if (points.Length == 0) throw new InvalidDataException("DXF has no closed material boundary.");
        return (points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
    }

    private static double NetArea(Part part)
        => Math.Abs(Area(part.Outlines[0])) - part.Outlines.Skip(1).Sum(r => Math.Abs(Area(r)));

    private static double Area(IReadOnlyList<Point2D> points)
    {
        double area = 0; var origin = points[0]; int count = VertexCount(points, true);
        for (int i = 0; i < count; i++)
        {
            var a = points[i]; var b = points[(i + 1) % count];
            area += (a.X - origin.X) * (b.Y - origin.Y) - (b.X - origin.X) * (a.Y - origin.Y);
        }
        return area / 2;
    }

    private static bool Near(double a, double b, double abs, double rel)
        => double.IsFinite(a) && double.IsFinite(b) && Math.Abs(a - b) <= abs + rel * Math.Max(Math.Abs(a), Math.Abs(b));
}
