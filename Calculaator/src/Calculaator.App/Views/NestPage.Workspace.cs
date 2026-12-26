using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;
using NestRunCause = FinestSteelCalculator.App.Wpf.Services.NestRunCause;
using NestRunStatus = FinestSteelCalculator.App.Wpf.Services.NestRunStatus;
using NestStaleKind = FinestSteelCalculator.App.Wpf.Services.NestStaleKind;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// 2.7.31 tööala (Lehe kiri 26.10, p 2.1): Kalkulatsioon ja Nesting on üks leht. Siin:
/// <list type="bullet">
/// <item>automaatne nesting (p 2.1.3): iga sisendi muudatus (detailid, kogused, paksus, reeglid, lehed, masin) käivitab ~1,5 s pärast viimast
///   muudatust uue arvutuse; pooleli arvutus peatatakse ja alustatakse uuesti. Kuni nesting pole praeguse sisendiga arvutatud, eksport keeldub;</item>
/// <item>valiku sünkroonimine detailide nimekirjaga (MainWindow) ja vahekaart „Detaili info” (p 2.1.8.2);</item>
/// <item>jäägi arvestus (p 3.3) joonisel ja statistikas;</item>
/// <item>lehtede nimekiri hüpikaknaga ja pingi järgi lehe formaadid (p 2.1.6);</item>
/// <item>ekspordi sisenemispunktid päise menüü jaoks (p 2.1.2.1) ja kliendi nõue XLSX-il (p 2.1.2.2).</item>
/// </list>
/// </summary>
public partial class NestPage
{
    /// <summary>Väikseim suum: leht mahub tervikuna (kerimisribad kaovad, kiri p 2.1.6.2.3).</summary>
    private const double MinZoom = 1.0;
    /// <summary>Detailide nimed/mõõdud nestingus (kiri p 2.1.9: väljas).</summary>
    private static bool ShowPartLabels => false;

    // ─── Automaatne nesting ──────────────────────────────────────────────

    private DispatcherTimer? _autoTimer;
    private int _inputGeneration;
    private int _builtGeneration = -1;
    private bool _autoPending;
    /// <summary>Jooksev arvutus andis praeguse sisendiga paigutuse (uued lehed või sobiv senine paigutus jäeti alles).</summary>
    private bool _runProducedLayout;
    /// <summary>Taastatav nesting oli salvestamisel vananenud (<see cref="ProjectNestingState.NestStale"/>).</summary>
    private bool _restoredStale;
    /// <summary>Jooksev arvutus käivitati automaatselt (lõppkontrolli akent ei avata).</summary>
    private bool _automaticRun;
    private int _autoSuppress;
    private readonly HashSet<CalcRowItem> _watchedRows = new();
    private static readonly HashSet<string> NestInputProperties = new(StringComparer.Ordinal)
    {
        nameof(CalcRowItem.Quantity), nameof(CalcRowItem.Thickness), nameof(CalcRowItem.ThicknessMm), nameof(CalcRowItem.Outlines),
        nameof(CalcRowItem.AllowedAngles), nameof(CalcRowItem.AllowPartsInHoles), nameof(CalcRowItem.Mirrorable),
        nameof(CalcRowItem.TwinLine), nameof(CalcRowItem.TwinLineSetting), nameof(CalcRowItem.Width), nameof(CalcRowItem.Height),
    };

