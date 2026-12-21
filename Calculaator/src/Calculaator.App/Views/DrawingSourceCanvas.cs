using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>A display-only source object. Reference markers are selectable but never become cut geometry.</summary>
public sealed class DrawingCanvasItem
{
    public string Id { get; init; } = "";
    public IReadOnlyList<Point2D> Points { get; init; } = Array.Empty<Point2D>();
    public bool Closed { get; init; }
    public int Rgb { get; init; }
    public string Label { get; init; } = "";
    public bool IsReference { get; init; }
}

/// <summary>
/// Source geometry in drawing coordinates (Y up). Selection and the work area never edit the geometry.
/// Hosts can link two views by forwarding ViewChanged to SetView and HoverChanged to SetHover.
/// </summary>
public sealed class DrawingSourceCanvas : FrameworkElement
{
    const double MinimumZoom = 1e-6;
    const double MaximumZoom = 1e6;
    const double FitPadding = 24;
    static readonly Brush SelectionBrush = FrozenBrush(0x2563EB);
    static readonly Brush HoverBrush = FrozenBrush(0xD97706);
    static readonly Brush UnderlayBrush = FrozenBrush(0x343A40);
    static readonly Brush WorkAreaBrush = FrozenBrush(0x2563EB, 25);
    readonly List<Entry> entries = new();
    IReadOnlyList<DrawingCanvasItem> items = Array.Empty<DrawingCanvasItem>();
    IReadOnlyList<string> hoveredIds = Array.Empty<string>();
    double zoom = 1;
    Vector pan;
    Rect? workArea;
    bool workAreaMode;
    bool fitPending;
    Point? panStart;
    Vector panAtStart;
    Point? marqueeStart;
    Rect? marquee;
    string? lastPickedId;

    sealed record Entry(DrawingCanvasItem Item, Rect Bounds, Geometry? Geometry, Brush Brush, bool NeedsUnderlay);

