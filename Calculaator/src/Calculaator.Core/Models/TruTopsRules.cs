using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// TruTops Calculate'i reeglistikud (TcRegelwerk) LTT ridade kaupa: fail ConfigData/trutops_rules.json, mille genereerib
/// tools/trutops_rules_export.py TruTopsi andmebaasi PSV-ekspordist (TRUMPFi andmed → fail on .gitignore'is; testides
/// sünteetiline fikstuur). Võtmed: <see cref="Rules"/> reeglistiku id → reegel, <see cref="LttRules"/> LTT rea id
/// (TcLaserTechnoTab.m_id = loikeparameetrid.rpt m_id) → reeglistike id-d, <see cref="Machines"/> TruTopsi masina id →
/// dünaamika (TcLaserbereich, TcNCZyklus). Puuduv fail = null → LttCutTimeModel kasutab varureeglit 5×t / 15×t.
/// </summary>
public sealed class TruTopsRules
{
    public int Schema { get; set; } = 1;
    public TruTopsRulesSource Source { get; set; } = new();
    public Dictionary<int, LttRule> Rules { get; set; } = new();
    public Dictionary<int, int[]> LttRules { get; set; } = new();
    /// <summary>LTT rea nimi (TcLaserTechnoTab.m_bezeichnung) ekspordi hetkel: kaitse selle vastu, et fail on eksporditud teise
    /// LTT tabeli id-dega (Jüri uus .rpt) – rakendus võrdleb laaditud tabeli rea nimega. Puudumisel ei kontrollita.</summary>
    public Dictionary<int, string> LttNames { get; set; } = new();
    public Dictionary<int, TruTopsMachineDynamics> Machines { get; set; } = new();

    [JsonIgnore] public int RuleCount => Rules.Count;
    [JsonIgnore] public int LinkCount => LttRules.Values.Sum(v => v.Length);

    /// <summary>LTT rea reeglistikud faili järjekorras (tundmatud id-d jäetakse vahele); tühi, kui real reeglistikku pole.</summary>
    public IReadOnlyList<LttRule> RulesForLtt(int lttRowId)
    {
        if (!LttRules.TryGetValue(lttRowId, out var ids) || ids == null) return Array.Empty<LttRule>();
        var list = new List<LttRule>(ids.Length);
        foreach (var id in ids)
            if (Rules.TryGetValue(id, out var r)) list.Add(r);
        return list;
    }

    /// <summary>Pärast laadimist: reegli Id võtmest (failis on id ainult võtmena), tühjad loendid tühjaks.</summary>
    public void Normalize()
    {
        Rules ??= new();
        LttRules ??= new();
        Machines ??= new();
        LttNames ??= new();
        Source ??= new();
        foreach (var (id, r) in Rules) if (r != null && r.Id == 0) r.Id = id;
        foreach (var k in LttRules.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList()) LttRules[k] = Array.Empty<int>();
    }

    /// <summary>
    /// Reeglistiku valik LTT reale, kui neid on mitu (1…6): eelistatakse masina PierceLine'iga (<paramref name="optionPcs"/>)
    /// sama optionPCS-iga varianti, nende seast „1P”/„1” („PierceLine: standaard”), siis „5P”/„5”, muidu väikseima id-ga.
    /// TcMaterialTechnoSettings materjalierandit ei rakendata. null, kui real reeglistikku pole.
    /// </summary>
    public LttRule? Select(int lttRowId, bool optionPcs = true)
    {
        var candidates = RulesForLtt(lttRowId);
        if (candidates.Count == 0) return null;
        return candidates
            .OrderByDescending(r => r.OptionPcs == optionPcs)
            .ThenBy(r => VariantRank(r.Variant))
            .ThenBy(r => r.Id)
            .First();
    }

    /// <summary>„1P” / „1” = 0, „5P” / „5” = 1, muu = 2.</summary>
    public static int VariantRank(string? variant)
    {
        var v = (variant ?? string.Empty).Trim().ToUpperInvariant();
        return v is "1P" or "1" ? 0 : v is "5P" or "5" ? 1 : 2;
    }

