using System.Text.Json.Nodes;
using FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>(h) JSON-taseme lõikeaja profiil (spetsifikatsioon ptk 1.6): ApplyLegacy, Apply2716, IsLegacy.</summary>
static class ProfileTests
{
    public static void Run(Action<bool, string> check, string root)
    {
        string defaults = Fixture.CreateDefaults(Path.Combine(root, "profile-defaults"));
        var defMachines = Fixture.Read(defaults, "machines.json");
        var defSettings = Fixture.Read(defaults, "settings.json").AsObject();

        // Tarnitud 2.7.16 masinad ei ole 2.7.15 profiilil; ApplyLegacy kirjutab 4 võtit.
        var machines = defMachines.DeepClone();
        var settings = defSettings.DeepClone().AsObject();
        check(Fixture.MachineIds.All(id => !CutTimeProfiles.IsLegacy(Fixture.Machine(machines, id), settings, id)),
            "(h) tarnitud 2.7.16: ükski masin ei ole profiilil 2.7.15 (ka star12/fiiber: järjekord pole 2.7.15 oma)");
        foreach (var id in Fixture.MachineIds) CutTimeProfiles.ApplyLegacy(Fixture.Machine(machines, id), settings, id);
        var map = settings["cut_time_source_by_machine"]!.AsObject();
        check(Fixture.MachineIds.All(id =>
                  (string?)Fixture.Machine(machines, id)["ltt_model"] == "calculate" && (string?)Fixture.Machine(machines, id)["ltt_class_mode"] == "rules_area"
                  && (string?)Fixture.Machine(machines, id)["ltt_table_source"] == "rpt")
              && Fixture.JsonEquals(map["fiiber"], Fixture.Order("ltt", "rules"))
              && new[] { "laser1", "disc", "star12", "gaas" }.All(id => Fixture.JsonEquals(map[id], Fixture.Order("ltt", "calibration", "rules"))),
            "(h) ApplyLegacy: calculate, rules_area, rpt; järjekord fiiber [ltt, rules], teised [ltt, calibration, rules]");
        check(Fixture.MachineIds.All(id => CutTimeProfiles.IsLegacy(Fixture.Machine(machines, id), settings, id) && CutTimeProfiles.ProfileOf(Fixture.Machine(machines, id), settings, id) == CutTimeProfiles.V2715),
            "(h) IsLegacy pärast ApplyLegacy = true kõigil masinatel");
        check(Fixture.JsonEquals(Fixture.Machine(machines, "disc")["ltt_boost"], Fixture.Machine(defMachines, "disc")["ltt_boost"])
              && Fixture.JsonEquals(Fixture.Machine(machines, "disc")["ltt_variant_rules"], Fixture.Machine(defMachines, "disc")["ltt_variant_rules"]),
            "(h) ApplyLegacy: ltt_boost ja ltt_variant_rules jäävad alles");

        // Apply2716 taastab vaikefaili väärtused.
        foreach (var id in Fixture.MachineIds)
            CutTimeProfiles.Apply2716(Fixture.Machine(machines, id), settings, id, Fixture.Machine(defMachines, id), defSettings);
        check(Fixture.MachineIds.All(id => new[] { "ltt_model", "ltt_class_mode", "ltt_table_source" }
                  .All(k => Fixture.JsonEquals(Fixture.Machine(machines, id)[k], Fixture.Machine(defMachines, id)[k]))
                  && Fixture.JsonEquals(settings["cut_time_source_by_machine"]![id], defSettings["cut_time_source_by_machine"]![id])),
            "(h) Apply2716: 4 võtit = vaikefaili väärtused kõigil masinatel");
        check(Fixture.JsonEquals(machines, defMachines) && Fixture.JsonEquals(settings, defSettings),
            "(h) ApplyLegacy → Apply2716: masinad ja seaded täpselt nagu tarnitud");

        // Apply2716 ilma ltt_boost-ita masinal kopeerib boosti, olemasolevat ei muuda.
        var custom = Fixture.Machine(defMachines, "disc").DeepClone().AsObject();
        custom.Remove("ltt_boost");
        custom.Remove("ltt_variant_rules");
        var s1 = defSettings.DeepClone().AsObject();
        CutTimeProfiles.Apply2716(custom, s1, "disc", Fixture.Machine(defMachines, "disc"), defSettings);
        check(Fixture.JsonEquals(custom["ltt_boost"], Fixture.Machine(defMachines, "disc")["ltt_boost"]) && custom["ltt_variant_rules"] is JsonArray { Count: 1 },
            "(h) Apply2716: puuduv ltt_boost ja ltt_variant_rules kopeeritakse vaikefailist");
        var tuned = Fixture.Machine(defMachines, "disc").DeepClone().AsObject();
        tuned["ltt_boost"]!["corner_accel"] = 20.0;
        CutTimeProfiles.Apply2716(tuned, s1, "disc", Fixture.Machine(defMachines, "disc"), defSettings);
        check(Fixture.Num(tuned["ltt_boost"]!["corner_accel"]) == 20, "(h) Apply2716: kasutaja ltt_boost.corner_accel 20 jääb alles");

        // Vaikefailis puuduv masin: Bystronic → calculate + [calibration, bysoft_par, rules]; muu → boost + [ltt, calibration, rules].
        var s2 = new JsonObject();
        var bys = new JsonObject { ["id"] = "star2", ["vendor"] = "Bystronic" };
        var other = new JsonObject { ["id"] = "oma1", ["vendor"] = "TRUMPF" };
        CutTimeProfiles.Apply2716(bys, s2, "star2", null, defSettings);
        CutTimeProfiles.Apply2716(other, s2, "oma1", null, defSettings);
        check((string?)bys["ltt_model"] == "calculate" && Fixture.JsonEquals(s2["cut_time_source_by_machine"]!["star2"], Fixture.Order("calibration", "bysoft_par", "rules"))
              && (string?)other["ltt_model"] == "boost" && (string?)other["ltt_class_mode"] == "size" && other["ltt_boost"] == null
              && Fixture.JsonEquals(s2["cut_time_source_by_machine"]!["oma1"], Fixture.Order("ltt", "calibration", "rules")),
            "(h) Apply2716 vaikefailita masinal: Bystronic → calculate + [calibration, bysoft_par, rules]; muu → boost (koodi vaikeväärtused) + [ltt, calibration, rules]");

        // IsLegacy: puuduvad võtmed = koodi vaikeväärtused (calculate, rules_area, rpt, auto-järjekord).
        var bare = new JsonObject { ["id"] = "disc" };
        var empty = new JsonObject();
        check(CutTimeProfiles.IsLegacy(bare, empty, "disc") && !CutTimeProfiles.IsLegacy(new JsonObject { ["id"] = "fiiber" }, empty, "fiiber"),
            "(h) IsLegacy võtmeta: disc = 2.7.15 (auto-järjekord), fiiber ei ole (2.7.15 profiil = [ltt, rules], FIBER1 kihid)");
        check(!CutTimeProfiles.IsLegacy(new JsonObject { ["ltt_model"] = "boost" }, empty, "disc")
              && !CutTimeProfiles.IsLegacy(new JsonObject { ["ltt_table_source"] = "lst" }, empty, "disc")
              && !CutTimeProfiles.IsLegacy(new JsonObject { ["ltt_class_mode"] = "size" }, empty, "disc")
              && CutTimeProfiles.IsLegacy(new JsonObject { ["ltt_model"] = "tundmatu" }, empty, "disc"),
            "(h) IsLegacy: boost / lst / size ei ole 2.7.15; tundmatu ltt_model = koodi vaikeväärtus calculate");
        var norm = new JsonObject { ["cut_time_source_by_machine"] = new JsonObject { ["disc"] = Fixture.Order("LTT", "foo", "calibration", "ltt") } };
        check(CutTimeProfiles.EffectiveOrder(norm, "DISC").SequenceEqual(new[] { "ltt", "calibration", "rules" }) && CutTimeProfiles.IsLegacy(new JsonObject(), norm, "disc"),
            "(h) järjekorra normaliseerimine: tõstutundetu, tundmatu ja kordus välja, rules lõppu");
    }
}
