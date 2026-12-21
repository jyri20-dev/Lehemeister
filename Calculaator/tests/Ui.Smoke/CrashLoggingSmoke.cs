using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf;

/// <summary>
/// 2.7.17 (U1, U2) viimase võimaluse logimine ja seansi märgid. 2.7.16-s oli rakendusel ainult DispatcherUnhandledException:
/// taustalõime erind, FailFast, pinu ületäitumine või natiivne krahh sulges programmi ilma ühegi reata app.log-is.
/// Kontrollitakse ajutise logikaustaga (kasutaja app.log-i ei puututa) ja ilma ühegi aknata:
///  • AppLogger.LogException kirjutab kogu erindi (kõik sisemised erindid ja pinud);
///  • viimase võimaluse kirje (AppDomain.UnhandledException): IsTerminating, lõim, mälu, erind, viimased 50 first-chance erindit;
///  • lapsprotsess (sama exe, „--crash-child”): rakenduse enda käsitlejad on paigaldatud ja kirjutavad taustalõime erindi logisse
///    enne protsessi lõppu; jälgimata Task-i erind logitakse ja protsess jääb ellu;
///  • seansi märgid: lõpumärgita eelmine seanss → „previous session ended abnormally” koos Windowsi sündmuste tekstiga,
///    pooleli jäänud nestingu ja %TEMP%\FinestSteelNest jääkkaustadega; elus teine eksemplar ei ole krahh; teade kasutajale
///    on mitteblokeeriv riba peaaknas (mitte dialoog); käivitus ei oota sündmuste lugemist;
///  • OutOfMemoryException UI-lõimes: logitakse ette eraldatud ressurssidega, kasutajale öeldakse „salvesta ja käivita uuesti”.
/// Uus API leitakse peegeldusega, et sama test kompileeruks ka parandamata koodiga (seal kukub läbi, mitte ei jää kompileerimata).
/// </summary>
sealed class CrashLoggingSmoke : ISmokeSection
{
    public string Title => "crash logging and session markers (2.7.17 U1, U2)";

    const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Assembly AppAssembly = typeof(App).Assembly;
    internal static Type? Journal => AppAssembly.GetType("FinestSteelCalculator.App.Wpf.SessionJournal");

