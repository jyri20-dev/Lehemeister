using FinestSteelCalculator.App.Wpf.Views.Settings;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// TruTops LTT lõikeparameetrite leht: import (.rpt / xlsx / csv), eksport (xlsx / csv / .rpt), filtreeritav
/// ainult-loetav tabel ja valitud rea kõik veerud. Import asendab kogu tabeli (kinnitusega), salvestab
/// ConfigData/cutting_parameters.json ja teatab <see cref="TableChanged"/> (kalkulatsioon arvutatakse ümber).
/// Hinnad siia ei kuulu — need on Monitori asi.
/// </summary>
public partial class LttPage : Page
{
    private readonly ISettingsRepository _repo;
    private CuttingParameterTable? _table;
    private List<LttGridRow> _all = new();
    private bool _loadingFilters;

    /// <summary>Tabel imporditi (või eemaldati); MainWindow arvutab kalkulatsiooni read ümber.</summary>
    public event Action? TableChanged;

    public LttPage(ISettingsRepository repo)
    {
        InitializeComponent();
        _repo = repo;
        BtnRefreshServer.Visibility = repo is SettingsRepository settings && settings.UsesSharedServer
            ? Visibility.Visible : Visibility.Collapsed;
        if (BtnRefreshServer.Visibility == Visibility.Visible)
            BtnImportRpt.IsEnabled = BtnImportXlsx.IsEnabled = BtnImportCsv.IsEnabled = BtnImportLst.IsEnabled = false;
        Loaded += (_, _) => ShowTable(SharedState.CuttingParameters);
    }

    /// <summary>Imporditud rpt/xlsx/csv tabel (ilma LST-tabelita) saab eelmise tabeli kohaliku LST-tabeli (<see cref="CuttingParameterTable.Lst"/>,
    /// ltt_lst.json): muidu kaoks see kuni taaskäivituseni ja LST-allikaga masin (Laser 1) oleks „LTT kontrollimata”.</summary>
    internal static CuttingParameterTable WithLst(CuttingParameterTable imported, CuttingParameterTable? previous)
    {
        if (imported.Lst == null && previous?.Lst != null) imported.Lst = previous.Lst;
        return imported;
    }

