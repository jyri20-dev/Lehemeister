using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>Layer names that normally carry no cut geometry. Every other layer stays cut geometry and is
/// reported when it is not a known cut layer. Sources: client DXF review 2026-09-18 (RAAM and PIIR2 = drawing
/// frame, DrawingSheet/OtherObjectType = Tekla sheet and title block, Z-DIMENSIONS, TEKST, BENDLINE/BENDS,
/// mark/BoltMark, ENGRAVING, HATCH, CENTRE, TEMPLATE) plus common CAD conventions (DIM*, TEXT, Defpoints,
/// FRAME, TITLE). A name is a hint, not proof: <see cref="TakeBackIfNothingCut"/> and <see cref="TakeBackOutline"/>
/// return geometry to the cut when the name is evidently wrong for the file, always with a warning.</summary>
internal static class DxfLayerPolicy
{
    public enum Kind { Cut, UnknownCut, NonCut }

    private static readonly Regex NonCut = new(
        @"^(defpoints|.*dim.*|m[oõ][oõ]t.*|m[oõ][oõ]d.*|.*text.*|tekst.*|bend.*|.*mark.*|engrav.*|graveer.*|" +
        @"raam.*|piir2|frame.*|title.*|drawingsheet|otherobjecttype|template|format|hatch.*|viirutus.*|" +
        @"centre.*|center.*|.*tsenter.*|telg.*|abijoon.*|konstruktsioon.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex KnownCut = new(
        @"^(0|cut.*|l[oõ]ige.*|laser.*|geometry|outline.*|outer.*|inner.*|interior.*|holes?|contour.*|kontuur.*|" +
        @"part|bolt|white)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Drawing sheet, frame and title block: a closed contour there is expected to surround the part.</summary>
    private static readonly Regex Frame = new(
        @"^(raam.*|piir2|frame.*|title.*|drawingsheet|otherobjecttype|template|format)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static Kind Classify(string layer)
    {
        string name = (layer ?? "0").Trim();
        if (name.Length == 0 || KnownCut.IsMatch(name)) return Kind.Cut;
        return NonCut.IsMatch(name) ? Kind.NonCut : Kind.UnknownCut;
    }

    public static bool IsFrame(string layer) => Frame.IsMatch((layer ?? "").Trim());

    /// <summary>Nothing is on a cut layer, so the part itself sits on a layer named like annotation (seen in client
    /// files on dim, DEFPOINTS, Tekst, FORMAT and Raam). Takes back the layers that hold closed contours, frame
    /// layers only when no other layer has one, or every excluded layer when none has a closed contour.</summary>
    public static void TakeBackIfNothingCut(DxfGeometryCollector collector, DxfReadReport report, CancellationToken ct, double closeTol = DxfContourBuilder.CloseTol)
    {
        if (collector.Paths.Count > 0 || collector.Excluded.Count == 0) return;
        var layers = collector.Excluded.GroupBy(p => p.Layer, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Paths: g.ToList())).ToList();
        var closed = layers.Where(l => HasClosedContour(l.Paths, ct, closeTol)).ToList();
        var chosen = closed.Where(l => !IsFrame(l.Name)).ToList();
        if (chosen.Count == 0) chosen = closed;
        if (chosen.Count == 0) chosen = layers;
        foreach (var layer in chosen)
        {
            collector.Paths.AddRange(layer.Paths);
            collector.Excluded.RemoveAll(p => string.Equals(p.Layer, layer.Name, StringComparison.OrdinalIgnoreCase));
            TakeBackCounts(report, layer.Name);
        }
        report.Extra.Add(new(ImportSeverity.Warning, "LAYER_TAKEN_BACK",
            $"Lõikekihtidel geomeetriat ei olnud, seega loeti lõikeks kiht(id) {string.Join(", ", chosen.Select(l => $"„{l.Name}”"))}. " +
            "Kontrolli, et seal ei ole mõõt-, tekst- ega raamijooni.",
            $"There was no geometry on the cut layers, so the layer(s) {string.Join(", ", chosen.Select(l => $"\"{l.Name}\""))} were taken as cut. " +
            "Check that they contain no dimension, text or frame lines."));
    }

    /// <summary>A closed entity (closed polyline, circle, ellipse, spline) on an annotation layer, not a frame layer,
    /// that encloses all cut geometry is the part outline drawn on the wrong layer (client file: outline on MÕÕDUD,
    /// holes on 0). Only single closed entities count: dimension and extension lines also close rings around a part
    /// (Tekla "Dimension" layer), but never as one entity. The outline is taken back only when the cut geometry looks
    /// like holes without their outline: none or several contours, none of them inside another. A single contour, or
    /// parts with their own holes (a sheet layout inside a frame on Defpoints or Marking), keep the enclosing entity
    /// out, with a warning. Returns true when geometry was taken back.</summary>
    public static bool TakeBackOutline(DxfGeometryCollector collector, DxfContourSet cut, DxfReadReport report)
    {
        if (collector.Excluded.Count == 0 || collector.Paths.Count == 0) return false;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var path in collector.Paths)
            foreach (var p in path.Points)
            {
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
        // Probe points: one vertex of every cut path; an enclosing outline must hold all of them.
        var probes = collector.Paths.Select(p => p.Points[0]).ToList();

        DxfPath? best = null;
        double bestArea = double.MaxValue;
        foreach (var path in collector.Excluded)
        {
            if (!path.Closed || path.Points.Count < 3 || IsFrame(path.Layer)) continue;
            var box = DxfContourBuilder.Box(path.Points);
            if (box.MinX > minX || box.MinY > minY || box.MaxX < maxX || box.MaxY < maxY) continue;
            double area = Math.Abs(DxfContourBuilder.SignedArea(path.Points));
            if (area >= bestArea || !probes.All(p => DxfContourBuilder.InsideOrOn(path.Points, p, DxfContourBuilder.OnContourTol))) continue;
            best = path;
            bestArea = area;
        }
        if (best == null) return false;

        bool holesOnly = cut.Depth.All(d => d == 0) && cut.Depth.Count != 1;
        if (!holesOnly)
        {
            report.Extra.Add(new(ImportSeverity.Warning, "LAYER_OUTLINE_EXCLUDED",
                $"Kihil „{best.Layer}” (nime järgi mõõt- või tekstikiht) on suletud kontuur, mis ümbritseb kogu detaili; see jäeti lõikest välja. " +
                "Kui see on detaili välispiir, tõsta see lõikekihile.",
                $"The layer \"{best.Layer}\" (a dimension or text layer by name) holds a closed contour that surrounds the whole part; it was left out of the cut. " +
                "If it is the outer boundary of the part, move it to a cut layer."));
            return false;
        }
        collector.Excluded.Remove(best);
        collector.Paths.Add(best);
        if (report.ExcludedLayers.TryGetValue(best.Layer, out int left) && left > 1) report.ExcludedLayers[best.Layer] = left - 1;
        else TakeBackCounts(report, best.Layer);
        report.Extra.Add(new(ImportSeverity.Warning, "LAYER_TAKEN_BACK",
            $"Detaili välispiir on kihil „{best.Layer}”, mis on nime järgi mõõt- või tekstikiht; välispiir loeti lõikeks. " +
            "Kontrolli, et see on detaili kontuur, mitte raam.",
            $"The outer boundary of the part is on the layer \"{best.Layer}\", a dimension or text layer by name; the outer boundary was taken as cut. " +
            "Check that it is the contour of the part, not the frame."));
        return true;
    }

    private static bool HasClosedContour(List<DxfPath> paths, CancellationToken ct, double closeTol)
    {
        if (paths.Any(p => p.Closed)) return true;
        try { return DxfContourBuilder.Build(paths, ct, closeTol).Rings.Count > 0; }
        catch (DxfTooComplexException) { return false; }
    }

    /// <summary>A taken-back layer is cut geometry now: it leaves the excluded list and its unreadable entities count.</summary>
    private static void TakeBackCounts(DxfReadReport report, string layer)
    {
        report.ExcludedLayers.Remove(layer);
        if (report.ExcludedFailed.Remove(layer, out int failed))
            DxfReadReport.Add(report.FailedEntities, $"kihil „{layer}”", failed);
    }
}
