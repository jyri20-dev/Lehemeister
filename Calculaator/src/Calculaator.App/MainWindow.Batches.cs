using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// 2.7.31 partiid (Jüri 26.10): üks töö, mitu paksust ja masinat. Näiteks partii 1 = 10 faili 6 mm Star 12-l, partii 2 = 20 faili
    /// 15 mm Gaasil. Kalkulatsiooni ja Nestingu leht näitavad aktiivset partiid täpselt nagu varem ühte tööd (masin, materjal, mark,
    /// paksus, read, nesting); partiid vahetatakse vasakust detailide nimekirjast (Jüri 08.11, kiri v2: partii päis või detaili klõps, MainWindow.PartsList.cs). Vahetus jäädvustab aktiivse partii (<see cref="CaptureProjectFile"/>)
    /// ja taastab teise sama teed pidi, mida kasutab projekti avamine (<see cref="ApplyBatchProject"/>), nii et hind, lõikeaeg,
    /// lõppkontroll ja nesting töötavad iga partii sees muutmata. Monitori Excel ja nestingu XML/XLSX koondavad kõik partiid ühte faili
    /// (<see cref="CollectBatchesForExport"/>); projekti fail salvestab kõik partiid (<see cref="AttachBatchesForSave"/>).
    /// </summary>
    public partial class MainWindow
    {
        private bool _switchingBatch;
        /// <summary>„Nesti kõik partiid” käib (projekti avamine, uus töö ja pakkumise laadimine ootavad).</summary>
        private bool _nestAllRunning;
        /// <summary>Suureneb, kui partiide nimekiri asendatakse (avamine, uus töö, pakkumine): pooleli tsükkel ei jätka teise tööga.</summary>
        private int _batchGeneration;
        private string _batchListSignature = string.Empty;

        /// <summary>Kutsutakse konstruktorist: üks tühi partii ja koondekspordi kogumine.</summary>
        private void InitBatches()
        {
            if (SharedState.Batches.Count == 0)
                SharedState.Batches.Add(new ProductionBatch());
            SharedState.ActiveBatchIndex = 0;
            SharedState.CollectBatchesForExport = CollectBatchesForExport;
            // Nimekiri värskendub kella tiksuga (UpdateStatBar), eraldi sündmusi pole vaja.
            RefreshBatchList();
        }

        private static bool English => SharedState.Settings?.Language == "en";
        private static string Tr(string et, string en) => English ? en : et;

        // ─── Nimekiri ────────────────────────────────────────────────────────

        /// <summary>Partii andmed nimekirja päisele (endine töö riba vahekaart, 27.10 disain). <paramref name="State"/>: "nested" (nestitud, roheline täpp), "busy" (aktiivne partii
        /// arvutab või ootab automaatset ümberarvutust), "stale" (salvestatud nesting on vananenud) – mõlemad kollased –, "none" (nestimata, hall).</summary>
        public sealed record JobBatchTab(int Index, string Number, string Text, string ToolTip, bool IsActive, string State);

        private string BatchLabel(int index, bool shortLabel = false)
        {
            bool active = index == SharedState.ActiveBatchIndex;
            var snap = SharedState.Batches[index].Snapshot;
            string machineId = active ? SharedState.SelectedMachineId : snap.MachineId;
            string? machine = SharedState.Machines.FirstOrDefault(m => string.Equals(m.Id, machineId, StringComparison.OrdinalIgnoreCase))?.Name;
            string mark = active ? SharedState.SelectedMaterialMark : snap.SelectedMaterialMark;
            double? thickness = active ? SharedState.SelectedThicknessMm : snap.SelectedThicknessMm;
            int rows = active ? SharedState.CalcRows.Count : SharedState.Batches[index].LiveRows?.Count ?? snap.Rows?.Count ?? 0;
            // Rea oma paksus (STEP/BOX), kui üldvalik puudub ja kõigil ridadel on sama paksus.
            if (thickness is not > 0)
            {
                var own = (active ? SharedState.CalcRows.Select(r => r.Thickness)
                        : SharedState.Batches[index].LiveRows?.Select(r => r.Thickness) ?? (snap.Rows ?? new()).Select(r => r.Thickness))
                    .Where(t => t > 0).Distinct().ToList();
                if (own.Count == 1) thickness = own[0];
            }
            return shortLabel
                ? ProductionBatches.ShortLabel(index + 1, thickness, mark, machine, English)
                : ProductionBatches.Label(index + 1, thickness, mark, machine, rows, English);
        }

        /// <summary>Partii nestingu olek töö riba täpile; ainult odavad väljad (kell kutsub iga sekund).</summary>
        private string BatchNestState(int index)
        {
            if (index == SharedState.ActiveBatchIndex)
            {
                if (_nestPage.IsNestRecalculating) return "busy";
                if (_nestPage.IsNestCurrent) return "nested";
                return SharedState.NestSheets.Count > 0 ? "stale" : "none";
            }
            var b = SharedState.Batches[index];
            int sheets = b.LiveSheets?.Count ?? b.Snapshot.Nesting?.Sheets?.Count ?? 0;
            if (sheets == 0) return "none";
            return b.Snapshot.Nesting?.NestStale == true ? "stale" : "nested";
        }

        /// <summary>Partiide olek nimekirja päistele ja töö ribale (Jüri 08.11: päise vahekaartide asemel); muutmata sisuga ei tee midagi (kell kutsub iga sekund).</summary>
        private void RefreshBatchList()
        {
            if (TxtJobBarBatch == null || SharedState.Batches.Count == 0) return;
            var items = BatchTabItems();
            string signature = SharedState.ActiveBatchIndex + "|" + string.Join("\n", items.Select(x => x.State + "|" + x.ToolTip));
            if (signature == _batchListSignature) return;
            _batchListSignature = signature;
            var activeTab = items.FirstOrDefault(x => x.IsActive);
            TxtJobBarBatch.Text = activeTab == null ? string.Empty : BatchLabel(activeTab.Index) + " · " + BatchStateText(activeTab.State)
                + (SharedState.HasMultipleBatches ? Tr($" · {items.Count} partiid", $" · {items.Count} batches") : "");
            UpdateGroupHeaders(items);   // MainWindow.PartsList.cs
        }

        private static string BatchStateText(string state) => state switch
        {
            "nested" => Tr("nestitud", "nested"),
            "busy" => Tr("nesting arvutatakse", "nesting is being calculated"),
            "stale" => Tr("nesting vajab ümberarvutust", "nesting needs recalculating"),
            _ => Tr("nestimata", "not nested"),
        };

        /// <summary>Partiide andmed (number, nimi, olek, vihje) nimekirja päistele.</summary>
        private List<JobBatchTab> BatchTabItems()
            => SharedState.Batches.Select((b, i) =>
            {
                bool active = i == SharedState.ActiveBatchIndex;
                string state = BatchNestState(i);
                // Vahekaardil lühinimi ilma „Partii N” eesliiteta (number on eraldi hallina), vihjes täisnimi detailide arvuga.
                string text = BatchLabel(i, shortLabel: true);
                int cut = text.IndexOf(" · ", StringComparison.Ordinal);
                if (cut > 0) text = text[(cut + 3)..];
                string tip = BatchLabel(i) + " · " + BatchStateText(state) + "\n" + (active
                    ? Tr("Aktiivne partii: nesting ja Kalkulatsioon näitavad seda.", "Active batch: the nesting and the calculation show it.")
                    : Tr("Klõpsa partii detailil, et see partii avada (lõuendil detaili leht).", "Click a part of this batch to open it (the canvas shows the part's sheet)."));
                return new JobBatchTab(i, (i + 1).ToString(), text, tip, active, state);
            }).ToList();

        private static MenuItem BatchMenuItem(string header, string tip, RoutedEventHandler click)
        {
            var item = new MenuItem { Header = header, ToolTip = tip };
            item.Click += click;
            return item;
        }

        // ─── Vahetus ─────────────────────────────────────────────────────────

        /// <summary>Kas partiid saab praegu vahetada (nesting ei arvuta). Muidu olekureale teade.</summary>
        private bool CanSwitchBatch()
        {
            if (!_switchingBatch && !_nestPage.IsBusy && !_nestAllRunning) return true;
            TxtStatus.Text = Tr("Oota, kuni nesting lõpetab arvutamise – siis saab partiid vahetada.",
                "Wait until nesting has finished – then you can switch batches.");
            RefreshBatchList();
            return false;
        }

        internal bool ConfirmEmbeddedClose()
        {
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                MessageBox.Show(Tr("Oota, kuni pesitus lõpetab arvutamise.", "Wait until nesting has finished."));
                return false;
            }
            if (SharedState.CalcRows.Count == 0 && !SharedState.HasMultipleBatches) return true;
            return MessageBox.Show(
                Tr("Sulgedes läheb salvestamata kalkulaatori töö kaotsi. Kas sulged Lehemeistri?",
                    "Unsaved calculator work will be lost. Close Lehemeister?"),
                "Lehemeister", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        /// <summary>Kogu töö asendamise eeldus (projekti avamine, uus töö, pakkumise laadimine): nesting ei arvuta ja mitme partii korral
        /// kinnitab kasutaja, et teised partiid kaovad. false = jäta pooleli, midagi pole muudetud.</summary>
        public bool ConfirmReplaceWork(string action)
        {
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                MessageBox.Show(Tr($"{action}: oota, kuni nesting lõpetab arvutamise.", $"{action}: wait until nesting has finished."),
                    Tr("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
            if (!SharedState.HasMultipleBatches) return true;
            return MessageBox.Show(Tr($"{action} asendab kogu töö: kõik {SharedState.Batches.Count} partiid (detailid ja nestingud) lähevad kaotsi, kui neid pole projektina salvestatud.\n\nJätka?",
                    $"{action} replaces the whole job: all {SharedState.Batches.Count} batches (parts and nestings) are lost unless saved as a project.\n\nContinue?"),
                Tr("Partiid", "Batches"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        /// <summary>Jäädvustab aktiivse partii: valikud, read, nesting (projektifaili kujul) ning elavad read ja lehed.</summary>
        private void CaptureActiveBatch()
        {
            if (SharedState.Batches.Count == 0) return;
            if (SharedState.ActiveBatchIndex < 0 || SharedState.ActiveBatchIndex >= SharedState.Batches.Count) return;
            _nestPage.SyncSheetSettingsSilently();               // vigane väli jääb punaseks, hüpikakent vahetusel ei tule
            var batch = SharedState.Batches[SharedState.ActiveBatchIndex];
            batch.Snapshot = CaptureProjectFile();
            batch.Snapshot.ClientName = string.Empty;           // klient on terve töö oma (projekti faili ülemine väli)
            batch.LiveRows = SharedState.CalcRows.ToList();
            batch.LiveSheets = SharedState.NestSheets;
            var origin = SharedState.NestOrigin;
            bool hasNest = SharedState.NestSheets.Count > 0;
            batch.NestMachineId = hasNest ? origin?.MachineId ?? SharedState.SelectedMachineId : null;
            batch.NestThicknessMm = hasNest ? origin != null ? origin.ThicknessMm : SharedState.SelectedThicknessMm : null;
        }

        /// <summary>Avab partii <paramref name="index"/>: jäädvustab aktiivse ja laadib valitu lehtedele (praegune leht jääb ette). Kui laadimine
        /// ebaõnnestub, taastatakse eelmine partii (selle andmed jäävad puutumata) ja tagastatakse false.</summary>
        private bool ActivateBatch(int index, bool captureCurrent = true)
        {
            if (index < 0 || index >= SharedState.Batches.Count) return false;
            if (index == SharedState.ActiveBatchIndex && captureCurrent) return true;
            if (_switchingBatch || _nestPage.IsBusy) { CanSwitchBatch(); return false; }
            int previous = SharedState.ActiveBatchIndex;
            bool ok = false;
            _switchingBatch = true;
            try
            {
                if (captureCurrent) CaptureActiveBatch();
                LoadBatch(index);
                ok = true;
            }
            catch (Exception ex)
            {
                AppLogger.LogException("Partiid", ex, $"Partii {index + 1} avamine ebaõnnestus");
                // Pooleldi laaditud olekut ei tohi jäädvustada ühegi partii nimel: eelmine partii tagasi (selle hetktõmmis on just tehtud).
                try
                {
                    if (previous >= 0 && previous < SharedState.Batches.Count && previous != index) LoadBatch(previous);
                    else SharedState.ActiveBatchIndex = previous;
                }
                catch (Exception back) { AppLogger.LogException("Partiid", back, "Eelmise partii taastamine ebaõnnestus"); }
                MessageBox.Show(Tr($"Partii {index + 1} avamine ebaõnnestus:\n{ex.Message}", $"Opening batch {index + 1} failed:\n{ex.Message}"),
                    Tr("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { _switchingBatch = false; }
            _batchListSignature = string.Empty;
            RefreshBatchList();
            UpdateStatBar();
            if (ok)
            {
                TxtStatus.Text = Tr($"Avatud {BatchLabel(index)}.", $"Opened {BatchLabel(index)}.");
                AppLogger.Log("Partiid", $"Aktiivne partii: {BatchLabel(index)}");
            }
            return ok;
        }

        /// <summary>Partii laadimine lehtedele (ilma jäädvustamiseta). Erind jätab <see cref="SharedState.ActiveBatchIndex"/> kutsuja hooleks.</summary>
        private void LoadBatch(int index)
        {
            var batch = SharedState.Batches[index];
            string sheetPriority = NestPage.NormalizeSheetPriority(batch.Snapshot.SheetPriorityMode);
            if (batch.Snapshot.Nesting != null)
                batch.Snapshot.Nesting.SheetPriorityMode = NestPage.NormalizeSheetPriority(batch.Snapshot.Nesting.SheetPriorityMode);
            SharedState.ActiveBatchIndex = index;
            bool nested = ApplyBatchProject(batch.Snapshot, sheetPriority, batch.LiveRows);
            // H11: nesti päritolu on masin ja paksus, millega see arvutati (mitte partii praegune valik).
            if (nested && batch.NestMachineId != null)
                SharedState.NestOrigin = new NestOrigin(SharedState.NestSheets, batch.NestMachineId, batch.NestThicknessMm);
            // Pärast taastamist on read ja lehed elavad (failist avatud partii arvutati praeguste seadetega ümber).
            batch.LiveRows = SharedState.CalcRows.ToList();
            batch.LiveSheets = SharedState.NestSheets;
        }

        private void BtnBatchAdd_Click(object sender, RoutedEventArgs e)
        {
            if (!CreateBatch()) return;
            SetActivePage(BtnNesting, "Calculaator", _nestPage);
            TxtStatus.Text = Tr($"Uus partii {SharedState.ActiveBatchIndex + 1}: lohista failid vasakule (impordiaknas vali töökava ja materjal). Teised partiid jäävad alles.",
                $"New batch {SharedState.ActiveBatchIndex + 1}: drop files on the left (choose the work plan and material in the import window). Other batches are kept.");
        }

        /// <summary>Uus tühi partii (sama pink, materjal ja lehed, paksus valimata) ja selle avamine. false = ei saanud (nesting arvutab).</summary>
        private bool CreateBatch()
        {
            if (!CanSwitchBatch()) return false;
            _switchingBatch = true;
            try { CaptureActiveBatch(); }
            finally { _switchingBatch = false; }
            // Uus partii jätkab sama masina, materjali, margi, gaasi ja lehtedega; paksus jääb valimata („— paksus —”), sest just see
            // eristab partiid – operaator valib selle ja lisab failid.
            var current = SharedState.Batches[SharedState.ActiveBatchIndex].Snapshot;
            var snap = new ProjectFile
            {
                SavedAt = DateTime.Now,
                MachineId = current.MachineId,
                CutGas = current.CutGas,
                SelectedMaterialGroup = current.SelectedMaterialGroup,
                SelectedMaterialMark = current.SelectedMaterialMark,
                SelectedMaterialFilm = current.SelectedMaterialFilm,
                SelectedMaterialAnodized = current.SelectedMaterialAnodized,
                SelectedMaterialTemper = current.SelectedMaterialTemper,
                SelectedThicknessMm = null,
                PrimarySheetSizeText = current.PrimarySheetSizeText,
                SecondarySheetSizeText = current.SecondarySheetSizeText,
                TertiarySheetSizeText = current.TertiarySheetSizeText,
                AdditionalSheetSizes = new(current.AdditionalSheetSizes ?? new()),
                UseSecondarySheet = current.UseSecondarySheet,
                UseTertiarySheet = current.UseTertiarySheet,
                SheetPriorityMode = current.SheetPriorityMode,
                WorkPlanName = current.WorkPlanName,
                Nesting = null,
                Rows = new(),
            };
            SharedState.Batches.Add(new ProductionBatch { Snapshot = snap, LiveRows = new(), LiveSheets = Array.Empty<NestSheet>() });
            int index = SharedState.Batches.Count - 1;
            if (ActivateBatch(index, captureCurrent: false)) return true;
            SharedState.Batches.RemoveAt(index);   // avamine ebaõnnestus: tühja partiid ei jäeta
            _batchListSignature = string.Empty;
            RefreshBatchList();
            return false;
        }

        private void BtnBatchRemove_Click(object sender, RoutedEventArgs e)
        {
            if (SharedState.Batches.Count <= 1 || !CanSwitchBatch()) return;
            int index = SharedState.ActiveBatchIndex;
            string label = BatchLabel(index);
            if (MessageBox.Show(Tr($"Eemaldada {label} koos detailide ja nestinguga?\nTeised partiid jäävad alles.",
                    $"Remove {label} with its parts and nesting?\nOther batches are kept."),
                    Tr("Eemalda partii", "Remove batch"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            SharedState.Batches.RemoveAt(index);
            int next = Math.Min(index, SharedState.Batches.Count - 1);
            SharedState.ActiveBatchIndex = -1;                       // eemaldatud partiid ei jäädvustata
            if (!ActivateBatch(next, captureCurrent: false))
                SharedState.ActiveBatchIndex = next;                 // näidatav sisu jääb, nimekiri osutab olemasolevale partiile
            AppLogger.Log("Partiid", $"Eemaldatud: {label}");
            TxtStatus.Text = Tr($"Eemaldatud: {label}.", $"Removed: {label}.");
        }

        /// <summary>„Nesti kõik partiid”: iga partii (millel on detaile) nestitakse järjest selle partii enda paksuse, masina ja lehtedega;
        /// lõpus avaneb uuesti partii, mis oli enne aktiivne. Partii, mille nesting ei õnnestunud, on kokkuvõttes nimega.</summary>
        private async void BtnBatchNestAll_Click(object sender, RoutedEventArgs e)
        {
            if (!CanSwitchBatch()) { _nestPage.AutoNestEnabled = true; return; }   // kutsuja võis taimeri välja lülitada (import, jagamine)
            int original = SharedState.ActiveBatchIndex;
            int generation = _batchGeneration;
            var done = new List<string>();
            var failed = new List<string>();
            bool aborted = false;
            _batchListLocked = true;                          // partii vahetus (ja partii menüü) käib ainult selle tsükli kaudu (Jüri 08.11: nimekiri)
            try
            {
                SetActivePage(BtnNesting, "Calculaator", _nestPage);
                _nestPage.AutoNestEnabled = false;            // tsükkel arvutab ise; taimer ei tohi partii arvutust katkestada
                for (int i = 0; i < SharedState.Batches.Count; i++)
                {
                    if (!ActivateBatch(i)) { failed.Add(BatchLabel(i, shortLabel: true)); continue; }
                    if (SharedState.CalcRows.Count == 0) continue;
                    TxtStatus.Text = Tr($"Nestin {BatchLabel(i)} ({i + 1}/{SharedState.Batches.Count}) …", $"Nesting {BatchLabel(i)} ({i + 1}/{SharedState.Batches.Count}) …");
                    _nestAllRunning = true;
                    try { await _nestPage.BuildNestForBatchAsync(); }
                    finally { _nestAllRunning = false; }
                    if (generation != _batchGeneration) { aborted = true; break; }   // töö asendati vahepeal
                    // Nesting on ajakohane = arvutati (ka siis, kui senine paigutus jäeti kehtivana alles); muidu jäi arvutus tegemata
                    // (vigane väli, lõppkontroll „Tagasi” jms). Viite võrdlus luges alles jäetud paigutuse ekslikult nestimata jäänuks.
                    (_nestPage.IsNestCurrent && SharedState.NestSheets.Count > 0 ? done : failed).Add(BatchLabel(i, shortLabel: true));
                }
            }
            finally
            {
                _batchListLocked = false;
                _nestPage.AutoNestEnabled = true;
                if (!aborted) ActivateBatch(Math.Clamp(original, 0, SharedState.Batches.Count - 1));
            }
            if (aborted) return;
            string summary = Tr($"Nestitud {done.Count} partiid", $"Nested {done.Count} batches")
                + (failed.Count > 0 ? Tr($"; nestimata: {string.Join(", ", failed)} (ava partii ja vaata Nestingu olekurida)",
                    $"; not nested: {string.Join(", ", failed)} (open the batch and check the Nesting status line)") : "") + ".";
            TxtStatus.Text = summary;
            AppLogger.Log("Partiid", summary);
            if (failed.Count > 0)
                MessageBox.Show(summary, Tr("Nesti kõik partiid", "Nest all batches"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // ─── Projekt ─────────────────────────────────────────────────────────

        /// <summary>Uus töö või pakkumise laadimine: üks partii (praegune sisu), teised kaovad.</summary>
        private void ResetBatchesToSingle()
        {
            _batchGeneration++;
            SharedState.Batches.Clear();
            SharedState.Batches.Add(new ProductionBatch());
            SharedState.ActiveBatchIndex = 0;
            _batchListSignature = string.Empty;
            RefreshBatchList();
        }

        /// <summary>Projekti avamine: failis olevad partiid (aktiivse koht = faili enda väljad). Vanas failis üks partii.</summary>
        private void ResetBatchesFromProject(ProjectFile data)
        {
            _batchGeneration++;
            _batchListSignature = string.Empty;
            SharedState.Batches.Clear();
            var list = data.Batches;
            if (list is not { Count: > 1 })
            {
                SharedState.Batches.Add(new ProductionBatch { Snapshot = data });
                SharedState.ActiveBatchIndex = 0;
                return;
            }
            int active = Math.Clamp(data.ActiveBatchIndex, 0, list.Count - 1);
            for (int i = 0; i < list.Count; i++)
            {
                var snap = i == active ? data : list[i] ?? new ProjectFile { Rows = new() };
                if (i != active) snap.Batches = null;            // partii sees partiisid pole
                SharedState.Batches.Add(new ProductionBatch { Snapshot = snap });
            }
            SharedState.ActiveBatchIndex = active;
            AppLogger.Log("Partiid", $"Projektis {list.Count} partiid, aktiivne {active + 1}");
        }

        /// <summary>Salvestus: mitme partiiga töös lisatakse kõik partiid (aktiivse koht null – see on faili enda väljad). Ühe partiiga failis
        /// partiide välju ei kirjutata (ProjectFile JsonIgnore), fail on sama mis varem.</summary>
        private void AttachBatchesForSave(ProjectFile data)
        {
            if (!SharedState.HasMultipleBatches) return;
            _switchingBatch = true;
            try { CaptureActiveBatch(); }
            finally { _switchingBatch = false; }
            data.ActiveBatchIndex = SharedState.ActiveBatchIndex;
            data.Batches = SharedState.Batches.Select((b, i) => i == SharedState.ActiveBatchIndex ? null : WithoutBatches(b.Snapshot)).ToList();
        }

        private static ProjectFile? WithoutBatches(ProjectFile snap)
        {
            snap.Batches = null;
            snap.ClientName = string.Empty;
            return snap;
        }

        /// <summary>Kõigi partiide ridade arv (salvestuse „pole midagi salvestada” kontroll).</summary>
        private int AllBatchRowCount()
            => SharedState.Batches.Select((b, i) => i == SharedState.ActiveBatchIndex ? SharedState.CalcRows.Count
                : b.LiveRows?.Count ?? b.Snapshot.Rows?.Count ?? 0).Sum();

        // ─── Koondeksport ────────────────────────────────────────────────────

        /// <summary>Kõigi partiide andmed koondekspordiks. Iga mitteaktiivne partii avatakse korra, et hind ja lõikeaeg oleksid arvutatud
        /// praeguste seadete, masinate, materjalide ja LTT tabeliga (nagu projekti avamisel); siis naaseb aktiivne partii. null = mõnda partiid ei
        /// saanud avada (nesting arvutab või laadimise viga) – eksport katkeb, et ükski partii vaikselt failist välja ei jääks.</summary>
        private IReadOnlyList<BatchExportData>? CollectBatchesForExport()
        {
            if (SharedState.Batches.Count == 0) return Array.Empty<BatchExportData>();
            if (_nestPage.IsBusy || _nestAllRunning || _switchingBatch)
            {
                MessageBox.Show(Tr("Eksport: oota, kuni nesting lõpetab arvutamise.", "Export: wait until nesting has finished."),
                    Tr("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            int original = SharedState.ActiveBatchIndex;
            _switchingBatch = true;
            try { CaptureActiveBatch(); }
            finally { _switchingBatch = false; }
            // 2.7.31: vananenud nestinguga partii (muudatus jäi arvutamata) ei lähe koondfaili.
            var stale = SharedState.Batches.Select((b, i) => (b, i)).Where(x => x.b.Snapshot.Nesting?.NestStale == true)
                .Select(x => BatchLabel(x.i, shortLabel: true)).ToList();
            if (stale.Count > 0)
            {
                MessageBox.Show(Tr("Eksport katkestatud – nende partiide nesting ei vasta praegustele andmetele. Ava partii ja oota, kuni nesting on uuesti arvutatud:\n",
                        "Export cancelled – the nesting of these batches does not match the current data. Open the batch and wait until it is recalculated:\n")
                    + string.Join("\n", stale.Select(f => "• " + f)), Tr("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            var failed = new List<string>();
            if (SharedState.Batches.Count > 1)
            {
                for (int i = 0; i < SharedState.Batches.Count; i++)
                {
                    if (i == original) continue;
                    TxtStatus.Text = Tr($"Arvutan partii {i + 1} ekspordiks …", $"Calculating batch {i + 1} for export …");
                    if (!ActivateBatch(i)) failed.Add(BatchLabel(i, shortLabel: true));
                }
                if (!ActivateBatch(original)) failed.Add(BatchLabel(original, shortLabel: true));
            }
            if (failed.Count > 0)
            {
                MessageBox.Show(Tr("Eksport katkestatud – neid partiisid ei saanud arvutada:\n", "Export cancelled – these batches could not be calculated:\n")
                    + string.Join("\n", failed.Select(f => "• " + f)), Tr("Partiid", "Batches"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            return SharedState.Batches.Select((b, i) =>
            {
                var machine = SharedState.Machines.FirstOrDefault(m => string.Equals(m.Id, b.Snapshot.MachineId, StringComparison.OrdinalIgnoreCase));
                return new BatchExportData(i + 1, BatchLabel(i, shortLabel: true), machine, CutTimeModel.NormalizeGas(b.Snapshot.CutGas),
                    (IReadOnlyList<CalcRowItem>?)b.LiveRows ?? Array.Empty<CalcRowItem>(), b.LiveSheets ?? Array.Empty<NestSheet>(), i == SharedState.ActiveBatchIndex,
                    TwinLineLayout: b.Snapshot.Nesting?.LayoutRules?.TwinLine == true);
            }).ToList();
        }

        /// <summary>Töö riba parem plokk (klient + eksport) sama lai kui nestingu parem paan (NestPage kitsendab selle alla 1100 px 240-le).</summary>
        internal void SetJobBarRightWidth(double width)
        {
            if (JobBarRight != null && Math.Abs(JobBarRight.Width - width) > 0.5) JobBarRight.Width = width;
        }
    }
}
