using System.Collections.Immutable;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Scale consensus for retained, associated document evidence. Never authorizes final export.</summary>
public sealed class DocumentScaleService
{
    public DocumentScaleDecision Evaluate(DocumentPartDraft draft, IReadOnlyList<DocumentDimensionEvidence> evidence, DocumentScalePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(draft); ArgumentNullException.ThrowIfNull(evidence); ArgumentNullException.ThrowIfNull(policy);
        var baseline = Baseline(draft);
        if (draft.Constraints.Length > 0) return baseline with { Status=DocumentScaleStatus.Blocked, Reasons=draft.Constraints.Select(c=>c.ToString()).ToImmutableArray() };
        if (baseline.StateFingerprint.Length == 0) return baseline with {Reasons=["NONFINITE_OR_INVALID_DOCUMENT_STATE"]};
        if (!DocumentMeasurementGeometry.SelectedOuter(draft.Outer))
            return baseline with {Reasons=["SELECTED_OUTER_CONTOUR_REQUIRED"]};
        // The argument cannot erase retained contradictory evidence or introduce proof not owned by the draft.
        if (Fingerprint(draft with {DimensionEvidence=evidence.ToImmutableArray()}) != baseline.StateFingerprint)
            return baseline with {Reasons=["STORE_COMPLETE_EVIDENCE_SNAPSHOT_BEFORE_EVALUATION"]};
        if(evidence.Any(e=>string.IsNullOrWhiteSpace(e.Id)) || evidence.Select(e=>e.Id).Distinct().Count()!=evidence.Count)
            return baseline with {Reasons=["UNIQUE_EVIDENCE_IDS_REQUIRED"]};
        if(draft.EvidenceSelections.Select(s=>s.EvidenceId).Distinct().Count()!=draft.EvidenceSelections.Length ||
            draft.EvidenceSelections.Any(s=>!evidence.Any(e=>e.Id==s.EvidenceId) || (!s.Included && string.IsNullOrWhiteSpace(s.OperatorReason))))
            return baseline with {Reasons=["EXCLUSION_REQUIRES_UNIQUE_RETAINED_EVIDENCE_AND_OPERATOR_REASON"]};
        var active=evidence.Where(e=>!draft.EvidenceSelections.Any(s=>s.EvidenceId==e.Id&&!s.Included)).ToArray();
        var associationFingerprint=DocumentStateFingerprint.ComputeAssociationInputs(draft);
        if(active.Any(e=>string.IsNullOrEmpty(e.AssociationFingerprint)||e.AssociationFingerprint!=associationFingerprint))
            return baseline with {Reasons=["ASSOCIATION_REFRESH_REQUIRED: contour/source/analysis inputs changed or proof is absent"]};
        if(active.Any(e=>e.RejectionReasons.IsEmpty &&
            (!DocumentMeasurementGeometry.OnContour(e.StartAnchor,draft.Outer!) || !DocumentMeasurementGeometry.OnContour(e.EndAnchor,draft.Outer!))))
            return baseline with {Reasons=["ASSOCIATION_REFRESH_REQUIRED: anchors are not on the selected outer contour"]};
        var intervals=new List<Interval>();var reasons=new List<string>();
        foreach(var item in active)
        {
            var interval=Measure(draft,item,policy,out var rejection);
            if(interval is not null) intervals.Add(interval);
            else reasons.Add(item.Id+": "+rejection);
        }
        if(intervals.Count==0) return baseline with {Reasons=reasons.Count>0?reasons.ToImmutableArray():["ASSOCIATED_DIMENSION_REQUIRED"]};
        var ids=intervals.Select(i=>i.Evidence.Id).ToImmutableArray();
        foreach(var x in intervals.Where(i=>i.Evidence.Axis==DocumentDimensionAxis.X))
        foreach(var y in intervals.Where(i=>i.Evidence.Axis==DocumentDimensionAxis.Y))
            if((x.Low>y.High||y.Low>x.High) && ExceedsSpread(x.Nominal,y.Nominal,policy.MaxAxisScaleDifference))
                return baseline with {Status=DocumentScaleStatus.Blocked,EvidenceIds=ids,Reasons=["NonUniformScale: reliable X/Y intervals disagree"]};
        var low=intervals.Max(i=>i.Low);var high=intervals.Min(i=>i.High);
        if(low>high || ExceedsSpread(intervals.Min(i=>i.Nominal),intervals.Max(i=>i.Nominal),policy.MaxNominalScaleSpread))
            return baseline with {EvidenceIds=ids,Reasons=["ACTIVE_DIMENSION_CONFLICT_REQUIRES_REASONED_RESOLUTION"]};
        var values=intervals.Select(i=>i.Nominal).OrderBy(v=>v).ToArray();
        var median=values.Length%2==1?values[values.Length/2]:values[values.Length/2-1]/2+values[values.Length/2]/2;
        var scale=Math.Clamp(median,low,high);
        return baseline with {Status=DocumentScaleStatus.Suggested,MmPerSourceUnit=scale,MinScale=low,MaxScale=high,EvidenceIds=ids,
            Reasons=reasons.Prepend("ASSOCIATED_DIMENSION_CONSENSUS; OPERATOR_CONFIRMATION_REQUIRED").ToImmutableArray()};
    }

