using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;

namespace FinestSteelCalculator.App.Wpf
{
    // 2.7.33: pooleli töö kaitse. Kord minutis läheb salvestamata töö taastefaili (WorkRecovery), muutmata tööd ei kirjutata uuesti.
    public partial class MainWindow
    {
        private readonly WorkRecovery _recovery = new(Path.Combine(App.AppDataDir, "Pooleli"), WorkRecovery.ThisSession());
        private DispatcherTimer? _recoveryTimer;
        private int _savedState;            // töö seis viimasel salvestamisel, avamisel või uue projekti algul
        private int _recoveryState;         // viimati taastefaili kirjutatud seis
        private DateTime _recoveryAt = DateTime.MinValue;
        private bool _recoveryFailed;
        private int? _discardedState;       // seis, mille kaotsiminekuga kasutaja sulgemisel nõus oli („Jätka”)
        private readonly TaskCompletionSource _configReady = new();   // seaded, masinad ja materjalid on laetud

        /// <summary>Käivitab kaitse pärast akna avanemist: pakub eelmise töö taastamist ja alustab perioodilist kirjutamist. Testides ei kutsuta.</summary>
        internal void StartWorkRecovery()
        {
            if (_recoveryTimer != null) return;
            _savedState = WorkState();
            _recoveryTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
            _recoveryTimer.Tick += (_, _) => SaveRecovery();
            _recoveryTimer.Start();
            _ = OfferRecoveryWhenReadyAsync();
        }

        // Enne masinate ja materjalide laadimist taastatud töölt jääksid pink, mark ja paksus ära.
        private async Task OfferRecoveryWhenReadyAsync()
        {
            await _configReady.Task;
            await Dispatcher.InvokeAsync(OfferRecovery, DispatcherPriority.ApplicationIdle);
        }

        /// <summary>Kas töös on midagi, mida viimane salvestus (või avatud fail) ei sisalda. Ka Ui.Smoke loeb seda.</summary>
        public bool HasUnsavedWork => AllBatchRowCount() > 0 && WorkState() != _savedState;

