using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>One nesting job. Every returned or reported layout satisfies <see cref="Rules"/>.</summary>
/// <param name="TimeLimitSeconds">Hard wall-clock budget for the whole job (all material groups), at most 300 s.</param>
/// <param name="UseFullTime">False: each material group gets an automatic budget by size and may finish early.
/// True: the whole budget is shared between groups by part count, for the best layout.</param>
/// <param name="PatienceSeconds">Without <paramref name="UseFullTime"/>: a material group ends when its best layout has not
/// improved for this long (and for at least half of the group's elapsed time). 0 turns it off. In both modes a group
/// ends as soon as all its parts are placed on the least sheet area their own area allows.</param>
public sealed record NestRequest(
    IReadOnlyList<Part> Parts,
    IReadOnlyList<(double Width, double Height, string Name)> Sheets,
    NestRules Rules,
    int RotationStepDeg,
    double TimeLimitSeconds = NestRequest.MaxTimeLimitSeconds,
    bool UseFullTime = false,
    double PatienceSeconds = NestRequest.DefaultPatienceSeconds)
{
    public const double MaxTimeLimitSeconds = 300;
    public const double DefaultPatienceSeconds = 10;

    /// <summary>Optional sink for diagnostics lines: for every solver run its command line, PID, work folder and input size
    /// (part types, copies, rings, vertices, holes left out), a heartbeat (elapsed time, solver alive, solver memory,
    /// certificate size and state, memory of this process, free memory of the PC), and the end (exit code, ended by
    /// itself or by the deadline / Stop / cancel / memory limit, last lines of stderr); also leftover work folders of
    /// earlier, crashed runs. One line per call, no line breaks. Called from worker threads; what it throws is ignored.</summary>
    public Action<string>? Diagnostics { get; init; }

    /// <summary>Optional folder for the evidence of a failed solver run (no layout, engine error, memory limit,
    /// unreadable result, exception): <c>input.json</c>, <c>run.txt</c> (command line, end, exit code, last lines of stderr
    /// and stdout) and the certificate when it is small, in one sub-folder per run. Created only when there is something
    /// to keep; at most <see cref="MaxFailedRuns"/> runs per job.</summary>
    public string? FailedRunDir { get; init; }

    /// <summary>Most runs of one job whose evidence is kept in <see cref="FailedRunDir"/>.</summary>
    public const int MaxFailedRuns = 4;

    /// <summary>Most memory (MB) the solver process may use; above it the run is stopped and the outcome says
    /// <see cref="NestEndReason.MemoryLimit"/>. Null (the default): the smaller of half the PC's memory and the free
    /// memory less 1 GB, at least 512 MB.</summary>
    public double? SolverMemoryLimitMb { get; init; }

    /// <summary>Priority class of the solver process; null (the default) leaves it as the app's. A lower priority keeps
    /// the PC usable while the solver uses every core.</summary>
    public System.Diagnostics.ProcessPriorityClass? SolverPriority { get; init; }

    /// <summary>Processor affinity mask of the solver process (bit n = logical processor n); 0 (the default) leaves every
    /// processor to it. The solver has no thread-count option of its own: it starts as many threads as it sees processors.</summary>
    public long SolverAffinityMask { get; init; }

    /// <summary>Seconds between the heartbeat lines of a running solver in <see cref="Diagnostics"/>; 0 turns them off,
    /// null (the default) uses the service's interval (10 s).</summary>
    public double? HeartbeatSeconds { get; init; }

    /// <summary>2.7.27 (Jüri L9: "always the larger sheet first, then the smaller"): false (the default) – several sheet sizes go
    /// to the engine from the largest to the smallest by area (the solver's tree search uses them in the order it gets them);
    /// true – in the order of <see cref="Sheets"/>, because the user chose one (nesting page: "Peamine esimesena",
    /// "Väikseim esimesena").</summary>
    public bool KeepSheetOrder { get; init; }

    /// <summary>Jüri 02.11: kiire nesting – esimene kehtiv paigutus umbes 10 s jooksul (nurgad ainult 0° ja 180°, kui detail nii mahub;
    /// jämedam kontuur mootorile; ühe tüübi paljud eksemplarid ühe lehe mustrina korratult; aja lõpus ridadesse varupaigutus).
    /// <see cref="TimeLimitSeconds"/> ja <see cref="UseFullTime"/> ei kehti (need on „Täpsem nesting” jaoks). False (vaikimisi) = täis otsing.</summary>
    public bool Quick { get; init; }

    /// <summary>Jüri 10.11 (jäägiladu): ainult üks leht – <see cref="Sheets"/>[0] täidetakse võimalikult suure detailide pinnaga (mootori
    /// knapsack), mis ei mahu, jääb paigutamata (kutsuja nestib selle edasi). Laojääki on täpselt üks (<see cref="RemnantFirstNesting"/>).
    /// Teenus, mis seda ei toeta, võib tagastada ka mitu lehte: kutsuja võtab neist kõige täisama.</summary>
    public bool SingleSheet { get; init; }
}

