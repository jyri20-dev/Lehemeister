using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Jüri 10.11 (jäägiladu, „Mahalõiked võiks saada veel eraldi lehtedele panna”): lehe äralõigatud jääk lattu (mõõt, materjal) ja hiljem
/// tagasi nestingusse.
/// <list type="bullet">
/// <item>„Salvesta jääk lattu” (Tulemus → Aktiivne leht ja lehe kaardi paremklõps): kasutatav jääk valitud jäägi äralõikega ja jäägi miinimum
/// laiusega (<see cref="StockRemnants.ReusableRects"/>); aknas mõõt (ainult vähendada), materjal (fikseeritud), asukoht ja kogus = lehe kordus.
/// Sama paigutuse teine salvestus küsib üle (<see cref="StockRemnants.SourceKey"/>).</item>
/// <item>„+ Jääk laost…” (Lehe formaadid): partii materjali ja paksusega laojäägid; valitud jääk on Lehe formaatides rida „Jääk J-0012” (kogus 1)
/// ja nesting kasutab seda enne täislehti (<see cref="RemnantFirstNesting"/>).</item>
/// <item>Monitori eksport / saatmine või „Märgi jäägid kasutatuks”: kasutatud laojäägid märgitakse laos kasutatuks (küsitakse üks kord) ja
/// jäägilehe enda jäägi saab uuesti lattu panna.</item>
/// </list>
/// Ladu: ühine NAS-i server (Seaded → Server ja failid) või ilma serverita selle arvuti fail (<see cref="RemnantStock"/>).
/// </summary>
public partial class NestPage
{
    /// <summary>Selle partii Lehe formaatidesse lisatud laojäägid (koopia laokirjest).</summary>
    private readonly List<StockRemnant> _stockSheets = new();

    /// <summary>Seansis juba kasutatuks märgitud laojäägid (ainult õnnestunud muudatus) – eksport ei küsi nende kohta uuesti. „Ei” vastus
    /// jätab jäägi reserveerituks ja järgmine eksport küsib uuesti.</summary>
    private readonly HashSet<string> _consumeAsked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>„Salvesta jääk lattu” käib (topeltklõps ei salvesta kaks korda).</summary>
    private bool _savingRemnant;

    private static IRemnantStore? _remnantStore;

    /// <summary>Jäägiladu (Ui.Smoke asendab selle mälus olevaga).</summary>
    public static IRemnantStore RemnantStore
    {
        get => _remnantStore ??= RemnantStock.ForUser(App.AppDataDir);
        set => _remnantStore = value;
    }

    private static string StoreNotice() => RemnantStore is RemnantStock stock && stock.LastNotice.Length > 0 ? " " + stock.LastNotice : string.Empty;

    private static bool English => SharedState.Settings?.Language == "en";

    // ─── Lehe formaadid: laojäägi read ──────────────────────────────────

    private IEnumerable<SheetSizeItem> StockSheetItems() => _stockSheets.Select(r => new SheetSizeItem
    {
        Material = StockRemnants.SheetLabel(r.Number, English) + (r.MaterialName.Length > 0 ? " · " + r.MaterialName : string.Empty),
        LengthText = $"{Math.Max(r.WidthMm, r.HeightMm):0} mm",
        WidthText = $"{Math.Min(r.WidthMm, r.HeightMm):0} mm",
        ConsumptionText = _sheets.Count == 0 ? "1" : _sheets.Count(s => s.StockRemnantId == r.Id).ToString(CultureInfo.InvariantCulture) + " / 1",
        Remnant = r,
    });