    public DocumentScaleDecision CalibrateTwoPoints(DocumentPartDraft draft, Point2D a, Point2D b, double lengthMm, DocumentScalePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(draft); ArgumentNullException.ThrowIfNull(a); ArgumentNullException.ThrowIfNull(b); ArgumentNullException.ThrowIfNull(policy);
        var active=Evaluate(draft,draft.DimensionEvidence,policy);
        if(active.Status==DocumentScaleStatus.Blocked || active.Reasons.Any(r=>r.StartsWith("ACTIVE_DIMENSION_CONFLICT",StringComparison.Ordinal) ||
            r.StartsWith("EXCLUSION_REQUIRES",StringComparison.Ordinal) || r.StartsWith("ASSOCIATION_REFRESH_REQUIRED",StringComparison.Ordinal) ||
            r=="SELECTED_OUTER_CONTOUR_REQUIRED" || r=="UNIQUE_EVIDENCE_IDS_REQUIRED")) return active;
        var baseline=Baseline(draft);
        if(baseline.StateFingerprint.Length==0 || !DocumentMeasurementGeometry.Finite(a)||!DocumentMeasurementGeometry.Finite(b)||!double.IsFinite(lengthMm)||lengthMm<=0)
            return baseline with {Reasons=["FINITE_POSITIVE_MANUAL_LENGTH_AND_ANCHORS_REQUIRED"]};
        if(!DocumentMeasurementGeometry.Contains(draft.WorkArea,a)||!DocumentMeasurementGeometry.Contains(draft.WorkArea,b))
            return baseline with {Reasons=["MANUAL_ANCHORS_OUTSIDE_SELECTED_VIEW"]};
        var span=DocumentMeasurementGeometry.Distance(a,b);
        if(!(span>0)||!double.IsFinite(span)) return baseline with {Reasons=["POSITIVE_MANUAL_SPAN_REQUIRED"]};
        // Extraction via a composite raster does not establish an embedded raster source.
        // A vector-only PDF retains physical page-point anchors and trace approximation provenance.
        var raster=draft.SourceUnit==DocumentSourceUnit.ImagePixel ||
            (draft.RasterPlacements.Length>0 && draft.Outer?.Origin!=DocumentOrigin.PdfVector);
        string? placementId=null;
        var reviewUnknownClip=false;
        if(raster)
        {
            var allowUnknownPdfClip=draft.SourceUnit==DocumentSourceUnit.PdfPoint;
            var placements=draft.RasterPlacements.Where(p=>DocumentMeasurementGeometry.PotentialManualCoverage(p,a,b,allowUnknownPdfClip)).ToArray();
            if(placements.Length!=1) return baseline with {Reasons=["UNIQUE_VISIBLE_NATIVE_RASTER_MAPPING_REQUIRED"]};
            var placement=placements[0]; placementId=placement.Id;
            reviewUnknownClip=allowUnknownPdfClip&&placement.ClipPolygon.IsEmpty;
            var covers=reviewUnknownClip?DocumentMeasurementGeometry.NativeBoundsCoverSegment(placement,a,b):
                DocumentMeasurementGeometry.CoversSegment(placement,a,b);
            if(!covers) return baseline with {Reasons=["MANUAL_ANCHORS_OUTSIDE_NATIVE_BOUNDS_OR_KNOWN_CLIP"]};
            var nativeSpan=DocumentMeasurementGeometry.NativeSpan(placement,a,b);
            if(!double.IsFinite(nativeSpan)||nativeSpan<policy.MinRasterSpanPx) return baseline with {Reasons=["MANUAL_ORIGINAL_PIXEL_SPAN_BELOW_100"]};
        }
        var scale=lengthMm/span;
        if(!(scale>0)||!double.IsFinite(scale)) return baseline with {Reasons=["FINITE_POSITIVE_SCALE_REQUIRED"]};
        // A new manual length must also agree with all still-active, reliable dimensions.
        if(active.Status==DocumentScaleStatus.Suggested && (scale<active.MinScale || scale>active.MaxScale))
            return baseline with {EvidenceIds=active.EvidenceIds,Reasons=["MANUAL_LENGTH_CONFLICTS_WITH_ACTIVE_DIMENSIONS"]};
        return baseline with {Status=DocumentScaleStatus.Suggested,MmPerSourceUnit=scale,MinScale=scale,MaxScale=scale,
            EvidenceIds=active.EvidenceIds,Reasons=reviewUnknownClip?
                ["MANUAL_TWO_POINT_CALIBRATION; OPERATOR_CONFIRMATION_REQUIRED","MANUAL_VISIBLE_ANCHORS_REVIEW_REQUIRED"]:
                ["MANUAL_TWO_POINT_CALIBRATION; OPERATOR_CONFIRMATION_REQUIRED"],
            ManualStart=a,ManualEnd=b,ManualLengthMm=lengthMm,RasterPlacementId=placementId};
    }

