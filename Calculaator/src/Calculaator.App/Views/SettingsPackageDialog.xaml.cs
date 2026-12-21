using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Windows;
using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// 2.7.16 seadete paketi või vana paigalduse kausta impordi eelvaade (spetsifikatsioon ptk 4.3): iga faili linnuke ja olek
/// (uus / muutub / sama), muutuste puu (<see cref="ConfigDiff"/>; Monitori koodi muutus punasega), vigane fail ei ole valitav.
/// „Impordi” → <see cref="SelectedFiles"/>; link „Taasta varukoopiast…” → <see cref="RestoreRequested"/>.
/// Faile ei loe: eelvaate teeb kutsuja (<see cref="SettingsPackage.Open"/>).
/// Kasutamine:
///   var dlg = new SettingsPackageDialog(preview, serverMode) { Owner = this };
///   if (dlg.ShowDialog() == true) SettingsPackage.Apply(preview, dlg.SelectedFiles, App.ConfigDir);
/// </summary>
public partial class SettingsPackageDialog : Window
{
    private readonly PackagePreview _preview;
    private readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Valitud failid („Impordi”).</summary>
    public IReadOnlyList<string> SelectedFiles { get; private set; } = Array.Empty<string>();

    /// <summary>Kasutaja valis „Taasta varukoopiast…” (aken suleti ilma impordita).</summary>
    public bool RestoreRequested { get; private set; }

    /// <summary>Tühi eelvaade (Ui.Smoke; kujunduse kontroll).</summary>
    public SettingsPackageDialog() : this(new PackagePreview(), serverMode: false) { }

    public SettingsPackageDialog(PackagePreview preview, bool serverMode)
    {
        InitializeComponent();
        Common.WindowSizing.ClampToWorkArea(this);
        _preview = preview ?? new PackagePreview();
        RunRestoreLink.Text = T("Taasta varukoopiast…");
        Populate(serverMode);
    }

    /// <summary>Koodis pandud tekst aktiivses keeles (UiLanguage.Apply tõlgib ainult laadimisel olemas olnud tekstid).</summary>
    private static string T(string text) => UiLanguage.Translate(text, SharedState.Settings?.Language);

