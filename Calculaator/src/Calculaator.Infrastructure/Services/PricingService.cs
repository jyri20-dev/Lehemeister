using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Kalkulatsioonimootoriga samaväärsed valemid Pythoni calculator.py-st porteeritud C#-sse.
///
/// Valem:
///   materjali kulu = max(kaal×€/kg, pindala×€/m²)
///   lõikeaeg (detaili kohta, Monitori) — üks mudel, neli allikat järjekorras CutTimeSources.Order (Seadete lüliti
///     AppSettings.CutTimeSource: "auto" = masina järjekord cut_time_source_by_machine, selle puudumisel LTT → kalibreering →
///     reeglid; "ltt" = ainult LTT ja rea puudumisel reeglid; "calibration" = LTT vahele); esimene kasutatav allikas võidab:
///     LTT (LttCutTimeModel, TruTops tehnoloogiatabel: masina LTT grupp × võimsus × materjal × gaas × paksus):
///             Σ kontuuride (pikkus / klassi ettenihe + torge + nurgad × v/a + v/a + lisaaeg)
///             (ainult LTT grupiga seotud masinal, kui rida on olemas; kontuurideta real ristküliku + aukude hinnang)
///     kalibreeritud (CutTimeModel, masin × perekond × gaas × paksus):
///             perimeeter / v + läbistused × t_läbistus + t_detail
///             (kalibreeritud paksuste servast kuni 1 mm väljas lähima kihiga, märgitud kalibreerimata; kiht "disabled" vahele)
///     BySofti PAR (BySoftParModel, kohalik bysoft_par.json + cut_time_calibration.json par_model):
///             Σ kontuuride (L/(k_v·v_S) + tp_S + c_pierce + nurgad·v_S/a_nurk + v_S/a_algus + c_kontuur) + c_detail
///     kalibreerimata (tehnoloogiareegel või baastabel):
///             (perimeeter + lead_in×pierces + kerf×pierces×2) / kiirus
///             + kiirliikumise pikkus / rapid_speed + läbistused × pierce_time
///   seadistusaeg / kogus on eraldi (SetupTimeMin), lõikeaja sees ei ole
///   masina kulu = (lõikeaeg + seadistusaeg) × (hourly_rate + gas_rate + consumables_rate)
///   LTT aeg × ltt_time_correction_pct/100 (masin; 100 = TruTopsi aeg) ja ainult lülitiga ActivityFactorScalesTime / (activity_factor/100)
///   inimfaktor (detaili kohta) = handling_per_part_s / 60 (masina käsitsemisaeg tüki kohta; lehe käsitsemisajad – pealepanek,
///     mahavõtt, puhastus, paleti vahetus – kuuluvad nestingu füüsiliste lehtede juurde, Core.Services.HumanFactor); ei ole lõikeaja sees
///   operaatori kulu = (lõikeaeg + seadistusaeg + inimfaktor) × operator_hourly_rate × activity_factor/100 (TruTops Calculate'i Tätigkeitsfaktor)
///   2.7.16 total_time_in_price (koguse overload, lisaminutid tüki kohta; 0 ja 0 = ülaltoodud 2.7.15 valem bitt-täpselt):
///     masina kulu alus += masina lisad (lehe tsükkel, detailidevaheline, blokeeriv inimaeg lülitiga);
///     operaatori kulu = (masinaMin × aktiivsus% + inimminutid × operator_factor_pct%) × operator_hourly_rate/60 (inimfaktor s/tk sees)
///   neto = materjal + jääk + lõikamine + gaas + kulumaterjalid + operaator
///   ühikuhind = neto × (1 + üldkulud%) × (1 + marginaal%)
/// </summary>
public static class PricingService
{
    public const string EngineVersion = "2.7.18-cs";

    // ── Lõikekiiruse baastabel [rühm][paksus mm → mm/min] ──────────────────
    // Allikas: must_teras & roostevaba perekonnad 24kW disk laser N2 baasil
    private static readonly Dictionary<string, (double[] T, double[] V)> BaseSpeeds = new()
    {
        ["must_teras"] = (new[] { 1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20d }, new[] { 6000, 4200, 2800, 2000, 1400, 1100, 700, 500, 400, 280, 180d }),
        ["roostevaba"] = (new[] { 1, 2, 3, 4, 5, 6, 8, 10, 12d }, new[] { 5000, 3500, 2400, 1700, 1200, 900, 550, 380, 260d }),
        ["alumiinium"] = (new[] { 1, 2, 3, 4, 5, 6, 8, 10d }, new[] { 7000, 5000, 3600, 2600, 1900, 1400, 900, 600d }),
        ["eri"] = (new[] { 1, 2, 3, 4, 5, 6d }, new[] { 4000, 2800, 2000, 1400, 1000, 800d }),
    };
    private const double RefPowerKw = 24.0;

    // ── Audit logi ──────────────────────────────────────────────────────────

