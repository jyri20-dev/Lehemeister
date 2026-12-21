using FinestSteelCalculator.App.Wpf.Common;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Korrastaja kausta import (paksused automaatselt): pärast seda, kui iga paksus on saanud oma partii, küsitakse ühes aknas igale paksusele
/// lehe mõõdud (kuni kolm lehte). Iga rida on üks partii; formaadid pakutakse selle partii pingi järgi, mõõdu võib ka käsitsi kirjutada
/// („3000x1500”). Teine ja kolmas leht on vabatahtlikud.
/// </summary>
internal static class SheetSizesByThicknessDialog
{
    /// <summary>Üks partii aknas: pealkiri (paksus · materjal · pink), detailide arv, pink (lehe mahu kontroll) ja praegused lehed („3000x1500”).</summary>
    public sealed record Item(string Title, int PartCount, MachineConfig? Machine, IReadOnlyList<string> CurrentSizes);

    /// <summary>Tagastab iga rea kohta 1–3 lehte (pikkus ≥ laius) või null, kui kasutaja loobus.</summary>
    public static IReadOnlyList<IReadOnlyList<(double Length, double Width)>>? Ask(Window? owner, IReadOnlyList<Item> items)
    {
        string L(string et, string en) => DialogKit.L(et, en);
        var win = DialogKit.NewWindow(owner, L("Lehe mõõdud paksuste kaupa", "Sheet sizes by thickness"), 760);
        var root = new StackPanel { Margin = new Thickness(16) };
        var hint = new TextBlock
        {
            Text = L("Iga paksus on oma partii. Vali igale paksusele leht(ed), millelt see lõigatakse. Teine ja kolmas leht on vabatahtlikud (jäta tühjaks, kui ei kasuta).",
                "Every thickness is its own batch. Choose the sheet(s) it is cut from. The second and third sheets are optional (leave empty if unused)."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
        root.Children.Add(hint);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 220 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int c = 0; c < 3; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void Header(string text, int column)
        {
            var t = DialogKit.Label(text, 0);
            Grid.SetColumn(t, column); Grid.SetRow(t, 0);
            grid.Children.Add(t);
        }
        Header(L("PAKSUS · MATERJAL · PINK", "THICKNESS · MATERIAL · MACHINE"), 0);
        Header(L("DETAILE", "PARTS"), 1);
        Header(L("LEHT 1", "SHEET 1"), 2);
        Header(L("LEHT 2 (valikuline)", "SHEET 2 (optional)"), 3);
        Header(L("LEHT 3 (valikuline)", "SHEET 3 (optional)"), 4);

        var combos = new List<ComboBox[]>();
        for (int r = 0; r < items.Count; r++)
        {
            var item = items[r];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            int row = r + 1;
            var title = new TextBlock { Text = item.Title, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 8, 4), FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.TextBrush");
            Grid.SetRow(title, row); Grid.SetColumn(title, 0); grid.Children.Add(title);
            var count = new TextBlock { Text = item.PartCount.ToString(CultureInfo.CurrentCulture), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
            count.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");
            Grid.SetRow(count, row); Grid.SetColumn(count, 1); grid.Children.Add(count);

            var formats = NestPage.SheetFormatsFor(item.Machine).Select(f => $"{f.Length:0}x{f.Width:0}").ToList();
            var rowCombos = new ComboBox[3];
            for (int c = 0; c < 3; c++)
            {
                var combo = new ComboBox { IsEditable = true, Height = 28, Margin = new Thickness(0, 4, 6, 4) };
                if (c > 0) combo.Items.Add(string.Empty);
                foreach (var f in formats) combo.Items.Add(f);
                combo.Text = c < item.CurrentSizes.Count ? item.CurrentSizes[c] : string.Empty;
                Grid.SetRow(combo, row); Grid.SetColumn(combo, 2 + c); grid.Children.Add(combo);
                rowCombos[c] = combo;
            }
            combos.Add(rowCombos);
        }
        var scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 420, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        root.Children.Add(scroll);

        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }.Fg("Theme.Named.DangerBrush");   // Jüri 03.11: teema võti, mitte Crimson
        root.Children.Add(error);

        var buttons = DialogKit.Buttons(out var ok, out var cancel);
        var copy = new Button { Content = L("Kopeeri esimene rida kõigile", "Copy the first row to all"), Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) =>
        {
            if (combos.Count < 2) return;
            for (int r = 1; r < combos.Count; r++)
                for (int c = 0; c < 3; c++) combos[r][c].Text = combos[0][c].Text;
        };
        buttons.Children.Insert(0, copy);
        root.Children.Add(buttons);

        IReadOnlyList<IReadOnlyList<(double Length, double Width)>>? result = null;
        ok.Click += (_, _) =>
        {
            var parsed = new List<IReadOnlyList<(double Length, double Width)>>();
            for (int r = 0; r < items.Count; r++)
            {
                var sizes = new List<(double Length, double Width)>();
                for (int c = 0; c < 3; c++)
                {
                    string text = combos[r][c].Text.Trim();
                    if (text.Length == 0)
                    {
                        if (c == 0) { error.Text = L($"{items[r].Title}: lehe 1 mõõt puudub.", $"{items[r].Title}: sheet 1 is missing."); return; }
                        continue;
                    }
                    if (!SharedState.TryParseSheetSize(text, out double a, out double b))
                    {
                        error.Text = L($"{items[r].Title}: „{text}” ei ole lehe mõõt. Kirjuta kujul 3000x1500 (pikkus x laius mm).",
                            $"{items[r].Title}: “{text}” is not a sheet size. Write it as 3000x1500 (length x width in mm).");
                        return;
                    }
                    double length = Math.Max(a, b), width = Math.Min(a, b);
                    if (items[r].Machine is { } machine && !MachineSheetPolicy.Fits(machine, length, width))
                    {
                        var bed = MachineSheetPolicy.Bed(machine);
                        error.Text = L($"{items[r].Title}: leht {length:0}×{width:0} mm ei mahu masinale „{machine.Name}” (tööala {bed.Width:0}×{bed.Height:0} mm).",
                            $"{items[r].Title}: sheet {length:0}×{width:0} mm does not fit “{machine.Name}” (work area {bed.Width:0}×{bed.Height:0} mm).");
                        return;
                    }
                    if (sizes.Contains((length, width))) continue;
                    sizes.Add((length, width));
                }
                parsed.Add(sizes);
            }
            result = parsed;
            win.DialogResult = true;
        };
        win.Content = root;
        return win.ShowDialog() == true ? result : null;
    }
}
