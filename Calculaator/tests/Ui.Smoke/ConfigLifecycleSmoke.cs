using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.16 (w1-config) konfiguratsiooni elutsükkel kasutajaliideses: Seaded → „Server ja failid” → KONFIGURATSIOONIFAILID
/// uued nupud (nimed, tekstid, käsitlejad), ekspordi linnukesed, dialoogid (SettingsPackageDialog päris eelvaatega,
/// ConfigUpgradeDialog, BackupRestoreDialog) on loodavad ja paigutuvad, UiLanguage leiab English2716Config tekstid,
/// MainWindow avalikud meetodid ja ConfigDefaults väljundis. Faile kirjutatakse ainult ajutisse kausta.
/// </summary>
sealed class ConfigLifecycleSmoke : ISmokeSection
{
    public string Title => "configuration lifecycle (settings package, upgrade, backups)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var page = new SettingsPage((ISettingsRepository)ctx.Services[typeof(ISettingsRepository)]);
        ctx.Exercise(page);

        // Nupud: nimed, tekstid (spetsifikatsioon ptk 4.2 plokk 11) ja asukoht vahekaardil „Server ja failid”.
        var buttons = new (string Name, string Text)[]
        {
            ("BtnExportSettingsPackage", "📦 Ekspordi seadete pakett…"),
            ("BtnImportSettingsPackage", "📦 Impordi seadete pakett…"),
            ("BtnImportOldInstallation", "Impordi vanast paigaldusest…"),
            ("BtnRestoreBackup", "Taasta varukoopiast…"),
            ("BtnRerunConfigUpgrade", "Käivita konfiguratsiooni uuendus uuesti"),
        };
        foreach (var (name, text) in buttons)
        {
            var button = page.FindName(name) as Button;
            var tab = button == null ? null : Ancestors(button).OfType<TabItem>().FirstOrDefault();
            check(button != null && (button.Content as string) == text && (tab?.Header as string) == "Server ja failid",
                $"settings page: button {name} „{text}” on the „Server ja failid” tab");
        }
        check(page.FindName("BtnImportSettings") is Button && page.FindName("BtnExportSettings") is Button,
            "settings page: the existing settings.json import/export buttons stay");
        var handlers = new[] { "BtnExportSettingsPackage_Click", "BtnImportSettingsPackage_Click", "BtnImportOldInstallation_Click", "BtnRestoreBackup_Click", "BtnRerunConfigUpgrade_Click" }
            .Select(n => typeof(SettingsPage).GetMethod(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)).ToList();
        var flows = new[] { "ExportSettingsPackageAsync", "ImportSettingsPackageAsync", "ImportFromOldInstallationAsync", "RestoreFromBackupAsync", "RerunConfigUpgradeAsync" }
            .Select(n => typeof(SettingsPage).GetMethod(n, BindingFlags.Instance | BindingFlags.Public)).ToList();
        check(handlers.All(m => m != null && (m.IsAssembly || m.IsPublic)) && flows.All(m => m != null),
            "settings page: the five click handlers are internal and the flows (…Async) public, so the wave 2 tab can call them");

