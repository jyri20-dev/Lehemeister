using FinestSteelCalculator.Infrastructure.Persistence;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>True-shape nesting through PackingSolver (irregular, MIT) run as a separate process.
/// Anytime: the newest solution the solver writes is read, validated with <see cref="NestValidator"/>
/// and reported; stopping returns the best validated layout. Materials/thicknesses never share a sheet.
/// Rotations come from <see cref="NestAngles"/> within each part's allowed ranges.
/// All work runs on the thread pool. A group ends early when it cannot improve or, in automatic mode,
/// has stopped improving. Parts with unusable geometry or no fitting sheet are skipped with a reason, and an engine
/// failure costs only its own material group.
/// Objective per material group, lexicographic: all parts placed, least sheet area, least material on the least used
/// (last) sheet, so the rest of it is one full-width remnant strip at the far end of the long side, then fewest distinct
/// layouts. With one sheet size the solver itself minimises the last sheet ("bin-packing-with-leftovers"); with several
/// sizes the last sheet is packed again afterwards. Repeated mixed kits and homogeneous single-type sheets are
/// compared with the mixed layout; fewer distinct layouts win otherwise equal solutions.
/// Falls back to the legacy heuristic when the solver executable is missing.
/// Robustness (2.7.17): holes no part can fit into are not sent to the solver; a solver that is still writing its result
/// at the deadline may finish; the solver runs in a job object (it ends with the app) under a memory limit; an empty or
/// incomplete result names its reason (<see cref="NestOutcome.EndReason"/>); every solver run can be followed through
/// <see cref="NestRequest.Diagnostics"/> and a failed run leaves its input in <see cref="NestRequest.FailedRunDir"/>.
/// Save-sheet search (2.7.27): with one sheet size, a sparse least used sheet and room by area for one sheet less, one capped
/// extra run over all parts in the solver's not-anytime sequential value correction, long parts across the sheet
/// (<see cref="SaveSheetArguments"/>, <see cref="AcrossVariant"/>).</summary>
public class PackingSolverNestingService : INestingService, IAnytimeNestingService
{
    public const string ExeName = "packingsolver_irregular.exe";
    public const string EngineName = "PackingSolver";

    private readonly INestingService _fallback;
    private readonly string? _exePath;

    /// <summary>Fixed automatic budget for one material group by its number of part instances (seconds). Null (the default)
    /// uses <see cref="AutoTimeLimitSeconds"/>, which also weighs part types, outline vertices and part size.</summary>
    public Func<int, double>? TimeLimitSeconds { get; set; }

    // Leave two seconds for process shutdown and final validation within the
    // user's 50-second target. One deadline covers every material and retry.
    internal double SmallJobSearchSeconds { get; set; } = 48;

    // Jüri 02.11: kiire nesting (NestRequest.Quick) – esimene paigutus 5–10 s jooksul. Kõik väärtused on häälestatavad.
    /// <summary>Kiire nesting: kõva lõpp kogu tööle (s); sama tähtaeg nagu väikesel tööl (Stopp-märk), seejärel töö lõpeb.</summary>
    internal double QuickCapSeconds { get; set; } = 10;
    /// <summary>Kiire nesting: mootori otsingu eelarve (s) kõigile materjaligruppidele kokku; pärast seda (kui paigutust pole) ridadesse
    /// varupaigutus, nii et kasutajal on paigutus enne <see cref="QuickCapSeconds"/>.</summary>
    internal double QuickSearchSeconds { get; set; } = 8;
    /// <summary>Kiire nesting: grupp lõpetab, kui paigutus pole nii kaua paranenud (s).</summary>
    internal double QuickPatienceSeconds { get; set; } = 2;
    /// <summary>Kiire nesting: ühe lehe knapsack-otsingu pikim aeg (s) ühe tüübi mustrile.</summary>
    internal double QuickKnapsackSeconds { get; set; } = 3;
    /// <summary>Kiire nesting: mootori kontuuri lihtsustuse kõrvalekalle osana vahest ja ülempiir (mm); kompensatsioon sama (gap + 2·tol, margin + tol).</summary>
    internal double QuickToleranceShare { get; set; } = 0.05;
    internal double QuickToleranceMaxMm { get; set; } = 0.5;
    /// <summary>Kiire nesting: ühe-tüübi tee (üks leht mustrina, korrata, ülejäänu segamini), kui lehe täitvad tüübid katavad vähemalt selle
    /// osa grupi eksemplaridest.</summary>
    internal double QuickDominantShare { get; set; } = 0.6;
    /// <summary>Kiire nesting: ühe tüübi mustri otsingu pikim aeg (s) lehesuuruse kohta (ülevaatus 02.11: 2370 tipuga detail võttis 8,9 s); otsing lõpeb
    /// varem ka Stopi ja tähtaja peale ning jätab seni parima mustri.</summary>
    internal double QuickPatternSeconds { get; set; } = 2;
    /// <summary>Jüri 03.11: Täpsem nesting – ühe tüübi grupi muster algseisuks (<see cref="PatternLayout"/>; ainult koos ühe tüübi lehtedega,
    /// <see cref="HomogeneousSheets"/>); väljas ainult testides, mis mõõdavad mootorit ennast.</summary>
    internal bool PatternIncumbent { get; set; } = true;
    /// <summary>Kiire nesting: vähem kui nii palju aega jäänud (s) – mustrit ei otsita.</summary>
    internal double QuickPatternMinSeconds { get; set; } = 1;
    /// <summary>Kiire nesting: alguse nurka lükkamise pikim aeg (s); mustrid on juba nurgas.</summary>
    internal double QuickCornerSeconds { get; set; } = 1;
    /// <summary>Kiri v2 (Jüri 08.11): kiire nesting – mitme tüübi grupis jääb segaotsingule (teised tüübid ja kõigi mustrite ülejäägid koos) vähemalt see
    /// osa otsingu eelarvest; ühe tüübi mustrite knapsack-otsingud kasutavad ainult ülejäänut.</summary>
    internal double QuickRestShare { get; set; } = 0.35;
    /// <summary>Kiri v2 (Jüri 08.11): kiire nesting – lehe täitvate tüüpide ülejäägid (kogus − täislehed) pakitakse koos teiste detailidega ühes
    /// mootori otsingus, mitte igaüks oma mustri osalisele lehele. Väljas ainult vana käitumise mõõtmiseks (test).</summary>
    internal bool QuickMixedRemainders { get; set; } = true;
    /// <summary>Jüri 18.11 („paigutus kiiremaks ja täpsemaks”): kiire nesting mitme tüübiga – ühe-tüübi lehtede järel üks mootori otsing kõigi
    /// eksemplaridega alles jäänud ajast; rangelt parem (<see cref="Better"/>) asendab. Mõõdetud päris mootoriga (Linux, sama commit): paneelid
    /// 14×520 + 9×640 kiire 6 lehte 7,6 s vs otsing kõigiga 5 lehte 4,2 s; 25+25 suurt paneeli 12 vs 10 lehte; 20 tüüpi L-paneele 22 vs 20.</summary>
    internal bool QuickMixedRace { get; set; } = true;
    /// <summary>Kiire nesting: mitme tüübi grupis jäetakse sellele otsingule see osa kiire otsingu eelarvest (ühe-tüübi tee kasutab ülejäänut).</summary>
    internal double QuickMixedShare { get; set; } = 0.45;
    /// <summary>Kiire nesting: vähem aega (s) – otsingut kõigi eksemplaridega ei alustata.</summary>
    internal double QuickMixedMinSeconds { get; set; } = 1.5;
    /// <summary>Kiri v2 (Jüri 08.11): hõredate lehtede kokkupanek (<see cref="ConsolidateAsync"/>) grupi lõpus. Väljas ainult vana käitumise mõõtmiseks.</summary>
    internal bool ConsolidateSparse { get; set; } = true;
    /// <summary>Kiri v2: kiirel nestingul tehakse kokkupanek alles jäänud otsinguajast, kui seda on vähemalt nii palju (s).</summary>
    internal double QuickConsolidateMinSeconds { get; set; } = 1.5;
    /// <summary>Kiri v2: Täpsema nestingu kokkupaneku pikim aeg (s); grupi eelarve või venituse (viimase lehe säästmiseks) arvelt.</summary>
    internal double ConsolidateSeconds { get; set; } = 10;

    /// <summary>How often the solver's solution file is checked for an improvement.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(400);

    /// <summary>Compare a homogeneous variant (repeated single-type sheets) with the mixed layout.</summary>
    public bool HomogeneousSheets { get; set; } = true;

    /// <summary>Between the mixed and the homogeneous variant, material on the last sheet counts as equal when it differs
    /// by less than this share of the sheet area (2 % = 60 mm of a 3000 mm sheet): fewer distinct layouts then decide, at
    /// as many layouts the shorter last sheet, and on a complete tie the homogeneous variant wins.</summary>
    public double TailTieShare { get; set; } = 0.02;

    /// <summary>Share of a group's budget after which the mixed search ends so a homogeneous variant can be tried. It only
    /// ends there once it has a layout; until then it may use the group's whole budget. Not split when the variant's part
    /// would be shorter than <see cref="VariantMinSeconds"/>.</summary>
    public double MixedShare { get; set; } = 0.6;

    /// <summary>Holes that no part of the material group can fit into are left out of the solver's instance (the validator
    /// still checks every layout against the real outlines). Off only for measurements of the old behaviour.</summary>
    public bool DropUselessHoles { get; set; } = true;

    /// <summary>Jüri 02.11 (A): the solver gets outlines simplified within <see cref="SolverOutlineTolerance"/> (Douglas–Peucker over the outline's own
    /// vertices, <see cref="SolverOutline"/>) and compensates with item spacing + 2·tol and sheet-edge spacing + tol, so the real outlines keep the
    /// spacing and the margin; the layout is still read and checked with the real outlines. The 422 × 414 mm gear of 18 arcs: 513 → 154 outline vertices
    /// at gap 10 (tolerance 0.25 mm), 513 → 247 at 0.1 mm. Off only for measurements of the old behaviour.</summary>
    public bool SimplifyOutlines { get; set; } = true;

    /// <summary>Jüri 02.11: orientations that give the same shape are folded before the solver gets them (<see cref="WithSymmetry"/>,
    /// <see cref="ShapeSymmetry"/>): a rectangle 0/90/180/270° → 0/90°, a 7-tooth gear's 20 angles with mirror (40) → 4, a disc → 1. The solver
    /// prepares every pair of orientations, so its time to the first layout falls with them. Off only for measurements of the old behaviour.</summary>
    public bool SymmetryReduction { get; set; } = true;

    /// <summary>Spacing below which outlines are never simplified (the TwinLine beam of 0.125 mm and other common-cut spacings stay exact).</summary>
    internal const double SolverOutlineMinGapMm = 1;

    /// <summary>Simplification tolerance: 2.5 % of the spacing, at least 0.1 mm and at most 0.25 mm (gap 10 mm → 0.25 mm: the solver keeps 10.5 mm
    /// between simplified outlines and 10.25 mm to the sheet edge; one part pitch of 430 mm grows by 0.1 %).</summary>
    internal const double SolverOutlineToleranceMm = 0.1, SolverOutlineToleranceMaxMm = 0.25, SolverOutlineToleranceShare = 0.025;

    /// <summary>Least share of the run's vertex load (copies × vertices) the simplification has to remove: a group of rectangles with one round
    /// part is not worth the extra spacing for all of them.</summary>
    internal const double SolverOutlineMinGain = 0.2;

    /// <summary>Review 02.11: the arc chord error of the drawing's tessellation (DrawingPrep's CurveTessellation.ChordToleranceMm, 0.02 mm): the polygon's
    /// vertices lie on an arc, so a convex arc reaches up to this much outside the polygon. Whenever the solver's spacing is compensated (simplified
    /// outlines, the one-type patterns) 2 × this is added to the spacing and 1 × to the margin, so also the drawn arcs keep them; it is tiny.</summary>
    internal const double ArcChordMm = 0.02;

    /// <summary>Review 02.11 (2): the chord compensation one part needs – <see cref="ArcChordMm"/> when its outline has tessellated arcs (three
    /// consecutive vertices nearly, but not exactly, on one line: the middle one at most 0.1 mm off its neighbours' chord) and the spacing is at
    /// least <see cref="SolverOutlineMinGapMm"/>; 0 for straight-edged parts (rectangles) and below that spacing (the TwinLine beam stays exact).</summary>
    internal static double ArcChord(IReadOnlyList<List<Point2D>> rings, double gap)
    {
        if (!double.IsFinite(gap) || gap < SolverOutlineMinGapMm) return 0;
        foreach (var r in rings)
            for (int i = 0; i < r.Count; i++)
            {
                Point2D a = r[(i + r.Count - 1) % r.Count], p = r[i], b = r[(i + 1) % r.Count];
                double ex = b.X - a.X, ey = b.Y - a.Y, len = Math.Sqrt(ex * ex + ey * ey);
                if (len < 1e-9) continue;
                double off = Math.Abs(ex * (p.Y - a.Y) - ey * (p.X - a.X)) / len;
                if (off > 1e-6 && off <= 0.1) return ArcChordMm;
            }
        return 0;
    }

    /// <summary>The tolerance outlines are simplified with for the solver at this spacing (0 = not simplified).</summary>
    internal static double SolverOutlineTolerance(double gap)
        => !double.IsFinite(gap) || gap < SolverOutlineMinGapMm ? 0 : Math.Clamp(SolverOutlineToleranceShare * gap, SolverOutlineToleranceMm, SolverOutlineToleranceMaxMm);

    /// <summary>Jüri 02.11 (B): automatic time – a material group whose main search has no layout at its own limit waits on for the first one while the
    /// job budget has time (<see cref="FirstLayoutWaitSeconds"/>, <see cref="SolverJob.FirstLayoutWait"/>). Off only for measurements and tests of the
    /// old behaviour (the group then ends without a layout at its automatic budget).</summary>
    public bool FirstLayoutOnBudget { get; set; } = true;

    /// <summary>Jüri 02.11 (D): a material group whose solver found no layout at all before its time ended gets a simple valid layout of bounding boxes
    /// in rows (<see cref="RowFallback"/>) instead of nothing. Not after Stop. Off only for measurements and tests of the old behaviour.</summary>
    public bool RowFallbackLayout { get; set; } = true;

    /// <summary>How often a running solver's state is reported to <see cref="NestRequest.Diagnostics"/>.</summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How often the solver's memory is measured.</summary>
    public TimeSpan MemoryCheckInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Folder the solver's work folders (input.json, solution.json) are created in. A sub-folder that is still
    /// there after its run marks a run during which the app ended.</summary>
    public string WorkRoot { get; set; } = DefaultWorkRoot;

    public static string DefaultWorkRoot => Path.Combine(Path.GetTempPath(), "FinestSteelNest");

    /// <summary>Also pass the memory limit to the solver itself (<c>--memory-limit</c>), so it can end its search in good
    /// order before this service has to end the process. Only for runs with at least <see cref="OwnMemoryLimitCopies"/>
    /// part copies: with the option the solver takes about a second longer to end (measured: a one-sheet knapsack run
    /// 1.1 s instead of 0.2 s), which the many short runs of the variants would add up.</summary>
    public bool PassMemoryLimitToSolver { get; set; } = true;

    /// <summary>Fewest part copies of a solver run that gets the solver's own memory limit.</summary>
    internal const int OwnMemoryLimitCopies = 200;

    /// <summary>Which of the solver's algorithms search a job with several sheet sizes.</summary>
    public enum SeveralSizesSearch
    {
        /// <summary>The solver's own choice (before 2.7.17). For jobs with many parts per sheet that is its dichotomic
        /// search, which delivers its first and only layout when its time limit ends.</summary>
        SolverDefault,
        /// <summary>Tree search and sequential single knapsack side by side in one solver run: the tree search gives a first
        /// layout within seconds and keeps improving it, the knapsack search gives the dense layouts where it applies.</summary>
        TreeSearchAndKnapsack
    }

    /// <summary>Search used with several sheet sizes (objective "variable-sized-bin-packing"). Measured 01.10.2026 on 1500
    /// copies and four sizes: one order of 150 plate parts – first layout after 0.7 s, 60 sheets after 4 s (the solver's
    /// own choice: the same 60 sheets after 2.8 s); 150 synthetic part types – first layout after 20 s with 741 m² of
    /// sheets (the solver's own choice: no layout before its time limit, then 757 m², with more memory).</summary>
    public SeveralSizesSearch SeveralSizes { get; set; } = SeveralSizesSearch.TreeSearchAndKnapsack;

    private static readonly string[] TreeSearchAndKnapsackArguments =
    {
        "--use-tree-search", "1", "--use-sequential-single-knapsack", "1", "--use-dichotomic-search", "0",
        "--use-sequential-value-correction", "0", "--use-column-generation", "0", "--use-local-search", "0"
    };

    private static readonly string[] KnapsackArguments =
    {
        "--use-tree-search", "0", "--use-sequential-single-knapsack", "1", "--use-dichotomic-search", "0",
        "--use-sequential-value-correction", "0", "--use-column-generation", "0", "--use-local-search", "0"
    };

    /// <summary>Several sheet sizes: from this many part copies on, a job whose quantities share a divisor (sets) is nested
    /// one set first, shown repeated, before the search over all copies. The set is a far smaller job: a complete layout
    /// exists after the time one set takes, with the memory one set takes (measured on 1175 part types × 10: first
    /// layout after 10 s instead of 22 s, solver memory 0.2 GB instead of 1 GB and growing). The search over all copies
    /// follows only when at least twice the set's time is left, without the tree search (its memory grows with time).</summary>
    public int KitFirstCopies { get; set; } = 3000;

    public PackingSolverNestingService(INestingService? fallback = null, string? exePath = null)
    {
        _fallback = fallback ?? new NestingService();
        _exePath = exePath ?? FindExe();
        // Alla laaditud zip'ist lahti pakitud .exe saab Windowsis "Mark of the Web" märke (NTFS
        // Zone.Identifier voog), mille tõttu SmartScreen/viirusetõrje võib Process.Start'i tagasi lükata
        // veaga "Access is denied" — ehkki fail on täiesti terve. Voo kustutamine teeb sama, mida
        // Windowsi "Properties > Unblock" või "Unblock-File" teevad. Parim katse: kui ei õnnestu
        // (voogu pole, õigused, failisüsteem ei toeta ADS-e), jätkame vaikimisi ja Process.Start
        // annab vajadusel selgema veateate (vt RunSolverAsync).
        if (_exePath != null) TryUnblockFile(_exePath);
    }

    private static void TryUnblockFile(string path)
    {
        try { File.Delete(path + ":Zone.Identifier"); }
        catch { /* pole probleem — voogu polnud, või puuduvad õigused; jätkame vaikimisi */ }
    }

    private static readonly object ErrorModeLock = new();

    /// <summary>2.7.29: starts the solver with the error mode SEM_NOGPFAULTERRORBOX | SEM_FAILCRITICALERRORS, which the child inherits (the mode of this process is
    /// put back at once, under a lock, so that two solver starts never see each other's mode). Without it Windows' error reporting keeps a solver that has
    /// crashed (stack overflow 0xC00000FD) alive for seconds before its exit code can be seen (measured on a crashing job on a desktop nobody sees: the exit
    /// seen after 4.6-5.2 s, with the mode after 0.2 s), and on a desktop the user sees it may also show its "has stopped working" window for the solver. The
    /// retry of a crashed run (<see cref="RunSolverAsync"/>) therefore starts at once. Only that window and the reporting go; the exit code is the same.</summary>
    private static Process? StartWithoutCrashDialog(ProcessStartInfo start)
    {
        if (!OperatingSystem.IsWindows()) return Process.Start(start);
        const uint flags = Native.SEM_FAILCRITICALERRORS | Native.SEM_NOGPFAULTERRORBOX;
        lock (ErrorModeLock)
        {
            uint previous = Native.SetErrorMode(flags);
            Native.SetErrorMode(previous | flags);
            try { return Process.Start(start); }
            finally { Native.SetErrorMode(previous); }
        }
    }

    /// <summary>Käivitab nesting-mootori protsessi. "Access is denied" (Win32 viga 5) tähendab peaaegu alati,
    /// et Windows on .exe faili blokeerinud (Mark of the Web / SmartScreen) või viirusetõrje on selle
    /// karantiini pannud — fail ise ei ole vigane. Proovime esmalt voo uuesti eemaldada ja käivitust
    /// korrata; kui see ka ei aita, anname kasutajale selge, tegutsemisjuhisega veateate, mitte
    /// Windowsi toorest "Access is denied" tehnilist teadet.</summary>
    private static Process StartSolverProcess(ProcessStartInfo start)
    {
        try
        {
            return StartWithoutCrashDialog(start) ?? throw new InvalidOperationException("Nesting-mootor ei käivitunud.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 5) // ERROR_ACCESS_DENIED
        {
            TryUnblockFile(start.FileName);
            try
            {
                return StartWithoutCrashDialog(start) ?? throw new InvalidOperationException("Nesting-mootor ei käivitunud.");
            }
            catch (Win32Exception)
            {
                throw new InvalidOperationException(
                    $"Nesting-mootorit ({Path.GetFileName(start.FileName)}) ei õnnestunud käivitada — " +
                    "\"Access is denied\". Tavaliselt blokeerib faili viirusetõrje või Windowsi SmartScreen, " +
                    "kuna see pärineb alla laaditud ZIP-ist (fail ise on korras). Proovi:\n" +
                    "1) Paremklõps failil Engines\\packingsolver_irregular.exe → Properties → linnuke \"Unblock\" → OK.\n" +
                    "2) Kontrolli Windows Security → Protection history, kas fail on karantiinis; vajadusel taasta ja lisa erand.\n" +
                    "3) Kui kasutad ettevõtte viirusetõrjet/AppLocker-it, palu IT-l lisada erand kausta jaoks.", ex);
            }
        }
    }

    public bool SolverAvailable => _exePath != null;
    public string? ExePath => _exePath;

    public static string? FindExe()
    {
        var env = Environment.GetEnvironmentVariable("FINEST_PACKINGSOLVER");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        foreach (var dir in new[] { Path.Combine(WorkspacePaths.Assets, "Engines"), WorkspacePaths.Assets })
        {
            var path = Path.Combine(dir, ExeName);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>What the automatic budget of one material group depends on.</summary>
    /// <param name="Instances">Part copies.</param>
    /// <param name="Types">Different parts.</param>
    /// <param name="Vertices">Outline vertices over the different parts (holes included).</param>
    /// <param name="Orientations">Allowed rotations (and mirror images) over the different parts: the solver prepares every
    /// orientation of every part against every other, which dominates the time to the first layout. Jüri 02.11: counted after
    /// <see cref="SymmetryReduction"/> folded the ones that give the same shape (the solver gets only those).</param>
    /// <param name="Sheets">Sheets the parts fill by their bounding boxes (part-to-sheet size × copies).</param>
    /// <param name="RepeatCandidates">Part types that could fill a sheet alone (tried as repeated sheets).</param>
    /// <param name="PlacedVertices">Jüri 02.11 (C): the vertex load the solver places – copies × outline vertices of each part, with the outline
    /// as the solver gets it (simplified, <see cref="SolverOutlineTolerance"/>).</param>
    public sealed record GroupSize(int Instances, int Types, int Vertices, int Orientations, double Sheets, int RepeatCandidates, long PlacedVertices = 0);

    /// <param name="simplify">Review 02.11: <see cref="SimplifyOutlines"/> – <see cref="GroupSize.PlacedVertices"/> counts the outlines exactly as the
    /// solver will get them (useless holes left out, <see cref="SolverOutlines"/> with its gain and near-fit rules).</param>
    /// <param name="symmetry">Jüri 02.11: <see cref="SymmetryReduction"/> – <see cref="GroupSize.Orientations"/> counts the orientations left after
    /// folding the ones that give the same shape (on the outline with the useless holes left out, as the solver gets it).</param>
    public static GroupSize SizeOf(IReadOnlyList<Part> parts, (double Width, double Height, string Name)[] opts, NestRules rules, int rotStep, bool simplify = true,
        bool symmetry = true)
    {
        double usable = opts.Max(o => Math.Max(1, (o.Width - 2 * rules.Margin) * (o.Height - 2 * rules.Margin)));
        int vertices = 0, orientations = 0, repeat = 0;
        double sheets = 0;
        var items = new List<ItemType>();
        var counted = new Dictionary<Part, (IReadOnlyList<int> Candidates, bool Mirror, int Orientations)>(ReferenceEqualityComparer.Instance);
        foreach (var p in parts)
        {
            var rings = p.Outlines.Where(r => r.Count >= 3).ToList();
            vertices += rings.Count > 0 ? rings.Sum(r => r.Count) : 4;
            var points = rings.SelectMany(r => r).ToList();
            double box = points.Count == 0 ? Math.Max(0, p.WidthMm * p.HeightMm)
                : (points.Max(q => q.X) - points.Min(q => q.X)) * (points.Max(q => q.Y) - points.Min(q => q.Y));
            sheets += p.Quantity * box / usable;
            double area;
            try
            {
                bool holes = PartPlacement.HolesOpen(p, rules.UseHoles);
                var shape = PartPlacement.Shape(p, 0, false, false, rules.TrueShape, holes);
                var candidates = NestAngles.Candidates(shape.Rings, Math.Clamp(rotStep, 1, 360), rules.AnglesFor(p));
                int own = ShapeSymmetry.Orientations(candidates.Count, rules.MirrorAllowed(p));
                orientations += own;
                area = NestGeometry.NetArea(p);
                var fitting = candidates.Where(a => opts.Any(o => NestGeometry.Fits(PartPlacement.Shape(p, a, false, false, rules.TrueShape, false),
                    rules.Margin, rules.Margin, o.Width, o.Height, rules.Margin))).ToList();
                if (fitting.Count > 0 && p.Quantity > 0)
                {
                    items.Add(new(p, shape.Rings.Select(r => r.ToList()).ToList(), fitting, false));
                    counted[p] = (candidates, rules.MirrorAllowed(p), own);
                }
            }
            catch (ArgumentException) { continue; } // skipped later with the reason
            if (p.Quantity >= 2 && p.Quantity * area >= 0.5 * usable) repeat++;
        }
        items = WithoutUselessHoles(items);
        if (symmetry)
            foreach (var item in items)
                if (counted.TryGetValue(item.Part, out var c))
                {
                    var ranges = rules.AnglesFor(item.Part);
                    int step = Math.Clamp(rotStep, 1, 360);
                    var fold = ShapeSymmetry.Of(item.Rings).Fold(c.Candidates, c.Mirror, step, b => b % step == 0 && AngleRanges.Contains(ranges, b));
                    orientations += ShapeSymmetry.Orientations(fold.Angles.Count, fold.Mirror) - c.Orientations;
                }
        var solver = simplify ? SolverOutlines(items, opts, rules).Items : items;
        long placed = solver.Sum(i => (long)i.Part.Quantity * i.Rings.Sum(r => r.Count));
        return new(parts.Sum(p => p.Quantity), parts.Count, vertices, orientations, sheets, repeat, placed);
    }

    /// <summary>Automatic budget of one material group (seconds): 4 s + 0.04 s per copy + 0.1 s per orientation + 0.4 s per
    /// 1000 vertices + 1 s per sheet the parts fill + 2.5 s per repeated-sheet candidate (at most 4) + (Jüri 02.11) 0.2 s per
    /// 1000 placed vertices (copies × the vertices the solver gets, <see cref="GroupSize.PlacedVertices"/>), never below the old
    /// 3 s + 0.05 s per copy, at most 60 s. Calibrated with tests/Nesting.Quality "calibrate": the first checked layout of
    /// 30 star-shaped types (592 orientations) needs ≈20 s, 60 flange types (720 vertices, 240 orientations) ≈10 s, the
    /// final sheet count of 60 flange types ≈21 s. The placed-vertex term: the vertices count per type, but the solver works on every copy
    /// (Jüri 02.11: one gear of 513 vertices, 5 copies – first layout after 0.4 s; 50 copies – none in 7.2 s; 143 copies – none in 14.5 s).
    /// A group still ends early when it reaches its bounds or, in automatic mode, stops improving, so the larger budget costs easy jobs
    /// nothing; and without any layout a group may wait on up to the whole job budget (<see cref="SolverJob.FirstLayoutWait"/>).</summary>
    public static double AutoTimeLimitSeconds(GroupSize g)
    {
        double old = 3 + g.Instances * 0.05;
        double estimate = 4 + 0.04 * g.Instances + 0.1 * g.Orientations + 0.0004 * g.Vertices + 1.0 * g.Sheets
            + 2.5 * Math.Min(4, g.RepeatCandidates) + PlacedVertexSeconds * g.PlacedVertices;
        return Math.Clamp(Math.Max(old, estimate), 3, 60);
    }

    /// <summary>Jüri 02.11 (C): seconds of the automatic budget per placed vertex (see <see cref="AutoTimeLimitSeconds"/>).</summary>
    internal const double PlacedVertexSeconds = 0.0002;

    /// <summary>Jüri 02.11 (B): what a group waiting for its first layout leaves of the job budget (validation, the row fallback, ending the solver).</summary>
    internal const double FirstLayoutSafetySeconds = 1.5;

    /// <summary>Review 02.11 (M4): a first layout that comes after the group's limit while waiting on the job budget may still improve for at least the
    /// patience, else this share of what the job budget has left, at most <see cref="LateLayoutWindowMaxSeconds"/>.</summary>
    internal const double LateLayoutWindowShare = 0.25, LateLayoutWindowMaxSeconds = 30;

    /// <summary>Jüri 02.11 (B): how long a material group without any layout may wait for its first one (seconds from now): what is left of the job
    /// budget after the automatic budgets of the groups still to come and <see cref="FirstLayoutSafetySeconds"/>. Its normal limit applies when this
    /// is shorter. Once a layout is there, the normal limits apply again.</summary>
    internal static double FirstLayoutWaitSeconds(double budget, double elapsed, double laterGroupsAuto)
        => Math.Max(0, budget - elapsed - Math.Max(0, laterGroupsAuto) - FirstLayoutSafetySeconds);

    // ── INestingService (blocking API; cancellation token abandons the job) ─────────────────────

    public Task<IReadOnlyList<NestSheet>> BuildNestAsync(IEnumerable<Part> parts, double sheetW, double sheetH,
        double gap, double margin, CancellationToken ct = default, int rotStep = 90,
        bool trueShape = true, bool useHoles = false)
        => BuildNestMultiAsync(parts, new[] { (sheetW, sheetH, $"{sheetW:0}×{sheetH:0} mm") },
            gap, margin, ct, rotStep, trueShape, useHoles);

    public async Task<IReadOnlyList<NestSheet>> BuildNestMultiAsync(IEnumerable<Part> parts,
        IReadOnlyList<(double Width, double Height, string Name)> sheetOptions,
        double gap, double margin, CancellationToken ct = default, int rotStep = 90,
        bool trueShape = true, bool useHoles = false)
    {
        var request = new NestRequest(parts.ToList(), sheetOptions, new NestRules(gap, margin, trueShape, useHoles), rotStep);
        var outcome = await NestAsync(request, null, CancellationToken.None, ct);
        // This API cannot report skipped parts, so an unusable outline or an engine failure throws, as it did before
        // NestOutcome.Skipped existed; a part that fits no sheet is simply missing from the result.
        var failed = outcome.Skipped.FirstOrDefault(s => s.Reason is NestSkipReason.InvalidGeometry or NestSkipReason.EngineError);
        if (failed != null)
            throw failed.Reason == NestSkipReason.InvalidGeometry
                ? new ArgumentException(failed.Message) : new InvalidOperationException($"{failed.Part.Name}: {failed.Message}");
        return outcome.Sheets;
    }

    // ── Anytime API ─────────────────────────────────────────────────────────────────────────────

    public async Task<NestOutcome> NestAsync(NestRequest request, IProgress<NestProgress>? progress,
        CancellationToken stop, CancellationToken cancel)
    {
        var wallClock = Stopwatch.StartNew();
        long copies = request.Parts.Sum(p => (long)Math.Max(0, p.Quantity));
        using var deadline = new CancellationTokenSource();
        bool smallJob = copies is > 0 and <= 50;
        if (smallJob) deadline.CancelAfter(TimeSpan.FromSeconds(SmallJobSearchSeconds));
        // Jüri 02.11: kiire nesting – kõva lõpp QuickCapSeconds (nagu väikese töö tähtaeg), mootori otsing QuickSearchSeconds, automaatne aeg.
        if (request.Quick) deadline.CancelAfter(TimeSpan.FromSeconds(smallJob ? Math.Min(QuickCapSeconds, SmallJobSearchSeconds) : QuickCapSeconds));
        using var boundedStop = CancellationTokenSource.CreateLinkedTokenSource(stop, deadline.Token);
        if (smallJob) request = request with { TimeLimitSeconds = Math.Min(request.TimeLimitSeconds, SmallJobSearchSeconds) };
        if (request.Quick) request = request with { TimeLimitSeconds = Math.Min(request.TimeLimitSeconds, Math.Min(QuickSearchSeconds, QuickCapSeconds)), UseFullTime = false };
        var rules = request.Rules;
        NestLayingScope.Direction = rules.LayingDirection;   // 2.7.31: kehtib selle töö kõigis lahenduskäikudes (AsyncLocal)
        if (!double.IsFinite(rules.Gap) || rules.Gap < 0 || !double.IsFinite(rules.Margin) || rules.Margin < 0)
            throw new ArgumentException("Detailide vahe ja servavaru peavad olema mittenegatiivsed arvud.");
        int rotStep = request.RotationStepDeg;
        if (rotStep < 1 || rotStep > 360) throw new ArgumentException("Pööramissamm peab olema 1–360°.");
        var opts = request.Sheets.ToArray();
        if (opts.Length == 0 || opts.Any(o => !double.IsFinite(o.Width) || !double.IsFinite(o.Height)
            || o.Width <= 2 * rules.Margin || o.Height <= 2 * rules.Margin))
            throw new ArgumentException("Lehe mõõdud peavad olema suuremad kahekordsest servavarust.");
        opts = EngineSheetOrder(opts, request.KeepSheetOrder);
        // Snapshot before leaving the UI thread; later row edits cannot change a running job.
        var snapshot = request.Parts.Select(p => { var c = CloneSingle(p); c.Quantity = p.Quantity;
            c.Outlines = p.Outlines.Select(r => r.ToList()).ToList();
            c.SourceMeta = new(p.SourceMeta); c.Operations = p.Operations.ToList(); return c; }).ToList();
        if (snapshot.Any(p => p.Quantity < 0 || !double.IsFinite(p.ThicknessMm) || p.ThicknessMm <= 0))
            throw new ArgumentException("Kogus ei või olla negatiivne ja paksus peab olema positiivne.");
        foreach (var p in snapshot.Where(p => !string.IsNullOrWhiteSpace(p.AllowedAngles)))
            if (!AngleRanges.TryParse(p.AllowedAngles, out _, out var err))
                throw new ArgumentException($"{p.Name}: {err}");

        // Geometry, solver input, certificate parsing and validation run on the thread pool, so a caller on the UI
        // thread stays responsive. Reports reach the caller only through its IProgress (a Progress<T> created on the
        // UI thread posts them to the UI thread).
        // Jüri 02.11: the user's own Stop separately from the small job's deadline (a deadline may still end in the row fallback, Stop never).
        var outcome = await Task.Run(() => SolveAsync(request, snapshot, opts, rotStep, progress, boundedStop.Token, stop, cancel)).ConfigureAwait(false);
        if (deadline.IsCancellationRequested && !stop.IsCancellationRequested && outcome.EndReason == NestEndReason.UserStop)
            outcome = outcome with { EndReason = NestEndReason.TimeLimit,
                EndReasonText = "Arvutuse ajalimiit sai täis. Säilitati parim kontrollitud paigutus." };
        return outcome with { Elapsed = wallClock.Elapsed };
    }

    /// <summary>2.7.27 (Jüri L9): the order the sheet sizes go to the engine – from the largest to the smallest by area (equal areas
    /// in the given order), unless <paramref name="keep"/> (the user chose an order). The solver's tree search uses the sizes in the
    /// order it gets them (engines/packingsolver tree_search.cpp: "bins are considered in the order in which they appear"); on the
    /// 10 mm order × 10 with four sizes the largest first gave 58 sheets / 588 m², the 3000×1500 sheet first 60 sheets and, as an
    /// intermediate result, 159 sheets / 715.5 m².</summary>
    internal static (double Width, double Height, string Name)[] EngineSheetOrder((double Width, double Height, string Name)[] opts, bool keep)
        => keep || opts.Length < 2 ? opts
            : opts.Select((o, i) => (o, i)).OrderByDescending(t => t.o.Width * t.o.Height).ThenBy(t => t.i).Select(t => t.o).ToArray();

    private async Task<NestOutcome> SolveAsync(NestRequest request, List<Part> snapshot,
        (double Width, double Height, string Name)[] opts, int rotStep, IProgress<NestProgress>? progress,
        CancellationToken stop, CancellationToken userStop, CancellationToken cancel)
    {
        var ctx = new RunContext(request, this) { UserStop = userStop, Quick = request.Quick, QuickCornerSeconds = QuickCornerSeconds, SingleSheet = request.SingleSheet };
        try
        {
            var outcome = await SolveAsync(request, snapshot, opts, rotStep, progress, ctx, stop, cancel).ConfigureAwait(false);
            ctx.Say(FormattableString.Invariant($"nest end: engine={outcome.EngineName} layouts={outcome.Sheets.Count} sheets={outcome.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} ")
                + FormattableString.Invariant($"placed={outcome.Sheets.Sum(s => s.ProducedPartCount)}/{snapshot.Sum(p => Math.Max(0, p.Quantity))} removed={outcome.Removed.Count} ")
                + FormattableString.Invariant($"skipped={outcome.Skipped.Sum(s => s.Quantity)} stopped={outcome.Stopped} reason={outcome.EndReason} elapsed={outcome.Elapsed.TotalSeconds:0.0}s")
                + (outcome.EndReasonText.Length > 0 ? $" text=\"{OneLine(outcome.EndReasonText)}\"" : string.Empty));
            return outcome;
        }
        catch (OperationCanceledException)
        {
            ctx.Say("nest end: cancelled");
            throw;
        }
        catch (Exception ex)
        {
            ctx.Say($"nest end: exception {ex.GetType().Name}: {OneLine(ex.Message)}");
            throw;
        }
    }

    private async Task<NestOutcome> SolveAsync(NestRequest request, List<Part> snapshot,
        (double Width, double Height, string Name)[] opts, int rotStep, IProgress<NestProgress>? progress, RunContext ctx,
        CancellationToken stop, CancellationToken cancel)
    {
        var rules = request.Rules;
        var sw = Stopwatch.StartNew();
        double budget = Math.Clamp(request.TimeLimitSeconds, 1, NestRequest.MaxTimeLimitSeconds);
        string Sizes(IEnumerable<(double Width, double Height, string Name)> sizes) => string.Join(", ", sizes.Select(o => FormattableString.Invariant($"{o.Width:0.###}x{o.Height:0.###}")));
        string engineOrder = Sizes(opts) == Sizes(request.Sheets) ? string.Empty : $"engine_order=[{Sizes(opts)}] (largest first) ";
        ctx.Say(FormattableString.Invariant($"nest start: parts={snapshot.Count} copies={snapshot.Sum(p => Math.Max(0, p.Quantity))} sheets=[{Sizes(request.Sheets)}] {engineOrder}")
            + FormattableString.Invariant($"gap={rules.Gap:0.###} twinline={(rules.IsTwinLine ? "on" : "off")} twinline_beam={rules.BeamMm:0.###} margin={rules.Margin:0.###} rotation_step={rotStep} holes={rules.UseHoles} true_shape={rules.TrueShape} ")
            + FormattableString.Invariant($"mode={(request.Quick ? "quick" : "full")} time={(request.UseFullTime ? "full" : "auto")} budget={budget:0.#}s solver={(_exePath == null ? "missing" : "\"" + _exePath + "\"")} {ctx.MemoryLimitNote}"));
        ReportStaleWorkFolders(ctx);
        // One unusable drawing must not abort the whole job: it is skipped with the reason, the rest is nested.
        var skipped = new List<NestSkippedPart>();
        var valid = new List<Part>();
        foreach (var p in snapshot.Where(p => p.Quantity > 0))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var shape = PartPlacement.Shape(p, 0, false, false, rules.TrueShape, PartPlacement.HolesOpen(p, rules.UseHoles));
                // The solver refuses a ring that crosses itself (e.g. a twisted corner where two lines overshoot).
                if (shape.Rings.Select(r => NestGeometry.SelfCrossing(r)).FirstOrDefault(c => c != null) is { } at)
                {
                    var drawn = p.Outlines.Where(r => r.Count >= 3).SelectMany(r => r).ToList();
                    skipped.Add(new(p, p.Quantity, NestSkipReason.InvalidGeometry, $"Detaili {p.Name} kontuur lõikub iseendaga "
                        + $"(kohas X {at.X + drawn.Min(q => q.X):0.###}; Y {at.Y + drawn.Min(q => q.Y):0.###} mm)."));
                    continue;
                }
                valid.Add(p);
            }
            catch (ArgumentException ex) { skipped.Add(new(p, p.Quantity, NestSkipReason.InvalidGeometry, ex.Message)); }
        }
        if (_exePath == null) return await FallbackAsync(request, valid, opts, budget, stop, cancel, sw, skipped, ctx).ConfigureAwait(false);

        var groups = valid
            .GroupBy(p => (Material: p.MaterialKey.Trim().ToUpperInvariant(), Thickness: p.ThicknessMm))
            .Select(g => (g.Key, Parts: g.ToList())).ToList();
        int required = snapshot.Sum(p => Math.Max(0, p.Quantity));
        double patience = request.UseFullTime ? 0 : request.PatienceSeconds;
        // Jüri 02.11: kiire nesting – lühike kannatlikkus.
        if (request.Quick && patience > 0) patience = Math.Min(patience, QuickPatienceSeconds);
        var done = new List<NestSheet>();
        var removed = new List<NestViolation>();
        var stages = new List<string>();
        var issues = new List<RunIssue>();
        var rescues = new List<RunIssue>();
        bool stopped = false;
        // Jüri 02.11 (B): every group's automatic budget up front – a group without any layout may wait on for its first one, but leaves the
        // groups after it their own automatic budgets.
        var autos = groups.Select(g => TimeLimitSeconds?.Invoke(g.Parts.Sum(p => p.Quantity)) ?? AutoTimeLimitSeconds(SizeOf(g.Parts, opts, rules, rotStep, SimplifyOutlines, SymmetryReduction))).ToArray();

        for (int gi = 0; gi < groups.Count; gi++)
        {
            cancel.ThrowIfCancellationRequested();
            var (key, parts) = groups[gi];
            double remaining = budget - sw.Elapsed.TotalSeconds;
            if (stop.IsCancellationRequested || remaining <= 0.5)
            {
                stopped = true;
                bool user = stop.IsCancellationRequested;
                string why = user ? "arvutus peatati" : "ajalimiit sai täis";
                foreach (var p in groups.Skip(gi).SelectMany(g => g.Parts))
                    skipped.Add(new(p, p.Quantity, NestSkipReason.TimeBudget, $"{why} enne selle materjali paigutamist"));
                issues.Add(user ? RunIssue.UserStop(done.Count > 0) : RunIssue.TimeLimit(done.Count > 0));
                break;
            }
            int instances = parts.Sum(p => p.Quantity);
            int restInstances = groups.Skip(gi).Sum(g => g.Parts.Sum(p => p.Quantity));
            double share = remaining * instances / Math.Max(1, restInstances);
            double auto = autos[gi];
            double cap = Math.Min(remaining, Math.Max(share, remaining - 1.0 * (groups.Count - gi - 1)));
            // Jüri 02.11: kiire nesting – grupp saab oma osa otsingu eelarvest (eksemplaride järgi), kerge töö lõpetab oma automaatse ajaga.
            double limit = request.UseFullTime ? share : request.Quick ? Math.Min(auto, share) : Math.Min(auto, cap);
            limit = Math.Max(0.5, Math.Min(limit, remaining));
            // Automatic mode: while the last sheet could still be saved the mixed search may run up to twice the budget.
            double stretch = request.UseFullTime || request.Quick ? limit : Math.Max(limit, Math.Min(2 * auto, cap));

            string label = $"{key.Material} {key.Thickness:0.###} mm";
            // 2.7.29: the spacing the solver of this group runs with – the beam for a group of TwinLine parts only, else the ordinary spacing.
            // 2.7.30 (Jüri, answer 9): every thickness with its own spacing (automatic spacing field), not the largest thickness' spacing.
            var thicknessRules = rules.ForThickness(key.Thickness);
            var groupRules = thicknessRules.ForGroup(parts);
            void Report(List<NestSheet> current, string? status) => progress?.Report(Snapshot(done, current, label, required, sw.Elapsed, gi, groups.Count, status, groupRules.EffectiveGap));
            ctx.Say(FormattableString.Invariant($"group {gi + 1}/{groups.Count} \"{label}\": types={parts.Count} copies={instances} limit={limit:0.#}s stretch={stretch:0.#}s")
                + FormattableString.Invariant($" twinline_parts={parts.Count(p => rules.TwinLine && p.TwinLineAllowed)}/{parts.Count} spacing={groupRules.EffectiveGap:0.###}"));
            // Ülevaatus 28.10: nurka lükkamise aeg tuleb kogu eelarvest – järgmistele gruppidele jääb vähemalt 1 s grupi kohta (viimasel grupil
            // pole kedagi ootamas: tavaline ajapiir).
            int groupsAfter = groups.Count - gi - 1;
            ctx.CornerCap = groupsAfter == 0 ? null : () => budget - sw.Elapsed.TotalSeconds - 1.0 * groupsAfter;
            // Jüri 02.11 (B): automatic time – a group whose search has no layout at its own limit waits on for the first one while the job budget
            // has time (the user's 143 gears ended with nothing after 14.5 s of a 300 s budget). Explicit time keeps its shares.
            double laterAuto = autos.Skip(gi + 1).Sum();
            ctx.FirstLayoutCap = request.UseFullTime || request.Quick || !FirstLayoutOnBudget ? null : () => FirstLayoutWaitSeconds(budget, sw.Elapsed.TotalSeconds, laterAuto);
            var group = await SolveTwinLineGroupAsync(parts, opts, thicknessRules, rotStep, limit, stretch, patience, Report, ctx, stop, cancel).ConfigureAwait(false);
            if (group.Issue is { } issue) issues.Add(groups.Count > 1 ? issue with { Text = $"{label}: {issue.Text}" } : issue);
            if (group.Rescued is { } rescued) rescues.Add(rescued);
            removed.AddRange(group.Removed);
            skipped.AddRange(group.Skipped);
            stopped |= group.Stopped;
            Name(group.Sheets, label, done.Count);
            done.AddRange(group.Sheets);
            if (group.Sheets.Count > 0) stages.Add(Summary(label, group, groupRules.EffectiveGap));
            progress?.Report(Snapshot(done, new(), label, required, sw.Elapsed, gi + 1, groups.Count, null, groupRules.EffectiveGap));
        }
        var worst = issues.OrderByDescending(i => i.Severity).FirstOrDefault();
        return new NestOutcome(done, removed, stopped, sw.Elapsed, EngineName)
        {
            Skipped = skipped, Rules = rules, Stage = string.Join("; ", stages),
            EndReason = worst?.Reason ?? NestEndReason.None, EndReasonText = worst?.Text ?? string.Empty,
            SolverExitCode = worst?.ExitCode, SolverErrorTail = worst?.ErrorTail ?? string.Empty,
            // Only for a result with nothing else to report: otherwise the end reason is what the page tells.
            RescuedFrom = worst == null ? rescues.OrderByDescending(r => r.Severity).FirstOrDefault()?.Reason ?? NestEndReason.None : NestEndReason.None
        };
    }

    /// <summary>Why a solver run, and so its material group, has no layout or an incomplete one.</summary>
    private sealed record RunIssue(NestEndReason Reason, string Text, int? ExitCode = null, string ErrorTail = "")
    {
        /// <summary>Which reason the outcome names when material groups ended differently.</summary>
        public int Severity => Reason switch
        {
            NestEndReason.MemoryLimit => 5, NestEndReason.EngineExit => 4, NestEndReason.CertificateUnreadable => 3,
            NestEndReason.UserStop => 2, NestEndReason.TimeLimit => 1, _ => 0
        };

        public static RunIssue TimeLimit(bool hasLayout) => new(NestEndReason.TimeLimit, hasLayout
            ? "Ajalimiit sai täis enne, kui kõik detailid olid paigutatud."
            : "Ajalimiit sai täis enne esimest paigutust.");

        public static RunIssue UserStop(bool hasLayout) => new(NestEndReason.UserStop, hasLayout
            ? "Arvutus peatati enne, kui kõik detailid olid paigutatud."
            : "Arvutus peatati enne esimest paigutust.");

        /// <summary>How the parts this issue left without a place are reported (the solver run's own wording).</summary>
        public (NestSkipReason Reason, string Message) Skip => Reason switch
        {
            NestEndReason.MemoryLimit => (NestSkipReason.EngineError, "nesting-mootor peatati mälupiirangu tõttu"),
            NestEndReason.EngineExit => (NestSkipReason.EngineError, ExitCode is { } code && code != 0
                ? $"nesting-mootor lõpetas veaga ({ExitCodeText(code)})" : "nesting-mootor lõpetas töö paigutust andmata"),
            NestEndReason.CertificateUnreadable => (NestSkipReason.EngineError, "nesting-mootori tulemust ei saanud lugeda"),
            NestEndReason.UserStop => (NestSkipReason.TimeBudget, "arvutus peatati enne paigutamist"),
            _ => (NestSkipReason.TimeBudget, "ajalimiit sai täis enne paigutamist")
        };
    }

    /// <summary>What the solver runs of one <see cref="NestAsync"/> call share: the diagnostics sink, the evidence folder and
    /// the memory limit.</summary>
    private sealed class RunContext
    {
        private readonly Action<string>? _diagnostics;
        private int _runs, _saved;

        public RunContext(NestRequest request, PackingSolverNestingService service)
        {
            _diagnostics = request.Diagnostics;
            FailedRunDir = string.IsNullOrWhiteSpace(request.FailedRunDir) ? null : request.FailedRunDir;
            Priority = request.SolverPriority;
            AffinityMask = request.SolverAffinityMask;
            HeartbeatSeconds = request.HeartbeatSeconds is { } seconds && double.IsFinite(seconds) && seconds >= 0 ? seconds : null;
            if (request.SolverMemoryLimitMb is { } mb && double.IsFinite(mb) && mb > 0)
            {
                MemoryLimitBytes = (long)(mb * 1024 * 1024);
                MemoryLimitNote = FormattableString.Invariant($"memory_limit={MbOf(MemoryLimitBytes)}MB (requested)");
            }
            else
            {
                var (total, available, inJob) = SystemMemory.Budget();
                MemoryLimitBytes = AutomaticMemoryLimitBytes(total, available);
                MemoryLimitNote = FormattableString.Invariant($"memory_limit={MbOf(MemoryLimitBytes)}MB (automatic: ram={total / Mb}MB free={available / Mb}MB{(inJob ? " job-limited" : string.Empty)})");
            }
        }

        public string? FailedRunDir { get; }
        public long MemoryLimitBytes { get; }
        public string MemoryLimitNote { get; }

        /// <summary>Priority, processors and heartbeat interval the request asks for (null / 0 / null = not asked).</summary>
        public ProcessPriorityClass? Priority { get; }
        public long AffinityMask { get; }
        public double? HeartbeatSeconds { get; }

        public int NextRun() => Interlocked.Increment(ref _runs);

        /// <summary>True for the first <see cref="NestRequest.MaxFailedRuns"/> failed runs of the job.</summary>
        public bool TakeEvidenceSlot() => Interlocked.Increment(ref _saved) <= NestRequest.MaxFailedRuns;

        /// <summary>Ülevaatus 28.10: nurka lükkamise ülempiir (s) praegusele grupile kogu töö eelarvest (SolveAsync seab); null = piiranguta.</summary>
        public Func<double>? CornerCap { get; set; }

        /// <summary>Jüri 02.11 (B): kui kaua (s praegusest) võib praeguse grupi põhiotsing oodata oma esimest paigutust kogu töö eelarvest
        /// (<see cref="FirstLayoutWaitSeconds"/>; SolveAsync seab); null = ainult grupi tavaline ajapiir (määratud aeg).</summary>
        public Func<double>? FirstLayoutCap { get; set; }

        /// <summary>Jüri 02.11: kasutaja enda Stopp (väikese töö tähtaeg on eraldi): pärast Stoppi varupaigutust ei tehta.</summary>
        public CancellationToken UserStop { get; init; }

        /// <summary>Jüri 02.11: kiire nesting (<see cref="NestRequest.Quick"/>).</summary>
        public bool Quick { get; init; }

        /// <summary>Jüri 10.11 (jäägiladu): <see cref="NestRequest.SingleSheet"/> – iga grupp täidab ainult ühe lehe (knapsack), ülejäänu jääb paigutamata.</summary>
        public bool SingleSheet { get; init; }

        /// <summary>Jüri 02.11: kiire nestingu nurka lükkamise ülempiir (s).</summary>
        public double QuickCornerSeconds { get; init; } = 1;

        /// <summary>One diagnostics line; a failing sink never disturbs the run.</summary>
        public void Say(string line)
        {
            if (_diagnostics == null) return;
            try { _diagnostics(line); }
            catch (Exception) { /* the receiver's problem: nesting goes on */ }
        }
    }

    private const long Mb = 1024 * 1024;

    /// <summary>A memory limit in megabytes for the logs and the texts, rounded to the nearest (1279.6 MB is 1280 MB in every line,
    /// also in the page's RUN START line: <c>NestProcessLimits.SolverMemoryLimitMiB</c> rounds the same way).</summary>
    private static long MbOf(long bytes) => (bytes + Mb / 2) / Mb;

    /// <summary>Automatic memory limit of the solver: the smaller of half the memory and the free memory less 1 GB, but at
    /// least a quarter of the memory between 512 MB and 4 GB (4 GB on a PC with 8 GB or more; a job that needs less than that
    /// must still run on a busy PC whose "free" memory is only a few GB). The same formula as Seaded → Jõudlus "automaatne"
    /// (<see cref="PerformanceSettings.AutoMemoryLimitBytes"/>).</summary>
    internal static long AutomaticMemoryLimitBytes(long totalBytes, long availableBytes)
        => PerformanceSettings.AutoMemoryLimitBytes(totalBytes, availableBytes);

    /// <summary>The memory a solver run's limit is derived from: the PC's total and free physical memory in bytes, both
    /// reduced to what a memory-limited job object around this process leaves (<c>InJob</c>). The page computes the limit of
    /// Seaded → Jõudlus from these, so the limit it logs is the one the service applies.</summary>
    public static (long TotalBytes, long AvailableBytes, bool InJob) MemoryBudget()
    {
        try { return SystemMemory.Budget(); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or EntryPointNotFoundException or DllNotFoundException)
        {
            return (0, 0, false);
        }
    }

    public static NestProcessLimits RuntimeLimits(AppSettings settings)
    {
        var budget=MemoryBudget();
        SystemMemory.TryPhysical(out long physical,out long free);
        if(physical<=0){physical=budget.TotalBytes;free=budget.AvailableBytes;}
        return PerformanceSettings.NestLimitsWithinBudget(settings,physical,free,Environment.ProcessorCount,
            budget.InJob?budget.AvailableBytes:null);
    }

    private static string OneLine(string text) => text.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private int _staleReported;

    /// <summary>Once per service instance: leftover work folders (a run during which the app ended) are reported, and those
    /// older than a day are removed.</summary>
    private void ReportStaleWorkFolders(RunContext ctx)
    {
        if (Interlocked.Exchange(ref _staleReported, 1) != 0) return;
        CleanStaleWorkFolders(WorkRoot, ctx.Say, TimeSpan.FromDays(1));
    }

    /// <summary>Reports every work folder under <paramref name="workRoot"/> through <paramref name="report"/> (age, size of its
    /// input.json: the job of a run that never finished) and then deletes those older than <paramref name="olderThan"/>.
    /// Returns the folders that were found. Never throws for file-system errors.</summary>
    public static IReadOnlyList<string> CleanStaleWorkFolders(string workRoot, Action<string>? report, TimeSpan olderThan)
    {
        var found = new List<string>();
        try
        {
            if (!Directory.Exists(workRoot)) return found;
            var now = DateTime.UtcNow;
            foreach (var dir in Directory.GetDirectories(workRoot))
            {
                try
                {
                    var info = new DirectoryInfo(dir);
                    var created = info.CreationTimeUtc;
                    var input = new FileInfo(Path.Combine(dir, "input.json"));
                    var certificate = new FileInfo(Path.Combine(dir, "solution.json"));
                    bool old = now - created > olderThan && now - info.LastWriteTimeUtc > olderThan;
                    found.Add(dir);
                    report?.Invoke(FormattableString.Invariant($"leftover work folder: {dir} created={created.ToLocalTime():yyyy-MM-dd HH:mm:ss} ")
                        + FormattableString.Invariant($"input={(input.Exists ? input.Length : -1)}B certificate={(certificate.Exists ? certificate.Length : -1)}B ")
                        + (old ? "removed (older than a day)" : "kept (a run that did not finish, or one that is running now)"));
                    if (old) Directory.Delete(dir, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return found;
    }

    /// <summary>E.g. "S355 3 mm: 5 lehte, 3 paigutust, viimane leht 1585 mm, jääk 1415×1500 mm, kordulehed".</summary>
    private static string Summary(string label, GroupResult group, double gap)
    {
        var tail = SheetRemnant.Of(group.Sheets[^1], gap);
        return $"{label}: {group.Sheets.Sum(s => Math.Max(1, s.RepeatCount))} lehte, {group.Sheets.Count} paigutust, "
            + $"viimane leht {tail.UsedLength:0} mm, {tail.Text.ToLowerInvariant()}" + (group.Homogeneous ? ", kordulehed" : string.Empty);
    }

    private static NestProgress Snapshot(List<NestSheet> done, List<NestSheet> current, string label,
        int required, TimeSpan elapsed, int groupIndex, int groupCount, string? status, double gap)
    {
        var all = done.Concat(current).ToList();
        Name(current, label, done.Count);
        string stage = groupCount > 1 ? $"{label} ({Math.Min(groupIndex + 1, groupCount)}/{groupCount})" : label;
        // The group's sheets are arranged with the least used one last; its remnant is what the search is improving.
        if (current.Count > 0) stage += " · " + SheetRemnant.Of(current[^1], gap).Text.ToLowerInvariant();
        return new NestProgress(all, all.Sum(s => s.ProducedPartCount), required, elapsed,
            status == null ? stage : $"{stage} · {status}", LayoutChanged: status == null);
    }

    private static void Name(List<NestSheet> sheets, string label, int startIndex)
    {
        for (int i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            if (!sheet.SheetName.StartsWith(label, StringComparison.Ordinal))
                sheet.SheetName = $"{label} · {sheet.SheetName}";
            sheet.Index = startIndex + i;
            foreach (var pp in sheet.PlacedParts) pp.SheetIndex = sheet.Index;
        }
    }

    /// <param name="Rings">The outline the solver gets, in the part's own frame (footprint at 0,0). Holes no part of the
    /// material group can fit into are left out (<see cref="WithoutUselessHoles"/>); the outer rings always stay, so the
    /// footprint is the real one.</param>
    internal sealed record ItemType(Part Part, List<List<Point2D>> Rings, IReadOnlyList<int> Angles, bool Mirror)
    {
        /// <summary>Holes (and islands inside them) left out of <see cref="Rings"/>, and their vertices.</summary>
        public int HolesDropped { get; init; }
        public int VerticesDropped { get; init; }

        /// <summary>The outline with every hole, when some were left out of <see cref="Rings"/>.</summary>
        public List<List<Point2D>>? AllRings { get; init; }

        /// <summary>Jüri 02.11: angles the one-type pattern of quick nesting may use (<see cref="PatternSheet"/>): the allowed angles before quick
        /// nesting (or the symmetry folding, <see cref="WithSymmetry"/>) narrowed <see cref="Angles"/> for the solver; null = <see cref="Angles"/>.</summary>
        public IReadOnlyList<int>? PatternAngles { get; init; }
        /// <summary>Jüri 18.11: kiire nestingu tüübil kõik nurgakandidaadid ja peegeldus (kiire tee kasutab ainult 0°/180°) – otsing kõigi
        /// eksemplaridega (<see cref="QuickMixedRace"/>) saab need nagu Täpsem nesting; lehele mahtumist kontrollitakse alles siis (laisalt).</summary>
        public IReadOnlyList<int>? FullAngles { get; init; }
        public bool FullMirror { get; init; }

        /// <summary>Jüri 02.11: the symmetry of <see cref="Rings"/> (holes the solver gets included), set by <see cref="WithSymmetry"/> when
        /// <see cref="SymmetryReduction"/> is on; null otherwise.</summary>
        public ShapeSymmetry? Symmetry { get; init; }

        /// <summary>Jüri 02.11: orientations (angles × 2 with mirror) before <see cref="WithSymmetry"/> folded them; 0 = not folded.</summary>
        public int OrientationsBefore { get; init; }

        /// <summary>Orientations the solver prepares for this part: angles × 2 with mirror.</summary>
        public int Orientations => ShapeSymmetry.Orientations(Angles.Count, Mirror);

        /// <summary>The rings the area bounds are computed from: the outline with every hole, as before 2.7.17. Leaving
        /// holes out changes what the solver gets, not when a search counts as finished (measured: with the filled area
        /// as the bound a flange job ended sooner, on a last sheet 46 mm longer).</summary>
        public List<List<Point2D>> BoundRings => AllRings ?? Rings;
    }

    /// <param name="Homogeneous">The layout is the homogeneous variant (repeated single-type sheets, the rest mixed).</param>
    private sealed record GroupResult(List<NestSheet> Sheets, List<NestViolation> Removed, List<NestSkippedPart> Skipped, bool Stopped)
    {
        public bool Homogeneous { get; init; }

        /// <summary>Why this layout is empty or incomplete (time limit, Stop, engine exit, unreadable result, memory limit);
        /// null when the run itself ended in order.</summary>
        public RunIssue? Issue { get; init; }

        /// <summary>The failure of the main search (memory limit, engine exit, unreadable result) when this complete layout is the
        /// repeated set that replaced it; null otherwise (see <see cref="NestOutcome.RescuedFrom"/>).</summary>
        public RunIssue? Rescued { get; init; }

        /// <summary>The run ended because its layout had stopped improving (automatic mode's patience): the group's early end.</summary>
        public bool IdleEnd { get; init; }
    }

    internal const string LeftoversObjective = "bin-packing-with-leftovers";
    private const string KnapsackObjective = "knapsack";

    /// <summary>Least time left that a homogeneous variant is started with.</summary>
    private const double VariantMinSeconds = 2;

    /// <summary>Once the least sheet area is reached the solver keeps shrinking the last sheet; the run ends when that has
    /// not improved for this long (and for a quarter of the run so far).</summary>
    private const double TailPatienceSeconds = 1.5;

    /// <summary>Longest knapsack run that finds how many copies of one part type a sheet holds.</summary>
    private const double KnapsackSeconds = 4;

    /// <summary>One solver process.</summary>
    /// <param name="BinCopies">Copies of every sheet size the solver may use.</param>
    /// <param name="Limit">Hard time limit of the run.</param>
    /// <param name="Patience">Automatic mode: end when nothing improved for this long (0 = off).</param>
    /// <param name="Target">Knapsack: end as soon as this many copies are on the sheet.</param>
    private sealed record SolverJob(string Objective, int BinCopies, double Limit, double Patience, int Target = 0)
    {
        public bool Leftovers => Objective == LeftoversObjective;

        /// <summary>What the run is for (diagnostics): "mixed", "first", "kit", "knapsack", "rest" or "tail".</summary>
        public string Kind { get; init; } = "mixed";

        /// <summary>A run whose layout is the group's result when nothing better comes; when it ends without any layout its
        /// input is kept as evidence (<see cref="NestRequest.FailedRunDir"/>).</summary>
        public bool Main => Kind is "mixed" or "first";

        /// <summary>Several sheet sizes: without the tree search. For the search over all copies after a set has been
        /// nested (a layout exists already, and the tree search's memory grows with time).</summary>
        public bool KnapsackOnly { get; init; }

        /// <summary>Normal end of the run; it only goes on to <see cref="Limit"/> while the last sheet could still be saved.</summary>
        public double SoftLimit { get; init; } = double.PositiveInfinity;

        /// <summary>Deadline while the run has no layout yet (at most <see cref="Limit"/>). The mixed search of one sheet size
        /// gets its stretch (up to twice the automatic budget) in <see cref="Limit"/> – the solver's own limit – but the
        /// stretch is only for saving a nearly empty last sheet of a layout (plan S2): without a layout the run ends here.</summary>
        public double NoLayoutLimit { get; init; } = double.PositiveInfinity;

        /// <summary>Jüri 02.11 (B): automatic time, the group's main search – while the run has no layout it may wait for the first one up to this
        /// many seconds (what the job budget has left, <see cref="FirstLayoutWaitSeconds"/>), beyond <see cref="NoLayoutLimit"/> and even
        /// <see cref="Limit"/>; the solver's own time limit grows with it. Once a layout is there the normal limits apply again: a first layout
        /// after <see cref="Limit"/> ends the run at once. 0 = no such wait.</summary>
        public double FirstLayoutWait { get; init; }

        /// <summary>2.7.27, save-sheet search: the sheet area this run is after (one sheet less than the layout it tries to
        /// beat); 0 = only the parts' own area bound. Once reached, a leftovers run ends when its last sheet stops shrinking.</summary>
        public double TargetArea { get; init; }

        /// <summary>2.7.27, save-sheet search: a run with a <see cref="TargetArea"/> whose layout has not reached it gives up when
        /// that layout has not improved for this long, or for half the time its first layout took when that is longer (0 = never),
        /// but not before <see cref="GiveUpAfter"/>.</summary>
        public double GiveUpSeconds { get; init; }

        /// <summary>2.7.27 (review 1): seconds into the run before which a layout that has not reached <see cref="TargetArea"/> is
        /// not given up.</summary>
        public double GiveUpAfter { get; init; }

        /// <summary>2.7.27: extra solver command-line arguments of this run (the save-sheet search's algorithm).</summary>
        public IReadOnlyList<string>? Arguments { get; init; }

        /// <summary>2.7.27 (review 1): a run that starts while a layout is already shown (the save-sheet search, the sparse-sheet
        /// pass) sends a status-only report about once a second also before its own first layout, so the page's "paranemist pole
        /// N s" keeps counting (the first 2.7.27 sent one report at the start of a run that then had no layout for up to 21 s).</summary>
        public bool StatusBeforeLayout { get; init; }
    }

    /// <summary>The last sheet is worth a longer search (twice the patience, up to twice the automatic budget) when it is
    /// nearly empty and all parts' own area would fill one sheet less to at most <see cref="SaveSheetFill"/>.</summary>
    private const double SaveSheetTail = 0.25, SaveSheetFill = 0.85;

    /// <summary>2.7.27: the save-sheet search runs when the least used sheet takes at most this share of its sheet along the
    /// long side (Jüri's TB Works job: about a quarter of the sheet with 15 sheets).</summary>
    private const double SaveSheetSparseTail = 0.5;

    /// <summary>2.7.27: a part is turned across the sheet (its long side along the sheet's short side: upright on a landscape
    /// sheet) when its long side fits across the usable sheet and is at least this share of it (the long panels of Jüri's TB
    /// Works job take 85–99 % of the usable width).</summary>
    private const double AcrossShare = 2.0 / 3.0;

    /// <summary>2.7.27: least time the save-sheet search is started with, and least time it may wait for its first layout.</summary>
    private const double SaveSheetMinSeconds = 10;

    /// <summary>2.7.27: share of the rest of the group's stretch the save-sheet search may use (at least
    /// <see cref="SaveSheetMinSeconds"/>); the rest stays for the variants and the end of the group.</summary>
    internal const double SaveSheetShare = 0.3;

    /// <summary>2.7.27: a save-sheet run whose layout saves no sheet gives up when that layout has not improved for this long
    /// (or for half the time its first layout took), but not before <see cref="SaveSheetMinSeconds"/> into the run (review 1).
    /// Measured on TB Works × 4 sets: its one layout came after 3.7 s and nothing better in the next 49 s. On the synthetic job
    /// of tests/Nesting.Quality (140 parts) the solver's first two layouts keep the sheet count and the one with a sheet less
    /// comes 3.4–8.1 s after them (4.5–9.8 s into the run on a loaded PC): with the 3 s alone the run gave up first (3 of 3 runs
    /// on 08.10.2026).</summary>
    private const double SaveSheetGiveUpSeconds = 3;

    /// <summary>2.7.27: how the save-sheet search starts the solver – one fine pass of its sequential value correction alone
    /// (shapes approximated to 5 % from the start instead of 20 % refined over time), knapsack subproblems with queue 32. On the
    /// TB Works job it gave the 14-sheet layout after 4.5–8 s; the anytime search reached it after 78–115 s, the default
    /// not-anytime search (tree search queue 512, SVC queue 128) after 27–30 s or not at all on a loaded PC. The one exception
    /// to "one sheet size: no algorithm arguments" (tests/Nesting.Regression, section save).</summary>
    internal static readonly string[] SaveSheetArguments =
    {
        "--optimization-mode", "not-anytime", "--use-sequential-value-correction", "1",
        "--sequential-value-correction-subproblem-tree-search-queue-size", "32"
    };

    /// <summary>2.7.27: least budget left for Jüri's sparse-sheet pass as a fallback: below it its attempts get less than about 2 s
    /// each, and attempts of 2–6 s never gave a layout in any measured job (2.7.26 started it from 2 s, at least 15 s with its reserve).</summary>
    private const double SparseFallbackMinSeconds = 15;

    /// <summary>2.7.27 (review 1): longest Jüri's sparse-sheet pass runs after the save-sheet search saved a sheet, and in automatic
    /// mode when there is no sheet to save – only its compact runs then, on at most three groups of sheets (2.7.26 gave each
    /// 1.5–2 s and shortened the last sheet with them).</summary>
    internal const double SparseCompactSeconds = 10;

    /// <summary>2.7.27: one sheet size – when the least used sheet is sparse and the parts' own area fits one sheet less, one
    /// more solver run over all parts tries to save that sheet (<see cref="SaveSheetArguments"/>, long parts across the sheet).
    /// Off only for measurements of the old behaviour.</summary>
    public bool SaveSheetSearch { get; set; } = true;

    /// <summary>One sheet size: the solver keeps the last sheet as short as possible itself. Several sizes: sheet cost (area)
    /// decides and the last sheet is packed again afterwards.</summary>
    internal static string Objective((double Width, double Height, string Name)[] opts)
        => opts.Length == 1 ? LeftoversObjective : SeveralSizesObjective;

    private const string SeveralSizesObjective = "variable-sized-bin-packing";

    /// <summary>Parts go to X = 0 on a landscape sheet, so the remnant is a full-height strip at the far end of X (the right
    /// strip planners cut); on a portrait sheet they go to Y = 0 and the strip is at the top.</summary>
    internal static string LeftoverMode((double Width, double Height, string Name)[] opts)
        => opts.Length == 1 && !NestLayingScope.RemnantAlongX(opts[0].Width, opts[0].Height, NestLayingScope.Direction) ? "bottom" : "left";

    /// <summary>2.7.29 (Jüri 14.10): how a group with TwinLine between SOME parts is solved (measured: tests/Nesting.Regression "--twinline-measure",
    /// 3000 × 1500 sheets, 60 s, sheets used with the last sheet counted by its length; ordinary spacing everywhere → candidate):
    /// mixed job 6.921 → <b>split 6.710</b> / blocks 2x2 6.746 / blocks 1x1 8.565 / every pair at the beam (lower bound, not allowed) 6.542;
    /// rectangle-heavy job 3.876 → <b>split 3.587</b> / blocks 1x1 3.839 / blocks 2x1 4.405 / bound 3.564; small mixed job 1.739 → <b>split 1.703</b>.
    /// The default is therefore the split: the TwinLine parts on sheets of their own with the beam between all of them, the other parts on sheets of
    /// their own with the ordinary spacing, and the two part-filled last sheets nested together again with the ordinary spacing. The block variants
    /// (<see cref="TwinLineBlocks"/>) stay available for measurements, they are not faster or better and one run found no layout in 60 s.
    /// Several variants: each is a full group search with a share of the budget; the best layout wins.
    /// Independent check 14.10: the split alone cannot use the room that large ordinary parts leave on a sheet for small TwinLine parts, so with a few
    /// large ordinary parts and many small rectangles TwinLine ON needed more sheets than OFF (5 against 4; cost 4.045 against 3.985, 3.665 against 3.495).
    /// The ordinary spacing everywhere is therefore a second candidate (the split first: a tie goes to TwinLine): TwinLine ON is never worse than OFF.
    /// Measured with 60 s on the 372-part and the 1640-part jobs (the searches end by themselves after 7-25 s): split 1.689 / 3.575, split + ordinary the same.</summary>
    internal static IReadOnlyList<TwinLineBlockOptions> TwinLineVariants { get; set; } = new[] { TwinLineBlockOptions.Split, TwinLineBlockOptions.Plain };

    /// <summary>Off only for measurements: a group with TwinLine between some parts is then nested with the ordinary spacing everywhere.</summary>
    internal static bool TwinLineBlocksEnabled { get; set; } = true;

    /// <summary>The group of one material and thickness with the TwinLine rule of the job (2.7.29): between two TwinLine parts the beam width, between
    /// every other pair the ordinary spacing – never less than required. The solver knows one spacing only, so
    ///  - no TwinLine part (or the switch off): the ordinary spacing everywhere, as before;
    ///  - TwinLine parts only: the beam width everywhere (every pair is a TwinLine pair);
    ///  - both: the copies of each TwinLine part are laid out in grid blocks at the beam width beforehand (<see cref="TwinLineBlocks"/>), the
    ///    solver nests the blocks and the other parts with the ordinary spacing and the blocks are expanded to the real parts afterwards.</summary>
    private async Task<GroupResult> SolveTwinLineGroupAsync(
        List<Part> parts, (double Width, double Height, string Name)[] opts, NestRules rules, int rotStep,
        double limit, double stretch, double patience, Action<List<NestSheet>, string?> report, RunContext ctx,
        CancellationToken stop, CancellationToken cancel)
    {
        var active = parts.Where(p => p.Quantity > 0).ToList();
        var groupRules = rules.ForGroup(active);
        bool anyTwin = rules.TwinLine && active.Any(p => p.TwinLineAllowed);
        // Jüri 10.11 (jäägiladu): ühe lehe käik (laojääk) – TwinLine'i plokke ei tehta, kogu grupp ühe vahega ühele lehele.
        if (!anyTwin || rules.AllTwinLine(active) || !TwinLineBlocksEnabled || ctx.SingleSheet)
        {
            if (anyTwin) ctx.Say(rules.AllTwinLine(active)
                ? FormattableString.Invariant($"twinline: every part of the group may use TwinLine: spacing {groupRules.EffectiveGap:0.###} mm between all parts")
                : "twinline: blocks switched off: ordinary spacing between all parts");
            return await SolveGroupAsync(parts, opts, groupRules, rotStep, limit, stretch, patience, report, ctx, stop, cancel, waitForFirstLayout: true).ConfigureAwait(false);
        }

        // Candidates: the ordinary spacing everywhere (always first: TwinLine must never make a job worse than the switch off) and the block variants.
        // The first one gets half of the budget, the others share the rest; the best layout wins, a tie goes to the earlier one.
        var variants = TwinLineVariants.Count == 0 ? new[] { TwinLineBlockOptions.Plain } : TwinLineVariants.ToArray();
        GroupResult? best = null;
        List<NestSheet>? bestExpanded = null;
        string bestLabel = string.Empty;
        double tie = TailTieShare * opts.Max(o => o.Width * o.Height);
        var clock = Stopwatch.StartNew();
        for (int vi = 0; vi < variants.Length; vi++)
        {
            if (vi > 0 && (stop.IsCancellationRequested || clock.Elapsed.TotalSeconds >= limit - 1)) break;
            bool plainRun = variants[vi].IsPlain || variants[vi].IsSplit;
            var plan = plainRun ? TwinLineBlocks.Plan(parts, opts, rules with { TwinLine = false }) : TwinLineBlocks.Plan(parts, opts, rules, variants[vi] with { RotationStepDeg = rotStep });
            foreach (var note in plan.Notes) ctx.Say("twinline: " + note);
            if (!plainRun && !plan.HasBlocks)
            {
                ctx.Say("twinline: no block can be made (parts too few or too large): ordinary spacing between all parts");
                if (best != null) continue;
                return await SolveGroupAsync(parts, opts, groupRules, rotStep, limit, stretch, patience, report, ctx, stop, cancel, waitForFirstLayout: true).ConfigureAwait(false);
            }
            if (!plainRun) ctx.Say("twinline: blocks " + plan.Describe());
            else ctx.Say(variants[vi].IsSplit ? "twinline: candidate with the TwinLine parts on sheets of their own" : "twinline: candidate with the ordinary spacing between all parts");
            double weight = variants.Length == 1 ? 1 : vi == 0 ? 0.5 : 0.5 / (variants.Length - 1);
            double myLimit = Math.Max(1, Math.Min(limit * weight, limit - clock.Elapsed.TotalSeconds)), myStretch = Math.Max(myLimit, stretch * weight);
            var solverParts = plan.SolverParts.ToList();
            void Wrapped(List<NestSheet> current, string? status) => report(plan.HasBlocks ? plan.Expand(current, rules) : current, status);
            GroupResult result;
            if (variants[vi].IsSplit)
            {
                // The TwinLine parts alone (every pair is a TwinLine pair: the beam as one spacing) and the others alone (the ordinary spacing): different sheets, so no mixed pair exists.
                var twinParts = parts.Where(p => p.Quantity > 0 && p.TwinLineAllowed).ToList();
                var otherParts = parts.Where(p => p.Quantity > 0 && !p.TwinLineAllowed).ToList();
                double twinShare = (double)twinParts.Sum(p => p.Quantity) / Math.Max(1, twinParts.Sum(p => p.Quantity) + otherParts.Sum(p => p.Quantity));
                var twinRules = rules.ForGroup(twinParts);
                // 2.7.29 kontroll: the page shows the improving layout while the search runs (as with one search): first the TwinLine sheets, then those
                // sheets and the layout of the others so far – every part of such a layout is on a sheet of its own class, so the pair rule holds.
                var first = await SolveGroupAsync(twinParts, opts, twinRules, rotStep, Math.Max(1, myLimit * twinShare), Math.Max(1, myStretch * twinShare), patience, (c, s) => { if (best == null) Wrapped(c, s); }, ctx, stop, cancel).ConfigureAwait(false);
                var second = otherParts.Count == 0 ? new GroupResult(new(), new(), new(), false)
                    : await SolveGroupAsync(otherParts, opts, groupRules, rotStep, Math.Max(1, myLimit * (1 - twinShare)), Math.Max(1, myStretch * (1 - twinShare)), patience, (c, s) => { if (best == null) Wrapped(first.Sheets.Concat(c).ToList(), s); }, ctx, stop, cancel).ConfigureAwait(false);
                result = new GroupResult(first.Sheets.Concat(second.Sheets).ToList(), first.Removed.Concat(second.Removed).ToList(),
                    first.Skipped.Concat(second.Skipped).ToList(), first.Stopped || second.Stopped)
                { Issue = first.Issue ?? second.Issue, Rescued = first.Rescued ?? second.Rescued };
                // The two classes each end with a part-filled last sheet. Those two sheets' parts are nested together again with the ordinary spacing
                // (valid for every pair) and the result replaces them when it needs fewer sheets or ends shorter.
                if (first.Sheets.Count > 0 && second.Sheets.Count > 0 && !stop.IsCancellationRequested && result.Issue == null)
                {
                    int ta = SheetRemnant.TailIndex(first.Sheets, groupRules.EffectiveGap), tb = SheetRemnant.TailIndex(second.Sheets, groupRules.EffectiveGap);
                    var sa = first.Sheets[ta]; var sb = second.Sheets[tb];
                    if (sa.RepeatCount <= 1 && sb.RepeatCount <= 1)
                    {
                        var mergedParts = LayoutRebuild.Parts(new[] { sa, sb });
                        double mergeSeconds = Math.Clamp(myLimit * 0.15, 2, 20);
                        var merge = await SolveGroupAsync(mergedParts, opts, groupRules, rotStep, mergeSeconds, mergeSeconds, patience, (c, s) => { }, ctx, stop, cancel).ConfigureAwait(false);
                        var rest = first.Sheets.Where((s, i) => i != ta).Concat(second.Sheets.Where((s, i) => i != tb)).ToList();
                        var merged = rest.Concat(merge.Sheets).ToList();
                        if (merge.Skipped.Count == 0 && merge.Removed.Count == 0 && merge.Sheets.Sum(s => s.ProducedPartCount) == sa.ProducedPartCount + sb.ProducedPartCount
                            && NestValidator.Validate(merge.Sheets, rules, cancel).Count == 0
                            && Better(ScoreOf(merged, groupRules.EffectiveGap), ScoreOf(result.Sheets, groupRules.EffectiveGap), tie))
                        {
                            ctx.Say(FormattableString.Invariant($"twinline: the two last sheets merged: {merge.Sheets.Count} sheet(s) instead of 2"));
                            result = result with { Sheets = merged };
                        }
                    }
                }
                if (best == null) Wrapped(result.Sheets, null);
            }
            else
                result = await SolveGroupAsync(solverParts, opts, groupRules, rotStep, myLimit, myStretch, patience,
                    best == null ? Wrapped : (current, status) => { }, ctx, stop, cancel).ConfigureAwait(false);
            var expanded = plan.HasBlocks ? plan.Expand(result.Sheets, rules) : result.Sheets;
            var removed = result.Removed.SelectMany(v => ExpandViolation(plan, v, rules)).ToList();
            // The pair rule is checked once more on the real parts (members at the beam width, every other pair at the ordinary spacing).
            var invalid = NestValidator.RemoveInvalid(expanded, rules, cancel);
            removed.AddRange(invalid);
            var skipped = result.Skipped.Select(k => ExpandSkipped(plan, k)).ToList();
            var candidate = result with { Sheets = expanded, Removed = removed, Skipped = skipped };
            ctx.Say(FormattableString.Invariant($"twinline: variant {variants[vi].Label}: {expanded.Sum(x => Math.Max(1, x.RepeatCount))} sheets, placed {expanded.Sum(x => x.ProducedPartCount)}, removed {removed.Count}, skipped {skipped.Sum(k => k.Quantity)}"));
            if (best == null || candidate.Skipped.Sum(k => k.Quantity) + candidate.Removed.Count < best.Skipped.Sum(k => k.Quantity) + best.Removed.Count
                || candidate.Skipped.Sum(k => k.Quantity) + candidate.Removed.Count == best.Skipped.Sum(k => k.Quantity) + best.Removed.Count
                   && Better(ScoreOf(expanded, groupRules.EffectiveGap), ScoreOf(bestExpanded!, groupRules.EffectiveGap), tie))
            {
                best = candidate;
                bestExpanded = expanded;
                bestLabel = variants[vi].Label;
            }
            if (result.Stopped && stop.IsCancellationRequested) break;
        }
        ctx.Say("twinline: chosen variant " + bestLabel);
        if (best != null && variants.Length > 1) report(best.Sheets, null);
        return best!;
    }

    private static IEnumerable<NestViolation> ExpandViolation(TwinLinePlan plan, NestViolation v, NestRules rules)
    {
        if (!plan.Blocks.TryGetValue(v.Part.Part.Id, out var block))
        {
            yield return v;
            yield break;
        }
        foreach (var member in TwinLinePlan.ExpandOne(block, v.Part, rules))
            yield return v with { Part = member, Other = null, Message = $"{block.Source.Name}: {v.Message}" };
    }

    private static NestSkippedPart ExpandSkipped(TwinLinePlan plan, NestSkippedPart k)
        => plan.Blocks.TryGetValue(k.Part.Id, out var block)
            ? new NestSkippedPart(block.Source, k.Quantity * block.Members.Count, k.Reason, k.Message)
            : k;

    /// <param name="limit">The group's budget.</param>
    /// <param name="stretch">Longest the mixed search may run while its last sheet could still be saved (≥ <paramref name="limit"/>).</param>
    /// <param name="waitForFirstLayout">Jüri 02.11 (B): the call solves the whole material group (not a TwinLine variant's share), so its main
    /// search may wait for a first layout up to <see cref="RunContext.FirstLayoutCap"/> and an empty result ends in <see cref="RowFallback"/>.</param>
    private async Task<GroupResult> SolveGroupAsync(
        List<Part> parts, (double Width, double Height, string Name)[] opts, NestRules rules, int rotStep,
        double limit, double stretch, double patience, Action<List<NestSheet>, string?> report, RunContext ctx,
        CancellationToken stop, CancellationToken cancel, bool waitForFirstLayout = false)
    {
        var items = new List<ItemType>();
        var skipped = new List<NestSkippedPart>();
        foreach (var p in parts)
        {
            cancel.ThrowIfCancellationRequested();
            bool holes = PartPlacement.HolesOpen(p, rules.UseHoles);
            var rings = PartPlacement.Shape(p, 0, false, false, rules.TrueShape, holes).Rings.Select(r => r.ToList()).ToList();
            var candidates = NestAngles.Candidates(rings, rotStep, rules.AnglesFor(p));
            // Jüri 18.11: mahtumine on ümbritseva kasti küsimus – välisservast piisab (avadega kuju: P-RL-005 21 513 avaga 0,27 s nurga kohta,
            // 1° sammuga 360 nurka = 97 s ettevalmistust).
            bool Fits(int a) => opts.Any(o => NestGeometry.Fits(PartPlacement.Shape(p, a, false, false, rules.TrueShape, false),
                rules.Margin, rules.Margin, o.Width, o.Height, rules.Margin));
            // Jüri 02.11: kiire nesting – ainult 0° ja 180° (või 90° ja 270°, kui detail nii ei mahu), peegelduseta: ainult kitsendab lubatut.
            var angles = ctx.Quick ? QuickAngles(candidates, Fits) : candidates.Where(Fits).ToList();
            if (angles.Count == 0)
            {
                skipped.Add(new(p, p.Quantity, NestSkipReason.NoFit, NoFitMessage(p, candidates, opts, rules, holes)));
                continue;
            }
            // (The one-type pattern needs no solver, so it may use the allowed right angles that quick nesting kept from the solver.)
            items.Add(new(p, rings, angles, rules.MirrorAllowed(p) && !ctx.Quick)
            {
                PatternAngles = ctx.Quick ? candidates.Where(a => ((a % 360) + 360) % 360 % 90 == 0).Where(Fits).ToList() : null,
                FullAngles = ctx.Quick && QuickMixedRace && parts.Count >= 2 ? candidates : null,
                FullMirror = rules.MirrorAllowed(p)
            });
        }
        // Holes that no part of this group can fit into only slow the solver down (measured on one order of 150 plate
        // parts: 96 % of the vertices, no layout before the time limit, 270 MB result, 1.4 GB memory), so they are filled
        // for the solver. The validator still checks every layout against the real outlines.
        if (DropUselessHoles)
        {
            items = WithoutUselessHoles(items);
            cancel.ThrowIfCancellationRequested();
        }
        // Jüri 02.11: orientations that give the same shape (on these rings: the holes the solver gets count) are folded – every variant and
        // solver run below gets the fewer orientations; the one-type pattern keeps its angles (it dedupes by the same symmetry itself).
        if (SymmetryReduction)
        {
            items = WithSymmetry(items, opts, rules, rotStep);
            cancel.ThrowIfCancellationRequested();
        }
        // Jüri 10.11 (jäägiladu): laojäägi käik – üks leht (opts[0]) täidetakse knapsackiga võimalikult suure detailide pinnaga (laojääki on täpselt
        // üks, lehe mõõtu korrata ei tohi). Mis ei mahu, jääb paigutamata: RemnantFirstNesting nestib selle täislehtedele.
        if (ctx.SingleSheet)
            return await SingleSheetAsync(items, opts[0], rules, Math.Max(0.5, limit), report, skipped, ctx, stop, cancel).ConfigureAwait(false);
        // 2.7.27: no reserve. 2.7.26 kept 40 % of the budget (at most 45 s) from the main search and the variants for the
        // sparse-sheet pass below; the repeated-sheet variant then lacked time (tests/Nesting.Quality "paneelid 12×520 +
        // 12×500": 4 layouts instead of 3, 21.7 s instead of 14.6 s). The save-sheet search after the main search uses a capped
        // share of the stretch instead, the sparse-sheet pass only what is left of the budget.
        double totalDeadline = stretch;
        var clock = Stopwatch.StartNew();
        double Remaining() => limit - clock.Elapsed.TotalSeconds;
        double tie = TailTieShare * opts.Max(o => o.Width * o.Height);
        // Jüri 02.11: kiire nesting jätab variandid (kordulehed pärast segapaigutust, komplektid, ribad) vahele; ühe tüübi lehed tulevad enne (all).
        bool tryHomogeneous = !ctx.Quick && HomogeneousSheets && HomogeneousCandidates(items, opts, rules.Margin).Count > 0;
        bool tryRepeatedKit = !ctx.Quick && items.Count >= 2 && CommonCopies(items) >= 2;
        // Jüri 27.10: pikkade ribade vöö variant (vt StripFirstAsync).
        bool tryStrips = !ctx.Quick && StripFirst && StripCopies(items, opts, rules) >= StripBand.MinCopies;
        // Kiri p 3.1: mitme lehemõõdu ja valitud ladumise suunaga jääb aega viimase lehe uuesti pakkimiseks suunas (CompactTailAsync).
        double directionReserve = DirectionReserve(opts, limit);

        // The layout the caller sees; a later variant is shown only when it is at least as good (ties go to the
        // homogeneous one), and status-only reports repeat this very layout.
        List<NestSheet> shown = new();
        double shownAt = 0; // when the shown layout last changed (status texts say how long nothing has improved)
        void Show(List<NestSheet> sheets) { shown = sheets; shownAt = clock.Elapsed.TotalSeconds; report(sheets, null); }
        // Status of a search after the main one: how long the shown layout has not improved, and what is being tried.
        string Idle(string doing) => FormattableString.Invariant($"paranemist pole {Math.Max(0, clock.Elapsed.TotalSeconds - shownAt):0} s, {doing}");
        void Report(List<NestSheet> sheets, string? status) { if (status == null) Show(sheets); else report(sheets, status); }
        void Offer(List<NestSheet>? sheets, string? status)
        {
            if (sheets == null) { if (status != null && shown.Count > 0) report(shown, status); return; }
            if (!Better(ScoreOf(shown, rules.EffectiveGap), ScoreOf(sheets, rules.EffectiveGap), tie)) Show(sheets);
        }

        // Mixed layout of all parts, shown as soon as the first one is checked. The solver refuses the whole instance when
        // it cannot use one outline (e.g. one that touches itself). That part is skipped with the reason and the rest is
        // solved again; every retry drops a part, so this ends.
        // With a homogeneous variant to try, the mixed search normally ends at its share of the budget. That share is only
        // the soft limit: a first layout that takes longer may still use the whole budget, so the group never ends
        // without a layout while time is left.
        // A large job of sets on several sheet sizes: one set first (see KitFirstCopies).
        GroupResult? kitFirst = null;
        RunIssue? kitIssue = null;
        bool kitTried = false;
        double kitSeconds = 0;
        int copies = items.Sum(i => i.Part.Quantity);
        if (opts.Length > 1 && tryRepeatedKit && copies >= KitFirstCopies && !stop.IsCancellationRequested)
        {
            kitTried = true;
            ctx.Say(FormattableString.Invariant($"set first: copies={copies} sets={CommonCopies(items)} (from {KitFirstCopies} copies on one set is nested before all copies)"));
            (kitFirst, kitIssue) = await RepeatedKitAsync(items, opts, rules, patience, Math.Max(0.5, Remaining()), Offer, ctx, stop, cancel).ConfigureAwait(false);
            kitSeconds = clock.Elapsed.TotalSeconds;
        }
        bool skipMixed = kitFirst != null && (stop.IsCancellationRequested || Remaining() < 2 * kitSeconds);
        if (skipMixed)
            ctx.Say(FormattableString.Invariant($"search over all copies skipped: {Math.Max(0, Remaining()):0.#} s left, one set took {kitSeconds:0.#} s"));
        // The set got no complete layout and the budget is used up (or Stop was pressed): a search over all copies, a far
        // larger job, cannot give a layout in what is left, and a solver that overran the set's limit would only be waited
        // for again (S2). The group ends with the set's reason.
        if (kitTried && kitFirst == null && (stop.IsCancellationRequested || Remaining() < VariantMinSeconds))
        {
            ctx.Say(FormattableString.Invariant($"search over all copies skipped: {Math.Max(0, Remaining()):0.#} s left, the set got no complete layout ({kitIssue?.Reason ?? NestEndReason.None})"));
            // (An incomplete set is not shown, so a time or Stop reason is the one for no layout at all.)
            var setIssue = kitIssue switch
            {
                { Reason: NestEndReason.TimeLimit } => RunIssue.TimeLimit(false),
                { Reason: NestEndReason.UserStop } => RunIssue.UserStop(false),
                null => stop.IsCancellationRequested ? RunIssue.UserStop(false) : RunIssue.TimeLimit(false),
                _ => kitIssue
            };
            var (reason, message) = setIssue.Skip;
            return new(new(), new(), skipped.Concat(items.Select(i => new NestSkippedPart(i.Part, i.Part.Quantity, reason, message))).ToList(),
                setIssue.Reason is NestEndReason.TimeLimit or NestEndReason.UserStop) { Issue = setIssue };
        }

        // Jüri 02.11: kiire nesting – kui lehe täitvad tüübid katavad suurema osa eksemplaridest (143 hammasratast), ei pakita kõiki eksemplare
        // korraga: üks leht mustrina (ruudustik või 0°/180° paarid ilma mootorita, või lühike knapsack – kumb mahutab rohkem), korratult, ülejäänu
        // segamini; mis aja jooksul ei mahtunud, läheb ridadesse.
        GroupResult? quickFirst = null;
        if (ctx.Quick && items.Count > 0 && !stop.IsCancellationRequested && QuickDominant(items, opts, rules.Margin))
        {
            var quickClock = Stopwatch.StartNew();
            ctx.Say(FormattableString.Invariant($"quick: one-type sheets first (pattern or knapsack, repeated), the rest mixed; {Math.Max(0, Remaining()):0.#} s"));
            // Jüri 18.11: mitme tüübiga jääb osa ajast otsingule kõigi eksemplaridega (QuickMixedRace).
            double mixedReserve = QuickMixedRace && items.Count >= 2 ? QuickMixedShare * Math.Max(0, Remaining() - directionReserve) : 0;
            quickFirst = await HomogeneousAsync(items, opts, rules, patience, () => Remaining() - directionReserve - mixedReserve, new GroupResult(new(), new(), new(), false),
                Offer, ctx, stop, cancel, quick: true).ConfigureAwait(false);
            if (quickFirst is { Sheets.Count: 0 }) quickFirst = null;
            if (quickFirst != null && quickFirst.Skipped.Count > 0 && !ctx.UserStop.IsCancellationRequested && !cancel.IsCancellationRequested)
                quickFirst = CompleteWithRows(quickFirst, items, opts, rules, ctx, cancel);
            ctx.Say(quickFirst == null ? FormattableString.Invariant($"quick: no one-type pattern ({quickClock.Elapsed.TotalSeconds:0.0} s), mixed search")
                : FormattableString.Invariant($"quick: one-type sheets: {Physical(quickFirst.Sheets)} sheets, placed {quickFirst.Sheets.Sum(x => x.ProducedPartCount)}/{items.Sum(i => i.Part.Quantity)} in {quickClock.Elapsed.TotalSeconds:0.0} s"));
            if (quickFirst != null) Offer(quickFirst.Sheets, null);
            // Jüri 18.11: ühe-tüübi lehed + ülejääk segamini ei ole mitme tüübiga alati parim – alles jäänud ajaga üks otsing kõigi eksemplaridega
            // (vahetulemused näidatakse ainult siis, kui need pole halvemad); rangelt parem tervik asendab.
            // Kiri v2 kokkupanekule (ConsolidateAsync) jääb oma aeg ka pärast otsingut (ülevaatus 18.11: muidu jäi see ära).
            double consolidateReserve = quickFirst != null && ConsolidateSparse && opts.Length == 1 && ConsolidationWindow(quickFirst.Sheets, items, opts, rules) > 0
                ? QuickConsolidateMinSeconds + 0.5 : 0;
            double raceLimit = Remaining() - directionReserve - consolidateReserve;
            if (quickFirst != null && mixedReserve > 0 && quickFirst.Skipped.Count == 0 && raceLimit >= QuickMixedMinSeconds
                && !stop.IsCancellationRequested && !ctx.UserStop.IsCancellationRequested && !cancel.IsCancellationRequested)
            {
                var raceClock = Stopwatch.StartNew();
                var raceJob = new SolverJob(Objective(opts), copies, raceLimit, Math.Min(patience, raceLimit))
                    { Kind = "quick-mixed", SoftLimit = raceLimit, NoLayoutLimit = raceLimit };
                // Kõik lubatud nurgad ja peegeldus nagu Täpsemas nestingus (paneelid: ainult 0°/180° andis 6 lehte, pööratuga 5).
                bool FitsSheet(Part part, int a) => opts.Any(o => NestGeometry.Fits(PartPlacement.Shape(part, a, false, false, rules.TrueShape, false),
                    rules.Margin, rules.Margin, o.Width, o.Height, rules.Margin));
                var raceItems = items.Select(i =>
                {
                    var full = i.FullAngles?.Where(a => FitsSheet(i.Part, a)).ToList();
                    return i with { Angles = full is { Count: > 0 } ? full : i.Angles, Mirror = i.FullMirror, Symmetry = null };
                }).ToList();
                if (SymmetryReduction) raceItems = WithSymmetry(raceItems, opts, rules, rotStep);
                var (race, _, _) = await RunSolverAsync(raceItems, opts, rules, raceJob, (sheets, status) => Offer(status == null ? sheets : null, status),
                    ctx, stop, cancel).ConfigureAwait(false);
                bool raceWins = race is { Sheets.Count: > 0, Skipped.Count: 0, Removed.Count: 0 }
                    && Better(ScoreOf(race.Sheets, rules.EffectiveGap), ScoreOf(quickFirst.Sheets, rules.EffectiveGap), tie);
                ctx.Say(FormattableString.Invariant($"quick: search over all copies {(race == null ? "gave no layout" : $"{Physical(race.Sheets)} sheets, placed {race.Sheets.Sum(x => x.ProducedPartCount)}")} in {raceClock.Elapsed.TotalSeconds:0.0} s – ")
                    + (raceWins ? "better, replaces the one-type sheets" : $"the one-type sheets stay ({Physical(quickFirst.Sheets)} sheets)"));
                if (raceWins) { quickFirst = race!; Show(race!.Sheets); }
                else if (!ReferenceEquals(shown, quickFirst.Sheets)) Show(quickFirst.Sheets);
            }
        }

        // Jüri 03.11: Täpsem nesting ei tohi anda vähem detaile lehel kui kiire nestingu muster – ühe tüübi grupil (lehe täitev tüüp) on mustri
        // paigutus (korratud leht + sama mustri osaline leht, ilma mootorita) algseis: see näidatakse kohe, mootori paigutused ainult siis, kui need
        // pole halvemad (Better), ja lõpus jääb muster, kui ükski otsing seda ei ületanud.
        GroupResult? patternFirst = null;
        if (!ctx.Quick && PatternIncumbent && HomogeneousSheets && rules.TrueShape && items.Count == 1 && kitFirst == null && !stop.IsCancellationRequested
            && HomogeneousCandidates(items, opts, rules.Margin).Count == 1)
        {
            var patternClock = Stopwatch.StartNew();
            patternFirst = PatternLayout(items[0], opts, rules, out string patternKind, stop, cancel);
            ctx.Say(patternFirst == null ? FormattableString.Invariant($"pattern first: none ({patternClock.Elapsed.TotalSeconds:0.0} s)")
                : FormattableString.Invariant($"pattern first: {Physical(patternFirst.Sheets)} sheets ({string.Join(", ", patternFirst.Sheets.Select(s => $"{s.PlacedParts.Count}×{Math.Max(1, s.RepeatCount)}"))}, {patternKind}) in {patternClock.Elapsed.TotalSeconds:0.0} s; the solver's layouts are shown only when they are not worse"));
            if (patternFirst != null) Show(patternFirst.Sheets);
        }

        GroupResult? mixed = quickFirst;
        while (items.Count > 0 && !skipMixed && quickFirst == null)
        {
            bool split = (tryHomogeneous || tryRepeatedKit && !kitTried || tryStrips) && limit * (1 - MixedShare) >= VariantMinSeconds;
            // The stretch is for saving a nearly empty last sheet of a layout, which only one sheet size has (MaySaveSheet):
            // the solver gets it as its own limit, but without a layout the run still ends at the budget (plan S2). With
            // several sizes it would only delay a solver that answers when its own time limit ends.
            double hardLimit = Math.Max(0.5, Remaining() - directionReserve);
            double stretched = hardLimit + (opts.Length == 1 ? Math.Max(0, stretch - limit) : 0);
            double softLimit = Math.Max(0.5, !split ? Remaining() - directionReserve : kitTried ? (Remaining() - directionReserve) * MixedShare : limit * MixedShare - clock.Elapsed.TotalSeconds);
            // Jüri 02.11 (B): with no layout at all yet (no set first) the run may wait for its first one beyond hardLimit, up to what the job budget
            // leaves (automatic time only); a first layout then ends it under the normal limits.
            double firstWait = waitForFirstLayout && kitFirst == null && ctx.FirstLayoutCap is { } firstCap ? firstCap() : 0;
            var job = new SolverJob(Objective(opts), items.Sum(i => i.Part.Quantity), stretched, patience)
                { SoftLimit = softLimit, NoLayoutLimit = hardLimit, KnapsackOnly = kitFirst != null, FirstLayoutWait = firstWait > hardLimit + 1 ? firstWait : 0 };
            // After a set's layout the search over all copies is shown only when it is better.
            var (result, refused, hole) = await RunSolverAsync(items, opts, rules, job,
                kitFirst == null && patternFirst == null ? Report : (sheets, status) => Offer(status == null ? sheets : null, status), ctx, stop, cancel).ConfigureAwait(false);
            if (result != null) { mixed = result; break; }
            var bad = items[refused].Part;
            skipped.Add(new(bad, bad.Quantity, NestSkipReason.InvalidGeometry, $"Detaili {bad.Name} {(hole ? "ava " : "")}kontuur "
                + "puudutab iseennast või on muul viisil vigane, nesting-mootor ei saa seda kasutada."));
            items.RemoveAt(refused);
            tryHomogeneous = tryHomogeneous && HomogeneousCandidates(items, opts, rules.Margin).Count > 0;
            tryRepeatedKit = items.Count >= 2 && CommonCopies(items) >= 2;
        }
        // Jüri 03.11: the solver refused the part's outline (its simplified outline touches itself) – the pattern, checked with the real outline, stays.
        if (mixed == null && kitFirst == null && patternFirst != null)
        {
            var patternId = patternFirst.Sheets[0].PlacedParts[0].Part.Id;
            skipped.RemoveAll(k => k.Part.Id == patternId);
            mixed = patternFirst;
        }
        if (mixed == null && kitFirst == null) return new(new(), new(), skipped, false);
        // The set's repeated layout stays unless the search over all copies is strictly better (the rule of the later
        // variants); either way a stop or the deadline in that search ended the group early.
        var best = kitFirst != null && (mixed == null || !Better(ScoreOf(mixed.Sheets, rules.EffectiveGap), ScoreOf(kitFirst.Sheets, rules.EffectiveGap), tie))
            ? kitFirst with { Stopped = kitFirst.Stopped || mixed is { Stopped: true } }
            : mixed!;
        bool bestIsMain = mixed != null && ReferenceEquals(best, mixed); // the layout is the search over all copies itself
        // Jüri 03.11: the one-type pattern stays unless the solver's layout is strictly better (more parts, less sheet area, a shorter last sheet).
        if (patternFirst != null && !ReferenceEquals(best, patternFirst) && !Better(ScoreOf(best.Sheets, rules.EffectiveGap), ScoreOf(patternFirst.Sheets, rules.EffectiveGap), tie))
        {
            ctx.Say(FormattableString.Invariant($"pattern first: kept, the solver's layout is not better ({best.Sheets.Sum(x => x.ProducedPartCount)} parts on {Physical(best.Sheets)} sheets)"));
            best = patternFirst with { Stopped = best.Stopped };
            bestIsMain = false;
        }
        var first = mixed ?? best; // what the later variants are compared with

        // Jüri 02.11 (D): the solver found no layout at all before the time ended – even after waiting on for its first one (the user's 143 gears
        // ended with "Ajalimiit sai täis enne esimest paigutust"). Then the group gets a simple layout of bounding boxes in rows (RowFallback): valid by
        // construction (boxes at least the spacing apart, every real outline inside its box) and checked once more, and the result says it is a fallback
        // (Rescued = time limit). Also after the small job's deadline (≤ 50 copies, 48 s), never after the user's Stop.
        if (waitForFirstLayout && RowFallbackLayout && kitFirst == null && best.Sheets.Count == 0 && items.Count > 0
            && best.Issue?.Reason is NestEndReason.TimeLimit or NestEndReason.UserStop
            && !ctx.UserStop.IsCancellationRequested && !cancel.IsCancellationRequested)
        {
            var rows = RowFallback(items, opts, rules, cancel);
            var (rowRemoved, rowRemovedById) = RemoveInvalid(rows, rules, cancel);
            if (rows.Count > 0)
            {
                var rowSkipped = Unplaced(items.Select(i => i.Part), rows, rowRemovedById, NestSkipReason.NotPlaced, "lihtne ridadesse paigutus ei mahutanud").ToList();
                var fallbackIssue = new RunIssue(NestEndReason.TimeLimit, "Nesting-mootor ei leidnud aja jooksul ühtki paigutust; kasutati lihtsat "
                    + "ridadesse paigutust (detailide ümbritsevad ristkülikud), see võib kasutada rohkem materjali.");
                ctx.Say(FormattableString.Invariant($"row fallback: the solver found no layout ({best.Issue!.Reason}), bounding boxes in rows: {Physical(rows)} sheets, ")
                    + FormattableString.Invariant($"placed {rows.Sum(s => s.ProducedPartCount)}/{items.Sum(i => i.Part.Quantity)}, removed {rowRemoved.Count}"));
                rows = CornerSheets(rows, rules, rules.EffectiveGap, ctx, stop, cancel);
                Show(rows);
                bool whole = rowSkipped.Count == 0 && rowRemoved.Count == 0;
                return new GroupResult(rows, rowRemoved, skipped.Concat(rowSkipped).ToList(), false)
                    { Issue = whole ? null : fallbackIssue, Rescued = fallbackIssue };
            }
        }
        // Review 02.11: quick nesting – a partial layout of the mixed search at the cap gets the missing copies in rows too (as the one-type route),
        // so the quick layout is complete; marked as a fallback. Not after the user's Stop.
        if (ctx.Quick && quickFirst == null && best.Sheets.Count > 0 && best.Skipped.Count > 0 && waitForFirstLayout
            && !ctx.UserStop.IsCancellationRequested && !cancel.IsCancellationRequested)
        {
            best = CompleteWithRows(best, items, opts, rules, ctx, cancel);
            bestIsMain = false;
            if (!ReferenceEquals(shown, best.Sheets)) Show(best.Sheets);
        }
        // Kiri v2 (Jüri 08.11): kiire nesting – hõredad lehed kokku (ConsolidateAsync) alles jäänud otsinguajast; kiire tähtaeg (Stopp-märk) jääb kehtima.
        if (ctx.Quick && ConsolidateSparse && opts.Length == 1 && best.Sheets.Count > 0 && best.Skipped.Count == 0 && Physical(best.Sheets) >= 2
            && !stop.IsCancellationRequested && !cancel.IsCancellationRequested && ConsolidationWindow(best.Sheets, items, opts, rules) > 0)
        {
            if (Remaining() < QuickConsolidateMinSeconds)
                ctx.Say(FormattableString.Invariant($"consolidate: skipped, {Math.Max(0, Remaining()):0.#} s of the quick search left"));
            else
            {
                Offer(null, Idle("panen hõredaid lehti kokku"));
                var merged = await ConsolidateAsync(best.Sheets, items, opts, rules, Remaining(), QuickPatienceSeconds,
                    () => Offer(null, Idle("panen hõredaid lehti kokku")), ctx, stop, cancel).ConfigureAwait(false);
                if (merged != null) { best = best with { Sheets = merged }; bestIsMain = false; Show(best.Sheets); }
            }
        }

        // 2.7.27 save-sheet search (Jüri 07.10.2026: TB Works 20 parts × 5 sets on 3000×1500 gave 15 sheets, 14 exist). One
        // sheet size, every part placed, the least used sheet sparse and the parts' own area fits one sheet less: one more
        // solver run over ALL parts (a run capped at one sheet less gives no layout until everything fits), in the solver's
        // not-anytime mode with its sequential value correction alone (SaveSheetArguments), long parts across the sheet and
        // the other parts at right angles (AcrossVariant). Right after the main search, so it gets its time before the
        // variants; a variant that cannot beat its layout then costs nothing. It ends as soon as it has one sheet less and its
        // last sheet stops shrinking, gives up when its layout saves no sheet and stops improving, from 10 s into the run (TB
        // Works × 4: one layout after 3.7 s, nothing better in 49 s), and never waits longer than a capped share of the stretch
        // for its first layout. Only a strictly better layout replaces the current one.
        bool sheetSaved = false, saveTried = false;
        if (SaveSheetSearch && !ctx.Quick && opts.Length == 1 && best.Sheets.Count > 0 && best.Skipped.Count == 0 && best.Issue == null
            && !stop.IsCancellationRequested && SaveSheetWorthTrying(best.Sheets, items, opts, rules))
        {
            double rest = totalDeadline - clock.Elapsed.TotalSeconds, saveBudget = SaveSheetBudget(rest);
            int n = Physical(best.Sheets);
            if (saveBudget <= 0)
                ctx.Say(FormattableString.Invariant($"save sheet: {n} sheets, last sheet sparse, own area fits {n - 1}: skipped, {Math.Max(0, rest):0.#} s left"));
            else
            {
                saveTried = true;
                var runItems = AcrossVariant(items, opts[0], rules, out int turned);
                string Searching() => Idle("otsin ühe lehe võrra väiksemat paigutust");
                Offer(null, Searching());
                // Without a layout by its budget the run ends there and is not waited for (no layout is coming soon); with one it
                // may go on a little longer (its last sheet shrinking, or until it gives up).
                var job = new SolverJob(Objective(opts), runItems.Sum(i => i.Part.Quantity), Math.Min(rest, 1.5 * saveBudget), 0)
                {
                    Kind = "save-sheet", TargetArea = (n - 1) * opts[0].Width * opts[0].Height, NoLayoutLimit = saveBudget,
                    GiveUpSeconds = SaveSheetGiveUpSeconds, GiveUpAfter = SaveSheetMinSeconds, Arguments = SaveSheetArguments, StatusBeforeLayout = true
                };
                ctx.Say(FormattableString.Invariant($"save sheet: {n} sheets, last sheet sparse, own area fits {n - 1}: all parts again, {turned} part types across the sheet, ")
                    + FormattableString.Invariant($"budget {saveBudget:0.#}s of {Math.Max(0, rest):0.#}s left"));
                var current = best;
                var (saved, _, _) = await RunSolverAsync(runItems, opts, rules, job,
                    (sheets, status) =>
                    {
                        if (status != null) Offer(null, Searching());
                        else if (Better(ScoreOf(sheets, rules.EffectiveGap), ScoreOf(current.Sheets, rules.EffectiveGap), tie)) Offer(sheets, null);
                    }, ctx, stop, cancel).ConfigureAwait(false);
                if (saved is { Skipped.Count: 0, Removed.Count: 0, Sheets.Count: > 0 }
                    && Better(ScoreOf(saved.Sheets, rules.EffectiveGap), ScoreOf(best.Sheets, rules.EffectiveGap), tie))
                {
                    ctx.Say($"save sheet: {n} -> {Physical(saved.Sheets)} sheets accepted");
                    sheetSaved = Physical(saved.Sheets) < n;
                    best = best with { Sheets = saved.Sheets };
                    bestIsMain = false;
                    if (!ReferenceEquals(shown, best.Sheets)) Show(best.Sheets);
                }
                else ctx.Say($"save sheet: no better layout ({(saved == null || saved.Sheets.Count == 0 ? "none" : Physical(saved.Sheets) + " sheets")})");
            }
        }

        // Nest one kit and repeat its whole mixed layout when every requested quantity shares a divisor. This keeps
        // every part count exact and can replace five different sheets with one program cut five times. Compare the
        // resulting physical sheet area before accepting it; a prettier repetition must not consume extra stock.
        // Also tried when the search over all copies ran into the memory limit: one set is a far smaller job.
        // (2.7.27) Not tried when one set's least sheet area, repeated, already exceeds the current layout's: it could not
        // be chosen (TB Works × 5 after the save-sheet search: 3 sheets × 5 = 15 > 14).
        if (tryRepeatedKit && !kitTried && (best.Sheets.Count > 0 || best.Issue?.Reason == NestEndReason.MemoryLimit)
            && !stop.IsCancellationRequested && Remaining() - directionReserve >= VariantMinSeconds && !KitCannotWin(items, opts, rules, best, ctx))
        {
            // Ülevaade 27.10: suuna reserv (viimase lehe ümberpakkimine valitud suunas) jääb puutumata ka kordulehtede variandil.
            double kitLeft = Remaining() - directionReserve;
            double kitTime = tryHomogeneous && best.Sheets.Count > 0 ? Math.Max(0.5, kitLeft * 0.5) : kitLeft;
            var (kit, _) = await RepeatedKitAsync(items, opts, rules, patience, kitTime, Offer, ctx, stop, cancel).ConfigureAwait(false);
            if (kit != null && !Better(ScoreOf(best.Sheets, rules.EffectiveGap), ScoreOf(kit.Sheets, rules.EffectiveGap), tie))
            {
                best = kit;
                bestIsMain = false;
            }
        }

        // Homogeneous variant in the remaining time; it replaces the mixed layout unless that is strictly better. (2.7.27) Its
        // bounds are checked against the save-sheet layout when that one has less sheet area than the main search's.
        if (tryHomogeneous && first.Sheets.Count > 0 && !stop.IsCancellationRequested && Remaining() - directionReserve >= VariantMinSeconds)
        {
            var against = sheetSaved && best.Skipped.Count == 0 && SheetArea(best.Sheets) < SheetArea(first.Sheets) - 1e-6 ? best : first;
            var homogeneous = await HomogeneousAsync(items, opts, rules, patience, () => Remaining() - directionReserve, against, Offer, ctx, stop, cancel).ConfigureAwait(false);
            if (homogeneous != null && !Better(ScoreOf(best.Sheets, rules.EffectiveGap), ScoreOf(homogeneous.Sheets, rules.EffectiveGap), tie))
            {
                best = homogeneous;
                bestIsMain = false;
            }
        }

        // Jüri 27.10: pikad ribad esimesena – ribad ühe vööna lehe alguse servas, ülejäänud detailid vöö kõrvale ja järgmistele lehtedele.
        // Variant nagu kordulehed: valitakse, kui senine paigutus pole rangelt parem (viik läheb vööle).
        ISet<NestSheet>? bandSheets = null;
        if (tryStrips && first.Sheets.Count > 0 && !stop.IsCancellationRequested && Remaining() - directionReserve >= VariantMinSeconds)
        {
            var (strip, band) = await StripFirstAsync(items, opts, rules, patience, () => Remaining() - directionReserve, ctx, stop, cancel).ConfigureAwait(false);
            if (strip != null && !Better(ScoreOf(best.Sheets, rules.EffectiveGap), ScoreOf(strip.Sheets, rules.EffectiveGap), tie))
            {
                ctx.Say($"strips first: accepted ({band.Count} band sheets, {Physical(strip.Sheets)} physical sheets)");
                best = strip;
                bestIsMain = false;
                bandSheets = band;
                if (!ReferenceEquals(shown, best.Sheets)) Show(best.Sheets);
            }
            else ctx.Say(strip == null ? "strips first: no layout" : $"strips first: kept the other layout ({Physical(strip.Sheets)} physical sheets)");
        }

        // Jüri's sparse-sheet pass (2.7.25/2.7.26): adaptive groups of sparse physical sheets, including copies of repeated
        // layouts, repacked together. 2.7.27: from what is left of the group's budget (the stretch is the save-sheet search's)
        // and only when at least SparseFallbackMinSeconds are left. Review 1 (2.7.26 logs of TB Works × 2–10, Nesting.
        // Responsiveness "L×400", tests/Nesting.Quality "L-paneelid ja ribad 20 tüüpi × 7"):
        //  - the save-sheet search saved a sheet, or automatic time and no sheet to save by its rule (the least used sheet is not
        //    sparse, or the parts' own area does not fit one sheet less): only its compact runs (the sheets of a group packed
        //    again, as short as possible), on groups smaller than the whole layout, for at most SparseCompactSeconds. They gave
        //    2.7.26 a last sheet 0.9–1.1 m shorter on such jobs (TB Works × 8/9/10; 1.5–2 s each); its sheet-saving runs gave no
        //    layout there (0 of 35), and a compact run over every sheet repeats the main search. (The first 2.7.27 skipped the
        //    pass after an early end and after a saved sheet, and lost those last sheets.)
        //  - after the main search's automatic early end, when the save-sheet search ran and found no sheet to save: skipped
        //    ("L×400": 10.5 s, 31–33 s with the pass in 2.7.26; TB Works × 2/3/4: the pass gave nothing there);
        //  - otherwise (explicit time, or the main search ended at its limit) the whole pass.
        double tailBudget = Math.Max(0, Remaining());
        // Ülevaade 27.10: vastuvõetud ribade vöö lehti ei pakita uuesti (hõredate lehtede pass hajutaks ribad laiali).
        if (bandSheets == null && !ctx.Quick && opts.Length == 1 && best.Skipped.Count == 0 && Physical(best.Sheets) >= 2
            && SheetArea(best.Sheets) > SheetAreaLowerBound(items, opts, rules.Margin) + 0.01
            && !stop.IsCancellationRequested && tailBudget >= SparseFallbackMinSeconds)
        {
            bool compactOnly = sheetSaved || patience > 0 && !SaveSheetWorthTrying(best.Sheets, items, opts, rules);
            double leastUsed = best.Sheets.Min(s => SheetRemnant.Of(s, rules.EffectiveGap).UsedLength) / Math.Max(opts[0].Width, opts[0].Height);
            string why = sheetSaved ? "a sheet saved" : FormattableString.Invariant($"no sheet to save (least used sheet {100 * leastUsed:0} % of its length)");
            if (!compactOnly && mixed is { IdleEnd: true } && saveTried)
                ctx.Say(FormattableString.Invariant($"sparse sheets: skipped, the main search had stopped improving and the save-sheet search found no sheet to save ({tailBudget:0.#} s of the budget left)"));
            else if (compactOnly && SparseWindowSizes(best.Sheets, items, opts, rules, true).Length == 0)
                ctx.Say($"sparse sheets: skipped, {why} and no group smaller than all {Physical(best.Sheets)} sheets");
            else
            {
                if (compactOnly)
                {
                    tailBudget = Math.Min(tailBudget, SparseCompactSeconds);
                    ctx.Say(FormattableString.Invariant($"sparse sheets: {why}: only the last sheet is shortened, {tailBudget:0.#} s"));
                }
                string doing = compactOnly ? "lühendan viimast lehte" : "pakin hõredaid lehti uuesti";
                Offer(null, Idle(doing));
                var improved = await ImproveSparseSheetsAsync(best.Sheets, items, opts, rules, tailBudget, compactOnly,
                    () => Offer(null, Idle(doing)), ctx, stop, cancel).ConfigureAwait(false);
                if (improved != null) { best = best with { Sheets = improved }; bestIsMain = false; Show(best.Sheets); }
            }
        }
        // Kiri v2 (Jüri 08.11): Täpsem nesting – lõpus hõredad lehed kokku (ConsolidateAsync), kui kõige hõredamate lehtede detailid mahuvad pinna järgi ühele
        // lehele vähem: grupi eelarvest, ja kuna see on viimase lehe säästmine, ka venitusest (nagu lehe säästmise otsing), kuni ConsolidateSeconds. Hõredate
        // lehtede pass algab viiest lehest ja vajab 15 s; see siin algab kahest lehest (väike ülesanne) ja ainult siis, kui leht võib säästa.
        if (!ctx.Quick && ConsolidateSparse && bandSheets == null && opts.Length == 1 && best.Sheets.Count > 0 && best.Skipped.Count == 0 && Physical(best.Sheets) >= 2
            && !stop.IsCancellationRequested && ConsolidationWindow(best.Sheets, items, opts, rules) > 0)
        {
            double consolidate = Math.Min(ConsolidateSeconds, Math.Max(Remaining(), totalDeadline - clock.Elapsed.TotalSeconds));
            // As the sparse-sheet pass: after the main search's automatic early end and a save-sheet search over all parts that saved nothing, a sheet less
            // is not expected from a part of them either (2.7.27 review 1: "L×400" took 31–33 s instead of 10.5 s with such passes).
            if (mixed is { IdleEnd: true } && saveTried && !sheetSaved)
                ctx.Say("consolidate: skipped, the main search had stopped improving and the save-sheet search found no sheet to save");
            else if (consolidate < VariantMinSeconds)
                ctx.Say(FormattableString.Invariant($"consolidate: skipped, {Math.Max(0, consolidate):0.#} s left"));
            else
            {
                Offer(null, Idle("panen hõredaid lehti kokku"));
                var merged = await ConsolidateAsync(best.Sheets, items, opts, rules, consolidate, patience,
                    () => Offer(null, Idle("panen hõredaid lehti kokku")), ctx, stop, cancel).ConfigureAwait(false);
                if (merged != null) { best = best with { Sheets = merged }; bestIsMain = false; Show(best.Sheets); }
            }
        }

        // Several sheet sizes: the solver minimises sheet cost, not the last sheet, so that sheet is packed again on its own.
        if (opts.Length > 1 && !ctx.Quick && best.Sheets.Count > 0 && !stop.IsCancellationRequested && Remaining() >= 1)
        {
            var compact = await CompactTailAsync(best.Sheets, items, opts, rules, Remaining(), ctx, stop, cancel, bandSheets).ConfigureAwait(false);
            if (compact != null) best = best with { Sheets = compact };
        }
        // Kiri p 3.1 / Jüri 28.10: iga lehe detailid lükatakse ladumise suunas ja alguse nurka (CornerSheets). Siin, mootori lehtedel ja grupi
        // reeglitega (TwinLine väljas): TwinLine'i plokid on veel ühe detailina ja liiguvad tervikuna – kiire laiusega vahed ploki sees jäävad
        // täpselt samaks (ülevaatus 28.10: pärast plokkide lahtivõtmist liikus iga liige eraldi ja ühislõige kadus).
        if (best.Sheets.Count > 0 && !cancel.IsCancellationRequested)
        {
            var cornered = CornerSheets(best.Sheets, rules, rules.EffectiveGap, ctx, stop, cancel);
            if (!ReferenceEquals(cornered, best.Sheets)) best = best with { Sheets = cornered };
        }
        if (!ReferenceEquals(best.Sheets, shown) && best.Sheets.Count > 0) Show(best.Sheets);
        // The reason is the one of the run whose layout is returned, or the more serious one of the set nested before it
        // (e.g. the set ran into the memory limit, then the search over all copies ran out of time); a complete layout
        // has none.
        bool complete = best.Skipped.Count == 0;
        var issue = kitIssue != null && (best.Issue == null || kitIssue.Severity > best.Issue.Severity) ? kitIssue : best.Issue;
        // The search over all copies failed (memory limit, engine exit, unreadable result) and the complete layout is a fallback
        // that replaced it (the repeated set or the homogeneous variant): valid, but possibly with more sheets than a full search
        // would give, so the outcome says so. (A search that
        // only ran out of time is the automatic budget at work, not a failure.)
        var rescued = complete && !bestIsMain && mixed?.Issue is { Reason: NestEndReason.MemoryLimit or NestEndReason.EngineExit or NestEndReason.CertificateUnreadable } mainFailure
            ? mainFailure : null;
        if (rescued != null)
            ctx.Say($"rescued: the search over all copies ended with {rescued.Reason}, the layout comes from a fallback (one set repeated or one part type per sheet; it may use more sheets than a full search would)");
        // A stop during the homogeneous variant or the last-sheet packing also ended the search early. Review 02.11 (M2): quick nesting – a complete
        // layout counts as stopped only when the user pressed Stop (its own 10 s deadline is not a stop), and the rows flag of CompleteWithRows stays.
        bool stopped = best.Stopped || stop.IsCancellationRequested;
        if (ctx.Quick && complete) stopped = stopped && ctx.UserStop.IsCancellationRequested;
        return best with
        {
            Skipped = skipped.Concat(best.Skipped).ToList(), Stopped = stopped,
            Issue = complete ? null : issue, Rescued = rescued ?? best.Rescued
        };
    }

    /// <summary>Jüri 10.11 (jäägiladu): one sheet of <paramref name="sheet"/> filled by the solver's knapsack (most part area), pushed into the start
    /// corner; the copies that do not fit stay unplaced (not listed as skipped – the caller nests them on the full sheets).</summary>
    private async Task<GroupResult> SingleSheetAsync(List<ItemType> items, (double Width, double Height, string Name) sheet, NestRules rules, double limit,
        Action<List<NestSheet>, string?> report, List<NestSkippedPart> skipped, RunContext ctx, CancellationToken stop, CancellationToken cancel)
    {
        if (items.Count == 0) return new(new(), new(), skipped, false);
        var opts = new[] { sheet };
        int copies = items.Sum(i => i.Part.Quantity);
        var job = new SolverJob(KnapsackObjective, 1, limit, 0, copies) { Kind = "knapsack-remnant" };
        ctx.Say(FormattableString.Invariant($"single sheet {sheet.Width:0.###}x{sheet.Height:0.###}: knapsack over {items.Count} types, {copies} copies, limit {limit:0.#}s"));
        var (result, _, _) = await RunSolverAsync(items, opts, rules, job, report, ctx, stop, cancel).ConfigureAwait(false);
        if (result is not { Sheets.Count: > 0 }) return new(new(), new(), skipped, stop.IsCancellationRequested);
        var one = result.Sheets.Where(s => s.PlacedParts.Count > 0).OrderByDescending(s => s.UsedArea).Take(1).ToList();
        if (one.Count == 0) return new(new(), new(), skipped, stop.IsCancellationRequested);
        one[0].RepeatCount = 1;
        if (!cancel.IsCancellationRequested) one = CornerSheets(one, rules, rules.EffectiveGap, ctx, stop, cancel);
        report(one, null);
        return result with { Sheets = one, Skipped = skipped, Issue = null, Stopped = result.Stopped || stop.IsCancellationRequested };
    }

    /// <summary>Part types that could fill a sheet on their own: at least two copies and together at least half a sheet by area.</summary>
    private static List<ItemType> HomogeneousCandidates(List<ItemType> items, (double Width, double Height, string Name)[] opts, double margin)
    {
        double usable = opts.Max(o => (o.Width - 2 * margin) * (o.Height - 2 * margin));
        return items.Select(i => (Item: i, Area: i.Part.Quantity * OwnAreaLowerBound(i.BoundRings)))
            .Where(t => t.Item.Part.Quantity >= 2 && t.Area >= 0.5 * usable)
            .OrderByDescending(t => t.Area).Select(t => t.Item).ToList();
    }

    private static int CommonCopies(IReadOnlyList<ItemType> items)
    {
        int gcd = 0;
        foreach (var item in items)
        {
            int b = item.Part.Quantity;
            while (b != 0) (gcd, b) = (b, gcd % b);
            if (gcd == 1) return 1;
        }
        return gcd;
    }

    /// <summary>One set nested and its layout repeated. No layout (null) when the set could not be nested completely; then
    /// <c>Issue</c> says why, when the run itself failed (memory limit, time limit, engine exit).</summary>
    private async Task<(GroupResult? Kit, RunIssue? Issue)> RepeatedKitAsync(List<ItemType> items,
        (double Width, double Height, string Name)[] opts, NestRules rules, double patience, double limit,
        Action<List<NestSheet>?, string?> offer, RunContext ctx, CancellationToken stop, CancellationToken cancel)
    {
        int copies = CommonCopies(items);
        if (copies < 2) return (null, null);
        var kit = items.Select(i => i with { Part = WithQuantity(i.Part, i.Part.Quantity / copies) }).ToList();
        int required = items.Sum(i => i.Part.Quantity);
        List<NestSheet> Expand(List<NestSheet> sheets)
        {
            var expanded = sheets.Select(CloneSheet).ToList();
            foreach (var sheet in expanded)
                sheet.RepeatCount *= copies;
            return Arrange(expanded, rules.EffectiveGap);
        }
        var job = new SolverJob(Objective(opts), kit.Sum(i => i.Part.Quantity), limit, patience) { Kind = "kit" };
        var (result, _, _) = await RunSolverAsync(kit, opts, rules, job,
            (sheets, status) => offer(status == null ? Expand(sheets) : null, status), ctx, stop, cancel).ConfigureAwait(false);
        if (result == null) return (null, null);
        var repeated = Expand(result.Sheets);
        if (repeated.Sum(s => s.ProducedPartCount) != required) return (null, result.Issue);
        return (result with { Sheets = repeated, Homogeneous = true }, null);
    }

    /// <summary>Homogeneous variant: for every part type that can fill a sheet alone, the most copies one sheet holds (knapsack
    /// with that type only), cut floor(quantity / copies) times as one repeated sheet; only the rest is nested mixed. Null
    /// when no type fills a sheet, or when the variant cannot win against the complete mixed layout
    /// (<see cref="VariantMayWin"/>).</summary>
    private async Task<GroupResult?> HomogeneousAsync(List<ItemType> items, (double Width, double Height, string Name)[] opts,
        NestRules rules, double patience, Func<double> remaining, GroupResult mixed, Action<List<NestSheet>?, string?> offer,
        RunContext ctx, CancellationToken stop, CancellationToken cancel, bool quick = false)
    {
        double gap = rules.EffectiveGap, margin = rules.Margin;
        int instances = items.Sum(i => i.Part.Quantity);
        var mixedScore = ScoreOf(mixed.Sheets, gap);
        bool mixedComplete = mixedScore.Placed == instances;
        double tie = TailTieShare * opts.Max(o => o.Width * o.Height);
        // Before the knapsack runs: any layout needs at least the parts' sheet area and, at the mixed layout's sheet count,
        // the last-sheet bound; the variant has at least one repeated sheet plus, with several part types, a second layout
        // (another repeated sheet or the rest).
        if (mixedComplete && !VariantMayWin(mixedScore, SheetAreaLowerBound(items, opts, margin),
                TailLowerBound(items, mixed.Sheets.Sum(s => Math.Max(1, s.RepeatCount)), opts, rules), items.Count >= 2 ? 2 : 1, tie))
            return null;

        var patterns = new List<(ItemType Item, NestSheet Sheet, int PerSheet, int Repeat)>();
        // Kiri v2 (Jüri 08.11): kiire nesting mitme tüübiga – osa otsingu eelarvest jääb segaotsingule (teised tüübid + mustrite ülejäägid), knapsack-otsingud
        // kasutavad ainult ülejäänut (kolm lehe täitvat tüüpi võtsid knapsackidega muidu peaaegu kogu eelarve).
        double restReserve = quick && items.Count > 1 ? QuickRestShare * Math.Max(0, remaining()) : 0;
        double ForPatterns() => remaining() - restReserve;
        foreach (var item in HomogeneousCandidates(items, opts, margin))
        {
            double own = OwnAreaLowerBound(item.BoundRings);
            (NestSheet Sheet, int Count, double Efficiency)? chosen = null;
            foreach (var o in opts)
            {
                if (stop.IsCancellationRequested) break;
                int target = (int)Math.Min(item.Part.Quantity, Math.Floor((o.Width - 2 * margin) * (o.Height - 2 * margin) / own + 1e-9));
                if (target < 1) continue;
                // Jüri 02.11: kiire nesting – kõigepealt muster ilma mootorita (ruudustik või 0°/180° paarid, millisekundid); knapsack ainult
                // lühidalt ja ainult siis, kui muster ei jõudnud pinna piirini.
                // Review 02.11 (M1): Stop, the quick deadline and the pattern's own time limit end the pattern search at once (it keeps the best so far);
                // with little time left there is no pattern search at all.
                NestSheet? found = null;
                string kind = string.Empty;
                if (quick && remaining() >= QuickPatternMinSeconds)
                {
                    using var patternStop = CancellationTokenSource.CreateLinkedTokenSource(stop, cancel);
                    patternStop.CancelAfter(TimeSpan.FromSeconds(Math.Max(0.2, Math.Min(QuickPatternSeconds, 0.4 * remaining()))));
                    var patternClock = Stopwatch.StartNew();
                    found = PatternSheet(item, o, rules, item.Part.Quantity, QuickTolerance(gap), patternStop.Token, out kind);
                    cancel.ThrowIfCancellationRequested();
                    if (patternStop.IsCancellationRequested)
                        ctx.Say(FormattableString.Invariant($"quick: pattern search ended after {patternClock.Elapsed.TotalSeconds:0.0} s ({(stop.IsCancellationRequested ? "stop" : "its time")}), the best so far kept"));
                }
                if (found is { } pattern)
                {
                    double patternEfficiency = pattern.PlacedParts.Count * own / (o.Width * o.Height);
                    ctx.Say(FormattableString.Invariant($"quick: pattern {o.Width:0.###}x{o.Height:0.###}: {pattern.PlacedParts.Count} copies per sheet ({kind})"));
                    if (chosen == null || patternEfficiency > chosen.Value.Efficiency) chosen = (pattern, pattern.PlacedParts.Count, patternEfficiency);
                    if (pattern.PlacedParts.Count >= target) continue;
                }
                if (ForPatterns() < 1.5) continue;
                double seconds = quick ? Math.Min(QuickKnapsackSeconds, 0.4 * ForPatterns()) : Math.Min(KnapsackSeconds, 0.3 * remaining());
                // (Review 02.11: the solver's periodic packing – its own repeated patterns – is switched on by itself only for runs of one sheet with
                // its default settings; quick nesting asks for it explicitly. The option is in the exe's option list.)
                var job = new SolverJob(KnapsackObjective, 1, seconds, 0, target) { Kind = "knapsack", Arguments = quick ? QuickKnapsackArguments : null };
                var (result, _, _) = await RunSolverAsync(new() { item }, new[] { o }, rules, job, null, ctx, stop, cancel).ConfigureAwait(false);
                if (result is not { Sheets: [var sheet] }) continue;
                double efficiency = sheet.PlacedParts.Count * own / (o.Width * o.Height);
                if (quick) ctx.Say(FormattableString.Invariant($"quick: knapsack {o.Width:0.###}x{o.Height:0.###}: {sheet.PlacedParts.Count} copies per sheet in {seconds:0.#} s at most"));
                if (chosen == null || efficiency > chosen.Value.Efficiency) chosen = (sheet, sheet.PlacedParts.Count, efficiency);
            }
            if (chosen is { } c && item.Part.Quantity / c.Count >= 1)
                patterns.Add((item, c.Sheet, c.Count, item.Part.Quantity / c.Count));
        }
        // (Quick nesting: the deadline keeps the patterns found – only the user's Stop gives them up; what is not placed then goes into rows.)
        if (patterns.Count == 0 || (quick ? ctx.UserStop.IsCancellationRequested : stop.IsCancellationRequested)) return null;

        foreach (var p in patterns) p.Sheet.RepeatCount = p.Repeat;
        var repeated = patterns.Select(p => p.Sheet).ToList();
        var rest = items
            .Select(i => (Item: i, Left: i.Part.Quantity - patterns.Where(p => ReferenceEquals(p.Item, i)).Sum(p => p.PerSheet * p.Repeat)))
            .Where(t => t.Left > 0).Select(t => t.Item with { Part = WithQuantity(t.Item.Part, t.Left) }).ToList();
        // Jüri 02.11: kiire nesting – ühe tüübi ülejäänud eksemplarid (nt 143 = 84 + 59) mahuvad sama mustri osaliselt täidetud lehele: mustri
        // esimesed eksemplarid alguse nurgast ladumise suunas (kehtiva lehe osa on kehtiv).
        // Kiri v2 (Jüri 08.11): ainult siis, kui grupis pole muud kui selle ühe tüübi ülejääk. Muidu (teised tüübid või mitme mustri ülejäägid) pakitakse
        // kõigi tüüpide ülejäägid koos teiste detailidega ühes mootori otsingus – iga ülejääk oma osalisel lehel andis mitu peaaegu tühja lehte (paigutused
        // 6, 7, 8 vaid 88, 18 ja 2 detailiga), kuigi need mahtusid kokku ja osa ka segalehe jäägile. Mustri osaline leht jääb varuks: mida otsing ei paigutanud.
        var leftovers = quick ? patterns.Where(p => rest.Any(r => r.Part.Id == p.Item.Part.Id)).ToList() : new();
        bool together = QuickMixedRemainders && rest.Count > 1;
        if (quick && leftovers.Count > 0 && together)
            ctx.Say($"quick: the copies left of {leftovers.Count} one-type pattern(s) ({string.Join(", ", leftovers.Select(p => $"{p.Item.Part.Name} {rest.First(r => r.Part.Id == p.Item.Part.Id).Part.Quantity}"))}) "
                + $"are nested together with {rest.Count - leftovers.Count} other part type(s)");
        if (quick && !together)
            foreach (var pattern in leftovers)
            {
                var left = rest.First(r => r.Part.Id == pattern.Item.Part.Id);
                if (left.Part.Quantity > pattern.PerSheet) continue;
                ctx.Say(FormattableString.Invariant($"quick: the {left.Part.Quantity} copies left on one more sheet of the same pattern"));
                repeated.Add(PartialPattern(pattern.Sheet, left.Part.Quantity));
                rest.Remove(left);
            }

        // Bounds before the remaining parts are solved: can this variant still win against the mixed layout? Its least used
        // sheet is a repeated one or the rest's last sheet; the rest's bound uses the rest's least sheet count, which is the
        // count that matters when the variant ties on sheet area (with several sheet sizes nothing is known before solving).
        if (mixedComplete)
        {
            double restArea = rest.Count == 0 ? 0 : SheetAreaLowerBound(rest, opts, margin);
            double tailBound = repeated.Min(s => SheetRemnant.Of(s, gap).UsedArea);
            if (rest.Count > 0 && opts.Length == 1)
                tailBound = Math.Min(tailBound, TailLowerBound(rest, (int)Math.Round(restArea / (opts[0].Width * opts[0].Height)), opts, rules));
            else if (rest.Count > 0) tailBound = 0;
            if (!VariantMayWin(mixedScore, SheetArea(repeated) + restArea, tailBound, repeated.Count + (rest.Count > 0 ? 1 : 0), tie))
                return null;
        }
        if (rest.Count == 0)
        {
            var only = Arrange(repeated, gap);
            offer(only, null);
            return new(only, new(), new(), false) { Homogeneous = true };
        }
        // Copies for the reports: a reported layout is the receiver's, later reports must not rename its sheets.
        var job2 = new SolverJob(Objective(opts), rest.Sum(i => i.Part.Quantity), Math.Max(0.5, remaining()), patience) { Kind = "rest" };
        var (mixedRest, _, _) = await RunSolverAsync(rest, opts, rules, job2,
            (sheets, status) => offer(status == null ? Arrange(repeated.Select(CloneSheet).Concat(sheets).ToList(), gap) : null, status),
            ctx, stop, cancel).ConfigureAwait(false);
        if (mixedRest == null) return null;
        // Kiri v2: what the search did not place of a pattern's leftover (time ran out, no layout) goes on one more sheet of that pattern, as before –
        // never into rows; the other types' missing copies go into rows afterwards (CompleteWithRows).
        var skippedRest = mixedRest.Skipped;
        if (quick && together && skippedRest.Count > 0 && !ctx.UserStop.IsCancellationRequested && !cancel.IsCancellationRequested)
            foreach (var pattern in leftovers)
            {
                string id = pattern.Item.Part.Id;
                int left = rest.First(r => r.Part.Id == id).Part.Quantity;
                int placed = mixedRest.Sheets.Sum(s => s.PlacedParts.Count(pp => pp.Part.Id == id) * Math.Max(1, s.RepeatCount));
                int missing = left - placed - mixedRest.Removed.Count(v => v.Part.Part.Id == id);
                if (missing <= 0 || missing > pattern.PerSheet || !skippedRest.Any(k => k.Part.Id == id)) continue;
                ctx.Say(FormattableString.Invariant($"quick: {missing} of the {left} copies left of {pattern.Item.Part.Name} not placed by the search: on one more sheet of the same pattern"));
                repeated.Add(PartialPattern(pattern.Sheet, missing));
                skippedRest = skippedRest.Where(k => k.Part.Id != id).ToList();
            }
        return new(Arrange(repeated.Concat(mixedRest.Sheets).ToList(), gap), mixedRest.Removed, skippedRest, mixedRest.Stopped)
            { Homogeneous = true, Issue = skippedRest.Count == 0 && mixedRest.Skipped.Count > 0 ? null : mixedRest.Issue };
    }

    /// <summary>The first <paramref name="count"/> copies of a one-type sheet, from the start corner in the laying direction, on one more sheet (a part of
    /// a valid sheet is valid); the copy of a pattern sheet stays a pattern sheet (moved to the corner as a block).</summary>
    private static NestSheet PartialPattern(NestSheet sheet, int count)
    {
        bool columns = NestLayingScope.RemnantAlongX(sheet.Width, sheet.Height, NestLayingScope.Direction);
        var partial = CloneSheet(sheet);
        if (IsPatternSheet(sheet)) MarkPattern(partial);
        partial.RepeatCount = 1;
        partial.PlacedParts = (columns ? partial.PlacedParts.OrderBy(pp => pp.X).ThenBy(pp => pp.Y) : partial.PlacedParts.OrderBy(pp => pp.Y).ThenBy(pp => pp.X))
            .Take(count).ToList();
        return partial;
    }

    /// <summary>Physical sheets of a layout (repeated layouts counted as often as they are cut).</summary>
    private static int Physical(IReadOnlyList<NestSheet> sheets) => sheets.Sum(s => Math.Max(1, s.RepeatCount));

    /// <summary>2.7.27: whether the save-sheet search is worth trying on a complete layout: one sheet size, at least two sheets,
    /// the least used one takes at most <see cref="SaveSheetSparseTail"/> of its sheet along the long side, and the parts' own
    /// area fits one sheet less (<see cref="SheetAreaLowerBound"/>).</summary>
    internal static bool SaveSheetWorthTrying(IReadOnlyList<NestSheet> sheets, IReadOnlyList<ItemType> items,
        (double Width, double Height, string Name)[] opts, NestRules rules)
    {
        if (opts.Length != 1 || items.Count == 0 || sheets.Count == 0) return false;
        var o = opts[0];
        int n = Physical(sheets);
        if (n < 2) return false;
        if (sheets.Min(s => SheetRemnant.Of(s, rules.EffectiveGap).UsedLength) > SaveSheetSparseTail * Math.Max(o.Width, o.Height)) return false;
        return SheetAreaLowerBound(items, opts, rules.Margin) <= (n - 1) * o.Width * o.Height + 1e-6;
    }

    /// <summary>2.7.27: the save-sheet search's time with <paramref name="rest"/> seconds of the group's stretch left: a share
    /// (<see cref="SaveSheetShare"/>) of it, at least <see cref="SaveSheetMinSeconds"/>; 0 (not started) when less than that is left.
    /// A run that gives no layout in that time is not worth more: a fruitless run must not use up the stretch (TB Works × 4 sets:
    /// 77.8 s instead of 37.7 s when it did).</summary>
    internal static double SaveSheetBudget(double rest)
        => rest < SaveSheetMinSeconds ? 0 : Math.Min(rest, Math.Max(SaveSheetMinSeconds, SaveSheetShare * rest));

    /// <summary>2.7.27: the parts of a fewer-sheet search, turned relative to the SHEET. A long part (its long side fits across
    /// the usable sheet and is at least <see cref="AcrossShare"/> of it) keeps only the allowed angles at which it stands across
    /// the sheet (long side along the sheet's short side: upright on a landscape sheet); every other part keeps only its right
    /// angles (0/90/180/270) when it has any (with a 45° step the fine pass otherwise found 15 sheets in 41 s instead of 14 in
    /// 5–10 s). Only allowed angles are removed – grain direction, the material's and the part's own angles stay respected – and a
    /// part whose angles would all go keeps them. Replaces Jüri's VerticalVariant (2.7.25), which turned every part to 90/270°
    /// relative to its drawing: on the TB Works job 16 sheets instead of 15. <paramref name="turned"/>: part types turned across.</summary>
    internal static List<ItemType> AcrossVariant(IReadOnlyList<ItemType> items, (double Width, double Height, string Name) sheet,
        NestRules rules, out int turned)
    {
        bool alongX = sheet.Width >= sheet.Height;
        double across = Math.Min(sheet.Width, sheet.Height) - 2 * rules.Margin;
        var result = new List<ItemType>(items.Count);
        turned = 0;
        foreach (var i in items)
        {
            bool holes = PartPlacement.HolesOpen(i.Part, rules.UseHoles);
            var s0 = PartPlacement.Shape(i.Part, 0, false, false, rules.TrueShape, holes);
            double longSide = Math.Max(s0.Width, s0.Height);
            var ortho = i.Angles.Where(a => ((a % 90) + 90) % 90 == 0).ToList();
            var other = ortho.Count > 0 && ortho.Count < i.Angles.Count ? i with { Angles = ortho } : i;
            if (longSide > across + 1e-9 || longSide < AcrossShare * across) { result.Add(other); continue; }
            var keep = other.Angles.Where(a =>
            {
                var s = PartPlacement.Shape(i.Part, a, false, false, rules.TrueShape, holes);
                return alongX ? s.Height >= 1.2 * s.Width : s.Width >= 1.2 * s.Height;
            }).ToList();
            if (keep.Count == 0 || keep.Count == other.Angles.Count) { result.Add(other); continue; }
            result.Add(i with { Angles = keep });
            turned++;
        }
        return result;
    }

    /// <summary>2.7.27: one set repeated cannot be chosen when its least sheet area (the set's own area bound, as often as the
    /// set is cut) exceeds the current complete layout's sheet area (<see cref="Better"/> puts less sheet area first).</summary>
    private static bool KitCannotWin(List<ItemType> items, (double Width, double Height, string Name)[] opts, NestRules rules,
        GroupResult best, RunContext ctx)
    {
        int copies = CommonCopies(items);
        if (copies < 2 || best.Sheets.Count == 0 || best.Skipped.Count > 0) return false;
        double bound = copies * SheetAreaLowerBound(items.Select(i => i with { Part = WithQuantity(i.Part, i.Part.Quantity / copies) }).ToList(), opts, rules.Margin);
        if (bound <= SheetArea(best.Sheets) + 1e-6) return false;
        ctx.Say(FormattableString.Invariant($"repeated set skipped: {copies} sets need at least {bound / 1e6:0.##} m² of sheets, the layout has {SheetArea(best.Sheets) / 1e6:0.##} m²"));
        return true;
    }

    /// <param name="compactOnly">2.7.27 (review 1): only the compact runs (no sheet-saving attempts), and no group of every sheet.</param>
    /// <param name="tick">Called on every status of a run (about once a second): the caller says again how long nothing improved.</param>
    private async Task<List<NestSheet>?> ImproveSparseSheetsAsync(List<NestSheet> sheets,List<ItemType> items,
        (double Width,double Height,string Name)[] opts,NestRules rules,double limit,bool compactOnly,Action? tick,RunContext ctx,
        CancellationToken stop,CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        List<NestSheet>? best = null;
        int physical = sheets.Sum(s => Math.Max(1, s.RepeatCount));
        var sizes = SparseWindowSizes(sheets, items, opts, rules, compactOnly);
        for (int i = 0; i < sizes.Length; i++)
        {
            cancel.ThrowIfCancellationRequested();
            double remaining = limit - clock.Elapsed.TotalSeconds;
            if (remaining < 2 || stop.IsCancellationRequested) break;
            var improved = await ImproveSparseWindowAsync(best ?? sheets, items, opts, rules,
                sizes[i], remaining / (sizes.Length - i), compactOnly, tick, ctx, stop, cancel).ConfigureAwait(false);
            if (improved != null)
            {
                best = improved;
                if (best.Sum(s => Math.Max(1, s.RepeatCount)) < physical) break;
            }
        }
        return best;
    }

    /// <summary>The groups of sheets the sparse-sheet pass repacks, smallest first. Five sheets at 81 % fill cannot fit four by area
    /// alone, so the neighbourhood grows instead of spending the whole time on an impossible target. <paramref name="compactOnly"/>
    /// (2.7.27, review 1): without the group of every sheet – a compact run over all of them repeats the main search.</summary>
    internal static int[] SparseWindowSizes(IReadOnlyList<NestSheet> sheets, IReadOnlyList<ItemType> items,
        (double Width,double Height,string Name)[] opts, NestRules rules, bool compactOnly)
    {
        int physical = sheets.Sum(s => Math.Max(1, s.RepeatCount));
        int first = SparseWindowSize(sheets, items, opts, rules);
        return new[] { first, Math.Min(physical, Math.Max(first + 3, 8)), Math.Min(physical, 16) }
            .Where(n => n >= 2 && !(compactOnly && n >= physical)).Distinct().ToArray();
    }

    internal static int SparseWindowSize(IReadOnlyList<NestSheet> sheets, IReadOnlyList<ItemType> items,
        (double Width,double Height,string Name)[] opts, NestRules rules)
    {
        var areas = items.ToDictionary(i => i.Part.Id, i => OwnAreaLowerBound(i.BoundRings));
        double usable = opts.Max(o => Math.Max(0, o.Width - 2 * rules.Margin) * Math.Max(0, o.Height - 2 * rules.Margin));
        int physical = sheets.Sum(s => Math.Max(1, s.RepeatCount));
        int maximum = Math.Min(physical, 16);
        for (int size = Math.Min(5, maximum); size < maximum; size++)
        {
            var window = LayoutRebuild.SparseWindow(sheets, size);
            double area = window.Selected.Sum(s => s.PlacedParts.Sum(p => areas.GetValueOrDefault(p.Part.Id,
                p.Part.WidthMm * p.Part.HeightMm)) * Math.Max(1, s.RepeatCount));
            if (area <= (size - 1) * usable + 0.01) return size;
        }
        return maximum;
    }

    /// <summary>Kiri v2 (Jüri 08.11): the smallest group of the sparsest physical sheets (from <paramref name="from"/>, at least 2, up to 16) whose parts'
    /// own area fills one sheet less to at most <see cref="SaveSheetFill"/> (<see cref="LayoutRebuild.SparseWindow"/>; a fuller target is rarely reached and
    /// would only cost time); 0 when there is none or with several sheet sizes. Unlike
    /// <see cref="SparseWindowSize"/> (from five sheets) it starts at two: a few nearly empty sheets (88, 18 and 2 parts) are the cheapest instance that can
    /// save a sheet.</summary>
    internal static int ConsolidationWindow(IReadOnlyList<NestSheet> sheets, IReadOnlyList<ItemType> items,
        (double Width, double Height, string Name)[] opts, NestRules rules, int from = 2)
    {
        if (opts.Length != 1 || sheets.Count == 0 || items.Count == 0) return 0;
        var areas = new Dictionary<string, double>();
        foreach (var i in items) areas.TryAdd(i.Part.Id, OwnAreaLowerBound(i.BoundRings));
        double usable = Math.Max(0, opts[0].Width - 2 * rules.Margin) * Math.Max(0, opts[0].Height - 2 * rules.Margin);
        int maximum = Math.Min(Physical(sheets), 16);
        for (int size = Math.Max(2, from); size <= maximum; size++)
        {
            var window = LayoutRebuild.SparseWindow(sheets, size);
            double area = window.Selected.Sum(s => s.PlacedParts.Sum(p => areas.GetValueOrDefault(p.Part.Id, p.Part.WidthMm * p.Part.HeightMm)) * Math.Max(1, s.RepeatCount));
            if (area <= (size - 1) * usable * SaveSheetFill + 0.01) return size;
        }
        return 0;
    }

    /// <summary>Kiri v2 (Jüri 08.11): final consolidation – the sparsest sheets whose parts fit one sheet less by area (<see cref="ConsolidationWindow"/>) are
    /// nested again together on one sheet less; a result is taken only when it is complete, valid with the real outlines and has fewer sheets
    /// (<see cref="ImproveSparseWindowAsync"/>: <see cref="LayoutRebuild.CanReplace"/>, <see cref="Better"/>). After a saved sheet it starts again on the
    /// new layout; it ends after two groups in a row without a saved sheet, when no group fits or when <paramref name="limit"/> seconds are used.
    /// Null when nothing was saved.</summary>
    private async Task<List<NestSheet>?> ConsolidateAsync(List<NestSheet> sheets, List<ItemType> items,
        (double Width, double Height, string Name)[] opts, NestRules rules, double limit, double patience, Action? tick, RunContext ctx,
        CancellationToken stop, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        List<NestSheet>? best = null;
        int failed = 0, from = 2;
        while (failed < 2)
        {
            cancel.ThrowIfCancellationRequested();
            var current = best ?? sheets;
            double left = limit - clock.Elapsed.TotalSeconds;
            if (left < 1 || stop.IsCancellationRequested) break;
            int size = ConsolidationWindow(current, items, opts, rules, from);
            if (size == 0) break;
            // A failed group leaves time for one larger group.
            double seconds = failed == 0 && left >= 2.5 ? Math.Max(1, 0.6 * left) : left;
            int before = Physical(current);
            ctx.Say(FormattableString.Invariant($"consolidate: the parts of the {size} sparsest of {before} sheets fill {size - 1} to at most {100 * SaveSheetFill:0} %, nested together again ({seconds:0.#} s of {left:0.#} s)"));
            var improved = await ImproveSparseWindowAsync(current, items, opts, rules, size, seconds, false, tick, ctx, stop, cancel, saveOnly: true, patience: patience).ConfigureAwait(false);
            if (improved != null && Physical(improved) < before)
            {
                ctx.Say($"consolidate: {before} -> {Physical(improved)} sheets");
                best = improved; failed = 0; from = 2;
            }
            else { failed++; from = size + 1; }
        }
        return best;
    }

    private async Task<List<NestSheet>?> ImproveSparseWindowAsync(List<NestSheet> sheets,List<ItemType> items,
        (double Width,double Height,string Name)[] opts,NestRules rules,int windowSize,double limit,bool compactOnly,Action? tick,
        RunContext ctx,CancellationToken stop,CancellationToken cancel,bool saveOnly=false,double patience=0)
    {
        var window=LayoutRebuild.SparseWindow(sheets,windowSize);
        if(window.Selected.Sum(s=>Math.Max(1,s.RepeatCount))<2)return null;
        double tie=TailTieShare*opts.Max(o=>o.Width*o.Height);
        var counts=window.Selected.SelectMany(s=>s.PlacedParts.Select(p=>(p.Part.Id,Count:Math.Max(1,s.RepeatCount))))
            .GroupBy(p=>p.Id).ToDictionary(g=>g.Key,g=>g.Sum(p=>p.Count));
        var tailItems=items.Where(i=>counts.ContainsKey(i.Part.Id))
            .Select(i=>i with { Part=WithQuantity(i.Part,counts[i.Part.Id]) }).ToList();
        if(tailItems.Sum(i=>i.Part.Quantity)!=window.Selected.Sum(s=>s.ProducedPartCount))return null;
        ctx.Say($"sparse sheets: jointly repacking {window.Selected.Sum(s=>Math.Max(1,s.RepeatCount))} physical sheets");
        int physical=window.Selected.Sum(s=>Math.Max(1,s.RepeatCount));
        var clock=Stopwatch.StartNew();
        var candidate=window.Selected;
        var candidateScore=ScoreOf(candidate,rules.EffectiveGap);
        // These restricted variants only remove allowed angles; they never introduce an angle
        // forbidden by grain direction, material rules or the individual part.
        // 2.7.27: long parts across the SHEET (AcrossVariant), not every part at 90/270° relative to its drawing.
        var vertical=AcrossVariant(tailItems,opts[0],rules,out _);
        bool different=tailItems.Zip(vertical).Any(pair=>!pair.First.Angles.SequenceEqual(pair.Second.Angles));
        var attempts=new List<(List<ItemType> Items,int Copies,string Kind,double Share)>();
        // Kiri v2 (consolidation, ConsolidateAsync): only one sheet less, the parts at their own angles.
        if(saveOnly)attempts.Add((tailItems,physical-1,"consolidate",1));
        // 2.7.27 (review 1): with no sheet to save only the compact run (the last sheet as short as possible).
        if(!compactOnly && !saveOnly)attempts.Add((tailItems,physical-1,"sparse-save-sheet",different ? 0.4 : 0.75));
        if(different && !compactOnly && !saveOnly)attempts.Add((vertical,physical-1,"sparse-across-save-sheet",0.4));
        if(!saveOnly)attempts.Add((tailItems,physical,"sparse-compact",1));
        foreach(var attempt in attempts)
        {
            cancel.ThrowIfCancellationRequested();
            if(stop.IsCancellationRequested)break;
            if (opts.Length == 1 && attempt.Copies < physical)
            {
                double requiredArea = attempt.Items.Sum(i => i.Part.Quantity * OwnAreaLowerBound(i.BoundRings));
                double capacity = attempt.Copies * Math.Max(0, opts[0].Width - 2 * rules.Margin)
                    * Math.Max(0, opts[0].Height - 2 * rules.Margin);
                if (requiredArea > capacity + 0.01)
                {
                    ctx.Say($"{attempt.Kind}: skipped, part area exceeds {attempt.Copies} usable sheets");
                    continue;
                }
            }
            double remaining=limit-clock.Elapsed.TotalSeconds;
            if(remaining<1)break;
            // Shares are of the original reserve; early completion leaves more time to the final pass.
            double seconds=Math.Min(remaining,Math.Max(1,limit*attempt.Share));
            var job=new SolverJob(Objective(opts),attempt.Copies,seconds,patience){Kind=attempt.Kind,StatusBeforeLayout=tick!=null};
            // Its layouts are of a group of sheets: only merged into the whole layout below; its statuses keep the page's count going.
            Action<List<NestSheet>,string?>? status=tick==null ? null : (_,text)=>{ if(text!=null)tick(); };
            var (result,_,_)=await RunSolverAsync(attempt.Items,opts,rules,job,status,ctx,stop,cancel).ConfigureAwait(false);
            if(result==null || result.Skipped.Count>0 || !LayoutRebuild.CanReplace(candidate,result.Sheets,rules))continue;
            var score=ScoreOf(result.Sheets,rules.EffectiveGap);
            if(!Better(score,candidateScore,tie))continue;
            candidate=result.Sheets;candidateScore=score;
            if(candidate.Sum(s=>Math.Max(1,s.RepeatCount))<physical)break;
        }
        // Kiri v2: the retained copies of one-type pattern sheets stay pattern sheets (moved to the start corner as a block, CornerSheets).
        foreach(var kept in window.Retained)
            if(sheets.Any(s=>IsPatternSheet(s) && s.PlacedParts.Count==kept.PlacedParts.Count && s.PlacedParts.SequenceEqual(kept.PlacedParts)))MarkPattern(kept);
        var merged=Arrange(window.Retained.Concat(candidate).ToList(),rules.EffectiveGap);
        // 2.7.27: the same tie as every other variant (2 % of the sheet): a last sheet shorter by less than that is not worth more
        // layouts (2.7.26 compared with tie 0: tests/Nesting.Quality "paneelid 12×520 + 12×500" got 4 layouts instead of 3).
        if(!Better(ScoreOf(merged,rules.EffectiveGap),ScoreOf(sheets,rules.EffectiveGap),tie))return null;
        ctx.Say($"sparse sheets improved: {sheets.Sum(s=>Math.Max(1,s.RepeatCount))} -> {merged.Sum(s=>Math.Max(1,s.RepeatCount))} physical sheets");
        return merged;
    }

    /// <summary>Packs the least used sheet again on its own, so its parts reach as little as possible along the long side.
    /// Null when that is not shorter.</summary>
    private async Task<List<NestSheet>?> CompactTailAsync(List<NestSheet> sheets, List<ItemType> items,
        (double Width, double Height, string Name)[] opts, NestRules rules, double limit, RunContext ctx,
        CancellationToken stop, CancellationToken cancel, ISet<NestSheet>? keep = null)
    {
        int ti = SheetRemnant.TailIndex(sheets, rules.EffectiveGap);
        if (ti < 0) return null;
        var tail = sheets[ti];
        if (keep != null && keep.Contains(tail)) return null;   // Jüri 27.10: ribade vöö jääb kokku
        int oi = Array.FindIndex(opts, o => Math.Abs(o.Width - tail.Width) < 1e-6 && Math.Abs(o.Height - tail.Height) < 1e-6);
        if (oi < 0) return null;
        var counts = new Dictionary<int, int>();
        foreach (var pp in tail.PlacedParts)
        {
            int k = items.FindIndex(i => i.Part.Id == pp.Part.Id && ReferenceEquals(i.Part.Outlines, pp.Part.Outlines));
            if (k < 0) return null;
            counts[k] = counts.GetValueOrDefault(k) + 1;
        }
        var tailItems = counts.Select(kv => items[kv.Key] with { Part = WithQuantity(items[kv.Key].Part, kv.Value) }).ToList();
        var job = new SolverJob(LeftoversObjective, 1, limit, 0) { Kind = "tail" };
        var (result, _, _) = await RunSolverAsync(tailItems, new[] { opts[oi] }, rules, job, null, ctx, stop, cancel).ConfigureAwait(false);
        if (result is not { Sheets: [var packed] } || packed.PlacedParts.Count != tail.PlacedParts.Count) return null;
        if (SheetRemnant.Of(packed, rules.EffectiveGap).UsedArea >= SheetRemnant.Of(tail, rules.EffectiveGap).UsedArea - 1e-6) return null;
        packed.RepeatCount = tail.RepeatCount;
        packed.SheetName = tail.SheetName;
        var compact = sheets.ToList();
        compact[ti] = packed;
        return Arrange(compact, rules.EffectiveGap);
    }


    // ── Kiri p 3.1 (ladumise suund mitme lehemõõduga) ja Jüri 27.10 (pikad ribad esimesena) ──────────────────────────────

    /// <summary>Kiri p 3.1: mitme lehemõõdu ja valitud suunaga hoitakse põhiotsingust nii palju aega viimase lehe pakkimiseks suunas
    /// (<see cref="CompactTailAsync"/>): <see cref="DirectionReserveShare"/> eelarvest, kuni <see cref="DirectionReserveSeconds"/>.
    /// Automaatse suuna või ühe lehemõõduga 0 (senine).</summary>
    internal static double DirectionReserve((double Width, double Height, string Name)[] opts, double limit)
        => opts.Length > 1 && NestLayingScope.Direction != NestLayingDirection.Auto ? Math.Min(DirectionReserveSeconds, DirectionReserveShare * Math.Max(0, limit)) : 0;

    private const double DirectionReserveSeconds = 8, DirectionReserveShare = 0.15;

    /// <summary>Kiri p 3.1: lehtede koopiad, mille detailid on lükatud jäägi vastasküljele (<see cref="NestSheet.RemnantAlongX"/>, muidu
    /// <paramref name="direction"/> lehe kuju järgi). Lehtede arv, mõõdud ja detailid samad; kasutatud pikkus jäägi suunas ei kasva.
    /// Koopiad, sest varem näidatud lehti loeb kasutajaliides.</summary>
    internal static List<NestSheet> OrientSheets(IReadOnlyList<NestSheet> sheets, NestRules rules, NestLayingDirection direction, TimeSpan budget,
        out int moves, CancellationToken ct = default)
        => OrientSheets(sheets, rules, direction, NestStartCorner.BottomLeft, budget, out moves, ct);

    /// <summary>Jüri 28.10: sama alguse nurgaga (<see cref="NestCompaction.ToCorner"/>; valitud jäägi suund võidab oma teljel).</summary>
    internal static List<NestSheet> OrientSheets(IReadOnlyList<NestSheet> sheets, NestRules rules, NestLayingDirection direction, NestStartCorner corner,
        TimeSpan budget, out int moves, CancellationToken ct = default)
    {
        var result = NestCompaction.ToCorner(sheets, rules, direction, corner, rules.EffectiveGap, budget, out moves, ct);
        return moves > 0 ? Arrange(result, rules.EffectiveGap) : result;
    }

    /// <summary>Jüri 28.10: grupi lahenduse lõpus (pärast vööd ja viimase lehe pakkimist, enne TwinLine'i plokkide lahtivõtmist) lükatakse iga lehe detailid alguse nurka
    /// (<see cref="NestRules.StartCorner"/>, vaikimisi alt vasak) – mootor annab sageli ülevalt alustatud paigutuse. Ainult nihutamine: lehtede arv
    /// ja kasutus samad. Ajapiir <see cref="CornerSeconds"/>, kogu eelarve lõpus (<see cref="RunContext.CornerCap"/>) ja „Peata” järel lühike (0,3 s).</summary>
    private static List<NestSheet> CornerSheets(List<NestSheet> sheets, NestRules rules, double gap, RunContext ctx, CancellationToken stop, CancellationToken cancel)
    {
        if (sheets.Count == 0 || cancel.IsCancellationRequested) return sheets;
        double seconds = stop.IsCancellationRequested ? 0.3 : CornerSeconds(sheets.Count);
        if (ctx.CornerCap?.Invoke() is { } cap) seconds = Math.Min(seconds, Math.Max(0.3, cap));   // eelarve lõpus lühem
        if (ctx.Quick) seconds = Math.Min(seconds, ctx.QuickCornerSeconds);                          // Jüri 02.11: kiire nesting
        var budget = TimeSpan.FromSeconds(seconds);
        var clock = Stopwatch.StartNew();
        List<NestSheet> cornered;
        int moves = 0;
        var target = NestCorner.Effective(rules.StartCorner, NestLayingScope.Direction);
        // Jüri 03.11: ühe tüübi mustri lehed (PatternSheet) on juba vasakus alumises nurgas: need nihutatakse tervikuna (kehtib nihke järgi), mitte
        // detailhaaval – 90 hammasratta lükkamine võttis kogu nurga aja (2,5 s) ja rikuks korrapärase mustri.
        var loose = sheets.Where(x => !IsPatternSheet(x)).ToList();
        try { cornered = loose.Count == 0 ? new() : NestCompaction.ToCorner(loose, rules, NestLayingScope.Direction, rules.StartCorner, gap, budget, out moves, cancel); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return sheets; }
        if (loose.Count < sheets.Count)
        {
            var free = new Queue<NestSheet>(cornered);
            cornered = sheets.Select(x => IsPatternSheet(x) ? BlockToCorner(x, target, NestLayingScope.Direction) : free.Dequeue()).ToList();
        }
        ctx.Say(FormattableString.Invariant($"start corner {rules.StartCorner} (direction {NestLayingScope.Direction} → {target}): {moves} parts moved, ")
            + (loose.Count < sheets.Count ? FormattableString.Invariant($"{sheets.Count - loose.Count} pattern layouts moved as a block, ") : string.Empty)
            + FormattableString.Invariant($"{cornered.Count(s => s.StartCorner == target)}/{cornered.Count} layouts in the corner, {clock.Elapsed.TotalSeconds:0.0}s"));
        return moves > 0 ? Arrange(cornered, gap) : cornered;
    }

    /// <summary>Jüri 03.11: ühe tüübi mustri lehed (<see cref="PatternSheet"/> ja selle koopiad mustri teedel), mida nurka nihutatakse tervikuna.</summary>
    private static readonly ConditionalWeakTable<NestSheet, object> PatternSheets = new();

    private static NestSheet MarkPattern(NestSheet sheet) { PatternSheets.AddOrUpdate(sheet, PatternSheets); return sheet; }

    private static bool IsPatternSheet(NestSheet sheet) => PatternSheets.TryGetValue(sheet, out _);

    /// <summary>Mustri leht alguse nurka tervikuna: muster algab vasakult alt (servavaru + kõõl); paremale/üles nurga korral nihutatakse kogu muster
    /// nii, et vastasserva jääb sama vahe. Iga vahe ja servavaru jääb samaks.</summary>
    private static NestSheet BlockToCorner(NestSheet sheet, NestStartCorner target, NestLayingDirection direction)
    {
        var c = NestCompaction.Copy(sheet);
        if (direction != NestLayingDirection.Auto) c.RemnantAlongX ??= NestLayingScope.RemnantAlongX(c.Width, c.Height, direction);
        c.StartCorner = target;
        if (c.PlacedParts.Count == 0) return MarkPattern(c);
        double minX = c.PlacedParts.Min(p => p.X), maxX = c.PlacedParts.Max(p => p.X + p.Width);
        double minY = c.PlacedParts.Min(p => p.Y), maxY = c.PlacedParts.Max(p => p.Y + p.Height);
        double dx = target.FromRight() ? Math.Max(0, c.Width - maxX - minX) : 0, dy = target.FromTop() ? Math.Max(0, c.Height - maxY - minY) : 0;
        foreach (var p in c.PlacedParts) { p.X += dx; p.Y += dy; }
        return MarkPattern(c);
    }

    /// <summary>Jüri 28.10: nurka lükkamise ajapiir grupile (s): 2 s + 0,25 s lehe kohta, kuni 10 s.</summary>
    internal static double CornerSeconds(int sheets) => Math.Min(10, 2 + 0.25 * Math.Max(0, sheets));

    /// <summary>Jüri 27.10: pikkade ribade vöö variant sees (välja ainult mõõtmiseks).</summary>
    public bool StripFirst { get; set; } = true;

    /// <summary>Vöö leht: suurima pindalaga lehemõõt.</summary>
    private static (double Width, double Height, string Name) BandSheet((double Width, double Height, string Name)[] opts)
        => opts.OrderByDescending(o => o.Width * o.Height).ThenBy(o => Array.IndexOf(opts, o)).First();

    /// <summary>Jüri 27.10: grupi pikad ribad (<see cref="StripBand.IsStrip"/>) – iga tüübi kohta lubatud nurk, mille juures riba lamab piki
    /// vöö lehe pikka külge (kitsaim jalajälg risti), ning selle pikkus ja paksus. Ainult detaili lubatud nurgad (<see cref="ItemType.Angles"/>:
    /// kasutaja ja materjali nurgavahemikud, pööramissamm): 0°-le lukustatud detail on riba ainult siis, kui see juba lamab piki lehte.</summary>
    internal static List<(int Item, int Angle, double Length, double Thickness)> StripTypes(IReadOnlyList<ItemType> items,
        (double Width, double Height, string Name)[] opts, NestRules rules)
    {
        var result = new List<(int Item, int Angle, double Length, double Thickness)>();
        if (opts.Length == 0) return result;
        var sheet = BandSheet(opts);
        bool alongX = sheet.Width >= sheet.Height;
        double longSide = Math.Max(sheet.Width, sheet.Height), m = rules.Margin;
        double usableLong = longSide - 2 * m, usableAcross = Math.Min(sheet.Width, sheet.Height) - 2 * m;
        for (int k = 0; k < items.Count; k++)
        {
            var item = items[k];
            if (item.Part.Quantity <= 0) continue;
            bool holes = PartPlacement.HolesOpen(item.Part, rules.UseHoles);
            (int Angle, double Length, double Thickness)? pick = null;
            foreach (int a in item.Angles)
            {
                var shape = PartPlacement.Shape(item.Part, a, false, false, rules.TrueShape, holes);
                double length = alongX ? shape.Width : shape.Height, thickness = alongX ? shape.Height : shape.Width;
                if (!StripBand.IsStrip(length, thickness, longSide) || length > usableLong + 1e-9 || thickness > usableAcross + 1e-9) continue;
                if (pick == null || thickness < pick.Value.Thickness - 1e-9) pick = (a, length, thickness);
            }
            if (pick is { } p) result.Add((k, p.Angle, p.Length, p.Thickness));
        }
        return result;
    }

    internal static int StripCopies(IReadOnlyList<ItemType> items, (double Width, double Height, string Name)[] opts, NestRules rules)
        => StripTypes(items, opts, rules).Sum(t => items[t.Item].Part.Quantity);

    /// <summary>Jüri 27.10: pikad ribad esimesena. Ribad laotakse vöödeks (<see cref="StripBand.Pack"/>) suurimale lehemõõdule – piki pikka
    /// külge, lehe alguse nurgast, nii et jääk jääb valitud suunda (p 3.1) –, vöö kõrvale jäävad alad (<see cref="StripBand.FreeRegions"/>)
    /// täidab mootor ülejäänud detailidega (knapsack, ala kaupa), ülejäänud detailid nestitakse tavaliselt. Vöö lehed lükatakse lõpuks
    /// lehe algusesse (<see cref="NestCompaction"/>) ja kontrollitakse <see cref="NestValidator"/>-iga. Null: ribu pole või mootor ei andnud
    /// paigutust. Teine väärtus: vöö lehed (neid hiljem ümber ei pakita).</summary>
    private async Task<(GroupResult? Result, ISet<NestSheet> Bands)> StripFirstAsync(List<ItemType> items, (double Width, double Height, string Name)[] opts,
        NestRules rules, double patience, Func<double> remaining, RunContext ctx, CancellationToken stop, CancellationToken cancel)
    {
        var bandSet = new HashSet<NestSheet>(ReferenceEqualityComparer.Instance);
        var types = StripTypes(items, opts, rules);
        int stripCopies = types.Sum(t => items[t.Item].Part.Quantity);
        if (stripCopies < StripBand.MinCopies) return (null, bandSet);
        var o = BandSheet(opts);
        bool alongX = o.Width >= o.Height;
        double m = rules.Margin, gap = rules.EffectiveGap;
        var strips = types.SelectMany((t, ti) => Enumerable.Repeat(new StripBand.Strip(ti, t.Length, t.Thickness), items[t.Item].Part.Quantity)).ToList();
        var bands = StripBand.Pack(strips, Math.Max(o.Width, o.Height) - 2 * m, Math.Min(o.Width, o.Height) - 2 * m, gap);
        if (bands.Sum(b => b.Slots.Count) != stripCopies) return (null, bandSet);
        var left = items.Select(i => i.Part.Quantity).ToArray();
        foreach (var t in types) left[t.Item] = 0;
        ctx.Say(FormattableString.Invariant($"strips first: {stripCopies} strips of {types.Count} types in {bands.Count} band(s) on {o.Width:0}x{o.Height:0}, ")
            + string.Join(", ", bands.Select(b => FormattableString.Invariant($"{b.Length:0}x{b.Thickness:0} mm"))));

        var sheets = new List<NestSheet>();
        foreach (var band in bands)
        {
            var sheet = new NestSheet { Width = o.Width, Height = o.Height, SheetName = o.Name,
                RemnantAlongX = NestLayingScope.Direction == NestLayingDirection.Auto ? null : NestLayingScope.RemnantAlongX(o.Width, o.Height, NestLayingScope.Direction) };
            foreach (var slot in band.Slots)
            {
                var t = types[slot.Key];
                var pp = new PlacedPart { Part = CloneSingle(items[t.Item].Part) };
                PartPlacement.Apply(pp, t.Angle, false, false);
                (pp.X, pp.Y) = StripBand.Position(slot, m, alongX);
                sheet.PlacedParts.Add(pp);
            }
            // Vabad alad: iga ala on mootorile oma leht; detailid nihutatakse ala kohale päris lehel. Enne täidetakse ala, mis kasutatud
            // pikkust jäägi suunas ei suurenda: jääk risti vööga (laial lehel üleval) → tasku vöö otsas enne, muidu suur ala enne.
            var regions = StripBand.FreeRegions(band, o.Width, o.Height, m, gap, alongX);
            if ((sheet.RemnantAlongX ?? alongX) != alongX) regions.Reverse();
            foreach (var region in regions)
            {
                if (stop.IsCancellationRequested || remaining() < 1) break;
                var rest = new List<ItemType>();
                var restIndex = new List<int>();
                for (int k = 0; k < items.Count; k++)
                {
                    if (left[k] <= 0) continue;
                    var item = items[k];
                    bool holes = PartPlacement.HolesOpen(item.Part, rules.UseHoles);
                    var angles = item.Angles.Where(a => NestGeometry.Fits(PartPlacement.Shape(item.Part, a, false, false, rules.TrueShape, holes),
                        m, m, region.Width, region.Height, m)).ToList();
                    if (angles.Count == 0) continue;
                    rest.Add(item with { Part = WithQuantity(item.Part, left[k]), Angles = angles });
                    restIndex.Add(k);
                }
                if (rest.Count == 0) continue;
                int target = rest.Sum(i => i.Part.Quantity);
                var regionOpts = new[] { (region.Width, region.Height, o.Name) };
                GroupResult? filled = null;
                // Kõik mahuvad pinna järgi: esmalt jäägiga pakkimine (leftover_mode = ladumise suund), siis knapsack (kõige rohkem pinda).
                if (rest.Sum(i => i.Part.Quantity * OwnAreaLowerBound(i.BoundRings)) <= SaveSheetFill * (region.Width - 2 * m) * (region.Height - 2 * m))
                {
                    var all = new SolverJob(LeftoversObjective, 1, Math.Min(KnapsackSeconds, Math.Max(0.5, 0.3 * remaining())), 0) { Kind = "strip-fill-all" };
                    (filled, _, _) = await RunSolverAsync(rest, regionOpts, rules, all, null, ctx, stop, cancel).ConfigureAwait(false);
                    if (filled is not { Sheets.Count: 1, Skipped.Count: 0 }) filled = null;
                }
                if (filled == null && !stop.IsCancellationRequested && remaining() >= 0.5)
                {
                    var job = new SolverJob(KnapsackObjective, 1, Math.Min(KnapsackSeconds, Math.Max(0.5, 0.3 * remaining())), 0, target) { Kind = "strip-fill" };
                    (filled, _, _) = await RunSolverAsync(rest, regionOpts, rules, job, null, ctx, stop, cancel).ConfigureAwait(false);
                }
                if (filled is not { Sheets: [var area] }) continue;
                foreach (var pp in area.PlacedParts)
                {
                    int r = rest.FindIndex(i => i.Part.Id == pp.Part.Id && ReferenceEquals(i.Part.Outlines, pp.Part.Outlines));
                    if (r < 0 || left[restIndex[r]] <= 0) return (null, bandSet);
                    left[restIndex[r]]--;
                    pp.X += region.OffsetX; pp.Y += region.OffsetY;
                    sheet.PlacedParts.Add(pp);
                }
            }
            NestCompaction.Compact(sheet, rules, sheet.RemnantAlongX ?? sheet.Width >= sheet.Height, TimeSpan.FromSeconds(1), cancel);
            if (NestValidator.ValidateSheet(sheet, 0, rules, cancel).Count > 0)
            {
                ctx.Say("strips first: band sheet failed validation");
                return (null, bandSet);
            }
            sheets.Add(sheet);
            bandSet.Add(sheet);
        }
        var others = new List<ItemType>();
        for (int k = 0; k < items.Count; k++)
            if (left[k] > 0) others.Add(items[k] with { Part = WithQuantity(items[k].Part, left[k]) });
        if (others.Count == 0) return (new(Arrange(sheets, gap), new(), new(), false), bandSet);
        if (stop.IsCancellationRequested || remaining() < 0.5) return (null, bandSet);
        var job2 = new SolverJob(Objective(opts), others.Sum(i => i.Part.Quantity), Math.Max(0.5, remaining()), patience) { Kind = "rest" };
        var (restResult, _, _) = await RunSolverAsync(others, opts, rules, job2, null, ctx, stop, cancel).ConfigureAwait(false);
        if (restResult == null) return (null, bandSet);
        return (new(Arrange(sheets.Concat(restResult.Sheets).ToList(), gap), restResult.Removed, restResult.Skipped, restResult.Stopped)
            { Issue = restResult.Issue }, bandSet);
    }

    private static Part WithQuantity(Part p, int quantity) { var c = CloneSingle(p); c.Quantity = quantity; return c; }

    private static NestSheet CloneSheet(NestSheet s) => new()
    {
        Index = s.Index, Width = s.Width, Height = s.Height, RepeatCount = s.RepeatCount, SheetName = s.SheetName, RemnantAlongX = s.RemnantAlongX,
        StartCorner = s.StartCorner,
        PlacedParts = s.PlacedParts.Select(pp => new PlacedPart { Part = pp.Part, SheetIndex = pp.SheetIndex, X = pp.X, Y = pp.Y,
            Width = pp.Width, Height = pp.Height, AngleDegrees = pp.AngleDegrees, Rotated = pp.Rotated,
            MirrorX = pp.MirrorX, MirrorY = pp.MirrorY }).ToList()
    };

    /// <summary>Sheets by the material they take, most first: the least used sheet, whose remnant is kept, comes last.</summary>
    private static List<NestSheet> Arrange(List<NestSheet> sheets, double gap)
        => sheets.Select((s, i) => (Sheet: s, Index: i, Used: SheetRemnant.Of(s, gap).UsedArea))
            .OrderByDescending(t => t.Used).ThenBy(t => t.Index).Select(t => t.Sheet).ToList();

    /// <summary>What <see cref="Better"/> compares.</summary>
    /// <param name="Tail">Material the least used sheet takes (<see cref="SheetRemnant.UsedArea"/>).</param>
    /// <param name="Layouts">Distinct layouts (programs); repeated sheets count once.</param>
    internal readonly record struct Score(int Placed, double Area, double Tail, int Layouts);

    internal static Score ScoreOf(IReadOnlyList<NestSheet> sheets, double gap) => new(sheets.Sum(s => s.ProducedPartCount),
        SheetArea(sheets), sheets.Count == 0 ? 0 : sheets.Min(s => SheetRemnant.Of(s, gap).UsedArea), sheets.Count);

    /// <summary>Lexicographic: more placed parts, less sheet area, less material on the least used sheet (differences up to
    /// <paramref name="tailTie"/> mm² count as equal), fewer distinct layouts, and at as many layouts the least used sheet
    /// again without the tie: a longer last sheet is only accepted for fewer layouts.</summary>
    internal static bool Better(Score a, Score b, double tailTie)
    {
        if (a.Placed != b.Placed) return a.Placed > b.Placed;
        if (Math.Abs(a.Area - b.Area) > 1e-6) return a.Area < b.Area;
        if (Math.Abs(a.Tail - b.Tail) > Math.Max(tailTie, 1e-6)) return a.Tail < b.Tail;
        if (a.Layouts != b.Layouts) return a.Layouts < b.Layouts;
        return a.Tail < b.Tail - 1e-6;
    }

    /// <summary>Whether a homogeneous variant that needs at least <paramref name="area"/> sheet area, <paramref name="tail"/>
    /// material on its least used sheet and <paramref name="layouts"/> distinct layouts can still be chosen over the complete
    /// mixed layout <paramref name="mixed"/> (<see cref="Better"/>). Less sheet area always may; at the same sheet area the
    /// last sheet decides beyond the tie, and within it only fewer layouts are worth the variant's time (a last sheet shorter
    /// by less than the tie is not).</summary>
    internal static bool VariantMayWin(Score mixed, double area, double tail, int layouts, double tailTie)
    {
        if (area > mixed.Area + 1e-6) return false;
        if (area < mixed.Area - 1e-6) return true;
        double tie = Math.Max(tailTie, 1e-6);
        if (tail > mixed.Tail + tie) return false;
        if (tail < mixed.Tail - tie) return true;
        return layouts < mixed.Layouts;
    }

    /// <summary>Least material the least used sheet can take with <paramref name="sheetCount"/> sheets of the one size: it holds
    /// at least the parts' own area that does not fit on the other sheets, and at least one part at its narrowest allowed
    /// angle. 0 with several sheet sizes.</summary>
    internal static double TailLowerBound(IReadOnlyList<ItemType> items, int sheetCount,
        (double Width, double Height, string Name)[] opts, NestRules rules)
    {
        if (opts.Length != 1 || items.Count == 0) return 0;
        var o = opts[0];
        bool alongX = o.Width >= o.Height;
        double m = rules.Margin, length = alongX ? o.Width : o.Height, across = alongX ? o.Height : o.Width;
        double usable = (o.Width - 2 * m) * (o.Height - 2 * m);
        double area = items.Sum(i => i.Part.Quantity * OwnAreaLowerBound(i.BoundRings));
        double narrowest = items.Min(i => i.Angles.Min(a =>
        {
            var s = PartPlacement.Shape(i.Part, a, false, false, rules.TrueShape, PartPlacement.HolesOpen(i.Part, rules.UseHoles));
            return alongX ? s.Width : s.Height;
        }));
        double reach = m + Math.Max(narrowest, Math.Max(0, area - (Math.Max(1, sheetCount) - 1) * usable) / (across - 2 * m));
        return Math.Min(length, reach + Math.Max(0, rules.EffectiveGap)) * across;
    }

    /// <summary>Why a part fits no sheet: its footprint at the allowed angle and on the sheet that come closest to fitting.</summary>
    private static string NoFitMessage(Part p, IReadOnlyList<int> angles, (double Width, double Height, string Name)[] opts,
        NestRules rules, bool holes)
    {
        var (angle, w, h, usableW, usableH) = angles
            .Select(a => (Angle: a, Shape: PartPlacement.Shape(p, a, false, false, rules.TrueShape, holes)))
            .SelectMany(t => opts.Select(o => (t.Angle, t.Shape.Width, t.Shape.Height, UsableW: o.Width - 2 * rules.Margin, UsableH: o.Height - 2 * rules.Margin)))
            .MinBy(t => Math.Max(t.Width / t.UsableW, t.Height / t.UsableH));
        string allowed = AngleRanges.Format(rules.AnglesFor(p));
        return $"ei mahu ühegi lubatud nurga all lehele (detail {w:0.#}×{h:0.#} mm {angle}° nurga all, "
            + $"lehe kasutatav ala {usableW:0.#}×{usableH:0.#} mm" + (allowed.Length > 0 ? $"; lubatud nurgad {allowed})" : ")");
    }

    /// <summary>Solver message for an outline it cannot use: item index, and whether a hole is at fault.</summary>
    private static readonly Regex RefusedShape = new(@"invalid (?:[a-z]+ )?shape; item_type_id: (\d+); shape_pos: \d+(; hole_pos: \d+)?");

    /// <summary>How a solver run ended: the solver ended by itself; this service ended it because nothing better could
    /// come; the run's deadline passed; the user pressed Stop; the solver used too much memory.</summary>
    private enum SolverEnd { Exited, Done, Deadline, Stop, Memory }

    /// <summary>Bytes the solver's certificate will take: it writes every edge of every placed outline, pretty-printed
    /// (measured 350–450 bytes per vertex of a placed part).</summary>
    internal static double EstimatedCertificateBytes(IReadOnlyList<ItemType> items)
        => items.Sum(i => (double)i.Part.Quantity * i.Rings.Sum(r => r.Count)) * 400;

    /// <summary>Part of a run's limit kept for the solver to write its last certificate and for reading and checking it:
    /// min(5 s, 10 %) as before for small jobs, more when the certificate is large (written at 10 MB/s or faster, often
    /// twice), at most half of the limit.</summary>
    internal static double CertificateReserveSeconds(double limit, double certificateBytes)
        => Math.Min(0.5 * limit, Math.Max(Math.Min(5, 0.1 * limit), 1.5 * certificateBytes / 10e6));

    /// <summary>Longest wait after a run's deadline for a solver that is still running and whose certificate is missing
    /// or still being written: 15 s, more for a large certificate, at most 120 s.</summary>
    internal static double CertificateGraceSeconds(double certificateBytes) => Math.Clamp(10 + certificateBytes / 5e6, 15, 120);

    /// <summary>Share of the memory limit given to the solver as its own <c>--memory-limit</c>: it then ends its search in
    /// good order (with what it has found) before this service has to end the process at the limit itself.</summary>
    private const double SolverOwnMemoryShare = 0.8;

    /// <summary>Largest certificate copied into <see cref="NestRequest.FailedRunDir"/>.</summary>
    private const long EvidenceCertificateBytes = 2 * Mb;

    /// <summary>Solver exit codes after which the same group is tried again with slightly changed outlines or fewer angles (2.7.29): 0xC00000FD (stack
    /// overflow of the solver; measured: identical discs of 90 vertices, 20 or more copies), 0xC0000005 (access violation; measured on the same discs, after
    /// an outline with an extra vertex) and 1 (its generic failure on such outlines).</summary>
    internal static bool IsEngineCrashCode(int code) => code == unchecked((int)0xC00000FD) || code == unchecked((int)0xC0000005) || code == 1;

    /// <summary>Retries of a solver run that crashed without placing a single part (see <see cref="IsEngineCrash"/>): one for every entry of
    /// <see cref="RetryBumpMm"/> (an extra vertex) and a last one with the angles from 0 to 179 degrees only (<see cref="WithoutHalfTurnAngles"/>).</summary>
    internal const int EngineRetries = 3;

    /// <summary>A retry is only worth it when the crash came early: a run that used more than this share of its limit (and more than
    /// <see cref="EngineRetryAlwaysSeconds"/>) before it was seen to have died is not repeated (the time is gone). Measured: the solver dies within a
    /// second of its start; Windows' error reporting would keep the crashed process alive for about 5 s or more, which is why it is started with
    /// SEM_NOGPFAULTERRORBOX (see <c>StartWithoutCrashDialog</c>: the exit is seen after 0.2-0.8 s).</summary>
    private const double EngineRetryMaxShareOfLimit = 0.25;

    /// <summary>A crash seen within this many seconds is always retried, whatever the limit (a short limit is a test or a small job).</summary>
    private const double EngineRetryAlwaysSeconds = 30;

    /// <summary>How far (mm) the one new vertex of retry 1 and retry 2 lies outside the edge it splits. Whether a changed outline works is chaotic. Measured
    /// on the real crash inputs of five discs (diameter 25-55, 90 vertices, 24 copies, rotation 90; direct solver runs, 30 edges each): one bump avoided
    /// the crash on 0.02 mm in 0-17 % of the edges, on 0.05 mm in 3-20 %, on 0.1 mm in 7-13 % (0.5-2 mm: 20-50 %, too much for a gap); the pair of retries
    /// 0.05 then 0.1 mm on the same edge saved 4 of 24 crashing disc jobs of a matrix (diameter 25-70, 24 and 40 copies, rotation 90 and 45), so
    /// the last retry (angles) is the one that works.</summary>
    internal static readonly double[] RetryBumpMm = { 0.05, 0.1 };

    /// <summary>The run ended with the solver's crash code and not one part placed (a crash after a first layout keeps that layout).</summary>
    private static bool IsEngineCrash(GroupResult? result) =>
        result is { Issue: { Reason: NestEndReason.EngineExit, ExitCode: { } code } } && IsEngineCrashCode(code)
        && result.Sheets.Sum(s => s.ProducedPartCount) == 0;

    /// <summary>A retry that ended in a solver exit with not one part placed, whatever the exit code (another crash than the first one): the next
    /// retry is tried.</summary>
    private static bool IsEngineExitWithoutLayout(GroupResult? result) =>
        result is { Issue.Reason: NestEndReason.EngineExit } && result.Sheets.Sum(s => s.ProducedPartCount) == 0;

    /// <summary>One solver run; when the solver crashes at once without placing anything (stack overflow 0xC00000FD or exit code 1) the same
    /// group is run again, up to <see cref="EngineRetries"/> times: twice with outlines that have one vertex more, 0.05 mm and then 0.1 mm outside
    /// the real outline (<see cref="WithExtraVertices"/>), then with the allowed angles from 0 to 179 degrees only (<see cref="WithoutHalfTurnAngles"/>:
    /// a shape that looks the same turned half a turn gives the solver two identical orientations; measured: the crash goes with them). The outline
    /// the solver gets always contains the real one and its angles are allowed ones, so a layout it finds is valid for the real part; the layout is
    /// still read and checked against the real outlines and the gap rule as before. When no retry helps, the first run's result and message stay.
    /// Jüri 02.11 (A): every run gets the outlines simplified for the solver (<see cref="SolverOutlines"/>), the retries change those.</summary>
    private async Task<(GroupResult? Result, int Refused, bool Hole)> RunSolverAsync(
        List<ItemType> items, (double Width, double Height, string Name)[] opts, NestRules rules, SolverJob job,
        Action<List<NestSheet>, string?>? report, RunContext ctx, CancellationToken stop, CancellationToken cancel)
    {
        var clock = Stopwatch.StartNew();
        var (solver, tol) = SimplifyOutlines ? SolverOutlines(items, opts, rules, ctx.Quick ? QuickTolerance(rules.EffectiveGap) : null) : (items, 0);
        var first = await RunSolverOnceAsync(items, solver, opts, rules, job, tol, report, ctx, stop, cancel).ConfigureAwait(false);
        if (first.Refused >= 0 || !IsEngineCrash(first.Result)) return first;
        bool vertexPossible = true;
        for (int attempt = 1; attempt <= EngineRetries; attempt++)
        {
            if (stop.IsCancellationRequested || cancel.IsCancellationRequested) break;
            if (clock.Elapsed.TotalSeconds > Math.Max(EngineRetryAlwaysSeconds, EngineRetryMaxShareOfLimit * job.Limit))
            {
                ctx.Say(FormattableString.Invariant($"solver retry: not tried, the crash came after {clock.Elapsed.TotalSeconds:0.0} s of the {job.Limit:0.#} s limit"));
                break;
            }
            bool vertexAttempt = attempt <= RetryBumpMm.Length;
            if (vertexAttempt && !vertexPossible) continue;
            var variant = RetryVariant(solver, attempt);
            int before = solver.Sum(i => i.Rings.Sum(r => r.Count)), after = variant.Sum(i => i.Rings.Sum(r => r.Count));
            int anglesBefore = solver.Sum(i => i.Angles.Count), anglesAfter = variant.Sum(i => i.Angles.Count);
            if (after <= before && anglesAfter >= anglesBefore)
            {
                // Nothing changes for the solver (no outline has an edge that can take the extra vertex - all edges too short, or a new edge would touch
                // another edge; or no allowed angle of 180 degrees or more): it would get exactly the same instance and crash the same way, so the run
                // (and Windows' error reporting for the crashed one) is spared.
                if (vertexAttempt) vertexPossible = false;
                ctx.Say(vertexAttempt
                    ? FormattableString.Invariant($"solver retry: not tried, no outline of the group has an edge that can take an extra vertex ({before} vertices)")
                    : FormattableString.Invariant($"solver retry {attempt}/{EngineRetries}: not tried, the group has no allowed angle of 180 degrees or more to leave out ({anglesBefore} angles)"));
                continue;
            }
            ctx.Say(FormattableString.Invariant($"solver retry {attempt}/{EngineRetries}: kind={job.Kind} the solver ended with exit code {ExitCodeText(first.Result!.Issue!.ExitCode!.Value)} and placed nothing; ")
                + (vertexAttempt
                    ? FormattableString.Invariant($"same group again with slightly larger outlines ({before} -> {after} vertices, one vertex {RetryBumpMm[attempt - 1]:0.###} mm outside the edge)")
                    : FormattableString.Invariant($"same group again with the allowed angles from 0 to 179 degrees only ({anglesBefore} -> {anglesAfter} angles)")));
            var again = await RunSolverOnceAsync(items, variant, opts, rules, job, tol, report, ctx, stop, cancel).ConfigureAwait(false);
            if (again.Refused >= 0 || IsEngineExitWithoutLayout(again.Result)) continue;
            ctx.Say(FormattableString.Invariant($"solver retry {attempt}/{EngineRetries}: the solver did not crash this time, {again.Result?.Sheets.Sum(s => s.ProducedPartCount) ?? 0}/{items.Sum(i => i.Part.Quantity)} parts placed"));
            return again;
        }
        return first;
    }

    /// <summary>Jüri 02.11 (A): the items as the solver gets them – every outline simplified within <see cref="SolverOutlineTolerance"/> of the
    /// group's spacing (<see cref="SolverOutline.SimplifyRings"/>; a part whose simplified rings would cross or touch keeps its real ones) – and the
    /// tolerance the solver's spacings grow by (item spacing + 2·tol, sheet edge + tol). Every real vertex and edge lies within tol of the simplified
    /// outline, so simplified outlines gap + 2·tol apart leave the real ones at least gap apart (also a part inside another part's hole: the hole's
    /// edge moves by at most tol as well), and the margin + tol keeps the real outline inside the margin. Unchanged (tolerance 0) below
    /// <see cref="SolverOutlineMinGapMm"/> of spacing (TwinLine beam), when the simplification removes less than <see cref="SolverOutlineMinGain"/>
    /// of the vertex load (copies × vertices), or when some part would lose an allowed angle on a sheet size with the margin + tol (it fits only to
    /// a tenth of a millimetre). The simplified outlines are a subset of the real vertices in the same frame, so the certificate's placements apply to
    /// the real items unchanged; those are what the layout is read and checked with.</summary>
    internal static (List<ItemType> Items, double Tolerance) SolverOutlines(List<ItemType> items, (double Width, double Height, string Name)[] opts, NestRules rules,
        double? tolerance = null)
    {
        double tol = tolerance ?? SolverOutlineTolerance(rules.EffectiveGap);
        if (tol <= 0 || items.Count == 0) return (items, 0);
        var result = new List<ItemType>(items.Count);
        long before = 0, after = 0;
        bool any = false;
        foreach (var item in items)
        {
            var rings = SimplifiedRings(item.Rings, tol, out bool changed);
            long copies = Math.Max(1, item.Part.Quantity);
            before += copies * item.Rings.Sum(r => r.Count);
            after += copies * rings.Sum(r => r.Count);
            if (!changed) { result.Add(item); continue; }
            any = true;
            result.Add(item with { Rings = rings, AllRings = item.BoundRings });
        }
        if (!any || after > (1 - SolverOutlineMinGain) * before) return (items, 0);
        double m = rules.Margin;
        foreach (var item in items)
            foreach (int a in item.Angles)
                foreach (bool mirror in item.Mirror ? new[] { false, true } : new[] { false })
                {
                    var (w, h) = PartPlacement.Footprint(item.Part, a, mirror);
                    foreach (var o in opts)
                        // (Review 02.11: the solver gets margin + tol + the chord error, so the check uses the same.)
                        if (w <= o.Width - 2 * m && h <= o.Height - 2 * m && (w > o.Width - 2 * (m + tol + ArcChordMm) || h > o.Height - 2 * (m + tol + ArcChordMm)))
                            return (items, 0);
                }
        return (result, tol);
    }

    private static readonly ConditionalWeakTable<List<List<Point2D>>, StrongBox<(double Tol, List<List<Point2D>> Rings, bool Changed)>> Simplified = new();

    /// <summary><see cref="SolverOutline.SimplifyRings"/>, remembered per ring list (a group's items go to many solver runs).</summary>
    private static List<List<Point2D>> SimplifiedRings(List<List<Point2D>> rings, double tol, out bool changed)
    {
        var box = Simplified.GetValue(rings, _ => new StrongBox<(double, List<List<Point2D>>, bool)>((double.NaN, rings, false)));
        var known = box.Value;
        if (known.Tol == tol) { changed = known.Changed; return known.Rings; }
        var simple = SolverOutline.SimplifyRings(rings, tol, out changed);
        box.Value = (tol, simple, changed);
        return simple;
    }

    /// <summary>The instance of retry <paramref name="attempt"/> (1-based): an extra vertex for every entry of <see cref="RetryBumpMm"/>, then the angles
    /// from 0 to 179 degrees only.</summary>
    internal static List<ItemType> RetryVariant(IReadOnlyList<ItemType> items, int attempt)
        => attempt <= RetryBumpMm.Length ? WithExtraVertices(items, attempt) : WithoutHalfTurnAngles(items);

    /// <summary>The items with only the allowed angles from 0 up to 179 degrees (a part that has none keeps all of its angles). A shape that looks the
    /// same turned half a turn (a disc, a rectangle) gives the solver the same orientation twice; measured on the crashing discs (diameter 25-55, 90 vertices,
    /// 24 copies): with 0 and 180 degrees allowed the solver crashed on 4 of 5 (with 0, 90, 180 and 270 on all 5), with only 0, or 0 and 90, or
    /// 0, 45, 90 and 135 degrees on none. Nothing is lost for such shapes; for another shape that crashed this is still better than no layout. The
    /// angles stay allowed ones, and the certificate gives the angle itself, so the layout is read as before.</summary>
    internal static List<ItemType> WithoutHalfTurnAngles(IReadOnlyList<ItemType> items)
    {
        var result = new List<ItemType>(items.Count);
        foreach (var item in items)
        {
            var keep = item.Angles.Where(a => ((a % 360) + 360) % 360 < 180).ToList();
            result.Add(keep.Count > 0 && keep.Count < item.Angles.Count ? item with { Angles = keep } : item);
        }
        return result;
    }

    /// <summary>The items with one vertex more in every outer outline, for the solver only: 0.05 mm (attempt 1) or 0.1 mm (attempt 2) OUTSIDE the
    /// edge it splits (never inside), so the changed outline contains the real one: nothing the solver places can be closer than the real outline
    /// allows (the gap can be that much larger at that one place). The edge is the longest one whose new edges stay clear of every other edge of
    /// the part; holes stay as they are. Measured: 24 discs of 90 vertices crash the solver, 91 or 89 do not.</summary>
    internal static List<ItemType> WithExtraVertices(IReadOnlyList<ItemType> items, int attempt)
    {
        var result = new List<ItemType>(items.Count);
        foreach (var item in items)
        {
            var shapes = ClassifyDepth(item.Rings);
            if (shapes.Count == 0) { result.Add(item); continue; }
            var rings = new List<List<Point2D>>();
            foreach (var (outer, holes, _, _) in shapes)
            {
                var others = new List<List<Point2D>>(holes);
                foreach (var (other, _, _, _) in shapes) if (!ReferenceEquals(other, outer)) others.Add(other);
                rings.Add(ExtraVertices(outer, others, 1, RetryBumpMm[Math.Clamp(attempt, 1, RetryBumpMm.Length) - 1]) ?? outer);
                rings.AddRange(holes);
            }
            result.Add(item with { Rings = rings });
        }
        return result;
    }

    /// <summary>A counter-clockwise ring with <paramref name="count"/> more vertices pushed out of its longest suitable edge; null when no
    /// edge is suitable (all too short, or a new edge would touch another edge). The outward bump is <paramref name="bumpMm"/>, at most 15 % of the edge.</summary>
    internal static List<Point2D>? ExtraVertices(List<Point2D> ring, List<List<Point2D>> others, int count, double bumpMm)
    {
        int n = ring.Count;
        if (n < 3 || count < 1) return null;
        foreach (int i in Enumerable.Range(0, n).OrderByDescending(k => Dist(ring[k], ring[(k + 1) % n])).Take(8))
        {
            var a = ring[i];
            var b = ring[(i + 1) % n];
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.2) return null; // the remaining edges are not longer
            double h = Math.Min(bumpMm, 0.15 * len), nx = dy / len, ny = -dx / len; // outward normal of a counter-clockwise ring
            var added = new List<Point2D>();
            for (int k = 1; k <= count; k++)
            {
                double t = k / (double)(count + 1);
                added.Add(new Point2D { X = a.X + dx * t + nx * h, Y = a.Y + dy * t + ny * h });
            }
            var chain = new List<Point2D> { a };
            chain.AddRange(added);
            chain.Add(b);
            bool clear = true;
            for (int c = 0; c + 1 < chain.Count && clear; c++)
            {
                for (int e = 0; e < n && clear; e++)
                    if (e != i && Touch(chain[c], chain[c + 1], ring[e], ring[(e + 1) % n])) clear = false;
                foreach (var other in others)
                    for (int e = 0; e < other.Count && clear; e++)
                        if (Touch(chain[c], chain[c + 1], other[e], other[(e + 1) % other.Count])) clear = false;
            }
            if (!clear) continue;
            var changed = new List<Point2D>(n + count);
            for (int k = 0; k < n; k++)
            {
                changed.Add(ring[k]);
                if (k == i) changed.AddRange(added);
            }
            return changed;
        }
        return null;
    }

    private static double Dist(Point2D p, Point2D q) => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y));

    private static bool Same(Point2D p, Point2D q) => Math.Abs(p.X - q.X) < 1e-9 && Math.Abs(p.Y - q.Y) < 1e-9;

    private static bool InBox(Point2D a, Point2D b, Point2D p) =>
        p.X >= Math.Min(a.X, b.X) - 1e-9 && p.X <= Math.Max(a.X, b.X) + 1e-9 && p.Y >= Math.Min(a.Y, b.Y) - 1e-9 && p.Y <= Math.Max(a.Y, b.Y) + 1e-9;

    /// <summary>Segments p1-p2 and q1-q2 cross or touch. Meeting at one common end point is not a touch (the new edges meet the ring's
    /// neighbouring edges there), unless the two run along the same line from that point.</summary>
    private static bool Touch(Point2D p1, Point2D p2, Point2D q1, Point2D q2)
    {
        static double Side(Point2D a, Point2D b, Point2D c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        double d1 = Side(p1, p2, q1), d2 = Side(p1, p2, q2), d3 = Side(q1, q2, p1), d4 = Side(q1, q2, p2);
        const double eps = 1e-9;
        if (Same(p1, q1) || Same(p1, q2) || Same(p2, q1) || Same(p2, q2))
        {
            if (Math.Abs(d1) > eps || Math.Abs(d2) > eps) return false;
            // Collinear and sharing an end point: blocked only when they run the same way from it (overlap).
            var s = Same(p1, q1) || Same(p1, q2) ? p1 : p2;
            var u = Same(s, p1) ? p2 : p1;
            var v = Same(s, q1) ? q2 : q1;
            return (u.X - s.X) * (v.X - s.X) + (u.Y - s.Y) * (v.Y - s.Y) > 0;
        }
        if (((d1 > eps && d2 < -eps) || (d1 < -eps && d2 > eps)) && ((d3 > eps && d4 < -eps) || (d3 < -eps && d4 > eps))) return true;
        return Math.Abs(d1) <= eps && InBox(p1, p2, q1) || Math.Abs(d2) <= eps && InBox(p1, p2, q2)
            || Math.Abs(d3) <= eps && InBox(q1, q2, p1) || Math.Abs(d4) <= eps && InBox(q1, q2, p2);
    }

    /// <summary>One solver run. Returns the result, or no result and the index of the item whose outline the solver refused.
    /// Any other engine failure is reported as <see cref="NestSkipReason.EngineError"/> for this group's parts.
    /// <paramref name="report"/> (optional) gets every accepted layout and status-only idle messages.
    /// The run ends at <see cref="SolverJob.Limit"/> (at <see cref="SolverJob.NoLayoutLimit"/> while it has no layout); a
    /// solver that is then still running (its own limit ended a little
    /// earlier and it is writing its result) may finish within <see cref="CertificateGraceSeconds"/>. Stop and cancel end
    /// the run at once.</summary>
    private async Task<(GroupResult? Result, int Refused, bool Hole)> RunSolverOnceAsync(
        List<ItemType> items, List<ItemType> solverItems, (double Width, double Height, string Name)[] opts, NestRules rules, SolverJob job,
        double outlineTol, Action<List<NestSheet>, string?>? report, RunContext ctx, CancellationToken stop, CancellationToken cancel)
    {
        int instances = items.Sum(i => i.Part.Quantity);
        double limit = job.Limit, patience = job.Patience;
        // The run's deadline: the no-layout limit until the first layout is accepted, then the limit itself.
        double noLayoutLimit = Math.Min(limit, job.NoLayoutLimit), deadline = noLayoutLimit;
        // Jüri 02.11 (B): the group's main search may wait for its first layout beyond both, up to what the job budget leaves; the solver's own
        // limit follows (it would otherwise end its search at the normal limit). A first layout brings the normal limit back.
        bool waiting = job.FirstLayoutWait > noLayoutLimit;
        if (waiting) deadline = job.FirstLayoutWait;
        bool waitSaid = false, firstSeen = false;
        double softLimit = job.SoftLimit;
        double areaBound = SheetAreaLowerBound(items, opts, rules.Margin);
        double ownArea = items.Sum(i => i.Part.Quantity * OwnAreaLowerBound(i.BoundRings));
        int run = ctx.NextRun();
        string work = Path.Combine(WorkRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        List<NestSheet> best = new();
        List<NestViolation> bestRemoved = new();
        Dictionary<string, int> bestRemovedById = new();
        var certificate = new CertificateReader(Path.Combine(work, "solution.json"), items, opts, rules);
        var clock = Stopwatch.StartNew();
        double improvedAt = 0, firstLayoutAt = -1;
        int shownIdle = 0, shownWait = 0;
        string commandLine = string.Empty, errorTail = string.Empty, outputTail = string.Empty;

        // The solver rewrites one certificate file, so this always reads the newest one; certificates written while
        // the previous one was validated are never processed. Validation stops on the given token; a stopped check
        // leaves the certificate unread, so it is checked again at the end.
        void TryAccept(CancellationToken ct, bool final = false)
        {
            if (certificate.TryRead(ct, final) is not { } layout) return;
            var sheets = Arrange(layout.Sheets, rules.EffectiveGap);
            if (best.Count == 0 && sheets.Count > 0 || Better(ScoreOf(sheets, rules.EffectiveGap), ScoreOf(best, rules.EffectiveGap), 0))
            {
                best = sheets; bestRemoved = layout.Removed; bestRemovedById = layout.RemovedById;
                improvedAt = clock.Elapsed.TotalSeconds; shownIdle = 0;
                if (firstLayoutAt < 0) firstLayoutAt = improvedAt;
                report?.Invoke(best, null);
            }
        }

        // A nearly empty last sheet whose parts would fit into the others (one sheet size only).
        bool MaySaveSheet()
        {
            if (job.Objective == KnapsackObjective || opts.Length != 1 || best.Sum(s => s.ProducedPartCount) != instances) return false;
            int n = best.Sum(s => Math.Max(1, s.RepeatCount));
            var o = opts[0];
            double usable = (o.Width - 2 * rules.Margin) * (o.Height - 2 * rules.Margin);
            return n >= 2 && ScoreOf(best, rules.EffectiveGap).Tail <= SaveSheetTail * o.Width * o.Height && ownArea <= SaveSheetFill * (n - 1) * usable;
        }

        // Nothing better can come: knapsack reached its target or stopped improving; bin packing reached the least sheet
        // area its parts allow; with leftovers the last sheet then also reached its bound or stopped shrinking.
        bool Finished(double now, double idle)
        {
            if (job.Objective == KnapsackObjective)
                return best.Sum(s => s.ProducedPartCount) >= job.Target || idle >= Math.Max(1, 0.5 * now);
            if (best.Sum(s => s.ProducedPartCount) != instances) return false;
            if (job.TargetArea > 0 && SheetArea(best) > areaBound + 1e-6)
            {
                // 2.7.27, save-sheet search: one sheet less reached – done once the last sheet stops shrinking for a moment;
                // not reached – give up once the layout has stopped improving.
                if (SheetArea(best) <= job.TargetArea + 1e-6)
                    return !job.Leftovers || idle >= Math.Max(TailPatienceSeconds, Math.Min(5, 0.1 * now));
                return job.GiveUpSeconds > 0 && now >= job.GiveUpAfter && idle >= Math.Max(job.GiveUpSeconds, 0.5 * Math.Max(0, firstLayoutAt));
            }
            if (SheetArea(best) > areaBound + 1e-6) return false;
            if (!job.Leftovers) return true;
            var score = ScoreOf(best, rules.EffectiveGap);
            return score.Tail <= TailLowerBound(items, best.Sum(s => Math.Max(1, s.RepeatCount)), opts, rules) + 1e-6
                || idle >= Math.Max(TailPatienceSeconds, 0.25 * now);
        }

        try
        {
            string input = Path.Combine(work, "input.json");
            // Jüri 02.11 (A): simplified outlines (outlineTol > 0) keep gap + 2·tol between them and margin + tol to the sheet edge: the real outlines then
            // keep the gap and the margin. Review 02.11: + the arc chord error too (ArcChordMm), so also the drawn arcs keep them.
            double comp = outlineTol > 0 ? outlineTol + ArcChordMm : 0;
            string json = BuildInstanceJson(solverItems, opts, rules.EffectiveGap + 2 * comp, rules.Margin + comp, job.BinCopies, job.Objective);
            await File.WriteAllTextAsync(input, json, cancel).ConfigureAwait(false);
            if (stop.IsCancellationRequested)
                return (new(best, bestRemoved, Unplaced(items.Select(i => i.Part), best, bestRemovedById, true, true).ToList(), true)
                    { Issue = RunIssue.UserStop(false) }, -1, false);
            var start = new ProcessStartInfo(_exePath!)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            // Keep time inside the budget for the solver to write its last solution and for reading and checking it.
            // (Review 02.11: the certificate holds the outlines the solver got – the simplified ones: 8.8 MB, not 29.3 MB, for 143 gears.)
            double certificateBytes = EstimatedCertificateBytes(solverItems);
            double solverSpan = Math.Max(limit, deadline);
            double solverLimit = Math.Max(0.5, solverSpan - CertificateReserveSeconds(solverSpan, certificateBytes));
            var arguments = new List<string> { "-i", input, "-c", certificate.Path, "-t",
                solverLimit.ToString("0.###", CultureInfo.InvariantCulture), "-v", "0" };
            if (job.Objective == SeveralSizesObjective && SeveralSizes == SeveralSizesSearch.TreeSearchAndKnapsack)
                arguments.AddRange(job.KnapsackOnly ? KnapsackArguments : TreeSearchAndKnapsackArguments);
            if (job.Arguments != null) arguments.AddRange(job.Arguments);
            long memoryLimit = ctx.MemoryLimitBytes, ownMemoryLimit = 0;
            if (PassMemoryLimitToSolver && memoryLimit > 0 && instances >= OwnMemoryLimitCopies && job.Objective != KnapsackObjective)
            {
                ownMemoryLimit = (long)(SolverOwnMemoryShare * memoryLimit);
                arguments.Add("--memory-limit");
                arguments.Add((ownMemoryLimit / Mb).ToString(CultureInfo.InvariantCulture));
            }
            foreach (var arg in arguments) start.ArgumentList.Add(arg);
            commandLine = "\"" + _exePath + "\" " + string.Join(' ', arguments.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a));
            using var process = StartSolverProcess(start);
            clock.Restart();
            int pid = ProcessId(process);
            string limits = ApplyProcessLimits(process, ctx.Priority, ctx.AffinityMask);
            // Job object: the solver ends when this process ends for any reason, and cannot pass the hard memory cap.
            using var guard = ProcessGuard.Attach(process, memoryLimit > 0 ? memoryLimit + memoryLimit / 4 + 64 * Mb : 0);
            using var memory = new MemoryWatch(pid, memoryLimit, MemoryCheckInterval);
            ctx.Say($"solver run {run} start: kind={job.Kind} pid={pid} work={work} {guard.Note}{limits} cmd={commandLine}");
            ctx.Say(FormattableString.Invariant($"solver run {run} input: objective={job.Objective} types={items.Count} copies={instances} ")
                + FormattableString.Invariant($"rings={solverItems.Sum(i => i.Rings.Count)} vertices={(outlineTol > 0 ? items.Sum(i => i.Rings.Sum(r => r.Count)) + "→" : string.Empty)}{solverItems.Sum(i => i.Rings.Sum(r => r.Count))} ")
                + (outlineTol > 0 ? FormattableString.Invariant($"simplified_tol={outlineTol:0.###} solver_spacing={rules.EffectiveGap + 2 * comp:0.###} solver_margin={rules.Margin + comp:0.###} ") : string.Empty)
                + FormattableString.Invariant($"holes_dropped={items.Sum(i => i.HolesDropped)} vertices_dropped={items.Sum(i => i.VerticesDropped)} ")
                + OrientationNote(items, solverItems)
                + FormattableString.Invariant($"bins={opts.Length}x{job.BinCopies} input_bytes={Encoding.UTF8.GetByteCount(json)} limit={limit:0.###}s solver_limit={solverLimit:0.###}s ")
                + (noLayoutLimit < limit ? FormattableString.Invariant($"no_layout_limit={noLayoutLimit:0.###}s ") : string.Empty)
                + (waiting ? FormattableString.Invariant($"first_layout_wait={deadline:0.###}s ") : string.Empty)
                + FormattableString.Invariant($"memory_limit={MbOf(memoryLimit)}MB certificate_estimate={certificateBytes / 1e6:0.#}MB"));
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            var exited = process.WaitForExitAsync();
            // Stop, cancel and the hard deadline (safety net if the solver overruns) also interrupt a running check.
            using var search = CancellationTokenSource.CreateLinkedTokenSource(stop, cancel);
            search.CancelAfter(TimeSpan.FromSeconds(deadline));
            var end = SolverEnd.Exited;
            bool selfExit, idleEnd = false;
            // Heartbeat: the request's interval, else the service's; 0 = none.
            double beatSeconds = ctx.HeartbeatSeconds ?? HeartbeatInterval.TotalSeconds;
            double nextBeat = beatSeconds > 0 ? beatSeconds : double.PositiveInfinity;
            SolverEnd Interrupted() => stop.IsCancellationRequested ? SolverEnd.Stop : SolverEnd.Deadline;
            // Cancel: the job is abandoned, the solver ended at once.
            void Abandon()
            {
                Kill(process);
                ctx.Say(FormattableString.Invariant($"solver run {run} end: kind={job.Kind} ended=killed(cancel) elapsed={clock.Elapsed.TotalSeconds:0.0}s peak_memory={memory.Peak / Mb}MB"));
                cancel.ThrowIfCancellationRequested();
            }
            void Beat()
            {
                double now = clock.Elapsed.TotalSeconds;
                if (now < nextBeat) return;
                nextBeat = now + beatSeconds;
                SystemMemory.TryPhysical(out _, out long free);
                ctx.Say(FormattableString.Invariant($"solver run {run} heartbeat: elapsed={now:0.0}s alive={!exited.IsCompleted} memory={memory.Current / Mb}MB ")
                    + FormattableString.Invariant($"peak={memory.Peak / Mb}MB certificate={certificate.Length}B state={certificate.State} ")
                    + FormattableString.Invariant($"layout={best.Sum(s => Math.Max(1, s.RepeatCount))} sheets {best.Sum(s => s.ProducedPartCount)}/{instances} parts ")
                    + FormattableString.Invariant($"app_memory={Environment.WorkingSet / Mb}MB free_memory={free / Mb}MB"));
            }
            try
            {
                while (!exited.IsCompleted)
                {
                    await Task.WhenAny(exited, Task.Delay(PollInterval, search.Token)).ConfigureAwait(false);
                    if (cancel.IsCancellationRequested) Abandon();
                    if (memory.Exceeded) break;
                    if (search.IsCancellationRequested) { end = Interrupted(); break; }
                    try { TryAccept(search.Token); }
                    catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { end = Interrupted(); break; }
                    if (!firstSeen && best.Count > 0 && !search.IsCancellationRequested)
                    {
                        // The first layout: from now on the run may go on to its limit (the stretch, to save the last sheet). Review 02.11 (M4): a first
                        // layout after the limit, while waiting for it on the job budget, gets a window to improve it from what the job budget still has
                        // (the later groups' reserve is already out of FirstLayoutWait): at least the patience, else min(30 s, a quarter of what is left).
                        // (Before, the run ended at once, and "Täpsem nesting" returned an unimproved first layout that seldom beat the quick one.)
                        firstSeen = true;
                        double at = clock.Elapsed.TotalSeconds, until = limit;
                        if (waiting && at >= limit)
                        {
                            double left = Math.Max(0, job.FirstLayoutWait - at);
                            double window = Math.Min(left, Math.Max(Math.Max(patience, TailPatienceSeconds), Math.Min(LateLayoutWindowMaxSeconds, LateLayoutWindowShare * left)));
                            until = at + window;
                            softLimit = until + Math.Min(5, 0.1 * until);
                            ctx.Say(FormattableString.Invariant($"solver run {run} late first layout at {at:0.0} s: improvement window {window:0.#} s (job budget left {left:0.#} s)"));
                        }
                        if (deadline != until)
                        {
                            deadline = until;
                            search.CancelAfter(TimeSpan.FromSeconds(Math.Max(0.001, until - at)));
                        }
                    }
                    Beat();
                    if (search.IsCancellationRequested) { end = Interrupted(); break; } // e.g. Stop pressed on seeing this layout
                    if (best.Count == 0)
                    {
                        // A run started while a layout is shown: about once a second the caller may say again how long nothing has
                        // improved (the text is the caller's; this layout is empty).
                        int waited = (int)clock.Elapsed.TotalSeconds;
                        if (job.StatusBeforeLayout && report != null && waited > shownWait) { shownWait = waited; report(best, "otsin"); }
                        // Jüri 02.11 (B): past the normal limit without a layout the run waits on for its first one; the page says so once a second.
                        else if (waiting && clock.Elapsed.TotalSeconds >= noLayoutLimit)
                        {
                            if (!waitSaid)
                            {
                                waitSaid = true;
                                ctx.Say(FormattableString.Invariant($"solver run {run} no layout by {noLayoutLimit:0.###} s: waiting for the first layout up to {deadline:0.###} s of the job budget (automatic time), elapsed={clock.Elapsed.TotalSeconds:0.0}s"));
                            }
                            if (report != null && waited > shownWait)
                            {
                                shownWait = waited;
                                report(best, FormattableString.Invariant($"otsin esimest paigutust… {waited} s (kuni {deadline:0} s)"));
                            }
                        }
                        continue;
                    }
                    double now = clock.Elapsed.TotalSeconds, idle = now - improvedAt;
                    if (Finished(now, idle)) { end = SolverEnd.Done; break; }
                    bool maySave = MaySaveSheet();
                    // Like the solver's own limit, the normal end keeps time for reading and checking the last layout.
                    if (now >= softLimit - Math.Min(5, 0.1 * softLimit) && !maySave) { end = SolverEnd.Done; break; }
                    if (patience > 0 && idle >= Math.Max(patience, 0.5 * now) * (maySave ? 2 : 1))
                    {
                        report?.Invoke(best, $"paranemist pole {idle:0} s, lõpetan");
                        end = SolverEnd.Done;
                        idleEnd = true;
                        break;
                    }
                    if (report != null && idle >= 2 && (int)idle != shownIdle)
                    {
                        shownIdle = (int)idle;
                        report(best, $"paranemist pole {shownIdle} s");
                    }
                }
                // The deadline passed and the solver is still running: its own limit ended a little earlier and it is
                // ending its search or writing its result (with several sheet sizes the first layout only appears then,
                // and a large certificate takes seconds to write). Ending it now would lose that layout, so it may
                // finish: the wait lasts while the solver is alive and its certificate is missing or still changing. (A
                // certificate that is read and has not changed since is all the solver has had to say since its limit.)
                // A run ended at its no-layout deadline, before the solver's own (stretched) limit, has a solver that is still
                // searching, not finishing: it is waited for only while a certificate is being written (a first layout).
                bool early = end == SolverEnd.Deadline && (deadline < limit || waiting && best.Count == 0);
                if (early)
                    ctx.Say(deadline < limit
                        ? FormattableString.Invariant($"solver run {run} deadline: no layout by {deadline:0.###} s (the limit {limit:0.###} s is only for saving a layout's last sheet), certificate={certificate.Length}B state={certificate.State}")
                        : FormattableString.Invariant($"solver run {run} deadline: no layout by {deadline:0.###} s, waited on the job budget beyond the normal {noLayoutLimit:0.###} s, certificate={certificate.Length}B state={certificate.State}"));
                // (Jüri 02.11: a run that waited for its first layout has a solver whose own limit is far away – with a layout it is not finishing
                // anything, so it is not waited for.)
                if (end == SolverEnd.Deadline && !exited.IsCompleted && !memory.Exceeded && certificate.State != CertificateState.Read
                    && (!early || certificate.HasContent) && !(waiting && best.Count > 0))
                {
                    double grace = CertificateGraceSeconds(certificateBytes);
                    ctx.Say(FormattableString.Invariant($"solver run {run} deadline: elapsed={clock.Elapsed.TotalSeconds:0.0}s solver still running, certificate={certificate.Length}B state={certificate.State}; waiting up to {grace:0} s for its result"));
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop, cancel);
                    wait.CancelAfter(TimeSpan.FromSeconds(grace));
                    while (!exited.IsCompleted && !wait.IsCancellationRequested && !memory.Exceeded)
                    {
                        await Task.WhenAny(exited, Task.Delay(PollInterval, wait.Token)).ConfigureAwait(false);
                        if (cancel.IsCancellationRequested) Abandon();
                        if (wait.IsCancellationRequested || memory.Exceeded) break;
                        try { TryAccept(wait.Token); }
                        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { break; }
                        Beat();
                        // A complete certificate that has stopped changing is the solver's answer; a later rewrite repeats it.
                        if (certificate.State == CertificateState.Read) break;
                    }
                    if (stop.IsCancellationRequested) end = SolverEnd.Stop;
                }
            }
            finally
            {
                selfExit = exited.IsCompleted && !memory.Exceeded;
                Kill(process);
            }
            try { await exited.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch (TimeoutException) { }
            if (memory.Exceeded) end = SolverEnd.Memory;
            // The newest certificate is the best layout the solver found; the returned layout is always fully checked.
            TryAccept(cancel, final: true);
            string error = await TextAsync(stderr).ConfigureAwait(false), output = await TextAsync(stdout).ConfigureAwait(false);
            errorTail = Tail(error, 2000);
            outputTail = Tail(output, 2000);
            bool hasExited = HasExited(process);
            int? exitCode = selfExit && hasExited ? process.ExitCode : null;
            double elapsed = clock.Elapsed.TotalSeconds;
            long peak = memory.Peak;
            string memoryWhy = memory.Why;

            // Diagnostics line of the run's end, and the evidence of a failed run.
            void Finish(RunIssue? issue, bool keepEvidence, string? note = null)
            {
                string ended = end switch
                {
                    SolverEnd.Exited => "exited", SolverEnd.Done => "killed(done)", SolverEnd.Stop => "killed(stop)",
                    SolverEnd.Memory => "killed(memory)", _ => selfExit ? "exited(after deadline)" : "killed(deadline)"
                };
                // A run this service ended itself (done, deadline, Stop, memory limit) has no exit code of its own: Kill leaves -1, and
                // "exit=-1/0xFFFFFFFF" made every normal run look like a crash in app.log. Only a solver that ended by itself has a code.
                string exit = exitCode is { } own ? ExitCodeText(own).Replace(" = ", "/", StringComparison.Ordinal) : hasExited ? "killed" : "running";
                string summary = FormattableString.Invariant($"solver run {run} end: kind={job.Kind} ended={ended} exit={exit} ")
                    + FormattableString.Invariant($"elapsed={elapsed:0.0}s first_layout={(firstLayoutAt < 0 ? "none" : firstLayoutAt.ToString("0.0", CultureInfo.InvariantCulture) + "s")} ")
                    + FormattableString.Invariant($"layout={best.Sum(s => Math.Max(1, s.RepeatCount))} sheets {best.Sum(s => s.ProducedPartCount)}/{instances} parts peak_memory={peak / Mb}MB ")
                    + FormattableString.Invariant($"certificate={certificate.Length}B state={certificate.State} reason={issue?.Reason ?? NestEndReason.None}")
                    + (note == null ? string.Empty : " " + note)
                    + (errorTail.Length > 0 ? $" stderr=\"{OneLine(errorTail)}\"" : string.Empty);
                ctx.Say(summary);
                if (keepEvidence) SaveEvidence(ctx, run, work, commandLine, summary, errorTail, outputTail);
            }

            // Ended by this service at the limit, or by the solver itself a little below it (its own --memory-limit).
            var memoryIssue = new RunIssue(NestEndReason.MemoryLimit, memoryWhy.Length > 0
                ? $"Nesting-mootor peatati mälupiirangu tõttu ({memoryWhy})."
                : FormattableString.Invariant($"Nesting-mootor lõpetas töö mälupiiri lähedal (kasutas {peak / Mb} MB, piir {MbOf(memoryLimit)} MB)."));
            const string memoryMessage = "nesting-mootor peatati mälupiirangu tõttu";
            // The solver ran out of memory itself ("bad allocation", exit code 1): the same memory problem for the user, so the same
            // reason (memory advice; one set is tried as the way out). The exit code and the engine's own text stay with the issue
            // (and in the end line above), the user's sentence does not repeat them.
            RunIssue EngineOutOfMemory(int code) => new(NestEndReason.MemoryLimit,
                FormattableString.Invariant($"Nesting-mootoril sai mälu otsa (kasutas {peak / Mb} MB, piir {MbOf(memoryLimit)} MB)."), code, errorTail);
            const string outOfMemoryMessage = "nesting-mootoril sai mälu otsa";

            if (selfExit && exitCode is { } code && code != 0 && best.Count == 0)
            {
                var refused = RefusedShape.Match(error);
                if (refused.Success && int.TryParse(refused.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id < items.Count)
                {
                    Finish(null, false, $"refused_item={id}");
                    return (null, id, refused.Groups[2].Success);
                }
                // Any other failure costs this material group only; the other groups are still nested. A solver that
                // dies right at its memory cap ran out of memory.
                string first = error.Trim().Split('\n')[0].Trim();
                bool engineOutOfMemory = RanOutOfMemory(code, error);
                bool outOfMemory = memoryLimit > 0 && peak >= 0.9 * memoryLimit;
                var failure = engineOutOfMemory ? EngineOutOfMemory(code) : outOfMemory ? memoryIssue : new RunIssue(NestEndReason.EngineExit,
                    $"Nesting-mootor lõpetas veaga (kood {ExitCodeText(code)})" + (first.Length > 0 ? ": " + Trim(first, 240) : "."), code, errorTail);
                string why = engineOutOfMemory ? outOfMemoryMessage : outOfMemory ? memoryMessage
                    : $"nesting-mootor lõpetas veaga ({ExitCodeText(code)})" + (first.Length > 0 ? ": " + Trim(first, 240) : string.Empty);
                Finish(failure, true);
                return (new(new(), new(), items.Select(i => new NestSkippedPart(i.Part, i.Part.Quantity, NestSkipReason.EngineError, why)).ToList(), false)
                    { Issue = failure }, -1, false);
            }

            // Why parts are missing, when they are: the first reason that applies.
            bool stopped = end is SolverEnd.Deadline or SolverEnd.Stop;
            bool any = best.Count > 0;
            RunIssue? found = null;
            var skipReason = NestSkipReason.NotPlaced;
            string skipMessage = "mootor ei leidnud kohta";
            if (Unplaced(items.Select(i => i.Part), best, bestRemovedById, skipReason, skipMessage).Any())
            {
                // The solver's own memory limit ends its search early, in order (exit code 0). It was reached when the
                // solver's memory got that far (it checks about once a second; this service measures four times a second).
                bool ownMemoryStop = selfExit && ownMemoryLimit > 0 && peak >= 0.9 * ownMemoryLimit;
                if (end == SolverEnd.Memory || ownMemoryStop)
                    (found, skipReason, skipMessage) = (memoryIssue, NestSkipReason.EngineError, memoryMessage);
                else if (selfExit && exitCode is { } failed && failed != 0)
                    (found, skipReason, skipMessage) = RanOutOfMemory(failed, error)
                        ? (EngineOutOfMemory(failed), NestSkipReason.EngineError, outOfMemoryMessage)
                        : (new RunIssue(NestEndReason.EngineExit, $"Nesting-mootor lõpetas veaga (kood {ExitCodeText(failed)}) enne, kui kõik detailid olid paigutatud.", failed, errorTail),
                            NestSkipReason.EngineError, $"nesting-mootor lõpetas veaga ({ExitCodeText(failed)})");
                else if (end == SolverEnd.Stop)
                    (found, skipReason, skipMessage) = (RunIssue.UserStop(any), NestSkipReason.TimeBudget, "arvutus peatati enne paigutamist");
                else if (!any && certificate.State == CertificateState.Unreadable)
                    (found, skipReason, skipMessage) = (new RunIssue(NestEndReason.CertificateUnreadable, $"Nesting-mootori tulemust ei saanud lugeda ({certificate.Problem}).", exitCode, errorTail),
                        NestSkipReason.EngineError, "nesting-mootori tulemust ei saanud lugeda");
                else if (end == SolverEnd.Deadline)
                    (found, skipReason, skipMessage) = (RunIssue.TimeLimit(any), NestSkipReason.TimeBudget, "ajalimiit sai täis enne paigutamist");
                else if (selfExit && !any && elapsed >= 0.9 * solverLimit)
                {
                    // The solver used its whole time and ended in order without any layout.
                    (found, skipReason, skipMessage) = (RunIssue.TimeLimit(false), NestSkipReason.TimeBudget, "ajalimiit sai täis enne paigutamist");
                    stopped = true;
                }
                else if (selfExit && !any && job.Main)
                    // (A variant's probe that ends at once without a layout is an answer, e.g. a part too long for that sheet size.)
                    found = new RunIssue(NestEndReason.EngineExit, FormattableString.Invariant($"Nesting-mootor lõpetas töö paigutust andmata (kood {exitCode ?? 0})."), exitCode, errorTail);
            }
            bool failedRun = found is { Reason: NestEndReason.MemoryLimit or NestEndReason.EngineExit or NestEndReason.CertificateUnreadable }
                || !any && job.Main && end != SolverEnd.Stop;
            Finish(found, failedRun);
            return (new(best, bestRemoved, Unplaced(items.Select(i => i.Part), best, bestRemovedById, skipReason, skipMessage).ToList(), stopped)
                { Issue = found, IdleEnd = idleEnd }, -1, false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string summary = $"solver run {run} end: kind={job.Kind} exception {ex.GetType().Name}: {OneLine(ex.Message)}";
            ctx.Say(summary);
            SaveEvidence(ctx, run, work, commandLine, summary, errorTail, outputTail);
            throw;
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>An exit code for the status line and the logs, the same in every culture (the current one may write a
    /// minus as U+2212): a crash code (an NTSTATUS such as 0xC00000FD, stack overflow) also in hex, as Windows and its
    /// event log write it, so it can be recognised and searched for.</summary>
    internal static string ExitCodeText(int code) => code is >= 0 and < 256
        ? code.ToString(CultureInfo.InvariantCulture)
        : FormattableString.Invariant($"{code} = 0x{code:X8}");

    /// <summary>Windows' own "no memory" status (STATUS_NO_MEMORY, 0xC0000017) as an exit code.</summary>
    private const int StatusNoMemory = unchecked((int)0xC0000017);

    /// <summary>Whether a solver that ended by itself with <paramref name="exitCode"/> ran out of memory: its C++ runtime says
    /// "bad allocation" (std::bad_alloc, exit code 1: "Error: bad allocation") on its stderr, or Windows ended it with
    /// STATUS_NO_MEMORY. That is a memory problem like the limit this service enforces, so it is reported as such.</summary>
    internal static bool RanOutOfMemory(int exitCode, string? stderr)
        => exitCode == StatusNoMemory
           || stderr != null && (stderr.Contains("bad allocation", StringComparison.OrdinalIgnoreCase)
                                 || stderr.Contains("bad_alloc", StringComparison.OrdinalIgnoreCase));

    private static int ProcessId(Process process)
    {
        try { return process.Id; } catch (InvalidOperationException) { return 0; }
    }

    /// <summary>Priority and processor affinity for a solver that has just started; best effort (the solver may have ended
    /// already, the mask may name processors this PC does not have). Returns what was set, for the diagnostics line.</summary>
    private static string ApplyProcessLimits(Process process, ProcessPriorityClass? priority, long affinityMask)
    {
        var note = new StringBuilder();
        if (priority is { } wanted)
        {
            try { process.PriorityClass = wanted; note.Append(" priority=").Append(wanted); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or PlatformNotSupportedException)
            { note.Append(" priority=failed(").Append(ex.GetType().Name).Append(')'); }
        }
        if (affinityMask != 0)
        {
            try
            {
                if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
                {
                    process.ProcessorAffinity = (IntPtr)affinityMask;
                    note.Append(FormattableString.Invariant($" affinity=0x{affinityMask:X}"));
                }
                else note.Append(" affinity=unsupported");
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or PlatformNotSupportedException)
            { note.Append(" affinity=failed(").Append(ex.GetType().Name).Append(')'); }
        }
        return note.ToString();
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; } catch (InvalidOperationException) { return true; } catch (Win32Exception) { return false; }
    }

    /// <summary>Everything a redirected stream gave, once the process has ended; empty if the pipe does not close in time.</summary>
    private static async Task<string> TextAsync(Task<string> pipe)
    {
        try { return await pipe.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            // Still reading (the process could not be ended): its later failure must not surface as an unobserved exception.
            _ = pipe.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return string.Empty;
        }
        catch (IOException) { return string.Empty; }
        catch (ObjectDisposedException) { return string.Empty; }
    }

    private static string Tail(string text, int max)
    {
        text = text.Trim();
        return text.Length > max ? text[^max..] : text;
    }

    /// <summary>Keeps what is needed to repeat a failed solver run: its input, how it ended, and its small certificate.</summary>
    private static void SaveEvidence(RunContext ctx, int run, string work, string commandLine, string summary, string errorTail, string outputTail)
    {
        if (ctx.FailedRunDir == null || !ctx.TakeEvidenceSlot()) return;
        try
        {
            string dir = Path.Combine(ctx.FailedRunDir, FormattableString.Invariant($"run{run:00}"));
            Directory.CreateDirectory(dir);
            string input = Path.Combine(work, "input.json"), certificate = Path.Combine(work, "solution.json");
            if (File.Exists(input)) File.Copy(input, Path.Combine(dir, "input.json"), true);
            long certificateBytes = File.Exists(certificate) ? new FileInfo(certificate).Length : -1;
            if (certificateBytes >= 0 && certificateBytes <= EvidenceCertificateBytes) File.Copy(certificate, Path.Combine(dir, "solution.json"), true);
            File.WriteAllText(Path.Combine(dir, "run.txt"), string.Join(Environment.NewLine,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                summary,
                "command line: " + commandLine,
                "certificate: " + (certificateBytes < 0 ? "missing" : certificateBytes + " bytes" + (certificateBytes > EvidenceCertificateBytes ? " (not copied)" : string.Empty)),
                "--- stderr (last lines) ---", errorTail,
                "--- stdout (last lines) ---", outputTail) + Environment.NewLine);
            ctx.Say($"solver run {run} evidence: {dir}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            ctx.Say($"solver run {run} evidence not saved: {OneLine(ex.Message)}");
        }
    }

    /// <summary><see cref="NestValidator.RemoveInvalid"/> plus the produced quantity each removal costs, by part id
    /// (a part removed from a repeated sheet is missing once per repeat).</summary>
    private static (List<NestViolation> Removed, Dictionary<string, int> RemovedById) RemoveInvalid(
        List<NestSheet> sheets, NestRules rules, CancellationToken ct)
    {
        var repeat = new Dictionary<PlacedPart, int>(ReferenceEqualityComparer.Instance);
        foreach (var sheet in sheets)
            foreach (var pp in sheet.PlacedParts) repeat[pp] = Math.Max(1, sheet.RepeatCount);
        var removed = NestValidator.RemoveInvalid(sheets, rules, ct);
        return (removed, removed.GroupBy(v => v.Part.Part.Id)
            .ToDictionary(g => g.Key, g => g.Sum(v => repeat.GetValueOrDefault(v.Part, 1))));
    }

    internal sealed record CheckedLayout(List<NestSheet> Sheets, List<NestViolation> Removed, Dictionary<string, int> RemovedById);

    /// <summary>What the certificate file looked like at the last poll.</summary>
    internal enum CertificateState
    {
        /// <summary>No file yet.</summary>
        Absent,
        /// <summary>Empty, or the "null" the solver writes before its first solution.</summary>
        Placeholder,
        /// <summary>Its size or time differs from the previous poll: the solver is writing it.</summary>
        Changing,
        /// <summary>It has stopped changing but is not a complete certificate, or could not be read.</summary>
        Unreadable,
        /// <summary>This version has been read and checked.</summary>
        Read
    }

    /// <summary>Reads and checks the certificate the solver keeps rewriting, once per written version. The file is read as
    /// a stream (it can be hundreds of megabytes) and only when it exists, holds more than the solver's "null" placeholder
    /// and has stopped changing: a large one (the solver takes seconds to write it) since the previous call, a small one
    /// for a moment. The last call of a run (<c>final</c>) reads whatever is there.
    /// A read or check stopped by the token does not count, so the next call checks the same version again.</summary>
    internal sealed class CertificateReader(string path, List<ItemType> items, (double Width, double Height, string Name)[] opts, NestRules rules)
    {
        /// <summary>A file this small holds no placement: it is empty or the solver's "null".</summary>
        private const int PlaceholderBytes = 16;

        /// <summary>Up to this size a new version is looked at again after <see cref="SettleMilliseconds"/> instead of at
        /// the next poll: the solver writes 10 MB/s or more, so a file that has not grown by then is complete. Waiting a
        /// whole poll for every version would delay the layouts of small jobs, whose solver rewrites the file several
        /// times a second.</summary>
        private const long QuickSettleBytes = 8 * Mb;
        private const int SettleMilliseconds = 40;

        private (long Length, DateTime Stamp) _seen = (-1, DateTime.MinValue), _read = (-1, DateTime.MinValue), _failed = (-1, DateTime.MinValue);

        public string Path => path;

        /// <summary>What the last call found.</summary>
        public CertificateState State { get; private set; } = CertificateState.Absent;

        /// <summary>File size at the last call.</summary>
        public long Length { get; private set; }

        /// <summary>At the last call the file held more than the solver's "null" placeholder (a layout, perhaps still being
        /// written or not yet checked).</summary>
        public bool HasContent => Length >= PlaceholderBytes;

        /// <summary>Why the file is <see cref="CertificateState.Unreadable"/>.</summary>
        public string Problem { get; private set; } = string.Empty;

        /// <summary>Size and time of the file now; null when there is none.</summary>
        private (long Length, DateTime Stamp)? Look()
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Exists) return (file.Length, file.LastWriteTimeUtc);
            }
            catch (IOException) { }
            State = CertificateState.Absent;
            Length = 0;
            return null;
        }

        /// <summary>The newest version with the validator's removals applied, or null when there is no new complete version.</summary>
        /// <param name="final">The solver has ended: read the file without waiting for it to stop changing.</param>
        public CheckedLayout? TryRead(CancellationToken ct, bool final = false)
        {
            if (Look() is not { } now) return null;
            Length = now.Length;
            if (now.Length < PlaceholderBytes) { _seen = now; State = CertificateState.Placeholder; return null; }
            if (now == _read) { State = CertificateState.Read; return null; }
            // First sight of this version: the solver may still be writing it (a large one takes seconds).
            if (!final && now != _seen)
            {
                _seen = now;
                if (now.Length > QuickSettleBytes) { State = CertificateState.Changing; return null; }
                if (ct.WaitHandle.WaitOne(SettleMilliseconds)) ct.ThrowIfCancellationRequested();
                if (Look() is not { } again || again != now)
                {
                    State = CertificateState.Changing;
                    return null;
                }
            }
            _seen = now;
            if (now == _failed) { State = CertificateState.Unreadable; return null; }
            try
            {
                List<NestSheet> sheets;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
                    sheets = ReadCertificate(stream, items, opts, ct);
                var (removed, removedById) = RemoveInvalid(sheets, rules, ct);
                _read = now; // Only a completed check marks the version as read.
                State = CertificateState.Read;
                Problem = string.Empty;
                return new(sheets, removed, removedById);
            }
            catch (IOException) { State = CertificateState.Changing; return null; } // locked for a moment: the next poll reads it
            // A file caught mid-write can be invalid or hold nulls; it is read again when it has changed.
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException
                or IndexOutOfRangeException or ArgumentOutOfRangeException or FormatException)
            {
                _failed = now;
                State = CertificateState.Unreadable;
                Problem = FormattableString.Invariant($"fail on poolik või vigane, {now.Length} baiti");
                return null;
            }
            catch (OutOfMemoryException)
            {
                _failed = now;
                State = CertificateState.Unreadable;
                Problem = FormattableString.Invariant($"lugemiseks ei jätkunud mälu, fail {now.Length / Mb} MB");
                return null;
            }
        }
    }

    /// <summary>Quantities neither placed nor removed by the validator (those are reported in Removed).</summary>
    private static IEnumerable<NestSkippedPart> Unplaced(IEnumerable<Part> parts, IReadOnlyList<NestSheet> sheets,
        Dictionary<string, int> removedById, bool stopped, bool userStopped)
        => stopped
            ? Unplaced(parts, sheets, removedById, NestSkipReason.TimeBudget, userStopped ? "arvutus peatati enne paigutamist" : "ajalimiit sai täis enne paigutamist")
            : Unplaced(parts, sheets, removedById, NestSkipReason.NotPlaced, "mootor ei leidnud kohta");

    private static IEnumerable<NestSkippedPart> Unplaced(IEnumerable<Part> parts, IReadOnlyList<NestSheet> sheets,
        Dictionary<string, int> removedById, NestSkipReason reason, string message)
    {
        var placed = sheets.SelectMany(s => s.PlacedParts.Select(pp => (pp.Part.Id, Count: Math.Max(1, s.RepeatCount))))
            .GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.Sum(t => t.Count));
        foreach (var g in parts.GroupBy(p => p.Id))
        {
            int missing = g.Sum(p => p.Quantity) - placed.GetValueOrDefault(g.Key) - removedById.GetValueOrDefault(g.Key);
            if (missing > 0) yield return new(g.First(), missing, reason, message);
        }
    }

    private static double SheetArea(IEnumerable<NestSheet> sheets) => sheets.Sum(s => s.Width * s.Height * Math.Max(1, s.RepeatCount));

    /// <summary>Least total sheet area (the second criterion of <see cref="Better"/>) that can hold the parts'
    /// own area inside the margins, gaps ignored. Uses the same polygons the solver gets.</summary>
    internal static double SheetAreaLowerBound(IReadOnlyList<ItemType> items, (double Width, double Height, string Name)[] opts, double margin)
    {
        double area = items.Sum(i => i.Part.Quantity * OwnAreaLowerBound(i.BoundRings));
        double Usable((double Width, double Height, string Name) o) => (o.Width - 2 * margin) * (o.Height - 2 * margin);
        if (opts.Length == 1)
            return Math.Max(1, Math.Ceiling(area / Usable(opts[0]) - 1e-9)) * opts[0].Width * opts[0].Height;
        return area * opts.Min(o => o.Width * o.Height / Usable(o));
    }

    private static readonly ConditionalWeakTable<List<List<Point2D>>, StrongBox<double>> OwnAreas = new();

    /// <summary>Area one part covers at least, computed once per outline list (the bounds are checked on every poll and
    /// an outline can have thousands of holes).</summary>
    private static double OwnAreaLowerBound(List<List<Point2D>> rings)
        => OwnAreas.GetValue(rings, r => new StrongBox<double>(ComputeOwnArea(r))).Value;

    /// <summary>The solver unites a part's shapes (exterior minus holes), so shapes that touch or overlap (e.g. a contour
    /// drawn twice) count once, by the largest of them.</summary>
    private static double ComputeOwnArea(List<List<Point2D>> rings)
    {
        var shapes = Classify(rings).Select(s => (Rings: s.Holes.Prepend(s.Outer).ToList(),
            Area: Math.Max(0, Math.Abs(NestGeometry.Area(s.Outer)) - s.Holes.Sum(h => Math.Abs(NestGeometry.Area(h)))))).ToList();
        // All shapes stay in the part's own frame (offset 0); the box is the extent from the origin.
        var geometry = shapes.Select(s => new NestGeometry.Shape(s.Rings,
            s.Rings.Max(r => r.Max(p => p.X)), s.Rings.Max(r => r.Max(p => p.Y)))).ToList();
        var root = Enumerable.Range(0, shapes.Count).ToArray();
        int Find(int k) => root[k] == k ? k : root[k] = Find(root[k]);
        for (int a = 0; a < shapes.Count; a++)
            for (int b = a + 1; b < shapes.Count; b++)
                if (NestGeometry.Conflicts(geometry[a], 0, 0, geometry[b], 0, 0, 0)) root[Find(a)] = Find(b);
        return Enumerable.Range(0, shapes.Count).GroupBy(Find).Sum(g => g.Max(k => shapes[k].Area));
    }

    /// <summary>Ends the solver, best effort: it has ended already (InvalidOperationException) or cannot be reached
    /// (Win32Exception). Only the process itself: the solver starts no children, and anything it might start is ended
    /// by the job object when its handle closes (<see cref="ProcessGuard"/>). Kill(entireProcessTree: true) would look at
    /// every process of the PC on every run end (hundreds of first-chance "Access is denied" exceptions, up to 0.2 s),
    /// which also floods the app's first-chance log.</summary>
    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
        catch (AggregateException) { }
        catch (NotSupportedException) { }
    }

    /// <summary>Measures the solver's memory on a timer of its own (the poll loop can be busy for seconds checking a
    /// layout) and ends the solver when it uses more than the limit, or when the PC's free memory is nearly gone.</summary>
    private sealed class MemoryWatch : IDisposable
    {
        /// <summary>Free physical memory below which a solver that itself uses more than this is ended.</summary>
        private const long LowMemoryBytes = 384 * Mb;

        private readonly Process? _process; // an own handle: a Process object must not be used from two threads
        private readonly long _limit;
        private readonly Timer _timer;
        private readonly object _gate = new();
        private long _current, _peak;
        private int _exceeded, _samples;
        private bool _disposed;
        private string _why = string.Empty;

        public MemoryWatch(int pid, long limitBytes, TimeSpan interval)
        {
            _limit = limitBytes;
            try { _process = pid > 0 ? Process.GetProcessById(pid) : null; }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (interval <= TimeSpan.Zero) interval = TimeSpan.FromMilliseconds(250);
            _timer = new Timer(_ => Sample(), null, interval, interval);
        }

        public long Current => Interlocked.Read(ref _current);
        public long Peak => Interlocked.Read(ref _peak);

        /// <summary>The solver was ended because of memory.</summary>
        public bool Exceeded => Volatile.Read(ref _exceeded) != 0;

        /// <summary>What was measured when the solver was ended (Estonian, for the user).</summary>
        public string Why { get { lock (_gate) return _why; } }

        private void Sample()
        {
            var process = _process;
            if (process == null || !System.Threading.Monitor.TryEnter(_gate)) return;
            try
            {
                if (_disposed || _exceeded != 0) return;
                process.Refresh();
                if (process.HasExited) return;
                long now = Math.Max(process.WorkingSet64, process.PrivateMemorySize64);
                Interlocked.Exchange(ref _current, now);
                if (now > _peak) Interlocked.Exchange(ref _peak, now);
                string? why = null;
                if (_limit > 0 && now > _limit)
                    why = FormattableString.Invariant($"kasutas {now / Mb} MB, lubatud {MbOf(_limit)} MB");
                else if (_samples++ % 4 == 0 && now > LowMemoryBytes && SystemMemory.TryPhysical(out _, out long free) && free < LowMemoryBytes)
                    why = FormattableString.Invariant($"arvuti vaba mälu sai otsa: vaba {free / Mb} MB, mootor kasutas {now / Mb} MB");
                if (why == null) return;
                _why = why;
                Volatile.Write(ref _exceeded, 1);
                process.Kill();
            }
            // A timer callback runs on a pool thread: an exception that leaves it would end the whole app, without a log.
            // Whatever goes wrong while measuring (the process is gone, access denied, no memory for the snapshot of the
            // process list) costs one sample, never the app.
            catch (Exception) { }
            finally { System.Threading.Monitor.Exit(_gate); }
        }

        public void Dispose()
        {
            _timer.Dispose();
            lock (_gate)
            {
                _disposed = true;
                _process?.Dispose();
            }
        }
    }

    /// <summary>Windows job object around one solver process: the solver is ended when this process ends for any reason
    /// (the job handle closes with it), and it cannot commit more memory than the cap. Without it a solver whose app has
    /// crashed runs on to its time limit and can use up the PC's memory.</summary>
    private sealed class ProcessGuard : IDisposable
    {
        private IntPtr _job;

        private ProcessGuard(IntPtr job, string note) { _job = job; Note = note; }

        /// <summary>For diagnostics: "job=on" or why there is none.</summary>
        public string Note { get; }

        public static ProcessGuard Attach(Process process, long memoryCapBytes)
        {
            if (!OperatingSystem.IsWindows()) return new(IntPtr.Zero, "job=unsupported");
            IntPtr job = IntPtr.Zero;
            try
            {
                job = Native.CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return new(IntPtr.Zero, $"job=failed(create {Marshal.GetLastWin32Error()})");
                var info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = Native.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                if (memoryCapBytes > 0)
                {
                    info.BasicLimitInformation.LimitFlags |= Native.JOB_OBJECT_LIMIT_PROCESS_MEMORY;
                    info.ProcessMemoryLimit = (UIntPtr)(ulong)memoryCapBytes;
                }
                string note = "job=on";
                if (!Native.SetInformationJobObject(job, Native.JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
                    note = $"job=failed(limits {Marshal.GetLastWin32Error()})";
                else if (!Native.AssignProcessToJobObject(job, process.Handle))
                    note = $"job=failed(assign {Marshal.GetLastWin32Error()})";
                if (note != "job=on") { Native.CloseHandle(job); job = IntPtr.Zero; }
                return new(job, note);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or EntryPointNotFoundException or DllNotFoundException)
            {
                // The solver has already ended, or the platform has no job objects: the run goes on without one.
                if (job != IntPtr.Zero) Native.CloseHandle(job);
                return new(IntPtr.Zero, $"job=failed({ex.GetType().Name})");
            }
        }

        public void Dispose()
        {
            if (_job == IntPtr.Zero) return;
            Native.CloseHandle(_job); // ends whatever is still running in the job
            _job = IntPtr.Zero;
        }
    }

    /// <summary>Total and free physical memory of the PC in megabytes, for logs; false when the platform does not tell.</summary>
    public static bool TryGetPhysicalMemoryMb(out long totalMb, out long freeMb)
    {
        bool known = SystemMemory.TryPhysical(out long total, out long free);
        totalMb = total / Mb;
        freeMb = free / Mb;
        return known;
    }

    /// <summary>Memory of the PC, and of the job object this process may be confined to.</summary>
    internal static class SystemMemory
    {
        /// <summary>Total and available physical memory in bytes; false when the platform does not tell.</summary>
        public static bool TryPhysical(out long total, out long available)
        {
            total = available = 0;
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                var status = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
                if (!Native.GlobalMemoryStatusEx(ref status)) return false;
                total = (long)Math.Min(status.ullTotalPhys, long.MaxValue);
                available = (long)Math.Min(status.ullAvailPhys, long.MaxValue);
                return total > 0;
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return false; }
        }

        /// <summary>The memory the solver's limit is derived from: the PC's total and free physical memory, both reduced to
        /// what a memory-limited job object around this process leaves (e.g. a terminal-server session).</summary>
        public static (long Total, long Available, bool InJob) Budget()
        {
            if (!TryPhysical(out long total, out long available))
            {
                total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
                available = total;
            }
            long job = JobMemoryLimit();
            if (job <= 0) return (total, available, false);
            long used;
            using (var self = Process.GetCurrentProcess()) used = self.PrivateMemorySize64;
            return (Math.Min(total, job), Math.Min(available, Math.Max(0, job - used)), true);
        }

        /// <summary>Memory limit of the job object this process runs in, or 0.</summary>
        private static long JobMemoryLimit()
        {
            if (!OperatingSystem.IsWindows()) return 0;
            try
            {
                if (!Native.QueryInformationJobObject(IntPtr.Zero, Native.JobObjectExtendedLimitInformation, out var info,
                        Marshal.SizeOf<Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(), out _)) return 0;
                ulong limit = ulong.MaxValue;
                if ((info.BasicLimitInformation.LimitFlags & Native.JOB_OBJECT_LIMIT_JOB_MEMORY) != 0) limit = Math.Min(limit, (ulong)info.JobMemoryLimit);
                if ((info.BasicLimitInformation.LimitFlags & Native.JOB_OBJECT_LIMIT_PROCESS_MEMORY) != 0) limit = Math.Min(limit, (ulong)info.ProcessMemoryLimit);
                return limit == ulong.MaxValue ? 0 : (long)Math.Min(limit, long.MaxValue);
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return 0; }
        }
    }

    private static class Native
    {
        public const uint JOB_OBJECT_LIMIT_PROCESS_MEMORY = 0x100, JOB_OBJECT_LIMIT_JOB_MEMORY = 0x200, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
        public const int JobObjectExtendedLimitInformation = 9;

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryInformationJobObject(IntPtr job, int infoClass, out JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length, out int returned);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

        public const uint SEM_FAILCRITICALERRORS = 0x1, SEM_NOGPFAULTERRORBOX = 0x2;

        /// <summary>Sets the process error mode and returns the previous one (the whole mode, not a flag).</summary>
        [DllImport("kernel32.dll")]
        public static extern uint SetErrorMode(uint mode);
    }

    /// <summary>Jüri 02.11: kiire nestingu kontuuri kõrvalekalle mootorile: <see cref="QuickToleranceShare"/> vahest, 0,1 mm …
    /// <see cref="QuickToleranceMaxMm"/>; alla <see cref="SolverOutlineMinGapMm"/> vahe korral 0 (TwinLine'i kiir jääb täpseks).</summary>
    internal double QuickTolerance(double gap)
        => !double.IsFinite(gap) || gap < SolverOutlineMinGapMm ? 0
            : Math.Clamp(QuickToleranceShare * gap, SolverOutlineToleranceMm, Math.Max(SolverOutlineToleranceMm, QuickToleranceMaxMm));

    /// <summary>Jüri 02.11: kiire nestingu nurgad lubatud kandidaatidest – 0° ja 180°, mis mõnele lehele mahuvad; kui kumbki ei mahu (või pole
    /// lubatud), siis 90° ja 270°; kui needki mitte, kõik mahtuvad lubatud nurgad. Ainult kitsendab: iga tulemus on kandidaatide hulgas.</summary>
    internal static List<int> QuickAngles(IReadOnlyList<int> candidates, Func<int, bool> fits)
    {
        static int Normal(int a) => ((a % 360) + 360) % 360;
        var flat = candidates.Where(a => Normal(a) is 0 or 180).Where(fits).ToList();
        if (flat.Count > 0) return flat;
        var turned = candidates.Where(a => Normal(a) is 90 or 270).Where(fits).ToList();
        return turned.Count > 0 ? turned : candidates.Where(fits).ToList();
    }

    /// <summary>Jüri 02.11: kiire nesting – kas ühe-tüübi tee tasub: lehe täitvad tüübid (<see cref="HomogeneousCandidates"/>) katavad vähemalt
    /// <see cref="QuickDominantShare"/> grupi eksemplaridest.</summary>
    private bool QuickDominant(List<ItemType> items, (double Width, double Height, string Name)[] opts, double margin)
    {
        int all = items.Sum(i => i.Part.Quantity);
        return all > 0 && HomogeneousCandidates(items, opts, margin).Sum(i => i.Part.Quantity) >= QuickDominantShare * all;
    }

    /// <summary>Jüri 02.11: kiire nesting – osaline ühe-tüübi tulemus (ülejäänu segaotsing ei jõudnud aja jooksul) saab puuduvad eksemplarid
    /// ridadesse (<see cref="RowFallback"/>), nii et kiire paigutus on terviklik; tulemus märgitakse varupaigutuseks.</summary>
    private static GroupResult CompleteWithRows(GroupResult partial, List<ItemType> items, (double Width, double Height, string Name)[] opts, NestRules rules,
        RunContext ctx, CancellationToken cancel)
    {
        var placed = partial.Sheets.SelectMany(s => s.PlacedParts.Select(pp => (pp.Part.Id, Count: Math.Max(1, s.RepeatCount))))
            .GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.Sum(t => t.Count));
        var removed = partial.Removed.GroupBy(v => v.Part.Part.Id).ToDictionary(g => g.Key, g => g.Count());
        var left = items.Select(i => i with { Part = WithQuantity(i.Part, i.Part.Quantity - placed.GetValueOrDefault(i.Part.Id) - removed.GetValueOrDefault(i.Part.Id)) })
            .Where(i => i.Part.Quantity > 0).ToList();
        if (left.Count == 0) return partial;
        var rows = RowFallback(left, opts, rules, cancel);
        var (rowRemoved, rowRemovedById) = RemoveInvalid(rows, rules, cancel);
        if (rows.Count == 0) return partial;
        var sheets = Arrange(partial.Sheets.Concat(rows).ToList(), rules.EffectiveGap);
        var still = Unplaced(items.Select(i => i.Part), sheets, partial.Removed.Concat(rowRemoved).GroupBy(v => v.Part.Part.Id).ToDictionary(g => g.Key, g => g.Count()),
            NestSkipReason.NotPlaced, "lihtne ridadesse paigutus ei mahutanud").ToList();
        ctx.Say(FormattableString.Invariant($"quick: {left.Sum(i => i.Part.Quantity)} copies the search did not place go into rows: {rows.Count} sheets"));
        var issue = new RunIssue(NestEndReason.TimeLimit, "Kiire nesting: osa detaile on lihtsalt ridades (ümbritsevad ristkülikud), see võib kasutada rohkem materjali.");
        return partial with
        {
            Sheets = sheets, Removed = partial.Removed.Concat(rowRemoved).ToList(), Skipped = still,
            Issue = still.Count == 0 ? null : issue, Rescued = issue, Stopped = false
        };
    }

    /// <summary>Jüri 03.11: Täpsema nestingu algseis ühe tüübi grupile – parim muster (<see cref="PatternSheet"/>, iga lehemõõt oma ajapiiriga
    /// <see cref="QuickPatternSeconds"/>, Stopp lõpetab kohe) korratult ja ülejäänud eksemplarid sama mustri osalisel lehel alguse nurgast ladumise
    /// suunas (nagu kiirel nestingul). Kõik eksemplarid on paigutatud ja kontrollitud päris kontuuridega; null, kui mustrit pole.</summary>
    private GroupResult? PatternLayout(ItemType item, (double Width, double Height, string Name)[] opts, NestRules rules, out string kind,
        CancellationToken stop, CancellationToken cancel)
    {
        kind = string.Empty;
        int quantity = item.Part.Quantity;
        double own = OwnAreaLowerBound(item.BoundRings);
        (NestSheet Sheet, double Efficiency, string Kind)? chosen = null;
        foreach (var o in opts)
        {
            if (stop.IsCancellationRequested) return null;
            using var patternStop = CancellationTokenSource.CreateLinkedTokenSource(stop, cancel);
            patternStop.CancelAfter(TimeSpan.FromSeconds(QuickPatternSeconds));
            var sheet = PatternSheet(item, o, rules, quantity, QuickTolerance(rules.EffectiveGap), patternStop.Token, out string name);
            cancel.ThrowIfCancellationRequested();
            if (sheet == null) continue;
            double efficiency = sheet.PlacedParts.Count * own / (o.Width * o.Height);
            if (chosen == null || efficiency > chosen.Value.Efficiency) chosen = (sheet, efficiency, name);
        }
        if (stop.IsCancellationRequested || chosen is not { } c) return null;
        kind = c.Kind;
        int per = c.Sheet.PlacedParts.Count, full = quantity / per, left = quantity - full * per;
        var sheets = new List<NestSheet>();
        if (full > 0) { var repeated = MarkPattern(CloneSheet(c.Sheet)); repeated.RepeatCount = full; sheets.Add(repeated); }
        if (left > 0) sheets.Add(MarkPattern(PartialPattern(c.Sheet, left)));
        return new GroupResult(Arrange(sheets, rules.EffectiveGap), new(), new(), false) { Homogeneous = true };
    }

    /// <summary>Jüri 02.11 (kiire nesting): üks leht ühe detailitüübiga ilma mootorita. Kandidaadid, kumb mahutab rohkem (viik: lihtsam):
    /// <list type="bullet">
    /// <item>ümbritsevate ristkülikute ruudustik lubatud nurgaga (kehtib konstruktsiooni järgi);</item>
    /// <item>paarid: detail ja sama detail 180° pööratult, lükatud kokku, kuni lihtsustatud kontuuride vahe on vahe + 2·<paramref name="tol"/>;</item>
    /// <item>nihutatud read (analüüs 02.11): read nurgaga a, iga teine rida a + 180° (või sama nurk), lähim samm rea sees ja iga ~24 küljenihke kohta
    /// lähim reavahe päris kontuuridega (<see cref="NestGeometry.Conflicts"/>); hammasratas 6000×2500 lehel 88 tk lehe kohta 70 asemel.</item>
    /// <item>topeltvõre (Jüri 03.11, <see cref="DoubleLattice"/>): a ja a + 180° ühe üksusena kahe võrevektoriga, hinne = detailide arv lehel,
    /// servaribades üksikud detailid; hammasratas 90 tk (TruTops 90, senised mustrid 84).</item>
    /// </list>
    /// Nurgad: <see cref="ItemType.PatternAngles"/> (kiirel nestingul ka kasutaja lubatud 90°/270°, sest muster ei koorma mootorit), ainult täisnurgad.
    /// Kuni <paramref name="maxCopies"/> eksemplari. Iga muster kontrollitakse validaatoriga (ülevaatus 02.11: ka ruudustik); vigane muster = järgmine
    /// kandidaat. Katkestus (<paramref name="ct"/>: Stopp, kiire nestingu tähtaeg või mustri ajapiir) lõpetab otsingu ja jätab seni parima. Null, kui detail
    /// lehele ei mahu.</summary>
    internal static NestSheet? PatternSheet(ItemType item, (double Width, double Height, string Name) o, NestRules rules, int maxCopies, double tol,
        CancellationToken ct, out string kind)
    {
        kind = string.Empty;
        const double eps = 1e-9;
        static int Normal(int a) => ((a % 360) + 360) % 360;
        var angles = (item.PatternAngles ?? item.Angles).Where(a => Normal(a) % 90 == 0).Distinct().ToList();
        if (angles.Count == 0) angles = item.Angles.Take(1).ToList();
        bool Allowed(int a) => angles.Any(x => Normal(x) == Normal(a));
        // Review 02.11 (M3): the chord compensation only for a part with arcs, and not when the part would then no longer fit (the exact margin).
        double chord = ArcChord(item.Rings, rules.EffectiveGap);
        if (chord > 0 && angles.Any(a => { var f = PartPlacement.Shape(item.Part, a);
                return f.Width <= o.Width - 2 * rules.Margin + eps && f.Height <= o.Height - 2 * rules.Margin + eps
                    && (f.Width > o.Width - 2 * (rules.Margin + chord) + eps || f.Height > o.Height - 2 * (rules.Margin + chord) + eps); }))
            chord = 0;
        double gap = Math.Max(0, rules.EffectiveGap) + 2 * chord + 1e-6, m = rules.Margin + chord, uw = o.Width - 2 * m, uh = o.Height - 2 * m;
        var candidates = new List<(List<(int Angle, double X, double Y)> Places, string Kind)>();
        void Pick(List<(int Angle, double X, double Y)> candidate, string name)
        {
            if (candidate.Count > 0) candidates.Add((candidate, name));
        }
        // Cells of a w × h box (with its members) in a grid inside the margin.
        List<(int, double, double)> Grid(double w, double h, List<(int Angle, double X, double Y)> members)
        {
            var list = new List<(int, double, double)>();
            if (w > uw + eps || h > uh + eps) return list;
            int nx = (int)Math.Floor((uw + gap) / (w + gap) + eps), ny = (int)Math.Floor((uh + gap) / (h + gap) + eps);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    foreach (var (a, x, y) in members) list.Add((a, m + i * (w + gap) + x, m + j * (h + gap) + y));
            return list;
        }
        // Jüri 02.11: an angle that gives the same shape as one before it (ItemType.Symmetry) gives the same patterns.
        var symmetry = item.Symmetry;
        var done = new List<int>();
        // Every angle's plain grid first (cheap, holds by construction), then the interlocking patterns while time allows.
        foreach (int a in angles)
        {
            var sa = PartPlacement.Shape(item.Part, a);
            Pick(Grid(sa.Width, sa.Height, new() { (a, 0, 0) }), FormattableString.Invariant($"grid {Normal(a)}°"));
        }
        // Jüri 03.11: topeltvõre (DoubleLattice) – A nurgaga a ja B nurgaga a + 180° üksusena, korratud kahe võrevektoriga; hambad mõlemas suunas
        // naabrite vahedes (TruTops 90 hammasratast lehel, senised mustrid 84). Kõigepealt, sest see on tavaliselt parim; kandidaadid lähevad nimekirja
        // lõppu (viigi korral jääb lihtsam muster).
        var latticeLayouts = new List<DoubleLattice.Layout>();
        if (rules.TrueShape && DoubleLatticeEnabled)
        {
            var pairs = angles.Where(a => Normal(a) < 180 && Allowed(Normal(a + 180)))
                .Where(a => symmetry?.Equivalent(a, Normal(a + 180)) != true)
                .Select(a => (Normal(a), Normal(a + 180))).Distinct().ToList();
            latticeLayouts = DoubleLattice.Patterns(item.Part, pairs, new(o.Width, o.Height, m, gap), tol, angles, ct);
        }
        try
        {
        foreach (int a in angles)
        {
            ct.ThrowIfCancellationRequested();
            if (symmetry != null && done.Any(d => symmetry.Equivalent(d, a) && Allowed(Normal(d + 180)) == Allowed(Normal(a + 180)))) continue;
            done.Add(a);
            var sa = PartPlacement.Shape(item.Part, a);
            int b = Normal(a + 180);
            // (Without true shape the validator checks boxes: interlocking would not hold.)
            if (!rules.TrueShape) continue;
            // Staggered rows: every other row a + 180° when allowed, and the same angle (offset rows).
            // (a and a + 180° give the same lattice turned over: from a < 180° only, when the other angle is allowed too.)
            if (Normal(a) >= 180 && Allowed(b)) continue;
            // (Every other row at a + 180° is the same rows when the part looks the same turned half a turn.)
            foreach (int rowB in Allowed(b) && symmetry?.Equivalent(a, b) != true ? new[] { b, Normal(a) } : new[] { Normal(a) })
                if (Staggered(item.Part, a, rowB, o, rules, gap, m, tol, ct) is { Count: > 0 } rows)
                    Pick(rows, FormattableString.Invariant($"staggered rows {Normal(a)}°/{rowB}°"));
            if (Normal(a) >= 180 || !Allowed(b)) continue;
            var sb = PartPlacement.Shape(item.Part, b);
            var ra = tol > 0 ? SolverOutline.SimplifyRings(sa.Rings, tol, out _) : sa.Rings;
            var rb = tol > 0 ? SolverOutline.SimplifyRings(sb.Rings, tol, out _) : sb.Rings;
            if (ra.Sum(r => r.Count) + rb.Sum(r => r.Count) > PatternMaxVertices) continue; // too slow to push together
            double target = gap + 2 * tol + 1e-6;
            foreach (bool alongX in new[] { true, false })
                foreach (double share in new[] { 0.0, -0.25, 0.25, -0.5, 0.5 })
                {
                    ct.ThrowIfCancellationRequested();
                    // B starts beside A (boxes apart) and moves towards it until the outlines are at the target spacing.
                    double across = share * (alongX ? sa.Height : sa.Width), far = (alongX ? sa.Width : sa.Height) + target + 1;
                    double Dist(double t) => alongX ? RingSetDistance(ra, rb, t, across, target) : RingSetDistance(ra, rb, across, t, target);
                    double hi = far, lo = far, step = Math.Max(1, 0.02 * Math.Max(sa.Width, sa.Height));
                    while (lo > -far && Dist(lo) >= target) { hi = lo; lo -= step; }
                    if (lo <= -far) continue;
                    for (int k = 0; k < 24; k++) { double mid = (lo + hi) / 2; if (Dist(mid) >= target) hi = mid; else lo = mid; }
                    double bx = alongX ? hi : across, by = alongX ? across : hi;
                    double minX = Math.Min(0, bx), minY = Math.Min(0, by);
                    double w = Math.Max(sa.Width, bx + sb.Width) - minX, h = Math.Max(sa.Height, by + sb.Height) - minY;
                    Pick(Grid(w, h, new() { (a, -minX, -minY), (b, bx - minX, by - minY) }), FormattableString.Invariant($"pairs {Normal(a)}°/{b}°"));
                }
        }
        }
        catch (OperationCanceledException) { /* Stop, the deadline or the pattern's time: the patterns found so far */ }
        foreach (var layout in latticeLayouts) Pick(layout.Places, layout.Kind);
        // The most copies first (a tie keeps the earlier, simpler one); every sheet is checked with the real outlines (review 02.11: a safety net, ~0 ms) and
        // one that does not hold (it should not happen) gives way to the next candidate.
        bool columns = NestLayingScope.RemnantAlongX(o.Width, o.Height, NestLayingScope.Direction);
        foreach (var (places, name) in candidates.Select((c, i) => (c, i)).OrderByDescending(t => Math.Min(t.c.Places.Count, Math.Max(0, maxCopies))).ThenBy(t => t.i).Select(t => t.c))
        {
            var sheet = new NestSheet
            {
                Width = o.Width, Height = o.Height, SheetName = o.Name, RepeatCount = 1,
                RemnantAlongX = NestLayingScope.Direction == NestLayingDirection.Auto ? null : NestLayingScope.RemnantAlongX(o.Width, o.Height, NestLayingScope.Direction)
            };
            // A partly filled sheet fills from the start corner along the remnant direction (columns from X = margin on a landscape sheet).
            foreach (var (angle, x, y) in (columns ? places.OrderBy(t => t.X).ThenBy(t => t.Y) : places.OrderBy(t => t.Y).ThenBy(t => t.X)).Take(Math.Max(0, maxCopies)))
            {
                var pp = new PlacedPart { Part = CloneSingle(item.Part), X = x, Y = y };
                PartPlacement.Apply(pp, angle, false, false);
                sheet.PlacedParts.Add(pp);
            }
            if (sheet.PlacedParts.Count == 0 || NestValidator.ValidateSheet(sheet, 0, rules, CancellationToken.None).Count > 0) continue;
            kind = name;
            return MarkPattern(sheet);
        }
        return null;
    }

    /// <summary>Jüri 02.11 (analüüs): nihutatud read ühel lehel – rida nurgaga <paramref name="a"/>, iga teine rida nurgaga <paramref name="b"/>.
    /// Rea samm: lähim, mille juures kaks naabrit ei ole lähemal kui vahe (päris kontuurid, <see cref="NestGeometry.Conflicts"/>); reavahe iga
    /// küljenihke (24 sammu rea sammust) kohta lähim, mille juures uue rea detail ei ole ühegi eelmise rea naabriga liiga lähedal; parim nihe on
    /// see, mis annab lehele kõige rohkem detaile. Read piki X-i; tühi loend, kui muster ei mahu.</summary>
    /// Review 02.11 (M1): the clash tests use the outlines simplified by <paramref name="tol"/> at the spacing + 2·tol (as the pairs do; every real vertex
    /// lies within tol of them), which makes them many times faster; <paramref name="ct"/> ends the search at once.
    private static List<(int Angle, double X, double Y)> Staggered(Part part, int a, int b, (double Width, double Height, string Name) o, NestRules rules,
        double gap0, double m, double tol, CancellationToken ct)
    {
        double gap = gap0 + 1e-3, uw = o.Width - 2 * m, uh = o.Height - 2 * m, clashGap = gap + 2 * Math.Max(0, tol);
        var fa = PartPlacement.Shape(part, a);
        var fb = PartPlacement.Shape(part, b);
        // Simplified outlines in the same frame; the footprints (box tests, positions) stay the real ones.
        var sa = tol > 0 ? new NestGeometry.Shape(SolverOutline.SimplifyRings(fa.Rings, tol, out _), fa.Width, fa.Height) : fa;
        var sb = tol > 0 ? new NestGeometry.Shape(SolverOutline.SimplifyRings(fb.Rings, tol, out _), fb.Width, fb.Height) : fb;
        var result = new List<(int, double, double)>();
        if (Math.Max(sa.Width, sb.Width) > uw || Math.Max(sa.Height, sb.Height) > uh) return result;
        bool Clash(NestGeometry.Shape p, double px, double py, NestGeometry.Shape q, double qx, double qy) => NestGeometry.Conflicts(p, px, py, q, qx, qy, clashGap, ct);
        // Least t with no clash for t' in [t, far] reached from far downwards (step, then bisection).
        double Least(Func<double, bool> clash, double far, double step)
        {
            double hi = far, lo = far;
            while (lo > 0 && !clash(lo)) { hi = lo; lo -= step; }
            if (lo <= 0 && !clash(0)) return 0;
            for (int k = 0; k < 22; k++) { double mid = (lo + hi) / 2; if (clash(mid)) lo = mid; else hi = mid; }
            return hi;
        }
        double stepX = Math.Max(1, 0.02 * Math.Max(sa.Width, sa.Height));
        double pitch = Math.Max(Least(t => Clash(sa, 0, 0, sa, t, 0), sa.Width + clashGap + 1, stepX), Least(t => Clash(sb, 0, 0, sb, t, 0), sb.Width + clashGap + 1, stepX));
        if (pitch <= 0) return result;
        // Row B over row A shifted by s, then row A over row B (shift back): the vertical steps; neighbours within reach only.
        bool RowClash(NestGeometry.Shape low, double lowShift, NestGeometry.Shape high, double highShift, double v)
        {
            for (int j = -3; j <= 3; j++)
                for (int k = -1; k <= 1; k++)
                {
                    double lx = lowShift + j * pitch, hx = highShift + k * pitch;
                    if (Math.Abs(lx - hx) > Math.Max(low.Width, high.Width) + clashGap) continue;
                    if (Clash(low, lx, 0, high, hx, v)) return true;
                }
            return false;
        }
        double stepY = Math.Max(1, 0.02 * Math.Max(sa.Height, sb.Height));
        foreach (int i in Enumerable.Range(0, 24))
        {
            ct.ThrowIfCancellationRequested();
            double shift = pitch * i / 24.0;
            double v1 = Least(v => RowClash(sa, 0, sb, shift, v), sa.Height + clashGap + 1, stepY);
            double v2 = Least(v => RowClash(sb, shift, sa, 0, v), sb.Height + clashGap + 1, stepY);
            // Rows two apart must also keep the gap (a deep interlock could let them meet).
            if (v1 + v2 < sa.Height + clashGap && RowClash(sa, 0, sa, 0, v1 + v2)) continue;
            var rows = new List<(int, double, double)>();
            double y = m;
            for (int r = 0; ; r++)
            {
                var shape = r % 2 == 0 ? sa : sb;
                if (y + shape.Height > o.Height - m + 1e-9) break;
                double start = m + (r % 2 == 0 ? 0 : shift);
                for (double x = start; x + shape.Width <= o.Width - m + 1e-9; x += pitch) rows.Add((r % 2 == 0 ? a : b, x, y));
                y += r % 2 == 0 ? v1 : v2;
            }
            if (rows.Count > result.Count) result = rows;
        }
        return result;
    }

    /// <summary>Jüri 03.11: the double lattice among the one-type patterns (<see cref="PatternSheet"/>); off only for tests that compare with the
    /// patterns before it.</summary>
    internal static bool DoubleLatticeEnabled { get; set; } = true;

    /// <summary>Jüri 02.11: extra solver arguments of quick nesting's one-sheet knapsack runs (<see cref="HomogeneousAsync"/>).</summary>
    internal static readonly string[] QuickKnapsackArguments = { "--use-tree-search-periodic-packing", "1" };

    /// <summary>Jüri 02.11: most vertices (both outlines of a pair, as simplified) a pair is still pushed together for (<see cref="PatternSheet"/>).</summary>
    internal const int PatternMaxVertices = 800;

    /// <summary>Least distance between the boundaries of two ring sets, the second moved by (dx, dy); 0 when edges cross. Returns early with a value
    /// of at least <paramref name="enough"/> when the boxes alone are that far apart.</summary>
    internal static double RingSetDistance(List<List<Point2D>> a, List<List<Point2D>> b, double dx, double dy, double enough)
    {
        double aMinX = double.MaxValue, aMinY = double.MaxValue, aMaxX = double.MinValue, aMaxY = double.MinValue;
        foreach (var p in a.SelectMany(r => r)) { aMinX = Math.Min(aMinX, p.X); aMaxX = Math.Max(aMaxX, p.X); aMinY = Math.Min(aMinY, p.Y); aMaxY = Math.Max(aMaxY, p.Y); }
        double bMinX = double.MaxValue, bMinY = double.MaxValue, bMaxX = double.MinValue, bMaxY = double.MinValue;
        foreach (var p in b.SelectMany(r => r)) { bMinX = Math.Min(bMinX, p.X + dx); bMaxX = Math.Max(bMaxX, p.X + dx); bMinY = Math.Min(bMinY, p.Y + dy); bMaxY = Math.Max(bMaxY, p.Y + dy); }
        double boxGap = Math.Max(Math.Max(bMinX - aMaxX, aMinX - bMaxX), Math.Max(bMinY - aMaxY, aMinY - bMaxY));
        if (boxGap >= enough) return boxGap;
        static double Side(double ax, double ay, double bx, double by, double cx, double cy) => (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        static double Seg(double px, double py, double ax, double ay, double bx, double by)
        {
            double ex = bx - ax, ey = by - ay, len = ex * ex + ey * ey;
            double t = len <= 0 ? 0 : Math.Clamp(((px - ax) * ex + (py - ay) * ey) / len, 0, 1);
            double x = ax + t * ex - px, y = ay + t * ey - py;
            return x * x + y * y;
        }
        double best = double.MaxValue;
        foreach (var ra in a)
            for (int i = 0; i < ra.Count; i++)
            {
                double p1x = ra[i].X, p1y = ra[i].Y, p2x = ra[(i + 1) % ra.Count].X, p2y = ra[(i + 1) % ra.Count].Y;
                foreach (var rb in b)
                    for (int j = 0; j < rb.Count; j++)
                    {
                        double q1x = rb[j].X + dx, q1y = rb[j].Y + dy, q2x = rb[(j + 1) % rb.Count].X + dx, q2y = rb[(j + 1) % rb.Count].Y + dy;
                        double d1 = Side(p1x, p1y, p2x, p2y, q1x, q1y), d2 = Side(p1x, p1y, p2x, p2y, q2x, q2y);
                        double d3 = Side(q1x, q1y, q2x, q2y, p1x, p1y), d4 = Side(q1x, q1y, q2x, q2y, p2x, p2y);
                        if ((d1 > 0) != (d2 > 0) && (d3 > 0) != (d4 > 0)) return 0;
                        best = Math.Min(best, Math.Min(Seg(p1x, p1y, q1x, q1y, q2x, q2y), Seg(q1x, q1y, p1x, p1y, p2x, p2y)));
                    }
            }
        return Math.Sqrt(best);
    }

    /// <summary>Jüri 02.11 (D): a simple layout of the parts' bounding boxes in lanes, for a material group the solver found no layout for. Every
    /// part type gets the allowed angle whose box grid holds the most copies on the first sheet size it fits (the engine order: largest first);
    /// the copies, widest lanes first, are stacked along the sheet's remnant direction (columns from X = margin on a landscape sheet, the remnant a
    /// strip at the far end, as the solver lays them out) and a full sheet opens the next one. Boxes are at least the spacing apart and inside the
    /// margin, and each real outline lies inside its box, so the layout is valid without any polygon test (the caller checks it once more).
    /// Milliseconds even for thousands of copies (measured 02.11: the legacy heuristic, <see cref="NestingService"/>, placed 19 of the 143 gears in 20 s).
    /// The gears: 3 sheets 6000×2500 (box grid 70 per sheet at 90°, 65 at 0°), 7 sheets 3000×1500.</summary>
    internal static List<NestSheet> RowFallback(IReadOnlyList<ItemType> items, (double Width, double Height, string Name)[] opts, NestRules rules, CancellationToken ct)
    {
        const double eps = 1e-9;
        static long PerSheet(double w, double h, (double Width, double Height, string Name) o, double gap, double m)
            => w > o.Width - 2 * m + eps || h > o.Height - 2 * m + eps ? 0
                : (long)Math.Floor((o.Width - 2 * m + gap) / (w + gap) + eps) * (long)Math.Floor((o.Height - 2 * m + gap) / (h + gap) + eps);
        // Review 02.11: + the arc chord error (ArcChord: only parts with tessellated arcs, not below 1 mm spacing) – the drawn arcs reach up to that
        // much beyond the polygons' boxes. Dropped (the exact margin) when a part would then no longer fit a sheet it fits exactly, as SolverOutlines does.
        double chord = items.Count == 0 ? 0 : items.Max(i => ArcChord(i.Rings, rules.EffectiveGap));
        double gap0 = Math.Max(0, rules.EffectiveGap) + 1e-6;
        if (chord > 0 && items.Any(i => i.Angles.Any(a => { var (w, h) = PartPlacement.Footprint(i.Part, a); return opts.Any(o => PerSheet(w, h, o, gap0, rules.Margin) > 0)
                && !opts.Any(o => PerSheet(w, h, o, gap0, rules.Margin + chord) > 0); })))
            chord = 0;
        double gap = gap0 + 2 * chord, m = rules.Margin + chord;
        var copies = new List<(ItemType Item, int Angle, double W, double H)>();
        foreach (var item in items)
        {
            (int Angle, double W, double H)? pick = null;
            foreach (var o in opts)
            {
                long most = 0;
                foreach (int a in item.Angles)
                {
                    var (w, h) = PartPlacement.Footprint(item.Part, a);
                    long per = PerSheet(w, h, o, gap, m);
                    if (per > most) { most = per; pick = (a, w, h); }
                }
                if (pick != null) break;
            }
            if (pick is not { } chosen) continue; // fits no sheet: reported as not placed
            for (int q = 0; q < item.Part.Quantity; q++) copies.Add((item, chosen.Angle, chosen.W, chosen.H));
        }
        var sheets = new List<NestSheet>();
        NestSheet? sheet = null;
        bool columns = false;
        double u = 0, v = 0, lane = 0; // u: along the lane (fill), v: where the lane starts, lane: its width
        // Widest lanes first: on a landscape sheet a column is as wide as its widest box.
        foreach (var (item, angle, w, h) in copies.OrderByDescending(c => LaneWidth(c.W, c.H, opts[0])).ThenByDescending(c => c.W * c.H))
        {
            ct.ThrowIfCancellationRequested();
            bool placed = false;
            if (sheet != null)
            {
                double along = columns ? h : w, across = columns ? w : h;
                double uMax = (columns ? sheet.Height : sheet.Width) - m, vMax = (columns ? sheet.Width : sheet.Height) - m;
                if (u + along <= uMax + eps && v + across <= vMax + eps) placed = true;
                else if (lane > 0 && v + lane + gap + across <= vMax + eps && m + along <= uMax + eps)
                {
                    v += lane + gap; u = m; lane = 0;
                    placed = true;
                }
            }
            if (!placed)
            {
                var o = opts.FirstOrDefault(s => PerSheet(w, h, s, gap, m) > 0);
                if (o.Name == null) continue;
                sheet = new NestSheet
                {
                    Width = o.Width, Height = o.Height, SheetName = o.Name, RepeatCount = 1, Index = sheets.Count,
                    RemnantAlongX = NestLayingScope.Direction == NestLayingDirection.Auto ? null : NestLayingScope.RemnantAlongX(o.Width, o.Height, NestLayingScope.Direction)
                };
                sheets.Add(sheet);
                columns = NestLayingScope.RemnantAlongX(o.Width, o.Height, NestLayingScope.Direction);
                u = m; v = m; lane = 0;
            }
            var pp = new PlacedPart { Part = CloneSingle(item.Part), X = columns ? v : u, Y = columns ? u : v, SheetIndex = sheet!.Index };
            PartPlacement.Apply(pp, angle, false, false);
            sheet.PlacedParts.Add(pp);
            u += (columns ? h : w) + gap;
            lane = Math.Max(lane, columns ? w : h);
        }
        return sheets;

        static double LaneWidth(double w, double h, (double Width, double Height, string Name) o)
            => NestLayingScope.RemnantAlongX(o.Width, o.Height, NestLayingScope.Direction) ? w : h;
    }

    /// <summary>The solver executable is missing: the legacy heuristic nests what it can within the budget. It is far
    /// slower, so the outcome says when the time ended before every part was placed.</summary>
    private async Task<NestOutcome> FallbackAsync(NestRequest request, List<Part> parts,
        (double Width, double Height, string Name)[] opts, double budget, CancellationToken stop, CancellationToken cancel, Stopwatch sw,
        List<NestSkippedPart> skipped, RunContext ctx)
    {
        const string engine = "vana heuristika";
        ctx.Say("solver executable missing: nesting with the legacy heuristic");
        var r = request.Rules;
        if (r.TwinLine && parts.Any(p => p.TwinLineAllowed))
            ctx.Say("twinline: the legacy heuristic keeps the ordinary spacing between all parts (TwinLine blocks need the solver)");
        // The budget's end and Stop keep what is placed by then; only cancel abandons the job.
        using var soft = CancellationTokenSource.CreateLinkedTokenSource(stop);
        soft.CancelAfter(TimeSpan.FromSeconds(budget));
        List<NestSheet> sheets;
        bool ended;
        if (_fallback is NestingService legacy)
        {
            sheets = (await legacy.BuildNestMultiAsync(parts, opts, r.EffectiveGap, r.Margin, cancel, soft.Token,
                request.RotationStepDeg, r.TrueShape, r.UseHoles).ConfigureAwait(false)).ToList();
            ended = soft.IsCancellationRequested;
        }
        else
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(soft.Token, cancel);
            try
            {
                sheets = (await _fallback.BuildNestMultiAsync(parts, opts, r.EffectiveGap, r.Margin, linked.Token,
                    request.RotationStepDeg, r.TrueShape, r.UseHoles).ConfigureAwait(false)).ToList();
                ended = false;
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                sheets = new();
                ended = true;
            }
        }
        var (removed, removedById) = RemoveInvalid(sheets, r, cancel);
        sheets = CornerSheets(sheets, r with { TwinLine = false }, r.EffectiveGap, ctx, stop, cancel);   // Jüri 28.10: alguse nurk ka vana heuristikaga
        var unplaced = Unplaced(parts, sheets, removedById, ended, stop.IsCancellationRequested).ToList();
        skipped.AddRange(unplaced);
        RunIssue? issue = null;
        if (unplaced.Count > 0 && ended)
            issue = stop.IsCancellationRequested ? RunIssue.UserStop(sheets.Count > 0)
                : new RunIssue(NestEndReason.TimeLimit, "Nesting-mootorit ei leitud ja vana heuristika ei jõudnud ajalimiidi jooksul "
                    + (sheets.Count > 0 ? "kõiki detaile paigutada." : "ühtki detaili paigutada."));
        return new NestOutcome(sheets, removed, ended && unplaced.Count > 0, sw.Elapsed, engine)
        {
            Skipped = skipped, Rules = r, EndReason = issue?.Reason ?? NestEndReason.None, EndReasonText = issue?.Text ?? string.Empty
        };
    }

    private static string Trim(string s, int max) => s.Length > max ? s[..max] : s;

    /// <summary>The instance the mixed layout of a material group is solved with (see <see cref="Objective"/>).</summary>
    internal static string BuildInstanceJson(IReadOnlyList<ItemType> items,
        (double Width, double Height, string Name)[] opts, double gap, double margin, int instances)
        => BuildInstanceJson(items, opts, gap, margin, instances, Objective(opts));

    /// <param name="binCopies">Copies of every sheet size the solver may use.</param>
    internal static string BuildInstanceJson(IReadOnlyList<ItemType> items,
        (double Width, double Height, string Name)[] opts, double gap, double margin, int binCopies, string objective)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("objective", objective);
            w.WriteStartObject("parameters");
            w.WriteNumber("item_item_minimum_spacing", gap);
            if (objective == LeftoversObjective) w.WriteString("leftover_mode", LeftoverMode(opts));
            w.WriteEndObject();
            w.WriteStartArray("bin_types");
            foreach (var o in opts)
            {
                w.WriteStartObject();
                w.WriteString("type", "rectangle");
                w.WriteNumber("width", o.Width);
                w.WriteNumber("height", o.Height);
                w.WriteNumber("copies", binCopies);
                w.WriteNumber("item_bin_minimum_spacing", margin);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("item_types");
            foreach (var item in items)
            {
                w.WriteStartObject();
                w.WriteNumber("copies", item.Part.Quantity);
                w.WriteStartArray("allowed_rotations");
                foreach (var a in item.Angles)
                {
                    WriteRotation(w, a, false);
                    if (item.Mirror) WriteRotation(w, a, true);
                }
                w.WriteEndArray();
                w.WriteStartArray("shapes");
                foreach (var (outer, holes) in Classify(item.Rings))
                {
                    w.WriteStartObject();
                    WritePolygon(w, outer);
                    if (holes.Count > 0)
                    {
                        w.WriteStartArray("holes");
                        foreach (var h in holes) { w.WriteStartObject(); WritePolygon(w, h); w.WriteEndObject(); }
                        w.WriteEndArray();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteRotation(Utf8JsonWriter w, int angle, bool mirror)
    {
        w.WriteStartObject();
        w.WriteNumber("start", angle);
        w.WriteNumber("end", angle);
        if (mirror) w.WriteBoolean("mirror", true);
        w.WriteEndObject();
    }

    private static void WritePolygon(Utf8JsonWriter w, List<Point2D> ring)
    {
        w.WriteString("type", "polygon");
        w.WriteStartArray("vertices");
        foreach (var p in ring)
        {
            w.WriteStartObject();
            w.WriteNumber("x", Math.Round(p.X, 6));
            w.WriteNumber("y", Math.Round(p.Y, 6));
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    /// <summary>Even/odd nesting depth: even depth = exterior, odd depth = hole of the nearest enclosing exterior.
    /// All rings are returned counter-clockwise without duplicate vertices.</summary>
    internal static List<(List<Point2D> Outer, List<List<Point2D>> Holes)> Classify(List<List<Point2D>> rings)
        => ClassifyDepth(rings).Select(s => (s.Outer, s.Holes)).ToList();

    /// <summary><see cref="Classify"/> with the depth of every exterior: 0 for a piece of its own, 2 for an island inside
    /// a hole, and so on; for an island also that hole (its window), else null.</summary>
    internal static List<(List<Point2D> Outer, List<List<Point2D>> Holes, int Depth, List<Point2D>? Window)> ClassifyDepth(List<List<Point2D>> rings)
    {
        var clean = rings.Select(Clean).Where(r => r.Count >= 3 && Math.Abs(NestGeometry.Area(r)) > NestGeometry.Epsilon).ToList();
        var area = clean.Select(r => Math.Abs(NestGeometry.Area(r))).ToList();
        var parent = new int[clean.Count];
        var depth = new int[clean.Count];
        // Jüri 18.11 (P-RL-005: 21 531 kontuuri): võimalikud ümbritsejad kastide ruudustikust, mitte kõik paarid (23,7 s → < 1 s).
        var index = clean.Count > 32 ? RingBoxIndex.Of(clean) : null;
        for (int i = 0; i < clean.Count; i++)
        {
            parent[i] = -1;
            var probe = clean[i][0];
            var candidates = index?.Covering(probe.X, probe.Y) ?? Enumerable.Range(0, clean.Count).ToList();
            var containers = candidates
                .Where(j => j != i && area[j] > area[i] && NestGeometry.Contains(clean[j], probe)).ToList();
            depth[i] = containers.Count;
            if (containers.Count > 0) parent[i] = containers.OrderBy(j => area[j]).First();
        }
        var result = new List<(List<Point2D>, List<List<Point2D>>, int, List<Point2D>?)>();
        var position = new Dictionary<int, int>();
        for (int i = 0; i < clean.Count; i++)
            if (depth[i] % 2 == 0)
            {
                position[i] = result.Count;
                result.Add((Ccw(clean[i]), new(), depth[i], depth[i] > 0 && parent[i] >= 0 ? Ccw(clean[parent[i]]) : null));
            }
        for (int i = 0; i < clean.Count; i++)
            if (depth[i] % 2 == 1 && parent[i] >= 0 && position.TryGetValue(parent[i], out int k))
                result[k].Item2.Add(Ccw(clean[i]));
        return result;
    }

    /// <summary>Area, least width and diameter of a region: none of them changes when it is turned or mirrored, and a
    /// region inside another has at most the other's three.</summary>
    private readonly record struct RegionSize(double Area, double Width, double Diameter)
    {
        public static RegionSize Of(List<Point2D> ring, double area)
        {
            var (width, diameter) = Extent(ring);
            return new(area, width, diameter);
        }

        /// <summary>Could lie inside <paramref name="room"/>; with a tolerance in the room's favour (a part exactly as large
        /// as a hole – its own cut-out – stays nestable).</summary>
        public bool FitsIn(RegionSize room) => Within(Area, room.Area) && Within(Width, room.Width) && Within(Diameter, room.Diameter);

        public static bool Within(double piece, double room) => piece <= room + 1e-6 * Math.Max(1, room);
    }

    /// <summary>Jüri 02.11: the items with the orientations that give the same shape folded (<see cref="ShapeSymmetry.Fold"/> on the item's rings –
    /// the outline the solver gets, holes it keeps included, before the simplification, which need not keep the symmetry exactly): one angle of
    /// every class of equivalent angles (the one closest to 0°), and no mirror flag when the mirrored part is the same shape as a kept angle. A
    /// mirror-symmetric part whose mirrored orientations are not all among the angles may get the allowed angles that stand for them instead
    /// (multiples of the rotation step, within the part's allowed ranges, fitting a sheet) when that is fewer orientations. Only ever fewer:
    /// every angle stays an allowed one, and the solver's angle is the real part's angle (the shape there is the same), so the layout is read
    /// and checked with the real outline as before. <see cref="ItemType.PatternAngles"/> keeps the angles from before.</summary>
    internal static List<ItemType> WithSymmetry(IReadOnlyList<ItemType> items, (double Width, double Height, string Name)[] opts, NestRules rules, int rotStep)
    {
        var result = new List<ItemType>(items.Count);
        int step = Math.Clamp(rotStep, 1, 360);
        foreach (var item in items)
        {
            var symmetry = ShapeSymmetry.Of(item.Rings);
            int before = item.Orientations;
            if (!symmetry.Info.Any || item.Angles.Count == 0)
            {
                result.Add(item with { Symmetry = symmetry, OrientationsBefore = before });
                continue;
            }
            var part = item.Part;
            var ranges = rules.AnglesFor(part);
            // Jüri 18.11: mahtumiseks piisab välisservast (sama ümbritsev kast, avadega kuju on suure avade arvuga aeglane).
            bool MayAdd(int b) => b % step == 0 && AngleRanges.Contains(ranges, b)
                && opts.Any(o => NestGeometry.Fits(PartPlacement.Shape(part, b, false, false, rules.TrueShape, false), rules.Margin, rules.Margin, o.Width, o.Height, rules.Margin));
            var fold = symmetry.Fold(item.Angles, item.Mirror, step, MayAdd);
            result.Add(item with
            {
                Angles = fold.Angles, Mirror = fold.Mirror, PatternAngles = item.PatternAngles ?? item.Angles,
                Symmetry = symmetry, OrientationsBefore = before
            });
        }
        return result;
    }

    /// <summary>"orientations=40→4 symmetric: rot7 mirror " for the solver input line (before and after <see cref="WithSymmetry"/>; with several
    /// symmetric part types "symmetric: rot2 mirror ×3, rot7 mirror"); "orientations=12 " when nothing was folded.</summary>
    internal static string OrientationNote(IReadOnlyList<ItemType> items, IReadOnlyList<ItemType> solverItems)
    {
        int before = items.Sum(i => i.OrientationsBefore > 0 ? i.OrientationsBefore : i.Orientations), after = solverItems.Sum(i => i.Orientations);
        var kinds = items.Where(i => i.Symmetry?.Info.Any == true).GroupBy(i => i.Symmetry!.Info.Label).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Count() > 1 ? FormattableString.Invariant($"{g.Key} ×{g.Count()}") : g.Key).ToList();
        return FormattableString.Invariant($"orientations={(before != after ? before + "→" : string.Empty)}{after} ")
            + (kinds.Count > 0 ? "symmetric: " + string.Join(", ", kinds) + " " : string.Empty);
    }

    /// <summary>The items without the holes that no part of the list can be nested into; islands inside such a hole go
    /// with it. Provably safe, and otherwise the hole stays. Material of another part lies in a hole H only as whole
    /// shapes (an outer ring, minus its holes, that cannot cross H's edge), and a shape inside H has at most H's area,
    /// diameter and least width – whatever the angles, since none of them changes when a shape is turned:
    /// - a piece (an outer ring in no other ring of its part; the rest of the part moves with it) fits H;
    /// - or an island (an outer ring inside a hole W of its part, its window) fits H. Then either the shape around W lies
    ///   in H as well (a shape of its own, tested by itself), or H's part lies in W: the outer ring around H fits W
    ///   (e.g. a ring part around the island of a frame part's window).
    /// A hole for which none of these holds, for every shape of every part, is filled.
    /// The outer rings are never touched, so footprints, angles and the certificate's coordinates stay as they are.</summary>
    internal static List<ItemType> WithoutUselessHoles(IReadOnlyList<ItemType> items)
    {
        var shapes = items.Select(i => ClassifyDepth(i.Rings)).ToList();
        if (shapes.All(s => s.All(shape => shape.Holes.Count == 0))) return items.ToList();
        // Every shape: own area (its holes are not material) and the extent of its convex hull; an island also with its window.
        var pieces = new List<RegionSize>();
        var islands = new List<(RegionSize Island, RegionSize Window)>();
        foreach (var (outer, holes, depth, window) in shapes.SelectMany(s => s))
        {
            var size = RegionSize.Of(outer, Math.Max(0, Math.Abs(NestGeometry.Area(outer)) - holes.Sum(h => Math.Abs(NestGeometry.Area(h)))));
            if (depth == 0) pieces.Add(size);
            else if (window != null) islands.Add((size, RegionSize.Of(window, Math.Abs(NestGeometry.Area(window)))));
        }
        if (pieces.Count == 0) return items.ToList();
        var all = pieces.Concat(islands.Select(i => i.Island)).ToList();
        double leastArea = all.Min(p => p.Area), leastWidth = all.Min(p => p.Width), leastDiameter = all.Min(p => p.Diameter);
        bool Useful(List<Point2D> hole, List<Point2D> owner)
        {
            double area = Math.Abs(NestGeometry.Area(hole));
            if (!RegionSize.Within(leastArea, area)) return false; // smaller than the smallest shape: the common case, no geometry needed
            var room = RegionSize.Of(hole, area);
            if (!RegionSize.Within(leastWidth, room.Width) || !RegionSize.Within(leastDiameter, room.Diameter)) return false;
            foreach (var p in pieces)
                if (p.FitsIn(room)) return true;
            RegionSize? around = null; // the outer ring around the hole: its whole area lies in the window
            foreach (var (island, window) in islands)
                if (island.FitsIn(room) && (around ??= RegionSize.Of(owner, Math.Abs(NestGeometry.Area(owner)))).FitsIn(window))
                    return true;
            return false;
        }

        var result = new List<ItemType>(items.Count);
        for (int k = 0; k < items.Count; k++)
        {
            var dropped = shapes[k].SelectMany(s => s.Holes.Select(h => (Hole: h, Owner: s.Outer)))
                .Where(t => !Useful(t.Hole, t.Owner)).Select(t => t.Hole).ToList();
            if (dropped.Count == 0) { result.Add(items[k]); continue; }
            var gone = new HashSet<List<Point2D>>(dropped, ReferenceEqualityComparer.Instance);
            var kept = new List<List<Point2D>>();
            int holes = dropped.Count, vertices = dropped.Sum(h => h.Count);
            foreach (var (outer, shapeHoles, depth, _) in shapes[k])
            {
                // An island inside a filled hole is covered by the fill, with everything inside it.
                if (depth > 0 && dropped.Any(h => NestGeometry.Contains(h, outer[0])))
                {
                    var inner = shapeHoles.Where(h => !gone.Contains(h)).ToList();
                    holes += inner.Count;
                    vertices += outer.Count + inner.Sum(h => h.Count);
                    continue;
                }
                kept.Add(outer);
                kept.AddRange(shapeHoles.Where(h => !gone.Contains(h)));
            }
            result.Add(items[k] with
            {
                Rings = kept, AllRings = items[k].BoundRings,
                HolesDropped = items[k].HolesDropped + holes, VerticesDropped = items[k].VerticesDropped + vertices
            });
        }
        return result;
    }

    /// <summary>Least width (the smallest extent over all directions) and diameter (the largest distance between two
    /// points) of a ring's convex hull. Neither changes when the ring is turned or mirrored.</summary>
    internal static (double Width, double Diameter) Extent(IReadOnlyList<Point2D> ring)
    {
        var hull = Hull(ring);
        int n = hull.Count;
        double diameter = 0, width = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % n];
            double ex = b.X - a.X, ey = b.Y - a.Y, length = Math.Sqrt(ex * ex + ey * ey), far = 0;
            for (int j = 0; j < n; j++)
            {
                double dx = hull[j].X - a.X, dy = hull[j].Y - a.Y;
                diameter = Math.Max(diameter, dx * dx + dy * dy);
                if (length > 0) far = Math.Max(far, Math.Abs(ex * dy - ey * dx) / length);
            }
            if (length > 0) width = Math.Min(width, far);
        }
        return (n < 3 || width == double.MaxValue ? 0 : width, Math.Sqrt(diameter));
    }

    /// <summary>Convex hull (monotone chain), counter-clockwise, without collinear points.</summary>
    private static List<Point2D> Hull(IReadOnlyList<Point2D> ring)
    {
        var points = ring.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (points.Count < 3) return points;
        static double Cross(Point2D o, Point2D a, Point2D b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<Point2D>(points.Count + 1);
        foreach (var p in points)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        int lower = hull.Count + 1;
        for (int i = points.Count - 2; i >= 0; i--)
        {
            var p = points[i];
            while (hull.Count >= lower && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    private static List<Point2D> Clean(List<Point2D> ring)
    {
        var r = new List<Point2D>(ring.Count);
        foreach (var p in ring)
            if (r.Count == 0 || Math.Abs(r[^1].X - p.X) > 1e-9 || Math.Abs(r[^1].Y - p.Y) > 1e-9) r.Add(p);
        while (r.Count > 1 && Math.Abs(r[0].X - r[^1].X) <= 1e-9 && Math.Abs(r[0].Y - r[^1].Y) <= 1e-9) r.RemoveAt(r.Count - 1);
        return r;
    }

    private static List<Point2D> Ccw(List<Point2D> ring)
    {
        if (NestGeometry.Area(ring) >= 0) return ring;
        var r = ring.ToList(); r.Reverse(); return r;
    }

    /// <summary>Block size the certificate file is read in.</summary>
    private const int CertificateBufferBytes = 1 << 18;

    /// <summary>Longest single JSON value (a name, number or string) a certificate may hold.</summary>
    private const int CertificateTokenBytes = 1 << 26;

    /// <summary>JSON tokens of a certificate, from memory or from a stream read block by block: a certificate can be
    /// hundreds of megabytes (the solver writes every placed outline) and only the placements are kept.</summary>
    private ref struct CertificateTokens
    {
        private Utf8JsonReader _reader;
        private readonly Stream? _stream;
        private byte[] _buffer;
        private int _length; // bytes of the buffer the current reader was given
        private bool _final;

        public CertificateTokens(ReadOnlySpan<byte> json)
        {
            _stream = null;
            _buffer = Array.Empty<byte>();
            _length = 0;
            _final = true;
            _reader = new Utf8JsonReader(json, isFinalBlock: true, state: default);
        }

        public CertificateTokens(Stream stream, int bufferBytes)
        {
            var buffer = new byte[bufferBytes];
            int length = Fill(stream, buffer, 0, out bool final);
            var preamble = Encoding.UTF8.Preamble;
            if (buffer.AsSpan(0, length).StartsWith(preamble))
            {
                length -= preamble.Length;
                Buffer.BlockCopy(buffer, preamble.Length, buffer, 0, length);
            }
            _stream = stream;
            _buffer = buffer;
            _length = length;
            _final = final;
            _reader = new Utf8JsonReader(buffer.AsSpan(0, length), final, default);
        }

        public JsonTokenType TokenType => _reader.TokenType;

        /// <summary>Next token; false at the end of the document. Incomplete JSON throws <see cref="JsonException"/>.</summary>
        public bool Read()
        {
            while (!_reader.Read())
            {
                if (_final) return false;
                More();
            }
            return true;
        }

        public bool NameIs(ReadOnlySpan<byte> utf8) => _reader.ValueTextEquals(utf8);
        public int GetInt32() => _reader.GetInt32();
        public double GetDouble() => _reader.GetDouble();

        /// <summary>After a value's first token: moves to the value's last token (nothing to do for a number or a string).</summary>
        public void Skip()
        {
            if (_reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray)) return;
            int depth = _reader.CurrentDepth;
            do
            {
                if (!Read()) throw new JsonException("Lahendaja tulemus lõpeb poole pealt.");
            }
            while (_reader.CurrentDepth > depth);
        }

        /// <summary>Moves the unread rest to the start of the buffer and reads on from the stream.</summary>
        private void More()
        {
            int consumed = (int)_reader.BytesConsumed, rest = _length - consumed;
            var state = _reader.CurrentState;
            if (rest == _buffer.Length)
            {
                // One value is longer than the buffer.
                if (_buffer.Length >= CertificateTokenBytes) throw new JsonException("Lahendaja tulemuses on liiga pikk väärtus.");
                var larger = new byte[_buffer.Length * 2];
                Buffer.BlockCopy(_buffer, consumed, larger, 0, rest);
                _buffer = larger;
            }
            else if (rest > 0) Buffer.BlockCopy(_buffer, consumed, _buffer, 0, rest);
            _length = rest + Fill(_stream!, _buffer, rest, out _final);
            _reader = new Utf8JsonReader(_buffer.AsSpan(0, _length), _final, state);
        }

        /// <summary>Fills the buffer from <paramref name="offset"/> on; <paramref name="final"/> when the stream has ended.</summary>
        private static int Fill(Stream stream, byte[] buffer, int offset, out bool final)
        {
            int total = 0;
            final = false;
            while (offset + total < buffer.Length)
            {
                int n = stream.Read(buffer, offset + total, buffer.Length - offset - total);
                if (n == 0) { final = true; break; }
                total += n;
            }
            return total;
        }
    }

    /// <summary>Maps the solver transform (mirror about Y, rotate CCW about the origin, translate) onto
    /// <see cref="PartPlacement"/>: X/Y is the lower-left corner of the placed footprint.
    /// Streams the JSON and skips the outlines the solver writes for every item, so a large certificate is read
    /// quickly and a stop request is noticed while reading.</summary>
    internal static List<NestSheet> ReadCertificate(ReadOnlySpan<byte> json, List<ItemType> items,
        (double Width, double Height, string Name)[] opts, CancellationToken ct)
    {
        if (json.StartsWith(Encoding.UTF8.Preamble)) json = json[Encoding.UTF8.Preamble.Length..];
        var tokens = new CertificateTokens(json);
        return ReadCertificate(ref tokens, items, opts, ct);
    }

    /// <summary>As above, from a file or another stream, in blocks: memory use does not grow with the certificate's size.</summary>
    internal static List<NestSheet> ReadCertificate(Stream stream, List<ItemType> items,
        (double Width, double Height, string Name)[] opts, CancellationToken ct)
    {
        var tokens = new CertificateTokens(stream, CertificateBufferBytes);
        return ReadCertificate(ref tokens, items, opts, ct);
    }

    private static List<NestSheet> ReadCertificate(ref CertificateTokens reader, List<ItemType> items,
        (double Width, double Height, string Name)[] opts, CancellationToken ct)
    {
        var sheets = new List<NestSheet>();
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Lahendaja tulemus pole JSON-objekt.");
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool isBins = reader.NameIs("bins"u8);
            reader.Read();
            if (!isBins || reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
            while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
            {
                ct.ThrowIfCancellationRequested();
                int? binId = null;
                int copies = 1;
                var placed = new List<(int Id, double Angle, bool Mirror, double X, double Y)>();
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.NameIs("id"u8)) { reader.Read(); binId = reader.GetInt32(); }
                    else if (reader.NameIs("copies"u8)) { reader.Read(); copies = Math.Max(1, reader.GetInt32()); }
                    else if (reader.NameIs("items"u8))
                    {
                        reader.Read();
                        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("items puudub.");
                        while (reader.Read() && reader.TokenType == JsonTokenType.StartObject)
                        {
                            if (placed.Count % 256 == 255) ct.ThrowIfCancellationRequested();
                            int? id = null;
                            double? angle = null, x = null, y = null;
                            bool mirror = false;
                            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                            {
                                if (reader.NameIs("id"u8)) { reader.Read(); id = reader.GetInt32(); }
                                else if (reader.NameIs("angle"u8)) { reader.Read(); angle = reader.GetDouble(); }
                                else if (reader.NameIs("mirror"u8)) { reader.Read(); mirror = reader.TokenType == JsonTokenType.True; }
                                else if (reader.NameIs("x"u8)) { reader.Read(); x = reader.GetDouble(); }
                                else if (reader.NameIs("y"u8)) { reader.Read(); y = reader.GetDouble(); }
                                else { reader.Read(); reader.Skip(); } // item_shapes: the placed outline, not needed
                            }
                            placed.Add((id ?? throw new KeyNotFoundException("id"), angle ?? throw new KeyNotFoundException("angle"),
                                mirror, x ?? throw new KeyNotFoundException("x"), y ?? throw new KeyNotFoundException("y")));
                        }
                    }
                    else { reader.Read(); reader.Skip(); }
                }
                var opt = opts[binId ?? throw new KeyNotFoundException("id")];
                var sheet = new NestSheet { Width = opt.Width, Height = opt.Height, SheetName = opt.Name,
                    RepeatCount = copies, Index = sheets.Count,
                    // 2.7.31: suund ainult siis, kui kasutaja selle valis (Auto = senine, lehe kuju järgi).
                    RemnantAlongX = NestLayingScope.Direction == NestLayingDirection.Auto ? null
                        : NestLayingScope.RemnantAlongX(opt.Width, opt.Height, NestLayingScope.Direction) };
                foreach (var (id, angle, mirror, tx, ty) in placed)
                {
                    var item = items[id];
                    double rad = angle * Math.PI / 180, cs = Math.Cos(rad), sn = Math.Sin(rad);
                    double minX = double.MaxValue, minY = double.MaxValue;
                    foreach (var p in item.Rings.SelectMany(r => r))
                    {
                        double px = mirror ? -p.X : p.X, py = p.Y;
                        minX = Math.Min(minX, px * cs - py * sn + tx);
                        minY = Math.Min(minY, px * sn + py * cs + ty);
                    }
                    var pp = new PlacedPart { Part = CloneSingle(item.Part), X = minX, Y = minY, SheetIndex = sheet.Index };
                    PartPlacement.Apply(pp, angle, mirror, false);
                    sheet.PlacedParts.Add(pp);
                }
                if (sheet.PlacedParts.Count > 0) sheets.Add(sheet);
            }
        }
        return sheets;
    }

    private static Part CloneSingle(Part p) => new()
    {
        Id = p.Id, Name = p.Name, WidthMm = p.WidthMm, HeightMm = p.HeightMm,
        ThicknessMm = p.ThicknessMm, Quantity = 1, MaterialKey = p.MaterialKey,
        PerimeterMm = p.PerimeterMm, PierceCount = p.PierceCount, ColorIndex = p.ColorIndex,
        FilePath = p.FilePath, Outlines = p.Outlines, Contours = p.Contours, Operations = p.Operations,
        OpenCutPaths = PartPathGeometry.CopyAll(p.OpenCutPaths), EngravingPaths = PartPathGeometry.CopyAll(p.EngravingPaths),
        UnitPrice = p.UnitPrice, TotalPrice = p.TotalPrice, CutTimeMin = p.CutTimeMin,
        CutTimeStatus = p.CutTimeStatus, WeightKg = p.WeightKg, OperationsPrice = p.OperationsPrice,
        SourceType = p.SourceType, SourceMeta = p.SourceMeta,
        Mirrorable = p.Mirrorable, TwinLineSetting = p.TwinLineAllowed,
        MicrotabsEnabled = p.MicrotabsEnabled, MicrotabCount = p.MicrotabCount,
        MicrotabSpacingMm = p.MicrotabSpacingMm, IncludeInterior = p.IncludeInterior,
        AllowedAngles = p.AllowedAngles, AllowPartsInHoles = p.AllowPartsInHoles
    };
}
