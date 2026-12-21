using System.Windows;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
static class DrawingRoleSessionSmoke {
public static void Run(Action<bool,string> check) {
 SourceDrawing Source(string path,string hash="a")=>new() {SourcePath=path,ContentHash=hash,InsUnits=4,Objects=new[] {new SourceObject {Id="cut",Layer="0",EffectiveRgb=0x00ff00,GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Points=new[]{new Point2D(10,10),new Point2D(110,10),new Point2D(110,60),new Point2D(10,60)},Closed=true},new SourceObject {Id="mark",Layer="0",EffectiveRgb=0xffff00,GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Points=new[]{new Point2D(20,20),new Point2D(30,30)}}}};
 var s=new DrawingRoleSession();s.StartBatch(new[]{"a.dxf","b.dxf"});s.Register(Source("a.dxf"));s.Register(Source("b.dxf"));
 var before=s.Revision;s.EditObjects("a.dxf",new[]{"mark"},DrawingObjectRole.Engrave);
 check(s.Revision>before&&s.SelectionFor("a.dxf").ObjectOverrides["mark"]==DrawingObjectRole.Engrave,"session: object role edit is revisioned");
 check(s.SelectionFor("b.dxf").ObjectOverrides.Count==0,"session: per-file override never transfers to another drawing");
 var revision=s.Revision;var rule=new SourceRoleRule("yellow",Layer:"0",Rgb:0xffff00,Role:DrawingObjectRole.Engrave);
 check(s.PreviewRule(rule).Count==2,"session: rule preview counts matching currently loaded files");
 s.ApplyRule(rule,new[]{"a.dxf","b.dxf"});
 check(s.SelectionFor("b.dxf").Rules.Count==1&&!s.IsCurrent("a.dxf",revision),"session: batch rule invalidates an older analysis revision");
 s.SetWorkArea("a.dxf",new Rect(0,0,120,80));check(s.WorkAreaFor("b.dxf")==null,"session: work area never transfers with role rule");
 s.Register(Source("c.dxf"));check(s.SelectionFor("c.dxf").Rules.Count==0,"session: later-added file needs separate rule applicability confirmation");
 s.EditObjects("b.dxf",new[]{"mark"},DrawingObjectRole.Exclude);check(s.Undo(),"session: role edits are undoable");
 check(!s.SelectionFor("b.dxf").ObjectOverrides.ContainsKey("mark"),"session: undo restores previous per-file roles");
 check(s.Redo()&&s.SelectionFor("b.dxf").ObjectOverrides["mark"]==DrawingObjectRole.Exclude,"session: redo restores explicit edit");
 s.StartBatch(new[]{"next.dxf"});s.Register(Source("next.dxf"));check(s.Rules.Count==0&&s.SelectionFor("next.dxf").ObjectOverrides.Count==0,"session: new batch clears prior rules and object edits");
 s.EditObjects("next.dxf",new[]{"mark"},DrawingObjectRole.Cut);check(s.SelectionFor("next.dxf").ConfirmedOpenCutIds.Contains("mark"),"session: explicitly chosen open cut has explicit confirmation");
 s.Register(Source("next.dxf","changed"));check(s.SelectionFor("next.dxf").ObjectOverrides.Count==0,"session: replaced source invalidates old object identities and edits");
 var frame=Source("area.dxf") with {Objects=new[]{new SourceObject {Id="frame",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Closed=true,Points=new[]{new Point2D(-100,-100),new Point2D(200,-100),new Point2D(200,200),new Point2D(-100,200)}},new SourceObject {Id="part",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Closed=true,Points=new[]{new Point2D(10,10),new Point2D(90,10),new Point2D(90,50),new Point2D(10,50)}}}};
 s.StartBatch(new[]{frame.SourcePath});s.Register(frame);s.SetWorkArea(frame.SourcePath,new Rect(0,0,100,60));
 check(s.SelectionFor(frame.SourcePath).ObjectOverrides.GetValueOrDefault("frame")==DrawingObjectRole.Exclude,"session: enclosing paper frame outside area is excluded without clipping");
 check(s.BoundaryCrossings(frame.SourcePath).Count==0,"session: enclosing frame does not falsely cross work-area strokes");
 bool rejected=false;try{s.EditObjects(frame.SourcePath,new[]{"part","missing"},DrawingObjectRole.Engrave);}catch(ArgumentException){rejected=true;}
 check(rejected&&!s.SelectionFor(frame.SourcePath).ObjectOverrides.ContainsKey("part"),"session: invalid object list does not partially apply edits");
 s.StartBatch(Enumerable.Range(0,20).Select(i=>$"cache-{i}.dxf"));for(int i=0;i<20;i++)s.Register(Source($"cache-{i}.dxf"));
 check(s.SourceFor("cache-0.dxf")==null&&s.SourceFor("cache-19.dxf")!=null,"session: full source geometry cache has a bounded lifetime");
 check(s.PreviewRule(new SourceRoleRule("cache-color",Rgb:0xffff00,Role:DrawingObjectRole.Engrave)).Count==20,"session: rule preview metadata survives source geometry eviction");
 check(s.CachedSourceCount==DrawingRoleSession.SourceCacheCapacity&&s.SourceHashFor("cache-0.dxf")=="a","session: only twelve full sources are retained while evicted original hashes remain available");
 var replacement=new DrawingRoleSession();replacement.StartBatch(new[]{"old-rule.dxf","new-rule.dxf"});replacement.Register(Source("old-rule.dxf"));replacement.Register(Source("new-rule.dxf"));
 replacement.ApplyRule(new SourceRoleRule("same",Rgb:0xffff00,Role:DrawingObjectRole.Engrave),new[]{"old-rule.dxf"});long oldRevision=replacement.SelectionFor("old-rule.dxf").Revision;
 IReadOnlyList<string> invalidated=Array.Empty<string>();replacement.Changed+=(_,args)=>invalidated=args.Files;
 replacement.ApplyRule(new SourceRoleRule("same",Rgb:0xffff00,Role:DrawingObjectRole.Exclude),new[]{"new-rule.dxf"});
 check(!replacement.IsCurrent("old-rule.dxf",oldRevision)&&replacement.SelectionFor("old-rule.dxf").Rules.Count==0&&replacement.SelectionFor("new-rule.dxf").Rules.Count==1,"session: replacing a rule ID removes its old scope and invalidates old confirmations");
 check(invalidated.Count==2,"session: replacement rule notifies both the old and new scope");
 var retained=new DrawingRoleSession();retained.StartBatch(new[]{"retained.dxf"});retained.Register(Source("retained.dxf"));retained.EditObjects("retained.dxf",new[]{"mark"},DrawingObjectRole.Engrave);retained.SetWorkArea("retained.dxf",new Rect(0,0,120,80));
 retained.ApplyRule(new SourceRoleRule("retained-rule",Rgb:0xffff00,Role:DrawingObjectRole.Engrave),new[]{"retained.dxf"});
 for(int i=0;i<20;i++)retained.Register(Source($"evict-{i}.dxf"));
 check(retained.SourceFor("retained.dxf")==null,"session: registered metadata survives eviction of a source with manual edits");
 retained.Register(Source("retained.dxf","changed-after-eviction"));
 check(retained.SelectionFor("retained.dxf").ObjectOverrides.Count==0&&retained.SelectionFor("retained.dxf").Rules.Count==0&&retained.WorkAreaFor("retained.dxf")==null,"session: source hash change invalidates edits, scope and rule applicability after eviction");
 retained.Undo();check(retained.SelectionFor("retained.dxf").ObjectOverrides.Count==0,"session: undo cannot restore controls from a replaced source hash");
 var snapshots=new DrawingRoleSession();snapshots.StartBatch(new[]{"history.dxf"});
 WeakReference history=RegisterHistory(snapshots);
 for(int i=0;i<20;i++)snapshots.Register(Source($"history-evict-{i}.dxf"));
 GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
 check(!history.IsAlive,"session: undo snapshots do not retain evicted full source geometry");
 SourceObject RectObject(string id,double x,double y,double width,double height)=>new(){Id=id,Layer="0",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Closed=true,EffectiveRgb=0x00ff00,Points=new[]{new Point2D(x,y),new Point2D(x+width,y),new Point2D(x+width,y+height),new Point2D(x,y+height)}};
 var plate=RectObject("plate",10,10,100,50);var engraving=new SourceObject{Id="engraving",Layer="0",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,EffectiveRgb=0xffff00,Points=new[]{new Point2D(20,20),new Point2D(40,20)}};
 var helper=new SourceObject{Id="helper",Layer="0",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Points=new[]{new Point2D(200,10),new Point2D(200,90)}};
 var sheet=new SourceDrawing{SourcePath="scope-sheet.dxf",ContentHash="sheet",InsUnits=4,Objects=new[]{plate,engraving,RectObject("annotation-a",250,0,100,100),RectObject("annotation-b",300,50,100,100),helper}};
 var scoped=new DrawingRoleSession();scoped.StartBatch(new[]{sheet.SourcePath});scoped.Register(sheet);scoped.ApplyRule(new SourceRoleRule("scope-yellow",Rgb:0xffff00,Role:DrawingObjectRole.Engrave),new[]{sheet.SourcePath});
 var beforeScope=DrawingRoleService.AnalyzeAsync(sheet,scoped.SelectionFor(sheet.SourcePath),"",CancellationToken.None).GetAwaiter().GetResult();
 check(beforeScope.IsBlocked,"session: technical sheet source includes distant crossing/open geometry before view choice");
 scoped.SetViewScope(sheet.SourcePath,new[]{plate.Points});
 var afterScope=DrawingRoleService.AnalyzeAsync(sheet,scoped.SelectionFor(sheet.SourcePath),"",CancellationToken.None).GetAwaiter().GetResult();
 check(!afterScope.IsBlocked&&afterScope.Drawing.Contours.Count==1&&afterScope.Engravings.Single().Id=="engraving"&&afterScope.OpenCuts.Count==0,"session: selected source scope produces one plate and its engraving without distant helper geometry");
 check(afterScope.Drawing.Source?.Objects.Count==5,"session: selecting a view leaves the original source snapshot intact");
 var crossing=sheet with {SourcePath="scope-crossing.dxf",Objects=new[]{plate,engraving,new SourceObject{Id="crossing",Layer="0",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,Points=new[]{new Point2D(90,20),new Point2D(130,20)}}}};
 scoped.StartBatch(new[]{crossing.SourcePath});scoped.Register(crossing);scoped.SetViewScope(crossing.SourcePath,new[]{plate.Points});
 check(scoped.BoundaryCrossings(crossing.SourcePath).Contains("crossing"),"session: active CUT crossing selected scope cannot be silently clipped");
 var crossingResult=DrawingRoleService.AnalyzeAsync(crossing,scoped.SelectionFor(crossing.SourcePath),"",CancellationToken.None).GetAwaiter().GetResult();
 check(crossingResult.IsBlocked,"session: selected boundary-crossing CUT remains blocked after source scope");
 scoped.EditObjects(crossing.SourcePath,new[]{"crossing"},DrawingObjectRole.Exclude);
 check(!scoped.BoundaryCrossings(crossing.SourcePath).Contains("crossing"),"session: explicitly excluded source no longer blocks work-area boundaries");
 var unsupported=sheet with {SourcePath="scope-text.dxf",Objects=new[]{plate,new SourceObject{Id="text",Kind="TEXT",Layer="0",GeometrySupported=false,DefaultRole=DrawingObjectRole.Exclude,EffectiveRgb=0xffff00,ReferenceText="mark",Points=new[]{new Point2D(20,20)}}}};
 scoped.StartBatch(new[]{unsupported.SourcePath});scoped.Register(unsupported);scoped.SetViewScope(unsupported.SourcePath,new[]{plate.Points});scoped.EditObjects(unsupported.SourcePath,new[]{"text"},DrawingObjectRole.Engrave);
 var unsupportedResult=DrawingRoleService.AnalyzeAsync(unsupported,scoped.SelectionFor(unsupported.SourcePath),"",CancellationToken.None).GetAwaiter().GetResult();
 check(unsupportedResult.IsBlocked&&unsupportedResult.Evaluation.Diagnostics.Any(d=>d.Code=="ROLE_UNSUPPORTED"),"session: selected unsupported text engraving remains blocked within source scope");
 BatchReapply(check);
 UnknownColorReview(check);
 }
 [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
 private static WeakReference RegisterHistory(DrawingRoleSession session) {
  var source=new SourceDrawing{SourcePath="history.dxf",ContentHash="history",Objects=new[]{new SourceObject{Id="mark",GeometrySupported=true,Points=new[]{new Point2D(0,0),new Point2D(1,1)}}}};
  session.Register(source);session.EditObjects(source.SourcePath,new[]{"mark"},DrawingObjectRole.Engrave);
  return new WeakReference(source);
 } private static void BatchReapply(Action<bool,string> check) {
  var oldContext=SynchronizationContext.Current;
  SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
  string directory=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"batch-role-cache-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(directory);
  FinestSteelCalculator.App.Wpf.Views.DrawingBatchPreparationWindow? window=null;
  try {
   string file=System.IO.Path.Combine(directory,"drawing.dxf");var doc=new netDxf.DxfDocument();doc.DrawingVariables.InsUnits=netDxf.Units.DrawingUnits.Millimeters;
   doc.Entities.Add(new netDxf.Entities.Polyline2D(new[]{new netDxf.Vector2(0,0),new netDxf.Vector2(100,0),new netDxf.Vector2(100,50),new netDxf.Vector2(0,50)},true));
   doc.Entities.Add(new netDxf.Entities.Line(new netDxf.Vector2(10,10),new netDxf.Vector2(20,20)){Color=netDxf.AciColor.Yellow,Layer=new netDxf.Tables.Layer("MARK")});doc.Save(file);
   var source=DrawingPreparationService.ReadSourceAsync(file,directory,CancellationToken.None).GetAwaiter().GetResult();
   window=new FinestSteelCalculator.App.Wpf.Views.DrawingBatchPreparationWindow(new[]{file});
   var session=Field<DrawingRoleSession>(window,"roleSession");var rows=Field<System.Collections.ObjectModel.ObservableCollection<FinestSteelCalculator.App.Wpf.Views.BatchDrawingRow>>(window,"rows");var row=rows.Single();
   var prepared=new PreparedDrawing{Input=file,Source=source,Scale=new(){State=DwgScaleState.Ok,FillsRealSize=true,Scale=1,Evidence=3},Contours=new(){new(){Id=0,Selected=true,Area=5000,Points=source.Objects.Single(o=>o.Closed).Points.ToList()}}};
   var apply=(Task<PreparedDrawing>)window.GetType().GetMethod("ApplyCurrentRoles",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,new object[]{row,prepared,CancellationToken.None,"en"})!;Pump(apply);prepared=apply.Result;
   check(prepared.Source==null&&session.SourceFor(file)!=null,"batch session: retained row output releases its full source after bounded registration");
   var incomplete=source with{Diagnostics=new[]{new ImportDiagnostic(ImportSeverity.Blocking,"SOURCE_BINARY_FIDELITY","Puudulik algallikas.","Incomplete source inventory.")}};
   var blockedDrawing=new PreparedDrawing{Source=incomplete};
   var blockedApply=(Task<PreparedDrawing>)window.GetType().GetMethod("ApplyCurrentRoles",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,new object[]{row,blockedDrawing,CancellationToken.None,"en"})!;Pump(blockedApply);
   check(blockedApply.Result.Stats.ContainsKey("geometry_review_required"),"batch session: default roles cannot approve a blocking source-fidelity diagnostic");
   session.Register(source);row.Assign(FinestSteelCalculator.App.Wpf.Views.BatchDrawingRow.Compute(prepared,"en"));row.Confirm(new(){new(){Name="old-confirmed",WidthMm=100,HeightMm=50}});
   for(int i=0;i<20;i++){string path=System.IO.Path.Combine(directory,"cache-"+i+".dxf");session.AddFile(path);session.Register(source with{SourcePath=path,ContentHash="cache-"+i});}
   check(session.SourceFor(file)==null,"batch session: reapply fixture starts with an evicted source geometry");
   var predecessor=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);SetField(window,"roleReapply",predecessor.Task);
   session.ApplyRule(new SourceRoleRule("batch-yellow",Rgb:0xffff00,Role:DrawingObjectRole.Engrave),new[]{file});
   check(!row.Reviewed&&row.ManualParts==null&&row.Drawing?.Stats.ContainsKey("role_pending")==true,"batch session: rule change immediately removes old parts and marks pending before queued work starts");
   row.Reviewed=true;check(!row.Reviewed,"batch session: pending row cannot be confirmed while source reload is queued");
   var reapply=Field<Task>(window,"roleReapply");predecessor.SetResult();Pump(reapply);
   var results=Field<Dictionary<string,DrawingRoleAnalysis>>(window,"roleAnalyses");
   check(session.SourceFor(file)!=null&&results.TryGetValue(file,out var result)&&result.Engravings.Count==1,"batch session: cache miss reloads original source and reapplies the batch rule");
   check(row.Drawing is { } readyDrawing&&readyDrawing.Source==null&&results[file].Drawing.Source==null&&!readyDrawing.Stats.ContainsKey("role_pending"),"batch session: completed reapply retains output paths without retaining full source on the row or analysis");
   var held=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);SetField(window,"roleReapply",held.Task);
   session.ApplyRule(new SourceRoleRule("batch-yellow",Rgb:0xffff00,Role:DrawingObjectRole.Engrave),new[]{file});
   session.ApplyRule(new SourceRoleRule("batch-yellow",Rgb:0xffff00,Role:DrawingObjectRole.Exclude),new[]{file});
   var latest=Field<Task>(window,"roleReapply");held.SetResult();Pump(latest);
   check(results[file].Revision==session.SelectionFor(file).Revision&&results[file].Engravings.Count==0,"batch session: queued older reapply cannot overwrite the latest role revision");
   var canceledPredecessor=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);SetField(window,"roleReapply",canceledPredecessor.Task);
   session.ApplyRule(new SourceRoleRule("batch-yellow",Rgb:0xffff00,Role:DrawingObjectRole.Engrave),new[]{file});
   var canceledWork=Field<Task>(window,"roleReapply");window.GetType().GetMethod("CancelRoleReanalysis",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,null);
   canceledPredecessor.SetResult();Pump(canceledWork);
   check(!row.Reviewed&&row.NeedsContourChoice&&!results.ContainsKey(file),"batch session: stopping queued role work preserves pending unconfirmed rows without stale results");
   session.ApplyRule(new SourceRoleRule("batch-yellow",Rgb:0xffff00,Role:DrawingObjectRole.Engrave),new[]{file});Pump(Field<Task>(window,"roleReapply"));
   check(results[file].Revision==session.SelectionFor(file).Revision&&results[file].Engravings.Count==1,"batch session: a later authorized role edit restarts analysis after Stop");
   var shared=new FinestSteelCalculator.App.Wpf.Views.BatchDrawingRow{FilePath=System.IO.Path.Combine(directory,"shared.dxf")};session.AddFile(shared.FilePath);
   shared.Drawing=new PreparedDrawing{Contours=new(){new(){Id=0,Selected=true,SourceObjectIds=new(){"shared"},Points=new(){new(0,0),new(100,0),new(100,50),new(0,50)}},new(){Id=1,Selected=false,SourceObjectIds=new(){"shared"},Points=new(){new(200,0),new(210,0),new(210,10),new(200,10)}}}};shared.RealWidth=100;
   bool provenanceRejected=false;try{window.GetType().GetMethod("MakeGuidedParts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,new object[]{shared});}catch(System.Reflection.TargetInvocationException ex)when(ex.InnerException is InvalidOperationException){provenanceRejected=true;}
   check(provenanceRejected,"batch session: selected and omitted contours sharing one source object cannot bypass provenance review");
   string original=System.IO.File.ReadAllText(file);row.Confirm(new(){new(){Name="manual-before-change",WidthMm=100,HeightMm=50}});System.IO.File.AppendAllText(file,"changed original bytes");
   bool hashRejected=false;try{window.GetType().GetMethod("ValidateGuidedSource",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,new object[]{row});}catch(System.Reflection.TargetInvocationException ex)when(ex.InnerException is InvalidOperationException){hashRejected=true;}
   check(hashRejected&&!row.Reviewed&&row.ManualParts==null,"batch session: original hash validation also invalidates manually confirmed parts after file changes");System.IO.File.WriteAllText(file,original);
  }finally{window?.Close();SynchronizationContext.SetSynchronizationContext(oldContext);try{System.IO.Directory.Delete(directory,true);}catch(System.IO.IOException){}}
 }
 private static void UnknownColorReview(Action<bool,string> check) {
  var oldContext=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
  string directory=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"unknown-color-role-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(directory);
  FinestSteelCalculator.App.Wpf.Views.DrawingBatchPreparationWindow? batch=null;FinestSteelCalculator.App.Wpf.Views.DrawingPreparationWindow? single=null;
  try {
   string file=System.IO.Path.Combine(directory,"unknown.dxf");var doc=new netDxf.DxfDocument();doc.DrawingVariables.InsUnits=netDxf.Units.DrawingUnits.Millimeters;
   doc.Entities.Add(new netDxf.Entities.Polyline2D(new[]{new netDxf.Vector2(0,0),new netDxf.Vector2(100,0),new netDxf.Vector2(100,50),new netDxf.Vector2(0,50)},true){Color=netDxf.AciColor.ByBlock,Layer=new netDxf.Tables.Layer("UNRESOLVED")});doc.Save(file);
   var source=DrawingPreparationService.ReadSourceAsync(file,directory,CancellationToken.None).GetAwaiter().GetResult();
   check(source.Objects.Single().EffectiveRgb==null,"unknown color fixture: top-level ByBlock geometry has no effective parent color");
   PreparedDrawing Prepared()=>new(){Input=file,Source=source,Scale=new(){State=DwgScaleState.Ok,FillsRealSize=true,Scale=1,Evidence=3},Contours=new(){new(){Id=0,Selected=true,Area=5000,Points=source.Objects.Single().Points.ToList(),SourceObjectIds=new(){source.Objects.Single().Id}}}};
   batch=new(new[]{file});var row=Field<System.Collections.ObjectModel.ObservableCollection<FinestSteelCalculator.App.Wpf.Views.BatchDrawingRow>>(batch,"rows").Single();var session=Field<DrawingRoleSession>(batch,"roleSession");
   var apply=(Task<PreparedDrawing>)batch.GetType().GetMethod("ApplyCurrentRoles",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(batch,new object[]{row,Prepared(),CancellationToken.None,"en"})!;Pump(apply);row.Assign(FinestSteelCalculator.App.Wpf.Views.BatchDrawingRow.Compute(apply.Result,"en"));
   batch.GetType().GetMethod("SetReviewedAll",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(batch,new object[]{true});
   check(row.NeedsContourChoice&&row.Level==FinestSteelCalculator.App.Wpf.Views.BatchRowLevel.Warn&&!row.Reviewed,"unknown color batch: strong scale cannot make unresolved source color green or mark-all usable");
   batch.GetType().GetMethod("OfferGuidance",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(batch,new object[]{row});
   check(Field<Queue<FinestSteelCalculator.App.Wpf.Views.BatchDrawingRow>>(batch,"guidanceQueue").Count==1,"unknown color batch: unresolved active geometry enters the source review queue");
   session.ApplyRule(new SourceRoleRule("unrelated",Layer:"OTHER",Role:DrawingObjectRole.Cut),new[]{file});Pump(Field<Task>(batch,"roleReapply"));
   check(row.Drawing?.Stats.ContainsKey("geometry_review_required")==true&&row.NeedsContourChoice,"unknown color batch: unrelated role reapply keeps source review required");
   session.ApplyRule(new SourceRoleRule("explicit-cut",Layer:"UNRESOLVED",Role:DrawingObjectRole.Cut),new[]{file});Pump(Field<Task>(batch,"roleReapply"));
   check(row.Drawing?.Stats.ContainsKey("geometry_review_required")==false&&!row.NeedsContourChoice,"unknown color batch: explicit matching layer role resolves source interpretation");
   single=new();Field<System.Windows.Controls.TextBox>(single,"file").Text=file;SetField(single,"drawing",Prepared());Field<System.Windows.Controls.TextBox>(single,"width").Text="100";Field<System.Windows.Controls.CheckBox>(single,"confirmed").IsChecked=true;
   bool rejected=false;try{single.GetType().GetMethod("MakeParts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(single,null);}catch(System.Reflection.TargetInvocationException ex)when(ex.InnerException is InvalidOperationException){rejected=true;}
   check(rejected,"unknown color single: ordinary confirmation directs unresolved source geometry to the source editor");
   var reviewed=new List<Part>{new(){Name="human-reviewed",WidthMm=100,HeightMm=50,Outlines=new(){source.Objects.Single().Points.ToList()}}};SetField(single,"reviewedRoleParts",reviewed);Field<System.Windows.Controls.CheckBox>(single,"confirmed").IsChecked=true;
   var accepted=single.GetType().GetMethod("MakeParts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(single,null);
   check(ReferenceEquals(accepted,reviewed),"unknown color single: a human source-editor confirmation remains usable after hash and fidelity checks");
  }finally{single?.Close();batch?.Close();SynchronizationContext.SetSynchronizationContext(oldContext);try{System.IO.Directory.Delete(directory,true);}catch(System.IO.IOException){}}
 } private static T Field<T>(object target,string name)=>(T)target.GetType().GetField(name,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(target)!;
 private static void SetField(object target,string name,object value)=>target.GetType().GetField(name,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(target,value);
 private static void Pump(Task task) {
  var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;var frame=new System.Windows.Threading.DispatcherFrame();
  var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(30)};bool expired=false;
  timer.Tick+=(_,_)=>{expired=true;frame.Continue=false;};timer.Start();
  task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
  if(!task.IsCompleted)System.Windows.Threading.Dispatcher.PushFrame(frame);timer.Stop();
  if(expired)throw new TimeoutException("Batch role reapply test timed out.");task.GetAwaiter().GetResult();
 }}