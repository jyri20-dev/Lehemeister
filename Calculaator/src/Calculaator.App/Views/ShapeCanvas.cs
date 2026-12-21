using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf.Services;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>Sorteerija S2: joonise kuva (Core'i <see cref="SorterShape"/>-id joonise koordinaatides, Y üles). Kogu joonis hall, esile tõstetud detail
/// oranž, hõljutatud kontuur sinine, sildi punktid punased (valitud detaili oma suurem). Hiireratas suumib kursori ümber, keskmise või parema
/// nupuga lohistamine nihutab, topeltklõps keskmise nupuga sobitab kogu joonise. Joonte paksus on ekraanipunktides suumist sõltumata.</summary>
public sealed class ShapeCanvas : FrameworkElement
{
    // Jüri 03.11: joonte värvid tausta järgi (ShapeCanvas.Background tuleb teemast: hele paber või tume pind). Varem üks komplekt mõlemale:
    // hall joon oli valgel 2,6:1 ja sinine hõljutus tumedal 2,9:1. Iga paar on oma pinnal vähemalt 3:1 (jooned, punktid).
    private sealed record Ink(Brush Line, Brush Highlight, Brush Hover, Brush Label);
    private static readonly Ink OnLight = new(Common.ThemeInk.Frozen(0x64, 0x74, 0x8B), Common.ThemeInk.Frozen(0xC2, 0x41, 0x0C),
        Common.ThemeInk.Frozen(0x25, 0x63, 0xEB), Common.ThemeInk.Frozen(0xDC, 0x26, 0x26));
    private static readonly Ink OnDark = new(Common.ThemeInk.Frozen(0x94, 0xA3, 0xB8), Common.ThemeInk.Frozen(0xFB, 0x92, 0x3C),
        Common.ThemeInk.Frozen(0x60, 0xA5, 0xFA), Common.ThemeInk.Frozen(0xF8, 0x71, 0x71));

    private Geometry? _all, _highlight, _hover;
    private Rect _extent = Rect.Empty;
    private IReadOnlyList<SorterLabelPoint> _labels = Array.Empty<SorterLabelPoint>();
    private Point? _label;
    private double _scale = 1;
    private Point _center;
    private bool _fitted;
    private Point? _panFrom;

    public ShapeCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        SizeChanged += (_, _) => { if (!_fitted) Fit(); else InvalidateVisual(); };
    }

    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(nameof(Background), typeof(Brush), typeof(ShapeCanvas),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Background
    {
        get => (Brush)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    /// <summary>Kas joonis on laetud (tühi joonis = false).</summary>
    public bool HasDrawing => _all != null;

    /// <summary>Kogu joonis (vastus käsule <c>shapes</c>) ja kõigi siltide punktid. Vaade sobitatakse joonisele.</summary>
    public void SetDrawing(IReadOnlyList<SorterShape> shapes, double[]? extent, IReadOnlyList<SorterLabelPoint> labels)
    {
        _all = Build(shapes);
        _labels = labels;
        _extent = extent is { Length: 4 } e && e[2] >= e[0] && e[3] >= e[1] ? new Rect(new Point(e[0], e[1]), new Point(e[2], e[3])) : _all.Bounds;
        _highlight = _hover = null;
        _label = null;
        Fit();
    }

    /// <summary>Esile tõstetud detail (<c>part-shapes</c>) ja selle sildi punkt; null = ei midagi.</summary>
    public void SetHighlight(IReadOnlyList<SorterShape>? shapes, Point? label)
    {
        _highlight = shapes is { Count: > 0 } ? Build(shapes) : null;
        _label = label;
        InvalidateVisual();
    }

    /// <summary>Hõljutatud kontuur (<c>contour-at</c>); null või tühi = ei midagi.</summary>
    public void SetHover(IReadOnlyList<SorterShape>? shapes)
    {
        _hover = shapes is { Count: > 0 } ? Build(shapes) : null;
        InvalidateVisual();
    }

    public bool HasHover => _hover != null;

    /// <summary>Kogu joonis aknasse.</summary>
    public void Fit() => ZoomTo(_extent);

    /// <summary>Joonise piirkond aknasse (5 % ääris).</summary>
    public void ZoomTo(Rect world)
    {
        if (world.IsEmpty || ActualWidth <= 0 || ActualHeight <= 0) { InvalidateVisual(); return; }
        double w = Math.Max(world.Width, 1e-6), h = Math.Max(world.Height, 1e-6);
        _scale = Math.Min(ActualWidth / w, ActualHeight / h) * 0.95;
        if (!double.IsFinite(_scale) || _scale <= 0) _scale = 1;
        _center = new Point(world.X + world.Width / 2, world.Y + world.Height / 2);
        _fitted = true;
        InvalidateVisual();
    }

    /// <summary>Detaili ümbrus: piirkond, mille keskel on punkt ja mis on <paramref name="size"/> mõõtu (vähemalt 30 % joonisest, et naabrid paistaksid).</summary>
    public void ZoomAround(Point world, double size)
    {
        double s = Math.Max(size, Math.Max(_extent.IsEmpty ? 0 : Math.Max(_extent.Width, _extent.Height) * 0.3, 1));
        ZoomTo(new Rect(world.X - s / 2, world.Y - s / 2, s, s));
    }

    public Point ScreenToWorld(Point screen) => new((screen.X - ActualWidth / 2) / _scale + _center.X, -(screen.Y - ActualHeight / 2) / _scale + _center.Y);

    public Point WorldToScreen(Point world) => new((world.X - _center.X) * _scale + ActualWidth / 2, -(world.Y - _center.Y) * _scale + ActualHeight / 2);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Background, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_all == null) return;
        var ink = Common.ThemeInk.IsDark(Background) ? OnDark : OnLight;
        var transform = new MatrixTransform(_scale, 0, 0, -_scale, ActualWidth / 2 - _center.X * _scale, ActualHeight / 2 + _center.Y * _scale);
        dc.PushTransform(transform);
        dc.DrawGeometry(null, new Pen(ink.Line, 1 / _scale), _all);
        if (_hover != null) dc.DrawGeometry(null, new Pen(ink.Hover, 2.5 / _scale), _hover);
        if (_highlight != null) dc.DrawGeometry(null, new Pen(ink.Highlight, 2.5 / _scale), _highlight);
        dc.Pop();
        foreach (var label in _labels) dc.DrawEllipse(ink.Label, null, WorldToScreen(new Point(label.X, label.Y)), 2, 2);
        if (_label is Point own)
        {
            var p = WorldToScreen(own);
            dc.DrawEllipse(ink.Label, new Pen(Background, 1.5), p, 5.5, 5.5);   // rõngas tausta värvi: eristub naabritest mõlemas teemas
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_all == null) return;
        var at = e.GetPosition(this);
        var world = ScreenToWorld(at);
        _scale *= e.Delta > 0 ? 1.25 : 0.8;
        _center = new Point(world.X - (at.X - ActualWidth / 2) / _scale, world.Y + (at.Y - ActualHeight / 2) / _scale);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.ChangedButton == MouseButton.Middle && e.ClickCount == 2) { Fit(); e.Handled = true; return; }
        if (e.ChangedButton is MouseButton.Middle or MouseButton.Right) { _panFrom = e.GetPosition(this); CaptureMouse(); e.Handled = true; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_panFrom is not Point from) return;
        var now = e.GetPosition(this);
        _center = new Point(_center.X - (now.X - from.X) / _scale, _center.Y + (now.Y - from.Y) / _scale);
        _panFrom = now;
        InvalidateVisual();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_panFrom != null && e.ChangedButton is MouseButton.Middle or MouseButton.Right) { _panFrom = null; ReleaseMouseCapture(); e.Handled = true; }
    }

    /// <summary>Kas paneerimine käib (siis ei ole see klõps kontuuri valikuks).</summary>
    public bool IsPanning => _panFrom != null;

    /// <summary>Kujundid üheks geomeetriaks joonise koordinaatides. ARC ja bulge: vastupäeva matemaatiliselt = WPF-i „Clockwise” (Y alla), Y pööratakse joonistamisel.</summary>
    public static Geometry Build(IEnumerable<SorterShape> shapes)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            foreach (var s in shapes)
            {
                switch (s.Kind)
                {
                    case 0:
                        g.BeginFigure(new Point(s.X1, s.Y1), false, false);
                        g.LineTo(new Point(s.X2, s.Y2), true, false);
                        break;
                    case 1:
                    {
                        double a0 = s.StartAngle * Math.PI / 180, sweep = ((s.EndAngle - s.StartAngle) % 360 + 360) % 360;
                        if (sweep < 1e-9) sweep = 360;
                        if (sweep >= 359.999) { Circle(g, s.CenterX, s.CenterY, s.Radius); break; }
                        double a1 = a0 + sweep * Math.PI / 180;
                        g.BeginFigure(new Point(s.CenterX + s.Radius * Math.Cos(a0), s.CenterY + s.Radius * Math.Sin(a0)), false, false);
                        g.ArcTo(new Point(s.CenterX + s.Radius * Math.Cos(a1), s.CenterY + s.Radius * Math.Sin(a1)), new Size(s.Radius, s.Radius), 0, sweep > 180,
                            SweepDirection.Clockwise, true, false);
                        break;
                    }
                    case 2:
                        Circle(g, s.CenterX, s.CenterY, s.Radius);
                        break;
                    default:
                    {
                        var v = s.Vertices;
                        if (v == null || v.Length < 6) break;
                        int n = v.Length / 3;
                        g.BeginFigure(new Point(v[0], v[1]), false, s.Closed);
                        int segments = s.Closed ? n : n - 1;
                        for (int i = 0; i < segments; i++)
                        {
                            int j = (i + 1) % n;
                            var to = new Point(v[3 * j], v[3 * j + 1]);
                            double bulge = v[3 * i + 2];
                            if (Math.Abs(bulge) < 1e-9 || !double.IsFinite(bulge)) { g.LineTo(to, true, false); continue; }
                            double chord = Math.Sqrt(Math.Pow(to.X - v[3 * i], 2) + Math.Pow(to.Y - v[3 * i + 1], 2));
                            double angle = 4 * Math.Atan(Math.Abs(bulge));
                            double radius = chord / (2 * Math.Sin(angle / 2));
                            if (!double.IsFinite(radius) || radius <= 0) { g.LineTo(to, true, false); continue; }
                            g.ArcTo(to, new Size(radius, radius), 0, angle > Math.PI, bulge > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
                        }
                        break;
                    }
                }
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static void Circle(StreamGeometryContext g, double cx, double cy, double r)
    {
        if (!(r > 0)) return;
        g.BeginFigure(new Point(cx + r, cy), false, true);
        g.ArcTo(new Point(cx - r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        g.ArcTo(new Point(cx + r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
    }
}
