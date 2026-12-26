// UI smoke and grid input safety: dotnet run -c Release --project tests/Ui.Smoke
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

// Every page, window and user control of the app is built the way the app builds it, on an STA thread and off-screen:
// nothing is shown and no window is opened. Loaded handlers can still run: a page laid out here reports IsLoaded, and the
// sections that construct `new MainWindow()` (main window menu, UI layout, FinalCheckSmoke) let its Loaded handler run
// LoadSharedConfigAsync against the test ConfigData, so SharedState may hold that config afterwards. Every Loaded handler
// must therefore stay dialog-free (no message box, no modal window – a suite waiting on a dialog never finishes); the
// database is never opened. XAML is parsed against the real App.xaml resources, templates are applied and the view is
// laid out. A style that App.xaml lacks throws here instead of closing the app when a user opens the section. Then the
// calculation and technology grids and the sets box are used the way a planner uses them.
// 2.7.17: krahhilogimise jaotis (CrashLoggingSmoke.cs) käivitab sama exe lapsprotsessina, mis meelega ebaõnnestub; midagi ei näidata.
// STEP-import: võltstöötaja (StepImportSmoke.cs käivitab sama exe lapsprotsessina; aknaid ei näidata).
if (args.Length > 0 && args[0] == StepStubWorker.Flag) return StepStubWorker.Run(args);
if (args.Length > 0 && args[0] == "--crash-child") return CrashChild.Run(args);
if (args.Length > 0 && args[0] == "--crash-probe") return CrashChild.Probe(args);   // käsitsi vastuvõtuproov (A5), mitte komplekti osa
// Arenduse abi: "-- --only <tekst>" käivitab ainult jaotised, mille pealkirjas on see tekst (komplekt ise jookseb alati tervikuna).
string? onlySections = args.Length > 1 && args[0] == "--only" ? args[1] : null;
// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
Console.OutputEncoding = Encoding.UTF8;
int passed = 0, failed = 0;
void Check(bool condition, string name) { Console.WriteLine((condition ? "PASS: " : "FAIL: ") + name); if (condition) passed++; else failed++; }

// 2.7.17 (integraator): kogu komplekti logi (app.log, nestingu jooksu plokid, tõendikaustad) läheb ajutisse kausta, mitte kasutaja
// %LOCALAPPDATA%\FinestSteelCalculator\Logs-i; jaotised, mis suunavad logi ise, taastavad selle kausta (mitte vaikekausta).
string userAppLog = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator", "Logs", "app.log");
long userAppLogBefore = File.Exists(userAppLog) ? new FileInfo(userAppLog).Length : -1;
string smokeLogDir = Path.Combine(Path.GetTempPath(), $"calculaator-smoke-applog-{Environment.ProcessId}-{Guid.NewGuid():N}");
AppLogger.SetLogDirectory(smokeLogDir);

