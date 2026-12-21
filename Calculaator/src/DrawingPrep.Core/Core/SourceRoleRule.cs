namespace FinestSteelCalculator.Core.Models;

/// <summary>Explicitly confirmed rule, scoped to a host-owned batch. Null conditions are unconstrained.</summary>
public sealed record SourceRoleRule(string Id, string? Layer = null, int? Rgb = null,
    string? Linetype = null, string? EntityType = null, DrawingObjectRole Role = DrawingObjectRole.Automatic)
{
    public bool Matches(SourceObject item) =>
        (Layer == null || string.Equals(Layer, item.Layer, StringComparison.OrdinalIgnoreCase)) &&
        (Rgb == null || item.EffectiveRgb == Rgb) &&
        (Linetype == null || string.Equals(Linetype, item.Linetype, StringComparison.OrdinalIgnoreCase)) &&
        (EntityType == null || string.Equals(EntityType, item.Kind, StringComparison.OrdinalIgnoreCase));
}

public sealed record DrawingRoleSelection
{
    public long Revision { get; init; }
    public IReadOnlyList<SourceRoleRule> Rules { get; init; } = Array.Empty<SourceRoleRule>();
    public IReadOnlyDictionary<string, DrawingObjectRole> ObjectOverrides { get; init; } = new Dictionary<string, DrawingObjectRole>();
    public IReadOnlySet<string> ConfirmedOpenCutIds { get; init; } = new HashSet<string>();
}

public sealed record SourceRoleEvaluation
{
    public IReadOnlyDictionary<string, DrawingObjectRole> Roles { get; init; } = new Dictionary<string, DrawingObjectRole>();
    public IReadOnlyList<string> Conflicts { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ImportDiagnostic> Diagnostics { get; init; } = Array.Empty<ImportDiagnostic>();
    public bool IsBlocked => Conflicts.Count > 0 || Diagnostics.Any(d => d.Severity == ImportSeverity.Blocking);
}

public static class SourceRoleEvaluator
{
    public static SourceRoleEvaluation Evaluate(SourceDrawing source, DrawingRoleSelection selection)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(selection);
        var roles=new Dictionary<string,DrawingObjectRole>(StringComparer.Ordinal);
        var conflicts=new List<string>(); var diagnostics=source.Diagnostics.Where(d=>d.Severity==ImportSeverity.Blocking).ToList();
        var ids=source.Objects.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        foreach(string id in selection.ObjectOverrides.Keys.Concat(selection.ConfirmedOpenCutIds).Distinct())
            if(!ids.Contains(id))diagnostics.Add(new(ImportSeverity.Blocking,"ROLE_STALE_OBJECT","Valik viitab algjoonises puuduvale objektile. Ava joonis uuesti.","The selection refers to an object missing from the source drawing. Reopen the drawing."));
        foreach(var item in source.Objects)
        {
            var role=item.DefaultRole;
            bool manual=selection.ObjectOverrides.TryGetValue(item.Id,out var chosen)&&chosen!=DrawingObjectRole.Automatic;
            if(manual)role=chosen;
            else
            {
                var matching=selection.Rules.Where(r=>r.Role!=DrawingObjectRole.Automatic&&r.Matches(item)).Select(r=>r.Role).Distinct().ToList();
                if(matching.Count>1)
                {
                    conflicts.Add(item.Id);role=DrawingObjectRole.Automatic;
                    diagnostics.Add(new(ImportSeverity.Blocking,"ROLE_CONFLICT",$"Objektil {item.Id} on vastuolulised komplektireeglid.",$"Object {item.Id} matches conflicting batch rules."));
                }
                else if(matching.Count==1)role=matching[0];
            }
            if(!item.IsVisible)
            {
                if(manual&&role is DrawingObjectRole.Cut or DrawingObjectRole.Engrave)
                    diagnostics.Add(new(ImportSeverity.Blocking,"ROLE_HIDDEN","Peidetud objekti ei saa lõikeks või graveeringuks kinnitada. Muuda lähtejoonise nähtavust.","A hidden object cannot be confirmed as cut or engraving. Change its visibility in the source drawing."));
                role=DrawingObjectRole.Exclude;
            }
            if(role is DrawingObjectRole.Cut or DrawingObjectRole.Engrave)
            {
                if(!item.GeometrySupported||item.Points.Count<2||item.Points.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y)))
                    diagnostics.Add(new(ImportSeverity.Blocking,"ROLE_UNSUPPORTED",$"Objekti {item.Kind} ({item.Id}) valitud geomeetriat ei saa eksportida. Vali „Jäta välja” või paranda lähtejoonis.",$"The selected {item.Kind} object ({item.Id}) cannot be exported. Choose Exclude or repair the source drawing."));
                if(item.EffectiveRgb==null)
                    diagnostics.Add(new(ImportSeverity.Warning,"ROLE_COLOR_UNKNOWN","Objekti kuvavärv on teadmata; kontrolli joonte otstarvet.","The object display color is unknown; check its cutting or engraving role."));
            }
            roles[item.Id]=role;
        }
        return new SourceRoleEvaluation {Roles=new System.Collections.ObjectModel.ReadOnlyDictionary<string,DrawingObjectRole>(roles),Conflicts=conflicts.AsReadOnly(),Diagnostics=diagnostics.AsReadOnly()};
    }
}
