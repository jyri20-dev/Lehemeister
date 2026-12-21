using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>Closed rings and open chains found in the cut geometry, with what was cleaned up on the way.</summary>
internal sealed class DxfContourSet
{
    /// <summary>Closed rings; the first point is not repeated.</summary>
    public List<List<Point2D>> Rings { get; } = new();
    public List<IReadOnlyList<string>> RingSourceObjectIds { get; } = new();
    public List<IReadOnlyList<string>> OpenSourceObjectIds { get; } = new();
    /// <summary>Sources with any geometry trimmed; an ID can also contribute surviving contour edges.</summary>
    public HashSet<string> RemovedSourceObjectIds { get; } = new(StringComparer.Ordinal);
    /// <summary>Even-odd nesting depth per ring: 0 = outer boundary, 1 = hole, 2 = island in a hole.</summary>
    public List<int> Depth { get; } = new();
    public List<List<Point2D>> OpenChains { get; } = new();
    /// <summary>Per open chain: every vertex lies inside or on an outer boundary.</summary>
    public List<bool> OpenInside { get; } = new();
    public int DuplicateSegments { get; set; }
    public double DuplicateLength { get; set; }
    public int DuplicateRings { get; set; }
    public int GapsClosed { get; set; }
    public double MaxGapClosed { get; set; }
    public int StubsRemoved { get; set; }
    public double StubLength { get; set; }
    public int BranchNodes { get; set; }
    public int Crossings { get; set; }
}

/// <summary>Builds contours from polylines as a planar graph instead of greedy chaining:
/// endpoints snap through a spatial hash (0.01 mm), identical and collinear-overlapping segments are
/// merged, T-junctions are split, chain-end gaps up to 0.25 mm (or the caller's tolerance) are closed, dangling lines are peeled off
/// as open chains, and each remaining component yields its outer boundary (rightmost-turn walk) until
/// only simple cycles are left; a contour stops when it closes. Neighbour searches go through an adaptive
/// grid and bounding-box indexes, so the work grows with the local density, not with the square of the file.
/// Graphs whose faces nest very deep still take a pass over the graph per level, and the work is capped:
/// beyond <see cref="MaxPairTests"/> or <see cref="MaxExtractWork"/> the import fails with a clear message
/// instead of hanging.</summary>
internal static class DxfContourBuilder
{
    public const double SnapTol = 0.01;
    public const double CloseTol = 0.25;
    /// <summary>Open lines this close to a closed contour are the same edge drawn with another tessellation.</summary>
    public const double OnContourTol = 0.05;
    /// <summary>Smallest root grid cell (mm). Root cells are powers of two, so quadrant sizes and leaf lookups are exact.</summary>
    private const double GridCell = 4.0;
    /// <summary>Most segment pairs the crossing search may test in one import.</summary>
    private const long MaxPairTests = 200_000_000;
    /// <summary>Most node visits the contour extraction may spend (one pass over the graph per nesting level).</summary>
    private const long MaxExtractWork = 400_000_000;
    private const string TooDense = "Joonis on liiga tihe või keerukas (väga palju üksteise lähedal või sees olevaid jooni). " +
        "Puhasta joonis või vali ainult detaili kiht.";
    private const string TooDenseEn = "The drawing is too dense or complex (very many lines close to each other or inside each other). " +
        "Clean the drawing or choose only the layer of the part.";

    private sealed class Graph
    {
        public readonly List<(double X, double Y)> Nodes = new();
        public readonly List<(int U, int V)> Edges = new();
        public readonly List<bool> Alive = new();
        public readonly Dictionary<(int, int), int> EdgeIndex = new();
        public readonly Dictionary<(int, int), HashSet<string>> EdgeSources = new();
        private readonly Dictionary<(long, long), List<int>> _nodeGrid = new();
        public int Duplicates;
        public double DuplicateLength;

        public int Node(double x, double y)
        {
            long cx = (long)Math.Floor(x / SnapTol), cy = (long)Math.Floor(y / SnapTol);
            int best = -1; double bestD = double.MaxValue;
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (_nodeGrid.TryGetValue((cx + dx, cy + dy), out var list))
                        foreach (int n in list)
                        {
                            double d = Dist(Nodes[n], (x, y));
                            if (d <= SnapTol && d < bestD) { best = n; bestD = d; }
                        }
            if (best >= 0) return best;
            Nodes.Add((x, y));
            if (!_nodeGrid.TryGetValue((cx, cy), out var cell)) _nodeGrid[(cx, cy)] = cell = new List<int>();
            cell.Add(Nodes.Count - 1);
            return Nodes.Count - 1;
        }

        public void AddEdge(int u, int v, IEnumerable<string>? sources = null)
        {
            if (u == v) return;
            var key = u < v ? (u, v) : (v, u);
            if (sources != null)
            {
                var ids = sources as IReadOnlyCollection<string> ?? sources.ToArray();
                if (ids.Count > 0)
                {
                    if (!EdgeSources.TryGetValue(key, out var provenance)) EdgeSources[key] = provenance = new HashSet<string>(StringComparer.Ordinal);
                    provenance.UnionWith(ids);
                }
            }
            if (EdgeIndex.TryGetValue(key, out int existing) && Alive[existing])
            {
                Duplicates++;
                DuplicateLength += Dist(Nodes[u], Nodes[v]);
                return;
            }
            EdgeIndex[key] = Edges.Count;
            Edges.Add(key);
            Alive.Add(true);
        }