Exception? crash = null;
var sta = new Thread(() => { try { Run(); } catch (Exception ex) { crash = ex; } });
sta.SetApartmentState(ApartmentState.STA);
sta.Start();
sta.Join();
if (crash != null) ExceptionDispatchInfo.Capture(crash).Throw();
long userAppLogAfter = File.Exists(userAppLog) ? new FileInfo(userAppLog).Length : -1;
Check(userAppLogAfter == userAppLogBefore, $"the suite did not write into the user's app.log (length {userAppLogBefore} → {userAppLogAfter}); its log went to a temporary folder");
AppLogger.SetLogDirectory(null);
try { Directory.Delete(smokeLogDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
Console.WriteLine($"UI smoke: {passed} checks passed, {failed} failed.");
return failed == 0 ? 0 : 1;

void Run()
{
    // 2.7.31: automaatne nesting (1,5 s taimer igal lehel) on testides väljas – testid panevad paigutuse ise ja paljud lehed jäävad elama.
    NestPage.AutoNestSuspended = true;
    // Pure host tests run before constructing WPF or initializing user-facing services.
    if (onlySections == "document runtime") { DocumentRuntimeSmoke.Run(Check); return; }
    var dispatcherErrors = new List<Exception>();
    Dispatcher.CurrentDispatcher.UnhandledException += (_, e) => { dispatcherErrors.Add(e.Exception); e.Handled = true; };
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");

    // Application's constructor posts normal startup. Capture only that synchronous construction
    // scope and fail closed if WPF no longer posts exactly the expected Send operation.
    var dispatcher=Dispatcher.CurrentDispatcher;
    var startupOperations=new List<DispatcherOperation>();
    var constructionThread=Thread.CurrentThread;
    bool postedOnConstructionThread=true;
    void CaptureStartup(object? sender,DispatcherHookEventArgs e)
    {
        postedOnConstructionThread&=ReferenceEquals(Thread.CurrentThread,constructionThread);
        startupOperations.Add(e.Operation);
    }
    App app;
    dispatcher.Hooks.OperationPosted+=CaptureStartup;
    try { app=new App(); }
    finally { dispatcher.Hooks.OperationPosted-=CaptureStartup; }
    if(!postedOnConstructionThread||startupOperations.Count!=1||
       startupOperations[0].Dispatcher!=dispatcher||startupOperations[0].Priority!=DispatcherPriority.Send||
       !startupOperations[0].Abort())
        throw new InvalidOperationException("Smoke host could not isolate the single Application startup operation.");
    app.InitializeComponent();                                   // App.xaml as the app has it: no stand-in styles
    // Normal App startup initializes the user's database and queues configuration-import dialogs.
    // Application.StartupUri rejects null; use the same field reset as App's self-test host.
    typeof(Application).GetField("_startupUri", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(app, null);
    app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
    string configDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
    string dbPath = Path.Combine(Path.GetTempPath(), $"fscc-ui-smoke-{Environment.ProcessId}.sqlite"); // never opened
    ServiceLocator.Register(configDir, dbPath);                  // MainWindow takes the explicitly registered test services here
    var services = new Dictionary<Type, object>
    {
        [typeof(IDxfImportService)] = ServiceLocator.Get<IDxfImportService>(),
        [typeof(INestingService)] = ServiceLocator.Get<INestingService>(),
        [typeof(SettingsRepository)] = ServiceLocator.Get<SettingsRepository>(),
        [typeof(ISettingsRepository)] = ServiceLocator.Get<SettingsRepository>(),
        [typeof(QuoteRepository)] = new QuoteRepository(dbPath),
        [typeof(FinestSteelCalculator.App.Wpf.Services.SorterSession)] = FinestSteelCalculator.App.Wpf.Services.SorterSession.Start(null, 64L * 1024 * 1024, TimeSpan.FromSeconds(5)),   // S2: ContourPickWindow (no drawing open)
    };
    var dxf = (IDxfImportService)services[typeof(IDxfImportService)];
    bool normalStartupRaised=false;
    app.Startup+=(_,_)=>normalStartupRaised=true;
    Pump();                                                     // verify the aborted startup stays inert when the queue runs
    Check(startupOperations[0].Status==DispatcherOperationStatus.Aborted&&!normalStartupRaised&&app.StartupUri==null&&app.Windows.Count==0,
        "smoke host: queued startup opens no application window and does not invoke normal startup handlers");
    Check(ReferenceEquals(ServiceLocator.Get<SettingsRepository>(),services[typeof(SettingsRepository)])
          &&ReferenceEquals(ServiceLocator.Get<IDxfImportService>(),dxf),
        "smoke host: startup preserves the explicitly registered test services");
    Check(app.TryFindResource("Theme.Named.BgBrush") is Brush,
        "smoke host: inherited App.xaml loads the application's real theme resources");

    Section("document runtime", () => DocumentRuntimeSmoke.Run(Check));
    Section("document edit", () => DocumentEditSmoke.Run(Check));
    Section("document producers", () => DocumentProducerSmoke.Run(Check));
    Section("document workflow", () =>
    {
        var previous=SynchronizationContext.Current;
        try
        {
            DocumentWorkflowSmoke.Run(Check);
            Check(ReferenceEquals(SynchronizationContext.Current,previous),
                "document workflow: the caller's exact synchronization context is restored after the group");
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }

        // Fail at the first assertion, before a window/fixture exists, to exercise error cleanup too.
        var marker=new SynchronizationContext();
        var expected=new InvalidOperationException("context-restoration sentinel");
        SynchronizationContext.SetSynchronizationContext(marker);
        try
        {
            try { DocumentWorkflowSmoke.Run((_,_)=>throw expected); }
            catch(InvalidOperationException ex) when(ReferenceEquals(ex,expected))
            {
                Check(ReferenceEquals(SynchronizationContext.Current,marker),
                    "document workflow: a failing group restores the caller's exact non-null synchronization context");
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    });

    Section("calculation column visibility and active cell", () =>
    {
        string dir=Path.Combine(Path.GetTempPath(),"calc-columns-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        string? previous=Environment.GetEnvironmentVariable("CALCULAATOR_UI_COLUMNS");bool pricing=SharedState.Settings.ShowPricing;
        Environment.SetEnvironmentVariable("CALCULAATOR_UI_COLUMNS",Path.Combine(dir,"columns.json"));
        try
        {
            var page=new CalcPage(new DxfImportService());var grid=(DataGrid)page.FindName("PartsGrid");
            var cell=new DataGridCell { Style=(Style)page.Resources["CalcCellStyle"],IsSelected=true };
            Check(cell.BorderBrush is SolidColorBrush brush&&brush.Color==Colors.Transparent,"calc grid: selected row does not give every unfocused cell an active border");
            var weight=grid.Columns.First(c=>Convert.ToString(c.Header)=="Kaal kg");
            var setter=typeof(CalcPage).GetMethod("SetColumnVisible",BindingFlags.Instance|BindingFlags.NonPublic)!;
            setter.Invoke(page,new object[]{weight,false});
            Check(weight.Visibility==Visibility.Collapsed,"calc columns: weight can be hidden without altering data");
            var restored=new CalcPage(new DxfImportService());var restoredGrid=(DataGrid)restored.FindName("PartsGrid");
            Check(restoredGrid.Columns.First(c=>Convert.ToString(c.Header)=="Kaal kg").Visibility==Visibility.Collapsed,"calc columns: visibility preference survives a new page");
            SharedState.Settings.ShowPricing=false;restored.ApplyPricingVisibility();
            Check(((DataGridColumn)restored.FindName("ColUnitPrice")).Visibility==Visibility.Collapsed,"calc columns: column menu respects disabled pricing");
            setter.Invoke(page,new object[]{weight,true});Check(weight.Visibility==Visibility.Visible,"calc columns: hidden column can be shown again");
        }
        finally { SharedState.Settings.ShowPricing=pricing;Environment.SetEnvironmentVariable("CALCULAATOR_UI_COLUMNS",previous);Directory.Delete(dir,true); }
    });
    Section("required stock size and sheet trimming", () =>
    {
        Check(SheetCutSize.RoundStockSize(222,3000)==225&&SheetCutSize.RoundStockSize(225,3000)==230,"stock rounding: 222 becomes 225 and 225 becomes 230");
        Check(SheetCutSize.RoundStockSize(2999,3000)==3000&&SheetCutSize.RoundStockSize(3000,3000)==3000,"stock rounding: available sheet capacity is not exceeded");
        bool oldSkip=SharedState.Settings.SkipFinalCheckPrompt;
        try
        {
            SharedState.Settings.SkipFinalCheckPrompt=true;
            Check(FinalCheckGate.Ensure(null,FinalCheckTrigger.Manual)==true,"manual final check remains available in headless tests");
            Check(FinalCheckGate.ConfirmedForCurrentInput,"disabled final-check prompts suppress follow-up confirmation prompts");
        }
        finally {SharedState.Settings.SkipFinalCheckPrompt=oldSkip;}
        var part=new Part { WidthMm=100,HeightMm=50,Name="cut-size" };
        var sheet=new NestSheet { Width=3000,Height=1500,RepeatCount=3,PlacedParts=new(){new PlacedPart { Part=part,X=120,Y=200,Width=1,Height=1 },new PlacedPart { Part=part,X=230,Y=200,Width=1,Height=1 }} };
        var size=SheetCutSize.Measure(sheet,10)!;
        Check(size.Width==235&&size.Height==75&&Math.Abs(size.AreaM2-.017625)<1e-10,"stock size: both footprints and ten mm on every edge; area excludes unused full-sheet material");
        double spacing=sheet.PlacedParts[1].X-sheet.PlacedParts[0].X;
        SheetCutSize.Trim(sheet,10);
        Check(sheet.Width==235&&sheet.Height==75&&sheet.PlacedParts[0].X==10&&sheet.PlacedParts[0].Y==10&&sheet.PlacedParts[1].X-sheet.PlacedParts[0].X==spacing&&sheet.RepeatCount==3,"trim sheet: common translation keeps spacing and repeats, sheet fits actual geometry despite stale footprint dimensions");
        SheetCutSize.Trim(sheet,10);
        Check(sheet.Width==235&&sheet.Height==75,"trim sheet: repeated action is stable");
        SheetCutSize.Resize(sheet,240.5,80.5,10);
        Check(sheet.Width==240.5&&sheet.Height==80.5&&sheet.PlacedParts[0].X==10&&sheet.RepeatCount==3,"manual sheet resize: dimensions change while coordinates and repeat count remain intact");
        bool tooSmall=false;try { SheetCutSize.Resize(sheet,100,80,10); }catch(ArgumentException){tooSmall=true;}
        Check(tooSmall&&sheet.Width==240.5&&sheet.Height==80.5,"manual sheet resize: insufficient width is rejected without partial mutation");
        bool badSize=false;try { SheetCutSize.Resize(sheet,double.NaN,80,10); }catch(ArgumentException){badSize=true;}
        Check(badSize&&sheet.Width==240.5,"manual sheet resize: non-finite dimensions are rejected");
        sheet.PlacedParts=new(){new PlacedPart { Part=part,X=30,Y=40,AngleDegrees=90,MirrorX=true,Width=100,Height=50 }};
        size=SheetCutSize.Measure(sheet,10)!;
        Check(size.Width==75&&size.Height==125,"stock size: rotated/mirrored footprint uses actual orientation");
        Check(SheetCutSize.Measure(new NestSheet(),10)==null,"stock size: empty sheet has no required stock");
        bool invalid=false;try { SheetCutSize.Trim(sheet,-1); }catch(ArgumentOutOfRangeException){invalid=true;}
        Check(invalid,"stock size: invalid margin rejected before mutating placement");
    });
    Section("startup button content fits", () =>
    {
        var server = new SharedServerClient.ServerConfig { Mode = "server", Url = "https://example.invalid:5089/", Key = new string('x', 32) };
        Check(!SharedServerClient.CanChooseStartupMode(server), "configured server without opt-in opens desktop directly");
        server.ShowStartupChoice = true;
        Check(SharedServerClient.CanChooseStartupMode(server), "opt-in with a configured server offers desktop/browser choice");
        server.Mode = "local";
        Check(!SharedServerClient.CanChooseStartupMode(server), "local mode opens desktop even with opt-in");
        server.Mode = "host";
        Check(SharedServerClient.CanChooseStartupMode(server), "configured host can offer browser choice");
        server.Url = "";
        Check(!SharedServerClient.CanChooseStartupMode(server), "unconfigured server opens desktop despite opt-in");
        var legacy = JsonSerializer.Deserialize<SharedServerClient.ServerConfig>("{\"Mode\":\"server\"}")!;
        Check(!legacy.ShowStartupChoice, "existing server settings default to direct desktop startup");
        var saved = JsonSerializer.Deserialize<SharedServerClient.ServerConfig>(JsonSerializer.Serialize(server))!;
        Check(saved.ShowStartupChoice, "startup preference survives configuration JSON roundtrip");
        var startup = new StartupChoiceWindow();
        var content = (FrameworkElement)startup.Content;
        foreach (double width in new[] { 500d, 610d })
        {
            content.Measure(new Size(width, double.PositiveInfinity));
            content.Arrange(new Rect(0, 0, width, content.DesiredSize.Height));
            content.UpdateLayout();
            foreach (var button in LogicalDescendants(content).OfType<Button>())
            {
                var label = new TextBlock { Text = (string)button.Content, FontFamily = button.FontFamily,
                    FontSize = button.FontSize, FontWeight = button.FontWeight };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Check(double.IsNaN(button.Height) && button.ActualHeight >= label.DesiredSize.Height
                    + button.Padding.Top + button.Padding.Bottom + button.BorderThickness.Top + button.BorderThickness.Bottom - 0.5,
                    $"startup {width}px: '{button.Content}' fits with its vertical padding ({button.ActualHeight:0.#}px)");
            }
        }
        Check(startup.SizeToContent == SizeToContent.Height, "startup dialog grows with wrapped text instead of clipping its contents");
    });

    Section("English settings language", () =>
    {
        Check(UiLanguage.Translate("Vali esmalt masin.", "en") == "Select a machine first." &&
              UiLanguage.Translate("Vali esmalt masin.", "et") == "Vali esmalt masin.",
            "settings language switches known dialog text without changing the Estonian source");
        Check(UiLanguage.Translate("Faili ei leitud:\nexample.dxf", "en") == "File not found:\nexample.dxf",
            "localized dynamic errors keep the filename");
    });

    Section("thickness based nesting spacing", () =>
    {
        Check(PartSpacingPolicy.MinimumMm(5) == 5 && PartSpacingPolicy.MinimumMm(5.01) == 7.5,
            "manual spacing minimum switches after 5 mm");
        Check(PartSpacingPolicy.MinimumMm(10) == 7.5 && PartSpacingPolicy.MinimumMm(10.01) == 10 &&
              PartSpacingPolicy.MinimumMm(20) == 10 && PartSpacingPolicy.MinimumMm(20.01) == 15,
            "manual spacing limits at 10 and 20 mm");
        Check(PartSpacingPolicy.AutomaticMm(15) == 10 && PartSpacingPolicy.AutomaticMm(15.01) == 14 &&
              PartSpacingPolicy.AutomaticMm(20) == 14 && PartSpacingPolicy.AutomaticMm(20.01) == 25,
            "automatic spacing follows 15 and 20 mm boundaries");
        Check(!PartSpacingPolicy.IsAllowed(4, 3) && !PartSpacingPolicy.IsAllowed(14, 25) &&
              PartSpacingPolicy.IsAllowed(15, 25) && !PartSpacingPolicy.IsAllowed(0, 25) && !PartSpacingPolicy.IsAllowed(0, 3),
            "positive minimum enforced; 0 mm is no longer allowed (2.7.29: only the TwinLine beam of two TwinLine parts is smaller)");
    });

    Section("nesting DXF export", () =>
    {
        var part = new Part { Id = "DXF-1", Name = "Kontroll", WidthMm = 100, HeightMm = 60 };
        var placed = new PlacedPart { Part = part, X = 20, Y = 30 };
        PartPlacement.Apply(placed, 0, false, false);
        var sheet = new NestSheet { Width = 300, Height = 200, PlacedParts = new List<PlacedPart> { placed } };
        var secondPlaced = new PlacedPart { Part = part, X = 40, Y = 45 };
        PartPlacement.Apply(secondPlaced, 0, false, false);
        var secondSheet = new NestSheet { Width = 400, Height = 250,
            PlacedParts = new List<PlacedPart> { secondPlaced } };
        string path = Path.Combine(Path.GetTempPath(), $"fscc-dxf-smoke-{Guid.NewGuid():N}.dxf");
        try
        {
            NestingDxfExportService.Export(path, new[] { sheet, secondSheet }, "Näidisklient", "Teras", DateTime.Today);
            var lines = File.ReadAllLines(path);
            var tags = lines.Chunk(2).Where(pair => pair.Length == 2).ToArray();
            Check(tags.Count(pair => pair[0] == "0" && pair[1] == "LWPOLYLINE") == 8,
                "DXF contains two sheet and two part outlines both in Model and paper layouts");
            Check(tags.Count(pair => pair[0] == "0" && pair[1] == "LAYOUT") == 3 &&
                  tags.Any(pair => pair[0] == "3" && pair[1] == "LEHT_001") &&
                  tags.Any(pair => pair[0] == "3" && pair[1] == "LEHT_002"),
                "DXF contains separate named paperspace layouts for both nesting sheets");
            Check(tags.Any(pair => pair[0] == "100" && pair[1] == "AcDbPolyline") &&
                  tags.Any(pair => pair[0] == "100" && pair[1] == "AcDbText"),
                "DXF entities have the CAD-required subclasses");
            Check(tags.Any(pair => pair[0] == "8" && pair[1] == "DETAILID") &&
                  tags.Any(pair => pair[0] == "8" && pair[1] == "NIMED_KOGUSED"),
                "DXF separates cutting contours and labels into layers");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    });

    Section("nesting PDF export", () =>
    {
        var part = new Part { Id = "PDF-1", Name = "Lõikedetail Ä", WidthMm = 100, HeightMm = 60,
            ThicknessMm = 3, MaterialKey = "S355", CutTimeMin = 1.5 };
        var placed = new PlacedPart { Part = part, X = 20, Y = 30 };
        PartPlacement.Apply(placed, 0, false, false);
        var sheet = new NestSheet { Width = 300, Height = 200, RepeatCount = 3,
            PlacedParts = new List<PlacedPart> { placed } };
        string full = Path.Combine(Path.GetTempPath(), $"fscc-pdf-full-{Guid.NewGuid():N}.pdf");
        string client = Path.Combine(Path.GetTempPath(), $"fscc-pdf-client-{Guid.NewGuid():N}.pdf");
        try
        {
            NestingPdfExportService.Export(full, new[] { sheet }, "Näidisklient", "Laser", 5, 10, false);
            var brand = new AppSettings { CompanyName = "Näidisfirma OÜ", CompanyRegistryCode = "12345678", Language = "en" };
            var hidden = new NestingPdfExportOptions(true, true, true, true, true, true);
            NestingPdfExportService.Export(client, new[] { sheet }, "Näidisklient", "Laser", 5, 10, true, brand, hidden);
            foreach (string path in new[] { full, client })
            {
                var bytes = File.ReadAllBytes(path);
                string pdf = Encoding.Latin1.GetString(bytes);
                Check(pdf.StartsWith("%PDF-1.4") && pdf.Contains("/Count 2") && pdf.Contains("/Subtype /Image")
                    && pdf.Contains("startxref") && bytes.Length > 10000,
                    "PDF contains a summary and an illustrated layout page");
            }
            Check(!File.ReadAllBytes(full).SequenceEqual(File.ReadAllBytes(client)),
                "Customer-facing PDF changes the rendered content when confidential fields are omitted");
        }
        finally { if (File.Exists(full)) File.Delete(full); if (File.Exists(client)) File.Delete(client); }
    });

    Section("nesting PDF page count and missing logo", () =>
    {
        // Joonisega lehel on ruumi 7 detailireale, 8. läheb jätkulehele: jaluse „lehekülg / kokku” peab võrduma renderdatud lehtedega.
        NestSheet SheetWith(int partCount)
        {
            var placedParts = new List<PlacedPart>();
            for (int i = 0; i < partCount; i++)
            {
                var part = new Part { Id = $"PDF-N{i}", Name = $"Detail {i + 1}", WidthMm = 100, HeightMm = 60,
                    ThicknessMm = 3, MaterialKey = "S355", CutTimeMin = 1 };
                var placed = new PlacedPart { Part = part, X = 10 + i * 110, Y = 30 };
                PartPlacement.Apply(placed, 0, false, false);
                placedParts.Add(placed);
            }
            return new NestSheet { Width = 3000, Height = 1500, RepeatCount = 1, PlacedParts = placedParts };
        }
        Check(NestingPdfExportService.PageCount(new[] { SheetWith(7) }) == 2 && NestingPdfExportService.PageCount(new[] { SheetWith(8) }) == 3
              && NestingPdfExportService.PageCount(new[] { SheetWith(25) }) == 3 && NestingPdfExportService.PageCount(new[] { SheetWith(26) }) == 4,
            "PDF page total: 7 part rows fit the drawing page, the 8th adds a continuation page, 18 rows per continuation page");
        var eight = new[] { SheetWith(8) };
        string path = Path.Combine(Path.GetTempPath(), $"fscc-pdf-eight-{Guid.NewGuid():N}.pdf");
        var missingLogo = new AppSettings { CompanyName = "Näidisfirma OÜ",
            CompanyLogoPath = Path.Combine(Path.GetTempPath(), $"fscc-missing-logo-{Guid.NewGuid():N}.png") };
        try
        {
            NestingPdfExportService.Export(path, eight, "Näidisklient", "Laser", 5, 10, false, missingLogo);
            string pdf = Encoding.Latin1.GetString(File.ReadAllBytes(path));
            Check(pdf.Contains("/Count 3 ") && pdf.Contains("/Count " + NestingPdfExportService.PageCount(eight) + " "),
                "PDF with 8 different parts has 3 pages and the footer total equals the rendered page count");
            Check(AppLogger.GetLines().Any(l => l.Contains("logo") && l.Contains(missingLogo.CompanyLogoPath)),
                "missing company logo file is skipped with a logged warning instead of blocking the PDF export");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    });

    Section("nesting PDF hidden part spacing and remnant sheet", () =>
    {
        // Peidetud vahega kliendi-PDF ei trüki vahe rida ega väärtust kuskil (0 mm risk jääb, aga ilma väärtuseta); kasulik jääk
        // joonistatakse kõige vähem kasutatud lehele (SheetRemnant.TailIndex), mitte viimasele. PDF on rasterpilt: tekst
        // loetakse joonistuskonksust DrawnTextSink.
        NestSheet SheetWithPart(string id, double width, double height)
        {
            var part = new Part { Id = id, Name = id, WidthMm = width, HeightMm = height, ThicknessMm = 3, MaterialKey = "S355", CutTimeMin = 1 };
            var placed = new PlacedPart { Part = part, X = 10, Y = 10 };
            PartPlacement.Apply(placed, 0, false, false);
            return new NestSheet { Width = 1000, Height = 500, RepeatCount = 1, PlacedParts = new List<PlacedPart> { placed } };
        }
        var sheets = new[] { SheetWithPart("PDF-L", 100, 60), SheetWithPart("PDF-D", 800, 400) }; // esimene leht on kõige vähem kasutatud
        Check(SheetRemnant.TailIndex(sheets, 0) == 0, "least used sheet is the first one, not the last");
        string path = Path.Combine(Path.GetTempPath(), $"fscc-pdf-gap-{Guid.NewGuid():N}.pdf");
        var drawn = new List<string>();
        NestingPdfExportService.DrawnTextSink = drawn;
        try
        {
            NestingPdfExportService.Export(path, sheets, "Näidisklient", "Laser", 0, 10, false, null,
                new NestingPdfExportOptions(HidePartSpacing: true));
            Check(drawn.Count > 20 && !drawn.Any(t => t.Contains("DETAILIDE VAHE") || t.Contains("Detailide vahe")),
                "hidden part spacing: no spacing line or value anywhere in the PDF");
            Check(drawn.Count(t => t == "Paigutus on tehtud ilma detailide vaheta operaatori kinnitusel (risk).") == 1 + sheets.Length,
                "hidden part spacing: the 0 mm risk sentence without a value stays on the summary and on every layout page");
            int caption = drawn.FindIndex(t => t.StartsWith("Kasulik jääk ") && t.EndsWith("(mahalõike joon)"));
            Check(caption > drawn.IndexOf("LEHT 1 / 2") && caption < drawn.IndexOf("LEHT 2 / 2"),
                "remnant and cutoff line are drawn on the least used sheet (#1), not on the last one");
            Check(drawn.Contains("Kasulik jääk lehel #1: 890 × 500 mm"),
                "summary names the same remnant sheet and size as the drawing");

            drawn.Clear();
            NestingPdfExportService.Export(path, sheets, "Näidisklient", "Laser", 0, 10, false);
            Check(drawn.Count(t => t.StartsWith("OHTLIK DETAILIDE VAHE: 0 mm")) == 1 + sheets.Length,
                "internal PDF keeps the red 0 mm warning with the value");

            drawn.Clear();
            NestingPdfExportService.Export(path, sheets, "Näidisklient", "Laser", 5, 10, false, null,
                new NestingPdfExportOptions(HideRemnant: true));
            Check(!drawn.Any(t => t.Contains("jääk")), "hidden remnant: no remnant caption on the drawing and no remnant line in the summary");

            // Kiri p 1.1: mitme partii PDF – partiid järjest ühes dokumendis, päises partii nimi, lehekülgede numeratsioon üle dokumendi.
            drawn.Clear();
            NestingPdfExportService.ExportBatches(path, new[]
            {
                new NestingPdfExportService.Batch("PARTII 1", sheets, "Star 12", null, 5, 10, false, null, null, null),
                new NestingPdfExportService.Batch("PARTII 2", new[] { SheetWithPart("PDF-G", 300, 200) }, "Gaas", null, 5, 10, false, null, null, null),
            }, "Näidisklient", false);
            int batchPages = NestingPdfExportService.PageCount(sheets) + 2;
            Check(Encoding.Latin1.GetString(File.ReadAllBytes(path)).Contains("/Count " + batchPages + " ")
                  && drawn.Contains("PARTII 1 · NESTINGU KOKKUVÕTE") && drawn.Contains("PARTII 1 · LEHT 2 / 2")
                  && drawn.Contains("PARTII 2 · NESTINGU KOKKUVÕTE") && drawn.Contains("PARTII 2 · LEHT 1 / 1")
                  && drawn.Contains("Star 12") && drawn.Contains("Gaas") && drawn.Contains("1 / " + batchPages) && drawn.Contains(batchPages + " / " + batchPages),
                "batches PDF (letter 1.1): one document, batch name in every header, machine per batch, page numbers across the document");
        }
        finally
        {
            NestingPdfExportService.DrawnTextSink = null;
            if (File.Exists(path)) File.Delete(path);
        }
    });

    Section("LTT coverage export warning", () =>
    {
        // Mitteblokeeriv ekspordi olekuhoiatus: LTT grupiga masinal loetakse detailid, mille aeg ei ole LTT tabelist.
        var mapped = new MachineConfig { Id = "star12", Name = "Star 12", LttGroup = "TC30", LttPowerW = 8000 };
        var unmapped = new MachineConfig { Id = "gaas", Name = "Gaas" };
        var statuses = new[] { CutTimeStatuses.Ltt, CutTimeStatuses.Calibrated, CutTimeStatuses.LttPierceMissing, "" };
        // Olek „LTT, torge puudub” tähendab, et aeg ON LTT-st (ainult torkeaeg puudub): eraldi loendus ja lause, mitte „ei ole LTT-st”.
        Check(CalcPage.LttCoverageWarning(mapped, statuses) == "2 detaili lõikeaeg ei ole TruTops LTT tabelist (LTT tabel importimata / rida puudub)"
              + " · 1 detaili LTT ajal puudub torkeaeg (torge arvestatud 0 s)",
            "LTT machine: calibrated and uncomputed rows are counted as not from LTT; the LTT row without pierce time is a separate sentence");
        Check(CalcPage.LttCoverageWarning(mapped, statuses, english: true) == "2 parts: cutting time is not from the TruTops LTT table (LTT table not imported / row missing)"
              + " · 1 part: LTT time has no pierce time (pierce counted as 0 s)",
            "LTT coverage warning has an English variant");
        Check(CalcPage.LttCoverageWarning(mapped, new[] { CutTimeStatuses.Ltt, CutTimeStatuses.LttPierceMissing }) == "1 detaili LTT ajal puudub torkeaeg (torge arvestatud 0 s)",
            "all times from LTT, one without pierce time: only the pierce sentence");
        Check(CalcPage.LttCoverageWarning(mapped, statuses, includePierceMissing: false) == "2 detaili lõikeaeg ei ole TruTops LTT tabelist (LTT tabel importimata / rida puudub)",
            "pierce sentence is left out when the caller's writer already warns about it");
        var writerJob = MonitorSheetWriter.FromParts(new[] { new Part { Id = "P-1", Name = "Torketa", MaterialKey = "S355", ThicknessMm = 3,
            CutTimeMin = 0.5, CutTimeStatus = CutTimeStatuses.LttPierceMissing, Quantity = 1 } }, null, Array.Empty<MaterialConfig>(), mapped, "Klient");
        Check(CalcPage.WriterWarnsPierceMissing(writerJob.Warnings)
              && !CalcPage.WriterWarnsPierceMissing(new[] { "2 detaili lõikeaeg on kalibreerimata (masin Star 12)" }),
            "MonitorSheetWriter's own pierce-time warning is recognised, so the XLSX status does not repeat it");
        Check(CalcPage.LttCoverageWarning(mapped, new[] { CutTimeStatuses.Ltt, CutTimeStatuses.Ltt }) == null,
            "all rows from LTT: no warning");
        Check(CalcPage.LttCoverageWarning(unmapped, statuses) == null && CalcPage.LttCoverageWarning(null, statuses) == null,
            "machine without LTT group or no machine: no warning");
    });

    Section("company branding settings", () =>
    {
        string directory = Path.Combine(Path.GetTempPath(), $"fscc-brand-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new SettingsRepository(directory);
            var settings = new AppSettings
            {
                CompanyName = "Näidisfirma OÜ", CompanyRegistryCode = "12345678",
                CompanyAddress = "Tööstuse 1", CompanyEmail = "info@example.test",
                CompanyLogoPath = Path.Combine(directory, "logo.png"), Language = "en"
            };
            repository.SaveSettingsAsync(settings).GetAwaiter().GetResult();
            var loaded = repository.LoadSettingsAsync().GetAwaiter().GetResult();
            Check(loaded.CompanyName == settings.CompanyName && loaded.CompanyLogoPath == settings.CompanyLogoPath
                  && loaded.CompanyAddress == settings.CompanyAddress && loaded.Language == "en",
                "Company identity and English language survive settings reload");
        }
        finally { Directory.Delete(directory, recursive: true); }
    });

    // ── Cutting time source (Jüri 25.09): three radio buttons on the settings page, saved to settings.json and read back ──
    Section("cutting time source setting", () =>
    {
        var page = new SettingsPage((ISettingsRepository)services[typeof(ISettingsRepository)]);
        Exercise(page);
        var auto = (RadioButton)page.FindName("RbCutTimeAuto");
        var ltt = (RadioButton)page.FindName("RbCutTimeLtt");
        var calibration = (RadioButton)page.FindName("RbCutTimeCalibration");
        Check(auto.GroupName == "CutTimeSource" && ltt.GroupName == auto.GroupName && calibration.GroupName == auto.GroupName,
            "settings page: the three cutting time source radio buttons exist in one group");
        // 2.7.16: nupud on vahekaardil „Lõikeaeg ja inimfaktor” ja „Automaatne” tähendab masina järjekorda (ptk 4.2 plokk 1).
        // 2.7.22 (Jüri): kaks viimast nuppu on ümber sõnastatud (ilma failide ja tabelinimedeta); sisu ja tõlked jäävad sama otstarbega.
        Check((string)auto.Content == "Automaatne (masina järjekord)"
              && (string)ltt.Content == "Imporditud masina lõikeparameetrid"
              && (string)calibration.Content == "Varasemate lõiketööde järgi kalibreeritud aeg"
              && UiLanguage.Translate((string)auto.Content, "en") == "Automatic (machine order)"
              && UiLanguage.Translate((string)ltt.Content, "en") == "Imported machine cutting parameters"
              && UiLanguage.Translate((string)calibration.Content, "en") == "Time calibrated from previous cutting jobs"
              && new[] { auto, ltt, calibration }.All(r => Ancestors(r).OfType<TabItem>().FirstOrDefault()?.Header as string == "Lõikeaeg ja inimfaktor"),
            "settings page: the radio buttons carry Jüri's wording, have English translations and sit on the „Lõikeaeg ja inimfaktor” tab");
        ltt.IsChecked = true;
        string fromLtt = (string)Invoke(page, "CutTimeSourceFromUi")!;
        calibration.IsChecked = true;
        string fromCalibration = (string)Invoke(page, "CutTimeSourceFromUi")!;
        auto.IsChecked = true;
        string fromAuto = (string)Invoke(page, "CutTimeSourceFromUi")!;
        Check(fromLtt == CutTimeSources.Ltt && fromCalibration == CutTimeSources.Calibration && fromAuto == CutTimeSources.Auto
              && ltt.IsChecked == false && calibration.IsChecked == false,
            "settings page: the checked radio button maps to ltt / calibration / auto and the others clear");
        Check(CalcPage.CutTimeSourceModeText(CutTimeSources.Ltt) == "ainult TruTops LTT"
              && CalcPage.CutTimeSourceModeText(CutTimeSources.Calibration) == "ainult BySofti kalibreering"
              && CalcPage.CutTimeSourceModeText("auto") == "" && CalcPage.CutTimeSourceModeText(null) == "",
            "calculation status line names the active source only when it is not automatic");

        string directory = Path.Combine(Path.GetTempPath(), $"fscc-cuttime-source-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new SettingsRepository(directory);
            string path = Path.Combine(directory, "settings.json");
            Check(repository.LoadSettingsAsync().GetAwaiter().GetResult().CutTimeSource == CutTimeSources.Auto, "settings.json missing: cutting time source is auto");
            repository.SaveSettingsAsync(new AppSettings { CutTimeSource = CutTimeSources.Ltt }).GetAwaiter().GetResult();
            string json = File.ReadAllText(path);
            Check(json.Contains("\"cut_time_source\": \"ltt\"") && repository.LoadSettingsAsync().GetAwaiter().GetResult().CutTimeSource == CutTimeSources.Ltt,
                "settings.json keeps cut_time_source = ltt and reads it back");
            repository.SaveSettingsAsync(new AppSettings { CutTimeSource = CutTimeSources.Calibration }).GetAwaiter().GetResult();
            Check(repository.LoadSettingsAsync().GetAwaiter().GetResult().CutTimeSource == CutTimeSources.Calibration, "settings.json keeps cut_time_source = calibration");
            File.WriteAllText(path, "{ \"cut_time_source\": \"whatever\" }");
            Check(repository.LoadSettingsAsync().GetAwaiter().GetResult().CutTimeSource == CutTimeSources.Auto, "unknown cut_time_source reads as auto");
            repository.SaveSettingsAsync(new AppSettings { CutTimeSource = "nonsense" }).GetAwaiter().GetResult();
            Check(File.ReadAllText(path).Contains("\"cut_time_source\": \"auto\""), "unknown value is written as auto");
        }
        finally { Directory.Delete(directory, recursive: true); }
    });

    // ── Drawing cleaner, built-in DXF path: drawing units read as mm (no units block), the join field honoured ──
    Section("drawing cleaner DXF path", () =>
    {
        // The folder name has a space, brackets and &: Setup-Import.cmd must start from such a program folder too.
        string directory = Path.Combine(Path.GetTempPath(), $"fscc-cleaner (x86) & smoke {Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            // Hand-written ASCII DXF without $ACADVER (the built-in reader), optionally with a $INSUNITS header.
            string Dxf(string name, int? insUnits, (double X1, double Y1, double X2, double Y2)[] lines)
            {
                var sb = new StringBuilder();
                if (insUnits is int u) sb.Append("0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n").Append(u).Append("\n0\nENDSEC\n");
                sb.Append("0\nSECTION\n2\nENTITIES\n");
                foreach (var (x1, y1, x2, y2) in lines)
                    sb.Append(FormattableString.Invariant($"0\nLINE\n8\n0\n10\n{x1}\n20\n{y1}\n11\n{x2}\n21\n{y2}\n"));
                sb.Append("0\nENDSEC\n0\nEOF\n");
                string path = Path.Combine(directory, name);
                File.WriteAllText(path, sb.ToString());
                return path;
            }
            (double X1, double Y1, double X2, double Y2)[] Rect(double w, double h, double gap)
                => new[] { (0.0, 0.0, w, 0.0), (w, gap, w, h), (w, h, 0.0, h), (0.0, h, 0.0, gap) };
            PreparedDrawing Analyze(string path, double join)
            {
                var request = new Dictionary<string, object> { { "input", path }, { "layers", "" }, { "join_tolerance", join } };
                string workspace = Path.Combine(directory, Path.GetFileNameWithoutExtension(path) + "-work");
                return Task.Run(() => DrawingPreparationService.AnalyzeAsync(request, workspace, CancellationToken.None)).GetAwaiter().GetResult();
            }
            string[] Warnings(PreparedDrawing d) => d.Stats["warnings"].EnumerateArray().Select(w => w.GetString() ?? "").ToArray();
            bool Native(PreparedDrawing d) => d.Stats.TryGetValue("source", out var s) && s.GetString() == "dxf-native";

            var unitless = Analyze(Dxf("unitless.dxf", null, Rect(40, 30, 0)), 0.1);
            Check(Native(unitless) && unitless.Contours.Count == 1 && unitless.Stats["units_known"].ValueKind == JsonValueKind.False
                  && Warnings(unitless).Any(w => w.Contains("ühikuta")),
                "cleaner: a unitless (headerless) DXF reaches its contour; the width is left for the user to confirm");
            // The "Originaali eelvaade" tab shows Preview; the built-in path used to leave it empty (only the worker wrote source.png).
            (bool Png, int Width, int Height) Image(string path)
            {
                if (!File.Exists(path)) return (false, 0, 0);
                using var stream = File.OpenRead(path);
                var head = new byte[8];
                if (stream.Read(head, 0, 8) != 8 || !head.SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return (false, 0, 0);
                stream.Position = 0;
                var frame = new System.Windows.Media.Imaging.PngBitmapDecoder(stream, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
                return (true, frame.PixelWidth, frame.PixelHeight);
            }
            var preview = Image(unitless.Preview);
            Check(preview.Png && Path.GetDirectoryName(unitless.Preview) == Path.Combine(directory, "unitless-work")
                  && preview.Width == 1200 && preview.Height > 800 && preview.Height < 1000,
                $"cleaner: the built-in DXF path writes a PNG preview (source.png, {preview.Width}×{preview.Height}) into the workspace for the original's tab");
            var inch = Analyze(Dxf("inch.dxf", 1, Rect(10, 5, 0)), 0.1);
            Check(Native(inch) && inch.Contours.Count == 1 && inch.Stats["units_known"].ValueKind == JsonValueKind.False
                  && Warnings(inch)[0].Contains("ühik toll") && Warnings(inch)[0].Contains("loeti millimeetritena") && Warnings(inch)[0].Contains("254"),
                "cleaner: a DXF whose header says inch reaches its contour, is read as millimetres (2.7.34) and says what the width would be in inches");
            var joined = Analyze(Dxf("gaps.dxf", 4, Rect(100, 50, 0.5)), 1.0);
            Check(Native(joined) && joined.Contours.Count == 1 && Math.Abs(joined.Contours[0].Area - 5000) < 1e-6
                  && joined.Stats["units_known"].ValueKind == JsonValueKind.True,
                "cleaner: the join field 1,0 mm closes 0,5 mm gaps on the built-in path");
            // A dirty batch: duplicate geometry plus text and a linked 100 mm override on a 10-unit edge.
            int cleanedBatch=0;
            for(int index=0;index<12;index++)
            {
                string dirty=Dxf($"batch-{index}.dxf",4,Rect(10,5,0));
                string content=File.ReadAllText(dirty);
                int end=content.LastIndexOf("0\nENDSEC",StringComparison.Ordinal);
                content=content.Insert(end,"0\nLINE\n8\n0\n10\n0\n20\n0\n11\n10\n21\n0\n0\nTEXT\n8\n0\n1\nIGNORED ANNOTATION\n10\n1000\n20\n1000\n0\nDIMENSION\n70\n1\n1\n100 mm\n13\n0\n23\n0\n14\n10\n24\n0\n");
                File.WriteAllText(dirty,content);
                var prepared=Analyze(dirty,.1);
                double factor=prepared.Stats["dimension_scale"].GetDouble();
                var parts=DrawingContours.MakeParts(prepared.Contours.Select(c=>c.Points),10*factor,"batch");
                string target=Path.Combine(directory,$"clean-batch-{index}.dxf");
                PreparedDxfExportService.Export(target,parts);
                var reopened=new FinestSteelCalculator.Infrastructure.Services.DxfImportService().ParseAsync(target).GetAwaiter().GetResult();
                if(prepared.Contours.Count==1&&factor==10&&!reopened.IsBlocked&&Math.Abs(reopened.Part.WidthMm-100)<.001&&Math.Abs(reopened.Part.HeightMm-50)<.001)cleanedBatch++;
            }
            Check(cleanedBatch==12,"cleaner: 12 dirty DXFs remove text/dimensions and duplicates, apply linked scale ten and round-trip as 100 x 50 mm cut contours");
            var batchWindow=new DrawingBatchPreparationWindow();
            Check(batchWindow.Content is DockPanel && batchWindow.Title.Contains("DXF"),"cleaner: multi-file cleanup window constructs against real application resources");
            var batchRows=(System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(batchWindow)!;
            var batchRow=new BatchDrawingRow { FilePath="unitless.dxf", Drawing=unitless, RealWidth=0, Reviewed=true }; batchRows.Add(batchRow);
            var confirmedParts=typeof(DrawingBatchPreparationWindow).GetMethod("ConfirmedParts",BindingFlags.Instance|BindingFlags.NonPublic)!;
            bool noScaleBlocked=false;
            try { confirmedParts.Invoke(batchWindow,null); } catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException) { noScaleBlocked=true; }
            Check(noScaleBlocked,"cleaner batch: checking a unitless file without a real width cannot authorize export or import");
            batchRow.RealWidth=400;
            Check(!batchRow.Reviewed,"cleaner batch: changing the real width invalidates the previous confirmation");
            batchRow.Reviewed=true;
            var accepted=(List<(BatchDrawingRow Row,List<Part> Parts)>)confirmedParts.Invoke(batchWindow,null)!;
            Check(accepted.Count==1&&Math.Abs(accepted[0].Parts[0].WidthMm-400)<.001,"cleaner batch: individually confirmed real width is applied to accepted cut contours");
            string cadDxf=Path.Combine(directory,"dwg-source.dxf");
            var cad=new netDxf.DxfDocument(); cad.DrawingVariables.InsUnits=netDxf.Units.DrawingUnits.Millimeters;
            cad.Entities.Add(new netDxf.Entities.Polyline2D(new[]{new netDxf.Entities.Polyline2DVertex(0,0),new netDxf.Entities.Polyline2DVertex(10,0),new netDxf.Entities.Polyline2DVertex(10,5),new netDxf.Entities.Polyline2DVertex(0,5)},true));
            cad.Entities.Add(new netDxf.Entities.Circle(new netDxf.Vector2(2,2),.5));
            cad.Entities.Add(new netDxf.Entities.Text("Unneeded annotation",new netDxf.Vector2(1000,1000),2));
            cad.Entities.Add(new netDxf.Entities.AlignedDimension(new netDxf.Vector2(0,0),new netDxf.Vector2(10,0),2){UserText="100 mm"});
            cad.Save(cadDxf);
            var dwgDoc=ACadSharp.IO.DxfReader.Read(cadDxf);
            string dwg=Path.Combine(directory,"dirty.dwg"); ACadSharp.IO.DwgWriter.Write(dwg,dwgDoc);
            byte[] beforeDwg=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dwg));
            var cleanedDwg=Analyze(dwg,.1);
            double dwgFactor=cleanedDwg.Stats["dimension_scale"].GetDouble();
            var dwgParts=DrawingContours.MakeParts(cleanedDwg.Contours.Select(c=>c.Points),10*dwgFactor,"dwg");
            Check(cleanedDwg.Input==dwg&&cleanedDwg.Stats["converted_from"].GetString()=="dwg"&&dwgFactor==10&&dwgParts.Count==1&&dwgParts[0].Outlines.Count==2&&Math.Abs(dwgParts[0].WidthMm-100)<.001&&Math.Abs(dwgParts[0].HeightMm-50)<.001,
                "DWG cleaner: real DWG with text, dimension and hole converts locally, removes annotations, keeps hole and proposes scale ten");
            Check(beforeDwg.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dwg))),"DWG cleaner: original DWG bytes remain unchanged");
            var cadImportCleaner=new DrawingBatchPreparationWindow(new[]{dwg,dwg});
            var cadImportRows=(System.Collections.ObjectModel.ObservableCollection<BatchDrawingRow>)typeof(DrawingBatchPreparationWindow).GetField("rows",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(cadImportCleaner)!;
            Check(cadImportRows.Count==1&&cadImportRows[0].FilePath==dwg,"CAD import: DWG selection is passed into the cleanup window without choosing files again; repeated paths are deduplicated");
            string badDwg=Path.Combine(directory,"broken.dwg"); File.WriteAllText(badDwg,"not a DWG");
            bool badBlocked=false; try { Analyze(badDwg,.1); } catch(Exception) { badBlocked=true; }
            Check(badBlocked,"DWG cleaner: damaged DWG does not produce a cut contour");
            // 2.7.27: iga kausta fail kas jõuab kontuurideni või saab nimetatud diagnostika; jaotis ei katke esimese keeldumise peale (varem püüti ainult IOException).
            string? realDwgFolder=Environment.GetEnvironmentVariable("CALCULAATOR_DWG_FIXTURES");
            // 2.7.27 (ülevaatus): kaustas keeldutud fail peab olema nimeliselt lubatud (CALCULAATOR_DWG_EXPECTED_REFUSALS=fail1.dwg,fail2.dwg), muidu on see punane.
            if(!string.IsNullOrEmpty(realDwgFolder))DwgFixtureCheck.Run(Check,realDwgFolder,directory,batchWindow,expectedRefusals:DwgFixtureCheck.ExpectedFromEnvironment(),expectedViewChoice:DwgFixtureCheck.ExpectedViewChoiceFromEnvironment());
            bool python = typeof(DrawingPreparationService).GetMethod("FindPython", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null) != null;
            try
            {
                var fallback = Analyze(Dxf("gaps.dxf", 4, Rect(100, 50, 0.5)), 0.1);
                Check(python && Warnings(fallback).Any(w => w.Contains("Pythoni impordimootorit")),
                    "cleaner: 0,5 mm gaps at 0,1 mm: the installed Python engine took over and the status says so");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
                Check(python ? ex is InvalidOperationException : ex.Message.Contains("Otspunktide ühendus"),
                    $"cleaner: 0,5 mm gaps at 0,1 mm {(python ? "with" : "without")} the Python engine: refused with a hint to raise the join field ({ex.Message})");
            }

            string batch = Path.Combine(directory, "setup.cmd");
            File.WriteAllText(batch, "@echo off\r\necho SETUP-OK\r\nexit /b 0\r\n");
            var start = new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {
                Arguments = DrawingPreparationWindow.BatchArguments(batch),
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = directory
            };
            using var process = System.Diagnostics.Process.Start(start)!;
            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            Check(process.ExitCode == 0 && output.Contains("SETUP-OK"),
                $"Setup-Import.cmd starts from a folder with a space, brackets and & (exit {process.ExitCode}: {output.Trim()})");
        }
        finally { try { Directory.Delete(directory, recursive: true); } catch (IOException) { } }
    });

    // ── Drawing cleaner, PDF partial-view suspect: the worker warns (stats.partial_view_suspect) instead of refusing;
    // "Salvesta puhas DXF" and "Lisa kalkulatsiooni" stay disabled until "the view is complete" is ticked too ──
    Section("drawing cleaner partial view gate", () =>
    {
        var window = new DrawingPreparationWindow();
        T Field<T>(string name) => (T)typeof(DrawingPreparationWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        var suspect = new PreparedDrawing
        {
            Stats = { ["partial_view_suspect"] = JsonSerializer.SerializeToElement(true), ["warnings"] = JsonSerializer.SerializeToElement(Array.Empty<string>()) },
            Contours = { new PreparedContour { Selected = true, Points = { new(0, 0), new(100, 0), new(100, 50), new(0, 50) } } }
        };
        typeof(DrawingPreparationWindow).GetField("drawing", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, suspect);
        CheckBox confirmed = Field<CheckBox>("confirmed"), viewComplete = Field<CheckBox>("viewComplete");
        Button add = Field<Button>("add"), export = Field<Button>("export");
        var makeParts = typeof(DrawingPreparationWindow).GetMethod("MakeParts", BindingFlags.Instance | BindingFlags.NonPublic)!;
        confirmed.IsChecked = true;                                  // Checked → Enable()
        Exception? refused = null;
        try { makeParts.Invoke(window, null); } catch (TargetInvocationException ex) { refused = ex.InnerException; }
        Check(!add.IsEnabled && !export.IsEnabled && refused is InvalidOperationException && refused.Message.Contains("vaade on täielik"),
            "cleaner: a partial-view suspect stays blocked after the size confirmation alone, and MakeParts refuses with the checkbox hint");
        viewComplete.IsChecked = true;
        Check(add.IsEnabled && export.IsEnabled, "cleaner: once 'the view is complete' is ticked, both DXF export and adding are enabled");
        viewComplete.IsChecked = false;
        Check(!add.IsEnabled && !export.IsEnabled, "cleaner: unticking 'the view is complete' blocks both again");
        suspect.Stats.Remove("partial_view_suspect");
        confirmed.IsChecked = false; confirmed.IsChecked = true;
        Check(add.IsEnabled && export.IsEnabled, "cleaner: without the suspect flag the size confirmation alone enables both");
    });

    // A damaged clients.json must not read as an empty list: the next "save client" would then replace every customer.
    Section("clients file safety", () =>
    {
        string directory = Path.Combine(Path.GetTempPath(), $"fscc-clients-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var repository = new SettingsRepository(directory);
            string path = Path.Combine(directory, SettingsRepository.ClientsFileName);
            Check(repository.LoadClientsAsync().GetAwaiter().GetResult().Count == 0 && !File.Exists(path), "Missing clients.json reads as an empty list");
            var clients = new List<ClientConfig> { new() { Name = "Alfa OÜ" }, new() { Name = "Beeta AS" } };
            repository.SaveClientsAsync(clients).GetAwaiter().GetResult();
            string saved = File.ReadAllText(path);
            Check(repository.LoadClientsAsync().GetAwaiter().GetResult().Select(c => c.Name).SequenceEqual(new[] { "Alfa OÜ", "Beeta AS" })
                  && !File.Exists(path + ".tmp") && Directory.GetFiles(directory, "clients.json.backup_*").Length == 0,
                "Clients round-trip through clients.json; the first save leaves no tmp file and no backup");
            File.WriteAllText(path, saved.Substring(0, saved.Length / 2));            // truncated by a crash mid-write
            Exception? loadError = null;
            try { repository.LoadClientsAsync().GetAwaiter().GetResult(); } catch (Exception ex) { loadError = ex; }
            Exception? saveError = null;
            try { repository.SaveClientsAsync(new List<ClientConfig> { new() { Name = "Gamma" } }).GetAwaiter().GetResult(); } catch (Exception ex) { saveError = ex; }
            Check(loadError is InvalidOperationException && loadError.Message.Contains("clients.json"), "Truncated clients.json throws naming the file instead of reading as empty");
            Check(saveError is InvalidOperationException && saveError.Message.Contains("clients.json") && File.ReadAllText(path) == saved.Substring(0, saved.Length / 2),
                "Saving over a damaged clients.json is refused and the file is left for repair");
            // A damaged clients.json must not stop the whole config load (materials, machines): it is reported as a warning.
            File.Copy(Path.Combine(configDir, "machines.json"), Path.Combine(directory, "machines.json"));
            File.Copy(Path.Combine(configDir, "materials.json"), Path.Combine(directory, "materials.json"));
            Exception? validateError = null;
            try { repository.ValidateKnownConfigFilesAsync().GetAwaiter().GetResult(); } catch (Exception ex) { validateError = ex; }
            Check(validateError == null && repository.ClientsFileError.Contains("clients.json"),
                "Damaged clients.json does not stop ValidateKnownConfigFilesAsync; it is reported as a warning naming the file");
            File.WriteAllText(path, saved);                                          // repaired by hand
            repository.ValidateKnownConfigFilesAsync().GetAwaiter().GetResult();
            Check(repository.ClientsFileError.Length == 0, "Repaired clients.json clears the warning");
            repository.SaveClientsAsync(clients.Append(new ClientConfig { Name = "Gamma" }).ToList()).GetAwaiter().GetResult();
            var backups = Directory.GetFiles(directory, "clients.json.backup_*");
            Check(backups.Length == 1 && File.ReadAllText(backups[0]) == saved && repository.LoadClientsAsync().GetAwaiter().GetResult().Count == 3,
                "Changing the list backs up the previous clients.json before the atomic replace");
        }
        finally { Directory.Delete(directory, recursive: true); }
    });

    // ── Smoke: every view loads ─────────────────────────────────────────────
    // The calculation grid gets a row, so its cell templates and styles are built as well.
    SharedState.CalcRows.Add(new CalcRowItem { Name = "Smoke", Width = 100, Height = 50, Thickness = 2, Quantity = 1,
        CutTimeMin = 0.5, CutTimeStatus = "kalibreerimata", CutTimeSource = "smoke" });
    var views = typeof(App).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && !t.ContainsGenericParameters
                    && (typeof(Page).IsAssignableFrom(t) || typeof(Window).IsAssignableFrom(t) || typeof(UserControl).IsAssignableFrom(t)))
        .OrderBy(t => t.Name)
        .ToList();
    Check(views.Count >= 18, $"{views.Count} pages, windows and user controls found in the app");
    var seenColumns = new HashSet<DataGridColumn>();
    foreach (var type in views)
    {
        dispatcherErrors.Clear();
        FrameworkElement? view = null;
        string? error = null;
        try
        {
            view = (FrameworkElement)Make(type, 0)!;
            Exercise(view);
        }
        catch (Exception ex) { error = Describe(ex); }
        Check(error == null, $"{type.Name} loads, its templates are applied and it is laid out" + (error == null ? "" : ": " + error));
        if (view == null || error != null)
            continue;

        // A typed number is edited as its exact value: the cell's display format is never the edit text.
        foreach (var (grid, column) in TypedNumberColumns(view).Where(c => seenColumns.Add(c.Column)))
            Check(EditFormat(column) == "", $"{type.Name} grid '{grid.Name}', column '{column.Header}': the edit box holds the exact value, "
                + $"not the display format '{((Binding)column.Binding).StringFormat}'");
    }

    // ── Calculation grid: computed values are not typed, typed values are not rounded ──
    Section("calculation grid", () =>
    {
        SharedState.CalcRows.Clear();
        var row = new CalcRowItem { Name = "Kronstein", Width = 123.456789, Height = 80, Thickness = 1.25, Quantity = 2,
            Perimeter = 406.8734, PierceCount = 3, WeightKg = 0.35, CutTimeMin = 0.42, UnitPrice = 1.2, TotalPrice = 2.4 };
        SharedState.CalcRows.Add(row);
        var calc = new CalcPage(dxf);
        Exercise(calc);
        var parts = (DataGrid)calc.FindName("PartsGrid");
        foreach (var header in new[] { "Kaal kg", "Aeg min", "Ühikuhind €", "Summa €" })
        {
            var edit = EditCell(parts, row, header, _ => "99");
            Check(Column(parts, header).IsReadOnly && !edit.Began, $"calculation grid: '{header}' is computed, it cannot be typed");
        }
        // No machine is configured here. Since 2.7.19 (Jüri: the machine is always required) a recalculation without a machine or material
        // resets the computed values instead of keeping stale ones, so no typed or old cut time, weight or price can reach an export.
        Invoke(calc, "BtnCalculate_Click", null, null);
        Check(row.CutTimeMin == 0 && row.WeightKg == 0 && row.UnitPrice == 0 && row.TotalPrice == 0 && row.CutTimeStatus == "" && row.CutTimeSource == ""
              && row.MaterialKey == "",
            "calculation grid: no typed cut time, weight or price survives recalculation (without a machine the computed values are reset to 0)");

        // The planner re-types what the edit box shows, or changes one digit of it, and presses Enter.
        var thickness = EditCell(parts, row, "Paksus mm", shown => shown);
        Check(thickness.Shown == "1.25", $"thickness 1.25 mm is shown as 1.25 (shown '{thickness.Shown}')");
        Check(thickness.Edit == "1.25" && row.Thickness == 1.25,
            $"thickness 1.25 mm re-typed as shown stays 1.25 (edit text '{thickness.Edit}', value {Invariant(row.Thickness)})");
        var width = EditCell(parts, row, "Laius mm", shown => "124" + shown[3..]);
        Check(width.Edit == "123.456789" && row.Width == 124.456789,
            $"width 123.456789 mm with the first digits changed to 124 -> 124.456789 (edit text '{width.Edit}', value {Invariant(row.Width)})");
        var perimeter = EditCell(parts, row, "Perim mm", shown => shown);
        Check(perimeter.Shown == "406.873" && row.Perimeter == 406.8734,
            $"perimeter 406.8734 mm shown as 406.873, re-typed as the edit box shows it stays 406.8734 (edit text '{perimeter.Edit}')");
        EditCell(parts, row, "Paksus mm", _ => "2,5");
        Check(row.Thickness == 2.5, "thickness typed '2,5' -> 2.5 mm (the cell still reads numbers with NumberInput)");
        var refused = EditCell(parts, row, "Paksus mm", _ => "abc");
        Check(row.Thickness == 2.5 && refused.Error, "thickness typed 'abc' is refused and 2.5 mm kept");
        EditCell(parts, row, "Kogus", _ => "7");
        Check(row.Quantity == 7, "quantity typed '7' -> 7");
    });

    // ── Technology grid: rule values are not rounded by the column formats ─────
    Section("technology grid", () =>
    {
        var rule = new TechnologyRule { Id = "t", Priority = 10, ThicknessMinMm = 1.25, ThicknessMaxMm = 3.005, CutSpeedMmMin = 2600.5,
            PierceTimeSec = 0.125, KerfMm = 0.1234, LeadInMm = 1.255 };
        var tech = new TechnologyEditorPage();
        var techGrid = (DataGrid)tech.FindName("TechGrid");
        techGrid.ItemsSource = new List<TechnologyRule> { rule };
        Exercise(tech);
        foreach (var (header, read, expected) in new (string, Func<double?>, double)[]
                 {
                     // 2.7.22 (Jüri): the technology grid got readable headers (Pak. min/max → Alates/Kuni mm, Pierce → Läbistus, Kerf → Lõikepilu, Lead-in → Lõikealgus).
                     ("Alates mm", () => rule.ThicknessMinMm, 1.25), ("Kuni mm", () => rule.ThicknessMaxMm, 3.005),
                     ("Kiirus mm/min", () => rule.CutSpeedMmMin, 2600.5), ("Läbistus s", () => rule.PierceTimeSec, 0.125),
                     ("Lõikepilu mm", () => rule.KerfMm, 0.1234), ("Lõikealgus mm", () => rule.LeadInMm, 1.255),
                 })
        {
            var edit = EditCell(techGrid, rule, header, shown => shown);
            Check(read() == expected, $"technology grid '{header}' {Invariant(expected)} re-typed as the edit box shows it is unchanged "
                + $"(edit text '{edit.Edit}', value {Invariant(read())})");
        }
        EditCell(techGrid, rule, "Lõikepilu mm", _ => "");
        Check(rule.KerfMm == null, "technology grid: kerf emptied = machine default (null)");
        EditCell(techGrid, rule, "Lõikepilu mm", _ => "0,15");
        Check(rule.KerfMm == 0.15, "technology grid: kerf typed '0,15' -> 0.15");
    });

    // ── English texts of Jüri's 2.7.22–2.7.26 UI, exact (round 1 review: "changed" is not enough, a prefix entry such as
    //    „Imporditud ” → „Imported ” changes only the start of a longer text and leaves the rest Estonian) ──
    Section("English texts of the 2.7.22-2.7.26 UI (exact)", () =>
    {
        var pairs = new (string Et, string En)[]
        {
            ("Materjalifilter", "Material filter"), ("Kalkulatsiooni kontroll", "Calculation check"), ("Veerud ▾", "Columns ▾"),
            ("Alates mm", "From mm"), ("Kuni mm", "Up to mm"), ("Läbistus s", "Pierce s"), ("Lõikepilu mm", "Kerf mm"), ("Lõikealgus mm", "Lead-in mm"),
        };
        var wrong = pairs.Where(p => UiLanguage.Translate(p.Et, "en") != p.En).Select(p => $"{p.Et} → {UiLanguage.Translate(p.Et, "en")}").ToList();
        Check(wrong.Count == 0 && pairs.All(p => UiLanguage.Translate(p.Et, "et") == p.Et),
            "UiLanguage: the new navigation, column and grid texts have exact English translations" + (wrong.Count == 0 ? "" : " (wrong: " + string.Join("; ", wrong) + ")"));

        // The same texts as they appear in the real pages after UiLanguage.Apply (and back to Estonian).
        var tech = new TechnologyEditorPage();
        Exercise(tech);
        var techGrid = (DataGrid)tech.FindName("TechGrid");
        UiLanguage.Apply(tech, "en");
        var techEn = techGrid.Columns.Select(c => c.Header as string).ToList();
        UiLanguage.Apply(tech, "et");
        var techEt = techGrid.Columns.Select(c => c.Header as string).ToList();
        Check(new[] { "From mm", "Up to mm", "Pierce s", "Kerf mm", "Lead-in mm" }.All(techEn.Contains)
              && new[] { "Alates mm", "Kuni mm", "Läbistus s", "Lõikepilu mm", "Lõikealgus mm" }.All(techEt.Contains),
            $"technology grid in English: the six rule-value headers are translated and switch back (English: {string.Join(" | ", techEn)})");

        var calcPage = new CalcPage(dxf);
        Exercise(calcPage);
        var columnsButton = (Button)calcPage.FindName("BtnColumns");
        UiLanguage.Apply(calcPage, "en");
        string columnsEn = (string)columnsButton.Content;
        UiLanguage.Apply(calcPage, "et");
        Check(columnsEn == "Columns ▾" && (string)columnsButton.Content == "Veerud ▾", "calculation page in English: the „Veerud ▾” button is translated and switches back");

        var settingsPage = new SettingsPage((ISettingsRepository)services[typeof(ISettingsRepository)]);
        Exercise(settingsPage);
        var settingsTabItems = ((TabControl)settingsPage.FindName("SettingsTabs")).Items.OfType<TabItem>().ToList();
        UiLanguage.Apply(settingsPage, "en");
        var tabsEn = settingsTabItems.Select(t => t.Header as string).ToList();
        UiLanguage.Apply(settingsPage, "et");
        Check(tabsEn.Contains("Material filter") && tabsEn.Contains("Cutting time and human factor") && settingsTabItems.Any(t => (t.Header as string) == "Materjalifilter"),
            $"settings page in English: the „Materjalifilter” tab is translated and switches back (English: {string.Join(" | ", tabsEn)})");
    });

    // ── Sets box: applied on Enter or leaving the box, scaled from the base quantities ──
    Section("sets box", () =>
    {
        // The page is attached to a presentation source without a window, so it counts as loaded as in the app.
        SharedState.CalcRows.Clear();
        var page = new CalcPage(dxf);
        var source = new OffscreenSource { RootVisual = page };
        Exercise(page);
        Check(page.IsLoaded, "calculation page is loaded off-screen");
        var sets = (TextBox)page.FindName("TxtSets");
        var label = (TextBlock)page.FindName("TxtSetsLabel");
        void Type(string text) => sets.Text = text;
        void Enter() => sets.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        void Leave()
        {
            sets.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, sets, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            sets.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, sets));
        }
        string Quantities() => string.Join(",", SharedState.CalcRows.Select(r => r.Quantity));
        void Rows(params int[] quantities)
        {
            SharedState.CalcRows.Clear();
            foreach (var q in quantities)
                SharedState.CalcRows.Add(new CalcRowItem { Name = $"D{q}", Width = 10, Height = 10, Thickness = 2, Quantity = q });
        }

        Rows(1, 4, 5);
        Type("1"); Type("12");                                     // typing "12" passes through "1"
        Check(Quantities() == "1,4,5", $"typing '12' changes no quantity before Enter ({Quantities()})");
        Enter();
        Check(Quantities() == "12,48,60" && label.Text == "komplekti", $"Enter applies 12 sets: 1,4,5 -> 12,48,60 ({Quantities()})");
        Type("3"); Leave();
        Check(Quantities() == "3,12,15", $"leaving the box applies 3 sets: 3,12,15 ({Quantities()})");
        Type("0"); Enter();
        Check(Quantities() == "3,12,15" && InputFeedback.IsMarked(sets), $"0 sets is refused and marked, quantities kept ({Quantities()})");
        Type("abc"); Leave();
        Check(Quantities() == "3,12,15" && InputFeedback.IsMarked(sets), $"'abc' sets is refused and marked, quantities kept ({Quantities()})");
        Type("1"); Enter();
        Check(Quantities() == "1,4,5" && !InputFeedback.IsMarked(sets) && label.Text == "komplekt", $"back to 1 set: the base 1,4,5 ({Quantities()})");

        // Rows added while 3 sets are set hold 3 sets. Scaling starts from them every time, not from the last rounded step.
        Type("3"); Enter();
        Rows(1, 5, 4);
        Type("2"); Enter();
        Check(Quantities() == "1,3,3", $"3 -> 2 sets: 1,5,4 -> 1,3,3 ({Quantities()})");
        Type("3"); Enter();
        Check(Quantities() == "1,5,4", $"2 -> 3 sets gives 1,5,4 back, not 2,4,4 from the rounded 1,3,3 ({Quantities()})");
        Type("1"); Enter(); Type("6"); Enter();
        Check(Quantities() == "2,10,8", $"3 -> 1 -> 6 sets: 2,10,8 from the base 1,5,4 per 3 sets ({Quantities()})");
        SharedState.CalcRows[0].Quantity = 7;                      // typed by hand: the new base for this row
        Type("12"); Enter();
        Check(Quantities() == "14,20,16", $"a quantity typed by hand is its row's new base: 7 at 6 sets -> 14 at 12 ({Quantities()})");
        Type("12"); Leave();
        Check(Quantities() == "14,20,16", "the same set count again changes nothing");
        source.RootVisual = null;
        SharedState.CalcRows.Clear();
    });

    // ── Add row: the new row takes the quantity the "Kogus" box shows, not a hidden counter ──
    Section("add row quantity", () =>
    {
        SharedState.CalcRows.Clear();
        var page = new CalcPage(dxf);
        var source = new OffscreenSource { RootVisual = page };
        Exercise(page);
        var parts = (DataGrid)page.FindName("PartsGrid");
        var quantityBox = (TextBox)page.FindName("TxtDefaultQuantity");
        var existing = new CalcRowItem { Name = "D4", Width = 10, Height = 10, Thickness = 2, Quantity = 4 };
        SharedState.CalcRows.Add(existing);
        parts.SelectedItem = existing;                              // selecting a row shows its quantity in the box
        Check(quantityBox.Text == "4", $"selecting a row with quantity 4 shows 4 in the box ('{quantityBox.Text}')");
        Invoke(page, "BtnAddRow_Click", null, null);
        Check(SharedState.CalcRows.Count == 2 && SharedState.CalcRows[1].Quantity == 4,
            $"a row added while the box shows 4 has quantity 4, as shown (was: a hidden counter the selection did not update) ({SharedState.CalcRows[1].Quantity})");
        quantityBox.Text = "abc";                                    // unreadable: the box is marked and the new row gets 1
        Invoke(page, "BtnAddRow_Click", null, null);
        Check(SharedState.CalcRows.Count == 3 && SharedState.CalcRows[2].Quantity == 1 && InputFeedback.IsMarked(quantityBox),
            $"an unreadable quantity gives the new row 1 ({SharedState.CalcRows[2].Quantity})");
        quantityBox.Text = "7";
        Invoke(page, "BtnAddRow_Click", null, null);
        Check(SharedState.CalcRows.Count == 4 && SharedState.CalcRows[3].Quantity == 7 && !InputFeedback.IsMarked(quantityBox),
            $"a typed 7 gives the new row 7 ({SharedState.CalcRows[3].Quantity})");
        source.RootVisual = null;
        SharedState.CalcRows.Clear();
    });

    // ── LTT: machine mapping fields refuse text, the parameters page shows and filters a table ──
    Section("LTT fields", () =>
    {
        var repo = (ISettingsRepository)services[typeof(ISettingsRepository)];
        var machines = new MachinesPage(repo);
        Exercise(machines);
        var accel = (TextBox)machines.FindName("EditLttAccel");
        var overhead = (TextBox)machines.FindName("EditLttOverhead");
        var group = (ComboBox)machines.FindName("EditLttGroup");
        var power = (ComboBox)machines.FindName("EditLttPower");
        var lens = (ComboBox)machines.FindName("EditLttLens");
        group.Text = "tc30"; power.Text = "6000"; lens.Text = ""; accel.Text = "abc"; overhead.Text = "0";
        var args = new object?[6];
        bool ok = (bool)Invoke(machines, "TryReadLttFields", args)!;
        Check(!ok && InputFeedback.IsMarked(accel) && !InputFeedback.IsMarked(overhead), "machines page: LTT corner acceleration 'abc' is refused and marked");
        accel.Text = "1,8"; power.Text = "6 kW";
        ok = (bool)Invoke(machines, "TryReadLttFields", args)!;
        Check(!ok && !InputFeedback.IsMarked(accel) && InputFeedback.IsMarked(power), "machines page: LTT power '6 kW' is refused, acceleration '1,8' accepted");
        power.Text = "6000"; lens.Text = "7,9";
        ok = (bool)Invoke(machines, "TryReadLttFields", args)!;
        Check(ok && !InputFeedback.IsMarked(power) && (string)args[0]! == "TC30" && (int)args[1]! == 6000 && Math.Abs((double)args[3]! - 7.9) < 1e-9 && Math.Abs((double)args[4]! - 1.8) < 1e-9,
            "machines page: LTT group is upper-cased, power 6000 W, lens 7,9, acceleration 1,8 read locale-independently");
        group.Text = "TC30"; power.Text = "";
        ok = (bool)Invoke(machines, "TryReadLttFields", args)!;
        Check(!ok && InputFeedback.IsMarked(group), "machines page: LTT group without power is refused");

        // A tiny synthetic table (not TRUMPF data): the page lists it, the group filter narrows it, the detail panel shows all columns.
        string header = "m_id        m_bezeichnung        m_gruppe   m_laserLeistung m_werkstoffName m_blechdicke m_schneidgas_id m_schnVorschub_GK m_schnVorschub_KK m_isTubeLtt";
        string dashes = string.Join(" ", header.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => new string('-', n == "m_id" ? 11 : n == "m_bezeichnung" ? 20 : n == "m_gruppe" ? 10 : n.Length)));
        string Row(string id, string name, string grp, string w, string mat, string t, string gas, string vgk, string vkk, string tube)
            => $"{id.PadRight(11)} {name.PadRight(20)} {grp.PadRight(10)} {w.PadRight(15)} {mat.PadRight(15)} {t.PadRight(12)} {gas.PadRight(15)} {vgk.PadRight(17)} {vkk.PadRight(17)} {tube}";
        var text = string.Join("\r\n", new[]
        {
            header, dashes,
            Row("1", "AL020MD0-N2S0-30-2:X", "TC30", "6000", "AlMg3", "2", "2", "13", "2,5", "0"),
            Row("2", "ST030MD0-O2S0-30-2:X", "TC30", "6000", "1.0038", "3", "1", "4,5", "1,5", "0"),
            Row("3", "AL020MD0-O2S0-30-2:X", "TC44", "24000", "AlMg3", "2", "1", "70", "10", "0"),
            "", "(3 rows affected)", "", "", "Completion time: 2026-09-21T12:30:36+03:00", "",
        });
        var table = FinestSteelCalculator.Infrastructure.Services.CuttingParameterFile.Parse(text);
        Check(table.RowCount == 3 && table.Rows[0].FeedKK == 2.5 && table.Rows[1].Gas == "O2", "smoke table: 3 rows parsed with comma decimals");
        var ltt = new LttPage(repo);
        Exercise(ltt);
        Invoke(ltt, "ShowTable", table);
        Pump();
        var grid = (DataGrid)ltt.FindName("RowsGrid");
        var provenance = (TextBlock)ltt.FindName("TxtProvenance");
        Check(grid.Items.Count == 3 && provenance.Text.Contains("3 rida"), $"parameters page: 3 rows listed, provenance shown ('{provenance.Text}')");
        var groupFilter = (ComboBox)ltt.FindName("CbGroup");
        groupFilter.SelectedItem = "TC44";
        Pump();
        Check(grid.Items.Count == 1, "parameters page: group filter TC44 leaves 1 row");
        var thickness = (TextBox)ltt.FindName("TxtThickness");
        groupFilter.SelectedIndex = 0; thickness.Text = "3";
        Pump();
        Check(grid.Items.Count == 1 && ((LttGridRow)grid.Items[0]).Id == 2, "parameters page: thickness filter '3' leaves the 3 mm row");
        thickness.Text = "";
        Pump();
        grid.SelectedIndex = 0;
        Pump();
        var detail = (ListView)ltt.FindName("DetailList");
        Check(detail.Items.Count == table.ColumnNames.Length, "parameters page: detail panel lists every column of the selected row");
        SharedState.CuttingParameters = null;
    });

    // ── 27.10 disain: the nesting parts tray is gone – a part is dragged from the left parts list onto the canvas ──
    Section("nesting parts drag", () =>
    {
        // The drag format is the parts list row (CalcRowItem); the canvas only accepts that and ignores any other drop.
        Check(NestPage.PartDragFormat == typeof(CalcRowItem).FullName, $"parts drag: the drag format is the parts list row ({NestPage.PartDragFormat})");
        string nestSource = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Calculaator.App", "Views", "NestPage_additions.cs"));
        int drop = nestSource.IndexOf("void NestCanvas_Drop(", StringComparison.Ordinal);
        string dropFirst = drop < 0 ? "" : nestSource[(nestSource.IndexOf('{', drop) + 1)..].TrimStart().Split('\n')[0].Trim();
        Check(dropFirst.StartsWith("if (e.Data.GetData(PartDragFormat) is not CalcRowItem row) return;", StringComparison.Ordinal),
            $"parts drag: NestCanvas_Drop ignores a drop without a parts list row (first statement '{dropFirst}')");
        // A press that did not start on a part row (empty area, scrollbar, quantity box) stores nothing, and a move without the button held
        // forgets the pressed row: new DataObject(format, null) would throw and, before the App handler marked it handled, closed the application.
        string listSource = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Calculaator.App", "MainWindow.PartsTree.cs"));
        int move = listSource.IndexOf("void LstParts_PreviewMouseMove(", StringComparison.Ordinal);
        string moveBody = move < 0 ? "" : listSource[move..listSource.IndexOf("DragDrop.DoDragDrop", move, StringComparison.Ordinal)];
        Check(moveBody.Contains("if (_partDragNode == null) return;", StringComparison.Ordinal)
              && moveBody.Contains("if (e.LeftButton != MouseButtonState.Pressed) { _partDragNode = null; return; }", StringComparison.Ordinal),
            "parts drag: LstParts_PreviewMouseMove starts a drag only for a pressed part row and forgets it when the button is released");
    });

    // ── Main window and dashboard: the TruTops LTT menu item is reachable, the version badge is not hard-coded ──
    Section("main window menu and dashboard version", () =>
    {
        var main = new MainWindow();
        Exercise(main);
        // 2.7.22 (Jüri): the old „Seaded” submenu with „Lõikeparameetrid (TruTops LTT)” is gone. The „_Seaded” menu opens the settings mode, whose left
        // navigation lists every settings page (grouped); the LTT page stays reachable there as „Lõikeparameetrid”, and each section button
        // points at the matching tab of the settings page (Tag = tab index).
        var settingsMenu = LogicalDescendants(main).OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == "_Seaded");
        main.EnterSettingsMode();
        var settingsNav = (StackPanel)main.FindName("SettingsNav");
        var navButtons = settingsNav.Children.OfType<Button>().ToList();
        var lttNav = navButtons.FirstOrDefault(b => (b.Content as string) == "Lõikeparameetrid");
        // A Window that was never shown reports Visibility.Collapsed itself, so the window is left out of the chain.
        bool Reachable(FrameworkElement e) => e.Visibility == Visibility.Visible && Ancestors(e).OfType<UIElement>().Where(a => a is not Window).All(a => a.Visibility == Visibility.Visible);
        Check(settingsMenu != null && settingsMenu.Visibility == Visibility.Visible && settingsMenu.Items.Count == 0
              && lttNav != null && Reachable(lttNav) && ((FrameworkElement)main.FindName("ProductionNav")).Visibility == Visibility.Collapsed,
            "main window: the „Seaded” menu opens the settings navigation, where „Lõikeparameetrid” (TruTops LTT) is visible");
        var settingsTabs = (TabControl)new SettingsPage((ISettingsRepository)services[typeof(ISettingsRepository)]).FindName("SettingsTabs");
        // Monitor ERP ja Kasutusandmed (Jüri 28.10) on oma salvestusega vahekaardid oma navigatsiooninupuga (Tag-i pole) – lõpus, indeksid ei muutu.
        var tabHeaders = settingsTabs.Items.OfType<TabItem>()
            .Where(t => t.Content is not (FinestSteelCalculator.App.Wpf.Views.Settings.MonitorErpTab or FinestSteelCalculator.App.Wpf.Views.Settings.UsageDataTab))
            .Select(t => t.Header as string).ToList();
        var sectionButtons = navButtons.Where(b => b.Tag is string).ToList();
        Check(sectionButtons.Count == tabHeaders.Count && sectionButtons.All(b =>
                int.TryParse((string)b.Tag, out var index) && index >= 0 && index < tabHeaders.Count
                && tabHeaders[index] == ((b.Content as string) == "Üldseaded" ? "Üldine ja hinnastamine" : b.Content as string)),
            $"main window: every settings section button opens the tab of the same name (tabs: {string.Join(" | ", tabHeaders)})");
        // Round 1 review: the new navigation buttons have exact English texts (the other new Jüri texts are checked in „English texts of the 2.7.22-2.7.26 UI”).
        var navEnglish = new[] { ("Materjalifilter", "Material filter"), ("Kalkulatsiooni kontroll", "Calculation check") };
        Check(navEnglish.All(n => navButtons.Any(b => (b.Content as string) == n.Item1) && UiLanguage.Translate(n.Item1, "en") == n.Item2),
            "main window: the „Materjalifilter” and „Kalkulatsiooni kontroll” navigation buttons exist and translate to „Material filter” / „Calculation check”");
        var dashboard = new DashboardPage();
        Exercise(dashboard);
        var badge = (TextBlock)dashboard.FindName("TxtVersionBadge");
        Check(badge.Text == $"v{AboutWindow.Version}", $"dashboard: the version badge shows the assembly version v{AboutWindow.Version} (shown '{badge.Text}')");
    });

    // ── Jüri 28.10: kasutusandmed ja ettepanekud – Abi-menüü kirje, Seadete vahekaart ja navigatsiooninupp, ettepanekute aken;
    //    kogumine ei käivitu testprotsessis (UsageTelemetry.Start kutsub ainult App.OnStartup rakenduse enda protsessis) ──
    Section("usage data tab and suggestions window", () =>
    {
        var main = new MainWindow();
        Exercise(main);
        var help = LogicalDescendants(main).OfType<MenuItem>().FirstOrDefault(m => (m.Header as string) == "_Abi");
        var firstHelp = help?.Items.Count > 1 ? help.Items[0] as MenuItem : null;
        Check(firstHelp != null && firstHelp.Name == "MenuSuggestions" && (firstHelp.Header as string) == "Ettepanekud ja soovid…" && help!.Items[1] is Separator
              && UiLanguage.Translate("Ettepanekud ja soovid…", "en") == "Suggestions and wishes…",
            "help menu: „Ettepanekud ja soovid…” is the first item, followed by a separator, and has an English text");
        main.EnterSettingsMode();
        var usageNav = ((StackPanel)main.FindName("SettingsNav")).Children.OfType<Button>().FirstOrDefault(b => (b.Content as string) == "Kasutusandmed");
        Check(usageNav != null && usageNav.Tag == null && UiLanguage.Translate("Kasutusandmed", "en") == "Usage data",
            "settings navigation: the „Kasutusandmed” button exists (own handler, no section Tag) and translates to „Usage data”");

        var settingsPage = new SettingsPage((ISettingsRepository)services[typeof(ISettingsRepository)]);
        Exercise(settingsPage);
        var usageTabItem = ((TabControl)settingsPage.FindName("SettingsTabs")).Items.OfType<TabItem>()
            .FirstOrDefault(t => t.Content is FinestSteelCalculator.App.Wpf.Views.Settings.UsageDataTab);
        Check(usageTabItem != null && (usageTabItem.Header as string) == FinestSteelCalculator.App.Wpf.Views.Settings.UsageDataTab.TabHeader,
            "settings page: the „Kasutusandmed” tab holds the usage data tab");
        var usageTab = (FinestSteelCalculator.App.Wpf.Views.Settings.UsageDataTab)usageTabItem!.Content;
        var usageNames = new[] { "ChkUsageEnabled", "ChkUsageAnonymous", "TxtUsageStatus", "BtnUsageSendNow", "BtnUsageClear", "BtnUsageView", "BtnUsageSuggestions" };
        Check(usageNames.All(n => usageTab.FindName(n) is FrameworkElement), "usage data tab: consent boxes, status line and the four buttons exist");
        var enabledBox = (CheckBox)usageTab.FindName("ChkUsageEnabled");
        var anonymousBox = (CheckBox)usageTab.FindName("ChkUsageAnonymous");
        Check((string)enabledBox.Content == "Kogu kasutusandmeid ja saada serverisse" && (string)anonymousBox.Content == "Saada anonüümselt (ilma kasutajanimeta)"
              && UiLanguage.Translate((string)enabledBox.Content, "en") == "Collect usage data and send it to the server"
              && UiLanguage.Translate("Mida ei koguta", "en") == "What is not collected",
            "usage data tab: Jüri's wording and English translations");
        var usageTexts = LogicalDescendants(usageTab).OfType<FrameworkElement>().Where(e => !e.Name.StartsWith("Txt", StringComparison.Ordinal))
            .SelectMany(e => new[] { (e as TextBlock)?.Text, (e as ContentControl)?.Content as string, e.ToolTip as string })
            .Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).Distinct().ToList();
        var usageUntranslated = usageTexts.Where(t => UiLanguage.Translate(t, "en") == t).ToList();
        Check(usageTexts.Count >= 20 && usageUntranslated.Count == 0,
            $"usage data tab: every static text has an English translation ({usageTexts.Count} texts)" + (usageUntranslated.Count == 0 ? "" : ": " + string.Join(" | ", usageUntranslated)));

        var suggestions = new SuggestionsWindow();
        Exercise(suggestions);
        var grid = LogicalDescendants(suggestions).OfType<DataGrid>().FirstOrDefault();
        var headers = grid?.Columns.Select(c => c.Header as string).ToList() ?? new List<string?>();
        Check(suggestions.Title == "Ettepanekud ja soovid" && headers.SequenceEqual(new[] { "#", "Pealkiri", "Kategooria", "Staatus", "Hääled", "Autor", "Kuupäev", "Vastus" })
              && LogicalDescendants(suggestions).OfType<Button>().Any(b => b.Name == "BtnSuggestionNew"),
            $"suggestions window: constructs without the server, with the columns # … Vastus and „Uus ettepanek” (columns: {string.Join(" | ", headers)})");
        Check(!UsageTelemetry.IsStarted && !UsageTelemetry.IsEnabled && UsageTelemetry.PendingCount == 0,
            "usage data: collection does not start in a test process (nothing is recorded or sent)");
    });

    // ── UI layout: column headers are never clipped (MinWidth covers the header text), the database block sits at the
    //    bottom of the sidebar in full width, empty badges are hidden, the parameter row and nesting cards wrap, and the
    //    ComboBox template takes its colours from the palette (WPF's own template stayed light grey in the dark theme) ──
    Section("UI layout: headers, sidebar, badges, combo box", () =>
    {
        // (a) MainWindow sidebar: the ANDMEBAAS border is docked to the bottom and comes before the ScrollViewer, which
        //     fills the rest as the last child; the other way round the border was squeezed to the right edge ("ANDME").
        var main = new MainWindow();
        Exercise(main);
        var mainRoot = (FrameworkElement)main.Content;                 // a Window without Show() lays out nothing; its root does
        mainRoot.Measure(new Size(1600, 1000)); mainRoot.Arrange(new Rect(0, 0, 1600, 1000)); mainRoot.UpdateLayout();
        var dbStatus = (TextBlock)main.FindName("TxtDbStatus");
        var dbBorder = Ancestors(dbStatus).OfType<Border>().First(b => b.Parent is DockPanel);
        var dock = (DockPanel)dbBorder.Parent;
        // 2.7.31 (tööala): the filling last child is a Grid that holds the parts list (ProductionNav) and the settings ScrollViewer.
        var scroll = (FrameworkElement)dock.Children[dock.Children.Count - 1];
        Check(DockPanel.GetDock(dbBorder) == Dock.Bottom && dock.Children.IndexOf(dbBorder) < dock.Children.IndexOf(scroll)
            && dock.LastChildFill && LogicalDescendants(scroll).Contains((DependencyObject)main.FindName("ProductionNav"))
            && LogicalDescendants(scroll).Contains((DependencyObject)main.FindName("SettingsScroll")),
            "sidebar: the database status border is Dock=Bottom before the filling last child (parts list and settings navigation)");
        Check(dbBorder.ActualWidth >= 200 && dbBorder.ActualWidth == scroll.ActualWidth,
            $"sidebar: the database status border spans the sidebar width ({dbBorder.ActualWidth:0} px, content {scroll.ActualWidth:0} px)");

        // (b) every grid column of every page: MinWidth >= header text width (FormattedText with the header's font) + padding
        //     + border. A star column next to fixed ones is where WPF takes width away from the fixed columns down to
        //     MinWidth (default 20), which clipped "Laius mm" to "Laius r" and "Kogus" to "Kogu".
        var pages = new (string Name, Type Type)[] { ("CalcPage", typeof(CalcPage)), ("MachinesPage", typeof(MachinesPage)), ("LttPage", typeof(LttPage)),
            ("MaterialsPage", typeof(MaterialsPage)), ("PricingPage", typeof(PricingPage)), ("QuoteHistoryPage", typeof(QuoteHistoryPage)),
            ("TechnologyEditorPage", typeof(TechnologyEditorPage)), ("ClientsPage", typeof(ClientsPage)) };
        foreach (var (pageName, pageType) in pages)
        {
            var page = (FrameworkElement)Make(pageType, 0)!;
            Exercise(page);
            foreach (var grid in LogicalDescendants(page).OfType<DataGrid>())
            {
                var narrow = new List<string>();
                var headers = VisualDescendants(grid).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().ToList();
                foreach (var column in grid.Columns)
                {
                    if (column.Header is not string text || text.Length == 0) continue;
                    var header = headers.FirstOrDefault(h => h.Column == column)
                        ?? new System.Windows.Controls.Primitives.DataGridColumnHeader { Style = column.HeaderStyle ?? grid.ColumnHeaderStyle ?? grid.TryFindResource(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)) as Style };
                    var typeface = new Typeface(header.FontFamily, header.FontStyle, header.FontWeight, header.FontStretch);
                    double textWidth = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, header.FontSize, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace;
                    double needed = Math.Ceiling(textWidth + header.Padding.Left + header.Padding.Right + header.BorderThickness.Left + header.BorderThickness.Right);
                    if (column.MinWidth < needed || (column.Width.IsAbsolute && column.Width.Value < needed))
                        narrow.Add($"'{text}' needs {needed:0} px (MinWidth {column.MinWidth:0}, Width {column.Width})");
                }
                Check(narrow.Count == 0 && grid.Columns.Count > 0, $"{pageName} {grid.Name}: every column's MinWidth and Width cover the header text"
                    + (narrow.Count == 0 ? "" : ": " + string.Join("; ", narrow)));
                Check(!grid.EnableColumnVirtualization || grid.Columns.Count <= 8, $"{pageName} {grid.Name}: no column virtualization on a wide grid ({grid.Columns.Count} columns)");
            }
        }

        // The calculation parameter row and the nesting cards wrap instead of being cut at the right edge ("Ko|", "VALITL").
        var calc = new CalcPage(dxf);
        Exercise(calc);
        // 2.7.26 (Jüri): the Materjal/Masin/Kogus row is one compact line in a horizontal ScrollViewer: in a narrow window it scrolls, and its labels and
        // quantity fields are never split or cut (a WrapPanel broke them into several lines; before that "Ko|" was cut at the right edge).
        var setsBox = (FrameworkElement)calc.FindName("TxtSets");
        var rowPanel = Ancestors(setsBox).OfType<StackPanel>().First(p => p.Orientation == Orientation.Horizontal);
        var rowScroll = Ancestors(rowPanel).OfType<ScrollViewer>().First();
        calc.Measure(new Size(520, 800)); calc.Arrange(new Rect(0, 0, 520, 800)); calc.UpdateLayout();
        Check(!Ancestors(setsBox).OfType<WrapPanel>().Any() && rowScroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto
              && rowScroll.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled && rowScroll.ScrollableWidth > 0,
            $"calculation page: the Kogus/Komplektid row is a single line in a horizontal ScrollViewer (scrolls {rowScroll.ScrollableWidth:0} px at 520 px width)");
        var nest = (NestPage)Make(typeof(NestPage), 0)!;
        Exercise(nest);
        var topRow = (WrapPanel)nest.FindName("NestTopRow");
        // 2.7.31 (tööala): nesting runs by itself and export is in the header menu, so the old button row stays hidden (the buttons remain for code).
        // 27.10 disain: the manual tools tray is gone (parts and placed counts are in the left list, rotate/remove in the canvas menu and R/Del),
        // and the zoom badge on the canvas replaces the „Sobita” button.
        Check(topRow.Visibility == Visibility.Collapsed && nest.FindName("AvailablePartsTray") == null && nest.FindName("BtnRotate90") == null
              && nest.FindName("BtnZoomFit") == null && nest.FindName("ZoomBadge") is Border,
            "nesting page: the old top button row is hidden, the parts tray and its tool buttons are gone, the zoom badge fits the view");

        // (c) empty badges are collapsed until they have text
        foreach (var (pageType, textName) in new[] { (typeof(MaterialsPage), "TxtShowing"), (typeof(LogsPage), "TxtLineCount") })
        {
            var page = (FrameworkElement)Make(pageType, 0)!;
            Exercise(page);
            var badgeText = (TextBlock)page.FindName(textName);
            var badge = (Border)badgeText.Parent;
            bool hiddenWhenEmpty = badgeText.Text == "" && badge.Visibility == Visibility.Collapsed;
            badgeText.Text = "12 rida";
            page.UpdateLayout();
            Check(hiddenWhenEmpty && badge.Visibility == Visibility.Visible, $"{pageType.Name}: the {textName} badge is collapsed while empty and visible with text");
        }

        // (d) dark theme ComboBox: the box has the input background of the palette (2.7.33: Theme.Named.Panel2Brush, as in Lehemeister),
        //     not a SystemColors grey, and the text stays readable on it; the drop-down list background is a palette key too.
        ResourceDictionary Palette(string theme) => new() { Source = new Uri($"pack://application:,,,/Calculaator;component/Themes/Theme.Palette.{theme}.xaml", UriKind.Absolute) };
        string appXaml = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Calculaator.App", "App.xaml"));
        var comboStyle = Regex.Match(appXaml, @"<Style TargetType=""ComboBox"">.*?\n        </Style>", RegexOptions.Singleline).Value;
        Check(comboStyle.Contains("<ControlTemplate TargetType=\"ComboBox\">") && !comboStyle.Contains("SystemColors")
            && comboStyle.Contains("PART_EditableTextBox") && comboStyle.Contains("PART_Popup") && comboStyle.Contains("Theme.Named.PanelBrush"),
            "App.xaml: the ComboBox style holds its own template without SystemColors, with the editable text box and popup parts");
        try
        {
            ThemeService.Apply("dark");
            var combo = new ComboBox();
            combo.Items.Add("N2"); combo.SelectedIndex = 0;
            var host = new Grid();
            host.Children.Add(combo);
            host.Measure(new Size(300, 100)); host.Arrange(new Rect(0, 0, 300, 100));
            combo.ApplyTemplate();
            var toggle = (System.Windows.Controls.Primitives.ToggleButton)combo.Template.FindName("PART_Toggle", combo);
            toggle.ApplyTemplate();
            var bd = (Border)toggle.Template.FindName("Bd", toggle);
            Color box = ((SolidColorBrush)bd.Background).Color, text = ((SolidColorBrush)combo.Foreground).Color;
            Color darkBox = ((SolidColorBrush)Palette("Dark")["Theme.Named.Panel2Brush"]).Color;
            Check(box == darkBox && Contrast(text, box) >= 4.5, $"dark theme ComboBox: box {box} is the palette's input background Theme.Named.Panel2Brush {darkBox}, text {text} contrast {Contrast(text, box):0.0}");
            var editable = new ComboBox { IsEditable = true };
            host.Children.Add(editable);
            host.UpdateLayout();
            editable.ApplyTemplate();
            var editBox = combo.Template.FindName("PART_EditableTextBox", editable) as TextBox;
            var selection = (FrameworkElement)combo.Template.FindName("ContentSite", editable);
            Check(editBox != null && editBox.Visibility == Visibility.Visible && selection.Visibility == Visibility.Hidden,
                "editable ComboBox: the template shows the text box and hides the selection presenter");
        }
        finally { ThemeService.Apply("light"); }
    });

    // ── Theme hover brushes: hover/pressed backgrounds come from the palette (a literal light colour stayed light in the
    //    dark theme, under a near-white label), every Theme.* key is in both palettes, and no button loses its label ──
    Section("theme hover brushes", () =>
    {
        string appDir = Path.Combine(SourceRoot(), "src", "Calculaator.App");
        var xamlFiles = new[] { Path.Combine(appDir, "App.xaml"), Path.Combine(appDir, "MainWindow.xaml") }
            .Concat(Directory.GetFiles(Path.Combine(appDir, "Views"), "*.xaml")).ToList();
        var literalSetters = xamlFiles.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"<Setter\b[^>]*Property=""(Background|BorderBrush)""[^>]*Value=""#[0-9A-Fa-f]+""")
            .Select(m => Path.GetFileName(f) + ": " + m.Value)).ToList();
        Check(literalSetters.Count == 0, "no Background/BorderBrush setter in App.xaml, MainWindow.xaml or Views holds a literal colour"
            + (literalSetters.Count == 0 ? "" : ": " + string.Join("; ", literalSetters)));

        ResourceDictionary Palette(string theme) => new() { Source = new Uri($"pack://application:,,,/Calculaator;component/Themes/Theme.Palette.{theme}.xaml", UriKind.Absolute) };
        var lightKeys = Palette("Light").Keys.Cast<object>().Select(k => k.ToString()!).ToHashSet();
        var darkKeys = Palette("Dark").Keys.Cast<object>().Select(k => k.ToString()!).ToHashSet();
        Check(lightKeys.Count > 100 && lightKeys.SetEquals(darkKeys),
            $"both palettes define the same {lightKeys.Count} keys ({string.Join(", ", lightKeys.Except(darkKeys).Concat(darkKeys.Except(lightKeys)))})");
        var referenced = xamlFiles.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"(?:Static|Dynamic)Resource (Theme\.[\w.]+)").Select(m => m.Groups[1].Value)).ToHashSet();
        var missing = referenced.Where(k => !lightKeys.Contains(k) || !darkKeys.Contains(k)).OrderBy(k => k).ToList();
        Check(referenced.Count > 100 && missing.Count == 0, $"every Theme.* key referenced by XAML ({referenced.Count}) is defined in both palettes"
            + (missing.Count == 0 ? "" : ": missing " + string.Join(", ", missing)));
        Check(referenced.IsSupersetOf(new[] { "Theme.NavButton.HoverBackground", "Theme.ToolButton.HoverBackground", "Theme.NestButton.HoverBackground" }),
            "the navigation, tool and nesting button hover backgrounds are palette keys");

        // Hover and pressed are forced through WPF's own read-only keys, so the real template triggers and style precedence
        // are measured: a template setter on Bd overrode PrimaryButtonStyle's hover trigger (white label on a light background).
        var mouseOver = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var pressed = (DependencyPropertyKey)typeof(System.Windows.Controls.Primitives.ButtonBase).GetField("IsPressedPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var nest = (NestPage)Make(typeof(NestPage), 0)!;
        var styles = new[] { "NavButtonStyle", "NavButtonActiveStyle", "ToolButtonStyle", "PrimaryButtonStyle", "DangerButtonStyle", "SuccessButtonStyle" }
            .Select(key => (Name: key, Style: (Style)app.Resources[key]))
            .Concat(new[] { "NestBtnStyle", "PrimaryNestBtnStyle", "DangerBtnStyle" }.Select(key => (Name: key, Style: (Style)nest.Resources[key])))
            .ToList();
        try
        {
            foreach (string theme in new[] { "light", "dark" })
            {
                ThemeService.Apply(theme);
                foreach (var (name, style) in styles)
                {
                    var button = new Button { Content = "Salvesta", Style = style };
                    var host = new Grid();
                    host.Children.Add(button);
                    host.Measure(new Size(300, 100));
                    host.Arrange(new Rect(0, 0, 300, 100));
                    button.ApplyTemplate();
                    var bd = (Border)button.Template.FindName("Bd", button);
                    Color rest = ((SolidColorBrush)bd.Background).Color;
                    button.SetValue(mouseOver, true);
                    host.UpdateLayout();
                    Color hover = ((SolidColorBrush)bd.Background).Color, hoverText = ((SolidColorBrush)button.Foreground).Color;
                    button.SetValue(pressed, true);
                    host.UpdateLayout();
                    Color down = ((SolidColorBrush)bd.Background).Color, downText = ((SolidColorBrush)button.Foreground).Color;
                    // The bug gave 1,0–1,9 (near-white on a light background); every readable pairing is above 3.
                    Check(Contrast(hoverText, hover) >= 2.5 && Contrast(downText, down) >= 2.5,
                        $"{theme} theme, {name}: the label stays readable on hover {hover} (contrast {Contrast(hoverText, hover):0.0}) and pressed {down} "
                        + $"(contrast {Contrast(downText, down):0.0}); rest {rest}");
                }
            }
        }
        finally { ThemeService.Apply("light"); }
    });

    // ── Old project with a manual gap below today's thickness minimum: the text stays (marked red), the state can still be captured for saving ──
    Section("project nesting state with a too small manual gap", () =>
    {
        var page = new NestPage((INestingService)services[typeof(INestingService)]);
        Exercise(page);
        double? thicknessBefore = SharedState.SelectedThicknessMm;
        try
        {
            SharedState.SelectedThicknessMm = 8;                        // saved 5 mm at 8 mm thickness: the minimum is now 7,5 mm
            page.ImportProjectNestingState(new ProjectNestingState
            {
                Gap = 5, GapAutomatic = false, Margin = 10,
                Sheets = new List<ProjectNestingSheet> { new() { Index = 0, Width = 3000, Height = 1500 } }
            });
            Pump();
            var gap = (TextBox)page.FindName("TxtGap");
            Check(gap.Text == "5" && InputFeedback.IsMarked(gap), $"nesting page: the saved 5 mm gap is kept and marked red at 8 mm thickness (text '{gap.Text}')");
            Check(!page.SyncSheetSettingsForSave(), "nesting page: the sheet settings sync refuses the marked gap (saving no longer depends on it)");
            var captured = page.CaptureProjectNestingState();
            Check(captured.Gap == 5 && !captured.GapAutomatic, "nesting page: the project state still carries the previous 5 mm gap for saving");
        }
        finally
        {
            page.ImportProjectNestingState(null);
            SharedState.SelectedThicknessMm = thicknessBefore;
        }
    });

    // ── Spacing policy thickness (25.09): rows nest with their own thickness, so the gap follows the largest row thickness ──
    Section("nesting spacing follows the largest row thickness", () =>
    {
        var page = new NestPage((INestingService)services[typeof(INestingService)]);
        Exercise(page);
        double? thicknessBefore = SharedState.SelectedThicknessMm;
        string machineBefore = SharedState.SelectedMachineId;
        var gap = (TextBox)page.FindName("TxtGap");
        var status = (TextBlock)page.FindName("TxtStatus");
        SharedState.CalcRows.Clear();
        try
        {
            SharedState.SelectedThicknessMm = 3;                        // Calculation says 3 mm, but one row was edited to 8 mm
            SharedState.CalcRows.Add(new CalcRowItem { Name = "A3", Width = 100, Height = 50, Thickness = 3, Quantity = 1 });
            SharedState.CalcRows.Add(new CalcRowItem { Name = "B8", Width = 100, Height = 50, Thickness = 8, Quantity = 1 });
            gap.Text = "";
            Check(Invoke(page, "ResolvedGapForDisplay") is double auto && auto == PartSpacingPolicy.AutomaticMm(8) && auto == 10,
                "nesting spacing: a blank gap resolves to the automatic 10 mm of the largest row thickness 8 mm (not 5 mm of the selected 3 mm)");
            Invoke(page, "ApplySharedSheetPreset");
            var hint = (TextBlock)page.FindName("TxtGapRecommendation");
            var placeholder = (TextBlock)page.FindName("TxtGapPlaceholder");
            Check(placeholder.Text == "Auto (10)" && hint.Text.StartsWith("Ridade suurim paksus 8 mm") && hint.Text.Contains("erinevad"),
                $"nesting spacing: the hint names the largest row thickness and says the row thicknesses differ (hint '{hint.Text}')");
            gap.Text = "7,5";
            var read = new object?[] { null };
            Check(!InputFeedback.IsMarked(gap) && Invoke(page, "TryReadGap", read) is true && (double)read[0]! == 7.5,
                "nesting spacing: a manual 7,5 mm gap is allowed (minimum 7,5 mm at 8 mm)");
            gap.Text = "5";
            Check(InputFeedback.IsMarked(gap) && Invoke(page, "TryReadGap", new object?[] { null }) is false,
                "nesting spacing: a manual 5 mm gap is refused although the selected 3 mm thickness alone would allow it");

            // Nesting needs only a known thickness; machine, material group and grade are export requirements (TryEnsureExportReady).
            SharedState.SelectedMachineId = string.Empty;
            SharedState.CalcRows.Clear();
            SharedState.CalcRows.Add(new CalcRowItem { Name = "T0", Width = 100, Height = 50, Thickness = 0, Quantity = 1 });
            SharedState.SelectedThicknessMm = null;
            gap.Text = "";
            Invoke(page, "BtnBuildNest_Click", null, null);
            Check(status.Text == "Detailide paksus on teadmata: vali Kalkulatsioonis paksus.",
                $"nesting: without any thickness the page asks for one in Calculation (status '{status.Text}')");
            // 2.7.28: a row without a thickness stops the run with its own message even when a thickness is selected (the solver would throw).
            SharedState.SelectedThicknessMm = 8;
            Invoke(page, "BtnBuildNest_Click", null, null);
            Check(status.Text == "Mõnel real on paksus valimata: vali Kalkulatsioonis paksus.",
                $"nesting: a row without a thickness stops the run with 'Mõnel real on paksus valimata' although 8 mm is selected (status '{status.Text}')");
            SharedState.CalcRows[0].Thickness = 8;
            var sheetW = (TextBox)page.FindName("TxtSheetW");
            sheetW.Text = "abc";                                        // an unreadable sheet stops the run right after the thickness gate
            Invoke(page, "BtnBuildNest_Click", null, null);
            Check(status.Text.StartsWith("Kontrolli lehe parameetreid"),
                $"nesting: with a thickness but no machine the run reaches the field check instead of asking for a machine (status '{status.Text}')");
        }
        finally
        {
            SharedState.CalcRows.Clear();
            SharedState.SelectedThicknessMm = thicknessBefore;
            SharedState.SelectedMachineId = machineBefore;
        }
    });

    // ── Machines: the add-machine dialog validates the name, the pages carry the import/export controls ──
    Section("machines import/export", () =>
    {
        var repo = (ISettingsRepository)services[typeof(ISettingsRepository)];
        var machines = new MachinesPage(repo);
        Exercise(machines);
        foreach (var name in new[] { "BtnAddMachine", "BtnRemoveMachine", "BtnImportMachines", "BtnExportMachines" })
            Check(machines.FindName(name) is Button, $"machines page: button {name} exists");
        foreach (var name in new[] { "EditTruTopsMachine", "EditTruTopsLaser", "EditTruTopsId", "EditNotes" })
            Check(machines.FindName(name) is TextBox, $"machines page: TruTops field {name} exists");

        var existing = new List<MachineConfig> { new() { Id = "star12", Name = "Star 12", HourlyRate = 115, LttGroup = "TC30", LttPowerW = 8000 } };
        var dlg = new NewMachineDialog(existing, existing[0]);
        Exercise(dlg);
        var txtName = (TextBox)dlg.FindName("TxtName");
        var preview = (TextBlock)dlg.FindName("TxtIdPreview");
        var args = new object?[1];
        txtName.Text = "";
        bool ok = (bool)Invoke(dlg, "TryRead", args)!;
        Check(!ok && InputFeedback.IsMarked(txtName), "add-machine dialog: an empty name is refused and marked");
        txtName.Text = "star 12";
        ok = (bool)Invoke(dlg, "TryRead", args)!;
        Check(!ok && InputFeedback.IsMarked(txtName), "add-machine dialog: an existing name (case-insensitive) is refused");
        txtName.Text = "Star-12"; // a different name whose derived Monitor code STAR12 is already taken by "Star 12"
        ok = (bool)Invoke(dlg, "TryRead", args)!;
        Check(!ok && InputFeedback.IsMarked(txtName), "add-machine dialog: a name whose Monitor code is already taken is refused");
        txtName.Text = "Gaas";
        Pump();
        Check(preview.Text.EndsWith("gaas"), $"add-machine dialog: the id preview follows the name ('{preview.Text}')");
        ok = (bool)Invoke(dlg, "TryRead", args)!;
        var made = args[0] as MachineConfig;
        Check(ok && !InputFeedback.IsMarked(txtName) && made != null && made.Id == "gaas" && made.Name == "Gaas" && made.HourlyRate == 115
              && made.LttGroup == "TC30" && made.MonitorCodeOrDefault == "GAAS" && made.Notes.Contains("kontrollida"),
            "add-machine dialog: 'Gaas' becomes id gaas with the template's rate and LTT mapping, Monitor code GAAS, note 'kontrollida'");

        var settings = new SettingsPage(repo);
        Exercise(settings);
        Check(settings.FindName("BtnImportSettings") is Button && settings.FindName("BtnExportSettings") is Button, "settings page: import and export buttons exist");
    });

    // ── TruTops Calculate (25.09): activity factor and LTT time correction on the machines page, operator rate and the
    //    activity-scales-time switch on the settings page, the operator row in the price breakdown ──
    Section("TruTops Calculate fields", () =>
    {
        var repo = (ISettingsRepository)services[typeof(ISettingsRepository)];
        var machines = new MachinesPage(repo);
        Exercise(machines);
        var activity = (TextBox)machines.FindName("EditActivityFactor")!;
        var correction = (TextBox)machines.FindName("EditLttTimeCorrection")!;
        Check(machines.FindName("EditActivityFactor") is TextBox && machines.FindName("EditLttTimeCorrection") is TextBox && machines.FindName("TruTopsCalculatePanel") is StackPanel, "machines page: TruTops Calculate block with activity factor and LTT time correction fields exists");
        Check(((string)activity.ToolTip!).Contains("ei muuda lõikeaega") && ((string)correction.ToolTip!).Contains("100 = TruTopsi aeg"),
            "machines page: the hints say the activity factor does not change the cutting time and 100 = the TruTops time");
        var grid = (DataGrid)machines.FindName("MachinesGrid");
        var aktColumn = grid.Columns.FirstOrDefault(c => c.Header is TextBlock { Text: "Akt. %" } h && ((string)h.ToolTip).StartsWith("Aktiivsusfaktor"));
        Check(aktColumn is DataGridTextColumn { Binding: Binding { Path.Path: "ActivityFactorPct" } }, "machines page: the table has an 'Akt. %' column (tooltip = full name) bound to ActivityFactorPct");
        // Jüri 28.10: „Aja kordaja / %” veerg ja väljad (machines.json time_multiplier), lubatud 0,2…5,0 = −80 … +400 %.
        var multiplierColumn = grid.Columns.FirstOrDefault(c => c.Header is TextBlock { Text: "Aja kordaja / %" } h && ((string)h.ToolTip).StartsWith("Lõikeaja kordaja selle masina kõigile aegadele"));
        Check(multiplierColumn is DataGridTextColumn { Binding: Binding { Path.Path: "TimeMultiplier", Converter: TimeMultiplierLabelConverter labelConverter } }
              && (string)labelConverter.Convert(1.38, typeof(string), null!, CultureInfo.InvariantCulture) == FinestSteelCalculator.Core.Common.TimeMultiplierText.Label(1.38, SharedState.Settings?.Language == "en")
              && ((string)labelConverter.Convert(1.38, typeof(string), null!, CultureInfo.InvariantCulture)).EndsWith("(+38 %)")
              && ((string)labelConverter.Convert(0.9, typeof(string), null!, CultureInfo.InvariantCulture)).EndsWith("(\u221210 %)"),
            "machines page: the table has an 'Aja kordaja / %' column bound to TimeMultiplier that shows the factor and the percentage (1,38 (+38 %), 0,90 (−10 %))");
        var multiplierBox = (TextBox)machines.FindName("EditTimeMultiplier")!;
        var percentBox = (TextBox)machines.FindName("EditTimePercent")!;
        Check(machines.FindName("TimeMultiplierHowTo") is TextBlock { Text: var hintText } && hintText.Contains("Õige aeg / Calculaatori aeg")
              && machines.FindName("TimeMultiplierHelp") is StackPanel help && help.Children.OfType<TextBlock>().Any(t => t.Text.Contains("parandust pole")),
            "machines page: the edit panel explains what the time multiplier is, what it affects and how to compute it");
        multiplierBox.Text = "1,38";
        Check(MachineTimeFields.TryReadTimeMultiplier(multiplierBox, out double readMultiplier) && Math.Abs(readMultiplier - 1.38) < 1e-12 && !InputFeedback.IsMarked(multiplierBox),
            "machines page: time multiplier 1,38 is read locale-independently");
        multiplierBox.Text = "9";
        Check(!MachineTimeFields.TryReadTimeMultiplier(multiplierBox, out _) && InputFeedback.IsMarked(multiplierBox), "machines page: time multiplier 9 (outside 0,2…5,0) is refused and marked");
        // Seotud väljad: protsent ↔ kordaja (salvestub ainult kordaja), kalkulaator õige aeg / Calculaatori aeg.
        percentBox.Text = "+38";
        Check(multiplierBox.Text == "1.38" && !InputFeedback.IsMarked(multiplierBox) && MachineTimeFields.TryReadTimeChange(percentBox, multiplierBox, out double fromPercent) && Math.Abs(fromPercent - 1.38) < 1e-12,
            "machines page: typing +38 in 'Aja muutus %' fills the factor 1.38 and saves 1,38");
        multiplierBox.Text = "0,9";
        Check(percentBox.Text == "-10", "machines page: typing the factor 0,9 fills the percentage -10");
        percentBox.Text = "38 %";
        Check(multiplierBox.Text == "1.38", "machines page: '38 %' (with the % sign) is accepted");
        percentBox.Text = "500";
        Check(InputFeedback.IsMarked(percentBox) && multiplierBox.Text == "1.38" && !MachineTimeFields.TryReadTimeChange(percentBox, multiplierBox, out _),
            "machines page: +500 % (outside −80 … +400 %) is marked, the factor is not changed and nothing is saved");
        percentBox.Text = "0";
        Check(multiplierBox.Text == "1.00" && !InputFeedback.IsMarked(percentBox), "machines page: 0 % = factor 1.00");
        ((TextBox)machines.FindName("EditTimeCorrectMin")!).Text = "0,40";
        ((TextBox)machines.FindName("EditTimeCalcMin")!).Text = "0,29";
        ((Button)machines.FindName("BtnCalcTimeMultiplier")!).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(multiplierBox.Text == "1.38" && percentBox.Text == "+38" && ((TextBlock)machines.FindName("TxtTimeCalcStatus")!).Text.Contains("+38 %"),
            "machines page: the calculator 0,40 / 0,29 fills 1.38 / +38 and says so");
        var args = new object?[2];
        activity.Text = "150"; correction.Text = "100";
        bool ok = (bool)Invoke(machines, "TryReadTruTopsCalculateFields", args)!;
        Check(!ok && InputFeedback.IsMarked(activity) && !InputFeedback.IsMarked(correction), "machines page: activity factor 150 is refused and marked");
        activity.Text = "50"; correction.Text = "abc";
        ok = (bool)Invoke(machines, "TryReadTruTopsCalculateFields", args)!;
        Check(!ok && !InputFeedback.IsMarked(activity) && InputFeedback.IsMarked(correction), "machines page: LTT time correction 'abc' is refused, activity 50 accepted");
        correction.Text = "0";
        ok = (bool)Invoke(machines, "TryReadTruTopsCalculateFields", args)!;
        Check(!ok && InputFeedback.IsMarked(correction), "machines page: LTT time correction 0 is refused");
        correction.Text = "110,5";
        ok = (bool)Invoke(machines, "TryReadTruTopsCalculateFields", args)!;
        Check(ok && !InputFeedback.IsMarked(correction) && (int)args[0]! == 50 && Math.Abs((double)args[1]! - 110.5) < 1e-9,
            "machines page: activity 50 and correction 110,5 read locale-independently");
        Invoke(machines, "ShowTruTopsCalculateFields", new MachineConfig { Id = "x", ActivityFactorPct = 50, LttTimeCorrectionPct = 100 });
        Check(activity.Text == "50" && correction.Text == "100" && !InputFeedback.IsMarked(correction), "machines page: the fields show the machine's values (50 / 100) and clear the marks");

        var settings = new SettingsPage(repo);
        Exercise(settings);
        var rate = (TextBox)settings.FindName("TxtOperatorRate")!;
        Check(rate.Text.Length == 0, "settings page: the operator rate box is empty until the page loads settings (no Loaded handler runs here)");
        var scales = (CheckBox)settings.FindName("ChkActivityScalesTime")!;
        Check(settings.FindName("TxtOperatorRate") is TextBox && settings.FindName("ChkActivityScalesTime") is CheckBox && settings.FindName("OperatorPanel") is StackPanel, "settings page: operator hourly rate and 'activity factor scales time' switch exist");
        Check((string)scales.Content == "Aktiivsusfaktor skaleerib lõikeaega (ainult kui TruTops seda tõesti teeb)"
              && UiLanguage.Translate((string)scales.Content, "en") == "Activity factor scales the cutting time (only if TruTops really does so)"
              && UiLanguage.Translate("Operaatori tunnihind €/h", "en") == "Operator hourly rate €/h" && UiLanguage.Translate("Aktiivsusfaktor %", "en") == "Activity factor %",
            "settings page: the switch wording and the English translations");

        var calc = new CalcPage(dxf);
        Exercise(calc);
        var opValue = (TextBlock)calc.FindName("TxtBreakOperator")!;
        var opLabel = (TextBlock)calc.FindName("LblBreakOperator")!;
        Check(opValue.Visibility == Visibility.Collapsed && opLabel.Visibility == Visibility.Collapsed && opLabel.Text == "Operaator",
            "calculation page: the 'Operaator' breakdown row exists and is hidden until an operator rate is set");
    });

    // ── Inimfaktor (Jüri 25.09): handling times on the machines page, two switches on the settings page, the statistics
    //    row on the nesting page, the PDF summary lines and the price breakdown row ──
    Section("human factor (inimfaktor)", () =>
    {
        var repo = (ISettingsRepository)services[typeof(ISettingsRepository)];
        var machines = new MachinesPage(repo);
        Exercise(machines);
        string[] boxNames = { "EditHandlingLoad", "EditHandlingUnload", "EditHandlingClean", "EditHandlingPallet", "EditHandlingPerPart" };
        var boxes = boxNames.Select(n => machines.FindName(n) as TextBox).ToArray();
        Check(boxes.All(b => b != null) && machines.FindName("HumanFactorPanel") is StackPanel panel
              && LogicalDescendants(panel).OfType<TextBlock>().Any(t => t.Text == "INIMFAKTOR (käsitsemisajad)"),
            "machines page: 'INIMFAKTOR (käsitsemisajad)' block with five handling fields exists");
        Check(boxes.All(b => b!.ToolTip is string tip && tip.Length > 0 && UiLanguage.Translate(tip, "en") != tip),
            "machines page: every handling field has a hint with an English translation");
        Check(new[] { "INIMFAKTOR (käsitsemisajad)", "Lehe pealepanek min", "Lehe mahavõtt + restvõre min", "Laua puhastus min", "Paleti/laua vahetus min", "Detaili käsitsemine s/tk", "Inimfaktor" }
                .All(t => UiLanguage.Translate(t, "en") != t),
            "machines page: handling labels are translated");
        Invoke(machines, "ShowHumanFactorFields", new MachineConfig { Id = "x", HandlingSheetLoadMin = 2.5, HandlingSheetUnloadMin = 3, HandlingTableCleanMin = 0,
            HandlingPalletChangeMin = 1.25, HandlingPerPartS = 12 });
        Check(boxes[0]!.Text == "2.5" && boxes[1]!.Text == "3" && boxes[2]!.Text == "0" && boxes[3]!.Text == "1.25" && boxes[4]!.Text == "12",
            "machines page: the handling fields show the machine's values");
        var hfArgs = new object?[5];
        boxes[0]!.Text = "-1"; boxes[4]!.Text = "abc";
        bool hfOk = (bool)Invoke(machines, "TryReadHumanFactorFields", hfArgs)!;
        Check(!hfOk && InputFeedback.IsMarked(boxes[0]!) && InputFeedback.IsMarked(boxes[4]!) && !InputFeedback.IsMarked(boxes[1]!),
            "machines page: negative sheet loading and text part handling are refused and marked");
        boxes[0]!.Text = "1,5"; boxes[4]!.Text = "20";
        hfOk = (bool)Invoke(machines, "TryReadHumanFactorFields", hfArgs)!;
        Check(hfOk && !InputFeedback.IsMarked(boxes[0]!) && (double)hfArgs[0]! == 1.5 && (double)hfArgs[1]! == 3 && (double)hfArgs[3]! == 1.25 && (double)hfArgs[4]! == 20,
            "machines page: handling times read locale-independently (1,5 / 3 / 1,25 min, 20 s)");

        var settingsPage = new SettingsPage(repo);
        Exercise(settingsPage);
        var chkMonitor = settingsPage.FindName("ChkHumanFactorMonitor") as CheckBox;
        var chkPdf = settingsPage.FindName("ChkHumanFactorPdf") as CheckBox;
        // 2.7.16: lülitid on vahekaardil „Lõikeaeg ja inimfaktor” (ptk 4.2 plokk 10), nimed samad.
        Check(chkMonitor != null && chkPdf != null
              && Ancestors(chkMonitor).OfType<TabItem>().FirstOrDefault()?.Header as string == "Lõikeaeg ja inimfaktor"
              && Ancestors(chkPdf).OfType<TabItem>().FirstOrDefault()?.Header as string == "Lõikeaeg ja inimfaktor",
            "settings page: both human factor switches are on the 'Lõikeaeg ja inimfaktor' tab");
        Check((string)chkMonitor!.Content == "Inimfaktor lisatakse Monitori xlsx aegadesse" && (string)chkPdf!.Content == "Inimfaktor näidatakse PDF-is eraldi reana"
              && UiLanguage.Translate((string)chkMonitor.Content, "en") == "Add the human factor to the Monitor xlsx times"
              && UiLanguage.Translate((string)chkPdf.Content, "en") == "Show the human factor as a separate PDF line"
              && UiLanguage.Translate((string)chkMonitor.ToolTip!, "en") != (string)chkMonitor.ToolTip!
              && UiLanguage.Translate((string)chkPdf.ToolTip!, "en") != (string)chkPdf.ToolTip!,
            "settings page: switch wording, hints and English translations");
        var defaults = new AppSettings();
        Check(!defaults.HumanFactorInMonitor && defaults.HumanFactorInPdf, "settings defaults: Monitor switch off, PDF switch on");

        // Nesting statistics: 'Inimfaktor' row = physical sheets × sheet minutes + parts × s/pc; '—' without handling times.
        var hfMachine = new MachineConfig { Id = "hf-smoke", Name = "HF Smoke", HandlingSheetLoadMin = 2, HandlingSheetUnloadMin = 3, HandlingPerPartS = 45 };
        NestSheet HfSheet(string id, int repeat)
        {
            var part = new Part { Id = id, Name = id, WidthMm = 100, HeightMm = 60, ThicknessMm = 3, MaterialKey = "S355", CutTimeMin = 1 };
            var placed = new PlacedPart { Part = part, X = 10, Y = 10 };
            PartPlacement.Apply(placed, 0, false, false);
            return new NestSheet { Width = 1000, Height = 500, RepeatCount = repeat, PlacedParts = new List<PlacedPart> { placed } };
        }
        var hfSheets = new[] { HfSheet("HF-A", 1), HfSheet("HF-B", 1) }; // 2 × 5 min + 2 × 0,75 min = 11,5 min; lõikeaeg 2 min
        var savedMachines = SharedState.Machines;
        string savedMachineId = SharedState.SelectedMachineId;
        var savedStatSettings = SharedState.Settings;
        try
        {
            SharedState.Settings = new AppSettings(); // Estonian hints, whatever an earlier section left
            SharedState.Machines = new List<MachineConfig> { hfMachine, new() { Id = "plain", Name = "Plain" } };
            SharedState.SelectedMachineId = "hf-smoke";
            var nest = (NestPage)Make(typeof(NestPage), 0)!;
            Exercise(nest);
            var statValue = nest.FindName("TxtStatHumanFactor") as TextBlock;
            var statLabel = nest.FindName("LblStatHumanFactor") as TextBlock;
            Check(statValue != null && statLabel != null && statLabel.Text == "Inimfaktor", "nesting page: statistics panel has an 'Inimfaktor' row");
            typeof(NestPage).GetField("_sheets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(nest, hfSheets);
            Invoke(nest, "UpdateHumanFactorStat");
            Check(statValue!.Text == "11,5 min" && statValue.ToolTip is string breakdown && breakdown.Contains("2 lehte × 5 min/leht = 10 min")
                  && breakdown.Contains("2 detaili × 45 s/tk = 1,5 min"),
                $"nesting page: 'Inimfaktor' shows 11,5 min with the breakdown in the hint ('{statValue.Text}', '{statValue.ToolTip}')");
            SharedState.SelectedMachineId = "plain";
            Invoke(nest, "UpdateHumanFactorStat");
            Check(statValue.Text == "—" && statValue.ToolTip is string noTimes && noTimes.Contains("Masinad → Inimfaktor"),
                "nesting page: a machine without handling times shows '—' and points to the machines page");
        }
        finally
        {
            SharedState.Settings = savedStatSettings;
            SharedState.Machines = savedMachines;
            SharedState.SelectedMachineId = savedMachineId;
        }

        // PDF summary: separate human factor line and cutting time + human factor when human_factor_in_pdf; hidden otherwise
        // and in the customer PDF (cutting time hidden).
        string path = Path.Combine(Path.GetTempPath(), $"fscc-pdf-hf-{Guid.NewGuid():N}.pdf");
        var drawn = new List<string>();
        NestingPdfExportService.DrawnTextSink = drawn;
        try
        {
            NestingPdfExportService.Export(path, hfSheets, "Näidisklient", "HF Smoke", 5, 10, false, new AppSettings { HumanFactorInPdf = true }, null, hfMachine);
            Check(drawn.Contains("Inimfaktor (käsitsemine): 11,5 min") && drawn.Contains("Lõikeaeg + inimfaktor: 13,5 min")
                  && drawn.Any(t => t.StartsWith("Lõikeaeg kokku: 2 min")),
                "PDF: human factor 11,5 min and cutting time + human factor 13,5 min next to the cutting time: " + string.Join(" | ", drawn.Where(t => t.Contains("Inimfaktor") || t.Contains("inimfaktor"))));
            drawn.Clear();
            NestingPdfExportService.Export(path, hfSheets, "Näidisklient", "HF Smoke", 5, 10, false, new AppSettings { HumanFactorInPdf = false }, null, hfMachine);
            Check(drawn.Count > 10 && !drawn.Any(t => t.Contains("Inimfaktor") || t.Contains("inimfaktor")), "PDF: human_factor_in_pdf = false → no human factor line");
            drawn.Clear();
            NestingPdfExportService.Export(path, hfSheets, "Näidisklient", "HF Smoke", 5, 10, true, new AppSettings { HumanFactorInPdf = true }, null, hfMachine);
            Check(drawn.Count > 10 && !drawn.Any(t => t.Contains("Inimfaktor") || t.Contains("inimfaktor") || t.StartsWith("Lõikeaeg kokku")),
                "PDF: customer PDF (cutting time hidden) hides the human factor lines with the cutting time");
            drawn.Clear();
            NestingPdfExportService.Export(path, hfSheets, "Näidisklient", "HF Smoke", 5, 10, false, new AppSettings { HumanFactorInPdf = true },
                new NestingPdfExportOptions(HideCutTime: true), hfMachine);
            Check(!drawn.Any(t => t.Contains("Inimfaktor") || t.Contains("inimfaktor")), "PDF: NestingPdfExportOptions.HideCutTime hides the human factor lines");
            drawn.Clear();
            NestingPdfExportService.Export(path, hfSheets, "Näidisklient", "Plain", 5, 10, false, new AppSettings { HumanFactorInPdf = true }, null,
                new MachineConfig { Id = "plain", Name = "Plain" });
            Check(!drawn.Any(t => t.Contains("Inimfaktor") || t.Contains("inimfaktor")), "PDF: a machine without handling times adds no human factor line");
            drawn.Clear();
            NestingPdfExportService.Export(path, hfSheets, "Customer", "HF Smoke", 5, 10, false, new AppSettings { HumanFactorInPdf = true, Language = "en" }, null, hfMachine);
            Check(drawn.Contains("Human factor (handling): 11,5 min") && drawn.Contains("Cutting time + human factor: 13,5 min"), "PDF: English human factor lines");
        }
        finally
        {
            NestingPdfExportService.DrawnTextSink = null;
            if (File.Exists(path)) File.Delete(path);
        }

        // Monitor xlsx from the nesting page: the settings switch decides whether the handling time reaches columns C/D.
        var savedSettings = SharedState.Settings;
        var savedMachines2 = SharedState.Machines;
        string savedMachineId2 = SharedState.SelectedMachineId;
        try
        {
            SharedState.Machines = new List<MachineConfig> { hfMachine };
            SharedState.SelectedMachineId = "hf-smoke";
            SharedState.Settings = new AppSettings { HumanFactorInMonitor = false };
            var off = NestingXlsxExportService.Prepare(hfSheets);
            SharedState.Settings = new AppSettings { HumanFactorInMonitor = true };
            var on = NestingXlsxExportService.Prepare(hfSheets);
            Check(off.HumanFactorMin == 0 && off.Parts.All(p => p.CutTimeMin == 1) && !off.Warnings.Any(w => w.StartsWith("Inimfaktor"))
                  && Math.Abs(on.HumanFactorMin - 11.5) < 1e-9 && on.Parts.All(p => Math.Abs(p.CutTimeMin - 6.75) < 1e-9)
                  && on.Warnings.Contains("Inimfaktor lisatud Monitori aegadesse (11,5 min); ajad ei võrdu TruTopsiga"),
                "nesting xlsx: switch off → TruTops times; on → D = 1 + 5 + 0,75 min per piece and the status warning");
        }
        finally
        {
            SharedState.Settings = savedSettings;
            SharedState.Machines = savedMachines2;
            SharedState.SelectedMachineId = savedMachineId2;
        }

        var calc = new CalcPage(dxf);
        Exercise(calc);
        var hfValue = calc.FindName("TxtBreakHumanFactor") as TextBlock;
        var hfLabel = calc.FindName("LblBreakHumanFactor") as TextBlock;
        Check(hfValue != null && hfLabel != null && hfLabel.Text == "Inimfaktor" && hfValue.Visibility == Visibility.Collapsed && hfLabel.Visibility == Visibility.Collapsed,
            "calculation page: the 'Inimfaktor' breakdown row exists and is hidden until a machine has part handling time");
    });

    // ── 2.7.16: jaotised eraldi failides (ISmokeSection, tests\Ui.Smoke\*Smoke.cs) ──
    Section("source canvas", () => SourceCanvasSmoke.Run(Check));
    Section("role path exports", () => RolePathSmoke.Run(Check));
    Section("machining export guards", () => MachiningExportGuardSmoke.Run(Check));
    Section("drawing role editor", () => DrawingRoleEditorSmoke.Run(Check));
    Section("drawing guidance session", () => DrawingRoleSessionSmoke.Run(Check));
    Section("interactive drawing guidance", () => DrawingGuidanceSmoke.Run(Check));
    Section("drawing output folder", () => DrawingOutputFolderSmoke.Run(Check));
    var smokeContext = new SmokeContext(Check, Exercise, t => Make(t, 0), services, configDir);
    foreach (var smokeSection in SmokeRegistry.All())
        Section(smokeSection.Title, () => smokeSection.Run(smokeContext));

    // ── helpers ─────────────────────────────────────────────────────────────
    void Section(string title, Action body)
    {
        if (onlySections != null && !title.Contains(onlySections, StringComparison.OrdinalIgnoreCase)) return;
        dispatcherErrors.Clear();
        try { body(); }
        catch (Exception ex) { Check(false, $"{title}: {Describe(ex)}"); }
    }

    object? Make(Type type, int depth)
    {
        if (services.TryGetValue(type, out var service)) return service;
        if (type == typeof(string)) return "Smoke";
        if (type.IsEnum) return Enum.GetValues(type).GetValue(0);
        if (type.IsPrimitive || type == typeof(decimal)) return Convert.ChangeType(1, type, CultureInfo.InvariantCulture);
        if (Nullable.GetUnderlyingType(type) is { } inner) return Make(inner, depth);
        if (depth > 4) throw new NotSupportedException($"no sample value for {type.Name}");
        if (type.IsGenericType && type.GetGenericArguments().Length == 1
            && type.IsAssignableFrom(typeof(List<>).MakeGenericType(type.GetGenericArguments())))
        {
            // IEnumerable<T>, IList<T>, List<T>: one sample item, so item templates are built too.
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type.GetGenericArguments()))!;
            list.Add(Make(type.GetGenericArguments()[0], depth + 1));
            return list;
        }
        if (type.IsAbstract || type.IsInterface)
            throw new NotSupportedException($"no instance of {type.Name}: add the service the app passes to the list above");
        var ctor = type.GetConstructors().OrderBy(c => c.GetParameters().Length).FirstOrDefault();
        if (ctor == null)
            return type.IsValueType ? Activator.CreateInstance(type) : throw new NotSupportedException($"{type.Name} has no public constructor");
        return ctor.Invoke(ctor.GetParameters().Select(p => Make(p.ParameterType, depth + 1)).ToArray());
    }

    void Exercise(FrameworkElement view)
    {
        var size = new Size(1600, 1000);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        foreach (var element in LogicalDescendants(view).OfType<FrameworkElement>().ToList())
            element.ApplyTemplate();                                 // collapsed parts are not laid out; build them too
        Pump();
        if (dispatcherErrors.Count > 0) ExceptionDispatchInfo.Capture(dispatcherErrors[0]).Throw();
    }

    void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    // Opens a cell as a user does, types (a function of the edit box text), presses Enter; returns what cell and box showed.
    (string Shown, string Edit, bool Began, bool Error) EditCell(DataGrid grid, object item, string header, Func<string, string> typing)
    {
        var column = Column(grid, header);
        grid.CurrentCell = new DataGridCellInfo(item, column);
        grid.UpdateLayout();
        string shown = (column.GetCellContent(item) as TextBlock)?.Text ?? "";
        if (!grid.BeginEdit())
            return (shown, "", false, false);
        var box = (TextBox)column.GetCellContent(item);
        string edit = box.Text;
        box.Text = "";                                               // select all and type: the box is changed
        box.Text = typing(edit);
        bool committed = grid.CommitEdit(DataGridEditingUnit.Row, true);
        bool error = Validation.GetHasError(box);
        if (!committed || error) grid.CancelEdit(DataGridEditingUnit.Row);
        Pump();
        return (shown, edit, true, error);
    }
}

