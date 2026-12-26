using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
namespace FinestSteelCalculator.App.Wpf.Views;
public sealed partial class DrawingBatchPreparationWindow {
 private readonly DrawingRoleSession roleSession=new();
 private readonly Dictionary<string,DrawingRoleAnalysis> roleAnalyses=new(StringComparer.OrdinalIgnoreCase);
 private readonly Queue<BatchDrawingRow> guidanceQueue=new();
 private readonly HashSet<string> offeredGuidance=new(StringComparer.OrdinalIgnoreCase);
 private DrawingRoleEditorWindow? activeGuidance;
 private bool openingGuidance,closingGuidance;
 private Task roleReapply=Task.CompletedTask;
 private readonly CancellationTokenSource guidanceLifetime=new();
 private CancellationTokenSource roleReanalysisCancellation=new();
 private readonly string guidanceWorkspace=Path.Combine(Path.GetTempPath(),"FinestSteelImport","batch-role-"+Guid.NewGuid().ToString("N"));
 private void InitGuidance() {
  roleSession.StartBatch(Array.Empty<string>());roleSession.Changed+=RoleSessionChanged;
  Closed+=(_,_)=>{closingGuidance=true;guidanceLifetime.Cancel();roleReanalysisCancellation.Cancel();activeGuidance?.Close();roleAnalyses.Clear();roleSession.StartBatch(Array.Empty<string>());try{if(Directory.Exists(guidanceWorkspace))Directory.Delete(guidanceWorkspace,true);}catch(IOException){}catch(UnauthorizedAccessException){}};
 }
 private bool WantsGuidance(BatchDrawingRow row)=>row.ManualParts==null&&row.Drawing!=null&&(row.NeedsContourChoice||row.NeedsViewChoice||row.ScaleBlocked||row.NeedsLook&&!row.OnlyBlockLook||row.SelectionGuessed||row.Level==BatchRowLevel.Error||row.Drawing.Stats.ContainsKey("geometry_review_required"));
 private void OfferGuidance(BatchDrawingRow row) {
  // The row keeps its output contours. Only the bounded session cache keeps the full original drawing.
  if(row.Drawing?.Source is { } source){roleSession.Register(source);row.Drawing.Source=null;}
  if(!WantsGuidance(row))return;
  string key=row.FilePath+"|"+roleSession.SelectionFor(row.FilePath).Revision;
  if(!offeredGuidance.Add(key))return;guidanceQueue.Enqueue(row);
  if(IsVisible&&!openingGuidance&&activeGuidance==null)_ = Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>_ = OpenNextGuidance()));
 }
 private async Task OpenNextGuidance() {
  if(!IsVisible||closingGuidance||openingGuidance||activeGuidance!=null)return;
  while(guidanceQueue.Count>0){var row=guidanceQueue.Dequeue();if(WantsGuidance(row)){await ReviewRoles(row);return;}}
 }
 private async Task ReviewRoles(BatchDrawingRow row) {
  if(openingGuidance||activeGuidance!=null||closingGuidance)return;openingGuidance=true;
  DrawingRoleEditorWindow? window=null;
  try {
   using var timeout=CancellationTokenSource.CreateLinkedTokenSource(guidanceLifetime.Token);timeout.CancelAfter(TimeSpan.FromMinutes(3));
   var source=roleSession.SourceFor(row.FilePath)??row.Drawing?.Source??await DrawingPreparationService.ReadSourceAsync(row.FilePath,Path.Combine(guidanceWorkspace,"source-"+Guid.NewGuid().ToString("N")),timeout.Token,DwgTexts.Language);
   roleSession.Register(source);var prepared=row.Drawing??new PreparedDrawing();prepared.Source=source;
   window=new DrawingRoleEditorWindow(row.FilePath,prepared,roleSession){Owner=this};activeGuidance=window;
   bool? accepted=window.ShowDialog();
   if(accepted==true&&roleSession.IsCurrent(row.FilePath,window.ResultRevision)) {
    var reviewed=window.ReviewedDrawing;if(reviewed.Source!=null)roleSession.Register(reviewed.Source);
    row.Assign(BatchDrawingRow.Compute(reviewed,DwgTexts.Language));row.RealWidth=window.ResultWidthMm;row.Confirm(window.ResultParts);
   }
   table.Items.Refresh();RefreshViewPanel();Enable();
  }catch(OperationCanceledException){}catch(Exception ex){if(!closingGuidance)status.Text=DwgTexts.ExceptionText(ex,DwgTexts.Language);}
  finally {
   if(window!=null)window.ReviewedDrawing.Source=null;
   if(row.Drawing!=null)row.Drawing.Source=null;
   activeGuidance=null;openingGuidance=false;Enable();
   // Edits while this modal was open were deliberately not reapplied behind it. Closing without acceptance still needs their latest result.
   if(!closingGuidance&&row.ManualParts==null&&row.Drawing?.Stats.ContainsKey("role_pending")==true){roleReapply=ReapplyAfter(roleReapply,new[]{Path.GetFullPath(row.FilePath)},roleReanalysisCancellation.Token);try{await roleReapply;}catch(OperationCanceledException){}}
   if(!closingGuidance&&IsVisible)_ = Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>_ = OpenNextGuidance()));
  }
 }
 private async Task<PreparedDrawing> ApplyCurrentRoles(BatchDrawingRow row,PreparedDrawing drawing,CancellationToken ct,string language) {
  if(drawing.Source is not { } source)return drawing;
  roleSession.Register(source);var selection=roleSession.SelectionFor(row.FilePath);
  try {
   if(selection.Rules.Count>0||selection.ObjectOverrides.Count>0||roleSession.WorkAreaFor(row.FilePath)!=null) {
    var result=await DrawingRoleService.AnalyzeAsync(source,selection,Path.Combine(guidanceWorkspace,"analysis-"+Guid.NewGuid().ToString("N")),ct,language);
    if(!roleSession.IsCurrent(row.FilePath,result.Revision))throw new OperationCanceledException("Superseded role analysis.");
    roleAnalyses[row.FilePath]=result;drawing.Source=null;drawing=result.Drawing;
    if(result.IsBlocked)MarkRoleReview(drawing,language=="en"?"Resolve conflicting or unsupported source roles.":"Lahenda vastuolulised või toetamata joonte otstarbed.");
   }else if(source.Diagnostics.Any(d=>d.Severity==ImportSeverity.Blocking))
    MarkRoleReview(drawing,string.Join(Environment.NewLine,source.Diagnostics.Where(d=>d.Severity==ImportSeverity.Blocking).Select(d=>d.Text(language))));
   else if(source.Objects.Any(o=>o.IsVisible&&o.SuggestedRole==DrawingObjectRole.Engrave&&o.DefaultRole!=DrawingObjectRole.Engrave))
    MarkRoleReview(drawing,language=="en"?"The drawing contains a possible engraving color. Confirm cutting and engraving roles.":"Joonisel on võimalik graveeringuvärv. Kinnita lõikuse ja graveeringu otstarbed.");
   DrawingRoleService.MarkUnknownColorReview(drawing,source,selection);
   drawing.Stats["role_revision"]=JsonSerializer.SerializeToElement(selection.Revision);
   return drawing;
  }finally{drawing.Source=null;}
 }
 private static void MarkRoleReview(PreparedDrawing drawing,string reason){drawing.Stats["geometry_review_required"]=JsonSerializer.SerializeToElement(true);drawing.Stats["geometry_review_reason"]=JsonSerializer.SerializeToElement(reason);drawing.Stats["geometry_review_reason_en"]=JsonSerializer.SerializeToElement(reason);}
 private static void MarkRolePending(BatchDrawingRow row) {
  string reason=DwgTexts.Language=="en"?"Source rules changed. Waiting for a new analysis and review.":"Joonte otstarbed muutusid. Ootan uut analüüsi ja kontrolli.";
  if(row.Drawing!=null)row.Drawing.Source=null;
  var pending=new PreparedDrawing{Input=row.FilePath};pending.Stats["role_pending"]=JsonSerializer.SerializeToElement(true);MarkRoleReview(pending,reason);
  row.Reset();row.Assign(new BatchDrawingRow.Analysis(pending,0,0,0,null,reason,reason,BatchRowLevel.Warn,reason));
 }
 private async void RoleSessionChanged(object? sender,DrawingGuidanceChangedEventArgs args) {
  foreach(var row in rows.Where(r=>args.Files.Contains(Path.GetFullPath(r.FilePath),StringComparer.OrdinalIgnoreCase))){MarkRolePending(row);roleAnalyses.Remove(row.FilePath);}
  roleReapply=ReapplyAfter(roleReapply,args.Files,RoleReanalysisToken());table.Items.Refresh();RefreshViewPanel();Enable();try{await roleReapply;}catch(OperationCanceledException){}catch(Exception ex){if(!closingGuidance)status.Text=ex.Message;}
 }
 private CancellationToken RoleReanalysisToken() {
  if(roleReanalysisCancellation.IsCancellationRequested){roleReanalysisCancellation.Dispose();roleReanalysisCancellation=new();}
  return roleReanalysisCancellation.Token;
 }
 private void CancelRoleReanalysis() {
  roleReanalysisCancellation.Cancel();
  foreach(var row in rows.Where(r=>r.Drawing?.Stats.ContainsKey("role_pending")==true))row.Fail(DwgTexts.Language=="en"?"Role analysis stopped. Review this drawing again.":"Joonte otstarbe analüüs peatatud. Kontrolli joonist uuesti.","");
  Enable();
 }
 private async Task ReapplyAfter(Task previous,IReadOnlyList<string> paths,CancellationToken runToken) {
  try{await previous;}catch(Exception){}
  if(runToken.IsCancellationRequested)return;
  foreach(var row in rows.Where(r=>paths.Contains(Path.GetFullPath(r.FilePath),StringComparer.OrdinalIgnoreCase)).ToArray()) {
   if(closingGuidance||runToken.IsCancellationRequested)return;if(row.ManualParts!=null||activeGuidance!=null&&string.Equals(activeGuidance.FilePath,Path.GetFullPath(row.FilePath),StringComparison.OrdinalIgnoreCase))continue;
   long requestedRevision=roleSession.SelectionFor(row.FilePath).Revision;
   using var timeout=CancellationTokenSource.CreateLinkedTokenSource(guidanceLifetime.Token,runToken);timeout.CancelAfter(TimeSpan.FromMinutes(3));
   try {
    var source=roleSession.SourceFor(row.FilePath)??await DrawingPreparationService.ReadSourceAsync(row.FilePath,Path.Combine(guidanceWorkspace,"reload-"+Guid.NewGuid().ToString("N")),timeout.Token,DwgTexts.Language);
    if(!roleSession.IsCurrent(row.FilePath,requestedRevision)||row.ManualParts!=null)continue;
    roleSession.Register(source);var selection=roleSession.SelectionFor(row.FilePath);requestedRevision=selection.Revision;
    var result=await DrawingRoleService.AnalyzeAsync(source,selection,Path.Combine(guidanceWorkspace,"rule-"+Guid.NewGuid().ToString("N")),timeout.Token,DwgTexts.Language);
    if(!roleSession.IsCurrent(row.FilePath,result.Revision)||row.ManualParts!=null)continue;
    if(result.IsBlocked)MarkRoleReview(result.Drawing,DwgTexts.Language=="en"?"Resolve the source roles before confirming.":"Lahenda joonte otstarbed enne kinnitamist.");
    result.Drawing.Source=null;roleAnalyses[row.FilePath]=result;
    row.Assign(BatchDrawingRow.Compute(result.Drawing,DwgTexts.Language));OfferGuidance(row);
   }catch(OperationCanceledException){if(!closingGuidance&&roleSession.IsCurrent(row.FilePath,requestedRevision))row.Fail(DwgTexts.Language=="en"?"Role analysis stopped or timed out. Review the drawing again.":"Joonte otstarbe analüüs peatati või ületas ajapiiri. Kontrolli joonist uuesti.","");}
   catch(Exception ex){if(roleSession.IsCurrent(row.FilePath,requestedRevision))row.Fail(ex.Message,ex.ToString());}
  }
  table.Items.Refresh();RefreshViewPanel();Enable();
 }
 private bool HasCurrentRoleRevision(BatchDrawingRow row,PreparedDrawing drawing) {
  if(drawing.Stats.ContainsKey("role_pending"))return false;
  return !drawing.Stats.TryGetValue("role_revision",out var revision)||!revision.TryGetInt64(out long value)||roleSession.IsCurrent(row.FilePath,value);
 }
 private void ValidateGuidedSource(BatchDrawingRow row) {
  string? expected=roleSession.SourceHashFor(row.FilePath);if(expected==null)return;
  try {
   using var stream=FinestSteelCalculator.Infrastructure.Services.DrawingFileAccess.OpenRead(row.FilePath);
   string actual=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
   if(!string.Equals(expected,actual,StringComparison.Ordinal))throw new InvalidOperationException(DwgTexts.Language=="en"?"The original drawing changed after analysis. Read and review it again.":"Algjoonis muutus pärast analüüsi. Loe ja kontrolli see uuesti.");
  }catch {row.Reviewed=false;row.ManualParts=null;throw;}
 } private List<Part> MakeGuidedParts(BatchDrawingRow row) {
  if(row.Drawing==null||!HasCurrentRoleRevision(row,row.Drawing))throw new InvalidOperationException(DwgTexts.Language=="en"?"Source roles changed; analyse and review this drawing again.":"Joonte otstarbed muutusid; analüüsi ja kontrolli see joonis uuesti.");
  DrawingRoleService.ValidateSelectedProvenance(row.Drawing,DwgTexts.Language);
  if(!roleAnalyses.TryGetValue(row.FilePath,out var result))return DrawingContours.MakeParts(row.Drawing.Contours.Where(c=>c.Selected).Select(c=>c.Points),row.RealWidth,Path.GetFileNameWithoutExtension(row.FilePath));
  if(result.IsBlocked||!roleSession.IsCurrent(row.FilePath,result.Revision))throw new InvalidOperationException(DwgTexts.Language=="en"?"Source roles changed; analyse and review this drawing again.":"Joonte otstarbed muutusid; analüüsi ja kontrolli see joonis uuesti.");
  PartPath PathFor(SourceObject o)=>new(){Id=o.Id,SourceObjectIds=o.SourceObjectIds.Count>0?o.SourceObjectIds.ToList():new(){o.Id},Points=o.Points.ToList(),Closed=o.Closed};
  return DrawingContours.MakeParts(row.Drawing.Contours.Where(c=>c.Selected).Select(c=>c.Points),row.RealWidth,Path.GetFileNameWithoutExtension(row.FilePath),result.OpenCuts.Select(PathFor).ToList(),result.Engravings.Select(PathFor).ToList(),out _);
 }
}
