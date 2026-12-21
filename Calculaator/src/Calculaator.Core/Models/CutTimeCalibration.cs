namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// Lõikeaja kalibreerimistabel (ConfigData/cut_time_calibration.json).
/// Koefitsiendid on sobitatud BySofti arvutatud lõikeaja järgi (tools/cut_time_calibration).
/// </summary>
public class CutTimeCalibration
{
    public string Source { get; set; } = string.Empty;
    public string DateFrom { get; set; } = string.Empty;
    public string DateTo { get; set; } = string.Empty;
    public string Generated { get; set; } = string.Empty;
    public string RecentFrom { get; set; } = string.Empty;
    public int ProgramsUsed { get; set; }
    /// <summary>Tabeli sisu räsi: muutub iga ümberkalibreerimisega (auditi räsi osa).</summary>
    public string Fingerprint { get; set; } = string.Empty;

    /// <summary>Kalkulaatori materjal (grupp + mark) → kalibreerimisperekond; esimene sobiv reegel võidab.</summary>
    public List<CutTimeMaterialRule> MaterialRules { get; set; } = new();
    public List<CutTimeCalibrationEntry> Entries { get; set; } = new();

    // ── 2.7.16: BySofti PAR-mudel ja masinapõhine päritolu ───────────────────────
    /// <summary>BySofti PAR-mudeli parameetrid masina kaupa (JSON "par_model": { "star12": { k_v, a_corner, … } }).</summary>
    public Dictionary<string, BySoftParParams> ParModel { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Lehe konstant s, mis sobitusel lahutati igast BySofti Cuttingtime-ist (JSON "sheet_time_s": { "fiiber": 52 });
    /// ainult teabeks (masinaaja lehe tsükkel on human_factor.json-is).</summary>
    public Dictionary<string, double> SheetTimeS { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>PAR-mudeli kontrollvalimi täpsus kihi kaupa (JSON "par_accuracy"): madala täpsuse märge PAR-ajale.</summary>
    public List<BySoftParAccuracy> ParAccuracy { get; set; } = new();
    /// <summary>Masina kaupa päritolu (JSON "provenance_by_machine"); ülemine "provenance" jääb esimese masina (STAR12) omaks.</summary>
    public Dictionary<string, CutTimeMachineProvenance> ProvenanceByMachine { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Kohalik BySofti PAR-vahemälu (ConfigData\bysoft_par.json või bysoft_par_cache_path), mille
    /// SettingsRepository.LoadCutTimeCalibrationAsync paneb külge; null = vahemälu puudub või on vigane (PAR-allikas ei kehti).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public BySoftParTable? Par { get; set; }
}

/// <summary>Ühe masina kalibreeringu päritolu (cut_time_calibration.json "provenance_by_machine.&lt;id&gt;").</summary>
public class CutTimeMachineProvenance
{
    public string Source { get; set; } = string.Empty;
    public string DateFrom { get; set; } = string.Empty;
    public string DateTo { get; set; } = string.Empty;
    public int ProgramsUsed { get; set; }
    public string Generated { get; set; } = string.Empty;
    /// <summary>Kontrollvalimi koondnäitajad (n, after_mdape, after_within15, …).</summary>
    public Dictionary<string, double> HoldoutPooled { get; set; } = new();
}

public class CutTimeMaterialRule
{
    /// <summary>Perekond; tühi = teadlikult kalibreerimata (nt mitte-metall).</summary>
    public string Family { get; set; } = string.Empty;
    public string MarkRegex { get; set; } = string.Empty;
    public List<string> Groups { get; set; } = new();
    public string Note { get; set; } = string.Empty;
}

/// <summary>Üks kiht: masin × perekond × gaas × paksus.</summary>
public class CutTimeCalibrationEntry
{
    public string MachineId { get; set; } = string.Empty;
    public string Family { get; set; } = string.Empty;
    public string Gas { get; set; } = string.Empty;
    public double ThicknessMm { get; set; }

    public double CutSpeedMmMin { get; set; }
    public double PierceTimeSec { get; set; }
    /// <summary>Lisaaeg detaili kohta: kiirkäik detailide vahel, sisenemised, jäägi tükeldamise osa.</summary>
    public double PartTimeSec { get; set; }

    public int N { get; set; }
    /// <summary>Programme viimase 12 kuu jooksul (automaatse gaasi valik järgib praegust praktikat).</summary>
    public int NRecent { get; set; }
    public string DateFrom { get; set; } = string.Empty;
    public string DateTo { get; set; } = string.Empty;
    public double? HoldoutMdapePct { get; set; }
    public double? HoldoutWithin15Pct { get; set; }
    /// <summary>Kiht on välja lülitatud (JSON "disabled", vaikimisi false): kalibreering seda kihti ei kasuta ja lõikeaja
    /// allikate järjekord läheb järgmise allika juurde (nt BySofti PAR). Muudetav Seadetes.</summary>
    public bool Disabled { get; set; }
}
