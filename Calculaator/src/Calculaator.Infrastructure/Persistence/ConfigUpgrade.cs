using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// Olemasoleva paigalduse konfiguratsiooni uuendus (D8, spetsifikatsioon ptk 4.4): kasutaja muudetud <c>ConfigData</c> saab
/// tarnitud vaikefailidest (<c>ConfigDefaults</c>) ainult <b>puuduvad</b> võtmed ja kirjed, kasutaja väärtusi üle ei kirjutata,
/// enne kirjutamist tehakse varukoopia (<c>pre-&lt;sihtversioon&gt;</c>, nt <c>pre-2.7.17</c>). Töötab JSON-tasemel (<see cref="JsonNode"/>): tundmatud võtmed ja
/// võtmete järjekord säilivad, uued võtmed lisanduvad objekti lõppu, fail kirjutatakse loetavalt (taane 2, eesti tähed).
/// <list type="bullet">
/// <item><c>settings.json</c>: puuduvad tipptaseme võtmed (2.7.16 lõikeaja võtmed, 2.7.17 jõudluse võtmed <c>perf_*</c> – üldine
///   reegel, võtmete loendit koodis pole) ja <c>cut_time_source_by_machine</c> puuduvad masinad; lõpus <c>config_version</c>.</item>
/// <item><c>machines.json</c>: masina puuduvad võtmed vaikefaili sama <c>id</c>-ga masinast; tundmatu masin jääb muutmata ja
///   läheb aruandesse; <c>ltt_corner_cycle_s</c> muutub tarnituks ainult siis, kui see on täpselt 0,09 ja nurgamudel ei ole
///   <c>cycle</c>.</item>
/// <item><c>cut_time_calibration.json</c>: puuduvad tipptaseme võtmed ja nende masinate kirjed, kellel kasutaja failis
///   kirjeid pole.</item>
/// </list>
/// <c>human_factor.json</c>-i ei loo (HumanFactorRepository). Serverist tulevaid faile (<c>clients.json</c>,
/// <c>cutting_parameters.json</c>) ei puudutata. Vigane fail jäetakse vahele (hoiatus), teised uuendatakse. Idempotentne.
/// Uuendus käivitub, kui kasutaja <c>config_version</c> puudub või on vanem kui ConfigDefaults-i oma (2.7.17: 2.7.16 paigaldus saab
/// 11 jõudluse võtit; masinate mudel ei muutu, seega profiilivalikut ei küsita).
/// </summary>
public static class ConfigUpgrade
{
    /// <summary>Selle programmi konfiguratsiooni versioon: ConfigDefaults-i <c>config_version</c> puudumisel sihtversioon ja piir,
    /// millest vanem seadete pakett loetakse vanaks allikaks (import käivitab uuenduse).</summary>
    public const string TargetVersion = "2.7.29";
    public const string ConfigVersionKey = "config_version";
    /// <summary>Uuenduse-eelse varukoopia põhjus, kui vaikefailide versiooni ei tea (<c>pre-2.7.17</c>); muidu <see cref="BackupReasonFor"/>.</summary>
    public const string BackupReason = "pre-" + TargetVersion;

    /// <summary>Uuenduse-eelse varukoopia põhjus sihtversiooni järgi: „2.7.17” → <c>pre-2.7.17</c> (2.7.16 uuendus tegi <c>pre-2.7.16</c>).</summary>
    public static string BackupReasonFor(string? version)
        => ParseVersion(version) != null ? "pre-" + version!.Trim() : BackupReason;

    /// <summary>Kas varukoopia põhjus on uuenduse-eelne (<c>pre-&lt;versioon&gt;</c>, ka järjenumbriga <c>pre-2.7.17_2</c>);
    /// <c>pre-import</c> ja <c>pre-restore</c> ei ole.</summary>
    public static bool IsPreUpgradeReason(string? reason)
    {
        string r = (reason ?? string.Empty).Trim();
        if (!r.StartsWith("pre-", StringComparison.OrdinalIgnoreCase)) return false;
        string version = r[4..];
        int suffix = version.IndexOf('_');
        if (suffix >= 0) version = version[..suffix];
        return version.Contains('.') && ParseVersion(version) != null;
    }
    public const string SettingsFile = "settings.json";
    public const string MachinesFile = "machines.json";
    public const string CalibrationFile = "cut_time_calibration.json";
    public const string CornerCycleKey = "ltt_corner_cycle_s";
    /// <summary>2.7.15 vaikeväärtus kõigil masinatel (andmeparandus ptk 1.3.1).</summary>
    public const double OldCornerCycleS = 0.09;

    /// <summary><c>AppDomain.BaseDirectory\ConfigDefaults</c> (Calculaator.csproj kopeerib sinna tarnitud vaikefailid).</summary>
    public static string DefaultsDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ConfigDefaults");

    /// <summary><c>%LOCALAPPDATA%\FinestSteelCalculator</c>.</summary>
    public static string AppDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator");

    /// <summary><c>%LOCALAPPDATA%\FinestSteelCalculator\upgrade_state.json</c>.</summary>
    public static string StateFilePath => Path.Combine(AppDataDir, "upgrade_state.json");

    /// <summary>Versioon <see cref="Version.TryParse(string?, out Version?)"/>-ga („2.7.9” &lt; „2.7.16”); tühi või parsimatu =
    /// null (= versioon puudub). Üheosaline „2” loetakse „2.0”.</summary>
    public static Version? ParseVersion(string? value)
    {
        string s = (value ?? string.Empty).Trim();
        if (s.Length == 0) return null;
        if (!s.Contains('.')) s += ".0";
        return Version.TryParse(s, out var v) ? v : null;
    }

    // ── Plaan ───────────────────────────────────────────────────────────────

