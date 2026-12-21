using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FinestSteelCalculator.App.Wpf;

/// <summary>
/// Rakenduse loger: hoiab kirjed mälus ja kirjutab need ka faili.
/// 2.7.17: viimase võimaluse kirjed (<see cref="LogFatal"/>, <see cref="LogOutOfMemory"/>), viimaste first-chance erindite ring
/// ja logikausta ülekirjutus testidele (<see cref="SetLogDirectory"/> või keskkonnamuutuja CALCULAATOR_LOG_DIR).
/// </summary>
public static class AppLogger
{
    private static readonly List<string> _lines = new();
    private static readonly object _lock = new();
    private static readonly object _fileLock = new();
    private static string? _directoryOverride = NormalizeDirectory(Environment.GetEnvironmentVariable("CALCULAATOR_LOG_DIR"));

    private static string? NormalizeDirectory(string? directory) => string.IsNullOrWhiteSpace(directory) ? null : directory.Trim();

    /// <summary>Testid ja mõõterakised: logi (app.log, seansi märgid) läheb antud kausta, mitte kasutaja profiili. null = vaikimisi.</summary>
    public static void SetLogDirectory(string? directory)
    {
        _directoryOverride = NormalizeDirectory(directory);
        _emergencyPath = null;                                   // hädaolukorra kirje tee arvutatakse uue kausta järgi
        ResetPendingFileLines();                                 // eelmise kausta kinniseks jäänud failile ootavad read ei kuulu uude
    }

    public static string LogDirectory
    {
        get
        {
            var dir = _directoryOverride ?? System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FinestSteelCalculator",
                "Logs");
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogFilePath => System.IO.Path.Combine(LogDirectory, "app.log");

    public static void Log(string message) => Log("General", message);

    public static void Log(string category, string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{category}] {message}";
        lock (_lock)
        {
            _lines.Add(line);
            if (_lines.Count > 5000)
                _lines.RemoveRange(0, Math.Min(250, _lines.Count));
        }

        AppendToFile(line + Environment.NewLine);
    }

    // Faili kirjutamine (ülevaatuse parandus): teine programm (redaktor, varukoopia, viirusetõrje) võib app.log-i pikalt kinni hoida.
    // 2.7.16 loobus kohe (rida kadus); esimene 2.7.17 versioon kordas igal real 3 × 15 ms – 787 lehe rida UI-lõimes = 40 s külmunud.
    // Nüüd: terve fail hea → üks kirjutus; esimene ebaõnnestumine kordab lühidalt (üürike jagamisviga), siis loetakse fail
    // „kinniseks” ja järgmised read ootavad mälus (järjekorras), faili proovitakse uuesti alles pausi järel (100 ms, kahekordistub
    // kuni 2 s) ja ilma ootamiseta; esimene kirjutus, mis faili kätte saab, paneb ootel read ette. Viimase võimaluse kirje
    // (LogFatal, LogOutOfMemory) ootab faili kauem ega arvesta pausiga – protsess on lõppemas, kirje peab faili jõudma.
    private const int PendingCharLimit = 4_000_000;
    private const int FirstPauseMs = 100, MaxPauseMs = 2000;
    private static readonly StringBuilder _pending = new();
    private static int _pendingDropped;
    private static long _fileRetryAt;                            // Environment.TickCount64, millest alates faili uuesti proovitakse
    private static int _pauseMs;                                 // 0 = fail oli viimati vaba
    [ThreadStatic] private static bool _urgent;

