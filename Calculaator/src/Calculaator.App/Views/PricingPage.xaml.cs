using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Hinnastamine: üks koht, kus materjalide €/kg ja €/m² ning üldine hinnakujundus (marginaal, üldkulud,
/// miinimumhind, jäägi kulutegur) on koos. Materjalide hinnad muudetakse tabelis ja salvestatakse
/// nupuga (kirjutab ainult hinnaväljad materials.json-i); üldine hinnakujundus salvestub jooksvalt,
/// nagu Üldseaded lehel.
/// </summary>
public partial class PricingPage : Page
{
    private readonly ISettingsRepository _repo;
    private List<MaterialConfig> _all = new();
    private AppSettings? _settings;
    private bool _loading;
    private System.Windows.Threading.DispatcherTimer? _saveTimer;

    public PricingPage(ISettingsRepository repo)
    {
        InitializeComponent();
        _repo = repo;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            _all = (await _repo.LoadMaterialsAsync()).ToList();
            var groups = new[] { "— kõik rühmad —" }
                .Concat(_all.Select(m => m.GroupLabel).Distinct().OrderBy(g => g))
                .ToList();
            CbGroup.ItemsSource = groups;
            CbGroup.SelectedIndex = 0;
            ApplyFilter();

            _settings = await _repo.LoadSettingsAsync();
            TxtMarginPct.Text = _settings.MarginPct.ToString("0.##");
            TxtOverheadPct.Text = _settings.OverheadPct.ToString("0.##");
            TxtMinPrice.Text = _settings.MinPartPrice.ToString("0.##");
            TxtRemnantFactor.Text = _settings.RemnantCostFactor.ToString("0.####");

            _saveTimer = new System.Windows.Threading.DispatcherTimer
                { Interval = TimeSpan.FromSeconds(1.5) };
            _saveTimer.Tick += async (_, _) => { _saveTimer.Stop(); await SaveGlobalSettingsAsync(); };
        }
        finally { _loading = false; }
    }

    private void ApplyFilter()
    {
        var query = _all.AsEnumerable();

        string search = TxtSearch.Text.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(search))
            query = query.Where(m =>
                (m.Name?.ToLowerInvariant().Contains(search) ?? false) ||
                (m.Mark?.ToLowerInvariant().Contains(search) ?? false) ||
                (m.GroupLabel?.ToLowerInvariant().Contains(search) ?? false));

        string grp = CbGroup.SelectedItem as string ?? "";
        if (!grp.StartsWith("—"))
            query = query.Where(m => m.GroupLabel == grp);

        var result = query.OrderBy(m => m.GroupLabel).ThenBy(m => m.Mark).ThenBy(m => m.ThicknessMm).ToList();
        MaterialsGrid.ItemsSource = result;
        TxtCount.Text = $"{result.Count} / {_all.Count} materjali";
    }

    private void TxtSearch_TextChanged(object s, TextChangedEventArgs e) => ApplyFilter();
    private void CbGroup_SelectionChanged(object s, SelectionChangedEventArgs e) => ApplyFilter();

    private async void BtnRefresh_Click(object s, RoutedEventArgs e) => await LoadAsync();

    private void MaterialsGrid_CellEditEnding(object? s, DataGridCellEditEndingEventArgs e)
    {
        // Muudatus on juba objektis (DataGrid kirjutab selle tabelisse); teavitame kasutajat, et
        // muudatused on veel salvestamata, kuni ta vajutab "Salvesta hinnad".
        TxtSaveStatus.Text = "salvestamata muudatusi…";
        StatusBrush.Apply(TxtSaveStatus, StatusKind.Warn);
    }

    private async void BtnSavePrices_Click(object s, RoutedEventArgs e)
    {
        try
        {
            await _repo.SaveMaterialPricesAsync(_all);
            // SharedState.Materials'i värskendus, et kalkulatsiooni leht kasutaks kohe uusi hindu.
            SharedState.Materials = (await _repo.LoadMaterialsAsync()).ToList();
            TxtSaveStatus.Text = $"✓  Hinnad salvestatud {DateTime.Now:HH:mm:ss}";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Ok);
        }
        catch (Exception ex)
        {
            TxtSaveStatus.Text = $"Viga: {ex.Message}";
            StatusBrush.Apply(TxtSaveStatus, StatusKind.Error);
        }
    }

    private void OnSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading || _settings == null) return;
        _saveTimer?.Stop();
        _saveTimer?.Start();
        TxtGlobalSaveStatus.Text = "salvestamata…";
        StatusBrush.Apply(TxtGlobalSaveStatus, StatusKind.Warn);
    }

    private async Task SaveGlobalSettingsAsync()
    {
        if (_settings == null) return;

        const string pct = "Protsent peab olema arv ≥ 0 (nt 12,5).";
        bool ok = InputFeedback.Number(TxtMarginPct, out double m, pct, v => v >= 0, "%")
                & InputFeedback.Number(TxtOverheadPct, out double o, pct, v => v >= 0, "%")
                & InputFeedback.Number(TxtMinPrice, out double p, "Miinimumhind peab olema arv ≥ 0 € (nt 5,50).", v => v >= 0, "€")
                & InputFeedback.Number(TxtRemnantFactor, out double rf, "Kulutegur peab olema arv ≥ 0 (nt 0,01).", v => v >= 0);
        if (!ok)
        {
            TxtGlobalSaveStatus.Text = "Paranda punasega märgitud väljad – ei salvestatud";
            StatusBrush.Apply(TxtGlobalSaveStatus, StatusKind.Error);
            return;
        }

        try
        {
            _settings.MarginPct = m;
            _settings.OverheadPct = o;
            _settings.MinPartPrice = p;
            _settings.RemnantCostFactor = rf;

            await _repo.SaveSettingsAsync(_settings);
            SharedState.Settings = _settings;

            TxtGlobalSaveStatus.Text = $"✓  Salvestatud {DateTime.Now:HH:mm:ss}";
            StatusBrush.Apply(TxtGlobalSaveStatus, StatusKind.Ok);
        }
        catch (Exception ex)
        {
            TxtGlobalSaveStatus.Text = $"Viga: {ex.Message}";
            StatusBrush.Apply(TxtGlobalSaveStatus, StatusKind.Error);
        }
    }
}
