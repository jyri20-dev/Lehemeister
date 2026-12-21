using System.Text;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services.Lst;

namespace CuttingParameters;

/// <summary>
/// 2.7.17 nc N2: TRUMPFi LST veerg on adresseeritav <b>id</b> (<c>MM,AT,1,&lt;id&gt;,…</c>) järgi, nimi on tagavara. Kõik andmed on
/// sünteetilised (id-d on TruTopsi failivormingu võtmed, väärtused välja mõeldud): registri sidusus, sama tulemus kanooniliste ja
/// variantnimedega (kõik registri väljad), id võidab nime, tundmatu id → nimi, PierceLine vana nimi, ingliskeelsed nimed,
/// loetamatu id, aruande loendur.
/// </summary>
public static class LstColumnIdTests
{
    private sealed record Col(int IdValue, string IdText, string Name, string Value, bool Text);

    public static void Run(Action<bool, string> check)
    {
        string dir = Path.Combine(Path.GetTempPath(), "lst-colid-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { RunAll(check, dir); }
        finally { try { Directory.Delete(dir, true); } catch { /* ajutine kaust */ } }
    }

    private static void RunAll(Action<bool, string> check, string dir)
    {
        // ── Register ────────────────────────────────────────────────────────
        var all = LstColumnIds.All.ToList();
        var stammFields = all.Where(f => f.Table == "LTT_STAMM").ToList();
        check(all.Count == 76 && stammFields.Count == 71 && all.GroupBy(f => (f.Table, f.Id)).All(g => g.Count() == 1)
              && all.GroupBy(f => (f.Table, LstFileReader.NormalizeName(f.Name))).All(g => g.Count() == 1)
              && all.All(f => LstColumnIds.TryGetId(f.Table, LstFileReader.NormalizeName(f.Name), out var id) && id == f.Id
                              && LstColumnIds.TryGetName(f.Table, f.Id, out var nm) && nm == LstFileReader.NormalizeName(f.Name)),
            $"N2 register: {all.Count} välja (LTT_STAMM {stammFields.Count}), id-d ja nimed tabeli sees kordumatud, id ↔ nimi edasi-tagasi");
        check(LstColumnIds.TryGetId("LTT_STAMM", LstFileReader.NormalizeName("Maschinentyp"), out var idMt) && idMt == 80
              && LstColumnIds.TryGetId("ltt_stamm", LstFileReader.NormalizeName("PierceLine-N Zeit"), out var idPl) && idPl == 2090
              && LstColumnIds.TryGetId("SHEET_TECH", LstFileReader.NormalizeName("Blechmaß Z"), out var idBz) && idBz == 40
              && LstColumnIds.TryGetId("EINRICHTEPLAN_INFO", LstFileReader.NormalizeName("Datum"), out var idDa) && idDa == 80
              && !LstColumnIds.TryGetId("LTT_STAMM", "olematu", out _) && !LstColumnIds.TryGetId("MUU_TABEL", "datum", out _),
            "N2 register: Maschinentyp 80, PierceLine-N Zeit 2090, Blechmaß Z 40 (umlaut normaliseeritud), Datum 80; tabel tõstutundetu; tundmatu nimi/tabel → puudub");

        // ── Kanoonilised nimed vs variantnimed (sama id-d, kõik registri väljad) ─────────────────────
        string canonicalFile = Path.Combine(dir, "kanooniline.LST");
        string variantFile = Path.Combine(dir, "variant.LST");
        File.WriteAllText(canonicalFile, Program(variantNames: false, stammIdsValid: true), LstFileReader.Cp1252);
        File.WriteAllText(variantFile, Program(variantNames: true, stammIdsValid: true), LstFileReader.Cp1252);
        var (canon, canonReport) = LstLttImporter.Import(new[] { canonicalFile });
        var (variant, variantReport) = LstLttImporter.Import(new[] { variantFile });
        bool sameRaw = canon.RowCount == 1 && variant.RowCount == 1 && canon.Rows[0].Raw.SequenceEqual(variant.Rows[0].Raw);
        var cr = canon.Rows.FirstOrDefault();
        check(cr != null && cr.Group == "TC41" && cr.PowerW == 8000 && cr.Name == "ST100MD0-N2S0-30-2" && cr.ThicknessMm == 10 && cr.Gas == "N2"
              && cr.Material == "1.0038" && cr.LeadInGkMm == 3.5 && cr.LeadInKkMm == 1.5 && cr.LastDate == "2026-03-04" && cr.PiercePcsMs != null,
            "N2 kanoonilised nimed: rida loetud (grupp, võimsus, nimi, paksus, gaas, materjal, pealesõit, kuupäev, PierceLine aeg)");
        check(sameRaw && variantReport.ProgramsWithNameVariants == 1 && canonReport.ProgramsWithNameVariants == 0 && canonReport.NameVariants.Count == 0,
            $"N2 variantnimed (sama id-d: andmebaasi veerunimed, ingliskeelsed nimed, „Thickness” …): kõik {stammFields.Count} LTT_STAMM välja + Datum, paksus, materjalikood, pealesõit loetud id järgi → rida bitt-täpselt sama; "
            + $"aruanne: {variantReport.ProgramsWithNameVariants} programmi nimevariandiga (kanooniline 0)");
        check(variantReport.NameVariants.ContainsKey("LTT_STAMM id 80: LT_VAR_80") && variantReport.NameVariants.ContainsKey("LTT_STAMM id 10: LT2_VIEWER_NAME")
              && variantReport.NameVariants.ContainsKey("EINRICHTEPLAN_INFO id 80: Date") && variantReport.NameVariants.ContainsKey("SHEET_TECH id 40: Thickness")
              && variantReport.NameVariants.ContainsKey("LEAD_IN id 190: LengthLarge") && variantReport.NameVariants.Count == all.Count
              && variantReport.ToString().Contains("Veerunimede variandid (loetud id järgi): 1 programmi") && !canonReport.ToString().Contains("Veerunimede variandid"),
            "N2 aruanne: variantnimed „TABEL id N: nimi” (LTT_STAMM id 80: LT_VAR_80, EINRICHTEPLAN_INFO id 80: Date …), tekstis rida „Veerunimede variandid”");

        // Nimepõhine otsing ei leiaks neid (nimed erinevad), id järgi leitakse.
        var secs = LstFileReader.ReadFile(variantFile);
        var stamm = secs.Single(s => s.Table("EINRICHTEPLAN_INFO") != null).Table("LTT_STAMM")!;
        bool nameOnlyMisses = !stamm.Columns.Any(c => LstFileReader.NormalizeName(c.Name) == "maschinentyp")
                              && stamm.Columns.Count == stammFields.Count && stamm.ColumnIds.SequenceEqual(stammFields.Select(f => f.Id));
        check(nameOnlyMisses && stamm.IndexOfId(80) >= 0 && stamm.IndexOf("Maschinentyp") == stamm.IndexOfId(80)
              && stamm.Rows[0]["Maschinentyp"] == "TC41" && stamm.Rows[0].ById(80) == "TC41" && stamm.Rows[0].HasId(80) && stamm.Rows[0].Has("Lasernennleistung")
              && stamm.Rows[0].NumById(90) == 8000 && stamm.Rows[0].Num("Lasernennleistung") == 8000 && stamm.IndexOfId(999999) == -1 && stamm.Rows[0].ById(999999) == "",
            "N2 lugeja: variantnimedega tabelis puudub nimi „Maschinentyp”, aga row[\"Maschinentyp\"] = row.ById(80) = TC41; ColumnIds, IndexOfId, HasId, NumById");
        var variants = stamm.NameVariants().ToList();
        check(variants.Count == stammFields.Count && variants.Any(v => v.Id == 2090 && v.Canonical == "pierceline-n zeit" && v.Actual == "LT_VAR_2090"),
            "N2 LstTable.NameVariants: id, kanooniline nimi, tegelik nimi (PierceLine-N Zeit id 2090 → LT_VAR_2090)");

        // ── Id võidab nime; tundmatu id → nimi (tagavara) ────────────────────────────
        string decoyFile = Path.Combine(dir, "peibutis.LST");
        File.WriteAllText(decoyFile, Program(variantNames: true, stammIdsValid: true, decoy: true), LstFileReader.Cp1252);
        var (decoy, _) = LstLttImporter.Import(new[] { decoyFile });
        var decoyStamm = LstFileReader.ReadFile(decoyFile).Single(s => s.Table("EINRICHTEPLAN_INFO") != null).Table("LTT_STAMM")!;
        check(decoy.RowCount == 1 && decoy.Rows[0].Group == "TC41" && decoy.Rows[0].Raw.SequenceEqual(variant.Rows[0].Raw)
              && decoyStamm.Rows[0]["Maschinentyp"] == "TC41" && decoyStamm.Rows[0].ById(5000) == "TC99",
            "N2 id võidab nime: veerg nimega „Maschinentyp” teise id all (TC99) ei vii masinat TC99-le; id 80 (TC41) võidab");

        string wrongIdFile = Path.Combine(dir, "tundmatu_id.LST");
        File.WriteAllText(wrongIdFile, Program(variantNames: false, stammIdsValid: false), LstFileReader.Cp1252);
        var (wrongId, _) = LstLttImporter.Import(new[] { wrongIdFile });
        check(wrongId.RowCount == 1 && wrongId.Rows[0].Raw.SequenceEqual(canon.Rows[0].Raw),
            "N2 nime tagavara: veerud kanooniliste nimedega, aga registris puuduvate id-dega (9001…) → loetakse nime järgi, sama rida (nagu 2.7.16)");
        var wrongStamm = LstFileReader.ReadFile(wrongIdFile).Single(s => s.Table("EINRICHTEPLAN_INFO") != null).Table("LTT_STAMM")!;
        check(wrongStamm.IndexOfId(80) == -1 && wrongStamm.IndexOf("Maschinentyp") >= 0 && wrongStamm.Rows[0]["Maschinentyp"] == "TC41" && !wrongStamm.NameVariants().Any(),
            "N2 nime tagavara: tabelis id-d 80 pole → IndexOf(\"Maschinentyp\") nime järgi; nimevariante pole");

        // ── PierceLine aja vana nimi (TruTopsi vanem väljaanne) ────────────────────────
        string pclFile = Path.Combine(dir, "pcs.LST");
        File.WriteAllText(pclFile, Program(variantNames: false, stammIdsValid: true, renamePierceLine: "PCS-EINS-N Zeit"), LstFileReader.Cp1252);
        var (pcl, pclReport) = LstLttImporter.Import(new[] { pclFile });
        check(pcl.RowCount == 1 && pcl.Rows[0].PiercePcsMs == cr!.PiercePcsMs && pcl.Rows[0].PiercePcsMs != null && pclReport.ProgramsWithNameVariants == 1
              && pclReport.NameVariants.Keys.SequenceEqual(new[] { "LTT_STAMM id 2090: PCS-EINS-N Zeit" }),
            $"N2 PierceLine-N Zeit vana nimi „PCS-EINS-N Zeit” (id 2090): läbistus {pcl.Rows.FirstOrDefault()?.PiercePcsMs} ms loetud (2.7.16 nimepõhine lugeja: puudub)");

        // ── Loetamatu id ───────────────────────────────────────────────────
        string badIdFile = Path.Combine(dir, "vigane_id.LST");
        File.WriteAllText(badIdFile, Program(variantNames: false, stammIdsValid: true, garbageIdForName: "Maschinentyp"), LstFileReader.Cp1252);
        var badStamm = LstFileReader.ReadFile(badIdFile).Single(s => s.Table("EINRICHTEPLAN_INFO") != null).Table("LTT_STAMM")!;
        int mtIndex = badStamm.Columns.FindIndex(c => c.Name == "Maschinentyp");
        var (bad, _) = LstLttImporter.Import(new[] { badIdFile });
        check(mtIndex >= 0 && badStamm.ColumnIds[mtIndex] == -1 && badStamm.IndexOfId(80) == -1 && badStamm.Rows[0]["Maschinentyp"] == "TC41"
              && bad.RowCount == 1 && bad.Rows[0].Raw.SequenceEqual(canon.Rows[0].Raw),
            "N2 loetamatu id („abc”): ColumnIds -1, veerg loetakse nime järgi, import annab sama rea");
    }

    // ── Sünteetiline LST ────────────────────────────────────────────────────

    private static (string Value, bool Text) ValueFor(string canonical, int index) => canonical switch
    {
        "Tabellenidentifikator" => ("ST100MD0-N2S0-30-2", true),
        "Maschinentyp" => ("TC41", true),
        "Lasernennleistung" => ("8000", false),
        "Material" => ("St37-100", true),
        "Materialdicke" => ("10.00", false),
        "Duesentyp Duesendurchmesser" => ("EAA20", true),
        "ISO-Material Name" => ("1.0038", true),
        "Material-Standard" => ("1", false),
        var n when n.EndsWith("Gasart", StringComparison.Ordinal) || n == "SCHN Gasart Schneiden" => ("2", false),
        _ => ($"{index + 1}.25", false),
    };

    private static string Program(bool variantNames, bool stammIdsValid, bool decoy = false, string? renamePierceLine = null, string? garbageIdForName = null)
    {
        var info = new[]
        {
            new Col(10, "10", variantNames ? "DeviceName" : "Maschine", "L68", true),
            new Col(80, "80", variantNames ? "Date" : "Datum", "04.03.2026", true),
        };
        var sheet = new[]
        {
            new Col(40, "40", variantNames ? "Thickness" : "Blechmass Z", "10.00", false),
            new Col(290, "290", variantNames ? "MaterialGroup" : "Werkstoffkennung", "1.0038", true),
        };
        var lead = new[]
        {
            new Col(170, "170", variantNames ? "LengthSmall" : "Geradenlaenge kleine Kontur", "1.5", false),
            new Col(190, "190", variantNames ? "LengthLarge" : "Geradenlaenge grosse Kontur", "3.5", false),
        };
        var stamm = new List<Col>();
        int i = 0;
        foreach (var f in LstColumnIds.All.Where(f => f.Table == "LTT_STAMM"))
        {
            var (value, text) = ValueFor(f.Name, i);
            string name = f.Name;
            if (variantNames) name = f.Name == "Tabellenidentifikator" ? "LT2_VIEWER_NAME" : $"LT_VAR_{f.Id}";
            if (renamePierceLine != null && f.Name == "PierceLine-N Zeit") name = renamePierceLine;
            int id = stammIdsValid ? f.Id : 9001 + i;
            string idText = f.Name == garbageIdForName ? "abc" : id.ToString();
            stamm.Add(new Col(id, idText, name, value, text));
            i++;
        }
        if (decoy) stamm.Add(new Col(5000, "5000", "Maschinentyp", "TC99", true));
        var sb = new StringBuilder();
        void L(string s) => sb.Append(s).Append("\r\n");
        L("BD"); L("SET_METRIC"); L("C");
        Table(L, "EINRICHTEPLAN_INFO", info);
        Table(L, "SHEET_TECH", sheet);
        Table(L, "LTT_STAMM", stamm);
        Table(L, "LEAD_IN", lead);
        L("ED");
        return sb.ToString();
    }

    private static void Table(Action<string> L, string name, IReadOnlyList<Col> cols)
    {
        L($"BEGIN_{name}"); L("C"); L($"ZA,MM,{cols.Count}");
        foreach (var c in cols) L($"MM,AT,1,{c.IdText,4},1,1,,'{c.Name}',,'',{(c.Text ? "T" : "Z")}");
        L("C"); L("ZA,DA,1");
        // väärtused ühel real, mitu rida „*” jätkuga (vähemalt 10 väärtust rea kohta)
        var parts = cols.Select(c => c.Text ? $"'{c.Value}'" : c.Value).ToList();
        var first = true;
        for (int s = 0; s < parts.Count; s += 10)
        {
            string chunk = string.Join(",", parts.Skip(s).Take(10));
            L(first ? "DA," + chunk + (s + 10 < parts.Count ? "," : "") : "*  " + chunk + (s + 10 < parts.Count ? "," : ""));
            first = false;
        }
        L("C"); L($"ENDE_{name}");
    }
}
