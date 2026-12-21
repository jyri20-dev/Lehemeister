using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>What happened to one input file.</summary>
public enum StepFileStatus
{
    /// <summary>The worker analysed the file (its parts may still be bent or not sheet metal).</summary>
    Ok,
    /// <summary>The file does not exist (not sent to the worker).</summary>
    NotFound,
    /// <summary>The worker reported an error for this file (unreadable STEP, analysis exception).</summary>
    Failed,
    /// <summary>The worker made no progress on this file for longer than its budget; it was ended and the batch went on after it.</summary>
    TimedOut,
    /// <summary>The worker process died on this file (native crash); the batch went on after it.</summary>
    Crashed,
}

public sealed class StepFileOutcome
{
    public string Id { get; init; } = "";
    public string Path { get; init; } = "";
    public StepFileStatus Status { get; init; }
    /// <summary>The technical detail of a failure: the worker's error text, the seconds of the time limit, the exit code.</summary>
    public string? Detail { get; init; }
    public StepFileResult? Result { get; init; }
    public bool IsOk => Status == StepFileStatus.Ok && Result != null;

    /// <summary>Estonian one-liner for logs and exception texts; the user interface builds its own texts from <see cref="Status"/>.</summary>
    public string Message => Status switch
    {
        StepFileStatus.Ok => "",
        StepFileStatus.NotFound => "Faili ei leitud.",
        StepFileStatus.Failed => "STEP-faili analüüs ebaõnnestus: " + Detail,
        StepFileStatus.TimedOut => $"Analüüs ei lõppenud {Detail} sekundiga; fail jäeti vahele.",
        StepFileStatus.Crashed => $"Analüüsi töötaja kukkus sellel failil ({Detail}); fail jäeti vahele.",
        _ => ""
    };
}

public sealed class StepBatchResult
{
    /// <summary>One outcome per input file, in the order of the input.</summary>
    public IReadOnlyList<StepFileOutcome> Files { get; init; } = Array.Empty<StepFileOutcome>();
    public StepEngineInfo? Engine { get; init; }
    /// <summary>How many times the worker was started again after the file that stalled or crashed it.</summary>
    public int Restarts { get; init; }
    public TimeSpan Elapsed { get; init; }
}

public sealed record StepImportProgress(int Done, int Total, string? CurrentFile, int Restarts);

public enum StepRuntimeProblem
{
    /// <summary>The worker could not be started or ended without a result before the first file.</summary>
    StartFailed,
    /// <summary>The worker answered with a global error (response.json "error").</summary>
    WorkerError,
    /// <summary>The worker did not start working within the start-up limit.</summary>
    StartTimeout,
    /// <summary>The STEP component (OpenCascade) is not installed in the import runtime.</summary>
    ComponentMissing,
    /// <summary>The STEP component is installed (its package folder is there) but does not start: the message is the worker's own
    /// reason (a library that does not load, e.g. because the runtime's path is too long), not the install hint.</summary>
    ComponentBroken,
}

public sealed class StepRuntimeException(StepRuntimeProblem problem, string message) : Exception(message)
{
    public StepRuntimeProblem Problem { get; } = problem;
}

/// <summary>Limits and options of a batch. Times scale with the size and the number of the files: a file may take
/// <see cref="FileBudget"/> without any sign of progress, the whole batch <see cref="TotalBudget"/>.</summary>
public sealed class StepImportSettings
{
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(120);
    /// <summary>Time a file may stall the worker, before the size term (measured on 3673 files: median 0.10 s, slowest 4.4 s).</summary>
    public TimeSpan FileBaseTimeout { get; init; } = TimeSpan.FromSeconds(60);
    public double SecondsPerMegabyte { get; init; } = 40;
    public TimeSpan TotalBasePerFile { get; init; } = TimeSpan.FromSeconds(10);
    public double TotalSecondsPerMegabyte { get; init; } = 60;
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(150);
    /// <summary>Chord error of the flattened rings, mm (the DXF reader uses 0.02 as well).</summary>
    public double FlattenToleranceMm { get; init; } = 0.02;
    public double MaxThicknessMm { get; init; } = 40;
    /// <summary>False: the worker classifies and measures but does not send contours (a quick look).</summary>
    public bool Geometry { get; init; } = true;
    public string? WorkspaceRoot { get; init; }
    public bool KeepWorkspace { get; init; }
    /// <summary>Largest memory (bytes) a worker process may commit (Windows job object); 0 = no limit.</summary>
    public long MemoryCapBytes { get; init; }
    public Action<string>? Log { get; init; }
    /// <summary>Whether the STEP component (OCP) is installed for the worker's executable; null = <see cref="StepRuntime.HasOcp"/> (a test
    /// worker is not a Python of a runtime). Decides between "not installed" and "installed but does not start".</summary>
    public Func<string, bool>? ComponentInstalled { get; init; }

