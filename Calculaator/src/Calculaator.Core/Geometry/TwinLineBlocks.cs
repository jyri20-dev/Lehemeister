using System.Text.Json;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Geometry;

/// <summary>One member of a TwinLine block: a part and where its lower-left corner lies in the block (block frame, block box starts at 0,0).</summary>
public sealed record TwinLineMember(Part Part, double OffsetX, double OffsetY);

/// <summary>A grid of copies of one TwinLine part laid out at the beam width, nested by the solver as ONE item against everything else with the
/// ordinary spacing. <see cref="Part"/> is the item the solver gets; <see cref="Members"/> are the real parts it stands for.</summary>
public sealed class TwinLineBlock
{
    public required Part Part { get; init; }
    public required Part Source { get; init; }
    public required IReadOnlyList<TwinLineMember> Members { get; init; }
    public int Columns { get; init; }
    public int Rows { get; init; }
    /// <summary>Width / height of the block box (mm, block frame).</summary>
    public double Width { get; init; }
    public double Height { get; init; }
    /// <summary>Convex hull of the block's points (block frame): the extreme points of any rigid transform.</summary>
    internal IReadOnlyList<Point2D> Hull { get; init; } = Array.Empty<Point2D>();
    /// <summary>Points of one member (member frame, box starts at 0,0), true shape.</summary>
    internal IReadOnlyList<Point2D> MemberHull { get; init; } = Array.Empty<Point2D>();
}

/// <summary>Block variant the planner builds: how many equal blocks should fit along the sheet's long (<see cref="SplitX"/>) and short
/// (<see cref="SplitY"/>) side. (1, 1) = a block may fill the whole sheet.</summary>
/// <param name="MaxMembers">At most this many copies in one block (0 = no limit): small blocks leave the solver more freedom.</param>
public sealed record TwinLineBlockOptions(int SplitX = 1, int SplitY = 1, int RotationStepDeg = 90, int MaxMembers = 0)
{
    /// <summary>The candidate without blocks: the ordinary spacing between all parts.</summary>
    public static readonly TwinLineBlockOptions Plain = new(0, 0);
    /// <summary>The candidate that nests the TwinLine parts on sheets of their own (the beam between all of them) and the other parts on sheets of their own.</summary>
    public static readonly TwinLineBlockOptions Split = new(-1, 0);
    public bool IsPlain => SplitX == 0;
    public bool IsSplit => SplitX < 0;
    public string Label => IsPlain ? "plain" : IsSplit ? "split" : MaxMembers > 0 ? $"{SplitX}x{SplitY}m{MaxMembers}" : $"{SplitX}x{SplitY}";
}

/// <summary>2.7.29 (Jüri 14.10): TwinLine between SOME parts. The solver knows one spacing only (<c>item_item_minimum_spacing</c>, engines/packingsolver
/// irregular/instance.hpp; no per item or per pair spacing). So the copies of a TwinLine part are laid out beforehand in a grid at the beam
/// width, the grid is one multi-shape item for the solver (an item with several shapes is rigid, like a part with islands) and the solver keeps the
/// ordinary spacing between that item and everything else. After the solve the blocks are expanded to the real parts (<see cref="TwinLinePlan.Expand"/>).
/// Two TwinLine parts are therefore at the beam width only inside a block; every other pair is at the ordinary spacing or more – never closer than required.</summary>
public static class TwinLineBlocks
{
    /// <summary>Parts whose outer edge fills less than this share of its box are not made into blocks (a grid of boxes would waste the sheet).</summary>
    public const double MinFillRatio = 0.8;