    public DocumentPartDraft Confirm(DocumentPartDraft draft, DocumentScaleDecision decision)
    {
        ArgumentNullException.ThrowIfNull(draft);ArgumentNullException.ThrowIfNull(decision);
        if(decision.Status!=DocumentScaleStatus.Suggested || decision.Revision!=draft.Revision || string.IsNullOrEmpty(decision.StateFingerprint) ||
            decision.StateFingerprint!=Fingerprint(draft)) throw new InvalidOperationException("Calibration decision is not suggested or is stale for this editor revision and evidence snapshot.");
        DocumentScaleDecision current;
        if(decision.ManualStart is {} a && decision.ManualEnd is {} b && decision.ManualLengthMm is {} length)
            current=CalibrateTwoPoints(draft,a,b,length,DocumentScalePolicy.V1);
        else if(decision.ManualStart is not null || decision.ManualEnd is not null || decision.ManualLengthMm is not null)
            throw new InvalidOperationException("Manual calibration provenance is incomplete.");
        else current=Evaluate(draft,draft.DimensionEvidence,DocumentScalePolicy.V1);
        if(current.Status!=DocumentScaleStatus.Suggested || current.MmPerSourceUnit!=decision.MmPerSourceUnit || current.MinScale!=decision.MinScale ||
            current.MaxScale!=decision.MaxScale || current.RasterPlacementId!=decision.RasterPlacementId || !current.EvidenceIds.SequenceEqual(decision.EvidenceIds) ||
            !current.Reasons.SequenceEqual(decision.Reasons))
            throw new InvalidOperationException("Calibration no longer satisfies the retained evidence and policy gates.");
        return draft with {Revision=checked(draft.Revision+1),Confirmation=null,Calibration=new(){Decision=decision,OperatorConfirmed=true,
            EvidenceFingerprint=decision.StateFingerprint,ManualStart=decision.ManualStart,ManualEnd=decision.ManualEnd,
            ManualLengthMm=decision.ManualLengthMm,RasterPlacementId=decision.RasterPlacementId}};
    }

