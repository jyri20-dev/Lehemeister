using FinestSteelCalculator.Core.Models;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.31 (partiid): ühe partii nestingu lehed XML-i jaoks – nimi, masin ja lehed.</summary>
public sealed record NestingXmlBatch(string Name, string MachineName, string MachineCode, IReadOnlyList<NestSheet> Sheets);

public static class NestingXmlExportService
{
    public static string Export(string filePath, IReadOnlyList<NestSheet> sheets)
        => Save(filePath, Build(new[] { new NestingXmlBatch(string.Empty, string.Empty, string.Empty, sheets) }));

    /// <summary>2.7.31 (partiid, Jüri 26.10): kõigi partiide lehed ühte faili. Ühe partiiga on fail täpselt sama mis
    /// <see cref="Export(string, IReadOnlyList{NestSheet})"/>-il. Mitme partiiga on juurel <c>batch_count</c> ning igal lehel
    /// <c>batch</c> (1…), <c>batch_name</c>, <c>machine</c>, <c>machine_code</c> ja <c>thickness_mm</c>; lehtede <c>index</c> jookseb üle
    /// partiide läbi (1, 2, 3 …), et tootmine ei näeks kaht „lehte 1”. Nestimata partii (lehti pole) jäetakse välja.</summary>
    public static string Export(string filePath, IReadOnlyList<NestingXmlBatch> batches)
        => Save(filePath, Build(batches));

    /// <summary>XML dokument mällu (testid).</summary>
    public static XDocument Build(IReadOnlyList<NestingXmlBatch> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);
        // Partii number (1…) jääb programmi järgi, ka kui vahepealne partii on nestimata ja välja jäetud.
        var used = batches.Select((batch, i) => (Batch: batch, No: i + 1)).Where(x => x.Batch.Sheets.Count > 0).ToList();
        if (used.Count == 0 && batches.Count > 0) used.Add((batches[0], 1));
        bool many = used.Count > 1;
        var sheets = used.SelectMany(x => x.Batch.Sheets).ToList();
        if (sheets.SelectMany(s => s.PlacedParts).Any(p => p.Part.IsEstimateOnly))
            throw new InvalidDataException("Hinnangulist PDF-i mõõdumudelit ei saa eksportida tootmise XML-paigutusena.");
        if(sheets.SelectMany(s=>s.PlacedParts).Any(p=>p.Part.OpenCutPaths.Count>0||p.Part.EngravingPaths.Count>0))
            throw new InvalidDataException(DwgTexts.Language=="en"
                ? "This production XML format cannot preserve open cuts or engraving. Export a checked CUT/ENGRAVE DXF instead."
                : "See tootmise XML-vorming ei säilita avatud lõikeradu ega graveeringut. Salvesta kontrollitud CUT/ENGRAVE DXF.");
        var root = new XElement("nesting_export",
            new XAttribute("created_at", DateTime.Now.ToString("s", CultureInfo.InvariantCulture)),
            new XAttribute("sheet_count", sheets.Count),
            new XAttribute("produced_sheet_count", sheets.Sum(s => Math.Max(1, s.RepeatCount))),
            new XAttribute("part_count", sheets.Sum(s => s.PlacedParts.Count)),
            new XAttribute("produced_part_count", sheets.Sum(s => s.PlacedParts.Count * Math.Max(1, s.RepeatCount))));
        if (many)
            root.Add(new XAttribute("batch_count", used.Count));

        int globalIndex = 0;
        foreach (var (sheet, owner) in used.SelectMany(x => x.Batch.Sheets.Select(sh => (sh, x))))
        {
            globalIndex++;
            var sheetEl = new XElement("sheet",
                new XAttribute("index", many ? globalIndex : sheet.Index + 1),
                new XAttribute("name", sheet.SheetName),
                new XAttribute("width_mm", F(sheet.Width)),
                new XAttribute("height_mm", F(sheet.Height)),
                new XAttribute("repeat_count", Math.Max(1, sheet.RepeatCount)),
                new XAttribute("util_pct", F(sheet.UtilPct)),
                new XAttribute("used_area_mm2", F(sheet.UsedArea)));
            if (many)
            {
                var batch = owner.Batch;
                double thickness = sheet.PlacedParts.Count > 0 ? sheet.PlacedParts[0].Part.ThicknessMm : 0;
                sheetEl.Add(new XAttribute("batch", owner.No),
                    new XAttribute("batch_name", batch.Name ?? string.Empty),
                    new XAttribute("machine", batch.MachineName ?? string.Empty),
                    new XAttribute("machine_code", batch.MachineCode ?? string.Empty),
                    new XAttribute("thickness_mm", F(thickness)));
            }

            for (int i = 0; i < sheet.PlacedParts.Count; i++)
            {
                var placed = sheet.PlacedParts[i];
                var partEl = new XElement("placed_part",
                    new XAttribute("row", i + 1),
                    new XAttribute("part_id", placed.Part.Id),
                    new XAttribute("name", placed.Part.Name),
                    new XAttribute("material", placed.Part.MaterialKey ?? string.Empty),
                    new XAttribute("thickness_mm", F(placed.Part.ThicknessMm)),
                    new XAttribute("x_mm", F(placed.X)),
                    new XAttribute("y_mm", F(placed.Y)),
                    new XAttribute("width_mm", F(placed.Width)),
                    new XAttribute("height_mm", F(placed.Height)),
                    new XAttribute("angle_deg", F(placed.AngleDegrees)),
                    new XAttribute("rotated", placed.Rotated),
                    new XAttribute("mirror_x", placed.MirrorX),
                    new XAttribute("include_interior", placed.Part.IncludeInterior),
                    new XAttribute("source_file", placed.Part.FilePath ?? string.Empty));

                if (placed.Part.Outlines is { Count: > 0 })
                {
                    var loopsEl = new XElement("world_geometry_mm");
                    foreach (var loop in TransformLoopsToSheet(placed))
                    {
                        var loopEl = new XElement("loop");
                        foreach (var p in loop)
                        {
                            loopEl.Add(new XElement("pt",
                                new XAttribute("x", F(p.X)),
                                new XAttribute("y", F(p.Y))));
                        }
                        loopsEl.Add(loopEl);
                    }
                    partEl.Add(loopsEl);
                }

                sheetEl.Add(partEl);
            }

            root.Add(sheetEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static string Save(string filePath, XDocument doc)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
        doc.Save(filePath);
        return filePath;
    }

    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Sheet coordinates from the shared placement transform (rotation and mirroring, never scaling).</summary>
    private static List<List<Point2D>> TransformLoopsToSheet(PlacedPart placed)
        => FinestSteelCalculator.Core.Geometry.PartPlacement.SheetRings(placed);
}