    public static TwinLinePlan Plan(IReadOnlyList<Part> parts, IReadOnlyList<(double Width, double Height, string Name)> sheets,
        NestRules rules, TwinLineBlockOptions? options = null)
    {
        options ??= new TwinLineBlockOptions();
        var solver = new List<Part>();
        var blocks = new Dictionary<string, TwinLineBlock>();
        var notes = new List<string>();
        if (!rules.TwinLine || sheets.Count == 0)
            return new(parts.ToList(), blocks, notes, options);
        var largest = sheets.OrderByDescending(s => s.Width * s.Height).First();
        double usableW = Math.Max(0, largest.Width - 2 * rules.Margin), usableH = Math.Max(0, largest.Height - 2 * rules.Margin);
        if (usableW < usableH) (usableW, usableH) = (usableH, usableW); // long side first; the block may be turned by the solver
        double beam = rules.BeamMm, gap = rules.Gap;
        var memberCache = new Dictionary<string, List<Point2D>>();

        foreach (var part in parts)
        {
            int n = Math.Max(0, part.Quantity);
            if (!(rules.TwinLine && part.TwinLineAllowed) || n < 2 || TwinLineRule.FillRatio(part.Outlines) < MinFillRatio)
            {
                solver.Add(part);
                continue;
            }
            NestGeometry.Shape shape;
            try { shape = PartPlacement.Shape(part, 0, false, false, true, true); }
            catch (ArgumentException) { solver.Add(part); continue; }
            double w = shape.Width, h = shape.Height;
            if (!(w > 1e-6 && h > 1e-6)) { solver.Add(part); continue; }
            double pw = w + beam, ph = h + beam;
            double targetW = (usableW - (options.SplitX - 1) * gap) / Math.Max(1, options.SplitX);
            double targetH = (usableH - (options.SplitY - 1) * gap) / Math.Max(1, options.SplitY);
            int maxC = Math.Max(1, (int)Math.Floor((targetW + beam) / pw + 1e-9)), maxR = Math.Max(1, (int)Math.Floor((targetH + beam) / ph + 1e-9));
            // The block turned the other way round (a tall part on a wide sheet) can also use the room: take the better of the two orientations.
            int altC = Math.Max(1, (int)Math.Floor((targetH + beam) / pw + 1e-9)), altR = Math.Max(1, (int)Math.Floor((targetW + beam) / ph + 1e-9));
            if (altC * altR > maxC * maxR) { maxC = altC; maxR = altR; }
            // Few copies per block: shrink the longer side (in millimetres) until the block holds at most that many.
            while (options.MaxMembers > 0 && maxC * maxR > options.MaxMembers && (maxC > 1 || maxR > 1))
            {
                if (maxC * pw >= maxR * ph && maxC > 1) maxC--; else if (maxR > 1) maxR--; else maxC--;
            }

            List<(int Columns, int Rows, int Count)>? chosen = null;
            for (int attempt = 0; attempt < 40 && chosen == null; attempt++)
            {
                var layout = Decompose(n, maxC, maxR, pw, ph);
                var made = layout.Where(b => b.Columns * b.Rows >= 2).ToList();
                if (made.Count == 0) break;
                bool fits = made.All(b => FitsASheet(part, shape, b.Columns, b.Rows, beam, sheets, rules, options.RotationStepDeg));
                if (fits) { chosen = layout; break; }
                if (maxC * pw >= maxR * ph && maxC > 1) maxC--; else if (maxR > 1) maxR--; else break;
            }
            if (chosen == null)
            {
                solver.Add(part);
                if (n >= 2) notes.Add($"{part.Name}: TwinLine plokki ei moodustu (detail ei mahu plokina lehele); tavaline vahe.");
                continue;
            }
            int loose = 0;
            foreach (var (c, r, count) in chosen)
            {
                if (c * r < 2) { loose += c * r * count; continue; }
                string id = $"tlb:{part.Id}:{c}x{r}";
                var block = Build(part, shape, c, r, beam, id, count, memberCache);
                blocks[id] = block;
                solver.Add(block.Part);
            }
            if (loose > 0)
            {
                var rest = CloneWithQuantity(part, loose);
                solver.Add(rest);
            }
        }
        return new(solver, blocks, notes, options);
    }

