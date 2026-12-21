// Kasutus: dotnet run -c Release --project tests/Nesting.Benchmark -- [ps|legacy] [ajalimiit_s]
//          ... -- anytime <s> | ui <s> [mix|flanges] [full|auto] [stopp_s] | validate [detailide_arv]
using System.Diagnostics;
using System.Globalization;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;
using FinestSteelCalculator.Core.Geometry;

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
string engine = args.Length > 0 ? args[0] : "ps";
int limit = args.Length > 1 ? int.Parse(args[1]) : 240;

List<Point2D> Circle(double cx, double cy, double r) { var l = new List<Point2D>(); for (int i = 0; i < 72; i++) { double a = i * 5 * Math.PI / 180; l.Add(new(cx + r * Math.Cos(a), cy + r * Math.Sin(a))); } return l; }
Part Plate(int q) { var p = new Part { Name = "plate", WidthMm = 200, HeightMm = 100, Quantity = q, MaterialKey = "S355", ThicknessMm = 3, PerimeterMm = 600 };
    p.Outlines = new() { new() { new(0, 0), new(200, 0), new(200, 100), new(0, 100) } };
    foreach (var x in new[] { 25, 100, 175 }) foreach (var y in new[] { 25, 75 }) p.Outlines.Add(Circle(x, y, 6)); return p; }
Part L(int q) { var p = new Part { Name = "L", WidthMm = 150, HeightMm = 150, Quantity = q, MaterialKey = "S355", ThicknessMm = 3, PerimeterMm = 600 };
    p.Outlines = new() { new() { new(0, 0), new(150, 0), new(150, 40), new(40, 40), new(40, 150), new(0, 150) } }; return p; }
Part Disc(int q) { var p = new Part { Name = "disc", WidthMm = 120, HeightMm = 120, Quantity = q, MaterialKey = "S355", ThicknessMm = 3, PerimeterMm = 377 };
    p.Outlines = new() { Circle(60, 60, 60), Circle(60, 60, 20) }; return p; }
Part Tri(int q) { var p = new Part { Name = "tri", WidthMm = 300, HeightMm = 120, Quantity = q, MaterialKey = "S355", ThicknessMm = 3, PerimeterMm = 750 };
    p.Outlines = new() { new() { new(0, 0), new(300, 0), new(60, 120) } }; return p; }
// Toothed wheel: 110 teeth x 4 = 440 outer vertices plus a 72-vertex bore (512 vertices).
Part Gear(int q) { const double r = 150, depth = 8; const int teeth = 110; var o = new List<Point2D>();
    for (int t = 0; t < teeth; t++) foreach (var (f, rr) in new[] { (0.0, r - depth), (0.25, r), (0.5, r), (0.75, r - depth) })
        { double a = (t + f) * 2 * Math.PI / teeth; o.Add(new(r + rr * Math.Cos(a), r + rr * Math.Sin(a))); }
    return new Part { Name = "gear", WidthMm = 2 * r, HeightMm = 2 * r, Quantity = q, MaterialKey = "S355", ThicknessMm = 3, Outlines = new() { o, Circle(r, r, 40) } }; }
// Flange: outer circle, bore and 8 bolt holes, 72 vertices each (720 vertices).
Part Flange(double R, int q) { var p = new Part { Name = $"flange{R:0}", WidthMm = 2 * R, HeightMm = 2 * R, Quantity = q, MaterialKey = "S355", ThicknessMm = 3 };
    p.Outlines = new() { Circle(R, R, R), Circle(R, R, R * 0.5) };
    for (int k = 0; k < 8; k++) { double a = k * Math.PI / 4; p.Outlines.Add(Circle(R + R * 0.75 * Math.Cos(a), R + R * 0.75 * Math.Sin(a), 8)); } return p; }

INestingService svc = engine == "legacy" ? new NestingService() : new PackingSolverNestingService(exePath: PackingSolverNestingService.FindExe()
    ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName)));
if (svc is PackingSolverNestingService ps) Console.WriteLine($"engine=packingsolver exe={ps.ExePath}"); else Console.WriteLine("engine=legacy");

