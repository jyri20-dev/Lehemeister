using System.Globalization;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Töö koguaeg – ÜKS arvutuskoht (2.7.16 spetsifikatsioon ptk 2.4.3, 2.4.4, 1.5, 3; Jüri valem):
/// <code>
/// T_masin = Σ q·t_puhas + N_lehed·sheet_cycle_s/60 (reegel ptk 1.5) + Σ q·between_parts_s/60 + n_detailitüübid·SetupTimeMin
/// T_inim  = Σ tegevused τ (HumanFactorModel; inimminutid Σ τ·p ja blokeerivad minutid eraldi)
/// T_kokku = T_masin + T_inim      (läbilaskeaeg infona)
/// </code>
/// Lehed: nestingu tegelikud lehed (<see cref="JobInput.Sheets"/>) või hinnang enne nestingut (rühm = materjal + paksus; leht masina
/// <c>default_sheets</c> paksuse järgi → <c>estimate.default_sheet</c> → masina laud; η paksuse järgi; <c>ceil</c>/<c>fractional</c>;
/// <c>bbox_check</c>). Lehe tsükkel on masinaaeg ainult paletivahetaja, automaatse laaduri või <c>sheet_cycle_with_manual_load</c>
/// korral ja on 0 legacy-masinal, kelle <c>legacy.pallet_change_min &gt; 0</c> (D4: 2.7.15 inimfaktor sisaldab paletivahetust juba).
/// <para><c>HumanFactorConfig == null</c> (faili ei laetud) → 2.7.15 fassaad: inimfaktor masina <c>handling_*</c> väärtustest
/// (<see cref="HumanFactor.Job"/> nestingu korral bitt-täpselt; nestinguta ainult s/tk osa nagu 2.7.15 hinnas ja Monitori ekspordis),
/// masinapoolset lehe tsüklit ja detailidevahelist aega ei ole.</para>
/// </summary>
public static class JobTime
{
    public const string CutKey = "cut";
    public const string SheetCycleKey = "sheet_cycle";
    public const string BetweenPartsKey = "between_parts";
    public const string SetupKey = "setup";
    public const string ModeLegacyFacade = "legacy_facade";

    /// <summary>Tihedus, kui materjal on tundmatu (must teras, raskem = ettevaatlikum klass); hoiatusega.</summary>
    public const double FallbackDensityGCm3 = 7.85;
    /// <summary>Kasutus, kui <c>utilization_by_thickness</c> rea pct on vigane (∉ (0, 100]; failis on see kontrolli viga). Puuduv või tühi
    /// tabel kasutab spetsifikatsiooni vaiketabelit (<see cref="HumanFactorEstimate.DefaultUtilizationByThickness"/>).</summary>
    public const double FallbackUtilization = 0.65;

    public static string MachineLineLabel(string key, bool english = false) => key switch
    {
        CutKey => english ? "Net cutting time" : "Puhas lõikeaeg",
        SheetCycleKey => english ? "Sheet cycle (pallet change, loading)" : "Lehe tsükkel (paletivahetus, laadimine)",
        BetweenPartsKey => english ? "Time between parts" : "Detailidevaheline aeg",
        SetupKey => english ? "Setup" : "Seadistus",
        _ => key,
    };

    /// <summary>Arvutab töö aja. <paramref name="cfg"/> null → 2.7.15 fassaad (<c>handling_*</c>).</summary>
    public static JobTimeBreakdown Compute(JobInput input, MachineConfig machine, HumanFactorConfig? cfg)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(machine);
        var warnings = new List<string>();

