using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.App.Wpf.Views.Settings;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.16 (w2-settings) Seaded → vahekaart „Lõikeaeg ja inimfaktor” (CutTimeHumanFactorTab): vahekaart on teine, senised nimed
/// (RbCutTime*, ChkHumanFactor*) leitakse lehelt, iga ptk 4.2 välja jaoks on nimega element, MachineTimeFields piirid, Masinad lehe
/// eemaldamise/kopeerimise abifunktsioonid, „Salvesta masin” peidetud masinaga, auto_loader, klassi τ muutus, näidisarvutus
/// (Jüri näited 9,3 ja 53,0 min), profiil 2.7.15, „Vaheta kaalupõhisele”, nest_patience_s, tõlked, LttPage LST-tabeli säilimine,
/// human_factor.json täisvalidaator paketis. Faile kirjutatakse ainult ajutisse ConfigData koopiasse.
/// </summary>
sealed class CutTimeTabSmoke : ISmokeSection
{
    public string Title => "cutting time and human factor tab (Seaded → Lõikeaeg ja inimfaktor)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var repo = (ISettingsRepository)ctx.Services[typeof(ISettingsRepository)];

        // ── Vahekaart on teine, senised nimed leitakse lehelt ja uuelt vahekaardilt ──
        var page = new SettingsPage(repo);
        ctx.Exercise(page);
        var tabs = (TabControl)page.FindName("SettingsTabs");
        // 2.7.20 (Jüri): „Materjalifilter” was inserted as the second tab, so the cutting time tab is the third; the main window's settings navigation
        // opens tabs by index (Tag 2 = this tab), which Program.cs „main window menu” keeps in line with the tab names.
        var tabItem = tabs.Items.OfType<TabItem>().ElementAtOrDefault(2);
        check(tabItem != null && (tabItem.Header as string) == CutTimeHumanFactorTab.TabHeader && CutTimeHumanFactorTab.TabHeader == "Lõikeaeg ja inimfaktor"
              && tabItem.Content is CutTimeHumanFactorTab,
            "settings page: the third tab is „Lõikeaeg ja inimfaktor” with the CutTimeHumanFactorTab user control");
        var pageTab = (CutTimeHumanFactorTab)page.FindName("CutTimeTab");
        foreach (var name in new[] { "RbCutTimeAuto", "RbCutTimeLtt", "RbCutTimeCalibration", "ChkHumanFactorMonitor", "ChkHumanFactorPdf", "TxtLttKk", "TxtLttMk" })
        {
            var fromPage = page.FindName(name) as FrameworkElement;
            var fromTab = pageTab.FindName(name) as FrameworkElement;
            check(fromPage != null && ReferenceEquals(fromPage, fromTab) && Ancestors(fromPage).OfType<TabItem>().FirstOrDefault()?.Header as string == CutTimeHumanFactorTab.TabHeader,
                $"settings page: {name} is found by name on the page and on the new tab");
        }
        check(page.FindName("TxtNestPatience") is TextBox nestPatience && Ancestors(nestPatience).OfType<TabItem>().FirstOrDefault()?.Header as string == "Nesting ja eksport",
            "settings page: nest_patience_s field TxtNestPatience exists on „Nesting ja eksport”");