    /// <summary>Sünkroonne lisamine faili; ei viska ega peata rakendust kauemaks kui üheks lühikeseks korduseks.</summary>
    private static void AppendToFile(string text)
    {
        try
        {
            bool urgent = _urgent;
            lock (_fileLock)
            {
                long now = Environment.TickCount64;
                if (!urgent && _pauseMs > 0 && now < _fileRetryAt)
                {
                    QueuePending(text);                          // fail on teadaolevalt kinni: ei proovita ega oodata
                    return;
                }
                string payload = text;
                if (_pending.Length > 0 || _pendingDropped > 0)
                {
                    var all = new StringBuilder(_pending.Length + text.Length + 120);
                    all.Append(_pending);
                    if (_pendingDropped > 0)
                        all.Append($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [Logger] {_pendingDropped} rida jäi failist välja – app.log oli kinni ja ootel ridade mälupuhver sai täis (mälus olev logi on täielik)").Append(Environment.NewLine);
                    payload = all.Append(text).ToString();
                }
                // Esimene ebaõnnestumine ja viimase võimaluse kirje kordavad; pausi järel proovitakse ainult üks kord (ei oodata).
                int retries = urgent ? 20 : _pauseMs == 0 ? 3 : 0, wait = urgent ? 25 : 15;
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        System.IO.File.AppendAllText(LogFilePath, payload);
                        _pending.Clear();
                        _pendingDropped = 0;
                        _pauseMs = 0;
                        return;
                    }
                    catch (IOException) when (attempt < retries)
                    {
                        Thread.Sleep(wait);
                    }
                    catch (Exception)
                    {
                        // Kinni (või muul põhjusel kirjutamatu) fail: pausi järgi ootab nii ootel järjekord kui see rida mälus.
                        _pauseMs = _pauseMs == 0 ? FirstPauseMs : Math.Min(MaxPauseMs, _pauseMs * 2);
                        _fileRetryAt = Environment.TickCount64 + _pauseMs;
                        QueuePending(text);
                        return;
                    }
                }
            }
        }
        catch
        {
        }
    }

    /// <summary>Kirjutab faili mälus ootavad read (app.log oli hetkeks kinni, järgmist logikirjet ei tulnud): seansi lõpp ja muud
    /// kohad, kus protsess võib kohe lõppeda. Ootab faili kuni poole sekundi (nagu viimase võimaluse kirje), ei viska kunagi.</summary>
    public static void FlushPending()
    {
        bool wasUrgent = _urgent;
        try
        {
            lock (_fileLock)
                if (_pending.Length == 0 && _pendingDropped == 0) return;
            _urgent = true;
            AppendToFile(string.Empty);
        }
        catch
        {
        }
        finally { _urgent = wasUrgent; }
    }

    private static void ResetPendingFileLines()
    {
        lock (_fileLock)
        {
            _pending.Clear();
            _pendingDropped = 0;
            _pauseMs = 0;
            _fileRetryAt = 0;
        }
    }

    private static void QueuePending(string text)
    {
        if (_pending.Length + text.Length > PendingCharLimit) { _pendingDropped++; return; }
        _pending.Append(text);
    }

    public static List<string> GetLines()
    {
        lock (_lock)
            return new List<string>(_lines);
    }

    public static List<string> ReloadFromFile()
    {
        try
        {
            if (!System.IO.File.Exists(LogFilePath))
                return GetLines();

            var fileLines = System.IO.File.ReadAllLines(LogFilePath).ToList();
            lock (_lock)
            {
                _lines.Clear();
                _lines.AddRange(fileLines.TakeLast(5000));
                return new List<string>(_lines);
            }
        }
        catch
        {
            return GetLines();
        }
    }

    public static string ExportSnapshot(string? targetFilePath = null)
    {
        var target = string.IsNullOrWhiteSpace(targetFilePath)
            ? System.IO.Path.Combine(LogDirectory, $"app_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt")
            : targetFilePath;

        try
        {
            var lines = ReloadFromFile();
            System.IO.File.WriteAllText(target, string.Join(Environment.NewLine, lines));
            return target;
        }
        catch
        {
            return string.Empty;
        }
    }


    /// <summary>Erind logisse tervikuna: <c>ex.ToString()</c> annab kõik sisemised erindid koos nende pinudega (2.7.16 kirjutas
    /// ainult välise pinu ja ühe sisemise erindi sõnumi).</summary>
    public static void LogException(string category, Exception ex, string? context = null)
    {
        if (ex == null)
        {
            Log(category, string.IsNullOrWhiteSpace(context) ? "Unknown exception" : context!);
            return;
        }

        var prefix = string.IsNullOrWhiteSpace(context) ? string.Empty : context!.Trim() + ": ";
        Log(category, $"{prefix}{ex.GetType().Name}: {ex.Message}");

        string details;
        try { details = ex.ToString(); }
        catch (Exception describeError) { details = $"{ex.GetType().FullName}: (ToString ebaõnnestus: {describeError.GetType().Name})"; }
        AppendToFile(details + Environment.NewLine);
    }

    public static void Clear()
    {
        lock (_lock)
            _lines.Clear();
        ResetPendingFileLines();

        try
        {
            if (System.IO.File.Exists(LogFilePath))
                System.IO.File.Delete(LogFilePath);
        }
        catch
        {
        }
    }

    // ── 2.7.17 (U1): viimase võimaluse logimine ─────────────────────────────────────────────────────────────────────

    private const int FirstChanceCapacity = 50;
    private static readonly (DateTime Time, int Thread, Exception? Exception)[] _firstChance = new (DateTime, int, Exception?)[FirstChanceCapacity];
    private static readonly object _firstChanceLock = new();
    private static long _firstChanceCount;

    /// <summary>Viimased 50 first-chance erindit (ka kinni püütud). Pidevalt logida on neid liiga palju (nestingu ajal sadu oodatud
    /// erindeid), seepärast ainult ring mälus; <see cref="LogFatal"/> kirjutab selle välja. Käsitleja peab olema odav ega tohi
    /// ise erindit visata: salvestatakse ainult viide, tekst tehakse alles väljakirjutamisel.</summary>
    public static void NoteFirstChance(Exception exception)
    {
        if (exception == null) return;
        lock (_firstChanceLock)
        {
            _firstChance[(int)(_firstChanceCount % FirstChanceCapacity)] = (DateTime.Now, Environment.CurrentManagedThreadId, exception);
            _firstChanceCount++;
        }
    }

    /// <summary>Ringi sisu vanemast uuemani, üks rida erindi kohta (tüüp, sõnum, viskamise koht).</summary>
    public static List<string> FirstChanceSnapshot()
    {
        (DateTime Time, int Thread, Exception? Exception)[] copy;
        long count;
        lock (_firstChanceLock)
        {
            copy = ((DateTime, int, Exception?)[])_firstChance.Clone();
            count = _firstChanceCount;
        }
        var lines = new List<string>();
        long first = Math.Max(0, count - FirstChanceCapacity);
        for (long i = first; i < count; i++)
        {
            var (time, thread, exception) = copy[(int)(i % FirstChanceCapacity)];
            if (exception == null) continue;
            string text;
            try
            {
                string message = exception.Message ?? string.Empty;
                if (message.Length > 300) message = message[..300] + "…";
                string where = FirstStackLine(exception);
                text = $"{exception.GetType().FullName}: {message.Replace('\r', ' ').Replace('\n', ' ')}{(where.Length > 0 ? " @ " + where : string.Empty)}";
            }
            catch (Exception) { text = exception.GetType().FullName ?? "erind"; }
            lines.Add($"#{i + 1} {time:HH:mm:ss.fff} thread={thread} {text}");
        }
        return lines;
    }

    private static string FirstStackLine(Exception exception)
    {
        string? stack = exception.StackTrace;
        if (string.IsNullOrEmpty(stack)) return string.Empty;
        int end = stack.IndexOf('\n');
        return (end < 0 ? stack : stack[..end]).Trim();
    }

    /// <summary>Kirjutab first-chance ringi logisse (viimase võimaluse kirje osa; integraator võib kutsuda ka mootorivea korral).</summary>
    public static void LogFirstChanceBuffer(string category, string reason)
    {
        var lines = FirstChanceSnapshot();
        long total = Interlocked.Read(ref _firstChanceCount);
        var text = new StringBuilder();
        text.Append($"Viimased first-chance erindid ({lines.Count}, kokku {total}) – {reason}");
        foreach (string line in lines) text.Append(Environment.NewLine).Append("    ").Append(line);
        Log(category, text.ToString());
    }

    /// <summary>Viimase võimaluse kirje: töötlemata erind väljaspool UI-lõime (AppDomain.UnhandledException) või jälgimata Task.
    /// Sünkroonne, ei sõltu kasutajaliidesest, ei viska kunagi. Sisu: allikas, IsTerminating, lõim, mälu, kogu erind ja – kui protsess
    /// lõpeb – first-chance ring ning märge seansi märgifaili.</summary>
    public static void LogFatal(string source, object? exceptionObject, bool isTerminating)
    {
        bool wasUrgent = _urgent;
        _urgent = true;                                          // fail võib olla kinni: kirje ootab seda kauem ega jää pausi taha
        try
        {
            if (exceptionObject is Exception oom && IsOutOfMemory(oom)) WriteEmergencyLine();
            var thread = Thread.CurrentThread;
            string details;
            try { details = exceptionObject?.ToString() ?? "(null)"; }
            catch (Exception describeError) { details = $"{exceptionObject?.GetType().FullName}: (ToString ebaõnnestus: {describeError.GetType().Name})"; }
            Log("Fatal", $"Töötlemata erind ({source}), IsTerminating={isTerminating}, thread={Environment.CurrentManagedThreadId}"
                + $" '{thread.Name}' pool={thread.IsThreadPoolThread} background={thread.IsBackground}; {MemoryStatus()}"
                + Environment.NewLine + details);
            if (isTerminating)
            {
                LogFirstChanceBuffer("Fatal", source);
                SessionJournal.NoteFatal(source);
            }
        }
        catch
        {
            try { WriteEmergencyLine(); } catch { }
        }
        finally { _urgent = wasUrgent; }
    }

    public static bool IsOutOfMemory(Exception? exception) => DrawingPrepLog.IsOutOfMemory(exception);   // 2.7.30: sama kontroll on joonisepuhastaja teegis

    // Mälupuuduse kirje ette eraldatud ressurssidega: baidid on valmis kodeeritud, tee on valmis arvutatud ja 2 MB reserv
    // vabastatakse enne kirjutamist, et faili avamiseks ja järgnevaks üksikasjalikuks kirjeks oleks ruumi.
    private static readonly byte[] EmergencyLine = Encoding.UTF8.GetBytes(
        "[OutOfMemory] Mälu sai otsa (OutOfMemoryException) – üksikasjad järgmisel real, kui nende kirjutamiseks mälu jätkus." + Environment.NewLine);
    private static byte[]? _memoryReserve;
    private static string? _emergencyPath;

    /// <summary>Kutsutakse käivitusel: eraldab mälureservi ja arvutab logifaili tee valmis.</summary>
    public static void PrepareEmergencyResources()
    {
        try
        {
            _memoryReserve ??= new byte[2 * 1024 * 1024];
            _emergencyPath = LogFilePath;
        }
        catch
        {
        }
    }

    private static void WriteEmergencyLine()
    {
        _memoryReserve = null;                                   // reserv prügikoristusele: järgmised eraldused mahuvad
        string path = _emergencyPath ??= LogFilePath;
        lock (_fileLock)
        {
            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 1, FileOptions.WriteThrough);
            stream.Write(EmergencyLine, 0, EmergencyLine.Length);
        }
    }

    /// <summary>OutOfMemoryException: kõigepealt ette valmistatud rida (ei vorminda ega eralda), siis üksikasjad ja mälu seis –
    /// kui need enam ei mahu, on esimene rida logis ikkagi olemas.</summary>
    public static void LogOutOfMemory(string category, Exception ex, string? context = null)
    {
        bool wasUrgent = _urgent;
        _urgent = true;
        try { WriteEmergencyLine(); } catch { }
        try
        {
            GC.Collect();
            LogException(category, ex, context);
            Log(category, "Mälu seis mälupuuduse järel: " + MemoryStatus());
            LogFirstChanceBuffer(category, "OutOfMemoryException");
            _memoryReserve ??= new byte[2 * 1024 * 1024];        // järgmise korra jaoks, kui mälu vabanes
        }
        catch
        {
        }
        finally { _urgent = wasUrgent; }
    }

    /// <summary>Arvuti mälu (MB): kogu ja vaba füüsiline mälu, vaba kinnistatav mälu (RAM + saalefail); null, kui Windows ei vasta. 2.7.30: koodi koht on joonisepuhastaja teek (<see cref="DrawingPrepLog.SystemMemory"/>).</summary>
    public static (long TotalMb, long FreeMb, long CommitFreeMb)? SystemMemory() => DrawingPrepLog.SystemMemory();
    /// <summary>Üks rida mälu seisust logikirjete ja nestingu südamelöökide jaoks: arvuti RAM ja vaba mälu, rakenduse enda mälu.</summary>
    public static string MemoryStatus()
    {
        var text = new StringBuilder();
        var system = SystemMemory();
        text.Append(system is { } s
            ? string.Create(CultureInfo.InvariantCulture, $"RAM {s.TotalMb} MB, vaba {s.FreeMb} MB, kinnistatav vaba {s.CommitFreeMb} MB")
            : "RAM teadmata");
        try
        {
            using var process = Process.GetCurrentProcess();
            text.Append(CultureInfo.InvariantCulture, $"; rakendus: private {process.PrivateMemorySize64 / 1048576} MB, working set {process.WorkingSet64 / 1048576} MB");
        }
        catch (Exception)
        {
            text.Append(CultureInfo.InvariantCulture, $"; rakendus: working set {Environment.WorkingSet / 1048576} MB");
        }
        text.Append(CultureInfo.InvariantCulture, $", hallatud {GC.GetTotalMemory(false) / 1048576} MB");
        return text.ToString();
    }
}

