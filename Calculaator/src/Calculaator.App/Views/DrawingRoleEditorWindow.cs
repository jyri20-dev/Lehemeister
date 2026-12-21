using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>One review surface for original object roles and the actual resulting cut contours.</summary>
public sealed partial class DrawingRoleEditorWindow : Window {
 private readonly string file;
 private readonly DrawingRoleSession session;
 private PreparedDrawing drawing;
 private SourceDrawing? sourceSnapshot;
 private DrawingRoleAnalysis? analysis;
 private readonly DrawingSourceCanvas original=new(),processed=new();
 private readonly ListBox objects=new(){SelectionMode=SelectionMode.Extended,MinWidth=240};
 private readonly ComboBox views=new(){MinWidth=250};
 private readonly ComboBox ruleScope=new(){MinWidth=150},ruleRole=new(){MinWidth=120};
 private readonly TextBox realWidth=new(){Width=120};
 private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap},selectionInfo=new(){TextWrapping=TextWrapping.Wrap},rulePreview=new(){TextWrapping=TextWrapping.Wrap};
 private readonly CheckBox confirmed=new(){Margin=new Thickness(0,8,0,8)};
 private readonly Button accept=new(),applyRule=new();
 private readonly string workspace=Path.Combine(Path.GetTempPath(),"FinestSteelImport","role-"+Guid.NewGuid().ToString("N"));
 private CancellationTokenSource? analysisCancellation;
 private bool suppress,analysing,closed,syncingHover;
 private SourceRoleRule? pendingRule;
 private Guid pendingBatch; private long pendingSessionRevision; private int pendingScope,pendingTargetRole;
 private string[] pendingSelection=Array.Empty<string>(),pendingFiles=Array.Empty<string>();
 private DrawingObjectRole lastRole=DrawingObjectRole.Engrave;
 public DrawingSourceCanvas SourceCanvas=>original;
 public string FilePath=>file;
 public PreparedDrawing ReviewedDrawing=>drawing;
 public List<Part> ResultParts {get;private set;}=new();
 public long ResultRevision {get;private set;}
 public double ResultWidthMm {get;private set;}
 private string Lang=>DwgTexts.Language;
 private string T(string et,string en)=>Lang=="en"?en:et;
 private SourceDrawing? Source=>sourceSnapshot;
 public DrawingRoleEditorWindow(string path,PreparedDrawing initial,DrawingRoleSession roleSession) {
  file=Path.GetFullPath(path);drawing=initial;sourceSnapshot=initial.Source;session=roleSession;
  RegisterCurrentSource();
  Title=T("Joonise valik: ","Drawing review: ")+Path.GetFileName(file);
  Width=1500;Height=860;MinWidth=1080;MinHeight=620;WindowStartupLocation=WindowStartupLocation.CenterOwner;
  SetResourceReference(BackgroundProperty,"Theme.Named.BgBrush");SetResourceReference(ForegroundProperty,"Theme.Named.TextBrush");
  objects.SetResourceReference(Control.BackgroundProperty,"Theme.Named.BgBrush");
  objects.SetResourceReference(Control.ForegroundProperty,"Theme.Named.TextBrush");
  // The default WPF item template paints its own inactive selection over the application's theme.
  var itemBorder=new FrameworkElementFactory(typeof(Border));
  itemBorder.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
  itemBorder.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
  var itemContent=new FrameworkElementFactory(typeof(ContentPresenter));
  itemContent.SetValue(ContentPresenter.ContentSourceProperty,"Content");itemBorder.AppendChild(itemContent);
  var itemStyle=new Style(typeof(ListBoxItem),TryFindResource(typeof(ListBoxItem)) as Style);
  itemStyle.Setters.Add(new Setter(Control.TemplateProperty,new ControlTemplate(typeof(ListBoxItem)){VisualTree=itemBorder}));
  objects.ItemContainerStyle=itemStyle;
  Build();
  session.Changed+=SessionChanged;
  original.SelectionChanged+=(_,_)=>SyncSourceSelection();
  original.WorkAreaChanged+=(_,_)=>{if(!suppress){RegisterCurrentSource();InvalidateRulePreview();session.SetWorkArea(file,original.WorkArea);}};
  processed.SelectionChanged+=(_,_)=>{if(suppress)return;RegisterCurrentSource();InvalidateRulePreview();foreach(var c in drawing.Contours)c.Selected=processed.SelectedIds.Contains("contour:"+c.Id);drawing.ViewChosenByOperator=true;drawing.ActiveView=-1;confirmed.IsChecked=false;var picked=drawing.Contours.Where(c=>c.Selected).ToArray();if(picked.Length==1&&picked[0].Area>=drawing.Contours.Max(c=>c.Area)*.05){session.SetViewScope(file,picked.Select(c=>(IReadOnlyList<Point2D>)c.Points));return;}DrawingContourSelection.UpdateScale(drawing,Lang);UpdateWidth();UpdateState();};
  original.ViewChanged+=(_,_)=>processed.SetView(original.Zoom,original.Pan);
  processed.ViewChanged+=(_,_)=>original.SetView(processed.Zoom,processed.Pan);
  original.HoverChanged+=(_,_)=>SyncHover(true);processed.HoverChanged+=(_,_)=>SyncHover(false);
  Loaded+=async(_,_)=>{original.Fit();await RefreshPreviewAsync();};
  Closing+=(_,_)=>{closed=true;session.Changed-=SessionChanged;analysisCancellation?.Cancel();};
  Closed+=(_,_)=>{try{if(Directory.Exists(workspace))Directory.Delete(workspace,true);}catch(IOException){}catch(UnauthorizedAccessException){}};
  RefreshObjects();RefreshProcessed();UpdateWidth();UpdateState();
 }
 private Button Button(string et,string en,Action action) {var b=new Button{Content=T(et,en),Margin=new Thickness(0,0,6,6),Padding=new Thickness(10,5,10,5)};b.Click+=(_,_)=>{try{action();}catch(Exception ex){status.Text=ex.Message;}};return b;}
 private void Build() {
  var root=new DockPanel{Margin=new Thickness(14)};Content=root;
  var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
  top.Children.Add(new TextBlock{Text=T("Määra joonte otstarve ja kontrolli tulemust","Assign source roles and check the result"),FontSize=21,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,6)});
  top.Children.Add(new TextBlock{Text=T("Klõpsa algjoonise joonel. Kattuvate objektide vahel liikumiseks klõpsa uuesti; Ctrl lisab valikusse. Vali lõigatav vaade või piiritle detaili ala.","Click a source line. Click again to cycle overlapping objects; Ctrl adds to the selection. Choose the cut view or select a work area."),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)});
  var tools=new WrapPanel();top.Children.Add(tools);
  tools.Children.Add(Button("Lõikus","Cut",()=>ApplyRoleToSelection(DrawingObjectRole.Cut)));
  tools.Children.Add(Button("Graveering","Engrave",()=>ApplyRoleToSelection(DrawingObjectRole.Engrave)));
  tools.Children.Add(Button("Jäta välja","Exclude",()=>ApplyRoleToSelection(DrawingObjectRole.Exclude)));
  tools.Children.Add(Button("Automaatne","Automatic",()=>ApplyRoleToSelection(DrawingObjectRole.Automatic)));
  tools.Children.Add(Button("Tagasi","Undo",()=>session.Undo()));tools.Children.Add(Button("Edasi","Redo",()=>session.Redo()));
  var area=new CheckBox{Content=T("Piiritle detaili ala","Select work area"),Margin=new Thickness(12,5,8,6)};area.Checked+=(_,_)=>original.WorkAreaMode=true;area.Unchecked+=(_,_)=>original.WorkAreaMode=false;tools.Children.Add(area);
  tools.Children.Add(Button("Tühjenda ala","Clear area",()=>session.SetWorkArea(file,null)));
  tools.Children.Add(Button("Mahuta joonis","Fit drawing",()=>original.Fit()));
  var viewLine=new WrapPanel{Margin=new Thickness(0,2,0,8)};top.Children.Add(viewLine);
  viewLine.Children.Add(new TextBlock{Text=T("Detailivaade: ","Part view: "),VerticalAlignment=VerticalAlignment.Center});viewLine.Children.Add(views);
  views.SelectionChanged+=(_,_)=>{if(suppress||views.SelectedIndex<0)return;RegisterCurrentSource();InvalidateRulePreview();if(DrawingContourSelection.ChooseView(drawing,views.SelectedIndex,Lang)){confirmed.IsChecked=false;session.SetViewScope(file,drawing.Contours.Where(c=>c.Selected).Select(c=>(IReadOnlyList<Point2D>)c.Points));}};
  viewLine.Children.Add(new TextBlock{Text=T("   Tegelik laius mm: ","   Actual width mm: "),VerticalAlignment=VerticalAlignment.Center});viewLine.Children.Add(realWidth);
  realWidth.TextChanged+=(_,_)=>{if(!suppress)confirmed.IsChecked=false;UpdateState();};
  var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
  var ruleLine=new WrapPanel{Margin=new Thickness(0,8,0,0)};bottom.Children.Add(ruleLine);
  ruleScope.ItemsSource=new[]{T("Kiht + värv","Layer + color"),T("Ainult värv","Color only"),T("Ainult kiht","Layer only"),T("Kiht + värv + joone tüüp","Layer + color + line type")};ruleScope.SelectedIndex=0;
  ruleRole.ItemsSource=new[]{T("Lõikus","Cut"),T("Graveering","Engrave"),T("Jäta välja","Exclude")};ruleRole.SelectedIndex=1;
  ruleLine.Children.Add(new TextBlock{Text=T("Sama komplekti reegel: ","Rule for this batch: "),VerticalAlignment=VerticalAlignment.Center});ruleLine.Children.Add(ruleScope);ruleLine.Children.Add(ruleRole);
  ruleScope.SelectionChanged+=(_,_)=>InvalidateRulePreview();ruleRole.SelectionChanged+=(_,_)=>InvalidateRulePreview();
  ruleLine.Children.Add(Button("Vaata mõju","Preview effect",PreviewRule));
  applyRule.Content=T("Rakenda komplektile","Apply to batch");applyRule.Padding=new Thickness(10,5,10,5);applyRule.Margin=new Thickness(6,0,0,6);applyRule.IsEnabled=false;
  applyRule.Click+=(_,_)=>ApplyPendingRule();ruleLine.Children.Add(applyRule);
  bottom.Children.Add(rulePreview);
  confirmed.Content=T("Kontuurid, avad, mõõt ja graveering on kontrollitud","Contours, holes, size and engraving have been checked");confirmed.Checked+=(_,_)=>UpdateState();confirmed.Unchecked+=(_,_)=>UpdateState();bottom.Children.Add(confirmed);
  var finish=new WrapPanel();bottom.Children.Add(finish);accept.Content=T("Kinnita detailid","Confirm parts");accept.Padding=new Thickness(14,7,14,7);accept.Margin=new Thickness(0,0,8,5);accept.Click+=(_,_)=>Accept();finish.Children.Add(accept);finish.Children.Add(Button("Sulge","Close",Close));
  var scroller=new ScrollViewer{Content=status,MaxHeight=100,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};bottom.Children.Add(scroller);
  var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(270)});grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new());root.Children.Add(grid);
  var left=new DockPanel{Margin=new Thickness(0,0,10,0)};Grid.SetColumn(left,0);grid.Children.Add(left);
  var info=new StackPanel();DockPanel.SetDock(info,Dock.Top);left.Children.Add(info);info.Children.Add(new TextBlock{Text=T("Algobjektid","Source objects"),FontWeight=FontWeights.SemiBold});info.Children.Add(selectionInfo);left.Children.Add(objects);
  objects.SelectionChanged+=(_,_)=>{if(!suppress)original.SetSelection(objects.SelectedItems.OfType<SourceChoice>().Select(o=>o.Item.Id));};
  AddCanvas(grid,original,1,T("Algne joonis ja värvid","Original drawing and colors"));AddCanvas(grid,processed,2,T("Lõikus ja graveering pärast valikut","Cut and engraving after selection"));
 }
 private static void AddCanvas(Grid grid,DrawingSourceCanvas canvas,int column,string title){var dock=new DockPanel{Margin=new Thickness(0,0,column==1?8:0,0)};Grid.SetColumn(dock,column);grid.Children.Add(dock);var label=new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,5)};DockPanel.SetDock(label,Dock.Top);dock.Children.Add(label);dock.Children.Add(new Border{BorderThickness=new Thickness(1),BorderBrush=System.Windows.Media.Brushes.SlateGray,Child=canvas});}
 private sealed record SourceChoice(SourceObject Item,string Description) {public override string ToString()=>Description;}
}