    public static string MakeInputHash(
        double w, double h, double t, int qty, string materialKey,
        double perimeter, int pierceCount,
        MachineConfig machine, AppSettings s, string? gas = null,
        string? gasUsed = null, string? calibrationFingerprint = null, string? lttKey = null, string? parFingerprint = null)
    {
        // 2.7.16: masina oma lõikeaja allikate järjekord ja PAR-tabeli sõrmejälg muudavad aega, seega ka räsi. Ilma
        // cut_time_source_by_machine võtmeta masinal on räsi täpselt 2.7.15 oma (samad väljad samas järjekorras).
        if (CutTimeSources.HasMachineOrder(s, machine.Id))
        {
            var obj2716 = new
            {
                v = EngineVersion,
                machine = machine.Id,
                gas = CutTimeModel.NormalizeGas(gas),
                gas_used = CutTimeModel.NormalizeGas(gasUsed),
                cal = calibrationFingerprint ?? string.Empty,
                ltt = lttKey ?? string.Empty,
                w = Math.Round(w, 3),
                h = Math.Round(h, 3),
                t2 = Math.Round(t, 3),
                q = qty,
                mat = materialKey,
                perim = Math.Round(perimeter, 1),
                pierce = pierceCount,
                oh_pct = Math.Round(s.OverheadPct, 2),
                mg_pct = Math.Round(s.MarginPct, 2),
                src = CutTimeSources.Normalize(s.CutTimeSource),
                corr = Math.Round(machine.LttTimeCorrectionFactor, 4),
                act = s.ActivityFactorScalesTime && machine.ActivityFactorPct is > 0 and < 100 ? machine.ActivityFactorPct : 0,
                order = string.Join(",", CutTimeSources.Order(s, machine)),
                par = parFingerprint ?? string.Empty,
            };
            using var sha2716 = SHA256.Create();
            return WithTimeMultiplierHash(WithTimeAdjustmentHash(Convert.ToHexString(sha2716.ComputeHash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj2716))))[..16], s), machine);
        }
        var obj = new
        {
            v = EngineVersion,
            machine = machine.Id,
            gas = CutTimeModel.NormalizeGas(gas),
            // Kasutatud gaas ja kalibreerimistabeli versioon: ümberkalibreerimine muudab aega, seega ka räsi.
            gas_used = CutTimeModel.NormalizeGas(gasUsed),
            cal = calibrationFingerprint ?? string.Empty,
            // LTT tabeli sõrmejälg + kasutatud rida: uus import või teine rida muudab aega, seega ka räsi.
            ltt = lttKey ?? string.Empty,
            w = Math.Round(w, 3),
            h = Math.Round(h, 3),
            t2 = Math.Round(t, 3),
            q = qty,
            mat = materialKey,
            perim = Math.Round(perimeter, 1),
            pierce = pierceCount,
            oh_pct = Math.Round(s.OverheadPct, 2),
            mg_pct = Math.Round(s.MarginPct, 2),
            // Lõikeaja allika lüliti muudab aega (sama rida/kalibreering, teine allikas), seega ka räsi.
            src = CutTimeSources.Normalize(s.CutTimeSource),
            // LTT aja korrektsioon ja aktiivsusfaktori aja-lüliti muudavad LTT aega, seega ka räsi (vaikimisi 100 / väljas).
            corr = Math.Round(machine.LttTimeCorrectionFactor, 4),
            act = s.ActivityFactorScalesTime && machine.ActivityFactorPct is > 0 and < 100 ? machine.ActivityFactorPct : 0,
        };
        var json = JsonSerializer.Serialize(obj);
        using var sha = SHA256.Create();
        return WithTimeMultiplierHash(WithTimeAdjustmentHash(Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(json)))[..16], s), machine);
    }

    /// <summary>Jüri 28.10: masina aja kordaja muudab aega, seega ka räsi; 1,00 (vaikimisi) → räsi muutumatu (2.7.15/2.7.16 kuldräsid jäävad).</summary>
    private static string WithTimeMultiplierHash(string hash, MachineConfig machine)
    {
        double factor = machine.TimeMultiplierFactor;
        if (factor == 1.0) return hash;
        string tag = Math.Round(factor, 4).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hash + "|time_multiplier=" + tag)))[..16];
    }

    private static string WithTimeAdjustmentHash(string hash, AppSettings settings)
    {
        var active = (settings.CutTimeAdjustments ?? new())
            .Where(row => CutTimeAdjustmentPolicy.IsValid(row) && (row.Percent != 0 || row.MinutesPerPart != 0))
            .Select(row => new CutTimeAdjustment { MaterialGroup = row.MaterialGroup.Trim().ToLowerInvariant(),
                ThicknessMm = row.ThicknessMm, Percent = row.Percent, MinutesPerPart = row.MinutesPerPart })
            .OrderBy(row => row.MaterialGroup, StringComparer.Ordinal).ThenBy(row => row.ThicknessMm).ToList();
        if (active.Count == 0) return hash;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hash + "|" + JsonSerializer.Serialize(active))))[..16];
    }

    // ── Lõikekiirus ────────────────────────────────────────────────────────

    public static double GetCutSpeedMmMin(MaterialConfig mat, MachineConfig machine, TechnologyRule? technology = null)
    {
        if (technology?.CutSpeedMmMin is > 0)
            return technology.CutSpeedMmMin.Value;

        var group = mat.Group.ToLowerInvariant();
        if (!BaseSpeeds.TryGetValue(group, out var table))
            table = BaseSpeeds["must_teras"];

        double baseSpeed = Interpolate(table.T, table.V, mat.ThicknessMm);
        double powerFactor = machine.PowerKw > 0 ? Math.Sqrt(machine.PowerKw / RefPowerKw) : 1.0;
        double speedFactor = mat.SpeedFactor > 0 ? mat.SpeedFactor : 1.0;
        return Math.Max(100, baseSpeed * powerFactor * speedFactor);
    }

    // ── Kiirliikumise kauguse hinnang ───────────────────────────────────────

    private static double EstimateRapidMm(double widthMm, double heightMm, int pierces, double rapidFactor)
    {
        widthMm = Math.Max(widthMm, 1);
        heightMm = Math.Max(heightMm, 1);
        rapidFactor = rapidFactor > 0 ? rapidFactor : 1.0;

        double travel = (widthMm + heightMm) * 1.35 + Math.Max(widthMm, heightMm) * 0.75;
        double reposition = pierces * Math.Max(Math.Min(widthMm, heightMm) * 0.35, 12.0);
        return (travel + reposition) * rapidFactor;
    }

    private static (double WidthMm, double HeightMm) EstimatePartSize(double widthMm, double heightMm, double areaMm2, double perimeterMm)
    {
        if (widthMm > 0 && heightMm > 0)
            return (widthMm, heightMm);

        if (areaMm2 > 0 && perimeterMm > 0)
        {
            double semiPerimeter = perimeterMm / 2.0;
            double discriminant = Math.Max(0, semiPerimeter * semiPerimeter - 4.0 * areaMm2);
            double sideA = (semiPerimeter + Math.Sqrt(discriminant)) / 2.0;
            double sideB = Math.Max(1.0, semiPerimeter - sideA);
            if (sideA > 0 && sideB > 0)
                return (Math.Max(sideA, sideB), Math.Min(sideA, sideB));
        }

        if (areaMm2 > 0)
        {
            double side = Math.Sqrt(areaMm2);
            return (side, side);
        }

        return (200, 100);
    }

    // ── Peamine kalkulatsioon ──────────────────────────────────────────────

    public static CalcResult Calculate(
        double areaMm2, double perimeterMm, double thicknessMm, int pierceCount,
        MaterialConfig? mat, MachineConfig? machine, AppSettings? settings)
    {
        if (mat == null || machine == null || settings == null)
            return new CalcResult();

        return Calculate(0, 0, areaMm2, perimeterMm, thicknessMm, pierceCount, mat, machine, settings, null);
    }

    public static CalcResult Calculate(
        double areaMm2, double perimeterMm, double thicknessMm, int pierceCount, int quantity,
        MaterialConfig? mat, MachineConfig? machine, AppSettings? settings)
    {
        if (mat == null || machine == null || settings == null)
            return new CalcResult();

        return Calculate(0, 0, areaMm2, perimeterMm, thicknessMm, pierceCount, quantity, mat, machine, settings, null);
    }

    /// <param name="extraMachineMinPerPart">2.7.16 (<c>total_time_in_price</c>): masina lisaminutid tüki kohta (lehe tsükkel,
    /// detailidevaheline aeg; blokeeriv inimaeg, kui <c>blocking_to_machine_rate</c>) – lisandub masina, gaasi ja kulumaterjalide
    /// kulu alusesse (tunnihindadega). Seadistus on hinnas juba olemas (<see cref="MachineConfig.SetupTimeMin"/> / kogus).</param>
    /// <param name="extraPersonMinPerPart">2.7.16: inimminutid tüki kohta (<c>JobTimePartShare.PersonMinPerPiece</c>) – operaatori kulu on
    /// siis <c>(masinaMin · aktiivsus%/100 + inimMin · operaatori tegur%/100) · tunnihind/60</c> ja legacy
    /// <see cref="CalcResult.HumanFactorMin"/> ei lisandu (inimminutid sisaldavad seda juba).</param>
    /// <param name="operatorFactorPct"><c>human_factor.json pricing.operator_factor_pct</c> (vaikimisi 100).</param>
    /// <param name="extraBlockingMinPerPart">Kui palju <paramref name="extraMachineMinPerPart"/>-ist on blokeerivat inimaega: see läheb
    /// masina tunnihinnaga, aga mitte operaatori masinaaja osasse (inimene on need minutid juba inimminutites).</param>
    /// <remarks>Kui <paramref name="extraMachineMinPerPart"/> ja <paramref name="extraPersonMinPerPart"/> on 0, on arvutus bitt-täpselt 2.7.15.</remarks>
    public static CalcResult Calculate(
        double widthMm, double heightMm, double areaMm2, double perimeterMm, double thicknessMm, int pierceCount, int quantity,
        MaterialConfig mat, MachineConfig machine, AppSettings settings, IReadOnlyList<TechnologyRule>? technologies,
        CutTimeCalibration? calibration = null, string? gas = null,
        CuttingParameterTable? ltt = null, IReadOnlyList<ContourInfo>? contours = null, TruTopsRules? rules = null,
        double extraMachineMinPerPart = 0, double extraPersonMinPerPart = 0, double operatorFactorPct = 100, double extraBlockingMinPerPart = 0)
    {
        quantity = Math.Max(1, quantity);

        var result = Calculate(widthMm, heightMm, areaMm2, perimeterMm, thicknessMm, pierceCount, mat, machine, settings, technologies,
            calibration, gas, ltt, contours, rules);
        return ApplyQuantityCosts(result, quantity, machine, settings, extraMachineMinPerPart, extraPersonMinPerPart, operatorFactorPct,
            extraBlockingMinPerPart);
    }

    /// <summary>Koguse overloadi kulud detaili tulemuse peale (seadistus / kogus, masina, gaasi, kulumaterjalide ja operaatori kulu,
    /// üldkulud, marginaal). Loeb ainult <see cref="CalcResult.CutTimeMin"/>, <see cref="CalcResult.HumanFactorMin"/>,
    /// <see cref="CalcResult.MaterialCostEur"/> ja <see cref="CalcResult.RemnantCostEur"/>, mida see ei muuda – seega saab sama tulemust
    /// uuesti hinnata teiste lisaminutitega (2.7.16 <c>total_time_in_price</c> teine käik), ilma lõikeaega uuesti arvutamata.
    /// Muudab ja tagastab <paramref name="result"/>-i (vajadusel <see cref="CalcResult.Clone"/> enne).</summary>
    public static CalcResult ApplyQuantityCosts(CalcResult result, int quantity, MachineConfig machine, AppSettings settings,
        double extraMachineMinPerPart = 0, double extraPersonMinPerPart = 0, double operatorFactorPct = 100, double extraBlockingMinPerPart = 0)
    {
        ArgumentNullException.ThrowIfNull(result);
        quantity = Math.Max(1, quantity);
        // Seadistus jagatakse koguse peale ja läheb ainult kulusse; lõikeaeg (CutTimeMin) jääb detaili masinaajaks.
        var effectiveSetup = machine.SetupTimeMin / quantity;
        var machineMin = result.CutTimeMin + effectiveSetup;

        // 2.7.16 total_time_in_price: lisaminutid ainult siis, kui kutsuja need annab; 0 ja 0 → täpselt 2.7.15 tehted.
        bool extras = extraMachineMinPerPart != 0 || extraPersonMinPerPart != 0;
        double extraMachine = extras ? NonNegativeMin(extraMachineMinPerPart) : 0.0;
        double extraPerson = extras ? NonNegativeMin(extraPersonMinPerPart) : 0.0;
        double operatorCost;
        if (!extras)
            // Inimfaktor (tüki käsitsemine) lisandub ainult operaatori ajale, mitte masina kulule.
            operatorCost = OperatorCost(machineMin + result.HumanFactorMin, machine, settings);
        else
        {
            double blocking = Math.Min(NonNegativeMin(extraBlockingMinPerPart), extraMachine);
            operatorCost = OperatorCostWithPerson(machineMin + extraMachine - blocking, extraPerson, operatorFactorPct, machine, settings);
            machineMin += extraMachine;
        }

        double cutCost = (machineMin / 60.0) * machine.HourlyRate;
        double gasCost = (machineMin / 60.0) * machine.GasHourlyRate;
        double consumablesCost = (machineMin / 60.0) * machine.ConsumablesHourlyRate;
        double neto = result.MaterialCostEur + result.RemnantCostEur + cutCost + gasCost + consumablesCost + operatorCost;
        double overhead = neto * (settings.OverheadPct / 100.0);
        double baseCost = neto + overhead;
        double margin = baseCost * (settings.MarginPct / 100.0);
        double unit = Math.Max(baseCost + margin, settings.MinPartPrice);

        result.SetupTimeMin = Math.Round(effectiveSetup, 4);
        result.CutCostEur = Math.Round(cutCost, 4);
        result.GasCostEur = Math.Round(gasCost, 4);
        result.ConsumablesCostEur = Math.Round(consumablesCost, 4);
        result.OperatorCostEur = Math.Round(operatorCost, 4);
        result.NetCostEur = Math.Round(neto, 4);
        result.BaseCostEur = Math.Round(baseCost, 4);
        result.OverheadEur = Math.Round(overhead, 4);
        result.MarginEur = Math.Round(margin, 4);
        result.TotalPriceEur = Math.Round(unit, 4);
        result.ExtraMachineMin = Math.Round(extraMachine, 4);
        result.ExtraPersonMin = Math.Round(extraPerson, 4);
        return result;
    }

    private static double NonNegativeMin(double value) => double.IsFinite(value) && value > 0 ? value : 0.0;

    public static CalcResult Calculate(
        double widthMm, double heightMm, double areaMm2, double perimeterMm, double thicknessMm, int pierceCount,
        MaterialConfig mat, MachineConfig machine, AppSettings settings, IReadOnlyList<TechnologyRule>? technologies = null,
        CutTimeCalibration? calibration = null, string? gas = null,
        CuttingParameterTable? ltt = null, IReadOnlyList<ContourInfo>? contours = null, TruTopsRules? rules = null)
    {
        if (string.IsNullOrWhiteSpace(gas)) gas = FinestSteelCalculator.Core.Services.CutGasRecommendation.For(mat);
        double thickness = thicknessMm > 0 ? thicknessMm : mat.ThicknessMm;
        // Lõikeaja allikate järjekord (Seaded): üldine „ltt” = LTT → reeglid; „calibration” = kalibreering → reeglid; „auto” =
        // masina oma järjekord cut_time_source_by_machine (nt star12/fiiber kalibreering → BySofti PAR → reeglid) või selle
        // puudumisel 2.7.15 järjekord LTT → kalibreering → reeglid. Esimene kasutatav allikas võidab.
        string source = CutTimeSources.Normalize(settings.CutTimeSource);
        var order = CutTimeSources.Order(settings, machine);
        bool hasOwnOrder = CutTimeSources.HasMachineOrder(settings, machine.Id);
        // Selle masina kihid on peidetud, kui tema oma järjekorras kalibreeringut pole (profiil 2.7.15: fiiber ["ltt","rules"]);
        // teiste masinate järjekord selle masina tulemust ei mõjuta.
        var cal = CutTimeModel.ForMachine(calibration, settings, machine.Id);
        bool useLtt = order.Contains(CutTimeSources.Ltt) && LttCutTimeModel.IsMapped(machine);
        // LTT (TruTops tabel) on allikas ainult LTT grupiga seotud masinal. Automaatsel gaasil eelistab LTT praktika gaasi
        // (BySofti kalibreering: millega seda perekonda sellel masinal sellel paksusel enim lõigatakse); alles siis N2/O2.
        // 2.7.16: praktika gaas ainult siis, kui masinal pole oma järjekorda või selles on kalibreering (profiil 2.7.15 = 2.7.15).
        bool practiceAllowed = !hasOwnOrder || CutTimeSources.MachineListContains(settings, machine.Id, CutTimeSources.Calibration);
        string practiceGas = useLtt && practiceAllowed && LttCutTimeModel.ToLttGas(gas).Length == 0
            ? CutTimeModel.ResolveGas(cal, machine.Id, mat, thickness, string.Empty) : string.Empty;
        LttLookup? lttLookup = useLtt ? LttCutTimeModel.Lookup(ltt, machine, mat, thickness, gas, practiceGas) : null;
        // Kalibreeringu otsing käib alati (gaas ja tehnoloogiareegli valik tulevad sealt); aeg tuleb sealt ainult järjekorra järgi.
        var lookup = CutTimeModel.Lookup(cal, machine.Id, mat, thickness, gas);
        var technology = FindTechnologyRule(mat, machine, thicknessMm, technologies, lookup.Gas);
        double lowAccuracyPct = settings.LowAccuracyMdapePct > 0 ? settings.LowAccuracyMdapePct : CutTimeModel.LowConfidenceMdapePct;

        // ── Allika valik järjekorra järgi ─────────────────────────────────
        LttMatch? lttMatch = null;
        CutTimeCalibrationMatch? calibrated = null;
        BySoftParResult? parTime = null;
        BySoftParAccuracy? parAccuracy = null;
        string parReason = string.Empty, parGas = string.Empty;
        bool parEstimated = false, calibrationInOrder = false, parInOrder = false;
        string kind = CutTimeSourceKinds.Rules;
        foreach (var src in order)
        {
            if (src == CutTimeSources.Ltt)
            {
                if (lttLookup is { Usable: true }) { lttMatch = lttLookup.Match; kind = CutTimeSourceKinds.Ltt; break; }
            }
            else if (src == CutTimeSources.Calibration)
            {
                calibrationInOrder = true;
                // Lähim kiht (Clamped, kuni 1 mm servast) on samuti kalibreeringu allikas; väljalülitatud kiht annab Match = null.
                if (lookup.Match != null)
                {
                    calibrated = lookup.Match with { LowAccuracyThresholdPct = lowAccuracyPct };
                    kind = calibrated.Clamped ? CutTimeSourceKinds.NearestLayer : CutTimeSourceKinds.Calibration;
                    break;
                }
            }
            else if (src == CutTimeSources.BySoftPar)
            {
                parInOrder = true;
                string family = CutTimeModel.ResolveFamily(cal, mat);
                parGas = lookup.Gas.Length > 0 ? lookup.Gas
                    : BySoftParModel.ResolveGas(cal?.Par, machine.Id, family, thickness, CutTimeModel.NormalizeGas(gas));
                IReadOnlyList<ContourInfo> parContours;
                if (contours is { Count: > 0 })
                    parContours = contours;
                else
                {
                    var size = EstimatePartSize(widthMm, heightMm, areaMm2, perimeterMm);
                    parContours = ContourGeometry.Estimate(size.WidthMm, size.HeightMm, perimeterMm, Math.Max(1, pierceCount));
                    parEstimated = true;
                }
                BySoftParParams? parParams = cal != null && cal.ParModel.TryGetValue(machine.Id, out var pp) ? pp : null;
                parTime = BySoftParModel.PartTime(cal?.Par, parParams, machine.Id, family, parGas, thickness, parContours, out parReason);
                if (parTime != null)
                {
                    parAccuracy = BySoftParModel.Accuracy(cal?.ParAccuracy, machine.Id, parTime);
                    kind = CutTimeSourceKinds.BySoftPar;
                    break;
                }
            }
            else
                break; // rules
        }

        // ── Kaal ──────────────────────────────────────────────────────────
        double areaM2 = areaMm2 / 1_000_000.0;
        double volumeCm3 = (areaMm2 / 100.0) * (thicknessMm / 10.0);
        double weightKg = volumeCm3 * mat.Density / 1000.0;

        // ── Materjali kulu (max kg vs m²) ─────────────────────────────────
        double byKg = mat.PricePerKg > 0 ? weightKg * mat.PricePerKg : 0;
        double byM2 = mat.PricePerM2 > 0 ? areaM2 * mat.PricePerM2 : 0;
        double matCost = byKg > 0 && byM2 > 0 ? Math.Max(byKg, byM2) : byKg + byM2;

        // ── Lõikeparameetrid ───────────────────────────────────────────────
        double speedFactor = mat.SpeedFactor > 0 ? mat.SpeedFactor : 1.0;
        double pierceFactor = mat.PierceFactor > 0 ? mat.PierceFactor : 1.0;
        int pierces = Math.Max(1, pierceCount);
        double speed, rapidSpeed, pierceTimeSec, kerfMm, leadInMm, rapidLen, effectiveCutLen, rapidTimeMin;
        double cutTimeMin, pierceTimeMin;
        LttPartTime? lttTime = null;
        bool lttEstimated = false;
        double lttCorrection = 1.0, activityScale = 1.0;
        // TruTopsi reeglistik LTT rea id järgi (trutops_rules.json): klass pindala järgi, torge optionPCS järgi, pealesõit lipuga.
        // Interpoleeritud paksusel alumise rea (RowLo) reeglistik; reeglistiku nimi peab vastama LTT rea nimele (id-nihke kaitse).
        LttRule? lttRule = null;
        string lttRuleNote = string.Empty;
        // 2.7.16 boost-mudel klassiga „size” (TruTops Boost: klass ava suuruse järgi): reeglistiku pindalaklasse ega varureeglit
        // 5×t/15×t ei kasutata, seega „reeglistik puudub, klass 5×t/15×t” (nt LST-read, id ≥ 9 000 000) ja klassipiiride märkus
        // oleksid eksitavad. Aeg ei muutu – ainult allikatekst.
        bool sizeClass = LttModels.Normalize(machine.LttModel) == LttModels.Boost
                         && LttClassModes.Normalize(machine.LttClassMode, machine.LttModel) == LttClassModes.Size;
        if (lttMatch != null && rules != null)
        {
            lttRule = rules.Select(lttMatch.RowLo.Id, machine.LttOptionPcs);
            if (lttRule == null)
                lttRuleNote = sizeClass ? string.Empty : "reeglistik puudub, klass 5×t/15×t";
            else if (!rules.LttNameMatches(lttMatch.RowLo.Id, lttMatch.RowLo.Name))
            {
                lttRuleNote = $"LTT rea {lttMatch.RowLo.Id} nimi ei vasta reeglistikufailile (fail on eksporditud teise LTT tabeli id-dega?)"
                    + (sizeClass ? string.Empty : ", klass 5×t/15×t");
                lttRule = null;
            }
            else if (!sizeClass && lttMatch.Interpolated && rules.Select(lttMatch.RowHi.Id, machine.LttOptionPcs) is { } hiRule
                     && (hiRule.AreaMinGkCm2 != lttRule.AreaMinGkCm2 || hiRule.AreaMinMkCm2 != lttRule.AreaMinMkCm2))
                lttRuleNote = $"ülemise rea {lttMatch.RowHi.Id} reeglistiku {hiRule.Label} klassipiirid erinevad";
        }
        if (lttMatch != null)
        {
            // TruTops LTT: iga kontuur oma klassi ettenihkega, torge klassi järgi, nurgad ja kontuuri algus/lõpp v/a.
            // Materjali speed_factor/pierce_factor ei rakendata: eesmärk on TruTops Calculate'i aja kordamine.
            IReadOnlyList<ContourInfo> contourList;
            if (contours is { Count: > 0 })
                contourList = contours;
            else
            {
                var size = EstimatePartSize(widthMm, heightMm, areaMm2, perimeterMm);
                contourList = ContourGeometry.Estimate(size.WidthMm, size.HeightMm, perimeterMm, pierces);
                lttEstimated = true;
            }
            lttTime = LttCutTimeModel.PartTime(lttMatch, contourList, thickness, LttTimeOptions.From(settings, machine, lttRule));
            speed = lttMatch.FeedMmMin(LttContourClass.GK) * 1000.0;
            rapidSpeed = 0;
            pierceTimeSec = lttMatch.PierceMs(LttContourClass.GK, lttRule?.OptionPcs ?? true) / 1000.0;
            kerfMm = lttMatch.KerfMm ?? 0;
            leadInMm = rapidLen = 0;
            effectiveCutLen = contourList.Sum(c => c.LengthMm);
            cutTimeMin = lttTime.CutS / 60.0;
            pierceTimeMin = lttTime.PierceS / 60.0;
            rapidTimeMin = lttTime.MotionS / 60.0;
            // TruTops Calculate: masina LTT aja korrektsioon (ltt_time_correction_pct, 100 = TruTopsi aeg) ja – ainult lüliti
            // ActivityFactorScalesTime korral – aeg / (aktiivsusfaktor/100). Vaikimisi kumbki ei muuda aega (20 TB Works detaili:
            // STAR12 50 % → TruTopsi aeg = LTT aeg × 1,0). Kordaja rakendub kõigile kolmele osale, et jaotus jääks proportsionaalseks.
            lttCorrection = machine.LttTimeCorrectionFactor;
            activityScale = settings.ActivityFactorScalesTime && machine.ActivityFactorPct is > 0 and < 100 ? machine.ActivityFactorPct / 100.0 : 1.0;
            double scale = lttCorrection / activityScale;
            if (scale != 1.0)
            {
                cutTimeMin *= scale;
                pierceTimeMin *= scale;
                rapidTimeMin *= scale;
            }
        }
        else if (parTime != null)
        {
            // BySofti PAR-mudel: lõige L/(k_v·v_S), torge tp_S + c_pierce, nurgad ja kontuuri algus v/a + lisaajad (kiirkäigu real).
            // Materjali speed_factor/pierce_factor ei rakendata: eesmärk on BySofti aja kordamine (nagu LTT-l).
            speed = parTime.S0SpeedMmMin;
            rapidSpeed = 0;
            pierceTimeSec = parTime.S0PierceS;
            kerfMm = leadInMm = rapidLen = 0;
            effectiveCutLen = parTime.LengthMm;
            cutTimeMin = parTime.CutS / 60.0;
            pierceTimeMin = parTime.PierceS / 60.0;
            rapidTimeMin = (parTime.MotionS + parTime.ExtraS) / 60.0;
        }
        else if (calibrated != null)
        {
            // Sisenemised, kerf, kiirkäik ja jäägi tükeldamine on koefitsientide sees (sobitatud perimeetri
            // ja läbistuste järgi); neid ei liideta eraldi. t_detail läheb kiirkäigu reale. Sama kehtib lähima
            // kihi kohta (Clamped, kuni CutTimeModel.EdgeClampMm väljaspool kalibreeritud paksusi).
            speed = calibrated.CutSpeedMmMin * speedFactor;
            rapidSpeed = 0;
            pierceTimeSec = calibrated.PierceTimeSec * pierceFactor;
            kerfMm = leadInMm = rapidLen = 0;
            effectiveCutLen = perimeterMm;
            rapidTimeMin = calibrated.PartTimeSec / 60.0;
            cutTimeMin = effectiveCutLen / Math.Max(speed, 1.0);
            pierceTimeMin = (pierces * pierceTimeSec) / 60.0;
        }
        else
        {
            speed = GetCutSpeedMmMin(mat, machine, technology);
            rapidSpeed = technology?.RapidSpeedMmMin is > 0
                ? technology.RapidSpeedMmMin.Value
                : machine.RapidSpeedMmMin > 0 ? machine.RapidSpeedMmMin : 30000;
            pierceTimeSec = (technology?.PierceTimeSec ?? (machine.PierceTimeSec > 0 ? machine.PierceTimeSec : 0.5)) * pierceFactor;
            kerfMm = technology?.KerfMm is > 0 ? technology.KerfMm.Value : 0.0;
            leadInMm = technology?.LeadInMm is > 0
                ? technology.LeadInMm.Value
                : Math.Max(1.5 * kerfMm, kerfMm > 0 ? 2.0 : 0.0);

            var partSize = EstimatePartSize(widthMm, heightMm, areaMm2, perimeterMm);
            rapidLen = EstimateRapidMm(partSize.WidthMm, partSize.HeightMm, pierces, technology?.RapidFactor ?? 1.0);
            effectiveCutLen = perimeterMm + leadInMm * pierces + kerfMm * pierces * 2.0;
            rapidTimeMin = rapidLen / Math.Max(rapidSpeed, 1.0);
            cutTimeMin = effectiveCutLen / Math.Max(speed, 1.0);
            pierceTimeMin = (pierces * pierceTimeSec) / 60.0;
        }

        // ── Lõikeaeg (detaili masinaaeg, läheb Monitori) ───────────────────
        double baseCutMin = cutTimeMin + pierceTimeMin + rapidTimeMin;
        var timeAdjustment = CutTimeAdjustmentPolicy.Find(settings.CutTimeAdjustments, mat.Group, thickness);
        double timeAdjustmentMin = timeAdjustment == null ? 0
            : baseCutMin * (timeAdjustment.Percent / 100.0) + timeAdjustment.MinutesPerPart;
        double partCutMin = baseCutMin + timeAdjustmentMin;
        if (!double.IsFinite(partCutMin))
            throw new InvalidOperationException("Ajalisand on liiga suur. Vähenda materjali ja paksuse ajalisandit Seadetes.");
        // Jüri 28.10: masina aja kordaja (time_multiplier) iga allika ajale viimasena – lõpp = alus × LTT korrektsioon (ainult LTT,
        // juba ülal) × aja kordaja; ajalisand on aluse sees, seega kordaja = õige aeg / Calculaatori aeg. Kõik osad skaleeritakse,
        // et jaotus (lõik + torked + kiirkäik + ajalisand = aeg) jääks kokku.
        double timeMultiplier = machine.TimeMultiplierFactor;
        if (timeMultiplier != 1.0)
        {
            cutTimeMin *= timeMultiplier;
            pierceTimeMin *= timeMultiplier;
            rapidTimeMin *= timeMultiplier;
            timeAdjustmentMin *= timeMultiplier;
            partCutMin *= timeMultiplier;
        }

        // Seadistusaeg on eraldi; kulu arvestab lõikeaja + seadistuse (koguse overload jagab seadistuse).
        double setupMin = machine.SetupTimeMin;
        double totalCutMin = partCutMin + setupMin;
        string timeSource;
        if (lttMatch != null && lttTime != null)
        {
            timeSource = "LTT: " + lttMatch.Description + (lttEstimated ? " (kontuurideta hinnang: ristkülik + augud)" : "")
                + (lttTime.ClassSummary.Length > 0 ? $" · {lttTime.ClassSummary}" : "");
            if (lttLookup!.Note.Length > 0)
                timeSource += $"; {lttLookup.Note}";
            // Torkeaeg puudub LTT reast (kõik veerud määramata või kohatäide ≤ 1 ms): torge 0 s, aeg ei ole puhas LTT aeg.
            if (lttTime.PierceMissing)
                timeSource += $"; torkeaeg LTT reas puudub ({lttTime.MissingPierceClasses}), torge arvestatud 0 s";
            // Korrigeeritud LTT aeg on allikas ja auditis nähtav („LTT × 1,10”, „/ aktiivsus 50 %”); 100 % / väljas → tekst muutumatu.
            if (lttCorrection != 1.0)
                timeSource += $"; LTT × {Comma(lttCorrection, "0.00")}";
            if (activityScale != 1.0)
                timeSource += $"; / aktiivsus {machine.ActivityFactorPct} %";
            // Reeglistik (ainult kui trutops_rules.json on laaditud): „reeglistik 3994 1P, klass pindala järgi” või puudumise põhjus.
            if (lttTime.RuleNote.Length > 0)
                timeSource += $"; {lttTime.RuleNote}";
            if (lttRuleNote.Length > 0)
                timeSource += $"; {lttRuleNote}";
            if (LttCornerModels.Normalize(machine.LttCornerModel) == LttCornerModels.Cycle)
                timeSource += "; nurgamudel cycle";
            if (lttTime.LeadInS > 0)
                timeSource += $"; pealesõit {lttTime.LeadInS:0.00} s";
        }
        else if (parTime != null)
        {
            // „BySoft PAR: <fail(id)>, komplektid S0 × n, S3 × m”; madal täpsus, ekstrapolatsioon ja väljalülitatud kiht märgitakse.
            var files = parTime.Files.Count <= 3 ? string.Join(", ", parTime.Files)
                : string.Join(", ", parTime.Files.Take(3)) + $" (+{parTime.Files.Count - 3})";
            timeSource = $"BySoft PAR: {files}, komplektid {parTime.SetSummary}"
                + (parEstimated ? " (kontuurideta hinnang: ristkülik + augud)" : "");
            if (parTime.Interpolated)
                timeSource += $"; interpoleeritud {Comma(parTime.FromThicknessMm, "0.##")}–{Comma(parTime.ToThicknessMm, "0.##")} mm";
            if (parTime.Extrapolated)
                timeSource += $"; ekstrapoleeritud (lähim PAR-paksus {Comma(parTime.FromThicknessMm, "0.##")} mm)";
            if (parTime.FallbackToS0 > 0)
                timeSource += $"; {parTime.FallbackToS0} kontuuri S0-ga (reegel või komplekti kiirus puudub)";
            if (parAccuracy != null && parAccuracy.HoldoutMdapePct > lowAccuracyPct)
                timeSource += $"; madal täpsus (MdAPE {Comma(parAccuracy.HoldoutMdapePct, "0.#")} %)";
            if (lookup.Note.Length > 0)
                timeSource += $"; {lookup.Note}";
            if (calibrationInOrder && lookup.DisabledLayer.Length > 0)
                timeSource += $"; kalibreeringu kiht {lookup.DisabledLayer} välja lülitatud";
            else if (calibrationInOrder && lookup.Reason.Length > 0)
                timeSource += $"; kalibreerimata: {lookup.Reason}";
        }
        else if (source == CutTimeSources.Ltt)
        {
            // Ainult TruTops LTT: rida puudub või masin pole seotud → tehnoloogiareeglid (kalibreeringut ei kasutata), olek kalibreerimata.
            timeSource = "kalibreerimata: LTT rida puudub (allikas: ainult TruTops LTT); "
                + (technology != null ? $"tehnoloogiareegel {technology.Id}" : "baastabel")
                + (lttLookup != null
                    ? $"; LTT: {(lttLookup.Reason.Length > 0 ? lttLookup.Reason : "rida puudub")}"
                    : $"; LTT: masin {machine.Id} pole LTT grupiga seotud");
        }
        else
        {
            timeSource = calibrated is { Clamped: false }
                ? calibrated.Description
                : $"kalibreerimata ({lookup.Reason}); "
                  + (calibrated != null ? $"lähim kiht {calibrated.Layer}"
                     : technology != null ? $"tehnoloogiareegel {technology.Id}" : "baastabel");
            if (lookup.Note.Length > 0)
                timeSource += $"; {lookup.Note}";
            // LTT grupiga seotud masin, aga LTT rida puudub: põhjus jääb nähtavale (aeg tuli teisest allikast).
            if (lttLookup != null)
                timeSource += $"; LTT: {(lttLookup.Reason.Length > 0 ? lttLookup.Reason : "rida puudub")}";
            // 2.7.16 (ainult masina oma järjekorraga): miks BySofti PAR ei kehtinud; väljalülitatud kalibreeringukiht.
            if (parInOrder && parReason.Length > 0)
                timeSource += $"; BySoft PAR: {parReason}";
            if (calibrationInOrder && lookup.DisabledLayer.Length > 0)
                timeSource += $"; kalibreeringu kiht {lookup.DisabledLayer} välja lülitatud";
        }
        // Valitud režiim jääb allika kirjeldusse (Exceli veerg „Lõikeaja allikas”, vihje); automaatsel ei lisata midagi.
        if (source == CutTimeSources.Ltt && lttMatch != null)
            timeSource += "; allikas: ainult TruTops LTT";
        else if (source == CutTimeSources.Calibration)
            timeSource += "; allikas: ainult BySofti kalibreering (TruTops LTT vahele jäetud)";

        if (timeAdjustmentMin > 0 && timeAdjustment != null)
            timeSource += settings.Language == "en"
                ? $"; time addition +{timeAdjustment.Percent:0.##}%, +{timeAdjustment.MinutesPerPart:0.####} min/part"
                : $"; ajalisand +{Comma(timeAdjustment.Percent, "0.##")}%, +{Comma(timeAdjustment.MinutesPerPart, "0.####")} min/tk";
        if (timeMultiplier != 1.0)
            timeSource += settings.Language == "en"
                ? $"; machine time multiplier × {FinestSteelCalculator.Core.Common.TimeMultiplierText.Label(timeMultiplier, true)}"
                : $"; masina aja kordaja × {FinestSteelCalculator.Core.Common.TimeMultiplierText.Label(timeMultiplier)}"; // „× 1,38 (+38 %)”

        // ── Masina kulu komponentide kaupa ─────────────────────────────────
        double hourlyRate = machine.HourlyRate;
        double gasHourlyRate = machine.GasHourlyRate;
        double consumablesRate = machine.ConsumablesHourlyRate;
        double cutCost = (totalCutMin / 60.0) * hourlyRate;
        double gasCost = (totalCutMin / 60.0) * gasHourlyRate;
        double consumablesCost = (totalCutMin / 60.0) * consumablesRate;
        // Inimfaktor tüki kohta (masina handling_per_part_s): ei ole lõikeaja ega masina kulu sees, ainult operaatori kulus.
        double humanFactorMin = HumanFactor.PartMinutes(machine, 1);
        // Operaatori kulu (TruTops Calculate: (aeg + inimfaktor) × Tätigkeitsfaktor × töötaja tunnihind); 0 €/h → 0.
        double operatorCost = OperatorCost(totalCutMin + humanFactorMin, machine, settings);

        // ── Jäägi kulu ────────────────────────────────────────────────────
        double remnantCost = matCost * settings.RemnantCostFactor;

        // ── Kokku ─────────────────────────────────────────────────────────
        double neto = matCost + remnantCost + cutCost + gasCost + consumablesCost + operatorCost;
        double overhead = neto * (settings.OverheadPct / 100.0);
        double baseCost = neto + overhead;
        double margin = baseCost * (settings.MarginPct / 100.0);
        double unit = Math.Max(baseCost + margin, settings.MinPartPrice);

        return new CalcResult
        {
            InputHash = "", // Täidetakse väljas
            MaterialCostEur = Math.Round(matCost, 4),
            RemnantCostEur = Math.Round(remnantCost, 4),
            CutCostEur = Math.Round(cutCost, 4),
            GasCostEur = Math.Round(gasCost, 4),
            ConsumablesCostEur = Math.Round(consumablesCost, 4),
            OperatorCostEur = Math.Round(operatorCost, 4),
            HumanFactorMin = Math.Round(humanFactorMin, 4),
            OperatorHourlyRate = settings.OperatorHourlyRate,
            ActivityFactorPct = machine.ActivityFactorPct,
            LttTimeCorrectionFactor = lttMatch != null ? lttCorrection : 1.0,
            TimeMultiplier = timeMultiplier,
            ActivityFactorScaledTime = activityScale != 1.0,
            OverheadEur = Math.Round(overhead, 4),
            MarginEur = Math.Round(margin, 4),
            NetCostEur = Math.Round(neto, 4),
            BaseCostEur = Math.Round(baseCost, 4),
            TotalPriceEur = Math.Round(unit, 4),
            CutTimeMin = Math.Round(partCutMin, 4),
            CutTimeAdjustmentMin = Math.Round(timeAdjustmentMin, 4),
            CutTimeCutOnly = Math.Round(cutTimeMin, 4),
            CutTimePierceMin = Math.Round(pierceTimeMin, 4),
            CutTimeRapidMin = Math.Round(rapidTimeMin, 4),
            SetupTimeMin = Math.Round(setupMin, 4),
            WeightKg = Math.Round(weightKg, 4),
            AreaM2 = Math.Round(areaM2, 6),
            CutSpeedMmMin = Math.Round(speed, 1),
            RapidSpeedMmMin = Math.Round(rapidSpeed, 1),
            EffectiveCutLenMm = Math.Round(effectiveCutLen, 2),
            RapidLenMm = Math.Round(rapidLen, 2),
            KerfMm = kerfMm,
            LeadInMm = Math.Round(leadInMm, 3),
            PierceTimeSec = Math.Round(pierceTimeSec, 3),
            TechnologyRuleId = kind == CutTimeSourceKinds.Rules ? technology?.Id ?? string.Empty : string.Empty,
            // BySofti PAR-aeg on samuti „kalibreeritud” (BySofti andmetel; CutTimeStatuses ei muutu).
            CutTimeCalibrated = kind is CutTimeSourceKinds.Calibration or CutTimeSourceKinds.BySoftPar,
            CutTimeNearestLayer = kind == CutTimeSourceKinds.NearestLayer,
            CutTimeSource = timeSource,
            CutGas = lttMatch != null ? lttMatch.Gas : parTime != null ? parGas : lookup.Gas,
            CutTimeLtt = lttMatch != null,
            LttRowId = lttMatch?.RowId ?? 0,
            LttKey = lttMatch == null ? string.Empty : lttTime is { RuleId: > 0 } ? $"{lttMatch.Key}+r{lttTime.RuleId}" : lttMatch.Key,
            LttRuleId = lttTime?.RuleId ?? 0,
            LttRuleNote = lttTime == null ? string.Empty : string.Join("; ", new[] { lttTime.RuleNote, lttRuleNote }.Where(n => n.Length > 0)),
            LttClassSummary = lttTime?.ClassSummary ?? string.Empty,
            LttEstimatedContours = lttEstimated,
            LttReason = lttLookup?.Reason ?? string.Empty,
            LttPierceMissing = lttTime?.PierceMissing ?? false,
            LttInterpolated = lttMatch?.Interpolated ?? false,
            HourlyRate = hourlyRate,
            GasHourlyRate = gasHourlyRate,
            ConsumablesRate = consumablesRate,
            OverheadPct = settings.OverheadPct,
            MarginPct = settings.MarginPct,
            RemnantPct = settings.RemnantCostFactor * 100,
            // 2.7.16
            CutTimeSourceKind = kind,
            CutTimeBySoftPar = parTime != null,
            LowAccuracy = calibrated?.LowConfidence == true || parAccuracy?.HoldoutMdapePct > lowAccuracyPct,
            LowAccuracyMdapePct = calibrated != null ? calibrated.HoldoutMdapePct : parAccuracy?.HoldoutMdapePct,
            Extrapolated = kind == CutTimeSourceKinds.NearestLayer || parTime?.Extrapolated == true,
            LttUnverified = lttMatch != null && IsLttUnverified(lttLookup),
        };
    }

    /// <summary>Rühmadevaheline leping (w1-trumpf): LTT otsingu märkus sisaldab seda alamsõnet, kui LTT rida pole kontrollitud
    /// (LST-tabel puudub ja kasutati rpt-d, TC44 O2-nimega rea kohatäide).</summary>
    public const string LttUnverifiedMarker = "LTT kontrollimata";

    /// <summary>Kas LTT otsingu märkus ütleb „LTT kontrollimata” (→ CalcResult.LttUnverified, lõppkontrolli H18).</summary>
    public static bool IsLttUnverified(LttLookup? lookup)
        => lookup?.Note?.Contains(LttUnverifiedMarker, StringComparison.Ordinal) == true;

    private static TechnologyRule? FindTechnologyRule(
        MaterialConfig mat,
        MachineConfig machine,
        double thicknessMm,
        IReadOnlyList<TechnologyRule>? technologies,
        string? gas = null)
    {
        if (technologies == null || technologies.Count == 0)
            return null;

        string machineId = machine.Id.Trim();
        string materialKey = mat.Key.Trim();
        string materialGroup = mat.Group.Trim();
        string materialMark = mat.Mark.Trim();
        if (string.IsNullOrWhiteSpace(gas)) gas = FinestSteelCalculator.Core.Services.CutGasRecommendation.For(mat);
        double thickness = thicknessMm > 0 ? thicknessMm : mat.ThicknessMm;
        // Teadaolev gaas (valitud või perekonna tavaline) välistab teise gaasi reeglid; gaasita reeglid sobivad alati.
        string cutGas = CutTimeModel.NormalizeGas(gas);

        return technologies
            .Where(t => t.Enabled)
            .Where(t => cutGas.Length == 0 || string.IsNullOrWhiteSpace(t.Gas) || string.Equals(t.Gas.Trim(), cutGas, StringComparison.OrdinalIgnoreCase))
            .Where(t => string.IsNullOrWhiteSpace(t.MachineId) || string.Equals(t.MachineId.Trim(), machineId, StringComparison.OrdinalIgnoreCase))
            .Where(t => string.IsNullOrWhiteSpace(t.MaterialKey) || string.Equals(t.MaterialKey.Trim(), materialKey, StringComparison.OrdinalIgnoreCase))
            .Where(t => string.IsNullOrWhiteSpace(t.MaterialGroup) || string.Equals(t.MaterialGroup.Trim(), materialGroup, StringComparison.OrdinalIgnoreCase))
            .Where(t => string.IsNullOrWhiteSpace(t.MaterialMark) || string.Equals(t.MaterialMark.Trim(), materialMark, StringComparison.OrdinalIgnoreCase))
            .Where(t => thickness >= t.ThicknessMinMm - 0.001 && thickness <= t.ThicknessMaxMm + 0.001)
            .OrderByDescending(t => t.Priority)
            .ThenByDescending(t => !string.IsNullOrWhiteSpace(t.MachineId))
            .ThenByDescending(t => !string.IsNullOrWhiteSpace(t.MaterialKey))
            .ThenByDescending(t => !string.IsNullOrWhiteSpace(t.MaterialMark))
            .ThenByDescending(t => !string.IsNullOrWhiteSpace(t.MaterialGroup))
            .ThenBy(t => Math.Abs((t.ThicknessMaxMm - t.ThicknessMinMm) <= 0 ? double.MaxValue : (t.ThicknessMaxMm - t.ThicknessMinMm)))
            .FirstOrDefault();
    }

    // ── TruTops Calculate: operaatori kulu ja aja korrektsiooni hoiatus ─────

    /// <summary>Operaatori kulu €: operaatori aeg (h; masinaaeg – lõikeaeg + seadistus, sama alus kui masina kulul – pluss
    /// inimfaktor ehk käsitsemisaeg, mille kutsuja liidab) × operaatori tunnihind (Seaded) × masina aktiivsusfaktor/100
    /// (TruTopsi Tätigkeitsfaktor). 0 €/h (vaikimisi) → 0: inimfaktor ei mõjuta siis hinda.</summary>
    public static double OperatorCost(double operatorMin, MachineConfig machine, AppSettings settings)
    {
        if (settings.OperatorHourlyRate <= 0 || operatorMin <= 0) return 0.0;
        int pct = Math.Clamp(machine.ActivityFactorPct, 0, 100);
        return (operatorMin / 60.0) * settings.OperatorHourlyRate * pct / 100.0;
    }

    /// <summary>2.7.16 (<c>total_time_in_price</c>): operaatori kulu € = (masinaMin · aktiivsus%/100 + inimMin · operaatori tegur%/100)
    /// · tunnihind/60. Masinaaeg ilma blokeeriva inimajata (see on juba inimminutites); 0 €/h → 0.</summary>
    public static double OperatorCostWithPerson(double machineMin, double personMin, double operatorFactorPct, MachineConfig machine, AppSettings settings)
    {
        if (settings.OperatorHourlyRate <= 0) return 0.0;
        int pct = Math.Clamp(machine.ActivityFactorPct, 0, 100);
        double factor = double.IsFinite(operatorFactorPct) && operatorFactorPct >= 0 ? operatorFactorPct : 100.0;
        double minutes = NonNegativeMin(machineMin) * pct / 100.0 + NonNegativeMin(personMin) * factor / 100.0;
        return minutes <= 0 ? 0.0 : minutes * settings.OperatorHourlyRate / 60.0;
    }

    /// <summary>Monitori ekspordi hoiatus, kui valitud masina LTT aeg on korrigeeritud (ltt_time_correction_pct ≠ 100 või
    /// aktiivsusfaktor skaleerib aega): xlsx veerud C/D ei võrdu siis TruTops Calculate'iga. null = aeg on TruTopsi oma.</summary>
    public static string? TimeCorrectionWarning(MachineConfig? machine, AppSettings? settings, bool english = false)
    {
        if (machine == null) return null;
        bool corrected = machine.LttTimeCorrectionFactor != 1.0;
        bool scaled = settings?.ActivityFactorScalesTime == true && machine.ActivityFactorPct is > 0 and < 100;
        // 2.7.16: masina aeg tuleb programmeerimissüsteemi mudelist (BySoft või TruTops Boost), mitte TruTops Calculate'ist.
        string? model = NewTimeModel(machine, settings);
        string? modelText = model == null ? null
            : english ? $"times: {model} (2.7.16), not TruTops Calculate" : $"ajad: {model} (2.7.16), mitte TruTops Calculate";
        if (!corrected && !scaled) return modelText;
        var parts = new List<string>();
        if (corrected) parts.Add($"× {Comma(machine.LttTimeCorrectionPct, "0.#")} %");
        if (scaled) parts.Add(english ? $"/ activity {machine.ActivityFactorPct} %" : $"/ aktiivsus {machine.ActivityFactorPct} %");
        string how = "LTT " + string.Join(" ", parts);
        string text = english
            ? $"Cutting time is corrected ({how}), it does not equal TruTops"
            : $"Lõikeaeg on korrigeeritud ({how}), ei võrdu TruTopsiga";
        return modelText == null ? text : $"{text}; {modelText}";
    }

    /// <summary>„BySoft”, kui masina oma järjekorras on BySofti PAR või kalibreering enne TruTops LTT-d (või LTT puudub);
    /// „TruTops Boost”, kui masina LTT mudel on boost (machines.json ltt_model); muidu null (2.7.15 aeg).</summary>
    private static string? NewTimeModel(MachineConfig machine, AppSettings? settings)
    {
        if (CutTimeSources.HasMachineOrder(settings, machine.Id))
        {
            var order = CutTimeSources.Order(settings, machine);
            int ltt = order.Contains(CutTimeSources.Ltt) ? IndexOf(order, CutTimeSources.Ltt) : int.MaxValue;
            int bysoft = new[] { CutTimeSources.BySoftPar, CutTimeSources.Calibration }
                .Select(s => order.Contains(s) ? IndexOf(order, s) : int.MaxValue).Min();
            if (bysoft < ltt) return "BySoft";
        }
        // Tüübitud väli (2.7.16 laine 2 eeltöö): profiili vahetus mälus (CutTimeProfile.ApplyLegacy / Apply2716) muudab hoiatust
        // kohe, ka enne machines.json-i uuesti laadimist; koodis loodud boost-masinal (Raw tühi) on hoiatus samuti.
        if (LttModels.Normalize(machine.LttModel) == LttModels.Boost)
            return "TruTops Boost";
        return null;
    }

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == value) return i;
        return -1;
    }

    /// <summary>Arv komaga, lokaadist sõltumata (allikatekst „LTT × 1,10”).</summary>
    private static string Comma(double value, string format)
        => value.ToString(format, System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');

    // ── Lineaarne interpolatsioon ──────────────────────────────────────────

    private static double Interpolate(double[] xs, double[] ys, double x)
    {
        if (xs.Length == 0) return 1000;
        if (x <= xs[0]) return ys[0];
        if (x >= xs[^1]) return ys[^1];
        for (int i = 0; i < xs.Length - 1; i++)
        {
            if (x >= xs[i] && x <= xs[i + 1])
            {
                double t = (x - xs[i]) / (xs[i + 1] - xs[i]);
                return ys[i] + t * (ys[i + 1] - ys[i]);
            }
        }
        return ys[^1];
    }
}

