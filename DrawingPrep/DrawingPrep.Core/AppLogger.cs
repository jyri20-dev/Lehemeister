namespace FinestSteelCalculator.App.Wpf;

/// <summary>
/// Korrastaja asendus Calculaatori staatilisele AppLogger-ile (src/Calculaator.App/AppLogger.cs): ainult liikmed, mida teegi failid ja nende
/// kontrollid kasutavad. Rida on sama vorminguga mis Calculaatoris. Faili kirjutatakse ainult siis, kui SetLogDirectory on kutsutud; iga rida antakse
/// edasi Sink-ile (korrastajas Diagnostics). Logimine ei tohi kunagi analüüsi katkestada.
/// </summary>
public static class AppLogger
{
    private static readonly object Gate = new();
    private static string? _directory;

    /// <summary>Saab (kategooria, teade) iga logirea kohta.</summary>
    public static Action<string, string>? Sink { get; set; }

    public static string LogDirectory => _directory ?? Path.Combine(Path.GetTempPath(), "DrawingPrep");
    public static string LogFilePath => Path.Combine(LogDirectory, "app.log");
    public static void SetLogDirectory(string? directory) => _directory = string.IsNullOrWhiteSpace(directory) ? null : directory;

    public static void Log(string message) => Log("General", message);

    public static void Log(string category, string message)
    {
        var dir = _directory;   // kohalik koopia: SetLogDirectory(null) teisest lõimest ei tohi kausta kontrolli ja kirjutamise vahel nulliks muuta
        if (dir != null)
        {
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{category}] {message}";
            lock (Gate)
            {
                // Mis tahes viga (halb tee, lukus fail, õigused) neelatakse: logimine ei tohi analüüsi katkestada (nagu Calculaatori originaalis).
                try { Directory.CreateDirectory(dir); File.AppendAllText(Path.Combine(dir, "app.log"), line + Environment.NewLine); }
                catch (Exception) { }
            }
        }
        try { Sink?.Invoke(category, message); } catch (Exception) { }
    }

    public static void LogException(string category, Exception ex, string? context = null)
        => Log(category, (context == null ? "" : context + ": ") + ex.GetType().Name + ": " + ex.Message);

    public static bool IsOutOfMemory(Exception? e) => e is OutOfMemoryException || e?.InnerException is OutOfMemoryException;

    public static void LogOutOfMemory(string category, Exception ex, string? context = null)
        => Log(category, "Mälu sai otsa" + (context == null ? "" : " (" + context + ")") + ": " + ex.Message);

    /// <summary>Calculaatoris arvuti mälu DWG alamprotsessi piiri jaoks; korrastajas alamprotsessi veel pole (E3), seega null = vaikepiir.</summary>
    public static (long TotalMb, long FreeMb, long CommitFreeMb)? SystemMemory() => null;
}
