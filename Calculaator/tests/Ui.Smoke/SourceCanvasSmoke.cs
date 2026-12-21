using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;

/// <summary>Real WPF geometry and selection checks, laid out off-screen without opening a window.</summary>
static class SourceCanvasSmoke
{
    public static void Run(Action<bool, string> check)
    {
        var canvas = NewCanvas();
        canvas.SetItems(new[]
        {
            Item("open", false, 0x00AA00, (0, 0), (100, 0), (100, 100)),
            Item("overlap", false, 0xFFFF00, (0, 0), (100, 0)),
            Item("closed", true, 0x00AA00, (200, 0), (300, 0), (300, 100)),
            new DrawingCanvasItem { Id = "text", Points = new[] { new Point2D(150, 50) }, Rgb = 0x222222, Label = "M10", IsReference = true }
        });
        canvas.SetView(2, new Vector(30, 250));
        check(canvas.HitTestIds(new Point(130, 250)).SequenceEqual(new[] { "open", "overlap" }),
            "source canvas: overlapping source strokes retain separate selectable IDs");
        check(canvas.HitTestIds(new Point(130, 150)).Count == 0,
            "source canvas: open paths do not gain an invented closing segment");
        check(canvas.HitTestIds(new Point(530, 150)).SequenceEqual(new[] { "closed" }),
            "source canvas: closed paths include their actual closing segment");
        check(canvas.HitTestIds(new Point(130, 255)).Count == 2 && canvas.HitTestIds(new Point(130, 257)).Count == 0,
            "source canvas: stroke hit tolerance stays in screen pixels under zoom");
        check(canvas.HitTestIds(new Point(330, 150)).SequenceEqual(new[] { "text" }),
            "source canvas: a text reference has its own selectable marker");

        var coincident = NewCanvas();
        coincident.SetItems(new[]
        {
            Item("first", false, 0x00AA00, (0, 0), (100, 0)),
            Item("second", false, 0xFFFF00, (0, 0), (100, 0)),
            Item("third", false, 0xAA0000, (0, 0), (100, 0))
        });
        coincident.SetView(1, new Vector(0, 100));
        coincident.SelectAt(new Point(50, 100), cycle: true);
        coincident.SelectAt(new Point(50, 100), additive: true, cycle: true);
        coincident.SelectAt(new Point(50, 100), additive: true, cycle: true);
        check(coincident.SelectedIds.SetEquals(new[] { "first", "second", "third" }),
            "source canvas: additive cycling reaches all three coincident source objects");
        int selectionChanges = 0;
        canvas.SelectionChanged += (_, _) => selectionChanges++;
        canvas.SelectAt(new Point(130, 250));
        check(canvas.SelectedIds.SetEquals(new[] { "open" }), "source canvas: clicking selects the original open source object");
        canvas.SelectAt(new Point(130, 250), cycle: true);
        check(canvas.SelectedIds.SetEquals(new[] { "overlap" }), "source canvas: overlap cycling reaches the other original object");
        canvas.SelectAt(new Point(530, 150), additive: true);
        check(canvas.SelectedIds.SetEquals(new[] { "overlap", "closed" }), "source canvas: additive clicking retains another selection");
        canvas.SetSelection(new[] { "open", "missing" });
        int changesBeforeSameSelection = selectionChanges;
        canvas.SetSelection(new[] { "open" });
        check(canvas.SelectedIds.SetEquals(new[] { "open" }) && changesBeforeSameSelection == selectionChanges,
            "source canvas: list selection filters stale IDs and avoids duplicate notifications");
        canvas.SelectAt(new Point(390, 290));
        check(canvas.SelectedIds.Count == 0 && selectionChanges > 0, "source canvas: empty space clears the current selection");
        canvas.SelectAll();
        check(canvas.SelectedIds.Count == 4, "source canvas: select all includes source geometry and reference IDs");
        var keyboardSource = new CanvasPresentationSource { RootVisual = canvas };
        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, keyboardSource, 0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent };
        canvas.RaiseEvent(escape);
        check(canvas.SelectedIds.Count == 0 && escape.Handled, "source canvas: Escape clears selection through the actual keyboard event");
        keyboardSource.RootVisual = null;

