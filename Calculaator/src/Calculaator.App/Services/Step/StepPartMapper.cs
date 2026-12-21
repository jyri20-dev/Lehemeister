using System.Globalization;
using System.IO;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>One row of the STEP parts list: a part of a file, or several parts of the same file with the same shape and thickness
/// (identical plates under different names) when merging is on. <see cref="Instances"/> is the number in the file (nested assemblies
/// multiplied), the quantity the user wants is chosen later.</summary>
public sealed class StepPartGroup
{
    public StepFileOutcome Outcome { get; init; } = null!;
    public StepPart Part { get; init; } = null!;
    public IReadOnlyList<StepPart> Members { get; init; } = Array.Empty<StepPart>();
    public int Instances { get; init; }

    public StepFileResult File => Outcome.Result!;
    public string FilePath => Outcome.Path;
    public string FileName => Path.GetFileName(Outcome.Path);
    public IReadOnlyList<string> Names => Members.Select(m => m.Name).Distinct(StringComparer.Ordinal).ToList();
    /// <summary>True for a part that can become a calculation row: a flat part that has contours.</summary>
    public bool CanImport => Part.IsFlat && File.ContoursOf(Part).Count > 0;

    /// <summary>The name of the calculation row, as the worker names it: the name of the FILE for a file of one part (the product names inside a STEP
    /// file are mostly generated ids), "file – part name" or "file – #n" for the parts of an assembly. The file name when the worker gave none.</summary>
    public string RowName => string.IsNullOrWhiteSpace(Part.Name) ? Path.GetFileNameWithoutExtension(Outcome.Path) : Part.Name;
}

public static class StepPartGrouping
{
    /// <summary>Rows of the analysed files in file and part order. With <paramref name="mergeByGeometry"/> flat parts of one file with the
    /// same shape key and thickness are one row (instances added, names kept); a mirror image has its own shape key and stays a row of its own.</summary>
    public static List<StepPartGroup> Group(IEnumerable<StepFileOutcome> outcomes, bool mergeByGeometry)
    {
        var rows = new List<StepPartGroup>();
        foreach (var outcome in outcomes.Where(o => o.IsOk))
        {
            var merged = new Dictionary<(string, long), List<StepPart>>();
            var order = new List<List<StepPart>>();
            foreach (var part in outcome.Result!.Parts)
            {
                if (mergeByGeometry && part.IsFlat && !string.IsNullOrEmpty(part.ShapeKey))
                {
                    var key = (part.ShapeKey!, (long)Math.Round((part.ThicknessMm ?? 0) * 1000));
                    if (!merged.TryGetValue(key, out var list))
                    {
                        merged[key] = list = new List<StepPart>();
                        order.Add(list);
                    }
                    list.Add(part);
                }
                else order.Add(new List<StepPart> { part });
            }
            foreach (var members in order)
                rows.Add(new StepPartGroup { Outcome = outcome, Part = members[0], Members = members, Instances = members.Sum(m => Math.Max(1, m.Instances)) });
        }
        return rows;
    }
}

/// <summary>Turns an analysed flat STEP part into the calculator's <see cref="Part"/>: contours (lines and arcs flattened to a 0.02 mm chord
/// by the worker), size, cut length, pierce count, exact net area, thickness and the source metadata the final check and the nesting read.</summary>
public static class StepPartMapper
{
    /// <summary>The exact segments are kept in SourceMeta (for an arc-aware export later) when they are at most this long as JSON.</summary>
    public const int MaxSegmentsJsonLength = 24000;
    /// <summary>The same tolerance as the final check H4 (part's own thickness against the row), mm.</summary>
    public const double SelectedThicknessToleranceMm = 0.05;

