namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Sorteerija S0 (rea oma paksus, DXF korrastaja väljundkaust) ingliskeelsed tõlked.
/// UiLanguage leiab väljad English27* ja Prefixes27* peegeldusega (UiLanguage.cs lõpp).
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2730Sorter = new(StringComparer.Ordinal)
    {
        ["📂  Korrastaja kaust"] = "📂  Sorter folder",
        ["Lisa DXF korrastaja väljundkaust: iga fail on rida, paksus paksuse kaustast, kogus failinimest (_2TK). Kausta Paksuseta read jäävad paksuseta, kuni valid paksuse."]
            = "Add the output folder of the DXF sorter: every file is a row, the thickness comes from the thickness folder, the quantity from the file name (_2TK). Rows of the folder Paksuseta stay without a thickness until you select one.",
        ["Vali DXF korrastaja väljundkaust"] = "Select the output folder of the DXF sorter",
        ["Korrastaja kaust"] = "Sorter folder",
        ["Kaustas ega selle paksuse kaustades ei ole DXF-faile."] = "There are no DXF files in the folder or in its thickness folders.",
        ["Paksus puudub: vali paksus sellele reale või kalkulatsiooni paksus"] = "No thickness: select a thickness for this row or the thickness of the calculation",
        // S1: dialoog „Joonise detailid” ja sorteerija teated (SorterTexts)
        [SorterTexts.HostStartFailed] = "The sorter process did not start: {0}",
        [SorterTexts.HostMemory] = "The sorter used more than {0} MB of memory and was stopped. The drawing is too large or damaged.",
        [SorterTexts.HostTimeout] = "The sorter did not finish within {0} seconds and was stopped. The drawing is too large or damaged.",
        [SorterTexts.HostCrashed] = "The sorter process ended unexpectedly (code 0x{0}).",
        [SorterTexts.DialogTitle] = "Parts of the drawing",
        [SorterTexts.DialogIntro] = "Labelled parts were found in the drawing. Every ticked part is added as its own calculation row. Name up to 12 characters; parts with the same name are numbered POS1, POS2 … (editable).",
        [SorterTexts.ColFile] = "File",
        [SorterTexts.ColName] = "Name",
        [SorterTexts.ColLabel] = "Label",
        [SorterTexts.ColQuantity] = "Quantity",
        [SorterTexts.ColThickness] = "Thickness mm",
        [SorterTexts.ColMaterial] = "Material",
        [SorterTexts.ColSize] = "Size mm",
        [SorterTexts.ColEntities] = "Objects",
        [SorterTexts.ColStatus] = "Status",
        [SorterTexts.ThicknessMissing] = "not selected",
        [SorterTexts.SelectReady] = "Tick all ready",
        [SorterTexts.SelectNone] = "Clear selection",
        [SorterTexts.WholeFile] = "Import the whole file as one part",
        [SorterTexts.AddToCalculation] = "✓  Add to calculation",
        [SorterTexts.AddAndNest] = "▶  Add and open Nesting",
        [SorterTexts.Cancel] = "Cancel",
        [SorterTexts.MultiplierLabel] = "Number of sets (multiplies the quantities):",
        [SorterTexts.SummaryLine] = "Found {0}, ready {1}, faulty {2}, ticked {3}.",
        [SorterTexts.ThicknessSummary] = "Thicknesses: {0}",
        [SorterTexts.NoThicknessCount] = "without thickness {0}",
        [SorterTexts.DwgSkipped] = "DWG: {0}",
        [SorterTexts.NameDuplicate] = "another ticked part has the same name",
        [SorterTexts.FixNames] = "Correct the names of the ticked parts (red rows).",
        [SorterTexts.NothingSelected] = "Tick at least one part.",
        [SorterTexts.QuantityMissingTip] = "No quantity: enter a quantity (a whole number of at least 1).",
        [SorterTexts.QuantityMissingReason] = "{0} ticked parts have no quantity (red cell, e.g. „{1}”). Enter the quantity – a missing quantity is not taken as 1.",
        [SorterTexts.ThicknessInvalidReason] = "{0} ticked parts have an invalid thickness (red cell, e.g. „{1}”). Enter a positive number or leave the cell empty (no thickness).",
        ["Nimi ei sobi"] = "Name not valid",
        [SorterTexts.MessageTitle] = "Sorter",
        [SorterTexts.ExportFailed] = "The parts could not be separated ({0}): {1}",
        [SorterTexts.PartsFailed] = "{0} parts were not added:",
        [SorterTexts.NoteNoThickness] = "No thickness on the label: select a thickness.",
        // S2: name rule reasons of the Core, preview and contour choice
        [SorterTexts.NameMissing] = "the name is missing",
        [SorterTexts.NameTooLong] = "the name has {0} characters, {1} allowed",
        [SorterTexts.NameReserved] = "the name is a reserved Windows file name",
        [SorterTexts.NameEndsWithDot] = "the name ends with a dot or a space",
        [SorterTexts.SessionEnded] = "The preview process of the sorter has ended. Close the dialog and add the drawing again.",
        [SorterTexts.PreviewLegend] = "Whole drawing grey, selected part orange, red dot = label. The wheel zooms, the right button pans.",
        [SorterTexts.PreviewLoading] = "Loading the preview…",
        [SorterTexts.PreviewFailed] = "The preview could not be shown: {0}",
        [SorterTexts.PreviewNoContour] = "The part has no contour yet: choose it with a click (“Choose contour…”).",
        [SorterTexts.PreviewChooseRow] = "Select a row in the table to see the part in the drawing.",
        [SorterTexts.ColContour] = "Contour",
        [SorterTexts.PickButton] = "Choose contour…",
        [SorterTexts.PickTitle] = "Choose contour: {0}",
        [SorterTexts.PickHint] = "Click inside the contour of the part. Blue = the contour that will be chosen (with its holes). Esc cancels. The wheel zooms, the right button pans, a double click with the middle button shows the whole drawing.",
        [SorterTexts.PickNotSupported] = "In this drawing (position table) the contour cannot be chosen with a click.",
        [SorterTexts.PickWorking] = "Choosing…",
        [SorterTexts.PickCancel] = "Cancel (Esc)",
    };

    private static readonly (string Prefix, string Translation)[] Prefixes2730Sorter =
    {
        ("Kausta ei saanud lugeda: ", "The folder could not be read: "),
    };
}
