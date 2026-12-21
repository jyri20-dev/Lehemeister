using System.IO;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.30 (E4): the picture preview of the cleaner (WPF), plugged into the shared library as <see cref="DrawingPreparationService.PreviewRenderer"/>.
/// The code is what <c>DrawingPreparationService.RenderPreview</c> was before the move.</summary>
public static class DrawingPreview
{
    /// <summary>Draws the outlines (outer contours and holes) as black lines on white into a PNG whose longer side is
    /// about 1200 px. WPF drawing objects belong to an STA thread with a dispatcher, and the caller may be a pool
    /// thread, so the drawing runs on its own short STA thread. Returns the failure instead of throwing: a missing
    /// preview must not block the contours.</summary>
    public static Exception? Render(IReadOnlyList<List<Point2D>> outlines, string path)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                const double longest = 1200, margin = 24;
                var points = outlines.SelectMany(ring => ring).ToList();
                double minX = points.Min(p => p.X), minY = points.Min(p => p.Y);
                double spanX = Math.Max(points.Max(p => p.X) - minX, 1e-9), spanY = Math.Max(points.Max(p => p.Y) - minY, 1e-9);
                double scale = (longest - 2 * margin) / Math.Max(spanX, spanY);
                int width = (int)Math.Ceiling(spanX * scale + 2 * margin), height = (int)Math.Ceiling(spanY * scale + 2 * margin);
                // Drawing y grows upwards, the image y downwards.
                System.Windows.Point At(Point2D p) => new(margin + (p.X - minX) * scale, margin + (minY + spanY - p.Y) * scale);
                var visual = new System.Windows.Media.DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.DrawRectangle(System.Windows.Media.Brushes.White, null, new System.Windows.Rect(0, 0, width, height));
                    var pen = new System.Windows.Media.Pen(System.Windows.Media.Brushes.Black, 1.5);
                    pen.Freeze();
                    foreach (var ring in outlines)
                    {
                        var geometry = new System.Windows.Media.StreamGeometry();
                        using (var figure = geometry.Open())
                        {
                            figure.BeginFigure(At(ring[0]), false, true);
                            foreach (var p in ring.Skip(1)) figure.LineTo(At(p), true, false);
                        }
                        geometry.Freeze();
                        context.DrawGeometry(null, pen, geometry);
                    }
                }
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using var stream = File.Create(path);
                encoder.Save(stream);
            }
            catch (Exception ex) { error = ex; }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return error;
    }
}
