using System.Globalization;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// <c>ConfigData\human_factor.json</c> (2.7.16 spetsifikatsioon ptk 2.2, 2.3, 2.6): laadimine, kontroll, migratsioon 2.7.15
/// <c>machines.json</c> <c>handling_*</c> väljadest ilma andmekaota, atomaarne salvestus varukoopiaga, eksport ja import.
/// <list type="bullet">
/// <item>Faili ei tarnita: puuduv fail luuakse <see cref="HumanFactorConfig.Defaults"/>-ist + migratsioon.</item>
/// <item>Vigane fail (<see cref="ValidateJson"/> viga) jääb kasutamata ja muutmata: rakendus kasutab vaikeväärtusi (koos mälus tehtud
///   migratsiooniga, et 2.7.15 ajad ei kaoks) ja logib hoiatuse.</item>
/// <item>Migratsioon käib iga laadimise juures (ka olemasoleva faili korral): masin, millel on <c>handling_*</c> &gt; 0, ploki
///   <c>mode</c> puudub ja <c>migrated_from.machines</c> teda ei sisalda, saab <c>"mode":"legacy"</c> ploki täpselt samade väärtustega.
///   Teine laadimine ei muuda midagi.</item>
/// </list>
/// Monitori ega võrku see klass ei puutu.
/// </summary>
public static class HumanFactorRepository
{
    public const string FileName = "human_factor.json";
    public const int BackupsKept = 10;
    /// <summary>Versioon, millest <c>handling_*</c> väärtused pärinevad (<c>migrated_from.app_version</c>).</summary>
    public const string MigrationAppVersion = "2.7.15";

    private static readonly string[] UnloadModes = { HumanFactorActivity.UnloadPickOnPallet, HumanFactorActivity.UnloadWholeSheet };
    private static readonly string[] CountModes = { HumanFactorEstimate.ModeCeil, HumanFactorEstimate.ModeFractional };
    private static readonly string[] FinalCheckModes = { "on_change", "always", "warnings_only" };
    private static readonly string[] ClassTables = { HumanFactorActivity.SheetClassesTable, HumanFactorActivity.PartClassesTable };
    private static readonly string[] MachineModes = { HumanFactorConfig.ModeWeighted, HumanFactorConfig.ModeLegacy };
    private static readonly JsonDocumentOptions DocOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private const string UtilizationDefaultNote = "lehtede hinnang kasutab vaikeväärtusi (≤ 10 mm 67 %, ≤ 20 mm 58 %, üle selle 30 %)";

    public static string PathIn(string configDir) => Path.Combine(configDir, FileName);

    // ─── Laadimine ───────────────────────────────────────────────────────────

