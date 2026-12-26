// Monitor ERP "Table p. 1" eksport: dotnet run -c Release --project tests/Monitor.Export
// Sünteetiline töö (3 detaili, üks aukudega, kogused 5/3/1, kaks lehte, üks RepeatCount 2) kirjutatakse ajutisse
// faili ja loetakse ClosedXML-iga tagasi; iga reegel TruTopsi näidisfaili järgi kontrollitakse lahtri kaupa.
using ClosedXML.Excel;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using System.Globalization;
using System.Text;
using System.Text.Json;

// Testarvuti kasutajaprofiili server.json ei tohi teste serverirežiimi lülitada: olematu tee = kohalik režiim.
Environment.SetEnvironmentVariable("CALCULAATOR_SERVER_JSON", System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"calculaator-test-{Guid.NewGuid():N}", "server.json"));
Console.OutputEncoding = Encoding.UTF8;
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

// Kogu test jookseb eesti lokaadis (koma kümnendmärgina): väljund ei tohi sellest sõltuda.
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("et-EE");

var mat = new MaterialConfig { Key = "alumiinium__id55__2__20_aw5754_h22", Name = "2,0 AW5754 H22", Group = "alumiinium",
    Mark = "AW5754 H22", ThicknessMm = 2.0, Density = 2.7 };
var materials = new List<MaterialConfig> { mat };
var star = new MachineConfig { Id = "star12", Name = "Star 12" }; // monitor_code tühi → nimest STAR12

Part MakePart(string id, string name, double w, double h, int qty, double cutMin, double kg, string status, bool hole = false)
{
    var p = new Part { Id = id, Name = name, WidthMm = w, HeightMm = h, ThicknessMm = 2.0, Quantity = qty,
        MaterialKey = mat.Key, CutTimeMin = cutMin, WeightKg = kg, CutTimeStatus = status,
        UnitPrice = 99.99, TotalPrice = 99.99 * qty, // hind EI TOHI faili jõuda
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } } };
    if (hole) { p.Outlines.Add(new() { new(20, 20), new(60, 20), new(60, 60), new(20, 60) }); p.PierceCount = 2; }
    return p;
}
var a = MakePart("a1", "MF01051911", 257.69, 200, 5, 0.15, 0.233, "kalibreeritud");
var b = MakePart("b2", "SDU0042173", 560, 312, 3, 0.5, 0.938, "kalibreerimata", hole: true);
var c = MakePart("c3", "MF01016915", 2620, 350, 1, 1.25, 4.949, "kalibreeritud");

// Nesting teeb iga eksemplari kohta ühe PlacedPart'i (Quantity = 1 kloon); leht 1 lõigatakse 2×.
PlacedPart Place(Part p, double x, double y) => new() { Part = new Part { Id = p.Id, Name = p.Name, WidthMm = p.WidthMm, HeightMm = p.HeightMm,
    ThicknessMm = p.ThicknessMm, Quantity = 1, MaterialKey = p.MaterialKey, CutTimeMin = p.CutTimeMin, CutTimeStatus = p.CutTimeStatus,
    WeightKg = p.WeightKg, UnitPrice = p.UnitPrice, Outlines = p.Outlines }, X = x, Y = y, Width = p.WidthMm, Height = p.HeightMm };
var sheet1 = new NestSheet { Index = 0, Width = 3000, Height = 1500, RepeatCount = 2, SheetName = "3000×1500",
    PlacedParts = new() { Place(a, 0, 0), Place(a, 300, 0), Place(b, 0, 300) } };          // A×2, B×1  → ×2 = A 4, B 2
var sheet2 = new NestSheet { Index = 1, Width = 3000, Height = 1500, RepeatCount = 1, SheetName = "3000×1500",
    PlacedParts = new() { Place(a, 0, 0), Place(b, 300, 0), Place(c, 0, 400) } };          // A 1, B 1, C 1 → kokku A 5, B 3, C 1
var sheets = new List<NestSheet> { sheet1, sheet2 };
// Kalkulatsiooni read nii, nagu NestingXlsxExportService.Prepare need annab (CalcRowItem.ToPart): Id, kogus, aeg, olek, kaal.
Part CalcRow(Part p, int qty) => new() { Id = p.Id, Name = p.Name, Quantity = qty, MaterialKey = p.MaterialKey, ThicknessMm = p.ThicknessMm,
    CutTimeMin = p.CutTimeMin, CutTimeStatus = p.CutTimeStatus, WeightKg = p.WeightKg, UnitPrice = p.UnitPrice };
var expected = new List<Part> { CalcRow(a, 5), CalcRow(b, 3), CalcRow(c, 1) };

