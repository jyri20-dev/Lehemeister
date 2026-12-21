using System.Text.Json.Nodes;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// Lõikeaja profiil 2.7.15 / 2.7.16 JSON-tasemel (spetsifikatsioon ptk 1.6, D1 lüliti): profiil on 4 võtme komplekt masina
/// kohta – <c>machines.json</c> <c>ltt_model</c>, <c>ltt_class_mode</c>, <c>ltt_table_source</c> ja <c>settings.json</c>
/// <c>cut_time_source_by_machine[id]</c>. Konfiguratsiooni uuendus (<see cref="ConfigUpgrade"/>), selle dialoog ja seadete
/// pakett kasutavad seda klassi, sest need töötavad failidega (tundmatud võtmed ja järjekord säilivad). Tüübitud teostus on
/// Core'is (<c>CutTimeProfile</c>, integraatori eeltöö); mõlemad annavad sama tulemuse (test <c>Config.Upgrade</c>).
/// <c>ltt_boost</c> ja <c>ltt_variant_rules</c> jäävad profiili 2.7.15 korral alles (kehtivad ainult boost-mudelis).
/// </summary>
public static class CutTimeProfiles
{
    public const string V2716 = "2.7.16";
    public const string V2715 = "2.7.15";

    public const string LttModelKey = "ltt_model";
    public const string LttClassModeKey = "ltt_class_mode";
    public const string LttTableSourceKey = "ltt_table_source";
    public const string LttBoostKey = "ltt_boost";
    public const string LttVariantRulesKey = "ltt_variant_rules";
    public const string SourceByMachineKey = "cut_time_source_by_machine";

    public const string ModelCalculate = "calculate";
    public const string ModelBoost = "boost";
    public const string ClassRulesArea = "rules_area";
    public const string ClassSize = "size";
    public const string TableRpt = "rpt";
    public const string TableLst = "lst";

    public const string SourceLtt = "ltt";
    public const string SourceCalibration = "calibration";
    public const string SourceBySoftPar = "bysoft_par";
    public const string SourceRules = "rules";

    /// <summary>Lubatud allikad masina järjekorras.</summary>
    public static readonly IReadOnlyList<string> KnownSources = new[] { SourceLtt, SourceCalibration, SourceBySoftPar, SourceRules };

    /// <summary>2.7.15 „auto” järjekord (ka masin, mida võtmes pole).</summary>
    public static readonly IReadOnlyList<string> AutoOrder = new[] { SourceLtt, SourceCalibration, SourceRules };

    /// <summary>Profiili 2.7.15 järjekord: fiiber <c>["ltt","rules"]</c> (2.7.15-s fiiberil kalibreeringut polnud, uued FIBER1
    /// kihid jäävad välja), kõik teised <c>["ltt","calibration","rules"]</c>.</summary>
    public static IReadOnlyList<string> LegacyOrder(string machineId)
        => string.Equals(machineId?.Trim(), "fiiber", StringComparison.OrdinalIgnoreCase)
            ? new[] { SourceLtt, SourceRules }
            : new[] { SourceLtt, SourceCalibration, SourceRules };

