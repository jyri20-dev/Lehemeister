using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

public sealed class DocumentPartGeometry
{
    /// <summary>Checks explicit document roles before the legacy contour normalizer can drop rings or infer islands.</summary>
    public IReadOnlyList<string> Validate(DocumentPartDraft draft, bool requireThickness = true)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var errors = new List<string>();
        if (draft.Metadata is null) errors.Add("Document metadata is required.");
        else errors.AddRange(new DocumentMetadataService().Validate(draft.Metadata, requireThickness));
        if (string.IsNullOrWhiteSpace(draft.Id) || string.IsNullOrWhiteSpace(draft.PageId) || string.IsNullOrWhiteSpace(draft.ViewId)
            || string.IsNullOrWhiteSpace(draft.SourceSha256) || string.IsNullOrWhiteSpace(draft.SourceStateFingerprint))
            errors.Add("Document part, view and source provenance are required.");
        if (!draft.Constraints.IsDefaultOrEmpty) errors.Add("Resolve all blocking view constraints before export: "+string.Join(", ",draft.Constraints));

        var calibration=draft.Calibration;
        double scale=calibration?.Decision.MmPerSourceUnit ?? double.NaN;
        if (calibration is null || !calibration.OperatorConfirmed || calibration.Decision.Status!=DocumentScaleStatus.Suggested)
            errors.Add("An operator-confirmed, usable calibration decision is required.");
        if (!double.IsFinite(scale) || scale<=0) errors.Add("Calibration scale must be positive and finite.");
        if (calibration is not null)
        {
            if (calibration.Decision.MinScale is double min && (!double.IsFinite(min) || min<=0 || scale<min)) errors.Add("Scale is outside its valid lower bound.");
            if (calibration.Decision.MaxScale is double max && (!double.IsFinite(max) || max<=0 || scale>max)) errors.Add("Scale is outside its valid upper bound.");
        }

        var rings = new List<DocumentRing>();
        if (draft.Outer is not { } outer) errors.Add("Choose one outer ring.");
        else
        {
            if (outer.Role!=DocumentRingRole.Outer) errors.Add("The outer slot must have the Outer role.");
            rings.Add(outer);
        }
        if (!draft.HoleCandidates.IsDefault)
            foreach(var hole in draft.HoleCandidates)
            {
                if (hole.Role==DocumentRingRole.Exclude) continue;
                if (hole.Role!=DocumentRingRole.Hole) errors.Add("Resolve candidate role: "+hole.Id);
                rings.Add(hole);
            }
        if (rings.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=rings.Count || rings.Any(r=>string.IsNullOrWhiteSpace(r.Id))) errors.Add("Included rings need unique nonempty ids.");
        foreach(var ring in rings)
        {
            if (!ring.Closed) errors.Add("Ring is explicitly open: "+ring.Id);
            if (ring.Points.IsDefaultOrEmpty || ring.Points.Any(p=>p is null || !double.IsFinite(p.X) || !double.IsFinite(p.Y)))
            { errors.Add("Ring has no finite coordinate sequence: "+ring.Id); continue; }
            var vertices=Vertices(ring);
            if (vertices.Count<3 || vertices.Distinct().Count()<3) errors.Add("Ring needs at least three distinct vertices: "+ring.Id);
            for(int i=0;i<vertices.Count;i++)
            {
                var a=vertices[i]; var b=vertices[(i+1)%vertices.Count];
                if (Math.Abs(a.X-b.X)<=1e-9 && Math.Abs(a.Y-b.Y)<=1e-9) {errors.Add("Ring has a collapsing edge: "+ring.Id);break;}
            }
        }
        // Never ask legacy code to normalize malformed inputs: it intentionally drops short rings.
        if (errors.Count==0)
        {
            var geometry=rings.Select(Vertices).ToList();
            var problem=DrawingContours.Check(geometry,out _);
            if (problem is not null) errors.Add(problem.Message);
            else
            {
                for(int i=1;i<geometry.Count;i++)
                {
                    if (!DrawingContours.RingInside(geometry[0],geometry[i])) errors.Add("Hole does not belong to the selected outer: "+rings[i].Id);
                    for(int j=1;j<i;j++)
                        if (DrawingContours.RingInside(geometry[j],geometry[i]) || DrawingContours.RingInside(geometry[i],geometry[j]))
                            errors.Add("Nested holes would introduce a separate material island.");
                }
                double minX=geometry[0].Min(p=>p.X), maxX=geometry[0].Max(p=>p.X);
                double minY=geometry[0].Min(p=>p.Y), maxY=geometry[0].Max(p=>p.Y);
                if (!double.IsFinite((maxX-minX)*scale) || (maxX-minX)*scale<=0 || !double.IsFinite((maxY-minY)*scale) || (maxY-minY)*scale<=0
                    || geometry.SelectMany(r=>r).Any(p=>!double.IsFinite((p.X-minX)*scale) || !double.IsFinite((maxY-p.Y)*scale)))
                    errors.Add("Calibrated coordinates or dimensions are not finite and positive.");
            }
        }
        // Fingerprinting rejects non-finite JSON numbers. Return validation errors for those, never an accidental serialization exception.
        try
        {
            if (calibration is not null && !calibration.IsCurrent(draft)) errors.Add("Calibration is stale for the current document evidence.");
            if (!draft.HasValidConfirmation) errors.Add("Final operator confirmation must match this part revision and complete state.");
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        { errors.Add("Document state cannot be fingerprinted; correct invalid values before confirmation."); }
        return errors;
    }

