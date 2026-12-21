using System.Diagnostics;
using System.IO;
using FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.28 integrator (the one "põhimine" finding of the independent check of the DWG texts): with the Python import engine installed the cleaner falls back to
/// <c>ImportTools\worker.py</c> for an outline the built-in reader cannot close, and the worker's warnings and errors were Estonian in the English interface.
/// The worker now takes <c>"language": "en"</c> from the request (the Estonian request is what it was, the texts of the Estonian side are the same literals).
/// Here: the request the cleaner writes carries the key in English only, and the Python test of the worker (<c>tests\drawing_import\test_worker_language.py</c>,
/// copied next to the program) runs with the worker next to the program - on a Python found on this machine; without Python (or without Pillow, numpy, scipy) the
/// check is skipped, the same as the import engine itself is optional. Synthetic images and a stand-in of ezdxf only.
/// </summary>
sealed class WorkerLanguageSmoke : ISmokeSection
{
    public string Title => "Python import engine texts (2.7.28): the language reaches worker.py";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var request = new Dictionary<string, object> { ["input"] = "x.dxf", ["tolerance"] = 0.05 };
        var english = DwgTexts.WorkerRequest(request, "en");
        check(english.TryGetValue("language", out var lang) && "en".Equals(lang) && !ReferenceEquals(english, request) && !request.ContainsKey("language") && english["input"] is "x.dxf",
            "W1: the worker request of the English interface carries language=en (a copy: the caller's request is untouched)");
        check(ReferenceEquals(DwgTexts.WorkerRequest(request, "et"), request) && ReferenceEquals(DwgTexts.WorkerRequest(request, null), request) && !request.ContainsKey("language"),
            "W2: the Estonian (and the unspecified) request is exactly the request of 2.7.27 - no new key");

        string worker = Path.Combine(AppContext.BaseDirectory, "ImportTools", "worker.py");
        string test = Path.Combine(AppContext.BaseDirectory, "Golden", "test_worker_language.py");
        check(File.Exists(worker) && File.Exists(test), "W3: worker.py and its language test are next to the program");
        if (!File.Exists(worker) || !File.Exists(test)) return;
        string? python = FindPython();
        if (python == null) { check(true, "W4: no Python on this machine - the worker language test is skipped (the import engine is optional)"); return; }

        var start = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(test)! };
        start.ArgumentList.Add("-I"); start.ArgumentList.Add(test);
        start.Environment["CALCULAATOR_WORKER_PY"] = worker;
        start.Environment["PYTHONUTF8"] = "1";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        bool done = process.WaitForExit(120_000);
        if (!done) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
        string output = (stdout.Result + stderr.Result).Trim();
        string tail = output.Length > 1500 ? output[^1500..] : output;
        if (done && process.ExitCode == 77) check(true, "W4: this Python lacks Pillow / numpy / scipy - the worker language test is skipped (" + tail.Replace('\n', ' ') + ")");
        else check(done && process.ExitCode == 0, "W4: the worker language test (error and warning texts in both languages, the DXF path on a stand-in of ezdxf, the command line) passes" + (done && process.ExitCode == 0 ? "" : " - " + tail));
    }

    /// <summary>The import engine's own python.exe when it is installed (it has Pillow, numpy and scipy), otherwise a python.exe on the PATH (not the Microsoft Store stub).</summary>
    static string? FindPython()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "import-runtime", "Scripts", "python.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Calculaator", "import-runtime", "Scripts", "python.exe"),
        };
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (dir.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) continue;
            try { candidates.Add(Path.Combine(dir.Trim('"'), "python.exe")); } catch (ArgumentException) { }
        }
        return candidates.FirstOrDefault(File.Exists);
    }
}
