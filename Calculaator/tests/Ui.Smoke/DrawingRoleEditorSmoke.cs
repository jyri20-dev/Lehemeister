using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;

static class DrawingRoleEditorSmoke
{
 public static void Run(Action<bool,string> check)
 {
  string directory=Path.Combine(Path.GetTempPath(),"role-editor-smoke-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
  var language=DwgTexts.LanguageProvider;
  var synchronization=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
  try
  {
   DwgTexts.LanguageProvider=()=>"en";
   string file=Path.Combine(directory,"editor.dxf");File.WriteAllText(file,"original drawing bytes");
   var source=Source(file);var session=new DrawingRoleSession();session.StartBatch(new[]{file});session.Register(source);
   var window=new DrawingRoleEditorWindow(file,Prepared(source),session);
   try
   {
    Layout(window);
    check(window.SourceCanvas.Items.Count==2,"role editor: original includes open source geometry");
    window.SourceCanvas.SetSelection(new[]{"mark"});window.ApplyRoleToSelection(DrawingObjectRole.Engrave);Pump(window.RefreshPreviewAsync());
    check(session.SelectionFor(file).ObjectOverrides["mark"]==DrawingObjectRole.Engrave,"role editor: canvas selection assigns engraving in the current file");
    var processed=Field<DrawingSourceCanvas>(window,"processed");window.SourceCanvas.SetHover(new[]{"mark"});
    check(processed.HoveredIds.Contains("engrave:mark"),"role editor: source hover highlights the matching processed engraving");
    processed.SetHover(new[]{"contour:0"});check(window.SourceCanvas.HoveredIds.Contains("cut"),"role editor: processed contour hover follows source provenance back to the original");
    processed.SetHover(new[]{"engrave:mark"});check(window.SourceCanvas.HoveredIds.Contains("mark"),"role editor: processed engraving hover highlights its original object without recursion");
    var scope=Field<ComboBox>(window,"ruleScope");var role=Field<ComboBox>(window,"ruleRole");var apply=Field<Button>(window,"applyRule");
    Click(window,"Preview effect");check(apply.IsEnabled,"role editor: a preview enables explicit batch application");
    scope.SelectedIndex=1;check(!apply.IsEnabled,"role editor: changing rule scope invalidates its effect preview");
    Click(window,"Preview effect");role.SelectedIndex=0;check(!apply.IsEnabled,"role editor: changing target role invalidates its effect preview");
    Click(window,"Preview effect");window.SourceCanvas.SetSelection(new[]{"cut"});check(!apply.IsEnabled,"role editor: selecting another source object invalidates the previous rule preview");
    int ruleCount=session.Rules.Count;apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check(session.Rules.Count==ruleCount,"role editor: stale apply action cannot publish a rule for a different selected object");
    window.SourceCanvas.SetSelection(new[]{"mark"});Click(window,"Preview effect");
    string later=Path.Combine(directory,"later.dxf");session.AddFile(later);
    apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check(session.Rules.Count==ruleCount,"role editor: a changed batch cannot apply an old affected-file preview");
    role.SelectedIndex=1;window.SourceCanvas.SetSelection(new[]{"mark"});
    // The editor keeps this immutable source even when the session cache drops it.
    for(int i=0;i<20;i++){string path=Path.Combine(directory,"cache-"+i+".dxf");session.AddFile(path);session.Register(source with {SourcePath=path,ContentHash="cache-"+i});}
    bool retained=true;try{window.ApplyRoleToSelection(DrawingObjectRole.Engrave);}catch(ArgumentException){retained=false;}
    Pump(window.RefreshPreviewAsync());check(retained&&session.SelectionFor(file).ObjectOverrides.GetValueOrDefault("mark")==DrawingObjectRole.Engrave,"role editor: an open source remains editable after session cache eviction");
    var width=Field<TextBox>(window,"realWidth");width.Text="100";Field<CheckBox>(window,"confirmed").IsChecked=true;
    File.WriteAllText(file,"changed original drawing bytes");Field<Button>(window,"accept").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    check(window.ResultParts.Count==0&&Field<TextBlock>(window,"status").Text.Contains("changed",StringComparison.OrdinalIgnoreCase),"role editor: changed original hash blocks confirmation before producing parts");
   }
   finally{window.Close();}
   File.WriteAllText(file,"original drawing bytes");
   var ambiguousSource=Source(file);var ambiguousSession=new DrawingRoleSession();ambiguousSession.StartBatch(new[]{file});ambiguousSession.Register(ambiguousSource);
   var ambiguous=new DrawingRoleEditorWindow(file,Prepared(ambiguousSource),ambiguousSession);
   try
   {
    Layout(ambiguous);ambiguous.SourceCanvas.SetSelection(new[]{"mark"});ambiguous.ApplyRoleToSelection(DrawingObjectRole.Engrave);Pump(ambiguous.RefreshPreviewAsync());
    var reviewed=ambiguous.ReviewedDrawing;
    reviewed.Contours[0].SourceObjectIds=new(){"shared-source"};
    reviewed.Contours.Add(new PreparedContour{Id=99,Selected=false,Area=100,Points=new(){new(200,0),new(210,0),new(210,10),new(200,10)},SourceObjectIds=new(){"shared-source"}});
    Field<TextBox>(ambiguous,"realWidth").Text="100";Field<CheckBox>(ambiguous,"confirmed").IsChecked=true;
    Field<Button>(ambiguous,"accept").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    check(ambiguous.ResultParts.Count==0&&Field<TextBlock>(ambiguous,"status").Text.Contains("source",StringComparison.OrdinalIgnoreCase),"role editor: shared source provenance across selected and omitted contours requires review");
   }
   finally{ambiguous.Close();}
   var blocked=new DrawingPreparationWindow();
   try
   {
    Field<TextBox>(blocked,"file").Text=file;
    var sourceWithLoss=Source(file) with {Diagnostics=new[]{new ImportDiagnostic(ImportSeverity.Blocking,"SOURCE_BINARY_FIDELITY","Algobjektide täpsus ei ole tagatud.","Source fidelity is not guaranteed.")}};
    typeof(DrawingPreparationWindow).GetField("drawing",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(blocked,Prepared(sourceWithLoss));
    Field<TextBox>(blocked,"width").Text="100";Field<CheckBox>(blocked,"confirmed").IsChecked=true;
    Field<Button>(blocked,"add").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    check(blocked.ResultParts.Count==0&&Field<TextBlock>(blocked,"status").Text.Contains("fidelity",StringComparison.OrdinalIgnoreCase),"single cleaner: blocking source fidelity cannot fall through to legacy cut-only acceptance");
   }
   finally{blocked.Close();}
   CalibratedMultiPartWidth(file,check);
   SingleReviewInvalidation(file,check);
   DwgTexts.LanguageProvider=()=>"et";var estonian=new DrawingPreparationWindow();try{check(Field<Button>(estonian,"editRoles").Content?.ToString()=="Vali joonelt / graveering","single cleaner: source role button has Estonian copy");}finally{estonian.Close();}
   DwgTexts.LanguageProvider=()=>"en";var english=new DrawingPreparationWindow();try{check(Field<Button>(english,"editRoles").Content?.ToString()=="Select source / engraving","single cleaner: source role button follows the English interface");}finally{english.Close();}
  }
  finally{DwgTexts.LanguageProvider=language;SynchronizationContext.SetSynchronizationContext(synchronization);Directory.Delete(directory,true);}
 }
 private static void CalibratedMultiPartWidth(string file,Action<bool,string> check)
 {
  var source=Source(file) with {Objects=new[]{
   new SourceObject{Id="left",Layer="CUT",GeometrySupported=true,Closed=true,DefaultRole=DrawingObjectRole.Cut,EffectiveRgb=0x00ff00,Points=new[]{new Point2D(100,200),new Point2D(200,200),new Point2D(200,250),new Point2D(100,250)}},
   new SourceObject{Id="right",Layer="CUT",GeometrySupported=true,Closed=true,DefaultRole=DrawingObjectRole.Cut,EffectiveRgb=0x00ff00,Points=new[]{new Point2D(300,200),new Point2D(400,200),new Point2D(400,250),new Point2D(300,250)}}}};
  var session=new DrawingRoleSession();session.StartBatch(new[]{file});session.Register(source);
  var window=new DrawingRoleEditorWindow(file,Prepared(source),session){WindowStartupLocation=WindowStartupLocation.Manual,Left=-32000,Top=-32000,ShowInTaskbar=false,ShowActivated=false};
  Exception? error=null;
  window.Loaded+=async(_,_)=>{
   try{await window.RefreshPreviewAsync();Field<TextBox>(window,"realWidth").Text="600";Field<CheckBox>(window,"confirmed").IsChecked=true;Field<Button>(window,"accept").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
   catch(Exception exception){error=exception;}
   finally{if(window.IsVisible)window.Close();}
  };
  bool? accepted=window.ShowDialog();
  check(error==null&&accepted==true&&window.ResultParts.Count==2&&window.ResultParts.All(p=>Math.Abs(p.WidthMm-200)<1e-7)&&Math.Abs(window.ResultWidthMm-600)<1e-7,
   "role editor: confirmed multi-part calibration retains the 600 mm union width separately from 200 mm owner widths");
 }
 private static void SingleReviewInvalidation(string file,Action<bool,string> check)
 {
  foreach(string change in new[]{"width","selection"})
  {
   var window=new DrawingPreparationWindow();
   try
   {
    Field<TextBox>(window,"file").Text=file;
    var drawing=Prepared(Source(file));drawing.Source=null;
    typeof(DrawingPreparationWindow).GetField("drawing",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(window,drawing);
    Field<TextBox>(window,"width").Text="100";
    typeof(DrawingPreparationWindow).GetMethod("RefreshList",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,null);
    typeof(DrawingPreparationWindow).GetField("reviewedRoleParts",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(window,new List<Part>{new(){Name="stale-review",EngravingPaths=new(){new(){Id="mark",Points=new(){new(10,10),new(20,15)}}}}});
    Field<CheckBox>(window,"confirmed").IsChecked=true;
    if(change=="width")Field<TextBox>(window,"width").Text="200";
    else {var contour=Field<StackPanel>(window,"list").Children.OfType<CheckBox>().First();contour.IsChecked=false;contour.IsChecked=true;}
    Field<CheckBox>(window,"confirmed").IsChecked=true;
    Field<Button>(window,"add").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    check(window.ResultParts.Count==0,"single cleaner: "+change+" change cannot reuse or silently discard a reviewed engraving");
   }
   finally{window.Close();}
  }
 }
 private static SourceDrawing Source(string file)=>new(){SourcePath=file,ContentHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))),InsUnits=4,Objects=new[]{new SourceObject{Id="cut",Layer="CUT",GeometrySupported=true,Closed=true,DefaultRole=DrawingObjectRole.Cut,EffectiveRgb=0x00ff00,Points=new[]{new Point2D(0,0),new Point2D(100,0),new Point2D(100,50),new Point2D(0,50)}},new SourceObject{Id="mark",Layer="MARK",GeometrySupported=true,DefaultRole=DrawingObjectRole.Cut,EffectiveRgb=0xffff00,Points=new[]{new Point2D(10,10),new Point2D(20,20)}}}};
 private static PreparedDrawing Prepared(SourceDrawing source)=>new(){Input=source.SourcePath,Source=source,Scale=new(){State=DwgScaleState.Assumed,FillsRealSize=true},Contours=new(){new(){Id=0,Selected=true,Area=5000,Points=source.Objects[0].Points.ToList(),SourceObjectIds=new(){"cut"}}}};
 private static T Field<T>(object target,string name)=>(T)target.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(target)!;
 private static void Layout(Window window){var content=(FrameworkElement)window.Content;content.Measure(new Size(1500,860));content.Arrange(new Rect(0,0,1500,860));content.UpdateLayout();}
 private static IEnumerable<T> Descendants<T>(DependencyObject root)where T:DependencyObject{foreach(var item in LogicalTreeHelper.GetChildren(root)){if(item is T typed)yield return typed;if(item is DependencyObject child)foreach(var nested in Descendants<T>(child))yield return nested;}}
 private static void Click(Window window,string label)=>Descendants<Button>(window).Single(b=>b.Content?.ToString()==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 private static void Pump(Task task){var frame=new DispatcherFrame();var dispatcher=Dispatcher.CurrentDispatcher;task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));if(!task.IsCompleted)Dispatcher.PushFrame(frame);task.GetAwaiter().GetResult();}
}
