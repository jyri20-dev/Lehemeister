using System.Text.RegularExpressions;
using netDxf.Entities;
using netDxf.Tables;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>2.7.33: a line drawn dashed is not cut. Cleaned drawings (Lehemeister, the operators' own files) keep the bend lines as yellow
/// or green dashed lines on layers whose name says nothing about bending (YELLOW, 0), so the layer name alone counted them into the cut
/// length and the pierces that go to Monitor. The linetype decides, by its pattern or its name; ByLayer follows the layer.</summary>
internal static class DxfLinetypePolicy
{
    private static readonly Regex DashedName = new(
        @"(dash|hidden|cent(er|re)|phantom|dot|divide|kriips|katkend|telg|varjat|acad_iso(0[2-9]|1\d)|^jis_0[2-9]|^jis_1)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool IsDashed(EntityObject entity, Layer? layer)
    {
        string name = DxfSourceMetadataStore.Get(entity)?.Linetype ?? entity.Linetype?.Name ?? "ByLayer";
        Linetype? line = entity.Linetype;
        if (name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase))
        {
            name = DxfSourceMetadataStore.LayerLinetype(layer);
            line = layer?.Linetype;
        }
        return DashedName.IsMatch(name) || line is { Segments.Count: > 1 };
    }

    /// <summary>Takes the dashed lines out of the cut when the part keeps exactly the same outer boundary without them. A drawing whose
    /// outline itself is dashed, or a file with nothing but dashed lines, stays as it was read.</summary>
    public static DxfContourSet LeaveOutDashed(DxfGeometryCollector collector, DxfContourSet all, DxfReadReport report, CancellationToken ct, double closeTol)
    {
        var dashed = collector.Paths.Where(p => p.Dashed).ToList();
        if (dashed.Count == 0 || dashed.Count == collector.Paths.Count || all.Rings.Count == 0) return all;
        var solid = DxfContourBuilder.Build(collector.Paths.Where(p => !p.Dashed).ToList(), ct, closeTol);
        double before = OuterArea(all), after = OuterArea(solid);
        if (after <= 0 || Math.Abs(before - after) > 1e-4 * before || solid.OpenInside.Count(inside => !inside) > all.OpenInside.Count(inside => !inside)) return all;
        collector.Paths.RemoveAll(p => p.Dashed);
        report.DashedLines = dashed.Count;
        report.DashedLength = dashed.Sum(p => DxfContourBuilder.Length(p.Points, p.Closed));
        var rings = DxfContourBuilder.Build(dashed, ct, closeTol).Rings;
        report.DashedRings = rings.Count;
        report.DashedRingLength = rings.Sum(r => DxfContourBuilder.Length(r, true));
        return solid;
    }

    private static double OuterArea(DxfContourSet set)
        => set.Rings.Where((_, i) => set.Depth[i] == 0).Sum(r => Math.Abs(DxfContourBuilder.SignedArea(r)));
}
