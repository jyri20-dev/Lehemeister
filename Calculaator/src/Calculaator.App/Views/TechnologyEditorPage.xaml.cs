using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Win32;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Technology rules editor — lisab/muudab/kustutab JSON-põhiseid
/// TechnologyRule kirjeid ning salvestab need technologies.json-i.
/// </summary>
public partial class TechnologyEditorPage : Page
{
    private List<TechnologyRule> _rules = new();
    private TechnologyRule? _selected;
    private bool _suppressChangeEvents;
    private const string NumberFormat = "0.######";

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public TechnologyEditorPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private sealed record RuleChoice(string Id, string Label);
    private void RuleSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (TechGrid?.ItemsSource == null) return;
        var text = TxtRuleSearch.Text.Trim();
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(TechGrid.ItemsSource);
        view.Filter = item => item is TechnologyRule t && (text.Length == 0 ||
            string.Join(" ", t.MachineId, SharedState.Machines.FirstOrDefault(m => m.Id == t.MachineId)?.Name,
                t.MaterialGroup.Replace('_', ' '), t.MaterialMark, t.Gas, t.Notes).Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    // ── Laadimine ────────────────────────────────────────────────────────

    private async Task LoadAsync()
    {
        try
        {
            var path = Path.Combine(App.ConfigDir, "technologies.json");
            if (File.Exists(path))
            {
                await using var stream = File.OpenRead(path);
                _rules = await JsonSerializer.DeserializeAsync<List<TechnologyRule>>(
                    stream, _jsonOpts) ?? new();
            }
            else
            {
                _rules = new();
            }

            var machines = await new SettingsRepository(App.ConfigDir).LoadMachinesAsync();
            CbRuleMachine.ItemsSource = new[] { new RuleChoice("", "Kõik masinad") }.Concat(machines.Select(m => new RuleChoice(m.Id, m.Name)))
                .Concat(_rules.Where(t => t.MachineId.Length > 0 && machines.All(m => m.Id != t.MachineId)).Select(t => new RuleChoice(t.MachineId, t.MachineId))).DistinctBy(c => c.Id).ToList();
            var groups = new[] { "", "must_teras", "roostevaba", "alumiinium" }.Concat(_rules.Select(t => t.MaterialGroup)).Distinct();
            var labels = new TechnologyLabelConverter();
            CbRuleGroup.ItemsSource = groups.Select(g => new RuleChoice(g, (string)labels.Convert(g, typeof(string), "material", System.Globalization.CultureInfo.CurrentCulture))).ToList();
            TechGrid.ItemsSource = null;
            TechGrid.ItemsSource = _rules;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Technologies.json laadimisviga:\n{ex.Message}",
                "Viga", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ── Valik muutus ─────────────────────────────────────────────────────

    private void TechGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selected = TechGrid.SelectedItem as TechnologyRule;
        _suppressChangeEvents = true;
        try { FillDetailFields(_selected); }
        finally { _suppressChangeEvents = false; }
    }

    private void FillDetailFields(TechnologyRule? r)
    {
        TxtMachineId.Text = r?.MachineId ?? "";
        TxtMaterialGroup.Text = r?.MaterialGroup ?? "";
        TxtMaterialMark.Text = r?.MaterialMark ?? "";
        TxtGas.Text = r?.Gas ?? "";
        // Täpsus säilib: iga välja muutus kirjutab kõik väljad reeglisse tagasi, F2/F3 ümardaks neid vaikselt.
        TxtThkMin.Text = r?.ThicknessMinMm.ToString(NumberFormat) ?? "0";
        TxtThkMax.Text = r?.ThicknessMaxMm == double.MaxValue
                                    ? "" : r?.ThicknessMaxMm.ToString(NumberFormat) ?? "";
        TxtCutSpeed.Text = r?.CutSpeedMmMin?.ToString(NumberFormat) ?? "";
        TxtPierceTime.Text = r?.PierceTimeSec?.ToString(NumberFormat) ?? "";
        TxtKerf.Text = r?.KerfMm?.ToString(NumberFormat) ?? "";
        TxtLeadIn.Text = r?.LeadInMm?.ToString(NumberFormat) ?? "";
        TxtPriority.Text = r?.Priority.ToString() ?? "10";
        TxtNotes.Text = r?.Notes ?? "";
        foreach (var box in NumberFields)
            InputFeedback.Clear(box);
    }

    // ── Detail field muutus → sync tagasi objekti ─────────────────────

    private void DetailField_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressChangeEvents || _selected == null) return;

        _selected.MachineId = TxtMachineId.Text.Trim();
        _selected.MaterialGroup = TxtMaterialGroup.Text.Trim();
        _selected.MaterialMark = TxtMaterialMark.Text.Trim();
        _selected.Gas = TxtGas.Text.Trim();
        _selected.Notes = TxtNotes.Text.Trim();

        // Arvud loetakse Windowsi keelest sõltumata ("0,5" = "0.5"). Vigane väli jääb punaseks ja reegli
        // väärtus ei muutu; varem jäi kiirus/läbistus/kerf/lead-in vaikselt tühjaks (masina vaikeväärtus).
        if (InputFeedback.Number(TxtThkMin, out var thkMin, "Paksus min peab olema arv ≥ 0 mm (nt 1,5).", v => v >= 0, "mm"))
            _selected.ThicknessMinMm = thkMin;
        if (string.IsNullOrWhiteSpace(TxtThkMax.Text))
        {
            InputFeedback.Clear(TxtThkMax);
            _selected.ThicknessMaxMm = double.MaxValue;
        }
        else if (InputFeedback.Number(TxtThkMax, out var thkMax, "Paksus max peab olema arv ≥ 0 mm; tühi = piiranguta.", v => v >= 0, "mm"))
            _selected.ThicknessMaxMm = thkMax;

        if (TryReadOptional(TxtCutSpeed, "Lõikekiirus peab olema arv ≥ 0 mm/min (nt 2600); tühi = vaikeväärtus.", v => v >= 0, out var speed, "mm/min"))
            _selected.CutSpeedMmMin = speed;
        if (TryReadOptional(TxtPierceTime, "Läbistusaeg peab olema arv ≥ 0 s (nt 0,5); tühi = masina vaikeväärtus.", v => v >= 0, out var pierce, "s"))
            _selected.PierceTimeSec = pierce;
        if (TryReadOptional(TxtKerf, "Kerf peab olema arv ≥ 0 mm (nt 0,18); tühi = vaikeväärtus.", v => v >= 0, out var kerf, "mm"))
            _selected.KerfMm = kerf;
        if (TryReadOptional(TxtLeadIn, "Lead-in peab olema arv ≥ 0 mm (nt 2,5); tühi = vaikeväärtus.", v => v >= 0, out var leadIn, "mm"))
            _selected.LeadInMm = leadIn;

        if (InputFeedback.Integer(TxtPriority, out var prio, "Prioriteet peab olema täisarv (nt 10)."))
            _selected.Priority = prio;

        TechGrid.Items.Refresh();
    }

