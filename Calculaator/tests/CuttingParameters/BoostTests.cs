using System.Globalization;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

namespace CuttingParameters;

/// <summary>
/// 2.7.16 TRUMPF „boost”-mudel (spetsifikatsioon ptk 1.3.2–1.3.4, w1-trumpf vektorid a–k): käsitsi arvutatud detail
/// (välispiir 400×200 4 nurgaga, Ø20 GK, Ø4 KK, t = 4 mm), klass "size" piiril, kk_size_table, torke varuväärtus, rea
/// kiirendus (AlMg3), nurgajahutus, pealesõit, kiirkäik, "calculate" = 2.7.15 kuldväärtused (c5c875e), variandi reeglid ja
/// PracticeCount viik, ltt_table_source lst/rpt ja „LTT kontrollimata” märkused. Sünteetilised read, mitte rpt.
/// </summary>
public static class BoostTests
{
    // c5c875e (2.7.15) kuldväärtused sama sünteetilise rea ja detaili jaoks (LttTimeOptions.From vaikemasinaga: stop, a 1,8, KK 5×t).
    private const double GoldenCalculateStop = 28.33101111111111;
    private const double GoldenCalculateCycle0138 = 28.77023333333333;
    private const double GoldenCalculateA166 = 29.41736987951807;

