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

    private static string One(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>"150 × 45" in mm when the scale is measured, "eeldatud 150 × 45" (assumed ×1) when no dimension measures the view, otherwise the drawn size marked as such.
    /// In the language of the interface; <see cref="SizeTextIn"/> gives the language explicitly (the log is Estonian).</summary>
    public string SizeText => SizeTextIn(DwgTexts.Language);

    public string SizeTextIn(string? language) => ScaleFactor > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{RealWidth:0.#} × {RealHeight:0.#}")
        : ScaleAssumed
            ? DwgTexts.Fmt(DwgTexts.SizeAssumed, language, One(DrawnWidth), One(DrawnHeight))
            : DwgTexts.Fmt(DwgTexts.SizeDrawnUnknown, language, One(DrawnWidth), One(DrawnHeight));

    /// <summary>The view's size and scale in words (for the row text, the log and the statistics): measured, assumed or unknown. In the language of the interface.</summary>
    public string SizeSentence => SizeSentenceIn(DwgTexts.Language);

    public string SizeSentenceIn(string? language) => ScaleFactor > 0
        ? DwgTexts.Fmt(DwgTexts.SentenceMeasured, language, SizeTextIn(language), ScaleFactor.ToString("0.####", CultureInfo.InvariantCulture))
        : ScaleAssumed
            ? DwgTexts.Fmt(DwgTexts.SentenceAssumed, language, One(DrawnWidth), One(DrawnHeight))
            : DwgTexts.T(DwgTexts.ScaleWordsUnknown, language);
}