    public DrawingSourceCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = Cursors.Cross;
        AutomationProperties.SetName(this, "Drawing source canvas");
    }

    public IReadOnlyList<DrawingCanvasItem> Items => items;
    public HashSet<string> SelectedIds { get; } = new(StringComparer.Ordinal);
    public IReadOnlyList<string> HoveredIds => hoveredIds;
    public double Zoom => zoom;
    public Vector Pan => pan;
    public event EventHandler? SelectionChanged;
    public event EventHandler? HoverChanged;
    public event EventHandler? ViewChanged;
    public event EventHandler? WorkAreaChanged;

    /// <summary>A drawing-coordinate selection aid; it never clips or changes source objects.</summary>
    public Rect? WorkArea
    {
        get => workArea;
        set
        {
            if (value is Rect rect && (rect.IsEmpty || !Finite(rect.X) || !Finite(rect.Y) || !Finite(rect.Width) || !Finite(rect.Height)))
                throw new ArgumentException("The work area must be a finite rectangle.", nameof(value));
            if (workArea == value) return;
            workArea = value;
            InvalidateVisual();
            WorkAreaChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>When armed, a left drag sets WorkArea instead of changing object selection.</summary>
    public bool WorkAreaMode
    {
        get => workAreaMode;
        set
        {
            if (workAreaMode == value) return;
            workAreaMode = value;
            CancelMarquee();
            Cursor = value ? Cursors.Cross : Cursors.Arrow;
        }
    }

    public void SetItems(IEnumerable<DrawingCanvasItem> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var snapshot = source.Select(item => new DrawingCanvasItem
        {
            Id = item.Id,
            Points = item.Points.ToArray(),
            Closed = item.Closed,
            Rgb = item.Rgb & 0xFFFFFF,
            Label = item.Label,
            IsReference = item.IsReference
        }).ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in snapshot)
            if (string.IsNullOrEmpty(item.Id) || !ids.Add(item.Id))
                throw new ArgumentException("Every canvas object needs a unique nonempty source ID.", nameof(source));

        lastPickedId = null;
        entries.Clear();
        items = snapshot;
        foreach (var item in snapshot)
        {
            // Invalid source coordinates must not create a new segment across a missing point.
            if (item.Points.Count == 0 || item.Points.Any(p => !Finite(p.X) || !Finite(p.Y))) continue;
            var bounds = Bounds(item.Points);
            var color = Color.FromRgb((byte)(item.Rgb >> 16), (byte)(item.Rgb >> 8), (byte)item.Rgb);
            entries.Add(new Entry(item, bounds, item.IsReference ? null : Path(item), FrozenBrush(item.Rgb),
                color.R * .2126 + color.G * .7152 + color.B * .0722 > 180));
        }
        SetSelection(SelectedIds.ToArray());
        SetHover(Array.Empty<string>());
        if (fitPending) Fit();
        InvalidateVisual();
    }

    /// <summary>Use this method after list selection changes so both views receive one notification.</summary>
    public void SetSelection(IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var available = items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var next = ids.Where(available.Contains).ToHashSet(StringComparer.Ordinal);
        if (SelectedIds.SetEquals(next)) return;
        lastPickedId = null;
        SelectedIds.Clear();
        SelectedIds.UnionWith(next);
        InvalidateVisual();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearSelection() { lastPickedId = null; SetSelection(Array.Empty<string>()); }
    public void SelectAll() => SetSelection(items.Select(item => item.Id));

    public void SetHover(IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var available = items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var next = ids.Where(available.Contains).Distinct(StringComparer.Ordinal).ToArray();
        if (hoveredIds.SequenceEqual(next)) return;
        hoveredIds = next;
        ToolTip = next.Length == 0 ? null : string.Join(Environment.NewLine,
            next.Take(8).Select(id => items.First(item => item.Id == id)).Select(item => string.IsNullOrEmpty(item.Label) ? item.Id : item.Label));
        InvalidateVisual();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetView(double newZoom, Vector newPan)
    {
        if (!Finite(newZoom) || newZoom <= 0) throw new ArgumentOutOfRangeException(nameof(newZoom));
        if (!Finite(newPan.X) || !Finite(newPan.Y)) throw new ArgumentOutOfRangeException(nameof(newPan));
        newZoom = Math.Clamp(newZoom, MinimumZoom, MaximumZoom);
        if (zoom == newZoom && pan == newPan) return;
        zoom = newZoom;
        pan = newPan;
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public Point DrawingToScreen(Point2D point) => new(point.X * zoom + pan.X, -point.Y * zoom + pan.Y);
    public Point2D ScreenToDrawing(Point point) => new((point.X - pan.X) / zoom, (pan.Y - point.Y) / zoom);

    public void ZoomAt(Point screen, double factor)
    {
        if (!Finite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        var anchor = ScreenToDrawing(screen);
        double nextZoom = Math.Clamp(zoom * factor, MinimumZoom, MaximumZoom);
        SetView(nextZoom, new Vector(screen.X - anchor.X * nextZoom, screen.Y + anchor.Y * nextZoom));
    }

    public void Fit()
    {
        if (ActualWidth <= 2 * FitPadding || ActualHeight <= 2 * FitPadding)
        {
            fitPending = true;
            return;
        }
        fitPending = false;
        if (entries.Count == 0) { SetView(1, new Vector(ActualWidth / 2, ActualHeight / 2)); return; }
        var bounds = Rect.Empty;
        foreach (var entry in entries) bounds.Union(entry.Bounds);
        double fittedZoom = Math.Min((ActualWidth - 2 * FitPadding) / Math.Max(bounds.Width, 1),
            (ActualHeight - 2 * FitPadding) / Math.Max(bounds.Height, 1));
        fittedZoom = Math.Clamp(fittedZoom, MinimumZoom, MaximumZoom);
        SetView(fittedZoom, new Vector(ActualWidth / 2 - (bounds.X + bounds.Width / 2) * fittedZoom,
            ActualHeight / 2 + (bounds.Y + bounds.Height / 2) * fittedZoom));
    }

    /// <summary>Returns every nearby stroke, closest first and stable source order for coincident strokes.</summary>
    public IReadOnlyList<string> HitTestIds(Point screen, double radius = 6)
    {
        if (!Finite(screen.X) || !Finite(screen.Y) || !Finite(radius) || radius < 0) return Array.Empty<string>();
        var point = ScreenToDrawing(screen);
        double tolerance = radius / zoom;
        var hits = new List<(string Id, double Distance, int Order)>();
        for (int index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var expanded = entry.Bounds;
            expanded.Inflate(tolerance, tolerance);
            if (!expanded.Contains(new Point(point.X, point.Y))) continue;
            var points = entry.Item.Points;
            double distance = Distance(point, points[0]);
            if (!entry.Item.IsReference)
            {
                for (int i = 1; i < points.Count; i++) distance = Math.Min(distance, SegmentDistance(point, points[i - 1], points[i]));
                if (entry.Item.Closed && points.Count > 1) distance = Math.Min(distance, SegmentDistance(point, points[^1], points[0]));
            }
            if (distance <= tolerance) hits.Add((entry.Item.Id, distance, index));
        }
        return hits.OrderBy(hit => hit.Distance).ThenBy(hit => hit.Order).Select(hit => hit.Id).ToArray();
    }

    public void SelectAt(Point screen, bool additive = false, bool cycle = false)
    {
        var hits = HitTestIds(screen);
        if (hits.Count == 0) { lastPickedId = null; if (!additive) ClearSelection(); return; }
        int current = -1;
        if (cycle)
        {
            for (int i = 0; i < hits.Count; i++)
                if (hits[i] == lastPickedId) { current = i; break; }
            if (current < 0)
                for (int i = 0; i < hits.Count; i++)
                    if (SelectedIds.Contains(hits[i])) { current = i; break; }
        }
        string chosen = hits[(current + 1) % hits.Count];
        if (!additive) SetSelection(new[] { chosen });
        else
        {
            var next = new HashSet<string>(SelectedIds, StringComparer.Ordinal);
            if (!next.Add(chosen)) next.Remove(chosen);
            SetSelection(next);
        }
        lastPickedId = chosen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        dc.PushTransform(new MatrixTransform(zoom, 0, 0, -zoom, pan.X, pan.Y));
        foreach (var entry in entries)
        {
            bool selected = SelectedIds.Contains(entry.Item.Id);
            bool hovered = hoveredIds.Contains(entry.Item.Id);
            if (entry.Geometry is Geometry geometry)
            {
                if (selected || hovered) dc.DrawGeometry(null, Stroke(selected ? SelectionBrush : HoverBrush, 7), geometry);
                if (entry.NeedsUnderlay) dc.DrawGeometry(null, Stroke(UnderlayBrush, 4), geometry);
                dc.DrawGeometry(null, Stroke(entry.Brush, 1.7), geometry);
            }
            else
            {
                var point = entry.Item.Points[0];
                var center = new Point(point.X, point.Y);
                if (selected || hovered) dc.DrawEllipse(null, Stroke(selected ? SelectionBrush : HoverBrush, 7), center, 4 / zoom, 4 / zoom);
                if (entry.NeedsUnderlay) dc.DrawEllipse(null, Stroke(UnderlayBrush, 4), center, 4 / zoom, 4 / zoom);
                dc.DrawEllipse(null, Stroke(entry.Brush, 1.7), center, 4 / zoom, 4 / zoom);
                dc.DrawLine(Stroke(entry.Brush, 1.2), new Point(point.X - 6 / zoom, point.Y), new Point(point.X + 6 / zoom, point.Y));
                dc.DrawLine(Stroke(entry.Brush, 1.2), new Point(point.X, point.Y - 6 / zoom), new Point(point.X, point.Y + 6 / zoom));
            }
        }
        if (workArea is Rect area) DrawArea(dc, area, false);
        if (marquee is Rect active) DrawArea(dc, active, true);
        dc.Pop();
        foreach (var entry in entries)
            if (entry.Item.IsReference || hoveredIds.Contains(entry.Item.Id) || (SelectedIds.Count == 1 && SelectedIds.Contains(entry.Item.Id)))
                DrawLabel(dc, entry.Item);
        if (IsKeyboardFocused) dc.DrawRectangle(null, new Pen(SelectionBrush, 1), new Rect(.5, .5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1)));
    }

    void DrawArea(DrawingContext dc, Rect area, bool active)
    {
        var pen = Stroke(SelectionBrush, active ? 1.5 : 1);
        pen.DashStyle = DashStyles.Dash;
        dc.DrawRectangle(WorkAreaBrush, pen, area);
    }

    void DrawLabel(DrawingContext dc, DrawingCanvasItem item)
    {
        string label = string.IsNullOrWhiteSpace(item.Label) ? item.Id : item.Label;
        if (label.Length > 160) label = label[..157] + "…";
        var position = DrawingToScreen(item.Points[0]);
        position.Offset(9, -19);
        var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawRoundedRectangle(Brushes.White, null, new Rect(position.X - 3, position.Y - 1, text.Width + 6, text.Height + 2), 2, 2);
        dc.DrawText(text, position);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var screen = e.GetPosition(this);
        if (workAreaMode)
        {
            marqueeStart = screen;
            var point = ScreenToDrawing(screen);
            marquee = new Rect(point.X, point.Y, 0, 0);
            CaptureMouse();
            SetHover(Array.Empty<string>());
        }
        else SelectAt(screen, (Keyboard.Modifiers & ModifierKeys.Control) != 0, cycle: true);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (marqueeStart is not Point start) return;
        var end = e.GetPosition(this);
        if (Math.Abs(end.X - start.X) >= 3 && Math.Abs(end.Y - start.Y) >= 3) WorkArea = DrawingRect(start, end);
        CancelMarquee();
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != MouseButton.Middle) return;
        Focus();
        panStart = e.GetPosition(this);
        panAtStart = pan;
        CaptureMouse();
        Cursor = Cursors.SizeAll;
        SetHover(Array.Empty<string>());
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Middle || panStart == null) return;
        panStart = null;
        ReleaseMouseCapture();
        Cursor = workAreaMode ? Cursors.Cross : Cursors.Arrow;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var screen = e.GetPosition(this);
        if (panStart is Point start)
            SetView(zoom, panAtStart + (screen - start));
        else if (marqueeStart is Point marqueeOrigin)
        {
            marquee = DrawingRect(marqueeOrigin, screen);
            InvalidateVisual();
        }
        else SetHover(HitTestIds(screen));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!IsMouseCaptured) SetHover(Array.Empty<string>());
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        ZoomAt(e.GetPosition(this), Math.Pow(1.2, e.Delta / 120.0));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) { CancelMarquee(); ClearSelection(); e.Handled = true; }
        else if (e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { SelectAll(); e.Handled = true; }
        else if (e.Key == Key.Home || e.Key == Key.F) { Fit(); e.Handled = true; }
        else if (e.Key is Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus)
        {
            ZoomAt(new Point(ActualWidth / 2, ActualHeight / 2), e.Key is Key.Add or Key.OemPlus ? 1.2 : 1 / 1.2);
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        panStart = null;
        marqueeStart = null;
        marquee = null;
        Cursor = workAreaMode ? Cursors.Cross : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (fitPending) Fit();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CanvasPeer(this);
    sealed class CanvasPeer(DrawingSourceCanvas owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(DrawingSourceCanvas);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
    }

    void CancelMarquee()
    {
        marqueeStart = null;
        marquee = null;
        if (IsMouseCaptured && panStart == null) ReleaseMouseCapture();
        InvalidateVisual();
    }

    Rect DrawingRect(Point screenStart, Point screenEnd)
    {
        var start = ScreenToDrawing(screenStart);
        var end = ScreenToDrawing(screenEnd);
        return new Rect(new Point(start.X, start.Y), new Point(end.X, end.Y));
    }

    Pen Stroke(Brush brush, double pixels) => new(brush, pixels / zoom) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

    static Brush FrozenBrush(int rgb, byte alpha = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    static Geometry? Path(DrawingCanvasItem item)
    {
        if (item.Points.Count < 2) return null;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(item.Points[0].X, item.Points[0].Y), isFilled: false, isClosed: item.Closed);
            path.PolyLineTo(item.Points.Skip(1).Select(point => new Point(point.X, point.Y)).ToArray(), isStroked: true, isSmoothJoin: false);
        }
        geometry.Freeze();
        return geometry;
    }

    static Rect Bounds(IReadOnlyList<Point2D> points)
    {
        double left = points.Min(point => point.X), bottom = points.Min(point => point.Y);
        return new Rect(left, bottom, points.Max(point => point.X) - left, points.Max(point => point.Y) - bottom);
    }

    static double Distance(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    static double SegmentDistance(Point2D point, Point2D start, Point2D end)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y;
        double lengthSquared = dx * dx + dy * dy;
        if (lengthSquared == 0) return Distance(point, start);
        double along = Math.Clamp(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared, 0, 1);
        return Distance(point, new Point2D(start.X + along * dx, start.Y + along * dy));
    }
    static bool Finite(double value) => double.IsFinite(value);
}