        public IReadOnlyCollection<string> Sources(int u, int v)
            => EdgeSources.TryGetValue((Math.Min(u,v),Math.Max(u,v)), out var ids) ? ids : Array.Empty<string>();

        public void Kill(int e)
        {
            Alive[e] = false;
            EdgeIndex.Remove(Edges[e]);
        }
    }

    public static DxfContourSet Build(IReadOnlyList<DxfPath> paths, CancellationToken ct, double closeTol = CloseTol)
    {
        var g = new Graph();
        var set = new DxfContourSet();
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            var ids = path.Points.Select(p => g.Node(p.X, p.Y)).ToList();
            for (int i = 1; i < ids.Count; i++)
            {
                if(ids[i-1]==ids[i]&&Dist(path.Points[i-1],path.Points[i])>1e-12)set.RemovedSourceObjectIds.UnionWith(path.SourceObjectIds);
                g.AddEdge(ids[i - 1], ids[i], path.SourceObjectIds);
            }
            if (path.Closed && ids.Count > 2)
            {
                if(ids[^1]==ids[0]&&Dist(path.Points[^1],path.Points[0])>1e-12)set.RemovedSourceObjectIds.UnionWith(path.SourceObjectIds);
                g.AddEdge(ids[^1], ids[0], path.SourceObjectIds);
            }
        }
        // Planarize first: crossing lines (e.g. corner overshoots) meet at a node, touching ends split the edge.
        var crossingNodes = SplitCrossings(g, ct);
        SplitTJunctions(g, ct);
        RemoveStubs(g, set, closeTol);
        CloseGaps(g, set, closeTol);
        set.DuplicateSegments = g.Duplicates;
        set.DuplicateLength = g.DuplicateLength;

        var (ringNodes, openEdges, branchNodes) = Extract(g, ct);
        set.BranchNodes = branchNodes;

        var allRings = ringNodes.Select(r => r.Select(n => new Point2D(g.Nodes[n].X, g.Nodes[n].Y)).ToList()).ToList();
        var kept = RemoveDuplicateRings(allRings, set);
        var rings = kept.Select(r => allRings[r]).ToList();
        // Slivers between two nearly coincident contours (mean width under the closing tolerance) are not a crossing.
        set.Crossings = CountCrossings(crossingNodes, kept.Where(r => 2 * Math.Abs(SignedArea(allRings[r])) >= closeTol * Length(allRings[r], true))
            .Select(r => ringNodes[r]));
        var chains = OpenChains(g, openEdges);

        // Open lines lying on a closed contour are that contour drawn twice.
        var ringGrid = new SegmentGrid(SegmentGrid.RootCellFor(rings.SelectMany(r => r.Select((p, i) => Dist(p, r[(i + 1) % r.Count])))));
        for (int r = 0; r < rings.Count; r++)
            for (int i = 0; i < rings[r].Count; i++)
                ringGrid.Add(rings[r][i], rings[r][(i + 1) % rings[r].Count], OnContourTol);
        foreach (var chain in chains)
        {
            double length = Length(chain, false);
            if (chain.All(p => ringGrid.Near(p, OnContourTol)) && SegmentsNear(chain, ringGrid))
            {
                set.RemovedSourceObjectIds.UnionWith(SourceIds(chain,false));
                set.DuplicateSegments += chain.Count - 1;
                set.DuplicateLength += length;
                continue;
            }
            // Corner overshoots and specks are not cut: a chain no longer than the closing tolerance.
            if (length <= closeTol)
            {
                set.RemovedSourceObjectIds.UnionWith(SourceIds(chain,false));
                set.StubsRemoved++;
                set.StubLength += length;
                continue;
            }
            set.OpenChains.Add(chain);
            set.OpenSourceObjectIds.Add(SourceIds(chain, false));
        }

