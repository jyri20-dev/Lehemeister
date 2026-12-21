using System.Diagnostics;
using System.Globalization;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>Arvuti andmed lehe „Jõudlus” jaoks (App-poolne SystemInfoProvider täidab; testid annavad kindlad arvud).</summary>
/// <param name="PhysicalMemoryBytes">arvuti füüsiline mälu baitides; 0 = ei õnnestunud lugeda</param>
/// <param name="FreeMemoryBytes">praegu vaba füüsiline mälu baitides</param>
/// <param name="LogicalCores">loogiliste tuumade arv; 0 = teadmata</param>
/// <param name="GpuNames">graafikakaartide nimed (tühi = ei õnnestunud lugeda)</param>
/// <param name="RenderTier">WPF renderdusaste 0–2 (<c>RenderCapability.Tier &gt;&gt; 16</c>)</param>
/// <param name="ProcessRenderMode">praegune <c>RenderOptions.ProcessRenderMode</c> tekstina („Default” / „SoftwareOnly”)</param>
public sealed record SystemInfo(long PhysicalMemoryBytes, long FreeMemoryBytes, int LogicalCores,
    IReadOnlyList<string> GpuNames, int RenderTier, string ProcessRenderMode);

/// <summary>Nesting-mootori protsessi piirid ühe käivituse jaoks (<see cref="PerformanceSettings.NestLimits"/>).</summary>
/// <param name="MemoryLimitBytes">mälupiir baitides (vähemalt 512 MB)</param>
/// <param name="CpuCount">mitu loogilist tuuma mootor kasutada tohib (vähemalt 1)</param>
/// <param name="LogicalCores">arvuti loogiliste tuumade arv, mille järgi mask arvutati</param>
/// <param name="AffinityMask">protsessi afiinsusmask; 0 = maski ei seata (kõik tuumad või üle 64 tuuma)</param>
/// <param name="Priority">"normal" | "below_normal" | "idle"</param>
public sealed record NestProcessLimits(long MemoryLimitBytes, int CpuCount, int LogicalCores, long AffinityMask, string Priority)
{
    /// <summary>Mälupiir megabaitides (1 MB = 1 048 576 baiti) – <c>NestRequest</c> mälupiiri ühik.</summary>
    public double MemoryLimitMb => MemoryLimitBytes / (double)PerformanceSettings.BytesPerMb;

    /// <summary>Mälupiir täisarvuna mebibaitides, ümardatud lähima täisarvuni (pool üles) – nii nagu nestingu teenuse logirida
    /// (<c>memory_limit=1280MB</c>), et lehe RUN START rida ja teenuse read näitaksid sama arvu.</summary>
    public int SolverMemoryLimitMiB => (int)Math.Min(int.MaxValue, (MemoryLimitBytes + PerformanceSettings.BytesPerMb / 2) / PerformanceSettings.BytesPerMb);

    /// <summary>Prioriteet Windowsi prioriteediklassina.</summary>
    public ProcessPriorityClass PriorityClass => PerformanceSettings.NormalizePriority(Priority) switch
    {
        PerformanceSettings.PriorityNormal => ProcessPriorityClass.Normal,
        PerformanceSettings.PriorityIdle => ProcessPriorityClass.Idle,
        _ => ProcessPriorityClass.BelowNormal,
    };

    /// <summary>Üks rida nestingu logisse, nt „mälupiir 8192 MB, loogilisi tuumi 6/20 (mask 0x3F), prioriteet idle”.</summary>
    public string ToLogLine()
        => $"mälupiir {SolverMemoryLimitMiB} MB, loogilisi tuumi {CpuCount}/{LogicalCores}"
           + (AffinityMask == 0 ? " (maski ei seata)" : $" (mask 0x{AffinityMask:X})") + $", prioriteet {PerformanceSettings.NormalizePriority(Priority)}";
}

