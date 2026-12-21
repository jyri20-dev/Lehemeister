using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>Plokk 3: TRUMPF LTT seos, mudel, calculate- ja boost-parameetrid, variandi reeglid, KK tabel, torke varuväärtus
/// (machines.json, nupp „Salvesta masin”) ning LST-failide import (ltt_lst.json).</summary>
public partial class CutTimeHumanFactorTab
{
    private readonly ObservableCollection<LttVariantRule> _variantRules = new();
    private readonly ObservableCollection<LttKkSizeEntry> _kkRows = new();
    private readonly ObservableCollection<LttPierceFallbackEntry> _pierceRows = new();
    private bool _fillingLtt;
    private TimeMultiplierLink? _timeLink;
    /// <summary>Jüri 28.10: „Aja muutus %” ↔ „Kordaja” seotud väljad (salvestub kordaja); luuakse konstruktoris.</summary>
    private TimeMultiplierLink TimeLink => _timeLink ??= new TimeMultiplierLink(TxtTabTimePercent, TxtTabTimeMultiplier);

    private static CuttingParameterTable? LttTable => SharedState.CuttingParameters;

    private IReadOnlyDictionary<string, Control> BoostBoxes => new Dictionary<string, Control>(StringComparer.Ordinal)
    {
        ["corner_accel"] = TxtBoostCornerAccel, ["start_accel"] = TxtBoostStartAccel, ["corner_s"] = TxtBoostCornerS, ["contour_s"] = TxtBoostContourS,
        ["feed_factor"] = TxtBoostFeedFactor, ["pierce_factor"] = TxtBoostPierceFactor, ["lead_in_factor"] = TxtBoostLeadInFactor,
        ["rapid_m_min"] = TxtBoostRapidMMin, ["kk_size_factor"] = TxtBoostKkSizeFactor, ["mk_size_factor"] = TxtBoostMkSizeFactor,
        ["corner_cool_factor"] = TxtBoostCornerCoolFactor,
    };