        // Detailid: sama Id liidab kogused, väärtused esimeselt.
        var parts = new List<JobPartInput>();
        var quantities = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in input.Parts ?? new List<JobPartInput>())
        {
            if (p == null || string.IsNullOrEmpty(p.Id) || p.Quantity <= 0) continue;
            if (quantities.ContainsKey(p.Id)) { quantities[p.Id] += p.Quantity; continue; }
            quantities[p.Id] = p.Quantity;
            parts.Add(p);
        }
        var unknownDensity = new List<string>();
        var hfParts = parts.Select(p => new HumanFactorJobPart
        {
            Id = p.Id,
            Name = p.Name,
            Quantity = quantities[p.Id],
            WeightKg = PieceKg(p, unknownDensity),
            MaxDimMm = Math.Max(p.WidthMm, p.HeightMm),
            ThicknessMm = p.ThicknessMm,
            MaterialFamily = p.MaterialFamily ?? string.Empty,
            MicrotabCount = p.MicrotabCount,
            MicrotabsEnabled = p.MicrotabsEnabled,
        }).ToList();
        var partById = hfParts.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var inputById = parts.ToDictionary(p => p.Id, StringComparer.Ordinal);

        HumanFactorConfig? eff = cfg?.EffectiveFor(machine.Id);
        bool nest = input.Sheets != null && input.Sheets.Any(s => s != null && s.Placed.Any(pl => pl.Count > 0));
        var formats = new List<string>();
        var estimates = new List<JobSheetEstimate>();
        var notFitting = new List<string>();
        var notNested = new List<string>();
        bool exceedsBed = false;
        List<HumanFactorJobSheet> sheets;
        if (nest)
            sheets = NestSheets(input.Sheets!, partById, inputById, formats, warnings, unknownDensity, notNested);
        else if (eff != null)
            sheets = EstimateSheets(input, parts, partById, eff, machine, formats, estimates, notFitting, warnings, unknownDensity, ref exceedsBed);
        else
            sheets = new List<HumanFactorJobSheet>();
        if (unknownDensity.Count > 0)
            warnings.Add($"Materjali tihedus teadmata ({string.Join(", ", unknownDensity.Distinct())}): kaal arvutatud tihedusega 7,85 g/cm³");

        var hfJob = new HumanFactorJob { Parts = hfParts, Sheets = sheets, SheetsEstimated = !nest && eff != null };
        HumanFactorResult hf;
        // Legacy: ploki mode = legacy või migratsioon tegemata (masina handling_* > 0, plokk ilma mode'ita) → 2.7.15 valem.
        var legacy = cfg?.LegacyFor(machine);
        if (cfg == null)
        {
            hf = HumanFactorModel.EvaluateLegacy(HumanFactorLegacy.FromMachine(machine), blocksMachine: false, hfJob, ModeLegacyFacade);
            if (!nest && HumanFactor.SheetMinutes(machine) > 0)
                warnings.Add("Nesting puudub: lehtede käsitsemine on arvestamata (inimfaktor 2.7.15, masina handling_*)");
        }
        else if (legacy != null)
        {
            hf = HumanFactorModel.EvaluateLegacy(legacy, blocksMachine: eff!.MachineSide?.PalletChanger != true, hfJob, HumanFactorConfig.ModeLegacy);
            if (cfg.IsMigrationPending(machine))
                warnings.Add($"Masin {machine.Id}: human_factor.json-is legacy-plokk puudub, kasutan machines.json handling_* väärtusi (migreeritakse järgmisel laadimisel)");
        }
        else
            hf = HumanFactorModel.Evaluate(cfg, machine.Id, hfJob);
        warnings.AddRange(hf.Warnings);

        // ── Masina read ──────────────────────────────────────────────────────
        double sheetsCount = 0;
        foreach (var s in sheets) sheetsCount += s.Count;
        double sumQ = hfParts.Sum(p => (double)p.Quantity);
        double cut = 0;
        foreach (var p in parts) cut += quantities[p.Id] * NonNegative(p.CutTimeMinPerPiece);

        double cycleS = 0, betweenS = 0;
        bool cycleApplies = false;
        string cycleNote = string.Empty;
        if (eff == null)
            cycleNote = "human_factor.json laadimata (2.7.15)";
        else
        {
            var ms = eff.MachineSide ?? new HumanFactorMachineSide();
            cycleS = NonNegative(ms.SheetCycleS ?? 0.0);
            betweenS = NonNegative(ms.BetweenPartsS ?? 0.0);
            cycleApplies = ms.PalletChanger == true || ms.AutoLoader == true || ms.SheetCycleWithManualLoad == true;
            bool legacyPallet = legacy != null && NonNegative(legacy.PalletChangeMin) > 0;
            if (legacyPallet)
            {
                cycleApplies = false;
                cycleNote = "legacy: paletivahetus on 2.7.15 inimfaktoris (pallet_change_min), topelt ei arvestata";
            }
            else if (!cycleApplies)
                cycleNote = ms.PalletChanger == null ? "paletivahetaja teadmata: käsitsi laadimine" : "paletivahetajat pole: käsitsi laadimine";
        }
        double cycleMin = cycleApplies ? sheetsCount * cycleS / 60.0 : 0.0;
        double betweenMin = sumQ * betweenS / 60.0;
        double setupEach = NonNegative(machine.SetupTimeMin);
        double setupMin = hfParts.Count * setupEach;
        var machineLines = new List<JobTimeLine>
        {
            new(CutKey, MachineLineLabel(CutKey), sumQ, "tk", cut, string.Empty),
            new(SheetCycleKey, MachineLineLabel(SheetCycleKey), sheetsCount, "leht", cycleMin, cycleApplies ? $"{Num(cycleS)} s lehe kohta" : cycleNote),
            new(BetweenPartsKey, MachineLineLabel(BetweenPartsKey), sumQ, "tk", betweenMin, eff == null ? cycleNote : $"{Num(betweenS)} s tüki kohta"),
            new(SetupKey, MachineLineLabel(SetupKey), hfParts.Count, "detailitüüp", setupMin, $"{Num(setupEach)} min detailitüübi kohta"),
        };
        double machineMin = cut + cycleMin + betweenMin + setupMin;

        // ── Jaotus tüki kohta ────────────────────────────────────────────────
        var acc = hfParts.ToDictionary(p => p.Id, _ => new ShareAcc(), StringComparer.Ordinal);
        var piecesOnSheet = sheets.Select(s => s.Placed.Where(pl => partById.ContainsKey(pl.PartId)).Sum(pl => Math.Max(0, pl.Count))).ToArray();
        var produced = hfParts.ToDictionary(p => p.Id, p => hfJob.PlacedPieces(p.Id), StringComparer.Ordinal);
        void SpreadSheet(int s, double minutes, double person, double blocking, double machineExtra)
        {
            if (s < 0 || s >= sheets.Count || piecesOnSheet[s] <= 0) return;
            foreach (var (id, count) in sheets[s].Placed)
            {
                if (count <= 0 || !acc.TryGetValue(id, out var a)) continue;
                double f = count / piecesOnSheet[s];
                a.SheetHuman += minutes * f; a.SheetPerson += person * f; a.SheetBlocking += blocking * f; a.SheetMachine += machineExtra * f;
            }
        }
        double jobHuman = 0, jobPerson = 0, jobBlocking = 0;
        foreach (var al in hf.Allocations)
        {
            double blocking = al.BlocksMachine ? al.Minutes : 0.0;
            switch (al.Scope)
            {
                case HumanFactorScope.Sheet: SpreadSheet(al.SheetIndex, al.Minutes, al.PersonMinutes, blocking, 0.0); break;
                case HumanFactorScope.Part:
                    if (al.PartId != null && acc.TryGetValue(al.PartId, out var a))
                    { a.PartHuman += al.Minutes; a.PartPerson += al.PersonMinutes; a.PartBlocking += blocking; }
                    break;
                default: jobHuman += al.Minutes; jobPerson += al.PersonMinutes; jobBlocking += blocking; break;
            }
        }
        if (cycleApplies && cycleS > 0)
            for (int s = 0; s < sheets.Count; s++)
                SpreadSheet(s, 0, 0, 0, sheets[s].Count * cycleS / 60.0);
        var shares = new List<JobTimePartShare>();
        foreach (var p in hfParts)
        {
            var a = acc[p.Id];
            double q = p.Quantity;
            double made = produced[p.Id];
            double perSheet(double v) => made > 0 ? v / made : 0.0;
            double perJob(double v) => sumQ > 0 ? v / sumQ : 0.0;
            double cutPiece = NonNegative(inputById[p.Id].CutTimeMinPerPiece);
            double machineExtra = perSheet(a.SheetMachine) + betweenS / 60.0 + (q > 0 ? setupEach / q : 0.0);
            double human = perSheet(a.SheetHuman) + (q > 0 ? a.PartHuman / q : 0.0) + perJob(jobHuman);
            double person = perSheet(a.SheetPerson) + (q > 0 ? a.PartPerson / q : 0.0) + perJob(jobPerson);
            double blocking = perSheet(a.SheetBlocking) + (q > 0 ? a.PartBlocking / q : 0.0) + perJob(jobBlocking);
            shares.Add(new JobTimePartShare(p.Id, p.Quantity, cutPiece, machineExtra, human, person, blocking));
        }

        // ── Läbilaskeaeg (info): paletivahetajaga masinal Σ lehtede kaupa max(masinaaeg lehel, inimaeg lehel) ─────
        double total = machineMin + hf.Minutes;
        double throughput = total;
        if (eff?.MachineSide?.PalletChanger == true && hf.Mode == HumanFactorConfig.ModeWeighted)
        {
            var shareById = shares.ToDictionary(s => s.PartId, StringComparer.Ordinal);
            double sum = setupMin + jobHuman;
            var sheetHuman = new double[sheets.Count];
            foreach (var al in hf.Allocations)
                if (al.Scope == HumanFactorScope.Sheet && al.SheetIndex >= 0 && al.SheetIndex < sheets.Count) sheetHuman[al.SheetIndex] += al.Minutes;
            for (int s = 0; s < sheets.Count; s++)
            {
                var sheet = sheets[s];
                if (sheet.Count <= 0) continue;
                double machineOn = cycleApplies ? cycleS / 60.0 : 0.0;
                double humanOn = sheetHuman[s] / sheet.Count;
                foreach (var (id, count) in sheet.Placed)
                {
                    if (count <= 0 || !partById.TryGetValue(id, out var part)) continue;
                    machineOn += count * (NonNegative(inputById[id].CutTimeMinPerPiece) + betweenS / 60.0);
                    humanOn += count * (acc[id].PartHuman / Math.Max(1, part.Quantity));
                }
                sum += sheet.Count * Math.Max(machineOn, humanOn);
            }
            foreach (var p in hfParts.Where(p => produced[p.Id] <= 0))
                sum += p.Quantity * (shareById[p.Id].CutMinPerPiece + betweenS / 60.0) + acc[p.Id].PartHuman;
            throughput = sum;
        }

        return new JobTimeBreakdown
        {
            MachineId = machine.Id,
            Mode = cfg == null ? ModeLegacyFacade : hf.Mode,
            ConfigLoaded = cfg != null,
            Confirmed = cfg?.IsConfirmed ?? false,
            MachineLines = machineLines,
            HumanActivities = hf.Activities,
            SheetsCount = sheetsCount,
            SheetsEstimated = !nest && sheets.Count > 0,
            SheetFormatText = string.Join(", ", formats),
            MachineMin = machineMin,
            HumanMin = hf.Minutes,
            PersonMin = hf.PersonMinutes,
            BlockingMin = hf.BlockingMinutes,
            TotalMin = total,
            ThroughputMin = throughput,
            HeavyPartsCount = hf.HeavyPartsCount,
            HeavyExtraMin = hf.HeavyExtraMin,
            DefaultSheetExceedsBed = exceedsBed,
            Warnings = warnings,
            PartShares = shares,
            PartClassIds = hf.PartClassIds,
            Sheets = hf.Sheets,
            Estimates = estimates,
            PartsNotFittingSheet = notFitting,
            PartsNotNested = notNested,
        };
    }

    private sealed class ShareAcc
    {
        public double SheetHuman, SheetPerson, SheetBlocking, SheetMachine, PartHuman, PartPerson, PartBlocking;
    }

    /// <summary>Tüki kaal: <c>WeightKgPerPiece</c>, kui &gt; 0, muidu A·t·ρ/10⁶ (A = netopind, puudumisel W·H).</summary>
    private static double PieceKg(JobPartInput p, List<string> unknownDensity)
    {
        if (p.WeightKgPerPiece > 0 && double.IsFinite(p.WeightKgPerPiece)) return p.WeightKgPerPiece;
        double area = p.AreaMm2 > 0 ? p.AreaMm2 : Math.Max(0, p.WidthMm) * Math.Max(0, p.HeightMm);
        return area * Math.Max(0, p.ThicknessMm) * Density(p.DensityGCm3, p.MaterialKey, unknownDensity) / 1_000_000.0;
    }

    private static double Density(double density, string? materialKey, List<string> unknownDensity)
    {
        if (density > 0 && double.IsFinite(density)) return density;
        unknownDensity.Add(string.IsNullOrWhiteSpace(materialKey) ? "(materjal tühi)" : materialKey);
        return FallbackDensityGCm3;
    }

    private static string TypeKey(string? materialKey, double thickness, double w, double h)
        => string.Create(CultureInfo.InvariantCulture, $"{(materialKey ?? string.Empty).Trim().ToLowerInvariant()}|{thickness:R}|{Math.Max(w, h):R}x{Math.Min(w, h):R}");

    /// <summary>Lehe formaat "3000×1500" / "2500,5×1250" (koma kümnendmärgina nagu mujal rakenduses, lokaadist sõltumata).</summary>
    private static string Format(double w, double h) => $"{Dim(w, "0.##")}×{Dim(h, "0.##")}";

    /// <summary>Mõõt tekstina: koma kümnendmärgina, lokaadist sõltumata ("257,7").</summary>
    private static string Dim(double value, string format = "0.#") => value.ToString(format, CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>Hoiatus <see cref="JobTimeBreakdown.Warnings"/>-is, kui nestingu korral <paramref name="count"/> detaili ei ole ühelgi lehel
    /// (<see cref="JobTimeBreakdown.PartsNotNested"/>).</summary>
    public static string NotNestedWarning(int count)
        => $"{count} detaili ei ole nestis: nende lehe tegevused ja lehe tsükkel on arvestamata";

    /// <summary>Nestingu lehed: füüsilised lehed = RepeatCount, tükid lehel paigutusest.</summary>
    private static List<HumanFactorJobSheet> NestSheets(IReadOnlyList<JobSheetInput> input, Dictionary<string, HumanFactorJobPart> partById,
        Dictionary<string, JobPartInput> inputById, List<string> formats, List<string> warnings, List<string> unknownDensity, List<string> notNested)
    {
        var result = new List<HumanFactorJobSheet>();
        var placedIds = new HashSet<string>(StringComparer.Ordinal);
        var foreign = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in input)
        {
            if (s == null) continue;
            var counts = new List<(string PartId, double Count)>();
            foreach (var (id, count) in s.Placed)
            {
                if (count <= 0 || string.IsNullOrEmpty(id)) continue;
                int i = counts.FindIndex(c => c.PartId == id);
                if (i >= 0) counts[i] = (id, counts[i].Count + count); else counts.Add((id, count));
                placedIds.Add(id);
                if (!partById.ContainsKey(id)) foreign.Add(id);
            }
            if (counts.Count == 0) continue;
            JobPartInput? first = counts.Select(c => inputById.TryGetValue(c.PartId, out var p) ? p : null).FirstOrDefault(p => p != null);
            double t = s.ThicknessMm > 0 ? s.ThicknessMm : first?.ThicknessMm ?? 0.0;
            double rho = s.DensityGCm3 > 0 ? s.DensityGCm3 : first?.DensityGCm3 ?? 0.0;
            string key = !string.IsNullOrWhiteSpace(s.MaterialKey) ? s.MaterialKey : first?.MaterialKey ?? string.Empty;
            result.Add(new HumanFactorJobSheet
            {
                TypeKey = TypeKey(key, t, s.WidthMm, s.HeightMm),
                WidthMm = s.WidthMm,
                HeightMm = s.HeightMm,
                ThicknessMm = t,
                DensityGCm3 = Density(rho, key, unknownDensity),
                MaterialFamily = !string.IsNullOrWhiteSpace(s.MaterialFamily) ? s.MaterialFamily! : first?.MaterialFamily ?? string.Empty,
                Count = Math.Max(1, s.RepeatCount),
                Placed = counts,
            });
            string format = Format(s.WidthMm, s.HeightMm);
            if (!formats.Contains(format)) formats.Add(format);
        }
        notNested.AddRange(partById.Keys.Where(id => !placedIds.Contains(id)));
        if (notNested.Count > 0)
            warnings.Add(NotNestedWarning(notNested.Count));
        if (foreign.Count > 0)
            warnings.Add($"{foreign.Count} nesti detaili puudub detailide loendist (restvõre kaal on seetõttu suurem)");
        return result;
    }

    /// <summary>Lehtede hinnang enne nestingut (ptk 2.4.3), rühm = (MaterialKey, paksus).</summary>
    /// <remarks>Tundmatu materjali tihedus (0) langeb <see cref="FallbackDensityGCm3"/> peale ka siis, kui tüki kaal on teada (mõõtudeta
    /// detaili pind kaalust, lehe kaal): materjal läheb <paramref name="unknownDensity"/>-sse ja tuleb sama hoiatus nagu kaalu arvutusel.</remarks>
    private static List<HumanFactorJobSheet> EstimateSheets(JobInput input, List<JobPartInput> parts, Dictionary<string, HumanFactorJobPart> partById,
        HumanFactorConfig eff, MachineConfig machine, List<string> formats, List<JobSheetEstimate> estimates, List<string> notFitting, List<string> warnings,
        List<string> unknownDensity, ref bool exceedsBed)
    {
        var est = eff.Estimate ?? new HumanFactorEstimate();
        bool fractional = string.Equals(est.SheetCountMode?.Trim(), HumanFactorEstimate.ModeFractional, StringComparison.Ordinal);
        bool bbox = est.BboxCheck ?? true;
        var groups = new List<(string Key, double T, List<JobPartInput> Parts)>();
        foreach (var p in parts)
        {
            string key = (p.MaterialKey ?? string.Empty).Trim().ToLowerInvariant();
            double t = Math.Round(p.ThicknessMm, 6);
            int i = groups.FindIndex(g => g.Key == key && g.T == t);
            if (i < 0) groups.Add((key, t, new List<JobPartInput> { p }));
            else groups[i].Parts.Add(p);
        }

        var result = new List<HumanFactorJobSheet>();
        foreach (var (_, t, groupParts) in groups)
        {
            var (w, h, fromDefault) = EstimateSheet(input, est, machine, t);
            if (w <= 0 || h <= 0) continue;
            if (fromDefault && machine.BedWidthMm > 0 && machine.BedHeightMm > 0 && !Fits(w, h, machine.BedWidthMm, machine.BedHeightMm))
                exceedsBed = true;
            double sheetArea = w * h;
            double eta = Utilization(est, t);
            double nArea = 0, nBbox = 0;
            foreach (var p in groupParts)
            {
                var hp = partById[p.Id];
                double q = hp.Quantity;
                double a = p.AreaMm2 > 0 ? p.AreaMm2 : Math.Max(0, p.WidthMm) * Math.Max(0, p.HeightMm);
                if (a <= 0 && hp.WeightKg > 0 && p.ThicknessMm > 0) // mõõtudeta detail (nt Monitori rida): pind kaalust
                    a = hp.WeightKg * 1_000_000.0 / (p.ThicknessMm * Density(p.DensityGCm3, p.MaterialKey, unknownDensity));
                nArea += q * a / (sheetArea * eta);
                if (!bbox || p.WidthMm <= 0 || p.HeightMm <= 0) continue;
                double k = Math.Max(Math.Floor(w / p.WidthMm + HumanFactorModel.Epsilon) * Math.Floor(h / p.HeightMm + HumanFactorModel.Epsilon),
                                    Math.Floor(w / p.HeightMm + HumanFactorModel.Epsilon) * Math.Floor(h / p.WidthMm + HumanFactorModel.Epsilon));
                if (k < 1)
                {
                    if (!notFitting.Contains(p.Id)) notFitting.Add(p.Id);
                    warnings.Add($"Detail „{(string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name)}” ({Dim(p.WidthMm)}×{Dim(p.HeightMm)} mm) ei mahu lehele {Dim(w)}×{Dim(h)} mm");
                    nBbox += q; // ettevaatlik: üks tükk lehe kohta
                }
                else if (p.WidthMm * p.HeightMm > 0.1 * sheetArea)
                    nBbox += q / k;
            }
            double raw = Math.Max(nArea, nBbox);
            double count = raw <= 0 ? 0 : fractional ? raw : Math.Ceiling(raw - HumanFactorModel.Epsilon);
            var first = groupParts[0];
            estimates.Add(new JobSheetEstimate(first.MaterialKey ?? string.Empty, t, w, h, eta, nArea, nBbox, count, fromDefault));
            if (count <= 0) continue;
            result.Add(new HumanFactorJobSheet
            {
                TypeKey = TypeKey(first.MaterialKey, t, w, h),
                WidthMm = w,
                HeightMm = h,
                ThicknessMm = t,
                DensityGCm3 = Density(first.DensityGCm3, first.MaterialKey, unknownDensity),
                MaterialFamily = first.MaterialFamily ?? string.Empty,
                Count = count,
                Placed = groupParts.Select(p => (p.Id, partById[p.Id].Quantity / count)).ToList(),
            });
            string format = Format(w, h);
            if (!formats.Contains(format)) formats.Add(format);
        }
        return result;
    }

    /// <summary>Hinnangu leht: sisendi ülekirjutus → masina <c>default_sheets</c> paksuse järgi → <c>estimate.default_sheet</c> → masina laud.
    /// <c>FromDefault</c> = leht tuli vaikelehtedest (kontrollitakse laua vastu).</summary>
    public static (double W, double H, bool FromDefault) EstimateSheet(JobInput input, HumanFactorEstimate est, MachineConfig machine, double thicknessMm)
    {
        if (input.EstimateSheetWidthMm is double ow && input.EstimateSheetHeightMm is double oh && ow > 0 && oh > 0)
            return (ow, oh, false);
        if (est.DefaultSheets is { Count: > 0 } list)
        {
            foreach (var d in list)
                if ((d.MaxMm is not double max || thicknessMm <= max + HumanFactorModel.Epsilon) && d.W > 0 && d.H > 0)
                    return (d.W, d.H, true);
        }
        if (TryParseSheet(est.DefaultSheet, out double w, out double h))
            return (w, h, true);
        if (machine.BedWidthMm > 0 && machine.BedHeightMm > 0)
            return (machine.BedWidthMm, machine.BedHeightMm, false);
        return (3000, 1500, false);
    }

    /// <summary>"3000x1500" / "3000×1500" → mõõdud.</summary>
    public static bool TryParseSheet(string? text, out double width, out double height)
    {
        width = height = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().ToLowerInvariant().Replace('×', 'x').Replace("mm", "").Split('x', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2
               && double.TryParse(parts[0].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out width)
               && double.TryParse(parts[1].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out height)
               && width > 0 && height > 0;
    }

    /// <summary>η paksuse järgi: esimene rida, mille <c>max_mm</c> ≥ paksus (null = ∞). Kui <c>utilization_by_thickness</c> puudub, on
    /// tühi või ükski rida paksusele ei sobi, kehtib spetsifikatsiooni vaiketabel 67 / 58 / 30 %
    /// (<see cref="HumanFactorEstimate.DefaultUtilizationByThickness"/>); vigane pct (kontrollis viga) → <see cref="FallbackUtilization"/>.</summary>
    public static double Utilization(HumanFactorEstimate est, double thicknessMm)
    {
        if (est.UtilizationByThickness is { Count: > 0 } steps && UtilizationStep(steps, thicknessMm) is { } step)
            return step.Pct > 0 && step.Pct <= 100 ? step.Pct / 100.0 : FallbackUtilization;
        return UtilizationStep(HumanFactorEstimate.DefaultUtilizationByThickness(), thicknessMm)!.Pct / 100.0;
    }

    private static HumanFactorUtilizationStep? UtilizationStep(IEnumerable<HumanFactorUtilizationStep> steps, double thicknessMm)
    {
        foreach (var step in steps)
            if (step != null && (step.MaxMm is not double max || thicknessMm <= max + HumanFactorModel.Epsilon))
                return step;
        return null;
    }

    private static bool Fits(double w, double h, double bedW, double bedH)
        => (w <= bedW + HumanFactorModel.Epsilon && h <= bedH + HumanFactorModel.Epsilon) || (h <= bedW + HumanFactorModel.Epsilon && w <= bedH + HumanFactorModel.Epsilon);

    private static double NonNegative(double value) => double.IsFinite(value) && value > 0 ? value : 0.0;

    private static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');
}

