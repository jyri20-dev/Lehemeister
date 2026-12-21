using System.Collections.Immutable;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

public abstract record DocumentEdit
{
    public sealed record SetWorkArea(DocumentRect Area) : DocumentEdit;
    public sealed record SetSeed(Point2D Point) : DocumentEdit;
    public sealed record SelectProposal(string ProposalId) : DocumentEdit;
    public sealed record AddRing(DocumentRing Ring) : DocumentEdit;
    public sealed record CloseRing(string RingId) : DocumentEdit;
    public sealed record SetRole(string RingId, DocumentRingRole Role) : DocumentEdit;
    public sealed record AddVertex(string RingId, int Index, Point2D Point) : DocumentEdit;
    public sealed record MoveVertex(string RingId, int Index, Point2D Point) : DocumentEdit;
    public sealed record DeleteVertex(string RingId, int Index) : DocumentEdit;
    public sealed record DeleteRing(string RingId) : DocumentEdit;
    public sealed record ExcludeEvidence(string EvidenceId, string Reason) : DocumentEdit;
    /// <summary>Jüri 14: operaator jätab lehel oleva pildi (logo, tempel, foto) detailist välja või võtab tagasi.</summary>
    public sealed record SetImageExcluded(string PlacementId, bool Excluded) : DocumentEdit;
}