    private static readonly IReadOnlyDictionary<string, string> BoostLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["corner_accel"] = "Nurga kiirendus", ["start_accel"] = "Alguse kiirendus", ["corner_s"] = "Nurga lisaaeg", ["contour_s"] = "Kontuuri lisaaeg",
        ["feed_factor"] = "Ettenihke kordaja", ["pierce_factor"] = "Torke kordaja", ["lead_in_factor"] = "Pealesõidu kordaja",
        ["rapid_m_min"] = "Detaili sisene kiirkäik", ["kk_size_factor"] = "KK piir", ["mk_size_factor"] = "MK piir", ["corner_cool_factor"] = "Nurgajahutuse kordaja",
    };

    private void ShowTrumpf()
    {
        var m = _machine;
        _fillingLtt = true;
        try
        {
            FillLttGroupCombo();
            CbTabLttGroup.Text = m?.LttGroup ?? string.Empty;
            FillLttPowerCombo(m?.LttGroup ?? string.Empty);
            CbTabLttPower.Text = m is { LttPowerW: > 0 } ? m.LttPowerW.ToString(CultureInfo.InvariantCulture) : string.Empty;
            FillLttLensCombo(m?.LttGroup ?? string.Empty, m?.LttPowerW ?? 0);
            CbTabLttLens.Text = m?.LttLensInch is { } l ? LttValue.Format(l) : string.Empty;
            SelectTag(CbTabLttGas, m?.LttGas);
            ChkTabLttEnabled.IsChecked = m?.LttEnabled ?? true;
            TxtTabLttCornerAccel.Text = Field(m?.LttCornerAccelMs2 ?? 1.8);
            TxtTabLttContourOverhead.Text = Field(m?.LttContourOverheadS ?? 0);
            SelectTag(CbTabLttCornerModel, LttCornerModels.Normalize(m?.LttCornerModel));
            TxtTabLttCornerCycle.Text = Field(m?.LttCornerCycleS ?? 0.09);
            ChkTabLttLeadIn.IsChecked = m?.LttLeadIn ?? false;
            ChkTabLttOptionPcs.IsChecked = m?.LttOptionPcs ?? true;
            TxtTabActivityFactor.Text = (m?.ActivityFactorPct ?? 100).ToString(CultureInfo.InvariantCulture);
            TxtTabLttTimeCorrection.Text = Field(m?.LttTimeCorrectionPct ?? 100);
            TimeLink.Show(m?.TimeMultiplier ?? 1.0);
            TxtTabTimeCorrectMin.Text = TxtTabTimeCalcMin.Text = TxtTabTimeCalcStatus.Text = string.Empty;
            TxtTabGasHourlyRate.Text = Field(m?.GasHourlyRate ?? 0);
            TxtTabConsumablesHourlyRate.Text = Field(m?.ConsumablesHourlyRate ?? 0);
            SelectTag(CbTabLttModel, LttModels.Normalize(m?.LttModel));
            SelectTag(CbTabLttClassMode, m?.LttClassMode ?? LttClassModes.RulesArea);
            SelectTag(CbTabLttTableSource, LttTableSources.Normalize(m?.LttTableSource));
            _variantRules.Clear();
            foreach (var r in m?.LttVariantRules ?? new List<LttVariantRule>()) if (r != null) _variantRules.Add(r.Clone());
            var boost = (m?.LttBoost ?? new LttBoostParams()).Clone();
            foreach (var (key, box) in BoostBoxes) ((TextBox)box).Text = Field(boost.Get(key));
            _kkRows.Clear();
            foreach (var e in boost.KkSizeTable) _kkRows.Add(e.Clone());
            _pierceRows.Clear();
            foreach (var e in boost.PierceFallback) _pierceRows.Add(e.Clone());
            TxtBoostRowAccelMaterials.Text = string.Join(", ", boost.RowAccelMaterials);
            foreach (var c in new Control[] { CbTabLttGroup, CbTabLttPower, CbTabLttLens, TxtTabLttCornerAccel, TxtTabLttContourOverhead, TxtTabLttCornerCycle,
                         TxtTabActivityFactor, TxtTabLttTimeCorrection, TxtTabTimeMultiplier, TxtTabTimePercent, TxtTabTimeCorrectMin, TxtTabTimeCalcMin, TxtTabGasHourlyRate, TxtTabConsumablesHourlyRate, TxtBoostRowAccelMaterials }.Concat(BoostBoxes.Values))
                InputFeedback.Clear(c);
            TxtMachineSaveStatus.Text = string.Empty;
            ShowMachineFolders();
        }
        finally { _fillingLtt = false; }
        UpdateLttStatus();
        UpdateLstTableInfo();
    }

    private void FillLttGroupCombo()
    {
        var groups = LttTable?.Rows.Where(r => !r.IsTube).Select(r => r.Group).Distinct()
            .OrderBy(g => int.TryParse(new string(g.Where(char.IsDigit).ToArray()), out var n) ? n : int.MaxValue).ThenBy(g => g, StringComparer.Ordinal)
            .ToList() ?? new List<string>();
        groups.Insert(0, string.Empty);
        var keep = CbTabLttGroup.Text;
        CbTabLttGroup.ItemsSource = groups;
        CbTabLttGroup.Text = keep;
    }

    private void FillLttPowerCombo(string group)
    {
        var powers = LttTable?.Rows.Where(r => !r.IsTube && string.Equals(r.Group, group, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.PowerW).Distinct().OrderBy(p => p).Select(p => p.ToString(CultureInfo.InvariantCulture)).ToList() ?? new List<string>();
        var keep = CbTabLttPower.Text;
        CbTabLttPower.ItemsSource = powers;
        CbTabLttPower.Text = keep;
    }

    private void FillLttLensCombo(string group, int powerW)
    {
        var lenses = LttTable?.Rows.Where(r => !r.IsTube && r.PowerW == powerW && string.Equals(r.Group, group, StringComparison.OrdinalIgnoreCase) && r.LensInch is > 0)
            .GroupBy(r => r.LensInch!.Value).OrderByDescending(g => g.Count()).Select(g => LttValue.Format(g.Key)).ToList() ?? new List<string>();
        lenses.Insert(0, string.Empty);
        var keep = CbTabLttLens.Text;
        CbTabLttLens.ItemsSource = lenses;
        CbTabLttLens.Text = keep;
    }

    private void CbTabLttGroup_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingLtt || _loading > 0) return;
        string group = (CbTabLttGroup.SelectedItem as string ?? CbTabLttGroup.Text).Trim().ToUpperInvariant();
        _fillingLtt = true;
        try { FillLttPowerCombo(group); }
        finally { _fillingLtt = false; }
        UpdateLttStatus();
    }

    private void CbTabLttPower_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingLtt || _loading > 0) return;
        string group = (CbTabLttGroup.SelectedItem as string ?? CbTabLttGroup.Text).Trim().ToUpperInvariant();
        string powerText = CbTabLttPower.SelectedItem as string ?? CbTabLttPower.Text;
        _fillingLtt = true;
        try { FillLttLensCombo(group, NumberInput.TryParseInt(powerText, out var p, "W") ? p : 0); }
        finally { _fillingLtt = false; }
        UpdateLttStatus();
    }

    private void CbTabLttModel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingLtt || _loading > 0) return;
        // Klassireegel järgib mudelit, kui kasutaja seda eraldi ei muuda (calculate → rules_area, boost → size).
        SelectTag(CbTabLttClassMode, LttClassModes.DefaultFor(TagOf(CbTabLttModel)));
    }

    private void CbTabLttTableSource_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingLtt || _loading > 0) return;
        UpdateLstTableInfo();
    }

    private void UpdateLttStatus()
    {
        string group = (CbTabLttGroup.Text ?? string.Empty).Trim().ToUpperInvariant();
        int power = NumberInput.TryParseInt((CbTabLttPower.Text ?? string.Empty).Trim(), out var p, "W") ? p : 0;
        TxtTabLttStatus.Text = MachinesPage.LttCoverageText(LttTable, group, power);
    }

    /// <summary>ltt_lst.json ridade arv ja kuupäevad (ltt_table_source = lst); rpt korral vihje.</summary>
    private void UpdateLstTableInfo()
    {
        TxtLstTableInfo.Text = TagOf(CbTabLttTableSource) == LttTableSources.Lst
            ? CutTimeImports.LstInfo(LttTable?.Lst)
            : "rpt: read cutting_parameters.json-ist (Lõikeparameetrite leht). " + CutTimeImports.LstInfo(LttTable?.Lst);
    }

    // ── Tabelite read ────────────────────────────────────────────────────────

    private void BtnVariantAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridVariantRules, _variantRules, new LttVariantRule { Match = "^(ST|SS|AL)", Score = 10 });
    private void BtnVariantRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridVariantRules, _variantRules);
    private void BtnKkAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridKkSizeTable, _kkRows, new LttKkSizeEntry { Material = "1.4301", K = 1.0 });
    private void BtnKkRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridKkSizeTable, _kkRows);
    private void BtnPierceAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridPierceFallback, _pierceRows, new LttPierceFallbackEntry { Gas = "O2", S = 1.9 });
    private void BtnPierceRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridPierceFallback, _pierceRows);

    private static void AddRow<T>(DataGrid grid, ObservableCollection<T> rows, T row)
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        rows.Add(row);
        grid.SelectedItem = row;
        grid.ScrollIntoView(row);
    }

    private static void RemoveRow<T>(DataGrid grid, ObservableCollection<T> rows)
    {
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (grid.SelectedItem is T row) rows.Remove(row);
    }

    /// <summary>Jüri 28.10: kalkulaator – kordaja = õige aeg / Calculaatori aeg → protsendi ja kordaja väli (salvestub „Salvesta masin”).</summary>
    private void BtnTabCalcTimeMultiplier_Click(object sender, RoutedEventArgs e)
        => TxtTabTimeCalcStatus.Text = TimeLink.Calculate(TxtTabTimeCorrectMin, TxtTabTimeCalcMin, SharedState.Settings?.Language == "en");

    // ── Salvesta masin ───────────────────────────────────────────────────────

    /// <summary>Loeb ploki 3 masina väljad (<see cref="MachineTimeFields"/> kontroll); vigane väli märgitakse ja tulemus on null.
    /// <paramref name="errors"/> = tabelite ja loendite vead (loetavad teated).</summary>
    internal MachineTimeValues? TryReadMachineFields(out List<string> errors)
    {
        errors = new List<string>();
        foreach (var grid in new[] { GridVariantRules, GridKkSizeTable, GridPierceFallback }) grid.CommitEdit(DataGridEditingUnit.Row, true);
        var v = new MachineTimeValues();
        bool ok = MachineTimeFields.TryReadLtt(CbTabLttGroup, CbTabLttPower, CbTabLttLens, TxtTabLttCornerAccel, TxtTabLttContourOverhead,
            out string group, out int powerW, out double? lens, out double accel, out double overhead);
        ok &= MachineTimeFields.Range(TxtTabLttCornerCycle, "NC-tsükkel nurga kohta", 0, MachineTimeFields.CornerCycleMax, "s", out double cycle);
        ok &= MachineTimeFields.TryReadTruTopsCalculate(TxtTabActivityFactor, TxtTabLttTimeCorrection, out int activity, out double correction);
        ok &= TimeLink.TryRead(out double timeMultiplier);
        ok &= MachineTimeFields.AtLeast(TxtTabGasHourlyRate, "Gaasi tunnihind", 0, "€/h", out double gasRate);
        ok &= MachineTimeFields.AtLeast(TxtTabConsumablesHourlyRate, "Kulumaterjalide tunnihind", 0, "€/h", out double consumablesRate);
        ok &= MachineTimeFields.TryReadBoost(BoostBoxes, BoostLabels, v.LttBoost);
        bool okMaterials = MachineTimeFields.TryParseRowAccelMaterials(TxtBoostRowAccelMaterials.Text, out var materials, out string materialError);
        InputFeedback.Show(TxtBoostRowAccelMaterials, okMaterials, materialError);
        ok &= okMaterials;
        errors.AddRange(MachineTimeFields.VariantRuleErrors(_variantRules.ToList()));
        errors.AddRange(MachineTimeFields.KkTableErrors(_kkRows.ToList()));
        errors.AddRange(MachineTimeFields.PierceFallbackErrors(_pierceRows.ToList()));
        if (!ok || errors.Count > 0) return null;

        v.LttGroup = group;
        v.LttPowerW = powerW;
        v.LttGas = TagOf(CbTabLttGas);
        v.LttLensInch = lens;
        v.LttEnabled = ChkTabLttEnabled.IsChecked == true;
        v.LttCornerAccelMs2 = accel;
        v.LttContourOverheadS = overhead;
        v.LttCornerModel = LttCornerModels.Normalize(TagOf(CbTabLttCornerModel));
        v.LttCornerCycleS = cycle;
        v.LttLeadIn = ChkTabLttLeadIn.IsChecked == true;
        v.LttOptionPcs = ChkTabLttOptionPcs.IsChecked == true;
        v.ActivityFactorPct = activity;
        v.LttTimeCorrectionPct = correction;
        v.TimeMultiplier = timeMultiplier;
        v.GasHourlyRate = gasRate;
        v.ConsumablesHourlyRate = consumablesRate;
        v.LttModel = LttModels.Normalize(TagOf(CbTabLttModel));
        v.LttClassMode = LttClassModes.Normalize(TagOf(CbTabLttClassMode), v.LttModel);
        v.LttTableSource = LttTableSources.Normalize(TagOf(CbTabLttTableSource));
        v.LttVariantRules = _variantRules.Select(r => r.Clone()).ToList();
        v.LttBoost.KkSizeTable = _kkRows.Select(r => r.Clone()).ToList();
        v.LttBoost.PierceFallback = _pierceRows.Select(r => r.Clone()).ToList();
        v.LttBoost.RowAccelMaterials = materials;
        return v;
    }

    private async void BtnSaveMachine_Click(object sender, RoutedEventArgs e)
    {
        try { await SaveMachineAsync(); }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Masina salvestamine (Lõikeaeg ja inimfaktor)");
            Status(TxtMachineSaveStatus, false, "Viga: " + ex.Message);
        }
    }

    /// <summary>„Salvesta masin”: kontroll → kõik masinad failist → muudetud masin id järgi → SaveMachinesAsync(kõik, backup) →
    /// SharedState.Machines = aktiivsed → RaiseMachinesChanged. Peidetud ja välja lülitatud masinad jäävad failis alles. true = salvestati.</summary>
    public async Task<bool> SaveMachineAsync()
    {
        if (_repo == null || _machine == null) return false;
        var values = TryReadMachineFields(out var errors);
        if (values == null)
        {
            Status(TxtMachineSaveStatus, false, errors.Count > 0
                ? "Ei salvestatud: " + string.Join(" ", errors)
                : "Paranda punasega märgitud väljad – midagi ei salvestatud.");
            return false;
        }
        var all = (await _repo.LoadMachinesAsync()).ToList();
        var target = all.FirstOrDefault(x => string.Equals(x.Id, _machine.Id, StringComparison.OrdinalIgnoreCase));
        if (target == null)
        {
            Status(TxtMachineSaveStatus, false, $"Masinat {_machine.Id} ei ole enam machines.json-is – laadi leht uuesti.");
            return false;
        }
        values.ApplyTo(target);
        await SaveAllMachinesAsync(all, target);
        string warning = MachineTimeFields.TimeCorrectionWarning(target.LttTimeCorrectionPct) is { } w ? " Hoiatus: " + w : string.Empty;
        Status(TxtMachineSaveStatus, true, $"✓ Salvestatud {DateTime.Now:HH:mm:ss} (machines.json, varukoopia){warning}");
        AppLogger.Log("Seaded", $"Masin {target.Id} salvestatud vahekaardilt „Lõikeaeg ja inimfaktor” (mudel {target.LttModel}, klass {target.LttClassMode}, tabel {target.LttTableSource})");
        ShowProfile();
        ShowSheetTimeWarning();
        return true;
    }

    // ── LST-failide import (ltt_lst.json) ────────────────────────────────────

    private CancellationTokenSource? _lstCts;

    private void BtnBrowseLstFolder_Click(object sender, RoutedEventArgs e) => BrowseFolder(TxtLstFolder, "Vali masina LST-failide kaust");

    private static void BrowseFolder(TextBox box, string title)
    {
        var dlg = new OpenFolderDialog { Title = title, Multiselect = false };
        string current = box.Text.Trim();
        if (current.Length > 0 && !current.StartsWith(@"\\", StringComparison.Ordinal)) dlg.InitialDirectory = current;
        if (dlg.ShowDialog() == true) box.Text = dlg.FolderName;
    }

    /// <summary>„Impordi LTT LST-failidest…” masina kaustast: taustalõimes ainult lugemine, katkestatav, kokkuvõte → kinnitus →
    /// ltt_lst.json (asendatakse sama grupi ja võimsuse read) → konfiguratsioon uuesti. Serverirežiimis keelatud.</summary>
    private async void BtnImportLst_Click(object sender, RoutedEventArgs e)
    {
        if (_machine == null) return;
        if (CutTimeImports.ServerMode(_repo))
        {
            MessageBox.Show("Serverirežiimis tulevad LTT tabelid serverist – kohalikku LST-importi ei tehta.", "LST import", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string folder = TxtLstFolder.Text.Trim();
        if (folder.Length == 0)
        {
            MessageBox.Show("LST kaust on seadmata: sisesta masina LST-failide kaust ja proovi uuesti.", "LST import", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string group = (CbTabLttGroup.Text ?? string.Empty).Trim().ToUpperInvariant();
        int power = NumberInput.TryParseInt((CbTabLttPower.Text ?? string.Empty).Trim(), out var p, "W") ? p : 0;
        var machines = group.Length > 0 && power > 0 ? new List<(string, int)> { (group, power) } : null;
        _lstCts = new CancellationTokenSource();
        BtnImportLst.IsEnabled = false;
        BtnCancelLstImport.Visibility = Visibility.Visible;
        TxtLstImportStatus.Text = $"Loen LST-faile (ainult lugemine): {folder}" + (machines != null ? $" – masin {group} {power} W" : " – kõik tuvastatud masinad");
        try
        {
            var result = await CutTimeImports.ImportLstAsync(new[] { folder }, machines, LttTable?.ColumnNames, _lstCts.Token);
            if (result is not { } r)
            {
                TxtLstImportStatus.Text = "LST import katkestati – midagi ei salvestatud.";
                return;
            }
            if (r.Table.RowCount == 0)
            {
                TxtLstImportStatus.Text = "LST-failidest ei leitud ühtegi LTT tabelit.";
                MessageBox.Show("LST-failidest ei leitud ühtegi LTT tabelit.\n\n" + CutTimeImports.LstSummary(r.Table, r.Report), "LST import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var answer = MessageBox.Show(CutTimeImports.LstSummary(r.Table, r.Report)
                    + "\n\nSalvestada kohalikku faili ConfigData\\ltt_lst.json? (Asendatakse ainult samade gruppide ja võimsuste read.)",
                "LST import", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) { TxtLstImportStatus.Text = "LST import: salvestamata (loobuti)."; return; }
            var saved = CutTimeImports.SaveLst(r.Table, _configDir);
            AppLogger.Log("LTT", $"ltt_lst.json imporditud LST-failidest ({folder}): {r.Table.RowCount} tabelit, {r.Report.ProgramsRead} programmi; failis {saved.RowCount} rida");
            await ReloadConfigAsync();
            TxtLstImportStatus.Text = $"✓ ltt_lst.json salvestatud {DateTime.Now:HH:mm:ss}: {r.Table.RowCount} tabelit, {r.Report.ProgramsRead} programmi, failis {saved.RowCount} rida.";
            UpdateLstTableInfo();
        }
        catch (Exception ex)
        {
            AppLogger.LogException("LTT", ex, "LST import (Seaded)");
            TxtLstImportStatus.Text = "LST import ebaõnnestus: " + ex.Message;
            MessageBox.Show($"LST import ebaõnnestus:\n{ex.Message}", "LST import", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnImportLst.IsEnabled = _machine != null;
            BtnCancelLstImport.Visibility = Visibility.Collapsed;
            _lstCts?.Dispose();
            _lstCts = null;
        }
    }

    private void BtnCancelLstImport_Click(object sender, RoutedEventArgs e) => _lstCts?.Cancel();

    /// <summary>Konfiguratsioon uuesti pärast kohaliku tabeli muutust: peaakna <c>ReloadConfigAsync</c> (SharedState.CuttingParameters,
    /// CutTimeCalibration, kalkulatsioon ümber) või ilma peaaknata otse hoidlast.</summary>
    private async Task ReloadConfigAsync()
    {
        if (Window.GetWindow(this) is MainWindow main) { await main.ReloadConfigAsync(); }
        else if (_repo != null)
        {
            SharedState.CuttingParameters = await _repo.LoadCuttingParametersAsync();
            SharedState.CutTimeCalibration = await _repo.LoadCutTimeCalibrationAsync();
            SharedState.RaiseSettingsChanged();
        }
        if (_repo != null)
        {
            try { _calibration = await _repo.LoadCutTimeCalibrationAsync(); }
            catch (Exception ex) { AppLogger.LogException("Seaded", ex, "cut_time_calibration.json laadimine"); }
        }
    }
}