    /// <summary>The blocks (columns, rows, how many of them) that together hold <paramref name="n"/> copies, with at most maxC × maxR members
    /// per block. Fewest loose copies first (a 1 × 1 "block" is a loose copy), then fewest blocks, then the squarest block in millimetres.</summary>
    public static List<(int Columns, int Rows, int Count)> Decompose(int n, int maxC, int maxR, double pw, double ph)
    {
        List<(int, int, int)>? best = null;
        (int Loose, int Blocks, double Aspect) bestScore = (int.MaxValue, int.MaxValue, double.MaxValue);
        for (int c = 1; c <= maxC; c++)
            for (int r = 1; r <= maxR; r++)
            {
                int k = c * r;
                if (k > n) continue;
                if (k < 2 && !(c == 1 && r == 1 && best == null)) continue;
                var layout = new List<(int, int, int)>();
                int q = n / k, rem = n % k;
                int loose = 0, blocks = 0;
                if (q > 0) { layout.Add((c, r, q)); if (k < 2) loose += q; else blocks += q; }
                int rows = rem / c, partial = rem % c;
                if (rows > 0) { layout.Add((c, rows, 1)); if (c * rows < 2) loose += c * rows; else blocks++; }
                if (partial > 0) { layout.Add((partial, 1, 1)); if (partial < 2) loose += partial; else blocks++; }
                double aspect = Math.Abs(c * pw - r * ph) / Math.Max(1e-9, Math.Max(c * pw, r * ph));
                var score = (loose, blocks, aspect);
                if (best == null || score.loose < bestScore.Loose
                    || score.loose == bestScore.Loose && (score.blocks < bestScore.Blocks
                        || score.blocks == bestScore.Blocks && score.aspect < bestScore.Aspect - 1e-9))
                {
                    best = layout; bestScore = score;
                }
            }
        return best ?? new() { (1, 1, n) };
    }

    private static bool FitsASheet(Part source, NestGeometry.Shape member, int c, int r, double beam,
        IReadOnlyList<(double Width, double Height, string Name)> sheets, NestRules rules, int rotStep)
    {
        double bw = c * member.Width + (c - 1) * beam, bh = r * member.Height + (r - 1) * beam;
        var angles = NestAngles.Candidates(new IReadOnlyList<Point2D>[] { new Point2D[] { new(0, 0), new(bw, 0), new(bw, bh), new(0, bh) } },
            Math.Clamp(rotStep, 1, 360), rules.AnglesFor(source));
        foreach (var a in angles)
        {
            double rad = a * Math.PI / 180, cs = Math.Abs(Math.Cos(rad)), sn = Math.Abs(Math.Sin(rad));
            double fw = bw * cs + bh * sn, fh = bw * sn + bh * cs;
            foreach (var s in sheets)
                if (fw <= s.Width - 2 * rules.Margin + 1e-9 && fh <= s.Height - 2 * rules.Margin + 1e-9) return true;
        }
        return false;
    }

