using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

public partial class MaterialsPage : Page
{
    private readonly ISettingsRepository _repo;
    private List<MaterialConfig> _all = new();

    public MaterialsPage(ISettingsRepository repo)
    {
        InitializeComponent();
        _repo = repo;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _all = (await _repo.LoadMaterialsAsync()).ToList();

        var groups = new[] { "— kõik rühmad —" }
            .Concat(_all.Select(m => m.GroupLabel).Distinct().OrderBy(g => g))
            .ToList();
        CbGroup.ItemsSource = groups;
        CbGroup.SelectedIndex = 0;

        var thicknesses = new[] { "— kõik paksused —" }
            .Concat(_all.Select(m => m.ThicknessMm).OrderBy(t => t)
                .Select(t => t.ToString("0.##"))
                .Distinct())
            .ToList();
        CbThickness.ItemsSource = thicknesses;
        CbThickness.SelectedIndex = 0;

        ApplyFilter();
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

        string thick = CbThickness.SelectedItem as string ?? "";
        if (!thick.StartsWith("—"))
            query = query.Where(m => m.ThicknessMm.ToString("0.##") == thick);

        var result = query.OrderBy(m => m.GroupLabel).ThenBy(m => m.Mark)
                         .ThenBy(m => m.ThicknessMm).ToList();
        MaterialsGrid.ItemsSource = result;

        TxtCount.Text = $"{result.Count} / {_all.Count} materjali";
        TxtShowing.Text = result.Count == _all.Count
            ? $"{_all.Count} materjali"
            : $"{result.Count} leitud";
    }

    private void TxtSearch_TextChanged(object s, TextChangedEventArgs e) => ApplyFilter();
    private void CbGroup_SelectionChanged(object s, SelectionChangedEventArgs e) => ApplyFilter();
    private void CbThickness_SelectionChanged(object s, SelectionChangedEventArgs e) => ApplyFilter();

    private void BtnClear_Click(object s, RoutedEventArgs e)
    {
        TxtSearch.Text = "";
        CbGroup.SelectedIndex = 0;
        CbThickness.SelectedIndex = 0;
        ApplyFilter();
    }

    private void BtnOpenJson_Click(object s, RoutedEventArgs e)
    {
        try
        {
            string path = Path.Combine(App.ConfigDir, "materials.json");
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            else
                MessageBox.Show($"Faili ei leitud:\n{path}", "Viga",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnExportCsv_Click(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title    = "Ekspordi materjalid CSV",
            Filter   = "CSV (*.csv)|*.csv",
            FileName = $"materials_{DateTime.Now:yyyyMMdd}.csv"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var lines = new System.Text.StringBuilder();
            lines.AppendLine("Rühm;Mark;Nimi;Paksus mm;g/cm3;EUR/kg;EUR/m2;Kiiruse faktor");
            foreach (var m in _all.OrderBy(x => x.GroupLabel).ThenBy(x => x.Mark).ThenBy(x => x.ThicknessMm))
                lines.AppendLine($"{m.GroupLabel};{m.Mark};{m.Name};{m.ThicknessMm};{m.Density};{m.PricePerKg:0.000};{m.PricePerM2:0.000};{m.SpeedFactor:0.###}");
            await File.WriteAllTextAsync(dlg.FileName, lines.ToString(), System.Text.Encoding.UTF8);
            AppLogger.Log("Materjalid", $"CSV eksporditud: {dlg.FileName}");
            MessageBox.Show($"Eksporditud {_all.Count} materjali.\n{dlg.FileName}",
                "Valmis", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Eksport ebaõnnestus:\n{ex.Message}", "Viga",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void MaterialsGrid_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        // Update TxtShowing with selection info
        if (MaterialsGrid.SelectedItem is MaterialConfig m)
        {
            TxtShowing.Text = $"{m.GroupLabel} · {m.Mark} · {m.ThicknessMm} mm";
        }
    }

    private async void BtnDeleteSelected_Click(object s, RoutedEventArgs e)
    {
        var selected = MaterialsGrid.SelectedItems.OfType<MaterialConfig>().ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("Vali enne kustutamist vähemalt üks rida tabelist (Ctrl/Shift+klõps mitme jaoks).",
                "Valik puudub", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var names = string.Join("\n", selected.Take(15).Select(m => $"• {m.GroupLabel} · {m.Mark} · {m.ThicknessMm} mm"))
            + (selected.Count > 15 ? $"\n… ja veel {selected.Count - 15}" : "");
        var confirm = MessageBox.Show(
            $"Kustutada {selected.Count} materjal(i) materials.json-ist?\nSeda ei saa tagasi võtta.\n\n{names}",
            "Kinnita kustutamine", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            await _repo.DeleteMaterialsAsync(selected.Select(m => m.Key).ToList());
            SharedState.Materials = (await _repo.LoadMaterialsAsync()).ToList();
            await LoadAsync();
            AppLogger.Log("Materjalid", $"Kustutatud {selected.Count} materjali.");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Kustutamine ebaõnnestus:\n{ex.Message}", "Viga",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