/// <summary>
/// 2.7.17 jõudluse seaded (Seaded → „Jõudlus”, settings.json võtmed <c>perf_*</c>): puhtad arvutused ilma WPF-i ja failideta.
/// <list type="bullet">
/// <item>Nesting-mootor (PackingSolver, <c>packingsolver_irregular.exe</c>) on protsessoriprogramm: graafikakaarti ta ei kasuta ja
///   lõimede arvu võtit tal ei ole. Kiirust ja arvuti kasutatavust mõjutavad talle antud tuumad (protsessi afiinsusmask), protsessi
///   prioriteet ja mälupiir (mootori enda <c>--memory-limit &lt;MiB&gt;</c> + rakenduse valve).</item>
/// <item>Vahemikust väljas või tundmatu väärtus ei ole viga: kasutatakse lähimat lubatud väärtust või vaikeväärtust
///   (<c>ConfigValidator</c> hoiatab, laadija on leebe).</item>
/// <item>Graafikakaart joonistab ainult akent (WPF): <see cref="RenderMode"/> „software” sunnib tarkvaralise joonistamise,
///   „auto” ja „hardware” jätavad otsuse WPF-ile (riistvaralist joonistamist ei saa WPF-is peale sundida).</item>
/// </list>
/// </summary>
public static class PerformanceSettings
{
    // ── settings.json võtmed ─────────────────────────────────────────────────
    public const string KeyAppMemoryGb = "perf_app_memory_limit_gb";
    public const int AppMemoryGbMin=0, AppMemoryGbMax=256, AppMemoryGbDefault=0;
    public static long AppMemoryLimitBytes(int gb) => (long)Math.Clamp(gb,AppMemoryGbMin,AppMemoryGbMax)*1024*BytesPerMb;
    public const string KeyNestMemoryMode = "perf_nest_memory_mode";
    public const string KeyNestMemoryPct = "perf_nest_memory_pct";
    public const string KeyNestMemoryMb = "perf_nest_memory_mb";
    public const string KeyNestCpuMode = "perf_nest_cpu_mode";
    public const string KeyNestCpuCount = "perf_nest_cpu_count";
    public const string KeyNestCpuReserve = "perf_nest_cpu_reserve";
    public const string KeyNestPriority = "perf_nest_priority";
    public const string KeyRenderMode = "perf_render_mode";
    public const string KeyRedrawMinIntervalMs = "perf_redraw_min_interval_ms";
    public const string KeyLogHeartbeatS = "perf_log_heartbeat_s";
    public const string KeyFailedRunsKeep = "perf_failed_runs_keep";

    /// <summary>Kõik 12 võtit (failis kirjutamise järjekorras).</summary>
    public static readonly IReadOnlyList<string> Keys = new[]
    {
        KeyAppMemoryGb, KeyNestMemoryMode, KeyNestMemoryPct, KeyNestMemoryMb, KeyNestCpuMode, KeyNestCpuCount, KeyNestCpuReserve,
        KeyNestPriority, KeyRenderMode, KeyRedrawMinIntervalMs, KeyLogHeartbeatS, KeyFailedRunsKeep,
    };

    // ── Lubatud väärtused ────────────────────────────────────────────────────
    public const string MemoryAuto = "auto", MemoryPercent = "percent", MemoryMb = "mb";
    public const string CpuAuto = "auto", CpuCount = "count";
    public const string PriorityNormal = "normal", PriorityBelowNormal = "below_normal", PriorityIdle = "idle";
    public const string RenderAuto = "auto", RenderHardware = "hardware", RenderSoftware = "software";

    public static readonly IReadOnlyList<string> MemoryModes = new[] { MemoryAuto, MemoryPercent, MemoryMb };
    public static readonly IReadOnlyList<string> CpuModes = new[] { CpuAuto, CpuCount };
    public static readonly IReadOnlyList<string> Priorities = new[] { PriorityNormal, PriorityBelowNormal, PriorityIdle };
    public static readonly IReadOnlyList<string> RenderModes = new[] { RenderAuto, RenderHardware, RenderSoftware };

    // ── Vahemikud ja vaikeväärtused (üks allikas: ConfigValidator, vahekaart ja testid loevad siit) ──
    public const int MemoryPctMin = 10, MemoryPctMax = 90, MemoryPctDefault = 50;
    public const int MemoryMbMin = 512, MemoryMbMax = 262144, MemoryMbDefault = 4096;
    public const int CpuCountMin = 1, CpuCountMax = 256, CpuCountDefault = 4;
    public const int CpuReserveMin = 0, CpuReserveMax = 8, CpuReserveDefault = 1;
    public const int RedrawMsMin = 100, RedrawMsMax = 5000, RedrawMsDefault = 500;
    /// <summary>Elumärk: 0 = väljas, muidu <see cref="HeartbeatMin"/>–<see cref="HeartbeatMax"/> s.</summary>
    public const int HeartbeatOff = 0, HeartbeatMin = 5, HeartbeatMax = 600, HeartbeatDefault = 10;
    public const int FailedRunsMin = 0, FailedRunsMax = 50, FailedRunsDefault = 5;

