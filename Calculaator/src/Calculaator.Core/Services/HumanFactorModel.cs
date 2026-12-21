using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Kaalust sõltuv inimfaktor (2.7.16 spetsifikatsioon ptk 2.1, 2.4.1, 2.4.2). Puhas arvutus ilma I/O-ta:
/// <see cref="Evaluate"/> saab seadistuse (<see cref="HumanFactorConfig"/>), masina id ja lehtedeks jaotatud töö
/// (<see cref="HumanFactorJob"/>: nestingu tegelikud lehed või hinnang, mille teeb <see cref="JobTime"/>) ning annab kümme
/// tegevust Jüri järjekorras (τ, inimminutid τ·p, masinat blokeeriv osa) ja iga minuti jaotuse lehe/detaili/töö kaupa
/// (<see cref="HumanFactorResult.Allocations"/>, millest <see cref="JobTimeBreakdown.PerPartShare"/> arvutab tüki osa).
/// <list type="bullet">
/// <item>Klass: esimene, mille <c>max_kg ≥ m</c> (null = ∞); suurim mõõt &gt; <c>size_max_mm</c> → järgmine klass (<see cref="ClassIndex"/>).</item>
/// <item>Lehe tegevused: <c>sheet_load</c>/<c>sheet_unload</c> lehe kaalu, <c>skeleton_remove</c> restvõre kaalu (leht − detailid lehel) järgi.</item>
/// <item>Blokeerimine: <c>pallet_changer == true</c> → mitte midagi; muidu peale/maha/restvõre/puhastus/detailid/mikrosillad/sorteerimine.</item>
/// <item><c>auto_loader == true</c> → <c>sheet_load</c> = 0 (rida jääb märkega „laadimine automaatne, aeg masinaajas”).</item>
/// <item><c>mode: legacy</c> → 2.7.15 valem <see cref="EvaluateLegacy"/>, bitt-täpselt sama mis <see cref="HumanFactor.Job"/>.</item>
/// </list>
/// Kõik ajad on hinnangud (TruTops Calculate'is FinEstil 0), kuni tehakse ajauuring (K4).
/// </summary>
public static class HumanFactorModel
{
    /// <summary>Klassipiiride ja paksuse võrdluse tolerants (arvutatud kaal 25,000000001 kg on veel 25 kg klassis).</summary>
    public const double Epsilon = 1e-9;

    // Legacy-read (2.7.15 valem): lehe käsitsemine kokku ja detailide käsitsemine.
    public const string LegacySheetKey = "legacy_sheet";
    public const string LegacyPartKey = "legacy_part";

    public const string NoteAutoLoader = "laadimine automaatne, aeg masinaajas";
    public const string NotePickOnPallet = "detailid korjatakse paletilt, aeg on ridadel Detailide käsitsemine ja Restvõre";
    public const string NoteDisabled = "väljas";

    /// <summary>Tegevuse silt (eesti keeles, Jüri sõnastus; ingliskeelne <paramref name="english"/> korral).</summary>
    public static string ActivityLabel(string key, bool english = false) => key switch
    {
        HumanFactorActivities.SheetSearchKey => english ? "Sheet search in stock and preparation" : "Lehe otsimine laost ja ettevalmistus",
        HumanFactorActivities.SheetPrepareKey => english ? "Sheet preparation at the machine" : "Lehe ettevalmistus masina juures",
        HumanFactorActivities.SheetLoadKey => english ? "Sheet loading" : "Lehe peale panemine",
        HumanFactorActivities.SheetUnloadKey => english ? "Sheet unloading" : "Lehe mahavõtmine",
        HumanFactorActivities.SkeletonRemoveKey => english ? "Skeleton removal" : "Restvõre eemaldamine",
        HumanFactorActivities.TableCleanKey => english ? "Table and sheet cleaning" : "Laua ja lehe koristamine",
        HumanFactorActivities.PartHandlingKey => english ? "Part handling" : "Detailide käsitsemine",
        HumanFactorActivities.MicrojointBreakKey => english ? "Breaking microjoints" : "Mikrosildade murdmine",
        HumanFactorActivities.LiftSetupKey => english ? "Lifting aid setup" : "Tõsteabivahendi seadistus",
        HumanFactorActivities.PartSortKey => english ? "Sorting part types" : "Detailitüüpide sorteerimine",
        LegacySheetKey => english ? "Sheet handling (2.7.15 model: load + unload + cleaning + pallet)" : "Lehe käsitsemine (2.7.15 mudel: peale + maha + puhastus + palett)",
        LegacyPartKey => english ? "Part handling (2.7.15 model)" : "Detailide käsitsemine (2.7.15 mudel)",
        _ => key,
    };