// ── CalcResult ──────────────────────────────────────────────────────────────

public class CalcResult
{
    public string InputHash { get; set; } = "";
    // Kulu komponendid
    public double MaterialCostEur { get; set; }
    public double RemnantCostEur { get; set; }
    public double CutCostEur { get; set; }
    public double GasCostEur { get; set; }
    public double ConsumablesCostEur { get; set; }
    public double OverheadEur { get; set; }
    public double MarginEur { get; set; }
    public double NetCostEur { get; set; }
    public double BaseCostEur { get; set; }
    public double TotalPriceEur { get; set; }
    // Ajad
    public double CutTimeMin { get; set; }
    /// <summary>Material/thickness addition per piece; separate from base cut, pierce and rapid components.</summary>
    public double CutTimeAdjustmentMin { get; set; }
    public double CutTimeCutOnly { get; set; }
    public double CutTimePierceMin { get; set; }
    public double CutTimeRapidMin { get; set; }
    public double SetupTimeMin { get; set; }
    // Muud
    public double WeightKg { get; set; }
    public double AreaM2 { get; set; }
    public double CutSpeedMmMin { get; set; }
    public double RapidSpeedMmMin { get; set; }
    public double EffectiveCutLenMm { get; set; }
    public double RapidLenMm { get; set; }
    public double KerfMm { get; set; }
    public double LeadInMm { get; set; }
    public double PierceTimeSec { get; set; }
    public string TechnologyRuleId { get; set; } = string.Empty;
    // Lõikeaja allikas: kalibreeritud (BySofti andmetel) või kalibreerimata (reeglid), kirjeldus UI-le
    public bool CutTimeCalibrated { get; set; }
    // Kalibreerimata, kuid lähima kihi koefitsientidega (kuni 1 mm väljaspool kalibreeritud paksusi), mitte reeglitest
    public bool CutTimeNearestLayer { get; set; }
    public string CutTimeSource { get; set; } = string.Empty;
    public string CutGas { get; set; } = string.Empty;
    public double HourlyRate { get; set; }
    public double GasHourlyRate { get; set; }
    public double ConsumablesRate { get; set; }
    public double OverheadPct { get; set; }
    public double MarginPct { get; set; }
    public double RemnantPct { get; set; }
    // TruTops LTT: aeg tuli LTT tabelist (allikas "LTT: …"); siis CutTimeCalibrated = false ja CutTimeRapidMin = nurgad/kiirendus
    public bool CutTimeLtt { get; set; }
    public int LttRowId { get; set; }
    /// <summary>Tabeli sõrmejälg + rida (auditi räsi jaoks); tühi, kui aeg ei ole LTT-st.</summary>
    public string LttKey { get; set; } = string.Empty;
    /// <summary>Nt "GK 1 × 2053 mm; KK 6 × 25 mm; 8 nurka".</summary>
    public string LttClassSummary { get; set; } = string.Empty;
    /// <summary>Kontuurid puudusid (vana projekt, käsitsi rida): LTT aeg ristküliku + aukude hinnanguga.</summary>
    public bool LttEstimatedContours { get; set; }
    /// <summary>Miks LTT rida puudus (LTT grupiga masinal); tühi, kui LTT aeg on olemas või masin pole seotud.</summary>
    public string LttReason { get; set; } = string.Empty;
    /// <summary>LTT aeg, aga mõne kasutatud klassi torkeaeg puudub reast (torge 0 s): olek „LTT, torge puudub”, mitte puhas LTT.</summary>
    public bool LttPierceMissing { get; set; }
    /// <summary>LTT aeg kahe rea vahel interpoleeritud (paksusel pole oma rida).</summary>
    public bool LttInterpolated { get; set; }
    // TruTops Calculate: operaatori kulu (aeg × aktiivsusfaktor × tunnihind) ja LTT aja korrektsioon
    /// <summary>Operaatori kulu € (hinnajaotuses eraldi rida „Operaator”, 0 korral peidus); on neto sees.</summary>
    public double OperatorCostEur { get; set; }
    public double OperatorHourlyRate { get; set; }
    /// <summary>Inimfaktor tüki kohta minutites (masina handling_per_part_s / 60; lehe käsitsemine on nestingu asi). Ei ole
    /// lõikeaja (CutTimeMin, Monitor) sees; hinda mõjutab ainult operaatori tunnihinna kaudu (OperatorCostEur).</summary>
    public double HumanFactorMin { get; set; }
    /// <summary>Masina aktiivsusfaktor % (Tätigkeitsfaktor), auditi jaoks.</summary>
    public int ActivityFactorPct { get; set; } = 100;
    /// <summary>Rakendatud LTT aja kordaja (1,0 = TruTopsi aeg); 1,0 ka siis, kui aeg ei ole LTT-st.</summary>
    public double LttTimeCorrectionFactor { get; set; } = 1.0;
    /// <summary>Jüri 28.10: rakendatud masina aja kordaja (MachineConfig.TimeMultiplierFactor; 1,0 = muutmata) – kõigi allikate ajale,
    /// pärast LTT korrektsiooni; <see cref="CutTimeMin"/> ja selle osad sisaldavad seda.</summary>
    public double TimeMultiplier { get; set; } = 1.0;
    /// <summary>Aeg jagati aktiivsusfaktoriga (lüliti AppSettings.ActivityFactorScalesTime) – ei võrdu TruTopsiga.</summary>
    public bool ActivityFactorScaledTime { get; set; }
    /// <summary>TruTopsi reeglistik (TcRegelwerk id), mille järgi klassid ja torge valiti; 0 = varureegel 5×t/15×t.</summary>
    public int LttRuleId { get; set; }
    /// <summary>Nt „reeglistik 3994 1P, klass pindala järgi” või „reeglistik puudub, klass 5×t/15×t”; tühi reeglistikufailita.</summary>
    public string LttRuleNote { get; set; } = string.Empty;

