using System.IO;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using netDxf;
using netDxf.Units;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Exports confirmed cut and engraving paths with a CAD library and verifies the saved geometry.</summary>
public static class PreparedDxfExportService
{
    /// <param name="language">The language of the error texts; null = the interface language.</param>
    public static void Export(string path, IReadOnlyList<Part> parts, string? language = null)
    {
        language ??= DwgTexts.Language;
        if (parts.Count == 0) throw DwgTexts.Invalid(DwgTexts.ExportNoParts, language);
        if (parts.Any(part => part.IsEstimateOnly)) throw DwgTexts.Invalid(DwgTexts.ExportEstimate, language);
        var document = new DxfDocument();
        document.DrawingVariables.InsUnits = DrawingUnits.Millimeters;
        var writer = new DxfToolPathWriter(document);
        double offsetX = 0;
        foreach (var part in parts)
        {
            if (!double.IsFinite(part.WidthMm) || part.WidthMm <= 0 || part.Outlines.Count == 0)
                throw DwgTexts.Invalid(DwgTexts.ExportNoOutline, language, part.Name);
            PartPathGeometry.Validate(part);
            foreach (var ring in part.Outlines)
            {
                if (ring.Count < 3 || ring.Any(point => !double.IsFinite(point.X) || !double.IsFinite(point.Y)))
                    throw DwgTexts.Invalid(DwgTexts.ExportBadContour, language, part.Name);
                writer.AddOutline(part,ring,offsetX);
            }
            foreach(var cut in part.OpenCutPaths) writer.Add(part,cut,false,offsetX);
            foreach(var engraving in part.EngravingPaths) writer.Add(part,engraving,true,offsetX);
            offsetX += part.WidthMm + 10;
        }
        string temporary = path + ".tmp.dxf";
        try
        {
            if(!document.Save(temporary)) throw new IOException("DXF export could not write the file.");
            var check = DxfDocument.Load(temporary) ?? throw DwgTexts.Invalid(DwgTexts.ExportReopen, language);
            writer.Verify(check);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