    /// <summary>1 MB = 1 048 576 baiti (sama ühik, mida mootori <c>--memory-limit</c> ootab).</summary>
    public const long BytesPerMb = 1024L * 1024;
    /// <summary>Automaatne mälupiir jätab arvutile vähemalt nii palju vaba mälu (1 GB).</summary>
    public const long AutoFreeReserveBytes = 1024L * BytesPerMb;
    /// <summary>Automaatse mälupiiri alampiiri ülemine väärtus (2 GB): 8 GB või suurema mäluga arvutis on automaatne piir vähemalt
    /// nii suur (integraator 2.7.17, vt <see cref="AutoMemoryFloorBytes"/>).</summary>
    public const long AutoFloorMaxBytes = 4096L * BytesPerMb;
    /// <summary>Üle selle loogiliste tuumade arvu jagab Windows tuumad protsessorigruppidesse ja ühest 64-bitisest maskist ei piisa.</summary>
    public const int MaxAffinityCores = 64;

    private static readonly CultureInfo Estonian = CultureInfo.GetCultureInfo("et-EE");

    /// <summary>Compute from real RAM first, then cap by the aggregate job's remaining memory once.</summary>
    public static NestProcessLimits NestLimitsWithinBudget(AppSettings settings, long physical, long free, int cores, long? availableBudget)
    {
        var limits=NestLimits(settings,physical,free,cores);
        if(availableBudget is not long available)return limits;
        // Leave headroom for the UI/server, certificate reading and other inherited helpers.
        long ceiling=Math.Max(1,available-256L*BytesPerMb);
        return limits with { MemoryLimitBytes=Math.Min(limits.MemoryLimitBytes,ceiling) };
    }

    // ── Normaliseerimine ─────────────────────────────────────────────────────
    private static string Pick(IReadOnlyList<string> allowed, string? value, string fallback)
    {
        string v = (value ?? string.Empty).Trim();
        return allowed.FirstOrDefault(a => string.Equals(a, v, StringComparison.OrdinalIgnoreCase)) ?? fallback;
    }

    /// <summary>"auto" | "percent" | "mb"; tundmatu, tühi või null = "auto" (tõstutundetu, tühikud lubatud).</summary>
    public static string NormalizeMemoryMode(string? value) => Pick(MemoryModes, value, MemoryAuto);
    /// <summary>"auto" | "count"; tundmatu = "auto".</summary>
    public static string NormalizeCpuMode(string? value) => Pick(CpuModes, value, CpuAuto);
    /// <summary>"normal" | "below_normal" | "idle"; tundmatu = "below_normal".</summary>
    public static string NormalizePriority(string? value) => Pick(Priorities, value, PriorityBelowNormal);
    /// <summary>"auto" | "hardware" | "software"; tundmatu = "auto".</summary>
    public static string NormalizeRenderMode(string? value) => Pick(RenderModes, value, RenderAuto);

    private static AppSettings Or(AppSettings? s) => s ?? new AppSettings();

    // ── Mälu ─────────────────────────────────────────────────────────────────
    public static string NestMemoryMode(AppSettings s) => NormalizeMemoryMode(Or(s).PerfNestMemoryMode);
    /// <summary>Protsent vahemikku 10–90 surutuna.</summary>
    public static int NestMemoryPct(AppSettings s) => Math.Clamp(Or(s).PerfNestMemoryPct, MemoryPctMin, MemoryPctMax);
    /// <summary>Megabaidid vahemikku 512–262144 surutuna.</summary>
    public static int NestMemoryMb(AppSettings s) => Math.Clamp(Or(s).PerfNestMemoryMb, MemoryMbMin, MemoryMbMax);