/// <summary>
/// 2.7.17 (U2) seansi märgid. Käivitusel „session start” (versioon, exe, PID, OS, mälu) ja märgifail <c>session_&lt;pid&gt;_&lt;aeg&gt;.run</c>
/// logikaustas; <see cref="End"/> kirjutab „session end” ja kustutab märgi. Järgmisel käivitusel alles olev märk, mille protsessi enam
/// ei ole, tähendab ootamatult lõppenud seanssi: app.log saab kirje „previous session ended abnormally” koos Windowsi rakenduslogi
/// sündmustega selle seansi algusest (.NET Runtime 1026/1025, Application Error 1000, Application Hang 1002 – ainus jälg pinu
/// ületäitumisest, natiivsest krahhist ja tapetud protsessist, mida ükski protsessisisene käsitleja ei näe), pooleli jäänud nestingu
/// (<see cref="NestRunStart"/> ilma <see cref="NestRunEnd"/>-ita) ja lahendaja töökaustade jääkidega. Kõik on parim võimalik katse:
/// ükski meetod ei viska erindit ja käivitust ei hoita kinni – kontroll jookseb taustal (<see cref="PreviousSessionCheck"/>).
/// </summary>
public static class SessionJournal
{
    /// <summary>Tekst, mille järgi ootamatu lõpu kirje app.log-ist leitakse.</summary>
    public const string AbnormalEndLogText = "previous session ended abnormally";
    /// <summary>Kasutajale näidatav teade (mitteblokeeriv riba peaaknas, <see cref="App.ShowStartupNotice"/>).</summary>
    public const string NoticeText = "Eelmine kord sulgus programm ootamatult – vt Logid";
    public const string SolverExeName = "packingsolver_irregular.exe";