string tmp = Path.Combine(Path.GetTempPath(), $"monitor-export-{Guid.NewGuid():N}.xlsx");
try
{
    // ── Nesting eksport: täielik nest ────────────────────────────────────────────
    var job = MonitorSheetWriter.FromNest(sheets, expected, materials, star, " Test OÜ ");
    Check(!job.IsPartial, "täielik nest ei ole osaline");
    Check(job.Parts.Count == 3 && job.Parts.Select(p => p.Quantity).SequenceEqual(new[] { 5, 3, 1 }), "nesti kogus = PlacedParts × RepeatCount (5/3/1), esinemise järjekorras");
    Check(job.Warnings.Count == 1 && job.Warnings[0] == "1 detaili lõikeaeg on kalibreerimata (masin Star 12)", "kalibreerimata lõikeaja hoiatus: " + string.Join(" | ", job.Warnings));

    MonitorSheetResult result;
    using (var wb = new XLWorkbook())
    {
        result = MonitorSheetWriter.Write(wb, job);
        wb.SaveAs(tmp);
    }
    Check(result.RowCount == 3 + 3 * 3 && result.SheetRowCount == 3 && result.PartCount == 3, $"ridu = füüsilised lehed (3) + 3 × unikaalsed detailid (3): {result.RowCount}");
    Check(!result.IsPartial && result.Warnings.SequenceEqual(job.Warnings), "tulemus kannab töö hoiatused");

    using (var wb = new XLWorkbook(tmp))
    {
        Check(wb.Worksheets.Count == 1 && wb.Worksheets.First().Name == "Table p. 1", "ainult leht 'Table p. 1'");
        var ws = wb.Worksheet("Table p. 1");
        Check(ws.LastRowUsed()!.RowNumber() == 12 && ws.LastColumnUsed()!.ColumnNumber() == 9, "12 rida × 9 veergu, päiserida puudub");
        Check(ws.Column(1).Width == 20 && ws.Column(2).Width == 26 && ws.Column(5).Width == 20 && ws.Column(9).Width == 20, "veergude laiused A20 B26 E20 I20");

        string T(int r, int col)
        {
            var cell = ws.Cell(r, col);
            if (cell.DataType != XLDataType.Text) throw new Exception($"FAIL: {cell.Address} peab olema tekst, on {cell.DataType} ({cell.Value})");
            return cell.GetText();
        }
        bool Empty(int r, int col) => ws.Cell(r, col).IsEmpty();

        // 1) Part group: üks rida IGA füüsilise lehe kohta (2 + 1), C = 1,00. 2.7.37: B = praak % (TruTopsi „Waste”), mitte lehe kaal:
        //    detailid (2 × 0,233 + 0,938) × 2 + (0,233 + 0,938 + 4,949) = 8,928 kg, lehed 3 × 24,30 = 72,90 kg → 100 × (1 − 8,928 / 72,9) = 87,75.
        for (int r = 1; r <= 3; r++)
        {
            Check(T(r, 1) == "Part group : STAR12 / 2,0 AW5754 H22", $"rida {r}: A 'Part group : STAR12 / 2,0 AW5754 H22'");
            Check(T(r, 2) == "87,75", $"rida {r}: B '87,75' (praak %, koma; sama arv masina ja materjali igal real)");
            Check(T(r, 3) == "1,00", $"rida {r}: C '1,00'");
            Check(Enumerable.Range(4, 6).All(col => Empty(r, col)), $"rida {r}: D–I tühjad");
        }

        // 2) Detailid: 3 rida igaühe kohta, esinemise järjekorras A, B, C.
        void CheckPart(int first, Part p, int qty, string total, string perPiece, double kg)
        {
            string[] ops = { "10 / Operation: JOONEST", "20 / Operation: STAR12", "30 / Operation: KOMPL" };
            for (int i = 0; i < 3; i++)
            {
                int r = first + i;
                bool machineRow = i == 1;
                Check(T(r, 1) == p.Name && T(r, 9) == p.Name, $"rida {r}: A = I = '{p.Name}'");
                Check(T(r, 2) == ops[i], $"rida {r}: B '{ops[i]}'");
                Check(T(r, 3) == (machineRow ? total : "0,00"), $"rida {r}: C '{(machineRow ? total : "0,00")}' (aeg × kogus, koma)");
                Check(T(r, 4) == (machineRow ? perPiece : "0,00"), $"rida {r}: D '{(machineRow ? perPiece : "0,00")}' (tüki aeg, koma)");
                Check(T(r, 5) == "2,0 AW5754 H22", $"rida {r}: E '2,0 AW5754 H22'");
                var f = ws.Cell(r, 6);
                Check(f.DataType == XLDataType.Number && Math.Abs(f.GetDouble() - kg) < 1e-9, $"rida {r}: F = kaal {kg} arvuna (mitte hind {p.UnitPrice})");
                Check(f.Style.NumberFormat.Format == "0.00", $"rida {r}: F vorming 0.00");
                Check(T(r, 7) == qty.ToString(CultureInfo.InvariantCulture), $"rida {r}: G '{qty}' = kogus tekstina");
                Check(T(r, 8) == "Test OÜ", $"rida {r}: H 'Test OÜ' (seadetest, trimmitud)");
            }
        }
        CheckPart(4, a, 5, "0,75", "0,15", 0.23);
        CheckPart(7, b, 3, "1,50", "0,50", 0.94);
        CheckPart(10, c, 1, "1,25", "1,25", 4.95);

        // C = D × kogus igal masinareal, arvutatuna komatekstist.
        foreach (int r in new[] { 5, 8, 11 })
        {
            double cVal = double.Parse(T(r, 3).Replace(',', '.'), CultureInfo.InvariantCulture);
            double dVal = double.Parse(T(r, 4).Replace(',', '.'), CultureInfo.InvariantCulture);
            int qty = int.Parse(T(r, 7), CultureInfo.InvariantCulture);
            Check(Math.Abs(cVal - dVal * qty) < 1e-9, $"rida {r}: C = D × {qty}");
        }
        // Tekstiarvud (B lehtede real, C, D, G) on kõik komaga.
        Check(!ws.CellsUsed().Any(x => x.DataType == XLDataType.Text && x.Address.ColumnNumber is 2 or 3 or 4 or 7 && x.GetText().Contains('.')),
            "ükski tekstiarv ei kasuta punkti");
    }

    // ── 2.7.37 (Jüri 26.12, TruTopsi näidis ja aken): veerg B on praak % kuluva materjali suhtes – jäägi äralõige (job.Trim) MUUDAB seda ─────
    string ScrapColumn(FinestSteelCalculator.Core.Geometry.TrimMode? mode)
    {
        var trimJob = MonitorSheetWriter.FromNest(sheets, expected, materials, star, "");
        trimJob.Trim = mode is { } m ? new FinestSteelCalculator.Core.Geometry.NestTrimRule(m, 10) : null;
        using var wb = new XLWorkbook();
        MonitorSheetWriter.Write(wb, trimJob);
        var ws = wb.Worksheet("Table p. 1");
        return string.Join(" ", Enumerable.Range(1, 3).Select(r => ws.Cell(r, 2).GetText()));
    }
    using (var noteBook = new XLWorkbook())
    {
        var noteResult = MonitorSheetWriter.Write(noteBook, MonitorSheetWriter.FromNest(sheets, expected, materials, star, ""));
        Check(noteResult.ScrapNotes.Count == 1 && noteResult.ScrapNotes[0].Contains("87,8") == false && noteResult.ScrapNotes[0].Contains("praak on 87.8 %") && !noteResult.Warnings.Any(w => w.Contains("praak on")),
            $"üle 60 % praak tuleb kirjutaja tulemuses eraldi märkusena (ScrapNotes), mida eksport näitab koos hoiatustega ({string.Join(" | ", noteResult.ScrapNotes)})");
    }
    Check(ScrapColumn(FinestSteelCalculator.Core.Geometry.TrimMode.NoRemainder) == "87,75 87,75 87,75" && ScrapColumn(null) == "87,75 87,75 87,75",
        "jääki ei eraldata või reeglita: veerg B = praak täislehe suhtes 87,75");
    string twoCutsColumn = ScrapColumn(FinestSteelCalculator.Core.Geometry.TrimMode.TwoCommonCuts), oneCutColumn = ScrapColumn(FinestSteelCalculator.Core.Geometry.TrimMode.OneCommonCut);
    double Value(string column) => double.Parse(column.Split(' ')[0].Replace(',', '.'), CultureInfo.InvariantCulture);
    Check(twoCutsColumn.Split(' ').Distinct().Count() == 1 && oneCutColumn.Split(' ').Distinct().Count() == 1 && Value(twoCutsColumn) < Value(oneCutColumn) && Value(oneCutColumn) < 87.75,
        $"jäägi äralõige: veerg B = praak kuluva osa suhtes – kaks lõiget {Value(twoCutsColumn)} < üks lõige {Value(oneCutColumn)} < täisleht 87,75 (lattu tagasi minev jääk ei ole kulu)");

    // ── Osaline nest: kogus erineb kalkulatsioonist, eemaldatud detail ────────────
    var expectedPartial = new List<Part> { expected[0], CalcRow(b, 4), expected[2], new() { Id = "d4", Name = "EEMALDATUD", Quantity = 2 } };
    var partial = MonitorSheetWriter.FromNest(sheets, expectedPartial, materials, star, "");
    Check(partial.IsPartial, "kogus 3 ≠ 4 ja puuduv detail → osaline");
    Check(partial.PartialMessage.Contains("OSALINE") && partial.PartialMessage.Contains("SDU0042173 (nestis 3, kalkulatsioonis 4)")
          && partial.PartialMessage.Contains("EEMALDATUD (nestis 0, kalkulatsioonis 2)"), "osalise nesti sõnum: " + partial.PartialMessage);
    Check(partial.Warnings[0] == partial.PartialMessage && partial.Warnings.Count == 2, "osalise nesti hoiatus on esimene, kalibreerimata teine");
    using (var wb = new XLWorkbook())
    {
        var r2 = MonitorSheetWriter.Write(wb, partial);
        Check(r2.IsPartial && r2.Warnings[0].Contains("OSALINE"), "kirjutamise tulemus ütleb OSALINE");
        Check(wb.Worksheet("Table p. 1").Cell(8, 7).GetText() == "3", "osaline eksport kirjutab nesti koguse (3), mitte kalkulatsiooni oma");
    }
    var extra = MonitorSheetWriter.FromNest(sheets, new[] { expected[0] }, materials, star, "");
    Check(extra.IsPartial && extra.PartialMessage.Contains("SDU0042173 (nestis 3, kalkulatsioonis 0)") && extra.PartialMessage.Contains("MF01016915 (nestis 1, kalkulatsioonis 0)"),
        "nestis detail, mida kalkulatsioonis pole → osaline: " + extra.PartialMessage);
    Check(!MonitorSheetWriter.FromNest(sheets, null, materials, star, "").IsPartial, "ilma oodatavate kogusteta ei ole midagi võrrelda");
    var noParts = MonitorSheetWriter.FromNest(new List<NestSheet>(), expected, materials, star, "");
    Check(noParts.IsPartial && noParts.Parts.Count == 0, "tühi nest oodatavate detailidega on osaline");

    // ── Nesti koopia on vana (masin vahetatud pärast nestimist) või projektifailist ilma kaaluta: aeg/olek/kaal
    //    tulevad Kalkulatsiooni realt; detail, mida kalkulatsioonis pole, jääb nesti väärtustega ────────────────
    PlacedPart Stale(Part p, double x, double y) { var pp = Place(p, x, y); pp.Part.CutTimeMin = 9.99; pp.Part.CutTimeStatus = ""; pp.Part.WeightKg = 0; return pp; }
    var orphan = MakePart("o9", "ORB", 100, 100, 1, 0.33, 0.44, "kalibreerimata");
    var staleSheets = new List<NestSheet> { new() { Width = 3000, Height = 1500, PlacedParts = new() { Stale(a, 0, 0), Stale(b, 400, 0), Place(orphan, 0, 500) } } };
    var refreshed = MonitorSheetWriter.FromNest(staleSheets, new[] { CalcRow(a, 1), CalcRow(b, 1) }, materials, star, "");
    var la = refreshed.Parts.First(p => p.Id == "a1"); var lb = refreshed.Parts.First(p => p.Id == "b2"); var lo = refreshed.Parts.First(p => p.Id == "o9");
    Check(la.CutTimeMin == 0.15 && la.CutTimeStatus == "kalibreeritud" && la.WeightKg == 0.233 && lb.CutTimeMin == 0.5 && lb.CutTimeStatus == "kalibreerimata" && lb.WeightKg == 0.938,
        "nesti aeg 9,99 / kaal 0 asendatakse kalkulatsiooni rea aja, oleku ja kaaluga");
    Check(lo.CutTimeMin == 0.33 && lo.CutTimeStatus == "kalibreerimata" && lo.WeightKg == 0.44, "kalkulatsioonist puuduv detail jääb nesti väärtustega");
    Check(refreshed.IsPartial && refreshed.Warnings.Any(w => w == "2 detaili lõikeaeg on kalibreerimata (masin Star 12)") && !refreshed.Warnings.Any(w => w.Contains("0,00")),
        "hoiatused arvestavad värskendatud väärtusi: " + string.Join(" | ", refreshed.Warnings));

    // ── Kalkulatsiooni lehe eksport: kogus = rea kogus, lehed ainult nestist, mis kuulub ridade juurde ──
    var calc = MonitorSheetWriter.FromParts(new[] { a, b, c }, sheets, materials, star, "X");
    Check(calc.Parts.Select(p => p.Quantity).SequenceEqual(new[] { 5, 3, 1 }) && calc.Sheets.Count == 2, "kalkulatsiooni eksport: kogus = rea kogus, mõlemad lehed kaasas");
    using (var wb = new XLWorkbook())
    {
        var r3 = MonitorSheetWriter.Write(wb, calc);
        Check(r3.RowCount == 12 && r3.SheetRowCount == 3, "kalkulatsiooni eksport: samad 12 rida");
    }
    var foreignSheet = new NestSheet { Width = 3000, Height = 1500, PlacedParts = new() { Place(MakePart("z9", "VÕÕRAS", 100, 100, 1, 0.1, 0.1, "kalibreeritud"), 0, 0) } };
    var calc2 = MonitorSheetWriter.FromParts(new[] { a }, new List<NestSheet> { sheet2, foreignSheet }, materials, star, "");
    Check(calc2.Sheets.Count == 0 && calc2.Warnings.Any(w => w.StartsWith("2 nesti lehte jäeti välja")), "võõraste detailidega lehed jäetakse hoiatusega välja: " + string.Join(" | ", calc2.Warnings));
    var calcNoNest = MonitorSheetWriter.FromParts(new[] { a, c }, null, materials, star, "");
    using (var wb = new XLWorkbook())
    {
        var r4 = MonitorSheetWriter.Write(wb, calcNoNest);
        Check(r4.RowCount == 6 && r4.SheetRowCount == 0 && wb.Worksheet("Table p. 1").Cell(1, 2).GetText() == "10 / Operation: JOONEST", "ilma nestita: ainult detailiread");
    }
    Check(!calc.IsPartial && !calcNoNest.IsPartial, "kalkulatsiooni eksport: täielik nest või nesti puudumine ei ole osaline");

    // ── Kalkulatsiooni eksport osalise nestiga: lehed nestist (3), kogus realt → vastuolu, hoiatus OSALINE ────
    var calcPartial = MonitorSheetWriter.FromParts(new[] { a, CalcRow(b, 4), c, new Part { Id = "d4", Name = "UUS", Quantity = 2, MaterialKey = mat.Key, ThicknessMm = 2, CutTimeMin = 0.1, CutTimeStatus = "kalibreeritud" } },
        sheets, materials, star, "");
    Check(calcPartial.IsPartial && calcPartial.Sheets.Count == 2, "rea kogus 4 ≠ nestis 3 ja nestimata rida → osaline, lehed jäävad");
    Check(calcPartial.PartialMessage == "Nesting on OSALINE: 2 detaili kogus erineb kalkulatsioonist: SDU0042173 (nestis 3, kalkulatsioonis 4); UUS (nestis 0, kalkulatsioonis 2). Eksporditakse kalkulatsiooni kogused.",
        "kalkulatsiooni ekspordi osalise nesti sõnum: " + calcPartial.PartialMessage);
    Check(calcPartial.Warnings[0] == calcPartial.PartialMessage && calcPartial.Warnings.Count == 2, "osalise nesti hoiatus esimene, kalibreerimata teine: " + string.Join(" | ", calcPartial.Warnings));
    using (var wb = new XLWorkbook())
    {
        var r5 = MonitorSheetWriter.Write(wb, calcPartial);
        var ws = wb.Worksheet("Table p. 1");
        Check(r5.IsPartial && r5.SheetRowCount == 3 && r5.PartCount == 4 && ws.Cell(8, 7).GetText() == "4" && ws.Cell(8, 3).GetText() == "2,00",
            "kalkulatsiooni eksport kirjutab rea koguse (4) ja C = D × 4, lehed nestist (3)");
    }
    // Leht, millel on nii kalkulatsiooni detail (C) kui võõras, jäetakse välja — C ei loe siis nesti kogusesse.
    var mixedSheet = new NestSheet { Width = 3000, Height = 1500, PlacedParts = new() { Place(c, 0, 0), Place(MakePart("z9", "VÕÕRAS", 100, 100, 1, 0.1, 0.1, "kalibreeritud"), 0, 400) } };
    var calcMixed = MonitorSheetWriter.FromParts(new[] { a, b, c }, new List<NestSheet> { sheet1, mixedSheet }, materials, star, "");
    Check(calcMixed.IsPartial && calcMixed.Sheets.Count == 1 && calcMixed.Warnings.Count == 3
          && calcMixed.PartialMessage.Contains("MF01051911 (nestis 4, kalkulatsioonis 5)") && calcMixed.PartialMessage.Contains("MF01016915 (nestis 0, kalkulatsioonis 1)"),
        "välja jäetud lehe detailid ei loe nesti kogusesse → osaline + võõra lehe hoiatus: " + string.Join(" | ", calcMixed.Warnings));

    // ── Masina kood ──────────────────────────────────────────────────────────────
    Check(MachineConfig.DefaultMonitorCode("Star 12") == "STAR12" && MachineConfig.DefaultMonitorCode("Fiber-1") == "FIBER1"
          && MachineConfig.DefaultMonitorCode("24kW Laser 1") == "24KWLASER1" && MachineConfig.DefaultMonitorCode("") == "",
        "vaikekood: suurtähed ilma tühikute ja sidekriipsudeta (STAR12, FIBER1, 24KWLASER1)");
    var laser = new MachineConfig { Id = "laser1", Name = "24kW Laser 1", MonitorCode = " LASER1 " };
    Check(laser.MonitorCodeOrDefault == "LASER1", "seadistatud kood võidab vaikekoodi (trimmitult)");
    var explicitJob = MonitorSheetWriter.FromNest(sheets, expected, materials, laser, "");
    using (var wb = new XLWorkbook())
    {
        MonitorSheetWriter.Write(wb, explicitJob);
        var ws = wb.Worksheet("Table p. 1");
        Check(ws.Cell(1, 1).GetText() == "Part group : LASER1 / 2,0 AW5754 H22" && ws.Cell(5, 2).GetText() == "20 / Operation: LASER1", "kood jõuab Part group ja operatsiooniridadele");
    }
    var noMachine = MonitorSheetWriter.FromNest(sheets, expected, materials, null, "");
    Check(noMachine.MachineCode == "" && noMachine.Warnings.Any(w => w.StartsWith("Masin on valimata")), "masin valimata → hoiatus, mitte vaikne eksport");

    // ── Puuduv aeg, tundmatu materjal, paksuse vorming ───────────────────────────
    var noTime = MakePart("n0", "AJATA", 100, 100, 2, 0, 0.5, "");
    var noTimeJob = MonitorSheetWriter.FromParts(new[] { noTime }, null, materials, star, "");
    Check(noTimeJob.Warnings.Any(w => w.StartsWith("1 detaili lõikeaeg on 0,00")), "arvutamata lõikeaeg → hoiatus: " + string.Join(" | ", noTimeJob.Warnings));
    var unknownMat = MakePart("u0", "TUNDMATU", 100, 100, 1, 0.2, 0.5, "kalibreeritud"); unknownMat.MaterialKey = "pole_olemas"; unknownMat.ThicknessMm = 3;
    var unknownJob = MonitorSheetWriter.FromParts(new[] { unknownMat }, null, materials, star, "");
    Check(unknownJob.Warnings.Any(w => w.Contains("pole_olemas")), "tundmatu materjal → hoiatus");
    using (var wb = new XLWorkbook())
    {
        MonitorSheetWriter.Write(wb, unknownJob);
        Check(wb.Worksheet("Table p. 1").Cell(1, 5).GetText() == "3,0 mm", "tundmatu materjal: E '3,0 mm'");
    }
    string Spec(double thickness, string mark) => MonitorSheetWriter.MaterialSpec(new MaterialConfig { ThicknessMm = thickness, Mark = mark }, 0);
    Check(Spec(2.0, "AW5754 H22") == "2,0 AW5754 H22" && Spec(1.5, "S355") == "1,5 S355" && Spec(10, "DD11") == "10,0 DD11",
        "E paksus vähemalt ühe kohaga + mark ('2,0' nagu TruTopsi näidises, '10,0')");
    Check(Spec(1.25, "AW5754 H22") == "1,25 AW5754 H22" && Spec(0.75, "DC01") == "0,75 DC01" && Spec(0.125, "X") == "0,125 X",
        "E paksust ei ümardata: '1,25', '0,75' (mitte '1,3', '0,8')");
    Check(MonitorSheetWriter.MaterialSpec(null, 1.25) == "1,25 mm", "tundmatu materjal: ka detaili paksus ümardamata");
    Check(MonitorSheetWriter.Num(0.154) == "0,15" && MonitorSheetWriter.Num(0.154 * 5) == "0,77" && MonitorSheetWriter.Num(24.3) == "24,30", "tekstiarv: 2 kohta, koma");

    // ── LTT lõikeaeg: Monitori jaoks kalibreeritud; „LTT, torge puudub” hoiatab torkeajast, mitte „kalibreerimata” ──
    Check(CutTimeStatuses.IsCalibrated(CutTimeStatuses.Calibrated) && CutTimeStatuses.IsCalibrated(CutTimeStatuses.Ltt)
          && !CutTimeStatuses.IsCalibrated(CutTimeStatuses.Uncalibrated) && !CutTimeStatuses.IsCalibrated(CutTimeStatuses.LttPierceMissing)
          && !CutTimeStatuses.IsCalibrated("") && !CutTimeStatuses.IsCalibrated(null),
        "kalibreeritud olekud on „kalibreeritud” ja „LTT”; „kalibreerimata”, „LTT, torge puudub” ja tühi ei ole");
    Check(MonitorSheetWriter.UncalibratedStatus == "kalibreerimata" && MonitorSheetWriter.LttPierceMissingStatus == "LTT, torge puudub"
          && CutTimeStatuses.Ltt == "LTT" && CutTimeStatuses.Calibrated == "kalibreeritud",
        "kirjutaja olekud on samad tekstid, mida Kalkulatsiooni leht reale kirjutab");
    var lttPart = MakePart("l1", "LTTOSA", 120, 80, 2, 0.4, 0.5, CutTimeStatuses.Ltt);
    var lttJob = MonitorSheetWriter.FromParts(new[] { lttPart, a }, null, materials, star, "");
    Check(lttJob.Warnings.Count == 0, "LTT olekuga rida eksporditakse ilma hoiatuseta (ei „kalibreerimata” ega „0,00”): " + string.Join(" | ", lttJob.Warnings));
    using (var wb = new XLWorkbook())
    {
        var rl = MonitorSheetWriter.Write(wb, lttJob);
        var ws = wb.Worksheet("Table p. 1");
        Check(rl.Warnings.Count == 0 && ws.Cell(2, 4).GetText() == "0,40" && ws.Cell(2, 3).GetText() == "0,80",
            "LTT aeg jõuab veergudesse D/C nagu kalibreeritud aeg (0,40 × 2 = 0,80)");
    }
    var noPierce = MakePart("l2", "TORKETA", 100, 100, 1, 0.3, 0.5, CutTimeStatuses.LttPierceMissing);
    var noPierceJob = MonitorSheetWriter.FromParts(new[] { lttPart, noPierce }, null, materials, star, "");
    Check(noPierceJob.Warnings.Count == 1 && noPierceJob.Warnings[0].StartsWith("1 detaili") && noPierceJob.Warnings[0].Contains("torkeaeg")
          && noPierceJob.Warnings[0].Contains("masin Star 12") && !noPierceJob.Warnings[0].Contains("kalibreerimata"),
        "„LTT, torge puudub” → oma hoiatus torkeajast, mitte „kalibreerimata”: " + string.Join(" | ", noPierceJob.Warnings));
    using (var wb = new XLWorkbook())
    {
        var rn = MonitorSheetWriter.Write(wb, noPierceJob);
        Check(rn.Warnings.SequenceEqual(noPierceJob.Warnings) && wb.Worksheet("Table p. 1").Cell(5, 4).GetText() == "0,30",
            "torkeajata LTT aeg kirjutatakse siiski (D '0,30') ja hoiatus kandub tulemusse");
    }
    // Nesti ekspordil tuleb olek Kalkulatsiooni realt: nesti koopia „kalibreerimata” asendub rea LTT olekuga.
    var bLtt = new Part { Id = b.Id, Name = b.Name, Quantity = 1, MaterialKey = mat.Key, ThicknessMm = 2, CutTimeMin = 0.5, CutTimeStatus = CutTimeStatuses.Ltt, WeightKg = 0.938 };
    var lttNest = new List<NestSheet> { new() { Width = 3000, Height = 1500, PlacedParts = new() { Place(b, 0, 0), Place(noPierce, 600, 0) } } };
    var lttRefreshed = MonitorSheetWriter.FromNest(lttNest, new[] { bLtt, CalcRow(noPierce, 1) }, materials, star, "");
    Check(lttRefreshed.Parts.First(p => p.Id == "b2").CutTimeStatus == CutTimeStatuses.Ltt && !lttRefreshed.IsPartial
          && lttRefreshed.Warnings.Count == 1 && lttRefreshed.Warnings[0].Contains("torkeaeg"),
        "nesti eksport: kalkulatsiooni rea LTT olek asendab nesti koopia „kalibreerimata” oleku; ainult torkeaja hoiatus: " + string.Join(" | ", lttRefreshed.Warnings));
    // Mõlemad korraga: kalibreerimata hoiatus enne torkeaja hoiatust, kumbki loeb ainult oma read; LTT aeg 0,00 on ikka arvutamata.
    var lttZero = MakePart("l3", "LTTNULL", 50, 50, 1, 0, 0.1, CutTimeStatuses.Ltt);
    var mixedStatus = MonitorSheetWriter.FromParts(new[] { a, b, lttPart, noPierce, lttZero }, null, materials, star, "");
    Check(mixedStatus.Warnings.Count == 3 && mixedStatus.Warnings[0] == "1 detaili lõikeaeg on kalibreerimata (masin Star 12)"
          && mixedStatus.Warnings[1].StartsWith("1 detaili") && mixedStatus.Warnings[1].Contains("torkeaeg") && mixedStatus.Warnings[2].StartsWith("1 detaili lõikeaeg on 0,00"),
        "kalibreerimata (1), torkeajata LTT (1) ja 0,00 (1) loetakse eraldi: " + string.Join(" | ", mixedStatus.Warnings));

    // ── Lokaad: en-US annab sama faili kui et-EE ─────────────────────────────────
    string Dump(CultureInfo culture)
    {
        var prev = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            using var wb = new XLWorkbook();
            MonitorSheetWriter.Write(wb, MonitorSheetWriter.FromNest(sheets, expected, materials, star, "Firma"));
            var sb = new StringBuilder();
            foreach (var cell in wb.Worksheet("Table p. 1").CellsUsed())
                sb.Append(cell.Address).Append('=').Append(cell.DataType).Append(':').Append(cell.Value.ToString(CultureInfo.InvariantCulture)).Append('|');
            return sb.ToString();
        }
        finally { CultureInfo.CurrentCulture = prev; }
    }
    Check(Dump(CultureInfo.GetCultureInfo("et-EE")) == Dump(CultureInfo.GetCultureInfo("en-US")) && Dump(CultureInfo.InvariantCulture) == Dump(CultureInfo.GetCultureInfo("de-DE")),
        "väljund ei sõltu Windowsi lokaadist");

    // ── machines.json: monitor_code laadimine, valideerimine, tarnitav konfiguratsioon ──
    string cfg = Path.Combine(Path.GetTempPath(), $"monitor-export-cfg-{Guid.NewGuid():N}");
    Directory.CreateDirectory(cfg);
    try
    {
        await File.WriteAllTextAsync(Path.Combine(cfg, "machines.json"),
            """[{"id":"star12","name":"Star 12","monitor_code":"STAR12","power_kw":12},{"id":"fib","name":"Fiber 1"},{"id":"bad","name":"Bad","monitor_code":"STAR 12"},{"id":"num","name":"Num","monitor_code":5}]""");
        var loaded = await new SettingsRepository(cfg).LoadMachinesAsync();
        Check(loaded[0].MonitorCode == "STAR12" && loaded[0].MonitorCodeOrDefault == "STAR12", "monitor_code loetakse machines.json-ist");
        Check(loaded[1].MonitorCode == "" && loaded[1].MonitorCodeOrDefault == "FIBER1", "puuduv monitor_code → vaikekood nimest");
        Check(loaded[3].MonitorCode == "5", "arvuline monitor_code loetakse tekstina");
        await File.WriteAllTextAsync(Path.Combine(cfg, "materials.json"), "{}");
        await File.WriteAllTextAsync(Path.Combine(cfg, "technologies.json"), "[]");
        var issues = await ConfigValidator.ValidateAllAsync(cfg);
        var codeIssues = issues.Where(i => i.Message.Contains("monitor_code")).ToList();
        Check(codeIssues.Count == 2 && codeIssues.Any(i => i.Source == "machines.json[2]" && i.Message.Contains("tühikuid"))
              && codeIssues.Any(i => i.Source == "machines.json[3]" && i.Message.Contains("tekst")), "ConfigValidator: tühikutega või mittetekstiline monitor_code annab hoiatuse: " + string.Join(" | ", codeIssues));
        Check(!issues.Any(i => i.Source is "machines.json[0]" or "machines.json[1]" && i.Message.Contains("monitor_code")), "ConfigValidator: korrektne või puuduv kood ei hoiata");
    }
    finally { Directory.Delete(cfg, recursive: true); }

    var shippedRepo = new SettingsRepository(Path.Combine(AppContext.BaseDirectory, "ConfigData"));
    var shipped = await shippedRepo.LoadMachinesAsync();
    Check(shipped.Count >= 5 && shipped.All(m => m.MonitorCode.Length > 0 && !m.MonitorCode.Any(char.IsWhiteSpace)), "tarnitav machines.json: igal masinal on tühikuteta monitor_code");
    Check(shipped.First(m => m.Id == "star12").MonitorCode == "STAR12", "tarnitav machines.json: Bystronic Star 12 = STAR12 (TruTopsi näidis)");
    var shippedCodes = shipped.ToDictionary(m => m.Id, m => m.MonitorCode);
    Check(shippedCodes["disc"] == "DISCL1" && shippedCodes["fiiber"] == "FIBER1" && shippedCodes["laser1"] == "LASER1" && shippedCodes["gaas"] == "GAAS",
        "tarnitav machines.json: TruTopsi töökohad = Monitori koodid DISCL1 (TcArbeitsplatz id 21; oli DISC1), FIBER1, LASER1, GAAS");
    Check(shippedCodes.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == shippedCodes.Count, "tarnitav machines.json: Monitori koodid on kordumatud");
    // Masinagruppid.xlsx seos (trutops_machine/laser/machine_id) on MachineConfigi tüübitud väli (v2) ja jääb ka Raw-sse
    // (JsonElement-kloon), nii et salvestus ja eksport kirjutavad selle tagasi ega kaota järgmisel salvestusel.
    var shippedById = shipped.ToDictionary(m => m.Id);
    Check(shipped.All(m => m.Raw.ContainsKey("trutops_machine") && m.Raw.ContainsKey("trutops_laser") && m.Raw.ContainsKey("trutops_machine_id"))
          && shippedById["star12"].TruTopsMachineId == 10053 && shippedById["star12"].TruTopsLaser == "TruDisk 8000"
          && shippedById["gaas"].TruTopsMachineId == 2000 && shippedById["disc"].TruTopsLaser == "TruDisk 8000"
          && ((JsonElement)shippedById["star12"].Raw["trutops_machine_id"]).GetInt32() == 10053,
        "tarnitav machines.json: trutops_* võtmed (Masinagruppid.xlsx) jõuavad tüübitud väljadesse ja Raw-sse (star12 = 10053 TruDisk 8000, gaas = 2000)");

    // ── materials.json: veerg E ei ümarda ühegi tarnitava materjali paksust (1,25 ja 0,75 mm on olemas) ──
    var shippedMaterials = await shippedRepo.LoadMaterialsAsync();
    // E = materjali nimi (TruTopsi m_name); nime alguses olev paksus („2,0”, „1,25”, „10”, ka „8,0(9,5)” ja „10x1000x2000”) peab võrduma thickness_mm-ga.
    static double LeadingNumber(string text)
        => double.Parse(System.Text.RegularExpressions.Regex.Match(text, @"^\d+(,\d+)?").Value.Replace(',', '.'), CultureInfo.InvariantCulture);
    var rounded = shippedMaterials.Where(m => LeadingNumber(MonitorSheetWriter.MaterialSpec(m, 0)) != m.ThicknessMm).ToList();
    Check(shippedMaterials.Count > 1000 && rounded.Count == 0, $"tarnitav materials.json ({shippedMaterials.Count}): veerg E annab iga paksuse täpselt tagasi; ümardatud: " + string.Join(", ", rounded.Take(5).Select(m => m.Name)));
    Check(shippedMaterials.All(m => MonitorSheetWriter.MaterialSpec(m, 0) == m.Name.Trim()), "tarnitav materials.json: veerg E = materjali nimi (TruTopsi TcMaterial.m_name) igal materjalil");
    Check(shippedMaterials.Any(m => MonitorSheetWriter.MaterialSpec(m, 0) == "1,25 AW5754 H22") && shippedMaterials.Any(m => MonitorSheetWriter.MaterialSpec(m, 0) == "0,75 DC01"),
        "tarnitav materials.json: '1,25 AW5754 H22' ja '0,75 DC01' jõuavad veergu E sellisena");
    // ── materials.json: paksus on mõistlik — id514 „3,0 S355 MC PLUS” oli 20001 mm ja id105 „2,0 AW5754” 20003 mm (veerg E oleks „20001,0 S355 MC PLUS”) ──
    var outOfRange = shippedMaterials.Where(m => m.ThicknessMm < 0.1 || m.ThicknessMm > 150).ToList();
    Check(outOfRange.Count == 0, "tarnitav materials.json: iga thickness_mm on 0,1…150 mm; väljas: " + string.Join(", ", outOfRange.Take(5).Select(m => $"{m.Key}={m.ThicknessMm}")));
    Check(shippedMaterials.First(m => m.Key == "must_teras__id514__20001__30_s355_mc_plus").ThicknessMm == 3.0
          && shippedMaterials.First(m => m.Key == "must_teras__id105__20003__20_aw5754").ThicknessMm == 2.0,
        "tarnitav materials.json: „3,0 S355 MC PLUS” = 3,0 mm ja „2,0 AW5754” = 2,0 mm (olid 20001 ja 20003)");
    Check(shippedMaterials.First(m => m.Key == "must_teras__id151__20__20_aw5005aq_kiletatud_pole_anodeeritud_alumiinium").ThicknessMm == 2.0,
        "tarnitav materials.json: „2,0 AW5005AQ kiletatud” = 2,0 mm (oli 20)");

    // ── Veerg E / Part group = materjali nimi nagu TruTops (A3 ptk 4.3): 10 mm materjal „10 S355 J2”, mitte „10,0 S355 J2” ──
    var ms10 = new MaterialConfig { Key = "must_teras__id222__10__10_s355_j2", Name = "10 S355 J2", Group = "must_teras", Mark = "S355 J2", ThicknessMm = 10, Density = 7.85 };
    Check(MonitorSheetWriter.MaterialSpec(ms10, 0) == "10 S355 J2" && MonitorSheetWriter.MaterialSpec(new MaterialConfig { Mark = "S355 J2", ThicknessMm = 10 }, 0) == "10,0 S355 J2"
          && MonitorSheetWriter.MaterialSpec(new MaterialConfig { Name = " 2,0 AW5754 H22 ", Mark = "X", ThicknessMm = 2 }, 0) == "2,0 AW5754 H22",
        "E: nimega materjal → nimi täpselt („10 S355 J2”, TruTopsi kuju); nimeta → koostatud „10,0 S355 J2”; nimi trimmitakse");
    var shipped222 = shippedMaterials.First(m => m.Key == "must_teras__id222__10__10_s355_j2");
    Check(MonitorSheetWriter.MaterialSpec(shipped222, 0) == "10 S355 J2" && shipped222.ThicknessMm == 10, "tarnitav materials.json: id 222 → E „10 S355 J2” (TruTops), mitte „10,0 S355 J2”");
    var p10 = new Part { Id = "t10", Name = "PAKS", WidthMm = 100, HeightMm = 100, ThicknessMm = 10, Quantity = 2, MaterialKey = ms10.Key, CutTimeMin = 1.5, WeightKg = 0.785, CutTimeStatus = CutTimeStatuses.Ltt,
        Outlines = new() { new() { new(0, 0), new(100, 0), new(100, 100), new(0, 100) } } };
    var sheet10 = new NestSheet { Width = 3000, Height = 1500, RepeatCount = 1, PlacedParts = new() { Place(p10, 0, 0), Place(p10, 200, 0) } };
    var job10 = MonitorSheetWriter.FromNest(new List<NestSheet> { sheet10 }, new[] { p10 }, new List<MaterialConfig> { mat, ms10 }, star, "");
    using (var wb = new XLWorkbook())
    {
        MonitorSheetWriter.Write(wb, job10);
        var ws = wb.Worksheet("Table p. 1");
        Check(ws.Cell(1, 1).GetText() == "Part group : STAR12 / 10 S355 J2" && ws.Cell(1, 2).GetText() == "99,56"
              && ws.Cell(2, 5).GetText() == "10 S355 J2" && ws.Cell(3, 5).GetText() == "10 S355 J2" && ws.Cell(4, 5).GetText() == "10 S355 J2",
            "10 mm materjal: Part group ja veerg E „10 S355 J2” (TruTopsi nimi); B = praak 100 × (1 − 2 × 0,785 / 353,25) = 99,56 – mitte lehe kaal 353,25, mis oleks üle 100 %");
    }
    // Materjalide parandused (A3 ptk 1.3): id 105 ja 151 on alumiinium 2,7 (olid must teras 7,85), 514 kood LM10000463, 1103 „5,0 vask”, 1149 märkus.
    var m105 = shippedMaterials.First(m => m.Key == "must_teras__id105__20003__20_aw5754");
    var m151 = shippedMaterials.First(m => m.Key == "must_teras__id151__20__20_aw5005aq_kiletatud_pole_anodeeritud_alumiinium");
    var m514 = shippedMaterials.First(m => m.Key == "must_teras__id514__20001__30_s355_mc_plus");
    var m1103 = shippedMaterials.First(m => m.Key == "eri__id1103__5__50_vask_cw008a");
    var m1149 = shippedMaterials.First(m => m.Key == "eri__id1149__4__40_cuof");
    Check(m105.Group == "alumiinium" && m105.Density == 2.7 && m105.Name == "2,0 AW5754 rihvel" && m105.Mark == "AW5754 rihvel" && ((JsonElement)m105.Raw["werkstoff_code"]).GetString() == "LA30000163"
          && m151.Group == "alumiinium" && m151.Density == 2.7 && m151.Name == "2,0 AW5005AQ kiletatud, pole anodeeritud" && ((JsonElement)m151.Raw["werkstoff_code"]).GetString() == "LA30000213",
        "tarnitav materials.json: id 105 „2,0 AW5754 rihvel” ja id 151 AW5005AQ on alumiinium 2,7 TruTopsi koodiga (olid must_teras 7,85)");
    Check(m514.Group == "must_teras" && m514.Density == 7.85 && ((JsonElement)m514.Raw["werkstoff_code"]).GetString() == "LM10000463" && ((JsonElement)m514.Raw["source_code"]).GetString() == "LM10000463"
          && m1103.Name == "5,0 vask" && m1103.Mark == "vask" && m1149.Name == "4,0 CuOf" && ((JsonElement)m1149.Raw["notes"]).GetString() == "TruTopsis puudub",
        "tarnitav materials.json: id 514 kood LM10000463 (grupp jääb), id 1103 „5,0 vask” nagu TruTopsis, id 1149 jääb märkusega „TruTopsis puudub”");
    Check(shippedMaterials.First(m => m.Key == "alumiinium__id55__2__20_aw5754_h22").Name == "2,0 AW5754 H22" && shippedMaterials.First(m => m.Key == "alumiinium__id55__2__20_aw5754_h22").Density == 2.7
          && shippedMaterials.Count(m => m.Group == "must_teras" && m.Density != 7.85) == 0 && shippedMaterials.Count(m => m.Group == "alumiinium" && m.Density != 2.7) == 0,
        "tarnitav materials.json: TB Works näidise materjal id 55 muutmata; tihedusi üldiselt ei muudetud (must_teras 7,85, alumiinium 2,7)");

    // ── Monitori xlsx hoiatus, kui valitud masina LTT aeg on korrigeeritud (veerud C/D ei võrdu TruTopsiga) ──
    var plain = new MachineConfig { Id = "star12", Name = "Star 12", ActivityFactorPct = 50 };
    var corrected = new MachineConfig { Id = "star12", Name = "Star 12", LttTimeCorrectionPct = 110 };
    var defaults = new AppSettings();
    var scales = new AppSettings { ActivityFactorScalesTime = true };
    Check(PricingService.TimeCorrectionWarning(plain, defaults) == null && PricingService.TimeCorrectionWarning(null, scales) == null
          && PricingService.TimeCorrectionWarning(new MachineConfig { Id = "x", ActivityFactorPct = 100 }, scales) == null,
        "aja korrektsiooni hoiatus: 100 % ja lüliti väljas (või faktor 100) → hoiatust pole, aktiivsusfaktor üksi ei hoiata");
    Check(PricingService.TimeCorrectionWarning(corrected, defaults) == "Lõikeaeg on korrigeeritud (LTT × 110 %), ei võrdu TruTopsiga"
          && PricingService.TimeCorrectionWarning(plain, scales) == "Lõikeaeg on korrigeeritud (LTT / aktiivsus 50 %), ei võrdu TruTopsiga"
          && PricingService.TimeCorrectionWarning(new MachineConfig { Id = "x", ActivityFactorPct = 50, LttTimeCorrectionPct = 87.5 }, scales) == "Lõikeaeg on korrigeeritud (LTT × 87,5 % / aktiivsus 50 %), ei võrdu TruTopsiga"
          && PricingService.TimeCorrectionWarning(corrected, defaults, english: true) == "Cutting time is corrected (LTT × 110 %), it does not equal TruTops",
        "aja korrektsiooni hoiatus: „LTT × 110 %”, „/ aktiivsus 50 %” (lüliti), mõlemad koos; inglise variant");

    // ── Inimfaktor (Seaded: human_factor_in_monitor) ─────────────────────────────
    // Lüliti väljas → ApplyHumanFactor'it ei kutsuta ja fail on sama mis enne; ka seadmata ajad (0) ei muuda midagi.
    string CellDump(MonitorSheetJob j)
    {
        using var wb = new XLWorkbook();
        MonitorSheetWriter.Write(wb, j);
        var sb = new StringBuilder();
        foreach (var cell in wb.Worksheet("Table p. 1").CellsUsed())
            sb.Append(cell.Address).Append('=').Append(cell.DataType).Append(':').Append(cell.Value.ToString(CultureInfo.InvariantCulture)).Append('|');
        return sb.ToString();
    }
    var hfMachine = new MachineConfig { Id = "star12", Name = "Star 12", HandlingSheetLoadMin = 1, HandlingSheetUnloadMin = 2,
        HandlingTableCleanMin = 0.5, HandlingPalletChangeMin = 0.5, HandlingPerPartS = 30 }; // 4 min lehe kohta + 0,5 min tüki kohta
    string baseline = CellDump(MonitorSheetWriter.FromNest(sheets, expected, materials, star, "Firma"));
    var zeroJob = MonitorSheetWriter.FromNest(sheets, expected, materials, star, "Firma");
    Check(MonitorSheetWriter.ApplyHumanFactor(zeroJob, star) == 0 && zeroJob.HumanFactorMin == 0 && CellDump(zeroJob) == baseline
          && !zeroJob.Warnings.Any(w => w.Contains("Inimfaktor")),
        "inimfaktor: masinal ajad 0 → xlsx lahter-lahtrilt muutumatu, hoiatust pole");
    var offJob = MonitorSheetWriter.FromNest(sheets, expected, materials, hfMachine, "Firma"); // lüliti väljas: Apply jääb kutsumata
    Check(CellDump(offJob) == baseline && offJob.HumanFactorMin == 0 && !offJob.Warnings.Any(w => w.Contains("Inimfaktor")),
        "inimfaktor: human_factor_in_monitor = false → xlsx sama mis enne (ka kui masinal on käsitsemisajad)");
    // Lüliti sees: leht X (A, A, A, B) lõigatakse 3×, leht Y (B, C) 1×.
    // A: 9 tk, iga tükk kannab 4/4 = 1 min lehte → D = 0,15 + 1 + 0,5 = 1,65; C = 1,65 × 9 = 14,85
    // B: 3 × (4/4) + 1 × (4/2) = 5 min 4 tüki peale = 1,25 → D = 0,50 + 1,25 + 0,5 = 2,25; C = 2,25 × 4 = 9,00
    // C: 4/2 = 2 min → D = 1,25 + 2 + 0,5 = 3,75; C = 3,75
    // Kokku 1,5 × 9 + 1,75 × 4 + 2,5 = 23 min = HumanFactor.JobMinutes (4 füüsilist lehte × 4 + 14 tk × 0,5).
    var hfSheetX = new NestSheet { Index = 0, Width = 3000, Height = 1500, RepeatCount = 3, SheetName = "3000×1500",
        PlacedParts = new() { Place(a, 0, 0), Place(a, 300, 0), Place(a, 600, 0), Place(b, 0, 300) } };
    var hfSheetY = new NestSheet { Index = 1, Width = 3000, Height = 1500, RepeatCount = 1, SheetName = "3000×1500",
        PlacedParts = new() { Place(b, 0, 0), Place(c, 0, 400) } };
    var hfSheets = new List<NestSheet> { hfSheetX, hfSheetY };
    var hfExpected = new List<Part> { CalcRow(a, 9), CalcRow(b, 4), CalcRow(c, 1) };
    string hfBaseline = CellDump(MonitorSheetWriter.FromNest(hfSheets, hfExpected, materials, hfMachine, ""));
    var hfJob = MonitorSheetWriter.FromNest(hfSheets, hfExpected, materials, hfMachine, "");
    int warningsBefore = hfJob.Warnings.Count;
    double hfAdded = MonitorSheetWriter.ApplyHumanFactor(hfJob, hfMachine);
    Check(!hfJob.IsPartial && Math.Abs(hfAdded - 23) < 1e-9 && Math.Abs(hfJob.HumanFactorMin - 23) < 1e-9
          && Math.Abs(FinestSteelCalculator.Core.Services.HumanFactor.JobMinutes(hfMachine, hfSheets) - 23) < 1e-9,
        $"inimfaktor sees: lisatud 23 min = HumanFactor.JobMinutes (RepeatCount arvestatud): {hfAdded}");
    Check(hfJob.Warnings.Count == warningsBefore + 1 && hfJob.Warnings[^1] == "Inimfaktor lisatud Monitori aegadesse (23 min); ajad ei võrdu TruTopsiga",
        "inimfaktor sees: hoiatus olekureale: " + string.Join(" | ", hfJob.Warnings));
    using (var wb = new XLWorkbook())
    {
        var hfResult = MonitorSheetWriter.Write(wb, hfJob);
        var ws = wb.Worksheet("Table p. 1");
        Check(hfResult.Warnings.Contains("Inimfaktor lisatud Monitori aegadesse (23 min); ajad ei võrdu TruTopsiga")
              && hfResult.SheetRowCount == 4 && hfResult.RowCount == 4 + 3 * 3,
            "inimfaktor sees: tulemus kannab hoiatuse; ridu 4 lehte + 3 × 3 detaili (struktuur muutumatu)");
        // Read: 1–4 Part group; A 5–7, B 8–10, C 11–13; masinarida on keskmine (20 / Operation).
        Check(ws.Cell(6, 4).GetText() == "1,65" && ws.Cell(6, 3).GetText() == "14,85" && ws.Cell(6, 7).GetText() == "9"
              && ws.Cell(9, 4).GetText() == "2,25" && ws.Cell(9, 3).GetText() == "9,00" && ws.Cell(9, 7).GetText() == "4"
              && ws.Cell(12, 4).GetText() == "3,75" && ws.Cell(12, 3).GetText() == "3,75" && ws.Cell(12, 7).GetText() == "1",
            $"inimfaktor sees: D = tüki aeg + lehe osa + s/tk, C = D × kogus (A {ws.Cell(6, 4).GetText()}/{ws.Cell(6, 3).GetText()}, B {ws.Cell(9, 4).GetText()}/{ws.Cell(9, 3).GetText()}, C {ws.Cell(12, 4).GetText()}/{ws.Cell(12, 3).GetText()})");
        Check(new[] { 5, 7, 8, 10, 11, 13 }.All(r => ws.Cell(r, 3).GetText() == "0,00" && ws.Cell(r, 4).GetText() == "0,00")
              && Enumerable.Range(1, 4).All(r => ws.Cell(r, 3).GetText() == "1,00"),
            "inimfaktor sees: JOONEST/KOMPL read 0,00 ja Part group C 1,00 nagu enne");
    }
    Check(CellDump(hfJob) != hfBaseline && CellDump(MonitorSheetWriter.FromNest(hfSheets, hfExpected, materials, hfMachine, "")) == hfBaseline,
        "inimfaktor sees muudab ainult selle töö aegu; uus töö ilma Apply'ta on jälle TruTopsi ajad");
    // Kalkulatsiooni eksport ilma nestita: ainult detaili käsitsemine (0,5 min tüki kohta), lehti pole.
    var hfCalc = MonitorSheetWriter.FromParts(new[] { CalcRow(a, 5) }, null, materials, hfMachine, "");
    Check(Math.Abs(MonitorSheetWriter.ApplyHumanFactor(hfCalc, hfMachine) - 2.5) < 1e-9 && Math.Abs(hfCalc.Parts[0].CutTimeMin - 0.65) < 1e-9,
        "inimfaktor sees, nestita kalkulatsioon: ainult s/tk → D 0,15 + 0,5 = 0,65, kokku 2,5 min");
    Check(hfCalc.Warnings.Any(w => w.Contains("1 detailil lehe käsitsemine arvestamata")),
        "inimfaktor sees, nestita kalkulatsioon: hoiatus ütleb, et lehe käsitsemine jäi arvestamata");
}
finally { if (File.Exists(tmp)) File.Delete(tmp); }