    /// <summary>The calculation part of a flat STEP part. The notes that depend on the CURRENT choice of the calculation page (the selected thickness,
    /// the material entry that prices the row) are not written to the part: they would go stale as soon as the choice changes; the page judges them
    /// every time the row is calculated (<see cref="LiveNotes"/>, <c>CalcRowItem.SetLiveImport</c>).</summary>
    public static Part ToPart(StepPartGroup group, int quantity, StepEngineInfo? engine = null, string? language = null)
    {
        var step = group.Part;
        if (!step.IsFlat) throw new InvalidOperationException("Ainult lamedat detaili saab kalkulatsiooni lisada.");
        var contours = group.File.ContoursOf(step).Where(c => c.Points.Count >= 3).ToList();
        if (contours.Count == 0) throw new InvalidDataException("STEP-detaili geomeetria puudub (töötaja saatis ainult mõõdud).");

        var rings = contours.Select(c => { var ring = c.Points.ToList(); ring.Add(ring[0]); return ring; }).ToList();
        var part = new Part
        {
            Name = group.RowName,
            FilePath = group.FilePath,
            SourceType = "STEP",
            ThicknessMm = OwnThickness(step),
            Quantity = Math.Max(1, quantity),
            Outlines = rings,
            PierceCount = Math.Max(1, step.Stats?.PierceCount ?? contours.Count),
            Contours = contours.Select(c => ContourGeometry.Analyze(c.Points, closed: true, isOuter: c.Outer)).ToList(),
        };
        // Width and height like the DXF and BOX imports: the box of the (flattened) outlines, which the nesting uses.
        double width = step.LengthMm, height = step.WidthMm;
        try
        {
            var shape = NestGeometry.Build(part, 0, true, true);
            width = shape.Width;
            height = shape.Height;
        }
        catch (ArgumentException) { /* a ring without area: the worker's box stays */ }
        part.WidthMm = Math.Round(width, 2);
        part.HeightMm = Math.Round(height, 2);
        double cut = step.Stats?.CutLengthMm ?? contours.Sum(c => ContourGeometry.Length(c.Points, closed: true));
        part.PerimeterMm = Math.Round(cut, 2);
        double area = step.Stats?.AreaNetMm2 > 0 ? step.Stats!.AreaNetMm2 : NestGeometry.NetArea(part);

        var meta = part.SourceMeta;
        meta["MinX"] = 0.0;
        meta["MinY"] = 0.0;
        meta["MaxX"] = part.WidthMm;
        meta["MaxY"] = part.HeightMm;
        meta["AreaMm2"] = Math.Round(area, 2);
        meta["net_area_mm2"] = meta["AreaMm2"];
        meta["ContourCount"] = contours.Count;
        meta["ClosedContourCount"] = contours.Count;
        meta["OpenContourCount"] = 0;
        meta["HasOpenContours"] = false;
        meta["OpenLengthMm"] = 0.0;
        meta["SegmentCount"] = contours.Sum(c => Math.Max(0, c.Points.Count - 1));
        meta["step_source_file"] = group.FileName;
        meta["step_part_index"] = step.Index;
        meta["step_instances"] = group.Instances;
        meta["step_name_source"] = step.NameSource ?? "";
        meta["step_shape_key"] = step.ShapeKey ?? "";
        meta["step_class"] = step.Class;
        meta["step_profile_method"] = step.Stats?.ProfileMethod ?? "";
        meta["step_hole_count"] = step.Stats?.HoleCount ?? contours.Count(c => !c.Outer);
        meta["step_cut_length_mm"] = Math.Round(cut, 2);
        meta["step_flags"] = string.Join(",", step.Flags);
        meta["step_features"] = string.Join(", ", step.Features.GroupBy(f => f.Type).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key + "×" + g.Count().ToString(CultureInfo.InvariantCulture)));
        if (engine != null) meta["step_engine"] = engine.ToString();
        if (group.Names.Count > 1) meta["step_names"] = string.Join("; ", group.Names);
        if (!string.IsNullOrEmpty(step.MirrorOfKey)) meta["step_mirror_of_key"] = step.MirrorOfKey!;
        if (step.IsSurfaceFace) meta["step_surface_face"] = true;
        if (group.File.SegmentsOf(step) is { } segments)
        {
            string json = segments.GetRawText();
            if (json.Length <= MaxSegmentsJsonLength) meta["step_segments"] = json;
            else meta["step_segments_omitted"] = json.Length;
        }
        // The part's own thickness for the final check (H4: source thickness against the row thickness), as BOX parts do.
        if (part.ThicknessMm > 0) meta[FinalCheckInputBuilder.SourceThicknessKey] = part.ThicknessMm;