/// <summary>Töö sisend: detailid ja (valikuliselt) nestingu lehed. Ilma lehtedeta tehakse lehtede hinnang.</summary>
public sealed class JobInput
{
    public List<JobPartInput> Parts { get; set; } = new();
    /// <summary>Nestingu lehed; null või tühi = hinnang enne nestingut (<see cref="JobTimeBreakdown.SheetsEstimated"/>).</summary>
    public List<JobSheetInput>? Sheets { get; set; }
    /// <summary>Hinnangu lehe ülekirjutus (Seadete näidisarvutus, testid); null = masina vaikeleht.</summary>
    public double? EstimateSheetWidthMm { get; set; }
    public double? EstimateSheetHeightMm { get; set; }

    /// <summary>Nestingu sisend: detail = nestis olev detail, kogus = nestis toodetud eksemplarid (PlacedParts × RepeatCount).
    /// Aeg, kaal ja mõõdud tulevad Kalkulatsiooni realt (<paramref name="parts"/>, sama Id), kui see on olemas (nesti koopia võib olla
    /// vana), muidu nesti koopiast. Pindala: <paramref name="areas"/> (CalcRowItem.Area, Part'il pindala pole) → netopind kontuurist → W·H.</summary>
    public static JobInput FromNest(IReadOnlyList<NestSheet> sheets, IEnumerable<Part> parts, IReadOnlyList<MaterialConfig> materials,
        IReadOnlyDictionary<string, double>? areas)
    {
        var calc = new Dictionary<string, Part>(StringComparer.Ordinal);
        foreach (var p in parts ?? Array.Empty<Part>())
            if (p != null && !calc.ContainsKey(p.Id)) calc[p.Id] = p;

        var produced = new Dictionary<string, int>(StringComparer.Ordinal);
        var firstSeen = new List<Part>();
        var input = new JobInput { Sheets = new List<JobSheetInput>() };
        foreach (var sheet in sheets ?? Array.Empty<NestSheet>())
        {
            if (sheet == null || sheet.PlacedParts.Count == 0) continue;
            int repeat = Math.Max(1, sheet.RepeatCount);
            var placed = new List<(string PartId, int Count)>();
            foreach (var pp in sheet.PlacedParts)
            {
                var id = pp.Part.Id;
                if (!produced.ContainsKey(id)) { produced[id] = 0; firstSeen.Add(pp.Part); }
                produced[id] += repeat;
                int i = placed.FindIndex(x => x.PartId == id);
                if (i >= 0) placed[i] = (id, placed[i].Count + 1); else placed.Add((id, 1));
            }
            var firstPart = sheet.PlacedParts[0].Part;
            var source = calc.TryGetValue(firstPart.Id, out var cp) ? cp : firstPart;
            string key = !string.IsNullOrWhiteSpace(firstPart.MaterialKey) ? firstPart.MaterialKey : source.MaterialKey;
            var mat = FindMaterial(materials, key) ?? FindMaterial(materials, source.MaterialKey);
            input.Sheets.Add(new JobSheetInput
            {
                WidthMm = sheet.Width,
                HeightMm = sheet.Height,
                ThicknessMm = mat != null && mat.ThicknessMm > 0 ? mat.ThicknessMm : (source.ThicknessMm > 0 ? source.ThicknessMm : firstPart.ThicknessMm),
                DensityGCm3 = mat?.Density ?? 0.0,
                RepeatCount = repeat,
                MaterialKey = mat?.Key ?? key,
                MaterialFamily = mat?.Group ?? string.Empty,
                Placed = placed,
            });
        }
        foreach (var nestPart in firstSeen)
        {
            var source = calc.TryGetValue(nestPart.Id, out var c) ? c : nestPart;
            var item = JobPartInput.From(source, produced[nestPart.Id], materials, areas, nestPart);
            input.Parts.Add(item);
        }
        return input;
    }