    /// <summary>Nesting-mootori mälupiir baitides.
    /// <list type="bullet">
    /// <item>auto: <see cref="AutoMemoryLimitBytes"/> – väiksem kahest (50 % arvuti mälust või vaba mälu − 1 GB), kuid vähemalt
    ///   <see cref="AutoMemoryFloorBytes"/> (8 GB või suurema mäluga arvutis 2 GB);</item>
    /// <item>percent: <see cref="NestMemoryPct"/> % arvuti mälust (vaba mälu ei piira – kasutaja valik);</item>
    /// <item>mb: <see cref="NestMemoryMb"/> MB, kuid mitte üle arvuti mälu (teisest arvutist imporditud seade).</item>
    /// </list>
    /// Mitte kunagi alla 512 MB. Arvuti mälu teadmata (<paramref name="physicalBytes"/> ≤ 0): auto ja percent = 4096 MB, mb = seatud väärtus.</summary>
    public static long NestMemoryLimitBytes(AppSettings s, long physicalBytes, long freeBytes)
    {
        const long floor = MemoryMbMin * BytesPerMb;
        bool known = physicalBytes > 0;
        long limit;
        switch (NestMemoryMode(s))
        {
            case MemoryMb:
                limit = NestMemoryMb(s) * BytesPerMb;
                if (known) limit = Math.Min(limit, physicalBytes);
                break;
            case MemoryPercent:
                limit = known ? physicalBytes / 100 * NestMemoryPct(s) + physicalBytes % 100 * NestMemoryPct(s) / 100 : MemoryMbDefault * BytesPerMb;
                break;
            default:
                limit = AutoMemoryLimitBytes(physicalBytes, freeBytes);
                break;
        }
        return Math.Max(floor, limit);
    }

    /// <summary>Automaatse mälupiiri alampiir: väiksemas arvutis veerand mälust (vähemalt 512 MB); 8 GB või suurema mäluga
    /// arvutis seega 4 GB. Põhjus (integraator 2.7.17): koormatud arvutis on vaba mälu sageli ainult 2–7 GB (Windowsi „vaba” loeb ka
    /// ooteloendi), nii et „vaba − 1 GB” oleks 1 GB või vähem ja peataks tööd, mis varem töötasid (päris detailid pärast aukude
    /// parandust ~0,2 GB, päriselt pesitatavate aukudega detailid kuni ~1,5 GB). Arvuti kaitse jääb: mootor ei saa üle piiri ning
    /// teenus peatab mootori ka siis, kui arvuti vaba mälu langeb alla 384 MB. Arvuti mälu teadmata: 512 MB.</summary>
    public static long AutoMemoryFloorBytes(long physicalBytes)
        => physicalBytes <= 0 ? MemoryMbMin * BytesPerMb
            : physicalBytes >= 8192L * BytesPerMb ? AutoFloorMaxBytes
            : Math.Clamp(physicalBytes / 4, MemoryMbMin * BytesPerMb, AutoFloorMaxBytes);

    /// <summary>Automaatne mälupiir: väiksem kahest – 50 % arvuti mälust või vaba mälu − 1 GB –, kuid vähemalt
    /// <see cref="AutoMemoryFloorBytes"/>. Arvuti mälu teadmata: 4096 MB. Sama valemit kasutab nesting-teenus, kui päring mälupiiri ei
    /// anna (<c>PackingSolverNestingService.AutomaticMemoryLimitBytes</c>).</summary>
    public static long AutoMemoryLimitBytes(long physicalBytes, long freeBytes)
        => physicalBytes <= 0
            ? MemoryMbDefault * BytesPerMb
            : Math.Max(AutoMemoryFloorBytes(physicalBytes), Math.Min(physicalBytes / 2, Math.Max(0, freeBytes) - AutoFreeReserveBytes));

    /// <summary>Automaatses režiimis kehtib praegu alampiir (<see cref="AutoMemoryFloorBytes"/>): vaba mälu − 1 GB on sellest väiksem.
    /// Siis võib mootor kasutada rohkem, kui praegu vaba on (Windows vabastab selleks mälu teistelt programmidelt).</summary>
    public static bool AutoFloorApplies(AppSettings s, long physicalBytes, long freeBytes)
        => NestMemoryMode(s) == MemoryAuto && physicalBytes > 0
           && Math.Min(physicalBytes / 2, Math.Max(0, freeBytes) - AutoFreeReserveBytes) < AutoMemoryFloorBytes(physicalBytes);

    /// <summary><see cref="NestMemoryLimitBytes"/> megabaitides (mootori <c>--memory-limit</c> ja <c>NestRequest</c> mälupiiri ühik).</summary>
    public static double NestMemoryLimitMb(AppSettings s, long physicalBytes, long freeBytes)
        => NestMemoryLimitBytes(s, physicalBytes, freeBytes) / (double)BytesPerMb;

