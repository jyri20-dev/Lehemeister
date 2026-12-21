using System.Text;

namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// Masinate loendi reeglid (Masinad leht: „Lisa masin”, „Eemalda masin”, salvestus): id tuletatakse nimest ja on kordumatu,
/// nimi ja Monitori kood on kordumatud (tõstutundetult), viimast masinat ei eemaldata, eemaldatud masina asemel valitakse
/// teine, kalkulatsiooni masinavalik ei jää kunagi tühjaks.
/// Ei sõltu WPF-ist ega failidest, et reeglid oleksid testitavad konsoolist.
/// </summary>
public static class MachineCatalog
{
    public const string FallbackId = "masin";

    /// <summary>Id nimest: väiketähed a–z ja numbrid, eesti tähed ladina tähtedeks (õ→o, ä→a, ö→o, ü→u, š→s, ž→z),
    /// muu → '_', korduvad ja äärmised '_' eemaldatakse ("Star12" → "star12", "Star 12" → "star_12", "Fiber-1" → "fiber_1",
    /// "Gaas" → "gaas", "Õhk & vesi" → "ohk_vesi"; tühi → "masin").</summary>
    public static string DeriveId(string? name)
    {
        var sb = new StringBuilder();
        bool lastUnderscore = true; // äärmine '_' jääb ära
        foreach (char raw in (name ?? string.Empty).Trim().ToLowerInvariant())
        {
            char c = raw switch
            {
                'õ' => 'o', 'ä' => 'a', 'ö' => 'o', 'ü' => 'u', 'š' => 's', 'ž' => 'z',
                'å' => 'a', 'é' => 'e', 'è' => 'e', 'ó' => 'o', 'ø' => 'o', 'æ' => 'a',
                _ => raw
            };
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                sb.Append(c);
                lastUnderscore = false;
            }
            else if (!lastUnderscore)
            {
                sb.Append('_');
                lastUnderscore = true;
            }
        }
        string id = sb.ToString().TrimEnd('_');
        return id.Length == 0 ? FallbackId : id;
    }

    /// <summary>Kordumatu id nimest: kui id on juba kasutusel, lisatakse _2, _3, … (tõstutundetult).</summary>
    public static string UniqueId(string? name, IEnumerable<string> existingIds)
    {
        var used = new HashSet<string>(existingIds.Select(i => i.Trim()), StringComparer.OrdinalIgnoreCase);
        string baseId = DeriveId(name);
        if (!used.Contains(baseId)) return baseId;
        for (int n = 2; ; n++)
        {
            string candidate = $"{baseId}_{n}";
            if (!used.Contains(candidate)) return candidate;
        }
    }

    /// <summary>Uue (või ümber nimetatud) masina kontroll: tühi nimi, sama nimi (tõstutundetult) mõnel olemasoleval masinal või
    /// sama Monitori kood – <paramref name="monitorCode"/> või tühja koodi korral nimest tuletatud kood – → veateade, muidu null.
    /// <paramref name="existing"/> = teised masinad (muudetavat ennast ei anta).</summary>
    public static string? ValidateNewName(string? name, IReadOnlyList<MachineConfig> existing, string? monitorCode = null)
        => NameError(name, existing) ?? MonitorCodeError(name, monitorCode, existing);

    /// <summary>Nime kontroll ilma Monitori koodita: tühi või olemasolev nimi (tõstutundetult) → veateade, muidu null.</summary>
    public static string? NameError(string? name, IReadOnlyList<MachineConfig> existing)
    {
        string n = (name ?? string.Empty).Trim();
        if (n.Length == 0) return "Masina nimi ei tohi olla tühi.";
        var clash = existing.FirstOrDefault(m => string.Equals(m.Name.Trim(), n, StringComparison.OrdinalIgnoreCase));
        if (clash != null) return $"Masin nimega „{clash.Name}” on juba olemas (id {clash.Id}).";
        return null;
    }

    /// <summary>Monitori operatsioonikood peab olema masinate vahel kordumatu (tõstutundetult), sest Monitori eksport kirjutab
    /// selle operatsioonireale: kood on <paramref name="monitorCode"/> või tühja korral nimest tuletatud
    /// (<see cref="MachineConfig.DefaultMonitorCode"/>; "Disc 1" ja "DISC-1" annavad mõlemad DISC1). Veateade nimetab masina,
    /// millel kood juba on; null = kordumatu.</summary>
    public static string? MonitorCodeError(string? name, string? monitorCode, IReadOnlyList<MachineConfig> existing)
    {
        bool derived = string.IsNullOrWhiteSpace(monitorCode);
        string code = derived ? MachineConfig.DefaultMonitorCode(name) : monitorCode!.Trim();
        if (code.Length == 0) return null;
        var clash = existing.FirstOrDefault(m => string.Equals(m.MonitorCodeOrDefault, code, StringComparison.OrdinalIgnoreCase));
        if (clash == null) return null;
        return derived
            ? $"Nimest tuletatud Monitori kood „{code}” on juba masinal „{clash.Name}” (id {clash.Id}) – vali teine nimi või anna oma Monitori kood."
            : $"Monitori kood „{code}” on juba masinal „{clash.Name}” (id {clash.Id}) – Monitori eksport vajab kordumatut koodi.";
    }

    /// <summary>Kalkulatsioonile antav loend: aktiivsed ja nähtavad masinad. Kui ühtegi sellist ei ole, esimene aktiivne (või
    /// esimene) masin, et masinavalik ei jääks tühjaks; tühi ainult siis, kui masinaid pole üldse.</summary>
    public static List<MachineConfig> ActiveMachines(IReadOnlyList<MachineConfig> machines)
    {
        var active = machines.Where(m => m.Enabled && m.Visible).ToList();
        if (active.Count > 0) return active;
        var fallback = machines.FirstOrDefault(m => m.Enabled) ?? machines.FirstOrDefault();
        return fallback == null ? new List<MachineConfig>() : new List<MachineConfig> { fallback };
    }

    /// <summary>Kalkulatsioonis valitud masina id: sama, kui see on loendis, muidu loendi esimene (tühi loend → tühi).</summary>
    public static string SelectedOrFirst(IReadOnlyList<MachineConfig> published, string? selectedId)
        => published.Any(m => m.Id == selectedId) ? selectedId! : published.FirstOrDefault()?.Id ?? string.Empty;

    /// <summary>Uus masin mallist: kõik seaded ja tundmatud võtmed (Raw) kopeeritakse mallilt, id tuletatakse nimest ja on
    /// kordumatu, Monitori kood tühjaks (= nimest), TruTopsi seos ja märkus mallilt ei tule. Ilma mallita tulevad
    /// mudeli vaikeväärtused. Nimi peab enne läbima <see cref="ValidateNewName"/>.</summary>
    public static MachineConfig CreateFromTemplate(string name, MachineConfig? template, IReadOnlyList<MachineConfig> existing)
    {
        string n = name.Trim();
        var m = new MachineConfig
        {
            Id = UniqueId(n, existing.Select(x => x.Id)),
            Name = n,
            Visible = true,
            Enabled = true,
            Notes = template == null ? "uus masin, kontrollida" : $"kopeeritud masinast {template.Name}, kontrollida",
        };
        if (template == null) return m;
        m.BedWidthMm = template.BedWidthMm;
        m.BedHeightMm = template.BedHeightMm;
        m.PowerKw = template.PowerKw;
        m.HourlyRate = template.HourlyRate;
        m.GasHourlyRate = template.GasHourlyRate;
        m.ConsumablesHourlyRate = template.ConsumablesHourlyRate;
        m.PierceTimeSec = template.PierceTimeSec;
        m.SetupTimeMin = template.SetupTimeMin;
        m.RapidSpeedMmMin = template.RapidSpeedMmMin;
        m.Vendor = template.Vendor;
        m.VendorFamily = template.VendorFamily;
        m.LttGroup = template.LttGroup;
        m.LttPowerW = template.LttPowerW;
        m.LttGas = template.LttGas;
        m.LttLensInch = template.LttLensInch;
        m.LttCornerAccelMs2 = template.LttCornerAccelMs2;
        m.LttContourOverheadS = template.LttContourOverheadS;
        m.LttEnabled = template.LttEnabled;
        m.LttCornerModel = template.LttCornerModel;
        m.LttCornerCycleS = template.LttCornerCycleS;
        m.LttLeadIn = template.LttLeadIn;
        m.LttOptionPcs = template.LttOptionPcs;
        // 2.7.16 boost-mudel: sügavkoopia, et uue masina muutmine ei muudaks malli.
        m.LttModel = template.LttModel;
        m.LttClassMode = template.LttClassMode;
        m.LttTableSource = template.LttTableSource;
        m.LttVariantRules = (template.LttVariantRules ?? new()).Where(r => r != null).Select(r => r.Clone()).ToList();
        m.LttBoost = (template.LttBoost ?? new LttBoostParams()).Clone();
        // Tundmatud võtmed (type, parameter_profile, …) mallilt; nime, koode ja TruTopsi seost ei kopeerita.
        foreach (var kv in template.Raw)
            if (!CopySkipped.Contains(kv.Key))
                m.Raw[kv.Key] = kv.Value;
        return m;
    }

    private static readonly HashSet<string> CopySkipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "name", "original_name", "monitor_code", "trutops_machine", "trutops_laser", "trutops_machine_id", "notes",
    };

    /// <summary>Miks masinat ei saa eemaldada (viimane masin, pole loendis), või null, kui saab.</summary>
    public static string? RemoveError(IReadOnlyList<MachineConfig> machines, MachineConfig? machine)
    {
        if (machine == null) return "Vali enne eemaldamist masin tabelist.";
        if (!machines.Contains(machine)) return $"Masin „{machine.Name}” ei ole loendis.";
        if (machines.Count <= 1) return "Viimast masinat ei saa eemaldada – kalkulatsioon vajab vähemalt ühte masinat.";
        return null;
    }

    /// <summary>Valitud masina id pärast eemaldamist: sama, kui eemaldati muu masin; muidu esimene aktiivne (või esimene) järelejäänu.</summary>
    public static string NextSelectedId(IReadOnlyList<MachineConfig> remaining, string removedId, string selectedId)
    {
        if (!string.Equals(removedId, selectedId, StringComparison.OrdinalIgnoreCase)
            && remaining.Any(m => string.Equals(m.Id, selectedId, StringComparison.OrdinalIgnoreCase)))
            return selectedId;
        var next = remaining.FirstOrDefault(m => m.Enabled && m.Visible) ?? remaining.FirstOrDefault();
        return next?.Id ?? string.Empty;
    }
}
