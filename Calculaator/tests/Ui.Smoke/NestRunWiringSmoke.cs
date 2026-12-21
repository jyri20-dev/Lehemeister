using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

/// <summary>
/// 2.7.17 integraator (I1–I3, jõudluse seaded): päris <c>NestPage.BtnBuildNest_Click</c> võltsmootoriga (lahendajat ei käivitata,
/// aknaid ega dialooge ei avata, logi ajutises kaustas).
/// <list type="bullet">
/// <item>„RUN START #n” on app.log-is ENNE, kui mootor käivitatakse; teenuse diagnostika read „#n +t s …”; „RUN END #n (tulemus)” lõpus;
///   pooleli jooksu ajal on seansi märgifailis „run=” ilma „runend=”-ita (krahhi korral teatab järgmine käivitus pooleli jooksust);</item>
/// <item>tühja tulemuse olekutekst põhjuse järgi (ajalimiit, mälupiir, mootori väljumiskood, kasutaja Stopp) eesti ja inglise keeles;
///   „Cancelled by user.” ainult siis, kui vajutati Stopp;</item>
/// <item>Seaded → Jõudlus jõuab teenusele: mälupiir, prioriteet, tuumade mask, elumärk, tõendikaust (ja vanade koristus),
///   ümberjoonistuste vahe.</item>
/// </list>
/// Viimistlus enne tarnet (vastuvõtu leiud F1, F3–F6): mälupiiri järel päästetud tulemuse aus märge olekus ja RUN END real,
/// „bad allocation” kui mälu probleem, RUN START lehesuurused mõõtudega, RUN END aeg invariantselt, keep 0 ei kustuta vanu kaustu,
/// inglise keeles „Use the selected order”.
/// 2.7.27 (L9): lehe vaikimisi järjekord on „Suurim esimesena” (ka enne Loaded-i; olekurea lõpp „Eelista suuremat lehte”), kasutaja
/// enda järjekord jääb valikuks ja jõuab mootorini muutmata; 2.7.17 projektifaili „PrimaryFirst” (tolle aja vaikeväärtus) avaneb
/// uue vaikeväärtusega.
/// </summary>
sealed class NestRunWiringSmoke : ISmokeSection
{
    public string Title => "nesting run block, honest end reasons and performance limits (2.7.17 integrator I1–I3)";

    /// <summary>Võltsmootor: jätab päringu meelde, loeb app.log-i hetkel, kui teda kutsutakse, saadab kaks diagnostikarida töölõimelt ja
    /// vastab etteantud tulemusega (soovi korral alles pärast Stoppi).</summary>
    sealed class StubEngine(Func<NestRequest, NestOutcome> answer, bool waitForStop = false, bool writeEvidence = false, bool reportLayout = false) : INestingService, IAnytimeNestingService
    {
        public NestRequest? Request { get; private set; }
        public string LogAtCall { get; private set; } = string.Empty;
        public bool Waiting { get; private set; }

        public Task<IReadOnlyList<NestSheet>> BuildNestAsync(IEnumerable<Part> parts, double sheetWidth, double sheetHeight, double gap, double margin,
            CancellationToken cancellationToken = default, int rotationStepDeg = 90, bool trueShape = true, bool useHoles = false)
            => Task.FromResult<IReadOnlyList<NestSheet>>(Array.Empty<NestSheet>());
        public Task<IReadOnlyList<NestSheet>> BuildNestMultiAsync(IEnumerable<Part> parts, IReadOnlyList<(double Width, double Height, string Name)> sheetOptions,
            double gap, double margin, CancellationToken cancellationToken = default, int rotationStepDeg = 90, bool trueShape = true, bool useHoles = false)
            => Task.FromResult<IReadOnlyList<NestSheet>>(Array.Empty<NestSheet>());

        public async Task<NestOutcome> NestAsync(NestRequest request, IProgress<NestProgress>? progress, CancellationToken stop, CancellationToken cancel)
        {
            Request = request;
            LogAtCall = ReadShared(AppLogger.LogFilePath);
            await Task.Run(() =>
            {
                request.Diagnostics?.Invoke("solver run 1 start: pid=4242 work=C:\\temp\\x job=on");
                request.Diagnostics?.Invoke("solver run 1 heartbeat: elapsed=10.0s alive=True memory=180MB app_memory=300MB free_memory=2100MB");
                if (writeEvidence && request.FailedRunDir != null)
                {
                    Directory.CreateDirectory(Path.Combine(request.FailedRunDir, "run01"));
                    File.WriteAllText(Path.Combine(request.FailedRunDir, "run01", "run.txt"), "stub");
                }
            });
            // Jüri 02.11: vahetulemus (kõik detailid riiulil) enne Stopi ootamist – peatamisnupp muutub „Kasuta parimat (x/y tk)”.
            if (reportLayout)
                progress?.Report(new NestProgress(NestSmokeData.Shelf(request.Parts), request.Parts.Sum(p => p.Quantity), request.Parts.Sum(p => p.Quantity),
                    TimeSpan.FromSeconds(1), "paranemist pole 1 s"));
            if (waitForStop)
            {
                Waiting = true;
                try { await Task.Delay(Timeout.Infinite, stop); }
                catch (OperationCanceledException) { }
                Waiting = false;
            }
            return answer(request);
        }
    }

    static string ReadShared(string path)
    {
        try
        {
            if (!File.Exists(path)) return string.Empty;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException) { return string.Empty; }
    }