bool sizeArgs = engine is "ps" or "legacy";
double sw0 = sizeArgs && args.Length > 2 ? double.Parse(args[2]) : 3000, sh0 = sizeArgs && args.Length > 3 ? double.Parse(args[3]) : 1500;
if (engine is "ps" or "legacy")
foreach (var (n, rot, holes) in new[] { (5, 45, true), (10, 45, true), (20, 45, true), (10, 90, true), (10, 45, false), (10, 1, true), (40, 1, true), (100, 1, true) })
{
    var parts = new[] { Plate(n), L(n), Disc(n), Tri(n) };
    int total = parts.Sum(p => p.Quantity);
    var sw = Stopwatch.StartNew();
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(limit));
    try
    {
        var r = await svc.BuildNestAsync(parts, sw0, sh0, 5, 5, cts.Token, rot, true, holes);
        int produced = r.Sum(s => s.ProducedPartCount);
        double util = r.Sum(s => s.UsedArea * s.RepeatCount) / r.Sum(s => s.Width * s.Height * s.RepeatCount) * 100;
        Console.WriteLine($"total={total,4} rot={rot,2} holes={holes,-5} -> {sw.Elapsed.TotalSeconds,7:0.00}s sheets={r.Sum(s => s.RepeatCount)} placed={produced}/{total} util={util:0.0}%");
    }
    catch (OperationCanceledException) { Console.WriteLine($"total={total,4} rot={rot,2} holes={holes,-5} -> TIMEOUT >{limit}s"); }
    catch (Exception ex) { Console.WriteLine($"total={total,4} rot={rot,2} holes={holes,-5} -> ERROR {ex.GetType().Name}: {ex.Message}"); }
}

// Anytime timeline: dotnet run -c Release --project tests/Nesting.Benchmark -- anytime <seconds>
if (engine == "anytime" && svc is PackingSolverNestingService anytimeSvc)
{
    var mix = new[] { Tri(300), L(300), Plate(150), Disc(150) };
    var req = new NestRequest(mix, new[] { (3000.0, 1500.0, "3000x1500") }, new NestRules(5, 5, true, true), 1, limit, UseFullTime: true);
    var t0 = Stopwatch.StartNew();
    var outcome = await anytimeSvc.NestAsync(req, new Timeline(p =>
        Console.WriteLine($"  t={p.Elapsed.TotalSeconds,6:0.0}s placed={p.PlacedCount}/{p.RequiredCount} sheets={p.Sheets.Sum(s => s.RepeatCount)} area={p.Sheets.Sum(s => s.Width * s.Height * s.RepeatCount) / 1e6:0.00} m²"
            + (p.LayoutChanged ? "" : $" [{p.Stage}]"))),
        CancellationToken.None, CancellationToken.None);
    Console.WriteLine($"final t={t0.Elapsed.TotalSeconds:0.0}s placed={outcome.Sheets.Sum(s => s.ProducedPartCount)} sheets={outcome.Sheets.Sum(s => s.RepeatCount)} removed={outcome.Removed.Count} stopped={outcome.Stopped} valid={NestValidator.Validate(outcome.Sheets, req.Rules).Count == 0}");
}

// UI thread: NestPage awaits NestAsync from a click handler and creates Progress<T> on the UI thread. UiThread replays
// that with one pumping thread and times every work item on it; the Progress handler itself only prints.
// dotnet run -c Release --project tests/Nesting.Benchmark -- ui <seconds> [mix|flanges] [full|auto] [stop_s after first result]
if (engine == "ui" && svc is PackingSolverNestingService uiSvc)
{
    string load = args.Length > 2 ? args[2] : "mix";
    bool full = !(args.Length > 3 && args[3] == "auto");
    double stopAfter = args.Length > 4 ? double.Parse(args[4], CultureInfo.InvariantCulture) : -1;
    var parts = load == "flanges" ? Enumerable.Range(0, 60).Select(i => Flange(80 + i * 2, 4)).ToArray()
        : new[] { Tri(300), L(300), Plate(150), Disc(150) };
    var req = new NestRequest(parts, new[] { (3000.0, 1500.0, "3000x1500") }, new NestRules(5, 5, true, true), 1, limit, UseFullTime: full);
    using var stopCts = new CancellationTokenSource();
    var t0 = Stopwatch.StartNew();
    double first = -1, stopAt = -1;
    stopCts.Token.Register(() => stopAt = t0.Elapsed.TotalSeconds);
    NestOutcome? outcome = null;
    var ui = new UiThread();
    ui.Run(async () =>
    {
        var progress = new Progress<NestProgress>(p =>
        {
            if (first < 0) { first = t0.Elapsed.TotalSeconds; if (stopAfter >= 0) stopCts.CancelAfter(TimeSpan.FromSeconds(stopAfter)); }
            Console.WriteLine($"  t={t0.Elapsed.TotalSeconds,6:0.00}s placed={p.PlacedCount}/{p.RequiredCount} sheets={p.Sheets.Sum(s => s.RepeatCount)} {p.Stage}");
        });
        outcome = await uiSvc.NestAsync(req, progress, stopCts.Token, CancellationToken.None);
    });
    double end = t0.Elapsed.TotalSeconds;
    Console.WriteLine($"load={load} budget={limit}s mode={(full ? "full" : "auto")} first_validated={first:0.00}s total={end:0.00}s"
        + (stopAt >= 0 ? $" stop_at={stopAt:0.00}s stop_latency={end - stopAt:0.00}s" : "")
        + $" placed={outcome!.Sheets.Sum(s => s.ProducedPartCount)}/{parts.Sum(p => p.Quantity)} sheets={outcome.Sheets.Sum(s => s.RepeatCount)} stopped={outcome.Stopped}");
    Console.WriteLine($"UI thread: work items={ui.Items} busy={ui.Busy.TotalMilliseconds:0} ms longest={ui.Longest.TotalMilliseconds:0} ms blocks>=50ms={ui.Over50}");
}