    private static TwinLineBlock Build(Part source, NestGeometry.Shape shape, int c, int r, double beam, string id, int count,
        Dictionary<string, List<Point2D>> memberCache)
    {
        double pw = shape.Width + beam, ph = shape.Height + beam;
        var members = new List<TwinLineMember>(c * r);
        var rings = new List<List<Point2D>>();
        var openCuts = new List<PartPath>();
        var engravings = new List<PartPath>();
        for (int j = 0; j < r; j++)
            for (int i = 0; i < c; i++)
            {
                double ox = i * pw, oy = j * ph;
                members.Add(new(source, ox, oy));
                var memberPlacement = new PlacedPart { Part=source, X=ox, Y=oy };
                openCuts.AddRange(PartPlacement.SheetPaths(memberPlacement,source.OpenCutPaths));
                engravings.AddRange(PartPlacement.SheetPaths(memberPlacement,source.EngravingPaths));
                foreach (var ring in shape.Rings)
                    rings.Add(ring.Select(p => new Point2D(p.X + ox, p.Y + oy)).ToList());
            }
        double bw = c * shape.Width + (c - 1) * beam, bh = r * shape.Height + (r - 1) * beam;
        double net = NestGeometry.NetArea(source) * c * r;
        var part = new Part
        {
            Id = id,
            Name = $"{source.Name} [{c}×{r}]",
            WidthMm = bw,
            HeightMm = bh,
            ThicknessMm = source.ThicknessMm,
            Quantity = count,
            MaterialKey = source.MaterialKey,
            ColorIndex = source.ColorIndex,
            FilePath = source.FilePath,
            SourceType = "TwinLineBlock",
            Outlines = rings,
            OpenCutPaths = openCuts,
            EngravingPaths = engravings,
            IncludeInterior = source.IncludeInterior,
            Mirrorable = source.Mirrorable,
            AllowedAngles = source.AllowedAngles,
            AllowPartsInHoles = source.AllowPartsInHoles,
            TwinLineSetting = true,
            SourceMeta = new Dictionary<string, object> { ["net_area_mm2"] = net },
        };
        var memberPoints = shape.Rings.SelectMany(p => p).ToList();
        var hull = Hull(rings.SelectMany(p => p).ToList());
        return new TwinLineBlock
        {
            Part = part, Source = source, Members = members, Columns = c, Rows = r, Width = bw, Height = bh,
            Hull = hull, MemberHull = Hull(memberPoints)
        };
    }

    internal static Part CloneWithQuantity(Part part, int quantity)
    {
        var clone = JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(part))!;
        clone.Quantity = quantity;
        return clone;
    }

    /// <summary>Andrew's monotone chain; collinear points dropped. Fewer than 3 distinct points are returned as they are.</summary>
    internal static List<Point2D> Hull(IReadOnlyList<Point2D> points)
    {
        var p = points.OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count < 3) return p;
        static double Cross(Point2D o, Point2D a, Point2D b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var lower = new List<Point2D>();
        foreach (var q in p)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], q) <= 0) lower.RemoveAt(lower.Count - 1);
            lower.Add(q);
        }
        var upper = new List<Point2D>();
        for (int i = p.Count - 1; i >= 0; i--)
        {
            var q = p[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], q) <= 0) upper.RemoveAt(upper.Count - 1);
            upper.Add(q);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }
}

/// <summary>The parts the solver gets (blocks and untouched parts) and how to turn its layouts back into real parts.</summary>
public sealed class TwinLinePlan
{
    internal TwinLinePlan(IReadOnlyList<Part> solverParts, IReadOnlyDictionary<string, TwinLineBlock> blocks, IReadOnlyList<string> notes,
        TwinLineBlockOptions options)
    {
        SolverParts = solverParts; Blocks = blocks; Notes = notes; Options = options;
    }

    public IReadOnlyList<Part> SolverParts { get; }
    public IReadOnlyDictionary<string, TwinLineBlock> Blocks { get; }
    public IReadOnlyList<string> Notes { get; }
    public TwinLineBlockOptions Options { get; }
    public bool HasBlocks => Blocks.Count > 0;
    /// <summary>Copies that sit in a block (all blocks, with their quantities).</summary>
    public int BlockedCopies => SolverParts.Where(p => Blocks.ContainsKey(p.Id)).Sum(p => p.Quantity * Blocks[p.Id].Members.Count);

    /// <summary>E.g. "3 plokki: 2×(8×5), 1×(4×1); 40 tk plokkides" for the diagnostics log.</summary>
    public string Describe()
        => HasBlocks
            ? $"{Options.Label}: " + string.Join(", ", SolverParts.Where(p => Blocks.ContainsKey(p.Id)).Select(p => $"{p.Quantity}×({Blocks[p.Id].Columns}×{Blocks[p.Id].Rows})")) + $"; {BlockedCopies} tk plokkides"
            : "plokke ei ole";

