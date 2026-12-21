using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>Plokid 5–8 ja 10: human_factor.json (masinapoolne aeg, tegevused, tingimused, kaaluklassid, lehtede hinnang, hind,
/// lõppkontroll), legacy-masina bänner ja „Vaheta kaalupõhisele”, kinnitus, eksport ja import.</summary>
public partial class CutTimeHumanFactorTab
{
    private readonly ObservableCollection<HumanFactorThicknessStep> _cleanSteps = new();
    private readonly ObservableCollection<HumanFactorCondition> _conditions = new();
    private readonly ObservableCollection<HumanFactorClass> _sheetClasses = new();
    private readonly ObservableCollection<HumanFactorClass> _partClasses = new();
    private readonly ObservableCollection<HumanFactorUtilizationStep> _utilization = new();
    private readonly ObservableCollection<HumanFactorDefaultSheet> _defaultSheets = new();
    private readonly ObservableCollection<HumanFactorFilenamePattern> _patterns = new();
    /// <summary>Laadimisel näidatud legacy-väärtused (muutuse korral kirjutatakse ka machines.json handling_*).</summary>
    private string _legacyShown = string.Empty;

    private static readonly string[] AlsoShowKeys = { "machine", "gas", "cut_source", "sheet_format", "quantity", "heavy_parts" };

    private IEnumerable<(string Key, CheckBox Box)> RequireBoxes => new[] { ("machine", ChkReqMachine), ("gas", ChkReqGas), ("quantity", ChkReqQuantity) };
    private IEnumerable<(string Key, CheckBox Box)> AlsoShowBoxes => new[]
    {
        ("machine", ChkShowMachine), ("gas", ChkShowGas), ("cut_source", ChkShowCutSource), ("sheet_format", ChkShowSheetFormat),
        ("quantity", ChkShowQuantity), ("heavy_parts", ChkShowHeavyParts),
    };

    // ── Näitamine ────────────────────────────────────────────────────────────

    /// <summary>Üldised human_factor.json väljad: hind, lõppkontroll, lehtede hinnang (üldine osa), kinnitus.</summary>
    private void ShowGlobalHumanFactor()
    {
        _loading++;
        try
        {
            var hf = _hf;
            bool has = hf != null;
            foreach (var c in new Control[] { BtnSaveHumanFactor, BtnConfirmHumanFactor, BtnExportHumanFactor, BtnImportHumanFactor }) c.IsEnabled = has || ReferenceEquals(c, BtnImportHumanFactor);
            var pricing = hf?.Pricing ?? new HumanFactorPricing();
            TxtOperatorFactorPct.Text = Field(pricing.OperatorFactorPct);
            ChkBlockingToMachineRate.IsChecked = pricing.BlockingToMachineRate;
            ChkCountPersons.IsChecked = pricing.CountPersons;
            var fc = hf?.FinalCheck ?? new HumanFactorFinalCheck();
            SelectTag(CbFinalCheckMode, fc.Mode);
            foreach (var (key, box) in RequireBoxes) box.IsChecked = fc.Require.Any(r => string.Equals(r?.Trim(), key, StringComparison.OrdinalIgnoreCase));
            foreach (var (key, box) in AlsoShowBoxes) box.IsChecked = fc.AlsoShow.Any(r => string.Equals(r?.Trim(), key, StringComparison.OrdinalIgnoreCase));
            ChkShowLegacyTime.IsChecked = fc.ShowLegacyTime;
            _patterns.Clear();
            foreach (var p in fc.FilenamePatterns ?? new List<HumanFactorFilenamePattern>()) _patterns.Add(new HumanFactorFilenamePattern { Regex = p.Regex, Kind = p.Kind });
            var est = hf?.Estimate ?? new HumanFactorEstimate();
            SelectTag(CbSheetCountMode, est.SheetCountMode ?? HumanFactorEstimate.ModeCeil);
            TxtDefaultSheet.Text = est.DefaultSheet ?? "3000x1500";
            ChkBboxCheck.IsChecked = est.BboxCheck ?? true;
            _utilization.Clear();
            foreach (var u in est.UtilizationByThickness ?? HumanFactorEstimate.DefaultUtilizationByThickness())
                _utilization.Add(new HumanFactorUtilizationStep { MaxMm = u.MaxMm, Pct = u.Pct });
            TxtHfUpdated.Text = hf == null ? "human_factor.json laadimata."
                : hf.IsConfirmed ? $"Ajad kinnitatud: {hf.UpdatedBy}, {hf.Updated}." : $"Ajad kinnitamata (hinnangud; viimati muudetud {hf.Updated}) – Monitori xlsx-i kaalupõhist inimfaktorit ei lisata enne kinnitust.";
            foreach (var c in new Control[] { TxtOperatorFactorPct, TxtDefaultSheet }) InputFeedback.Clear(c);
        }
        finally { _loading--; }
    }

    private void ShowMachineSide()
    {
        _loading++;
        try
        {
            var m = _machine;
            var eff = m != null && _hf != null ? _hf.EffectiveFor(m.Id) : null;
            var side = eff?.MachineSide ?? new HumanFactorMachineSide();
            TxtSheetCycleS.Text = Field(side.SheetCycleS ?? 0);
            TxtBetweenPartsS.Text = Field(side.BetweenPartsS ?? 0);
            SelectTag(CbPalletChanger, side.PalletChanger switch { true => "true", false => "false", _ => "null" });
            ChkAutoLoader.IsChecked = side.AutoLoader == true;
            ChkSheetCycleWithManualLoad.IsChecked = side.SheetCycleWithManualLoad == true;
            foreach (var c in new Control[] { TxtSheetCycleS, TxtBetweenPartsS }) InputFeedback.Clear(c);
            UpdateMachineSideHints();
        }
        finally { _loading--; }
    }

    private void UpdateMachineSideHints()
    {
        var m = _machine;
        var hints = new List<string>();
        if (m != null && string.Equals(m.Id, "gaas", StringComparison.OrdinalIgnoreCase))
            hints.Add("Gaas: V09 aeg paletivahetust ei sisalda (0 s); TruTops Calculate'i mall 30 s (K8) on käsitsi valitav.");
        if (m != null && _hf != null && _hf.LegacyFor(m) is { PalletChangeMin: > 0 } legacy)
            hints.Add($"Lehe tsükkel ei rakendu – paletivahetus {Fmt(legacy.PalletChangeMin)} min on legacy-inimfaktoris (topelt ei arvestata).");
        TxtSheetCycleHint.Text = string.Join(" ", hints);
        TxtPalletWarning.Text = TagOf(CbPalletChanger) == "null"
            ? "Hoiatus: paletivahetaja on teadmata – käitub nagu „ei” (käsitsi laadimine blokeerib masinat, lehe tsükkel 0)." : string.Empty;
        ShowSheetTimeWarning();
    }

    /// <summary>Masina režiim, legacy-bänner, masina erandi lüliti ja jaotised (tegevused, tingimused, klassid).</summary>
    private void ShowHumanFactorMachine()
    {
        _loading++;
        try
        {
            var m = _machine;
            var hf = _hf;
            var block = m != null ? hf?.BlockFor(m.Id) : null;
            bool legacy = m != null && hf != null && hf.IsLegacyFor(m);
            TxtHfMode.Text = m == null || hf == null ? "–" : legacy ? "legacy (2.7.15 valem)" : "weighted (kaalupõhine)";
            LegacyBanner.Visibility = legacy ? Visibility.Visible : Visibility.Collapsed;
            var values = legacy ? hf!.LegacyFor(m) ?? new HumanFactorLegacy() : new HumanFactorLegacy();
            TxtLegacySheetLoad.Text = Field(values.SheetLoadMin);
            TxtLegacySheetUnload.Text = Field(values.SheetUnloadMin);
            TxtLegacyTableClean.Text = Field(values.TableCleanMin);
            TxtLegacyPalletChange.Text = Field(values.PalletChangeMin);
            TxtLegacyPerPart.Text = Field(values.PerPartS);
            _legacyShown = LegacyKey(values);
            foreach (var c in new Control[] { TxtLegacySheetLoad, TxtLegacySheetUnload, TxtLegacyTableClean, TxtLegacyPalletChange, TxtLegacyPerPart }) InputFeedback.Clear(c);
            var paths = hf != null && m != null ? HumanFactorEditing.OverridePaths(hf, m.Id) : new List<string>();
            ChkHfMachineOverride.IsEnabled = m != null && hf != null;
            ChkHfMachineOverride.IsChecked = paths.Count > 0;
            TxtHfOverridePaths.Text = m == null ? string.Empty
                : paths.Count == 0 ? $"Masinal {m.Id} erandeid ei ole: kehtib üldine seadistus."
                : $"Masina {m.Id} erandid: {string.Join(", ", paths)}.";
            ShowHfSections();
        }
        finally { _loading--; }
    }

    private static string LegacyKey(HumanFactorLegacy v) => JsonSerializer.Serialize(v);

    /// <summary>Tegevused, tingimused ja klassid: masina erand sees → masina tegelik seadistus (EffectiveFor), muidu üldine.</summary>
    private void ShowHfSections()
    {
        _loading++;
        try
        {
            var hf = _hf;
            var source = hf == null ? new HumanFactorConfig()
                : ChkHfMachineOverride.IsChecked == true && _machine != null ? hf.EffectiveFor(_machine.Id).Clone() : hf.Clone();
            var a = source.Activities ?? new HumanFactorActivities();
            ChkActSheetSearch.IsChecked = a.SheetSearch.Enabled;
            TxtActSheetSearchMin.Text = Field(a.SheetSearch.MinPerSheetType ?? 5.0);
            ChkActSheetPrepare.IsChecked = a.SheetPrepare.Enabled;
            TxtActSheetPrepareMin.Text = Field(a.SheetPrepare.MinPerSheet ?? 0.5);
            ChkActSheetLoad.IsChecked = a.SheetLoad.Enabled;
            ChkActSheetUnload.IsChecked = a.SheetUnload.Enabled;
            SelectTag(CbActUnloadMode, a.SheetUnload.UnloadMode ?? HumanFactorActivity.UnloadPickOnPallet);
            ChkActSkeletonRemove.IsChecked = a.SkeletonRemove.Enabled;
            ChkActTableClean.IsChecked = a.TableClean.Enabled;
            _cleanSteps.Clear();
            foreach (var s in a.TableClean.ByThickness ?? new List<HumanFactorThicknessStep>()) _cleanSteps.Add(new HumanFactorThicknessStep { MaxMm = s.MaxMm, MinPerSheet = s.MinPerSheet });
            TxtActDeepCleanMin.Text = Field(a.TableClean.DeepCleanMin ?? 0);
            TxtActDeepCleanEvery.Text = (a.TableClean.DeepCleanEverySheets ?? 0).ToString(CultureInfo.InvariantCulture);
            ChkActPartHandling.IsChecked = a.PartHandling.Enabled;
            TxtActExtraSPerPart.Text = Field(a.PartHandling.ExtraSPerPart ?? 0);
            ChkActMicrojointBreak.IsChecked = a.MicrojointBreak.Enabled;
            TxtActMicrojointS.Text = Field(a.MicrojointBreak.SPerMicrojoint ?? 1.0);
            ChkActLiftSetup.IsChecked = a.LiftSetup.Enabled;
            TxtActLiftSetupMin.Text = Field(a.LiftSetup.MinPerJob ?? 3.0);
            ChkActPartSort.IsChecked = a.PartSort.Enabled;
            TxtActPartSortS.Text = Field(a.PartSort.SPerPartTypePerSheet ?? 0);
            _conditions.Clear();
            foreach (var c in source.Conditions ?? new List<HumanFactorCondition>()) _conditions.Add(c);
            _sheetClasses.Clear();
            foreach (var c in source.SheetClasses ?? new List<HumanFactorClass>()) _sheetClasses.Add(c);
            _partClasses.Clear();
            foreach (var c in source.PartClasses ?? new List<HumanFactorClass>()) _partClasses.Add(c);
            FillHeavyClassCombo();
            foreach (var c in new Control[] { TxtActSheetSearchMin, TxtActSheetPrepareMin, TxtActDeepCleanMin, TxtActDeepCleanEvery, TxtActExtraSPerPart, TxtActMicrojointS, TxtActLiftSetupMin, TxtActPartSortS })
                InputFeedback.Clear(c);
        }
        finally { _loading--; }
    }

    private void FillHeavyClassCombo()
    {
        string keep = CbHeavyPartClass.SelectedItem as string ?? _hf?.FinalCheck?.HeavyPartWarnClass ?? "P3";
        var ids = _partClasses.Select(c => c.Id).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (!ids.Contains(keep)) ids.Add(keep);
        CbHeavyPartClass.ItemsSource = ids;
        CbHeavyPartClass.SelectedItem = keep;
    }

    private void ShowDefaultSheets()
    {
        _loading++;
        try
        {
            _defaultSheets.Clear();
            var block = _machine != null ? _hf?.BlockFor(_machine.Id) : null;
            foreach (var s in block?.Estimate?.DefaultSheets ?? new List<HumanFactorDefaultSheet>())
                _defaultSheets.Add(new HumanFactorDefaultSheet { MaxMm = s.MaxMm, W = s.W, H = s.H });
        }
        finally { _loading--; }
    }

    private void ChkHfMachineOverride_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading > 0 || !_initialized) return;
        ShowHfSections();
        RecalculateSample();
    }

    private void OnHumanFactorChanged(object sender, RoutedEventArgs e)
    {
        if (_loading > 0 || !_initialized) return;
        if (ReferenceEquals(sender, CbPalletChanger) || ReferenceEquals(sender, TxtSheetCycleS)) UpdateMachineSideHints();
        RecalculateSample();
    }

    // ── Tabelite read ────────────────────────────────────────────────────────

    private void BtnStepAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridTableCleanSteps, _cleanSteps, new HumanFactorThicknessStep { MaxMm = null, MinPerSheet = 1.0 });
    private void BtnStepRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridTableCleanSteps, _cleanSteps);
    private void BtnConditionAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridConditions, _conditions, new HumanFactorCondition { Activity = HumanFactorActivities.PartHandlingKey, Factor = 1.0 });
    private void BtnConditionRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridConditions, _conditions);
    private void BtnSheetClassAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridSheetClasses, _sheetClasses, new HumanFactorClass { Id = $"S{_sheetClasses.Count}", Label = "uus", MaxKg = null, Persons = 1, Min = 1.0 });
    private void BtnSheetClassRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridSheetClasses, _sheetClasses);
    private void BtnPartClassAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridPartClasses, _partClasses, new HumanFactorClass { Id = $"P{_partClasses.Count}", Label = "uus", MaxKg = null, Persons = 1, S = 3 });
    private void BtnPartClassRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridPartClasses, _partClasses);
    private void BtnUtilAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridUtilization, _utilization, new HumanFactorUtilizationStep { MaxMm = null, Pct = 50 });
    private void BtnUtilRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridUtilization, _utilization);
    private void BtnDefaultSheetAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridDefaultSheets, _defaultSheets, new HumanFactorDefaultSheet { MaxMm = null, W = 3000, H = 1500 });
    private void BtnDefaultSheetRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridDefaultSheets, _defaultSheets);
    private void BtnPatternAdd_Click(object sender, RoutedEventArgs e) => AddRow(GridFilenamePatterns, _patterns, new HumanFactorFilenamePattern { Regex = "(?<t>\\d+(?:[.,]\\d+)?)\\s*mm", Kind = "thickness" });
    private void BtnPatternRemove_Click(object sender, RoutedEventArgs e) => RemoveRow(GridFilenamePatterns, _patterns);

    // ── Lugemine ─────────────────────────────────────────────────────────────

    private static bool Num(TextBox box, string label, double min, double max, string unit, bool mark, List<string> errors, out double value)
    {
        bool ok = MachineTimeFields.TryParseInRange(box.Text, min, max, out value, unit.Length == 0 ? Array.Empty<string>() : new[] { unit });
        if (mark) InputFeedback.Show(box, ok, MachineTimeFields.RangeMessage(label, min, max, unit));
        if (!ok) errors.Add(MachineTimeFields.RangeMessage(label, min, max, unit));
        return ok;
    }

    private static bool Int(TextBox box, string label, int min, int max, bool mark, List<string> errors, out int value)
    {
        bool ok = MachineTimeFields.TryParseIntInRange(box.Text, min, max, out value);
        string message = $"{label} peab olema täisarv {min}…{max}.";
        if (mark) InputFeedback.Show(box, ok, message);
        if (!ok) errors.Add(message);
        return ok;
    }

    /// <summary>Loeb plokkide 5–8 ja 10 väljad koopiasse laetud seadistusest. <paramref name="mark"/> = vigased väljad punaseks (salvestus);
    /// näidisarvutus loeb ilma märkimata. Tagastab false, kui mõni väli või tabel on vigane (<paramref name="errors"/>).</summary>
    internal bool TryBuildHumanFactor(bool mark, out HumanFactorConfig cfg, out List<string> errors)
    {
        errors = new List<string>();
        cfg = (_hf ?? HumanFactorConfig.Defaults()).Clone();
        foreach (var grid in new[] { GridTableCleanSteps, GridConditions, GridSheetClasses, GridPartClasses, GridUtilization, GridDefaultSheets, GridFilenamePatterns })
            if (mark) grid.CommitEdit(DataGridEditingUnit.Row, true);
        bool ok = true;
        var m = _machine;

        // Plokk 5: masina machine_side (masina plokk, kõik viis välja selgelt).
        if (m != null)
        {
            ok &= Num(TxtSheetCycleS, "Lehe tsükkel", 0, 600, "s", mark, errors, out double cycle);
            ok &= Num(TxtBetweenPartsS, "Detailidevaheline aeg", 0, 60, "s", mark, errors, out double between);
            var block = cfg.BlockFor(m.Id);
            if (block == null) cfg.Machines[m.Id] = block = new HumanFactorMachineBlock();
            block.MachineSide ??= new HumanFactorMachineSide();
            block.MachineSide.SheetCycleS = cycle;
            block.MachineSide.BetweenPartsS = between;
            block.MachineSide.PalletChanger = TagOf(CbPalletChanger) switch { "true" => true, "false" => false, _ => null };
            block.MachineSide.AutoLoader = ChkAutoLoader.IsChecked == true;
            block.MachineSide.SheetCycleWithManualLoad = ChkSheetCycleWithManualLoad.IsChecked == true;

            // Legacy-väärtused (bänner): ainult legacy-režiimis masinal.
            if (LegacyBanner.Visibility == Visibility.Visible && cfg.IsLegacy(m.Id))
            {
                var legacy = new HumanFactorLegacy();
                ok &= Num(TxtLegacySheetLoad, "Lehe pealepanek", 0, 600, "min", mark, errors, out double l1);
                ok &= Num(TxtLegacySheetUnload, "Mahavõtt + restvõre", 0, 600, "min", mark, errors, out double l2);
                ok &= Num(TxtLegacyTableClean, "Laua puhastus", 0, 600, "min", mark, errors, out double l3);
                ok &= Num(TxtLegacyPalletChange, "Paleti/laua vahetus", 0, 600, "min", mark, errors, out double l4);
                ok &= Num(TxtLegacyPerPart, "Detaili käsitsemine", 0, 3600, "s", mark, errors, out double l5);
                legacy.SheetLoadMin = l1; legacy.SheetUnloadMin = l2; legacy.TableCleanMin = l3; legacy.PalletChangeMin = l4; legacy.PerPartS = l5;
                block.Legacy = legacy;
            }

            // Plokk 8: masina vaikelehed.
            var sheets = _defaultSheets.Select(s => new HumanFactorDefaultSheet { MaxMm = s.MaxMm, W = s.W, H = s.H }).ToList();
            var sheetErrors = HumanFactorEditing.DefaultSheetErrors(sheets);
            errors.AddRange(sheetErrors);
            ok &= sheetErrors.Count == 0;
            block.Estimate ??= new HumanFactorEstimate();
            block.Estimate.DefaultSheets = sheets.Count > 0 ? sheets : null;
        }

        // Plokid 6–7: tegevused, tingimused, klassid (üldine või masina erand).
        var source = (_hf != null && ChkHfMachineOverride.IsChecked == true && m != null ? _hf.EffectiveFor(m.Id) : _hf ?? new HumanFactorConfig()).Clone();
        var act = source.Activities ?? new HumanFactorActivities();
        act.SheetSearch.Enabled = ChkActSheetSearch.IsChecked == true;
        ok &= Num(TxtActSheetSearchMin, "Lehe otsimine", 0, 120, "min", mark, errors, out double search); act.SheetSearch.MinPerSheetType = search;
        act.SheetPrepare.Enabled = ChkActSheetPrepare.IsChecked == true;
        ok &= Num(TxtActSheetPrepareMin, "Lehe ettevalmistus", 0, 60, "min", mark, errors, out double prepare); act.SheetPrepare.MinPerSheet = prepare;
        act.SheetLoad.Enabled = ChkActSheetLoad.IsChecked == true;
        act.SheetLoad.ClassTable ??= HumanFactorActivity.SheetClassesTable;
        act.SheetUnload.Enabled = ChkActSheetUnload.IsChecked == true;
        act.SheetUnload.ClassTable ??= HumanFactorActivity.SheetClassesTable;
        act.SheetUnload.UnloadMode = TagOf(CbActUnloadMode) is { Length: > 0 } mode ? mode : HumanFactorActivity.UnloadPickOnPallet;
        act.SkeletonRemove.Enabled = ChkActSkeletonRemove.IsChecked == true;
        act.SkeletonRemove.ClassTable ??= HumanFactorActivity.SheetClassesTable;
        act.TableClean.Enabled = ChkActTableClean.IsChecked == true;
        var steps = _cleanSteps.Select(s => new HumanFactorThicknessStep { MaxMm = s.MaxMm, MinPerSheet = s.MinPerSheet }).ToList();
        var stepErrors = HumanFactorEditing.StepErrors(steps.Select(s => (s.MaxMm, s.MinPerSheet)).ToList(), "Laua puhastus", 0, 60, "min");
        errors.AddRange(stepErrors);
        ok &= stepErrors.Count == 0;
        act.TableClean.ByThickness = steps;
        ok &= Num(TxtActDeepCleanMin, "Süvapuhastus", 0, 120, "min", mark, errors, out double deep); act.TableClean.DeepCleanMin = deep;
        ok &= Int(TxtActDeepCleanEvery, "Süvapuhastus iga N lehe järel", 0, 10_000, mark, errors, out int every); act.TableClean.DeepCleanEverySheets = every;
        act.PartHandling.Enabled = ChkActPartHandling.IsChecked == true;
        act.PartHandling.ClassTable ??= HumanFactorActivity.PartClassesTable;
        ok &= Num(TxtActExtraSPerPart, "Lisaaeg detaili kohta", 0, 600, "s", mark, errors, out double extra); act.PartHandling.ExtraSPerPart = extra;
        act.MicrojointBreak.Enabled = ChkActMicrojointBreak.IsChecked == true;
        ok &= Num(TxtActMicrojointS, "Mikrosild", 0, 60, "s", mark, errors, out double micro); act.MicrojointBreak.SPerMicrojoint = micro;
        act.LiftSetup.Enabled = ChkActLiftSetup.IsChecked == true;
        ok &= Num(TxtActLiftSetupMin, "Tõstuki seadistus", 0, 120, "min", mark, errors, out double lift); act.LiftSetup.MinPerJob = lift;
        act.PartSort.Enabled = ChkActPartSort.IsChecked == true;
        ok &= Num(TxtActPartSortS, "Sorteerimine", 0, 600, "s", mark, errors, out double sort); act.PartSort.SPerPartTypePerSheet = sort;
        var conditions = _conditions.Select(CloneCondition).ToList();
        var conditionErrors = HumanFactorEditing.ConditionErrors(conditions);
        errors.AddRange(conditionErrors);
        ok &= conditionErrors.Count == 0;
        var sheetClasses = _sheetClasses.Select(CloneClass).ToList();
        var partClasses = _partClasses.Select(CloneClass).ToList();
        var classErrors = HumanFactorEditing.ClassErrors(sheetClasses, partTable: false).Concat(HumanFactorEditing.ClassErrors(partClasses, partTable: true)).ToList();
        errors.AddRange(classErrors);
        ok &= classErrors.Count == 0;
        if (ChkHfMachineOverride.IsChecked == true && m != null)
        {
            HumanFactorEditing.SetMachineSection(cfg, m.Id, "activities", act, cfg.Activities);
            HumanFactorEditing.SetMachineSection(cfg, m.Id, "conditions", conditions, cfg.Conditions);
            HumanFactorEditing.SetMachineSection(cfg, m.Id, "sheet_classes", sheetClasses, cfg.SheetClasses);
            HumanFactorEditing.SetMachineSection(cfg, m.Id, "part_classes", partClasses, cfg.PartClasses);
        }
        else
        {
            cfg.Activities = act;
            cfg.Conditions = conditions;
            cfg.SheetClasses = sheetClasses;
            cfg.PartClasses = partClasses;
        }

        // Plokk 8: üldine hinnang.
        cfg.Estimate ??= new HumanFactorEstimate();
        cfg.Estimate.SheetCountMode = TagOf(CbSheetCountMode) is { Length: > 0 } cm ? cm : HumanFactorEstimate.ModeCeil;
        var util = _utilization.Select(u => new HumanFactorUtilizationStep { MaxMm = u.MaxMm, Pct = u.Pct }).ToList();
        var utilErrors = HumanFactorEditing.StepErrors(util.Select(u => (u.MaxMm, u.Pct)).ToList(), "Kasutus paksuse järgi", 0.0001, 100, "%");
        errors.AddRange(utilErrors);
        ok &= utilErrors.Count == 0;
        cfg.Estimate.UtilizationByThickness = util;
        string sheetText = TxtDefaultSheet.Text.Trim();
        bool okSheet = JobTime.TryParseSheet(sheetText, out _, out _);
        if (mark) InputFeedback.Show(TxtDefaultSheet, okSheet, "Vaikeleht peab olema kujul laius x kõrgus mm (nt 3000x1500).");
        if (!okSheet) errors.Add("Vaikeleht peab olema kujul laius x kõrgus mm (nt 3000x1500).");
        ok &= okSheet;
        cfg.Estimate.DefaultSheet = sheetText;
        cfg.Estimate.BboxCheck = ChkBboxCheck.IsChecked == true;

        // Plokk 10: hind ja lõppkontroll.
        cfg.Pricing ??= new HumanFactorPricing();
        ok &= Num(TxtOperatorFactorPct, "Inimminutite tegur", 0, 200, "%", mark, errors, out double factor);
        cfg.Pricing.OperatorFactorPct = factor;
        cfg.Pricing.BlockingToMachineRate = ChkBlockingToMachineRate.IsChecked == true;
        cfg.Pricing.CountPersons = ChkCountPersons.IsChecked == true;
        cfg.FinalCheck ??= new HumanFactorFinalCheck();
        cfg.FinalCheck.Mode = TagOf(CbFinalCheckMode) is { Length: > 0 } fm ? fm : "on_change";
        var require = new List<string> { "material", "thickness" };            // kahte esimest eemaldada ei saa
        foreach (var (key, box) in RequireBoxes) if (box.IsChecked == true) require.Add(key);
        cfg.FinalCheck.Require = require;
        cfg.FinalCheck.AlsoShow = AlsoShowBoxes.Where(x => x.Box.IsChecked == true).Select(x => x.Key).ToList();
        cfg.FinalCheck.HeavyPartWarnClass = CbHeavyPartClass.SelectedItem as string ?? cfg.FinalCheck.HeavyPartWarnClass;
        cfg.FinalCheck.ShowLegacyTime = ChkShowLegacyTime.IsChecked == true;
        var patterns = _patterns.Select(p => new HumanFactorFilenamePattern { Regex = p.Regex ?? string.Empty, Kind = (p.Kind ?? string.Empty).Trim() }).ToList();
        var patternErrors = HumanFactorEditing.FilenamePatternErrors(patterns);
        errors.AddRange(patternErrors);
        ok &= patternErrors.Count == 0;
        cfg.FinalCheck.FilenamePatterns = patterns;
        return ok;
    }

    private static HumanFactorCondition CloneCondition(HumanFactorCondition c) => new()
    {
        Activity = (c.Activity ?? string.Empty).Trim(), Factor = c.Factor, AddS = c.AddS,
        When = new HumanFactorConditionWhen
        {
            MaterialFamily = string.IsNullOrWhiteSpace(c.When?.MaterialFamily) ? null : c.When!.MaterialFamily!.Trim(),
            MinThicknessMm = c.When?.MinThicknessMm, MaxThicknessMm = c.When?.MaxThicknessMm, MinPartKg = c.When?.MinPartKg, MaxPartKg = c.When?.MaxPartKg,
        },
    };

    private static HumanFactorClass CloneClass(HumanFactorClass c) => new()
    {
        Id = (c.Id ?? string.Empty).Trim(), Label = c.Label ?? string.Empty, MaxKg = c.MaxKg, Persons = c.Persons, Min = c.Min, S = c.S, Lift = c.Lift, SizeMaxMm = c.SizeMaxMm,
    };

    // ── Salvestus, kinnitus, eksport, import ─────────────────────────────────

    private async void BtnSaveHumanFactor_Click(object sender, RoutedEventArgs e)
    {
        try { await SaveHumanFactorAsync(); }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "human_factor.json salvestamine");
            Status(TxtHumanFactorStatus, false, "Viga: " + ex.Message);
        }
    }

    private async void BtnConfirmHumanFactor_Click(object sender, RoutedEventArgs e)
    {
        try { await SaveHumanFactorAsync(confirm: true); }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Inimfaktori kinnitamine");
            Status(TxtHumanFactorStatus, false, "Viga: " + ex.Message);
        }
    }

    /// <summary>„Salvesta inimfaktor” (<paramref name="confirm"/> = „Kinnita inimfaktori ajad”: updated_by = Windowsi kasutaja, updated = täna):
    /// väljad → kontroll (<see cref="HumanFactorRepository.ValidateJson"/>) → SaveAsync (varukoopia) → SharedState.HumanFactor → RaiseSettingsChanged.
    /// Legacy-väärtuste muutus kirjutatakse ka machines.json handling_* väljadesse (SyncLegacyToMachines, täisloend).</summary>
    public async Task<bool> SaveHumanFactorAsync(bool confirm = false)
    {
        if (_hf == null) { Status(TxtHumanFactorStatus, false, "human_factor.json laadimata."); return false; }
        if (!TryBuildHumanFactor(mark: true, out var cfg, out var errors))
        {
            Status(TxtHumanFactorStatus, false, "Ei salvestatud: " + string.Join(" ", errors.Distinct().Take(4)));
            return false;
        }
        if (confirm)
        {
            cfg.UpdatedBy = Environment.UserName;
            cfg.Updated = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        var issues = HumanFactorRepository.ValidateJson(cfg.ToJson(), _machines);
        var fatal = issues.Where(i => i.Severity == Severity.Error).ToList();
        if (fatal.Count > 0)
        {
            Status(TxtHumanFactorStatus, false, "Ei salvestatud: " + string.Join("; ", fatal.Select(i => $"{i.Source}: {i.Message}").Take(4)));
            return false;
        }
        bool legacyChanged = _machine != null && cfg.IsLegacy(_machine.Id) && LegacyKey(cfg.BlockFor(_machine.Id)?.Legacy ?? new HumanFactorLegacy()) != _legacyShown;
        await HumanFactorRepository.SaveAsync(_configDir, cfg);
        _hf = cfg;
        SharedState.HumanFactor = cfg.Clone();
        SharedState.RaiseSettingsChanged();
        if (legacyChanged && _repo != null && _machine != null)
        {
            var all = (await _repo.LoadMachinesAsync()).ToList();
            HumanFactorRepository.SyncLegacyToMachines(cfg, all);
            var target = all.FirstOrDefault(x => string.Equals(x.Id, _machine.Id, StringComparison.OrdinalIgnoreCase)) ?? _machine;
            await SaveAllMachinesAsync(all, target);
        }
        var warnings = issues.Where(i => i.Severity != Severity.Error).ToList();
        AppLogger.Log("Seaded", $"human_factor.json salvestatud{(confirm ? " ja kinnitatud" : "")} (masin {_machine?.Id}, erand {(ChkHfMachineOverride.IsChecked == true ? "jah" : "ei")}{(legacyChanged ? ", legacy-väärtused ka machines.json-i" : "")})");
        ShowGlobalHumanFactor();
        ShowMachine();
        RecalculateSample();
        Status(TxtHumanFactorStatus, true, $"✓ {(confirm ? "Kinnitatud ja salvestatud" : "Salvestatud")} {DateTime.Now:HH:mm:ss} (varukoopia)"
            + (legacyChanged ? "; legacy-väärtused kirjutati ka machines.json-i" : string.Empty)
            + (warnings.Count > 0 ? $"; hoiatused: {string.Join("; ", warnings.Select(w => w.Message).Take(2))}" : string.Empty));
        return true;
    }

    private async void BtnExportHumanFactor_Click(object sender, RoutedEventArgs e)
    {
        if (_hf == null) return;
        var dlg = new SaveFileDialog { Title = "Ekspordi inimfaktor", Filter = "human_factor.json (*.json)|*.json", DefaultExt = ".json", FileName = $"human_factor_{DateTime.Now:yyyyMMdd}.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            await HumanFactorRepository.ExportAsync(_hf, dlg.FileName);
            AppLogger.Log("Seaded", $"human_factor.json eksporditud: {dlg.FileName}");
            Status(TxtHumanFactorStatus, true, $"✓ Eksporditud {DateTime.Now:HH:mm:ss}: {dlg.FileName} (salvestatud seis)");
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "human_factor.json eksport");
            MessageBox.Show("Eksport ebaõnnestus:\n" + ex.Message, "Ekspordi inimfaktor", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnImportHumanFactor_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Impordi inimfaktor", Filter = "human_factor.json (*.json)|*.json|Kõik failid (*.*)|*.*" };
        if (dlg.ShowDialog() != true) return;
        var answer = MessageBox.Show($"Asenda human_factor.json failiga {Path.GetFileName(dlg.FileName)}?\n\nFail kontrollitakse enne; vana fail jääb varukoopiaks.",
            "Impordi inimfaktor", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            var issues = await ImportHumanFactorAsync(dlg.FileName);
            if (issues.Any(i => i.Severity == Severity.Error))
                MessageBox.Show("Faili ei imporditud – praegune human_factor.json jääb alles.\n\n" + ConfigFileExchange.Describe(issues),
                    "Impordi inimfaktor: vigane fail", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, $"human_factor.json import: {dlg.FileName}");
            MessageBox.Show("Import ebaõnnestus:\n" + ex.Message, "Impordi inimfaktor", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Import (<see cref="HumanFactorRepository.ImportAsync"/>: kontroll → varukoopia → asendus), seejärel laadimine uuesti
    /// (migratsioon) ja SharedState. Tagastab kontrolli tulemuse (vead = ei imporditud).</summary>
    public async Task<IReadOnlyList<ValidationIssue>> ImportHumanFactorAsync(string path)
    {
        var (cfg, issues) = await HumanFactorRepository.ImportAsync(_configDir, path, _machines);
        if (cfg == null)
        {
            Status(TxtHumanFactorStatus, false, "Import: fail on vigane, human_factor.json jäi muutmata.");
            return issues;
        }
        var (loaded, warnings) = await HumanFactorRepository.LoadAsync(_configDir, _machines);
        _hf = loaded;
        HumanFactorWarnings = warnings;
        SharedState.HumanFactor = loaded.Clone();
        SharedState.RaiseSettingsChanged();
        AppLogger.Log("Seaded", $"human_factor.json imporditud failist {path}");
        ShowGlobalHumanFactor();
        ShowMachine();
        RecalculateSample();
        Status(TxtHumanFactorStatus, true, $"✓ Imporditud {DateTime.Now:HH:mm:ss}: {Path.GetFileName(path)}" + (issues.Count > 0 ? $"; hoiatused: {issues.Count}" : string.Empty));
        return issues;
    }

    // ── Vaheta kaalupõhisele ─────────────────────────────────────────────────

    private async void BtnConvertLegacy_Click(object sender, RoutedEventArgs e)
    {
        if (_machine == null || _hf == null) return;
        var answer = MessageBox.Show(
            $"Vahetada masin {_machine.Name} kaalupõhisele inimfaktorile?\n\n2.7.15 ajad kaardistatakse uude mudelisse (lehe pealepanek → lehe klassid, mahavõtt → restvõre, puhastus → paksusklassid, paletivahetus → masina lehe tsükkel, detaili s → lisaaeg) nii, et töö koguaeg jääb samaks. machines.json handling_* = 0. Vanad failid jäävad varukoopiaks.",
            "Vaheta kaalupõhisele", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        try { await ConvertLegacyToWeightedAsync(); }
        catch (Exception ex)
        {
            AppLogger.LogException("Seaded", ex, "Vaheta kaalupõhisele");
            Status(TxtHumanFactorStatus, false, "Viga: " + ex.Message);
        }
    }

    /// <summary>Legacy-masin kaalupõhiseks (ptk 2.6 samm 3, <see cref="HumanFactorEditing.ConvertLegacyToWeighted"/>): human_factor.json +
    /// machines.json handling_* = 0 (<see cref="HumanFactorRepository.SyncLegacyToMachines"/>, täisloend). Näidisarvutuse koguaeg enne ja pärast
    /// on samad. Tagastab hoiatused.</summary>
    public async Task<IReadOnlyList<string>> ConvertLegacyToWeightedAsync()
    {
        if (_repo == null || _machine == null || _hf == null) return Array.Empty<string>();
        var cfg = _hf.Clone();
        if (cfg.IsMigrationPending(_machine)) HumanFactorRepository.Migrate(cfg, _machines);
        var input = BuildSampleInput(out _);
        double before = input != null ? JobTime.Compute(input, _machine, cfg).TotalMin : 0;
        var warnings = HumanFactorEditing.ConvertLegacyToWeighted(cfg, _machine.Id);
        double after = input != null ? JobTime.Compute(input, _machine, cfg).TotalMin : 0;
        await HumanFactorRepository.SaveAsync(_configDir, cfg);
        _hf = cfg;
        SharedState.HumanFactor = cfg.Clone();
        var all = (await _repo.LoadMachinesAsync()).ToList();
        HumanFactorRepository.SyncLegacyToMachines(cfg, all);
        var target = all.FirstOrDefault(x => string.Equals(x.Id, _machine.Id, StringComparison.OrdinalIgnoreCase)) ?? _machine;
        await SaveAllMachinesAsync(all, target);
        SharedState.RaiseSettingsChanged();
        AppLogger.Log("Seaded", $"Masin {target.Id}: legacy-inimfaktor vahetatud kaalupõhiseks (näidise koguaeg {before:0.###} → {after:0.###} min); machines.json handling_* = 0"
                                + (warnings.Count > 0 ? "; " + string.Join("; ", warnings) : ""));
        ShowGlobalHumanFactor();
        ShowMachine();
        RecalculateSample();
        Status(TxtHumanFactorStatus, true, $"✓ Vahetatud kaalupõhisele {DateTime.Now:HH:mm:ss}: näidise koguaeg enne {Fmt(before, "0.0")} min, pärast {Fmt(after, "0.0")} min"
            + (warnings.Count > 0 ? "; " + string.Join("; ", warnings) : string.Empty));
        return warnings;
    }
}