        // ── Iga ptk 4.2 plokkide 1, 3–8, 10 välja jaoks on nimega element ──
        string[] fieldNames =
        {
            // plokk 1
            "RbCutTimeAuto", "RbCutTimeLtt", "RbCutTimeCalibration", "LstSourceOrder", "BtnOrderUp", "BtnOrderDown", "BtnOrderAdd", "BtnOrderRemove",
            "RbProfile2716", "RbProfile2715", "BtnRestoreShippedProfile", "TxtLowAccuracy",
            // plokk 2
            "CbMachine",
            // plokk 3
            "CbTabLttGroup", "CbTabLttPower", "CbTabLttGas", "CbTabLttLens", "ChkTabLttEnabled", "TxtTabLttCornerAccel", "TxtTabLttContourOverhead",
            "CbTabLttCornerModel", "TxtTabLttCornerCycle", "ChkTabLttLeadIn", "ChkTabLttOptionPcs", "TxtTabActivityFactor", "TxtTabLttTimeCorrection", "TxtTabTimeMultiplier",
            "TxtTabTimePercent", "TxtTabTimeCorrectMin", "TxtTabTimeCalcMin", "BtnTabCalcTimeMultiplier", "TxtTabTimeCalcStatus", "TabTimeMultiplierHelp",
            "TxtTabGasHourlyRate", "TxtTabConsumablesHourlyRate", "CbTabLttModel", "CbTabLttClassMode", "CbTabLttTableSource", "TxtLstTableInfo", "GridVariantRules",
            "TxtBoostCornerAccel", "TxtBoostStartAccel", "TxtBoostCornerS", "TxtBoostContourS", "TxtBoostFeedFactor", "TxtBoostPierceFactor",
            "TxtBoostLeadInFactor", "TxtBoostRapidMMin", "TxtBoostKkSizeFactor", "TxtBoostMkSizeFactor", "GridKkSizeTable", "GridPierceFallback",
            "TxtBoostCornerCoolFactor", "TxtBoostRowAccelMaterials", "TxtLttKk", "TxtLttMk", "TxtLstFolder", "BtnImportLst", "BtnSaveMachine",
            // plokk 4
            "TxtParFolder", "TxtRuleFolder", "TxtParCachePath", "BtnReadPar", "GridParRows", "BtnSaveParTable",
            "TxtParKv", "TxtParACorner", "TxtParAStart", "TxtParCPierce", "TxtParCContour", "TxtParCPart",
            "GridCalibration", "BtnSaveCalibration", "BtnRestoreShippedCalibration", "BtnImportCalibration", "TxtSheetTimeS", "TxtSheetTimeWarning", "GridParAccuracy",
            // plokk 5
            "TxtSheetCycleS", "TxtBetweenPartsS", "CbPalletChanger", "ChkAutoLoader", "ChkSheetCycleWithManualLoad",
            // plokk 6
            "ChkActSheetSearch", "TxtActSheetSearchMin", "ChkActSheetPrepare", "TxtActSheetPrepareMin", "ChkActSheetLoad", "ChkActSheetUnload", "CbActUnloadMode",
            "ChkActSkeletonRemove", "ChkActTableClean", "GridTableCleanSteps", "TxtActDeepCleanMin", "TxtActDeepCleanEvery", "ChkActPartHandling", "TxtActExtraSPerPart",
            "ChkActMicrojointBreak", "TxtActMicrojointS", "ChkActLiftSetup", "TxtActLiftSetupMin", "ChkActPartSort", "TxtActPartSortS", "GridConditions",
            "TxtHfMode", "LegacyBanner", "TxtLegacySheetLoad", "TxtLegacySheetUnload", "TxtLegacyTableClean", "TxtLegacyPalletChange", "TxtLegacyPerPart", "BtnConvertLegacy",
            "BtnConfirmHumanFactor", "BtnExportHumanFactor", "BtnImportHumanFactor", "BtnSaveHumanFactor", "ChkHfMachineOverride",
            // plokk 7
            "GridSheetClasses", "GridPartClasses",
            // plokk 8
            "CbSheetCountMode", "GridUtilization", "TxtDefaultSheet", "ChkBboxCheck", "GridDefaultSheets",
            // plokk 9
            "CbSampleMaterial", "TxtSampleThickness", "TxtSampleW", "TxtSampleH", "TxtSampleQty", "TxtSampleSheet", "BtnExample1", "BtnExample2", "GridSampleLines",
            // plokk 10
            "ChkHumanFactorMonitor", "ChkHumanFactorPdf", "ChkTotalTimeInPrice", "TxtOperatorFactorPct", "ChkBlockingToMachineRate", "ChkCountPersons",
            "CbFinalCheckMode", "ChkReqMaterial", "ChkReqThickness", "ChkReqMachine", "ChkReqGas", "ChkReqQuantity",
            "ChkShowMachine", "ChkShowGas", "ChkShowCutSource", "ChkShowSheetFormat", "ChkShowQuantity", "ChkShowHeavyParts",
            "CbHeavyPartClass", "ChkShowLegacyTime", "GridFilenamePatterns",
            // plokk 11
            "BtnTabExportSettingsPackage", "BtnTabImportSettingsPackage", "BtnTabImportOldInstallation", "BtnTabRestoreBackup", "BtnTabRerunConfigUpgrade",
        };
        var missing = fieldNames.Where(n => pageTab.FindName(n) is not FrameworkElement).ToList();
        check(missing.Count == 0, $"cut time tab: every ptk 4.2 field has a named element ({fieldNames.Length} names)" + (missing.Count == 0 ? "" : ": missing " + string.Join(", ", missing)));
        // Jüri 28.10: aja muutus % ↔ kordaja seotud ka siin (TimeMultiplierLink), salvestub kordaja.
        var tabPercent = (TextBox)pageTab.FindName("TxtTabTimePercent");
        var tabFactor = (TextBox)pageTab.FindName("TxtTabTimeMultiplier");
        string keepFactor = tabFactor.Text;
        tabPercent.Text = "-10";
        bool percentToFactor = tabFactor.Text == "0.90";
        tabFactor.Text = "1,38";
        check(percentToFactor && tabPercent.Text == "+38" && MachineTimeFields.TryReadTimeChange(tabPercent, tabFactor, out double tabMultiplier) && Math.Abs(tabMultiplier - 1.38) < 1e-12,
            "cut time tab: 'Aja muutus %' -10 fills the factor 0.90 and the factor 1,38 fills +38 (saved as 1,38)");
        tabFactor.Text = keepFactor;
        var reqMaterial = (CheckBox)pageTab.FindName("ChkReqMaterial");
        var reqThickness = (CheckBox)pageTab.FindName("ChkReqThickness");
        check(reqMaterial.IsChecked == true && !reqMaterial.IsEnabled && reqThickness.IsChecked == true && !reqThickness.IsEnabled,
            "cut time tab: final_check.require material and thickness are checked and cannot be removed");
        var expanders = LogicalDescendants(pageTab).OfType<Expander>().ToList();
        check(expanders.Count == 11 && expanders.Any(x => x.Name == "ExpTimeAdjustments") && expanders.All(x => (x.Header as string)?.Length > 3),
            $"cut time tab: 11 Expander blocks including material/thickness time additions – {expanders.Count}");