    internal static MethodInfo? Method(Type? type, string name) => type?.GetMethods(Any).FirstOrDefault(m => m.Name == name);
    internal static object? Call(Type? type, string name, params object?[] args)
    {
        var method = Method(type, name) ?? throw new MissingMethodException(type?.Name ?? "(missing type)", name);
        var parameters = method.GetParameters();
        var full = parameters.Select((p, i) => i < args.Length ? args[i] : p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        try { return method.Invoke(null, full); }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); throw; }
    }
    static void SetProperty(Type? type, string name, object? value)
        => (type?.GetProperty(name, Any) ?? throw new MissingMemberException(type?.Name ?? "(missing type)", name)).SetValue(null, value);
    static object? GetProperty(Type? type, string name)
        => (type?.GetProperty(name, Any) ?? throw new MissingMemberException(type?.Name ?? "(missing type)", name)).GetValue(null);

    static string ReadLog(string dir)
    {
        string path = Path.Combine(dir, "app.log");
        if (!File.Exists(path)) return "";
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    static (int ExitCode, string Output) RunChild(string kind, string logDir, int timeoutMs = 60000, Action<Process>? whileRunning = null)
    {
        string exe = Environment.ProcessPath!;
        var start = new ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true };
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.FileName = exe;
            start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
        }
        else start.FileName = exe;
        start.ArgumentList.Add("--crash-child");
        start.ArgumentList.Add(kind);
        start.ArgumentList.Add(logDir);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        try
        {
            whileRunning?.Invoke(process);
            if (!process.WaitForExit(timeoutMs)) { process.Kill(true); process.WaitForExit(5000); return (-999, "child did not end in time"); }
            return (process.ExitCode, output.Wait(5000) ? output.Result : "");
        }
        finally { if (!process.HasExited) { try { process.Kill(true); } catch (InvalidOperationException) { } } }
    }

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        string root = Path.Combine(Path.GetTempPath(), $"calculaator-crashlog-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var setDirectory = Method(typeof(AppLogger), "SetLogDirectory");
        check(setDirectory != null, "AppLogger.SetLogDirectory exists: tests and harnesses log into their own folder, not into the user's app.log");
        if (setDirectory == null)
        {
            // Without the override every check below would write into the real app.log of this PC – and the code under test is missing anyway.
            check(Method(typeof(App), "InstallLastChanceHandlers") != null, "App.InstallLastChanceHandlers exists (AppDomain.UnhandledException, TaskScheduler.UnobservedTaskException, first-chance ring)");
            check(Journal != null, "SessionJournal exists (session start / end markers, abnormal previous session)");
            check(Method(typeof(AppLogger), "LogFatal") != null, "AppLogger.LogFatal exists (last-chance entry)");
            check(Method(typeof(App), "ClassifyUiError") != null, "App.ClassifyUiError exists (OutOfMemoryException is not reported as 'the app continues')");
            StartupSourceChecks(check);
            return;
        }
        static int VisibleWindows() => Application.Current?.Windows.Cast<Window>().Count(w => w.IsVisible) ?? 0;
        int windowsBefore = VisibleWindows();
        string previousLogDirectory = AppLogger.LogDirectory;                // 2.7.17: komplekti oma ajutine kaust (Program.cs) taastatakse lõpus
        try
        {
            LogExceptionWritesEverything(check, Path.Combine(root, "a"));
            LastChanceEntry(check, Path.Combine(root, "b"));
            OutOfMemory(check, Path.Combine(root, "c"));
            LockedLog(check, Path.Combine(root, "l"));
            ChildProcesses(check, Path.Combine(root, "d"));
            RealProgramStart(check, Path.Combine(root, "r"));
            Sessions(check, Path.Combine(root, "e"));
            Notice(ctx, check);
            StartupSourceChecks(check);
            check(VisibleWindows() == windowsBefore, "no window or dialog was opened by crash logging, the session check or the notice");
        }
        finally
        {
            try { SetProperty(Journal, "WindowsEventReader", null); SetProperty(Journal, "NestTempDirectory", null); } catch (MissingMemberException) { }
            setDirectory.Invoke(null, new object?[] { previousLogDirectory });
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static void UseDirectory(string dir)
    {
        Directory.CreateDirectory(dir);
        Call(typeof(AppLogger), "SetLogDirectory", dir);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Exception Nested()
    {
        try
        {
            try
            {
                try { throw new FormatException("inner-2 sügavaim"); }
                catch (Exception e2) { throw new ArgumentException("inner-1 keskmine", e2); }
            }
            catch (Exception e1) { throw new InvalidOperationException("outer välimine", e1); }
        }
        catch (Exception outer) { return outer; }
    }

    static void LogExceptionWritesEverything(Action<bool, string> check, string dir)
    {
        UseDirectory(dir);
        AppLogger.LogException("Test", Nested(), "Kontekst");
        string log = ReadLog(dir);
        check(log.Contains("Kontekst") && log.Contains("outer välimine") && log.Contains("inner-1 keskmine") && log.Contains("inner-2 sügavaim")
              && log.Contains("FormatException") && log.Split("CrashLoggingSmoke.Nested").Length >= 4,
            "AppLogger.LogException writes the whole exception: all inner exceptions with their own stack (2.7.16: one inner message, no inner stack)");
        AppLogger.LogException("Test", new AggregateException("mitu", new IOException("agg-esimene"), new TimeoutException("agg-teine")), null);
        log = ReadLog(dir);
        check(log.Contains("agg-esimene") && log.Contains("agg-teine"), "AppLogger.LogException: every exception of an AggregateException is in the log");
        check(AppLogger.GetLines().Any(l => l.Contains("outer välimine")), "the in-memory log (Logid page) has the exception line too");
    }

    static void LastChanceEntry(Action<bool, string> check, string dir)
    {
        UseDirectory(dir);
        for (int i = 1; i <= 60; i++) Call(typeof(AppLogger), "NoteFirstChance", new FormatException($"ring-marker-{i:00}"));
        Call(typeof(AppLogger), "LogFatal", "AppDomain.UnhandledException", Nested(), true);
        string log = ReadLog(dir);
        check(log.Contains("AppDomain.UnhandledException") && log.Contains("IsTerminating=True") && log.Contains("outer välimine") && log.Contains("inner-2 sügavaim"),
            "last-chance entry: source, IsTerminating and the whole exception text");
        check(log.Contains("thread") && log.Contains("MB") && log.Contains("RAM"),
            "last-chance entry names the thread and the memory state (app and system)");
        bool last50 = Enumerable.Range(11, 50).All(i => log.Contains($"ring-marker-{i:00}")) && !Enumerable.Range(1, 10).Any(i => log.Contains($"ring-marker-{i:00}"));
        int markers = log.Split("ring-marker-").Length - 1;
        check(last50, $"last-chance entry lists the last 50 first-chance exceptions (ring buffer: 60 noted, the oldest 10 dropped; {markers} marker lines in the log)");
        Call(typeof(AppLogger), "LogFatal", "test", "not an exception object", false);
        check(ReadLog(dir).Contains("not an exception object") && ReadLog(dir).Contains("IsTerminating=False"), "last-chance entry accepts a non-Exception object");
        string memory = (string)Call(typeof(AppLogger), "MemoryStatus")!;
        check(memory.Contains("RAM") && memory.Contains("MB") && memory.Any(char.IsDigit), $"AppLogger.MemoryStatus (for heartbeats): {memory}");
    }

    static void OutOfMemory(Action<bool, string> check, string dir)
    {
        UseDirectory(dir);
        var oom = new OutOfMemoryException("smoke: mälu otsas");
        check((bool)Call(typeof(AppLogger), "IsOutOfMemory", oom)! && (bool)Call(typeof(AppLogger), "IsOutOfMemory", new InvalidOperationException("ümbris", oom))!
              && (bool)Call(typeof(AppLogger), "IsOutOfMemory", new InsufficientMemoryException())! && !(bool)Call(typeof(AppLogger), "IsOutOfMemory", new IOException("ketas"))!,
            "IsOutOfMemory: the exception itself, a wrapped one and InsufficientMemoryException; not an ordinary exception");
        Call(typeof(AppLogger), "LogOutOfMemory", "UI", oom, "Töötlemata UI erind");
        string log = ReadLog(dir);
        int fixedLine = log.IndexOf("OutOfMemory", StringComparison.Ordinal), detail = log.IndexOf("smoke: mälu otsas", StringComparison.Ordinal);
        check(fixedLine >= 0 && detail > fixedLine && log.Contains("RAM"),
            "out of memory: a fixed pre-encoded line is written first (no formatting, no allocation), then the details and the memory state");

        // The dispatcher handler's decision as a pure function: (exception, main window ever loaded, loaded now).
        object Decide(Exception ex, bool everLoaded, bool loadedNow) => Call(typeof(App), "ClassifyUiError", ex, everLoaded, loadedNow)!;
        string Kind(object d) => d.GetType().GetProperty("Kind")!.GetValue(d)!.ToString()!;
        string Message(object d) => (string)d.GetType().GetProperty("Message")!.GetValue(d)!;
        var memoryDecision = Decide(new InvalidOperationException("ümbris", oom), true, true);
        var ordinary = Decide(new InvalidOperationException("tavaline"), true, true);
        check(Kind(memoryDecision) == "OutOfMemory" && Message(memoryDecision).Contains("Salvesta") && Message(memoryDecision).Contains("käivita programm uuesti")
              && !Message(memoryDecision).Contains("jätkab tööd"),
            "UI thread OutOfMemoryException: the user is told to save and restart, not that the app continues normally");
        check(Kind(ordinary) == "Continue" && Message(ordinary).Contains("Rakendus jätkab tööd") && Message(ordinary).Contains("tavaline"),
            "UI thread ordinary exception: message as in 2.7.16 (the app continues)");
        check(Kind(Decide(new InvalidOperationException("käivitus"), false, false)) == "StartupFailure" && Kind(Decide(oom, false, false)) == "StartupFailure"
              && Kind(Decide(new InvalidOperationException("hiline"), true, false)) == "LogOnly",
            "UI thread exception before the main window loaded = start-up failure; after it closed = log only (as in 2.7.16)");
    }

    /// <summary>Review round 1: another program holding app.log exclusively (an editor, a backup, a virus scanner). The retry added
    /// in 2.7.17 (3 × 15 ms inside the file lock) made every log line cost about 50 ms on the calling thread for as long as the file
    /// was held – the end of a nest run writes one line per sheet on the UI thread (787 lines = 40 s frozen). 2.7.16 gave up at once
    /// and lost the lines. Now: the first line retries, later lines are kept in memory and written, in order, by the first append
    /// that gets the file; a last-chance entry always retries.</summary>
    static void LockedLog(Action<bool, string> check, string dir)
    {
        UseDirectory(dir);
        string path = Path.Combine(dir, "app.log");
        AppLogger.Log("Test", "enne lukku");
        const int n = 300;
        double lockedMs;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var held = Stopwatch.StartNew();
            for (int i = 0; i < n; i++) AppLogger.Log("Test", $"lukus-{i:000}");
            lockedMs = held.Elapsed.TotalMilliseconds;
        }
        check(lockedMs < 1500, $"app.log held exclusively by another program: {n} log lines take {lockedMs:0} ms on the calling thread (limit 1500 ms; with a retry per line 15 s)");
        // The file is free now: the first append after the pause between attempts (100 ms, doubling up to 2 s) writes the waiting lines.
        string log = "";
        for (int wait = 0; wait < 100 && !log.Contains("pärast lukku"); wait++)
        {
            Thread.Sleep(50);
            AppLogger.Log("Test", "pärast lukku");
            log = ReadLog(dir);
        }
        int last = log.IndexOf("enne lukku", StringComparison.Ordinal), missing = 0;
        bool ordered = last >= 0;
        for (int i = 0; i < n; i++)
        {
            int at = log.IndexOf($"lukus-{i:000}", StringComparison.Ordinal);
            if (at < 0) missing++;
            ordered &= at > last;
            last = Math.Max(last, at);
        }
        check(missing == 0 && ordered && log.IndexOf("pärast lukku", StringComparison.Ordinal) > last && log.Split("lukus-").Length - 1 == n,
            $"lines logged while app.log was held are not lost: the first append after the file is free writes them in order, once ({missing} of {n} missing)");

        // A last-chance entry while the file is known to be held: it still waits for the file (short retries), and the lines kept
        // in memory go in front of it.
        var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        for (int i = 0; i < 5; i++) AppLogger.Log("Test", $"ootel-{i}");
        using var running = new ManualResetEventSlim();
        var releaser = new Thread(() => { running.Set(); Thread.Sleep(30); blocker.Dispose(); }) { IsBackground = true };
        releaser.Start();
        running.Wait(5000);
        Call(typeof(AppLogger), "LogFatal", "AppDomain.UnhandledException", new InvalidOperationException("lukus logi viimane kirje"), false);
        releaser.Join(5000);
        log = ReadLog(dir);
        int fatalAt = log.IndexOf("lukus logi viimane kirje", StringComparison.Ordinal), waitingAt = log.IndexOf("ootel-4", StringComparison.Ordinal);
        check(fatalAt > 0 && waitingAt > 0 && waitingAt < fatalAt,
            "a last-chance entry written while app.log is held still reaches the file (it retries), after the lines that were waiting in memory");
        check(AppLogger.GetLines().Count(l => l.Contains("lukus-")) == n, "the in-memory log (Logid page) has every line regardless of the file");

        // The program ends while lines are still waiting (the file was free again, but no later log call came): the session end writes
        // them. Without a flush they would be lost with the process.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            for (int i = 0; i < 3; i++) AppLogger.Log("Test", $"lopp-{i}");
        string beforeFlush = ReadLog(dir);
        Call(typeof(AppLogger), "FlushPending");
        string afterFlush = ReadLog(dir);
        check(!beforeFlush.Contains("lopp-0") && afterFlush.Contains("lopp-0") && afterFlush.Contains("lopp-1") && afterFlush.Contains("lopp-2"),
            "AppLogger.FlushPending (called by the session end) writes the lines that were still waiting for the file");
    }

    /// <summary>Review round 1: the production start path. Every other check of this section calls the handlers and the journal itself,
    /// because in a test host <c>App.IsApplicationProcess</c> is false. Here the real program (Calculaator.exe next to this test) is
    /// started with <c>--session-selftest</c>: OnStartup runs its first statement (crash diagnostics behind the entry-assembly gate)
    /// and shuts down at once – no database, no settings, no window – and OnExit writes the end marker. A change that switches the
    /// diagnostics off in the shipped exe fails here.</summary>
    static void RealProgramStart(Action<bool, string> check, string dir)
    {
        var isEntry = Method(typeof(App), "IsApplicationEntry");
        bool gate = isEntry != null && (bool)isEntry.Invoke(null, new object?[] { AppAssembly })! && !(bool)isEntry.Invoke(null, new object?[] { typeof(CrashLoggingSmoke).Assembly })!
                    && !(bool)isEntry.Invoke(null, new object?[] { null })! && AppAssembly.EntryPoint?.DeclaringType == typeof(App);
        check(gate, "the crash-diagnostics gate is the entry assembly: true for the program's own assembly (whose entry point is App.Main), false for a test host and for no entry assembly");
        var selfTest = Method(typeof(App), "IsSessionSelfTest");
        string exe = Path.Combine(AppContext.BaseDirectory, "Calculaator.exe");
        // Without the self-test switch the real program would start completely (database, main window): never start it then.
        if (selfTest == null || !File.Exists(exe))
        {
            check(false, $"real Calculaator.exe --session-selftest: the production start path writes 'session start' and 'session end' (switch present: {selfTest != null}, exe present: {File.Exists(exe)})");
            return;
        }
        Directory.CreateDirectory(dir);
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory };
        start.ArgumentList.Add("--session-selftest");
        start.Environment["CALCULAATOR_LOG_DIR"] = dir;
        var watch = Stopwatch.StartNew();
        int exit;
        using (var process = Process.Start(start)!)
        {
            if (!process.WaitForExit(60000)) { process.Kill(true); process.WaitForExit(5000); exit = -999; }
            else exit = process.ExitCode;
        }
        string log = ReadLog(dir);
        var stamped = log.Split('\n').Where(l => l.StartsWith("[20", StringComparison.Ordinal)).ToList();
        string startLine = stamped.FirstOrDefault(l => l.Contains("session start")) ?? "";
        int markers = Directory.GetFiles(dir, "session_*.run").Length;
        check(exit == 0 && startLine.Contains("Calculaator.exe", StringComparison.OrdinalIgnoreCase) && log.Contains("session end") && markers == 0
              && log.IndexOf("session end", StringComparison.Ordinal) > log.IndexOf("session start", StringComparison.Ordinal),
            $"real Calculaator.exe --session-selftest: the production start path writes 'session start' and OnExit writes 'session end', no marker left (exit {exit}, {watch.Elapsed.TotalSeconds:0.0} s, {markers} markers, log {log.Length} characters)");
        check(stamped.Count == 2 && !log.Contains("[Config]") && !log.Contains("[Startup]"),
            $"the self-test start does nothing else: no configuration upgrade, no database, no window – two log lines ({stamped.Count})");
    }

    static void ChildProcesses(Action<bool, string> check, string dir)
    {
        // A background-thread exception in a process that has the app's own handlers installed: the last-chance handler runs
        // and writes app.log before the process ends. (The child adds a second handler that ends the process with code 70, so
        // that no Windows Error Reporting entry is made by a routine test run.)
        string pool = Path.Combine(dir, "pool");
        Directory.CreateDirectory(pool);
        var (exit, output) = RunChild("pool", pool);
        string log = ReadLog(pool);
        check(exit == 70 && log.Contains("AppDomain.UnhandledException") && log.Contains("IsTerminating=True") && log.Contains("crash-child: pool thread")
              && log.Contains("inner-2") && log.Contains("crash-child first-chance marker"),
            $"child process: an exception on a thread-pool thread is written to app.log by the app's last-chance handler before the process ends (exit {exit}; {output.Trim()})");
        check(log.Contains("session start") && !log.Contains("session end"), "child process: session start marker written, no end marker after the crash");

        string unobserved = Path.Combine(dir, "unobserved");
        Directory.CreateDirectory(unobserved);
        (exit, output) = RunChild("unobserved", unobserved);
        log = ReadLog(unobserved);
        check(exit == 0 && log.Contains("UnobservedTaskException") && log.Contains("crash-child: unobserved task") && log.Contains("session end"),
            $"child process: a faulted Task nobody awaits is logged, the process lives on and ends its session normally (exit {exit}; {output.Trim()})");
    }

    static void Sessions(Action<bool, string> check, string dir)
    {
        // "Previous session": a child that started a session, opened a nest run and died (thread-pool exception).
        Directory.CreateDirectory(dir);
        var (exit, _) = RunChild("pool-nest", dir);
        string afterCrash = ReadLog(dir);
        string nestTemp = Path.Combine(dir, "FinestSteelNest");
        Directory.CreateDirectory(Path.Combine(nestTemp, "0123456789abcdef"));
        File.WriteAllText(Path.Combine(nestTemp, "0123456789abcdef", "input.json"), new string('x', 4096));
        var asked = new List<DateTime>();
        Func<DateTime, IReadOnlyList<string>> events = since =>
        {
            lock (asked) asked.Add(since);
            Thread.Sleep(1500);                                         // a slow event log must not hold the start-up
            return new[] { "2026-10-01 11:40:05 Application Error 1000: Faulting application name: Smoke.exe, exception code: 0xc0000005, fault offset: 0x0000000000012345" };
        };
        UseDirectory(dir);
        SetProperty(Journal, "WindowsEventReader", events);
        SetProperty(Journal, "NestTempDirectory", nestTemp);
        var savedSecondLook = GetProperty(Journal, "SecondLookDelay");
        SetProperty(Journal, "SecondLookDelay", TimeSpan.Zero);          // no second look at the Windows log 15 s later in a test
        var startup = Stopwatch.StartNew();
        Call(Journal, "Begin");
        double beginMs = startup.Elapsed.TotalMilliseconds;
        var pending = (Task)GetProperty(Journal, "PreviousSessionCheck")!;
        bool stillRunning = !pending.IsCompleted;
        bool finished = pending.Wait(TimeSpan.FromSeconds(30));
        string log = ReadLog(dir);
        string report = log.Length >= afterCrash.Length ? log[afterCrash.Length..] : log;
        check(exit == 70 && finished && report.Contains("previous session ended abnormally"),
            $"next start after a crash: app.log gets 'previous session ended abnormally' (child exit {exit}, check finished {finished}, {report.Length} characters logged by this start)");
        check(beginMs < 2000 && stillRunning, $"the start-up does not wait for the Windows event log (SessionJournal.Begin took {beginMs:0} ms, the check ran on in the background)");
        check(report.Contains("Application Error 1000") && report.Contains("0xc0000005") && asked.Count >= 1 && asked[0] < DateTime.Now && asked[0] > DateTime.Now.AddMinutes(-10),
            "abnormal-session entry carries the Windows Application event text, asked for events since that session's start");
        check(report.Contains("RUN START") && report.Contains("osi=150 koopiaid=1500"), "abnormal-session entry names the nest run that had a RUN START and no RUN END");
        check(report.Contains("0123456789abcdef") && report.Contains("input.json") && report.Contains("FinestSteelNest"),
            "abnormal-session entry lists the leftover solver work folders (crashed runs)");
        string notice = GetProperty(Journal, "PendingNotice") as string ?? "";
        check(notice == "Eelmine kord sulgus programm ootamatult – vt Logid", $"one notice for the user is ready: '{notice}'");
        check(report.Contains("session start") && Directory.GetFiles(dir, "session_*.run").Length == 1, "this session has its own start marker; the crashed session's marker is consumed");

        // The same start-up again while this session is alive and after it ended normally: nothing to report.
        Call(Journal, "End", "smoke");
        string ended = ReadLog(dir);
        check(ended.Contains("session end") && Directory.GetFiles(dir, "session_*.run").Length == 0, "normal end: 'session end' in app.log, no marker left");
        SetProperty(Journal, "WindowsEventReader", (Func<DateTime, IReadOnlyList<string>>)(_ => Array.Empty<string>()));
        Call(Journal, "Begin");
        ((Task)GetProperty(Journal, "PreviousSessionCheck")!).Wait(TimeSpan.FromSeconds(30));
        string second = ReadLog(dir)[ended.Length..];
        check(!second.Contains("ended abnormally") && GetProperty(Journal, "PendingNotice") == null, "after a normal end the next start reports nothing and has no notice");

        // Another instance that is still running is not a crashed session; once it is killed (Task Manager), it is.
        string killedReport = "";
        bool aliveNotReported = false;
        RunChild("alive", dir, 60000, child =>
        {
            var wait = Stopwatch.StartNew();                             // until the child has begun its session (its own marker file)
            while (Directory.GetFiles(dir, $"session_{child.Id}_*.run").Length == 0 && wait.Elapsed.TotalSeconds < 30) Thread.Sleep(50);
            Call(Journal, "End", "smoke");
            int before = ReadLog(dir).Length;
            Call(Journal, "Begin");
            ((Task)GetProperty(Journal, "PreviousSessionCheck")!).Wait(TimeSpan.FromSeconds(30));
            aliveNotReported = !ReadLog(dir)[before..].Contains("ended abnormally");
            Call(Journal, "End", "smoke");
            child.Kill();
            child.WaitForExit(10000);
            before = ReadLog(dir).Length;
            Call(Journal, "Begin");
            ((Task)GetProperty(Journal, "PreviousSessionCheck")!).Wait(TimeSpan.FromSeconds(30));
            killedReport = ReadLog(dir)[before..];
        });
        check(aliveNotReported, "a second instance that is still running is not reported as an abnormally ended session");
        check(killedReport.Contains("previous session ended abnormally") && killedReport.Contains("Windows"),
            "a killed process (no handler ran) is reported at the next start, with the note about Windows events");
        Call(Journal, "End", "smoke");

        // The real Windows Application log reader: never throws, ends in time (no events are expected for this moment).
        SetProperty(Journal, "WindowsEventReader", null);
        var real = Stopwatch.StartNew();
        var found = (IReadOnlyList<string>)Call(Journal, "ReadWindowsEvents", DateTime.Now.AddSeconds(-5), new[] { "Calculaator.exe", "packingsolver_irregular.exe" })!;
        check(real.Elapsed.TotalSeconds < 20, $"reading the real Windows Application log does not throw and ends in time ({real.Elapsed.TotalSeconds:0.0} s, {found.Count} events for the last 5 s)");
        SetProperty(Journal, "SecondLookDelay", savedSecondLook);
    }

    static void Notice(SmokeContext ctx, Action<bool, string> check)
    {
        // The notice is a strip inside the main window (closable), not a dialog and not a window of its own.
        var main = new MainWindow();
        ctx.Exercise(main);
        int windows = Application.Current!.Windows.Cast<Window>().Count(w => w.IsVisible);
        var strip = Call(typeof(App), "ShowStartupNotice", main, "Eelmine kord sulgus programm ootamatult – vt Logid") as FrameworkElement;
        var root = (Panel)main.Content;
        bool shown = strip != null && root.Children.Contains(strip);
        string text = strip == null ? "" : string.Join(" ", Descendants(strip).OfType<TextBlock>().Select(t => t.Text));
        var close = strip == null ? null : Descendants(strip).OfType<Button>().FirstOrDefault();
        check(shown && text.Contains("Eelmine kord sulgus programm ootamatult") && Application.Current.Windows.Cast<Window>().Count(w => w.IsVisible) == windows,
            "abnormal-session notice: a strip inside the main window with the text, no new window");
        // The strip is laid out with the window (no layout loop), sits inside it at the bottom right and leaves the rest usable.
        var layout = System.Diagnostics.Stopwatch.StartNew();
        ctx.Exercise(root);
        var size = root.RenderSize;
        var corner = strip == null ? new Point(-1, -1) : strip.TranslatePoint(new Point(strip.ActualWidth, strip.ActualHeight), root);
        check(strip != null && strip.ActualWidth is > 100 and < 600 && strip.ActualHeight is > 20 and < 120 && corner.X <= size.Width && corner.Y <= size.Height
              && corner.X > size.Width - 80 && layout.Elapsed.TotalSeconds < 10,
            $"abnormal-session notice: laid out as a small strip at the bottom right ({strip?.ActualWidth:0}×{strip?.ActualHeight:0} in {size.Width:0}×{size.Height:0}, layout {layout.Elapsed.TotalMilliseconds:0} ms)");
        close?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        check(close != null && !root.Children.Contains(strip!), "abnormal-session notice: its button removes the strip");
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    static void StartupSourceChecks(Action<bool, string> check)
    {
        // OnStartup itself cannot run in a test (database, main window): the order is checked in the source.
        string source = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Calculaator.App", "App.xaml.cs"));
        int start = source.IndexOf("void OnStartup(", StringComparison.Ordinal);
        string body = start < 0 ? "" : source[(source.IndexOf('{', start) + 1)..];
        string first = body.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal)) ?? "";
        int diagnostics = source.IndexOf("static void StartCrashDiagnostics()", StringComparison.Ordinal);
        string diagnosticsBody = diagnostics < 0 ? "" : source[diagnostics..source.IndexOf("\n    }", diagnostics, StringComparison.Ordinal)];
        int install = diagnosticsBody.IndexOf("InstallLastChanceHandlers();", StringComparison.Ordinal), begin = diagnosticsBody.IndexOf("SessionJournal.Begin();", StringComparison.Ordinal);
        check(first.StartsWith("StartCrashDiagnostics();", StringComparison.Ordinal) && install > 0 && begin > install,
            $"App.OnStartup installs the last-chance handlers and begins the session before anything else (first statement '{first}')");
        check(diagnosticsBody.Contains("if (!IsApplicationProcess) return;") && !(bool)(typeof(App).GetProperty("IsApplicationProcess")?.GetValue(null) ?? true),
            "crash diagnostics start only in the application's own process: a test host that creates App leaves no session marker in the user's log folder");
        int exit = source.IndexOf("void OnExit(", StringComparison.Ordinal);
        check(exit > 0 && source.IndexOf("SessionJournal.End(", exit, StringComparison.Ordinal) > exit, "App.OnExit writes the session end marker");
        check(source.Contains("AppDomain.CurrentDomain.UnhandledException +=") && source.Contains("TaskScheduler.UnobservedTaskException +=") && source.Contains("FirstChanceException +="),
            "App installs AppDomain.UnhandledException, TaskScheduler.UnobservedTaskException and the first-chance ring");
    }

    static string SourceRoot([CallerFilePath] string thisFile = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
}

