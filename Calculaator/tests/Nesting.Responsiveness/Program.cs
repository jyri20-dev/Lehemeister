// Nestingu kiirus ja reageerimine: dotnet run -c Release --project tests/Nesting.Responsiveness
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

List<Point2D> Circle(double cx, double cy, double r, int n = 72) => Enumerable.Range(0, n)
    .Select(i => new Point2D(cx + r * Math.Cos(i * 2 * Math.PI / n), cy + r * Math.Sin(i * 2 * Math.PI / n))).ToList();
Part Rect(double w, double h, int qty = 1) => new() { Name = $"rect{w:0}x{h:0}", WidthMm = w, HeightMm = h, Quantity = qty, MaterialKey = "S355", ThicknessMm = 3 };
Part FromRings(string name, int qty, params List<Point2D>[] rings)
{
    var all = rings.SelectMany(r => r).ToList();
    return new Part { Name = name, Quantity = qty, MaterialKey = "S355", ThicknessMm = 3, Outlines = rings.ToList(),
        WidthMm = all.Max(p => p.X) - all.Min(p => p.X), HeightMm = all.Max(p => p.Y) - all.Min(p => p.Y) };
}
// Toothed wheel: teeth x 4 outer vertices plus a bore.
Part Gear(int teeth, int boreVerts, double r = 150, double depth = 8)
{
    var o = new List<Point2D>();
    for (int t = 0; t < teeth; t++) foreach (var (f, rr) in new[] { (0.0, r - depth), (0.25, r), (0.5, r), (0.75, r - depth) })
        { double a = (t + f) * 2 * Math.PI / teeth; o.Add(new(r + rr * Math.Cos(a), r + rr * Math.Sin(a))); }
    return FromRings($"gear{teeth}", 1, o, Circle(r, r, 40, boreVerts));
}
// Flange: outer circle, bore and 8 bolt holes.
Part Flange(double R, int n, int qty = 1)
{
    var rings = new List<List<Point2D>> { Circle(R, R, R, n), Circle(R, R, R * 0.5, n) };
    for (int k = 0; k < 8; k++) rings.Add(Circle(R + R * 0.75 * Math.Cos(k * Math.PI / 4), R + R * 0.75 * Math.Sin(k * Math.PI / 4), 8, n));
    var p = FromRings($"flange{R:0}", qty, rings.ToArray()); return p;
}
// Random star-shaped polygon (simple, concave), optionally with a hole and an island inside the hole.
Part Star(Random rnd, bool hole)
{
    int n = rnd.Next(5, 40); double r0 = 20 + rnd.NextDouble() * 80;
    var o = Enumerable.Range(0, n).Select(i => { double a = i * 2 * Math.PI / n, r = r0 * (0.45 + 0.55 * rnd.NextDouble());
        return new Point2D(r0 + r * Math.Cos(a), r0 + r * Math.Sin(a)); }).ToList();
    if (!hole) return FromRings("star", 1, o);
    return FromRings("star", 1, o, Circle(r0, r0, r0 * 0.3, rnd.Next(6, 30)), Circle(r0, r0, r0 * 0.1, 8));
}
Part L() => FromRings("L", 1, new List<Point2D> { new(0, 0), new(150, 0), new(150, 40), new(40, 40), new(40, 150), new(0, 150) });
Part Tri() => FromRings("tri", 1, new List<Point2D> { new(0, 0), new(300, 0), new(60, 120) });
Part Disc(int n) => FromRings("disc", 1, Circle(60, 60, 60, n), Circle(60, 60, 20, n));

// ── PERF-1: pruned, allocation-free Conflicts = the old all-pairs predicate ───────────────────────
var rnd = new Random(20260919);
var shapes = new List<NestGeometry.Shape>();
foreach (var part in new[] { Gear(30, 24), Flange(90, 24), Disc(36), L(), Tri(), Rect(80, 30), Rect(10, 200) })
    foreach (var angle in new[] { 0.0, 90, 45, rnd.Next(360), rnd.NextDouble() * 360 })
        foreach (var holes in new[] { true, false })
            shapes.Add(NestGeometry.Build(part, angle, true, holes, mirrorX: rnd.Next(2) == 0));
for (int k = 0; k < 40; k++) shapes.Add(NestGeometry.Build(Star(rnd, k % 2 == 0), rnd.NextDouble() * 360, true, k % 3 != 0));
shapes.Add(NestGeometry.Build(FromRings("two", 1, new() { new(0, 0), new(10, 0), new(10, 10), new(0, 10) }, new() { new(20, 0), new(30, 0), new(30, 10), new(20, 10) }), 0));

