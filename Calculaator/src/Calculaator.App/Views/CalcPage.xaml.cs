using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Polyline = System.Windows.Shapes.Polyline;
using Rectangle = System.Windows.Shapes.Rectangle;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views
{
    public partial class CalcPage : Page
    {
        /// <summary>MainWindow subscribes to this to switch to Nesting page.</summary>
        public event Action? NavigateToNestingRequested;

        private readonly IDxfImportService _dxf;
        private readonly ObservableCollection<CalcRowItem> _rows = SharedState.CalcRows;
        private CalcRowItem? _lastBreakdownRow;
        private CalcResult? _lastBreakdownResult;
        private bool _updatingSelectedQuantity;
        private int _prevKit = 1;
        // Komplektide skaleerimise alus rea kohta: kogus ja komplektide arv, millest skaleeritakse, ning viimati seatud
        // kogus. Kui rea kogus erineb viimati seatust (muudeti käsitsi, liideti importimisel), on see uus alus.
        private readonly Dictionary<CalcRowItem, (int Quantity, int Kit, int Applied)> _kitBase = new();

        public CalcPage(IDxfImportService dxf)
        {
            InitializeComponent();
            _dxf = dxf;
            PartsGrid.ItemsSource = _rows;
            LoadColumnPreferences();
            _rows.CollectionChanged += (_, _) => RefreshSummary();
            RefreshSummary();
            ClearPreview();
            ClearBreakdown();
            ApplyPricingVisibility();
            // Leht taasnavigeerimisel (Frame.Navigate samale lehele) tõuseb Loaded uuesti — nii jõuab
            // Masinate lehel muudetud "Näita hinda" seade ja vasaku menüüriba "Klient" valik siia ka
            // ilma rakendust taaskäivitamata.
            Loaded += (_, _) => { ApplyPricingVisibility(); PopulateClientCombo(); };
            SharedState.SelectedClientChanged += () => Dispatcher.Invoke(PopulateClientCombo);
        }

        /// <summary>Peidab/näitab hinnaga seotud UI-d vastavalt SharedState.Settings.ShowPricing
        /// (lülitatakse Masinate lehelt). Kogused, ajad, kaalud ja muu tehniline info jäävad alati nähtavaks.</summary>
        public void ApplyPricingVisibility()
        {
            bool show = SharedState.Settings.ShowPricing;
            var vis = show ? Visibility.Visible : Visibility.Collapsed;

            CardUnitPrice.Visibility = vis;
            CardTotalPrice.Visibility = vis;
            SummaryCardsGrid.Columns = show ? 6 : 4;      // 2.7.16: kuus kaarti (MASINA AEG, KOGUAEG); CalcPage.TotalTime.cs hoiab sama arvu
            ApplyColumnPreferences();
            PricingBreakdownPanel.Visibility = vis;
        }

        // ─── Klient (Monitor-ekspordi veerg H) ─────────────────────────────────
        // Sama SharedState.Clients / SelectedClientName, mida vasaku menüüriba "KLIENT" combo
        // (MainWindow.CbClientNav) ja "Kliendid" leht kasutavad — kõik kolm püsivad kettal samas
        // clients.json-is ja värskenduvad üksteise muudatustest lehe(vahetuse)l.
        private bool _loadingClientCombo;

        private void PopulateClientCombo()
        {
            _loadingClientCombo = true;
            try
            {
                var sorted = SharedState.Clients.OrderBy(c => c.Name).ToList();
                CbClient.ItemsSource = null;
                CbClient.ItemsSource = sorted;
                var match = sorted.FirstOrDefault(c =>
                    string.Equals(c.Name, SharedState.SelectedClientName, StringComparison.OrdinalIgnoreCase));
                if (match != null) CbClient.SelectedItem = match;
                else CbClient.Text = SharedState.SelectedClientName;
            }
            finally { _loadingClientCombo = false; }
        }

        private void CbClient_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (_loadingClientCombo) return;
            if (CbClient.SelectedItem is ClientConfig c)
            {
                SharedState.SelectedClientName = c.Name;
                SharedState.RaiseSelectedClientChanged();
            }
        }

        private void CbClient_LostFocus(object s, RoutedEventArgs e) => _ = CommitClientTextAsync();

        /// <summary>Pooleli kirjutatud klient või tabeli lahter kehtima (MainWindow.CommitFocusedField); false = väli ei ole siit.</summary>
        internal bool CommitFocusedField(FrameworkElement field)
        {
            if (ReferenceEquals(field, CbClient) || CbClient.IsAncestorOf(field)) { _ = CommitClientTextAsync(); return true; }
            if (!PartsGrid.IsAncestorOf(field)) return false;
            PartsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            PartsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            return true;
        }

        private void CbClient_KeyDown(object s, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter) _ = CommitClientTextAsync();
        }

        /// <summary>Kui kasutaja kirjutas combosse nime, mida nimekirjas veel pole, lisatakse see kohe uue
        /// kliendina ja salvestatakse clients.json-i — vali valikust või loo uus, lisa lihtsalt nimi.</summary>
        private async Task CommitClientTextAsync()
        {
            if (_loadingClientCombo) return;
            string text = (CbClient.Text ?? string.Empty).Trim();
            if (text.Length == 0) { SharedState.SelectedClientName = string.Empty; return; }

            var existing = SharedState.Clients.FirstOrDefault(c =>
                string.Equals(c.Name, text, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                SharedState.SelectedClientName = existing.Name;
                SharedState.RaiseSelectedClientChanged();
                return;
            }

            var client = new ClientConfig { Name = text };
            SharedState.Clients = SharedState.Clients.Append(client).OrderBy(c => c.Name).ToList();
            SharedState.SelectedClientName = client.Name;
            try
            {
                var repo = ServiceLocator.Get<SettingsRepository>();
                await repo.SaveClientsAsync(SharedState.Clients);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Klienti ei salvestatud: {ex.Message}", "Kliendi salvestamine",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                try { SharedState.Clients = (await ServiceLocator.Get<SettingsRepository>().LoadClientsAsync()).ToList(); }
                catch { /* näita algne salvestusviga */ }
            }
            PopulateClientCombo();
            SharedState.RaiseSelectedClientChanged();
        }

        private ComboBox? MaterialThicknessCombo => FindName("CbMaterialThickness") as ComboBox ?? CbMaterialVariant;
        private ComboBox? PrimarySheetCombo => FindName("CbSheetPrimary") as ComboBox;
        private ComboBox? SecondarySheetCombo => FindName("CbSheetSecondary") as ComboBox;
        private ComboBox? ThirdSheetCombo => FindName("CbSheetThird") as ComboBox;
        private ComboBox? SheetPriorityCombo => FindName("CbSheetPriority") as ComboBox;
        private CheckBox? UseSecondSheetCheck => FindName("ChkUseSecondSheet") as CheckBox;
        private CheckBox? UseThirdSheetCheck => FindName("ChkUseThirdSheet") as CheckBox;
        private Canvas? PreviewCanvasControl => FindName("PreviewCanvas") as Canvas;

        private static void SetText(object? control, string value)
        {
            switch (control)
            {
                case TextBlock tb:
                    tb.Text = value;
                    break;
                case TextBox tx:
                    tx.Text = value;
                    break;
            }
        }

        public void OnConfigLoaded()
        {
            Dispatcher.Invoke(() =>
            {
                // 2.7.28: konfiguratsiooni uuesti laadimine ei tohi salvestatud/valitud paksust kustutada (programmiline taastamine, mitte
                // kasutaja valik): paksus ja ridade paksus jäävad, kui sama materjal (rühm ja mark) on pärast laadimist valitud.
                var keepThickness = SharedState.SelectedThicknessMm;
                string keepGroup = SharedState.SelectedMaterialGroup, keepMark = SharedState.SelectedMaterialMark;
                _suppressThicknessClear = true;
                try { PopulateMaterialGroupCombo(); }
                finally { _suppressThicknessClear = false; }
                if (keepThickness is > 0 && SharedState.SelectedMaterialGroup == keepGroup && SharedState.SelectedMaterialMark == keepMark)
                {
                    SharedState.SelectedThicknessMm = keepThickness;
                    PopulateThicknessCombo();
                    UpdateSharedSelections();
                    RefreshAvailableSheetSizes();
                }
                PopulateMachineCombo();
                PopulateSheetSizeCombos(SharedState.GetAllSheetSizes().ToList());
                if (UseSecondSheetCheck != null) UseSecondSheetCheck.IsChecked = SharedState.UseSecondarySheet;
                if (UseThirdSheetCheck != null) UseThirdSheetCheck.IsChecked = SharedState.UseTertiarySheet;
                SelectSheetPriorityMode(SharedState.SheetPriorityMode);
                UpdateSheetUiState();
                ApplyPricingVisibility();
                PopulateClientCombo();
            });
        }

        /// <summary>Masinate loend muutus (Masinad leht: salvestus, lisamine, eemaldamine, import): masinavalik uuesti
        /// SharedState.Machines'ist; sama masin jääb valituks, eemaldatud või välja lülitatud masina asemel esimene;
        /// valik arvutab read ümber.</summary>
        public void OnMachinesChanged() => Dispatcher.Invoke(PopulateMachineCombo);

        /// <summary>Seaded muutusid (Seaded leht: salvestus või settings.json import; lõikeaja allikas, marginaal, hinna nähtavus —
        /// SharedState.Settings on juba uus): hinna nähtavus ja kõik read ümber.</summary>
        public void OnSettingsChanged() => Dispatcher.Invoke(() =>
        {
            ApplyPricingVisibility();
            if (SharedState.Settings?.ShowMaterialTemperFilter != true) SharedState.SelectedMaterialTemper = string.Empty;
            PopulateTemperCombo(); PopulateThicknessCombo(); UpdateSharedSelections(); RefreshAvailableSheetSizes(); RecalcAll();
        });

        public void OnProjectLoaded()
        {
            Dispatcher.Invoke(() =>
            {
                // F-07: Sünkroniseeri kõik UI kontrollid SharedState'ist pärast projekti avamist.
                // PopulateMachineCombo + PopulateMaterialGroupCombo loevad SharedState.SelectedXxx
                // ja seavad combod õigele väärtusele. Gaas enne masinat: masina valik arvutab read ümber.
                var savedCutTime = SavedCutTime();               // 2.7.16: salvestatud lõikeaeg enne ümberarvutust (ptk 6.2)
                SyncCutGasComboFromState();
                PopulateMachineCombo();
                SyncMaterialCombosFromState();
                PopulateClientCombo();
                TakeOverProjectFinalCheck(savedCutTime.CutMin, savedCutTime.Rows);   // 2.7.16: projekti kinnitus, lõikeaja muutus
                RefreshStepLiveNotes();                                              // STEP-ridade märked praeguse valiku järgi

                PartsGrid.Items.Refresh();
                RefreshSummary();
                ClearPreview();
                ClearBreakdown();
            });
        }

        /// <summary>
        /// F-07: Taasta materjalivaliku combod SharedState'ist.
        /// Kutsutakse pärast projekti avamist et UI näitaks salvestatud valikuid.
        /// </summary>
        private bool _restoringMaterial;
        private void SyncMaterialCombosFromState()
        {
            _restoringMaterial = true;
            _carriedThickness = null;   // projekt/pakkumine annab oma paksuse, eelmise valiku oma ei kandu üle
            try
            {
                if ((SharedState.SelectedMaterialFilm || SharedState.SelectedMaterialAnodized)
                    && !SharedState.SelectedMaterialMark.EndsWith(" anodeeritud", StringComparison.OrdinalIgnoreCase))
                    SharedState.SelectedMaterialMark = MaterialSelection.Alloy(SharedState.SelectedMaterialMark) + " anodeeritud";
                CbMaterialGroup.SelectedItem = SharedState.SelectedMaterialGroup;
                var marks = SharedState.Materials.Where(m => m.GroupLabel == SharedState.SelectedMaterialGroup)
                    .Select(MaterialSelection.DisplayGrade).Where(m => m.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m).ToList();
                marks.Insert(0, "— mark —");
                CbMaterialMark.ItemsSource = marks;
                CbMaterialMark.SelectedItem = SharedState.SelectedMaterialMark;
                PopulateTemperCombo();
                // „Automaatne” on partii omadus: paksus valimata ja kõigil ridadel oma paksus (ülevaatus 27.10: lipp ei tohi tulla eelmisest partiist).
                _thicknessAuto = SharedState.SelectedThicknessMm == null && _rows.Count > 0 && _rows.All(FinalCheckInputBuilder.HasOwnThickness);
                PopulateThicknessCombo();
            }
            finally { _restoringMaterial = false; }
            RefreshAvailableSheetSizes();
            UpdateSharedSelections();
            RecalcAll();
        }

        public void OpenCadImportDialog()
            => BtnImportCad_Click(this, new RoutedEventArgs());

        /// <summary>Uus LTT tabel (Lõikeparameetrite leht): kõik read arvutatakse ümber.</summary>
        public void OnCuttingParametersChanged()
            => Dispatcher.Invoke(RecalcAll);

        /// <summary>Kontuurid LTT aja jaoks: impordist; vanal projektil või BOX-il tuletatakse Outlines-ist (ja jäetakse meelde);
        /// ilma geomeetriata real null (PricingService hindab ristküliku + aukudega, märgitud „kontuurideta hinnang”).</summary>
        internal static IReadOnlyList<ContourInfo>? ContoursFor(CalcRowItem row)
        {
            if (row.Contours.Count > 0)
                return row.OpenCutPaths.Count == 0 ? row.Contours : row.Contours.Where(c => !c.IsOpen)
                    .Concat(row.OpenCutPaths.Select(p => ContourGeometry.Analyze(p.Points, false, false))).ToList();
            if (row.Outlines.Count > 0)
            {
                var derived = ContourGeometry.FromOutlines(row.Outlines);
                if (derived.Count > 0)
                {
                    row.Contours = derived;
                    if (row.OpenCutPaths.Count > 0) return derived.Concat(row.OpenCutPaths.Select(p => ContourGeometry.Analyze(p.Points, false, false))).ToList();
                    return derived;
                }
            }
            return null;
        }

        /// <summary>Kasutaja on selles seansis juba nõustunud eksportima ilma LTT tabelita: ei küsita iga ekspordi eel uuesti.</summary>
        private static bool _lttTableMissingAccepted;

        /// <summary>LTT grupiga seotud masinal hoiatab enne eksporti ridadest, mille aeg ei tule LTT tabelist
        /// (Monitor saab TruTopsiga võrreldava aja ainult LTT-st); ka read „LTT, torge puudub” (torge 0 s) on nimekirjas.
        /// Kui tabel on üldse importimata, küsitakse seansis ühe korra (nõustumise järel mitte enam).
        /// Tagastab false, kui kasutaja loobub.</summary>
        internal static bool ConfirmLttCoverage(MachineConfig? machine, IEnumerable<CalcRowItem> rows)
        {
            // 2.7.16: ainult masinal, mille järjekorras on LTT esimene (Star 12 ja Fiiber ei nurise; lisamärkus p 4).
            if (!IsLttFirst(machine, SharedState.Settings)) return true;
            if (SharedState.CuttingParameters == null) return true;
            if (machine == null || !LttCutTimeModel.IsMapped(machine)) return true;
            bool tableMissing = SharedState.CuttingParameters == null;
            if (tableMissing && _lttTableMissingAccepted) return true;
            var notLtt = rows.Where(r => r.CutTimeStatus != CutTimeStatuses.Ltt).ToList();
            if (notLtt.Count == 0) return true;
            string names = string.Join("\n", notLtt.Take(10).Select(r =>
                $"• {r.Name}: {(r.CutTimeStatus.Length > 0 ? r.CutTimeStatus : "arvutamata")}"
                + (r.CutTimeSource.Length > 0 ? $" – {r.CutTimeSource}" : "")))
                + (notLtt.Count > 10 ? $"\n… ja veel {notLtt.Count - 10}" : "");
            string table = tableMissing ? "LTT tabel on importimata (Lõikeparameetrid leht); selles seansis rohkem ei küsita.\n\n" : "";
            var answer = MessageBox.Show(
                $"{notLtt.Count} detaili aeg ei ole LTT tabelist (masin {machine.Name} on seotud {machine.LttLabel}):\n{names}\n\n"
                + table + "Kas ekspordid ikkagi?",
                "Lõikeaeg ei ole LTT-st", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            bool yes = answer == MessageBoxResult.Yes;
            if (yes && tableMissing) _lttTableMissingAccepted = true;
            return yes;
        }

        /// <summary>Mitteblokeerivad märked ekspordi olekusse / „Valmis” teatesse (ei küsi midagi), LTT grupiga masinal kaks eraldi
        /// loendust: detailid, mille lõikeaeg ei tule LTT tabelist (tabel importimata — ConfirmLttCoverage ei hoiata siis — või rida
        /// puudub), ja detailid olekuga <see cref="CutTimeStatuses.LttPierceMissing"/>, mille aeg ON LTT-st, aga torkeaeg puudub
        /// (torge 0 s). Torke lause jääb ära (<paramref name="includePierceMissing"/> false), kui MonitorSheetWriter juba hoiatab
        /// sama asja eest (<see cref="WriterWarnsPierceMissing"/>). Tühi = masin pole LTT-ga seotud või kõik ajad on LTT-st torkeajaga.</summary>
        public static List<string> LttCoverageWarnings(MachineConfig? machine, IEnumerable<string?> cutTimeStatuses,
            bool english = false, bool includePierceMissing = true)
        {
            var warnings = new List<string>();
            if (machine == null || !LttCutTimeModel.IsMapped(machine)) return warnings;
            var statuses = cutTimeStatuses.ToList();
            int notLtt = statuses.Count(s => s != CutTimeStatuses.Ltt && s != CutTimeStatuses.LttPierceMissing);
            if (notLtt > 0)
                warnings.Add(english
                    ? $"{Parts(notLtt)}: cutting time is not from the TruTops LTT table (LTT table not imported / row missing)"
                    : $"{notLtt} detaili lõikeaeg ei ole TruTops LTT tabelist (LTT tabel importimata / rida puudub)");
            int noPierce = includePierceMissing ? statuses.Count(s => s == CutTimeStatuses.LttPierceMissing) : 0;
            if (noPierce > 0)
                warnings.Add(english
                    ? $"{Parts(noPierce)}: LTT time has no pierce time (pierce counted as 0 s)"
                    : $"{noPierce} detaili LTT ajal puudub torkeaeg (torge arvestatud 0 s)");
            return warnings;

            static string Parts(int count) => count == 1 ? "1 part" : $"{count} parts";
        }

        /// <summary>Sama ühe reana („ · ” vahel) ekspordi olekusse; null, kui hoiatust pole.</summary>
        public static string? LttCoverageWarning(MachineConfig? machine, IEnumerable<string?> cutTimeStatuses,
            bool english = false, bool includePierceMissing = true)
        {
            var warnings = LttCoverageWarnings(machine, cutTimeStatuses, english, includePierceMissing);
            return warnings.Count == 0 ? null : string.Join(" · ", warnings);
        }

        /// <summary>Kas MonitorSheetWriter hoiatab ise torkeaja puudumisest („… puudub torkeaeg …”): siis LTT-katvuse torke lauset
        /// samasse olekusse/teatesse teist korda ei lisata. Kirjutaja sõnastust siin ei muudeta (Monitori vorming on püsiv).</summary>
        public static bool WriterWarnsPierceMissing(IEnumerable<string> writerWarnings)
            => writerWarnings.Any(w => w.Contains("puudub torkeaeg", StringComparison.Ordinal));

        // ─── Combod ──────────────────────────────────────────────────────────

        private void PopulateMaterialGroupCombo()
        {
            var groups = SharedState.Materials
                .Select(m => m.GroupLabel).Distinct().OrderBy(g => g).ToList();
            groups.Insert(0, "— materjal —");
            CbMaterialGroup.ItemsSource = groups;

            if (!string.IsNullOrWhiteSpace(SharedState.SelectedMaterialGroup) && groups.Contains(SharedState.SelectedMaterialGroup))
                CbMaterialGroup.SelectedItem = SharedState.SelectedMaterialGroup;
            else
                CbMaterialGroup.SelectedIndex = 0;
        }

        private void PopulateMachineCombo()
        {
            string selectedId = SharedState.SelectedMachineId;
            CbMachine.ItemsSource = null;
            CbMachine.ItemsSource = SharedState.Machines;
            CbMachine.DisplayMemberPath = "Name";
            if (SharedState.Machines.Count == 0) { SharedState.SelectedMachineId = string.Empty; return; }

            // F-01: Taasta viimati kasutatud masin SharedState'ist (mitte alati index 0).
            // See tagab, et projekt avamisel / state taastamisel kasutatakse õiget masinat.
            var restored = SharedState.Machines.FirstOrDefault(
                m => m.Id == selectedId);

            if (restored != null)
            {
                CbMachine.SelectedItem = restored;
            }
            else
            {
                CbMachine.SelectedIndex = -1;
                SharedState.SelectedMachineId = string.Empty;
            }
        }

        private void CbMaterialGroup_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (_restoringMaterial) return;
            var grp = CbMaterialGroup.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(grp) || grp.StartsWith('—'))
                return;
            if (!string.Equals(grp, SharedState.SelectedMaterialGroup, StringComparison.Ordinal))
                ClearThicknessSelection();   // 2.7.28: uus materjal = paksus tuleb uuesti valida

            var marks = SharedState.Materials
                .Where(m => m.GroupLabel == grp)
                .Select(MaterialSelection.DisplayGrade).Where(m => m.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            marks.Insert(0, "— mark —");
            CbMaterialMark.ItemsSource = marks;

            if (!string.IsNullOrWhiteSpace(SharedState.SelectedMaterialMark) && marks.Contains(SharedState.SelectedMaterialMark))
                CbMaterialMark.SelectedItem = SharedState.SelectedMaterialMark;
            else
                CbMaterialMark.SelectedIndex = 0;

            RefreshAvailableSheetSizes();
            UpdateSharedSelections();
        }

        private void CbMaterialMark_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (_restoringMaterial) return;
            // 2.7.28: uus mark = paksus tuleb uuesti valida (5 mm teras ja 5 mm alumiinium on eri hind ja kaal). Nullitakse ainult siis, kui valitud mark
            // erineb SharedState'ist; ComboBoxi ItemsSource'i asendamise vahepealne null-valik ei ole kasutaja valik.
            if (CbMaterialMark.SelectedItem is string newMark && !string.Equals(newMark, SharedState.SelectedMaterialMark, StringComparison.OrdinalIgnoreCase))
            {
                ClearThicknessSelection();
                SharedState.SelectedMaterialKey = string.Empty;   // teine mark: varem valitud täpne laokirje enam ei kehti
            }
            PopulateTemperCombo();
            PopulateThicknessCombo();
            RefreshAvailableSheetSizes();
            UpdateSharedSelections();
            RecalcAll();
        }

        private void CbMaterialThickness_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (_restoringMaterial || _populatingThickness) return;
            _carriedThickness = null;   // operaatori enda valik (ka „— paksus —”) asendab materjali vahetusest kaasa võetud paksuse
            _thicknessAuto = string.Equals(MaterialThicknessCombo?.SelectedItem as string, AutoThicknessLabel, StringComparison.Ordinal);
            if (TryGetSelectedThickness(out var thickness))
                ApplyThicknessToRows(thickness);
            else if (!_thicknessAuto)
                ClearRowThickness();   // 2.7.28: „— paksus —” = paksus valimata; read ei hoia endist valikut
            // „Automaatne”: read jäävad oma paksusega

            RefreshAvailableSheetSizes();
            UpdateSharedSelections();
            RecalcAll();
            if (_thicknessAuto && AutoThicknessChosen is { } chosen) Dispatcher.BeginInvoke(chosen);   // valiku käitlejast väljas: partiideks jagamise küsimus

            if (PartsGrid.SelectedItem is CalcRowItem sel)
                ShowPreview(sel);
        }

        private void CbMaterialVariant_SelectionChanged(object s, SelectionChangedEventArgs e)
            => CbMaterialThickness_SelectionChanged(s, e);

        private void CbSheetPrimary_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            UpdateSharedSelections();
        }

        private void CbSheetSecondary_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            UpdateSharedSelections();
        }

        private void CbSheetThird_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            UpdateSharedSelections();
        }

        private void ChkUseSecondSheet_Changed(object s, RoutedEventArgs e)
        {
            UpdateSheetUiState();
            UpdateSharedSelections();
        }

        private void ChkUseThirdSheet_Changed(object s, RoutedEventArgs e)
        {
            UpdateSheetUiState();
            UpdateSharedSelections();
        }

        private void CbSheetPriority_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            UpdateSharedSelections();
        }

        private void CbMachine_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            SharedState.SelectedMachineId = (CbMachine.SelectedItem as MachineConfig)?.Id ?? string.Empty;
            RecalcAll();
        }

        private void CbCutGas_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            SharedState.SelectedCutGas = ((s as ComboBox)?.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
            if (IsLoaded) RecalcAll();
        }

        /// <summary>Gaasi valik projektist (SharedState.SelectedCutGas); tundmatu väärtus = automaatne.</summary>
        private void SyncCutGasComboFromState()
        {
            var items = CbCutGas.Items.OfType<ComboBoxItem>().ToList();
            var item = items.FirstOrDefault(i => string.Equals(i.Tag as string, SharedState.SelectedCutGas, StringComparison.OrdinalIgnoreCase))
                       ?? items.FirstOrDefault(i => string.IsNullOrEmpty(i.Tag as string));
            if (item != null && !ReferenceEquals(CbCutGas.SelectedItem, item))
                CbCutGas.SelectedItem = item;
            SharedState.SelectedCutGas = item?.Tag as string ?? string.Empty;
        }

        private MachineConfig? GetSelectedMachine() =>
            CbMachine.SelectedItem as MachineConfig;

        private MaterialConfig? GetMaterialForRow(CalcRowItem row)
        {
            if (row.SourceType == "BOX")
            {
                string code = row.SourceMeta.TryGetValue("box_material", out var source) ? source.ToString() ?? "" : "";
                return SharedState.Materials.FirstOrDefault(m =>
                    string.Equals(m.Mark, code, StringComparison.OrdinalIgnoreCase)
                    && Math.Abs(m.ThicknessMm - row.Thickness) < 0.001);
            }

            var grp = CbMaterialGroup.SelectedItem as string;
            var mark = CbMaterialMark.SelectedItem as string;
            double desiredThickness = row.Thickness;
            // STEP-i plaadil on oma paksus (STEP-import): materjalikirje on selle paksusega, mitte valitud paksusega (muidu tuleks hind segu
            // rea kaalust ja valitud paksuse kirjest).
            if (!FinalCheckInputBuilder.HasOwnThickness(row) && TryGetSelectedThickness(out var selectedThickness))
                desiredThickness = selectedThickness;

            if (grp != null && !grp.StartsWith('—') && mark != null && !mark.StartsWith('—'))
            {
                var exact = SharedState.ChosenFirst().FirstOrDefault(m =>
                    m.GroupLabel == grp && MaterialSelection.MatchesDisplay(m, mark, SharedState.SelectedMaterialTemper) &&
                    Math.Abs(m.ThicknessMm - desiredThickness) < 0.001);
                if (exact != null) return exact;

                return null; // Unavailable thickness/film combination must never use another stock row.
            }

            if (!string.IsNullOrEmpty(row.MaterialKey))
                return SharedState.Materials.FirstOrDefault(m => m.Key == row.MaterialKey);

            return null;
        }

        private bool _populatingTemper;
        private void PopulateTemperCombo()
        {
            if (CbMaterialTemper == null) return;
            _populatingTemper = true;
            try
            {
                bool show = SharedState.Settings?.ShowMaterialTemperFilter == true || !string.IsNullOrEmpty(SharedState.SelectedMaterialTemper);
                CbMaterialTemper.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                var values = SharedState.Materials.Where(m => m.GroupLabel == CbMaterialGroup.SelectedItem as string
                    && MaterialSelection.MatchesDisplay(m, CbMaterialMark.SelectedItem as string))
                    .Select(m => MaterialSelection.Temper(m.Mark)).Where(t => t.Length > 0).Distinct().OrderBy(t => t).ToList();
                values.Insert(0, "Kõik seisundid");
                CbMaterialTemper.ItemsSource = values;
                string selected = SharedState.SelectedMaterialTemper;
                CbMaterialTemper.SelectedItem = show && values.Contains(selected) ? selected : values[0];
                SharedState.SelectedMaterialTemper = CbMaterialTemper.SelectedIndex > 0 ? CbMaterialTemper.SelectedItem as string ?? "" : "";
            }
            finally { _populatingTemper = false; }
        }

        private void CbMaterialTemper_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_restoringMaterial) return;
            if (_populatingTemper || CbMaterialVariant == null) return;
            string newTemper = CbMaterialTemper.SelectedIndex > 0 ? CbMaterialTemper.SelectedItem as string ?? "" : "";
            if (!string.Equals(newTemper, SharedState.SelectedMaterialTemper, StringComparison.Ordinal))
                ClearThicknessSelection();   // 2.7.28: uus seisund = paksus tuleb uuesti valida
            SharedState.SelectedMaterialTemper = newTemper;
            PopulateThicknessCombo();
            RefreshAvailableSheetSizes();
            UpdateSharedSelections();
            RecalcAll();
        }

        private void PopulateThicknessCombo()
        {
            var grp = CbMaterialGroup.SelectedItem as string;
            var mark = CbMaterialMark.SelectedItem as string;

            var values = SharedState.Materials
                .Where(m => m.GroupLabel == grp && MaterialSelection.MatchesDisplay(m, mark, SharedState.SelectedMaterialTemper))
                .Select(m => m.ThicknessMm)
                .Distinct()
                .OrderBy(v => v)
                .ToList();

            var combo = MaterialThicknessCombo;
            if (combo == null)
                return;

            // 2.7.28: programm ei vali paksust ise. Combo jääb „— paksus —”, kui operaator (või projekti/pakkumise taastamine ehk SharedState)
            // ei ole paksust andnud; väärtus võetakse enne nimekirja asendamist, sest ItemsSource'i vahetus annab vahepealse tühja valiku.
            // 2.7.30 (Jüri 21.10, vastus 20): materjali, margi või seisundi vahetusel jääb eelmine paksus alles, kui see on uues valikus olemas.
            double? wanted = SharedState.SelectedThicknessMm ?? _carriedThickness;
            var items = values.Select(v => $"{v:0.##} mm").ToList();   // väikseimast suurimani (0,5 mm … 130 mm)
            items.Insert(0, "— paksus —");
            if (values.Count > 0) items.Add(AutoThicknessLabel);
            _populatingThickness = true;
            try
            {
                combo.ItemsSource = items;
                combo.ToolTip = values.Count == 0 ? "Selle margi ja kilevalikuga laokirjet ei leitud. Muuda marki või kilevalikut." : "Vali paksus millimeetrites.";

                if (wanted is double t && values.Any(v => Math.Abs(v - t) < 0.001))
                {
                    combo.SelectedItem = $"{t:0.##} mm";
                    _thicknessAuto = false;
                    _carriedThickness = null; _droppedThickness = null;
                }
                else
                {
                    combo.SelectedIndex = _thicknessAuto && values.Count > 0 ? items.Count - 1 : 0;
                    // Valik on pooleli (nt materjal vahetus, mark veel valimata): paksus oodatakse uue margi nimekirjani. Täielikus valikus seda
                    // paksust pole: see nullitakse ja operaatorile öeldakse, et tuleb valida uus paksus.
                    if (_carriedThickness is double carried && values.Count > 0) { _droppedThickness = carried; _carriedThickness = null; }
                }
            }
            finally { _populatingThickness = false; }

            // Taastatud/säilinud valik kirjutatakse ridadele nagu varem valiku sündmus; projekti avamisel (_restoringMaterial) jäävad
            // ridade salvestatud paksused alles.
            if (!_restoringMaterial && TryGetSelectedThickness(out var applied))
                ApplyThicknessToRows(applied);
            UpdateThicknessHint();
        }

        private bool _populatingThickness;
        /// <summary>Paksuse valiku viimane valik „Automaatne” (Jüri 27.10): paksust ei määrata kogu tabelile, iga rida hoiab oma paksust (failist, korrastaja
        /// kaustast või tabelis muudetuna) ja hind, kaal ning lõikeaeg tulevad selle paksusega materjalikirjest.</summary>
        private bool _thicknessAuto;
        /// <summary>Täidetakse töölaual: operaator valis paksuseks „Automaatne” (mitme paksuse korral pakutakse partiideks jagamist).</summary>
        internal Action? AutoThicknessChosen { get; set; }
        internal const string AutoThicknessLabel = "Automaatne";
        /// <summary>Konfiguratsiooni uuesti laadimine: materjali „muutus” ei ole kasutaja valik, paksus ei nullita.</summary>
        private bool _suppressThicknessClear;

        /// <summary>STEP-i plaat hoiab oma paksust (STEP-import): paksuse valik ei kirjuta seda üle, selle hind tuleb rea paksuse kirjest.</summary>
        private void ApplyThicknessToRows(double thickness)
        {
            foreach (var row in _rows.Where(r => !FinalCheckInputBuilder.HasOwnThickness(r)))
                row.Thickness = thickness;
        }

        private void ClearRowThickness()
        {
            foreach (var row in _rows.Where(r => !FinalCheckInputBuilder.HasOwnThickness(r)))
                row.Thickness = 0;
        }

        /// <summary>2.7.30 (Jüri 21.10, vastus 20): materjali, margi või seisundi vahetusest kaasa võetud eelmine paksus, kuni uus valik on täielik
        /// (<see cref="PopulateThicknessCombo"/> valib selle uuesti, kui see on uues nimekirjas).</summary>
        private double? _carriedThickness;
        /// <summary>Eelmine paksus, mida uues valikus ei olnud: vihje „Vali uus paksus”, kuni operaator paksuse valib.</summary>
        private double? _droppedThickness;

        /// <summary>2.7.28: kasutaja vahetas materjali, marki või seisundit: ridade paksus nullitakse ja programm ei vali paksust ise.
        /// 2.7.30 (vastus 20): eelmine paksus võetakse kaasa ja <see cref="PopulateThicknessCombo"/> taastab selle, kui see on ka uues valikus;
        /// muidu jääb „— paksus —” ja vihje ütleb, et tuleb valida uus paksus.</summary>
        private void ClearThicknessSelection()
        {
            if (_suppressThicknessClear) return;
            _carriedThickness = SharedState.SelectedThicknessMm ?? _carriedThickness;
            _droppedThickness = null;
            SharedState.SelectedThicknessMm = null;
            if (!_thicknessAuto) ClearRowThickness();   // „Automaatne”: read hoiavad oma paksust ka materjali vahetusel
        }

        private bool _thicknessBorderRed;
        /// <summary>Punane ääris ja vihje „Vali paksus”, kui tabelis on ridu ja paksus on valimata. Tavaline ääris on XAML-i teemaressurss
        /// (ThemeService vahetab paletti jooksvalt): see seatakse tagasi ressursiviitena, mitte jäädvustatud pintslina.</summary>
        private void UpdateThicknessHint()
        {
            var combo = MaterialThicknessCombo;
            if (combo == null) return;
            // S0: punane ainult siis, kui mõnel real paksus puudub (read oma paksusega ei vaja üldvalikut).
            bool missing = _rows.Any(r => r.ThicknessMissing) && !TryGetSelectedThickness(out _);
            if (missing && !_thicknessBorderRed) { combo.SetResourceReference(Control.BorderBrushProperty, "Theme.Named.DangerBrush"); _thicknessBorderRed = true; }
            else if (!missing && _thicknessBorderRed) { combo.SetResourceReference(Control.BorderBrushProperty, "Theme.BorderBrush.7AADEB"); _thicknessBorderRed = false; }
            if (missing)
                combo.ToolTip = "Vali paksus";
            else if (combo.ToolTip as string == "Vali paksus")
                combo.ToolTip = "Vali paksus millimeetrites.";
            if (TryGetSelectedThickness(out _)) _droppedThickness = null;
            if (FindName("TxtThicknessNotice") is TextBlock notice)
            {
                notice.Visibility = _droppedThickness != null ? Visibility.Visible : Visibility.Collapsed;
                notice.ToolTip = _droppedThickness is double dropped
                    ? SharedState.Settings?.Language == "en"
                        ? $"The previous thickness {dropped:0.##} mm is not available for this material. Select a new thickness."
                        : $"Eelmist paksust {dropped:0.##} mm selles materjalivalikus ei ole. Vali uus paksus."
                    : null;
            }
        }

        private bool TryGetSelectedThickness(out double thickness)
        {
            thickness = 0;
            var selected = MaterialThicknessCombo?.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(selected) || selected.StartsWith('—') || selected == AutoThicknessLabel)
                return false;

            return NumberInput.TryParse(selected, out thickness, "mm") && thickness > 0;
        }

        private void RefreshAvailableSheetSizes()
        {
            var grp = CbMaterialGroup.SelectedItem as string;
            var mark = CbMaterialMark.SelectedItem as string;
            var mats = SharedState.Materials.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(grp) && !grp.StartsWith('—'))
                mats = mats.Where(m => m.GroupLabel == grp);
            if (!string.IsNullOrWhiteSpace(mark) && !mark.StartsWith('—'))
                mats = mats.Where(m => MaterialSelection.MatchesDisplay(m, mark, SharedState.SelectedMaterialTemper));
            if (TryGetSelectedThickness(out var thickness))
                mats = mats.Where(m => Math.Abs(m.ThicknessMm - thickness) < 0.001);

            var sizes = mats
                .SelectMany(m => m.SheetSizes ?? new List<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(SharedState.NormalizeSheetSize)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => SharedState.ParseSheetSizeOrZero(s).Width * SharedState.ParseSheetSizeOrZero(s).Height)
                .ThenBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (sizes.Count == 0)
                sizes = SharedState.GetAllSheetSizes().ToList();

            PopulateSheetSizeCombos(sizes);
        }

        private void PopulateSheetSizeCombos(List<string> sizes)
        {
            sizes = sizes
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(SharedState.NormalizeSheetSize)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => SharedState.ParseSheetSizeOrZero(s).Width * SharedState.ParseSheetSizeOrZero(s).Height)
                .ToList();

            if (sizes.Count == 0)
                sizes.Add("3000x1500");

            if (PrimarySheetCombo == null || SecondarySheetCombo == null || ThirdSheetCombo == null)
                return;

            PrimarySheetCombo.ItemsSource = sizes;
            SecondarySheetCombo.ItemsSource = sizes;
            ThirdSheetCombo.ItemsSource = sizes;

            if (sizes.Contains(SharedState.PrimarySheetSizeText, StringComparer.OrdinalIgnoreCase))
                PrimarySheetCombo.SelectedItem = SharedState.PrimarySheetSizeText;
            else
                PrimarySheetCombo.SelectedIndex = Math.Min(1, sizes.Count - 1);

            if (sizes.Contains(SharedState.SecondarySheetSizeText, StringComparer.OrdinalIgnoreCase))
                SecondarySheetCombo.SelectedItem = SharedState.SecondarySheetSizeText;
            else if (sizes.Count > 1)
                SecondarySheetCombo.SelectedIndex = sizes.Count - 1;
            else
                SecondarySheetCombo.SelectedIndex = 0;

            if (sizes.Contains(SharedState.TertiarySheetSizeText, StringComparer.OrdinalIgnoreCase))
                ThirdSheetCombo.SelectedItem = SharedState.TertiarySheetSizeText;
            else if (sizes.Count > 2)
                ThirdSheetCombo.SelectedIndex = sizes.Count - 2;
            else
                ThirdSheetCombo.SelectedIndex = 0;

            SelectSheetPriorityMode(SharedState.SheetPriorityMode);
        }

        private void UpdateSheetUiState()
        {
            bool useSecond = UseSecondSheetCheck?.IsChecked == true;
            bool useThird = UseThirdSheetCheck?.IsChecked == true;
            if (SecondarySheetCombo != null)
            {
                SecondarySheetCombo.IsEnabled = useSecond;
                SecondarySheetCombo.Opacity = useSecond ? 1.0 : 0.6;
            }
            if (ThirdSheetCombo != null)
            {
                ThirdSheetCombo.IsEnabled = useThird;
                ThirdSheetCombo.Opacity = useThird ? 1.0 : 0.6;
            }
        }

        private void SelectSheetPriorityMode(string? mode)
        {
            if (SheetPriorityCombo == null)
                return;

            foreach (var item in SheetPriorityCombo.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag as string, mode, StringComparison.OrdinalIgnoreCase))
                {
                    SheetPriorityCombo.SelectedItem = item;
                    return;
                }
            }

            SheetPriorityCombo.SelectedIndex = 0;
        }

        private void UpdateSharedSelections()
        {
            SharedState.SelectedMaterialGroup = (CbMaterialGroup.SelectedItem as string) ?? string.Empty;
            SharedState.SelectedMaterialMark = (CbMaterialMark.SelectedItem as string) ?? string.Empty;
            SharedState.SelectedMaterialFilm = false;
            SharedState.SelectedMaterialAnodized = false;
            SharedState.SelectedThicknessMm = TryGetSelectedThickness(out var thickness) ? thickness : null;

            if (PrimarySheetCombo?.SelectedItem is string primary && !string.IsNullOrWhiteSpace(primary))
                SharedState.PrimarySheetSizeText = SharedState.NormalizeSheetSize(primary);
            if (SecondarySheetCombo?.SelectedItem is string secondary)
                SharedState.SecondarySheetSizeText = SharedState.NormalizeSheetSize(secondary);
            if (ThirdSheetCombo?.SelectedItem is string tertiary)
                SharedState.TertiarySheetSizeText = SharedState.NormalizeSheetSize(tertiary);

            SharedState.UseSecondarySheet = UseSecondSheetCheck?.IsChecked == true;
            SharedState.UseTertiarySheet = UseThirdSheetCheck?.IsChecked == true;
            SharedState.SheetPriorityMode = (SheetPriorityCombo?.SelectedItem as ComboBoxItem)?.Tag as string ?? SharedState.SheetPriorityMode;
            UpdateThicknessHint();
        }

        // ─── Komplektid ───────────────────────────────────────────────────────

        private const string KitCountError = "Komplektide arv peab olema positiivne täisarv (nt 2).";

        private void ApplyKitCount(int newKit)
        {
            if (newKit < 1 || newKit == _prevKit)
                return;

            // Skaleeritakse alusest, mitte eelmisest ümardatud kogusest: 3 → 2 → 3 komplekti annab algse koguse tagasi.
            var present = _rows.ToHashSet();
            foreach (var gone in _kitBase.Keys.Where(r => !present.Contains(r)).ToList())
                _kitBase.Remove(gone);
            foreach (var row in _rows)
            {
                if (!_kitBase.TryGetValue(row, out var basis) || basis.Applied != row.Quantity)
                    basis = (row.Quantity, _prevKit, row.Quantity);
                int quantity = Math.Max(1, (int)Math.Round((double)basis.Quantity * newKit / basis.Kit));
                row.Quantity = quantity;
                _kitBase[row] = (basis.Quantity, basis.Kit, quantity);
            }

            _prevKit = newKit;
            TxtSetsLabel.Text = newKit == 1 ? "komplekt" : "komplekti";
            PartsGrid.Items.Refresh();
            RecalcAll();
        }

        // Kirjutamise ajal ainult kontroll. Kogused muutuvad Enteriga või väljalt lahkudes, mitte iga klahvivajutusega
        // (muidu rakendus "12" kirjutades enne "1" ja iga vahepealne arv ümardas koguseid).
        private void TxtSets_TextChanged(object s, TextChangedEventArgs e)
            => InputFeedback.Integer(s as TextBox, out _, KitCountError, n => n >= 1);

        private void TxtSets_KeyDown(object s, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter)
                return;
            CommitKitCount();
            e.Handled = true;
        }

        private void TxtSets_LostKeyboardFocus(object s, System.Windows.Input.KeyboardFocusChangedEventArgs e) => CommitKitCount();

        private void CommitKitCount()
        {
            // Loetamatu arv jääb punaseks ega muuda koguseid.
            if (InputFeedback.Integer(TxtSets, out int newKit, KitCountError, n => n >= 1))
                ApplyKitCount(newKit);
        }

        private void TxtDefaultQuantity_TextChanged(object s, TextChangedEventArgs e)
        {
            if (!IsLoaded || PartsGrid == null || _updatingSelectedQuantity)
                return;
            if (!InputFeedback.Integer(TxtDefaultQuantity, out int qty, "Kogus peab olema positiivne täisarv (nt 10).", n => n >= 1))
                return;

            foreach (var selected in PartsGrid.SelectedItems.OfType<CalcRowItem>().ToList())
            {
                selected.Quantity = qty;
                RecalcRow(selected);
            }
            RefreshSummary();
            PartsGrid.Items.Refresh();
        }

        // ─── Import ──────────────────────────────────────────────────────────

        private async void BtnImportCad_Click(object sender, RoutedEventArgs e)
        {
            string? language = SharedState.Settings?.Language;
            var dlg = new OpenFileDialog
            {
                Title = UiLanguage.Translate(StepTexts.PickTitle, language),
                Filter = UiLanguage.Translate(StepTexts.PickFilter, language),
                Multiselect = true
            };
            if (dlg.ShowDialog() != true) return;
            await ImportCadFilesAsync(dlg.FileNames);
        }

        /// <summary>Import of one selection of CAD files (the file dialog of "CAD fail"). STEP-import (tulemas 2.7.27): STEP files go to their own worker and
        /// the parts dialog (CalcPage.Step.cs); DWG (Jüri's batch cleaner), DXF and BOX go as in Jüri's 2.7.26. A mixed selection (DWG + DXF + BOX + STEP) is
        /// done in this order: first the DWG / DXF / BOX files (one cleaner window, one units dialog, one summary, the rows in one pass), then the STEP files
        /// (their own worker and parts dialog); when the user cancels the first part, the STEP part is not started. False = cancelled.</summary>
        internal async Task<bool> ImportCadFilesAsync(IReadOnlyList<string> fileNames)
        {
            var stepFiles = fileNames.Where(IsStepFile).ToList();
            string[] cadFiles = fileNames.Where(file => !IsStepFile(file)).ToArray();
            bool openNesting = false;
            if (cadFiles.Length > 0)
            {
                // S1: sildiga DXF/DWG joonised (PART_NAME või positsioonitabel) läbi sorteerija dialoogi; ülejäänud vana teed.
                var routed = await RouteThroughSorterAsync(cadFiles);
                if (routed == null) return false;
                string[] files = routed.Remaining.Concat(routed.Exported.Keys).ToArray();
                if (files.Length > 0 && !await ImportDxfBoxFilesAsync(files, routed.Exported.Count == 0 ? null
                        : (file, result) => { if (routed.Exported.TryGetValue(file, out var row)) ApplySorterPart(row, result); })) return false;
                ReportSorterProblems(routed);
                openNesting = routed.OpenNesting && routed.Exported.Count > 0;
            }
            if (stepFiles.Count > 0) await ImportStepFilesAsync(stepFiles, Window.GetWindow(this));
            if (openNesting) OpenNestingAfterSorter();
            return true;
        }

        /// <summary>The DWG batch cleaner of Jüri (a modal window): the cleaned parts, null when the user cancelled it. A test replaces it (<see cref="StepImportHooks.CleanDwg"/>).</summary>
        private List<Part>? CleanDwgFiles(string[] dwgFiles)
        {
            if (StepImportHooks.CleanDwg is { } clean) return clean(dwgFiles);
            var cleaner = new DrawingBatchPreparationWindow(dwgFiles) { Owner = Window.GetWindow(this), AddWhenClear = true };
            return cleaner.ShowDialog() == true ? cleaner.ResultParts : null;
        }

        /// <summary>DWG- (hulgipuhastaja), DXF- ja BOX-failide import (loetud, ühikud kinnitatud, read lisatud). False: kasutaja katkestas
        /// või tabel tühjendati ja ülejäänud failide import (STEP) jäetakse vahele.</summary>
        /// <param name="annotate">S0: täiendab iga loetud tulemust (korrastaja väljundkaust: nimi, kogus ja paksus kaustast) enne ühikute
        /// dialoogi ja ka pärast ühikute tõttu uuesti lugemist.</param>
        private async Task<bool> ImportDxfBoxFilesAsync(string[] fileNames, Action<string, DxfParseResult>? annotate = null)
        {
            var parsed = new List<(string File, DxfParseResult Result)>();
            var failed = new List<(string File, string Error)>();
            var preparedDwg = new List<(string File, DxfParseResult Result)>();
            // 2.7.34: ka DXF, mis on konstruktsiooniprogrammi eksport (iga objekt omas nimelises plokis, mitu vaadet ja mõõdud), läheb puhastajasse.
            var dwgFiles = fileNames.Where(f => string.Equals(Path.GetExtension(f), ".dwg", StringComparison.OrdinalIgnoreCase) || StructuredExportReducer.IsNamedBlockExport(f)).ToArray();
            if (dwgFiles.Length > 0)
            {
                var cleanedParts = CleanDwgFiles(dwgFiles);
                if (cleanedParts == null) return false;
                foreach (var part in cleanedParts)
                {
                    string source = part.SourceMeta.TryGetValue("prepared_source", out var original) ? Convert.ToString(original) ?? "" : "";
                    part.FilePath = source;
                    preparedDwg.Add((source, new DxfParseResult { Part = part }));
                }
            }
            var directFiles = fileNames.Except(dwgFiles, StringComparer.OrdinalIgnoreCase).ToArray();
            bool quantityFromName = ImportPreferences.QuantityFromFileName;   // kiri v2: linnuke „Võta kogus failinimest” (impordiaken), muidu kogus 1
            var importWatch = System.Diagnostics.Stopwatch.StartNew();   // Jüri 28.10 kasutusandmed: failide lugemise kestus (ilma dialoogideta)
            using (var progress = new DxfImportProgress(Window.GetWindow(this), directFiles.Length))
            {
                for (int n = 0; n < directFiles.Length; n++)
                {
                    string file = directFiles[n];
                    progress.Report(n + 1, file);
                    try
                    {
                        var result = await _dxf.ParseAsync(file, null, progress.Token);
                        ApplyFileNameQuantity(file, result, quantityFromName);   // „detail_16TK.dxf”, „plaat-4 pcs v2.dxf”: kogus failinimest (linnukesega)
                        annotate?.Invoke(file, result);
                        parsed.Add((file, result));
                    }
                    catch (OperationCanceledException)
                    {
                        AppLogger.Log("Import", $"Import katkestati kasutaja poolt ({n} / {directFiles.Length} faili loetud).");
                        return false;
                    }
                    catch (Exception ex)
                    {
                        failed.Add((file, ex.Message));
                        AppLogger.LogException("Import", ex, $"Detaili import ebaõnnestus: {file}");
                        UsageTelemetry.Error(ex, "import");   // ainult tüüp ja koht – failinimi ja teade jäävad logisse
                    }
                }
            }
            if (directFiles.Length > 0)
                UsageTelemetry.Timing("import_dxf", importWatch.Elapsed.TotalMilliseconds, $"{directFiles.Length} faili, {failed.Count} viga");

            // Kiri v2 (Jüri 08.11): failide nimekirja aken („Laetavad failid”) on eemaldatud – import algab kohe, kogus failist või
            // failinimest (linnukesega), muidu 1. Joonise ühik on millimeeter nagu aknas (tolle ei pakutud); test asendab kinnituse.
            if (parsed.Count > 0 && StepImportHooks.ConfirmUnits is { } confirmUnits)
            {
                if (!confirmUnits(parsed))                                                        // a test: the confirmation is replaced (it may confirm the proposed scale of each result)
                {
                    AppLogger.Log("Import", "Import katkestati ühikute kinnitamisel.");
                    return false;
                }
            }
            else if (parsed.Count > 0)
            {
                // Millimeetritena loetud faili ei loeta uuesti; teise mõõtkavaga loetud fail loetakse (tolerantsid on mm-is).
                var reread = ImportUnits.ConfirmMillimetres(parsed);
                using var progress = new DxfImportProgress(Window.GetWindow(this), reread.Count);
                for (int n = reread.Count - 1; n >= 0; n--)
                {
                    int i = reread[n];
                    progress.Report(reread.Count - n, parsed[i].File);
                    try
                    {
                        var result = await _dxf.ParseAsync(parsed[i].File, new DxfImportOptions(ImportUnits.MillimetreScale), progress.Token);
                        ApplyFileNameQuantity(parsed[i].File, result, quantityFromName);
                        annotate?.Invoke(parsed[i].File, result);
                        parsed[i] = (parsed[i].File, result);
                    }
                    catch (OperationCanceledException)
                    {
                        AppLogger.Log("Import", "Import katkestati kasutaja poolt ühikute rakendamisel.");
                        return false;
                    }
                    catch (Exception ex)
                    {
                        failed.Add((parsed[i].File, ex.Message));
                        parsed.RemoveAt(i);
                    }
                }
            }

            // 2.7.17 (U3): ridade lisamine ajalõikudena (AddImportedPartsAsync) – 2.7.16 tegi selle ühe jutiga UI-lõimes ja
            // duplikaadiotsing arvutas iga faili jaoks kõigi ridade kontuuriräsid uuesti (1175 faili: aken 255–423 s külmunud).
            parsed.AddRange(preparedDwg);
            var added = await AddImportedPartsAsync(parsed, failed);
            if (added.Interrupted) return false;                     // tabel tühjendati: vana impordi kokkuvõte eksitaks uue projekti juures

            ShowImportSummary(parsed, failed, _rows.Any(r => !(r.Thickness > 0)));
            if (added.UnmappedBox.Count > 0)
                MessageBox.Show("BOX geomeetria imporditud. Hinna arvutamiseks lisa materjalide seadistusse täpselt vastav mark ja paksus: "
                    + string.Join(", ", added.UnmappedBox), "Materjali hinnastamine", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        /// <summary>Impordi tulemus: lisatud read, olemasolevale reale liidetud duplikaadid ja BOX-materjalid, millele seadistuses vastet ei ole.</summary>
        /// <param name="Interrupted">Tabel tühjendati impordi ajal (Uus projekt, Ava): import peatati, ülejäänud failide ridu ei lisatud.</param>
        internal sealed record ImportAddResult(int Added, int Duplicates, IReadOnlyCollection<string> UnmappedBox, bool Interrupted = false);

        /// <summary>Kui kaua ridu järjest lisatakse, enne kui UI-lõim vabastatakse (sisend, joonistus), ms.</summary>
        private const int ImportSliceMs = 40;
        /// <summary>Üle nulli impordi ridade lisamise ajal: RefreshSummary (iga _rows muutuse kuulaja) jätab vahele ja import lõpetab ühe
        /// kokkuvõttega – muidu arvutatakse töö koguaeg ja hinna teine käik iga lisatud rea järel kõigile ridadele (O(n²)).</summary>
        private int _importBatchDepth;

        /// <summary>Loetud ja ühikutega kinnitatud failid tabeli ridadeks (duplikaadi kogus liidetakse olemasolevale reale). Töötab UI-lõimes
        /// ajalõikudena: iga <see cref="ImportSliceMs"/> järel antakse lõim dispetšerile tagasi, nii et aken joonistub ja vastab ka 1000+
        /// faili impordi ajal. Kui lisamine ei mahu ühte lõiku, on kogu aken (menüü, ajalugu, teised lehed – mitte ainult see leht)
        /// selle ajaks keelatud, nagu varem, kui aken oli külmunud: ridu ei saa poole impordi pealt muuta ega projekti vahetada.
        /// Kui tabel siiski tühjendatakse (kood, mis akent ei arvesta), peatub import ega täida uut projekti vana impordi ridadega
        /// (<see cref="ImportAddResult.Interrupted"/>). Kokkuvõte, tabeli värskendus ja jagatud valikud tehakse lõpus üks kord.</summary>
        internal async Task<ImportAddResult> AddImportedPartsAsync(IReadOnlyList<(string File, DxfParseResult Result)> parsed,
            List<(string File, string Error)> failed, IReadOnlyDictionary<string, int>? quantities = null)
        {
            int duplicates = 0, added = 0;
            var unmappedBox = new HashSet<string>();
            var slice = System.Diagnostics.Stopwatch.StartNew();
            bool disabled = false, wasEnabled = true, interrupted = false, reset = false;
            FrameworkElement? disabledRoot = null;
            void OnRowsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) reset = true;
            }
            _importBatchDepth++;
            _dupEpoch++;
            _rows.CollectionChanged += OnRowsChanged;
            try
            {
                foreach (var (file, result) in parsed)
                {
                    if (slice.ElapsedMilliseconds >= ImportSliceMs)
                    {
                        if (!disabled)
                        {
                            disabled = true;
                            disabledRoot = (FrameworkElement?)Window.GetWindow(this) ?? this;
                            wasEnabled = disabledRoot.IsEnabled;
                            disabledRoot.IsEnabled = false;
                        }
                        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                        slice.Restart();
                        _dupEpoch++;                             // kontuuride koordinaadid kontrollitakse lõigu jooksul reakohaselt üks kord
                        if (reset) { interrupted = true; break; }
                    }
                    try
                    {
                        var part = result.Part;
                        var row = new CalcRowItem
                        {
                            Id = part.Id,
                            SourceType = part.SourceType,
                            SourceMeta = new(part.SourceMeta),
                            MaterialKey = part.SourceType == "BOX" ? "BOX:" + part.MaterialKey : part.MaterialKey,
                            Name = string.IsNullOrWhiteSpace(part.Name)
                                            ? Path.GetFileNameWithoutExtension(file) : part.Name,
                            Width = part.WidthMm,
                            Height = part.HeightMm,
                            // BOX ja STEP kannavad detaili enda paksust (STEP-import; 2D pind ilma paksuseta kasutab valitud paksust);
                            // lõppkontrolli H4 võrdleb seda SourceMeta paksusega, H1 valitud paksusega.
                            // S0: detaili oma paksus (sildilt või korrastaja paksuse kaustast, SourceMeta own_thickness_mm) ei võta valitud paksust.
                            Thickness = part.SourceType == "BOX" || (part.SourceType == "STEP" && part.ThicknessMm > 0) ? part.ThicknessMm
                                        : FinalCheckInputBuilder.MetaDouble(part.SourceMeta, FinalCheckInputBuilder.OwnThicknessKey) is > 0 and double ownThickness ? ownThickness
                                        : TryGetSelectedThickness(out var selectedThickness)
                                            ? selectedThickness
                                            : (part.ThicknessMm > 0 ? part.ThicknessMm : 0),   // 2.7.28: paksust ei vali programm; 0 = valimata (operaator valib)
                            Quantity = quantities != null && quantities.TryGetValue(file, out var importedQuantity)
                                ? importedQuantity : Math.Max(1, part.Quantity),
                            Perimeter = part.PerimeterMm,
                            PierceCount = Math.Max(1, part.PierceCount),
                            SourceFile = part.FilePath,
                            Outlines = part.Outlines ?? new(),
                            OpenCutPaths = PartPathGeometry.CopyAll(part.OpenCutPaths),
                            EngravingPaths = PartPathGeometry.CopyAll(part.EngravingPaths),
                            Contours = part.Contours ?? new()
                        };
                        // 2.7.16 lõppkontroll (H4, H20): detaili enda paksus ja allika materjal enne valitud paksuse ülekirjutamist.
                        StoreFinalCheckSourceMeta(row, part, file);
                        if (part.SourceMeta.TryGetValue("AreaMm2", out var av) && av is double ad && ad > 0)
                            row.Area = ad;
                        else
                            row.Area = CalcBestArea(row);

                        // ── Duplikaadi tuvastamine ───────────────────────────
                        // Compare the effective material used by existing, recalculated rows.
                        // Imported source material is retained separately in SourceMeta.
                        var importMaterial = GetMaterialForRow(row);
                        if (GetSelectedMachine() != null && importMaterial != null)
                            row.MaterialKey = importMaterial.Key;
                        else if (row.SourceType != "BOX")
                            row.MaterialKey = string.Empty;
                        var existing = FindDuplicate(row);
                        if (existing != null)
                        {
                            existing.Quantity += row.Quantity;
                            RecalcRow(existing);
                            duplicates++;
                            AppLogger.Log("Import", $"Duplikaat: {row.Name} → kogus +{row.Quantity}");
                            continue;
                        }

                        RecalcRow(row);
                        if (row.SourceType == "BOX" && GetMaterialForRow(row) == null)
                            unmappedBox.Add($"{part.MaterialKey} {row.Thickness:0.###} mm");
                        _rows.Add(row);
                        added++;
                    }
                    catch (Exception ex)
                    {
                        failed.Add((file, ex.Message));
                        AppLogger.LogException("Import", ex, $"Detaili lisamine ebaõnnestus: {file}");
                    }
                }
            }
            finally
            {
                _rows.CollectionChanged -= OnRowsChanged;
                _importBatchDepth--;
                if (disabled && disabledRoot != null) disabledRoot.IsEnabled = wasEnabled;
            }

            if (interrupted)
                AppLogger.Log("Import", $"Import peatati: tabel tühjendati (uus või avatud projekt) pärast {added} lisatud rida; ülejäänud faile ei lisatud");
            if (duplicates > 0)
                AppLogger.Log("Import", $"{duplicates} duplikaati tuvastatud – kogused liideti");

            PartsGrid.Items.Refresh();
            UpdateSharedSelections();
            RefreshSummary();
            return new ImportAddResult(added, duplicates, unmappedBox, interrupted);
        }

        /// <summary>
        /// Üks kokkuvõte pärast importi: failid, mis vajavad kontrolli (raskeim leid faili kohta), ja
        /// ebaõnnestunud failid. Kõik leiud on tabeli veerus „Import” tööriistavihjena.
        /// </summary>
        private void ShowImportSummary(List<(string File, DxfParseResult Result)> parsed, List<(string File, string Error)> failed, bool thicknessMissing = false)
        {
            var summary = ImportSummary(parsed, failed, thicknessMissing);
            if (summary == null)
                return;
            MessageBox.Show(summary.Value.Text, "DXF import", MessageBoxButton.OK,
                summary.Value.Serious ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }

        /// <summary>Kokkuvõtte tekst ja tõsidus; null = pole midagi näidata (kõik failid korras). Paksuse rida lisandub ainult siis, kui kokkuvõte
        /// niikuinii näidatakse.</summary>
        internal static (string Text, bool Serious)? ImportSummary(List<(string File, DxfParseResult Result)> parsed, List<(string File, string Error)> failed, bool thicknessMissing)
        {
            var attention = parsed.Where(p => p.Result.NeedsAttention).ToList();
            if (attention.Count == 0 && failed.Count == 0)
                return null;

            const int maxListed = 12;
            var text = new System.Text.StringBuilder();
            text.AppendLine($"Imporditi {parsed.Count} faili{(failed.Count > 0 ? $", {failed.Count} ebaõnnestus" : "")}.");
            if (attention.Count > 0)
            {
                text.AppendLine();
                text.AppendLine($"Kontrolli vajavad ({attention.Count}), täpsemalt veeru „Import” vihjes:");
                foreach (var (file, result) in attention.Take(maxListed))
                {
                    var worst = result.Diagnostics.OrderByDescending(d => d.Severity).First();
                    text.AppendLine($"• {Path.GetFileName(file)}: {worst}");
                }
                if (attention.Count > maxListed) text.AppendLine($"… ja veel {attention.Count - maxListed}");
            }
            if (failed.Count > 0)
            {
                text.AppendLine();
                text.AppendLine($"Import ebaõnnestus ({failed.Count}):");
                foreach (var (file, error) in failed.Take(maxListed))
                    text.AppendLine($"• {Path.GetFileName(file)}: {error}");
                if (failed.Count > maxListed) text.AppendLine($"… ja veel {failed.Count - maxListed}");
            }

            if (thicknessMissing)   // 2.7.28: programm ei vali paksust ise
            {
                text.AppendLine();
                text.AppendLine(SharedState.Settings?.Language == "en" ? "The thickness is not selected: select it in the thickness list above, then the price is calculated."
                    : "Paksus on valimata: vali see ülal paksuse valikust, siis arvutatakse hind.");
            }

            bool serious = failed.Count > 0 || attention.Any(p => p.Result.IsBlocked);
            return (text.ToString(), serious);
        }

        public void OpenDrawingCleaner() => BtnPrepareDrawing_Click(this, new RoutedEventArgs());

        private void BtnPrepareDrawing_Click(object sender, RoutedEventArgs e)
        {
            var window = new DrawingPreparationWindow { Owner = Window.GetWindow(this) ?? Application.Current.MainWindow };
            bool? shown = window.ShowDialog();
            if (window.SortRequested) { BtnImportCad_Click(this, new RoutedEventArgs()); return; }   // jooniste sorteerija puhastaja juurest (sama voog mis „CAD fail”)
            if (shown != true) return;
            foreach (var part in window.ResultParts)
            {
                var row = new CalcRowItem
                {
                    Id = part.Id, Name = part.Name, SourceType = part.SourceType,
                    SourceMeta = new(part.SourceMeta), Width = part.WidthMm, Height = part.HeightMm,
                    Thickness = part.IsEstimateOnly && part.ThicknessMm > 0 ? part.ThicknessMm : TryGetSelectedThickness(out var thickness) ? thickness : 0,   // 2.7.28: valimata = 0
                    Quantity = 1, Outlines = part.Outlines, Perimeter = part.PerimeterMm, Contours = part.Contours ?? new(),
                    OpenCutPaths = PartPathGeometry.CopyAll(part.OpenCutPaths),
                    EngravingPaths = PartPathGeometry.CopyAll(part.EngravingPaths),
                    PierceCount = part.PierceCount, Area = FinestSteelCalculator.Core.Geometry.NestGeometry.NetArea(part)
                };
                // 2.7.16 lõppkontroll (H4, H20): PDF-hinnangu paksus ja materjal nagu impordil.
                StoreFinalCheckSourceMeta(row, part, part.SourceMeta.TryGetValue("prepared_source", out var preparedSource) ? preparedSource as string : null);
                RecalcRow(row); _rows.Add(row);
            }
            PartsGrid.Items.Refresh(); UpdateSharedSelections(); RefreshSummary();
            if(window.ResultParts.Any(part => part.IsEstimateOnly))
                MessageBox.Show("Lisatud on ainult kalkulatsiooni hinnangulised mõõdumudelid. Kontrolli joonisel olevat materjali ja paksust. "
                    +"Avad, sälgud, tegelik kaal ja lõikeaeg ei ole teada; tootmisfaili sellest mudelist ei väljastata.",
                    "Hinnanguline PDF",MessageBoxButton.OK,MessageBoxImage.Warning);
            AppLogger.Log("Import", $"Prepared drawing: {window.ResultParts.Count} confirmed parts added.");
        }

        private CalcRowItem? FindDuplicate(CalcRowItem newRow)
        {
            if (_importBatchDepth == 0) _dupEpoch++;                 // väljaspool imporditsüklit kontrollitakse koordinaadid igal otsingul
            string key = DupKey(newRow);
            return _rows.FirstOrDefault(r => DupKey(r) == key);
        }

        /// <summary>Rea duplikaadivõtme vahemälu (2.7.17 U3): kontuuride räsi arvutatakse rea kohta üks kord ja uuesti ainult siis, kui
        /// rea geomeetria muutub – <see cref="CalcRowItem.Outlines"/> on uus loend, selle kontuuride / punktide arv on teine või
        /// koordinaatide kiire kontrollsumma on teine. Kontrollsumma (üks läbikäik punktidest) arvutatakse rea kohta kõige rohkem üks kord
        /// <see cref="_dupEpoch"/> kohta: epohh kasvab impordi alguses ja iga ajalõigu järel, väljaspool imporditsüklit igal otsingul –
        /// nii jääb ka kohapealne punktide asendamine (sama kontuuride ja punktide arvuga) tähele panemata ainult ühe 40 ms lõigu
        /// sees, kus rida ei muuda keegi. Võtme ülejäänud väljad võrreldakse igal kutsel, nii et nime, mõõdu, paksuse, materjali,
        /// lõikepikkuse või torgete muutus annab kohe uue võtme.</summary>
        private sealed class DupKeyCache
        {
            public List<List<Point2D>>? Outlines;
            public int Rings, Points, PierceCount;
            public ulong Checksum;
            public int Epoch = -1;
            public string GeometryHash = "", Name = "", Material = "";
            public double Width, Height, Thickness, Perimeter;
            public string? Key;
        }

        private static int _dupEpoch;

        /// <summary>Koordinaatide kiire kontrollsumma (FNV-laadne; iga samm on bijektsioon, seega ühe punkti muutus annab alati teise väärtuse).</summary>
        private static ulong CoordinateChecksum(List<List<Point2D>> outlines)
        {
            const ulong prime = 1099511628211UL;
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < outlines.Count; i++)
            {
                var ring = outlines[i];
                if (ring != null)
                    for (int j = 0; j < ring.Count; j++)
                    {
                        h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(ring[j].X)) * prime;
                        h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(ring[j].Y)) * prime;
                    }
                h = (h ^ 0xFF51AFD7ED558CCDUL) * prime;              // kontuuri piir
            }
            return h;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CalcRowItem, DupKeyCache> DupKeys = new();

        private static string DupKey(CalcRowItem r)
        {
            var cache = DupKeys.GetOrCreateValue(r);
            var outlines = r.Outlines;
            int rings = outlines.Count, points = 0;
            for (int i = 0; i < rings; i++) points += outlines[i]?.Count ?? 0;
            bool geometryChanged = cache.Key == null || !ReferenceEquals(cache.Outlines, outlines) || cache.Rings != rings || cache.Points != points;
            if (!geometryChanged && cache.Epoch != _dupEpoch)
            {
                cache.Epoch = _dupEpoch;
                geometryChanged = CoordinateChecksum(outlines) != cache.Checksum;
            }
            if (geometryChanged)
            {
                var geometry = System.Text.Json.JsonSerializer.Serialize(outlines);
                cache.GeometryHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(geometry)));
                cache.Outlines = outlines;
                cache.Rings = rings;
                cache.Points = points;
                cache.Checksum = CoordinateChecksum(outlines);
                cache.Epoch = _dupEpoch;
                cache.Key = null;
            }
            string material = r.SourceType == "BOX" && r.SourceMeta.TryGetValue("box_material", out var m)
                ? m.ToString() ?? "" : r.MaterialKey;
            if (cache.Key == null || !string.Equals(cache.Name, r.Name, StringComparison.Ordinal) || !string.Equals(cache.Material, material, StringComparison.Ordinal)
                || !cache.Width.Equals(r.Width) || !cache.Height.Equals(r.Height) || !cache.Thickness.Equals(r.Thickness)
                || !cache.Perimeter.Equals(r.Perimeter) || cache.PierceCount != r.PierceCount)
            {
                // Outlines hold only trusted closed contours (none for a blocked import), so revisions that differ in
                // open cut lines or holes elsewhere are told apart by cut length and pierce count.
                cache.Key = FormattableString.Invariant($"{r.Name.Trim().ToLowerInvariant()}|{r.Width:R}|{r.Height:R}|{r.Thickness:R}|{material}|{r.Perimeter:R}|{r.PierceCount}|{cache.GeometryHash}");
                cache.Name = r.Name;
                cache.Material = material;
                cache.Width = r.Width;
                cache.Height = r.Height;
                cache.Thickness = r.Thickness;
                cache.Perimeter = r.Perimeter;
                cache.PierceCount = r.PierceCount;
            }
            if (r.OpenCutPaths.Count > 0 || r.EngravingPaths.Count > 0)
                return cache.Key + "|roles:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                    System.Text.Json.JsonSerializer.Serialize(new { r.OpenCutPaths, r.EngravingPaths }))));
            return cache.Key;
        }

        // ─── CRUD ─────────────────────────────────────────────────────────────

        private void BtnAddRow_Click(object s, RoutedEventArgs e)
        {
            var row = new CalcRowItem
            {
                Name = "Uus detail",
                Width = 100,
                Height = 100,
                Thickness = TryGetSelectedThickness(out var thickness) ? thickness : 0,   // 2.7.28: paksust ei vali programm; 0 = valimata
                // Kogus on see, mida kasutaja väljal „Kogus” näeb (valitud rea kogus või ise kirjutatud arv);
                // loetamatu tekst annab 1. Varjatud loendurit rea valimine ei uuendanud ja uus rida sai vale koguse.
                Quantity = NumberInput.TryParseInt(TxtDefaultQuantity?.Text, out int quantity) && quantity >= 1 ? quantity : 1
            };
            row.Area = CalcBestArea(row);
            RecalcRow(row);
            _rows.Add(row);
            UpdateSharedSelections();
        }

        private void BtnRemoveRow_Click(object s, RoutedEventArgs e)
        {
            foreach (var sel in PartsGrid.SelectedItems.OfType<CalcRowItem>().ToList())
            {
                _rows.Remove(sel);
            }
            ClearPreview();
            ClearBreakdown();
        }

        private void BtnCalculate_Click(object s, RoutedEventArgs e)
        {
            foreach (var row in _rows)
            {
                if (row.Width < 0) row.Width = 0;
                if (row.Height < 0) row.Height = 0;
                if (row.Thickness < 0) row.Thickness = 0;
                if (row.Quantity < 1) row.Quantity = 1;
                row.Area = CalcBestArea(row);
                RecalcRow(row);
            }
            PartsGrid.Items.Refresh();
            RefreshSummary();
            if (PartsGrid.SelectedItem is CalcRowItem sel) ShowBreakdown(sel);
            // 2.7.16 (D7): Jüri „Calculate” avab pärast ümberarvutust lõppkontrolli (materjal, paksus, H1–H24); Ui.Smoke'is aknata.
            FinalCheckGate.Ensure(FinalCheckOwner, FinalCheckTrigger.Calculate);
        }

        private void BtnSendToNesting_Click(object s, RoutedEventArgs e)
        {
            if (!HasRequiredSelections()) return;
            if (_rows.Count == 0)
            {
                MessageBox.Show("Impordi esmalt detailid.", "Tühi",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            // 2.7.16 lõppkontroll (ptk 5.1): režiimi järgi; „Tagasi” jätab nestingusse saatmata.
            if (!FinalCheckGate.Ensure(FinalCheckOwner, FinalCheckTrigger.SendToNesting)) return;
            var blocked = _rows.Where(r => r.ImportBlocked).ToList();
            // Blokeeritud impordiread küsib aken (H9); kinnitatud sõrmejälje korral eraldi enam ei küsita.
            if (blocked.Count > 0 && !FinalCheckGate.ConfirmedForCurrentInput)
            {
                var names = string.Join("\n", blocked.Take(10).Select(r => "• " + r.Name))
                    + (blocked.Count > 10 ? $"\n… ja veel {blocked.Count - 10}" : "");
                var answer = MessageBox.Show(
                    $"{blocked.Count} detaili impordil on blokeeriv viga (⛔ veerus „Import”). Nende kuju, lõikepikkus või ühik " +
                    $"ei ole usaldusväärne:\n{names}\n\nKas saata ikkagi nestingusse?",
                    "Kontrolli detaile", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                    return;
            }
            UpdateSharedSelections();
            NavigateToNestingRequested?.Invoke();
        }

        private bool HasRequiredSelections()
        {
            var missing = new List<string>();
            if (CbMachine.SelectedItem is not MachineConfig) missing.Add("masin");
            if (CbMaterialGroup.SelectedItem is not string group || group.StartsWith('—')) missing.Add("materjal");
            if (CbMaterialMark.SelectedItem is not string mark || mark.StartsWith('—')) missing.Add("mark");
            if (MissingThicknessText() is { } thicknessMissing) missing.Add(thicknessMissing);
            if (missing.Count == 0) return true;
            MessageBox.Show("Enne jätkamist on valimata: " + string.Join(", ", missing) + ".",
                "Puuduvad valikud", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        /// <summary>S0: igal real on oma paksus – paksuse nõue on täidetud, kui igal real on paksus (rea oma või valitud); tühjal tabelil on vaja
        /// valikut. Null = täidetud, muidu puuduva valiku tekst („paksus” või „paksus (N detailil)”, kui puudub ainult osal ridadel).</summary>
        internal string? MissingThicknessText()
        {
            int withoutThickness = _rows.Count(r => r.ThicknessMissing);
            if (withoutThickness == 0 && (_rows.Count > 0 || TryGetSelectedThickness(out _))) return null;
            return withoutThickness > 0 && withoutThickness < _rows.Count ? $"paksus ({withoutThickness} detailil)" : "paksus";
        }

        private void BtnExportExcel_Click(object s, RoutedEventArgs e)
        {
            // 2.7.31 (kiri p 2.1.2.2): Monitori Excel vajab klienti (veerg H).
            if (!NestPage.ClientSelectedForExport(Window.GetWindow(this) ?? HostWindow, "Excel")) return;
            // 2.7.31: mitme partiiga töö – kõik partiid ühte Monitori faili (CalcPage.Batches.cs).
            if (SharedState.HasMultipleBatches) { ExportExcelAllBatches(); return; }
            if (!HasRequiredSelections()) return;
            // 2.7.32 (kiri p 2.1.3.2): vana (muudatuse järel arvutamata) nesting ei lähe Monitori faili.
            if (StopForStaleNest()) return;
            // 2.7.16 lõppkontroll (ptk 5.1): Kalkulatsiooni Excel on Monitori väljund (H2 ja H7 viga); „Tagasi” jätab eksportimata.
            if (!EnsureExcelExportChecked()) return;
            if (_rows.Any(r => r.SourceMeta.ContainsKey("estimate_only")))
            {
                MessageBox.Show("Kalkulatsioonis on hinnanguline PDF-i mõõdumudel. Monitori tootmis-XLSX vajab tegelikku lõikegeomeetriat. "
                    + "Asenda hinnanguline rida laotus-DXF-iga enne eksporti.", "Hinnanguline joonis",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_rows.Count == 0)
            {
                MessageBox.Show("Pole midagi eksportida.", "Tühi",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var machine = GetSelectedMachine();
            if (machine == null)
            {
                MessageBox.Show("Vali esmalt masin.", "Puudub masin",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // LTT grupiga masinal peab Monitori minev aeg tulema LTT tabelist; muidu hoiatus enne faili valimist.
            // 2.7.16: lõppkontrolli aken (H5) kattis selle – kinnitatud sõrmejälje korral eraldi ei küsita.
            if (!FinalCheckGate.ConfirmedForCurrentInput && !ConfirmLttCoverage(machine, _rows))
                return;
            // 2.7.33: puuduv aeg, kaal, kogus või materjal küsitakse enne faili, mitte alles hoiatusena pärast.
            if (!MonitorDataGate.Confirm(Window.GetWindow(this) ?? HostWindow, MonitorSheetWriter.DataErrors(
                    _rows.Select(r => MonitorPartLine.From(r.ToPart(), r.Quantity)), SharedState.Materials, machine.MonitorCodeOrDefault)))
                return;

            var dlg = new SaveFileDialog
            {
                Title = "Salvesta Excel fail",
                Filter = "Excel (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                FileName = $"FinestSteel_{DateTime.Now:yyyyMMdd_HHmm}"
            };
            // 27.10: selle arvuti ekspordi kaust (Seaded) → salvestatakse küsimata; muidu dialoog nagu enne.
            var target = MonitorExportSaver.Choose(dlg, CalcExcelAutoFileName());
            if (target == null) return;

            try
            {
                var sheets = SharedState.NestSheets;
                var saved = MonitorExportSaver.Write(target, path => ExcelExportService.Export(path, _rows, sheets, machine, SharedState.Settings));
                var monitor = saved.Result;
                // Monitori lehe hoiatused (kalibreerimata lõikeaeg jms) ei tohi jääda vaikseks; LTT grupiga masinal ka
                // read, mille aeg ei ole LTT-st (dialoogi ei näidata, kui LTT tabel on importimata). 2.7.37: ka veeru B praagi märkused.
                var allWarnings = monitor.Warnings.Concat(monitor.ScrapNotes).ToList();
                // Torke puudumisest hoiatab kirjutaja ise: LTT-katvuse torke lauset teist korda ei lisata.
                // 2.7.16: LTT katvusest hoiatatakse ainult masinal, mille järjekorras on LTT esimene (IsLttFirst).
                if (IsLttFirst(machine, SharedState.Settings))
                    allWarnings.AddRange(LttCoverageWarnings(machine, _rows.Select(r => r.CutTimeStatus),
                        includePierceMissing: !WriterWarnsPierceMissing(monitor.Warnings)));
                // Korrigeeritud LTT aeg (ltt_time_correction_pct ≠ 100 / aktiivsusfaktor skaleerib): Table p. 1 ei võrdu TruTopsiga.
                if (PricingService.TimeCorrectionWarning(machine, SharedState.Settings) is { } corrected)
                    allWarnings.Add(corrected);
                string warnings = allWarnings.Count > 0
                    ? "\n\nTable p. 1 hoiatused:\n" + string.Join("\n", allWarnings.Select(w => "• " + w))
                    : string.Empty;
                AppLogger.Log("Export", $"Excel salvestatud: {saved.Path}" + (allWarnings.Count > 0 ? " · " + string.Join(" · ", allWarnings) : ""));
                var res = MessageBox.Show(BT("Excel eksporditud:\n", "Excel exported:\n") + saved.Path + CalcExcelSaveNote(saved) + warnings + "\n\nAva fail?", "Valmis",
                    MessageBoxButton.YesNo, allWarnings.Count > 0 || saved.MissingFolder != null ? MessageBoxImage.Warning : MessageBoxImage.Information);
                if (res == MessageBoxResult.Yes)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    { FileName = saved.Path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Excel eksport ebaõnnestus:\n{ex.Message}",
                    "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnOperations_Click(object s, RoutedEventArgs e)
        {
            var selected = PartsGrid.SelectedItems.OfType<CalcRowItem>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Vali tabelist üks või mitu detaili.",
                    "Detail puudub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ApplyOperationsToTargets(selected);
        }

        private void ApplyOperationsToTargets(List<CalcRowItem> targets)
        {
            if (targets.Count == 0)
                return;

            var dlg = new OperationsDialog(
                targets.Count == 1 ? targets[0].Name : $"{targets.Count} valitud detaili",
                targets[0].Operations);
            dlg.Owner = Window.GetWindow(this);

            if (dlg.ShowDialog() != true)
                return;

            foreach (var row in targets)
            {
                row.Operations = dlg.Result.Select(op => new FinestSteelCalculator.Core.Models.PartOperation
                {
                    Code = op.Code,
                    Name = op.Name,
                    Unit = op.Unit,
                    Quantity = op.Quantity,
                    UnitPrice = op.UnitPrice,
                    SetupMin = op.SetupMin,
                    RunMin = op.RunMin,
                }).ToList();

                row.OpsPrice = row.Operations.Sum(o => o.UnitPrice * o.Quantity);
                row.TotalPrice = (row.UnitPrice + row.OpsPrice) * row.Quantity;
            }

            PartsGrid.Items.Refresh();
            RefreshSummary();
            AppLogger.Log("Lisatööd", $"{targets.Count} detaili uuendatud: {dlg.Result.Count} lisatööd");
        }

        // ─── Audit logi / Võrdlus ─────────────────────────────────────────────

        private void BtnAuditLog_Click(object s, RoutedEventArgs e)
        {
            if (_lastBreakdownRow == null || _lastBreakdownResult == null)
            {
                MessageBox.Show("Vali detail ja vajuta Arvuta.", "Puudub",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var res = _lastBreakdownResult;
            // Kalibreeritud (või lähima kihi) ajal ei mõju masina pierce_time/rapid ega tehnoloogiareegli kiirus/läbistus.
            bool layer = res.CutTimeCalibrated || res.CutTimeNearestLayer;
            string layerKind = res.CutTimeCalibrated ? "kalibreeritud" : "lähim kiht, kalibreerimata";
            // LTT (TruTops tabel): kontuuride kaupa klassi ettenihe, torge klassi järgi, nurgad ja algus/lõpp v/a.
            AuditStep speedStep = res.CutTimeLtt
                ? new AuditStep { Nr=4, Label="Lõikekiirus", Rule=$"LTT rida {res.LttRowId} ({res.CutGas}): GK/MK/KK ettenihe kontuuri klassi järgi (suurus ≤ k×paksus); speed_factor, masin ja reeglid ei mõju", Result=$"GK {res.CutSpeedMmMin:0} mm/min; {res.LttClassSummary}" }
                : layer
                    ? new AuditStep { Nr=4, Label="Lõikekiirus", Rule=$"{layerKind} kiht × speed_factor ({res.CutGas}); masina ja tehnoloogiareegli kiirus ei mõju", Result=$"{res.CutSpeedMmMin:0} mm/min" }
                    : new AuditStep { Nr=4, Label="Lõikekiirus", Rule="tehnoloogiareegel või baastabel × sqrt(power/24kW) × speed_factor (kalibreerimata)", Result=$"{res.CutSpeedMmMin:0} mm/min" };
            AuditStep timeStep = res.CutTimeLtt
                ? new AuditStep { Nr=5, Label="Lõikeaeg", Rule="Σ kontuurid: L/v_klass + torge (PCS / PCS red) + nurgad × v/a + v/a + lisaaeg (LTT" + (res.LttInterpolated ? ", paksus interpoleeritud kahe rea vahel" : "") + (res.LttEstimatedContours ? ", kontuurideta hinnang" : "") + (res.LttPierceMissing ? ", TORKEAEG LTT REAS PUUDUB – torge 0 s" : "") + ")"
                    // TruTops Calculate: korrigeeritud LTT aeg on auditis nähtav („LTT × 1,10”, „/ aktiivsus 50 %”); 100 % / väljas → tekst muutumatu.
                    + (res.LttTimeCorrectionFactor != 1.0 ? $" × {res.LttTimeCorrectionFactor:0.00} (LTT aja korrektsioon {res.LttTimeCorrectionFactor * 100:0.#} %, EI võrdu TruTopsiga)" : "")
                    + (res.ActivityFactorScaledTime ? $" / aktiivsus {res.ActivityFactorPct} % (lüliti Seadetes, EI võrdu TruTopsiga)" : ""),
                    Result=$"lõik={res.CutTimeCutOnly:0.000} + torked={res.CutTimePierceMin:0.000} + nurgad/kiirendus={res.CutTimeRapidMin:0.000} = {res.CutTimeMin:0.000} min" }
                : layer
                    ? new AuditStep { Nr=5, Label="Lõikeaeg", Rule=$"perimeeter/kiirus + läbistused×t_läbistus×pierce_factor + t_detail ({layerKind}; masina pierce_time/rapid ja reeglid ei mõju)", Result=$"lõik={res.CutTimeCutOnly:0.000} + läbist={res.CutTimePierceMin:0.000} + detail={res.CutTimeRapidMin:0.000} = {res.CutTimeMin:0.000} min" }
                    : new AuditStep { Nr=5, Label="Lõikeaeg", Rule="(perimeeter+lead_in+kerf)/kiirus + läbistused×pierce_t + kiirliik/rapid (kalibreerimata)", Result=$"lõik={res.CutTimeCutOnly:0.000} + läbist={res.CutTimePierceMin:0.000} + kiir={res.CutTimeRapidMin:0.000} = {res.CutTimeMin:0.000} min" };
            if (res.CutTimeAdjustmentMin > 0)
            {
                timeStep.Result = timeStep.Result.Replace(" = ", $" + ajalisand={res.CutTimeAdjustmentMin:0.000} = ");
                timeStep.Rule += "; materjali ja paksuse ajalisand Seadetest";
            }
            // Jüri 28.10: masina aja kordaja (Seaded → Masinad) kõigile allikatele, viimasena (pärast LTT korrektsiooni ja ajalisandit).
            if (res.TimeMultiplier != 1.0)
                timeStep.Rule += $"; × masina aja kordaja {FinestSteelCalculator.Core.Common.TimeMultiplierText.Label(res.TimeMultiplier)} (Seaded → Masinad, kõik osad)";
            var steps = new List<AuditStep>
            {
                new() { Nr=1, Label="Materjal", Rule="get_material()", Result=$"kaal={res.WeightKg:0.000} kg, pindala={res.AreaM2:0.000} m²" },
                new() { Nr=2, Label="Materjali kulu", Rule="max(kg×hind, m²×hind)", Result=$"{res.MaterialCostEur:0.00} €" },
                new() { Nr=3, Label="Jäägi kulu", Rule="materjal × remnant%", Result=$"{res.RemnantCostEur:0.00} €" },
                speedStep,
                timeStep,
                new() { Nr=6, Label="Seadistusaeg", Rule="setup_min / kogus (ainult kulus, lõikeaja sees ei ole)", Result=$"{res.SetupTimeMin:0.000} min" },
                new() { Nr=7, Label="Lõikekulu", Rule="aeg × hourly_rate", Result=$"{res.CutCostEur:0.00} € ({res.HourlyRate:0} €/h)" },
                new() { Nr=8, Label="Gaas", Rule="aeg × gas_rate", Result=$"{res.GasCostEur:0.00} €" },
                new() { Nr=9, Label="Kulumaterjalid", Rule="aeg × consumables_rate", Result=$"{res.ConsumablesCostEur:0.00} €" },
                new() { Nr=10, Label="Operaator", Rule="(aeg + inimfaktor handling_per_part_s/60) × operator_hourly_rate × activity_factor/100 (TruTops Calculate'i Tätigkeitsfaktor; ei muuda aega)", Result=$"{res.OperatorCostEur:0.00} € (inimfaktor {res.HumanFactorMin:0.000} min; {res.OperatorHourlyRate:0.00} €/h × {res.ActivityFactorPct} %)" },
                new() { Nr=11, Label="Üldkulud", Rule="neto × overhead%", Result=$"{res.OverheadEur:0.00} € ({res.OverheadPct:0.#}%)" },
                new() { Nr=12, Label="Marginaal", Rule="(neto+üldkulud) × margin%", Result=$"{res.MarginEur:0.00} € ({res.MarginPct:0.#}%)" },
                new() { Nr=13, Label="Ühikuhind", Rule="neto+üldkulu+marginaal", Result=$"{res.TotalPriceEur:0.00} €" },
            };
            var wnd = new AuditLogWindow(
                _lastBreakdownRow.Name,
                $"hash: {res.InputHash}  ver: {PricingService.EngineVersion}",
                steps, res);
            wnd.Owner = Window.GetWindow(this);
            wnd.ShowDialog();
        }

        private void BtnCompare_Click(object s, RoutedEventArgs e)
        {
            if (_lastBreakdownRow == null)
            {
                MessageBox.Show("Vali esmalt detail.", "Puudub",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (SharedState.Machines.Count < 2)
            {
                MessageBox.Show("Võrdluseks on vaja vähemalt 2 masinat.", "Puudub",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var wnd = new CompareMachinesWindow(_lastBreakdownRow);
            wnd.Owner = Window.GetWindow(this);
            wnd.ShowDialog();
        }

        // ─── Hinnajaotus paneel ───────────────────────────────────────────────

        private void ShowBreakdown(CalcRowItem row)
        {
            var machine = GetSelectedMachine();
            var mat = GetMaterialForRow(row);
            if (machine == null || mat == null)
            {
                ClearBreakdown();
                return;
            }

            var res = PricingService.Calculate(
                row.Width, row.Height, row.Area, row.Perimeter, row.Thickness,
                row.PierceCount, row.Quantity, mat, machine, SharedState.Settings, SharedState.Technologies,
                SharedState.CutTimeCalibration, SharedState.SelectedCutGas, SharedState.CuttingParameters, ContoursFor(row), SharedState.TruTopsRules);
            // 2.7.16 (w2-total-ui): lüliti total_time_in_price sees → sama teine käik nagu real (RecalcAll), paneel = tabel.
            res = WithTotalTimeInPrice(row, machine, res);
            // PAR-vahemälu sõrmejälg räsis (w1-bysoft leping): bysoft_par.json ümberehitus muudab star12/fiiberi ridade räsi.
            res.InputHash = PricingService.MakeInputHash(row.Width, row.Height, row.Thickness, row.Quantity, row.MaterialKey, row.Perimeter, row.PierceCount, machine, SharedState.Settings, SharedState.SelectedCutGas,
                res.CutGas, SharedState.CutTimeCalibration?.Fingerprint, res.LttKey, parFingerprint: SharedState.CutTimeCalibration?.Par?.Fingerprint);

            _lastBreakdownRow = row;
            _lastBreakdownResult = res;

            TxtBreakMatCost.Text = $"{res.MaterialCostEur:0.00} €";
            TxtBreakRemnant.Text = $"{res.RemnantCostEur:0.00} €";
            TxtBreakCutCost.Text = $"{res.CutCostEur:0.00} €";
            TxtBreakGas.Text = $"{res.GasCostEur:0.00} €";
            TxtBreakConsumables.Text = $"{res.ConsumablesCostEur:0.00} €";
            // Operaatori kulu (TruTops Calculate: aeg × aktiivsusfaktor × tunnihind): rida ainult siis, kui tunnihind on seatud.
            TxtBreakOperator.Text = $"{res.OperatorCostEur:0.00} €";
            TxtBreakOperator.ToolTip = LblBreakOperator.ToolTip = OperatorHint(res, machine);
            TxtBreakOperator.Visibility = LblBreakOperator.Visibility = res.OperatorHourlyRate > 0 ? Visibility.Visible : Visibility.Collapsed;
            // Inimfaktor (masina käsitsemisaeg tüki kohta, Masinad → Inimfaktor) ajana: ei ole lõikeaja sees ega mõjuta hinda,
            // kui operaatori tunnihind on 0; lehe käsitsemisajad (pealepanek, mahavõtt, puhastus, palett) on Nestingu statistikas.
            TxtBreakHumanFactor.Text = $"{res.HumanFactorMin:0.00} min";
            TxtBreakHumanFactor.ToolTip = LblBreakHumanFactor.ToolTip = SharedState.Settings?.Language == "en"
                ? $"part handling {machine.HandlingPerPartS:0.##} s/pc (machine {machine.Name}); sheet handling times are counted "
                  + "on the Nesting page per physical sheet; affects the price only through the operator hourly rate"
                : $"detaili käsitsemine {machine.HandlingPerPartS:0.##} s/tk (masin {machine.Name}); "
                  + "lehe käsitsemisajad arvestatakse Nestingu lehel füüsiliste lehtede järgi; hinda mõjutab ainult operaatori tunnihinna kaudu";
            TxtBreakHumanFactor.Visibility = LblBreakHumanFactor.Visibility = res.HumanFactorMin > 0 ? Visibility.Visible : Visibility.Collapsed;
            TxtBreakOverhead.Text = $"{res.OverheadEur:0.00} €";
            TxtBreakMargin.Text = $"{res.MarginEur:0.00} €";
            TxtBreakTotal.Text = $"{res.TotalPriceEur:0.00} €";
            TxtSpeed.Text = $"{res.CutSpeedMmMin:0} mm/min";
            TxtKerf.Text = res.KerfMm > 0 ? $"{res.KerfMm:0.###} mm" : "—";
            TxtLeadIn.Text = res.LeadInMm > 0 ? $"{res.LeadInMm:0.##} mm" : "—";
            TxtPierceTime.Text = $"{res.PierceTimeSec:0.###} s";
            TxtWeight.Text = res.WeightKg > 0 ? $"{res.WeightKg:0.###} kg" : "—";
            // Lõikeaja allikas: kalibreeritud kiht või kalibreerimata (reegel/baastabel); täpsem kirjeldus vihjes.
            string gasText = string.IsNullOrWhiteSpace(res.CutGas) ? "" : $" · {res.CutGas}";
            TxtTechRuleDetail.Text = res.CutTimeLtt
                ? $"LTT{gasText} · rida {res.LttRowId}" + (res.LttInterpolated ? " · interpoleeritud" : "")
                  + (res.LttEstimatedContours ? " · kontuurideta hinnang" : "") + (res.LttPierceMissing ? " · torkeaeg puudub (0 s)" : "")
                : res.CutTimeCalibrated
                    ? $"kalibreeritud{gasText}"
                    : $"kalibreerimata{gasText}" + (string.IsNullOrWhiteSpace(res.TechnologyRuleId) ? "" : $" · {res.TechnologyRuleId}");
            TxtTechRuleDetail.ToolTip = res.CutTimeSource;
            // Roheline ainult puhtal LTT ajal; torkeajata LTT aeg on kollane nagu kalibreerimata.
            // Jüri 03.11: teema võtmed (vahetuvad ☀ nupuga) – koodis loodud tumeroheline/-sinine/pruun oli tumedas teemas tumedal kaardil loetamatu.
            TxtTechRuleDetail.SetResourceReference(TextBlock.ForegroundProperty, res.CutTimeLtt && !res.LttPierceMissing
                ? "Theme.Foreground.0F766E"
                : res.CutTimeCalibrated
                    ? "Theme.Foreground.0078D4"
                    : "Theme.Foreground.B45309");
            TxtOpsDetail.Text = row.Operations.Count == 0
                ? "—"
                : string.Join(", ", row.Operations.Select(op => $"{op.Name}×{op.Quantity}"));
            // 2.7.16: plokk „AEG TÜKI KOHTA” (puhas lõikeaeg, masina lisad/tk, inimfaktor/tk, koguaeg/tk).
            ShowPerPieceTimes(row, res);
        }

        private void ClearBreakdown()
        {
            _lastBreakdownRow = null;
            _lastBreakdownResult = null;
            foreach (var tb in new TextBlock[]
                     {
                         TxtBreakMatCost, TxtBreakRemnant, TxtBreakCutCost, TxtBreakGas,
                         TxtBreakConsumables, TxtBreakOperator, TxtBreakHumanFactor, TxtBreakOverhead, TxtBreakMargin, TxtBreakTotal,
                         TxtSpeed, TxtKerf, TxtLeadIn, TxtPierceTime, TxtWeight, TxtTechRuleDetail, TxtOpsDetail
                     })
                tb.Text = "—";
            TxtTechRuleDetail.ToolTip = null;
            TxtBreakOperator.Visibility = LblBreakOperator.Visibility = Visibility.Collapsed;
            TxtBreakHumanFactor.Visibility = LblBreakHumanFactor.Visibility = Visibility.Collapsed;
            // 2.7.16: plokk „AEG TÜKI KOHTA” (CalcPage.TotalTime.cs) tühjeneb koos paneeliga, muidu jääksid rea valiku tühistamisel
            // viimase rea väärtused alles.
            ClearPerPieceTimes();
        }

        // ─── Kalkulatsioon ────────────────────────────────────────────────────

        private void RecalcRow(CalcRowItem row)
        {
            var machine = GetSelectedMachine();
            var mat = GetMaterialForRow(row);
            UpdateStepLiveNotes(row, mat);                         // STEP-rea märked, mis sõltuvad lehe praegusest valikust
            if (machine == null || mat == null)
            {
                row.LastResult = null;
                row.UnitPrice = row.TotalPrice = row.CutTimeMin = row.WeightKg = 0;
                row.CutTimeStatus = row.CutTimeSource = string.Empty;
                row.MaterialKey = string.Empty;
                if (row.SourceType == "BOX")
                {
                    row.CutTimeStatus = row.CutTimeSource = string.Empty;
                    if (row.SourceMeta.TryGetValue("box_material", out var code)) row.MaterialKey = "BOX:" + code;
                }
                return;
            }

            row.MaterialKey = mat.Key;
            var res = PricingService.Calculate(
                row.Width, row.Height, row.Area, row.Perimeter, row.Thickness,
                row.PierceCount, row.Quantity, mat, machine, SharedState.Settings, SharedState.Technologies,
                SharedState.CutTimeCalibration, SharedState.SelectedCutGas, SharedState.CuttingParameters, ContoursFor(row), SharedState.TruTopsRules);
            // PAR-vahemälu sõrmejälg räsis (w1-bysoft leping p 8): bysoft_par.json ümberehitus arvutab star12/fiiberi read ümber.
            res.InputHash = PricingService.MakeInputHash(row.Width, row.Height, row.Thickness, row.Quantity, row.MaterialKey, row.Perimeter, row.PierceCount, machine, SharedState.Settings, SharedState.SelectedCutGas,
                res.CutGas, SharedState.CutTimeCalibration?.Fingerprint, res.LttKey, parFingerprint: SharedState.CutTimeCalibration?.Par?.Fingerprint);

            // 2.7.15 esimene käik: ühikuhind, lisatööd, kokku × kogus, LastResult (CalcPage.TotalTime.cs ApplyPriceToRow).
            ApplyPriceToRow(row, res);
            row.CutTimeMin = res.CutTimeMin;
            // „LTT, torge puudub”: LTT rida on, aga torkeaeg puudub (torge 0 s) – ei ole puhas LTT aeg, ekspordi hoiatus loeb selle kaasa.
            row.CutTimeStatus = res.CutTimeLtt ? (res.LttPierceMissing ? CutTimeStatuses.LttPierceMissing : CutTimeStatuses.Ltt)
                : res.CutTimeCalibrated ? CutTimeStatuses.Calibrated : CutTimeStatuses.Uncalibrated;
            row.CutTimeSource = res.CutTimeSource;
            row.WeightKg = res.WeightKg;
            if (row.SourceMeta.ContainsKey("estimate_only"))
            {
                row.CutTimeStatus = CutTimeStatuses.Uncalibrated;
                row.CutTimeSource = "Mõõdumudeli hinnang: tegelik kontuur ja avad puuduvad.";
            }
            // 2.7.16 (w2-total-ui): lüliti total_time_in_price sees teeb hinna teise käigu (lisaminutid) RefreshSummary, millega iga
            // RecalcRow-i kutsuja lõpetab – üksiku rea muutus muudab lehtede hinnangut ja seega kõigi ridade osasid, seepärast
            // kõik read ühe korra, mitte iga rea sees (import: O(n) mitte O(n²), rida on siis ka juba kogus).
        }

        private void CalcPage_ResponsiveSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (DetailsColumn != null) DetailsColumn.Width = new GridLength(e.NewSize.Width < 1100 ? 230 : 300);
        }

        /// <summary>Materjalitabel muutus (tihedus): avatud töö kaal ja hind uuesti.</summary>
        internal void RecalcForNewMaterials() => RecalcAll();

        private void RecalcAll()
        {
            foreach (var row in _rows) RecalcRow(row);
            if (CbMaterialVariant != null && TryGetSelectedThickness(out var selectedThickness))
            {
                var stock = SharedState.ChosenFirst().FirstOrDefault(m => m.GroupLabel == CbMaterialGroup.SelectedItem as string
                    && MaterialSelection.MatchesDisplay(m, CbMaterialMark.SelectedItem as string, SharedState.SelectedMaterialTemper)
                    && Math.Abs(m.ThicknessMm - selectedThickness) < 0.001);
                CbMaterialVariant.ToolTip = stock == null ? "Valitud kombinatsiooniga materjal puudub."
                    : $"Kasutatav laokirje: {stock.Mark} · {stock.ThicknessMm:0.##} mm. Konkreetse seisundi valimiseks ava Seaded → Materjalifilter.";
            }
            PartsGrid.Items.Refresh();
            // 2.7.16: hinna teine käik on RefreshSummary-s (lüliti väljas → ei muuda midagi, hind täpselt 2.7.15).
            RefreshSummary();
            if (_lastBreakdownRow != null) ShowBreakdown(_lastBreakdownRow);
        }

        // ─── Pindala ─────────────────────────────────────────────────────────

        private static double CalcBestArea(CalcRowItem row)
        {
            if (row.Outlines?.Count > 0 && TryNetArea(row.Outlines, out double a) && a > 0)
                return a;
            return row.Width * row.Height;
        }

        private static bool TryNetArea(List<List<Point2D>> outlines, out double area)
        {
            area = 0;
            var areas = outlines
                .Where(o => o?.Count >= 3)
                .Select(o => Math.Abs(Shoelace(o)))
                .Where(a => a > 0.0001)
                .OrderByDescending(a => a)
                .ToList();
            if (areas.Count == 0) return false;
            double net = areas[0];
            for (int i = 1; i < areas.Count; i++) net -= areas[i];
            area = net > 0 ? net : areas.Sum();
            return true;
        }

        private static double Shoelace(List<Point2D> pts)
        {
            double s = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % pts.Count];
                s += (a.X * b.Y) - (b.X * a.Y);
            }
            return 0.5 * s;
        }

        // ─── Valik + eelvaade ────────────────────────────────────────────────

        private void PartsGrid_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (PartsGrid.SelectedItem is CalcRowItem sel)
            {
                _updatingSelectedQuantity = true;
                try { TxtDefaultQuantity.Text = sel.Quantity.ToString(); }
                finally { _updatingSelectedQuantity = false; }
                ShowPreview(sel);
                ShowBreakdown(sel);
            }
            else
            {
                ClearPreview();
                ClearBreakdown();
            }
        }

        /// <summary>
        /// Klaviatuuri navigatsioon DataGrid-s:
        /// • Enter / ArrowDown Kogus lahtris: liigu järgmise rea Kogus lahtrisse
        /// • ArrowUp Kogus lahtris: liigu eelmise rea Kogus lahtrisse
        /// • + : kogus +1  (Shift = +10, Ctrl = +100)
        /// • - : kogus -1  (Shift = -10, Ctrl = -100)
        /// +/- toimib ainult siis, kui aktiivne on Kogus lahter ja seda ei muudeta; lahtrisse või tekstivälja
        /// kirjutades jõuab märk alati väljale (nt „L-profiil”, „0±25”, „-25..25”) ja kogus ei muutu (UX-1).
        /// </summary>
        private void PartsGrid_PreviewKeyDown(object s, System.Windows.Input.KeyEventArgs e)
        {
            var key = e.Key;

            if (PartsGrid.CurrentCell.Item is not CalcRowItem currentRow) return;

            int qtyColIdx = -1;
            for (int i = 0; i < PartsGrid.Columns.Count; i++)
            {
                if (PartsGrid.Columns[i] is DataGridTextColumn tc &&
                    tc.Header?.ToString() == "Kogus")
                { qtyColIdx = i; break; }
            }
            if (qtyColIdx < 0) return;

            int currentRowIdx = _rows.IndexOf(currentRow);
            bool onQtyCol = PartsGrid.CurrentCell.Column == PartsGrid.Columns[qtyColIdx];

            // ── +/- muudab kogust ────────────────────────────────────────
            bool typing = InputKeys.IsTypingText(e.OriginalSource)
                       || InputKeys.IsTypingText(System.Windows.Input.Keyboard.FocusedElement);
            int delta = InputKeys.QuantityDelta(key, System.Windows.Input.Keyboard.Modifiers, typing, onQtyCol);
            if (delta != 0)
            {
                currentRow.Quantity = Math.Max(1, currentRow.Quantity + delta);
                RecalcRow(currentRow); RefreshSummary();
                e.Handled = true;
                return;
            }

            // ── Navigatsioon Kogus lahtris ────────────────────────────────
            if (!onQtyCol) return;

            if (key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Down)
            {
                PartsGrid.CommitEdit(DataGridEditingUnit.Row, true);
                int nextIdx = Math.Min(currentRowIdx + 1, _rows.Count - 1);
                if (nextIdx != currentRowIdx)
                {
                    PartsGrid.SelectedIndex = nextIdx;
                    PartsGrid.CurrentCell = new DataGridCellInfo(_rows[nextIdx], PartsGrid.Columns[qtyColIdx]);
                    PartsGrid.BeginEdit();
                    e.Handled = true;
                }
            }
            else if (key == System.Windows.Input.Key.Up)
            {
                PartsGrid.CommitEdit(DataGridEditingUnit.Row, true);
                int prevIdx = Math.Max(0, currentRowIdx - 1);
                if (prevIdx != currentRowIdx)
                {
                    PartsGrid.SelectedIndex = prevIdx;
                    PartsGrid.CurrentCell = new DataGridCellInfo(_rows[prevIdx], PartsGrid.Columns[qtyColIdx]);
                    PartsGrid.BeginEdit();
                    e.Handled = true;
                }
            }
        }

        private void PartsGrid_CellEditEnding(object s, DataGridCellEditEndingEventArgs e)
        {
            bool thicknessEdit = e.EditAction == DataGridEditAction.Commit && IsThicknessColumn(e.Column);
            double thicknessBefore = (e.Row.Item as CalcRowItem)?.Thickness ?? 0;   // enne lahtri väärtuse kinnitamist
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (e.Row.Item is not CalcRowItem row)
                    return;
                // Ainult muudetud väärtus on operaatori valik (lahtrist läbi liikumine ei kinnita üldvaliku paksust rea omaks).
                if (thicknessEdit && Math.Abs(row.Thickness - thicknessBefore) > 1e-9) OnRowThicknessEdited(row);

                row.Area = CalcBestArea(row);
                RecalcRow(row);
                RefreshSummary();
                if (ReferenceEquals(PartsGrid.SelectedItem, row))
                {
                    _updatingSelectedQuantity = true;
                    try { TxtDefaultQuantity.Text = row.Quantity.ToString(); }
                    finally { _updatingSelectedQuantity = false; }
                    ShowBreakdown(row);
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private static bool IsThicknessColumn(DataGridColumn? column)
            => column is DataGridBoundColumn { Binding: System.Windows.Data.Binding { Path.Path: nameof(CalcRowItem.ThicknessMm) } };

        /// <summary>S0: operaatori sisestatud paksus rea lahtrisse on selle detaili oma paksus (allikas „käsitsi”): paksuse üldvalik ega materjali
        /// vahetus seda enam üle ei kirjuta ja hind tuleb selle paksuse kirjest (varem arvutati rida edasi valitud paksuse kirjega).</summary>
        internal void OnRowThicknessEdited(CalcRowItem row)
        {
            if (row.Thickness > 0)
                FinalCheckInputBuilder.SetOwnThickness(row, row.Thickness, FinalCheckInputBuilder.OwnThicknessManual);
            ClearThicknessConflict(row);   // operaator otsustas paksuse: tabeli/kausta konflikt on lahendatud
            var material = GetMaterialForRow(row);
            if (row.SourceType != "BOX")
                row.MaterialKey = GetSelectedMachine() != null && material != null ? material.Key : string.Empty;
            UpdateThicknessHint();
        }

        private void ShowPreview(CalcRowItem row)
        {
            SetText(FindName("TxtPreviewName"), row.Name);
            SetText(FindName("TxtPreviewSize"), $"{row.Width:0.##} × {row.Height:0.##} mm");
            SetText(FindName("TxtPreviewThickness"), row.Thickness > 0 ? $"t = {row.Thickness:0.##} mm" : "t = —");   // 2.7.28: paksus valimata
            SetText(FindName("TxtPreviewPerimeter"),
                row.Perimeter > 0 ? $"Perimeeter = {row.Perimeter:0.0} mm" : "Perimeeter = —");
            SetText(FindName("TxtPreviewFile"),
                string.IsNullOrWhiteSpace(row.SourceFile) ? string.Empty : Path.GetFileName(row.SourceFile));

            var placeholder = FindName("TxtPreviewPlaceholder") as UIElement;
            if (placeholder != null)
                placeholder.Visibility = Visibility.Collapsed;

            var canvas = PreviewCanvasControl;
            if (canvas == null)
                return;

            canvas.Children.Clear();
            if (row.Outlines?.Count > 0 && row.Outlines.Any(o => o?.Count >= 2))
                DrawOutlines(row.Outlines);
            else
                DrawFallback(row.Width, row.Height);
        }

        private void DrawOutlines(List<List<Point2D>> outlines)
        {
            var canvas = PreviewCanvasControl;
            if (canvas == null)
                return;

            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            foreach (var o in outlines.Where(o => o != null))
                foreach (var p in o) { if (p.X < minX) minX = p.X; if (p.Y < minY) minY = p.Y; if (p.X > maxX) maxX = p.X; if (p.Y > maxY) maxY = p.Y; }

            double gW = Math.Max(1, maxX - minX), gH = Math.Max(1, maxY - minY);
            double cW = canvas.ActualWidth < 40 ? 180 : canvas.ActualWidth;
            double cH = canvas.ActualHeight < 40 ? 120 : canvas.ActualHeight;
            const double pad = 10;
            double scale = Math.Min((cW - pad * 2) / gW, (cH - pad * 2) / gH);
            if (double.IsNaN(scale) || scale <= 0) scale = 1;
            double offX = (cW - gW * scale) / 2.0, offY = (cH - gH * scale) / 2.0;

            var bg = new Rectangle
            {
                Width = gW * scale,
                Height = gH * scale,
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#071022"))
            };
            Canvas.SetLeft(bg, offX); Canvas.SetTop(bg, offY);
            canvas.Children.Add(bg);

            bool first = true;
            foreach (var o in outlines)
            {
                if (o == null || o.Count < 2) continue;
                var poly = new Polyline
                {
                    Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(first ? "#60B4FF" : "#3A5A80")),
                    StrokeThickness = first ? 1.6 : 1.0,
                    Fill = Brushes.Transparent
                };
                foreach (var p in o)
                    poly.Points.Add(new System.Windows.Point(offX + (p.X - minX) * scale, offY + (maxY - p.Y) * scale));
                if (o.Count >= 3)
                {
                    var f = o[0];
                    poly.Points.Add(new System.Windows.Point(offX + (f.X - minX) * scale, offY + (maxY - f.Y) * scale));
                }
                canvas.Children.Add(poly);
                first = false;
            }
        }

        private void DrawFallback(double w, double h)
        {
            var canvas = PreviewCanvasControl;
            if (canvas == null)
                return;

            double cW = canvas.ActualWidth < 40 ? 180 : canvas.ActualWidth;
            double cH = canvas.ActualHeight < 40 ? 120 : canvas.ActualHeight;
            double scale = Math.Min((cW - 16) / Math.Max(1, w), (cH - 16) / Math.Max(1, h));
            if (double.IsInfinity(scale) || scale <= 0) scale = 1;
            double fw = w * scale, fh = h * scale;
            var rect = new Rectangle
            {
                Width = fw,
                Height = fh,
                Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3A5A80")),
                StrokeThickness = 1.4,
                StrokeDashArray = new DoubleCollection { 4, 2 },
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#071022"))
            };
            Canvas.SetLeft(rect, (cW - fw) / 2); Canvas.SetTop(rect, (cH - fh) / 2);
            canvas.Children.Add(rect);
        }

        private void ClearPreview()
        {
            var placeholder = FindName("TxtPreviewPlaceholder") as UIElement;
            if (placeholder != null)
                placeholder.Visibility = Visibility.Visible;
            SetText(FindName("TxtPreviewName"), "—");
            SetText(FindName("TxtPreviewSize"), "—");
            SetText(FindName("TxtPreviewThickness"), "—");
            SetText(FindName("TxtPreviewPerimeter"), "—");
            SetText(FindName("TxtPreviewFile"), string.Empty);
            PreviewCanvasControl?.Children.Clear();
        }

        // ─── Kokkuvõte ────────────────────────────────────────────────────────


        /// <summary>Seadete lõikeaja allika lüliti lühidalt olekureale; tühi = automaatne (midagi ei lisata).</summary>
        public static string CutTimeSourceModeText(string? cutTimeSource)
            => CutTimeSources.Normalize(cutTimeSource) switch
            {
                CutTimeSources.Ltt => "ainult TruTops LTT",
                CutTimeSources.Calibration => "ainult BySofti kalibreering",
                _ => string.Empty,
            };

        /// <summary>Tööriistariba märge: kas kõigi ridade lõikeaeg on kalibreeritud (BySofti andmetel).</summary>
        private void UpdateCutTimeStatus()
        {
            var computed = _rows.Where(r => !string.IsNullOrEmpty(r.CutTimeStatus)).ToList();
            int uncalibrated = computed.Count(r => r.CutTimeStatus == CutTimeStatuses.Uncalibrated);
            // Lõikeaja allikas on Seadetest ümber lülitatud: näita seda ka ridadeta, et valik oleks kohe näha.
            string mode = CutTimeSourceModeText(SharedState.Settings.CutTimeSource);
            string modeHint = mode.Length > 0 ? $"Lõikeaja allikas: {mode} (Seaded → Nesting ja eksport → Lõikeaja allikas)." : string.Empty;
            if (computed.Count == 0)
            {
                TxtTechRule.Text = mode.Length > 0 ? $"Lõikeaeg: {mode}" : string.Empty;
                TxtTechRule.ToolTip = mode.Length > 0 ? modeHint : null;
                return;
            }
            int ltt = computed.Count(r => r.CutTimeStatus == CutTimeStatuses.Ltt);
            // LTT rida on, aga torkeaeg puudub (torge 0 s): loetakse eraldi, värv kollane nagu kalibreerimata.
            int lttNoPierce = computed.Count(r => r.CutTimeStatus == CutTimeStatuses.LttPierceMissing);
            string noPierceText = lttNoPierce > 0 ? $", LTT torkeajata {lttNoPierce}" : "";
            string status = uncalibrated == 0
                ? ltt == computed.Count ? "Lõikeaeg: LTT (TruTops)"
                  : ltt + lttNoPierce == computed.Count ? $"Lõikeaeg: LTT {ltt}/{computed.Count}{noPierceText}"
                  : ltt > 0 || lttNoPierce > 0 ? $"Lõikeaeg: LTT {ltt}/{computed.Count}{noPierceText}, kalibreeritud {computed.Count - ltt - lttNoPierce}"
                  : "Lõikeaeg: kalibreeritud"
                : $"Lõikeaeg: kalibreerimata ({uncalibrated}/{computed.Count} rida)" + (ltt > 0 ? $", LTT {ltt}" : "") + noPierceText;
            TxtTechRule.Text = mode.Length > 0 ? $"{status} · {mode}" : status;
            TxtTechRule.SetResourceReference(TextBlock.ForegroundProperty, uncalibrated == 0 && lttNoPierce == 0
                ? ltt == computed.Count ? "Theme.Foreground.0F766E" : "Theme.Foreground.0078D4"
                : "Theme.Foreground.B45309");   // Jüri 03.11: teema võtmed nagu TxtTechRuleDetail
            var cal = SharedState.CutTimeCalibration;
            string provenance = cal == null
                ? "Kalibreerimistabel (cut_time_calibration.json) puudub või on vigane."
                : $"Kalibreeritud BySofti arvutatud lõikeaja järgi: {cal.ProgramsUsed} programmi, {cal.DateFrom}…{cal.DateTo}.";
            if (SharedState.CuttingParameters is { } lttTable)
                provenance = $"TruTops LTT: {lttTable.SourceFile}, {lttTable.RowCount} rida, imporditud {lttTable.ImportedAt}. " + provenance;
            if (modeHint.Length > 0)
                provenance = modeHint + "\n" + provenance;
            TxtTechRule.ToolTip = uncalibrated == 0
                ? provenance
                : provenance + "\nKalibreerimata ridadel (kollane aeg) on aeg tehnoloogiareeglitest või lähimast kihist "
                  + $"(kuni {CutTimeModel.EdgeClampMm:0.#} mm väljaspool kalibreeritud paksusi): "
                  + string.Join("; ", computed.Where(r => r.CutTimeStatus == CutTimeStatuses.Uncalibrated)
                        .Select(r => r.CutTimeSource).Distinct().Take(3));
            if (lttNoPierce > 0)
                TxtTechRule.ToolTip += "\nLTT torkeajata ridadel (kollane aeg) puudub LTT reas torkeaeg, torge on arvestatud 0 s: "
                    + string.Join("; ", computed.Where(r => r.CutTimeStatus == CutTimeStatuses.LttPierceMissing).Select(r => r.CutTimeSource).Distinct().Take(3));
        }

        private void RefreshSummary()
        {
            UpdateThicknessHint();
            // 2.7.17 (U3): impordi ridade lisamise ajal mitte iga rea järel (O(n²)); AddImportedPartsAsync lõpetab ühe kutsega.
            if (_importBatchDepth > 0) return;
            // 2.7.16 (w2-total-ui): töö koguaeg ühe korra; lüliti total_time_in_price sees → hinna teine käik kõigile ridadele
            // (ApplyQuantityCosts lisaminutitega, idempotentne) enne summasid, kaardid sama tulemusega (CalcPage.TotalTime.cs).
            var job = JobTimeService.Current();
            ApplyTotalTimeInPrice(job);
            double totalArea = _rows.Sum(r => r.Area * r.Quantity) / 1_000_000.0;
            double totalWeight = _rows.Sum(r => r.WeightKg * r.Quantity);
            double totalPrice = _rows.Sum(r => r.TotalPrice);
            int totalQty = _rows.Sum(r => Math.Max(1, r.Quantity));
            double avgUnitPrice = totalQty > 0 ? totalPrice / totalQty : 0;
            double util = SharedState.NestSheets.Count > 0 ? SharedState.NestSheets.Max(s => s.UtilPct) : 0;

            TxtUnitPrice.Text = avgUnitPrice > 0 ? $"{avgUnitPrice:0.00} €" : "—";
            TxtTotalPrice.Text = totalPrice > 0 ? $"{totalPrice:0.00} €" : "—";
            TxtMatCost.Text = totalArea > 0 ? $"{totalArea:0.000} m²" : (totalWeight > 0 ? $"{totalWeight:0.00} kg" : "—");
            // 2.7.16 (w2-total-ui): kaardid „MASINA AEG” (JobTimeBreakdown.MachineMin) ja „KOGUAEG” (TotalMin) + ridade aeg tüki kohta.
            RefreshTotalTimeCards(job);
            UpdateCutTimeStatus();
            TxtUtilizationSummary.Text = util > 0 ? $"{util:0.0}%" : $"{_rows.Count} rida";
        }
    }
}
