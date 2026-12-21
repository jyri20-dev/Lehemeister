namespace FinestSteelCalculator.Core.Common;

/// <summary>2.7.28 (rühm dwgtekst): messages that Core and Infrastructure produce and that the application shows in the language of the interface (the DWG
/// cleaner: rows, status line, DXF import findings). The Estonian text stays what it always was (<see cref="Exception.Message"/>, <c>ImportDiagnostic.Message</c>:
/// logs, SourceMeta, tests); the English twin travels with it and is picked at the place where the text is shown. A caller that does not ask for English
/// sees the Estonian text unchanged.</summary>
public static class BilingualText
{
    /// <summary>The key of the English twin in <see cref="Exception.Data"/>.</summary>
    public const string EnglishKey = "MessageEn";

    /// <summary>Gives an exception its English twin (the Estonian <see cref="Exception.Message"/> is not touched); returns the same exception for <c>throw</c>.</summary>
    public static TException WithEnglish<TException>(this TException exception, string english) where TException : Exception
    {
        exception.Data[EnglishKey] = english;
        return exception;
    }

    /// <summary>The message of the exception in the language: the English twin for "en" when there is one, otherwise the (Estonian) message.</summary>
    public static string Of(Exception exception, string? language)
        => language == "en" && exception.Data[EnglishKey] is string english && english.Length > 0 ? english : exception.Message;

    /// <summary>The text in the language: <paramref name="english"/> for "en" when there is one, otherwise <paramref name="estonian"/>.</summary>
    public static string Pick(string estonian, string? english, string? language)
        => language == "en" && !string.IsNullOrEmpty(english) ? english : estonian;
}
