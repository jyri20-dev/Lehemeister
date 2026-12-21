using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Models;
using System.Globalization;
using System.Text;
using System.Xml;

namespace FinestSteelCalculator.App.Wpf.Services;

public static class SvgNestProjectSvgBuilder
{
    public static string BuildSvg(IEnumerable<CalcRowItem> rows, double binWidth, double binHeight)
    {
        var input = rows?.ToList();
        if (input?.Any(r => r.OpenCutPaths.Count > 0 || r.EngravingPaths.Count > 0) == true)
            throw new InvalidOperationException("SVGnest ei säilita graveeringut ega avatud lõikeid. Kasuta nende detailide jaoks Calculaatori nestingut ja DXF-eksporti. / SVGnest cannot retain engraving or open cuts; use Calculaator nesting and DXF export.");
        var parts = input?
            .Select(r => r.ToNormalizedPart())
            .SelectMany(ExpandQuantity)
            .ToList() ?? new List<Part>();

        if (parts.Count == 0)
            throw new InvalidOperationException("SVGnesti jaoks pole detaile.");

        const double spacing = 30;
        double maxPartWidth = Math.Max(200, parts.Max(p => Math.Max(1, p.WidthMm)));
        double sourceWidth = Math.Max(binWidth, maxPartWidth * 2 + spacing * 4);
        double cursorX = spacing;
        double cursorY = spacing;
        double rowHeight = 0;

        var sb = new StringBuilder();
        using var writer = XmlWriter.Create(sb, new XmlWriterSettings
        {
            OmitXmlDeclaration = false,
            Indent = true,
            Encoding = Encoding.UTF8
        });

        writer.WriteStartDocument();
        writer.WriteStartElement("svg", "http://www.w3.org/2000/svg");
        writer.WriteAttributeString("version", "1.1");
        writer.WriteAttributeString("data-bin-width", ToS(binWidth));
        writer.WriteAttributeString("data-bin-height", ToS(binHeight));

        var items = new List<SvgPlacedItem>();
        int index = 1;
        foreach (var part in parts)
        {
            var outlines = NormalizeOutlines(part);
            double partWidth = Math.Max(1, GetWidth(outlines));
            double partHeight = Math.Max(1, GetHeight(outlines));

            if (cursorX + partWidth + spacing > sourceWidth)
            {
                cursorX = spacing;
                cursorY += rowHeight + spacing;
                rowHeight = 0;
            }

            items.Add(new SvgPlacedItem
            {
                Part = part,
                Outlines = outlines,
                X = cursorX,
                Y = cursorY,
                Width = partWidth,
                Height = partHeight,
                InstanceName = $"{part.Name}_{index:000}"
            });

            cursorX += partWidth + spacing;
            rowHeight = Math.Max(rowHeight, partHeight);
            index++;
        }

        double sourceHeight = Math.Max(binHeight, cursorY + rowHeight + spacing);
        writer.WriteAttributeString("width", ToS(sourceWidth));
        writer.WriteAttributeString("height", ToS(sourceHeight));
        writer.WriteAttributeString("viewBox", $"0 0 {ToS(sourceWidth)} {ToS(sourceHeight)}");

        writer.WriteStartElement("defs");
        writer.WriteStartElement("style");
        writer.WriteString("path{fill:none;stroke:#111;stroke-width:1;} text{font-family:Segoe UI,Arial,sans-serif;font-size:18px;fill:#111;}");
        writer.WriteEndElement();
        writer.WriteEndElement();

        foreach (var item in items)
        {
            writer.WriteStartElement("g");
            writer.WriteAttributeString("id", SanitizeId(item.InstanceName));
            writer.WriteAttributeString("data-name", item.Part.Name ?? "detail");
            writer.WriteAttributeString("transform", $"translate({ToS(item.X)} {ToS(item.Y)})");

            writer.WriteStartElement("path");
            writer.WriteAttributeString("d", BuildPathData(item.Outlines));
            writer.WriteAttributeString("fill-rule", "evenodd");
            writer.WriteEndElement();

            writer.WriteStartElement("text");
            writer.WriteAttributeString("x", "4");
            writer.WriteAttributeString("y", "20");
            writer.WriteString(item.Part.Name ?? item.InstanceName);
            writer.WriteEndElement();

            writer.WriteEndElement();
        }

        writer.WriteEndElement();
        writer.WriteEndDocument();
        writer.Flush();
        return sb.ToString();
    }

