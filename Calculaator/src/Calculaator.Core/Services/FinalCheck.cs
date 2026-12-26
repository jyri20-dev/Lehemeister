using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Core.Services;

/// <summary>
/// Lõppkontrolli reeglid (2.7.16, D7, spetsifikatsiooni ptk 5.3) ja sõrmejälg (ptk 5.4). Puhas funktsioon: sisend on DTO
/// (<see cref="FinalCheckInput"/>), väljund on leidude nimekiri; WPF-i, failisüsteemi ega SharedState-i pole.
/// <list type="bullet">
/// <item>Koodid: "REQ" (kohustuslik materjal/paksus, viga kõigil päästikutel) ja "H1"…"H25".</item>
/// <item>Üks kirje reegli kohta (H6 ja H16 võivad anda ühe vea- ja ühe hoiatuskirje); <c>RowIds</c> = mõjutatud read;
///   teade nimetab ridade arvu ja kuni 3 nime.</item>
/// <item>Järjestus: Error → Warning → Info, sama taseme sees koodi järgi (REQ, H1, H2 … H24).</item>
/// </list>
/// Teated on eesti (<c>Message</c>) ja inglise (<c>MessageEn</c>) keeles; arvud eesti tekstis komaga.
/// </summary>
public static class FinalCheck
{
    /// <summary>Kohustuslike valikute kood (final_check.require).</summary>
    public const string RequiredCode = "REQ";

    /// <summary>Paksuste võrdluse tolerants (H1, H2, H11), mm.</summary>
    public const double ThicknessToleranceMm = 0.001;
    /// <summary>Detaili enda paksuse tolerants (H4), mm.</summary>
    public const double SourceThicknessToleranceMm = 0.05;

    private const double Eps = 1e-9;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>Alati kontrollitavad kohustuslikud valikud (final_check.require kaks esimest; eemaldada ei saa).</summary>
    private static readonly string[] DefaultRequire = { "material", "thickness", "machine" };

    // ── Reeglid ───────────────────────────────────────────────────────────────