        IReadOnlyList<string> SourceIds(List<Point2D> points, bool closed)
        {
            if (g.EdgeSources.Count == 0) return Array.Empty<string>();
            var provenance = new HashSet<string>(StringComparer.Ordinal);
            for (int i=0;i<points.Count-(closed?0:1);i++)
            {
                int a=g.Node(points[i].X,points[i].Y),b=g.Node(points[(i+1)%points.Count].X,points[(i+1)%points.Count].Y);
                if(g.EdgeSources.TryGetValue((Math.Min(a,b),Math.Max(a,b)),out var sourceIds))provenance.UnionWith(sourceIds);
            }
            return Array.AsReadOnly(provenance.OrderBy(id=>id,StringComparer.Ordinal).ToArray());
        }
        foreach (var ring in rings) { set.Rings.Add(ring); set.RingSourceObjectIds.Add(SourceIds(ring,true)); }
        ComputeDepth(set);
        var outers = Enumerable.Range(0, set.Rings.Count).Where(i => set.Depth[i] % 2 == 0)
            .Select(i => (Ring: set.Rings[i], Box: Box(set.Rings[i]))).ToList();
        foreach (var chain in set.OpenChains)
            set.OpenInside.Add(chain.All(p => outers.Any(o => o.Box.MinX - OnContourTol <= p.X && p.X <= o.Box.MaxX + OnContourTol
                && o.Box.MinY - OnContourTol <= p.Y && p.Y <= o.Box.MaxY + OnContourTol && InsideOrOn(o.Ring, p, OnContourTol))));
        return set;
    }

    /// <summary>Splits both segments at every proper crossing, so the graph is planar, and returns the crossing
    /// nodes. Each pair is decided only in the grid leaf that holds its crossing point, so no pair is split twice
    /// and no set of tested pairs is kept.</summary>
    private static HashSet<int> SplitCrossings(Graph g, CancellationToken ct)
    {
        var grid = new SegmentGrid(RootCell(g));
        int edgeCount = g.Edges.Count;
        for (int e = 0; e < edgeCount; e++)
            if (g.Alive[e]) grid.Add(ToPoint(g.Nodes[g.Edges[e].U]), ToPoint(g.Nodes[g.Edges[e].V]), 0, e);
        var hits = new Dictionary<int, List<(double T, double X, double Y)>>();
        long tests = 0;
        foreach (var (cell, cx, cy, size) in grid.Leaves())
        {
            ct.ThrowIfCancellationRequested();
            tests += (long)cell.Count * (cell.Count - 1) / 2;
            if (tests > MaxPairTests) throw new DxfTooComplexException(TooDense, TooDenseEn);
            for (int i = 0; i < cell.Count; i++)
                for (int j = i + 1; j < cell.Count; j++)
                {
                    int e1 = Math.Min(cell[i], cell[j]), e2 = Math.Max(cell[i], cell[j]);
                    var (u1, v1) = g.Edges[e1]; var (u2, v2) = g.Edges[e2];
                    if (u1 == u2 || u1 == v2 || v1 == u2 || v1 == v2) continue;
                    var a = g.Nodes[u1]; var b = g.Nodes[v1]; var c = g.Nodes[u2]; var d = g.Nodes[v2];
                    double d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
                    if (!(((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)))) continue;
                    double t = d1 / (d1 - d2), s = d3 / (d3 - d4);
                    double x = a.X + t * (b.X - a.X), y = a.Y + t * (b.Y - a.Y);
                    if ((long)Math.Floor(x / size) != cx || (long)Math.Floor(y / size) != cy) continue;
                    if (!hits.TryGetValue(e1, out var l1)) hits[e1] = l1 = new List<(double, double, double)>();
                    if (!hits.TryGetValue(e2, out var l2)) hits[e2] = l2 = new List<(double, double, double)>();
                    l1.Add((t, x, y)); l2.Add((s, x, y));
                }
        }
        var crossings = new HashSet<int>();
        foreach (var (e, list) in hits)
        {
            var (u, v) = g.Edges[e];
            var nodes = list.OrderBy(h => h.T).Select(h => g.Node(h.X, h.Y)).ToList();
            crossings.UnionWith(nodes);
            var sources = g.Sources(u,v).ToArray();
            g.Kill(e);
            int prev = u;
            foreach (int node in nodes) { g.AddEdge(prev, node, sources); prev = node; }
            g.AddEdge(prev, v, sources);
        }
        return crossings;
    }

    /// <summary>Closed contours that cross each other: a crossing node on two surviving rings (a simple ring cannot
    /// pass a node twice). Corner overshoots and open lines across a contour leave the node on one ring only; the
    /// same contour drawn twice with another tessellation collapses to one ring before this count, and a coarser copy
    /// leaves only slivers, which the caller does not pass in.</summary>
    private static int CountCrossings(HashSet<int> crossingNodes, IEnumerable<List<int>> rings)
    {
        if (crossingNodes.Count == 0) return 0;
        var onRings = new Dictionary<int, int>();
        foreach (var ring in rings)
            foreach (int n in ring)
                if (crossingNodes.Contains(n)) onRings[n] = onRings.GetValueOrDefault(n) + 1;
        return onRings.Count(kv => kv.Value >= 2);
    }

    /// <summary>Removes dangling pieces no longer than the closing tolerance that hang off a junction
    /// (corner overshoots) or float alone (specks). Laser CAM does not cut them.</summary>
    private static void RemoveStubs(Graph g, DxfContourSet set, double closeTol)
    {
        var adjacency = new Dictionary<int, List<int>>();
        for (int e = 0; e < g.Edges.Count; e++)
        {
            if (!g.Alive[e]) continue;
            foreach (int n in new[] { g.Edges[e].U, g.Edges[e].V })
            {
                if (!adjacency.TryGetValue(n, out var list)) adjacency[n] = list = new List<int>();
                list.Add(e);
            }
        }
        int Degree(int n) => adjacency.TryGetValue(n, out var l) ? l.Count(e => g.Alive[e]) : 0;
        foreach (int leaf in adjacency.Keys.Where(n => Degree(n) == 1).ToList())
        {
            if (Degree(leaf) != 1) continue;
            var path = new List<int>();
            double length = 0;
            int cur = leaf, prevEdge = -1;
            while (true)
            {
                int e = adjacency[cur].First(x => g.Alive[x] && x != prevEdge);
                path.Add(e);
                int next = g.Edges[e].U == cur ? g.Edges[e].V : g.Edges[e].U;
                length += Dist(g.Nodes[cur], g.Nodes[next]);
                if (length > closeTol) break;
                int degree = Degree(next);
                if (degree != 2)
                {
                    // Ends at a junction (overshoot) or at another free end (speck).
                    foreach (int x in path)
                    {
                        set.RemovedSourceObjectIds.UnionWith(g.Sources(g.Edges[x].U,g.Edges[x].V));
                        g.Kill(x);
                    }
                    set.StubsRemoved++;
                    set.StubLength += length;
                    break;
                }
                prevEdge = e; cur = next;
            }
        }
    }

    private static void SplitTJunctions(Graph g, CancellationToken ct)
    {
        var grid = new SegmentGrid(RootCell(g));
        int edgeCount = g.Edges.Count;
        for (int e = 0; e < edgeCount; e++)
        {
            if (!g.Alive[e]) continue;
            var (u, v) = g.Edges[e];
            grid.Add(ToPoint(g.Nodes[u]), ToPoint(g.Nodes[v]), SnapTol, e);
        }
        var splits = new Dictionary<int, List<(double T, int Node)>>();
        for (int n = 0; n < g.Nodes.Count; n++)
        {
            if ((n & 1023) == 0) ct.ThrowIfCancellationRequested();
            var p = g.Nodes[n];
            foreach (int e in grid.Candidates(p.X, p.Y))
            {
                var (u, v) = g.Edges[e];
                if (u == n || v == n) continue;
                var a = g.Nodes[u]; var b = g.Nodes[v];
                double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
                if (len2 < 1e-18) continue;
                double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
                if (t <= 0 || t >= 1) continue;
                double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
                if (ex * ex + ey * ey > SnapTol * SnapTol) continue;
                if (Dist(p, a) <= SnapTol || Dist(p, b) <= SnapTol) continue;
                if (!splits.TryGetValue(e, out var list)) splits[e] = list = new List<(double, int)>();
                list.Add((t, n));
            }
        }
        foreach (var (e, list) in splits)
        {
            if (!g.Alive[e]) continue;
            var (u, v) = g.Edges[e];
            var sources = g.Sources(u,v).ToArray();
            g.Kill(e);
            int prev = u;
            foreach (var (_, node) in list.OrderBy(s => s.T))
            {
                g.AddEdge(prev, node, sources);
                prev = node;
            }
            g.AddEdge(prev, v, sources);
        }
    }

    private static void CloseGaps(Graph g, DxfContourSet set, double closeTol)
    {
        var degree = Degrees(g);
        var leaves = Enumerable.Range(0, g.Nodes.Count).Where(n => degree[n] == 1).ToList();
        if (leaves.Count < 2) return;
        var cells = new Dictionary<(long, long), List<int>>();
        foreach (int n in leaves)
        {
            var key = ((long)Math.Floor(g.Nodes[n].X / closeTol), (long)Math.Floor(g.Nodes[n].Y / closeTol));
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
            list.Add(n);
        }
        var candidates = new List<(double D, int A, int B)>();
        foreach (int n in leaves)
        {
            var p = g.Nodes[n];
            long cx = (long)Math.Floor(p.X / closeTol), cy = (long)Math.Floor(p.Y / closeTol);
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((cx + dx, cy + dy), out var list))
                        foreach (int m in list)
                        {
                            if (m <= n) continue;
                            double d = Dist(p, g.Nodes[m]);
                            if (d <= closeTol && !g.EdgeIndex.ContainsKey((n, m))) candidates.Add((d, n, m));
                        }
        }
        var nodeSources = new Dictionary<int, HashSet<string>>();
        if (g.EdgeSources.Count > 0)
            for (int i=0;i<g.Edges.Count;i++) if (g.Alive[i])
                foreach (int node in new[]{g.Edges[i].U,g.Edges[i].V})
                {
                    if (!nodeSources.TryGetValue(node,out var ids)) nodeSources[node] = ids = new HashSet<string>(StringComparer.Ordinal);
                    ids.UnionWith(g.Sources(g.Edges[i].U,g.Edges[i].V));
                }
        var used = new HashSet<int>();
        foreach (var (d, a, b) in candidates.OrderBy(c => c.D))
        {
            if (used.Contains(a) || used.Contains(b)) continue;
            used.Add(a); used.Add(b);
            var sources = (nodeSources.TryGetValue(a,out var aIds)?aIds:Enumerable.Empty<string>())
                .Concat(nodeSources.TryGetValue(b,out var bIds)?bIds:Enumerable.Empty<string>());
            g.AddEdge(a, b, sources);
            set.GapsClosed++;
            set.MaxGapClosed = Math.Max(set.MaxGapClosed, d);
        }
    }

    private static double RootCell(Graph g)
        => SegmentGrid.RootCellFor(Enumerable.Range(0, g.Edges.Count).Where(e => g.Alive[e]).Select(e => Dist(g.Nodes[g.Edges[e].U], g.Nodes[g.Edges[e].V])));

    private static int[] Degrees(Graph g)
    {
        var degree = new int[g.Nodes.Count];
        for (int e = 0; e < g.Edges.Count; e++)
            if (g.Alive[e]) { degree[g.Edges[e].U]++; degree[g.Edges[e].V]++; }
        return degree;
    }

    private static (List<List<int>> Rings, List<int> Open, int BranchNodes) Extract(Graph g, CancellationToken ct)
    {
        var adjacency = new List<int>[g.Nodes.Count];
        for (int n = 0; n < adjacency.Length; n++) adjacency[n] = new List<int>();
        for (int e = 0; e < g.Edges.Count; e++)
            if (g.Alive[e]) { adjacency[g.Edges[e].U].Add(e); adjacency[g.Edges[e].V].Add(e); }
        var degree = Degrees(g);
        var rings = new List<List<int>>();
        var open = new List<int>();
        int branchNodes = -1;
        int alive = g.Alive.Count(a => a);

        void Remove(int e)
        {
            g.Kill(e);
            degree[g.Edges[e].U]--; degree[g.Edges[e].V]--;
            alive--;
        }
        int Other(int e, int n) => g.Edges[e].U == n ? g.Edges[e].V : g.Edges[e].U;
        IEnumerable<int> AliveEdges(int n) => adjacency[n].Where(e => g.Alive[e]);

        long work = 0;
        while (alive > 0)
        {
            ct.ThrowIfCancellationRequested();
            work += g.Nodes.Count + g.Edges.Count;
            if (work > MaxExtractWork) throw new DxfTooComplexException(TooDense, TooDenseEn);
            // Peel dangling lines: they cannot bound a region.
            var queue = new Queue<int>(Enumerable.Range(0, g.Nodes.Count).Where(n => degree[n] == 1));
            while (queue.Count > 0)
            {
                int n = queue.Dequeue();
                if (degree[n] != 1) continue;
                int e = AliveEdges(n).First();
                int other = Other(e, n);
                Remove(e);
                open.Add(e);
                if (degree[other] == 1) queue.Enqueue(other);
            }
            if (branchNodes < 0) branchNodes = degree.Count(d => d >= 3);
            if (alive == 0) break;

            bool progress = false;
            var seen = new bool[g.Nodes.Count];
            for (int s = 0; s < g.Nodes.Count; s++)
            {
                if (seen[s] || degree[s] == 0) continue;
                var component = new List<int>();
                var stack = new Stack<int>();
                stack.Push(s); seen[s] = true;
                while (stack.Count > 0)
                {
                    int n = stack.Pop();
                    component.Add(n);
                    foreach (int e in AliveEdges(n))
                    {
                        int m = Other(e, n);
                        if (!seen[m]) { seen[m] = true; stack.Push(m); }
                    }
                }
                var boundary = OuterBoundary(g, component, adjacency);
                foreach (var cycle in SimpleCycles(boundary))
                {
                    if (cycle.Count < 3 || Math.Abs(SignedArea(cycle.Select(n => g.Nodes[n]).ToList())) < 1e-9) continue;
                    for (int i = 0; i < cycle.Count; i++)
                    {
                        int a = cycle[i], b = cycle[(i + 1) % cycle.Count];
                        if (g.EdgeIndex.TryGetValue(a < b ? (a, b) : (b, a), out int e) && g.Alive[e]) Remove(e);
                    }
                    rings.Add(cycle);
                    progress = true;
                }
            }
            if (!progress)
            {
                // Only zero-area loops are left: keep them as open geometry.
                for (int e = 0; e < g.Edges.Count; e++)
                    if (g.Alive[e]) { Remove(e); open.Add(e); }
            }
        }
        return (rings, open, Math.Max(0, branchNodes));
    }

    /// <summary>Walks the outer face of a component counter-clockwise: start at the lowest-leftmost node on
    /// its lowest-angle edge and always take the rightmost turn. Simple cycles come back unchanged.</summary>
    private static List<int> OuterBoundary(Graph g, List<int> component, List<int>[] adjacency)
    {
        int start = component[0];
        foreach (int n in component)
            if (g.Nodes[n].Y < g.Nodes[start].Y || (g.Nodes[n].Y == g.Nodes[start].Y && g.Nodes[n].X < g.Nodes[start].X)) start = n;
        int Other(int e, int n) => g.Edges[e].U == n ? g.Edges[e].V : g.Edges[e].U;
        double Angle(int from, int to) => Math.Atan2(g.Nodes[to].Y - g.Nodes[from].Y, g.Nodes[to].X - g.Nodes[from].X);

        int first = adjacency[start].Where(e => g.Alive[e]).Select(e => Other(e, start))
            .OrderBy(m => { double a = Angle(start, m); return a < 0 ? a + 2 * Math.PI : a; }).First();
        var sequence = new List<int> { start };
        int prev = start, cur = first;
        int limit = 2 * g.Edges.Count + 4;
        while (limit-- > 0)
        {
            if (cur == start)
            {
                // Closed only when the walk would leave start along the first edge again.
                int nextFromStart = NextRightmost(prev, start);
                if (nextFromStart == first) break;
                sequence.Add(start);
                prev = start; cur = nextFromStart;
                continue;
            }
            sequence.Add(cur);
            int next = NextRightmost(prev, cur);
            prev = cur; cur = next;
        }
        return sequence;

        int NextRightmost(int from, int at)
        {
            double back = Angle(at, from);
            int best = from; double bestTurn = double.MaxValue;
            foreach (int e in adjacency[at])
            {
                if (!g.Alive[e]) continue;
                int m = Other(e, at);
                if (m == from) continue;
                double turn = Angle(at, m) - back;
                while (turn <= 0) turn += 2 * Math.PI;
                while (turn > 2 * Math.PI) turn -= 2 * Math.PI;
                if (turn < bestTurn) { bestTurn = turn; best = m; }
            }
            return best;
        }
    }

    /// <summary>Splits a closed walk at repeated nodes into simple cycles.</summary>
    private static List<List<int>> SimpleCycles(List<int> walk)
    {
        var cycles = new List<List<int>>();
        var stack = new List<int>();
        var position = new Dictionary<int, int>();
        foreach (int n in walk)
        {
            if (position.TryGetValue(n, out int p))
            {
                cycles.Add(stack.GetRange(p, stack.Count - p));
                for (int i = stack.Count - 1; i > p; i--) position.Remove(stack[i]);
                stack.RemoveRange(p + 1, stack.Count - p - 1);
            }
            else
            {
                position[n] = stack.Count;
                stack.Add(n);
            }
        }
        if (stack.Count > 0) cycles.Add(stack);
        return cycles;
    }

    private static List<List<Point2D>> OpenChains(Graph g, List<int> openEdges)
    {
        var adjacency = new Dictionary<int, List<int>>();
        foreach (int e in openEdges)
        {
            var (u, v) = g.Edges[e];
            if (!adjacency.TryGetValue(u, out var lu)) adjacency[u] = lu = new List<int>();
            if (!adjacency.TryGetValue(v, out var lv)) adjacency[v] = lv = new List<int>();
            lu.Add(e); lv.Add(e);
        }
        var nodeSources = new Dictionary<int, HashSet<string>>();
        if (g.EdgeSources.Count > 0)
            for (int i=0;i<g.Edges.Count;i++) if (g.Alive[i])
                foreach (int node in new[]{g.Edges[i].U,g.Edges[i].V})
                {
                    if (!nodeSources.TryGetValue(node,out var ids)) nodeSources[node] = ids = new HashSet<string>(StringComparer.Ordinal);
                    ids.UnionWith(g.Sources(g.Edges[i].U,g.Edges[i].V));
                }
        var used = new HashSet<int>();
        var chains = new List<List<Point2D>>();
        int Other(int e, int n) => g.Edges[e].U == n ? g.Edges[e].V : g.Edges[e].U;

        void Walk(int start, int e)
        {
            var nodes = new List<int> { start };
            int cur = start;
            while (true)
            {
                used.Add(e);
                cur = Other(e, cur);
                nodes.Add(cur);
                if (adjacency[cur].Count != 2) break;
                int next = adjacency[cur].FirstOrDefault(x => !used.Contains(x), -1);
                if (next < 0) break;
                e = next;
            }
            chains.Add(nodes.Select(n => new Point2D(g.Nodes[n].X, g.Nodes[n].Y)).ToList());
        }

        foreach (var (node, edges) in adjacency)
            if (edges.Count != 2)
                foreach (int e in edges)
                    if (!used.Contains(e)) Walk(node, e);
        foreach (var (node, edges) in adjacency)
            foreach (int e in edges)
                if (!used.Contains(e)) Walk(node, e);
        return chains;
    }

    /// <summary>Drops rings that repeat a larger one within <see cref="OnContourTol"/> and returns the indices of
    /// the kept rings, largest first. Rings are looked up by their bounding-box corner, not compared all to all.</summary>
    private static List<int> RemoveDuplicateRings(List<List<Point2D>> rings, DxfContourSet set)
    {
        const double BoxTol = 2 * OnContourTol;
        var boxes = rings.Select(Box).ToList();
        var index = new Dictionary<(long, long), List<int>>();
        var kept = new List<int>();
        foreach (int r in Enumerable.Range(0, rings.Count).OrderByDescending(i => Math.Abs(SignedArea(rings[i]))))
        {
            var b = boxes[r];
            long kx = (long)Math.Floor(b.MinX / BoxTol), ky = (long)Math.Floor(b.MinY / BoxTol);
            bool duplicate = false;
            for (long dx = -1; dx <= 1 && !duplicate; dx++)
                for (long dy = -1; dy <= 1 && !duplicate; dy++)
                {
                    if (!index.TryGetValue((kx + dx, ky + dy), out var list)) continue;
                    foreach (int k in list)
                    {
                        var o = boxes[k];
                        if (Math.Abs(o.MinX - b.MinX) > BoxTol || Math.Abs(o.MinY - b.MinY) > BoxTol
                            || Math.Abs(o.MaxX - b.MaxX) > BoxTol || Math.Abs(o.MaxY - b.MaxY) > BoxTol) continue;
                        if (rings[r].All(p => DistanceToRing(rings[k], p) <= OnContourTol) && rings[k].All(p => DistanceToRing(rings[r], p) <= OnContourTol))
                        {
                            duplicate = true;
                            break;
                        }
                    }
                }
            if (duplicate) { set.DuplicateRings++; continue; }
            kept.Add(r);
            if (!index.TryGetValue((kx, ky), out var cell)) index[(kx, ky)] = cell = new List<int>();
            cell.Add(r);
        }
        return kept;
    }

    /// <summary>Counts for each ring the larger rings that contain it. Candidate containers come from a grid of
    /// bounding boxes: a container's box holds the ring's box, so it is registered in the cell of the ring's box
    /// corner. Boxes spanning more than 64 cells are checked for every ring instead.</summary>
    private static void ComputeDepth(DxfContourSet set)
    {
        const double Pad = 1e-6;
        var info = set.Rings.Select(r => (Area: Math.Abs(SignedArea(r)), Box: Box(r))).ToList();
        var extents = info.Select(i => Math.Max(i.Box.MaxX - i.Box.MinX, i.Box.MaxY - i.Box.MinY)).OrderBy(e => e).ToList();
        double cellSize = Math.Max(1.0, extents.Count > 0 ? 2 * extents[extents.Count / 2] : 1.0);
        long CellOf(double v) => (long)Math.Floor(v / cellSize);
        var grid = new Dictionary<(long, long), List<int>>();
        var large = new List<int>();
        for (int j = 0; j < info.Count; j++)
        {
            var b = info[j].Box;
            long x0 = CellOf(b.MinX - Pad), x1 = CellOf(b.MaxX + Pad), y0 = CellOf(b.MinY - Pad), y1 = CellOf(b.MaxY + Pad);
            if ((x1 - x0 + 1) * (y1 - y0 + 1) > 64) { large.Add(j); continue; }
            for (long x = x0; x <= x1; x++)
                for (long y = y0; y <= y1; y++)
                {
                    if (!grid.TryGetValue((x, y), out var list)) grid[(x, y)] = list = new List<int>();
                    list.Add(j);
                }
        }
        for (int i = 0; i < set.Rings.Count; i++)
        {
            var bi = info[i].Box;
            var candidates = grid.TryGetValue((CellOf(bi.MinX), CellOf(bi.MinY)), out var cell) ? cell.Concat(large) : large;
            int depth = 0;
            foreach (int j in candidates)
            {
                if (i == j || info[j].Area <= info[i].Area) continue;
                var bj = info[j].Box;
                if (bj.MinX > bi.MinX + 1e-9 || bj.MinY > bi.MinY + 1e-9 || bj.MaxX < bi.MaxX - 1e-9 || bj.MaxY < bi.MaxY - 1e-9) continue;
                if (ContainsRing(set.Rings[j], set.Rings[i])) depth++;
            }
            set.Depth.Add(depth);
        }
    }

    public static (double MinX, double MinY, double MaxX, double MaxY) Box(List<Point2D> ring)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in ring)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }
        return (minX, minY, maxX, maxY);
    }

    /// <summary>Ring b is inside ring a: decided by the first vertex of b that is not on a's boundary.</summary>
    public static bool ContainsRing(List<Point2D> a, List<Point2D> b)
    {
        foreach (var p in b)
            if (DistanceToRing(a, p) > 1e-6) return Contains(a, p);
        return false;
    }

    public static bool InsideOrOn(List<Point2D> ring, Point2D p, double tol)
        => Contains(ring, p) || DistanceToRing(ring, p) <= tol;

    private static bool Contains(List<Point2D> r, Point2D p)
    {
        bool inside = false;
        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
            if ((r[i].Y > p.Y) != (r[j].Y > p.Y) && p.X < (r[j].X - r[i].X) * (p.Y - r[i].Y) / (r[j].Y - r[i].Y) + r[i].X)
                inside = !inside;
        return inside;
    }

    public static double DistanceToRing(List<Point2D> ring, Point2D p)
    {
        double best = double.MaxValue;
        for (int i = 0; i < ring.Count; i++)
            best = Math.Min(best, SegmentDistance(p, ring[i], ring[(i + 1) % ring.Count]));
        return best;
    }

    private static bool SegmentsNear(List<Point2D> chain, SegmentGrid grid)
    {
        // Midpoints too, so a chord that cuts across a contour corner is not taken for a duplicate.
        for (int i = 1; i < chain.Count; i++)
            if (!grid.Near(new Point2D((chain[i - 1].X + chain[i].X) / 2, (chain[i - 1].Y + chain[i].Y) / 2), OnContourTol)) return false;
        return true;
    }

    private static double Cross(Point2D a, Point2D b, Point2D p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
    private static double Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) p)
        => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    public static double SignedArea(IReadOnlyList<Point2D> r)
    {
        double sum = 0;
        for (int i = 0; i < r.Count; i++) { var a = r[i]; var b = r[(i + 1) % r.Count]; sum += a.X * b.Y - b.X * a.Y; }
        return sum / 2;
    }

    private static double SignedArea(List<(double X, double Y)> r)
    {
        double sum = 0;
        for (int i = 0; i < r.Count; i++) { var a = r[i]; var b = r[(i + 1) % r.Count]; sum += a.X * b.Y - b.X * a.Y; }
        return sum / 2;
    }

    public static double Length(IReadOnlyList<Point2D> pts, bool closed)
    {
        double d = 0;
        for (int i = 1; i < pts.Count; i++) d += Dist(pts[i - 1], pts[i]);
        if (closed && pts.Count > 2) d += Dist(pts[^1], pts[0]);
        return d;
    }

    private static Point2D ToPoint((double X, double Y) p) => new(p.X, p.Y);
    private static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static double Dist(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double SegmentDistance(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
        double t = len < 1e-24 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
        double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    /// <summary>Adaptive grid of segments. Root cells are at least 4 mm and at least as long as nine segments in ten
    /// (a power of two), so a drawing of long lines does not register each line in thousands of cells; a cell
    /// holding more than <see cref="LeafSize"/> segments is split into quadrants (down to <see cref="MinLeaf"/>),
    /// so dense clusters such as tiny text strokes do not make one cell quadratic. At the root, short
    /// segments register their padded bounding box and long ones the cells along their length (with neighbours);
    /// below it, a segment goes only to the quadrants it actually touches. Leaves partition the plane, and cell
    /// sizes are powers of two, so a point belongs to exactly one leaf.</summary>
    private sealed class SegmentGrid
    {
        private const int LeafSize = 32;
        /// <summary>Smallest quadrant (mm); below it lines through one spot stay together.</summary>
        private const double MinLeaf = GridCell / 4096;
        /// <summary>Guards registration against rounding in computed crossing points.</summary>
        private const double Eps = 1e-7;
        private static readonly List<int> None = new();

        private sealed class Cell
        {
            public List<int> Ids = new();
            public Cell[]? Children;
        }

        private readonly Dictionary<(long, long), Cell> _cells = new();
        private readonly List<(Point2D A, Point2D B, double Pad)> _segments = new();
        private readonly double _root;
        private bool _sealed;

        public SegmentGrid(double rootCell) => _root = rootCell;

        /// <summary>Power of two times <see cref="GridCell"/> covering the 90th percentile of the segment lengths.</summary>
        public static double RootCellFor(IEnumerable<double> lengths)
        {
            var sorted = lengths.Where(double.IsFinite).ToArray();
            if (sorted.Length == 0) return GridCell;
            Array.Sort(sorted);
            double p90 = sorted[(int)(0.9 * (sorted.Length - 1))];
            double cell = GridCell;
            while (cell < p90 && cell < 1 << 24) cell *= 2;
            return cell;
        }

        public void Add(Point2D a, Point2D b, double pad, int id = -1)
        {
            if (_sealed) throw new InvalidOperationException("SegmentGrid on juba jagatud.");
            if (id < 0) id = _segments.Count;
            while (_segments.Count <= id) _segments.Add((a, b, pad));
            _segments[id] = (a, b, pad);
            long x0 = CellOf(Math.Min(a.X, b.X) - pad - Eps), x1 = CellOf(Math.Max(a.X, b.X) + pad + Eps);
            long y0 = CellOf(Math.Min(a.Y, b.Y) - pad - Eps), y1 = CellOf(Math.Max(a.Y, b.Y) + pad + Eps);
            if ((x1 - x0 + 1) * (y1 - y0 + 1) <= 16)
            {
                for (long x = x0; x <= x1; x++)
                    for (long y = y0; y <= y1; y++) Put((x, y), id);
                return;
            }
            var seen = new HashSet<(long, long)>();
            double len = Dist(a, b);
            int steps = Math.Max(1, (int)Math.Ceiling(len / (_root / 2)));
            for (int i = 0; i <= steps; i++)
            {
                double t = (double)i / steps;
                long cx = CellOf(a.X + (b.X - a.X) * t), cy = CellOf(a.Y + (b.Y - a.Y) * t);
                for (long dx = -1; dx <= 1; dx++)
                    for (long dy = -1; dy <= 1; dy++)
                        if (seen.Add((cx + dx, cy + dy))) Put((cx + dx, cy + dy), id);
            }
        }

        /// <summary>Every leaf with its integer position; the leaf covers [X, X + 1) × [Y, Y + 1) in units of Size.</summary>
        public IEnumerable<(List<int> Ids, long X, long Y, double Size)> Leaves()
        {
            Seal();
            var stack = new Stack<(Cell Cell, long X, long Y, double Size)>();
            foreach (var ((x, y), cell) in _cells)
            {
                stack.Push((cell, x, y, _root));
                while (stack.Count > 0)
                {
                    var (c, cx, cy, size) = stack.Pop();
                    if (c.Children == null) { yield return (c.Ids, cx, cy, size); continue; }
                    for (int k = 0; k < 4; k++) stack.Push((c.Children[k], 2 * cx + (k & 1), 2 * cy + (k >> 1), size / 2));
                }
            }
        }

        public List<int> Candidates(double x, double y)
        {
            Seal();
            long cx = CellOf(x), cy = CellOf(y);
            if (!_cells.TryGetValue((cx, cy), out var cell)) return None;
            double size = _root;
            while (cell.Children != null)
            {
                size /= 2;
                long jx = Math.Clamp((long)Math.Floor(x / size), 2 * cx, 2 * cx + 1);
                long jy = Math.Clamp((long)Math.Floor(y / size), 2 * cy, 2 * cy + 1);
                cell = cell.Children[(int)(jx - 2 * cx) + 2 * (int)(jy - 2 * cy)];
                cx = jx; cy = jy;
            }
            return cell.Ids;
        }

        public bool Near(Point2D p, double tol)
        {
            foreach (int id in Candidates(p.X, p.Y))
                if (SegmentDistance(p, _segments[id].A, _segments[id].B) <= tol) return true;
            return false;
        }

        private void Seal()
        {
            if (_sealed) return;
            _sealed = true;
            foreach (var ((x, y), cell) in _cells) Split(cell, x, y, _root);
        }

        private void Split(Cell cell, long x, long y, double size)
        {
            if (cell.Ids.Count <= LeafSize || size <= MinLeaf) return;
            double half = size / 2;
            var children = new Cell[4];
            bool smaller = false;
            for (int k = 0; k < 4; k++)
            {
                double x0 = (2 * x + (k & 1)) * half, y0 = (2 * y + (k >> 1)) * half;
                var child = new Cell();
                foreach (int id in cell.Ids)
                {
                    var (a, b, pad) = _segments[id];
                    double m = pad + Eps;
                    if (Touches(a, b, x0 - m, y0 - m, x0 + half + m, y0 + half + m)) child.Ids.Add(id);
                }
                smaller |= child.Ids.Count < cell.Ids.Count;
                children[k] = child;
            }
            // Every quadrant still holds every segment (lines through one spot): splitting cannot help.
            if (!smaller) return;
            cell.Children = children;
            cell.Ids = None;
            for (int k = 0; k < 4; k++) Split(children[k], 2 * x + (k & 1), 2 * y + (k >> 1), half);
        }

        /// <summary>Segment ab meets the rectangle: bounding boxes overlap and the corners are not all on one side.</summary>
        private static bool Touches(Point2D a, Point2D b, double x0, double y0, double x1, double y1)
        {
            if (Math.Max(a.X, b.X) < x0 || Math.Min(a.X, b.X) > x1 || Math.Max(a.Y, b.Y) < y0 || Math.Min(a.Y, b.Y) > y1) return false;
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double c1 = dx * (y0 - a.Y) - dy * (x0 - a.X), c2 = dx * (y0 - a.Y) - dy * (x1 - a.X);
            double c3 = dx * (y1 - a.Y) - dy * (x0 - a.X), c4 = dx * (y1 - a.Y) - dy * (x1 - a.X);
            return !((c1 > 0 && c2 > 0 && c3 > 0 && c4 > 0) || (c1 < 0 && c2 < 0 && c3 < 0 && c4 < 0));
        }

        private void Put((long, long) key, int id)
        {
            if (!_cells.TryGetValue(key, out var cell)) _cells[key] = cell = new Cell();
            if (cell.Ids.Count == 0 || cell.Ids[^1] != id) cell.Ids.Add(id);
        }

        private long CellOf(double v) => (long)Math.Floor(v / _root);
    }
}