    /// <summary>Selle jooksu laojäägid: valitud lehtede ümberarvutusel ainult need, mida alles jäävad lehed ei kasuta.</summary>
    private List<StockRemnantSheet> StockSheetsForRun(IReadOnlyList<NestSheet>? selected, IReadOnlyList<NestSheet> accepted)
    {
        var kept = selected == null ? new HashSet<string>()
            : accepted.Where(s => !selected.Contains(s) && s.IsStockRemnant).Select(s => s.StockRemnantId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _stockSheets.Where(r => !kept.Contains(r.Id)).Select(StockRemnantSheet.From).ToList();
    }

    /// <summary>
    /// Ülevaatus 10.11: Lehe formaatide laojäägid laoga kokku (arvutuse algul ja projekti avamisel). Jääk jääb, kui see on laos või selle töö
    /// reserveeringus (<see cref="StockRemnants.StillOurs"/>); kasutatud, maha kantud, kustutatud või teise töö reserveeritud jääk eemaldatakse
    /// ja tagastatakse üherealine teade. Laos olev (reserveering vabastati) reserveeritakse uuesti. Ladu kättesaamatu → kõik jääb (võrguta töö).
    /// </summary>
    internal async Task<string> RefreshStockSheetsAsync()
    {
        if (_stockSheets.Count == 0) return string.Empty;
        IReadOnlyList<StockRemnant> stock;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try { stock = await RemnantStore.ListAsync(limit.Token); }
        catch (Exception ex) when (ex is RemnantStoreException or OperationCanceledException)
        {
            AppLogger.Log("Nesting", "Jäägiladu: Lehe formaatide jääke ei saanud laoga kontrollida: " + ex.Message);
            return string.Empty;
        }
        bool offline = RemnantStore is RemnantStock rs && rs.LastNotice.StartsWith("Server pole kättesaadav", StringComparison.Ordinal);
        var dropped = new List<string>();
        foreach (var ours in _stockSheets.ToList())
        {
            var current = stock.FirstOrDefault(r => string.Equals(r.Id, ours.Id, StringComparison.OrdinalIgnoreCase));
            if (current == null)
            {
                if (!offline) { _stockSheets.Remove(ours); dropped.Add($"{ours.Number} ({L("laost kustutatud", "deleted from stock")})"); }
                continue;
            }
            if (!StockRemnants.StillOurs(current, ours))
            {
                _stockSheets.Remove(ours);
                dropped.Add($"{ours.Number} ({StockRemnantStatus.Label(current.Status, English)}{(current.Status == StockRemnantStatus.Reserved && current.ReservedFor.Length > 0 ? ": " + current.ReservedFor : current.UsedProject.Length > 0 ? ": " + current.UsedProject : string.Empty)})");
                continue;
            }
            if (current.Status == StockRemnantStatus.InStock && !offline)
            {
                // Reserveering vabastati vahepeal (või vanem projekt): reserveeri uuesti selle töö nimel.
                string reservation = ours.ReservedFor.Length > 0 ? ours.ReservedFor : StockRemnants.ReservationFor(CurrentJobName());
                try
                {
                    await RemnantStore.UpdateAsync(ours.Id, new StockRemnantChange(StockRemnantStatus.Reserved, ExpectedRevision: current.Revision, Job: reservation));
                    ours.ReservedFor = reservation; ours.Status = StockRemnantStatus.Reserved;
                }
                catch (RemnantStoreException ex) when (ex.StatusCode == 409)
                {
                    _stockSheets.Remove(ours); dropped.Add($"{ours.Number} ({ex.Message})");
                }
                catch (RemnantStoreException ex) { AppLogger.Log("Nesting", $"Jäägiladu: {ours.Number} uuesti reserveerimine ebaõnnestus: {ex.Message}"); }
            }
        }
        if (dropped.Count == 0) return string.Empty;
        RefreshSheetSizeList();
        string text = L($"Lehe formaatidest eemaldati laojääk {string.Join(", ", dropped)} – see pole enam selle töö jaoks laos.",
            $"Removed stock remnant {string.Join(", ", dropped)} from the sheet formats – it is no longer in stock for this job.");
        AppLogger.Log("Nesting", "Jäägiladu: " + text);
        return text;
    }

    /// <summary>Projekti/partii avamisel: Lehe formaatide laojäägid laoga kokku (teade olekureal).</summary>
    private async void CheckStockSheetsOnOpen()
    {
        try
        {
            string notice = await RefreshStockSheetsAsync();
            if (notice.Length > 0) SetStatus(notice, StatusKind.Warn);
        }
        catch (Exception ex) { AppLogger.LogException("Nesting", ex, "laojäägid projekti avamisel"); }
    }

    /// <summary>Laojäägi rida eemaldati Lehe formaatidest: jääk tagasi lattu (ainult selle töö enda reserveering).</summary>
    private async Task ReleaseStockRemnantAsync(StockRemnant ours)
    {
        try
        {
            await RemnantStore.UpdateAsync(ours.Id, new StockRemnantChange(StockRemnantStatus.InStock, Job: ours.ReservedFor));
            SetStatus(L($"Laojääk {ours.Number} eemaldati ja on jälle laos.", $"Stock remnant {ours.Number} removed and back in stock.") + StoreNotice(), StatusKind.Info);
        }
        catch (RemnantStoreException ex)
        {
            SetStatus(L($"Laojääk {ours.Number} eemaldati Lehe formaatidest; laos jäi see muutmata: ", $"Stock remnant {ours.Number} removed from the sheet formats; unchanged in stock: ") + ex.Message, StatusKind.Warn);
        }
    }

    /// <summary>Kas senine paigutus kasutab täpselt neid laojääke, mis selles jooksus on (muidu arvutatakse uus paigutus).</summary>
    private static bool SameStockRemnants(IReadOnlyList<NestSheet> accepted, IReadOnlyList<StockRemnantSheet> run)
    {
        var used = accepted.Where(s => s.IsStockRemnant).Select(s => s.StockRemnantId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Jääk, millele ükski detail ei mahtunud, ei ole paigutuses: siis ei saa senist paigutust jääkide järgi hinnata – arvutatakse uuesti.
        return used.SetEquals(run.Select(r => r.Id));
    }

    /// <summary>Partii materjali võti ja paksus (valitud materjal, muidu esimene rida).</summary>
    private static (string? Key, double? Thickness, MaterialConfig? Material) BatchMaterial()
    {
        var group = SharedState.SelectedMaterialGroup; var mark = SharedState.SelectedMaterialMark; var thickness = SharedState.SelectedThicknessMm;
        var mat = SharedState.ChosenFirst().FirstOrDefault(m => m.GroupLabel == group && MaterialSelection.MatchesDisplay(m, mark, SharedState.SelectedMaterialTemper)
            && thickness is double t && Math.Abs(m.ThicknessMm - t) < 0.001);
        if (mat == null)
        {
            var row = SharedState.CalcRows.FirstOrDefault(r => r.MaterialKey.Length > 0);
            mat = row == null ? null : SharedState.Materials.FirstOrDefault(m => m.Key == row.MaterialKey);
        }
        return (mat?.Key, thickness ?? mat?.ThicknessMm, mat);
    }

    private async void BtnSheetFromStock_Click(object sender, RoutedEventArgs e) => await PickStockRemnantsAsync();

    private async Task PickStockRemnantsAsync()
    {
        if (_isBusy) { SetStatus(L("Oota kuni nesting lõpetab arvutamise.", "Wait until nesting has finished."), StatusKind.Warn); return; }
        var (key, thickness, mat) = BatchMaterial();
        if (thickness == null && key == null)
        {
            SetStatus(L("Vali enne partii materjal ja paksus (Kalkulatsioon) – laost pakutakse sama materjali jääke.",
                "Select the batch material and thickness first (Calculation) – stock remnants of the same material are offered."), StatusKind.Warn);
            return;
        }
        IReadOnlyList<StockRemnant> stock;
        try { stock = await RemnantStore.ListAsync(); }
        catch (RemnantStoreException ex) { SetStatus(L("Jäägiladu ei saanud lugeda: ", "Could not read the remnant stock: ") + ex.Message, StatusKind.Error); return; }
        // Sama jääki ei saa panna kahte partiisse (jääk on üks): teiste partiide valitud jäägid jäävad välja.
        var otherBatches = SharedState.Batches.Where((b, i) => i != SharedState.ActiveBatchIndex)
            .SelectMany(b => b.Snapshot.Nesting?.StockRemnants ?? new List<StockRemnant>()).Select(r => r.Id);
        var choices = StockRemnants.Pickable(stock, key, thickness, _stockSheets.Select(r => r.Id).Concat(otherBatches));
        string materialText = MonitorSheetWriter.MaterialSpec(mat, thickness ?? 0);
        if (choices.Count == 0)
        {
            SetStatus(L($"Laos pole sobivaid jääke ({materialText}).", $"No matching remnants in stock ({materialText}).") + StoreNotice(), StatusKind.Info);
            return;
        }
        var picked = StockPickerDialog.Ask(Window.GetWindow(this), choices, materialText, RemnantStore.IsShared);
        if (picked == null || picked.Count == 0) return;
        var machine = CurrentMachine();
        var tooBig = machine == null ? new List<StockRemnant>() : picked.Where(r => !MachineSheetPolicy.Fits(machine, r.WidthMm, r.HeightMm)).ToList();
        // Ülevaatus 10.11: valitud jääk reserveeritakse selle töö nimel (oodatud versiooniga) – teine töö ei saa seda samal ajal võtta.
        var added = new List<StockRemnant>();
        var refused = new List<string>();
        string notice = string.Empty;
        foreach (var r in picked.Except(tooBig))
        {
            string reservation = StockRemnants.ReservationFor(CurrentJobName());
            try
            {
                var reserved = await RemnantStore.UpdateAsync(r.Id, new StockRemnantChange(StockRemnantStatus.Reserved, ExpectedRevision: r.Revision, Job: reservation));
                var copy = r.Clone();
                copy.Status = StockRemnantStatus.Reserved; copy.ReservedFor = reservation; copy.Revision = Math.Max(r.Revision, reserved.Revision);
                _stockSheets.Add(copy); added.Add(copy);
                notice = StoreNotice();
            }
            catch (RemnantStoreException ex) { refused.Add($"{r.Number}: {ex.Message}"); }
        }
        AfterSheetListChange();
        string numbers = string.Join(", ", added.Select(r => r.Number));
        SetStatus((numbers.Length > 0 ? L($"Lehe formaatidesse lisatud ja reserveeritud {numbers} – nesting kasutab neid enne täislehti.", $"Added and reserved {numbers} – nesting uses them before full sheets.") : string.Empty)
            + (tooBig.Count > 0 ? L($" Ei mahu masinale „{machine!.Name}”: ", $" Does not fit machine „{machine!.Name}”: ") + string.Join(", ", tooBig.Select(r => $"{r.Number} {r.SizeText}")) : string.Empty)
            + (refused.Count > 0 ? L(" Ei saanud reserveerida: ", " Could not reserve: ") + string.Join("; ", refused) : string.Empty)
            + notice, tooBig.Count > 0 || refused.Count > 0 ? StatusKind.Warn : StatusKind.Ok);
    }

    // ─── Jääk lattu ──────────────────────────────────────────────────────

    /// <summary>Kas aktiivse lehe jäägi saab lattu panna (valitud jäägi äralõige ja miinimum laius).</summary>
    private bool CanSaveRemnant(int index) => index >= 0 && index < _sheets.Count
        && StockRemnants.HasReusable(_sheets[index], LayoutGap(), _trimMode, MinRemnantMm());

    /// <summary>Tulemuse paani nupud (aktiivne leht) ajakohaseks.</summary>
    private void UpdateStockRemnantButtons()
    {
        if (BtnSaveRemnant == null) return;
        bool can = CanSaveRemnant(_currentSheetIdx);
        BtnSaveRemnant.IsEnabled = can;
        BtnSaveRemnant.ToolTip = can
            ? L("Salvestab selle lehe kasutatava jäägi (mõõt, materjal) jäägilattu, et seda hiljem nestingus kasutada.",
                "Saves this sheet's reusable remnant (size, material) to the remnant stock for later nesting.")
            : L($"Lehel pole kasutatavat jääki (jäägi äralõige „{SheetConsumption.Label(_trimMode)}”, miinimum laius {StockRemnants.MinSideMm(MinRemnantMm()):0} mm).",
                $"The sheet has no reusable remnant (remnant cut-off „{SheetConsumption.Label(_trimMode, true)}”, minimum width {StockRemnants.MinSideMm(MinRemnantMm()):0} mm).");
        bool usesStock = _sheets.Any(s => s.IsStockRemnant && s.PlacedParts.Count > 0);
        BtnConsumeRemnants.Visibility = usesStock ? Visibility.Visible : Visibility.Collapsed;
        BtnConsumeRemnants.IsEnabled = usesStock;
        var active = _currentSheetIdx >= 0 && _currentSheetIdx < _sheets.Count ? _sheets[_currentSheetIdx] : null;
        TxtActStockRemnant.Text = active?.IsStockRemnant == true
            ? L($"Laojääk {active.StockRemnantNumber} – lõigatakse laost võetud jäägist.", $"Stock remnant {active.StockRemnantNumber} – cut from a remnant taken from stock.")
            : string.Empty;
        TxtActStockRemnant.Visibility = active?.IsStockRemnant == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void BtnSaveRemnant_Click(object sender, RoutedEventArgs e) => await SaveRemnantAsync(_currentSheetIdx);
    private async void MiSheetSaveRemnant_Click(object sender, RoutedEventArgs e) => await SaveRemnantAsync(_currentSheetIdx);

    private async Task SaveRemnantAsync(int index)
    {
        if (_savingRemnant) return;   // topeltklõps: esimene salvestus käib veel
        _savingRemnant = true;
        try { await SaveRemnantCoreAsync(index); }
        finally { _savingRemnant = false; }
    }

    private async Task SaveRemnantCoreAsync(int index)
    {
        if (index < 0 || index >= _sheets.Count) return;
        if (_isBusy) { SetStatus(L("Oota kuni nesting lõpetab arvutamise – siis salvesta jääk lattu.", "Wait until nesting has finished, then save the remnant to stock."), StatusKind.Warn); return; }
        var sheet = _sheets[index];
        var rects = StockRemnants.ReusableRects(sheet, LayoutGap(), _trimMode, MinRemnantMm());
        if (rects.Count == 0)
        {
            SetStatus(L($"Lehel #{index + 1} pole kasutatavat jääki (jäägi äralõige „{SheetConsumption.Label(_trimMode)}”, miinimum laius {StockRemnants.MinSideMm(MinRemnantMm()):0} mm).",
                $"Sheet #{index + 1} has no reusable remnant (remnant cut-off „{SheetConsumption.Label(_trimMode, true)}”, minimum width {StockRemnants.MinSideMm(MinRemnantMm()):0} mm)."), StatusKind.Info);
            return;
        }
        var first = sheet.PlacedParts[0].Part;
        var mat = SharedState.Materials.FirstOrDefault(m => string.Equals(m.Key, first.MaterialKey, StringComparison.OrdinalIgnoreCase)) ?? BatchMaterial().Material;
        double thickness = first.ThicknessMm > 0 ? first.ThicknessMm : mat?.ThicknessMm ?? 0;
        string materialName = MonitorSheetWriter.MaterialSpec(mat, thickness);
        string sourceKey = StockRemnants.SourceKey(sheet);

        IReadOnlyList<StockRemnant> stock;
        try { stock = await RemnantStore.ListAsync(); }
        catch (RemnantStoreException ex) { SetStatus(L("Jäägiladu ei saanud lugeda: ", "Could not read the remnant stock: ") + ex.Message, StatusKind.Error); return; }
        var duplicates = StockRemnants.Duplicates(stock, sourceKey);
        if (duplicates.Count > 0 && MessageBox.Show(Window.GetWindow(this),
                L($"Selle lehe (sama paigutus) jääk on juba laos: {string.Join(", ", duplicates.Select(d => d.DisplayNumber + " " + d.SizeText))}.\n\nSalvestada uuesti?",
                    $"The remnant of this sheet (same layout) is already in stock: {string.Join(", ", duplicates.Select(d => d.DisplayNumber + " " + d.SizeText))}.\n\nSave again?"),
                L("Jääk lattu", "Remnant to stock"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var pieces = rects.Select(r => (Width: Math.Floor(Math.Max(r.Width, r.Height) + 1e-6), Height: Math.Floor(Math.Min(r.Width, r.Height) + 1e-6))).ToList();
        var input = RemnantSaveDialog.Ask(Window.GetWindow(this), index + 1, materialName, pieces, Math.Max(1, sheet.RepeatCount), StockRemnants.MinSideMm(MinRemnantMm()));
        if (input == null) return;

        string project = CurrentJobName(), batch = SharedState.HasMultipleBatches ? L($"Partii {SharedState.ActiveBatchIndex + 1}", $"Batch {SharedState.ActiveBatchIndex + 1}") : string.Empty;
        var saved = new List<StockRemnant>();
        try
        {
            foreach (var piece in input.Pieces)
                for (int n = 0; n < input.Count; n++)
                    saved.Add(await RemnantStore.AddAsync(new StockRemnant
                    {
                        Id = Guid.NewGuid().ToString("D"), MaterialKey = mat?.Key ?? first.MaterialKey, MaterialName = materialName, ThicknessMm = thickness,
                        WidthMm = piece.Width, HeightMm = piece.Height, WeightKg = Math.Round(StockRemnants.WeightKg(piece.Width, piece.Height, thickness, mat?.Density ?? 0), 2),
                        SourceProject = project, SourceBatch = batch, SourceSheet = index + 1, SourceKey = sourceKey, Location = input.Location,
                        Status = StockRemnantStatus.InStock,
                    }));
        }
        catch (RemnantStoreException ex)
        {
            SetStatus((saved.Count > 0 ? L($"Salvestatud {string.Join(", ", saved.Select(r => r.DisplayNumber))}, siis viga: ", $"Saved {string.Join(", ", saved.Select(r => r.DisplayNumber))}, then an error: ") : L("Jääki ei saanud lattu salvestada: ", "Could not save the remnant to stock: ")) + ex.Message, StatusKind.Error);
            return;
        }
        string where = RemnantStore.IsShared ? L("ühisesse jäägilattu (server)", "to the shared remnant stock (server)") : L("selle arvuti jäägilattu", "to this computer's remnant stock");
        SetStatus(L($"Lattu salvestatud {where}: ", $"Saved {where}: ") + string.Join(", ", saved.Select(r => $"{r.DisplayNumber} {r.SizeText}"))
            + (input.Location.Length > 0 ? $" ({input.Location})" : string.Empty) + "." + StoreNotice(), saved.Any(r => r.Pending) ? StatusKind.Warn : StatusKind.Ok);
        AppLogger.Log("Nesting", $"Jääk lattu: leht #{index + 1}, {string.Join(", ", saved.Select(r => $"{r.DisplayNumber} {r.SizeText}"))}, {materialName}, võti {sourceKey}");
    }

    /// <summary>Töö nimi jäägi päritoluks: akna pealkirja failinimi, muidu klient.</summary>
    private string CurrentJobName()
    {
        string title = Window.GetWindow(this)?.Title ?? string.Empty;
        int at = title.IndexOf(" — ", StringComparison.Ordinal);
        string name = at >= 0 ? title[(at + 3)..].Trim() : string.Empty;
        if (name.EndsWith(".fsp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) name = System.IO.Path.GetFileNameWithoutExtension(name);
        if (name.Length == 0) name = SharedState.SelectedClientName.Trim();
        return name.Length > 300 ? name[..300] : name;
    }

    // ─── Laojäägid kasutatuks ────────────────────────────────────────────

    /// <summary>Selle töö reserveeringu tunnus jäägile (aktiivse partii või teise partii salvestatud olekust); tundmatu = "" (teise töö reserveeringut
    /// ei saa siis kasutada).</summary>
    private string OurReservation(string id)
        => _stockSheets.Concat(SharedState.Batches.SelectMany(b => b.Snapshot.Nesting?.StockRemnants ?? new List<StockRemnant>()))
            .FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase))?.ReservedFor ?? string.Empty;

    private async void BtnConsumeRemnants_Click(object sender, RoutedEventArgs e) => await ConsumeStockRemnantsAsync(_sheets, explicitRequest: true);

    /// <summary>Monitori eksport / saatmine: paigutuse laojäägid kasutatuks (küsitakse, vaikimisi „Ei”; kasutatuks märgitud jäägi kohta enam ei küsita).</summary>
    internal void OfferConsumeStockRemnants(IEnumerable<NestSheet> sheets)
    {
        var list = sheets.ToList();
        if (!list.Any(s => s.IsStockRemnant && s.PlacedParts.Count > 0)) return;
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            try { await ConsumeStockRemnantsAsync(list, explicitRequest: false); }
            catch (Exception ex) { AppLogger.LogException("Nesting", ex, "laojäägid kasutatuks"); }
        }));
    }

    private async Task ConsumeStockRemnantsAsync(IReadOnlyList<NestSheet> sheets, bool explicitRequest)
    {
        var used = sheets.Where(s => s.IsStockRemnant && s.PlacedParts.Count > 0)
            .GroupBy(s => s.StockRemnantId!, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .Where(s => explicitRequest || !_consumeAsked.Contains(s.StockRemnantId!)).ToList();
        if (used.Count == 0)
        {
            if (explicitRequest) SetStatus(L("Paigutus ei kasuta laojääke.", "The layout uses no stock remnants."), StatusKind.Info);
            return;
        }
        string job = CurrentJobName();
        string numbers = string.Join(", ", used.Select(s => s.StockRemnantNumber));
        // Ülevaatus 10.11: vaikimisi „Ei” – pakkumine või eksport ei tähenda alati, et leht lõigatakse; jääk jääb siis selle töö reserveeringusse.
        if (MessageBox.Show(Window.GetWindow(this),
                L($"Paigutus kasutab laojääke {numbers}.\n\nMärgi need laos kasutatuks{(job.Length > 0 ? $" (töö „{job}”)" : string.Empty)}?\n\nJah = kasutatud (laost läinud). Ei = jäta reserveerituks (küsitakse järgmisel ekspordil uuesti).",
                    $"The layout uses stock remnants {numbers}.\n\nMark them as used in stock{(job.Length > 0 ? $" (job „{job}”)" : string.Empty)}?\n\nYes = used (gone from stock). No = keep reserved (asked again at the next export)."),
                L("Jäägiladu", "Remnant stock"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        var done = new List<NestSheet>();
        var errors = new List<string>();
        foreach (var sheet in used)
        {
            // Töö reserveeringu tunnus: kasutatuks saab märkida ainult laos oleva või selle töö reserveeritud jäägi (teise töö oma = 409).
            string reservation = OurReservation(sheet.StockRemnantId!);
            try
            {
                await RemnantStore.UpdateAsync(sheet.StockRemnantId!, new StockRemnantChange(StockRemnantStatus.Used, null, job, Job: reservation));
                done.Add(sheet);
                _consumeAsked.Add(sheet.StockRemnantId!);   // ainult õnnestunud muudatus
            }
            catch (RemnantStoreException ex) { errors.Add($"{sheet.StockRemnantNumber}: {ex.Message}"); }
        }
        // Kasutatud jääki Lehe formaatides enam pole (järgmine arvutus seda ei paku) – ka teiste partiide salvestatud olekus; paigutus jääb, kuni
        // arvutatakse uuesti.
        if (done.Count > 0)
        {
            var ids = done.Select(s => s.StockRemnantId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _stockSheets.RemoveAll(r => ids.Contains(r.Id));
            foreach (var batch in SharedState.Batches) batch.Snapshot.Nesting?.StockRemnants?.RemoveAll(r => ids.Contains(r.Id));
            RefreshSheetSizeList();
        }
        SetStatus((done.Count > 0 ? L($"Laos kasutatuks märgitud: {string.Join(", ", done.Select(s => s.StockRemnantNumber))}.", $"Marked as used in stock: {string.Join(", ", done.Select(s => s.StockRemnantNumber))}.") : string.Empty)
            + (errors.Count > 0 ? L(" Ei õnnestunud: ", " Failed: ") + string.Join("; ", errors) : string.Empty) + StoreNotice(), errors.Count > 0 ? StatusKind.Error : StatusKind.Ok);
        // Jäägist võib jääda väiksem jääk: pakutakse selle lattu panekut (sama aken nagu „Salvesta jääk lattu”).
        foreach (var sheet in done)
        {
            int index = _sheets.ToList().IndexOf(sheet);
            if (index < 0 || !CanSaveRemnant(index)) continue;
            var rects = StockRemnants.ReusableRects(sheet, LayoutGap(), _trimMode, MinRemnantMm());
            if (MessageBox.Show(Window.GetWindow(this),
                    L($"Laojäägist {sheet.StockRemnantNumber} (leht #{index + 1}) jääb kasutatav jääk {string.Join(", ", rects.Select(r => $"{Math.Max(r.Width, r.Height):0}×{Math.Min(r.Width, r.Height):0} mm"))}.\n\nSalvestada see lattu?",
                        $"Stock remnant {sheet.StockRemnantNumber} (sheet #{index + 1}) leaves a reusable remnant {string.Join(", ", rects.Select(r => $"{Math.Max(r.Width, r.Height):0}×{Math.Min(r.Width, r.Height):0} mm"))}.\n\nSave it to stock?"),
                    L("Jäägiladu", "Remnant stock"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                await SaveRemnantAsync(index);
        }
        UpdateStockRemnantButtons();
    }
}

/// <summary>Jüri 10.11: „Salvesta jääk lattu” aken – tükid (pikkus × laius, ainult vähendada), materjal (fikseeritud), asukoht ja kogus.</summary>
internal static class RemnantSaveDialog
{
    public sealed record Result(IReadOnlyList<(double Width, double Height)> Pieces, string Location, int Count);

    private static string L(string et, string en) => DialogKit.L(et, en);

    public static Result? Ask(Window? owner, int sheetNumber, string materialName, IReadOnlyList<(double Width, double Height)> pieces, int repeat, double minSide)
    {
        bool en = SharedState.Settings?.Language == "en";
        var win = DialogKit.NewWindow(owner, L("Salvesta jääk lattu", "Save remnant to stock"));
        win.ResizeMode = ResizeMode.NoResize;
        var root = new StackPanel { Margin = new Thickness(16), MinWidth = 360 };
        root.Children.Add(new TextBlock { Text = L($"Leht #{sheetNumber} · {materialName}", $"Sheet #{sheetNumber} · {materialName}"), FontWeight = FontWeights.SemiBold, FontSize = 13 });
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 380, FontSize = 11, Margin = new Thickness(0, 4, 0, 0),
            Text = L($"Mõõdud on leitud kasutatav jääk (ümardatud alla). Neid saab ainult vähendada; mõlemad küljed vähemalt {minSide:0} mm.",
                $"The sizes are the reusable remnant found (rounded down). They can only be made smaller; both sides at least {minSide:0} mm.") }.Fg("Theme.Named.MutedBrush");
        root.Children.Add(note);
        var rows = new List<(CheckBox Use, TextBox Width, TextBox Height, double MaxW, double MaxH)>();
        for (int i = 0; i < pieces.Count; i++)
        {
            var (w, h) = pieces[i];
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var use = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
                Content = pieces.Count > 1 ? L($"Tükk {i + 1}", $"Piece {i + 1}") : L("Jääk", "Remnant") };
            use.SetResourceReference(Control.ForegroundProperty, "Theme.Named.TextBrush");
            var width = new TextBox { Width = 70, Text = w.ToString("0", CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 4, 0) };
            var height = new TextBox { Width = 70, Text = h.ToString("0", CultureInfo.InvariantCulture), Margin = new Thickness(4, 0, 6, 0) };
            line.Children.Add(use); line.Children.Add(width); line.Children.Add(new TextBlock { Text = "×", VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(height); line.Children.Add(new TextBlock { Text = "mm", VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(line);
            rows.Add((use, width, height, w, h));
        }
        root.Children.Add(DialogKit.Label(L("Materjal", "Material"), 12));
        root.Children.Add(new TextBox { Text = materialName, IsReadOnly = true });
        root.Children.Add(DialogKit.Label(L("Asukoht (nt riiul 3)", "Location (e.g. shelf 3)")));
        var location = new TextBox { MaxLength = 200 };
        root.Children.Add(location);
        root.Children.Add(DialogKit.Label(repeat > 1 ? L($"Kogus (sama paigutus {repeat}×)", $"Count (same layout {repeat}×)") : L("Kogus", "Count")));
        var count = new TextBox { Width = 70, HorizontalAlignment = HorizontalAlignment.Left, Text = repeat.ToString(CultureInfo.InvariantCulture), IsEnabled = repeat > 1,
            ToolTip = L("Korduv leht annab sama palju ühesuguseid jääke (kuni lehe kordus).", "A repeated sheet gives as many identical remnants (up to the sheet's repeat count).") };
        root.Children.Add(count);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 380, Margin = new Thickness(0, 8, 0, 0) }.Fg("Theme.Named.DangerBrush");
        root.Children.Add(error);
        root.Children.Add(DialogKit.Buttons(out var ok, out _, L("Salvesta lattu", "Save to stock")));
        Result? result = null;
        ok.Click += (_, _) =>
        {
            var chosen = new List<(double Width, double Height)>();
            foreach (var row in rows.Where(r => r.Use.IsChecked == true))
            {
                if (!double.TryParse(row.Width.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double w)
                    || !double.TryParse(row.Height.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double h))
                { error.Text = L("Sisesta pikkus ja laius millimeetrites.", "Enter the length and width in millimetres."); return; }
                // Pööratud sisestus (laius > pikkus) on sama tükk: kontroll pikema ja lühema külje järgi.
                double a = Math.Max(w, h), b = Math.Min(w, h);
                if (StockRemnants.ValidateSize(a, b, row.MaxW, row.MaxH, minSide, en) is { } message) { error.Text = message; return; }
                chosen.Add((a, b));
            }
            if (chosen.Count == 0) { error.Text = L("Vali vähemalt üks tükk.", "Choose at least one piece."); return; }
            if (!int.TryParse(count.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 1 || n > repeat)
            { error.Text = L($"Kogus peab olema 1…{repeat}.", $"The count must be 1…{repeat}."); return; }
            if (location.Text.Any(char.IsControl)) { error.Text = L("Asukoht peab olema ühel real.", "The location must be on one line."); return; }
            result = new Result(chosen, location.Text.Trim(), n);
            win.DialogResult = true;
        };
        win.Content = root;
        return win.ShowDialog() == true ? result : null;
    }
}

/// <summary>Jüri 10.11: „+ Jääk laost…” valik – partii materjali ja paksusega laos olevad jäägid, suurimad ees (number, mõõt, asukoht, päritolu).</summary>
internal static class StockPickerDialog
{
    private static string L(string et, string en) => DialogKit.L(et, en);

    public static List<StockRemnant>? Ask(Window? owner, IReadOnlyList<StockRemnant> choices, string materialText, bool shared)
    {
        var win = DialogKit.NewWindow(owner, L("Jääk laost", "Remnant from stock"), 560);
        var root = new DockPanel { Margin = new Thickness(16) };
        var head = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
            Text = L($"{materialText}: {choices.Count} jääki {(shared ? "ühises laos (server)" : "selle arvuti laos")}. Vali üks või mitu (Ctrl/Shift). Igaüks on üks leht (kogus 1); nesting kasutab neid enne täislehti.",
                $"{materialText}: {choices.Count} remnants {(shared ? "in the shared stock (server)" : "in this computer's stock")}. Choose one or more (Ctrl/Shift). Each one is one sheet (count 1); nesting uses them before full sheets.") };
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        var buttons = DialogKit.Buttons(out var ok, out _, L("Lisa", "Add"));
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        var list = new ListBox { SelectionMode = SelectionMode.Extended, Height = 260 };
        foreach (var r in choices)
        {
            string source = r.SourceProject.Length > 0 ? r.SourceProject + (r.SourceSheet > 0 ? $" #{r.SourceSheet}" : string.Empty) : string.Empty;
            list.Items.Add(new ListBoxItem
            {
                Tag = r,
                Content = $"{r.Number}   {r.SizeText}   {r.AreaM2:0.00} m²" + (r.Location.Length > 0 ? $"   · {r.Location}" : string.Empty)
                    + (r.Status == StockRemnantStatus.Reserved ? L("   · reserveeritud", "   · reserved") : string.Empty) + (source.Length > 0 ? $"   ({source})" : string.Empty),
            });
        }
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        root.Children.Add(list);
        List<StockRemnant>? result = null;
        ok.Click += (_, _) =>
        {
            result = list.SelectedItems.OfType<ListBoxItem>().Select(i => (StockRemnant)i.Tag).ToList();
            win.DialogResult = true;
        };
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem != null) { result = list.SelectedItems.OfType<ListBoxItem>().Select(i => (StockRemnant)i.Tag).ToList(); win.DialogResult = true; } };
        win.Content = root;
        return win.ShowDialog() == true ? result : null;
    }
}
