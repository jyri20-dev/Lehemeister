using System.IO;
using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;
using netDxf.Units;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Exports confirmed cut contours with a CAD library and verifies the saved file.</summary>
public static class PreparedDxfExportService
{
    public static void Export(string path, IReadOnlyList<Part> parts)
    {
        if (parts.Count == 0) throw new InvalidDataException("DXF-i jaoks pole ühtegi kinnitatud detaili.");
        if (parts.Any(part => part.IsEstimateOnly))
            throw new InvalidDataException("Hinnangulist PDF-i mõõdumudelit ei tohi eksportida lõike-DXF-ina. Vaja on tegelikku laotusjoonist.");
        var document = new DxfDocument();
        document.DrawingVariables.InsUnits = DrawingUnits.Millimeters;
        var cutLayer = new Layer("CUT");
        double offsetX = 0;
        int count = 0;
        foreach (var part in parts)
        {
            if (!double.IsFinite(part.WidthMm) || part.WidthMm <= 0 || part.Outlines.Count == 0)
                throw new InvalidDataException($"Detailil {part.Name} pole sobivat lõikekontuuri.");
            foreach (var ring in part.Outlines)
            {
                if (ring.Count < 3 || ring.Any(point => !double.IsFinite(point.X) || !double.IsFinite(point.Y)))
                    throw new InvalidDataException($"Detailil {part.Name} on vigane kontuur.");
                document.Entities.Add(new Polyline2D(
                    ring.Select(point => new Polyline2DVertex(point.X + offsetX, point.Y)), true)
                    { Layer = cutLayer });
                count++;
            }
            offsetX += part.WidthMm + 10;
        }

        string temporary = path + ".tmp.dxf";
        try
        {
            document.Save(temporary);
            var check = DxfDocument.Load(temporary)
                ?? throw new InvalidDataException("Salvestatud DXF-i ei saanud CAD-teegiga uuesti avada.");
            if (check.Entities.All.OfType<Polyline2D>().Count(entity => entity.Layer.Name == "CUT") != count)
                throw new InvalidDataException("Salvestatud DXF-ist puuduvad lõikekontuurid.");
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
