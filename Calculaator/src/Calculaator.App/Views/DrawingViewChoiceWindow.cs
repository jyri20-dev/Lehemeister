using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using WpfPath = System.Windows.Shapes.Path;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>2.7.27 (rühm dwg, Jüri 08.10): what a candidate view looks like and says, shared by the picker of the batch cleaner and the view list of the
/// single cleaner: an outline thumbnail, the size as drawn, the real size at the scale of that view, the dimensions and holes it has, and the whole sheet
/// with the candidates numbered.</summary>
internal static class DrawingViewVisuals
{
    private static string T(string text) => UiLanguage.Translate(text, SharedState.Settings?.Language);
    // Jüri 03.11: joonised on valge paber mõlemas teemas (originaal on paber); paberil tumedad toonid – DarkOrange (2,3:1) ja LightGray (1,5:1)
    // olid valgel halvasti loetavad. Paber, jooned ja numbrid ei sõltu teemast, nii et need on loetavad ka tumedas aknas.
    internal static readonly Brush Paper = Common.ThemeInk.Frozen(0xFF, 0xFF, 0xFF), PaperInk = Common.ThemeInk.Frozen(0x11, 0x18, 0x27),
        PaperOk = Common.ThemeInk.Frozen(0x15, 0x80, 0x3D), PaperWarn = Common.ThemeInk.Frozen(0xB4, 0x53, 0x09),
        PaperMuted = Common.ThemeInk.Frozen(0x4B, 0x55, 0x63), PaperLine = Common.ThemeInk.Frozen(0x80, 0x8B, 0x99);
    private static string N(double value, string format = "0.#") => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>Real size and scale of a candidate in words: "150 × 45 mm (×1)" when its own dimensions say so, "75 × 22.5 mm (assumed ×1, the view has no dimensions)"
    /// when nothing measures it and the file's unit is millimetres, otherwise that the scale is unknown.</summary>
    public static string RealSize(ViewCandidate view) => view.ScaleFactor > 0
        ? $"{N(view.RealWidth)} × {N(view.RealHeight)} mm (×{N(view.ScaleFactor, "0.####")})"
        : view.ScaleAssumed
            ? $"{N(view.DrawnWidth)} × {N(view.DrawnHeight)} mm ({T("eeldatud ×1, vaatel pole mõõte")})"
            : T("mõõtkava teadmata");

    private static (double Scale, double OffsetX, double OffsetY) Fit(double minX, double maxY, double width, double height, double targetWidth, double targetHeight, double margin)
    {
        double scale = Math.Min(Math.Max(targetWidth - 2 * margin, 1) / Math.Max(width, 1e-9), Math.Max(targetHeight - 2 * margin, 1) / Math.Max(height, 1e-9));
        // the centred drawing; the y axis of a drawing grows upwards, the screen's downwards
        return (scale, margin + (targetWidth - 2 * margin - width * scale) / 2 - minX * scale, margin + (targetHeight - 2 * margin - height * scale) / 2 + maxY * scale);
    }