/// <summary>Best validated layout so far. <see cref="Sheets"/> is a fresh snapshot the receiver may keep.</summary>
/// <param name="Stage">Material group, and while a group runs its least used sheet's remnant (e.g. "jääk 1415×1500 mm")
/// and what the search is doing.</param>
/// <param name="LayoutChanged">False for a status-only report: same layout as before, new <see cref="Stage"/> text
/// (e.g. how long the search has gone without an improvement).</param>
public sealed record NestProgress(IReadOnlyList<NestSheet> Sheets, int PlacedCount, int RequiredCount,
    TimeSpan Elapsed, string Stage, bool LayoutChanged = true);

/// <summary>Why a job's result is empty or incomplete, apart from what is wrong with single parts
/// (<see cref="NestSkipReason.InvalidGeometry"/>, <see cref="NestSkipReason.NoFit"/>, <see cref="NestSkipReason.NotPlaced"/>).</summary>
public enum NestEndReason
{
    /// <summary>Nothing went wrong with the run itself.</summary>
    None,
    /// <summary>The time limit ended before the first layout, or before every part was placed.</summary>
    TimeLimit,
    /// <summary>The user pressed Stop before the first layout, or before every part was placed.</summary>
    UserStop,
    /// <summary>The solver process ended by itself without a (complete) layout: see <see cref="NestOutcome.SolverExitCode"/>
    /// and <see cref="NestOutcome.SolverErrorTail"/>.</summary>
    EngineExit,
    /// <summary>The solver wrote a result that could not be read.</summary>
    CertificateUnreadable,
    /// <summary>The solver was stopped because it used more memory than allowed (<see cref="NestRequest.SolverMemoryLimitMb"/>), or it
    /// ran out of memory itself (its own "bad allocation", std::bad_alloc, exit code 1; the exit code and the engine's text are then
    /// in <see cref="NestOutcome.SolverExitCode"/> and <see cref="NestOutcome.SolverErrorTail"/>).</summary>
    MemoryLimit
}

public enum NestSkipReason
{
    /// <summary>The outline cannot be used (no area, bad coordinates, crosses or touches itself); the rest of the job still runs.</summary>
    InvalidGeometry,
    /// <summary>Fits no sheet at any allowed angle.</summary>
    NoFit,
    /// <summary>The user stopped or the time budget ended first.</summary>
    TimeBudget,
    /// <summary>The engine finished without placing it.</summary>
    NotPlaced,
    /// <summary>The engine failed on this part's material group; the other groups are still nested.</summary>
    EngineError
}

/// <summary>A quantity of one part that is missing from the result, and why.</summary>
public sealed record NestSkippedPart(Part Part, int Quantity, NestSkipReason Reason, string Message);