    /// <summary>Testidele: Windowsi sündmuste lugeja asendus (seansi algus → sündmuste read). null = päris rakenduslogi.</summary>
    public static Func<DateTime, IReadOnlyList<string>>? WindowsEventReader { get; set; }
    /// <summary>Testidele: lahendaja töökaustade asukoht. null = %TEMP%\FinestSteelNest.</summary>
    public static string? NestTempDirectory { get; set; }
    /// <summary>Kui kohe pärast krahhi käivitades Windowsi sündmust veel ei ole (veateenus kirjutab selle mõne sekundiga), vaadatakse
    /// selle aja pärast üks kord uuesti. Null = ei vaadata.</summary>
    public static TimeSpan SecondLookDelay { get; set; } = TimeSpan.FromSeconds(15);
    /// <summary>Eelmise seansi kontroll (taustal); valmis Task, kui midagi kontrollida ei olnud.</summary>
    public static Task PreviousSessionCheck { get; private set; } = Task.CompletedTask;
    /// <summary>Teade, mida kasutajale üks kord näidata; null, kui eelmine seanss lõppes korralikult.</summary>
    public static string? PendingNotice { get; private set; }
    /// <summary>Tõstetakse taustalõimel, kui <see cref="PendingNotice"/> sai väärtuse.</summary>
    public static event Action<string>? NoticeReady;

