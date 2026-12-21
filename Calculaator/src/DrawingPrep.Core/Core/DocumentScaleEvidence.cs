using System.Collections.Immutable;

namespace FinestSteelCalculator.Core.Models;

public enum DocumentViewConstraint { Perspective, NonUniformScale, BrokenView, MissingGeometry }
public enum DocumentScaleStatus { NeedsManual, Suggested, Blocked }
public enum DocumentDimensionKind { Linear, Diameter, Radius, Angular, Unknown }
public enum DocumentDimensionAxis { X, Y, Aligned, Unknown }

public sealed record DocumentScalePolicy
{
    public static DocumentScalePolicy V1 { get; } = new();
    public double MinRasterSpanPx { get; } = 100;
    public double MaxEndpointUncertaintyPx { get; } = 1.0;
    public double MaxRelativeHalfWidth { get; } = 0.01;
    public double MaxNominalScaleSpread { get; } = 0.01;
    public double MaxAxisScaleDifference { get; } = 0.01;
    public double MatrixSingularityThreshold { get; } = 1e-12;
}

public sealed record DocumentDimensionEvidence
{
    public string Id { get; init; } = "";
    public string PartId { get; init; } = "";
    public string ViewId { get; init; } = "";
    /// <summary>Association-time contour/source/analysis snapshot; only reassociation renews this proof.</summary>
    public string AssociationFingerprint { get; init; } = "";
    public string OriginalText { get; init; } = "";
    public DocumentOrigin Origin { get; init; }
    public double? Confidence { get; init; }
    public DocumentTextVerification? Verification { get; init; }
    public bool HasExplicitMillimetreUnit { get; init; }
    public DocumentRect TextBounds { get; init; }
    public double ValueMm { get; init; }
    public double ResolutionMm { get; init; }
    public DocumentDimensionKind Kind { get; init; } = DocumentDimensionKind.Unknown;
    public ImmutableArray<string> TextSpanIds { get; init; } = [];
    public ImmutableArray<string> DimensionPrimitiveIds { get; init; } = [];
    public ImmutableArray<string> ExtensionPrimitiveIds { get; init; } = [];
    public ImmutableArray<string> ArrowTipPrimitiveIds { get; init; } = [];
    public Point2D? StartAnchor { get; init; }
    public Point2D? EndAnchor { get; init; }
    public DocumentDimensionAxis Axis { get; init; } = DocumentDimensionAxis.Unknown;
    public string? RasterPlacementId { get; init; }
    public double? StartUncertaintyPx { get; init; }
    public double? EndUncertaintyPx { get; init; }
    public ImmutableArray<string> RejectionReasons { get; init; } = [];
}

public sealed record DocumentScaleDecision
{
    public long Revision { get; init; }
    public DocumentScaleStatus Status { get; init; } = DocumentScaleStatus.NeedsManual;
    public double? MmPerSourceUnit { get; init; }
    public double? MinScale { get; init; }
    public double? MaxScale { get; init; }
    public ImmutableArray<string> EvidenceIds { get; init; } = [];
    public ImmutableArray<string> Reasons { get; init; } = [];
    public string StateFingerprint { get; init; } = "";
    public Point2D? ManualStart { get; init; }
    public Point2D? ManualEnd { get; init; }
    public double? ManualLengthMm { get; init; }
    public string? RasterPlacementId { get; init; }
}