static IEnumerable<(DataGrid Grid, DataGridTextColumn Column)> TypedNumberColumns(FrameworkElement view)
    => LogicalDescendants(view).OfType<DataGrid>().Where(g => !g.IsReadOnly)
        .SelectMany(g => g.Columns.OfType<DataGridTextColumn>()
            .Where(c => !c.IsReadOnly && c.Binding is Binding { Converter: NumberInputConverter })
            .Select(c => (g, c)));

// The binding format of the edit box the column makes when a cell is opened ("" = none: the exact value).
static string EditFormat(DataGridColumn column)
{
    var generate = typeof(DataGridColumn).GetMethod("GenerateEditingElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
    var box = (TextBox)generate.Invoke(column, new object?[] { null, null })!;
    var binding = BindingOperations.GetBinding(box, TextBox.TextProperty) ?? throw new InvalidOperationException("the edit box has no binding");
    return binding.StringFormat ?? "";
}

static DataGridColumn Column(DataGrid grid, string header) => grid.Columns.Single(c => (c.Header as string) == header);

static object? Invoke(object target, string method, params object?[] args)
    => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(target, args);

// The folder holding src/ and tests/, from this file's compile-time path: the tests run where they were built.
static string SourceRoot([CallerFilePath] string thisFile = "")
    => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

static string Invariant(double? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "null";

// WCAG contrast ratio of two colours: 1 = the same, 21 = black on white.
static double Contrast(Color a, Color b)
{
    static double Luminance(Color c)
    {
        static double Channel(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
    double la = Luminance(a), lb = Luminance(b);
    return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
}

static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
{
    int count = VisualTreeHelper.GetChildrenCount(root);
    for (int i = 0; i < count; i++)
    {
        var child = VisualTreeHelper.GetChild(root, i);
        yield return child;
        foreach (var descendant in VisualDescendants(child))
            yield return descendant;
    }
}

static IEnumerable<DependencyObject> Ancestors(DependencyObject node)
{
    for (var parent = LogicalTreeHelper.GetParent(node) ?? VisualTreeHelper.GetParent(node); parent != null;
         parent = LogicalTreeHelper.GetParent(parent) ?? VisualTreeHelper.GetParent(parent))
        yield return parent;
}

static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
{
    foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
    {
        yield return child;
        foreach (var descendant in LogicalDescendants(child))
            yield return descendant;
    }
}

static string Describe(Exception ex)
{
    var parts = new List<string>();
    for (var e = ex; e != null; e = e.InnerException)
        if (e is not TargetInvocationException)
            parts.Add($"{e.GetType().Name}: {e.Message}");
    return string.Join(" -> ", parts);
}

/// <summary>A presentation source without a window: its root counts as loaded, and key events have a source.</summary>
sealed class OffscreenSource : PresentationSource
{
    private Visual? _root;
    public override Visual? RootVisual
    {
        get => _root;
        set { var old = _root; _root = value; RootChanged(old, value); }
    }
    public override bool IsDisposed => false;
    protected override CompositionTarget? GetCompositionTargetCore() => null;
}
