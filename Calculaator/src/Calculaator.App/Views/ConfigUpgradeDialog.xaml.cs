using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Kasutaja otsus konfiguratsiooni uuenduse dialoogis.</summary>
public enum ConfigUpgradeOutcome { None, Applied, Skipped, RestoredOld }

/// <summary>
/// 2.7.16 konfiguratsiooni uuenduse dialoog (spetsifikatsioon ptk 4.4): muudatuste loend faili ja masina kaupa, mõjutabel
/// (ptk 6.2 staatilise tekstina), masina kaupa raadionupud „Masina programmeerimissüsteemi aeg (2.7.16)” (vaikimisi; tarnitud
/// failis puuduval, kasutaja lisatud masinal on vaikimisi tema praegune profiil) /
/// „TruTops Calculate ühilduv (2.7.15)”, üldise lõikeaja allika pakkumine (≠ auto). „Rakenda” kirjutab profiilid
/// (<see cref="ConfigUpgrade.ApplyProfileChoice"/>), „Jäta praegu vahele” ei muuda midagi (küsitakse järgmisel käivitusel),
/// „Taasta vana” taastab uuenduse-eelse varukoopia (<c>pre-&lt;versioon&gt;</c>; ootel profiilivalikul selle uuenduse oma). Pärast sulgemist laeb kutsuja konfiguratsiooni uuesti
/// (<c>MainWindow.ReloadConfigAsync</c>). Konstruktor ei loe faile: andmed tulevad <see cref="ConfigUpgradeDialogModel.Load"/>-ist.
/// </summary>
public partial class ConfigUpgradeDialog : Window
{
    private readonly ConfigUpgradeDialogModel _model;
    private readonly List<(string Id, RadioButton New, RadioButton Legacy)> _rows = new();

    public ConfigUpgradeOutcome Outcome { get; private set; } = ConfigUpgradeOutcome.None;
    /// <summary>„Rakenda” tulemus (masina id → profiil).</summary>
    public ProfileChoiceResult? AppliedChoice { get; private set; }

    /// <summary>Tühi mudel (Ui.Smoke; kujunduse kontroll).</summary>
    public ConfigUpgradeDialog() : this(ConfigUpgradeDialogModel.Sample()) { }

    public ConfigUpgradeDialog(ConfigUpgradeDialogModel model)
    {
        InitializeComponent();
        Common.WindowSizing.ClampToWorkArea(this);
        _model = model;
        Populate();
    }

    /// <summary>Masina valitud profiil (<see cref="CutTimeProfiles.V2716"/> / <see cref="CutTimeProfiles.V2715"/>).</summary>
    public IReadOnlyDictionary<string, string> SelectedProfiles
        => _rows.ToDictionary(r => r.Id, r => r.Legacy.IsChecked == true ? CutTimeProfiles.V2715 : CutTimeProfiles.V2716, StringComparer.OrdinalIgnoreCase);

    /// <summary>Koodis pandud tekst aktiivses keeles (UiLanguage.Apply tõlgib ainult laadimisel olemas olnud tekstid).</summary>
    private static string T(string text) => UiLanguage.Translate(text, SharedState.Settings?.Language);