int pairs = 0, mismatches = 0, conflicts = 0;
var firstMismatch = "";
void Compare(NestGeometry.Shape a, double ax, double ay, NestGeometry.Shape b, double bx, double by, double gap)
{
    bool oldResult = ReferenceGeometry.Conflicts(a, ax, ay, b, bx, by, gap), newResult = NestGeometry.Conflicts(a, ax, ay, b, bx, by, gap);
    pairs++; if (oldResult) conflicts++;
    if (oldResult != newResult && mismatches++ == 0) firstMismatch = $"a={a.Width:0.###}x{a.Height:0.###} at ({ax},{ay}) b={b.Width:0.###}x{b.Height:0.###} at ({bx},{by}) gap={gap} old={oldResult}";
}
double[] gaps = { 0, 0.5, 1, 5, 10 };
// Random placements around each other (boxes mostly overlapping, so the full test runs).
for (int k = 0; k < 30000; k++)
{
    var a = shapes[rnd.Next(shapes.Count)]; var b = shapes[rnd.Next(shapes.Count)];
    double gap = k % 2 == 0 ? gaps[rnd.Next(gaps.Length)] : rnd.NextDouble() * 10;
    double ax = rnd.NextDouble() * 1000, ay = rnd.NextDouble() * 1000;
    double bx = ax - b.Width - gap - 2 + rnd.NextDouble() * (a.Width + b.Width + 2 * gap + 4);
    double by = ay - b.Height - gap - 2 + rnd.NextDouble() * (a.Height + b.Height + 2 * gap + 4);
    Compare(a, ax, ay, b, bx, by, gap);
}
// Boundary cases: box edges exactly at the gap and a hair either side of it, all angles of approach.
foreach (var gap in gaps)
    foreach (var delta in new[] { -1e-5, -1e-7, -1e-9, 0, 1e-9, 1e-7, 1e-5 })
        for (int k = 0; k < 60; k++)
        {
            var a = shapes[rnd.Next(shapes.Count)]; var b = shapes[rnd.Next(shapes.Count)];
            double ax = 100 + rnd.NextDouble() * 500, ay = 100 + rnd.NextDouble() * 500, slide = rnd.NextDouble() * (a.Height + b.Height) - b.Height;
            Compare(a, ax, ay, b, ax + a.Width + gap + delta, ay + slide, gap);
            Compare(a, ax, ay, b, ax + slide, ay + a.Height + gap + delta, gap);
            Compare(a, ax, ay, b, ax - b.Width - gap - delta, ay + slide, gap);
        }
// Containment: small shapes inside bigger ones and inside their holes (holes open and closed).
var ringPart = FromRings("ring", 1, new() { new(0, 0), new(100, 0), new(100, 100), new(0, 100) }, new() { new(20, 20), new(80, 20), new(80, 80), new(20, 80) });
foreach (var holes in new[] { true, false })
    for (int k = 0; k < 400; k++)
    {
        var big = NestGeometry.Build(ringPart, 0, true, holes); var small = shapes[rnd.Next(shapes.Count)];
        if (small.Width > 60 || small.Height > 60) small = NestGeometry.Build(Rect(5 + rnd.NextDouble() * 50, 5 + rnd.NextDouble() * 50), rnd.Next(360));
        Compare(big, 0, 0, small, rnd.NextDouble() * (100 - small.Width), rnd.NextDouble() * (100 - small.Height), rnd.NextDouble() * 3);
    }
// Full-resolution parts from the review (gear 512 vertices, flange 720 vertices), fewer pairs: the old check is slow.
var gearFull = NestGeometry.Build(Gear(110, 72), 0, true, true); var flangeFull = NestGeometry.Build(Flange(150, 72), 0, true, true);
for (int k = 0; k < 60; k++)
{
    var a = k % 2 == 0 ? gearFull : flangeFull; var b = k % 3 == 0 ? gearFull : flangeFull; double gap = rnd.NextDouble() * 10;
    double d = (300 + gap) / Math.Sqrt(2) + rnd.NextDouble() * 2 - 1;
    Compare(a, 0, 0, b, d, d, gap);
}
Console.WriteLine($"differential: {pairs} pairs, {conflicts} conflicts, {mismatches} mismatches {firstMismatch}");
Check(mismatches == 0 && conflicts > pairs / 10 && conflicts < pairs * 9 / 10, $"pruned Conflicts gives the same answer as the all-pairs check ({pairs} pairs)");

// Timing and allocations on pairs whose boxes overlap but whose parts do not touch (the expensive case).
double Us(Action a) { a(); var sw = Stopwatch.StartNew(); int n = 0; do { a(); n++; } while (sw.ElapsedMilliseconds < 300); return sw.Elapsed.TotalMilliseconds * 1000 / n; }
double diag = (300 + 5.5) / Math.Sqrt(2);
foreach (var (name, s) in new[] { ("gear 512v", gearFull), ("flange 720v", flangeFull) })
{
    double tOld = Us(() => ReferenceGeometry.Conflicts(s, 0, 0, s, diag, diag, 4.99)), tNew = Us(() => NestGeometry.Conflicts(s, 0, 0, s, diag, diag, 4.99));
    Console.WriteLine($"  {name}: old {tOld:0.0} us, new {tNew:0.0} us, x{tOld / tNew:0}");
    Check(!NestGeometry.Conflicts(s, 0, 0, s, diag, diag, 4.99) && tOld / tNew > 50, $"{name} neighbour check at least 50x faster");
}
long allocated = GC.GetAllocatedBytesForCurrentThread();
for (int k = 0; k < 1000; k++) NestGeometry.Conflicts(gearFull, 0, 0, gearFull, diag, diag, 4.99);
allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
Check(allocated < 1024, $"Conflicts allocates nothing per call ({allocated} bytes for 1000 calls)");

