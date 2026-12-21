using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Conservative topological association. A number never wins by being the nearest number.</summary>
public sealed class DocumentDimensionAssociation
{
    public IReadOnlyList<DocumentDimensionEvidence> Associate(DocumentPartDraft draft, DocumentPage page,
        IReadOnlyList<DocumentTextSpan> text, IReadOnlyList<DocumentReferencePrimitive> geometry)
    {
        ArgumentNullException.ThrowIfNull(draft); ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(text); ArgumentNullException.ThrowIfNull(geometry);
        var result = new List<DocumentDimensionEvidence>();
        var candidates = new List<(DocumentTextSpan Text, DocumentDimensionEvidence Evidence)>();
        string associationFingerprint;
        try {associationFingerprint=DocumentStateFingerprint.ComputeAssociationInputs(draft);}
        catch(Exception ex) when(ex is ArgumentException or System.Text.Json.JsonException or InvalidOperationException) {associationFingerprint="";}
        foreach (var span in text)
        {
            var parsed = DocumentDimensionReading.Parse(span.OriginalText);
            var box = DocumentMeasurementGeometry.Bounds(span.Quad);
            var initial = new DocumentDimensionEvidence { Id = "dimension:" + span.Id, PartId = draft.Id, ViewId = draft.ViewId,
                AssociationFingerprint=associationFingerprint,
                OriginalText = span.OriginalText, Origin = span.Origin, Confidence = span.Confidence, Verification = span.Verification,
                TextSpanIds = [span.Id], TextBounds = box ?? default, ValueMm = parsed?.Value ?? 0,
                ResolutionMm = parsed?.Resolution ?? 0, HasExplicitMillimetreUnit = parsed?.ExplicitUnit ?? false,
                Kind = parsed is null ? DocumentDimensionKind.Unknown : DocumentDimensionKind.Linear };
            string? rejection = null;
            if (parsed is null) rejection = "NOT_A_POSITIVE_LINEAR_DIMENSION";
            else if (associationFingerprint.Length==0) rejection="INVALID_ASSOCIATION_INPUTS";
            else if (!PageSnapshotMatches(draft,page) || draft.PageId != page.Id || draft.SourceSha256 != page.SourceSha256 || draft.SourceId != page.SourceId ||
                     string.IsNullOrWhiteSpace(draft.SourceId) || string.IsNullOrWhiteSpace(draft.SourceSha256)) rejection = "SOURCE_MISMATCH";
            else if (draft.Outer is not { Closed: true, Role: DocumentRingRole.Outer } outer || outer.Points.Length < 3) rejection = "SELECTED_CONTOUR_REQUIRED";
            else if (box is null || span.Quad.Length != 4 || !DocumentMeasurementGeometry.Contains(draft.WorkArea, box.Value)) rejection = "TEXT_OUTSIDE_SELECTED_VIEW";
            else if (page.ViewProposals.Concat(draft.EstablishedViews).Any(v => v.IsEstablished && v.Id != draft.ViewId && DocumentMeasurementGeometry.Overlaps(v.WorkArea, box.Value))) rejection = "TEXT_VIEW_AMBIGUOUS";
            else if (HasMetadataLabel(span, text, box.Value, draft.WorkArea)) rejection = "METADATA_LABEL_OWNS_NUMBER";
            else rejection = DocumentDimensionReading.Reject(initial, draft);
            if (rejection is not null) { result.Add(initial with { RejectionReasons = [rejection] }); continue; }
            var matches = new List<DocumentDimensionEvidence>();
            foreach (var stem in geometry.Where(g => g.Kind == DocumentReferenceKind.Stroke && g.Points.Length == 2 && g.VisibilityVerified))
            {
                var a = stem.Points[0]; var b = stem.Points[1];
                if (!DocumentMeasurementGeometry.Finite(a) || !DocumentMeasurementGeometry.Finite(b)) continue;
                var length = DocumentMeasurementGeometry.Distance(a, b);
                if (!(length > 0) || !double.IsFinite(length)) continue;
                var axis = Math.Abs(a.Y - b.Y) <= DocumentMeasurementGeometry.Epsilon ? DocumentDimensionAxis.X :
                           Math.Abs(a.X - b.X) <= DocumentMeasurementGeometry.Epsilon ? DocumentDimensionAxis.Y : DocumentDimensionAxis.Aligned;
                if (!TextOnStem(box!.Value, a, b)) continue;
                var arrowsA = geometry.Where(g => ArrowAt(g, a, a, b)).ToArray();
                var arrowsB = geometry.Where(g => ArrowAt(g, b, a, b)).ToArray();
                if (arrowsA.Length != 1 || arrowsB.Length != 1 || arrowsA[0].Id == arrowsB[0].Id) continue;
                var extensionsA = Extensions(a, a, b, draft.Outer!, geometry);
                var extensionsB = Extensions(b, a, b, draft.Outer!, geometry);
                if (extensionsA.Count != 1 || extensionsB.Count != 1 || extensionsA[0].Primitive.Id == extensionsB[0].Primitive.Id) continue;
                var anchorA = extensionsA[0].Anchor; var anchorB = extensionsB[0].Anchor;
                if (!DocumentMeasurementGeometry.Contains(draft.WorkArea, anchorA) || !DocumentMeasurementGeometry.Contains(draft.WorkArea, anchorB)) continue;
                var primitives = new[] { stem, arrowsA[0], arrowsB[0], extensionsA[0].Primitive, extensionsB[0].Primitive };
                if (primitives.Any(p => string.IsNullOrWhiteSpace(p.Id)) || primitives.Select(p => p.Id).Distinct().Count() != 5) continue;
                var native = primitives.All(p => p.Origin == DocumentOrigin.PdfVector && p.RasterPlacementId is null);
                string? placementId = null; double? startError = null, endError = null;
                var verification = initial.Verification;
                if (!native)
                {
                    placementId = stem.RasterPlacementId;
                    if (placementId is null || primitives.Any(p => p.RasterPlacementId != placementId || p.Origin != DocumentOrigin.RasterTrace)) continue;
                    var points = primitives.SelectMany(p => p.Points).Concat(span.Quad).Append(anchorA).Append(anchorB).ToArray();
                    var placements = page.RasterPlacements.Where(p => DocumentMeasurementGeometry.Covers(p, points)).ToArray();
                    if (placements.Length != 1 || placements[0].Id != placementId) continue;
                    var placement=placements[0];
                    var retained=draft.RasterPlacements.Where(p=>p.Id==placementId).ToArray();
                    if(retained.Length!=1 || retained[0].NativeToSource!=placement.NativeToSource ||
                        retained[0].NativeWidth!=placement.NativeWidth || retained[0].NativeHeight!=placement.NativeHeight ||
                        !retained[0].ClipPolygon.SequenceEqual(placement.ClipPolygon)) continue;
                    if(primitives.Any(p=>!DocumentMeasurementGeometry.CoversSegment(placement,p.Points[0],p.Points[1]) ||
                        (p.Kind==DocumentReferenceKind.ArrowTip && !DocumentMeasurementGeometry.CoversSegment(placement,p.Points[0],p.Points[2])))) continue;
                    if (span.Origin == DocumentOrigin.Ocr)
                    {
                        // The adapter owns the reread/mapping; only this page-aware boundary can
                        // prove its native owner. Never stamp the geometry's preferred owner.
                        var owner = VerificationOwner(page, span);
                        if (owner != placementId || (verification!.RasterPlacementId is {} claimed && claimed != owner)) continue;
                        verification = verification with { RasterPlacementId = owner };
                    }
                    startError = EndpointError(stem.StartUncertaintyPx, arrowsA[0].StartUncertaintyPx, extensionsA[0].Primitive.StartUncertaintyPx, extensionsA[0].Primitive.EndUncertaintyPx);
                    endError = EndpointError(stem.EndUncertaintyPx, arrowsB[0].StartUncertaintyPx, extensionsB[0].Primitive.StartUncertaintyPx, extensionsB[0].Primitive.EndUncertaintyPx);
                    if (startError is null || endError is null || startError > 1 || endError > 1) continue;
                }
                else if (page.SourceUnit != DocumentSourceUnit.PdfPoint || span.Origin != DocumentOrigin.PdfText) continue;
                matches.Add(initial with { DimensionPrimitiveIds = [stem.Id], ArrowTipPrimitiveIds = [arrowsA[0].Id, arrowsB[0].Id],
                    ExtensionPrimitiveIds = [extensionsA[0].Primitive.Id, extensionsB[0].Primitive.Id], StartAnchor = anchorA,
                    EndAnchor = anchorB, Axis = axis, RasterPlacementId = placementId, Verification = verification, StartUncertaintyPx = startError, EndUncertaintyPx = endError });
            }
            if (matches.Count == 1) candidates.Add((span, matches[0]));
            else result.Add(initial with { RejectionReasons = [matches.Count == 0 ? "COMPLETE_UNIQUE_DIMENSION_GEOMETRY_REQUIRED" : "MULTIPLE_ELIGIBLE_DIMENSION_STEMS"] });
        }
        foreach (var candidate in candidates)
        {
            var competing = candidates.Count(c => c.Evidence.DimensionPrimitiveIds[0] == candidate.Evidence.DimensionPrimitiveIds[0]);
            result.Add(competing == 1 ? candidate.Evidence : candidate.Evidence with { RejectionReasons = ["MULTIPLE_VALUES_CLAIM_DIMENSION_STEM"] });
        }
        return result.ToImmutableArray();
    }