// ── 2.7.29: TwinLine (ühislõige) ei muuda Monitori faili: detaili geomeetria, kogused, ajad ja kaal on samad, olgu detaili TwinLine seadmata, sees või väljas ──
{
    string TwinDump(bool? twin)
    {
        foreach (var pp in sheets.SelectMany(s => s.PlacedParts)) pp.Part.TwinLineSetting = twin;
        var twinJob = MonitorSheetWriter.FromNest(sheets, expected, materials, star, " Test OÜ ");
        using var twb = new XLWorkbook();
        var twinResult = MonitorSheetWriter.Write(twb, twinJob);
        return twinResult.RowCount + "|" + string.Join(";", twinJob.Warnings) + "|" + string.Join(";", twb.Worksheet("Table p. 1").CellsUsed()
            .OrderBy(x => x.Address.RowNumber).ThenBy(x => x.Address.ColumnNumber).Select(x => x.Address + "=" + x.Value));
    }
    string unset = TwinDump(null), on = TwinDump(true), off = TwinDump(false);
    Check(unset == on && on == off && unset.Length > 100, "Monitori xlsx on sama, olgu detaili TwinLine seadmata, sees või väljas (TwinLine muudab ainult paigutuse vahet, mitte eksporti)");
    foreach (var pp in sheets.SelectMany(s => s.PlacedParts)) pp.Part.TwinLineSetting = null;
    // Kaks TwinLine-detaili 0,125 mm vahega samal lehel: nesti eksport loeb ikka samad kogused ja detaili mõõdud
    var close1 = new PlacedPart { Part = a, X = 10, Y = 10, Width = a.WidthMm, Height = a.HeightMm };
    var close2 = new PlacedPart { Part = a, X = 10 + a.WidthMm + 0.125, Y = 10, Width = a.WidthMm, Height = a.HeightMm };
    var closeJob = MonitorSheetWriter.FromNest(new List<NestSheet> { new() { Index = 0, Width = 3000, Height = 1500, RepeatCount = 1, SheetName = "3000×1500", PlacedParts = { close1, close2 } } },
        new List<Part> { CalcRow(a, 2) }, materials, star, "");
    Check(!closeJob.IsPartial && closeJob.Parts.Count == 1 && closeJob.Parts[0].Quantity == 2 && closeJob.Parts[0].Name == a.Name,
        "TwinLine-paar 0,125 mm vahega: eksport loeb kaks tükki ja sama detaili (osaline ei ole)");
}