// The validator on a whole layout: same TooClose pairs as the old predicate, and fast.
var rules = new NestRules(5, 5, true, true);
var disc = Disc(72); var discSheet = new NestSheet { Width = 3000, Height = 1500 };
for (int row = 0, placed = 0; row < 8; row++)
    for (int col = 0; col < 20 && placed < 150; col++, placed++)
    {
        var pp = new PlacedPart { Part = disc, X = 5 + col * 125.5 + (row % 2) * 62.75 + rnd.NextDouble() * 1.5 - 0.75, Y = 5 + row * 108.7 + rnd.NextDouble() * 1.5 - 0.75 };
        PartPlacement.Apply(pp, 0, false, false); discSheet.PlacedParts.Add(pp);
    }
int oldPairs = 0;
var ordered = discSheet.PlacedParts.OrderBy(p => p.X).ToList();
for (int i = 0; i < ordered.Count; i++)
    for (int j = i + 1; j < ordered.Count; j++)
        if (ReferenceGeometry.Conflicts(rules.ShapeOf(ordered[i]), ordered[i].X, ordered[i].Y, rules.ShapeOf(ordered[j]), ordered[j].X, ordered[j].Y, rules.Gap - rules.ToleranceMm)) oldPairs++;
var tooClose = NestValidator.ValidateSheet(discSheet, 0, rules).Count(v => v.Kind == NestViolationKind.TooClose);
Check(tooClose == oldPairs && oldPairs > 0, $"validator finds the same {oldPairs} too-close pairs as the old check");
var gearPart = Gear(110, 72); var gearSheets = new List<NestSheet>();
for (int placed = 0; placed < 300;)
{
    var sheet = new NestSheet { Width = 3000, Height = 1500 }; gearSheets.Add(sheet);
    for (int row = 0; 5 + row * 264.6 + 300 <= 1495 && placed < 300; row++)
        for (double x = 5 + (row % 2) * 152.75; x + 300 <= 2995 && placed < 300; x += 305.5, placed++)
        { var pp = new PlacedPart { Part = gearPart, X = x, Y = 5 + row * 264.6 }; PartPlacement.Apply(pp, 0, false, false); sheet.PlacedParts.Add(pp); }
}
var swValidate = Stopwatch.StartNew();
int gearViolations = NestValidator.Validate(gearSheets, rules).Count;
Check(gearViolations == 0 && swValidate.Elapsed.TotalSeconds < 2, $"300 hex-packed gears validated in {swValidate.Elapsed.TotalMilliseconds:0} ms (46 s before)");
Console.WriteLine($"Conflicts: {passed} checks passed.");

// ── PERF-2 / ARCH-8: nothing heavy on the caller's (UI) thread, Stop is prompt ────────────────────
string psExe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../engines/packingsolver", PackingSolverNestingService.ExeName));
if (!File.Exists(psExe)) throw new Exception("FAIL: solver missing at " + psExe);
var ps = new PackingSolverNestingService(exePath: psExe);
var sheet3000 = new[] { (3000.0, 1500.0, "3000x1500") };

