using System.Runtime.InteropServices;

namespace FinestSteelCalculator.App.Wpf;

/// <summary>
/// Teegi enda logiliides (E4, M3). Teek ei tea Calculaatori <c>AppLogger</c>-ist ega korrastaja <c>Diagnostics</c>-ist: iga rida läheb <see cref="Sink"/>-ile
/// ja, kui host on logikausta seadnud (<see cref="SetLogDirectory"/>), ka faili <c>app.log</c> samas vormingus mis Calculaatoris.
/// Host ühendab selle oma logiga: Calculaator seab <see cref="Sink"/>, <see cref="DirectoryResolver"/> ja <see cref="OutOfMemorySink"/>
/// (<c>DrawingPrepHost.Configure</c>), korrastaja seab <see cref="Sink"/> ja vajadusel <see cref="SetLogDirectory"/>.
/// Logimine ei tohi kunagi analüüsi katkestada: iga viga (halb tee, lukus fail, õigused, hosti erind) neelatakse.
/// </summary>
public static class DrawingPrepLog
{
    /// <summary>Keskkonnamuutuja, mille kaudu vanem annab DWG teisendusprotsessile oma logikausta (sama nimi, mida Calculaatori <c>AppLogger</c> loeb).</summary>
    public const string LogDirectoryVariable = "CALCULAATOR_LOG_DIR";

    private static readonly object Gate = new();
    private static string? _directory;

    /// <summary>Saab (kategooria, teade) iga logirea kohta. Host-i erind neelatakse.</summary>
    public static Action<string, string>? Sink { get; set; }

    /// <summary>Hosti oma logikaust, kui <see cref="SetLogDirectory"/> pole kutsutud (Calculaatoris <c>AppLogger.LogDirectory</c>). null või erind = ajutine kaust.</summary>
    public static Func<string?>? DirectoryResolver { get; set; }

    /// <summary>Mälu otsasaamise kirje hosti viisil (Calculaatoris <c>AppLogger.LogOutOfMemory</c> koos hädaolukorra reserviga). null = tavaline logirida.</summary>
    public static Action<string, Exception, string?>? OutOfMemorySink { get; set; }

    /// <summary>Kaust, kuhu host logi kirjutab (<see cref="SetLogDirectory"/>, siis <see cref="DirectoryResolver"/>); null, kui hostil logikausta pole.</summary>
    public static string? ConfiguredLogDirectory
    {
        get
        {
            var set = _directory;
            if (set != null) return set;
            try { var resolved = DirectoryResolver?.Invoke(); if (!string.IsNullOrWhiteSpace(resolved)) return resolved; } catch (Exception) { }
            return null;
        }
    }

    /// <summary>Kaust, kuhu teegi (ja tema alamprotsessi) logi kuulub: <see cref="ConfiguredLogDirectory"/> või ajutine kaust.</summary>
    public static string LogDirectory => ConfiguredLogDirectory ?? Path.Combine(Path.GetTempPath(), "DrawingPrep");

    public static string LogFilePath => Path.Combine(LogDirectory, "app.log");

    /// <summary>Teegi enda logifail: kirjutatakse ainult siis, kui kaust on siin seatud. null = ei kirjuta faili (rida läheb ainult <see cref="Sink"/>-ile).</summary>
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
                try { Directory.CreateDirectory(dir); File.AppendAllText(Path.Combine(dir, "app.log"), line + Environment.NewLine); }
                catch (Exception) { }
            }
        }
        try { Sink?.Invoke(category, message); } catch (Exception) { }
    }

    public static void LogException(string category, Exception ex, string? context = null)
        => Log(category, (context == null ? "" : context + ": ") + ex.GetType().Name + ": " + ex.Message);

    /// <summary>OutOfMemoryException (ka InsufficientMemoryException) selles või ühes sisemises erindis, ka AggregateException-i sees.</summary>
    public static bool IsOutOfMemory(Exception? exception)
    {
        for (int depth = 0; exception != null && depth < 20; exception = exception.InnerException, depth++)
        {
            if (exception is OutOfMemoryException) return true;
            if (exception is AggregateException aggregate && aggregate.InnerExceptions.Any(inner => IsOutOfMemory(inner))) return true;
        }
        return false;
    }

    public static void LogOutOfMemory(string category, Exception ex, string? context = null)
    {
        var host = OutOfMemorySink;
        if (host != null)
        {
            try { host(category, ex, context); return; } catch (Exception) { /* hosti kirje ebaõnnestus: tavaline rida allpool */ }
        }
        try { Log(category, "Mälu sai otsa" + (context == null ? "" : " (" + context + ")") + ": " + ex.Message); } catch (Exception) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    /// <summary>Arvuti mälu (MB): kogu ja vaba füüsiline mälu, vaba kinnistatav mälu (RAM + saalefail), DWG alamprotsessi mälupiiri jaoks; null, kui Windows ei vasta (siis vaikepiir).</summary>
    public static (long TotalMb, long FreeMb, long CommitFreeMb)? SystemMemory()
    {
        try
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref status)) return null;
            return ((long)(status.TotalPhys / 1048576), (long)(status.AvailPhys / 1048576), (long)(status.AvailPageFile / 1048576));
        }
        catch (Exception)
        {
            return null;
        }
    }
}