    private static readonly object _gate = new();
    private static string? _markerPath;
    private static DateTime _started;
    private static int _runNumber;
    private static bool _runOpen;

    private sealed record Marker(string Path, int Pid, DateTime Start, string Version, string Exe, string ProcessName,
        string? OpenRun, string? Fatal, string? Ending);

    /// <summary>Seansi algus: märgib eelmised lõpumärgita seansid kontrollimiseks, kirjutab „session start” ja oma märgi.
    /// Kiire (kausta loend ja paar väikest faili); Windowsi sündmuste lugemine käib taustal.</summary>
    public static void Begin()
    {
        try
        {
            lock (_gate)
            {
                if (_markerPath != null) return;                  // seanss juba käib
                string dir = AppLogger.LogDirectory;
                var abnormal = new List<Marker>();
                foreach (string file in Directory.GetFiles(dir, "session_*.run"))
                {
                    var marker = ReadMarker(file);
                    if (marker == null) { TryDelete(file); continue; }
                    if (!IsAlive(marker)) abnormal.Add(marker);
                }
                string lastLine = abnormal.Count > 0 ? LastLogLine(AppLogger.LogFilePath) : string.Empty;
                PendingNotice = null;
                _started = DateTime.Now;
                _runNumber = 0;
                _runOpen = false;

                string exe = Environment.ProcessPath ?? string.Empty;
                AppLogger.Log("Session", string.Create(CultureInfo.InvariantCulture,
                    $"session start: Calculaator {Views.AboutWindow.Version}, exe={exe}, pid={Environment.ProcessId}, OS={RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}, .NET {Environment.Version}, cores={Environment.ProcessorCount}, {AppLogger.MemoryStatus()}"));

                string path = Path.Combine(dir, string.Create(CultureInfo.InvariantCulture, $"session_{Environment.ProcessId}_{_started:yyyyMMdd_HHmmssfff}.run"));
                File.WriteAllText(path, string.Create(CultureInfo.InvariantCulture,
                    $"pid={Environment.ProcessId}\nstart={_started:o}\nversion={Views.AboutWindow.Version}\nexe={exe}\nprocess={CurrentProcessName()}\n"));
                _markerPath = path;

                PreviousSessionCheck = abnormal.Count == 0
                    ? Task.CompletedTask
                    : Task.Run(() => ReportAbnormal(abnormal.OrderBy(m => m.Start).ToList(), lastLine));
            }
        }
        catch (Exception ex)
        {
            try { AppLogger.LogException("Session", ex, "Seansi alguse märkimine"); } catch { }
        }
    }

