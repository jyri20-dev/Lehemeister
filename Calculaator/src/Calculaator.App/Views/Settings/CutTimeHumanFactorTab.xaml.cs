using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>
/// Seadete vahekaart „Lõikeaeg ja inimfaktor” (2.7.16 spetsifikatsioon ptk 4.1–4.2, D6). Plokid 1–11:
/// <list type="bullet">
/// <item><b>settings.json</b> väljad (üldine allikas, masina järjekord, madal täpsus, KK/MK tegur, LST/PAR kaustad, väljundid) täidab
///   <see cref="ShowSettings"/> ja loeb <see cref="TryReadSettings"/>; muutus tõstab <see cref="SettingsFieldChanged"/> ja SettingsPage
///   salvestab automaatselt (1,5 s, kontroll enne).</item>
/// <item><b>machines.json</b> väljad (plokk 3) salvestuvad nupuga „Salvesta masin” (<see cref="SaveMachineAsync"/>): kõik masinad
///   laetakse failist, muudetud masin asendatakse id järgi, salvestus täisloendiga varukoopiaga – mitte kunagi SharedState.Machines-iga.</item>
/// <item><b>human_factor.json</b> (plokid 5–8, 10) nupuga „Salvesta inimfaktor”, <b>cut_time_calibration.json</b> ja
///   <b>bysoft_par.json</b> (plokk 4) oma nuppudega.</item>
/// <item>Lõikeaja profiil 2.7.16 / 2.7.15 (<see cref="CutTimeProfile"/>) salvestub mõlemasse faili: enne settings.json (lehe kontroll –
///   vigane väli → kumbagi faili ei muudeta, järjekord taastatakse), siis machines.json (<see cref="SaveProfileAsync"/>).</item>
/// <item>Masina järjekord (<c>cut_time_source_by_machine</c>) kirjutatakse settings.json-i ainult siis, kui kasutaja on loendit
///   muutnud (<see cref="_orderDirty"/>): võtmeta masin jääb võtmeta (koodi vaikeväärtus) ja profiililüliti kirjutatud järjekorda ei
///   kirjuta automaatsalvestus vana loendiga üle.</item>
/// </list>
/// Konstruktor ei loe faile (Ui.Smoke); andmed laeb <see cref="LoadAsync"/>, mille kutsub SettingsPage oma Loaded-is.
/// </summary>
public partial class CutTimeHumanFactorTab : UserControl
{
    /// <summary>Vahekaardi päis SettingsPage TabControl-is (teine vahekaart).</summary>
    public const string TabHeader = "Lõikeaeg ja inimfaktor";

    private ISettingsRepository? _repo;
    private AppSettings? _settings;
    private string _configDir = string.Empty;
    private List<MachineConfig> _machines = new();
    private MachineConfig? _machine;
    private HumanFactorConfig? _hf;
    private CutTimeCalibration? _calibration;
    /// <summary>&gt; 0 = väljade täitmine käib: muutuse sündmusi (automaatsalvestus, näidisarvutus) ei tõsteta.</summary>
    private int _loading;
    private bool _initialized;

    /// <summary>Seadete leht, mis vahekaarti hoiab (automaatsalvestus, paketi käsitlejad); null Ui.Smoke-is ja harnessis.</summary>
    public SettingsPage? Host { get; set; }

    /// <summary>settings.json väli muutus – SettingsPage käivitab automaatsalvestuse.</summary>
    public event EventHandler? SettingsFieldChanged;

    /// <summary>Valitud masina id (null = masin valimata).</summary>
    public string? MachineId => _machine?.Id;

    /// <summary>Andmed on laetud (<see cref="LoadAsync"/>).</summary>
    public bool IsDataLoaded => _initialized;

    /// <summary>Viimase laadimise human_factor.json hoiatused (kontroll, loomine, migratsioon).</summary>
    public IReadOnlyList<string> HumanFactorWarnings { get; private set; } = Array.Empty<string>();

    public CutTimeHumanFactorTab()
    {
        InitializeComponent();
        _ = TimeLink; // Jüri 28.10: aja muutus % ↔ kordaja seotakse kohe (CutTimeHumanFactorTab.Machine.cs)
        ColConditionActivity.ItemsSource = HumanFactorActivities.Keys;
        ColPatternKind.ItemsSource = new[] { "material", "thickness" };
        GridVariantRules.ItemsSource = _variantRules;
        GridKkSizeTable.ItemsSource = _kkRows;
        GridPierceFallback.ItemsSource = _pierceRows;
        GridTableCleanSteps.ItemsSource = _cleanSteps;
        GridConditions.ItemsSource = _conditions;
        GridSheetClasses.ItemsSource = _sheetClasses;
        GridPartClasses.ItemsSource = _partClasses;
        GridUtilization.ItemsSource = _utilization;
        GridDefaultSheets.ItemsSource = _defaultSheets;
        GridFilenamePatterns.ItemsSource = _patterns;
        GridCalibration.ItemsSource = _calibrationRows;
        GridParRows.ItemsSource = _parRows;
        GridParAccuracy.ItemsSource = _parAccuracy;
        GridSampleLines.ItemsSource = _sampleLines;
        LstSourceOrder.ItemsSource = _order;
        CbOrderAdd.ItemsSource = _orderCandidates;
        CbSampleMaterial.ItemsSource = _sampleMaterials;
        FillSampleMaterials();
        ShowSampleDefaults();
    }

