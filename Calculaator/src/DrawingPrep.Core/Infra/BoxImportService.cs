using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Geometry;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>Read-only BySoft BOX Part import. PartJob references are not standalone geometry.
/// Imports nominal contours only, never lead-ins or machine instructions.</summary>
public static class BoxImportService
{
    public static Part Import(string path, CancellationToken ct = default)
    {
        using var input = DrawingFileAccess.OpenRead(path);   // shared like a viewer: a CAD program may hold the file open for writing
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var reader = XmlReader.Create(gzip, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 64 * 1024 * 1024 });
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException("BOX on tühi.");
        if (root.Name.LocalName != "Part")
            throw new InvalidDataException("See BOX on PartJob-tööplaan. Vali selle all olevad detaili BOX-failid; tööplaani viited ei ole detaili geomeetria.");
        var rings = new List<List<Point2D>>();
        double perimeter = 0;
        foreach (var contour in root.Element("Geometries")?.Elements("Contour") ?? Enumerable.Empty<XElement>())
        {
            ct.ThrowIfCancellationRequested();
            var vertices = contour.Element("Vertices")?.Elements("Vertex").ToArray() ?? Array.Empty<XElement>();
            if (vertices.Length < 3) throw new InvalidDataException("BOX sisaldab liiga lühikest kontuuri.");
            var points = vertices.Select(v => Location((string?)v.Attribute("Location"))).ToArray();
            if (Distance(points[0], points[^1]) > 0.001)
                throw new InvalidDataException("BOX sisaldab avatud kontuuri; seda ei suleta vaikimisi.");
            var poly = new List<Point2D>();
            for (int i = 0; i < points.Length - 1; i++)
            {
                var a = points[i]; var b = points[i+1]; double chord = Distance(a,b);
                if (chord < 1e-9) continue;
                double bulge = Number(vertices[i], "Bulge", 0);
                poly.Add(a);
                if (Math.Abs(bulge) < 1e-10) { perimeter += chord; continue; }
                double sweep = 4 * Math.Atan(bulge), radius = chord * (1 + bulge * bulge) / (4 * Math.Abs(bulge));
                double k = (1 - bulge * bulge) / (4 * bulge);
                double cx = (a.X+b.X)/2 - (b.Y-a.Y)*k, cy = (a.Y+b.Y)/2 + (b.X-a.X)*k;
                double start = Math.Atan2(a.Y-cy,a.X-cx);
                // Chord error <= 0.02 mm and <= 5 degrees per segment.
                double step = Math.Min(Math.PI/36, 2*Math.Acos(Math.Clamp(1-0.02/radius,-1,1)));
                int count = (int)Math.Ceiling(Math.Abs(sweep)/Math.Max(step,1e-6));
                if (count > 100000) throw new InvalidDataException("BOX kaar on liiga suur või vigane.");
                for (int j = 1; j < count; j++)
                {
                    ct.ThrowIfCancellationRequested();
                    double t = start+sweep*j/count; poly.Add(new(cx+radius*Math.Cos(t),cy+radius*Math.Sin(t)));
                }
                perimeter += radius*Math.Abs(sweep);
            }
            if (poly.Count < 3) throw new InvalidDataException("Kontuuril puudub pindala.");
            poly.Add(poly[0]); rings.Add(poly);
        }
        if (rings.Count == 0) throw new InvalidDataException("BOX-failis ei leitud toetatud detailikontuure.");
        var unsupported = root.Element("Geometries")?.Elements().Where(e => e.Name.LocalName != "Contour").ToList();
        if (unsupported?.Count > 0)
            throw new InvalidDataException("BOX sisaldab toetamata geomeetriat: " + string.Join(", ",unsupported.Select(e=>e.Name.LocalName).Distinct()));
        string uri = root.Element("Material")?.Attributes().FirstOrDefault(a=>a.Name.LocalName=="uri")?.Value ?? "";
        string material = Uri.UnescapeDataString(uri.Split('#')[0].Split('/').Last());
        var part = new Part { Name = (string?)root.Attribute("Name") ?? Path.GetFileNameWithoutExtension(path),
            FilePath = path, SourceType = "BOX", ThicknessMm = Number(root,"Thickness",0),
            MaterialKey = material, Outlines = rings, PerimeterMm = perimeter, PierceCount = rings.Count, Quantity = 1 };
        var shape = NestGeometry.Build(part,0,true,true); part.WidthMm=shape.Width; part.HeightMm=shape.Height;
        part.SourceMeta["AreaMm2"] = root.Attribute("EffectiveArea") != null ? Number(root,"EffectiveArea",0) : NestGeometry.NetArea(part);
        part.SourceMeta["net_area_mm2"] = part.SourceMeta["AreaMm2"];
        part.SourceMeta["box_material"] = material;
        part.SourceMeta["box_guid"] = (string?)root.Attribute("Guid") ?? "";
        part.SourceMeta["box_revision"] = (string?)root.Attribute("Revision") ?? "";
        return part;
    }
    private static double Number(XElement e,string attr,double fallback)
    {
        var text=(string?)e.Attribute(attr); if(text==null) return fallback;
        if(!double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)||!double.IsFinite(value))
            throw new InvalidDataException($"Vigane BOX arv: {attr}.");
        return value;
    }
    private static Point2D Location(string? s)
    {
        var v=(s??"").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(v.Length!=2) throw new InvalidDataException("Vigane BOX koordinaat.");
        var x=double.Parse(v[0],CultureInfo.InvariantCulture); var y=double.Parse(v[1],CultureInfo.InvariantCulture);
        if(!double.IsFinite(x)||!double.IsFinite(y)) throw new InvalidDataException("Vigane BOX koordinaat.");
        return new(x,y);
    }
    private static double Distance(Point2D a,Point2D b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
}