    // ── Protsessor ───────────────────────────────────────────────────────────
    public static string NestCpuMode(AppSettings s) => NormalizeCpuMode(Or(s).PerfNestCpuMode);
    /// <summary>Arvutile jäetavate tuumade arv vahemikku 0–8 surutuna.</summary>
    public static int NestCpuReserve(AppSettings s) => Math.Clamp(Or(s).PerfNestCpuReserve, CpuReserveMin, CpuReserveMax);

    /// <summary>Mitu loogilist tuuma mootor kasutada tohib: auto = kõik miinus reserv, count = seatud arv (1–256), kuid mitte üle
    /// arvuti tuumade. Mitte kunagi alla 1; <paramref name="logicalCores"/> ≤ 0 (teadmata) loetakse üheks tuumaks.</summary>
    public static int NestCpuCount(AppSettings s, int logicalCores)
    {
        int cores = Math.Max(1, logicalCores);
        int wanted = NestCpuMode(s) == CpuCount
            ? Math.Clamp(Or(s).PerfNestCpuCount, CpuCountMin, CpuCountMax)
            : cores - NestCpuReserve(s);
        return Math.Clamp(wanted, 1, cores);
    }

    /// <summary>Mootori protsessi afiinsusmask (<c>Process.ProcessorAffinity</c>): <see cref="NestCpuCount"/> madalaimat
    /// <b>loogilist</b> tuuma (bitid 0…n−1; hübriidprotsessoril on need jõudlustuumad). Hüperlõimega protsessoril on naaberbitid
    /// sama füüsilise tuuma kaks lõime: 4 loogilist tuuma = mask 0xF = 2 füüsilist tuuma. Seepärast räägivad vahekaart, selgitav rida
    /// ja logirida loogilistest tuumadest, mitte füüsilistest. 0 = maski ei seata: kõik tuumad on lubatud, tuumade arv on
    /// teadmata või arvutis on üle 64 loogilise tuuma (protsessorigrupid – üks mask ei kata arvutit, piirang jääks valeks).</summary>
    public static long NestAffinityMask(AppSettings s, int logicalCores)
    {
        if (logicalCores < 1 || logicalCores > MaxAffinityCores) return 0;
        int n = NestCpuCount(s, logicalCores);
        if (n >= logicalCores) return 0;
        return (1L << n) - 1;      // n ≤ 63, märgibitt jääb puutumata
    }

    /// <summary>Mootori protsessi prioriteet normaliseeritult: "normal" | "below_normal" | "idle".</summary>
    public static string NestPriority(AppSettings s) => NormalizePriority(Or(s).PerfNestPriority);

    /// <summary><see cref="NestPriority"/> Windowsi prioriteediklassina.</summary>
    public static ProcessPriorityClass NestPriorityClass(AppSettings s) => NestPriority(s) switch
    {
        PriorityNormal => ProcessPriorityClass.Normal,
        PriorityIdle => ProcessPriorityClass.Idle,
        _ => ProcessPriorityClass.BelowNormal,
    };

    /// <summary>Ühe nestingu käivituse piirid seadetest ja arvuti andmetest: mälupiir (<see cref="NestMemoryLimitBytes"/>), tuumade arv
    /// (<see cref="NestCpuCount"/>), afiinsusmask (<see cref="NestAffinityMask"/>) ja prioriteet (<see cref="NestPriority"/>). Arvutatakse
    /// käivituse hetkel (vaba mälu muutub) ja antakse teenusele ühe kirjena.</summary>
    public static NestProcessLimits NestLimits(AppSettings s, long physicalBytes, long freeBytes, int logicalCores)
        => new(NestMemoryLimitBytes(s, physicalBytes, freeBytes), NestCpuCount(s, logicalCores), Math.Max(1, logicalCores),
            NestAffinityMask(s, logicalCores), NestPriority(s));

    /// <summary>Seab käivitatud mootori protsessile prioriteedi ja afiinsusmaski (kohe pärast <c>Process.Start</c>; hiljem loodud
    /// lõimed pärivad protsessi maski). Ei viska kunagi: tulemus on logirida, viga (protsess juba lõppenud, õigused) on selles kirjas.</summary>
    public static string ApplyToProcess(Process process, AppSettings s, int logicalCores)
        => ApplyToProcess(process, NestLimits(s, 0, 0, logicalCores));

