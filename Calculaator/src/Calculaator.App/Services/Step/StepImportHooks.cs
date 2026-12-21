using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Seams of the interactive STEP import (<c>CalcPage.ImportStepFilesAsync</c>) and of the mixed CAD selection (<c>CalcPage.ImportCadFilesAsync</c>) for tests, in the style of
/// <c>FinalCheckGate.TestDecision</c>: all are null in the program. A test sets them so that the import runs without a window, a
/// message box or a Python installation, and clears them afterwards.</summary>
public static class StepImportHooks
{
    /// <summary>Replaces the lookup of the installed runtime and the creation of the service (a test returns a service whose worker is a stub).</summary>
    public static Func<StepImportSettings, (StepImportService? Service, StepRuntimeStatus Status)>? ServiceFactory { get; set; }

    /// <summary>Shows the parts dialog without a window: the test fills the choice (<see cref="Views.StepPartsDialog.Rows"/>) and returns true
    /// for "add to the calculation".</summary>
    public static Func<Views.StepPartsDialog, bool?>? ShowParts { get; set; }

    /// <summary>Takes the message boxes of the import (text, caption, icon); with this set no message box is shown.</summary>
    public static Action<string, string, MessageBoxImage>? Message { get; set; }

    /// <summary>True: no progress window (tests). The cancellation token still works.</summary>
    public static bool NoProgressWindow { get; set; }

    /// <summary>The DWG files of a mixed selection (<c>CalcPage.ImportCadFilesAsync</c>) go through this instead of Jüri's modal batch cleaner window: it returns the
    /// cleaned parts, or null for "the user cancelled".</summary>
    public static Func<string[], List<Core.Models.Part>?>? CleanDwg { get; set; }

    /// <summary>The DXF units dialog of a mixed selection is replaced by this (the files that were read with their results, so that the test can confirm the proposed
    /// scale of a file as the dialog does by default; true = confirmed, false = cancelled).</summary>
    public static Func<IReadOnlyList<(string File, Core.Models.DxfParseResult Result)>, bool>? ConfirmUnits { get; set; }

    /// <summary>S1: the sorter dialog "Joonise detailid" is replaced by this (the test ticks rows and calls Choose; true = accepted).</summary>
    public static Func<Views.SortedPartsDialog, bool?>? ShowSorterParts { get; set; }

    /// <summary>S1: the folder of the sorter (exported part files, work folders) instead of %LOCALAPPDATA%\FinestSteelCalculator\Sorter.</summary>
    public static string? SorterRoot { get; set; }

    /// <summary>S2: the contour choice window is replaced by this (the test calls HoverAsync/ChooseAsync with drawing coordinates; true = chosen).</summary>
    public static Func<Views.ContourPickWindow, bool?>? ShowContourPick { get; set; }

    public static void Reset()
    {
        CleanDwg = null;
        ConfirmUnits = null;
        ServiceFactory = null;
        ShowParts = null;
        ShowSorterParts = null;
        SorterRoot = null;
        ShowContourPick = null;
        Message = null;
        NoProgressWindow = false;
    }
}
