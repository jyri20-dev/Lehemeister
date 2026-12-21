using FinestSteelCalculator.Core.Models;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.App.Wpf.Views.Settings;

/// <summary>
/// human_factor.json muutmise reeglid Seadete vahekaardil „Lõikeaeg ja inimfaktor” (ilma WPF-ita, Ui.Smoke testib otse):
/// <list type="bullet">
/// <item>masina erand (<c>machines.&lt;id&gt;</c>) sisaldab ainult üldisest erinevaid välju: objektid võtme kaupa, massiivid tervikuna
///   (<see cref="Diff"/>, <see cref="SetMachineSection"/>) – sama reegel, millega <see cref="HumanFactorConfig.EffectiveFor"/> ühendab;</item>
/// <item>legacy-masina vahetus kaalupõhisele (ptk 2.6 samm 3, <see cref="ConvertLegacyToWeighted"/>): esimene tulemus jääb samaks;</item>
/// <item>jaotiste kontroll (vahemikud ptk 4.2 plokid 6–8, 10), vead kasutajale loetava tekstina.</item>
/// </list>
/// </summary>
public static class HumanFactorEditing
{
    /// <summary>Jaotised, mida masina erand võib üle kirjutada (JSON-võtmed masina plokis).</summary>
    public static readonly IReadOnlyList<string> OverridableSections = new[] { "activities", "sheet_classes", "part_classes", "conditions" };

    private static JsonSerializerOptions Options => HumanFactorConfig.JsonOptions;

    public static JsonNode? ToNode<T>(T value) => value == null ? null : JsonSerializer.SerializeToNode(value, Options);

    /// <summary>Erinevus <paramref name="edited"/> − <paramref name="global"/>: objektid võtme kaupa (sama väärtusega võti jääb välja),
    /// massiivid ja lihtväärtused tervikuna; kõik sama → null.</summary>
    public static JsonNode? Diff(JsonNode? global, JsonNode? edited)
    {
        if (edited is JsonObject e && global is JsonObject g)
        {
            var result = new JsonObject();
            foreach (var (key, value) in e)
            {
                var d = Diff(g[key], value);
                if (d != null) result[key] = d;
            }
            return result.Count > 0 ? result : null;
        }
        return Same(global, edited) ? null : edited?.DeepClone();
    }

    public static bool Same(JsonNode? a, JsonNode? b)
        => (a == null && b == null) || (a != null && b != null && a.ToJsonString() == b.ToJsonString());

    /// <summary>Masina ploki jaotis <paramref name="section"/> (activities, sheet_classes, part_classes, conditions) = erinevus üldisest;
    /// sama → jaotis eemaldatakse plokist (pärib üldise). Plokk luuakse vajadusel.</summary>
    public static void SetMachineSection<T>(HumanFactorConfig cfg, string machineId, string section, T edited, T global)
    {
        var diff = Diff(ToNode(global), ToNode(edited));
        var block = cfg.BlockFor(machineId);
        if (block == null)
        {
            if (diff == null) return;
            block = new HumanFactorMachineBlock();
            cfg.Machines[machineId] = block;
        }
        block.Overrides ??= new Dictionary<string, JsonElement>();
        if (diff == null) block.Overrides.Remove(section);
        else block.Overrides[section] = JsonSerializer.SerializeToElement(diff, Options);
        if (block.Overrides.Count == 0) block.Overrides = null;
    }

    /// <summary>Masina erandi väljad teed pidi (nt „activities.sheet_search.min_per_sheet_type”, „sheet_classes”) – kasutajale näitamiseks.</summary>
    public static List<string> OverridePaths(HumanFactorConfig cfg, string? machineId)
    {
        var paths = new List<string>();
        var block = cfg.BlockFor(machineId);
        if (block?.Overrides == null) return paths;
        foreach (var (key, value) in block.Overrides.OrderBy(k => k.Key, StringComparer.Ordinal))
            Collect(JsonSerializer.SerializeToNode(value), key, paths);
        return paths;

        static void Collect(JsonNode? node, string path, List<string> into)
        {
            if (node is JsonObject o && o.Count > 0)
                foreach (var (k, v) in o) Collect(v, path + "." + k, into);
            else into.Add(path);
        }
    }

