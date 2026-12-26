using FinestSteelCalculator.Core.Geometry;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Lõppkontrolli sisendi (<see cref="FinalCheckInput"/>, w1-check API) koostaja rakenduse andmetest (2.7.16, D7, spetsifikatsiooni
/// ptk 5.3; w2-check-ui). Allikad: <see cref="SharedState"/> (read, nest, seaded, masinad, materjalid, inimfaktor),
/// <see cref="CalcRowItem.LastResult"/> (<see cref="CalcResult"/>), <see cref="JobTimeService"/> ja <c>human_factor.json</c>.
/// <list type="bullet">
/// <item>Valiku (masin, materjaligrupp, mark, paksus) annab kutsuja <see cref="Selection"/>-iga: Kalkulatsiooni leht oma combodest
///   (<c>CalcPage.BuildFinalCheckInput</c>, <c>GetMaterialForRow</c>), mujal <see cref="SelectionFromSharedState"/> samade reeglitega.</item>
/// <item>2.7.15 aeg (H24): iga rea kohta <see cref="PricingService.Calculate"/> samade sisenditega, masin ja seaded
///   <see cref="CutTimeProfile.CloneAsLegacy"/>; ainult kui <c>final_check.show_legacy_time</c> on sees ja profiil ei ole juba 2.7.15.</item>
/// <item>Reegleid kutsutakse täisnimega <c>FinestSteelCalculator.Core.Services.FinalCheck</c> (SharedState.FinalCheck peidab nime).</item>
/// </list>
/// Ei muuda olekut; loeb ainult <c>human_factor.json</c> sisu räsi jaoks.
/// </summary>
public static class FinalCheckInputBuilder
{
    /// <summary>SourceMeta võti: detaili enda teadaolev paksus (BOX, PDF-hinnang, failinime muster); H4.</summary>
    public const string SourceThicknessKey = "source_thickness_mm";
    /// <summary>SourceMeta võti (S0): rea oma paksus, mis ei ole STEP-i plaat – joonise sildilt (sorteerija), korrastaja paksuse kaustast või
    /// operaatori sisestatud paksuse lahtrisse. Paksuse üldvalik ega materjali, margi või seisundi vahetus seda rida ei muuda.</summary>
    public const string OwnThicknessKey = "own_thickness_mm";
    /// <summary>SourceMeta võti: rea oma paksuse allikas (<see cref="OwnThicknessLabel"/>, <see cref="OwnThicknessFolder"/>, <see cref="OwnThicknessManual"/>).</summary>
    public const string OwnThicknessOriginKey = "own_thickness_origin";
    public const string OwnThicknessLabel = "label", OwnThicknessFolder = "folder", OwnThicknessManual = "manual";
    /// <summary>SourceMeta võti: detaili allika materjali tekst (BOX materjal, PDF-hinnangu materjal, failinime muster); H20.</summary>
    public const string SourceMaterialKey = "source_material";
    /// <summary>H24 lävi (ptk 5.3 / 6.2); human_factor.json-is seadet pole.</summary>
    public const double LegacyDiffInfoPct = 30;

    /// <summary>Kalkulatsiooni valik: masin, materjaligrupi silt (<see cref="MaterialConfig.GroupLabel"/>), mark, paksus ja rea materjali
    /// / kontuuride lahendajad (Kalkulatsiooni lehel <c>GetMaterialForRow</c> ja <c>ContoursFor</c>).</summary>
    public sealed record Selection(MachineConfig? Machine, string MaterialGroupLabel, string MaterialMark, double? ThicknessMm,
        Func<CalcRowItem, MaterialConfig?> MaterialForRow, Func<CalcRowItem, IReadOnlyList<ContourInfo>?> ContoursFor);

    /// <summary>Valik <see cref="SharedState"/>-ist (SelectedMachineId, SelectedMaterialGroup/Mark, SelectedThicknessMm), mida Kalkulatsiooni
    /// combod hoiavad ajakohasena (<c>UpdateSharedSelections</c>); rea materjal sama reegliga kui <c>CalcPage.GetMaterialForRow</c>.</summary>
    public static Selection SelectionFromSharedState()
    {
        var machine = SharedState.Machines.FirstOrDefault(m => m.Id == SharedState.SelectedMachineId);
        string group = SharedState.SelectedMaterialGroup ?? string.Empty, mark = SharedState.SelectedMaterialMark ?? string.Empty;
        double? thickness = SharedState.SelectedThicknessMm is double t && t > 0 ? t : null;
        return new Selection(machine, group, mark, thickness, row => MaterialFor(row, group, mark, thickness), CalcPage.ContoursFor);
    }

    /// <summary>Valitud materjalikirje: grupp + mark + täpne paksus (0,001 mm), selle puudumisel lähim paksus; grupp või mark valimata
    /// (tühi või „—…”) → null.</summary>
    public static MaterialConfig? SelectedMaterial(string? groupLabel, string? mark, double? thicknessMm)
    {
        if (!Chosen(groupLabel) || !Chosen(mark)) return null;
        var candidates = SharedState.ChosenFirst().Where(m => m.GroupLabel == groupLabel && MaterialSelection.MatchesDisplay(m, mark, SharedState.SelectedMaterialTemper)).ToList();
        if (candidates.Count == 0) return null;
        if (thicknessMm is double t)
        {
            var exact = candidates.FirstOrDefault(m => Math.Abs(m.ThicknessMm - t) < 0.001);
            if (exact != null) return exact;
            return null; // No silent substitution of another thickness.
        }
        return candidates[0];
    }

    /// <summary>Rea materjal (sama reegel kui <c>CalcPage.GetMaterialForRow</c>): BOX-rida oma margi ja täpse paksusega; STEP-rida (oma
    /// paksusega, <see cref="HasOwnThickness"/>) valitud grupi ja margi kirjega rea enda paksusel (ainult täpne paksus: teist paksust asendajaks ei kasutata); muu rida valitud grupp
    /// ja mark (paksus valitud või rea oma), selle puudumisel rea MaterialKey järgi.</summary>
    public static MaterialConfig? MaterialFor(CalcRowItem row, string? groupLabel, string? mark, double? selectedThicknessMm)
    {
        if (row.SourceType == "BOX")
        {
            string code = MetaString(row.SourceMeta, "box_material");
            return SharedState.Materials.FirstOrDefault(m =>
                string.Equals(m.Mark, code, StringComparison.OrdinalIgnoreCase) && Math.Abs(m.ThicknessMm - row.Thickness) < 0.001);
        }
        if (Chosen(groupLabel) && Chosen(mark))
            return SelectedMaterial(groupLabel, mark, HasOwnThickness(row) ? row.Thickness : selectedThicknessMm ?? row.Thickness);
        return string.IsNullOrEmpty(row.MaterialKey) ? null : SharedState.Materials.FirstOrDefault(m => m.Key == row.MaterialKey);
    }

    /// <summary>Rida, mille paksus on detaili enda oma (STEP-i plaat: <see cref="SourceThicknessKey"/> on SourceMeta-s; S0: sildi, korrastaja
    /// kausta või operaatori paksus <see cref="OwnThicknessKey"/>): selle hind, kaal ja lõikeaeg tulevad rea paksusega materjalikirjest, mitte
    /// kalkulatsioonilehel valitud paksuse kirjest, ja paksuse valiku muutus rida ei puuduta. 2D pind ilma paksuseta ja oma paksuseta DXF-i read
    /// järgivad valitud paksust.</summary>
    public static bool HasOwnThickness(CalcRowItem row)
        => (string.Equals(row.SourceType, "STEP", StringComparison.Ordinal) && MetaDouble(row.SourceMeta, SourceThicknessKey) is > 0)
           || (MetaDouble(row.SourceMeta, OwnThicknessKey) is > 0 && row.Thickness > 0);

    /// <summary>Rea oma paksus (S0): <paramref name="thicknessMm"/> &gt; 0 seab rea paksuse ja märgib selle rea omaks (allikas
    /// <paramref name="origin"/>); muu väärtus eemaldab märke ja rida jääb paksuseta (0), kuni operaator valib – programm paksust ei vali.</summary>
    public static void SetOwnThickness(CalcRowItem row, double thicknessMm, string origin)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (thicknessMm > 0 && double.IsFinite(thicknessMm))
        {
            row.SourceMeta[OwnThicknessKey] = thicknessMm;
            row.SourceMeta[OwnThicknessOriginKey] = origin;
            row.Thickness = thicknessMm;
        }
        else
        {
            row.SourceMeta.Remove(OwnThicknessKey);
            row.SourceMeta.Remove(OwnThicknessOriginKey);
            row.Thickness = 0;
        }
    }

    private static bool Chosen(string? value) => !string.IsNullOrWhiteSpace(value) && !value.StartsWith('—');

    /// <summary>Lõppkontrolli seaded (human_factor.json final_check, masina ploki ülekirjutusega); fail laadimata → vaikeväärtused.</summary>
    public static HumanFactorFinalCheck FinalCheckSettings(string? machineId)
    {
        var hf = SharedState.HumanFactor;
        if (hf == null) return new HumanFactorFinalCheck();
        try { return hf.EffectiveFor(machineId).FinalCheck ?? new HumanFactorFinalCheck(); }
        catch (Exception) { return hf.FinalCheck ?? new HumanFactorFinalCheck(); }
    }

    /// <summary>Režiim (final_check.mode) valitud masinale.</summary>
    public static FinalCheckMode ModeFor(string? machineId) => FinalCheckModes.Parse(FinalCheckSettings(machineId).Mode);

    /// <summary>Masina lõikeaja profiil projektifaili jaoks: "2.7.16" / "2.7.15"; masin puudub → tühi.</summary>
    public static string CutTimeModelOf(MachineConfig? machine)
        => machine == null ? string.Empty : CutTimeProfile.ProfileOf(machine, SharedState.Settings);

    // ── Sisend ─────────────────────────────────────────────────────────────

    /// <summary>Koostab sisendi praegusest olekust. <paramref name="job"/> = <see cref="JobTimeService"/> tulemus (null → arvutatakse).</summary>
    public static FinalCheckInput Build(FinalCheckTrigger trigger, Selection sel, JobTimeBreakdown? job = null)
    {
        ArgumentNullException.ThrowIfNull(sel);
        var settings = SharedState.Settings ?? new AppSettings();
        var machine = sel.Machine;
        var rows = SharedState.CalcRows.ToList();
        var sheets = SharedState.NestSheets;
        job ??= JobTimeService.For(JobTimeService.NestMatches(sheets, rows) ? sheets : null, rows, machine);
        var fc = FinalCheckSettings(machine?.Id);
        var order = CutTimeSources.Order(settings, machine);
        bool lttInOrder = order.Contains(CutTimeSources.Ltt) && machine != null && LttCutTimeModel.IsMapped(machine);
        var selectedMaterial = SelectedMaterial(sel.MaterialGroupLabel, sel.MaterialMark, sel.ThicknessMm);
        string selectedKey = selectedMaterial?.Key
            ?? (Chosen(sel.MaterialGroupLabel) && Chosen(sel.MaterialMark) ? $"{sel.MaterialGroupLabel} / {sel.MaterialMark}" : string.Empty);
        string profile = machine == null ? CutTimeProfile.V2716 : CutTimeProfile.ProfileOf(machine, settings);
        string selectedGas = CutTimeModel.NormalizeGas(SharedState.SelectedCutGas);

        // 2.7.15 aeg samade sisenditega (H24), ainult kui seda küsitakse ja profiil pole juba 2.7.15.
        (MachineConfig Machine, AppSettings Settings)? legacy = null;
        if (fc.ShowLegacyTime && machine != null && profile != CutTimeProfile.V2715)
        {
            try { legacy = CutTimeProfile.CloneAsLegacy(machine, settings); }
            catch (Exception ex) { AppLogger.Log("FinalCheck", $"2.7.15 profiili koopia ebaõnnestus, 2.7.15 aega ei näidata: {ex.Message}"); }
        }

        var selectedSizes = SelectedSheetSizes();
        var inputRows = new List<FinalCheckRow>(rows.Count);
        var usedGases = new List<string>();
        foreach (var row in rows)
        {
            var mat = sel.MaterialForRow(row);
            var res = row.LastResult;
            var np = row.ToNormalizedPart();
            double? legacyMin = null;
            if (legacy is { } lg && mat != null && res != null)
            {
                try
                {
                    legacyMin = PricingService.Calculate(row.Width, row.Height, row.Area, row.Perimeter, row.Thickness, row.PierceCount,
                        row.Quantity, mat, lg.Machine, lg.Settings, SharedState.Technologies, SharedState.CutTimeCalibration,
                        SharedState.SelectedCutGas, SharedState.CuttingParameters, sel.ContoursFor(row), SharedState.TruTopsRules).CutTimeMin;
                }
                catch (Exception ex) { AppLogger.Log("FinalCheck", $"2.7.15 aeg reale „{row.Name}” ebaõnnestus: {ex.Message}"); }
            }
            if (res != null && res.CutGas.Length > 0 && !usedGases.Contains(res.CutGas, StringComparer.OrdinalIgnoreCase))
                usedGases.Add(res.CutGas);
            bool isBox = string.Equals(row.SourceType, "BOX", StringComparison.OrdinalIgnoreCase);
            bool materialMatches = !isBox || mat == null || !Chosen(sel.MaterialMark)
                                   || string.Equals(Compact(mat.Mark), Compact(sel.MaterialMark), StringComparison.OrdinalIgnoreCase);
            inputRows.Add(new FinalCheckRow
            {
                RowId = row.Id,
                MachiningPathsHash = PartPathGeometry.Fingerprint(row.OpenCutPaths, row.EngravingPaths),
                Name = row.Name,
                Quantity = row.Quantity,
                ThicknessMm = row.Thickness,
                SourceThicknessMm = MetaDouble(row.SourceMeta, SourceThicknessKey),
                SourceMaterialText = MetaString(row.SourceMeta, SourceMaterialKey) is { Length: > 0 } sm ? sm : null,
                MaterialKey = row.MaterialKey,
                MaterialMatchesSelected = materialMatches,
                BoxMaterialMissing = isBox && mat == null,
                PriceMissing = mat != null && mat.PricePerKg <= 0 && mat.PricePerM2 <= 0,
                DensityDoubt = mat != null && MaterialDensity.IsDoubtful(mat) ? (mat.Density, MaterialDensity.Expected(mat.Mark)!.Value) : null,
                WidthMm = np.WidthMm > 0 ? np.WidthMm : row.Width,
                HeightMm = np.HeightMm > 0 ? np.HeightMm : row.Height,
                WeightKgPerPiece = row.WeightKg,
                CutTimeMin = row.CutTimeMin,
                LegacyCutTimeMin = legacyMin,
                SourceKind = res?.CutTimeSourceKind ?? string.Empty,
                LttRowMissing = res != null && lttInOrder && !res.CutTimeLtt,
                PierceMissing = res?.LttPierceMissing ?? false,
                LttUnverified = res?.LttUnverified ?? false,
                LowAccuracy = res?.LowAccuracy ?? false,
                LowAccuracyText = res?.LowAccuracyMdapePct is double mdape ? $"MdAPE {mdape.ToString("0", CultureInfo.InvariantCulture)} %" : string.Empty,
                Extrapolated = res != null && (res.Extrapolated || res.CutTimeNearestLayer),
                LttEstimatedContours = res?.LttEstimatedContours ?? false,
                EstimateOnly = row.SourceMeta.ContainsKey("estimate_only"),
                ImportBlocked = row.ImportBlocked,
                DxfInches = MetaInt(row.SourceMeta, "dxf_insunits") == 1 || Math.Abs((MetaDouble(row.SourceMeta, "unit_scale") ?? 0) - 25.4) < 1e-6,
                DxfUnitsUnconfirmed = MetaBool(row.SourceMeta, "units_confirmed") == false,
                GasMismatch = selectedGas.Length > 0 && res != null && res.CutGas.Length > 0
                              && !string.Equals(selectedGas, res.CutGas, StringComparison.OrdinalIgnoreCase),
                PartClassId = job != null && job.PartClassIds.TryGetValue(row.Id, out var cls) ? cls : string.Empty,
                DoesNotFitSheet = selectedSizes.Count > 0
                    ? !selectedSizes.Any(size => FitsSheet(np.WidthMm > 0 ? np.WidthMm : row.Width,
                        np.HeightMm > 0 ? np.HeightMm : row.Height, size.W, size.H))
                    : job?.PartsNotFittingSheet.Contains(row.Id) == true,
            });
        }

        var (maxW, maxH) = LargestKnownSheet(machine?.Id, sheets);
        var hf = SharedState.HumanFactor;
        return new FinalCheckInput
        {
            Trigger = trigger,
            Language = string.IsNullOrWhiteSpace(settings.Language) ? "et" : settings.Language,
            ClientName = SharedState.SelectedClientName ?? string.Empty,
            MachineId = machine?.Id ?? string.Empty,
            MachineCode = machine?.MonitorCodeOrDefault ?? string.Empty,
            MachineVendor = machine?.Vendor ?? string.Empty,
            MachineBedWidthMm = machine == null ? 0 : MachineSheetPolicy.Bed(machine).Width,
            MachineBedHeightMm = machine == null ? 0 : MachineSheetPolicy.Bed(machine).Height,
            SelectedSheetFitCalculated = selectedSizes.Count > 0,
            SelectedSheetFormats = string.Join(" / ", selectedSizes.Select(s => $"{s.W:0.###} × {s.H:0.###} mm")),
            MaxSheetWidthMm = maxW,
            MaxSheetHeightMm = maxH,
            SourceOrder = order.ToList(),
            CutTimeSourceMode = CutTimeSources.Normalize(settings.CutTimeSource),
            CutTimeProfile = profile,
            SelectedMaterialKey = selectedKey,
            SelectedMaterialName = selectedMaterial?.Name ?? string.Empty,
            SelectedMaterialFamily = selectedMaterial?.Group ?? string.Empty,
            SelectedMaterialMark = selectedMaterial?.Mark ?? (Chosen(sel.MaterialMark) ? sel.MaterialMark : string.Empty),
            SelectedMaterialFound = selectedMaterial != null,
            SelectedThicknessMm = sel.ThicknessMm,
            SelectedMaterialThicknessMm = selectedMaterial?.ThicknessMm,
            SelectedGas = selectedGas,
            UsedGasesText = string.Join(", ", usedGases),
            Rows = inputRows,
            Nest = NestOf(machine, rows, sheets),
            HumanFactor = new FinalCheckHumanFactor
            {
                Unconfirmed = hf != null && !hf.IsConfirmed,
                LegacyMachine = hf != null && machine != null && hf.IsLegacyFor(machine),
                SheetsEstimated = job?.SheetsEstimated ?? false,
                DefaultSheetExceedsBed = job?.DefaultSheetExceedsBed ?? false,
                DefaultSheetText = job?.SheetFormatText ?? string.Empty,
                HeavyPartsCount = job?.HeavyPartsCount ?? 0,
                HeavyExtraMin = job?.HeavyExtraMin ?? 0,
            },
            LttTimeCorrectionPct = machine?.LttTimeCorrectionPct ?? 100,
            ActivityFactorScalesTime = settings.ActivityFactorScalesTime,
            MachineActivityFactorPct = machine?.ActivityFactorPct,
            ShowLegacyTime = fc.ShowLegacyTime,
            LegacyDiffInfoPct = LegacyDiffInfoPct,
            Require = fc.Require ?? new List<string> { "material", "thickness" },
            HeavyPartWarnClass = string.IsNullOrWhiteSpace(fc.HeavyPartWarnClass) ? "P3" : fc.HeavyPartWarnClass,
            MachineTimeFieldsHash = MachineTimeFieldsHash(machine),
            HumanFactorFileHash = HumanFactorFileHash(),
        };
    }

    /// <summary>Nesti olek: füüsilised lehed (Σ RepeatCount detailidega lehtedel), osaline (<see cref="MonitorSheetWriter.FromNest"/>),
    /// nestimise hetke masin ja paksus (<see cref="SharedState.NestOrigin"/>, ainult sama lehtede loendi kohta – <see cref="SharedState.NestSheets"/>
    /// omistus hoiab päritolu loendi vahetusel ajakohase, muu loend annab tühja masina ja H11 jääb ära); nesti pole → null.</summary>
    public static FinalCheckNest? NestOf(MachineConfig? machine, IReadOnlyList<CalcRowItem> rows, IReadOnlyList<NestSheet>? sheets)
    {
        if (sheets == null || !sheets.Any(s => s != null && s.PlacedParts.Count > 0)) return null;
        bool partial = false;
        try
        {
            string company = string.IsNullOrWhiteSpace(SharedState.SelectedClientName)
                ? SharedState.Settings?.MonitorCompanyName ?? string.Empty : SharedState.SelectedClientName;
            partial = MonitorSheetWriter.FromNest(sheets, rows.Select(r => r.ToPart()).ToList(), SharedState.Materials, machine, company).IsPartial;
        }
        catch (Exception ex) { AppLogger.Log("FinalCheck", $"Nesti osalisuse kontroll ebaõnnestus: {ex.Message}"); }
        var origin = SharedState.NestOrigin;
        bool sameNest = origin != null && ReferenceEquals(origin.Sheets, sheets);
        return new FinalCheckNest
        {
            PhysicalSheets = HumanFactor.Job(machine, sheets).PhysicalSheets,
            Partial = partial,
            MachineId = sameNest ? origin!.MachineId ?? string.Empty : string.Empty,
            ThicknessMm = sameNest ? origin!.ThicknessMm : null,
        };
    }

    /// <summary>Pindalalt suurim üksik teadaolev leht: masina <c>default_sheets</c> (human_factor.json, masina ploki ülekirjutusega),
    /// üldine <c>estimate.default_sheet</c> ja nesti lehed. Ümbrist max(w) × max(h) ei kasutata (lisamärkus p 2). Lehti pole → (0, 0).</summary>
    internal static IReadOnlyList<(double W, double H)> SelectedSheetSizes()
    {
        var text = new List<string> { SharedState.PrimarySheetSizeText };
        if (SharedState.UseSecondarySheet) text.Add(SharedState.SecondarySheetSizeText);
        if (SharedState.UseTertiarySheet) text.Add(SharedState.TertiarySheetSizeText);
        text.AddRange(SharedState.AdditionalSheetSizes);
        return text.Select(SharedState.ParseSheetSizeOrZero).Where(s => s.Width > 0 && s.Height > 0)
            .Select(s => (W: s.Width, H: s.Height)).Distinct().ToList();
    }

    private static bool FitsSheet(double w, double h, double sw, double sh)
        => (w <= sw + 1e-6 && h <= sh + 1e-6) || (h <= sw + 1e-6 && w <= sh + 1e-6);

    public static (double W, double H) LargestKnownSheet(string? machineId, IReadOnlyList<NestSheet>? sheets)
    {
        var selected = SelectedSheetSizes();
        if (selected.Count > 0) return selected.OrderByDescending(s => s.W * s.H).First();
        double bestW = 0, bestH = 0, bestArea = 0;
        void Offer(double w, double h)
        {
            if (!(w > 0) || !(h > 0) || !double.IsFinite(w) || !double.IsFinite(h)) return;
            if (w * h > bestArea) { bestArea = w * h; bestW = w; bestH = h; }
        }
        var hf = SharedState.HumanFactor;
        if (hf != null)
        {
            HumanFactorEstimate? est = null;
            try { est = hf.EffectiveFor(machineId).Estimate; } catch (Exception) { est = hf.Estimate; }
            foreach (var d in est?.DefaultSheets ?? new List<HumanFactorDefaultSheet>())
                if (d != null) Offer(d.W, d.H);
            if ((est?.DefaultSheets == null || est.DefaultSheets.Count == 0) && JobTime.TryParseSheet(est?.DefaultSheet, out double dw, out double dh))
                Offer(dw, dh);
        }
        foreach (var s in sheets ?? Array.Empty<NestSheet>())
            if (s != null) Offer(s.Width, s.Height);
        return (bestW, bestH);
    }

    /// <summary>Valitud masina machines.json kirje (SerializeMachines) SHA-256 esimesed 16 märki; masinata tühi.</summary>
    public static string MachineTimeFieldsHash(MachineConfig? machine)
    {
        if (machine == null) return string.Empty;
        try { return Hash(SettingsRepository.SerializeMachines(new[] { machine })); }
        catch (Exception ex)
        {
            AppLogger.Log("FinalCheck", $"Masina kirje räsi ebaõnnestus: {ex.Message}");
            return Hash(machine.Id);
        }
    }

    /// <summary>human_factor.json sisu SHA-256 esimesed 16 märki; fail puudub → tühi.</summary>
    public static string HumanFactorFileHash()
    {
        try
        {
            string path = HumanFactorRepository.PathIn(App.ConfigDir);
            return File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))[..16] : string.Empty;
        }
        catch (Exception) { return string.Empty; }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty)))[..16];

    // ── Impordi lähteandmed (H4, H20) ──────────────────────────────────────

    /// <summary>Salvestab impordil rea SourceMeta-sse detaili enda teadaoleva paksuse (<paramref name="ownThicknessMm"/> &gt; 0: BOX,
    /// PDF-hinnang, DXF-i paksus) ja allika materjali teksti (BOX materjal, PDF-hinnangu materjal; nende puudumisel failinimi
    /// <c>final_check.filename_patterns</c> järgi). Failinime mustri paksus täidab paksuse ainult siis, kui detail seda ise ei tea.</summary>
    public static void StoreSourceMeta(CalcRowItem row, double ownThicknessMm, string? materialText, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(row);
        var patterns = FinalCheckSettings(SharedState.SelectedMachineId).FilenamePatterns;
        if (ownThicknessMm > 0 && double.IsFinite(ownThicknessMm))
            row.SourceMeta[SourceThicknessKey] = ownThicknessMm;
        else if (SourceThicknessFromFileName(fileName, patterns) is double t)
            row.SourceMeta[SourceThicknessKey] = t;
        string material = (materialText ?? string.Empty).Trim();
        if (material.Length == 0) material = SourceMaterialFromFileName(fileName, patterns) ?? string.Empty;
        if (material.Length > 0) row.SourceMeta[SourceMaterialKey] = material;
    }

    /// <summary>Failinimest materjal (<c>final_check.filename_patterns</c>, kind = material): esimene sobiv regex; rühm 1 või kogu vaste.</summary>
    public static string? SourceMaterialFromFileName(string? fileName, IEnumerable<HumanFactorFilenamePattern>? patterns)
        => MatchFileName(fileName, patterns, "material");

    /// <summary>Failinimest paksus (kind = thickness), koma või punkt kümnendmärgina.</summary>
    public static double? SourceThicknessFromFileName(string? fileName, IEnumerable<HumanFactorFilenamePattern>? patterns)
    {
        string? text = MatchFileName(fileName, patterns, "thickness");
        return text != null && double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) && t > 0 ? t : null;
    }

    private static string? MatchFileName(string? fileName, IEnumerable<HumanFactorFilenamePattern>? patterns, string kind)
    {
        if (string.IsNullOrWhiteSpace(fileName) || patterns == null) return null;
        string name = Path.GetFileNameWithoutExtension(fileName);
        foreach (var p in patterns)
        {
            if (p == null || string.IsNullOrWhiteSpace(p.Regex) || !string.Equals(p.Kind?.Trim(), kind, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var m = Regex.Match(name, p.Regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
                if (!m.Success) continue;
                string value = (m.Groups.Count > 1 ? m.Groups[1].Value : m.Value).Trim();
                if (value.Length > 0) return value;
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
            {
                AppLogger.Log("FinalCheck", $"final_check.filename_patterns vigane regex „{p.Regex}”: {ex.Message}");
            }
        }
        return null;
    }

    // ── SourceMeta lugemine (väärtus võib olla arv, tekst, tõeväärtus või JsonElement projektifailist) ──

    public static string MetaString(IDictionary<string, object> meta, string key)
    {
        if (meta == null || !meta.TryGetValue(key, out var value) || value == null) return string.Empty;
        if (value is JsonElement je) return je.ValueKind switch
        {
            JsonValueKind.String => je.GetString() ?? string.Empty,
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            _ => je.ToString(),
        };
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    public static double? MetaDouble(IDictionary<string, object> meta, string key)
    {
        if (meta == null || !meta.TryGetValue(key, out var value) || value == null) return null;
        switch (value)
        {
            case double d: return double.IsFinite(d) ? d : null;
            case float f: return f;
            case int i: return i;
            case long l: return l;
            case decimal m: return (double)m;
            case JsonElement je when je.ValueKind == JsonValueKind.Number && je.TryGetDouble(out double jd): return jd;
            case JsonElement je when je.ValueKind == JsonValueKind.String: return ParseDouble(je.GetString());
            case string s: return ParseDouble(s);
            default: return null;
        }
    }

    public static int? MetaInt(IDictionary<string, object> meta, string key)
        => MetaDouble(meta, key) is double d && Math.Abs(d - Math.Round(d)) < 1e-9 ? (int)Math.Round(d) : null;

    public static bool? MetaBool(IDictionary<string, object> meta, string key)
    {
        if (meta == null || !meta.TryGetValue(key, out var value) || value == null) return null;
        return value switch
        {
            bool b => b,
            JsonElement { ValueKind: JsonValueKind.True } => true,
            JsonElement { ValueKind: JsonValueKind.False } => false,
            JsonElement { ValueKind: JsonValueKind.String } je => bool.TryParse(je.GetString(), out bool jb) ? jb : null,
            string s => bool.TryParse(s, out bool sb) ? sb : null,
            _ => null,
        };
    }

    private static double? ParseDouble(string? s)
        => s != null && double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;

    private static string Compact(string? s) => new string((s ?? string.Empty).Where(char.IsLetterOrDigit).ToArray());

    // ── Akna tabel 1: materjaligrupid ─────────────────────────────────────

    /// <summary>Materjaligrupp (rea materjali võti + paksus) lõppkontrolli akna tabelis 1 (ptk 5.2).</summary>
    public sealed record MaterialGroupSummary(string MaterialKey, string MaterialName, double ThicknessMm, bool ThicknessDiffers,
        double MinRowThicknessMm, double MaxRowThicknessMm, int Rows, int Pieces, double WeightKg, double Sheets, bool SheetsEstimated,
        string SourceText, string SourceCounts);

    /// <summary>Read rühmitatuna materjali võtme ja paksuse järgi; lehed nestist (lehed, millel on rühma detaile) või hinnangust
    /// (<see cref="JobTimeBreakdown.Estimates"/>); allikatekst = ridade LTT tabel / PAR / kiht ja v_GK (<see cref="CalcResult.CutTimeSource"/>);
    /// allikate jaotus LTT / LST / kalibreeritud / PAR / reeglid.</summary>
    public static IReadOnlyList<MaterialGroupSummary> MaterialGroups(FinalCheckInput input, IReadOnlyList<CalcRowItem> rows,
        JobTimeBreakdown? job, IReadOnlyList<NestSheet>? sheets, bool english)
    {
        ArgumentNullException.ThrowIfNull(input);
        var byId = rows.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var groups = new List<MaterialGroupSummary>();
        foreach (var g in input.Rows.GroupBy(r => (Key: r.MaterialKey ?? string.Empty, T: Math.Round(r.ThicknessMm, 3))))
        {
            var list = g.ToList();
            var calcRows = list.Select(r => byId.TryGetValue(r.RowId, out var cr) ? cr : null).Where(r => r != null).Select(r => r!).ToList();
            var mat = SharedState.Materials.FirstOrDefault(m => m.Key == g.Key.Key);
            string name = mat?.Name ?? (g.Key.Key.Length > 0 ? g.Key.Key : english ? "(material not selected)" : "(materjal valimata)");
            bool differs = input.SelectedThicknessMm is double sel && Math.Abs(sel - g.Key.T) > 0.001;
            var ids = new HashSet<string>(list.Select(r => r.RowId), StringComparer.Ordinal);
            double sheetCount = 0;
            bool estimated = false;
            if (sheets != null && sheets.Any(s => s.PlacedParts.Count > 0))
            {
                foreach (var s in sheets)
                    if (s.PlacedParts.Any(p => ids.Contains(p.Part.Id))) sheetCount += Math.Max(1, s.RepeatCount);
            }
            else if (job != null)
            {
                foreach (var e in job.Estimates)
                    if (string.Equals(e.MaterialKey?.Trim(), g.Key.Key.Trim(), StringComparison.OrdinalIgnoreCase) && Math.Abs(e.ThicknessMm - g.Key.T) < 0.001)
                    { sheetCount += e.Sheets; estimated = true; }
            }
            int ltt = 0, lst = 0, cal = 0, par = 0, rules = 0;
            var sourceTexts = new List<string>();
            foreach (var cr in calcRows)
            {
                var res = cr.LastResult;
                if (res == null) { rules++; continue; }
                switch ((res.CutTimeSourceKind ?? string.Empty).Trim().ToLowerInvariant())
                {
                    case CutTimeSourceKinds.Ltt:
                        if (res.CutTimeSource.Contains("LST", StringComparison.Ordinal)) lst++; else ltt++;
                        break;
                    case CutTimeSourceKinds.Calibration:
                    case CutTimeSourceKinds.NearestLayer: cal++; break;
                    case CutTimeSourceKinds.BySoftPar: par++; break;
                    default: rules++; break;
                }
                string text = SourceSummary(res);
                if (text.Length > 0 && !sourceTexts.Contains(text)) sourceTexts.Add(text);
            }
            var counts = new List<string>();
            if (ltt > 0) counts.Add($"LTT {ltt}");
            if (lst > 0) counts.Add($"LST {lst}");
            if (cal > 0) counts.Add((english ? "calibrated " : "kalibreeritud ") + cal);
            if (par > 0) counts.Add($"PAR {par}");
            if (rules > 0) counts.Add((english ? "rules " : "reeglid ") + rules);
            groups.Add(new MaterialGroupSummary(g.Key.Key, name, g.Key.T, differs,
                list.Min(r => r.ThicknessMm), list.Max(r => r.ThicknessMm), list.Count, list.Sum(r => Math.Max(0, r.Quantity)),
                list.Sum(r => Math.Max(0, r.Quantity) * Math.Max(0, r.WeightKgPerPiece)), sheetCount, estimated,
                string.Join("; ", sourceTexts.Take(2)) + (sourceTexts.Count > 2 ? " …" : string.Empty), string.Join(" / ", counts)));
        }
        return groups;
    }

    /// <summary>Allika lühikirjeldus: LTT tabel / PAR-fail / kalibreeringu kiht ja v_GK allikatekstist (esimene lõik enne „;”).</summary>
    private static string SourceSummary(CalcResult res)
    {
        string text = (res.CutTimeSource ?? string.Empty).Trim();
        int cut = text.IndexOf(';');
        if (cut > 0) text = text[..cut].Trim();
        if (res.CutTimeLtt && res.LttKey.Length > 0) text = $"LTT {res.LttKey}" + (text.Length > 0 ? $" – {text}" : string.Empty);
        return text.Length > 90 ? text[..87] + "…" : text;
    }
}