    /// <summary>Koostab muudatuste loendi ja uute failide sisu, midagi ei kirjuta. <paramref name="force"/> = true: ühendamine
    /// tehakse ka siis, kui <c>config_version</c> on juba ajakohane (kaustaimport, „Käivita konfiguratsiooni uuendus uuesti”).</summary>
    public static UpgradePlan Plan(string configDir, string defaultsDir, bool force = false)
    {
        var plan = new UpgradePlan { ConfigDir = configDir, DefaultsDir = defaultsDir, Forced = force };
        var defSettings = ReadObject(defaultsDir, SettingsFile, plan, isDefaults: true);
        string defVersionText = Str(defSettings, ConfigVersionKey) is { } dv && ParseVersion(dv) != null ? dv.Trim() : TargetVersion;
        var defVersion = ParseVersion(defVersionText)!;
        plan.DefaultsVersion = defVersionText;

        string settingsPath = Path.Combine(configDir, SettingsFile);
        JsonObject? settings = null;
        bool settingsInvalid = false;
        if (File.Exists(settingsPath))
        {
            settings = ReadObject(configDir, SettingsFile, plan, isDefaults: false);
            settingsInvalid = settings == null;
        }
        else plan.Notes.Add("settings.json puudub: seadeid ei uuendata (rakendus kasutab koodi vaikeväärtusi)");

        plan.UserVersion = Str(settings, ConfigVersionKey) ?? string.Empty;
        var userVersion = ParseVersion(plan.UserVersion);
        plan.NeedsUpgrade = force || userVersion == null || userVersion < defVersion;
        plan.CutTimeSource = Str(settings, "cut_time_source") ?? "auto";
        if (!plan.NeedsUpgrade) return plan;

        bool anyInvalid = settingsInvalid;

        // settings.json
        if (settings != null && defSettings != null)
        {
            bool changed = false;
            foreach (var (key, value) in defSettings.ToList())
            {
                if (key == ConfigVersionKey) continue;
                if (!settings.ContainsKey(key))
                {
                    settings[key] = value?.DeepClone();
                    plan.Changes.Add(new UpgradeChange(SettingsFile, null, key, UpgradeChangeKinds.Added, null, Show(value),
                        $"settings.json: lisatud {key} = {Show(value)}"));
                    if (key == CutTimeProfiles.SourceByMachineKey && value is JsonObject shippedMap)
                        foreach (var mid in shippedMap.Select(kv => kv.Key)) plan.NewModelMachines.Add(mid);
                    changed = true;
                }
                else if (key == CutTimeProfiles.SourceByMachineKey && value is JsonObject shipped)
                {
                    if (settings[key] is not JsonObject own)
                    {
                        plan.Warnings.Add($"settings.json: {key} ei ole objekt – masinate järjekordi ei lisatud");
                        continue;
                    }
                    foreach (var (mid, order) in shipped.ToList())
                    {
                        if (own.Any(kv => string.Equals(kv.Key.Trim(), mid.Trim(), StringComparison.OrdinalIgnoreCase))) continue;
                        own[mid] = order?.DeepClone();
                        plan.NewModelMachines.Add(mid);
                        plan.Changes.Add(new UpgradeChange(SettingsFile, mid, $"{key}.{mid}", UpgradeChangeKinds.Added, null, Show(order),
                            $"settings.json: {key}.{mid} = {Show(order)}"));
                        changed = true;
                    }
                }
            }
            if (changed) plan.PendingContent[SettingsFile] = settings;
        }

        // machines.json
        string machinesPath = Path.Combine(configDir, MachinesFile);
        var defMachines = ReadArray(defaultsDir, MachinesFile, plan, isDefaults: true);
        if (!File.Exists(machinesPath)) plan.Notes.Add("machines.json puudub: masinaid ei uuendata");
        else
        {
            var machines = ReadArray(configDir, MachinesFile, plan, isDefaults: false);
            if (machines == null) anyInvalid = true;
            else if (defMachines != null && UpgradeMachines(machines, defMachines, plan))
                plan.PendingContent[MachinesFile] = machines;
        }

        // cut_time_calibration.json
        string calibrationPath = Path.Combine(configDir, CalibrationFile);
        var defCalibration = File.Exists(Path.Combine(defaultsDir, CalibrationFile)) ? ReadObject(defaultsDir, CalibrationFile, plan, isDefaults: true) : null;
        if (File.Exists(calibrationPath) && defCalibration != null)
        {
            var calibration = ReadObject(configDir, CalibrationFile, plan, isDefaults: false);
            if (calibration == null) anyInvalid = true;
            else if (UpgradeCalibration(calibration, defCalibration, plan))
                plan.PendingContent[CalibrationFile] = calibration;
        }

        // config_version: ainult kui kõik failid said uuendatud (vigane fail → uuendus proovib järgmisel käivitusel uuesti).
        if (settings != null && !anyInvalid && (userVersion == null || userVersion < defVersion))
        {
            settings[ConfigVersionKey] = defVersionText;
            plan.Changes.Add(new UpgradeChange(SettingsFile, null, ConfigVersionKey, UpgradeChangeKinds.Changed,
                plan.UserVersion.Length == 0 ? null : plan.UserVersion, defVersionText,
                $"settings.json: {ConfigVersionKey} {(plan.UserVersion.Length == 0 ? "(puudus)" : "„" + plan.UserVersion + "”")} → „{defVersionText}”"));
            plan.PendingContent[SettingsFile] = settings;
        }
        else if (anyInvalid)
            plan.Warnings.Add($"{ConfigVersionKey} jäi kirjutamata, sest mõni fail on vigane: uuendus proovib pärast parandamist uuesti");
        return plan;
    }

