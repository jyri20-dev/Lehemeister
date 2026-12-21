using System.Text;

namespace CuttingParameters;

/// <summary>
/// Sünteetiline LTT fail TruTopsi ekspordi formaadis: päris 86 veeru nimed ja laiused (cols.json), ≤ 30 välja mõeldud
/// rida, lõpurida "(N rows affected)" ja "Completion time". Andmeread on parempoolse polsterduseta nagu originaalis
/// (viimane veerg m_isTubeLtt on 1 märk laiuses 11). Väärtused EI OLE TRUMPFi tabelist – need on valitud testide jaoks.
/// </summary>
public static class Fixtures
{
    public static readonly string[] Names =
    {
        "m_id", "m_bezeichnung", "m_gruppe", "m_laserLeistung", "m_werkstoffName", "m_werkstoff_id", "m_blechdicke", "m_linsenBrennweite",
        "m_duesenDurchmesser", "m_gasspuehlzeit_eins_schn", "m_gasspuehlzeit_schn_eins", "m_schnBeschleuRed", "m_schnBeschleu", "m_schneidgas_id",
        "m_schnittspalt_GK", "m_schnLeistung_GK", "m_schnVorschub_GK", "m_schnDuesenAbstand_GK", "m_schnGasdruck_GK", "m_schnLeistungRed_GK",
        "m_schnVorschubRed_GK", "m_schnDuesenAbstandRed_GK", "m_schnGasdruckRed_GK", "m_schnittspalt_MK", "m_schnLeistung_MK", "m_schnVorschub_MK",
        "m_schnDuesenAbstand_MK", "m_schnGasdruck_MK", "m_schnLeistungRed_MK", "m_schnVorschubRed_MK", "m_schnDuesenAbstandRed_MK", "m_schnGasdruckRed_MK",
        "m_schnittspalt_KK", "m_schnLeistung_KK", "m_schnVorschub_KK", "m_schnDuesenAbstand_KK", "m_schnGasdruck_KK", "m_schnLeistungRed_KK",
        "m_schnVorschubRed_KK", "m_schnDuesenAbstandRed_KK", "m_schnGasdruckRed_KK", "m_einstTNorm", "m_einstDuesenAbstand", "m_einstGasNorm_id",
        "m_einstGasdruckNorm", "m_einstTPCS", "m_einstTRed", "m_einstDuesenAbstandRed", "m_einstGasRed_id", "m_einstGasdruckRed", "m_abdPunktZeit",
        "m_abdDuesenAbstand", "m_abdLeistung", "m_abdVorschub", "m_abdGas_id", "m_abdGasdruck", "m_kennzDuesenAbstand", "m_kennzLeistung",
        "m_kennzVorschub", "m_kennzGas_id", "m_kennzGasdruck", "m_koeDuesenAbstandGeo", "m_koeLeistung", "m_koeVorschubGeo", "m_koeGasGeo_id",
        "m_koeGasdruckGeo", "m_koePunktZeit", "m_koeDuesenAbstandPkt", "m_koeGasPkt_id", "m_koeGasdruckPkt", "m_beschlSonder", "m_einstTSprintLas",
        "m_einstDuesenAbstandPCS", "m_einstGasPCS_id", "m_einstGasdruckPCS", "m_einstTPCSRed", "m_einstDuesenAbstandPCSRed", "m_einstGasPCSRed_id",
        "m_einstGasdruckPCSRed", "m_laserOnly", "m_istInch", "m_ltt_variante", "m_einstTPCS_Tops", "m_einstTPCSRed_Tops", "m_materialStandard", "m_isTubeLtt",
    };

    public static readonly int[] Widths =
    {
        11, 256, 19, 15, 40, 14, 22, 22, 31, 25, 25, 22, 22, 15, 22, 22, 22, 22, 22, 22, 22, 25, 22, 22, 22, 22, 22, 22, 22, 22, 25, 22, 22, 22, 22, 22, 22, 22,
        22, 25, 22, 12, 22, 17, 22, 11, 11, 23, 16, 22, 14, 22, 22, 22, 11, 22, 22, 22, 22, 13, 22, 22, 22, 22, 14, 22, 14, 22, 14, 22, 22, 17, 23, 16, 22, 14,
        26, 19, 22, 11, 9, 14, 16, 19, 18, 11,
    };