/// <summary>UI-thread-owned editor. Async workers must dispatch results back to their owning UI thread.</summary>
public sealed class DocumentReviewSession
{
    readonly Dictionary<string, DocumentPartDraft> drafts = new(StringComparer.Ordinal);
    readonly Dictionary<string, DocumentEditHistory> histories = new(StringComparer.Ordinal);
    readonly Dictionary<string, DocumentAnalysisResult?> analyses = new(StringComparer.Ordinal);
    readonly Dictionary<string, DocumentAnalysisRequest> pending = new(StringComparer.Ordinal);
    readonly DocumentScaleService scale = new();
    public DocumentReviewSession(DocumentPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrWhiteSpace(page.Id) || string.IsNullOrWhiteSpace(page.SourceId) || string.IsNullOrWhiteSpace(page.SourceSha256))
            throw new ArgumentException("Page and source identity are required.", nameof(page));
        Page = page;
        _ = DocumentStateFingerprint.ComputePage(page);
    }
    public DocumentPage Page { get; }
    public IReadOnlyList<DocumentPartDraft> Drafts => drafts.Values.ToImmutableArray();
    public string? ActiveDraftId { get; private set; }
    public long Revision { get; private set; }
    public event EventHandler? Changed;
    public DocumentPartDraft GetDraft(string partId) => drafts.TryGetValue(partId, out var value) ? value : throw new ArgumentException("Unknown document part.", nameof(partId));
    public DocumentAnalysisResult? GetAnalysis(string partId) { _ = GetDraft(partId); return analyses[partId]; }
    public bool CanUndo(string partId) => histories[GetDraft(partId).Id].CanUndo;
    public bool CanRedo(string partId) => histories[GetDraft(partId).Id].CanRedo;
    public void AddDraft(DocumentPartDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (string.IsNullOrWhiteSpace(draft.Id) || string.IsNullOrWhiteSpace(draft.ViewId) || drafts.ContainsKey(draft.Id))
            throw new ArgumentException("Each part needs a unique ID and a view ID.", nameof(draft));
        if ((!string.IsNullOrEmpty(draft.PageId) && draft.PageId != Page.Id) ||
            (!string.IsNullOrEmpty(draft.SourceSha256) && draft.SourceSha256 != Page.SourceSha256) ||
            (!string.IsNullOrEmpty(draft.SourceId) && draft.SourceId != Page.SourceId)) throw new ArgumentException("Draft belongs to a different source page.", nameof(draft));
        ValidateArea(draft.WorkArea);
        var added = draft with { PageId = Page.Id, SourceId = Page.SourceId, SourceSha256 = Page.SourceSha256,
            SourceStateFingerprint = DocumentStateFingerprint.ComputePage(Page), SourceUnit = Page.SourceUnit,
            RasterPlacements = PartImages(draft.WorkArea, draft.ExcludedRasterPlacementIds), Revision = 0, Calibration = null, Confirmation = null,
            Outer = draft.Outer is {} outer ? NormalizeRing(outer) : null,
            HoleCandidates = draft.HoleCandidates.Select(NormalizeRing).ToImmutableArray(),
            EstablishedViews = EstablishedViews().Where(v => Overlaps(v.WorkArea,draft.WorkArea)).ToImmutableArray() };
        _ = DocumentStateFingerprint.Compute(added);
        drafts.Add(added.Id, added); histories.Add(added.Id, new()); analyses.Add(added.Id, null);
        ActiveDraftId ??= added.Id; SynchronizeViews(added.Id); Notify();
    }
    public void SelectDraft(string partId)
    {
        _ = GetDraft(partId);
        if (ActiveDraftId == partId) return;
        ActiveDraftId = partId; Changed?.Invoke(this, EventArgs.Empty);
    }
    public void RegisterAnalysisRequest(DocumentAnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var draft = GetDraft(request.PartId);
        if (string.IsNullOrWhiteSpace(request.RequestId) || request.SourceId != Page.SourceId || request.SourceSha256 != Page.SourceSha256 ||
            request.PageNumber != Page.PageNumber || request.Revision != draft.Revision || request.WorkArea != draft.WorkArea || request.SeedPoint != draft.SeedPoint)
            throw new ArgumentException("Analysis request must match the current part, source page, work area and revision.", nameof(request));
        pending[draft.Id] = request;
    }
    public bool ApplyAnalysis(string partId, long expectedRevision, DocumentAnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!drafts.TryGetValue(partId, out var draft) || !pending.TryGetValue(partId, out var request) ||
            draft.PageId != Page.Id || draft.Revision != expectedRevision || result.Revision != expectedRevision || request.Revision != expectedRevision ||
            result.PartId != partId || result.SourceId != Page.SourceId || result.SourceSha256 != Page.SourceSha256 || result.RequestId != request.RequestId) return false;
        if (result.Tile is { } tile && (tile.RequestId != result.RequestId || tile.SourceId != result.SourceId || tile.PartId != partId ||
            tile.Revision != expectedRevision || tile.SourceSha256 != Page.SourceSha256)) return false;
        var next = draft with { SourceId = result.SourceId, AnalysisRequestId = result.RequestId, AnalysisRevision = result.Revision,
            Proposals = result.ContourProposals, SelectedProposalId = null, DimensionEvidence = [], EvidenceSelections = [], MetadataSuggestions = new() };
        Commit(next, analysis: result, replaceAnalysis: true);
        return true;
    }
    public void ApplyEdit(string partId, DocumentEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var draft = GetDraft(partId);
        var next = edit switch
        {
            DocumentEdit.SetWorkArea e => ChangeArea(draft, e.Area),
            DocumentEdit.SetSeed e => ChangeSeed(draft, e.Point),
            DocumentEdit.SelectProposal e => SelectProposal(draft, e.ProposalId),
            DocumentEdit.AddRing e => AddRing(draft, e.Ring),
            DocumentEdit.CloseRing e => ChangeRing(draft, e.RingId, r => r.Points.Distinct().Count() >= 3 ? r with { Closed = true } : throw new InvalidOperationException("A closed ring needs at least three distinct vertices.")),
            DocumentEdit.SetRole e => SetRole(draft, e.RingId, e.Role),
            DocumentEdit.AddVertex e => ChangeRing(draft, e.RingId, r => r with { Points = r.Points.Insert(e.Index, ValidPoint(e.Point)) }),
            DocumentEdit.MoveVertex e => ChangeRing(draft, e.RingId, r => r with { Points = r.Points.SetItem(e.Index, ValidPoint(e.Point)) }),
            DocumentEdit.DeleteVertex e => ChangeRing(draft, e.RingId, r => r with { Points = r.Points.RemoveAt(e.Index), Closed = r.Closed && r.Points.Length > 3 }),
            DocumentEdit.DeleteRing e => RemoveRing(draft, e.RingId),
            DocumentEdit.ExcludeEvidence e => Exclude(draft, e),
            DocumentEdit.SetImageExcluded e => SetImageExcluded(draft, e),
            _ => throw new ArgumentException("Unsupported document edit.", nameof(edit))
        };
        Commit(next);
    }
    public void SetMetadata(string partId, DocumentPartMetadata metadata)
    { ArgumentNullException.ThrowIfNull(metadata); Commit(GetDraft(partId) with { Metadata = metadata }); }
    public void SetMetadataSuggestions(string partId, DocumentMetadataSuggestions suggestions)
    { ArgumentNullException.ThrowIfNull(suggestions); Commit(GetDraft(partId) with { MetadataSuggestions = suggestions }); }
    public void SetEvidence(string partId, IEnumerable<DocumentDimensionEvidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var list = evidence.ToImmutableArray(); var draft = GetDraft(partId);
        if (list.Any(e => e is null || string.IsNullOrWhiteSpace(e.Id) || e.PartId != partId || e.ViewId != draft.ViewId) || list.Select(e => e.Id).Distinct().Count() != list.Length)
            throw new ArgumentException("Evidence must have unique IDs and belong to this part and view.", nameof(evidence));
        Commit(draft with { DimensionEvidence = list, EvidenceSelections = draft.EvidenceSelections.Where(s => list.Any(e => e.Id == s.EvidenceId)).ToImmutableArray() });
    }
    public void SetMillimetresConfirmed(string partId, bool confirmed) => Commit(GetDraft(partId) with { MillimetresConfirmed = confirmed });
    public void SetCalibration(string partId, DocumentCalibration calibration)
    {
        ArgumentNullException.ThrowIfNull(calibration);
        if (!calibration.OperatorConfirmed || calibration.EvidenceFingerprint != calibration.Decision.StateFingerprint)
            throw new InvalidOperationException("Operator approval and matching calibration fingerprint are required.");
        Commit(scale.Confirm(GetDraft(partId), calibration.Decision), preserveCalibration: true);
    }
    public void Confirm(string partId)
    {
        var current = GetDraft(partId);
        var next = current with { Revision = checked(current.Revision + 1), Confirmation = null };
        next = next with { Confirmation = new(partId, next.Revision, DocumentStateFingerprint.Compute(next)) };
        // Jüri 11: paksuseta detaili võib kinnitada („Paksuseta” kaust); kalkulatsioon nõuab paksust eraldi.
        var errors = new DocumentPartGeometry().Validate(next, requireThickness: false);
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        Commit(next, preserveCalibration: true, preserveConfirmation: true);
    }
    public void Undo(string partId) => Restore(partId, redo: false);
    public void Redo(string partId) => Restore(partId, redo: true);
    void Restore(string partId, bool redo)
    {
        var current = GetDraft(partId); var snapshot = new DocumentEditHistory.Snapshot(current, analyses[partId]);
        var restored = redo ? histories[partId].Redo(snapshot) : histories[partId].Undo(snapshot);
        if (restored is null) return;
        drafts[partId] = restored.Draft with { Revision = checked(current.Revision + 1), Calibration = null, Confirmation = null };
        analyses[partId] = restored.Analysis; pending.Remove(partId); SynchronizeViews(partId); Notify();
    }
    void Commit(DocumentPartDraft next, bool preserveCalibration = false, bool preserveConfirmation = false, DocumentAnalysisResult? analysis = null, bool replaceAnalysis = false)
    {
        var current = GetDraft(next.Id);
        next = next with { Revision = checked(current.Revision + 1), Calibration = preserveCalibration ? next.Calibration : null, Confirmation = preserveConfirmation ? next.Confirmation : null };
        _ = DocumentStateFingerprint.Compute(next); // Refuse malformed values before changing history or any state.
        histories[next.Id].Push(new(current, analyses[next.Id]));
        drafts[next.Id] = next; if (replaceAnalysis) analyses[next.Id] = analysis;
        pending.Remove(next.Id); SynchronizeViews(next.Id); Notify();
    }
    ImmutableArray<DocumentViewProposal> EstablishedViews() => drafts.Values.Where(d => d.WorkAreaEstablished)
        .Select(d => new DocumentViewProposal { Id = d.ViewId, WorkArea = d.WorkArea }).ToImmutableArray();
    void SynchronizeViews(string changedPartId)
    {
        var views = EstablishedViews();
        foreach (var draft in drafts.Values.ToArray())
        {
            // Text/anchors outside this work area cannot belong to this draft. Disjoint
            // selected views must not erase its independent approved work.
            var relevant = views.Where(v => Overlaps(v.WorkArea,draft.WorkArea)).ToImmutableArray();
            if (draft.EstablishedViews.SequenceEqual(relevant)) continue;
            // Another selected view changes ownership proof too; it cannot leave an old approval usable.
            drafts[draft.Id] = draft with { EstablishedViews = relevant,
                Revision = draft.Id == changedPartId ? draft.Revision : checked(draft.Revision + 1), Calibration = null, Confirmation = null };
            pending.Remove(draft.Id);
        }
    }
    static bool Overlaps(DocumentRect a,DocumentRect b) => a.X0<b.X1 && a.X1>b.X0 && a.Y0<b.Y1 && a.Y1>b.Y0;
    void Notify() { Revision = checked(Revision + 1); Changed?.Invoke(this, EventArgs.Empty); }
    static Point2D ValidPoint(Point2D point)
    {
        ArgumentNullException.ThrowIfNull(point);
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)) throw new ArgumentException("Source point must be finite.");
        return point;
    }
    static DocumentPartDraft ChangeSeed(DocumentPartDraft draft, Point2D point)
    {
        ValidPoint(point); var area = draft.WorkArea;
        if (point.X < area.X0 || point.X > area.X1 || point.Y < area.Y0 || point.Y > area.Y1) throw new ArgumentException("Material seed must be inside the selected work area.");
        return draft with { SeedPoint = point };
    }
    void ValidateArea(DocumentRect area)
    {
        if (!double.IsFinite(area.X0) || !double.IsFinite(area.Y0) || !double.IsFinite(area.X1) || !double.IsFinite(area.Y1) || area.Width <= 0 || area.Height <= 0 ||
            area.X0 < Page.Bounds.X0 || area.Y0 < Page.Bounds.Y0 || area.X1 > Page.Bounds.X1 || area.Y1 > Page.Bounds.Y1) throw new ArgumentException("Work area must be a positive rectangle inside the source page.");
    }
    DocumentPartDraft ChangeArea(DocumentPartDraft draft, DocumentRect area)
    { ValidateArea(area); return draft with { WorkArea = area, WorkAreaEstablished = true, SeedPoint = null, SelectedProposalId = null,
        RasterPlacements = PartImages(area, draft.ExcludedRasterPlacementIds) }; }
    /// <summary>Lehe pildid, mis selle detaili tööalaga kattuvad ja mida operaator pole välja jätnud. Tööalast väljas olev logo
    /// või kirjanurga pilt ei ole detaili ega mõõtkava allikas (Jüri 14).</summary>
    public ImmutableArray<DocumentRasterPlacement> PartImages(DocumentRect area, ImmutableArray<string> excluded)
        => Page.RasterPlacements.Where(p => !excluded.Contains(p.Id) && Overlaps(ImageBounds(p), area)).ToImmutableArray();
    /// <summary>Pildid, mis kattuvad tööalaga (ka väljajäetud) – operaatori valikunimekiri.</summary>
    public ImmutableArray<DocumentRasterPlacement> ImagesInArea(DocumentRect area)
        => Page.RasterPlacements.Where(p => Overlaps(ImageBounds(p), area)).ToImmutableArray();
    public static DocumentRect ImageBounds(DocumentRasterPlacement p)
    {
        var corners = new[] { new Point2D(0, 0), new(p.NativeWidth, 0), new(p.NativeWidth, p.NativeHeight), new(0, p.NativeHeight) }.Select(p.NativeToSource.Map).ToArray();
        return new(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y));
    }
    DocumentPartDraft SetImageExcluded(DocumentPartDraft draft, DocumentEdit.SetImageExcluded e)
    {
        if (!Page.RasterPlacements.Any(p => p.Id == e.PlacementId)) throw new ArgumentException("Unknown page image.");
        // Pildifailis on pilt ise joonis; selle väljajätmine ei jätaks midagi mõõta. Ala jäetakse välja tööala või „Välja” rolliga.
        if (Page.SourceUnit == DocumentSourceUnit.ImagePixel && e.Excluded) throw new InvalidOperationException("Pildifaili ainsat pilti ei saa välja jätta; vali tööala või märgi ala „Välja”.");
        var excluded = e.Excluded ? draft.ExcludedRasterPlacementIds.Remove(e.PlacementId).Add(e.PlacementId) : draft.ExcludedRasterPlacementIds.Remove(e.PlacementId);
        return draft with { ExcludedRasterPlacementIds = excluded, RasterPlacements = PartImages(draft.WorkArea, excluded) };
    }
    static IEnumerable<DocumentRing> Rings(DocumentPartDraft d) => d.Outer is { } outer ? new[] { outer }.Concat(d.HoleCandidates) : d.HoleCandidates;
    static DocumentPartDraft AddRing(DocumentPartDraft draft, DocumentRing ring)
    {
        ArgumentNullException.ThrowIfNull(ring);
        if (string.IsNullOrWhiteSpace(ring.Id) || Rings(draft).Any(r => r.Id == ring.Id)) throw new ArgumentException("Ring ID must be unique and nonempty.");
        foreach (var p in ring.Points) ValidPoint(p);
        ring = NormalizeRing(ring);
        if (ring.Role == DocumentRingRole.Outer)
        {
            if (draft.Outer != null) throw new InvalidOperationException("Delete or change the role of the existing outer ring before drawing another.");
            return draft with { Outer = ring };
        }
        return draft with { HoleCandidates = draft.HoleCandidates.Add(ring) };
    }
    static DocumentRing NormalizeRing(DocumentRing ring)
    {
        // Closed is the editor's closure representation. Remove only exact endpoint aliases,
        // leaving near endpoints and their approximation provenance available for review.
        var points = ring.Points;
        while (ring.Closed && points.Length > 1 && points[0] == points[^1]) points = points.RemoveAt(points.Length - 1);
        return ring with { Points = points };
    }
    static DocumentPartDraft ChangeRing(DocumentPartDraft draft, string id, Func<DocumentRing, DocumentRing> change)
    {
        if (draft.Outer?.Id == id) return draft with { Outer = change(draft.Outer) };
        for (int i = 0; i < draft.HoleCandidates.Length; i++)
            if (draft.HoleCandidates[i].Id == id) return draft with { HoleCandidates = draft.HoleCandidates.SetItem(i, change(draft.HoleCandidates[i])) };
        throw new ArgumentException("Unknown ring ID.", nameof(id));
    }
    static DocumentPartDraft RemoveRing(DocumentPartDraft draft, string id)
    {
        if (draft.Outer?.Id == id) return draft with { Outer = null };
        var ring = draft.HoleCandidates.FirstOrDefault(r => r.Id == id) ?? throw new ArgumentException("Unknown ring ID.", nameof(id));
        return draft with { HoleCandidates = draft.HoleCandidates.Remove(ring) };
    }
    static DocumentPartDraft SetRole(DocumentPartDraft draft, string id, DocumentRingRole role)
    {
        if (!Enum.IsDefined(role)) throw new ArgumentException("Unknown ring role.");
        var ring = Rings(draft).FirstOrDefault(r => r.Id == id) ?? throw new ArgumentException("Unknown ring ID.");
        return AddRing(RemoveRing(draft, id), ring with { Role = role });
    }
    static DocumentPartDraft SelectProposal(DocumentPartDraft draft, string id)
    {
        var proposal = draft.Proposals.FirstOrDefault(p => p.Id == id) ?? throw new ArgumentException("Unknown proposal ID.");
        // Producer roles are deliberately unresolved. Admission is not approval or role inference.
        if (proposal.Rings.Count(r => r.Role == DocumentRingRole.Outer) > 1) throw new InvalidOperationException("Proposal contains multiple explicit outer rings.");
        var next = draft with { Outer = null, HoleCandidates = [], SelectedProposalId = id };
        foreach (var ring in proposal.Rings) next = AddRing(next, ring);
        return next;
    }
    static DocumentPartDraft Exclude(DocumentPartDraft draft, DocumentEdit.ExcludeEvidence edit)
    {
        if (string.IsNullOrWhiteSpace(edit.Reason) || !draft.DimensionEvidence.Any(e => e.Id == edit.EvidenceId)) throw new ArgumentException("Select a retained evidence record and give the exclusion reason.");
        return draft with { EvidenceSelections = draft.EvidenceSelections.Where(e => e.EvidenceId != edit.EvidenceId).Append(new DocumentEvidenceSelection(edit.EvidenceId, false, edit.Reason.Trim())).ToImmutableArray() };
    }
}
