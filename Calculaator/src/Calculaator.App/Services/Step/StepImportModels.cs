using System.Text.Json;
using System.Text.Json.Serialization;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Part classes of the STEP worker (tools\step_import, schema 1).</summary>
public static class StepPartClasses
{
    public const string Flat = "flat", Bent = "bent", NotSheet = "not_sheet", Error = "error";
    /// <summary>A planar face without volume (surface model): the profile is known, the thickness is not.</summary>
    public const string SurfaceFace = "surface_face";
}

public sealed class StepHeaderInfo
{
    public string? FileName { get; set; }
    public string? OriginatingSystem { get; set; }
    public string? Schema { get; set; }
}

public sealed class StepAssemblyInfo
{
    public int Nodes { get; set; }
    public int MaxDepth { get; set; }
}

/// <summary>Numbers of a flat part's laser profile (exact: areas from the arcs, not from the flattened ring).</summary>
public sealed class StepStats
{
    public double AreaOuterMm2 { get; set; }
    public double AreaNetMm2 { get; set; }
    public double OuterPerimeterMm { get; set; }
    public int HoleCount { get; set; }
    public int LoopCount { get; set; }
    public int PierceCount { get; set; }
    public double CutLengthMm { get; set; }
    public string? ProfileMethod { get; set; }
    public double? VolFill { get; set; }
}

/// <summary>A partial-depth feature (countersink, chamfer, pocket, engraving ...): never cut through, so a suggestion only.</summary>
public sealed class StepFeature
{
    public string Type { get; set; } = "";
    public string? Side { get; set; }
    public double DepthMm { get; set; }
    public int Faces { get; set; }
    public double AreaMm2 { get; set; }
    public double? MaxRadiusMm { get; set; }
    public double OutlineLenTopMm { get; set; }
    public double OutlineLenBottomMm { get; set; }
}

public sealed class StepBend
{
    public double RIn { get; set; }
    public double ROut { get; set; }
    public double AngleDeg { get; set; }
}

public sealed class StepContour
{
    public int Id { get; set; }
    public int Parent { get; set; } = -1;
    public double Area { get; set; }
    public bool Outer { get; set; }
    public bool Selected { get; set; } = true;
    public List<Point2D> Points { get; set; } = new();
}

/// <summary>One distinct part of a STEP file (the instances of an assembly are counted in <see cref="Instances"/>).</summary>
public sealed class StepPart
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public string? NameSource { get; set; }
    public int Instances { get; set; } = 1;
    public string Class { get; set; } = StepPartClasses.NotSheet;
    public string? Subtype { get; set; }
    public string? Reason { get; set; }
    public double? ThicknessMm { get; set; }
    public double?[]? BboxMm { get; set; }
    public List<string> Flags { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public string? ShapeKey { get; set; }
    /// <summary>The shape key of the part this one is the mirror image of (a left / right pair): they are never merged.</summary>
    public string? MirrorOfKey { get; set; }
    /// <summary>Index of the part of the same file whose contours this one shares (identical plate: the geometry is sent once).</summary>
    public int? SameGeometryAs { get; set; }
    public StepStats? Stats { get; set; }
    public List<StepFeature> Features { get; set; } = new();
    public List<StepContour> Contours { get; set; } = new();
    /// <summary>Exact segments (lines, arcs, circles, polylines) per loop, as the worker wrote them.</summary>
    public JsonElement? Segments { get; set; }
    public int? BendCount { get; set; }
    public List<StepBend>? Bends { get; set; }
    public double? BlankAreaEstMm2 { get; set; }
    public bool Elongated { get; set; }
    public double?[]? ExtentsMm { get; set; }
    public bool SharpBendCandidate { get; set; }
    /// <summary>What the flat test of the worker rejected the part on (English technical text of the worker, entries separated by "; "): the reason
    /// a part that is no plate is shown with ("volume outside slab 0.100" = 10 % of the volume lies outside the plate). Null for plates.</summary>
    public string? FlatReject { get; set; }
    /// <summary>Share of the surface of a not-sheet part that lies in plane pairs of the sheet thickness (0..1), null when no thickness was found.</summary>
    public double? PairedAreaFrac { get; set; }
    /// <summary>The constant thickness the worker found on a not-sheet part (sharp fold / rolled section), null when none.</summary>
    public double? SheetThicknessMm { get; set; }
    /// <summary>How far the rest of the body stands out of the nearest plate candidate (mm; a rim, an edge strip or a flange), null when nothing does.
    /// A sharp bend is named only when this is at least the sheet thickness: a lower strip on a plate is a rim, not a fold.</summary>
    public double? ProtrusionMm { get; set; }

    [JsonIgnore] public bool IsFlat => Class == StepPartClasses.Flat;
    [JsonIgnore] public bool IsSurfaceFace => IsFlat && Subtype == StepPartClasses.SurfaceFace;
    /// <summary>Length and width of the profile box (mm), 0 when unknown.</summary>
    [JsonIgnore] public double LengthMm => BboxMm is { Length: >= 1 } b ? b[0] ?? 0 : 0;
    [JsonIgnore] public double WidthMm => BboxMm is { Length: >= 2 } b ? b[1] ?? 0 : 0;
}

/// <summary>The worker's result for one input file (one line of results.jsonl).</summary>
public sealed class StepFileResult
{
    public string Id { get; set; } = "";
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public double ReadS { get; set; }
    public double TotalS { get; set; }
    public int Occurrences { get; set; }
    public int Prototypes { get; set; }
    public StepAssemblyInfo Assembly { get; set; } = new();
    public StepHeaderInfo Header { get; set; } = new();
    public List<StepPart> Parts { get; set; } = new();

    /// <summary>The geometry of a part: its own contours, or those of the part it shares them with.</summary>
    public IReadOnlyList<StepContour> ContoursOf(StepPart part)
    {
        if (part.Contours.Count > 0 || part.SameGeometryAs is not int index) return part.Contours;
        var source = Parts.FirstOrDefault(p => p.Index == index);
        return source?.Contours ?? part.Contours;
    }

    public JsonElement? SegmentsOf(StepPart part)
    {
        if (part.Segments != null || part.SameGeometryAs is not int index) return part.Segments;
        return Parts.FirstOrDefault(p => p.Index == index)?.Segments;
    }
}

public sealed class StepEngineInfo
{
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? Ocp { get; set; }
    public string? Python { get; set; }
    public string? Numpy { get; set; }
    public override string ToString() => $"{Name} {Version} / OCP {Ocp} / Python {Python}";
}

/// <summary>response.json of the worker: a summary (the files themselves are in results.jsonl) or a global error.</summary>
public sealed class StepWorkerResponse
{
    public int Schema { get; set; }
    public StepEngineInfo? Engine { get; set; }
    public double ElapsedS { get; set; }
    public int Done { get; set; }
    public int Total { get; set; }
    public bool Cancelled { get; set; }
    public string? Error { get; set; }
    public string? Code { get; set; }
}

public sealed class StepWorkerProgress
{
    public int Done { get; set; }
    public int Total { get; set; }
    public string? Current { get; set; }
    public double Started { get; set; }
}

public static class StepJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
}