    public TimeSpan FileBudget(long bytes) => FileBaseTimeout + TimeSpan.FromSeconds(SecondsPerMegabyte * Math.Max(0, bytes) / 1048576.0);
    public TimeSpan TotalBudget(IEnumerable<long> sizes)
        => StartupTimeout + sizes.Aggregate(TimeSpan.Zero, (sum, b) => sum + TotalBasePerFile + TimeSpan.FromSeconds(TotalSecondsPerMegabyte * Math.Max(0, b) / 1048576.0));
}

/// <summary>Runs the Python STEP worker (tools\step_import\worker.py) in a separate hidden process: one process analyses a whole
/// batch of files, writes every finished file to results.jsonl at once and its position to progress.json. The service reads both
/// while the worker runs, ends it when a file makes no progress for longer than its budget or when the user cancels (the whole
/// process tree), and starts it again after the file that stalled or crashed it, so one bad file never costs the others. The UI
/// thread is never involved: the work runs on the thread pool and progress comes through <see cref="IProgress{T}"/>.</summary>
public sealed class StepImportService
{
    private readonly StepWorkerCommand _command;
    private readonly StepImportSettings _settings;

    public StepImportService(StepWorkerCommand command, StepImportSettings? settings = null)
    {
        _command = command ?? throw new ArgumentNullException(nameof(command));
        _settings = settings ?? new StepImportSettings();
    }

    /// <summary>A service for the installed import runtime, or null with the reason (see <see cref="StepRuntime"/>).</summary>
    public static StepImportService? TryCreate(out StepRuntimeStatus status, StepImportSettings? settings = null)
    {
        status = StepRuntime.Check();
        return status.Command == null ? null : new StepImportService(status.Command, settings);
    }

    public Task<StepBatchResult> AnalyzeAsync(IReadOnlyList<string> files, IProgress<StepImportProgress>? progress = null, CancellationToken ct = default)
        => Task.Run(() => RunAsync(files, progress, ct), ct);

    private sealed record Input(string Id, string Path, long Bytes);

