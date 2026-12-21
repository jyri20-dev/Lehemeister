using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class MachinesPage : Page
{
    private readonly ISettingsRepository _repo;
    private List<MachineConfig> _machines = new();
    private MachineConfig? _editing;
    private bool _loadingPricingToggle;
    /// <summary>Jüri 28.10: „Aja muutus %” ja „Kordaja” seotud väljad (salvestub kordaja).</summary>
    private readonly TimeMultiplierLink _timeMultiplier;

    public MachinesPage(ISettingsRepository repo)
    {
        InitializeComponent();
        _repo = repo;
        _timeMultiplier = new TimeMultiplierLink(EditTimePercent, EditTimeMultiplier);
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>Loeb machines.json uuesti; <paramref name="selectId"/> = masin, mis jääb tabelis valituks (uus või uuendatud).</summary>
    private async Task LoadAsync(string? selectId = null)
    {
        _machines = (await _repo.LoadMachinesAsync()).ToList();
        MachinesGrid.ItemsSource = null;
        MachinesGrid.ItemsSource = _machines;
        TxtMachineCount.Text = $"{_machines.Count} masinat laetud";

        _loadingPricingToggle = true;
        ChkShowPricing.IsChecked = SharedState.Settings.ShowPricing;
        ChkShowNestCadImport.IsChecked = SharedState.Settings.ShowNestCadImport;
        _loadingPricingToggle = false;
        FillLttGroupCombo();

        var select = selectId == null ? null : _machines.FirstOrDefault(m => m.Id == selectId);
        if (select != null)
        {
            MachinesGrid.SelectedItem = select;
            MachinesGrid.ScrollIntoView(select);
        }
        else
            ClearSelection();
    }

    private void ClearSelection()
    {
        _editing = null;
        TxtNoSelection.Visibility = Visibility.Visible;
        FormPanel.Visibility      = Visibility.Collapsed;
    }

    /// <summary>Loend jõuab kalkulatsiooni: aktiivsed ja nähtavad masinad SharedState'i (kui ühtegi sellist ei ole, esimene
    /// aktiivne masin – loend ei jää tühjaks) ja kalkulatsiooni leht täidab masinavaliku uuesti. Valitud masin jääb valituks
    /// ainult siis, kui ta on loendis alles; muidu jääb valik tühjaks („Vali masin” on kalkulatsioonis kohustuslik valik,
    /// CalcPage.PopulateMachineCombo) – esimest masinat ei valita automaatselt.</summary>
    private void PublishMachines()
    {
        SharedState.Machines = MachineCatalog.ActiveMachines(_machines);
        if (!SharedState.Machines.Any(x => x.Id == SharedState.SelectedMachineId))
            SharedState.SelectedMachineId = string.Empty;
        if (!_machines.Any(m => m.Enabled && m.Visible) && SharedState.Machines.Count > 0)
            AppLogger.Log("Masinad", $"Ühtegi masinat pole korraga aktiivne ja nähtav – kalkulatsioonis on varuks '{SharedState.Machines[0].Name}'");
        SharedState.RaiseMachinesChanged();
    }

    /// <summary>Globaalne "Näita hinda kalkulatsioonis" lüliti. Ei kuulu ühegi konkreetse masina
    /// juurde — kehtib kogu kalkulatsiooni lehele ja salvestatakse kohe (nagu Üldseaded lehel).</summary>
    private async void ChkShowPricing_Changed(object s, RoutedEventArgs e)
    {
        if (_loadingPricingToggle) return;
        try
        {
            var settings = await _repo.LoadSettingsAsync();
            settings.ShowPricing = ChkShowPricing.IsChecked == true;
            await _repo.SaveSettingsAsync(settings);
            SharedState.Settings = settings;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Hinna näitamise seadistuse salvestamine ebaõnnestus:\n{ex.Message}",
                "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Globaalne "Impordi CAD" nupu näitamine Nesting lehel — vaikimisi peidetud.</summary>
    private async void ChkShowNestCadImport_Changed(object s, RoutedEventArgs e)
    {
        if (_loadingPricingToggle) return;
        try
        {
            var settings = await _repo.LoadSettingsAsync();
            settings.ShowNestCadImport = ChkShowNestCadImport.IsChecked == true;
            await _repo.SaveSettingsAsync(settings);
            SharedState.Settings = settings;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"„Impordi CAD” nähtavuse salvestamine ebaõnnestus:\n{ex.Message}",
                "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void MachinesGrid_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (MachinesGrid.SelectedItem is not MachineConfig m) return;
        _editing = m;

        // Name badge
        TxtDetailName.Text   = m.Name;
        TxtDetailVendor.Text = string.IsNullOrWhiteSpace(m.VendorFamily)
            ? m.Vendor : $"{m.Vendor}  ·  {m.VendorFamily}";

        // Fill edit fields
        EditName.Text    = m.Name;
        EditVendor.Text  = m.Vendor;
        EditMonitorCode.Text = m.MonitorCode;
        TxtMonitorCodeHint.Text = $"Tühi = nimest: {MachineConfig.DefaultMonitorCode(m.Name)}";
        InputFeedback.Clear(EditMonitorCode);
        EditRate.Text    = m.HourlyRate.ToString("0.00", CultureInfo.InvariantCulture);
        EditPower.Text   = m.PowerKw.ToString("0.#", CultureInfo.InvariantCulture);
        EditPierce.Text  = m.PierceTimeSec.ToString("0.###", CultureInfo.InvariantCulture);
        EditSetup.Text   = m.SetupTimeMin.ToString("0.#", CultureInfo.InvariantCulture);
        EditBedW.Text    = m.BedWidthMm.ToString("0", CultureInfo.InvariantCulture);
        EditBedH.Text    = m.BedHeightMm.ToString("0", CultureInfo.InvariantCulture);
        EditRapid.Text   = m.RapidSpeedMmMin.ToString("0", CultureInfo.InvariantCulture);
        _timeMultiplier.Show(m.TimeMultiplier);
        EditTimeCorrectMin.Text = EditTimeCalcMin.Text = string.Empty;
        TxtTimeCalcStatus.Text = string.Empty;
        EditEnabled.IsChecked = m.Enabled;
        EditTwinLine.IsChecked = m.TwinLine;
        // TruTopsi masin (Masinagruppid.xlsx) ja märkus
        EditTruTopsMachine.Text = m.TruTopsMachine;
        EditTruTopsLaser.Text   = m.TruTopsLaser;
        EditTruTopsId.Text      = m.TruTopsMachineId > 0 ? m.TruTopsMachineId.ToString(CultureInfo.InvariantCulture) : "";
        EditNotes.Text          = m.Notes;
        foreach (var box in new[] { EditRate, EditPower, EditPierce, EditSetup, EditBedW, EditBedH, EditRapid, EditTimeMultiplier, EditTimePercent, EditTimeCorrectMin, EditTimeCalcMin, EditTruTopsId, EditName })
            InputFeedback.Clear(box);
        ShowLttFields(m);
        ShowTruTopsCalculateFields(m);
        ShowHumanFactorFields(m);

        TxtSaveStatus.Text = "";
        TxtNoSelection.Visibility = Visibility.Collapsed;
        FormPanel.Visibility      = Visibility.Visible;
    }

    private async void BtnSaveMachine_Click(object s, RoutedEventArgs e)
    {
        if (_editing == null) return;

        // Kõik arvud kontrollitakse enne salvestamist; vigane väli jääb punaseks ja midagi ei salvestata.
        // Varem jäeti vigane väärtus vaikselt vahele ja ikkagi näidati „Salvestatud”. 0 = vaikeväärtus.
        bool D(TextBox box, string label, string unit, out double d)
            => InputFeedback.Number(box, out d, $"{label} peab olema arv ≥ 0 {unit} (nt 0,5 või 0.5).", v => v >= 0, unit);

        bool ok = D(EditRate,   "Tunnihind",     "€/h",    out var rate)
                & D(EditPower,  "Võimsus",       "kW",     out var pw)
                & D(EditPierce, "Torke aeg",     "s",      out var pt)
                & D(EditSetup,  "Seadistusaeg",  "min",    out var st)
                & D(EditBedW,   "Laua laius",    "mm",     out var bw)
                & D(EditBedH,   "Laua kõrgus",   "mm",     out var bh)
                & D(EditRapid,  "Kiirliikumine", "mm/min", out var rs);
        // Jüri 28.10: aja kordaja 0,2…5,0 (= −80 … +400 %; 1,00 = muutmata) kõigile selle masina lõikeaegadele.
        ok &= _timeMultiplier.TryRead(out var timeMultiplier);
        // Nimi ei tohi olla tühi ega sama mõne teise masina nimega (tõstutundetult): nimest tuleb Monitori vaikekood.
        string name = EditName.Text.Trim();
        var others = _machines.Where(m => !ReferenceEquals(m, _editing)).ToList();
        string? nameError = MachineCatalog.NameError(name, others);
        ok &= InputFeedback.Show(EditName, nameError == null, nameError ?? "");
        // Monitori kood loetakse tekstina täpselt (pistik võrdleb seda), seega tühikud sees ei kõlba; kood (antud või nimest)
        // peab olema masinate vahel kordumatu, muidu on Monitori eksport mitmeti mõistetav.
        string monitorCode = EditMonitorCode.Text.Trim();
        string? codeError = monitorCode.Any(char.IsWhiteSpace)
            ? "Monitori operatsioonikood ei tohi sisaldada tühikuid (nt STAR12)."
            : MachineCatalog.MonitorCodeError(name, monitorCode, others);
        ok &= InputFeedback.Show(EditMonitorCode, codeError == null, codeError ?? "");
        // TruTopsi masina id: täisarv või tühi (0 = teadmata).
        string truTopsIdText = EditTruTopsId.Text.Trim();
        int truTopsId = 0;
        bool okTruTopsId = truTopsIdText.Length == 0 || (NumberInput.TryParseInt(truTopsIdText, out truTopsId) && truTopsId >= 0);
        ok &= InputFeedback.Show(EditTruTopsId, okTruTopsId, "TruTopsi masina id peab olema täisarv (nt 10053) või tühi.");
        if (!ok)
        {
            TxtSaveStatus.Text = "Paranda punasega märgitud väljad – midagi ei salvestatud.";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Error);
            return;
        }
        // LTT väljad: sama reegel, vigane väli jääb punaseks ja midagi ei salvestata.
        if (!TryReadLttFields(out var lttGroup, out var lttPower, out var lttGas, out var lttLens, out var lttAccel, out var lttOverhead))
        {
            TxtSaveStatus.Text = "Paranda punasega märgitud LTT väljad – midagi ei salvestatud.";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Error);
            return;
        }
        // TruTops Calculate väljad (aktiivsusfaktor 0…100 %, LTT aja korrektsioon > 0 %): sama reegel.
        if (!TryReadTruTopsCalculateFields(out var activityPct, out var timeCorrectionPct))
        {
            TxtSaveStatus.Text = "Paranda punasega märgitud TruTops Calculate väljad – midagi ei salvestatud.";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Error);
            return;
        }
        // Inimfaktori väljad (käsitsemisajad ≥ 0): sama reegel.
        if (!TryReadHumanFactorFields(out var hfLoad, out var hfUnload, out var hfClean, out var hfPallet, out var hfPerPartS))
        {
            TxtSaveStatus.Text = "Paranda punasega märgitud inimfaktori väljad – midagi ei salvestatud.";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Error);
            return;
        }

        var proposed = new MachineConfig { Id = _editing.Id, Name = name, MonitorCode = monitorCode, BedWidthMm = bw, BedHeightMm = bh };
        if (FinestSteelCalculator.Core.Services.MachineSheetPolicy.IsFiber(proposed)
            && (Math.Max(bw, bh) > 3000 || Math.Min(bw, bh) > 1500))
        {
            TxtSaveStatus.Text = "Fiibri maksimaalne laud on 3000 × 1500 mm. Suuremat tööala ei salvestatud.";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Error);
            return;
        }
        if (proposed.Id.Equals("gaas", StringComparison.OrdinalIgnoreCase)) { bw = 6000; bh = 2500; }
        _editing.Name    = name;
        _editing.Vendor  = EditVendor.Text.Trim();
        _editing.MonitorCode = monitorCode;
        _editing.Enabled = EditEnabled.IsChecked == true;
        _editing.TwinLine = EditTwinLine.IsChecked == true;

        _editing.HourlyRate      = rate;
        _editing.PowerKw          = pw;
        _editing.PierceTimeSec    = pt;
        _editing.SetupTimeMin     = st;
        _editing.BedWidthMm       = bw;
        _editing.BedHeightMm      = bh;
        _editing.RapidSpeedMmMin  = rs;
        _editing.TimeMultiplier   = timeMultiplier;
        _editing.LttGroup         = lttGroup;
        _editing.LttPowerW        = lttPower;
        _editing.LttGas           = lttGas;
        _editing.LttLensInch      = lttLens;
        _editing.LttCornerAccelMs2 = lttAccel;
        _editing.LttContourOverheadS = lttOverhead;
        _editing.LttEnabled       = EditLttEnabled.IsChecked == true;
        _editing.TruTopsMachine   = EditTruTopsMachine.Text.Trim();
        _editing.TruTopsLaser     = EditTruTopsLaser.Text.Trim();
        _editing.TruTopsMachineId = truTopsId;
        _editing.Notes            = EditNotes.Text.Trim();
        _editing.ActivityFactorPct    = activityPct;
        _editing.LttTimeCorrectionPct = timeCorrectionPct;
        // 2.7.16: kui human_factor.json on laetud, on inimfaktori plokk ainult lugemiseks (muudetakse Seaded → Lõikeaeg ja
        // inimfaktor, mis kirjutab legacy-väärtused mõlemasse faili); handling_* jääb siis failis olevaks.
        if (!HumanFactorReadOnly)
        {
            _editing.HandlingSheetLoadMin    = hfLoad;
            _editing.HandlingSheetUnloadMin  = hfUnload;
            _editing.HandlingTableCleanMin   = hfClean;
            _editing.HandlingPalletChangeMin = hfPallet;
            _editing.HandlingPerPartS        = hfPerPartS;
        }

        // Update name badge
        TxtDetailName.Text = _editing.Name;
        TxtMonitorCodeHint.Text = $"Tühi = nimest: {MachineConfig.DefaultMonitorCode(_editing.Name)}";

        try
        {
            // Salvestus hoiab võtmed, mida see leht ei muuda (type, parameter_profile, …) – SettingsRepository.SaveMachinesAsync.
            await _repo.SaveMachinesAsync(_machines);
            PublishMachines();
            TxtSaveStatus.Text = $"✓  Salvestatud {DateTime.Now:HH:mm:ss}";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Ok);
            MachinesGrid.Items.Refresh();
            AppLogger.Log("Masinad", $"Masin '{_editing.Name}' salvestatud");
        }
        catch (Exception ex)
        {
            TxtSaveStatus.Text = $"Viga: {ex.Message}";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Error);
        }
    }

    /// <summary>Jüri 28.10: kalkulaator – kordaja = õige aeg / Calculaatori aeg → protsendi ja kordaja väli (salvestub nupuga „Salvesta”).</summary>
    private void BtnCalcTimeMultiplier_Click(object s, RoutedEventArgs e)
        => TxtTimeCalcStatus.Text = _timeMultiplier.Calculate(EditTimeCorrectMin, EditTimeCalcMin, SharedState.Settings?.Language == "en");

    private void BtnOpenJson_Click(object s, RoutedEventArgs e)
    {
        try
        {
            string path = Path.Combine(App.ConfigDir, "machines.json");
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            else
                MessageBox.Show($"Faili ei leitud:\n{path}", "Viga",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnRefresh_Click(object s, RoutedEventArgs e)
    {
        TxtMachineCount.Text = "Laen...";
        ClearSelection();
        await LoadAsync();
    }

    // ── Lisa / eemalda masin ─────────────────────────────────────────────────

    private async void BtnAddMachine_Click(object s, RoutedEventArgs e)
    {
        var dlg = new NewMachineDialog(_machines, _editing ?? _machines.FirstOrDefault()) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true || dlg.Result == null) return;
        var m = dlg.Result;
        _machines.Add(m);
        try
        {
            await _repo.SaveMachinesAsync(_machines);
            // 2.7.16: malli lõikeaja järjekord (settings.json) ja inimfaktori masinaplokk (human_factor.json) uue id alla – muidu saaks
            // Bystronicu mallist tehtud masin võtmeta järjekorra ltt → calibration → rules (LTT esimesena).
            string copied = string.Empty;
            if (dlg.TemplateMachine is { } template)
            {
                try
                {
                    var (text, legacy) = await CopyMachineTimeConfigAsync(_repo, App.ConfigDir, template.Id, m.Id);
                    copied = text;
                    if (legacy != null)
                    {
                        // Legacy-plokk kopeeriti: fassaad (handling_*) peab olema sama, mis human_factor.json-is.
                        m.HandlingSheetLoadMin = legacy.SheetLoadMin;
                        m.HandlingSheetUnloadMin = legacy.SheetUnloadMin;
                        m.HandlingTableCleanMin = legacy.TableCleanMin;
                        m.HandlingPalletChangeMin = legacy.PalletChangeMin;
                        m.HandlingPerPartS = legacy.PerPartS;
                        await _repo.SaveMachinesAsync(_machines);
                    }
                }
                catch (Exception ex) { AppLogger.LogException("Masinad", ex, $"Malli '{template.Id}' lõikeaja seadete kopeerimine masinale '{m.Id}'"); }
            }
            PublishMachines();
            AppLogger.Log("Masinad", $"Masin '{m.Name}' (id {m.Id}) lisatud" + (dlg.TemplateMachine != null ? $", mall '{dlg.TemplateMachine.Name}'" : "")
                                     + (copied.Length > 0 ? "; " + copied : ""));
            await LoadAsync(m.Id);
        }
        catch (Exception ex)
        {
            _machines.Remove(m);
            MessageBox.Show($"Masina lisamine ebaõnnestus:\n{ex.Message}", "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnRemoveMachine_Click(object s, RoutedEventArgs e)
    {
        var m = _editing;
        string? error = MachineCatalog.RemoveError(_machines, m);
        if (error != null)
        {
            MessageBox.Show(error, "Eemalda masin", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string ltt = m!.LttLabel.Length > 0 ? $", LTT {m.LttLabel}" : "";
        var confirm = MessageBox.Show(
            $"Eemaldada masin machines.json-ist?\n\n• {m.Name}  (id {m.Id}, Monitori kood {m.MonitorCodeOrDefault}{ltt}, {m.HourlyRate:0.00} €/h)\n\n"
            + "Masin kaob kalkulatsiooni valikust; vana fail jääb varukoopiaks machines.json.backup_<aeg>.",
            "Kinnita eemaldamine", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        _machines.Remove(m);
        try
        {
            await _repo.SaveMachinesAsync(_machines, backup: true);
            // 2.7.16: masina plokk human_factor.json-ist ja cut_time_source_by_machine[id] settings.json-ist kustutatakse ka.
            string removed = string.Empty;
            try { removed = await RemoveMachineTimeConfigAsync(_repo, App.ConfigDir, m.Id); }
            catch (Exception ex) { AppLogger.LogException("Masinad", ex, $"Masina '{m.Id}' lõikeaja ja inimfaktori seadete eemaldamine"); }
            // Eemaldatud valitud masina asemel jääb kalkulatsiooni valik tühjaks (kasutaja valib ise), muu valik jääb alles.
            PublishMachines();
            AppLogger.Log("Masinad", $"Masin '{m.Name}' (id {m.Id}) eemaldatud; kalkulatsioonis valitud "
                + (SharedState.SelectedMachineId.Length > 0 ? SharedState.SelectedMachineId : "(tühi – vali masin)")
                + (removed.Length > 0 ? "; " + removed : ""));
            await LoadAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Eemaldamine ebaõnnestus:\n{ex.Message}", "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
            await LoadAsync(m.Id);
        }
    }

    // ── Import / eksport ─────────────────────────────────────────────────────

    private async void BtnImportMachines_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Impordi masinad",
            Filter = "machines.json või Masinagruppid.xlsx (*.json;*.xlsx)|*.json;*.xlsx|machines.json (*.json)|*.json|Masinagruppid (*.xlsx)|*.xlsx",
        };
        if (dlg.ShowDialog() != true) return;
        if (dlg.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            await ImportMachineGroupsAsync(dlg.FileName);
        else
            await ImportMachinesJsonAsync(dlg.FileName);
    }

    /// <summary>machines.json import: kontroll (JSON, massiiv objektidest id/nimega, kordumatud id-d, vahemikud) enne
    /// asendust; viga = praegune fail jääb alles; asendus atomaarne, vana fail varukoopiaks; loend ja kalkulatsioon uuesti.</summary>
    private async Task ImportMachinesJsonAsync(string file)
    {
        string json;
        try { json = await File.ReadAllTextAsync(file); }
        catch (Exception ex)
        {
            MessageBox.Show($"Faili lugemine ebaõnnestus:\n{ex.Message}", "Masinate import", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var issues = ConfigFileExchange.Validate("machines", json);
        if (ConfigFileExchange.HasErrors(issues))
        {
            MessageBox.Show("Faili ei imporditud – praegune machines.json jääb alles.\n\n" + ConfigFileExchange.Describe(issues),
                "Masinate import: vigane fail", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var names = new List<string>();
        using (var doc = JsonDocument.Parse(json))
            foreach (var m in doc.RootElement.EnumerateArray())
                names.Add(m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : m.GetProperty("id").GetString()!);
        string warnings = issues.Count > 0 ? "\n\nHoiatused:\n" + ConfigFileExchange.Describe(issues) : "";
        var answer = MessageBox.Show(
            $"Asenda machines.json ({_machines.Count} masinat) failiga {Path.GetFileName(file)} ({names.Count} masinat: {string.Join(", ", names)})?\n"
            + "Vana fail jääb varukoopiaks machines.json.backup_<aeg>; kalkulatsiooni masinavalik uueneb kohe." + warnings,
            "Masinate import", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        string backup;
        try {
            await SharedConfiguration.SaveAsync(App.ConfigDir, "machines.json", json);
            backup = ConfigFileExchange.ReplaceFile(Path.Combine(App.ConfigDir, "machines.json"), json);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Faili asendamine ebaõnnestus – praegune machines.json jääb alles:\n{ex.Message}", "Masinate import", MessageBoxButton.OK, MessageBoxImage.Error);
            AppLogger.LogException("Masinad", ex, $"machines.json import: {file}");
            return;
        }
        await LoadAsync();
        PublishMachines();
        AppLogger.Log("Masinad", $"machines.json imporditud failist {file}: {_machines.Count} masinat; varukoopia {backup}");
        MessageBox.Show($"Imporditud {_machines.Count} masinat.\nVarukoopia: {backup}", "Masinate import", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Masinagruppid.xlsx import: uuendab olemasolevate masinate LTT seose ja TruTopsi andmed (rida sobitatakse Monitori
    /// koodi / id / nime järgi); sobitamata ja vigased read on kinnituses loetletud ja neid ei looda.</summary>
    private async Task ImportMachineGroupsAsync(string file)
    {
        List<MachineGroupsXlsx.Row> rows;
        try { rows = await Task.Run(() => MachineGroupsXlsx.Read(file)); }
        catch (Exception ex)
        {
            MessageBox.Show($"Faili lugemine ebaõnnestus:\n{ex.Message}", "Masinagruppide import", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        if (rows.Count == 0)
        {
            MessageBox.Show("Failis ei ole ühtegi rida (veerg Nimi on tühi).", "Masinagruppide import", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var plan = MachineGroupsXlsx.Match(rows, _machines);
        string summary = plan.Describe();
        if (plan.Items.Count == 0)
        {
            MessageBox.Show("Ühtegi rida ei sobitunud olemasoleva masinaga – masinaid ei looda automaatselt (lisa masin „Lisa masin” nupuga ja impordi uuesti).\n\n" + summary,
                "Masinagruppide import", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (plan.ChangedCount == 0)
        {
            MessageBox.Show("Kõik sobitunud masinad on failiga juba kooskõlas – midagi ei muudetud.\n\n" + summary,
                "Masinagruppide import", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var answer = MessageBox.Show(
            $"Uuenda {plan.ChangedCount} masina LTT seos ja TruTopsi andmed failist {Path.GetFileName(file)}?\nVana machines.json jääb varukoopiaks.\n\n{summary}",
            "Masinagruppide import", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        int changed = plan.Apply();
        try { await _repo.SaveMachinesAsync(_machines, backup: true); }
        catch (Exception ex)
        {
            MessageBox.Show($"Salvestamine ebaõnnestus:\n{ex.Message}", "Masinagruppide import", MessageBoxButton.OK, MessageBoxImage.Error);
            await LoadAsync(_editing?.Id);
            return;
        }
        PublishMachines();
        AppLogger.Log("Masinad", $"Masinagruppid imporditud failist {file}: {changed} masinat uuendatud, {plan.Unmatched.Count} sobitamata, {plan.Invalid.Count} vigast rida");
        await LoadAsync(_editing?.Id);
    }

    private async void BtnExportMachines_Click(object s, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Ekspordi machines.json",
            Filter = "JSON (*.json)|*.json",
            DefaultExt = ".json",
            FileName = $"machines_{DateTime.Now:yyyyMMdd}.json",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            // Mälus olev loend kõigi võtmetega (Raw + tüübitud väljad), kena JSON, arvud punktiga.
            await File.WriteAllTextAsync(dlg.FileName, SettingsRepository.SerializeMachines(_machines), ConfigFileExchange.Utf8NoBom);
            AppLogger.Log("Masinad", $"machines.json eksporditud: {dlg.FileName} ({_machines.Count} masinat)");
            MessageBox.Show($"Eksporditud {_machines.Count} masinat.\n{dlg.FileName}", "Valmis", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Eksport ebaõnnestus:\n{ex.Message}", "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ── TruTops Calculate: aktiivsusfaktor ja LTT aja korrektsioon ──────────

    private void ShowTruTopsCalculateFields(MachineConfig m)
    {
        EditActivityFactor.Text = m.ActivityFactorPct.ToString(CultureInfo.InvariantCulture);
        EditLttTimeCorrection.Text = m.LttTimeCorrectionPct.ToString("0.##", CultureInfo.InvariantCulture);
        InputFeedback.Clear(EditActivityFactor);
        InputFeedback.Clear(EditLttTimeCorrection);
    }

    /// <summary>Aktiivsusfaktor: täisarv 0…100 %; LTT aja korrektsioon: arv > 0 % (100 = TruTopsi aeg). Vigane väli jääb punaseks.
    /// Kontroll on <see cref="MachineTimeFields"/>-is (sama mis Seadete vahekaardil „Lõikeaeg ja inimfaktor”).</summary>
    private bool TryReadTruTopsCalculateFields(out int activityPct, out double timeCorrectionPct)
        => MachineTimeFields.TryReadTruTopsCalculate(EditActivityFactor, EditLttTimeCorrection, out activityPct, out timeCorrectionPct);

    // ── Inimfaktor: käsitsemisajad (machines.json handling_*) ────────────────

    /// <summary>2.7.16: human_factor.json on laetud → inimfaktorit muudetakse Seadete vahekaardil „Lõikeaeg ja inimfaktor”; siin on
    /// plokk ainult lugemiseks (legacy-väärtused on nähtavad).</summary>
    private static bool HumanFactorReadOnly => SharedState.HumanFactor != null;

    private void ShowHumanFactorFields(MachineConfig m)
    {
        // Laetud human_factor.json-iga näidatakse masina legacy-väärtusi (legacy-plokk või migreerimata masina handling_*);
        // kaalupõhisel masinal on need 0 (aeg tuleb kaaluklassidest).
        var values = SharedState.HumanFactor?.LegacyFor(m) ?? HumanFactorLegacy.FromMachine(m);
        EditHandlingLoad.Text    = values.SheetLoadMin.ToString("0.##", CultureInfo.InvariantCulture);
        EditHandlingUnload.Text  = values.SheetUnloadMin.ToString("0.##", CultureInfo.InvariantCulture);
        EditHandlingClean.Text   = values.TableCleanMin.ToString("0.##", CultureInfo.InvariantCulture);
        EditHandlingPallet.Text  = values.PalletChangeMin.ToString("0.##", CultureInfo.InvariantCulture);
        EditHandlingPerPart.Text = values.PerPartS.ToString("0.##", CultureInfo.InvariantCulture);
        bool readOnly = HumanFactorReadOnly;
        foreach (var box in new[] { EditHandlingLoad, EditHandlingUnload, EditHandlingClean, EditHandlingPallet, EditHandlingPerPart })
        {
            InputFeedback.Clear(box);
            box.IsReadOnly = readOnly;
        }
        HumanFactorReadOnlyPanel.Visibility = readOnly ? Visibility.Visible : Visibility.Collapsed;
        TxtHumanFactorMode.Text = SharedState.HumanFactor is { } hf
            ? Services.UiLanguage.Translate(hf.IsLegacyFor(m)
                ? "Masin arvutab 2.7.15 valemiga (legacy-režiim): allolevad ajad kehtivad."
                : "Masin arvutab kaalupõhise mudeliga (human_factor.json): allolevad 2.7.15 ajad on 0.", SharedState.Settings?.Language)
            : string.Empty;
    }

    /// <summary>Käsitsemisajad: arv ≥ 0 (lehe kohta minutites, detaili kohta sekundites; 0 = ei arvestata). Vigane väli jääb punaseks.</summary>
    private bool TryReadHumanFactorFields(out double loadMin, out double unloadMin, out double cleanMin, out double palletMin, out double perPartS)
        => MachineTimeFields.TryReadHandling(EditHandlingLoad, EditHandlingUnload, EditHandlingClean, EditHandlingPallet, EditHandlingPerPart,
            out loadMin, out unloadMin, out cleanMin, out palletMin, out perPartS);

    /// <summary>Link „Seaded → Lõikeaeg ja inimfaktor” (valitud masinaga).</summary>
    private void BtnOpenCutTimeSettings_Click(object s, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow main) main.OpenCutTimeSettings(_editing?.Id);
    }

    // ── 2.7.16: masina lõikeaja järjekord ja inimfaktori plokk masina lisamisel ja eemaldamisel ─────────────

    /// <summary>Masina eemaldamine: <c>settings.json</c> <c>cut_time_source_by_machine[id]</c> ja <c>human_factor.json</c> masina plokk
    /// kustutatakse (failis ja mälus: <see cref="SharedState.Settings"/>, <see cref="SharedState.HumanFactor"/>). Vigast
    /// human_factor.json-i ei muudeta. Tagastab logiteksti (tühi = midagi polnud eemaldada).</summary>
    internal static async Task<string> RemoveMachineTimeConfigAsync(ISettingsRepository repo, string configDir, string machineId)
    {
        var notes = new List<string>();
        string id = (machineId ?? string.Empty).Trim();
        if (id.Length == 0) return string.Empty;

        var settings = await repo.LoadSettingsAsync();
        if (FindKey(settings.CutTimeSourceByMachine, id) is { } key)
        {
            settings.CutTimeSourceByMachine.Remove(key);
            await repo.SaveSettingsAsync(settings);
            notes.Add($"settings.json cut_time_source_by_machine.{key} eemaldatud");
        }
        if (FindKey(SharedState.Settings?.CutTimeSourceByMachine, id) is { } memoryKey)
            SharedState.Settings!.CutTimeSourceByMachine.Remove(memoryKey);

        string path = HumanFactorRepository.PathIn(configDir);
        if (File.Exists(path))
        {
            string json = await File.ReadAllTextAsync(path);
            if (HumanFactorRepository.ValidateJson(json).Any(i => i.Severity == Severity.Error))
                notes.Add($"{HumanFactorRepository.FileName} on vigane – masina plokki ei eemaldatud");
            else
            {
                var cfg = HumanFactorConfig.FromJson(json);
                if (FindKey(cfg.Machines, id) is { } blockKey)
                {
                    cfg.Machines.Remove(blockKey);
                    await HumanFactorRepository.SaveAsync(configDir, cfg);
                    notes.Add($"{HumanFactorRepository.FileName} machines.{blockKey} eemaldatud");
                }
            }
        }
        if (SharedState.HumanFactor is { } loaded && FindKey(loaded.Machines, id) is { } loadedKey)
            loaded.Machines.Remove(loadedKey);
        return string.Join("; ", notes);
    }

    /// <summary>Uus masin mallist: malli <c>cut_time_source_by_machine[mall]</c> kopeeritakse uue id alla (settings.json) ja malli
    /// <c>human_factor.json</c> masinaplokk (kui on) uue id alla. Tagastab logiteksti ja legacy-väärtused, kui kopeeritud plokk on
    /// legacy-režiimis (kutsuja kirjutab need uue masina handling_* väljadele, et fassaad ja human_factor.json ei läheks lahku).</summary>
    internal static async Task<(string Text, HumanFactorLegacy? Legacy)> CopyMachineTimeConfigAsync(ISettingsRepository repo, string configDir,
        string templateId, string newId)
    {
        var notes = new List<string>();
        HumanFactorLegacy? legacy = null;
        var settings = await repo.LoadSettingsAsync();
        if (CutTimeSources.MachineList(settings, templateId) is { } order && FindKey(settings.CutTimeSourceByMachine, newId) == null)
        {
            settings.CutTimeSourceByMachine[newId] = order.ToList();
            await repo.SaveSettingsAsync(settings);
            notes.Add($"lõikeaja järjekord {string.Join(" → ", order)} mallilt {templateId}");
            if (SharedState.Settings != null)
            {
                SharedState.Settings.CutTimeSourceByMachine ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                if (FindKey(SharedState.Settings.CutTimeSourceByMachine, newId) == null)
                    SharedState.Settings.CutTimeSourceByMachine[newId] = order.ToList();
            }
        }

        string path = HumanFactorRepository.PathIn(configDir);
        if (File.Exists(path))
        {
            string json = await File.ReadAllTextAsync(path);
            if (!HumanFactorRepository.ValidateJson(json).Any(i => i.Severity == Severity.Error))
            {
                var cfg = HumanFactorConfig.FromJson(json);
                if (cfg.BlockFor(templateId) is { } block && cfg.BlockFor(newId) == null)
                {
                    var copy = block.Clone();
                    cfg.Machines[newId] = copy;
                    await HumanFactorRepository.SaveAsync(configDir, cfg);
                    if (cfg.IsLegacy(newId)) legacy = copy.Legacy ?? new HumanFactorLegacy();
                    notes.Add($"inimfaktori masinaplokk mallilt {templateId}");
                    if (SharedState.HumanFactor is { } loaded && loaded.BlockFor(newId) == null)
                        loaded.Machines[newId] = copy.Clone();
                }
            }
        }
        return (string.Join("; ", notes), legacy);
    }

    /// <summary>Sõnastiku võti id järgi: täpne, siis tõstutundetult ja tühikuteta.</summary>
    private static string? FindKey<T>(IDictionary<string, T>? map, string id)
    {
        if (map == null) return null;
        if (map.ContainsKey(id)) return id;
        return map.Keys.FirstOrDefault(k => string.Equals(k?.Trim(), id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    // ── TruTops LTT seos ─────────────────────────────────────────────────────

    private bool _fillingLtt;

    private static CuttingParameterTable? LttTable => SharedState.CuttingParameters;

    private void FillLttGroupCombo()
    {
        _fillingLtt = true;
        try
        {
            var groups = LttTable?.Rows.Where(r => !r.IsTube).Select(r => r.Group).Distinct()
                .OrderBy(g => int.TryParse(new string(g.Where(char.IsDigit).ToArray()), out var n) ? n : int.MaxValue).ThenBy(g => g, StringComparer.Ordinal)
                .ToList() ?? new List<string>();
            groups.Insert(0, "");
            EditLttGroup.ItemsSource = groups;
        }
        finally { _fillingLtt = false; }
    }

    private void ShowLttFields(MachineConfig m)
    {
        _fillingLtt = true;
        try
        {
            EditLttGroup.Text = m.LttGroup;
            FillLttPowerCombo(m.LttGroup);
            EditLttPower.Text = m.LttPowerW > 0 ? m.LttPowerW.ToString(CultureInfo.InvariantCulture) : "";
            FillLttLensCombo(m.LttGroup, m.LttPowerW);
            EditLttLens.Text = m.LttLensInch is { } l ? LttValue.Format(l) : "";
            var gasItem = EditLttGas.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, m.LttGas, StringComparison.OrdinalIgnoreCase))
                          ?? EditLttGas.Items.OfType<ComboBoxItem>().First();
            EditLttGas.SelectedItem = gasItem;
            EditLttAccel.Text = m.LttCornerAccelMs2.ToString("0.###", CultureInfo.InvariantCulture);
            EditLttOverhead.Text = m.LttContourOverheadS.ToString("0.###", CultureInfo.InvariantCulture);
            EditLttEnabled.IsChecked = m.LttEnabled;
            foreach (var c in new Control[] { EditLttGroup, EditLttPower, EditLttLens, EditLttAccel, EditLttOverhead })
                InputFeedback.Clear(c);
        }
        finally { _fillingLtt = false; }
        UpdateLttStatus();
    }

    private void FillLttPowerCombo(string group)
    {
        var powers = LttTable?.Rows.Where(r => !r.IsTube && string.Equals(r.Group, group, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.PowerW).Distinct().OrderBy(p => p).Select(p => p.ToString(CultureInfo.InvariantCulture)).ToList() ?? new List<string>();
        var keep = EditLttPower.Text;
        EditLttPower.ItemsSource = powers;
        EditLttPower.Text = keep;
    }

    private void FillLttLensCombo(string group, int powerW)
    {
        var lenses = LttTable?.Rows.Where(r => !r.IsTube && r.PowerW == powerW && string.Equals(r.Group, group, StringComparison.OrdinalIgnoreCase) && r.LensInch is > 0)
            .GroupBy(r => r.LensInch!.Value).OrderByDescending(g => g.Count()).Select(g => LttValue.Format(g.Key)).ToList() ?? new List<string>();
        lenses.Insert(0, "");
        var keep = EditLttLens.Text;
        EditLttLens.ItemsSource = lenses;
        EditLttLens.Text = keep;
    }

    private void EditLttGroup_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_fillingLtt || !IsLoaded) return;
        string group = (EditLttGroup.SelectedItem as string ?? EditLttGroup.Text).Trim().ToUpperInvariant();
        _fillingLtt = true;
        try { FillLttPowerCombo(group); }
        finally { _fillingLtt = false; }
        UpdateLttStatus();
    }

    private void EditLttPower_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_fillingLtt || !IsLoaded) return;
        string group = (EditLttGroup.SelectedItem as string ?? EditLttGroup.Text).Trim().ToUpperInvariant();
        string powerText = EditLttPower.SelectedItem as string ?? EditLttPower.Text;
        _fillingLtt = true;
        try { FillLttLensCombo(group, NumberInput.TryParseInt(powerText, out var p, "W") ? p : 0); }
        finally { _fillingLtt = false; }
        UpdateLttStatus();
    }

    /// <summary>Loeb LTT väljad; vigane arv jääb punaseks (InputFeedback) ja tagastab false. Piirid ja lugemine on
    /// <see cref="MachineTimeFields"/>-is (sama mis Seadete vahekaardil „Lõikeaeg ja inimfaktor”).</summary>
    private bool TryReadLttFields(out string group, out int powerW, out string gas, out double? lensInch, out double accel, out double overhead)
    {
        gas = (EditLttGas.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        return MachineTimeFields.TryReadLtt(EditLttGroup, EditLttPower, EditLttLens, EditLttAccel, EditLttOverhead,
            out group, out powerW, out lensInch, out accel, out overhead);
    }

    /// <summary>Seose katvus: mitu rida ja millised materjalid/paksused sellel grupil ja võimsusel on.</summary>
    private void UpdateLttStatus()
    {
        string group = (EditLttGroup.Text ?? "").Trim().ToUpperInvariant();
        int power = NumberInput.TryParseInt((EditLttPower.Text ?? "").Trim(), out var p, "W") ? p : 0;
        TxtLttStatus.Text = LttCoverageText(LttTable, group, power);
    }

    internal static string LttCoverageText(CuttingParameterTable? table, string group, int powerW)
    {
        if (group.Length == 0) return "LTT seos puudub: aeg tuleb BySofti kalibreeringust või tehnoloogiareeglitest.";
        if (table == null) return "LTT tabel on importimata (Lõikeparameetrid leht) – seotud masinal jääb LTT aeg arvutamata.";
        if (powerW <= 0) return $"LTT {group}: vali võimsus.";
        var rows = LttCutTimeModel.UsableRows(table, group, powerW);
        if (rows.Count == 0) return $"LTT {group} {powerW} W: tabelis pole lehe ridu (kontrolli gruppi ja võimsust).";
        var byMat = rows.GroupBy(r => r.Material).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} {LttValue.Format(g.Min(r => r.ThicknessMm))}–{LttValue.Format(g.Max(r => r.ThicknessMm))} mm ({string.Join("/", g.Select(r => r.Gas).Distinct().OrderBy(x => x, StringComparer.Ordinal))})");
        return $"LTT {group} {powerW} W: {rows.Count} rida · " + string.Join("; ", byMat);
    }
}
