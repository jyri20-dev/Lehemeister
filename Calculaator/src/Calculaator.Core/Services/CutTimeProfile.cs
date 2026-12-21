using System.Collections;
using System.Reflection;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Lõikeaja profiil 2.7.15 / 2.7.16 tüübitud mudelil (spetsifikatsioon ptk 1.6, D1 lüliti; integraatori laine 2 eeltöö ptk 7.4 p 6).
/// Profiil on 4 võtme komplekt masina kohta: <see cref="MachineConfig.LttModel"/>, <see cref="MachineConfig.LttClassMode"/>,
/// <see cref="MachineConfig.LttTableSource"/> (machines.json) ja <see cref="AppSettings.CutTimeSourceByMachine"/>[id] (settings.json).
/// <list type="bullet">
/// <item>Kasutajad: Seadete profiililüliti (w2-settings), lõppkontrolli päis (<see cref="ProfileOf"/>) ja 2.7.15 aeg
///   (<see cref="CloneAsLegacy"/>, H24).</item>
/// <item>JSON-taseme teostus (konfiguratsiooni uuendus, seadete pakett) on Infrastructure'i <c>CutTimeProfiles</c>. Mõlemad annavad
///   sama tulemuse; seda kontrollib <c>tests\Config.Upgrade\ProfileEquivalenceTests.cs</c>.</item>
/// <item>Puuduv võti = koodi vaikeväärtus (calculate; klass calculate → rules_area, boost → size; rpt; masina järjekorra puudumisel
///   2.7.15 „auto” <c>["ltt","calibration","rules"]</c>). Järjekord normaliseeritakse nagu <see cref="CutTimeSources.NormalizeOrder"/>.</item>
/// <item>Üldine <see cref="AppSettings.CutTimeSource"/> ei kuulu profiili: selle ülekirjutus („ltt” / „calibration”) kehtib mõlemal
///   profiilil nagu 2.7.15-s.</item>
/// <item><c>ltt_boost</c> ja <c>ltt_variant_rules</c> jäävad profiili 2.7.15 korral alles (kehtivad ainult boost-mudelis).</item>
/// <item>Kirjutatud võtmed uuendatakse ka <see cref="MachineConfig.Raw"/>-is, et toorvõtmed ja tüübitud väljad ei läheks lahku
///   (<see cref="Apply2716"/> loeb sealt, kas masinal <c>ltt_boost</c> / <c>ltt_variant_rules</c> võti on).</item>
/// </list>
/// </summary>
public static class CutTimeProfile
{
    public const string V2716 = "2.7.16";
    public const string V2715 = "2.7.15";

    private const string LttModelKey = "ltt_model";
    private const string LttClassModeKey = "ltt_class_mode";
    private const string LttTableSourceKey = "ltt_table_source";
    private const string LttBoostKey = "ltt_boost";
    private const string LttVariantRulesKey = "ltt_variant_rules";

    /// <summary>Profiili 2.7.15 järjekord: fiiber <c>["ltt","rules"]</c> (2.7.15-s fiiberil kalibreeringut polnud, FIBER1 kihid jäävad
    /// välja), kõik teised <c>["ltt","calibration","rules"]</c> (= 2.7.15 „auto”).</summary>
    public static IReadOnlyList<string> LegacyOrder(string machineId)
        => string.Equals(machineId?.Trim(), "fiiber", StringComparison.OrdinalIgnoreCase)
            ? new[] { CutTimeSources.Ltt, CutTimeSources.Rules }
            : new[] { CutTimeSources.Ltt, CutTimeSources.Calibration, CutTimeSources.Rules };

    /// <summary>Kas masin on profiilil 2.7.15: mudel calculate, klass rules_area, tabel rpt ja masina normaliseeritud järjekord =
    /// <see cref="LegacyOrder"/>. Võtmeta masin: disc/laser1/gaas/star12 on 2.7.15 (auto-järjekord = 2.7.15 järjekord), fiiber ei ole
    /// (tema 2.7.15 profiil on <c>["ltt","rules"]</c>, sest tarnitud tabelis on FIBER1 kihid).</summary>
    public static bool IsLegacy(MachineConfig m, AppSettings? s)
    {
        ArgumentNullException.ThrowIfNull(m);
        return LttModels.Normalize(m.LttModel) == LttModels.Calculate
               && LttClassModes.Normalize(m.LttClassMode, m.LttModel) == LttClassModes.RulesArea
               && LttTableSources.Normalize(m.LttTableSource) == LttTableSources.Rpt
               && MachineOrder(s, m.Id).SequenceEqual(LegacyOrder(m.Id));
    }

