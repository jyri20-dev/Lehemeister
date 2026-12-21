using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Lõppkontrolli aken (2.7.16, D7, spetsifikatsiooni ptk 5.2). Sisu annab <see cref="SetContent"/> (<see cref="FinalCheckGate"/>);
/// tulemus on <see cref="Decision"/> (null = „Tagasi”). Konstruktor ei loe faile ega näita teateid (Ui.Smoke loob akna tühjalt).
/// </summary>
public partial class FinalCheckWindow : Window
{
    private FinalCheckContent? _content;
    private readonly List<(FinalCheckIssue Issue, CheckBox? Box, Border Row)> _issueRows = new();
    private bool _english;

    /// <summary>Kontrollide loendi (tabel 3) vähim kõrgus, kui leide on (lõppülevaatus 5.5): 1366×768 aknas jääb loend nähtavaks ka
    /// H9 ülekirjutuse paneeliga; ülemine osa (tabelid 1–2) kerib omaette.</summary>
    public const double IssuesMinHeight = 120;

    public FinalCheckWindow()
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Min(Width, workArea.Width);
        Height = Math.Min(Height, workArea.Height);
        Common.WindowSizing.ClampToWorkArea(this);
        RefreshButtons();
    }

    /// <summary>Kasutaja otsus: kinnitus (vaigistus, kontrollitud hoiatused, H9 põhjendus) või null = tagasi.</summary>
    public FinalCheckDecision? Decision { get; private set; }

    /// <summary>Kinnitatud hoiatuste koodid praeguse linnukeste seisu järgi.</summary>
    public IReadOnlyList<string> AcknowledgedCodes
        => _issueRows.Where(r => r.Box?.IsChecked == true).Select(r => r.Issue.Code).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Kas „Kinnita” on lubatud (<see cref="FinalCheckPolicy.CanConfirm"/>).</summary>
    public bool CanConfirm => _content != null && FinalCheckPolicy.CanConfirm(_content.Issues, AcknowledgedCodes);

    /// <summary>Täidab akna: päis, tabel 1 (materjaligrupid), tabel 2 (koguaja jaotus), tabel 3 (kontrollid), linnukesed ja nupud.</summary>
    public void SetContent(FinalCheckContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        _content = content;
        _english = content.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var input = content.Input;

        TxtTitle.Text = T(content.Input.Trigger == FinalCheckTrigger.Manual ? "✔ Lõppkontroll" : "✔ Kontrolli kalkulatsiooni enne jätkamist");
        Title = T("Lõppkontroll");
        TxtTechnicalHeader.Text = Header(input);
        TxtHeader.Text = $"{T("Klient")}: {input.ClientName} · {T("Masin")}: {SharedState.Machines.FirstOrDefault(m => m.Id == input.MachineId)?.Name ?? input.MachineCode} · {T("Valitud materjal")}: {input.SelectedMaterialName} · {T("Valitud paksus")}: {(input.SelectedThicknessMm is double selectedMm ? $"{selectedMm:0.###} mm" : "–")}";
        TxtSubHeader.Text = T(TxtSubHeader.Text);
        // Staatilised pealkirjad ja tekstid (XAML) akna keeles juba siin: UiLanguage.Apply (Loaded) leiab sama teksti ega muuda seda.
        foreach (var block in LogicalDescendants(this).OfType<TextBlock>())
            if (!block.Name.StartsWith("Txt", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(block.Text)) block.Text = T(block.Text);

        FillMaterials(content);
        FillTimeTable(content);
        FillIssues(content);

        // Vaigistus: režiimis „alati” pole sellel mõju (lisamärkus p 3) – peida.
        ChkSuppress.Visibility = content.Mode == FinalCheckMode.Always ? Visibility.Collapsed : Visibility.Visible;
        ChkSuppress.IsChecked = content.State is { SuppressUntilChange: true } s
                                && string.Equals(s.SuppressKey, FinestSteelCalculator.Core.Services.FinalCheck.SuppressKey(input), StringComparison.Ordinal);
        ChkSuppress.Content = T((string)ChkSuppress.Content);
        ChkSuppress.ToolTip = T((string)ChkSuppress.ToolTip);
        foreach (var button in new[] { BtnBack, BtnConfirm, BtnOverride, BtnOverrideConfirm })
        {
            button.Content = T((string)button.Content);
            if (button.ToolTip is string tip) button.ToolTip = T(tip);
        }
        TxtOverrideReason.ToolTip = T((string)TxtOverrideReason.ToolTip);
        OverridePanel.Visibility = Visibility.Collapsed;
        RefreshButtons();
    }

    private string T(string text) => _english ? UiLanguage.Translate(text, "en") : text;

    private string Header(FinalCheckInput input)
    {
        string client = string.IsNullOrWhiteSpace(input.ClientName) ? "–" : input.ClientName.Trim();
        string machine = string.IsNullOrWhiteSpace(input.MachineCode) ? (string.IsNullOrWhiteSpace(input.MachineId) ? "–" : input.MachineId) : input.MachineCode;
        string gasSel = string.IsNullOrWhiteSpace(input.SelectedGas) ? T("automaatne") : input.SelectedGas;
        string gas = string.IsNullOrWhiteSpace(input.UsedGasesText) ? gasSel : $"{gasSel} → {input.UsedGasesText}";
        string source = string.Join(" → ", input.SourceOrder ?? Array.Empty<string>());
        string mode = string.Equals(input.CutTimeSourceMode, CutTimeSources.Auto, StringComparison.OrdinalIgnoreCase)
            ? string.Empty : $" ({T("üldine allikas")} {input.CutTimeSourceMode})";
        string material = string.IsNullOrWhiteSpace(input.SelectedMaterialName)
            ? (string.IsNullOrWhiteSpace(input.SelectedMaterialKey) ? "–" : input.SelectedMaterialKey) : input.SelectedMaterialName;
        string thickness = input.SelectedThicknessMm is double t ? Mm(t) : "–";
        return $"{T("Klient")}: {client} · {T("Masin")}: {machine} · {T("Gaas")}: {gas} · {T("Profiil")}: {input.CutTimeProfile} · {T("Allikad")}: {source}{mode}"
               + $"\n{T("Valitud materjal")}: {material} · {T("Valitud paksus")}: {thickness}";
    }

    // ── Tabel 1 ─────────────────────────────────────────────────────────────

    private void FillMaterials(FinalCheckContent content)
    {
        var rows = content.Groups.Select(g => new MaterialGroupRow
        {
            Material = g.MaterialName,
            Thickness = Mm(g.ThicknessMm),
            ThicknessBrush = Brush(g.ThicknessDiffers ? "Theme.Foreground.DC2626" : "Theme.Foreground.111827"),
            ThicknessHint = g.ThicknessDiffers
                ? T("Rühma paksus erineb valitud paksusest") + (content.Input.SelectedThicknessMm is double sel ? $" ({Mm(sel)})" : string.Empty)
                : T("Rühma paksus = valitud paksus"),
            RowThickness = Math.Abs(g.MaxRowThicknessMm - g.MinRowThicknessMm) < 0.001 ? Mm(g.MinRowThicknessMm) : $"{Num(g.MinRowThicknessMm)}–{Num(g.MaxRowThicknessMm)} mm",
            Rows = g.Rows.ToString(CultureInfo.InvariantCulture),
            Pieces = g.Pieces.ToString(CultureInfo.InvariantCulture),
            Weight = Num(g.WeightKg, "0.0"),
            Sheets = g.Sheets <= 0 ? "–" : (g.SheetsEstimated ? "≈ " : string.Empty) + Num(g.Sheets, "0.#"),
            Source = string.IsNullOrWhiteSpace(g.SourceText) ? "–" : g.SourceText,
            Counts = string.IsNullOrWhiteSpace(g.SourceCounts) ? "–" : g.SourceCounts,
        }).ToList();
        GridMaterials.ItemsSource = rows;
        bool any = rows.Count > 0;
        GridMaterials.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        TxtNoRows.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        TxtNoRows.Text = T(TxtNoRows.Text);
        foreach (var column in GridMaterials.Columns)
            if (column.Header is string header) column.Header = T(header);
    }

    /// <summary>Tabeli 1 rida (sidumine).</summary>
    public sealed class MaterialGroupRow
    {
        public string Material { get; set; } = string.Empty;
        public string Thickness { get; set; } = string.Empty;
        public Brush? ThicknessBrush { get; set; }
        public string ThicknessHint { get; set; } = string.Empty;
        public string RowThickness { get; set; } = string.Empty;
        public string Rows { get; set; } = string.Empty;
        public string Pieces { get; set; } = string.Empty;
        public string Weight { get; set; } = string.Empty;
        public string Sheets { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string Counts { get; set; } = string.Empty;
    }

    // ── Tabel 2 ─────────────────────────────────────────────────────────────

    private void FillTimeTable(FinalCheckContent content)
    {
        TimeTable.Children.Clear();
        TimeTable.RowDefinitions.Clear();
        var job = content.Job;
        var input = content.Input;
        TxtNoJob.Text = T(TxtNoJob.Text);
        TxtNoJob.Visibility = job == null ? Visibility.Visible : Visibility.Collapsed;
        TimeTable.Visibility = job == null ? Visibility.Collapsed : Visibility.Visible;
        if (job != null)
        {
            AddTimeRow(T("Tegevus"), T("min"), T("Märkus"), header: true);
            var machineLines = string.Join("\n", job.MachineLines.Select(l => $"{JobTime.MachineLineLabel(l.Key, _english)}: {Num(l.Minutes, "0.0")} min"
                + (string.IsNullOrWhiteSpace(l.Note) ? string.Empty : $" ({T(l.Note)})")));
            AddTimeRow(T("Masina lõikeaeg"), Num(job.MachineMin, "0.0"),
                T("lõikeaeg + lehe tsükkel + detailidevaheline aeg + seadistus"), tooltip: machineLines);
            bool legacy = job.HumanActivities.Any(a => a.Key is HumanFactorModel.LegacySheetKey or HumanFactorModel.LegacyPartKey);
            if (legacy || !job.ConfigLoaded)
            {
                foreach (var a in job.HumanActivities)
                    AddTimeRow(HumanFactorModel.ActivityLabel(a.Key, _english), Num(a.Minutes, "0.0"), T(a.Note ?? string.Empty));
                if (job.HumanActivities.Count == 0)
                    AddTimeRow(T("Inimfaktor"), Num(job.HumanMin, "0.0"), T("2.7.15 mudel (masina käsitsemisajad)"));
            }
            else
            {
                double Sum(params string[] keys) => keys.Sum(job.LineMinutes);
                // Mitme tegevuse real nimetab märkus tegevuse („Detailitüüpide sorteerimine: väljas”), ühe tegevuse real mitte.
                string Note(params string[] keys) => string.Join("; ", keys
                    .Select(k => (Key: k, Note: job.HumanActivities.FirstOrDefault(a => a.Key == k)?.Note ?? string.Empty))
                    .Where(x => x.Note.Length > 0)
                    .Select(x => keys.Length > 1 ? $"{HumanFactorModel.ActivityLabel(x.Key, _english)}: {T(x.Note)}" : T(x.Note))
                    .Distinct());
                AddTimeRow(T("Lehe otsimine ja ettevalmistus"), Num(Sum(HumanFactorActivities.SheetSearchKey, HumanFactorActivities.SheetPrepareKey), "0.0"),
                    Note(HumanFactorActivities.SheetSearchKey, HumanFactorActivities.SheetPrepareKey));
                AddTimeRow(T("Lehe peale panemine"), Num(Sum(HumanFactorActivities.SheetLoadKey), "0.0"), Note(HumanFactorActivities.SheetLoadKey));
                var unload = job.HumanActivities.FirstOrDefault(a => a.Key == HumanFactorActivities.SheetUnloadKey);
                bool pickOnPallet = unload != null && unload.Minutes <= 0
                                    && (string.Equals(unload.Note, HumanFactorModel.NotePickOnPallet, StringComparison.Ordinal) || IsPickOnPallet(input.MachineId));
                AddTimeRow(T("Lehe mahavõtt"), pickOnPallet ? "–" : Num(Sum(HumanFactorActivities.SheetUnloadKey), "0.0"),
                    pickOnPallet ? T(HumanFactorModel.NotePickOnPallet) : Note(HumanFactorActivities.SheetUnloadKey));
                AddTimeRow(T("Restvõre eemaldamine"), Num(Sum(HumanFactorActivities.SkeletonRemoveKey), "0.0"), Note(HumanFactorActivities.SkeletonRemoveKey));
                AddTimeRow(T("Laua ja lehe koristamine"), Num(Sum(HumanFactorActivities.TableCleanKey), "0.0"), Note(HumanFactorActivities.TableCleanKey));
                AddTimeRow(T("Detailide käsitsemine (sh abivahend)"),
                    Num(Sum(HumanFactorActivities.PartHandlingKey, HumanFactorActivities.MicrojointBreakKey, HumanFactorActivities.LiftSetupKey, HumanFactorActivities.PartSortKey), "0.0"),
                    Note(HumanFactorActivities.PartHandlingKey, HumanFactorActivities.MicrojointBreakKey, HumanFactorActivities.LiftSetupKey, HumanFactorActivities.PartSortKey));
            }
            string total = Num(job.TotalMin, "0.0");
            string totalNote = T("masinaaeg") + " " + Num(job.MachineMin, "0.0") + " + " + T("inimfaktor") + " " + Num(job.HumanMin, "0.0")
                + (Math.Abs(job.ThroughputMin - job.TotalMin) > 0.05 ? $" · {T("läbilaskeaeg")} {Num(job.ThroughputMin, "0.0")} min" : string.Empty)
                + (job.ConfigLoaded && !job.Confirmed ? " · " + T("ajad kinnitamata (hinnang)") : string.Empty);
            AddTimeRow(T("KOGUAEG"), total, totalNote, bold: true);
        }

        // Lehtede arv: nestist või hinnang vaikelehega.
        if (job == null) TxtSheetsNote.Text = string.Empty;
        else if (job.SheetsEstimated)
            TxtSheetsNote.Text = "≈ " + T("lehtede arv hinnanguline") + (string.IsNullOrWhiteSpace(job.SheetFormatText) ? string.Empty : $" ({job.SheetFormatText})")
                                 + $": {Num(job.SheetsCount, "0.#")}";
        else
            TxtSheetsNote.Text = T("Lehti nestist") + $": {Num(job.SheetsCount, "0")}" + (string.IsNullOrWhiteSpace(job.SheetFormatText) ? string.Empty : $" ({job.SheetFormatText})");
        TxtSheetsNote.Visibility = TxtSheetsNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // 2.7.15 aeg / uus aeg (show_legacy_time; ptk 3 ja 6.2).
        TxtLegacyTime.Text = LegacyLine(input);
        TxtLegacyTime.Visibility = TxtLegacyTime.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Vana projekt: salvestatud lõikeaeg vs uue mudeliga ümber arvutatud (ptk 6.2, > 5 %).
        if (content.CutTimeChange is { } change)
        {
            double pct = change.OldMin > 0 ? (change.NewMin / change.OldMin - 1) * 100 : 0;
            TxtCutTimeChange.Text = T("Lõikeaeg arvutati uue mudeliga ümber") + $": {T("vana")} {Num(change.OldMin, "0.0")} → {T("uus")} {Num(change.NewMin, "0.0")} min"
                + $" ({(pct >= 0 ? "+" : "−")}{Num(Math.Abs(pct), "0")} %, {change.Rows} {T("rida")}"
                + (string.IsNullOrWhiteSpace(change.SavedModel) ? $", {T("fail salvestatud enne 2.7.16")})" : $", {T("faili mudel")} {change.SavedModel})");
            TxtCutTimeChange.Visibility = Visibility.Visible;
        }
        else TxtCutTimeChange.Visibility = Visibility.Collapsed;
    }

    private static bool IsPickOnPallet(string? machineId)
    {
        try
        {
            var hf = SharedState.HumanFactor;
            return hf != null && string.Equals(hf.EffectiveFor(machineId).Activities?.SheetUnload?.UnloadMode?.Trim(),
                HumanFactorActivity.UnloadPickOnPallet, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    private string LegacyLine(FinalCheckInput input)
    {
        if (!input.ShowLegacyTime) return string.Empty;
        if (string.Equals(input.CutTimeProfile, CutTimeProfile.V2715, StringComparison.Ordinal))
            return T("Profiil 2.7.15: lõikeajad täpselt nagu 2.7.15-s.");
        var rows = input.Rows.Where(r => r.LegacyCutTimeMin is double l && l > 0 && r.CutTimeMin > 0).ToList();
        if (rows.Count == 0) return T("2.7.15 aeg / uus aeg: võrdlust pole (read arvutamata).");
        double legacy = rows.Sum(r => r.Quantity * r.LegacyCutTimeMin!.Value), current = rows.Sum(r => r.Quantity * r.CutTimeMin);
        double pct = legacy > 0 ? (current / legacy - 1) * 100 : 0;
        return T("2.7.15 aeg / uus aeg") + $": {Num(legacy, "0.0")} / {Num(current, "0.0")} min ({(pct >= 0 ? "+" : "−")}{Num(Math.Abs(pct), "0")} %)"
               + (rows.Count < input.Rows.Count ? $" · {rows.Count}/{input.Rows.Count} {T("rida")}" : string.Empty);
    }

    private void AddTimeRow(string label, string minutes, string note, bool header = false, bool bold = false, string? tooltip = null)
    {
        int row = TimeTable.RowDefinitions.Count;
        TimeTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var style = (Style)FindResource(header ? "CellHead" : "Cell");
        var lbl = new TextBlock { Text = label, Style = style, FontWeight = bold ? FontWeights.Bold : header ? FontWeights.SemiBold : FontWeights.Normal };
        var min = new TextBlock { Text = minutes, Style = style, TextAlignment = TextAlignment.Right, FontWeight = bold ? FontWeights.Bold : header ? FontWeights.SemiBold : FontWeights.Normal };
        var nt = new TextBlock { Text = note, Style = (Style)FindResource(header ? "CellHead" : "Muted"), Margin = new Thickness(0, 3, 0, 3), VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrWhiteSpace(tooltip)) { lbl.ToolTip = tooltip; min.ToolTip = tooltip; }
        Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0);
        Grid.SetRow(min, row); Grid.SetColumn(min, 1);
        Grid.SetRow(nt, row); Grid.SetColumn(nt, 2);
        TimeTable.Children.Add(lbl); TimeTable.Children.Add(min); TimeTable.Children.Add(nt);
    }

    // ── Tabel 3 ─────────────────────────────────────────────────────────────

    private void FillIssues(FinalCheckContent content)
    {
        IssuesPanel.Children.Clear();
        _issueRows.Clear();
        var issues = content.Issues;
        TxtNoIssues.Text = T(TxtNoIssues.Text);
        TxtNoIssues.Visibility = issues.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        IssuesScroll.MinHeight = issues.Count == 0 ? 0 : IssuesMinHeight;
        UpdateIssuesHeight();
        var previouslyAcknowledged = content.State != null
            && string.Equals(content.State.SuppressKey, FinestSteelCalculator.Core.Services.FinalCheck.SuppressKey(content.Input), StringComparison.Ordinal)
            ? new HashSet<string>(content.State.AcknowledgedWarnings ?? new List<string>(), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        InfoIssues.ItemsSource = issues.Where(i => i.Level == FinalCheckLevel.Info).Select(i => i.Code + ": " + i.TextFor(content.Language)).ToList();
        ChkAllWarnings.Visibility = issues.Any(i => i.Level == FinalCheckLevel.Warning) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var issue in issues.Where(i => i.Level != FinalCheckLevel.Info))
        {
            var (badge, fg, bg, border) = issue.Level switch
            {
                FinalCheckLevel.Error => (T("VIGA"), "Theme.Foreground.DC2626", "Theme.Background.FEF2F2", "Theme.BorderBrush.FECACA"),
                FinalCheckLevel.Warning => (T("HOIATUS"), "Theme.Foreground.B45309", "Theme.Background.FFF7ED", "Theme.BorderBrush.FED7AA"),
                _ => (T("INFO"), "Theme.Foreground.64748B", "Theme.Background.F3F4F6", "Theme.BorderBrush.E5E7EB"),
            };
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 78 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 40 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var badgeText = new TextBlock { Text = badge, FontSize = 10.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
            badgeText.SetResourceReference(TextBlock.ForegroundProperty, fg);
            var code = new TextBlock { Text = issue.Code, FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            code.SetResourceReference(TextBlock.ForegroundProperty, fg);
            var message = new TextBlock { Text = FriendlyIssue(issue, content.Language), ToolTip = issue.TextFor(content.Language), FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            message.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Foreground.111827");
            Grid.SetColumn(badgeText, 0); Grid.SetColumn(code, 1); Grid.SetColumn(message, 2);
            grid.Children.Add(badgeText); grid.Children.Add(code); grid.Children.Add(message);
            CheckBox? box = null;
            if (issue.Level == FinalCheckLevel.Warning)
            {
                box = new CheckBox { Content = T("Olen kontrollinud"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 10, 0), FontSize = 12,
                    IsChecked = previouslyAcknowledged.Contains(issue.Code), ToolTip = T("Hoiatus nõuab linnukest enne kinnitamist.") };
                box.Checked += (_, _) => RefreshButtons();
                box.Unchecked += (_, _) => RefreshButtons();
                Grid.SetColumn(box, 3);
                grid.Children.Add(box);
            }
            else if (issue.Level == FinalCheckLevel.Error)
            {
                var blocks = new TextBlock { Text = T("blokeerib kinnituse"), FontSize = 11, FontStyle = FontStyles.Italic, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 10, 0) };
                blocks.SetResourceReference(TextBlock.ForegroundProperty, fg);
                Grid.SetColumn(blocks, 3);
                grid.Children.Add(blocks);
            }
            var rowBorder = new Border { Child = grid, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Padding = new Thickness(0, 7, 0, 7), Margin = new Thickness(0, 0, 0, 6) };
            rowBorder.SetResourceReference(Border.BackgroundProperty, bg);
            rowBorder.SetResourceReference(Border.BorderBrushProperty, border);
            IssuesPanel.Children.Add(rowBorder);
            _issueRows.Add((issue, box, rowBorder));
        }
    }

    /// <summary>Loend saab kuni poole sisualast (aga mitte alla <see cref="IssuesMinHeight"/>); lühem sisu võtab ainult oma kõrguse
    /// (Auto rida), ülejäänu jääb tabelitele 1–2, mis kerivad omaette.</summary>
    private void UpdateIssuesHeight()
    {
        double total = ContentGrid.ActualHeight;
        IssuesScroll.MaxHeight = double.IsFinite(total) && total > 0 ? Math.Max(IssuesMinHeight, Math.Floor(total * 0.5)) : double.PositiveInfinity;
    }

    private void ContentGrid_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateIssuesHeight();

    /// <summary>Kerib kontrollide loendi antud koodiga rea nähtavale (pärast paigutust).</summary>
    private void ScrollIssueIntoView(string code)
    {
        var row = _issueRows.FirstOrDefault(r => string.Equals(r.Issue.Code, code, StringComparison.OrdinalIgnoreCase)).Row;
        if (row == null) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => row.BringIntoView()));
    }

    // ── Nupud ────────────────────────────────────────────────────────────────

    private void RefreshButtons()
    {
        if (_content == null)
        {
            BtnConfirm.IsEnabled = false;
            BtnOverride.Visibility = Visibility.Collapsed;
            TxtStatus.Text = string.Empty;
            return;
        }
        var issues = _content.Issues;
        ChkAllWarnings.IsChecked = _issueRows.Where(r => r.Box != null).All(r => r.Box!.IsChecked == true);
        bool errors = FinalCheckPolicy.HasErrors(issues);
        bool onlyH9 = errors && issues.Where(i => i.Level == FinalCheckLevel.Error).All(i => string.Equals(i.Code, "H9", StringComparison.OrdinalIgnoreCase));
        bool warningsDone = issues.Where(i => i.Level == FinalCheckLevel.Warning).All(i => AcknowledgedCodes.Contains(i.Code, StringComparer.OrdinalIgnoreCase));
        BtnConfirm.IsEnabled = CanConfirm;
        BtnOverride.Visibility = onlyH9 ? Visibility.Visible : Visibility.Collapsed;
        BtnOverrideConfirm.IsEnabled = onlyH9 && warningsDone;
        TxtStatus.Text = errors
            ? (onlyH9 ? T("Blokeeriv impordiviga: paranda detail või kirjuta üle põhjendusega.") : T("Vead blokeerivad kinnituse: mine tagasi ja paranda."))
            : !warningsDone ? T("Märgi kõik hoiatused linnukesega „Olen kontrollinud”.") : string.Empty;
    }

    private void ChkAllWarnings_Click(object sender, RoutedEventArgs e)
    {
        bool check = ChkAllWarnings.IsChecked == true;
        foreach (var row in _issueRows) if (row.Box != null) row.Box.IsChecked = check;
        RefreshButtons();
    }

    private static string FriendlyIssue(FinalCheckIssue issue, string language)
    {
        if (language.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return issue.TextFor(language);
        string? summary = issue.Code switch
        {
            "H1" => "Ridade paksused erinevad valitud paksusest. Kontrolli kalkulatsiooni paksuse veergu.",
            "H4" => "Joonise algne paksus erineb kalkulatsiooni paksusest. Veendu, et hindad õiget paksust.",
            "H15" => "Materjali hind on sisestamata. Lisa hind Seaded → Materjalid all või kinnita, et arvutad ainult lõikekulu.",
            "H16" => null,
            _ => null
        };
        if (issue.Code == "H16")
        {
            var affected = SharedState.CalcRows.Where(r => issue.RowIds.Contains(r.Id)).ToList();
            string advice = string.Join("; ", affected.Select(r =>
            {
                var options = SharedState.GetAllSheetSizes().Select(SharedState.ParseSheetSizeOrZero)
                    .Where(s => (r.Width <= s.Width && r.Height <= s.Height) || (r.Height <= s.Width && r.Width <= s.Height))
                    .Where(s => SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId) is not { } machine
                        || MachineSheetPolicy.Fits(machine, s.Width, s.Height))
                    .OrderBy(s => s.Width * s.Height).ToList();
                return options.Count > 0 ? $"{r.Name}: proovi {options[0].Width:0} × {options[0].Height:0} mm lehte ja kontrolli äärvaru"
                    : $"{r.Name}: valitud masinale sobivat lehte ei leitud; kontrolli mõõte või vali suurema lauaga masin";
            }));
            return issue.TextFor(language) + (advice.Length > 0 ? "\nSoovitus: " + advice + "." : "");
        }
        if (summary == null) return issue.TextFor(language);
        string names = string.Join(", ", issue.RowIds.Take(5).Select(id =>
            SharedState.CalcRows.FirstOrDefault(r => r.Id == id)?.Name ?? "nimeta detail"));
        return summary + (issue.RowIds.Count > 0 ? $" Mõjutatud ridu: {issue.RowIds.Count}." : "")
            + (names.Length > 0 ? " Detailid: " + names + (issue.RowIds.Count > 5 ? " …" : "") : "")
            + " Täpne teade: vii hiir selle teksti peale.";
    }

    private void BtnConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (!CanConfirm) { RefreshButtons(); return; }
        Decision = new FinalCheckDecision(ChkSuppress.Visibility == Visibility.Visible && ChkSuppress.IsChecked == true, AcknowledgedCodes, null);
        Finish(true);
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        Decision = null;
        Finish(false);
    }

    /// <summary>Sulgeb dialoogi; aknata (Ui.Smoke, testid: pole ShowDialog-iga avatud) jääb ainult <see cref="Decision"/>.</summary>
    private void Finish(bool result)
    {
        try { DialogResult = result; }
        catch (InvalidOperationException) { if (IsLoaded) Close(); }
    }

    private void BtnOverride_Click(object sender, RoutedEventArgs e)
    {
        OverridePanel.Visibility = Visibility.Visible;
        RefreshButtons();
        ScrollIssueIntoView("H9");
        TxtOverrideReason.Focus();
    }

    private void BtnOverrideConfirm_Click(object sender, RoutedEventArgs e)
    {
        string reason = (TxtOverrideReason.Text ?? string.Empty).Trim();
        if (_content == null) return;
        var issues = _content.Issues;
        bool onlyH9 = issues.Any(i => i.Level == FinalCheckLevel.Error)
                      && issues.Where(i => i.Level == FinalCheckLevel.Error).All(i => string.Equals(i.Code, "H9", StringComparison.OrdinalIgnoreCase));
        bool warningsDone = issues.Where(i => i.Level == FinalCheckLevel.Warning).All(i => AcknowledgedCodes.Contains(i.Code, StringComparer.OrdinalIgnoreCase));
        if (!onlyH9 || !warningsDone) { RefreshButtons(); return; }
        if (reason.Length < 3)
        {
            TxtStatus.Text = T("Kirjuta põhjendus (vähemalt 3 märki).");
            TxtOverrideReason.Focus();
            return;
        }
        Decision = new FinalCheckDecision(ChkSuppress.Visibility == Visibility.Visible && ChkSuppress.IsChecked == true, AcknowledgedCodes, reason);
        Finish(true);
    }

    // ── Abimeetodid ─────────────────────────────────────────────────────────

    private static string Num(double v, string format = "0.###") => (double.IsFinite(v) ? v : 0).ToString(format, CultureInfo.InvariantCulture).Replace('.', ',');
    private static string Mm(double v) => Num(v) + " mm";

    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in LogicalDescendants(child)) yield return d;
        }
    }

    private static Brush? Brush(string key)
        => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Black;
}