    static string? VerificationOwner(DocumentPage page, DocumentTextSpan span)
    {
        if (span.Verification is not { Available: true } verification || span.Quad.Length != 4 || verification.Quad.Length != 4) return null;
        try
        {
            _ = verification.VerificationToSource.Inverse();
            var reread = verification.Quad.Select(verification.VerificationToSource.Map).ToImmutableArray();
            if (span.Quad.Concat(reread).Any(p => !DocumentMeasurementGeometry.Finite(p))) return null;
            // Partial/unknown overlap also competes, including an image entirely inside the region.
            var possible = page.RasterPlacements.Where(p => MayCover(p, span.Quad) || MayCover(p, reread)).ToArray();
            if (possible.Length != 1 || string.IsNullOrWhiteSpace(possible[0].Id)) return null;
            var owner = possible[0];
            return Covered(span.Quad) && Covered(reread) ? owner.Id : null;
            bool Covered(ImmutableArray<Point2D> quad) => Enumerable.Range(0,4).All(i =>
                DocumentMeasurementGeometry.CoversSegment(owner,quad[i],quad[(i+1)%4]));
        }
        catch (ArgumentException) { return null; }
        static bool MayCover(DocumentRasterPlacement placement, ImmutableArray<Point2D> quad)
        {
            if (Enumerable.Range(0,4).Any(i => DocumentMeasurementGeometry.PotentialManualCoverage(placement,quad[i],quad[(i+1)%4],true))) return true;
            return new[]{new Point2D(0,0),new(placement.NativeWidth,0),new(placement.NativeWidth,placement.NativeHeight),new(0,placement.NativeHeight)}
                .Select(placement.NativeToSource.Map).Any(p => DocumentMeasurementGeometry.InPolygon(p,quad));
        }
    }

