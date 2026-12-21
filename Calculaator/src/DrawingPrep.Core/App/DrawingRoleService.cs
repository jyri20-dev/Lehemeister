using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

public sealed record DrawingRoleAnalysis
{
    public PreparedDrawing Drawing { get; init; } = new();
    public IReadOnlyList<SourceObject> OpenCuts { get; init; } = Array.Empty<SourceObject>();
    public IReadOnlyList<SourceObject> Engravings { get; init; } = Array.Empty<SourceObject>();
    public SourceRoleEvaluation Evaluation { get; init; } = new();
    public long Revision { get; init; }
    public bool IsBlocked => Evaluation.IsBlocked;
}

/// <summary>Pure role reanalysis; neither source objects nor the host's scale/view confirmations are modified.</summary>
public static class DrawingRoleService
{
    public static Task<DrawingRoleAnalysis> AnalyzeAsync(SourceDrawing source, DrawingRoleSelection selection,
        string workspace, CancellationToken ct, string? language = null)
        => Task.Run(()=>Analyze(source,selection,ct,language),ct);

    /// <summary>One original object cannot be partially omitted by selecting only one of its assembled contours.</summary>
    public static void ValidateSelectedProvenance(PreparedDrawing drawing,string? language=null)
    {
        var selected=drawing.Contours.Where(c=>c.Selected).SelectMany(c=>c.SourceObjectIds).ToHashSet(StringComparer.Ordinal);
        if(drawing.Contours.Where(c=>!c.Selected).SelectMany(c=>c.SourceObjectIds).Any(selected.Contains))
            throw new InvalidOperationException((language??DwgTexts.Language)=="en"
                ?"The same source object belongs to selected and omitted contours. Review source roles again; geometry is not clipped."
                :"Sama algobjekt kuulub nii valitud kui välja jäetud kontuuri. Määra algobjektide otstarve uuesti; jooni ei kärbita.");
    }
    /// <summary>Unknown display color requires a role decision, rather than an automatic usable result. Manual editor confirmation remains possible.</summary>
    public static bool MarkUnknownColorReview(PreparedDrawing drawing,SourceDrawing source,DrawingRoleSelection? selection=null)
    {
        selection??=new DrawingRoleSelection();
        bool unresolved=source.Objects.Any(item=>item.IsVisible&&item.GeometrySupported&&item.EffectiveRgb==null
            &&item.DefaultRole is DrawingObjectRole.Cut or DrawingObjectRole.Engrave
            &&!(selection.ObjectOverrides.TryGetValue(item.Id,out var role)&&role!=DrawingObjectRole.Automatic)
            &&!selection.Rules.Any(rule=>rule.Role!=DrawingObjectRole.Automatic&&rule.Matches(item)));
        if(!unresolved)return false;
        drawing.Stats["geometry_review_required"]=JsonSerializer.SerializeToElement(true);
        AppendReason("geometry_review_reason","Algobjekti kuvavärv on teadmata. Määra lõikuse ja graveeringu otstarbed algjoonise valikus.");
        AppendReason("geometry_review_reason_en","A source object's display color is unknown. Assign cutting and engraving roles in Select source / engraving.");
        return true;
        void AppendReason(string key,string reason)
        {
            string current=drawing.Stats.TryGetValue(key,out var existing)&&existing.ValueKind==JsonValueKind.String?existing.GetString()??"":"";
            if(!current.Contains(reason,StringComparison.Ordinal))drawing.Stats[key]=JsonSerializer.SerializeToElement(current.Length==0?reason:current+Environment.NewLine+reason);
        }
    }
    private static DrawingRoleAnalysis Analyze(SourceDrawing source,DrawingRoleSelection selection,CancellationToken ct,string? language)
    {
        ct.ThrowIfCancellationRequested();
        var evaluation=SourceRoleEvaluator.Evaluate(source,selection);
        var diagnostics=evaluation.Diagnostics.ToList();
        var drawing=new PreparedDrawing {Input=source.SourcePath,Source=source,Hints=source.Hints};
        drawing.Stats["source"]=JsonSerializer.SerializeToElement("dxf-roles");
        drawing.Stats["units_known"]=JsonSerializer.SerializeToElement(source.InsUnits==DxfUnitsDecision.Millimetres);
        drawing.Stats["ins_units"]=JsonSerializer.SerializeToElement(source.InsUnits);
        drawing.Stats["role_revision"]=JsonSerializer.SerializeToElement(selection.Revision);
        var cuts=source.Objects.Where(o=>evaluation.Roles[o.Id]==DrawingObjectRole.Cut&&o.GeometrySupported&&o.Points.Count>=2).ToList();
        var engraving=source.Objects.Where(o=>evaluation.Roles[o.Id]==DrawingObjectRole.Engrave).ToArray();
        var openCuts=new List<SourceObject>();
        if(cuts.Count>0)
        {
            var paths=cuts.Select(o=>
            {
                var path=new DxfPath {Closed=o.Closed,Layer=o.Layer,Kind=o.Kind,SourceObjectIds=new[]{o.Id}};
                path.Points.AddRange(o.Points);return path;
            }).ToList();
            var contours=DxfContourBuilder.Build(paths,ct);
            for(int i=0;i<contours.Rings.Count;i++)
                drawing.Contours.Add(new PreparedContour {Id=i,Parent=-1,Area=Math.Abs(NestGeometry.Area(contours.Rings[i])),Selected=true,
                    Points=contours.Rings[i].ToList(),SourceObjectIds=contours.RingSourceObjectIds[i].ToList()});
            if(contours.Rings.Count==0)
                diagnostics.Add(new(ImportSeverity.Blocking,"ROLE_NO_OUTLINE","Valitud lõikeobjektidest ei teki suletud väliskontuuri. Määra kontuur või paranda lähtejoonis.","The selected cut objects do not form a closed outer boundary. Choose the contour or repair the source drawing."));
            if(contours.Crossings>0)
                diagnostics.Add(new(ImportSeverity.Blocking,"ROLE_CROSSING_CONTOURS","Valitud lõikekontuurid lõikuvad. Kontrolli algjoonist ja objektide otstarvet.","The selected cut contours cross. Check the source drawing and object roles."));
            for(int i=0;i<contours.OpenChains.Count;i++)
            {
                var ids=contours.OpenSourceObjectIds[i];
                var original=ids.Select(id=>cuts.First(o=>o.Id==id)).FirstOrDefault();
                var chain=new SourceObject {Id=ids.Count==1?ids[0]:"open:"+string.Join("|",ids),SourceObjectIds=ids,
                    Layer=original?.Layer??"CUT",EffectiveRgb=original?.EffectiveRgb,Kind="OPEN_CUT",GeometrySupported=true,
                    Closed=false,Points=Array.AsReadOnly(contours.OpenChains[i].ToArray()),DefaultRole=DrawingObjectRole.Cut,SuggestedRole=DrawingObjectRole.Cut};
                openCuts.Add(chain);
                if(ids.Count==0||ids.Any(id=>!selection.ConfirmedOpenCutIds.Contains(id)))
                    diagnostics.Add(new(ImportSeverity.Blocking,"OPEN_CUT_UNCONFIRMED","Avatud lõikerada vajab siselõikena kinnitamist; katkine välispiir ei ole siselõige.","An open cut path must be confirmed as an internal cut; a broken outer boundary is not an internal cut."));
                if(!contours.OpenInside[i])
                    diagnostics.Add(new(ImportSeverity.Blocking,"OPEN_CUT_OUTSIDE","Avatud lõikerada ulatub detaili väliskontuurist välja. Paranda välispiir või määra objekti õige otstarve.","An open cut path extends outside the part outline. Repair the boundary or choose the correct object role."));
            }
            var represented=contours.RingSourceObjectIds.Concat(contours.OpenSourceObjectIds).SelectMany(ids=>ids).ToHashSet(StringComparer.Ordinal);
            bool ExplicitCut(SourceObject item)=>selection.ObjectOverrides.TryGetValue(item.Id,out var role)&&role!=DrawingObjectRole.Automatic
                ?role==DrawingObjectRole.Cut:selection.Rules.Any(r=>r.Role==DrawingObjectRole.Cut&&r.Matches(item));
            if(cuts.Any(o=>ExplicitCut(o)&&(!represented.Contains(o.Id)||contours.RemovedSourceObjectIds.Contains(o.Id))))
                diagnostics.Add(new(ImportSeverity.Blocking,"CUT_SOURCE_REMOVED","Kinnitatud lõikeobjekt või selle osa kadus kontuuride ühendamisel. Kontrolli väga lühikesi või kattuvaid jooni.","A confirmed cut object or part of it disappeared during contour assembly. Check very short or overlapping lines."));
            if(drawing.Contours.Count>0)
            {
                bool framed=DrawingContourSelection.Apply(drawing,source.Hints,language);
                if(!framed&&DrawingContours.Check(drawing.Contours.Where(c=>c.Selected).Select(c=>c.Points),out int touches) is { } problem)
                    diagnostics.Add(new(ImportSeverity.Blocking,"ROLE_INVALID_CONTOURS",problem.Message,problem.Message));
                DrawingContourSelection.UpdateScale(drawing,language);
            }
        }
        else diagnostics.Add(new(ImportSeverity.Blocking,"ROLE_NO_OUTLINE","Vali vähemalt üks lõike väliskontuur.","Choose at least one cut outer boundary."));
        drawing.Stats["candidate_contours"]=JsonSerializer.SerializeToElement(drawing.Contours.Count);
        drawing.Stats["warnings"]=JsonSerializer.SerializeToElement(source.Diagnostics.Concat(diagnostics).Where(d=>d.Severity>=ImportSeverity.Warning).Select(d=>d.Text(language)).Distinct().ToArray());
        MarkUnknownColorReview(drawing,source,selection);
        return new DrawingRoleAnalysis {Drawing=drawing,OpenCuts=openCuts.AsReadOnly(),Engravings=Array.AsReadOnly(engraving),
            Evaluation=evaluation with {Diagnostics=diagnostics.AsReadOnly()},Revision=selection.Revision};
    }
}
