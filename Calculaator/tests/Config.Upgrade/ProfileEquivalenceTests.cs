using System.Text.Json;
using System.Text.Json.Nodes;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// Lõikeaja profiili kaks teostust annavad sama tulemuse (spetsifikatsioon ptk 1.6 ja 7.4 p 6; integraatori laine 2 eeltöö):
/// JSON-tase <see cref="CutTimeProfiles"/> (uuendus, seadete pakett) ja tüübitud Core <see cref="CutTimeProfile"/> (Seaded,
/// lõppkontroll). Iga stsenaariumi masinad ja seaded loetakse tüübituks <see cref="SettingsRepository"/>-ga (nagu rakendus) ning
/// mõlemale tehakse samad sammud: <c>IsLegacy</c>, <c>ApplyLegacy</c>, <c>Apply2716</c> (vaikefaili masinaga ja ilma),
/// <c>ApplyLegacy → Apply2716</c> ja <c>Apply2716 → Apply2716</c>. Võrreldakse kehtivat mudelit, klassi, tabelit, järjekorda (ka võtme
/// olemasolu ja toorloendit), <c>ltt_boost</c>-i, <c>ltt_variant_rules</c>-it, profiili ning tüübitud tulemuse salvestatud kuju
/// (SerializeMachines/SerializeSettings → JSON-taseme profiil).
/// Joondatud reeglid: vaikefailita masin tootja järgi (Bystronic → calculate + [calibration, bysoft_par, rules], muu → boost + size +
/// [ltt, calibration, rules]), LttGroup-ist sõltumata; puuduv võti = koodi vaikeväärtus; üldine cut_time_source ei kuulu profiili.
/// </summary>
static class ProfileEquivalenceTests
{
    private sealed record Scenario(string Name, JsonArray Machines, JsonObject Settings, JsonArray Defaults, JsonObject DefaultSettings);