// ── 2.7.31 partiid (Jüri 26.10): mitu paksust ja masinat ühel "Table p. 1" lehel ──
{
    var m15 = new MaterialConfig { Key = "teras__15__s355", Name = "15 S355 J2", Group = "teras", Mark = "S355 J2", ThicknessMm = 15, Density = 7.85 };
    var batchMaterials = new List<MaterialConfig> { mat, m15 };
    var gas = new MachineConfig { Id = "gaas", Name = "Gaas" };
    var thick = new Part { Id = "t15", Name = "PLAAT15", WidthMm = 400, HeightMm = 300, ThicknessMm = 15, Quantity = 3, MaterialKey = m15.Key,
        CutTimeMin = 4.25, WeightKg = 14.13, CutTimeStatus = "kalibreeritud", Outlines = new() { new() { new(0, 0), new(400, 0), new(400, 300), new(0, 300) } } };
    var thickSheet = new NestSheet { Index = 0, Width = 2500, Height = 1250, RepeatCount = 1, SheetName = "2500×1250",
        PlacedParts = new() { Place(thick, 0, 0), Place(thick, 420, 0), Place(thick, 840, 0) } };

    string CellsOf(XLWorkbook book, int fromRow = 1) => string.Join(";", book.Worksheet("Table p. 1").CellsUsed()
        .Where(x => x.Address.RowNumber >= fromRow)
        .OrderBy(x => x.Address.RowNumber).ThenBy(x => x.Address.ColumnNumber)
        .Select(x => $"{x.Address.RowNumber - fromRow + 1},{x.Address.ColumnNumber}={x.Value}|{x.Style.NumberFormat.Format}"));

    MonitorSheetJob Job1() => MonitorSheetWriter.FromNest(sheets, expected, batchMaterials, star, "Test OÜ");
    MonitorSheetJob Job2() => MonitorSheetWriter.FromNest(new List<NestSheet> { thickSheet }, new List<Part> { CalcRow(thick, 3) }, batchMaterials, gas, "Test OÜ");

    using var one = new XLWorkbook();
    var r1 = MonitorSheetWriter.Write(one, Job1());
    using var two = new XLWorkbook();
    var r2 = MonitorSheetWriter.Write(two, Job2());
    using var oneList = new XLWorkbook();
    MonitorSheetWriter.Write(oneList, new List<MonitorSheetJob> { Job1() });
    Check(CellsOf(oneList) == CellsOf(one), "partiid: ühe tööga loend annab täpselt sama lehe kui vana Write(töö)");

    var j1 = Job1(); j1.BatchLabel = "Partii 1 · 2 mm";
    var j2 = Job2(); j2.BatchLabel = "Partii 2 · 15 mm";
    using var both = new XLWorkbook();
    var rb = MonitorSheetWriter.Write(both, new List<MonitorSheetJob> { j1, j2 });
    Check(both.Worksheets.Count == 1, "partiid: kõik partiid ühel lehel 'Table p. 1', lisalehti pole");
    Check(rb.RowCount == r1.RowCount + r2.RowCount && rb.SheetRowCount == r1.SheetRowCount + r2.SheetRowCount && rb.PartCount == r1.PartCount + r2.PartCount,
        $"partiid: read, lehed ja detailid liituvad ({rb.RowCount} = {r1.RowCount} + {r2.RowCount})");
    // Jüri 28.10 (TruTopsi näidis): kõigepealt mõlema partii „Part group” read (partii 1 lehed, siis partii 2 lehed), siis partii 1 detailid, siis partii 2 detailid.
    string Rows(XLWorkbook book, int from, int count) => string.Join(";", book.Worksheet("Table p. 1").CellsUsed()
        .Where(x => x.Address.RowNumber >= from && x.Address.RowNumber < from + count)
        .OrderBy(x => x.Address.RowNumber).ThenBy(x => x.Address.ColumnNumber)
        .Select(x => $"{x.Address.RowNumber - from + 1},{x.Address.ColumnNumber}={x.Value}|{x.Style.NumberFormat.Format}"));
    int s1 = r1.SheetRowCount, s2 = r2.SheetRowCount, p1 = r1.RowCount - s1, p2 = r2.RowCount - s2;
    Check(s1 == 3 && s2 == 1 && Rows(both, 1, s1) == Rows(one, 1, s1) && Rows(both, s1 + 1, s2) == Rows(two, 1, s2)
          && Rows(both, s1 + s2 + 1, p1) == Rows(one, s1 + 1, p1) && Rows(both, s1 + s2 + p1 + 1, p2) == Rows(two, s2 + 1, p2),
        "partiid: kõik „Part group” read (partii 1, siis 2) on enne detaile; siis partii 1 detailid, siis partii 2 detailid – igaüks sama mis üksi (vahe- ega päiseridu pole)");
    var ws2 = both.Worksheet("Table p. 1");
    Check(Enumerable.Range(1, s1 + s2).All(r => ws2.Cell(r, 1).GetText().StartsWith("Part group : "))
          && Enumerable.Range(s1 + s2 + 1, p1 + p2).All(r => !ws2.Cell(r, 1).GetText().StartsWith("Part group")),
        "partiid: ükski detaili rida ei ole „Part group” ridade vahel");
    Check(ws2.Cell(s1 + 1, 1).GetText() == "Part group : GAAS / 15 S355 J2" && ws2.Cell(s1 + s2 + p1 + 1, 2).GetText() == "10 / Operation: JOONEST"
        && ws2.Cell(s1 + s2 + p1 + 2, 2).GetText() == "20 / Operation: GAAS" && ws2.Cell(s1 + s2 + p1 + 2, 5).GetText() == "15 S355 J2",
        "partiid: teise partii oma masinakood (GAAS) ja materjal (15 S355 J2)");
    Check(rb.Warnings.Count == j1.Warnings.Count + j2.Warnings.Count && rb.Warnings.All(w => w.StartsWith("Partii 1 · 2 mm: ") || w.StartsWith("Partii 2 · 15 mm: ")),
        "partiid: hoiatuste ees on partii nimi: " + string.Join(" | ", rb.Warnings));
}

