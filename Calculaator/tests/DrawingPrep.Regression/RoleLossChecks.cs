using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

static class RoleLossChecks {
 public static void Run(Action<bool,string> check) {
  SourceObject Line(string id,params Point2D[] points)=>new(){Id=id,Kind="LINE",Layer="CUT",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Points=points};
  SourceDrawing Drawing(double tail)=>new(){SourcePath="synthetic-selected-tail.dxf",InsUnits=4,Objects=new[]{
   Line("selected-polyline",new(0,0),new(100,0),new(100-tail,tail)),
   Line("right",new(100,0),new(100,50)),Line("top",new(100,50),new(0,50)),Line("left",new(0,50),new(0,0))}};
  var explicitCut=new DrawingRoleSelection{ObjectOverrides=new Dictionary<string,DrawingObjectRole>{{"selected-polyline",DrawingObjectRole.Cut}},ConfirmedOpenCutIds=new HashSet<string>{"selected-polyline"}};
  var selected=DrawingRoleService.AnalyzeAsync(Drawing(.1),explicitCut,"",CancellationToken.None).GetAwaiter().GetResult();
  check(selected.Drawing.Contours.Single().SourceObjectIds.Contains("selected-polyline"),"role loss: selected source still contributes the surviving rectangle edge");
  check(selected.IsBlocked&&selected.Evaluation.Diagnostics.Any(d=>d.Code=="CUT_SOURCE_REMOVED"),"role loss: a partially trimmed explicitly selected CUT object blocks instead of silently losing its tail");
  var batchCut=new DrawingRoleSelection{Rules=new[]{new SourceRoleRule("cut-layer",Layer:"CUT",Role:DrawingObjectRole.Cut)}};
  var selectedByRule=DrawingRoleService.AnalyzeAsync(Drawing(.1),batchCut,"",CancellationToken.None).GetAwaiter().GetResult();
  check(selectedByRule.IsBlocked&&selectedByRule.Evaluation.Diagnostics.Any(d=>d.Code=="CUT_SOURCE_REMOVED"),"role loss: a confirmed batch CUT rule cannot silently lose part of an object");
  var snapped=DrawingRoleService.AnalyzeAsync(Drawing(.001),explicitCut,"",CancellationToken.None).GetAwaiter().GetResult();
  check(snapped.IsBlocked&&snapped.Evaluation.Diagnostics.Any(d=>d.Code=="CUT_SOURCE_REMOVED"),"role loss: a nonzero selected segment lost during endpoint snapping is diagnosed");
  var automatic=DrawingRoleService.AnalyzeAsync(Drawing(.1),new DrawingRoleSelection(),"",CancellationToken.None).GetAwaiter().GetResult();
  check(!automatic.IsBlocked,"role loss: ordinary automatic overshoot cleanup keeps existing behavior");
  var normal=Drawing(0) with {Objects=new[]{Line("bottom",new(0,0),new(100,0)),Line("right",new(100,0),new(100,50)),Line("top",new(100,50),new(0,50)),Line("left",new(0,50),new(0,0)),Line("duplicate",new(0,0),new(100,0))}};
  var duplicate=DrawingRoleService.AnalyzeAsync(normal,new DrawingRoleSelection{Rules=batchCut.Rules},"",CancellationToken.None).GetAwaiter().GetResult();
  check(!duplicate.IsBlocked,"role loss: coincident duplicate CUT edges retain their geometry and do not count as trimmed data");
  var closed=Drawing(0) with {Objects=new[]{new SourceObject{Id="selected-polyline",Layer="CUT",Kind="LWPOLYLINE",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Closed=true,Points=new[]{new Point2D(0,0),new Point2D(100,0),new Point2D(100,50),new Point2D(0,50),new Point2D(0,.001)}}}};
  var closingLoss=DrawingRoleService.AnalyzeAsync(closed,explicitCut,"",CancellationToken.None).GetAwaiter().GetResult();
  check(closingLoss.IsBlocked&&closingLoss.Evaluation.Diagnostics.Any(d=>d.Code=="CUT_SOURCE_REMOVED"),"role loss: selected nonzero closing segment lost to snapping is also diagnosed");
  var known=new SourceObject{Id="known",Layer="CUT",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,EffectiveRgb=0x00ff00,Closed=true,Points=new[]{new Point2D(0,0),new Point2D(100,0),new Point2D(100,50),new Point2D(0,50)}};
  var unknown=new SourceObject{Id="unknown",Layer="UNRESOLVED",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,ColorMode=SourceColorMode.ByBlock,Closed=true,Points=new[]{new Point2D(20,20),new Point2D(30,20),new Point2D(30,30),new Point2D(20,30)}};
  var unknownSource=new SourceDrawing{SourcePath="synthetic-unknown-color.dxf",InsUnits=4,Objects=new[]{known,unknown}};
  var pendingColor=DrawingRoleService.AnalyzeAsync(unknownSource,new DrawingRoleSelection(),"",CancellationToken.None,"en").GetAwaiter().GetResult();
  check(!pendingColor.IsBlocked&&pendingColor.Drawing.Stats.ContainsKey("geometry_review_required"),"unknown color: supported active geometry requires review without blocking manual source-editor acceptance");
  check(pendingColor.Evaluation.Diagnostics.Any(d=>d.Code=="ROLE_COLOR_UNKNOWN"&&d.Severity==ImportSeverity.Warning),"unknown color: unresolved source color is visible as a nonblocking role diagnostic");
  check(pendingColor.Drawing.Stats["geometry_review_reason"].GetString()!.Contains("värv")&&pendingColor.Drawing.Stats["geometry_review_reason_en"].GetString()!.Contains("color"),"unknown color: review reason preserves both Estonian and English copy");
  var excludedColor=DrawingRoleService.AnalyzeAsync(unknownSource,new DrawingRoleSelection{ObjectOverrides=new Dictionary<string,DrawingObjectRole>{{"unknown",DrawingObjectRole.Exclude}}},"",CancellationToken.None).GetAwaiter().GetResult();
  check(!excludedColor.IsBlocked&&!excludedColor.Drawing.Stats.ContainsKey("geometry_review_required"),"unknown color: explicit per-object Exclude resolves unknown role interpretation");
  var layerColor=DrawingRoleService.AnalyzeAsync(unknownSource,new DrawingRoleSelection{Rules=new[]{new SourceRoleRule("layer-cut",Layer:"UNRESOLVED",Role:DrawingObjectRole.Cut)}},"",CancellationToken.None).GetAwaiter().GetResult();
  check(!layerColor.IsBlocked&&!layerColor.Drawing.Stats.ContainsKey("geometry_review_required"),"unknown color: an explicitly applicable layer CUT rule resolves the unknown color");
  var irrelevantColor=DrawingRoleService.AnalyzeAsync(unknownSource,new DrawingRoleSelection{Rules=new[]{new SourceRoleRule("other",Layer:"OTHER",Role:DrawingObjectRole.Cut)}},"",CancellationToken.None).GetAwaiter().GetResult();
  check(irrelevantColor.Drawing.Stats.ContainsKey("geometry_review_required"),"unknown color: unrelated batch-rule reanalysis cannot silently approve an unresolved active color"); }
}
