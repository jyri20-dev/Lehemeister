using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.IO;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    public partial class MainWindow : Window
    {
        private void RefreshTitleBarTheme() => ThemeService.ApplyTitleBar(this);

        private static readonly JsonSerializerOptions _jsonOpts = new() { WriteIndented = true };

        private Button? _activeNavButton;
        private bool _themeReady;

        private readonly IDxfImportService _dxfImportService;
        private readonly INestingService _nestingService;
        private readonly SettingsRepository _settingsRepo;
        private readonly QuoteRepository _quoteRepo;

        private readonly CalcPage _calcPage;
        private readonly NestPage _nestPage;
        private readonly QuoteHistoryPage _quotePage;
        private readonly LttPage _lttPage;

        private readonly DispatcherTimer _clockTimer;

        public MainWindow()
        {
            InitializeComponent();
            var workArea = SystemParameters.WorkArea;
            MinWidth = Math.Min(MinWidth, workArea.Width);
            MinHeight = Math.Min(MinHeight, workArea.Height);
            Width = Math.Min(Width, workArea.Width);
            Height = Math.Min(Height, workArea.Height);
            SizeChanged += (_, _) => SidebarColumn.Width = new GridLength(ActualWidth < 1200 ? 250 : 290);   // 2.7.31: detailide nimekiri
            TxtVersionInfo.Text = $"v{AboutWindow.Version}";
            if (ThemeService.HostTheme != null)
            {
                // Lehemeistri aknas: vaadet (hele/tume), kellaaega ja teisi töövahendeid näitab Lehemeister ise.
                ThemeToggle.Visibility = Visibility.Collapsed;
                BtnKorrastaja.Visibility = Visibility.Collapsed;
                TxtDateTime.Visibility = Visibility.Collapsed;
            }
            MainFrame.Navigated += (_, _) => Dispatcher.BeginInvoke(new Action(RefreshLanguage), DispatcherPriority.Loaded);

            _dxfImportService = ServiceLocator.Get<IDxfImportService>();
            _nestingService = ServiceLocator.Get<INestingService>();
            _settingsRepo = ServiceLocator.Get<SettingsRepository>();
            _quoteRepo = new QuoteRepository(App.DbPath);

            _calcPage = new CalcPage(_dxfImportService);
            _nestPage = new NestPage(_nestingService);
            _calcPage.AutoThicknessChosen = OnAutoThicknessChosen;   // „Automaatne” + mitu paksust: pakutakse partiideks jagamist
            _calcPage.SorterFolderHandler = ImportSorterFolderByThicknessAsync;   // korrastaja kaust: paksused automaatselt, lehe mõõdud ühes aknas
            _calcPage.HostWindow = this;                        // 2.7.31: tabel võib olla peidus – lõppkontrolli aken ikka peaaknas
            _nestPage.HostWindow = this;
            _calcPage.StaleNestGuard = _nestPage.StopForStaleNestExport;   // 2.7.32 (kiri p 2.1.3.2): vana nestingut Kalkulatsiooni Excelisse ei ekspordita
            RegisterFinalCheckGate();                           // 2.7.16 lõppkontrolli värav (MainWindow.FinalCheck.cs)

            _calcPage.NavigateToNestingRequested += () =>
            {
                SetActivePage(BtnNesting, "Calculaator", _nestPage);
            };
            _quotePage = new QuoteHistoryPage(_quoteRepo, _settingsRepo.UsesSharedServer);
            // Üks eksemplar: filtrid jäävad alles; uus tabel arvutab kalkulatsiooni read ümber.
            _lttPage = new LttPage(_settingsRepo);
            _lttPage.TableChanged += () => _calcPage.OnCuttingParametersChanged();
            // Masinad ja Seaded lehed (uus eksemplar igal avamisel) teatavad muudatustest SharedState'i kaudu.
            SharedState.MachinesChanged += () => _calcPage.OnMachinesChanged();
            SharedState.SettingsChanged += () => _calcPage.OnSettingsChanged();

            SharedState.SelectedClientChanged += () => Dispatcher.Invoke(PopulateClientNav);
            InitBatches();                                      // 2.7.31 partiid (MainWindow.Batches.cs)
            InitPartsTree();                                    // 2.7.31 detailide nimekiri, kogused, Alt+G (MainWindow.PartsTree.cs)
            InitSharedJobs();                                   // ühised tööd serveris (MainWindow.SharedJobs.cs)

            Loaded += async (_, _) =>
            {
                try { await LoadSharedConfigAsync(); }
                finally { _configReady.TrySetResult(); }
                ThemeService.Apply(SharedState.Settings.Theme);
                RefreshTitleBarTheme();
                ThemeToggle.IsChecked = ThemeService.IsDark;
                _themeReady = true;
                RefreshBrand();
                RefreshLanguage();
            };

            _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _clockTimer.Tick += (_, _) =>
            {
                TxtDateTime.Text = DateTime.Now.ToString("dd.MM.yyyy  HH:mm:ss");
                UpdateStatBar();
            };
            _clockTimer.Start();

            SetActivePage(BtnNesting, "Calculaator", _nestPage);   // 2.7.31: algleht on ühendatud tööala
        }

        private async Task LoadSharedConfigAsync()
        {
            try
            {
                await SharedConfiguration.RefreshAsync(App.ConfigDir);
                await _settingsRepo.ValidateKnownConfigFilesAsync();

                SharedState.Settings = await _settingsRepo.LoadSettingsAsync();
                SharedState.Materials = (await _settingsRepo.LoadMaterialsAsync()).ToList();
                // Aktiivsed ja nähtavad masinad; kui ühtegi sellist ei ole, esimene aktiivne, et masinavalik ei jääks tühjaks.
                SharedState.Machines = MachineCatalog.ActiveMachines(await _settingsRepo.LoadMachinesAsync());
                // 2.7.31 (Lehe kiri p 1.2.1): töökavad; puuduv fail = vaikimisi (0./1.1./1.2. igale pingile), vigane fail logisse.
                SharedState.WorkPlans = FinestSteelCalculator.Core.Services.WorkPlans.Load(
                    Path.Combine(App.ConfigDir, FinestSteelCalculator.Core.Services.WorkPlans.FileName), SharedState.Machines, out var workPlanError);
                if (workPlanError.Length > 0) AppLogger.Log("System", workPlanError);
                // machines.json range kontroll (sama mis impordil): vana faili tekst-arv ("100,5") või tekst-tõeväärtus laetakse
                // leebelt vaikeväärtusena, aga see ei jää vaikseks – kõik märkused logisse, vead ka teatesse.
                var machineIssues = await ConfigValidator.ValidateMachinesFileAsync(App.ConfigDir);
                foreach (var issue in machineIssues)
                    AppLogger.Log("System", $"machines.json kontroll: {issue}");
                SharedState.Technologies = (await _settingsRepo.LoadTechnologyRulesAsync())
                    .Where(t => t.Enabled)
                    .OrderByDescending(t => t.Priority)
                    .ToList();
                // Ühise serveri päringud on omaette try/catch-is: kättesaamatu server või serveris puuduv fail ei tohi
                // katkestada kogu konfiguratsiooni laadimist (kalibreering, LTT kohalik koopia, kalkulatsiooni leht).
                bool english = SharedState.Settings.Language == "en";
                var serverWarnings = new List<string>();
                if (_settingsRepo.ClientsFileError.Length > 0)
                {
                    // Vigane kohalik clients.json ei peata konfi laadimist (ValidateKnownConfigFilesAsync jättis hoiatuse): kliente
                    // ei laeta ja SaveClientsAsync keeldub faili üle kirjutamast, kuni see on parandatud.
                    serverWarnings.Add(english ? "clients.json is invalid: customers not loaded, saving disabled until the file is fixed"
                                               : "clients.json on vigane: kliente ei laetud, salvestamine keelatud kuni fail on parandatud");
                    AppLogger.Log("System", $"clients.json on vigane: kliente ei laetud, salvestamine keelatud kuni fail on parandatud. {_settingsRepo.ClientsFileError}");
                }
                else
                {
                    try
                    {
                        SharedState.Clients = (await _settingsRepo.LoadClientsAsync()).ToList();
                    }
                    catch (Exception ex)
                    {
                        serverWarnings.Add(english ? "Customers not loaded from server" : "Kliendid serverist laadimata");
                        AppLogger.Log("System", $"Klientide laadimine serverist ebaõnnestus: {ex.Message}");
                    }
                }
                try
                {
                    bool synced = await _settingsRepo.SyncCuttingParametersAsync();
                    if (_settingsRepo.UsesSharedServer && !synced)
                        AppLogger.Log("System", "Serveris pole veel lõikeparameetreid: kasutan kohalikku cutting_parameters.json koopiat");
                }
                catch (Exception ex)
                {
                    serverWarnings.Add(english ? "LTT not refreshed from server, using the local copy" : "LTT serverist värskendamata, kasutan kohalikku koopiat");
                    AppLogger.Log("System", $"LTT lõikeparameetrite värskendamine serverist ebaõnnestus, kasutan kohalikku koopiat: {ex.Message}");
                }
                // Valikuline tabel: vigane fail ei peata konfiguratsiooni laadimist, kõik ajad jäävad kalibreerimata.
                string calibrationError = string.Empty;
                try
                {
                    SharedState.CutTimeCalibration = await _settingsRepo.LoadCutTimeCalibrationAsync();
                }
                catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
                {
                    SharedState.CutTimeCalibration = null;
                    calibrationError = ex.Message;
                }
                // Inimfaktor ja töö koguaeg (2.7.16, ConfigData\human_factor.json; puudumisel luuakse ja migreeritakse handling_*):
                // KÕIK masinad (LoadMachinesAsync), mitte SharedState.Machines (ainult aktiivsed) – peidetud masina handling_* jääks
                // muidu migreerimata. Viga ei peata laadimist: HumanFactor = null → kõik kohad käituvad nagu 2.7.15.
                try
                {
                    var (humanFactor, humanFactorWarnings) = await HumanFactorRepository.LoadAsync(App.ConfigDir, await _settingsRepo.LoadMachinesAsync());
                    SharedState.HumanFactor = humanFactor;
                    SharedState.HumanFactorWarnings = humanFactorWarnings.ToList();
                    foreach (var warning in humanFactorWarnings)
                        AppLogger.Log("System", $"Inimfaktor: {warning}");
                }
                catch (Exception ex)
                {
                    SharedState.HumanFactor = null;
                    SharedState.HumanFactorWarnings = new List<string> { $"human_factor.json laadimine ebaõnnestus: {ex.Message}" };
                    AppLogger.Log("System", $"human_factor.json laadimine ebaõnnestus, inimfaktor 2.7.15 järgi (masina handling_*): {ex.Message}");
                }
                // TruTops LTT tabel (valikuline, imporditakse Lõikeparameetrite lehelt): puudumisel jääb LTT aeg arvutamata.
                // 11 MB JSON-i lugemine ja 22 000 tüübitud rea ehitamine (~1 s) käib taustalõimes, mitte UI-lõimes.
                SharedState.CuttingParameters = await Task.Run(() => _settingsRepo.LoadCuttingParametersAsync());
                AppLogger.Log("System", SharedState.CuttingParameters is { } ltt
                    ? $"LTT lõikeparameetrid: {ltt.RowCount} rida ({ltt.SourceFile}, imporditud {ltt.ImportedAt}, sõrmejälg {ltt.Fingerprint})"
                    : _settingsRepo.LastCuttingParametersError.Length > 0
                        ? $"LTT lõikeparameetrid jäid laadimata: {_settingsRepo.LastCuttingParametersError}"
                        : "LTT lõikeparameetrid puuduvad (cutting_parameters.json importimata): LTT aega ei arvutata");
                // TruTopsi reeglistikud (valikuline trutops_rules.json, tools/trutops_rules_export.py): puudumisel varureegel 5×t/15×t.
                SharedState.TruTopsRules = await Task.Run(() => _settingsRepo.LoadTruTopsRulesAsync());
                AppLogger.Log("System", SharedState.TruTopsRules is { } trr
                    ? $"TruTopsi reeglistikud: {trr.RuleCount} reeglit, {trr.LinkCount} seost {trr.LttRules.Count} LTT reale, {trr.Machines.Count} masinat (eksporditud {trr.Source.ExportedAt}): kontuuriklass pindala järgi"
                    : _settingsRepo.LastTruTopsRulesError.Length > 0
                        ? $"TruTopsi reeglistikud jäid laadimata: {_settingsRepo.LastTruTopsRulesError}; kontuuriklass 5×t/15×t"
                        : "TruTopsi reeglistikud puuduvad (trutops_rules.json genereerimata): kontuuriklass 5×t/15×t");

                _calcPage.OnConfigLoaded();
                PopulateClientNav();
                TxtDbStatus.Text = $"Ühendatud  ({SharedState.Materials.Count} mat, {SharedState.Machines.Count} masinat, {SharedState.Technologies.Count} tehn.)"
                                   + (calibrationError.Length > 0 ? "  · lõikeaja kalibreering vigane" : "")
                                   + string.Concat(serverWarnings.Select(w => "  · " + w))
                                   + (_settingsRepo.ServerConfigError.Length > 0 ? "  · serveri seadistus vigane, kasutusel kohalik režiim (vt Seaded)" : "")
                                   + (machineIssues.Count > 0 ? $"  · machines.json: {machineIssues.Count} märkust (vt Logid)" : "");
                if (serverWarnings.Count > 0)
                {
                    StatusBrush.Apply(TxtDbStatus, StatusKind.Warn);
                    TxtStatus.Text = string.Join("; ", serverWarnings);
                }
                if (ConfigFileExchange.HasErrors(machineIssues))
                    MessageBox.Show(
                        "machines.json sisaldab vigu: väärtused, mida ei saa lugeda, on asendatud vaikeväärtustega. "
                        + "Paranda fail (Masinad leht: salvesta masin uuesti või impordi korras fail).\n\n"
                        + ConfigFileExchange.Describe(machineIssues),
                        "machines.json kontroll", MessageBoxButton.OK, MessageBoxImage.Warning);
                AppLogger.Log("System", $"Konfig laetud: {SharedState.Materials.Count} materjali, {SharedState.Machines.Count} masinat, {SharedState.Technologies.Count} tehnoloogiakirjet");
                if (_settingsRepo.ServerConfigError.Length > 0)
                    AppLogger.Log("System", $"Serveri seadistus on vigane, kasutusel on kohalik režiim: {_settingsRepo.ServerConfigError}");
                if (_settingsRepo.LastCuttingParametersSyncMessage.Length > 0)
                    AppLogger.Log("System", "LTT server: " + _settingsRepo.LastCuttingParametersSyncMessage);
                AppLogger.Log("System", SharedState.CutTimeCalibration is { } cal
                    ? $"Lõikeaja kalibreering: {cal.Entries.Count} kihti ({cal.DateFrom}…{cal.DateTo}, {cal.ProgramsUsed} BySofti programmi)"
                    : calibrationError.Length > 0
                        ? $"cut_time_calibration.json on vigane, kõik lõikeajad on kalibreerimata: {calibrationError}"
                        : "Lõikeaja kalibreering puudub: kõik lõikeajad on kalibreerimata");
            }
            catch (Exception ex)
            {
                TxtDbStatus.Text = $"Viga: {ex.Message}";
                StatusBrush.Apply(TxtDbStatus, StatusKind.Error);
                AppLogger.Log("System", $"Konfi laadimine ebaonnestus: {ex.Message}");
                MessageBox.Show(
                    $"Konfiguratsiooni laadimine ebaonnestus.\n\n{ex.Message}",
                    "Konfiguratsiooni viga",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        // -- Navigeerimine -------------------------------------------------------

        /// <summary>
        /// P2-3: Navigeerib kalkulatsiooni lehele JA sünkroniseerib UI SharedState'ist.
        /// Kutsutakse QuoteHistory "Ava kalkulatsioonis" nupu poolt.
        /// </summary>
        public void NavigateToCalcAndSync()
        {
            // Pakkumise laadimine asendab kogu töö (kinnitus küsiti QuoteHistoryPage-is enne ridade asendamist): üks partii.
            if (SharedState.HasMultipleBatches)
                AppLogger.Log("Partiid", $"Pakkumise laadimine asendas töö {SharedState.Batches.Count} partiid ühe partiiga.");
            using (_nestPage.SuppressAutoNest())
            {
                ResetBatchesToSingle();
                _nestPage.RestoreProjectNestingState(null);   // pakkumise read: vana nesting ei kehti (arvutatakse uuesti)
                _calcPage.OnProjectLoaded(); // Sünkroniseerib masin + materjal combod
            }
            StartUnnamedWork();
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
            PopulateClientNav();
        }

        /// <summary>Töö sisu asendati pakkumisega: senise projektifaili või ühise tööga see enam seotud ei ole. Ctrl+S küsib nime, muidu
        /// kirjutaks see pakkumise read eelmise projekti faili üle.</summary>
        private void StartUnnamedWork()
        {
            EndSharedJob();
            _localProjectPath = null;
            Title = CurrentBrandName;
            TxtAutoSave.Text = "";
            MarkWorkSaved();                                    // pakkumine ise on pakkumiste ajaloos alles
        }

        // ─── Klient (vasak menüüriba) ────────────────────────────────────────
        private bool _loadingClientNav;

        /// <summary>Täidab vasaku "Klient" combo SharedState.Clients-ist ja valib SelectedClientName-i,
        /// kui see nimekirjas on; muul juhul jäetakse tekst nagu viimati sisestatud (redigeeritav combo).</summary>
        private void PopulateClientNav()
        {
            _loadingClientNav = true;
            try
            {
                var sorted = SharedState.Clients.OrderBy(c => c.Name).ToList();
                CbClientNav.ItemsSource = null;
                CbClientNav.ItemsSource = sorted;
                var match = sorted.FirstOrDefault(c =>
                    string.Equals(c.Name, SharedState.SelectedClientName, StringComparison.OrdinalIgnoreCase));
                if (match != null) CbClientNav.SelectedItem = match;
                else CbClientNav.Text = SharedState.SelectedClientName;
            }
            finally { _loadingClientNav = false; }
        }

        private void CbClientNav_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (_loadingClientNav) return;
            if (CbClientNav.SelectedItem is ClientConfig c)
            {
                SharedState.SelectedClientName = c.Name;
                SharedState.RaiseSelectedClientChanged();
            }
        }

        private void CbClientNav_LostFocus(object s, RoutedEventArgs e) => _ = CommitClientNavTextAsync();

        private void CbClientNav_KeyDown(object s, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter) _ = CommitClientNavTextAsync();
        }

        private async void BtnSaveClientNav_Click(object s, RoutedEventArgs e)
        {
            if (await CommitClientNavTextAsync())
                TxtStatus.Text = $"Klient salvestatud: {SharedState.SelectedClientName}";
        }

        /// <summary>Kui kasutaja kirjutas combosse nime, mida nimekirjas veel pole, lisatakse see kohe uue
        /// kliendina ja salvestatakse clients.json-i — "vali valikust või loo uus, lisa lihtsalt nimi".</summary>
        private async Task<bool> CommitClientNavTextAsync()
        {
            if (_loadingClientNav) return false;
            string text = (CbClientNav.Text ?? string.Empty).Trim();
            if (text.Length == 0) { SharedState.SelectedClientName = string.Empty; return false; }

            var existing = SharedState.Clients.FirstOrDefault(c =>
                string.Equals(c.Name, text, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                SharedState.SelectedClientName = existing.Name;
                SharedState.RaiseSelectedClientChanged();
                return true;
            }

            var client = new ClientConfig { Name = text };
            SharedState.Clients = SharedState.Clients.Append(client).OrderBy(c => c.Name).ToList();
            SharedState.SelectedClientName = client.Name;
            bool saved = true;
            try { await _settingsRepo.SaveClientsAsync(SharedState.Clients); }
            catch (Exception ex)
            {
                saved = false;
                AppLogger.LogException("Clients", ex, "Kliendi salvestamine");
                MessageBox.Show($"Klienti ei salvestatud: {ex.Message}", "Kliendi salvestamine",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                try { SharedState.Clients = (await _settingsRepo.LoadClientsAsync()).ToList(); }
                catch { /* näita algne salvestusviga; ühendus võib olla maas */ }
            }
            PopulateClientNav();
            SharedState.RaiseSelectedClientChanged();
            return saved;
        }

        private bool _settingsMode;
        private SettingsPage? _settingsEditor;
        private Page? _productionPage;
        private Button? _productionButton;
        private string _productionTitle = "Kalkulatsioon";
        /// <summary>Aktiivse lehe eestikeelne pealkiri (tõlkimata võti): tagasi tööalale ja kasutusandmete leht ei sõltu kasutajaliidese keelest.</summary>
        private string _activeTitleKey = "Kalkulatsioon";

        public void EnterSettingsMode()
        {
            if (!_settingsMode)
            {
                _productionPage = MainFrame.Content as Page;
                _productionButton = _activeNavButton;
                _productionTitle = _activeTitleKey;   // võti, mitte kuvatud (võib-olla ingliskeelne) tekst
            }
            _settingsMode = true;
            ProductionNav.Visibility = Visibility.Collapsed;
            SettingsNav.Visibility = Visibility.Visible;
        }

        private async void MenuOpenSettings_Click(object sender, RoutedEventArgs e)
        {
            EnterSettingsMode();
            await OpenSettingsSectionAsync(0);
        }

        private async Task OpenSettingsSectionAsync(int section)
        {
            EnterSettingsMode();
            var page = _settingsEditor ??= new SettingsPage(_settingsRepo);
            await page.FlushSettingsAsync();
            page.SelectSection(section);
            SetActivePage(null, new[] { "Üldseaded", "Materjalifilter", "Lõikeaeg ja inimfaktor", "Nesting ja eksport", "Jõudlus", "Server ja failid", "Paigutused" }[section], page);
        }

        private async void SettingsSection_Click(object sender, RoutedEventArgs e)
            => await OpenSettingsSectionAsync(int.Parse((string)((Button)sender).Tag));

        private void UsersSettings_Click(object sender, RoutedEventArgs e) { EnterSettingsMode(); SetActivePage(null,"Kasutajad",new UsersPage()); }
        private void LicenseSettings_Click(object sender, RoutedEventArgs e) { EnterSettingsMode(); SetActivePage(null,"Litsents",new LicensePage()); }
        private async void Browser_Click(object sender, RoutedEventArgs e)
        {
            try {
                var config = FinestSteelCalculator.Infrastructure.Persistence.SharedServerClient.ReadConfig();
                if (config.Mode == "local") { await OpenSettingsSectionAsync(5); MessageBox.Show("Brauserivaate jaoks seadista peaarvuti server."); return; }
                if (!Uri.TryCreate(config.Url,UriKind.Absolute,out var uri) || uri.UserInfo.Length>0 || (uri.Scheme != "https" && !(uri.Scheme=="http" && uri.IsLoopback))) throw new InvalidOperationException("Serveri aadress ei sobi brauserivaatele.");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.GetLeftPart(UriPartial.Authority)+"/") { UseShellExecute=true });
            } catch(Exception ex) { MessageBox.Show(ex.Message); }
        }

        private void BackToProduction_Click(object sender, RoutedEventArgs e)
        {
            _settingsMode = false;
            SettingsNav.Visibility = Visibility.Collapsed;
            ProductionNav.Visibility = Visibility.Visible;
            SetActivePage(_productionPage == null ? BtnNesting : _productionButton, _productionTitle, _productionPage ?? _nestPage);
        }

        private void SetActivePage(Button? btn, string title, Page page)
        {
            if (btn != null && _settingsMode)
            {
                _settingsMode = false;
                SettingsNav.Visibility = Visibility.Collapsed;
                ProductionNav.Visibility = Visibility.Visible;
            }
            var navButtons = new[] { BtnKalkulatsioon, BtnNesting, BtnPakkumised, BtnDashboard };
            foreach (var b in navButtons)
            {
                b.Style = (Style)FindResource("NavButtonStyle");
                b.ClearValue(Button.BackgroundProperty);
                b.ClearValue(Button.ForegroundProperty);
            }

            if (btn != null) btn.Style = (Style)FindResource("NavButtonActiveStyle");
            foreach (var settingButton in SettingsNav.Children.OfType<Button>())
                settingButton.Style = (Style)FindResource(string.Equals(settingButton.Content as string, title, StringComparison.Ordinal)
                    ? "SettingsNavButtonActiveStyle" : "SettingsNavButtonStyle");
            _activeNavButton = btn;
            NestSidebarHost.Visibility = Visibility.Collapsed;   // 2.7.31: reeglid on tööala vahekaardil, külgmenüüs detailide nimekiri
            // Nestingu külgpaneel (lehesuurused, reeglid, käsitsi detailid) vajab kogu kõrgust: andmebaasi olek on siis olekureal ja logis.
            DbStatusPanel.Visibility = ReferenceEquals(page, _nestPage) ? Visibility.Collapsed : Visibility.Visible;
            PageTitleText.Text = UiLanguage.Translate(title, SharedState.Settings.Language);
            TxtStatus.Text = UiLanguage.Translate(title, SharedState.Settings.Language);
            _activeTitleKey = title;
            UsageTelemetry.Page(title);   // Jüri 28.10: lehe nimi (eestikeelne pealkiri, keelest sõltumatu) ja eelmisel lehel oldud aeg; nõusolekuta no-op
            if (!ReferenceEquals(MainFrame.Content, page)) MainFrame.Navigate(page);
        }

        public void RefreshLanguage()
        {
            UiLanguage.Apply(this, SharedState.Settings.Language);
            if (MainFrame.Content is Page page) UiLanguage.Apply(page, SharedState.Settings.Language);
            UpdateThemeToggleLabel();
        }

        /// <summary>27.10 disain: päises ikoon – tumedas vaates päike (vaheta heledaks), heledas kuu (vaheta tumedaks).</summary>
        private void UpdateThemeToggleLabel()
        {
            TxtThemeIcon.Text = ThemeService.IsDark ? "\uE706" : "\uE708";
        }

        private async void ThemeToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (!_themeReady) return;
            string previous = SharedState.Settings.Theme;
            try
            {
                string selected = ThemeToggle.IsChecked == true ? "dark" : "light";
                ThemeService.Apply(selected);
                RefreshTitleBarTheme();
                SharedState.Settings.Theme = selected;
                UpdateThemeToggleLabel();
                await _settingsRepo.SaveSettingsAsync(SharedState.Settings);
            }
            catch (Exception ex)
            {
                ThemeService.Apply(previous);
                RefreshTitleBarTheme();
                SharedState.Settings.Theme = previous;
                _themeReady = false;
                ThemeToggle.IsChecked = ThemeService.IsDark;
                _themeReady = true;
                UpdateThemeToggleLabel();
                AppLogger.LogException("Theme", ex, "Theme selection could not be saved");
                TxtStatus.Text = SharedState.Settings.Language == "en" ? "Could not save the display mode." : "Vaate režiimi salvestamine ebaõnnestus.";
            }
        }

        private string CurrentBrandName => string.IsNullOrWhiteSpace(SharedState.Settings.CompanyName)
            ? "Calculaator" : SharedState.Settings.CompanyName.Trim();

        /// <summary>Seaded salvestatud (Seadete leht): kalkulatsiooni read arvutatakse uute seadetega (lõikeaja allikas,
        /// marginaal, üldkulud) kohe ümber, mitte alles järgmisel masina või materjali vahetusel.</summary>
        public void OnSettingsSaved()
        {
            _calcPage.OnSettingsChanged();
            ApplyPartsListView();   // Jüri 08.11 (kiri v2): detailide nimekirja vaade (hübriid / nagu TruTops)
        }

        public void RefreshBrand()
        {
            string? project = Title.Contains(" — ", StringComparison.Ordinal)
                ? Title[(Title.IndexOf(" — ", StringComparison.Ordinal) + 3)..] : null;
            Title = project == null ? CurrentBrandName : CurrentBrandName + " — " + project;
            BrandLogo.Source = null;
            BrandLogo.Visibility = Visibility.Collapsed;
            BrandBadge.Visibility = Visibility.Collapsed;
            try
            {
                string path = SharedState.Settings.CompanyLogoPath;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    var image = new BitmapImage();
                    image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
                    image.UriSource = new Uri(Path.GetFullPath(path), UriKind.Absolute);
                    image.EndInit();
                    BrandLogo.Source = image;
                    BrandLogo.Visibility = Visibility.Visible;
                    BrandBadge.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex) { AppLogger.LogException("Brand", ex, "Company logo could not be displayed"); }
        }

        private void DrawingCleanerButton_Click(object sender, RoutedEventArgs e)
        {
            _calcPage.OpenDrawingCleaner();
        }

        // ─── DXF korrastaja (Jüri 27.10): päise nupp avab korrastaja oma aknas ─────────────────────────

        private void KorrastajaButton_Click(object sender, RoutedEventArgs e)
        {
            if (App.ReturnToHost()) return;
            string? exe = KorrastajaLauncher.Find(SharedState.Settings?.KorrastajaExePath);
            if (exe == null)
            {
                var answer = MessageBox.Show(this,
                    "DXF korrastajat (DxfSorter.App.exe) ei leitud.\n\nOtsitud: Calculaatori kaust (DxfKorrastaja\\), DXF_korrastaja repo väljund (artifacts\\Windows-…, DxfSorter.App\\bin\\…) ülemkaustades.\n\nKas valid exe-faili ise? Valik jäetakse meelde (Fail → Täpsem → DXF korrastaja asukoht).",
                    "DXF korrastaja", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) return;
                exe = AskKorrastajaPath();
                if (exe == null) return;
            }
            if (KorrastajaLauncher.Launch(exe, out string? error))
            {
                TxtStatus.Text = "DXF korrastaja avatud: " + exe;
                AppLogger.Log("Korrastaja", "Käivitati " + exe);
            }
            else
            {
                AppLogger.Log("Korrastaja", "Käivitamine ebaõnnestus: " + exe + " – " + error);
                MessageBox.Show(this, "DXF korrastajat ei saanud käivitada:\n" + exe + "\n\n" + error, "DXF korrastaja", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void MenuKorrastajaPath_Click(object sender, RoutedEventArgs e) => AskKorrastajaPath();

        /// <summary>Failivalik DxfSorter.App.exe jaoks; salvestab seadesse. null = loobuti.</summary>
        private string? AskKorrastajaPath()
        {
            var current = KorrastajaLauncher.Find(SharedState.Settings?.KorrastajaExePath);
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Vali DXF korrastaja (DxfSorter.App.exe)", Filter = "DXF korrastaja|DxfSorter.App.exe|Programmid (*.exe)|*.exe",
                InitialDirectory = current != null ? System.IO.Path.GetDirectoryName(current) : null,
            };
            if (dlg.ShowDialog(this) != true) return null;
            if (SharedState.Settings != null)
            {
                SharedState.Settings.KorrastajaExePath = dlg.FileName;
                _ = SaveSettingsQuietAsync();
            }
            TxtStatus.Text = "DXF korrastaja asukoht: " + dlg.FileName;
            return dlg.FileName;
        }

        private async Task SaveSettingsQuietAsync()
        {
            try { if (SharedState.Settings != null) await _settingsRepo.SaveSettingsAsync(SharedState.Settings); }
            catch (Exception ex) { AppLogger.LogException("Korrastaja", ex, "Seadete salvestamine ebaõnnestus"); }
        }

        private void DashboardButton_Click(object s, RoutedEventArgs e)
            => SetActivePage(BtnDashboard, "Pealeht", new DashboardPage());
        internal void OpenDashboardSection(string section)
        {
            switch (section)
            {
                case "calc": CalcButton_Click(this, new RoutedEventArgs()); break;
                case "nest": NestButton_Click(this, new RoutedEventArgs()); break;
                case "quotes": QuotesButton_Click(this, new RoutedEventArgs()); break;
            }
        }
        private void CalcButton_Click(object s, RoutedEventArgs e)
            => SetActivePage(BtnKalkulatsioon, "Kalkulatsioon", _calcPage);
        private void NestButton_Click(object s, RoutedEventArgs e)
        {
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
        }
        private void QuotesButton_Click(object s, RoutedEventArgs e)
            => SetActivePage(BtnPakkumised, "Pakkumised", _quotePage);
        private void MaterialsButton_Click(object s, RoutedEventArgs e)
            { EnterSettingsMode(); SetActivePage(null, "Materjalid", new MaterialsPage(_settingsRepo)); }
        private void MachinesButton_Click(object s, RoutedEventArgs e)
            { EnterSettingsMode(); SetActivePage(null, "Masinad", new MachinesPage(_settingsRepo)); }
        private void ClientsButton_Click(object s, RoutedEventArgs e)
            { EnterSettingsMode(); SetActivePage(null, "Kliendid", new ClientsPage(_settingsRepo)); }
        private void PricingButton_Click(object s, RoutedEventArgs e)
            { EnterSettingsMode(); SetActivePage(null, "Hinnastamine", new PricingPage(_settingsRepo)); }
        private void TechButton_Click(object s, RoutedEventArgs e)
            { EnterSettingsMode(); SetActivePage(null, "Tehnoloogiad", new TechnologyEditorPage()); }
        private void LttButton_Click(object s, RoutedEventArgs e)
            { EnterSettingsMode(); SetActivePage(null, "Lõikeparameetrid", _lttPage); }
        private void SettingsButton_Click(object s, RoutedEventArgs e)
            { EnterSettingsMode(); SetActivePage(null, "Seaded", new SettingsPage(_settingsRepo)); }
        private void LogsButton_Click(object s, RoutedEventArgs e)
            => SetActivePage(null, "Logid", new LogsPage());

        private void MenuImportCalcCad_Click(object s, RoutedEventArgs e)
            => _ = ImportFilesAsync(null);   // 2.7.31: sama tee mis lohistamise alal (failivalik → impordiaken)

        private void MenuImportNestCad_Click(object s, RoutedEventArgs e)
        {
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
            _nestPage.OpenCadImportDialog();
        }

        private void MenuGoMaterials_Click(object s, RoutedEventArgs e)
            => MaterialsButton_Click(s, e);

        private void MenuGoMachines_Click(object s, RoutedEventArgs e)
            => MachinesButton_Click(s, e);

        private void MenuGoClients_Click(object s, RoutedEventArgs e)
            => ClientsButton_Click(s, e);

        private void MenuGoPricing_Click(object s, RoutedEventArgs e)
            => PricingButton_Click(s, e);

        private void MenuGoTechnologies_Click(object s, RoutedEventArgs e)
            => TechButton_Click(s, e);

        private void MenuGoLtt_Click(object s, RoutedEventArgs e)
            => LttButton_Click(s, e);

        private void MenuGoSettings_Click(object s, RoutedEventArgs e)
            => SettingsButton_Click(s, e);

        private void MenuAbout_Click(object sender, RoutedEventArgs e)
            => new AboutWindow(SharedState.Settings.Language) { Owner = this }.ShowDialog();

        private void MenuExit_Click(object s, RoutedEventArgs e)
        {
            if (!App.ReturnToHost()) Application.Current.Shutdown();
        }

        // -- Projekti salvestamine -----------------------------------------------

        private void MenuSave_Click(object sender, RoutedEventArgs e)
        {
            if (AllBatchRowCount() == 0)
            {
                MessageBox.Show("Pole midagi salvestada.", "Tühi",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SaveProject(askName: ReferenceEquals(sender, MenuSaveAs));
        }

        /// <summary>Projekti salvestamine (Fail → Salvesta; kiri v2: ka „Projekt on salvestamata” → Salvesta). 2.7.33: juba avatud või salvestatud
        /// projekt läheb samasse faili; nime küsitakse uuel tööl, „Salvesta uue nimega” ja ühise töö kohaliku koopia korral.
        /// false = kasutaja loobus dialoogist või salvestamine ebaõnnestus (teade on näidatud).</summary>
        private bool SaveProject(bool askName)
        {
            CommitFocusedField();
            string? path = !askName && _sharedJob == null && _localProjectPath is { } known
                && string.Equals(Path.GetExtension(known), ".fsp", StringComparison.OrdinalIgnoreCase) && File.Exists(known) ? known : null;
            if (path == null)
            {
                var dlg = new SaveFileDialog
                {
                    Title = "Salvesta projekt",
                    Filter = "FinestSteel projekt (*.fsp)|*.fsp",
                    DefaultExt = ".fsp",
                    FileName = _sharedJob == null && _localProjectPath != null ? Path.GetFileNameWithoutExtension(_localProjectPath) : $"projekt_{DateTime.Now:yyyyMMdd}"
                };
                if (dlg.ShowDialog() != true) return false;
                path = dlg.FileName;
            }
            try
            {
                // Vigane külgpaneeli väli (nt vana projekti 5 mm vahe paksusel > 5 mm) ei tohi salvestamist vaikselt
                // blokeerida: projekt salvestatakse SharedState'i seniste lehe/vahe väärtustega ja kasutajat hoiatatakse.
                bool sheetSettingsSynced = _nestPage.SyncSheetSettingsForSave();
                var data = CaptureProjectFile();
                AttachBatchesForSave(data);                      // 2.7.31: kõik partiid samasse faili
                WorkRecovery.WriteAtomic(path, JsonSerializer.Serialize(data, _jsonOpts));   // katkenud kirjutamine ei riku eelmist faili
                _localProjectPath = path;
                Title = $"{CurrentBrandName} — {Path.GetFileName(path)}";
                MarkWorkSaved();
                if (_sharedJob != null) Title = SharedJobTitle(_sharedJob);   // ühine töö jääb aktiivseks, kohalik fail on koopia
                TxtAutoSave.Text = $"Salvestatud {DateTime.Now:HH:mm}";
                AppLogger.Log("Projekt", $"Salvestatud: {path}");
                if (!sheetSettingsSynced)
                {
                    TxtStatus.Text = SharedState.Settings?.Language == "en"
                        ? "Nesting sheet parameters are invalid – the project was saved with the previous values."
                        : "Nestingu lehe parameetrid on vigased – projekt salvestati seniste väärtustega.";
                    AppLogger.Log("Projekt", $"Nestingu lehe parameetrid on vigased (punasega märgitud väljad); projekt salvestati seniste väärtustega: {path}");
                    MessageBox.Show("Nestingu lehe parameetrid on vigased (punasega märgitud väljad); projekt salvestati seniste väärtustega.",
                        "Hoiatus", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Salvestamine ebaonnestus:\n{ex.Message}",
                    "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        /// <summary>Aktiivse partii (või ühe partiiga töö) valikud, read ja nesting projektifaili kujul. Kutsuja sünkroonib enne Nestingu
        /// lehe väljad (<see cref="NestPage.SyncSheetSettingsForSave"/>). 2.7.31: kasutavad salvestus ja partii vahetus.</summary>
        private ProjectFile CaptureProjectFile()
        {
            return new ProjectFile
            {
                SavedAt = DateTime.Now,
                MachineId = SharedState.SelectedMachineId,
                CutGas = SharedState.SelectedCutGas,
                SelectedMaterialGroup = SharedState.SelectedMaterialGroup,
                ClientName = SharedState.SelectedClientName,
                SelectedMaterialMark = SharedState.SelectedMaterialMark,
                SelectedMaterialFilm = SharedState.SelectedMaterialFilm,
                SelectedMaterialAnodized = SharedState.SelectedMaterialAnodized,
                SelectedMaterialTemper = SharedState.SelectedMaterialTemper,
                SelectedThicknessMm = SharedState.SelectedThicknessMm,
                SelectedMaterialKey = SharedState.SelectedMaterialKey.Length > 0 ? SharedState.SelectedMaterialKey : null,
                PrimarySheetSizeText = SharedState.PrimarySheetSizeText,
                SecondarySheetSizeText = SharedState.SecondarySheetSizeText,
                TertiarySheetSizeText = SharedState.TertiarySheetSizeText,
                AdditionalSheetSizes = new(SharedState.AdditionalSheetSizes),
                UseSecondarySheet = SharedState.UseSecondarySheet,
                UseTertiarySheet = SharedState.UseTertiarySheet,
                SheetPriorityMode = SharedState.SheetPriorityMode,
                Nesting = _nestPage.CaptureProjectNestingState(),
                FinalCheck = SharedState.FinalCheck,        // 2.7.16 lõppkontrolli kinnitus (ptk 5.4)
                CutTimeModel = FinalCheckInputBuilder.CutTimeModelOf(SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId)),
                Rows = CaptureRows(SharedState.CalcRows),
                WorkPlanName = string.IsNullOrWhiteSpace(SharedState.SelectedWorkPlanName) ? null : SharedState.SelectedWorkPlanName,
            };
        }

        internal static List<ProjectRow> CaptureRows(IEnumerable<CalcRowItem> rows)
            => rows.Select(r => new ProjectRow
            {
                Id = r.Id,
                SourceType = r.SourceType,
                SourceMeta = new(r.SourceMeta),
                TotalPrice = r.TotalPrice,
                WeightKg = r.WeightKg,
                OpsPrice = r.OpsPrice,
                Operations = r.Operations,
                Name = r.Name,
                Width = r.Width,
                Height = r.Height,
                Thickness = r.Thickness,
                Quantity = r.Quantity,
                Area = r.Area,
                Perimeter = r.Perimeter,
                PierceCount = r.PierceCount,
                MaterialKey = r.MaterialKey,
                SourceFile = r.SourceFile,
                UnitPrice = r.UnitPrice,
                CutTimeMin = r.CutTimeMin,
                Outlines = r.Outlines,
                OpenCutPaths = FinestSteelCalculator.Core.Geometry.PartPathGeometry.CopyAll(r.OpenCutPaths),
                EngravingPaths = FinestSteelCalculator.Core.Geometry.PartPathGeometry.CopyAll(r.EngravingPaths),
                AllowedAngles = r.AllowedAngles,
                AllowPartsInHoles = r.AllowPartsInHoles,
                Mirrorable = r.Mirrorable,
                TwinLine = r.TwinLineSetting,
                Contours = r.Contours,
            }).ToList();

        private void MenuOpen_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmReplaceWork(Tr("Ava projekt", "Open project"))) return;   // nesting ei arvuta; salvestamata töö → Salvesta, Jätka või Tühista
            var dlg = new OpenFileDialog
            {
                Title = "Ava projekt",
                Filter = "FinestSteel projekt (*.fsp)|*.fsp|JSON (*.json)|*.json"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                ApplyLoadedProject(File.ReadAllText(dlg.FileName));
                TxtAutoSave.Text = $"Avatud {DateTime.Now:HH:mm}";
                EndSharedJob();                                  // eelmine ühine töö: lukk vabaks
                _localProjectPath = dlg.FileName;
                MarkWorkSaved();
                Title = $"{CurrentBrandName} — {Path.GetFileName(dlg.FileName)}";
                AppLogger.Log("Projekt", $"Avatud: {dlg.FileName}");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Avamine ebaonnestus:\n{ex.Message}",
                    "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Projektifaili JSON lehtedele (faili ja serveri ühise töö avamise ühine tee). Viga visatakse kutsujale.</summary>
        private void ApplyLoadedProject(string json)
        {
            var data = JsonSerializer.Deserialize<ProjectFile>(json)
                ?? throw new Exception("Faili formaat ei sobi.");
            // 2.7.27 (L9): 2.7.17 ja vanema faili "PrimaryFirst" on tolle aja vaikeväärtus → avaneb uue vaikeväärtusega
            // (suurim leht ees); kasutaja enda valik (uuem fail, väiksem/suurim ees) jääb (NestPage.ProjectSheetPriority).
            string sheetPriority = NestPage.ApplyProjectSheetPriority(data, json);

            // 2.7.31 (partiid): failis võib olla mitu partiid; aktiivne partii on faili enda väljad (vanas failis ainus partii).
            ResetBatchesFromProject(data);
            // Värvid enne lõuendi joonistamist samas järjekorras nagu detailide nimekirjas (muidu on detail nimekirjas ja lehel eri värvi).
            NestPage.ResetPartColors();
            NestPage.AssignPartColors((data.Batches is { Count: > 0 } all ? all.SelectMany(b => (b ?? data).Rows ?? new()) : data.Rows ?? new()).Select(r => r.Name));
            SharedState.SelectedClientName = data.ClientName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(SharedState.SelectedClientName)
                && !SharedState.Clients.Any(c => string.Equals(c.Name, SharedState.SelectedClientName, StringComparison.OrdinalIgnoreCase)))
            {
                // Vana projekt viitab kliendile, keda praegu nimekirjas pole (kustutatud, või esimest korda
                // nähtud sellel arvutil) — lisame ta tagasi, et valik ei kaoks ja teda saaks combost näha.
                SharedState.Clients = SharedState.Clients
                    .Append(new ClientConfig { Name = SharedState.SelectedClientName })
                    .OrderBy(c => c.Name).ToList();
            }
            bool nested = ApplyBatchProject(data, sheetPriority, liveRows: null);
            PopulateClientNav();
            RefreshBatchList();
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
            TxtStatus.Text = nested ? "Projekt avatud – nesting taastatud." : "Projekt avatud.";
            if (SharedState.HasMultipleBatches)
                TxtStatus.Text += $" Partiisid: {SharedState.Batches.Count} (vali vasakult detailide nimekirjast).";
        }

        /// <summary>Projektifaili rida → Kalkulatsiooni rida (avamine ja failist avatud partii esmakordne näitamine).</summary>
        internal static CalcRowItem RowFromProject(ProjectRow row) => new CalcRowItem
        {
            Id = string.IsNullOrWhiteSpace(row.Id) ? Guid.NewGuid().ToString("N") : row.Id,
            SourceType = row.SourceType,
            SourceMeta = row.SourceMeta ?? new(),
            TotalPrice = row.TotalPrice > 0 ? row.TotalPrice : (row.UnitPrice + row.OpsPrice) * row.Quantity,
            WeightKg = row.WeightKg,
            OpsPrice = row.OpsPrice,
            Operations = row.Operations ?? new(),
            Name = row.Name,
            Width = row.Width,
            Height = row.Height,
            Thickness = row.Thickness,
            Quantity = row.Quantity,
            Area = row.Area,
            Perimeter = row.Perimeter,
            PierceCount = Math.Max(1, row.PierceCount),
            MaterialKey = row.MaterialKey,
            SourceFile = row.SourceFile,
            UnitPrice = row.UnitPrice,
            CutTimeMin = row.CutTimeMin,
            Outlines = row.Outlines ?? new(),
            OpenCutPaths = FinestSteelCalculator.Core.Geometry.PartPathGeometry.CopyAll(row.OpenCutPaths),
            EngravingPaths = FinestSteelCalculator.Core.Geometry.PartPathGeometry.CopyAll(row.EngravingPaths),
            AllowedAngles = row.AllowedAngles ?? string.Empty,
            AllowPartsInHoles = row.AllowPartsInHoles,
            Mirrorable = row.Mirrorable,
            TwinLineSetting = row.TwinLine,   // 2.7.29: puudub vanas failis = automaatne (neljakandiline sees)
            // Vanas failis puudub: LTT aeg tuletab kontuurid Outlines-ist (CalcPage.ContoursFor).
            Contours = row.Contours ?? new(),
        };

        /// <summary>Ühe partii (või ühe partiiga projekti) laadimine lehtedele: read, masin, gaas, materjal, paksus, lehed, lõppkontrolli
        /// kinnitus ja nesting – sama tee, mida kasutab projekti avamine (klienti see ei muuda: klient on terve töö oma).
        /// <paramref name="liveRows"/> = selle seansi read (partii vahetus; arvutatud olekud jäävad), null = read failist.
        /// Tagastab, kas partiil on nesting.</summary>
        private bool ApplyBatchProject(ProjectFile data, string sheetPriority, IReadOnlyList<CalcRowItem>? liveRows)
        {
            // 2.7.31: taastamine ei ole muudatus – automaatne nesting otsustab lõpus (taastatud nesting kehtib, nestinguta partii arvutatakse).
            using var restore = _nestPage.SuppressAutoNest();
            SharedState.CalcRows.Clear();
            foreach (var row in liveRows ?? (IReadOnlyList<CalcRowItem>)(data.Rows ?? new()).Select(RowFromProject).ToList())
                SharedState.CalcRows.Add(row);
            if (!string.IsNullOrEmpty(data.MachineId))
                SharedState.SelectedMachineId = data.MachineId;
            // Projekti gaas (vanas failis puudub = automaatne), mitte seansi oma: ümberarvutus annab samad ajad.
            SharedState.SelectedCutGas = CutTimeModel.NormalizeGas(data.CutGas);
            SharedState.SelectedMaterialGroup = data.SelectedMaterialGroup ?? string.Empty;
            SharedState.SelectedMaterialMark = data.SelectedMaterialMark ?? string.Empty;
            SharedState.SelectedMaterialAnodized = data.SelectedMaterialAnodized;
            SharedState.SelectedMaterialTemper = data.SelectedMaterialTemper ?? string.Empty;
            SharedState.SelectedMaterialFilm = data.SelectedMaterialFilm || System.Text.RegularExpressions.Regex.IsMatch(SharedState.SelectedMaterialMark, @"\b(kilega|kiletatud|kile|film|pvc)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (string.IsNullOrEmpty(SharedState.SelectedMaterialTemper))
                SharedState.SelectedMaterialTemper = FinestSteelCalculator.Core.Services.MaterialSelection.Temper(SharedState.SelectedMaterialMark);
            SharedState.SelectedMaterialAnodized |= FinestSteelCalculator.Core.Services.MaterialSelection.IsAnodized(new MaterialConfig { Mark = SharedState.SelectedMaterialMark });
            SharedState.SelectedMaterialMark = FinestSteelCalculator.Core.Services.MaterialSelection.Alloy(SharedState.SelectedMaterialMark)
                + (SharedState.SelectedMaterialFilm || SharedState.SelectedMaterialAnodized
                    || (data.SelectedMaterialMark ?? "").EndsWith(" anodeeritud", StringComparison.OrdinalIgnoreCase) ? " anodeeritud" : "");
            SharedState.SelectedThicknessMm = data.SelectedThicknessMm;
            SharedState.SelectedMaterialKey = data.SelectedMaterialKey ?? string.Empty;
            SharedState.PrimarySheetSizeText = string.IsNullOrWhiteSpace(data.PrimarySheetSizeText)
                ? SharedState.PrimarySheetSizeText : data.PrimarySheetSizeText;
            SharedState.SecondarySheetSizeText = data.SecondarySheetSizeText ?? string.Empty;
            SharedState.TertiarySheetSizeText = data.TertiarySheetSizeText ?? string.Empty;
            SharedState.AdditionalSheetSizes = data.AdditionalSheetSizes ?? new();
            SharedState.UseSecondarySheet = data.UseSecondarySheet;
            SharedState.UseTertiarySheet = data.UseTertiarySheet;
            SharedState.SheetPriorityMode = sheetPriority;
            SharedState.SelectedWorkPlanName = data.WorkPlanName ?? string.Empty;   // 2.7.31

            SharedState.PendingProject = new PendingProjectLoad(data.FinalCheck, data.CutTimeModel ?? string.Empty);   // 2.7.16: OnProjectLoaded võtab üle
            _calcPage.OnProjectLoaded();
            if (data.Nesting?.Sheets?.Count > 0)
            {
                _nestPage.RestoreProjectNestingState(data.Nesting);
                SharedState.NestOrigin = new NestOrigin(SharedState.NestSheets, data.MachineId ?? string.Empty, data.SelectedThicknessMm);   // 2.7.16 H11
                _nestPage.ReloadSheetSettings();
                return true;
            }
            _nestPage.RestoreProjectNestingState(data.Nesting);   // 2.7.33: nestimata partii vahe, ääris, nurgad ja lehed tulevad sellest partiist, mitte eelmiselt (uuel partiil null)
            _nestPage.ReloadSheetSettings();
            return false;
        }

        private void MenuNew_Click(object sender, RoutedEventArgs e)
        {
            // 2.7.31: nesting ei tohi arvutada.
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                MessageBox.Show(Tr("Uus projekt: oota, kuni nesting lõpetab arvutamise.", "New project: wait until nesting has finished."),
                    Tr("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            // Kiri v2 (Jüri 08.11): töös on detaile (mis tahes partiis) → „Projekt on salvestamata”: Salvesta (salvestusdialoog; loobudes jääb
            // praegune töö), Jätka (uus projekt salvestamata) või Tühista. Asendab Yes/No küsimuse ja mitme partii eraldi kinnituse.
            CommitFocusedField();
            if (HasUnsavedWork)
            {
                switch (UnsavedProjectDialog.Ask(this, Tr("Uus projekt", "New project")))
                {
                    case UnsavedProjectDialog.Answer.Save:
                        if (!SaveProject(askName: false)) return;
                        break;
                    case UnsavedProjectDialog.Answer.Continue:
                        break;
                    default:
                        return;
                }
            }

            using (_nestPage.SuppressAutoNest())
            {
                NestPage.ResetPartColors();                // uue töö detailid saavad värvid otsast
                SharedState.CalcRows.Clear();
                SharedState.NestSheets = Array.Empty<NestSheet>();
                SharedState.SelectedCutGas = string.Empty; // uus töö algab automaatse gaasiga
                ResetBatchesToSingle();                    // 2.7.31: uus töö = üks partii
                _nestPage.RestoreProjectNestingState(null);
                _calcPage.OnProjectLoaded();
            }
            EndSharedJob();                                // ühine töö: lukk vabaks
            _localProjectPath = null;
            Title = CurrentBrandName;
            TxtAutoSave.Text = "";
            MarkWorkSaved();
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
            PopulateClientNav();
        }
        private void UpdateStatBar()
        {
            if (TxtStatBar == null) return;
            if (!_switchingBatch) RefreshBatchList();   // 2.7.31: paksuse/masina muutus kajastub partiide nimekirjas
            int rows   = SharedState.CalcRows.Count;
            int sheets = SharedState.NestSheets.Count;
            if (rows == 0 && sheets == 0 && !SharedState.HasMultipleBatches) { TxtStatBar.Text = ""; return; }
            string parts = rows == 1 ? "1 detail" : $"{rows} detaili";
            string nest  = sheets > 0 ? $"  ·  {sheets} nestingulehte" : "";
            string batch = SharedState.HasMultipleBatches ? $"Partii {SharedState.ActiveBatchIndex + 1}/{SharedState.Batches.Count}  ·  " : "";
            TxtStatBar.Text = batch + parts + nest;
        }
    }
}
