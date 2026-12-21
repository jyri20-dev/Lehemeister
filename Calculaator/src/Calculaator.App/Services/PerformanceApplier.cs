using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.IO;
using System.Text.Json;
using System.Windows.Interop;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.17 jõudluse seadete rakendamine rakenduse poolel. Praegu üks asi: akna joonistamise režiim
/// (<c>settings.json</c> <c>perf_render_mode</c> → <c>RenderOptions.ProcessRenderMode</c>), mis seatakse üks kord käivitusel
/// enne esimese akna loomist. „software” = <c>SoftwareOnly</c>; „auto” ja „hardware” = <c>Default</c> (WPF kasutab graafikakaarti,
/// kui draiver seda lubab – riistvaralist joonistamist ei saa WPF-is peale sundida). Meetodid ei viska ega logi: tulemus on
/// logirida, mille kutsuja kirjutab logisse.
/// </summary>
public static class PerformanceApplier
{
    /// <summary>Käivitusel rakendatud režiim ("auto" | "hardware" | "software"); null = <see cref="ApplyRenderMode"/> pole kutsutud
    /// (leht „Jõudlus” näitab selle järgi, kas salvestatud valik juba kehtib või rakendub järgmisel käivitusel).</summary>
    public static string? AppliedRenderMode { get; private set; }

    /// <summary>Seab protsessi joonistamisrežiimi seadete järgi. Kutsutakse üks kord käivitusel (integraator: App.OnStartup).
    /// Tagastab logirea, nt „Akna joonistamine: tarkvaraline (perf_render_mode = software)”.</summary>
    public static string ApplyRenderMode(AppSettings? settings)
    {
        string mode = PerformanceSettings.RenderMode(settings ?? new AppSettings());
        try
        {
            RenderOptions.ProcessRenderMode = mode == PerformanceSettings.RenderSoftware ? RenderMode.SoftwareOnly : RenderMode.Default;
            AppliedRenderMode = mode;
            return mode switch
            {
                PerformanceSettings.RenderSoftware => "Akna joonistamine: tarkvaraline (perf_render_mode = software)",
                PerformanceSettings.RenderHardware => "Akna joonistamine: riistvaraline, kui WPF seda lubab (perf_render_mode = hardware)",
                _ => "Akna joonistamine: WPF otsustab (perf_render_mode = auto)",
            };
        }
        catch (Exception ex)
        {
            return $"Akna joonistamise režiimi ({mode}) ei saanud seada: {ex.Message}";
        }
    }

    /// <summary>Nesting-mootori piirid selle käivituse jaoks: seaded + selle arvuti mälu (praegu vaba) ja tuumad. Kutsutakse iga
    /// nestingu alguses (integraator: NestPage → NestRequest); mikrosekundid, ei viska.</summary>
    public static NestProcessLimits NestLimits(AppSettings? settings)
    {
        return FinestSteelCalculator.Infrastructure.Services.PackingSolverNestingService.RuntimeLimits(settings ?? new AppSettings());
    }

    /// <summary>Mälu, mille järgi nestingu mälupiir arvutatakse (baidid): arvuti füüsiline ja praegu vaba mälu, mõlemad piiratud
    /// mälupiiriga tööobjektiga, milles rakendus võib töötada (<c>InJob</c>; nt terminaliserveri seanss või testi mälupiir) – sama, mida
    /// nesting-teenus ise kasutab, kui päring piiri ei anna. Teenuse vastuseta (0) loetakse arvuti mälu otse. Ei viska.</summary>
    public static (long Physical, long Free, bool InJob) NestMemory()
    {
        var (total, available, inJob) = FinestSteelCalculator.Infrastructure.Services.PackingSolverNestingService.MemoryBudget();
        if (total > 0) return (total, Math.Max(0, available), inJob);
        var (physical, free) = SystemInfoProvider.ReadMemory();
        return (physical, free, false);
    }

    /// <summary>Sama, kuid loeb <c>perf_render_mode</c> otse faili <paramref name="configDir"/>\settings.json-ist (sünkroonselt,
    /// enne seadete laadimist ja esimese akna loomist). Puuduv või vigane fail = „auto”.</summary>
    public static string ApplyRenderModeFromConfig(string configDir)
        => ApplyRenderMode(new AppSettings { PerfRenderMode = ReadRenderMode(configDir) });

    /// <summary><c>perf_render_mode</c> failist normaliseeritult; puuduv fail, vigane JSON või vale tüüp = „auto”.</summary>
    public static string ReadRenderMode(string configDir)
    {
        try
        {
            string path = Path.Combine(configDir ?? string.Empty, "settings.json");
            if (!File.Exists(path)) return PerformanceSettings.RenderAuto;
            using var stream = File.OpenRead(path);          // voost lugemine jätab UTF-8 BOM-i vahele
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(PerformanceSettings.KeyRenderMode, out var value) && value.ValueKind == JsonValueKind.String)
                return PerformanceSettings.NormalizeRenderMode(value.GetString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { }
        return PerformanceSettings.RenderAuto;
    }
}
