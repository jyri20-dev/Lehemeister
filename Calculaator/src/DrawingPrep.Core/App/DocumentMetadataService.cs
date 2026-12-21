using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

public sealed class DocumentMetadataService
{
    private enum Field { Name, Designation, Thickness, Quantity, Material }
    private sealed record Box(DocumentTextSpan Span, DocumentRect Bounds, bool Unique);
    private sealed record LabelledField(Box Box, Field Field, string Value);
    private sealed record Association(LabelledField Label, List<Box> Values);
    private sealed record Candidate(string? Value, string[] Ids, string Reason);
    private static readonly (Field Field, string Names)[] LabelNames =
    [
        (Field.Name, "nimetus|nimi|detaili nimi|joonise nimi|name|part name|drawing name"),
        (Field.Designation, "tähis|joonise nr\\.?|joonisenumber|designation|drawing (?:no\\.?|number)|part (?:no\\.?|number)"),
        (Field.Thickness, "paksus|thickness|thk|t"),
        (Field.Quantity, "kogus|quantity|qty|tk|pcs"),
        (Field.Material, "materjal|material")
    ];
    private static readonly (Field Field, Regex Pattern)[] Labels = LabelNames.Select(l=>(l.Field,Label(l.Names))).ToArray();
    private static readonly Regex ExplicitLabelStart = new("(?<![\\p{L}\\p{N}])(?:"+string.Join("|",LabelNames.Select(l=>l.Names))+")\\s*[:=]\\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static Regex Label(string labels) => new("^(?:"+labels+")(?:\\s*[:=]\\s*|\\s+|$)(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Thickness = new("^([0-9]+(?:[.,][0-9]+)?)\\s*(?:mm)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Quantity = new("^([0-9]+)\\s*(?:tk|pcs?\\.?|pieces?)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex UnitQuantity = new("^[0-9]+\\s*(?:tk|pcs?\\.?|pieces?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex WeakQuantity = new("^[0-9]+\\s*fk$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Produces reviewable suggestions only; never edits or confirms the draft.</summary>
    public DocumentMetadataSuggestions Suggest(DocumentPage page, DocumentPartDraft draft, IReadOnlyList<DocumentTextSpan> text)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(text);
        var candidates = Enum.GetValues<Field>().ToDictionary(f => f, _ => new List<Candidate>());
        if (page.Id != draft.PageId || page.SourceSha256 != draft.SourceSha256 || !Valid(draft.WorkArea))
            return Empty("Page/source or work-area association is unavailable; enter metadata manually.");

        var boxes = new List<Box>();
        foreach (var span in text)
        {
            if (span is null) continue;
            if (!Bounds(span, out var bounds))
            {
                foreach(var field in ReadFields(Normalize(span.OriginalText)))
                    candidates[field.Field].Add(new(null,[span.Id],"Text has no valid source-space box; ownership is unknown."));
                continue;
            }
            // A box must be wholly in this draft, not merely nearest to its outline.
            if (!Contains(draft.WorkArea,bounds)) continue;
            bool unique = !page.ViewProposals.Concat(draft.EstablishedViews).Any(v => v.IsEstablished && v.Id != draft.ViewId && Overlaps(v.WorkArea,bounds));
            boxes.Add(new(span,bounds,unique));
        }

        var labels=boxes.SelectMany(box=>ReadFields(Normalize(box.Span.OriginalText)).Select(f=>new LabelledField(box,f.Field,f.Value))).ToList();
        var unlabelled=boxes.Where(box=>!labels.Any(label=>ReferenceEquals(label.Box,box))).ToList();
        // Establish both directions before suggesting anything: a unique value for a label is insufficient
        // when another label can claim that same unlabelled occurrence.
        var associations=labels.Where(label=>label.Value.Length==0).Select(label=>new Association(label,
            unlabelled.Where(value=>Adjacent(label.Box.Bounds,value.Bounds) && CanBeValue(label.Field,Normalize(value.Span.OriginalText))).ToList())).ToList();
        foreach(var label in labels)
        {
            var box=label.Box;
            var field=label.Field;
            if (!box.Unique)
            {
                candidates[field].Add(new(null,[box.Span.Id],"Box overlaps another view; field ownership is ambiguous."));
                continue;
            }
            if (label.Value.Length>0)
            {
                // Separate labelled occurrences may legitimately share their source span ID.
                candidates[field].Add(new(Parse(field,label.Value),[box.Span.Id],"Explicit field label within the draft work area; value requires operator review."));
                continue;
            }
            var associated=associations.Single(a=>ReferenceEquals(a.Label,label)).Values;
            var competing=associations.Where(a=>!ReferenceEquals(a.Label,label) && a.Values.Any(value=>associated.Contains(value))).Select(a=>a.Label).ToList();
            if (competing.Count>0)
                candidates[field].Add(new(null,new[] {box.Span.Id}.Concat(associated.Select(b=>b.Span.Id)).Concat(competing.Select(c=>c.Box.Span.Id)).Distinct(StringComparer.Ordinal).ToArray(),"Value-box ownership is ambiguous: competing labels claim the same unlabelled occurrence."));
            else if (associated.Count==1 && associated[0].Unique)
                candidates[field].Add(new(Parse(field,Normalize(associated[0].Span.OriginalText)),[box.Span.Id,associated[0].Span.Id],"Label and value boxes are adjacent on the same row or directly below, exclusively in this view."));
            else
                candidates[field].Add(new(null,new[] {box.Span.Id}.Concat(associated.Select(b=>b.Span.Id)).ToArray(),"Label has no unique adjacent value; no nearest unrelated number was selected."));
        }
        bool hasQuantityLabel=labels.Any(label=>label.Field==Field.Quantity);
        foreach(var box in unlabelled)
        {
            string original=Normalize(box.Span.OriginalText);
            if (WeakQuantity.IsMatch(original))
                candidates[Field.Quantity].Add(new(null,[box.Span.Id],"OCR quantity token is ambiguous (fk/tk); operator reread is required."));
            else if (UnitQuantity.IsMatch(original) && !hasQuantityLabel)
                candidates[Field.Quantity].Add(new(box.Unique ? Parse(Field.Quantity,original) : null,[box.Span.Id],"Explicit quantity-unit token in this view; operator review is required."));
        }

        var name = Resolve(candidates[Field.Name].Count > 0 ? candidates[Field.Name] : candidates[Field.Designation]);
        var thickness = Resolve(candidates[Field.Thickness]);
        var quantity = Resolve(candidates[Field.Quantity]);
        var material = Resolve(candidates[Field.Material]);
        return new()
        {
            Values = new(name.Value ?? "", Number(thickness.Value), Integer(quantity.Value), material.Value),
            NameEvidence=name.Evidence, ThicknessEvidence=thickness.Evidence, QuantityEvidence=quantity.Evidence, MaterialEvidence=material.Evidence
        };
    }

    /// <param name="requireThickness">false = kinnitus ja „Paksuseta” DXF (Jüri 11); kalkulatsioon ja tootmine nõuavad paksust.</param>
    public IReadOnlyList<string> Validate(DocumentPartMetadata metadata, bool requireThickness = true)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(metadata.Name)) errors.Add("Enter a drawing name.");
        if (metadata.ThicknessMm is double t ? !double.IsFinite(t) || t <= 0 : requireThickness) errors.Add("Enter a positive finite thickness in mm.");
        if (metadata.Quantity is int q && q <= 0) errors.Add("Provided quantity must be a positive integer.");
        return errors;
    }

    private static string Normalize(string? text) => (text ?? "").Normalize(NormalizationForm.FormC).Trim();
    private static bool TryField(string text, out Field field, out string value)
    {
        foreach (var label in Labels)
        {
            var match=label.Pattern.Match(text);
            if (match.Success) { field=label.Field; value=Normalize(match.Groups[1].Value); return true; }
        }
        field=default; value=""; return false;
    }
    private static IReadOnlyList<(Field Field,string Value)> ReadFields(string text)
    {
        var markers=ExplicitLabelStart.Matches(text);
        if (markers.Count<2 || markers[0].Index!=0)
            return TryField(text,out var field,out var value) ? [(field,value)] : [];
        var fields=new List<(Field Field,string Value)>();
        for(int i=0;i<markers.Count;i++)
        {
            int end=i+1<markers.Count ? markers[i+1].Index : text.Length;
            string occurrence=text[markers[i].Index..end].TrimEnd(' ','\t','\r','\n',';','|');
            if (TryField(occurrence,out var field,out var value)) fields.Add((field,value));
        }
        return fields;
    }
    private static bool CanBeValue(Field field,string text) => Parse(field,text) is not null || field==Field.Quantity && WeakQuantity.IsMatch(text);
    private static string? Parse(Field field,string text)
    {
        if (text.Length==0) return null;
        if (field==Field.Thickness)
        {
            var match=Thickness.Match(text);
            return match.Success && Number(match.Groups[1].Value.Replace(',','.')) is double n && n>0 ? n.ToString("R",CultureInfo.InvariantCulture) : null;
        }
        if (field==Field.Quantity)
        {
            var match=Quantity.Match(text);
            return match.Success && Integer(match.Groups[1].Value) is int n && n>0 ? n.ToString(CultureInfo.InvariantCulture) : null;
        }
        return text;
    }
    private static double? Number(string? text) => double.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double n) && double.IsFinite(n) ? n : null;
    private static int? Integer(string? text) => int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int n) ? n : null;
    private static (string? Value,DocumentFieldEvidence Evidence) Resolve(List<Candidate> candidates)
    {
        var values=candidates.Select(c=>c.Value).Distinct(StringComparer.Ordinal).ToArray();
        bool unambiguous=values.Length==1 && values[0] is not null;
        return (unambiguous ? values[0] : null,new()
        {
            SourceIds=candidates.SelectMany(c=>c.Ids).Distinct(StringComparer.Ordinal).ToImmutableArray(),
            Reasons=candidates.Select(c=>c.Reason).Distinct(StringComparer.Ordinal).Append(unambiguous ? "Suggestion is not operator confirmation." : candidates.Count==0 ? "No associated field; manual entry is available." : "Unresolved or conflicting field values; operator selection is required.").ToImmutableArray()
        });
    }
    private static DocumentMetadataSuggestions Empty(string reason)
    {
        var evidence=new DocumentFieldEvidence {Reasons=[reason]};
        return new() {NameEvidence=evidence,ThicknessEvidence=evidence,QuantityEvidence=evidence,MaterialEvidence=evidence};
    }
    private static bool Bounds(DocumentTextSpan span,out DocumentRect bounds)
    {
        bounds=default;
        if (span.Quad.IsDefaultOrEmpty || span.Quad.Length!=4 || span.Quad.Any(p=>p is null || !double.IsFinite(p.X) || !double.IsFinite(p.Y))) return false;
        bounds=new(span.Quad.Min(p=>p.X),span.Quad.Min(p=>p.Y),span.Quad.Max(p=>p.X),span.Quad.Max(p=>p.Y));
        return Valid(bounds);
    }
    private static bool Valid(DocumentRect b)=>double.IsFinite(b.X0) && double.IsFinite(b.Y0) && double.IsFinite(b.X1) && double.IsFinite(b.Y1) && b.Width>0 && b.Height>0;
    private static bool Contains(DocumentRect area,DocumentRect box)=>box.X0>=area.X0 && box.X1<=area.X1 && box.Y0>=area.Y0 && box.Y1<=area.Y1;
    private static bool Overlaps(DocumentRect area,DocumentRect box)=>area.X0<box.X1 && area.X1>box.X0 && area.Y0<box.Y1 && area.Y1>box.Y0;
    private static bool Adjacent(DocumentRect label,DocumentRect value)
    {
        double h=Math.Max(label.Height,value.Height);
        bool row=Math.Min(label.Y1,value.Y1)-Math.Max(label.Y0,value.Y0)>=Math.Min(label.Height,value.Height)*.5
            && value.X0>=label.X1 && value.X0-label.X1<=3*h;
        bool below=value.Y0>=label.Y1 && value.Y0-label.Y1<=h*1.5 && Math.Abs(value.X0-label.X0)<=h*.5;
        return row || below;
    }
}
