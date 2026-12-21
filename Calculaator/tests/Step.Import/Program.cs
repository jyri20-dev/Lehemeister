using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

// STEP-import lehtmaterjalile (tulemas 2.7.27): teenuse protokoll, ajapiirid, krahhi- ja tardumiskäitlus, tühistamine, tööaja keskkond, käivitusvead,
// töötaja kaardistus Part-iks (lamedad, 2D pind, peegelpaar, koost, painutatud), tekstid eesti ja inglise keeles, Setup-Import.cmd
// kasutus ja vead. Töötaja on võltstöötaja (StubWorker.cs, see exe ise): Pythonit ega OpenCascade'i ei vaja, aknaid ei avata.
// Kui impordikeskkond koos STEP-komponendiga on olemas (CALCULAATOR_STEP_PYTHON või %LOCALAPPDATA%\Calculaator\import-runtime), jooksevad
// lõpus ka päris töötaja (kuldfailide värskus) ja Pythoni unittest; muidu teatatakse "SKIP" ja komplekt on endiselt roheline.
// dotnet run -c Release --project tests\Step.Import

if (args.Length > 0 && args[0] == StepStubWorker.Flag) return StepStubWorker.Run(args);

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");        // komakohaga kultuur: teksti ja arvud peavad olema invariantsed
int passed = 0, failed = 0;
void Check(bool condition, string name) { Console.WriteLine((condition ? "PASS: " : "FAIL: ") + name); if (condition) passed++; else failed++; }

string root = Path.Combine(Path.GetTempPath(), "step-import-tests-" + Guid.NewGuid().ToString("N"));
string inputs = Path.Combine(root, "sisend (x86) & õ");                    // tühik, sulud, & ja täpitäht kaustanimes
Directory.CreateDirectory(inputs);
string goldenDir = Path.Combine(AppContext.BaseDirectory, "Golden");
bool verbose = Environment.GetEnvironmentVariable("STEP_TEST_VERBOSE") == "1";            // teenuse logi konsooli (tõrkeotsing)
var started = Stopwatch.StartNew();
try { await RunAll(); }
finally
{
    try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
}
Console.WriteLine($"Step.Import: {passed} checks passed, {failed} failed ({started.Elapsed.TotalSeconds:0.0} s).");
return failed == 0 ? 0 : 1;

string Golden(string name) => File.ReadAllText(Path.Combine(goldenDir, name + ".json"), Encoding.UTF8);

string Fake(string name, string content)
{
    string path = Path.Combine(inputs, name);
    File.WriteAllText(path, content, new UTF8Encoding(false));
    return path;
}

StepImportSettings Settings(Action<string>? log = null, string? workspace = null, bool keep = false, double fileSeconds = 30, double startupSeconds = 60)
    => new()
    {
        PollInterval = TimeSpan.FromMilliseconds(40), FileBaseTimeout = TimeSpan.FromSeconds(fileSeconds), SecondsPerMegabyte = 0,
        StartupTimeout = TimeSpan.FromSeconds(startupSeconds), WorkspaceRoot = workspace, KeepWorkspace = keep,
        Log = verbose ? (line => { log?.Invoke(line); Console.WriteLine("  [log] " + line); }) : log,
    };

StepImportService Stub(StepImportSettings? settings = null, params string[] scenario) => new(StepStubWorker.Command(scenario), settings ?? Settings());

bool Gone(int pid)
{
    try { return Process.GetProcessById(pid).HasExited; }
    catch (ArgumentException) { return true; }
}

int PidOf(string workspace, string run) => int.Parse(File.ReadAllText(Path.Combine(workspace, run, "stub.pid")));