        // Ekspordi linnukesed: materjalid sees, tehnoloogiatabelid ja kliendid väljas; hoiatus kaob, kui tabelid on sees.
        var materials = (CheckBox)page.FindName("ChkPackageMaterials");
        var tables = (CheckBox)page.FindName("ChkPackageTechnologyTables");
        var clients = (CheckBox)page.FindName("ChkPackageClients");
        var warning = (TextBlock)page.FindName("LblPackageTechnologyWarning");
        check(materials.IsChecked == true && tables.IsChecked == false && clients.IsChecked == false && warning.Visibility == Visibility.Visible,
            "settings page: package defaults – materials on, technology tables and customers off (warning shown)");
        var options = (SettingsPackageExportOptions)typeof(SettingsPage).GetMethod("PackageExportOptions", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;
        tables.IsChecked = true;
        var withTables = (SettingsPackageExportOptions)typeof(SettingsPage).GetMethod("PackageExportOptions", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;
        check(options.IncludeMaterials && !options.IncludeTechnologyTables && !options.IncludeClients && withTables.IncludeTechnologyTables
              && warning.Visibility == Visibility.Collapsed && options.AppVersion == AboutWindow.Version,
            "settings page: the check boxes drive the export options (app version from the assembly), the warning hides with the tables on");
        tables.IsChecked = false;

        // Dialoogid päris andmetega (ajutine kaust; ConfigData-sse ei kirjutata).
        string temp = Path.Combine(Path.GetTempPath(), "ui-smoke-config-" + Guid.NewGuid().ToString("N"));
        try
        {
            string oldInstall = Path.Combine(temp, "vana", "ConfigData");
            string current = Path.Combine(temp, "ConfigData");
            Directory.CreateDirectory(oldInstall);
            Directory.CreateDirectory(current);
            foreach (var f in Directory.GetFiles(ctx.ConfigDir, "*.json"))
            {
                File.Copy(f, Path.Combine(oldInstall, Path.GetFileName(f)));
                File.Copy(f, Path.Combine(current, Path.GetFileName(f)));
            }
            var machines = JsonNode.Parse(File.ReadAllText(Path.Combine(oldInstall, "machines.json")))!.AsArray();
            var disc = machines.OfType<JsonObject>().First(m => (string?)m["id"] == "disc");
            disc["hourly_rate"] = 123.0;
            disc["monitor_code"] = "DISCX";
            File.WriteAllText(Path.Combine(oldInstall, "machines.json"), machines.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            // RunUpgrade = false: eelvaade ilma uuenduse simulatsioonita (ConfigDefaults sisu sõltub ühendatud harudest).
            var preview = SettingsPackage.Open(Path.GetDirectoryName(oldInstall)!, current, new SettingsPackageOptions { RunUpgrade = false });
            var dialog = new SettingsPackageDialog(preview, serverMode: true);
            ctx.Exercise(dialog);
            var fileList = (StackPanel)dialog.FindName("FileList");
            var boxes = fileList.Children.OfType<StackPanel>().Select(p => p.Children.OfType<CheckBox>().First()).ToList();
            var tree = (TreeView)dialog.FindName("DiffTree");
            var import = (Button)dialog.FindName("BtnImport");
            check(preview.IsValid && boxes.Count == preview.Files.Count && boxes.Count(b => b.IsChecked == true) == 1
                  && (string)boxes.Single(b => b.IsChecked == true).Tag == "machines.json" && tree.Items.Count == 1 && import.IsEnabled
                  && (import.Content as string) == "Impordi (1)",
                $"settings package dialog: {boxes.Count} files, only the changed machines.json preselected, one diff node, „Impordi (1)” enabled");
            var machineNode = (TreeViewItem)tree.Items[0];
            check(((string)machineNode.Header).Contains("MONITORI KOOD") && ((TextBlock)dialog.FindName("TxtWarnings")).Text.Contains("Serverirežiim"),
                "settings package dialog: the Monitor code change is flagged, the server mode warning is shown");
            // Failinime alakriips ei ole kiirklahvi märk (lõppülevaatus 5.2): linnukese sisu on TextBlock, renderdatud tekst sisaldab
            // „cut_time_calibration.json” ja visuaalpuus ei ole AccessText-i (mis „_” ära sööks).
            var calibrationBox = boxes.FirstOrDefault(b => (string)b.Tag == "cut_time_calibration.json");
            var dialogRoot = (FrameworkElement)dialog.Content;
            var dialogSource = new OffscreenSource { RootVisual = dialogRoot };   // akna sisu paigutus ilma aknata: mallid ja visuaalpuu tekivad
            List<string> renderedTexts;
            bool accessText;
            try
            {
                dialogRoot.Measure(new Size(1040, 680)); dialogRoot.Arrange(new Rect(0, 0, 1040, 680)); dialogRoot.UpdateLayout();
                renderedTexts = calibrationBox == null ? new List<string>() : VisualDescendants(calibrationBox).OfType<TextBlock>().Select(t => t.Text).ToList();
                accessText = calibrationBox != null && VisualDescendants(calibrationBox).OfType<AccessText>().Any();
            }
            finally { dialogSource.RootVisual = null; }
            check(calibrationBox != null && renderedTexts.Any(t => t.Contains("cut_time_calibration.json", StringComparison.Ordinal)) && !accessText
                  && boxes.All(b => (b.Content as TextBlock)?.Text.StartsWith((string)b.Tag, StringComparison.Ordinal) == true),
                $"settings package dialog: file names keep their underscores – the rendered check box text contains „cut_time_calibration.json” ({string.Join(" | ", renderedTexts)})");

            var broken = SettingsPackage.Open(Path.Combine(temp, "puudub.zip"), current);
            var brokenDialog = new SettingsPackageDialog(broken, serverMode: false);
            ctx.Exercise(brokenDialog);
            check(!((Button)brokenDialog.FindName("BtnImport")).IsEnabled && ((TextBlock)brokenDialog.FindName("TxtErrors")).Visibility == Visibility.Visible,
                "settings package dialog: an invalid package shows the error and cannot be imported");

            var upgrade = new ConfigUpgradeDialog();
            ctx.Exercise(upgrade);
            var radios = LogicalDescendants(upgrade).OfType<RadioButton>().ToList();
            check(radios.Count == 4 && radios.Count(r => r.IsChecked == true) == 2
                  && radios.Any(r => (r.Content as string) == "Masina programmeerimissüsteemi aeg (2.7.16)" && r.IsChecked == true)
                  && radios.Any(r => (r.Content as string) == "TruTops Calculate ühilduv (2.7.15)" && r.IsChecked == true)
                  && ((Border)upgrade.FindName("CutTimeSourcePanel")).Visibility == Visibility.Visible
                  && ((CheckBox)upgrade.FindName("ChkSetCutTimeSourceAuto")).IsChecked == true,
                "config upgrade dialog: per machine 2.7.16 / 2.7.15 radio buttons (known machine 2.7.16, unknown keeps its 2.7.15), cut time source offer checked");
            var impactTexts = LogicalDescendants((Grid)upgrade.FindName("ImpactTable")).OfType<TextBlock>().Select(t => t.Text).ToList();
            var impactHead = LogicalDescendants(upgrade).OfType<TextBlock>().FirstOrDefault(t => t.Text.StartsWith("MÕJU MONITORI AEGADELE", StringComparison.Ordinal));
            check(new[] { "BtnApply", "BtnSkip", "BtnRestoreOld" }.All(n => upgrade.FindName(n) is Button)
                  && impactHead?.Text == "MÕJU MONITORI AEGADELE (MÕÕDETUD)" && ((Grid)upgrade.FindName("ImpactTable")).RowDefinitions.Count == 8
                  && new[] { "0,56 (−44 %)", "0,94 (−6 %)", "0,79 (−21 %)", "1,04 (+4 %)", "0,82 (−18 %)", "1,01 (+1 %)", "1,00" }.All(impactTexts.Contains)
                  && impactTexts.Contains("Laser 1, koos ltt_lst.json-iga") && impactTexts.Contains("Laser 1, ilma ltt_lst.json-ita")
                  && !impactTexts.Any(t => t.StartsWith("≈", StringComparison.Ordinal))
                  && impactTexts.Where(t => t.StartsWith("0,") || t.StartsWith("1,")).Concat(new[] { impactHead!.Text }).All(t => UiLanguage.Translate(t, "en") != t),
                "config upgrade dialog: „Rakenda”, „Jäta praegu vahele”, „Taasta vana” and the measured impact table (Star 12 0,56, Fiiber 0,94, Disc 0,79, Laser 1 1,04 / 0,82, Gaas 1,01, profile 1,00; English translations)");

            // Dialoogi mudel päris failidest: olekufail + kasutaja masinad.
            string state = Path.Combine(temp, "state", "upgrade_state.json");
            new ConfigUpgradeState { ConfigDir = current, ProfileChoicePending = true, ToVersion = "2.7.16", Changes = { new ConfigUpgradeStateChange { File = "machines.json", Machine = "disc", Key = "ltt_model", Kind = UpgradeChangeKinds.Added, Text = "machines.json disc: lisatud ltt_model" } } }.Save(state);
            var model = ConfigUpgradeDialogModel.Load(current, current, state, Path.Combine(temp, "backups"));
            var loaded = new ConfigUpgradeDialog(model);
            ctx.Exercise(loaded);
            check(model.Machines.Count == 5 && model.Machines.All(m => m.Known) && model.Changes.Count == 1 && !model.CutTimeSourceOverride
                  && LogicalDescendants(loaded).OfType<RadioButton>().Count() == 10 && ((Border)loaded.FindName("CutTimeSourcePanel")).Visibility == Visibility.Collapsed,
                "config upgrade dialog model: machines from machines.json (5, all shipped), changes from upgrade_state.json");

            var backups = new ConfigBackups(Path.Combine(temp, "backups"));
            backups.Create(current, "pre-import");
            var restoreDialog = new BackupRestoreDialog(backups.List(), backups.Directory);
            ctx.Exercise(restoreDialog);
            var list = (ListBox)restoreDialog.FindName("BackupList");
            check(list.Items.Count == 1 && ((string)((ListBoxItem)list.Items[0]).Content).Contains("enne seadete importi")
                  && !((Button)restoreDialog.FindName("BtnRestore")).IsEnabled,
                "backup restore dialog: lists the backup (reason in words), restore enabled only after a selection");
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch { /* ajutine kaust jääb */ }
        }

        // UiLanguage partial-mehhanism: English2716Config ja Prefixes2716Config leitakse, põhisõnastik töötab edasi.
        check(UiLanguage.Translate("📦 Ekspordi seadete pakett…", "en") == "📦 Export settings package…"
              && UiLanguage.Translate("Konfiguratsiooni uuendus 2.7.16", "en") == "Configuration upgrade 2.7.16"
              && UiLanguage.Translate("Seadete import lõpetatud: 3 faili", "en") == "Settings import completed: 3 faili"
              && UiLanguage.Translate("📦 Ekspordi seadete pakett…", "et") == "📦 Ekspordi seadete pakett…"
              && UiLanguage.Translate("Kliendid", "en") == "Customers",
            "UiLanguage.Translate finds English2716Config and Prefixes2716Config texts; the base dictionary still works");
        var english = new SettingsPage((ISettingsRepository)ctx.Services[typeof(ISettingsRepository)]);
        var exportEn = (Button)english.FindName("BtnExportSettingsPackage");
        var serverTab = Ancestors(exportEn).OfType<TabItem>().First();
        ((TabControl)serverTab.Parent).SelectedItem = serverTab;   // valimata vahekaardi sisu pole visuaalpuus
        ctx.Exercise(english);
        UiLanguage.Apply(english, "en");
        bool translated = (exportEn.Content as string) == "📦 Export settings package…";
        UiLanguage.Apply(english, "et");
        check(translated && (exportEn.Content as string) == "📦 Ekspordi seadete pakett…",
            "settings page in English: the package button is translated and switches back to Estonian");

        // MainWindow partial (MainWindow.ConfigLifecycle.cs) ja ConfigDefaults väljundis.
        var reload = typeof(MainWindow).GetMethod("ReloadConfigAsync", BindingFlags.Instance | BindingFlags.Public);
        var pending = typeof(MainWindow).GetMethod("ShowPendingConfigUpgradeAsync", BindingFlags.Instance | BindingFlags.Public);
        check(reload?.ReturnType == typeof(Task) && reload.GetParameters().Length == 0 && pending != null,
            "MainWindow: public Task ReloadConfigAsync() and ShowPendingConfigUpgradeAsync()");
        string defaults = ConfigUpgrade.DefaultsDir;
        var defaultFiles = Directory.Exists(defaults) ? Directory.GetFiles(defaults, "*.json").Select(Path.GetFileName).ToList() : new List<string?>();
        check(defaultFiles.Contains("settings.json") && defaultFiles.Contains("machines.json") && defaultFiles.Contains("cut_time_calibration.json")
              && !defaultFiles.Any(f => f is "cutting_parameters.json" or "trutops_rules.json" or "ltt_lst.json" or "bysoft_par.json" or "clients.json" or "human_factor.json"),
            $"build output: ConfigDefaults holds the shipped files ({defaultFiles.Count}) and none of the proprietary or local ones");
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject node)
    {
        for (var p = LogicalTreeHelper.GetParent(node); p != null; p = LogicalTreeHelper.GetParent(p)) yield return p;
    }

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in LogicalDescendants(child)) yield return d;
        }
    }

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in VisualDescendants(child)) yield return d;
        }
    }
}
