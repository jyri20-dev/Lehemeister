using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class QuoteHistoryPage : Page
{
    private readonly QuoteRepository _repo;
    private readonly bool _serverMode;   // serverirežiim: pakkumised serveris (QuoteHistoryPage.Server.cs)
    private List<QuoteRecord> _quotes = new();
    private QuoteRecord? _selected;
    private bool _updatingStatus = false;
    private bool _initialized = false;   // kaitse: ära kutsu Refresh enne init

    public QuoteHistoryPage(QuoteRepository repo, bool serverMode = false)
    {
        _repo = repo;
        _serverMode = serverMode;
        InitializeComponent();
        _initialized = true;
        InitServerMode();
        Loaded += (_, _) => Refresh();
    }

    private void Refresh()
    {
        if (!_initialized || _repo == null || QuotesGrid == null) return;
        if (UseServerList) { _ = RefreshServerAsync(); return; }

        string? status = (CbStatus.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        _quotes = _repo.LoadAll(string.IsNullOrEmpty(status) ? null : status);
        QuotesGrid.ItemsSource = null;
        QuotesGrid.ItemsSource = _quotes;
        TxtCount.Text = $"{_quotes.Count} pakkumist";
    }

    private void BtnRefresh_Click(object s, RoutedEventArgs e) => Refresh();

    private void BtnNewQuote_Click(object s, RoutedEventArgs e)
    {
        // Kiri p 1.1: mitme partiiga töö – pakkumisse lähevad kõigi partiide read (igaüks oma masina, materjali ja paksusega).
        bool multi = SharedState.HasMultipleBatches && Application.Current.MainWindow is MainWindow;
        bool anyRows = multi ? SharedState.Batches.Select((b, i) => i == SharedState.ActiveBatchIndex ? SharedState.CalcRows.Count
                : b.LiveRows?.Count ?? b.Snapshot.Rows?.Count ?? 0).Sum() > 0
            : SharedState.CalcRows.Count > 0;
        if (!anyRows)
        {
            MessageBox.Show("Kalkulatsiooni lehel pole detaile. Impordi esmalt DXF failid.",
                "Tühi", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 2.7.16 (ptk 5.1): lõppkontroll enne salvestust; kasutaja „Tagasi” → pakkumist ei salvestata. Mitme partiiga: ekraanil olev partii.
        if (SharedState.CalcRows.Count > 0 && !FinalCheckHooks.Ensure(FinalCheckTrigger.QuoteSave)) return;

        QuoteRecord quote;
        if (multi)
        {
            // Iga partii arvutatakse praeguste seadetega (nagu koondekspordil); null = mõnda partiid ei saanud avada (põhjus näidatud).
            var parts = ((MainWindow)Application.Current.MainWindow).CollectBatchesForQuote();
            if (parts == null) return;
            quote = BuildBatchQuote(parts);
        }
        else
        {
            var machine = SharedState.Machines.FirstOrDefault(
                m => m.Id == SharedState.SelectedMachineId) ?? SharedState.Machines.FirstOrDefault();
            quote = BuildQuote(machine);
        }
        if (_serverMode) { _ = SaveNewServerQuoteAsync(quote); return; }

        _repo.Save(quote);
        AppLogger.Log("Pakkumine", $"Salvestatud: {quote.QuoteNumber}");
        Refresh();
        MessageBox.Show($"Pakkumine {quote.QuoteNumber} salvestatud!",
            "Salvestatud", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Pakkumine praegusest kalkulatsioonist (2.7.16, ptk 3): klient = valitud klient (2.7.15 salvestas tühja),
    /// <c>TotalMin</c> jääb lõikeajaks, masinaaeg / inimfaktor / koguaeg ja jaotus tulevad <see cref="JobTimeService.Current"/>-ist
    /// (masin valimata → null), <c>CutTimeModel</c> = masina lõikeaja profiil („2.7.15” / „2.7.16”). Faile ega teateid ei tee.</summary>
    internal QuoteRecord BuildQuote(MachineConfig? machine)
    {
        // Ajad ainult valitud masinaga (JobTimeService.Current); varumasin (esimene loendist) annab ainult MachineId nagu 2.7.15-s.
        var job = machine != null && machine.Id == SharedState.SelectedMachineId ? JobTimeService.Current() : null;
        return new QuoteRecord
        {
            QuoteNumber = _repo.GenerateQuoteNumber(),
            ClientName = SharedState.SelectedClientName?.Trim() ?? "",
            MachineId = machine?.Id ?? "",
            Status = "draft",
            TotalEur = SharedState.CalcRows.Sum(r => r.TotalPrice),
            TotalKg = SharedState.CalcRows.Sum(r => r.WeightKg * r.Quantity),
            TotalMin = SharedState.CalcRows.Sum(r => r.CutTimeMin * r.Quantity),
            MachineMin = job?.MachineMin,
            HumanMin = job?.HumanMin,
            JobMin = job?.TotalMin,
            TimeBreakdownJson = job == null ? "" : QuoteTimeBreakdown.From(job).ToJson(),
            CutTimeModel = machine == null ? "" : CutTimeProfile.ProfileOf(machine, SharedState.Settings),
            Rows = SharedState.CalcRows.Select(r =>
            {
                var rec = RowRecord(r);
                rec.CutGas = string.IsNullOrEmpty(SharedState.SelectedCutGas) ? null : SharedState.SelectedCutGas;   // 2.7.33: gaas ja töökava muudavad hinda
                rec.WorkPlanName = string.IsNullOrEmpty(SharedState.SelectedWorkPlanName) ? null : SharedState.SelectedWorkPlanName;
                return rec;
            }).ToList()
        };
    }

    /// <summary>Kiri p 1.1: mitme partiiga töö pakkumine – kõigi partiide read ja summad (<see cref="QuoteBatches.Apply"/>).</summary>
    internal QuoteRecord BuildBatchQuote(IReadOnlyList<QuoteBatchPart> batches)
    {
        var quote = new QuoteRecord
        {
            QuoteNumber = _repo.GenerateQuoteNumber(),
            ClientName = SharedState.SelectedClientName?.Trim() ?? "",
            Status = "draft",
        };
        QuoteBatches.Apply(quote, batches, SharedState.Settings?.ShowPricing == true);
        return quote;
    }

    /// <summary>Kalkulatsiooni rida → pakkumise rida (partii väljad täidab mitme partiiga pakkumisel kutsuja).</summary>
    internal static QuoteRowRecord RowRecord(CalcRowItem r) => new()
    {
        Name = r.Name,
        Width = r.Width,
        Height = r.Height,
        Thickness = r.Thickness,
        Quantity = r.Quantity,
        Area = r.Area,
        Perimeter = r.Perimeter,
        MaterialKey = r.MaterialKey,
        UnitPrice = r.UnitPrice,
        TotalPrice = r.TotalPrice,
        CutTimeMin = r.CutTimeMin,
        WeightKg = r.WeightKg,
        Part = QuotePart.Pack(MainWindow.CaptureRows(new[] { r })[0]),
    };

    /// <summary>Pakkumise rida → Kalkulatsiooni rida (hind ja aeg arvutatakse avamisel praeguste seadetega ümber).</summary>
    internal static CalcRowItem CalcRowFromQuote(QuoteRowRecord row) => QuotePart.Unpack(row.Part) is { } part ? MainWindow.RowFromProject(part) : new()
    {
        Name        = row.Name,
        Width       = row.Width,
        Height      = row.Height,
        Thickness   = row.Thickness,
        Quantity    = row.Quantity,
        Area        = row.Area,
        Perimeter   = row.Perimeter,
        MaterialKey = row.MaterialKey,
        UnitPrice   = row.UnitPrice,
        TotalPrice  = row.TotalPrice,
        CutTimeMin  = row.CutTimeMin,
        WeightKg    = row.WeightKg,
    };

    /// <summary>Mida pakkumise read ei sisalda: vanal pakkumisel ei ole avade arvu ega kontuure, väga suure detaili kontuure ei salvestata.</summary>
    private static string MissingPartsNote(QuoteRecord quote)
    {
        int unknown = 0, shapeless = 0;
        foreach (var row in quote.Rows)
        {
            if (QuotePart.Unpack(row.Part) is not { } part) unknown++;
            else if (part.Outlines.Count == 0 && part.PierceCount > 1) shapeless++;
        }
        string note = "";
        if (unknown > 0)
            note += $"\n\nPakkumine on salvestatud varasema versiooniga: {unknown} detailil puuduvad avade arv ja kontuurid. Aeg ja hind arvutatakse nüüd ilma avadeta ja võivad tulla väiksemad"
                + (quote.TotalEur > 0 ? $" kui pakkumises ({quote.TotalEurStr})" : "") + ". Uue pakkumise jaoks impordi nende joonised uuesti.";
        if (shapeless > 0)
            note += $"\n\n{shapeless} detaili kontuurid olid pakkumise jaoks liiga suured: aeg ja hind tulevad lõikepikkusest ja avade arvust, aga lehel on ristkülik. Lõikefaili jaoks impordi nende joonised uuesti.";
        return note;
    }

    private void BtnDelete_Click(object s, RoutedEventArgs e)
    {
        if (_selected == null) return;
        var res = MessageBox.Show($"Kustuta pakkumine {_selected.QuoteNumber}?",
            "Kustuta", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (res != MessageBoxResult.Yes) return;
        if (_serverMode && _selected.ServerId.Length > 0) { _ = DeleteServerQuoteAsync(_selected); return; }
        _repo.Delete(_selected.QuoteId);
        _selected = null;
        Refresh();
    }

    private void QuotesGrid_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        _selected = QuotesGrid.SelectedItem as QuoteRecord;
        if (_selected == null) return;
        if (!_selected.RowsLoaded) { _ = LoadSelectedDetailAsync(_selected); }   // serveri kirje: read laaditakse
        ShowSelectedDetail();
    }

    private void ShowSelectedDetail()
    {
        if (_selected == null) return;

        TxtDetailNr.Text = _selected.QuoteNumber;
        TxtDetailClient.Text = string.IsNullOrEmpty(_selected.ClientName) ? "—" : _selected.ClientName;
        TxtDetailDate.Text = _selected.DateStr;
        TxtDEur.Text = _selected.TotalEurStr;
        TxtDKg.Text = _selected.TotalKgStr;
        TxtDMin.Text = _selected.TotalMinStr;
        TxtDQty.Text = _selected.RowsCountText;
        // 2.7.16: töö koguaeg salvestamise hetkel; vana rida (veerud NULL) „—”; jaotus Koguaja vihjes.
        TxtDMachineMin.Text = _selected.MachineMinStr;
        TxtDHumanMin.Text = _selected.HumanMinStr;
        TxtDJobMin.Text = _selected.JobMinStr;
        TxtDJobMin.ToolTip = LblDJobMin.ToolTip = _selected.TimeBreakdown?.Describe();
        TxtDModel.Text = string.IsNullOrWhiteSpace(_selected.CutTimeModel) ? "—" : _selected.CutTimeModel;
        TxtNotes.Text = _selected.Notes;
        // Serveri kirje read laadimata: muudatus läheks kaotsi (laadimine kirjutab üle) – muutmine lubatakse pärast laadimist.
        TxtNotes.IsReadOnly = !_selected.RowsLoaded;
        CbDetailStatus.IsEnabled = _selected.RowsLoaded;

        _updatingStatus = true;
        foreach (ComboBoxItem item in CbDetailStatus.Items)
            if (item.Tag?.ToString() == _selected.Status)
            { CbDetailStatus.SelectedItem = item; break; }
        _updatingStatus = false;
    }

    private void CbStatus_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        Refresh();
    }

    private void CbDetailStatus_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (_updatingStatus || _selected == null) return;
        var tag = (CbDetailStatus.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "draft";
        if (_serverMode && _selected.ServerId.Length > 0) { ChangeServerQuoteStatus(_selected, tag); return; }
        _repo.UpdateStatus(_selected.QuoteId, tag);
        _selected.Status = tag;
        Refresh();
    }

    private void TxtNotes_TextChanged(object s, TextChangedEventArgs e)
    {
        if (_selected == null) return;
        if (_serverMode && _selected.ServerId.Length > 0) { ChangeServerQuoteNotes(_selected, TxtNotes.Text); return; }
        if (_selected.Notes == TxtNotes.Text) return;   // valimisel seatud tekst: muudatust pole (seotud pakkumine jääks muidu „saatmata”)
        _selected.Notes = TxtNotes.Text;
        _repo.Save(_selected);
    }

    private async void BtnLoadToCalc_Click(object s, RoutedEventArgs e)
    {
        try { await LoadToCalcAsync(); }
        catch (Exception ex)   // async void: töötlemata erind sulgeks programmi
        {
            AppLogger.LogException("Pakkumine", ex, "Pakkumise laadimine kalkulatsiooni");
            MessageBox.Show("Pakkumise laadimine ebaõnnestus:\n" + ex.Message, "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task LoadToCalcAsync()
    {
        if (_selected == null) return;
        if (_serverMode && _selected.ServerId.Length > 0 && !await PrepareServerQuoteOpenAsync(_selected)) return;   // seotud ühine töö avati või katkestati
        if (_selected == null || _selected.Rows.Count == 0) return;
        // 2.7.31 (partiid): pakkumise laadimine asendab kogu töö – mitme partiiga töös küsitakse enne, kui midagi muudetakse.
        if (Application.Current.MainWindow is MainWindow owner && !owner.ConfirmReplaceWork("Pakkumise laadimine"))
            return;

        // Kiri p 1.1: mitme partiiga pakkumine → iga partii taastatakse oma masina, materjali, paksuse ja ridadega ning kõik nestitakse.
        if (QuoteBatches.IsMultiBatch(_selected.Rows) && Application.Current.MainWindow is MainWindow batchOwner)
        {
            var groups = QuoteBatches.GroupForRestore(_selected.Rows);
            int rowCount = _selected.Rows.Count;
            try
            {
                SharedState.SelectedClientName = _selected.ClientName ?? string.Empty;
                string problems = batchOwner.RestoreQuoteBatches(groups);
                problems = (problems + MissingPartsNote(_selected)).TrimStart();
                MessageBox.Show($"{rowCount} detaili laetud kalkulatsiooni {groups.Count} partiina (masin, materjal ja paksus taastatud). Kõik partiid nestitakse.\n{problems}".TrimEnd(),
                    "Laetud", MessageBoxButton.OK, problems.Length > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }
            finally { batchOwner.NestAllAfterQuoteRestore(); }   // taastab ka automaatse nestingu
            return;
        }

        SharedState.CalcRows.Clear();
        foreach (var row in _selected.Rows)
            SharedState.CalcRows.Add(CalcRowFromQuote(row));

        // P2-3: Taasta masin ja materjal pakkumisest.
        // Pakkumisel on salvestatud MachineId ja MaterialKey — sünkroniseeri SharedState.
        if (!string.IsNullOrWhiteSpace(_selected.MachineId))
            SharedState.SelectedMachineId = _selected.MachineId;
        SharedState.SelectedClientName = _selected.ClientName ?? string.Empty;   // 2.7.33: muidu läheks uus pakkumine eelmise töö kliendile
        if (_selected.Rows[0].Part != null)
        {
            SharedState.SelectedCutGas = _selected.Rows[0].CutGas ?? string.Empty;
            SharedState.SelectedWorkPlanName = SharedState.WorkPlans.FirstOrDefault(p => string.Equals(p.Name, _selected.Rows[0].WorkPlanName, StringComparison.OrdinalIgnoreCase))?.Name ?? string.Empty;
        }

        // Tuvasta materjal esimesest reast: rühm, kuvanimi, seisund, kile ja täpne laokirje koos.
        var firstMaterialKey = _selected.Rows.FirstOrDefault()?.MaterialKey;
        var mat = string.IsNullOrWhiteSpace(firstMaterialKey) ? null : SharedState.Materials.FirstOrDefault(m => m.Key == firstMaterialKey);
        if (mat != null)
        {
            SharedState.ChooseMaterial(mat);
            SharedState.SelectedThicknessMm = mat.ThicknessMm > 0 ? mat.ThicknessMm : null;
        }

        // Teavita CalcPage-t et see sünkroniseeriks UI (masin, materjal)
        if (Application.Current.MainWindow is MainWindow mw)
            mw.NavigateToCalcAndSync();

        string missing = MissingPartsNote(_selected);
        MessageBox.Show(
            $"{_selected.Rows.Count} detaili laetud kalkulatsiooni. " + (mat != null ? "Masin ja materjal taastatud."
                : "Pakkumise materjali ei ole enam materjalide tabelis: vali materjal ise.") + missing,
            "Laetud", MessageBoxButton.OK, mat != null && missing.Length == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }
}