/// <param name="Removed">Parts the solver placed but the validator rejected; they count as not placed.</param>
/// <param name="Stopped">True when the user stopped or the time budget ended before the solver finished.</param>
public sealed record NestOutcome(IReadOnlyList<NestSheet> Sheets, IReadOnlyList<NestViolation> Removed,
    bool Stopped, TimeSpan Elapsed, string EngineName)
{
    /// <summary>Quantities not nested for another reason than <see cref="Removed"/>; empty when everything was placed.</summary>
    public IReadOnlyList<NestSkippedPart> Skipped { get; init; } = Array.Empty<NestSkippedPart>();

    /// <summary>The rules every sheet was built and checked with (gap, margin, angles, holes, mirror). Manual edits of this
    /// layout must use them, not whatever the page fields say later.</summary>
    public NestRules? Rules { get; init; }

    /// <summary>Per sheet, in <see cref="Sheets"/> order: used length along the long side and the remnant strip after it.</summary>
    public IReadOnlyList<SheetRemnant> Remnants => Sheets.Select(s => SheetRemnant.Of(s, Rules?.EffectiveGap ?? 0)).ToList();

    /// <summary>Final stage text per material group, e.g. "S355 3 mm: 5 lehte, viimane leht 1585 mm, jääk 1415×1500 mm".</summary>
    public string Stage { get; init; } = string.Empty;

    /// <summary>Why the result is empty or incomplete; <see cref="NestEndReason.None"/> when every part that can be nested
    /// was placed. With several material groups the most serious reason (memory limit, engine exit, unreadable result,
    /// user stop, time limit – in that order). <see cref="Stopped"/> alone does not tell a user stop from the time limit.</summary>
    public NestEndReason EndReason { get; init; }

    /// <summary>One sentence in Estonian for the status line and the log, e.g. "Ajalimiit sai täis enne esimest
    /// paigutust."; empty when <see cref="EndReason"/> is <see cref="NestEndReason.None"/>.</summary>
    public string EndReasonText { get; init; } = string.Empty;

    /// <summary>Exit code of the solver run behind <see cref="EndReason"/>; null when the app ended that run itself
    /// (deadline, Stop, memory limit) or no solver ran.</summary>
    public int? SolverExitCode { get; init; }

    /// <summary>Last lines of that run's stderr (at most 2000 characters).</summary>
    public string SolverErrorTail { get; init; } = string.Empty;

    /// <summary>Set when the layout is complete (<see cref="EndReason"/> is <see cref="NestEndReason.None"/>) but only because a
    /// smaller variant – one set nested and repeated – replaced a main search that had failed: <see cref="NestEndReason.MemoryLimit"/>,
    /// <see cref="NestEndReason.EngineExit"/> or <see cref="NestEndReason.CertificateUnreadable"/>. The layout is valid, but it may use
    /// more sheets than a full search would have found, so the page says so. <see cref="NestEndReason.None"/> otherwise (also for a
    /// main search that merely ran into its time limit: that is how the automatic time budget works).</summary>
    public NestEndReason RescuedFrom { get; init; }

    /// <summary>Jüri 10.11 (jäägiladu): märkused, mida leht näitab hoiatusena ka täieliku paigutuse juures (nt laojäägi käik lõppes mälupiiri
    /// või mootori veaga – jääk jäi kasutamata). Tühi = midagi pole.</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();
}

/// <summary>Nesting that reports improving, validated layouts while it runs.
/// <paramref name="stop"/> ends the search and returns the best layout so far;
/// <paramref name="cancel"/> abandons the job (throws <see cref="OperationCanceledException"/>).
/// The work runs off the caller's thread; <paramref name="progress"/> decides where reports are handled
/// (a <see cref="Progress{T}"/> created on the UI thread handles them there).</summary>
public interface IAnytimeNestingService
{
    Task<NestOutcome> NestAsync(NestRequest request, IProgress<NestProgress>? progress,
        CancellationToken stop, CancellationToken cancel);
}