/// <summary>Child process modes of the crash-logging smoke ("Ui.Smoke.exe --crash-child kind logDir"): the same executable
/// installs the app's own handlers and then fails in the given way. Nothing is shown.</summary>
static class CrashChild
{
    public static int Run(string[] args)
    {
        string kind = args.Length > 1 ? args[1] : "", dir = args.Length > 2 ? args[2] : "";
        try
        {
            CrashLoggingSmoke.Call(typeof(AppLogger), "SetLogDirectory", dir);
            CrashLoggingSmoke.Call(typeof(App), "InstallLastChanceHandlers");
            CrashLoggingSmoke.Call(CrashLoggingSmoke.Journal, "Begin");
        }
        catch (MissingMethodException ex) { Console.WriteLine("missing: " + ex.Message); return 90; }

        // First-chance exception that is caught: it must show up in the ring buffer the last-chance entry prints.
        try { throw new FormatException("crash-child first-chance marker"); } catch (FormatException) { }

        switch (kind)
        {
            case "pool":
            case "pool-nest":
                if (kind == "pool-nest") CrashLoggingSmoke.Call(CrashLoggingSmoke.Journal, "NestRunStart", "osi=150 koopiaid=1500 lehti=4");
                // Registered after the app's handler: the app's handler has written app.log when this one ends the process
                // quietly (no Windows Error Reporting entry for a routine test run).
                AppDomain.CurrentDomain.UnhandledException += (_, _) => Environment.Exit(70);
                ThreadPool.UnsafeQueueUserWorkItem(_ => throw new InvalidOperationException("crash-child: pool thread",
                    new ArgumentException("inner-1", new FormatException("inner-2"))), null);
                Thread.Sleep(20000);
                return 99;
            case "unobserved":
                MakeFaultedTask();
                for (int i = 0; i < 20; i++) { Thread.Sleep(100); GC.Collect(); GC.WaitForPendingFinalizers(); }
                CrashLoggingSmoke.Call(CrashLoggingSmoke.Journal, "End", "child");
                return 0;
            case "alive":
                Thread.Sleep(60000);                                    // the parent kills this process
                return 98;
            // Real crashes for the manual acceptance probe (Ui.Smoke.exe --crash-probe kind): Windows writes its own events.
            case "real-pool":
                ThreadPool.UnsafeQueueUserWorkItem(_ => throw new InvalidOperationException("crash-probe: thread-pool exception"), null);
                Thread.Sleep(20000);
                return 99;
            case "real-failfast":
                Environment.FailFast("crash-probe: FailFast");
                return 99;
            case "real-stackoverflow":
                return Recurse(1);
            default:
                Console.WriteLine("unknown kind " + kind);
                return 97;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void MakeFaultedTask() => Task.Run(() => throw new InvalidOperationException("crash-child: unobserved task"));

    static int Recurse(int n) => n + Recurse(n + 1) + 1;

    /// <summary>Manual acceptance probe (A5), not part of the suite: "Ui.Smoke.exe --crash-probe real-pool|real-failfast|real-stackoverflow".
    /// The child really crashes (Windows logs .NET Runtime 1026/1025 and Application Error 1000); the "next start" here then
    /// reads the real Windows Application log and prints what app.log got.</summary>
    public static int Probe(string[] args)
    {
        string kind = args.Length > 1 ? args[1] : "real-pool";
        string dir = Path.Combine(Path.GetTempPath(), $"calculaator-crashprobe-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--crash-child"); start.ArgumentList.Add(kind); start.ArgumentList.Add(dir);
        using var child = Process.Start(start)!;
        bool ended = child.WaitForExit(60000);
        if (!ended) child.Kill(true);
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine($"child {kind}: pid {child.Id} exit code {(ended ? "0x" + child.ExitCode.ToString("X8") : "killed after 60 s")}");
        CrashLoggingSmoke.Call(typeof(AppLogger), "SetLogDirectory", dir);
        int before = File.Exists(Path.Combine(dir, "app.log")) ? File.ReadAllText(Path.Combine(dir, "app.log")).Length : 0;
        CrashLoggingSmoke.Call(CrashLoggingSmoke.Journal, "Begin");
        var journal = CrashLoggingSmoke.Journal!;
        ((Task)journal.GetProperty("PreviousSessionCheck")!.GetValue(null)!).Wait(TimeSpan.FromSeconds(90));
        CrashLoggingSmoke.Call(journal, "End", "probe");
        string log = File.ReadAllText(Path.Combine(dir, "app.log"));
        Console.WriteLine("---- app.log written by the crashed child ----");
        Console.WriteLine(log[..before]);
        Console.WriteLine("---- app.log of the next start ----");
        Console.WriteLine(log[before..]);
        bool ok = log[before..].Contains("previous session ended abnormally") && (log[before..].Contains(".NET Runtime") || log[before..].Contains("Application Error"));
        Console.WriteLine(ok ? "PROBE PASS: abnormal end reported with the Windows event text" : "PROBE FAIL");
        try { Directory.Delete(dir, true); } catch (IOException) { }
        return ok ? 0 : 1;
    }
}
