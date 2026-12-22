using FinestSteelCalculator.Infrastructure.Persistence;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>2.7.30 (E4): Calculaator's optional Python import engine (Setup-Import.cmd, <c>ImportTools\worker.py</c>), plugged into the shared library as
/// <see cref="DrawingPreparationService.PythonFallback"/> (PDF, pictures, a layer chosen by hand, an outline the built-in DXF reader could not close).
/// The code is what <c>DrawingPreparationService.FindPython</c> and <c>AnalyzeWithWorkerAsync</c> were before the move.</summary>
public static class PythonImportEngine
{
    /// <summary>python.exe of the import engine installed by Setup-Import.cmd, or null when it is not installed.</summary>
    public static string? Find()
    {
        string python = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Calculaator", "import-runtime", "Scripts", "python.exe");
        if (File.Exists(python)) return python;
        python = Path.Combine(WorkspacePaths.ImportRuntime, "Scripts", "python.exe");
        return File.Exists(python) ? python : null;
    }

    public static async Task<PreparedDrawing> AnalyzeAsync(Dictionary<string,object> request, string workspace, CancellationToken ct, string? language)
    {
        string script = Path.Combine(WorkspacePaths.Assets,"ImportTools","worker.py");
        if (!File.Exists(script)) throw new FileNotFoundException(DwgTexts.T(DwgTexts.WorkerMissing,language));
        string input = Path.Combine(workspace,"request.json"), output = Path.Combine(workspace,"response.json");
        await File.WriteAllTextAsync(input,JsonSerializer.Serialize(DwgTexts.WorkerRequest(request,language)),ct);
        string python = Find()
            ?? throw new InvalidOperationException(DwgTexts.T(DwgTexts.EngineMissing,language));
        var start = new ProcessStartInfo(python) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true, RedirectStandardOutput=true };
        start.ArgumentList.Add(script);start.ArgumentList.Add(input);start.ArgumentList.Add(output);
        start.Environment["PYTHONUTF8"]="1";
        using var process = Process.Start(start) ?? throw new InvalidOperationException(DwgTexts.T(DwgTexts.EngineNotStarted,language));
        using var cancel = ct.Register(() => { try { if(!process.HasExited) process.Kill(entireProcessTree:true); } catch(InvalidOperationException){} });
        Task<string> stderr=process.StandardError.ReadToEndAsync(), stdout=process.StandardOutput.ReadToEndAsync();
        try { await process.WaitForExitAsync(ct); }
        catch(OperationCanceledException) { try { process.Kill(entireProcessTree:true); } catch(InvalidOperationException){} throw; }
        string errors=await stderr;await stdout;ct.ThrowIfCancellationRequested();
        if(!File.Exists(output)) throw new InvalidOperationException(DwgTexts.Fmt(DwgTexts.ImportFailed,language,errors[..Math.Min(errors.Length,1200)]));
        string json=await File.ReadAllTextAsync(output,ct);
        using var doc=JsonDocument.Parse(json);
        if(doc.RootElement.TryGetProperty("error",out var error))
        {
            string message = error.GetString() ?? DwgTexts.T(DwgTexts.EngineEndedDefault,language);
            if (message.Contains("No module named", StringComparison.OrdinalIgnoreCase))
                message += DwgTexts.T(DwgTexts.EngineDependencies,language);
            throw new InvalidOperationException(message);
        }
        if(process.ExitCode!=0) throw new InvalidOperationException(DwgTexts.Fmt(DwgTexts.EngineEnded,language,errors[..Math.Min(errors.Length,1200)]));
        return JsonSerializer.Deserialize<PreparedDrawing>(json,new JsonSerializerOptions { PropertyNameCaseInsensitive=true })
            ?? throw DwgTexts.Invalid(DwgTexts.EmptyResponse,language);
    }
}
