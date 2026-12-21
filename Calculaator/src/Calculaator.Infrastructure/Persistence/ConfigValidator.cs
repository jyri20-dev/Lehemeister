using System.IO;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// Valideerib kõik ConfigData JSON failid käivitamisel.
/// Tuvastab: vigane JSON, puuduvad kohustuslikud väljad, väärtused väljaspool
/// oodatavat vahemikku.  Tagastab kõigi vigade loendi (tühi = OK).
///
/// Kasutamine:
///   var errors = await ConfigValidator.ValidateAllAsync(configDir);
///   if (errors.Count > 0) // näita hoiatust kasutajale
/// </summary>
public static class ConfigValidator
{
    // ── Avalik API ───────────────────────────────────────────────────────

    public static async Task<List<ValidationIssue>> ValidateAllAsync(
        string configDir,
        CancellationToken ct = default)
    {
        var issues = new List<ValidationIssue>();

        await ValidateJsonParseable(configDir, "settings.json",         issues, ct);
        await ValidateJsonParseable(configDir, "sheet_formats.json",    issues, ct);
        await ValidateJsonParseable(configDir, "nesting_profiles.json", issues, ct);
        await ValidateJsonParseable(configDir, "part_operations.json",  issues, ct);

        await ValidateMachinesAsync(configDir, issues, ct);
        await ValidateMaterialsAsync(configDir, issues, ct);
        await ValidateTechnologiesAsync(configDir, issues, ct);
        await ValidateSettingsRangesAsync(configDir, issues, ct);

        return issues;
    }

