namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// STEP-import (tulemas 2.7.27) ingliskeelsed tõlked: STEP-import lehtmaterjalile (dialoog „STEP-i detailid”, rea olekud, tunnused, märkused, teated).
/// Eestikeelsed mallid on <see cref="StepTexts"/> konstandid; UiLanguage leiab väljad English27* peegeldusega (UiLanguage.cs lõpp).
/// Ui.Smoke kontrollib, et ühegi <see cref="StepTexts"/> konstandi tõlge ei puuduks.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2727Step = new(StringComparer.Ordinal)
    {
        // Dialoog „STEP-i detailid”
        [StepTexts.DialogTitle] = "STEP parts",
        [StepTexts.DialogIntro] = "Choose the parts to add to the calculation. Flat sheet-metal parts are ticked by default; bent parts and non-sheet parts are for information only and are not added to the calculation.",
        [StepTexts.DialogMarkingHint] = "STEP carries no marking lines: a STEP file gives the outlines and holes of the part only; the marking and auxiliary lines of a DXF (cut time, pierces) are absent. Add marking by hand when needed.",
        [StepTexts.ColName] = "Name",
        [StepTexts.ColFile] = "File",
        [StepTexts.ColQuantity] = "Quantity",
        [StepTexts.ColThickness] = "Thickness mm",
        [StepTexts.ColSize] = "Size mm",
        [StepTexts.ColHoles] = "Holes",
        [StepTexts.ColCutLength] = "Cut m",
        [StepTexts.ColFlags] = "Features",
        [StepTexts.ColStatus] = "Status",
        [StepTexts.SelectFlat] = "Select all flat",
        [StepTexts.SelectNone] = "Clear selection",
        [StepTexts.AddToCalculation] = "✓  Add to calculation",
        [StepTexts.Cancel] = "Cancel",
        [StepTexts.MultiplierLabel] = "Number of assemblies (multiplies the quantities):",
        [StepTexts.MergeCheck] = "Merge parts with the same shape",
        [StepTexts.MergeHint] = "Parts with the same shape and thickness go on one row (the names stay in the tooltip). A mirror image (left / right) is never merged.",
        [StepTexts.DialogSummary] = "{0} files, {1} rows; {2} rows selected, {3} pcs in total",
        [StepTexts.QuantityInvalid] = "The quantity of part \"{0}\" must be a positive whole number.",
        [StepTexts.QuantityInvalidTitle] = "Invalid quantity",

        // Rea olek
        [StepTexts.StatusFlat] = "Flat part",
        [StepTexts.StatusFlatFlags] = "Flat part – check: {0}",
        [StepTexts.StatusSurface] = "2D surface – no thickness, select the thickness (the selected thickness is used)",
        [StepTexts.StatusBent] = "Bent part – needs unfolding; import the flat-pattern DXF",
        [StepTexts.StatusTube] = "Tube / profile – support coming",
        [StepTexts.StatusNotSheet] = "Not a sheet-metal part",
        [StepTexts.StatusNotSheetWhy] = "Not a sheet-metal part – {0}",
        [StepTexts.StatusSharpBend] = "Sharp bend – import the flat-pattern DXF",
        [StepTexts.StatusError] = "Analysis failed: {0}",
        [StepTexts.StatusFileNotFound] = "File not found",
        [StepTexts.StatusFileFailed] = "The STEP file could not be read: {0}",
        [StepTexts.StatusFileUnreadable] = "The STEP file could not be read: the file is damaged, truncated or not a STEP file",
        [StepTexts.StatusFileTimedOut] = "The analysis did not finish in {0} seconds – the file was skipped",
        [StepTexts.StatusFileCrashed] = "The analysis worker crashed on this file ({0}) – the file was skipped",
        [StepTexts.StatusEmptyFile] = "No parts were found in the file",
        [StepTexts.DetailBent] = "{0} bends, inner radius {1} mm, thickness {2} mm, sheet area ≈ {3} mm² (volume / thickness)",
        [StepTexts.DetailNotSheet] = "Size ≈ {0} mm",
        [StepTexts.DetailSharpBend] = "Constant thickness {0} mm ({1} % of the surface lies in plane pairs of that distance) but no bend radius: a sharp bend (folded edge) or a rolled section. Unfolding is not done: import the flat-pattern DXF.",
        [StepTexts.ReasonOutsideSlab] = "{0} % of the volume lies outside the plate (boss, edge strip or bend)",
        [StepTexts.ReasonFoldedLip] = "an edge of the plate stands up from the plate (edge strip or sharp bend)",
        [StepTexts.ReasonRim] = "an edge of the plate stands {0} mm up from the plate (edge strip lower than the plate thickness of {1} mm, not a bend)",
        [StepTexts.ReasonBendZone] = "there is a bend zone next to the plate",
        [StepTexts.ReasonFill] = "the volume does not match a plate (fill {0} %)",
        [StepTexts.ReasonNarrowBar] = "narrow bar (width below 1.5 × thickness)",
        [StepTexts.ReasonBlock] = "compact body, all three dimensions are of the same order",
        [StepTexts.ReasonThin] = "thin body, but no two large parallel faces were found",
        [StepTexts.DetailInstances] = "{0} pcs in the file",

        // Osalise sügavusega tunnused
        [StepTexts.FlagCountersink] = "countersink",
        [StepTexts.FlagCounterbore] = "counterbore (recess)",
        [StepTexts.FlagPocket] = "pocket (blind recess)",
        [StepTexts.FlagEngraving] = "engraving",
        [StepTexts.FlagBevel] = "chamfer / bevel",
        [StepTexts.FlagConicalRecess] = "conical recess",
        [StepTexts.FlagEdgeRound] = "edge rounding",
        [StepTexts.FlagStepNotch] = "step / notch",
        [StepTexts.FlagThread] = "thread or complex surface",
        [StepTexts.FlagBoss] = "raised pad / boss",
        [StepTexts.FlagLargeRecess] = "large recess (stepped surface)",
        [StepTexts.FlagOther] = "other partial feature",

        // Märkused
        [StepTexts.NoteSource] = "STEP file {0}: {1} pcs in the file.",
        [StepTexts.NoteNoMarking] = "Marking lines do not come from STEP – add marking by hand when needed. The cut time and pierces of a STEP row are therefore lower than those of the same part's DXF when that DXF has marking or auxiliary lines.",
        [StepTexts.NoteFeatures] = "Partial-depth features (not cut through, no price added): {0}. Add them as an additional operation if needed.",
        [StepTexts.NoteSurface] = "The STEP holds only a 2D surface: there is no thickness. The thickness selected in the calculation is used; if no thickness is selected, select one (the row thickness is then 0 and no price is calculated). Check the material and thickness.",
        [StepTexts.NoteMirror] = "Mirror image of part \"{0}\" (left / right): the shape is kept separately, the quantities are not merged.",
        [StepTexts.NoteMerged] = "Merged parts with the same shape: {0}.",
        [StepTexts.NoteThick] = "Thick plate, t = {0} mm: check that it is cut from plate and not sawn from bar.",
        [StepTexts.NoteBarLike] = "Bar-like cross-section (width / thickness = {0}): check that this is a plate part.",
        [StepTexts.NoteOuterLoops] = "{0} separate outer outlines: are these separate parts?",
        [StepTexts.NoteLoopGap] = "The contour has a gap of {0} mm.",
        [StepTexts.NoteManyPoints] = "The contour has {0} points, more than the nesting allows.",
        [StepTexts.NoteWorker] = "STEP analysis: {0}",
        [StepTexts.NoteThinWeb] = "A thin web ({0} mm) under a pocket: it is treated as cut through (a hole in the profile), as the laser would cut it. Check whether the pocket should stay uncut.",
        [StepTexts.NoteSelectedThickness] = "The STEP thickness {0} mm differs from the thickness {1} mm selected in the calculation: the row thickness is the STEP's own ({0} mm), the price, weight and cutting time are calculated from the {0} mm entry of the selected material, and the thickness selection does not change the row.",
        [StepTexts.NoteNoThicknessEntry] = "The selected material has no {0} mm entry: the price, weight and cutting time are not calculated (the entry of another thickness is not used as a substitute). Add a {0} mm entry to the materials table, select another material or change the row thickness.",

        // Kalkulatsiooni leht
        [StepTexts.ImportTitle] = "STEP import",
        [StepTexts.PickTitle] = "Select DWG, DXF, BOX or STEP part files",
        [StepTexts.PickFilter] = "Parts (*.dwg;*.dxf;*.box;*.step;*.stp)|*.dwg;*.dxf;*.box;*.step;*.stp|DWG (*.dwg)|*.dwg|DXF (*.dxf)|*.dxf|BySoft BOX (*.box)|*.box|STEP (*.step;*.stp)|*.step;*.stp",
        [StepTexts.RuntimePythonMissing] = "STEP import needs the import engine (Python 3.11–3.13). Run Setup-Import.cmd step in the program folder and try again.",
        [StepTexts.RuntimeComponentMissing] = "STEP support is not installed. Run Setup-Import.cmd step in the program folder (downloads OpenCascade, about 45 MB) and try again.",
        [StepTexts.RuntimeFilesMissing] = "The STEP worker files (ImportTools\\step) are missing from the program folder. Reinstall the program.",
        [StepTexts.RuntimeFailed] = "The STEP analysis failed: {0}",
        [StepTexts.RuntimeComponentBroken] = "STEP support (OpenCascade) is installed but does not start: {0}. Reinstalling does not fix this; the check of Setup-Import.cmd step (--check) shows the same reason.",
        [StepTexts.RuntimePathTooLong] = "Windows does not load the OpenCascade libraries because the path of the import runtime folder is too long. Install the import runtime in a folder with a shorter path (Setup-Import.cmd step uses %LOCALAPPDATA%\\Calculaator\\import-runtime by default).",
        [StepTexts.ProgressHeader] = "Analysing STEP files",
        [StepTexts.ProgressReading] = "Analysing file {0} / {1}: {2}",
        [StepTexts.ProgressCancelling] = "Cancelling… (the STEP worker is being stopped)",
        [StepTexts.ImportCancelled] = "The STEP import was cancelled.",
        [StepTexts.SummaryAdded] = "{0} rows added; the quantity of {1} parts was added to an existing row.",
        [StepTexts.SummarySkipped] = "Skipped: {0} bent, {1} tube / profile / other, {2} files could not be read.",
        [StepTexts.SummaryFailedFiles] = "Failed files:",
        [StepTexts.SummaryPending] = "Check the \"Import\" column of the calculation table: partial-depth features and warnings are in the tooltip.",

        // Programmi info
        [AboutThirdPartyStep] = "STEP import uses the Open CASCADE Technology (OCCT) library (LGPL-2.1 with the Open CASCADE exception) through the OCP bindings (Apache-2.0); the optional component is installed by Setup-Import.cmd step.",
    };

    /// <summary>„Programmi info” kolmanda osapoole märkus STEP-komponendi kohta.</summary>
    public const string AboutThirdPartyStep = "STEP-import kasutab Open CASCADE Technology (OCCT) teeki (LGPL-2.1 koos Open CASCADE erandiga) OCP sidemete (Apache-2.0) kaudu; valikulise komponendi paigaldab Setup-Import.cmd step.";
}