// Collision check cost: dotnet run -c Release --project tests/Nesting.Benchmark -- validate [parts per layout]
if (engine == "validate")
{
    int count = args.Length > 1 ? int.Parse(args[1]) : 300;
    var rules = new NestRules(5, 5, true, true);
    double Ms(Action a) { a(); var sw = Stopwatch.StartNew(); int n = 0; do { a(); n++; } while (sw.ElapsedMilliseconds < 500 && n < 1000); return sw.Elapsed.TotalMilliseconds / n; }
    double diag = (300 + 5 + 0.5) / Math.Sqrt(2);
    foreach (var (name, proto, dx) in new[] { ("gear-gear", Gear(1), diag), ("flange-flange", Flange(150, 1), diag), ("disc-disc", Disc(1), (120 + 5.5) / Math.Sqrt(2)) })
    {
        var s = NestGeometry.Build(proto, 0, true, true);
        bool hit = NestGeometry.Conflicts(s, 0, 0, s, dx, dx, 4.99);
        long before = GC.GetAllocatedBytesForCurrentThread();
        NestGeometry.Conflicts(s, 0, 0, s, dx, dx, 4.99);
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"pair {name,-14} diagonal, boxes overlap, free: conflict={hit} {Ms(() => NestGeometry.Conflicts(s, 0, 0, s, dx, dx, 4.99)) * 1000,10:0.0} us/call alloc={alloc / 1024.0:0.0} KB/call");
    }
    foreach (var (name, proto, cellW, cellH, hex) in new (string, Part, double, double, bool)[]
    {
        ("gear 512v hex", Gear(1), 305.5, 305.5 * Math.Sqrt(3) / 2, true),
        ("flange 720v hex", Flange(150, 1), 305.5, 305.5 * Math.Sqrt(3) / 2, true),
        ("plate 436v grid", Plate(1), 205.5, 105.5, false),
        ("disc 144v hex", Disc(1), 125.5, 125.5 * Math.Sqrt(3) / 2, true),
    })
    {
        var sheets = new List<NestSheet>();
        for (int placed = 0; placed < count;)
        {
            var sheet = new NestSheet { Width = 3000, Height = 1500, Index = sheets.Count }; sheets.Add(sheet);
            int row = 0;
            for (double y = 5; y + proto.HeightMm <= 1495 && placed < count; y += cellH, row++)
                for (double x = 5 + (hex && row % 2 == 1 ? cellW / 2 : 0); x + proto.WidthMm <= 2995 && placed < count; x += cellW, placed++)
                {
                    var pp = new PlacedPart { Part = proto, X = x, Y = y };
                    PartPlacement.Apply(pp, 0, false, false);
                    sheet.PlacedParts.Add(pp);
                }
        }
        int violations = NestValidator.Validate(sheets, rules).Count;
        Console.WriteLine($"layout {name,-16} parts={count} sheets={sheets.Count} violations={violations} Validate={Ms(() => NestValidator.Validate(sheets, rules)),9:0.0} ms");
    }
}

sealed class Timeline(Action<NestProgress> a) : IProgress<NestProgress> { public void Report(NestProgress p) => a(p); }

/// <summary>Single-threaded message pump standing in for the WPF dispatcher; times every posted work item.</summary>
sealed class UiThread : SynchronizationContext
{
    private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
    public int Items, Over50;
    public TimeSpan Busy, Longest;
    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));
    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();
    public void Run(Func<Task> body)
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try
        {
            var task = Timed(body);
            task.ContinueWith(_ => _queue.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in _queue.GetConsumingEnumerable()) Timed(() => { callback(state); return Task.CompletedTask; });
            task.GetAwaiter().GetResult();
        }
        finally { SetSynchronizationContext(previous); }
    }
    private Task Timed(Func<Task> work)
    {
        var sw = Stopwatch.StartNew();
        var task = work();
        sw.Stop();
        Items++; Busy += sw.Elapsed;
        if (sw.Elapsed > Longest) Longest = sw.Elapsed;
        if (sw.ElapsedMilliseconds >= 50) Over50++;
        return task;
    }
}