    // ── Laadimine ────────────────────────────────────────────────────────────

    /// <summary>Laeb kõik andmed: masinad (kõik, machines.json), human_factor.json (<see cref="HumanFactorRepository.LoadAsync"/> koos
    /// migratsiooniga), cut_time_calibration.json + PAR-vahemälu; täidab väljad. <paramref name="selectMachineId"/> = masin, mis
    /// valitakse (null = eelmine, siis kalkulatsiooni valik, siis esimene).</summary>
    public async Task LoadAsync(ISettingsRepository repo, AppSettings settings, string configDir, string? selectMachineId = null)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(settings);
        _loading++;
        try
        {
            _repo = repo;
            _settings = settings;
            _configDir = configDir ?? string.Empty;
            string? keep = selectMachineId ?? _machine?.Id;
            _machines = (await repo.LoadMachinesAsync()).ToList();
            _timeAdjustmentMaterials = (await repo.LoadMaterialsAsync()).ToList();
            try
            {
                var (hf, warnings) = await HumanFactorRepository.LoadAsync(_configDir, _machines);
                _hf = hf;
                HumanFactorWarnings = warnings;
            }
            catch (Exception ex)
            {
                _hf = null;
                HumanFactorWarnings = new[] { $"human_factor.json laadimine ebaõnnestus: {ex.Message}" };
            }
            try { _calibration = await repo.LoadCutTimeCalibrationAsync(); }
            catch (Exception ex)
            {
                _calibration = null;
                AppLogger.LogException("Seaded", ex, "cut_time_calibration.json laadimine");
            }
            _initialized = true;
            FillMachineCombo(keep);
            ShowSettings(settings);
            ShowGlobalHumanFactor();
            ShowMachine();
            RecalculateSample();
            TxtHumanFactorStatus.Text = HumanFactorWarnings.Count > 0
                ? $"human_factor.json laadimine: {HumanFactorWarnings.Count} märkust – " + string.Join("; ", HumanFactorWarnings.Take(2).Select(Short))
                : string.Empty;
        }
        finally { _loading--; }
    }

    private void FillMachineCombo(string? selectId)
    {
        var items = _machines.Select(m => new MachineItem(m, MachineLabel(m))).ToList();
        CbMachine.ItemsSource = items;
        string? wanted = selectId ?? (SharedState.SelectedMachineId.Length > 0 ? SharedState.SelectedMachineId : null);
        var chosen = items.FirstOrDefault(i => string.Equals(i.Machine.Id, wanted, StringComparison.OrdinalIgnoreCase))
                     ?? items.FirstOrDefault(i => i.Machine.Enabled && i.Machine.Visible) ?? items.FirstOrDefault();
        CbMachine.SelectedItem = chosen;
        _machine = chosen?.Machine;
    }

    private static string MachineLabel(MachineConfig m)
    {
        string state = !m.Enabled ? " (välja lülitatud)" : !m.Visible ? " (peidetud)" : string.Empty;
        return $"{m.Name} · {m.Id}{state}";
    }

    /// <summary>Valib masina id järgi (Masinad lehe link „Seaded → Lõikeaeg ja inimfaktor”).</summary>
    public void SelectMachine(string? machineId)
    {
        if (string.IsNullOrWhiteSpace(machineId) || CbMachine.ItemsSource is not IEnumerable<MachineItem> items) return;
        var item = items.FirstOrDefault(i => string.Equals(i.Machine.Id, machineId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (item != null) CbMachine.SelectedItem = item;
    }

    private async void CbMachine_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading > 0 || !_initialized) return;
        var next = (CbMachine.SelectedItem as MachineItem)?.Machine;
        if (ReferenceEquals(next, _machine)) return;
        // Eelmise masina settings.json väljad (järjekord, kaustad) enne vahetust ära salvestada: TryReadSettings loeb kuvatud masina.
        if (Host != null) await Host.FlushSettingsAsync();
        _machine = next;
        ShowMachine();
        RecalculateSample();
    }

    /// <summary>Täidab kõik masinapõhised väljad (plokid 1 järjekord ja profiil, 3, 4, 5, 6 masina osa, 8 vaikelehed).</summary>
    private void ShowMachine()
    {
        _loading++;
        try
        {
            var m = _machine;
            bool has = m != null;
            TxtMachineInfo.Text = m == null
                ? "Masin valimata."
                : $"{m.Vendor}{(m.VendorFamily.Length > 0 ? " · " + m.VendorFamily : "")} · Monitori kood {m.MonitorCodeOrDefault}"
                  + (m.LttLabel.Length > 0 ? $" · LTT {m.LttLabel}" : " · LTT seos puudub");
            TxtOrderMachine.Text = m == null ? "Vali masin plokis 2." : $"Järjekord masinal {m.Name} ({m.Id}); esimene kasutatav allikas võidab.";
            foreach (var c in new Control[] { BtnSaveMachine, BtnRestoreShippedProfile, RbProfile2716, RbProfile2715, BtnOrderUp, BtnOrderDown, BtnOrderAdd, BtnOrderRemove,
                         BtnImportLst, BtnReadPar, BtnSaveParTable, BtnSaveCalibration, BtnRestoreShippedCalibration, BtnImportCalibration, BtnConvertLegacy })
                c.IsEnabled = has;
            ShowOrder();
            ShowProfile();
            ShowTrumpf();
            ShowBySoft();
            ShowMachineSide();
            ShowHumanFactorMachine();
            ShowDefaultSheets();
        }
        finally { _loading--; }
    }

    // ── settings.json väljad ─────────────────────────────────────────────────

    /// <summary>Täidab settings.json väljad (plokid 1, 3 KK/MK ja LST kaust, 4 kaustad, 10 väljundid).</summary>
    public void ShowSettings(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        _settings = s;
        _loading++;
        try
        {
            ShowTimeAdjustments(s);
            string source = CutTimeSources.Normalize(s.CutTimeSource);
            RbCutTimeLtt.IsChecked = source == CutTimeSources.Ltt;
            RbCutTimeCalibration.IsChecked = source == CutTimeSources.Calibration;
            RbCutTimeAuto.IsChecked = source == CutTimeSources.Auto;
            TxtLowAccuracy.Text = Field(s.LowAccuracyMdapePct);
            TxtLttKk.Text = Field(s.LttKkFactor);
            TxtLttMk.Text = Field(s.LttMkFactor);
            TxtRuleFolder.Text = s.BySoftRuleFolder ?? string.Empty;
            TxtParCachePath.Text = s.BySoftParCachePath ?? string.Empty;
            ChkHumanFactorMonitor.IsChecked = s.HumanFactorInMonitor;
            ChkHumanFactorPdf.IsChecked = s.HumanFactorInPdf;
            ChkTotalTimeInPrice.IsChecked = s.TotalTimeInPrice;
            foreach (var c in new Control[] { TxtLowAccuracy, TxtLttKk, TxtLttMk, TxtRuleFolder, TxtParCachePath, TxtLstFolder, TxtParFolder })
                InputFeedback.Clear(c);
            if (_initialized)
            {
                ShowOrder();
                ShowProfile();
                ShowMachineFolders();
            }
        }
        finally { _loading--; }
    }

    /// <summary>Loeb settings.json väljad <paramref name="s"/>-i; vigane väli märgitakse (<see cref="InputFeedback"/>) ja tulemus on false.
    /// Masina järjekord ja kaustad kirjutatakse valitud masina võtme alla.</summary>
    public bool TryReadSettings(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        bool ok = MachineTimeFields.Range(TxtLowAccuracy, "Madala täpsuse lävi", 1, 200, "%", out double low)
                & MachineTimeFields.Range(TxtLttKk, "KK tegur", 0, 50, "× t", out double kk)
                & MachineTimeFields.Range(TxtLttMk, "MK tegur", 0, 100, "× t", out double mk)
                & TryReadTimeAdjustments(out var timeAdjustments);
        if (ok && mk < kk)
            ok = InputFeedback.Show(TxtLttMk, false, "MK tegur peab olema vähemalt KK tegur.");
        string ruleFolder = TxtRuleFolder.Text.Trim();
        InputFeedback.Show(TxtRuleFolder, true, string.Empty);
        if (!ok) return false;

        s.CutTimeSource = RbCutTimeLtt.IsChecked == true ? CutTimeSources.Ltt
            : RbCutTimeCalibration.IsChecked == true ? CutTimeSources.Calibration : CutTimeSources.Auto;
        s.CutTimeAdjustments = timeAdjustments;
        s.LowAccuracyMdapePct = low;
        s.LttKkFactor = kk;
        s.LttMkFactor = mk;
        s.BySoftRuleFolder = ruleFolder;
        s.BySoftParCachePath = TxtParCachePath.Text.Trim();
        s.HumanFactorInMonitor = ChkHumanFactorMonitor.IsChecked == true;
        s.HumanFactorInPdf = ChkHumanFactorPdf.IsChecked == true;
        s.TotalTimeInPrice = ChkTotalTimeInPrice.IsChecked == true;
        if (_machine is { } m)
        {
            SetMachineFolder(s.LstImportFolders ??= new Dictionary<string, string>(), m.Id, TxtLstFolder.Text);
            SetMachineFolder(s.BySoftParFolders ??= new Dictionary<string, string>(), m.Id, TxtParFolder.Text);
            // Järjekord ainult kasutaja muudetud loendist: muidu jääb võtmeta masin võtmeta (koodi vaikeväärtus; CutTimeProfile.Apply2716
            // eemaldab tarnimata masinal võtme) ja profiililüliti (ApplyLegacy/Apply2716) kirjutatud järjekord ei saa vana loendiga üle kirjutatud.
            if (_orderDirty)
            {
                s.CutTimeSourceByMachine ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                string key = FindKey(s.CutTimeSourceByMachine, m.Id) ?? m.Id;
                s.CutTimeSourceByMachine[key] = _order.Select(o => o.Key).ToList();
            }
        }
        return true;
    }

    /// <summary>Kaust masina võtme alla: tühi tekst = võti eemaldatakse; olematu kaust on hoiatus (märge), mitte viga.</summary>
    private static void SetMachineFolder(Dictionary<string, string> map, string id, string text)
    {
        string value = (text ?? string.Empty).Trim();
        string key = FindKey(map, id) ?? id;
        if (value.Length == 0) map.Remove(key);
        else map[key] = value;
    }

    private void ShowMachineFolders()
    {
        var s = _settings;
        string id = _machine?.Id ?? string.Empty;
        TxtLstFolder.Text = s == null ? string.Empty : FolderOf(s.LstImportFolders, id);
        TxtParFolder.Text = s == null ? string.Empty : FolderOf(s.BySoftParFolders, id);
        ShowFolderWarnings();
    }

    private static string FolderOf(Dictionary<string, string>? map, string id)
        => map != null && FindKey(map, id) is { } key ? map[key] ?? string.Empty : string.Empty;

    /// <summary>Olematu kaust on hoiatus (salvestub ikkagi). Võrgukausta (\\server\…) ei kontrollita automaatselt: NAS-i poole
    /// pöördutakse ainult impordinupuga (Ui.Smoke ja harness ei tohi võrku minna, kättesaamatu NAS külmutaks lehe).</summary>
    private void ShowFolderWarnings()
    {
        if (TxtLstImportStatus.Text.Length == 0 || TxtLstImportStatus.Text.StartsWith("Hoiatus:", StringComparison.Ordinal))
            TxtLstImportStatus.Text = FolderWarning(TxtLstFolder.Text, "LST kaust");
        if (TxtParStatus.Text.Length == 0 || TxtParStatus.Text.StartsWith("Hoiatus:", StringComparison.Ordinal))
            TxtParStatus.Text = string.Join(" ", new[] { FolderWarning(TxtParFolder.Text, "PAR-kaust"), FolderWarning(TxtRuleFolder.Text, "reeglistike kaust") }
                .Where(t => t.Length > 0));
    }

    internal static string FolderWarning(string? text, string label)
    {
        string path = (text ?? string.Empty).Trim();
        if (path.Length == 0 || path.StartsWith(@"\\", StringComparison.Ordinal)) return string.Empty;
        bool exists;
        try { exists = Directory.Exists(path); }
        catch { exists = false; }
        return exists ? string.Empty : $"Hoiatus: {label} „{path}” puudub; tee salvestub ikkagi.";
    }

    private void OnSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading > 0 || !_initialized) return;
        if (sender is TextBox { Name: "TxtLstFolder" or "TxtParFolder" or "TxtRuleFolder" }) ShowFolderWarnings();
        SettingsFieldChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Plokk 1: masina järjekord ────────────────────────────────────────────

    private readonly ObservableCollection<SourceItem> _order = new();
    private readonly ObservableCollection<SourceItem> _orderCandidates = new();
    /// <summary>Kasutaja on järjekorra loendit muutnud (üles/alla/lisa/eemalda) pärast viimast täitmist settings.json-ist:
    /// ainult siis kirjutab <see cref="TryReadSettings"/> masina võtme. <see cref="ShowOrder"/> nullib.</summary>
    private bool _orderDirty;

    private static readonly IReadOnlyDictionary<string, string> SourceLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CutTimeSources.Ltt] = "Masina lõikeparameetrite tabel",
        [CutTimeSources.Calibration] = "Lõiketööde järgi kalibreeritud aeg",
        [CutTimeSources.BySoftPar] = "BySofti parameetrimudel",
        [CutTimeSources.Rules] = "Tehnoloogiareeglid / baaskiirused",
    };

    private static SourceItem Source(string key) => new(key, SourceLabels.TryGetValue(key, out var l) ? l : key);

    private void ShowOrder()
    {
        _loading++;
        try
        {
            _order.Clear();
            var list = _machine == null ? null : CutTimeSources.MachineList(_settings, _machine.Id);
            var effective = list == null ? CutTimeSources.LegacyAutoOrder : CutTimeSources.NormalizeOrder(list);
            foreach (var key in effective) _order.Add(Source(key));
            _orderDirty = false;
            RefreshOrderCandidates();
        }
        finally { _loading--; }
    }

    private void RefreshOrderCandidates()
    {
        _orderCandidates.Clear();
        foreach (var key in CutTimeSources.Known)
            if (key != CutTimeSources.Rules && _order.All(o => o.Key != key)) _orderCandidates.Add(Source(key));
        CbOrderAdd.SelectedIndex = _orderCandidates.Count > 0 ? 0 : -1;
        BtnOrderAdd.IsEnabled = _machine != null && _orderCandidates.Count > 0;
    }

    private void OrderChanged()
    {
        RefreshOrderCandidates();
        if (_loading > 0) return;
        _orderDirty = true;
        ShowProfileState();
        SettingsFieldChanged?.Invoke(this, EventArgs.Empty);
    }

    private void BtnOrderUp_Click(object sender, RoutedEventArgs e) => MoveOrder(-1);
    private void BtnOrderDown_Click(object sender, RoutedEventArgs e) => MoveOrder(+1);

    private void MoveOrder(int delta)
    {
        int i = LstSourceOrder.SelectedIndex;
        if (i < 0 || _order[i].Key == CutTimeSources.Rules) return;
        int j = i + delta;
        if (j < 0 || j >= _order.Count || _order[j].Key == CutTimeSources.Rules) return;
        _order.Move(i, j);
        LstSourceOrder.SelectedIndex = j;
        OrderChanged();
    }

    private void BtnOrderRemove_Click(object sender, RoutedEventArgs e)
    {
        int i = LstSourceOrder.SelectedIndex;
        if (i < 0 || _order[i].Key == CutTimeSources.Rules) return;   // rules on alati viimane ja eemaldamatu
        _order.RemoveAt(i);
        OrderChanged();
    }

    private void BtnOrderAdd_Click(object sender, RoutedEventArgs e)
    {
        if (CbOrderAdd.SelectedItem is not SourceItem item || _order.Any(o => o.Key == item.Key)) return;
        int rules = _order.ToList().FindIndex(o => o.Key == CutTimeSources.Rules);
        _order.Insert(rules < 0 ? _order.Count : rules, item);
        OrderChanged();
    }

    /// <summary>Järjekord loendist (testid).</summary>
    public IReadOnlyList<string> CurrentOrder => _order.Select(o => o.Key).ToList();

    // ── Plokk 1: lõikeaja profiil ────────────────────────────────────────────

    private void ShowProfile()
    {
        _loading++;
        try
        {
            bool legacy = _machine != null && _settings != null && CutTimeProfile.IsLegacy(_machine, _settings);
            RbProfile2715.IsChecked = _machine != null && legacy;
            RbProfile2716.IsChecked = _machine != null && !legacy;
            ShowProfileState();
        }
        finally { _loading--; }
    }

    private void ShowProfileState()
    {
        if (_machine == null || _settings == null) { TxtProfileState.Text = string.Empty; return; }
        // Näidik: salvestatud masin + loendis olev (veel salvestamata) järjekord.
        var probe = new AppSettings { CutTimeSource = _settings.CutTimeSource, CutTimeSourceByMachine = new(StringComparer.OrdinalIgnoreCase) { [_machine.Id] = _order.Select(o => o.Key).ToList() } };
        bool legacy = CutTimeProfile.IsLegacy(_machine, probe);
        TxtProfileState.Text = legacy
            ? "Praegu: profiil 2.7.15 (calculate, rules_area, rpt, 2.7.15 järjekord)"
            : $"Praegu: profiil 2.7.16 ({LttModels.Normalize(_machine.LttModel)}, {_machine.LttClassMode}, {LttTableSources.Normalize(_machine.LttTableSource)}, {string.Join(" → ", _order.Select(o => o.Key))})";
    }

    private async void RbProfile_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading > 0 || !_initialized || _machine == null) return;
        bool legacy = ReferenceEquals(sender, RbProfile2715);
        try { await ApplyProfileAsync(legacy); }   // false (settings.json ei salvestunud): raadionupp on juba tagasi tegelikul profiilil
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Lõikeaja profiili vahetus");
            TxtProfileState.Text = "Profiili vahetus ebaõnnestus: " + ex.Message;
        }
    }

    /// <summary>Profiil masinale: 2.7.15 = <see cref="CutTimeProfile.ApplyLegacy"/>, 2.7.16 = <see cref="CutTimeProfile.Apply2716"/> tarnitud
    /// väärtustega (ConfigDefaults). Salvestub settings.json-i (järjekord; lehe kontroll enne) ja machines.json-i (täisloend, varukoopia)
    /// – <see cref="SaveProfileAsync"/>. false = settings.json ei salvestatud (vigane väli lehel), kumbagi faili ei muudetud.</summary>
    public async Task<bool> ApplyProfileAsync(bool legacy)
    {
        if (_repo == null || _settings == null || _machine == null) return false;
        var all = (await _repo.LoadMachinesAsync()).ToList();
        var target = all.FirstOrDefault(x => string.Equals(x.Id, _machine.Id, StringComparison.OrdinalIgnoreCase))
                     ?? throw new InvalidOperationException($"Masinat {_machine.Id} ei ole machines.json-is.");
        var previous = OrderSnapshot(target.Id);
        if (legacy)
            CutTimeProfile.ApplyLegacy(target, _settings);
        else
        {
            var (shipped, shippedOrder) = await LoadShippedAsync(target.Id);
            CutTimeProfile.Apply2716(target, _settings, shipped, shippedOrder);
        }
        if (!await SaveProfileAsync(all, target, previous)) return false;
        Status(TxtMachineSaveStatus, true, $"✓ Profiil {(legacy ? CutTimeProfile.V2715 : CutTimeProfile.V2716)} salvestatud {DateTime.Now:HH:mm:ss} (settings.json ja machines.json)");
        AppLogger.Log("Seaded", $"Masin {target.Id}: lõikeaja profiil {(legacy ? CutTimeProfile.V2715 : CutTimeProfile.V2716)}");
        return true;
    }

    /// <summary>Profiili salvestus mõlemasse faili. Loend täidetakse enne <c>_settings</c> järjekorrast (<see cref="ShowOrder"/>: TryReadSettings
    /// ei kirjuta vana loendit profiili järjekorrale peale), siis settings.json lehe kontrolliga (SettingsPage.SaveNowAsync: vigane väli
    /// → ei salvestata) ja alles siis machines.json. settings.json ebaõnnestumisel taastatakse mälus eelmine järjekord, näidik ja
    /// raadionupud tegelikule profiilile; machines.json jääb puutumata. Kõik masinad on <paramref name="all"/> (täisloend, I10).</summary>
    private async Task<bool> SaveProfileAsync(List<MachineConfig> all, MachineConfig target, (string? Key, List<string>? Order) previous)
    {
        ShowOrder();
        if (!await SaveSettingsNowAsync())
        {
            RestoreOrder(target.Id, previous);
            ShowOrder();
            ShowProfile();
            Status(TxtMachineSaveStatus, false, "Profiili ei rakendatud: settings.json ei salvestatud – paranda punasega märgitud väljad (machines.json-i ei muudetud).");
            return false;
        }
        await SaveAllMachinesAsync(all, target);
        ShowMachine();
        RecalculateSample();
        return true;
    }

    /// <summary>Masina järjekorra võti ja väärtus mälus enne profiili rakendamist (võtmeta → (null, null)).</summary>
    private (string? Key, List<string>? Order) OrderSnapshot(string machineId)
    {
        var map = _settings?.CutTimeSourceByMachine;
        if (map == null || FindKey(map, machineId) is not { } key) return (null, null);
        return (key, map[key]?.ToList());
    }

    /// <summary>Taastab masina järjekorra mälus <see cref="OrderSnapshot"/> seisu (võtmeta → võti eemaldatakse).</summary>
    private void RestoreOrder(string machineId, (string? Key, List<string>? Order) previous)
    {
        var map = _settings?.CutTimeSourceByMachine;
        if (map == null) return;
        if (FindKey(map, machineId) is { } current) map.Remove(current);
        if (previous.Key != null) map[previous.Key] = previous.Order!;
    }

    /// <summary>Tarnitud masin ja järjekord ConfigDefaults-ist (puudub → null, null: tarnimata masina reegel).</summary>
    private static async Task<(MachineConfig? Shipped, IReadOnlyList<string>? Order)> LoadShippedAsync(string machineId)
    {
        try
        {
            string dir = ConfigUpgrade.DefaultsDir;
            if (!Directory.Exists(dir)) return (null, null);
            var defaults = new SettingsRepository(dir);
            var shipped = (await defaults.LoadMachinesAsync()).FirstOrDefault(x => string.Equals(x.Id, machineId, StringComparison.OrdinalIgnoreCase));
            var order = CutTimeSources.MachineList(await defaults.LoadSettingsAsync(), machineId);
            return (shipped, order);
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "ConfigDefaults lugemine");
            return (null, null);
        }
    }

    private async void BtnRestoreShippedProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_machine == null) return;
        var answer = MessageBox.Show(
            $"Taastada masina {_machine.Name} LTT mudel, klassireegel, tabeli allikas, boost-parameetrid, variandi reeglid ja lõikeaja järjekord tarnitud vaikefailist (ConfigDefaults)?\n\nSinu muudetud väärtused nendes võtmetes kirjutatakse üle; vana machines.json jääb varukoopiaks.",
            "Taasta tarnitud", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            bool? restored = await RestoreShippedProfileAsync();
            if (restored == null)
                MessageBox.Show("Taastamine jäi tegemata: settings.json ei salvestatud – paranda punasega märgitud väljad (machines.json-i ei muudetud).",
                    "Taasta tarnitud", MessageBoxButton.OK, MessageBoxImage.Warning);
            else if (restored == false)
                MessageBox.Show($"Masinat {_machine.Id} tarnitud vaikefailis ei ole – tarnimata masinale rakendati 2.7.16 üldreegel (Bystronic → kalibreering ja PAR, muidu boost).",
                    "Taasta tarnitud", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Tarnitud profiili taastamine");
            MessageBox.Show("Taastamine ebaõnnestus:\n" + ex.Message, "Taasta tarnitud", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>„Taasta tarnitud”: tarnitud masina mudel, klass, tabel, boost, variandi reeglid ja järjekord kirjutatakse üle
    /// (Apply2716 + boost/reeglite kopeerimine; salvestus <see cref="SaveProfileAsync"/>). true = tarnitud väärtused, false = masinat
    /// tarnitud failis pole (üldreegel), null = settings.json ei salvestatud (vigane väli lehel) ja kumbagi faili ei muudetud.</summary>
    public async Task<bool?> RestoreShippedProfileAsync()
    {
        if (_repo == null || _settings == null || _machine == null) return null;
        var all = (await _repo.LoadMachinesAsync()).ToList();
        var target = all.First(x => string.Equals(x.Id, _machine.Id, StringComparison.OrdinalIgnoreCase));
        var previous = OrderSnapshot(target.Id);
        var (shipped, shippedOrder) = await LoadShippedAsync(target.Id);
        CutTimeProfile.Apply2716(target, _settings, shipped, shippedOrder);
        if (shipped != null)
        {
            target.LttBoost = (shipped.LttBoost ?? new LttBoostParams()).Clone();
            target.LttVariantRules = (shipped.LttVariantRules ?? new List<LttVariantRule>()).Select(r => r.Clone()).ToList();
            target.Raw["ltt_boost"] = System.Text.Json.JsonSerializer.SerializeToElement(target.LttBoost.ToJson());
            target.Raw["ltt_variant_rules"] = System.Text.Json.JsonSerializer.SerializeToElement(LttVariantRule.ListToJson(target.LttVariantRules));
        }
        if (!await SaveProfileAsync(all, target, previous)) return null;
        Status(TxtMachineSaveStatus, true, $"✓ Tarnitud väärtused taastatud {DateTime.Now:HH:mm:ss} (settings.json ja machines.json)");
        AppLogger.Log("Seaded", $"Masin {target.Id}: tarnitud lõikeaja profiil taastatud" + (shipped == null ? " (tarnimata masin, üldreegel)" : ""));
        return shipped != null;
    }

    // ── Ühised abimeetodid ───────────────────────────────────────────────────

    /// <summary>machines.json täisloendiga (varukoopia), SharedState.Machines = aktiivsed, teated; vahekaardi loend uueneb.</summary>
    private async Task SaveAllMachinesAsync(List<MachineConfig> all, MachineConfig target)
    {
        if (_repo == null) return;
        await _repo.SaveMachinesAsync(all, backup: true);
        SharedState.Machines = MachineCatalog.ActiveMachines(all);
        SharedState.RaiseMachinesChanged();
        _machines = all;
        _machine = target;
        _loading++;
        try
        {
            var items = _machines.Select(m => new MachineItem(m, MachineLabel(m))).ToList();
            CbMachine.ItemsSource = items;
            CbMachine.SelectedItem = items.FirstOrDefault(i => ReferenceEquals(i.Machine, target));
        }
        finally { _loading--; }
    }

    /// <summary>settings.json kohe (SettingsPage automaatsalvestus lehe kontrolliga või otse hoidlasse, kui lehte pole).
    /// false = ei salvestatud (lehel on vigane väli).</summary>
    private async Task<bool> SaveSettingsNowAsync()
    {
        if (Host != null) return await Host.SaveNowAsync();
        if (_repo == null || _settings == null) return false;
        await _repo.SaveSettingsAsync(_settings);
        SharedState.Settings = _settings;
        SharedState.RaiseSettingsChanged();
        return true;
    }

    private static string? FindKey<T>(IDictionary<string, T>? map, string id)
    {
        if (map == null) return null;
        if (map.ContainsKey(id)) return id;
        return map.Keys.FirstOrDefault(k => string.Equals(k?.Trim(), id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Arv väljale (punkt kümnendmärgina, nagu Masinad leht).</summary>
    private static string Field(double value) => MachineTimeFields.Field(value);
    private static string Field(double? value) => value is { } v ? MachineTimeFields.Field(v) : string.Empty;
    /// <summary>Arv näitamiseks (koma).</summary>
    private static string Fmt(double value, string format = "0.##") => value.ToString(format, CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>Hoiatuse tekst olekureale: ilma „[Warning] human_factor.json:” eesliiteta, kuni 160 märki.</summary>
    private static string Short(string warning)
    {
        string s = warning.Replace("[Warning] ", string.Empty).Replace("[Error] ", string.Empty);
        if (s.StartsWith("human_factor.json:", StringComparison.Ordinal)) s = s["human_factor.json:".Length..];
        return s.Length > 160 ? s[..157] + "…" : s;
    }

    private static void SelectTag(ComboBox box, string? tag)
    {
        string wanted = (tag ?? string.Empty).Trim();
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, wanted, StringComparison.OrdinalIgnoreCase))
                           ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault();
    }

    private static string TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

    private static void Status(TextBlock block, bool ok, string text)
    {
        block.Text = text;
        // Jüri 03.11: ressursiviide (vahetub ☀ nupuga); koodis loodud oranžikaspunane oli heledal taustal kahvatu.
        StatusBrush.Apply(block, ok ? StatusKind.Ok : StatusKind.Error);
    }

    // ── Plokk 11: seadete pakett (SettingsPage w1-config käsitlejad) ─────────

    private async void BtnTabExportSettingsPackage_Click(object sender, RoutedEventArgs e)
    {
        if (Host == null) { TxtTabPackageStatus.Text = "Seadete leht puudub."; return; }
        var result = await Host.ExportSettingsPackageAsync();
        if (result != null) TxtTabPackageStatus.Text = $"✓ Eksporditud {DateTime.Now:HH:mm:ss}: {result.IncludedFiles.Count} faili";
    }

    private async void BtnTabImportSettingsPackage_Click(object sender, RoutedEventArgs e)
    {
        if (Host == null) { TxtTabPackageStatus.Text = "Seadete leht puudub."; return; }
        if (await Host.ImportSettingsPackageAsync()) TxtTabPackageStatus.Text = $"✓ Imporditud {DateTime.Now:HH:mm:ss}";
    }

    private async void BtnTabImportOldInstallation_Click(object sender, RoutedEventArgs e)
    {
        if (Host == null) { TxtTabPackageStatus.Text = "Seadete leht puudub."; return; }
        if (await Host.ImportFromOldInstallationAsync()) TxtTabPackageStatus.Text = $"✓ Imporditud {DateTime.Now:HH:mm:ss}";
    }

    private async void BtnTabRestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        if (Host == null) { TxtTabPackageStatus.Text = "Seadete leht puudub."; return; }
        if (await Host.RestoreFromBackupAsync()) TxtTabPackageStatus.Text = $"✓ Taastatud {DateTime.Now:HH:mm:ss}";
    }

    private async void BtnTabRerunConfigUpgrade_Click(object sender, RoutedEventArgs e)
    {
        if (Host == null) { TxtTabPackageStatus.Text = "Seadete leht puudub."; return; }
        var result = await Host.RerunConfigUpgradeAsync();
        if (result != null) TxtTabPackageStatus.Text = $"✓ {(result.Applied ? "Uuendatud" : "Kontrollitud")} {DateTime.Now:HH:mm:ss}";
    }

    /// <summary>Masina valiku rida.</summary>
    public sealed record MachineItem(MachineConfig Machine, string Label);

    /// <summary>Lõikeaja allikas järjekorra loendis.</summary>
    public sealed record SourceItem(string Key, string Label);
}