    /// <summary>Sama valmis piiridega (<see cref="NestLimits"/>): prioriteet ja afiinsusmask; mälupiiri protsessile ei seata –
    /// see antakse mootorile võtmega <c>--memory-limit</c> ja seda valvab rakendus.</summary>
    public static string ApplyToProcess(Process process, NestProcessLimits limits)
    {
        if (process == null) return "protsessi piiranguid ei seatud: protsess puudub";
        ArgumentNullException.ThrowIfNull(limits);
        string priority = NormalizePriority(limits.Priority);
        long mask = limits.AffinityMask;
        int logicalCores = limits.LogicalCores;
        var parts = new List<string>();
        try
        {
            process.PriorityClass = limits.PriorityClass;
            parts.Add($"prioriteet {priority}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or PlatformNotSupportedException)
        {
            parts.Add($"prioriteeti {priority} ei seatud ({ex.Message})");
        }
        if (mask == 0)
            parts.Add($"loogilised tuumad piiramata ({Math.Max(1, logicalCores)})");
        else if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            try
            {
                process.ProcessorAffinity = (IntPtr)mask;
                parts.Add($"loogilisi tuumi {limits.CpuCount}/{logicalCores} (mask 0x{mask:X})");
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or PlatformNotSupportedException)
            {
                parts.Add($"afiinsusmaski 0x{mask:X} ei seatud ({ex.Message})");
            }
        }
        else parts.Add("afiinsusmaski see platvorm ei toeta");
        return string.Join(", ", parts);
    }

    // ── Graafika, joonistamine ja logi ───────────────────────────────────────
    /// <summary>Akna joonistamise režiim normaliseeritult: "auto" | "hardware" | "software".</summary>
    public static string RenderMode(AppSettings s) => NormalizeRenderMode(Or(s).PerfRenderMode);
    /// <summary>Nestingu vahetulemuste ümberjoonistuste vähim vahe (100–5000 ms).</summary>
    public static int RedrawMinIntervalMs(AppSettings s) => Math.Clamp(Or(s).PerfRedrawMinIntervalMs, RedrawMsMin, RedrawMsMax);
    /// <summary>Nestingu logi elumärgi vahe sekundites: 0 (ka negatiivne) = väljas, muidu 5–600.</summary>
    public static int LogHeartbeatSeconds(AppSettings s)
    {
        int v = Or(s).PerfLogHeartbeatS;
        return v <= 0 ? HeartbeatOff : Math.Clamp(v, HeartbeatMin, HeartbeatMax);
    }
    /// <summary>Mitu ebaõnnestunud nestingu tõendikausta alles hoitakse (0–50).</summary>
    public static int FailedRunsKeep(AppSettings s) => Math.Clamp(Or(s).PerfFailedRunsKeep, FailedRunsMin, FailedRunsMax);

    /// <summary>Kõik 11 jõudluse seadet koodi vaikeväärtustele (nupp „Taasta vaikeväärtused”); muid seadeid ei puuduta.</summary>
    public static void ResetToDefaults(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var d = new AppSettings();
        s.PerfNestMemoryMode = d.PerfNestMemoryMode;
        s.PerfNestMemoryPct = d.PerfNestMemoryPct;
        s.PerfNestMemoryMb = d.PerfNestMemoryMb;
        s.PerfNestCpuMode = d.PerfNestCpuMode;
        s.PerfNestCpuCount = d.PerfNestCpuCount;
        s.PerfNestCpuReserve = d.PerfNestCpuReserve;
        s.PerfNestPriority = d.PerfNestPriority;
        s.PerfRenderMode = d.PerfRenderMode;
        s.PerfRedrawMinIntervalMs = d.PerfRedrawMinIntervalMs;
        s.PerfLogHeartbeatS = d.PerfLogHeartbeatS;
        s.PerfFailedRunsKeep = d.PerfFailedRunsKeep;
    }

    // ── Selgitavad read („mida see praegu tähendab”) ─────────────────────────
    private static bool English(string? lang) => string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);

    /// <summary>Mälumaht loetavalt: alla 1 GB megabaitides („512 MB”), muidu gigabaitides ühe komakohaga („16,0 GB” / „16.0 GB”).</summary>
    public static string FormatBytes(long bytes, string? lang)
    {
        var culture = English(lang) ? CultureInfo.InvariantCulture : Estonian;
        if (bytes < 1024 * BytesPerMb) return (Math.Max(0, bytes) / (double)BytesPerMb).ToString("0", culture) + " MB";
        return (bytes / (1024.0 * BytesPerMb)).ToString("0.0", culture) + " GB";
    }

