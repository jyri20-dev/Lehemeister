using ACadSharp;
using ACadSharp.Entities;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Reads scale evidence from the DWG document itself, before it is written to DXF: for every linear, aligned and ordinate
/// dimension of the model space the number the drawing DISPLAYS (the text of the dimension's own display block, or a typed
/// override) against the length it MEASURES, plus DIMLFAC of its style. Displayed ÷ measured is the scale of that view: a
/// SolidWorks view at 1:6 stores DIMLFAC 6 and draws the part at a sixth of its size. Also the texts' positions (a title block
/// surrounds several of them) and the drawing's "Mass: x kg" note.</summary>
public static class DwgDimensionScale
{
    public static DrawingHints Read(CadDocument doc, CancellationToken ct = default)
    {
        var hints = new DrawingHints { Source = "dwg", Version = doc.Header.VersionString ?? "" };
        hints.MetricUnits = string.Equals(doc.Header.MeasurementUnits.ToString(), "Metric", StringComparison.OrdinalIgnoreCase);
        var masses = new List<double>();
        void Anchor(double x, double y) { if (double.IsFinite(x) && double.IsFinite(y)) hints.TextAnchors.Add(new Point2D(x, y)); }
        void Mass(string? text) { if (DimensionText.MassNote(text) is double kg) masses.Add(kg); }
        foreach (var entity in doc.ModelSpace.Entities)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                switch (entity)
                {
                    case MText mt: Anchor(mt.InsertPoint.X, mt.InsertPoint.Y); Mass(mt.Value); break;
                    case TextEntity te: Anchor(te.InsertPoint.X, te.InsertPoint.Y); Mass(te.Value); break;
                    case Insert insert:
                    {
                        var texts = BlockTexts(insert.Block).Concat(insert.Attributes.Select(a => a.Value)).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
                        if (texts.Count == 0) break;
                        Anchor(insert.InsertPoint.X, insert.InsertPoint.Y);
                        foreach (var text in texts) Mass(text);
                        break;
                    }
                    case Dimension dimension:
                        hints.DimensionCount++;
                        if (Evidence(dimension) is DimensionEvidence evidence) hints.Dimensions.Add(evidence);
                        break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One unreadable entity must not take the whole scale analysis with it.
                DrawingPrepLog.Log("Puhastaja", "Mõõtkava analüüs jättis olemi vahele (" + entity.GetType().Name + "): " + ex.Message);
            }
        }
        hints.MassKg = DimensionText.CombineMass(masses);
        return hints;
    }

    private static IEnumerable<string?> BlockTexts(ACadSharp.Tables.BlockRecord? block)
        => block == null ? Enumerable.Empty<string?>()
            : block.Entities.Select(e => e switch { MText m => m.Value, TextEntity t => t.Value, _ => null }).Where(t => t != null);

    private static DimensionEvidence? Evidence(Dimension dimension)
    {
        string kind; double geometry, ax, ay, bx, by;
        switch (dimension)
        {
            case DimensionLinear linear:
                kind = "linear"; ax = linear.FirstPoint.X; ay = linear.FirstPoint.Y; bx = linear.SecondPoint.X; by = linear.SecondPoint.Y;
                geometry = Math.Abs((bx - ax) * Math.Cos(linear.Rotation) + (by - ay) * Math.Sin(linear.Rotation));
                break;
            case DimensionAligned aligned:
                kind = "aligned"; ax = aligned.FirstPoint.X; ay = aligned.FirstPoint.Y; bx = aligned.SecondPoint.X; by = aligned.SecondPoint.Y;
                geometry = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                break;
            case DimensionOrdinate ordinate:
                // distance of the measured feature from the origin of the dimension, along X or Y
                kind = "ordinate"; ax = ordinate.DefinitionPoint.X; ay = ordinate.DefinitionPoint.Y; bx = ordinate.FeatureLocation.X; by = ordinate.FeatureLocation.Y;
                geometry = ordinate.IsOrdinateTypeX ? Math.Abs(bx - ax) : Math.Abs(by - ay);
                break;
            default:
                return null; // radius, diameter and angular dimensions have no two points on the contour
        }
        if (!double.IsFinite(geometry) || !double.IsFinite(ax + ay + bx + by)) return null;
        double lfac = dimension.Style != null ? Math.Abs(dimension.Style.LinearScaleFactor) : double.NaN;
        return DimensionText.Evidence(kind, dimension.Text, BlockTexts(dimension.Block), geometry, lfac, ax, ay, bx, by);
    }
}