    private static IEnumerable<Part> ExpandQuantity(Part part)
    {
        int qty = Math.Max(1, part.Quantity);
        for (int i = 0; i < qty; i++)
        {
            yield return new Part
            {
                Name = qty > 1 ? $"{part.Name}-{i + 1:00}" : part.Name,
                FilePath = part.FilePath,
                WidthMm = part.WidthMm,
                HeightMm = part.HeightMm,
                ThicknessMm = part.ThicknessMm,
                Quantity = 1,
                PerimeterMm = part.PerimeterMm,
                PierceCount = part.PierceCount,
                MaterialKey = part.MaterialKey,
                Operations = part.Operations,
                Outlines = part.Outlines?.Select(poly => poly.Select(pt => new Point2D(pt.X, pt.Y)).ToList()).ToList() ?? new()
            };
        }
    }

    private static List<List<Point2D>> NormalizeOutlines(Part part)
    {
        var outlines = part.Outlines is { Count: > 0 }
            ? part.Outlines.Where(poly => poly is { Count: >= 2 }).Select(poly => poly.Select(pt => new Point2D(pt.X, pt.Y)).ToList()).ToList()
            : new List<List<Point2D>>
            {
                new()
                {
                    new Point2D(0, 0),
                    new Point2D(part.WidthMm, 0),
                    new Point2D(part.WidthMm, part.HeightMm),
                    new Point2D(0, part.HeightMm),
                    new Point2D(0, 0)
                }
            };

        double minX = outlines.SelectMany(p => p).Min(p => p.X);
        double minY = outlines.SelectMany(p => p).Min(p => p.Y);

        return outlines
            .Select(poly => poly.Select(pt => new Point2D(pt.X - minX, pt.Y - minY)).ToList())
            .ToList();
    }

    private static double GetWidth(List<List<Point2D>> outlines) => outlines.SelectMany(p => p).Max(p => p.X) - outlines.SelectMany(p => p).Min(p => p.X);
    private static double GetHeight(List<List<Point2D>> outlines) => outlines.SelectMany(p => p).Max(p => p.Y) - outlines.SelectMany(p => p).Min(p => p.Y);

    private static string BuildPathData(List<List<Point2D>> outlines)
    {
        var sb = new StringBuilder();
        foreach (var poly in outlines)
        {
            if (poly.Count < 2)
                continue;

            sb.Append("M ");
            sb.Append(ToS(poly[0].X));
            sb.Append(' ');
            sb.Append(ToS(poly[0].Y));
            sb.Append(' ');

            for (int i = 1; i < poly.Count; i++)
            {
                sb.Append("L ");
                sb.Append(ToS(poly[i].X));
                sb.Append(' ');
                sb.Append(ToS(poly[i].Y));
                sb.Append(' ');
            }

            if (poly.Count < 3 || (poly[0].X != poly[^1].X || poly[0].Y != poly[^1].Y))
            {
                sb.Append("L ");
                sb.Append(ToS(poly[0].X));
                sb.Append(' ');
                sb.Append(ToS(poly[0].Y));
                sb.Append(' ');
            }
            sb.Append('Z');
            sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    private static string SanitizeId(string value)
    {
        var chars = value.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray();
        return new string(chars);
    }

    private static string ToS(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private sealed class SvgPlacedItem
    {
        public required Part Part { get; init; }
        public required List<List<Point2D>> Outlines { get; init; }
        public required string InstanceName { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
        public double Width { get; init; }
        public double Height { get; init; }
    }
}
