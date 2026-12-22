using FinestSteelCalculator.Infrastructure.Persistence;
using System.IO;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>What is missing for the STEP import (the optional component of the Python import runtime).</summary>
public enum StepRuntimeState
{
    Ready,
    /// <summary>No python.exe of the import runtime (Setup-Import.cmd has not been run).</summary>
    PythonMissing,
    /// <summary>The runtime exists, the STEP component (OpenCascade, package OCP) is not installed in it (Setup-Import.cmd step).</summary>
    ComponentMissing,
    /// <summary>ImportTools\step\worker.py is missing from the program folder (an incomplete build).</summary>
    WorkerFilesMissing,
}

/// <summary>How to start the worker: the executable and the arguments that come before the request and response paths.</summary>
public sealed record StepWorkerCommand(string Executable, IReadOnlyList<string> Arguments)
{
    public override string ToString() => Executable + (Arguments.Count > 0 ? " " + string.Join(' ', Arguments) : "");
}

public sealed record StepRuntimeStatus(StepRuntimeState State, StepWorkerCommand? Command, string? Python)
{
    public bool IsReady => State == StepRuntimeState.Ready;
}

/// <summary>Finds the import runtime installed by Setup-Import.cmd (%LOCALAPPDATA%\Calculaator\import-runtime, or import-runtime
/// next to the program) and the STEP worker script that ships with the program (ImportTools\step\worker.py).</summary>
public static class StepRuntime
{
    /// <summary>The command line to run the worker is the Python of the import runtime and the script.</summary>
    public static StepRuntimeStatus Check(string? localAppData = null, string? baseDirectory = null)
    {
        string? python = FindPython(localAppData, baseDirectory);
        if (python == null) return new(StepRuntimeState.PythonMissing, null, null);
        string script = ScriptPath(baseDirectory);
        if (!File.Exists(script)) return new(StepRuntimeState.WorkerFilesMissing, null, python);
        if (!HasOcp(python)) return new(StepRuntimeState.ComponentMissing, null, python);
        return new(StepRuntimeState.Ready, new StepWorkerCommand(python, new[] { script }), python);
    }

    /// <summary>python.exe of the import runtime, or null when it is not installed (same places as the drawing worker).</summary>
    public static string? FindPython(string? localAppData = null, string? baseDirectory = null)
    {
        localAppData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        baseDirectory ??= WorkspacePaths.Assets;
        string python = Path.Combine(localAppData, "Calculaator", "import-runtime", "Scripts", "python.exe");
        if (File.Exists(python)) return python;
        python = Path.Combine(baseDirectory, "import-runtime", "Scripts", "python.exe");
        return File.Exists(python) ? python : null;
    }

    public static string ScriptPath(string? baseDirectory = null)
        => Path.Combine(baseDirectory ?? WorkspacePaths.Assets, "ImportTools", "step", "worker.py");

    /// <summary>True when the OpenCascade package is installed next to this python (venv layout: Lib\site-packages\OCP). A file
    /// check, not an import: importing OCP takes 2-6 seconds.</summary>
    public static bool HasOcp(string pythonExe)
    {
        string? scripts = Path.GetDirectoryName(pythonExe);
        string? root = scripts == null ? null : Path.GetDirectoryName(scripts);
        if (root == null) return false;
        return File.Exists(Path.Combine(root, "Lib", "site-packages", "OCP", "__init__.py"))
            || Directory.Exists(Path.Combine(root, "Lib", "site-packages", "OCP"));
    }
}
