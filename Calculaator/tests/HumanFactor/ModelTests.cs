using System.Text.Json;
using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>Mudeli testid: vaikeväärtused (a), T1–T10 (b–i4), cfg == null (m) ja lisajuhud.</summary>
internal static class ModelTests
{
    /// <summary>Spetsifikatsiooni ptk 2.2 näidis 1:1 (ainult <c>updated</c> on vaikeväärtuste kuupäev). Masinaplokkide
    /// <c>between_parts_s</c> (disc 0,36, laser1 0,44, gaas 0,38) on D10 järgi w1-trumpf [L] mõõtmisest (integraatori laine 2 eeltöö,
    /// ptk 7.4 p 6; näidise algväärtused 0,5 / 0,3 / 0,17).</summary>
    public const string SpecJson = """
        {
          "schema": "finest.human_factor", "version": 1, "updated": "2026-09-29", "updated_by": "",
          "notes": "Vaikeajad on hinnangud (TruTops Calculate'is 0); kinnitada ajauuringuga.",
          "activities": {
            "sheet_search":     { "enabled": true, "min_per_sheet_type": 5.0 },
            "sheet_prepare":    { "enabled": true, "min_per_sheet": 0.5 },
            "sheet_load":       { "enabled": true, "class_table": "sheet_classes" },
            "sheet_unload":     { "enabled": true, "class_table": "sheet_classes", "unload_mode": "pick_on_pallet" },
            "skeleton_remove":  { "enabled": true, "class_table": "sheet_classes" },
            "table_clean":      { "enabled": true,
                                  "by_thickness": [ {"max_mm":3,"min_per_sheet":0.3}, {"max_mm":8,"min_per_sheet":0.5},
                                                    {"max_mm":15,"min_per_sheet":1.0}, {"max_mm":null,"min_per_sheet":2.0} ],
                                  "deep_clean_min": 0.0, "deep_clean_every_sheets": 0 },
            "part_handling":    { "enabled": true, "class_table": "part_classes", "extra_s_per_part": 0.0 },
            "microjoint_break": { "enabled": true, "s_per_microjoint": 1.0 },
            "lift_setup":       { "enabled": true, "min_per_job": 3.0 },
            "part_sort":        { "enabled": false, "s_per_part_type_per_sheet": 0.0 }
          },
          "sheet_classes": [
            { "id":"S0","label":"1 inimene","max_kg":25,"persons":1,"min":1.0,"lift":false,"size_max_mm":2000 },
            { "id":"S1","label":"2 inimest","max_kg":35,"persons":2,"min":1.5,"lift":false },
            { "id":"S2","label":"vaakumtõstuk/kraana","max_kg":500,"persons":1,"min":3.0,"lift":true },
            { "id":"S3","label":"kraana, raske leht","max_kg":null,"persons":1,"min":5.0,"lift":true } ],
          "part_classes": [
            { "id":"P0","label":"väike","max_kg":1,"persons":1,"s":3,"lift":false },
            { "id":"P1","label":"üks käsi","max_kg":5,"persons":1,"s":6,"lift":false },
            { "id":"P2","label":"kaks kätt","max_kg":25,"persons":1,"s":15,"lift":false,"size_max_mm":1500 },
            { "id":"P3","label":"kaks inimest","max_kg":35,"persons":2,"s":30,"lift":false },
            { "id":"P4","label":"tõsteabivahend","max_kg":null,"persons":1,"s":90,"lift":true } ],
          "conditions": [],
          "machine_side": { "sheet_cycle_s": 0.0, "between_parts_s": 0.0, "pallet_changer": null, "auto_loader": false,
                            "sheet_cycle_with_manual_load": false },
          "pricing":  { "operator_factor_pct": 100, "blocking_to_machine_rate": false, "count_persons": true },
          "estimate": { "sheet_count_mode": "ceil",
                        "utilization_by_thickness": [ {"max_mm":10,"pct":67}, {"max_mm":20,"pct":58}, {"max_mm":null,"pct":30} ],
                        "default_sheet": "3000x1500", "bbox_check": true },
          "final_check": { "mode": "on_change", "require": ["material","thickness"],
                           "also_show": ["machine","gas","cut_source","sheet_format","quantity","heavy_parts"],
                           "heavy_part_warn_class": "P3", "show_legacy_time": true, "filename_patterns": [] },
          "machines": {
            "disc":   { "machine_side": { "sheet_cycle_s": 28, "between_parts_s": 0.36, "pallet_changer": true },
                        "estimate": { "default_sheets": [ {"max_mm":null,"w":3000,"h":1500} ] } },
            "laser1": { "machine_side": { "sheet_cycle_s": 38, "between_parts_s": 0.44, "pallet_changer": true },
                        "estimate": { "default_sheets": [ {"max_mm":12,"w":4000,"h":1500}, {"max_mm":null,"w":6000,"h":2000} ] } },
            "gaas":   { "machine_side": { "sheet_cycle_s": 0,  "between_parts_s": 0.38, "pallet_changer": true },
                        "estimate": { "default_sheets": [ {"max_mm":null,"w":3000,"h":1500} ] } },
            "star12": { "machine_side": { "sheet_cycle_s": 0,  "between_parts_s": 0,    "pallet_changer": true },
                        "estimate": { "default_sheets": [ {"max_mm":3,"w":3000,"h":1500}, {"max_mm":12,"w":4000,"h":1500},
                                                          {"max_mm":null,"w":6000,"h":1500} ] } },
            "fiiber": { "machine_side": { "sheet_cycle_s": 52, "between_parts_s": 0,    "pallet_changer": true },
                        "estimate": { "default_sheets": [ {"max_mm":null,"w":2500,"h":1250} ] } }
          },
          "migrated_from": null
        }
        """;

    public static readonly MaterialConfig Al2 = new() { Key = "alumiinium__almg3_2", Name = "2,0 AW5754 H22", Group = "alumiinium", Mark = "AW5754 H22", ThicknessMm = 2, Density = 2.7 };
    public static readonly MaterialConfig St10 = new() { Key = "must_teras__s235_10", Name = "10 S235", Group = "must_teras", Mark = "S235", ThicknessMm = 10, Density = 7.85 };
    public static List<MaterialConfig> Materials => new() { Al2, St10 };

    public static MachineConfig Disc() => new() { Id = "disc", Name = "Disc", SetupTimeMin = 0.3, BedWidthMm = 3000, BedHeightMm = 1500 };

    public static JobPartInput P(string id, int q, double w, double h, double t, double rho, string key, string family, double cutMin = 0.1) => new()
    {
        Id = id, Name = id, Quantity = q, WidthMm = w, HeightMm = h, AreaMm2 = w * h, ThicknessMm = t, DensityGCm3 = rho,
        MaterialKey = key, MaterialFamily = family, CutTimeMinPerPiece = cutMin,
    };

    /// <summary>T1: 10 × 100×100×2 mm AlMg3, leht 3000×1500 antud eraldi.</summary>
    public static JobInput T1() => new() { Parts = { P("t1", 10, 100, 100, 2, 2.7, Al2.Key, "alumiinium") }, EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500 };
    /// <summary>T2: 10 × 1000×1000×10 mm must teras, leht 3000×1500.</summary>
    public static JobInput T2() => new() { Parts = { P("t2", 10, 1000, 1000, 10, 7.85, St10.Key, "must_teras") }, EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500 };