    private static WpfPath Outline(PreparedContour contour, Func<Point2D, Point> at, Brush stroke, double thickness)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(at(contour.Points[0]), false, true);
            foreach (var p in contour.Points.Skip(1)) context.LineTo(at(p), true, false);
        }
        geometry.Freeze();
        return new WpfPath { Data = geometry, Stroke = stroke, StrokeThickness = thickness };
    }

    /// <summary>The outline of the view and its holes, dark on white, scaled into the given box.</summary>
    public static Border Thumbnail(PreparedDrawing drawing, ViewCandidate view, double width, double height)
    {
        var canvas = new Canvas { Width = width, Height = height, Background = Paper, ClipToBounds = true };
        var ids = view.SelectedIds.ToHashSet();
        var contours = drawing.Contours.Where(c => ids.Contains(c.Id) && c.Points.Count >= 3).ToList();
        if (contours.Count > 0)
        {
            var outer = contours.FirstOrDefault(c => c.Id == view.ContourId) ?? contours[0];
            double minX = outer.Points.Min(p => p.X), maxY = outer.Points.Max(p => p.Y);
            var (scale, ox, oy) = Fit(minX, maxY, Math.Max(view.DrawnWidth, 1e-9), Math.Max(view.DrawnHeight, 1e-9), width, height, 4);
            Point At(Point2D p) => new(ox + p.X * scale, oy - p.Y * scale);
            foreach (var c in contours) canvas.Children.Add(Outline(c, At, c == outer ? PaperOk : PaperInk, c == outer ? 1.6 : 1));
        }
        return new Border { Child = canvas, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Width = width + 2, Height = height + 2, SnapsToDevicePixels = true };
    }

    private static FrameworkElement Pair(string label, string value)
    {
        var panel = new WrapPanel();
        panel.Children.Add(new TextBlock { Text = label, Opacity = .75, Margin = new Thickness(0, 0, 4, 0) });
        panel.Children.Add(new TextBlock { Text = value, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });   // a long value (an assumed scale with its reason) wraps instead of being cut off
        return panel;
    }

    /// <summary>The card of one candidate: thumbnail and facts side by side. <paramref name="wide"/> is the picker (large thumbnail, one fact per line, the drawn size too);
    /// otherwise the narrow list of the single cleaner (small thumbnail, the counts share a line, the drawn size is in the tooltip).</summary>
    public static FrameworkElement Card(PreparedDrawing drawing, ViewCandidate view, bool wide)
    {
        var facts = new StackPanel { Margin = new Thickness(wide ? 10 : 6, 0, 0, 0) };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock { Text = T("Vaade"), FontWeight = FontWeights.Bold });
        header.Children.Add(new TextBlock { Text = " " + (view.Index + 1), FontWeight = FontWeights.Bold });
        if (view.Recommended)
        {
            header.Children.Add(new TextBlock { Text = " · ", Opacity = .75 });
            header.Children.Add(new TextBlock { Text = T("soovitus"), Opacity = .75 });
        }
        facts.Children.Add(header);
        if (wide) facts.Children.Add(Pair(T("Joonistatud:"), $"{N(view.DrawnWidth)} × {N(view.DrawnHeight)}"));
        facts.Children.Add(Pair(T("Päris suurus:"), RealSize(view)));
        string dimensions = view.Dimensions.ToString(CultureInfo.InvariantCulture), holes = view.Holes.ToString(CultureInfo.InvariantCulture), contour = "#" + (view.ContourId + 1);
        if (wide)
        {
            facts.Children.Add(Pair(T("Mõõte:"), dimensions));
            facts.Children.Add(Pair(T("Auke:"), holes));
            facts.Children.Add(Pair(T("Kontuur:"), contour));
        }
        else
        {
            // the narrow list of the single cleaner: the three counts share the lines
            var counts = new WrapPanel();
            foreach (var pair in new[] { Pair(T("Mõõte:"), dimensions), Pair(T("Auke:"), holes), Pair(T("Kontuur:"), contour) }) { pair.Margin = new Thickness(0, 0, 8, 0); counts.Children.Add(pair); }
            facts.Children.Add(counts);
        }
        var thumbnail = Thumbnail(drawing, view, wide ? 150 : 76, wide ? 90 : 48);
        thumbnail.HorizontalAlignment = HorizontalAlignment.Left; thumbnail.VerticalAlignment = VerticalAlignment.Top;
        // a grid, not a horizontal stack: the facts get the width that is left and wrap inside it (the list of the single cleaner is 300 px wide)
        var row = new Grid();
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(facts, 1);
        row.Children.Add(thumbnail); row.Children.Add(facts);
        var card = new Border { Child = row, Padding = new Thickness(wide ? 6 : 3), Tag = view, ToolTip = $"{T("Joonistatud:")} {N(view.DrawnWidth)} × {N(view.DrawnHeight)}" };
        if (!wide) System.Windows.Documents.TextElement.SetFontSize(card, 11.5);
        return card;
    }

    /// <summary>The whole drawing as lines: the candidates numbered and, when given, one of them in green. Redrawn to fit the canvas whenever it is called.</summary>
    public static void Overview(Canvas canvas, PreparedDrawing drawing, ViewCandidate? highlight)
    {
        canvas.Children.Clear();
        var all = drawing.Contours.Where(c => c.Points.Count >= 3).ToList();
        if (all.Count == 0 || canvas.ActualWidth < 20 || canvas.ActualHeight < 20) return;
        double minX = all.Min(c => c.Points.Min(p => p.X)), maxX = all.Max(c => c.Points.Max(p => p.X));
        double minY = all.Min(c => c.Points.Min(p => p.Y)), maxY = all.Max(c => c.Points.Max(p => p.Y));
        var (scale, ox, oy) = Fit(minX, maxY, maxX - minX, maxY - minY, canvas.ActualWidth, canvas.ActualHeight, 16);
        Point At(Point2D p) => new(ox + p.X * scale, oy - p.Y * scale);
        var candidates = drawing.ViewCandidates.ToDictionary(v => v.ContourId);
        var chosen = highlight == null ? new HashSet<int>() : highlight.SelectedIds.ToHashSet();
        foreach (var c in all.OrderBy(c => chosen.Contains(c.Id)))
        {
            bool isCandidate = candidates.ContainsKey(c.Id), isChosen = chosen.Contains(c.Id);
            canvas.Children.Add(Outline(c, At, isChosen ? PaperOk : isCandidate ? PaperMuted : PaperLine, isChosen ? 2.2 : isCandidate ? 1.4 : 1));
        }
        foreach (var view in drawing.ViewCandidates)
        {
            var outer = all.FirstOrDefault(c => c.Id == view.ContourId);
            if (outer == null) continue;
            var corner = At(new Point2D(outer.Points.Min(p => p.X), outer.Points.Max(p => p.Y)));
            bool isChosen = highlight == view;
            var label = new TextBlock { Text = (view.Index + 1).ToString(CultureInfo.InvariantCulture), FontSize = 18, FontWeight = FontWeights.Bold, Foreground = isChosen ? PaperOk : PaperWarn, Background = Paper, Padding = new Thickness(4, 0, 4, 0) };
            Canvas.SetLeft(label, corner.X + 4); Canvas.SetTop(label, corner.Y + 4);
            canvas.Children.Add(label);
        }
    }
}