    /// <summary><see cref="V2715"/> või <see cref="V2716"/> (lõppkontrolli päis <c>FinalCheckInput.CutTimeProfile</c>).</summary>
    public static string ProfileOf(MachineConfig m, AppSettings? s) => IsLegacy(m, s) ? V2715 : V2716;

    /// <summary>Profiil 2.7.15: calculate, rules_area, rpt ja <see cref="LegacyOrder"/>. <c>ltt_boost</c> ja <c>ltt_variant_rules</c>
    /// jäävad alles.</summary>
    public static void ApplyLegacy(MachineConfig m, AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(s);
        SetProfileKeys(m, LttModels.Calculate, LttClassModes.RulesArea, LttTableSources.Rpt);
        SetOrder(s, m.Id, LegacyOrder(m.Id));
    }

    /// <summary>
    /// Profiil 2.7.16 (tarnitud väärtused).
    /// <list type="bullet">
    /// <item><paramref name="shipped"/> olemas (sama id-ga masin <c>ConfigDefaults\machines.json</c>-ist): mudel, klass ja tabel
    ///   kopeeritakse sealt. <c>ltt_boost</c> ja <c>ltt_variant_rules</c> kopeeritakse ainult siis, kui masinal neid võtmeid pole
    ///   (<see cref="MachineConfig.Raw"/>-is pole ja väärtus on koodi vaikeväärtus); kasutaja häälestus jääb. Järjekord =
    ///   <paramref name="shippedOrder"/> (nt <c>CutTimeSources.MachineList(tarnitudSeaded, id)</c>); null = masina võti eemaldatakse
    ///   (koodi vaikeväärtus = 2.7.15 „auto”).</item>
    /// <item><paramref name="shipped"/> puudub (kasutaja lisatud masin): <see cref="MachineConfig.Vendor"/> sisaldab „Bystronic” →
    ///   calculate + rules_area + rpt + <c>["calibration","bysoft_par","rules"]</c>; muidu boost + size + rpt +
    ///   <c>["ltt","calibration","rules"]</c>. Boost-parameetreid ei muudeta (võtmeta masinal = koodi vaikeväärtused). Reegel on sama mis
    ///   JSON-taseme <c>CutTimeProfiles.Apply2716</c>-il: tootja järgi, <see cref="MachineConfig.LttGroup"/>-ist sõltumata
    ///   (Bystronicu masin ei saa kunagi TRUMPF boost-mudelit).</item>
    /// </list>
    /// </summary>
    public static void Apply2716(MachineConfig m, AppSettings s, MachineConfig? shipped, IReadOnlyList<string>? shippedOrder)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(s);
        if (shipped == null)
        {
            if ((m.Vendor ?? string.Empty).Contains("Bystronic", StringComparison.OrdinalIgnoreCase))
            {
                SetProfileKeys(m, LttModels.Calculate, LttClassModes.RulesArea, LttTableSources.Rpt);
                SetOrder(s, m.Id, new[] { CutTimeSources.Calibration, CutTimeSources.BySoftPar, CutTimeSources.Rules });
            }
            else
            {
                SetProfileKeys(m, LttModels.Boost, LttClassModes.Size, LttTableSources.Rpt);
                SetOrder(s, m.Id, CutTimeSources.LegacyAutoOrder);
            }
            return;
        }