/// <summary>Kasutaja otsus lõppkontrolli aknas: vaigistus, kontrollitud hoiatuste koodid, H9 ülekirjutuse põhjendus (null = tavaline kinnitus).</summary>
public sealed record FinalCheckDecision(bool SuppressUntilChange, IReadOnlyList<string> AcknowledgedCodes, string? OverrideReason);

/// <summary>Akna sisu: sisend, leiud, senine olek, režiim, töö koguaeg, materjaligrupid, vana projekti lõikeaja muutus, keel.</summary>
public sealed class FinalCheckContent
{
    public FinalCheckInput Input { get; init; } = new();
    public IReadOnlyList<FinalCheckIssue> Issues { get; init; } = Array.Empty<FinalCheckIssue>();
    public FinalCheckState? State { get; init; }
    public FinalCheckMode Mode { get; init; }
    public JobTimeBreakdown? Job { get; init; }
    public IReadOnlyList<FinalCheckInputBuilder.MaterialGroupSummary> Groups { get; init; } = Array.Empty<FinalCheckInputBuilder.MaterialGroupSummary>();
    public ProjectCutTimeChange? CutTimeChange { get; init; }
    public string Language { get; init; } = "et";

    /// <summary>Sisu praegusest olekust (read <see cref="SharedState.CalcRows"/>, nest <see cref="SharedState.NestSheets"/>).</summary>
    public static FinalCheckContent Create(FinalCheckInput input, IReadOnlyList<FinalCheckIssue> issues, FinalCheckState? state, FinalCheckMode mode,
        JobTimeBreakdown? job, ProjectCutTimeChange? cutTimeChange)
    {
        ArgumentNullException.ThrowIfNull(input);
        bool english = (input.Language ?? "et").StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var rows = SharedState.CalcRows.ToList();
        var sheets = SharedState.NestSheets;
        return new FinalCheckContent
        {
            Input = input,
            Issues = issues ?? Array.Empty<FinalCheckIssue>(),
            State = state,
            Mode = mode,
            Job = job,
            Groups = FinalCheckInputBuilder.MaterialGroups(input, rows, job, JobTimeService.NestMatches(sheets, rows) ? sheets : sheets.Any(s => s.PlacedParts.Count > 0) ? sheets : null, english),
            CutTimeChange = cutTimeChange,
            Language = input.Language ?? "et",
        };
    }
}
