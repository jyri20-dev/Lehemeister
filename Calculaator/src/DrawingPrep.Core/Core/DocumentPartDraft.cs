using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Core.Models;

public enum DocumentRingRole { Outer, Hole, Unresolved, Exclude }

public sealed record DocumentRing
{
    public string Id { get; init; } = "";
    public ImmutableArray<Point2D> Points { get; init; } = [];
    public bool Closed { get; init; }
    public DocumentRingRole Role { get; init; } = DocumentRingRole.Unresolved;
    public DocumentOrigin Origin { get; init; }
    public ImmutableArray<string> Reasons { get; init; } = [];

    /// <summary>Copies caller-owned collections into an immutable snapshot.</summary>
    public static DocumentRing Create(string id, IEnumerable<Point2D> points, bool closed, DocumentRingRole role,
        DocumentOrigin origin, IEnumerable<string>? reasons = null)
        => new() { Id = id, Points = points.ToImmutableArray(), Closed = closed, Role = role, Origin = origin, Reasons = reasons?.ToImmutableArray() ?? [] };
}

public sealed record DocumentPartMetadata(string Name, double? ThicknessMm, int? Quantity, string? Material);
public sealed record DocumentEvidenceSelection(string EvidenceId, bool Included, string? OperatorReason);
public sealed record DocumentConfirmation(string PartId, long Revision, string StateFingerprint);

public sealed record DocumentCalibration
{
    public DocumentScaleDecision Decision { get; init; } = new();
    public bool OperatorConfirmed { get; init; }
    public string EvidenceFingerprint { get; init; } = "";
    public Point2D? ManualStart { get; init; }
    public Point2D? ManualEnd { get; init; }
    public double? ManualLengthMm { get; init; }
    public string? RasterPlacementId { get; init; }

    public bool IsCurrent(DocumentPartDraft draft)
        => EvidenceFingerprint == DocumentStateFingerprint.ComputeCalibrationInputs(draft)
        && Decision.StateFingerprint == EvidenceFingerprint;
}

public sealed record DocumentFieldEvidence
{
    public ImmutableArray<string> SourceIds { get; init; } = [];
    public ImmutableArray<string> Reasons { get; init; } = [];
}

public sealed record DocumentMetadataSuggestions
{
    public DocumentPartMetadata Values { get; init; } = new("", null, null, null);
    public DocumentFieldEvidence NameEvidence { get; init; } = new();
    public DocumentFieldEvidence ThicknessEvidence { get; init; } = new();
    public DocumentFieldEvidence QuantityEvidence { get; init; } = new();
    public DocumentFieldEvidence MaterialEvidence { get; init; } = new();
}

public sealed record DocumentPartDraft
{
    public string Id { get; init; } = "";
    public string PageId { get; init; } = "";
    public string ViewId { get; init; } = "";
    public string SourceId { get; init; } = "";
    public string AnalysisRequestId { get; init; } = "";
    public long? AnalysisRevision { get; init; }
    public string SourceSha256 { get; init; } = "";
    /// <summary>Fingerprint of the immutable page evidence snapshot used by this draft.</summary>
    public string SourceStateFingerprint { get; init; } = "";
    public DocumentSourceUnit SourceUnit { get; init; } = DocumentSourceUnit.ImagePixel;
    public ImmutableArray<DocumentRasterPlacement> RasterPlacements { get; init; } = [];
    /// <summary>Page images the operator left out of this part (logo, stamp, photo). They are not contour or calibration sources.</summary>
    public ImmutableArray<string> ExcludedRasterPlacementIds { get; init; } = [];
    public Point2D? SeedPoint { get; init; }
    public bool MillimetresConfirmed { get; init; }
    public DocumentRect WorkArea { get; init; }
    public bool WorkAreaEstablished { get; init; }
    /// <summary>Operator-selected view ownership snapshot; participates in proof and approval invalidation.</summary>
    public ImmutableArray<DocumentViewProposal> EstablishedViews { get; init; } = [];
    public DocumentRing? Outer { get; init; }
    public ImmutableArray<DocumentRing> HoleCandidates { get; init; } = [];
    public long Revision { get; init; }
    public ImmutableArray<DocumentViewConstraint> Constraints { get; init; } = [];
    public ImmutableArray<DocumentContourProposal> Proposals { get; init; } = [];
    public string? SelectedProposalId { get; init; }
    public ImmutableArray<DocumentDimensionEvidence> DimensionEvidence { get; init; } = [];
    public ImmutableArray<DocumentEvidenceSelection> EvidenceSelections { get; init; } = [];
    public DocumentCalibration? Calibration { get; init; }
    public DocumentPartMetadata Metadata { get; init; } = new("", null, null, null);
    public DocumentMetadataSuggestions MetadataSuggestions { get; init; } = new();
    public DocumentConfirmation? Confirmation { get; init; }

    [JsonIgnore] public bool HasValidConfirmation => Confirmation is { } c && c.PartId == Id
        && c.Revision == Revision && c.StateFingerprint == DocumentStateFingerprint.Compute(this);
}

/// <summary>SHA-256 of canonical UTF-8 JSON; array order is significant. Never includes final confirmation.</summary>
public static class DocumentStateFingerprint
{
    public static string Compute(DocumentPartDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return Hash(draft with { Confirmation = null });
    }

    /// <summary>Calibration inputs exclude calibration itself and editor revision so attaching a decision never invalidates itself.</summary>
    public static string ComputeCalibrationInputs(DocumentPartDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return Hash(draft with { Confirmation = null, Calibration = null, Revision = 0 });
    }

    /// <summary>Relevant association inputs, independent of storing evidence and later editor revisions.
    /// Callers must reassociate after these inputs change, never restamp retained evidence.</summary>
    public static string ComputeAssociationInputs(DocumentPartDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return Hash(new
        {
            AssociationVersion = 1,
            draft.Id, draft.PageId, draft.ViewId, draft.SourceId, draft.SourceSha256,
            draft.SourceStateFingerprint, draft.SourceUnit, draft.RasterPlacements,
            draft.AnalysisRequestId, draft.AnalysisRevision, draft.WorkArea, draft.WorkAreaEstablished, draft.EstablishedViews,
            draft.Outer, draft.HoleCandidates, draft.SelectedProposalId, draft.MillimetresConfirmed
        });
    }

    public static string ComputePage(DocumentPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return Hash(page);
    }

    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, DocumentJson.Options))).ToLowerInvariant();
}