    /// <summary>LTT rea nimi laaditud tabelis peab võrduma ekspordiaegse nimega (<see cref="LttNames"/>) – muidu on fail
    /// eksporditud teise LTT tabeli id-dega ja seos id järgi võib olla vale. Nimi failis või tabelis puudub → ei kontrollita.</summary>
    public bool LttNameMatches(int lttRowId, string? lttRowName)
    {
        if (!LttNames.TryGetValue(lttRowId, out var expected) || string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(lttRowName))
            return true;
        return string.Equals(expected.Trim(), lttRowName.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Faili päritolu (ekspordi aeg, andmebaas, filtreeritud grupid); kirjeldav.</summary>
public sealed class TruTopsRulesSource
{
    public string ExportedAt { get; set; } = string.Empty;
    public string Database { get; set; } = string.Empty;
    public string[] Groups { get; set; } = Array.Empty<string>();
    public int LttRowCount { get; set; }
    public string Note { get; set; } = string.Empty;
}

/// <summary>Üks TcRegelwerk rida (reeglistik). Pindalapiirid cm², pealesõit mm.</summary>
public sealed class LttRule
{
    public int Id { get; set; }
    /// <summary>TcRegelwerk.m_bezeichnung, nt „AL020MD0-N2S0-30-2:TC30-DK-0-99999-0-99999-12-ALMG3:1P”.</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>Variant nime lõpust: 1P, 4P, 5P, 7P, 8P, 5C, 1, 4, 5, 6P … (P = PierceLine).</summary>
    public string Variant { get; set; } = string.Empty;
    /// <summary>Kontuuri minimaalne pindala cm², et kontuur oleks GK / MK / KK (m_flaeche_min_*).</summary>
    public double AreaMinGkCm2 { get; set; }
    public double AreaMinMkCm2 { get; set; }
    public double AreaMinKkCm2 { get; set; }
    /// <summary>Pealesõidu pikkus mm klassiti (m_anfahrWeg_*).</summary>
    public double AnfahrWegGk { get; set; }
    public double AnfahrWegMk { get; set; }
    public double AnfahrWegKk { get; set; }
    /// <summary>Pealesõit vähendatud ettenihkega m_schnVorschubRed_* (m_anfahrRed_*).</summary>
    public bool AnfahrRedGk { get; set; }
    public bool AnfahrRedMk { get; set; }
    public bool AnfahrRedKk { get; set; }
    /// <summary>PierceLine (PCS) torkesensor → torkeaeg m_einstTPCS*; 0 → m_einstTNorm/TRed (m_optionPCS).</summary>
    public bool OptionPcs { get; set; } = true;
    /// <summary>Torge klassiti lubatud (m_einstechen_*).</summary>
    public bool EinstechenGk { get; set; } = true;
    public bool EinstechenMk { get; set; } = true;
    public bool EinstechenKk { get; set; } = true;
    /// <summary>Torke viis klassiti (m_einstechart_*; tõlgendus lahtine, aega ei mõjuta).</summary>
    public int EinstechartGk { get; set; }
    public int EinstechartMk { get; set; }
    public int EinstechartKk { get; set; }
    /// <summary>SprintLas lõikamisel (m_schnSprintLas).</summary>
    public bool SprintLasCut { get; set; }
    /// <summary>Eellõige klassiti (m_vorschnitt_*), pikkus mm ja kiirus (m_vorschnittLaenge/-Geschw); aega ei mõjuta.</summary>
    public bool VorschnittGk { get; set; }
    public bool VorschnittMk { get; set; }
    public bool VorschnittKk { get; set; }
    public double VorschnittLaengeMm { get; set; }
    public double VorschnittGeschw { get; set; }
    /// <summary>Aurustamise viis (m_abdampfArt: 0 = ei, 1 = kontuur, 2 = punkt); aega ei mõjuta.</summary>
    public int AbdampfArt { get; set; }

    /// <summary>Nt „3994 1P”.</summary>
    [JsonIgnore] public string Label => Variant.Length > 0 ? $"{Id} {Variant}" : Id.ToString();
}

/// <summary>TruTopsi masina dünaamika (TcLaserbereich X-telg; TcNCZyklus tsükliajad).</summary>
public sealed class TruTopsMachineDynamics
{
    public double VmaxMs { get; set; }
    public double AccelMs2 { get; set; }
    public double JerkMs3 { get; set; }
    /// <summary>NC-tsüklite 0,09…0,12 s klassi väikseim aeg (nurga püsikulu kandidaat); 0 = tsükleid pole (nt 99001).</summary>
    public double NcCycle01ClassS { get; set; }
    /// <summary>Tsükli id → aeg s (uusim kontrolleriversioon).</summary>
    public Dictionary<int, double> NcCyclesS { get; set; } = new();
}