    private void Populate()
    {
        string from = _model.FromVersion.Length == 0 ? T("(puudus)") : _model.FromVersion;
        TxtBackup.Text = $"{T("Versioon")} {from} → {_model.ToVersion}."
                         + (_model.BackupZip.Length > 0 ? $" {T("Varukoopia:")} {_model.BackupZip}" : string.Empty);

        ProfileGrid.RowDefinitions.Clear();
        ProfileGrid.Children.Clear();
        _rows.Clear();
        int row = 0;
        foreach (var m in _model.Machines)
        {
            ProfileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock
            {
                Text = m.Name.Length > 0 && !string.Equals(m.Name, m.Id, StringComparison.OrdinalIgnoreCase) ? $"{m.Name} ({m.Id})" : m.Id,
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 14, 4),
                ToolTip = m.Known ? null : "Tundmatu masin (tarnitud failis pole): vaikimisi jääb praegune profiil; 2.7.16 valik kasutab üldreeglit (Bystronic → kalibreering ja PAR, muidu boost).",
            };
            string group = "profile_" + row;
            var newer = new RadioButton { Content = "Masina programmeerimissüsteemi aeg (2.7.16)", GroupName = group, Margin = new Thickness(0, 4, 18, 4), VerticalAlignment = VerticalAlignment.Center };
            var legacy = new RadioButton { Content = "TruTops Calculate ühilduv (2.7.15)", GroupName = group, Margin = new Thickness(0, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            // Kõrvalekalle (ptk 4.4 „2.7.16 vaikimisi”): tarnitud masinal on vaikimisi 2.7.16; kasutaja lisatud (tundmatul) masinal jääb
            // vaikimisi tema praegune profiil (tavaliselt 2.7.15) – uuendus jättis ta muutmata (ptk 4.4 tabel: „kasutaja lisatud masin
            // jääb calculate”) ja 2.7.16 üldreegel annaks talle häälestamata boost-/PAR-mudeli. Kasutaja saab 2.7.16 ise valida.
            bool useLegacy = m.Known ? false : m.CurrentProfile == CutTimeProfiles.V2715;
            newer.IsChecked = !useLegacy;
            legacy.IsChecked = useLegacy;
            Grid.SetRow(name, row); Grid.SetRow(newer, row); Grid.SetRow(legacy, row);
            Grid.SetColumn(newer, 1); Grid.SetColumn(legacy, 2);
            ProfileGrid.Children.Add(name); ProfileGrid.Children.Add(newer); ProfileGrid.Children.Add(legacy);
            _rows.Add((m.Id, newer, legacy));
            row++;
        }
        if (_model.Machines.Count == 0)
        {
            ProfileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            ProfileGrid.Children.Add(new TextBlock { Text = "Masinaid ei leitud (machines.json puudub või on vigane).", Margin = new Thickness(0, 4, 0, 4) });
        }

        CutTimeSourcePanel.Visibility = _model.CutTimeSourceOverride ? Visibility.Visible : Visibility.Collapsed;
        TxtCutTimeSource.Text = _model.CutTimeSourceOverride
            ? $"{T("Praegu on Seadetes üldine allikas:")} „{_model.CutTimeSource}” – {T("kõik masinad kasutavad seda, mitte oma järjekorda.")}"
            : string.Empty;

        var warnings = _model.Warnings.Concat(_model.UnknownMachines.Select(id => $"{T("Tundmatu masin (uuendus jättis selle muutmata, koodi vaikeväärtused):")} {id}")).ToList();
        TxtWarnings.Text = warnings.Count > 0 ? "• " + string.Join("\n• ", warnings) : string.Empty;
        TxtWarnings.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        ChangeTree.Items.Clear();
        foreach (var file in _model.Changes.GroupBy(c => c.File))
        {
            var fileNode = new TreeViewItem { Header = $"{file.Key} ({file.Count()})", IsExpanded = true, FontWeight = FontWeights.SemiBold };
            foreach (var machine in file.GroupBy(c => c.Machine))
            {
                ItemsControl parent = fileNode;
                if (machine.Key.Length > 0)
                {
                    var machineNode = new TreeViewItem { Header = $"{machine.Key} ({machine.Count()})", FontWeight = FontWeights.Normal };
                    fileNode.Items.Add(machineNode);
                    parent = machineNode;
                }
                foreach (var change in machine)
                {
                    var leaf = new TreeViewItem { Header = change.Text, FontWeight = FontWeights.Normal };
                    leaf.SetResourceReference(Control.ForegroundProperty, change.Kind == UpgradeChangeKinds.Note ? "Theme.Foreground.B45309" : "Theme.Named.TextBrush");
                    parent.Items.Add(leaf);
                }
            }
            ChangeTree.Items.Add(fileNode);
        }
        if (ChangeTree.Items.Count == 0)
            ChangeTree.Items.Add(new TreeViewItem { Header = "Muudatuste loend puudub." });
        BtnRestoreOld.IsEnabled = _model.ConfigDir.Length > 0;
        BtnApply.IsEnabled = _model.ConfigDir.Length > 0 && _model.Machines.Count > 0;
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AppliedChoice = ConfigUpgrade.ApplyProfileChoice(_model.ConfigDir, _model.DefaultsDir, SelectedProfiles,
                _model.CutTimeSourceOverride && ChkSetCutTimeSourceAuto.IsChecked == true, _model.StateFile);
            Outcome = ConfigUpgradeOutcome.Applied;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Config", ex, "Lõikeaja profiili valik");
            TxtStatus.Text = T("Profiile ei kirjutatud:") + " " + ex.Message;
        }
    }

    private void BtnSkip_Click(object sender, RoutedEventArgs e)
    {
        Outcome = ConfigUpgradeOutcome.Skipped;
        DialogResult = false;
    }

    private void BtnRestoreOld_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Taastada seaded uuenduse-eelsest varukoopiast?\n\nUuenduse lisatud võtmed eemalduvad ja lõikeajad on nagu enne uuendust. "
                                  + "Uuendust käivitusel uuesti ei tehta; Seadetes saab selle uuesti käivitada.",
                "Taasta vana", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            var restored = ConfigUpgrade.RestorePreUpgrade(_model.ConfigDir, _model.BackupsDir, _model.StateFile);
            if (restored == null)
            {
                TxtStatus.Text = T("Uuenduse-eelset varukoopiat ei leitud.");
                return;
            }
            AppLogger.Log("Config", $"„Taasta vana”: {restored.RestoredFiles.Count} faili taastatud; eelmine seis varukoopias {restored.PreRestoreBackup}");
            Outcome = ConfigUpgradeOutcome.RestoredOld;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Config", ex, "Taasta vana");
            TxtStatus.Text = T("Taastamine ebaõnnestus, seaded jäid muutmata:") + " " + ex.Message;
        }
    }
}