    /// <param name="requireThickness">false ainult „Paksuseta” DXF-i jaoks (paksus 0); kalkulatsiooni detail nõuab paksust.</param>
    public Part MakeConfirmedPart(DocumentPartDraft draft, bool requireThickness = true)
    {
        var errors=Validate(draft, requireThickness);
        if (errors.Count>0) throw new InvalidOperationException(string.Join(Environment.NewLine,errors));
        var selected=new[] {draft.Outer!}.Concat(draft.HoleCandidates.Where(r=>r.Role==DocumentRingRole.Hole)).ToArray();
        // Canonical source Y points down. Exactly one reflection into CAD Y-up precedes the legacy translation and scale.
        var cad=selected.Select(r=>Vertices(r).Select(p=>new Point2D(p.X,-p.Y)).ToList()).ToList();
        double canonicalXSpan=draft.Outer!.Points.Max(p=>p.X)-draft.Outer.Points.Min(p=>p.X);
        double scale=draft.Calibration!.Decision.MmPerSourceUnit!.Value;
        var parts=DrawingContours.MakeParts(cad,canonicalXSpan*scale,draft.Metadata.Name);
        if (parts.Count!=1 || parts[0].Outlines.Count!=selected.Length || parts[0].Outlines.Sum(r=>r.Count)!=cad.Sum(r=>r.Count))
            throw new InvalidOperationException("Confirmed document geometry must produce exactly one part with every included ring intact.");
        var part=parts[0];
        part.Name=draft.Metadata.Name.Normalize(NormalizationForm.FormC).Trim();
        part.ThicknessMm=draft.Metadata.ThicknessMm ?? 0;
        part.Quantity=draft.Metadata.Quantity ?? 1;
        // A literal document material is provenance; machine material lookup belongs to an explicit operator choice.
        part.SourceMeta["quantity_was_provided"]=draft.Metadata.Quantity.HasValue;
        part.SourceMeta["document_quantity"]=draft.Metadata.Quantity is int q ? q : null!;
        part.SourceMeta["document_metadata"]=draft.Metadata with {Name=part.Name,Material=draft.Metadata.Material?.Normalize(NormalizationForm.FormC)};
        part.SourceMeta["document_part_id"]=draft.Id;
        part.SourceMeta["document_page_id"]=draft.PageId;
        part.SourceMeta["document_view_id"]=draft.ViewId;
        part.SourceMeta["document_revision"]=draft.Revision;
        part.SourceMeta["document_source_sha256"]=draft.SourceSha256;
        part.SourceMeta["document_source_state_fingerprint"]=draft.SourceStateFingerprint;
        part.SourceMeta["document_state_fingerprint"]=draft.Confirmation!.StateFingerprint;
        part.SourceMeta["document_calibration"]=draft.Calibration;
        part.SourceMeta["document_source_unit"]=draft.SourceUnit.ToString();
        part.SourceMeta["document_mm_per_source_unit"]=scale;
        return part;
    }

    private static List<Point2D> Vertices(DocumentRing ring)
    {
        var points=ring.Points.ToList();
        // Both explicit duplicate-endpoint and closed-flag representations are valid; no near point repair is performed.
        if (points.Count>1 && points[0]==points[^1]) points.RemoveAt(points.Count-1);
        return points;
    }
}