    /// <summary>Kas automaatse mälupiiri määrab praegu vaba mälu (vaba − 1 GB on väiksem kui 50 % arvuti mälust) – siis on piir
    /// koormatud arvutis palju väiksem, kui arvuti mälu lubaks. Teistes režiimides ja teadmata mälu korral false.</summary>
    public static bool AutoLimitedByFreeMemory(AppSettings s, long physicalBytes, long freeBytes)
        => NestMemoryMode(s) == MemoryAuto && physicalBytes > 0 && Math.Max(0, freeBytes) - AutoFreeReserveBytes < physicalBytes / 2;

    /// <summary>Selgitus nestingu mälupiiri teate juurde (integraator: peatumine põhjusega „mälupiir”): millisest seadest piir tuli
    /// ja kuidas seda suurendada. <paramref name="limitBytes"/> = käivituse piir (<see cref="NestProcessLimits.MemoryLimitBytes"/>),
    /// <paramref name="freeBytesAtStart"/> = käivituse hetkel vaba mälu (≤ 0 = teadmata; nimetatakse ainult automaatses režiimis,
    /// kus see piiri määrab).</summary>
    public static string MemoryLimitAdvice(AppSettings s, long limitBytes, long freeBytesAtStart, string lang)
    {
        bool en = English(lang);
        string mode = NestMemoryMode(s);
        string limit = FormatBytes(limitBytes, lang);
        string how = mode switch
        {
            MemoryPercent => en ? $"{NestMemoryPct(s)} % of the PC's memory" : $"{NestMemoryPct(s)} % arvuti mälust",
            MemoryMb => en ? $"fixed amount {NestMemoryMb(s)} MB" : $"kindel maht {NestMemoryMb(s)} MB",
            _ => en ? "automatic: the smaller of 50 % of the PC's memory and the free memory less 1 GB, at least 4 GB on a PC with 8 GB or more"
                    : "automaatne: väiksem kahest – 50 % arvuti mälust või vaba mälu miinus 1 GB, 8 GB või suurema mäluga arvutis vähemalt 4 GB",
        };
        if (mode == MemoryAuto && freeBytesAtStart > 0)
            how += en ? $"; {FormatBytes(freeBytesAtStart, lang)} was free when nesting started"
                      : $"; nestingu alguses oli vaba {FormatBytes(freeBytesAtStart, lang)}";
        return en
            ? $"The memory limit {limit} comes from Settings → Performance → Nesting engine memory ({how}). For a higher limit choose a percentage or a fixed amount there, or close other programs before nesting."
            : $"Mälupiir {limit} tuleb seadest Seaded → Jõudlus → Nesting-mootori mälu ({how}). Suurema piiri jaoks vali seal protsent või kindel maht või sulge enne nestingut teisi programme.";
    }

    /// <summary>„Praegu lubatud: X GB (arvutis Y GB, vaba Z GB)”; piir üle praegu vaba mälu lisab hoiatuse ja automaatne piir, mille
    /// määrab vaba mälu (mitte 50 % arvuti mälust), ütleb seda ja kuidas suuremat piiri saada.</summary>
    public static string DescribeMemory(AppSettings s, SystemInfo info, string lang)
    {
        ArgumentNullException.ThrowIfNull(info);
        bool en = English(lang);
        long limit = NestMemoryLimitBytes(s, info.PhysicalMemoryBytes, info.FreeMemoryBytes);
        string head = (en ? "Allowed now: " : "Praegu lubatud: ") + FormatBytes(limit, lang);
        if (info.PhysicalMemoryBytes <= 0)
            return head + (en ? " (the PC's memory could not be read)" : " (arvuti mälu ei õnnestunud lugeda)");
        string text = en
            ? $"{head} (PC has {FormatBytes(info.PhysicalMemoryBytes, lang)}, {FormatBytes(info.FreeMemoryBytes, lang)} free)"
            : $"{head} (arvutis {FormatBytes(info.PhysicalMemoryBytes, lang)}, vaba {FormatBytes(info.FreeMemoryBytes, lang)})";
        if (limit > Math.Max(0, info.FreeMemoryBytes) && NestMemoryMode(s) != MemoryAuto)
            text += en
                ? " – more than is free now: the PC may slow down when the engine needs it all"
                : " – rohkem kui praegu vaba: arvuti võib aeglaseks jääda, kui mootor selle kõik ära kasutab";
        if (AutoFloorApplies(s, info.PhysicalMemoryBytes, info.FreeMemoryBytes))
            text += en
                ? $" – little memory is free, so the automatic minimum of {FormatBytes(AutoMemoryFloorBytes(info.PhysicalMemoryBytes), lang)} applies: the engine may use more than is free now (Windows frees memory from other programs for it)"
                : $" – vaba mälu on vähe, seepärast kehtib automaatse piiri alampiir {FormatBytes(AutoMemoryFloorBytes(info.PhysicalMemoryBytes), lang)}: mootor võib kasutada rohkem, kui praegu vaba on (Windows vabastab selleks mälu teistelt programmidelt)";
        else if (AutoLimitedByFreeMemory(s, info.PhysicalMemoryBytes, info.FreeMemoryBytes))
            text += en
                ? " – set by the memory that is free now (free less 1 GB); for a higher limit close other programs or choose a percentage or a fixed amount"
                : " – piiri määrab praegu vaba mälu (vaba miinus 1 GB); suurema piiri jaoks sulge teisi programme või vali protsent või kindel maht";
        return text;
    }