    /// <summary>
    /// Legacy-masina vahetus kaalupõhisele (ptk 2.6 samm 3): masina plokk saab <c>mode: weighted</c> ja erandid nii, et sama töö
    /// koguaeg (<c>JobTime.TotalMin</c>) jääb samaks:
    /// <list type="bullet">
    /// <item><c>sheet_load_min</c> → kõigi lehe klasside τ;</item>
    /// <item><c>sheet_unload_min</c> → <c>skeleton_remove</c> (vana väli oli mahavõtt + restvõre): tingimus factor 0, add_s = min·60,
    ///   sest restvõre ja peale panemine kasutavad sama klassitabelit; lehe mahavõtt korjatakse paletilt (0);</item>
    /// <item><c>table_clean_min</c> → kõik paksusklassid (süvapuhastus 0);</item>
    /// <item><c>pallet_change_min</c> &gt; 0 → <c>sheet_cycle_s</c> = min·60 (nüüd masinaaeg; paletivahetajata masinal ka
    ///   <c>sheet_cycle_with_manual_load</c>), 0 → masina lehe tsükkel jääb (legacy-s kehtis see juba);</item>
    /// <item><c>per_part_s</c> → <c>extra_s_per_part</c>, detaili klasside ajad 0;</item>
    /// <item>tegevused, mida 2.7.15 valemis polnud (lehe otsimine ja ettevalmistus, mikrosillad, tõsteabivahend, sorteerimine), välja;
    ///   masina tingimused = ainult ülal nimetatud (üldised tingimused ei muuda tulemust).</item>
    /// </list>
    /// Tagastab hoiatused (nt paletivahetus nüüd masinaajas). <c>machines.json</c> <c>handling_*</c> = 0 kirjutab kutsuja
    /// (<c>HumanFactorRepository.SyncLegacyToMachines</c>).
    /// </summary>
    public static List<string> ConvertLegacyToWeighted(HumanFactorConfig cfg, string machineId)
    {
        var warnings = new List<string>();
        var block = cfg.BlockFor(machineId) ?? throw new InvalidOperationException($"Masinal {machineId} pole human_factor.json-is plokki.");
        if (!cfg.IsLegacy(machineId)) throw new InvalidOperationException($"Masin {machineId} ei ole legacy-režiimis.");
        var legacy = block.Legacy ?? new HumanFactorLegacy();
        var eff = cfg.EffectiveFor(machineId);
        var side = eff.MachineSide ?? new HumanFactorMachineSide();
        double load = NonNegative(legacy.SheetLoadMin), unload = NonNegative(legacy.SheetUnloadMin), clean = NonNegative(legacy.TableCleanMin);
        double pallet = NonNegative(legacy.PalletChangeMin), perPart = NonNegative(legacy.PerPartS);

        // Tegevused (üldisest), siis 2.7.15 valemi järgi.
        var activities = (eff.Activities ?? new HumanFactorActivities());
        var act = JsonSerializer.Deserialize<HumanFactorActivities>(JsonSerializer.Serialize(activities, Options), Options)!;
        act.SheetSearch.Enabled = false;
        act.SheetPrepare.Enabled = false;
        act.SheetLoad.Enabled = true;
        act.SheetLoad.ClassTable = HumanFactorActivity.SheetClassesTable;
        act.SheetUnload.Enabled = true;
        act.SheetUnload.UnloadMode = HumanFactorActivity.UnloadPickOnPallet;
        act.SkeletonRemove.Enabled = true;
        act.SkeletonRemove.ClassTable = HumanFactorActivity.SheetClassesTable;
        act.TableClean.Enabled = true;
        act.TableClean.ByThickness = (act.TableClean.ByThickness is { Count: > 0 } steps ? steps : new List<HumanFactorThicknessStep> { new() })
            .Select(s => new HumanFactorThicknessStep { MaxMm = s.MaxMm, MinPerSheet = clean }).ToList();
        if (act.TableClean.ByThickness[^1].MaxMm != null) act.TableClean.ByThickness.Add(new HumanFactorThicknessStep { MaxMm = null, MinPerSheet = clean });
        act.TableClean.DeepCleanMin = 0;
        act.TableClean.DeepCleanEverySheets = 0;
        act.PartHandling.Enabled = true;
        act.PartHandling.ClassTable = HumanFactorActivity.PartClassesTable;
        act.PartHandling.ExtraSPerPart = perPart;
        act.MicrojointBreak.Enabled = false;
        act.LiftSetup.Enabled = false;
        act.PartSort.Enabled = false;

        // Automaatne laadur jätab lehe peale panemise 0-ks: siis läheb peale panemise aeg restvõre tingimusse.
        bool autoLoader = side.AutoLoader == true;
        var sheetClasses = (eff.SheetClasses ?? new List<HumanFactorClass>()).Select(c => CloneClass(c)).ToList();
        foreach (var c in sheetClasses) { c.Min = load; c.S = null; }
        var partClasses = (eff.PartClasses ?? new List<HumanFactorClass>()).Select(c => CloneClass(c)).ToList();
        foreach (var c in partClasses) { c.S = 0; c.Min = null; }
        var conditions = new List<HumanFactorCondition>
        {
            new() { When = new HumanFactorConditionWhen(), Activity = HumanFactorActivities.SkeletonRemoveKey, Factor = 0, AddS = (unload + (autoLoader ? load : 0)) * 60.0 },
        };
        if (autoLoader && load > 0)
            warnings.Add("automaatne laadur: 2.7.15 peale panemise aeg on restvõre real (lehe peale panemine on 0)");

        SetMachineSection(cfg, machineId, "activities", act, cfg.Activities);
        SetMachineSection(cfg, machineId, "sheet_classes", sheetClasses, cfg.SheetClasses);
        SetMachineSection(cfg, machineId, "part_classes", partClasses, cfg.PartClasses);
        SetMachineSection(cfg, machineId, "conditions", conditions, cfg.Conditions);

        block = cfg.BlockFor(machineId)!;
        block.MachineSide ??= new HumanFactorMachineSide();
        if (pallet > 0)
        {
            block.MachineSide.SheetCycleS = pallet * 60.0;
            if (side.PalletChanger != true && side.AutoLoader != true) block.MachineSide.SheetCycleWithManualLoad = true;
            warnings.Add(string.Create(CultureInfo.InvariantCulture,
                $"paletivahetus {pallet:0.##} min lehe kohta on nüüd masinaaeg (lehe tsükkel {pallet * 60:0.#} s), mitte inimfaktor"));
        }
        block.Mode = HumanFactorConfig.ModeWeighted;
        block.Legacy = null;
        return warnings;
    }

