namespace FinestSteelCalculator.Core.Models;

// Lõppkontroll (2.7.16, otsus D7, spetsifikatsiooni ptk 5): Jüri „Calculate” = nupp „✔ Arvuta” avab enne lõpptulemust akna,
// mis kontrollib vähemalt materjali ja paksust. Siin on ainult andmed (DTO): reeglid on FinalCheck.Evaluate, avamise poliitika
// FinalCheckPolicy ja värav FinalCheckHooks (Core\Services). Sisendi täidab rakendus (w2-check-ui, FinalCheckInputBuilder)
// kalkulatsiooni ridadest, CalcResult-ist, nestist ja JobTime-ist. Kõik väljad on lihtsad tüübid, WPF-i ega failisüsteemi pole.
// Väljad on omadused { get; set; }, et FinalCheckState salvestuks System.Text.Json-iga projektifaili (ProjectFile.FinalCheck).

/// <summary>Koht, kust lõppkontroll käivitati (ptk 5.1). Väljundpäästikud vt <c>FinalCheckPolicy.IsOutputTrigger</c>.</summary>
public enum FinalCheckTrigger
{
    /// <summary>Nupp „✔ Arvuta” (Kalkulatsioon, BtnCalculate_Click).</summary>
    Calculate,
    /// <summary>„→ Nesting” (BtnSendToNesting_Click).</summary>
    SendToNesting,
    /// <summary>„Arvuta nesting” (NestPage.BtnBuildNest_Click).</summary>
    BuildNest,
    /// <summary>Nestingu XLSX (Monitor).</summary>
    ExportXlsx,
    /// <summary>Nestingu PDF.</summary>
    ExportPdf,
    /// <summary>Nestingu DXF.</summary>
    ExportDxf,
    /// <summary>Nestingu XML.</summary>
    ExportXml,
    /// <summary>Kalkulatsiooni Excel (CalcPage.BtnExportExcel_Click; sisaldab Monitori lehte „Table p. 1”).</summary>
    ExportExcel,
    /// <summary>Pakkumise salvestus (pakkumiste ajalugu).</summary>
    QuoteSave,
    /// <summary>Menüü „Töö → Lõppkontroll…” või kaardi „KOGUAEG” klõps: aken avaneb alati.</summary>
    Manual,
}

/// <summary>Kontrolli tase: Error blokeerib kinnituse, Warning nõuab linnukest „Olen kontrollinud”, Info on teadmiseks.</summary>
public enum FinalCheckLevel { Info, Warning, Error }

/// <summary>Lõppkontrolli režiim (<c>human_factor.json</c> → <c>final_check.mode</c>): on_change / always / warnings_only.</summary>
public enum FinalCheckMode
{
    /// <summary><c>on_change</c> (vaikimisi): aken avaneb, kui sõrmejälg pole kinnitatud või on vigu.</summary>
    OnChange,
    /// <summary><c>always</c>: aken avaneb alati (väljundpäästikutel kehtib siiski väljundi reegel).</summary>
    Always,
    /// <summary><c>warnings_only</c>: aken avaneb ainult vigade või kinnitamata hoiatuste korral.</summary>
    WarningsOnly,
}

/// <summary><see cref="FinalCheckMode"/> ja JSON-võtme (<c>final_check.mode</c>) teisendus.</summary>
public static class FinalCheckModes
{
    public const string OnChangeKey = "on_change";
    public const string AlwaysKey = "always";
    public const string WarningsOnlyKey = "warnings_only";