    /// <summary>Viide enne arvutuse algust (kiri: ~1,5 s pärast viimast muudatust).</summary>
    public static TimeSpan AutoNestDelay { get; set; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>Kas automaatne nesting on sees („Nesti kõik partiid” lülitab ajutiselt välja).</summary>
    public bool AutoNestEnabled { get; set; } = true;

    /// <summary>Kogu protsessis välja (UI smoke-testid: paigutus pannakse lehele otse, taimerit ega taustaarvutust ei ole; nesting loetakse alati
    /// ajakohaseks, kui see ei arvuta).</summary>
    public static bool AutoNestSuspended { get; set; }

    /// <summary>Kas näidatav paigutus on arvutatud praeguse sisendiga (eksport lubatud).</summary>
    public bool IsNestCurrent => AutoNestSuspended ? !_isBusy && _sheets.Count > 0
        : !_isBusy && _autoTimer?.IsEnabled != true && !_autoPending && _builtGeneration == _inputGeneration && _sheets.Count > 0;

    private void InitWorkspace()
    {
        _autoTimer = new DispatcherTimer { Interval = AutoNestDelay };
        _autoTimer.Tick += AutoTimer_Tick;
        SharedState.CalcRows.CollectionChanged += CalcRows_CollectionChanged;
        WatchRows();
        foreach (var box in new[] { TxtGap, TxtMargin, TxtAllowedAngles, TxtManualRotateStep })
            box.TextChanged += (_, _) => MarkInputChanged();
        ChkAllowMirror.Checked += (_, _) => MarkInputChanged();
        ChkAllowMirror.Unchecked += (_, _) => MarkInputChanged();
        ChkTwinLine.Checked += (_, _) => MarkInputChanged();
        ChkTwinLine.Unchecked += (_, _) => MarkInputChanged();
        CbSheetPriority.SelectionChanged += (_, _) => MarkInputChanged();
        CbRotateStep.SelectionChanged += (_, _) => MarkInputChanged();
        // Sünkroonselt: taastamise ajal (SuppressAutoNest) ei loeta masina vahetust muudatuseks; lehtede nimekiri värskendatakse hiljem.
        SharedState.SelectedMachineChanged += () => { MarkInputChanged(); Dispatcher.BeginInvoke(new Action(RefreshSheetSizeList)); };
        SelectTrimMode(_trimMode);
        SharedState.CurrentNestTrim = TrimRule;   // 2.7.32 (kiri p 3.3) / kiri v2: ekspordi praak % sama reegliga (jäägi äralõige, vahe, miinimum laius)
        // Kiri v2: Seaded → „Jäägi miinimum laius” muudab kulu, praagi ja jäägi – värskendada kohe pärast salvestamist.
        SharedState.SettingsChanged += () => Dispatcher.BeginInvoke(new Action(RefreshConsumptionViews));
        InitRulesPanel();   // 27.10 disain: „Pööramine”, lehtede järjekorra nähtavus
        InitNestLogic();    // 2.7.32: nupp „Nestingu loogika” ja selle kaardid (NestPage.Loogika.cs)
        ShowFirstNestMode(); // Jüri 02.11: Reeglid → „Esimene nesting” (NestPage.Kiire.cs)
        Loaded += (_, _) => { ShowFirstNestMode(); UpdatePreciseNestButton(); };
    }

    private void CalcRows_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset) WatchRows();
        else
        {
            // Järkjärguline: suure loendi rea kaupa lisamisel ei skaneerita iga kord kõiki ridu.
            foreach (CalcRowItem gone in e.OldItems ?? Array.Empty<CalcRowItem>())
                if (!SharedState.CalcRows.Contains(gone) && _watchedRows.Remove(gone)) gone.PropertyChanged -= Row_PropertyChanged;
            foreach (CalcRowItem row in e.NewItems ?? Array.Empty<CalcRowItem>())
                if (_watchedRows.Add(row)) row.PropertyChanged += Row_PropertyChanged;
        }
        MarkInputChanged();
        QueueSummaryRow();
    }

    private void WatchRows()
    {
        var present = SharedState.CalcRows.ToHashSet();
        foreach (var gone in _watchedRows.Where(r => !present.Contains(r)).ToList())
        {
            gone.PropertyChanged -= Row_PropertyChanged;
            _watchedRows.Remove(gone);
        }
        foreach (var row in present.Where(r => _watchedRows.Add(r)))
            row.PropertyChanged += Row_PropertyChanged;
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != null && NestInputProperties.Contains(e.PropertyName)) MarkInputChanged();
        if (e.PropertyName is nameof(CalcRowItem.TotalPrice) or nameof(CalcRowItem.CutTimeMin) or nameof(CalcRowItem.Quantity)) QueueSummaryRow();
    }

    private void NestRuleControl_Changed(object sender, RoutedEventArgs e) => MarkInputChanged();

    /// <summary>Sisend muutus: paigutus on vana, arvutus käivitub viitega. Taastamise ajal (<see cref="SuppressAutoNest"/>) ei tehta midagi.</summary>
    public void MarkInputChanged()
    {
        if (_autoTimer == null || _autoSuppress > 0 || AutoNestSuspended) return;
        _inputGeneration++;
        ForgetLastRunFailure();   // Jüri 02.11: uus sisend – märgi põhjus ei ole enam viimase arvutuse viga
        // Automaatne nesting väljas: pooleli arvutus jätkub, tulemus jääb lihtsalt mitteajakohaseks (märgil „Arvuta uuesti”).
        if (!AutoNestEnabled) { UpdateAutoNestState(); return; }
        if (SharedState.CalcRows.Count == 0)
        {
            _autoTimer.Stop();
            UpdateAutoNestState();
            return;
        }
        _autoTimer.Stop();
        _autoTimer.Interval = AutoNestDelay;
        _autoTimer.Start();
        UpdateAutoNestState();
    }

    private void AutoTimer_Tick(object? sender, EventArgs e)
    {
        _autoTimer?.Stop();
        if (AutoNestSuspended) return;
        if (!AutoNestEnabled || SharedState.CalcRows.Count == 0) { UpdateAutoNestState(); return; }
        if (_isBusy)
        {
            RestartForInputChange();
            return;
        }
        _ = RunNestForCurrentInputAsync();
    }

    /// <summary>Pooleli arvutus on vana: peatatakse ja pärast seda alustatakse uuesti (RunNestForCurrentInputAsync lõpus).
    /// Jüri 02.11 (töövoog): see ei ole kasutaja Stopp – oma põhjus (<see cref="NestRunCause.InputChanged"/>): olek „Muudatus – arvutan uuesti…”,
    /// logis „restart (input changed)”, parem paan ei vaheta vahekaarti.</summary>
    private void RestartForInputChange()
    {
        _autoPending = true;
        if (_nestStopCts is { IsCancellationRequested: false } stop)
        {
            _inputChangedStop = true;
            AppendNestLog("Restart requested (input changed): the running calculation is stopped and started again with the new input.");
            if (TxtBusyTitle != null) TxtBusyTitle.Text = NestRunStatus.RestartStatusText(UiLang);
            stop.Cancel();
        }
        UpdateAutoNestState();
    }

    /// <summary>Arvutab nestingu praeguse sisendiga ja märgib selle ajakohaseks, kui arvutus jõudis lõpuni ja vahepeal midagi ei muutunud.</summary>
    /// <param name="precise">Jüri 02.11: „Täpsem nesting” – täis otsing ka siis, kui esimene nesting on kiire (NestPage.Kiire.cs).</param>
    internal async Task RunNestForCurrentInputAsync(bool automatic = true, bool precise = false)
    {
        if (_isBusy) { if (!precise) _autoPending = true; return; }
        _autoTimer?.Stop();
        int generation = _inputGeneration;
        _runProducedLayout = false;
        _automaticRun = automatic;
        _preciseRun = precise;
        _runFailure = null;
        _stopPressed = false;       // eelmise jooksu peatamise põhjus ei kehti (BuildNestAsync lähtestab ka ise, aga eelkontrolli viga naaseb enne)
        _inputChangedStop = false;
        try { await BuildNestAsync(); }
        finally
        {
            _automaticRun = false;
            _preciseRun = false;
            RememberRunFailure(inputChangedSince: generation != _inputGeneration);   // Jüri 02.11: märgi põhjus, „Arvuta uuesti” (NestPage.Arvutus.cs)
            // Ebaõnnestunud, katkestatud või tühi arvutus jätab vana paigutuse ekraanile, aga ei tee seda ajakohaseks.
            if (_runProducedLayout && generation == _inputGeneration && _sheets.Count > 0)
                _builtGeneration = generation;
            if (_autoPending || generation != _inputGeneration && AutoNestEnabled && SharedState.CalcRows.Count > 0 && _autoTimer?.IsEnabled != true)
            {
                _autoPending = false;
                if (AutoNestEnabled && SharedState.CalcRows.Count > 0) { _autoTimer?.Stop(); _autoTimer?.Start(); }
            }
            UpdateAutoNestState();
        }
    }

    /// <summary>„Nesti kõik partiid”: kohe, ilma viiteta.</summary>
    internal Task BuildNestForBatchAsync() => RunNestForCurrentInputAsync(automatic: false);

    /// <summary>Projekti/partii salvestamiseks: ekraanil olev paigutus ei vasta praegusele sisendile.</summary>
    internal bool NestStaleForSave => _sheets.Count > 0 && !IsNestCurrent;

    /// <summary>Taastamise ulatus (projekti avamine, partii vahetus, uus töö): read ja nesting tulevad failist, muudatusi ei loeta.
    /// Lõpus: taastatud nesting on ajakohane; ridadega, aga nestinguta partii arvutatakse.</summary>
    public IDisposable SuppressAutoNest()
    {
        _autoSuppress++;
        _autoTimer?.Stop();
        return new Scope(this);
    }

    private sealed class Scope : IDisposable
    {
        private NestPage? _page;
        public Scope(NestPage page) => _page = page;
        public void Dispose()
        {
            var page = _page; _page = null;
            if (page == null) return;
            if (--page._autoSuppress > 0) return;
            page.AfterRestore();
        }
    }

    private void AfterRestore()
    {
        WatchRows();
        _autoPending = false;
        ForgetLastRunFailure();
        bool stale = _restoredStale;
        _restoredStale = false;
        if (_sheets.Count > 0 && !stale) { _inputGeneration++; _builtGeneration = _inputGeneration; UpdateAutoNestState(); }
        else MarkInputChanged();
    }

    private void UpdateAutoNestState()
    {
        if (TxtAutoNestState == null) return;
        string? text = null;
        if (_isBusy) text = L("Arvutan nestingut …", "Calculating nesting …");
        else if (_autoTimer?.IsEnabled == true || _autoPending) text = L("Muudatus – nesting arvutatakse uuesti …", "Changed – nesting will be recalculated …");
        else if (NestStaleIdle)
            // Jüri 02.11 (töövoog): põhjus ja nupud „Arvuta uuesti” / „Täpsem nesting” märgil (UpdateRecalcActions).
            text = NestRunStatus.StaleBadgeText(_lastRunFailure ?? (AutoNestEnabled ? NestStaleKind.Changed : NestStaleKind.AutoOff), UiLang);
        TxtAutoNestState.Text = text ?? string.Empty;
        TxtAutoNestState.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateRecalcActions();
    }

    /// <summary>Eksport keeldub, kui paigutus ei vasta praegusele sisendile (kiri p 2.1.3.2).</summary>
    private bool StopForStaleNest()
    {
        if (_sheets.Count == 0 || IsNestCurrent) return false;
        TxtStatus.Text = _isBusy || _autoTimer?.IsEnabled == true || _autoPending
            ? L("Nesting arvutatakse muudatuse järel uuesti – eksport on võimalik, kui see on valmis.",
                "Nesting is being recalculated after a change – export when it is ready.")
            : L("Nesting ei vasta praegustele andmetele (arvutus ei õnnestunud) – paranda olekureal nimetatud viga.",
                "The nesting does not match the current data (calculation failed) – fix the error shown on the status line.");
        SetStatusKind(StatusKind.Warn);
        if (!_isBusy && _autoTimer?.IsEnabled != true && !_autoPending) MarkInputChanged();
        return true;
    }

    /// <summary>2.7.32 (kiri p 2.1.3.2): Kalkulatsiooni Exceli eksport kasutab sama kontrolli ja teadet. Kui nestingu leht pole ekraanil
    /// (olekurida ei paista), näidatakse teadet ka aknas.</summary>
    public bool StopForStaleNestExport(Window? owner)
    {
        if (!StopForStaleNest()) return false;
        if (!IsVisible)
            MessageBox.Show(owner ?? Application.Current?.MainWindow, TxtStatus.Text, L("Nesting ei ole ajakohane", "Nesting is not up to date"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }

    // ─── Ekspordi sisenemispunktid (päise menüü) ─────────────────────────

    public void ExportXlsx() => BtnExportXlsx_Click(this, new RoutedEventArgs());
    public void ExportXml() => BtnExportXml_Click(this, new RoutedEventArgs());
    public void ExportPdf() => BtnExportPdf_Click(this, new RoutedEventArgs());
    public void ExportDxf() => BtnExportDxf_Click(this, new RoutedEventArgs());

    /// <summary>2.7.31 (kiri p 2.1.2.2): Monitori faili (XLSX, Kalkulatsiooni Excel) ei ekspordita ilma kliendita.</summary>
    public static bool ClientSelectedForExport(Window? owner, string what)
    {
        if (!string.IsNullOrWhiteSpace(SharedState.SelectedClientName)) return true;
        string text = L($"{what} eksport: vali enne klient (paremal üleval). Klient läheb Monitori faili veergu H.",
            $"{what} export: select the customer first (top right). The customer goes to column H of the Monitor file.");
        MessageBox.Show(owner, text, L("Klient puudub", "Customer missing"), MessageBoxButton.OK, MessageBoxImage.Error);
        return false;
    }

    // ─── Valik: detailide nimekiri ja „Detaili info” ─────────────────────

    /// <summary>Valitud detaili id muutus (nestingus klõps või <see cref="SelectPartById"/>); null = valik puudub.</summary>
    public event Action<string?>? PartSelected;
    private string? _notifiedPartId;
    private string? _infoPartId;

    private void NotifySelectionChanged()
    {
        string? id = _selected?.Part.Id;
        if (id == _notifiedPartId) return;
        _notifiedPartId = id;
        if (id != null)
        {
            ShowPartInfo(id);
            // Klõps nestingu detailil avab „Detaili info” (seal on ka pööramise valik – Jüri 27.10), kui parajasti pole Reeglite vahekaart lahti.
            if (RightTabs != null && TabPartInfo != null && !Equals(RightTabs.SelectedItem, TabRules)) RightTabs.SelectedItem = TabPartInfo;
        }
        PartSelected?.Invoke(id);
    }

    /// <summary>Detailide nimekirjast: näitab detaili infot ja valib selle esimese eksemplari nestingus (vajadusel teisel lehel).</summary>
    public void SelectPartById(string? id)
    {
        ShowPartInfo(id);
        if (id == null || _isBusy) return;
        if (_selected?.Part.Id == id) return;
        int sheetIndex = _currentSheetIdx >= 0 && _currentSheetIdx < _sheets.Count && _sheets[_currentSheetIdx].PlacedParts.Any(p => p.Part.Id == id)
            ? _currentSheetIdx
            : _sheets.Select((s, i) => (s, i)).FirstOrDefault(x => x.s.PlacedParts.Any(p => p.Part.Id == id)).i;
        if (sheetIndex < 0 || sheetIndex >= _sheets.Count || !_sheets[sheetIndex].PlacedParts.Any(p => p.Part.Id == id)) return;
        if (sheetIndex != _currentSheetIdx) GotoSheet(sheetIndex);
        _selected = _sheets[sheetIndex].PlacedParts.First(p => p.Part.Id == id);
        _notifiedPartId = id;   // tuli nimekirjast: tagasi ei teatata
        ShowSelInfo(_selected);
        DrawSheet(_currentSheetIdx);
    }

    /// <summary>Vahekaart „Detaili info”: Kalkulatsiooni tabeli väärtused ja lõikeparameetrid.</summary>
    public void ShowPartInfo(string? id)
    {
        _infoPartId = id;
        if (PartInfoPanel == null) return;
        PartInfoPanel.Children.Clear();
        var row = id == null ? null : SharedState.CalcRows.FirstOrDefault(r => r.Id == id);
        if (row == null)
        {
            PartInfoPanel.Children.Add(TxtPartInfoEmpty);
            return;
        }
        var ci = CultureInfo.CurrentCulture;
        var title = new TextBlock { Text = row.Name, FontWeight = FontWeights.SemiBold, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        PartInfoPanel.Children.Add(title);
        var mat = SharedState.Materials.FirstOrDefault(m => m.Key == row.MaterialKey);
        AddInfoSection(L("Detail", "Part"), new (string, string)[]
        {
            (L("Laius × kõrgus", "Width × height"), $"{row.Width:0.##} × {row.Height:0.##} mm"),
            (L("Paksus", "Thickness"), row.Thickness > 0 ? $"{row.Thickness:0.##} mm" : L("puudub", "missing")),
            (L("Materjal", "Material"), mat != null ? MonitorSheetWriter.MaterialSpec(mat, mat.ThicknessMm) : row.MaterialKey),
            (L("Kogus", "Quantity"), row.Quantity.ToString(ci)),
            (L("Pindala", "Area"), $"{row.Area / 100.0:0.##} cm²"),
            (L("Perimeeter", "Perimeter"), $"{row.Perimeter:0.#} mm"),
            (L("Läbistusi", "Pierces"), row.PierceCount.ToString(ci)),
            (L("Kaal / tk", "Weight / pc"), $"{row.WeightKg:0.###} kg"),
        });
        // Jüri 27.10: firma ei arvuta Calculaatoris hindu – rahasummad ainult siis, kui Seadetes „Näita hindu” (ShowPricing) on sees.
        bool showPrice = SharedState.Settings?.ShowPricing == true;
        var timeRows = new List<(string, string)>
        {
            (L("Lõikeaeg / tk", "Cut time / pc"), $"{row.CutTimeMin:0.##} min"),
            (L("Lõikeaja olek", "Cut time status"), string.IsNullOrWhiteSpace(row.CutTimeStatus) ? "—" : row.CutTimeStatus),
            (L("Lisatööd", "Operations"), row.Operations.Count == 0 ? "—" : string.Join(", ", row.Operations.Select(o => o.Code))),
        };
        if (showPrice)
        {
            timeRows.Insert(2, (L("Tükihind", "Unit price"), $"{row.UnitPrice:0.00} €"));
            timeRows.Add((L("Kokku", "Total"), $"{row.TotalPrice:0.00} €"));
        }
        AddInfoSection(showPrice ? L("Aeg ja hind", "Time and price") : L("Aeg", "Time"), timeRows);
        // 2.7.32 (kiri p 2.1.8.2): samad väärtused mis Kalkulatsiooni „Hinnajaotus” paneelil (rea viimane tulemus row.LastResult);
        // tundmatu väärtus „—”.
        var res = row.LastResult;
        string Eur(Func<CalcResult, double> pick) => res == null ? "—" : $"{pick(res):0.00} €";
        AddInfoSection(L("Lõikeparameetrid", "Cutting parameters"), new (string, string)[]
        {
            (L("Lõikekiirus", "Cutting speed"), res is { CutSpeedMmMin: > 0 } ? $"{res.CutSpeedMmMin:0} mm/min" : "—"),
            ("Kerf", res is { KerfMm: > 0 } ? $"{res.KerfMm:0.###} mm" : "—"),
            ("Lead-in", res is { LeadInMm: > 0 } ? $"{res.LeadInMm:0.##} mm" : "—"),
            (L("Läbistusaeg", "Pierce time"), res == null ? "—" : $"{res.PierceTimeSec:0.###} s"),
            (L("Gaas", "Gas"), string.IsNullOrWhiteSpace(res?.CutGas) ? "—" : res!.CutGas),
            (L("Allikas", "Source"), string.IsNullOrWhiteSpace(res?.CutTimeSource) ? "—" : res!.CutTimeSource),
        });
        var breakdown = new List<(string, string)>();
        if (showPrice)
        {
            breakdown.Add((L("Materjal", "Material"), Eur(r => r.MaterialCostEur)));
            breakdown.Add((L("Jääk", "Remnant"), Eur(r => r.RemnantCostEur)));
            breakdown.Add((L("Lõikamine", "Cutting"), Eur(r => r.CutCostEur)));
            breakdown.Add((L("Gaas", "Gas"), Eur(r => r.GasCostEur)));
            breakdown.Add((L("Kulumaterjalid", "Consumables"), Eur(r => r.ConsumablesCostEur)));
            // Operaatori rida nagu Hinnajaotuses: ainult siis, kui tunnihind on olemas.
            if (res is { OperatorHourlyRate: > 0 }) breakdown.Add((L("Operaator", "Operator"), Eur(r => r.OperatorCostEur)));
        }
        if (res is { HumanFactorMin: > 0 }) breakdown.Add((L("Inimfaktor", "Human factor"), $"{res.HumanFactorMin:0.00} min"));
        if (showPrice)
        {
            breakdown.Add((L("Üldkulud", "Overhead"), Eur(r => r.OverheadEur)));
            breakdown.Add((L("Marginaal", "Margin"), Eur(r => r.MarginEur)));
            breakdown.Add((L("Ühikuhind", "Unit price"), Eur(r => r.TotalPriceEur)));
        }
        breakdown.Add((L("Puhas lõikeaeg", "Pure cut time"), res == null ? "—" : $"{res.CutTimeMin:0.00} min"));
        breakdown.Add((L("Masina lisad/tk", "Machine extras/pc"), row.MachineExtraMinPerPieceStr == "—" ? "—" : row.MachineExtraMinPerPieceStr + " min"));
        breakdown.Add((L("Inimfaktor/tk", "Human factor/pc"), row.HumanMinPerPieceStr == "—" ? "—" : row.HumanMinPerPieceStr + " min"));
        breakdown.Add((L("Koguaeg/tk", "Total time/pc"), row.TotalMinPerPieceStr == "—" ? "—" : row.TotalMinPerPieceStr + " min"));
        AddInfoSection(showPrice ? L("Hinnajaotus", "Price breakdown") : L("Ajajaotus", "Time breakdown"), breakdown);
        AddRotationSection(row);
        AddNestingFlagsSection(row);
    }

    /// <summary>Jüri 27.10: Tabeli lehe nupp on päisest ära – detaili kaupa nestingu valikud (Avadesse, Peegeldus, TwinLine) on siin.
    /// Muutus käivitab automaatse nestingu (<see cref="NestInputProperties"/>).</summary>
    private void AddNestingFlagsSection(CalcRowItem row)
    {
        PartInfoPanel.Children.Add(new TextBlock { Text = L("Nestingu valikud", "Nesting options"), Style = (Style)Resources["SectionLabelStyle"], Margin = new Thickness(0, 6, 0, 4) });
        CheckBox Flag(string et, string en, string tipEt, string tipEn, bool value, bool enabled, Action<bool> set)
        {
            var box = new CheckBox { Content = L(et, en), IsChecked = value, IsEnabled = enabled, Margin = new Thickness(0, 2, 0, 2), ToolTip = L(tipEt, tipEn) };
            box.Click += (_, _) => set(box.IsChecked == true);
            PartInfoPanel.Children.Add(box);
            return box;
        }
        Flag("Avadesse (teisi detaile selle aukudesse)", "Into holes (other parts inside its holes)",
            "Väiksemad detailid võib paigutada selle detaili aukudesse.", "Smaller parts may be placed inside this part's holes.",
            row.AllowPartsInHoles, true, v => row.AllowPartsInHoles = v);
        Flag("Peegeldus lubatud", "Mirroring allowed",
            "Nesting võib detaili peegeldada (ainult kui detailil pole suunda, nt graveeringut või painde suunda).",
            "Nesting may mirror the part (only if the part has no direction, e.g. engraving or bend direction).",
            row.Mirrorable, true, v => row.Mirrorable = v);
        var twin = Flag("TwinLine (ühislõige naabriga)", "TwinLine (common cut with a neighbour)",
            row.TwinLineEditable ? "Kaks TwinLine-detaili saavad kõrvuti kiire laiuse vahega (ainult TwinLine'i lubaval masinal)."
                                 : "Kaarja või ümara välisservaga detailil TwinLine'i ei kasutata.",
            row.TwinLineEditable ? "Two TwinLine parts get the kerf-width gap side by side (only on a machine that allows TwinLine)."
                                 : "TwinLine is not used for a part with a curved or round outer edge.",
            row.TwinLine, row.TwinLineEditable, v => row.TwinLine = v);
        twin.Margin = new Thickness(0, 2, 0, 8);
    }

    // ─── Partiide olek töö ribale (27.10 disain): partiide vahekaardid on MainWindow päise all, siit ainult täpi olek ───────────────

    /// <summary>Nesting arvutab või ootab muudatuse järel automaatset ümberarvutust (töö riba kollane täpp).</summary>
    public bool IsNestRecalculating => _isBusy || _autoTimer?.IsEnabled == true || _autoPending;

    // ─── Pööramine detaili kaupa (Jüri 27.10): püsti detail on ohtlik – „ainult 0°” või „horisontaalne” ─────────────────────────

    private sealed record RotationChoice(string Text, string? Angles);

    /// <summary>Valitud detaili lubatud pööramine: vaba (Reeglite „Nurgad”), ainult 0°, 0°/180°, horisontaalne (pikem külg piki lehte),
    /// vertikaalne, 90°/270° või käsitsi vahemik („0±25; 180±25”). Kirjutatakse rea <see cref="CalcRowItem.AllowedAngles"/> väljale (sama mis
    /// Tabeli veerg „Nurgad”); nesting arvutab ise uuesti.</summary>
    private void AddRotationSection(CalcRowItem row)
    {
        PartInfoPanel.Children.Add(new TextBlock { Text = L("Pööramine", "Rotation"), Style = (Style)Resources["SectionLabelStyle"], Margin = new Thickness(0, 6, 0, 4) });
        bool wide = row.Width >= row.Height;
        string horizontal = wide ? "0; 180" : "90; 270", vertical = wide ? "90; 270" : "0; 180";
        var choices = new List<RotationChoice>
        {
            new(L("Vaba (Reeglite „Pööramine” järgi)", "Free (rules “Rotation”)"), ""),
            new(L("Ainult 0° (nagu joonisel)", "Only 0° (as drawn)"), "0"),
            new(L("0° ja 180°", "0° and 180°"), "0; 180"),
            new(L("Horisontaalne – pikem külg piki lehte", "Horizontal – long side along the sheet"), horizontal),
            new(L("Vertikaalne – pikem külg püsti", "Vertical – long side upright"), vertical),
            new(L("90° ja 270°", "90° and 270°"), "90; 270"),
            new(L("Käsitsi vahemik…", "Custom range…"), null),
        };
        var combo = new ComboBox { ItemsSource = choices, DisplayMemberPath = nameof(RotationChoice.Text), Height = 26, Margin = new Thickness(0, 0, 0, 4) };
        var custom = new TextBox { Height = 26, Visibility = Visibility.Collapsed, ToolTip = L("Nt 0±25; 180±25 või -25..25. Tühi = vaba.", "E.g. 0±25; 180±25 or -25..25. Empty = free.") };
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 10.5, Margin = new Thickness(0, 2, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        string current = Normalized(row.AllowedAngles);
        var match = choices.FirstOrDefault(c => c.Angles != null && Normalized(c.Angles) == current);
        bool loading = true;
        combo.SelectedItem = match ?? choices[^1];
        if (match == null) { custom.Text = row.AllowedAngles; custom.Visibility = Visibility.Visible; }
        void Describe()
        {
            string text = row.AllowedAngles;
            note.Text = string.IsNullOrWhiteSpace(text)
                ? L("Detail võib pöörduda Reeglite „Pööramine” järgi.", "The part may rotate per the rules “Rotation”.")
                : L($"Lubatud nurgad: {text}. Nesting arvutab uuesti; kehtib ainult sellele detailile (teistele: Reeglite „Pööramine”).",
                    $"Allowed angles: {text}. Nesting recalculates; applies to this part only (others: rules “Rotation”).");
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (loading || combo.SelectedItem is not RotationChoice choice) return;
            if (choice.Angles == null) { custom.Visibility = Visibility.Visible; custom.Focus(); return; }
            custom.Visibility = Visibility.Collapsed;
            row.AllowedAngles = choice.Angles;
            Describe();
        };
        custom.LostKeyboardFocus += (_, _) => ApplyCustom();
        custom.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) ApplyCustom(); };
        void ApplyCustom()
        {
            if (!AngleRanges.TryParse(custom.Text, out _, out string error)) { note.Text = error; return; }
            row.AllowedAngles = custom.Text.Trim();
            Describe();
        }
        loading = false;
        Describe();
        PartInfoPanel.Children.Add(combo);
        PartInfoPanel.Children.Add(custom);
        PartInfoPanel.Children.Add(note);

        static string Normalized(string? text) => string.Join(";", (text ?? "").Replace("°", "").Split(new[] { ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(t => t.Replace(" ", "")));
    }

    private void AddInfoSection(string header, IEnumerable<(string Label, string Value)> lines)
    {
        PartInfoPanel.Children.Add(new TextBlock { Text = header, Style = (Style)Resources["SectionLabelStyle"], Margin = new Thickness(0, 6, 0, 4) });
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        int r = 0;
        foreach (var (label, value) in lines)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, Style = (Style)Resources["StatLabelStyle"], Margin = new Thickness(0, 2, 8, 2) };
            var v = new TextBlock { Text = value, Style = (Style)Resources["StatValueStyle"], TextWrapping = TextWrapping.Wrap, MaxWidth = 150, TextAlignment = TextAlignment.Right };
            Grid.SetRow(l, r); Grid.SetRow(v, r); Grid.SetColumn(v, 1);
            grid.Children.Add(l); grid.Children.Add(v);
            r++;
        }
        PartInfoPanel.Children.Add(new Border
        {
            Child = grid, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 8), CornerRadius = new CornerRadius(0), BorderThickness = new Thickness(1),
        });
        if (PartInfoPanel.Children[^1] is Border b)
        {
            b.SetResourceReference(Border.BackgroundProperty, "Theme.Background.FFFFFF");
            b.SetResourceReference(Border.BorderBrushProperty, "Theme.BorderBrush.E5E9F0");
        }
    }

    /// <summary>Hinna ümberarvutuse järel (Kalkulatsioon) värskendatakse avatud detaili info.</summary>
    public void RefreshPartInfo() => ShowPartInfo(_infoPartId);

    // ─── Reeglid: ladumise suund, pikem külg, jäägi arvestus ─────────────

    private TrimMode _trimMode = TrimMode.OneCommonCut;

    private NestLayingDirection SelectedLayingDirection()
        => ((CbLayingDirection?.SelectedItem as ComboBoxItem)?.Tag as string) switch
        {
            "X" => NestLayingDirection.X,
            "Y" => NestLayingDirection.Y,
            _ => NestLayingDirection.Auto,
        };

    private void SelectLayingDirection(NestLayingDirection direction)
    {
        if (CbLayingDirection == null) return;
        string tag = direction.ToString();
        foreach (var item in CbLayingDirection.Items.OfType<ComboBoxItem>())
            if (item.Tag as string == tag) { CbLayingDirection.SelectedItem = item; return; }
    }

    private void SelectTrimMode(TrimMode mode)
    {
        if (CbTrimMode == null) return;
        foreach (var item in CbTrimMode.Items.OfType<ComboBoxItem>())
            if (item.Tag as string == mode.ToString()) { CbTrimMode.SelectedItem = item; return; }
    }

    private void CbTrimMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if ((CbTrimMode?.SelectedItem as ComboBoxItem)?.Tag is string tag && Enum.TryParse<TrimMode>(tag, out var mode))
            _trimMode = mode;
        if (_autoTimer == null) return;   // InitializeComponent: leht pole veel valmis
        // Kaardid, kasutuse värv ja lõuend kasutavad sama jäägi arvestust – kõik värskendatakse koos.
        RefreshConsumptionViews();
    }

    /// <summary>Kaardid, praagi värv, statistika ja lõuend kasutavad sama jäägi arvestust – kõik värskendatakse koos.</summary>
    private void RefreshConsumptionViews()
    {
        if (_autoTimer == null) return;   // InitializeComponent / leht pole veel valmis
        if (_sheets.Count > 0) { UpdateStats(SharedState.CalcRows.Sum(r => r.Quantity)); RefreshSheetList(); GotoSheet(_currentSheetIdx); }
    }

    /// <summary>Jüri 28.10: Reeglite „Alguse nurk” (ainus allikas; hüpikakna kaart seab sama välja). Valimata = alt vasak.</summary>
    private NestStartCorner SelectedStartCorner()
        => NestCorner.Parse((CbStartCorner?.SelectedItem as ComboBoxItem)?.Tag as string);

    private void SelectStartCorner(NestStartCorner corner)
    {
        if (CbStartCorner == null) return;
        foreach (var item in CbStartCorner.Items.OfType<ComboBoxItem>())
            if (item.Tag as string == corner.ToString()) { CbStartCorner.SelectedItem = item; return; }
    }

    /// <summary>Projekti salvestus: reeglite uued väljad.</summary>
    internal (string Direction, bool LongSide, string Trim, string Corner) CaptureWorkspaceRules()
        => (SelectedLayingDirection().ToString(), ChkLongSideAlong?.IsChecked == true, _trimMode.ToString(), SelectedStartCorner().ToString());

    /// <summary>Projekti avamine: reeglite uued väljad (vanas failis puuduvad = automaatne suund, väljas, üks lõige, alt vasak).</summary>
    internal void ApplyWorkspaceRules(string? direction, bool longSide, string? trim, string? corner = null)
    {
        SelectLayingDirection(Enum.TryParse<NestLayingDirection>(direction, out var d) ? d : NestLayingDirection.Auto);
        if (ChkLongSideAlong != null) ChkLongSideAlong.IsChecked = longSide;
        _trimMode = Enum.TryParse<TrimMode>(trim, out var t) ? t : TrimMode.OneCommonCut;
        SelectTrimMode(_trimMode);
        SelectStartCorner(NestCorner.Parse(corner));
    }

    // ─── 27.10 disain: Reeglite „Pööramine”, „Täpsem”, kokkuvõtte rida, lehe kaardi menüü ─────────

    private bool _rotationSync;
    private bool _summaryQueued;
    private bool _sheetMenuOnCard;

    private void InitRulesPanel()
    {
        // „Pööramine” näitab peidetud väljade (samm, nurgad, pikem külg) seisu: projekti avamine, seaded, Loaded.
        CbRotateStep.SelectionChanged += (_, _) => SyncRotationChoice();
        TxtManualRotateStep.TextChanged += (_, _) => SyncRotationChoice();
        ChkLongSideAlong.Checked += (_, _) => SyncRotationChoice();
        ChkLongSideAlong.Unchecked += (_, _) => SyncRotationChoice();
        // Käsitsi vahemiku trükkimise ajal valikut ei vahetata (muidu „0” muutuks kohe „Ainult 0°”-ks ja väli kaoks).
        TxtAllowedAngles.TextChanged += (_, _) => { if (!TxtAllowedAngles.IsKeyboardFocusWithin) SyncRotationChoice(); };
        _extraSheets.CollectionChanged += (_, _) => UpdateSheetPriorityVisibility();
        SyncRotationChoice();
        UpdateSheetPriorityVisibility();
        QueueSummaryRow();   // pärast lehe ehitust (masin, read ja seaded on siis laetud)
    }

    private static string RotationAnglesKey(string? text) => string.Join(";", (text ?? "").Replace("°", "")
        .Split(new[] { ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(a => a.Replace(" ", "")));

    private static string FreeRotationTag(int step) => "free:" + step.ToString(CultureInfo.InvariantCulture);

    private ComboBoxItem? RotationItem(string tag) => CbRotation.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == tag);

    /// <summary>Peidetud väljad → „Pööramine”: pikem külg → „Pikem külg piki lehte”; nurgad „0” / „0; 180” → oma rida; tühjad nurgad →
    /// „Vaba &lt;samm&gt;°” (180° samm = „0° ja 180°”); muu (või pikem külg koos nurkadega) → „Käsitsi…” koos nurgaväljaga.</summary>
    private void SyncRotationChoice()
    {
        if (_rotationSync || CbRotation == null) return;
        _rotationSync = true;
        try
        {
            string angles = RotationAnglesKey(TxtAllowedAngles.Text);
            int step = (int)Math.Round(GetRotateStep());
            string tag = ChkLongSideAlong.IsChecked == true ? (angles.Length == 0 ? "long" : "custom")
                : angles == "0" ? "0"
                : angles == "0;180" || angles.Length == 0 && step >= 180 ? "0; 180"
                : angles.Length == 0 ? FreeRotationTag(step)
                : "custom";
            CbRotation.SelectedItem = RotationItem(tag) ?? AddFreeRotationItem(step);
            TxtAllowedAngles.Visibility = tag == "custom" ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _rotationSync = false; }
    }

    /// <summary>Muu samm (nt käsitsi 15°) saab oma rea „Vaba 15°” enne „0° ja 180°”.</summary>
    private ComboBoxItem AddFreeRotationItem(int step)
    {
        var item = new ComboBoxItem { Content = L($"Vaba {step}°", $"Free {step}°"), Tag = FreeRotationTag(step) };
        var before = RotationItem("0; 180");
        int at = before == null ? -1 : CbRotation.Items.IndexOf(before);
        CbRotation.Items.Insert(at < 0 ? CbRotation.Items.Count : at, item);
        return item;
    }

    /// <summary>Kasutaja valik → peidetud väljad, mida nesting, R-klahv ja projektifail loevad (CbRotateStep, TxtAllowedAngles, ChkLongSideAlong).</summary>
    private void CbRotation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rotationSync || _autoTimer == null || CbRotation.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _rotationSync = true;
        try
        {
            bool custom = tag == "custom";
            if (tag.StartsWith("free:", StringComparison.Ordinal)
                && int.TryParse(tag.Substring(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out int step))
            {
                SelectRotationStep(step);
                TxtAllowedAngles.Text = string.Empty;
            }
            else if (tag == "long") TxtAllowedAngles.Text = string.Empty;
            else if (!custom) TxtAllowedAngles.Text = tag;   // „0; 180” või „0”; samm jääb
            ChkLongSideAlong.IsChecked = tag == "long";
            TxtAllowedAngles.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            if (custom) Dispatcher.BeginInvoke(new Action(() => { TxtAllowedAngles.Focus(); TxtAllowedAngles.SelectAll(); }), DispatcherPriority.Input);
        }
        finally { _rotationSync = false; }
    }

    /// <summary>„Lehtede järjekord” on näha ainult siis, kui lehemõõte on üle ühe.</summary>
    private void UpdateSheetPriorityVisibility()
    {
        if (CbSheetPriority == null || LblSheetPriority == null) return;
        bool several = _extraSheets.Count > 0 || ChkUseSecondSheet?.IsChecked == true || ChkUseThirdSheet?.IsChecked == true;
        CbSheetPriority.Visibility = LblSheetPriority.Visibility = several ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Ridade hinna/aja muutus (Kalkulatsiooni ümberarvutus): kokkuvõte üks kord pärast muudatuste laviini.</summary>
    private void QueueSummaryRow()
    {
        if (_summaryQueued || TxtSumPrice == null) return;
        _summaryQueued = true;
        Dispatcher.BeginInvoke(new Action(() => { _summaryQueued = false; UpdateSummaryRow(); }), DispatcherPriority.Background);
    }

    /// <summary>Kokkuvõtte rida vahekaartide kohal: praak % (kiri v2; sama arv mis „Tulemus”, <c>TxtStatScrapTotal</c>), füüsilised lehed,
    /// koguaeg (nagu Kalkulatsiooni kaart KOGUAEG; masinata Σ lõikeaeg × kogus) ja hind kokku (Σ rea TotalPrice nagu Kalkulatsiooni kokkuvõte).</summary>
    private void UpdateSummaryRow()
    {
        if (TxtSumUtil == null) return;
        bool en = SharedState.Settings?.Language == "en";
        bool hasNest = _sheets.Count > 0;
        TxtSumUtil.Text = hasNest ? TxtStatScrapTotal.Text : "—";
        TxtSumSheets.Text = hasNest ? _sheets.Sum(s => Math.Max(1, s.RepeatCount)).ToString(CultureInfo.InvariantCulture) : "—";

        var machine = CurrentMachine();
        var job = CurrentNestJobTime(machine);
        double minutes;
        string tip;
        if (job == null)
        {
            minutes = SharedState.CalcRows.Sum(r => r.CutTimeMin * r.Quantity);
            tip = L("Lõikeaeg kokku (Σ lõikeaeg × kogus). Vali masin: koguaeg arvutatakse valitud masina järgi.",
                "Total cutting time (Σ cut time × quantity). Select a machine: the total time is computed for the selected machine.");
        }
        else
        {
            bool hasHuman = Services.JobTimeText.HasHumanFactor(SharedState.HumanFactor, machine);
            minutes = hasHuman ? job.TotalMin : job.MachineMin;
            tip = hasHuman ? Services.JobTimeText.Hint(job, en)
                : L("Masina aeg (inimfaktor pole selle masinaga laetud).", "Machine time (no human factor loaded for this machine).");
        }
        TxtSumTime.Text = minutes > 0 ? CompactMinutes(minutes) : "—";
        SumTimeTile.ToolTip = minutes > 0 ? L("Koguaeg ", "Total time ") + Services.JobTimeText.Min(minutes, en) + "\n" + tip : tip;

        bool showPrice = SharedState.Settings?.ShowPricing != false;
        SumPriceTile.Visibility = showPrice ? Visibility.Visible : Visibility.Collapsed;
        SummaryTiles.Columns = showPrice ? 4 : 3;
        double batchPrice = SharedState.CalcRows.Sum(r => r.TotalPrice);
        // Kiri p 1.1: mitme partiiga töös on hind kogu töö oma (nagu pakkumine ja Monitori fail); teiste partiide hind viimasest arvutusest.
        double otherPrice = SharedState.HasMultipleBatches
            ? SharedState.Batches.Where((b, i) => i != SharedState.ActiveBatchIndex)
                .Sum(b => b.LiveRows?.Sum(r => r.TotalPrice) ?? b.Snapshot.Rows?.Sum(r => r.TotalPrice) ?? 0)
            : 0;
        double price = batchPrice + otherPrice;
        TxtSumPrice.Text = price > 0 ? (price < 1000 ? $"{price:0.00} €" : $"{price:0} €") : "—";
        SumPriceTile.ToolTip = price <= 0 ? L("Hinda pole veel arvutatud.", "No price calculated yet.")
            : SharedState.HasMultipleBatches
                ? L($"Kogu töö hind {price:0.00} € ({SharedState.Batches.Count} partiid), sellest see partii {batchPrice:0.00} €.",
                    $"Whole job price {price:0.00} € ({SharedState.Batches.Count} batches), this batch {batchPrice:0.00} €.")
                : L($"Hind kokku {price:0.00} € (Kalkulatsiooni ridade summa).", $"Total price {price:0.00} € (sum of the calculation rows).");
    }

    /// <summary>Lühike aeg kitsale paanile: „12,3 min”, „245 min”, „11,5 h”.</summary>
    private static string CompactMinutes(double minutes) => minutes < 100 ? Services.JobTimeText.Min(minutes)
        : minutes < 600 ? minutes.ToString("0", CultureInfo.InvariantCulture) + " min"
        : (minutes / 60).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + " h";

    /// <summary>Paremklõps lehe kaardil valib selle (SheetsList_SelectionChanged → GotoSheet), menüü tegutseb klõpsatud lehega.</summary>
    private void SheetsList_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _sheetMenuOnCard = false;
        if (e.OriginalSource is not DependencyObject source || ItemsControl.ContainerFromElement(SheetsList, source) is not ListBoxItem item) return;
        _sheetMenuOnCard = true;
        if (!item.IsSelected) item.IsSelected = true;
    }

    private void SheetsList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        bool keyboard = e.CursorLeft < 0 && e.CursorTop < 0;
        bool hasSheet = _currentSheetIdx >= 0 && _currentSheetIdx < _sheets.Count && SheetsList.SelectedIndex >= 0;
        if (!hasSheet || !keyboard && !_sheetMenuOnCard) { e.Handled = true; return; }   // tühi koht: menüüd ei näidata
        MiSheetTrim.IsEnabled = !_isBusy && _sheets[_currentSheetIdx].PlacedParts.Count > 0;
        // Jüri 10.11 (ülevaatus): laojäägi lehe mõõt on jäägi mõõt – suuremaks seda muuta ei saa („Tee leht detailide mõõtu” võib vähendada).
        MiSheetResize.IsEnabled = !_isBusy && !_sheets[_currentSheetIdx].IsStockRemnant;
        // Jüri 10.11 (jäägiladu)
        MiSheetSaveRemnant.IsEnabled = !_isBusy && CanSaveRemnant(_currentSheetIdx);
        bool usesStock = _sheets.Any(s => s.IsStockRemnant && s.PlacedParts.Count > 0);
        MiSheetConsumeRemnants.Visibility = usesStock ? Visibility.Visible : Visibility.Collapsed;
        MiSheetConsumeRemnants.IsEnabled = usesStock && !_isBusy;
    }

    private double LayoutGap() => _layoutRules?.EffectiveGap ?? CurrentGap();

    /// <summary>Kiri v2 (Jüri 08.11): jäägi miinimum laius seadetest (Seaded → Nesting ja eksport, vaikimisi 300 mm); kitsam jääk on praak.</summary>
    internal static double MinRemnantMm() => SharedState.Settings?.NestMinRemnantMm ?? SheetConsumption.DefaultMinRemnantMm;

    /// <summary>Kiri v2: Nestingu lehe jäägi reegel – valitud „Jäägi äralõige”, paigutuse vahe ja jäägi miinimum laius. Kõik kulu, jäägi ja
    /// praagi arvud lehel (statistika, kaardid, lõuend) ja eksport (<see cref="SharedState.CurrentNestTrim"/>) kasutavad seda.</summary>
    private NestTrimRule TrimRule() => new(_trimMode, LayoutGap(), MinRemnantMm());

    /// <summary>Lehe kulu Nestingu lehe reegliga (<see cref="TrimRule"/>).</summary>
    private SheetConsumption Use(NestSheet sheet) => NestMaterialUse.Of(sheet, TrimRule());

    /// <summary>Jäägi joonis valitud arvestusega. Lõuendil on Y alla (lehe Y = 0 all).</summary>
    private bool DrawTrimOverlay(NestSheet sheet, double offX, double offY, double dW, double dH)
    {
        var c = Use(sheet);
        if (_trimMode == TrimMode.NoRemainder || c.RemnantArea < 1) return true;
        // Lehe koordinaadid; üks lõige = riba, kaks lõiget = L-kujuline jääk, astmeline = päris trepp (kiri p 3.3). Jüri 28.10: jääk alguse
        // nurga (sheet.StartCorner) vastasküljel – sama arvestus mis kaartidel (SheetConsumption.RemnantRects).
        // Kiri v2: kitsam jääk kui miinimum laius on praak – seda jäägina ei joonistata.
        var rects = SheetConsumption.RemnantRects(sheet, LayoutGap(), _trimMode, MinRemnantMm()).Select(r => (X: r.X, Y: r.Y, W: r.Width, H: r.Height)).ToList();
        // Astmelise jäägi silt üks kord suurimale tükile, kogu jäägi pindalaga (üksiku tüki mõõdud oleksid eksitavad).
        bool graded = _trimMode == TrimMode.Graded;
        if (graded) rects = rects.OrderByDescending(r => r.W * r.H).ToList();
        bool labelled = false;
        foreach (var (x, y, w, h) in rects.Where(r => r.W * _scale > 6 && r.H * _scale > 6))
        {
            double cx = offX + x * _scale, cy = offY + (sheet.Height - y - h) * _scale, cw = w * _scale, ch = h * _scale;
            // Jääk on kasutatav materjal, mitte viga: neutraalne hall toon katkendjoonega (punane jääb hoiatustele ja madalale kasutusele).
            var rect = new Rectangle
            {
                Width = cw, Height = ch, Fill = new SolidColorBrush(Color.FromArgb(26, 148, 163, 184)),
                Stroke = new SolidColorBrush(Color.FromArgb(140, 148, 163, 184)), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 },
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(rect, cx); Canvas.SetTop(rect, cy);
            NestCanvas.Children.Add(rect);
            // Silt: mõõdud enne pindala – need otsustavad, kas tüki saab uuesti kasutada (arvestuse nimi on reeglites näha).
            if (!labelled && cw > 40 && ch > 16)
            {
                string text = graded
                    ? L($"Jääk (astmeline) {c.RemnantArea / 1e6:0.00} m²", $"Remnant (graded) {c.RemnantArea / 1e6:0.00} m²")
                    : Math.Min(w, h) < 100
                    ? L($"Jääk {Math.Min(w, h):0} mm", $"Remnant {Math.Min(w, h):0} mm")
                    : L($"Jääk {w:0} × {h:0} mm · {c.RemnantArea / 1e6:0.00} m²", $"Remnant {w:0} × {h:0} mm · {c.RemnantArea / 1e6:0.00} m²");
                AddLabel(text, cx + 4, cy + 4, "#A3B1C2", 10);
                labelled = true;
            }
        }
        return true;
    }

    /// <summary>Kasutuse värv kõigis kohtades sama (27.10 disain): efektiivne kasutus (jääk lahutatud) ≥ 85 % roheline, 70–85 % neutraalne,
    /// alla 70 % merevaik. Punast ei kasutata – punane on päris vigadele (kattuvus, detail lehelt väljas).
    /// Jüri 03.11: ainult alati tumedale pinnale (lõuendi märk, kasutuse kaart – tume mõlemas teemas); teemaga muutuvad pinnad kasutavad
    /// <see cref="UtilLevel"/> ja teema võtmeid (lehe kaardid), sest koodis loodud pintsel ei vahetu koos teemaga.</summary>
    internal static SolidColorBrush UtilBrush(double effectivePct, bool onDark = true)
    {
        string hex = effectivePct >= 85 ? (onDark ? "#34D399" : "#047857")
                   : effectivePct >= 70 ? (onDark ? "#CBD5E1" : "#475569")
                   : (onDark ? "#FBBF24" : "#B45309");
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    /// <summary>Kasutuse aste sama piiriga mis <see cref="UtilBrush"/>: 2 = ≥ 85 % (roheline), 1 = 70–85 % (neutraalne), 0 = alla 70 % (merevaik).
    /// Lehe kaardi XAML valib selle järgi teema võtme (Jüri 03.11).</summary>
    internal static int UtilLevel(double effectivePct) => effectivePct >= 85 ? 2 : effectivePct >= 70 ? 1 : 0;

    /// <summary>Efektiivne kasutus %: detailide pind / kuluv materjal = 100 − praak % (kasutatav jääk ei lähe kuluks). Ainult värvi astmeks
    /// (<see cref="UtilBrush"/>, <see cref="UtilLevel"/>): vähe praaki = roheline, palju praaki = merevaik.</summary>
    private static double EffectivePct(SheetConsumption c) => c.ConsumedArea <= 0 ? 0 : 100.0 - c.ScrapPct;

    /// <summary>Kiri v2: praagi protsendi tekst kõigis kohtades sama: „40,1 %”.</summary>
    internal static string ScrapText(double pct) => pct.ToString("0.0", CultureInfo.CurrentCulture) + " %";

    /// <summary>Kiri v2 (Jüri 08.11): lõuendi nurga märk näitab aktiivse lehe praagi protsenti (täituvus vihjes).</summary>
    private void UpdateSheetUtilBadge(NestSheet sheet)
    {
        if (SheetUtilBadge == null) return;
        if (sheet.PlacedParts.Count == 0) { SheetUtilBadge.Visibility = Visibility.Collapsed; return; }
        var c = Use(sheet);
        TxtSheetUtil.Text = L("Praak ", "Scrap ") + ScrapText(c.ScrapPct);
        TxtSheetUtil.Foreground = UtilBrush(EffectivePct(c));
        TxtSheetUtilEff.Text = string.Empty;
        TxtSheetUtilEff.Visibility = Visibility.Collapsed;
        SheetUtilBadge.ToolTip = ScrapTooltip(sheet, c);
        SheetUtilBadge.Visibility = Visibility.Visible;
    }

    /// <summary>Kiri v2: praagi selgitus (valem ja arvud) märgile ja aktiivse lehe reale.</summary>
    private string ScrapTooltip(NestSheet sheet, SheetConsumption c)
    {
        string narrow = c.NarrowRemnantArea >= 1
            ? L($"\nKitsas jääk (alla {MinRemnantMm():0} mm) {c.NarrowRemnantArea / 1e6:0.000} m² on arvestatud kulu ja praagi alla.",
                $"\nNarrow remnant (under {MinRemnantMm():0} mm) {c.NarrowRemnantArea / 1e6:0.000} m² is counted as consumed and scrap.")
            : string.Empty;
        return L($"Praak {ScrapText(c.ScrapPct)} = (kulu {c.ConsumedArea / 1e6:0.000} m² − detailid {c.PartArea / 1e6:0.000} m²) / kulu ({SheetConsumption.Label(_trimMode)}). Augud on praak.{narrow}\nTäituvus kogu lehest {sheet.UtilPct:0.0} %.",
            $"Scrap {ScrapText(c.ScrapPct)} = (consumed {c.ConsumedArea / 1e6:0.000} m² − parts {c.PartArea / 1e6:0.000} m²) / consumed ({SheetConsumption.Label(_trimMode, true)}). Holes are scrap.{narrow}\nUtilisation of the whole sheet {sheet.UtilPct:0.0} %.");
    }

    /// <summary>Kiri v2 (Jüri 08.11): „Paigutus” (endine „Statistika”) – kogu töö kulu, jääk ja praak m² (praak % on suurel kaardil); kulu kg, kui materjali
    /// tihedus on teada. Endine eraldi tekstiplokk (jäägi äralõige, kulu, lehtede mõõdud) kordas sama infot ja eemaldati.</summary>
    private void UpdateConsumptionStats()
    {
        if (TxtStatConsumed == null) return;
        if (_sheets.Count == 0)
        {
            TxtStatConsumed.Text = TxtStatRemnant.Text = TxtStatScrapArea.Text = "—";
            return;
        }
        var rule = TrimRule();
        var t = NestMaterialUse.Totals(_sheets, rule);
        double consumedKg = 0;
        bool weightKnown = true;
        foreach (var s in _sheets)
        {
            // 2.7.32 (kiri p 3.3): kulu kg samast arvestusest; tundmatu materjal → kg-d ei näidata.
            if (s.PlacedParts.Count == 0) continue;
            var mat = SharedState.Materials.FirstOrDefault(m => string.Equals(m.Key, s.PlacedParts[0].Part.MaterialKey, StringComparison.OrdinalIgnoreCase));
            if (mat == null || mat.Density <= 0) weightKnown = false;
            else consumedKg += NestMaterialUse.ConsumedWeightKg(s, rule, mat.ThicknessMm, mat.Density) * Math.Max(1, s.RepeatCount);
        }
        string kg = weightKnown && consumedKg > 0 ? $" · {consumedKg:0.0} kg" : string.Empty;
        TxtStatConsumed.Text = $"{t.ConsumedArea / 1e6:0.000} m²{kg}";
        TxtStatRemnant.Text = $"{t.RemnantArea / 1e6:0.000} m²";
        TxtStatScrapArea.Text = $"{t.ScrapArea / 1e6:0.000} m²";
        string rules = L($"Jäägi äralõige: {SheetConsumption.Label(_trimMode)}; jäägi miinimum laius {MinRemnantMm():0} mm (Seaded → Nesting ja eksport).",
            $"Remnant cut-off: {SheetConsumption.Label(_trimMode, true)}; minimum remnant width {MinRemnantMm():0} mm (Settings → Nesting and export).");
        string narrow = t.NarrowRemnantArea >= 1
            ? L($"\nKitsas jääk {t.NarrowRemnantArea / 1e6:0.000} m² on kulu sees.", $"\nNarrow remnant {t.NarrowRemnantArea / 1e6:0.000} m² is included in consumed.")
            : string.Empty;
        TxtStatConsumed.ToolTip = LblStatConsumed.ToolTip = L("Kuluv materjal: lehtede osa, mis läheb kulu alla (detailid, nende vahe ja kitsas jääk). ",
            "Consumed material: the part of the sheets that is used up (parts, the spacing between them and narrow remnants). ") + rules + narrow;
        TxtStatRemnant.ToolTip = LblStatRemnant.ToolTip = L("Kasutatav jääk: ei lähe kulu alla. ", "Usable remnant: not consumed. ") + rules;
        TxtStatScrapArea.ToolTip = LblStatScrapArea.ToolTip = L(
            "Praak % = (kulu − detailide netopind) / kulu × 100. Detailide augud on praak. Praak % on ka Kalkulatsiooni Excelis (leht „Nesting”); Monitori faili veerg B on sama praak, üks arv masina ja materjali kohta. ",
            "Scrap % = (consumed − net part area) / consumed × 100. Part holes are scrap. Scrap % is also in the Calculation Excel (sheet “Nesting”); column B of the Monitor file is the same scrap, one figure per machine and material. ") + rules;
    }

    // ─── Lehtede nimekiri (kiri p 2.1.6) ─────────────────────────────────

    /// <summary>Üks lehemõõt nimekirjas: peamine leht (TxtSheetW/H) või lisaleht (<see cref="ExtraSheetInput"/>).</summary>
    public sealed class SheetSizeItem
    {
        public string Material { get; init; } = string.Empty;
        public string LengthText { get; init; } = string.Empty;
        public string WidthText { get; init; } = string.Empty;
        /// <summary>Mitu lehte sellest mõõdust praegune nesting kasutab (korduvad lehed kaasa arvatud); tühi = pole veel arvutatud.</summary>
        public string ConsumptionText { get; init; } = string.Empty;
        public ExtraSheetInput? Extra { get; init; }
        /// <summary>Jüri 10.11 (jäägiladu): laojäägi rida (mõõt fikseeritud, kogus 1).</summary>
        public StockRemnant? Remnant { get; init; }
    }

    /// <summary>Tavalised lehe formaadid; pingile näidatakse need, mis mahuvad selle lauale (Disc/Fiber 3000×1500, Laser1 6000×2000, Star/Gaas 6000×2500).</summary>
    public static readonly (double Length, double Width)[] StandardSheetFormats =
    {
        (2000, 1000), (2500, 1250), (3000, 1500), (4000, 1500), (4000, 2000), (6000, 1500), (6000, 2000), (6000, 2500),
    };

    public static IReadOnlyList<(double Length, double Width)> SheetFormatsFor(MachineConfig? machine)
        => machine == null ? StandardSheetFormats : StandardSheetFormats.Where(f => MachineSheetPolicy.Fits(machine, f.Length, f.Width)).ToList();

    private static MachineConfig? CurrentMachine() => SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);

    private static string CurrentMaterialText()
    {
        var group = SharedState.SelectedMaterialGroup; var mark = SharedState.SelectedMaterialMark; var thickness = SharedState.SelectedThicknessMm;
        var mat = SharedState.ChosenFirst().FirstOrDefault(m => m.GroupLabel == group && MaterialSelection.MatchesDisplay(m, mark, SharedState.SelectedMaterialTemper)
            && thickness is double t && Math.Abs(m.ThicknessMm - t) < 0.001);
        if (mat != null) return MonitorSheetWriter.MaterialSpec(mat, mat.ThicknessMm);
        var row = SharedState.CalcRows.FirstOrDefault(r => r.MaterialKey.Length > 0);
        var rowMat = row == null ? null : SharedState.Materials.FirstOrDefault(m => m.Key == row.MaterialKey);
        return rowMat != null ? MonitorSheetWriter.MaterialSpec(rowMat, rowMat.ThicknessMm) : L("materjal valimata", "no material");
    }

    private void RefreshSheetSizeList()
    {
        if (SheetSizeList == null) return;
        string material = CurrentMaterialText();
        var items = new List<SheetSizeItem> { new() { Material = material, LengthText = $"{TxtSheetW.Text} mm", WidthText = $"{TxtSheetH.Text} mm", ConsumptionText = SheetCountOfSize(TxtSheetW.Text, TxtSheetH.Text) } };
        items.AddRange(_extraSheets.Select(x => new SheetSizeItem { Material = material, LengthText = $"{x.WidthText} mm", WidthText = $"{x.HeightText} mm", ConsumptionText = SheetCountOfSize(x.WidthText, x.HeightText), Extra = x }));
        items.AddRange(StockSheetItems());   // Jüri 10.11 (jäägiladu): „Jääk J-0012” read, kogus 1
        int keep = Math.Max(0, SheetSizeList.SelectedIndex);
        SheetSizeList.ItemsSource = items;
        SheetSizeList.SelectedIndex = Math.Min(keep, items.Count - 1);
    }

    /// <summary>Lehtede arv sellest mõõdust praeguses nestingus (TruTopsi „Consumption”): sama pikkuse ja laiusega lehed, kordused kaasa.</summary>
    private string SheetCountOfSize(string? lengthText, string? widthText)
    {
        if (_sheets.Count == 0) return string.Empty;
        if (!double.TryParse((lengthText ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double length)
            || !double.TryParse((widthText ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double width)) return string.Empty;
        int count = _sheets.Where(sh => !sh.IsStockRemnant && Math.Abs(sh.Width - length) < 0.5 && Math.Abs(sh.Height - width) < 0.5).Sum(sh => Math.Max(1, sh.RepeatCount));
        return count.ToString(CultureInfo.InvariantCulture);
    }

    private void BtnSheetNew_Click(object sender, RoutedEventArgs e)
    {
        var size = SheetSizeDialog.Ask(Window.GetWindow(this), CurrentMachine(), null, L("Uus leht", "New sheet"));
        if (size == null) return;
        _extraSheets.Add(new ExtraSheetInput { Label = $"Leht {_extraSheets.Count + 4}", WidthText = Num(size.Value.Length), HeightText = Num(size.Value.Width) });
        AfterSheetListChange();
    }

    private void BtnSheetEdit_Click(object sender, RoutedEventArgs e) => EditSelectedSheet();
    private void SheetSizeList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => EditSelectedSheet();

    private void EditSelectedSheet()
    {
        if (SheetSizeList.SelectedItem is not SheetSizeItem item) return;
        if (item.Remnant != null)
        {
            SetStatus(L($"Laojäägi {item.Remnant.Number} mõõt on fikseeritud ({item.Remnant.SizeText}). Eemalda see ja vali laost teine jääk.",
                $"The size of stock remnant {item.Remnant.Number} is fixed ({item.Remnant.SizeText}). Remove it and pick another remnant from stock."), StatusKind.Info);
            return;
        }
        (double, double)? current = item.Extra == null
            ? (TryParseNumber(TxtSheetW.Text, 3000), TryParseNumber(TxtSheetH.Text, 1500))
            : (TryParseNumber(item.Extra.WidthText, 3000), TryParseNumber(item.Extra.HeightText, 1500));
        var size = SheetSizeDialog.Ask(Window.GetWindow(this), CurrentMachine(), current, L("Muuda lehe mõõtu", "Edit sheet size"));
        if (size == null) return;
        if (item.Extra == null) { TxtSheetW.Text = Num(size.Value.Length); TxtSheetH.Text = Num(size.Value.Width); }
        else { item.Extra.WidthText = Num(size.Value.Length); item.Extra.HeightText = Num(size.Value.Width); ExtraSheetList.Items.Refresh(); }
        AfterSheetListChange();
    }

    private void BtnSheetDelete_Click(object sender, RoutedEventArgs e)
    {
        if (SheetSizeList.SelectedItem is not SheetSizeItem item) return;
        if (item.Remnant != null)
        {
            // Jüri 10.11: jääk välja ja laos tagasi „laos” (ainult selle töö reserveering).
            var removed = item.Remnant;
            _stockSheets.RemoveAll(r => r.Id == removed.Id);
            AfterSheetListChange();
            _ = ReleaseStockRemnantAsync(removed);
            return;
        }
        if (item.Extra != null) _extraSheets.Remove(item.Extra);
        else if (_extraSheets.Count > 0)
        {
            // Peamine leht kustutatakse: esimene lisaleht saab peamiseks.
            var first = _extraSheets[0];
            TxtSheetW.Text = first.WidthText; TxtSheetH.Text = first.HeightText;
            _extraSheets.RemoveAt(0);
        }
        else
        {
            TxtStatus.Text = L("Vähemalt üks leht peab jääma – muuda selle mõõtu.", "At least one sheet must remain – edit its size instead.");
            SetStatusKind(StatusKind.Warn);
            return;
        }
        for (int i = 0; i < _extraSheets.Count; i++) _extraSheets[i].Label = $"Leht {i + 4}";
        AfterSheetListChange();
    }

    private void AfterSheetListChange()
    {
        ExtraSheetList.Items.Refresh();
        SyncSheetSettingsSilently();   // SharedState lehemõõdud ajakohaseks (vigane leht jääb vaikselt kehtetuks)
        RefreshSheetSizeList();
        MarkInputChanged();
    }

    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>Lehe mõõdu hüpikaken (kiri p 2.1.6.3–2.1.6.4.3): formaat pingi järgi + pikkus ja laius käsitsi.</summary>
internal static class SheetSizeDialog
{
    private static string L(string et, string en) => SharedState.Settings?.Language == "en" ? en : et;

    /// <param name="keepOrientation">27.10 disain: nestitud lehe mõõdu muutmisel jääb suund (pikkus = X, laius = Y); muidu pikem külg ette.</param>
    public static (double Length, double Width)? Ask(Window? owner, MachineConfig? machine, (double Length, double Width)? current, string title, bool keepOrientation = false)
    {
        var formats = NestPage.SheetFormatsFor(machine);
        var win = new Window
        {
            Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen, ShowInTaskbar = false,
        };
        win.SetResourceReference(Window.BackgroundProperty, "Theme.Named.BgBrush");
        win.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Theme.Named.TextBrush");   // Jüri 03.11: ka siltideta tekst teemast
        var grid = new Grid { Margin = new Thickness(16), MinWidth = 300 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 5; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        TextBlock Label(string text, int row)
        {
            var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.TextBrush");
            Grid.SetRow(t, row); grid.Children.Add(t); return t;
        }
        Label(L("Lehe formaat", "Sheet format"), 0);
        var combo = new ComboBox { Margin = new Thickness(0, 4, 0, 4), MinWidth = 160 };
        combo.Items.Add(L("— käsitsi —", "— custom —"));
        foreach (var f in formats) combo.Items.Add($"{f.Length:0}x{f.Width:0}");
        Grid.SetRow(combo, 0); Grid.SetColumn(combo, 1); grid.Children.Add(combo);
        Label(L("Pikkus mm", "Length mm"), 1);
        var length = new TextBox { Margin = new Thickness(0, 4, 0, 4), Text = current is { } c1 ? c1.Length.ToString("0.##", CultureInfo.InvariantCulture) : "3000" };
        Grid.SetRow(length, 1); Grid.SetColumn(length, 1); grid.Children.Add(length);
        Label(L("Laius mm", "Width mm"), 2);
        var width = new TextBox { Margin = new Thickness(0, 4, 0, 4), Text = current is { } c2 ? c2.Width.ToString("0.##", CultureInfo.InvariantCulture) : "1500" };
        Grid.SetRow(width, 2); Grid.SetColumn(width, 1); grid.Children.Add(width);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 320, Margin = new Thickness(0, 6, 0, 0) }.Fg("Theme.Named.DangerBrush");   // Jüri 03.11: teema võti, mitte Crimson
        Grid.SetRow(error, 3); Grid.SetColumnSpan(error, 2); grid.Children.Add(error);

        bool syncing = false;
        void SelectMatching()
        {
            if (syncing) return;
            syncing = true;
            string key = $"{length.Text.Trim()}x{width.Text.Trim()}";
            combo.SelectedIndex = combo.Items.IndexOf(key) is int i and >= 0 ? i : 0;
            syncing = false;
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (syncing || combo.SelectedIndex <= 0) return;
            var f = formats[combo.SelectedIndex - 1];
            syncing = true;
            length.Text = f.Length.ToString("0", CultureInfo.InvariantCulture);
            width.Text = f.Width.ToString("0", CultureInfo.InvariantCulture);
            syncing = false;
        };
        length.TextChanged += (_, _) => SelectMatching();
        width.TextChanged += (_, _) => SelectMatching();
        SelectMatching();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L("Loobu", "Cancel"), Width = 80, IsCancel = true };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        Grid.SetRow(buttons, 4); Grid.SetColumnSpan(buttons, 2); grid.Children.Add(buttons);
        (double, double)? result = null;
        ok.Click += (_, _) =>
        {
            if (!double.TryParse(length.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double l) || !(l > 0)
                || !double.TryParse(width.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) || !(w > 0))
            {
                error.Text = L("Sisesta pikkus ja laius millimeetrites (positiivsed arvud).", "Enter length and width in millimetres (positive numbers).");
                return;
            }
            if (machine != null && !MachineSheetPolicy.Fits(machine, l, w))
            {
                var bed = MachineSheetPolicy.Bed(machine);
                error.Text = L($"Leht {l:0}×{w:0} mm ei mahu masinale „{machine.Name}” (tööala {bed.Width:0}×{bed.Height:0} mm).",
                    $"Sheet {l:0}×{w:0} mm does not fit „{machine.Name}” (work area {bed.Width:0}×{bed.Height:0} mm).");
                return;
            }
            result = keepOrientation ? (l, w) : (Math.Max(l, w), Math.Min(l, w));
            win.DialogResult = true;
        };
        win.Content = grid;
        return win.ShowDialog() == true ? result : null;
    }
}
