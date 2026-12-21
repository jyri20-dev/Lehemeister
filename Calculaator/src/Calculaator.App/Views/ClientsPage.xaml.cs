using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Win32;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Kliendinimekiri (clients.json) — lisamine, kustutamine, CSV import/eksport. Sama nimekiri, mida
/// vasaku menüüriba "Klient" kiirvalik (MainWindow.CbClientNav) kasutab; muudatused kirjutatakse
/// kohe SharedState.Clients-i ja kettale, nii et kiirvalik näitab neid koheselt.
/// </summary>
public partial class ClientsPage : Page
{
    private readonly SettingsRepository _repo;
    private List<ClientConfig> _all = new();

    public ClientsPage(SettingsRepository repo)
    {
        InitializeComponent();
        _repo = repo;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_repo.UsesSharedServer)
        {
            try
            {
                SharedState.Clients = (await _repo.LoadClientsAsync()).ToList();
                SharedState.RaiseSelectedClientChanged();
            }
            catch (Exception ex) { SetStatus($"Klientide värskendamine ebaõnnestus: {ex.Message}", error: true); }
        }
        _all = SharedState.Clients.OrderBy(c => c.Name).ToList();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string search = TxtSearch.Text.Trim();
        var result = string.IsNullOrEmpty(search)
            ? _all
            : _all.Where(c => c.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        ClientsGrid.ItemsSource = result;
        TxtCount.Text = $"{result.Count} / {_all.Count} klienti";
    }

    private void TxtSearch_TextChanged(object s, TextChangedEventArgs e) => ApplyFilter();

    private async void BtnAdd_Click(object s, RoutedEventArgs e) => await AddAsync(TxtNewClient.Text);