        // ── Ruudustike veerud: MinWidth katab päise teksti, arvuveerg redigeerib täpset väärtust ──
        var narrow = new List<string>();
        foreach (var grid in LogicalDescendants(pageTab).OfType<DataGrid>())
            foreach (var column in grid.Columns)
            {
                if (column.Header is not string text || text.Length == 0) continue;
                var header = new System.Windows.Controls.Primitives.DataGridColumnHeader { Style = column.HeaderStyle ?? grid.ColumnHeaderStyle ?? grid.TryFindResource(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)) as Style };
                var typeface = new Typeface(header.FontFamily, header.FontStyle, header.FontWeight, header.FontStretch);
                double textWidth = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, header.FontSize, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace;
                double needed = Math.Ceiling(textWidth + header.Padding.Left + header.Padding.Right + header.BorderThickness.Left + header.BorderThickness.Right);
                if (column.MinWidth < needed || (column.Width.IsAbsolute && column.Width.Value < needed))
                    narrow.Add($"{grid.Name} '{text}' needs {needed:0} px (MinWidth {column.MinWidth:0}, Width {column.Width})");
            }
        check(narrow.Count == 0, "cut time tab: every grid column's MinWidth and Width cover the header text" + (narrow.Count == 0 ? "" : ": " + string.Join("; ", narrow)));

        // ── MachineTimeFields piirid: iga ltt_boost väli serval OK, väljaspool viga; „1,5” ja „1.5” → 1,5; tekst → viga ──
        var boxes = new Dictionary<string, Control>(StringComparer.Ordinal);
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, _, _, _) in LttBoostParams.NumberRanges) { boxes[key] = new TextBox(); labels[key] = key; }
        bool edgesOk = true, outsideRefused = true;
        foreach (var (key, min, max, _) in LttBoostParams.NumberRanges)
        {
            var target = new LttBoostParams();
            foreach (var (k, kmin, _, _) in LttBoostParams.NumberRanges) ((TextBox)boxes[k]).Text = kmin.ToString(CultureInfo.InvariantCulture);
            ((TextBox)boxes[key]).Text = max.ToString(CultureInfo.InvariantCulture);
            edgesOk &= MachineTimeFields.TryReadBoost(boxes, labels, target) && Math.Abs(target.Get(key) - max) < 1e-12;
            ((TextBox)boxes[key]).Text = min.ToString(CultureInfo.InvariantCulture);
            edgesOk &= MachineTimeFields.TryReadBoost(boxes, labels, target) && Math.Abs(target.Get(key) - min) < 1e-12;
            ((TextBox)boxes[key]).Text = (max + 0.01).ToString(CultureInfo.InvariantCulture);
            outsideRefused &= !MachineTimeFields.TryReadBoost(boxes, labels, target) && InputFeedback.IsMarked(boxes[key]);
            ((TextBox)boxes[key]).Text = (min - 0.01).ToString(CultureInfo.InvariantCulture);
            outsideRefused &= !MachineTimeFields.TryReadBoost(boxes, labels, target) && InputFeedback.IsMarked(boxes[key]);
        }
        check(edgesOk, "MachineTimeFields.TryReadBoost: every ltt_boost field accepts its min and max");
        check(outsideRefused, "MachineTimeFields.TryReadBoost: a value just outside the range is refused and marked");
        var comma = new TextBox { Text = "1,5" }; var dot = new TextBox { Text = "1.5" }; var letters = new TextBox { Text = "abc" };
        check(MachineTimeFields.Range(comma, "x", 0.1, 100, "m/s²", out double vComma) && Math.Abs(vComma - 1.5) < 1e-12
              && MachineTimeFields.Range(dot, "x", 0.1, 100, "m/s²", out double vDot) && Math.Abs(vDot - 1.5) < 1e-12
              && !MachineTimeFields.Range(letters, "x", 0.1, 100, "m/s²", out _) && InputFeedback.IsMarked(letters) && !InputFeedback.IsMarked(comma),
            "MachineTimeFields.Range: „1,5” and „1.5” read as 1,5, text is refused and marked");
        check(MachineTimeFields.TryParseRowAccelMaterials("almg3; 1.4301, AlMg3", out var mats, out _) && mats.SequenceEqual(new[] { "AlMg3", "1.4301" })
              && !MachineTimeFields.TryParseRowAccelMaterials("AlMg3, puit", out _, out string matError) && matError.Contains("puit"),
            "MachineTimeFields.TryParseRowAccelMaterials: known LTT materials normalised and de-duplicated, unknown refused");

        // ── Ajutine ConfigData koopia: masina eemaldamise/kopeerimise abifunktsioonid, vahekaart päris andmetega ──
        string temp = Path.Combine(Path.GetTempPath(), "ui-smoke-cuttime-" + Guid.NewGuid().ToString("N"));
        string configDir = Path.Combine(temp, "ConfigData");
        Directory.CreateDirectory(configDir);
        foreach (var f in Directory.GetFiles(ctx.ConfigDir, "*.json")) File.Copy(f, Path.Combine(configDir, Path.GetFileName(f)));
        var savedMachines = SharedState.Machines; var savedSettings = SharedState.Settings; var savedHf = SharedState.HumanFactor;
        var savedCal = SharedState.CutTimeCalibration; var savedLtt = SharedState.CuttingParameters;
        var previousContext = SynchronizationContext.Current;
        try
        {
            // Peidetud masin (visible: false) ja legacy-masin (gaas handling_* > 0) ajutisse machines.json-i.
            string machinesPath = Path.Combine(configDir, "machines.json");
            var machines = JsonNode.Parse(File.ReadAllText(machinesPath))!.AsArray();
            var hidden = JsonNode.Parse(machines.OfType<JsonObject>().First(m => (string?)m["id"] == "disc").ToJsonString())!.AsObject();
            hidden["id"] = "peidetud"; hidden["name"] = "Peidetud masin"; hidden["visible"] = false; hidden["monitor_code"] = "PEIDETUD";
            machines.Add(hidden);
            var gaas = machines.OfType<JsonObject>().First(m => (string?)m["id"] == "gaas");
            gaas["handling_sheet_load_min"] = 2.0; gaas["handling_sheet_unload_min"] = 3.0; gaas["handling_table_clean_min"] = 0.0;
            gaas["handling_pallet_change_min"] = 1.25; gaas["handling_per_part_s"] = 45.0;
            File.WriteAllText(machinesPath, machines.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            var tempRepo = new SettingsRepository(configDir);

            // Masinad lehe abifunktsioonid: eemaldamine kustutab human_factor.json ploki ja cut_time_source_by_machine võtme; mall kopeerib need.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var allTemp = Await(() => tempRepo.LoadMachinesAsync());
            var (hf0, _) = Await(() => HumanFactorRepository.LoadAsync(configDir, allTemp));
            check(hf0.BlockFor("laser1") != null && hf0.IsLegacy("gaas") && hf0.Machines["gaas"].Legacy!.PalletChangeMin == 1.25,
                "temp config: human_factor.json created with laser1 block, gaas migrated to legacy (handling_* > 0)");
            string removed = Await(() => (Task<string>)typeof(MachinesPage).GetMethod("RemoveMachineTimeConfigAsync", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { tempRepo, configDir, "laser1" })!);
            var settingsAfterRemove = Await(() => tempRepo.LoadSettingsAsync());
            var hfAfterRemove = HumanFactorConfig.FromJson(File.ReadAllText(HumanFactorRepository.PathIn(configDir)));
            check(removed.Contains("cut_time_source_by_machine.laser1") && removed.Contains("machines.laser1")
                  && !settingsAfterRemove.CutTimeSourceByMachine.ContainsKey("laser1") && hfAfterRemove.BlockFor("laser1") == null && hfAfterRemove.BlockFor("disc") != null,
                "machines page helper: removing laser1 deletes its human_factor.json block and cut_time_source_by_machine key, others stay");
            var (copied, legacyCopy) = Await(() => (Task<(string, HumanFactorLegacy?)>)typeof(MachinesPage).GetMethod("CopyMachineTimeConfigAsync", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { tempRepo, configDir, "star12", "star12_koopia" })!);
            var settingsAfterCopy = Await(() => tempRepo.LoadSettingsAsync());
            var hfAfterCopy = HumanFactorConfig.FromJson(File.ReadAllText(HumanFactorRepository.PathIn(configDir)));
            check(copied.Contains("mallilt star12") && legacyCopy == null
                  && settingsAfterCopy.CutTimeSourceByMachine.TryGetValue("star12_koopia", out var copiedOrder) && copiedOrder.SequenceEqual(new[] { "calibration", "bysoft_par", "rules" })
                  && hfAfterCopy.BlockFor("star12_koopia")?.MachineSide?.SheetCycleS == hfAfterCopy.BlockFor("star12")?.MachineSide?.SheetCycleS,
                "machines page helper: a machine made from the star12 template gets star12's source order and human_factor.json block");
            settingsAfterCopy.CutTimeSourceByMachine.Remove("star12_koopia");
            Await(() => tempRepo.SaveSettingsAsync(settingsAfterCopy));
            hfAfterCopy.Machines.Remove("star12_koopia");
            Await(() => HumanFactorRepository.SaveAsync(configDir, hfAfterCopy));

            // Vahekaart päris (ajutiste) andmetega.
            var tab = new CutTimeHumanFactorTab();
            ctx.Exercise(tab);
            var settings = Await(() => tempRepo.LoadSettingsAsync());
            Await(() => tab.LoadAsync(tempRepo, settings, configDir, "disc"));
            check(tab.IsDataLoaded && tab.MachineId == "disc" && ((ComboBox)tab.FindName("CbMachine")).Items.Count == 6
                  && tab.CurrentOrder.SequenceEqual(new[] { "ltt", "calibration", "rules" }) && ((RadioButton)tab.FindName("RbProfile2716")).IsChecked == true,
                "cut time tab: loads machines (6 incl. hidden), disc selected with order ltt → calibration → rules and profile 2.7.16");

            // Näidisarvutus: Jüri näide 2 → 53,0 min, näide 1 → 9,3 min (inimfaktor Σ τ).
            var humanMin = (TextBlock)tab.FindName("TxtSampleHumanMin");
            var totalMin = (TextBlock)tab.FindName("TxtSampleTotalMin");
            tab.ShowExample(2);
            string t2 = humanMin.Text;
            tab.ShowExample(1);
            string t1 = humanMin.Text;
            check(t2 == "53,0 min" && t1 == "9,3 min" && ((DataGrid)tab.FindName("GridSampleLines")).Items.Count > 8,
                $"cut time tab sample: „Jüri näide 2” shows 53,0 min and „Jüri näide 1” 9,3 min ({t2} / {t1})");

            // „Salvesta masin”: disc boost corner_accel → 20 → ajutises machines.json-is 20, varukoopia tekkis, peidetud masin alles.
            var accelBox = (TextBox)tab.FindName("TxtBoostCornerAccel");
            string shippedAccel = accelBox.Text;
            accelBox.Text = "20";
            bool saved = Await(() => tab.SaveMachineAsync());
            var afterSave = Await(() => tempRepo.LoadMachinesAsync());
            check(saved && shippedAccel != "20" && afterSave.First(m => m.Id == "disc").LttBoost.CornerAccel == 20
                  && afterSave.Any(m => m.Id == "peidetud" && !m.Visible) && afterSave.Count == 6
                  && Directory.GetFiles(configDir, "machines.json.backup_*").Length > 0
                  && SharedState.Machines.All(m => m.Id != "peidetud"),
                $"cut time tab „Salvesta masin”: corner_accel {shippedAccel} → 20 in machines.json, backup made, hidden machine kept in the file (not in SharedState.Machines)");
            accelBox.Text = "abc";
            bool refused = Await(() => tab.SaveMachineAsync());
            check(!refused && InputFeedback.IsMarked(accelBox) && Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "disc").LttBoost.CornerAccel == 20,
                "cut time tab „Salvesta masin”: an invalid field is marked and nothing is written");
            accelBox.Text = "20";

            // Profiil 2.7.15 disc-il → calculate, rules_area, rpt, järjekord ltt → calibration → rules; fiiberil ltt → rules.
            Await(() => tab.ApplyProfileAsync(legacy: true));
            var discLegacy = Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "disc");
            var settingsLegacy = Await(() => tempRepo.LoadSettingsAsync());
            check(discLegacy.LttModel == LttModels.Calculate && discLegacy.LttClassMode == LttClassModes.RulesArea && discLegacy.LttTableSource == LttTableSources.Rpt
                  && settingsLegacy.CutTimeSourceByMachine["disc"].SequenceEqual(new[] { "ltt", "calibration", "rules" })
                  && ((RadioButton)tab.FindName("RbProfile2715")).IsChecked == true && discLegacy.LttBoost.CornerAccel == 20,
                "cut time tab profile 2.7.15 on disc: calculate + rules_area + rpt + [ltt, calibration, rules] in both files; boost params kept");
            Await(() => tab.ApplyProfileAsync(legacy: false));
            var disc2716 = Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "disc");
            check(disc2716.LttModel == LttModels.Boost && disc2716.LttClassMode == LttClassModes.Size && ((RadioButton)tab.FindName("RbProfile2716")).IsChecked == true,
                "cut time tab profile 2.7.16 on disc: shipped boost + size restored");
            tab.SelectMachine("fiiber");
            Await(() => tab.ApplyProfileAsync(legacy: true));
            var settingsFiiber = Await(() => tempRepo.LoadSettingsAsync());
            check(tab.MachineId == "fiiber" && settingsFiiber.CutTimeSourceByMachine["fiiber"].SequenceEqual(new[] { "ltt", "rules" })
                  && tab.CurrentOrder.SequenceEqual(new[] { "ltt", "rules" }),
                "cut time tab profile 2.7.15 on fiiber: order [ltt, rules] (FIBER1 layers stay out)");
            Await(() => tab.ApplyProfileAsync(legacy: false));
            var settingsFiiber2716 = Await(() => tempRepo.LoadSettingsAsync());
            check(settingsFiiber2716.CutTimeSourceByMachine["fiiber"].SequenceEqual(new[] { "calibration", "bysoft_par", "rules" })
                  && tab.CurrentOrder.SequenceEqual(new[] { "calibration", "bysoft_par", "rules" }) && ((RadioButton)tab.FindName("RbProfile2716")).IsChecked == true,
                "cut time tab profile 2.7.16 on fiiber: shipped order calibration → bysoft_par → rules restored");
            tab.SelectMachine("disc");

            // auto_loader → human_factor.json machines.disc.machine_side.auto_loader = true ja näidises sheet_load 0.
            tab.ShowExample(1);
            var autoLoader = (CheckBox)tab.FindName("ChkAutoLoader");
            autoLoader.IsChecked = true;
            bool hfSaved = Await(() => tab.SaveHumanFactorAsync());
            var hfFile = HumanFactorConfig.FromJson(File.ReadAllText(HumanFactorRepository.PathIn(configDir)));
            var sampleLines = ((DataGrid)tab.FindName("GridSampleLines")).Items.OfType<CutTimeHumanFactorTab.SampleLine>().ToList();
            var loadLine = sampleLines.FirstOrDefault(l => l.Note.Contains(HumanFactorModel.NoteAutoLoader));
            check(hfSaved && hfFile.BlockFor("disc")?.MachineSide?.AutoLoader == true && loadLine != null && loadLine.Minutes == "0,00" && humanMin.Text == "7,8 min",
                $"cut time tab auto_loader: saved to human_factor.json and the sample's sheet_load line is 0 (τ {humanMin.Text})");
            autoLoader.IsChecked = false;
            Await(() => tab.SaveHumanFactorAsync());

            // Inimfaktori ruudustik: S2 τ 3,0 → 3,5 → „Salvesta inimfaktor” → human_factor.json (üldine tabel, masina erand väljas).
            var sheetGrid = (DataGrid)tab.FindName("GridSheetClasses");
            var s2 = sheetGrid.Items.OfType<HumanFactorClass>().First(c => c.Id == "S2");
            check(s2.Min == 3.0 && ((CheckBox)tab.FindName("ChkHfMachineOverride")).IsChecked == false, "cut time tab: sheet class S2 τ 3,0 min shown, machine override off");
            s2.Min = 3.5;
            hfSaved = Await(() => tab.SaveHumanFactorAsync());
            hfFile = HumanFactorConfig.FromJson(File.ReadAllText(HumanFactorRepository.PathIn(configDir)));
            check(hfSaved && hfFile.SheetClasses.First(c => c.Id == "S2").Min == 3.5 && hfFile.BlockFor("disc")?.Overrides == null,
                "cut time tab: S2 τ 3,5 saved to human_factor.json sheet_classes (no machine override created)");
            tab.ShowExample(2);
            check(humanMin.Text == "57,0 min", $"cut time tab sample follows the saved class table (T2 with S2 3,5: 53 + 2 × 2 = 57,0; {humanMin.Text})");
            s2.Min = 3.0;
            Await(() => tab.SaveHumanFactorAsync());

            // „Vaheta kaalupõhisele” legacy-masinal gaas: esimene tulemus (koguaeg) sama; machines.json handling_* = 0.
            tab.SelectMachine("gaas");
            tab.ShowExample(2);
            var banner = (Border)tab.FindName("LegacyBanner");
            string before = totalMin.Text;
            check(banner.Visibility == Visibility.Visible && ((TextBlock)tab.FindName("TxtHfMode")).Text.StartsWith("legacy") && ((TextBox)tab.FindName("TxtLegacyPalletChange")).Text == "1.25",
                "cut time tab legacy machine gaas: banner shown with 2.7.15 values");
            var warnings = Await(() => tab.ConvertLegacyToWeightedAsync());
            string after = totalMin.Text;
            var gaasAfter = Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "gaas");
            hfFile = HumanFactorConfig.FromJson(File.ReadAllText(HumanFactorRepository.PathIn(configDir)));
            check(before == after && before != "–" && !hfFile.IsLegacy("gaas") && hfFile.BlockFor("gaas")?.MachineSide?.SheetCycleS == 75
                  && gaasAfter.HandlingSheetLoadMin == 0 && gaasAfter.HandlingPalletChangeMin == 0 && gaasAfter.HandlingPerPartS == 0
                  && banner.Visibility == Visibility.Collapsed && warnings.Any(w => w.Contains("paletivahetus")),
                $"cut time tab „Vaheta kaalupõhisele”: total time unchanged ({before} → {after}), pallet change → sheet_cycle_s 75, machines.json handling_* = 0");

            // ── Vahekaart SettingsPage-il (päris rakenduse tee, Host != null; ülevaatuse voor 1): profiililüliti kirjutab profiili
            //    järjekorra settings.json-i (lehe automaatsalvestus ei kirjuta vana loendit peale), võtmeta masin jääb automaatsalvestusel
            //    võtmeta, kasutaja muudetud loend salvestub, vigane lehe väli → kumbagi faili ei muudeta ja raadionupp jääb tegelikule profiilile.
            var hosted = new SettingsPage(tempRepo) { ConfigDir = configDir };
            ctx.Exercise(hosted);
            Await(() => (Task)typeof(SettingsPage).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(hosted, null)!);
            ((TabControl)hosted.FindName("SettingsTabs")).SelectedIndex = 1;
            ctx.Exercise(hosted);
            var hostedTab = (CutTimeHumanFactorTab)hosted.FindName("CutTimeTab");
            var rb2715 = (RadioButton)hostedTab.FindName("RbProfile2715");
            var rb2716 = (RadioButton)hostedTab.FindName("RbProfile2716");
            var profileState = (TextBlock)hostedTab.FindName("TxtProfileState");
            var saveStatus = (TextBlock)hostedTab.FindName("TxtMachineSaveStatus");
            hostedTab.SelectMachine("fiiber");
            check(ReferenceEquals(hostedTab.Host, hosted) && hostedTab.IsDataLoaded && hostedTab.MachineId == "fiiber"
                  && hostedTab.CurrentOrder.SequenceEqual(new[] { "calibration", "bysoft_par", "rules" }) && rb2716.IsChecked == true,
                "hosted tab: SettingsPage loads the tab; fiiber selected with the shipped order calibration → bysoft_par → rules (profile 2.7.16)");
            bool applied = Await(() => hostedTab.ApplyProfileAsync(legacy: true));
            var hostedSettings = Await(() => tempRepo.LoadSettingsAsync());
            var fiiberFile = Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "fiiber");
            check(applied && hostedSettings.CutTimeSourceByMachine["fiiber"].SequenceEqual(new[] { "ltt", "rules" }) && hostedTab.CurrentOrder.SequenceEqual(new[] { "ltt", "rules" })
                  && CutTimeProfile.IsLegacy(fiiberFile, hostedSettings) && rb2715.IsChecked == true && rb2716.IsChecked == false && profileState.Text.Contains("2.7.15")
                  && saveStatus.Text.Contains("2.7.15"),
                "hosted tab profile 2.7.15 on fiiber: settings.json [ltt, rules] (the page's save does not overwrite it), machines.json calculate + rules_area + rpt, radio 2.7.15 and state text agree");
            applied = Await(() => hostedTab.ApplyProfileAsync(legacy: false));
            hostedSettings = Await(() => tempRepo.LoadSettingsAsync());
            fiiberFile = Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "fiiber");
            check(applied && hostedSettings.CutTimeSourceByMachine["fiiber"].SequenceEqual(new[] { "calibration", "bysoft_par", "rules" })
                  && !CutTimeProfile.IsLegacy(fiiberFile, hostedSettings) && rb2716.IsChecked == true && rb2715.IsChecked == false && profileState.Text.Contains("2.7.16"),
                "hosted tab profile 2.7.16 on fiiber: shipped order calibration → bysoft_par → rules restored in settings.json, radio 2.7.16");

            // Võtmeta masin (peidetud: disc-i koopia ilma cut_time_source_by_machine võtmeta): salvestus puutumata loendiga ei lisa võtit; loendi muutus lisab.
            var saveNow = typeof(SettingsPage).GetMethod("SaveNowAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            hostedTab.SelectMachine("peidetud");
            bool savedNow = Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            hostedSettings = Await(() => tempRepo.LoadSettingsAsync());
            check(savedNow && hostedTab.MachineId == "peidetud" && hostedTab.CurrentOrder.SequenceEqual(CutTimeSources.LegacyAutoOrder)
                  && !hostedSettings.CutTimeSourceByMachine.ContainsKey("peidetud"),
                "hosted tab: saving settings.json with an untouched order list adds no key for a keyless machine (code default stays)");
            ((ListBox)hostedTab.FindName("LstSourceOrder")).SelectedIndex = 1;
            ((Button)hostedTab.FindName("BtnOrderUp")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            savedNow = Await(() => (Task<bool>)saveNow.Invoke(hosted, null)!);
            hostedSettings = Await(() => tempRepo.LoadSettingsAsync());
            check(savedNow && hostedTab.CurrentOrder.SequenceEqual(new[] { "calibration", "ltt", "rules" })
                  && hostedSettings.CutTimeSourceByMachine.TryGetValue("peidetud", out var editedOrder) && editedOrder.SequenceEqual(new[] { "calibration", "ltt", "rules" }),
                "hosted tab: moving calibration up writes the edited order under the machine's key");

            // Vigane lehe väli: profiil 2.7.15 ei rakendu – settings.json ja machines.json muutmata, raadionupp 2.7.16, olekurida ütleb põhjuse.
            var fontSize = (TextBox)hosted.FindName("TxtFontSize");
            string fontBefore = fontSize.Text;
            var hiddenBefore = Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "peidetud");
            fontSize.Text = "abc";
            applied = Await(() => hostedTab.ApplyProfileAsync(legacy: true));
            hostedSettings = Await(() => tempRepo.LoadSettingsAsync());
            var hiddenFile = Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "peidetud");
            check(!applied && InputFeedback.IsMarked(fontSize) && hostedSettings.CutTimeSourceByMachine["peidetud"].SequenceEqual(new[] { "calibration", "ltt", "rules" })
                  && hiddenFile.LttModel == hiddenBefore.LttModel && hiddenFile.LttClassMode == hiddenBefore.LttClassMode && hiddenFile.LttTableSource == hiddenBefore.LttTableSource
                  && !CutTimeProfile.IsLegacy(hiddenFile, hostedSettings) && rb2716.IsChecked == true && rb2715.IsChecked == false
                  && hostedTab.CurrentOrder.SequenceEqual(new[] { "calibration", "ltt", "rules" }) && saveStatus.Text.Contains("ei salvestatud"),
                "hosted tab: with an invalid page field the profile switch changes neither file, the radio stays on 2.7.16 and the status says why");
            fontSize.Text = fontBefore;
            applied = Await(() => hostedTab.ApplyProfileAsync(legacy: true));
            hostedSettings = Await(() => tempRepo.LoadSettingsAsync());
            hiddenFile = Await(() => tempRepo.LoadMachinesAsync()).First(m => m.Id == "peidetud");
            check(applied && !InputFeedback.IsMarked(fontSize) && CutTimeProfile.IsLegacy(hiddenFile, hostedSettings) && rb2715.IsChecked == true
                  && hostedSettings.CutTimeSourceByMachine["peidetud"].SequenceEqual(new[] { "ltt", "calibration", "rules" }) && saveStatus.Text.StartsWith("✓"),
                "hosted tab: after fixing the field the profile 2.7.15 applies to both files");

            // human_factor.json täisvalidaator seadete paketis (RegisterValidator).
            MainWindow.EnsureConfigValidators();
            string negative = HumanFactorConfig.Defaults().ToJson().Replace("\"min_per_sheet_type\": 5", "\"min_per_sheet_type\": -5");
            var packageIssues = SettingsPackage.Validate("human_factor.json", negative);
            check(negative != HumanFactorConfig.Defaults().ToJson() && packageIssues.Any(i => i.Severity == Severity.Error && i.Message.Contains("negatiivne")),
                "settings package: human_factor.json is checked with the full validator (a negative time is an error, not just the schema)");

            // LttPage: rpt-import ei kaota kohalikku LST-tabelit (lisamärkused p 1).
            var withLst = typeof(LttPage).GetMethod("WithLst", BindingFlags.Static | BindingFlags.NonPublic)!;
            var lst = new CuttingParameterTable { SourceFile = "ltt_lst.json" };
            var previous = new CuttingParameterTable { SourceFile = "vana.rpt", Lst = lst };
            var imported = new CuttingParameterTable { SourceFile = "uus.rpt" };
            var kept = (CuttingParameterTable)withLst.Invoke(null, new object?[] { imported, previous })!;
            var own = new CuttingParameterTable { SourceFile = "oma.rpt", Lst = new CuttingParameterTable() };
            check(ReferenceEquals(kept, imported) && ReferenceEquals(kept.Lst, lst) && !ReferenceEquals(((CuttingParameterTable)withLst.Invoke(null, new object?[] { own, previous })!).Lst, lst)
                  && ((CuttingParameterTable)withLst.Invoke(null, new object?[] { new CuttingParameterTable(), null })!).Lst == null,
                "LttPage.WithLst: an imported rpt table keeps the previous local LST table; its own or a missing one is not replaced");
            check(pageTab.FindName("BtnImportLst") is Button && page.FindName("CutTimeTab") != null && new LttPage(repo).FindName("BtnImportLst") is Button
                  && new LttPage(repo).FindName("TxtLstInfo") is TextBlock,
                "LttPage: „Impordi LTT LST-failidest…” button and LST table info exist");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            SharedState.Machines = savedMachines; SharedState.Settings = savedSettings; SharedState.HumanFactor = savedHf;
            SharedState.CutTimeCalibration = savedCal; SharedState.CuttingParameters = savedLtt;
            try { Directory.Delete(temp, recursive: true); } catch { /* ajutine kaust jääb */ }
        }

        // ── PAR-mudeli vihje on tervikuna loetav: Jüri tekstide ümbersõnastus oli selle lõiganud kujule „t = Σ [ L/.” (2.7.27 parandus) ──
        var formulaHint = LogicalDescendants(pageTab).OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(t => t.StartsWith("t = Σ [", StringComparison.Ordinal));
        check(formulaHint != null && formulaHint.Contains("c_pierce") && formulaHint.Contains("c_contour") && formulaHint.Contains("+ c_part.")
              && UiLanguage.Translate(formulaHint, "en").Contains("corners·v_S/a_corner"),
            "cut time tab: the PAR model hint shows the whole formula (not cut off at „L/”) and has its English translation");

        // ── Iga uus tekst tõlgitakse (UiLanguage.Settings2716) ──
        var untranslated = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // Tehnilised sõned (O2, N2, AIR, Id, MdAPE %) on sõnastikus samasusena – nii on kontrollitud, et neid ei unustatud.
        var dictionary = (Dictionary<string, string>)typeof(UiLanguage).GetField("English2716Settings", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        // Ülevaatuse voor 1: „tõlge erineb algtekstist” ei piisa – prefiksikirje („Imporditud ” → „Imported ”, „Inimfaktor: ” → „Human factor: ”)
        // tõlgib ainult pika teksti alguse ja ülejäänu jääb eesti keelde. Poolik tõlge = tulemuses on veel eesti tähti (õ ä ö ü š ž; erand: pärisnimi „Jüri”
        // ja TruTopsi saksa termin „Tätigkeitsfaktor”) või tulemus lõpeb vähemalt kahe muutmata väiketähelise sõnaga algtekstist (tehnilised sabad nagu
        // „TRUTOPS CALCULATE”, „machines.json handling_* = 0.” või „25 = 2.7.15.” ei loe).
        var halfTranslated = new List<string>();
        static bool IsHalfTranslated(string original, string english)
        {
            if (english.Replace("Jüri", "").Replace("Tätigkeitsfaktor", "").IndexOfAny("õäöüÕÄÖÜšžŠŽ".ToCharArray()) >= 0) return true;
            var a = original.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var b = english.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int same = 0, words = 0;
            while (same < a.Length && same < b.Length && a[^(same + 1)] == b[^(same + 1)])
            {
                string word = a[^(same + 1)].Trim('(', ')', '.', ',', ';', ':');
                if (word.Length >= 3 && word.All(char.IsLetter) && word.All(char.IsLower)) words++;
                same++;
            }
            return words >= 2;
        }
        void Text(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || !value.Any(char.IsLetter) || !seen.Add(value)) return;
            string english = UiLanguage.Translate(value, "en");
            if (english == value && !dictionary.ContainsKey(value)) untranslated.Add(value);
            else if (english != value && IsHalfTranslated(value, english)) halfTranslated.Add(value + " → " + english);
        }
        foreach (var element in LogicalDescendants(pageTab).OfType<FrameworkElement>())
        {
            if (element.Name.StartsWith("Txt", StringComparison.Ordinal) && element is TextBlock) continue;   // olekutekstid täidab kood
            if (element is TextBlock tb) Text(tb.Text);
            if (element is ContentControl cc && cc.Content is string content) Text(content);
            if (element is HeaderedContentControl hc && hc.Header is string header) Text(header);
            if (element.ToolTip is string tip) Text(tip);
            if (element is DataGrid dg) foreach (var col in dg.Columns) if (col.Header is string h) Text(h);
        }
        check(untranslated.Count == 0, $"cut time tab: every text has an English translation ({seen.Count} texts)"
            + (untranslated.Count == 0 ? "" : ": untranslated " + string.Join(" | ", untranslated)));
        check(halfTranslated.Count == 0, "cut time tab: no text is only half translated (no Estonian letters or unchanged Estonian tail left in the English text)"
            + (halfTranslated.Count == 0 ? "" : ": half translated " + string.Join(" | ", halfTranslated)));
        // Round 1 review: the two texts that a prefix entry translated only at the start, now exact.
        var humanFactorNote = LogicalDescendants(pageTab).OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(t => t.StartsWith("Inimfaktor: töötaja tegevused", StringComparison.Ordinal));
        var ltt = (RadioButton)pageTab.FindName("RbCutTimeLtt");
        check(humanFactorNote != null
              && UiLanguage.Translate(humanFactorNote, "en") == "Human factor: worker activities, such as loading, unloading and sorting parts. Person minutes also take the number of people into account."
              && UiLanguage.Translate((string)ltt.Content, "en") == "Imported machine cutting parameters",
            "cut time tab: the human factor note and the „Imporditud masina lõikeparameetrid” radio button have exact English texts"
            + (humanFactorNote == null ? " (note text not found)" : ""));
        check(UiLanguage.Translate(CutTimeHumanFactorTab.TabHeader, "en") == "Cutting time and human factor"
              && UiLanguage.Translate("Automaatse aja kannatus (s)", "en") != "Automaatse aja kannatus (s)",
            "UiLanguage.Settings2716: tab header and nest patience label translated");
    }

    /// <summary>Käivitab async töö dispatcheri sünkroonimiskontekstis ja pumpab, kuni see lõpeb (vahekaardi meetodid puudutavad UI-d).</summary>
    private static T Await<T>(Func<Task<T>> action)
    {
        var task = action();
        Pump(task);
        return task.GetAwaiter().GetResult();
    }

    private static void Await(Func<Task> action)
    {
        var task = action();
        Pump(task);
        task.GetAwaiter().GetResult();
    }

    private static void Pump(Task task)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            if (!task.IsCompleted) Thread.Sleep(5);
            if (sw.Elapsed.TotalSeconds > 120) throw new TimeoutException("async work did not complete in 120 s");
        }
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject node)
    {
        for (var p = LogicalTreeHelper.GetParent(node) ?? VisualTreeHelper.GetParent(node); p != null; p = LogicalTreeHelper.GetParent(p) ?? VisualTreeHelper.GetParent(p)) yield return p;
    }

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in LogicalDescendants(child)) yield return d;
        }
    }
}
