using FinestSteelCalculator.App.Wpf;

/// <summary>Calculaatori Ui.Smoke puhastaja jaotiste teenustaseme osa ilma aknata (vt ../../SOURCE.md). Asendab ISmokeSection/SmokeContext-i.</summary>
interface ICleanerSection { string Title { get; } void Run(SmokeContext ctx); }

sealed class SmokeContext
{
    public int Passed { get; private set; }
    public Action<bool, string> Check { get; }
    public SmokeContext() => Check = (ok, name) => { if (!ok) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); Passed++; };
}

static class CleanerChecks
{
    public static int Run()
    {
        string logs = Path.Combine(Path.GetTempPath(), "drawingprep-cleaner-checks-" + Environment.ProcessId);
        Directory.CreateDirectory(logs);
        DrawingPrepLog.SetLogDirectory(logs);   // logipõhine kontroll (T1b) loeb DrawingPrepLog.LogFilePath-i
        try
        {
            var ctx = new SmokeContext();
            foreach (ICleanerSection section in new ICleanerSection[] { new DwgScaleChecks(), new DwgViewChoiceChecks(), new DwgRepairsChecks(), new DwgAttentionChecks(), new DwgBlockExportChecks(), new DwgLeaderChecks(), new HookChecks() })
            {
                Console.WriteLine("== " + section.Title);
                section.Run(ctx);
            }
            Console.WriteLine($"Cleaner: {ctx.Passed} checks passed.");
            return 0;
        }
        finally
        {
            DrawingPrepLog.SetLogDirectory(null);
            try { Directory.Delete(logs, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