    /// <summary>Kalkulatsiooni sisend ilma nestinguta: kogus = rea kogus, lehed hinnatakse.</summary>
    public static JobInput FromParts(IEnumerable<Part> parts, IReadOnlyList<MaterialConfig> materials, IReadOnlyDictionary<string, double>? areas)
    {
        var input = new JobInput();
        foreach (var p in parts ?? Array.Empty<Part>())
            if (p != null) input.Parts.Add(JobPartInput.From(p, p.Quantity, materials, areas, null));
        return input;
    }

    internal static MaterialConfig? FindMaterial(IReadOnlyList<MaterialConfig>? materials, string? key)
    {
        if (materials == null || string.IsNullOrWhiteSpace(key)) return null;
        foreach (var m in materials) if (m.Key == key) return m;
        foreach (var m in materials)
            if (string.Equals(m.Key?.Trim(), key.Trim(), StringComparison.OrdinalIgnoreCase)) return m;
        return null;
    }
}

/// <summary>Detail töö sisendis (ühe tüki väärtused ja kogus).</summary>
public sealed class JobPartInput
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
    /// <summary>Puhas lõikeaeg tüki kohta (CalcResult.CutTimeMin = Monitori veerg D).</summary>
    public double CutTimeMinPerPiece { get; set; }
    /// <summary>Tüki kaal kg; 0 = arvutatakse A·t·ρ/10⁶.</summary>
    public double WeightKgPerPiece { get; set; }
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    /// <summary>Netopind mm² (CalcRowItem.Area); 0 = W·H.</summary>
    public double AreaMm2 { get; set; }
    public double ThicknessMm { get; set; }
    public string MaterialKey { get; set; } = string.Empty;
    public double DensityGCm3 { get; set; }
    public int MicrotabCount { get; set; }
    public bool MicrotabsEnabled { get; set; }
    /// <summary>materials.json <c>group</c> (alumiinium, roostevaba, must_teras, eri) – tingimuste jaoks.</summary>
    public string MaterialFamily { get; set; } = string.Empty;

    /// <summary>Part'ist: materjal võtme järgi (tihedus, perekond, paksus puudumisel), pindala <paramref name="areas"/>-st või kontuurist.</summary>
    public static JobPartInput From(Part p, int quantity, IReadOnlyList<MaterialConfig>? materials, IReadOnlyDictionary<string, double>? areas, Part? geometry)
    {
        var mat = JobInput.FindMaterial(materials, p.MaterialKey) ?? (geometry != null ? JobInput.FindMaterial(materials, geometry.MaterialKey) : null);
        double area = areas != null && areas.TryGetValue(p.Id, out var a) && a > 0 ? a : 0.0;
        if (area <= 0)
        {
            var shape = p.Outlines is { Count: > 0 } ? p : geometry is { Outlines.Count: > 0 } ? geometry : null;
            if (shape != null)
            {
                try { area = NestGeometry.NetArea(shape); } catch { area = 0.0; }
            }
        }
        double w = p.WidthMm > 0 ? p.WidthMm : geometry?.WidthMm ?? 0.0;
        double h = p.HeightMm > 0 ? p.HeightMm : geometry?.HeightMm ?? 0.0;
        return new JobPartInput
        {
            Id = p.Id,
            Name = p.Name,
            Quantity = quantity,
            CutTimeMinPerPiece = p.CutTimeMin,
            WeightKgPerPiece = p.WeightKg > 0 ? p.WeightKg : geometry?.WeightKg ?? 0.0,
            WidthMm = w,
            HeightMm = h,
            AreaMm2 = area,
            ThicknessMm = p.ThicknessMm > 0 ? p.ThicknessMm : mat?.ThicknessMm ?? geometry?.ThicknessMm ?? 0.0,
            MaterialKey = mat?.Key ?? p.MaterialKey,
            DensityGCm3 = mat?.Density ?? 0.0,
            MicrotabCount = Math.Max(p.MicrotabCount, geometry?.MicrotabCount ?? 0),
            MicrotabsEnabled = p.MicrotabsEnabled || (geometry?.MicrotabsEnabled ?? false),
            MaterialFamily = mat?.Group ?? string.Empty,
        };
    }
}

