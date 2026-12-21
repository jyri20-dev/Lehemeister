namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// DWG puhastaja oranžid read (2.7.31, Jüri 21.10 vastused 15–18) ingliskeelsed tõlked.
/// UiLanguage leiab väljad English27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731DwgAttention = new(StringComparer.Ordinal)
    {
        [DwgTexts.WriteSkippedSolids] = "The DWG conversion left out {0} 3D or region objects ({1}). The 2D contours were taken from the rest of the drawing: check that the cut contour is still there.",
        [DwgTexts.NonPlanarSkipped] = "{0} 3D objects (not in the XY plane) were left out; the 2D contours were taken from the rest of the drawing. Check the contours.",
        [DwgTexts.AttentionThreeD] = "CHECK: the drawing has 3D objects, they were left out ({0}).",
        [DwgTexts.AttentionNoFrame] = "CHECK: no frame or title block was found - review the contours so that a title block or another extra is not taken as a part.",
        [DwgTexts.AttentionSkipped] = "CHECK: {0} proxy objects or tables were skipped.",
        [DwgTexts.AttentionUnit] = "CHECK THE UNIT: the drawing has no unit and no dimensions; mm is proposed. Confirm or choose the unit.",
        [DwgTexts.UnitProposedMessage] = "UNIT PROPOSED mm (the file has no unit). {0} The drawn size {1} fits millimetres; confirm or choose the unit.",
        [DwgTexts.UnitNotSelectable] = "The unit of {0} cannot be chosen here: the unit is known or the scale comes from the dimensions. Change the scale or the real width.",
        [DwgTexts.TickedAttentionFirst] = ", {0} of them are orange (3D objects, drawing without a frame, skipped objects or a proposed unit): review the contours and tick the row yourself",
        [DwgTexts.TickedAttentionNext] = " and {0} are orange (3D objects, drawing without a frame, skipped objects or a proposed unit): review the contours and tick the row yourself",
        ["Ühikuta ja mõõtudeta joonisel pakub programm mm. Kinnita või vali ühik (cm, m, in): valik arvutab mõõtkava ja tegeliku laiuse."]
            = "For a drawing without a unit and without dimensions the program proposes mm. Confirm or choose the unit (cm, m, in): the choice calculates the scale and the real width.",
    };
}
