using System.Collections;
using System.Reflection;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Tüübitud lõikeaja profiil (Core <see cref="CutTimeProfile"/>, spetsifikatsioon ptk 1.6 ja 7.4 p 6; integraatori laine 2 eeltöö):
/// <list type="bullet">
/// <item><c>LegacyOrder</c> = <see cref="SourceOrderTests.Profile2715"/>; <c>IsLegacy</c> võtmeta, pärast <c>ApplyLegacy</c> ja tarnitud masinatel;</item>
/// <item><c>Apply2716</c> taastab tarnitud väärtused (tarnitud machines.json/settings.json testi väljundi ConfigData-st), tarnimata masina
///   reegel (tootja järgi) ja kasutaja boost-häälestus jääb;</item>
/// <item><c>CloneAsLegacy</c> on sügav koopia (originaalid muutumata, ühtegi viidet ei jagata);</item>
/// <item>profiil 2.7.15 tarnitud 2.7.16 masinatel ja järjekorraga + tarnitud 2.7.16 kalibreerimistabel (FIBER1 kihtidega) =
///   c5c875e kuldvektorid (<c>golden_2715.json</c>, 4725 vektorit) bitt-täpselt; ilma profiilita erinevad.</item>
/// </list>
/// </summary>
internal static class CutTimeProfileTests
{
    public static async Task Run(Action<bool, string> check, SettingsRepository repo, IReadOnlyList<TechnologyRule> rules,
        IReadOnlyDictionary<string, MachineConfig> machines)
    {
        string configDir = Path.Combine(AppContext.BaseDirectory, "ConfigData");
        var shippedSettings = await repo.LoadSettingsAsync();
        string[] ids = { "star12", "fiiber", "disc", "laser1", "gaas" };
        string J(object o) => JsonSerializer.Serialize(o);
        string Order(AppSettings s, string id) => string.Join(",", CutTimeSources.MachineList(s, id) ?? new List<string> { "(puudub)" });

        // ── LegacyOrder ja konstandid ────────────────────────────────────────
        var p2715 = SourceOrderTests.Profile2715();
        check(CutTimeProfile.V2716 == "2.7.16" && CutTimeProfile.V2715 == "2.7.15"
              && ids.All(id => CutTimeProfile.LegacyOrder(id).SequenceEqual(p2715.CutTimeSourceByMachine[id]))
              && CutTimeProfile.LegacyOrder(" FIIBER ").SequenceEqual(new[] { "ltt", "rules" })
              && CutTimeProfile.LegacyOrder("uus").SequenceEqual(CutTimeSources.LegacyAutoOrder),
            "CutTimeProfile.LegacyOrder = SourceOrderTests.Profile2715() kõigil masinatel (fiiber [ltt, rules], teised [ltt, calibration, rules]; tõstutundetu)");

        // ── IsLegacy võtmeta ja normaliseerimine (sama reegel mis JSON-taseme CutTimeProfiles.IsLegacy) ─────────────
        var empty = new AppSettings();
        check(new[] { "disc", "laser1", "gaas", "star12", "uus" }.All(id => CutTimeProfile.IsLegacy(new MachineConfig { Id = id }, empty))
              && !CutTimeProfile.IsLegacy(new MachineConfig { Id = "fiiber" }, empty) && CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc" }, null),
            "IsLegacy võtmeta: disc/laser1/gaas/star12 = 2.7.15 (auto-järjekord), fiiber ei ole (tema 2.7.15 profiil on [ltt, rules])");
        check(!CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc", LttModel = LttModels.Boost }, empty)
              && !CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc", LttModel = LttModels.Boost, LttClassMode = LttClassModes.RulesArea }, empty)
              && !CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc", LttClassMode = LttClassModes.Size }, empty)
              && !CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc", LttTableSource = LttTableSources.Lst }, empty)
              && CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc", LttModel = "tundmatu", LttTableSource = "xyz" }, empty),
            "IsLegacy: boost / size / lst ei ole 2.7.15; tundmatu mudel ja tabel = koodi vaikeväärtus (calculate, rpt)");
        var norm = new AppSettings { CutTimeSourceByMachine = new() { ["DISC"] = new() { " LTT", "foo", "calibration", "ltt" }, ["gaas"] = new() { "calibration", "ltt" } } };
        check(CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc" }, norm) && !CutTimeProfile.IsLegacy(new MachineConfig { Id = "gaas" }, norm)
              && CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc" }, new AppSettings { CutTimeSource = "calibration" })
              && !CutTimeProfile.IsLegacy(new MachineConfig { Id = "fiiber" }, new AppSettings { CutTimeSource = "ltt" }),
            "IsLegacy: järjekord normaliseeritud (tõstutundetu id ja sõne, tundmatu ja kordus välja); üldine cut_time_source ei kuulu profiili");

        // ── Tarnitud masinad: ükski ei ole 2.7.15; ApplyLegacy (CloneAsLegacy) ────────────────────────────
        check(ids.All(id => !CutTimeProfile.IsLegacy(machines[id], shippedSettings) && CutTimeProfile.ProfileOf(machines[id], shippedSettings) == CutTimeProfile.V2716),
            "tarnitud 2.7.16 masinad ja seaded: ükski masin ei ole profiilil 2.7.15 (ProfileOf = 2.7.16)");
        string shippedMachinesJson = SettingsRepository.SerializeMachines(machines.Values);
        string shippedSettingsJson = SettingsRepository.SerializeSettings(shippedSettings);
        var legacy = ids.ToDictionary(id => id, id => CutTimeProfile.CloneAsLegacy(machines[id], shippedSettings));
        check(ids.All(id =>
            {
                var (lm, ls) = legacy[id];
                return CutTimeProfile.IsLegacy(lm, ls) && CutTimeProfile.ProfileOf(lm, ls) == CutTimeProfile.V2715
                       && lm.LttModel == LttModels.Calculate && lm.LttClassMode == LttClassModes.RulesArea && lm.LttTableSource == LttTableSources.Rpt
                       && CutTimeSources.Order(ls, lm).SequenceEqual(CutTimeProfile.LegacyOrder(id))
                       && J(lm.LttBoost.ToJson()) == J(machines[id].LttBoost.ToJson())
                       && J(LttVariantRule.ListToJson(lm.LttVariantRules)) == J(LttVariantRule.ListToJson(machines[id].LttVariantRules))
                       && lm.Raw["ltt_model"] is JsonElement { ValueKind: JsonValueKind.String } raw && raw.GetString() == LttModels.Calculate
                       && ids.Where(o => o != id).All(o => Order(ls, o) == Order(shippedSettings, o));
            }),
            "CloneAsLegacy(tarnitud): calculate, rules_area, rpt, 2.7.15 järjekord; ltt_boost ja ltt_variant_rules alles; Raw kooskõlas; teiste masinate järjekord muutmata");
        check(SettingsRepository.SerializeMachines(machines.Values) == shippedMachinesJson && SettingsRepository.SerializeSettings(shippedSettings) == shippedSettingsJson,
            "CloneAsLegacy ei muuda originaale (masinad ja seaded serialiseeritult baitidena samad)");

        // Sügav koopia: ühtegi viitetüüpi omadust (ka loendid, sõnastikud, boost, reeglid ja nende sisu) ei jagata.
        var (dm, ds) = CutTimeProfile.CloneAsLegacy(machines["laser1"], shippedSettings);
        var shared = SharedReferences(machines["laser1"], dm).Concat(SharedReferences(shippedSettings, ds)).ToList();
        check(shared.Count == 0 && ds.CutTimeSourceByMachine.Comparer == shippedSettings.CutTimeSourceByMachine.Comparer
              && machines["laser1"].LttBoost.PierceFallback.Count > 0 && machines["laser1"].LttVariantRules.Count > 0,
            "CloneAsLegacy on sügav koopia: jagatud viiteid pole (" + (shared.Count == 0 ? "0" : string.Join(", ", shared)) + "), sõnastiku võrdleja sama");
        dm.LttBoost.CornerAccel = 99; dm.LttBoost.PierceFallback[0].S = 99; dm.LttVariantRules[0].Score = -99; dm.Raw["x"] = JsonSerializer.SerializeToElement(1);
        ds.CutTimeSourceByMachine["disc"].Add("bysoft_par"); ds.BySoftParFolders["x"] = "y"; ds.Raw["x"] = JsonSerializer.SerializeToElement(1);
        check(SettingsRepository.SerializeMachines(machines.Values) == shippedMachinesJson && SettingsRepository.SerializeSettings(shippedSettings) == shippedSettingsJson,
            "koopia muutmine (boost, torke varuväärtus, reegel, Raw, järjekord, PAR-kaust) ei muuda originaale");

        // ── Apply2716 taastab tarnitud väärtused ───────────────────────────────────────────────────
        check(ids.All(id =>
            {
                var (lm, ls) = CutTimeProfile.CloneAsLegacy(machines[id], shippedSettings);
                CutTimeProfile.Apply2716(lm, ls, machines[id], CutTimeSources.MachineList(shippedSettings, id));
                return !CutTimeProfile.IsLegacy(lm, ls)
                       && SettingsRepository.SerializeMachines(new[] { lm }) == SettingsRepository.SerializeMachines(new[] { machines[id] })
                       && SettingsRepository.SerializeSettings(ls) == shippedSettingsJson;
            }),
            "ApplyLegacy → Apply2716(tarnitud masin, tarnitud järjekord): masin ja seaded serialiseeritult täpselt nagu tarnitud (kõik 5 masinat)");
        var golden = LoadGoldenMachines();
        var fromOld = golden["disc"];
        var (up, us) = CutTimeProfile.CloneAsLegacy(fromOld, new AppSettings());
        CutTimeProfile.Apply2716(up, us, machines["disc"], CutTimeSources.MachineList(shippedSettings, "disc"));
        check(up.LttModel == LttModels.Boost && up.LttClassMode == LttClassModes.Size && up.LttTableSource == LttTableSources.Rpt
              && J(up.LttBoost.ToJson()) == J(machines["disc"].LttBoost.ToJson()) && up.LttVariantRules.Count == machines["disc"].LttVariantRules.Count
              && Order(us, "disc") == "ltt,calibration,rules" && up.Raw.ContainsKey("ltt_boost") && fromOld.LttModel == LttModels.Calculate,
            $"Apply2716 2.7.15 masinal (ltt_boost/ltt_variant_rules võtmeta): boost, size, rpt, tarnitud boost ({up.LttBoost.CornerAccel} / {up.LttBoost.ContourS}) ja {up.LttVariantRules.Count} reeglit kopeeritud");
        var tuned = CutTimeProfile.CloneAsLegacy(machines["disc"], shippedSettings);
        tuned.Machine.LttBoost.CornerAccel = 20;
        var tunedInMemory = CutTimeProfile.CloneAsLegacy(fromOld, new AppSettings());
        tunedInMemory.Machine.LttBoost.CornerAccel = 20;
        foreach (var t in new[] { tuned, tunedInMemory })
            CutTimeProfile.Apply2716(t.Machine, t.Settings, machines["disc"], CutTimeSources.MachineList(shippedSettings, "disc"));
        check(tuned.Machine.LttBoost.CornerAccel == 20 && tunedInMemory.Machine.LttBoost.CornerAccel == 20 && tuned.Machine.LttModel == LttModels.Boost,
            "Apply2716: kasutaja ltt_boost.corner_accel 20 jääb alles (failis olev võti ja ainult mälus muudetud väärtus)");
        var noOrder = new AppSettings { CutTimeSourceByMachine = new() { ["DISC"] = new() { "rules" }, ["gaas"] = new() { "ltt", "rules" } } };
        var dm2 = CutTimeProfile.CloneAsLegacy(machines["disc"], noOrder).Machine;
        CutTimeProfile.Apply2716(dm2, noOrder, machines["disc"], null);
        check(CutTimeSources.MachineList(noOrder, "disc") == null && Order(noOrder, "gaas") == "ltt,rules",
            "Apply2716 ilma tarnitud järjekorrata: masina võti eemaldatakse (ka teise suurtähega „DISC”), teised jäävad");

        // Tarnimata masin (ptk 7.4 ja w1-config: tootja järgi, LttGroup-ist sõltumata).
        var sNew = new AppSettings();
        var bys = new MachineConfig { Id = "star2", Vendor = "Bystronic", LttGroup = "TC30" };
        var bysNoLtt = new MachineConfig { Id = "star3", Vendor = "bystronic laser AG" };
        var trumpf = new MachineConfig { Id = "oma1", Vendor = "TRUMPF", LttClassMode = LttClassModes.RulesArea };
        var trumpfTuned = new MachineConfig { Id = "oma2", Vendor = "Muu", LttBoost = new LttBoostParams { CornerAccel = 20 } };
        foreach (var m in new[] { bys, bysNoLtt, trumpf, trumpfTuned }) CutTimeProfile.Apply2716(m, sNew, null, null);
        check(new[] { bys, bysNoLtt }.All(m => m.LttModel == LttModels.Calculate && m.LttClassMode == LttClassModes.RulesArea && m.LttTableSource == LttTableSources.Rpt
                  && Order(sNew, m.Id) == "calibration,bysoft_par,rules")
              && new[] { trumpf, trumpfTuned }.All(m => m.LttModel == LttModels.Boost && m.LttClassMode == LttClassModes.Size && m.LttTableSource == LttTableSources.Rpt
                  && Order(sNew, m.Id) == "ltt,calibration,rules")
              && trumpf.LttBoost.CornerAccel == LttBoostParams.DefaultCornerAccel && trumpfTuned.LttBoost.CornerAccel == 20 && !trumpf.Raw.ContainsKey("ltt_boost"),
            "Apply2716 tarnimata masinal: Bystronic (ka LTT grupita) → calculate + [calibration, bysoft_par, rules]; muu → boost + size + [ltt, calibration, rules], boost-parameetrid muutmata");

        // ── Monitori hoiatus tüübitud mudelist (PricingService.TimeCorrectionWarning) ─────────────────────────
        var (ldisc, lset) = legacy["disc"];
        var rawBoost = CutTimeProfile.CloneAsLegacy(machines["disc"], shippedSettings).Machine;
        rawBoost.Raw["ltt_model"] = JsonSerializer.SerializeToElement("boost");
        check(PricingService.TimeCorrectionWarning(machines["disc"], shippedSettings) == "ajad: TruTops Boost (2.7.16), mitte TruTops Calculate"
              && PricingService.TimeCorrectionWarning(machines["star12"], shippedSettings) == "ajad: BySoft (2.7.16), mitte TruTops Calculate"
              && PricingService.TimeCorrectionWarning(ldisc, lset) == null && PricingService.TimeCorrectionWarning(legacy["star12"].Machine, legacy["star12"].Settings) == null
              && PricingService.TimeCorrectionWarning(rawBoost, lset) == null,
            "Monitori hoiatus: tarnitud disc „TruTops Boost”, star12 „BySoft”; profiil 2.7.15 → hoiatust pole (mudel tüübitud väljast, mitte Raw-ist)");

        // ── Kuldvektorid: profiil 2.7.15 = c5c875e (golden_2715.json) ────────────────────────────────────
        using var gdoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, Golden2715.FileName)));
        var digests = gdoc.RootElement.GetProperty("digests").EnumerateArray().Select(e => e.GetString()!.Split(' ')[0]).ToList();
        var ltt = Golden2715.SyntheticLtt();
        var cal = CutTimeModel.Parse(File.ReadAllText(Path.Combine(configDir, "cut_time_calibration.json")));
        cal.Par = null;
        check(cal.Entries.Any(e => e.MachineId == "fiiber") && ltt.Fingerprint == gdoc.RootElement.GetProperty("ltt_fingerprint").GetString(),
            "kuldvektorid: tarnitud 2.7.16 tabel (FIBER1 kihtidega) ja sünteetiline LTT tabel (sama sõrmejälg)");
        var vectors = Golden2715.Vectors(golden).ToList();
        var shippedMap = new Dictionary<string, List<string>>(shippedSettings.CutTimeSourceByMachine, StringComparer.OrdinalIgnoreCase);
        // 2.7.15 masin (kuldfaili väljad) + tarnitud profiil 2.7.16 Apply2716-ga.
        var overlay = new Dictionary<string, MachineConfig>();
        var overlaySettings = new AppSettings();
        foreach (var id in ids)
        {
            var m = CutTimeProfile.CloneAsLegacy(golden[id], new AppSettings()).Machine;
            CutTimeProfile.Apply2716(m, overlaySettings, machines[id], CutTimeSources.MachineList(shippedSettings, id));
            overlay[id] = m;
        }
        // L7 (Jüri, 07.10.2026; vt Golden2715.Classify): L7-st mõjutamata vektorid = c5c875e bitt-täpselt, mõjutatutel kontrollitakse L7 gaasi.
        var cal2715 = SourceOrderTests.Table2715(File.ReadAllText(Path.Combine(configDir, "cut_time_calibration.json")));
        var kinds = vectors.Select(v => Golden2715.Classify(v, cal2715)).ToList();
        var legacyCmp = Golden2715.CompareL7(vectors, digests, cal2715, (i, v) =>
        {
            var s16 = new AppSettings { CutTimeSource = v.Source, CutTimeSourceByMachine = shippedMap };
            var (lm, ls) = CutTimeProfile.CloneAsLegacy(machines[v.Machine.Id], s16);
            return Golden2715.Run(v with { Machine = lm }, ls, rules, cal, ltt);
        }, log: Console.WriteLine);
        var overlayCmp = Golden2715.CompareL7(vectors, digests, cal2715, (i, v) =>
        {
            var (om, os) = CutTimeProfile.CloneAsLegacy(overlay[v.Machine.Id], new AppSettings { CutTimeSource = v.Source, CutTimeSourceByMachine = overlaySettings.CutTimeSourceByMachine });
            return Golden2715.Run(v with { Machine = om }, os, rules, cal, ltt);
        });
        var changed = ids.ToDictionary(id => id, _ => 0);
        for (int i = 0; i < vectors.Count; i++)
        {
            var v = vectors[i];
            if (kinds[i] != Golden2715.L7Kind.Unaffected) continue;
            var s16 = new AppSettings { CutTimeSource = v.Source, CutTimeSourceByMachine = shippedMap };
            if (Golden2715.Sha8(Golden2715.ResultText(Golden2715.Run(v with { Machine = machines[v.Machine.Id] }, s16, rules, cal, ltt))) != digests[i]) changed[v.Machine.Id]++;
        }
        check(vectors.Count == 4725 && digests.Count == 4725 && legacyCmp.Ok && legacyCmp.Unaffected == Golden2715.ExpectedUnaffected && legacyCmp.Changed == Golden2715.ExpectedChanged,
            "profiil 2.7.15 (CloneAsLegacy) tarnitud 2.7.16 masinatel, järjekorral ja kalibreerimistabelil: L7-st mõjutamata vektorid = c5c875e bitt-täpselt, L7 gaas mõjutatutel; " + legacyCmp.Text);
        check(overlayCmp.Ok && overlayCmp.Unaffected == Golden2715.ExpectedUnaffected && overlayCmp.Changed == Golden2715.ExpectedChanged,
            "2.7.15 masin → Apply2716 (tarnitud) → CloneAsLegacy: L7-st mõjutamata vektorid = c5c875e; " + overlayCmp.Text);
        check(ids.All(id => changed[id] > 0),
            "kontroll on tundlik: ilma profiilita (tarnitud 2.7.16) erinevad L7-st mõjutamata kuldvektorid igal masinal (" + string.Join(", ", ids.Select(id => $"{id} {changed[id]}")) + ")");
        check(SettingsRepository.SerializeMachines(machines.Values) == shippedMachinesJson && SettingsRepository.SerializeSettings(shippedSettings) == shippedSettingsJson
              && shippedMap.Count == shippedSettings.CutTimeSourceByMachine.Count && ids.All(id => Order(shippedSettings, id) == string.Join(",", shippedMap[id])),
            "kuldvektorite järel on tarnitud masinad, seaded ja järjekord muutmata");
    }

    /// <summary>golden_2715.json masinad (2.7.15 väljad).</summary>
    private static Dictionary<string, MachineConfig> LoadGoldenMachines()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, Golden2715.FileName)));
        return doc.RootElement.GetProperty("machines").EnumerateArray().Select(Golden2715.MachineFromJson).ToDictionary(m => m.Id);
    }

    /// <summary>Omadused (ka loendite, sõnastike ja pesastatud objektide sees), mille viide on originaalil ja koopial sama.</summary>
    private static IEnumerable<string> SharedReferences(object original, object copy, string path = "")
    {
        foreach (var p in original.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || p.GetIndexParameters().Length > 0 || !p.CanWrite) continue;
            object? a = p.GetValue(original), b = p.GetValue(copy);
            string name = path + p.Name;
            foreach (var s in SharedValue(a, b, name)) yield return s;
        }
    }

    private static IEnumerable<string> SharedValue(object? a, object? b, string name)
    {
        if (a == null || b == null || a is string || a.GetType().IsValueType) yield break;
        if (ReferenceEquals(a, b)) { yield return name; yield break; }
        if (a is IDictionary da && b is IDictionary db)
        {
            foreach (DictionaryEntry e in da)
                foreach (var s in SharedValue(e.Value, db[e.Key], $"{name}[{e.Key}]")) yield return s;
        }
        else if (a is IList la && b is IList lb)
        {
            for (int i = 0; i < la.Count && i < lb.Count; i++)
                foreach (var s in SharedValue(la[i], lb[i], $"{name}[{i}]")) yield return s;
        }
        else
            foreach (var s in SharedReferences(a, b, name + ".")) yield return s;
    }
}