async Task RunAll()
{
    // ── 1. Protokoll: päris töötaja kuldvastused, järjekord, edenemine, mootor ──
    string p1 = Fake("p1_plate_holes.step", Golden("p1_plate_holes")), a1 = Fake("a1_nested_assembly.step", Golden("a1_nested_assembly")),
        b1 = Fake("b1_bent_L.step", Golden("b1_bent_L")), p3 = Fake("p3_countersink.step", Golden("p3_countersink")),
        f1 = Fake("f1_face_2d.step", Golden("f1_face_2d")), a2 = Fake("a2_mirror_pair.step", Golden("a2_mirror_pair")),
        n4 = Fake("n4_round_tube.step", Golden("n4_round_tube")), n5 = Fake("n5_rhs.step", Golden("n5_rhs"));
    var reports = new List<StepImportProgress>();
    var batch = await Stub().AnalyzeAsync(new[] { p1, a1, b1, p3, f1, a2, n4, n5 }, new SyncProgress<StepImportProgress>(reports.Add));
    Check(batch.Files.Count == 8 && batch.Files.All(f => f.IsOk) && batch.Restarts == 0, "teenus: 8 faili, kõik korras, taaskäivitusi ei olnud");
    Check(batch.Files.Select(f => f.Path).SequenceEqual(new[] { p1, a1, b1, p3, f1, a2, n4, n5 }) && batch.Files.Select(f => f.Id).SequenceEqual(Enumerable.Range(0, 8).Select(i => "f" + i)),
        "teenus: tulemused sisendi järjekorras (id f0…f7)");
    Check(batch.Engine?.Name == "stub" && batch.Engine.Ocp == "0", "teenus: mootori andmed response.json-ist (logi ja Programmi info jaoks)");
    Check(reports.Count >= 2 && reports[^1].Done == 8 && reports[^1].Total == 8 && reports.Zip(reports.Skip(1)).All(x => x.Second.Done >= x.First.Done),
        $"teenus: edenemine {reports.Count} teadet, lõpus 8 / 8, Done ei kahane");
    var p1Part = batch.Files[0].Result!.Parts.Single();
    Check(p1Part.IsFlat && p1Part.ThicknessMm == 10 && p1Part.Instances == 1 && p1Part.Contours.Count == 3 && p1Part.Stats!.HoleCount == 2 && p1Part.Stats.PierceCount == 3
          && Math.Abs(p1Part.Stats.CutLengthMm - 677.08) < 0.01 && Math.Abs(p1Part.Stats.AreaNetMm2 - 19554.447) < 0.01 && p1Part.Segments is not null,
        "protokoll: lame plaat 200×100×10 kahe august: paksus, kontuurid, lõikepikkus, netopindala, täpsed jooned");
    Check(p1Part.Contours[0].Outer && p1Part.Contours[0].Parent == -1 && p1Part.Contours.Skip(1).All(c => !c.Outer && c.Parent == 0) && p1Part.Contours.All(c => c.Points.Count >= 3),
        "protokoll: kontuuride id / parent / outer nagu PreparedDrawing, punktid {x,y}");
    var a1Parts = batch.Files[1].Result!.Parts;
    Check(batch.Files[1].Result!.Occurrences == 9 && a1Parts.Single(p => p.Name == "a1_nested_assembly – PlateA").Instances == 3 && a1Parts.Single(p => p.Name == "a1_nested_assembly – PlateB").Instances == 6,
        "protokoll: pesastatud koost: PlateA 3 tk, PlateB 6 tk (koostu esinemised korrutatud), nimi „fail – detail”");
    Check(batch.Files[2].Result!.Parts.Single() is { Class: StepPartClasses.Bent, BendCount: 1 } bent && bent.Bends![0].RIn == 4 && bent.BlankAreaEstMm2 > 5000 && bent.Contours.Count == 0,
        "protokoll: painutatud detail: painete arv, raadius, plekipindala hinnang, geomeetriat ei ole");
    Check(batch.Files[6].Result!.Parts.Single() is { Class: StepPartClasses.NotSheet } tube && tube.ExtentsMm is { Length: 3 } e && Math.Abs(e[0]!.Value - 300) < 0.6 && Math.Abs(e[1]!.Value - 40) < 0.6,
        "protokoll: toru on mitte-leht, mõõdud 300 × 40 × 40 (servapunktidest)");
    Check(StepTexts.IsTubeOrProfile(batch.Files[6].Result!.Parts[0]) && StepTexts.IsTubeOrProfile(batch.Files[7].Result!.Parts[0]) && !StepTexts.IsTubeOrProfile(a1Parts[0]),
        "tekstid: toru ja nelikanttoru on „toru / profiil”, plaat mitte");

    var seen = new List<StepImportProgress>();
    string slowFile = Fake("pikk.step", "SLOW:900");
    await Stub().AnalyzeAsync(new[] { p1, slowFile, a1 }, new SyncProgress<StepImportProgress>(seen.Add));
    Check(seen.Any(r => r.CurrentFile == slowFile) && seen.Any(r => r.Done == 1 && r.Total == 3), "teenus: edenemine nimetab faili, mida töötaja parajasti loeb (progress.json current), ja loeb valmis faile");

    // ── 2. Faili tasemel vead: puuduv fail, vigane fail, loetamatu rida, rida puudub, eesti täpitähed teel ──
    string missing = Path.Combine(inputs, "puudub.step"), bad = Fake("vigane.step", "FAIL"), ok = Fake("Ülemine õõnsus ääris.step", Golden("p9_washer"));
    var mixed = await Stub().AnalyzeAsync(new[] { missing, bad, ok });
    Check(mixed.Files.Select(f => f.Status).SequenceEqual(new[] { StepFileStatus.NotFound, StepFileStatus.Failed, StepFileStatus.Ok }) && mixed.Restarts == 0,
        "vead: puuduv fail NotFound (töötajale ei saadeta), vigane fail Failed, kolmas korras – partii jätkub");
    Check(mixed.Files[0].Message == "Faili ei leitud." && mixed.Files[1].Detail!.Contains("unreadable STEP") && mixed.Files[1].Message.StartsWith("STEP-faili analüüs ebaõnnestus"),
        "vead: eestikeelne teade ja töötaja veateksti detail");
    var unreadable = new StepFileOutcome { Id = "x", Path = "x.step", Status = StepFileStatus.Failed, Detail = "ValueError: not a readable STEP file (damaged, truncated or not STEP; IFSelect_RetFail)" };
    Check(StepTexts.FileStatus(unreadable, "et") == StepTexts.StatusFileUnreadable && StepTexts.FileStatus(unreadable, "en").Contains("damaged, truncated or not a STEP file")
          && StepTexts.FileStatus(new StepFileOutcome { Id = "y", Path = "y.step", Status = StepFileStatus.Failed, Detail = "boom" }, "et") == "STEP-faili ei saanud lugeda: boom",
        "vead: loetamatu / vigane STEP-fail annab selge eesti (ja inglise) teate, muu tõrge läbib töötaja teksti");
    Check(mixed.Files[2].Path == ok && mixed.Files[2].Result!.Parts.Single().Class == StepPartClasses.Flat,"vead: tee täpitähtede, tühiku, sulgude ja &-ga jõuab töötajale UTF-8-s tervena");
    var log = new List<string>();
    var garbage = await Stub(Settings(log.Add)).AnalyzeAsync(new[] { Fake("rämps.step", "GARBAGE") });
    Check(garbage.Files[0].IsOk && log.Any(l => l.Contains("loetamatu tulemusrida")), "vead: loetamatu tulemusrida jäetakse vahele ja logitakse, järgmine rida loetakse");
    var noLine = await Stub().AnalyzeAsync(new[] { Fake("tuhi.step", "NOLINE"), p1 });
    Check(noLine.Files[0].Status == StepFileStatus.Failed && noLine.Files[0].Detail!.Contains("ei andnud") && noLine.Files[1].IsOk,
        "vead: töötaja ei kirjutanud failile rida → Failed („töötaja ei andnud tulemust”), teised korras");

    // ── 3. Krahh ja tardumine: partii jätkub pärast süüdlast, töötaja protsess lõpetatakse ──
    string ws = Path.Combine(root, "tööala");
    var crash = await Stub(Settings(log.Add, ws, keep: true)).AnalyzeAsync(new[] { p1, Fake("krahh.step", "CRASH"), a1, p3 });
    Check(crash.Files.Select(f => f.Status).SequenceEqual(new[] { StepFileStatus.Ok, StepFileStatus.Crashed, StepFileStatus.Ok, StepFileStatus.Ok }) && crash.Restarts == 1,
        "krahh: töötaja kukkus 2. failil: see Crashed, ülejäänud kolm korras, üks taaskäivitus");
    Check(crash.Files[1].Detail!.Contains("0xC0000005") && crash.Files[1].Message.Contains("kukkus"), "krahh: väljumiskood 0xC0000005 detailis, eestikeelne teade");
    Check(Directory.Exists(Path.Combine(ws, "run2")) && Gone(PidOf(ws, "run1")) && Gone(PidOf(ws, "run2")), "krahh: kaks käivitust (run1, run2), mõlemad protsessid lõppenud");

    string ws2 = Path.Combine(root, "tööala2");
    var hangTimer = Stopwatch.StartNew();
    var hang = await Stub(Settings(log.Add, ws2, keep: true, fileSeconds: 2)).AnalyzeAsync(new[] { p1, Fake("tardub.step", "HANG"), a1 });
    Check(hang.Files.Select(f => f.Status).SequenceEqual(new[] { StepFileStatus.Ok, StepFileStatus.TimedOut, StepFileStatus.Ok }) && hang.Restarts == 1 && hang.Files[1].Detail == "2",
        $"tardumine: 2. fail ei liikunud 2 s: TimedOut (piir detailis), teised korras, üks taaskäivitus ({hangTimer.Elapsed.TotalSeconds:0.0} s)");
    Check(hang.Files[1].Message.StartsWith("Analüüs ei lõppenud 2 sekundiga") && Gone(PidOf(ws2, "run1")), "tardumine: eestikeelne teade, tardunud töötaja protsess on lõpetatud");

    // ── 4. Tühistamine: töötaja lõpetatakse kohe, tööala kustub ──
    string ws3 = Path.Combine(root, "tööala3");
    using (var cts = new CancellationTokenSource())
    {
        var slow = Stub(Settings(log.Add, ws3, keep: true)).AnalyzeAsync(new[] { Fake("aeglane.step", "SLOW:30000") }, null, cts.Token);
        await Task.Delay(1500);
        var cancelTimer = Stopwatch.StartNew();
        cts.Cancel();
        bool cancelled = false;
        try { await slow; } catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && cancelTimer.Elapsed.TotalSeconds < 10, $"tühistamine: OperationCanceledException {cancelTimer.Elapsed.TotalSeconds:0.0} s pärast tühistamist");
        Check(File.Exists(Path.Combine(ws3, "run1", "stub.pid")) && Gone(PidOf(ws3, "run1")), "tühistamine: töötaja protsess on lõpetatud (ei jää taustale)");
    }
    string ws4 = Path.Combine(root, "tööala4");
    using (var cts = new CancellationTokenSource())
    {
        cts.Cancel();
        bool cancelled = false;
        try { await Stub(Settings(null, ws4)).AnalyzeAsync(new[] { p1 }, null, cts.Token); } catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && !Directory.Exists(ws4) || cancelled && !Directory.EnumerateFileSystemEntries(ws4).Any(), "tühistamine: juba tühistatud märgiga ei käivitata töötajat ja tööala jääb tühjaks");
    }
    string ws5 = Path.Combine(root, "tööala5");
    await Stub(Settings(null, ws5)).AnalyzeAsync(new[] { p1 });
    Check(!Directory.Exists(ws5) || !Directory.EnumerateFileSystemEntries(ws5).Any(), "tööala: ajutised request / response / results failid kustutatakse pärast tööd");

    // ── 5. Käivitusvead (globaalsed): selged erandid, ei jää ootama ──
    async Task<StepRuntimeException?> Fails(string scenario, double startupSeconds = 60)
    {
        try { await Stub(Settings(null, null, false, 30, startupSeconds), scenario).AnalyzeAsync(new[] { p1 }); }
        catch (StepRuntimeException ex) { return ex; }
        return null;
    }
    var missingOcp = await Fails("global:ocp_missing");
    Check(missingOcp?.Problem == StepRuntimeProblem.ComponentMissing && missingOcp.Message.Contains("OpenCascade"), "käivitus: töötaja teatab ocp_missing → ComponentMissing (STEP-komponent paigaldamata)");
    // 2.7.27 integrator: the worker says ocp_missing for every ImportError; when the package IS installed (e.g. Windows does not load its libraries
    // because the runtime's path is too long) the user gets the worker's own reason, not the install hint.
    async Task<StepRuntimeException?> FailsInstalled(string scenario, bool installed)
    {
        var settings = new StepImportSettings { PollInterval = TimeSpan.FromMilliseconds(40), StartupTimeout = TimeSpan.FromSeconds(60), ComponentInstalled = _ => installed };
        try { await new StepImportService(StepStubWorker.Command(scenario), settings).AnalyzeAsync(new[] { p1 }); }
        catch (StepRuntimeException ex) { return ex; }
        return null;
    }
    const string tooLong = "global:ocp_missing=DLL load failed while importing OCP: The filename or extension is too long. (the STEP component is not installed: run Setup-Import.cmd step)";
    var broken = await FailsInstalled(tooLong, installed: true);
    Check(broken?.Problem == StepRuntimeProblem.ComponentBroken && broken.Message == "DLL load failed while importing OCP: The filename or extension is too long.",
        $"käivitus: ocp_missing, kuid OCP on paigaldatud → ComponentBroken töötaja enda põhjusega, paigaldusvihjeta ({broken?.Problem}: {broken?.Message})");
    string brokenEt = broken == null ? "" : StepTexts.ComponentBroken(broken.Message, "et"), brokenEn = broken == null ? "" : StepTexts.ComponentBroken(broken.Message, "en");
    Check(brokenEt.StartsWith("STEP-tugi (OpenCascade) on paigaldatud, kuid ei käivitu: DLL load failed", StringComparison.Ordinal) && brokenEt.Contains("tee on liiga pikk")
          && !brokenEt.Contains("laeb alla OpenCascade") && brokenEn.StartsWith("STEP support (OpenCascade) is installed but does not start: DLL load failed", StringComparison.Ordinal)
          && brokenEn.Contains("path of the import runtime folder is too long"),
        "tekstid: paigaldatud, kuid käivitumatu STEP-tugi näitab töötaja põhjust ja liiga pika tee korral, mida teha (eesti ja inglise)");
    string otherReason = StepTexts.ComponentBroken("DLL load failed while importing OCP: The specified module could not be found.", "et");
    Check(otherReason.Contains("The specified module could not be found") && !otherReason.Contains("liiga pikk"), "tekstid: muu laadimisviga ei saa liiga pika tee vihjet");
    var notInstalled = await FailsInstalled(tooLong, installed: false);
    Check(notInstalled?.Problem == StepRuntimeProblem.ComponentMissing, "käivitus: ocp_missing ja OCP-d tõesti pole → ComponentMissing (paigaldusvihje)");
    var workerError = await Fails("global:import_failed");
    Check(workerError?.Problem == StepRuntimeProblem.WorkerError && workerError.Message.Contains("import_failed"), "käivitus: muu töötaja viga → WorkerError tekstiga");
    var silent = await Fails("silent-exit:3");
    Check(silent?.Problem == StepRuntimeProblem.StartFailed && silent.Message.Contains("väljumiskood 3"), "käivitus: töötaja lõpeb enne esimest faili → StartFailed väljumiskoodiga, korduskäivitust ei tehta");
    var startHang = await Fails("start-hang", startupSeconds: 2);
    Check(startHang?.Problem == StepRuntimeProblem.StartTimeout, "käivitus: töötaja ei alusta 2 sekundiga → StartTimeout");
    var noExe = false;
    try { await new StepImportService(new StepWorkerCommand(Path.Combine(root, "pole.exe"), Array.Empty<string>()), Settings()).AnalyzeAsync(new[] { p1 }); }
    catch (StepRuntimeException ex) { noExe = ex.Problem == StepRuntimeProblem.StartFailed; }
    Check(noExe, "käivitus: olematu käivitusfail → StartFailed, ei Win32Exception");

    // ── 6. Suur partii ja ajapiirid ──
    var many = Enumerable.Range(0, 60).Select(i => Fake($"osa{i:00}.step", i % 2 == 0 ? Golden("p6_chamfer") : Golden("p9_washer"))).ToList();
    var big = await Stub().AnalyzeAsync(many);
    Check(big.Files.Count == 60 && big.Files.All(f => f.IsOk) && big.Files.Select(f => f.Path).SequenceEqual(many) && big.Restarts == 0,
        $"partii: 60 faili ühe töötajaga, järjekord säilib ({big.Files.Count(f => f.IsOk)} korras, {big.Restarts} taaskäivitust, {big.Elapsed.TotalSeconds:0.0} s; {string.Join(", ", big.Files.Where(f => !f.IsOk).Take(3).Select(f => f.Status + " " + f.Detail))})");
    var tight = new StepImportSettings();
    Check(tight.FileBudget(0) == TimeSpan.FromSeconds(60) && Math.Abs(tight.FileBudget(10 * 1048576).TotalSeconds - 460) < 0.001,
        "ajapiir: faili piir 60 s + 40 s megabaidi kohta (10 MB → 460 s)");
    Check(Math.Abs(tight.TotalBudget(new long[] { 0, 0 }).TotalSeconds - (120 + 20)) < 0.001 && Math.Abs(tight.TotalBudget(new long[] { 1048576 }).TotalSeconds - (120 + 10 + 60)) < 0.001,
        "ajapiir: partii piir = 120 s käivitus + 10 s faili kohta + 60 s megabaidi kohta");

    // ── 7. Impordikeskkonna otsing ──
    string appData = Path.Combine(root, "localappdata"), baseDir = Path.Combine(root, "program");
    Directory.CreateDirectory(baseDir);
    Check(StepRuntime.Check(appData, baseDir).State == StepRuntimeState.PythonMissing, "keskkond: impordimootorit pole → PythonMissing (teade viitab Setup-Import.cmd step-ile)");
    string venv = Path.Combine(appData, "Calculaator", "import-runtime");
    Directory.CreateDirectory(Path.Combine(venv, "Scripts"));
    File.WriteAllText(Path.Combine(venv, "Scripts", "python.exe"), "");
    Directory.CreateDirectory(Path.Combine(baseDir, "ImportTools", "step"));
    Check(StepRuntime.Check(appData, baseDir).State == StepRuntimeState.WorkerFilesMissing, "keskkond: python on, ImportTools\\step\\worker.py puudub → WorkerFilesMissing");
    File.WriteAllText(Path.Combine(baseDir, "ImportTools", "step", "worker.py"), "");
    Check(StepRuntime.Check(appData, baseDir).State == StepRuntimeState.ComponentMissing, "keskkond: python ja töötaja on, OCP puudub → ComponentMissing");
    Directory.CreateDirectory(Path.Combine(venv, "Lib", "site-packages", "OCP"));
    var ready = StepRuntime.Check(appData, baseDir);
    Check(ready.IsReady && ready.Command!.Executable == Path.Combine(venv, "Scripts", "python.exe") && ready.Command.Arguments.SequenceEqual(new[] { Path.Combine(baseDir, "ImportTools", "step", "worker.py") }),
        "keskkond: kõik olemas → Ready ja käsurida python + worker.py");
    foreach (var state in new[] { StepRuntimeState.PythonMissing, StepRuntimeState.ComponentMissing, StepRuntimeState.WorkerFilesMissing })
        Check(StepTexts.RuntimeProblem(state, "et").Length > 20 && StepTexts.RuntimeProblem(state, "en").Length > 20 && StepTexts.RuntimeProblem(state, "en") != StepTexts.RuntimeProblem(state, "et"),
            $"tekstid: {state} annab eesti ja inglise selge teate");
    Check(StepTexts.RuntimeProblem(StepRuntimeState.ComponentMissing, "et").Contains("Setup-Import.cmd step") && StepTexts.RuntimeProblem(StepRuntimeState.PythonMissing, "en").Contains("Setup-Import.cmd step"),
        "tekstid: STEP-toe puudumise teade viitab käsule „Setup-Import.cmd step”");
    var noService = StepImportService.TryCreate(out var noStatus);   // kasutaja enda keskkond: ainult ei tohi visata
    Check((noService == null) == (noStatus.Command == null), $"keskkond: StepImportService.TryCreate vastab olekule ({noStatus.State})");

    // ── 8. Kaardistus: töötaja detail → Part ──
    var all = StepPartGrouping.Group(batch.Files, mergeByGeometry: true);
    var g1 = all.Single(g => g.Part.Name == "p1_plate_holes");
    var part = StepPartMapper.ToPart(g1, 4, batch.Engine, "et");
    Check(part.SourceType == "STEP" && part.Name == "p1_plate_holes" && part.Quantity == 4 && part.ThicknessMm == 10 && part.FilePath == p1 && g1.CanImport,
        "kaardistus: SourceType STEP, nimi, kogus 4, paksus 10 mm STEP-ist, failitee");
    Check(part.Outlines.Count == 3 && part.Outlines.All(r => r.Count >= 5 && r[0].X == r[^1].X && r[0].Y == r[^1].Y) && part.Contours.Count == 3
          && part.Contours[0].IsOuter && part.Contours.Skip(1).All(c => !c.IsOuter),
        "kaardistus: välisring + 2 auku, ringid suletud (esimene punkt lõpus nagu DXF-impordil), ContourInfo välis / auk");
    Check(Math.Abs(part.WidthMm - 200) < 0.01 && Math.Abs(part.HeightMm - 100) < 0.01 && Math.Abs(part.PerimeterMm - 677.08) < 0.01 && part.PierceCount == 3,
        $"kaardistus: mõõt 200 × 100, lõikepikkus 677,08 (täpne, mitte lõigustatud), 3 torget ({part.WidthMm} × {part.HeightMm}, {part.PerimeterMm})");
    Check(part.SourceMeta["AreaMm2"] is double area && Math.Abs(area - 19554.45) < 0.01 && Math.Abs((double)part.SourceMeta[FinalCheckInputBuilder.SourceThicknessKey] - 10) < 1e-9
          && (double)part.SourceMeta["MaxX"] == part.WidthMm && (int)part.SourceMeta["ContourCount"] == 3 && (bool)part.SourceMeta["HasOpenContours"] == false,
        "kaardistus: SourceMeta AreaMm2 (täpne netopindala), source_thickness_mm 10 (lõppkontroll H4), MinX…MaxY, kontuuride arv");
    Check(part.SourceMeta["step_segments"] is string seg && seg.Contains("\"C\"") && JsonDocument.Parse(seg).RootElement.GetArrayLength() == 3 && part.SourceMeta["step_hole_count"] is 2
          && (string)part.SourceMeta["import_status"] == "ok" && ((string)part.SourceMeta["import_diagnostics"]).Contains("p1_plate_holes.step"),
        "kaardistus: täpsed jooned / kaared / ringid SourceMeta-s (tulevaseks kaarteta ekspordiks), augude arv, import_status ok, allika märge");
    Check(Math.Abs(NestGeometryArea(part) - 19554.45) / 19554.45 < 0.002, "kaardistus: lõigustatud ringide netopindala ühtib täpsega (< 0,2 %)");

    var asm = all.Where(g => g.File == batch.Files[1].Result).ToList();
    Check(asm.Count == 2 && asm.All(g => g.RowName.StartsWith("a1_nested_assembly – ")) && asm.Single(g => g.Part.Name == "a1_nested_assembly – PlateA").Instances == 3,
        "kaardistus: koostu rea nimi „fail – detail”, kogus = esinemiste arv");
    var mirrorAll = StepPartGrouping.Group(new[] { batch.Files[5] }, true);
    var mirrorSplit = StepPartGrouping.Group(new[] { batch.Files[5] }, false);
    Check(mirrorAll.Count == 2 && mirrorSplit.Count == 3 && mirrorAll.Sum(g => g.Instances) == 6 && mirrorAll.Single(g => g.Part.Name == "a2_mirror_pair – BracketL").Instances == 5
          && mirrorAll.Single(g => g.Part.Name == "a2_mirror_pair – BracketL").Names.SequenceEqual(new[] { "a2_mirror_pair – BracketL", "a2_mirror_pair – CopyL" }) && mirrorAll.Single(g => g.Part.Name == "a2_mirror_pair – BracketR").Instances == 1,
        "kaardistus: sama kuju (BracketL 2 + CopyL 3) liitub 5 tükiks, peegelpilt BracketR jääb eraldi (1 tk); liitmine välja → 3 rida");
    var left = StepPartMapper.ToPart(mirrorAll.Single(g => g.Part.Name == "a2_mirror_pair – BracketL"), 5, batch.Engine, "et");
    var right = StepPartMapper.ToPart(mirrorAll.Single(g => g.Part.Name == "a2_mirror_pair – BracketR"), 1, batch.Engine, "et");
    Check(left.Outlines.Count == 1 && right.Outlines.Count == 1 && left.Outlines[0].Count == right.Outlines[0].Count && !left.Outlines[0].Zip(right.Outlines[0]).All(q => q.First.X == q.Second.X && q.First.Y == q.Second.Y)
          && right.SourceMeta.ContainsKey("step_mirror_of_key") && ((string)right.SourceMeta["import_diagnostics"]).Contains("Peegelpilt"),
        "kaardistus: peegelpaari mõlemal poolel on oma kontuur (erinev), peegelpildi märge Import-veerus");
    Check(left.SourceMeta["step_names"] is "a2_mirror_pair – BracketL; a2_mirror_pair – CopyL" && ((string)left.SourceMeta["import_diagnostics"]).Contains("Liidetud"), "kaardistus: liidetud detailide nimed jäävad SourceMeta-sse ja märkusesse");

    // Vaatepool (ülevaatuse voor 1, leid 1): profiil on vaade detaili osast, mille normaal vaatab mudelis ÜLES (z, y, x järjekorras), mitte „suuremast tahust”.
    // Kuldfailid on päris töötaja tulemused; punktide koordinaate võrreldakse tõe vastu (L-plaat), mitte ainult arve.
    string lPlate = Fake("L plaat.step", Golden("p11_L_plate")), lFlipped = Fake("L pööratud.step", Golden("p12_L_flipped")), lFar = Fake("L kaugel.step", Golden("p13_L_oblique_far")),
        lPair = Fake("L paar.step", Golden("a3_mirror_pair_groove"));
    var lBatch = await Stub().AnalyzeAsync(new[] { lPlate, lFlipped, lFar, lPair });
    var lGroups = StepPartGrouping.Group(lBatch.Files, mergeByGeometry: true);
    (double X, double Y)[] shapeL = { (0, 0), (100, 0), (100, 30), (30, 30), (30, 80), (0, 80) };
    (double X, double Y)[] shapeMirrored = { (100, 80), (70, 80), (70, 30), (0, 30), (0, 0), (100, 0) };
    bool SameOutline(IReadOnlyList<Point2D> ring, (double X, double Y)[] wanted)
    {
        var points = ring.Take(ring.Count - 1).ToList();                       // the closing point repeats the first
        if (points.Count != wanted.Length) return false;
        foreach (bool turned in new[] { false, true })                          // the frame is fixed up to a half turn of its box
        {
            var w = wanted.Select(p => turned ? (X: 100 - p.X, Y: 80 - p.Y) : p).ToList();
            for (int shift = 0; shift < w.Count; shift++)
                if (points.Select((p, i) => (p, q: w[(i + shift) % w.Count])).All(t => Math.Abs(t.p.X - t.q.X) < 1e-3 && Math.Abs(t.p.Y - t.q.Y) < 1e-3)) return true;
        }
        return false;
    }
    var lPart = StepPartMapper.ToPart(lGroups.Single(g => g.Part.Name == "p11_L_plate"), 1, lBatch.Engine, "et");
    var lFlippedPart = StepPartMapper.ToPart(lGroups.Single(g => g.Part.Name == "p12_L_flipped"), 1, lBatch.Engine, "et");
    var lFarPart = StepPartMapper.ToPart(lGroups.Single(g => g.Part.Name == "p13_L_oblique_far"), 1, lBatch.Engine, "et");
    Check(SameOutline(lPart.Outlines[0], shapeL) && !SameOutline(lPart.Outlines[0], shapeMirrored),
        "vaatepool: z-suunas üles modelleeritud L-plaadi kontuur on L nagu joonisel (koordinaadid, mitte ainult arvud)");
    Check(SameOutline(lFlippedPart.Outlines[0], shapeMirrored) && !SameOutline(lFlippedPart.Outlines[0], shapeL),
        "vaatepool: ümberpööratud (x-telje ümber 180°) plaadi vaade ülalt on L-i peegelpilt");
    Check(SameOutline(lFarPart.Outlines[0], shapeL),
        "vaatepool: kaldu (oblique telg 37°) ja 1e5 mm kaugusele viidud plaat: tema „ülemine” tahk (mudeli +z) on maailmas ülal, vaade on L nagu joonisel");
    var pairGroups = lGroups.Where(g => g.File == lBatch.Files[3].Result).ToList();
    var pairLeft = pairGroups.Single(g => g.Part.Name == "a3_mirror_pair_groove – PlateL");
    var pairRight = pairGroups.Single(g => g.Part.Name == "a3_mirror_pair_groove – PlateR");
    var pairRightPart = StepPartMapper.ToPart(pairRight, 1, lBatch.Engine, "et");
    Check(pairGroups.Count == 2 && pairLeft.Part.ShapeKey != pairRight.Part.ShapeKey && pairRight.Part.MirrorOfKey == pairLeft.Part.ShapeKey && pairRightPart.SourceMeta.ContainsKey("step_mirror_of_key")
          && pairLeft.Part.Features.Select(f => f.Type).SequenceEqual(new[] { "engraving" }),
        "vaatepool: vasak (graveeringuga ühel tahul) ja parem plaat jäävad peegelpaariks ega liitu üheks reaks");

    var countersink = StepPartMapper.ToPart(all.Single(g => g.Part.Name == "p3_countersink"), 1, batch.Engine, "et");
    Check((string)countersink.SourceMeta["import_status"] == "warning" && ((string)countersink.SourceMeta["step_flags"]).Contains("countersink")
          && ((string)countersink.SourceMeta["import_diagnostics"]).Contains("süvistus") && ((string)countersink.SourceMeta["import_diagnostics"]).Contains("hinda ei lisata"),
        "kaardistus: süvistus on märge (hoiatus Import-veerus), mitte hind ega läbilõige");
    Check(StepPartMapper.ToPart(all.Single(g => g.Part.Name == "p3_countersink"), 1, batch.Engine, "en").SourceMeta["import_diagnostics"] is string en && en.Contains("countersink") && en.Contains("no price added"),
        "kaardistus: sama märge inglise keeles");
    var face = all.Single(g => g.Part.Name == "f1_face_2d");
    var facePart = StepPartMapper.ToPart(face, 1, batch.Engine, "et");
    Check(face.CanImport && face.Part.IsSurfaceFace && facePart.ThicknessMm == 0 && !facePart.SourceMeta.ContainsKey(FinalCheckInputBuilder.SourceThicknessKey) && facePart.SourceMeta.ContainsKey("step_surface_face")
          && (string)facePart.SourceMeta["import_status"] == "warning" && Math.Abs((double)facePart.SourceMeta["AreaMm2"] - 3121.46) < 0.01,
        "kaardistus: 2D pind: paksust ei ole (rida kasutab valitud paksust, H4 allikat ei ole), hoiatus, pindala täpne");
    // The notes that depend on the page's CURRENT choice (selected thickness, material entry) are not written to the part (they would go stale): LiveNotes.
    var selectedDiffers = StepPartMapper.LiveNotes(10, selectedThicknessMm: 8, entryMissing: false, "et");
    var selectedSame = StepPartMapper.LiveNotes(10, selectedThicknessMm: 10, entryMissing: false, "et");
    Check(selectedDiffers.Count == 1 && selectedDiffers[0].Severity == ImportSeverity.Info && selectedDiffers[0].Message.Contains("erineb kalkulatsiooni valitud paksusest 8 mm")
          && selectedDiffers[0].Message.Contains("10 mm kirjega") && selectedSame.Count == 0 && StepPartMapper.LiveNotes(0, 8, true, "et").Count == 0,
        "kaardistus: valitud paksus 8 ≠ STEP-i 10 mm → märge (rida arvutatakse 10 mm kirjega, info, mitte hoiatus); sama paksus → märget ei ole; 2D pind (paksust ei ole) → ei ole");
    var noEntry = StepPartMapper.LiveNotes(10, 8, entryMissing: true, "et");
    var hasEntry = StepPartMapper.LiveNotes(10, 8, entryMissing: false, "et");
    Check(noEntry.Count == 1 && noEntry[0].Code == "STEP_NO_ENTRY" && noEntry[0].Severity == ImportSeverity.Warning && noEntry[0].Message.Contains("10 mm kirjet ei ole")
          && noEntry[0].Message.Contains("hinda, kaalu ega lõikeaega ei arvutata") && !noEntry[0].Message.Contains("lähima")
          && !noEntry[0].Message.Contains("erineb kalkulatsiooni valitud paksusest") && hasEntry.Single().Severity == ImportSeverity.Info,
        "kaardistus: valitud materjalil STEP-i paksuse kirjet ei ole → hoiatus „10 mm kirjet ei ole”, rida jääb hinnata (Jüri reegel: teist paksust asendajaks ei kasutata); kirje on / materjal valimata → ainult info");
    var staticOnly = StepPartMapper.ToPart(g1, 1, batch.Engine, "et");
    var atImport = StepPartMapper.ToParseResult(g1, 1, batch.Engine, "et", selectedThicknessMm: 8, entryMissing: true);
    Check((string)staticOnly.SourceMeta["import_status"] == "ok" && !((string)staticOnly.SourceMeta["import_diagnostics"]).Contains("kirjet ei ole") && !((string)staticOnly.SourceMeta["import_diagnostics"]).Contains("erineb kalkulatsiooni")
          && atImport.NeedsAttention && atImport.Diagnostics.Any(d => d.Code == "STEP_NO_ENTRY") && (string)atImport.Part.SourceMeta["import_status"] == "ok"
          && !StepPartMapper.ToParseResult(g1, 1, batch.Engine, "et", 10, false).NeedsAttention,
        "kaardistus: valiku märked ei ole osa SourceMeta-st (ei iganeks), impordi kokkuvõte näeb neid siiski (NeedsAttention)");
    Check(StepPartMapper.LiveNotes(10, 8, true, "en").Single().Message.Contains("has no 10 mm entry") && StepPartMapper.LiveNotes(10, 8, true, "en").Single().Message.Contains("not calculated")
          && StepPartMapper.LiveNotes(10, 8, false, "en").Single().Message.Contains("the thickness selection does not change the row"),
        "kaardistus: paksuse ja kirje märked inglise keeles");
    Check(StepPartMapper.Notes(g1, "et").Any(n => n.Code == "STEP_NO_MARKING" && n.Severity == ImportSeverity.Info && n.Message.Contains("Märgistusjooni STEP-ist ei tule – märgistus lisa vajadusel käsitsi"))
          && ((string)staticOnly.SourceMeta["import_diagnostics"]).Contains("Märgistusjooni STEP-ist ei tule") && ((string)staticOnly.SourceMeta["import_diagnostics"]).Contains("p1_plate_holes.step")
          && (string)staticOnly.SourceMeta["import_status"] == "ok"
          && ((string)StepPartMapper.ToPart(g1, 1, batch.Engine, "en").SourceMeta["import_diagnostics"]).Contains("Marking lines do not come from STEP – add marking by hand when needed"),
        "kaardistus: iga STEP-rea veerus „Import” on info „märgistusjooni STEP-ist ei tule – märgistus lisa vajadusel käsitsi” (eesti ja inglise keeles), see ei muuda olekut hoiatuseks");
    const string thinWebWarning = "thin web 0.29 mm under a pocket: treated as cut through (hole in the profile)";
    Check(StepTexts.WorkerWarning(thinWebWarning, "et").Contains("õhuke sein (0.29 mm)") && StepTexts.WorkerWarning(thinWebWarning, "en").Contains("thin web (0.29 mm)")
          && !StepTexts.WorkerWarning(thinWebWarning, "et").StartsWith("STEP-analüüs:"),
        "tekstid: tasku õhukese seina hoiatus (töötaja inglise tekst) tõlgitakse eesti ja inglise keelde, mitte ei minda läbi toorena");
    var bentGroup = all.Single(g => g.Part.Name == "b1_bent_L");
    Check(!bentGroup.CanImport && Throws<InvalidOperationException>(() => StepPartMapper.ToPart(bentGroup, 1)), "kaardistus: painutatud detaili ei saa lisada (CanImport false, ToPart keeldub)");
    Check(StepTexts.Status(bentGroup.Part, "et") == "Painutatud detail – vajab lahtikäänamist; impordi lahtilõigatud DXF" && StepTexts.Detail(bentGroup.Part, "et").Contains("1 painet")
          && StepTexts.Status(all.Single(g => g.Part.Name == "n4_round_tube").Part, "et").StartsWith("Toru / profiil") && StepTexts.Status(g1.Part, "en") == "Flat part",
        "tekstid: painutatud „vajab lahtikäänamist”, toru „toetus tulemas”, lame detail inglise keeles");

    // Miks detail ei ole lehtdetail (ülevaatuse voor 2, leid 4): töötaja lameduse kontrolli põhjus olekus ja vihjes, eesti ja inglise keeles
    StepPart NotSheet(string subtype, string? reject = null, bool sharp = false, double? sheetT = null, double? paired = null, double? lip = null)
        => new() { Class = StepPartClasses.NotSheet, Subtype = subtype, FlatReject = reject, SharpBendCandidate = sharp, SheetThicknessMm = sheetT, PairedAreaFrac = paired, ProtrusionMm = lip, ExtentsMm = new double?[] { 100, 60, 8 } };
    var outsideSlab = NotSheet("thin_but_not_sheet", "volume outside slab 0.100; no opposite face / thickness out of range; volume outside slab 0.250");
    Check(StepTexts.Status(outsideSlab, "et") == "Ei ole lehtdetail – 10 % mahust jääb väljapoole plaati (kõrgendik, äärerant või painutus)"
          && StepTexts.Status(outsideSlab, "en") == "Not a sheet-metal part – 10 % of the volume lies outside the plate (boss, edge strip or bend)"
          && StepTexts.Detail(outsideSlab, "et").Contains("Mõõdud ≈ 100 × 60 × 8 mm") && StepTexts.Detail(outsideSlab, "et").Contains("10 % mahust jääb väljapoole plaati"),
        "tekstid: ei ole lehtdetail – „10 % mahust jääb väljapoole plaati” (mitmest kandidaadist sellele, mis on plaadile kõige lähemal), vihjes mõõdud ja põhjus; inglise keeles");
    var sharpBend = NotSheet("thin_but_not_sheet", "wall continues from the plate into the protrusion (folded lip or rim)", sharp: true, sheetT: 3, paired: 0.958);
    Check(StepTexts.Status(sharpBend, "et") == "Terav painutus – impordi lahtilõigatud DXF" && StepTexts.Status(sharpBend, "en") == "Sharp bend – import the flat-pattern DXF"
          && StepTexts.Detail(sharpBend, "et").Contains("Püsiv paksus 3 mm (96 % pinnast") && StepTexts.Detail(sharpBend, "et").Contains("painderaadiust ei ole") && StepTexts.Detail(sharpBend, "en").Contains("Constant thickness 3 mm (96 %"),
        "tekstid: püsiv paksus ilma painderaadiuseta → „terav painutus – impordi lahtilõigatud DXF”, vihjes paksus ja pinnaosa; inglise keeles");
    // Review of the port (07.10.2026, minor 3): „terav painutus” only when the evidence is a flange. A 10 mm plate with a 2 mm rim has a constant thickness
    // and no bend radius as well, but the rim is lower than the plate is thick: the status gives the reason the flat test rejected on.
    var rim = NotSheet("thin_but_not_sheet", "wall continues from the plate into the protrusion (folded lip or rim)", sharp: true, sheetT: 10, paired: 0.9, lip: 2.0);
    var flange = NotSheet("thin_but_not_sheet", "wall continues from the plate into the protrusion (folded lip or rim)", sharp: true, sheetT: 3, paired: 0.958, lip: 3.0);
    Check(!StepTexts.IsSharpBend(rim) && StepTexts.Status(rim, "et") == "Ei ole lehtdetail – plaadi serv läheb plaadist 2 mm üles (äärerant: madalam kui plaadi paksus 10 mm, ei ole painutus)"
          && !StepTexts.Status(rim, "et").StartsWith("Terav painutus") && !StepTexts.Detail(rim, "et").Contains("painderaadiust ei ole") && StepTexts.Detail(rim, "et").Contains("Mõõdud ≈ 100 × 60 × 8 mm")
          && StepTexts.Status(rim, "en") == "Not a sheet-metal part – an edge of the plate stands 2 mm up from the plate (edge strip lower than the plate thickness of 10 mm, not a bend)",
        "tekstid: 10 mm plaat 2 mm äärerandiga EI ole „terav painutus”: olek nimetab täpsema põhjuse (serv läheb 2 mm üles, madalam kui plaadi paksus), eesti ja inglise keeles");
    Check(StepTexts.IsSharpBend(flange) && StepTexts.Status(flange, "et") == "Terav painutus – impordi lahtilõigatud DXF" && StepTexts.Detail(flange, "et").Contains("painderaadiust ei ole")
          && StepTexts.IsSharpBend(NotSheet("thin_but_not_sheet", "wall continues from the plate into the protrusion (folded lip or rim)", sharp: true, sheetT: 3, paired: 0.9, lip: 3.02))
          && StepTexts.IsSharpBend(NotSheet("thin_but_not_sheet", null, sharp: true, sheetT: 3, paired: 0.9)) && !StepTexts.IsSharpBend(NotSheet("thin_but_not_sheet", null, sharp: false, sheetT: 3, paired: 0.9, lip: 5)),
        "tekstid: „terav painutus” jääb, kui tõendiks on äärik (kõrgus ≥ paksus) või kui töötaja kõrgust ei saatnud; liputa osa ei ole kunagi terav painutus");
    var rimJson = StepJson.Deserialize<StepFileResult>("{\"ok\":true,\"parts\":[{\"name\":\"x\",\"class\":\"not_sheet\",\"subtype\":\"thin_but_not_sheet\",\"flat_reject\":\"wall continues from the plate into the protrusion (folded lip or rim)\",\"paired_area_frac\":0.9,\"sheet_thickness_mm\":10,\"sharp_bend_candidate\":true,\"protrusion_mm\":2.05}]}")!.Parts.Single();
    Check(rimJson.ProtrusionMm == 2.05 && !StepTexts.IsSharpBend(rimJson), "protokoll: töötaja väli protrusion_mm loetakse StepPart-i ja otsustab, kas olek on „terav painutus”");
    Check(StepTexts.Status(NotSheet("thin_but_not_sheet", "wall continues from the plate into the protrusion (folded lip or rim)"), "et").Contains("plaadi serv läheb plaadist üles")
          && StepTexts.Status(NotSheet("thin_but_not_sheet", "bend zone next to the plate (2)"), "et").Contains("painutuse ala")
          && StepTexts.Status(NotSheet("thin_but_not_sheet", "volume/profile fill 0.45"), "et").Contains("täitumus 45 %")
          && StepTexts.Status(NotSheet("thin_but_not_sheet", "narrow bar: width 8.0 < 1.5 x t"), "et").Contains("kitsas latt")
          && StepTexts.Status(NotSheet("thin_but_not_sheet", "no opposite face / thickness out of range"), "et") == "Ei ole lehtdetail – õhuke keha, aga kahte paralleelset suurt pinda ei leitud"
          && StepTexts.Status(NotSheet("compact_solid", "narrow bar: width 50.0 < 1.5 x t; no opposite face / thickness out of range"), "et") == "Ei ole lehtdetail – kompaktne keha, kolm mõõdet on sama suurusjärku"
          && StepTexts.Status(NotSheet("compact_solid", "volume outside slab 0.083"), "et").Contains("8.3 %"),
        "tekstid: iga lameduse kontrolli põhjus on eesti keeles (serv üles, painutuse ala, täitumus, latt, õhuke, kompaktne keha, väike maht väljaspool)");
    Check(StepTexts.Status(NotSheet("elongated(profile_or_tube_or_bar)", "no opposite face / thickness out of range", sharp: true, sheetT: 3, paired: 0.99), "et").StartsWith("Toru / profiil")
          && StepTexts.Status(NotSheet("other", null), "et") == "Ei ole lehtdetail" && StepTexts.Status(all.Single(g => g.File == batch.Files[6].Result).Part, "et").StartsWith("Toru / profiil"),
        "tekstid: toru / profiil jääb toruks (põhjust ei lisata), põhjuseta mitte-leht on lihtsalt „Ei ole lehtdetail”");
    var worker = StepJson.Deserialize<StepFileResult>("{\"ok\":true,\"parts\":[{\"name\":\"x\",\"class\":\"not_sheet\",\"subtype\":\"thin_but_not_sheet\",\"flat_reject\":\"volume outside slab 0.083\",\"paired_area_frac\":0.8,\"sheet_thickness_mm\":5,\"sharp_bend_candidate\":false}]}")!.Parts.Single();
    Check(worker.FlatReject == "volume outside slab 0.083" && worker.PairedAreaFrac == 0.8 && worker.SheetThicknessMm == 5, "protokoll: töötaja põhjuseväljad (flat_reject, paired_area_frac, sheet_thickness_mm) loetakse StepPart-i");
    var n1Part = StepJson.Deserialize<StepFileResult>(Golden("n1_block"))!.Parts.Single();
    Check(n1Part.Subtype == "compact_solid" && StepTexts.Status(n1Part, "et").StartsWith("Ei ole lehtdetail – kompaktne keha"), "tekstid: päris töötaja kuldvastus: 50 × 50 × 40 klots on „Ei ole lehtdetail – kompaktne keha”");

    // Generated product names: the worker names the rows after the file (a4 has two "product-<uuid>-body 1.0.0.0" parts and one real name)
    string a4 = Fake("a4_generated_names.step", Golden("a4_generated_names"));
    var a4Batch = await Stub().AnalyzeAsync(new[] { a4 });
    var a4Groups = StepPartGrouping.Group(a4Batch.Files, mergeByGeometry: true);
    Check(a4Groups.Select(g => g.RowName).SequenceEqual(new[] { $"a4_generated_names – #1", $"a4_generated_names – #2", $"a4_generated_names – Bracket-A" })
          && a4Groups.All(g => !g.RowName.Contains("product-")) && a4Groups.Select(g => StepPartMapper.ToPart(g, 1, a4Batch.Engine, "et").Name).SequenceEqual(a4Groups.Select(g => g.RowName)),
        "nimed: STEP-i sisemine tootenimi „product-<uuid>-body 1.0.0.0” ei saa rea nimeks: „fail – #n”, päris nimi „fail – nimi”; Part.Name = rea nimi");
    Check(batch.Files[0].Result!.Parts.Single().Name == "p1_plate_holes" && StepPartGrouping.Group(new[] { batch.Files[0] }, true).Single().RowName == "p1_plate_holes",
        "nimed: ühe detailiga fail on oma failinimega (nagu DXF-i import)");

    // ── 9. Tekstid: iga STEP-teksti ingliskeelne tõlge on olemas ──
    var english = (Dictionary<string, string>)typeof(UiLanguage).GetField("English2727Step", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    var texts = typeof(StepTexts).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (f.Name, Value: (string)f.GetRawConstantValue()!)).ToList();
    var untranslated = texts.Where(t => !english.ContainsKey(t.Value)).Select(t => t.Name).ToList();
    Check(texts.Count > 60 && untranslated.Count == 0, $"tekstid: kõigil {texts.Count} StepTexts konstandil on ingliskeelne tõlge" + (untranslated.Count > 0 ? " – puudub: " + string.Join(", ", untranslated) : ""));
    Check(texts.All(t => UiLanguage.Translate(t.Value, "en") == english[t.Value] && UiLanguage.Translate(t.Value, "et") == t.Value), "tekstid: UiLanguage.Translate leiab tõlked (en) ja jätab eesti teksti puutumata (et)");
    Check(texts.All(t => Placeholders(t.Value) == Placeholders(english[t.Value])), "tekstid: eesti ja inglise mallis on samad {0}, {1} kohatäited");
    Check(UiLanguage.Translate(UiLanguage.AboutThirdPartyStep, "en").Contains("Open CASCADE") && UiLanguage.Translate(UiLanguage.AboutThirdPartyStep, "et").Contains("Apache-2.0"), "tekstid: Programmi info märkus OCCT / OCP kohta kahes keeles");

    // ── 10. Setup-Import.cmd: kasutus ja vead (ei paigalda midagi) ──
    string program = Path.Combine(root, "programm (x86) & õ");
    Directory.CreateDirectory(Path.Combine(program, "ImportTools", "step"));
    string repoRoot = FindUp(AppContext.BaseDirectory, "Calculaator.sln");
    if (repoRoot == "") Check(false, "Setup-Import.cmd: faili ei leitud hoidlast");
    else
    {
        File.Copy(Path.Combine(repoRoot, "Setup-Import.cmd"), Path.Combine(program, "Setup-Import.cmd"));
        File.WriteAllText(Path.Combine(program, "ImportTools", "requirements.txt"), "numpy==2.3.5\n");
        File.WriteAllText(Path.Combine(program, "ImportTools", "step", "requirements.txt"), "numpy==2.3.5\n");
        var (codeUsage, textUsage) = await RunCmd(program, "bogus");
        Check(codeUsage == 2 && textUsage.Contains("Kasutus: Setup-Import.cmd [step [ratastekaust]]"), $"Setup-Import.cmd: tundmatu argument → kasutusjuhis, väljumiskood 2 ({codeUsage})");
        var (codeWheels, textWheels) = await RunCmd(program, "step", Path.Combine(root, "pole ratastekausta"));
        Check(codeWheels == 1 && textWheels.Contains("Ratastekaust") && textWheels.Contains("pole ratastekausta"), $"Setup-Import.cmd: puuduv ratastekaust → selge viga, väljumiskood 1 ({codeWheels})");
        string noStep = Path.Combine(root, "programm ilma step");
        Directory.CreateDirectory(Path.Combine(noStep, "ImportTools"));
        File.Copy(Path.Combine(repoRoot, "Setup-Import.cmd"), Path.Combine(noStep, "Setup-Import.cmd"));
        File.WriteAllText(Path.Combine(noStep, "ImportTools", "requirements.txt"), "numpy==2.3.5\n");
        var (codeNoStep, textNoStep) = await RunCmd(noStep, "step");
        Check(codeNoStep == 1 && textNoStep.Contains("ImportTools\\step\\requirements.txt puudub"), $"Setup-Import.cmd: step ilma komponendi failideta → selge viga ({codeNoStep})");
        string csproj = File.ReadAllText(Path.Combine(repoRoot, "src", "Calculaator.App", "Calculaator.csproj"));
        Check(new[] { "worker.py", "sheet_step.py", "requirements.txt", "README.md" }.All(f => csproj.Contains($"tools\\step_import\\{f}\" Link=\"ImportTools\\step\\{f}\"")),
            "csproj: tools\\step_import failid lähevad programmi kausta ImportTools\\step\\ alla");
    }

    // ── 11. Päris töötaja (valikuline): kuldfailide värskus ja Pythoni unittest ──
    await RealRuntime(batch);
}

