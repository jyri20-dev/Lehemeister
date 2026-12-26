// 2.7.31 partiid (Jüri 26.10): üks töö, mitu paksust/masinat. dotnet run -c Release --project tests/Batches
// Kontrollib WPF-ist sõltumatut osa: partii nimi, koondekspordi eelkontroll ja nestingu XML mitme partiiga (ühe partiiga fail ei muutu).
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");   // väljund ei tohi lokaadist sõltuda
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }

// ── Partii nimi ──
Check(ProductionBatches.Label(2, 15, "S355 J2", "Gaas", 20) == "Partii 2 · 15 mm S355 J2 · Gaas · 20 det.", "nimi: number, paksus, mark, masin, detailid");
Check(ProductionBatches.Label(1, 1.5, "AW5754 H22", "Star 12", 1) == "Partii 1 · 1,5 mm AW5754 H22 · Star 12 · 1 det.", "nimi: paksus komaga");
Check(ProductionBatches.Label(3, null, "", null, 0) == "Partii 3 · paksus? · 0 det.", "nimi: valimata paksus ja masin");
Check(ProductionBatches.Label(1, 6, "S355", "Star 12", 1, english: true) == "Batch 1 · 6 mm S355 · Star 12 · 1 part", "nimi inglise keeles");
Check(ProductionBatches.ShortLabel(2, 15, "S355 J2", "Gaas") == "Partii 2 · 15 mm S355 J2 · Gaas", "lühinimi ilma detailide arvuta");
Check(ProductionBatches.Thickness(0.75) == "0,75" && ProductionBatches.Thickness(10) == "10", "paksus ümardamata ja komaga");

// ── Valitud täpne laokirje (2.7.33): sama kuvanimega artiklitest jääb valitu alles ──
MaterialConfig M(string key, string mark, double t) => new() { Key = key, Mark = mark, ThicknessMm = t };
var stockList = new[] { M("jr3", "S355 JR", 3), M("j2_3", "S355 J2", 3), M("jr5", "S355 JR", 5), M("j2_5", "S355 J2", 5), M("k3", "S355 kliendi", 3) };
MaterialConfig Pick(MaterialConfig? chosen, double t) => MaterialSelection.Ranked(stockList, chosen).First(m => m.ThicknessMm == t);
Check(Pick(stockList[1], 3).Key == "j2_3", "valitud S355 J2 3 mm jääb S355 J2 3 mm");
Check(Pick(stockList[1], 5).Key == "j2_5", "paksuse vahetusel jääb sama täpne mark (S355 J2 5 mm)");
Check(Pick(null, 3).Key == MaterialSelection.Ranked(stockList, null).First(m => m.ThicknessMm == 3).Key && !Pick(null, 3).Mark.Contains("kliendi"), "valikuta: tavaline kirje enne kliendi oma");
Check(Pick(stockList[4], 3).Key == "k3" && !Pick(stockList[4], 5).Mark.Contains("kliendi"), "kliendi materjal jääb valituks; muu paksusega, mida kliendi omas pole, võetakse tavaline");
var pf = System.Text.Json.JsonSerializer.Deserialize<FinestSteelCalculator.App.Wpf.Models.ProjectFile>(System.Text.Json.JsonSerializer.Serialize(new FinestSteelCalculator.App.Wpf.Models.ProjectFile { SelectedMaterialKey = "j2_3" }))!;
Check(pf.SelectedMaterialKey == "j2_3", "projektifail hoiab täpse laokirje");
Check(!System.Text.Json.JsonSerializer.Serialize(new FinestSteelCalculator.App.Wpf.Models.ProjectFile()).Contains("SelectedMaterialKey"), "valikuta projektifaili uut välja ei kirjutata");

// ── Tihedus, mis margiga ei sobi (2.7.33) ──
foreach (var mark in new[] { "vask", "VASK CW021A", "CuOf", "CW024A / vask", "CW008A", "vask kliendi" }) Check(MaterialDensity.Expected(mark) == MaterialDensity.Copper, $"tihedus: {mark} on vask");
foreach (var mark in new[] { "Messing", "CuZn37 (messing)", "x1000x2000 CW508L messing", "MESSING CW612N", "CW508L", "Messing MS158" }) Check(MaterialDensity.Expected(mark) == MaterialDensity.Brass, $"tihedus: {mark} on messing");
foreach (var mark in new[] { "S355 J2", "DX51D+Z275", "EN1.4301 2B", "AW5754 H22", "Vedruteras C75S+ QT 300x2000mm", "HARDOX450", "DC01+ZE", "", "65G (karastatav Vedruteras )" }) Check(MaterialDensity.Expected(mark) == null, $"tihedus: „{mark}” kohta ei öelda midagi");
Check(MaterialDensity.IsDoubtful(new MaterialConfig { Mark = "vask", Density = 7.85 }) && !MaterialDensity.IsDoubtful(new MaterialConfig { Mark = "vask", Density = 8.9 })
      && MaterialDensity.IsDoubtful(new MaterialConfig { Mark = "Messing", Density = 7.85 }) && !MaterialDensity.IsDoubtful(new MaterialConfig { Mark = "Messing", Density = 8.5 })
      && !MaterialDensity.IsDoubtful(new MaterialConfig { Mark = "S355 J2", Density = 7.85 }), "tihedus: terase 7,85 vasel ja messingul on kahtlane, 8,9 ja 8,5 on korras");