/// <summary>Nestingu leht töö sisendis.</summary>
public sealed class JobSheetInput
{
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public double ThicknessMm { get; set; }
    public double DensityGCm3 { get; set; }
    /// <summary>Mitu füüsilist lehte selle paigutusega (NestSheet.RepeatCount).</summary>
    public int RepeatCount { get; set; } = 1;
    public string MaterialKey { get; set; } = string.Empty;
    public string? MaterialFamily { get; set; }
    /// <summary>Tükid ÜHEL lehel detaili kaupa.</summary>
    public List<(string PartId, int Count)> Placed { get; set; } = new();
}

/// <summary>Lehtede hinnang ühe rühma (materjal + paksus) kohta: leht, η, N_pind, N_bbox ja tulemus (ceil või murdarv).
/// <c>FromDefault</c> = leht masina/üldistest vaikelehtedest (mitte sisendi ülekirjutus ega masina laud).</summary>
public sealed record JobSheetEstimate(string MaterialKey, double ThicknessMm, double SheetWidthMm, double SheetHeightMm,
    double Utilization, double SheetsByArea, double SheetsByBbox, double Sheets, bool FromDefault);

/// <summary>Masinaaja rida: <c>cut</c>, <c>sheet_cycle</c>, <c>between_parts</c>, <c>setup</c>.</summary>
public sealed record JobTimeLine(string Key, string Label, double Units, string UnitLabel, double Minutes, string Note);

