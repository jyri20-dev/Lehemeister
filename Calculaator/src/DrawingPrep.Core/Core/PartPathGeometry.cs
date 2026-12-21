using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>Validation and ownership checks for paths that do not define material boundaries.</summary>
public static class PartPathGeometry
{
    public static List<PartPath> CopyAll(IEnumerable<PartPath>? paths)
        => paths?.Select(p => p.Copy()).ToList() ?? new();

    /// <summary>Stable machining-role identity for approval invalidation; empty preserves legacy cut-only fingerprints.</summary>
    public static string Fingerprint(IEnumerable<PartPath>? openCuts, IEnumerable<PartPath>? engravings)
    {
        var entries = new List<string>();
        Add("CUT",openCuts);
        Add("ENGRAVE",engravings);
        if(entries.Count==0)return string.Empty;
        entries.Sort(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",entries))));

        void Add(string role,IEnumerable<PartPath>? paths)
        {
            foreach(var path in paths??Enumerable.Empty<PartPath>())
                entries.Add(JsonSerializer.Serialize(new
                {
                    Role=role, path.Id, path.Closed,
                    SourceObjectIds=(path.SourceObjectIds??new()).OrderBy(id=>id,StringComparer.Ordinal).ToList(),
                    path.Points
                }));
        }
    }
    public static double Length(PartPath path)
        => ContourGeometry.Analyze(path.Points, path.Closed, false).LengthMm;

    public static void Validate(PartPath path, bool openCut = false)
    {
        if (path == null || path.Points == null || path.Points.Count < (path.Closed ? 3 : 2)
            || path.Points.Any(p => p == null || !double.IsFinite(p.X) || !double.IsFinite(p.Y))
            || openCut && (path.Closed || Math.Abs(path.Points[0].X-path.Points[^1].X)<1e-7 && Math.Abs(path.Points[0].Y-path.Points[^1].Y)<1e-7)
            || Length(path) <= 1e-7)
            throw new ArgumentException("Lõike- või graveerimisraja geomeetria on vigane; kontrolli valikut.")
                .WithEnglish("The cut or engraving path geometry is invalid; review the selection.");
    }

    public static void Validate(Part part)
    {
        foreach (var path in part.OpenCutPaths ?? new()) ValidateOwned(path, true);
        foreach (var path in part.EngravingPaths ?? new()) ValidateOwned(path, false);
        void ValidateOwned(PartPath path, bool isCut)
        {
            Validate(path,isCut);
            if(!IsInside(part,path))throw new ArgumentException("Rada ei asu oma detaili materjalialal; kontrolli detailiomanikku. / Path lies outside its owner material; review ownership.");
        }
    }

    /// <summary>Every segment must stay in the material of this owner. A path is never clipped or reassigned by proximity.</summary>
    public static bool IsInside(Part part, PartPath path)
    {
        if (part.Outlines.Count == 0 || path.Points.Count < 2) return false;
        if (path.Points.Any(p => !MaterialAt(part.Outlines, p))) return false;
        int count = path.Closed ? path.Points.Count : path.Points.Count - 1;
        for (int i = 0; i < count; i++)
        {
            var a = path.Points[i]; var b = path.Points[(i + 1) % path.Points.Count];
            var cuts = new List<double> { 0, 1 };
            foreach (var ring in part.Outlines)
                for (int j = 0; j < ring.Count; j++)
                    AddIntersections(a, b, ring[j], ring[(j + 1) % ring.Count], cuts);
            cuts.Sort();
            for (int j = 1; j < cuts.Count; j++)
            {
                if (cuts[j] - cuts[j - 1] < 1e-10) continue;
                double t = (cuts[j] + cuts[j - 1]) / 2;
                if (!MaterialAt(part.Outlines, new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t))) return false;
            }
        }
        return true;
    }

    private static bool MaterialAt(IReadOnlyList<List<Point2D>> rings, Point2D point)
    {
        int count = 0;
        foreach (var ring in rings)
        {
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % ring.Count];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double len = dx * dx + dy * dy;
                double t = len <= 1e-20 ? 0 : Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / len, 0, 1);
                double x = a.X + t * dx - point.X, y = a.Y + t * dy - point.Y;
                if (x * x + y * y <= 1e-14) return true;
            }
            if (NestGeometry.Contains(ring, point)) count++;
        }
        return count % 2 == 1;
    }

    private static void AddIntersections(Point2D a, Point2D b, Point2D c, Point2D d, List<double> cuts)
    {
        double rx = b.X - a.X, ry = b.Y - a.Y, sx = d.X - c.X, sy = d.Y - c.Y;
        double den = rx * sy - ry * sx, qx = c.X - a.X, qy = c.Y - a.Y;
        if (Math.Abs(den) > 1e-12)
        {
            double t = (qx * sy - qy * sx) / den, u = (qx * ry - qy * rx) / den;
            if (t >= -1e-10 && t <= 1 + 1e-10 && u >= -1e-10 && u <= 1 + 1e-10) cuts.Add(Math.Clamp(t, 0, 1));
        }
        else if (Math.Abs(qx * ry - qy * rx) <= 1e-10)
        {
            double norm = rx * rx + ry * ry;
            if (norm <= 1e-20) return;
            cuts.Add(Math.Clamp((qx * rx + qy * ry) / norm, 0, 1));
            cuts.Add(Math.Clamp(((d.X - a.X) * rx + (d.Y - a.Y) * ry) / norm, 0, 1));
        }
    }
}