    private async void BtnRefreshServer_Click(object sender, RoutedEventArgs e)
    {
        if (_repo is not SettingsRepository settings) return;
        try
        {
            bool synced = await settings.SyncCuttingParametersAsync();
            if (settings.LastCuttingParametersSyncMessage.Length > 0) AppLogger.Log("LTT", settings.LastCuttingParametersSyncMessage);
            var table = await settings.LoadCuttingParametersAsync();
            SharedState.CuttingParameters = table;
            ShowTable(table);
            TableChanged?.Invoke();
            if (!synced)
                MessageBox.Show("Serveris pole veel lõikeparameetreid. Laadi fail serverisse haldusskriptiga.",
                    "Lõikeparameetrid", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Serverist värskendamine ebaõnnestus:\n{ex.Message}",
                "Lõikeparameetrid", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ── Näitamine ────────────────────────────────────────────────────────────

    private static string SourceName(string source) => source switch
    {
        "ltt" => "Masina lõikeparameetrite tabel",
        "calibration" => "Lõiketööde kalibreering",
        "nearest_layer" => "Kalibreeringu lähim paksus",
        "bysoft_par" => "BySofti parameetrimudel",
        "rules" => "Tehnoloogiareeglid / baaskiirused",
        _ => string.IsNullOrEmpty(source) ? "Allikas määramata" : source
    };

    private void ShowTable(CuttingParameterTable? table)
    {
        var used = SharedState.CalcRows.Where(r => r.LastResult != null)
            .GroupBy(r => r.LastResult!.CutTimeSourceKind)
            .Select(g => $"{SourceName(g.Key)}: {g.Count()} detailirida").ToList();
        var machines = SharedState.Machines.Select(m => $"{m.Name}: " +
            string.Join(" → ", CutTimeSources.Order(SharedState.Settings, m).Select(SourceName)));
        TxtActualSources.Text = (used.Count > 0
            ? "Praeguse kalkulatsiooni kasutatud allikad: " + string.Join("; ", used)
            : "Praeguses kalkulatsioonis pole veel arvutatud detailiridu.")
            + "\n\nMasinate seadistatud allikate järjekord:\n" + string.Join("\n", machines)
            + $"\n\nSaadaval: {SharedState.Technologies.Count} tehnoloogiareeglit; "
            + (SharedState.CutTimeCalibration != null ? "kalibreering olemas; " : "kalibreering puudub; ")
            + (table != null ? $"imporditud tabelis {table.RowCount} rida." : "imporditud lõikeparameetrite tabel puudub.");
        _table = table;
        _all = table == null ? new() : table.Rows.Select(r => new LttGridRow(r)).ToList();
        bool has = table != null;
        BtnExportXlsx.IsEnabled = BtnExportCsv.IsEnabled = BtnExportRpt.IsEnabled = has;
        TxtProvenance.Text = table == null
            ? "Sellesse tabelisse pole veel lõikeparameetreid imporditud. Tegelikud ajaallikad on toodud ülal."
            : $"{table.SourceFile} · {table.RowCount} rida · imporditud {table.ImportedAt} · sõrmejälg {table.Fingerprint}"
              + $" · {table.Rows.Select(r => r.Group).Distinct().Count()} gruppi";
        // 2.7.16: kohalik LST-tabel (ltt_lst.json) rpt-tabeli kõrval – ridade arv ja kuupäevad.
        TxtLstInfo.Text = CutTimeImports.LstInfo(table?.Lst);
        FillFilters();
        ApplyFilter();
    }

    // ── LST import (Seaded → Lõikeaeg ja inimfaktor kasutab sama voogu masina kaupa) ─────────────────────

    private CancellationTokenSource? _lstCts;

    /// <summary>„Impordi LTT LST-failidest…”: kõigi masinate LST-kaustad (settings.json lst_import_folders), taustalõimes ainult
    /// lugemine, katkestatav; kokkuvõte → kinnitus → ltt_lst.json → konfiguratsioon laetakse uuesti. Serverirežiimis keelatud.</summary>
    private async void BtnImportLst_Click(object s, RoutedEventArgs e)
    {
        if (CutTimeImports.ServerMode(_repo))
        {
            MessageBox.Show("Serverirežiimis tulevad LTT tabelid serverist – kohalikku LST-importi ei tehta.", "LST import",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var folders = (SharedState.Settings?.LstImportFolders ?? new Dictionary<string, string>()).Values
            .Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (folders.Count == 0)
        {
            MessageBox.Show("LST-kaust pole seatud (Seaded → Lõikeaeg ja inimfaktor → TRUMPF LTT → LST kaust).", "LST import",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _lstCts = new CancellationTokenSource();
        BtnImportLst.IsEnabled = false;
        BtnCancelLstImport.Visibility = Visibility.Visible;
        TxtLstImportStatus.Text = "Loen LST-faile (ainult lugemine): " + string.Join("; ", folders);
        try
        {
            var result = await CutTimeImports.ImportLstAsync(folders, null, SharedState.CuttingParameters?.ColumnNames, _lstCts.Token);
            if (result is not { } r)
            {
                TxtLstImportStatus.Text = "LST import katkestati – midagi ei salvestatud.";
                return;
            }
            TxtLstImportStatus.Text = string.Empty;
            if (r.Table.RowCount == 0)
            {
                MessageBox.Show("LST-failidest ei leitud ühtegi LTT tabelit.\n\n" + r.Report, "LST import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var answer = MessageBox.Show(CutTimeImports.LstSummary(r.Table, r.Report)
                    + "\n\nSalvestada kohalikku faili ConfigData\\ltt_lst.json? (Asendatakse ainult samade gruppide ja võimsuste read.)",
                "LST import", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            CutTimeImports.SaveLst(r.Table, App.ConfigDir);
            AppLogger.Log("LTT", $"ltt_lst.json imporditud LST-failidest ({string.Join("; ", folders)}): {r.Table.RowCount} tabelit, {r.Report.ProgramsRead} programmi");
            await ReloadAfterLstAsync();
        }
        catch (Exception ex)
        {
            AppLogger.LogException("LTT", ex, "LST import");
            MessageBox.Show($"LST import ebaõnnestus:\n{ex.Message}", "LST import", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnImportLst.IsEnabled = true;
            BtnCancelLstImport.Visibility = Visibility.Collapsed;
            _lstCts?.Dispose();
            _lstCts = null;
        }
    }

    private void BtnCancelLstImport_Click(object s, RoutedEventArgs e) => _lstCts?.Cancel();

    /// <summary>Pärast ltt_lst.json-i: konfiguratsioon uuesti (MainWindow.ReloadConfigAsync; SharedState.CuttingParameters koos
    /// LST-tabeliga), leht näitab uut seisu.</summary>
    private async Task ReloadAfterLstAsync()
    {
        if (Window.GetWindow(this) is MainWindow main) await main.ReloadConfigAsync();
        else
        {
            SharedState.CuttingParameters = await _repo.LoadCuttingParametersAsync();
            TableChanged?.Invoke();
        }
        ShowTable(SharedState.CuttingParameters);
    }

    private void FillFilters()
    {
        _loadingFilters = true;
        try
        {
            void Fill(ComboBox cb, IEnumerable<string> values)
            {
                var keep = cb.SelectedItem as string;
                var items = new List<string> { "— kõik —" };
                items.AddRange(values);
                cb.ItemsSource = items;
                cb.SelectedItem = keep != null && items.Contains(keep) ? keep : items[0];
            }
            Fill(CbGroup, _all.Select(r => r.Group).Distinct().OrderBy(g => g, new NaturalComparer()));
            Fill(CbPower, _all.Select(r => r.PowerW).Distinct().OrderBy(p => p).Select(p => p.ToString(CultureInfo.InvariantCulture)));
            Fill(CbMaterial, _all.Select(r => r.Material).Distinct().OrderBy(m => m, StringComparer.Ordinal));
            Fill(CbGas, _all.Select(r => r.Gas).Where(g => g.Length > 0).Distinct().OrderBy(g => g, StringComparer.Ordinal));
        }
        finally { _loadingFilters = false; }
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingFilters || !IsInitialized) return;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (RowsGrid == null) return;
        IEnumerable<LttGridRow> rows = _all;
        string? Sel(ComboBox cb) => cb.SelectedItem is string s && !s.StartsWith('—') ? s : null;
        if (Sel(CbGroup) is { } g) rows = rows.Where(r => r.Group == g);
        if (Sel(CbPower) is { } p) rows = rows.Where(r => r.PowerW.ToString(CultureInfo.InvariantCulture) == p);
        if (Sel(CbMaterial) is { } m) rows = rows.Where(r => r.Material == m);
        if (Sel(CbGas) is { } gas) rows = rows.Where(r => r.Gas == gas);
        if (NumberInput.TryParse(TxtThickness.Text, out double t, "mm") && t > 0)
            rows = rows.Where(r => Math.Abs(r.Row.ThicknessMm - t) <= LttCutTimeModel.ThicknessTol);
        if (ChkSheetOnly.IsChecked == true) rows = rows.Where(r => !r.Row.IsTube);
        if (ChkMetricOnly.IsChecked == true) rows = rows.Where(r => !r.Row.IsInchTable);
        var list = rows.ToList();
        RowsGrid.ItemsSource = list;
        TxtFilterCount.Text = _all.Count == 0 ? "" : $"{list.Count} / {_all.Count} rida";
    }

    private void RowsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RowsGrid.SelectedItem is not LttGridRow row || _table == null)
        {
            DetailList.ItemsSource = null;
            TxtDetailTitle.Text = "Vali rida tabelist";
            return;
        }
        TxtDetailTitle.Text = $"Rida {row.Id}: {row.Row.Name}";
        var names = _table.ColumnNames;
        DetailList.ItemsSource = Enumerable.Range(0, names.Length)
            .Select(i => new LttDetailItem(names[i], i < row.Row.Raw.Length ? row.Row.Raw[i] : string.Empty)).ToList();
    }

    // ── Import ───────────────────────────────────────────────────────────────

    private async void BtnImportRpt_Click(object s, RoutedEventArgs e)
        => await ImportAsync("TruTops LTT eksport (*.rpt;*.txt)|*.rpt;*.txt|Kõik failid (*.*)|*.*", CuttingParameterFile.ParseFile);
    private async void BtnImportXlsx_Click(object s, RoutedEventArgs e)
        => await ImportAsync("Excel (*.xlsx)|*.xlsx", CuttingParameterFile.ReadXlsx);
    private async void BtnImportCsv_Click(object s, RoutedEventArgs e)
        => await ImportAsync("CSV (*.csv)|*.csv", CuttingParameterFile.ReadCsv);

    private async Task ImportAsync(string filter, Func<string, CuttingParameterTable> read)
    {
        var dlg = new OpenFileDialog { Title = "Impordi lõikeparameetrid", Filter = filter };
        if (dlg.ShowDialog() != true) return;
        CuttingParameterTable table;
        try
        {
            Mouse_Wait(true);
            table = await Task.Run(() => read(dlg.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Faili lugemine ebaõnnestus:\n{ex.Message}", "Lõikeparameetrid", MessageBoxButton.OK, MessageBoxImage.Error);
            AppLogger.LogException("LTT", ex, $"Import ebaõnnestus: {dlg.FileName}");
            return;
        }
        finally { Mouse_Wait(false); }

        if (table.RowCount == 0)
        {
            MessageBox.Show("Failis ei ole ühtegi andmerida.", "Lõikeparameetrid", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var missing = LttGridRow.RequiredColumns.Where(c => table.ColumnIndex(c) < 0).ToList();
        if (missing.Count > 0)
        {
            MessageBox.Show("Failis puuduvad lõikeaja jaoks vajalikud veerud: " + string.Join(", ", missing)
                + "\n\nImport katkestati.", "Lõikeparameetrid", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        int old = _table?.RowCount ?? 0;
        var answer = MessageBox.Show(
            $"Asenda praegune tabel ({old} rida) failiga {Path.GetFileName(dlg.FileName)} ({table.RowCount} rida, "
            + $"{table.Rows.Select(r => r.Group).Distinct().Count()} gruppi, sõrmejälg {table.Fingerprint})?\n\n"
            + "Kõik kalkulatsiooni read arvutatakse ümber.",
            "Lõikeparameetrite import", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            await _repo.SaveCuttingParametersAsync(table);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Tabeli salvestamine ebaõnnestus:\n{ex.Message}", "Lõikeparameetrid", MessageBoxButton.OK, MessageBoxImage.Error);
            AppLogger.LogException("LTT", ex, "cutting_parameters.json salvestamine");
            return;
        }
        // Kohalik LST-tabel (ltt_lst.json) jääb rpt-tabeli kõrvale alles (muidu Laser 1 „LTT kontrollimata” kuni taaskäivituseni).
        table = WithLst(table, SharedState.CuttingParameters ?? _table);
        SharedState.CuttingParameters = table;
        ShowTable(table);
        AppLogger.Log("LTT", $"Lõikeparameetrid imporditud: {dlg.FileName}, {table.RowCount} rida, sõrmejälg {table.Fingerprint}");
        TableChanged?.Invoke();
    }

    // ── Eksport ──────────────────────────────────────────────────────────────

    private async void BtnExportXlsx_Click(object s, RoutedEventArgs e) => await ExportAsync("Excel (*.xlsx)|*.xlsx", ".xlsx", CuttingParameterFile.WriteXlsx);
    private async void BtnExportCsv_Click(object s, RoutedEventArgs e) => await ExportAsync("CSV (*.csv)|*.csv", ".csv", CuttingParameterFile.WriteCsv);
    private async void BtnExportRpt_Click(object s, RoutedEventArgs e) => await ExportAsync("TruTops LTT (*.rpt)|*.rpt", ".rpt", CuttingParameterFile.WriteRpt);

    /// <summary>Kirjutamine taustalõimes nagu import (22 000 rea xlsx võtab ~13 s); ootekursor ja teated UI-lõimes.</summary>
    private async Task ExportAsync(string filter, string ext, Action<CuttingParameterTable, string> write)
    {
        if (_table == null) return;
        var table = _table;
        var dlg = new SaveFileDialog
        {
            Title = "Ekspordi lõikeparameetrid",
            Filter = filter,
            DefaultExt = ext,
            FileName = Path.GetFileNameWithoutExtension(table.SourceFile.Length > 0 ? table.SourceFile : "loikeparameetrid") + ext,
        };
        if (dlg.ShowDialog() != true) return;
        string path = dlg.FileName;
        try
        {
            Mouse_Wait(true);
            await Task.Run(() => write(table, path));
            AppLogger.Log("LTT", $"Lõikeparameetrid eksporditud: {path}");
            MessageBox.Show($"Eksporditud: {path}", "Lõikeparameetrid", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Eksport ebaõnnestus:\n{ex.Message}", "Lõikeparameetrid", MessageBoxButton.OK, MessageBoxImage.Error);
            AppLogger.LogException("LTT", ex, $"Eksport ebaõnnestus: {path}");
        }
        finally { Mouse_Wait(false); }
    }

    private static void Mouse_Wait(bool wait)
        => System.Windows.Input.Mouse.OverrideCursor = wait ? System.Windows.Input.Cursors.Wait : null;

    /// <summary>TC3, TC4, TC8, TC11 … järjekord numbri järgi.</summary>
    private sealed class NaturalComparer : IComparer<string>
    {
        public int Compare(string? a, string? b)
        {
            int na = Num(a), nb = Num(b);
            return na != nb ? na.CompareTo(nb) : string.CompareOrdinal(a, b);
            static int Num(string? s) => int.TryParse(new string((s ?? "").Where(char.IsDigit).ToArray()), out var n) ? n : int.MaxValue;
        }
    }
}

/// <summary>Tabeli rida näitamiseks (tekstid nagu failis, komakohaga).</summary>
public sealed class LttGridRow
{
    /// <summary>Sama loend Core'is, et serverist sünkroonimine (SettingsRepository) nõuaks samu veerge kui import.</summary>
    public static readonly string[] RequiredColumns = CuttingParameterTable.RequiredColumns;

    public LttGridRow(CuttingParameterRow row) => Row = row;
    public CuttingParameterRow Row { get; }
    public int Id => Row.Id;
    public string Group => Row.Group;
    public int PowerW => Row.PowerW;
    public string Material => Row.Material;
    public string Thickness => LttValue.Format(Row.ThicknessMm);
    public string Gas => Row.Gas;
    public string Lens => Row.LensInch is { } l ? LttValue.Format(l) + "″" : "";
    public string Nozzle => Row.Nozzle;
    public string FeedGK => F(Row.FeedGK);
    public string FeedMK => F(Row.FeedMK);
    public string FeedKK => F(Row.FeedKK);
    public string Kerf => F(Row.KerfGK);
    public string PiercePcs => F(Row.PiercePcsMs);
    public string PiercePcsRed => F(Row.PiercePcsRedMs);
    public string PierceNorm => F(Row.PierceNormMs);
    public string Accel => Row.AccelMs2 is { } a ? LttValue.Format(a) + (Row.AccelRedMs2 is { } r ? "/" + LttValue.Format(r) : "") : "";
    public string Variant => Row.LttVariant.ToString(CultureInfo.InvariantCulture);
    public string Standard => Row.MaterialStandard.ToString(CultureInfo.InvariantCulture) + (Row.IsInchTable ? " (toll)" : "");
    public string Tube => Row.IsTube ? "toru" : "";
    public string Name => Row.Name;

    private static string F(double? v) => v is { } x ? LttValue.Format(x) : "–";
}

public sealed record LttDetailItem(string Name, string Value);