/// <summary>Detaili tüki osa töö ajast (ptk 2.4.4): masina lisad (lehe tsükkel + detailidevaheline + seadistus), inimfaktor τ,
/// inimminutid τ·p ja blokeeriv osa. Lehe read jagatakse lehel olevate tükkide vahel (hinnangus materjaligrupi tükkide vahel),
/// töö read (<c>sheet_search</c>, <c>lift_setup</c>) kõigi tükkide vahel, detaili read lähevad detailile.</summary>
public sealed record JobTimePartShare(string PartId, int Quantity, double CutMinPerPiece, double MachineExtraMinPerPiece,
    double HumanMinPerPiece, double PersonMinPerPiece, double BlockingMinPerPiece)
{
    /// <summary>Koguaeg tüki kohta: puhas lõikeaeg + masina lisad + inimfaktor.</summary>
    public double TotalMinPerPiece => CutMinPerPiece + MachineExtraMinPerPiece + HumanMinPerPiece;
}

/// <summary>Töö koguaja jaotus (<see cref="JobTime.Compute"/>).</summary>
public sealed class JobTimeBreakdown
{
    public string MachineId { get; init; } = string.Empty;
    /// <summary><c>weighted</c>, <c>legacy</c> (masina plokk) või <c>legacy_facade</c> (human_factor.json laadimata, 2.7.15).</summary>
    public string Mode { get; init; } = HumanFactorConfig.ModeWeighted;
    /// <summary>human_factor.json on laetud (false = 2.7.15 fassaad).</summary>
    public bool ConfigLoaded { get; init; }
    /// <summary>Inimfaktori ajad on kinnitatud (<c>updated_by</c> ei ole tühi).</summary>
    public bool Confirmed { get; init; }
    /// <summary>Masinaaja read: <c>cut</c>, <c>sheet_cycle</c>, <c>between_parts</c>, <c>setup</c>.</summary>
    public IReadOnlyList<JobTimeLine> MachineLines { get; init; } = Array.Empty<JobTimeLine>();
    /// <summary>Inimtegevused Jüri järjekorras (legacy-režiimis kaks rida <c>legacy_sheet</c>, <c>legacy_part</c>).</summary>
    public IReadOnlyList<HumanActivityLine> HumanActivities { get; init; } = Array.Empty<HumanActivityLine>();
    /// <summary>Füüsilised lehed (hinnangus murdosa režiimis murdarv).</summary>
    public double SheetsCount { get; init; }
    /// <summary>Lehed on hinnang („≈ hinnang, nestimata”).</summary>
    public bool SheetsEstimated { get; init; }
    /// <summary>Lehe formaadid, nt "3000×1500" või "4000×1500, 6000×2000".</summary>
    public string SheetFormatText { get; init; } = string.Empty;
    public double MachineMin { get; init; }
    /// <summary>Inimfaktor Σ τ.</summary>
    public double HumanMin { get; init; }
    /// <summary>Inimminutid Σ τ·p.</summary>
    public double PersonMin { get; init; }
    /// <summary>Masinat blokeerivad inimminutid (paletivahetajata masinal).</summary>
    public double BlockingMin { get; init; }
    /// <summary>Töö koguaeg = <see cref="MachineMin"/> + <see cref="HumanMin"/> (Jüri valem).</summary>
    public double TotalMin { get; init; }
    /// <summary>Läbilaskeaeg (info): paletivahetajaga masinal Σ lehtede kaupa max(masinaaeg, inimaeg), muidu <see cref="TotalMin"/>.</summary>
    public double ThroughputMin { get; init; }
    /// <summary>Tükid klassis ≥ <c>final_check.heavy_part_warn_class</c> (vaikimisi P3).</summary>
    public int HeavyPartsCount { get; init; }
    /// <summary>Raskete tükkide käsitsemine + tõsteabivahendi seadistus, min.</summary>
    public double HeavyExtraMin { get; init; }
    /// <summary>Hinnangu vaikeleht on suurem kui masina laud (<c>bed_*</c>, lõppkontroll H23).</summary>
    public bool DefaultSheetExceedsBed { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<JobTimePartShare> PartShares { get; init; } = Array.Empty<JobTimePartShare>();
    /// <summary>Detaili klass id järgi (kaalupõhine režiim).</summary>
    public IReadOnlyDictionary<string, string> PartClassIds { get; init; } = new Dictionary<string, string>();
    /// <summary>Lehed: kaal, restvõre kaal, klassid (kaalupõhine režiim).</summary>
    public IReadOnlyList<HumanFactorSheetInfo> Sheets { get; init; } = Array.Empty<HumanFactorSheetInfo>();
    /// <summary>Lehtede hinnang rühma (materjal + paksus) kaupa; nestingu korral tühi.</summary>
    public IReadOnlyList<JobSheetEstimate> Estimates { get; init; } = Array.Empty<JobSheetEstimate>();
    /// <summary>Detailid (id), mis hinnangu lehele ei mahu (k_i = 0; hoiatus ja lõppkontroll H16).</summary>
    public IReadOnlyList<string> PartsNotFittingSheet { get; init; } = Array.Empty<string>();
    /// <summary>Nestingu korral detailid (id), mis ei ole ühelgi lehel (lehe tegevused ja lehe tsükkel arvestamata, hoiatus
    /// <see cref="JobTime.NotNestedWarning"/>); hinnangu korral tühi.</summary>
    public IReadOnlyList<string> PartsNotNested { get; init; } = Array.Empty<string>();

    /// <summary>Detaili tüki osa; tundmatu id → nullid.</summary>
    public JobTimePartShare PerPartShare(string partId)
        => PartShares.FirstOrDefault(s => string.Equals(s.PartId, partId, StringComparison.Ordinal))
           ?? new JobTimePartShare(partId, 0, 0, 0, 0, 0, 0);

    /// <summary>Masina või inimtegevuse rea minutid võtme järgi (puudub → 0).</summary>
    public double LineMinutes(string key)
        => MachineLines.FirstOrDefault(l => l.Key == key)?.Minutes ?? HumanActivities.FirstOrDefault(l => l.Key == key)?.Minutes ?? 0.0;

    public double CutMin => LineMinutes(JobTime.CutKey);
    /// <summary>Masina lisad: lehe tsükkel + detailidevaheline + seadistus.</summary>
    public double MachineExtraMin => MachineMin - CutMin;
}