// ── 2.7.31 töökava / Alt+G: lisaoperatsioonid marsruudis (10 JOONEST, 20 pink, 30 PAINDE1, 40 KEERE, 50 KOMPL) ──
{
    var bent = MakePart("bend1", "PAINUTATUD1", 300, 200, 4, 0.75, 1.5, "kalibreeritud");
    bent.Operations = new() { new PartOperation { Code = "PAINDE1" }, new PartOperation { Code = "keere" }, new PartOperation { Code = "KOMPL" } };
    var bentJob = MonitorSheetWriter.FromParts(new[] { bent }, null, materials, star, "Test OÜ");
    Check(bentJob.Parts.Single().ExtraOperations.SequenceEqual(new[] { "PAINDE1", "KEERE" }), "töökava: lisaoperatsioonid detaili lisatöödest (KOMPL ei ole lisa)");
    using var bwb = new XLWorkbook();
    var br = MonitorSheetWriter.Write(bwb, bentJob);
    var bws = bwb.Worksheet("Table p. 1");
    Check(br.RowCount == 5 && Enumerable.Range(1, 5).Select(r => bws.Cell(r, 2).GetText()).SequenceEqual(new[]
        { "10 / Operation: JOONEST", "20 / Operation: STAR12", "30 / Operation: PAINDE1", "40 / Operation: KEERE", "50 / Operation: KOMPL" }),
        "töökava: marsruut 10/20/30/40/50, KOMPL viimane");
    Check(bws.Cell(2, 3).GetText() == "3,00" && bws.Cell(3, 3).GetText() == "0,00" && bws.Cell(3, 4).GetText() == "0,00" && bws.Cell(3, 7).GetText() == "4",
        "töökava: aeg ainult pingi real, lisaoperatsioonil 0,00 nagu TruTopsis; kogus igal real");
}

