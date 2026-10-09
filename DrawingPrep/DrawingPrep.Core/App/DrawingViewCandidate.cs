using System.Globalization;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.27 (rühm dwg, Jüri 08.10): one of several similar views of a drawing (a stack of three views of one part). The program cannot tell
/// which of them is the part to cut, so the operator chooses (<see cref="DrawingContourSelection.ChooseView"/>); the candidate says what choosing it
/// means: the contours that become the part, their drawn size, the scale that the dimensions of that view give and the real size that follows.
/// The numbers belong to one candidate: another view of the same drawing can have another scale.</summary>
public sealed class ViewCandidate
{
    /// <summary>0-based position in the list, which is the reading order of the sheet (top to bottom, then left to right).</summary>
    public int Index { get; init; }
    /// <summary><see cref="PreparedContour.Id"/> of the outline of the view.</summary>
    public int ContourId { get; init; }
    /// <summary>Ids of the contours that become the part when the view is chosen: the outline and its holes.</summary>
    public IReadOnlyList<int> SelectedIds { get; init; } = Array.Empty<int>();
    public int Holes { get; init; }
    /// <summary>Dimensions that measure this view (0 for a large view that carries none).</summary>
    public int Dimensions { get; init; }
    /// <summary>Width and height of the outline as drawn (drawing units).</summary>
    public double DrawnWidth { get; init; }
    public double DrawnHeight { get; init; }
    /// <summary>The view the program would have taken without asking (the largest by real size).</summary>
    public bool Recommended { get; init; }
    /// <summary>The scale decision for exactly this view's contours; null when the drawing has no dimension evidence.</summary>
    public DwgScaleDecision? Scale { get; init; }

    /// <summary>No dimension measures this view: its ×1 is only assumed from the unit of the file (state Assumed), nobody measured it. It must not look like the
    /// scale of a measured view - another view of the same drawing can be drawn at 1:2 and this one may well be too.</summary>
    public bool ScaleAssumed => Scale is { State: DwgScaleState.Assumed };

    /// <summary>Real size ÷ drawn size of this view, from its own dimensions; 0 while the scale is unknown, contradictory or only assumed (the operator enters it).</summary>
    public double ScaleFactor => !ScaleAssumed && Scale is { FillsRealSize: true } decision && decision.EffectiveScale > 0 ? decision.EffectiveScale : 0;
    public double RealWidth => DrawnWidth * ScaleFactor;
    public double RealHeight => DrawnHeight * ScaleFactor;

    /// <summary>"150 × 45" in mm when the scale is measured, "eeldatud 150 × 45" (assumed ×1) when no dimension measures the view, otherwise the drawn size marked as such.</summary>
    public string SizeText => ScaleFactor > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{RealWidth:0.#} × {RealHeight:0.#}")
        : ScaleAssumed
            ? string.Create(CultureInfo.InvariantCulture, $"eeldatud {DrawnWidth:0.#} × {DrawnHeight:0.#}")
            : string.Create(CultureInfo.InvariantCulture, $"? (joonistatud {DrawnWidth:0.#} × {DrawnHeight:0.#})");

    /// <summary>The view's size and scale in words (Estonian, for the row text, the log and the statistics): measured, assumed or unknown.</summary>
    public string SizeSentence => ScaleFactor > 0
        ? string.Create(CultureInfo.InvariantCulture, $"päris {SizeText} mm, mõõtkava ×{ScaleFactor:0.####}")
        : ScaleAssumed
            ? string.Create(CultureInfo.InvariantCulture, $"eeldatud ×1: {DrawnWidth:0.#} × {DrawnHeight:0.#} mm (vaatel pole mõõte, ×1 tuleb faili ühikust)")
            : "mõõtkava teadmata";
}
