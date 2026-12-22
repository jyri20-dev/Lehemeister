using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.App.Wpf.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf;

/// <summary>Mida töötlemata UI-lõime erindiga teha (<see cref="App.ClassifyUiError"/>).</summary>
public enum UiErrorKind
{
    /// <summary>Peaaken pole kunagi laadinud: teata ja sulge nagu OnStartup.</summary>
    StartupFailure,
    /// <summary>Peaaken on juba suletud: ainult logisse.</summary>
    LogOnly,
    /// <summary>Mälu sai otsa: rakendus ei pruugi enam korrektselt töötada – salvesta ja käivita uuesti.</summary>
    OutOfMemory,
    /// <summary>Üks UI-viga (nupp, lohistus): rakendus jätkab.</summary>
    Continue
}

public sealed record UiErrorDecision(UiErrorKind Kind, string Message, string Caption);

public partial class App : Application
{
    private FinestSteelCalculator.Infrastructure.Resources.ProcessMemoryBudget? _memoryBudget;
    private DispatcherTimer? _licenseTimer;
    private bool _activationOpen;
    private bool RequireActivation()
    {
        if (!FinestSteelCalculator.Infrastructure.Licensing.LicenseStore.Enforced ||
            FinestSteelCalculator.Infrastructure.Licensing.LicenseStore.Status().Valid) return true;
        var activation = new Views.LicenseActivationWindow();
        return activation.ShowDialog() == true;
    }

    private void StartLicenseWatch()
    {
        _licenseTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _licenseTimer.Tick += (_, _) =>
        {
            if (_activationOpen || FinestSteelCalculator.Infrastructure.Licensing.LicenseStore.Status().Valid) return;
            _activationOpen = true;
            var main = MainWindow;
            bool enabled = main?.IsEnabled ?? false;
            try
            {
                if (main != null) main.IsEnabled = false;
                if (RequireActivation())
                {
                    MainWindow = main;
                    if (main != null) main.IsEnabled = enabled;
                }
                else if (IsEmbedded)
                {
                    _licenseTimer.Stop();
                    _returnToHost?.Invoke();
                }
                else Shutdown(0);
            }
            finally
            {
                MainWindow = main;
                _activationOpen = false;
            }
        };
        _licenseTimer.Start();
    }

    private bool IsEmbedded { get; set; }
    private Action? _returnToHost;
    private bool _embeddedReady;
    private bool _closingEmbedded;