// ── Jüri 28.10: TruTopsi näidis – sama detail EM-2758_7688+B_16TK kolmel masinal (FIBER1, STAR12, LASER1), 2,0 AW5754 H22 ──
{
    // Joonise nimi veergudes A ja I: failinimi koguse tähisega, kui rea nimi on sellest tuletatud (import eemaldab _16TK koguseks).
    Part Drawing(string name, string file) => new() { Id = "d", Name = name, FilePath = file, MaterialKey = mat.Key, ThicknessMm = 2, Quantity = 1 };
    Check(MonitorSheetWriter.DrawingName(Drawing("EM-2758_7688+B", @"C:\Tellimused\TB Works\2mm\EM-2758_7688+B_16TK.dxf")) == "EM-2758_7688+B_16TK"
          && MonitorSheetWriter.DrawingName(Drawing("EM-2758_7688+B", "/srv/tood/EM-2758_7688+B_16TK.DXF")) == "EM-2758_7688+B_16TK"
          && MonitorSheetWriter.DrawingName(Drawing("PLAAT", @"D:\x\PLAAT.dxf")) == "PLAAT"
          && MonitorSheetWriter.DrawingName(Drawing("X", @"D:\x\X_2TK_joonis2.dxf")) == "X_2TK_joonis2"
          && MonitorSheetWriter.DrawingName(Drawing("X", @"D:\x\X 3 pce.dxf")) == "X 3 pce",
        "joonise nimi: failinimi ilma laiendita koos koguse tähisega (_16TK, _2TK_joonis2, „ 3 pce”), \\ ja / teed");
    Check(MonitorSheetWriter.DrawingName(Drawing("Ümbernimetatud", @"C:\t\EM-2758_7688+B_16TK.dxf")) == ""
          && MonitorSheetWriter.DrawingName(Drawing("POS1", @"C:\t\Koost.dxf")) == ""
          && MonitorSheetWriter.DrawingName(Drawing("X", @"C:\t\X_2.dxf")) == ""
          && MonitorSheetWriter.DrawingName(Drawing("X", @"C:\t\XY_2TK.dxf")) == ""
          && MonitorSheetWriter.DrawingName(Drawing("X", "")) == "",
        "joonise nimi: ümbernimetatud rida, mitme detailiga joonis (POS1), _2 ilma TK-ta, teine nimi ja failita rida → tühi (rea nimi)");
    var renamedLine = MonitorPartLine.From(Drawing("Ümbernimetatud", @"C:\t\EM-2758_7688+B_16TK.dxf"), 1);
    Check(renamedLine.MonitorName == "Ümbernimetatud" && MonitorPartLine.From(Drawing("EM-2758_7688+B", @"C:\t\EM-2758_7688+B_16TK.dxf"), 1).MonitorName == "EM-2758_7688+B_16TK",
        "MonitorPartLine.MonitorName: joonise nimi või rea nimi");

    // Masina aja kordaja (PricingService): iga allika aeg × kordaja, kõik osad skaleeritud, räsi muutub ainult kordajaga ≠ 1.
    var timeSettings = new AppSettings();
    var timeMachines = new[]
    {
        new MachineConfig { Id = "fiiber", Name = "Fiiber 6kW", MonitorCode = "FIBER1", HourlyRate = 105, TimeMultiplier = 1.38 },
        new MachineConfig { Id = "star12", Name = "Star 12", MonitorCode = "STAR12", HourlyRate = 115, TimeMultiplier = 1.82 },
        new MachineConfig { Id = "laser1", Name = "24kW Laser 1", MonitorCode = "LASER1", HourlyRate = 125, TimeMultiplier = 1.17 },
    };
    foreach (var tm in timeMachines)
    {
        var plainMachine = new MachineConfig { Id = tm.Id, Name = tm.Name, MonitorCode = tm.MonitorCode, HourlyRate = tm.HourlyRate };
        var baseRes = PricingService.Calculate(60_000, 1_200, 2.0, 2, mat, plainMachine, timeSettings);
        var res = PricingService.Calculate(60_000, 1_200, 2.0, 2, mat, tm, timeSettings);
        Check(baseRes.CutTimeMin > 0 && Math.Abs(res.CutTimeMin - baseRes.CutTimeMin * tm.TimeMultiplier) < 1e-3 && res.TimeMultiplier == tm.TimeMultiplier && baseRes.TimeMultiplier == 1.0
              && Math.Abs(res.CutTimeCutOnly + res.CutTimePierceMin + res.CutTimeRapidMin + res.CutTimeAdjustmentMin - res.CutTimeMin) < 1e-3
              && res.CutTimeSource.Contains($"masina aja kordaja × {tm.TimeMultiplier.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',')} (+{Math.Round((tm.TimeMultiplier - 1) * 100):0} %)")
              && !baseRes.CutTimeSource.Contains("aja kordaja") && res.CutCostEur > baseRes.CutCostEur,
            $"aja kordaja {tm.MonitorCode} × {tm.TimeMultiplier}: lõikeaeg {baseRes.CutTimeMin:0.0000} → {res.CutTimeMin:0.0000} min, osad skaleeritud, allikas ütleb kordaja ja protsendi, hind järgib");
        Check(PricingService.MakeInputHash(100, 100, 2, 1, mat.Key, 400, 1, plainMachine, timeSettings) == PricingService.MakeInputHash(100, 100, 2, 1, mat.Key, 400, 1, new MachineConfig { Id = tm.Id, Name = tm.Name, TimeMultiplier = 1.0 }, timeSettings)
              && PricingService.MakeInputHash(100, 100, 2, 1, mat.Key, 400, 1, plainMachine, timeSettings) != PricingService.MakeInputHash(100, 100, 2, 1, mat.Key, 400, 1, tm, timeSettings),
            $"aja kordaja {tm.MonitorCode}: sisendräsi muutub ainult kordajaga ≠ 1,00 (1,00 = vana räsi)");
    }

    // Eksport: kolm partiid (FIBER1, STAR12, LASER1), igaühel üks leht 6250 × 2600 ja sama detail; tüki aeg = Calculaatori aeg × kordaja.
    double[] calculaatorMin = { 0.29, 0.17, 0.47 };
    double[] multipliers = { 0.40 / 0.29, 0.31 / 0.17, 0.55 / 0.47 };
    var tbJobs = new List<MonitorSheetJob>();
    for (int i = 0; i < 3; i++)
    {
        var calcPart = new Part { Id = "tb" + i, Name = "EM-2758_7688+B", FilePath = @"C:\Tellimused\TB Works\2mm\EM-2758_7688+B_16TK.dxf", Quantity = 1,
            MaterialKey = mat.Key, ThicknessMm = 2.0, CutTimeMin = Math.Round(calculaatorMin[i] * multipliers[i], 4), WeightKg = 0.6, CutTimeStatus = CutTimeStatuses.Ltt,
            WidthMm = 200, HeightMm = 150, Outlines = new() { new() { new(0, 0), new(200, 0), new(200, 150), new(0, 150) } } };
        var tbSheet = new NestSheet { Index = 0, Width = 6250, Height = 2600, RepeatCount = 1, SheetName = "6250×2600", PlacedParts = new() { Place(calcPart, 0, 0) } };
        var tbJob = MonitorSheetWriter.FromNest(new List<NestSheet> { tbSheet }, new[] { calcPart }, materials, timeMachines[i], "");
        tbJob.BatchLabel = $"Partii {i + 1}";
        tbJobs.Add(tbJob);
    }
    using var tbBook = new XLWorkbook();
    var tbResult = MonitorSheetWriter.Write(tbBook, tbJobs);
    var tbWs = tbBook.Worksheet("Table p. 1");
    string Cell(int row, int col) => tbWs.Cell(row, col).GetText();
    string[] codes = { "FIBER1", "STAR12", "LASER1" };
    Check(tbResult.RowCount == 12 && tbResult.SheetRowCount == 3 && tbWs.LastRowUsed()!.RowNumber() == 12,
        $"TruTopsi näidis: 3 „Part group” rida + 3 × 3 detaili rida = 12 ({tbResult.RowCount})");
    // Leht 6250 × 2600 × 2 mm × 2,7 g/cm³ = 87,75 kg, detail 0,6 kg → praak 100 × (1 − 0,6 / 87,75) = 99,32 % (TruTopsi näidises 86,50 oli samuti praak %)
    Check(Enumerable.Range(0, 3).All(i => Cell(i + 1, 1) == $"Part group : {codes[i]} / 2,0 AW5754 H22" && Cell(i + 1, 2) == "99,32" && Cell(i + 1, 3) == "1,00"),
        $"TruTopsi näidis: read 1–3 on kõigi masinate „Part group” read järjekorras FIBER1, STAR12, LASER1, B = praak % 99,32 ({Cell(1, 2)})");
    string[] expectedD = { "0,40", "0,31", "0,55" };
    for (int i = 0; i < 3; i++)
    {
        int first = 4 + 3 * i;
        Check(Enumerable.Range(first, 3).All(row => Cell(row, 1) == "EM-2758_7688+B_16TK" && Cell(row, 9) == "EM-2758_7688+B_16TK" && Cell(row, 5) == "2,0 AW5754 H22" && Cell(row, 7) == "1")
              && Cell(first, 2) == "10 / Operation: JOONEST" && Cell(first + 1, 2) == $"20 / Operation: {codes[i]}" && Cell(first + 2, 2) == "30 / Operation: KOMPL"
              && Cell(first + 1, 3) == expectedD[i] && Cell(first + 1, 4) == expectedD[i] && Cell(first, 3) == "0,00" && Cell(first + 2, 4) == "0,00",
            $"TruTopsi näidis: {codes[i]} read {first}–{first + 2}: A = I = EM-2758_7688+B_16TK, 10/20/30, C = D = {expectedD[i]} (Calculaatori aeg {calculaatorMin[i]:0.00} × kordaja), G 1");
    }
    var apiLines = FinestSteelCalculator.Infrastructure.Integrations.MonitorErpRowMapping.FromJobs(tbJobs, _ => 0);
    var longLine = MonitorPartLine.From(Drawing("DETAIL-NIMI-12345", @"C:\t\DETAIL-NIMI-12345_120TK.dxf"), 1);
    Check(apiLines.Count == 3 && apiLines.All(l => l.PartNumber == "EM-2758_7688+B_16TK") && longLine.MonitorName.Length > 20
          && FinestSteelCalculator.Infrastructure.Integrations.MonitorErpRowMapping.PartNumber(longLine) == "DETAIL-NIMI-12345",
        "Monitori API: artiklikood = veerg A (EM-2758_7688+B_16TK, 19 märki); üle 20 märgi joonise nimi → rea nimi (20 märgi piir jääb)");
}