// ── Pooleli töö taastefail (2.7.33) ──
string recoveryDir = Path.Combine(Path.GetTempPath(), "calc-pooleli-" + Guid.NewGuid().ToString("N"));
try
{
    var first = new WorkRecovery(recoveryDir, "101-20260101", _ => false);
    Check(first.Abandoned().Count == 0, "taastefail: kausta pole = pole midagi pakkuda");
    first.Save("{\"a\":1}"); first.Save("{\"a\":2}");
    Check(File.ReadAllText(first.CurrentPath) == "{\"a\":2}" && Directory.GetFiles(recoveryDir).Length == 1, "taastefail: teine kirjutamine asendab esimese ja ajutist faili ei jää");
    Check(first.Abandoned().Count == 0, "taastefail: oma seansi faili ei pakuta");
    Check(new WorkRecovery(recoveryDir, "202-20260101", s => s == "101-20260101").Abandoned().Count == 0, "taastefail: teise töötava programmi faili ei pakuta");
    var next = new WorkRecovery(recoveryDir, "101-20260102", _ => false);
    Check(next.Abandoned() is [{ } left] && left.FullName == first.CurrentPath, "taastefail: lõpetanud seansi töö pakutakse, ka siis, kui uus programm sai sama protsessinumbri");
    Check(new WorkRecovery(recoveryDir, WorkRecovery.ThisSession()).Abandoned().Count == 1, "taastefail: protsess, mida ei ole või mis algas hiljem, ei tööta");
    string kept = next.SetAside(next.Abandoned()[0]);
    Check(File.ReadAllText(kept) == "{\"a\":2}" && next.Abandoned().Count == 0, "taastefail: taastamata töö jääb kausta „varem” alles ja rohkem ei küsita");
    for (int i = 0; i < WorkRecovery.KeepOld + 3; i++)
    {
        var s = new WorkRecovery(recoveryDir, $"{300 + i}-20260101", _ => false);
        s.Save("{}");
        File.SetLastWriteTimeUtc(s.CurrentPath, new DateTime(2026, 1, 1).AddMinutes(i));
        next.SetAside(next.Abandoned()[0]);
    }
    Check(Directory.GetFiles(next.OldDir).Length == WorkRecovery.KeepOld && File.Exists(kept), $"taastefail: alles jäävad viimased {WorkRecovery.KeepOld}, kustutatakse vanimad");
    next.Save("{}"); next.Clear(); next.Clear();
    Check(!File.Exists(next.CurrentPath), "taastefail: salvestatud töö fail eemaldatakse");
    using (new FileStream(first.CurrentPath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
    {
        bool failed = false;
        File.WriteAllText(first.CurrentPath, "vana");
        try { WorkRecovery.WriteAtomic(first.CurrentPath, "uus"); } catch (IOException) { failed = true; }
        Check(failed && File.ReadAllText(first.CurrentPath) == "vana", "salvestus: ebaõnnestunud kirjutamine ei riku eelmist faili");
    }
}
finally { if (Directory.Exists(recoveryDir)) Directory.Delete(recoveryDir, true); }

// ── Ekspordi eelkontroll ──
var star = new MachineConfig { Id = "star12", Name = "Star 12" };
var fiber = new MachineConfig { Id = "fiber1", Name = "FIBER1", BedWidthMm = 3000, BedHeightMm = 1500 };
Part P(string name, double t, string key) => new() { Id = Guid.NewGuid().ToString("N"), Name = name, ThicknessMm = t, MaterialKey = key, Quantity = 1,
    WidthMm = 100, HeightMm = 50, Outlines = new() { new() { new(0, 0), new(100, 0), new(100, 50), new(0, 50) } } };
NestSheet Sheet(double w, double h, params Part[] parts) => new() { Width = w, Height = h, SheetName = $"{w}x{h}",
    PlacedParts = parts.Select((p, i) => new PlacedPart { Part = p, X = 10 + i * 120, Y = 10, Width = p.WidthMm, Height = p.HeightMm }).ToList() };

var p6 = P("A6", 6, "s355_6");
var p15 = P("B15", 15, "s355_15");
var ok = new List<ProductionBatches.ExportInput>
{
    new("Partii 1", star, new[] { p6 }, new[] { Sheet(3000, 1500, p6) }),
    new("Partii 2", fiber, new[] { p15 }, new[] { Sheet(3000, 1500, p15) }),
};
Check(ProductionBatches.ExportProblems(ok, requireNest: true).Count == 0, "korras partiid: vigu pole");

var bad = new List<ProductionBatches.ExportInput>
{
    new("Partii 1", null, new[] { P("X", 6, "s355_6") }, Array.Empty<NestSheet>()),
    new("Partii 2", star, new[] { P("Y", 0, ""), P("Z", 10, "") }, Array.Empty<NestSheet>()),
    new("Partii 3", fiber, new[] { p15 }, new[] { Sheet(6000, 2000, p15) }),
    new("Partii 4", null, Array.Empty<Part>(), Array.Empty<NestSheet>()),   // tühi partii: vahele
};
var problems = ProductionBatches.ExportProblems(bad, requireNest: false);
Check(problems.Any(p => p == "Partii 1: masin on valimata"), "puuduv masin: " + string.Join(" | ", problems));
Check(problems.Any(p => p == "Partii 2: paksus puudub: Y"), "puuduv paksus");
Check(problems.Any(p => p.StartsWith("Partii 2: materjal puudub") && p.EndsWith(": Z")), "puuduv materjal (paksus on, materjali võtit pole)");
Check(problems.Any(p => p.StartsWith("Partii 3: 1 lehte ületab masina „FIBER1” tööala 3000 × 1500")), "leht ei mahu partii masina lauale (fiiber 3000×1500, leht 6000×2000)");
Check(!problems.Any(p => p.StartsWith("Partii 4")), "tühi partii ei anna viga");
Check(problems.Count == 4, $"täpselt 4 viga: {problems.Count}");

var twinStar = new MachineConfig { Id = "star12", Name = "Star 12", TwinLine = true };
var noTwin = new MachineConfig { Id = "gaas", Name = "Gaas", BedWidthMm = 6000, BedHeightMm = 2500 };
var twin = new List<ProductionBatches.ExportInput>
{
    new("Partii 1", twinStar, new[] { p6 }, new[] { Sheet(3000, 1500, p6) }, TwinLineLayout: true),
    new("Partii 2", noTwin, new[] { p15 }, new[] { Sheet(3000, 1500, p15) }, TwinLineLayout: true),
};
Check(ProductionBatches.ExportProblems(twin, requireNest: true).SequenceEqual(new[]
    { "Partii 2: paigutus on TwinLine'iga, aga masin „Gaas” TwinLine'i ei luba – nesti partii uuesti" }),
    "TwinLine paigutus masinal, mis seda ei luba: viga ainult selle partii kohta");

var notNested = new List<ProductionBatches.ExportInput>
{
    new("Partii 1", star, new[] { p6 }, new[] { Sheet(3000, 1500, p6) }),
    new("Partii 2", star, new[] { P("C", 10, "s355_10") }, Array.Empty<NestSheet>()),
};
Check(ProductionBatches.NotNested(notNested).SequenceEqual(new[] { "Partii 2" }), "nestimata partii leitakse (Nestingu ekspordi kinnituseks)");
Check(ProductionBatches.ExportProblems(notNested, requireNest: true).Count == 0, "osaliselt nestitud partiid: Nestingu eksport lubatud (nestimata partii jääb välja)");
Check(ProductionBatches.ExportProblems(new[] { notNested[1] }, requireNest: true).SequenceEqual(new[] { "Ühtegi partiid pole veel nestitud." }),
    "Nestingu eksport ilma ühegi nestita: viga");

// ── Nestingu XML: üks partii = vana fail, mitu partiid = üks fail kõigi lehtedega ──
string Stable(XDocument doc)
{
    doc.Root!.Attribute("created_at")!.Value = "X";
    return doc.ToString(SaveOptions.DisableFormatting);
}
var s6 = Sheet(3000, 1500, p6, p6); s6.Index = 0;
var s6b = Sheet(3000, 1500, p6); s6b.Index = 1; s6b.RepeatCount = 2;
var s15 = Sheet(2500, 1250, p15); s15.Index = 0;

string tmp = Path.Combine(Path.GetTempPath(), $"batches-{Guid.NewGuid():N}");
Directory.CreateDirectory(tmp);
try
{
    string oldPath = NestingXmlExportService.Export(Path.Combine(tmp, "old.xml"), new List<NestSheet> { s6, s6b });
    string newPath = NestingXmlExportService.Export(Path.Combine(tmp, "new.xml"),
        new List<NestingXmlBatch> { new("Partii 1", "Star 12", "STAR12", new List<NestSheet> { s6, s6b }) });
    Check(Stable(XDocument.Load(oldPath)) == Stable(XDocument.Load(newPath)), "XML: ühe partiiga fail on sama mis vanal ekspordil (partii atribuute pole)");

    var multi = NestingXmlExportService.Build(new List<NestingXmlBatch>
    {
        new("Partii 1 · 6 mm S355", "Star 12", "STAR12", new List<NestSheet> { s6, s6b }),
        new("Partii 2 · 10 mm", "Gaas", "GAAS", Array.Empty<NestSheet>()),           // nestimata: välja
        new("Partii 3 · 15 mm S355", "Gaas", "GAAS", new List<NestSheet> { s15 }),
    });
    var root = multi.Root!;
    var sheetEls = root.Elements("sheet").ToList();
    Check(root.Attribute("batch_count")?.Value == "2" && root.Attribute("sheet_count")?.Value == "3", "XML: 2 nestitud partiid, 3 lehte ühes failis");
    Check(root.Attribute("produced_sheet_count")?.Value == "4" && root.Attribute("produced_part_count")?.Value == "5",
        "XML: toodetud lehed (1 + 2 + 1) ja detailid (2 + 1×2 + 1) üle kõigi partiide");
    Check(sheetEls.Select(e => e.Attribute("index")!.Value).SequenceEqual(new[] { "1", "2", "3" }), "XML: lehtede numbrid jooksevad partiide üle läbi");
    Check(sheetEls.Select(e => e.Attribute("batch")!.Value).SequenceEqual(new[] { "1", "1", "3" }), "XML: partii number nagu programmis (nestimata partii 2 jäi välja)");
    Check(sheetEls[2].Attribute("machine")!.Value == "Gaas" && sheetEls[2].Attribute("machine_code")!.Value == "GAAS"
        && sheetEls[2].Attribute("thickness_mm")!.Value == "15" && sheetEls[2].Attribute("batch_name")!.Value == "Partii 3 · 15 mm S355",
        "XML: lehel partii masin, kood, paksus ja nimi");
    Check(sheetEls[2].Elements("placed_part").Single().Attribute("thickness_mm")!.Value == "15"
        && sheetEls[0].Elements("placed_part").All(p => p.Attribute("thickness_mm")!.Value == "6"), "XML: detailide paksused oma partii järgi");
}
finally { Directory.Delete(tmp, recursive: true); }

// ── Projektifail: mitu partiid samas failis, vana fail = üks partii ──
{
    var opts = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
    var active = new FinestSteelCalculator.App.Wpf.Models.ProjectFile { MachineId = "star12", SelectedThicknessMm = 6, ClientName = "Klient OÜ",
        Rows = new() { new() { Id = "a", Name = "A6", Thickness = 6, Quantity = 10 } } };
    var other = new FinestSteelCalculator.App.Wpf.Models.ProjectFile { MachineId = "gaas", SelectedThicknessMm = 15,
        Rows = new() { new() { Id = "c", Name = "C15", Thickness = 15, Quantity = 20 } } };
    active.Batches = new() { null, other };
    active.ActiveBatchIndex = 0;
    string json = System.Text.Json.JsonSerializer.Serialize(active, opts);
    var back = System.Text.Json.JsonSerializer.Deserialize<FinestSteelCalculator.App.Wpf.Models.ProjectFile>(json)!;
    Check(back.Batches!.Count == 2 && back.Batches[0] == null && back.ActiveBatchIndex == 0, "projekt: 2 partiid, aktiivse koht null (aktiivne = faili enda väljad)");
    Check(back.MachineId == "star12" && back.SelectedThicknessMm == 6 && back.Rows.Single().Name == "A6", "projekt: aktiivne partii faili ülemistel väljadel (vanem programm avab selle)");
    Check(back.Batches[1]!.MachineId == "gaas" && back.Batches[1]!.SelectedThicknessMm == 15 && back.Batches[1]!.Rows.Single().Quantity == 20,
        "projekt: teine partii oma masina, paksuse ja ridadega");
    var old = System.Text.Json.JsonSerializer.Deserialize<FinestSteelCalculator.App.Wpf.Models.ProjectFile>("{\"MachineId\":\"star12\",\"Rows\":[]}")!;
    Check(old.Batches == null && old.ActiveBatchIndex == 0, "projekt: vanas failis partiisid pole (= üks partii)");
    var single = new FinestSteelCalculator.App.Wpf.Models.ProjectFile { MachineId = "star12" };
    string singleJson = System.Text.Json.JsonSerializer.Serialize(single);
    Check(!singleJson.Contains("Batches") && !singleJson.Contains("ActiveBatchIndex"), "projekt: ühe partiiga fail on vana vormiga (partiide välju ei kirjutata)");
}

Console.WriteLine($"Batches: {passed} checks passed.");
