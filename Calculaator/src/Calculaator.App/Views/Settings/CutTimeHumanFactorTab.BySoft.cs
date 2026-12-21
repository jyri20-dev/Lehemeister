using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>Plokk 4: BySofti PAR-kaustad (settings.json), PAR-tabel (bysoft_par.json), PAR-mudel ja kalibreeringu kihid
/// (cut_time_calibration.json), lehe aeg sobitusel ja PAR-kihi täpsus (ainult lugemiseks).</summary>
public partial class CutTimeHumanFactorTab
{
    private readonly ObservableCollection<CutTimeCalibrationEntry> _calibrationRows = new();
    private readonly ObservableCollection<BySoftParRow> _parRows = new();
    private readonly ObservableCollection<BySoftParAccuracy> _parAccuracy = new();

    private static bool SameMachine(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private void ShowBySoft()
    {
        string id = _machine?.Id ?? string.Empty;
        var cal = _calibration;
        _calibrationRows.Clear();
        foreach (var e in cal?.Entries ?? new List<CutTimeCalibrationEntry>())
            if (SameMachine(e.MachineId, id)) _calibrationRows.Add(e);
        _parAccuracy.Clear();
        foreach (var a in cal?.ParAccuracy ?? new List<BySoftParAccuracy>())
            if (SameMachine(a.MachineId, id)) _parAccuracy.Add(a);
        _parRows.Clear();
        foreach (var r in cal?.Par?.Rows ?? new List<BySoftParRow>())
            if (SameMachine(r.MachineId, id)) _parRows.Add(r);
        TxtParTableInfo.Text = ParTableInfo(cal?.Par, id);

        var par = cal != null && id.Length > 0 && cal.ParModel.TryGetValue(id, out var model) ? model : null;
        TxtParKv.Text = par == null ? string.Empty : Field(par.KV);
        TxtParACorner.Text = par == null ? string.Empty : Field(par.ACorner);
        TxtParAStart.Text = par == null ? string.Empty : Field(par.AStart);
        TxtParCPierce.Text = par == null ? string.Empty : Field(par.CPierce);
        TxtParCContour.Text = par == null ? string.Empty : Field(par.CContour);
        TxtParCPart.Text = par == null ? string.Empty : Field(par.CPart);
        foreach (var box in ParModelBoxes) InputFeedback.Clear(box);
        TxtCalibrationStatus.Text = cal == null ? "cut_time_calibration.json puudub või on vigane – kihte ei saa muuta." : $"{_calibrationRows.Count} kihti masinal {id}.";
        TxtParSaveStatus.Text = string.Empty;
        TxtSheetTimeS.Text = cal != null && id.Length > 0 && cal.SheetTimeS.TryGetValue(id, out var sheetTime) ? Fmt(sheetTime) + " s" : "–";
        ShowSheetTimeWarning();
    }

    private static string ParTableInfo(BySoftParTable? par, string id)
    {
        if (par == null) return "PAR-vahemälu (bysoft_par.json) puudub: allikas „bysoft_par” ei kehti, kuni fail on loetud („Loe PAR-id”).";
        int rows = par.Rows.Count(r => SameMachine(r.MachineId, id));
        int rules = par.Rules.Count(r => SameMachine(r.MachineId, id));
        var source = par.Sources.FirstOrDefault(s => SameMachine(s.MachineId, id));
        return rows == 0
            ? $"PAR-vahemälus pole masina {id} ridu (kokku {par.Rows.Count} rida, sõrmejälg {par.Fingerprint})."
            : $"{rows} rida, {rules} reeglistiku rida{(source != null ? $", loetud {source.Imported} ({source.FilesUsed} faili)" : "")}; sõrmejälg {par.Fingerprint}.";
    }

    private TextBox[] ParModelBoxes => new[] { TxtParKv, TxtParACorner, TxtParAStart, TxtParCPierce, TxtParCContour, TxtParCPart };

    /// <summary>Hoiatus: masina lehe tsükkel (human_factor.json machine_side.sheet_cycle_s) erineb kalibreeringu sheet_time_s-ist.</summary>
    private void ShowSheetTimeWarning()
    {
        TxtSheetTimeWarning.Text = string.Empty;
        if (_machine == null || _calibration == null || !_calibration.SheetTimeS.TryGetValue(_machine.Id, out var sheetTime)) return;
        if (!Core.Common.NumberInput.TryParse(TxtSheetCycleS.Text, out double cycle, "s")) return;
        if (Math.Abs(cycle - sheetTime) > 0.5)
            TxtSheetTimeWarning.Text = $"Hoiatus: masina lehe tsükkel {Fmt(cycle)} s (plokk 5) erineb kalibreeringu sobitusel kasutatud lehe ajast {Fmt(sheetTime)} s – kalibreering ja masinaaeg ei ole kooskõlas.";
    }

    // ── Kaustad ──────────────────────────────────────────────────────────────

    private void BtnBrowseParFolder_Click(object sender, RoutedEventArgs e) => BrowseFolder(TxtParFolder, "Vali BySofti PAR-failide kaust");
    private void BtnBrowseRuleFolder_Click(object sender, RoutedEventArgs e) => BrowseFolder(TxtRuleFolder, "Vali BySofti reeglistike kaust (CuttingRuleSets)");

    // ── Loe PAR-id ───────────────────────────────────────────────────────────

    private CancellationTokenSource? _parCts;

    /// <summary>„Loe PAR-id”: masina PAR-kaust ja reeglistike kaust taustalõimes (ainult lugemine), kokkuvõte → kinnitus →
    /// PAR-vahemälus asendatakse selle masina read (teised jäävad) → salvestus varukoopiaga → kalibreering uuesti.</summary>
    private async void BtnReadPar_Click(object sender, RoutedEventArgs e)
    {
        if (_machine == null || _repo == null) return;
        string parFolder = TxtParFolder.Text.Trim(), ruleFolder = TxtRuleFolder.Text.Trim();
        if (parFolder.Length == 0 || ruleFolder.Length == 0)
        {
            MessageBox.Show("PAR-kaust ja reeglistike kaust peavad olema seatud.", "Loe PAR-id", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _parCts = new CancellationTokenSource();
        BtnReadPar.IsEnabled = false;
        BtnCancelPar.Visibility = Visibility.Visible;
        TxtParStatus.Text = $"Loen PAR-faile (ainult lugemine): {parFolder}";
        try
        {
            var result = await CutTimeImports.ImportParAsync(_machine.Id, parFolder, ruleFolder, _parCts.Token);
            if (result is not { } r)
            {
                TxtParStatus.Text = "PAR-ide lugemine katkestati – midagi ei salvestatud.";
                return;
            }
            if (r.Report.RowCount == 0)
            {
                TxtParStatus.Text = "PAR-kaustast ei loetud ühtegi rida.";
                MessageBox.Show("PAR-kaustast ei loetud ühtegi rida.\n\n" + CutTimeImports.ParSummary(r.Report), "Loe PAR-id", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var answer = MessageBox.Show(CutTimeImports.ParSummary(r.Report) + $"\n\nAsendada PAR-vahemälus masina {_machine.Id} read? (Teiste masinate read jäävad.)",
                "Loe PAR-id", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) { TxtParStatus.Text = "PAR-id loetud, salvestamata (loobuti)."; return; }
            var existing = await _repo.LoadBySoftParAsync() ?? new BySoftParTable();
            existing.ReplaceMachine(_machine.Id, r.Table);
            existing.Generated = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            await _repo.SaveBySoftParAsync(existing);
            AppLogger.Log("Seaded", $"bysoft_par.json: masina {_machine.Id} read loetud ({r.Report.RowCount} rida, {r.Report.RuleCount} reeglit) kaustast {parFolder}");
            await ReloadConfigAsync();
            ShowBySoft();
            TxtParStatus.Text = $"✓ PAR-vahemälu salvestatud {DateTime.Now:HH:mm:ss}: {r.Report.RowCount} rida, {r.Report.RuleCount} reeglistiku rida.";
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Loe PAR-id");
            TxtParStatus.Text = "PAR-ide lugemine ebaõnnestus: " + ex.Message;
            MessageBox.Show($"PAR-ide lugemine ebaõnnestus:\n{ex.Message}", "Loe PAR-id", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnReadPar.IsEnabled = _machine != null;
            BtnCancelPar.Visibility = Visibility.Collapsed;
            _parCts?.Dispose();
            _parCts = null;
        }
    }

    private void BtnCancelPar_Click(object sender, RoutedEventArgs e) => _parCts?.Cancel();

    // ── PAR-tabel ────────────────────────────────────────────────────────────

    private async void BtnSaveParTable_Click(object sender, RoutedEventArgs e)
    {
        try { await SaveParTableAsync(); }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "PAR-tabeli salvestamine");
            Status(TxtParSaveStatus, false, "Viga: " + ex.Message);
        }
    }

    /// <summary>„Salvesta PAR-tabel”: kiirus &gt; 0 ja torge ≥ 0 masina ridadel → bysoft_par.json (atomaarne, varukoopia) → uuesti laadimine.</summary>
    public async Task<bool> SaveParTableAsync()
    {
        if (_repo == null || _calibration?.Par is not { } par) { Status(TxtParSaveStatus, false, "PAR-vahemälu puudub."); return false; }
        GridParRows.CommitEdit(DataGridEditingUnit.Row, true);
        var bad = _parRows.Where(r => !(r.SpeedMmMin > 0) || !(r.PierceS >= 0) || !double.IsFinite(r.SpeedMmMin) || !double.IsFinite(r.PierceS)).ToList();
        if (bad.Count > 0)
        {
            Status(TxtParSaveStatus, false, $"Ei salvestatud: {bad.Count} real peab kiirus olema > 0 mm/min ja torge ≥ 0 s (nt {bad[0].Family} {bad[0].Gas} {Fmt(bad[0].ThicknessMm)} mm S{bad[0].Set}).");
            return false;
        }
        await _repo.SaveBySoftParAsync(par);
        await ReloadConfigAsync();
        ShowBySoft();
        Status(TxtParSaveStatus, true, $"✓ PAR-tabel salvestatud {DateTime.Now:HH:mm:ss} (varukoopia)");
        AppLogger.Log("Seaded", $"bysoft_par.json salvestatud Seadetest (masin {_machine?.Id}, sõrmejälg {par.Fingerprint})");
        return true;
    }

    // ── Kalibreering ─────────────────────────────────────────────────────────

    private async void BtnSaveCalibration_Click(object sender, RoutedEventArgs e)
    {
        try { await SaveCalibrationAsync(); }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Kalibreeringu salvestamine");
            Status(TxtCalibrationStatus, false, "Viga: " + ex.Message);
        }
    }

    /// <summary>PAR-mudeli väljad: kõik tühjad = mudel puudub (null, korras); muidu kõik kuus vahemikus (ptk 1.4.3).</summary>
    internal bool TryReadParModel(out BySoftParParams? model)
    {
        model = null;
        var boxes = ParModelBoxes;
        if (boxes.All(b => b.Text.Trim().Length == 0))
        {
            foreach (var b in boxes) InputFeedback.Clear(b);
            return true;
        }
        bool ok = MachineTimeFields.Range(TxtParKv, "k_v", 0.3, 3, "", out double kv)
                & MachineTimeFields.Range(TxtParACorner, "a_corner", 0.1, 100, "m/s²", out double aCorner)
                & MachineTimeFields.Range(TxtParAStart, "a_start", 0.1, 100, "m/s²", out double aStart)
                & MachineTimeFields.Range(TxtParCPierce, "c_pierce", 0, 10, "s", out double cPierce)
                & MachineTimeFields.Range(TxtParCContour, "c_contour", 0, 10, "s", out double cContour)
                & MachineTimeFields.Range(TxtParCPart, "c_part", 0, 60, "s", out double cPart);
        if (!ok) return false;
        model = new BySoftParParams { KV = kv, ACorner = aCorner, AStart = aStart, CPierce = cPierce, CContour = cContour, CPart = cPart };
        // 2.7.17 (nc): augureeglite tõlgendust (rule_o2_source / rule_upper_bound / rule_diameter) vahekaardil ei ole – see jääb masina
        // olemasolevast mudelist, muidu oleks pärast salvestamist mälus koodi vaikeväärtus ka siis, kui failis on teine valik.
        if (_machine != null && _calibration?.ParModel != null && _calibration.ParModel.TryGetValue(_machine.Id, out var current) && current != null)
        {
            model.RuleO2Source = current.RuleO2Source;
            model.RuleUpperBound = current.RuleUpperBound;
            model.RuleDiameter = current.RuleDiameter;
        }
        return true;
    }

    /// <summary>„Salvesta kalibreering”: kihid (v &gt; 0, ajad ≥ 0) ja PAR-mudel → cut_time_calibration.json (tundmatud võtmed jäävad,
    /// atomaarne, varukoopia) → SharedState.CutTimeCalibration uuesti → kalkulatsioon ümber.</summary>
    public async Task<bool> SaveCalibrationAsync()
    {
        if (_repo == null || _machine == null) return false;
        if (_calibration == null) { Status(TxtCalibrationStatus, false, "cut_time_calibration.json puudub või on vigane."); return false; }
        GridCalibration.CommitEdit(DataGridEditingUnit.Row, true);
        var bad = _calibrationRows.Where(r => !(r.CutSpeedMmMin > 0) || !(r.PierceTimeSec >= 0) || !(r.PartTimeSec >= 0)
                                              || !double.IsFinite(r.CutSpeedMmMin + r.PierceTimeSec + r.PartTimeSec)).ToList();
        if (bad.Count > 0)
        {
            Status(TxtCalibrationStatus, false, $"Ei salvestatud: {bad.Count} kihil peab kiirus olema > 0 mm/min ja ajad ≥ 0 s (nt {bad[0].Family} {bad[0].Gas} {Fmt(bad[0].ThicknessMm)} mm).");
            return false;
        }
        var duplicates = _calibrationRows.GroupBy(r => (r.Family.Trim().ToLowerInvariant(), r.Gas.Trim().ToUpperInvariant(), Math.Round(r.ThicknessMm, 3)))
            .Where(g => g.Count() > 1).Select(g => $"{g.Key.Item1} {g.Key.Item2} {Fmt(g.Key.Item3)} mm").ToList();
        if (duplicates.Count > 0)
        {
            Status(TxtCalibrationStatus, false, "Ei salvestatud: kiht kordub – " + string.Join(", ", duplicates));
            return false;
        }
        if (!TryReadParModel(out var model))
        {
            Status(TxtCalibrationStatus, false, "Paranda punasega märgitud PAR-mudeli väljad – midagi ei salvestatud.");
            return false;
        }
        if (model == null) _calibration.ParModel.Remove(_machine.Id);
        else _calibration.ParModel[_machine.Id] = model;
        await _repo.SaveCutTimeCalibrationAsync(_calibration);
        await ReloadConfigAsync();
        ShowBySoft();
        Status(TxtCalibrationStatus, true, $"✓ Kalibreering salvestatud {DateTime.Now:HH:mm:ss}: {_calibrationRows.Count} kihti, PAR-mudel {(model == null ? "puudub" : "olemas")} (varukoopia)");
        AppLogger.Log("Seaded", $"cut_time_calibration.json salvestatud Seadetest (masin {_machine.Id}, {_calibrationRows.Count} kihti)");
        return true;
    }

    private async void BtnRestoreShippedCalibration_Click(object sender, RoutedEventArgs e)
    {
        if (_machine == null) return;
        var answer = MessageBox.Show(
            $"Taastada tarnitud kalibreering (ConfigDefaults\\cut_time_calibration.json)?\n\nJah = ainult masina {_machine.Name} kirjed, PAR-mudel ja lehe aeg\nEi = terve fail (kõigi masinate kihid, PAR-mudelid, täpsustabel)\n\nVana fail jääb varukoopiaks; kohalik PAR-vahemälu jääb alles.",
            "Taasta tarnitud kalibreering", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.Cancel) return;
        try
        {
            bool ok = await RestoreShippedCalibrationAsync(wholeFile: answer == MessageBoxResult.No);
            if (!ok) MessageBox.Show("Tarnitud kalibreerimistabelit (ConfigDefaults) ei leitud.", "Taasta tarnitud kalibreering", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Tarnitud kalibreeringu taastamine");
            Status(TxtCalibrationStatus, false, "Viga: " + ex.Message);
        }
    }

    /// <summary>„Taasta tarnitud”: ConfigDefaults\cut_time_calibration.json → ühe masina kirjed (+ PAR-mudel, sheet_time_s, täpsus) või terve fail.</summary>
    public async Task<bool> RestoreShippedCalibrationAsync(bool wholeFile)
    {
        if (_repo == null || _machine == null) return false;
        string dir = ConfigUpgrade.DefaultsDir;
        if (!Directory.Exists(dir)) return false;
        var shipped = await new SettingsRepository(dir).LoadCutTimeCalibrationAsync();
        if (shipped == null) return false;
        var cal = _calibration ?? new CutTimeCalibration();
        string id = _machine.Id;
        if (wholeFile)
        {
            cal.Entries = shipped.Entries.ToList();
            cal.ParModel = new Dictionary<string, BySoftParParams>(shipped.ParModel, StringComparer.OrdinalIgnoreCase);
            cal.SheetTimeS = new Dictionary<string, double>(shipped.SheetTimeS, StringComparer.OrdinalIgnoreCase);
            cal.ParAccuracy = shipped.ParAccuracy.ToList();
            cal.ProvenanceByMachine = new Dictionary<string, CutTimeMachineProvenance>(shipped.ProvenanceByMachine, StringComparer.OrdinalIgnoreCase);
            if (cal.MaterialRules.Count == 0) cal.MaterialRules = shipped.MaterialRules.ToList();
        }
        else
        {
            cal.Entries.RemoveAll(x => SameMachine(x.MachineId, id));
            cal.Entries.AddRange(shipped.Entries.Where(x => SameMachine(x.MachineId, id)));
            if (shipped.ParModel.TryGetValue(id, out var pm)) cal.ParModel[id] = pm; else cal.ParModel.Remove(id);
            if (shipped.SheetTimeS.TryGetValue(id, out var st)) cal.SheetTimeS[id] = st; else cal.SheetTimeS.Remove(id);
            cal.ParAccuracy.RemoveAll(x => SameMachine(x.MachineId, id));
            cal.ParAccuracy.AddRange(shipped.ParAccuracy.Where(x => SameMachine(x.MachineId, id)));
            if (shipped.ProvenanceByMachine.TryGetValue(id, out var prov)) cal.ProvenanceByMachine[id] = prov;
        }
        _calibration = cal;
        await _repo.SaveCutTimeCalibrationAsync(cal);
        await ReloadConfigAsync();
        ShowBySoft();
        Status(TxtCalibrationStatus, true, $"✓ Tarnitud kalibreering taastatud {DateTime.Now:HH:mm:ss} ({(wholeFile ? "terve fail" : "masin " + id)})");
        AppLogger.Log("Seaded", $"cut_time_calibration.json: tarnitud kirjed taastatud ({(wholeFile ? "terve fail" : id)})");
        return true;
    }

    private async void BtnImportCalibration_Click(object sender, RoutedEventArgs e)
    {
        if (_machine == null) return;
        var dlg = new OpenFileDialog { Title = "Impordi kalibreering", Filter = "Kalibreerimistabel (*.json)|*.json|Kõik failid (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            string error = await ImportCalibrationAsync(dlg.FileName);
            if (error.Length > 0) MessageBox.Show("Kalibreeringut ei imporditud:\n" + error, "Impordi kalibreering", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, $"Kalibreeringu import: {dlg.FileName}");
            MessageBox.Show("Import ebaõnnestus:\n" + ex.Message, "Impordi kalibreering", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>„Impordi kalibreering…”: JSON-failist valitud masina kirjed (machine_id sama, kihid unikaalsed) asendavad praegused;
    /// PAR-mudel ja lehe aeg kaasa, kui failis on. Tagastab vea teksti (tühi = imporditud).</summary>
    public async Task<string> ImportCalibrationAsync(string path)
    {
        if (_repo == null || _machine == null) return "masin valimata";
        string id = _machine.Id;
        CutTimeCalibration imported;
        try { imported = CutTimeModel.Parse(await File.ReadAllTextAsync(path)); }
        catch (Exception ex) { return "faili ei saa lugeda: " + ex.Message; }
        var entries = imported.Entries.Where(x => SameMachine(x.MachineId, id)).ToList();
        if (entries.Count == 0)
            return $"failis pole masina {id} kirjeid (machine_id peab olema {id}; failis: {string.Join(", ", imported.Entries.Select(x => x.MachineId).Distinct())})";
        var duplicates = entries.GroupBy(x => (x.Family.Trim().ToLowerInvariant(), x.Gas.Trim().ToUpperInvariant(), Math.Round(x.ThicknessMm, 3))).Where(g => g.Count() > 1).ToList();
        if (duplicates.Count > 0)
            return "kihid ei ole unikaalsed: " + string.Join(", ", duplicates.Select(g => $"{g.Key.Item1} {g.Key.Item2} {Fmt(g.Key.Item3)} mm"));
        if (entries.Any(x => !(x.CutSpeedMmMin > 0) || x.PierceTimeSec < 0 || x.PartTimeSec < 0))
            return "kihil peab kiirus olema > 0 ja ajad ≥ 0";
        var cal = _calibration ?? new CutTimeCalibration();
        cal.Entries.RemoveAll(x => SameMachine(x.MachineId, id));
        cal.Entries.AddRange(entries);
        if (imported.ParModel.TryGetValue(id, out var pm)) cal.ParModel[id] = pm;
        if (imported.SheetTimeS.TryGetValue(id, out var st)) cal.SheetTimeS[id] = st;
        if (cal.MaterialRules.Count == 0) cal.MaterialRules = imported.MaterialRules.ToList();
        _calibration = cal;
        await _repo.SaveCutTimeCalibrationAsync(cal);
        await ReloadConfigAsync();
        ShowBySoft();
        Status(TxtCalibrationStatus, true, $"✓ Kalibreering imporditud {DateTime.Now:HH:mm:ss}: {entries.Count} kihti failist {Path.GetFileName(path)}");
        AppLogger.Log("Seaded", $"cut_time_calibration.json: masina {id} kirjed imporditud failist {path} ({entries.Count} kihti)");
        return string.Empty;
    }
}