// ── 2.7.33: puuduvad andmed küsitakse enne faili; mitme detailiga DXF-i lõikepikkus sisaldab avasid ──
{
    var good = new MonitorPartLine("a", "HEA", mat.Key, 2, 0.4, CutTimeStatuses.Ltt, 0.6, 3);
    Check(MonitorSheetWriter.DataErrors(new[] { good }, materials, "LASER1").Count == 0 && MonitorSheetWriter.DataErrors(Array.Empty<MonitorPartLine>(), materials, "").Count == 0, "Monitori andmed: korras read ei anna vigu");
    var bad = MonitorSheetWriter.DataErrors(new[] { good, good with { Id = "b", Name = "AJATA", CutTimeMin = 0 }, good with { Id = "c", Name = "KAALUTA", WeightKg = 0, Quantity = 0 },
        good with { Id = "d", Name = "MARGITA", MaterialKey = "ei_ole" } }, materials, " ");
    Check(bad.Count == 5 && bad[0].Contains("masina kood") && bad[1].Contains("AJATA") && bad[2].Contains("KAALUTA") && bad[3].Contains("kogus") && bad[4].Contains("MARGITA") && bad.All(e => !e.Contains("HEA")),
        "Monitori andmed: aeg 0, kaal 0, kogus 0, tundmatu materjal ja masina kood nimetatakse: " + string.Join(" | ", bad));
    static List<Point2D> Box(double x, double y, double w, double h) => new() { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) };
    var sheet = new Part { Name = "KAKS", FilePath = "KAKS.dxf", WidthMm = 400, HeightMm = 100, Quantity = 1, PerimeterMm = 880,
        Outlines = new() { Box(0, 0, 100, 100), Box(20, 20, 10, 10), Box(60, 60, 10, 10), Box(300, 0, 100, 100) } };
    var split = FinestSteelCalculator.Infrastructure.Services.MultiPartDxfDetector.Detect(sheet);
    Check(split.Count == 2 && Math.Abs(split.Sum(x => x.PerimeterMm) - 880) < 1e-6 && Math.Abs(split[0].PerimeterMm - 480) < 1e-6 && split[0].PierceCount == 3 && split[0].Contours.Count == 3
          && split[1].Name == "KAKS_osa2" && split[0].Name == "KAKS_osa1",
        $"mitme detailiga DXF: lõikepikkus avadega ({string.Join(" + ", split.Select(x => x.PerimeterMm))} = 880), oma nimi igal detailil");
}

