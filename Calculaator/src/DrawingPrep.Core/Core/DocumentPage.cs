using System.Collections.Immutable;

namespace FinestSteelCalculator.Core.Models;

public enum DocumentOrigin { Manual, PdfText, PdfVector, RasterTrace, Ocr }
public enum DocumentReferenceKind { Stroke, ArrowTip, Extension }

public sealed record DocumentPage
{
    public string Id { get; init; } = "";
    public string SourceId { get; init; } = "";
    public string SourceSha256 { get; init; } = "";
    public int PageNumber { get; init; } = 1;
    public int PageCount { get; init; } = 1;
    public DocumentRect Bounds { get; init; }
    public DocumentSourceUnit SourceUnit { get; init; }
    public string? PreviewPath { get; init; }
    public Affine2D PreviewToSource { get; init; } = Affine2D.Identity;
    public ImmutableArray<DocumentRasterPlacement> RasterPlacements { get; init; } = [];
    public ImmutableArray<DocumentTextSpan> TextSpans { get; init; } = [];
    public ImmutableArray<DocumentReferencePrimitive> ReferencePrimitives { get; init; } = [];
    public ImmutableArray<DocumentViewProposal> ViewProposals { get; init; } = [];
    public ImmutableArray<string> Issues { get; init; } = [];
}

public sealed record DocumentRasterPlacement
{
    public string Id { get; init; } = "";
    public string? ImagePath { get; init; }
    public int NativeWidth { get; init; }
    public int NativeHeight { get; init; }
    public Affine2D NativeToSource { get; init; } = Affine2D.Identity;
    public ImmutableArray<Point2D> ClipPolygon { get; init; } = [];
}

public sealed record DocumentTextSpan
{
    public string Id { get; init; } = "";
    public string OriginalText { get; init; } = "";
    public ImmutableArray<Point2D> Quad { get; init; } = [];
    public DocumentOrigin Origin { get; init; }
    public double? Confidence { get; init; }
    public DocumentTextVerification? Verification { get; init; }
}

public sealed record DocumentTextVerification
{
    public bool Available { get; init; }
    public ImmutableArray<string> Reasons { get; init; } = [];
    public string RequestId { get; init; } = "";
    public string SourceId { get; init; } = "";
    public string PartId { get; init; } = "";
    public long Revision { get; init; }
    public string SourceSha256 { get; init; } = "";
    public string Text { get; init; } = "";
    public double? Confidence { get; init; }
    public string? RasterPlacementId { get; init; }
    public ImmutableArray<Point2D> Quad { get; init; } = [];
    public Affine2D VerificationToSource { get; init; } = Affine2D.Identity;
}

public sealed record DocumentReferencePrimitive
{
    public string Id { get; init; } = "";
    public DocumentReferenceKind Kind { get; init; }
    public ImmutableArray<Point2D> Points { get; init; } = [];
    public DocumentOrigin Origin { get; init; }
    public double? StartUncertaintyPx { get; init; }
    public double? EndUncertaintyPx { get; init; }
    public string? RasterPlacementId { get; init; }
    public bool VisibilityVerified { get; init; }
}

public sealed record DocumentViewProposal
{
    public string Id { get; init; } = "";
    public DocumentRect WorkArea { get; init; }
    public ImmutableArray<string> Reasons { get; init; } = [];
    /// <summary>Worker ink components are suggestions, never established view ownership.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEstablished => !Reasons.Contains("PREVIEW_COMPONENT_ONLY") && !Reasons.Contains("OPERATOR_WORK_AREA_REQUIRED");
}
