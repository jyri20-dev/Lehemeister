using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using Microsoft.Win32;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>UI-thread owner of document review; analysis, calibration and final approval are separate transitions.</summary>
public sealed partial class DocumentPreparationWindow : Window
{
    readonly DocumentImportEngine importer;
    readonly DocumentOcrEngine ocr;
    readonly DocumentExportService exportService;
    readonly DocumentScaleService scaleService=new();
    readonly DocumentDimensionAssociation association=new();
    readonly DocumentMetadataService metadataService=new();
    readonly DrawingOutputFolder outputFolder=new();
    readonly ListBox parts=new(),rings=new(),evidence=new(),metadataEvidence=new(),images=new();
    /// <summary>Jüri 3: sama nimereegel mis DXF korrastajal ja sorteerijal (12 märki, laiend ja _2TK ei loe).</summary>
    internal static readonly DocumentFileNameRule SorterNames=new(SorterHostChild.CleanName,SorterHostChild.NameProblem);
    readonly TextBlock fieldWarning=new(){TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,Margin=new(0,2,0,4)};
    readonly CheckBox quantityInName=new(){IsChecked=false,Margin=new(0,0,0,4)};
    readonly ComboBox proposals=new();
    readonly TextBox file=new(){IsReadOnly=true},pageNumber=new(){Text="1",Width=45},threshold=new(){Text="128",Width=65};
    readonly TextBox partName=new(),thickness=new(),quantity=new(),material=new(),manualLength=new(),excludeReason=new();
    readonly CheckBox automatic=new(){IsChecked=true},millimetres=new();
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap},scaleText=new(){TextWrapping=TextWrapping.Wrap},reviewHint=new(){TextWrapping=TextWrapping.Wrap};
    readonly TextBlock exportPreview=new(){TextWrapping=TextWrapping.Wrap},exportResults=new(){TextWrapping=TextWrapping.Wrap};
    readonly System.Windows.Controls.Canvas evidenceOverlay=new(){IsHitTestVisible=false,ClipToBounds=true};
    readonly Dictionary<string,DocumentScaleDecision> decisions=new();
    readonly Dictionary<string,(Point2D A,Point2D B)> manualAnchors=new();
    readonly CancellationTokenSource lifetime=new();
    bool refreshing,closed,exporting;
    int tabIndex;
    public DocumentReviewSession? Session {get;private set;}
    public DocumentDetailCanvas Canvas {get;}=new(){MinWidth=320,MinHeight=240};
    public string OutputDirectory {get=>outputFolder.SelectedFolder;set{outputFolder.SelectedFolder=value;RefreshExportPreview();}}
    public List<Part> ResultParts {get;private set;}=new();
    public DocumentExportReport? LastExportReport {get;private set;}
    public DocumentScaleDecision? ActiveDecision=>Session?.ActiveDraftId is {} id&&decisions.TryGetValue(id,out var value)?value:null;
    DocumentPartDraft? Active=>Session?.ActiveDraftId is {} id?Session.GetDraft(id):null;
    static string T(string text)=>UiLanguage.Translate(text,DwgTexts.Language);

    public DocumentPreparationWindow(string? initialFile=null):this(initialFile,new DocumentImportEngine(),new DocumentOcrEngine()){}
    public DocumentPreparationWindow(string? initialFile,DocumentImportEngine importer,DocumentOcrEngine ocr)
        :this(initialFile,importer,ocr,new DocumentExportService(null,SorterNames)){}
    public DocumentPreparationWindow(string? initialFile,DocumentImportEngine importer,DocumentOcrEngine ocr,DocumentExportService exportService)
    {
        this.importer=importer;this.ocr=ocr;this.exportService=exportService??throw new ArgumentNullException(nameof(exportService));
        Title=T("Dokumendi detailide ettevalmistus");Width=1280;Height=860;MinWidth=1000;MinHeight=650;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty,"Theme.Named.BgBrush");SetResourceReference(ForegroundProperty,"Theme.Named.TextBrush");
        NameScope.SetNameScope(this,new NameScope());
        var root=new DockPanel{Margin=new(16)};root.SetResourceReference(Panel.BackgroundProperty,"Theme.Named.BgBrush");Content=root;
        foreach(var list in new[]{parts,rings,evidence,metadataEvidence})StyleReviewList(list);
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        top.Children.Add(new TextBlock{Text=Title,FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,4)});
        top.Children.Add(new TextBlock{Text=T("Vali täielik vaade, kontrolli kontuuri ja mõõtu ning kinnita detail."),TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,8)});
        var source=new DockPanel();
        var sourceActions=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(sourceActions,Dock.Right);
        sourceActions.Children.Add(Button("OpenDocument","Ava dokument…",Choose));
        sourceActions.Children.Add(new Label{Content=T("Leht"),Target=pageNumber});
        Register("PageNumber",pageNumber,T("Leht"));sourceActions.Children.Add(pageNumber);
        sourceActions.Children.Add(Button("OpenPage","Ava leht",async()=>await OpenDocumentAsync(file.Text)));
        source.Children.Add(sourceActions);Register("SourceFile",file,T("Allikas"));source.Children.Add(file);top.Children.Add(source);
        var tools=new WrapPanel{Margin=new(0,8,0,4)};
        foreach(var (mode,label) in new[]{(DocumentCanvasMode.Select,"Vali"),(DocumentCanvasMode.WorkArea,"Tööala"),(DocumentCanvasMode.MaterialSeed,"Materjali punkt"),(DocumentCanvasMode.DrawOuter,"Välispiir"),(DocumentCanvasMode.DrawHole,"Ava"),(DocumentCanvasMode.EditVertices,"Tipud"),(DocumentCanvasMode.Calibration,"Mõõdulõik")})
        {
            var chosen=mode;tools.Children.Add(Button("Mode"+mode,label,()=>SelectMode(chosen)));
        }
        tools.Children.Add(Button("Fit","Mahuta",Canvas.Fit));
        tools.Children.Add(Button("Undo","Võta tagasi",()=>RestoreReview(false)));
        tools.Children.Add(Button("Redo","Tee uuesti",()=>RestoreReview(true)));
        top.Children.Add(tools);
        var bottom=new StackPanel{Margin=new(0,8,0,0)};DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        bottom.Children.Add(outputFolder);
        Register("ExportPreview",exportPreview,T("DXF-failide eelvaade"));
        Register("ExportResults",exportResults,T("DXF-i salvestamise tulemused"));
        var exportDetails=new StackPanel();
        exportDetails.Children.Add(exportPreview);exportDetails.Children.Add(exportResults);
        // Keep the mapping and final actions visible within the existing footer height.
        var exportFooter=new Grid();
        exportFooter.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        exportFooter.ColumnDefinitions.Add(new(){Width=new(310)});
        bottom.Children.Add(exportFooter);
        exportFooter.Children.Add(new ScrollViewer{Content=exportDetails,MaxHeight=85,Margin=new(0,0,12,0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var exportActions=new StackPanel();Grid.SetColumn(exportActions,1);exportFooter.Children.Add(exportActions);
        outputFolder.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((_,_)=>RefreshExportPreview()));
        quantityInName.Content=T("Lisa kogus failinimesse (_NTK)");Register("QuantityInName",quantityInName,T("Lisa kogus failinimesse (_NTK)"));
        quantityInName.Checked+=(_,_)=>RefreshExportPreview();quantityInName.Unchecked+=(_,_)=>RefreshExportPreview();exportActions.Children.Add(quantityInName);
        var finish=new WrapPanel();
        finish.Children.Add(Button("SaveDxf","Salvesta DXF-id",async()=>await SaveDxfAsync()));
        finish.Children.Add(Button("AddCalculation","Lisa kalkulatsiooni",AddToCalculation));exportActions.Children.Add(finish);
        status.Text=T("Vali fail, seejärel lisa detail ja määra selle tööala.");status.Margin=new(0,6,0,0);
        exportActions.Children.Add(new ScrollViewer{Content=status,MaxHeight=65,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new(170)});grid.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star),MinWidth=320});grid.ColumnDefinitions.Add(new(){Width=new(300)});root.Children.Add(grid);
        var left=new DockPanel{Margin=new(0,0,10,0)};
        grid.Children.Add(new ScrollViewer{Content=left,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        var leftHeader=new StackPanel();DockPanel.SetDock(leftHeader,Dock.Top);left.Children.Add(leftHeader);
        leftHeader.Children.Add(Heading("Detailid"));leftHeader.Children.Add(Button("AddDetail","Lisa detail",AddDetail));
        Register("Parts",parts,T("Detailid"));left.Children.Add(parts);
        var analysisControls=new StackPanel();DockPanel.SetDock(analysisControls,Dock.Bottom);left.Children.Insert(1,analysisControls);
        var center=new DockPanel();Grid.SetColumn(center,1);grid.Children.Add(center);
        reviewHint.Text=T("Vali töörežiim; rullik suumib, keskmine hiirenupp nihutab. Enter sulgeb kontuuri, Esc katkestab.");reviewHint.Margin=new(0,0,0,6);
        DockPanel.SetDock(reviewHint,Dock.Top);center.Children.Add(reviewHint);
        var canvasGrid=new Grid{ClipToBounds=true};canvasGrid.Children.Add(Canvas);canvasGrid.Children.Add(evidenceOverlay);center.Children.Add(canvasGrid);
        AutomationProperties.SetName(Canvas,T("Dokumendi pilt ja kontuurid"));KeyboardNavigation.SetTabIndex(Canvas,tabIndex++);
        var right=new DockPanel{Margin=new(12,0,0,0)};Grid.SetColumn(right,2);grid.Children.Add(right);
        var confirm=Button("ConfirmPart","Kinnita detail",ConfirmPart);confirm.Margin=new(0,8,0,0);DockPanel.SetDock(confirm,Dock.Bottom);right.Children.Add(confirm);
        var fields=new StackPanel();right.Children.Add(new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        automatic.Content=T("Automaatne lävi");Register("AutomaticThreshold",automatic,T("Automaatne lävi"));analysisControls.Children.Add(automatic);
        Field(analysisControls,"Lävi 1–254","Threshold",threshold);
        analysisControls.Children.Add(Button("Analyze","Tuvasta kontuurid",async()=>await AnalyzeActiveAsync()));
        analysisControls.Children.Add(Button("CancelAnalysis","Peata analüüs",CancelAnalysis));
        Field(analysisControls,"Kontuuriettepanek","Proposals",proposals);
        Field(fields,"Nimi","PartName",partName);Field(fields,"Paksus mm","Thickness",thickness);
        fieldWarning.SetResourceReference(TextBlock.ForegroundProperty,"Theme.Named.DangerBrush");Register("FieldWarning",fieldWarning,T("Väljade hoiatus"));fields.Children.Add(fieldWarning);
        Field(fields,"Kogus (valikuline)","Quantity",quantity);Field(fields,"Materjal (valikuline)","Material",material);
        fields.Children.Add(Button("ApplyMetadata","Rakenda väljad",ApplyMetadata));
        fields.Children.Add(Heading("Väljade ettepanekud ja allikad"));
        Register("MetadataEvidence",metadataEvidence,T("Väljade ettepanekud ja allikad"));metadataEvidence.MaxHeight=210;
        ScrollViewer.SetHorizontalScrollBarVisibility(metadataEvidence,ScrollBarVisibility.Disabled);fields.Children.Add(metadataEvidence);
        fields.Children.Add(Button("UseMetadata","Kasuta teksti ettepanekut",UseMetadataSuggestions));
        fields.Children.Add(Heading("Mõõdutõendid"));Register("Evidence",evidence,T("Mõõdutõendid"));evidence.MaxHeight=90;fields.Children.Add(evidence);
        fields.Children.Add(scaleText);
        fields.Children.Add(Button("ApproveScale","Kinnita mõõtkava",ApproveScale));
        Field(fields,"Käsimõõt mm","ManualLength",manualLength);fields.Children.Add(Button("MeasureScale","Arvuta käsimõõdust",MeasureScale));
        fields.Children.Add(Heading("Kontuuride rollid"));Register("Rings",rings,T("Kontuuride rollid"));rings.MaxHeight=95;fields.Children.Add(rings);
        var roles=new WrapPanel();
        foreach(var (role,label) in new[]{(DocumentRingRole.Outer,"Välispiir"),(DocumentRingRole.Hole,"Ava"),(DocumentRingRole.Exclude,"Jäta välja")})
        {var chosen=role;roles.Children.Add(Button("Role"+role,label,()=>SetRole(chosen)));}
        roles.Children.Add(Button("CloseRing","Sulge kontuur",CloseRing));roles.Children.Add(Button("DeleteSelection","Kustuta valik",DeleteSelected));fields.Children.Add(roles);
        Field(fields,"Väljajätmise põhjus","ExclusionReason",excludeReason);
        fields.Children.Add(Button("ExcludeEvidence","Jäta tõend välja",ExcludeEvidence));
        fields.Children.Add(Heading("Pildid tööalas"));Register("Images",images,T("Pildid tööalas"));images.MaxHeight=80;StyleReviewList(images);fields.Children.Add(images);
        fields.Children.Add(Button("ToggleImage","Jäta pilt välja / võta tagasi",ToggleImage));
        millimetres.Content=T("Arvud on millimeetrites");Register("Millimetres",millimetres,T("Arvud on millimeetrites"));fields.Children.Add(millimetres);
        fields.Children.Add(new TextBlock{Text=T("Kontuur on pildi lähendus; kontrolli sobivust enne lõikamist."),TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,0)});
        WireReview();
        int order=0;
        foreach(string name in new[]{"OpenDocument","PageNumber","OpenPage","ModeSelect","ModeWorkArea","ModeMaterialSeed","ModeDrawOuter","ModeDrawHole","ModeEditVertices","ModeCalibration","Fit","Undo","Redo","Parts","AddDetail","AutomaticThreshold","Threshold","Analyze","CancelAnalysis","Proposals","PartName","Thickness","Quantity","Material","ApplyMetadata","MetadataEvidence","UseMetadata","Evidence","ApproveScale","ManualLength","MeasureScale","Rings","RoleOuter","RoleHole","RoleExclude","CloseRing","DeleteSelection","ExclusionReason","ExcludeEvidence","Millimetres","ConfirmPart","SaveDxf","AddCalculation"})
            KeyboardNavigation.SetTabIndex((FrameworkElement)FindName(name),2*order++);
        KeyboardNavigation.SetTabIndex(Canvas,39);
        PreviewKeyDown+=(_,e)=>
        {
            if(Keyboard.FocusedElement is TextBox||Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.Z){RestoreReview(false);e.Handled=true;}
            if(e.Key==Key.Y){RestoreReview(true);e.Handled=true;}
        };
        Canvas.SizeChanged+=(_,_)=>{if(Canvas.Viewport==Affine2D.Identity)Canvas.Fit();DrawEvidence();};
        Canvas.ViewportChanged+=(_,_)=>DrawEvidence();
        Canvas.PreviewFailed+=detail=>Problem("Dokumendi avamine ei õnnestunud. Vali toetatud fail või paigalda impordimootor.",detail);
        Closing+=(_,_)=>{closed=true;lifetime.Cancel();CancelPending();};
        Closed+=(_,_)=>CleanupWhenClosed();
        if(initialFile!=null){file.Text=initialFile;Loaded+=async(_,_)=>{if(Session==null)await OpenDocumentAsync(initialFile);};}
        Refresh();
    }
    void SelectMode(DocumentCanvasMode mode)
    {
        Canvas.Mode=mode;Canvas.Focus();
        foreach(var value in Enum.GetValues<DocumentCanvasMode>())
            if(FindName("Mode"+value) is Button button){button.FontWeight=value==mode?FontWeights.Bold:FontWeights.Normal;button.BorderThickness=new(value==mode?2:1);}
        string label=(FindName("Mode"+mode) as Button)?.Content?.ToString()??"";
        reviewHint.Text=label+" · "+T(mode==DocumentCanvasMode.Calibration?"Klõpsa mõõdulõigu mõlemal otsal ja sisesta selle tegelik pikkus.":"Vali töörežiim; rullik suumib, keskmine hiirenupp nihutab. Enter sulgeb kontuuri, Esc katkestab.");
    }
    Button Button(string name,string label,Action action)
    {
        var button=new Button{Content=T(label),Margin=new(0,0,6,5),Padding=new(9,5,9,5)};
        Register(name,button,T(label));button.Click+=(_,_)=>{try{action();}catch(Exception ex){Problem("Kontrolli kontuuri, ava rolle, metaandmeid ja kinnita mõõtkava uuesti.",ex.Message);}};return button;
    }
    void Register(string name,FrameworkElement element,string label)
    {element.Name=name;RegisterName(name,element);AutomationProperties.SetName(element,label);KeyboardNavigation.SetTabIndex(element,tabIndex++);}
    void Field(Panel panel,string label,string name,Control control)
    {Register(name,control,T(label));panel.Children.Add(new Label{Content=T(label),Target=control,Padding=new(0,6,0,3)});control.MinHeight=28;panel.Children.Add(control);}
    static TextBlock Heading(string label)=>new(){Text=T(label),FontWeight=FontWeights.SemiBold,Margin=new(0,8,0,6)};
    static void StyleReviewList(ListBox list)
    {
        list.SetResourceReference(Control.BackgroundProperty,"Theme.Background.FFFFFF");
        list.SetResourceReference(Control.ForegroundProperty,"Theme.Named.TextBrush");
        list.SetResourceReference(Control.BorderBrushProperty,"Theme.BorderBrush.D1D9E6");
        var style=new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Theme.Named.TextBrush")));
        style.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
        style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(5)));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        border.SetBinding(Border.PaddingProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));border.AppendChild(presenter);
        style.Setters.Add(new Setter(Control.TemplateProperty,new ControlTemplate(typeof(ListBoxItem)){VisualTree=border}));
        var selected=new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true};
        selected.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension("Theme.Named.Accent2Brush")));
        selected.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Theme.Foreground.FFFFFF")));style.Triggers.Add(selected);
        list.ItemContainerStyle=style;
    }
    void Problem(string message,string? diagnostic=null)
    {status.Text=T(message);if(diagnostic!=null)System.Diagnostics.Trace.WriteLine("Document review: "+diagnostic);}
    void Choose()
    {
        var picker=new OpenFileDialog{Filter=T("Dokumendid")+"|*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.webp"};
        if(picker.ShowDialog(this)==true)_=OpenDocumentAsync(picker.FileName);
    }
}