    /// <summary>machines.json sisu (import ja käivitus): range kontroll – juur peab olema massiiv, iga element objekt, vähemalt
    /// üks masin, igal masinal mittetühi tekst-id ja -nimi (tühikud äärtes = hoiatus, laadimisel eemaldatakse), id-d kordumatud
    /// (tõstutundetult), vähemalt üks masin korraga aktiivne ja nähtav; tuntud arvuväljad peavad olema JSON-arvud ja tõeväärtused
    /// true/false (tekst „100,5” või „true” = viga, sest leebe laadija loeks vaikeväärtuse); lisaks vahemikukontrollid.
    /// Vigane JSON annab ühe Error-kirje. Error = importi ei tohi teha, Warning = hoiatus.</summary>
    public static List<ValidationIssue> ValidateMachinesJson(string json)
    {
        var issues = new List<ValidationIssue>();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { issues.Add(ParseError("machines.json", ex)); return issues; }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                issues.Add(new ValidationIssue(Severity.Error, "machines.json", "Juur peab olema masinate massiiv [ {…}, {…} ]"));
                return issues;
            }
            var machines = doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
            if (machines.Count == 0)
                issues.Add(new ValidationIssue(Severity.Error, "machines.json", "Failis ei ole ühtegi masinat"));
            var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < machines.Count; i++)
            {
                var src = $"machines.json[{i}]";
                if (machines[i].ValueKind != JsonValueKind.Object)
                {
                    issues.Add(new ValidationIssue(Severity.Error, src, "Masina kirje peab olema objekt { \"id\": …, \"name\": … }"));
                    continue;
                }
                if (machines[i].TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    && idEl.GetString() is { } id && id.Trim().Length > 0)
                {
                    if (id != id.Trim())
                        issues.Add(new ValidationIssue(Severity.Warning, src, $"Masina id \"{id}\" on äärmiste tühikutega – laadimisel ja salvestusel kasutatakse \"{id.Trim()}\""));
                    if (ids.TryGetValue(id.Trim(), out var first))
                        issues.Add(new ValidationIssue(Severity.Error, src, $"Masina id \"{id.Trim()}\" kordub (esimene machines.json[{first}])"));
                    else
                        ids[id.Trim()] = i;
                }
            }
            // Kalkulatsioon näitab ainult aktiivseid ja nähtavaid masinaid: ilma ühegi sellise masinata jääks masinavalik tühjaks.
            if (machines.Count > 0 && !machines.Any(m => m.ValueKind == JsonValueKind.Object && !IsFalse(m, "enabled") && !IsFalse(m, "visible")))
                issues.Add(new ValidationIssue(Severity.Error, "machines.json",
                    "Ühtegi masinat ei ole korraga aktiivne (enabled) ja nähtav (visible) – kalkulatsioonil poleks masinat valida"));
            ValidateMachineEntries(machines, issues);
        }
        return issues;
    }

    /// <summary>Kas võti on antud ja tähendab laadijale (SettingsRepository.B) false: false, "false" või 0. Puuduv võti = true.</summary>
    private static bool IsFalse(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return false;
        return v.ValueKind switch
        {
            JsonValueKind.False => true,
            JsonValueKind.String => bool.TryParse(v.GetString(), out var b) && !b,
            JsonValueKind.Number => v.TryGetInt32(out var n) && n == 0,
            _ => false,
        };
    }

    /// <summary>machines.json fail kaustast: samad kontrollid nagu impordil (<see cref="ValidateMachinesJson"/>). Käivitusel
    /// laeb <c>SettingsRepository.LoadMachinesAsync</c> vana faili leebelt (tekst-arv → vaikeväärtus), seetõttu näitab
    /// MainWindow siit tulnud vead kasutajale ja logisse – viga ei jää vaikseks.</summary>
    public static async Task<List<ValidationIssue>> ValidateMachinesFileAsync(string configDir, CancellationToken ct = default)
    {
        var path = Path.Combine(configDir, "machines.json");
        if (!File.Exists(path)) return new List<ValidationIssue> { Missing("machines.json") };
        return ValidateMachinesJson(await File.ReadAllTextAsync(path, ct));
    }

    /// <summary>settings.json sisu (import): juur peab olema objekt; samad vahemikukontrollid nagu käivitamisel.</summary>
    public static List<ValidationIssue> ValidateSettingsJson(string json)
    {
        var issues = new List<ValidationIssue>();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { issues.Add(ParseError("settings.json", ex)); return issues; }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                issues.Add(new ValidationIssue(Severity.Error, "settings.json", "Juur peab olema seadete objekt { \"theme\": …, … }"));
                return issues;
            }
            ValidateSettingsRanges(doc.RootElement, issues);
        }
        return issues;
    }

    // ── Machines ─────────────────────────────────────────────────────────

    private static async Task ValidateMachinesAsync(
        string dir, List<ValidationIssue> issues, CancellationToken ct)
        => issues.AddRange(await ValidateMachinesFileAsync(dir, ct));

    /// <summary>Tuntud arvuvõtmed, mida SettingsRepository.LoadMachinesAsync loeb (pierce_time, setup_time, rapid_mm_min on
    /// failis kasutatavad nimed; *_min/*_sec/rapid_speed_mm_min vanad varunimed).</summary>
    private static readonly string[] NumberKeys =
    {
        "power_kw", "hourly_rate", "pierce_time", "setup_time", "bed_width_mm", "bed_height_mm", "rapid_mm_min",
        "rapid_speed_mm_min", "gas_hourly_rate", "consumables_hourly_rate", "ltt_power_w", "ltt_corner_accel",
        "ltt_contour_overhead_s", "setup_time_min", "pierce_time_sec", "activity_factor", "ltt_time_correction_pct", "time_multiplier", "ltt_corner_cycle_s",
        "handling_sheet_load_min", "handling_sheet_unload_min", "handling_table_clean_min", "handling_pallet_change_min", "handling_per_part_s",
    };
    /// <summary>Arv või null (null = automaatne / teadmata).</summary>
    private static readonly string[] NullableNumberKeys = { "ltt_lens", "trutops_machine_id" };
    private static readonly string[] BoolKeys = { "enabled", "visible", "twinline", "ltt_enabled", "ltt_lead_in", "ltt_option_pcs" };

    private static void ValidateMachineEntries(List<JsonElement> machines, List<ValidationIssue> issues)
    {
        for (int i = 0; i < machines.Count; i++)
        {
            var m = machines[i];
            if (m.ValueKind != JsonValueKind.Object) continue;
            var src = $"machines.json[{i}]";
            RequireString(m, "id",   src, issues);
            RequireString(m, "name", src, issues);
            CheckMonitorCode(m, src, issues);
            CheckCornerModel(m, src, issues);
            CheckValueKinds(m, src, issues);
            // 2.7.16 boost-mudel: tundmatu ltt_model / ltt_class_mode / ltt_table_source = hoiatus (kasutatakse vaikeväärtust);
            // ltt_boost vahemikust väljas või vale tüüp = viga; ltt_variant_rules vigane regex või min_mm > max_mm = viga.
            CheckLttEnums(m, src, issues);
            CheckLttBoost(m, src, issues);
            CheckLttVariantRules(m, src, issues);
            CheckPositive(m, "power_kw",         src, issues);
            CheckPositive(m, "hourly_rate",       src, issues);
            // Vahemikud võtmetel, mida laadija tegelikult loeb, ja vanadel varunimedel.
            CheckRange(m, "setup_time",           0, 480,    src, issues);
            CheckRange(m, "setup_time_min",       0, 480,    src, issues);
            CheckRange(m, "pierce_time",          0, 30,     src, issues);
            CheckRange(m, "pierce_time_sec",      0, 30,     src, issues);
            CheckRange(m, "rapid_mm_min",         0, 200000, src, issues);
            CheckRange(m, "rapid_speed_mm_min",   0, 200000, src, issues);
            // TruTops Calculate: aktiivsusfaktor on protsent 0…100; LTT aja korrektsioon 100 = TruTopsi aeg, mõistlik vahemik 10…300 %.
            CheckRange(m, "activity_factor",       0, 100,    src, issues);
            CheckRange(m, "ltt_time_correction_pct", 10, 300, src, issues);
            // Jüri 28.10: aja kordaja kõigile aegadele, 1,00 = muutmata; lubatud 0,2…5,0.
            CheckRange(m, "time_multiplier", MachineConfig.TimeMultiplierMin, MachineConfig.TimeMultiplierMax, src, issues);
            // Inimfaktor: käsitsemisajad peavad olema ≥ 0 (negatiivne = viga); üle 120 min lehe kohta (7200 s tüki kohta)
            // on ilmselt sisestusviga → hoiatus.
            CheckHandling(m, "handling_sheet_load_min",    120,  src, issues);
            CheckHandling(m, "handling_sheet_unload_min",  120,  src, issues);
            CheckHandling(m, "handling_table_clean_min",   120,  src, issues);
            CheckHandling(m, "handling_pallet_change_min", 120,  src, issues);
            CheckHandling(m, "handling_per_part_s",        7200, src, issues);
        }
    }

    /// <summary>Tuntud võtmete JSON-tüüp: arvuväli peab olema arv (mitte "100,5" – leebe laadija loeks 0), tõeväärtus
    /// true/false (mitte "true"). Viga nimetab võtme ja masina id.</summary>
    private static void CheckValueKinds(JsonElement m, string src, List<ValidationIssue> issues)
    {
        string id = m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? (idEl.GetString() ?? "").Trim() : "?";
        foreach (var key in NumberKeys)
            if (m.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Number)
                issues.Add(new ValidationIssue(Severity.Error, src,
                    $"Masin \"{id}\": '{key}' = {Raw(v)} peab olema arv ilma jutumärkideta, punktiga (nt 100.5)"));
        foreach (var key in NullableNumberKeys)
            if (m.TryGetProperty(key, out var v) && v.ValueKind is not (JsonValueKind.Number or JsonValueKind.Null))
                issues.Add(new ValidationIssue(Severity.Error, src,
                    $"Masin \"{id}\": '{key}' = {Raw(v)} peab olema arv ilma jutumärkideta või null"));
        foreach (var key in BoolKeys)
            if (m.TryGetProperty(key, out var v) && v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                issues.Add(new ValidationIssue(Severity.Error, src,
                    $"Masin \"{id}\": '{key}' = {Raw(v)} peab olema tõeväärtus true või false ilma jutumärkideta"));
    }

    /// <summary>"ltt_model" (calculate/boost), "ltt_class_mode" (rules_area/size), "ltt_table_source" (rpt/lst) on valikulised;
    /// tundmatu väärtus või vale tüüp → hoiatus ja koodi vaikeväärtus (nagu <see cref="CheckCornerModel"/>).</summary>
    private static void CheckLttEnums(JsonElement el, string src, List<ValidationIssue> issues)
    {
        string modelRaw = el.TryGetProperty("ltt_model", out var mv) && mv.ValueKind == JsonValueKind.String ? mv.GetString() ?? "" : "";
        string model = LttModels.Normalize(modelRaw);
        void Check(string key, Func<string?, bool> known, string allowed, string fallback)
        {
            if (!el.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null) return;
            string? s = v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
            if (s == null || !known(s))
                issues.Add(new ValidationIssue(Severity.Warning, src, $"'{key}' = {Raw(v)} ei ole {allowed} — kasutatakse \"{fallback}\""));
        }
        Check("ltt_model", LttModels.IsKnown, "\"calculate\" ega \"boost\"", LttModels.Calculate);
        Check("ltt_class_mode", LttClassModes.IsKnown, "\"rules_area\" ega \"size\"", LttClassModes.DefaultFor(model));
        Check("ltt_table_source", LttTableSources.IsKnown, "\"rpt\" ega \"lst\"", LttTableSources.Rpt);
    }

    /// <summary>"ltt_boost" (valikuline objekt): iga arvuväli peab olema JSON-arv vahemikus
    /// <see cref="LttBoostParams.NumberRanges"/> (väljas = viga, sest laadija lõikaks väärtuse vahemiku servale);
    /// kk_size_table [{material, min_mm, max_mm, k 0–10}], pierce_fallback [{gas, min_mm, max_mm, s 0–60}] (min ≤ max),
    /// row_accel_materials tekstide massiiv. Tundmatu võti = hoiatus (kirjaviga?).</summary>
    private static void CheckLttBoost(JsonElement m, string src, List<ValidationIssue> issues)
    {
        if (!m.TryGetProperty("ltt_boost", out var b) || b.ValueKind == JsonValueKind.Null) return;
        string id = m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? (idEl.GetString() ?? "").Trim() : "?";
        if (b.ValueKind != JsonValueKind.Object)
        {
            issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": 'ltt_boost' = {Raw(b)} peab olema objekt {{ \"corner_accel\": …, … }}"));
            return;
        }
        foreach (var (key, min, max, _) in LttBoostParams.NumberRanges)
        {
            if (!b.TryGetProperty(key, out var v)) continue;
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var d))
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": 'ltt_boost.{key}' = {Raw(v)} peab olema arv ilma jutumärkideta, punktiga"));
            else if (d < min || d > max)
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": 'ltt_boost.{key}' = {d.ToString(System.Globalization.CultureInfo.InvariantCulture)} on väljaspool lubatud vahemikku ({min.ToString(System.Globalization.CultureInfo.InvariantCulture)}–{max.ToString(System.Globalization.CultureInfo.InvariantCulture)})"));
        }
        foreach (var p in b.EnumerateObject())
            if (!LttBoostParams.Keys.Contains(p.Name))
                issues.Add(new ValidationIssue(Severity.Warning, src, $"Masin \"{id}\": 'ltt_boost.{p.Name}' on tundmatu võti — ei kasutata"));
        CheckLttRangeTable(b, "kk_size_table", "material", "k", LttBoostParams.KkTableMin, LttBoostParams.KkTableMax, id, src, issues);
        CheckLttRangeTable(b, "pierce_fallback", "gas", "s", LttBoostParams.PierceFallbackMin, LttBoostParams.PierceFallbackMax, id, src, issues);
        if (b.TryGetProperty("row_accel_materials", out var ra) && ra.ValueKind != JsonValueKind.Null
            && (ra.ValueKind != JsonValueKind.Array || ra.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String)))
            issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": 'ltt_boost.row_accel_materials' = {Raw(ra)} peab olema LTT materjalide massiiv, nt [\"AlMg3\"]"));
    }

    /// <summary>ltt_boost tabel [{&lt;textKey&gt;, min_mm, max_mm, &lt;valueKey&gt;}]: massiiv objektidest, arvud arvudena, väärtus vahemikus,
    /// min_mm ≤ max_mm; iga rikkumine = viga.</summary>
    private static void CheckLttRangeTable(JsonElement b, string key, string textKey, string valueKey, double min, double max, string id, string src, List<ValidationIssue> issues)
    {
        if (!b.TryGetProperty(key, out var arr) || arr.ValueKind == JsonValueKind.Null) return;
        if (arr.ValueKind != JsonValueKind.Array)
        {
            issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": 'ltt_boost.{key}' = {Raw(arr)} peab olema massiiv"));
            return;
        }
        int i = 0;
        foreach (var e in arr.EnumerateArray())
        {
            string at = $"ltt_boost.{key}[{i++}]";
            if (e.ValueKind != JsonValueKind.Object)
            {
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}' peab olema objekt {{ \"{textKey}\": …, \"min_mm\": …, \"max_mm\": …, \"{valueKey}\": … }}"));
                continue;
            }
            if (e.TryGetProperty(textKey, out var tv) && tv.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}.{textKey}' = {Raw(tv)} peab olema tekst"));
            double? lo = null, hi = null;
            foreach (var nk in new[] { "min_mm", "max_mm", valueKey })
            {
                if (!e.TryGetProperty(nk, out var nv)) continue;
                if (nv.ValueKind != JsonValueKind.Number || !nv.TryGetDouble(out var d))
                {
                    issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}.{nk}' = {Raw(nv)} peab olema arv"));
                    continue;
                }
                if (nk == "min_mm") lo = d;
                else if (nk == "max_mm") hi = d;
                else if (d < min || d > max)
                    issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}.{nk}' = {d.ToString(System.Globalization.CultureInfo.InvariantCulture)} on väljaspool lubatud vahemikku ({min.ToString(System.Globalization.CultureInfo.InvariantCulture)}–{max.ToString(System.Globalization.CultureInfo.InvariantCulture)})"));
            }
            if (lo is { } l && hi is { } h && l > h)
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}' min_mm {l.ToString(System.Globalization.CultureInfo.InvariantCulture)} > max_mm {h.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        }
    }

    /// <summary>"ltt_variant_rules" (valikuline massiiv): iga kirje objekt; "match" kehtiv regex (tõstutundetu, vigane = viga,
    /// sest reegel jäetaks arvutusest vaikselt välja); "gas" tekst; "min_mm"/"max_mm"/"score" arvud; min_mm ≤ max_mm.</summary>
    private static void CheckLttVariantRules(JsonElement m, string src, List<ValidationIssue> issues)
    {
        if (!m.TryGetProperty("ltt_variant_rules", out var arr) || arr.ValueKind == JsonValueKind.Null) return;
        string id = m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? (idEl.GetString() ?? "").Trim() : "?";
        if (arr.ValueKind != JsonValueKind.Array)
        {
            issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": 'ltt_variant_rules' = {Raw(arr)} peab olema massiiv [ {{ \"match\": …, \"score\": … }} ]"));
            return;
        }
        int i = 0;
        foreach (var r in arr.EnumerateArray())
        {
            string at = $"ltt_variant_rules[{i++}]";
            if (r.ValueKind != JsonValueKind.Object)
            {
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}' peab olema objekt {{ \"match\": …, \"score\": … }}"));
                continue;
            }
            if (!r.TryGetProperty("match", out var mv) || mv.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(mv.GetString()))
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}.match' peab olema mittetühi regex-tekst"));
            else if (LttVariantRule.TryRegex(mv.GetString()) == null)
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}.match' = {Raw(mv)} ei ole kehtiv regulaaravaldis"));
            foreach (var tk in new[] { "gas", "note" })
                if (r.TryGetProperty(tk, out var tv) && tv.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                    issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}.{tk}' = {Raw(tv)} peab olema tekst"));
            double? lo = null, hi = null;
            foreach (var nk in new[] { "min_mm", "max_mm", "score" })
            {
                if (!r.TryGetProperty(nk, out var nv)) continue;
                if (nv.ValueKind != JsonValueKind.Number || !nv.TryGetDouble(out var d))
                {
                    issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}.{nk}' = {Raw(nv)} peab olema arv"));
                    continue;
                }
                if (nk == "min_mm") lo = d; else if (nk == "max_mm") hi = d;
            }
            if (lo is { } l && hi is { } h && l > h)
                issues.Add(new ValidationIssue(Severity.Error, src, $"Masin \"{id}\": '{at}' min_mm {l.ToString(System.Globalization.CultureInfo.InvariantCulture)} > max_mm {h.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        }
    }

    private static string Raw(JsonElement v)
    {
        string raw = v.GetRawText();
        return raw.Length > 40 ? raw[..40] + "…" : raw;
    }

    // ── Materials ────────────────────────────────────────────────────────

    private static async Task ValidateMaterialsAsync(
        string dir, List<ValidationIssue> issues, CancellationToken ct)
    {
        var path = Path.Combine(dir, "materials.json");
        if (!File.Exists(path)) { issues.Add(Missing("materials.json")); return; }

        JsonDocument doc;
        try
        {
            await using var stream = File.OpenRead(path);
            doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }
        catch (JsonException ex)
        {
            issues.Add(ParseError("materials.json", ex)); return;
        }

        // Toetab nii massiivi kui ka {group: [...]} formaati
        var entries = new List<JsonElement>();
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in doc.RootElement.EnumerateArray()) entries.Add(e);
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var group in doc.RootElement.EnumerateObject())
                if (group.Value.ValueKind == JsonValueKind.Array)
                    foreach (var e in group.Value.EnumerateArray()) entries.Add(e);
        }

        int counted = 0;
        foreach (var m in entries)
        {
            var src = $"materials.json[{counted++}]";
            CheckRange(m, "thickness_mm",  0.1, 200, src, issues);
            CheckRange(m, "density",       0.1, 25,  src, issues);
        }
    }

    // ── Technologies ─────────────────────────────────────────────────────

    private static async Task ValidateTechnologiesAsync(
        string dir, List<ValidationIssue> issues, CancellationToken ct)
    {
        var path = Path.Combine(dir, "technologies.json");
        if (!File.Exists(path)) { issues.Add(Missing("technologies.json")); return; }

        List<JsonElement> rules;
        try { rules = await ParseArrayAsync(path, ct); }
        catch (JsonException ex) { issues.Add(ParseError("technologies.json", ex)); return; }

        for (int i = 0; i < rules.Count; i++)
        {
            var r = rules[i];
            var src = $"technologies.json[{i}]";

            RequireString(r, "id", src, issues);

            var thkMin = GetDouble(r, "thickness_min_mm");
            var thkMax = GetDouble(r, "thickness_max_mm");

            if (thkMin.HasValue && thkMin < 0)
                issues.Add(Range(src, "thickness_min_mm", thkMin.Value, ">= 0"));

            if (thkMin.HasValue && thkMax.HasValue && thkMax < thkMin)
                issues.Add(new ValidationIssue(Severity.Warning, src,
                    $"thickness_max_mm ({thkMax}) < thickness_min_mm ({thkMin}) — reegel ei rakendu kunagi"));

            if (GetDouble(r, "cut_speed_mm_min") is { } spd and (< 50 or > 100_000))
                issues.Add(Range(src, "cut_speed_mm_min", spd, "50–100 000"));

            if (GetDouble(r, "pierce_time_sec") is { } pt and (< 0 or > 60))
                issues.Add(Range(src, "pierce_time_sec", pt, "0–60"));

            if (GetDouble(r, "kerf_mm") is { } kerf and (< 0 or > 5))
                issues.Add(Range(src, "kerf_mm", kerf, "0–5"));

            if (GetDouble(r, "lead_in_mm") is { } li and (< 0 or > 50))
                issues.Add(Range(src, "lead_in_mm", li, "0–50"));
        }
    }

    // ── Settings range checks ─────────────────────────────────────────────

    private static async Task ValidateSettingsRangesAsync(
        string dir, List<ValidationIssue> issues, CancellationToken ct)
    {
        var path = Path.Combine(dir, "settings.json");
        if (!File.Exists(path)) return;

        JsonDocument doc;
        try
        {
            await using var stream = File.OpenRead(path);
            doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }
        catch (JsonException ex) { issues.Add(ParseError("settings.json", ex)); return; }

        ValidateSettingsRanges(doc.RootElement, issues);
    }

    private static void ValidateSettingsRanges(JsonElement r, List<ValidationIssue> issues)
    {
        const string src = "settings.json";

        CheckRange(r, "overhead_pct",       0, 200, src, issues);
        CheckRange(r, "margin_pct",         0, 500, src, issues);
        CheckRange(r, "remnant_cost_factor", 0, 1,  src, issues);
        CheckRange(r, "min_part_spacing",   0, 100, src, issues);
        CheckRange(r, "twinline_beam_mm",   0, 2,   src, issues);
        CheckRange(r, "nest_min_remnant_mm", 0, 5000, src, issues);   // kiri v2: jäägi miinimum laius
        CheckRange(r, "edge_margin_thin",   0, 100, src, issues);
        CheckRange(r, "edge_margin_thick",  0, 100, src, issues);
        CheckRange(r, "operator_hourly_rate", 0, 1000, src, issues);
        CheckCutTimeSettings(r, issues);
        CheckPerformanceSettings(r, issues);
    }

    /// <summary>2.7.17 jõudluse seaded (<c>perf_*</c>, piirid <see cref="PerformanceSettings"/>-ist): režiimid lubatud loendist
    /// (tõstutundetu), arvud täisarvud oma vahemikus (<c>perf_log_heartbeat_s</c>: 0 = väljas või 5–600). Kõik on hoiatused: leebe
    /// laadija ja <see cref="PerformanceSettings"/> kasutavad vigase väärtuse asemel vaikeväärtust või lähimat lubatud väärtust,
    /// import ei keeldu. Puuduv võti või null = koodi vaikeväärtus, hoiatust pole.</summary>
    private static void CheckPerformanceSettings(JsonElement r, List<ValidationIssue> issues)
    {
        const string src = "settings.json";
        if (r.ValueKind != JsonValueKind.Object) return;

        void Mode(string key, IReadOnlyList<string> allowed, string fallback)
        {
            if (!r.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null) return;
            string? text = v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
            if (text == null || !allowed.Any(a => string.Equals(a, text, StringComparison.OrdinalIgnoreCase)))
                issues.Add(new ValidationIssue(Severity.Warning, src,
                    $"'{key}' = {Raw(v)} ei ole lubatud väärtus (lubatud: {string.Join(", ", allowed)}) — kasutatakse \"{fallback}\""));
        }

        void Whole(string key, int min, int max, string expected, bool zeroAllowed = false)
        {
            if (!r.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null) return;
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out double d) || d != Math.Floor(d))
            {
                issues.Add(new ValidationIssue(Severity.Warning, src, $"'{key}' = {Raw(v)} peab olema täisarv ({expected})"));
                return;
            }
            if (zeroAllowed && d == 0) return;
            if (d < min || d > max)
                issues.Add(new ValidationIssue(Severity.Warning, src,
                    $"'{key}' = {Raw(v)} on väljaspool oodatavat vahemikku ({expected}) — kasutatakse lähimat lubatud väärtust"));
        }

        Whole(PerformanceSettings.KeyAppMemoryGb,PerformanceSettings.AppMemoryGbMin,PerformanceSettings.AppMemoryGbMax,"0–256 GB (0 = fikseeritud piirita)");
        Mode(PerformanceSettings.KeyNestMemoryMode, PerformanceSettings.MemoryModes, PerformanceSettings.MemoryAuto);
        Whole(PerformanceSettings.KeyNestMemoryPct, PerformanceSettings.MemoryPctMin, PerformanceSettings.MemoryPctMax,
            $"{PerformanceSettings.MemoryPctMin}–{PerformanceSettings.MemoryPctMax}");
        Whole(PerformanceSettings.KeyNestMemoryMb, PerformanceSettings.MemoryMbMin, PerformanceSettings.MemoryMbMax,
            $"{PerformanceSettings.MemoryMbMin}–{PerformanceSettings.MemoryMbMax}");
        Mode(PerformanceSettings.KeyNestCpuMode, PerformanceSettings.CpuModes, PerformanceSettings.CpuAuto);
        Whole(PerformanceSettings.KeyNestCpuCount, PerformanceSettings.CpuCountMin, PerformanceSettings.CpuCountMax,
            $"{PerformanceSettings.CpuCountMin}–{PerformanceSettings.CpuCountMax}");
        Whole(PerformanceSettings.KeyNestCpuReserve, PerformanceSettings.CpuReserveMin, PerformanceSettings.CpuReserveMax,
            $"{PerformanceSettings.CpuReserveMin}–{PerformanceSettings.CpuReserveMax}");
        Mode(PerformanceSettings.KeyNestPriority, PerformanceSettings.Priorities, PerformanceSettings.PriorityBelowNormal);
        Mode(PerformanceSettings.KeyRenderMode, PerformanceSettings.RenderModes, PerformanceSettings.RenderAuto);
        Whole(PerformanceSettings.KeyRedrawMinIntervalMs, PerformanceSettings.RedrawMsMin, PerformanceSettings.RedrawMsMax,
            $"{PerformanceSettings.RedrawMsMin}–{PerformanceSettings.RedrawMsMax}");
        Whole(PerformanceSettings.KeyLogHeartbeatS, PerformanceSettings.HeartbeatMin, PerformanceSettings.HeartbeatMax,
            $"0 = väljas või {PerformanceSettings.HeartbeatMin}–{PerformanceSettings.HeartbeatMax}", zeroAllowed: true);
        Whole(PerformanceSettings.KeyFailedRunsKeep, PerformanceSettings.FailedRunsMin, PerformanceSettings.FailedRunsMax,
            $"{PerformanceSettings.FailedRunsMin}–{PerformanceSettings.FailedRunsMax}");
    }

    /// <summary>2.7.16 lõikeaja seaded: cut_time_source_by_machine (objekt masin → sõnede massiiv; tundmatu sõne = hoiatus,
    /// see jäetakse arvutusel vahele), low_accuracy_mdape_pct 1–200 (hoiatus), kaustade sõnastikud ja tüübid (hoiatus).
    /// Kõik on hoiatused: leebe laadija kasutab vigase väärtuse asemel koodi vaikeväärtust (= 2.7.15 käitumine).</summary>
    private static void CheckCutTimeSettings(JsonElement r, List<ValidationIssue> issues)
    {
        const string src = "settings.json";
        if (r.ValueKind != JsonValueKind.Object) return;
        if (r.TryGetProperty(CutTimeAdjustmentPolicy.Key, out var additions)
            && !CutTimeAdjustmentPolicy.TryParse(additions, out _, out string adjustmentError))
            issues.Add(new ValidationIssue(Severity.Error, src, "'" + CutTimeAdjustmentPolicy.Key + "': " + adjustmentError));
        if (r.TryGetProperty("cut_time_source_by_machine", out var map) && map.ValueKind != JsonValueKind.Null)
        {
            if (map.ValueKind != JsonValueKind.Object)
                issues.Add(new ValidationIssue(Severity.Warning, src,
                    "'cut_time_source_by_machine' peab olema objekt { \"masin\": [\"calibration\", \"bysoft_par\", \"rules\"] } — kasutatakse 2.7.15 järjekorda"));
            else
                foreach (var m in map.EnumerateObject())
                {
                    if (m.Value.ValueKind != JsonValueKind.Array)
                    {
                        issues.Add(new ValidationIssue(Severity.Warning, src,
                            $"'cut_time_source_by_machine.{m.Name}' peab olema massiiv (nt [\"ltt\", \"calibration\", \"rules\"]) — masin kasutab 2.7.15 järjekorda"));
                        continue;
                    }
                    var values = m.Value.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.GetRawText()).ToList();
                    foreach (var bad in CutTimeSources.UnknownSources(values))
                        issues.Add(new ValidationIssue(Severity.Warning, src,
                            $"'cut_time_source_by_machine.{m.Name}': tundmatu allikas \"{bad}\" jäetakse vahele (lubatud: {string.Join(", ", CutTimeSources.Known)})"));
                }
        }
        CheckRange(r, "low_accuracy_mdape_pct", 1, 200, src, issues);
        CheckKind(r, "low_accuracy_mdape_pct", JsonValueKind.Number, "arv (%)", issues);
        foreach (var key in new[] { "bysoft_par_folders", "lst_import_folders" })
        {
            if (!r.TryGetProperty(key, out var folders) || folders.ValueKind == JsonValueKind.Null) continue;
            if (folders.ValueKind != JsonValueKind.Object)
                issues.Add(new ValidationIssue(Severity.Warning, src, $"'{key}' peab olema objekt {{ \"masin\": \"kaust\" }}"));
            else
                foreach (var f in folders.EnumerateObject().Where(f => f.Value.ValueKind != JsonValueKind.String))
                    issues.Add(new ValidationIssue(Severity.Warning, src, $"'{key}.{f.Name}' peab olema kausta tee (tekst)"));
        }
        CheckKind(r, "bysoft_rule_folder", JsonValueKind.String, "kausta tee (tekst)", issues);
        CheckKind(r, "bysoft_par_cache_path", JsonValueKind.String, "faili tee (tekst)", issues);
        CheckKind(r, "config_version", JsonValueKind.String, "versioon tekstina (nt \"2.7.16\")", issues);
        if (r.TryGetProperty("total_time_in_price", out var tt) && tt.ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null))
            issues.Add(new ValidationIssue(Severity.Warning, src, "'total_time_in_price' peab olema true või false — kasutatakse false"));
    }

    private static void CheckKind(JsonElement r, string key, JsonValueKind kind, string expected, List<ValidationIssue> issues)
    {
        if (r.TryGetProperty(key, out var v) && v.ValueKind != kind && v.ValueKind != JsonValueKind.Null)
            issues.Add(new ValidationIssue(Severity.Warning, "settings.json", $"'{key}' = {Raw(v)} peab olema {expected}"));
    }

    // ── Abistruktuurid ───────────────────────────────────────────────────

    private static async Task ValidateJsonParseable(
        string dir, string file, List<ValidationIssue> issues, CancellationToken ct)
    {
        var path = Path.Combine(dir, file);
        if (!File.Exists(path)) { issues.Add(Missing(file)); return; }
        try
        {
            await using var stream = File.OpenRead(path);
            await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }
        catch (JsonException ex) { issues.Add(ParseError(file, ex)); }
    }

    private static async Task<List<JsonElement>> ParseArrayAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var list = new List<JsonElement>();
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var e in doc.RootElement.EnumerateArray())
                list.Add(e.Clone());
        return list;
    }

    // ── Kontroll-abirutiinad ─────────────────────────────────────────────

    private static void RequireString(JsonElement el, string prop, string src,
        List<ValidationIssue> issues)
    {
        if (!el.TryGetProperty(prop, out var v) ||
            v.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(v.GetString()))
            issues.Add(new ValidationIssue(Severity.Error, src,
                $"Nõutud string-väli '{prop}' puudub või on tühi"));
    }

    /// <summary>"monitor_code" on valikuline; kui see on antud, peab see olema tekst ilma tühikuteta, sest Monitori
    /// pistik võrdleb operatsioonikoodi täpselt (nt STAR12). Puuduv kood tuletatakse masina nimest.</summary>
    private static void CheckMonitorCode(JsonElement el, string src, List<ValidationIssue> issues)
    {
        if (!el.TryGetProperty("monitor_code", out var v) || v.ValueKind == JsonValueKind.Null)
            return;
        if (v.ValueKind != JsonValueKind.String)
        {
            issues.Add(new ValidationIssue(Severity.Warning, src, "'monitor_code' peab olema tekst (nt \"STAR12\")"));
            return;
        }
        string code = (v.GetString() ?? string.Empty).Trim();
        if (code.Any(char.IsWhiteSpace))
            issues.Add(new ValidationIssue(Severity.Warning, src,
                $"'monitor_code' = \"{code}\" sisaldab tühikuid — Monitor ootab ühtset koodi (nt STAR12)"));
    }

    /// <summary>"ltt_corner_model" on valikuline: "stop" (täispeatus, vaikimisi) või "cycle" (LTT kiirendus + NC-tsükkel);
    /// muu väärtus loetakse "stop" ja annab hoiatuse.</summary>
    private static void CheckCornerModel(JsonElement el, string src, List<ValidationIssue> issues)
    {
        if (!el.TryGetProperty("ltt_corner_model", out var v) || v.ValueKind == JsonValueKind.Null)
            return;
        string? model = v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
        if (model == null || !(model.Equals(LttCornerModels.Stop, StringComparison.OrdinalIgnoreCase) || model.Equals(LttCornerModels.Cycle, StringComparison.OrdinalIgnoreCase)))
            issues.Add(new ValidationIssue(Severity.Warning, src,
                $"'ltt_corner_model' = {v.GetRawText()} ei ole \"stop\" ega \"cycle\" — kasutatakse \"stop\""));
    }

    private static void CheckPositive(JsonElement el, string prop, string src,
        List<ValidationIssue> issues)
    {
        if (GetDouble(el, prop) is { } v && v < 0)
            issues.Add(Range(src, prop, v, ">= 0"));
    }

    private static void CheckRange(JsonElement el, string prop, double min, double max,
        string src, List<ValidationIssue> issues)
    {
        if (GetDouble(el, prop) is { } v && (v < min || v > max))
            issues.Add(Range(src, prop, v, $"{min}–{max}"));
    }

    /// <summary>Inimfaktori käsitsemisaeg: negatiivne on viga (aeg ei saa olla alla 0), üle <paramref name="warnAbove"/> hoiatus.</summary>
    private static void CheckHandling(JsonElement el, string prop, double warnAbove, string src, List<ValidationIssue> issues)
    {
        if (GetDouble(el, prop) is not { } v) return;
        if (v < 0)
            issues.Add(new ValidationIssue(Severity.Error, src, $"'{prop}' = {v} peab olema arv ≥ 0 (0 = ei arvestata)"));
        else if (v > warnAbove)
            issues.Add(Range(src, prop, v, $"0–{warnAbove}"));
    }

    private static double? GetDouble(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out var v) &&
            v.ValueKind == JsonValueKind.Number &&
            v.TryGetDouble(out var d))
            return d;
        return null;
    }

    // ── Issue factory ─────────────────────────────────────────────────────

    private static ValidationIssue Missing(string file) =>
        new(Severity.Warning, file, "Fail puudub — luuakse tühi vaikimisi fail");

    private static ValidationIssue ParseError(string file, JsonException ex) =>
        new(Severity.Error, file, $"JSON parsimise viga: {ex.Message}");

    private static ValidationIssue Range(string src, string prop, double val, string expected) =>
        new(Severity.Warning, src, $"'{prop}' = {val} on väljaspool oodatavat vahemikku ({expected})");
}

// ── ValidationIssue ──────────────────────────────────────────────────────────

public enum Severity { Info, Warning, Error }

public record ValidationIssue(Severity Severity, string Source, string Message)
{
    public override string ToString() => $"[{Severity}] {Source}: {Message}";
}