// Solver certificates hold every placed outline (tens of MB); the streaming reader skips them, gives the same
// placements as the old JsonDocument reading and notices a stop request while reading.
{
    var plate = FromRings("plate", 150, new[] { new List<Point2D> { new(0, 0), new(200, 0), new(200, 100), new(0, 100) } }
        .Concat(new[] { 25, 100, 175 }.SelectMany(x => new[] { 25, 75 }.Select(y => Circle(x, y, 6)))).ToArray());
    var certParts = new[] { Tri(), L(), plate, Disc(72) };
    certParts[0].Quantity = 300; certParts[1].Quantity = 300; certParts[3].Quantity = 150;
    var certItems = certParts.Select((p, i) => new PackingSolverNestingService.ItemType(p, NestGeometry.Build(p, 0, true, true).Rings,
        i == 1 ? new[] { 0, 90, 180, 270 } : new[] { 0, 27, 90, 180 }, Mirror: i == 0)).ToList();
    string dir = Path.Combine(Path.GetTempPath(), "FinestSteelNestTest", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        string input = Path.Combine(dir, "input.json"), cert = Path.Combine(dir, "solution.json");
        File.WriteAllText(input, PackingSolverNestingService.BuildInstanceJson(certItems, sheet3000, 5, 5, certItems.Sum(i => i.Part.Quantity)));
        var start = new ProcessStartInfo(psExe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-i", input, "-c", cert, "-t", "3", "-v", "0" }) start.ArgumentList.Add(arg);
        using (var solver = Process.Start(start)!) solver.WaitForExit();
        var bytes = File.ReadAllBytes(cert);
        var index = certItems.Select((it, i) => (it.Part.Id, i)).ToDictionary(t => t.Id, t => t.i);
        bool Same(List<NestSheet> streamed, List<ReferenceCertificate.Sheet> reference) => streamed.Count == reference.Count
            && streamed.Zip(reference).All(z => z.First.Width == z.Second.Width
            && z.First.Height == z.Second.Height && z.First.RepeatCount == z.Second.Copies && z.First.PlacedParts.Count == z.Second.Parts.Count
            && z.First.PlacedParts.Zip(z.Second.Parts).All(q => index[q.First.Part.Id] == q.Second.Item && q.First.X == q.Second.X
                && q.First.Y == q.Second.Y && q.First.AngleDegrees == q.Second.Angle && q.First.MirrorX == q.Second.Mirror));
        // Timed from the file, as the service reads it: old = text + JsonDocument, new = bytes + streaming (after one warm-up each).
        List<NestSheet> ReadNew() => PackingSolverNestingService.ReadCertificate(File.ReadAllBytes(cert), certItems, sheet3000, CancellationToken.None);
        List<ReferenceCertificate.Sheet> ReadOld() => ReferenceCertificate.Read(File.ReadAllText(cert), certItems, sheet3000);
        ReadNew(); ReadOld();
        var sw = Stopwatch.StartNew();
        var streamed = ReadNew();
        double tNew = sw.Elapsed.TotalMilliseconds; sw.Restart();
        var reference = ReadOld();
        double tOld = sw.Elapsed.TotalMilliseconds;
        int placements = reference.Sum(s => s.Parts.Count);
        Console.WriteLine($"  certificate {bytes.Length / 1e6:0.0} MB, {placements} placements: text + JsonDocument {tOld:0} ms, streamed {tNew:0} ms");
        Check(Same(streamed, reference) && placements > 0, "streamed certificate gives the same placements as JsonDocument");
        // Property order, mirrored items, repeated sheets and unknown nested fields.
        string small = """{"other":[1,{"a":null}],"bins":[{"items":[{"item_shapes":[{"shape":[{"type":"LineSegment","xs":1,"ys":2}]}],"mirror":true,"y":200.25,"x":500.5,"id":1,"angle":90.0},{"id":0,"angle":27,"x":10,"y":10,"mirror":false,"extra":{"b":[1,2,3]}}],"shape":[{"type":"LineSegment"}],"id":0,"copies":3}]}""";
        Check(Same(PackingSolverNestingService.ReadCertificate(Encoding.UTF8.GetBytes(small), certItems, sheet3000, CancellationToken.None),
            ReferenceCertificate.Read(small, certItems, sheet3000)), "streamed reader handles mirror, copies, field order and unknown fields");
        Check(tNew < tOld, $"streamed certificate reading is not slower ({tOld / tNew:0.0}x)");
        try { PackingSolverNestingService.ReadCertificate(bytes.AsSpan(0, bytes.Length / 2), certItems, sheet3000, CancellationToken.None); Check(false, "half-written certificate rejected"); }
        catch (JsonException) { Check(true, "half-written certificate rejected"); }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { PackingSolverNestingService.ReadCertificate(bytes, certItems, sheet3000, cancelled.Token); Check(false, "stop interrupts certificate reading"); }
        catch (OperationCanceledException) { Check(true, "stop interrupts certificate reading"); }

        // A stop from another thread while a large layout (3000 hex-packed gears) is being checked ends the check at
        // once, and only a completed check marks the certificate as read: the next call checks the same one again.
        var gear = Gear(110, 72);
        var json = new StringBuilder("{\"bins\":[");
        for (int count = 0; count < 3000;)
        {
            json.Append(count == 0 ? "{\"id\":0,\"items\":[" : ",{\"id\":0,\"items\":[");
            for (int row = 0, onSheet = 0; 5 + row * 264.6 + 300 <= 1495 && count < 3000; row++)
                for (double x = 5 + (row % 2) * 152.75; x + 300 <= 2995 && count < 3000; x += 305.5, count++, onSheet++)
                    json.Append(FormattableString.Invariant($"{(onSheet == 0 ? "" : ",")}{{\"id\":0,\"angle\":0,\"x\":{x},\"y\":{5 + row * 264.6}}}"));
            json.Append("]}");
        }
        string gearCert = Path.Combine(dir, "gears.json");
        File.WriteAllText(gearCert, json.Append("]}").ToString());
        var gearReader = new PackingSolverNestingService.CertificateReader(gearCert,
            new() { new(gear, NestGeometry.Build(gear, 0, true, true).Rings, new[] { 0 }, false) }, sheet3000, new NestRules(5, 5, true, true));
        using var stopSoon = new CancellationTokenSource();
        var swCheck = Stopwatch.StartNew();
        stopSoon.CancelAfter(50);
        double stoppedAt = -1;
        // "final": read at once. A poll in a running job first waits until the file has stopped changing (below).
        try { gearReader.TryRead(stopSoon.Token, final: true); } catch (OperationCanceledException) { stoppedAt = swCheck.Elapsed.TotalMilliseconds; }
        swCheck.Restart();
        var checkedLayout = gearReader.TryRead(CancellationToken.None, final: true);
        double fullCheck = swCheck.Elapsed.TotalMilliseconds;
        Console.WriteLine($"  3000 gears: stop 50 ms into the check returned at {stoppedAt:0} ms, full check {fullCheck:0} ms");
        Check(stoppedAt > 0 && stoppedAt < 500 && fullCheck > 2 * stoppedAt, $"stop from another thread ends the check of a large layout at once ({stoppedAt:0} ms)");
        Check(checkedLayout != null && checkedLayout.Sheets.Sum(s => s.PlacedParts.Count) == 3000 && checkedLayout.Removed.Count == 0,
            "a stopped check leaves the certificate unread, so the next call checks it again in full");
        Check(gearReader.TryRead(CancellationToken.None) == null && gearReader.State == PackingSolverNestingService.CertificateState.Read,
            "a completed check marks the certificate as read");
        // While a job runs, a version is read only when it has stopped changing: a small one (written in milliseconds) after
        // a moment, a large one (the solver takes seconds to write it) since the previous poll. The solver's "null"
        // placeholder is not read at all.
        var smallPoll = new PackingSolverNestingService.CertificateReader(gearCert,
            new() { new(gear, NestGeometry.Build(gear, 0, true, true).Rings, new[] { 0 }, false) }, sheet3000, new NestRules(5, 5, true, true));
        Check(smallPoll.TryRead(CancellationToken.None) is { } quick && quick.Sheets.Sum(s => s.PlacedParts.Count) == 3000,
            $"a small certificate ({new FileInfo(gearCert).Length / 1024} kB) that has settled is read at the first poll");
        var polled = new PackingSolverNestingService.CertificateReader(cert, certItems, sheet3000, new NestRules(5, 5, true, true));
        Check(polled.TryRead(CancellationToken.None) == null && polled.State == PackingSolverNestingService.CertificateState.Changing,
            $"first sight of a large certificate ({bytes.Length / 1e6:0.0} MB): not read yet, it may still be growing");
        Check(polled.TryRead(CancellationToken.None) is { } settled && settled.Sheets.Sum(s => s.PlacedParts.Count) + settled.Removed.Count == placements
            && polled.State == PackingSolverNestingService.CertificateState.Read, "unchanged at the next poll: read and checked");
        File.AppendAllText(cert, " ");
        Check(polled.TryRead(CancellationToken.None) == null && polled.State == PackingSolverNestingService.CertificateState.Changing,
            "a certificate that changed again waits for the next poll");
        string nullCert = Path.Combine(dir, "null.json");
        File.WriteAllText(nullCert, "null\r\n");
        var placeholder = new PackingSolverNestingService.CertificateReader(nullCert,
            new() { new(gear, NestGeometry.Build(gear, 0, true, true).Rings, new[] { 0 }, false) }, sheet3000, new NestRules(5, 5, true, true));
        Check(placeholder.TryRead(CancellationToken.None) == null && placeholder.TryRead(CancellationToken.None, final: true) == null
            && placeholder.State == PackingSolverNestingService.CertificateState.Placeholder, "the solver's \"null\" placeholder is recognised without parsing it");
        File.WriteAllText(nullCert, json.ToString()[..(json.Length / 2)]);
        Check(placeholder.TryRead(CancellationToken.None, final: true) == null && placeholder.State == PackingSolverNestingService.CertificateState.Unreadable
            && placeholder.Problem.Length > 0, $"a certificate cut off in the middle is reported as unreadable ({placeholder.Problem})");
    }
    finally { Directory.Delete(dir, true); }
}

var tri = Tri(); tri.Quantity = 250; var el = L(); el.Quantity = 250;
var mixRequest = new NestRequest(new[] { tri, el }, sheet3000, rules, 1, 6, UseFullTime: true);
var ui = new UiThread();
int uiThreadId = -1, reportsOnUi = 0, reportsElsewhere = 0, workerReports = 0, workerOnUi = 0;
NestOutcome? mixOutcome = null;
ui.Run(async () =>
{
    uiThreadId = Environment.CurrentManagedThreadId;
    var progress = new Progress<NestProgress>(_ => { if (Environment.CurrentManagedThreadId == uiThreadId) reportsOnUi++; else reportsElsewhere++; });
    var both = new Tee(progress, _ => { workerReports++; if (Environment.CurrentManagedThreadId == uiThreadId) workerOnUi++; });
    mixOutcome = await ps.NestAsync(mixRequest, both, CancellationToken.None, CancellationToken.None);
});
Console.WriteLine($"  UI thread: {ui.Items} work items, busy {ui.Busy.TotalMilliseconds:0} ms, longest {ui.Longest.TotalMilliseconds:0} ms");
Check(workerReports > 0 && workerOnUi == 0, "solver loop reports from a worker thread, not the caller's thread");
Check(reportsOnUi > 0 && reportsElsewhere == 0, "Progress<T> made on the UI thread is handled on the UI thread");
Check(ui.Longest.TotalMilliseconds < 250, $"UI thread never blocked for long (longest {ui.Longest.TotalMilliseconds:0} ms)");
Check(mixOutcome!.Sheets.Count > 0 && NestValidator.Validate(mixOutcome.Sheets, rules).Count == 0, "final layout is valid");

// Heavy parts (720-vertex flanges with holes): the first checked layout comes quickly and Stop ends the run at once.
var flanges = Enumerable.Range(0, 60).Select(i => Flange(80 + i * 2, 72, 4)).ToArray();
using (var stopCts = new CancellationTokenSource())
{
    var sw = Stopwatch.StartNew(); double first = -1, stopAt = -1;
    var progress = new SyncProgress<NestProgress>(p => { if (first < 0) { first = sw.Elapsed.TotalSeconds; stopCts.CancelAfter(500); } });
    stopCts.Token.Register(() => stopAt = sw.Elapsed.TotalSeconds);
    var outcome = await ps.NestAsync(new NestRequest(flanges, sheet3000, rules, 1, 120, UseFullTime: true), progress, stopCts.Token, CancellationToken.None);
    double end = sw.Elapsed.TotalSeconds;
    Console.WriteLine($"  flanges: first checked layout {first:0.0} s, stop at {stopAt:0.0} s, returned {end:0.0} s");
    // 250 s before PERF-2; 9-24 s now depending on machine load (the solver's own first solution dominates).
    Check(first > 0 && first < 60, $"first checked flange layout within 60 s of the 120 s budget ({first:0.0} s)");
    Check(outcome.Stopped && end - stopAt < 3, $"Stop returns within 3 s ({end - stopAt:0.00} s)");
    Check(outcome.Sheets.Count > 0 && NestValidator.Validate(outcome.Sheets, rules).Count == 0, "stopped flange layout is valid");
}
// Stop before anything ran: every quantity is reported, nothing throws.
using (var stopped = new CancellationTokenSource())
{
    stopped.Cancel();
    var steel = Rect(100, 50, 3); var alu = Rect(100, 50, 2); alu.MaterialKey = "AW5754";
    var outcome = await ps.NestAsync(new NestRequest(new[] { steel, alu }, sheet3000, rules, 90, 30), null, stopped.Token, CancellationToken.None);
    Check(outcome.Stopped && outcome.Sheets.Count == 0 && outcome.Skipped.Sum(s => s.Quantity) == 5
        && outcome.Skipped.All(s => s.Reason == NestSkipReason.TimeBudget), "stop before start reports every part as not reached");
}
Console.WriteLine($"Threading: {passed} checks passed.");

// ── PERF-8: groups end early when they cannot or do not improve ───────────────────────────────────
{
    PackingSolverNestingService.ItemType Item(Part p, int qty, bool holes = true)
    { p.Quantity = qty; return new(p, NestGeometry.Build(p, 0, true, holes).Rings, new[] { 0 }, false); }
    var one = new[] { (3000.0, 1500.0, "a") };
    Check(PackingSolverNestingService.SheetAreaLowerBound(new[] { Item(Rect(100, 50), 5) }, one, 5) == 3000 * 1500,
        "area lower bound: five small parts need one sheet");
    // 250 triangles (18000 mm²) + 250 L parts (10400 mm²) = 7.1 m² > one sheet's 2990 x 1490 mm inside the margins.
    Check(PackingSolverNestingService.SheetAreaLowerBound(new[] { Item(Tri(), 250), Item(L(), 250) }, one, 5) == 2 * 3000 * 1500,
        "area lower bound: rounds up to whole sheets");
    // Open holes leave room for other parts, so only the net area counts; closed holes count as filled.
    var framed = FromRings("frame", 1, new() { new(0, 0), new(1000, 0), new(1000, 1000), new(0, 1000) }, new() { new(100, 100), new(900, 100), new(900, 900), new(100, 900) });
    Check(PackingSolverNestingService.SheetAreaLowerBound(new[] { Item(framed, 13) }, one, 5) == 2 * 3000 * 1500
        && PackingSolverNestingService.SheetAreaLowerBound(new[] { Item(framed, 13, holes: false) }, one, 5) == 3 * 3000 * 1500,
        "area lower bound: net area with open holes, filled area with closed holes");
    double twoSizes = PackingSolverNestingService.SheetAreaLowerBound(new[] { Item(Rect(100, 50), 5) }, new[] { (3000.0, 1500.0, "a"), (2000.0, 1000.0, "b") }, 5);
    Check(Math.Abs(twoSizes - 25000 * 3000.0 * 1500 / (2990.0 * 1490)) < 1e-6, "area lower bound: several sheet sizes use the best area ratio");
    // A contour drawn twice (a common DXF artefact) is one shape for the solver, so it counts once; otherwise the bound
    // would end a group that can still save a sheet. Pieces that do not touch, also an island in a hole, all count.
    List<Point2D> Square(double x, double y, double s) => new() { new(x, y), new(x + s, y), new(x + s, y + s), new(x, y + s) };
    var triangle = new List<Point2D> { new(0, 0), new(300, 0), new(60, 120) };
    double Bound(int qty, params List<Point2D>[] rings) => PackingSolverNestingService.SheetAreaLowerBound(new[] { Item(FromRings("b", 1, rings), qty) }, one, 5) / (3000 * 1500);
    Check(Bound(20, Square(0, 0, 700), Square(0, 0, 700)) == 3 && Bound(20, Square(0, 0, 700)) == 3
        && Bound(250, triangle, triangle) == 2 && Bound(250, triangle.Select(p => p with { X = p.X + 0.01 }).ToList(), triangle) == 2,
        "area lower bound: a contour drawn twice counts once (20 squares 700 mm: 3 sheets, 250 triangles: 2)");
    Check(Bound(250, Square(0, 0, 100), Square(200, 0, 100)) == 2 && Bound(7, Square(0, 0, 1000), Square(100, 100, 800), Square(200, 200, 600)) == 2,
        "area lower bound: separate pieces and an island in a hole all count");

    // A one-sheet job ends as soon as its layout is known, even with a 60 s full-time budget.
    var sw = Stopwatch.StartNew();
    var outcome = await new PackingSolverNestingService(exePath: psExe).NestAsync(
        new NestRequest(new[] { Rect(100, 50, 5) }, sheet3000, rules, 90, 60, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
    Check(!outcome.Stopped && outcome.Sheets.Sum(s => s.ProducedPartCount) == 5 && outcome.Sheets.Count == 1 && sw.Elapsed.TotalSeconds < 15,
        $"one-sheet job ends at once ({sw.Elapsed.TotalSeconds:0.0} s of 60 s)");
    // 250 triangles + 250 L parts: two sheets is the area bound, so a 60 s full-time budget is not used up either.
    sw.Restart();
    var twoSheets = await new PackingSolverNestingService(exePath: psExe).NestAsync(
        new NestRequest(new[] { tri, el }, sheet3000, rules, 1, 60, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
    Check(!twoSheets.Stopped && twoSheets.Sheets.Sum(s => s.RepeatCount) == 2 && twoSheets.Sheets.Sum(s => s.ProducedPartCount) == 500 && sw.Elapsed.TotalSeconds < 20,
        $"job that reaches its area bound ends early ({sw.Elapsed.TotalSeconds:0.0} s of 60 s)");
}
{
    // Automatic mode: 400 L parts need more sheets than their area, the solver stops improving and the group ends
    // after the patience instead of using its 60 s budget; the stage text says how long nothing improved.
    var many = L(); many.Quantity = 400;
    var auto = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 60 };
    var seen = new List<NestProgress>();
    var sw = Stopwatch.StartNew();
    var outcome = await auto.NestAsync(new NestRequest(new[] { many }, sheet3000, rules, 90, 120, PatienceSeconds: 3),
        new SyncProgress<NestProgress>(seen.Add), CancellationToken.None, CancellationToken.None);
    var idle = seen.Where(p => !p.LayoutChanged).ToList();
    Console.WriteLine($"  L x400 auto: {sw.Elapsed.TotalSeconds:0.0} s, {outcome.Sheets.Sum(s => s.RepeatCount)} sheets, last stage '{seen.LastOrDefault()?.Stage}'");
    Check(!outcome.Stopped && sw.Elapsed.TotalSeconds < 40 && outcome.Sheets.Sum(s => s.ProducedPartCount) == 400,
        $"no improvement ends an automatic group early ({sw.Elapsed.TotalSeconds:0.0} s of 60 s)");
    Check(idle.Count > 0 && idle.All(p => p.Stage.Contains("paranemist pole")) && idle.Any(p => p.Stage.Contains("lõpetan")),
        $"status-only reports say how long nothing improved ({idle.Count})");
    Check(idle.All(p => ReferenceEquals(p.Sheets[0], seen.Last(q => q.LayoutChanged && q.Elapsed <= p.Elapsed).Sheets[0])),
        "status-only reports carry the unchanged layout");
}
Console.WriteLine($"Early end: {passed} checks passed.");

// ── GEO-6: one bad part does not abort the job; every missing quantity has a reason ──────────────
{
    var good = Rect(100, 50, 5);
    // Plate with a bend line drawn as two collinear LINEs: a three-point ring without area.
    var bend = FromRings("bend", 2, new() { new(0, 0), new(400, 0), new(400, 200), new(0, 200) }, new() { new(0, 100), new(200, 100), new(400, 100) });
    var tooBig = Rect(4000, 200, 1); tooBig.Name = "pikk";
    var grain = Rect(2000, 100, 1); grain.Name = "kiud"; grain.AllowedAngles = "90"; // only upright: 2000 mm > 1490 mm
    var outcome = await ps.NestAsync(new NestRequest(new[] { good, bend, tooBig, grain }, sheet3000, rules, 90, 30), null, CancellationToken.None, CancellationToken.None);
    var bad = outcome.Skipped.SingleOrDefault(s => s.Part.Name == "bend");
    var big = outcome.Skipped.SingleOrDefault(s => s.Part.Name == "pikk");
    var upright = outcome.Skipped.SingleOrDefault(s => s.Part.Name == "kiud");
    Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 5 && NestValidator.Validate(outcome.Sheets, rules).Count == 0, "good parts are nested next to a bad one");
    Check(bad is { Reason: NestSkipReason.InvalidGeometry, Quantity: 2 } && bad.Message.Contains("pindala"), $"degenerate ring skipped with reason: {bad?.Message}");
    Check(big is { Reason: NestSkipReason.NoFit, Quantity: 1 } && big.Message.Contains("4000"), $"too large part skipped with reason: {big?.Message}");
    // The reason names the footprint at the allowed angle (100 x 2000 mm upright), not at 0°, where it would fit.
    Check(upright is { Reason: NestSkipReason.NoFit } && upright.Message.Contains("100×2000") && upright.Message.Contains("90°"),
        $"part whose allowed angle fits no sheet skipped with reason: {upright?.Message}");
    Check(outcome.Skipped.Count == 3 && !outcome.Stopped, "nothing else is reported missing");

    // The legacy fallback (no solver executable) skips the bad part the same way.
    var legacy = await new PackingSolverNestingService(exePath: null).NestAsync(new NestRequest(new[] { good, bend }, sheet3000, rules, 90, 30), null, CancellationToken.None, CancellationToken.None);
    Check(legacy.Sheets.Sum(s => s.ProducedPartCount) == 5 && legacy.Skipped.Single().Reason == NestSkipReason.InvalidGeometry, "fallback also isolates the bad part");
}
{
    // Self-crossing rings: the solver refuses the whole instance for one of them, so they are found before it runs.
    List<Point2D> R(params double[] xy) => Enumerable.Range(0, xy.Length / 2).Select(i => new Point2D(xy[2 * i], xy[2 * i + 1])).ToList();
    var twisted = R(0, 0, 100, 0, 100, 100, 0, 100, 0.2, -0.2); // closing line overshoots the corner by 0.2 mm
    var notch = R(0, 0, 100, 0, 100, 100, 60, 100, 50, 0, 40, 100, 0, 100); // V notch whose tip touches the bottom edge
    var at = NestGeometry.SelfCrossing(twisted);
    Check(at != null && Math.Abs(at.X - 0.2) < 0.01 && Math.Abs(at.Y) < 1e-9 && NestGeometry.SelfCrossing(R(0, 0, 200, 100, 200, 0, 0, 60)) != null
        && NestGeometry.SelfCrossing(R(20, 20, 80, 70, 80, 20, 20, 60)) != null && NestGeometry.SelfCrossing(R(0, 0, 100, 0, 100, 100, 60, 100, 50, -1, 40, 100, 0, 100)) != null,
        "self-crossing found: twisted corner (at the crossing), bow tie, crossing hole, notch through the edge");
    // Not crossings (the solver takes these): touching, a zero-area spike, collinear points, a 1e-7 mm twist (below its rounding).
    Check(NestGeometry.SelfCrossing(notch) == null && NestGeometry.SelfCrossing(R(0, 0, 100, 0, 100, 50, 150, 50, 100, 50, 100, 100, 0, 100)) == null
        && NestGeometry.SelfCrossing(R(0, 0, 50, 0, 100, 0, 100, 100, 0, 100)) == null && NestGeometry.SelfCrossing(R(0, 0, 100, 0, 100, 100, 0, 100, 1e-7, -1e-7)) == null
        && Gear(110, 72).Outlines.All(r => NestGeometry.SelfCrossing(r) == null) && Flange(150, 72).Outlines.All(r => NestGeometry.SelfCrossing(r) == null),
        "no self-crossing: touching notch, spike, collinear points, 1e-7 mm twist, gear, flange");

    // Bad parts next to good ones, in the same material group and in another one. The twisted part is found before
    // solving; the touching notch is refused by the solver, dropped, and its group solved again.
    var steel = Rect(100, 50, 5);
    var steelTwisted = FromRings("keerdnurk", 2, twisted);
    var steelNotch = FromRings("sälk", 2, notch);
    var alu = Rect(80, 40, 3); alu.MaterialKey = "AW5754";
    var aluNotch = FromRings("alu sälk", 1, notch); aluNotch.MaterialKey = "AW5754";
    var sw = Stopwatch.StartNew();
    var outcome = await ps.NestAsync(new NestRequest(new[] { steel, steelTwisted, steelNotch, alu, aluNotch }, sheet3000, rules, 90, 60),
        null, CancellationToken.None, CancellationToken.None);
    foreach (var s in outcome.Skipped) Console.WriteLine($"  skipped {s.Part.Name} x{s.Quantity} {s.Reason}: {s.Message}");
    Console.WriteLine($"  bad outlines in two groups: {sw.Elapsed.TotalSeconds:0.0} s");
    Check(outcome.Sheets.Sum(s => s.ProducedPartCount) == 8 && NestValidator.Validate(outcome.Sheets, rules).Count == 0 && !outcome.Stopped,
        "good parts of both materials are nested next to self-crossing and self-touching parts");
    var why = outcome.Skipped.ToDictionary(s => s.Part.Name);
    Check(outcome.Skipped.Count == 3 && outcome.Skipped.All(s => s.Reason == NestSkipReason.InvalidGeometry)
        && why["keerdnurk"].Quantity == 2 && why["keerdnurk"].Message.Contains("lõikub iseendaga")
        && why["sälk"].Quantity == 2 && why["sälk"].Message.Contains("puudutab iseennast") && why["alu sälk"].Message.Contains("puudutab iseennast"),
        "bad parts are reported as invalid geometry with the reason");

    // The blocking API cannot report skipped parts, so an unusable outline throws there, as before.
    try { await ps.BuildNestAsync(new[] { Rect(100, 50, 2), steelTwisted }, 3000, 1500, 5, 5); Check(false, "blocking API throws for an unusable outline"); }
    catch (ArgumentException ex) { Check(ex.Message.Contains("keerdnurk"), $"blocking API throws for an unusable outline: {ex.Message}"); }

    // An engine that fails for another reason costs only its material group; here every group fails (where.exe
    // rejects the solver's arguments), and every part is reported instead of the job throwing.
    var broken = new PackingSolverNestingService(exePath: Path.Combine(Environment.SystemDirectory, "where.exe"));
    var failed = await broken.NestAsync(new NestRequest(new[] { steel, alu }, sheet3000, rules, 90, 30), null, CancellationToken.None, CancellationToken.None);
    Check(failed.Sheets.Count == 0 && failed.Skipped.Sum(s => s.Quantity) == 8
        && failed.Skipped.All(s => s.Reason == NestSkipReason.EngineError && s.Message.StartsWith("nesting-mootor lõpetas veaga (2)")),
        $"engine failure is reported per part: {failed.Skipped.FirstOrDefault()?.Message}");
    try { await broken.BuildNestAsync(new[] { steel }, 3000, 1500, 5, 5); Check(false, "blocking API throws for an engine failure"); }
    catch (InvalidOperationException ex) { Check(ex.Message.Contains("lõpetas veaga"), "blocking API throws for an engine failure"); }
}
Console.WriteLine($"All responsiveness checks passed: {passed}.");

sealed class SyncProgress<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }
/// <summary>Records where the service calls Report, then forwards to the UI-thread Progress.</summary>
sealed class Tee(IProgress<NestProgress> inner, Action<NestProgress> probe) : IProgress<NestProgress>
{
    public void Report(NestProgress value) { probe(value); inner.Report(value); }
}

/// <summary>Single-threaded message pump standing in for the WPF dispatcher; times every posted work item.</summary>
sealed class UiThread : SynchronizationContext
{
    private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
    public int Items;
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
        return task;
    }
}
