using System.IO;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Entities;
using netDxf.Objects;
using netDxf.Tables;
using netDxf.Units;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Each sheet appears on its own CAD layout tab and in the combined Model space.</summary>
public static class NestingDxfExportService
{
    public static void Export(string path, IReadOnlyList<NestSheet> sheets, string client, string material, DateTime date)
    {
        if (sheets.Count == 0 || !sheets.Any(s => s.PlacedParts.Count > 0))
            throw new InvalidDataException("DXF eksportimiseks pole paigutatud detaile.");
        if (sheets.SelectMany(s => s.PlacedParts).Any(p => p.Part.IsEstimateOnly))
            throw new InvalidDataException("Nesting sisaldab hinnangulist PDF-i mõõdumudelit. Lõike-DXF-i jaoks asenda see tegeliku kontuuriga.");

        // The DXF library writes the complete block/layout tables and valid unique handles.
        // Our old handwritten object graph could be shown as blank by CAD applications.
        var doc = new DxfDocument();
        doc.DrawingVariables.InsUnits = DrawingUnits.Millimeters;
        var sheetLayer = new Layer("LEHED");
        var partLayer = new Layer("DETAILID");
        var labelLayer = new Layer("NIMED_KOGUSED");
        var infoLayer = new Layer("ANDMED");
        var toolPaths = new DxfToolPathWriter(doc);
        int expectedOutlines = 0;
        double modelY = 0;

        for (int i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            if (!double.IsFinite(sheet.Width) || !double.IsFinite(sheet.Height) || sheet.Width <= 0 || sheet.Height <= 0)
                throw new InvalidDataException($"Lehe {i + 1} mõõdud ei sobi DXF-iks.");
            string layoutName = $"LEHT_{i + 1:000}";
            doc.Layouts.Add(new Layout(layoutName));
            int repeat = Math.Max(1, sheet.RepeatCount);
            double font = Math.Clamp(Math.Min(sheet.Width, sheet.Height) / 45, 8, 60);
            double gap = Math.Max(120, sheet.Height * 0.12);
            double modelBottom = modelY + gap;

            foreach (var (layout, offset) in new[] { (layoutName, 0.0), (Layout.ModelSpaceName, modelBottom) })
            {
                doc.Entities.ActiveLayout = layout;
                AddRectangle(sheetLayer, 0, offset, sheet.Width, sheet.Height);
                AddText(infoLayer, $"LEHT {i + 1}/{sheets.Count} | {sheet.Width:0.##} x {sheet.Height:0.##} mm | {repeat}x",
                    0, offset + sheet.Height + font * 2, font);
                AddText(infoLayer, $"Klient: {client} | Materjal: {material} | {date:dd.MM.yyyy}",
                    0, offset + sheet.Height + font * 4, font);

                foreach (var placed in sheet.PlacedParts)
                {
                    if (!double.IsFinite(placed.X) || !double.IsFinite(placed.Y))
                        throw new InvalidDataException($"Lehe {i + 1} detailil on vigane asukoht.");
                    PartPathGeometry.Validate(placed.Part);
                    bool hasToolPaths = placed.Part.OpenCutPaths.Count > 0 || placed.Part.EngravingPaths.Count > 0;
                    var rings = PartPlacement.SheetRings(placed).Where(r => r.Count >= 3).ToList();
                    if (rings.Count == 0)
                        throw new InvalidDataException($"Lehe {i + 1} detailil {placed.Part.Name} puudub kontuur.");
                    foreach (var ring in rings)
                    {
                        if (ring.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)))
                            throw new InvalidDataException($"Lehe {i + 1} detailil {placed.Part.Name} on vigane kontuur.");
                        if (hasToolPaths) toolPaths.AddOutline(placed.Part,ring,offsetY:offset);
                        else AddPolyline(partLayer, ring.Select(p => new Vector2(p.X, p.Y + offset)));
                        if (layout == Layout.ModelSpaceName) expectedOutlines++;
                    }
                    foreach (var toolPath in PartPlacement.SheetPaths(placed, placed.Part.OpenCutPaths)) toolPaths.Add(placed.Part,toolPath,false,offsetY:offset);
                    foreach (var toolPath in PartPlacement.SheetPaths(placed, placed.Part.EngravingPaths)) toolPaths.Add(placed.Part,toolPath,true,offsetY:offset);
                    double labelSize = Math.Clamp(Math.Min(placed.Width, placed.Height) / 8, 3, 18);
                    AddText(labelLayer, $"{placed.Part.Name} x1", placed.X + labelSize,
                        offset + placed.Y + Math.Max(labelSize * 1.5, placed.Height / 2), labelSize);
                }
                int row = 0;
                foreach (var group in sheet.PlacedParts.GroupBy(p => p.Part.Id).OrderBy(g => g.First().Part.Name))
                    AddText(labelLayer, $"{group.First().Part.Name}  {group.Count() * repeat} tk",
                        0, offset + sheet.Height + font * (6 + row++ * 1.6), font);
            }
            modelY = modelBottom + sheet.Height + font * (8 + sheet.PlacedParts.Select(p => p.Part.Id).Distinct().Count() * 1.6) + gap;
        }

        if (expectedOutlines == 0) throw new InvalidDataException("DXF detailikontuurid puuduvad.");
        string temp = path + ".tmp.dxf";
        try
        {
            doc.Entities.ActiveLayout = Layout.ModelSpaceName;
            // netDxf Save() ei viska kirjutamisviga, vaid tagastab false — ilma kontrollita paistaks see eksitavalt
            // „ei õnnestunud uuesti avada” veana.
            if (!doc.Save(temp))
                throw new IOException($"DXF faili kirjutamine ebaõnnestus (netDxf ei salvestanud faili {Path.GetFileName(path)}).");
            var checkedDoc = DxfDocument.Load(temp)
                ?? throw new InvalidDataException("DXF faili ei õnnestunud uuesti avada.");
            toolPaths.Verify(checkedDoc);
            checkedDoc.Entities.ActiveLayout = Layout.ModelSpaceName;
            if (checkedDoc.Entities.All.OfType<Polyline2D>().Count(p => p.IsClosed && (p.Layer.Name == "DETAILID" || p.Layer.Name == "CUT")) != expectedOutlines)
                throw new InvalidDataException("DXF-is puuduvad detailikontuurid.");
            for (int i = 0; i < sheets.Count; i++)
            {
                string name = $"LEHT_{i + 1:000}";
                if (!checkedDoc.Layouts.Any(layout => layout.Name == name))
                    throw new InvalidDataException($"DXF-is puudub paigutus {name}.");
                checkedDoc.Entities.ActiveLayout = name;
                if (sheets[i].PlacedParts.Count > 0 &&
                    !checkedDoc.Entities.All.OfType<Polyline2D>().Any(p => p.IsClosed && (p.Layer.Name == "DETAILID" || p.Layer.Name == "CUT")))
                    throw new InvalidDataException($"DXF-i paigutusel {name} puuduvad detailid.");
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }

        void AddPolyline(Layer layer, IEnumerable<Vector2> vertices)
            => doc.Entities.Add(new Polyline2D(vertices.Select(v => new Polyline2DVertex(v.X, v.Y)), true) { Layer = layer });

        void AddRectangle(Layer layer, double x, double y, double w, double h)
            => AddPolyline(layer, new[] { new Vector2(x, y), new Vector2(x + w, y),
                                          new Vector2(x + w, y + h), new Vector2(x, y + h) });

        void AddText(Layer layer, string value, double x, double y, double height)
            => doc.Entities.Add(new netDxf.Entities.Text(value)
                { Layer = layer, Position = new Vector3(x, y, 0), Height = height });
    }
}