    private static string PriorityText(string priority, bool en) => priority switch
    {
        PriorityNormal => en ? "normal" : "tavaline",
        PriorityIdle => en ? "idle (only when the PC is idle)" : "madalaim (ainult siis, kui arvuti on vaba)",
        _ => en ? "below normal" : "alla tavalise",
    };

    /// <summary>„Mootor kasutab kuni N loogilist tuuma (arvutis M), prioriteet …” – loogilised tuumad, sest afiinsusmask loeb neid
    /// (hüperlõimega protsessoril kaks ühe füüsilise tuuma kohta).</summary>
    public static string DescribeCpu(AppSettings s, SystemInfo info, string lang)
    {
        ArgumentNullException.ThrowIfNull(info);
        bool en = English(lang);
        int cores = Math.Max(1, info.LogicalCores);
        int n = NestCpuCount(s, cores);
        string priority = PriorityText(NestPriority(s), en);
        string text = en
            ? $"The engine uses up to {n} logical {(n == 1 ? "core" : "cores")} (the PC has {cores}), priority {priority}"
            : $"Mootor kasutab kuni {n} loogilist tuuma (arvutis {cores}), prioriteet {priority}";
        if (cores > MaxAffinityCores && n < cores)
            text += en
                ? " – more than 64 logical cores: the core limit cannot be applied on this PC, only the priority"
                : " – üle 64 loogilise tuuma: tuumade piirangut selles arvutis rakendada ei saa, kehtib ainult prioriteet";
        return text;
    }

    /// <summary>Akna joonistamise seade ja arvuti võimekus ühe reana.</summary>
    public static string DescribeRender(AppSettings s, SystemInfo info, string lang)
    {
        ArgumentNullException.ThrowIfNull(info);
        bool en = English(lang);
        string mode = RenderMode(s) switch
        {
            RenderSoftware => en ? "Window drawing: software (processor)" : "Akna joonistamine: tarkvaraline (protsessor)",
            RenderHardware => en ? "Window drawing: hardware (graphics card when WPF allows it)" : "Akna joonistamine: riistvaraline (graafikakaart, kui WPF seda lubab)",
            _ => en ? "Window drawing: automatic (WPF decides)" : "Akna joonistamine: automaatne (WPF otsustab)",
        };
        string tier = info.RenderTier switch
        {
            >= 2 => en ? "render tier 2 (full hardware acceleration)" : "renderdusaste 2 (täielik riistvarakiirendus)",
            1 => en ? "render tier 1 (partial hardware acceleration)" : "renderdusaste 1 (osaline riistvarakiirendus)",
            _ => en ? "render tier 0 (no hardware acceleration – WPF draws in software)" : "renderdusaste 0 (riistvarakiirendus puudub – WPF joonistab tarkvaraliselt)",
        };
        return mode + "; " + tier;
    }

    /// <summary>Üks rida logisse ja olekureale: mälu · tuumad ja prioriteet · akna joonistamine.</summary>
    public static string Describe(AppSettings s, SystemInfo info, string lang)
        => string.Join(" · ", DescribeMemory(s, info, lang), DescribeCpu(s, info, lang), DescribeRender(s, info, lang));
}