    // ── Nupud ────────────────────────────────────────────────────────────

    private void BtnAdd_Click(object sender, RoutedEventArgs e)
    {
        var rule = new TechnologyRule
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Enabled = true,
            Priority = 10,
            ThicknessMinMm = 0,
            ThicknessMaxMm = double.MaxValue,
            Notes = "Uus reegel"
        };
        _rules.Add(rule);
        TechGrid.ItemsSource = null;
        TechGrid.ItemsSource = _rules;
        TechGrid.SelectedItem = rule;
        TechGrid.ScrollIntoView(rule);
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        if (MessageBox.Show($"Kustuta reegel \"{_selected.Id}\"?",
            "Kinnita kustutamine", MessageBoxButton.YesNo,
            MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _rules.Remove(_selected);
        _selected = null;
        TechGrid.ItemsSource = null;
        TechGrid.ItemsSource = _rules;
        FillDetailFields(null);
    }

    private async void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (NumberFields.Any(InputFeedback.IsMarked))
        {
            MessageBox.Show("Punasega märgitud väljal on vigane arv ja seda pole reeglisse kirjutatud.\n" +
                            "Paranda väli (nt 0,5 või 0.5) või vali reegel uuesti.",
                "Vigane arv", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            var path = Path.Combine(App.ConfigDir, "technologies.json");
            var json = JsonSerializer.Serialize(_rules, _jsonOpts);
            await SharedConfiguration.SaveAsync(App.ConfigDir, "technologies.json", json);
            await File.WriteAllTextAsync(path, json);

            // Uuenda SharedState
            SharedState.Technologies = _rules
                .Where(t => t.Enabled)
                .OrderByDescending(t => t.Priority)
                .ToList();

            MessageBox.Show("✓  Salvestatud edukalt!", "Salvestatud",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Salvestamine ebaõnnestus:\n{ex.Message}",
                "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnExportJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Ekspordi technologies.json",
            FileName = $"technologies_export_{DateTime.Now:yyyyMMdd}.json",
            DefaultExt = ".json",
            Filter = "JSON failid|*.json|Kõik failid|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var json = JsonSerializer.Serialize(_rules, _jsonOpts);
            File.WriteAllText(dlg.FileName, json);
            MessageBox.Show($"Eksporditud:\n{dlg.FileName}",
                "Eksporditud", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Eksport ebaõnnestus:\n{ex.Message}",
                "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnImportJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Tehnoloogia JSON (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var text = await File.ReadAllTextAsync(dlg.FileName);
            var imported = JsonSerializer.Deserialize<List<TechnologyRule>>(text, _jsonOpts)
                ?? throw new InvalidDataException("Reeglite nimekiri puudub.");
            if (imported.Any(r => string.IsNullOrWhiteSpace(r.Id) ||
                r.ThicknessMinMm < 0 || r.ThicknessMaxMm < r.ThicknessMinMm) ||
                imported.Select(r => r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != imported.Count)
                throw new InvalidDataException("Reeglitel peavad olema unikaalsed ID-d ja kehtiv paksuse vahemik.");
            if (MessageBox.Show($"Asendada { _rules.Count } reeglit {imported.Count} imporditud reegliga? Eelmine fail varundatakse.",
                "Tehnoloogiate import", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            string path = Path.Combine(App.ConfigDir, "technologies.json");
            // Atomaarne asendus (ajutine fail + File.Replace), vana fail technologies.json.backup_<aeg> alla.
            await SharedConfiguration.SaveAsync(App.ConfigDir, "technologies.json", text);
            string backup = ConfigFileExchange.ReplaceFile(path, text);
            try
            {
                await LoadAsync();
                SharedState.Technologies = _rules.Where(r => r.Enabled).OrderByDescending(r => r.Priority).ToList();
                _selected = null;
                FillDetailFields(null);
                MessageBox.Show($"Imporditud {imported.Count} reeglit.", "Tehnoloogiad", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch
            {
                if (backup.Length > 0 && File.Exists(backup)) File.Copy(backup, path, true);
                throw;
            }
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Tehnoloogiate import", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    // ── Abifunktsioon ─────────────────────────────────────────────────────

    private TextBox[] NumberFields => new[] { TxtThkMin, TxtThkMax, TxtCutSpeed, TxtPierceTime, TxtKerf, TxtLeadIn, TxtPriority };

    /// <summary>Empty = null (machine default); a number = that value; anything else is marked and false.</summary>
    private static bool TryReadOptional(TextBox box, string message, Func<double, bool> accept, out double? value, string unit)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(box.Text))
        {
            InputFeedback.Clear(box);
            return true;
        }
        if (!InputFeedback.Number(box, out var number, message, accept, unit))
            return false;
        value = number;
        return true;
    }
}