    // ElementHost and the Calculator window share the Lehemeister UI thread and message loop.
    // The WPF window remains the owner of the Calculator dialogs and pages.
    public static MainWindow? OpenEmbedded(Action returnToHost)
    {
        var app = Application.Current as App;
        if (app == null)
        {
            app = new App { IsEmbedded = true, ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
        }
        app._returnToHost = returnToHost;
        app._activationOpen = true;
        try
        {
            if (!app.RequireActivation()) return null;
            if (!app._embeddedReady)
            {
                EmbeddedWorkspaceFiles.Prepare();
                DrawingPrepHost.Configure(Environment.ProcessPath);
                AppLogger.Log("Jõudlus", PerformanceApplier.ApplyRenderModeFromConfig(ConfigDir));
                StartCrashDiagnosticsForWorkspace();
                app.InitializeWorkspace();
                var window = new MainWindow { ShowInTaskbar = false, MinWidth = 0, MinHeight = 0 };
                app.MainWindow = window;
                window.Closing += (_, e) =>
                {
                    if (app._closingEmbedded) return;
                    e.Cancel = true;
                    app._returnToHost?.Invoke();
                };
                app._embeddedReady = true;
                app.StartLicenseWatch();
            }
            else app._licenseTimer?.Start();
            if (app.MainWindow is MainWindow main)
            {
                main.IsEnabled = true;
                return main;
            }
            return null;
        }
        finally { app._activationOpen = false; }
    }

    internal static bool ReturnToHost()
    {
        if (Application.Current is not App { IsEmbedded: true } app) return false;
        app._returnToHost?.Invoke();
        return true;
    }

    public static bool ConfirmEmbeddedClose()
        => Application.Current?.MainWindow is not MainWindow main || main.ConfirmEmbeddedClose();

    public static void CloseEmbedded()
    {
        if (Application.Current is not App { IsEmbedded: true, _embeddedReady: true } app) return;
        app._closingEmbedded = true;
        app._licenseTimer?.Stop();
        app.MainWindow?.Close();
        SessionJournal.End("Lehemeister closed");
        UsageTelemetry.Stop();
    }

    public static long AppliedMemoryLimitBytes => (Application.Current as App)?._memoryBudget?.LimitBytes ?? 0;
    public static string AppDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator");

    public static string DbPath =>
        Path.Combine(AppDataDir, "fscc.sqlite");

    public static string ConfigDir => WorkspacePaths.Config;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (IsEmbedded)
        {
            base.OnStartup(e);
            return;
        }
        if (!IsApplicationProcess)
        {
            InitializeWorkspace();
            base.OnStartup(e);
            return;
        }
        // 2.7.17 (U1, U2): enne kõike muud – viimase võimaluse käsitlejad ja seansi algusmärk (kumbki ei viska ega oota).
        StartCrashDiagnostics();
        if (IsApplicationProcess && IsSessionSelfTest(e.Args))
        {
            // Automaattesti lüliti (Ui.Smoke käivitab päris Calculaator.exe): seansi algus on kirjutatud, edasi ei tehta midagi –
            // andmebaasi, seadeid ega akent ei ole; OnExit kirjutab seansi lõpu.
            Shutdown(0);
            return;
        }
        try
        {
            AppLogger.Log("Jõudlus",PerformanceApplier.ApplyRenderModeFromConfig(ConfigDir));
            // The launcher opens before DB/services and before attaching the desktop memory budget.
            bool showStartupChoice = false;
            if (IsApplicationProcess)
            {
                try { showStartupChoice = SharedServerClient.CanChooseStartupMode(SharedServerClient.ReadConfig()); }
                catch (Exception ex) { AppLogger.LogException("Startup", ex, "Avamisviisi seadistus; jätkan tavaprogrammis"); }
            }
            if(IsApplicationProcess && showStartupChoice && !e.Args.Any(a=>a.Equals("--desktop",StringComparison.OrdinalIgnoreCase)))
            {
                ShutdownMode=ShutdownMode.OnExplicitShutdown;
                var choice=new Views.StartupChoiceWindow();
                var accepted=choice.ShowDialog()==true;
                MainWindow=null;
                if(!accepted || choice.SelectedMode=="web"){Shutdown(0);return;}
            }
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            if(IsApplicationProcess)
            {
                int configuredGb=FinestSteelCalculator.Infrastructure.Resources.ProcessMemoryBudget.ReadLimitGb(ConfigDir);
                if(configuredGb>0)_memoryBudget=FinestSteelCalculator.Infrastructure.Resources.ProcessMemoryBudget.AttachCurrent(configuredGb);
                AppLogger.Log("Jõudlus",_memoryBudget==null?"Fikseeritud koondmälupiir puudub; mootor kasutab jõudlusseadete mälueelarvet."
                    :$"Programmi ja arvutusabiprotsesside koondmälupiir: {_memoryBudget.LimitBytes/1024/1024/1024} GB");
                if (!RequireActivation()) { Shutdown(0); return; }
                MainWindow = null;
            }
            ShutdownMode=ShutdownMode.OnLastWindowClose;
            InitializeWorkspace();
            base.OnStartup(e);
            MainWindow = new MainWindow();
            MainWindow.Show();
            StartLicenseWatch();
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Startup", ex, "Rakenduse käivitamine");
            MessageBox.Show(ex.Message, "Käivitamise viga", MessageBoxButton.OK, MessageBoxImage.Error);
            if (IsEmbedded) _returnToHost?.Invoke();
            else Shutdown(-1);
        }
    }