    public static double Act(JobTimeBreakdown b, string key) => b.HumanActivities.First(a => a.Key == key).Minutes;
    public static HumanActivityLine Line(JobTimeBreakdown b, string key) => b.HumanActivities.First(a => a.Key == key);
    public static bool Near(double a, double b, double tol = 1e-9) => Math.Abs(a - b) <= tol;

    static string Acts(JobTimeBreakdown b) => string.Join(" / ", b.HumanActivities.Select(a => $"{a.Key}={a.Minutes:0.####}"));

    /// <summary>Nestingu Part (kaal tüki kohta antud) ja NestSheet paigutusega.</summary>
    public static Part NestPart(string id, double w, double h, double t, string key, double kg, double cut = 0.2)
        => new() { Id = id, Name = id, WidthMm = w, HeightMm = h, ThicknessMm = t, MaterialKey = key, Quantity = 1, WeightKg = kg, CutTimeMin = cut,
                   Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } } };

    public static NestSheet Sheet(double w, double h, int repeat, params Part[] placed)
        => new() { Width = w, Height = h, RepeatCount = repeat, SheetName = $"{w}x{h}",
                   PlacedParts = placed.Select(p => new PlacedPart { Part = p, Width = p.WidthMm, Height = p.HeightMm }).ToList() };

    public static void Run(Action<bool, string> check)
    {
        // ── (a) Vaikeväärtused: kontroll, JSON edasi-tagasi, spetsifikatsiooni näidis 1:1 ─────────────────────────
        var defaults = HumanFactorConfig.Defaults();
        string defaultsJson = defaults.ToJson();
        var defaultIssues = HumanFactorRepository.ValidateJson(defaultsJson);
        check(defaultIssues.Count == 0, "(a) Defaults() läbib ValidateJson-i ilma vigade ja hoiatusteta: " + string.Join(" | ", defaultIssues));
        var reparsed = HumanFactorConfig.FromJson(defaultsJson);
        check(reparsed.ToJson() == defaultsJson, "(a) Defaults() → JSON → parse → sama sisu (JSON identne)");
        check(HumanFactorConfig.FromJson(SpecJson).ToJson() == defaultsJson, "(a) Defaults() = spetsifikatsiooni ptk 2.2 näidis 1:1 (snake_case, kõik plokid)");
        check(defaultsJson.Contains("\"pallet_changer\": null") && defaultsJson.Contains("\"auto_loader\": false") && defaultsJson.Contains("\"migrated_from\": null")
              && defaultsJson.Contains("\"max_kg\": null") && defaultsJson.Contains("\"show_legacy_time\": true") && defaultsJson.Contains("\"filename_patterns\": []")
              && defaultsJson.Contains("vaakumtõstuk/kraana") && !defaultsJson.Contains("\\u00"),
            "(a) JSON: pallet_changer null, auto_loader false, migrated_from null, viimase klassi max_kg null, final_check, eesti tähed tähtedena");
        check(defaults.Machines.Keys.OrderBy(k => k).SequenceEqual(new[] { "disc", "fiiber", "gaas", "laser1", "star12" })
              && defaults.Machines.Values.All(m => m.Mode == null && m.MachineSide!.PalletChanger == true && m.Estimate!.DefaultSheets!.Count > 0),
            "(a) masinaplokid disc/laser1/gaas/star12/fiiber: paletivahetaja jah, vaikelehed, režiim puudub (= weighted)");
        check(!defaults.IsConfirmed && defaults.UpdatedBy == "" && defaults.Clone().ToJson() == defaultsJson, "(a) vaikeajad kinnitamata (updated_by tühi); Clone() identne");

        var disc = defaults.EffectiveFor("disc");
        check(disc.MachineSide.SheetCycleS == 28 && disc.MachineSide.BetweenPartsS == 0.36 && disc.MachineSide.PalletChanger == true
              && disc.MachineSide.AutoLoader == false && disc.MachineSide.SheetCycleWithManualLoad == false
              && disc.Estimate.SheetCountMode == "ceil" && disc.Estimate.DefaultSheet == "3000x1500" && disc.Estimate.DefaultSheets!.Single().W == 3000
              && disc.Activities.SheetSearch.MinPerSheetType == 5.0 && disc.SheetClasses.Count == 4,
            "(a) EffectiveFor(disc): masina machine_side/estimate + globaalsed (auto_loader false, ceil, default_sheet, tegevused, klassid)");
        check(defaults.ToJson() == defaultsJson && defaults.MachineSide.SheetCycleS == 0 && defaults.Estimate.DefaultSheets == null,
            "(a) EffectiveFor ei muuda globaalset seadistust");
        var unknown = defaults.EffectiveFor("pole_olemas");
        check(unknown.MachineSide.SheetCycleS == 0 && unknown.MachineSide.PalletChanger == null && unknown.Machines.Count == 0 && !defaults.IsLegacy("pole_olemas"),
            "(a) plokita masin: globaalsed väärtused (lehe tsükkel 0, paletivahetaja teadmata), weighted");
        // Sügav ühendamine: masina plokis tegevuse üks väli (JSON-ina) kirjutab üle ainult selle välja.
        var merged = HumanFactorConfig.Defaults();
        merged.Machines["disc"].Overrides = new Dictionary<string, JsonElement>
        {
            ["activities"] = JsonSerializer.SerializeToElement(new { sheet_search = new { min_per_sheet_type = 7.5 } }),
            ["pricing"] = JsonSerializer.SerializeToElement(new { count_persons = false }),
        };
        merged.Machines["disc"].MachineSide!.AutoLoader = true;
        var mergedDisc = HumanFactorConfig.FromJson(merged.ToJson()).EffectiveFor("disc");
        check(mergedDisc.Activities.SheetSearch.MinPerSheetType == 7.5 && mergedDisc.Activities.SheetSearch.Enabled
              && mergedDisc.Activities.SheetPrepare.MinPerSheet == 0.5 && !mergedDisc.Pricing.CountPersons && mergedDisc.Pricing.OperatorFactorPct == 100
              && mergedDisc.MachineSide.AutoLoader == true && mergedDisc.MachineSide.SheetCycleS == 28
              && merged.EffectiveFor("laser1").Activities.SheetSearch.MinPerSheetType == 5.0,
            "(a) sügav ühendamine: masina plokk kirjutab üle ainult antud väljad (sheet_search 7,5, count_persons false, auto_loader), teised masinad muutmata");

        // ── (b) T1 ─────────────────────────────────────────────────────────────────────────────────
        var t1 = JobTime.Compute(T1(), Disc(), HumanFactorConfig.Defaults());
        check(t1.SheetsCount == 1 && t1.SheetsEstimated && t1.SheetFormatText == "3000×1500" && Near(t1.Estimates.Single().SheetsByArea, 0.0332, 5e-5)
              && t1.Estimates.Single().Utilization == 0.67,
            $"(b) T1: 1 leht (hinnang, η 67 %, N_pind {t1.Estimates.Single().SheetsByArea:0.0000})");
        var s1 = t1.Sheets.Single();
        check(Near(s1.SheetKg, 24.3) && s1.LoadClassId == "S1" && Near(s1.SkeletonKg, 23.76) && s1.SkeletonClassId == "S1" && t1.PartClassIds["t1"] == "P0",
            $"(b) T1: leht 24,3 kg külg 3000 > 2000 → S1, restvõre {s1.SkeletonKg:0.00} kg S1, detail 0,054 kg P0");
        check(Near(Act(t1, "sheet_search"), 5.0) && Near(Act(t1, "sheet_prepare"), 0.5) && Near(Act(t1, "sheet_load"), 1.5) && Act(t1, "sheet_unload") == 0
              && Near(Act(t1, "skeleton_remove"), 1.5) && Near(Act(t1, "table_clean"), 0.3) && Near(Act(t1, "part_handling"), 0.5) && Act(t1, "lift_setup") == 0
              && Act(t1, "microjoint_break") == 0 && Act(t1, "part_sort") == 0,
            "(b) T1 tegevused 5,0 / 0,5 / 1,5 / 0 / 1,5 / 0,3 / 0,5 / 0: " + Acts(t1));
        check(Near(t1.HumanMin, 9.3) && Near(t1.PersonMin, 12.3), $"(b) T1: τ 9,3 min, inimmin 12,3 ({t1.HumanMin:0.####} / {t1.PersonMin:0.####})");
        // between_parts_s disc 0,36 s (D10, w1-trumpf [L]; algväärtus 0,5): 10 tükki × 0,36 s = 0,06 min.
        check(Near(t1.LineMinutes("sheet_cycle"), 28 / 60.0) && Near(t1.LineMinutes("between_parts"), 10 * 0.36 / 60) && Near(t1.LineMinutes("sheet_cycle"), 0.4667, 5e-5)
              && Near(t1.LineMinutes("between_parts"), 0.06, 5e-5),
            $"(b) T1 disc masinapoolne: sheet_cycle {t1.LineMinutes("sheet_cycle"):0.0000} min, between_parts {t1.LineMinutes("between_parts"):0.0000} min");
        check(Near(t1.CutMin, 1.0) && Near(t1.LineMinutes("setup"), 0.3) && Near(t1.MachineMin, 1.0 + 28 / 60.0 + 3.6 / 60.0 + 0.3) && Near(t1.TotalMin, t1.MachineMin + t1.HumanMin)
              && t1.BlockingMin == 0 && t1.Mode == "weighted" && t1.ConfigLoaded && !t1.Confirmed,
            "(b) T1: masinaaeg = lõige + tsükkel + detailidevaheline + seadistus, koguaeg = masin + inim, paletivahetajaga ei blokeeri");
        check(Line(t1, "sheet_unload").Note.Contains("paletilt") && Line(t1, "part_sort").Note == "väljas" && Line(t1, "sheet_load").ClassId == "S1"
              && Line(t1, "sheet_load").PersonMinutes == 3.0 && Line(t1, "sheet_load").Label == "Lehe peale panemine",
            "(b) T1: mahavõtu vihje (pick_on_pallet), sorteerimine väljas, peale panemine S1 2 inimest → 3,0 inimmin");
        check(Near(t1.ThroughputMin, 9.6), $"(b) T1 läbilaskeaeg (paletivahetaja): max(masin 1,53; inim 4,3) + seadistus 0,3 + otsimine 5 = 9,6 ({t1.ThroughputMin:0.###})");

        // ── (c) T2 ─────────────────────────────────────────────────────────────────────────────────
        var t2 = JobTime.Compute(T2(), Disc(), HumanFactorConfig.Defaults());
        var e2 = t2.Estimates.Single();
        check(t2.SheetsCount == 4 && Near(e2.SheetsByArea, 3.32, 0.005) && Near(e2.SheetsByBbox, 10 / 3.0),
            $"(c) T2: N_pind {e2.SheetsByArea:0.00}, k = 3, N_bbox {e2.SheetsByBbox:0.00} → 4 lehte (bbox)");
        var s2 = t2.Sheets.Single();
        check(Near(s2.SheetKg, 353.25) && s2.LoadClassId == "S2" && Near(s2.SkeletonKg, 157.0) && s2.SkeletonClassId == "S2" && t2.PartClassIds["t2"] == "P4",
            $"(c) T2: leht 353,25 kg S2, restvõre {s2.SkeletonKg:0.0} kg S2, detail 78,5 kg P4");
        check(Near(Act(t2, "sheet_search"), 5.0) && Near(Act(t2, "sheet_prepare"), 2.0) && Near(Act(t2, "sheet_load"), 12.0) && Act(t2, "sheet_unload") == 0
              && Near(Act(t2, "skeleton_remove"), 12.0) && Near(Act(t2, "table_clean"), 4.0) && Near(Act(t2, "part_handling"), 15.0) && Near(Act(t2, "lift_setup"), 3.0),
            "(c) T2 tegevused 5,0 / 2,0 / 12,0 / 0 / 12,0 / 4,0 / 15,0 / 3,0: " + Acts(t2));
        check(Near(t2.HumanMin, 53.0) && Near(t2.PersonMin, 53.0), $"(c) T2: τ 53,0 min, inimmin 53,0 ({t2.HumanMin} / {t2.PersonMin})");
        check(Near(t2.LineMinutes("sheet_cycle"), 4 * 28 / 60.0) && Near(t2.LineMinutes("sheet_cycle"), 1.8667, 5e-5), "(c) T2 disc sheet_cycle 4 × 28 s = 1,8667 min");
        check(t2.HeavyPartsCount == 10 && Near(t2.HeavyExtraMin, 18.0) && Line(t2, "lift_setup").Note.Contains("P4"),
            "(c) T2: 10 rasket tükki (≥ P3), raske lisa 15 + 3 = 18 min, tõstuki märkus P4");

        // ── (d) T3 fractional ──────────────────────────────────────────────────────────────────────
        var fractional = HumanFactorConfig.Defaults();
        fractional.Estimate.SheetCountMode = "fractional";
        var t3 = JobTime.Compute(T1(), Disc(), fractional);
        double n3 = 10 * 100 * 100 / (3000 * 1500 * 0.67);
        check(Near(t3.SheetsCount, n3) && Near(t3.SheetsCount, 0.0332, 5e-5) && t3.SheetsEstimated, $"(d) T3: N_lehed {t3.SheetsCount:0.0000} (murdarv)");
        check(Near(t3.HumanMin, 0.79, 0.01) && Near(t3.HumanMin, 8.8 * n3 + 0.5, 1e-9) && Near(Act(t3, "sheet_search"), 5.0 * n3),
            $"(d) T3: (5 + 0,5 + 1,5 + 1,5 + 0,3) × {n3:0.0000} + 0,5 = {t3.HumanMin:0.0000} ≈ 0,79 min (lehetüübi tegevus × min(1, N))");

        // ── (e) T4: T2 lehega 6000×2000 → 1 leht S3 → 32,5 min ────────────────────────────────────
        var t4Input = new JobInput
        {
            Parts = { P("t4", 10, 1000, 1000, 10, 7.85, St10.Key, "must_teras") },
            Sheets = new List<JobSheetInput> { new() { WidthMm = 6000, HeightMm = 2000, ThicknessMm = 10, DensityGCm3 = 7.85, RepeatCount = 1, MaterialKey = St10.Key, Placed = { ("t4", 10) } } },
        };
        var t4 = JobTime.Compute(t4Input, Disc(), HumanFactorConfig.Defaults());
        var s4 = t4.Sheets.Single();
        check(t4.SheetsCount == 1 && !t4.SheetsEstimated && Near(s4.SheetKg, 942) && s4.LoadClassId == "S3" && Near(s4.SkeletonKg, 157) && s4.SkeletonClassId == "S2",
            "(e) T4: 1 leht 942 kg S3, restvõre 157 kg S2 (nestingu leht)");
        check(Near(t4.HumanMin, 32.5) && Near(Act(t4, "sheet_load"), 5.0) && Near(Act(t4, "skeleton_remove"), 3.0) && Near(Act(t4, "table_clean"), 1.0),
            $"(e) T4: 5 + 0,5 + 5,0 + 3,0 + 1,0 + 15 + 3 = 32,5 min ({t4.HumanMin})");
        // Sama NestSheet'idest (JobInput.FromNest): 10 PlacedPart'i ühel lehel.
        var p4 = NestPart("n4", 1000, 1000, 10, St10.Key, 78.5);
        var nest4 = new List<NestSheet> { Sheet(6000, 2000, 1, Enumerable.Range(0, 10).Select(_ => p4).ToArray()) };
        var t4Nest = JobTime.Compute(JobInput.FromNest(nest4, new[] { p4 }, Materials, null), Disc(), HumanFactorConfig.Defaults());
        check(Near(t4Nest.HumanMin, 32.5) && t4Nest.PerPartShare("n4").Quantity == 10 && t4Nest.SheetFormatText == "6000×2000",
            "(e) T4 JobInput.FromNest(NestSheet): kogus 10 (PlacedParts), 32,5 min");
        // Hinnang sama lehega annab 2 lehte (N_pind = 10 m² / (12 m² · 0,67) = 1,24): spetsifikatsiooni T4 eeldab 12 tk/leht mahtuvust (kõrvalekalle aruandes).
        var t4Estimate = JobTime.Compute(new JobInput { Parts = { P("t4", 10, 1000, 1000, 10, 7.85, St10.Key, "must_teras") }, EstimateSheetWidthMm = 6000, EstimateSheetHeightMm = 2000 },
            Disc(), HumanFactorConfig.Defaults());
        check(t4Estimate.SheetsCount == 2 && Near(t4Estimate.Estimates.Single().SheetsByArea, 1.2438, 1e-4) && t4Estimate.Estimates.Single().SheetsByBbox == 0 && Near(t4Estimate.HumanMin, 46.0),
            $"(e) T4 hinnanguna (nestimata): valem annab 2 lehte (N_pind 1,24; väike detail bbox-is ei loe) → 46,0 min (dokumenteeritud)");

        // ── (f) T5 piirid ─────────────────────────────────────────────────────────────────────────
        var sc = defaults.SheetClasses;
        var pc = defaults.PartClasses;
        check(HumanFactorModel.ClassFor(sc, 25.00, 1000)!.Id == "S0" && HumanFactorModel.ClassFor(sc, 25.01, 1000)!.Id == "S1"
              && HumanFactorModel.ClassFor(pc, 25.00, 100)!.Id == "P2" && HumanFactorModel.ClassFor(pc, 25.01, 100)!.Id == "P3",
            "(f) T5: 25,00 kg → S0 / P2; 25,01 kg → S1 / P3");
        check(HumanFactorModel.ClassFor(sc, 20, 2000)!.Id == "S0" && HumanFactorModel.ClassFor(sc, 20, 2001)!.Id == "S1"
              && HumanFactorModel.ClassFor(pc, 10, 1500)!.Id == "P2" && HumanFactorModel.ClassFor(pc, 10, 1501)!.Id == "P3",
            "(f) T5: lehe külg 2000 → S0, 2001 → S1; P2 külg 1500 → P2, 1501 → P3");
        check(HumanFactorModel.ClassFor(sc, 0, 0)!.Id == "S0" && HumanFactorModel.ClassFor(sc, 1e6, 0)!.Id == "S3" && HumanFactorModel.ClassFor(pc, 35, 100)!.Id == "P3"
              && HumanFactorModel.ClassFor(pc, 35.0000000001, 100)!.Id == "P3" && HumanFactorModel.ClassFor(pc, 35.001, 100)!.Id == "P4"
              && HumanFactorModel.ClassFor(new List<HumanFactorClass>(), 1, 1) == null,
            "(f) T5: 0 kg → S0, raske → viimane (null = ∞), piir 35 kg ± 1e-10 → P3, 35,001 → P4, tühi tabel → null");
        // Otsast lõpuni: 25,00 kg leht (2000×1000×5 mm, ρ 2,5) → S0; 25,01 kg (ρ 2,5002) → S1; detail WeightKgPerPiece 25,00 → P2, 25,01 → P3.
        JobTimeBreakdown Plate(double rho, double partKg)
        {
            var input = new JobInput
            {
                Parts = { new JobPartInput { Id = "x", Name = "x", Quantity = 1, WidthMm = 100, HeightMm = 100, ThicknessMm = 5, DensityGCm3 = rho, WeightKgPerPiece = partKg, MaterialKey = "m" } },
                Sheets = new List<JobSheetInput> { new() { WidthMm = 2000, HeightMm = 1000, ThicknessMm = 5, DensityGCm3 = rho, MaterialKey = "m", Placed = { ("x", 1) } } },
            };
            return JobTime.Compute(input, Disc(), HumanFactorConfig.Defaults());
        }
        var plate25 = Plate(2.5, 25.00);
        var plate2501 = Plate(2.5002, 25.01);
        check(plate25.Sheets[0].SheetKg == 25.0 && plate25.Sheets[0].LoadClassId == "S0" && plate25.PartClassIds["x"] == "P2"
              && plate2501.Sheets[0].LoadClassId == "S1" && plate2501.PartClassIds["x"] == "P3",
            "(f) T5 otsast lõpuni: leht 25,00 kg (külg 2000) → S0, 25,01 kg → S1; detail 25,00 → P2, 25,01 → P3");

        // ── (g) T6 legacy = HumanFactor.Job ───────────────────────────────────────────────────────
        var legacyMachine = Disc();
        legacyMachine.HandlingSheetLoadMin = 2; legacyMachine.HandlingSheetUnloadMin = 3; legacyMachine.HandlingTableCleanMin = 0;
        legacyMachine.HandlingPalletChangeMin = 1.25; legacyMachine.HandlingPerPartS = 45;
        var legacyCfg = HumanFactorConfig.Defaults();
        var migratedIds = HumanFactorRepository.Migrate(legacyCfg, new[] { legacyMachine });
        check(migratedIds.SequenceEqual(new[] { "disc" }) && legacyCfg.IsLegacy("disc") && legacyCfg.Machines["disc"].Legacy!.PalletChangeMin == 1.25
              && legacyCfg.Machines["disc"].Legacy!.PerPartS == 45 && legacyCfg.Machines["disc"].MachineSide!.SheetCycleS == 28,
            "(g) T6: migratsioon teeb disc-ile legacy-ploki samade väärtustega (machine_side jääb)");
        var la = NestPart("la", 200, 100, 2, Al2.Key, 0.1);
        var lb = NestPart("lb", 300, 100, 2, Al2.Key, 0.2);
        var t6Sheets = new List<NestSheet> { Sheet(3000, 1500, 1, la), Sheet(3000, 1500, 1, lb) };
        var t6 = JobTime.Compute(JobInput.FromNest(t6Sheets, new[] { la, lb }, Materials, null), legacyMachine, legacyCfg);
        double hf6 = HumanFactor.Job(legacyMachine, t6Sheets).TotalMinutes;
        check(t6.Mode == "legacy" && t6.HumanMin == 14.0 && t6.HumanMin == hf6 && Near(Act(t6, "legacy_sheet"), 12.5) && Near(Act(t6, "legacy_part"), 1.5),
            $"(g) T6: 2 lehte × 6,25 + 2 × 0,75 = 14,0 min = HumanFactor.Job bitt-täpselt ({t6.HumanMin} / {hf6})");
        var rng = new Random(2716);
        for (int k = 0; k < 5; k++)
        {
            var m = Disc();
            m.HandlingSheetLoadMin = 0.1 + rng.NextDouble() * 4;
            m.HandlingSheetUnloadMin = rng.Next(3) == 0 ? 0 : rng.NextDouble() * 5;
            m.HandlingTableCleanMin = rng.NextDouble() * 1.7;
            m.HandlingPalletChangeMin = rng.Next(2) == 0 ? 0 : rng.NextDouble() * 2;
            m.HandlingPerPartS = rng.NextDouble() * 90;
            var types = Enumerable.Range(0, 3).Select(i => NestPart($"r{k}{i}", 50 + rng.Next(500), 40 + rng.Next(400), 3, St10.Key, rng.NextDouble() * 20)).ToArray();
            var rs = Enumerable.Range(0, 1 + rng.Next(4))
                .Select(_ => Sheet(3000, 1500, 1 + rng.Next(3), Enumerable.Range(0, 1 + rng.Next(6)).Select(_ => types[rng.Next(types.Length)]).ToArray())).ToList();
            var cfgK = HumanFactorConfig.Defaults();
            HumanFactorRepository.Migrate(cfgK, new[] { m });
            var bk = JobTime.Compute(JobInput.FromNest(rs, types, Materials, null), m, cfgK);
            double expected = HumanFactor.Job(m, rs).TotalMinutes;
            var hfb = HumanFactor.Job(m, rs);
            check(bk.HumanMin == expected && Near(bk.SheetsCount, hfb.PhysicalSheets),
                $"(g) T6 juhuslik seadistus {k + 1} (seeme 2716): {hfb.PhysicalSheets} lehte, {hfb.Parts} tükki → {bk.HumanMin:R} == HumanFactor.Job {expected:R}");
        }

        // ── (h) T7 pallet_changer false ───────────────────────────────────────────────────────────
        var noPallet = HumanFactorConfig.Defaults();
        noPallet.Machines["disc"].MachineSide!.PalletChanger = false;
        var t7 = JobTime.Compute(T1(), Disc(), noPallet);
        check(t7.LineMinutes("sheet_cycle") == 0 && Near(t7.BlockingMin, 1.5 + 1.5 + 0.3 + 0.5) && Near(t7.HumanMin, 9.3),
            $"(h) T7: sheet_cycle 0; BlockingMin = peale + restvõre + puhastus + detailid = 3,8 ({t7.BlockingMin:0.###})");
        check(Line(t7, "sheet_load").BlocksMachine && Line(t7, "skeleton_remove").BlocksMachine && Line(t7, "table_clean").BlocksMachine && Line(t7, "part_handling").BlocksMachine
              && !Line(t7, "sheet_search").BlocksMachine && !Line(t7, "sheet_prepare").BlocksMachine && !Line(t7, "lift_setup").BlocksMachine && t7.ThroughputMin == t7.TotalMin,
            "(h) T7: blokeerivad peale/restvõre/puhastus/detailid, mitte otsimine/ettevalmistus/tõstuk; läbilaskeaeg = koguaeg");
        noPallet.Machines["disc"].MachineSide!.SheetCycleWithManualLoad = true;
        var t7b = JobTime.Compute(T1(), Disc(), noPallet);
        check(Near(t7b.LineMinutes("sheet_cycle"), 28 / 60.0), "(h) T7: sheet_cycle_with_manual_load true → sheet_cycle 28 s sees");
        var unknownPallet = HumanFactorConfig.Defaults();
        unknownPallet.Machines["disc"].MachineSide!.PalletChanger = null; // null masina plokis = pärib globaalse (null = teadmata)
        var t7c = JobTime.Compute(T1(), Disc(), HumanFactorConfig.FromJson(unknownPallet.ToJson()));
        check(t7c.LineMinutes("sheet_cycle") == 0 && Near(t7c.BlockingMin, 3.8) && t7c.MachineLines.First(l => l.Key == "sheet_cycle").Note.Contains("teadmata"),
            "(h) T7: pallet_changer null (teadmata) käitub nagu false (märkus „teadmata”)");

        // ── (i) T8 PerPartShare ───────────────────────────────────────────────────────────────────
        void CheckShares(JobTimeBreakdown b, string name)
        {
            double extras = b.LineMinutes("sheet_cycle") + b.LineMinutes("between_parts") + b.LineMinutes("setup");
            double sumExtra = b.PartShares.Sum(s => s.Quantity * s.MachineExtraMinPerPiece);
            double sumHuman = b.PartShares.Sum(s => s.Quantity * s.HumanMinPerPiece);
            double sumPerson = b.PartShares.Sum(s => s.Quantity * s.PersonMinPerPiece);
            double sumBlocking = b.PartShares.Sum(s => s.Quantity * s.BlockingMinPerPiece);
            double sumCut = b.PartShares.Sum(s => s.Quantity * s.CutMinPerPiece);
            check(Near(sumExtra + sumHuman, extras + b.HumanMin) && Near(sumExtra, extras) && Near(sumHuman, b.HumanMin) && Near(sumPerson, b.PersonMin)
                  && Near(sumBlocking, b.BlockingMin) && Near(sumCut, b.CutMin) && Near(b.PartShares.Sum(s => s.Quantity * s.TotalMinPerPiece), b.TotalMin),
                $"(i) T8 {name}: Σ q·(MachineExtra + Human) = masina lisad + inimfaktor (1e-9); ka inimmin, blokeeriv, lõige, koguaeg");
        }
        var t8Input = new JobInput { Parts = { P("a", 10, 100, 100, 2, 2.7, Al2.Key, "alumiinium"), P("b", 4, 400, 300, 2, 2.7, Al2.Key, "alumiinium", 0.5) } };
        var t8 = JobTime.Compute(t8Input, Disc(), HumanFactorConfig.Defaults());
        check(Near(t8.LineMinutes("setup"), 2 * 0.3) && t8.MachineLines.First(l => l.Key == "setup").Units == 2, "(i) T8: setup = 2 detailitüüpi × 0,3 min");
        CheckShares(t8, "hinnang");
        check(t8.PartClassIds["a"] == "P0" && t8.PartClassIds["b"] == "P0" && Near(t8.PerPartShare("a").HumanMinPerPiece, t8.PerPartShare("b").HumanMinPerPiece)
              && Near(t8.PerPartShare("b").MachineExtraMinPerPiece - t8.PerPartShare("a").MachineExtraMinPerPiece, 0.3 / 4 - 0.3 / 10),
            "(i) T8: sama klassi tükid kannavad sama lehe/töö osa; seadistus jaguneb detailitüübi koguse peale (0,3/4 vs 0,3/10)");
        check(t8.PerPartShare("puudub").Quantity == 0 && t8.PerPartShare("puudub").HumanMinPerPiece == 0, "(i) T8: tundmatu detail → nullid");
        var t8Blocking = HumanFactorConfig.Defaults();
        t8Blocking.Machines["disc"].MachineSide!.PalletChanger = false;
        CheckShares(JobTime.Compute(t8Input, Disc(), t8Blocking), "paletivahetajata (blokeeriv osa)");
        CheckShares(t2, "T2 (4 lehte, tõstuk)");
        CheckShares(t4Nest, "T4 nesting");
        CheckShares(t6, "T6 legacy");
        // Nesting kahe detailiga kahel eri lehel: lehe read jagatakse lehel olevate tükkide vahel.
        var na = NestPart("na", 500, 500, 10, St10.Key, 19.625);
        var nb = NestPart("nb", 100, 100, 10, St10.Key, 0.785);
        var mixed = new List<NestSheet> { Sheet(3000, 1500, 2, na, na, nb), Sheet(3000, 1500, 1, nb, nb) };
        var tMixed = JobTime.Compute(JobInput.FromNest(mixed, new[] { na, nb }, Materials, null), Disc(), HumanFactorConfig.Defaults());
        check(tMixed.SheetsCount == 3 && tMixed.PerPartShare("na").Quantity == 4 && tMixed.PerPartShare("nb").Quantity == 4 && tMixed.SheetFormatText == "3000×1500",
            "(i) T8 nesting: 3 füüsilist lehte, na 4 tk (2 × 2), nb 4 tk (2 × 1 + 2)");
        CheckShares(tMixed, "nesting kahe lehega");

        // ── (i2) T9 auto_loader ───────────────────────────────────────────────────────────────────
        var autoLoader = HumanFactorConfig.Defaults();
        autoLoader.Machines["disc"].MachineSide!.AutoLoader = true;
        var t9 = JobTime.Compute(T1(), Disc(), autoLoader);
        check(Act(t9, "sheet_load") == 0 && Line(t9, "sheet_load").Note == "laadimine automaatne, aeg masinaajas" && Near(t9.HumanMin, 7.8)
              && Near(t9.LineMinutes("sheet_cycle"), 28 / 60.0),
            $"(i2) T9: auto_loader → sheet_load 0 (märkusega), τ 9,3 − 1,5 = 7,8 min ({t9.HumanMin}), sheet_cycle 0,4667 alles");

        // ── (i3) T10 legacy + lehe tsükkel ────────────────────────────────────────────────────────
        check(t6.LineMinutes("sheet_cycle") == 0 && t6.MachineLines.First(l => l.Key == "sheet_cycle").Note.Contains("legacy") && t6.HumanMin == 14.0
              && legacyCfg.EffectiveFor("disc").MachineSide.SheetCycleS == 28 && legacyCfg.EffectiveFor("disc").MachineSide.PalletChanger == true,
            "(i3) T10: legacy pallet_change_min 1,25 > 0, sheet_cycle_s 28, paletivahetaja → sheet_cycle 0 (topelt ei arvestata), inimfaktor 14,0");
        var noPalletMin = Disc();
        noPalletMin.HandlingSheetLoadMin = 2; noPalletMin.HandlingSheetUnloadMin = 3; noPalletMin.HandlingPerPartS = 45;
        var legacyNoPallet = HumanFactorConfig.Defaults();
        HumanFactorRepository.Migrate(legacyNoPallet, new[] { noPalletMin });
        var t10 = JobTime.Compute(JobInput.FromNest(t6Sheets, new[] { la, lb }, Materials, null), noPalletMin, legacyNoPallet);
        check(Near(t10.LineMinutes("sheet_cycle"), 2 * 28 / 60.0) && t10.HumanMin == 11.5 && t10.HumanMin == HumanFactor.Job(noPalletMin, t6Sheets).TotalMinutes,
            $"(i3) T10: pallet_change_min = 0 → sheet_cycle = 2 × 28/60 ({t10.LineMinutes("sheet_cycle"):0.####}), inimfaktor 2 × 5 + 1,5 = 11,5");

        // ── (i4) Gaas ─────────────────────────────────────────────────────────────────────────────
        var gaas = HumanFactorConfig.Defaults().EffectiveFor("gaas");
        check(gaas.MachineSide.SheetCycleS == 0 && gaas.MachineSide.BetweenPartsS == 0.38 && gaas.MachineSide.PalletChanger == true,
            "(i4) Gaas: Defaults().EffectiveFor(\"gaas\").MachineSide.SheetCycleS == 0 (D4 andmete järgi), between 0,38 (D10 [L]), paletivahetaja");
        var effs = new[] { "disc", "laser1", "gaas", "star12", "fiiber" }.Select(id => HumanFactorConfig.Defaults().EffectiveFor(id).MachineSide).ToArray();
        check(effs.Select(m => m.SheetCycleS).SequenceEqual(new double?[] { 28, 38, 0, 0, 52 }) && effs.Select(m => m.BetweenPartsS).SequenceEqual(new double?[] { 0.36, 0.44, 0.38, 0, 0 })
              && effs.All(m => m.AutoLoader == false),
            "(i4) lehe tsükkel 28/38/0/0/52 s, detailidevaheline 0,36/0,44/0,38/0/0 s (D10, w1-trumpf [L]), auto_loader false kõigil (ptk 1.5)");

        // ── (m) cfg == null → 2.7.15 ──────────────────────────────────────────────────────────────
        var facade = JobTime.Compute(JobInput.FromNest(t6Sheets, new[] { la, lb }, Materials, null), legacyMachine, null);
        check(facade.Mode == "legacy_facade" && !facade.ConfigLoaded && facade.HumanMin == HumanFactor.Job(legacyMachine, t6Sheets).TotalMinutes && facade.HumanMin == 14.0
              && facade.LineMinutes("sheet_cycle") == 0 && facade.LineMinutes("between_parts") == 0 && facade.BlockingMin == 0,
            "(m) cfg == null: JobTime = HumanFactor.Job (2.7.15, handling_*), masinapoolset lehe tsüklit ega detailidevahelist aega pole");
        for (int k = 0; k < 3; k++)
        {
            var m = Disc();
            m.HandlingSheetLoadMin = rng.NextDouble() * 3; m.HandlingSheetUnloadMin = rng.NextDouble(); m.HandlingTableCleanMin = rng.NextDouble();
            m.HandlingPalletChangeMin = rng.NextDouble(); m.HandlingPerPartS = rng.NextDouble() * 60;
            var types = Enumerable.Range(0, 2).Select(i => NestPart($"f{k}{i}", 100, 100, 2, Al2.Key, 0.05)).ToArray();
            var rs = Enumerable.Range(0, 2 + k).Select(i => Sheet(3000, 1500, 1 + i, types.Take(1 + i % 2).ToArray())).ToList();
            var b = JobTime.Compute(JobInput.FromNest(rs, types, Materials, null), m, null);
            check(b.HumanMin == HumanFactor.Job(m, rs).TotalMinutes, $"(m) cfg == null juhuslik {k + 1}: {b.HumanMin:R} == HumanFactor.Job");
        }
        var facadeNoNest = JobTime.Compute(new JobInput { Parts = { P("a", 7, 100, 100, 2, 2.7, Al2.Key, "alumiinium") } }, legacyMachine, null);
        check(facadeNoNest.HumanMin == HumanFactor.PartMinutes(legacyMachine, 7) && facadeNoNest.SheetsCount == 0 && !facadeNoNest.SheetsEstimated
              && facadeNoNest.Warnings.Any(w => w.Contains("Nesting puudub")),
            "(m) cfg == null ilma nestinguta: ainult s/tk (nagu 2.7.15 hind ja Monitori eksport) + hoiatus lehtede kohta");
        var plainFacade = JobTime.Compute(T1(), Disc(), null);
        check(plainFacade.HumanMin == 0 && plainFacade.Warnings.Count == 0 && Near(plainFacade.TotalMin, 1.0 + 0.3),
            "(m) cfg == null, handling 0: inimfaktor 0 ja hoiatust pole (2.7.15); koguaeg = lõige + seadistus");

        // ── Migratsioon tegemata (masin lisati/imporditi pärast laadimist): handling_* kehtib legacy-na, andmed ei kao ────
        var pendingCfg = HumanFactorConfig.Defaults(); // disc-il plokk ilma mode'ita, migrated_from puudub
        var pending = JobTime.Compute(JobInput.FromNest(t6Sheets, new[] { la, lb }, Materials, null), legacyMachine, pendingCfg);
        check(pendingCfg.IsMigrationPending(legacyMachine) && pendingCfg.IsLegacyFor(legacyMachine) && !pendingCfg.IsLegacy("disc")
              && pending.Mode == "legacy" && pending.HumanMin == HumanFactor.Job(legacyMachine, t6Sheets).TotalMinutes && pending.LineMinutes("sheet_cycle") == 0
              && pending.Warnings.Any(w => w.Contains("migreeritakse järgmisel")),
            "migratsioon tegemata: handling_* > 0, plokk ilma mode'ita → legacy (= HumanFactor.Job), sheet_cycle 0, hoiatus");
        var switchedCfg = HumanFactorConfig.Defaults();
        switchedCfg.MigratedFrom = new HumanFactorMigration { Date = "2026-09-29", Machines = new() { "disc" } };
        var explicitWeighted = HumanFactorConfig.Defaults();
        explicitWeighted.Machines["disc"].Mode = "weighted";
        check(!switchedCfg.IsLegacyFor(legacyMachine) && !explicitWeighted.IsLegacyFor(legacyMachine) && !pendingCfg.IsLegacyFor(Disc())
              && JobTime.Compute(T1(), legacyMachine, explicitWeighted).Mode == "weighted" && pendingCfg.LegacyFor(Disc()) == null
              && pendingCfg.LegacyFor(legacyMachine)!.PalletChangeMin == 1.25,
            "migratsioon tegemata: migrated_from-is või mode weighted → kaalupõhine; handling 0 → kaalupõhine");

        // ── Lisajuhud ─────────────────────────────────────────────────────────────────────────────
        // Tingimus: must teras part_handling × 2 + 5 s; alumiiniumile ei kehti.
        var withCondition = HumanFactorConfig.Defaults();
        withCondition.Conditions.Add(new HumanFactorCondition { When = new HumanFactorConditionWhen { MaterialFamily = "must_teras", MinThicknessMm = 5 }, Activity = "part_handling", Factor = 2, AddS = 5 });
        var condSteel = JobTime.Compute(T2(), Disc(), withCondition);
        var condAl = JobTime.Compute(T1(), Disc(), withCondition);
        check(Near(Act(condSteel, "part_handling"), 10 * (90 * 2 + 5) / 60.0) && Near(Act(condAl, "part_handling"), 0.5),
            "tingimused: must teras ≥ 5 mm → detailid (90 s × 2 + 5 s) × 10; alumiinium muutmata");
        // Mikrosillad, sorteerimine, süvapuhastus, terve lehe mahavõtt, count_persons false.
        var extra = HumanFactorConfig.Defaults();
        extra.Activities.PartSort.Enabled = true; extra.Activities.PartSort.SPerPartTypePerSheet = 30;
        extra.Activities.TableClean.DeepCleanEverySheets = 2; extra.Activities.TableClean.DeepCleanMin = 10;
        extra.Activities.SheetUnload.UnloadMode = "whole_sheet";
        extra.Pricing.CountPersons = false;
        var microInput = new JobInput { Parts = { P("a", 10, 100, 100, 10, 7.85, St10.Key, "must_teras"), P("b", 10, 1000, 1000, 10, 7.85, St10.Key, "must_teras") }, EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500 };
        microInput.Parts[0].MicrotabsEnabled = true; microInput.Parts[0].MicrotabCount = 4;
        microInput.Parts[1].MicrotabCount = 9; // mikrosillad välja lülitatud → ei loe
        var ex = JobTime.Compute(microInput, Disc(), extra);
        double exSheets = ex.SheetsCount;
        check(Near(Act(ex, "microjoint_break"), 10 * 4 * 1.0 / 60) && Line(ex, "microjoint_break").Units == 40, "lisa: mikrosillad 10 × 4 × 1 s (ainult MicrotabsEnabled)");
        check(Near(Act(ex, "part_sort"), exSheets * (Math.Min(1, 10 / exSheets) + Math.Min(1, 10 / exSheets)) * 30 / 60.0),
            $"lisa: sorteerimine = lehed × detailitüübid lehel × 30 s ({exSheets} lehte)");
        check(Near(Act(ex, "table_clean"), exSheets * 1.0 + Math.Floor(exSheets / 2) * 10) && Near(Act(ex, "sheet_unload"), Act(ex, "sheet_load")) && Act(ex, "sheet_unload") > 0,
            "lisa: süvapuhastus iga 2 lehe järel 10 min; whole_sheet → mahavõtt nagu peale panemine");
        check(Near(ex.PersonMin, ex.HumanMin), "lisa: count_persons false → inimminutid = τ");
        CheckShares(ex, "lisa (mikrosillad, sorteerimine, süvapuhastus)");
        // Hinnangu leht masina vaikelehtedest paksuse järgi ja laua kontroll (H23).
        var laser = new MachineConfig { Id = "laser1", Name = "Laser 1", BedWidthMm = 3000, BedHeightMm = 1500 };
        var thin = JobTime.Compute(new JobInput { Parts = { P("a", 5, 100, 100, 5, 7.85, "must_teras__5", "must_teras") } }, laser, HumanFactorConfig.Defaults());
        var thick = JobTime.Compute(new JobInput { Parts = { P("a", 5, 100, 100, 15, 7.85, "must_teras__15", "must_teras") } }, laser, HumanFactorConfig.Defaults());
        var star = JobTime.Compute(new JobInput { Parts = { P("a", 5, 100, 100, 2, 2.7, Al2.Key, "alumiinium") } }, new MachineConfig { Id = "star12", BedWidthMm = 3000, BedHeightMm = 1500 }, HumanFactorConfig.Defaults());
        var plain = JobTime.Compute(new JobInput { Parts = { P("a", 5, 100, 100, 2, 2.7, Al2.Key, "alumiinium") } }, new MachineConfig { Id = "uus", BedWidthMm = 2000, BedHeightMm = 1000 }, HumanFactorConfig.Defaults());
        check(thin.SheetFormatText == "4000×1500" && thick.SheetFormatText == "6000×2000" && thin.DefaultSheetExceedsBed && thick.DefaultSheetExceedsBed
              && star.SheetFormatText == "3000×1500" && !star.DefaultSheetExceedsBed && plain.SheetFormatText == "3000×1500" && plain.DefaultSheetExceedsBed,
            "hinnang: laser1 5 mm → 4000×1500, 15 mm → 6000×2000 (suurem kui laud 3000×1500 → H23); star12 2 mm → 3000×1500; plokita masin → default_sheet");
        var tooBig = JobTime.Compute(new JobInput { Parts = { P("pikk", 2, 3100, 50, 2, 2.7, Al2.Key, "alumiinium") }, EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500 }, Disc(), HumanFactorConfig.Defaults());
        check(tooBig.Warnings.Any(w => w.Contains("ei mahu lehele") && w.Contains("pikk")) && tooBig.SheetsCount == 2
              && tooBig.PartsNotFittingSheet.SequenceEqual(new[] { "pikk" }) && t1.PartsNotFittingSheet.Count == 0,
            "hinnang: detail 3100×50 ei mahu lehele 3000×1500 → hoiatus, ettevaatlikult üks tükk lehe kohta");
        var noDensity = JobTime.Compute(new JobInput { Parts = { new JobPartInput { Id = "z", Quantity = 1, WidthMm = 100, HeightMm = 100, ThicknessMm = 2, MaterialKey = "tundmatu" } } }, Disc(), HumanFactorConfig.Defaults());
        check(noDensity.Warnings.Any(w => w.Contains("tihedus teadmata") && w.Contains("tundmatu")), "tundmatu tihedus → hoiatus, kaal 7,85 g/cm³ järgi");
        // Kasutaja tekstid: murdosaga mõõdud komaga (nagu mujal rakenduses), lokaadist sõltumata.
        var fractionalDims = JobTime.Compute(new JobInput { Parts = { P("murd", 1, 3100.5, 50, 2, 2.7, Al2.Key, "alumiinium"), P("väike", 1, 100, 100, 2, 2.7, Al2.Key, "alumiinium") },
            EstimateSheetWidthMm = 2999.5, EstimateSheetHeightMm = 1250.25 }, Disc(), HumanFactorConfig.Defaults());
        check(fractionalDims.Warnings.Any(w => w.Contains("„murd” (3100,5×50 mm) ei mahu lehele 2999,5×1250,2 mm") || w.Contains("„murd” (3100,5×50 mm) ei mahu lehele 2999,5×1250,3 mm"))
              && fractionalDims.SheetFormatText == "2999,5×1250,25" && !fractionalDims.Warnings.Any(w => w.Contains("3100.5") || w.Contains("2999.5")),
            "tekstid: detail „ei mahu lehele” ja SheetFormatText komaga (3100,5×50 mm, 2999,5×1250,25): "
            + fractionalDims.SheetFormatText + " | " + string.Join(" | ", fractionalDims.Warnings));
        // η: utilization_by_thickness puudub / tühi / ükski rida ei sobi → spetsifikatsiooni vaiketabel 67 / 58 / 30 % (mitte 65 %).
        var noUtil = HumanFactorConfig.Defaults();
        noUtil.Estimate.UtilizationByThickness = null;
        var t1NoUtil = JobTime.Compute(T1(), Disc(), noUtil);
        var onlyThin = new HumanFactorEstimate { UtilizationByThickness = new() { new() { MaxMm = 1, Pct = 90 } } };
        check(Near(t1NoUtil.Estimates.Single().Utilization, 0.67) && Near(t1NoUtil.HumanMin, 9.3)
              && Near(JobTime.Utilization(new HumanFactorEstimate(), 2), 0.67) && Near(JobTime.Utilization(new HumanFactorEstimate { UtilizationByThickness = new() }, 15), 0.58)
              && Near(JobTime.Utilization(new HumanFactorEstimate(), 25), 0.30) && Near(JobTime.Utilization(onlyThin, 0.8), 0.90) && Near(JobTime.Utilization(onlyThin, 12), 0.58),
            "η: utilization_by_thickness puudub/tühi/ei sobi → vaiketabel 67 / 58 / 30 % (T1 η 0,67, τ 9,3)");
        // Nestis puuduvad detailid: PartsNotNested ja hoiatus JobTime.NotNestedWarning.
        var pn = NestPart("pn", 100, 100, 2, Al2.Key, 0.054);
        var notNestedInput = JobInput.FromNest(new List<NestSheet> { Sheet(3000, 1500, 1, pn, pn) }, new[] { pn }, Materials, null);
        notNestedInput.Parts.Add(P("puudub", 4, 200, 200, 2, 2.7, Al2.Key, "alumiinium"));
        var notNestedResult = JobTime.Compute(notNestedInput, Disc(), HumanFactorConfig.Defaults());
        check(notNestedResult.PartsNotNested.SequenceEqual(new[] { "puudub" }) && notNestedResult.Warnings.Contains(JobTime.NotNestedWarning(1))
              && t1.PartsNotNested.Count == 0 && notNestedResult.PerPartShare("puudub").HumanMinPerPiece > 0,
            "nesting: nestis puuduv detail → PartsNotNested [puudub] + hoiatus; hinnangus tühi");
        // Mitu materjaligruppi: lehetüüp grupi kohta, lehe osa jaguneb grupi tükkide vahel.
        var twoGroups = JobTime.Compute(new JobInput { Parts = { P("al", 10, 100, 100, 2, 2.7, Al2.Key, "alumiinium"), P("st", 10, 1000, 1000, 10, 7.85, St10.Key, "must_teras") },
            EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500 }, Disc(), HumanFactorConfig.Defaults());
        check(Near(Act(twoGroups, "sheet_search"), 10.0) && twoGroups.SheetsCount == 5 && twoGroups.Estimates.Count == 2 && Near(twoGroups.HumanMin, 9.3 + 53.0),
            "kaks materjaligruppi: 2 lehetüüpi (otsimine 10 min), 1 + 4 lehte, inimfaktor = T1 + T2");
        CheckShares(twoGroups, "kaks gruppi");
        // Sama Id kahel real liidab kogused.
        var dup = JobTime.Compute(new JobInput { Parts = { P("d", 3, 100, 100, 2, 2.7, Al2.Key, "alumiinium"), P("d", 7, 100, 100, 2, 2.7, Al2.Key, "alumiinium") }, EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500 },
            Disc(), HumanFactorConfig.Defaults());
        check(dup.PerPartShare("d").Quantity == 10 && Near(dup.HumanMin, 9.3), "sama Id kahel real: kogused liidetakse (10 tk = T1)");
        check(HumanFactorModel.ActivityLabel("sheet_load", english: true) == "Sheet loading" && JobTime.MachineLineLabel("sheet_cycle") == "Lehe tsükkel (paletivahetus, laadimine)",
            "sildid: eesti keeles, inglise variant english-lipuga");
    }
}