    public static void Run(Action<bool, string> check)
    {
        bool Near(double a, double b, double tol = 1e-4) => Math.Abs(a - b) <= tol;
        string Inv(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

        // Sünteetiline rida: v_GK 3,0, v_KK 1,2 m/min (MK puudub → KK), PCS 200 / PCS-red 100 ms, kiirendus 6, 4 mm N2.
        var row = Row(1, "SS040MD0-N2S0-30-2", "TC41", 8000, "1.4301", "4", 2, "3", "1,2", "200", "100", accel: "6");
        var match = Match(row, "1.4301", "N2", 4);
        var part = new List<ContourInfo>
        {
            new() { LengthMm = 1200, BBoxWMm = 400, BBoxHMm = 200, IsOuter = true, CornerCount = 4 },
            new() { LengthMm = 62.832, BBoxWMm = 20, BBoxHMm = 20 },
            new() { LengthMm = 12.566, BBoxWMm = 4, BBoxHMm = 4 },
        };
        var settings = new AppSettings();
        MachineConfig Boost(Action<LttBoostParams>? tune = null)
        {
            var b = new LttBoostParams { CornerAccel = 16.6, ContourS = 0.41, KkSizeFactor = 1.0 };
            tune?.Invoke(b);
            return new MachineConfig { Id = "disc", LttGroup = "TC41", LttPowerW = 8000, LttModel = LttModels.Boost, LttClassMode = LttClassModes.Size, LttBoost = b };
        }
        LttPartTime T(MachineConfig m, IReadOnlyList<ContourInfo> contours, LttMatch? mt = null, double t = 4, LttRule? rule = null)
            => LttCutTimeModel.PartTime(mt ?? match, contours, t, LttTimeOptions.From(settings, m, rule));

        // (a) käsitsi: välispiir 24 + 0,2 + 5·0,05/16,6 + 0,41 = 24,62506; Ø20 GK 1,25664 + 0,2 + 0,05/16,6 + 0,41 = 1,86965;
        //     Ø4 KK 0,6283 + 0,1 + 0,02/16,6 + 0,41 = 1,13952 → 27,63423 s.
        var a = T(Boost(), part);
        double vG = 3.0 / 60, vK = 1.2 / 60;
        double outer = 1200 / 50.0 + 0.2 + 4 * vG / 16.6 + vG / 16.6 + 0.41;
        double h20 = 62.832 / 50.0 + 0.2 + vG / 16.6 + 0.41;
        double h4 = 12.566 / 20.0 + 0.1 + vK / 16.6 + 0.41;
        check(Near(a.TotalS, 27.63423) && Near(a.TotalS, outer + h20 + h4, 1e-9) && Near(outer, 24.62506) && Near(h20, 1.86965) && Near(h4, 1.13952),
            $"boost (a): 400×200 + Ø20 GK + Ø4 KK, a 16,6, c_k 0,41, k 1 → {Inv(a.TotalS)} s (käsitsi 27,63423)");
        check(Near(a.CutS, 24 + 1.25664 + 0.6283, 1e-9) && Near(a.PierceS, 0.5, 1e-12) && Near(a.MotionS, 5 * vG / 16.6 + vG / 16.6 + vK / 16.6 + 3 * 0.41, 1e-9)
              && a.Count(LttContourClass.GK) == 2 && a.Count(LttContourClass.KK) == 1 && a.Count(LttContourClass.MK) == 0 && a.Corners == 4
              && a.RapidS == 0 && a.CoolS == 0 && a.LeadInS == 0 && a.FallbackPierceCount == 0 && !a.PierceMissing && a.IsBoost,
            "boost (a): jaotus lõige / torge / liikumine, klassid GK 2 + KK 1, lisaliikmed 0");
        check(a.ClassSummary.StartsWith("boost; ") && a.ClassSummary == "boost; GK 2 × 631 mm; KK 1 × 13 mm; 4 nurka",
            $"boost (a): ClassSummary algab „boost; ” („{a.ClassSummary}”)");

        // (b) kiirkäik BHH: 0,7124·√(3·400·200)/(100 000/60) = 0,20940 s.
        var b = T(Boost(p => p.RapidMMin = 100), part);
        check(Near(b.RapidS, 0.20940) && Near(b.TotalS, 27.84363) && Near(b.TotalS - a.TotalS, 0.7124 * Math.Sqrt(3 * 400 * 200) / (100000 / 60.0), 1e-9)
              && Near(b.MotionS - a.MotionS, b.RapidS, 1e-12),
            $"boost (b): rapid_m_min 100 → + {Inv(b.RapidS)} s (0,20940), kokku {Inv(b.TotalS)}");
        check(T(Boost(p => p.RapidMMin = 100), part.Take(1).ToList()).RapidS == 0, "boost (b): üks kontuur → kiirkäiku ei lisata");

        // (c) klass "size" piiril (t = 4, k = 1): 4,00 × 4,00 → KK, 4,01 × 3 → GK, välispiir alati GK; mk 3 → 10 × 10 MK, 12,01 × 5 GK.
        ContourInfo Hole(double w, double h) => new() { LengthMm = 2 * (w + h), BBoxWMm = w, BBoxHMm = h };
        check(LttCutTimeModel.ClassifyBySize(Hole(4, 4), 4, 1, 0) == LttContourClass.KK && LttCutTimeModel.ClassifyBySize(Hole(4.01, 3), 4, 1, 0) == LttContourClass.GK
              && LttCutTimeModel.ClassifyBySize(new ContourInfo { LengthMm = 8, BBoxWMm = 2, BBoxHMm = 2, IsOuter = true }, 4, 1, 0) == LttContourClass.GK
              && LttCutTimeModel.ClassifyBySize(Hole(10, 10), 4, 1, 3) == LttContourClass.MK && LttCutTimeModel.ClassifyBySize(Hole(12.01, 5), 4, 1, 3) == LttContourClass.GK
              && LttCutTimeModel.ClassifyBySize(Hole(10, 10), 4, 1, 0) == LttContourClass.GK && LttCutTimeModel.ClassifyBySize(Hole(4, 4), 4, 1, 3) == LttContourClass.KK,
            "boost (c): klass size – 4,00 → KK, 4,01 → GK, välispiir GK; mk 3 → 10 × 10 MK, 12,01 × 5 GK; mk 0 → MK-d pole");
        var cParts = new List<ContourInfo> { Hole(4, 4), Hole(4.01, 3), Hole(10, 10), Hole(12.01, 5) };
        var c0 = T(Boost(), cParts);
        var c3 = T(Boost(p => p.MkSizeFactor = 3), cParts);
        check(c0.Count(LttContourClass.KK) == 1 && c0.Count(LttContourClass.GK) == 3 && c0.Count(LttContourClass.MK) == 0
              && c3.Count(LttContourClass.KK) == 1 && c3.Count(LttContourClass.MK) == 2 && c3.Count(LttContourClass.GK) == 1,
            $"boost (c): PartTime klassid – vaikimisi KK 1 + GK 3 („{c0.ClassSummary}”); mk_size_factor 3 → 4,01 × 3 ja 10 × 10 MK, 12,01 × 5 GK („{c3.ClassSummary}”)");

        // (d) kk_size_table: roostevaba 10–16 mm k = 3 → 12 mm plekil 30 mm auk KK; must teras sama (k = 1) → GK.
        var kkTable = Boost(p => p.KkSizeTable = new() { new LttKkSizeEntry { Material = "1.4301", MinMm = 10, MaxMm = 16, K = 3 } });
        var ss12 = Match(Row(2, "SS120MD0-N2S0-30-2", "TC41", 8000, "1.4301", "12", 2, "1", "0,5", "900", "800"), "1.4301", "N2", 12);
        var st12 = Match(Row(3, "ST120MD0-O2S0-30-2", "TC41", 8000, "1.0038", "12", 1, "1", "0,5", "900", "800"), "1.0038", "O2", 12);
        var hole30 = new List<ContourInfo> { new() { LengthMm = 94.25, BBoxWMm = 30, BBoxHMm = 30 } };
        check(T(kkTable, hole30, ss12, 12).Count(LttContourClass.KK) == 1 && T(kkTable, hole30, st12, 12).Count(LttContourClass.GK) == 1
              && kkTable.LttBoost.KkFactorFor("1.4301", 12) == 3 && kkTable.LttBoost.KkFactorFor("1.4301", 8) == 1 && kkTable.LttBoost.KkFactorFor("1.0038", 12) == 1,
            "boost (d): kk_size_table 1.4301 10–16 mm k 3 → roostevaba 12 mm Ø30 KK, must teras GK");

        // (e) torke varuväärtus: LTT torge −1, t = 20, O2 → 1,9 s ja PierceMissing false; kirjeta → 0 ja PierceMissing true.
        var noPierce = Match(Row(4, "ST200MD0-O2S0-30-2", "TC41", 8000, "1.0038", "20", 1, "0,9", "0,4", "-1000", "-1000"), "1.0038", "O2", 20);
        var one = new List<ContourInfo> { new() { LengthMm = 600, BBoxWMm = 200, BBoxHMm = 100, IsOuter = true } };
        var fb = T(Boost(p => p.PierceFallback = new() { new LttPierceFallbackEntry { Gas = "O2", MinMm = 18, MaxMm = 22, S = 1.9 } }), one, noPierce, 20);
        var noFb = T(Boost(), one, noPierce, 20);
        var otherGas = T(Boost(p => p.PierceFallback = new() { new LttPierceFallbackEntry { Gas = "N2", MinMm = 18, MaxMm = 22, S = 1.5 } }), one, noPierce, 20);
        check(Near(fb.PierceS, 1.9, 1e-12) && !fb.PierceMissing && fb.FallbackPierceCount == 1 && fb.ClassSummary.EndsWith("torke varuväärtus 1 ×")
              && noFb.PierceS == 0 && noFb.PierceMissing && noFb.MissingPierceClasses == "GK" && noFb.FallbackPierceCount == 0
              && otherGas.PierceMissing && otherGas.PierceS == 0 && Near(fb.TotalS - noFb.TotalS, 1.9, 1e-12),
            $"boost (e): pierce_fallback O2 18–22 mm 1,9 s → torge 1,9 s, PierceMissing false („{fb.ClassSummary}”); kirjeta/teise gaasiga → 0 + torge puudub");

        // (f) row_accel_materials AlMg3, rea kiirendus 4 → nurgaliige v_s/4 (mitte v_s/16,6).
        var al = Match(Row(5, "AL040MD0-N2S0-30-2", "TC41", 8000, "AlMg3", "4", 2, "3", "1,2", "200", "100", accel: "4", accelRed: "4"), "AlMg3", "N2", 4);
        var outerOnly = part.Take(1).ToList();
        var fRow = T(Boost(p => p.RowAccelMaterials = new() { "AlMg3" }), outerOnly, al);
        var fNo = T(Boost(), outerOnly, al);
        var fOther = T(Boost(p => p.RowAccelMaterials = new() { "AlMg3" }), outerOnly, match);
        check(Near(fRow.MotionS, 4 * vG / 4 + vG / 4 + 0.41, 1e-12) && Near(fNo.MotionS, 4 * vG / 16.6 + vG / 16.6 + 0.41, 1e-12)
              && Near(fOther.MotionS, 4 * vG / 16.6 + vG / 16.6 + 0.41, 1e-12),
            $"boost (f): AlMg3 rea kiirendus 4 → nurgad + algus {Inv(fRow.MotionS)} s (v/4), ilma {Inv(fNo.MotionS)} s (v/16,6); teine materjal ei muutu");

        // (g) nurgajahutus: corner_cool_factor 1,38 × rea fs_corner_cool_s 3 → + 4 nurka × 4,14 s.
        var coolRow = Row(6, "ST200MD0-O2S0-30-2", "TC41", 8000, "1.0038", "20", 1, "0,9", "0,4", "2000", "2000");
        coolRow.CornerCoolS = 3;
        var cool = Match(coolRow, "1.0038", "O2", 20);
        var g1 = T(Boost(p => p.CornerCoolFactor = 1.38), outerOnly, cool, 20);
        var g0 = T(Boost(), outerOnly, cool, 20);
        check(Near(g1.CoolS, 4 * 4.14, 1e-9) && Near(g1.TotalS - g0.TotalS, 16.56, 1e-9) && Near(g1.MotionS - g0.MotionS, 16.56, 1e-9) && g0.CoolS == 0
              && T(Boost(p => p.CornerCoolFactor = 1.38), outerOnly, match).CoolS == 0,
            "boost (g): corner_cool_factor 1,38 × fs_corner_cool_s 3 → + 4 × 4,14 s; rpt real (jahutus puudub) 0");

        // (h) pealesõit: reeglistiku m_anfahrWeg_GK 2 mm, lead_in_factor 1 → + 2/50 s välispiirile; reeglistikuta LST rea fs_leadin_gk_mm 3 → + 3/50 s.
        var rule = new LttRule { Id = 77, Name = "SS040MD0-N2S0-30-2:1P", Variant = "1P", AnfahrWegGk = 2, AnfahrWegMk = 1, AnfahrWegKk = 1, OptionPcs = true };
        var h1 = T(Boost(p => p.LeadInFactor = 1), outerOnly, rule: rule);
        var h0 = T(Boost(), outerOnly, rule: rule);
        var leadRow = Row(7, "SS040MD0-N2S0-30-2", "TC41", 8000, "1.4301", "4", 2, "3", "1,2", "200", "100", accel: "6");
        leadRow.LeadInGkMm = 3; leadRow.LeadInKkMm = 1;
        var lstLead = Match(leadRow, "1.4301", "N2", 4);
        var h2 = T(Boost(p => p.LeadInFactor = 1), outerOnly, lstLead);
        var h3 = T(Boost(p => p.LeadInFactor = 1), outerOnly);
        check(Near(h1.LeadInS, 2 / 50.0, 1e-12) && Near(h1.TotalS - h0.TotalS, 2 / 50.0, 1e-12) && Near(h1.CutS - h0.CutS, 2 / 50.0, 1e-12)
              && Near(h2.LeadInS, 3 / 50.0, 1e-12) && h3.LeadInS == 0 && h0.LeadInS == 0 && h1.RuleId == 77 && h1.RuleNote == "reeglistik 77 1P",
            $"boost (h): pealesõit reeglistikust 2 mm → + {Inv(h1.LeadInS)} s; LST fs_leadin_gk_mm 3 → + {Inv(h2.LeadInS)} s; kumbagi pole → 0");

        // (i) calculate: sama sisend = 2.7.15 (c5c875e) kuldväärtused bitt-täpselt, ka boost-väljade olemasolul.
        var calc = new MachineConfig { Id = "disc" };
        var calcWithBoostKeys = new MachineConfig
        {
            Id = "disc", LttModel = LttModels.Calculate, LttClassMode = LttClassModes.Size, LttTableSource = LttTableSources.Rpt,
            LttBoost = new LttBoostParams { CornerAccel = 16.6, ContourS = 0.41, RapidMMin = 100, CornerCoolFactor = 1.38, LeadInFactor = 1 },
            LttVariantRules = new() { new LttVariantRule { Match = "^SS", Score = 10 } },
        };
        var i1 = T(calc, part);
        var i2 = T(calcWithBoostKeys, part);
        var i3 = LttCutTimeModel.PartTime(match, part, 4, LttTimeOptions.From(settings, calc) with { CornerModel = LttCornerModels.Cycle, CornerCycleS = 0.138 });
        var i4 = LttCutTimeModel.PartTime(match, part, 4, new LttTimeOptions(5, 15, 16.6, 0.41));
        check(i1.TotalS == GoldenCalculateStop && i2.TotalS == GoldenCalculateStop && i3.TotalS == GoldenCalculateCycle0138 && i4.TotalS == GoldenCalculateA166
              && i1.ClassSummary == "GK 1 × 1200 mm; KK 2 × 38 mm; 4 nurka" && i2.ClassSummary == i1.ClassSummary && !i1.IsBoost
              && i1.CutS == 27.7699 && i1.PierceS == 0.4 && i1.MotionS == 0.1611111111111111,
            $"calculate (i): sama sisend = c5c875e kuldväärtus bitt-täpselt ({i1.TotalS.ToString("R", CultureInfo.InvariantCulture)} s; cycle 0,138 {i3.TotalS.ToString("R", CultureInfo.InvariantCulture)}; a 16,6 {i4.TotalS.ToString("R", CultureInfo.InvariantCulture)}), boost-võtmed ei mõju");
        check(LttTimeOptions.From(settings, new MachineConfig { LttModel = "xyz" }).Model == LttModels.Calculate
              && LttTimeOptions.From(settings, new MachineConfig { LttModel = " Boost " }).Model == LttModels.Boost
              && LttTimeOptions.From(settings, new MachineConfig { LttModel = "boost", LttClassMode = "" }).ClassMode == LttClassModes.Size
              && LttTimeOptions.From(settings, new MachineConfig()).ClassMode == LttClassModes.RulesArea && LttTimeOptions.Default.Model == LttModels.Calculate,
            "LttTimeOptions.From: tundmatu mudel → calculate; boost + tühi klassireegel → size; vaikimisi calculate / rules_area");
        // Koodis loodud boost-masin ilma klassireeglita (nt Apply2716 „boost koodi vaikeväärtustega”) → size, mitte pindala-klass.
        var codeBoost = new MachineConfig { Id = "disc", LttGroup = "TC41", LttPowerW = 8000, LttModel = LttModels.Boost, LttBoost = new LttBoostParams { CornerAccel = 16.6, ContourS = 0.41 } };
        check(codeBoost.LttClassMode == LttClassModes.Size && LttTimeOptions.From(settings, codeBoost).ClassMode == LttClassModes.Size
              && Near(T(codeBoost, part).TotalS, a.TotalS, 1e-12) && T(codeBoost, part).Count(LttContourClass.KK) == 1,
            "MachineConfig { LttModel = boost } ilma LttClassMode-ta → size (sama aeg kui (a)), mitte rules_area");
        // boost + rules_area: klass reeglistiku pindala / varureegli (5×t) järgi, valem boost.
        var ra = T(new MachineConfig { Id = "disc", LttModel = LttModels.Boost, LttClassMode = LttClassModes.RulesArea, LttBoost = new LttBoostParams { CornerAccel = 16.6, ContourS = 0.41 } }, part);
        check(ra.IsBoost && ra.Count(LttContourClass.KK) == 2 && ra.Count(LttContourClass.GK) == 1 && Near(ra.TotalS, outer + 62.832 / 20.0 + 0.1 + vK / 16.6 + 0.41 + h4, 1e-9),
            "boost + rules_area: Ø20 on varureegliga (≤ 5×t) KK, valem boost");

        // (j) variandi reeglid: duplikaadid SC040…-N2S0 (id 1) ja SS040…-N2S0 (id 2), reegel ^(ST|SS|AL) 10 → boost id 2, calculate id 1.
        var dupA = Fix(1, "SC040MD0-N2S0-30-2", "TC41", 8000, "1.4301", "4", 2, "20", "5", "100", "150");
        var dupB = Fix(2, "SS040MD0-N2S0-30-2", "TC41", 8000, "1.4301", "4", 2, "17,5", "3", "100", "100");
        var dupTable = Table(new[] { dupA, dupB });
        var ss4 = new MaterialConfig { Key = "ss4", Group = "roostevaba", Mark = "1.4301", ThicknessMm = 4, Density = 7.9 };
        MachineConfig Tc41(string model, List<LttVariantRule>? rules = null, string source = LttTableSources.Rpt)
            => new() { Id = "disc", LttGroup = "TC41", LttPowerW = 8000, LttModel = model, LttVariantRules = rules ?? new(), LttTableSource = source };
        var preferSs = new List<LttVariantRule> { new() { Match = "^(ST|SS|AL)", Score = 10 }, new() { Match = "^(SC|ES|OS|HS)", Score = -10 } };
        check(LttCutTimeModel.Lookup(dupTable, Tc41(LttModels.Boost, preferSs), ss4, 4, "").Match!.RowId == 2
              && LttCutTimeModel.Lookup(dupTable, Tc41(LttModels.Calculate, preferSs), ss4, 4, "").Match!.RowId == 1
              && LttCutTimeModel.Lookup(dupTable, Tc41(LttModels.Boost), ss4, 4, "").Match!.RowId == 1,
            "variant (j): reegel ^(ST|SS|AL) 10 → boost valib SS (id 2), calculate SC (id 1); reegliteta boost = 2.7.15 järjekord");
        check(LttCutTimeModel.Lookup(dupTable, Tc41(LttModels.Boost, new() { new() { Match = "^SS", Gas = "O2", Score = 10 } }), ss4, 4, "").Match!.RowId == 1
              && LttCutTimeModel.Lookup(dupTable, Tc41(LttModels.Boost, new() { new() { Match = "^SS", MinMm = 5, MaxMm = 10, Score = 10 } }), ss4, 4, "").Match!.RowId == 1
              && LttCutTimeModel.Lookup(dupTable, Tc41(LttModels.Boost, new() { new() { Match = "^(SS", Score = 10 }, new() { Match = "^SS", Score = 1 } }), ss4, 4, "").Match!.RowId == 2
              && LttCutTimeModel.Lookup(dupTable, Tc41(LttModels.Boost, new() { new() { Match = "^(SS", Score = 10 } }), ss4, 4, "").Match!.RowId == 1,
            "variant (j): reegli gaas ja paksusvahemik piiravad; vigane regex jäetakse vahele");
        var practiceTable = Table(new[] { With(dupA, "fs_practice_count", "3"), With(dupB, "fs_practice_count", "7") });
        var practiceSwap = Table(new[] { With(dupA, "fs_practice_count", "9"), With(dupB, "fs_practice_count", "7") });
        var both = new List<LttVariantRule> { new() { Match = "N2S0", Score = 10 } };
        check(LttCutTimeModel.Lookup(practiceTable, Tc41(LttModels.Boost, both), ss4, 4, "").Match!.RowId == 2
              && LttCutTimeModel.Lookup(practiceSwap, Tc41(LttModels.Boost, both), ss4, 4, "").Match!.RowId == 1
              && LttCutTimeModel.Lookup(practiceTable, Tc41(LttModels.Calculate, both), ss4, 4, "").Match!.RowId == 1
              && practiceTable.Rows.Single(r => r.Id == 2).PracticeCount == 7 && dupTable.Rows.All(r => r.PracticeCount == 0),
            "variant (j): viik (sama skoor) → suurem PracticeCount (7 > 3 → id 2; 9 > 7 → id 1); calculate ei kasuta praktikat");

        // (k) ltt_table_source: lst + LST-rida → LST-rida ja sõrmejälg; lst ilma LST-ridadeta → rpt + „LTT kontrollimata”.
        var lstRow = With(With(Fix(9000001, "SS040MD0-N2H0-30-2", "TC41", 8000, "1.4301", "4", 2, "17,5", "3", "100", "100"), "fs_source", "LST"), "fs_practice_count", "5");
        var lst = Table(new[] { lstRow });
        var rptWithLst = Table(new[] { dupA, dupB });
        rptWithLst.Lst = lst;
        var kLst = LttCutTimeModel.Lookup(rptWithLst, Tc41(LttModels.Boost, source: LttTableSources.Lst), ss4, 4, "");
        var kRpt = LttCutTimeModel.Lookup(rptWithLst, Tc41(LttModels.Boost, source: LttTableSources.Rpt), ss4, 4, "");
        var kMissing = LttCutTimeModel.Lookup(dupTable, Tc41(LttModels.Boost, source: LttTableSources.Lst), ss4, 4, "");
        var otherGroupLst = Table(new[] { With(Fix(9000002, "SS040MD0-N2S0-30-2", "TC44", 24000, "1.4301", "4", 2, "30", "5", "100", "100"), "fs_source", "LST") });
        var rptOtherLst = Table(new[] { dupA, dupB });
        rptOtherLst.Lst = otherGroupLst;
        var kOtherGroup = LttCutTimeModel.Lookup(rptOtherLst, Tc41(LttModels.Boost, source: LttTableSources.Lst), ss4, 4, "");
        check(kLst.Usable && kLst.Match!.RowId == 9000001 && kLst.Match.TableFingerprint == lst.Fingerprint && kLst.Match.TableFingerprint != rptWithLst.Fingerprint
              && kLst.Match.Row.Source == "LST" && kLst.Match.Row.PracticeCount == 5 && !kLst.Note.Contains("LTT kontrollimata")
              && kRpt.Match!.RowId == 1 && kRpt.Match.TableFingerprint == rptWithLst.Fingerprint,
            $"source (k): lst + LST-rida → rida 9000001, sõrmejälg LST-tabelist ({lst.Fingerprint}); rpt-allikas ei kasuta LST-i");
        check(kMissing.Usable && kMissing.Match!.RowId == 1 && kMissing.Note.Contains("LTT kontrollimata") && kMissing.Note.Contains(LttCutTimeModel.LstMissingNote)
              && kOtherGroup.Usable && kOtherGroup.Match!.RowId == 1 && kOtherGroup.Note.Contains(LttCutTimeModel.LstMissingNote)
              && LttCutTimeModel.LstMissingNote == "LTT kontrollimata: LST-tabel puudub, kasutatud rpt",
            $"source (k): lst, LST-ridu grupil pole (fail puudub / teine grupp) → rpt-rida + „{kMissing.Note}”");
        var emptyRpt = new CuttingParameterTable { Lst = lst };
        var kEmpty = LttCutTimeModel.Lookup(emptyRpt, Tc41(LttModels.Boost, source: LttTableSources.Lst), ss4, 4, "");
        var kEmptyRpt = LttCutTimeModel.Lookup(emptyRpt, Tc41(LttModels.Boost), ss4, 4, "");
        var kEmptyCalc = LttCutTimeModel.Lookup(emptyRpt, Tc41(LttModels.Calculate), ss4, 4, "");
        var kEmptyOtherLst = LttCutTimeModel.Lookup(new CuttingParameterTable { Lst = otherGroupLst }, Tc41(LttModels.Boost, source: LttTableSources.Lst), ss4, 4, "");
        check(kEmpty.Usable && kEmpty.Match!.RowId == 9000001 && !kEmpty.Note.Contains("LTT kontrollimata")
              && kEmptyRpt.Match == null && kEmptyRpt.Reason == "LTT tabel puudub" && kEmptyCalc.Match == null && kEmptyCalc.Reason == "LTT tabel puudub"
              && kEmptyOtherLst.Match == null && kEmptyOtherLst.Reason.Contains("pole lehetabeli ridu") && kEmptyOtherLst.Note.Contains(LttCutTimeModel.LstMissingNote)
              && LttCutTimeModel.Lookup(new CuttingParameterTable(), Tc41(LttModels.Boost, source: LttTableSources.Lst), ss4, 4, "").Reason == "LTT tabel puudub",
            "source (k): tühi rpt-tabel + LST → lst-masin LST-rida (mitte „LTT tabel puudub”), rpt-masin (boost/calculate) „LTT tabel puudub” nagu 2.7.15; "
            + $"LST ainult teisel grupil → „{kEmptyOtherLst.Reason}” + märkus; tühi ilma LST-ita → „LTT tabel puudub”");
        // TC44 rpt kohatäide: nimi …-O2S0…, gaas N2 → „LTT kontrollimata: rea nimi O2, gaas N2 (TC44 rpt kohatäide)” ainult 2.7.16 mudeli
        // masinal (ltt_model boost või ltt_table_source lst). Profiil 2.7.15 (calculate + rpt) jääb 2.7.15 allikatekstiga ja
        // CalcResult.LttUnverified = false, muidu hoiataks lõppkontroll H18 Laser 1 O2-ridadel ka 2.7.15 profiilis (integraatori laine 1 leid 1).
        const string placeholderNote = "LTT kontrollimata: rea nimi O2, gaas N2 (TC44 rpt kohatäide)";
        var tc44 = Table(new[] { Fix(23100, "ST060MD0-O2S0-30-2:TC44-DK-24000-0-99999-12-1.0038-1-100-1-0-200", "TC44", 24000, "1.0038", "6", 2, "21", "5,5", "300", "200") });
        var st6 = new MaterialConfig { Key = "st6", Group = "must_teras", Mark = "S355", ThicknessMm = 6, Density = 7.85 };
        var laser1 = new MachineConfig { Id = "laser1", LttGroup = "TC44", LttPowerW = 24000 };                                   // calculate + rpt = profiil 2.7.15
        var laser1Boost = new MachineConfig { Id = "laser1", LttGroup = "TC44", LttPowerW = 24000, LttModel = LttModels.Boost };
        var laser1Lst = new MachineConfig { Id = "laser1", LttGroup = "TC44", LttPowerW = 24000, LttTableSource = LttTableSources.Lst };
        var k44 = LttCutTimeModel.Lookup(tc44, laser1Boost, st6, 6, "");
        var k44LstRow = LttCutTimeModel.Lookup(Table(new[] { With(Fix(9000003, "ST060MD0-O2S0-30-2", "TC44", 24000, "1.0038", "6", 2, "21", "5,5", "300", "200"), "fs_source", "LST") }), laser1Boost, st6, 6, "");
        var tc44O2 = Table(new[] { Fix(23101, "ST060MD0-O2S0-30-2:TC44-DK-24000-0-99999-12-1.0038-1-100-1-0-200", "TC44", 24000, "1.0038", "6", 1, "3", "1", "300", "200") });
        check(k44.Usable && k44.Note.Contains(placeholderNote)
              && !k44LstRow.Note.Contains("LTT kontrollimata") && !LttCutTimeModel.Lookup(tc44O2, laser1Boost, st6, 6, "").Note.Contains("LTT kontrollimata"),
            $"source (k): boost-masin, TC44 rpt rida nimega O2, gaas N2 → „{k44.Note}”; LST-rida või päris O2 rida → märkuseta");
        var k44Legacy = LttCutTimeModel.Lookup(tc44, laser1, st6, 6, "");
        var k44LstSource = LttCutTimeModel.Lookup(tc44, laser1Lst, st6, 6, "");
        var (legacyMachine, legacySettings) = CutTimeProfile.CloneAsLegacy(laser1Boost, new AppSettings());
        var k44Cloned = LttCutTimeModel.Lookup(tc44, legacyMachine, st6, 6, "");
        check(k44Legacy.Usable && k44Legacy.Match!.RowId == 23100 && k44Legacy.Gas == "N2" && k44Legacy.Note.Length == 0
              && CutTimeProfile.IsLegacy(legacyMachine, legacySettings) && k44Cloned.Usable && k44Cloned.Match!.RowId == 23100 && k44Cloned.Note.Length == 0
              && k44LstSource.Usable && k44LstSource.Match!.RowId == 23100 && k44LstSource.Note.Contains(LttCutTimeModel.LstMissingNote) && k44LstSource.Note.Contains(placeholderNote),
            "source (k): profiil 2.7.15 (calculate + rpt; ka CloneAsLegacy boost-masinast) → sama rida 23100 ja gaas N2 ilma „LTT kontrollimata” märkuseta; "
            + "lst-masin ilma LST-ridadeta → rpt-rida mõlema märkusega");
        // Sama läbi PricingService'i: profiil 2.7.15 → LttUnverified = false (lõppkontroll H18 vaikib nagu 2.7.15-s), boost → true; aeg sama.
        // L7 (Jüri, 07.10.2026): tühi gaas must terasel = soovitus O2, kuid TC44 rpt tabelis on ainult N2 gaasiga rida – seega valitakse gaas N2 selgelt
        // (muidu: „valitud gaasiga O2 rida puudub”, LTT-d ei kasutata; vt allpool).
        var res2715 = PricingService.Calculate(400, 200, 80000, 1275.4, 6, 3, st6, laser1, settings, null, null, "N2", tc44, part);
        var res2716 = PricingService.Calculate(400, 200, 80000, 1275.4, 6, 3, st6, laser1Boost, settings, null, null, "N2", tc44, part);
        var res2716Auto = PricingService.Calculate(400, 200, 80000, 1275.4, 6, 3, st6, laser1Boost, settings, null, null, "", tc44, part);
        check(!res2716Auto.CutTimeLtt && res2716Auto.CutGas == "O2" && res2716Auto.LttReason.Contains("valitud gaasiga O2 rida puudub (saadaval N2)") && !res2716Auto.LttUnverified,
            $"source (k, L7): tühi gaas = soovitus O2, TC44 rpt tabelis ainult N2 rida → LTT-d ei kasutata, põhjus „{res2716Auto.LttReason}”");
        check(res2715.CutTimeLtt && res2715.LttRowId == 23100 && !res2715.LttUnverified && !res2715.CutTimeSource.Contains("LTT kontrollimata")
              && res2716.CutTimeLtt && res2716.LttRowId == 23100 && res2716.LttUnverified && res2716.CutTimeSource.Contains(placeholderNote)
              && res2715.CutTimeMin > 0,
            $"source (k): PricingService profiil 2.7.15 → LttUnverified = false ({res2715.CutTimeMin:0.####} min, „{res2715.CutTimeSource}”); boost → true");
    }

    // ── abi ──────────────────────────────────────────────────────────────────

    /// <summary>Tüübitud rida otse (LttMatch-i jaoks): Fixtures.Row → FromRaw fs_* veergudega.</summary>
    private static CuttingParameterRow Row(int id, string name, string group, int power, string material, string t, int gasId, string vGK, string vKK,
        string tPcs, string tPcsRed, string accel = "6", string accelRed = "6")
    {
        var d = Fix(id, name, group, power, material, t, gasId, vGK, vKK, tPcs, tPcsRed, accel, accelRed);
        var cols = Columns();
        return CuttingParameterRow.FromRaw(cols.Select(c => d.TryGetValue(c, out var v) ? v : string.Empty).ToArray(), CuttingParameterTable.BuildIndex(cols));
    }

    private static Dictionary<string, string> Fix(int id, string name, string group, int power, string material, string t, int gasId, string vGK, string vKK,
        string tPcs, string tPcsRed, string accel = "6", string accelRed = "6")
        => Fixtures.Row(id, name, group, power, material, 20002, t, "7,9", "EAA20", gasId, vGK, "-1", vKK, tPcs, tPcsRed, accel: accel, accelRed: accelRed);

    private static Dictionary<string, string> With(Dictionary<string, string> d, string key, string value)
    {
        var c = new Dictionary<string, string>(d, StringComparer.Ordinal) { [key] = value };
        return c;
    }

    private static string[] Columns() => Fixtures.Names.Concat(CuttingParameterTable.LstExtraColumns).ToArray();

    private static CuttingParameterTable Table(IEnumerable<Dictionary<string, string>> rows)
    {
        var cols = Columns();
        var t = new CuttingParameterTable { ColumnNames = cols };
        t.RebuildRows(rows.Select(d => cols.Select(c => d.TryGetValue(c, out var v) ? v : string.Empty).ToArray()));
        t.Fingerprint = t.ComputeFingerprint();
        return t;
    }

    private static LttMatch Match(CuttingParameterRow row, string material, string gas, double t)
        => new(row, row, 0, interpolated: false, clamped: false) { Group = row.Group, PowerW = row.PowerW, Material = material, Gas = gas, ThicknessMm = t };
}