    static NestOutcome Empty(NestRequest request, bool stopped, NestEndReason reason, string text, int? exitCode = null, string errorTail = "",
        NestSkipReason skip = NestSkipReason.TimeBudget, string skipMessage = "ajalimiit sai täis enne paigutamist")
        => new(Array.Empty<NestSheet>(), Array.Empty<NestViolation>(), stopped, TimeSpan.FromSeconds(2), "Stub")
        {
            Rules = request.Rules, EndReason = reason, EndReasonText = text, SolverExitCode = exitCode, SolverErrorTail = errorTail,
            Skipped = request.Parts.Select(p => new NestSkippedPart(p, p.Quantity, skip, skipMessage)).ToList()
        };

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        int windowsBefore = Application.Current?.Windows.Count ?? 0;
        var savedRows = SharedState.CalcRows.ToList();
        var savedSheets = SharedState.NestSheets;
        var savedOrigin = SharedState.NestOrigin;
        double? savedThickness = SharedState.SelectedThicknessMm;
        string savedPriority = SharedState.SheetPriorityMode;
        bool savedUseSecond = SharedState.UseSecondarySheet;
        string savedSecondText = SharedState.SecondarySheetSizeText;
        var settings = SharedState.Settings;
        var savedPerf = new AppSettings
        {
            PerfNestMemoryMode = settings.PerfNestMemoryMode, PerfNestMemoryPct = settings.PerfNestMemoryPct, PerfNestMemoryMb = settings.PerfNestMemoryMb,
            PerfNestCpuMode = settings.PerfNestCpuMode, PerfNestCpuCount = settings.PerfNestCpuCount, PerfNestCpuReserve = settings.PerfNestCpuReserve,
            PerfNestPriority = settings.PerfNestPriority, PerfRenderMode = settings.PerfRenderMode, PerfRedrawMinIntervalMs = settings.PerfRedrawMinIntervalMs,
            PerfLogHeartbeatS = settings.PerfLogHeartbeatS, PerfFailedRunsKeep = settings.PerfFailedRunsKeep, Language = settings.Language
        };
        using var log = NestSmokeData.TemporaryLog();
        string logDir = AppLogger.LogDirectory;
        SessionJournal.End("smoke reset");                                    // an earlier section's open session must not hold the marker
        SessionJournal.Begin();                                               // this section's own session marker in the temporary folder
        try
        {
            SharedState.SelectedThicknessMm = 10;
            settings.Language = "et";
            settings.PerfNestMemoryMode = "mb"; settings.PerfNestMemoryMb = 1536;
            settings.PerfNestCpuMode = "count"; settings.PerfNestCpuCount = 2;
            settings.PerfNestPriority = "idle";
            settings.PerfLogHeartbeatS = 7;
            settings.PerfFailedRunsKeep = 3;
            settings.PerfRedrawMinIntervalMs = 1200;

            // ── (a) time limit before the first layout, two sheet sizes ──────────────────────────────────────────
            var timeLimit = new StubEngine(r => Empty(r, true, NestEndReason.TimeLimit, "Ajalimiit sai täis enne esimest paigutust."));
            var a = Build(ctx, timeLimit, sheets: 2, extra: ("2500", "1250"));
            // Jüri 02.11 (töövoog): kiire nesting ilma paigutuseta – mitu sekundit otsiti ja mida teha („Täpsem nesting”), mitte „vali pikem aeg”.
            check(a.Status == "Mootor ei leidnud paigutust ajaga 2 s. Proovi „Täpsem nesting” (Ctrl+F5), vähem lehesuurusi või kontrolli detaili kontuuri."
                  && a.NestLog.Contains("No layout | reason=TimeLimit") && !a.NestLog.Contains("Cancelled by user") && !a.Status.Contains("peatati") && !a.Status.Contains("pikem aeg"),
                $"time limit before the first layout: the status names the search time and the remedy (Precise nesting), never 'stopped', 'choose a longer time' or 'Cancelled by user.' (status „{a.Status}”)");
            check(a.StatusRecalc && a.BadgeRecalc && a.Badge == "Nesting ei ole ajakohane – viimane arvutus ei andnud paigutust.",
                $"no layout: „Arvuta uuesti” / „Täpsem nesting” under the status and on the canvas badge, the badge names the reason („{a.Badge}”)");
            string appLog = ReadShared(AppLogger.LogFilePath);
            int runNo = RunNumber(appLog, a.Before);
            int start = appLog.IndexOf($"RUN START #{runNo} Start: parts=6 copies=60", a.Before, StringComparison.Ordinal);
            int diag1 = appLog.IndexOf($"#{runNo} +", Math.Max(0, start), StringComparison.Ordinal);
            int heartbeat = appLog.IndexOf("solver run 1 heartbeat", Math.Max(0, start), StringComparison.Ordinal);
            int end = appLog.IndexOf($"RUN END #{runNo} (no layout – TimeLimit", Math.Max(0, start), StringComparison.Ordinal);
            check(runNo > 0 && start >= 0 && timeLimit.LogAtCall.Contains($"RUN START #{runNo} Start: parts=6 copies=60") && diag1 > start && heartbeat > diag1 && end > heartbeat
                  && appLog[start..end].Contains("mälupiir 1536 MB") && appLog[start..end].Contains("heartbeat=7 s") && appLog[start..end].Contains("failed_run_dir=nest_failed_"),
                $"run block: app.log has 'RUN START #{runNo}' (with the limits) before the engine was called, the engine's diagnostics as '#{runNo} +t s …' (heartbeat too), then 'RUN END #{runNo} (no layout – TimeLimit …)'");
            // F3: the extra sheet size ("Leht 4") is written with its size, like the others; the nest log lists the same sizes.
            // 2.7.27 (L9): the page's default order is "Suurim esimesena", so the sizes are listed largest first.
            int startEol = start >= 0 ? appLog.IndexOf('\n', start) : -1;
            string startLine = start >= 0 ? appLog[start..(startEol > 0 ? startEol : appLog.Length)] : string.Empty;
            check(startLine.Contains("sheets=[6000×2000 mm, 3000×1500 mm, 2500×1250 mm]") && !startLine.Contains("Leht 4")
                  && a.NestLog.Contains("sheets=6000×2000 mm, 3000×1500 mm, 2500×1250 mm") && !a.NestLog.Contains("Leht 4"),
                $"RUN START lists every sheet by its size, also the extra one (not 'Leht 4'): „{startLine}”");
            // Jüri 02.11: the first nesting is quick by default – the request says so and RUN START names the mode.
            check(timeLimit.Request?.Quick == true && startLine.Contains(" mode=quick ") && a.NestLog.Contains("Start nesting | mode=quick"),
                $"first nesting: quick by default (request Quick, RUN START 'mode=quick'): „{startLine}”");
            // F4: the nest log's RUN END writes the time invariantly like app.log (the Estonian culture gave „1,9 s”).
            check(Regex.IsMatch(a.NestLog, @"RUN END #\d+ \(no layout – TimeLimit, \d+\.\d s\)") && !Regex.IsMatch(a.NestLog, @"RUN END #\d+ \([^)\r\n]*\d,\d s\)")
                  && Regex.IsMatch(appLog, $@"RUN END #{runNo} \(no layout – TimeLimit, \d+\.\d s\)"),
                $"RUN END time is invariant in the nest log and in app.log under et-EE: {Regex.Match(a.NestLog, @"RUN END[^\r\n]*").Value}");
            var request = timeLimit.Request;
            long expectedMask = PerformanceSettings.NestAffinityMask(settings, Environment.ProcessorCount);
            check(request != null && request.SolverMemoryLimitMb is { } mb && Math.Abs(mb - 1536) < 1e-6 && request.SolverPriority == ProcessPriorityClass.Idle
                  && request.SolverAffinityMask == expectedMask && (Environment.ProcessorCount <= 2 || Environment.ProcessorCount > 64 || expectedMask == 0x3)
                  && request.HeartbeatSeconds == 7 && request.Diagnostics != null
                  && request.FailedRunDir != null && Path.GetDirectoryName(request.FailedRunDir) == logDir.TrimEnd('\\') && Path.GetFileName(request.FailedRunDir).StartsWith("nest_failed_", StringComparison.Ordinal),
                $"Seaded → Jõudlus reach the service: memory 1536 MB, priority Idle, mask 0x{request?.SolverAffinityMask:X} (2 logical cores), heartbeat 7 s, evidence folder Logs\\nest_failed_<time> ({request?.FailedRunDir})");
            check((TimeSpan)NestSmokeData.Get(a.Page, "_minRedrawInterval")! == TimeSpan.FromMilliseconds(1200),
                "Seaded → Jõudlus redraw interval 1200 ms is the nesting page's redraw throttle");

            // ── (b) the same in English with one sheet size: no 'fewer sheet sizes' advice ───────────────────────────
            settings.Language = "en";
            var b = Build(ctx, new StubEngine(r => Empty(r, true, NestEndReason.TimeLimit, "Ajalimiit sai täis enne esimest paigutust.")), sheets: 1);
            check(b.Status == "The engine found no layout in 2 s. Try “Precise nesting” (Ctrl+F5) or check the part outline.",
                $"time limit in English, one sheet size: „{b.Status}”");
            settings.Language = "et";

            // ── (c) memory limit: the service's sentence + where the limit comes from + the evidence folder; the per-part reason is not repeated ──
            const string memoryText = "Nesting-mootor peatati mälupiirangu tõttu (kasutas 1600 MB, lubatud 1536 MB).";
            var memory = new StubEngine(r => Empty(r, false, NestEndReason.MemoryLimit, memoryText, skip: NestSkipReason.EngineError,
                skipMessage: "nesting-mootor peatati mälupiirangu tõttu"), writeEvidence: true);
            var c = Build(ctx, memory, sheets: 2);
            check(c.Status.StartsWith(memoryText + " Mälupiir 1,5 GB tuleb seadest Seaded → Jõudlus → Nesting-mootori mälu (kindel maht 1536 MB).", StringComparison.Ordinal)
                  && !c.Status.Contains("nesting-mootor peatati mälupiirangu tõttu") && c.Status.Contains("Tõendid: Logid\\nest_failed_")
                  && !c.Status.Contains("Osaline paigutus") && !c.NestLog.Contains("Cancelled by user"),
                $"memory limit: the service's sentence, the setting it comes from and the evidence folder; the reason is not repeated per part (status „{c.Status}”)");
            settings.Language = "en";
            var cEn = Build(ctx, new StubEngine(r => Empty(r, false, NestEndReason.MemoryLimit, memoryText, skip: NestSkipReason.EngineError,
                skipMessage: "nesting-mootor peatati mälupiirangu tõttu")), sheets: 1);
            check(cEn.Status.StartsWith("The nesting engine was stopped by the memory limit before a layout was ready. The memory limit 1.5 GB comes from Settings → Performance → Nesting engine memory (fixed amount 1536 MB).", StringComparison.Ordinal),
                $"memory limit in English: „{cEn.Status}”");
            settings.Language = "et";

            // ── (d) the engine ended with a crash code ──────────────────────────────────────────────────────────────
            const string exitText = "Nesting-mootor lõpetas veaga (kood -1073741571 = 0xC00000FD): stack overflow";
            Func<NestRequest, NestOutcome> crashed = r => Empty(r, false, NestEndReason.EngineExit, exitText, -1073741571, "stack overflow\nat solver", NestSkipReason.EngineError,
                "nesting-mootor lõpetas veaga (-1073741571 = 0xC00000FD): stack overflow");
            var d = Build(ctx, new StubEngine(crashed), sheets: 1);
            string dLog = ReadShared(AppLogger.LogFilePath);
            int dRun = RunNumber(dLog, d.Before);
            check(d.Status == exitText + ". Üksikasjad on logis (Logid)." && d.NestLog.Contains("exit code -1073741571 = 0xC00000FD") && d.NestLog.Contains("Engine stderr (last lines): stack overflow at solver")
                  && dLog.IndexOf($"RUN END #{dRun} (no layout – EngineExit, exit code -1073741571 = 0xC00000FD", d.Before, StringComparison.Ordinal) > 0,
                $"engine exit: the status names the exit code once and points to the log; the run block ends with the code (status „{d.Status}”)");
            settings.Language = "en";
            var dEn = Build(ctx, new StubEngine(crashed), sheets: 1);
            check(dEn.Status == "The nesting engine ended with an error (exit code -1073741571 = 0xC00000FD): stack overflow. Details are in the log (Logs).",
                $"engine exit in English: „{dEn.Status}”");
            settings.Language = "et";

            // ── (e) the user presses Stop: only now 'stopped' and 'Cancelled by user.'; meanwhile the session marker shows the open run ──
            var stopEngine = new StubEngine(r => Empty(r, true, NestEndReason.UserStop, "Arvutus peatati enne esimest paigutust."), waitForStop: true);
            var e = Build(ctx, stopEngine, sheets: 1, whileRunning: page =>
            {
                NestSmokeData.PumpUntil(() => stopEngine.Waiting, 20);
                string? marker = typeof(SessionJournal).GetField("_markerPath", NestSmokeData.Private)?.GetValue(null) as string;
                string markerText = marker != null ? ReadShared(marker) : string.Empty;
                var lines = markerText.Split('\n');
                string? lastRun = lines.LastOrDefault(l => l.StartsWith("run=", StringComparison.Ordinal));
                bool open = lastRun != null && !lines.Any(l => l.StartsWith("runend=" + lastRun[4..].Split('|')[0], StringComparison.Ordinal));
                check(stopEngine.Waiting && marker != null && Path.GetDirectoryName(marker) == logDir.TrimEnd('\\') && open,
                    $"while the engine runs the session marker has 'run=' without 'runend=' – a crash now is reported at the next start (RUN START without RUN END): „{lastRun}”");
                NestSmokeData.Invoke(page, "BtnStopNest_Click", null, null);
            });
            check(e.Status == "Arvutus peatati (Stopp) enne esimest paigutust." && e.NestLog.Contains("Stop requested by user") && e.NestLog.Contains("Cancelled by user.")
                  && e.NestLog.Contains("No layout | reason=UserStop"),
                $"Stop pressed before the first layout: 'stopped (Stop)' and 'Cancelled by user.' (status „{e.Status}”)");
            string? markerAfter = typeof(SessionJournal).GetField("_markerPath", NestSmokeData.Private)?.GetValue(null) as string;
            string markerAfterText = markerAfter != null ? ReadShared(markerAfter) : string.Empty;
            check(markerAfterText.Split('\n').Count(l => l.StartsWith("run=", StringComparison.Ordinal)) == markerAfterText.Split('\n').Count(l => l.StartsWith("runend=", StringComparison.Ordinal))
                  && markerAfterText.Contains("runend="),
                "after the run every 'run=' in the session marker has its 'runend=' (no false report at the next start)");

            // ── (e2) Jüri 02.11: Esc (kiirklahv Stop) peatab nagu nupp; enne esimest paigutust on nupp „Katkesta” ──
            var escEngine = new StubEngine(r => Empty(r, true, NestEndReason.UserStop, "Arvutus peatati enne esimest paigutust."), waitForStop: true);
            string stopTextBefore = "";
            var esc = Build(ctx, escEngine, sheets: 1, whileRunning: page =>
            {
                NestSmokeData.PumpUntil(() => escEngine.Waiting, 20);
                stopTextBefore = ((TextBlock)page.FindName("TxtStopNest")).Text;
                NestSmokeData.Invoke(page, "ExecuteNestShortcut", NestShortcut.Stop);
            });
            check(stopTextBefore == "Katkesta" && esc.Status == "Arvutus peatati (Stopp) enne esimest paigutust." && esc.NestLog.Contains("Stop requested by user")
                  && esc.NestLog.Contains("No layout | reason=UserStop") && esc.Kind == StatusKind.Warn,
                $"Esc stops like the button; before the first layout the button reads „Katkesta” („{stopTextBefore}”, status „{esc.Status}”)");

            // ── (e3) Jüri 02.11: vahetulemuse järel „Kasuta parimat (60/60 tk)” ja ootekaardil teenuse etapp ──
            var bestEngine = new StubEngine(r => new NestOutcome(NestSmokeData.Shelf(r.Parts), Array.Empty<NestViolation>(), true, TimeSpan.FromSeconds(3), "Stub")
                { Rules = r.Rules, EndReason = NestEndReason.UserStop }, waitForStop: true, reportLayout: true);
            string stopTextAfter = "", busySub = "";
            var best = Build(ctx, bestEngine, sheets: 1, whileRunning: page =>
            {
                var stopText = (TextBlock)page.FindName("TxtStopNest");
                NestSmokeData.PumpUntil(() => bestEngine.Waiting && stopText.Text.StartsWith("Kasuta parimat", StringComparison.Ordinal), 20);
                stopTextAfter = stopText.Text;
                busySub = ((TextBlock)page.FindName("TxtBusySub")).Text;
                NestSmokeData.Invoke(page, "BtnStopNest_Click", null, null);
            });
            check(stopTextAfter == "Kasuta parimat (60/60 tk)" && busySub == "Paranemist pole 1 s" && best.Status.StartsWith("Peatatud – ", StringComparison.Ordinal),
                $"after the first layout the button reads „{stopTextAfter}” and the busy card shows the service stage „{busySub}” (status „{best.Status}”)");

            // ── (e4) Jüri 02.11: sisendi muudatus arvutuse ajal – automaatne uus arvutus ei ole Stopp: Info olek, logis „restart (input changed)”,
            //        parem paan ei vaheta vahekaarti ──
            var restartEngine = new StubEngine(r => Empty(r, true, NestEndReason.UserStop, "Arvutus peatati enne esimest paigutust."), waitForStop: true);
            object? tabDuring = null, tabAfter = null;
            var restart = Build(ctx, restartEngine, sheets: 1, whileRunning: page =>
            {
                NestSmokeData.PumpUntil(() => restartEngine.Waiting, 20);
                var tabs = (TabControl)page.FindName("RightTabs");
                tabs.SelectedItem = page.FindName("TabRules");
                tabDuring = tabs.SelectedItem;
                NestSmokeData.Invoke(page, "RestartForInputChange");
                NestSmokeData.PumpUntil(() => !(bool)NestSmokeData.Get(page, "_isBusy")!, 20);
                tabAfter = tabs.SelectedItem;
            });
            check(restart.Status == "Muudatus – arvutan uuesti…" && restart.Kind == StatusKind.Info
                  && restart.NestLog.Contains("Restart requested (input changed)") && restart.NestLog.Contains("End reason: InputChanged (restart (input changed))")
                  && restart.NestLog.Contains("No layout | reason=InputChanged") && !restart.NestLog.Contains("Cancelled by user") && !restart.NestLog.Contains("Stop pressed")
                  && !restart.Status.Contains("Stopp") && tabDuring != null && ReferenceEquals(tabAfter, tabDuring) && !restart.StatusRecalc,
                $"input changed during a run: status „{restart.Status}” ({restart.Kind}), the log says restart (input changed), not Stop; the right pane stays on Reeglid");
            string restartLog = ReadShared(AppLogger.LogFilePath);
            int restartRun = RunNumber(restartLog, restart.Before);
            check(restartLog.IndexOf($"RUN END #{restartRun} (restart (input changed)", restart.Before, StringComparison.Ordinal) > 0,
                "RUN END names the restart (telemetry outcome 'restart')");

            // ── (f) the time ran out after a complete layout, Stop not pressed: 'time limit reached', not 'stopped' ──
            var f = Build(ctx, new StubEngine(r => new NestOutcome(NestSmokeData.Shelf(r.Parts), Array.Empty<NestViolation>(), true, TimeSpan.FromSeconds(3), "Stub") { Rules = r.Rules }), sheets: 1);
            check(f.Status.StartsWith("Aeg täis – näitan parimat kontrollitud varianti: ", StringComparison.Ordinal) && f.Status.Contains("60/60 detaili") && !f.Status.Contains("Peatatud")
                  && f.NestLog.Contains("Stopped | reason=TimeLimit") && !f.NestLog.Contains("Cancelled by user"),
                $"time limit after a complete layout: 'Aeg täis', not 'Peatatud' (status „{f.Status}”)");

            // ── (g) evidence folders: only the newest perf_failed_runs_keep stay ──
            foreach (int i in Enumerable.Range(0, 6))
                Directory.CreateDirectory(Path.Combine(logDir, $"nest_failed_20200101_00000{i}"));
            var g = Build(ctx, new StubEngine(r => Empty(r, false, NestEndReason.MemoryLimit, memoryText, skip: NestSkipReason.EngineError,
                skipMessage: "nesting-mootor peatati mälupiirangu tõttu"), writeEvidence: true), sheets: 1);
            string[] Folders() => Directory.GetDirectories(logDir, "nest_failed_*").Select(Path.GetFileName).OrderByDescending(n => n, StringComparer.Ordinal).ToArray()!;
            NestSmokeData.PumpUntil(() => Folders().Length <= 3, 10);
            var kept = Folders();
            check(kept.Length == 3 && kept[0].StartsWith("nest_failed_20", StringComparison.Ordinal) && !kept[0].StartsWith("nest_failed_2020", StringComparison.Ordinal)
                  && kept.Contains("nest_failed_20200101_000005") && !kept.Contains("nest_failed_20200101_000000"),
                $"evidence folders: the newest 3 (perf_failed_runs_keep) are kept, older ones removed ({string.Join(", ", kept)})");

            // ── (i) F1: the main search failed (memory limit) and one set repeated gave a complete layout: still "Valmis", but honest ──
            Func<NestRequest, NestOutcome> rescuedLayout = r => new NestOutcome(NestSmokeData.Shelf(r.Parts), Array.Empty<NestViolation>(), false, TimeSpan.FromSeconds(3), "Stub")
                { Rules = r.Rules, RescuedFrom = NestEndReason.MemoryLimit };
            var rescued = Build(ctx, new StubEngine(rescuedLayout, writeEvidence: true), sheets: 2);
            const string rescueNoteEt = "mälu sai otsa – kasutati lihtsamat varupaigutust, tulemus võib olla halvem";
            string appLogRescued = ReadShared(AppLogger.LogFilePath);
            int rescueRun = RunNumber(appLogRescued, rescued.Before);
            var rescueEnd = Regex.Match(appLogRescued[Math.Min(rescued.Before, appLogRescued.Length)..], $@"RUN END #{rescueRun} \((done – [^\r\n]*)\)");
            check(rescued.Status.StartsWith("Valmis – ", StringComparison.Ordinal) && rescued.Status.Contains(" · Eelista suuremat lehte · " + rescueNoteEt + " · Tõendid: Logid\\nest_failed_", StringComparison.Ordinal)
                  && rescued.Kind == StatusKind.Warn,
                $"rescued after the memory limit: 'Valmis' says honestly that a simpler fallback layout was used and the result may be worse (amber), and the evidence note has a separator (status „{rescued.Status}”)");
            check(rescueEnd.Success && rescueEnd.Groups[1].Value.Contains("rescued after MemoryLimit") && rescueEnd.Groups[1].Value.Contains("result may be worse")
                  && Regex.IsMatch(rescueEnd.Value, @", \d+\.\d s\)$") && rescued.NestLog.Contains("Rescued: "),
                $"rescued after the memory limit: RUN END and the nest log say so („{rescueEnd.Value}”)");
            var plain = Build(ctx, new StubEngine(r => new NestOutcome(NestSmokeData.Shelf(r.Parts), Array.Empty<NestViolation>(), false, TimeSpan.FromSeconds(3), "Stub") { Rules = r.Rules }), sheets: 2);
            check(plain.Status.StartsWith("Valmis – ", StringComparison.Ordinal) && plain.Status.EndsWith(" · 2 lehesuurust · Eelista suuremat lehte", StringComparison.Ordinal)
                  && !plain.Status.Contains("mälupiir") && !plain.Status.Contains("komplekti") && plain.Kind == StatusKind.Ok,
                $"a complete layout that was not rescued: the status is as before, green, without a note (status „{plain.Status}”)");
            settings.Language = "en";
            var rescuedEn = Build(ctx, new StubEngine(rescuedLayout, writeEvidence: true), sheets: 2);
            var plainEn = Build(ctx, new StubEngine(r => new NestOutcome(NestSmokeData.Shelf(r.Parts), Array.Empty<NestViolation>(), false, TimeSpan.FromSeconds(3), "Stub") { Rules = r.Rules }), sheets: 2);
            check(rescuedEn.Status.StartsWith("Done – ", StringComparison.Ordinal)
                  && rescuedEn.Status.Contains(" · Prefer the larger sheet · ran out of memory – a simpler fallback layout was used, the result may be worse · Evidence: Logs\\nest_failed_", StringComparison.Ordinal)
                  && plainEn.Status.EndsWith(" · 2 sheet sizes · Prefer the larger sheet", StringComparison.Ordinal) && !plainEn.Status.Contains("Kasuta"),
                $"in English the status is fully English: the order label is translated and the rescue note too (rescued „{rescuedEn.Status}”; plain „{plainEn.Status}”)");
            settings.Language = "et";

            // ── (k) 2.7.27 L9: "Suurim esimesena" is the page's default also before Loaded and goes to the service as the default
            //        order (KeepSheetOrder = false); the user's own order is kept and reaches the engine as it is; 2.7.17 project files ──
            var fresh = new NestPage(new StubEngine(r => Empty(r, true, NestEndReason.TimeLimit, "Ajalimiit sai täis enne esimest paigutust.")));
            string? freshTag = (((ComboBox)fresh.FindName("CbSheetPriority")).SelectedItem as ComboBoxItem)?.Tag as string;
            Func<NestRequest, NestOutcome> complete = r => new NestOutcome(NestSmokeData.Shelf(r.Parts), Array.Empty<NestViolation>(), false, TimeSpan.FromSeconds(3), "Stub") { Rules = r.Rules };
            var defaultEngine = new StubEngine(complete);
            var byDefault = Build(ctx, defaultEngine, sheets: 2);
            check(freshTag == "LargestFirst" && defaultEngine.Request is { KeepSheetOrder: false }
                  && byDefault.Status.EndsWith(" · 2 lehesuurust · Eelista suuremat lehte", StringComparison.Ordinal),
                $"L9 default: a new nesting page selects 'Suurim esimesena' (also before Loaded: {freshTag}), the service gets the default order (KeepSheetOrder false), status „{byDefault.Status}”");
            var userEngine = new StubEngine(complete);
            var byUser = Build(ctx, userEngine, sheets: 2, priority: "PrimaryFirst");
            settings.Language = "en";
            var byUserEn = Build(ctx, new StubEngine(complete), sheets: 2, priority: "PrimaryFirst");
            settings.Language = "et";
            check(userEngine.Request is { KeepSheetOrder: true } && byUser.Status.EndsWith(" · 2 lehesuurust · Kasuta valitud järjekorda", StringComparison.Ordinal)
                  && byUserEn.Status.EndsWith(" · 2 sheet sizes · Use the selected order", StringComparison.Ordinal),
                $"L9: the user's own order 'Peamine esimesena' stays a choice and reaches the engine as it is (KeepSheetOrder true; „{byUser.Status}”; English „{byUserEn.Status}”)");
            var applyPriority = typeof(NestPage).GetMethod("ApplyProjectSheetPriority", NestSmokeData.Private)!;
            string OpenProject(string json, out FinestSteelCalculator.App.Wpf.Models.ProjectFile data)
            {
                data = System.Text.Json.JsonSerializer.Deserialize<FinestSteelCalculator.App.Wpf.Models.ProjectFile>(json)!;
                return (string)applyPriority.Invoke(null, new object[] { data, json })!;
            }
            string old2717 = OpenProject("{\"SheetPriorityMode\":\"PrimaryFirst\",\"Nesting\":{\"SheetPriorityMode\":\"PrimaryFirst\",\"Sheets\":[]},\"Rows\":[]}", out var oldData);
            string oldSmallest = OpenProject("{\"SheetPriorityMode\":\"SmallestFirst\",\"Nesting\":{\"SheetPriorityMode\":\"SmallestFirst\"},\"Rows\":[]}", out var oldSmallData);
            string newPrimary = OpenProject("{\"SelectedMaterialFilm\":false,\"SheetPriorityMode\":\"PrimaryFirst\",\"Nesting\":{\"SheetPriorityMode\":\"PrimaryFirst\"},\"Rows\":[]}", out var newData);
            string missing = OpenProject("{\"Rows\":[]}", out _);
            string unknown = OpenProject("{\"SelectedMaterialFilm\":true,\"SheetPriorityMode\":\"Whatever\",\"Rows\":[]}", out _);
            check(old2717 == "LargestFirst" && oldData.Nesting?.SheetPriorityMode == "LargestFirst"
                  && oldSmallest == "SmallestFirst" && oldSmallData.Nesting?.SheetPriorityMode == "SmallestFirst"
                  && newPrimary == "PrimaryFirst" && newData.Nesting?.SheetPriorityMode == "PrimaryFirst"
                  && missing == "LargestFirst" && unknown == "LargestFirst",
                $"L9 project files: a 2.7.17 file's 'PrimaryFirst' (its default, never changed) opens as 'LargestFirst' ({old2717}, nesting {oldData.Nesting?.SheetPriorityMode}); its 'SmallestFirst' stays ({oldSmallest}); a 2.7.18+ file keeps 'PrimaryFirst' ({newPrimary}); missing or unknown = default ({missing}, {unknown})");

            // ── (j) F6: the engine's own "bad allocation" (exit code 1) is a memory problem: memory advice, the raw engine text stays in the log ──
            const string ranOutText = "Nesting-mootoril sai mälu otsa (kasutas 700 MB, piir 1536 MB).";
            Func<NestRequest, NestOutcome> ranOut = r => Empty(r, false, NestEndReason.MemoryLimit, ranOutText, 1, "Error: bad allocation", NestSkipReason.EngineError,
                "nesting-mootoril sai mälu otsa");
            var j = Build(ctx, new StubEngine(ranOut), sheets: 1);
            string jLog = ReadShared(AppLogger.LogFilePath);
            int jRun = RunNumber(jLog, j.Before);
            check(j.Status.StartsWith(ranOutText + " Mälupiir 1,5 GB tuleb seadest Seaded → Jõudlus → Nesting-mootori mälu (kindel maht 1536 MB).", StringComparison.Ordinal)
                  && !j.Status.Contains("bad allocation") && !j.Status.Contains("kood 1") && j.NestLog.Contains("Engine stderr (last lines): Error: bad allocation")
                  && j.NestLog.Contains("exit code 1") && jLog.IndexOf($"RUN END #{jRun} (no layout – MemoryLimit, exit code 1", j.Before, StringComparison.Ordinal) > 0,
                $"'bad allocation': the status gives the memory advice (no raw engine text), the log keeps the raw text and exit code (status „{j.Status}”)");
            settings.Language = "en";
            var jEn = Build(ctx, new StubEngine(ranOut), sheets: 1);
            check(jEn.Status.StartsWith("The nesting engine ran out of memory before a layout was ready. The memory limit 1.5 GB comes from Settings → Performance → Nesting engine memory (fixed amount 1536 MB).", StringComparison.Ordinal)
                  && !jEn.Status.Contains("bad allocation"),
                $"'bad allocation' in English: memory advice, no raw engine text: „{jEn.Status}”");
            settings.Language = "et";

            // ── (h) keep 0 = no new evidence folder and never a deletion of the existing ones; heartbeat 0 = off;
            //        automatic memory limit = the formula on this PC's memory ──
            string[] Existing() => Directory.GetDirectories(logDir, "nest_failed_*").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;
            var beforeKeep0 = Existing();
            string tempEvidence = Path.Combine(Path.GetTempPath(), $"nest-evidence-{Guid.NewGuid():N}");
            foreach (int i in Enumerable.Range(0, 4)) Directory.CreateDirectory(Path.Combine(tempEvidence, $"nest_failed_20200101_00000{i}"));
            var prunedZero = NestRunReport.PruneFailedRuns(tempEvidence, 0);
            var prunedNegative = NestRunReport.PruneFailedRuns(tempEvidence, -3);
            int afterZero = Directory.GetDirectories(tempEvidence).Length;
            var prunedTwo = NestRunReport.PruneFailedRuns(tempEvidence, 2);
            var leftTwo = Directory.GetDirectories(tempEvidence).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            try { Directory.Delete(tempEvidence, true); } catch (IOException) { }
            check(prunedZero.Count == 0 && prunedNegative.Count == 0 && afterZero == 4 && prunedTwo.Count == 2 && leftTwo.SequenceEqual(new[] { "nest_failed_20200101_000002", "nest_failed_20200101_000003" }),
                "PruneFailedRuns: keep 0 (or less) deletes nothing, keep 2 still keeps the two newest and deletes the rest");
            settings.PerfFailedRunsKeep = 0; settings.PerfLogHeartbeatS = 0; settings.PerfNestMemoryMode = "auto"; settings.PerfNestPriority = "below_normal";
            var off = new StubEngine(r => Empty(r, true, NestEndReason.TimeLimit, "Ajalimiit sai täis enne esimest paigutust."));
            int logLengthBeforeKeep0 = ReadShared(AppLogger.LogFilePath).Length;
            Build(ctx, off, sheets: 1);
            NestSmokeData.PumpUntil(() => false, 0.6);                              // the background clean-up of earlier runs would have run by now
            string keep0Log = ReadShared(AppLogger.LogFilePath);
            keep0Log = keep0Log[Math.Min(logLengthBeforeKeep0, keep0Log.Length)..];
            check(beforeKeep0.Length >= 3 && Existing().SequenceEqual(beforeKeep0) && !keep0Log.Contains("Removed ", StringComparison.Ordinal),
                $"keep 0: no new evidence folder and the {beforeKeep0.Length} existing ones are not deleted ({string.Join(", ", Existing())})");
            var (physical, free, inJob) = PerformanceApplier.NestMemory();
            double autoMb = off.Request?.SolverMemoryLimitMb ?? -1;
            double floorMb = PerformanceSettings.AutoMemoryFloorBytes(physical) / (double)PerformanceSettings.BytesPerMb;
            check(off.Request is { FailedRunDir: null, HeartbeatSeconds: 0, SolverPriority: ProcessPriorityClass.BelowNormal } && autoMb >= floorMb - 1e-6
                  && autoMb <= Math.Max(floorMb, physical / 2.0 / PerformanceSettings.BytesPerMb) + 1e-6,
                $"keep 0 → no evidence folder, heartbeat 0 → off, automatic memory limit {autoMb:0} MB within [{floorMb:0} MB floor, half of {physical / PerformanceSettings.BytesPerMb} MB]{(inJob ? " (job object)" : "")}, free {free / PerformanceSettings.BytesPerMb} MB");

            check((Application.Current?.Windows.Count ?? 0) == windowsBefore, "nesting run wiring: no window or dialog was opened");
        }
        finally
        {
            SessionJournal.End("smoke section end");
            settings.PerfNestMemoryMode = savedPerf.PerfNestMemoryMode; settings.PerfNestMemoryPct = savedPerf.PerfNestMemoryPct; settings.PerfNestMemoryMb = savedPerf.PerfNestMemoryMb;
            settings.PerfNestCpuMode = savedPerf.PerfNestCpuMode; settings.PerfNestCpuCount = savedPerf.PerfNestCpuCount; settings.PerfNestCpuReserve = savedPerf.PerfNestCpuReserve;
            settings.PerfNestPriority = savedPerf.PerfNestPriority; settings.PerfRenderMode = savedPerf.PerfRenderMode; settings.PerfRedrawMinIntervalMs = savedPerf.PerfRedrawMinIntervalMs;
            settings.PerfLogHeartbeatS = savedPerf.PerfLogHeartbeatS; settings.PerfFailedRunsKeep = savedPerf.PerfFailedRunsKeep; settings.Language = savedPerf.Language;
            SharedState.CalcRows.Clear();
            foreach (var r in savedRows) SharedState.CalcRows.Add(r);
            SharedState.NestSheets = savedSheets;
            SharedState.NestOrigin = savedOrigin;
            SharedState.SelectedThicknessMm = savedThickness;
            SharedState.SheetPriorityMode = savedPriority;
            SharedState.UseSecondarySheet = savedUseSecond;
            SharedState.SecondarySheetSizeText = savedSecondText;
        }
    }

    /// <param name="StatusRecalc">Jüri 02.11: „Arvuta uuesti” olekupaneelis nähtav; <paramref name="BadgeRecalc"/> – lõuendi märgil; <paramref name="Badge"/> – märgi tekst.</param>
    sealed record Result(NestPage Page, string Status, string NestLog, int Before, StatusKind? Kind = null, bool StatusRecalc = false, bool BadgeRecalc = false, string Badge = "");

    /// <summary>The run number of the first 'RUN START #n' after <paramref name="from"/> in app.log.</summary>
    static int RunNumber(string appLog, int from)
    {
        int at = appLog.IndexOf("RUN START #", Math.Min(Math.Max(0, from), appLog.Length), StringComparison.Ordinal);
        if (at < 0) return 0;
        int i = at + "RUN START #".Length, j = i;
        while (j < appLog.Length && char.IsDigit(appLog[j])) j++;
        return int.TryParse(appLog[i..j], out int n) ? n : 0;
    }

    /// <summary>Runs the real BtnBuildNest_Click with the stub engine (6 synthetic part types × 10) and returns the status line and the nest log.</summary>
    static Result Build(SmokeContext ctx, StubEngine engine, int sheets, Action<NestPage>? whileRunning = null, (string Width, string Height)? extra = null,
        string? priority = null)
    {
        int before = ReadShared(AppLogger.LogFilePath).Length;
        NestSmokeData.FillRows(Enumerable.Range(0, 6).Select(i => NestSmokeData.Row($"W-{i:00}", i, 10)));
        var nest = new NestPage(engine);
        ctx.Exercise(nest);
        string nestLog = Path.Combine(AppLogger.LogDirectory, $"nest-wiring-{Guid.NewGuid():N}.log");
        NestSmokeData.Set(nest, "_activeNestLogFile", nestLog);
        ((TextBox)nest.FindName("TxtSheetW")).Text = "3000";
        ((TextBox)nest.FindName("TxtSheetH")).Text = "1500";
        ((CheckBox)nest.FindName("ChkUseSecondSheet")).IsChecked = sheets > 1;
        ((TextBox)nest.FindName("TxtSheetW2")).Text = "6000";
        ((TextBox)nest.FindName("TxtSheetH2")).Text = "2000";
        ((CheckBox)nest.FindName("ChkUseThirdSheet")).IsChecked = false;
        if (extra is { } more)
            ((IList)NestSmokeData.Get(nest, "_extraSheets")!).Add(new NestPage.ExtraSheetInput { Label = "Leht 4", WidthText = more.Width, HeightText = more.Height });
        if (priority != null)
        {
            var combo = (ComboBox)nest.FindName("CbSheetPriority");
            combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().First(i => (string?)i.Tag == priority);
        }
        NestSmokeData.Invoke(nest, "BtnBuildNest_Click", null, null);
        whileRunning?.Invoke(nest);
        NestSmokeData.PumpUntil(() => !(bool)NestSmokeData.Get(nest, "_isBusy")!, 60);
        NestSmokeData.PumpUntil(() => false, 0.1);
        var statusBlock = (TextBlock)nest.FindName("TxtStatus");
        string status = statusBlock.Text;
        bool statusRecalc = ((FrameworkElement)nest.FindName("StatusRecalcActions")).Visibility == Visibility.Visible;
        bool badgeRecalc = ((FrameworkElement)nest.FindName("AutoNestBadgeActions")).Visibility == Visibility.Visible;
        string badge = ((TextBlock)nest.FindName("TxtAutoNestState")).Text;
        SharedState.CalcRows.Clear();
        return new Result(nest, status, ReadShared(nestLog), before, (StatusKind?)NestSmokeData.Get(nest, "_statusKind"),   // 27.10 disain: tähendus, mitte värv
            statusRecalc, badgeRecalc, badge);
    }
}
