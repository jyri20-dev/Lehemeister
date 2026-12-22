using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class SettingsPage : Page
{
    private string _serverPublicCertificate = "";
    private readonly ISettingsRepository _repo;
    private AppSettings? _settings;
    private bool _loading;
    private System.Windows.Threading.DispatcherTimer? _saveTimer;

    /// <summary>Masin, mis valitakse vahekaardil „Lõikeaeg ja inimfaktor” pärast laadimist (Masinad lehe link); null = eelmine/kalkulatsiooni valik.</summary>
    public string? InitialMachineId { get; set; }
    /// <summary>Avada laadimisel vahekaart „Lõikeaeg ja inimfaktor” (Masinad lehe link).</summary>
    public bool OpenCutTimeTab { get; set; }
    /// <summary>ConfigData kaust, kust vahekaart „Lõikeaeg ja inimfaktor” loeb ja kuhu kirjutab human_factor.json-i (rakenduses
    /// <see cref="App.ConfigDir"/>; Ui.Smoke ja harness annavad hoidlaga sama ajutise koopia, et migratsioon ei kirjutaks päris kausta).</summary>
    public string ConfigDir { get; set; } = App.ConfigDir;

    public SettingsPage(ISettingsRepository repo)
    {
        InitializeComponent();
        _repo = repo;
        // 2.7.16: vahekaardi „Lõikeaeg ja inimfaktor” sisu on UserControl oma nimeruumiga; senised nimed (RbCutTime*, ChkHumanFactor*,
        // TxtLttKk/Mk) registreeritakse ka lehe nimeruumis, et FindName ja Ui.Smoke leiaksid need endiselt lehelt.
        CutTimeTab.Host = this;
        CutTimeTab.SettingsFieldChanged += (_, _) => OnChanged(CutTimeTab, EventArgs.Empty);
        // 2.7.17: vahekaart „Jõudlus” (perf_* võtmed) salvestub sama automaatsalvestusega.
        PerfTab.SettingsFieldChanged += (_, _) => OnChanged(PerfTab, EventArgs.Empty);
        // Valimata vahekaardi sisu ei ole visuaalpuus, seega MainWindow.RefreshLanguage (navigeerimisel ja salvestamisel) seda ei
        // tõlgi: inglise keeles jäid hiljem avatud vahekaardi sildid eesti keelde, kuni järgmise salvestuseni. Vahekaardi avamisel
        // rakendatakse keel lehele uuesti – pärast paigutust (Loaded-prioriteet), kui uue vahekaardi sisu on puus.
        SettingsTabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, SettingsTabs)) return;      // vahekaardi sees oleva ComboBoxi valik mullitab siia
            Dispatcher.BeginInvoke(new Action(() => Services.UiLanguage.Apply(this, SharedState.Settings?.Language)),
                System.Windows.Threading.DispatcherPriority.Loaded);
        };
        foreach (var (name, element) in new (string, object)[]
                 {
                     ("RbCutTimeAuto", CutTimeTab.RbCutTimeAuto), ("RbCutTimeLtt", CutTimeTab.RbCutTimeLtt), ("RbCutTimeCalibration", CutTimeTab.RbCutTimeCalibration),
                     ("ChkHumanFactorMonitor", CutTimeTab.ChkHumanFactorMonitor), ("ChkHumanFactorPdf", CutTimeTab.ChkHumanFactorPdf),
                     ("TxtLttKk", CutTimeTab.TxtLttKk), ("TxtLttMk", CutTimeTab.TxtLttMk),
                 })
            if (FindName(name) == null) RegisterName(name, element);
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            _settings = await _repo.LoadSettingsAsync();
            ChkMaterialTemperFilter.IsChecked = _settings.ShowMaterialTemperFilter;
            TxtNestPatience.Text = _settings.NestPatienceSeconds.ToString("0.##", CultureInfo.InvariantCulture);
            TxtMinRemnant.Text = _settings.NestMinRemnantMm.ToString("0.##", CultureInfo.InvariantCulture);   // kiri v2

            CbLanguage.ItemsSource = new[]
            {
                new ComboBoxItem { Content = "Eesti", Tag = "et" },
                new ComboBoxItem { Content = "English", Tag = "en" }
            };
            CbLanguage.SelectedIndex = _settings.Language == "en" ? 1 : 0;
            // Jüri 08.11 (kiri v2) / 18.11: detailide nimekirja vaade (vaikimisi hübriid) – vahekaart „Paigutused”, kaardid eelvaatega.
            bool hybrid = PartsListViews.IsHybrid(_settings.PartsListView);
            RbPartsHybrid.IsChecked = hybrid;
            RbPartsTruTops.IsChecked = !hybrid;

            CbNestingProfile.ItemsSource = new[] { "fast", "balanced", "max_yield" };
            CbNestingProfile.SelectedItem = _settings.NestingProfile;

            TxtFontSize.Text    = _settings.UiFontSize.ToString();
            TxtMarginPct.Text   = _settings.MarginPct.ToString("0.##");
            TxtOverheadPct.Text = _settings.OverheadPct.ToString("0.##");
            TxtMinPrice.Text    = _settings.MinPartPrice.ToString("0.##");
            TxtOperatorRate.Text = _settings.OperatorHourlyRate.ToString("0.##");
            ChkActivityScalesTime.IsChecked = _settings.ActivityFactorScalesTime;
            ChkSkipFinalCheckPrompt.IsChecked = _settings.SkipFinalCheckPrompt;
            TxtMinSpacing.Text  = _settings.MinPartSpacing.ToString("0.##");
            TxtTwinLineBeam.Text = PartSpacingPolicy.NormalizeBeamMm(_settings.TwinLineBeamMm).ToString("0.###");
            TxtEdgeThin.Text    = _settings.EdgeMarginThin.ToString("0.##");
            TxtEdgeThick.Text   = _settings.EdgeMarginThick.ToString("0.##");
            TxtRapidSpeed.Text  = _settings.RapidSpeedMmMin.ToString("0");
            TxtRotStep.Text     = (_settings.RotationStepDeg > 0 ? _settings.RotationStepDeg : 45).ToString();
            TxtMonitorCompany.Text = _settings.MonitorCompanyName;
            TxtCompanyName.Text = _settings.CompanyName;
            TxtCompanyRegistry.Text = _settings.CompanyRegistryCode;
            TxtCompanyVat.Text = _settings.CompanyVatCode;
            TxtCompanyAddress.Text = _settings.CompanyAddress;
            TxtCompanyEmail.Text = _settings.CompanyEmail;
            TxtCompanyPhone.Text = _settings.CompanyPhone;
            TxtCompanyLogo.Text = string.IsNullOrEmpty(_settings.CompanyLogoPath)
                ? (_settings.Language == "en" ? "No logo selected" : "Logo valimata") : Path.GetFileName(_settings.CompanyLogoPath);

            ChkRotation.IsChecked    = _settings.AllowRotation;
            ChkTrueShape.IsChecked   = _settings.TrueShapeNesting;
            ChkHoleNesting.IsChecked = _settings.UseHoleNesting;
            // 2.7.16: lõikeaja allikas, KK/MK tegur, inimfaktori lülitid ja kõik uued väljad on vahekaardil „Lõikeaeg ja inimfaktor”.
            try
            {
                await CutTimeTab.LoadAsync(_repo, _settings, ConfigDir, InitialMachineId);
                InitialMachineId = null;
            }
            catch (Exception ex)
            {
                AppLogger.LogException("Seaded", ex, "Vahekaardi „Lõikeaeg ja inimfaktor” laadimine");
                CutTimeTab.ShowSettings(_settings);
            }
            // 2.7.17: vahekaart „Jõudlus” – väljad seadetest, arvuti andmed ja selgitavad read.
            try { PerfTab.ShowSettings(_settings); }
            catch (Exception ex) { AppLogger.LogException("Seaded", ex, "Vahekaardi „Jõudlus” täitmine"); }
            if (OpenCutTimeTab)
            {
                OpenCutTimeTab = false;
                SettingsTabs.SelectedIndex = SettingsTabs.Items.OfType<TabItem>().ToList().FindIndex(t => (t.Header as string) == Settings.CutTimeHumanFactorTab.TabHeader);
            }

            TxtConfigDir.Text = App.ConfigDir;

            try
            {
                var server = SharedServerClient.ReadConfig();
                ChkShowStartupChoice.IsChecked = server.ShowStartupChoice;
                CbDataMode.SelectedIndex = server.Mode == "host" ? 1 : server.Mode == "server" ? 2 : 0;
                if (Uri.TryCreate(server.Url, UriKind.Absolute, out var address))
                {
                    TxtServerUrl.Text = address.Host;
                    TxtServerPort.Text = address.Port.ToString();
                }
                else TxtServerUrl.Text = server.Url;
                TxtServerUser.Text = server.Username;
                PwdServerPassword.Password = server.Password;
                TxtServerFingerprint.Text = server.CertificateFingerprint;
                _serverPublicCertificate = server.PublicCertificate;
                BtnInstallServer.Visibility = server.Mode == "host" ? Visibility.Visible : Visibility.Collapsed;
                PwdServerKey.Password = server.Key;
                TxtServerStatus.Text = _repo is SettingsRepository settings && settings.UsesSharedServer
                    ? (_settings.Language == "en" ? "Currently using: shared server (customers, machines, materials and cutting data)."
                        : "Praegu kasutusel: ühine server (kliendid, masinad, materjalid ja lõikeandmed).")
                    : (_settings.Language == "en" ? "Currently using: local computer." : "Praegu kasutusel: kohalik arvuti.");
                // Vigane server.json ei sulge rakendust, vaid jätab kohaliku režiimi: näita põhjust siin, kus seda parandada saab.
                if (_repo is SettingsRepository { ServerConfigError.Length: > 0 } broken)
                {
                    TxtServerStatus.Text = (_settings.Language == "en"
                        ? "Server settings are invalid, using the local computer until fixed: "
                        : "Serveri seadistus on vigane, kuni parandamiseni on kasutusel kohalik arvuti: ") + broken.ServerConfigError;
                    StatusBrush.Apply(TxtServerStatus, StatusKind.Error);
                }
            }
            catch (Exception ex)
            {
                TxtServerStatus.Text = (_settings.Language == "en" ? "Could not read server settings: "
                    : "Serveri seadistuse lugemine ebaõnnestus: ") + ex.Message;
                StatusBrush.Apply(TxtServerStatus, StatusKind.Error);
            }

            // Üks taimer lehe eluea jooksul (import laeb väljad uuesti sama taimeriga).
            if (_saveTimer == null)
            {
                _saveTimer = new System.Windows.Threading.DispatcherTimer
                    { Interval = TimeSpan.FromSeconds(1.5) };
                _saveTimer.Tick += async (_, _) => { _saveTimer.Stop(); await SaveAsync(); };
            }
        }
        finally { _loading = false; }
    }

    public void SelectSection(int index)
    {
        SettingsTabs.SelectedIndex = Math.Clamp(index, 0, SettingsTabs.Items.Count - 1);
    }

    private void ServerMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (BtnInstallServer == null) return;
        BtnInstallServer.Visibility = CbDataMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (CbDataMode.SelectedIndex == 1 && string.IsNullOrWhiteSpace(TxtServerUrl.Text))
            TxtServerUrl.Text = Environment.MachineName;
    }

    private SharedServerClient.ServerConfig CurrentServerConfig()
    {
        var mode = CbDataMode.SelectedIndex == 1 ? "host" : CbDataMode.SelectedIndex == 2 ? "server" : "local";
        if (mode == "local") return new() { Mode = mode, ShowStartupChoice = ChkShowStartupChoice.IsChecked == true };
        if (!int.TryParse(TxtServerPort.Text, out var port) || port < 1 || port > 65535)
            throw new ArgumentException("Port peab olema arv vahemikus 1–65535.");
        var host = TxtServerUrl.Text.Trim();
        string url;
        if (host.Contains("://")) url = host;
        else
        {
            if (string.IsNullOrEmpty(host) || host.IndexOfAny(new[] { '/', '\\', ' ', '?', '#' }) >= 0)
                throw new ArgumentException("Sisesta serveri arvutinimi või IP-aadress, näiteks TOOTMINE-PC.");
            url = new UriBuilder(Uri.UriSchemeHttps, host, port).Uri.ToString();
        }
        return new() { Mode = mode, Url = url, Key = PwdServerKey.Password.Trim(),
            ShowStartupChoice = ChkShowStartupChoice.IsChecked == true,
            Username = TxtServerUser.Text.Trim(), Password = PwdServerPassword.Password,
            PublicCertificate = _serverPublicCertificate,
            CertificateFingerprint = TxtServerFingerprint.Text.Trim() };
    }

    private void BtnExportCertificate_Click(object sender, RoutedEventArgs e)
    {
        try { var config = SharedServerClient.ReadConfig();
            if (config.PublicCertificate.Length==0) throw new InvalidOperationException("Avalik sertifikaat puudub. Peaarvutis paigalda või uuenda server; tööarvutisse kopeeri peaarvutist eksporditud server.cer.");
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName="Calculaator-server.cer", Filter="Sertifikaat (*.cer)|*.cer" };
            if(dialog.ShowDialog()==true) { File.WriteAllBytes(dialog.FileName, Convert.FromBase64String(config.PublicCertificate)); TxtServerStatus.Text="Avalik sertifikaat eksporditud. Tööarvutis kontrolli SHA-256 sõrmejälge ja impordi see Windowsi usaldatud juursertifikaatide hulka. Privaatvõtit ei ekspordita."; }
        } catch(Exception ex) { TxtServerStatus.Text=ex.Message; }
    }

    private async void BtnInstallServer_Click(object sender, RoutedEventArgs e)
    {
        var setupPath = Path.Combine(Path.GetTempPath(), "Calculaator-server-" + Guid.NewGuid().ToString("N") + ".json");
        var resultPath = setupPath + ".result.json";
        BtnInstallServer.IsEnabled = false;
        try
        {
            if (CbDataMode.SelectedIndex != 1) throw new InvalidOperationException("Vali peaarvuti roll.");
            var config = CurrentServerConfig();
            if (config.Password.Length < 10 || string.IsNullOrWhiteSpace(config.Username) || config.Username.Contains(':'))
                throw new ArgumentException("Sisesta kasutajanimi ja vähemalt 10 märgiga parool.");
            var uri = new Uri(config.Url);
            if (uri.Scheme != "https") throw new ArgumentException("Peaarvuti kasutab HTTPS-ühendust.");
            var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(24);
            const int iterations = 600_000;
            var hash = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(config.Password, salt, iterations, System.Security.Cryptography.HashAlgorithmName.SHA256, 32);
            var setup = new { config.Username, Salt = Convert.ToBase64String(salt), Hash = Convert.ToBase64String(hash), Iterations = iterations,
                Host = uri.Host, Port = uri.Port, ConfigDir = App.ConfigDir };
            await File.WriteAllTextAsync(setupPath, JsonSerializer.Serialize(setup));
            var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lehemeister", "Calculaator");
            var directory = new[] { AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "Calculaator"), legacy }
                .Select(root => Path.Combine(root, "ServerTools"))
                .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "App", "Calculaator.Server.exe"))
                    && File.Exists(Path.Combine(dir, "Install-Server.ps1")));
            if (directory == null)
                throw new FileNotFoundException("Serveri paigaldamiseks ava Kalkulaatori serveripakett (EHITA_WINDOWS.cmd). Olemasolevat serverit saab Lehemeistrist edasi kasutada.");
            var script = Path.Combine(directory, "Install-Server.ps1");
            TxtServerStatus.Text = "Paigaldan serverit. Windows küsib administraatori kinnitust…";
            var launch = new System.Diagnostics.ProcessStartInfo("powershell.exe") { UseShellExecute = true, Verb = "runas" };
            launch.Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -SetupFile \"" + setupPath + "\"";
            using var process = System.Diagnostics.Process.Start(launch) ?? throw new InvalidOperationException("Paigaldust ei käivitatud.");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0 || !File.Exists(resultPath)) throw new InvalidOperationException("Serveri paigaldus ei lõpetanud edukalt. Vaata paigaldusakna veateadet.");
            using var result = JsonDocument.Parse(await File.ReadAllTextAsync(resultPath));
            config.PublicCertificate = result.RootElement.GetProperty("PublicCertificate").GetString() ?? "";
            _serverPublicCertificate = config.PublicCertificate;
            config.CertificateFingerprint = result.RootElement.GetProperty("Fingerprint").GetString() ?? "";
            TxtServerFingerprint.Text = config.CertificateFingerprint;
            SharedServerClient.SaveConfig(config);
            ApplyServerConfigToUsage();
            TxtServerStatus.Text = "Server paigaldatud: " + config.Url + "\nSertifikaadi sõrmejälg: " + config.CertificateFingerprint
                + "\nTööarvutis kasuta samu ühendusandmeid. Peaarvutis taaskäivita programm ning kontrolli ühendust.";
            StatusBrush.Apply(TxtServerStatus, StatusKind.Ok);
        }
        catch (Exception ex) { TxtServerStatus.Text = "Paigaldus ebaõnnestus: " + ex.Message; StatusBrush.Apply(TxtServerStatus, StatusKind.Error); }
        finally
        {
            BtnInstallServer.IsEnabled = true;
            try { if (File.Exists(setupPath)) File.Delete(setupPath); if (File.Exists(resultPath)) File.Delete(resultPath); } catch (IOException) { }
        }
    }

    private async void BtnRefreshShared_Click(object sender, RoutedEventArgs e)
    {
        if (_repo is not SettingsRepository { UsesSharedServer: true })
        { TxtServerStatus.Text = "Salvesta serveriühendus ja taaskäivita programm enne serverist värskendamist."; return; }
        try
        {
            await SharedConfiguration.RefreshAsync(App.ConfigDir);
            if (Window.GetWindow(this) is MainWindow main) await main.ReloadConfigAsync();
            await LoadAsync();
            TxtServerStatus.Text = "Serveri ühised andmed laaditud. Ühendusandmete muutmiseks tuleb programm taaskäivitada.";
        }
        catch (Exception ex) { TxtServerStatus.Text = "Värskendus ebaõnnestus: " + ex.Message; StatusBrush.Apply(TxtServerStatus, StatusKind.Error); }
    }

    private async void BtnTestServer_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        TxtServerStatus.Text = "Kontrollin ühendust…";
        StatusBrush.Apply(TxtServerStatus, StatusKind.Info);
        try
        {
            TxtServerStatus.Text = await SharedServerClient.TestConnectionAsync(CurrentServerConfig());
            StatusBrush.Apply(TxtServerStatus, StatusKind.Ok);
        }
        catch (Exception ex)
        {
            TxtServerStatus.Text = "Ühendus ebaõnnestus: " + ex.Message;
            StatusBrush.Apply(TxtServerStatus, StatusKind.Error);
        }
    }

    /// <summary>Jüri 28.10: uus serveri seadistus kehtib kasutusandmetele kohe (ühendus, nõusoleku küsimus) – ilma taaskäivituseta.</summary>
    private static void ApplyServerConfigToUsage()
    {
        Services.UsageTelemetry.Reload();
        if (System.Windows.Application.Current?.MainWindow is { } main) UsageConsentStrip.Schedule(main);
    }

    private void BtnSaveServer_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        try
        {
            SharedServerClient.SaveConfig(CurrentServerConfig());
            ApplyServerConfigToUsage();
            TxtServerStatus.Text = "Valik salvestatud. Taaskäivita programm, et uut andmeallikat kasutada.";
            StatusBrush.Apply(TxtServerStatus, StatusKind.Ok);
        }
        catch (Exception ex)
        {
            TxtServerStatus.Text = "Seadistust ei salvestatud: " + ex.Message;
            StatusBrush.Apply(TxtServerStatus, StatusKind.Error);
        }
    }

    private void OnChanged(object sender, object e)
    {
        if (_loading || _settings == null) return;
        _saveTimer?.Stop();
        _saveTimer?.Start();
        TxtSaved.Text = CbLanguage.SelectedIndex == 1 ? "unsaved…" : "salvestamata…";
        StatusBrush.Apply(TxtSaved, StatusKind.Warn);   // Jüri 03.11: teema võti (koodis loodud oranž oli heledal taustal kahvatu)
    }

    /// <summary>Pooleli automaatsalvestus kohe ära (vahekaart „Lõikeaeg ja inimfaktor”: enne masina vahetust); midagi pooleli pole → ei tee midagi.</summary>
    internal async Task FlushSettingsAsync()
    {
        if (_saveTimer?.IsEnabled != true) return;
        _saveTimer.Stop();
        await SaveAsync();
    }

    /// <summary>Salvestab settings.json kohe (profiililüliti kirjutab järjekorra mõlemasse faili). true = salvestati.</summary>
    internal async Task<bool> SaveNowAsync()
    {
        _saveTimer?.Stop();
        return await SaveAsync();
    }

    private async Task<bool> SaveAsync()
    {
        if (_settings == null) return false;

        // Kõik arvud loetakse enne salvestamist; vigane väli jääb punaseks ja midagi ei salvestata.
        // Varem jäeti vigane väärtus vaikselt vahele ja ikkagi näidati „Salvestatud”.
        const string pct = "Protsent peab olema arv ≥ 0 (nt 12,5).";
        const string mm = "Peab olema arv ≥ 0 mm (nt 2,5).";
        bool ok = InputFeedback.Integer(TxtFontSize, out int fs, "Kirja suurus peab olema positiivne täisarv (nt 13).", n => n > 0)
                & InputFeedback.Number(TxtMarginPct, out double m, pct, v => v >= 0, "%")
                & InputFeedback.Number(TxtOverheadPct, out double o, pct, v => v >= 0, "%")
                & InputFeedback.Number(TxtMinPrice, out double p, "Miinimumhind peab olema arv ≥ 0 € (nt 5,50).", v => v >= 0, "€")
                & InputFeedback.Number(TxtOperatorRate, out double opRate, "Operaatori tunnihind peab olema arv ≥ 0 €/h (nt 25).", v => v >= 0, "€/h", "€")
                & InputFeedback.Number(TxtMinSpacing, out double s, mm, v => v >= 0, "mm")
                & InputFeedback.Number(TxtTwinLineBeam, out double twinBeam, "TwinLine kiire laius peab olema arv 0…2 mm (nt 0,125).", v => v >= 0 && v <= PartSpacingPolicy.MaxTwinLineBeamMm, "mm")
                & InputFeedback.Number(TxtEdgeThin, out double et, mm, v => v >= 0, "mm")
                & InputFeedback.Number(TxtEdgeThick, out double ek, mm, v => v >= 0, "mm")
                & InputFeedback.Number(TxtRapidSpeed, out double rs, "Kiirliikumine peab olema arv ≥ 0 mm/min (nt 30000).", v => v >= 0, "mm/min")
                & InputFeedback.Integer(TxtRotStep, out int rot, "Pööramissamm peab olema täisarv 1–360° (nt 45).", n => n >= 1 && n <= 360, "°")
                & InputFeedback.Number(TxtNestPatience, out double patience, "Automaatse aja kannatus peab olema arv 0…600 s (nt 10).", v => v >= 0 && v <= 600, "s")
                & InputFeedback.Number(TxtMinRemnant, out double minRemnant, "Jäägi miinimum laius peab olema arv 0…5000 mm (nt 300).", v => v >= 0 && v <= 5000, "mm")
                // 2.7.16: vahekaardi „Lõikeaeg ja inimfaktor” settings.json väljad (allikas, järjekord, KK/MK, kaustad, lülitid).
                & CutTimeTab.TryReadSettings(_settings)
                // 2.7.17: vahekaardi „Jõudlus” väljad (mälupiir, tuumad, prioriteet, renderdus, ümberjoonistus, logi).
                & PerfTab.TryReadSettings(_settings);
        if (!ok)
        {
            TxtSaved.Text = CbLanguage.SelectedIndex == 1
                ? "Correct the fields marked in red – changes not saved"
                : "Paranda punasega märgitud väljad – ei salvestatud";
            StatusBrush.Apply(TxtSaved, StatusKind.Error);
            return false;
        }

        try
        {
            _settings.Language = (CbLanguage.SelectedItem as ComboBoxItem)?.Tag as string ?? "et";
            _settings.PartsListView = RbPartsTruTops.IsChecked == true ? PartsListViews.TruTops : PartsListViews.Hybrid;
            _settings.ShowMaterialTemperFilter = ChkMaterialTemperFilter.IsChecked == true;
            _settings.NestingProfile = CbNestingProfile.SelectedItem as string ?? "balanced";
            _settings.AllowRotation  = ChkRotation.IsChecked    == true;
            _settings.TrueShapeNesting = ChkTrueShape.IsChecked == true;
            _settings.UseHoleNesting   = ChkHoleNesting.IsChecked == true;
            _settings.NestPatienceSeconds = patience;
            _settings.NestMinRemnantMm = minRemnant;   // kiri v2: kitsam jääk on praak

            _settings.UiFontSize = fs;
            _settings.MarginPct = m;
            _settings.OverheadPct = o;
            _settings.MinPartPrice = p;
            _settings.OperatorHourlyRate = opRate;
            _settings.ActivityFactorScalesTime = ChkActivityScalesTime.IsChecked == true;
            _settings.SkipFinalCheckPrompt = ChkSkipFinalCheckPrompt.IsChecked == true;
            _settings.MinPartSpacing = s;
            _settings.TwinLineBeamMm = twinBeam;
            _settings.EdgeMarginThin = et;
            _settings.EdgeMarginThick = ek;
            _settings.RapidSpeedMmMin = rs;
            _settings.RotationStepDeg = rot;
            _settings.MonitorCompanyName = TxtMonitorCompany.Text.Trim();
            _settings.CompanyName = TxtCompanyName.Text.Trim();
            _settings.CompanyRegistryCode = TxtCompanyRegistry.Text.Trim();
            _settings.CompanyVatCode = TxtCompanyVat.Text.Trim();
            _settings.CompanyAddress = TxtCompanyAddress.Text.Trim();
            _settings.CompanyEmail = TxtCompanyEmail.Text.Trim();
            _settings.CompanyPhone = TxtCompanyPhone.Text.Trim();

            // The header switch may have changed the theme while this page was open.
            _settings.Theme = SharedState.Settings.Theme;
            await _repo.SaveSettingsAsync(_settings);
            SharedState.Settings = _settings;
            // Lõikeaja allikas (ja marginaal/üldkulud) rakenduvad kohe: kalkulatsiooni read arvutatakse ümber.
            if (Window.GetWindow(this) is MainWindow main) { main.RefreshBrand(); main.RefreshLanguage(); main.OnSettingsSaved(); }

            TxtSaved.Text = _settings.Language == "en"
                ? $"✓  Saved {DateTime.Now:HH:mm:ss}" : $"✓  Salvestatud {DateTime.Now:HH:mm:ss}";
            StatusBrush.Apply(TxtSaved, StatusKind.Ok);
            return true;
        }
        catch (Exception ex)
        {
            TxtSaved.Text = (_settings?.Language == "en" ? "Error: " : "Viga: ") + ex.Message;
            StatusBrush.Apply(TxtSaved, StatusKind.Error);
            return false;
        }
    }

    /// <summary>Lõikeaja allika raadionuppude valik (AppSettings.CutTimeSource): ltt / calibration / auto. Nupud on vahekaardil
    /// „Lõikeaeg ja inimfaktor”.</summary>
    internal string CutTimeSourceFromUi()
        => CutTimeTab.RbCutTimeLtt.IsChecked == true ? CutTimeSources.Ltt
            : CutTimeTab.RbCutTimeCalibration.IsChecked == true ? CutTimeSources.Calibration
            : CutTimeSources.Auto;

    private void BtnChooseCompanyLogo_Click(object sender, RoutedEventArgs e)
    {
        if (_settings == null) return;
        var dialog = new OpenFileDialog
        {
            Title = "Vali firma logo",
            Filter = "Pildifailid (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 10 * 1024 * 1024)
                throw new InvalidDataException("Logo fail on suurem kui 10 MB.");
            // Decode now so a corrupt image cannot be stored as a valid logo.
            using (var stream = File.OpenRead(dialog.FileName))
            {
                var image = new BitmapImage();
                image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream; image.EndInit();
                if (image.PixelWidth < 1 || image.PixelHeight < 1)
                    throw new InvalidDataException("Logo mõõdud puuduvad.");
            }
            Directory.CreateDirectory(App.AppDataDir);
            string destination = Path.Combine(App.AppDataDir, "company_logo" + Path.GetExtension(dialog.FileName).ToLowerInvariant());
            if (!string.Equals(Path.GetFullPath(dialog.FileName), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
                File.Copy(dialog.FileName, destination, overwrite: true);
            _settings.CompanyLogoPath = destination;
            TxtCompanyLogo.Text = Path.GetFileName(destination);
            _saveTimer?.Stop();
            _saveTimer?.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Logo lisamine", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ── Import / eksport ─────────────────────────────────────────────────────

    /// <summary>settings.json import: kontroll (JSON-objekt, vahemikud) enne asendust; viga = praegune fail jääb alles;
    /// asendus atomaarne, vana fail varukoopiaks; leht ja SharedState.Settings loetakse uuesti, teised lehed saavad teate,
    /// teema, keel ja firma andmed rakenduvad kohe (nagu SaveAsync).</summary>
    private async void BtnImportSettings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Impordi settings.json", Filter = "settings.json (*.json)|*.json|Kõik failid (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        string json;
        try { json = await File.ReadAllTextAsync(dlg.FileName); }
        catch (Exception ex)
        {
            MessageBox.Show($"Faili lugemine ebaõnnestus:\n{ex.Message}", "Seadete import", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var issues = ConfigFileExchange.Validate("settings", json);
        if (ConfigFileExchange.HasErrors(issues))
        {
            MessageBox.Show("Faili ei imporditud – praegune settings.json jääb alles.\n\n" + ConfigFileExchange.Describe(issues),
                "Seadete import: vigane fail", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        int keys;
        using (var doc = JsonDocument.Parse(json)) keys = doc.RootElement.EnumerateObject().Count();
        string warnings = issues.Count > 0 ? "\n\nHoiatused:\n" + ConfigFileExchange.Describe(issues) : "";
        var answer = MessageBox.Show(
            $"Asenda settings.json failiga {Path.GetFileName(dlg.FileName)} ({keys} võtit)?\n"
            + "Vana fail jääb varukoopiaks settings.json.backup_<aeg>; kalkulatsioon loeb uued seaded kohe." + warnings,
            "Seadete import", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        _saveTimer?.Stop(); // pooleli automaatsalvestus ei tohi imporditud faili üle kirjutada
        string backup;
        try { backup = ConfigFileExchange.ReplaceFile(Path.Combine(App.ConfigDir, "settings.json"), json); }
        catch (Exception ex)
        {
            MessageBox.Show($"Faili asendamine ebaõnnestus – praegune settings.json jääb alles:\n{ex.Message}", "Seadete import", MessageBoxButton.OK, MessageBoxImage.Error);
            AppLogger.LogException("Seaded", ex, $"settings.json import: {dlg.FileName}");
            return;
        }
        await LoadAsync();
        SharedState.Settings = _settings!;
        Services.ThemeService.Apply(_settings!.Theme);
        if (Window.GetWindow(this) is MainWindow main) { main.RefreshBrand(); main.RefreshLanguage(); }
        SharedState.RaiseSettingsChanged();
        TxtSaved.Text = $"✓  Imporditud {DateTime.Now:HH:mm:ss}";
        StatusBrush.Apply(TxtSaved, StatusKind.Ok);
        AppLogger.Log("Seaded", $"settings.json imporditud failist {dlg.FileName} ({keys} võtit); varukoopia {backup}");
        MessageBox.Show($"Seaded imporditud ({keys} võtit).\nVarukoopia: {backup}", "Seadete import", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>settings.json eksport mälus olevast seadistusest kõigi võtmetega (ka tundmatud); pooleli automaatsalvestus
    /// tehakse enne ära, et fail sisaldaks viimaseid muudatusi.</summary>
    private async void BtnExportSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_settings == null) return;
        if (_saveTimer?.IsEnabled == true)
        {
            _saveTimer.Stop();
            await SaveAsync();
        }
        var dlg = new SaveFileDialog
        {
            Title = "Ekspordi settings.json",
            Filter = "JSON (*.json)|*.json",
            DefaultExt = ".json",
            FileName = $"settings_{DateTime.Now:yyyyMMdd}.json",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            await File.WriteAllTextAsync(dlg.FileName, SettingsRepository.SerializeSettings(_settings), ConfigFileExchange.Utf8NoBom);
            AppLogger.Log("Seaded", $"settings.json eksporditud: {dlg.FileName}");
            MessageBox.Show($"Eksporditud: {dlg.FileName}", "Seadete eksport", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Eksport ebaõnnestus:\n{ex.Message}", "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ── 2.7.16 seadete pakett, vana paigalduse import, varukoopiad, konfiguratsiooni uuendus (w1-config) ─────────────
    // Käsitlejad on internal ja töövoog avalik (…Async), et laine 2 vahekaart „Lõikeaeg ja inimfaktor” saaks samu kutsuda.
    // Import, taastamine ja uuendus käivad MainWindow.ConfigLifecycle kaudu (eelvaade, varukoopia, ReloadConfigAsync).

    private MainWindow? HostWindow => Window.GetWindow(this) as MainWindow ?? Application.Current?.MainWindow as MainWindow;

    internal void ConfigLifecyclePanel_Loaded(object sender, RoutedEventArgs e)
    {
        LblServerModePackageWarning.Visibility = _repo is SettingsRepository { UsesSharedServer: true } ? Visibility.Visible : Visibility.Collapsed;
        ChkPackageTechnologyTables_Changed(sender, e);
    }

    internal void ChkPackageTechnologyTables_Changed(object sender, RoutedEventArgs e)
    {
        if (LblPackageTechnologyWarning == null || ChkPackageTechnologyTables == null) return;   // InitializeComponent pooleli
        LblPackageTechnologyWarning.Visibility = ChkPackageTechnologyTables.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Ekspordi valikud linnukestest (materjalid vaikimisi sees, tehnoloogiatabelid ja kliendid väljas).</summary>
    internal SettingsPackageExportOptions PackageExportOptions() => new()
    {
        IncludeMaterials = ChkPackageMaterials.IsChecked == true,
        IncludeTechnologyTables = ChkPackageTechnologyTables.IsChecked == true,
        IncludeClients = ChkPackageClients.IsChecked == true,
        AppVersion = AboutWindow.Version,
    };

    internal async void BtnExportSettingsPackage_Click(object sender, RoutedEventArgs e) => await ExportSettingsPackageAsync();
    internal async void BtnImportSettingsPackage_Click(object sender, RoutedEventArgs e) => await ImportSettingsPackageAsync();
    internal async void BtnImportOldInstallation_Click(object sender, RoutedEventArgs e) => await ImportFromOldInstallationAsync();
    internal async void BtnRestoreBackup_Click(object sender, RoutedEventArgs e) => await RestoreFromBackupAsync();
    internal async void BtnRerunConfigUpgrade_Click(object sender, RoutedEventArgs e) => await RerunConfigUpgradeAsync();

    /// <summary>„📦 Ekspordi seadete pakett…”: pooleli automaatsalvestus tehakse enne ära, siis zip (saladusteta).</summary>
    public async Task<SettingsPackageExportResult?> ExportSettingsPackageAsync(string? zipPath = null)
    {
        if (_saveTimer?.IsEnabled == true)
        {
            _saveTimer.Stop();
            await SaveAsync();
        }
        if (zipPath == null)
        {
            var dlg = new SaveFileDialog
            {
                Title = "Ekspordi seadete pakett",
                Filter = "Seadete pakett (*.zip)|*.zip",
                DefaultExt = ".zip",
                FileName = SettingsPackage.DefaultFileName(),
            };
            if (dlg.ShowDialog() != true) return null;
            zipPath = dlg.FileName;
        }
        var options = PackageExportOptions();
        try
        {
            var result = await Task.Run(() => SettingsPackage.Export(App.ConfigDir, options, zipPath));
            AppLogger.Log("Seaded", $"Seadete pakett eksporditud: {zipPath} ({result.IncludedFiles.Count} faili; välja jäetud: {string.Join(", ", result.Manifest.Excluded)})");
            TxtConfigLifecycleStatus.Text = $"✓ {Services.UiLanguage.Translate("Eksporditud", SharedState.Settings?.Language)} {DateTime.Now:HH:mm:ss}: {Path.GetFileName(zipPath)}";
            string warnings = result.Warnings.Count > 0 ? "\n\nHoiatus:\n• " + string.Join("\n• ", result.Warnings) : string.Empty;
            MessageBox.Show($"Seadete pakett salvestatud ({result.IncludedFiles.Count} faili):\n{zipPath}\n\nSaladused (paroolid, serveri võti) jäeti välja.{warnings}",
                "Seadete pakett", MessageBoxButton.OK, result.Warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            return result;
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, $"Seadete paketi eksport: {zipPath}");
            MessageBox.Show($"Eksport ebaõnnestus:\n{ex.Message}", "Seadete pakett", MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }
    }

    /// <summary>„📦 Impordi seadete pakett…”: faili valik → eelvaade → import (MainWindow).</summary>
    public async Task<bool> ImportSettingsPackageAsync(string? zipPath = null)
    {
        if (zipPath == null)
        {
            var dlg = new OpenFileDialog { Title = "Impordi seadete pakett", Filter = "Seadete pakett (*.zip)|*.zip|Kõik failid (*.*)|*.*" };
            if (dlg.ShowDialog() != true) return false;
            zipPath = dlg.FileName;
        }
        return await ImportConfigFromAsync(zipPath);
    }

    /// <summary>„Impordi vanast paigaldusest…”: kausta valik (paigalduse juur, programm või ConfigData) → eelvaade → import →
    /// konfiguratsiooni uuendus ja profiilivalik.</summary>
    public async Task<bool> ImportFromOldInstallationAsync(string? folder = null)
    {
        folder ??= HostWindow?.PickOldInstallationFolder();
        if (folder == null) return false;
        return await ImportConfigFromAsync(folder);
    }

    private async Task<bool> ImportConfigFromAsync(string path)
    {
        if (HostWindow is not { } main) return false;
        _saveTimer?.Stop();                                        // pooleli automaatsalvestus ei tohi imporditud faili üle kirjutada
        bool imported = await main.ImportSettingsFromPathAsync(path);
        if (imported) await ReloadAfterConfigChangeAsync("Imporditud");
        return imported;
    }

    /// <summary>„Taasta varukoopiast…”.</summary>
    public async Task<bool> RestoreFromBackupAsync()
    {
        if (HostWindow is not { } main) return false;
        _saveTimer?.Stop();
        bool restored = await main.RestoreConfigBackupAsync();
        if (restored) await ReloadAfterConfigChangeAsync("Taastatud");
        return restored;
    }

    /// <summary>„Käivita konfiguratsiooni uuendus uuesti”.</summary>
    public async Task<UpgradeResult?> RerunConfigUpgradeAsync()
    {
        if (HostWindow is not { } main) return null;
        _saveTimer?.Stop();
        var result = await main.RerunConfigUpgradeAsync();
        if (result != null) await ReloadAfterConfigChangeAsync(result.Applied ? "Uuendatud" : "Kontrollitud");
        return result;
    }

    private async Task ReloadAfterConfigChangeAsync(string what)
    {
        await LoadAsync();
        TxtConfigLifecycleStatus.Text = $"✓ {Services.UiLanguage.Translate(what, SharedState.Settings?.Language)} {DateTime.Now:HH:mm:ss}";
        TxtSaved.Text = string.Empty;
    }
}