async Task RealRuntime(StepBatchResult golden)
{
    string repo = FindUp(AppContext.BaseDirectory, Path.Combine("tools", "step_import", "worker.py"));
    string? python = Environment.GetEnvironmentVariable("CALCULAATOR_STEP_PYTHON");
    if (string.IsNullOrWhiteSpace(python) || !File.Exists(python))
    {
        var status = StepRuntime.Check();
        python = status.IsReady ? status.Python : null;
    }
    if (python == null || repo == "" || !StepRuntime.HasOcp(python))
    {
        Console.WriteLine("SKIP: STEP-komponenti (OCP) ei ole paigaldatud (CALCULAATOR_STEP_PYTHON või Setup-Import.cmd step): päris töötaja ja Pythoni testid jäid vahele.");
        return;
    }
    string script = Path.Combine(repo, "tools", "step_import", "worker.py"), fixtures = Path.Combine(repo, "tests", "step_import", "fixtures");
    var files = Directory.GetFiles(fixtures, "*.step").OrderBy(f => f, StringComparer.Ordinal).ToList();
    var real = await new StepImportService(new StepWorkerCommand(python, new[] { script }), Settings(startupSeconds: 120)).AnalyzeAsync(files);
    Check(real.Files.Count == files.Count && real.Files.All(f => f.IsOk) && real.Restarts == 0 && real.Engine?.Ocp == "8.0.1.0.0",
        $"päris töötaja: {files.Count} sünteetilist faili, kõik korras, OCP {real.Engine?.Ocp}, {real.Elapsed.TotalSeconds:0.0} s ({real.Files.Count(f => f.IsOk)} korras, {real.Restarts} taaskäivitust; {string.Join(", ", real.Files.Where(f => !f.IsOk).Take(3).Select(f => f.Status + " " + f.Detail))})");
    var stale = new List<string>();
    foreach (var f in real.Files)
    {
        string name = Path.GetFileNameWithoutExtension(f.Path);
        var expected = StepJson.Deserialize<StepFileResult>(Golden(name))!;
        var got = f.Result!;
        bool same = got.Parts.Count == expected.Parts.Count && got.Occurrences == expected.Occurrences;
        for (int i = 0; same && i < got.Parts.Count; i++)
        {
            var a = got.Parts[i];
            var b = expected.Parts[i];
            same = a.Name == b.Name && a.Class == b.Class && a.Subtype == b.Subtype && a.Instances == b.Instances && Math.Abs((a.ThicknessMm ?? 0) - (b.ThicknessMm ?? 0)) < 1e-3
                   && a.ShapeKey == b.ShapeKey && a.MirrorOfKey == b.MirrorOfKey && a.Flags.SequenceEqual(b.Flags) && a.Contours.Count == b.Contours.Count
                   && (a.Stats == null) == (b.Stats == null) && (a.Stats == null || Math.Abs(a.Stats.AreaNetMm2 - b.Stats!.AreaNetMm2) < 1e-3 && Math.Abs(a.Stats.CutLengthMm - b.Stats.CutLengthMm) < 1e-3
                       && a.Stats.HoleCount == b.Stats.HoleCount)
                   // the coordinates of every point, not only their number: a mirrored profile (the viewing side) has the same counts and areas
                   && a.Contours.Zip(b.Contours).All(c => c.First.Outer == c.Second.Outer && c.First.Points.Count == c.Second.Points.Count
                       && c.First.Points.Zip(c.Second.Points).All(q => Math.Abs(q.First.X - q.Second.X) < 1e-3 && Math.Abs(q.First.Y - q.Second.Y) < 1e-3))
                   && a.Features.Select(f => f.Type + "/" + f.Side).SequenceEqual(b.Features.Select(f => f.Type + "/" + f.Side));
        }
        if (!same) stale.Add(name);
    }
    Check(stale.Count == 0, "päris töötaja: tulemus ühtib tests\\Step.Import\\Golden failidega (kuldfailid on värsked)" + (stale.Count > 0 ? " – iganenud: " + string.Join(", ", stale) + " (käivita tests\\step_import\\make_golden.py)" : ""));

    var start = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
    foreach (string arg in new[] { "-m", "unittest", "discover", "-s", Path.Combine("tests", "step_import") }) start.ArgumentList.Add(arg);
    start.Environment["PYTHONUTF8"] = "1";
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEndAsync();
    var errors = process.StandardError.ReadToEndAsync();
    if (!process.WaitForExit(300_000)) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
    string text = (await output) + (await errors);
    Check(process.HasExited && process.ExitCode == 0 && !text.Contains("skipped"), "Python: tests\\step_import unittest läbib (" + text.Trim().Split('\n').LastOrDefault()?.Trim() + ")");
}

static string FindUp(string start, string relative)
{
    for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, relative))) return dir.FullName;
    return "";
}

static async Task<(int Code, string Output)> RunCmd(string directory, params string[] arguments)
{
    // Windows style quoting for cmd /s /c "…": the whole line in one more pair of quotes (ArgumentList would escape the inner quotes with a backslash)
    var start = new ProcessStartInfo("cmd.exe")
    {
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = directory,
        Arguments = "/d /s /c \"\"" + Path.Combine(directory, "Setup-Import.cmd") + "\" " + string.Join(' ', arguments.Select(a => "\"" + a + "\"")) + "\"",
    };
    start.Environment["LOCALAPPDATA"] = Path.Combine(directory, "localappdata");         // ei puutu kasutaja impordikeskkonda
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEndAsync();
    var errors = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    return (process.ExitCode, (await output) + (await errors));
}

static bool Throws<T>(Action action) where T : Exception
{
    try { action(); return false; }
    catch (T) { return true; }
}

static string Placeholders(string text) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).OrderBy(v => v, StringComparer.Ordinal));

static double NestGeometryArea(Part part) => FinestSteelCalculator.Core.Geometry.NestGeometry.NetArea(part);

sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) { lock (this) handler(value); }
}