    /// <summary>Seansi korralik lõpp (App.OnExit): „session end” ja märgi kustutamine.</summary>
    public static void End(string reason = "normal exit")
    {
        try
        {
            lock (_gate)
            {
                if (_markerPath == null) return;
                AppLogger.Log("Session", string.Create(CultureInfo.InvariantCulture,
                    $"session end ({reason}), pid={Environment.ProcessId}, kestus {(DateTime.Now - _started).TotalMinutes:0.0} min{(_runOpen ? ", nesting oli pooleli" : string.Empty)}"));
                AppLogger.FlushPending();                        // app.log võis hetkeks kinni olla: ootel read (ja see rida) faili enne protsessi lõppu
                TryDelete(_markerPath);
                _markerPath = null;
            }
        }
        catch (Exception ex)
        {
            try { AppLogger.LogException("Session", ex, "Seansi lõpu märkimine"); } catch { }
        }
    }

    /// <summary>Nestingu jooksu algus: app.log-i rida „RUN START #n …” ENNE arvutust ja märge seansi märgifaili. Tagastab jooksu numbri.
    /// Integraator kutsub selle NestPage.BtnBuildNest_Click algusest (I1, I3).</summary>
    public static int NestRunStart(string details)
    {
        try
        {
            lock (_gate)
            {
                int number = ++_runNumber;
                _runOpen = true;
                AppLogger.Log("Nesting", string.Create(CultureInfo.InvariantCulture, $"RUN START #{number} {details}"));
                AppendMarker(string.Create(CultureInfo.InvariantCulture, $"run={number}|{DateTime.Now:o}|{OneLine(details, 600)}"));
                return number;
            }
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Nestingu jooksu lõpp (iga lõpp: valmis, peatatud, viga): „RUN END #n (tulemus)”.</summary>
    public static void NestRunEnd(string result)
    {
        try
        {
            lock (_gate)
            {
                _runOpen = false;
                AppLogger.Log("Nesting", string.Create(CultureInfo.InvariantCulture, $"RUN END #{_runNumber} ({result})"));
                AppendMarker(string.Create(CultureInfo.InvariantCulture, $"runend={_runNumber}|{DateTime.Now:o}"));
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Viimase võimaluse käsitleja kirjutas lõpetava erindi logisse: järgmine käivitus viitab sellele.</summary>
    internal static void NoteFatal(string source)
    {
        try { lock (_gate) AppendMarker(string.Create(CultureInfo.InvariantCulture, $"fatal={DateTime.Now:o}|{OneLine(source, 200)}")); }
        catch (Exception) { }
    }

    /// <summary>Windows lõpetab seanssi (väljalogimine, sulgemine): kui OnExit ei jõua käivituda, ei ole see krahh.</summary>
    public static void NoteWindowsSessionEnding(string reason)
    {
        try
        {
            AppLogger.Log("Session", "Windows lõpetab seanssi: " + reason);
            lock (_gate) AppendMarker(string.Create(CultureInfo.InvariantCulture, $"ending={DateTime.Now:o}|{OneLine(reason, 100)}"));
        }
        catch (Exception) { }
    }

    private static void AppendMarker(string line)
    {
        if (_markerPath == null) return;
        try { File.AppendAllText(_markerPath, line + "\n"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string CurrentProcessName()
    {
        try { using var me = Process.GetCurrentProcess(); return me.ProcessName; }
        catch (Exception) { return string.Empty; }
    }

    private static Marker? ReadMarker(string file)
    {
        try
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            string? openRun = null;
            foreach (string line in File.ReadAllLines(file))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line[..eq], value = line[(eq + 1)..];
                if (key == "run") openRun = value;
                else if (key == "runend") openRun = null;
                else values[key] = value;
            }
            if (!values.TryGetValue("pid", out var pidText) || !int.TryParse(pidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)) return null;
            if (!values.TryGetValue("start", out var startText)
                || !DateTime.TryParse(startText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var start)) return null;
            return new Marker(file, pid, start.Kind == DateTimeKind.Utc ? start.ToLocalTime() : start, values.GetValueOrDefault("version", "?"),
                values.GetValueOrDefault("exe", string.Empty), values.GetValueOrDefault("process", string.Empty), openRun,
                values.GetValueOrDefault("fatal"), values.GetValueOrDefault("ending"));
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Märgi kirjutanud protsess töötab veel (programmi teine eksemplar): sama PID, sama protsessinimi ja protsess on käivitatud
    /// enne märgi kirjutamist. Taaskasutatud PID-ga uuem protsess ei ole see seanss.</summary>
    private static bool IsAlive(Marker marker)
    {
        try
        {
            using var process = Process.GetProcessById(marker.Pid);
            if (marker.ProcessName.Length > 0 && !string.Equals(process.ProcessName, marker.ProcessName, StringComparison.OrdinalIgnoreCase)) return false;
            try { return !process.HasExited && process.StartTime <= marker.Start.AddSeconds(5); }
            catch (System.ComponentModel.Win32Exception) { return true; }       // teise kasutaja protsess: ei saa lugeda, jäetakse rahule
            catch (InvalidOperationException) { return false; }                 // protsess lõppes vahepeal
        }
        catch (ArgumentException) { return false; }                             // sellise PID-ga protsessi ei ole
        catch (InvalidOperationException) { return false; }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string LastLogLine(string logPath)
    {
        try
        {
            if (!File.Exists(logPath)) return string.Empty;
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long take = Math.Min(stream.Length, 8192);
            stream.Seek(-take, SeekOrigin.End);
            var buffer = new byte[take];
            int read = stream.Read(buffer, 0, buffer.Length);
            string tail = Encoding.UTF8.GetString(buffer, 0, read);
            // Viimane ajatempliga rida ("[2026-…"): erindi pinu read ei alga ajatempliga.
            string? last = tail.Split('\n').Select(l => l.TrimEnd('\r')).LastOrDefault(l => l.StartsWith("[20", StringComparison.Ordinal));
            return OneLine(last ?? string.Empty, 300);
        }
        catch (IOException) { return string.Empty; }
        catch (UnauthorizedAccessException) { return string.Empty; }
    }

    private static string OneLine(string text, int max)
    {
        string flat = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    private static void ReportAbnormal(List<Marker> markers, string lastLine)
    {
        try
        {
            bool notice = false;
            var secondLook = new List<Marker>();
            for (int i = 0; i < markers.Count; i++)
            {
                var marker = markers[i];
                var events = ReadEventsFor(marker);
                bool windowsEnded = marker.Ending != null && marker.Fatal == null && events.Count == 0;
                var text = new StringBuilder();
                text.Append(windowsEnded
                    ? "previous session was closed by Windows (logoff or shutdown) before it could write its end marker"
                    : AbnormalEndLogText);
                text.Append(CultureInfo.InvariantCulture, $": pid={marker.Pid}, started {marker.Start:yyyy-MM-dd HH:mm:ss}, version {marker.Version}, exe={marker.Exe}; no 'session end' marker");
                if (i == markers.Count - 1 && lastLine.Length > 0)
                    text.Append(Environment.NewLine).Append("    last app.log line before this start: ").Append(lastLine);
                if (marker.Fatal != null)
                    text.Append(Environment.NewLine).Append("    that session's last-chance handler logged a terminating exception (").Append(marker.Fatal).Append(") – see the 'Töötlemata erind' entry above");
                if (marker.Ending != null)
                    text.Append(Environment.NewLine).Append("    Windows was ending the user session: ").Append(marker.Ending);
                if (marker.OpenRun != null)
                    text.Append(Environment.NewLine).Append("    a nest run was in progress – RUN START without RUN END: #").Append(marker.OpenRun);
                AppendLeftovers(text);
                string names = string.Join(", ", EventProcessNames(marker));
                if (events.Count == 0)
                    text.Append(Environment.NewLine).Append(CultureInfo.InvariantCulture,
                        $"    Windows Application events since {marker.Start:yyyy-MM-dd HH:mm:ss} for {names}: none found (a killed process or a power loss leaves none; a crash report can arrive a few seconds late)");
                else
                {
                    text.Append(Environment.NewLine).Append(CultureInfo.InvariantCulture, $"    Windows Application events since {marker.Start:yyyy-MM-dd HH:mm:ss} for {names}: {events.Count}");
                    foreach (string line in events) text.Append(Environment.NewLine).Append("      ").Append(line);
                }
                AppLogger.Log("Session", text.ToString());
                TryDelete(marker.Path);
                if (!windowsEnded) notice = true;
                if (events.Count == 0 && !windowsEnded) secondLook.Add(marker);
            }
            if (notice)
            {
                PendingNotice = NoticeText;
                try { NoticeReady?.Invoke(NoticeText); }
                catch (Exception ex) { AppLogger.LogException("Session", ex, "Ootamatu sulgumise teate näitamine"); }
            }
            if (secondLook.Count > 0 && SecondLookDelay > TimeSpan.Zero && WindowsEventReader == null)
            {
                Thread.Sleep(SecondLookDelay);
                foreach (var marker in secondLook)
                {
                    var events = ReadEventsFor(marker);
                    if (events.Count == 0) continue;
                    var text = new StringBuilder();
                    text.Append(CultureInfo.InvariantCulture, $"{AbnormalEndLogText} (pid={marker.Pid}, started {marker.Start:yyyy-MM-dd HH:mm:ss}) – Windows Application events found on the second look: {events.Count}");
                    foreach (string line in events) text.Append(Environment.NewLine).Append("      ").Append(line);
                    AppLogger.Log("Session", text.ToString());
                }
            }
        }
        catch (Exception ex)
        {
            try { AppLogger.LogException("Session", ex, "Eelmise seansi kontroll"); } catch { }
        }
    }

    private static IReadOnlyList<string> EventProcessNames(Marker marker)
    {
        var names = new List<string>();
        string exe = Path.GetFileName(marker.Exe);
        if (exe.Length > 0) names.Add(exe);
        if (!names.Contains("Calculaator.exe", StringComparer.OrdinalIgnoreCase)) names.Add("Calculaator.exe");
        names.Add(SolverExeName);
        return names;
    }

    private static IReadOnlyList<string> ReadEventsFor(Marker marker)
    {
        try
        {
            var reader = WindowsEventReader;
            return reader != null ? reader(marker.Start) : ReadWindowsEvents(marker.Start, EventProcessNames(marker));
        }
        catch (Exception ex)
        {
            return new[] { $"(Windowsi sündmuste lugemine ebaõnnestus: {ex.GetType().Name}: {OneLine(ex.Message, 200)})" };
        }
    }

    private static void AppendLeftovers(StringBuilder text)
    {
        try
        {
            string dir = NestTempDirectory ?? Path.Combine(Path.GetTempPath(), "FinestSteelNest");
            if (!Directory.Exists(dir)) return;
            var folders = new DirectoryInfo(dir).GetDirectories().OrderByDescending(d => d.LastWriteTime).ToList();
            if (folders.Count == 0) return;
            text.Append(Environment.NewLine).Append(CultureInfo.InvariantCulture,
                $"    leftover solver work folders in {dir} (nest runs during which the program ended, or still running): {folders.Count}");
            foreach (var folder in folders.Take(10))
            {
                var input = new FileInfo(Path.Combine(folder.FullName, "input.json"));
                text.Append(Environment.NewLine).Append(CultureInfo.InvariantCulture, $"      {folder.Name} {folder.LastWriteTime:yyyy-MM-dd HH:mm:ss}")
                    .Append(input.Exists ? string.Create(CultureInfo.InvariantCulture, $" input.json {Math.Max(1, input.Length / 1024)} kB") : " (input.json puudub)");
            }
            if (folders.Count > 10) text.Append(Environment.NewLine).Append(CultureInfo.InvariantCulture, $"      … ja veel {folders.Count - 10}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Windowsi rakenduslogi (Application) sündmused antud ajast, mille tekst nimetab üht antud protsessidest: .NET Runtime
    /// (1026 töötlemata erind, 1025 FailFast), Application Error (1000 krahh) ja Application Hang (1002 „ei vasta” ja suleti).
    /// Lugemiseks ei ole administraatori õigusi vaja. Ei viska erindit; kõige rohkem 12 sündmust, ajaliselt järjestatud.</summary>
    public static IReadOnlyList<string> ReadWindowsEvents(DateTime sinceLocal, IReadOnlyList<string> processNames)
    {
        var found = new List<string>();
        try
        {
            string since = sinceLocal.ToUniversalTime().AddSeconds(-5).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string query = "*[System[(Provider[@Name='.NET Runtime'] or Provider[@Name='Application Error'] or Provider[@Name='Application Hang'])"
                + $" and TimeCreated[@SystemTime>='{since}']]]";
            using var reader = new System.Diagnostics.Eventing.Reader.EventLogReader(
                new System.Diagnostics.Eventing.Reader.EventLogQuery("Application", System.Diagnostics.Eventing.Reader.PathType.LogName, query) { ReverseDirection = true });
            var watch = Stopwatch.StartNew();
            for (int read = 0; read < 500 && found.Count < 12 && watch.Elapsed < TimeSpan.FromSeconds(10); read++)
            {
                using var record = reader.ReadEvent();
                if (record == null) break;
                string text = string.Empty;
                try { text = record.FormatDescription() ?? string.Empty; }
                catch (System.Diagnostics.Eventing.Reader.EventLogException) { }
                if (text.Length == 0)
                    text = string.Join(" | ", record.Properties.Select(p => Convert.ToString(p.Value, CultureInfo.InvariantCulture)));
                if (!processNames.Any(name => text.Contains(name, StringComparison.OrdinalIgnoreCase))) continue;
                string body = text.Replace("\r", string.Empty).Trim();
                if (body.Length > 3000) body = body[..3000] + "…";
                found.Add(string.Create(CultureInfo.InvariantCulture, $"{record.TimeCreated:yyyy-MM-dd HH:mm:ss} {record.ProviderName} {record.Id}: ")
                    + body.Replace("\n", Environment.NewLine + "        "));
            }
            found.Reverse();
        }
        catch (Exception ex)
        {
            found.Add($"(Windowsi rakenduslogi ei saanud lugeda: {ex.GetType().Name}: {OneLine(ex.Message, 200)})");
        }
        return found;
    }
}