    private static double? EndpointError(params double?[] errors)
        => errors.All(e => e is >= 0 && double.IsFinite(e.Value)) ? errors.Max() : null;

    private static bool PageSnapshotMatches(DocumentPartDraft draft,DocumentPage page)
    {
        if(string.IsNullOrEmpty(draft.SourceStateFingerprint)) return true; // transient candidate before storing the page snapshot
        try {return draft.SourceStateFingerprint==DocumentStateFingerprint.ComputePage(page);}
        catch(Exception ex) when(ex is ArgumentException or System.Text.Json.JsonException or InvalidOperationException) {return false;}
    }

    private static bool HasMetadataLabel(DocumentTextSpan value, IReadOnlyList<DocumentTextSpan> text, DocumentRect box, DocumentRect workArea)
        => text.Where(t => !ReferenceEquals(t, value) && Regex.IsMatch(t.OriginalText.Normalize(NormalizationForm.FormC).Trim(),
                @"^(?:t|thk|thickness|paksus|qty|quantity|kogus|tk|pcs|date|kuupäev)\s*[:=]?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .Any(t => t.Quad.Length==4 && DocumentMeasurementGeometry.Bounds(t.Quad) is { } label &&
                DocumentMeasurementGeometry.Contains(workArea,label) && MetadataAdjacent(label,box));

    // Same row/directly-below ownership windows as DocumentMetadataService. Any eligible
    // label, including competing labels, protects its value; there is no nearest-label winner.
    private static bool MetadataAdjacent(DocumentRect label,DocumentRect value)
    {
        var height=Math.Max(label.Height,value.Height);
        var row=Math.Min(label.Y1,value.Y1)-Math.Max(label.Y0,value.Y0)>=Math.Min(label.Height,value.Height)*.5 &&
            value.X0>=label.X1 && value.X0-label.X1<=3*height;
        var below=value.Y0>=label.Y1 && value.Y0-label.Y1<=height*1.5 && Math.Abs(value.X0-label.X0)<=height*.5;
        return row||below;
    }

    private static bool TextOnStem(DocumentRect box, Point2D a, Point2D b)
    {
        var length = DocumentMeasurementGeometry.Distance(a, b);
        var dx = (b.X - a.X) / length; var dy = (b.Y - a.Y) / length;
        var cx = (box.X0 + box.X1) / 2; var cy = (box.Y0 + box.Y1) / 2;
        var projection = (cx - a.X) * dx + (cy - a.Y) * dy;
        var normal = Math.Abs((cx - a.X) * dy - (cy - a.Y) * dx);
        var textNormalSize = Math.Abs(dy) * box.Width + Math.Abs(dx) * box.Height;
        return projection > 0 && projection < length && textNormalSize > 0 && normal <= 2 * textNormalSize;
    }

    private static bool ArrowAt(DocumentReferencePrimitive arrow, Point2D tip, Point2D a, Point2D b)
    {
        if (arrow.Kind != DocumentReferenceKind.ArrowTip || !arrow.VisibilityVerified || arrow.Points.Length != 3 ||
            !arrow.Points.All(DocumentMeasurementGeometry.Finite) || !DocumentMeasurementGeometry.Same(arrow.Points[0], tip)) return false;
        var dx = b.X - a.X; var dy = b.Y - a.Y;
        var u = arrow.Points[1]; var v = arrow.Points[2];
        var sideU = dx * (u.Y - tip.Y) - dy * (u.X - tip.X);
        var sideV = dx * (v.Y - tip.Y) - dy * (v.X - tip.X);
        var alongU = dx * (u.X - tip.X) + dy * (u.Y - tip.Y);
        var alongV = dx * (v.X - tip.X) + dy * (v.Y - tip.Y);
        var intoSpan=DocumentMeasurementGeometry.Same(tip,a)?1:-1;
        return sideU * sideV < 0 && alongU*intoSpan > 0 && alongV*intoSpan > 0;
    }

    private static List<(DocumentReferencePrimitive Primitive, Point2D Anchor)> Extensions(Point2D tip, Point2D a, Point2D b,
        DocumentRing outer, IReadOnlyList<DocumentReferencePrimitive> geometry)
    {
        var matches = new List<(DocumentReferencePrimitive, Point2D)>();
        foreach (var extension in geometry.Where(g => g.Kind == DocumentReferenceKind.Extension && g.VisibilityVerified && g.Points.Length == 2))
        {
            var u = extension.Points[0]; var v = extension.Points[1];
            if (!DocumentMeasurementGeometry.OnSegment(tip, u, v)) continue;
            var stemLength = DocumentMeasurementGeometry.Distance(a, b); var extensionLength = DocumentMeasurementGeometry.Distance(u, v);
            if (!(extensionLength > 0) || Math.Abs(((v.X-u.X)/extensionLength)*((b.X-a.X)/stemLength) + ((v.Y-u.Y)/extensionLength)*((b.Y-a.Y)/stemLength)) > 1e-7) continue;
            var anchors = new List<Point2D>();
            for (var i=0;i<outer.Points.Length;i++)
            {
                var p = outer.Points[i]; var q = outer.Points[(i+1)%outer.Points.Length];
                if (DocumentMeasurementGeometry.OnSegment(p,u,v)) Add(p);
                if (DocumentMeasurementGeometry.Intersection(u,v,p,q) is { } intersection) Add(intersection);
            }
            if (anchors.Count == 1 && !DocumentMeasurementGeometry.Same(anchors[0],tip)) matches.Add((extension,anchors[0]));
            void Add(Point2D point) { if (!anchors.Any(p=>DocumentMeasurementGeometry.Same(p,point))) anchors.Add(point); }
        }
        return matches;
    }
}

internal sealed record DocumentDimensionReading(double Value, double Resolution, bool ExplicitUnit)
{
    private static readonly Regex Number = new(@"^\s*(?<number>\d+(?:[.,]\d+)?)\s*(?<unit>mm)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static DocumentDimensionReading? Parse(string text)
    {
        var match=Number.Match(text ?? "");
        if (!match.Success) return null;
        var literal=match.Groups["number"].Value.Replace(',','.');
        if (!double.TryParse(literal,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value) || !double.IsFinite(value) || value<=0) return null;
        var dot=literal.IndexOf('.'); var resolution=dot<0?1:Math.Pow(10,-(literal.Length-dot-1));
        return double.IsFinite(resolution) && resolution>0 ? new(value,resolution,match.Groups["unit"].Success) : null;
    }
    internal static string? Reject(DocumentDimensionEvidence evidence,DocumentPartDraft draft)
    {
        if (!evidence.HasExplicitMillimetreUnit && !draft.MillimetresConfirmed) return "MILLIMETRE_CONVENTION_REQUIRED";
        if(evidence.Origin==DocumentOrigin.PdfText) return null;
        if(evidence.Origin!=DocumentOrigin.Ocr) return "SUPPORTED_TEXT_ORIGIN_REQUIRED";
        var v=evidence.Verification;
        if(evidence.Confidence is not >=90 or >100 || v is null || !v.Available || v.Confidence is not >=90 or >100) return "TWO_CONFIDENT_OCR_READINGS_REQUIRED";
        if(string.IsNullOrWhiteSpace(draft.AnalysisRequestId) || string.IsNullOrWhiteSpace(draft.SourceId) || draft.AnalysisRevision is null ||
            v.RequestId!=draft.AnalysisRequestId || v.SourceId!=draft.SourceId || v.PartId!=draft.Id || v.Revision!=draft.AnalysisRevision || v.SourceSha256!=draft.SourceSha256) return "OCR_ANALYSIS_CORRELATION_MISMATCH";
        var parsed=Parse(v.Text); var original=Parse(evidence.OriginalText);
        if(parsed is null || original is null || parsed!=original || original.Value!=evidence.ValueMm || original.Resolution!=evidence.ResolutionMm || original.ExplicitUnit!=evidence.HasExplicitMillimetreUnit) return "OCR_VALUE_UNIT_OR_DECIMAL_DISAGREEMENT";
        try
        {
            var mapped=DocumentMeasurementGeometry.Bounds(v.Quad.Select(v.VerificationToSource.Map));
            if(v.Quad.Length!=4 || mapped is null || !DocumentMeasurementGeometry.Overlaps(mapped.Value,evidence.TextBounds) ||
                mapped.Value.Width>4*evidence.TextBounds.Width || mapped.Value.Height>4*evidence.TextBounds.Height) return "OCR_VERIFICATION_COORDINATES_MISMATCH";
        }
        catch(ArgumentException) { return "OCR_VERIFICATION_TRANSFORM_INVALID"; }
        return null;
    }
}

internal static class DocumentMeasurementGeometry
{
    internal const double Epsilon=1e-7;
    internal static bool Finite(Point2D p)=>double.IsFinite(p.X)&&double.IsFinite(p.Y);
    internal static bool SelectedOuter(DocumentRing? ring)=>ring is {Closed:true,Role:DocumentRingRole.Outer} &&
        ring.Points.Length>=3 && ring.Points.All(p=>p is not null && Finite(p)) && ring.Points.Distinct().Count()>=3;
    internal static bool OnContour(Point2D? point,DocumentRing ring)=>point is not null && Finite(point) &&
        Enumerable.Range(0,ring.Points.Length).Any(i=>OnSegment(point,ring.Points[i],ring.Points[(i+1)%ring.Points.Length]));
    internal static double Distance(Point2D a,Point2D b)=>Math.Sqrt((b.X-a.X)*(b.X-a.X)+(b.Y-a.Y)*(b.Y-a.Y));
    internal static double NativeSpan(DocumentRasterPlacement placement,Point2D a,Point2D b)
    {
        var inverse=placement.NativeToSource.Inverse();
        var dx=b.X-a.X;var dy=b.Y-a.Y;
        // Transform the displacement, not two translated absolute coordinates:
        // cancellation at a translated origin must not round a sub-100 span up to 100.
        var x=inverse.A*dx+inverse.C*dy;var y=inverse.B*dx+inverse.D*dy;
        return Math.Sqrt(x*x+y*y);
    }
    internal static bool Same(Point2D a,Point2D b)=>Distance(a,b)<=Epsilon;
    internal static DocumentRect? Bounds(IEnumerable<Point2D> input)
    {
        var points=input.ToArray();
        if(points.Length<3 || points.Any(p=>!Finite(p))) return null;
        var box=new DocumentRect(points.Min(p=>p.X),points.Min(p=>p.Y),points.Max(p=>p.X),points.Max(p=>p.Y));
        return box.Width>0 && box.Height>0 ? box:null;
    }
    internal static bool Contains(DocumentRect box,Point2D p)=>Finite(p)&&p.X>=box.X0&&p.X<=box.X1&&p.Y>=box.Y0&&p.Y<=box.Y1;
    internal static bool Contains(DocumentRect outer,DocumentRect inner)=>Contains(outer,new Point2D(inner.X0,inner.Y0))&&Contains(outer,new Point2D(inner.X1,inner.Y1));
    internal static bool Overlaps(DocumentRect a,DocumentRect b)=>Math.Min(a.X1,b.X1)>Math.Max(a.X0,b.X0)&&Math.Min(a.Y1,b.Y1)>Math.Max(a.Y0,b.Y0);
    internal static bool OnSegment(Point2D p,Point2D a,Point2D b)
    {
        if(!Finite(p)||!Finite(a)||!Finite(b)) return false;
        var length=Distance(a,b); if(!(length>0)||!double.IsFinite(length)) return Same(p,a);
        var dx=(b.X-a.X)/length; var dy=(b.Y-a.Y)/length;
        var along=(p.X-a.X)*dx+(p.Y-a.Y)*dy;
        return Math.Abs((p.X-a.X)*dy-(p.Y-a.Y)*dx)<=Epsilon && along>=-Epsilon && along<=length+Epsilon;
    }
    internal static Point2D? Intersection(Point2D a,Point2D b,Point2D c,Point2D d)
    {
        var dx=b.X-a.X;var dy=b.Y-a.Y;var ex=d.X-c.X;var ey=d.Y-c.Y;
        var det=dx*ey-dy*ex; if(det==0 || !double.IsFinite(det)) return null;
        var t=((c.X-a.X)*ey-(c.Y-a.Y)*ex)/det;var u=((c.X-a.X)*dy-(c.Y-a.Y)*dx)/det;
        return t>=0&&t<=1&&u>=0&&u<=1?new(a.X+t*dx,a.Y+t*dy):null;
    }
    internal static bool InPolygon(Point2D point,ImmutableArray<Point2D> polygon)
    {
        if(polygon.Length<3||polygon.Any(p=>!Finite(p))||!Finite(point)) return false;
        var inside=false;
        for(int i=0,j=polygon.Length-1;i<polygon.Length;j=i++)
        {
            var a=polygon[j];var b=polygon[i];
            if(OnSegment(point,a,b)) return true;
            if((a.Y>point.Y)!=(b.Y>point.Y) && point.X<(b.X-a.X)*(point.Y-a.Y)/(b.Y-a.Y)+a.X) inside=!inside;
        }
        return inside;
    }
    internal static bool Covers(DocumentRasterPlacement placement,IEnumerable<Point2D> input)
    {
        if(placement.NativeWidth<=0||placement.NativeHeight<=0||placement.ClipPolygon.Length<3) return false;
        try
        {
            var inverse=placement.NativeToSource.Inverse();var native=new DocumentRect(0,0,placement.NativeWidth,placement.NativeHeight);
            return input.All(p=>InPolygon(p,placement.ClipPolygon)&&Contains(native,inverse.Map(p)));
        }
        catch(ArgumentException) {return false;}
    }
    internal static bool CoversSegment(DocumentRasterPlacement placement,Point2D a,Point2D b)
    {
        if(!Covers(placement,[a,b])) return false;
        var points=new List<Point2D>{a,b};
        for(var i=0;i<placement.ClipPolygon.Length;i++)
            if(Intersection(a,b,placement.ClipPolygon[i],placement.ClipPolygon[(i+1)%placement.ClipPolygon.Length]) is {} point) points.Add(point);
        points=points.OrderBy(p=>Distance(a,p)).ToList();
        return Enumerable.Range(1,points.Count-1).All(i=>InPolygon(new((points[i-1].X+points[i].X)/2,(points[i-1].Y+points[i].Y)/2),placement.ClipPolygon));
    }
    /// <summary>Only establishes affine native bounds, never source visibility or an exact clip.</summary>
    internal static bool NativeBoundsCoverSegment(DocumentRasterPlacement placement,Point2D a,Point2D b)
    {
        if(placement.NativeWidth<=0||placement.NativeHeight<=0) return false;
        try
        {
            var inverse=placement.NativeToSource.Inverse();
            var bounds=new DocumentRect(0,0,placement.NativeWidth,placement.NativeHeight);
            return Contains(bounds,inverse.Map(a))&&Contains(bounds,inverse.Map(b));
        }
        catch(ArgumentException) {return false;}
    }
    /// <summary>Conservative manual ownership candidate, including partial overlap.
    /// Empty PDF clips stay unknown; a native bounding envelope is never promoted to visibility.</summary>
    internal static bool PotentialManualCoverage(DocumentRasterPlacement placement,Point2D a,Point2D b,bool allowUnknownPdfClip)
    {
        if(placement.NativeWidth<=0||placement.NativeHeight<=0 ||
            (placement.ClipPolygon.IsEmpty&&!allowUnknownPdfClip) ||
            (!placement.ClipPolygon.IsEmpty && (placement.ClipPolygon.Length<3||placement.ClipPolygon.Any(p=>!Finite(p))))) return false;
        try
        {
            var inverse=placement.NativeToSource.Inverse();
            var na=inverse.Map(a);var nb=inverse.Map(b);
            var bounds=new DocumentRect(0,0,placement.NativeWidth,placement.NativeHeight);
            var fractions=new List<double>{0,1};
            var dx=nb.X-na.X;var dy=nb.Y-na.Y;
            if(dx!=0) {Add((0-na.X)/dx);Add((placement.NativeWidth-na.X)/dx);}
            if(dy!=0) {Add((0-na.Y)/dy);Add((placement.NativeHeight-na.Y)/dy);}
            var sourceDx=b.X-a.X;var sourceDy=b.Y-a.Y;
            for(var i=0;i<placement.ClipPolygon.Length;i++)
                if(Intersection(a,b,placement.ClipPolygon[i],placement.ClipPolygon[(i+1)%placement.ClipPolygon.Length]) is {} intersection)
                    Add(Math.Abs(sourceDx)>=Math.Abs(sourceDy)?(intersection.X-a.X)/sourceDx:(intersection.Y-a.Y)/sourceDy);
            fractions.Sort();
            // Membership changes only at native rectangle/known polygon edges.
            // Endpoints also count: touching ownership is conservatively ambiguous.
            return fractions.Any(PossibleAt) ||
                Enumerable.Range(1,fractions.Count-1).Any(i=>PossibleAt(fractions[i-1]/2+fractions[i]/2));
            void Add(double t) {if(double.IsFinite(t)&&t>=0&&t<=1) fractions.Add(t);}
            bool PossibleAt(double t)=>Contains(bounds,new Point2D(na.X+t*dx,na.Y+t*dy)) &&
                (placement.ClipPolygon.IsEmpty||InPolygon(new(a.X+t*sourceDx,a.Y+t*sourceDy),placement.ClipPolygon));
        }
        catch(ArgumentException) {return false;}
    }
    internal static double MaximumScale(Affine2D matrix)
    {
        var max=new[]{Math.Abs(matrix.A),Math.Abs(matrix.B),Math.Abs(matrix.C),Math.Abs(matrix.D)}.Max();
        var a=matrix.A/max;var b=matrix.B/max;var c=matrix.C/max;var d=matrix.D/max;
        var trace=a*a+b*b+c*c+d*d;var det=a*d-b*c;
        return max*Math.Sqrt((trace+Math.Sqrt(Math.Max(0,trace*trace-4*det*det)))/2);
    }
}