    public static void Run(Action<bool, string> check, string root)
    {
        Directory.CreateDirectory(root);
        // SettingsRepository loeb kasutaja server.json-i: olematu tee = kohalik režiim (nagu teistes testides).
        Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", Path.Combine(root, "no-server", "server.json"));

        string defaultsDir = Fixture.CreateDefaults(Path.Combine(root, "defaults"));
        var defMachines = Fixture.Read(defaultsDir, "machines.json").AsArray();
        var defSettings = Fixture.Read(defaultsDir, "settings.json").AsObject();
        string userDir = Fixture.CreateUser2715(Path.Combine(root, "user2715"));
        var userMachines = Fixture.Read(userDir, "machines.json").AsArray();
        var userSettings = Fixture.Read(userDir, "settings.json").AsObject();
        string shippedDir = Path.Combine(AppContext.BaseDirectory, "Shipped");
        var shippedMachines = Fixture.Read(shippedDir, "machines.json").AsArray();
        var shippedSettings = Fixture.Read(shippedDir, "settings.json").AsObject();

        var edge = JsonNode.Parse("""
            [
              { "id": "disc" },
              { "id": "fiiber", "vendor": "Bystronic" },
              { "id": "laser1", "vendor": "TRUMPF", "ltt_model": "boost" },
              { "id": "gaas", "vendor": "TRUMPF", "ltt_model": "calculate", "ltt_class_mode": "size", "ltt_boost": { "corner_accel": 20, "contour_s": 0.5 } },
              { "id": "x1", "vendor": "Bystronic Laser AG" },
              { "id": "x2", "vendor": "TRUMPF", "ltt_group": "TC41", "ltt_class_mode": "rules_area",
                "ltt_boost": { "corner_accel": 20 }, "ltt_variant_rules": [ { "match": "^SS", "score": 3 } ] },
              { "id": "x3", "vendor": "Muu", "ltt_model": " Boost ", "ltt_class_mode": "SIZE", "ltt_table_source": "LST" },
              { "id": "x4", "ltt_model": "tundmatu", "ltt_class_mode": "xyz", "ltt_table_source": "xyz" }
            ]
            """)!.AsArray();
        var edgeSettings = JsonNode.Parse("""
            { "cut_time_source": "calibration",
              "cut_time_source_by_machine": { "DISC": [" LTT", "foo", "calibration", "ltt"], "x3": ["rules"], "x4": "ltt", "gaas": [],
                                              "laser1": ["bysoft_par", "ltt"] } }
            """)!.AsObject();

        var scenarios = new[]
        {
            new Scenario("sünteetiline 2.7.16 vaikefail", defMachines, defSettings, defMachines, defSettings),
            new Scenario("2.7.15 kasutaja (c5c875e + muudatused, oma1)", userMachines, userSettings, defMachines, defSettings),
            new Scenario("tarnitud ConfigData", shippedMachines, shippedSettings, shippedMachines, shippedSettings),
            new Scenario("2.7.15 kasutaja + tarnitud vaikefail", userMachines, userSettings, shippedMachines, shippedSettings),
            new Scenario("äärejuhud (võtmeta, tõstutundlikkus, tundmatud väärtused, vaikefailita masinad)", edge, edgeSettings, defMachines, defSettings),
        };

        int n = 0;
        foreach (var sc in scenarios)
        {
            var diffs = new List<string>();
            string dir = Path.Combine(root, "sc" + n++);
            var ids = sc.Machines.OfType<JsonObject>().Select(m => (string)m["id"]!).ToList();
            var (defTyped, defTypedSettings) = LoadTyped(Path.Combine(dir, "defaults"), sc.Defaults, sc.DefaultSettings);

            // (0) IsLegacy lähteseisus
            {
                var (tm, ts) = LoadTyped(Path.Combine(dir, "user"), sc.Machines, sc.Settings);
                foreach (var id in ids) Compare(diffs, "lähteseis", id, Obj(sc.Machines, id)!, sc.Settings, tm[id], ts);
            }
            // (1)–(4) sammud JSON-il ja tüübitult
            var steps = new (string Name, Action<JsonObject, JsonObject, string> Json, Action<MachineConfig, AppSettings> Typed)[]
            {
                ("ApplyLegacy", (m, s, id) => CutTimeProfiles.ApplyLegacy(m, s, id), (m, s) => CutTimeProfile.ApplyLegacy(m, s)),
                ("Apply2716", Json2716(sc), Typed2716(defTyped, defTypedSettings)),
                ("ApplyLegacy → Apply2716",
                    (m, s, id) => { CutTimeProfiles.ApplyLegacy(m, s, id); Json2716(sc)(m, s, id); },
                    (m, s) => { CutTimeProfile.ApplyLegacy(m, s); Typed2716(defTyped, defTypedSettings)(m, s); }),
                ("Apply2716 → Apply2716",
                    (m, s, id) => { Json2716(sc)(m, s, id); Json2716(sc)(m, s, id); },
                    (m, s) => { Typed2716(defTyped, defTypedSettings)(m, s); Typed2716(defTyped, defTypedSettings)(m, s); }),
            };
            int stepNo = 0;
            foreach (var (name, json, typed) in steps)
            {
                var jm = sc.Machines.DeepClone().AsArray();
                var js = sc.Settings.DeepClone().AsObject();
                var (tm, ts) = LoadTyped(Path.Combine(dir, "step" + stepNo++), sc.Machines, sc.Settings);
                foreach (var id in ids)
                {
                    json(Obj(jm, id)!, js, id);
                    typed(tm[id], ts);
                }
                foreach (var id in ids) Compare(diffs, name, id, Obj(jm, id)!, js, tm[id], ts);
                // Tüübitud tulemuse salvestatud kuju (nagu Seaded selle kirjutaks) annab JSON-tasemel sama profiili.
                var savedMachines = JsonNode.Parse(SettingsRepository.SerializeMachines(ids.Select(id => tm[id])))!.AsArray();
                var savedSettings = JsonNode.Parse(SettingsRepository.SerializeSettings(ts))!.AsObject();
                foreach (var id in ids) Compare(diffs, name + " (salvestatud)", id, Obj(savedMachines, id)!, savedSettings, tm[id], ts);
            }
            check(diffs.Count == 0,
                $"ProfileEquivalence „{sc.Name}”: {ids.Count} masinat × 5 seisu – JSON CutTimeProfiles = Core CutTimeProfile"
                + (diffs.Count == 0 ? "" : $" (erinevusi {diffs.Count}: {string.Join(" | ", diffs.Take(8))})"));
        }

        // Joondatud reeglid nimeliselt (mõlemas teostuses).
        var jb = new JsonObject { ["id"] = "x1", ["vendor"] = "Bystronic" };
        var jt = new JsonObject { ["id"] = "x2", ["vendor"] = "TRUMPF", ["ltt_group"] = "TC41" };
        var js2 = new JsonObject();
        CutTimeProfiles.Apply2716(jb, js2, "x1", null, defSettings);
        CutTimeProfiles.Apply2716(jt, js2, "x2", null, defSettings);
        var tb = new MachineConfig { Id = "x1", Vendor = "Bystronic" };
        var tt = new MachineConfig { Id = "x2", Vendor = "TRUMPF", LttGroup = "TC41" };
        var ts2 = new AppSettings();
        CutTimeProfile.Apply2716(tb, ts2, null, null);
        CutTimeProfile.Apply2716(tt, ts2, null, null);
        check(CutTimeProfiles.EffectiveModel(jb) == "calculate" && tb.LttModel == LttModels.Calculate
              && CutTimeProfiles.EffectiveOrder(js2, "x1").SequenceEqual(new[] { "calibration", "bysoft_par", "rules" })
              && CutTimeSources.MachineList(ts2, "x1")!.SequenceEqual(new[] { "calibration", "bysoft_par", "rules" })
              && CutTimeProfiles.EffectiveModel(jt) == "boost" && tt.LttModel == LttModels.Boost && tt.LttClassMode == LttClassModes.Size
              && CutTimeProfiles.EffectiveOrder(js2, "x2").SequenceEqual(new[] { "ltt", "calibration", "rules" })
              && CutTimeSources.MachineList(ts2, "x2")!.SequenceEqual(new[] { "ltt", "calibration", "rules" }),
            "ProfileEquivalence: vaikefailita masin – Bystronic ilma LTT grupita → calculate + [calibration, bysoft_par, rules] (tootja reegel), TRUMPF → boost + size + [ltt, calibration, rules] mõlemas");
        check(CutTimeProfiles.IsLegacy(new JsonObject { ["id"] = "disc" }, new JsonObject(), "disc") && CutTimeProfile.IsLegacy(new MachineConfig { Id = "disc" }, new AppSettings())
              && !CutTimeProfiles.IsLegacy(new JsonObject { ["id"] = "fiiber" }, new JsonObject(), "fiiber") && !CutTimeProfile.IsLegacy(new MachineConfig { Id = "fiiber" }, new AppSettings())
              && CutTimeProfiles.V2715 == CutTimeProfile.V2715 && CutTimeProfiles.V2716 == CutTimeProfile.V2716
              && new[] { "disc", "laser1", "gaas", "star12", "fiiber", "oma1" }.All(id => CutTimeProfiles.LegacyOrder(id).SequenceEqual(CutTimeProfile.LegacyOrder(id))),
            "ProfileEquivalence: IsLegacy võtmeta (disc 2.7.15, fiiber ei ole), konstandid ja LegacyOrder samad");
    }

