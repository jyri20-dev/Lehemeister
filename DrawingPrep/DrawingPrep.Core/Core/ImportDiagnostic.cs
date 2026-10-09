namespace FinestSteelCalculator.Core.Models;

/// <summary>How much an import finding matters. Warning and Blocking mean the part needs attention;
/// Blocking means the geometry or cut length cannot be trusted until someone fixes or confirms it.</summary>
public enum ImportSeverity { Info = 0, Warning = 1, Blocking = 2 }

/// <summary>One import finding with an Estonian message, e.g. an excluded layer or an open contour.</summary>
public sealed record ImportDiagnostic(ImportSeverity Severity, string Code, string Message)
{
    public string Symbol => Severity switch { ImportSeverity.Blocking => "⛔", ImportSeverity.Warning => "⚠", _ => "ℹ" };
    public override string ToString() => $"{Symbol} {Message}";
}
