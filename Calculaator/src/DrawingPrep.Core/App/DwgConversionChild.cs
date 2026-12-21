using System.Diagnostics;
using System.IO;
using System.Text.Json;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// The DWG reader (ACadSharp) trusts the sizes written in the file: a damaged DWG of 12 KB can make it allocate 4 GB and run for half a
/// minute, and nothing in-process can stop it (a thread cannot be aborted, the memory is not limited). In the application the conversion
/// therefore runs in a child process of the same program (<c>Calculaator.exe --dwg-convert …</c>, no window) that the parent watches:
/// it is killed when it uses too much memory, takes too long or the operator presses "Peata", and the row says why. The application
/// itself never reads a DWG. Outside the application (tests, tools) the conversion stays in-process.
/// 2.7.30 (E4): the class lives in the shared library DrawingPrep.Core; the host decides which program is the converter. The host points
/// <see cref="DwgConversionService.ChildExecutable"/> at its own executable and, in that executable, calls <see cref="RunChild"/> when it is started with
/// <see cref="Switch"/> (Calculaator: a [ModuleInitializer] in Calculaator.App, so before any window exists; the cleaner's DrawingPrep.Worker: its own Main).
/// </summary>
public static class DwgConversionChild
{
    /// <summary>The first argument of the converter process: <c>&lt;program&gt; --dwg-convert &lt;source&gt; &lt;workspace&gt; &lt;parent process id&gt; [&lt;language&gt;]</c>.</summary>
    public const string Switch = "--dwg-convert";
    private const string ResultFile = "dwg-result.json";

