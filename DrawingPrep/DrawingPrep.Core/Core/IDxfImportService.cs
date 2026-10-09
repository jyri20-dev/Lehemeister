using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

public interface IDxfImportService
{
    /// <summary>Imports the part only; findings are copied to Part.SourceMeta ("import_status", "import_diagnostics").</summary>
    Task<Part> ImportAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>Imports the part with every finding and the units decision. Runs off the calling thread.</summary>
    Task<DxfParseResult> ParseAsync(string filePath, DxfImportOptions? options = null, CancellationToken cancellationToken = default);
}

/// <summary>Choices confirmed by the user. A null scale reads drawing units as millimetres, unconfirmed.
/// A null join tolerance closes chain-end gaps up to the importer's default (0.25 mm); a positive value in mm
/// replaces it (the drawing cleaner passes its join field).</summary>
public sealed record DxfImportOptions(double? UnitScaleToMm = null, double? JoinToleranceMm = null);
