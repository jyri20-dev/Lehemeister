// 2.7.29: the solver crashes (0xC00000FD, or exit code 1) with identical discs of 90 vertices and 20 or more copies and places nothing; the service now runs
// the same group again, up to three times: with outlines that have one vertex more, pushed 0.05 mm (then 0.1 mm) OUTSIDE the real outline
// (PackingSolverNestingService.WithExtraVertices), then with the allowed angles from 0 to 179 degrees only (WithoutHalfTurnAngles; the one that works
// for the discs). Checks: the changed outline contains the real one and stays simple; the crashing jobs of the probe (DiscCrashProbe) are placed completely
// and the layouts are valid on the REAL outlines (own distance measure, TwinLineGeometry); a normal job has no retry line (the retry runs only after
// a crash). Synthetic parts only.
using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class DiscCrashRetry
{
    private static int _passed, _failed;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint SetErrorMode(uint mode);

    private static void Check(bool ok, string name)
    {
        if (ok) { _passed++; Console.WriteLine("PASS: " + name); }
        else { _failed++; Console.WriteLine("FAIL: " + name); }
    }

    private static double Orient(Point2D a, Point2D b, Point2D c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    /// <summary>The ring has no two edges that cross or touch (neighbours meet at their end point only).</summary>
    private static bool IsSimple(List<Point2D> r)
    {
        int n = r.Count;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                if (j == i + 1 || (i == 0 && j == n - 1)) continue;
                var a = r[i]; var b = r[(i + 1) % n]; var c = r[j]; var d = r[(j + 1) % n];
                double o1 = Orient(a, b, c), o2 = Orient(a, b, d), o3 = Orient(c, d, a), o4 = Orient(c, d, b);
                if (o1 * o2 < 0 && o3 * o4 < 0) return false;
                if (TwinLineGeometry_Segments(a, b, c, d) < 1e-9) return false;
            }
        return true;
    }

    private static double TwinLineGeometry_Segments(Point2D a, Point2D b, Point2D c, Point2D d)
    {
        static double PointSegment(Point2D p, Point2D s, Point2D e)
        {
            double dx = e.X - s.X, dy = e.Y - s.Y, len2 = dx * dx + dy * dy;
            double t = len2 == 0 ? 0 : Math.Clamp(((p.X - s.X) * dx + (p.Y - s.Y) * dy) / len2, 0, 1);
            return Math.Sqrt(Math.Pow(s.X + t * dx - p.X, 2) + Math.Pow(s.Y + t * dy - p.Y, 2));
        }
        return Math.Min(Math.Min(PointSegment(a, c, d), PointSegment(b, c, d)), Math.Min(PointSegment(c, a, b), PointSegment(d, a, b)));
    }

    /// <summary>Every vertex of the real ring is inside the changed ring or on its boundary (the changed outline contains the real one).</summary>
    private static bool Contains(List<Point2D> outer, List<Point2D> inner)
    {
        for (int k = 0; k < inner.Count; k++)
        {
            var p = inner[k];
            bool onBoundary = false;
            for (int e = 0; e < outer.Count && !onBoundary; e++)
                onBoundary = TwinLineGeometry_Segments(p, p, outer[e], outer[(e + 1) % outer.Count]) < 1e-7;
            if (!onBoundary && !NestGeometry.Contains(outer, p)) return false;
        }
        return true;
    }

    private static void ExtraVerticesGeometry()
    {
        var disc = TwinLineGeometry.Ellipse(25, 25, 25, 25, 90);
        double area0 = NestGeometry.Area(disc);
        foreach (int count in new[] { 1, 2 })
        {
            var changed = PackingSolverNestingService.ExtraVertices(disc, new(), count, 0.1);
            Check(changed != null && changed.Count == 90 + count, $"disc of 90 vertices: {count} vertex(es) more ({changed?.Count})");
            if (changed == null) continue;
            double grow = NestGeometry.Area(changed) - area0;
            Check(grow > 0 && grow < 0.1 * 2 * Math.PI * 25 / 90 * 2, $"disc, {count} more: the area grew by {grow:0.0000} mm² (never smaller, at most a sliver)");
            Check(Contains(changed, disc), $"disc, {count} more: the changed outline contains every vertex of the real one");
            Check(IsSimple(changed), $"disc, {count} more: the changed outline has no self-touching edges");
            Check(disc.All(d => changed.Any(c => Math.Abs(c.X - d.X) < 1e-12 && Math.Abs(c.Y - d.Y) < 1e-12)),
                $"disc, {count} more: the real vertices are kept as they are");
        }
        // A rectangle: the bump is outside, the bounding box grows by 0.02 mm at the most.
        var box = TwinLineGeometry.Box(0, 0, 100, 40);
        var boxChanged = PackingSolverNestingService.ExtraVertices(box, new(), 1, 0.05)!;
        Check(boxChanged.Count == 5 && Contains(boxChanged, box) && IsSimple(boxChanged) && NestGeometry.Area(boxChanged) > NestGeometry.Area(box)
            && boxChanged.Max(p => p.Y) <= 40.05 + 1e-9 && boxChanged.Min(p => p.Y) >= -0.05 - 1e-9 && boxChanged.Max(p => p.X) <= 100.05 + 1e-9,
            "rectangle: one vertex pushed out of the longest edge, not more than 0.05 mm");
        // Orientation: a clockwise ring comes out of ClassifyDepth counter-clockwise, so the bump never points inwards.
        var item = new PackingSolverNestingService.ItemType(TwinLineGeometry.Rect("cw", 100, 40, 3), new() { box.AsEnumerable().Reverse().ToList() }, new[] { 0 }, false);
        var variant = PackingSolverNestingService.WithExtraVertices(new[] { item }, 1)[0];
        Check(variant.Rings.Count == 1 && variant.Rings[0].Count == 5 && Contains(variant.Rings[0], box) && NestGeometry.Area(variant.Rings[0]) > 0,
            "a clockwise ring is also pushed outwards");
        // A second outline 0.05 mm below the first long (bottom) edge: the bump there would touch it; the other long edge is used.
        var neighbour = TwinLineGeometry.Box(0, -5.05, 100, 5);
        var avoiding = PackingSolverNestingService.ExtraVertices(box, new() { neighbour }, 1, 0.1);
        Check(avoiding != null && avoiding.Count == 5 && avoiding.Min(p => p.Y) >= -1e-9 && avoiding.Max(p => p.Y) > 40 && Contains(avoiding, box),
            "an edge whose bump would touch another outline of the part is skipped (the other long edge is used)");
        // A hole: it stays as it is and the bump does not touch it.
        var withHole = new PackingSolverNestingService.ItemType(TwinLineGeometry.Make("h", 1, 3, box, TwinLineGeometry.Box(40, 15, 20, 10)),
            new() { box, TwinLineGeometry.Box(40, 15, 20, 10) }, new[] { 0 }, false);
        var holeVariant = PackingSolverNestingService.WithExtraVertices(new[] { withHole }, 2)[0];
        Check(holeVariant.Rings.Count == 2 && holeVariant.Rings.Sum(r => r.Count) == 4 + 1 + 4 && Math.Abs(Math.Abs(NestGeometry.Area(holeVariant.Rings[1])) - 200) < 1e-9,
            "a part with a hole: one more vertex in the outer outline, the hole is unchanged");
        // The last retry: only the angles from 0 to 179 degrees.
        PackingSolverNestingService.ItemType Angled(params int[] angles) => new(TwinLineGeometry.Rect("a", 100, 40, 3), new() { box }, angles, false);
        var half = PackingSolverNestingService.WithoutHalfTurnAngles(new[] { Angled(0, 90, 180, 270), Angled(0, 45, 90, 135, 180, 225, 270, 315), Angled(0, 90), Angled(180), Angled(-90, 90, 450) });
        Check(half[0].Angles.SequenceEqual(new[] { 0, 90 }) && half[1].Angles.SequenceEqual(new[] { 0, 45, 90, 135 }) && half[2].Angles.SequenceEqual(new[] { 0, 90 })
            && half[3].Angles.SequenceEqual(new[] { 180 }) && half[4].Angles.SequenceEqual(new[] { 90, 450 }),
            $"angles from 0 to 179 degrees only: 0/90/180/270 -> 0/90, 8 angles -> 4, 0/90 and a lone 180 stay, -90/90/450 -> 90/450 ({string.Join(" | ", half.Select(h => string.Join(",", h.Angles)))})");
        Check(half.All(h => h.Rings.Count == 1 && ReferenceEquals(h.Rings[0], box)), "the angle retry does not touch the outlines");
        var attempt3 = PackingSolverNestingService.RetryVariant(new[] { Angled(0, 90, 180, 270) }, 3)[0];
        var attempt1 = PackingSolverNestingService.RetryVariant(new[] { Angled(0, 90, 180, 270) }, 1)[0];
        Check(attempt3.Angles.SequenceEqual(new[] { 0, 90 }) && attempt3.Rings[0].Count == 4 && attempt1.Angles.Count == 4 && attempt1.Rings[0].Count == 5,
            "retry 1 and 2 add a vertex and keep the angles, retry 3 keeps the outline and leaves out the half turns");
        // Degenerate input is left as it is.
        Check(PackingSolverNestingService.ExtraVertices(new() { new(0, 0), new(0.1, 0), new(0, 0.1) }, new(), 1, 0.05) == null, "an outline with only tiny edges gets no extra vertex");
        Check(PackingSolverNestingService.IsEngineCrashCode(unchecked((int)0xC00000FD)) && PackingSolverNestingService.IsEngineCrashCode(1)
            && PackingSolverNestingService.IsEngineCrashCode(unchecked((int)0xC0000005))
            && !PackingSolverNestingService.IsEngineCrashCode(0) && !PackingSolverNestingService.IsEngineCrashCode(-1) && !PackingSolverNestingService.IsEngineCrashCode(3),
            "retry codes: 0xC00000FD, 0xC0000005 and 1 only");
    }

    private sealed record Case(string Name, int Copies, int Vertices, double W, double H, double Gap, int Step, double Diameter = 50, bool Holes = false, bool MayStayFailed = false);

    private static async Task<(int Placed, int Total, NestOutcome Outcome, List<string> Log)> Run(PackingSolverNestingService ps, Case c)
    {
        var part = TwinLineGeometry.Make("Disc", c.Copies, 8, TwinLineGeometry.Ellipse(c.Diameter / 2, c.Diameter / 2, c.Diameter / 2, c.Diameter / 2, c.Vertices));
        var log = new List<string>();
        var request = new NestRequest(new[] { part }, new[] { (c.W, c.H, $"{c.W}x{c.H}") }, new NestRules(c.Gap, 10, UseHoles: c.Holes), c.Step, 6, UseFullTime: true)
            { Diagnostics = line => { lock (log) log.Add(line); }, FailedRunDir = Environment.GetEnvironmentVariable("DISC_EVIDENCE") };
        var o = await ps.NestAsync(request, null, CancellationToken.None, CancellationToken.None);
        return (o.Sheets.Sum(s => s.ProducedPartCount), c.Copies, o, log);
    }

    /// <summary>The service's retry decisions, deterministic and fast: the test executable is the solver (StubSolver, mode exit) and always ends with the
    /// given code; the capture file has one line per solver run with the vertex count of the instance it was given.</summary>
    private static async Task StubRetriesAsync()
    {
        string self = Environment.ProcessPath ?? throw new Exception("FAIL: test exe path unknown");
        string dir = Path.Combine(Path.GetTempPath(), "disc_retry_stub_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // (Jüri 02.11: with the symmetry folding off – a disc is the same shape at every angle and would get one angle, so the crash retries would not
            // be reached; the last check below runs it on.)
            async Task<(NestOutcome Outcome, List<int> Vertices, List<string> Log, List<string> Capture)> Go(string mode, double diameter, int step = 90, bool symmetry = false)
            {
                string capture = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".txt");
                Environment.SetEnvironmentVariable(StubSolver.ModeVar, mode);
                Environment.SetEnvironmentVariable(StubSolver.CaptureVar, capture);
                var part = TwinLineGeometry.Make("Disc", 24, 8, TwinLineGeometry.Ellipse(diameter / 2, diameter / 2, diameter / 2, diameter / 2, 90));
                var log = new List<string>();
                var service = new PackingSolverNestingService(exePath: self) { TimeLimitSeconds = _ => 20, SymmetryReduction = symmetry };
                var outcome = await service.NestAsync(new NestRequest(new[] { part }, new[] { (1000.0, 600.0, "1000x600") }, new NestRules(10, 10), step, 6, UseFullTime: true)
                    { Diagnostics = line => { lock (log) log.Add(line); } }, null, CancellationToken.None, CancellationToken.None);
                var vertices = new List<int>();
                var lines = new List<string>();
                for (int attempt = 0; attempt < 40; attempt++)
                {
                    try
                    {
                        if (File.Exists(capture))
                        {
                            lines = File.ReadAllLines(capture).ToList();
                            vertices = lines.Where(l => l.Contains("objective=", StringComparison.Ordinal))
                                .Select(l => int.Parse(System.Text.RegularExpressions.Regex.Match(l, @"vertices=(\d+)").Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
                        }
                        break;
                    }
                    catch (IOException) { Thread.Sleep(25); }
                }
                return (outcome, vertices, log, lines);
            }

            bool Said(List<string> log, string text) { lock (log) return log.Any(l => l.Contains(text, StringComparison.Ordinal)); }
            List<int> Rotations(List<string> capture) => capture.Where(l => l.Contains("objective=", StringComparison.Ordinal))
                .Select(l => int.Parse(System.Text.RegularExpressions.Regex.Match(l, @"rotations=(\d+)").Groups[1].Value, CultureInfo.InvariantCulture)).ToList();

            // A solver that crashes every time with the stack overflow code: the first run and three retries - one more vertex (the real ring has 90) twice,
            // then the real ring with the angles 0 and 90 only (four allowed at a rotation step of 90) - and the first run's failure stays.
            var crash = await Go("exit:code=-1073741571:text=stack overflow", 50);
            Check(crash.Vertices.SequenceEqual(new[] { 90, 91, 91, 90 }) && Rotations(crash.Capture).SequenceEqual(new[] { 4, 4, 4, 2 })
                && crash.Outcome.EndReason == NestEndReason.EngineExit && crash.Outcome.SolverExitCode == -1073741571 && crash.Outcome.Sheets.Sum(s => s.ProducedPartCount) == 0,
                $"stub solver crashing with 0xC00000FD: four runs (vertices {string.Join("/", crash.Vertices)}, angles {string.Join("/", Rotations(crash.Capture))}), the first failure stays ({crash.Outcome.EndReason}, code {crash.Outcome.SolverExitCode})");
            Check(Said(crash.Log, "solver retry 1/3: kind=") && Said(crash.Log, "solver retry 2/3: kind=") && Said(crash.Log, "solver retry 3/3: kind=")
                && Said(crash.Log, "(90 -> 91 vertices") && Said(crash.Log, "(4 -> 2 angles)"),
                "stub solver crashing with 0xC00000FD: the three retries are logged with the vertex and angle counts");

            var one = await Go("exit:code=1:text=generic failure", 50);
            Check(one.Vertices.SequenceEqual(new[] { 90, 91, 91, 90 }) && one.Outcome.EndReason == NestEndReason.EngineExit && one.Outcome.SolverExitCode == 1,
                $"stub solver ending with exit code 1: the same three retries ({string.Join("/", one.Vertices)})");

            // Not a crash code: no retry.
            var other = await Go("exit:code=7:text=stub solver went boom", 50);
            Check(other.Vertices.Count == 1 && other.Outcome.SolverExitCode == 7 && !Said(other.Log, "solver retry"), $"exit code 7: one run, no retry ({other.Vertices.Count} run(s))");

            // A solver the retries can save, as measured on the discs: the real outline crashes it (0xC00000FD), the retries with an extra vertex end with another crash
            // (exit code 3, abort(): no retry code, and the next retry is still tried), and only the angle retry (four rotations -> two) works.
            var rescue = await Go("rescue", 50);
            Check(rescue.Vertices.SequenceEqual(new[] { 90, 91, 91, 90 }) && Rotations(rescue.Capture).SequenceEqual(new[] { 4, 4, 4, 2 })
                && rescue.Outcome.EndReason != NestEndReason.EngineExit && rescue.Outcome.Sheets.Sum(s => s.ProducedPartCount) == 24 && Said(rescue.Log, "solver retry 3/3: the solver did not crash this time, 24/24 parts placed"),
                $"a crash that changes its code in the retries is retried to the end and the angle retry places everything ({string.Join("/", rescue.Vertices)}, {rescue.Outcome.Sheets.Sum(s => s.ProducedPartCount)}/24, end {rescue.Outcome.EndReason})");

            // Jüri 02.11: with the symmetry folding (the default) the disc gets one angle instead of four (0/90/180/270 are the same shape): the solver that
            // crashes on more than two rotations of the real outline works at the first run, no retry is needed.
            var folded = await Go("rescue", 50, symmetry: true);
            Check(folded.Vertices.Count == 1 && Rotations(folded.Capture).SequenceEqual(new[] { 1 }) && folded.Outcome.Sheets.Sum(s => s.ProducedPartCount) == 24
                && !Said(folded.Log, "solver retry") && Said(folded.Log, "orientations=4→1 symmetric: circle mirror"),
                $"symmetry folding: a disc gets 1 angle (not 4), the rescue solver works at once ({folded.Vertices.Count} run(s), angles {string.Join("/", Rotations(folded.Capture))}, {folded.Outcome.Sheets.Sum(s => s.ProducedPartCount)}/24)");

            // A solver that works: no retry.
            var fine = await Go("quick", 50);
            Check(fine.Vertices.Count == 1 && fine.Outcome.Sheets.Sum(s => s.ProducedPartCount) == 24 && !Said(fine.Log, "solver retry"),
                $"a solver that does not crash: one run, no retry line ({fine.Vertices.Count} run(s))");

            // A crash with outlines that cannot take an extra vertex (a disc of 4 mm has edges of 0.14 mm): the solver would get the same instance again, so the
            // two vertex retries are not run (once logged); the angle retry is (4 -> 2 angles).
            var tiny = await Go("exit:code=-1073741571:text=stack overflow", 4);
            Check(tiny.Vertices.Count == 2 && Rotations(tiny.Capture).SequenceEqual(new[] { 4, 2 }) && tiny.Outcome.EndReason == NestEndReason.EngineExit && tiny.Outcome.SolverExitCode == -1073741571
                && Said(tiny.Log, "solver retry: not tried, no outline of the group has an edge that can take an extra vertex") && !Said(tiny.Log, "solver retry 1/3") && !Said(tiny.Log, "solver retry 2/3")
                && Said(tiny.Log, "solver retry 3/3: kind="),
                $"crash with outlines that cannot take an extra vertex: no identical retry, only the angle retry ({tiny.Vertices.Count} run(s), angles {string.Join("/", Rotations(tiny.Capture))})");
            // ... and when there is no angle to leave out either (no rotation: a rotation step of 360), nothing is run again.
            var nothing = await Go("exit:code=-1073741571:text=stack overflow", 4, 360);
            Check(nothing.Vertices.Count == 1 && Said(nothing.Log, "solver retry 3/3: not tried, the group has no allowed angle of 180 degrees or more to leave out") && !Said(nothing.Log, "solver retry 3/3: kind="),
                $"crash with nothing to change: one run, no identical retry ({nothing.Vertices.Count} run(s))");
            // Without rotation but with room for an extra vertex: the two vertex retries run, the angle retry does not.
            var norot = await Go("exit:code=-1073741571:text=stack overflow", 50, 360);
            Check(norot.Vertices.SequenceEqual(new[] { 90, 91, 91 }) && Said(norot.Log, "solver retry 3/3: not tried"),
                $"crash without rotation: the two vertex retries, no angle retry ({string.Join("/", norot.Vertices)})");

            // The solver is started with the error mode that spares the crash window and the error-reporting delay of Windows (inherited by the child), and this
            // process keeps its own mode.
            uint before = SetErrorMode(0);
            SetErrorMode(before);
            var quiet = await Go("errormode", 50);
            uint after = SetErrorMode(0);
            SetErrorMode(after);
            var modes = quiet.Capture.Where(l => l.StartsWith("errormode=", StringComparison.Ordinal)).Select(l => uint.Parse(l["errormode=".Length..], CultureInfo.InvariantCulture)).ToList();
            Check(modes.Count >= 1 && modes.All(m => (m & 0x3) == 0x3),
                $"the solver process inherits SEM_NOGPFAULTERRORBOX and SEM_FAILCRITICALERRORS ({string.Join("/", modes)})");
            Check(before == after, $"the error mode of the calling process is unchanged by the solver starts ({before} -> {after})");
        }
        finally
        {
            Environment.SetEnvironmentVariable(StubSolver.ModeVar, null);
            Environment.SetEnvironmentVariable(StubSolver.CaptureVar, null);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    public static async Task RunAsync(string psExe)
    {
        ExtraVerticesGeometry();
        await StubRetriesAsync();
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 20 }; // a loaded computer needs seconds for the first layout of a retry
        // The jobs of DiscCrashProbe that crashed the solver before (placed 0 of N, EngineExit): now all placed, valid on the real outlines.
        var crashing = new[]
        {
            new Case("24 discs, 90 vertices (the reported job)", 24, 90, 1000, 600, 10, 90),
            new Case("20 copies (the smallest crashing number)", 20, 90, 1000, 600, 10, 90),
            new Case("100 copies", 100, 90, 1000, 600, 10, 90),
            new Case("rotation step 45", 24, 90, 1000, 600, 10, 45),
            new Case("holes on", 24, 90, 1000, 600, 10, 90, Holes: true),
            new Case("diameter 20", 24, 90, 1000, 600, 10, 90, 20),
            // Jobs an extra vertex does not save (measured: the two vertex retries crash again), the angle retry does.
            new Case("diameter 45 (an extra vertex does not help)", 24, 90, 1000, 600, 10, 90, 45),
            new Case("diameter 30 (an extra vertex does not help)", 24, 90, 1000, 600, 10, 90, 30),
            new Case("diameter 40, 40 copies (exit code 1)", 40, 90, 1000, 600, 10, 90, 40),
            new Case("diameter 55, rotation step 45", 24, 90, 1000, 600, 10, 45, 55),
            new Case("diameter 50.01 (exit code 1)", 24, 90, 1000, 600, 10, 90, 50.01, MayStayFailed: true),
        };
        // DISC_CASE=<part of a name>: only the matching jobs (for a closer look at one job; DISC_EVIDENCE=<folder> keeps the input of a failed run).
        string? only = Environment.GetEnvironmentVariable("DISC_CASE");
        foreach (var c in crashing.Where(c => string.IsNullOrEmpty(only) || c.Name.Contains(only, StringComparison.Ordinal)))
        {
            var (placed, total, o, log) = await Run(ps, c);
            string retry = log.FirstOrDefault(l => l.Contains("solver retry", StringComparison.Ordinal) && l.Contains("did not crash", StringComparison.Ordinal)) ?? "(no retry line)";
            foreach (var l in log.Where(l => l.Contains("solver retry", StringComparison.Ordinal) || l.Contains(" end: ", StringComparison.Ordinal) || l.Contains(" input: ", StringComparison.Ordinal)))
                Console.WriteLine("    log: " + (l.Length > 300 ? l[..300] : l));
            double closest = TwinLineGeometry.Closest(o.Sheets, 20);
            if (c.MayStayFailed && placed < total)
            {
                // When nothing helps (not seen with the discs of this probe: the angle retry saved every one), the result is the first run's failure
                // with its own message, after exactly three logged retries, and nothing is placed.
                Check(placed == 0 && o.EndReason == NestEndReason.EngineExit && o.SolverExitCode == 1
                    && Enumerable.Range(1, 3).All(n => log.Count(l => l.Contains($"solver retry {n}/3: kind", StringComparison.Ordinal)) == 1),
                    $"{c.Name}: no retry helped: the first failure stays (exit {o.SolverExitCode}, end {o.EndReason}) after three logged retries");
                continue;
            }
            Check(placed == total && o.EndReason != NestEndReason.EngineExit,
                $"{c.Name}: {placed}/{total} placed, end {o.EndReason}, exit {o.SolverExitCode}; {retry}");
            Check(closest >= c.Gap - 1e-6, $"{c.Name}: closest distance between two discs on the real outlines {closest:0.0000} mm >= gap {c.Gap}");
            Check(o.Sheets.SelectMany(s => s.PlacedParts).All(p => p.X >= 10 - 1e-6 && p.Y >= 10 - 1e-6), $"{c.Name}: every disc inside the 10 mm margin");
            Check(NestValidator.RemoveInvalid(o.Sheets.ToList(), new NestRules(c.Gap, 10, UseHoles: c.Holes)).Count == 0, $"{c.Name}: the validator removes nothing");
        }
        // A job that does not crash: no retry line (the retry runs only after a crash).
        var normal = await Run(ps, new Case("normal job: 24 discs of 60", 24, 90, 1000, 600, 10, 90, 60));
        Check(normal.Placed == normal.Total && !normal.Log.Any(l => l.Contains("solver retry", StringComparison.Ordinal)),
            $"a job that does not crash has no retry: {normal.Placed}/{normal.Total} placed, no retry line");
        Console.WriteLine($"DiscCrashRetry: {_passed} checks passed, {_failed} failed.");
        if (_failed > 0) throw new Exception($"FAIL: {_failed} DiscCrashRetry check(s) failed");
    }
}