    private static readonly JsonSerializerOptions Json = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals, IncludeFields = false };

    /// <summary>Converts <paramref name="source"/> in this process (the converter child), writes the answer into <paramref name="workspace"/> and returns the exit code of the process
    /// (0 = converted, 3 = failed with a reason in the answer file, 4 = the parent is gone, 9 = unexpected). The host calls it at the start of its converter executable and ends with the code
    /// (<c>Environment.Exit</c>), before any window, application object or license code exists. A parent process id of 0 or less means no parent watch.
    /// The language ("et" / "en") is optional (2.7.28: the converter has no settings of its own and writes its error texts in the language the parent asks for); without it the texts are Estonian.
    /// The log folder of the parent (<see cref="DrawingPrepLog.LogDirectoryVariable"/>) is taken over when the host has set up no logging of its own.</summary>
    public static int RunChild(string source, string workspace, int parentProcess, string? language = null)
    {
        try
        {
            if (DrawingPrepLog.Sink == null && Environment.GetEnvironmentVariable(DrawingPrepLog.LogDirectoryVariable) is { Length: > 0 } inherited)
                DrawingPrepLog.SetLogDirectory(inherited);
        }
        catch (Exception) { /* logging never stops the conversion */ }
        try { return Run(source, workspace, parentProcess, language); }
        catch (Exception) { return 9; }
    }

    private static int Run(string source, string workspace, int parentProcess, string? language)
    {
        language = language == "en" ? "en" : "et";                // the child has no settings: without the argument its texts are Estonian
        StartParentWatch(parentProcess);
        string result = Path.Combine(workspace, ResultFile);
        try
        {
            Directory.CreateDirectory(workspace);
            var conversion = DwgConversionService.ConvertInProcess(source, workspace, CancellationToken.None, language);
            File.WriteAllText(result, JsonSerializer.Serialize(new ChildResult { Conversion = conversion }, Json));
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(result, JsonSerializer.Serialize(new ChildResult
                {
                    // The row shows a short reason in the language of the parent; the exception itself (English .NET text, stack) travels as Details and is written to app.log by the parent.
                    Error = ex is InvalidDataException or FileNotFoundException ? ex.Message : DwgConversionService.FailureMessage(ex, source, language),
                    ErrorType = ex.GetType().Name, Details = ex.ToString()
                }, Json));
            }
            catch (Exception) { }
            return 3;
        }
    }

    /// <summary>A converter whose parent is gone has nobody to answer to: it ends (the parent kills it normally; this covers a parent that died).</summary>
    private static void StartParentWatch(int parentProcess)
    {
        if (parentProcess <= 0) return;
        var thread = new Thread(() =>
        {
            try
            {
                using var parent = Process.GetProcessById(parentProcess);
                parent.WaitForExit();
            }
            catch (Exception) { }
            Environment.Exit(4);
        }) { IsBackground = true, Name = "dwg-convert parent watch" };
        thread.Start();
    }

    /// <summary>The converter process did not start (as opposed to: it started and failed).</summary>
    internal sealed class StartFailure(string message, Exception? inner) : Exception(message, inner);

    internal sealed class ChildResult
    {
        public DwgConversion? Conversion { get; set; }
        public string? Error { get; set; }
        public string? ErrorType { get; set; }
        public string? Details { get; set; }
    }

    /// <summary>Converts in a child process of <paramref name="executable"/> and watches it.</summary>
    internal static async Task<DwgConversion> ConvertAsync(string executable, string source, string workspace, long memoryLimitBytes, CancellationToken ct, string? language = null)
    {
        language ??= DwgTexts.Language;
        Directory.CreateDirectory(workspace);
        string resultPath = Path.Combine(workspace, ResultFile);
        try { File.Delete(resultPath); } catch (IOException) { }
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? workspace
        };
        foreach (var argument in new[] { Switch, source, workspace, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), language == "en" ? "en" : "et" }) start.ArgumentList.Add(argument);
        // The child writes its own log lines (the R13/R14 repair, dimension style notes, failures with their stack). It inherits only the environment of
        // this process, not a log folder that was set in code (tests, tools), so the folder in use here is handed over the same way
        // (in the application it is the usual %LOCALAPPDATA%\FinestSteelCalculator\Logs, so nothing changes there).
        try { if (DrawingPrepLog.ConfiguredLogDirectory is { } logDirectory) start.Environment[DrawingPrepLog.LogDirectoryVariable] = logDirectory; } catch (Exception) { }
        Process process;
        try { process = Process.Start(start) ?? throw new StartFailure("DWG teisendusprotsess ei käivitunud.", null); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { throw new StartFailure(ex.Message, ex); }
        using var processOwner = process;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        void Kill() { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (Exception) { } }
        using var cancelRegistration = ct.Register(Kill);
        long peak = 0;
        while (!process.HasExited)
        {
            if (ct.IsCancellationRequested) { Kill(); ct.ThrowIfCancellationRequested(); }
            try { process.Refresh(); peak = Math.Max(peak, process.PrivateMemorySize64); } catch (Exception) { }
            if (peak > memoryLimitBytes)
            {
                Kill();
                string message = DwgTexts.Fmt(DwgTexts.ChildMemory, language, memoryLimitBytes / 1_048_576, Path.GetFileName(source));
                DrawingPrepLog.Log("Puhastaja", DwgTexts.Fmt(DwgTexts.ChildMemory, "et", memoryLimitBytes / 1_048_576, Path.GetFileName(source)) + $" Tippmälu {peak / 1_048_576} MB.");   // the log is Estonian
                throw new InvalidDataException(message);
            }
            try { await Task.WhenAny(process.WaitForExitAsync(ct), Task.Delay(100, ct)).ConfigureAwait(false); }
            catch (OperationCanceledException) { Kill(); throw; }
        }
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        int exitCode = process.ExitCode;
        try { await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch (Exception) { }
        ct.ThrowIfCancellationRequested();
        ChildResult? result = null;
        try { if (File.Exists(resultPath)) result = JsonSerializer.Deserialize<ChildResult>(File.ReadAllText(resultPath), Json); }
        catch (Exception ex) when (ex is JsonException or IOException) { DrawingPrepLog.Log("Puhastaja", "DWG teisenduse vastust ei saanud lugeda: " + ex.Message); }
        if (result?.Conversion != null && exitCode == 0) return result.Conversion;
        if (result?.Error != null)
        {
            DrawingPrepLog.Log("Puhastaja", $"DWG teisendus ebaõnnestus ({result.ErrorType}): {Path.GetFileName(source)}" + (string.IsNullOrWhiteSpace(result.Details) ? "" : Environment.NewLine + result.Details));
            throw new InvalidDataException(result.Error);
        }
        string tail = (await errors.ConfigureAwait(false)).Trim();
        DrawingPrepLog.Log("Puhastaja", $"DWG teisendusprotsess lõppes ootamatult (kood 0x{exitCode:X}, tippmälu {peak / 1_048_576} MB): {Path.GetFileName(source)}. {tail}");
        throw DwgTexts.Invalid(DwgTexts.ChildCrashed, language, exitCode.ToString("X", System.Globalization.CultureInfo.InvariantCulture));
    }
}