    // ── 2.7.16: lõikeaja allikas, BySofti PAR ja täpsus (lõppkontroll, koguaja kuvamine) ──
    /// <summary>Kust aeg tuli: <see cref="CutTimeSourceKinds"/> (ltt, calibration, nearest_layer, bysoft_par, rules).</summary>
    public string CutTimeSourceKind { get; set; } = string.Empty;
    /// <summary>Aeg tuli BySofti PAR-mudelist (siis ka CutTimeCalibrated = true).</summary>
    public bool CutTimeBySoftPar { get; set; }
    /// <summary>Kasutatud kalibreeringu- või PAR-kihi kontrollvalimi mediaanviga on üle Seadete läve (low_accuracy_mdape_pct).</summary>
    public bool LowAccuracy { get; set; }
    /// <summary>Kasutatud kalibreeringu- või PAR-kihi kontrollvalimi mediaanviga % (null = teadmata või teine allikas).</summary>
    public double? LowAccuracyMdapePct { get; set; }
    /// <summary>Aeg väljaspool andmete vahemikku: kalibreeringu lähim kiht või PAR-i lähim paksus (kuni 1 mm servast).</summary>
    public bool Extrapolated { get; set; }
    /// <summary>LTT aeg, mille rida pole kontrollitud (LTT otsingu märkus „LTT kontrollimata”, w1-trumpf).</summary>
    public bool LttUnverified { get; set; }

    // ── 2.7.16: töö koguaeg hinnas (total_time_in_price, w2-total-ui) ──
    /// <summary>Masina lisaminutid tüki kohta, mis on masina, gaasi ja kulumaterjalide kulus (lehe tsükkel, detailidevaheline aeg,
    /// blokeeriv inimaeg lülitiga); 0 = 2.7.15 hind.</summary>
    public double ExtraMachineMin { get; set; }
    /// <summary>Inimminutid tüki kohta operaatori kulus (koos operaatori teguriga); 0 = 2.7.15 operaatori kulu.</summary>
    public double ExtraPersonMin { get; set; }

    /// <summary>Pinnapealne koopia (kõik väljad on väärtused või muutumatud stringid).</summary>
    public CalcResult Clone() => (CalcResult)MemberwiseClone();
}
