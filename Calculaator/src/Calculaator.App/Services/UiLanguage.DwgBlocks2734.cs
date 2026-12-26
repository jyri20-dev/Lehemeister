namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// DWG puhastaja: nimeliste plokkide järgi võetud detaili (2.7.34, Jüri 26.12) ingliskeelsed tõlked.
/// UiLanguage leiab väljad English27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2734DwgBlocks = new(StringComparer.Ordinal)
    {
        [DwgTexts.BlocksUsed] = "The part was taken from the named blocks of the drawing (main view, the drawing has {0} views): the outline and {1} openings. Dimensions, marks and the other views were left out.",
        [DwgTexts.BlocksInnerLines] = "CHECK: the lines inside the part ({0}: an edge or a bend line) were left out of the cut contour - see whether the part is bent.",
        [DwgTexts.BlocksHiddenLines] = "CHECK: the part has hidden lines ({0}: an edge of the other side, a chamfer or a bent flange) - see whether the part is bent.",
        [DwgTexts.BlocksSizeConfirmed] = "The overall size {0} mm is among the dimensions of the drawing.",
        [DwgTexts.UnitsUnitlessNote] = "The file has no unit ($INSUNITS is missing): the contours were read as millimetres.",
        [DwgTexts.UnitReadAsMm] = "The file header does not say mm: read as millimetres.",
        [DwgTexts.UnitInchHeaderMessage] = "UNIT mm (the file header says inch, an old default). {0} Size {1} mm; if the drawing really is in inches, choose the unit.",
        [DwgTexts.BlocksSizeNotFound] = "The overall size {0} mm was not found among the dimensions of the drawing: check the size.",
    };
}
