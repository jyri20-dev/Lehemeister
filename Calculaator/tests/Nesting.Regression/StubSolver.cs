// Võltslahendaja: testi exe ise käivitub nesting-mootorina, kui teenus kutsub seda argumentidega "-i <sisend> -c <tulemus> -t <s>".
// Ainult sünteetilised andmed. Režiim tuleb keskkonnamuutujast FINEST_STUB_SOLVER (laps pärib selle testiprotsessilt).
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>The test executable doubles as a fake solver. Modes (FINEST_STUB_SOLVER, options after ':' as key=value):
/// <list type="bullet">
/// <item>late – like packingsolver with several sheet sizes: writes "null", is silent until its <c>-t</c> ends, then writes one
/// valid certificate slowly (<c>write</c> seconds, padded with <c>pad</c> bytes per part) and exits 0;</item>
/// <item>quick – writes a valid certificate at once, stays alive for <c>stay</c> seconds, exits 0;</item>
/// <item>silent – writes "null", exits 0 when its <c>-t</c> ends (no layout);</item>
/// <item>hang – writes "null" and ignores its time limit (ends by itself after <c>max</c> seconds, default 30);</item>
/// <item>exit – writes <c>text</c> to stderr and exits with <c>code</c>;</item>
/// <item>rescue – crashes with 0xC00000FD on the instance of the real outline (<c>vertices</c>, default 90), with exit code <c>code2</c> (default 3, the abort() code - not one of the retry codes) on one with more vertices, and works (as quick) when the instance allows at most <c>rot</c> (default 2) rotations in all;</item>
/// <item>errormode – appends "errormode=N" (the Windows error mode this process inherited from the service) to the capture file, writes "null" and exits 0 at once;</item>
/// <item>badalloc – writes "Error: bad allocation" to stderr and exits with <c>code</c> (default 1), like a solver that ran out of memory;</item>
/// <item>garbage – writes a certificate that is cut off in the middle and exits 0;</item>
/// <item>alloc – writes "null" and allocates <c>step</c> MB every 100 ms up to <c>cap</c> MB (then exits 3);</item>
/// <item>big – as alloc when the instance has at least <c>copies</c> part copies, otherwise as quick.</item>
/// </list>
/// Option <c>svc</c> (2.7.27): a run started with the solver's sequential value correction (the save-sheet search) uses that
/// mode instead, <c>svcstay</c> as its <c>stay</c> and <c>svcpack</c> as its <c>pack</c> (e.g. quick:svc=silent – every other
/// run answers at once, that one gives no layout until its time limit ends). Option <c>pack=1</c> (mode quick): the copies of
/// one item type stand side by side on a sheet instead of one copy per sheet (a layout with far fewer sheets). Option
/// <c>later=S</c> (mode quick, review 1): one copy per sheet at once, the packed layout after S seconds (<c>svclater</c> for the
/// save-sheet run). Option <c>first=S</c> (mode quick, Jüri 02.11): writes "null" and the first layout only after S seconds (a solver that needs
/// longer than the automatic budget for its first layout). Option <c>most=N</c> (mode quick, not with pack): at most N copies placed in all.
/// Option <c>mix=1</c> (with pack, kiri v2): the rows go on across item types on the same sheet (shelf packing, the tallest first) instead of a new
/// sheet for every item type – a solver that combines types; <c>mix=2</c>: only in a run limited to fewer sheets than copies (a save-sheet or
/// consolidation run), every other run keeps one item type per sheet.
/// FINEST_STUB_CAPTURE (optional): a file that gets one line per solver run: pid, objective, item types, copies, holes,
/// vertices, the number of allowed rotations (all item types together), the sheet sizes in the instance's order (bins=WxH,...), the part spacing and
/// the sheet-edge spacing of the instance (spacing=, margin=), its own time limit (t=) and the extra command-line arguments; in mode quick a second line at the end with the process's priority
/// class and processor affinity.</summary>
static class StubSolver
{
    public const string ModeVar = "FINEST_STUB_SOLVER", CaptureVar = "FINEST_STUB_CAPTURE";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint SetErrorMode(uint mode);

    public static bool IsSolverCall(string[] args) => Array.IndexOf(args, "-i") >= 0 && Array.IndexOf(args, "-c") >= 0;

    private static string Arg(string[] args, string name) => args[Array.IndexOf(args, name) + 1];