    private async Task<StepBatchResult> RunAsync(IReadOnlyList<string> files, IProgress<StepImportProgress>? progress, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var inputs = files.Select((path, i) => new Input("f" + i.ToString(CultureInfo.InvariantCulture), path, SizeOf(path))).ToList();
        var outcomes = new Dictionary<string, StepFileOutcome>();
        foreach (var input in inputs.Where(i => !File.Exists(i.Path)))
            outcomes[input.Id] = new StepFileOutcome { Id = input.Id, Path = input.Path, Status = StepFileStatus.NotFound };
        var pending = inputs.Where(i => !outcomes.ContainsKey(i.Id)).ToList();
        string root = _settings.WorkspaceRoot ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Calculaator-step", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        StepEngineInfo? engine = null;
        int restarts = 0, attempt = 0, idleAttempts = 0;
        var totalLimit = _settings.TotalBudget(pending.Select(i => i.Bytes));
        void Report(string? current) => progress?.Report(new StepImportProgress(outcomes.Count, inputs.Count, current, restarts));
        try
        {
            Report(null);
            while (pending.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var left = totalLimit - clock.Elapsed;
                if (left <= TimeSpan.Zero)
                {
                    foreach (var input in pending)
                        outcomes[input.Id] = new StepFileOutcome { Id = input.Id, Path = input.Path, Status = StepFileStatus.TimedOut, Detail = ((int)totalLimit.TotalSeconds).ToString(CultureInfo.InvariantCulture) };
                    _settings.Log?.Invoke($"STEP import: kogu ajapiir {totalLimit.TotalSeconds:0} s täis, {pending.Count} faili jäi tegemata.");
                    break;
                }
                int before = outcomes.Count;
                var run = await RunAttemptAsync(System.IO.Path.Combine(root, "run" + (++attempt).ToString(CultureInfo.InvariantCulture)), pending, outcomes, left, Report, ct).ConfigureAwait(false);
                engine ??= run.Engine;
                pending = pending.Where(i => !outcomes.ContainsKey(i.Id)).ToList();
                if (run.Abnormal) restarts++;
                idleAttempts = outcomes.Count > before ? 0 : idleAttempts + 1;
                if (pending.Count > 0 && idleAttempts >= 2)
                    throw new StepRuntimeException(StepRuntimeProblem.StartFailed,
                        "STEP-töötaja lõpetas korduvalt ilma ühegi failita valmis saamata. " + run.Tail);
            }
        }
        finally
        {
            if (!_settings.KeepWorkspace)
            {
                try { Directory.Delete(root, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* temp files; the next start uses a new folder */ }
            }
        }
        Report(null);
        var result = new StepBatchResult { Files = inputs.Select(i => outcomes[i.Id]).ToList(), Engine = engine, Restarts = restarts, Elapsed = clock.Elapsed };
        _settings.Log?.Invoke($"STEP import: {inputs.Count} faili, {result.Files.Count(f => f.IsOk)} korras, {result.Files.Count(f => !f.IsOk)} vigast, {restarts} taaskäivitust, {clock.Elapsed.TotalSeconds:0.0} s"
            + (engine != null ? $", mootor {engine}" : ""));
        return result;
    }

    private static long SizeOf(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return 0; }
    }

    private sealed record Attempt(bool Abnormal, StepEngineInfo? Engine, string Tail);

