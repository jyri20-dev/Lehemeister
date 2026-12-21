using System.Globalization;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

namespace CuttingParameters;

/// <summary>
/// Lõikeaja profiil 2.7.15 (Core <see cref="CutTimeProfile"/>, integraatori laine 2 eeltöö, spetsifikatsioon ptk 1.6 ja 7.4 p 6):
/// tarnitud 2.7.16 boost-masinad (disc, laser1, gaas; machines.json testi väljundi ConfigData-st) annavad profiiliga 2.7.15
/// (<see cref="CutTimeProfile.CloneAsLegacy"/>) <see cref="BoostTests"/> (i) c5c875e kuldväärtuse bitt-täpselt; ilma profiilita
/// (boost) mitte. Sünteetiline rida ja detail on samad mis BoostTests (i)-s.
/// </summary>
public static class ProfileGoldenTests
{
    /// <summary>c5c875e (2.7.15) kuldväärtus (= BoostTests.GoldenCalculateStop): LttTimeOptions.From vaikemasinaga, stop, a 1,8, KK 5×t.</summary>
    private const double GoldenCalculateStop = 28.33101111111111;

    public static void Run(Action<bool, string> check, IReadOnlyDictionary<string, MachineConfig> machines)
    {
        // Sünteetiline rida (BoostTests): v_GK 3,0, v_KK 1,2 m/min, MK puudub, PCS 200 / PCS-red 100 ms, kiirendus 6, 4 mm N2.
        var cols = Fixtures.Names.Concat(CuttingParameterTable.LstExtraColumns).ToArray();
        var raw = Fixtures.Row(1, "SS040MD0-N2S0-30-2", "TC41", 8000, "1.4301", 20002, "4", "7,9", "EAA20", 2, "3", "-1", "1,2", "200", "100",
            accel: "6", accelRed: "6");
        var row = CuttingParameterRow.FromRaw(cols.Select(c => raw.TryGetValue(c, out var v) ? v : string.Empty).ToArray(), CuttingParameterTable.BuildIndex(cols));
        var match = new LttMatch(row, row, 0, interpolated: false, clamped: false)
            { Group = row.Group, PowerW = row.PowerW, Material = "1.4301", Gas = "N2", ThicknessMm = 4 };
        var part = new List<ContourInfo>
        {
            new() { LengthMm = 1200, BBoxWMm = 400, BBoxHMm = 200, IsOuter = true, CornerCount = 4 },
            new() { LengthMm = 62.832, BBoxWMm = 20, BBoxHMm = 20 },
            new() { LengthMm = 12.566, BBoxWMm = 4, BBoxHMm = 4 },
        };
        var settings = new AppSettings();
        var golden = LttCutTimeModel.PartTime(match, part, 4, LttTimeOptions.From(settings, new MachineConfig { Id = "disc" }));
        check(golden.TotalS == GoldenCalculateStop, $"profiil 2.7.15: BoostTests (i) kuldväärtus {GoldenCalculateStop.ToString("R", CultureInfo.InvariantCulture)} s taasesitatud");

        foreach (var id in new[] { "disc", "laser1", "gaas" })
        {
            var shipped = machines[id];
            var (legacy, _) = CutTimeProfile.CloneAsLegacy(shipped, settings);
            var t15 = LttCutTimeModel.PartTime(match, part, 4, LttTimeOptions.From(settings, legacy));
            var t16 = LttCutTimeModel.PartTime(match, part, 4, LttTimeOptions.From(settings, shipped));
            check(shipped.LttModel == LttModels.Boost && t15.TotalS == GoldenCalculateStop && !t15.IsBoost && t15.ClassSummary == golden.ClassSummary
                  && t15.CutS == golden.CutS && t15.PierceS == golden.PierceS && t15.MotionS == golden.MotionS
                  && t16.IsBoost && t16.TotalS != GoldenCalculateStop && shipped.LttModel == LttModels.Boost,
                $"profiil 2.7.15: tarnitud {id} (boost, a {shipped.LttBoost.CornerAccel.ToString(CultureInfo.InvariantCulture)}) → CloneAsLegacy = c5c875e kuldväärtus bitt-täpselt "
                + $"({t15.TotalS.ToString("R", CultureInfo.InvariantCulture)} s; boost {t16.TotalS.ToString("0.#####", CultureInfo.InvariantCulture)} s)");
        }
    }
}
