using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

public partial class CutTimeHumanFactorTab
{
    private readonly ObservableCollection<TimeAdjustmentRow> _timeAdjustmentRows = new();
    private List<MaterialConfig> _timeAdjustmentMaterials = new();
    private string? _timeAdjustmentLanguage;

    private string TimeAdjustmentText(string text) => UiLanguage.Translate(text, _timeAdjustmentLanguage ?? _settings?.Language);

    private void ShowTimeAdjustments(AppSettings settings)
    {
        _timeAdjustmentRows.Clear();
        var pairs = _timeAdjustmentMaterials
            .Where(m => !string.IsNullOrWhiteSpace(m.Group) && double.IsFinite(m.ThicknessMm) && m.ThicknessMm > 0)
            .Select(m => (Group: m.Group.Trim().ToLowerInvariant(), Thickness: m.ThicknessMm))
            .Concat((settings.CutTimeAdjustments ?? new()).Where(CutTimeAdjustmentPolicy.IsValid)
                .Select(r => (Group: r.MaterialGroup.Trim().ToLowerInvariant(), Thickness: r.ThicknessMm)))
            .OrderBy(p => p.Group, StringComparer.Ordinal).ThenBy(p => p.Thickness);
        foreach (var pair in pairs)
        {
            if (_timeAdjustmentRows.Any(r => r.MaterialGroup == pair.Group
                && Math.Abs(r.ThicknessMm - pair.Thickness) <= CutTimeAdjustmentPolicy.ThicknessToleranceMm)) continue;
            var rule = CutTimeAdjustmentPolicy.Find(settings.CutTimeAdjustments, pair.Group, pair.Thickness);
            _timeAdjustmentRows.Add(new TimeAdjustmentRow(pair.Group, pair.Thickness,
                TimeAdjustmentText(new MaterialConfig { Group = pair.Group }.GroupLabel),
                rule?.Percent ?? 0, rule?.MinutesPerPart ?? 0, OnTimeAdjustmentEdited));
        }
        GridTimeAdjustments.ItemsSource = _timeAdjustmentRows;
        _timeAdjustmentLanguage = null;
        RefreshTimeAdjustmentLanguage(settings.Language);
        TxtTimeAdjustmentStatus.Text = _timeAdjustmentRows.Count == 0
            ? TimeAdjustmentText("Lisa esmalt materjal koos paksusega Materjalide lehel.") : string.Empty;
        InputFeedback.Clear(GridTimeAdjustments);
    }

    /// <summary>Refresh bound display labels in place without rebuilding rows or discarding uncommitted numeric text.</summary>
    public void RefreshTimeAdjustmentLanguage(string? language)
    {
        string normalized = language == "en" ? "en" : "et";
        if (_timeAdjustmentLanguage == normalized) return;
        _timeAdjustmentLanguage = normalized;
        _loading++;
        try
        {
            GridTimeAdjustments.CommitEdit(DataGridEditingUnit.Cell, true);
            GridTimeAdjustments.CommitEdit(DataGridEditingUnit.Row, true);
            foreach (var row in _timeAdjustmentRows) row.RefreshLabel(normalized);
            string keep = CbTimeAdjustmentGroup.SelectedValue as string ?? string.Empty;
            var choices = new List<KeyValuePair<string, string>> { new("", TimeAdjustmentText("Kõik materjalirühmad")) };
            choices.AddRange(_timeAdjustmentRows.GroupBy(r => r.MaterialGroup)
                .Select(g => new KeyValuePair<string, string>(g.Key, g.First().MaterialLabel)));
            CbTimeAdjustmentGroup.ItemsSource = choices;
            CbTimeAdjustmentGroup.SelectedValue = choices.Any(p => p.Key == keep) ? keep : string.Empty;
            ApplyTimeAdjustmentFilter();
            GridTimeAdjustments.Items.Refresh();
            if (InputFeedback.IsMarked(GridTimeAdjustments)) TryReadTimeAdjustments(out _);
            else if (_timeAdjustmentRows.Count == 0)
                TxtTimeAdjustmentStatus.Text = TimeAdjustmentText("Lisa esmalt materjal koos paksusega Materjalide lehel.");
        }
        finally { _loading--; }
    }

    private void OnTimeAdjustmentEdited()
    {
        if (_loading > 0 || !_initialized) return;
        SettingsFieldChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTimeAdjustmentGroupChanged(object sender, SelectionChangedEventArgs e) => ApplyTimeAdjustmentFilter();

    private void ApplyTimeAdjustmentFilter()
    {
        if (GridTimeAdjustments?.ItemsSource == null) return;
        GridTimeAdjustments.CommitEdit(DataGridEditingUnit.Cell, true);
        GridTimeAdjustments.CommitEdit(DataGridEditingUnit.Row, true);
        string group = CbTimeAdjustmentGroup.SelectedValue as string ?? string.Empty;
        CollectionViewSource.GetDefaultView(GridTimeAdjustments.ItemsSource).Filter =
            item => item is TimeAdjustmentRow row && (group.Length == 0 || row.MaterialGroup == group);
    }

    private bool TryReadTimeAdjustments(out List<CutTimeAdjustment> rules)
    {
        rules = new();
        GridTimeAdjustments.CommitEdit(DataGridEditingUnit.Cell, true);
        GridTimeAdjustments.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var row in _timeAdjustmentRows)
        {
            if (!NumberInput.TryParse(row.PercentText, out double percent) || !double.IsFinite(percent) || percent < 0
                || !NumberInput.TryParse(row.MinutesText, out double minutes) || !double.IsFinite(minutes) || minutes < 0)
            {
                string message = TimeAdjustmentText("Ajalisand peab olema null või positiivne arv.")
                    + $" {row.MaterialLabel}, {row.ThicknessMm:0.######} mm.";
                TxtTimeAdjustmentStatus.Text = message;
                return InputFeedback.Show(GridTimeAdjustments, false, message);
            }
            if (percent != 0 || minutes != 0)
                rules.Add(new CutTimeAdjustment { MaterialGroup = row.MaterialGroup, ThicknessMm = row.ThicknessMm,
                    Percent = percent, MinutesPerPart = minutes });
        }
        InputFeedback.Clear(GridTimeAdjustments);
        TxtTimeAdjustmentStatus.Text = string.Empty;
        return true;
    }

    public sealed class TimeAdjustmentRow
    {
        public string MaterialGroup { get; }
        public string MaterialLabel { get; private set; }
        public void RefreshLabel(string? language) => MaterialLabel = UiLanguage.Translate(new MaterialConfig { Group = MaterialGroup }.GroupLabel, language);
        public double ThicknessMm { get; }
        private string _percentText;
        private string _minutesText;
        private readonly Action _changed;
        public string PercentText { get => _percentText; set { if (_percentText != value) { _percentText = value; _changed(); } } }
        public string MinutesText { get => _minutesText; set { if (_minutesText != value) { _minutesText = value; _changed(); } } }
        public TimeAdjustmentRow(string group, double thickness, string label, double percent, double minutes, Action changed)
        {
            MaterialGroup = group; ThicknessMm = thickness; MaterialLabel = label;
            _percentText = percent.ToString("0.###############", CultureInfo.InvariantCulture);
            _minutesText = minutes.ToString("0.###############", CultureInfo.InvariantCulture);
            _changed = changed;
        }
    }
}
