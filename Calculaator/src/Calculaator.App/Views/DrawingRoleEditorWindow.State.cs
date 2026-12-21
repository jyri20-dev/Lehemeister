using System.Security.Cryptography;
using System.Globalization;
using System.IO;
using System.Windows;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
namespace FinestSteelCalculator.App.Wpf.Views;
public sealed partial class DrawingRoleEditorWindow {
 public void ApplyRoleToSelection(DrawingObjectRole role) {
  if(original.SelectedIds.Count==0){status.Text=T("Vali kõigepealt algjoonise objekt.","Select a source object first.");return;}
  RegisterCurrentSource();InvalidateRulePreview();lastRole=role;session.EditObjects(file,original.SelectedIds,role);ruleRole.SelectedIndex=role==DrawingObjectRole.Cut?0:role==DrawingObjectRole.Engrave?1:2;
 }
 private void SyncSourceSelection() {
  if(suppress)return;InvalidateRulePreview();suppress=true;try{objects.SelectedItems.Clear();foreach(var choice in objects.Items.OfType<SourceChoice>())if(original.SelectedIds.Contains(choice.Item.Id))objects.SelectedItems.Add(choice);}finally{suppress=false;}
  var selected=Source?.Objects.Where(o=>original.SelectedIds.Contains(o.Id)).ToList();
  selectionInfo.Text=selected is {Count:>0}?string.Join(Environment.NewLine,selected.Take(3).Select(o=>$"{o.Kind} · {o.Layer} · {(o.EffectiveRgb is int rgb?"#"+rgb.ToString("X6"):T("värv teadmata","unknown color"))}"))+(selected.Count>3?$" (+{selected.Count-3})":""):T("Vali joonelt või loendist.","Select a line or list item.");
 }
 private string RoleName(DrawingObjectRole role)=>role switch{DrawingObjectRole.Cut=>T("Lõikus","Cut"),DrawingObjectRole.Engrave=>T("Graveering","Engrave"),DrawingObjectRole.Exclude=>T("Väljas","Excluded"),_=>T("Automaatne","Automatic")};
 private void RefreshObjects() {
  RegisterCurrentSource();if(Source is not { } source)return;var selected=original.SelectedIds.ToArray();var evaluation=SourceRoleEvaluator.Evaluate(source,session.SelectionFor(file));
  suppress=true;try {
   original.SetItems(source.Objects.Where(o=>o.IsVisible).Select(o=>new DrawingCanvasItem{Id=o.Id,Points=o.Points,Closed=o.Closed,Rgb=o.EffectiveRgb??0x555555,Label=o.ReferenceText.Length>0?o.ReferenceText:o.Kind,IsReference=!o.GeometrySupported}));
   objects.ItemsSource=source.Objects.Where(o=>o.IsVisible).Select(o=>new SourceChoice(o,$"{RoleName(evaluation.Roles.GetValueOrDefault(o.Id,o.DefaultRole))} · {o.Layer} · {o.Kind} · {(o.EffectiveRgb is int rgb?"#"+rgb.ToString("X6"):"?")}" )).ToList();
   original.SetSelection(selected);original.WorkArea=session.WorkAreaFor(file);
  }finally{suppress=false;}SyncSourceSelection();
 }
 private void RefreshProcessed() {
  var items=drawing.Contours.Select(c=>new DrawingCanvasItem {Id="contour:"+c.Id,Points=c.Points,Closed=true,Rgb=c.Selected?0x008040:0xaaaaaa,Label=T("Kontuur ","Contour ")+(c.Id+1)}).ToList();
  if(analysis!=null){items.AddRange(analysis.Engravings.Select(o=>new DrawingCanvasItem{Id="engrave:"+o.Id,Points=o.Points,Closed=o.Closed,Rgb=0xffd400,Label=T("Graveering","Engrave")}));items.AddRange(analysis.OpenCuts.Select(o=>new DrawingCanvasItem{Id="open:"+o.Id,Points=o.Points,Closed=o.Closed,Rgb=0x008040,Label=T("Avatud siselõige","Open cut")}));}
  suppress=true;try{processed.SetItems(items);processed.SetSelection(drawing.Contours.Where(c=>c.Selected).Select(c=>"contour:"+c.Id));views.ItemsSource=drawing.ViewCandidates.Select(v=>v.SizeTextIn(Lang)).ToArray();views.SelectedIndex=drawing.ViewChosenByOperator?drawing.ActiveView:-1;views.IsEnabled=drawing.ViewCandidates.Count>1;}finally{suppress=false;}
  processed.SetView(original.Zoom,original.Pan);
 }
 private void UpdateWidth() {
  var points=drawing.Contours.Where(c=>c.Selected).SelectMany(c=>c.Points).ToArray();
  double width=points.Length>0?points.Max(p=>p.X)-points.Min(p=>p.X):0;
  suppress=true;try{realWidth.Text=drawing.Scale is {FillsRealSize:true} scale&&width>0?(width*scale.EffectiveScale).ToString("0.######",CultureInfo.InvariantCulture):"";confirmed.IsChecked=false;}finally{suppress=false;}
 }
 private bool TryWidth(out double width)=>double.TryParse(realWidth.Text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out width)&&double.IsFinite(width)&&width>0;
 private void UpdateState() {
  RegisterCurrentSource();bool ready=!analysing&&analysis!=null&&!analysis.IsBlocked&&!drawing.ViewChoiceOpen&&drawing.Contours.Any(c=>c.Selected)&&TryWidth(out _)&&session.BoundaryCrossings(file).Count==0;
  accept.IsEnabled=ready&&confirmed.IsChecked==true;
 }
 private async void SessionChanged(object? sender,DrawingGuidanceChangedEventArgs args) {
  if(closed)return;InvalidateRulePreview();if(!args.Files.Contains(file,StringComparer.OrdinalIgnoreCase))return;
  confirmed.IsChecked=false;RefreshObjects();await RefreshPreviewAsync();
 }
 public async Task RefreshPreviewAsync() {
  analysisCancellation?.Cancel();analysisCancellation?.Dispose();var cancellation=new CancellationTokenSource(TimeSpan.FromMinutes(3));analysisCancellation=cancellation;
  long revision=session.SelectionFor(file).Revision;analysing=true;UpdateState();
  try {
   SourceDrawing source=Source??await DrawingPreparationService.ReadSourceAsync(file,Path.Combine(workspace,"source"),cancellation.Token,Lang);
   sourceSnapshot=source;
   session.Register(source);var selection=session.SelectionFor(file);revision=selection.Revision;
   var result=await DrawingRoleService.AnalyzeAsync(source,selection,Path.Combine(workspace,"revision-"+revision),cancellation.Token,Lang);
   if(closed||cancellation.IsCancellationRequested||!session.IsCurrent(file,revision))return;
   analysis=result;drawing=result.Drawing;RefreshObjects();RefreshProcessed();UpdateWidth();
   var text=new List<string>();
   try{text.Add(BatchDrawingRow.Compute(drawing,Lang).Status);}catch(Exception ex){text.Add(ex.Message);}
   text.AddRange(result.Evaluation.Diagnostics.Select(d=>d.Text(Lang)));text.AddRange(result.Evaluation.Conflicts.Select(id=>T("Vastuoluline reegel: ","Conflicting rule: ")+id));
   if(session.BoundaryCrossings(file).Count>0)text.Add(T("Valikuala piir lõikab objekti. Suurenda ala või vali objektid ilma piiritlemiseta; jooni ei kärbita.","The work area crosses an object. Enlarge the area or select objects without an area; geometry is not clipped."));
   if(result.Engravings.Count>0)text.Add(T("Graveering säilib eraldi ENGRAVE-kihil. Graveeringuaega pole lõikeaja sisse arvestatud.","Engraving is retained on ENGRAVE. Engraving time is not included in cut time."));
   status.Text=string.Join(Environment.NewLine,text.Distinct());
  }catch(OperationCanceledException){if(!closed&&ReferenceEquals(analysisCancellation,cancellation))status.Text=T("Analüüs peatatud või asendatud uuema valikuga.","Analysis stopped or superseded by a newer selection.");}
  catch(Exception ex){if(!closed&&ReferenceEquals(analysisCancellation,cancellation)){analysis=null;status.Text=ex.Message;}}
  finally{if(ReferenceEquals(analysisCancellation,cancellation)){analysing=false;UpdateState();}}
 }
 private void PreviewRule() {
  RegisterCurrentSource();InvalidateRulePreview();var item=Source?.Objects.FirstOrDefault(o=>original.SelectedIds.Contains(o.Id));if(item==null){status.Text=T("Vali reegli näidiseks algjoonise objekt.","Select a source object as the rule example.");return;}
  bool color=ruleScope.SelectedIndex is 0 or 1 or 3;if(color&&item.EffectiveRgb==null){status.Text=T("Selle objekti värv on teadmata. Vali kihi põhine reegel või määra ainult see objekt.","This object's color is unknown. Use a layer rule or edit only this object.");return;}
  var role=ruleRole.SelectedIndex==0?DrawingObjectRole.Cut:ruleRole.SelectedIndex==1?DrawingObjectRole.Engrave:DrawingObjectRole.Exclude;
  pendingRule=new(Guid.NewGuid().ToString("N"),Layer:ruleScope.SelectedIndex==1?null:item.Layer,Rgb:color?item.EffectiveRgb:null,Linetype:ruleScope.SelectedIndex==3?item.Linetype:null,Role:role);
  var files=session.PreviewRule(pendingRule);int pending=session.FilePaths.Count(p=>!session.HasRegisteredSource(p));
  var lines=new List<string>{T($"{files.Count} sobivat analüüsitud faili; {pending} sama komplekti ootel faili kontrollitakse pärast lugemist. Reegel: ",$"{files.Count} matching analysed files; {pending} pending files in this batch will be checked after reading. Rule: ")+ (pendingRule.Layer??"*")+" / "+(pendingRule.Rgb?.ToString("X6")??"*")+" → "+RoleName(role)};
  foreach(string path in files.OrderBy(p=>string.Equals(p,file,StringComparison.OrdinalIgnoreCase)?0:1).Take(3)) {
   var source=session.SourceFor(path);if(source==null){lines.Add(Path.GetFileName(path)+T(": tunnused sobivad; algjoonis loetakse ülevaatuseks uuesti.",": source metadata matches; the drawing will be reloaded for review."));continue;}
   var current=SourceRoleEvaluator.Evaluate(source,session.SelectionFor(path));var matches=source.Objects.Where(pendingRule.Matches).ToArray();
   lines.Add(Path.GetFileName(path)+": "+string.Join(", ",matches.GroupBy(o=>current.Roles.GetValueOrDefault(o.Id,o.DefaultRole)).Select(g=>$"{g.Count()} {RoleName(g.Key)}"))+" → "+matches.Length+" "+RoleName(role));
  }
  pendingBatch=session.BatchId;pendingSessionRevision=session.Revision;pendingScope=ruleScope.SelectedIndex;pendingTargetRole=ruleRole.SelectedIndex;
  pendingSelection=original.SelectedIds.OrderBy(id=>id,StringComparer.Ordinal).ToArray();pendingFiles=session.FilePaths.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ToArray();
  rulePreview.Text=string.Join(Environment.NewLine,lines);applyRule.IsEnabled=files.Count+pending>0;
 }
 private void SyncHover(bool fromOriginal){
  if(syncingHover)return;syncingHover=true;
  try{
   var links=drawing.Contours.Select(c=>(Id:"contour:"+c.Id,Sources:(IReadOnlyList<string>)c.SourceObjectIds)).ToList();
   if(analysis!=null){
    links.AddRange(analysis.Engravings.Select(o=>(Id:"engrave:"+o.Id,Sources:o.SourceObjectIds.Count>0?o.SourceObjectIds:(IReadOnlyList<string>)new[]{o.Id})));
    links.AddRange(analysis.OpenCuts.Select(o=>(Id:"open:"+o.Id,Sources:o.SourceObjectIds.Count>0?o.SourceObjectIds:(IReadOnlyList<string>)new[]{o.Id})));
   }
   if(fromOriginal){var selected=original.HoveredIds.ToHashSet(StringComparer.Ordinal);processed.SetHover(links.Where(link=>link.Sources.Any(selected.Contains)).Select(link=>link.Id));}
   else {var selected=processed.HoveredIds.ToHashSet(StringComparer.Ordinal);original.SetHover(links.Where(link=>selected.Contains(link.Id)).SelectMany(link=>link.Sources).Distinct(StringComparer.Ordinal));}
  }finally{syncingHover=false;}
 }
 private void RegisterCurrentSource(){if(sourceSnapshot!=null&&!ReferenceEquals(session.SourceFor(file),sourceSnapshot))session.Register(sourceSnapshot);}
 private void InvalidateRulePreview(){if(pendingRule==null)return;pendingRule=null;applyRule.IsEnabled=false;rulePreview.Text=T("Valik või komplekt muutus. Vaata reegli mõju uuesti.","Selection or batch changed. Preview the rule effect again.");}
 private void ApplyPendingRule(){
  bool current=pendingRule!=null&&pendingBatch==session.BatchId&&pendingSessionRevision==session.Revision&&pendingScope==ruleScope.SelectedIndex&&pendingTargetRole==ruleRole.SelectedIndex
   &&pendingSelection.SequenceEqual(original.SelectedIds.OrderBy(id=>id,StringComparer.Ordinal))&&pendingFiles.SequenceEqual(session.FilePaths.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase),StringComparer.OrdinalIgnoreCase);
  if(!current){InvalidateRulePreview();return;}
  var rule=pendingRule!;var targets=pendingFiles.ToArray();pendingRule=null;applyRule.IsEnabled=false;session.ApplyRule(rule,targets);
  rulePreview.Text=T("Reegel rakendatud. Mõjutatud failid vajavad uut kontrolli.","Rule applied. Affected files need a new review.");
 }
 internal static void ValidateSourceUnchanged(SourceDrawing source,string input,string? language){
  string Error()=>language=="en"?"The original drawing changed after analysis. Close the review and read the file again.":"Algjoonis on pärast analüüsi muutunud. Sulge ülevaatus ja loe fail uuesti.";
  if(string.IsNullOrWhiteSpace(source.ContentHash)||!string.Equals(Path.GetFullPath(source.SourcePath),Path.GetFullPath(input),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(Error());
  using var stream=File.Open(input,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
  if(!string.Equals(source.ContentHash,Convert.ToHexString(SHA256.HashData(stream)),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(Error());
 }
 private void Accept() {
  try {
   RegisterCurrentSource();
   if(analysis==null||analysis.IsBlocked||drawing.ViewChoiceOpen||!TryWidth(out double width)||confirmed.IsChecked!=true||!session.IsCurrent(file,analysis.Revision)||session.BoundaryCrossings(file).Count>0)throw new InvalidOperationException(T("Kontrolli vaadet, kontuure, mõõtu ja joonte otstarvet.","Check the view, contours, size and source roles."));
   if(Source==null)throw new InvalidOperationException(T("Algjoonise andmed puuduvad. Loe fail uuesti.","Source drawing data is missing. Read the file again."));
   ValidateSourceUnchanged(Source,file,Lang);
   DrawingRoleService.ValidateSelectedProvenance(drawing,Lang);
   PartPath PathFor(SourceObject o)=>new(){Id=o.Id,SourceObjectIds=o.SourceObjectIds.Count>0?o.SourceObjectIds.ToList():new(){o.Id},Points=o.Points.ToList(),Closed=o.Closed};
   ResultParts=DrawingContours.MakeParts(drawing.Contours.Where(c=>c.Selected).Select(c=>c.Points),width,Path.GetFileNameWithoutExtension(file),analysis.OpenCuts.Select(PathFor).ToList(),analysis.Engravings.Select(PathFor).ToList(),out _);
   foreach(var part in ResultParts){part.SourceMeta["prepared_source"]=file;part.SourceMeta["scale_confirmed"]=true;part.SourceMeta["role_revision"]=analysis.Revision;if(part.EngravingPaths.Count>0)part.SourceMeta["engraving_time_included"]=false;}
   ResultWidthMm=width;ResultRevision=analysis.Revision;DialogResult=true;
  }catch(Exception ex){ResultParts=new();confirmed.IsChecked=false;status.Text=DwgTexts.ExceptionText(ex,Lang);}
 }
}