        SetProfileKeys(m, LttModels.Normalize(shipped.LttModel), LttClassModes.Normalize(shipped.LttClassMode, shipped.LttModel),
            LttTableSources.Normalize(shipped.LttTableSource));
        if (IsMissing(m, LttBoostKey, m.LttBoost == null || SameJson(m.LttBoost.ToJson(), new LttBoostParams().ToJson())))
        {
            m.LttBoost = (shipped.LttBoost ?? new LttBoostParams()).Clone();
            m.Raw[LttBoostKey] = JsonSerializer.SerializeToElement(m.LttBoost.ToJson());
        }
        if (IsMissing(m, LttVariantRulesKey, m.LttVariantRules == null || m.LttVariantRules.Count == 0))
        {
            m.LttVariantRules = (shipped.LttVariantRules ?? new List<LttVariantRule>()).Where(r => r != null).Select(r => r.Clone()).ToList();
            m.Raw[LttVariantRulesKey] = JsonSerializer.SerializeToElement(LttVariantRule.ListToJson(m.LttVariantRules));
        }
        if (shippedOrder != null) SetOrder(s, m.Id, shippedOrder);
        else RemoveOrder(s, m.Id);
    }

    /// <summary>Sügav koopia masinast ja seadetest profiiliga 2.7.15 (<see cref="ApplyLegacy"/> koopial); originaale ei muudeta.
    /// Lõppkontrolli „2.7.15 aeg”: <c>PricingService.Calculate</c> samade sisenditega, masin ja seaded siit.</summary>
    public static (MachineConfig Machine, AppSettings Settings) CloneAsLegacy(MachineConfig m, AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(s);
        var machine = DeepCopy(m);
        var settings = DeepCopy(s);
        ApplyLegacy(machine, settings);
        return (machine, settings);
    }

    // ── Abimeetodid ──────────────────────────────────────────────────────────

    /// <summary>Masina normaliseeritud järjekord settings.json-ist; võtme puudumisel 2.7.15 „auto”. Üldist cut_time_source-i ei
    /// arvestata (sama mis JSON-taseme <c>CutTimeProfiles.EffectiveOrder</c>).</summary>
    private static IReadOnlyList<string> MachineOrder(AppSettings? s, string? machineId)
        => CutTimeSources.MachineList(s, machineId) is { } list ? CutTimeSources.NormalizeOrder(list) : CutTimeSources.LegacyAutoOrder;

    private static void SetProfileKeys(MachineConfig m, string model, string classMode, string tableSource)
    {
        m.LttModel = model;
        m.LttClassMode = classMode;
        m.LttTableSource = tableSource;
        m.Raw ??= new Dictionary<string, object>();
        m.Raw[LttModelKey] = JsonSerializer.SerializeToElement(model);
        m.Raw[LttClassModeKey] = JsonSerializer.SerializeToElement(classMode);
        m.Raw[LttTableSourceKey] = JsonSerializer.SerializeToElement(tableSource);
    }

    /// <summary>Võti puudub: Raw-is seda pole (machines.json-is polnud) ja tüübitud väärtus on koodi vaikeväärtus (mälus muutmata).</summary>
    private static bool IsMissing(MachineConfig m, string key, bool typedIsDefault)
        => !(m.Raw ?? new Dictionary<string, object>()).ContainsKey(key) && typedIsDefault;

    private static bool SameJson(object a, object b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    private static void SetOrder(AppSettings s, string? machineId, IEnumerable<string> order)
    {
        s.CutTimeSourceByMachine ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string id = (machineId ?? string.Empty).Trim();
        string key = FindKey(s.CutTimeSourceByMachine, id) ?? id;
        s.CutTimeSourceByMachine[key] = order.ToList();
    }

    private static void RemoveOrder(AppSettings s, string? machineId)
    {
        if (s.CutTimeSourceByMachine == null) return;
        if (FindKey(s.CutTimeSourceByMachine, (machineId ?? string.Empty).Trim()) is { } key)
            s.CutTimeSourceByMachine.Remove(key);
    }

    /// <summary>Masina võti sõnastikus: id sõnastiku enda võrdlejaga (laetud seadetes tõstutundetu), muidu tõstutundetult ja
    /// tühikuteta (nagu <see cref="CutTimeSources.MachineList"/>).</summary>
    private static string? FindKey(Dictionary<string, List<string>> map, string id)
    {
        if (map.ContainsKey(id)) return id;
        return map.Keys.FirstOrDefault(k => string.Equals(k?.Trim(), id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Sügav koopia: kõik avalikud get/set omadused; loendid, sõnastikud (sama võrdlejaga), <see cref="LttBoostParams"/> ja
    /// <see cref="LttVariantRule"/> kopeeritakse, tekst ja väärtustüübid (sh <see cref="JsonElement"/>-kloonid) jagatakse.</summary>
    private static T DeepCopy<T>(T source) where T : class, new()
    {
        var copy = new T();
        foreach (var p in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length > 0 || p.GetSetMethod() == null) continue;
            p.SetValue(copy, DeepValue(p.GetValue(source)));
        }
        return copy;
    }

    private static object? DeepValue(object? value)
    {
        switch (value)
        {
            case null: return null;
            case string or ValueType: return value;
            case LttBoostParams boost: return boost.Clone();
            case LttVariantRule rule: return rule.Clone();
            case LttKkSizeEntry kk: return kk.Clone();
            case LttPierceFallbackEntry pf: return pf.Clone();
        }
        var type = value.GetType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) && value is IList list)
        {
            var copy = (IList)Activator.CreateInstance(type, list.Count)!;
            foreach (var item in list) copy.Add(DeepValue(item));
            return copy;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>) && value is IDictionary dict)
        {
            var comparer = type.GetProperty(nameof(Dictionary<string, object>.Comparer))!.GetValue(value);
            var copy = (IDictionary)Activator.CreateInstance(type, comparer)!;
            foreach (DictionaryEntry e in dict) copy[e.Key] = DeepValue(e.Value);
            return copy;
        }
        // Tundmatu viitetüüp (uus omadus): jagatakse. CutTimeProfileTests kontrollib, et masina ja seadete koopias ühtegi
        // viidet ei jagata, nii et uus tüüp tuleb siia lisada.
        return value;
    }
}