        var paired = NewCanvas();
        paired.SetItems(canvas.Items);
        int viewChanges = 0;
        canvas.ViewChanged += (_, _) => { viewChanges++; paired.SetView(canvas.Zoom, canvas.Pan); };
        paired.ViewChanged += (_, _) => canvas.SetView(paired.Zoom, paired.Pan);
        canvas.SetView(4, new Vector(50, 280));
        check(viewChanges == 1 && paired.Zoom == 4 && paired.Pan == new Vector(50, 280),
            "source canvas: two previews share zoom and pan without recursive events");
        var fixedScreenPoint = new Point(170, 140);
        var beforeZoom = canvas.ScreenToDrawing(fixedScreenPoint);
        canvas.ZoomAt(fixedScreenPoint, 1.5);
        var afterZoom = canvas.ScreenToDrawing(fixedScreenPoint);
        check(Near(beforeZoom.X, afterZoom.X) && Near(beforeZoom.Y, afterZoom.Y) && Near(canvas.Zoom, 6),
            "source canvas: wheel-style zoom keeps the drawing point under the pointer fixed");
        bool invalidZoomRejected = false;
        try { canvas.SetView(double.NaN, new Vector()); } catch (ArgumentOutOfRangeException) { invalidZoomRejected = true; }
        check(invalidZoomRejected && Near(canvas.Zoom, 6), "source canvas: invalid views cannot poison coordinate transforms");
        canvas.Fit();
        var first = canvas.DrawingToScreen(new Point2D(0, 0));
        var last = canvas.DrawingToScreen(new Point2D(300, 100));
        check(first.X >= 23.99 && last.X <= 376.01 && last.Y >= 23.99 && first.Y <= 276.01,
            "source canvas: fit shows the whole source drawing with a visible margin");

        int workAreaChanges = 0;
        canvas.WorkAreaChanged += (_, _) => workAreaChanges++;
        canvas.SetSelection(new[] { "open" });
        canvas.WorkArea = new Rect(10, 20, 50, 30);
        canvas.WorkArea = new Rect(10, 20, 50, 30);
        check(workAreaChanges == 1 && canvas.WorkArea == new Rect(10, 20, 50, 30)
            && canvas.Items[0].Points.Count == 3 && !canvas.Items[0].Closed && canvas.SelectedIds.SetEquals(new[] { "open" }),
            "source canvas: work area is a drawing-coordinate aid and never clips or closes source geometry");
        canvas.WorkArea = null;
        check(workAreaChanges == 2, "source canvas: clearing the work area notifies its owner");
        canvas.SetHover(new[] { "overlap" });
        check(canvas.HoveredIds.SequenceEqual(new[] { "overlap" }), "source canvas: another preview can highlight the same source object");
        canvas.SetItems(new[] { Item("replacement", false, 0x00AA00, (0, 0), (50, 0)) });
        check(canvas.SelectedIds.Count == 0 && canvas.HoveredIds.Count == 0,
            "source canvas: replacing source items removes stale selection and hover IDs");
        check(canvas.Focusable && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(canvas)),
            "source canvas: the canvas is keyboard focusable and has an accessible name");

        Rendering(check);
    }

    static void Rendering(Action<bool, string> check)
    {
        var canvas = NewCanvas();
        canvas.SetItems(new[] { Item("yellow", false, 0xFFFF00, (0, 0), (100, 0)) });
        canvas.SetView(2, new Vector(50, 100));
        canvas.UpdateLayout();
        var original = Raster(canvas);
        check(HasPixel(original, 150, 97, 150, 103, (r, g, b) => r > 200 && g > 200 && b < 80)
            && HasPixel(original, 150, 97, 150, 103, (r, g, b) => r < 130 && g < 130 && b < 130),
            "source canvas: yellow source color stays visible with a dark readable outline on white");
        canvas.SetSelection(new[] { "yellow" });
        canvas.UpdateLayout();
        var selected = Raster(canvas);
        check(HasPixel(selected, 150, 95, 150, 105, (r, g, b) => r > 200 && g > 200 && b < 80)
            && HasPixel(selected, 150, 95, 150, 105, (r, g, b) => b > 150 && b > r + 40),
            "source canvas: selection adds a distinct outline while preserving the original yellow stroke");
    }

    static DrawingSourceCanvas NewCanvas()
    {
        var canvas = new DrawingSourceCanvas();
        canvas.Measure(new Size(400, 300));
        canvas.Arrange(new Rect(0, 0, 400, 300));
        return canvas;
    }

    static DrawingCanvasItem Item(string id, bool closed, int rgb, params (double X, double Y)[] points) => new()
    {
        Id = id, Points = points.Select(p => new Point2D(p.X, p.Y)).ToArray(), Closed = closed, Rgb = rgb, Label = id
    };

    static byte[] Raster(DrawingSourceCanvas canvas)
    {
        var bitmap = new RenderTargetBitmap(400, 300, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(canvas);
        var pixels = new byte[400 * 300 * 4];
        bitmap.CopyPixels(pixels, 400 * 4, 0);
        return pixels;
    }

    static bool HasPixel(byte[] pixels, int x1, int y1, int x2, int y2, Func<byte, byte, byte, bool> predicate)
    {
        for (int y = y1; y <= y2; y++)
            for (int x = x1; x <= x2; x++)
            {
                int offset = (y * 400 + x) * 4;
                if (predicate(pixels[offset + 2], pixels[offset + 1], pixels[offset])) return true;
            }
        return false;
    }

    sealed class CanvasPresentationSource : PresentationSource
    {
        Visual? root;
        public override Visual? RootVisual
        {
            get => root;
            set { var previous = root; root = value; RootChanged(previous, value); }
        }
        public override bool IsDisposed => false;
        protected override CompositionTarget? GetCompositionTargetCore() => null;
    }

    static bool Near(double a, double b) => Math.Abs(a - b) < 1e-8;
}
