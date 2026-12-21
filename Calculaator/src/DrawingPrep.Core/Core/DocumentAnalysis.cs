using System.Collections.Immutable;

namespace FinestSteelCalculator.Core.Models;

public enum DocumentAnalysisMode { Trace, Manual }
public enum DocumentThresholdMode { Auto, Manual }

public sealed record DocumentAnalysisRequest
{
    public string RequestId { get; init; } = "";
    public string SourceId { get; init; } = "";
    public string PartId { get; init; } = "";
    public long Revision { get; init; }
    public string InputPath { get; init; } = "";
    public int PageNumber { get; init; } = 1;
    public string SourceSha256 { get; init; } = "";
    public DocumentRect WorkArea { get; init; }
    public Point2D? SeedPoint { get; init; }
    public DocumentAnalysisMode Mode { get; init; } = DocumentAnalysisMode.Trace;
    public DocumentThresholdMode ThresholdMode { get; init; } = DocumentThresholdMode.Auto;
    public int? Threshold { get; init; }
    public double SimplificationSourceUnits { get; init; }
}

public sealed record DocumentAnalysisTile
{
    public string RequestId { get; init; } = "";
    public string SourceId { get; init; } = "";
    public string PartId { get; init; } = "";
    public long Revision { get; init; }
    public string SourceSha256 { get; init; } = "";
    public string ImagePath { get; init; } = "";
    public int NativeWidth { get; init; }
    public int NativeHeight { get; init; }
    public Affine2D TileToSource { get; init; } = Affine2D.Identity;
    public Affine2D SourceToTile { get; init; } = Affine2D.Identity;
}

public sealed record DocumentContourProposal
{
    public string Id { get; init; } = "";
    public int? ThresholdUsed { get; init; }
    public ImmutableArray<DocumentRing> Rings { get; init; } = [];
    public ImmutableArray<string> Reasons { get; init; } = [];
}

public sealed record DocumentAnalysisResult
{
    public string RequestId { get; init; } = "";
    public string SourceId { get; init; } = "";
    public string PartId { get; init; } = "";
    public long Revision { get; init; }
    public string SourceSha256 { get; init; } = "";
    public ImmutableArray<DocumentContourProposal> ContourProposals { get; init; } = [];
    public ImmutableArray<DocumentTextSpan> TextSpans { get; init; } = [];
    public ImmutableArray<DocumentReferencePrimitive> ReferencePrimitives { get; init; } = [];
    public DocumentAnalysisTile? Tile { get; init; }
    public ImmutableArray<string> Issues { get; init; } = [];
    public DocumentOrigin ApproximationOrigin { get; init; } = DocumentOrigin.RasterTrace;
}

public sealed record DocumentOcrResult
{
    public string RequestId { get; init; } = "";
    public string SourceId { get; init; } = "";
    public string PartId { get; init; } = "";
    public long Revision { get; init; }
    public string SourceSha256 { get; init; } = "";
    public bool Available { get; init; }
    public ImmutableArray<DocumentTextSpan> TextSpans { get; init; } = [];
    public ImmutableArray<string> Reasons { get; init; } = [];
}