/// <summary>The picker of the batch cleaner (Jüri 08.10): a drawing with several similar views comes out of the table, and the operator chooses the view
/// here. Every candidate has a thumbnail, its size as drawn and at its own scale, its dimensions and holes; the sheet beside the list shows where the
/// views are. Nothing is chosen until "Kinnita see vaade": the button is the confirmation, <see cref="ChosenIndex"/> is -1 otherwise.</summary>
public sealed class DrawingViewChoiceWindow : Window
{
    private readonly PreparedDrawing drawing;
    private readonly ListBox list = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };   // (no horizontal scrolling: the cards wrap inside the width of the list)
    private readonly Canvas overview = new() { Background = DrawingViewVisuals.Paper };
    private readonly TextBlock info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button confirm = new() { Content = "Kinnita see vaade", IsEnabled = false, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button cancel = new() { Content = "Tühista", Padding = new Thickness(14, 7, 14, 7) };

    /// <summary>The index of the confirmed view in <see cref="PreparedDrawing.ViewCandidates"/>; -1 while nothing is confirmed.</summary>
    public int ChosenIndex { get; private set; } = -1;

    public DrawingViewChoiceWindow(PreparedDrawing drawing, string fileName)
    {
        this.drawing = drawing;
        Title = UiLanguage.Translate("Vali vaade", SharedState.Settings?.Language) + " – " + fileName;
        Width = 1040; Height = 660; MinWidth = 760; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Theme.Named.BgBrush"); SetResourceReference(ForegroundProperty, "Theme.Named.TextBrush");
        var root = new DockPanel { Margin = new Thickness(16) }; Content = root;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(new TextBlock { Text = "Vali lõigatav vaade", FontSize = 22, FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock { Text = "Joonisel on mitu sarnast mõõdetud vaadet ja programm ei tea, milline neist on lõigatav detail. Vali vaade loendist: valik määrab detaili kontuurid ja suuruse, mõõtkava arvutatakse valitud vaate enda mõõtudest. Kuni valikuta faili kasutada ei saa.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) });
        var bottom = new StackPanel(); DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; buttons.Children.Add(confirm); buttons.Children.Add(cancel);
        bottom.Children.Add(info); bottom.Children.Add(buttons);
        var grid = new Grid(); grid.ColumnDefinitions.Add(new() { Width = new GridLength(400) }); grid.ColumnDefinitions.Add(new()); root.Children.Add(grid);
        foreach (var view in drawing.ViewCandidates) list.Items.Add(new ListBoxItem { Content = DrawingViewVisuals.Card(drawing, view, wide: true), HorizontalContentAlignment = HorizontalAlignment.Stretch });
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        grid.Children.Add(list);
        var sheet = new Border { Child = overview, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(sheet, 1); grid.Children.Add(sheet);
        list.SelectionChanged += (_, _) => ShowSelected();
        overview.SizeChanged += (_, _) => Redraw();
        confirm.Click += (_, _) => Accept(); cancel.Click += (_, _) => Cancel();
        // a file whose view was chosen before opens on that choice; otherwise nothing is selected, so that the confirmation is an act of the operator
        if (drawing.ViewChosenByOperator && drawing.ActiveView >= 0 && drawing.ActiveView < list.Items.Count) list.SelectedIndex = drawing.ActiveView;
        ShowSelected();
    }

    private ViewCandidate? Selected => list.SelectedIndex >= 0 && list.SelectedIndex < drawing.ViewCandidates.Count ? drawing.ViewCandidates[list.SelectedIndex] : null;

    private void Redraw() => DrawingViewVisuals.Overview(overview, drawing, Selected);

    private void ShowSelected()
    {
        var view = Selected;
        confirm.IsEnabled = view != null;
        string T(string text) => UiLanguage.Translate(text, SharedState.Settings?.Language);
        info.Text = view == null
            ? T("Vali loendist vaade; joonisel on need numbritega (1, 2, …).")
            : $"{T("Valitud vaade")} {view.Index + 1}: {DrawingViewVisuals.RealSize(view)}. {view.Scale?.Message}";
        Redraw();
    }

    /// <summary>"Kinnita see vaade": the view of the list is the operator's choice. Works without a dialog (the tests click the button of a window that is not shown).</summary>
    private void Accept()
    {
        if (Selected == null) return;
        ChosenIndex = list.SelectedIndex;
        Finish(true);
    }

    private void Cancel() { ChosenIndex = -1; Finish(false); }

    private void Finish(bool result)
    {
        try { DialogResult = result; }
        catch (InvalidOperationException) { Close(); }   // not shown with ShowDialog
    }
}