    private void Populate(bool serverMode)
    {
        string source = _preview.IsFolder
            ? $"Vana paigalduse kaust: {_preview.SourcePath}"
            : _preview.Manifest is { } m
                ? $"Pakett: {System.IO.Path.GetFileName(_preview.SourcePath)} · Calculaator {m.AppVersion} · {m.Source} · {m.CreatedAt}"
                : _preview.SourcePath.Length > 0 ? $"Pakett: {System.IO.Path.GetFileName(_preview.SourcePath)}" : "Allikas valimata";
        TxtSource.Text = T(source);

        if (!_preview.IsValid)
        {
            TxtErrors.Text = T("Paketti ei saa importida:") + "\n• " + string.Join("\n• ", _preview.Errors);
            TxtErrors.Visibility = Visibility.Visible;
        }
        var warnings = new List<string>(_preview.Warnings);
        if (_preview.IsLegacySource && _preview.IsValid && _preview.Files.Count > 0)
            warnings.Add("Seaded on vanemast versioonist: pärast importi lisab konfiguratsiooni uuendus uued võtmed (sinu väärtusi üle ei kirjutata); 2.7.15 või vanema paketi puhul pakub ta ka masinate lõikeaja profiili valikut.");
        if (serverMode)
            warnings.Add("Serverirežiim: kliendid ja LTT lõikeparameetrid tulevad serverist – nende import muudab ainult kohalikku koopiat.");
        if (_preview.Files.Any(f => f.PreservedSecrets.Count > 0))
            warnings.Add("Selle arvuti Monitori API kasutaja ja parool jäävad alles (paketis saladusi ei ole).");
        if (warnings.Count > 0)
        {
            TxtWarnings.Text = "• " + string.Join("\n• ", warnings.Select(T));
            TxtWarnings.Visibility = Visibility.Visible;
        }

        FileList.Children.Clear();
        _boxes.Clear();
        foreach (var file in _preview.Files)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            // Sisu on TextBlock, mitte sõne: CheckBox loeb sõne sisus „_” kiirklahvi märgiks (RecognizesAccessKey) ja failinimest
            // „cut_time_calibration.json” jääks „cuttime_calibration.json” (lõppülevaatus 5.2).
            var box = new CheckBox
            {
                Content = new TextBlock { Text = $"{file.FileName}  ({T(file.StateText)})", TextWrapping = TextWrapping.Wrap },
                IsChecked = file.DefaultSelected,
                IsEnabled = file.IsSelectable && _preview.IsValid,
                FontWeight = FontWeights.SemiBold,
                Tag = file.FileName,
            };
            box.Checked += (_, _) => UpdateImportButton();
            box.Unchecked += (_, _) => UpdateImportButton();
            _boxes[file.FileName] = box;
            panel.Children.Add(box);
            var summary = new TextBlock { Text = file.Diff.Summary, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 2, 0, 0) };
            summary.SetResourceReference(TextBlock.ForegroundProperty, file.Diff.MonitorCodeChanged ? "Theme.Foreground.DC2626" : "Theme.Foreground.64748B");
            panel.Children.Add(summary);
            foreach (var issue in file.Issues.OrderByDescending(i => i.Severity).Take(4))
            {
                var t = new TextBlock { Text = $"{T(issue.Severity == Severity.Error ? "Viga" : "Hoiatus")}: {issue.Message}", FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 2, 0, 0) };
                t.SetResourceReference(TextBlock.ForegroundProperty, issue.Severity == Severity.Error ? "Theme.Foreground.DC2626" : "Theme.Foreground.B45309");
                panel.Children.Add(t);
            }
            if (file.Secrets.Count > 0 && _preview.IsFolder)
            {
                var t = new TextBlock { Text = T($"Saladused (väärtusi ei näidata): {string.Join(", ", file.Secrets)}"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 2, 0, 0) };
                t.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Foreground.B45309");
                panel.Children.Add(t);
            }
            FileList.Children.Add(panel);
        }
        if (_preview.Files.Count == 0)
            FileList.Children.Add(new TextBlock { Text = T("Importida pole midagi."), Margin = new Thickness(4) });

        BuildDiffTree();
        UpdateImportButton();
    }

    private void BuildDiffTree()
    {
        DiffTree.Items.Clear();
        foreach (var file in _preview.Files.Where(f => f.State != ConfigFileState.Same))
        {
            var fileNode = new TreeViewItem { Header = $"{file.FileName} – {T(file.StateText)}: {file.Diff.Summary}", IsExpanded = file.Diff.Groups.Count <= 3, FontWeight = FontWeights.SemiBold };
            if (file.Diff.MonitorCodeChanged) fileNode.SetResourceReference(Control.ForegroundProperty, "Theme.Foreground.DC2626");
            foreach (var group in file.Diff.Groups)
            {
                var groupNode = new TreeViewItem { Header = group.Title, IsExpanded = file.Diff.Groups.Count == 1 || group.Important, FontWeight = FontWeights.Normal };
                if (group.Important) groupNode.SetResourceReference(Control.ForegroundProperty, "Theme.Foreground.DC2626");
                foreach (var item in group.Items)
                {
                    var leaf = new TreeViewItem { Header = item.Text, FontWeight = FontWeights.Normal };
                    leaf.SetResourceReference(Control.ForegroundProperty, item.Important ? "Theme.Foreground.DC2626" : "Theme.Named.TextBrush");
                    groupNode.Items.Add(leaf);
                }
                fileNode.Items.Add(groupNode);
            }
            DiffTree.Items.Add(fileNode);
        }
        if (DiffTree.Items.Count == 0)
            DiffTree.Items.Add(new TreeViewItem { Header = T(_preview.IsValid ? "Muudatusi ei ole: kõik failid on samad." : "Eelvaade puudub.") });
    }

    private IReadOnlyList<string> CurrentSelection()
        => _boxes.Values.Where(b => b.IsEnabled && b.IsChecked == true).Select(b => (string)b.Tag).ToList();

    private void UpdateImportButton()
    {
        int n = CurrentSelection().Count;
        BtnImport.IsEnabled = _preview.IsValid && n > 0;
        BtnImport.Content = n > 0 ? $"{T("Impordi")} ({n})" : T("Impordi");
    }

    private void BtnSelectChanged_Click(object sender, RoutedEventArgs e)
    {
        foreach (var file in _preview.Files)
            if (_boxes.TryGetValue(file.FileName, out var box) && box.IsEnabled) box.IsChecked = file.State != ConfigFileState.Same;
    }

    private void BtnSelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var box in _boxes.Values) box.IsChecked = false;
    }

    private void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        SelectedFiles = CurrentSelection();
        if (SelectedFiles.Count == 0) return;
        DialogResult = true;
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void LinkRestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        RestoreRequested = true;
        DialogResult = false;
    }
}