    // ── Abimeetodid ──────────────────────────────────────────────────────────────

    private static Action<JsonObject, JsonObject, string> Json2716(Scenario sc)
        => (m, s, id) => CutTimeProfiles.Apply2716(m, s, id, Obj(sc.Defaults, id), sc.DefaultSettings);

    private static Action<MachineConfig, AppSettings> Typed2716(IReadOnlyDictionary<string, MachineConfig> shipped, AppSettings shippedSettings)
        => (m, s) => CutTimeProfile.Apply2716(m, s, shipped.TryGetValue(m.Id, out var d) ? d : null, CutTimeSources.MachineList(shippedSettings, m.Id));

    private static JsonObject? Obj(JsonArray machines, string id)
        => machines.OfType<JsonObject>().FirstOrDefault(m => (string?)m["id"] == id);

    /// <summary>Masinad ja seaded tüübitult rakenduse laadijaga (SettingsRepository), iga kord värske eksemplar.</summary>
    private static (Dictionary<string, MachineConfig>, AppSettings) LoadTyped(string dir, JsonArray machines, JsonObject settings)
    {
        Directory.CreateDirectory(dir);
        Fixture.Write(dir, "machines.json", machines.DeepClone());
        Fixture.Write(dir, "settings.json", settings.DeepClone());
        var repo = new SettingsRepository(dir);
        var list = repo.LoadMachinesAsync().GetAwaiter().GetResult();
        return (list.ToDictionary(m => m.Id), repo.LoadSettingsAsync().GetAwaiter().GetResult());
    }