        /// <summary>Töö on failis või serveris, asendatud või tühi: praegune seis on „salvestatud” ja taastefail läheb ära.</summary>
        public void MarkWorkSaved()
        {
            _savedState = _recoveryState = WorkState();
            try { _recovery.Clear(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLogger.Log("Projekt", "Taastefaili eemaldamine ebaõnnestus: " + ex.Message); }
        }

        /// <summary>Kõik, mida kasutaja saab muuta, ühe arvuna (odav: detaili jooni ei loeta).</summary>
        private int WorkState()
        {
            var h = new HashCode();
            void Row(CalcRowItem r)
            {
                h.Add(r.Id); h.Add(r.Name); h.Add(r.Quantity); h.Add(r.Width); h.Add(r.Height); h.Add(r.Thickness); h.Add(r.MaterialKey);
                h.Add(r.Operations); h.Add(r.OpsPrice); h.Add(r.Perimeter); h.Add(r.PierceCount); h.Add(r.AllowPartsInHoles); h.Add(r.Mirrorable); h.Add(r.TwinLineSetting);
                h.Add(r.AllowedAngles);
            }
            void Choice(params object?[] values) { foreach (var v in values) h.Add(v); }
            Choice(SharedState.SelectedMachineId, SharedState.SelectedCutGas, SharedState.SelectedClientName, SharedState.SelectedMaterialGroup, SharedState.SelectedMaterialMark,
                SharedState.SelectedMaterialTemper, SharedState.SelectedThicknessMm, SharedState.SelectedMaterialKey, SharedState.SelectedMaterialFilm, SharedState.SelectedMaterialAnodized,
                SharedState.PrimarySheetSizeText, SharedState.SecondarySheetSizeText, SharedState.TertiarySheetSizeText, SharedState.UseSecondarySheet, SharedState.UseTertiarySheet,
                SharedState.SheetPriorityMode, SharedState.SelectedWorkPlanName, SharedState.FinalCheck, SharedState.Batches.Count, SharedState.ActiveBatchIndex);
            h.Add(_nestPage.RulesText());
            foreach (var r in SharedState.CalcRows) Row(r);
            foreach (var sheet in SharedState.NestSheets)
            {
                Choice(sheet.Width, sheet.Height, sheet.RepeatCount, sheet.PlacedParts.Count);
                foreach (var p in sheet.PlacedParts) { h.Add(p.X); h.Add(p.Y); h.Add(p.AngleDegrees); h.Add(p.MirrorX); h.Add(p.MirrorY); h.Add(p.Part?.Id); }
            }
            for (int i = 0; i < SharedState.Batches.Count; i++)
            {
                if (i == SharedState.ActiveBatchIndex) continue;
                var b = SharedState.Batches[i];
                Choice(b.Snapshot.MachineId, b.Snapshot.SelectedMaterialMark, b.Snapshot.SelectedThicknessMm, b.Snapshot.SelectedMaterialKey, b.Snapshot.Rows?.Count);
                if (b.LiveRows != null) foreach (var r in b.LiveRows) Row(r);
            }
            return h.ToHashCode();
        }

        /// <summary>Perioodiline kirjutamine. Töö seisu ei muudeta (väljade sisu ei sünkroonita) ja arvutamise või partii vahetuse ajal ei kirjutata.</summary>
        internal void SaveRecovery() => SaveRecovery(closing: false);

        private void SaveRecovery(bool closing)
        {
            if (!closing && (_nestPage.IsBusy || _nestAllRunning || _switchingBatch || Mouse.Captured != null)) return;
            try
            {
                if (!HasUnsavedWork)
                {
                    if (!closing && AllBatchRowCount() == 0) _recovery.Clear();
                    return;
                }
                int state = WorkState();
                if (state == _recoveryState && (closing || DateTime.Now - _recoveryAt < TimeSpan.FromMinutes(10))) return;
                var data = CaptureProjectFile();
                if (SharedState.HasMultipleBatches)
                {
                    data.ActiveBatchIndex = SharedState.ActiveBatchIndex;
                    data.Batches = SharedState.Batches.Select((b, i) => i == SharedState.ActiveBatchIndex ? null : WithoutBatches(b.Snapshot)).ToList();
                }
                _recovery.Save(JsonSerializer.Serialize(data, _jsonOpts));
                _recoveryState = state;
                _recoveryAt = DateTime.Now;
                _recoveryFailed = false;
            }
            catch (Exception ex)
            {
                // Taastefail on lisakaitse: viga ei sega tööd, kuid läheb korra logisse ja olekureale.
                if (_recoveryFailed) return;
                _recoveryFailed = true;
                AppLogger.LogException("Projekt", ex, "Pooleli töö taastefaili kirjutamine");
                TxtStatus.Text = Tr("Pooleli töö taastefaili ei saanud kirjutada – salvesta projekt ise.", "The recovery file could not be written – save the project yourself.");
            }
        }

        /// <summary>Eelmisest seansist maha jäänud töö: küsitakse ainult siis, kui praegu ei ole ühtegi detaili (muidu jääb fail järgmiseks korraks alles).</summary>
        private void OfferRecovery()
        {
            try
            {
                foreach (var file in _recovery.Abandoned())
                {
                    if (AllBatchRowCount() > 0)
                    {
                        TxtStatus.Text = Tr("Eelmine salvestamata töö on alles: Fail → Taasta salvestamata töö.", "The previous unsaved work is kept: File → Restore unsaved work.");
                        return;
                    }
                    if (!TryRestore(file)) continue;
                    return;
                }
            }
            catch (Exception ex) { AppLogger.LogException("Projekt", ex, "Pooleli töö taastamine"); }
        }

        /// <summary>Küsib ja avab; true = taastatud. Loobumisel ja loetamatu faili korral läheb fail kausta „varem”.</summary>
        private bool TryRestore(FileInfo file)
        {
            string json = File.ReadAllText(file.FullName);
            ProjectFile? data = null;
            try { data = JsonSerializer.Deserialize<ProjectFile>(json); }
            catch (JsonException ex) { AppLogger.Log("Projekt", $"Taastefail {file.Name} ei ole loetav: {ex.Message}"); }
            int parts = (data?.Rows?.Count ?? 0) + (data?.Batches?.Sum(b => b?.Rows?.Count ?? 0) ?? 0);
            if (data == null || parts == 0 || !RecoverWorkDialog.Ask(this, data.SavedAt, parts, data.ClientName ?? string.Empty, _recovery.OldDir))
            {
                _recovery.SetAside(file);
                return false;
            }
            ApplyLoadedProject(json);
            EndSharedJob();
            _localProjectPath = null;
            Title = $"{CurrentBrandName} — {Tr("taastatud töö (salvestamata)", "restored work (not saved)")}";
            _savedState = 0;                 // taastatud töö on salvestamata
            _recoveryState = 0;
            TxtAutoSave.Text = Tr($"Taastatud {data.SavedAt:dd.MM HH:mm} seis", $"Restored state of {data.SavedAt:dd.MM HH:mm}");
            TxtStatus.Text = Tr("Töö taastatud: kontrolli kogused, materjal ja paigutus ning salvesta projekt.", "Work restored: check quantities, material and layout, then save the project.");
            AppLogger.Log("Projekt", $"Pooleli töö taastatud ({parts} detaili, seis {data.SavedAt:yyyy-MM-dd HH:mm})");
            SaveRecovery();                  // enne eelmise faili ära tõstmist on seis juba selle seansi failis
            _recovery.SetAside(file);
            return true;
        }

        /// <summary>Lehemeister suletakse. Taastefail kaob ainult siis, kui töö on salvestatud või kasutaja vastas sulgemisel „Jätka”. Windowsi
        /// sulgemisel ja programmi taaskäivitusel (teema, keel, uuendus) ei küsita: siis kirjutatakse värske taastefail ja töö pakutakse
        /// järgmisel käivitusel tagasi.</summary>
        internal void EndWorkRecovery()
        {
            if (_recoveryTimer == null) return;
            _recoveryTimer.Stop();
            _recoveryTimer = null;
            CommitFocusedField();
            if (!HasUnsavedWork || _discardedState == WorkState()) MarkWorkSaved();
            else SaveRecovery(closing: true);
        }

        /// <summary>Lehemeistri sulgemisel küsitud ja vastatud; false = jää avatuks.</summary>
        private bool ConfirmClosing(string caption)
        {
            _discardedState = null;
            if (!ConfirmUnsaved(caption)) return false;
            if (HasUnsavedWork) _discardedState = WorkState();
            return true;
        }

        private void MenuRestoreWork_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var file = _recovery.Abandoned().FirstOrDefault();
                if (file == null)
                {
                    MessageBox.Show(this, Tr("Salvestamata tööd, mida taastada, ei ole.\n\nVarem taastamata jäetud tööd on kaustas (ava: Fail → Ava projekt):\n", "There is no unsaved work to restore.\n\nEarlier work is kept in the folder (File → Open project):\n") + _recovery.OldDir,
                        Tr("Taasta töö", "Restore work"), MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                if (!ConfirmReplaceWork(Tr("Taasta töö", "Restore work"))) return;
                TryRestore(file);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Tr("Taasta töö", "Restore work"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Salvestamata töö asendamine: Salvesta, Jätka või Tühista; salvestatud tööl ei küsita. false = jää praeguse töö juurde.</summary>
        private bool ConfirmUnsaved(string caption)
        {
            CommitFocusedField();
            return !HasUnsavedWork || UnsavedProjectDialog.Ask(this, caption) switch
            {
                UnsavedProjectDialog.Answer.Save => SaveProject(askName: false),
                UnsavedProjectDialog.Answer.Continue => true,
                _ => false,
            };
        }

        /// <summary>Väli, mida parasjagu kirjutatakse (kogus, komplektid, klient, tabeli lahter), kehtib ka ilma Enterita: Ctrl+S, menüü ja
        /// sulgemine ei vii fookust väljast ära, seega jääks kirjutatud arv muidu salvestamata ja küsimata.</summary>
        private void CommitFocusedField()
        {
            try
            {
                var page = MainFrame.Content as DependencyObject;
                foreach (var field in new[] { FocusManager.GetFocusedElement(this), page == null ? null : FocusManager.GetFocusedElement(FocusManager.GetFocusScope(page)), Keyboard.FocusedElement }
                             .OfType<FrameworkElement>().Distinct().ToList())
                {
                    if (ReferenceEquals(field, TxtWsSets)) { CommitWorkspaceSets(); continue; }
                    if (CbClientNav.IsAncestorOf(field) || ReferenceEquals(field, CbClientNav)) { _ = CommitClientNavTextAsync(); continue; }
                    if (_calcPage.CommitFocusedField(field)) continue;
                    if (field is TextBox && field.GetBindingExpression(TextBox.TextProperty) is { ParentBinding.UpdateSourceTrigger: UpdateSourceTrigger.LostFocus or UpdateSourceTrigger.Default } text)
                        text.UpdateSource();
                }
            }
            catch (Exception ex) { AppLogger.LogException("Projekt", ex, "Pooleli välja kinnitamine"); }
        }
    }
}
