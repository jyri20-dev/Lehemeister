namespace FinestSteelCalculator.Core.Models;

/// <summary>DXF import result: the part (true geometry in mm, or a conservative box when the outline
/// is not closed), every finding, and the units decision the user must confirm when $INSUNITS is not mm.</summary>
public class DxfParseResult
{
    public Part Part { get; set; } = new();
    /// <summary>Actual closed rings for the drawing cleaner, including when stray open geometry blocks normal import.</summary>
    public List<List<Point2D>> ClosedContourCandidates { get; set; } = new();
    public List<ImportDiagnostic> Diagnostics { get; set; } = new();
    /// <summary>Null for sources without a units question (BOX).</summary>
    public DxfUnitsDecision? Units { get; set; }

    public bool NeedsAttention => Diagnostics.Any(d => d.Severity >= ImportSeverity.Warning);
    public bool IsBlocked => Diagnostics.Any(d => d.Severity == ImportSeverity.Blocking);
}

/// <summary>Units are never applied silently. The importer reads drawing units as millimetres until the
/// caller passes a confirmed scale; $INSUNITS other than mm (or missing) needs that confirmation.</summary>
public sealed class DxfUnitsDecision
{
    /// <summary>Plausible laser part size (largest side), used only to preselect a choice in the dialog.</summary>
    public const double MinPlausibleMm = 5, MaxPlausibleMm = 12000;
    public const int Millimetres = 4, Inches = 1;

    /// <summary>$INSUNITS from the header; 0 when missing or unitless.</summary>
    public int InsUnits { get; init; }
    public string DeclaredUnit { get; init; } = "";
    /// <summary>The non-millimetre reading offered to the user: the declared unit, or inches for unitless files.</summary>
    public string AlternativeUnit { get; init; } = "";
    public double AlternativeScaleToMm { get; init; } = 1;
    /// <summary>Part extents in drawing units.</summary>
    public double RawWidth { get; init; }
    public double RawHeight { get; init; }
    public double SuggestedScaleToMm { get; init; } = 1;
    public double AppliedScaleToMm { get; init; } = 1;
    /// <summary>True when the caller passed an explicit scale (the user chose it).</summary>
    public bool Confirmed { get; init; }

    public bool NeedsConfirmation => InsUnits != Millimetres;

    /// <summary>The declared unit in English (2.7.28: the DWG cleaner shows its findings in the language of the interface); <see cref="DeclaredUnit"/> stays Estonian.</summary>
    public string DeclaredUnitEn => UnitNameEn(DeclaredUnit);
    /// <summary>The alternative unit in English.</summary>
    public string AlternativeUnitEn => UnitNameEn(AlternativeUnit);

    /// <summary>English name of an Estonian unit name of <see cref="UnitInfo"/> (<c>"ühikuta"</c> and <c>"tundmatu (n)"</c> too); other names (mm, cm, m, dm, ...) are the same in both languages.</summary>
    public static string UnitNameEn(string name) => name switch
    {
        "tollid" => "inches",
        "jalad" => "feet",
        "miilid" => "miles",
        "mikrotollid" => "microinches",
        "milsid" => "mils",
        "jardid" => "yards",
        "ångströmid" => "angstroms",
        "nanomeetrid" => "nanometres",
        "mikromeetrid" => "micrometres",
        "USA jalad" => "US survey feet",
        "ühikuta" => "unitless",
        _ => name.StartsWith("tundmatu (", StringComparison.Ordinal) ? "unknown (" + name["tundmatu (".Length..] : name
    };

    public string SizeText(double scaleToMm) =>
        FormattableString.Invariant($"{RawWidth * scaleToMm:0.##} × {RawHeight * scaleToMm:0.##} mm");

    public static (string Name, double ToMm)? UnitInfo(int insUnits) => insUnits switch
    {
        1 => ("tollid", 25.4),
        2 => ("jalad", 304.8),
        3 => ("miilid", 1_609_344.0),
        4 => ("mm", 1.0),
        5 => ("cm", 10.0),
        6 => ("m", 1000.0),
        7 => ("km", 1_000_000.0),
        8 => ("mikrotollid", 2.54e-5),
        9 => ("milsid", 0.0254),
        10 => ("jardid", 914.4),
        11 => ("ångströmid", 1e-7),
        12 => ("nanomeetrid", 1e-6),
        13 => ("mikromeetrid", 1e-3),
        14 => ("dm", 100.0),
        15 => ("dam", 10_000.0),
        16 => ("hm", 100_000.0),
        21 => ("USA jalad", 1200.0 / 3937.0 * 1000.0),
        _ => null
    };

    public static DxfUnitsDecision Create(int insUnits, double rawWidth, double rawHeight, double? confirmedScaleToMm)
    {
        var info = UnitInfo(insUnits);
        string declared = insUnits == 0 ? "ühikuta" : info?.Name ?? $"tundmatu ({insUnits})";
        // Unitless or unknown: the only common alternative to mm is inches.
        var alternative = insUnits != 0 && info != null ? info.Value : ("tollid", 25.4);
        double rawMax = Math.Max(rawWidth, rawHeight);
        double suggested = 1;
        if (insUnits != 0 && insUnits != Millimetres && info != null)
        {
            // Client files often declare inches on mm geometry, so mm stays the default unless it is
            // implausible and the declared unit is not.
            if (!Plausible(rawMax) && Plausible(rawMax * alternative.Item2)) suggested = alternative.Item2;
        }
        return new DxfUnitsDecision
        {
            InsUnits = insUnits, DeclaredUnit = declared,
            AlternativeUnit = alternative.Item1, AlternativeScaleToMm = alternative.Item2,
            RawWidth = rawWidth, RawHeight = rawHeight,
            SuggestedScaleToMm = suggested,
            AppliedScaleToMm = confirmedScaleToMm ?? 1,
            Confirmed = confirmedScaleToMm.HasValue,
        };
    }

    public static bool Plausible(double sizeMm) => sizeMm >= MinPlausibleMm && sizeMm <= MaxPlausibleMm;
}
