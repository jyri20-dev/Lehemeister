using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Win32;
using System.IO;
using System.Windows;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// 2.7.16 konfiguratsiooni elutsükkel (D6, D8; spetsifikatsioon ptk 4.3–4.4): konfiguratsiooni uuesti laadimine,
    /// uuenduse dialoog pärast peaakna laadimist, esimese käivituse küsimus „Kas importida seaded vanast paigaldusest?”,
    /// seadete paketi / vana paigalduse import, varukoopiast taastamine ja uuenduse uuesti käivitamine. Seaded leht
    /// („Server ja failid”, laine 2 vahekaart „Lõikeaeg ja inimfaktor”) kutsub neid meetodeid.
    /// </summary>
    public partial class MainWindow
    {
        private bool _configLifecycleBusy;
        private static bool _configValidatorsRegistered;

        /// <summary>Peaakna tüübi laadimisel (enne esimest importi): seadete paketi täisvalidaatorid. human_factor.json –
        /// <see cref="HumanFactorRepository.ValidateJson(string)"/> (skeem, vahemikud, klassid), w2-settings / lisamärkused p 2.</summary>
        static MainWindow() => EnsureConfigValidators();

        /// <summary>Registreerib seadete paketi validaatorid (idempotentne; kutsutakse ka enne importi).</summary>
        public static void EnsureConfigValidators()
        {
            if (_configValidatorsRegistered) return;
            _configValidatorsRegistered = true;
            SettingsPackage.RegisterValidator(HumanFactorRepository.FileName, json => HumanFactorRepository.ValidateJson(json));
        }

        /// <summary>Avab Seaded → vahekaart „Lõikeaeg ja inimfaktor” valitud masinaga (Masinad lehe link).</summary>
        public void OpenCutTimeSettings(string? machineId = null)
        {
            EnterSettingsMode();
            var page = new SettingsPage(_settingsRepo) { InitialMachineId = machineId, OpenCutTimeTab = true };
            SetActivePage(null, "Seaded", page);
        }

        /// <summary>Laeb kogu konfiguratsiooni uuesti (olemasolev <c>LoadSharedConfigAsync</c>), teavitab lehti
        /// (<see cref="SharedState.RaiseMachinesChanged"/>, <see cref="SharedState.RaiseSettingsChanged"/> → kalkulatsioon
        /// arvutatakse ümber) ning rakendab teema, keele ja firma andmed.</summary>
        public async Task ReloadConfigAsync()
        {
            await LoadSharedConfigAsync();
            SharedState.RaiseMachinesChanged();
            SharedState.RaiseSettingsChanged();
            try
            {
                ThemeService.Apply(SharedState.Settings.Theme);
                RefreshTitleBarTheme();
                bool ready = _themeReady;
                _themeReady = false;                              // lüliti muutus ei tohi seadeid uuesti salvestada
                ThemeToggle.IsChecked = ThemeService.IsDark;
                _themeReady = ready;
                RefreshBrand();
                RefreshLanguage();
            }
            catch (Exception ex) { AppLogger.LogException("Config", ex, "Teema ja keele rakendamine pärast konfiguratsiooni laadimist"); }
        }

        /// <summary>Pärast peaakna laadimist (App klassikäsitleja, <c>ApplicationIdle</c>): profiilivalik ootel → uuenduse
        /// dialoog; värske kaust (olekufail puudub, ConfigData = ConfigDefaults) → üks kord „Kas importida seaded vanast
        /// paigaldusest?”.</summary>
        public async Task ShowPendingConfigUpgradeAsync()
        {
            if (_configLifecycleBusy) return;
            try
            {
                await WaitForInitialConfigLoadAsync();
                string stateFile = ConfigUpgrade.StateFilePath;
                if (ConfigUpgrade.IsProfileChoicePending(stateFile, App.ConfigDir))
                {
                    await ShowConfigUpgradeDialogAsync();
                    return;
                }
                if (!ConfigUpgrade.IsFreshInstall(App.ConfigDir, ConfigUpgrade.DefaultsDir, stateFile)) return;
                var answer = MessageBox.Show(this,
                    "Calculaator käivitati esimest korda uues kaustas.\n\nKas importida seaded vanast paigaldusest?\n"
                    + "Vali vana paigalduse kaust (või selle ConfigData). Enne näed eelvaadet; sinu vanad väärtused jäävad alles.",
                    "Seaded vanast paigaldusest", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (answer != MessageBoxResult.Yes)
                {
                    ConfigUpgrade.MarkFreshImportAnswered(stateFile, App.ConfigDir, imported: false);
                    AppLogger.Log("Config", "Esimene käivitus: seadeid vanast paigaldusest ei imporditud (vastus „Ei”), rohkem ei küsita");
                    return;
                }
                string? folder = PickOldInstallationFolder();
                if (folder == null) return;                      // kaust valimata: küsitakse järgmisel käivitusel uuesti
                if (await ImportSettingsFromPathAsync(folder))
                    ConfigUpgrade.MarkFreshImportAnswered(stateFile, App.ConfigDir, imported: true);
            }
            catch (Exception ex)
            {
                AppLogger.LogException("Config", ex, "Konfiguratsiooni uuenduse dialoog");
            }
        }

        /// <summary>Peaakna esimene konfiguratsiooni laadimine (Loaded → LoadSharedConfigAsync) on lõpetanud, kui olekurida on
        /// saanud arvud („Ühendatud (N mat, …)”) või vea; oodatakse kuni 15 s, et dialoogi järel uuesti laadimine ei kattuks.</summary>
        private async Task WaitForInitialConfigLoadAsync()
        {
            for (int i = 0; i < 150 && TxtDbStatus.Text == "Ühendatud"; i++)
                await Task.Delay(100);
        }

        /// <summary>Uuenduse dialoog olekufaili järgi; pärast valikut laetakse konfiguratsioon uuesti.</summary>
        public async Task<ConfigUpgradeOutcome> ShowConfigUpgradeDialogAsync()
        {
            var model = ConfigUpgradeDialogModel.Load(App.ConfigDir);
            var dlg = new ConfigUpgradeDialog(model) { Owner = this };
            dlg.ShowDialog();
            AppLogger.Log("Config", dlg.Outcome switch
            {
                ConfigUpgradeOutcome.Applied => "Lõikeaja profiil valitud: " + string.Join(", ", dlg.AppliedChoice?.Profiles.Select(p => $"{p.Key} {p.Value}") ?? Enumerable.Empty<string>())
                                                + (dlg.AppliedChoice?.CutTimeSourceSetToAuto == true ? "; üldine lõikeaja allikas → Automaatne" : ""),
                ConfigUpgradeOutcome.RestoredOld => "Konfiguratsiooni uuendus võeti tagasi („Taasta vana”)",
                _ => "Lõikeaja profiili valik jäeti vahele (küsitakse järgmisel käivitusel)",
            });
            if (dlg.Outcome is ConfigUpgradeOutcome.Applied or ConfigUpgradeOutcome.RestoredOld)
                await ReloadConfigAsync();
            return dlg.Outcome;
        }

        /// <summary>Seadete paketi (.zip) või vana paigalduse kausta import: eelvaade (<see cref="SettingsPackageDialog"/>) →
        /// varukoopia ja asendus ühe tehinguna → vana allika korral konfiguratsiooni uuendus ja profiilivalik →
        /// <see cref="ReloadConfigAsync"/>. true = midagi imporditi.</summary>
        public async Task<bool> ImportSettingsFromPathAsync(string path)
        {
            if (_configLifecycleBusy) return false;
            _configLifecycleBusy = true;
            try
            {
                EnsureConfigValidators();
                var options = new SettingsPackageOptions();
                var preview = await Task.Run(() => SettingsPackage.Open(path, App.ConfigDir, options));
                var dlg = new SettingsPackageDialog(preview, _settingsRepo.UsesSharedServer) { Owner = this };
                bool ok = dlg.ShowDialog() == true;
                if (dlg.RestoreRequested)
                {
                    _configLifecycleBusy = false;
                    await RestoreConfigBackupAsync();
                    return false;
                }
                if (!ok || dlg.SelectedFiles.Count == 0) return false;

                SettingsPackageApplyResult result;
                try
                {
                    // Apply viskab ainult siis, kui failide tehing ei lõppenud (kõik taastatud); uuenduse viga pärast importi on
                    // result.UpgradeFailure-is.
                    result = await Task.Run(() => SettingsPackage.Apply(preview, dlg.SelectedFiles, App.ConfigDir, options));
                }
                catch (Exception ex)
                {
                    AppLogger.LogException("Config", ex, $"Seadete import: {path}");
                    MessageBox.Show(this, "Import ebaõnnestus – kõik failid taastati ja seaded jäid muutmata.\n\n" + ex.Message,
                        "Seadete import", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
                AppLogger.Log("Config", $"Seaded imporditud ({(preview.IsFolder ? "kaust" : "pakett")} {preview.SourcePath}): {string.Join(", ", result.AppliedFiles)}; "
                                        + $"varukoopia {result.BackupZip}" + (result.Upgrade != null ? "; " + result.Upgrade.Summary() : ""));
                if (result.UpgradeFailure != null)
                    AppLogger.LogException("Config", result.UpgradeFailure, $"Konfiguratsiooni uuendus pärast seadete importi: {path}");

                // Failid on kirjas: konfiguratsioon laetakse alati uuesti (muidu jääks mällu vana seis ja Seadete automaatne
                // salvestus kirjutaks imporditud settings.json-i üle).
                string reloadText = string.Empty;
                try { await ReloadConfigAsync(); }
                catch (Exception ex)
                {
                    AppLogger.LogException("Config", ex, "Konfiguratsiooni uuesti laadimine pärast seadete importi");
                    reloadText = "\n\nSeaded imporditi, kuid uuesti laadimine ebaõnnestus – taaskäivita programm.\n" + ex.Message;
                }
                string upgradeText = result.UpgradeFailure != null
                    ? "\n\nKonfiguratsiooni uuendus ebaõnnestus – imporditud failid on kirjas, uuendus jäi tegemata. "
                      + "Käivita see Seadetes uuesti („Käivita konfiguratsiooni uuendus uuesti”).\n" + result.UpgradeFailure.Message
                    : result.Upgrade is { Applied: true } u
                        ? $"\n\nKonfiguratsiooni uuendus: {u.Plan.Changes.Count(c => c.Kind != UpgradeChangeKinds.Note)} puuduvat võtit või kirjet lisati."
                          + (u.StateError.Length > 0 ? "\n" + u.StateError : string.Empty)
                        : result.Upgrade is { SkipReason.Length: > 0 } s ? "\n\n" + s.SkipReason : string.Empty;
                // Import õnnestus, aga uuendus ei rakendunud ja olekufail andis vea: teate ikoon on hoiatus, seega ütle ka põhjus
                // (w2-settings lisamärkused p 3).
                if (result.Upgrade is { Applied: false, StateError.Length: > 0 } notApplied)
                    upgradeText += "\n\nKonfiguratsiooni uuendust ei rakendatud: " + notApplied.StateError;
                bool problem = result.UpgradeFailure != null || reloadText.Length > 0 || result.Upgrade?.StateError.Length > 0;
                MessageBox.Show(this, $"Seadete import lõpetatud: {result.AppliedFiles.Count} faili ({string.Join(", ", result.AppliedFiles)}).\n\nVarukoopia: {result.BackupZip}{upgradeText}{reloadText}",
                    "Seadete import", MessageBoxButton.OK, problem ? MessageBoxImage.Warning : MessageBoxImage.Information);
                try
                {
                    if (result.ProfileChoicePending || ConfigUpgrade.IsProfileChoicePending(ConfigUpgrade.StateFilePath, App.ConfigDir))
                        await ShowConfigUpgradeDialogAsync();
                }
                catch (Exception ex) { AppLogger.LogException("Config", ex, "Konfiguratsiooni uuenduse dialoog pärast seadete importi"); }
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.LogException("Config", ex, $"Seadete import: {path}");
                MessageBox.Show(this, "Import ebaõnnestus:\n" + ex.Message, "Seadete import", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            finally { _configLifecycleBusy = false; }
        }

        /// <summary>„Taasta varukoopiast…”: loend (<see cref="BackupRestoreDialog"/>) → kinnitus → taastamine kõik-või-mitte-midagi
        /// (enne pre-restore varukoopia) → <see cref="ReloadConfigAsync"/>. true = taastati.</summary>
        public async Task<bool> RestoreConfigBackupAsync()
        {
            if (_configLifecycleBusy) return false;
            _configLifecycleBusy = true;
            try
            {
                var backups = new ConfigBackups();
                var dlg = new BackupRestoreDialog(backups.List(), backups.Directory) { Owner = this };
                if (dlg.ShowDialog() != true || dlg.SelectedBackup is not { } chosen) return false;
                if (MessageBox.Show(this, $"Taastada ConfigData varukoopiast {chosen.FileName}?\n\nPraegune seis salvestatakse enne varukoopiaks (pre-restore).",
                        "Taasta varukoopiast", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return false;
                ConfigRestoreResult restored;
                try { restored = await Task.Run(() => backups.Restore(chosen.Path, App.ConfigDir)); }
                catch (Exception ex)
                {
                    AppLogger.LogException("Config", ex, $"Varukoopia taastamine: {chosen.Path}");
                    MessageBox.Show(this, "Taastamine ebaõnnestus – seaded jäid muutmata.\n\n" + ex.Message, "Taasta varukoopiast", MessageBoxButton.OK, MessageBoxImage.Error);
                    return false;
                }
                AppLogger.Log("Config", $"ConfigData taastatud varukoopiast {chosen.Path} ({restored.RestoredFiles.Count} faili); eelmine seis {restored.PreRestoreBackup}");
                await ReloadConfigAsync();
                MessageBox.Show(this, $"ConfigData taastatud: {restored.RestoredFiles.Count} faili.\n\nEelmine seis: {restored.PreRestoreBackup}"
                                      + (restored.KeptFiles.Count > 0 ? $"\n\nVarukoopias polnud ja jäid alles: {string.Join(", ", restored.KeptFiles)}" : ""),
                    "Taasta varukoopiast", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
            finally { _configLifecycleBusy = false; }
        }

        /// <summary>„Käivita konfiguratsiooni uuendus uuesti”: sunnitud uuendus (puuduvad võtmed ka ajakohase versiooniga,
        /// tühistab „Taasta vana” märke) → profiilivalik, kui masinad said uued võtmed → <see cref="ReloadConfigAsync"/>.</summary>
        public async Task<UpgradeResult?> RerunConfigUpgradeAsync()
        {
            if (_configLifecycleBusy) return null;
            _configLifecycleBusy = true;
            try
            {
                UpgradeResult result;
                // RunForced viskab ainult siis, kui failid jäid muutmata (varukoopia enne, asendus ühe tehinguna); olekufaili viga
                // pärast kirjutatud faile on result.StateError-is.
                try { result = await Task.Run(() => ConfigUpgrade.RunForced(App.ConfigDir)); }
                catch (Exception ex)
                {
                    AppLogger.LogException("Config", ex, "Konfiguratsiooni uuendus (uuesti)");
                    MessageBox.Show(this, "Konfiguratsiooni uuendus ebaõnnestus – seaded jäid muutmata.\n\n" + ex.Message,
                        "Konfiguratsiooni uuendus", MessageBoxButton.OK, MessageBoxImage.Error);
                    return null;
                }
                AppLogger.Log("Config", result.Summary());
                var warningList = result.Plan.Warnings.ToList();
                if (result.StateError.Length > 0) warningList.Add(result.StateError);
                if (result.Applied)
                {
                    try { await ReloadConfigAsync(); }
                    catch (Exception ex)
                    {
                        AppLogger.LogException("Config", ex, "Konfiguratsiooni uuesti laadimine pärast uuendust");
                        warningList.Add("Uuendatud seadete laadimine ebaõnnestus – taaskäivita programm. " + ex.Message);
                    }
                }
                bool pending = ConfigUpgrade.IsProfileChoicePending(ConfigUpgrade.StateFilePath, App.ConfigDir);
                string warnings = warningList.Count > 0 ? "\n\nHoiatused:\n• " + string.Join("\n• ", warningList) : string.Empty;
                MessageBox.Show(this, (result.Applied
                        ? $"Konfiguratsioon uuendatud: {result.Plan.Changes.Count(c => c.Kind != UpgradeChangeKinds.Note)} puuduvat võtit või kirjet lisati ({string.Join(", ", result.WrittenFiles)}).\nVarukoopia: {result.BackupZip}"
                        : result.SkipReason.Length > 0 ? result.SkipReason : "Konfiguratsioon on ajakohane: puuduvaid võtmeid ega kirjeid ei ole.") + warnings,
                    "Konfiguratsiooni uuendus", MessageBoxButton.OK, warningList.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                _configLifecycleBusy = false;
                if (pending) await ShowConfigUpgradeDialogAsync();
                return result;
            }
            finally { _configLifecycleBusy = false; }
        }

        /// <summary>Vana paigalduse kausta valik (paigalduse juur, <c>programm</c> või <c>ConfigData</c>); null = katkestati.</summary>
        public string? PickOldInstallationFolder()
        {
            var dlg = new OpenFolderDialog
            {
                Title = "Vali vana paigalduse kaust (või selle ConfigData)",
                Multiselect = false,
            };
            return dlg.ShowDialog(this) == true && Directory.Exists(dlg.FolderName) ? dlg.FolderName : null;
        }
    }
}