    /// <summary>Laeb seadistuse. <paramref name="machines"/> = KÕIK masinad (<c>ISettingsRepository.LoadMachinesAsync()</c>), mitte
    /// <c>SharedState.Machines</c> (ainult aktiivsed): peidetud masina <c>handling_*</c> jääks muidu migreerimata.
    /// <list type="bullet">
    /// <item>fail puudub → <see cref="HumanFactorConfig.Defaults"/> + migratsioon + atomaarne salvestus;</item>
    /// <item>fail vigane → vaikeväärtused (+ migratsioon ainult mälus) ja hoiatus, faili üle ei kirjutata;</item>
    /// <item>fail korras → kontrolli hoiatused + migratsioon; muutuse korral salvestus varukoopiaga.</item>
    /// </list>
    /// Tagastab seadistuse ja logiread (hoiatused, loomine, migratsioon).</summary>
    public static async Task<(HumanFactorConfig Config, IReadOnlyList<string> Warnings)> LoadAsync(string configDir,
        IReadOnlyList<MachineConfig> machines, CancellationToken ct = default)
    {
        machines ??= Array.Empty<MachineConfig>();
        var warnings = new List<string>();
        string path = PathIn(configDir);

        if (!File.Exists(path))
        {
            var created = HumanFactorConfig.Defaults();
            var migrated = Migrate(created, machines);
            string text = $"{FileName} puudus: loodud vaikeväärtustest (ajad on hinnangud, kinnitamata)";
            if (migrated.Count > 0)
                text += $"; legacy-režiimi migreeriti {string.Join(", ", migrated)} (machines.json handling_* samade väärtustega)";
            try
            {
                await SaveAsync(configDir, created, ct);
                warnings.Add(text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add(text + $"; faili ei saanud salvestada: {ex.Message}");
            }
            return (created, warnings);
        }

        string json = await File.ReadAllTextAsync(path, Encoding.UTF8, ct);
        var issues = ValidateJson(json, machines);
        var errors = issues.Where(i => i.Severity == Severity.Error).ToList();
        if (errors.Count > 0)
        {
            var fallback = HumanFactorConfig.Defaults();
            var migrated = Migrate(fallback, machines);
            warnings.Add($"{FileName} on vigane, kasutan vaikeväärtusi (faili üle ei kirjutatud): "
                         + string.Join("; ", errors.Select(e => $"{e.Source}: {e.Message}"))
                         + (migrated.Count > 0 ? $"; masinate {string.Join(", ", migrated)} handling_* väärtused kehtivad legacy-režiimis (ainult mälus)" : ""));
            warnings.AddRange(issues.Where(i => i.Severity != Severity.Error).Select(i => i.ToString()));
            return (fallback, warnings);
        }

        var cfg = HumanFactorConfig.FromJson(json);
        warnings.AddRange(issues.Select(i => i.ToString()));
        var done = Migrate(cfg, machines);
        if (done.Count > 0)
        {
            await SaveAsync(configDir, cfg, ct);
            warnings.Add($"{FileName}: legacy-režiimi migreeriti {string.Join(", ", done)} (machines.json handling_* samade väärtustega; varukoopia tehtud)");
        }
        return (cfg, warnings);
    }

    /// <summary>Migratsioon (ptk 2.6 samm 1), muudab <paramref name="cfg"/>-d kohapeal: masin, millel on mõni <c>handling_*</c> &gt; 0,
    /// ploki <c>mode</c> puudub ja <c>migrated_from.machines</c> teda ei sisalda, saab <c>"mode":"legacy"</c> ja <c>"legacy":{…}</c>
    /// täpselt praeguste väärtustega (olemasolev plokk, nt <c>machine_side</c>, jääb alles). <c>migrated_from</c> täidetakse
    /// (<c>source</c>, <c>date</c>, <c>app_version</c> 2.7.15, <c>machines[]</c>). Tagastab migreeritud masinate id-d.</summary>
    public static IReadOnlyList<string> Migrate(HumanFactorConfig cfg, IReadOnlyList<MachineConfig> machines, DateTime? now = null)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        var done = new List<string>();
        cfg.Machines ??= new Dictionary<string, HumanFactorMachineBlock>(StringComparer.Ordinal);
        foreach (var machine in machines ?? Array.Empty<MachineConfig>())
        {
            if (!cfg.IsMigrationPending(machine)) continue; // handling_* > 0, mode puudub, pole migrated_from-is
            var block = cfg.BlockFor(machine.Id);
            if (block == null)
            {
                block = new HumanFactorMachineBlock();
                cfg.Machines[machine.Id] = block;
            }
            block.Mode = HumanFactorConfig.ModeLegacy;
            block.Legacy = HumanFactorLegacy.FromMachine(machine);
            done.Add(machine.Id);
        }
        if (done.Count > 0)
        {
            cfg.MigratedFrom ??= new HumanFactorMigration { Source = HumanFactorMigration.HandlingSource, AppVersion = MigrationAppVersion };
            cfg.MigratedFrom.Date = (now ?? DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            cfg.MigratedFrom.Machines ??= new List<string>();
            foreach (var id in done)
                if (!cfg.MigratedFrom.Machines.Contains(id, StringComparer.OrdinalIgnoreCase)) cfg.MigratedFrom.Machines.Add(id);
        }
        return done;
    }

    /// <summary>Kas masinal on mõni 2.7.15 käsitsemisaeg (<c>handling_*</c> &gt; 0).</summary>
    public static bool HasHandling(MachineConfig m) => HumanFactorLegacy.HasValues(m);

    // ─── Salvestus, eksport, import ──────────────────────────────────────────

    /// <summary>Kontrollib ja salvestab atomaarselt (ajutine fail + asendus). Olemasolevast failist jääb varukoopia
    /// <c>human_factor.json.backup_&lt;aeg&gt;</c>, alles jäetakse <see cref="BackupsKept"/> viimast. Vigast seadistust ei salvestata
    /// (<see cref="InvalidOperationException"/>).</summary>
    public static async Task SaveAsync(string configDir, HumanFactorConfig cfg, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        string json = SerializeChecked(cfg);
        await SharedConfiguration.SaveAsync(configDir, FileName, json, ct);
        Directory.CreateDirectory(configDir);
        string path = PathIn(configDir);
        if (File.Exists(path))
        {
            string backup = path + ".backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            for (int i = 1; File.Exists(backup); i++)
                backup = path + ".backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) + "_" + i.ToString(CultureInfo.InvariantCulture);
            File.Copy(path, backup);
            foreach (var old in Directory.GetFiles(configDir, FileName + ".backup_*").OrderByDescending(f => f, StringComparer.Ordinal).Skip(BackupsKept))
                File.Delete(old);
        }
        await WriteAtomicAsync(path, json, ct);
    }

    /// <summary>Ekspordib seadistuse faili (kontroll, atomaarne kirjutus; varukoopiat ei tehta).</summary>
    public static Task ExportAsync(HumanFactorConfig cfg, string path, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        string json = SerializeChecked(cfg);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        return WriteAtomicAsync(path, json, ct);
    }

    /// <summary>Impordib faili: kontroll (<see cref="ValidateJson"/>) → vea korral <c>Config = null</c> ja fail jääb puutumata;
    /// muidu varukoopia + atomaarne asendus (<see cref="SaveAsync"/>). Migratsiooni siin ei tehta (järgmine <see cref="LoadAsync"/> teeb).</summary>
    public static async Task<(HumanFactorConfig? Config, IReadOnlyList<ValidationIssue> Issues)> ImportAsync(string configDir, string path,
        IReadOnlyList<MachineConfig>? machines = null, CancellationToken ct = default)
    {
        string json = await File.ReadAllTextAsync(path, Encoding.UTF8, ct);
        var issues = ValidateJson(json, machines);
        if (issues.Any(i => i.Severity == Severity.Error)) return (null, issues);
        var cfg = HumanFactorConfig.FromJson(json);
        await SaveAsync(configDir, cfg, ct);
        return (cfg, issues);
    }

    private static string SerializeChecked(HumanFactorConfig cfg)
    {
        string json = cfg.ToJson().Replace("\r\n", "\n") + "\n";
        var errors = ValidateJson(json).Where(i => i.Severity == Severity.Error).ToList();
        if (errors.Count > 0)
            throw new InvalidOperationException($"{FileName} ei salvestatud, seadistus on vigane: " + string.Join("; ", errors.Select(e => $"{e.Source}: {e.Message}")));
        return json;
    }

    private static async Task WriteAtomicAsync(string path, string json, CancellationToken ct)
    {
        string tmp = path + ".tmp_" + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllTextAsync(tmp, json, new UTF8Encoding(false), ct);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    // ─── machines.json sünkroon ──────────────────────────────────────────────

    /// <summary>Kirjutab legacy-plokkide väärtused masinate <c>Handling*</c> väljadesse (fassaad <c>HumanFactor.*</c> ja
    /// <c>machines.json</c> jäävad samaks mis <c>human_factor.json</c>) ja kaalupõhisel masinal <c>Handling*</c> = 0 (uus mudel ja fassaad
    /// ei loe topelt). Muudab antud objekte kohapeal ja tagastab sama loendi. Masin, millel ploki <c>mode</c> puudub, <c>handling_*</c> &gt; 0
    /// ja mis pole <c>migrated_from</c>-is (migratsioon veel tegemata), jäetakse puutumata – andmeid ei kustutata.
    /// <para><b>Salvestab kutsuja</b> (laine 2) <c>ISettingsRepository.SaveMachinesAsync(kõik, backup: true)</c>-ga <b>täisloendiga</b>:
    /// <c>LoadMachinesAsync()</c> → see meetod → salvestus. <c>SharedState.Machines</c> on ainult aktiivsed masinad ja
    /// <c>SaveMachinesAsync</c> kirjutab ainult antud loendi – sellega salvestamine kustutaks peidetud/väljalülitatud masinad failist.</para></summary>
    public static IReadOnlyList<MachineConfig> SyncLegacyToMachines(HumanFactorConfig cfg, IReadOnlyList<MachineConfig> machines)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        foreach (var m in machines ?? Array.Empty<MachineConfig>())
        {
            if (m == null) continue;
            if (cfg.IsLegacy(m.Id))
            {
                var legacy = cfg.BlockFor(m.Id)?.Legacy ?? new HumanFactorLegacy();
                m.HandlingSheetLoadMin = legacy.SheetLoadMin;
                m.HandlingSheetUnloadMin = legacy.SheetUnloadMin;
                m.HandlingTableCleanMin = legacy.TableCleanMin;
                m.HandlingPalletChangeMin = legacy.PalletChangeMin;
                m.HandlingPerPartS = legacy.PerPartS;
                continue;
            }
            if (cfg.IsMigrationPending(m)) continue; // migratsioon tegemata: handling_* on veel ainus koht, kus väärtused on
            m.HandlingSheetLoadMin = 0;
            m.HandlingSheetUnloadMin = 0;
            m.HandlingTableCleanMin = 0;
            m.HandlingPalletChangeMin = 0;
            m.HandlingPerPartS = 0;
        }
        return machines ?? Array.Empty<MachineConfig>();
    }

    // ─── Kontroll (ptk 2.3) ──────────────────────────────────────────────────

    /// <summary>Kontrollib faili teksti. <b>Viga</b> (fail jääb kasutamata): vigane JSON või tüüp, <c>schema</c> ≠ finest.human_factor,
    /// <c>version</c> ≠ 1, negatiivne aeg/tegur, klasside <c>max_kg</c> ei kasva, viimasel klassil pole <c>max_kg: null</c>, tühi klassitabel
    /// või juurtasemel puuduv/<c>null</c> <c>sheet_classes</c>/<c>part_classes</c> (masina plokis puuduv = pärib),
    /// <c>unload_mode</c>, <c>sheet_count_mode</c>, <c>final_check.mode</c>, masina <c>mode</c> või <c>class_table</c> tundmatu,
    /// <c>utilization_by_thickness</c> pct ∉ (0, 100], vaikelehe mõõt ≤ 0, legacy-režiim ilma <c>legacy</c> plokita.
    /// <b>Hoiatus</b>: lehe kohta üle 60 min või detaili kohta üle 600 s, tundmatu masina id (kui <paramref name="machines"/> on antud),
    /// tundmatu tegevus <c>conditions</c>-is, vaikeleht suurem kui masina <c>bed_*</c>, <c>utilization_by_thickness</c> puudub või on tühi
    /// (hinnang kasutab vaiketabelit 67 / 58 / 30 %), <c>final_check.require</c> ilma <c>material</c>/<c>thickness</c>-ita (lõppkontroll
    /// kontrollib neid alati).</summary>
    public static IReadOnlyList<ValidationIssue> ValidateJson(string json) => ValidateJson(json, null);

    /// <summary><see cref="ValidateJson(string)"/> + masinapõhised hoiatused: tundmatu masina id ja vaikeleht suurem kui masina
    /// <c>bed_*</c> (<paramref name="machines"/> null = neid ei kontrollita).</summary>
    public static IReadOnlyList<ValidationIssue> ValidateJson(string json, IReadOnlyList<MachineConfig>? machines)
    {
        var issues = new List<ValidationIssue>();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json ?? string.Empty, DocOptions); }
        catch (JsonException ex)
        {
            issues.Add(Error("", $"JSON parsimise viga: {ex.Message}"));
            return issues;
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                issues.Add(Error("", "juur peab olema JSON-objekt"));
                return issues;
            }
            if (!root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.String || schema.GetString() != HumanFactorConfig.SchemaName)
                issues.Add(Error("schema", $"peab olema „{HumanFactorConfig.SchemaName}”"));
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out int v) || v != HumanFactorConfig.CurrentVersion)
                issues.Add(Error("version", $"versioon {(root.TryGetProperty("version", out var vv) ? vv.GetRawText() : "puudub")} ei ole toetatud (toetatud: {HumanFactorConfig.CurrentVersion})"));

            HumanFactorConfig? typed = null;
            try { typed = HumanFactorConfig.FromJson(json!); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or FormatException)
            {
                issues.Add(Error("", $"väärtuse tüüp on vale: {ex.Message}"));
            }

            CheckNegative(root, "", issues);
            CheckSections(root, "", issues);

            if (root.TryGetProperty("machines", out var machinesElement) && machinesElement.ValueKind != JsonValueKind.Null)
            {
                if (machinesElement.ValueKind != JsonValueKind.Object)
                    issues.Add(Error("machines", "peab olema objekt (masina id → plokk)"));
                else
                    foreach (var prop in machinesElement.EnumerateObject())
                    {
                        string p = $"machines.{prop.Name}";
                        if (machines != null && !machines.Any(m => string.Equals(m.Id?.Trim(), prop.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                            issues.Add(Warning(p, $"tundmatu masina id „{prop.Name}” (machines.json-is sellist masinat pole)"));
                        if (prop.Value.ValueKind != JsonValueKind.Object)
                        {
                            issues.Add(Error(p, "masina plokk peab olema objekt"));
                            continue;
                        }
                        CheckMachineBlock(prop.Value, p, issues);
                        CheckSections(prop.Value, p + ".", issues);
                    }
            }

            if (typed != null && machines != null)
                foreach (var m in machines)
                {
                    if (m == null || string.IsNullOrWhiteSpace(m.Id) || m.BedWidthMm <= 0 || m.BedHeightMm <= 0) continue;
                    var eff = typed.EffectiveFor(m.Id);
                    var sheets = new List<(double W, double H)>();
                    if (eff.Estimate?.DefaultSheets is { Count: > 0 } list) sheets.AddRange(list.Select(d => (d.W, d.H)));
                    else if (Core.Services.JobTime.TryParseSheet(eff.Estimate?.DefaultSheet, out double w, out double h)) sheets.Add((w, h));
                    foreach (var (w2, h2) in sheets.Distinct())
                        if (w2 > 0 && h2 > 0 && !((w2 <= m.BedWidthMm && h2 <= m.BedHeightMm) || (h2 <= m.BedWidthMm && w2 <= m.BedHeightMm)))
                            issues.Add(Warning($"machines.{m.Id}.estimate",
                                string.Create(CultureInfo.InvariantCulture, $"vaikeleht {w2:0.#}×{h2:0.#} on suurem kui masina laud {m.BedWidthMm:0.#}×{m.BedHeightMm:0.#} (machines.json bed_*; lõppkontroll H23)")));
                }
        }
        return issues;
    }

    private static void CheckMachineBlock(JsonElement block, string p, List<ValidationIssue> issues)
    {
        string? mode = null;
        if (block.TryGetProperty("mode", out var modeEl) && modeEl.ValueKind != JsonValueKind.Null)
        {
            mode = modeEl.ValueKind == JsonValueKind.String ? modeEl.GetString() : modeEl.GetRawText();
            if (!MachineModes.Contains(mode))
                issues.Add(Error(p + ".mode", $"„{mode}” ei ole lubatud ({string.Join(", ", MachineModes)})"));
        }
        bool hasLegacy = block.TryGetProperty("legacy", out var legacy) && legacy.ValueKind == JsonValueKind.Object;
        if (mode == HumanFactorConfig.ModeLegacy && !hasLegacy)
            issues.Add(Error(p + ".legacy", "legacy-režiimil puudub plokk „legacy” (sheet_load_min, sheet_unload_min, table_clean_min, pallet_change_min, per_part_s)"));
        if (hasLegacy)
            foreach (var prop in legacy.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Number) continue;
                double value = prop.Value.GetDouble();
                if (prop.Name == "per_part_s") WarnPart(value, $"{p}.legacy.per_part_s", issues);
                else WarnSheet(value, $"{p}.legacy.{prop.Name}", issues);
            }
    }

    /// <summary>Jaotised, mis võivad olla nii globaalsed kui masina plokis (puuduv jaotis = kontrollimata).</summary>
    private static void CheckSections(JsonElement obj, string prefix, List<ValidationIssue> issues)
    {
        if (obj.TryGetProperty("activities", out var activities) && activities.ValueKind == JsonValueKind.Object)
            foreach (var a in activities.EnumerateObject())
            {
                if (a.Value.ValueKind != JsonValueKind.Object) continue;
                string p = $"{prefix}activities.{a.Name}";
                if (a.Value.TryGetProperty("class_table", out var table) && table.ValueKind != JsonValueKind.Null
                    && (table.ValueKind != JsonValueKind.String || !ClassTables.Contains(table.GetString())))
                    issues.Add(Error(p + ".class_table", $"tundmatu klassitabel {table.GetRawText()} ({string.Join(", ", ClassTables)})"));
                if (a.Value.TryGetProperty("unload_mode", out var unload) && unload.ValueKind != JsonValueKind.Null
                    && (unload.ValueKind != JsonValueKind.String || !UnloadModes.Contains(unload.GetString())))
                    issues.Add(Error(p + ".unload_mode", $"{unload.GetRawText()} ei ole lubatud ({string.Join(", ", UnloadModes)})"));
                foreach (var key in new[] { "min_per_sheet_type", "min_per_sheet", "deep_clean_min" })
                    if (a.Value.TryGetProperty(key, out var num) && num.ValueKind == JsonValueKind.Number) WarnSheet(num.GetDouble(), $"{p}.{key}", issues);
                foreach (var key in new[] { "extra_s_per_part", "s_per_microjoint", "s_per_part_type_per_sheet" })
                    if (a.Value.TryGetProperty(key, out var num) && num.ValueKind == JsonValueKind.Number) WarnPart(num.GetDouble(), $"{p}.{key}", issues);
                if (a.Value.TryGetProperty("by_thickness", out var steps) && steps.ValueKind == JsonValueKind.Array)
                {
                    int i = 0;
                    foreach (var step in steps.EnumerateArray())
                    {
                        if (step.ValueKind == JsonValueKind.Object && step.TryGetProperty("min_per_sheet", out var m) && m.ValueKind == JsonValueKind.Number)
                            WarnSheet(m.GetDouble(), $"{p}.by_thickness[{i}].min_per_sheet", issues);
                        i++;
                    }
                }
            }

        CheckClasses(obj, "sheet_classes", prefix, partTable: false, issues);
        CheckClasses(obj, "part_classes", prefix, partTable: true, issues);

        if (obj.TryGetProperty("conditions", out var conditions) && conditions.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (var c in conditions.EnumerateArray())
            {
                if (c.ValueKind == JsonValueKind.Object && c.TryGetProperty("activity", out var act))
                {
                    string name = act.ValueKind == JsonValueKind.String ? act.GetString() ?? "" : act.GetRawText();
                    if (!HumanFactorActivities.Keys.Contains(name))
                        issues.Add(Warning($"{prefix}conditions[{i}].activity", $"tundmatu tegevus „{name}” (tingimus jääb kasutamata)"));
                }
                i++;
            }
        }

        if (prefix.Length == 0)
        {
            // Juurtasemel puuduv/tühi kasutustabel: arvutus kasutab spetsifikatsiooni vaiketabelit (JobTime.Utilization), hoiatus.
            bool hasUtilization = obj.TryGetProperty("estimate", out var est) && est.ValueKind == JsonValueKind.Object
                && est.TryGetProperty("utilization_by_thickness", out var u) && u.ValueKind == JsonValueKind.Array;
            if (!hasUtilization)
                issues.Add(Warning("estimate.utilization_by_thickness", "puudub: " + UtilizationDefaultNote));
        }

        if (obj.TryGetProperty("estimate", out var estimate) && estimate.ValueKind == JsonValueKind.Object)
        {
            if (estimate.TryGetProperty("sheet_count_mode", out var mode) && mode.ValueKind != JsonValueKind.Null
                && (mode.ValueKind != JsonValueKind.String || !CountModes.Contains(mode.GetString())))
                issues.Add(Error($"{prefix}estimate.sheet_count_mode", $"{mode.GetRawText()} ei ole lubatud ({string.Join(", ", CountModes)})"));
            if (estimate.TryGetProperty("utilization_by_thickness", out var util) && util.ValueKind == JsonValueKind.Array)
            {
                if (util.GetArrayLength() == 0)
                    issues.Add(Warning($"{prefix}estimate.utilization_by_thickness", "on tühi: " + UtilizationDefaultNote));
                int i = 0;
                foreach (var step in util.EnumerateArray())
                {
                    if (step.ValueKind == JsonValueKind.Object && step.TryGetProperty("pct", out var pct)
                        && (pct.ValueKind != JsonValueKind.Number || pct.GetDouble() <= 0 || pct.GetDouble() > 100))
                        issues.Add(Error($"{prefix}estimate.utilization_by_thickness[{i}].pct", $"{pct.GetRawText()} peab olema vahemikus (0, 100]"));
                    i++;
                }
            }
            if (estimate.TryGetProperty("default_sheet", out var ds) && ds.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(ds.GetString()) && !Core.Services.JobTime.TryParseSheet(ds.GetString(), out _, out _))
                issues.Add(Error($"{prefix}estimate.default_sheet", $"„{ds.GetString()}” ei ole lehe mõõt (nt 3000x1500)"));
            if (estimate.TryGetProperty("default_sheets", out var sheets) && sheets.ValueKind == JsonValueKind.Array)
            {
                int i = 0;
                foreach (var s in sheets.EnumerateArray())
                {
                    if (s.ValueKind == JsonValueKind.Object)
                        foreach (var key in new[] { "w", "h" })
                            if (!s.TryGetProperty(key, out var dim) || dim.ValueKind != JsonValueKind.Number || dim.GetDouble() <= 0)
                                issues.Add(Error($"{prefix}estimate.default_sheets[{i}].{key}", "lehe mõõt peab olema > 0"));
                    i++;
                }
            }
        }

        if (obj.TryGetProperty("final_check", out var fc) && fc.ValueKind == JsonValueKind.Object
            && fc.TryGetProperty("mode", out var fcMode) && fcMode.ValueKind != JsonValueKind.Null
            && (fcMode.ValueKind != JsonValueKind.String || !FinalCheckModes.Contains(fcMode.GetString())))
            issues.Add(Error($"{prefix}final_check.mode", $"{fcMode.GetRawText()} ei ole lubatud ({string.Join(", ", FinalCheckModes)})"));
        // Lõppkontroll (Core FinalCheck, REQ) kontrollib materjali ja paksust alati (D7, ptk 4.2 „kahte esimest eemaldada ei saa”);
        // loendist eemaldamine ei lülita neid välja, seega hoiatus (mitte viga), et kasutaja ei eeldaks vastupidist.
        if (obj.TryGetProperty("final_check", out var fcReq) && fcReq.ValueKind == JsonValueKind.Object
            && fcReq.TryGetProperty("require", out var require) && require.ValueKind == JsonValueKind.Array)
        {
            var listed = require.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => (e.GetString() ?? string.Empty).Trim().ToLowerInvariant()).ToHashSet();
            var missing = RequiredFinalCheckFields.Where(k => !listed.Contains(k)).ToList();
            if (missing.Count > 0)
                issues.Add(Warning($"{prefix}final_check.require",
                    $"puudub {string.Join(", ", missing)}: lõppkontroll kontrollib materjali ja paksust alati (loend saab kontrolle ainult lisada)"));
        }
    }

    /// <summary>Lõppkontrolli kohustuslikud väljad (<c>final_check.require</c>; Core <c>FinalCheck</c> kontrollib neid alati).</summary>
    private static readonly string[] RequiredFinalCheckFields = { "material", "thickness" };

    /// <summary>Klassitabel. Juurtasemel (<paramref name="prefix"/> tühi) on tabel kohustuslik: puuduv või <c>null</c> tabel on viga nagu
    /// tühi tabel (muidu saaks iga klassipõhine tegevus vaikselt 0 min). Masina plokis tähendab puuduv/<c>null</c> tabel globaalse pärimist.</summary>
    private static void CheckClasses(JsonElement obj, string name, string prefix, bool partTable, List<ValidationIssue> issues)
    {
        string p = prefix + name;
        if (!obj.TryGetProperty(name, out var classes) || classes.ValueKind == JsonValueKind.Null)
        {
            if (prefix.Length == 0)
                issues.Add(Error(p, $"klassitabel puudub ({(partTable ? "detaili klassid P0…P4" : "lehe klassid S0…S3")}; viimane klass peab olema max_kg: null)"));
            return;
        }
        if (classes.ValueKind != JsonValueKind.Array)
        {
            issues.Add(Error(p, "peab olema massiiv"));
            return;
        }
        var items = classes.EnumerateArray().ToList();
        if (items.Count == 0)
        {
            issues.Add(Error(p, "klassitabel on tühi (viimane klass peab olema max_kg: null)"));
            return;
        }
        double? previous = null;
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            if (c.ValueKind != JsonValueKind.Object) { issues.Add(Error($"{p}[{i}]", "klass peab olema objekt")); continue; }
            bool last = i == items.Count - 1;
            double? maxKg = c.TryGetProperty("max_kg", out var mk) && mk.ValueKind == JsonValueKind.Number ? mk.GetDouble() : null;
            if (last && maxKg != null)
                issues.Add(Error($"{p}[{i}].max_kg", "viimasel klassil peab olema max_kg: null (piiramatu)"));
            if (!last && maxKg == null)
                issues.Add(Error($"{p}[{i}].max_kg", "max_kg: null võib olla ainult viimasel klassil (klasside max_kg peab kasvama)"));
            if (maxKg != null && previous != null && maxKg <= previous)
                issues.Add(Error($"{p}[{i}].max_kg", string.Create(CultureInfo.InvariantCulture, $"klasside max_kg peab kasvama ({previous} → {maxKg})")));
            if (maxKg != null) previous = maxKg;
            if (partTable && c.TryGetProperty("s", out var s) && s.ValueKind == JsonValueKind.Number) WarnPart(s.GetDouble(), $"{p}[{i}].s", issues);
            if (!partTable && c.TryGetProperty("min", out var m) && m.ValueKind == JsonValueKind.Number) WarnSheet(m.GetDouble(), $"{p}[{i}].min", issues);
        }
    }

    /// <summary>Negatiivne arv kuskil failis (aeg, tegur, kaal, mõõt) on viga.</summary>
    private static void CheckNegative(JsonElement element, string path, List<ValidationIssue> issues)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                    CheckNegative(prop.Value, path.Length == 0 ? prop.Name : $"{path}.{prop.Name}", issues);
                break;
            case JsonValueKind.Array:
                int i = 0;
                foreach (var item in element.EnumerateArray()) CheckNegative(item, $"{path}[{i++}]", issues);
                break;
            case JsonValueKind.Number:
                if (element.GetDouble() < 0) issues.Add(Error(path, $"negatiivne väärtus {element.GetRawText()} (ajad ja tegurid peavad olema ≥ 0)"));
                break;
        }
    }

    private static void WarnSheet(double minutes, string path, List<ValidationIssue> issues)
    {
        if (minutes > 60) issues.Add(Warning(path, string.Create(CultureInfo.InvariantCulture, $"{minutes} min lehe kohta on üle 60 min – kontrolli ühikut")));
    }

    private static void WarnPart(double seconds, string path, List<ValidationIssue> issues)
    {
        if (seconds > 600) issues.Add(Warning(path, string.Create(CultureInfo.InvariantCulture, $"{seconds} s detaili kohta on üle 600 s – kontrolli ühikut")));
    }

    private static ValidationIssue Error(string path, string message) => new(Severity.Error, Source(path), message);
    private static ValidationIssue Warning(string path, string message) => new(Severity.Warning, Source(path), message);
    private static string Source(string path) => path.Length == 0 ? FileName : $"{FileName}:{path}";
}