    /// <summary>The solver's layouts with every block replaced by its members (same sheets, same order, new objects). Positions follow the block's
    /// rigid transform exactly (rotation, mirror, shape or box as <paramref name="rules"/> says), so the members keep the beam width between them.</summary>
    public List<NestSheet> Expand(IReadOnlyList<NestSheet> sheets, NestRules rules)
    {
        var result = new List<NestSheet>(sheets.Count);
        foreach (var sheet in sheets)
        {
            var copy = new NestSheet { Index = sheet.Index, Width = sheet.Width, Height = sheet.Height, SheetName = sheet.SheetName, RepeatCount = sheet.RepeatCount, RemnantAlongX = sheet.RemnantAlongX, StartCorner = sheet.StartCorner, StockRemnantId = sheet.StockRemnantId, StockRemnantNumber = sheet.StockRemnantNumber };
            foreach (var pp in sheet.PlacedParts)
            {
                if (!Blocks.TryGetValue(pp.Part.Id, out var block))
                {
                    copy.PlacedParts.Add(new PlacedPart
                    {
                        Part = pp.Part, SheetIndex = pp.SheetIndex, X = pp.X, Y = pp.Y, Width = pp.Width, Height = pp.Height,
                        AngleDegrees = pp.AngleDegrees, Rotated = pp.Rotated, MirrorX = pp.MirrorX, MirrorY = pp.MirrorY
                    });
                    continue;
                }
                copy.PlacedParts.AddRange(ExpandOne(block, pp, rules));
            }
            result.Add(copy);
        }
        return result;
    }

    /// <summary>The members of one placed block as placed parts.</summary>
    public static List<PlacedPart> ExpandOne(TwinLineBlock block, PlacedPart pp, NestRules rules)
    {
        double rad = AngleRange.Normalize(pp.AngleDegrees) * Math.PI / 180, cos = Math.Cos(rad), sin = Math.Sin(rad);
        double W = block.Width, H = block.Height;
        (double X, double Y) Raw(double x, double y)
        {
            x = pp.MirrorX ? W - x : x;
            y = pp.MirrorY ? H - y : y;
            return (x * cos - y * sin, x * sin + y * cos);
        }
        // Shape or box of the block: the points whose smallest rotated coordinates are the footprint corner (Build's normalisation).
        IEnumerable<Point2D> BlockPoints() => rules.TrueShape ? block.Hull : new Point2D[] { new(0, 0), new(W, 0), new(W, H), new(0, H) };
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        foreach (var p in BlockPoints())
        {
            var (rx, ry) = Raw(p.X, p.Y);
            minX = Math.Min(minX, rx); minY = Math.Min(minY, ry);
        }
        var shape = PartPlacement.Shape(block.Source, 0, false, false, true, true);
        double mw = shape.Width, mh = shape.Height;
        IEnumerable<Point2D> MemberPoints() => rules.TrueShape ? block.MemberHull : new Point2D[] { new(0, 0), new(mw, 0), new(mw, mh), new(0, mh) };
        var placed = new List<PlacedPart>(block.Members.Count);
        foreach (var m in block.Members)
        {
            double x0 = double.PositiveInfinity, y0 = double.PositiveInfinity;
            foreach (var p in MemberPoints())
            {
                var (rx, ry) = Raw(p.X + m.OffsetX, p.Y + m.OffsetY);
                x0 = Math.Min(x0, rx - minX); y0 = Math.Min(y0, ry - minY);
            }
            var member = new PlacedPart { Part = m.Part, SheetIndex = pp.SheetIndex };
            PartPlacement.Apply(member, pp.AngleDegrees, pp.MirrorX, pp.MirrorY);
            member.X = pp.X + x0;
            member.Y = pp.Y + y0;
            placed.Add(member);
        }
        return placed;
    }
}