    /// <summary>Kontrollib sisendi reeglitega REQ, H1–H24. Tühi nimekiri = kõik korras.</summary>
    public static IReadOnlyList<FinalCheckIssue> Evaluate(FinalCheckInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var rows = (input.Rows ?? Array.Empty<FinalCheckRow>()).Where(r => r != null).ToList();
        var hf = input.HumanFactor ?? new FinalCheckHumanFactor();
        var issues = new List<FinalCheckIssue>();
        double? selected = Positive(input.SelectedThicknessMm);
        bool lttFirst = string.Equals((input.SourceOrder ?? Array.Empty<string>()).FirstOrDefault()?.Trim(), "ltt", StringComparison.OrdinalIgnoreCase);

        Required(input, rows, issues);

        // H1: rea paksus ≠ valitud paksus (0,001 mm).
        if (selected is double sel)
            AddRows(issues, "H1", FinalCheckLevel.Warning,
                rows.Where(r => double.IsFinite(r.ThicknessMm) && r.ThicknessMm > 0 && Math.Abs(r.ThicknessMm - sel) > ThicknessToleranceMm + Eps).ToList(),   // paksuseta rida (≤ 0) on REQ viga
                $"Rea paksus erineb valitud paksusest {MmEt(sel)}", $"Row thickness differs from the selected thickness {Mm(sel)}",
                r => (MmEt(r.ThicknessMm), Mm(r.ThicknessMm)));

        // H2: valitud paksusega materjalikirjet pole, kasutati lähimat. Viga Monitori/pakkumise väljundis.
        if (selected is double sel2 && input.SelectedMaterialThicknessMm is double mt && double.IsFinite(mt)
            && Math.Abs(mt - sel2) > ThicknessToleranceMm + Eps)
        {
            bool error = input.Trigger is FinalCheckTrigger.ExportXlsx or FinalCheckTrigger.ExportExcel
                or FinalCheckTrigger.ExportXml or FinalCheckTrigger.QuoteSave;
            issues.Add(new FinalCheckIssue("H2", error ? FinalCheckLevel.Error : FinalCheckLevel.Warning,
                $"Valitud paksusega {MmEt(sel2)} materjalikirjet pole, kasutati lähimat paksust {MmEt(mt)} (hind ja kaal selle järgi)"
                + (error ? ". Vali olemasolev paksus enne väljundit." : "."),
                $"No material entry with the selected thickness {Mm(sel2)}; the nearest thickness {Mm(mt)} was used (price and weight from it)"
                + (error ? ". Select an existing thickness before the output." : "."),
                Array.Empty<string>()));
        }

        // H3: BOX-materjali vaste puudub (hind 0).
        AddRows(issues, "H3", FinalCheckLevel.Error, rows.Where(r => r.BoxMaterialMissing).ToList(),
            "BOX-materjali vastet materials.json-is pole (hind 0)", "BOX material not found in materials.json (price 0)");

        // H4: detaili enda paksus ≠ rea paksus (0,05 mm).
        AddRows(issues, "H4", FinalCheckLevel.Warning,
            rows.Where(r => r.ThicknessMm > 0 && Positive(r.SourceThicknessMm) is double st && Math.Abs(st - r.ThicknessMm) > SourceThicknessToleranceMm + Eps).ToList(),   // paksuseta rida (≤ 0) on REQ viga
            "Detaili enda paksus erineb rea paksusest", "The part's own thickness differs from the row thickness",
            r => ($"detail {MmEt(r.SourceThicknessMm!.Value)}, rida {MmEt(r.ThicknessMm)}", $"part {Mm(r.SourceThicknessMm!.Value)}, row {Mm(r.ThicknessMm)}"));

        // H5: LTT rida või torkeaeg puudub / aeg kalibreerimata – ainult masinal, kelle järjekorras on "ltt" esimene.
        if (lttFirst)
            AddRows(issues, "H5", FinalCheckLevel.Warning,
                rows.Where(r => r.LttRowMissing || r.PierceMissing || IsKind(r, "nearest_layer") || IsKind(r, "rules")).ToList(),
                "LTT rida või torkeaeg puudub, aeg on kalibreerimata (masina esimene allikas on LTT)",
                "LTT row or pierce time missing, the time is uncalibrated (the machine's first source is LTT)",
                H5Reason);

        // H6: DXF ühik kinnitamata (viga) või tollides (hoiatus).
        AddRows(issues, "H6", FinalCheckLevel.Error, rows.Where(r => r.DxfUnitsUnconfirmed).ToList(),
            "DXF-i ühik on kinnitamata, mõõdud võivad olla valed", "DXF units are unconfirmed, the dimensions may be wrong");
        AddRows(issues, "H6", FinalCheckLevel.Warning, rows.Where(r => r.DxfInches && !r.DxfUnitsUnconfirmed).ToList(),
            "DXF on tollides (teisendatud mm-ks), kontrolli mõõte", "DXF is in inches (converted to mm), check the dimensions");

        // H7: hinnanguline PDF-mudel. Viga Monitori väljundis (XLSX, Kalkulatsiooni Excel, XML).
        {
            bool error = input.Trigger is FinalCheckTrigger.ExportXlsx or FinalCheckTrigger.ExportExcel or FinalCheckTrigger.ExportXml;
            AddRows(issues, "H7", error ? FinalCheckLevel.Error : FinalCheckLevel.Warning, rows.Where(r => r.EstimateOnly).ToList(),
                "Hinnanguline PDF-mudel, tegelik lõikegeomeetria puudub" + (error ? " (asenda laotus-DXF-iga enne Monitori väljundit)" : ""),
                "Estimated PDF model, no real cutting geometry" + (error ? " (replace it with a layout DXF before the Monitor output)" : ""));
        }

        // H8: LTT kontuurideta hinnang.
        AddRows(issues, "H8", FinalCheckLevel.Info, rows.Where(r => r.LttEstimatedContours).ToList(),
            "LTT aeg on hinnatud ilma kontuurideta", "LTT time was estimated without contours");

        // H9: blokeeriv impordiviga (UI lubab põhjendusega üle kirjutada).
        AddRows(issues, "H9", FinalCheckLevel.Error, rows.Where(r => r.ImportBlocked).ToList(),
            "Blokeeriv impordiviga: kuju, lõikepikkus või ühik ei ole usaldusväärne",
            "Blocking import error: shape, cut length or units are not reliable");

        var nest = input.Nest;
        // H10: osaline nest.
        if (nest is { Partial: true })
            issues.Add(new FinalCheckIssue("H10", FinalCheckLevel.Warning,
                "Nest on osaline: kõik detailid ei mahtunud lehtedele.",
                "The nest is partial: not all parts were placed on the sheets.", Array.Empty<string>()));

        // H11: nest tehti teise masina või paksusega.
        if (nest != null)
        {
            bool machineDiffers = !IsBlank(nest.MachineId) && !IsBlank(input.MachineId)
                && !string.Equals(nest.MachineId.Trim(), input.MachineId.Trim(), StringComparison.OrdinalIgnoreCase);
            bool thicknessDiffers = Positive(nest.ThicknessMm) is double nt && selected is double sel3
                && Math.Abs(nt - sel3) > ThicknessToleranceMm + Eps;
            if (machineDiffers || thicknessDiffers)
            {
                string nestT = Positive(nest.ThicknessMm) is double n1 ? MmEt(n1) : "?", nestTEn = Positive(nest.ThicknessMm) is double n2 ? Mm(n2) : "?";
                string selT = selected is double s1 ? MmEt(s1) : "?", selTEn = selected is double s2 ? Mm(s2) : "?";
                issues.Add(new FinalCheckIssue("H11", FinalCheckLevel.Warning,
                    $"Nest tehti teise masina või paksusega (nest: {Show(nest.MachineId)}, {nestT}; valitud: {Show(input.MachineId)}, {selT}). Arvuta nest uuesti.",
                    $"The nest was made with a different machine or thickness (nest: {Show(nest.MachineId)}, {nestTEn}; selected: {Show(input.MachineId)}, {selTEn}). Rebuild the nest.",
                    Array.Empty<string>()));
            }
        }

        // H12: LTT aja korrektsioon ≠ 100 % või aktiivsusfaktor skaleerib aega. Sama tingimus mis ajamudelis ja
        // PricingService.TimeCorrectionWarning-is (H12 asendab selle hüpiku, ptk 5.1): korrektsioon ≤ 0 või mittearv = 100 %
        // (MachineConfig.LttTimeCorrectionFactor); aktiivsus skaleerib ainult siis, kui 0 < masina aktiivsus < 100.
        {
            double corrPct = input.LttTimeCorrectionPct;
            bool correction = double.IsFinite(corrPct) && corrPct > 0 && Math.Abs(corrPct - 100) > 1e-6;
            double? activity = input.MachineActivityFactorPct is double a && double.IsFinite(a) ? a : null;
            bool scaled = input.ActivityFactorScalesTime && (activity is not double act || (act > 0 && act < 100));
            if (correction || scaled)
            {
                var et = new List<string>(); var en = new List<string>();
                if (correction) { et.Add($"LTT aja korrektsioon {NumEt(corrPct, "0.##")} % (mitte 100 %)"); en.Add($"LTT time correction {Num(corrPct, "0.##")} % (not 100 %)"); }
                if (scaled)
                {
                    string pctEt = activity is double p1 ? $" {NumEt(p1, "0.#")} %" : "", pctEn = activity is double p2 ? $" {Num(p2, "0.#")} %" : "";
                    et.Add($"aktiivsusfaktor{pctEt} skaleerib lõikeaega"); en.Add($"the activity factor{pctEn} scales the cut time");
                }
                issues.Add(new FinalCheckIssue("H12", FinalCheckLevel.Info,
                    "Lõikeaega on korrigeeritud: " + string.Join("; ", et) + ".",
                    "The cut time is adjusted: " + string.Join("; ", en) + ".", Array.Empty<string>()));
            }
        }

        // H13: inimfaktor kinnitamata või masin legacy-režiimis.
        if (hf.Unconfirmed || hf.LegacyMachine)
        {
            var et = new List<string>(); var en = new List<string>();
            if (hf.Unconfirmed) { et.Add("inimfaktori ajad on kinnitamata (human_factor.json updated_by on tühi)"); en.Add("human factor times are unconfirmed (human_factor.json updated_by is empty)"); }
            if (hf.LegacyMachine) { et.Add("masin on inimfaktori legacy-režiimis (2.7.15 handling_* ajad)"); en.Add("the machine uses the legacy human factor mode (2.7.15 handling_* times)"); }
            issues.Add(new FinalCheckIssue("H13", FinalCheckLevel.Info,
                Capitalize(string.Join("; ", et)) + ".", Capitalize(string.Join("; ", en)) + ".", Array.Empty<string>()));
        }

        // H14: käsitsi valitud gaas ei sobi materjalile.
        {
            string gas = IsBlank(input.SelectedGas) ? "automaatne" : input.SelectedGas.Trim();
            string gasEn = IsBlank(input.SelectedGas) ? "automatic" : input.SelectedGas.Trim();
            string used = IsBlank(input.UsedGasesText) ? "" : $", kasutati {input.UsedGasesText.Trim()}";
            string usedEn = IsBlank(input.UsedGasesText) ? "" : $", used {input.UsedGasesText.Trim()}";
            AddRows(issues, "H14", FinalCheckLevel.Warning, rows.Where(r => r.GasMismatch).ToList(),
                $"Valitud gaas ({gas}) ei sobi materjalile{used}", $"The selected gas ({gasEn}) does not suit the material{usedEn}");
        }

        // H15: materjali hind puudub.
        AddRows(issues, "H15", FinalCheckLevel.Warning, rows.Where(r => r.PriceMissing).ToList(),
            "Materjali hind puudub (0 €/kg ja 0 €/m²)", "Material price is missing (0 €/kg and 0 €/m²)");

        // H25: vase või messingu real on terase tihedus – kaal ja kilohinnast arvutatud hind tulevad valed (2.7.33).
        AddRows(issues, "H25", FinalCheckLevel.Warning, rows.Where(r => r.DensityDoubt != null).ToList(),
            "Materjali tihedus tabelis ei sobi margiga, kaal ja kilohinnast arvutatud hind tulevad valed (paranda: Seaded → Materjalid)",
            "The density in the material table does not fit the grade, so the weight and the price per kg are wrong (fix it in Settings → Materials)",
            r => ($"tabelis {NumEt(r.DensityDoubt!.Value.Used, "0.00")}, peaks olema {NumEt(r.DensityDoubt.Value.Expected, "0.00")} g/cm³",
                  $"table {Num(r.DensityDoubt.Value.Used, "0.00")}, should be {Num(r.DensityDoubt.Value.Expected, "0.00")} g/cm³"));

        // H16: detail ei mahu lauale ega suurimale teadaolevale lehele (viga) või mahub ainult osale alustest (hoiatus, K13).
        SheetFit(input, rows, issues);

        // H17: rasked detailid (klass ≥ heavy_part_warn_class).
        if (hf.HeavyPartsCount > 0)
        {
            int warnRank = ClassRank(input.HeavyPartWarnClass) ?? 3;
            var heavyRows = rows.Where(r => ClassRank(r.PartClassId) is int k && k >= warnRank).ToList();
            int n = hf.HeavyPartsCount;
            string extra = double.IsFinite(hf.HeavyExtraMin) && hf.HeavyExtraMin > 0 ? $", +{NumEt(hf.HeavyExtraMin, "0.#")} min" : "";
            string extraEn = double.IsFinite(hf.HeavyExtraMin) && hf.HeavyExtraMin > 0 ? $", +{Num(hf.HeavyExtraMin, "0.#")} min" : "";
            issues.Add(new FinalCheckIssue("H17", FinalCheckLevel.Info,
                $"{n} {(n == 1 ? "detail" : "detaili")} vajab 2 inimest või tõstukit (klass ≥ P{warnRank}){extra}"
                + (heavyRows.Count > 0 ? ": " + RowsEt(heavyRows, null) : "."),
                $"{n} {(n == 1 ? "part needs" : "parts need")} 2 people or a lift (class ≥ P{warnRank}){extraEn}"
                + (heavyRows.Count > 0 ? ": " + RowsEn(heavyRows, null) : "."),
                heavyRows.Select(r => r.RowId).ToList()));
        }

        // H18: LTT kontrollimata.
        AddRows(issues, "H18", FinalCheckLevel.Warning, rows.Where(r => r.LttUnverified).ToList(),
            "LTT kontrollimata (TC44 O2/N2 kohatäide või LST-tabel puudub)", "LTT unverified (TC44 O2/N2 placeholder or LST table missing)");

        // H19: madala täpsusega kiht.
        {
            var low = rows.Where(r => r.LowAccuracy).ToList();
            var texts = low.Select(r => (r.LowAccuracyText ?? "").Trim()).Where(t => t.Length > 0).Distinct().Take(3).ToList();
            string suffix = texts.Count > 0 ? " (" + string.Join("; ", texts) + ")" : "";
            AddRows(issues, "H19", FinalCheckLevel.Info, low,
                "Lõikeaeg madala täpsusega kihist" + suffix, "Cut time from a low-accuracy layer" + suffix);
        }

        // H20: detaili allika materjal ≠ valitud (mark ega perekond ei sobi, tõstutundetu).
        MaterialSource(input, rows, issues);

        // H21: aeg tehnoloogiareeglitest (kõigil masinatel).
        AddRows(issues, "H21", FinalCheckLevel.Warning, rows.Where(r => IsKind(r, "rules")).ToList(),
            "Lõikeaeg tehnoloogiareeglitest (LTT, kalibreering ja PAR puuduvad), täpsus on madal",
            "Cut time from technology rules (no LTT, calibration or PAR), low accuracy");

        // H22: paksus väljaspool tabeli vahemikku (lähim kiht/rida, ekstrapoleeritud).
        AddRows(issues, "H22", FinalCheckLevel.Warning, rows.Where(r => r.Extrapolated || IsKind(r, "nearest_layer")).ToList(),
            "Paksus on väljaspool tabeli vahemikku (lähim kiht või rida, ekstrapoleeritud)",
            "Thickness is outside the table range (nearest layer or row, extrapolated)");

        // H23: lehtede arv hinnatud vaikelehega või vaikeleht > masina laud.
        if (hf.SheetsEstimated || hf.DefaultSheetExceedsBed)
        {
            string sheet = IsBlank(hf.DefaultSheetText) ? "" : hf.DefaultSheetText.Trim();
            var et = new List<string>(); var en = new List<string>();
            if (hf.SheetsEstimated)
            {
                et.Add(sheet.Length > 0 ? $"lehtede arv hinnanguline, leht {sheet}" : "lehtede arv hinnanguline (vaikeleht)");
                en.Add(sheet.Length > 0 ? $"sheet count is estimated, sheet {sheet}" : "sheet count is estimated (default sheet)");
            }
            if (hf.DefaultSheetExceedsBed)
            {
                bool bedKnown = Known(input.MachineBedWidthMm) && Known(input.MachineBedHeightMm);
                string bedEt = bedKnown ? " " + DimEt(input.MachineBedWidthMm, input.MachineBedHeightMm) : "";
                string bedEn = bedKnown ? " " + Dim(input.MachineBedWidthMm, input.MachineBedHeightMm) : "";
                et.Add($"vaikeleht{(sheet.Length > 0 ? " " + sheet : "")} on suurem kui masina laud{bedEt}");
                en.Add($"the default sheet{(sheet.Length > 0 ? " " + sheet : "")} is larger than the machine bed{bedEn}");
            }
            issues.Add(new FinalCheckIssue("H23", FinalCheckLevel.Info,
                Capitalize(string.Join("; ", et)) + ".", Capitalize(string.Join("; ", en)) + ".", Array.Empty<string>()));
        }

        // H24: lõikeaeg erineb 2.7.15 ajast üle LegacyDiffInfoPct (üleminek).
        if (input.ShowLegacyTime)
        {
            double pct = double.IsFinite(input.LegacyDiffInfoPct) && input.LegacyDiffInfoPct >= 0 ? input.LegacyDiffInfoPct : 30;
            var hits = rows.Where(r => Positive(r.LegacyCutTimeMin) is double l && double.IsFinite(r.CutTimeMin) && r.CutTimeMin > 0
                                       && Math.Abs(r.CutTimeMin / l - 1) > pct / 100 + Eps).ToList();
            AddRows(issues, "H24", FinalCheckLevel.Info, hits,
                $"Lõikeaeg erineb 2.7.15 ajast üle {NumEt(pct, "0.#")} % (uus mudel)",
                $"Cut time differs from the 2.7.15 time by more than {Num(pct, "0.#")} % (new model)",
                r =>
                {
                    double l = r.LegacyCutTimeMin!.Value, d = (r.CutTimeMin / l - 1) * 100;
                    string sign = d >= 0 ? "+" : "−";
                    return ($"{NumEt(l, "0.00")} → {NumEt(r.CutTimeMin, "0.00")} min, {sign}{NumEt(Math.Abs(d), "0")} %",
                            $"{Num(l, "0.00")} → {Num(r.CutTimeMin, "0.00")} min, {sign}{Num(Math.Abs(d), "0")} %");
                });
        }

        return issues
            .Select((issue, index) => (issue, index))
            .OrderByDescending(x => (int)x.issue.Level)
            .ThenBy(x => CodeRank(x.issue.Code))
            .ThenBy(x => x.index)
            .Select(x => x.issue)
            .ToList();
    }

    /// <summary>
    /// REQ: materjali ja paksust kontrollitakse <b>alati</b> (ptk 0.2 D7 „vähemalt materjal ja paksus”, ptk 4.2
    /// final_check.require „kahte esimest eemaldada ei saa”). <c>Require</c> lisab ainult valikulised "machine", "gas" ja
    /// "quantity": käsitsi muudetud human_factor.json, kus require on tühi või ilma "material"/"thickness"-ita, kohustuslikku
    /// kontrolli välja ei lülita (HumanFactorRepository.Validate require'it ei kontrolli).
    /// </summary>
    private static void Required(FinalCheckInput input, List<FinalCheckRow> rows, List<FinalCheckIssue> issues)
    {
        var require = input.Require ?? DefaultRequire;
        bool Has(string key) => DefaultRequire.Contains(key, StringComparer.OrdinalIgnoreCase)
            || require.Any(r => string.Equals(r?.Trim(), key, StringComparison.OrdinalIgnoreCase));
        var et = new List<string>(); var en = new List<string>();
        var rowIds = new List<string>();

        if (Has("material"))
        {
            if (IsBlank(input.SelectedMaterialKey)) { et.Add("materjal"); en.Add("material"); }
            else if (!input.SelectedMaterialFound)
            {
                et.Add($"materjal (kirjet „{input.SelectedMaterialKey.Trim()}” materials.json-is ei leitud)");
                en.Add($"material (entry \"{input.SelectedMaterialKey.Trim()}\" not found in materials.json)");
            }
        }
        if (Has("thickness"))
        {
            // 2.7.28: programm ei vali paksust; paksuseta rida (≤ 0 või lõpmatu) on viga ka siis, kui valik on olemas (nt rida lisati
            // enne valikut ja valik tehti hiljem teisel teel), ja rida märgitakse RowIds-iga.
            var noThickness = rows.Where(r => !(r.ThicknessMm > 0) || !double.IsFinite(r.ThicknessMm)).ToList();
            bool selectionMissing = Positive(input.SelectedThicknessMm) == null;
            if (selectionMissing) { et.Add("paksus"); en.Add("thickness"); }
            else if (noThickness.Count > 0)
            {
                et.Add("paksus (" + RowsEt(noThickness, null) + ")");
                en.Add("thickness (" + RowsEn(noThickness, null) + ")");
            }
            rowIds.AddRange(noThickness.Select(r => r.RowId));
        }
        if (Has("machine") && IsBlank(input.MachineId)) { et.Add("masin"); en.Add("machine"); }
        if (Has("gas") && IsBlank(input.SelectedGas)) { et.Add("gaas (automaatne valik ei ole lubatud)"); en.Add("gas (automatic selection is not allowed)"); }
        if (Has("quantity"))
        {
            var zero = rows.Where(r => r.Quantity <= 0).ToList();
            if (zero.Count > 0)
            {
                et.Add("kogus (" + RowsEt(zero, null) + ")");
                en.Add("quantity (" + RowsEn(zero, null) + ")");
                rowIds.AddRange(zero.Select(r => r.RowId));
            }
        }

        if (et.Count > 0)
            issues.Add(new FinalCheckIssue(RequiredCode, FinalCheckLevel.Error,
                "Kohustuslik valik puudub: " + string.Join(", ", et) + ". Vali need enne jätkamist.",
                "Required selection missing: " + string.Join(", ", en) + ". Select them before continuing.",
                rowIds));
    }

    /// <summary>
    /// H16. Alused: masina laud (MachineBed*) ja suurim teadaolev leht (MaxSheet*; 0 = teadmata). Detail võib olla pööratud.
    /// Viga: vähemalt üks alus on teada ja detail ei mahu ühelegi. Hoiatus: mahub mõnele alusele, aga mitte kõigile teadaolevatele
    /// või ei mahu hinnangulisele vaikelehele (DoesNotFitSheet) – laud machines.json-is või vaikeleht võib olla vale (K13).
    /// </summary>
    private static void SheetFit(FinalCheckInput input, List<FinalCheckRow> rows, List<FinalCheckIssue> issues)
    {
        double bw = input.MachineBedWidthMm, bh = input.MachineBedHeightMm, sw = input.MaxSheetWidthMm, sh = input.MaxSheetHeightMm;
        bool bedKnown = Known(bw) && Known(bh), sheetKnown = Known(sw) && Known(sh);
        var errors = new List<FinalCheckRow>();
        var warnings = new List<FinalCheckRow>();
        foreach (var r in rows)
        {
            bool sized = Known(r.WidthMm) && Known(r.HeightMm);
            bool fitsBed = sized && bedKnown && Fits(r.WidthMm, r.HeightMm, bw, bh);
            bool fitsSheet = sized && sheetKnown && (input.SelectedSheetFitCalculated
                ? !r.DoesNotFitSheet : Fits(r.WidthMm, r.HeightMm, sw, sh));
            if (sized && (bedKnown || sheetKnown) && !fitsBed && !fitsSheet)
                errors.Add(r);
            else if ((sized && ((bedKnown && !fitsBed) || (sheetKnown && !fitsSheet))) || r.DoesNotFitSheet)
                warnings.Add(r);
        }

        string bedEt = bedKnown ? "masina lauale " + DimEt(bw, bh) : "masina lauale (laud teadmata)";
        string bedEn = bedKnown ? "the machine bed " + Dim(bw, bh) : "the machine bed (unknown)";
        string sheetEt = sheetKnown ? "valitud lehele " + (!string.IsNullOrWhiteSpace(input.SelectedSheetFormats) ? input.SelectedSheetFormats : DimEt(sw, sh)) : "ühelegi teadaolevale lehele (suurim leht teadmata)";
        string sheetEn = sheetKnown ? "the largest known sheet " + Dim(sw, sh) : "any known sheet (largest sheet unknown)";
        (string, string) Size(FinalCheckRow r) => (DimEt(r.WidthMm, r.HeightMm), Dim(r.WidthMm, r.HeightMm));

        AddRows(issues, "H16", FinalCheckLevel.Error, errors,
            $"Detail ei mahu {bedEt} ega {sheetEt}", $"Part does not fit {bedEn} nor {sheetEn}", Size);
        AddRows(issues, "H16", FinalCheckLevel.Warning, warnings,
            "Detail ei mahu masina lauale või valitud lehele, aga mahub mõnele kontrollitud alusele"
            + $" (laud {(bedKnown ? DimEt(bw, bh) : "teadmata")}, valitud leht {(sheetKnown ? DimEt(sw, sh) : "teadmata")})"
            + " – kontrolli valitud lehemõõtu ja masina tööala",
            "Part does not fit the machine bed or the estimated default sheet, but fits a known basis"
            + $" (bed {(bedKnown ? Dim(bw, bh) : "unknown")}, largest sheet {(sheetKnown ? Dim(sw, sh) : "unknown")})"
            + " – the machine bed in machines.json or the default sheet may be wrong (K13)",
            Size);
    }

    /// <summary>
    /// H20: rea allika materjal (SourceMaterialText) ei sisalda valitud materjali marki ega perekonda (tõstutundetu, võrdlus ainult
    /// tähtede ja numbritega, nt „S355 J2+N” = „S355J2N”) või rida ütleb ise, et materjal ei vasta valitule
    /// (MaterialMatchesSelected = false, nt BOX rea oma materjal).
    /// <para>Kõik võrdlused käivad <b>tervete sõnadega</b> (<see cref="Words"/>; sõna = tähed ja numbrid, punkt ja koma jäävad
    /// sõna sisse, kõik muu – tühik, +, -, /, sulud – eraldab). Allikas sobib, kui:</para>
    /// <list type="number">
    /// <item>see sisaldab kogu marki (või EN-ita kuju „1.4301 2B”) või perekonda tervete sõnade jadana: „BOX: S355J2+N 5mm” ↔
    /// „S355 J2+N”, „Must teras” ↔ must_teras; aga „S460 ML” ei sisalda marki „S460 M” ja „S355 eritellimus” ei sisalda perekonda „eri”;</item>
    /// <item>kogu allikas (muud teksti pole) on margi lühem kuju <see cref="MarkKeys"/>: põhitähis („S355” ↔ „S355 J2+N”,
    /// „EN 1.4301” ↔ „EN1.4301 2B”), EN-number („1.4301”) või margi algusosa tervetest sõnadest, milles on number
    /// („S355J2” ↔ „S355J2+N”, „1.4301 2B” ↔ „EN1.4301 2B”, „CW508L” ↔ „CW508L (messing)”).</item>
    /// </list>
    /// <para>Seega annab hoiatuse iga lisatäpsustus, mida valitud margis pole: sama eesliitega naabermargid („S355MC”, „S355N”,
    /// „S355 MC” ↔ „S355J2+N”; „S420 ML” ↔ „S420 MC”; „Domex 355MC” ↔ „Domex 500MC”; „1,4301 4N” ↔ „EN1.4301 2B”), osaline
    /// tähis („S35”, „430”, „4301”) ja ainult tähtedega bränd või üldsõna („Messing”, „Corten”, „kliendi”). Aliaseid
    /// (AISI 304 = EN1.4301) ei tunta – need annavad hoiatuse.</para>
    /// </summary>
    private static void MaterialSource(FinalCheckInput input, List<FinalCheckRow> rows, List<FinalCheckIssue> issues)
    {
        string markRaw = !IsBlank(input.SelectedMaterialMark) ? input.SelectedMaterialMark : MarkFromName(input.SelectedMaterialName);
        string mark = Norm(markRaw), family = Norm(input.SelectedMaterialFamily);
        string? markNoEn = MarkWithoutEn(markRaw);
        var markKeys = MarkKeys(markRaw);
        bool Matches(string text)
        {
            string t = Norm(text);
            if (t.Length == 0) return true;
            if (mark.Length == 0 && family.Length == 0) return true; // valitud materjal teadmata – REQ katab
            if (markKeys.Contains(t)) return true;
            var words = Words(text);
            return ContainsWholeWords(words, mark) || (markNoEn != null && ContainsWholeWords(words, Norm(markNoEn)))
                   || ContainsWholeWords(words, family);
        }

        var hits = rows.Where(r => !r.MaterialMatchesSelected || (!IsBlank(r.SourceMaterialText) && !Matches(r.SourceMaterialText!))).ToList();
        string selEt = !IsBlank(markRaw) ? markRaw.Trim() : !IsBlank(input.SelectedMaterialName) ? input.SelectedMaterialName.Trim() : input.SelectedMaterialKey;
        AddRows(issues, "H20", FinalCheckLevel.Warning, hits,
            $"Detaili allika materjal erineb valitud materjalist ({selEt})", $"The part's source material differs from the selected material ({selEt})",
            r => IsBlank(r.SourceMaterialText) ? ("rea materjal erineb", "row material differs")
                                               : ($"„{r.SourceMaterialText!.Trim()}”", $"\"{r.SourceMaterialText!.Trim()}\""));
    }

    private static (string, string) H5Reason(FinalCheckRow r)
    {
        var et = new List<string>(); var en = new List<string>();
        if (r.LttRowMissing) { et.Add("LTT rida puudub"); en.Add("no LTT row"); }
        if (r.PierceMissing) { et.Add("torkeaeg puudub"); en.Add("no pierce time"); }
        if (IsKind(r, "nearest_layer")) { et.Add("lähim kiht"); en.Add("nearest layer"); }
        if (IsKind(r, "rules")) { et.Add("reeglid"); en.Add("rules"); }
        return (string.Join(", ", et), string.Join(", ", en));
    }

    // ── Sõrmejälg ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Sisendi sõrmejälg (ptk 5.4): SHA-256 (UTF-8) invariantse tekstivormi üle, esimesed 16 heksamärki suurtähtedega.
    /// Sisse lähevad MachineId, SelectedGas, SelectedMaterialKey, SelectedThicknessMm (0.###), CutTimeSourceMode, SourceOrder
    /// (komaga), CutTimeProfile, MachineTimeFieldsHash, HumanFactorFileHash, Nest?.PhysicalSheets ?? -1 ja iga rida
    /// RowId|ThicknessMm 0.###|Quantity|MaterialKey|CutTimeMin 0.#### (read RowId järgi). Language, ClientName, Trigger ja
    /// reeglite lipud ei lähe sisse.
    /// </summary>
    public static string Fingerprint(FinalCheckInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var sb = new StringBuilder("finalcheck.v1\n");
        void Line(string key, string value) => sb.Append(key).Append('=').Append(Esc(value)).Append('\n');

        Line("machine", input.MachineId ?? "");
        Line("gas", input.SelectedGas ?? "");
        Line("selected_sheets", input.SelectedSheetFormats ?? "");
        Line("material", input.SelectedMaterialKey ?? "");
        Line("thickness", input.SelectedThicknessMm is double t && double.IsFinite(t) ? Num(t, "0.###") : "null");
        Line("source_mode", input.CutTimeSourceMode ?? "");
        Line("source_order", string.Join(",", (input.SourceOrder ?? Array.Empty<string>()).Select(s => s ?? "")));
        Line("profile", input.CutTimeProfile ?? "");
        Line("machine_time_hash", input.MachineTimeFieldsHash ?? "");
        Line("human_factor_hash", input.HumanFactorFileHash ?? "");
        Line("nest_sheets", (input.Nest?.PhysicalSheets ?? -1).ToString(Inv));

        var rowLines = (input.Rows ?? Array.Empty<FinalCheckRow>())
            .Where(r => r != null)
            .Select(r => (Id: r.RowId ?? "", Text: string.Join("|",
                Esc(r.RowId ?? ""), Num(r.ThicknessMm, "0.###"), r.Quantity.ToString(Inv), Esc(r.MaterialKey ?? ""), Num(r.CutTimeMin, "0.####"))))
            .OrderBy(x => x.Id, StringComparer.Ordinal)
            .ThenBy(x => x.Text, StringComparer.Ordinal);
        foreach (var row in rowLines)
            sb.Append("row=").Append(row.Text).Append('\n');

        // Add role data only for annotated rows so old cut-only confirmations keep their byte contract.
        foreach(var row in (input.Rows??Array.Empty<FinalCheckRow>())
            .Where(r=>r!=null&&!string.IsNullOrEmpty(r.MachiningPathsHash))
            .OrderBy(r=>r.RowId,StringComparer.Ordinal).ThenBy(r=>r.MachiningPathsHash,StringComparer.Ordinal))
            sb.Append("paths=").Append(Esc(row.RowId??"")).Append('|').Append(Esc(row.MachiningPathsHash)).Append('\n');
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash)[..16];
    }

    /// <summary>Vaigistuse võti: MachineId|SelectedMaterialKey|paksus 0.### (invariantne; paksus valimata → tühi).</summary>
    public static string SuppressKey(FinalCheckInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        string thickness = input.SelectedThicknessMm is double t && double.IsFinite(t) ? Num(t, "0.###") : "";
        return $"{input.MachineId ?? ""}|{input.SelectedMaterialKey ?? ""}|{thickness}";
    }

    // ── Abimeetodid ───────────────────────────────────────────────────────────

    /// <summary>Koodi järjekord sama taseme sees: REQ, H1, H2 … H24 (numbri, mitte teksti järgi).</summary>
    public static int CodeRank(string? code)
    {
        if (string.Equals(code, RequiredCode, StringComparison.OrdinalIgnoreCase)) return 0;
        if (code is { Length: > 1 } && (code[0] == 'H' || code[0] == 'h')
            && int.TryParse(code.AsSpan(1), NumberStyles.None, Inv, out int n))
            return n;
        return 1000;
    }

    /// <summary>Detaili klassi number ("P3" → 3); tundmatu → null.</summary>
    public static int? ClassRank(string? classId)
    {
        string s = (classId ?? "").Trim();
        if (s.StartsWith('P') || s.StartsWith('p')) s = s[1..];
        return int.TryParse(s, NumberStyles.None, Inv, out int n) ? n : null;
    }

    private static void AddRows(List<FinalCheckIssue> issues, string code, FinalCheckLevel level, List<FinalCheckRow> hits,
        string et, string en, Func<FinalCheckRow, (string Et, string En)>? detail = null)
    {
        if (hits.Count == 0) return;
        issues.Add(new FinalCheckIssue(code, level, et + ": " + RowsEt(hits, detail), en + ": " + RowsEn(hits, detail),
            hits.Select(r => r.RowId ?? "").ToList()));
    }

    /// <summary>„N rida – A (…), B, C ja veel K”.</summary>
    private static string RowsEt(List<FinalCheckRow> rows, Func<FinalCheckRow, (string Et, string En)>? detail)
        => $"{rows.Count} rida – " + string.Join(", ", rows.Take(3).Select(r => RowName(r) + Detail(detail?.Invoke(r).Et)))
           + (rows.Count > 3 ? $" ja veel {rows.Count - 3}" : "");

    /// <summary>„N rows – A (…), B, C and K more”.</summary>
    private static string RowsEn(List<FinalCheckRow> rows, Func<FinalCheckRow, (string Et, string En)>? detail)
        => $"{rows.Count} {(rows.Count == 1 ? "row" : "rows")} – " + string.Join(", ", rows.Take(3).Select(r => RowName(r) + Detail(detail?.Invoke(r).En)))
           + (rows.Count > 3 ? $" and {rows.Count - 3} more" : "");

    private static string RowName(FinalCheckRow r) => !IsBlank(r.Name) ? r.Name.Trim() : !IsBlank(r.RowId) ? r.RowId.Trim() : "?";
    private static string Detail(string? text) => string.IsNullOrWhiteSpace(text) ? "" : $" ({text})";

    private static bool Fits(double w, double h, double bedW, double bedH)
        => (w <= bedW + ThicknessToleranceMm && h <= bedH + ThicknessToleranceMm)
           || (w <= bedH + ThicknessToleranceMm && h <= bedW + ThicknessToleranceMm);

    private static bool IsKind(FinalCheckRow r, string kind) => string.Equals(r.SourceKind?.Trim(), kind, StringComparison.OrdinalIgnoreCase);
    private static bool IsBlank(string? s) => string.IsNullOrWhiteSpace(s);
    private static bool Known(double v) => double.IsFinite(v) && v > 0;
    private static double? Positive(double? v) => v is double x && double.IsFinite(x) && x > 0 ? x : null;
    private static string Show(string? s) => IsBlank(s) ? "?" : s!.Trim();
    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Materjali tekst võrdluseks: ainult tähed ja numbrid, suurtähtedega (invariantne).</summary>
    private static string Norm(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>materials.json nimi „5,0 S355J2+N” → mark „S355J2+N” (esimene arvuline sõna = paksus jäetakse ära).</summary>
    private static string MarkFromName(string? name)
    {
        var parts = (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && double.TryParse(parts[0].Replace(',', '.'), NumberStyles.Float, Inv, out _))
            return string.Join(" ", parts.Skip(1));
        return string.Join(" ", parts);
    }

    /// <summary>
    /// Margi põhitähis „tähed + number” (suurtähtedega margis; ainult margi poolel): „S355” (S355J2+N-ist), „EN 1.4301”,
    /// „AW5754” („(9,5) AW5754 rihvel”-ist), „DOMEX 500” („Domex 500MC”-ist). Grupid: 1 tähed, 2 tühik (bränd + number),
    /// 3 number, 4 tähtlõpp, mis ulatub <b>sõna lõpuni</b> („CW508L”, „HC420LA”, „CuZn39Sn”); „S355J2” tähtlõppu ei anna, sest
    /// tähele järgneb number (täpsustus J2).
    /// </summary>
    private static readonly Regex GradeWithLetters = new(@"(?<![A-Z0-9])([A-Z]+)( ?)(\d+(?:[.,]\d+)?)(?:([A-Z]+)(?![A-Z0-9]))?", RegexOptions.CultureInvariant);
    /// <summary>Margi algus „EN” + number („EN1.4301 2B”, „EN 1.4162 1D”) → EN-ita kuju „1.4301 2B”.</summary>
    private static readonly Regex EnPrefix = new(@"^\s*EN\s?(?=\d)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// H20 sõnad (normaliseeritud, <see cref="Norm"/>): tähtede ja numbrite jadad; punkt ja koma jäävad sõna sisse („EN1.4301”,
    /// „9,5”), iga muu märk (tühik, +, -, –, /, sulud, koolon …) on eraldaja: „S355 J2+N” → S355, J2, N.
    /// </summary>
    private static List<string> Words(string? s)
    {
        var words = new List<string>();
        var sb = new StringBuilder();
        foreach (char c in s ?? "")
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (c != '.' && c != ',' && sb.Length > 0) { words.Add(sb.ToString().ToUpperInvariant()); sb.Clear(); }
        }
        if (sb.Length > 0) words.Add(sb.ToString().ToUpperInvariant());
        return words;
    }

    /// <summary>
    /// Kas normaliseeritud <paramref name="needle"/> esineb sõnade liidetud tekstis nii, et algab ja lõpeb sõnapiiril (tervete
    /// sõnade jada): „S355J2N” on [BOX, S355J2, N, 5MM] sees, „S460M” ei ole [S460, ML] sees, „ERI” ei ole [S355, ERITELLIMUS] sees.
    /// </summary>
    private static bool ContainsWholeWords(List<string> words, string needle)
    {
        if (needle.Length == 0 || words.Count == 0) return false;
        string joined = string.Concat(words);
        var bounds = new HashSet<int> { 0 };
        int pos = 0;
        foreach (var w in words) bounds.Add(pos += w.Length);
        for (int i = joined.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = joined.IndexOf(needle, i + 1, StringComparison.Ordinal))
            if (bounds.Contains(i) && bounds.Contains(i + needle.Length)) return true;
        return false;
    }

    /// <summary>EN-margi kuju ilma „EN”-ita („EN1.4301 2B” → „1.4301 2B”), kui number on ≥ 4 numbrit; muidu null.</summary>
    private static string? MarkWithoutEn(string? markRaw)
    {
        var m = EnPrefix.Match(markRaw ?? "");
        if (!m.Success) return null;
        string rest = markRaw![m.Length..];
        var words = Words(rest);
        return words.Count > 0 && words[0].Length >= 4 && words[0].All(char.IsDigit) ? rest : null;
    }

    /// <summary>
    /// H20 margi lühemad kujud (normaliseeritud), millega <b>kogu</b> allikatekst võib võrduda:
    /// <list type="bullet">
    /// <item>põhitähis = esimene „tähed + number” („S355 J2+N” → S355, „EN1.4301 2B” → EN14301, „(9,5) AW5754” → AW5754);
    /// laine 2 (lisamärkus p 5): kokku kirjutatud kood on <b>terve kood sõna lõpuni</b>, kui numbrile järgnevad ainult tähed
    /// („Messing CW508L” → CW508L, „HC420LA kliendi mat” → HC420LA, „Messing CuZn39Sn” → CUZN39SN; varem lõigati CW508, HC420,
    /// CUZN39); põhitähis jääb, kui numbrile järgneb täpsustus tähe ja numbriga („S355J2+N” → S355) või tähed ja number on tühikuga
    /// lahus (bränd + number: „Domex 500MC” → DOMEX500, „S420 MC” → S420);</item>
    /// <item>EN-tähise number, kui selles on ≥ 4 numbrit (EN14301 → 14301);</item>
    /// <item>margi algusosad tervetest sõnadest, kui neis on täht <b>ja</b> number („S355J2+N” → S355J2, S355J2N;
    /// „CW508L (messing)” → CW508L); ainult tähtedega algus („Messing”, „Domex”, „Corten”, „kliendi”) ei ole võti; sama ka
    /// põhitähise sõnast alates, kui see pole margi esimene sõna („SSAB Laser 355MC Plus” → LASER355MC);</item>
    /// <item>EN-margi EN-ita algusosad („EN1.4301 2B” → 14301, 143012B).</item>
    /// </list>
    /// </summary>
    private static HashSet<string> MarkKeys(string? markRaw)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        string upper = (markRaw ?? "").ToUpperInvariant();
        var grade = GradeWithLetters.Match(upper);
        if (grade.Success)
        {
            string letters = grade.Groups[1].Value, digits = Norm(grade.Groups[3].Value);
            bool spaced = grade.Groups[2].Length > 0;
            string code = letters + digits + (spaced ? "" : grade.Groups[4].Value);
            if (code.Length >= 3) keys.Add(code);
            if (letters == "EN" && digits.Length >= 4) keys.Add(digits);
            if (grade.Index > 0 && grade.Index < upper.Length)
                AddPrefixes(Words(upper[grade.Index..]), requireLetter: true);
        }
        AddPrefixes(Words(markRaw), requireLetter: true);
        if (MarkWithoutEn(markRaw) is string noEn) AddPrefixes(Words(noEn), requireLetter: false);
        return keys;

        void AddPrefixes(List<string> words, bool requireLetter)
        {
            string prefix = "";
            foreach (var w in words)
            {
                prefix += w;
                if (prefix.Length >= 3 && prefix.Any(char.IsDigit) && (!requireLetter || prefix.Any(char.IsLetter))) keys.Add(prefix);
            }
        }
    }

    /// <summary>Invariantne arv (−0 → 0).</summary>
    private static string Num(double v, string format) => (v == 0 ? 0.0 : v).ToString(format, Inv);
    /// <summary>Eesti arv: invariantne vorm, koma kümnenderaldajana.</summary>
    private static string NumEt(double v, string format) => Num(v, format).Replace('.', ',');
    private static string Mm(double v) => Num(v, "0.###") + " mm";
    private static string MmEt(double v) => NumEt(v, "0.###") + " mm";
    private static string Dim(double w, double h) => $"{Num(w, "0.#")}×{Num(h, "0.#")} mm";
    private static string DimEt(double w, double h) => $"{NumEt(w, "0.#")}×{NumEt(h, "0.#")} mm";

    /// <summary>Sõrmejälje välja varjestus: \ | ja reavahetus ei tee kahte eri sisendit samaks.</summary>
    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("|", "\\|").Replace("\n", "\\n").Replace("\r", "\\r");
}
