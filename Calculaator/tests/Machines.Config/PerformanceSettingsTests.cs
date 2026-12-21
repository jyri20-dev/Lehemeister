using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.17 Seaded → „Jõudlus” ilma WPF-ita: Core.Services.PerformanceSettings (mälupiir, tuumade arv, afiinsusmask, prioriteet,
/// renderdusrežiim, piirid, selgitavad read), settings.json 11 uut võtit (vaikeväärtused, edasi-tagasi, leebe laadimine) ja
/// ConfigValidator vahemikud (kõik hoiatused – vigane väärtus ei keela importi, kasutatakse lähimat lubatud väärtust).
/// </summary>
internal static class PerformanceSettingsTests
{
    private const long Mb = 1024L * 1024, Gb = 1024L * Mb;

    public static void Run(Action<bool, string> check, string cfg)
    {
        Helper(check);
        RunAsync(check).GetAwaiter().GetResult();
        Validator(check);
    }

    private static void Helper(Action<bool, string> check)
    {
        // ── Vaikeväärtused ───────────────────────────────────────────────────────
        var d = new AppSettings();
        check(d.PerfAppMemoryLimitGb==0 && PerformanceSettings.AppMemoryLimitBytes(0)==0,"vaikimisi fikseeritud koondpiir puudub");
        check(d.PerfNestMemoryMode == "auto" && d.PerfNestMemoryPct == 50 && d.PerfNestMemoryMb == 4096 && d.PerfNestCpuMode == "auto"
              && d.PerfNestCpuCount == 4 && d.PerfNestCpuReserve == 1 && d.PerfNestPriority == "below_normal" && d.PerfRenderMode == "auto"
              && d.PerfRedrawMinIntervalMs == 500 && d.PerfLogHeartbeatS == 10 && d.PerfFailedRunsKeep == 5,
            "jõudlus: AppSettings vaikeväärtused (auto / 50 % / 4096 MB, auto / 4 / reserv 1, below_normal, auto, 500 ms, 10 s, 5)");
        check(PerformanceSettings.Keys.Count == 12 && PerformanceSettings.Keys.Distinct().Count() == 12 && PerformanceSettings.Keys.All(k => k.StartsWith("perf_", StringComparison.Ordinal))
              && PerformanceSettings.MemoryModes.SequenceEqual(new[] { "auto", "percent", "mb" }) && PerformanceSettings.CpuModes.SequenceEqual(new[] { "auto", "count" })
              && PerformanceSettings.Priorities.SequenceEqual(new[] { "normal", "below_normal", "idle" })
              && PerformanceSettings.RenderModes.SequenceEqual(new[] { "auto", "hardware", "software" }),
            "jõudlus: 12 võtit perf_* ja lubatud väärtuste loendid");

        // ── Mälupiir: auto = min(50 % mälust, vaba − 1 GB), mitte alla 512 MB ────
        check(PerformanceSettings.NestMemoryLimitBytes(d, 32 * Gb, 20 * Gb) == 16 * Gb, "mälu auto: 32 GB, vaba 20 GB → 16 GB (50 % on väiksem)");
        check(PerformanceSettings.NestMemoryLimitBytes(d, 32 * Gb, 6 * Gb) == 5 * Gb, "mälu auto: 32 GB, vaba 6 GB → 5 GB (vaba − 1 GB on väiksem)");
        check(PerformanceSettings.AutoMemoryFloorBytes(32 * Gb) == 4 * Gb
              && PerformanceSettings.AutoMemoryFloorBytes(16 * Gb) == 4 * Gb
              && PerformanceSettings.AutoMemoryFloorBytes(8 * Gb) == 4 * Gb
              && PerformanceSettings.AutoMemoryFloorBytes(4 * Gb) == Gb
              && PerformanceSettings.AutoMemoryFloorBytes(0) == 512 * Mb,
            "2.7.18 automaatne alampiir: 8+ GB arvutis 4 GB; väiksemal veerand mälust");
        check(PerformanceSettings.NestMemoryLimitBytes(d, 32 * Gb, 0) == 4 * Gb
              && PerformanceSettings.NestMemoryLimitBytes(d, 32 * Gb, 6 * Gb) == 5 * Gb,
            "Koormatud 32 GB arvuti: 4 GB alampiir; vaba 6 GB korral 5 GB");
        check(PerformanceSettings.AutoFloorApplies(d, 32 * Gb, 3 * Gb)
              && !PerformanceSettings.AutoFloorApplies(d, 32 * Gb, 5 * Gb), "Automaatse 4 GB piiri rakendumine");
        check(PerformanceSettings.NestMemoryLimitBytes(d, 0, 0) == 4096 * Mb, "Teadmata mälu: 4096 MB");
        check(PerformanceSettings.NestMemoryLimitBytes(new AppSettings { PerfNestMemoryMode = "mb", PerfNestMemoryMb = 32768 }, 128 * Gb, 120 * Gb) == 32 * Gb
              && PerformanceSettings.NestMemoryLimitBytes(new AppSettings { PerfNestMemoryMode = "mb", PerfNestMemoryMb = 65536 }, 128 * Gb, 120 * Gb) == 64 * Gb,
            "32 ja 64 GB kasutaja määratud mälupiirid");

        // ── Mälupiir: protsent ───────────────────────────────────────────────────
        var pct = new AppSettings { PerfNestMemoryMode = "percent", PerfNestMemoryPct = 25 };
        check(PerformanceSettings.NestMemoryLimitBytes(pct, 32 * Gb, 2 * Gb) == 8 * Gb, "mälu %: 25 % 32 GB-st = 8 GB (vaba mälu ei piira – kasutaja valik)");
        pct.PerfNestMemoryPct = 5;
        long tenPct = PerformanceSettings.NestMemoryLimitBytes(pct, 32 * Gb, 20 * Gb);
        pct.PerfNestMemoryPct = 500;
        long ninetyPct = PerformanceSettings.NestMemoryLimitBytes(pct, 32 * Gb, 20 * Gb);
        check(tenPct == 32 * Gb / 10 && ninetyPct == 32 * Gb * 9 / 10, "mälu %: 5 → 10 % ja 500 → 90 % (piirid 10–90)");
        pct.PerfNestMemoryPct = 10;
        check(PerformanceSettings.NestMemoryLimitBytes(pct, 2 * Gb, 1 * Gb) == 512 * Mb, "mälu %: 10 % 2 GB-st (205 MB) → 512 MB");
        check(PerformanceSettings.NestMemoryLimitBytes(pct, 0, 0) == 4096 * Mb, "mälu %: arvuti mälu teadmata → 4096 MB");
        check(PerformanceSettings.NestMemoryLimitBytes(new AppSettings { PerfNestMemoryMode = " Percent ", PerfNestMemoryPct = 50 }, 16 * Gb, 1 * Gb) == 8 * Gb
              && PerformanceSettings.NestMemoryMode(new AppSettings { PerfNestMemoryMode = "PERCENT" }) == "percent",
            "mälu režiim: tühikud ja suurtähed loetakse (\" Percent \" → percent)");

        // ── Mälupiir: MB ─────────────────────────────────────────────────────────
        var mb = new AppSettings { PerfNestMemoryMode = "mb", PerfNestMemoryMb = 8192 };
        check(PerformanceSettings.NestMemoryLimitBytes(mb, 32 * Gb, 1 * Gb) == 8192 * Mb, "mälu MB: 8192 MB (vaba mälu ei piira)");
        mb.PerfNestMemoryMb = 100;
        long low = PerformanceSettings.NestMemoryLimitBytes(mb, 32 * Gb, 20 * Gb);
        mb.PerfNestMemoryMb = 999_999;
        long highKnown = PerformanceSettings.NestMemoryLimitBytes(mb, 32 * Gb, 20 * Gb), highUnknown = PerformanceSettings.NestMemoryLimitBytes(mb, 0, 0);
        mb.PerfNestMemoryMb = -5;
        long negative = PerformanceSettings.NestMemoryLimitBytes(mb, 32 * Gb, 20 * Gb);
        check(low == 512 * Mb && negative == 512 * Mb && highKnown == 32 * Gb && highUnknown == 262144 * Mb,
            "mälu MB: 100 ja −5 → 512 MB; 999 999 → 262 144 MB, kuid mitte üle arvuti mälu (32 GB)");
        mb.PerfNestMemoryMb = 16384;
        check(PerformanceSettings.NestMemoryLimitBytes(mb, 8 * Gb, 4 * Gb) == 8 * Gb, "mälu MB: teisest arvutist imporditud 16 384 MB 8 GB arvutis → 8 GB");
        check(PerformanceSettings.NestMemoryLimitBytes(new AppSettings { PerfNestMemoryMode = "kõik" }, 32 * Gb, 20 * Gb) == 16 * Gb
              && PerformanceSettings.NestMemoryMode(new AppSettings { PerfNestMemoryMode = "" }) == "auto",
            "mälu režiim: tundmatu või tühi väärtus = auto");
        check(Math.Abs(PerformanceSettings.NestMemoryLimitMb(d, 32 * Gb, 6 * Gb) - 5120.0) < 1e-9, "mälu: NestMemoryLimitMb = baidid / 1 048 576 (5 GB = 5120 MB)");

        // ── Tuumad ───────────────────────────────────────────────────────────────
        check(PerformanceSettings.NestCpuCount(d, 20) == 19 && PerformanceSettings.NestCpuCount(d, 1) == 1 && PerformanceSettings.NestCpuCount(d, 2) == 1,
            "tuumad auto: 20 − 1 = 19; 1 tuum → 1; 2 tuuma → 1");
        check(PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuReserve = 0 }, 20) == 20
              && PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuReserve = 8 }, 4) == 1
              && PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuReserve = 99 }, 20) == 12
              && PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuReserve = -3 }, 20) == 20,
            "tuumad auto: reserv 0 → kõik; reserv 8 neljal tuumal → 1 (mitte alla 1); 99 → 8; −3 → 0");
        var count = new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 4 };
        check(PerformanceSettings.NestCpuCount(count, 20) == 4 && PerformanceSettings.NestCpuCount(count, 2) == 2 && PerformanceSettings.NestCpuCount(count, 0) == 1
              && PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 0 }, 20) == 1
              && PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 1000 }, 20) == 20
              && PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 1000 }, 512) == 256,
            "tuumad kindel arv: 4 → 4; mitte üle arvuti tuumade; 0 → 1; 1000 → 256; tuumade arv teadmata (0) → 1");
        check(PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuMode = "pool", PerfNestCpuCount = 2 }, 20) == 19
              && PerformanceSettings.NestCpuCount(null!, 8) == 7,
            "tuumad: tundmatu režiim = auto; seaded null = vaikeväärtused");

        // ── Afiinsusmask ─────────────────────────────────────────────────────────
        check(PerformanceSettings.NestAffinityMask(count, 20) == 0xF && PerformanceSettings.NestAffinityMask(d, 20) == 0x7FFFF
              && PerformanceSettings.NestAffinityMask(new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 1 }, 8) == 0x1,
            "afiinsus: 4 tuuma → 0xF, 19 tuuma 20-st → 0x7FFFF, 1 tuum → 0x1 (madalamad tuumad)");
        check(PerformanceSettings.NestAffinityMask(new AppSettings { PerfNestCpuReserve = 0 }, 20) == 0
              && PerformanceSettings.NestAffinityMask(new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 64 }, 20) == 0
              && PerformanceSettings.NestAffinityMask(d, 1) == 0,
            "afiinsus: kõik tuumad lubatud → 0 (maski ei seata)");
        check(PerformanceSettings.NestAffinityMask(new AppSettings { PerfNestCpuReserve = 1 }, 64) == long.MaxValue
              && PerformanceSettings.NestAffinityMask(new AppSettings { PerfNestCpuReserve = 0 }, 64) == 0,
            "afiinsus: 63 tuuma 64-st → 0x7FFF…F (63 bitti); 64 tuuma 64-st → 0");
        check(PerformanceSettings.NestAffinityMask(count, 65) == 0 && PerformanceSettings.NestAffinityMask(count, 128) == 0
              && PerformanceSettings.NestAffinityMask(d, 256) == 0 && PerformanceSettings.NestAffinityMask(count, 0) == 0 && PerformanceSettings.NestAffinityMask(count, -4) == 0,
            "afiinsus: üle 64 loogilise tuuma (protsessorigrupid) või tuumade arv teadmata → 0 (maski ei seata, turvaline)");
        bool bits = true;
        for (int cores = 1; cores <= 64; cores++)
            foreach (var s in new[] { d, count, new AppSettings { PerfNestCpuReserve = 3 }, new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 17 } })
            {
                long mask = PerformanceSettings.NestAffinityMask(s, cores);
                int n = PerformanceSettings.NestCpuCount(s, cores);
                bits &= mask >= 0 && (mask == 0 ? n == cores : BitOperations.PopCount((ulong)mask) == n && (ulong)mask < (cores == 64 ? ulong.MaxValue : 1UL << cores));
            }
        check(bits, "afiinsus: 1–64 tuuma – maski bittide arv = NestCpuCount, mask ei välju arvuti tuumadest, 0 ainult siis, kui kõik tuumad on lubatud");

        // ── Ühe käivituse piirid ühe kirjena (integraator annab need NestRequest-iga teenusele) ──
        var limitSettings = new AppSettings { PerfNestMemoryMode = "percent", PerfNestMemoryPct = 25, PerfNestCpuMode = "count", PerfNestCpuCount = 6, PerfNestPriority = "idle" };
        var limits = PerformanceSettings.NestLimits(limitSettings, 32 * Gb, 20 * Gb, 20);
        check(limits.MemoryLimitBytes == 8 * Gb && Math.Abs(limits.MemoryLimitMb - 8192.0) < 1e-9 && limits.SolverMemoryLimitMiB == 8192 && limits.CpuCount == 6
              && limits.LogicalCores == 20 && limits.AffinityMask == 0x3F && limits.Priority == "idle" && limits.PriorityClass == ProcessPriorityClass.Idle,
            "NestLimits: 25 % 32 GB-st, 6 tuuma, idle → 8 GB (8192 MiB mootori --memory-limit jaoks), mask 0x3F, prioriteet Idle");
        var autoLimits = PerformanceSettings.NestLimits(d, 32 * Gb, 6 * Gb, 20);
        check(autoLimits.MemoryLimitBytes == PerformanceSettings.NestMemoryLimitBytes(d, 32 * Gb, 6 * Gb) && autoLimits.SolverMemoryLimitMiB == 5120
              && autoLimits.CpuCount == 19 && autoLimits.AffinityMask == 0x7FFFF && autoLimits.PriorityClass == ProcessPriorityClass.BelowNormal
              && autoLimits == PerformanceSettings.NestLimits(null!, 32 * Gb, 6 * Gb, 20),
            "NestLimits vaikeseadetega = üksikud funktsioonid (5 GB, 19 tuuma, 0x7FFFF, BelowNormal); seaded null = vaikeväärtused");
        string limitLine = limits.ToLogLine();
        check(limitLine.Contains("8192 MB") && limitLine.Contains("loogilisi tuumi 6/20") && limitLine.Contains("0x3F") && limitLine.Contains("idle") && !limitLine.Contains('\n'),
            "NestLimits.ToLogLine: üks rida logisse, tuumad on nimetatud loogilisteks – " + limitLine);
        // Üks ümardus: nestingu teenuse rida kirjutab piiri ümardatult („1279,6 MB” → 1280 MB), seega ka lehe RUN START rida (varem 1279).
        var fractional = new NestProcessLimits((long)(1279.6 * PerformanceSettings.BytesPerMb), 4, 8, 0xF, "normal");
        var halfUp = new NestProcessLimits(1279 * PerformanceSettings.BytesPerMb + PerformanceSettings.BytesPerMb / 2, 4, 8, 0xF, "normal");
        var justBelow = new NestProcessLimits(1279 * PerformanceSettings.BytesPerMb + PerformanceSettings.BytesPerMb / 2 - 1, 4, 8, 0xF, "normal");
        check(fractional.SolverMemoryLimitMiB == 1280 && fractional.ToLogLine().StartsWith("mälupiir 1280 MB,", StringComparison.Ordinal)
              && halfUp.SolverMemoryLimitMiB == 1280 && justBelow.SolverMemoryLimitMiB == 1279 && limits.SolverMemoryLimitMiB == 8192,
            $"NestLimits: mälupiir ümardatakse lähima täis-MB-ni nagu teenuse rida (1279,6 MB → 1280; pool MB üles, vähem alla; täisarvud samad) – {fractional.ToLogLine()}");

        // ── Prioriteet, renderdus, joonistamine ja logi ──────────────────────────
        check(PerformanceSettings.NestPriority(d) == "below_normal" && PerformanceSettings.NestPriority(new AppSettings { PerfNestPriority = " IDLE " }) == "idle"
              && PerformanceSettings.NestPriority(new AppSettings { PerfNestPriority = "Normal" }) == "normal"
              && PerformanceSettings.NestPriority(new AppSettings { PerfNestPriority = "high" }) == "below_normal"
              && PerformanceSettings.NestPriority(new AppSettings { PerfNestPriority = null! }) == "below_normal",
            "prioriteet: normaliseeritud; tundmatu (high, null) = below_normal");
        check(PerformanceSettings.NestPriorityClass(d) == ProcessPriorityClass.BelowNormal
              && PerformanceSettings.NestPriorityClass(new AppSettings { PerfNestPriority = "idle" }) == ProcessPriorityClass.Idle
              && PerformanceSettings.NestPriorityClass(new AppSettings { PerfNestPriority = "normal" }) == ProcessPriorityClass.Normal,
            "prioriteet: ProcessPriorityClass BelowNormal / Idle / Normal");
        check(PerformanceSettings.RenderMode(d) == "auto" && PerformanceSettings.RenderMode(new AppSettings { PerfRenderMode = "Software" }) == "software"
              && PerformanceSettings.RenderMode(new AppSettings { PerfRenderMode = "hardware" }) == "hardware"
              && PerformanceSettings.RenderMode(new AppSettings { PerfRenderMode = "gpu" }) == "auto",
            "renderdusrežiim: normaliseeritud; tundmatu = auto");
        check(PerformanceSettings.RedrawMinIntervalMs(d) == 500 && PerformanceSettings.RedrawMinIntervalMs(new AppSettings { PerfRedrawMinIntervalMs = 50 }) == 100
              && PerformanceSettings.RedrawMinIntervalMs(new AppSettings { PerfRedrawMinIntervalMs = 99999 }) == 5000,
            "ümberjoonistus: 500; 50 → 100; 99 999 → 5000");
        check(PerformanceSettings.LogHeartbeatSeconds(d) == 10 && PerformanceSettings.LogHeartbeatSeconds(new AppSettings { PerfLogHeartbeatS = 0 }) == 0
              && PerformanceSettings.LogHeartbeatSeconds(new AppSettings { PerfLogHeartbeatS = -5 }) == 0
              && PerformanceSettings.LogHeartbeatSeconds(new AppSettings { PerfLogHeartbeatS = 3 }) == 5
              && PerformanceSettings.LogHeartbeatSeconds(new AppSettings { PerfLogHeartbeatS = 700 }) == 600,
            "elumärk: 10; 0 ja negatiivne = väljas; 3 → 5; 700 → 600");
        check(PerformanceSettings.FailedRunsKeep(d) == 5 && PerformanceSettings.FailedRunsKeep(new AppSettings { PerfFailedRunsKeep = -1 }) == 0
              && PerformanceSettings.FailedRunsKeep(new AppSettings { PerfFailedRunsKeep = 99 }) == 50,
            "ebaõnnestunud käivitused: 5; −1 → 0; 99 → 50");

        // ── Selgitavad read (eesti ja inglise; komakoht keele järgi, mitte arvuti keele järgi) ──
        var info = new SystemInfo(32 * Gb, 20 * Gb, 20, new[] { "NVIDIA RTX A2000", "Intel(R) UHD Graphics" }, 2, "Default");
        string mem = PerformanceSettings.DescribeMemory(d, info, "et"), memEn = PerformanceSettings.DescribeMemory(d, info, "en");
        check(mem == "Praegu lubatud: 16,0 GB (arvutis 32,0 GB, vaba 20,0 GB)" && memEn == "Allowed now: 16.0 GB (PC has 32.0 GB, 20.0 GB free)",
            $"selgitus mälu: „{mem}” / „{memEn}”");
        var tight = info with { FreeMemoryBytes = 3 * Gb };
        string over = PerformanceSettings.DescribeMemory(new AppSettings { PerfNestMemoryMode = "percent", PerfNestMemoryPct = 50 }, tight, "et");
        check(over.StartsWith("Praegu lubatud: 16,0 GB (arvutis 32,0 GB, vaba 3,0 GB)", StringComparison.Ordinal) && over.Contains("rohkem kui praegu vaba")
              && !over.Contains("piiri määrab") && PerformanceSettings.AutoFloorApplies(d, tight.PhysicalMemoryBytes, tight.FreeMemoryBytes),
            "selgitus mälu: piir üle vaba mälu → hoiatus real; auto korral hoiatust pole");
        // Ülevaatus (voor 1): automaatne piir on koormatud arvutis väike (31,7 GB arvutis 3 GB) – rida ütleb, miks, ja kuidas suuremat saada.
        string autoTight = PerformanceSettings.DescribeMemory(d, tight, "et"), autoTightEn = PerformanceSettings.DescribeMemory(d, tight, "en");
        check(autoTight.StartsWith("Praegu lubatud: 4,0 GB", StringComparison.Ordinal)
              && autoTight.Contains("alampiir 4,0 GB")
              && autoTightEn.StartsWith("Allowed now: 4.0 GB", StringComparison.Ordinal)
              && autoTightEn.Contains("minimum of 4.0 GB") && !mem.Contains("piiri määrab"),
            "Automaatne piir koormatud arvutis: 4 GB alampiir ja arusaadav selgitus");
        check(PerformanceSettings.AutoLimitedByFreeMemory(d, 32 * Gb, 17 * Gb - 1) && !PerformanceSettings.AutoLimitedByFreeMemory(d, 32 * Gb, 17 * Gb)
              && PerformanceSettings.AutoLimitedByFreeMemory(d, 32 * Gb, 0) && PerformanceSettings.AutoLimitedByFreeMemory(d, 32 * Gb, -5)
              && !PerformanceSettings.AutoLimitedByFreeMemory(new AppSettings { PerfNestMemoryMode = "percent" }, 32 * Gb, 3 * Gb)
              && !PerformanceSettings.AutoLimitedByFreeMemory(new AppSettings { PerfNestMemoryMode = "mb" }, 32 * Gb, 3 * Gb)
              && !PerformanceSettings.AutoLimitedByFreeMemory(d, 0, 0) && PerformanceSettings.AutoLimitedByFreeMemory(null!, 32 * Gb, 3 * Gb),
            "AutoLimitedByFreeMemory: vaba − 1 GB < 50 % (piir 17 GB vaba juures 32 GB arvutis); ainult auto režiimis ja teadaoleva mäluga");
        string advice = PerformanceSettings.MemoryLimitAdvice(d, 3 * Gb, 4 * Gb, "et");
        string advicePct = PerformanceSettings.MemoryLimitAdvice(new AppSettings { PerfNestMemoryMode = "percent", PerfNestMemoryPct = 30 }, 9 * Gb, 4 * Gb, "et");
        string adviceMb = PerformanceSettings.MemoryLimitAdvice(new AppSettings { PerfNestMemoryMode = "mb", PerfNestMemoryMb = 2048 }, 2 * Gb, 4 * Gb, "et");
        string adviceEn = PerformanceSettings.MemoryLimitAdvice(d, 3 * Gb, 0, "en");
        check(advice == "Mälupiir 3,0 GB tuleb seadest Seaded → Jõudlus → Nesting-mootori mälu (automaatne: väiksem kahest – 50 % arvuti mälust või vaba mälu miinus 1 GB, 8 GB või suurema mäluga arvutis vähemalt 4 GB; nestingu alguses oli vaba 4,0 GB). Suurema piiri jaoks vali seal protsent või kindel maht või sulge enne nestingut teisi programme."
              && advicePct.StartsWith("Mälupiir 9,0 GB tuleb seadest Seaded → Jõudlus → Nesting-mootori mälu (30 % arvuti mälust).", StringComparison.Ordinal)
              && adviceMb.Contains("(kindel maht 2048 MB).") && !advicePct.Contains("oli vaba") && !adviceMb.Contains("oli vaba")
              && adviceEn.StartsWith("The memory limit 3.0 GB comes from Settings → Performance → Nesting engine memory (automatic: ", StringComparison.Ordinal)
              && !adviceEn.Contains("was free") && !advice.Contains('\n'),
            $"MemoryLimitAdvice (mälupiiri teate juurde): nimetab seade, režiimi ja auto korral käivitusel vaba mälu („{advice}”)");
        string small = PerformanceSettings.DescribeMemory(d, info with { PhysicalMemoryBytes = 2 * Gb, FreeMemoryBytes = 1 * Gb + 100 * Mb }, "et");
        check(small.StartsWith("Praegu lubatud: 512 MB", StringComparison.Ordinal), $"selgitus mälu: alla 1 GB näidatakse megabaitides („{small}”)");
        // Integraator 2.7.17: alampiir kehtib → rida ütleb seda ja et mootor võib kasutada rohkem, kui praegu vaba on.
        string floorLine = PerformanceSettings.DescribeMemory(d, info with { FreeMemoryBytes = 1 * Gb + 512 * Mb }, "et");
        string floorLineEn = PerformanceSettings.DescribeMemory(d, info with { FreeMemoryBytes = 1 * Gb + 512 * Mb }, "en");
        check(floorLine.StartsWith("Praegu lubatud: 4,0 GB", StringComparison.Ordinal)
              && floorLine.Contains("alampiir 4,0 GB")
              && floorLineEn.StartsWith("Allowed now: 4.0 GB", StringComparison.Ordinal)
              && floorLineEn.Contains("minimum of 4.0 GB") && !floorLine.Contains("piiri määrab"),
            "Automaatse 4 GB piiri selgitus eesti ja inglise keeles");
        string cpu = PerformanceSettings.DescribeCpu(d, info, "et"), cpuEn = PerformanceSettings.DescribeCpu(d, info, "en");
        check(cpu == "Mootor kasutab kuni 19 loogilist tuuma (arvutis 20), prioriteet alla tavalise"
              && cpuEn == "The engine uses up to 19 logical cores (the PC has 20), priority below normal",
            $"selgitus tuumad: „{cpu}” / „{cpuEn}”");
        // Ülevaatus (voor 1): „kindel arv” on loogilised tuumad (mask 0xF = 4 loogilist = hüperlõimega 2 füüsilist) – rida ei luba füüsilisi tuumi.
        var four = new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 4 };
        string cpuFour = PerformanceSettings.DescribeCpu(four, info, "et"), cpuOneEn = PerformanceSettings.DescribeCpu(new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 1 }, info, "en");
        check(cpuFour == "Mootor kasutab kuni 4 loogilist tuuma (arvutis 20), prioriteet alla tavalise" && PerformanceSettings.NestAffinityMask(four, 20) == 0xF
              && cpuOneEn == "The engine uses up to 1 logical core (the PC has 20), priority below normal"
              && PerformanceSettings.DescribeCpu(four, info with { LogicalCores = 128 }, "et").Contains("üle 64 loogilise tuuma"),
            $"selgitus tuumad: kindel arv 4 = 4 loogilist tuuma (mask 0xF) – „{cpuFour}”");
        string render = PerformanceSettings.DescribeRender(new AppSettings { PerfRenderMode = "software" }, info, "et");
        check(render.Contains("tarkvaraline") && PerformanceSettings.DescribeRender(d, info, "et").Contains("WPF otsustab")
              && PerformanceSettings.DescribeRender(d, info with { RenderTier = 0 }, "et").Contains("riistvarakiirendus puudub"),
            $"selgitus renderdus: režiim ja renderdusaste („{render}”)");
        string all = PerformanceSettings.Describe(d, info, "et");
        check(all.Contains(mem) && all.Contains(cpu) && !all.Contains('\n') && PerformanceSettings.Describe(d, info, "en").Contains(memEn),
            "selgitus: Describe on üks rida mälu, tuumade ja renderdusega (logisse)");
        string unknown = PerformanceSettings.DescribeMemory(d, new SystemInfo(0, 0, 0, Array.Empty<string>(), 0, ""), "et");
        check(unknown == "Praegu lubatud: 4,0 GB (arvuti mälu ei õnnestunud lugeda)", $"selgitus mälu: süsteemiinfo puudub → „{unknown}”");

        // ── Vaikeväärtuste taastamine ja rakendamine protsessile ─────────────────
        var changed = new AppSettings
        {
            PerfNestMemoryMode = "mb", PerfNestMemoryPct = 80, PerfNestMemoryMb = 9999, PerfNestCpuMode = "count", PerfNestCpuCount = 2, PerfNestCpuReserve = 4,
            PerfNestPriority = "idle", PerfRenderMode = "software", PerfRedrawMinIntervalMs = 1000, PerfLogHeartbeatS = 0, PerfFailedRunsKeep = 20, MarginPct = 33,
        };
        PerformanceSettings.ResetToDefaults(changed);
        check(changed.PerfNestMemoryMode == "auto" && changed.PerfNestMemoryPct == 50 && changed.PerfNestMemoryMb == 4096
              && changed.PerfNestCpuMode == "auto" && changed.PerfNestCpuCount == 4 && changed.PerfNestCpuReserve == 1 && changed.PerfNestPriority == "below_normal"
              && changed.PerfRenderMode == "auto" && changed.PerfRedrawMinIntervalMs == 500 && changed.PerfLogHeartbeatS == 10 && changed.PerfFailedRunsKeep == 5
              && changed.MarginPct == 33,
            "ResetToDefaults: 11 jõudluse seadet vaikeväärtusele, muud seaded puutumata");

        if (OperatingSystem.IsWindows())
        {
            // Testiprotsess ise: piirangud peale, kontroll, vana seis tagasi (lapsprotsessi pole vaja).
            using var self = Process.GetCurrentProcess();
            var oldPriority = self.PriorityClass;
            var oldAffinity = self.ProcessorAffinity;
            try
            {
                int cores = Environment.ProcessorCount;
                var one = new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 1, PerfNestPriority = "below_normal" };
                string applied = PerformanceSettings.ApplyToProcess(self, one, cores);
                self.Refresh();
                bool affinityOk = cores < 2 || cores > 64 || (long)self.ProcessorAffinity == 1;
                check(self.PriorityClass == ProcessPriorityClass.BelowNormal && affinityOk && applied.Contains("below_normal"),
                    $"ApplyToProcess: protsess saab prioriteedi BelowNormal ja afiinsuse 0x1 ({applied})");
                // Sama piiride kirjega (nii kutsub teenus): kaks tuuma ja tavaline prioriteet.
                var two = PerformanceSettings.NestLimits(new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = 2, PerfNestPriority = "normal" }, 0, 0, cores);
                string appliedLimits = PerformanceSettings.ApplyToProcess(self, two);
                self.Refresh();
                check(self.PriorityClass == ProcessPriorityClass.Normal && (cores < 3 || cores > 64 || (long)self.ProcessorAffinity == 3) && appliedLimits.Contains("normal"),
                    $"ApplyToProcess(piirid): prioriteet Normal ja afiinsus 0x3 ({appliedLimits})");
            }
            finally
            {
                self.PriorityClass = oldPriority;
                self.ProcessorAffinity = oldAffinity;
            }
        }
        var gone = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true })!;
        gone.WaitForExit();
        string failed = PerformanceSettings.ApplyToProcess(gone, d, 8);
        gone.Dispose();
        check(failed.Length > 0 && PerformanceSettings.ApplyToProcess(null!, d, 8).Length > 0, "ApplyToProcess: lõppenud või puuduv protsess ei viska erindit, tagastab põhjuse");
    }

    private static async Task RunAsync(Action<bool, string> check)
    {
        string dir = Path.Combine(Path.GetTempPath(), "perf-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // ── Tarnitav settings.json: 12 võtit vaikeväärtustega, config_version 2.7.17 ──
            string shippedDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
            string shippedText = File.ReadAllText(Path.Combine(shippedDir, "settings.json"));
            using (var doc = JsonDocument.Parse(shippedText))
            {
                var r = doc.RootElement;
                check(PerformanceSettings.Keys.All(k => r.TryGetProperty(k, out _))
                      && r.GetProperty("perf_nest_memory_mode").GetString() == "auto" && r.GetProperty("perf_nest_memory_pct").GetInt32() == 50
                      && r.GetProperty("perf_nest_memory_mb").GetInt32() == 4096 && r.GetProperty("perf_nest_cpu_mode").GetString() == "auto"
                      && r.GetProperty("perf_nest_cpu_count").GetInt32() == 4 && r.GetProperty("perf_nest_cpu_reserve").GetInt32() == 1
                      && r.GetProperty("perf_nest_priority").GetString() == "below_normal" && r.GetProperty("perf_render_mode").GetString() == "auto"
                      && r.GetProperty("perf_redraw_min_interval_ms").GetInt32() == 500 && r.GetProperty("perf_log_heartbeat_s").GetInt32() == 10
                      && r.GetProperty("perf_failed_runs_keep").GetInt32() == 5,
                    "tarnitav settings.json: 11 jõudluse võtit vaikeväärtustega");
                check(r.GetProperty("config_version").GetString() == "2.7.29" && ConfigUpgrade.TargetVersion == "2.7.29",
                    "tarnitav settings.json: config_version 2.7.29 (= ConfigUpgrade.TargetVersion; 2.7.29 lisas machines.json twinline) – uuendus lisab võtmed 2.7.16 ja 2.7.17 paigaldusele");
            }
            var shipped = await new SettingsRepository(shippedDir).LoadSettingsAsync();
            var defaults = new AppSettings();
            check(Same(shipped, defaults), "tarnitav settings.json laetuna = koodi vaikeväärtused");
            check(!ConfigValidator.ValidateSettingsJson(shippedText).Any(i => i.Message.Contains("perf_")), "tarnitav settings.json: jõudluse võtmetel pole hoiatusi");

            // ── Puuduvad võtmed = vaikeväärtused; edasi-tagasi kõigi 11 võtmega ──
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{\"theme\":\"light\",\"oma_voti\":7}");
            var repo = new SettingsRepository(dir);
            var s = await repo.LoadSettingsAsync();
            check(Same(s, defaults), "settings.json ilma perf_* võtmeteta → koodi vaikeväärtused");
            s.PerfNestMemoryMode = "mb"; s.PerfNestMemoryPct = 35; s.PerfNestMemoryMb = 6144; s.PerfNestCpuMode = "count"; s.PerfNestCpuCount = 6;
            s.PerfNestCpuReserve = 2; s.PerfNestPriority = "idle"; s.PerfRenderMode = "software"; s.PerfRedrawMinIntervalMs = 750; s.PerfLogHeartbeatS = 0;
            s.PerfFailedRunsKeep = 12;
            await repo.SaveSettingsAsync(s);
            var back = await repo.LoadSettingsAsync();
            string saved = File.ReadAllText(Path.Combine(dir, "settings.json"));
            check(Same(back, s) && back.PerfNestMemoryMb == 6144 && back.PerfLogHeartbeatS == 0 && saved.Contains("\"perf_nest_memory_mode\": \"mb\"")
                  && saved.Contains("\"perf_nest_memory_mb\": 6144") && saved.Contains("\"perf_log_heartbeat_s\": 0") && saved.Contains("\"oma_voti\": 7"),
                "settings.json: 11 jõudluse võtit salvestuvad ja loetakse tagasi; tundmatu võti jääb alles");
            using (var doc = JsonDocument.Parse(SettingsRepository.SerializeSettings(back)))
                check(PerformanceSettings.Keys.All(k => doc.RootElement.TryGetProperty(k, out _))
                      && doc.RootElement.GetProperty("perf_nest_cpu_count").ValueKind == JsonValueKind.Number
                      && doc.RootElement.GetProperty("perf_render_mode").GetString() == "software",
                    "settings eksport (seadete pakett): 11 jõudluse võtit kaasas, arvud arvudena");

            // ── Leebe laadimine: tekst-arv, murdarv, suurtähed, vale tüüp → loetakse või vaikeväärtus ──
            File.WriteAllText(Path.Combine(dir, "settings.json"), """
                { "perf_nest_memory_mode": "MB", "perf_nest_memory_pct": "40", "perf_nest_memory_mb": 2048.0, "perf_nest_cpu_mode": 5,
                  "perf_nest_cpu_count": "kaheksa", "perf_nest_cpu_reserve": 2.4, "perf_nest_priority": "Idle", "perf_render_mode": ["software"],
                  "perf_redraw_min_interval_ms": 1e3, "perf_log_heartbeat_s": null, "perf_failed_runs_keep": true }
                """);
            var lenient = await repo.LoadSettingsAsync();
            check(lenient.PerfNestMemoryMode == "mb" && lenient.PerfNestMemoryPct == 40 && lenient.PerfNestMemoryMb == 2048 && lenient.PerfNestCpuMode == "auto"
                  && lenient.PerfNestCpuCount == 4 && lenient.PerfNestCpuReserve == 2 && lenient.PerfNestPriority == "idle" && lenient.PerfRenderMode == "auto"
                  && lenient.PerfRedrawMinIntervalMs == 1000 && lenient.PerfLogHeartbeatS == 10 && lenient.PerfFailedRunsKeep == 5,
                "leebe laadimine: \"MB\" → mb, \"40\" → 40, 2048.0 → 2048, 2.4 → 2, 1e3 → 1000; vale tüüp (arv režiimina, tekst arvuna, massiiv, null, true) → vaikeväärtus");
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{ \"perf_nest_memory_pct\": 1e99, \"perf_nest_memory_mb\": -1e99, \"perf_nest_cpu_count\": 3000000000 }");
            var huge = await repo.LoadSettingsAsync();
            check(huge.PerfNestMemoryPct == int.MaxValue && huge.PerfNestMemoryMb == int.MinValue && huge.PerfNestCpuCount == int.MaxValue
                  && PerformanceSettings.NestMemoryPct(huge) == 90 && PerformanceSettings.NestMemoryMb(huge) == 512
                  && PerformanceSettings.NestCpuCount(new AppSettings { PerfNestCpuMode = "count", PerfNestCpuCount = huge.PerfNestCpuCount }, 20) == 20,
                "leebe laadimine: hiigelarv ei tekita ületäitumist (int piiridesse), kasutamisel lähim lubatud väärtus");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static void Validator(Action<bool, string> check)
    {
        static List<ValidationIssue> Perf(string json) => ConfigValidator.ValidateSettingsJson(json).Where(i => i.Message.Contains("perf_")).ToList();

        // Piirid on lubatud, kõik hoiatused (mitte vead).
        string edgesLow = """
            { "perf_nest_memory_mode": "auto", "perf_nest_memory_pct": 10, "perf_nest_memory_mb": 512, "perf_nest_cpu_mode": "auto", "perf_nest_cpu_count": 1,
              "perf_nest_cpu_reserve": 0, "perf_nest_priority": "normal", "perf_render_mode": "auto", "perf_redraw_min_interval_ms": 100,
              "perf_log_heartbeat_s": 0, "perf_failed_runs_keep": 0 }
            """;
        string edgesHigh = """
            { "perf_nest_memory_mode": "mb", "perf_nest_memory_pct": 90, "perf_nest_memory_mb": 262144, "perf_nest_cpu_mode": "count", "perf_nest_cpu_count": 256,
              "perf_nest_cpu_reserve": 8, "perf_nest_priority": "idle", "perf_render_mode": "software", "perf_redraw_min_interval_ms": 5000,
              "perf_log_heartbeat_s": 600, "perf_failed_runs_keep": 50 }
            """;
        check(Perf(edgesLow).Count == 0 && Perf(edgesHigh).Count == 0
              && Perf("{ \"perf_log_heartbeat_s\": 5, \"perf_nest_memory_mode\": \"percent\", \"perf_render_mode\": \"hardware\", \"perf_nest_priority\": \"below_normal\" }").Count == 0
              && Perf("{}").Count == 0,
            "kontroll: vahemike servad (10/90, 512/262144, 1/256, 0/8, 100/5000, 0/5/600, 0/50) ja kõik lubatud režiimid läbivad hoiatuseta; puuduvad võtmed samuti");

        var ranges = new (string Key, string Bad, string Expect)[]
        {
            ("perf_nest_memory_pct", "9", "10–90"), ("perf_nest_memory_pct", "91", "10–90"),
            ("perf_nest_memory_mb", "511", "512–262144"), ("perf_nest_memory_mb", "262145", "512–262144"),
            ("perf_nest_cpu_count", "0", "1–256"), ("perf_nest_cpu_count", "257", "1–256"),
            ("perf_nest_cpu_reserve", "-1", "0–8"), ("perf_nest_cpu_reserve", "9", "0–8"),
            ("perf_redraw_min_interval_ms", "99", "100–5000"), ("perf_redraw_min_interval_ms", "5001", "100–5000"),
            ("perf_log_heartbeat_s", "-1", "5–600"), ("perf_log_heartbeat_s", "4", "5–600"), ("perf_log_heartbeat_s", "601", "5–600"),
            ("perf_failed_runs_keep", "-1", "0–50"), ("perf_failed_runs_keep", "51", "0–50"),
        };
        var rangeMisses = ranges.Where(t =>
        {
            var issues = Perf($"{{ \"{t.Key}\": {t.Bad} }}");
            return !(issues.Count == 1 && issues[0].Severity == Severity.Warning && issues[0].Source == "settings.json"
                     && issues[0].Message.Contains(t.Key) && issues[0].Message.Contains(t.Expect));
        }).Select(t => $"{t.Key}={t.Bad}").ToList();
        check(rangeMisses.Count == 0, $"kontroll: {ranges.Length} vahemikust väljas väärtust → igaüks üks hoiatus võtme ja vahemikuga" + (rangeMisses.Count == 0 ? "" : ": " + string.Join(", ", rangeMisses)));
        check(Perf("{ \"perf_log_heartbeat_s\": 3 }").Single().Message.Contains("0 = väljas"), "kontroll: perf_log_heartbeat_s 3 → hoiatus ütleb „0 = väljas või 5–600”");

        var modes = new (string Key, string Bad, string Allowed)[]
        {
            ("perf_nest_memory_mode", "\"gb\"", "auto, percent, mb"), ("perf_nest_cpu_mode", "\"all\"", "auto, count"),
            ("perf_nest_priority", "\"high\"", "normal, below_normal, idle"), ("perf_render_mode", "\"gpu\"", "auto, hardware, software"),
            ("perf_nest_memory_mode", "3", "auto, percent, mb"), ("perf_render_mode", "true", "auto, hardware, software"),
        };
        var modeMisses = modes.Where(t =>
        {
            var issues = Perf($"{{ \"{t.Key}\": {t.Bad} }}");
            return !(issues.Count == 1 && issues[0].Severity == Severity.Warning && issues[0].Message.Contains(t.Key) && issues[0].Message.Contains(t.Allowed));
        }).Select(t => $"{t.Key}={t.Bad}").ToList();
        check(modeMisses.Count == 0, $"kontroll: {modes.Length} tundmatut režiimi (ka vale tüüp) → hoiatus lubatud väärtuste loendiga" + (modeMisses.Count == 0 ? "" : ": " + string.Join(", ", modeMisses)));

        var kinds = Perf("{ \"perf_nest_memory_pct\": \"palju\", \"perf_nest_cpu_count\": true, \"perf_failed_runs_keep\": [5], \"perf_nest_memory_mb\": 2048.5 }");
        check(kinds.Count == 4 && kinds.All(i => i.Severity == Severity.Warning) && kinds.Any(i => i.Message.Contains("perf_nest_memory_mb") && i.Message.Contains("täisarv")),
            "kontroll: arvuvõti tekstina, tõeväärtusena, massiivina või murdarvuna → hoiatus (peab olema täisarv)");
        string worst = "{ \"perf_nest_memory_mode\": \"x\", \"perf_nest_memory_pct\": 0, \"perf_nest_memory_mb\": 1, \"perf_nest_cpu_mode\": \"x\", \"perf_nest_cpu_count\": 999, "
                       + "\"perf_nest_cpu_reserve\": 99, \"perf_nest_priority\": \"x\", \"perf_render_mode\": \"x\", \"perf_redraw_min_interval_ms\": 1, "
                       + "\"perf_log_heartbeat_s\": 1, \"perf_failed_runs_keep\": 999 }";
        worst=worst.Replace("{ ","{ \"perf_app_memory_limit_gb\": 999, ");
        var all = ConfigValidator.ValidateSettingsJson(worst);
        check(all.Count == 12 && !ConfigFileExchange.HasErrors(all) && PerformanceSettings.Keys.All(k => all.Count(i => i.Message.Contains("'" + k + "'")) == 1),
            "kontroll: kõik 12 võtit vigased → 12 hoiatust, mitte ühtegi viga (import ei keeldu, kasutatakse lähimat lubatud väärtust)");
    }

    private static bool Same(AppSettings a, AppSettings b)
        => a.PerfAppMemoryLimitGb == b.PerfAppMemoryLimitGb && a.PerfNestMemoryMode == b.PerfNestMemoryMode && a.PerfNestMemoryPct == b.PerfNestMemoryPct && a.PerfNestMemoryMb == b.PerfNestMemoryMb
           && a.PerfNestCpuMode == b.PerfNestCpuMode && a.PerfNestCpuCount == b.PerfNestCpuCount && a.PerfNestCpuReserve == b.PerfNestCpuReserve
           && a.PerfNestPriority == b.PerfNestPriority && a.PerfRenderMode == b.PerfRenderMode && a.PerfRedrawMinIntervalMs == b.PerfRedrawMinIntervalMs
           && a.PerfLogHeartbeatS == b.PerfLogHeartbeatS && a.PerfFailedRunsKeep == b.PerfFailedRunsKeep;
}
