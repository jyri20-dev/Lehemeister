using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.App.Wpf.Common;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using WpfPath = System.Windows.Shapes.Path;

namespace FinestSteelCalculator.App.Wpf.Views;

public sealed class DrawingPreparationWindow : Window
{
    private readonly TextBox file=new(){IsReadOnly=true},layers=new(),page=new(){Text="1"},threshold=new(){Text="160"},join=new(){Text="0.1"},width=new(),scale=new();
    private readonly DrawingOutputFolder outputFolder = new();
    // Mõõtkava ja tegelik laius on sama otsuse kaks külge: ühe muutmine arvutab teise. Raam on punane/kollane, kui mõõtkava ei ole kindel.
    private readonly TextBlock scaleInfo=new(){TextWrapping=TextWrapping.Wrap};
    private readonly Border scaleFrame=new(){BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(4),Padding=new Thickness(8,4,8,4),Margin=new Thickness(0,6,0,0),Visibility=Visibility.Collapsed};
    private bool syncingScale;
    private readonly TextBox crop=new(){Text="0;0;100;100"};
    private readonly ComboBox pdfMode=new(),rasterMode=new();
    private readonly CheckBox invert=new(){Content="Hele kujund tumedal taustal"},confirmed=new(){Content="Kontuurid ja tegelik mõõt on kontrollitud"};
    // PDF-i tiitelnurga mõõtkavas ei mahu joonise mõõt paberile: vaade võib olla katkestatud. Kasutaja kinnitab eelvaate järgi.
    private readonly TextBlock partialView=new TextBlock{TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Visibility=Visibility.Collapsed,Margin=new Thickness(0,6,0,0),
        Text="HOIATUS: joonisel märgitud mõõt ei mahu tiitelnurga mõõtkavas paberile – vaade võib olla katkestatud või osaline. Kontrolli originaali eelvaatest, et kogu detail on näha ilma katkestusjoonteta; alles siis salvesta DXF või lisa kalkulatsiooni."}.Fg("Theme.Named.WarningBrush");
    private readonly CheckBox viewComplete=new(){Content="Olen kontrollinud, et joonise vaade on täielik",Visibility=Visibility.Collapsed,Margin=new Thickness(0,4,0,0)};
    // Jüri 03.11: joonise eelvaade on valge paber mõlemas teemas (nagu originaali pilt kõrval); paberil tumedad toonid, mis on valgel
    // vähemalt 3:1 (jooned) ja 4,5:1 (tekst) – DarkOrange (2,3:1) ja LightGray (1,5:1) olid valgel halvasti loetavad.
    private static readonly Brush PaperBrush=ThemeInk.Frozen(0xFF,0xFF,0xFF),PaperWarn=ThemeInk.Frozen(0xB4,0x53,0x09),PaperOk=ThemeInk.Frozen(0x15,0x80,0x3D),
        PaperLine=ThemeInk.Frozen(0x80,0x8B,0x99),PaperText=ThemeInk.Frozen(0x4B,0x55,0x63),PaperBannerBg=ThemeInk.Frozen(0xFE,0xF3,0xC7),PaperBannerText=ThemeInk.Frozen(0x92,0x40,0x0E);
    private readonly Canvas canvas=new(){Background=PaperBrush,MinHeight=360};
    private readonly Image original=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel list=new();
    private readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap},size=new(){TextWrapping=TextWrapping.Wrap};
    private readonly DrawingRoleSession roleSession=new();
    private List<Part>? reviewedRoleParts;
    private bool roleReviewRequired,applyingRoleReview;
    private readonly Button editRoles=new(){Content="Vali joonelt / graveering"};
    private readonly Button analyze=new(){Content="Puhasta / tuvasta kontuurid"},estimate=new(){Content="Loo mõõdumudel kalkulatsiooniks"},add=new(){Content="Lisa kalkulatsiooni"},export=new(){Content="Salvesta puhas DXF"},stop=new(){Content="Peata",IsEnabled=false};
    private readonly List<UIElement> settingsControls=new();
    private PreparedDrawing? drawing;private CancellationTokenSource? cts;
    private string workspace="";private bool busy;
    // Several similar views (Jüri 08.10): the candidates are listed on the left and the operator switches between them; nothing can be added before a choice.
    // The left column is only as tall as the middle of the window (about 300 px): the views and the contours share it (3 : 2) and each scrolls on its own.
    private readonly DockPanel viewPanel=new(){Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,8),LastChildFill=true};
    private readonly ListBox viewList=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly RowDefinition viewRow=new(){Height=GridLength.Auto};
    private readonly TextBlock viewNotice=new(){TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,2,0,4)};
    private readonly TextBlock viewTitle=new(){Text="Vaated",FontWeight=FontWeights.SemiBold};
    // 2.7.27 integrator: at the window's minimum size the views got about 22 px (no card visible). The row of views keeps at least the title, the notice and one
    // whole card (viewRow.MinHeight, from the laid-out sizes), the contours keep their MinHeight; when the middle of the window is lower than that, the left
    // column keeps the minimum and scrolls as a whole (leftScroll) instead of squeezing a list to nothing.
    private readonly ScrollViewer leftScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    private readonly Grid left=new();
    private readonly WrapPanel selection=new();
    private readonly ScrollViewer contours=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MinHeight=60};
    private const double CardFallbackHeight=90;
    private bool changingView;
    private readonly int initialViewContour;
    public List<Part> ResultParts {get;private set;}=new();
    /// <summary>Operaator valis „Sorteeri joonis detailideks”: aken sulgub ja kalkulatsioon avab jooniste sorteerija (sama mis „CAD fail”).</summary>
    public bool SortRequested {get;private set;}
    public DrawingPreparationWindow() : this(null) { }
    public DrawingPreparationWindow(string? initialFile) : this(initialFile,-1) { }
    /// <param name="initialViewContour">The contour id of a view the operator has already chosen (in the batch cleaner): the window opens on that view, chosen. -1 = none.</param>
    public DrawingPreparationWindow(string? initialFile,int initialViewContour)
    {
        this.initialViewContour=initialViewContour;
        editRoles.Content=Lang=="en"?"Select source / engraving":"Vali joonelt / graveering";
        editRoles.ToolTip=Lang=="en"?"Choose source lines and keep engraving separate from cutting.":"Vali algjoonise jooned ning erista graveering lõikusest.";
        roleSession.Changed+=(_,_)=>{if(!applyingRoleReview){InvalidateReviewedRoleParts();confirmed.IsChecked=false;Enable();}};
        Title="Joonise puhastus ja teisendamine nestinguks";Width=1220;Height=860;MinWidth=1000;MinHeight=700;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty,"Theme.Named.BgBrush");
        SetResourceReference(ForegroundProperty,"Theme.Named.TextBrush");
        var root=new DockPanel{Margin=new Thickness(16)};Content=root;
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        top.Children.Add(new TextBlock{Text="DWG · DXF · PDF · SVG · JPG · PNG · BMP · TIFF · WebP",FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,8)});
        top.Children.Add(new TextBlock{Text="Eralda lõikekontuurid, eemalda mittevajalikud kujundid ning kinnita mõõtkava. Originaalfail jääb alles.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)});
        var choose=new Button{Content="Vali fail…",Width=100};choose.Click+=(_,_)=>Choose();settingsControls.Add(choose);
        var fp=new DockPanel();DockPanel.SetDock(choose,Dock.Right);fp.Children.Add(choose);fp.Children.Add(file);top.Children.Add(fp);
        top.Children.Add(outputFolder); settingsControls.Add(outputFolder);
        pdfMode.Items.Add(T("Vektorjooned"));pdfMode.Items.Add(T("Raster / skann"));pdfMode.SelectedIndex=0;
        rasterMode.Items.Add(T("Tume täidetud siluett"));rasterMode.Items.Add(T("Suletud joonega joonis"));rasterMode.SelectedIndex=0;
        var options=new WrapPanel{Margin=new Thickness(0,2,0,2)};
        void Field(string label,Control control,double w){var panel=new StackPanel{Width=w,Margin=new Thickness(0,0,12,6)};panel.Children.Add(new TextBlock{Text=label});control.Height=28;panel.Children.Add(control);options.Children.Add(panel);}
        Field("PDF/TIFF leht",page,75);Field("PDF režiim",pdfMode,155);Field("Pildi režiim",rasterMode,210);Field("Mustvalge lävi 1–254",threshold,140);Field("Otspunktide ühendus mm",join,175);
        Field("DXF kihid (komadega; tühi = automaatne)",layers,335);Field("Kärbe %: vasak;ülal;parem;all",crop,245);
        top.Children.Add(options);top.Children.Add(invert);settingsControls.Add(options);settingsControls.Add(invert);
        var action=new WrapPanel{Margin=new Thickness(0,8,0,8)};foreach(var b in new[]{analyze,estimate,stop,editRoles}){b.Margin=new Thickness(0,0,8,0);b.Padding=new Thickness(12,7,12,7);action.Children.Add(b);}top.Children.Add(action);
        estimate.ToolTip="Katkestatud tehnilise PDF-i tiitelnurga mõõtudest luuakse ristkülik. Ainult hinnanguliseks kalkulatsiooniks; see ei ole lõikejoonis.";
        editRoles.Click+=async(_,_)=>await EditSourceRoles();
        var installer=new Button{Content="Paigalda impordimootor",Padding=new Thickness(12,7,12,7),Margin=new Thickness(0,0,8,0)};
        action.Children.Add(installer);
        var batch = new Button { Content="Puhasta mitu DWG/DXF-i…", Padding=new Thickness(12,7,12,7), Margin=new Thickness(0,0,8,0) };
        action.Children.Add(batch); settingsControls.Add(batch);
        batch.Click+=(_,_)=> { var window=CreateBatchWindow(); window.Owner=this; bool? result=window.ShowDialog(); outputFolder.SelectedFolder=window.OutputDirectory; if(result==true) { ResultParts=window.ResultParts; DialogResult=true; } };
        var sorter = new Button { Content=T("Sorteeri joonis detailideks…"), Padding=new Thickness(12,7,12,7), Margin=new Thickness(0,0,8,0),
            ToolTip=T("Sildiga joonis (mitu detaili ühel lehel): vali detailid, kogused ja paksused ning lisa need kalkulatsiooni. Sama sorteerija nagu „CAD fail”.") };
        action.Children.Add(sorter); settingsControls.Add(sorter);
        sorter.Click+=(_,_)=> { SortRequested=true; DialogResult=false; };
        var document = new Button { Content=T("Pildist / PDF-ist detailid…"), Padding=new Thickness(12,7,12,7), Margin=new Thickness(0,0,8,0) };
        DockPanel.SetDock(document,Dock.Right);fp.Children.Insert(1,document); settingsControls.Add(document);
        document.Click+=async(_,_)=> { if(!await DocumentRuntimeReady(document)) return; var window=CreateDocumentWindow(); window.Owner=this; bool? result=window.ShowDialog(); outputFolder.SelectedFolder=window.OutputDirectory; if(result==true) { ResultParts=window.ResultParts; DialogResult=true; } };
        installer.Click+=async(_,_)=>
        {
            string setup=Path.Combine(WorkspacePaths.Assets,"Setup-Import.cmd");
            if(!File.Exists(setup)){status.Text=T(DwgTexts.InstallerMissing);return;}
            installer.IsEnabled=false;
            try
            {
                status.Text=T(DwgTexts.InstallerRunning);
                var start=new System.Diagnostics.ProcessStartInfo("cmd.exe")
                {
                    Arguments=BatchArguments(setup),
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                    WorkingDirectory=WorkspacePaths.Assets
                };
                using var process=System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException(T(DwgTexts.InstallerNotStarted));
                Task<string> output=process.StandardOutput.ReadToEndAsync(), errors=process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                string log=(await output) + Environment.NewLine + (await errors);
                status.Text=process.ExitCode==0
                    ? T(DwgTexts.InstallerDone)
                    : F(DwgTexts.InstallerFailed,log[^Math.Min(log.Length,1000)..]);
            }
            catch(Exception ex){status.Text=F(DwgTexts.InstallerStartFailed,DwgTexts.ExceptionText(ex,Lang));}
            finally{installer.IsEnabled=true;}
        };
        analyze.Click+=async(_,_)=>await StartAnalysis();estimate.Click+=async(_,_)=>await Analyze(true);stop.Click+=(_,_)=>cts?.Cancel();   // Analyze püüab kõik erindid ise (async void käitlejal pole kedagi, kes neid püüaks)
        var bottom=new StackPanel{Margin=new Thickness(0,10,0,0)};DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        bottom.Children.Add(size);bottom.Children.Add(partialView);bottom.Children.Add(viewComplete);
        viewComplete.Checked+=(_,_)=>Enable();viewComplete.Unchecked+=(_,_)=>Enable();
        var calibration=new WrapPanel{Margin=new Thickness(0,8,0,8)};calibration.Children.Add(new TextBlock{Text="Valitud kontuuride kogulaius päriselus (mm): ",VerticalAlignment=VerticalAlignment.Center});width.Width=125;width.Height=28;calibration.Children.Add(width);
        var scaleLabel=new TextBlock{Text="Mõõtkava ×: ",Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center,ToolTip="Päris suurus ÷ joonistatud suurus (6 = joonis on 1:6). Mõõtkava ja tegelik laius arvutavad teineteist."};
        calibration.Children.Add(scaleLabel);scale.Width=80;scale.Height=28;scale.ToolTip=scaleLabel.ToolTip;calibration.Children.Add(scale);
        confirmed.Margin=new Thickness(18,0,0,0);calibration.Children.Add(confirmed);bottom.Children.Add(calibration);scaleFrame.Child=scaleInfo;bottom.Children.Add(scaleFrame);
        var finish=new WrapPanel();foreach(var b in new[]{export,add}){b.Margin=new Thickness(0,0,10,0);b.Padding=new Thickness(14,8,14,8);finish.Children.Add(b);}bottom.Children.Add(finish);bottom.Children.Add(new ScrollViewer{Content=status,MaxHeight=110,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        export.Click+=(_,_)=>Export();add.Click+=(_,_)=>Accept();confirmed.Checked+=(_,_)=>Enable();confirmed.Unchecked+=(_,_)=>Enable();width.TextChanged+=(_,_)=>{InvalidateReviewedRoleParts();confirmed.IsChecked=false;if(!syncingScale)ScaleFromWidth();UpdateScaleInfo();Enable();};
        scale.TextChanged+=(_,_)=>{InvalidateReviewedRoleParts();confirmed.IsChecked=false;if(!syncingScale)WidthFromScale();UpdateScaleInfo();Enable();};
        foreach(var box in new[]{layers,page,threshold,join,crop})box.TextChanged+=(_,_)=>Invalidate();
        pdfMode.SelectionChanged+=(_,_)=>Invalidate();rasterMode.SelectionChanged+=(_,_)=>Invalidate();invert.Checked+=(_,_)=>Invalidate();invert.Unchecked+=(_,_)=>Invalidate();
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(300)});grid.ColumnDefinitions.Add(new());root.Children.Add(grid);
        var all=new Button{Content="Vali kõik"};var none=new Button{Content="Tühjenda"};selection.Children.Add(all);selection.Children.Add(none);
        left.RowDefinitions.Add(viewRow);left.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});left.RowDefinitions.Add(new RowDefinition{Height=new GridLength(2,GridUnitType.Star)});
        BuildViewPanel();Grid.SetRow(viewPanel,0);Grid.SetRow(selection,1);left.Children.Add(viewPanel);left.Children.Add(selection);
        all.Click+=(_,_)=>SelectAll(true);none.Click+=(_,_)=>SelectAll(false);
        contours.Content=list;Grid.SetRow(contours,2);left.Children.Add(contours);
        leftScroll.Content=left;grid.Children.Add(leftScroll);leftScroll.SizeChanged+=(_,_)=>FitLeftColumn();selection.SizeChanged+=(_,_)=>FitLeftColumn();
        var tabs=new TabControl{Margin=new Thickness(12,0,0,0)};Grid.SetColumn(tabs,1);grid.Children.Add(tabs);
        tabs.Items.Add(new TabItem{Header="Tuvastatud kontuurid",Content=canvas});tabs.Items.Add(new TabItem{Header="Originaali eelvaade",Content=original});canvas.SizeChanged+=(_,_)=>Draw();
        if(initialFile!=null) { file.Text=initialFile; Loaded+=async(_,_)=>await StartAnalysis(); }
        Closing+=(_,_)=>cts?.Cancel();Closed+=(_,_)=>{if(!busy)Cleanup();};Enable();
    }
    // Windowsi keelest sõltumatu: "12,5" = "12.5"; vigane arv annab loetava teate olekureal.
    private static double Number(string text)=>NumberInput.TryParse(text,out var v,"mm","%")?v:throw new FormatException(F(DwgTexts.SingleNumberInvalid,text));
    private static int Whole(string text)=>NumberInput.TryParseInt(text,out var v)?v:throw new FormatException(F(DwgTexts.SingleIntegerInvalid,text));
    // cmd.exe /c "tee" kaotab jutumärgid, kui tees on sulg või & (nt „Program Files (x86)”), ega leia siis faili; /s jätab need alles.
    public static string BatchArguments(string path)=>"/s /c \"\""+path+"\"\"";
    private void Choose(){var dialog=new OpenFileDialog{Filter=T(DwgTexts.SingleOpenFilter)};if(dialog.ShowDialog(this)!=true)return;reviewedRoleParts=null;roleReviewRequired=false;file.Text=dialog.FileName;Invalidate();}
    private void Invalidate(){InvalidateReviewedRoleParts();drawing=null;list.Children.Clear();ClearViews();canvas.Children.Clear();original.Source=null;confirmed.IsChecked=false;confirmed.Content=T(DwgTexts.SingleConfirmContent);width.IsReadOnly=false;scale.Text="";scaleFrame.Visibility=Visibility.Collapsed;size.Text="";partialView.Visibility=viewComplete.Visibility=Visibility.Collapsed;viewComplete.IsChecked=false;Enable();}
    private void InvalidateReviewedRoleParts(){if(applyingRoleReview)return;if(reviewedRoleParts!=null)roleReviewRequired=true;reviewedRoleParts=null;if(!IsEstimate)width.IsReadOnly=false;}
    private void Cleanup(){if(workspace.Length>0)try{Directory.Delete(workspace,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    private bool IsEstimate=>drawing?.Stats.TryGetValue("estimated_only",out var flag)==true&&flag.ValueKind==JsonValueKind.True;
    private bool IsPartialViewSuspect=>drawing?.Stats.TryGetValue("partial_view_suspect",out var flag)==true&&flag.ValueKind==JsonValueKind.True;
    private DrawingBatchPreparationWindow CreateBatchWindow() => new() { OutputDirectory = outputFolder.SelectedFolder };
    /// <summary>Jüri 4: before the first "Pildist / PDF-ist" use, check that PDF reading and OCR really start on this PC.
    /// Without PDF reading the window cannot open anything; without OCR it still works, so the user may continue.</summary>
    private async Task<bool> DocumentRuntimeReady(Button button)
    {
        string before=status.Text;button.IsEnabled=false;status.Text=UiLanguage.Translate("Kontrollin PDF-i lugemist ja tekstituvastust…",Lang);
        DocumentRuntimeStatus ready;
        try{ready=await DocumentRuntimeReadiness.CheckAsync();}
        catch(Exception ex){ready=new(DocumentRuntimeReadiness.PdfBroken,null,ex.Message);}
        finally{button.IsEnabled=true;status.Text=before;}
        if(ready.Diagnostic!=null)System.Diagnostics.Trace.WriteLine("Document runtime check: "+ready.Diagnostic);
        string title=UiLanguage.Translate("Impordimootor",Lang);
        if(!ready.PdfReady)
        {
            string text=UiLanguage.Translate(ready.PdfProblem!,Lang);status.Text=text;
            MessageBox.Show(this,text,title,MessageBoxButton.OK,MessageBoxImage.Warning);return false;
        }
        if(!ready.OcrReady)
        {
            var answer=MessageBox.Show(this,UiLanguage.Translate(ready.OcrProblem!,Lang)+"\n\n"+UiLanguage.Translate("Kas paigaldan tekstituvastuse nüüd? Programm laeb internetist umbes 37 MB ja selleks kulub mõni minut.",Lang)
                +"\n\n"+UiLanguage.Translate("Ei = ava ilma tekstituvastuseta.",Lang),title,MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
            if(answer!=MessageBoxResult.Yes)return answer==MessageBoxResult.No;
            button.IsEnabled=false;status.Text=UiLanguage.Translate("Paigaldan tekstituvastust…",Lang);
            var (installed,log)=await OcrRuntime.InstallAsync();
            button.IsEnabled=true;
            if(!installed)
            {
                status.Text=UiLanguage.Translate("Tekstituvastuse paigaldamine ebaõnnestus.",Lang);
                MessageBox.Show(this,status.Text+"\n\n"+log[^Math.Min(log.Length,800)..],title,MessageBoxButton.OK,MessageBoxImage.Warning);
                return false;
            }
            status.Text=UiLanguage.Translate("Tekstituvastus on paigaldatud.",Lang);
        }
        return true;
    }
    private DocumentPreparationWindow CreateDocumentWindow()
    {
        string extension=Path.GetExtension(file.Text).ToLowerInvariant();
        bool supported=extension is ".pdf" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tif" or ".tiff" or ".webp";
        return new(supported?file.Text:null) { OutputDirectory=outputFolder.SelectedFolder };
    }

    private async Task StartAnalysis()
    {
        if (busy) return;
        try
        {
            if (File.Exists(file.Text) && !outputFolder.EnsureSelected(this)) return;
            await Analyze(false);
        }
        catch (Exception ex) { status.Text = DwgTexts.ExceptionText(ex, Lang); }
    }

    private async Task Analyze(bool estimateOnly)
    {
        if(busy)return;
        try
        {
            if(!File.Exists(file.Text))throw new ArgumentException(T(DwgTexts.SingleChooseInput));
            var cp=crop.Text.Split(';').Select(Number).ToArray();int t=Whole(threshold.Text);if(t<1||t>254)throw new ArgumentException(T(DwgTexts.SingleThreshold));
            var req=new Dictionary<string,object>{{"input",file.Text},{"layers",layers.Text},{"page",Whole(page.Text)},
                {"threshold",t},{"tolerance",.05},{"join_tolerance",Number(join.Text)},{"crop",estimateOnly?new double[]{0,0,100,100}:cp},
                {"estimate_outline",estimateOnly},
                {"pdf_mode",pdfMode.SelectedIndex==0?"vector":"raster"},{"raster_mode",rasterMode.SelectedIndex==0?"silhouette":"line"},{"invert",invert.IsChecked==true}};
            if(estimateOnly&&!string.Equals(Path.GetExtension(file.Text),".pdf",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(T(DwgTexts.SingleEstimatePdfOnly));
            Invalidate();Cleanup();workspace=Path.Combine(Path.GetTempPath(),"FinestSteelImport",Guid.NewGuid().ToString("N"));
            cts=new();cts.CancelAfter(TimeSpan.FromMinutes(3));busy=true;Enable();status.Text=T(DwgTexts.SingleDetecting);
            drawing=await DrawingPreparationService.AnalyzeAsync(req,workspace,cts.Token,Lang);
            RefreshList();
            if(File.Exists(drawing.Preview)){var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.UriSource=new Uri(drawing.Preview);bitmap.EndInit();bitmap.Freeze();original.Source=bitmap;}
            ApplyScaleSuggestion();
            if(IsEstimate){width.IsReadOnly=true;confirmed.Content=T(DwgTexts.SingleConfirmEstimate);}
            if(IsPartialViewSuspect){partialView.Visibility=viewComplete.Visibility=Visibility.Visible;viewComplete.IsChecked=false;}
            RefreshViews();
            // a view chosen earlier in the batch cleaner is chosen here too
            int earlier=initialViewContour<0?-1:drawing.ViewCandidates.FindIndex(v=>v.ContourId==initialViewContour);
            if(earlier>=0)SwitchView(earlier);
            status.Text=Report();confirmed.IsChecked=false;Draw();
        }
        catch(OperationCanceledException){status.Text=T(DwgTexts.SingleCancelled);drawing=null;}
        catch(Exception ex)
        {
            // Varem jäi viga ainult olekureale: logis polnud midagi, mida saata.
            try{AppLogger.LogException("Puhastaja",ex,file.Text);}catch(Exception){}
            status.Text=AppLogger.IsOutOfMemory(ex)?T(DwgTexts.SingleOutOfMemory):T(DwgTexts.ExceptionText(ex,Lang));drawing=null;
        }
        finally{busy=false;cts?.Dispose();cts=null;Enable();if(!IsVisible)Cleanup();}
    }
    private void RefreshList()
    {
        list.Children.Clear();if(drawing==null)return;
        foreach(var c in drawing.Contours){var check=new CheckBox{Content=F(DwgTexts.ContourItem,c.Id+1,c.Area.ToString("0.##")),IsChecked=c.Selected,Margin=new Thickness(4),ToolTip=T(DwgTexts.ContourTip)};
            check.Checked+=(_,_)=>{c.Selected=true;SelectionChanged();};check.Unchecked+=(_,_)=>{c.Selected=false;SelectionChanged();};list.Children.Add(check);}
    }
    /// <summary>The status line of an analysis: the selection note, the scale of the selected contours, the statistics and every warning.</summary>
    private string Report()
    {
        var report=new List<string>();
        if(drawing==null)return "";
        if(drawing.Stats.TryGetValue("selection_note",out var selectionNote))report.Add(selectionNote.GetString()??"");
        if(drawing.Stats.TryGetValue("dimension_scale_message",out var scaleMessage))report.Add(scaleMessage.GetString()??"");
        if(drawing.Stats.TryGetValue("dimension_scale_warnings",out var scaleWarnings)&&scaleWarnings.ValueKind==JsonValueKind.Array)report.AddRange(scaleWarnings.EnumerateArray().Select(v=>v.GetString()??""));
        var labels=new Dictionary<string,string>{{"layers",T(DwgTexts.LabelLayers)},{"excluded_layers",T(DwgTexts.LabelExcludedLayers)},
            {"removed_entities",T(DwgTexts.LabelRemovedEntities)},{"zero_segments",T(DwgTexts.LabelZeroSegments)},{"duplicate_segments",T(DwgTexts.LabelDuplicateSegments)},
            {"open_segments_removed",T(DwgTexts.LabelOpenSegments)},{"ambiguous_components",T(DwgTexts.LabelAmbiguous)},
            {"candidate_contours",T(DwgTexts.LabelCandidates)},{"pages",T(DwgTexts.LabelPages)}};
        foreach(var entry in drawing.Stats)
        {
            if(entry.Key=="warnings"&&entry.Value.ValueKind==JsonValueKind.Array)report.AddRange(entry.Value.EnumerateArray().Select(v=>v.GetString()??""));
            else if(labels.TryGetValue(entry.Key,out var label))report.Add(label+": "+entry.Value);
        }
        return string.Join(" · ",report);
    }
    private static string Lang=>DwgTexts.Language;
    private static string T(string text)=>DwgTexts.T(text,Lang);
    private static string F(string template,params object?[] args)=>DwgTexts.Fmt(template,Lang,args);
    private bool ViewChoiceOpen=>drawing?.ViewChoiceOpen==true;
    private void BuildViewPanel()
    {
        DockPanel.SetDock(viewTitle,Dock.Top);viewPanel.Children.Add(viewTitle);
        viewNotice.SetResourceReference(TextBlock.ForegroundProperty,"Theme.Named.AccentBrush");
        DockPanel.SetDock(viewNotice,Dock.Top);viewPanel.Children.Add(viewNotice);
        viewTitle.SizeChanged+=(_,_)=>UpdateViewMinimum();viewNotice.SizeChanged+=(_,_)=>UpdateViewMinimum();
        viewPanel.Children.Add(viewList);   // fills what is left of the panel and scrolls inside it
        ScrollViewer.SetHorizontalScrollBarVisibility(viewList,ScrollBarVisibility.Disabled);   // the cards wrap inside the 300 px of the column
        viewList.SelectionChanged+=(_,_)=>{if(!changingView&&viewList.SelectedIndex>=0)ApplyView(viewList.SelectedIndex);};
    }
    private void ClearViews(){changingView=true;try{viewList.Items.Clear();}finally{changingView=false;}viewPanel.Visibility=Visibility.Collapsed;viewRow.Height=GridLength.Auto;viewRow.MinHeight=0;viewNotice.Text="";FitLeftColumn();}
    /// <summary>The row of views keeps the title, the notice and one whole card (the first card's laid-out height; before the first layout an estimate).</summary>
    private void UpdateViewMinimum()
    {
        if(viewPanel.Visibility!=Visibility.Visible||viewList.Items.Count==0){if(viewRow.MinHeight!=0){viewRow.MinHeight=0;FitLeftColumn();}return;}
        double card=viewList.Items[0] is FrameworkElement first&&first.ActualHeight>0?first.ActualHeight:CardFallbackHeight;
        double need=viewTitle.ActualHeight+viewNotice.ActualHeight+viewNotice.Margin.Top+viewNotice.Margin.Bottom
            +card+viewList.BorderThickness.Top+viewList.BorderThickness.Bottom+viewList.Padding.Top+viewList.Padding.Bottom+2+viewPanel.Margin.Bottom;
        if(Math.Abs(viewRow.MinHeight-need)>.5){viewRow.MinHeight=need;FitLeftColumn();}
    }
    /// <summary>The left column fills the middle of the window; when that is lower than the rows' minimums, it keeps the minimums and scrolls as a whole.</summary>
    private void FitLeftColumn()
    {
        double need=viewRow.MinHeight+selection.ActualHeight+contours.MinHeight;
        double height=Math.Max(need,leftScroll.ActualHeight);
        if(double.IsNaN(left.Height)||Math.Abs(left.Height-height)>.5)left.Height=height;
    }
    /// <summary>The list of the candidate views of a drawing with several similar views; hidden for a drawing with one clear main view.</summary>
    private void RefreshViews()
    {
        ClearViews();
        if(drawing==null||drawing.ViewCandidates.Count<2)return;
        changingView=true;
        try
        {
            foreach(var view in drawing.ViewCandidates)
            {
                var item=new ListBoxItem{Content=DrawingViewVisuals.Card(drawing,view,wide:false),HorizontalContentAlignment=HorizontalAlignment.Stretch};
                if(viewList.Items.Count==0)item.SizeChanged+=(_,_)=>UpdateViewMinimum();
                viewList.Items.Add(item);
            }
            viewList.SelectedIndex=drawing.ViewChosenByOperator?drawing.ActiveView:-1;
        }
        finally{changingView=false;}
        viewPanel.Visibility=Visibility.Visible;viewRow.Height=new GridLength(3,GridUnitType.Star);UpdateViewNotice();UpdateViewMinimum();
    }
    private void UpdateViewNotice()
    {
        if(drawing==null||drawing.ViewCandidates.Count<2)return;
        viewNotice.Text=drawing.ViewChoiceOpen
            ?T("Joonisel on mitu sarnast vaadet: vali lõigatav vaade. Ilma valikuta ei saa lisada ega DXF-i salvestada.")
            :drawing.ActiveView>=0?T("Vaade valitud:")+" "+(drawing.ActiveView+1)+"/"+drawing.ViewCandidates.Count
            :T("Kontuurid on käsitsi valitud.");
    }
    /// <summary>Switches to a candidate view (the operator's choice): its contours become the selection, the size and the scale of that view replace those of the
    /// previous one, the preview and the fields follow. The confirmation of the contours is cancelled - it belonged to the other view.</summary>
    private void ApplyView(int index){if(!busy)SwitchView(index);}
    private void SwitchView(int index)
    {
        if(drawing==null||!DrawingContourSelection.ChooseView(drawing,index))return;
        InvalidateReviewedRoleParts();
        RefreshList();
        confirmed.IsChecked=false;
        ApplyScaleSuggestion();
        changingView=true;try{viewList.SelectedIndex=index;}finally{changingView=false;}
        UpdateViewNotice();
        status.Text=Report();
        Draw();
    }
    private void SelectAll(bool selected){if(drawing==null||busy)return;foreach(var c in drawing.Contours)c.Selected=selected;RefreshList();SelectionChanged();}
    private void SelectionChanged()
    {
        InvalidateReviewedRoleParts();
        // Editing the contours by hand does not choose a view: a drawing whose view is still open stays open (the choice is made in the list of views, then the
        // contours can be adjusted). After a choice the hand edit leaves the list with no view selected - the selection is the operator's own now.
        if(drawing!=null&&drawing.ViewCandidates.Count>1)
        {
            if(drawing.ViewChosenByOperator){drawing.ActiveView=-1;changingView=true;try{viewList.SelectedIndex=-1;}finally{changingView=false;}}
            UpdateViewNotice();
        }
        // A width calibrated against the previous selection must never resize the new selection.
        confirmed.IsChecked=false;
        // Mõõtkava soovitus kuulub valitud kontuuridele: teise vaate mõõdud annavad teise vastuse.
        if(drawing!=null&&drawing.Hints!=null)DrawingContourSelection.UpdateScale(drawing);
        ApplyScaleSuggestion();
        Draw();
    }
    private double SelectedWidth(){var points=drawing?.Contours.Where(c=>c.Selected).SelectMany(c=>c.Points).ToList();return points is {Count:>0}?points.Max(p=>p.X)-points.Min(p=>p.X):0;}
    private double SelectedHeight(){var points=drawing?.Contours.Where(c=>c.Selected).SelectMany(c=>c.Points).ToList();return points is {Count:>0}?points.Max(p=>p.Y)-points.Min(p=>p.Y):0;}
    private static string Plain(double value)=>value.ToString("0.######",CultureInfo.InvariantCulture);
    /// <summary>Tegelik laius tühi, kui mõõtkava ei ole kindel (operaator sisestab); muidu joonistatud laius × soovitatud mõõtkava.</summary>
    private void ApplyScaleSuggestion()
    {
        string text="";
        if(drawing!=null&&SelectedWidth()>0)
        {
            if(drawing.Scale is {} decision)
            {
                if(decision.FillsRealSize&&decision.EffectiveScale>0)text=Plain(SelectedWidth()*decision.EffectiveScale);
            }
            else
            {
                if(drawing.Stats.TryGetValue("units_known",out var known)&&known.ValueKind==JsonValueKind.True)text=Plain(SelectedWidth());
                if(drawing.Stats.TryGetValue("dimension_scale",out var ds)&&ds.ValueKind==JsonValueKind.Number&&ds.TryGetDouble(out double proposed))text=Plain(SelectedWidth()*proposed);
                if(drawing.Stats.TryGetValue("dimension_scale_conflict",out var conflict)&&conflict.ValueKind==JsonValueKind.True)text="";
            }
        }
        width.Text=text;
    }
    private void ScaleFromWidth()
    {
        syncingScale=true;
        try{double source=SelectedWidth();scale.Text=source>0&&NumberInput.TryParse(width.Text,out double real,"mm")&&real>0?(real/source).ToString("0.####",CultureInfo.InvariantCulture):"";}
        finally{syncingScale=false;}
    }
    private void WidthFromScale()
    {
        syncingScale=true;
        try{double source=SelectedWidth();width.Text=source>0&&NumberInput.TryParse(scale.Text.Trim().TrimStart('×','x','X'),out double factor)&&factor>0?Plain(source*factor):"";}
        finally{syncingScale=false;}
    }
    /// <summary>Joonistatud ja päris suurus valitud kontuuril ning mõõtkava otsus; raam on punane, kui mõõtkava on teadmata või vastuoluline, oranž, kui ühik on pakutud (ühikuta joonis),
    /// kollane, kui ≠ 1 või kontrolli vajav.</summary>
    private void UpdateScaleInfo()
    {
        if(drawing==null||IsEstimate||SelectedWidth()<=0){scaleFrame.Visibility=Visibility.Collapsed;return;}
        double source=SelectedWidth(),height=SelectedHeight();
        bool known=NumberInput.TryParse(width.Text,out double real,"mm")&&real>0;
        double factor=known?real/source:0;
        var decision=drawing.Scale;
        string computed=known?F(DwgTexts.ScaleComputed,Plain(source),Plain(height),Plain(real),Plain(height*factor),factor.ToString("0.####")):F(DwgTexts.ScaleComputedUnknown,Plain(source),Plain(height));
        bool follows=decision!=null&&decision.EffectiveScale>0&&known&&Math.Abs(factor/decision.EffectiveScale-1)<1e-3;
        scaleInfo.Text=follows?decision!.Message:decision==null?computed:computed+F(DwgTexts.ScaleSuggestion,decision.Message);
        bool danger=!known||decision?.State is DwgScaleState.Conflict or DwgScaleState.Unknown&&!follows;
        bool warn=Math.Abs(factor-1)>.0005||decision?.State is DwgScaleState.Check or DwgScaleState.Assumed||(decision!=null&&!follows);
        // 2.7.31 (Jüri 21.10, vastus 15): the unit the program proposed for a unitless drawing is orange, the same colour as the batch row, until the operator changes the size
        bool attention=!danger&&follows&&decision is {UnitProposed:true};
        scaleFrame.SetResourceReference(Border.BorderBrushProperty,danger?"Theme.Named.DangerBrush":attention?"Theme.Named.AttentionBrush":warn?"Theme.Named.WarningBrush":"Theme.Named.SuccessBrush");
        scaleFrame.Visibility=Visibility.Visible;
    }
    private void Draw()
    {
        canvas.Children.Clear();if(drawing==null)return;var points=drawing.Contours.SelectMany(c=>c.Points).ToList();if(points.Count==0)return;
        double x=points.Min(p=>p.X),y=points.Min(p=>p.Y),w=points.Max(p=>p.X)-x,h=points.Max(p=>p.Y)-y;
        double scale=Math.Min(Math.Max(100,canvas.ActualWidth-40)/Math.Max(w,.001),Math.Max(100,canvas.ActualHeight-40)/Math.Max(h,.001));
        foreach(var c in drawing.Contours)
        {
            var geometry=new StreamGeometry();using(var ctx=geometry.Open()){ctx.BeginFigure(new Point(20+(c.Points[0].X-x)*scale,20+(h-c.Points[0].Y+y)*scale),false,true);foreach(var p in c.Points.Skip(1))ctx.LineTo(new Point(20+(p.X-x)*scale,20+(h-p.Y+y)*scale),true,false);}
            canvas.Children.Add(new WpfPath{Data=geometry,Stroke=IsEstimate?PaperWarn:c.Selected?PaperOk:PaperLine,
                StrokeThickness=c.Selected?1.8:1,StrokeDashArray=IsEstimate?new DoubleCollection{5,4}:null});
            // the outline of a candidate view carries the number the list of views uses
            int view=drawing.ViewCandidates.FindIndex(v=>v.ContourId==c.Id);
            var label=new TextBlock{Text=(c.Id+1).ToString()+(view>=0?" · "+T("vaade")+" "+(view+1):""),Foreground=IsEstimate?PaperWarn:c.Selected?PaperOk:PaperText,FontSize=12,FontWeight=view>=0?FontWeights.Bold:FontWeights.Normal,Background=PaperBrush};Canvas.SetLeft(label,20+(c.Points[0].X-x)*scale);Canvas.SetTop(label,20+(h-c.Points[0].Y+y)*scale);canvas.Children.Add(label);
        }
        if(IsEstimate)
        {
            var notice=new TextBlock{Text=T(DwgTexts.EstimateBanner),Foreground=PaperBannerText,
                Background=PaperBannerBg,FontSize=16,FontWeight=FontWeights.Bold,Padding=new Thickness(6)};
            Canvas.SetLeft(notice,20);Canvas.SetTop(notice,38);canvas.Children.Add(notice);
        }
        size.Text=IsEstimate
            ? F(DwgTexts.EstimateSize,SelectedWidth().ToString("0.###"),(drawing.Contours[0].Points.Max(p=>p.Y)-drawing.Contours[0].Points.Min(p=>p.Y)).ToString("0.###"))
            : F(DwgTexts.SelectedSize,drawing.Contours.Count(c=>c.Selected),drawing.Contours.Count,SelectedWidth().ToString("0.###"))+(NumberInput.TryParse(width.Text,out double realWidth,"mm")&&realWidth>0?F(DwgTexts.SelectedReal,realWidth.ToString("0.###")):"")+T(DwgTexts.SelectedTail);UpdateScaleInfo();Enable();
    }
    private void Enable(){editRoles.IsEnabled=!busy&&!string.IsNullOrWhiteSpace(file.Text)&&(Path.GetExtension(file.Text).Equals(".dxf",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(file.Text).Equals(".dwg",StringComparison.OrdinalIgnoreCase));foreach(var control in settingsControls)control.IsEnabled=!busy;list.IsEnabled=viewList.IsEnabled=!busy&&reviewedRoleParts==null;width.IsEnabled=!busy;confirmed.IsEnabled=!busy&&!ViewChoiceOpen;analyze.IsEnabled=!busy;estimate.IsEnabled=!busy&&string.Equals(Path.GetExtension(file.Text),".pdf",StringComparison.OrdinalIgnoreCase);stop.IsEnabled=busy;add.IsEnabled=!busy&&!roleReviewRequired&&drawing!=null&&drawing.Contours.Any(c=>c.Selected)&&confirmed.IsChecked==true&&!ViewChoiceOpen&&(!IsPartialViewSuspect||viewComplete.IsChecked==true);export.IsEnabled=add.IsEnabled&&!IsEstimate;}
    private List<Part> MakeParts()
    {
        if(drawing?.Source is { } source&&source.Diagnostics.Any(d=>d.Severity==ImportSeverity.Blocking))
            throw new InvalidOperationException(string.Join(Environment.NewLine,source.Diagnostics.Where(d=>d.Severity==ImportSeverity.Blocking).Select(d=>d.Text(Lang))));
        if(reviewedRoleParts!=null&&confirmed.IsChecked==true){if(drawing?.Source==null)throw new InvalidOperationException(Lang=="en"?"Read the source drawing again.":"Loe algjoonis uuesti.");DrawingRoleEditorWindow.ValidateSourceUnchanged(drawing.Source,file.Text,Lang);return reviewedRoleParts;}
        if(roleReviewRequired)throw new InvalidOperationException(Lang=="en"?"The reviewed geometry or size changed. Open Select source / engraving and confirm the roles again.":"Kontrollitud geomeetria või mõõt muutus. Ava Vali joonelt / graveering ning kinnita otstarbed uuesti.");
        if(drawing?.Source is { } unknownSource&&DrawingRoleService.MarkUnknownColorReview(drawing,unknownSource))
            throw new InvalidOperationException(Lang=="en"?"The source color is unknown. Open Select source / engraving and confirm the source roles.":"Algobjekti värv on teadmata. Ava Vali joonelt / graveering ning kinnita joonte otstarbed.");        if(drawing?.Source?.Objects.Any(o=>o.IsVisible&&o.SuggestedRole==DrawingObjectRole.Engrave&&o.DefaultRole!=DrawingObjectRole.Engrave)==true)throw new InvalidOperationException(Lang=="en"?"Choose source cutting and engraving roles first.":"Määra kõigepealt algjoonise lõikuse ja graveeringu otstarbed.");
        if(drawing!=null&&DrawingGeometryConfidence.Reason(drawing,1,Lang).Length>0)throw new InvalidOperationException(DrawingGeometryConfidence.Reason(drawing,1,Lang));
        if(ViewChoiceOpen)throw new InvalidOperationException(T(DwgTexts.SingleViewChoiceOpen));
        if(drawing==null||confirmed.IsChecked!=true)throw new InvalidOperationException(T(DwgTexts.SingleConfirm));
        if(IsPartialViewSuspect&&viewComplete.IsChecked!=true)throw new InvalidOperationException(T(DwgTexts.SinglePartialView));
        if(IsEstimate&&Math.Abs(Number(width.Text)-SelectedWidth())>.001)
            throw new InvalidOperationException(T(DwgTexts.SingleEstimateNoResize));
        var name=Path.GetFileNameWithoutExtension(file.Text)+(IsEstimate?$"_leht{Whole(page.Text)}_HINNANG":string.Empty);
        var parts=DrawingContours.MakeParts(drawing.Contours.Where(c=>c.Selected).Select(c=>c.Points),Number(width.Text),name);
        foreach(var p in parts)
        {
            p.SourceMeta["prepared_source"]=file.Text;p.SourceMeta["scale_confirmed"]=true;
            p.SourceMeta["preparation_stats"]=JsonSerializer.Serialize(drawing.Stats);
            if(IsEstimate)
            {
                p.SourceType="PDF_ESTIMATE";p.SourceMeta["estimate_only"]=true;
                if(drawing.Stats.TryGetValue("suggested_thickness_mm",out var thickness)&&thickness.ValueKind==JsonValueKind.Number&&thickness.TryGetDouble(out double mm))p.ThicknessMm=mm;
                if(drawing.Stats.TryGetValue("suggested_material",out var material))p.SourceMeta["suggested_material"]=material.GetString()??"";
                p.SourceMeta["import_status"]="warning";
                p.SourceMeta["import_diagnostics"]=$"AINULT KALKULATSIOONIKS: mõõtudest koostatud ristkülik. "+(p.ThicknessMm>0?$"Joonisel paksus {p.ThicknessMm:0.###} mm":"Joonisel paksust ei leitud (vali paksus)")
                    +(p.SourceMeta.TryGetValue("suggested_material",out var hint)?$", materjal {hint}":"")
                    +". Kontrolli valitud materjali ja masinat. Avad, sälgud, täpne mass ja lõikeaeg puuduvad. Lõikefaili eksport keelatud.";
            }
        }
        return parts;
    }
    private async Task EditSourceRoles()
    {
        if(busy)return;
        string sourceWorkspace=Path.Combine(Path.GetTempPath(),"FinestSteelImport","single-role-"+Guid.NewGuid().ToString("N"));
        try
        {
            busy=true;cts=new CancellationTokenSource(TimeSpan.FromMinutes(3));Enable();
            string input=Path.GetFullPath(file.Text);
            if(!roleSession.FilePaths.Contains(input,StringComparer.OrdinalIgnoreCase))roleSession.StartBatch(new[]{input});
            var source=await DrawingPreparationService.ReadSourceAsync(input,sourceWorkspace,cts.Token,Lang);
            roleSession.Register(source);
            var prepared=drawing??new PreparedDrawing();prepared.Source=source;
            var editor=new DrawingRoleEditorWindow(input,prepared,roleSession){Owner=this};
            if(editor.ShowDialog()!=true)return;
            applyingRoleReview=true;
            try
            {
                drawing=editor.ReviewedDrawing;RefreshList();RefreshViews();Draw();
                width.Text=editor.ResultWidthMm.ToString("0.######",CultureInfo.InvariantCulture);
                reviewedRoleParts=editor.ResultParts;roleReviewRequired=false;confirmed.IsChecked=true;width.IsReadOnly=true;
                status.Text=Lang=="en"?$"{reviewedRoleParts.Count} confirmed parts. CUT and ENGRAVE retained separately.":$"{reviewedRoleParts.Count} kinnitatud detaili. CUT ja ENGRAVE säilivad eraldi.";
            }
            finally{applyingRoleReview=false;}
        }
        catch(OperationCanceledException){status.Text=T(DwgTexts.SingleCancelled);}
        catch(Exception ex){status.Text=DwgTexts.ExceptionText(ex,Lang);}
        finally
        {
            cts?.Dispose();cts=null;busy=false;Enable();
            try{if(Directory.Exists(sourceWorkspace))Directory.Delete(sourceWorkspace,true);}catch(IOException){}catch(UnauthorizedAccessException){}
            if(!IsVisible)Cleanup();
        }
    }    private void Accept(){try{ResultParts=MakeParts();DialogResult=true;}catch(Exception ex){status.Text=DwgTexts.ExceptionText(ex,Lang);}}
    private void Export()
    {
        try
        {
            if(IsEstimate)throw new InvalidOperationException(T(DwgTexts.SingleEstimateExport));
            var parts=MakeParts();
            if(!outputFolder.EnsureSelected(this))return;
            string target=Path.Combine(outputFolder.CreateRunDirectory(),Path.GetFileNameWithoutExtension(file.Text)+"_puhas.dxf");
            if(string.Equals(Path.GetFullPath(target),Path.GetFullPath(file.Text),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(T(DwgTexts.SingleOtherName));
            PreparedDxfExportService.Export(target,parts,Lang);
            status.Text=F(DwgTexts.SingleSaved,target,parts.Count);
        }
        catch(Exception ex){status.Text=F(DwgTexts.SingleSaveFailed,DwgTexts.ExceptionText(ex,Lang));}
    }
}