    private void InitializeWorkspace()
    {
        Directory.CreateDirectory(AppDataDir);
        Directory.CreateDirectory(ConfigDir);
        // 2.7.16 (D8): olemasolev ConfigData saab tarnitud vaikefailidest (ConfigDefaults) puuduvad võtmed ja kirjed,
        // enne varukoopia; kasutaja väärtusi üle ei kirjutata. Viga ei peata käivitust.
        try { AppLogger.Log("Config", ConfigUpgrade.RunSilent(ConfigDir).Summary()); }
        catch (Exception ex) { AppLogger.LogException("Config", ex, "Konfiguratsiooni uuendus käivitusel"); }
        // 2.7.17 (Seaded → Jõudlus): akna joonistamise režiim enne esimest akent (perf_render_mode loetakse otse settings.json-ist;
        // „software” = tarkvaraline joonistamine draiveri- ja kaugtöölaua probleemide korral). Ei viska; tulemus on logirida.

        SqliteBootstrap.EnsureCreated(DbPath);
        ServiceLocator.Register(ConfigDir, DbPath);
        // Jüri 28.10: kasutusandmed (Seaded → Kasutusandmed) – nõusolekuta ja serverita ei koguta midagi; ei viska.
        if (IsApplicationProcess || IsEmbedded) UsageTelemetry.Start();

        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is global::FinestSteelCalculator.App.Wpf.MainWindow main)
                {
                    _mainWindowLoaded = true;
                    // Profiilivalik ootel või värske kaust (esimese käivituse impordiküsimus): pärast peaakna laadimist.
                    if (ConfigLifecyclePromptDue())
                        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                            new Action(async () => await main.ShowPendingConfigUpgradeAsync()));
                    // 2.7.17 (U2): eelmine seanss lõppes ootamatult → üks mitteblokeeriv teade (kontroll võib veel taustal käia).
                    WatchStartupNotice(main);
                    // Jüri 28.10: ühekordne kasutusandmete küsimus (mitteblokeeriv riba), kui server on seadistatud ja vastust pole.
                    Views.UsageConsentStrip.Schedule(main);
                }
                if (sender is Window window && window is not global::FinestSteelCalculator.App.Wpf.MainWindow)
                    UiLanguage.Apply(window, SharedState.Settings?.Language);
            }));

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        if (IsApplicationProcess || IsEmbedded) NasLicenseClient.StartHeartbeat(UsageTelemetry.AppVersion);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SessionJournal.End($"exit code {e.ApplicationExitCode}");
        // Pärast seansi lõpumärki: kui Windows katkestab sulgemise saatmise ajal, ei loeta seda järgmisel käivitusel krahhiks.
        UsageTelemetry.Stop();                                   // lehe aeg, seansi lõpp ja saatmine kuni ~2 s; ülejäänu faili
        _memoryBudget?.Dispose();
        base.OnExit(e);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Windowsi väljalogimine või sulgemine: kui OnExit ei jõua käivituda, ei loeta seda järgmisel käivitusel krahhiks.
        SessionJournal.NoteWindowsSessionEnding(e.ReasonSessionEnding.ToString());
        base.OnSessionEnding(e);
    }

    // ── 2.7.17 (U1): viimase võimaluse käsitlejad ────────────────────────────────────────────────────────────────────

    /// <summary>Protsess on rakendus ise (käivitatud Calculaator.exe kaudu), mitte test või rakis, mis loob <see cref="App"/> objekti:
    /// WPF kutsub OnStartup-i ka sellises protsessis kohe, kui dispetšerit esimest korda pumbatakse.</summary>
    public static bool IsApplicationProcess => IsApplicationEntry(System.Reflection.Assembly.GetEntryAssembly());

    /// <summary>Sisenemiskooste on rakenduse enda kooste (testitav ilma protsessi käivitamata: test, rakis ja puuduv kooste on eitavad).</summary>
    internal static bool IsApplicationEntry(System.Reflection.Assembly? entryAssembly) => ReferenceEquals(entryAssembly, typeof(App).Assembly);

    /// <summary>Käsurea lüliti <c>--session-selftest</c>: käivitus teeb ainult seansi alguse ja lõpu (vt OnStartup). Ui.Smoke kasutab seda,
    /// et kontrollida päris Calculaator.exe käivitusteed – ilma selleta ei märkaks ükski komplekt, kui diagnostika päris exe-s välja lülituks.</summary>
    internal static bool IsSessionSelfTest(string[]? args)
        => args != null && args.Any(a => string.Equals(a, "--session-selftest", StringComparison.OrdinalIgnoreCase));

    /// <summary>Käsitlejad ja seansi algusmärk ainult rakenduse enda protsessis. Testprotsessis jääks seansi märk kasutaja logikausta
    /// maha (testil ei ole OnExit-it) ja järgmine päris käivitus teataks ootamatust sulgumisest, mida ei olnud.</summary>
    private static void StartCrashDiagnostics()
    {
        if (IsApplicationProcess) StartCrashDiagnosticsForWorkspace();
    }

    private static void StartCrashDiagnosticsForWorkspace()
    {
        InstallLastChanceHandlers();
        SessionJournal.Begin();
    }

    private static int _lastChanceHandlersInstalled;
    [ThreadStatic] private static bool _inFirstChance;

    /// <summary>Protsessi tasandi käsitlejad, mida 2.7.16-s ei olnud (ainult DispatcherUnhandledException): töötlemata erind
    /// mistahes lõimel, jälgimata Task ja viimaste first-chance erindite ring. Kordumatu (teine kutse ei tee midagi).</summary>
    public static void InstallLastChanceHandlers()
    {
        if (Interlocked.Exchange(ref _lastChanceHandlersInstalled, 1) == 1) return;
        AppLogger.PrepareEmergencyResources();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLogger.LogFatal("AppDomain.UnhandledException", e.ExceptionObject, e.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // .NET 8 ei lõpeta protsessi jälgimata Task-i pärast; kirje jääb logisse ja erind loetakse nähtuks.
            AppLogger.LogFatal("TaskScheduler.UnobservedTaskException", e.Exception, false);
            e.SetObserved();
        };
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            if (_inFirstChance) return;                              // käsitleja enda sees tekkinud erind ei tohi siia tagasi tulla
            _inFirstChance = true;
            try { AppLogger.NoteFirstChance(e.Exception); }
            catch { }
            finally { _inFirstChance = false; }
        };
    }

    private static bool _reportingUiError;
    private bool _mainWindowLoaded;                              // peaaken on vähemalt korra laadinud (rakendus käivitus)
    private bool _configPromptShown;                             // uuenduse dialoog / impordiküsimus ainult peaakna esimesel laadimisel

    /// <summary>upgrade_state.json ütleb „profiilivalik ootel” või kaust on värske (olekufail puudub, ConfigData = ConfigDefaults).</summary>
    private bool ConfigLifecyclePromptDue()
    {
        if (_configPromptShown) return false;
        _configPromptShown = true;
        try
        {
            return ConfigUpgrade.IsProfileChoicePending(ConfigUpgrade.StateFilePath, ConfigDir)
                   || ConfigUpgrade.IsFreshInstall(ConfigDir, ConfigUpgrade.DefaultsDir, ConfigUpgrade.StateFilePath);
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Config", ex, "Konfiguratsiooni uuenduse oleku lugemine");
            return false;
        }
    }

    /// <summary>Otsus töötlemata UI-lõime erindi kohta (puhas funktsioon, testitav ilma aknata).</summary>
    public static UiErrorDecision ClassifyUiError(Exception exception, bool mainWindowEverLoaded, bool mainWindowLoadedNow)
    {
        // Peaaken pole kunagi laadinud: käivitusviga ei tohi peita ega rakendust aknata rippuma jätta – teata ja sulge nagu OnStartup.
        if (!mainWindowEverLoaded)
            return new UiErrorDecision(UiErrorKind.StartupFailure, exception.Message, "Käivitamise viga");
        // Peaaken on juba suletud (rakendus sulgumas): hiline erind jääb ainult logisse, "Käivitamise viga" teadet ega Shutdown(-1) ei tule.
        if (!mainWindowLoadedNow)
            return new UiErrorDecision(UiErrorKind.LogOnly, string.Empty, string.Empty);
        // 2.7.17: mälupuuduse järel ei saa lubada, et rakendus „jätkab tööd” – pooleli võib olla ükskõik mis.
        if (AppLogger.IsOutOfMemory(exception))
            return new UiErrorDecision(UiErrorKind.OutOfMemory,
                "Arvuti mälu sai otsa – viimane toiming katkes ja programm ei pruugi enam õigesti töötada.\n\n"
                + "Salvesta projekt (Fail → Salvesta) ja käivita programm uuesti. Kirje on logis (Logid).\n\n" + exception.Message,
                "Mälu sai otsa");
        return new UiErrorDecision(UiErrorKind.Continue,
            "Ootamatu viga. Rakendus jätkab tööd, kuid viimane toiming võib olla pooleli.\n\n" + exception.Message, "Ootamatu viga");
    }

    private void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Mälupuudus logitakse ette eraldatud ressurssidega (tavaline kirje ei pruugi enam mahtuda).
        if (AppLogger.IsOutOfMemory(e.Exception)) AppLogger.LogOutOfMemory("UI", e.Exception, "Töötlemata UI erind");
        else AppLogger.LogException("UI", e.Exception, "Töötlemata UI erind");
        UsageTelemetry.Error(e.Exception, "dispatcher");          // ainult tüüp ja koht, mitte teade (nõusolekuta no-op)
        e.Handled = true;                                        // üks UI-viga (nupp, lohistus) ei tohi kogu rakendust sulgeda

        var decision = ClassifyUiError(e.Exception, _mainWindowLoaded, MainWindow is { IsLoaded: true });
        switch (decision.Kind)
        {
            case UiErrorKind.StartupFailure:
                ReportUiError(decision.Message, decision.Caption);
                if (IsEmbedded) _returnToHost?.Invoke();
                else Shutdown(-1);
                break;
            case UiErrorKind.LogOnly:
                break;
            default:
                ReportUiError(decision.Message, decision.Caption);
                break;
        }
    }

    private void ReportUiError(string message, string caption)
    {
        if (_reportingUiError) return;                           // teate ajal tekkinud järgmine viga jääb ainult logisse
        _reportingUiError = true;
        try
        {
            MessageBox.Show(MainWindow is { IsLoaded: true } ? MainWindow : null, message, caption,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex) { AppLogger.LogException("UI", ex, "Veateate näitamine"); }
        finally { _reportingUiError = false; }
    }

    // ── 2.7.17 (U2): teade ootamatult lõppenud eelmise seansi kohta ──────────────────────────────────────────────────

    private bool _startupNoticeShown;

    /// <summary>Näitab teadet üks kord: kohe, kui eelmise seansi kontroll on juba valmis, muidu siis, kui see taustal valmis saab.</summary>
    private void WatchStartupNotice(Window main)
    {
        void Show(string text) => main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (_startupNoticeShown || !main.IsLoaded) return;
            _startupNoticeShown = true;
            try
            {
                bool shown = ShowStartupNotice(main, SharedState.Settings?.Language == "en" ? "The program closed unexpectedly last time – see Logs" : text) != null;
                AppLogger.Log("Session", shown ? "Kasutajale näidati teadet: " + text : "Teadet ei saanud näidata (peaakna sisu ei ole paneel): " + text);
            }
            catch (Exception ex) { AppLogger.LogException("Session", ex, "Ootamatu sulgumise teate näitamine"); }
        }));
        SessionJournal.NoticeReady += Show;
        if (SessionJournal.PendingNotice is { } pending) Show(pending);
    }

    /// <summary>Mitteblokeeriv teateriba peaakna sisus (all paremal, ristiga suletav) – ei ole dialoog ega eraldi aken, nii et
    /// käivitus ei jää selle taha ootama ja testid jäävad dialoogivabaks. Tagastab riba (null, kui akna sisu ei ole paneel).</summary>
    public static FrameworkElement? ShowStartupNotice(Window main, string text)
    {
        if (main.Content is not Panel root) return null;
        var message = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5, FontWeight = FontWeights.SemiBold,
            MaxWidth = 420
        };
        // Jüri 03.11: riba värvid teema võtmetest (vahetuvad ☀ nupuga) – tumedas teemas oli hele oranž riba keset tumedat akent.
        message.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.AttentionBrush");
        var close = new Button
        {
            Content = "✕", Width = 26, Height = 26, Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            ToolTip = "Sulge teade", Cursor = System.Windows.Input.Cursors.Hand
        };
        close.SetResourceReference(Control.ForegroundProperty, "Theme.Named.AttentionBrush");
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(message);
        content.Children.Add(close);
        var strip = new Border
        {
            Child = content, Padding = new Thickness(14, 9, 8, 9), Margin = new Thickness(0, 0, 18, 40), CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            SnapsToDevicePixels = true
        };
        strip.SetResourceReference(Border.BackgroundProperty, "Theme.Named.AttentionBgBrush");
        strip.SetResourceReference(Border.BorderBrushProperty, "Theme.BorderBrush.EAA86F");
        if (root is Grid grid)
        {
            Grid.SetRowSpan(strip, Math.Max(1, grid.RowDefinitions.Count));
            Grid.SetColumnSpan(strip, Math.Max(1, grid.ColumnDefinitions.Count));
        }
        Panel.SetZIndex(strip, 1000);
        close.Click += (_, _) => root.Children.Remove(strip);
        root.Children.Add(strip);
        return strip;
    }
}