    private static HumanFactorClass CloneClass(HumanFactorClass c) => new()
    {
        Id = c.Id, Label = c.Label, MaxKg = c.MaxKg, Persons = c.Persons, Min = c.Min, S = c.S, Lift = c.Lift, SizeMaxMm = c.SizeMaxMm,
    };

    private static double NonNegative(double v) => double.IsFinite(v) && v > 0 ? v : 0;

    // ── Kontroll (ptk 4.2 plokid 6–8, 10) ──────────────────────────────────

    /// <summary>Klassitabeli vead: id olemas ja kordumatu, max_kg kasvab, ainult viimasel null, inimesi ≥ 1, aeg ≥ 0 (lehe klassis
    /// min ≤ 60, detaili klassis s ≤ 600 – ptk 2.3 hoiatus, siin viga, et kirjaviga ei jääks), size_max_mm ≥ 0.</summary>
    public static List<string> ClassErrors(IReadOnlyList<HumanFactorClass> classes, bool partTable)
    {
        var errors = new List<string>();
        string table = partTable ? "Detaili klass" : "Lehe klass";
        if (classes.Count == 0) { errors.Add($"{table}: tabel on tühi (viimane klass max_kg tühi = piiramatu)."); return errors; }
        double? previous = null;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < classes.Count; i++)
        {
            var c = classes[i];
            string row = $"{table} {i + 1}";
            if (string.IsNullOrWhiteSpace(c.Id)) errors.Add($"{row}: id puudub (nt S0, P2).");
            else if (!ids.Add(c.Id.Trim())) errors.Add($"{row}: id „{c.Id}” kordub.");
            bool last = i == classes.Count - 1;
            if (last && c.MaxKg != null) errors.Add($"{row}: viimasel klassil peab max kg olema tühi (piiramatu).");
            if (!last && c.MaxKg == null) errors.Add($"{row}: max kg võib tühi olla ainult viimasel klassil.");
            if (c.MaxKg is double kg)
            {
                if (!(kg > 0)) errors.Add($"{row}: max kg peab olema > 0.");
                if (previous is double p && kg <= p) errors.Add($"{row}: max kg peab kasvama ({Fmt(p)} → {Fmt(kg)}).");
                previous = kg;
            }
            if (c.Persons < 1 || c.Persons > 10) errors.Add($"{row}: inimesi peab olema 1…10.");
            double time = partTable ? c.S ?? 0 : c.Min ?? 0;
            double max = partTable ? 600 : 60;
            if (!(time >= 0 && time <= max)) errors.Add($"{row}: aeg peab olema 0…{Fmt(max)} {(partTable ? "s" : "min")}.");
            if (c.SizeMaxMm is double size && !(size >= 0)) errors.Add($"{row}: suurim mõõt peab olema ≥ 0 mm või tühi.");
        }
        return errors;
    }

    /// <summary>Paksuse astmete vead (laua puhastus, kasutus): max_mm kasvab, ainult viimasel tühi, väärtus vahemikus.</summary>
    public static List<string> StepErrors(IReadOnlyList<(double? MaxMm, double Value)> steps, string label, double min, double max, string unit)
    {
        var errors = new List<string>();
        if (steps.Count == 0) { errors.Add($"{label}: vähemalt üks rida (viimane max mm tühi)."); return errors; }
        double? previous = null;
        for (int i = 0; i < steps.Count; i++)
        {
            var (maxMm, value) = steps[i];
            string row = $"{label} rida {i + 1}";
            bool last = i == steps.Count - 1;
            if (!last && maxMm == null) errors.Add($"{row}: max mm võib tühi olla ainult viimasel real.");
            if (maxMm is double m)
            {
                if (!(m > 0)) errors.Add($"{row}: max mm peab olema > 0.");
                if (previous is double p && m <= p) errors.Add($"{row}: max mm peab kasvama.");
                previous = m;
            }
            if (!(value >= min && value <= max)) errors.Add($"{row}: väärtus peab olema {Fmt(min)}…{Fmt(max)} {unit}.");
        }
        return errors;
    }

    /// <summary>Tingimuste vead: tegevus teada, tegur 0…10, add_s 0…600, paksus ja kaal ≥ 0, min ≤ max.</summary>
    public static List<string> ConditionErrors(IReadOnlyList<HumanFactorCondition> conditions)
    {
        var errors = new List<string>();
        for (int i = 0; i < conditions.Count; i++)
        {
            var c = conditions[i];
            string row = $"Tingimus {i + 1}";
            if (!HumanFactorActivities.Keys.Contains(c.Activity?.Trim() ?? string.Empty)) errors.Add($"{row}: tundmatu tegevus „{c.Activity}”.");
            if (!(c.Factor >= 0 && c.Factor <= 10)) errors.Add($"{row}: tegur peab olema 0…10.");
            if (!(c.AddS >= 0 && c.AddS <= 600)) errors.Add($"{row}: lisaaeg peab olema 0…600 s.");
            var w = c.When ?? new HumanFactorConditionWhen();
            foreach (var v in new[] { w.MinThicknessMm, w.MaxThicknessMm, w.MinPartKg, w.MaxPartKg })
                if (v is double d && !(d >= 0)) errors.Add($"{row}: paksus ja kaal peavad olema ≥ 0.");
            if (w.MinThicknessMm is double a && w.MaxThicknessMm is double b && a > b) errors.Add($"{row}: paksus min > max.");
            if (w.MinPartKg is double c1 && w.MaxPartKg is double c2 && c1 > c2) errors.Add($"{row}: kaal min > max.");
        }
        return errors;
    }

    /// <summary>Masina vaikelehtede vead: w, h &gt; 0, max_mm ainult viimasel tühi ja kasvab.</summary>
    public static List<string> DefaultSheetErrors(IReadOnlyList<HumanFactorDefaultSheet> sheets)
    {
        var errors = new List<string>();
        double? previous = null;
        for (int i = 0; i < sheets.Count; i++)
        {
            var s = sheets[i];
            string row = $"Vaikeleht {i + 1}";
            if (!(s.W > 0) || !(s.H > 0)) errors.Add($"{row}: laius ja kõrgus peavad olema > 0 mm.");
            if (i < sheets.Count - 1 && s.MaxMm == null) errors.Add($"{row}: max mm võib tühi olla ainult viimasel real.");
            if (s.MaxMm is double m)
            {
                if (!(m > 0)) errors.Add($"{row}: max mm peab olema > 0.");
                if (previous is double p && m <= p) errors.Add($"{row}: max mm peab kasvama.");
                previous = m;
            }
        }
        return errors;
    }

    /// <summary>Failinime mustrite vead: regex kehtiv, liik material või thickness.</summary>
    public static List<string> FilenamePatternErrors(IReadOnlyList<HumanFactorFilenamePattern> patterns)
    {
        var errors = new List<string>();
        for (int i = 0; i < patterns.Count; i++)
        {
            var p = patterns[i];
            string row = $"Failinime muster {i + 1}";
            try { _ = new Regex(p.Regex ?? string.Empty, RegexOptions.None, TimeSpan.FromMilliseconds(200)); }
            catch (ArgumentException) { errors.Add($"{row}: „{p.Regex}” ei ole kehtiv regulaaravaldis."); }
            if (string.IsNullOrWhiteSpace(p.Regex)) errors.Add($"{row}: muster puudub.");
            if (p.Kind?.Trim() is not ("material" or "thickness")) errors.Add($"{row}: liik peab olema material või thickness.");
        }
        return errors;
    }

    private static string Fmt(double v) => v.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');
}