    private static bool UpgradeMachines(JsonArray machines, JsonArray defaults, UpgradePlan plan)
    {
        var byId = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in defaults.OfType<JsonObject>())
            if (Str(d, "id")?.Trim() is { Length: > 0 } did && !byId.ContainsKey(did)) byId[did] = d;
        bool changed = false;
        for (int i = 0; i < machines.Count; i++)
        {
            if (machines[i] is not JsonObject m)
            {
                plan.Warnings.Add($"machines.json[{i}] ei ole objekt – jäeti vahele");
                continue;
            }
            string id = Str(m, "id")?.Trim() ?? string.Empty;
            if (id.Length == 0)
            {
                plan.Warnings.Add($"machines.json[{i}]: id puudub – jäeti vahele");
                continue;
            }
            if (!byId.TryGetValue(id, out var shipped))
            {
                plan.UnknownMachines.Add(id);
                plan.Changes.Add(new UpgradeChange(MachinesFile, id, "", UpgradeChangeKinds.Note, null, null,
                    $"machines.json {id}: tundmatu masin (tarnitud failis pole) – jääb muutmata, kasutab koodi vaikeväärtusi (calculate, 2.7.15 järjekord)"));
                continue;
            }
            // Kasutaja masina nurgamudel enne uuendust (2.7.15 profiil); puuduv võti = koodi vaikeväärtus „stop”.
            bool cycleModel = string.Equals(Str(m, "ltt_corner_model")?.Trim(), "cycle", StringComparison.OrdinalIgnoreCase);
            bool addedCycle = false;
            foreach (var (key, value) in shipped.ToList())
            {
                if (m.ContainsKey(key)) continue;
                changed = true;
                if (key == CornerCycleKey && cycleModel && Num(shipped, CornerCycleKey) is { } sc && sc != OldCornerCycleS)
                {
                    // Puuduv võti = koodi vaikeväärtus 0,09, mida cycle-mudel 2.7.15 profiilis kasutab: kirjutatakse 0,09 (mitte tarnitud),
                    // et profiili 2.7.15 bitt-täpsus jääks (sama erireegel nagu olemasoleva 0,09 korral).
                    m[key] = OldCornerCycleS;
                    addedCycle = true;
                    plan.Changes.Add(new UpgradeChange(MachinesFile, id, key, UpgradeChangeKinds.Added, null, Fmt(OldCornerCycleS),
                        $"machines.json {id}: lisatud {key} = {Fmt(OldCornerCycleS)} (koodi vaikeväärtus, mitte tarnitud {Fmt(sc)})"));
                    plan.Changes.Add(new UpgradeChange(MachinesFile, id, key, UpgradeChangeKinds.Note, Fmt(OldCornerCycleS), Fmt(sc),
                        $"machines.json {id}: {key} jääb {Fmt(OldCornerCycleS)} (nurgamudel „cycle”: profiil 2.7.15 kasutab seda väärtust, muutmine rikuks 2.7.15 aja; tarnitud {Fmt(sc)})"));
                    continue;
                }
                m[key] = value?.DeepClone();
                if (key == CornerCycleKey) addedCycle = true;
                if (key == CutTimeProfiles.LttModelKey) plan.NewModelMachines.Add(id);
                plan.Changes.Add(new UpgradeChange(MachinesFile, id, key, UpgradeChangeKinds.Added, null, Show(value),
                    $"machines.json {id}: lisatud {key} = {Show(value)}"));
            }
            // ltt_corner_cycle_s andmeparandus: ainult vana vaikeväärtus 0,09 ja mitte cycle-mudelis (seal kasutab profiil 2.7.15 seda).
            if (!addedCycle && Num(m, CornerCycleKey) is { } own && Num(shipped, CornerCycleKey) is { } shippedCycle && own != shippedCycle)
            {
                if (own == OldCornerCycleS && !cycleModel)
                {
                    string oldText = Show(m[CornerCycleKey]);
                    m[CornerCycleKey] = shipped[CornerCycleKey]!.DeepClone();
                    changed = true;
                    plan.Changes.Add(new UpgradeChange(MachinesFile, id, CornerCycleKey, UpgradeChangeKinds.Changed, oldText,
                        Show(shipped[CornerCycleKey]), $"machines.json {id}: {CornerCycleKey} {Fmt(own)} → {Fmt(shippedCycle)} (andmeparandus; mõjutab ainult nurgamudelit „cycle”)"));
                }
                else
                {
                    string why = cycleModel
                        ? $"nurgamudel „cycle”: profiil 2.7.15 kasutab seda väärtust, muutmine rikuks 2.7.15 aja"
                        : $"kasutaja väärtus, mitte 2.7.15 vaikeväärtus {Fmt(OldCornerCycleS)}";
                    plan.Changes.Add(new UpgradeChange(MachinesFile, id, CornerCycleKey, UpgradeChangeKinds.Note, Fmt(own), Fmt(shippedCycle),
                        $"machines.json {id}: {CornerCycleKey} jääb {Fmt(own)} ({why}; tarnitud {Fmt(shippedCycle)})"));
                }
            }
        }
        return changed;
    }

    private static bool UpgradeCalibration(JsonObject calibration, JsonObject defaults, UpgradePlan plan)
    {
        bool changed = false;
        foreach (var (key, value) in defaults.ToList())
        {
            if (calibration.ContainsKey(key)) continue;
            calibration[key] = value?.DeepClone();
            changed = true;
            plan.Changes.Add(new UpgradeChange(CalibrationFile, null, key, UpgradeChangeKinds.Added, null, Summarize(value),
                $"cut_time_calibration.json: lisatud {key}{(value is JsonArray a ? $" ({a.Count} kirjet)" : "")}"));
        }
        if (calibration["entries"] is JsonArray own && defaults["entries"] is JsonArray shipped)
        {
            var ownMachines = new HashSet<string>(own.OfType<JsonObject>().Select(e => Str(e, "machine_id")?.Trim() ?? string.Empty),
                StringComparer.OrdinalIgnoreCase);
            var added = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in shipped.OfType<JsonObject>())
            {
                string mid = Str(e, "machine_id")?.Trim() ?? string.Empty;
                if (ownMachines.Contains(mid)) continue;
                own.Add(e.DeepClone());
                added[mid] = added.TryGetValue(mid, out var n) ? n + 1 : 1;
            }
            foreach (var (mid, count) in added)
            {
                changed = true;
                plan.Changes.Add(new UpgradeChange(CalibrationFile, mid.Length == 0 ? null : mid, "entries", UpgradeChangeKinds.Entries, null, count.ToString(CultureInfo.InvariantCulture),
                    $"cut_time_calibration.json: lisatud {count} kalibreeringukihti masinale {(mid.Length == 0 ? "(masinata)" : mid)} (kasutaja failis tal kirjeid polnud)"));
            }
        }
        return changed;
    }

    // ── Rakendamine ─────────────────────────────────────────────────────────

    /// <summary>Kirjutab plaani failid (varukoopia enne: <paramref name="reason"/>, vaikimisi <c>pre-&lt;sihtversioon&gt;</c> plaani
    /// vaikefailide versiooni järgi, nt <c>pre-2.7.17</c>; failid asendatakse ühe tehinguna, iga fail saab ka <c>.backup_</c>
    /// koopia). Plaan ilma muudatusteta ei kirjuta midagi.</summary>
    public static UpgradeResult Apply(UpgradePlan plan, string configDir, string? backupsDir = null, string? reason = null)
    {
        var result = new UpgradeResult { Plan = plan };
        if (!plan.NeedsUpgrade || plan.PendingContent.Count == 0) return result;
        result.BackupZip = new ConfigBackups(backupsDir).Create(configDir, reason ?? BackupReasonFor(plan.DefaultsVersion));
        var files = plan.PendingContent
            .OrderBy(kv => kv.Key == SettingsFile ? 1 : 0)                  // settings.json (config_version) viimasena
            .Select(kv => new KeyValuePair<string, byte[]>(Path.Combine(configDir, kv.Key), ConfigJson.ToBytes(kv.Value)))
            .ToList();
        ConfigFileExchange.ReplaceFiles(files, keepBackups: true);
        result.Applied = true;
        result.WrittenFiles.AddRange(plan.PendingContent.Keys.OrderBy(k => k, StringComparer.Ordinal));
        return result;
    }

    /// <summary>Käivitusel (App.OnStartup, ilma UI-ta): tuvastus → varukoopia <c>pre-&lt;sihtversioon&gt;</c> → ühendamine →
    /// <c>upgrade_state.json</c>. Ei tee midagi, kui vaikefaile pole, kaust on baitidena vaikefailidega sama (värske
    /// lahtipakkimine), kasutaja on uuenduse tagasi võtnud („Taasta vana”) või versioon on ajakohane.
    /// „Taasta vana” jääb kehtima ka järgmiste programmiversioonide käivitustel (tagasivõtt 2.7.16-s, siis 2.7.17 esimene käivitus):
    /// kasutaja jättis konfiguratsiooni teadlikult vanale lõikeaja profiilile, seega vaikne uuendus ei tohi lisada lõikeaja mudeli
    /// võtmeid (<c>ltt_model</c>, <c>cut_time_source_by_machine</c>) ega avada profiilivalikut uuesti. Puuduvad võtmed (ka 2.7.17
    /// <c>perf_*</c>) tähendavad koodi vaikeväärtusi; uuenduse käivitab kasutaja Seadetes (<see cref="RunForced"/> kustutab märke).</summary>
    public static UpgradeResult RunSilent(string configDir, string? defaultsDir = null, string? backupsDir = null, string? stateFile = null)
    {
        defaultsDir ??= DefaultsDir;
        stateFile ??= StateFilePath;
        if (!Directory.Exists(defaultsDir) || !Directory.EnumerateFiles(defaultsDir, "*.json").Any())
            return UpgradeResult.Skipped("ConfigDefaults kaust puudub – uuendust ei tehtud");
        if (IsIdenticalToDefaults(configDir, defaultsDir))
            return UpgradeResult.Skipped("ConfigData on tarnitud vaikefailidega baitidena sama – uuendust pole vaja");
        var state = ConfigUpgradeState.Load(stateFile);
        // Tagasivõtt kehtib sihtversioonist sõltumata (varem ainult „tagasi võetud versioon ≥ sihtversioon”: 2.7.17 esimene käivitus
        // tegi 2.7.16-s tagasi võetud uuenduse vaikselt uuesti ja muutis lõikeaegu).
        if (state != null && state.DeclinedVersion.Length > 0 && SameDir(state.ConfigDir, configDir))
            return UpgradeResult.Skipped($"Uuendus {state.DeclinedVersion} võeti tagasi („Taasta vana”) – käivita see Seadetes uuesti");
        var plan = Plan(configDir, defaultsDir);
        if (!plan.NeedsUpgrade) return new UpgradeResult { Plan = plan };
        var result = Apply(plan, configDir, backupsDir);
        if (result.Applied) TryWriteState(stateFile, result, configDir);
        return result;
    }

    /// <summary>Sunnitud uuendus (kaustaimport, vana paketi import, nupp „Käivita konfiguratsiooni uuendus uuesti”):
    /// ühendab puuduvad võtmed ka ajakohase <c>config_version</c>-iga ja tühistab „Taasta vana” märke.
    /// Erind tähendab, et konfiguratsiooni failid jäid muutmata (varukoopia enne, asendus ühe tehinguna); olekufaili
    /// kirjutamise viga pärast kirjutatud faile ei viska, vaid on <see cref="UpgradeResult.StateError"/>-is.</summary>
    public static UpgradeResult RunForced(string configDir, string? defaultsDir = null, string? backupsDir = null, string? stateFile = null)
    {
        defaultsDir ??= DefaultsDir;
        stateFile ??= StateFilePath;
        if (!Directory.Exists(defaultsDir) || !Directory.EnumerateFiles(defaultsDir, "*.json").Any())
            return UpgradeResult.Skipped("ConfigDefaults kaust puudub – uuendust ei tehtud");
        var plan = Plan(configDir, defaultsDir, force: true);
        var result = Apply(plan, configDir, backupsDir);
        var state = ConfigUpgradeState.Load(stateFile);
        if (result.Applied || (state != null && state.DeclinedVersion.Length > 0 && SameDir(state.ConfigDir, configDir)))
            TryWriteState(stateFile, result, configDir);
        return result;
    }

    /// <summary>Olekufail pärast kirjutatud faile: viga ei tohi paista uuenduse veana (failid on juba uuendatud), see läheb
    /// tulemusse (<see cref="UpgradeResult.StateError"/>) ja logisse.</summary>
    private static void TryWriteState(string stateFile, UpgradeResult result, string configDir)
    {
        try { WriteState(stateFile, result, configDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            result.StateError = $"{Path.GetFileName(stateFile)} kirjutamine ebaõnnestus ({ex.Message}): "
                                + (result.Applied
                                    ? "konfiguratsioon on uuendatud, kuid muudatuste loend ja profiilivaliku märge jäid salvestamata"
                                    : "„Taasta vana” märge jäi kustutamata");
        }
    }

    /// <summary>Kas see on 2.7.16 esimene käivitus värskes kaustas: olekufaili pole ja kõik <paramref name="defaultsDir"/>
    /// failid on <paramref name="configDir"/>-s baitidena samad (teisi faile, nt human_factor.json, kohalikke tabeleid ei
    /// võrrelda). Siis küsib peaaken üks kord „Kas importida seaded vanast paigaldusest?”.</summary>
    public static bool IsFreshInstall(string configDir, string defaultsDir, string stateFile)
        => !File.Exists(stateFile) && IsIdenticalToDefaults(configDir, defaultsDir);

    /// <summary>Kõik vaikefailid (vähemalt üks) on kaustas baitidena samad.</summary>
    public static bool IsIdenticalToDefaults(string configDir, string defaultsDir)
    {
        if (!Directory.Exists(defaultsDir) || !Directory.Exists(configDir)) return false;
        var defaults = Directory.GetFiles(defaultsDir, "*.json");
        if (defaults.Length == 0) return false;
        foreach (var d in defaults)
        {
            string c = Path.Combine(configDir, Path.GetFileName(d));
            if (!File.Exists(c)) return false;
            if (new FileInfo(c).Length != new FileInfo(d).Length) return false;
            if (!File.ReadAllBytes(c).AsSpan().SequenceEqual(File.ReadAllBytes(d))) return false;
        }
        return true;
    }

    // ── Profiilivalik (ConfigUpgradeDialog „Rakenda”) ja „Taasta vana” ──────────

    /// <summary>Kirjutab masinate profiilid (<paramref name="profiles"/>: masina id → <see cref="CutTimeProfiles.V2716"/> /
    /// <see cref="CutTimeProfiles.V2715"/>) <c>machines.json</c>-i ja <c>settings.json</c>-i ühe tehinguna (failid saavad
    /// <c>.backup_</c> koopia); <paramref name="setCutTimeSourceAuto"/> seab üldiseks allikaks „auto” (kasutaja nõusolek
    /// dialoogis). Olekufailis märgitakse valik tehtuks.</summary>
    public static ProfileChoiceResult ApplyProfileChoice(string configDir, string? defaultsDir, IReadOnlyDictionary<string, string> profiles,
        bool setCutTimeSourceAuto, string? stateFile = null)
    {
        defaultsDir ??= DefaultsDir;
        var result = new ProfileChoiceResult();
        string settingsPath = Path.Combine(configDir, SettingsFile), machinesPath = Path.Combine(configDir, MachinesFile);
        var settingsBytes = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : Encoding.UTF8.GetBytes("{}");
        var machinesBytes = File.ReadAllBytes(machinesPath);
        var settings = ConfigJson.Parse(settingsBytes) as JsonObject ?? throw new InvalidDataException("settings.json ei ole JSON-objekt");
        var machines = ConfigJson.Parse(machinesBytes) as JsonArray ?? throw new InvalidDataException("machines.json ei ole masinate massiiv");
        var defSettings = TryRead(Path.Combine(defaultsDir, SettingsFile)) as JsonObject;
        var defMachines = (TryRead(Path.Combine(defaultsDir, MachinesFile)) as JsonArray)?.OfType<JsonObject>()
            .Where(m => Str(m, "id") is { Length: > 0 })
            .GroupBy(m => Str(m, "id")!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in machines.OfType<JsonObject>())
        {
            string id = Str(m, "id")?.Trim() ?? string.Empty;
            string? profile = profiles.FirstOrDefault(p => string.Equals(p.Key.Trim(), id, StringComparison.OrdinalIgnoreCase)).Value;
            if (id.Length == 0 || profile == null) continue;
            if (profile == CutTimeProfiles.V2715) CutTimeProfiles.ApplyLegacy(m, settings, id);
            else CutTimeProfiles.Apply2716(m, settings, id, defMachines.GetValueOrDefault(id), defSettings);
            result.Profiles[id] = profile == CutTimeProfiles.V2715 ? CutTimeProfiles.V2715 : CutTimeProfiles.V2716;
        }
        if (setCutTimeSourceAuto && IsGlobalSourceOverride(Str(settings, "cut_time_source")))
        {
            settings["cut_time_source"] = "auto";
            result.CutTimeSourceSetToAuto = true;
        }
        var newSettings = ConfigJson.ToBytes(settings);
        var newMachines = ConfigJson.ToBytes(machines);
        var writes = new List<KeyValuePair<string, byte[]>>();
        if (!newMachines.AsSpan().SequenceEqual(machinesBytes)) writes.Add(new(machinesPath, newMachines));
        if (!newSettings.AsSpan().SequenceEqual(settingsBytes)) writes.Add(new(settingsPath, newSettings));
        if (writes.Count > 0) ConfigFileExchange.ReplaceFiles(writes, keepBackups: true);
        result.WrittenFiles.AddRange(writes.Select(w => Path.GetFileName(w.Key)));

        if (stateFile != null)
        {
            var state = ConfigUpgradeState.Load(stateFile) ?? new ConfigUpgradeState { ConfigDir = Path.GetFullPath(configDir) };
            state.ProfileChoicePending = false;
            state.PendingBackup = string.Empty;
            state.ProfileChoice = new Dictionary<string, string>(result.Profiles);
            state.ProfileChoiceAt = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
            state.Save(stateFile);
        }
        return result;
    }

    /// <summary>„Taasta vana”: taastab uusima uuenduse-eelse varukoopia (<c>pre-&lt;versioon&gt;</c>, vt
    /// <see cref="IsPreUpgradeReason"/>: <c>pre-2.7.17</c> või varasema versiooni tehtud <c>pre-2.7.16</c>; kõik või mitte midagi, enne <c>pre-restore</c>
    /// varukoopia) ja märgib olekufaili, et käivitusel uuendust uuesti ei tehtaks (Seadetes saab selle uuesti käivitada).
    /// Erand: kui lõikeaja profiilivalik on selle ConfigData jaoks ootel ja olekufail teab selle uuenduse varukoopiat
    /// (<see cref="ConfigUpgradeState.PendingBackup"/>), taastatakse see – muidu taastaks hilisem vaikne uuendus (nt 2.7.17 esimene
    /// käivitus 2.7.16 vastamata dialoogi peale) 2.7.16 uuendatud seisu, mitte seda, mida dialoog „nagu enne uuendust” lubab.
    /// null = varukoopiat pole.</summary>
    public static ConfigRestoreResult? RestorePreUpgrade(string configDir, string? backupsDir = null, string? stateFile = null)
    {
        var backups = new ConfigBackups(backupsDir);
        var all = backups.List();                                                         // uusim ees
        ConfigBackupInfo? latest = null;
        var pendingState = stateFile != null ? ConfigUpgradeState.Load(stateFile) : null;
        if (pendingState is { ProfileChoicePending: true, PendingBackup.Length: > 0 } && SameDir(pendingState.ConfigDir, configDir))
            latest = all.FirstOrDefault(b => IsPreUpgradeReason(b.Reason)
                                             && string.Equals(Path.GetFileName(b.Path), Path.GetFileName(pendingState.PendingBackup), StringComparison.OrdinalIgnoreCase));
        latest ??= all.FirstOrDefault(b => IsPreUpgradeReason(b.Reason));
        if (latest == null) return null;
        var restored = backups.Restore(latest.Path, configDir);
        if (stateFile != null)
        {
            var state = ConfigUpgradeState.Load(stateFile) ?? new ConfigUpgradeState();
            state.ConfigDir = Path.GetFullPath(configDir);
            state.ProfileChoicePending = false;
            state.PendingBackup = string.Empty;
            state.DeclinedVersion = state.ToVersion.Length > 0 ? state.ToVersion : TargetVersion;
            state.LastRun = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
            state.Notes.Add($"Taastatud varukoopiast {latest.FileName} („Taasta vana”)");
            state.Save(stateFile);
        }
        return restored;
    }

    /// <summary>Kas üldine lõikeaja allikas (<c>cut_time_source</c>) kirjutab masinate järjekorra üle: „ltt” või „calibration”
    /// (tõstutundetu); puuduv, tühi või tundmatu väärtus = „auto” (nagu <c>CutTimeSources.Normalize</c>).</summary>
    public static bool IsGlobalSourceOverride(string? cutTimeSource)
        => (cutTimeSource ?? string.Empty).Trim().ToLowerInvariant() is "ltt" or "calibration";

    /// <summary>Kas profiilivalik on ootel just selle ConfigData jaoks.</summary>
    public static bool IsProfileChoicePending(string stateFile, string configDir)
        => ConfigUpgradeState.Load(stateFile) is { ProfileChoicePending: true } s && SameDir(s.ConfigDir, configDir);

    /// <summary>Esimese käivituse küsimuse vastus („Ei” → rohkem ei küsita).</summary>
    public static void MarkFreshImportAnswered(string stateFile, string configDir, bool imported)
    {
        var state = ConfigUpgradeState.Load(stateFile) ?? new ConfigUpgradeState { ConfigDir = Path.GetFullPath(configDir) };
        state.FreshImportAnswer = imported ? "yes" : "no";
        state.FreshImportAt = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
        state.Save(stateFile);
    }

    internal static void WriteState(string stateFile, UpgradeResult result, string configDir)
    {
        var state = ConfigUpgradeState.Load(stateFile) ?? new ConfigUpgradeState();
        var plan = result.Plan;
        state.ConfigDir = Path.GetFullPath(configDir);
        state.FromVersion = plan.UserVersion;
        state.ToVersion = plan.DefaultsVersion;
        state.LastRun = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
        string previousBackup = state.Backup;
        state.Backup = result.BackupZip ?? string.Empty;
        state.DeclinedVersion = string.Empty;
        // Valik on ootel ainult päris üleminekul (masin sai ltt_model-i või järjekorra kirje); juba ootel valik jääb ootele.
        bool wasPending = state.ProfileChoicePending && state.PendingMachines.Count > 0;
        state.ProfileChoicePending = plan.ProfileChoicePending || wasPending;
        // Ootel valiku varukoopia: juba ootel valikul jääb see, mis oli enne seda uuendust (2.7.16 olekufailis välja pole – siis
        // eelmise uuenduse varukoopia); uus ootel valik algab selle uuenduse varukoopiaga.
        state.PendingBackup = wasPending ? (state.PendingBackup.Length > 0 ? state.PendingBackup : previousBackup)
                            : plan.ProfileChoicePending ? state.Backup : string.Empty;
        state.PendingMachines = plan.NewModelMachines.Union(wasPending ? state.PendingMachines : Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
        state.Changes = plan.Changes.Select(c => new ConfigUpgradeStateChange { File = c.File, Machine = c.MachineId ?? string.Empty, Key = c.Key, Kind = c.Kind, Text = c.Text }).ToList();
        state.Warnings = plan.Warnings.ToList();
        state.Notes = plan.Notes.ToList();
        state.UnknownMachines = plan.UnknownMachines.ToList();
        state.CutTimeSource = plan.CutTimeSource;
        state.Save(stateFile);
    }

    internal static bool SameDir(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // ── JSON abi ──────────────────────────────────────────────────────────

    private static JsonObject? ReadObject(string dir, string file, UpgradePlan plan, bool isDefaults)
    {
        string path = Path.Combine(dir, file);
        if (!File.Exists(path)) return null;
        try
        {
            if (ConfigJson.Parse(File.ReadAllBytes(path)) is JsonObject o) return o;
            plan.Warnings.Add($"{(isDefaults ? "ConfigDefaults\\" : "")}{file} ei ole JSON-objekt – {(isDefaults ? "vaikefaili ei kasutata" : "faili ei uuendatud")}");
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            plan.Warnings.Add($"{(isDefaults ? "ConfigDefaults\\" : "")}{file} on vigane ({ex.Message}) – {(isDefaults ? "vaikefaili ei kasutata" : "faili ei uuendatud")}");
        }
        return null;
    }

    private static JsonArray? ReadArray(string dir, string file, UpgradePlan plan, bool isDefaults)
    {
        string path = Path.Combine(dir, file);
        if (!File.Exists(path)) return null;
        try
        {
            if (ConfigJson.Parse(File.ReadAllBytes(path)) is JsonArray a) return a;
            plan.Warnings.Add($"{(isDefaults ? "ConfigDefaults\\" : "")}{file} ei ole masinate massiiv – {(isDefaults ? "vaikefaili ei kasutata" : "faili ei uuendatud")}");
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            plan.Warnings.Add($"{(isDefaults ? "ConfigDefaults\\" : "")}{file} on vigane ({ex.Message}) – {(isDefaults ? "vaikefaili ei kasutata" : "faili ei uuendatud")}");
        }
        return null;
    }

    private static JsonNode? TryRead(string path)
    {
        try { return File.Exists(path) ? ConfigJson.Parse(File.ReadAllBytes(path)) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string? Str(JsonObject? o, string key)
        => o != null && o.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : null;

    internal static double? Num(JsonObject? o, string key)
    {
        if (o == null || !o.TryGetPropertyValue(key, out var v) || v is not JsonValue jv) return null;
        if (jv.TryGetValue<double>(out var d)) return d;
        if (jv.TryGetValue<JsonElement>(out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out d)) return d;
        return null;
    }

    private static string Fmt(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Väärtus aruande jaoks: skalaar JSON-tekstina, objekt/massiiv lühendatult.</summary>
    internal static string Show(JsonNode? node)
    {
        if (node == null) return "null";
        string text = node.ToJsonString(ConfigJson.CompactOptions);
        return text.Length > 90 ? text[..87] + "…" : text;
    }

    private static string Summarize(JsonNode? node) => node switch
    {
        JsonArray a => $"[{a.Count}]",
        JsonObject o => $"{{{o.Count} võtit}}",
        _ => Show(node),
    };
}

/// <summary>Muudatuse liigid (<see cref="UpgradeChange.Kind"/>).</summary>
public static class UpgradeChangeKinds
{
    public const string Added = "lisatud";
    public const string Changed = "muudetud";
    public const string Entries = "kirjed";
    public const string Note = "märkus";
}

/// <param name="File">fail (settings.json, machines.json, cut_time_calibration.json)</param>
/// <param name="MachineId">masin (kui muudatus on masina kohta)</param>
/// <param name="Key">võti (punktiga pesastatud)</param>
/// <param name="Kind"><see cref="UpgradeChangeKinds"/></param>
/// <param name="Text">loetav rida aruandesse ja dialoogi</param>
public sealed record UpgradeChange(string File, string? MachineId, string Key, string Kind, string? OldValue, string? NewValue, string Text);

/// <summary>Uuenduse plaan (<see cref="ConfigUpgrade.Plan"/>): muudatused, hoiatused ja uute failide sisu; midagi pole kirjutatud.</summary>
public sealed class UpgradePlan
{
    public string ConfigDir { get; init; } = string.Empty;
    public string DefaultsDir { get; init; } = string.Empty;
    public bool Forced { get; init; }
    /// <summary>Uuendus on vajalik (versioon puudub, on tühi, parsimatu või vanem) või sunnitud.</summary>
    public bool NeedsUpgrade { get; set; }
    /// <summary>Kasutaja settings.json <c>config_version</c> (tühi = puudub).</summary>
    public string UserVersion { get; set; } = string.Empty;
    /// <summary>ConfigDefaults settings.json <c>config_version</c> (puudumisel <see cref="ConfigUpgrade.TargetVersion"/>).</summary>
    public string DefaultsVersion { get; set; } = ConfigUpgrade.TargetVersion;
    /// <summary>Kasutaja üldine lõikeaja allikas (<c>cut_time_source</c>); ≠ auto → dialoog pakub „Automaatne”.</summary>
    public string CutTimeSource { get; set; } = "auto";
    public List<UpgradeChange> Changes { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Notes { get; } = new();
    public List<string> UnknownMachines { get; } = new();
    /// <summary>Masinad, kellele lisati <c>ltt_model</c> või <c>cut_time_source_by_machine</c> kirje (päris 2.7.15 → 2.7.16).</summary>
    public HashSet<string> NewModelMachines { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Profiilivalik on ootel ainult päris üleminekul (vt <see cref="NewModelMachines"/>).</summary>
    public bool ProfileChoicePending => NewModelMachines.Count > 0;
    /// <summary>Muudetud failid (nimi → uus sisu).</summary>
    public Dictionary<string, JsonNode> PendingContent { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool HasWrites => PendingContent.Count > 0;
    /// <summary>Faili uus sisu tekstina (nagu see kirjutatakse); null = faili ei muudeta.</summary>
    public string? NewText(string file) => PendingContent.TryGetValue(file, out var n) ? ConfigJson.Serialize(n) : null;
}

/// <summary>Uuenduse tulemus.</summary>
public sealed class UpgradeResult
{
    public UpgradePlan Plan { get; init; } = new();
    /// <summary>Failid kirjutati (varukoopia <see cref="BackupZip"/> tehti enne).</summary>
    public bool Applied { get; set; }
    public string? BackupZip { get; set; }
    public List<string> WrittenFiles { get; } = new();
    /// <summary>Põhjus, miks uuendust ei proovitud (vaikefailid puuduvad, värske kaust, tagasi võetud).</summary>
    public string SkipReason { get; init; } = string.Empty;
    /// <summary><c>upgrade_state.json</c> kirjutamine ebaõnnestus pärast kirjutatud faile (failid on uuendatud); tühi = viga ei olnud.</summary>
    public string StateError { get; set; } = string.Empty;
    public bool ProfileChoicePending => Applied && Plan.ProfileChoicePending;

    public static UpgradeResult Skipped(string reason) => new() { SkipReason = reason };

    /// <summary>Loetav kokkuvõte logisse.</summary>
    public string Summary()
    {
        if (SkipReason.Length > 0) return SkipReason;
        if (!Plan.NeedsUpgrade) return $"Konfiguratsioon on ajakohane (config_version {Plan.UserVersion})";
        if (!Applied) return "Uuendust pole vaja: puuduvaid võtmeid ei olnud" + (Plan.Warnings.Count > 0 ? "; " + string.Join("; ", Plan.Warnings) : "")
                             + (StateError.Length > 0 ? "; " + StateError : "");
        return $"Konfiguratsioon uuendatud {(Plan.UserVersion.Length == 0 ? "(versioon puudus)" : Plan.UserVersion)} → {Plan.DefaultsVersion}: "
               + $"{Plan.Changes.Count(c => c.Kind != UpgradeChangeKinds.Note)} muudatust ({string.Join(", ", WrittenFiles)}), varukoopia {Path.GetFileName(BackupZip)}"
               + (Plan.ProfileChoicePending ? $"; profiilivalik ootel ({string.Join(", ", Plan.NewModelMachines.OrderBy(m => m))})" : "")
               + (Plan.Warnings.Count > 0 ? "; hoiatused: " + string.Join("; ", Plan.Warnings) : "")
               + (StateError.Length > 0 ? "; " + StateError : "");
    }
}

/// <summary>Profiilivaliku tulemus (<see cref="ConfigUpgrade.ApplyProfileChoice"/>).</summary>
public sealed class ProfileChoiceResult
{
    public Dictionary<string, string> Profiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool CutTimeSourceSetToAuto { get; set; }
    public List<string> WrittenFiles { get; } = new();
}

/// <summary><c>%LOCALAPPDATA%\FinestSteelCalculator\upgrade_state.json</c>: viimase uuenduse muudatused, profiilivalik ootel,
/// esimese käivituse impordiküsimuse vastus ja „Taasta vana” märge.</summary>
public sealed class ConfigUpgradeState
{
    [JsonPropertyName("schema")] public int Schema { get; set; } = 1;
    [JsonPropertyName("config_dir")] public string ConfigDir { get; set; } = string.Empty;
    [JsonPropertyName("from_version")] public string FromVersion { get; set; } = string.Empty;
    [JsonPropertyName("to_version")] public string ToVersion { get; set; } = string.Empty;
    [JsonPropertyName("last_run")] public string LastRun { get; set; } = string.Empty;
    [JsonPropertyName("backup")] public string Backup { get; set; } = string.Empty;
    /// <summary>Uuenduse-eelne varukoopia (zip), millega algas praegu ootel olev lõikeaja profiilivalik. Kui ootel valikuga
    /// konfiguratsiooni uuendatakse veel kord (2.7.16 dialoog jäi vastamata, siis 2.7.17 esimene käivitus), jääb see alles ja
    /// „Taasta vana” taastab selle, mitte hilisemat (juba 2.7.16 seisu sisaldavat) varukoopiat. Tühi = ootel valikut pole või
    /// varukoopia ei ole teada (siis uusim uuenduse-eelne).</summary>
    [JsonPropertyName("pending_backup")] public string PendingBackup { get; set; } = string.Empty;
    [JsonPropertyName("profile_choice_pending")] public bool ProfileChoicePending { get; set; }
    [JsonPropertyName("pending_machines")] public List<string> PendingMachines { get; set; } = new();
    [JsonPropertyName("cut_time_source")] public string CutTimeSource { get; set; } = "auto";
    [JsonPropertyName("profile_choice")] public Dictionary<string, string> ProfileChoice { get; set; } = new();
    [JsonPropertyName("profile_choice_at")] public string ProfileChoiceAt { get; set; } = string.Empty;
    [JsonPropertyName("declined_version")] public string DeclinedVersion { get; set; } = string.Empty;
    [JsonPropertyName("fresh_import_answer")] public string FreshImportAnswer { get; set; } = string.Empty;
    [JsonPropertyName("fresh_import_at")] public string FreshImportAt { get; set; } = string.Empty;
    [JsonPropertyName("changes")] public List<ConfigUpgradeStateChange> Changes { get; set; } = new();
    [JsonPropertyName("warnings")] public List<string> Warnings { get; set; } = new();
    [JsonPropertyName("notes")] public List<string> Notes { get; set; } = new();
    [JsonPropertyName("unknown_machines")] public List<string> UnknownMachines { get; set; } = new();

    /// <summary>null = faili pole või see on loetamatu (loetamatu fail ei peata käivitust).</summary>
    public static ConfigUpgradeState? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<ConfigUpgradeState>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
        ConfigFileExchange.ReplaceFile(path, JsonSerializer.Serialize(this, ConfigJson.WriteOptions));
        // ReplaceFile jätab vana oleku .backup_ koopiaks; olekufaili ajalugu pole vaja.
        foreach (var old in Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", Path.GetFileName(path) + ".backup_*"))
            try { File.Delete(old); } catch { /* jääb */ }
    }
}

public sealed class ConfigUpgradeStateChange
{
    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;
    [JsonPropertyName("machine")] public string Machine { get; set; } = string.Empty;
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("text")] public string Text { get; set; } = string.Empty;
}

/// <summary>Konfiguratsioonifailide JSON: loetav kirjutus (taane 2, eesti tähed tähtedena), UTF-8 ilma BOM-ita.</summary>
internal static class ConfigJson
{
    public static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static readonly JsonSerializerOptions CompactOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>JSON baitidest (UTF-8 BOM lubatud); vigane JSON viskab <see cref="JsonException"/>.</summary>
    public static JsonNode? Parse(byte[] bytes)
    {
        ReadOnlySpan<byte> span = bytes;
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF) span = span[3..];
        return JsonNode.Parse(Encoding.UTF8.GetString(span));
    }

    public static string Serialize(JsonNode node) => node.ToJsonString(WriteOptions);

    public static byte[] ToBytes(JsonNode node) => ConfigFileExchange.Utf8NoBom.GetBytes(Serialize(node));
}