    /// <summary>Klassi indeks tabelis: esimene klass, mille <c>max_kg ≥ kg</c> (null = ∞; kõik väiksemad → viimane klass), siis
    /// nii mitu sammu edasi, kui suurim mõõt ületab klassi <c>size_max_mm</c>. Tühi tabel → −1.</summary>
    public static int ClassIndex(IReadOnlyList<HumanFactorClass> classes, double kg, double maxDimMm)
    {
        if (classes == null || classes.Count == 0) return -1;
        int index = classes.Count - 1;
        for (int i = 0; i < classes.Count; i++)
        {
            if (classes[i].MaxKg is not double max || kg <= max + Epsilon) { index = i; break; }
        }
        while (index < classes.Count - 1 && classes[index].SizeMaxMm is double size && maxDimMm > size + Epsilon)
            index++;
        return index;
    }

    /// <summary>Klass (null, kui tabel on tühi).</summary>
    public static HumanFactorClass? ClassFor(IReadOnlyList<HumanFactorClass> classes, double kg, double maxDimMm)
    {
        int i = ClassIndex(classes, kg, maxDimMm);
        return i >= 0 ? classes[i] : null;
    }

    /// <summary>Kaal kg: W·H·t·ρ/10⁶ (mm, g/cm³).</summary>
    public static double SheetKg(double widthMm, double heightMm, double thicknessMm, double densityGCm3)
        => widthMm * heightMm * thicknessMm * densityGCm3 / 1_000_000.0;