    /// <summary>Üks rida veerunimede järgi; määramata parameetrid "-1", ajad "-1000", gaasi id-d "-1", lipud "0".</summary>
    public static Dictionary<string, string> Row(int id, string name, string group, int powerW, string material, int materialId, string thickness,
        string lens, string nozzle, int gasId, string vGK, string vMK, string vKK, string tPcs, string tPcsRed,
        string tNorm = "-1000", string tRed = "-1000", string accel = "6", string accelRed = "4", int variant = 1, int standard = 0,
        int tube = 0, int laserOnly = 1, string tPcsTops = "-1", string tPcsRedTops = "-1", string kerf = "0,4", string vRedGK = "-1", string vRedKK = "-1")
    {
        var r = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var n in Names)
            r[n] = n.Contains("Zeit") || n.StartsWith("m_einstT") ? "-1000" : "-1";
        r["m_id"] = id.ToString(); r["m_bezeichnung"] = name; r["m_gruppe"] = group; r["m_laserLeistung"] = powerW.ToString();
        r["m_werkstoffName"] = material; r["m_werkstoff_id"] = materialId.ToString(); r["m_blechdicke"] = thickness;
        r["m_linsenBrennweite"] = lens; r["m_duesenDurchmesser"] = nozzle;
        r["m_gasspuehlzeit_eins_schn"] = "0"; r["m_gasspuehlzeit_schn_eins"] = "0";
        r["m_schnBeschleuRed"] = accelRed; r["m_schnBeschleu"] = accel; r["m_schneidgas_id"] = gasId.ToString();
        r["m_schnittspalt_GK"] = kerf; r["m_schnittspalt_MK"] = kerf; r["m_schnittspalt_KK"] = kerf;
        r["m_schnLeistung_GK"] = powerW.ToString(); r["m_schnLeistung_MK"] = vMK == "-1" ? "-1" : powerW.ToString(); r["m_schnLeistung_KK"] = powerW.ToString();
        r["m_schnVorschub_GK"] = vGK; r["m_schnVorschub_MK"] = vMK; r["m_schnVorschub_KK"] = vKK;
        r["m_schnVorschubRed_GK"] = vRedGK; r["m_schnVorschubRed_KK"] = vRedKK;
        r["m_schnDuesenAbstand_GK"] = "1"; r["m_schnGasdruck_GK"] = "12";
        r["m_einstTNorm"] = tNorm; r["m_einstTRed"] = tRed; r["m_einstTPCS"] = tPcs; r["m_einstTPCSRed"] = tPcsRed;
        r["m_einstGasNorm_id"] = gasId.ToString(); r["m_einstGasPCS_id"] = tPcs == "-1000" ? "-1" : gasId.ToString();
        r["m_einstTPCS_Tops"] = tPcsTops; r["m_einstTPCSRed_Tops"] = tPcsRedTops;
        r["m_laserOnly"] = laserOnly.ToString(); r["m_istInch"] = "0"; r["m_ltt_variante"] = variant.ToString();
        r["m_materialStandard"] = standard.ToString(); r["m_isTubeLtt"] = tube.ToString();
        r["m_beschlSonder"] = "15";
        return r;
    }

    /// <summary>Testread: TC30 6 kW duplikaadid, MK puudub, NULL kiirendus, tolli-, toru- ja TC44 read, O2/N2/AIR/AR gaasid,
    /// interpolatsiooni paksused, -1000 torked, kohatäide-torked (0 / 1 ms), vana nimekuju.</summary>
    public static List<Dictionary<string, string>> Rows() => new()
    {
        // AlMg3 2 mm N2 TC30 6 kW: kolm duplikaati (MD 7,9″ S0 / MG 9,8″ S0 / MD 9,8″ H0) + variant 2.
        // Väärtused (12 / 2,4 m/min, 45 / 75 ms) on välja mõeldud – ükski rida ei korda TRUMPFi tabeli rida.
        Row(4859, "AL020MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-200", "TC30", 6000, "AlMg3", 20003, "2", "7,9", "EAA20", 2, "12", "2,4", "2,4", "45", "75", tPcsTops: "15", tPcsRedTops: "75", vRedGK: "12,2", vRedKK: "2,4"),
        Row(4909, "AL020MG0-N2S0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-250", "TC30", 6000, "AlMg3", 20003, "2", "9,8", "EAA23", 2, "12", "2,4", "2,4", "45", "75", standard: 3, tPcsTops: "15", tPcsRedTops: "75"),
        Row(4990, "AL020MD0-N2H0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-250", "TC30", 6000, "AlMg3", 20003, "2", "9,8", "EAA23", 2, "14", "2,4", "2,4", "45", "75"),
        Row(5100, "AL020MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-200", "TC30", 6000, "AlMg3", 20003, "2", "7,9", "EAA20", 2, "15", "3", "3", "40", "70", variant: 2),
        // AlMg3 1 ja 3 mm N2 (interpolatsioon), 7,9″ teine rida 3 mm-l (objektiivi sagedus)
        Row(5002, "AL010MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-200", "TC30", 6000, "AlMg3", 20003, "1", "7,9", "EAA17", 2, "20", "4", "4", "30", "50"),
        Row(5001, "AL030MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-200", "TC30", 6000, "AlMg3", 20003, "3", "7,9", "EAA23", 2, "9", "2", "2", "60", "100"),
        // Tollitabel (IA, 0,040" = 1,016 mm) ja tollipaksus ilma IA-ta (2,54 mm): mõlemad jäetakse valikust välja
        Row(5020, "AL004IA0-N2S0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-200", "TC30", 6000, "AlMg3", 20003, "1,016", "7,9", "EAA17", 2, "19", "4", "4", "30", "50", standard: 1),
        Row(5070, "SS100MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-1.4301-1-100-1-0-200", "TC30", 6000, "1.4301", 20002, "2,54", "7,9", "EAA20", 2, "8", "2", "2", "80", "120"),
        // 1.4301 3 mm N2: MK puudub (-1) → KK
        Row(5010, "SS030MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-1.4301-1-100-1-0-200", "TC30", 6000, "1.4301", 20002, "3", "7,9", "EAA20", 2, "6", "-1", "1,5", "100", "150"),
        // 1.0038: O2 3/5/20 mm, N2 3 mm, N2 ja AIR 1 mm, toru 2 mm
        Row(5040, "ST030MD0-O2S0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-200", "TC30", 6000, "1.0038", 20001, "3", "7,9", "EAA12", 1, "4,5", "1,5", "1,5", "300", "400", tNorm: "500", tRed: "700"),
        Row(5041, "ST050MD0-O2S0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-200", "TC30", 6000, "1.0038", 20001, "5", "7,9", "EAA12", 1, "3", "1", "1", "600", "800", tNorm: "900", tRed: "1200"),
        Row(5043, "ST200MD0-O2S0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-200", "TC30", 6000, "1.0038", 20001, "20", "7,9", "EAA17", 1, "0,9", "0,4", "0,4", "-1000", "-1000", tNorm: "10900", tRed: "12000"),
        Row(5042, "ST030MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-200", "TC30", 6000, "1.0038", 20001, "3", "7,9", "EAA20", 2, "8", "2", "2", "100", "150"),
        Row(5091, "ST010MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-200", "TC30", 6000, "1.0038", 20001, "1", "7,9", "EAA14", 2, "15", "5", "5", "30", "40"),
        Row(5090, "ST010MD0-AIS0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-200", "TC30", 6000, "1.0038", 20001, "1", "7,9", "EAA14", 4, "12", "4", "4", "30", "40"),
        Row(5030, "ST020MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-200", "TC30", 6000, "1.0038", 20001, "2", "7,9", "EAA17", 2, "10", "3", "3", "50", "80", tube: 1),
        // Cu 2 mm N2: kõik torkeajad -1000 → torge 0
        Row(5050, "CO020MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-CU-1-100-1-0-200", "TC30", 6000, "Cu", 20009, "2", "7,9", "EAA20", 2, "5", "1,5", "1,5", "-1000", "-1000"),
        // Ti 2 mm: argoon ja N2 (automaatne gaas titaanil = AR)
        Row(5060, "TI020MD0-ARS0-30-2:TC30-DK-6000-0-99999-12-TI-1-100-1-0-200", "TC30", 6000, "Ti", 20015, "2", "7,9", "EAA20", 3, "6", "2", "2", "50", "80"),
        Row(5061, "TI020MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-TI-1-100-1-0-200", "TC30", 6000, "Ti", 20015, "2", "7,9", "EAA20", 2, "7", "2", "2", "50", "80"),
        // Vana masin TC3 (laserOnly 0): PCS puudub, NULL vähendatud kiirendus
        Row(5011, "ST010MD0-O2S0-10-2:TC3-CO2-2000-0-99999-12-1.0038-1-100-1-0-130", "TC3", 2000, "1.0038", 20001, "1", "5,1", "1.4", 1, "5", "-1", "1", "-1000", "-1000", tNorm: "200", tRed: "300", accel: "2", accelRed: "NULL", laserOnly: 0),
        // Vana nimekuju ilma kooloni ja gaasi-tokenita (TC4)
        Row(5080, "32SU008N", "TC4", 2000, "1.0038", 20001, "1", "5,1", "1.40000", 1, "4", "-1", "1", "-1000", "-1000", tNorm: "500", tRed: "700", accel: "2", accelRed: "1", laserOnly: 0),
        // TC44 24 kW (FinEst loodud): AlMg3 2 mm O2
        Row(23073, "AL020MD0-O2S0-30-2:TC44-DK-24000-0-99999-12-ALMG3-1-100-1-0-200", "TC44", 24000, "AlMg3", 20003, "2", "7,9", "EAA23", 1, "66", "10", "10", "20", "30", accel: "14", accelRed: "7"),
        // TC44 1.0038 6 mm N2 nagu FinEsti loodud read: GK torge puudub (TPCS/TNorm -1000, _Tops -1), TPCSRed = 1 ms on kohatäide,
        // päris väärtus TPCSRed_Tops; 8 mm real on torked olemas (7 mm interpolatsioon: GK puudub, KK 850)
        Row(23931, "ST060MD0-N2S0-30-2:TC44-DK-24000-0-99999-12-1.0038-1-100-1-0-200", "TC44", 24000, "1.0038", 20001, "6", "7,9", "EAA27", 2, "21", "5,5", "5,5", "-1000", "1", tPcsTops: "-1", tPcsRedTops: "500", accel: "14", accelRed: "7"),
        Row(23932, "ST080MD0-N2S0-30-2:TC44-DK-24000-0-99999-12-1.0038-1-100-1-0-200", "TC44", 24000, "1.0038", 20001, "8", "7,9", "EAA27", 2, "14", "4", "4", "900", "1200", accel: "14", accelRed: "7"),
        // TC16 5 kW (CO2, vana nimekuju): PCS ja TNorm/TRed mõlemad olemas – reeglistiku optionPCS = 0 valib TNorm/TRed
        Row(5120, "50SU030FO", "TC16", 5000, "1.0038", 20001, "3", "5,1", "1.4", 1, "4", "1,5", "1,5", "300", "400", tNorm: "500", tRed: "700", accel: "3", accelRed: "2", laserOnly: 0),
    };

    // ── TruTopsi reeglistikud (trutops_rules.json) ────────────────────────────

    /// <summary>Sünteetiline reeglistikufail (≤ 20 reeglit) fikstuuri LTT ridadele; klassipiirid, pealesõidud ja masinaväärtused
    /// on välja mõeldud (EI OLE TcRegelwerk / TcLaserbereich väärtused). Võtmed nagu tools/trutops_rules_export.py väljundis.</summary>
    public static string RulesJson() => """
        {
          "schema": 1,
          "source": { "exportedAt": "2026-09-25T12:00:00+03:00", "database": "test", "groups": ["TC16", "TC30"], "lttRowCount": 8, "note": "sünteetiline fikstuur" },
          "rules": {
            "9000": { "name": "AL020MD0-N2S0-30-2:TC30-DK-0-99999-0-99999-12-ALMG3:4P", "variant": "4P", "areaMinGkCm2": 9, "areaMinMkCm2": 3, "areaMinKkCm2": 1,
                      "anfahrWegGk": 3, "anfahrWegMk": 1, "anfahrWegKk": 1, "anfahrRedGk": true, "anfahrRedMk": true, "anfahrRedKk": true, "optionPcs": true },
            "9001": { "name": "AL020MD0-N2S0-30-2:TC30-DK-0-99999-0-99999-12-ALMG3:1P", "variant": "1P", "areaMinGkCm2": 8, "areaMinMkCm2": 2, "areaMinKkCm2": 0.5,
                      "anfahrWegGk": 3, "anfahrWegMk": 1, "anfahrWegKk": 1, "anfahrRedGk": true, "anfahrRedMk": true, "anfahrRedKk": true, "optionPcs": true,
                      "einstechenGk": true, "einstechenMk": true, "einstechenKk": true, "einstechartGk": 1, "einstechartMk": 0, "einstechartKk": 0, "sprintLasCut": true },
            "9002": { "name": "AL020MD0-N2S0-30-2:TC30-DK-0-99999-0-99999-12-ALMG3:5P", "variant": "5P", "areaMinGkCm2": 8, "areaMinMkCm2": 2, "areaMinKkCm2": 0.5, "optionPcs": true },
            "9010": { "name": "ST030MD0-O2S0-30-2:TC30-DK-0-99999-0-99999-12-1.0038:1P", "variant": "1P", "areaMinGkCm2": 40, "areaMinMkCm2": 16, "areaMinKkCm2": 4.5,
                      "anfahrWegGk": 4, "anfahrWegMk": 1.5, "anfahrWegKk": 1.5, "anfahrRedGk": false, "anfahrRedMk": false, "anfahrRedKk": false, "optionPcs": true },
            "9011": { "name": "ST050MD0-O2S0-30-2:TC30-DK-0-99999-0-99999-12-1.0038:1P", "variant": "1P", "areaMinGkCm2": 30, "areaMinMkCm2": 10, "areaMinKkCm2": 3, "optionPcs": true },
            "9012": { "name": "ST200MD0-O2S0-30-2:TC30-DK-0-99999-0-99999-12-1.0038:1P", "variant": "1P", "areaMinGkCm2": 150, "areaMinMkCm2": 80, "areaMinKkCm2": 80, "optionPcs": true },
            "9020": { "name": "50SU030FO-4P", "variant": "4P", "areaMinGkCm2": 12, "areaMinMkCm2": 3, "areaMinKkCm2": 1, "optionPcs": true },
            "9021": { "name": "50SU030FO-4", "variant": "4", "areaMinGkCm2": 12, "areaMinMkCm2": 3, "areaMinKkCm2": 1, "optionPcs": false },
            "9040": { "name": "ST030MD0-N2S0-30-2:TC30-DK-0-99999-0-99999-12-1.0038:1P", "variant": "1P", "areaMinGkCm2": 10, "areaMinMkCm2": 2, "areaMinKkCm2": 0.5, "optionPcs": true }
          },
          "lttRules": { "4859": [9000, 9002, 9001], "4909": [9001], "5040": [9010], "5041": [9011], "5043": [9012], "5120": [9020, 9021], "5042": [9040] },
          "lttNames": {
            "4859": "AL020MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-ALMG3-1-100-1-0-200",
            "5040": "ST030MD0-O2S0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-200",
            "5120": "50SU030FO",
            "5042": "ST030MD0-N2S0-30-2:TC30-DK-6000-0-99999-12-1.0038-1-100-1-0-999"
          },
          "machines": { "10053": { "vmaxMs": 1.5, "accelMs2": 9, "jerkMs3": 500, "ncCycle01ClassS": 0.1, "ncCyclesS": { "7": 0.1, "25": 0.8 } } }
        }
        """;

    /// <summary>Kirjutab fikseeritud laiusega .rpt faili (UTF-8 BOM, CRLF) ja tagastab tee.</summary>
    public static string WriteRpt(string dir, string fileName = "ltt_fixture.rpt", IReadOnlyList<Dictionary<string, string>>? rows = null,
        string[]? names = null, int[]? widths = null)
    {
        names ??= Names; widths ??= Widths; rows ??= Rows();
        var sb = new StringBuilder();
        sb.Append(string.Join(" ", names.Select((n, i) => n.PadRight(widths[i])))).Append("\r\n");
        sb.Append(string.Join(" ", widths.Select(w => new string('-', w)))).Append("\r\n");
        foreach (var r in rows)
            sb.Append(string.Join(" ", names.Select((n, i) => (r.TryGetValue(n, out var v) ? v : "-1").PadRight(widths[i]))).TrimEnd()).Append("\r\n");
        sb.Append("\r\n(").Append(rows.Count).Append(" rows affected)\r\n\r\n\r\nCompletion time: 2026-09-21T12:30:36.1259981+03:00\r\n");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, fileName);
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        return path;
    }
}