    /// <summary>Kirjutab profiili 2.7.15: calculate, rules_area, rpt ja <see cref="LegacyOrder"/>.</summary>
    public static void ApplyLegacy(JsonObject machine, JsonObject settings, string machineId)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(settings);
        machine[LttModelKey] = ModelCalculate;
        machine[LttClassModeKey] = ClassRulesArea;
        machine[LttTableSourceKey] = TableRpt;
        SetOrder(settings, machineId, LegacyOrder(machineId));
    }

    /// <summary>Kirjutab profiili 2.7.16 (tarnitud väärtused): 4 võtit kopeeritakse vaikefailidest (<c>ConfigDefaults</c>);
    /// võti, mida vaikefailis ei ole, eemaldatakse (koodi vaikeväärtus = tarnitud olek). <c>ltt_boost</c> ja
    /// <c>ltt_variant_rules</c> kopeeritakse ainult siis, kui masinal neid pole (kasutaja häälestus jääb). Kui masinat
    /// vaikefailis ei ole: tootja sisaldab „Bystronic” → calculate + <c>["calibration","bysoft_par","rules"]</c>; muidu boost
    /// koodi vaikeväärtustega + <c>["ltt","calibration","rules"]</c>.</summary>
    public static void Apply2716(JsonObject machine, JsonObject settings, string machineId,
        JsonObject? defaultsMachine, JsonObject? defaultsSettings)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(settings);
        if (defaultsMachine == null)
        {
            bool bystronic = (Str(machine, "vendor") ?? string.Empty).Contains("Bystronic", StringComparison.OrdinalIgnoreCase);
            if (bystronic)
            {
                machine[LttModelKey] = ModelCalculate;
                machine[LttClassModeKey] = ClassRulesArea;
                machine[LttTableSourceKey] = TableRpt;
                SetOrder(settings, machineId, new[] { SourceCalibration, SourceBySoftPar, SourceRules });
            }
            else
            {
                machine[LttModelKey] = ModelBoost;
                machine[LttClassModeKey] = ClassSize;
                machine[LttTableSourceKey] = TableRpt;
                SetOrder(settings, machineId, AutoOrder);
            }
            return;
        }

        foreach (var key in new[] { LttModelKey, LttClassModeKey, LttTableSourceKey })
        {
            if (defaultsMachine.TryGetPropertyValue(key, out var value) && value != null) machine[key] = value.DeepClone();
            else machine.Remove(key);
        }
        foreach (var key in new[] { LttBoostKey, LttVariantRulesKey })
            if (!machine.ContainsKey(key) && defaultsMachine.TryGetPropertyValue(key, out var value) && value != null)
                machine[key] = value.DeepClone();

        JsonArray? shipped = null;
        if (defaultsSettings?[SourceByMachineKey] is JsonObject d && FindKey(d, machineId) is { } shippedKey)
            shipped = d[shippedKey] as JsonArray;
        if (shipped != null)
            SetOrder(settings, machineId, shipped.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : string.Empty).ToList(), raw: true);
        else if (settings[SourceByMachineKey] is JsonObject own && FindKey(own, machineId) is { } ownKey)
            own.Remove(ownKey);
    }

    /// <summary>Kas masin on profiilil 2.7.15: mudel calculate, klass rules_area, tabel rpt ja masina järjekord =
    /// <see cref="LegacyOrder"/>. Puuduv võti = koodi vaikeväärtus (calculate; klass calculate-il rules_area, boost-il size;
    /// rpt; järjekord <see cref="AutoOrder"/>); tundmatu väärtus = koodi vaikeväärtus (validaator hoiatab).</summary>
    public static bool IsLegacy(JsonObject machine, JsonObject settings, string machineId)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(settings);
        return EffectiveModel(machine) == ModelCalculate
               && EffectiveClassMode(machine) == ClassRulesArea
               && EffectiveTableSource(machine) == TableRpt
               && EffectiveOrder(settings, machineId).SequenceEqual(LegacyOrder(machineId));
    }

    /// <summary><see cref="V2715"/> või <see cref="V2716"/>.</summary>
    public static string ProfileOf(JsonObject machine, JsonObject settings, string machineId)
        => IsLegacy(machine, settings, machineId) ? V2715 : V2716;

    public static string EffectiveModel(JsonObject machine)
        => Norm(Str(machine, LttModelKey)) is ModelBoost ? ModelBoost : ModelCalculate;

    public static string EffectiveClassMode(JsonObject machine)
        => Norm(Str(machine, LttClassModeKey)) switch
        {
            ClassRulesArea => ClassRulesArea,
            ClassSize => ClassSize,
            _ => EffectiveModel(machine) == ModelBoost ? ClassSize : ClassRulesArea,
        };

    public static string EffectiveTableSource(JsonObject machine)
        => Norm(Str(machine, LttTableSourceKey)) is TableLst ? TableLst : TableRpt;

    /// <summary>Masina normaliseeritud järjekord settings.json-ist (tundmatud sõned välja, kordused välja, <c>rules</c> alati
    /// viimane); võtme puudumisel <see cref="AutoOrder"/>. Üldist <c>cut_time_source</c>-i siin ei arvestata.</summary>
    public static IReadOnlyList<string> EffectiveOrder(JsonObject settings, string machineId)
    {
        if (settings[SourceByMachineKey] is JsonObject map && FindKey(map, machineId) is { } key && map[key] is JsonArray arr)
            return NormalizeOrder(arr.Select(n => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : string.Empty));
        return AutoOrder;
    }

    public static IReadOnlyList<string> NormalizeOrder(IEnumerable<string> order)
    {
        var list = new List<string>();
        foreach (var raw in order)
        {
            string s = Norm(raw);
            if (s == SourceRules || !KnownSources.Contains(s) || list.Contains(s)) continue;
            list.Add(s);
        }
        list.Add(SourceRules);
        return list;
    }

    private static void SetOrder(JsonObject settings, string machineId, IEnumerable<string> order, bool raw = false)
    {
        if (settings[SourceByMachineKey] is not JsonObject map)
        {
            map = new JsonObject();
            settings[SourceByMachineKey] = map;
        }
        var arr = new JsonArray();
        foreach (var s in raw ? order : NormalizeOrder(order)) arr.Add(s);
        string key = FindKey(map, machineId) ?? machineId.Trim();
        map[key] = arr;
    }

    /// <summary>Masina võti sõnastikus: täpne id, muidu tõstutundetu (ID-d on masinate failis kordumatud tõstutundetult).</summary>
    private static string? FindKey(JsonObject map, string machineId)
    {
        string id = (machineId ?? string.Empty).Trim();
        if (map.ContainsKey(id)) return id;
        return map.Select(kv => kv.Key).FirstOrDefault(k => string.Equals(k.Trim(), id, StringComparison.OrdinalIgnoreCase));
    }

    private static string? Str(JsonObject o, string key)
        => o.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : null;

    private static string Norm(string? s) => (s ?? string.Empty).Trim().ToLowerInvariant();
}
