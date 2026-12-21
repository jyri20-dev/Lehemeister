using System.IO;
using System.Windows;
using FinestSteelCalculator.Core.Models;
namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Batch rules and lightweight history outlive a bounded cache of original geometry.</summary>
public sealed class DrawingRoleSession {
 public const int SourceCacheCapacity=12;
 private sealed record SourceSignature(string Layer,int? Rgb,string Linetype,string Kind) {
  public bool Matches(SourceRoleRule rule)=>(rule.Layer==null||string.Equals(rule.Layer,Layer,StringComparison.OrdinalIgnoreCase))
   &&(rule.Rgb==null||rule.Rgb==Rgb)&&(rule.Linetype==null||string.Equals(rule.Linetype,Linetype,StringComparison.OrdinalIgnoreCase))
   &&(rule.EntityType==null||string.Equals(rule.EntityType,Kind,StringComparison.OrdinalIgnoreCase));
 }
 private sealed class FileState {
  public string? SourceHash;
  public SourceSignature[] Signatures=Array.Empty<SourceSignature>();
  // Allows an active editor's own snapshot to serve geometry queries without retaining it here.
  public WeakReference<SourceDrawing>? WeakSource;
  public Dictionary<string,DrawingObjectRole> Overrides=new(StringComparer.Ordinal);
  public HashSet<string> OpenCuts=new(StringComparer.Ordinal);
  public HashSet<string> RuleIds=new(StringComparer.Ordinal);
  public Rect? Area; public long Revision;
  public FileState CopyControls()=>new(){SourceHash=SourceHash,Overrides=new(Overrides,StringComparer.Ordinal),OpenCuts=new(OpenCuts,StringComparer.Ordinal),RuleIds=new(RuleIds,StringComparer.Ordinal),Area=Area,Revision=Revision};
 }
 private sealed record CachedSource(SourceDrawing Drawing,LinkedListNode<string> Node);
 private sealed record Snapshot(List<SourceRoleRule> Rules,Dictionary<string,FileState> Files);
 private readonly Dictionary<string,FileState> files=new(StringComparer.OrdinalIgnoreCase);
 private readonly Dictionary<string,CachedSource> sources=new(StringComparer.OrdinalIgnoreCase);
 private readonly LinkedList<string> sourceRecency=new();
 private readonly List<SourceRoleRule> rules=new();
 private readonly Stack<Snapshot> undo=new(),redo=new();
 public long Revision {get;private set;}
 public Guid BatchId {get;private set;}=Guid.NewGuid();
 public IReadOnlyList<SourceRoleRule> Rules=>rules.AsReadOnly();
 public IReadOnlyList<string> FilePaths=>files.Keys.ToArray();
 public int CachedSourceCount=>sources.Count;
 public bool CanUndo=>undo.Count>0; public bool CanRedo=>redo.Count>0;
 public event EventHandler<DrawingGuidanceChangedEventArgs>? Changed;
 private static string Key(string path)=>Path.GetFullPath(path);
 public void StartBatch(IEnumerable<string> paths) {
  files.Clear();sources.Clear();sourceRecency.Clear();rules.Clear();undo.Clear();redo.Clear();BatchId=Guid.NewGuid();Revision++;
  foreach(var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))files[Key(path)]=new(){Revision=Revision};
 }
 public void Register(SourceDrawing source) {
  string key=Key(source.SourcePath);
  if(!files.TryGetValue(key,out var state))files[key]=state=new(){Revision=++Revision};
  if(state.SourceHash!=null&&!string.Equals(state.SourceHash,source.ContentHash,StringComparison.Ordinal)) {
   state.Overrides.Clear();state.OpenCuts.Clear();state.RuleIds.Clear();state.Area=null;state.Revision=++Revision;
  }
  state.SourceHash=source.ContentHash;
  state.Signatures=source.Objects.Where(o=>o.IsVisible).Select(o=>new SourceSignature(o.Layer,o.EffectiveRgb,o.Linetype,o.Kind)).Distinct().ToArray();
  state.WeakSource=new(source);
  if(sources.Remove(key,out var old))sourceRecency.Remove(old.Node);
  var node=sourceRecency.AddFirst(key);sources[key]=new(source,node);
  while(sources.Count>SourceCacheCapacity&&sourceRecency.Last is { } last){sources.Remove(last.Value);sourceRecency.RemoveLast();}
 }
 public void AddFile(string path) {string key=Key(path);if(!files.ContainsKey(key))files[key]=new(){Revision=++Revision};}
 public string? SourceHashFor(string path)=>files.GetValueOrDefault(Key(path))?.SourceHash;
 public bool HasRegisteredSource(string path)=>files.TryGetValue(Key(path),out var state)&&state.SourceHash!=null;
 /// <summary>Null on eviction: reload and Register before running a new background analysis.</summary>
 public SourceDrawing? SourceFor(string path) {
  if(!sources.TryGetValue(Key(path),out var source))return null;
  sourceRecency.Remove(source.Node);sourceRecency.AddFirst(source.Node);return source.Drawing;
 }
 private SourceDrawing? GeometryFor(string path,FileState state) {
  var source=SourceFor(path);
  return source??(state.WeakSource?.TryGetTarget(out var active)==true&&string.Equals(active.ContentHash,state.SourceHash,StringComparison.Ordinal)?active:null);
 }
 public Rect? WorkAreaFor(string path)=>files.GetValueOrDefault(Key(path))?.Area;
 public bool IsCurrent(string path,long revision)=>files.TryGetValue(Key(path),out var s)&&s.Revision==revision;
 public DrawingRoleSelection SelectionFor(string path) {
  var s=State(path);var overrides=new Dictionary<string,DrawingObjectRole>(s.Overrides,StringComparer.Ordinal);
  if(s.Area is Rect area&&GeometryFor(path,s) is { } source)foreach(var item in source.Objects) {
   if(item.Points.Count==0)continue;
   if(AreaRelation(item,area)==1)overrides[item.Id]=DrawingObjectRole.Exclude;
  }
  return new(){Revision=s.Revision,Rules=rules.Where(r=>s.RuleIds.Contains(r.Id)).ToArray(),ObjectOverrides=overrides,ConfirmedOpenCutIds=new HashSet<string>(s.OpenCuts,StringComparer.Ordinal)};
 }
 public IReadOnlyList<string> BoundaryCrossings(string path) {
  var s=State(path);if(s.Area is not Rect area||GeometryFor(path,s) is not { } source)return Array.Empty<string>();
  var roles=SourceRoleEvaluator.Evaluate(source,SelectionFor(path)).Roles;
  return source.Objects.Where(o=>o.GeometrySupported&&o.Points.Count>1&&roles.GetValueOrDefault(o.Id,o.DefaultRole)!=DrawingObjectRole.Exclude&&AreaRelation(o,area)==2).Select(o=>o.Id).ToArray();
 }
 public void EditObjects(string path,IEnumerable<string> ids,DrawingObjectRole role) {
  var s=State(path);var selected=ids.Distinct(StringComparer.Ordinal).ToArray();if(selected.Length==0)return;
  var source=GeometryFor(path,s)??throw new InvalidOperationException("Reload the source drawing before editing objects.");
  var byId=source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
  if(selected.Any(id=>!byId.ContainsKey(id)))throw new ArgumentException("Unknown source object.",nameof(ids));Save();
  foreach(string id in selected) {
   if(role==DrawingObjectRole.Automatic)s.Overrides.Remove(id);else s.Overrides[id]=role;
   s.OpenCuts.Remove(id);
   if(role==DrawingObjectRole.Cut&&!byId[id].Closed&&byId[id].GeometrySupported)s.OpenCuts.Add(id);
  }
  Touch(new[]{Key(path)});
 }
 public void SetWorkArea(string path,Rect? area) {
  if(area is Rect r&&(r.IsEmpty||!double.IsFinite(r.X)||!double.IsFinite(r.Y)||!double.IsFinite(r.Width)||!double.IsFinite(r.Height)))throw new ArgumentException("Invalid work area.",nameof(area));
  var s=State(path);if(s.Area==area)return;Save();s.Area=area;Touch(new[]{Key(path)});
 }
 public IReadOnlyList<string> PreviewRule(SourceRoleRule rule)=>files.Where(f=>f.Value.Signatures.Any(signature=>signature.Matches(rule))).Select(f=>f.Key).ToArray();
 public void ApplyRule(SourceRoleRule rule,IEnumerable<string> paths) {
  if(rule.Role==DrawingObjectRole.Automatic||string.IsNullOrWhiteSpace(rule.Id))throw new ArgumentException("Choose an explicit role and rule ID.",nameof(rule));
  if(rule.Layer==null&&rule.Rgb==null&&rule.Linetype==null&&rule.EntityType==null)throw new ArgumentException("A batch rule needs a source condition.",nameof(rule));
  var keys=paths.Select(Key).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();if(keys.Length==0)return;
  foreach(string key in keys)if(!files.ContainsKey(key))throw new ArgumentException("Rule scope contains a file outside this batch.",nameof(paths));
  Save();var affected=files.Where(f=>f.Value.RuleIds.Remove(rule.Id)).Select(f=>f.Key).Concat(keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
  rules.RemoveAll(r=>r.Id==rule.Id);rules.Add(rule);
  foreach(string key in keys)files[key].RuleIds.Add(rule.Id);Touch(affected);
 }
 public void RemoveRule(string id) {if(!rules.Any(r=>r.Id==id))return;Save();rules.RemoveAll(r=>r.Id==id);var affected=files.Where(f=>f.Value.RuleIds.Remove(id)).Select(f=>f.Key).ToArray();Touch(affected);}
 public bool Undo() {if(undo.Count==0)return false;redo.Push(Capture());Restore(undo.Pop());return true;}
 public bool Redo() {if(redo.Count==0)return false;undo.Push(Capture());Restore(redo.Pop());return true;}
 private FileState State(string path)=>files.TryGetValue(Key(path),out var s)?s:throw new ArgumentException("File is outside this batch.",nameof(path));
 private void Save(){undo.Push(Capture());redo.Clear();}
 private Snapshot Capture()=>new(rules.ToList(),files.ToDictionary(f=>f.Key,f=>f.Value.CopyControls(),StringComparer.OrdinalIgnoreCase));
 private void Restore(Snapshot snapshot) {
  rules.Clear();rules.AddRange(snapshot.Rules);
  foreach(var pair in files)if(snapshot.Files.TryGetValue(pair.Key,out var old)&&string.Equals(old.SourceHash,pair.Value.SourceHash,StringComparison.Ordinal)) {
   var s=pair.Value;s.Overrides=new(old.Overrides,StringComparer.Ordinal);s.OpenCuts=new(old.OpenCuts,StringComparer.Ordinal);s.RuleIds=new(old.RuleIds,StringComparer.Ordinal);s.Area=old.Area;
  }
  Touch(files.Keys.ToArray());
 }
 private void Touch(IReadOnlyList<string> affected){Revision++;foreach(string key in affected)if(files.TryGetValue(key,out var s))s.Revision=Revision;Changed?.Invoke(this,new(affected,Revision));}
 public void SetViewScope(string path,IEnumerable<IReadOnlyList<Point2D>> contours) {
  var p=contours.SelectMany(r=>r).ToArray();if(p.Length<3)throw new ArgumentException("Choose a closed view.",nameof(contours));
  var r=new Rect(p.Min(v=>v.X),p.Min(v=>v.Y),p.Max(v=>v.X)-p.Min(v=>v.X),p.Max(v=>v.Y)-p.Min(v=>v.Y));r.Inflate(.05,.05);SetWorkArea(path,r);
 }
 // 0 wholly inside, 1 wholly outside, 2 crossing. Enclosing paper-frame strokes are outside, not clipped.
 private static int AreaRelation(SourceObject item,Rect area) {
  if(item.Points.Count==0)return 1;
  if(item.Points.All(p=>area.Contains(new Point(p.X,p.Y))))return 0;
  if(item.Points.Any(p=>area.Contains(new Point(p.X,p.Y))))return 2;
  int count=item.Closed?item.Points.Count:item.Points.Count-1;
  for(int i=0;i<count;i++)if(Crosses(item.Points[i],item.Points[(i+1)%item.Points.Count],area))return 2;
  return 1;
 }
 private static bool Crosses(Point2D a,Point2D b,Rect r) {
  double lo=0,hi=1,dx=b.X-a.X,dy=b.Y-a.Y;
  bool Clip(double p,double q){if(Math.Abs(p)<1e-12)return q>=0;double t=q/p;if(p<0){if(t>hi)return false;lo=Math.Max(lo,t);}else{if(t<lo)return false;hi=Math.Min(hi,t);}return true;}
  return Clip(-dx,a.X-r.Left)&&Clip(dx,r.Right-a.X)&&Clip(-dy,a.Y-r.Top)&&Clip(dy,r.Bottom-a.Y)&&lo<=hi;
 }
}
public sealed class DrawingGuidanceChangedEventArgs(IReadOnlyList<string> files,long revision):EventArgs {
 public IReadOnlyList<string> Files {get;}=files;public long Revision {get;}=revision;
}