// ── 2.7.36 Pistik: sama töö Pistiku sisendiks (MonitorSheetWriter.ToPistikInput) ──
{
    var pistikJob = MonitorSheetWriter.FromNest(sheets, expected, materials, star, "");
    pistikJob.Trim = null;
    var full = MonitorSheetWriter.ToPistikInput(new[] { pistikJob });
    double sheetKg = 3.0 * 1.5 * 0.002 * 2700;   // 24,3 kg
    Check(full.Groups.Count == 2 && full.Groups.All(g => g.WorkCenter == "STAR12" && g.Material == "2,0 AW5754 H22") && full.Groups[0].Cycles == 2 && full.Groups[1].Cycles == 1,
        "Pistik: iga lehe kohta üks rühm, tsüklid = lehe kordused, töökeskus ja materjal nagu xlsx-is");
    double partsKg = (2 * 0.233 + 0.938) * 2 + (0.233 + 0.938 + 4.949);   // leht 1 kaks korda + leht 2
    double fullScrap = Math.Round(100 * (1 - partsKg / (sheetKg * 3)), 2);
    Check(full.Groups.All(g => Math.Abs(g.ScrapPercent - fullScrap) < 1e-9),
        $"Pistik: jäägireeglita praak % = 100 × (1 − Σ detailide netokaal / Σ täislehtede kaal), sama arv masina ja materjali igal leherea kohal ({fullScrap})");
    Check(full.Rows.Count == 9 && full.Rows.Where(r => r.PartName == "MF01051911").Select(r => (r.OperationNumber, r.WorkCenter, r.UnitTimeMin)).SequenceEqual(new[] { (10, "JOONEST", 0.0), (20, "STAR12", 0.15), (30, "KOMPL", 0.0) })
          && full.Rows.All(r => r.Material == "2,0 AW5754 H22") && full.Rows.First(r => r.PartName == "SDU0042173").NetWeightKg == 0.94 && full.Rows.First(r => r.PartName == "MF01016915").Quantity == 1,
        "Pistik: detailiread nagu xlsx-is (marsruut 10/20/30, tükiaeg ainult pingil, kaal 2 kohta, kogus)");
    Check(full.Notes.Count(n => n.Contains("praak on")) == 1, "Pistik: üle 60 % praak tuleb märkusena (pooltühi leht läheks tervikuna detailide kuluks)");

    var trimmed = MonitorSheetWriter.FromNest(sheets, expected, materials, star, "");
    trimmed.Trim = new FinestSteelCalculator.Core.Geometry.NestTrimRule(FinestSteelCalculator.Core.Geometry.TrimMode.TwoCommonCuts, 10);
    var cut = MonitorSheetWriter.ToPistikInput(new[] { trimmed });
    double used1 = FinestSteelCalculator.Core.Geometry.NestMaterialUse.ConsumedWeightKg(sheet1, trimmed.Trim.Value, 2.0, 2.7);
    double used2 = FinestSteelCalculator.Core.Geometry.NestMaterialUse.ConsumedWeightKg(sheet2, trimmed.Trim.Value, 2.0, 2.7);
    double usedKg = used1 * 2 + used2;
    Check(used1 < sheetKg && Math.Abs(used1 - used2) > 0.5 && cut.Groups.All(g => Math.Abs(g.ScrapPercent - Math.Round(100 * (1 - partsKg / usedKg), 2)) < 1e-9) && cut.Groups[0].ScrapPercent < fullScrap,
        $"Pistik: jäägireegliga on praak kuluva osa järgi, kuluga kaalutud – lattu tagasi minev jääk ei ole selle töö kulu ({cut.Groups[0].ScrapPercent} < {fullScrap})");
    var cutPlan = FinestSteelCalculator.Infrastructure.Integrations.PistikCalculator.Calculate(cut, new FinestSteelCalculator.Infrastructure.Integrations.PistikSettings { Workstation = "T" }, "Test", new DateTime(2026, 12, 26));
    double materialKg = cutPlan.Parts.Sum(p => p.MaterialQuantityKg * p.Quantity);
    Check(cutPlan.CanSend && Math.Abs(materialKg - usedKg) < usedKg * 0.01,
        $"Pistik: detailide materjaliridade summa on lehtede materjalikulu ka siis, kui lehed kuluvad eri palju ({materialKg:0.00} kg ≈ {usedKg:0.00} kg)");

    var light = MakePart("k1", "SEIB", 10, 10, 4, 0.02, 0.004, "kalibreeritud");
    var lightSheet = new NestSheet { Width = 3000, Height = 1500, PlacedParts = new() { Place(light, 0, 0), Place(light, 20, 0), Place(light, 40, 0), Place(light, 60, 0) } };
    var lightInput = MonitorSheetWriter.ToPistikInput(new[] { MonitorSheetWriter.FromNest(new[] { lightSheet }, new[] { CalcRow(light, 4) }, materials, star, "") });
    Check(lightInput.Rows.All(r => r.NetWeightKg == 0.01) && lightInput.Notes.Any(n => n.Contains("SEIB") && n.Contains("0,01")), "Pistik: alla 0,005 kg detail saab kaaluks 0,01 kg ja märkuse (ei peata tööd)");

    // 2.7.37: Monitori xlsx Pistiku sisendiks (PistikExcel). Ring: Calculaatori kirjutatud fail loetakse tagasi samaks sisendiks.
    using (var ringBook = new XLWorkbook())
    {
        MonitorSheetWriter.Write(ringBook, trimmed);
        var ring = FinestSteelCalculator.Infrastructure.Integrations.PistikExcel.ReadWorkbook(ringBook);
        Check(!ring.MayHoldSheetWeights && ringBook.CustomProperties.Any(p => p.Name == MonitorSheetWriter.ScrapMarkerName), "Calculaatori 2.7.37 fail kannab märgist „veerg B on praak %” ja lugeja ei pea seda kahtlaseks");
        Check(ring.Input.Groups.Count == 3 && ring.Input.Groups.All(g => g.WorkCenter == "STAR12" && g.Material == "2,0 AW5754 H22" && g.Cycles == 1 && Math.Abs(g.ScrapPercent - cut.Groups[0].ScrapPercent) < 1e-9),
            "Pistik loeb Calculaatori xlsx-i: kolm leherida (iga füüsiline leht), praak % sama mis otse paigutusest");
        Check(ring.Input.Rows.Count == cut.Rows.Count && ring.Input.Rows.Zip(cut.Rows).All(x => x.First == x.Second),
            "Pistik loeb Calculaatori xlsx-i: detailiread (nimi, operatsioon, tükiaeg, materjal, kaal, kogus) täpselt samad mis otse paigutusest");
        var ringPlan = FinestSteelCalculator.Infrastructure.Integrations.PistikCalculator.Calculate(ring.Input, new FinestSteelCalculator.Infrastructure.Integrations.PistikSettings { Workstation = "T" }, "Test", new DateTime(2026, 12, 26));
        Check(ringPlan.Parts.Zip(cutPlan.Parts).All(x => x.First.MaterialQuantityKg == x.Second.MaterialQuantityKg && x.First.Operations.SequenceEqual(x.Second.Operations)),
            "faili kaudu ja otse paigutusest tuleb sama arvutus (materjali kogus, operatsioonid, ajad)");
    }
    // TruTops Calculate'i kujuga fail (väljamõeldud andmed): arvud punktiga tekstina, kaal arvuna, lehtede arv veerus C, tühi rida lõpetab.
    using (var foreignBook = new XLWorkbook())
    {
        var fw = foreignBook.Worksheets.Add("Table p. 1");
        void Row(int r, params object?[] cells) { for (int c = 0; c < cells.Length; c++) if (cells[c] is string s) fw.Cell(r, c + 1).SetValue(s); else if (cells[c] is double d) fw.Cell(r, c + 1).SetValue(d); }
        Row(1, "Part group : STAR12 / 20 S355 J2", "40.00", "4.00");
        Row(2, "Part group : STAR12 / 20 S355 J2", "20,00", "1.00");
        Row(3, "PLAAT-350", "10 / Operation: JOONEST", "0.00", "0.00", "20 S355 J2", 18.5, "200", "Näidis AS", "PLAAT-350");
        Row(4, "PLAAT-350", "20 / Operation: STAR12", "400.00", "2.00", "20 S355 J2", 18.5, "200", "Näidis AS", "PLAAT-350");
        Row(5, "PLAAT-350", "30 / Operation: KOMPL", "0.00", "0.00", "20 S355 J2", 18.5, "200", "Näidis AS", "PLAAT-350");
        Row(7, "PÄRAST TÜHJA RIDA", "20 / Operation: STAR12", "1", "1", "20 S355 J2", 1.0, "1", "Muu", "X");
        var foreign = FinestSteelCalculator.Infrastructure.Integrations.PistikExcel.ReadWorkbook(foreignBook);
        Check(foreign.CustomerName == "Näidis AS" && foreign.Input.Groups.Count == 2 && foreign.Input.Groups[0].ScrapPercent == 40 && foreign.Input.Groups[0].Cycles == 4 && foreign.Input.Groups[1].ScrapPercent == 20
              && foreign.Input.Rows.Count == 3 && foreign.Input.Rows[1] == new FinestSteelCalculator.Infrastructure.Integrations.PistikRow("PLAAT-350", 20, "STAR12", 2.0, "20 S355 J2", 18.5, 200),
            "Pistik loeb TruTopsi kujuga faili: praak % ja lehtede arv (punkt või koma), detailiread, kliendi nimi veerust H; tühi rida lõpetab");
        Check(!foreign.MayHoldSheetWeights && foreign.Input.Notes.Any(n => n.Contains("Rida 6 on tühi")), "TruTopsi kujuga fail (lehtede arv veerus C, eri praak) ei ole kahtlane; tühja rea järel välja jäänud read öeldakse");
        var foreignPlan = FinestSteelCalculator.Infrastructure.Integrations.PistikCalculator.Calculate(foreign.Input, new FinestSteelCalculator.Infrastructure.Integrations.PistikSettings { Workstation = "T" }, foreign.CustomerName, new DateTime(2026, 12, 26));
        // praak (40 × 4 + 20 × 1) / 5 = 36 %; materjal 18,5 / 0,64 = 28,91; STAR12 seadistus 20 + (5 − 1) × 10 = 60 min (üks detail saab kõik)
        Check(foreignPlan.CanSend && foreignPlan.Parts.Count == 1 && foreignPlan.Parts[0].MaterialQuantityKg == 28.91 && Math.Abs(foreignPlan.Parts[0].Operations[1].SetupMin - 60) < 1e-9 && foreignPlan.Parts[0].ArticleNumber == "NÄID261226T00001",
            "TruTopsi kujuga failist: praak 36 %, materjal 28,91 kg, pingi seadistusaeg 60 min, artiklinumber kliendi nimest");
        // Calculaatori vanema versiooni kuju: iga lehe rida eraldi (C = 1), B sama (lehe kaal 353,25 kg) ja märgist ei ole → lugeja hoiatab.
        using (var oldBook = new XLWorkbook())
        {
            var ow = oldBook.Worksheets.Add("Table p. 1");
            // Kaks eri suurusega lehte (täisleht ja jääkleht): vanas failis eri kaal samal materjalil.
            ow.Cell(1, 1).SetValue("Part group : STAR12 / 10 S355 J2"); ow.Cell(1, 2).SetValue("53,25"); ow.Cell(1, 3).SetValue("1,00");
            ow.Cell(2, 1).SetValue("Part group : STAR12 / 10 S355 J2"); ow.Cell(2, 2).SetValue("21,10"); ow.Cell(2, 3).SetValue("1,00");
            ow.Cell(3, 1).SetValue("SEIB"); ow.Cell(3, 2).SetValue("20 / Operation: STAR12"); ow.Cell(3, 4).SetValue("0,10"); ow.Cell(3, 5).SetValue("10 S355 J2"); ow.Cell(3, 6).SetValue(0.0); ow.Cell(3, 7).SetValue("5");
            var old = FinestSteelCalculator.Infrastructure.Integrations.PistikExcel.ReadWorkbook(oldBook);
            Check(old.MayHoldSheetWeights && old.Input.Notes[0].Contains("2.7.36") && old.Input.Notes[0].Contains("lehe kaal"), "märgiseta Calculaatori kujuga fail: lugeja hoiatab, et veerus B võib olla lehe kaal (vanem versioon)");
            Check(old.Input.Rows[0].NetWeightKg == 0.01 && old.Input.Notes.Any(n => n.Contains("SEIB") && n.Contains("0,01")), "failis kaal 0 → 0,01 kg ja märkus (nagu endine pistik), ei peata faili");
        }
        fw.Cell(4, 3).SetValue("1.000");
        fw.Cell(1, 2).SetValue("1.000");
        bool ambiguous = false;
        try { FinestSteelCalculator.Infrastructure.Integrations.PistikExcel.ReadWorkbook(foreignBook); } catch (InvalidDataException ex) { ambiguous = ex.Message.Contains("Rida 1") && ex.Message.Contains("tuhandeeraldaja"); }
        Check(ambiguous, "tuhandeeraldaja kujuga arv („1.000”) lehe real peatab lugemise (veerg C detailireal ei lähe arvutusse ega peata)");
        fw.Cell(1, 2).SetValue("40.00");
        fw.Cell(4, 2).SetValue("STAR12");
        bool refused = false;
        try { FinestSteelCalculator.Infrastructure.Integrations.PistikExcel.ReadWorkbook(foreignBook); } catch (InvalidDataException ex) { refused = ex.Message.Contains("Rida 4"); }
        Check(refused, "vigane operatsiooni lahter peatab lugemise ja nimetab rea");
    }

    var noNest = MonitorSheetWriter.ToPistikInput(new[] { MonitorSheetWriter.FromParts(expected, null, materials, star, "") });
    Check(noNest.Groups.Count == 0 && noNest.Rows.Count == 9 && noNest.Notes.Any(n => n.Contains("paigutus puudub")), "Pistik: paigutuseta töö – lehtede ridu ei ole, märkus ütleb, et praak on 0 %");
}

// ── Kuldfailid (2.7.16 ptk 6.1): Monitori xlsx vorm ei muutu (GoldenTests.cs) ──
GoldenTests.Run(Check);
await GoldenTests.RunHumanFactorAndExporterAsync(Check);

Console.WriteLine($"Monitor export: {passed} checks passed.");
