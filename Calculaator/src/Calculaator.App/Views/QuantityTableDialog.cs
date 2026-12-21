using FinestSteelCalculator.App.Wpf.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Koguste tabeli eelvaade (Jüri 27.10): millised tabeli read sobitusid milliste detailidega ja mis kogus tuleb; sobitamata read ja
/// detailid on eraldi näha. „Rakenda” täidab kogused, „Loobu” ei muuda midagi.</summary>
internal static class QuantityTableDialog
{
    private sealed class Line
    {
        public string Detail { get; init; } = "";
        public string Group { get; init; } = "";
        public string TableName { get; init; } = "";
        public string Current { get; init; } = "";
        public string New { get; init; } = "";
        public string Thickness { get; init; } = "";
        public string How { get; init; } = "";
    }

    /// <summary><paramref name="groupOf"/> (kiri v2, kogu töö tabel): partii nimi eelvaate veerus „Partii”; <paramref name="warning"/> – hoiatus
    /// päise all (nt sama nimi mitmes partiis).</summary>
    public static bool Show<T>(Window? owner, QuantityTable.Result<T> result, Func<T, int?> currentQuantity, Func<T, string> nameOf,
        Func<T, string>? groupOf = null, string? warning = null) where T : class
    {
        string L(string et, string en) => DialogKit.L(et, en);
        var win = DialogKit.NewWindow(owner, L("Kogused tabelist", "Quantities from a table"), 760);
        win.MinHeight = 320;
        var root = new DockPanel { Margin = new Thickness(16) };

        var head = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        head.Inlines.Add(new System.Windows.Documents.Run(result.Source) { FontWeight = FontWeights.SemiBold });
        head.Inlines.Add(L($": tabelis {result.Rows.Count} rida, sobitus {result.Matches.Count} detailiga.",
            $": {result.Rows.Count} rows in the table, {result.Matches.Count} matched parts."));
        if (result.Rows.Any(r => r.ThicknessMm != null))
            head.Inlines.Add(L(" Tabelis on ka paksus: see pannakse detaili oma paksuseks ja erinevad paksused jagatakse partiideks.",
                " The table also has a thickness: it becomes the part's own thickness and different thicknesses are split into batches."));
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        if (!string.IsNullOrWhiteSpace(warning))
        {
            var warn = Wrapped(warning, "Theme.Foreground.B45309");
            warn.MaxHeight = 120; warn.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(warn, Dock.Top);
            root.Children.Add(warn);
        }

        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        if (result.UnmatchedRows.Count > 0)
        {
            bottom.Children.Add(DialogKit.Label(L($"Tabeli read, millele detaili ei leitud ({result.UnmatchedRows.Count})", $"Table rows without a part ({result.UnmatchedRows.Count})")));
            bottom.Children.Add(Wrapped(string.Join(" · ", result.UnmatchedRows.Select(r => $"{r.Name} ({r.Quantity})")), "Theme.Foreground.B45309"));
        }
        if (result.UnmatchedTargets.Count > 0)
        {
            bottom.Children.Add(DialogKit.Label(L($"Detailid, mida tabelis ei ole ({result.UnmatchedTargets.Count}) – kogus jääb samaks", $"Parts not in the table ({result.UnmatchedTargets.Count}) – quantity unchanged")));
            bottom.Children.Add(Wrapped(string.Join(" · ", result.UnmatchedTargets.Select(nameOf)), "Theme.Named.MutedBrush"));
        }
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 8, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        hint.Text = L("Sobitus: täpne nimi (ilma laiendi ja koguse tähiseta), siis ühene eesliide või sisaldumine. Kahtlane nimi jääb sobitamata – paranda tabelis või sisesta kogus käsitsi.",
            "Matching: exact name (without extension and quantity suffix), then a unique prefix or containment. Ambiguous names stay unmatched – fix the table or enter the quantity by hand.");
        bottom.Children.Add(hint);
        bottom.Children.Add(DialogKit.Buttons(out var ok, out _, L("Rakenda kogused", "Apply quantities")));
        ok.IsEnabled = result.Matches.Count > 0;
        root.Children.Add(bottom);

        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            MinHeight = 160, MaxHeight = 420, SelectionMode = DataGridSelectionMode.Single,
            ItemsSource = result.Matches.Select(m => new Line
            {
                Detail = m.TargetName, TableName = $"{m.Row.Name}  (rida {m.Row.Line})",
                Current = currentQuantity(m.Target)?.ToString() ?? "—", New = m.Row.Quantity.ToString(), How = m.How,
                Thickness = m.Row.ThicknessMm is double t ? $"{t:0.##} mm" : "",
                Group = groupOf?.Invoke(m.Target) ?? "",
            }).ToList(),
        };
        bool hasThickness = result.Rows.Any(r => r.ThicknessMm != null);
        grid.Columns.Add(new DataGridTextColumn { Header = L("Detail", "Part"), Binding = new Binding(nameof(Line.Detail)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        if (groupOf != null) grid.Columns.Add(new DataGridTextColumn { Header = L("Partii", "Batch"), Binding = new Binding(nameof(Line.Group)), Width = new DataGridLength(1.3, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Tabelis", "In table"), Binding = new Binding(nameof(Line.TableName)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Kogus praegu", "Quantity now"), Binding = new Binding(nameof(Line.Current)), Width = 90 });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Uus kogus", "New quantity"), Binding = new Binding(nameof(Line.New)), Width = 90 });
        if (hasThickness) grid.Columns.Add(new DataGridTextColumn { Header = L("Paksus", "Thickness"), Binding = new Binding(nameof(Line.Thickness)), Width = 80 });
        grid.Columns.Add(new DataGridTextColumn { Header = L("Sobitus", "Match"), Binding = new Binding(nameof(Line.How)), Width = 90 });
        root.Children.Add(grid);

        bool apply = false;
        ok.Click += (_, _) => { apply = true; win.DialogResult = true; };
        win.Content = root;
        win.ShowDialog();
        return apply;
    }

    private static TextBlock Wrapped(string text, string brushKey)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, MaxHeight = 80 };
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }
}
