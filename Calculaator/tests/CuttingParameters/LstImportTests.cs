using System.Text;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using FinestSteelCalculator.Infrastructure.Services.Lst;

namespace CuttingParameters;

/// <summary>
/// 2.7.16 LST → LTT import (LstLttImporter, tools\LttFromLst): sünteetiline cp1252 .LST (umlaudid „Blechmaß”, „Eckenkühlzeit”,
/// töö päis + 2 programmi ühes failis, „*” ja „-” jätkuread, NC-tekst), sama tabel kahe kuupäevaga → 1 rida (PracticeCount 2,
/// väärtused uuemast), TC44/24000 ja TC41/8000 eraldi, Id ≥ 9 000 000, --since ja masina filter, fs_* veerud JSON-is
/// edasi-tagasi (SettingsRepository ltt_lst.json → table.Lst), rpt/xlsx/csv eksport ilma fs_* veergudeta, Save asendab
/// ainult sama grupi read. Kõik failid ajutises kaustas.
/// </summary>
public static class LstImportTests
{
    public static void Run(Action<bool, string> check)
    {
        string dir = Path.Combine(Path.GetTempPath(), "lst-import-" + Guid.NewGuid().ToString("N"));
        string src = Path.Combine(dir, "lst");
        string sub = Path.Combine(src, "alamkaust");
        Directory.CreateDirectory(sub);
        try
        {
            Run(check, dir, src, sub);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ajutine kaust */ }
        }
    }

    private static void Run(Action<bool, string> check, string dir, string src, string sub)
    {
        var cp1252 = LstFileReader.Cp1252;
        // Fail 1: töö päis + 2 programmi (L76, TC44 24 kW), sama tabel 10.03.2025 ja 12.12.2025.
        File.WriteAllText(Path.Combine(src, "TOO_1.LST"), JobHeader() +
            Program("L76", "10.03.2025", sheetZ: "15.00", werkstoff: "1.0038", stammRows: new[]
            {
                Stamm("ST150MD0-O2S0-30-2", "TC44", "24000", "St37-150", matDicke: "", accel: "14.000", accelRed: "7.000", cool: "0.00", gasArt: "1",
                    vGk: "2.700", vMk: "1.400", vKk: "1.400", vRGk: "2.000", pierceN: "1.00", pierceR: "0.60", nozzle: "'EAA20'", lens: "7.90", iso: ""),
            }, leadGk: "2.5", leadKk: "1.5") +
            Program("L76", "12.12.2025", sheetZ: "15.00", werkstoff: "1.0038", stammRows: new[]
            {
                Stamm("ST150MD0-O2S0-30-2", "TC44", "24000", "St37-150", matDicke: "15.00", accel: "14.000", accelRed: "7.000", cool: "3.00", gasArt: "1",
                    vGk: "2.900", vMk: "1.500", vKk: "1.500", vRGk: "2.100", pierceN: "-1.00", pierceR: "0.60", nozzle: "'EAA',\r\n-  '20'", lens: "7.90", iso: "1.0038"),
            }, leadGk: "3.0", leadKk: "2.0"), cp1252);
        // Fail 2 (alamkaustas): L68 TC41 8 kW programm 05.05.2024; gaas nimest (N2), kuigi SCHN Gasart = 1; paksus SHEET_TECH-ist.
        File.WriteAllText(Path.Combine(sub, "TOO_2.lst"),
            Program("L68", "05.05.2024", sheetZ: "3.00", werkstoff: "1.4301", stammRows: new[]
            {
                Stamm("SS030MD4-N2S0-30-2", "TC41", "8000", "1.4301-30", matDicke: "", accel: "10.000", accelRed: "6.000", cool: "0.00", gasArt: "1",
                    vGk: "26.000", vMk: "26.000", vKk: "4.600", vRGk: "26.000", pierceN: "0.04", pierceR: "0.25", nozzle: "'EAA20'", lens: "7.90", iso: ""),
            }, leadGk: "1.0", leadKk: "0.5"), cp1252);
        // Vigane / programmita fail jääb aruandesse, import jätkub.
        File.WriteAllText(Path.Combine(src, "TYHI.LST"), "BD\r\nSET_METRIC\r\nED\r\n", cp1252);

        // Lugeja: umlaudid ja jätkuread.
        var secs = LstFileReader.ReadFile(Path.Combine(src, "TOO_1.LST"));
        var p2 = secs[2];
        check(secs.Count == 3 && secs[0].Table("EINRICHTEPLAN_INFO") == null && p2.FirstRow("SHEET_TECH")["Blechmass Z"] == "15.00"
              && p2.FirstRow("LTT_STAMM")["SCHN Eckenkuehlzeit"] == "3.00" && p2.FirstRow("LTT_STAMM")["Duesentyp Duesendurchmesser"] == "EAA20"
              && p2.FirstRow("LTT_STAMM")["SCHN-GR-N Geschwindigkeit"] == "2.900" && p2.Table("PROGRAMM") != null && p2.Table("PROGRAMM")!.Rows.Count == 1,
            "LST lugeja: cp1252 umlaudid (Blechmaß, Eckenkühlzeit) nime järgi, „*” ja „-” jätkuread, NC-tekst vahele, 3 sektsiooni (päis + 2 programmi)");

        var (table, report) = LstLttImporter.Import(new[] { src });
        var st = table.Rows.SingleOrDefault(r => r.Name == "ST150MD0-O2S0-30-2");
        var ss = table.Rows.SingleOrDefault(r => r.Name == "SS030MD4-N2S0-30-2");
        check(report.FilesScanned == 3 && report.ProgramsRead == 3 && report.SkippedFiles.Count == 1 && report.SkippedFiles[0].File.EndsWith("TYHI.LST")
              && table.RowCount == 2 && st != null && ss != null,
            $"import: 3 faili (rekursiivselt, .LST/.lst), 3 programmi, programmita fail aruandes → 2 tabelit\n{report}");
        check(st!.PracticeCount == 2 && st.Group == "TC44" && st.PowerW == 24000 && st.FeedGK == 2.9 && st.FeedMK == 1.5 && st.FeedRedGK == 2.1
              && st.LastDate == "2025-12-12" && st.CornerCoolS == 3 && st.LeadInGkMm == 3 && st.LeadInKkMm == 2 && st.Nozzle == "EAA20"
              && st.PiercePcsMs == null && st.PiercePcsRedMs == 600 && st.Gas == "O2" && st.Material == "1.0038" && st.ThicknessMm == 15
              && st.AccelMs2 == 14 && st.AccelRedMs2 == 7 && st.LensInch == 7.9 && st.ProcessCode == "S0" && !st.IsInchTable && !st.IsTube && st.LttVariant == 1,
            "import: sama tabel kahest programmist → 1 rida, PracticeCount 2, väärtused uuemast (12.12.2025: v 2,9, jahutus 3 s, pealesõit 3/2 mm, torge −1 → puudub)");
        check(ss!.Group == "TC41" && ss.PowerW == 8000 && ss.Gas == "N2" && ss.ThicknessMm == 3 && ss.Material == "1.4301" && ss.FeedKK == 4.6
              && ss.PiercePcsMs == 40 && ss.PiercePcsRedMs == 250 && ss.PracticeCount == 1 && ss.LastDate == "2024-05-05",
            "import: TC41/8000 eraldi; gaas tabeli nimest (N2), paksus SHEET_TECH „Blechmaß Z”-ist, torge s → ms");
        check(table.Rows.All(r => r.Id >= LstLttImporter.IdBase && r.Source == "LST") && table.Rows.Select(r => r.Id).Distinct().Count() == 2
              && table.ColumnNames.Take(86).SequenceEqual(Fixtures.Names) && CuttingParameterTable.LstExtraColumns.All(c => table.ColumnNames.Contains(c))
              && table.Fingerprint.Length == 12 && CuttingParameterTable.RequiredColumns.All(c => table.ColumnIndex(c) >= 0),
            "import: Id ≥ 9 000 000, fs_source LST, rpt veerud + fs_* veerud, sõrmejälg");
        check(report.Groups.Count == 2 && report.Groups.Any(g => g.Group == "TC44" && g.PowerW == 24000 && g.MachineId == "laser1" && g.Tables == 1 && g.Programs == 2
                  && g.FirstDate == new DateTime(2025, 3, 10) && g.LastDate == new DateTime(2025, 12, 12))
              && report.Groups.Any(g => g.Group == "TC41" && g.MachineId == "disc" && g.Programs == 1),
            "import: aruanne grupi kaupa (masin, tabeleid, programme, kuupäevavahemik)");

        var (since, sinceReport) = LstLttImporter.Import(new[] { src }, new LstImportOptions { Since = new DateTime(2025, 6, 1) });
        var (onlyL1, l1Report) = LstLttImporter.Import(new[] { src }, new LstImportOptions { Machines = { LstLttImporter.KnownMachines["laser1"] } });
        check(since.RowCount == 1 && since.Rows[0].PracticeCount == 1 && since.Rows[0].FeedGK == 2.9 && sinceReport.ProgramsSkippedSince == 2
              && onlyL1.RowCount == 1 && onlyL1.Rows[0].Group == "TC44" && onlyL1.Rows[0].PracticeCount == 2 && l1Report.ProgramsSkippedMachine == 1,
            "import: --since 2025-06-01 jätab 2 programmi välja; masina filter laser1 (TC44/24000) jätab L68 programmi välja");

        // fs_* JSON-is edasi-tagasi: Save → SettingsRepository.LoadCuttingParametersAsync (ltt_lst.json kõrval, cutting_parameters.json puudub).
        string cfg = Path.Combine(dir, "ConfigData");
        Directory.CreateDirectory(cfg);
        string lstPath = Path.Combine(cfg, SettingsRepository.LstCuttingParametersFileName);
        LstLttImporter.Save(table, lstPath);
        var repo = new SettingsRepository(cfg);
        var loaded = repo.LoadCuttingParametersAsync().GetAwaiter().GetResult();
        var back = loaded?.Lst;
        var stBack = back?.Rows.Single(r => r.Name == "ST150MD0-O2S0-30-2");
        check(loaded != null && loaded.RowCount == 0 && back != null && back.RowCount == 2 && back.Fingerprint == table.Fingerprint && repo.LastCuttingParametersError.Length == 0
              && stBack!.PracticeCount == 2 && stBack.Source == "LST" && stBack.LeadInGkMm == 3 && stBack.LeadInKkMm == 2 && stBack.CornerCoolS == 3 && stBack.LastDate == "2025-12-12"
              && back.Rows.Zip(table.Rows).All(p => p.First.Raw.SequenceEqual(p.Second.Raw)),
            "hoidla: ltt_lst.json → LoadCuttingParametersAsync: cutting_parameters.json puudub → tühi rpt-tabel + Lst; fs_* väljad edasi-tagasi, sõrmejälg sama");
        var json = File.ReadAllText(lstPath);
        check(json.Contains("\"schema_version\":1") && json.Contains("\"provenance\"") && json.Contains("fs_practice_count") && !json.Contains("\n") && !json.Contains("TOO_1"),
            "hoidla: ltt_lst.json sama kompaktne vorm kui cutting_parameters.json, failinimesid pole");
        // rpt + LST koos; vigane LST ei võta rpt-tabelit ära.
        var rptTable = CuttingParameterFile.ParseFile(Fixtures.WriteRpt(dir));
        repo.SaveCuttingParametersAsync(rptTable).GetAwaiter().GetResult();
        var both = repo.LoadCuttingParametersAsync().GetAwaiter().GetResult();
        check(both != null && both.RowCount == rptTable.RowCount && both.Lst?.RowCount == 2 && both.Fingerprint == rptTable.Fingerprint, "hoidla: rpt-tabel + Lst külge");
        File.WriteAllText(lstPath, "{ \"columns\": [\"m_id\"], \"rows\": [[\"1\"");
        var broken = repo.LoadCuttingParametersAsync().GetAwaiter().GetResult();
        check(broken != null && broken.RowCount == rptTable.RowCount && broken.Lst == null && repo.LastCuttingParametersError.Contains("ltt_lst.json"),
            $"hoidla: vigane ltt_lst.json → rpt-tabel jääb, viga lisana: {repo.LastCuttingParametersError}");
        File.Delete(lstPath);
        check(repo.LoadCuttingParametersAsync().GetAwaiter().GetResult()?.Lst == null && repo.LastCuttingParametersError.Length == 0, "hoidla: ltt_lst.json puudub → Lst null, viga pole");

        // Eksport: rpt / xlsx / csv ei kirjuta fs_* veerge (TruTopsi failikuju).
        string rpt = Path.Combine(dir, "lst.rpt"), xlsx = Path.Combine(dir, "lst.xlsx"), csv = Path.Combine(dir, "lst.csv");
        CuttingParameterFile.WriteRpt(table, rpt);
        CuttingParameterFile.WriteXlsx(table, xlsx);
        CuttingParameterFile.WriteCsv(table, csv);
        var fromRpt = CuttingParameterFile.ParseFile(rpt);
        var fromXlsx = CuttingParameterFile.ReadXlsx(xlsx);
        var fromCsv = CuttingParameterFile.ReadCsv(csv);
        check(!File.ReadAllText(rpt).Contains("fs_") && !File.ReadAllText(csv).Contains("fs_") && !fromXlsx.ColumnNames.Any(CuttingParameterTable.IsExtraColumn)
              && fromRpt.ColumnNames.SequenceEqual(Fixtures.Names) && fromCsv.ColumnNames.SequenceEqual(Fixtures.Names) && fromXlsx.ColumnNames.SequenceEqual(Fixtures.Names)
              && fromRpt.Rows.Single(r => r.Name == "ST150MD0-O2S0-30-2").FeedGK == 2.9 && fromRpt.Rows.All(r => r.PracticeCount == 0 && r.Source == ""),
            "eksport: WriteRpt / WriteXlsx / WriteCsv ilma fs_* veergudeta, TruTopsi 86 veergu, väärtused alles");

        // Save asendab ainult sama (grupp, võimsus) read: TC41 jääb, TC44 uueneb (--since → PracticeCount 1), id-d kordumatud.
        LstLttImporter.Save(table, lstPath);
        var firstFile = new SettingsRepository(cfg).LoadCuttingParametersAsync().GetAwaiter().GetResult()!.Lst!;
        var ssBefore = firstFile.Rows.Single(r => r.Group == "TC41");
        var merged = LstLttImporter.Save(since, lstPath);
        var afterFile = new SettingsRepository(cfg).LoadCuttingParametersAsync().GetAwaiter().GetResult()!.Lst!;
        var ssAfter = afterFile.Rows.Single(r => r.Group == "TC41");
        var stAfter = afterFile.Rows.Single(r => r.Group == "TC44");
        check(afterFile.RowCount == 2 && merged.RowCount == 2 && ssAfter.Raw.SequenceEqual(ssBefore.Raw) && stAfter.PracticeCount == 1 && stAfter.Id != ssAfter.Id
              && stAfter.Id > ssAfter.Id && afterFile.Rows.All(r => r.Id >= LstLttImporter.IdBase) && afterFile.Fingerprint == merged.Fingerprint,
            "Save: olemasolevas failis asendatakse ainult TC44/24000 read (TC41/8000 rida baidihaaval alles), uus id jätkuna");
        check(LstLttImporter.GasFromName("ST100MD5-N2S0-30-2") == "N2" && LstLttImporter.GasFromName("T2D-6203", "1") == "O2" && LstLttImporter.GasFromName("ST010MD0-AIS0-30-2", "3") == "AIR"
              && LstLttImporter.Material("", "", "AlMg3-60", "AL060MD0-N2S0-30-2") == "AlMg3" && LstLttImporter.Material("1.4404", "", "", "SS") == "1.4301"
              && LstLttImporter.Material("", "", "", "OS100MD0-O2B0-30-2") == "1.0038" && LstLttImporter.MachineIdFor("TC44", 24000) == "laser1",
            "import: gaas nimest / SCHN Gasart-ist, materjal ISO-nimest / Werkstoffkennung-ist / nimest, masin grupi ja võimsuse järgi");

        InaccessibleFolder(check, dir);
    }

    /// <summary>Loetamatu alamkaust (NAS-il juurdepääsuta kaust): Windowsis keelatakse testi enda ajutisel alamkaustal praegusele
    /// kasutajale kausta sisu loend (ACL, eemaldatakse lõpus). Import ei viska, teiste kaustade failid loetakse ja kaust on aruandes
    /// põhjusega. Kui keeldu ei saa seada või see ei mõju (nt varundusõigusega konto, mitte-Windows), kontrollitakse ainult, et import
    /// ei viska ja loetava kausta fail loetakse.</summary>
    private static void InaccessibleFolder(Action<bool, string> check, string dir)
    {
        string root = Path.Combine(dir, "lukus-juur");
        string locked = Path.Combine(root, "lukus");
        Directory.CreateDirectory(locked);
        string Job(string date) => Program("L76", date, sheetZ: "15.00", werkstoff: "1.0038", stammRows: new[]
        {
            Stamm("ST150MD0-O2S0-30-2", "TC44", "24000", "St37-150", matDicke: "15.00", accel: "14.000", accelRed: "7.000", cool: "0.00", gasArt: "1",
                vGk: "2.900", vMk: "1.500", vKk: "1.500", vRGk: "2.100", pierceN: "1.00", pierceR: "0.60", nozzle: "'EAA20'", lens: "7.90", iso: "1.0038"),
        }, leadGk: "3.0", leadKk: "2.0");
        File.WriteAllText(Path.Combine(root, "LOETAV.LST"), Job("01.02.2026"), LstFileReader.Cp1252);
        File.WriteAllText(Path.Combine(locked, "LUKUS.LST"), Job("02.02.2026"), LstFileReader.Cp1252);
        bool denySet = OperatingSystem.IsWindows() && DenyListing(locked, deny: true);
        try
        {
            bool denied = false;
            if (denySet)
                try { _ = Directory.EnumerateFiles(locked).Count(); } catch (UnauthorizedAccessException) { denied = true; }
            CuttingParameterTable? t = null;
            LstImportReport? rep = null;
            string error = string.Empty;
            try { (t, rep) = LstLttImporter.Import(new[] { root }); }
            catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
            bool ok = error.Length == 0 && t != null && rep != null && t.RowCount == 1 && t.Rows[0].Name == "ST150MD0-O2S0-30-2";
            if (denied)
                ok = ok && rep!.FilesScanned == 1 && t!.Rows[0].PracticeCount == 1 && t.Rows[0].LastDate == "2026-02-01"
                     && rep.SkippedFiles.Count == 1 && rep.SkippedFiles[0].File.EndsWith("lukus", StringComparison.OrdinalIgnoreCase)
                     && rep.SkippedFiles[0].Reason.StartsWith("kausta ei saa lugeda");
            check(ok, denied
                ? $"import: loetamatu alamkaust (juurdepääs keelatud) → aruandesse, import ei katke, loetav fail loetud\n{rep}"
                : $"import: loetamatu kausta keeldu ei saanud seada ({(OperatingSystem.IsWindows() ? "ACL ei mõju" : "mitte-Windows")}); import ei viska {error}");
        }
        finally
        {
            if (denySet && OperatingSystem.IsWindows()) DenyListing(locked, deny: false);
        }
    }

    /// <summary>Lisab/eemaldab testi ajutisel kaustal praegusele kasutajale „keela kausta sisu loend” kirje; false, kui ei õnnestu.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool DenyListing(string path, bool deny)
    {
        try
        {
            var info = new DirectoryInfo(path);
            var acl = info.GetAccessControl();
            var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!,
                System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
            if (deny) acl.AddAccessRule(rule); else acl.RemoveAccessRule(rule);
            info.SetAccessControl(acl);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or IOException or PlatformNotSupportedException
                                   or System.Security.AccessControl.PrivilegeNotHeldException)
        {
            return false;
        }
    }

    // ── sünteetiline LST ─────────────────────────────────────────────────────

    private static string JobHeader() => string.Join("\r\n", new[]
    {
        "BD", "SET_METRIC", "C", "BEGIN_FERTIGUNG_AUFTRAG_TMP", "C", "ZA,MM,1", "MM,AT,1,  10,1,1,,'Jobname'                           ,,'',T", "C",
        "ZA,DA,1", "DA,'TEST_TOO'", "C", "ENDE_FERTIGUNG_AUFTRAG_TMP", "ED", "",
    });

    private static string Program(string maschine, string date, string sheetZ, string werkstoff, string[] stammRows, string leadGk, string leadKk)
    {
        var sb = new StringBuilder();
        void L(string s) => sb.Append(s).Append("\r\n");
        L("BD"); L("SET_METRIC"); L("C");
        L("BEGIN_EINRICHTEPLAN_INFO"); L("C"); L("ZA,MM,3");
        L("MM,AT,1,  10,1,1,,'Maschine'                          ,,'',T");
        L("MM,AT,1,  60,1,1,,'Programmnummer'                    ,,'',T");
        L("MM,AT,1,  80,1,1,,'Datum'                             ,,'',T");
        L("C"); L("ZA,DA,1"); L($"DA,'{maschine}','TEST_1','{date}'"); L("C"); L("ENDE_EINRICHTEPLAN_INFO");
        L("BEGIN_SHEET_TECH"); L("C"); L("ZA,MM,2");
        // 2.7.17 nc N2: veeru id-d on päris TruTopsi id-d (importija loeb veerud id järgi): Blechmass Z 40, Werkstoffkennung 290.
        L("MM,AT,1,  40,1,1,,'Blechmaß Z'                        ,,'mm',Z");
        L("MM,AT,1, 290,1,1,,'Werkstoffkennung'                  ,,'',T");
        L("C"); L("ZA,DA,1"); L($"DA,{sheetZ},'{werkstoff}'"); L("C"); L("ENDE_SHEET_TECH");
        L("BEGIN_LTT_STAMM"); L("C"); L($"ZA,MM,{StammColumns.Length}");
        for (int i = 0; i < StammColumns.Length; i++) L($"MM,AT,1,{StammIds[i],4},1,1,,'{StammColumns[i]}',,'',{(i < 4 || StammColumns[i].StartsWith("Duesen") || StammColumns[i].StartsWith("ISO") ? "T" : "Z")}");
        L("C"); L($"ZA,DA,{stammRows.Length}");
        foreach (var r in stammRows) L(r);
        L("C"); L("ENDE_LTT_STAMM");
        L("BEGIN_LEAD_IN"); L("C"); L("ZA,MM,2");
        L("MM,AT,1, 190,1,1,,'Geradenlaenge grosse Kontur'       ,,'mm',Z");
        L("MM,AT,1, 170,1,1,,'Geradenlaenge kleine Kontur'       ,,'mm',Z");
        L("C"); L("ZA,DA,1"); L($"DA,{leadGk},{leadKk}"); L("C"); L("ENDE_LEAD_IN");
        L("BEGIN_PROGRAMM"); L("C"); L("ZA,MM,2");
        L("MM,AT,1,  10,1,1,,'Programmnummer'                    ,,'',T");
        L("MM,AT,1,  20,1,1,,'Programmtyp'                       ,,'',T");
        L("C"); L("ZA,DA,1"); L("DA,'SP1','UP'");
        L("START_TEXT"); L("N10G91"); L("BD"); L("ED"); L("DA,'vale'"); L("N20TC_LASER_ON(9,\"ST150MD0-O2S0-30-2\",10,110);SprintLine"); L("N30M17"); L("STOP_TEXT");
        L("C"); L("ENDE_PROGRAMM");
        L("ED");
        return sb.ToString();
    }

    private static readonly string[] StammColumns =
    {
        "Tabellenidentifikator", "Maschinentyp", "Lasernennleistung", "Material", "Materialdicke", "Linsenbrennweite", "Duesentyp Duesendurchmesser",
        "SCHN red. Beschleunigung", "SCHN Beschleunigung", "SCHN Eckenkühlzeit", "SCHN Gasart Schneiden",
        "SCHN-GR-N Geschwindigkeit", "SCHN-MI-N Geschwindigkeit", "SCHN-KL-N Geschwindigkeit", "SCHN-GR-R Geschwindigkeit",
        "PierceLine-N Zeit", "PierceLine-R Zeit", "ISO-Material Name",
    };

    /// <summary>StammColumns päris TruTopsi veeru id-d (LTT_STAMM; 2.7.17 nc N2: importija loeb veerud id järgi).</summary>
    private static readonly int[] StammIds =
    {
        10, 80, 90, 100, 110, 120, 130, 180, 190, 200, 220, 270, 380, 490, 320, 2090, 2190, 2630,
    };

    private static string Stamm(string name, string group, string power, string material, string matDicke, string accel, string accelRed, string cool,
        string gasArt, string vGk, string vMk, string vKk, string vRGk, string pierceN, string pierceR, string nozzle, string lens, string iso)
        => $"DA,'{name}','{group}',{power},'{material}',\r\n*  {(matDicke.Length > 0 ? matDicke : "-1.00")},{lens},{nozzle},{accelRed},{accel},{cool},{gasArt},\r\n"
           + $"*  {vGk},{vMk},{vKk},{vRGk},{pierceN},{pierceR},'{iso}'";
}