    private void ClientsGrid_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (ClientsGrid?.SelectedItem is ClientConfig client)
            TxtNewClient.Text = client.Name;
    }

    private async void BtnSaveClient_Click(object s, RoutedEventArgs e)
    {
        if (ClientsGrid.SelectedItem is not ClientConfig client)
        {
            SetStatus("Vali muudetav klient nimekirjast.", true);
            return;
        }
        string name = TxtNewClient.Text.Trim();
        if (name.Length == 0 || _all.Any(c => c.Id != client.Id && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus("Sisesta uus kordumatu kliendi nimi.", true);
            return;
        }
        var oldName = client.Name;
        client.Name = name;
        if (string.Equals(SharedState.SelectedClientName, oldName, StringComparison.OrdinalIgnoreCase))
            SharedState.SelectedClientName = name;
        _all = _all.OrderBy(c => c.Name).ToList();
        ApplyFilter();
        await SaveAsync($"✓ Salvestatud: {name}");
    }

    private async void TxtNewClient_KeyDown(object s, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) await AddAsync(TxtNewClient.Text);
    }

    private async Task AddAsync(string rawName)
    {
        string name = rawName.Trim();
        if (name.Length == 0) return;
        if (_all.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            SetStatus("See klient on juba nimekirjas.", error: true);
            TxtNewClient.Clear();
            return;
        }

        _all.Add(new ClientConfig { Name = name });
        _all = _all.OrderBy(c => c.Name).ToList();
        ApplyFilter();
        TxtNewClient.Clear();
        await SaveAsync($"✓ Lisatud: {name}");
    }

    private async void BtnDeleteSelected_Click(object s, RoutedEventArgs e)
    {
        var selected = ClientsGrid.SelectedItems.OfType<ClientConfig>().ToList();
        if (selected.Count == 0)
        {
            SetStatus("Vali enne kustutamist vähemalt üks rida.", error: true);
            return;
        }
        var names = string.Join("\n", selected.Take(15).Select(c => $"• {c.Name}"))
            + (selected.Count > 15 ? $"\n… ja veel {selected.Count - 15}" : "");
        var confirm = MessageBox.Show(
            $"Kustutada {selected.Count} klient(i)?\nSeda ei saa tagasi võtta.\n\n{names}",
            "Kinnita kustutamine", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        var ids = selected.Select(c => c.Id).ToHashSet();
        _all = _all.Where(c => !ids.Contains(c.Id)).ToList();
        if (selected.Any(c => string.Equals(c.Name, SharedState.SelectedClientName, StringComparison.OrdinalIgnoreCase)))
            SharedState.SelectedClientName = string.Empty;
        ApplyFilter();
        await SaveAsync($"✓ Kustutatud {selected.Count} klienti");
    }

    private async void BtnExportCsv_Click(object s, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Ekspordi kliendid CSV",
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"kliendid_{DateTime.Now:yyyyMMdd}.csv"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var lines = new StringBuilder();
            lines.AppendLine("Nimi");
            foreach (var c in _all.OrderBy(c => c.Name))
                lines.AppendLine(CsvField(c.Name));
            await File.WriteAllTextAsync(dlg.FileName, lines.ToString(), Encoding.UTF8);
            AppLogger.Log("Kliendid", $"CSV eksporditud: {dlg.FileName}");
            SetStatus($"✓ Eksporditud {_all.Count} klienti");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Eksport ebaõnnestus:\n{ex.Message}", "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnImportCsv_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Impordi kliendid CSV-st",
            Filter = "CSV (*.csv)|*.csv|Kõik failid|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var lines = await File.ReadAllLinesAsync(dlg.FileName, Encoding.UTF8);
            int added = 0, skipped = 0;
            foreach (var raw in lines)
            {
                string name = ParseCsvFirstField(raw).Trim();
                if (name.Length == 0) continue;
                if (string.Equals(name, "Nimi", StringComparison.OrdinalIgnoreCase)) continue; // päisrida
                if (_all.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) { skipped++; continue; }
                _all.Add(new ClientConfig { Name = name });
                added++;
            }
            _all = _all.OrderBy(c => c.Name).ToList();
            ApplyFilter();
            await SaveAsync($"✓ Imporditud {added} uut klienti" + (skipped > 0 ? $" ({skipped} oli juba nimekirjas)" : ""));
            AppLogger.Log("Kliendid", $"CSV imporditud: {dlg.FileName} ({added} uut, {skipped} juba olemas)");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Import ebaõnnestus:\n{ex.Message}", "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task SaveAsync(string statusMessage)
    {
        SharedState.Clients = _all;
        SharedState.RaiseSelectedClientChanged();
        try
        {
            await _repo.SaveClientsAsync(_all);
            SetStatus(statusMessage);
        }
        catch (Exception ex)
        {
            try
            {
                _all = (await _repo.LoadClientsAsync()).OrderBy(c => c.Name).ToList();
                SharedState.Clients = _all;
                ApplyFilter();
                SharedState.RaiseSelectedClientChanged();
            }
            catch { /* ühenduse puudumisel jääb veateade nähtavale */ }
            SetStatus($"Salvestamine ebaõnnestus: {ex.Message}", error: true);
        }
    }

    private void SetStatus(string text, bool error = false)
    {
        TxtStatus.Text = text;
        StatusBrush.Apply(TxtStatus, error ? StatusKind.Error : StatusKind.Ok);   // 27.10 disain: värv teemast
    }

    /// <summary>Lihtne CSV-välja kirjutamine: jutumärgistatakse, kui sisaldab semikoolonit/koma/jutumärki/reavahetust.</summary>
    private static string CsvField(string value)
    {
        if (value.IndexOfAny(new[] { ';', ',', '"', '\n', '\r' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>Loeb esimese välja realt (semikoolon või koma eraldajana), eemaldab ümbritsevad jutumärgid.</summary>
    private static string ParseCsvFirstField(string line)
    {
        if (line.Length == 0) return "";
        if (line[0] == '"')
        {
            int end = line.IndexOf('"', 1);
            if (end > 0) return line.Substring(1, end - 1).Replace("\"\"", "\"");
        }
        int sep = line.IndexOfAny(new[] { ';', ',' });
        return sep >= 0 ? line[..sep] : line;
    }
}