        var notes = Notes(group, language);
        meta["import_status"] = notes.Any(n => n.Severity >= ImportSeverity.Warning) ? "warning" : "ok";
        meta["import_diagnostics"] = string.Join("\n", notes.OrderByDescending(n => n.Severity).Select(n => n.ToString()));
        return part;
    }

    /// <summary>The part with its findings as the DXF import returns them, so the calculation page adds a STEP part with the same loop
    /// (<c>CalcPage.AddImportedPartsAsync</c>: duplicate merge, final-check source data, Import column). The findings of the moment of import include
    /// the ones that depend on the page's choice (selected thickness, material entry): they decide whether the summary asks the user to look at the
    /// Import column; the column itself follows the choice afterwards.</summary>
    public static DxfParseResult ToParseResult(StepPartGroup group, int quantity, StepEngineInfo? engine = null, string? language = null, double? selectedThicknessMm = null,
        bool entryMissing = false)
        => new()
        {
            Part = ToPart(group, quantity, engine, language),
            Diagnostics = Notes(group, language).Concat(LiveNotes(OwnThickness(group.Part), selectedThicknessMm, entryMissing, language)).ToList(),
        };

    /// <summary>The thickness of the plate as the STEP gives it, to 0.001 mm (0 for a 2D face: the calculation's selected thickness is used then).</summary>
    public static double OwnThickness(StepPart step) => step.IsSurfaceFace || step.ThicknessMm is not double t || !double.IsFinite(t) || t <= 0 ? 0 : Math.Round(t, 3);

    /// <summary>The notes that follow the CURRENT choice of the calculation page, for the thickness the row is calculated with (<paramref name="rowThicknessMm"/>,
    /// 0 for a 2D face, which has none): when a material is chosen but has no entry of that thickness a warning (the row gets no price: the calculation page
    /// never prices a row from the entry of another thickness); otherwise, when the selected thickness differs, an info (the row keeps its own thickness).
    /// <paramref name="entryMissing"/> = a material (group and mark) is chosen and it has no entry of the row's own thickness, <paramref name="selectedThicknessMm"/>
    /// = the thickness chosen on the page (null = none).</summary>
    public static IReadOnlyList<ImportDiagnostic> LiveNotes(double rowThicknessMm, double? selectedThicknessMm, bool entryMissing, string? language)
    {
        var notes = new List<ImportDiagnostic>();
        if (!(rowThicknessMm > 0)) return notes;
        if (entryMissing)
            notes.Add(new(ImportSeverity.Warning, "STEP_NO_ENTRY", StepTexts.Fmt(StepTexts.NoteNoThicknessEntry, language, StepTexts.Number(rowThicknessMm, 3))));
        else if (selectedThicknessMm is > 0 and double selected && Math.Abs(rowThicknessMm - selected) > SelectedThicknessToleranceMm)
            notes.Add(new(ImportSeverity.Info, "STEP_THICKNESS", StepTexts.Fmt(StepTexts.NoteSelectedThickness, language, StepTexts.Number(rowThicknessMm, 3), StepTexts.Number(selected, 3))));
        return notes;
    }

    /// <summary>Findings of a part that do not depend on the page's choice, for the Import column tooltip: what the user should look at before relying on
    /// the row (the notes that do are <see cref="LiveNotes"/>).</summary>
    public static IReadOnlyList<ImportDiagnostic> Notes(StepPartGroup group, string? language)
    {
        var step = group.Part;
        var notes = new List<ImportDiagnostic>
        {
            new(ImportSeverity.Info, "STEP_SOURCE", StepTexts.Fmt(StepTexts.NoteSource, language, group.FileName, group.Instances)),
            new(ImportSeverity.Info, "STEP_NO_MARKING", StepTexts.Fmt(StepTexts.NoteNoMarking, language)),
        };
        if (step.IsSurfaceFace)
            notes.Add(new(ImportSeverity.Warning, "STEP_NO_THICKNESS", StepTexts.Fmt(StepTexts.NoteSurface, language)));
        if (step.Features.Count > 0)
            notes.Add(new(ImportSeverity.Warning, "STEP_FEATURES", StepTexts.Fmt(StepTexts.NoteFeatures, language, StepTexts.FlagsText(step, language))));
        if (!string.IsNullOrEmpty(step.MirrorOfKey))
        {
            string twin = group.File.Parts.FirstOrDefault(p => p.ShapeKey == step.MirrorOfKey)?.Name ?? step.MirrorOfKey!;
            notes.Add(new(ImportSeverity.Info, "STEP_MIRROR", StepTexts.Fmt(StepTexts.NoteMirror, language, twin)));
        }
        if (group.Names.Count > 1)
            notes.Add(new(ImportSeverity.Info, "STEP_MERGED", StepTexts.Fmt(StepTexts.NoteMerged, language, string.Join(", ", group.Names))));
        foreach (string warning in step.Warnings)
            notes.Add(new(ImportSeverity.Warning, "STEP_WARNING", StepTexts.WorkerWarning(warning, language)));
        return notes;
    }
}
