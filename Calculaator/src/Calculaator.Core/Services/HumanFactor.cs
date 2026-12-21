using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Inimfaktor – operaatori käsitsemisajad, mis ei ole masina lõikeaeg (Jüri 25.09: „kaua lauda puhastab, lehte vahetab jne”).
/// Puhas arvutus masina seadetest (<see cref="MachineConfig"/> handling_*), ilma UI-ta:
/// <list type="bullet">
/// <item>lehe kohta (min): pealepanek + mahavõtt/restvõre + laua puhastus + paleti vahetus – <see cref="SheetMinutes"/>;</item>
/// <item>detaili kohta (s → min): käsitsemine/sorteerimine × kogus / 60 – <see cref="PartMinutes"/>;</item>
/// <item>töö kohta: Σ füüsilised lehed (NestSheet.RepeatCount) × lehe minutid + Σ toodetud detailid × tüki minutid – <see cref="JobMinutes"/>.</item>
/// </list>
/// Lõikeaega (Monitori veerud C/D) see vaikimisi ei muuda; Seadete lüliti human_factor_in_monitor lisab selle xlsx aegadesse
/// (MonitorSheetWriter.ApplyHumanFactor) ja PricingService lisab aja operaatori kulule (tunnihind × aktiivsusfaktor).
/// Negatiivne seade loetakse 0-ks.
/// <para><b>2.7.16:</b> see klass on 2.7.15 <b>fassaad</b> (API ja käitumine muutmata; PricingService, MonitorSheetWriter,
/// NestPage, NestingPdfExportService jt kutsuvad seda edasi). Kaalupõhine inimfaktor ja töö koguaeg on
/// <see cref="HumanFactorModel"/> ja <see cref="JobTime"/> (<c>ConfigData\human_factor.json</c>, <see cref="HumanFactorConfig"/>):
/// <list type="bullet">
/// <item>masina <c>machines.&lt;id&gt;.mode = legacy</c> arvutab sama valemiga (<see cref="HumanFactorModel.EvaluateLegacy"/>) ja annab
///   samade väärtustega bitt-täpselt sama tulemuse kui <see cref="Job"/>;</item>
/// <item><c>HumanFactorConfig == null</c> (fail laadimata) → <see cref="JobTime.Compute"/> kasutab siinseid meetodeid (<c>handling_*</c>)
///   ja kõik 2.7.15 väljundid jäävad samaks;</item>
/// <item><c>machines.json</c> <c>handling_*</c> väärtused migreeritakse esimesel käivitusel <c>human_factor.json</c>-i legacy-plokkidesse
///   (<c>HumanFactorRepository.LoadAsync</c>); legacy-väärtuse muutmisel kirjutatakse need siia tagasi
///   (<c>HumanFactorRepository.SyncLegacyToMachines</c>), kaalupõhisel masinal on need 0.</item>
/// </list></para>
/// </summary>
public static class HumanFactor
{
    /// <summary>Käsitsemisaeg ühe füüsilise lehe kohta minutites: pealepanek + mahavõtt (restvõre) + laua puhastus + paleti vahetus.</summary>
    public static double SheetMinutes(MachineConfig? machine)
        => machine == null ? 0.0
            : NonNegative(machine.HandlingSheetLoadMin) + NonNegative(machine.HandlingSheetUnloadMin)
              + NonNegative(machine.HandlingTableCleanMin) + NonNegative(machine.HandlingPalletChangeMin);

    /// <summary>Detailide käsitsemisaeg minutites: sekundit tüki kohta × kogus / 60.</summary>
    public static double PartMinutes(MachineConfig? machine, int quantity)
        => machine == null || quantity <= 0 ? 0.0 : NonNegative(machine.HandlingPerPartS) * quantity / 60.0;

    /// <summary>Kas masinal on mõni käsitsemisaeg seatud (muidu ei näidata ridu ega hoiatusi).</summary>
    public static bool IsConfigured(MachineConfig? machine)
        => SheetMinutes(machine) > 0 || (machine != null && NonNegative(machine.HandlingPerPartS) > 0);

    /// <summary>Töö inimfaktor minutites: Σ füüsilised lehed (RepeatCount) × lehe minutid + Σ toodetud detailid × tüki minutid.</summary>
    public static double JobMinutes(MachineConfig? machine, IEnumerable<NestSheet>? sheets)
        => Job(machine, sheets).TotalMinutes;

    /// <summary>Töö jaotus (statistika vihje, PDF): füüsilised lehed, toodetud detailid ja kummagi osa minutid.</summary>
    public static HumanFactorBreakdown Job(MachineConfig? machine, IEnumerable<NestSheet>? sheets)
    {
        int physicalSheets = 0, parts = 0;
        foreach (var sheet in sheets ?? Array.Empty<NestSheet>())
        {
            if (sheet.PlacedParts.Count == 0) continue;
            int repeat = Math.Max(1, sheet.RepeatCount);
            physicalSheets += repeat;
            parts += sheet.PlacedParts.Count * repeat;
        }
        double perSheet = SheetMinutes(machine);
        double perPartS = machine == null ? 0.0 : NonNegative(machine.HandlingPerPartS);
        return new HumanFactorBreakdown(physicalSheets, parts, perSheet, perPartS,
            physicalSheets * perSheet, PartMinutes(machine, parts));
    }

    private static double NonNegative(double value) => double.IsFinite(value) && value > 0 ? value : 0.0;
}

/// <summary>Inimfaktori jaotus: lehti × min/leht + detaile × s/tk.</summary>
public sealed record HumanFactorBreakdown(int PhysicalSheets, int Parts, double SheetMinutesEach, double PartSecondsEach,
    double SheetsMinutes, double PartsMinutes)
{
    public double TotalMinutes => SheetsMinutes + PartsMinutes;
}