    public static int Run(string[] args)
    {
        var clock = Stopwatch.StartNew();
        string input = Arg(args, "-i"), cert = Arg(args, "-c");
        double limit = double.Parse(Arg(args, "-t"), Inv);
        string[] spec = (Environment.GetEnvironmentVariable(ModeVar) ?? "late").Split(':');
        string mode = spec[0];
        var opt = spec.Skip(1).Select(s => s.Split('=', 2)).Where(a => a.Length == 2).ToDictionary(a => a[0], a => a[1]);
        if (opt.TryGetValue("svc", out var svc) && Array.IndexOf(args, "--use-sequential-value-correction") >= 0)
        {
            mode = svc;
            if (opt.TryGetValue("svcstay", out var svcStay)) opt["stay"] = svcStay;
            if (opt.TryGetValue("svcpack", out var svcPack)) opt["pack"] = svcPack;
            if (opt.TryGetValue("svclater", out var svcLater)) opt["later"] = svcLater;
        }
        double Opt(string key, double fallback) => opt.TryGetValue(key, out var v) ? double.Parse(v, Inv) : fallback;
        _mix = (int)Opt("mix", 0);

        using var doc = JsonDocument.Parse(File.ReadAllBytes(input));
        var root = doc.RootElement;
        Capture(root, args);
        if (mode == "big")
            mode = root.GetProperty("item_types").EnumerateArray().Sum(i => i.GetProperty("copies").GetInt32()) >= Opt("copies", 100) ? "alloc" : "quick";

        if (mode == "rescue")
        {
            // 2.7.29: a solver the retries of the service can save: the real outline crashes it with the stack overflow code, an outline with one
            // vertex more with another exit code (<c>code2</c>, default 3: abort(), no code the service retries on its own), and only a run with at most <c>rot</c> (default 2)
            // allowed rotations in all works (as quick).
            var types = root.GetProperty("item_types").EnumerateArray().ToList();
            int rotations = types.Sum(i => i.GetProperty("allowed_rotations").GetArrayLength());
            int vertices = types.SelectMany(i => i.GetProperty("shapes").EnumerateArray()).Sum(sh => sh.GetProperty("vertices").GetArrayLength());
            if (rotations > Opt("rot", 2))
            {
                Console.Error.WriteLine("stub solver crash");
                return vertices > Opt("vertices", 90) ? (int)Opt("code2", 3) : unchecked((int)0xC00000FD);
            }
            mode = "quick";
        }
        if (mode == "errormode")
        {
            // 2.7.29: reports the error mode this process inherited from the service that started it (1 = SEM_FAILCRITICALERRORS,
            // 2 = SEM_NOGPFAULTERRORBOX); no layout, exits at once.
            uint current = SetErrorMode(0);
            SetErrorMode(current);
            File.WriteAllText(cert, "null\r\n");
            Append($"errormode={current}");
            return 0;
        }
        if (mode == "exit")
        {
            Console.Error.WriteLine(opt.GetValueOrDefault("text", "stub solver failure"));
            return (int)Opt("code", 7);
        }
        if (mode == "badalloc")
        {
            // What the real solver prints when std::bad_alloc is not caught (the text has a colon, which the option syntax cannot carry).
            Console.Error.WriteLine("Error: bad allocation");
            return (int)Opt("code", 1);
        }
        if (mode == "quick")
        {
            if (Opt("first", 0) > 0)
            {
                File.WriteAllText(cert, "null\r\n");
                SleepUntil(clock, Opt("first", 0));
            }
            File.WriteAllBytes(cert, Certificate(root, (int)Opt("pad", 0), Opt("pack", 0) > 0, (int)Opt("most", int.MaxValue)));
            if (Opt("later", 0) > 0)
            {
                // Review 1: the packed layout (far fewer sheets) only after "later" seconds, like a solver whose first layouts
                // keep the sheet count.
                SleepUntil(clock, Opt("later", 0));
                File.WriteAllBytes(cert, Certificate(root, (int)Opt("pad", 0), true));
            }
            SleepUntil(clock, Opt("stay", 0));
            // What the service set for this process after starting it.
            using var self = Process.GetCurrentProcess();
            Append($"pid={Environment.ProcessId} priority={self.PriorityClass} affinity={Affinity(self)}");
            return 0;
        }
        File.WriteAllText(cert, "null\r\n");
        switch (mode)
        {
            case "silent":
                SleepUntil(clock, limit);
                return 0;
            case "hang":
                SleepUntil(clock, Opt("max", 30));
                return 0;
            case "garbage":
            {
                var whole = Certificate(root, 4000);
                File.WriteAllBytes(cert, whole.AsSpan(0, whole.Length / 2).ToArray());
                return 0;
            }
            case "alloc":
            {
                var blocks = new List<byte[]>();
                int step = (int)Opt("step", 20), cap = (int)Opt("cap", 800);
                while (blocks.Count * step < cap)
                {
                    var block = new byte[step * 1024 * 1024];
                    for (int i = 0; i < block.Length; i += 4096) block[i] = 1; // touch every page: committed and in the working set
                    blocks.Add(block);
                    Thread.Sleep(100);
                }
                GC.KeepAlive(blocks);
                return 3;
            }
            default: // late
            {
                var bytes = Certificate(root, (int)Opt("pad", 20000));
                SleepUntil(clock, limit);
                double write = Opt("write", 3);
                // Like the real solver: the file is truncated first, then grows for seconds.
                using var fs = new FileStream(cert, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                const int chunks = 30;
                int size = bytes.Length / chunks + 1;
                for (int off = 0; off < bytes.Length; off += size)
                {
                    Thread.Sleep((int)(write * 1000 / chunks));
                    fs.Write(bytes, off, Math.Min(size, bytes.Length - off));
                    fs.Flush();
                }
                return 0;
            }
        }
    }

    /// <summary>Processor affinity mask of a process (0 where the platform has none).</summary>
    public static long Affinity(Process process) => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() ? (long)process.ProcessorAffinity : 0;

    private static void SleepUntil(Stopwatch clock, double seconds)
    {
        while (clock.Elapsed.TotalSeconds < seconds) Thread.Sleep(20);
    }

    private static void Capture(JsonElement root, string[] args)
    {
        string? file = Environment.GetEnvironmentVariable(CaptureVar);
        if (string.IsNullOrEmpty(file)) return;
        var items = root.GetProperty("item_types").EnumerateArray().ToList();
        int holes = 0, vertices = 0;
        foreach (var shape in items.SelectMany(i => i.GetProperty("shapes").EnumerateArray()))
        {
            vertices += shape.GetProperty("vertices").GetArrayLength();
            if (!shape.TryGetProperty("holes", out var hs)) continue;
            holes += hs.GetArrayLength();
            vertices += hs.EnumerateArray().Sum(h => h.GetProperty("vertices").GetArrayLength());
        }
        int known = Array.IndexOf(args, "-v") + 2;
        string bins = string.Join(",", root.GetProperty("bin_types").EnumerateArray()
            .Select(b => $"{b.GetProperty("width").GetDouble().ToString("0.###", Inv)}x{b.GetProperty("height").GetDouble().ToString("0.###", Inv)}"));
        double spacing = root.GetProperty("parameters").TryGetProperty("item_item_minimum_spacing", out var g) ? g.GetDouble() : 0;
        double margin = root.GetProperty("bin_types").EnumerateArray().First().GetProperty("item_bin_minimum_spacing").GetDouble();
        Append($"pid={Environment.ProcessId} objective={root.GetProperty("objective").GetString()} types={items.Count} "
            + $"copies={items.Sum(i => i.GetProperty("copies").GetInt32())} holes={holes} vertices={vertices} rotations={items.Sum(i => i.GetProperty("allowed_rotations").GetArrayLength())} bins={bins} "
            + $"spacing={spacing.ToString("0.###", Inv)} margin={margin.ToString("0.###", Inv)} t={Arg(args, "-t")} extra=[{string.Join(' ', args.Skip(known))}]");
    }

    private static void Append(string line)
    {
        string? file = Environment.GetEnvironmentVariable(CaptureVar);
        if (string.IsNullOrEmpty(file)) return;
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try { File.AppendAllText(file, line + Environment.NewLine); return; }
            catch (IOException) { Thread.Sleep(25); }
        }
    }

    /// <summary>A valid layout: every part copy alone on its own sheet, at the first allowed angle and sheet size it fits; with
    /// <paramref name="pack"/> the copies of one item type in rows on as few sheets as their boxes allow.</summary>
    /// <param name="most">Review 02.11 (mode quick, option <c>most=N</c>): at most N copies in all – a partial layout, like a solver stopped early.</param>
    private static byte[] Certificate(JsonElement root, int pad, bool pack = false, int most = int.MaxValue)
    {
        int written = 0;
        var bins = root.GetProperty("bin_types").EnumerateArray().Select(b => (W: b.GetProperty("width").GetDouble(),
            H: b.GetProperty("height").GetDouble(), M: b.GetProperty("item_bin_minimum_spacing").GetDouble())).ToList();
        string padding = new string('x', pad);
        if (pack) return Packed(root, bins, padding);
        var sb = new StringBuilder("{\n  \"bins\": [");
        bool first = true;
        int id = 0;
        foreach (var item in root.GetProperty("item_types").EnumerateArray())
        {
            var points = item.GetProperty("shapes").EnumerateArray().SelectMany(s => s.GetProperty("vertices").EnumerateArray())
                .Select(v => (X: v.GetProperty("x").GetDouble(), Y: v.GetProperty("y").GetDouble())).ToList();
            (int Bin, double Angle, double X, double Y)? place = null;
            foreach (var rotation in item.GetProperty("allowed_rotations").EnumerateArray())
            {
                if (rotation.TryGetProperty("mirror", out var mirror) && mirror.GetBoolean()) continue;
                double angle = rotation.GetProperty("start").GetDouble(), rad = angle * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
                var turned = points.Select(p => (X: p.X * c - p.Y * s, Y: p.X * s + p.Y * c)).ToList();
                double minX = turned.Min(p => p.X), minY = turned.Min(p => p.Y), w = turned.Max(p => p.X) - minX, h = turned.Max(p => p.Y) - minY;
                int bin = bins.FindIndex(b => w <= b.W - 2 * b.M + 1e-6 && h <= b.H - 2 * b.M + 1e-6);
                if (bin >= 0) { place = (bin, angle, bins[bin].M - minX, bins[bin].M - minY); break; }
            }
            if (place is { } at)
                for (int k = 0; k < item.GetProperty("copies").GetInt32() && written++ < most; k++)
                {
                    sb.Append(first ? "\n" : ",\n"); first = false;
                    sb.Append(Inv, $"    {{ \"copies\": 1, \"id\": {at.Bin}, \"items\": [ {{ \"angle\": {at.Angle:R}, \"id\": {id}, \"mirror\": false, \"x\": {at.X:R}, \"y\": {at.Y:R}, \"item_shapes\": [ \"{padding}\" ] }} ] }}");
                }
            id++;
        }
        sb.Append("\n  ]\n}\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>The copies of every item type in rows (box beside box, the instance's part spacing plus 1 mm between them) on
    /// the first sheet size the part fits at its first allowed angle; a new sheet when a sheet is full and for every item type.</summary>
    private static int _mix;

    private static byte[] Packed(JsonElement root, List<(double W, double H, double M)> bins, string padding)
    {
        double gap = root.GetProperty("parameters").TryGetProperty("item_item_minimum_spacing", out var g) ? g.GetDouble() : 0;
        int binCopies = root.GetProperty("bin_types").EnumerateArray().First().GetProperty("copies").GetInt32();
        int itemCopies = root.GetProperty("item_types").EnumerateArray().Sum(i => i.GetProperty("copies").GetInt32());
        if (_mix == 1 || _mix == 2 && binCopies < itemCopies) return Shelves(root, bins, padding, gap);
        var sb = new StringBuilder("{\n  \"bins\": [");
        bool firstBin = true;
        int id = 0;
        foreach (var item in root.GetProperty("item_types").EnumerateArray())
        {
            var points = item.GetProperty("shapes").EnumerateArray().SelectMany(s => s.GetProperty("vertices").EnumerateArray())
                .Select(v => (X: v.GetProperty("x").GetDouble(), Y: v.GetProperty("y").GetDouble())).ToList();
            var rotation = item.GetProperty("allowed_rotations").EnumerateArray().First(r => !(r.TryGetProperty("mirror", out var m) && m.GetBoolean()));
            double angle = rotation.GetProperty("start").GetDouble(), rad = angle * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
            var turned = points.Select(p => (X: p.X * c - p.Y * s, Y: p.X * s + p.Y * c)).ToList();
            double minX = turned.Min(p => p.X), minY = turned.Min(p => p.Y), w = turned.Max(p => p.X) - minX, h = turned.Max(p => p.Y) - minY;
            int bin = bins.FindIndex(b => w <= b.W - 2 * b.M + 1e-6 && h <= b.H - 2 * b.M + 1e-6);
            if (bin < 0) { id++; continue; }
            var (bw, bh, margin) = bins[bin];
            int perRow = Math.Max(1, (int)Math.Floor((bw - 2 * margin + gap + 1) / (w + gap + 1)));
            int rows = Math.Max(1, (int)Math.Floor((bh - 2 * margin + gap + 1) / (h + gap + 1)));
            int copies = item.GetProperty("copies").GetInt32();
            for (int k = 0; k < copies; k += perRow * rows)
            {
                sb.Append(firstBin ? "\n" : ",\n"); firstBin = false;
                sb.Append(Inv, $"    {{ \"copies\": 1, \"id\": {bin}, \"items\": [");
                for (int j = 0; j < perRow * rows && k + j < copies; j++)
                {
                    double x = margin - minX + (j % perRow) * (w + gap + 1), y = margin - minY + (j / perRow) * (h + gap + 1);
                    sb.Append(Inv, $"{(j == 0 ? " " : ", ")}{{ \"angle\": {angle:R}, \"id\": {id}, \"mirror\": false, \"x\": {x:R}, \"y\": {y:R}, \"item_shapes\": [ \"{padding}\" ] }}");
                }
                sb.Append(" ] }");
            }
            id++;
        }
        sb.Append("\n  ]\n}\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>Kiri v2 (option mix): every copy at its item type's first allowed angle, in rows on the first sheet size it fits (box beside box, the
    /// part spacing plus 1 mm apart), the tallest boxes first; the rows go on across item types, a new sheet only when the current one is full, and no more
/// sheets than the instance's bin copies (what does not fit then is not placed).</summary>
    private static byte[] Shelves(JsonElement root, List<(double W, double H, double M)> bins, string padding, double gap)
    {
        var boxes = new List<(int Id, int Bin, double Angle, double MinX, double MinY, double W, double H)>();
        int id = 0;
        foreach (var item in root.GetProperty("item_types").EnumerateArray())
        {
            var points = item.GetProperty("shapes").EnumerateArray().SelectMany(s => s.GetProperty("vertices").EnumerateArray())
                .Select(v => (X: v.GetProperty("x").GetDouble(), Y: v.GetProperty("y").GetDouble())).ToList();
            var rotation = item.GetProperty("allowed_rotations").EnumerateArray().First(r => !(r.TryGetProperty("mirror", out var m) && m.GetBoolean()));
            double angle = rotation.GetProperty("start").GetDouble(), rad = angle * Math.PI / 180, c = Math.Cos(rad), s = Math.Sin(rad);
            var turned = points.Select(p => (X: p.X * c - p.Y * s, Y: p.X * s + p.Y * c)).ToList();
            double minX = turned.Min(p => p.X), minY = turned.Min(p => p.Y), w = turned.Max(p => p.X) - minX, h = turned.Max(p => p.Y) - minY;
            int bin = bins.FindIndex(b => w <= b.W - 2 * b.M + 1e-6 && h <= b.H - 2 * b.M + 1e-6);
            if (bin >= 0)
                for (int k = 0; k < item.GetProperty("copies").GetInt32(); k++) boxes.Add((id, bin, angle, minX, minY, w, h));
            id++;
        }
        var sb = new StringBuilder("{\n  \"bins\": [");
        bool firstBin = true, firstItem = true, open = false;
        int current = -1, used = 0, allowed = root.GetProperty("bin_types").EnumerateArray().First().GetProperty("copies").GetInt32();
        double x = 0, y = 0, row = 0;
        foreach (var b in boxes.OrderBy(b => b.Bin).ThenByDescending(b => b.H).ThenBy(b => b.Id))
        {
            var (bw, bh, margin) = bins[b.Bin];
            bool fits = open && current == b.Bin;
            if (fits && x + b.W > bw - margin + 1e-6) { x = margin; y += row + gap + 1; row = 0; }
            if (fits && y + b.H > bh - margin + 1e-6) fits = false;
            if (!fits)
            {
                if (used == allowed) break; // like the solver: no more sheets than the instance allows, the rest is not placed
                used++;
                if (open) sb.Append(" ] }");
                sb.Append(firstBin ? "\n" : ",\n"); firstBin = false;
                sb.Append(Inv, $"    {{ \"copies\": 1, \"id\": {b.Bin}, \"items\": [");
                open = true; firstItem = true; current = b.Bin; x = margin; y = margin; row = 0;
            }
            sb.Append(Inv, $"{(firstItem ? " " : ", ")}{{ \"angle\": {b.Angle:R}, \"id\": {b.Id}, \"mirror\": false, \"x\": {x - b.MinX:R}, \"y\": {y - b.MinY:R}, \"item_shapes\": [ \"{padding}\" ] }}");
            firstItem = false;
            x += b.W + gap + 1; row = Math.Max(row, b.H);
        }
        if (open) sb.Append(" ] }");
        sb.Append("\n  ]\n}\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}
