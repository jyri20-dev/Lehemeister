using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Integrations;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>
/// Seadete vahekaart „Monitor ERP”: Monitori API ühendus (server, port, keel, ettevõte, kasutaja, parool, ForceRelogin), sertifikaadi
/// usaldamine sõrmejälje järgi ja pakkumise ridade reeglid. Seaded loeb ja kirjutab <see cref="MonitorErpSettingsStore"/>
/// (monitor.json, parool DPAPI-ga); vahekaart ei kasuta SettingsPage automaatsalvestust. Konstruktor faile ei loe (Ui.Smoke):
/// väljad täidetakse esimesel kuvamisel.
/// </summary>
public partial class MonitorErpTab : UserControl
{
    /// <summary>Vahekaardi päis SettingsPage TabControl-is ja lehe pealkiri.</summary>
    public const string TabHeader = "Monitor ERP";

    private bool _loaded;
    private bool _busy;

    public MonitorErpTab()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true && !_loaded) LoadFromStore(); };
    }

    private static string L(string et, string en) => SharedState.Settings?.Language == "en" ? en : et;

    private void SetStatus(string text, StatusKind kind)
    {
        TxtMonitorStatus.Text = text;
        StatusBrush.Apply(TxtMonitorStatus, kind);
    }

    // ── Väljad ───────────────────────────────────────────────────────────────

    /// <summary>Täidab väljad monitor.json-ist (puudumisel vaikeväärtused).</summary>
    public void LoadFromStore()
    {
        _loaded = true;
        MonitorErpSettings s;
        try { s = MonitorErpSettingsStore.Read(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or CryptographicException
                                       or FormatException or PlatformNotSupportedException)
        {
            s = new MonitorErpSettings();
            SetStatus(L("Monitori seadeid ei saanud lugeda (sisesta uuesti ja salvesta): ", "Could not read the Monitor settings (enter them again and save): ") + ex.Message,
                StatusKind.Error);
            AppLogger.LogException("Monitor", ex, "monitor.json lugemine");
        }
        ShowValues(s);
    }

    private void ShowValues(MonitorErpSettings s)
    {
        TxtMonitorHost.Text = s.Host;
        TxtMonitorPort.Text = s.Port.ToString(CultureInfo.InvariantCulture);
        TxtMonitorLanguage.Text = s.Language;
        TxtMonitorCompany.Text = s.CompanyNumber;
        TxtMonitorUser.Text = s.Username;
        PwdMonitorPassword.Password = s.Password;
        TxtMonitorFingerprint.Text = s.CertificateFingerprint.Length > 0 ? MonitorCertificatePinning.Format(s.CertificateFingerprint) : "";
        ChkMonitorForceRelogin.IsChecked = s.ForceRelogin;
        TxtMonitorUnitId.Text = s.StandardUnitId?.ToString(CultureInfo.InvariantCulture) ?? "";
        TxtMonitorQuoteType.Text = s.DefaultQuoteTypeId?.ToString(CultureInfo.InvariantCulture) ?? "";
        SelectByTag(CbMonitorUnknownPart, s.UnknownPartMode.ToString());
        SelectByTag(CbMonitorPartType, s.NewPartType.ToString(CultureInfo.InvariantCulture));
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.Ordinal));
        if (combo.SelectedItem == null) combo.SelectedIndex = 0;
    }

    /// <summary>Loeb väljad; vigane arv → null ja <paramref name="error"/>. Kehtivust (server, keel, ettevõte) kontrollib MonitorErpUrls.</summary>
    private MonitorErpSettings? ReadForm(out string error)
    {
        error = "";
        if (!int.TryParse(TxtMonitorPort.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port))
        {
            error = L("Port peab olema täisarv (vaikimisi 8001).", "The port must be a whole number (default 8001).");
            return null;
        }
        if (!TryOptionalId(TxtMonitorUnitId.Text, out long? unit))
        {
            error = L("Ühiku id peab olema positiivne täisarv või tühi.", "The unit id must be a positive whole number or empty.");
            return null;
        }
        if (!TryOptionalId(TxtMonitorQuoteType.Text, out long? quoteType))
        {
            error = L("Pakkumise tüübi id peab olema positiivne täisarv või tühi.", "The quote type id must be a positive whole number or empty.");
            return null;
        }
        string mode = (CbMonitorUnknownPart.SelectedItem as ComboBoxItem)?.Tag as string ?? nameof(MonitorUnknownPartMode.AdditionalRow);
        string type = (CbMonitorPartType.SelectedItem as ComboBoxItem)?.Tag as string ?? "1";
        return new MonitorErpSettings
        {
            Host = MonitorErpUrls.NormalizeHost(TxtMonitorHost.Text),
            Port = port,
            Language = string.IsNullOrWhiteSpace(TxtMonitorLanguage.Text) ? "en" : TxtMonitorLanguage.Text.Trim().ToLowerInvariant(),
            CompanyNumber = TxtMonitorCompany.Text.Trim(),
            Username = TxtMonitorUser.Text.Trim(),
            Password = PwdMonitorPassword.Password,
            CertificateFingerprint = MonitorCertificatePinning.Normalize(TxtMonitorFingerprint.Text),
            ForceRelogin = ChkMonitorForceRelogin.IsChecked == true,
            StandardUnitId = unit,
            DefaultQuoteTypeId = quoteType,
            UnknownPartMode = Enum.TryParse(mode, out MonitorUnknownPartMode m) ? m : MonitorUnknownPartMode.AdditionalRow,
            NewPartType = int.TryParse(type, NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) ? t : MonitorPartTypes.Manufactured,
        };
    }

    private static bool TryOptionalId(string text, out long? value)
    {
        value = null;
        string t = (text ?? "").Trim();
        if (t.Length == 0) return true;
        if (!long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out long v) || v <= 0) return false;
        value = v;
        return true;
    }

    /// <summary>Vorm ühenduseks: kõik väljad kehtivad (ka kasutaja ja parool); muidu teade olekureal ja null.</summary>
    private MonitorErpSettings? ReadForConnection()
    {
        var s = ReadForm(out string error);
        if (s == null) { SetStatus(error, StatusKind.Error); return null; }
        try { MonitorErpUrls.Validate(s); }
        catch (ArgumentException ex) { SetStatus(ex.Message, StatusKind.Error); return null; }
        return s;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        BtnMonitorTest.IsEnabled = BtnMonitorTrust.IsEnabled = BtnMonitorSave.IsEnabled = BtnMonitorUnits.IsEnabled = !busy;
    }

    // ── Nupud ────────────────────────────────────────────────────────────────

    private void BtnMonitorSave_Click(object sender, RoutedEventArgs e) => Save();

    /// <summary>Salvestab monitor.json-i; true = õnnestus.</summary>
    private bool Save()
    {
        var s = ReadForm(out string error);
        if (s == null) { SetStatus(error, StatusKind.Error); return false; }
        try
        {
            MonitorErpSettingsStore.Save(s);
            SetStatus(s.IsConfigured
                    ? L("Salvestatud. Vajuta „Testi ühendust”, et kontrollida.", "Saved. Press „Test connection” to check.")
                    : L("Salvestatud, kuid ühendus on poolik (server, ettevõte, kasutaja ja parool on vajalikud).",
                        "Saved, but the connection is incomplete (server, company, user and password are required)."),
                s.IsConfigured ? StatusKind.Ok : StatusKind.Warn);
            AppLogger.Log("Monitor", $"Seaded salvestatud: {s.Host}:{s.Port}/{s.Language}/{s.CompanyNumber}, kasutaja {s.Username}, "
                + $"sertifikaat {(s.CertificateFingerprint.Length > 0 ? "kinnitatud" : "kinnitamata")}, tundmatu artikkel {s.UnknownPartMode}");
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or CryptographicException or PlatformNotSupportedException)
        {
            SetStatus(L("Ei salvestatud: ", "Not saved: ") + ex.Message, StatusKind.Error);
            return false;
        }
    }

    private async void BtnMonitorTest_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var s = ReadForConnection();
        if (s == null) return;
        SetBusy(true);
        SetStatus(L("Ühendan Monitoriga…", "Connecting to Monitor…"), StatusKind.Info);
        try
        {
            using var client = new MonitorErpClient(s, timeout: TimeSpan.FromSeconds(30));
            var result = await client.TestAsync();
            string company = result.CompanyName is { Length: > 0 } name ? name : L("nimi teadmata", "name unknown");
            SetStatus(L($"Ühendus töötab: {company} ({s.CompanyNumber}), kasutaja {s.Username}.", $"Connection works: {company} ({s.CompanyNumber}), user {s.Username}."),
                StatusKind.Ok);
            AppLogger.Log("Monitor", $"Ühenduse test õnnestus: {s.Host}:{s.Port}/{s.CompanyNumber}, ettevõte {company}, kasutaja {s.Username}");
        }
        catch (Exception ex) when (ex is MonitorErpException or HttpRequestException or ArgumentException)
        {
            SetStatus(ex.Message, StatusKind.Error);
            AppLogger.Log("Monitor", $"Ühenduse test ebaõnnestus ({s.Host}:{s.Port}/{s.CompanyNumber}, kasutaja {s.Username}): {ex.Message}");
        }
        finally { SetBusy(false); }
    }

    private async void BtnMonitorTrust_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var s = ReadForm(out string error);
        if (s == null) { SetStatus(error, StatusKind.Error); return; }
        if (s.Host.Length == 0) { SetStatus(L("Sisesta enne serveri nimi.", "Enter the server name first."), StatusKind.Error); return; }
        SetBusy(true);
        SetStatus(L("Loen serveri sertifikaati…", "Reading the server certificate…"), StatusKind.Info);
        MonitorCertificateInfo info;
        try { info = await MonitorErpClient.FetchCertificateAsync(s.Host, s.Port); }
        catch (Exception ex) when (ex is MonitorErpException or CryptographicException or IOException)
        {
            SetStatus(ex.Message, StatusKind.Error);
            SetBusy(false);
            return;
        }
        SetBusy(false);

        var now = DateTime.UtcNow;
        string validity = $"{info.NotBefore.ToLocalTime():dd.MM.yyyy} – {info.NotAfter.ToLocalTime():dd.MM.yyyy}";
        string warning = now > info.NotAfter ? L("\n\n⚠ Sertifikaat on AEGUNUD – ühendus ei õnnestu enne, kui serveris on uus sertifikaat.",
                                                   "\n\n⚠ The certificate has EXPIRED – connecting will fail until the server has a new certificate.")
                       : now < info.NotBefore ? L("\n\n⚠ Sertifikaat ei kehti veel (kontrolli arvuti kella).", "\n\n⚠ The certificate is not valid yet (check the computer clock).")
                       : "";
        string text = L($"Server {s.Host}:{s.Port} esitas sertifikaadi:\n\nOmanik: {info.Subject}\nVäljastaja: {info.Issuer}\nKehtib: {validity}\n\nSHA-256 sõrmejälg:\n{MonitorCertificatePinning.Format(info.Fingerprint)}"
                        + "\n\nVõrdle sõrmejälge Monitori serveri sertifikaadiga (küsi IT-lt). Kas usaldad seda sertifikaati?",
                        $"Server {s.Host}:{s.Port} presented this certificate:\n\nSubject: {info.Subject}\nIssuer: {info.Issuer}\nValid: {validity}\n\nSHA-256 fingerprint:\n{MonitorCertificatePinning.Format(info.Fingerprint)}"
                        + "\n\nCompare the fingerprint with the Monitor server certificate (ask IT). Do you trust this certificate?")
                      + warning;
        var answer = MessageBox.Show(Window.GetWindow(this), text, L("Usalda sertifikaati", "Trust certificate"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            SetStatus(L("Sertifikaati ei usaldatud.", "The certificate was not trusted."), StatusKind.Warn);
            return;
        }
        TxtMonitorFingerprint.Text = MonitorCertificatePinning.Format(info.Fingerprint);
        AppLogger.Log("Monitor", $"Sertifikaat usaldatud: {s.Host}:{s.Port}, {info.Subject}, SHA-256 {info.Fingerprint}, kehtib {validity}");
        if (Save())
            SetStatus(L("Sertifikaat usaldatud ja salvestatud. Vajuta „Testi ühendust”.", "Certificate trusted and saved. Press „Test connection”."), StatusKind.Ok);
    }

    private async void BtnMonitorUnits_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var s = ReadForConnection();
        if (s == null) return;
        SetBusy(true);
        SetStatus(L("Loen Monitori ühikuid…", "Reading Monitor units…"), StatusKind.Info);
        try
        {
            using var client = new MonitorErpClient(s, timeout: TimeSpan.FromSeconds(30));
            var units = await client.ListUnitsAsync();
            SetStatus(L($"Monitoris on {units.Count} ühikut.", $"Monitor has {units.Count} units."), StatusKind.Ok);
            string list = units.Count == 0 ? L("Ühikuid ei leitud.", "No units found.")
                : string.Join("\n", units.Take(60).Select(u => $"{u.Id}  –  {u.Code}  {u.Description}".TrimEnd())) + (units.Count > 60 ? "\n…" : "");
            MessageBox.Show(Window.GetWindow(this), L("Ühiku id – kood – kirjeldus:\n\n", "Unit id – code – description:\n\n") + list,
                L("Monitori ühikud", "Monitor units"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is MonitorErpException or HttpRequestException or ArgumentException)
        {
            SetStatus(ex.Message, StatusKind.Error);
        }
        finally { SetBusy(false); }
    }
}