    private static void Compare(List<string> diffs, string step, string id, JsonObject jm, JsonObject js, MachineConfig tm, AppSettings ts)
    {
        void Eq(string what, string a, string b) { if (a != b) diffs.Add($"{step} {id} {what}: JSON {a} ≠ tüübitud {b}"); }
        Eq("mudel", CutTimeProfiles.EffectiveModel(jm), LttModels.Normalize(tm.LttModel));
        Eq("klass", CutTimeProfiles.EffectiveClassMode(jm), tm.LttClassMode);
        Eq("tabel", CutTimeProfiles.EffectiveTableSource(jm), LttTableSources.Normalize(tm.LttTableSource));
        var typedList = CutTimeSources.MachineList(ts, id);
        Eq("järjekord", string.Join(",", CutTimeProfiles.EffectiveOrder(js, id)),
            string.Join(",", typedList != null ? CutTimeSources.NormalizeOrder(typedList) : CutTimeSources.LegacyAutoOrder));
        var jsonList = JsonOrderList(js, id);
        Eq("järjekorra võti", jsonList == null ? "puudub" : "olemas", typedList == null ? "puudub" : "olemas");
        if (jsonList != null && typedList != null) Eq("järjekord (toores)", string.Join(",", jsonList), string.Join(",", typedList));
        Eq("profiil", CutTimeProfiles.ProfileOf(jm, js, id), CutTimeProfile.ProfileOf(tm, ts));
        Eq("ltt_boost", JsonSerializer.Serialize(LttBoostParams.FromJson(Element(jm["ltt_boost"])).ToJson()), JsonSerializer.Serialize(tm.LttBoost.ToJson()));
        Eq("ltt_variant_rules", JsonSerializer.Serialize(LttVariantRule.ListToJson(LttVariantRule.ListFromJson(Element(jm["ltt_variant_rules"])))),
            JsonSerializer.Serialize(LttVariantRule.ListToJson(tm.LttVariantRules)));
    }

    /// <summary>JSON-i masina loend nagu tüübitud laadija selle loeks (ainult massiiv; tekstid kärbitud, tühjad välja); null = võtit pole.</summary>
    private static List<string>? JsonOrderList(JsonObject settings, string id)
    {
        if (settings["cut_time_source_by_machine"] is not JsonObject map) return null;
        var key = map.Select(kv => kv.Key).FirstOrDefault(k => k == id) ?? map.Select(kv => kv.Key).FirstOrDefault(k => string.Equals(k.Trim(), id, StringComparison.OrdinalIgnoreCase));
        if (key == null || map[key] is not JsonArray arr) return null;
        return arr.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "").Where(s => s.Length > 0).ToList();
    }

    private static JsonElement Element(JsonNode? node) => node == null ? default : JsonSerializer.SerializeToElement(node);
}