    /// <summary>Arvutab inimfaktori masina tegeliku seadistusega (<see cref="HumanFactorConfig.EffectiveFor"/>). Legacy-masinal
    /// (<c>machines.&lt;id&gt;.mode = legacy</c>) 2.7.15 valem.</summary>
    public static HumanFactorResult Evaluate(HumanFactorConfig cfg, string? machineId, HumanFactorJob job)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(job);
        var eff = cfg.EffectiveFor(machineId);
        if (cfg.IsLegacy(machineId))
        {
            var legacy = cfg.BlockFor(machineId)?.Legacy ?? new HumanFactorLegacy();
            return EvaluateLegacy(legacy, blocksMachine: eff.MachineSide?.PalletChanger != true, job, HumanFactorConfig.ModeLegacy);
        }
        return EvaluateWeighted(eff, job);
    }

    // ─── Legacy (2.7.15) ─────────────────────────────────────────────────────

    /// <summary>2.7.15 valem (ptk 2.4.2): N_lehed · (peale + maha + puhastus + palett) + Σ tükid · per_part_s / 60. Tehete järjekord on
    /// sama mis <see cref="HumanFactor.Job"/>-il (negatiivne = 0), seega on tulemus samade väärtustega bitt-täpselt sama. Nestingu korral
    /// loetakse tükid lehtedelt (PlacedParts × RepeatCount), hinnangu korral detailide kogustest.</summary>
    public static HumanFactorResult EvaluateLegacy(HumanFactorLegacy values, bool blocksMachine, HumanFactorJob job, string mode = HumanFactorConfig.ModeLegacy)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(job);
        double perSheet = NonNegative(values.SheetLoadMin) + NonNegative(values.SheetUnloadMin)
                          + NonNegative(values.TableCleanMin) + NonNegative(values.PalletChangeMin);
        double perPartS = NonNegative(values.PerPartS);

        double physicalSheets = 0;
        foreach (var sheet in job.Sheets) physicalSheets += sheet.Count;
        double pieces = LegacyPieces(job);

        double sheetsMinutes = physicalSheets * perSheet;
        double partsMinutes = perPartS * pieces / 60.0;

        var allocations = new List<HumanFactorAllocation>();
        for (int s = 0; s < job.Sheets.Count; s++)
            if (job.Sheets[s].Count > 0 && perSheet > 0)
            {
                double m = job.Sheets[s].Count * perSheet;
                allocations.Add(new HumanFactorAllocation(LegacySheetKey, HumanFactorScope.Sheet, s, null, m, m, blocksMachine));
            }
        if (perPartS > 0)
            foreach (var part in job.Parts)
            {
                double q = job.SheetsEstimated || job.Sheets.Count == 0 ? part.Quantity : job.PlacedPieces(part.Id);
                if (q <= 0) continue;
                double m = perPartS * q / 60.0;
                allocations.Add(new HumanFactorAllocation(LegacyPartKey, HumanFactorScope.Part, -1, part.Id, m, m, blocksMachine));
            }

        string sheetNote = $"lehe kohta {Num(perSheet)} min (peale {Num(NonNegative(values.SheetLoadMin))} + maha {Num(NonNegative(values.SheetUnloadMin))}"
                           + $" + puhastus {Num(NonNegative(values.TableCleanMin))} + palett {Num(NonNegative(values.PalletChangeMin))})";
        var lines = new List<HumanActivityLine>
        {
            new(LegacySheetKey, ActivityLabel(LegacySheetKey), physicalSheets, "leht", string.Empty, sheetsMinutes, sheetsMinutes, blocksMachine && sheetsMinutes > 0, sheetNote),
            new(LegacyPartKey, ActivityLabel(LegacyPartKey), pieces, "detail", string.Empty, partsMinutes, partsMinutes, blocksMachine && partsMinutes > 0, $"{Num(perPartS)} s tüki kohta"),
        };
        double total = sheetsMinutes + partsMinutes; // = HumanFactorBreakdown.TotalMinutes
        return new HumanFactorResult
        {
            Mode = mode,
            Activities = lines,
            Allocations = allocations,
            Minutes = total,
            PersonMinutes = total,
            BlockingMinutes = blocksMachine ? total : 0.0,
            Warnings = new List<string>(),
            PartClassIds = new Dictionary<string, string>(StringComparer.Ordinal),
        };
    }

    /// <summary>Legacy tükkide arv: nestingus lehtedel olevad tükid (nagu <see cref="HumanFactor.Job"/>), hinnangus kogused.</summary>
    private static double LegacyPieces(HumanFactorJob job)
    {
        if (job.SheetsEstimated || job.Sheets.Count == 0)
        {
            double q = 0;
            foreach (var p in job.Parts) q += p.Quantity;
            return q;
        }
        double pieces = 0;
        foreach (var sheet in job.Sheets)
        {
            double perSheet = 0;
            foreach (var (_, count) in sheet.Placed) perSheet += count;
            pieces += perSheet * sheet.Count;
        }
        return pieces;
    }

    // ─── Kaalupõhine mudel ───────────────────────────────────────────────────

    private sealed class LineBuilder
    {
        public string Key = string.Empty;
        public double Units;
        public string UnitLabel = string.Empty;
        public readonly SortedSet<string> Classes = new(StringComparer.Ordinal);
        public double Minutes, PersonMinutes;
        public bool Blocks;
        public string Note = string.Empty;
    }

    private static HumanFactorResult EvaluateWeighted(HumanFactorConfig eff, HumanFactorJob job)
    {
        var act = eff.Activities ?? new HumanFactorActivities();
        var sheetClasses = eff.SheetClasses ?? new List<HumanFactorClass>();
        var partClasses = eff.PartClasses ?? new List<HumanFactorClass>();
        var conditions = eff.Conditions ?? new List<HumanFactorCondition>();
        bool palletChanger = eff.MachineSide?.PalletChanger == true;
        bool autoLoader = eff.MachineSide?.AutoLoader == true;
        bool countPersons = eff.Pricing?.CountPersons ?? true;
        bool blocking = !palletChanger;
        var warnings = new List<string>();
        var allocations = new List<HumanFactorAllocation>();
        var partsById = new Dictionary<string, HumanFactorJobPart>(StringComparer.Ordinal);
        foreach (var p in job.Parts) partsById.TryAdd(p.Id, p);

        var lines = new Dictionary<string, LineBuilder>(StringComparer.Ordinal);
        LineBuilder Line(string key, string unitLabel, bool blocks)
        {
            if (!lines.TryGetValue(key, out var b))
                lines[key] = b = new LineBuilder { Key = key, UnitLabel = unitLabel, Blocks = blocks };
            return b;
        }
        void Add(LineBuilder line, HumanFactorScope scope, int sheetIndex, string? partId, double units, double minutes, double personMinutes, string? classId)
        {
            line.Units += units;
            line.Minutes += minutes;
            line.PersonMinutes += personMinutes;
            if (!string.IsNullOrEmpty(classId)) line.Classes.Add(classId);
            if (minutes != 0 || personMinutes != 0)
                allocations.Add(new HumanFactorAllocation(line.Key, scope, sheetIndex, partId, minutes, personMinutes, line.Blocks));
        }
        double Persons(HumanFactorClass? c) => countPersons && c != null ? Math.Max(1, c.Persons) : 1;
        double Adjust(string key, double unitMinutes, string family, double thickness, double partKg)
        {
            foreach (var c in conditions)
            {
                if (!string.Equals(c.Activity?.Trim(), key, StringComparison.Ordinal) || !Matches(c.When, family, thickness, partKg)) continue;
                unitMinutes = unitMinutes * NonNegative(c.Factor) + NonNegative(c.AddS) / 60.0;
            }
            return unitMinutes;
        }

        // Lehe andmed: kaal, restvõre, raskeim detail lehel.
        int n = job.Sheets.Count;
        var sheetKg = new double[n];
        var skeletonKg = new double[n];
        var heaviestPart = new double[n];
        for (int s = 0; s < n; s++)
        {
            var sheet = job.Sheets[s];
            sheetKg[s] = SheetKg(sheet.WidthMm, sheet.HeightMm, sheet.ThicknessMm, sheet.DensityGCm3);
            double partsKg = 0;
            foreach (var (partId, count) in sheet.Placed)
                if (partsById.TryGetValue(partId, out var p))
                {
                    partsKg += count * p.WeightKg;
                    heaviestPart[s] = Math.Max(heaviestPart[s], p.WeightKg);
                }
            skeletonKg[s] = Math.Max(0.0, sheetKg[s] - partsKg);
        }

        // 1. Lehe otsimine: lehetüübi kohta (murdosa režiimis min(1, N_lehed) tüübi kohta), töö tasemel.
        {
            var a = act.SheetSearch ?? new HumanFactorActivity();
            var line = Line(HumanFactorActivities.SheetSearchKey, "lehetüüp", false);
            if (!a.Enabled) line.Note = NoteDisabled;
            var types = new List<string>();
            var typeCount = new Dictionary<string, double>(StringComparer.Ordinal);
            var typeSheet = new Dictionary<string, int>(StringComparer.Ordinal);
            var typeHeaviest = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int s = 0; s < n; s++)
            {
                string key = job.Sheets[s].TypeKey;
                if (!typeCount.ContainsKey(key)) { types.Add(key); typeCount[key] = 0; typeSheet[key] = s; typeHeaviest[key] = 0; }
                typeCount[key] += job.Sheets[s].Count;
                typeHeaviest[key] = Math.Max(typeHeaviest[key], heaviestPart[s]);
            }
            foreach (var key in types)
            {
                double units = Math.Min(1.0, typeCount[key]);
                if (units <= 0) continue;
                var sheet = job.Sheets[typeSheet[key]];
                double unit = a.Enabled ? Adjust(line.Key, NonNegative(a.MinPerSheetType ?? 5.0), sheet.MaterialFamily, sheet.ThicknessMm, typeHeaviest[key]) : 0.0;
                Add(line, HumanFactorScope.Job, -1, null, units, units * unit, units * unit, null);
            }
        }

        // 2.–6. Lehe tasemel tegevused iga lehe (paigutuse) kohta; Count = füüsiliste lehtede arv (hinnangus võib olla murdarv).
        var prepare = act.SheetPrepare ?? new HumanFactorActivity();
        var load = act.SheetLoad ?? new HumanFactorActivity();
        var unload = act.SheetUnload ?? new HumanFactorActivity();
        var skeleton = act.SkeletonRemove ?? new HumanFactorActivity();
        var clean = act.TableClean ?? new HumanFactorActivity();
        var sort = act.PartSort ?? new HumanFactorActivity();
        bool wholeSheet = string.Equals(unload.UnloadMode?.Trim(), HumanFactorActivity.UnloadWholeSheet, StringComparison.Ordinal);
        var prepareLine = Line(HumanFactorActivities.SheetPrepareKey, "leht", false);
        var loadLine = Line(HumanFactorActivities.SheetLoadKey, "leht", blocking);
        var unloadLine = Line(HumanFactorActivities.SheetUnloadKey, "leht", blocking);
        var skeletonLine = Line(HumanFactorActivities.SkeletonRemoveKey, "leht", blocking);
        var cleanLine = Line(HumanFactorActivities.TableCleanKey, "leht", blocking);
        if (!prepare.Enabled) prepareLine.Note = NoteDisabled;
        if (!load.Enabled) loadLine.Note = NoteDisabled;
        else if (autoLoader) loadLine.Note = NoteAutoLoader;
        if (!unload.Enabled) unloadLine.Note = NoteDisabled;
        else if (!wholeSheet) unloadLine.Note = NotePickOnPallet;
        if (!skeleton.Enabled) skeletonLine.Note = NoteDisabled;
        if (!clean.Enabled) cleanLine.Note = NoteDisabled;
        double totalSheets = 0;
        for (int s = 0; s < n; s++) totalSheets += Math.Max(0, job.Sheets[s].Count);

        for (int s = 0; s < n; s++)
        {
            var sheet = job.Sheets[s];
            double count = sheet.Count;
            if (count <= 0) continue;
            double maxDim = Math.Max(sheet.WidthMm, sheet.HeightMm);
            string fam = sheet.MaterialFamily;
            double t = sheet.ThicknessMm;
            double heavy = heaviestPart[s];

            double prepUnit = prepare.Enabled ? Adjust(prepareLine.Key, NonNegative(prepare.MinPerSheet ?? 0.5), fam, t, heavy) : 0.0;
            Add(prepareLine, HumanFactorScope.Sheet, s, null, count, count * prepUnit, count * prepUnit, null);

            var sheetClass = ClassFor(SheetTable(load.ClassTable, sheetClasses, partClasses), sheetKg[s], maxDim);
            double loadUnit = load.Enabled && !autoLoader && sheetClass != null
                ? Adjust(loadLine.Key, NonNegative(sheetClass.UnitMinutes(IsPartTable(load.ClassTable))), fam, t, heavy) : 0.0;
            Add(loadLine, HumanFactorScope.Sheet, s, null, count, count * loadUnit, count * loadUnit * Persons(sheetClass), sheetClass?.Id);

            var unloadClass = ClassFor(SheetTable(unload.ClassTable, sheetClasses, partClasses), sheetKg[s], maxDim);
            double unloadUnit = unload.Enabled && wholeSheet && unloadClass != null
                ? Adjust(unloadLine.Key, NonNegative(unloadClass.UnitMinutes(IsPartTable(unload.ClassTable))), fam, t, heavy) : 0.0;
            Add(unloadLine, HumanFactorScope.Sheet, s, null, count, count * unloadUnit, count * unloadUnit * Persons(unloadClass),
                wholeSheet ? unloadClass?.Id : null);

            var skeletonClass = ClassFor(SheetTable(skeleton.ClassTable, sheetClasses, partClasses), skeletonKg[s], maxDim);
            double skeletonUnit = skeleton.Enabled && skeletonClass != null
                ? Adjust(skeletonLine.Key, NonNegative(skeletonClass.UnitMinutes(IsPartTable(skeleton.ClassTable))), fam, t, heavy) : 0.0;
            Add(skeletonLine, HumanFactorScope.Sheet, s, null, count, count * skeletonUnit, count * skeletonUnit * Persons(skeletonClass), skeletonClass?.Id);

            double cleanUnit = clean.Enabled ? Adjust(cleanLine.Key, NonNegative(CleanMinutes(clean, t)), fam, t, heavy) : 0.0;
            double deep = 0.0;
            int every = clean.DeepCleanEverySheets ?? 0;
            double deepMin = NonNegative(clean.DeepCleanMin ?? 0.0);
            if (clean.Enabled && every > 0 && deepMin > 0 && totalSheets > 0)
                deep = Math.Floor(totalSheets / every + Epsilon) * deepMin * (count / totalSheets); // süvapuhastus lehtede arvu järgi
            double cleanMinutes = count * cleanUnit + deep;
            Add(cleanLine, HumanFactorScope.Sheet, s, null, count, cleanMinutes, cleanMinutes, null);
        }

        // 7.–8. Detailide käsitsemine ja mikrosillad (detaili kohta).
        var handling = act.PartHandling ?? new HumanFactorActivity();
        var microjoint = act.MicrojointBreak ?? new HumanFactorActivity();
        var handlingLine = Line(HumanFactorActivities.PartHandlingKey, "detail", blocking);
        var microLine = Line(HumanFactorActivities.MicrojointBreakKey, "mikrosild", blocking);
        if (!handling.Enabled) handlingLine.Note = NoteDisabled;
        if (!microjoint.Enabled) microLine.Note = NoteDisabled;
        var partTable = PartTable(handling.ClassTable, sheetClasses, partClasses);
        bool partTableIsPart = !string.Equals(handling.ClassTable?.Trim(), HumanFactorActivity.SheetClassesTable, StringComparison.Ordinal);
        var partClassIds = new Dictionary<string, string>(StringComparer.Ordinal);
        int heavyIndex = FindClass(partClasses, eff.FinalCheck?.HeavyPartWarnClass);
        int heavyPieces = 0;
        double heavyMinutes = 0.0;
        HumanFactorJobPart? heaviestLiftPart = null;
        foreach (var part in job.Parts)
        {
            if (part.Quantity <= 0) continue;
            int ci = ClassIndex(partTable, part.WeightKg, part.MaxDimMm);
            var pc = ci >= 0 ? partTable[ci] : null;
            if (pc != null) partClassIds[part.Id] = pc.Id;
            double q = part.Quantity;
            double unit = 0.0, personUnit = 0.0;
            if (handling.Enabled)
            {
                double classUnit = pc != null ? NonNegative(pc.UnitMinutes(partTableIsPart)) : 0.0;
                double extra = NonNegative(handling.ExtraSPerPart ?? 0.0) / 60.0;
                unit = Adjust(handlingLine.Key, classUnit + extra, part.MaterialFamily, part.ThicknessMm, part.WeightKg);
                personUnit = unit * Persons(pc); // τ·p
            }
            Add(handlingLine, HumanFactorScope.Part, -1, part.Id, q, q * unit, q * personUnit, pc?.Id);
            if (pc != null && pc.Lift && (heaviestLiftPart == null || part.WeightKg > heaviestLiftPart.WeightKg)) heaviestLiftPart = part;
            if (heavyIndex >= 0 && ci >= heavyIndex)
            {
                heavyPieces += part.Quantity;
                heavyMinutes += q * unit;
            }

            double joints = part.MicrotabsEnabled ? Math.Max(0, part.MicrotabCount) * q : 0.0;
            double microUnit = microjoint.Enabled && joints > 0
                ? Adjust(microLine.Key, NonNegative(microjoint.SPerMicrojoint ?? 1.0) / 60.0, part.MaterialFamily, part.ThicknessMm, part.WeightKg) : 0.0;
            Add(microLine, HumanFactorScope.Part, -1, part.Id, joints, joints * microUnit, joints * microUnit, null);
        }

        // 9. Tõsteabivahendi seadistus: üks kord töö kohta, kui mõni detail on klassis lift = true.
        {
            var lift = act.LiftSetup ?? new HumanFactorActivity();
            var line = Line(HumanFactorActivities.LiftSetupKey, "töö", false);
            if (!lift.Enabled) line.Note = NoteDisabled;
            if (heaviestLiftPart != null)
            {
                string liftClass = partClassIds.TryGetValue(heaviestLiftPart.Id, out var id) ? id : string.Empty;
                double minutes = lift.Enabled
                    ? Adjust(line.Key, NonNegative(lift.MinPerJob ?? 3.0), heaviestLiftPart.MaterialFamily, heaviestLiftPart.ThicknessMm, heaviestLiftPart.WeightKg) : 0.0;
                if (lift.Enabled) line.Note = $"detail klassis {liftClass} (tõsteabivahend)";
                Add(line, HumanFactorScope.Job, -1, null, 1, minutes, minutes, liftClass);
                heavyMinutes += minutes;
            }
        }

        // 10. Detailitüüpide sorteerimine: detailitüüp lehel (hinnangus min(1, tükke lehel) tüübi kohta).
        {
            var line = Line(HumanFactorActivities.PartSortKey, "detailitüüp lehel", blocking);
            if (!sort.Enabled) line.Note = NoteDisabled;
            for (int s = 0; s < n; s++)
            {
                var sheet = job.Sheets[s];
                if (sheet.Count <= 0) continue;
                double typesOnSheet = 0;
                foreach (var (_, count) in sheet.Placed) typesOnSheet += Math.Min(1.0, Math.Max(0, count));
                double units = typesOnSheet * sheet.Count;
                double unit = sort.Enabled
                    ? Adjust(line.Key, NonNegative(sort.SPerPartTypePerSheet ?? 0.0) / 60.0, sheet.MaterialFamily, sheet.ThicknessMm, heaviestPart[s]) : 0.0;
                Add(line, HumanFactorScope.Sheet, s, null, units, units * unit, units * unit, null);
            }
        }

        var sheetInfos = new List<HumanFactorSheetInfo>();
        for (int s = 0; s < n; s++)
        {
            var sheet = job.Sheets[s];
            double maxDim = Math.Max(sheet.WidthMm, sheet.HeightMm);
            sheetInfos.Add(new HumanFactorSheetInfo(s, sheet.WidthMm, sheet.HeightMm, sheet.ThicknessMm, sheet.Count, sheetKg[s], skeletonKg[s],
                ClassFor(SheetTable(load.ClassTable, sheetClasses, partClasses), sheetKg[s], maxDim)?.Id ?? string.Empty,
                ClassFor(SheetTable(skeleton.ClassTable, sheetClasses, partClasses), skeletonKg[s], maxDim)?.Id ?? string.Empty));
        }

        var result = new List<HumanActivityLine>();
        double total = 0, persons = 0, blockingTotal = 0;
        foreach (var key in HumanFactorActivities.Keys)
        {
            var b = lines.TryGetValue(key, out var existing) ? existing : new LineBuilder { Key = key, UnitLabel = "", Note = "" };
            result.Add(new HumanActivityLine(key, ActivityLabel(key), b.Units, b.UnitLabel, string.Join(", ", b.Classes), b.Minutes, b.PersonMinutes,
                b.Blocks && b.Minutes > 0, b.Note));
            total += b.Minutes;
            persons += b.PersonMinutes;
            if (b.Blocks) blockingTotal += b.Minutes;
        }

        foreach (var c in conditions)
            if (!string.IsNullOrWhiteSpace(c.Activity) && !HumanFactorActivities.Keys.Contains(c.Activity.Trim()))
                warnings.Add($"Inimfaktori tingimus: tundmatu tegevus „{c.Activity}” (jäeti arvestamata)");
        if (partClasses.Count == 0 || sheetClasses.Count == 0)
            warnings.Add("Inimfaktor: kaaluklasside tabel on tühi (klassiajad 0)");

        return new HumanFactorResult
        {
            Mode = HumanFactorConfig.ModeWeighted,
            Activities = result,
            Allocations = allocations,
            Minutes = total,
            PersonMinutes = persons,
            BlockingMinutes = blockingTotal,
            LiftRequired = heaviestLiftPart != null,
            HeavyPartsCount = heavyPieces,
            HeavyExtraMin = heavyMinutes,
            Warnings = warnings,
            PartClassIds = partClassIds,
            Sheets = sheetInfos,
        };
    }

    /// <summary>Laua puhastus paksuse järgi: esimene rida, mille <c>max_mm</c> ≥ paksus (null = ∞); puudumisel 0.</summary>
    public static double CleanMinutes(HumanFactorActivity clean, double thicknessMm)
    {
        var steps = clean.ByThickness;
        if (steps == null) return 0.0;
        foreach (var step in steps)
            if (step.MaxMm is not double max || thicknessMm <= max + Epsilon) return step.MinPerSheet;
        return 0.0;
    }

    private static bool IsPartTable(string? table)
        => string.Equals(table?.Trim(), HumanFactorActivity.PartClassesTable, StringComparison.Ordinal);

    /// <summary>Lehe tegevuse klassitabel (vaikimisi lehe klassid).</summary>
    private static List<HumanFactorClass> SheetTable(string? table, List<HumanFactorClass> sheetClasses, List<HumanFactorClass> partClasses)
        => IsPartTable(table) ? partClasses : sheetClasses;

    /// <summary>Detaili tegevuse klassitabel (vaikimisi detaili klassid).</summary>
    private static List<HumanFactorClass> PartTable(string? table, List<HumanFactorClass> sheetClasses, List<HumanFactorClass> partClasses)
        => string.Equals(table?.Trim(), HumanFactorActivity.SheetClassesTable, StringComparison.Ordinal) ? sheetClasses : partClasses;

    private static int FindClass(List<HumanFactorClass> classes, string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return -1;
        for (int i = 0; i < classes.Count; i++)
            if (string.Equals(classes[i].Id?.Trim(), id.Trim(), StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static bool Matches(HumanFactorConditionWhen? when, string family, double thickness, double partKg)
    {
        if (when == null) return true;
        if (!string.IsNullOrWhiteSpace(when.MaterialFamily)
            && !string.Equals(when.MaterialFamily.Trim(), family?.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        if (when.MinThicknessMm is double minT && thickness < minT - Epsilon) return false;
        if (when.MaxThicknessMm is double maxT && thickness > maxT + Epsilon) return false;
        if (when.MinPartKg is double minKg && partKg < minKg - Epsilon) return false;
        if (when.MaxPartKg is double maxKg && partKg > maxKg + Epsilon) return false;
        return true;
    }

    internal static double NonNegative(double value) => double.IsFinite(value) && value > 0 ? value : 0.0;

    private static string Num(double value)
        => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
}

/// <summary>Inimfaktori sisend: detailitüübid ja lehed (nestingu paigutused või hinnangu rühmad).</summary>
public sealed class HumanFactorJob
{
    public List<HumanFactorJobPart> Parts { get; init; } = new();
    public List<HumanFactorJobSheet> Sheets { get; init; } = new();
    /// <summary>Lehed on hinnang (enne nestingut); murdosa režiimis võib <see cref="HumanFactorJobSheet.Count"/> olla &lt; 1.</summary>
    public bool SheetsEstimated { get; init; }

    /// <summary>Lehtedel olevad tükid detaili kohta (Σ paigutus × lehtede arv).</summary>
    public double PlacedPieces(string partId)
    {
        double pieces = 0;
        foreach (var sheet in Sheets)
            foreach (var (id, count) in sheet.Placed)
                if (string.Equals(id, partId, StringComparison.Ordinal)) pieces += count * sheet.Count;
        return pieces;
    }
}

/// <summary>Detailitüüp: kogus, tüki kaal (kg), suurim mõõt, paksus, materjaliperekond, mikrosillad.</summary>
public sealed class HumanFactorJobPart
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public double WeightKg { get; init; }
    public double MaxDimMm { get; init; }
    public double ThicknessMm { get; init; }
    public string MaterialFamily { get; init; } = string.Empty;
    public int MicrotabCount { get; init; }
    public bool MicrotabsEnabled { get; init; }
}

/// <summary>Leht (paigutus): mõõdud, paksus, tihedus, füüsiliste lehtede arv ja tükid ÜHEL lehel.</summary>
public sealed class HumanFactorJobSheet
{
    /// <summary>Lehetüüp (materjal + paksus + formaat) lehe otsimise jaoks.</summary>
    public string TypeKey { get; init; } = string.Empty;
    public double WidthMm { get; init; }
    public double HeightMm { get; init; }
    public double ThicknessMm { get; init; }
    public double DensityGCm3 { get; init; }
    public string MaterialFamily { get; init; } = string.Empty;
    /// <summary>Füüsilised lehed (nestingus RepeatCount; hinnangus N_lehed, murdosa režiimis murdarv).</summary>
    public double Count { get; init; } = 1;
    /// <summary>Tükid ühel füüsilisel lehel detaili kaupa (hinnangus q_i / N_lehed).</summary>
    public List<(string PartId, double Count)> Placed { get; init; } = new();
}

public enum HumanFactorScope { Job, Sheet, Part }

/// <summary>Tegevuse minutite jaotuskirje: töö, leht (<see cref="SheetIndex"/> = <see cref="HumanFactorJob.Sheets"/> indeks, kõik selle
/// paigutuse füüsilised lehed kokku) või detail (<see cref="PartId"/>, kõik tükid kokku).</summary>
public sealed record HumanFactorAllocation(string Activity, HumanFactorScope Scope, int SheetIndex, string? PartId,
    double Minutes, double PersonMinutes, bool BlocksMachine);

/// <summary>Üks tegevuse rida (Jüri järjekord): τ (<see cref="Minutes"/>), inimminutid τ·p (<see cref="PersonMinutes"/>),
/// kas blokeerib masinat, klass(id) ja märkus.</summary>
public sealed record HumanActivityLine(string Key, string Label, double Units, string UnitLabel, string ClassId,
    double Minutes, double PersonMinutes, bool BlocksMachine, string Note);

/// <summary>Inimfaktori tulemus.</summary>
public sealed class HumanFactorResult
{
    /// <summary><c>weighted</c>, <c>legacy</c> või <c>legacy_facade</c> (seadistus laadimata, masina handling_*).</summary>
    public string Mode { get; init; } = HumanFactorConfig.ModeWeighted;
    public IReadOnlyList<HumanActivityLine> Activities { get; init; } = Array.Empty<HumanActivityLine>();
    public IReadOnlyList<HumanFactorAllocation> Allocations { get; init; } = Array.Empty<HumanFactorAllocation>();
    /// <summary>Σ τ (töö koguaja inimfaktor).</summary>
    public double Minutes { get; init; }
    /// <summary>Σ τ·p (inimminutid, operaatori kulu).</summary>
    public double PersonMinutes { get; init; }
    /// <summary>Masinat blokeerivad minutid.</summary>
    public double BlockingMinutes { get; init; }
    public bool LiftRequired { get; init; }
    /// <summary>Tükid klassis ≥ <c>final_check.heavy_part_warn_class</c>.</summary>
    public int HeavyPartsCount { get; init; }
    /// <summary>Raskete tükkide käsitsemise minutid + tõsteabivahendi seadistus.</summary>
    public double HeavyExtraMin { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    /// <summary>Detaili klass id järgi (kaalupõhine režiim).</summary>
    public IReadOnlyDictionary<string, string> PartClassIds { get; init; } = new Dictionary<string, string>();
    /// <summary>Lehtede kaalud ja klassid (kaalupõhine režiim; legacy-režiimis tühi).</summary>
    public IReadOnlyList<HumanFactorSheetInfo> Sheets { get; init; } = Array.Empty<HumanFactorSheetInfo>();
}

/// <summary>Leht (paigutus) inimfaktori arvutuses: mõõdud, füüsiliste lehtede arv, lehe kaal, restvõre kaal (leht − detailid lehel)
/// ning peale panemise ja restvõre klass.</summary>
public sealed record HumanFactorSheetInfo(int Index, double WidthMm, double HeightMm, double ThicknessMm, double Count,
    double SheetKg, double SkeletonKg, string LoadClassId, string SkeletonClassId);