/// <summary>Dialoogi andmed (loetakse enne akna loomist, mitte konstruktoris).</summary>
public sealed class ConfigUpgradeDialogModel
{
    public string ConfigDir { get; init; } = string.Empty;
    public string? DefaultsDir { get; init; }
    public string? BackupsDir { get; init; }
    public string? StateFile { get; init; }
    public string FromVersion { get; init; } = string.Empty;
    public string ToVersion { get; init; } = ConfigUpgrade.TargetVersion;
    public string BackupZip { get; init; } = string.Empty;
    public string CutTimeSource { get; init; } = "auto";
    public bool CutTimeSourceOverride => ConfigUpgrade.IsGlobalSourceOverride(CutTimeSource);
    public List<ConfigUpgradeMachineRow> Machines { get; init; } = new();
    public List<ConfigUpgradeStateChange> Changes { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public List<string> UnknownMachines { get; init; } = new();

    /// <summary>Loeb olekufaili (muudatused, varukoopia), machines.json ja settings.json (praegune profiil, üldine allikas)
    /// ning vaikefailide masinad (tuntud / tundmatu masin).</summary>
    public static ConfigUpgradeDialogModel Load(string configDir, string? defaultsDir = null, string? stateFile = null, string? backupsDir = null)
    {
        defaultsDir ??= ConfigUpgrade.DefaultsDir;
        stateFile ??= ConfigUpgrade.StateFilePath;
        var state = ConfigUpgradeState.Load(stateFile);
        JsonObject settings = ReadJson(Path.Combine(configDir, "settings.json")) as JsonObject ?? new JsonObject();
        var machines = (ReadJson(Path.Combine(configDir, "machines.json")) as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
        var known = new HashSet<string>(((ReadJson(Path.Combine(defaultsDir, "machines.json")) as JsonArray)?.OfType<JsonObject>()
            .Select(m => (m["id"] as JsonValue)?.TryGetValue<string>(out var id) == true ? id.Trim() : string.Empty) ?? Enumerable.Empty<string>())
            .Where(id => id.Length > 0), StringComparer.OrdinalIgnoreCase);
        var rows = new List<ConfigUpgradeMachineRow>();
        foreach (var m in machines)
        {
            string id = (m["id"] as JsonValue)?.TryGetValue<string>(out var s) == true ? s.Trim() : string.Empty;
            if (id.Length == 0) continue;
            string name = (m["name"] as JsonValue)?.TryGetValue<string>(out var n) == true ? n.Trim() : id;
            rows.Add(new ConfigUpgradeMachineRow(id, name, CutTimeProfiles.ProfileOf(m, settings, id), known.Contains(id)));
        }
        string source = (settings["cut_time_source"] as JsonValue)?.TryGetValue<string>(out var src) == true ? src : "auto";
        return new ConfigUpgradeDialogModel
        {
            ConfigDir = configDir, DefaultsDir = defaultsDir, BackupsDir = backupsDir, StateFile = stateFile,
            FromVersion = state?.FromVersion ?? string.Empty, ToVersion = state?.ToVersion is { Length: > 0 } tv ? tv : ConfigUpgrade.TargetVersion,
            BackupZip = state?.Backup ?? string.Empty, CutTimeSource = source, Machines = rows,
            Changes = state?.Changes ?? new List<ConfigUpgradeStateChange>(), Warnings = state?.Warnings ?? new List<string>(),
            UnknownMachines = state?.UnknownMachines ?? new List<string>(),
        };
    }

    /// <summary>Näidis ilma failideta (Ui.Smoke loob akna parameetriteta konstruktoriga).</summary>
    public static ConfigUpgradeDialogModel Sample() => new()
    {
        Machines = new List<ConfigUpgradeMachineRow>
        {
            new("disc", "8kW Disc", CutTimeProfiles.V2715, true), new("oma1", "Oma masin", CutTimeProfiles.V2715, false),
        },
        Changes = new List<ConfigUpgradeStateChange>
        {
            new() { File = "machines.json", Machine = "disc", Key = "ltt_model", Kind = UpgradeChangeKinds.Added, Text = "machines.json disc: lisatud ltt_model = \"boost\"" },
            new() { File = "settings.json", Key = "config_version", Kind = UpgradeChangeKinds.Changed, Text = "settings.json: config_version (puudus) → „2.7.16”" },
        },
        CutTimeSource = "ltt",
    };

    private static JsonNode? ReadJson(string path)
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <param name="CurrentProfile">praegune profiil (<see cref="CutTimeProfiles.ProfileOf"/>)</param>
/// <param name="Known">masin on tarnitud vaikefailis</param>
public sealed record ConfigUpgradeMachineRow(string Id, string Name, string CurrentProfile, bool Known);