    private async Task<Attempt> RunAttemptAsync(string dir, List<Input> pending, Dictionary<string, StepFileOutcome> outcomes, TimeSpan totalLeft,
        Action<string?> report, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        string requestPath = System.IO.Path.Combine(dir, "request.json"), responsePath = System.IO.Path.Combine(dir, "response.json"),
            resultsPath = System.IO.Path.Combine(dir, "results.jsonl"), progressPath = System.IO.Path.Combine(dir, "progress.json");
        var byId = pending.ToDictionary(i => i.Id);
        var request = new
        {
            version = 1,
            inputs = pending.Select(i => new { id = i.Id, path = i.Path }).ToList(),
            options = new { flatten_tol = _settings.FlattenToleranceMm, max_thickness = _settings.MaxThicknessMm, geometry = _settings.Geometry },
            results = resultsPath,
            progress = progressPath,
        };
        await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request), new UTF8Encoding(false), ct).ConfigureAwait(false);

        var start = new ProcessStartInfo(_command.Executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = false, WorkingDirectory = dir,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in _command.Arguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add(requestPath);
        start.ArgumentList.Add(responsePath);
        start.Environment["PYTHONUTF8"] = "1";
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        // numpy's OpenBLAS reserves thread buffers for every logical core (0.75-1.4 GB of commit memory per process; measured
        // 05.10.2026): the cause of native crashes when the commit limit was reached.
        foreach (string name in new[] { "OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS" }) start.Environment[name] = "1";

        Process process;
        try { process = Process.Start(start) ?? throw new InvalidOperationException("Protsess ei käivitunud."); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            throw new StepRuntimeException(StepRuntimeProblem.StartFailed, $"STEP-töötajat ei saanud käivitada ({_command.Executable}): {ex.Message}");
        }
        using (process)
        using (var job = ProcessJob.Attach(process, _settings.MemoryCapBytes))
        {
            var stdout = new TailReader(process.StandardOutput);
            var stderr = new TailReader(process.StandardError);
            var results = new JsonLinesTail(resultsPath);
            var born = Stopwatch.StartNew();
            var stall = Stopwatch.StartNew();
            string? current = null;
            bool sawProgress = false, killed = false, startTimeout = false;
            string? culprit = null;
            long culpritBytes = 0;
            StepEngineInfo? engine = null;

            void Take()
            {
                foreach (string line in results.ReadNew())
                {
                    StepFileResult? file;
                    try { file = StepJson.Deserialize<StepFileResult>(line); }
                    catch (JsonException ex)
                    {
                        _settings.Log?.Invoke("STEP import: loetamatu tulemusrida jäeti vahele: " + ex.Message);
                        continue;
                    }
                    if (file == null || !byId.TryGetValue(file.Id, out var input) || outcomes.ContainsKey(file.Id)) continue;
                    outcomes[file.Id] = file.Ok
                        ? new StepFileOutcome { Id = file.Id, Path = input.Path, Status = StepFileStatus.Ok, Result = file }
                        : new StepFileOutcome { Id = file.Id, Path = input.Path, Status = StepFileStatus.Failed, Detail = file.Error ?? "teadmata viga" };
                    stall.Restart();
                    report(null);
                }
            }

            void Watch()
            {
                var p = ReadProgress(progressPath);
                if (p == null) return;
                sawProgress = true;
                if (p.Current != current)
                {
                    current = p.Current;
                    stall.Restart();
                    if (current != null && byId.TryGetValue(current, out var input)) report(input.Path);
                }
            }

            try
            {
                while (!process.HasExited)
                {
                    Take();
                    Watch();
                    if (!sawProgress && born.Elapsed > _settings.StartupTimeout)
                    {
                        startTimeout = killed = true;
                        break;
                    }
                    if (sawProgress && current != null && byId.TryGetValue(current, out var cur) && !outcomes.ContainsKey(current) && stall.Elapsed > _settings.FileBudget(cur.Bytes))
                    {
                        culprit = current;
                        culpritBytes = cur.Bytes;
                        killed = true;
                        break;
                    }
                    if (born.Elapsed > totalLeft)
                    {
                        killed = true;
                        break;
                    }
                    await Task.Delay(_settings.PollInterval, ct).ConfigureAwait(false);
                }
                if (killed) await KillAndWaitAsync(process).ConfigureAwait(false);
                else await WaitExitAsync(process, ct).ConfigureAwait(false);
            }
            catch
            {
                // Cancelled by the user or failed: the worker (the whole tree) must not outlive the call.
                Kill(process);
                throw;
            }
            await stdout.DoneAsync().ConfigureAwait(false);
            await stderr.DoneAsync().ConfigureAwait(false);
            Take();
            Watch();
            string tail = Tail(stderr.Text, stdout.Text);
            int exitCode = process.HasExited ? process.ExitCode : -1;

            StepWorkerResponse? response = ReadResponse(responsePath);
            engine = response?.Engine;
            if (response?.Error != null)
            {
                string code = response.Code ?? "";
                if (code == "ocp_missing")
                {
                    // The worker says "not installed" for every ImportError. When the package is there, that is wrong advice: a reinstall
                    // does not help when a library does not load (e.g. the runtime's path is too long) - the user gets the worker's reason.
                    if ((_settings.ComponentInstalled ?? StepRuntime.HasOcp)(_command.Executable))
                        throw new StepRuntimeException(StepRuntimeProblem.ComponentBroken, WorkerReason(response.Error));
                    throw new StepRuntimeException(StepRuntimeProblem.ComponentMissing, "STEP-tugi (OpenCascade) ei ole paigaldatud: " + response.Error);
                }
                throw new StepRuntimeException(StepRuntimeProblem.WorkerError, "STEP-töötaja viga: " + response.Error);
            }
            if (startTimeout)
                throw new StepRuntimeException(StepRuntimeProblem.StartTimeout, $"STEP-töötaja ei alustanud tööd {_settings.StartupTimeout.TotalSeconds:0} sekundiga. {tail}");

            bool finishedCleanly = !killed && response != null && exitCode == 0;
            if (finishedCleanly)
            {
                // Every input of the request must have a line; a missing one is a worker defect, not a reason to wait.
                foreach (var input in pending.Where(i => !outcomes.ContainsKey(i.Id)))
                    outcomes[input.Id] = new StepFileOutcome { Id = input.Id, Path = input.Path, Status = StepFileStatus.Failed, Detail = "töötaja ei andnud sellele failile tulemust" };
                return new Attempt(false, engine, tail);
            }

            _settings.Log?.Invoke($"STEP import: töötaja lõppes ebanormaalselt (väljumiskood {ExitText(exitCode)}, peatatud: {(killed ? "jah" : "ei")}, response.json: {(response != null ? "olemas" : "puudub")}, "
                + $"{process.StartTime:HH:mm:ss}–{DateTime.Now:HH:mm:ss}, fail #{current ?? "–"}).");
            // Stalled, cancelled by the limit, or died: the file the worker was on is the one to leave out.
            if (culprit == null && current != null && byId.ContainsKey(current) && !outcomes.ContainsKey(current))
            {
                culprit = current;
                culpritBytes = byId[current].Bytes;
            }
            if (culprit != null)
            {
                var input = byId[culprit];
                outcomes[culprit] = killed
                    ? new StepFileOutcome { Id = culprit, Path = input.Path, Status = StepFileStatus.TimedOut, Detail = ((int)_settings.FileBudget(culpritBytes).TotalSeconds).ToString(CultureInfo.InvariantCulture) }
                    : new StepFileOutcome { Id = culprit, Path = input.Path, Status = StepFileStatus.Crashed, Detail = "väljumiskood " + ExitText(exitCode) };
                _settings.Log?.Invoke($"STEP import: töötaja {(killed ? "peatati" : "kukkus")} failil #{culprit} (väljumiskood {ExitText(exitCode)}); fail jäeti vahele, partii jätkub." + (tail.Length > 0 ? " " + tail : ""));
                report(null);
            }
            else if (!sawProgress && outcomes.Count == 0 && !killed)
            {
                // Nothing was started: a start-up failure (broken Python, import error) repeats on every try.
                throw new StepRuntimeException(StepRuntimeProblem.StartFailed, $"STEP-töötaja lõpetas enne esimest faili (väljumiskood {ExitText(exitCode)}). {tail}");
            }
            else if (killed && culprit == null)
            {
                // The batch's total budget ran out between two files.
                foreach (var input in pending.Where(i => !outcomes.ContainsKey(i.Id)))
                    outcomes[input.Id] = new StepFileOutcome { Id = input.Id, Path = input.Path, Status = StepFileStatus.TimedOut, Detail = ((int)totalLeft.TotalSeconds).ToString(CultureInfo.InvariantCulture) };
            }
            return new Attempt(true, engine, tail);
        }
    }

    private static string ExitText(int code) => code is >= 0 and < 1000 ? code.ToString(CultureInfo.InvariantCulture) : "0x" + unchecked((uint)code).ToString("X8", CultureInfo.InvariantCulture);

    private static string Tail(string errors, string output)
    {
        string text = (errors.Trim().Length > 0 ? errors : output).Trim();
        return text.Length <= 600 ? text : "…" + text[^600..];
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { /* already gone */ }
    }

    /// <summary>Ends the process tree and waits (at most 10 s) until Windows has finished it: Kill returns before the process is gone.</summary>
    private static async Task KillAndWaitAsync(Process process)
    {
        Kill(process);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await process.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* it did not end in time; the job object ends it with the handle */ }
    }

    private static Task WaitExitAsync(Process process, CancellationToken ct) => process.WaitForExitAsync(ct);

    private static StepWorkerProgress? ReadProgress(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return StepJson.Deserialize<StepWorkerProgress>(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The worker's reason for an ImportError without the install hint it appends ("… (the STEP component is not installed: run
    /// Setup-Import.cmd step)"), which is wrong when the package is installed.</summary>
    internal static string WorkerReason(string error)
    {
        const string hint = "(the STEP component is not installed";
        int at = error.IndexOf(hint, StringComparison.Ordinal);
        string reason = (at > 0 ? error[..at] : error).Trim();
        return reason.Length > 0 ? reason : error.Trim();
    }

    private static StepWorkerResponse? ReadResponse(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return StepJson.Deserialize<StepWorkerResponse>(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Keeps the last part of a redirected stream and reads it to the end (an unread pipe would block the worker).</summary>
    private sealed class TailReader
    {
        private const int Keep = 6000;
        private readonly StringBuilder _text = new();
        private readonly Task _task;

        public TailReader(StreamReader reader)
        {
            _task = Task.Run(async () =>
            {
                var buffer = new char[2048];
                int n;
                try
                {
                    while ((n = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                    {
                        lock (_text)
                        {
                            _text.Append(buffer, 0, n);
                            if (_text.Length > Keep * 2) _text.Remove(0, _text.Length - Keep);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException) { /* the process ended */ }
            });
        }

        public async Task DoneAsync()
        {
            await Task.WhenAny(_task, Task.Delay(3000)).ConfigureAwait(false);
        }

        public string Text { get { lock (_text) return _text.Length > Keep ? _text.ToString(_text.Length - Keep, Keep) : _text.ToString(); } }
    }

    /// <summary>New complete lines of a growing UTF-8 file (the worker appends and flushes a line per finished file).</summary>
    private sealed class JsonLinesTail(string path)
    {
        private long _offset;
        private byte[] _carry = Array.Empty<byte>();

        public IEnumerable<string> ReadNew()
        {
            var lines = new List<string>();
            try
            {
                if (!File.Exists(path)) return lines;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length <= _offset) return lines;
                stream.Seek(_offset, SeekOrigin.Begin);
                var chunk = new byte[stream.Length - _offset];
                int read = stream.Read(chunk, 0, chunk.Length);
                _offset += read;
                var data = new byte[_carry.Length + read];
                Buffer.BlockCopy(_carry, 0, data, 0, _carry.Length);
                Buffer.BlockCopy(chunk, 0, data, _carry.Length, read);
                int from = 0;
                for (int i = 0; i < data.Length; i++)
                {
                    if (data[i] != (byte)'\n') continue;
                    if (i > from) lines.Add(Encoding.UTF8.GetString(data, from, i - from).TrimEnd('\r'));
                    from = i + 1;
                }
                _carry = from < data.Length ? data[from..] : Array.Empty<byte>();
            }
            catch (IOException) { /* the worker is writing; the next poll reads it */ }
            return lines;
        }
    }

    /// <summary>Windows job object around the worker: it dies with this process (KILL_ON_JOB_CLOSE), also when the program crashes,
    /// and may be capped in memory. Best effort: without a job the worker is still ended by <see cref="Kill"/>.</summary>
    private sealed class ProcessJob : IDisposable
    {
        private IntPtr _job;

        private ProcessJob(IntPtr job) => _job = job;

        public static ProcessJob Attach(Process process, long memoryCapBytes)
        {
            if (!OperatingSystem.IsWindows()) return new(IntPtr.Zero);
            IntPtr job = IntPtr.Zero;
            try
            {
                job = NativeJob.CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return new(IntPtr.Zero);
                var info = new NativeJob.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = NativeJob.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                if (memoryCapBytes > 0)
                {
                    info.BasicLimitInformation.LimitFlags |= NativeJob.JOB_OBJECT_LIMIT_PROCESS_MEMORY;
                    info.ProcessMemoryLimit = (UIntPtr)(ulong)memoryCapBytes;
                }
                if (!NativeJob.SetInformationJobObject(job, NativeJob.JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<NativeJob.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>())
                    || !NativeJob.AssignProcessToJobObject(job, process.Handle))
                {
                    NativeJob.CloseHandle(job);
                    return new(IntPtr.Zero);
                }
                return new(job);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or EntryPointNotFoundException or DllNotFoundException)
            {
                if (job != IntPtr.Zero) NativeJob.CloseHandle(job);
                return new(IntPtr.Zero);
            }
        }

        public void Dispose()
        {
            if (_job == IntPtr.Zero) return;
            NativeJob.CloseHandle(_job);
            _job = IntPtr.Zero;
        }
    }

    private static class NativeJob
    {
        public const uint JOB_OBJECT_LIMIT_PROCESS_MEMORY = 0x100, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
        public const int JobObjectExtendedLimitInformation = 9;

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);
    }
}