    /// <summary>JSON-väärtus → režiim. Tõstutundetu, tühikud ja „-”/„_” ei loe; tundmatu, tühi või null → <see cref="FinalCheckMode.OnChange"/>.</summary>
    public static FinalCheckMode Parse(string? s)
    {
        string key = new string((s ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return key switch
        {
            "always" => FinalCheckMode.Always,
            "warningsonly" => FinalCheckMode.WarningsOnly,
            _ => FinalCheckMode.OnChange,
        };
    }

    /// <summary>Režiim → JSON-väärtus (on_change / always / warnings_only).</summary>
    public static string ToKey(FinalCheckMode mode) => mode switch
    {
        FinalCheckMode.Always => AlwaysKey,
        FinalCheckMode.WarningsOnly => WarningsOnlyKey,
        _ => OnChangeKey,
    };
}

/// <summary>
/// Lõppkontrolli sisend: päis (klient, masin, allikad, valitud materjal/paksus/gaas), read, nest ja inimfaktor.
/// Sõrmejälge (<c>FinalCheck.Fingerprint</c>) mõjutavad ainult masin, gaas, materjali võti, valitud paksus, allika režiim,
/// allikate järjekord, profiil, kaks räsi, nesti lehtede arv, ridade id/paksus/kogus/materjal/lõikeaeg ning kinnitatud lisarajad.
/// </summary>
public sealed class FinalCheckInput
{
    /// <summary>Kust kontroll käivitati; mõjutab H2 ja H7 taset ning avamise poliitikat, mitte sõrmejälge.</summary>
    public FinalCheckTrigger Trigger { get; set; }
    /// <summary>Kasutajaliidese keel ("et"/"en"); reeglid annavad alati mõlemad tekstid, sõrmejälge ei mõjuta.</summary>
    public string Language { get; set; } = "et";

    /// <summary>Valitud klient (päis); sõrmejälge ei mõjuta.</summary>
    public string ClientName { get; set; } = "";
    /// <summary>Masina id (machines.json "id", nt "disc").</summary>
    public string MachineId { get; set; } = "";
    /// <summary>Monitori kood (MonitorCodeOrDefault, nt "DISCL1"), päis.</summary>
    public string MachineCode { get; set; } = "";
    /// <summary>Masina tootja (päis).</summary>
    public string MachineVendor { get; set; } = "";
    /// <summary>Masina laud machines.json-ist (bed_width_mm × bed_height_mm); 0 = teadmata (H16).</summary>
    public double MachineBedWidthMm { get; set; }
    public double MachineBedHeightMm { get; set; }
    /// <summary>Suurim teadaolev leht (masina vaikelehed human_factor.json-is ja nesti lehed); 0 = teadmata → H16 kasutab ainult lauda.</summary>
    public double MaxSheetWidthMm { get; set; }
    public double MaxSheetHeightMm { get; set; }

    /// <summary>CutTimeSources.Order tulemus masinale ("ltt", "calibration", "bysoft_par", "rules"); H5 vaatab esimest.</summary>
    public IReadOnlyList<string> SourceOrder { get; set; } = Array.Empty<string>();
    /// <summary>settings.json cut_time_source (auto / ltt / calibration).</summary>
    public string CutTimeSourceMode { get; set; } = "auto";
    /// <summary>Masina lõikeaja profiil: "2.7.16" või "2.7.15".</summary>
    public string CutTimeProfile { get; set; } = "2.7.16";

    /// <summary>Valitud materjalikirje võti (materials.json "key"); tühi = valimata (REQ).</summary>
    public string SelectedMaterialKey { get; set; } = "";
    /// <summary>Valitud materjali nimi (materials.json "name", nt „5,0 S355J2+N”).</summary>
    public string SelectedMaterialName { get; set; } = "";
    /// <summary>Valitud materjali perekond (materials.json "group", nt "must_teras"); H20.</summary>
    public string SelectedMaterialFamily { get; set; } = "";
    /// <summary>Valitud materjali mark (materials.json "mark", nt "S355J2+N"); H20. Lisaväli: tühja korral tuletatakse
    /// <see cref="SelectedMaterialName"/>-ist (esimene arvuline sõna, s.o paksus, jäetakse ära).</summary>
    public string SelectedMaterialMark { get; set; } = "";
    /// <summary>materials.json kirje leiti (GetMaterialForRow ≠ null); false → REQ.</summary>
    public bool SelectedMaterialFound { get; set; }
    /// <summary>Valitud paksus mm; null = valimata (REQ).</summary>
    public double? SelectedThicknessMm { get; set; }
    /// <summary>Kasutatud materjalikirje paksus (lähim, kui täpset polnud); ≠ valitud → H2.</summary>
    public double? SelectedMaterialThicknessMm { get; set; }
    /// <summary>Valitud gaas (SharedState.SelectedCutGas; tühi = automaatne).</summary>
    public string SelectedGas { get; set; } = "";
    /// <summary>Fits were calculated against the actual selected sheet sizes, rather than an estimate default.</summary>
    public bool SelectedSheetFitCalculated { get; set; }
    public string SelectedSheetFormats { get; set; } = "";
    /// <summary>Tegelikult kasutatud gaasid tekstina (CalcResult.CutGas-ide loend, nt "O2, N2"); H14 teates.</summary>
    public string UsedGasesText { get; set; } = "";

    /// <summary>Kalkulatsiooni read.</summary>
    public IReadOnlyList<FinalCheckRow> Rows { get; set; } = Array.Empty<FinalCheckRow>();
    /// <summary>Nest; null = nestimata.</summary>
    public FinalCheckNest? Nest { get; set; }
    /// <summary>Inimfaktori ja lehtede hinnangu olek (JobTime).</summary>
    public FinalCheckHumanFactor HumanFactor { get; set; } = new();

    /// <summary>Masina ltt_time_correction_pct (MachineConfig.LttTimeCorrectionPct); ≠ 100 → H12. ≤ 0 või mittearv = 100 %
    /// (korrektsioonita), nagu MachineConfig.LttTimeCorrectionFactor.</summary>
    public double LttTimeCorrectionPct { get; set; } = 100;
    /// <summary>settings.json activity_factor_scales_time (SharedState.Settings.ActivityFactorScalesTime) → H12, kui masina
    /// aktiivsus <see cref="MachineActivityFactorPct"/> on 0 &lt; x &lt; 100 (nagu PricingService.TimeCorrectionWarning).
    /// Kui <see cref="MachineActivityFactorPct"/> on null, peab see väli olema juba efektiivne väärtus (lüliti JA 0 &lt; aktiivsus &lt; 100).</summary>
    public bool ActivityFactorScalesTime { get; set; }
    /// <summary>Lisaväli (H12): masina activity_factor % (MachineConfig.ActivityFactorPct). null = teadmata →
    /// <see cref="ActivityFactorScalesTime"/> loetakse efektiivseks väärtuseks. Lüliti sees ja aktiivsus 100 (või ≤ 0) → H12 ei käivitu.</summary>
    public double? MachineActivityFactorPct { get; set; }
    /// <summary>human_factor.json final_check.show_legacy_time (H24).</summary>
    public bool ShowLegacyTime { get; set; }
    /// <summary>H24 lävi protsentides (|uus/2.7.15 − 1| &gt; lävi/100 → Info).</summary>
    public double LegacyDiffInfoPct { get; set; } = 30;
    /// <summary>human_factor.json final_check.require: "material", "thickness" (+ valikulised "machine", "gas", "quantity").
    /// Materjali ja paksust kontrollitakse alati (ptk 4.2 „kahte esimest eemaldada ei saa”); see loend lisab ainult valikulised.</summary>
    public IReadOnlyList<string> Require { get; set; } = new[] { "material", "thickness" };
    /// <summary>human_factor.json final_check.heavy_part_warn_class (P0–P4); H17.</summary>
    public string HeavyPartWarnClass { get; set; } = "P3";

    /// <summary>Valitud masina ajaväljade räsi (kutsuja arvutab, nt SerializeMachines kirjest); sõrmejälje jaoks.</summary>
    public string MachineTimeFieldsHash { get; set; } = "";
    /// <summary>human_factor.json sisu räsi (kutsuja arvutab); sõrmejälje jaoks.</summary>
    public string HumanFactorFileHash { get; set; } = "";
}

/// <summary>Üks kalkulatsiooni rida lõppkontrolli jaoks.</summary>
public sealed class FinalCheckRow
{
    /// <summary>Rea id (CalcRowItem.Id); sõrmejälg sorteerib read selle järgi.</summary>
    public string RowId { get; set; } = "";
    /// <summary>Open-cut/engraving roles and geometry hash; empty for legacy cut-only parts.</summary>
    public string MachiningPathsHash { get; set; } = "";
    /// <summary>Detaili nimi teadetes (tühja korral kasutatakse id-d).</summary>
    public string Name { get; set; } = "";
    public int Quantity { get; set; }

    /// <summary>Rea paksus (CalcRowItem.Thickness); ≠ valitud → H1.</summary>
    public double ThicknessMm { get; set; }
    /// <summary>Detaili enda teadaolev paksus (SourceMeta "source_thickness_mm"); null = teadmata; ≠ rea paksus → H4.</summary>
    public double? SourceThicknessMm { get; set; }
    /// <summary>Detaili allika materjal (BOX materjal, failinimi mustri järgi, SourceMeta "source_material"); H20.</summary>
    public string? SourceMaterialText { get; set; }

    /// <summary>Rea materjali võti (CalcRowItem.MaterialKey).</summary>
    public string MaterialKey { get; set; } = "";
    /// <summary>Rea materjal vastab valitud materjalile (nt BOX rea oma materjal ≠ valitud → false → H20).</summary>
    public bool MaterialMatchesSelected { get; set; } = true;
    /// <summary>BOX-materjali vaste puudub (hind 0) → H3.</summary>
    public bool BoxMaterialMissing { get; set; }
    /// <summary>Materjali hind puudub (PricePerKg ja PricePerM2 0) → H15.</summary>
    public bool PriceMissing { get; set; }
    /// <summary>Tihedus, mis materjali margiga ei sobi (nt vasel 7,85): tabeli väärtus ja margi järgi õige (<see cref="Services.MaterialDensity"/>); null = korras → H25.</summary>
    public (double Used, double Expected)? DensityDoubt { get; set; }

    /// <summary>Detaili mõõdud (ümbritsev ristkülik) mm; H16.</summary>
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public double WeightKgPerPiece { get; set; }
    /// <summary>Uus lõikeaeg min/tk (CalcResult.CutTimeMin).</summary>
    public double CutTimeMin { get; set; }
    /// <summary>2.7.15 profiiliga arvutatud aeg min/tk (H24); null = arvutamata.</summary>
    public double? LegacyCutTimeMin { get; set; }

    /// <summary>"ltt", "calibration", "nearest_layer", "bysoft_par", "rules" (CalcResult.CutTimeSourceKind).</summary>
    public string SourceKind { get; set; } = "";
    /// <summary>LTT rida puudub (H5, ainult kui järjekorras on "ltt" esimene).</summary>
    public bool LttRowMissing { get; set; }
    /// <summary>LTT reas torkeaeg puudub (H5).</summary>
    public bool PierceMissing { get; set; }
    /// <summary>„LTT kontrollimata” (CalcResult.LttUnverified) → H18.</summary>
    public bool LttUnverified { get; set; }
    /// <summary>Madala täpsusega kiht (CalcResult.LowAccuracy) → H19.</summary>
    public bool LowAccuracy { get; set; }
    /// <summary>Paksus väljaspool tabelit (CalcResult.Extrapolated) → H22.</summary>
    public bool Extrapolated { get; set; }
    /// <summary>LTT kontuurideta hinnang (CalcResult.LttEstimatedContours) → H8.</summary>
    public bool LttEstimatedContours { get; set; }
    /// <summary>Hinnanguline PDF-mudel (SourceMeta "estimate_only") → H7.</summary>
    public bool EstimateOnly { get; set; }
    /// <summary>Blokeeriv impordiviga (CalcRowItem.ImportBlocked) → H9.</summary>
    public bool ImportBlocked { get; set; }
    /// <summary>H19 teatesse lisatav tekst (nt „MdAPE 31 %”).</summary>
    public string LowAccuracyText { get; set; } = "";

    /// <summary>DXF tollides (dxf_insunits = 1 / unit_scale 25,4) → H6 hoiatus.</summary>
    public bool DxfInches { get; set; }
    /// <summary>DXF ühik kinnitamata (units_confirmed = false) → H6 viga.</summary>
    public bool DxfUnitsUnconfirmed { get; set; }
    /// <summary>Käsitsi gaas ei sobi materjalile (CutTimeModel.ResolveGas märkus) → H14.</summary>
    public bool GasMismatch { get; set; }

    /// <summary>Detaili klass P0..P4 (JobTime); tühi = teadmata. H17 märgib read klassiga ≥ HeavyPartWarnClass.</summary>
    public string PartClassId { get; set; } = "";
    /// <summary>Detail ei mahu hinnangulisele vaikelehele (JobTime k_i = 0) → H16.</summary>
    public bool DoesNotFitSheet { get; set; }
}

/// <summary>Nesti olek: füüsiliste lehtede arv (Σ RepeatCount), osaline, nesti hetke masin ja paksus.</summary>
public sealed class FinalCheckNest
{
    public int PhysicalSheets { get; set; }
    /// <summary>Kõik detailid ei mahtunud (MonitorSheetJob.IsPartial) → H10.</summary>
    public bool Partial { get; set; }
    /// <summary>Masin nestimise hetkel; tühi = teadmata. ≠ MachineId → H11.</summary>
    public string MachineId { get; set; } = "";
    /// <summary>Paksus nestimise hetkel; null = teadmata. ≠ SelectedThicknessMm → H11.</summary>
    public double? ThicknessMm { get; set; }
}

/// <summary>Inimfaktori olek lõppkontrolli jaoks (JobTimeService.Current(), human_factor.json).</summary>
public sealed class FinalCheckHumanFactor
{
    /// <summary>human_factor.json updated_by on tühi (vaikeajad kinnitamata) → H13.</summary>
    public bool Unconfirmed { get; set; }
    /// <summary>Masin on legacy-režiimis → H13.</summary>
    public bool LegacyMachine { get; set; }
    /// <summary>Lehtede arv on hinnatud vaikelehega (nesti pole) → H23.</summary>
    public bool SheetsEstimated { get; set; }
    /// <summary>Vaikeleht on suurem kui masina laud → H23.</summary>
    public bool DefaultSheetExceedsBed { get; set; }
    /// <summary>Hinnangu vaikeleht tekstina (nt "3000x1500").</summary>
    public string DefaultSheetText { get; set; } = "";
    /// <summary>Detaile klassis ≥ HeavyPartWarnClass (tükke) → H17.</summary>
    public int HeavyPartsCount { get; set; }
    /// <summary>Raskete detailide lisaaeg minutites (H17 teates).</summary>
    public double HeavyExtraMin { get; set; }
}

/// <summary>Üks kontrolli leid: kood ("REQ", "H1"…"H24"), tase, teade eesti ja inglise keeles, mõjutatud read.
/// Üks kirje reegli (ja taseme) kohta, mitte rea kohta.</summary>
public sealed record FinalCheckIssue(string Code, FinalCheckLevel Level, string Message, string MessageEn, IReadOnlyList<string> RowIds)
{
    /// <summary>Teade kasutajaliidese keeles: "en…" → inglise, muidu eesti.</summary>
    public string TextFor(string? language)
        => language != null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? MessageEn : Message;
}

/// <summary>
/// Kinnituse olek (SharedState.FinalCheck, ProjectFile.FinalCheck). Loob <c>FinalCheckPolicy.Confirm</c>.
/// </summary>
public sealed class FinalCheckState
{
    /// <summary>Kinnitatud sõrmejälg (FinalCheck.Fingerprint).</summary>
    public string Fingerprint { get; set; } = "";
    public DateTime? ConfirmedAt { get; set; }
    /// <summary>Kinnitatud hoiatuste koodid (linnuke „Olen kontrollinud”).</summary>
    public List<string> AcknowledgedWarnings { get; set; } = new();
    /// <summary>Linnuke „Ära näita selle projekti puhul, kuni materjal, paksus või masin muutub”.</summary>
    public bool SuppressUntilChange { get; set; }
    /// <summary>masin|materjal|paksus (FinalCheck.SuppressKey) kinnitamise hetkel.</summary>
    public string SuppressKey { get; set; } = "";
    /// <summary>Nesti füüsiliste lehtede arv kinnitamise hetkel; -1 = nestimata.</summary>
    public int NestSheetsAtConfirm { get; set; } = -1;
}