    private sealed record Interval(DocumentDimensionEvidence Evidence,double Nominal,double Low,double High);
    private static Interval? Measure(DocumentPartDraft draft,DocumentDimensionEvidence evidence,DocumentScalePolicy policy,out string reason)
    {
        reason="INELIGIBLE_DIMENSION";
        if(evidence.RejectionReasons.Length>0) {reason=string.Join("; ",evidence.RejectionReasons);return null;}
        if(evidence.PartId!=draft.Id || evidence.ViewId!=draft.ViewId) {reason="EVIDENCE_BELONGS_TO_OTHER_PART_OR_VIEW";return null;}
        if(evidence.Kind!=DocumentDimensionKind.Linear || evidence.Axis==DocumentDimensionAxis.Unknown || evidence.TextSpanIds.Length==0 ||
            evidence.DimensionPrimitiveIds.Length!=1 || evidence.ExtensionPrimitiveIds.Length!=2 || evidence.ArrowTipPrimitiveIds.Length!=2 ||
            evidence.ExtensionPrimitiveIds.Distinct().Count()!=2 || evidence.ArrowTipPrimitiveIds.Distinct().Count()!=2)
            {reason="COMPLETE_ASSOCIATED_LINEAR_DIMENSION_REQUIRED";return null;}
        var textRejection=DocumentDimensionReading.Reject(evidence,draft);
        if(textRejection is not null) {reason=textRejection;return null;}
        if(!double.IsFinite(evidence.ValueMm)||!double.IsFinite(evidence.ResolutionMm)||evidence.ResolutionMm<=0 ||
            evidence.StartAnchor is not {} a || evidence.EndAnchor is not {} b || !DocumentMeasurementGeometry.Finite(a)||!DocumentMeasurementGeometry.Finite(b))
            {reason="FINITE_MEASUREMENT_AND_ROUNDING_REQUIRED";return null;}
        var projected=evidence.Axis switch {DocumentDimensionAxis.X=>new Point2D(b.X,a.Y),DocumentDimensionAxis.Y=>new Point2D(a.X,b.Y),_=>b};
        var span=DocumentMeasurementGeometry.Distance(a,projected);var halfRounding=evidence.ResolutionMm/2;
        if(!double.IsFinite(span)||!(span>0)||!(evidence.ValueMm>halfRounding)) {reason="VALUE_AND_SPAN_MUST_EXCEED_THEIR_ERRORS";return null;}
        double error=0;
        if(evidence.RasterPlacementId is {} placementId)
        {
            var placements=draft.RasterPlacements.Where(p=>DocumentMeasurementGeometry.CoversSegment(p,a,b)).ToArray();
            if(placements.Length!=1 || placements[0].Id!=placementId) {reason="UNIQUE_VISIBLE_NATIVE_RASTER_MAPPING_REQUIRED";return null;}
            var placement=placements[0];
            // Project in source space FIRST; a large orthogonal anchor offset is not measured length.
            var nativeSpan=DocumentMeasurementGeometry.NativeSpan(placement,a,projected);
            if(!double.IsFinite(nativeSpan)||nativeSpan<policy.MinRasterSpanPx) {reason="ORIGINAL_PIXEL_SPAN_BELOW_100";return null;}
            if(evidence.StartUncertaintyPx is not {} first || evidence.EndUncertaintyPx is not {} last || !double.IsFinite(first)||!double.IsFinite(last)||
                first<0||last<0||first>policy.MaxEndpointUncertaintyPx||last>policy.MaxEndpointUncertaintyPx) {reason="BOUNDED_ENDPOINT_UNCERTAINTY_REQUIRED";return null;}
            error=(first+last)*DocumentMeasurementGeometry.MaximumScale(placement.NativeToSource);
        }
        else if(draft.SourceUnit!=DocumentSourceUnit.PdfPoint || evidence.Origin!=DocumentOrigin.PdfText || evidence.StartUncertaintyPx is not null || evidence.EndUncertaintyPx is not null)
            {reason="RASTER_ENDPOINT_PROVENANCE_REQUIRED";return null;}
        if(!double.IsFinite(error)||!(span>error)) {reason="SPAN_MUST_EXCEED_SUMMED_ENDPOINT_ERROR";return null;}
        var nominal=evidence.ValueMm/span;
        var low=(evidence.ValueMm-halfRounding)/(span+error);var high=(evidence.ValueMm+halfRounding)/(span-error);
        // Algebraically (high-low)/(high+low), without cancellation at the exact 1% boundary.
        var relative=(error/span+halfRounding/evidence.ValueMm)/(1+(halfRounding/evidence.ValueMm)*(error/span));
        if(!double.IsFinite(nominal)||!double.IsFinite(low)||!double.IsFinite(high)||!(low>0)||!double.IsFinite(relative)||relative>policy.MaxRelativeHalfWidth)
            {reason="SCALE_INTERVAL_EXCEEDS_ONE_PERCENT_OR_IS_NONFINITE";return null;}
        return new(evidence,nominal,low,high);
    }
    // Equivalent to (max-min)/max > limit, avoiding subtractive rounding at the threshold.
    private static bool ExceedsSpread(double a,double b,double limit)=>Math.Min(a,b)<Math.Max(a,b)*(1-limit);
    private static DocumentScaleDecision Baseline(DocumentPartDraft draft)=>new(){Revision=draft.Revision,StateFingerprint=Fingerprint(draft)};
    private static string Fingerprint(DocumentPartDraft draft)
    {
        try {return DocumentStateFingerprint.ComputeCalibrationInputs(draft);}
        catch(Exception ex) when(ex is ArgumentException or JsonException or InvalidOperationException) {return "";}
    }
}
