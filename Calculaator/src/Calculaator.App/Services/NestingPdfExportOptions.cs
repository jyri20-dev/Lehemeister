namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Fields intentionally omitted from a customer-facing nesting report.</summary>
public sealed record NestingPdfExportOptions(
    bool HideMachine = false,
    bool HideCutTime = false,
    bool HideRemnant = false,
    bool HideMaterialArea = false,
    bool HideUtilization = false,
    bool HidePartSpacing = false)
{
    public bool HasHiddenFields => HideMachine || HideCutTime || HideRemnant ||
        HideMaterialArea || HideUtilization || HidePartSpacing;
}
