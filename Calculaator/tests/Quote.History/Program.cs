// Pakkumiste ajalugu 2.7.16 (w2-total-ui, spetsifikatsioon ptk 3 „Pakkumiste ajalugu”):
//   dotnet run -c Release --project tests\Quote.History
// (a) vana 2.7.15 skeemiga SQLite fail + üks rida → SqliteBootstrap.EnsureCreated lisab veerud machine_min, human_min, job_min,
//     time_breakdown_json, cut_time_model; vana rida on loetav (uued väljad null / tühi, kuvatakse „—”);
// (b) teine käivitus ei muuda skeemi (PRAGMA schema_version ja table_info samad);
// (c) salvestus kirjutab kliendi, 3 aega, time_breakdown_json ja cut_time_model ning loeb need tagasi (INSERT ja UPDATE);
// (d) QuoteTimeBreakdown = JobTime.Compute jaotuse koopia (T2 vektor), JSON edasi-tagasi, Jüri järjekord;
// (e) kiri p 1.1: mitme partiiga pakkumine (QuoteBatches) – read, summad, ajad, märkused, avamise rühmad, DXF-i partii failinimi.
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", Path.Combine(Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("et-EE");

int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

string dir = Path.Combine(Path.GetTempPath(), "quote-history-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
try
{
    // ── (a) vana skeem (2.7.15 CREATE TABLE quotes, täpselt c5c875e SqliteBootstrap) ja üks rida ─────────────────────────
    string db = Path.Combine(dir, "vana.sqlite");
    using (var conn = new SqliteConnection($"Data Source={db}"))
    {
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
CREATE TABLE quotes (
    quote_id     INTEGER PRIMARY KEY AUTOINCREMENT,
    quote_number TEXT NOT NULL,
    client_name  TEXT NOT NULL DEFAULT '',
    machine_id   TEXT NOT NULL DEFAULT '',
    material_key TEXT NOT NULL DEFAULT '',
    status       TEXT NOT NULL DEFAULT 'draft',
    rows_json    TEXT NOT NULL DEFAULT '[]',
    total_eur    REAL NOT NULL DEFAULT 0.0,
    total_kg     REAL NOT NULL DEFAULT 0.0,
    total_min    REAL NOT NULL DEFAULT 0.0,
    notes        TEXT NOT NULL DEFAULT '',
    created_at   TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at   TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_quotes_created ON quotes(created_at DESC);
INSERT INTO quotes (quote_number, client_name, machine_id, material_key, status, rows_json, total_eur, total_kg, total_min, notes)
VALUES ('FSC-250101-0900', 'Vana klient', 'disc', 'must_teras__s355__10', 'sent',
        '[{""Name"":""VANA-A"",""Width"":1000,""Height"":1000,""Thickness"":10,""Quantity"":10,""Area"":1000000,""Perimeter"":4000,""MaterialKey"":""must_teras__s355__10"",""UnitPrice"":12.5,""TotalPrice"":125,""CutTimeMin"":1.0,""WeightKg"":78.5}]',
        125.0, 785.0, 10.0, 'vana märkus');";
        cmd.ExecuteNonQuery();
    }
    var oldColumns = Columns(db);
    Check(oldColumns.Count == 13 && !oldColumns.Contains("machine_min"), $"vana skeem: 13 veergu, uusi veerge pole ({string.Join(",", oldColumns)})");

    SqliteBootstrap.EnsureCreated(db);
    var columns = Columns(db);
    var expectedNew = SqliteBootstrap.QuoteTimeColumns.Select(c => c.Name).ToList();
    Check(expectedNew.SequenceEqual(new[] { "machine_min", "human_min", "job_min", "time_breakdown_json", "cut_time_model" }),
        "SqliteBootstrap.QuoteTimeColumns = machine_min, human_min, job_min, time_breakdown_json, cut_time_model");
    Check(expectedNew.All(columns.Contains) && columns.Count == 18 && columns.Take(13).SequenceEqual(oldColumns),
        $"EnsureCreated vanal failil: 5 veergu lisatud tabeli lõppu, vanad veerud samas järjekorras ({columns.Count} veergu)");
    var types = ColumnTypes(db);
    Check(types["machine_min"] == "REAL" && types["human_min"] == "REAL" && types["job_min"] == "REAL"
          && types["time_breakdown_json"] == "TEXT" && types["cut_time_model"] == "TEXT",
        "uued veerud: machine_min/human_min/job_min REAL, time_breakdown_json/cut_time_model TEXT");
    Check(columns.Contains("created_at") && TableExists(db, "calc_audit") && TableExists(db, "settings"),
        "EnsureCreated vanal failil: muud tabelid (calc_audit, settings) loodi nagu enne");

    var repo = new QuoteRepository(db);
    var all = repo.LoadAll();
    var old = all.Single();
    Check(old.QuoteNumber == "FSC-250101-0900" && old.ClientName == "Vana klient" && old.MachineId == "disc" && old.Status == "sent"
          && old.TotalEur == 125.0 && old.TotalKg == 785.0 && old.TotalMin == 10.0 && old.Notes == "vana märkus"
          && old.Rows.Count == 1 && old.Rows[0].Name == "VANA-A" && old.Rows[0].Quantity == 10 && old.Rows[0].CutTimeMin == 1.0,
        "vana rida loetav: number, klient, masin, olek, summad, lõikeaeg 10,0, märkus ja read");
    Check(old.MachineMin == null && old.HumanMin == null && old.JobMin == null && old.TimeBreakdownJson == "" && old.CutTimeModel == ""
          && old.TimeBreakdown == null,
        "vana rida: uued ajad null, jaotus ja mudel tühjad");
    Check(old.MachineMinStr == "—" && old.HumanMinStr == "—" && old.JobMinStr == "—" && old.TotalMinStr == "10,0 min",
        "vana rida kuvamisel: Masinaaeg / Inimfaktor / Koguaeg „—”, Lõikeaeg „10,0 min”");
    Check(repo.LoadAll("sent").Count == 1 && repo.LoadAll("draft").Count == 0, "olekufilter töötab vanal real");

    // ── (b) teine käivitus ei tee muudatusi ─────────────────────────────────────────────────────────────────────────────
    long schemaBefore = SchemaVersion(db);
    var tableInfoBefore = TableInfo(db);
    SqliteBootstrap.EnsureCreated(db);
    SqliteBootstrap.EnsureCreated(db);
    Check(SchemaVersion(db) == schemaBefore && TableInfo(db) == tableInfoBefore && Columns(db).Count == 18,
        $"teine ja kolmas EnsureCreated: skeem ei muutu (schema_version {schemaBefore}, table_info sama)");
    Check(repo.LoadAll().Single().QuoteNumber == "FSC-250101-0900", "teine käivitus: vana rida alles");

    // ── (c) salvestus: klient, 3 aega, time_breakdown_json, cut_time_model → tagasi (INSERT, UPDATE) ───────────────────
    var disc = new MachineConfig { Id = "disc", Name = "8kW Disc", SetupTimeMin = 0.3 };
    var cfg = HumanFactorConfig.Defaults();
    var t2 = new JobInput
    {
        Parts = { new JobPartInput { Id = "t2", Name = "T2", Quantity = 10, WidthMm = 1000, HeightMm = 1000, ThicknessMm = 10,
            CutTimeMinPerPiece = 1.0, MaterialKey = "must_teras__s355__10", DensityGCm3 = 7.85, MaterialFamily = "must_teras" } },
        EstimateSheetWidthMm = 3000, EstimateSheetHeightMm = 1500,
    };
    var job = JobTime.Compute(t2, disc, cfg);
    var breakdown = QuoteTimeBreakdown.From(job);
    string json = breakdown.ToJson();
    var quote = new QuoteRecord
    {
        QuoteNumber = "FSC-260929-1200",
        ClientName = "Näidisklient OÜ",
        MachineId = "disc",
        MaterialKey = "must_teras__s355__10",
        Status = "draft",
        TotalEur = 1234.56,
        TotalKg = 785.0,
        TotalMin = 10.0,
        MachineMin = job.MachineMin,
        HumanMin = job.HumanMin,
        JobMin = job.TotalMin,
        TimeBreakdownJson = json,
        CutTimeModel = CutTimeProfile.V2716,
        Notes = "uus",
        Rows = { new QuoteRowRecord { Name = "T2", Width = 1000, Height = 1000, Thickness = 10, Quantity = 10, Area = 1_000_000, Perimeter = 4000,
            MaterialKey = "must_teras__s355__10", UnitPrice = 123.456, TotalPrice = 1234.56, CutTimeMin = 1.0, WeightKg = 78.5 } },
    };
    int id = repo.Save(quote);
    Check(id > 0 && id != old.QuoteId, $"INSERT tagastab uue quote_id ({id})");
    var saved = repo.LoadAll().Single(q => q.QuoteId == id);
    Check(saved.ClientName == "Näidisklient OÜ" && saved.MachineId == "disc" && saved.MaterialKey == "must_teras__s355__10"
          && saved.TotalEur == 1234.56 && saved.TotalMin == 10.0 && saved.Notes == "uus" && saved.Rows.Single().Name == "T2",
        "salvestus → tagasi: klient (valitud kliendist, mitte tühi), masin, materjal, summa, lõikeaeg, märkus, read");
    Check(saved.MachineMin == job.MachineMin && saved.HumanMin == job.HumanMin && saved.JobMin == job.TotalMin
          && Math.Abs(saved.JobMin!.Value - (saved.MachineMin!.Value + saved.HumanMin!.Value)) < 1e-9,
        $"salvestus → tagasi: masinaaeg {saved.MachineMin:0.###}, inimfaktor {saved.HumanMin:0.###}, koguaeg {saved.JobMin:0.###} = summa (T2: inimfaktor 53,0)");
    Check(Math.Abs(job.HumanMin - 53.0) < 1e-9 && Math.Abs(job.TotalMin - job.MachineMin - 53.0) < 1e-9,
        "T2 vektor (leht 3000×1500, disc): inimfaktor 53,0 min nagu spetsifikatsiooni ptk 2.5");
    Check(saved.TimeBreakdownJson == json && saved.CutTimeModel == "2.7.16",
        "salvestus → tagasi: time_breakdown_json baitideni sama, cut_time_model „2.7.16”");
    Check(saved.MachineMinStr == $"{job.MachineMin:0.0} min" && saved.JobMinStr == $"{job.TotalMin:0.0} min" && saved.HumanMinStr == "53,0 min",
        $"kuvamine: „{saved.MachineMinStr}” / „{saved.HumanMinStr}” / „{saved.JobMinStr}”");

    // UPDATE (märkuse muutmine QuoteHistoryPage.TxtNotes_TextChanged teel) ei kaota aegu ega mudelit.
    saved.Notes = "muudetud";
    saved.Status = "sent";
    int sameId = repo.Save(saved);
    var updated = repo.LoadAll().Single(q => q.QuoteId == id);
    Check(sameId == id && updated.Notes == "muudetud" && updated.Status == "sent" && updated.MachineMin == job.MachineMin
          && updated.HumanMin == job.HumanMin && updated.JobMin == job.TotalMin && updated.TimeBreakdownJson == json && updated.CutTimeModel == "2.7.16"
          && updated.ClientName == "Näidisklient OÜ",
        "UPDATE: märkus ja olek muutuvad, klient, ajad, jaotus ja mudel jäävad");
    // Ilma ajata pakkumine (masin valimata): NULL-id, mitte 0.
    int noTimeId = repo.Save(new QuoteRecord { QuoteNumber = "FSC-260929-1201", ClientName = "", MachineId = "", TotalMin = 2.5 });
    var noTime = repo.LoadAll().Single(q => q.QuoteId == noTimeId);
    Check(noTime.MachineMin == null && noTime.HumanMin == null && noTime.JobMin == null && noTime.TimeBreakdownJson == "" && noTime.CutTimeModel == ""
          && noTime.MachineMinStr == "—",
        "masinata pakkumine: ajad NULL (kuvatakse „—”), mitte 0");
    Check(repo.LoadAll().Count == 3 && repo.LoadAll().Select(q => q.QuoteId).OrderBy(x => x).SequenceEqual(new[] { old.QuoteId, id, noTimeId }),
        "LoadAll: 3 pakkumist (vana rida + 2 uut)");
    repo.Delete(noTimeId);
    Check(repo.LoadAll().Count == 2, "Delete töötab");

    // Värske andmebaas (uus paigaldus): CREATE TABLE loob veerud kohe, EnsureCreated ei tee ALTER-it.
    string fresh = Path.Combine(dir, "uus.sqlite");
    SqliteBootstrap.EnsureCreated(fresh);
    long freshSchema = SchemaVersion(fresh);
    SqliteBootstrap.EnsureCreated(fresh);
    Check(Columns(fresh).Count == 18 && expectedNew.All(Columns(fresh).Contains) && SchemaVersion(fresh) == freshSchema,
        "värske andmebaas: quotes 18 veergu, teine EnsureCreated ei muuda skeemi");
    var freshRepo = new QuoteRepository(fresh);
    int freshId = freshRepo.Save(quote); // QuoteId on 0 → INSERT
    var freshSaved = freshRepo.LoadAll().Single();
    Check(freshId > 0 && freshSaved.JobMin == job.TotalMin && freshSaved.ClientName == "Näidisklient OÜ" && freshSaved.CutTimeModel == "2.7.16",
        "värske andmebaas: salvestus ja lugemine");

    // ── (d) QuoteTimeBreakdown: JobTime jaotuse koopia, JSON edasi-tagasi, Jüri järjekord ───────────────────────────────
    var parsed = QuoteTimeBreakdown.Parse(json)!;
    Check(parsed.Mode == "weighted" && !parsed.Confirmed && parsed.SheetsEstimated && parsed.SheetsCount == 4 && parsed.SheetFormat == "3000×1500"
          && parsed.MachineMin == job.MachineMin && parsed.HumanMin == 53.0 && parsed.TotalMin == job.TotalMin && parsed.ThroughputMin == job.ThroughputMin
          && parsed.PersonMin == job.PersonMin && parsed.BlockingMin == job.BlockingMin,
        "jaotus JSON-ist: režiim weighted, kinnitamata, 4 lehte hinnang 3000×1500, ajad samad");
    Check(parsed.MachineLines.Select(l => l.Key).SequenceEqual(new[] { "cut", "sheet_cycle", "between_parts", "setup" })
          && parsed.HumanLines.Select(l => l.Key).SequenceEqual(HumanFactorActivities.Keys)
          && Math.Abs(parsed.HumanLines.Sum(l => l.Minutes) - job.HumanMin) < 1e-9 && Math.Abs(parsed.MachineLines.Sum(l => l.Minutes) - job.MachineMin) < 1e-9,
        "jaotus JSON-ist: masina read cut/sheet_cycle/between_parts/setup ja 10 tegevust Jüri järjekorras, summad klapivad");
    Check(json.Contains("\"machine_lines\"") && json.Contains("\"human_lines\"") && json.Contains("\"sheet_search\"") && json.Contains("Lehe otsimine laost")
          && !json.Contains("\\u00f5"),
        "JSON: snake_case võtmed, eesti tähed tähtedena");
    Check(QuoteTimeBreakdown.Parse("") == null && QuoteTimeBreakdown.Parse("{ vigane") == null && QuoteTimeBreakdown.Parse(null) == null,
        "jaotus: tühi või vigane JSON → null (vana rida ei viska)");
    string describe = parsed.Describe();
    Check(describe.Contains("Puhas lõikeaeg: 10 min") && describe.Contains("Lehe peale panemine: 12 min") && describe.Contains("Läbilaskeaeg:")
          && describe.Contains("Lehe mahavõtmine: 0 min") && describe.Contains(HumanFactorModel.NotePickOnPallet),
        $"jaotuse vihje: read siltidega, lehe mahavõtt 0 koos pick_on_pallet märkusega ({describe.Replace("\n", " | ")})");
    var legacyFacade = QuoteTimeBreakdown.From(JobTime.Compute(t2, disc, null));
    Check(legacyFacade.Mode == JobTime.ModeLegacyFacade && legacyFacade.HumanLines.Count == 2 && !legacyFacade.Confirmed,
        "human_factor.json laadimata: jaotus režiimiga legacy_facade ja kahe legacy-reaga (2.7.15)");

    // ── (e) kiri p 1.1: mitme partiiga pakkumine – read kõigist partiidest, summad, ajad, märkused, avamise rühmad, DXF-i failinimi ──
    QuoteRowRecord BatchRow(string name, int batch, string machine, string material, double thickness, int qty, double price, double cut, double kg)
        => new() { Name = name, Thickness = thickness, Quantity = qty, MaterialKey = material, TotalPrice = price, CutTimeMin = cut, WeightKg = kg,
                   Batch = batch, MachineId = machine, CutGas = batch == 2 ? "O2" : null, WorkPlanName = "1.1. PLAN" + batch,
                   BatchMaterialKey = material, BatchThicknessMm = thickness };
    QuoteTimeBreakdown BatchTime(double machine, double human, string format) => new()
    {
        Mode = "weighted", Confirmed = true, SheetsCount = 2, SheetFormat = format, MachineMin = machine, HumanMin = human,
        PersonMin = human, BlockingMin = 1, TotalMin = machine + human, ThroughputMin = machine + human,
        MachineLines = { new QuoteTimeLine("cut", "Puhas lõikeaeg", 0, "", machine - 1, ""), new QuoteTimeLine("setup", "Seadistus", 1, "tk", 1, "") },
        HumanLines = { new QuoteTimeLine("sheet_search", "Lehe otsimine laost", 2, "lehte", human, "") },
    };
    var batchParts = new List<QuoteBatchPart>
    {
        new(1, "Partii 1 · 6 mm S355 · Star 12", "star12", "must_teras__s355__6",
            new[] { BatchRow("A", 1, "star12", "must_teras__s355__6", 6, 10, 100, 1.5, 2), BatchRow("B", 1, "star12", "must_teras__s355__6", 6, 2, 20.5, 0.5, 1) },
            BatchTime(20, 5, "3000×1500"), "2.7.16"),
        new(2, "Partii 2 · 15 mm S355 · Gaas", "gaas", "must_teras__s355__15",
            new[] { BatchRow("C", 2, "gaas", "must_teras__s355__15", 15, 4, 300, 3, 20) }, BatchTime(30, 7, "2500×1250"), "2.7.15"),
        new(3, "Partii 3 · paksus?", "", "", Array.Empty<QuoteRowRecord>(), null, ""),
    };
    var batchQuote = new QuoteRecord { QuoteNumber = "FSC-261027-1200", ClientName = "Partiiklient", Status = "draft" };
    QuoteBatches.Apply(batchQuote, batchParts);
    Check(batchQuote.Rows.Select(r => r.Name).SequenceEqual(new[] { "A", "B", "C" }) && Math.Abs(batchQuote.TotalEur - 420.5) < 1e-9
          && Math.Abs(batchQuote.TotalKg - (20 + 2 + 80)) < 1e-9 && Math.Abs(batchQuote.TotalMin - (15 + 1 + 12)) < 1e-9,
        "p 1.1: pakkumises kõigi partiide read, summad üle partiide (tühi partii välja)");
    Check(batchQuote.MachineId == "star12" && batchQuote.MaterialKey == "must_teras__s355__6" && batchQuote.CutTimeModel == "2.7.16/2.7.15",
        "p 1.1: masin ja materjal esimese partii omad (kehtiv id), mudelid mõlemad");
    Check(batchQuote.Notes.StartsWith("Partiid (2):") && batchQuote.Notes.Contains("Partii 2 · 15 mm S355 · Gaas · 1 det.")
          && batchQuote.Notes.Contains("2 det.") && !batchQuote.Notes.Contains("Partii 3"),
        $"p 1.1: märkustes partiide loend ({batchQuote.Notes.Replace("\n", " | ")})");
    var mergedTime = QuoteTimeBreakdown.Parse(batchQuote.TimeBreakdownJson)!;
    Check(batchQuote.MachineMin == 50 && batchQuote.HumanMin == 12 && batchQuote.JobMin == 62 && mergedTime.SheetsCount == 4
          && mergedTime.MachineLines.Select(l => l.Key).SequenceEqual(new[] { "cut", "setup" }) && mergedTime.MachineLines[1].Minutes == 2
          && mergedTime.MachineLines[1].Units == 2 && mergedTime.HumanLines.Single().Minutes == 12 && mergedTime.SheetFormat == "3000×1500, 2500×1250"
          && mergedTime.Mode == "weighted" && mergedTime.Confirmed,
        "p 1.1: ajad ja jaotus partiide summa (read võtme järgi)");
    var noTimeQuote = new QuoteRecord();
    QuoteBatches.Apply(noTimeQuote, new[] { batchParts[0], batchParts[1] with { Time = null } });
    Check(noTimeQuote.MachineMin == null && noTimeQuote.JobMin == null && noTimeQuote.TimeBreakdownJson == "" && Math.Abs(noTimeQuote.TotalEur - 420.5) < 1e-9,
        "p 1.1: ühel partiil aeg puudub → aegu ei summeerita (null), hind siiski");
    string singleJson = JsonSerializer.Serialize(new QuoteRowRecord { Name = "Ü", Quantity = 1 });
    Check(!singleJson.Contains("Batch") && !singleJson.Contains("\"MachineId\"") && !singleJson.Contains("CutGas") && !singleJson.Contains("WorkPlanName"),
        "p 1.1: ühe partiiga rida – rows_json ilma partii väljadeta (nagu varem)");
    Check(!QuoteBatches.IsMultiBatch(batchParts[0].Rows) && QuoteBatches.IsMultiBatch(batchQuote.Rows)
          && !QuoteBatches.IsMultiBatch(new[] { new QuoteRowRecord(), new QuoteRowRecord() }),
        "p 1.1: mitme partiiga pakkumise tuvastus (vana pakkumine = üks partii)");
    var restoreGroups = QuoteBatches.GroupForRestore(new[] { new QuoteRowRecord { Name = "X", MaterialKey = "x" } }.Concat(batchQuote.Rows));
    Check(restoreGroups.Select(g => g.Batch).SequenceEqual(new[] { 1, 2, 0 }) && restoreGroups[0].Rows.Count == 2 && restoreGroups[0].MachineId == "star12"
          && restoreGroups[0].ThicknessMm == 6 && restoreGroups[0].CutGas == "" && restoreGroups[0].WorkPlanName == "1.1. PLAN1"
          && restoreGroups[1].MaterialKey == "must_teras__s355__15" && restoreGroups[1].CutGas == "O2" && restoreGroups[2].MaterialKey == "x"
          && restoreGroups[2].ThicknessMm == null,
        "p 1.1: avamise rühmad partii järjekorras, valikud esimeselt realt, partiita read viimasena");
    Check(ExportFileNames.BatchFileName("nesting_x", 2, "Partii 2 · 15 mm S355 J2 · Gaas", "dxf") == "nesting_x_P2_15_mm_S355_J2_Gaas.dxf"
          && ExportFileNames.BatchFileName("nesting_x", 1, "Partii 1", ".dxf") == "nesting_x_P1.dxf"
          && ExportFileNames.BatchFileName("n", 3, "Batch 3 · 1,5 mm AW/5754 · Fiber", "dxf") == "n_P3_1,5_mm_AW_5754_Fiber.dxf",
        "p 1.1: DXF partii failinimi");
    var roundTrip = JsonSerializer.Deserialize<List<QuoteRowRecord>>(JsonSerializer.Serialize(batchQuote.Rows))!;
    Check(roundTrip.Count == 3 && roundTrip[2].Batch == 2 && roundTrip[2].MachineId == "gaas" && roundTrip[2].CutGas == "O2"
          && roundTrip[0].BatchThicknessMm == 6 && roundTrip[0].CutGas == null && QuoteBatches.IsMultiBatch(roundTrip),
        "p 1.1: rows_json edasi-tagasi säilitab partii väljad");
    // 2.7.33: pakkumine avaneb samade torgete ja kontuuridega (enne jäi alles ainult ristkülik ühe torkega ja hind tuli väiksem).
    static List<FinestSteelCalculator.Core.Models.Point2D> Ring(double x, double y, double r, int n)
        => Enumerable.Range(0, n).Select(i => new FinestSteelCalculator.Core.Models.Point2D(x + r * Math.Cos(2 * Math.PI * i / n), y + r * Math.Sin(2 * Math.PI * i / n))).ToList();
    var plate = new FinestSteelCalculator.App.Wpf.Models.ProjectRow
    {
        Id = "p1", Name = "Plaat", Width = 300, Height = 200, Thickness = 3, Quantity = 2, Perimeter = 3513.3, PierceCount = 101, OpsPrice = 4.5, Mirrorable = true, AllowedAngles = "0;90",
        Outlines = Enumerable.Range(0, 100).Select(i => Ring(20 + 25 * (i % 10), 20 + 15 * (i / 10), 4, 36)).ToList()
    };
    string packed = QuotePart.Pack(plate)!;
    var plateRow = JsonSerializer.Deserialize<QuoteRowRecord>(JsonSerializer.Serialize(new QuoteRowRecord { Name = "Plaat", Part = packed }))!;
    var opened = QuotePart.Unpack(plateRow.Part);
    Check(opened != null && opened.PierceCount == 101 && opened.Outlines.Count == 100 && opened.Outlines[7][3] == plate.Outlines[7][3] && opened.OpsPrice == 4.5
          && opened.Mirrorable && opened.AllowedAngles == "0;90" && opened.Quantity == 2, $"pakkumise rida hoiab detaili tervikuna ({packed.Length} märki)");
    plate.PierceCount = 20001;
    plate.Outlines = Enumerable.Range(0, 20000).Select(i => Ring(i * 7.13, i * 3.77 % 1000, 3 + i % 7 * 0.31, 24)).ToList();
    string big = QuotePart.Pack(plate)!;
    var bigOpened = QuotePart.Unpack(big);
    Check(big.Length <= 300_000 && bigOpened != null && bigOpened.PierceCount == 20001 && bigOpened.Outlines.Count == 0 && bigOpened.Perimeter == plate.Perimeter,
        $"väga suure detaili kontuurid jäävad pakkumisest välja, torgete arv ja lõikepikkus jäävad ({big.Length} märki)");
    Check(QuotePart.Unpack(null) == null && QuotePart.Unpack("xx") == null && !singleJson.Contains("Part"), "vana pakkumise rida: detaili ei ole, viga ei teki");
    int batchId = freshRepo.Save(batchQuote);
    var batchLoaded = freshRepo.LoadAll().Single(q => q.QuoteId == batchId);
    Check(batchLoaded.Rows.Count == 3 && QuoteBatches.IsMultiBatch(batchLoaded.Rows) && batchLoaded.JobMin == 62 && batchLoaded.Notes == batchQuote.Notes
          && Math.Abs(batchLoaded.TotalEur - 420.5) < 1e-9 && batchLoaded.Rows[2].MachineId == "gaas",
        "p 1.1: mitme partiiga pakkumine salvestub ja loetakse andmebaasist tagasi");
}
finally
{
    SqliteConnection.ClearAllPools();
    try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
}

Console.WriteLine($"Quote.History: {passed} checks passed.");

static List<string> Columns(string db)
{
    using var conn = new SqliteConnection($"Data Source={db}");
    conn.Open();
    return SqliteBootstrap.QuoteColumns(conn).ToList();
}

static Dictionary<string, string> ColumnTypes(string db)
{
    using var conn = new SqliteConnection($"Data Source={db}");
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "PRAGMA table_info(quotes);";
    using var reader = cmd.ExecuteReader();
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    while (reader.Read()) result[reader.GetString(reader.GetOrdinal("name"))] = reader.GetString(reader.GetOrdinal("type"));
    return result;
}

static string TableInfo(string db)
{
    using var conn = new SqliteConnection($"Data Source={db}");
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "PRAGMA table_info(quotes);";
    using var reader = cmd.ExecuteReader();
    var sb = new StringBuilder();
    while (reader.Read())
    {
        for (int i = 0; i < reader.FieldCount; i++) sb.Append(reader.IsDBNull(i) ? "null" : reader.GetValue(i).ToString()).Append('|');
        sb.Append('\n');
    }
    return sb.ToString();
}

static long SchemaVersion(string db)
{
    using var conn = new SqliteConnection($"Data Source={db}");
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "PRAGMA schema_version;";
    return (long)cmd.ExecuteScalar()!;
}

static bool TableExists(string db, string table)
{
    using var conn = new SqliteConnection($"Data Source={db}");
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$n;";
    cmd.Parameters.AddWithValue("$n", table);
    return (long)cmd.ExecuteScalar()! == 1;
}
