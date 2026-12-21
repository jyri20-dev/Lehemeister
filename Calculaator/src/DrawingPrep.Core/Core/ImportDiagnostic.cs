namespace FinestSteelCalculator.Core.Models;

/// <summary>How much an import finding matters. Warning and Blocking mean the part needs attention;
/// Blocking means the geometry or cut length cannot be trusted until someone fixes or confirms it.</summary>
public enum ImportSeverity { Info = 0, Warning = 1, Blocking = 2 }

/// <summary>One import finding with an Estonian message, e.g. an excluded layer or an open contour. <see cref="MessageEn"/> is its English twin
/// (2.7.28: the DWG cleaner shows the finding in the language of the interface, see <see cref="Text"/>); <see cref="Message"/> and <see cref="ToString"/>
/// stay Estonian (SourceMeta, the Import column of the calculation, logs).</summary>
public sealed record ImportDiagnostic(ImportSeverity Severity, string Code, string Message, string? MessageEn = null)
{
    public string Symbol => Severity switch { ImportSeverity.Blocking => "⛔", ImportSeverity.Warning => "⚠", _ => "ℹ" };
    public override string ToString() => $"{Symbol} {Message}";

    /// <summary>The message in the language of the interface: English for "en" when the finding has an English twin, otherwise the Estonian message.</summary>
    public string Text(string? language) => Common.BilingualText.Pick(Message, MessageEn, language);
}
