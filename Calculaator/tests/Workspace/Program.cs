using FinestSteelCalculator.App.Wpf.Services;
// 2.7.31 tööala rework (Lehe kiri 26.10). dotnet run -c Release --project tests/Workspace
// Kontrollib WPF-ist sõltumatut osa: ladumise suund (X/Y), pikem külg piki lehte, materjalikulu nelja lõikeviisiga, töökavad ja Alt+G marsruut.
using System.Globalization;
using System.Text;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("et-EE");
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }
bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;

Part Box(string name, double w, double h) => new() { Id = name, Name = name, WidthMm = w, HeightMm = h, ThicknessMm = 10, Quantity = 1, MaterialKey = "S355",
    Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } } };

// ── 3.2 Pikem külg piki lehte ──
var wide = Box("pikk", 1800, 400);
var tall = Box("kõrge", 300, 1200);
var square = Box("ruut", 500, 500);
var off = new NestRules(10, 10);
var on = off with { LongSideAlongSheet = true, SheetLongAxisX = true };
Check(AngleRanges.IsAll(off.AnglesFor(wide)), "pikem külg väljas: kõik nurgad lubatud");
Check(on.AnglesFor(wide).Select(r => r.Start).SequenceEqual(new double[] { 0, 180 }), "lai detail laial lehel: ainult 0° ja 180°");
Check(on.AnglesFor(tall).Select(r => r.Start).SequenceEqual(new double[] { 90, 270 }), "kõrge detail laial lehel: ainult 90° ja 270° (pikk külg piki X-i)");
Check(AngleRanges.IsAll(on.AnglesFor(square)), "ruut jääb vabaks");
var portrait = on with { SheetLongAxisX = false };
Check(portrait.AnglesFor(wide).Select(r => r.Start).SequenceEqual(new double[] { 90, 270 }), "kõrgel lehel: lai detail pööratakse püsti");
var grain = Box("kiud", 1800, 400); grain.AllowedAngles = "0±10";
Check(on.AnglesFor(grain).Select(r => r.Start).SequenceEqual(new double[] { 0 }), "kasutaja nurgavahemik (0±10) jääb kehtima: ainult 0°");
var only90 = Box("90", 1800, 400); only90.AllowedAngles = "90";
Check(on.AnglesFor(only90).Single().Start == 90, "kui pikk-külg-nurk ei ole kasutaja vahemikus, kehtib kasutaja vahemik");
var cand = NestAngles.Candidates(wide.Outlines, 90, on.AnglesFor(wide));
Check(cand.SequenceEqual(new[] { 0, 180 }), "nurgakandidaadid mootorile: 0 ja 180");

// ── 3.1 Ladumise suund ──
var opts = new[] { (3000.0, 1500.0, "3000×1500") };
NestLayingScope.Direction = NestLayingDirection.Auto;
Check(PackingSolverNestingService.LeftoverMode(opts) == "left", "Auto laial lehel: senine (veerud, jääk paremal)");
NestLayingScope.Direction = NestLayingDirection.X;
Check(PackingSolverNestingService.LeftoverMode(opts) == "bottom", "X: read vasakult paremale (jääk üleval)");
string json = PackingSolverNestingService.BuildInstanceJson(new List<PackingSolverNestingService.ItemType>(), opts, 10, 10, 1, PackingSolverNestingService.LeftoversObjective);
Check(json.Contains("\"leftover_mode\":\"bottom\""), "mootori sisendis leftover_mode = bottom");
NestLayingScope.Direction = NestLayingDirection.Y;
Check(PackingSolverNestingService.LeftoverMode(new[] { (1500.0, 3000.0, "püsti") }) == "left", "Y kõrgel lehel: veerud (jääk paremal)");
NestLayingScope.Direction = NestLayingDirection.Auto;
Check(PackingSolverNestingService.LeftoverMode(new[] { (1500.0, 3000.0, "püsti") }) == "bottom", "Auto kõrgel lehel: senine (bottom)");

NestSheet Sheet(double w, double h, bool? alongX, params (double X, double Y, double W, double H)[] boxes) => new()
{
    Width = w, Height = h, RemnantAlongX = alongX,
    PlacedParts = boxes.Select((b, i) => new PlacedPart { Part = Box("p" + i, b.W, b.H), X = b.X, Y = b.Y, Width = b.W, Height = b.H }).ToList()
};
// Kaks pikka detaili ridadena all (X-suund): jääk peab olema ülemine riba.
var rows = Sheet(3000, 1500, false, (10, 10, 1800, 400), (10, 420, 1800, 400));
var remnantRows = SheetRemnant.Of(rows, 10);
Check(!remnantRows.AlongX && Near(remnantRows.UsedLength, 830) && Near(remnantRows.Width, 3000) && Near(remnantRows.Height, 670),
    $"X-suund: jääk on ülemine riba 3000×670 ({remnantRows.Text})");
var cols = Sheet(3000, 1500, null, (10, 10, 400, 1200), (420, 10, 400, 1200));
var remnantCols = SheetRemnant.Of(cols, 10);
Check(remnantCols.AlongX && Near(remnantCols.Width, 2170), $"Auto laial lehel: jääk paremal 2170×1500 ({remnantCols.Text})");

// ── 3.3 Materjalikulu (trimoff) ──
// Leht 3000×1500, detailid: 1800×400 all, 600×300 selle peal (astmeline erineb ristkülikust).
var stair = Sheet(3000, 1500, false, (10, 10, 1800, 400), (10, 420, 600, 300));
double g = 10;
var none = SheetConsumption.Of(stair, g, TrimMode.NoRemainder);
Check(Near(none.ConsumedArea, 3000 * 1500) && Near(none.RemnantArea, 0), "Jääki ei arvestata: kogu leht on kulu");
var two = SheetConsumption.Of(stair, g, TrimMode.TwoCommonCuts);
Check(Near(two.ConsumedArea, 1820 * 730), $"Kaks lõiget: kulu = 1820 × 730 ({two.ConsumedArea})");
var one = SheetConsumption.Of(stair, g, TrimMode.OneCommonCut);
// X-riba: 1820 × 1500 = 2 730 000; Y-riba: 3000 × 730 = 2 190 000 → Y-riba (suurem jääk).
Check(one.CutAlongX == false && Near(one.ConsumedArea, 3000 * 730), $"Üks lõige: valib suurema jäägi (ülemine riba) ({one.ConsumedArea})");
var graded = SheetConsumption.Of(stair, g, TrimMode.Graded);
// Ridadena: riba 0…420 (esimene detail 10−10 … 410+10) ulatub 1820-ni; riba 420…730 ulatub 620-ni.
double expectGraded = 420 * 1820 + (730 - 420) * 620;
Check(Near(graded.ConsumedArea, expectGraded), $"Astmeline: {graded.ConsumedArea} = {expectGraded}");
Check(graded.ConsumedArea < two.ConsumedArea && two.ConsumedArea < one.ConsumedArea && one.ConsumedArea < none.ConsumedArea,
    "järjestus: astmeline < kaks lõiget < üks lõige < kogu leht");
double partArea = 1800 * 400 + 600 * 300;
Check(Near(graded.ScrapArea, expectGraded - partArea) && Near(graded.RemnantArea + graded.ConsumedArea, 3000 * 1500), "praak = kulu − detailid; jääk + kulu = leht");
var empty = SheetConsumption.Of(new NestSheet { Width = 3000, Height = 1500 }, g, TrimMode.Graded);
Check(Near(empty.ConsumedArea, 0) && Near(empty.RemnantArea, 4_500_000), "tühi leht: kulu 0");
Check(SheetConsumption.Label(TrimMode.Graded) == "Astmeline" && SheetConsumption.Label(TrimMode.TwoCommonCuts, true) == "Two common cuts", "lõikeviiside nimed");
// 2.7.32 (kiri p 3.3): materjalikulu kg statistikasse: kulu × paksus × tihedus, korduv leht × RepeatCount (Monitori veerg B on täislehe kaal; praak % on Kalkulatsiooni Excelis).
double Kg(TrimMode m) => NestMaterialUse.ConsumedWeightKg(stair, new NestTrimRule(m, g), 10, 7.85);
Check(Near(Kg(TrimMode.NoRemainder), 4.5 * 0.010 * 7850) && Near(Kg(TrimMode.TwoCommonCuts), 1820 * 730 / 1e6 * 0.010 * 7850)
      && Near(Kg(TrimMode.Graded), expectGraded / 1e6 * 0.010 * 7850),
    $"kulu kg: kogu leht {Kg(TrimMode.NoRemainder):0.##} kg, kaks lõiget {Kg(TrimMode.TwoCommonCuts):0.##} kg, astmeline {Kg(TrimMode.Graded):0.##} kg");
stair.RepeatCount = 3;
Check(Near(NestMaterialUse.ConsumedArea(new[] { stair, new NestSheet { Width = 3000, Height = 1500 } }, new NestTrimRule(TrimMode.TwoCommonCuts, g)), 3 * 1820 * 730),
    "kulu m² kõigil lehtedel: korduv leht × 3, tühi leht ei kulu");
stair.RepeatCount = 1;

// ── 3.3 Astmelise jäägi joonis: ristkülikud = astmeline jääk, ei kattu detailide ümbrise + vahega ──
bool HitsPart((double X, double Y, double Width, double Height) r, PlacedPart p, double gg)
    => r.X < p.X + p.Width + gg - 1e-6 && r.X + r.Width > p.X - gg + 1e-6 && r.Y < p.Y + p.Height + gg - 1e-6 && r.Y + r.Height > p.Y - gg + 1e-6;
foreach (var (gradedName, gradedSheet) in new[] {
    ("read (X)", stair),
    ("veerud (Auto laial lehel)", Sheet(3000, 1500, null, (10, 10, 400, 1200), (420, 10, 300, 500), (420, 520, 300, 300), (1000, 10, 200, 200))),
    ("kõrge leht", Sheet(1500, 3000, null, (10, 10, 1400, 300), (10, 330, 500, 800), (700, 400, 300, 300))),
    ("vahedega read", Sheet(3000, 1500, false, (10, 10, 2000, 100), (10, 400, 900, 200), (1500, 400, 300, 50))) })
{
    var rects = SheetConsumption.GradedRemnant(gradedSheet, g);
    double rectArea = rects.Sum(r => r.Width * r.Height), remnantArea = SheetConsumption.Of(gradedSheet, g, TrimMode.Graded).RemnantArea;
    Check(Near(rectArea, remnantArea, 1e-3), $"astmeline jääk {gradedName}: ristkülikud {rectArea:0} = jääk {remnantArea:0}");
    Check(rects.All(r => r.Width > 0 && r.Height > 0 && r.X >= 0 && r.Y >= 0 && r.X + r.Width <= gradedSheet.Width + 1e-9 && r.Y + r.Height <= gradedSheet.Height + 1e-9)
        && !rects.Any(r => gradedSheet.PlacedParts.Any(p => HitsPart(r, p, g))), $"astmeline jääk {gradedName}: lehel ja detailide ümbrisest + vahest väljas");
    Check(!rects.SelectMany((a, i) => rects.Skip(i + 1).Select(b => (a, b))).Any(t => t.a.X < t.b.X + t.b.Width - 1e-9 && t.b.X < t.a.X + t.a.Width - 1e-9
        && t.a.Y < t.b.Y + t.b.Height - 1e-9 && t.b.Y < t.a.Y + t.a.Height - 1e-9), $"astmeline jääk {gradedName}: ristkülikud ei kattu");
}
Check(SheetConsumption.GradedRemnant(new NestSheet { Width = 3000, Height = 1500 }, g).Single() == (0, 0, 3000, 1500), "tühi leht: kogu leht on jääk");

// ── Kiri v2 (Jüri 08.11): praak % = (kuluv materjal − detailide netopind) / kuluv materjal × 100 – kirja näited ──
{
    // 500 × 500 detail lehe nurgas (servavaru 10), vahe 10, leht 3000 × 1500, kaks lõiget: kulu 520 × 520 = 270 400 mm² (kirja pildil
    // „Jääk 2480 × 1500 mm · 4,23 m²” = 4,5 − 0,2704).
    Part Hollow(double outer, double hole)
    {
        var p = Box("ava", outer, outer);
        double o = (outer - hole) / 2;
        p.Outlines.Add(new() { new(o, o), new(o + hole, o), new(o + hole, o + hole), new(o, o + hole) });
        return p;
    }
    NestSheet One(Part p) => new() { Width = 3000, Height = 1500, PlacedParts = new() { new PlacedPart { Part = p, X = 10, Y = 10, Width = p.WidthMm, Height = p.HeightMm } } };
    var solid = SheetConsumption.Of(One(Box("täis", 500, 500)), 10, TrimMode.TwoCommonCuts);
    var hollow = SheetConsumption.Of(One(Hollow(500, 400)), 10, TrimMode.TwoCommonCuts);
    Check(Near(solid.ConsumedArea, 520 * 520) && Near(solid.ScrapPct, (270_400 - 250_000) / 270_400.0 * 100) && Math.Abs(solid.ScrapPct - 7.5) < 0.1,
        $"kiri v2: seest täis 500 × 500 detail → praak {solid.ScrapPct:0.00} % (kiri: 7,5 %)");
    Check(Near(hollow.PartArea, 250_000 - 160_000) && Near(hollow.ScrapPct, (270_400 - 90_000) / 270_400.0 * 100) && Math.Abs(hollow.ScrapPct - 66.67) < 0.1,
        $"kiri v2: seest tühi (400 × 400 ava) detail → praak {hollow.ScrapPct:0.00} % (kiri: 66,67 %), auk on praak");
    // Kirja esimene paigutus (0,5 AW1050 3000 × 1500, üks auguga „lill”, kaks lõiget): kasutatud 437 × 428 mm, kulu 0,187 m², täituvus 2,5 %
    // (detailid ≈ 0,1125 m²) → praak ≈ 40 % (TruTops 41,6 %; vahe tuleb ekraani ümardusest ja TruTopsi jäägi ristküliku servast).
    var flower = Box("lill", 417, 408);
    flower.SourceMeta["net_area_mm2"] = 112_500.0;
    var first = SheetConsumption.Of(One(flower), 10, TrimMode.TwoCommonCuts);
    Check(Near(first.ConsumedArea, 437 * 428) && Math.Abs(first.ScrapPct - 39.85) < 0.05 && first.ScrapPct is > 38 and < 42,
        $"kiri v2: esimene paigutus (kaks lõiget) → praak {first.ScrapPct:0.0} % (TruTops 41,6 %)");
    var firstOne = SheetConsumption.Of(One(flower), 10, TrimMode.OneCommonCut);
    Check(Near(firstOne.ConsumedArea, 437 * 1500) && Math.Abs(firstOne.ScrapPct - 82.84) < 0.05,
        $"kiri v2: sama paigutus ühe lõikega (kulu 0,655 m², praak 0,543 m² nagu kirja pildil) → praak {firstOne.ScrapPct:0.0} %");
    // 355,5 oli 10 mm lehe kaal (3000 × 1500 × 10 mm × 7,9 g/cm³), mitte praak: praak ei ole kunagi üle 100 % ega alla 0.
    var heavy = One(Box("täis", 500, 500));
    Check(Near(4.5 * 0.010 * 7900, 355.5)
          && new[] { TrimMode.OneCommonCut, TrimMode.TwoCommonCuts, TrimMode.Graded, TrimMode.NoRemainder }.All(m =>
              SheetConsumption.Of(heavy, 10, m).ScrapPct is >= 0 and <= 100 && SheetConsumption.Of(heavy, 10, m, 300).ScrapPct is >= 0 and <= 100)
          && Near(SheetConsumption.Of(heavy, 10, TrimMode.NoRemainder).ScrapPct, (4_500_000 - 250_000) / 4_500_000.0 * 100)
          && SheetConsumption.Of(new NestSheet { Width = 3000, Height = 1500 }, 10, TrimMode.TwoCommonCuts).ScrapPct == 0,
        "kiri v2: praak % on alati 0…100 (355,5 = 10 mm lehe kaal kg); kogu leht 94,4 %, tühi leht 0");
    // Kogu töö: pindalaga kaalutud (Σ praak / Σ kulu), korduv leht × RepeatCount.
    var twice = One(Box("täis", 500, 500)); twice.RepeatCount = 2;
    var totals = NestMaterialUse.Totals(new[] { twice, One(Hollow(500, 400)) }, new NestTrimRule(TrimMode.TwoCommonCuts, 10));
    Check(Near(totals.ScrapPct, (2 * 20_400 + 180_400) / (3 * 270_400.0) * 100) && Near(totals.ConsumedArea, 3 * 270_400),
        $"kiri v2: kogu töö praak {totals.ScrapPct:0.00} % = Σ praak / Σ kulu (korduv leht kaks korda)");
    Check(Near(NestMaterialUse.ScrapPctOf(0, 5), 0) && Near(NestMaterialUse.ScrapPctOf(100, 150), 100), "kiri v2: praak % piiratud 0…100");
}

// ── Kiri v2 (omaniku otsus 08.11): praak % on Kalkulatsiooni Exceli lehel „Nesting” oma veerus, mitte Monitori „Table p. 1” veerus B ──
{
    Part Ring(double outer, double hole)
    {
        var p = Box("ava", outer, outer);
        double o = (outer - hole) / 2;
        p.Outlines.Add(new() { new(o, o), new(o + hole, o), new(o + hole, o + hole), new(o, o + hole) });
        return p;
    }
    NestSheet Single(Part p, int repeat) => new() { Width = 3000, Height = 1500, SheetName = "3000×1500", RepeatCount = repeat,
        PlacedParts = new() { new PlacedPart { Part = p, X = 10, Y = 10, Width = p.WidthMm, Height = p.HeightMm } } };
    var twoCuts = new NestTrimRule(TrimMode.TwoCommonCuts, 10, 300);
    var oneSolid = Single(Box("TÄIS", 500, 500), 2);
    var oneHollow = Single(Ring(500, 400), 1);
    using (var wb = new ClosedXML.Excel.XLWorkbook())
    {
        double total = NestingScrapSheet.Write(wb, new List<(NestSheet, string?, NestTrimRule)> { (oneSolid, null, twoCuts), (oneHollow, null, twoCuts) });
        var ws = wb.Worksheet(NestingScrapSheet.SheetName);
        Check(ws.Cell(1, 4).GetString() == "Praak % / Scrap %" && ws.Cell(1, 9).IsEmpty() && ws.Cell(2, 4).GetDouble() == 7.54 && ws.Cell(3, 4).GetDouble() == 66.72
              && ws.Cell(2, 6).GetDouble() == 2 && ws.Cell(2, 8).GetString() == "TÄIS",
            $"kiri v2: Exceli leht „Nesting” – veerg D „Praak % / Scrap %” lehtede kaupa 7,54 / 66,72 ({ws.Cell(2, 4).GetDouble()} / {ws.Cell(3, 4).GetDouble()})");
        double expect = (2 * 20_400 + 180_400) / (3 * 270_400.0) * 100;
        Check(ws.Cell(4, 1).GetString() == "Praak kokku %" && Near(total, expect) && ws.Cell(4, 4).GetDouble() == Math.Round(expect, 2)
              && ws.Cell(5, 1).GetString().Contains("veerg B on sama praak %"),
            $"kiri v2: „Praak kokku %” = Σ praak / Σ kulu (korduv leht kaks korda) = {total:0.00} %; 2.7.37: selgitus ütleb, et Monitori veerg B on sama praak %");
    }
    using (var wb = new ClosedXML.Excel.XLWorkbook())
    {
        // Mitu partiid: iga partii oma reegliga; „Partii” on viimane veerg (9), mitte enam 6.
        NestingScrapSheet.Write(wb, new List<(NestSheet, string?, NestTrimRule)> { (oneSolid, "Partii 1", twoCuts), (oneHollow, "Partii 2", NestingScrapSheet.WholeSheet) });
        var ws = wb.Worksheet(NestingScrapSheet.SheetName);
        Check(ws.Cell(1, 9).GetString() == "Partii" && ws.Cell(2, 9).GetString() == "Partii 1" && ws.Cell(3, 9).GetString() == "Partii 2"
              && ws.Cell(1, 6).GetString() == "Kordusi" && ws.Cell(3, 4).GetDouble() == Math.Round((4_500_000 - 90_000) / 4_500_000.0 * 100, 2)
              && ws.Cell(5, 1).GetString().Contains("iga partii oma"),
            "kiri v2: mitme partiiga leht „Nesting” – veerg „Partii” on 9., iga partii praak oma jäägi reegliga");
    }
}

// ── Kiri v2: kitsas jääk (alla jäägi miinimum laiuse, vaikimisi 300 mm) ei ole jääk – see on kulu ja praak ──
{
    Check(SheetConsumption.DefaultMinRemnantMm == 300 && new AppSettings().NestMinRemnantMm == 300, "kiri v2: jäägi miinimum laius vaikimisi 300 mm (seade)");
    // Kirja pilt: 6000 × 2500 lehel jääb üles 50 mm riba (üks lõige) – seda ei arvestata materjali kulust maha.
    var strip50 = Sheet(6000, 2500, null, (10, 10, 5980, 2430));
    var keep = SheetConsumption.Of(strip50, 10, TrimMode.OneCommonCut);
    var drop = SheetConsumption.Of(strip50, 10, TrimMode.OneCommonCut, 300);
    Check(Near(keep.RemnantArea, 6000 * 50) && Near(drop.RemnantArea, 0) && Near(drop.ConsumedArea, 6000 * 2500) && Near(drop.NarrowRemnantArea, 6000 * 50)
          && drop.ScrapPct > keep.ScrapPct && SheetConsumption.RemnantRects(strip50, 10, TrimMode.OneCommonCut, 300).Count == 0
          && SheetConsumption.RemnantRects(strip50, 10, TrimMode.OneCommonCut).Count == 1,
        $"kiri v2: 50 mm riba on miinimumiga 300 mm praak (kulu = kogu leht, jääki ei joonistata); ilma miinimumita jääk {keep.RemnantArea / 1e6:0.00} m²");
    // Ülevaatus: üks lõige valib suuna pärast kitsa jäägi reeglit – 1500 × 3000 leht, detail 1190 × 2480: 290 mm parem riba on praak,
    // kasutatav on ülemine 1500 × 500 riba → kulu 1500 × 2500 = 3,75 m², praak ≈ 21 % (enne valis 290 mm riba: kulu 4,5 m², 34,4 %).
    var tallSheet = Sheet(1500, 3000, null, (10, 10, 1190, 2480));
    var tallCut = SheetConsumption.Of(tallSheet, 10, TrimMode.OneCommonCut, 300);
    Check(tallCut.CutAlongX == false && Near(tallCut.ConsumedArea, 1500 * 2500) && Near(tallCut.RemnantArea, 1500 * 500) && Near(tallCut.NarrowRemnantArea, 0)
          && Math.Abs(tallCut.ScrapPct - (3_750_000 - 1190 * 2480) / 3_750_000.0 * 100) < 1e-9 && tallCut.ScrapPct < 22
          && SheetConsumption.Of(tallSheet, 10, TrimMode.OneCommonCut).CutAlongX == true
          && SheetConsumption.RemnantRects(tallSheet, 10, TrimMode.OneCommonCut, 300).SequenceEqual(new[] { (0.0, 2500.0, 1500.0, 500.0) }),
        $"kiri v2 (ülevaatus): üks lõige 1500 × 3000 lehel – kasutatav 1500 × 500 riba, mitte kitsas 290 mm (praak {tallCut.ScrapPct:0.0} %)");
    // Kaks lõiget, lai L-jääk: miinimum ei muuda midagi (parem riba 2480 × 1500, ülemine tükk 520 × 980).
    var wideL = Sheet(3000, 1500, null, (10, 10, 500, 500));
    var l0 = SheetConsumption.Of(wideL, 10, TrimMode.TwoCommonCuts); var l300 = SheetConsumption.Of(wideL, 10, TrimMode.TwoCommonCuts, 300);
    Check(Near(l0.ConsumedArea, l300.ConsumedArea) && Near(l300.NarrowRemnantArea, 0)
          && SheetConsumption.RemnantRects(wideL, 10, TrimMode.TwoCommonCuts, 300).SequenceEqual(new[] { (520.0, 0.0, 2480.0, 1500.0), (0.0, 520.0, 520.0, 980.0) }),
        "kiri v2: kaks lõiget, kõik jäägi tükid ≥ 300 mm → kulu sama, L-jääk sama");
    // Ülemine tükk 520 × 180 (alla 300) ei mahu ühtegi 300 × 300 ristkülikusse → praak; parem riba jääb.
    var lowTop = Sheet(3000, 1500, null, (10, 10, 500, 1300));
    var t300 = SheetConsumption.Of(lowTop, 10, TrimMode.TwoCommonCuts, 300);
    Check(Near(t300.NarrowRemnantArea, 520 * 180) && Near(t300.ConsumedArea, 520 * 1500)
          && SheetConsumption.RemnantRects(lowTop, 10, TrimMode.TwoCommonCuts, 300).SequenceEqual(new[] { (520.0, 0.0, 2480.0, 1500.0) }),
        $"kiri v2: kaks lõiget, ülemine 180 mm tükk on praak ({t300.NarrowRemnantArea / 1e6:0.0000} m²)");
    // Parem riba 180 mm (alla 300): selle alumine osa (180 × 520) on praak, ülemine osa kuulub laia ülemise jäägi (3000 × 980) sisse.
    var narrowRight = Sheet(3000, 1500, null, (10, 10, 2800, 500));
    var r300 = SheetConsumption.Of(narrowRight, 10, TrimMode.TwoCommonCuts, 300);
    Check(Near(r300.NarrowRemnantArea, 180 * 520) && Near(r300.RemnantArea, 3000 * 980)
          && SheetConsumption.RemnantRects(narrowRight, 10, TrimMode.TwoCommonCuts, 300).SequenceEqual(new[] { (0.0, 520.0, 3000.0, 980.0) }),
        "kiri v2: kaks lõiget, kitsa parema riba all olev osa on praak, ülemine jääk 3000 × 980 jääb");
    // Astmeline (miinimum 1000): 600 mm detaili kohal olev 620 × 770 tükk on liiga madal (770 < 1000) → praak 477 400 mm².
    var st1000 = SheetConsumption.Of(stair, g, TrimMode.Graded, 1000);
    var stRects = SheetConsumption.RemnantRects(stair, g, TrimMode.Graded, 1000);
    Check(Near(st1000.NarrowRemnantArea, 620 * 770) && Near(st1000.RemnantArea, 420 * 1180 + 1080 * 2380)
          && Near(stRects.Sum(r => r.Width * r.Height), st1000.RemnantArea, 1e-3) && !stRects.Any(r => stair.PlacedParts.Any(p => HitsPart(r, p, g))),
        $"kiri v2: astmeline + miinimum 1000 mm: kitsas tükk praagiks, joonis = jääk ({st1000.RemnantArea / 1e6:0.000} m²)");
    Check(Near(SheetConsumption.Of(stair, g, TrimMode.Graded, 300).ConsumedArea, graded.ConsumedArea), "kiri v2: astmeline + 300 mm: kõik tükid piisavalt laiad, kulu sama");
    // Jäägi tükid ei kattu ja on detailidest väljas kõigi lõikeviiside ja miinimumidega; pindala = RemnantArea. (Üksik tükk võib olla
    // kitsam kui miinimum, kui see on osa laiemast jäägist – nt astmelise trepi madal aste või L-jäägi ülemine tükk.)
    foreach (var (nm, sh) in new[] { ("trepp", stair), ("L", lowTop), ("parem", narrowRight), ("täis", strip50), ("veerud", Sheet(3000, 1500, null, (10, 10, 400, 1200), (420, 10, 300, 500), (420, 520, 300, 300))) })
        foreach (var mode in new[] { TrimMode.OneCommonCut, TrimMode.TwoCommonCuts, TrimMode.Graded })
            foreach (var min in new[] { 0.0, 300, 700 })
            {
                var rr = SheetConsumption.RemnantRects(sh, g, mode, min);
                var cc = SheetConsumption.Of(sh, g, mode, min);
                Check(Near(rr.Sum(r => r.Width * r.Height), cc.RemnantArea, 1e-3) && Near(cc.ConsumedArea + cc.RemnantArea, sh.Width * sh.Height, 1e-3)
                      && !rr.SelectMany((a, i) => rr.Skip(i + 1).Select(b => (a, b))).Any(t => t.a.X < t.b.X + t.b.Width - 1e-9 && t.b.X < t.a.X + t.a.Width - 1e-9
                          && t.a.Y < t.b.Y + t.b.Height - 1e-9 && t.b.Y < t.a.Y + t.a.Height - 1e-9)
                      && !rr.Any(r => sh.PlacedParts.Any(p => HitsPart(r, p, g))),
                    $"kiri v2: {nm} {mode} miinimum {min:0}: jäägi ristkülikud = jääk {cc.RemnantArea / 1e6:0.000} m², ei kattu, detailidest väljas");
            }
    // Lehe riba (SheetRemnant) kasutatavus PDF-i jaoks.
    var rowsStrip = Sheet(6000, 2500, false, (10, 10, 5980, 2430));   // ridadena: riba üleval, 6000 × 50
    Check(!SheetRemnant.Of(rowsStrip, 10).IsReusable(300) && SheetRemnant.Of(rowsStrip, 10).IsReusable(0) && SheetRemnant.Of(wideL, 10).IsReusable(300),
        "kiri v2: SheetRemnant.IsReusable – 50 mm riba ei ole kasulik jääk, 2480 mm on");
    // Nestingu reegel kannab miinimumi: NestMaterialUse = SheetConsumption sama miinimumiga.
    Check(Near(NestMaterialUse.ConsumedArea(strip50, new NestTrimRule(TrimMode.OneCommonCut, 10, 300)), 6000 * 2500)
          && Near(NestMaterialUse.ConsumedArea(strip50, new NestTrimRule(TrimMode.OneCommonCut, 10)), 6000 * 2450),
        "kiri v2: NestTrimRule.MinRemnantMm jõuab kulusse (vaikimisi 0 = senine)");
}

// ── 3.1 Ladumise suund ka mitme lehemõõduga ──
// Mootor (variable-sized-bin-packing) suunda ei tea: OrientSheets lükkab iga lehe detailid jäägi vastasküljele.
var twoOpts = new[] { (3000.0, 1500.0, "3000×1500"), (2000.0, 1000.0, "2000×1000") };
NestLayingScope.Direction = NestLayingDirection.X;
Check(PackingSolverNestingService.DirectionReserve(twoOpts, 60) == 8 && PackingSolverNestingService.DirectionReserve(opts, 60) == 0, "suuna reserv: ainult mitme lehemõõdu ja valitud suunaga");
NestLayingScope.Direction = NestLayingDirection.Auto;
Check(PackingSolverNestingService.DirectionReserve(twoOpts, 60) == 0, "suuna reserv: Automaatne = senine");
var dirRules = new NestRules(10, 10);
foreach (var (layDir, remnantX) in new[] { (NestLayingDirection.X, false), (NestLayingDirection.Y, true) })
{
    // Detailid laiali: X-suuna jaoks eri veergudes (kõik jõuavad alla), Y-suuna jaoks eri ridades (kõik jõuavad vasakule).
    var spread = remnantX
        ? new[] { Sheet(3000, 1500, remnantX, (900, 20, 300, 200), (1500, 300, 400, 250), (2200, 600, 250, 250), (600, 1000, 500, 300)),
                  Sheet(2000, 1000, remnantX, (700, 30, 300, 150), (1200, 250, 400, 200), (300, 500, 600, 300)) }
        : new[] { Sheet(3000, 1500, remnantX, (20, 900, 300, 200), (400, 300, 400, 250), (900, 600, 250, 250), (1300, 1000, 500, 300)),
                  Sheet(2000, 1000, remnantX, (30, 700, 300, 150), (400, 250, 400, 200), (900, 500, 600, 300)) };
    var oriented = PackingSolverNestingService.OrientSheets(spread, dirRules, layDir, TimeSpan.FromSeconds(10), out int moved);
    Check(moved > 0 && oriented.Count == 2 && NestValidator.Validate(oriented, dirRules).Count == 0
        && oriented.Sum(s => s.PlacedParts.Count) == spread.Sum(s => s.PlacedParts.Count), $"{layDir}: kahel lehemõõdul detailid lükatud, paigutus kehtiv ({moved} liigutust)");
    foreach (var s in oriented)
    {
        var rem = SheetRemnant.Of(s, 10);
        double reach = remnantX ? s.PlacedParts.Max(p => p.Width) : s.PlacedParts.Max(p => p.Height);
        Check(rem.AlongX == remnantX && Near(rem.UsedLength, 10 + reach + 10, 0.1),
            $"{layDir} leht {s.Width:0}×{s.Height:0}: jääk {(remnantX ? "paremal" : "üleval")}, kasutatud {rem.UsedLength:0} mm = servavaru + {reach:0} + vahe ({rem.Text})");
    }
    Check(spread.All(s => s.PlacedParts.Min(p => remnantX ? p.X : p.Y) > 15), "algsed lehed jäid puutumata (koopiad)");
    PackingSolverNestingService.OrientSheets(oriented, dirRules, layDir, TimeSpan.FromSeconds(10), out int again);
    Check(again == 0, $"{layDir}: teine läbimine ei liiguta midagi");
}
// Suuna valikuta ei muutu midagi: lehe enda suund puudub, Auto = lehe kuju järgi (laial lehel paremale).
var autoSheet = Sheet(3000, 1500, null, (900, 20, 300, 200));
var autoOriented = PackingSolverNestingService.OrientSheets(new[] { autoSheet }, dirRules, NestLayingDirection.Auto, TimeSpan.FromSeconds(5), out _);
Check(Near(autoOriented[0].PlacedParts[0].X, 10, 0.1), "Auto laial lehel: lükatakse vasakule (jääk paremal, nagu senine)");

// ── Jüri 28.10: alguse nurk (vaikimisi alt vasak; lõuendil lehe Y = 0 all) ──
Check(NestCorner.Effective(NestStartCorner.BottomRight, NestLayingDirection.Auto) == NestStartCorner.BottomRight
    && NestCorner.Effective(NestStartCorner.BottomRight, NestLayingDirection.Y) == NestStartCorner.BottomLeft
    && NestCorner.Effective(NestStartCorner.TopRight, NestLayingDirection.Y) == NestStartCorner.TopLeft
    && NestCorner.Effective(NestStartCorner.TopLeft, NestLayingDirection.X) == NestStartCorner.BottomLeft
    && NestCorner.Effective(NestStartCorner.TopRight, NestLayingDirection.X) == NestStartCorner.BottomRight,
    "nurk + suund: „Paremale” hoiab detailid vasakul, „Üles” all; Automaatne = valitud nurk");
Check(NestCorner.Parse(null) == NestStartCorner.BottomLeft && NestCorner.Parse("") == NestStartCorner.BottomLeft && NestCorner.Parse("7") == NestStartCorner.BottomLeft
    && NestCorner.Parse("topright") == NestStartCorner.TopRight && new NestRules(10, 10).StartCorner == NestStartCorner.BottomLeft
    && new NestSheet().StartCorner == NestStartCorner.BottomLeft, "vana projekt / vaikimisi: alt vasak");
Check(NestCorner.Label(NestStartCorner.TopLeft) == "Üleval vasak" && NestCorner.Label(NestStartCorner.BottomRight, true) == "Bottom right", "nurkade nimed");
// Detailid laiali (nagu mootori ülevalt alustatud paigutus) + L-kujuline detail (päris kontuur).
NestSheet Scattered()
{
    var s = Sheet(3000, 1500, null, (900, 1100, 300, 200), (1500, 700, 400, 250), (2200, 300, 250, 250), (600, 400, 500, 300), (40, 1250, 700, 120));
    var l = new PlacedPart { Part = new Part { Id = "L", Name = "L", WidthMm = 400, HeightMm = 300, ThicknessMm = 10, Quantity = 1, MaterialKey = "S355",
        Outlines = new() { new() { new(0, 0), new(400, 0), new(400, 80), new(80, 80), new(80, 300), new(0, 300) } } }, X = 1300, Y = 1050 };
    PartPlacement.Apply(l, 0, false, false);
    s.PlacedParts.Add(l);
    return s;
}
var cornerRules = new NestRules(10, 10);
foreach (var corner in Enum.GetValues<NestStartCorner>())
{
    var src = Scattered();
    var pushed = NestCompaction.ToCorner(new[] { src }, cornerRules, NestLayingDirection.Auto, corner, 10, TimeSpan.FromSeconds(20), out int cm);
    var ps = pushed[0];
    double minX = ps.PlacedParts.Min(p => p.X), minY = ps.PlacedParts.Min(p => p.Y);
    double maxX = ps.PlacedParts.Max(p => p.X + p.Width), maxY = ps.PlacedParts.Max(p => p.Y + p.Height);
    Check(cm > 0 && ps.StartCorner == corner && NestValidator.Validate(pushed, cornerRules).Count == 0 && ps.PlacedParts.Count == src.PlacedParts.Count
        && Near(ps.UsedArea, src.UsedArea) && minX >= 10 - 1e-6 && minY >= 10 - 1e-6 && maxX <= 2990 + 1e-6 && maxY <= 1490 + 1e-6,
        $"{corner}: lükatud ({cm} liigutust), kehtiv, servavaru sees, detailide arv ja pind samad");
    Check((corner.FromRight() ? Near(maxX, 2990, 0.1) : Near(minX, 10, 0.1)) && (corner.FromTop() ? Near(maxY, 1490, 0.1) : Near(minY, 10, 0.1)),
        $"{corner}: detailid ulatuvad valitud nurka (X {minX:0}…{maxX:0}, Y {minY:0}…{maxY:0})");
    var srcRem = SheetRemnant.Of(src, 10);
    var rem = SheetRemnant.Of(ps, 10);
    Check(rem.AlongX && rem.UsedLength <= srcRem.UsedLength + 0.5 && Near(rem.UsedLength, (corner.FromRight() ? 3000 - minX : maxX) + 10, 0.01),
        $"{corner}: kasutatud pikkus mõõdetakse alguse nurgast ega kasva ({rem.UsedLength:0} ≤ {srcRem.UsedLength:0} mm)");
    foreach (var mode in new[] { TrimMode.OneCommonCut, TrimMode.TwoCommonCuts, TrimMode.Graded })
    {
        var rects = SheetConsumption.RemnantRects(ps, 10, mode);
        double area = rects.Sum(r => r.Width * r.Height), expect = SheetConsumption.Of(ps, 10, mode).RemnantArea;
        Check(rects.Count > 0 && Near(area, expect, 1e-3) && rects.All(r => r.X >= -1e-9 && r.Y >= -1e-9 && r.X + r.Width <= 3000 + 1e-9 && r.Y + r.Height <= 1500 + 1e-9)
            && !rects.Any(r => ps.PlacedParts.Any(p => HitsPart(r, p, 10))), $"{corner} {mode}: jääk {area / 1e6:0.000} m² lehel, detailidest + vahest väljas");
    }
    var oneCut = SheetConsumption.RemnantRects(ps, 10, TrimMode.OneCommonCut).Single();
    bool remnantAlongX = SheetConsumption.Of(ps, 10, TrimMode.OneCommonCut).CutAlongX == true;
    Check(remnantAlongX ? (corner.FromRight() ? Near(oneCut.X, 0) : Near(oneCut.X + oneCut.Width, 3000)) : (corner.FromTop() ? Near(oneCut.Y, 0) : Near(oneCut.Y + oneCut.Height, 1500)),
        $"{corner}: üks lõige – jääk nurga vastasküljel ({oneCut.X:0}, {oneCut.Y:0}, {oneCut.Width:0}×{oneCut.Height:0})");
    NestCompaction.ToCorner(pushed, cornerRules, NestLayingDirection.Auto, corner, 10, TimeSpan.FromSeconds(20), out int again);
    Check(again == 0, $"{corner}: teine läbimine ei liiguta midagi");
    Check(src.PlacedParts[0].X == 900 && src.StartCorner == NestStartCorner.BottomLeft, $"{corner}: algne leht jäi puutumata (koopia)");
}
// Peegelpilt: sama paigutus paremalt alustatuna annab sama kulu ja jäägi kõigi lõikeviisidega.
var leftPacked = NestCompaction.ToCorner(new[] { Scattered() }, cornerRules, NestLayingDirection.Auto, NestStartCorner.BottomLeft, 10, TimeSpan.FromSeconds(20), out _)[0];
var mirrored = NestCompaction.Copy(leftPacked);
mirrored.StartCorner = NestStartCorner.BottomRight;
foreach (var p in mirrored.PlacedParts) p.X = 3000 - p.X - p.Width;
Check(new[] { TrimMode.OneCommonCut, TrimMode.TwoCommonCuts, TrimMode.Graded, TrimMode.NoRemainder }.All(m =>
        Near(SheetConsumption.Of(mirrored, 10, m).ConsumedArea, SheetConsumption.Of(leftPacked, 10, m).ConsumedArea, 1e-3))
    && Near(SheetRemnant.Of(mirrored, 10).UsedLength, SheetRemnant.Of(leftPacked, 10).UsedLength), "peegelpilt (alt parem): kulu ja jääk samad");
// Valitud jäägi suund võidab oma teljel: „Paremale” + alt parem → detailid vasakul; „Üles” + üleval vasak → detailid all.
var yRight = NestCompaction.ToCorner(new[] { Scattered() }, cornerRules, NestLayingDirection.Y, NestStartCorner.BottomRight, 10, TimeSpan.FromSeconds(20), out _)[0];
var xTop = NestCompaction.ToCorner(new[] { Scattered() }, cornerRules, NestLayingDirection.X, NestStartCorner.TopLeft, 10, TimeSpan.FromSeconds(20), out _)[0];
Check(yRight.StartCorner == NestStartCorner.BottomLeft && Near(yRight.PlacedParts.Min(p => p.X), 10, 0.1) && Near(yRight.PlacedParts.Min(p => p.Y), 10, 0.1),
    "„Paremale” + alt parem: jääk paremal, ladumine alt vasakult");
Check(xTop.StartCorner == NestStartCorner.BottomLeft && Near(xTop.PlacedParts.Min(p => p.Y), 10, 0.1) && !SheetRemnant.Of(xTop, 10).AlongX,
    "„Üles” + üleval vasak: jääk üleval, ladumine alt vasakult");
// Vasakule pakitud leht (mootori leftover) paremasse nurka: kasutatud pikkus ei kasva; Automaatne + vaikimisi nurk = alt vasak.
var toRight = NestCompaction.ToCorner(new[] { leftPacked }, cornerRules, NestLayingDirection.Auto, NestStartCorner.TopRight, 10, TimeSpan.FromSeconds(20), out _)[0];
Check(SheetRemnant.Of(toRight, 10).UsedLength <= SheetRemnant.Of(leftPacked, 10).UsedLength + 0.5 && NestValidator.Validate(new[] { toRight }, cornerRules).Count == 0,
    $"vasakult paremale: kasutatud pikkus {SheetRemnant.Of(toRight, 10).UsedLength:0} ≤ {SheetRemnant.Of(leftPacked, 10).UsedLength:0} mm, kehtiv");
var viaOrient = PackingSolverNestingService.OrientSheets(new[] { Scattered() }, cornerRules, NestLayingDirection.Auto, TimeSpan.FromSeconds(20), out _)[0];
Check(viaOrient.StartCorner == NestStartCorner.BottomLeft && Near(viaOrient.PlacedParts.Min(p => p.Y), 10, 0.1) && Near(viaOrient.PlacedParts.Min(p => p.X), 10, 0.1),
    "Automaatne + alt vasak (vaikimisi): ülevalt alustatud paigutus lükatakse alla vasakule");
// Ajapiir 0: lehed jäävad muutmata (koopiad), nurk vaikimisi.
var untouched = NestCompaction.ToCorner(new[] { Scattered() }, cornerRules, NestLayingDirection.Auto, NestStartCorner.TopRight, 10, TimeSpan.Zero, out int none0)[0];
Check(none0 == 0 && untouched.StartCorner == NestStartCorner.BottomLeft && untouched.PlacedParts[0].X == 900, "ajapiir 0: leht muutmata");
// Lehe mõõdu muutus: paremalt-ülevalt alustatud lehel liiguvad detailid koos nurgaga.
var cornerSheet = NestCompaction.Copy(NestCompaction.ToCorner(new[] { Scattered() }, cornerRules, NestLayingDirection.Auto, NestStartCorner.TopRight, 10, TimeSpan.FromSeconds(20), out _)[0]);
SheetCutSize.Resize(cornerSheet, 3200, 1600, 10);
Check(Near(cornerSheet.PlacedParts.Max(p => p.X + p.Width), 3190, 0.1) && Near(cornerSheet.PlacedParts.Max(p => p.Y + p.Height), 1590, 0.1),
    "lehe suurendamine: üleval paremal laotud detailid jäävad nurka");
// Ülevaatus 28.10: TwinLine'i plokk lükatakse mootori lehel tervikuna (grupi reeglid, TwinLine väljas) – liikmete vahe jääb kiire laiuseks (±0,001 mm);
// lahus TwinLine-detaile ei tõmmata kiire laiuseni.
Part TwinBox(string name, double w, double h, int qty) { var p = Box(name, w, h); p.Quantity = qty; p.TwinLineAllowed = true; return p; }
foreach (double beam in new[] { 0.125, 0.0 })
{
    var twinRules = new NestRules(10, 10, TwinLine: true, TwinLineBeamMm: beam);
    var blockPlan = TwinLineBlocks.Plan(new List<Part> { TwinBox("plokk", 200, 100, 4) }, new[] { (3000.0, 1500.0, "s") }, twinRules);
    var blockDef = blockPlan.Blocks.Values.Single();
    Check(blockDef.Columns * blockDef.Rows == 4 && blockDef.Members.Count == 4, $"kiir {beam}: TwinLine plokk {blockDef.Columns}×{blockDef.Rows}");
    Part Plain(string name, double w, double h) { var p = Box(name, w, h); p.TwinLineAllowed = false; return p; }
    // Segagrupp (TwinLine'i ja tavalised detailid): mootor ja nurka lükkamine kasutavad tavalist vahet (TwinLine väljas), plokid on ühe detailina.
    var groupTwinRules = twinRules.ForGroup(new[] { TwinBox("plokk", 200, 100, 4), Plain("tavaline", 150, 150) });
    Check(!groupTwinRules.TwinLine && groupTwinRules.Gap == 10, "segagrupi reeglid: TwinLine väljas, vahe 10");
    foreach (var corner in Enum.GetValues<NestStartCorner>())
    {
        var solverSheet = new NestSheet { Width = 3000, Height = 1500 };
        var blockPp = new PlacedPart { Part = blockDef.Part };
        PartPlacement.Apply(blockPp, 0, false, false);
        blockPp.X = 1200; blockPp.Y = 700;
        solverSheet.PlacedParts.Add(blockPp);
        // Kaks lahus TwinLine-detaili tavalise vahega (10 mm) ja tavaline detail.
        foreach (var (name, px, py) in new[] { ("lahus1", 400.0, 300.0), ("lahus2", 610.0, 300.0), ("tavaline", 2200.0, 1100.0) })
        {
            var pp = new PlacedPart { Part = name == "tavaline" ? Plain(name, 150, 150) : TwinBox(name, 200, 100, 1) };
            PartPlacement.Apply(pp, 0, false, false);
            pp.X = px; pp.Y = py;
            solverSheet.PlacedParts.Add(pp);
        }
        var pushedBlocks = NestCompaction.ToCorner(new[] { solverSheet }, groupTwinRules, NestLayingDirection.Auto, corner, 10, TimeSpan.FromSeconds(20), out _);
        var expanded = blockPlan.Expand(pushedBlocks, twinRules)[0];
        var members = expanded.PlacedParts.Where(p => p.Part.Name == "plokk").ToList();
        var gaps = new List<double>();
        foreach (var a in members)
        {
            // Lähim naaber paremal ja üleval (samas reas / veerus).
            var right = members.Where(b => b.X > a.X + 1 && a.Y < b.Y + b.Height - 1 && b.Y < a.Y + a.Height - 1).Select(b => b.X - a.X - a.Width).DefaultIfEmpty(double.NaN).Min();
            var up = members.Where(b => b.Y > a.Y + 1 && a.X < b.X + b.Width - 1 && b.X < a.X + a.Width - 1).Select(b => b.Y - a.Y - a.Height).DefaultIfEmpty(double.NaN).Min();
            if (!double.IsNaN(right)) gaps.Add(right);
            if (!double.IsNaN(up)) gaps.Add(up);
        }
        int pairs = (blockDef.Columns - 1) * blockDef.Rows + blockDef.Columns * (blockDef.Rows - 1);
        var l1 = expanded.PlacedParts.Single(p => p.Part.Name == "lahus1"); var l2 = expanded.PlacedParts.Single(p => p.Part.Name == "lahus2");
        double looseSep = Math.Max(Math.Max(l2.X - l1.X - l1.Width, l1.X - l2.X - l2.Width), Math.Max(l2.Y - l1.Y - l1.Height, l1.Y - l2.Y - l2.Height));
        Check(members.Count == 4 && gaps.Count == pairs && gaps.All(g => Math.Abs(g - beam) <= 0.001)
            // Lükkamine ei lisa rikkumisi (kiir 0: kokku puutuvad liikmed loeb validaator juba enne lükkamist).
            && NestValidator.Validate(new[] { expanded }, twinRules).Count == NestValidator.Validate(blockPlan.Expand(new[] { solverSheet }, twinRules), twinRules).Count,
            $"kiir {beam}, {corner}: TwinLine ploki liikmete vahed {string.Join(" / ", gaps.Select(g => g.ToString("0.0000")))} mm (kiir {beam:0.000} ± 0,001)");
        Check(looseSep >= 10 - 1e-6, $"kiir {beam}, {corner}: lahus TwinLine-detailid jäävad tavalise vahega ({looseSep:0.000} mm ≥ 10)");
    }
}
// Pikk tihe rida (30 × 80 mm, vahe 10) paremasse nurka: kahendotsingu jääk ei kogune, nurk ei kuku tagavarale.
var row = new NestSheet { Width = 3000, Height = 1500 };
for (int k = 0; k < 30; k++) row.PlacedParts.Add(new PlacedPart { Part = Box("r" + k, 80, 80), X = 10 + 90 * k, Y = 10, Width = 80, Height = 80 });
var rowRight = NestCompaction.ToCorner(new[] { row }, cornerRules, NestLayingDirection.Auto, NestStartCorner.BottomRight, 10, TimeSpan.FromSeconds(20), out _)[0];
double rowGapMax = rowRight.PlacedParts.OrderBy(p => p.X).Zip(rowRight.PlacedParts.OrderBy(p => p.X).Skip(1), (a, b) => b.X - a.X - a.Width).Max();
Check(rowRight.StartCorner == NestStartCorner.BottomRight && Near(rowRight.PlacedParts.Min(p => p.X), 3000 - 10 - 2690, 0.02) && rowGapMax <= 10.001,
    $"30 detaili rida paremale: nurk alt parem, rida algab {rowRight.PlacedParts.Min(p => p.X):0.000} (vahed kuni {rowGapMax:0.0000} mm)");
// Ajapiir katkestab lükkamise teise nurka: leht jääb muutmata oma nurgaga (mitte poolik ja vale nurgaga).
var big = new NestSheet { Width = 3000, Height = 1500 };
for (int k = 0; k < 400; k++) big.PlacedParts.Add(new PlacedPart { Part = Box("b" + k, 50, 40), X = 10 + 60 * (k % 45), Y = 600 + 50 * (k / 45), Width = 50, Height = 40 });
var cut = NestCompaction.ToCorner(new[] { big }, cornerRules, NestLayingDirection.Auto, NestStartCorner.TopRight, 10, TimeSpan.FromMilliseconds(1), out int cutMoves)[0];
Check((cut.StartCorner == NestStartCorner.BottomLeft && cutMoves == 0 && cut.PlacedParts.Zip(big.PlacedParts).All(t => t.First.X == t.Second.X && t.First.Y == t.Second.Y))
    || cut.StartCorner == NestStartCorner.TopRight && Near(cut.PlacedParts.Max(p => p.Y + p.Height), 1490, 0.01),
    $"ajapiir 1 ms: leht {(cut.StartCorner == NestStartCorner.BottomLeft ? "muutmata (alt vasak)" : "valmis")}");
// Juhuslikud lehed: iga nurk – kehtiv, pind sama, nurgas, jääk detailidest väljas, teine läbimine ulatust ei muuda.
var rng = new Random(28);
int randomSheets = 0;
for (int t = 0; t < 120; t++)
{
    var rs = new NestSheet { Width = 2000 + rng.Next(1000), Height = 1000 + rng.Next(500) };
    for (int k = 0, tries = 0; k < 4 + rng.Next(25) && tries < 400; tries++)
    {
        double w = 30 + rng.Next(400), h = 30 + rng.Next(300);
        var rp = new PlacedPart { Part = rng.Next(3) == 0
            ? new Part { Id = "L" + k, Name = "L" + k, WidthMm = w, HeightMm = h, ThicknessMm = 10, Quantity = 1, MaterialKey = "S355",
                Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h / 3), new(w / 3, h / 3), new(w / 3, h), new(0, h) } } }
            : Box("p" + k, w, h) };
        PartPlacement.Apply(rp, rng.Next(4) * 90, false, false);
        rp.X = 10 + rng.NextDouble() * (rs.Width - 20 - rp.Width); rp.Y = 10 + rng.NextDouble() * (rs.Height - 20 - rp.Height);
        if (rp.X < 10 || rp.Y < 10) continue;
        rs.PlacedParts.Add(rp);
        if (NestValidator.ValidateSheet(rs, 0, cornerRules).Count > 0) rs.PlacedParts.RemoveAt(rs.PlacedParts.Count - 1); else k++;
    }
    var rc = (NestStartCorner)rng.Next(4);
    var rd = (NestLayingDirection)rng.Next(3);
    var r1 = NestCompaction.ToCorner(new[] { rs }, cornerRules, rd, rc, 10, TimeSpan.FromSeconds(20), out _);
    var r2 = NestCompaction.ToCorner(r1, cornerRules, rd, rc, 10, TimeSpan.FromSeconds(20), out _);
    var sc = r1[0];
    var eff = NestCorner.Effective(rc, rd);
    bool reached = sc.StartCorner.FromTop() == eff.FromTop() || sc.StartCorner.FromRight() == eff.FromRight();
    var e1 = SheetConsumption.Of(r1[0], 10, TrimMode.TwoCommonCuts); var e2 = SheetConsumption.Of(r2[0], 10, TrimMode.TwoCommonCuts);
    bool ok = NestValidator.Validate(r1, cornerRules).Count == 0 && NestValidator.Validate(r2, cornerRules).Count == 0 && Near(sc.UsedArea, rs.UsedArea, 1e-6)
        && reached && e2.UsedX <= e1.UsedX + 0.01 && e2.UsedY <= e1.UsedY + 0.01 && SheetRemnant.Of(sc, 10).UsedLength <= SheetRemnant.Of(rs, 10).UsedLength + 0.5 + 0.01 * rs.PlacedParts.Count
        && new[] { TrimMode.OneCommonCut, TrimMode.TwoCommonCuts, TrimMode.Graded }.All(m => !SheetConsumption.RemnantRects(sc, 10, m).Any(r => sc.PlacedParts.Any(p => HitsPart(r, p, 10))));
    if (!ok) throw new Exception($"FAIL: juhuslik leht {t} ({rs.Width}×{rs.Height}, {rs.PlacedParts.Count} detaili, {rc}, {rd})");
    randomSheets++;
}
Check(randomSheets == 120, "120 juhuslikku lehte (kõik nurgad ja suunad): kehtiv, pind sama, nurgas, jääk detailidest väljas, teine läbimine ulatust ei kasvata");
Check(PackingSolverNestingService.CornerSeconds(0) == 2 && PackingSolverNestingService.CornerSeconds(8) == 4 && PackingSolverNestingService.CornerSeconds(500) == 10,
    "nurka lükkamise ajapiir: 2 s + 0,25 s lehe kohta, kuni 10 s");

// ── Jüri 27.10: pikad ribad esimesena (üks vöö lehe alguse servas) ──
Check(StripBand.IsStrip(1650, 18, 3000) && !StripBand.IsStrip(1000, 18, 3000) && !StripBand.IsStrip(1650, 300, 3000), "riba: pikkus ≥ 8 × laius ja ≥ 40 % lehe pikast küljest");
var stripSet = new List<StripBand.Strip>();
for (int k = 0; k < 3; k++) stripSet.Add(new(0, 1650, 18));
for (int k = 0; k < 3; k++) stripSet.Add(new(1, 1600, 20));
for (int k = 0; k < 2; k++) stripSet.Add(new(2, 1700, 16));
var bandsOne = StripBand.Pack(stripSet, 2980, 1480, 10);
Check(bandsOne.Count == 1 && bandsOne[0].Slots.Count == 8 && Near(bandsOne[0].Thickness, 3 * 20 + 3 * 18 + 2 * 16 + 7 * 10) && Near(bandsOne[0].Length, 1700),
    $"8 riba (1600–1700 mm) üheks vööks: {bandsOne[0].Length:0}×{bandsOne[0].Thickness:0} mm");
var endToEnd = StripBand.Pack(new[] { new StripBand.Strip(0, 1400, 20), new StripBand.Strip(0, 1400, 20), new StripBand.Strip(0, 1400, 20) }, 2980, 1480, 10);
Check(endToEnd[0].Slots.Count(s => s.Across == 0) == 2 && Near(endToEnd[0].Slots.Max(s => s.Along), 1410) && Near(endToEnd[0].Thickness, 50), "lühemad ribad otsa kõrvale samasse ritta");
var full = StripBand.Pack(Enumerable.Repeat(new StripBand.Strip(0, 2900, 100), 20).ToList(), 2980, 1480, 10);
Check(full.Count == 2 && full[0].Slots.Count == 13 && full[1].Slots.Count == 7, "vöö täitub enne järgmist lehte (13 + 7 riba)");
// Vöö lehel koos väikeste detailidega vabades alades: kehtiv, ribad üks vöö, vabad alad ei kattu vöö ega teineteisega.
var bandSheet = new NestSheet { Width = 3000, Height = 1500 };
foreach (var slot in bandsOne[0].Slots)
{
    var pp = new PlacedPart { Part = Box("riba" + slot.Key, slot.Length, slot.Thickness) };
    PartPlacement.Apply(pp, 0, false, false);
    (pp.X, pp.Y) = StripBand.Position(slot, 10, true);
    bandSheet.PlacedParts.Add(pp);
}
var regions = StripBand.FreeRegions(bandsOne[0], 3000, 1500, 10, 10, true);
Check(regions.Count == 2 && Near(regions[0].OffsetY, bandsOne[0].Thickness + 10) && Near(regions[1].OffsetX, 1710), "vabad alad: vöö kohal ja tasku vöö otsas");
foreach (var region in regions)
{
    var small = new PlacedPart { Part = Box("väike", 100, 100) };
    PartPlacement.Apply(small, 0, false, false);
    small.X = region.OffsetX + 10; small.Y = region.OffsetY + 10;   // ala nurk servavaruga
    bandSheet.PlacedParts.Add(small);
}
Check(NestValidator.ValidateSheet(bandSheet, 0, dirRules).Count == 0, "vöö + detailid vabade alade nurkades: vahe ja servavaru korras");
Check(StripBand.IsCompactBand(bandSheet, p => p.Part.Name.StartsWith("riba"), 10, 10), "ribad on üks kompaktne vöö lehe alumises servas");
var scatteredStrips = Sheet(3000, 1500, null, (10, 10, 1650, 18), (10, 600, 1650, 18), (10, 1200, 1650, 18));
Check(!StripBand.IsCompactBand(scatteredStrips, p => true, 10, 10), "laiali ribad ei ole vöö");
// Ribade tuvastus: lubatud nurgad kehtivad – 0°-le lukustatud püstine riba laial lehel pole riba, vaba nurgaga pööratakse 90°.
var upright = Box("püstine", 18, 1650);
var uprightRings = NestGeometry.Build(upright, 0).Rings;
var lockedTypes = PackingSolverNestingService.StripTypes(new[] { new PackingSolverNestingService.ItemType(upright, uprightRings, new[] { 0 }, false) }, opts, dirRules);
var freeTypes = PackingSolverNestingService.StripTypes(new[] { new PackingSolverNestingService.ItemType(upright, uprightRings, new[] { 0, 90, 180, 270 }, false) }, opts, dirRules);
Check(lockedTypes.Count == 0 && freeTypes.Count == 1 && freeTypes[0].Angle % 180 == 90 && Near(freeTypes[0].Length, 1650) && Near(freeTypes[0].Thickness, 18),
    "ribade tuvastus: 0° lukk jääb kehtima, vaba riba pööratakse piki lehte");

// ── Jüri 08.11 (kiri v2): detailide nimekiri (hübriid / nagu TruTops), Ctrl+Shift valik, materjali/pingi muutmine, kustutamine, suum kursori kohale ──
WorkspaceTests.PartsListTests.Run(Check);

// ── Jüri 18.11: P-RL-005 (21 513 ava) – aukude sügavus ruudustikuga, lõuendil ainult nähtav ──
WorkspaceTests.SuurDetailTests.Run(Check);

// ── 1.2.1 Töökavad ──
var machines = new List<MachineConfig> { new() { Id = "fiiber", Name = "Fiiber 6kW", MonitorCode = "FIBER1" }, new() { Id = "gaas", Name = "Gaas" } };
var defaults = WorkPlans.Defaults(machines);
Check(defaults.Select(p => p.Name).SequenceEqual(new[] { "0. FIBER1", "0. GAAS", "1.1. FIBER1_P1", "1.1. GAAS_P1", "1.2. FIBER1_P2", "1.2. GAAS_P2" }),
    "vaikimisi töökavad: 0. (ainult lõikus), 1.1. (+PAINDE1), 1.2. (+PAINDE2) igale pingile");
Check(defaults[2].MachineId == "fiiber" && defaults[2].Operations.SequenceEqual(new[] { "PAINDE1" }), "1.1. FIBER1_P1 = fiiber + PAINDE1");

var route = WorkPlans.Route("FIBER1", Array.Empty<string>());
Check(route.Select(s => s.Label).SequenceEqual(new[] { "10 / JOONEST", "20 / FIBER1", "30 / KOMPL" }), "marsruut ilma lisatöödeta: 10/20/30 nagu enne");
// Kiri: PAINDE1 lisatakse KOMPL-i ette → PAINDE1 = 30, KOMPL = 40.
var extras = WorkPlans.Insert(Array.Empty<string>(), "FIBER1", 2, "painde1");
route = WorkPlans.Route("FIBER1", extras);
Check(route.Select(s => s.Label).SequenceEqual(new[] { "10 / JOONEST", "20 / FIBER1", "30 / PAINDE1", "40 / KOMPL" }), "Alt+G KOMPL valitud: PAINDE1 saab 30, KOMPL 40");
// Kiri: kui PAINDE1 on aktiivne ja lisatakse KEERE, tuleb see PAINDE1 ette ja järgmised nummerdatakse ümber.
extras = WorkPlans.Insert(extras, "FIBER1", 2, "KEERE");
route = WorkPlans.Route("FIBER1", extras);
Check(route.Select(s => s.Label).SequenceEqual(new[] { "10 / JOONEST", "20 / FIBER1", "30 / KEERE", "40 / PAINDE1", "50 / KOMPL" }), "Alt+G PAINDE1 valitud: KEERE enne, ümbernummerdus");
extras = WorkPlans.Insert(extras, "FIBER1", 0, "LIHV");
Check(WorkPlans.Route("FIBER1", extras)[2].Code == "LIHV", "JOONEST valitud: lisatakse pingi järele (lõikus jääb esimeseks)");
Check(WorkPlans.Insert(extras, "FIBER1", -1, "KOMPL").SequenceEqual(extras), "KOMPL/JOONEST ei lisata teist korda");
Check(WorkPlans.Insert(Array.Empty<string>(), "FIBER1", -1, "WELD").SequenceEqual(new[] { "WELD" }), "midagi valimata: lõppu (KOMPL-i ette)");
Check(WorkPlans.CleanExtras(new[] { " painde1 ", "", "KOMPL", "joonest", "FIBER1" }, "FIBER1").SequenceEqual(new[] { "PAINDE1" }), "koodid puhastatakse");

string dir = Path.Combine(Path.GetTempPath(), $"workplans-{Guid.NewGuid():N}");
try
{
    string path = Path.Combine(dir, WorkPlans.FileName);
    var loaded = WorkPlans.Load(path, machines, out var err);
    Check(err.Length == 0 && loaded.Count == 6, "puuduv fail: vaikimisi töökavad, viga pole");
    loaded.Add(new WorkPlan { Name = "2. FIBER1_KEERE", MachineId = "fiiber", Operations = new() { "keere", "PAINDE1" } });
    loaded.Add(new WorkPlan { Name = "0. FIBER1", MachineId = "gaas" });   // sama nimi: jäetakse välja
    WorkPlans.Save(path, loaded);
    var back = WorkPlans.Load(path, machines, out err);
    Check(err.Length == 0 && back.Count == 7 && back[^1].Operations.SequenceEqual(new[] { "KEERE", "PAINDE1" }) && back.Count(p => p.Name == "0. FIBER1") == 1,
        "salvestus ja lugemine: uus töökava, koodid suurtähtedega, topeltnimi välja");
    File.WriteAllText(path, "{ vigane");
    var broken = WorkPlans.Load(path, machines, out err);
    Check(err.Contains("work_plans.json") && broken.Count == 6, "vigane fail: vaikimisi töökavad ja teade");
}
finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }


// ── Materjalide margid korda (Jüri 27.10): üks nimi iga terase kohta ──
{
    string? root = null;
    for (var probe = new DirectoryInfo(AppContext.BaseDirectory); probe != null && root == null; probe = probe.Parent)
        if (File.Exists(Path.Combine(probe.FullName, "src", "Calculaator.App", "ConfigData", "materials.json"))) root = probe.FullName;
    Check(root != null, "materials.json leitud");
    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root!, "src", "Calculaator.App", "ConfigData", "materials.json")));
    var all = doc.RootElement.EnumerateObject().Select(e => new MaterialConfig
    {
        Key = e.Name, Mark = e.Value.GetProperty("mark").GetString() ?? "", Group = e.Value.GetProperty("group").GetString() ?? "",
        ThicknessMm = e.Value.GetProperty("thickness_mm").GetDouble(),
    }).ToList();
    Check(all.Count > 1000, $"materjale loetud ({all.Count})");

    string OldAlloy(string mark)
    {
        string grade = MaterialSelection.Grade(mark);
        if (System.Text.RegularExpressions.Regex.IsMatch(grade, @"^AW\d{4}")) return System.Text.RegularExpressions.Regex.Replace(grade, @"\s+H\d+(?:/H?\d+)?", "");
        return System.Text.RegularExpressions.Regex.Replace(grade, @"\b(?:pole\s+anodeeritud|anodeeritud|anod\.?)\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    }
    Check(all.All(m => MaterialSelection.Alloy(MaterialSelection.Alloy(m.Mark)) == MaterialSelection.Alloy(m.Mark)), "kuvanimi on püsipunkt (vana projekti mark leiab sama nime)");
    Check(all.All(m => MaterialSelection.MatchesDisplay(m, MaterialSelection.DisplayGrade(m))), "iga laokirje vastab oma kuvanimele");
    Check(all.Where(m => m.Group == "alumiinium").All(m => MaterialSelection.Alloy(m.Mark) == OldAlloy(m.Mark)), "alumiiniumi nimed muutumatud");

    var steel = all.Where(m => m.Group == "must_teras").ToList();
    var grades = steel.Select(MaterialSelection.DisplayGrade).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
    Console.WriteLine("Must teras: " + steel.Select(m => m.Mark).Distinct().Count() + " margikirjet → " + grades.Count + " nime: " + string.Join(" | ", grades));
    Check(grades.Count < 60 && grades.Count(g => g.Contains("355")) <= 8, $"must teras: {grades.Count} nime (355-ga {grades.Count(g => g.Contains("355"))})");
    foreach (var (raw, want) in new[]
    {
        ("S355 J2+N", "S355"), ("S355 J2", "S355"), ("S355MC TARMETEC", "S355"), ("Domex355 MCD PE", "DOMEX355"), ("DOMEX355 MC kliendi", "DOMEX355 kliendi"),
        ("Domex 500MC", "DOMEX500"), ("HARDOX-HiAce", "HARDOX HIACE"), ("HARDOX500 Tuf", "HARDOX500"), ("Strenx 700", "STRENX700"),
        ("Armox500T_Kliendi materjal", "ARMOX500T kliendi"), ("S235 RIHVEL", "S235 RIHVEL"), ("S355 ( Kliendi Exmet materjal )", "S355 kliendi"),
        ("DC01 erimõõt 1250x1600", "DC01"), ("Laser355C (3000x1500x15 Urmetis)", "S355"), ("AW5754 H111", "AW5754"),
    })
        Check(MaterialSelection.Alloy(raw) == want, $"mark „{raw}” → „{MaterialSelection.Alloy(raw)}” (oodatud „{want}”)");
    var s355 = steel.Where(m => MaterialSelection.MatchesDisplay(m, "S355")).Select(m => m.ThicknessMm).Distinct().OrderBy(x => x).ToList();
    Check(s355.Count > 20 && s355[0] <= 2 && s355.Contains(25) && s355.Contains(100) && s355.SequenceEqual(s355.OrderBy(x => x)), $"S355 paksused ühes nimekirjas väikseimast suurimani ({s355[0]}…{s355[^1]} mm, {s355.Count} tk)");
    Check(MaterialSelection.MatchesDisplay(new MaterialConfig { Mark = "Domex355 MC kliendi", Group = "must_teras" }, "DOMEX355 kliendi")
          && !MaterialSelection.MatchesDisplay(new MaterialConfig { Mark = "Domex355 MC kliendi", Group = "must_teras" }, "DOMEX355"),
        "kliendi materjal jääb oma reaks (kliendi enda materjali hind on teine)");

    // Korrastaja materjalikaust (Jüri 27.10) → laokirje
    double T(Func<MaterialConfig, bool> where) => all.Where(where).Select(m => m.ThicknessMm).OrderBy(x => x).Skip(3).First();
    var blackThickness = T(m => m.Group == "must_teras" && MaterialSelection.Alloy(m.Mark) == "S355");
    var blackPick = SorterMaterialMap.Resolve("Must S355", "S355J2", blackThickness, all);
    Check(blackPick != null && MaterialSelection.Alloy(blackPick.Mark) == "S355" && Math.Abs(blackPick.ThicknessMm - blackThickness) < 0.001
          && !blackPick.Mark.Contains("kliendi", StringComparison.OrdinalIgnoreCase), $"Must S355 {blackThickness} mm → {blackPick?.Mark}");
    var cortenThickness = T(m => m.Group == "must_teras" && m.Mark.Contains("CORTEN", StringComparison.OrdinalIgnoreCase));
    var cortenPick = SorterMaterialMap.Resolve("Corten", null, cortenThickness, all);
    Check(cortenPick != null && cortenPick.Mark.Contains("CORTEN", StringComparison.OrdinalIgnoreCase), $"Corten {cortenThickness} mm → {cortenPick?.Mark}");
    var stainlessThickness = T(m => m.Group == "roostevaba" && m.Mark.Replace(',', '.').Contains("1.4301"));
    var inox = SorterMaterialMap.Resolve("Roostevaba", "1.4301", stainlessThickness, all);
    Check(inox != null && inox.Mark.Replace(',', '.').Contains("1.4301") && inox.Group == "roostevaba", $"Roostevaba 1.4301 {stainlessThickness} mm → {inox?.Mark}");
    var aisi = SorterMaterialMap.Resolve("Roostevaba", "AISI 304", stainlessThickness, all);
    Check(aisi != null && aisi.Mark.Replace(',', '.').Contains("1.4301"), "AISI 304 = EN 1.4301");
    Check(SorterMaterialMap.Resolve("Roostevaba", null, stainlessThickness, all) == null, "Roostevaba ilma margita: ei oletata");
    Check(SorterMaterialMap.Resolve("Roostevaba", null, stainlessThickness, all, inox)?.Key == inox!.Key, "Roostevaba ilma margita: operaatori valik samast rühmast");
    Check(SorterMaterialMap.Resolve("Roostevaba", null, stainlessThickness, all, blackPick) == null, "Roostevaba ilma margita: musta terase valik ei sobi");
    Check(SorterMaterialMap.Resolve("Must teras", null, blackThickness, all) == null && SorterMaterialMap.Resolve("Must teras", null, blackThickness, all, blackPick) != null, "Must teras ilma margita: operaatori valik");
    var aluThickness = T(m => m.Group == "alumiinium" && MaterialSelection.Alloy(m.Mark) == "AW5754");
    var alu = SorterMaterialMap.Resolve("Alumiinium", "AW5754", aluThickness, all);
    Check(alu != null && MaterialSelection.Alloy(alu.Mark) == "AW5754", $"Alumiinium AW5754 {aluThickness} mm → {alu?.Mark}");
    Check(SorterMaterialMap.Resolve("Duplex 2205", null, 5, all) == null && SorterMaterialMap.GroupOf("Duplex 2205") == null, "tundmatu materjal: oma kaust, laokirjet ei oleta");
    Check(SorterMaterialMap.Resolve("Must S355", null, 0.123, all) == null, "paksust pole tabelis: null");
    Check(SorterMaterialMap.Resolve("Must S355", null, null, all) != null, "paksuse arvestuseta: rühm ja mark on õiged");
}

// ── Korrastaja materjalikaustad (27.10): <materjal>\<paksus>mm ──
{
string sorterRoot = Path.Combine(Path.GetTempPath(), "s0m-" + Guid.NewGuid().ToString("N")[..8]);
void SorterTouch(string rel, string? sidecar = null) { var p = Path.Combine(sorterRoot, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, "0"); if (sidecar != null) File.WriteAllText(p + ".json", sidecar); }
try
{
    SorterTouch("Roostevaba/5mm/A_2TK.dxf", "{\"part\":{\"material\":{\"value\":\"Roostevaba\",\"origin\":\"label\",\"grade\":\"1.4301\"}}}");
    SorterTouch("Roostevaba/8mm/B_1TK.dxf");
    SorterTouch("Must S355/5mm/C_3TK.dxf", "{\"part\":{\"material\":null}}");
    SorterTouch("Corten/Paksuseta/D_1TK.dxf");
    SorterTouch("8mm/E_1TK.dxf");
    SorterTouch("Muu kaust/F.dxf");
    var sorted = SorterOutputFolder.Read(sorterRoot);
    Check(sorted.Count == 6, "6 faili, sai " + sorted.Count);
    var entryA = sorted.Single(x => x.Name == "A");
    Check(entryA.Material == "Roostevaba" && entryA.ThicknessMm == 5 && entryA.Quantity == 2 && entryA.MaterialGrade == "1.4301", $"A: {entryA.Material}/{entryA.ThicknessMm}/{entryA.Quantity}/{entryA.MaterialGrade}");
    var entryB = sorted.Single(x => x.Name == "B");
    Check(entryB.Material == "Roostevaba" && entryB.ThicknessMm == 8 && entryB.MaterialGrade == null, "B Roostevaba 8");
    var entryC = sorted.Single(x => x.Name == "C");
    Check(entryC.Material == "Must S355" && entryC.ThicknessMm == 5, "C Must S355 5");
    var entryD = sorted.Single(x => x.Name == "D");
    Check(entryD.Material == "Corten" && entryD.ThicknessMm == null, "D Corten ilma paksuseta");
    var entryE = sorted.Single(x => x.Name == "E");
    Check(entryE.Material == null && entryE.ThicknessMm == 8, "E materjalita 8mm juurkaustas");
    var entryF = sorted.Single(x => x.Name == "F");
    Check(entryF.Material == null && entryF.ThicknessMm == null && entryF.Notes.Any(n => n.Code == "SORTER_FOLDER"), "F tundmatu kaust: vana käitumine");
    Check(sorted[0].Material == null, "materjalita read esimesena");
    // valitud materjali kaust
    var folderM = SorterOutputFolder.Read(Path.Combine(sorterRoot, "Roostevaba"));
    Check(folderM.Count == 2 && folderM.All(x => x.Material == "Roostevaba"), "valitud Roostevaba kaust: kõik read Roostevaba");
    // valitud paksuse kaust materjali kaustas
    var folderT = SorterOutputFolder.Read(Path.Combine(sorterRoot, "Must S355", "5mm"));
    Check(folderT.Count == 1 && folderT[0].Material == "Must S355" && folderT[0].ThicknessMm == 5, "valitud paksuse kaust: ülemkaust on materjal");
    // vana paigutus (juurkaustas 8mm): materjal teadmata
    var folderOld = SorterOutputFolder.Read(Path.Combine(sorterRoot, "8mm"));
    Check(folderOld.Count == 1 && folderOld[0].Material == null, "8mm kaust: materjal teadmata");
    Check(SorterOutputFolder.LooksLikeOutput(sorterRoot) && SorterOutputFolder.LooksLikeOutput(Path.Combine(sorterRoot, "Roostevaba")) , "LooksLikeOutput");
    Check(!SorterOutputFolder.LooksLikeOutput(Path.Combine(sorterRoot, "Muu kaust")), "tavaline kaust ei ole väljund");
}
finally { Directory.Delete(sorterRoot, true); }
}

// ── Materjal kausta nimest (Jüri 27.10): „S355 3mm”, „Roostevaba 2mm”, „Hardox 450 10mm” ──
{
    Check(FolderMaterial.Parse("S355 3mm") == ("Must S355", null), "S355 3mm → Must S355");
    Check(FolderMaterial.Parse("S355J2 5 mm") == ("Must S355", "S355J2"), "S355J2 5 mm → Must S355 + mark");
    Check(FolderMaterial.Parse("Roostevaba 2mm") == ("Roostevaba", null) && FolderMaterial.Parse("AISI304 1.5mm") == ("Roostevaba", "AISI304"), "roostevaba kaustad");
    Check(FolderMaterial.Parse("Hardox 450 10mm") == ("Hardox", "450") && FolderMaterial.Parse("Corten 8mm") == ("Corten", null), "Hardox ja Corten");
    Check(FolderMaterial.Parse("3mm") == (null, null) && FolderMaterial.Parse("Tellimus 123") == (null, null), "paksus või tundmatu nimi: materjali ei oletata");
    Check(SorterOutputFolder.ThicknessOfFolder("S355 3mm") == 3 && SorterOutputFolder.ThicknessOfFolder("5 mm") == 5 && SorterOutputFolder.ThicknessOfFolder("t=1.5mm") == 1.5, "paksus kausta nimest");
}

// ── Koguste tabel (Jüri 27.10): nimed ja kogused Excelist/CSV-st laaditud detailidele ──
{
    Check(QuantityTable.Normalize("EM-2758_447688+B.dxf") == "em2758447688+b", "Normalize: laiend ja eraldajad maha");
    Check(QuantityTable.Normalize("D107152_S355_12mm_2TK") == "d107152s35512mm", "Normalize: koguse tähis _2TK maha");
    Check(QuantityTable.Normalize("detail 3 pce") == "detail", "Normalize: „3 pce” maha");
    string csv = Path.Combine(Path.GetTempPath(), $"kogused-{Guid.NewGuid():N}.csv");
    try
    {
        File.WriteAllText(csv, "Joonis;Kogus\nEM-2758_447688+B;8\n447689+B.dxf;16\nPuudub;3\n7688;2 tk\n", System.Text.Encoding.UTF8);
        var csvRows = QuantityTable.Read(csv);
        Check(csvRows.Count == 4 && csvRows[0].Name == "EM-2758_447688+B" && csvRows[0].Quantity == 8 && csvRows[3].Quantity == 2, "CSV päisega: 4 rida, „2 tk” → 2");
        var names = new[] { "EM-2758_447688+B", "EM-2758_447689+B", "7688+B", "0756" }.Select(n => new WorkspaceTests.NamedPart(n)).ToList();
        var match = QuantityTable.Match(names, p => p.Name, csvRows, "kogused.csv");
        Check(match.Matches.Any(m => m.Target.Name == "EM-2758_447688+B" && m.Row.Quantity == 8 && m.How == "täpne"), "täpne nimi → 8");
        Check(match.Matches.Any(m => m.Target.Name == "EM-2758_447689+B" && m.Row.Quantity == 16), "„447689+B.dxf” sobitub sisaldumisega (ilma laiendita)");
        Check(match.Matches.Any(m => m.Target.Name == "7688+B" && m.Row.Quantity == 2), "„7688” → 7688+B eesliitena");
        Check(match.UnmatchedRows.Count == 1 && match.UnmatchedRows[0].Name == "Puudub", "tabeli rida ilma detailita");
        Check(match.UnmatchedTargets.Count == 1 && match.UnmatchedTargets[0].Name == "0756", "detail, mida tabelis pole");
        File.WriteAllText(csv, "A1\t5\nA2\t7\n", System.Text.Encoding.UTF8);
        var noHeader = QuantityTable.Read(csv);
        Check(noHeader.Count == 2 && noHeader[1].Name == "A2" && noHeader[1].Quantity == 7, "päiseta TAB-tabel: nimi + kogus");
        bool threw = false;
        File.WriteAllText(csv, "ainult;tekst\nilma;arvuta\n", System.Text.Encoding.UTF8);
        try { QuantityTable.Read(csv); } catch (InvalidDataException) { threw = true; }
        Check(threw, "koguse veeruta tabel annab vea");
        // Kiri v2 (ülevaatus): kogu töö tabel – sama nimi kahes partiis saab igas tabelikoguse; seda näidatakse hoiatusena.
        File.WriteAllText(csv, "Joonis;Kogus\nPLAAT;5\nKAST;2\n", System.Text.Encoding.UTF8);
        var jobParts = new[] { ("PLAAT", 0), ("PLAAT.dxf", 1), ("KAST", 0) }.Select(p => (Part: new WorkspaceTests.NamedPart(p.Item1), Batch: p.Item2)).ToList();
        var jobMatch = QuantityTable.Match(jobParts.Select(p => p.Part), p => p.Name, QuantityTable.Read(csv), "kogused.csv");
        var dupes = QuantityTable.NamesInSeveralGroups(jobMatch, t => jobParts.First(p => ReferenceEquals(p.Part, t)).Batch);
        Check(jobMatch.Matches.Count(m => m.Row.Quantity == 5) == 2 && dupes.Count == 1 && dupes[0].Name == "PLAAT" && dupes[0].Batches == 2,
            "kogu töö koguste tabel: PLAAT kahes partiis → mõlemad 5 ja hoiatus (1 nimi, 2 partiid); KAST ühes partiis hoiatust ei anna");
    }
    finally { File.Delete(csv); }
}

// ── Ekspordi kaust (Jüri 27.10): failinimi, unikaalne tee (üle ei kirjutata) ja local.json ──
{
    var when = new DateTime(2026, 10, 27, 14, 5, 59);
    Check(ExportFileNames.SanitizeClient("  Firma OÜ / Tallinn: ladu*  ") == "Firma OÜ _ Tallinn_ ladu", "kliendi nimi: keelatud märgid → _");
    Check(ExportFileNames.SanitizeClient("A  \t B..") == "A _ B" && ExportFileNames.SanitizeClient(null) == "" && ExportFileNames.SanitizeClient(" .. ") == "", "kliendi nimi: tühikud, juhtmärgid ja otsad");
    Check(ExportFileNames.SanitizeClient("CON") == "_CON" && ExportFileNames.SanitizeClient("nul.txt") == "_nul.txt", "Windowsi reserveeritud nimi saab eesliite");
    Check(ExportFileNames.SanitizeClient(new string('x', 200)).Length == ExportFileNames.MaxClientLength, "pikk kliendi nimi lühendatakse");
    Check(ExportFileNames.AutoName("AS Metall", when, null, "xlsx") == "AS Metall_2026-10-27_1405.xlsx", "Monitori XLSX nimi: klient_kuupäev_kellaaeg");
    Check(ExportFileNames.AutoName("AS Metall", when, "kalkulatsioon", ".xlsx") == "AS Metall_2026-10-27_1405_kalkulatsioon.xlsx", "Kalkulatsiooni Exceli nimi lisaga");
    Check(ExportFileNames.AutoName("  ", when, null, "xlsx") == null && ExportFileNames.AutoName("///", when, null, "xlsx") == null, "kliendita: null (kutsuja vaikenimi)");
    var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine("k", "a.xlsx"), Path.Combine("k", "a (2).xlsx") };
    Check(ExportFileNames.UniquePath("k", "a.xlsx", taken.Contains) == Path.Combine("k", "a (3).xlsx"), "olemasolev nimi → (3)");
    Check(ExportFileNames.UniquePath("k", "b.xlsx", taken.Contains) == Path.Combine("k", "b.xlsx"), "vaba nimi jääb");

    string root = Path.Combine(Path.GetTempPath(), $"ekspordi-kaust-{Guid.NewGuid():N}");
    Directory.CreateDirectory(root);
    try
    {
        Check(ExportFileNames.NearestExistingFolder(Path.Combine(root, "puudub", "alam"), Directory.Exists) == Path.GetFullPath(root), "puuduva kausta lähim olemasolev ülemkaust");
        Check(ExportFileNames.NearestExistingFolder("", Directory.Exists) == null, "tühi tee → null");
        var first = ExportFileNames.SaveUnique(root, "Klient_2026-10-27_1405.xlsx", p => { File.WriteAllText(p, "esimene"); return 1; });
        string? tempSeen = null;
        var second = ExportFileNames.SaveUnique(root, "Klient_2026-10-27_1405.xlsx", p => { tempSeen = p; File.WriteAllText(p, "teine"); return 2; });
        Check(first.Path == Path.Combine(root, "Klient_2026-10-27_1405.xlsx") && first.Result == 1, "esimene salvestus soovitud nimega");
        Check(second.Path == Path.Combine(root, "Klient_2026-10-27_1405 (2).xlsx") && second.Result == 2, "teine salvestus → (2)");
        Check(File.ReadAllText(first.Path) == "esimene" && File.ReadAllText(second.Path) == "teine", "olemasolevat faili üle ei kirjutatud");
        Check(Directory.GetFiles(root).Length == 2 && Directory.GetDirectories(root).Length == 0, "kausta ei jäänud ajutisi faile ega kaustu");
        Check(tempSeen != null && Path.GetDirectoryName(Path.GetDirectoryName(tempSeen)) == root && Path.GetFileName(Path.GetDirectoryName(tempSeen))!.StartsWith(".~")
              && Path.GetExtension(tempSeen) == ".xlsx",
            "ajutine fail on sihtkausta peidetud alamkaustas (sama köide, aatomiline ümbernimetamine) ja laiendiga .xlsx");
        bool failed = false;
        try { ExportFileNames.SaveUnique<int>(root, "viga.xlsx", _ => throw new InvalidOperationException("kirjutaja viga")); }
        catch (InvalidOperationException) { failed = true; }
        Check(failed && !File.Exists(Path.Combine(root, "viga.xlsx")) && Directory.GetDirectories(root).Length == 0, "kirjutaja viga: kausta faili ega ajutist kausta ei jää");

        string localJson = Path.Combine(root, "alam", "local.json");
        Check(LocalSettings.Load(localJson).ExportFolder == "", "puuduv local.json → vaikeväärtused");
        var local = new LocalSettings { ExportFolder = @"C:\Monitor\Import", ExportFolderHintShown = true };
        Check(local.Save(out _, localJson), "local.json salvestub (kaust luuakse)");
        var back = LocalSettings.Load(localJson);
        Check(back.ExportFolder == @"C:\Monitor\Import" && back.ExportFolderHintShown && back.LastExportFolder == "", "local.json tagasi lugemine");
        File.WriteAllText(localJson, "{\"export_folder\":\"D:\\\\X\",\"tulevane_voti\":5}");
        var withExtra = LocalSettings.Load(localJson);
        withExtra.LastExportFolder = "E:\\Y";
        withExtra.Save(out _, localJson);
        Check(File.ReadAllText(localJson).Contains("tulevane_voti") && LocalSettings.Load(localJson).ExportFolder == "D:\\X", "tundmatu võti jääb alles");
        File.WriteAllText(localJson, "{ katki");
        Check(LocalSettings.Load(localJson).ExportFolder == "" && !File.Exists(localJson + ".tmp"), "vigane local.json → vaikeväärtused");
    }
    finally { Directory.Delete(root, true); }
}

// ── Jüri 02.11 nestingu töövoog: peatamise põhjus, peatamisnupp, ootekaart, märk, kiirklahvid, ajalimiidi tekst (NestRunStatus, NestRunReport) ──
{
    // Automaatne uus arvutus (sisend muutus) ei ole kasutaja Stopp; Stopp on tähtsam, kui mõlemad juhtusid.
    Check(NestRunStatus.CauseOf(false, false) == NestRunCause.None && NestRunStatus.CauseOf(true, false) == NestRunCause.UserStop
          && NestRunStatus.CauseOf(false, true) == NestRunCause.InputChanged && NestRunStatus.CauseOf(true, true) == NestRunCause.UserStop,
        "peatamise põhjus: Stopp / sisendi muudatus / mõlemad → Stopp");
    Check(NestRunStatus.IsInputRestart(NestEndReason.UserStop, true, NestRunCause.InputChanged)
          && NestRunStatus.IsInputRestart(NestEndReason.None, true, NestRunCause.InputChanged)
          && !NestRunStatus.IsInputRestart(NestEndReason.UserStop, true, NestRunCause.UserStop)
          && !NestRunStatus.IsInputRestart(NestEndReason.MemoryLimit, false, NestRunCause.InputChanged)
          && !NestRunStatus.IsInputRestart(NestEndReason.EngineExit, true, NestRunCause.InputChanged)
          && !NestRunStatus.IsInputRestart(NestEndReason.None, false, NestRunCause.InputChanged),
        "teenuse UserStop + sisendi muudatus = uus arvutus; mootori viga jääb veaks; lõpuni jõudnud arvutus ei ole uus arvutus");
    Check(NestRunStatus.ReasonLogText(NestEndReason.UserStop, true) == "InputChanged" && NestRunStatus.ReasonLogText(NestEndReason.UserStop, false) == "UserStop"
          && NestRunStatus.CauseLogNote(NestRunCause.InputChanged) == " (restart (input changed))" && NestRunStatus.CauseLogNote(NestRunCause.UserStop) == " (Stop pressed)"
          && NestRunStatus.CauseLogNote(NestRunCause.None) == "",
        "logi eristab: „InputChanged … restart (input changed)” vs „UserStop (Stop pressed)”");
    Check(NestRunStatus.RestartStatusText("et") == "Muudatus – arvutan uuesti…" && NestRunStatus.RestartStatusText("en") == "Changed – recalculating…",
        "uue arvutuse olekutekst (et/en)");
    // Peatamisnupp: „Katkesta” enne esimest paigutust, siis „Kasuta parimat (87/143 tk)”.
    Check(NestRunStatus.StopButtonText(false, 0, 143, "et") == "Katkesta" && NestRunStatus.StopButtonText(true, 87, 143, "et") == "Kasuta parimat (87/143 tk)"
          && NestRunStatus.StopButtonText(false, 0, 0, "en") == "Cancel" && NestRunStatus.StopButtonText(true, 87, 143, "en") == "Use best (87/143 pcs)",
        "peatamisnupu tekst enne ja pärast esimest paigutust (et/en)");
    Check(NestRunStatus.StopButtonToolTip(false, "et").Contains("(Esc)") && NestRunStatus.StopButtonToolTip(true, "en").Contains("(Esc)")
          && NestRunStatus.StopButtonToolTip(true, "et").Contains("parima"),
        "peatamisnupu vihje nimetab Esc-i");
    // Ootekaart: teenuse etapp, enne esimest teadet neutraalne tekst; riba ajaeelarve järgi, kui see on teada.
    Check(NestRunStatus.BusySubtitle(null, "et") == "Otsin paigutust…" && NestRunStatus.BusySubtitle("  ", "en") == "Searching for a layout…"
          && NestRunStatus.BusySubtitle("otsin esimest paigutust… 12 s", "et") == "Otsin esimest paigutust… 12 s"
          && NestRunStatus.BusySubtitle("paranemist pole 5 s…", "en") == "Paranemist pole 5 s…",
        "ootekaardi alapealkiri on teenuse etapp (suure algustähega), enne esimest teadet neutraalne");
    Check(NestRunStatus.BudgetSeconds(true, true, 60) == 10 && NestRunStatus.BudgetSeconds(false, true, 60) == 60 && NestRunStatus.BudgetSeconds(false, false, 300) == null,
        "ajaeelarve: kiire 10 s, valitud „Arvutusaeg”, automaatne = teadmata");
    Check(NestRunStatus.ProgressFraction(TimeSpan.FromSeconds(5), 10) is { } half && Math.Abs(half - 0.5) < 1e-9
          && NestRunStatus.ProgressFraction(TimeSpan.FromSeconds(11), 10) == null && NestRunStatus.ProgressFraction(TimeSpan.FromSeconds(1), null) == null
          && NestRunStatus.ProgressFraction(TimeSpan.Zero, 10) == 0,
        "edenemisriba: osa eelarvest; eelarve ületatud või teadmata → määramata riba");
    // Lõuendi märk: põhjus.
    Check(NestRunStatus.StaleBadgeText(NestStaleKind.NoLayout, "et") == "Nesting ei ole ajakohane – viimane arvutus ei andnud paigutust."
          && NestRunStatus.StaleBadgeText(NestStaleKind.Changed, "en") == "Nesting is not up to date – the data has changed."
          && NestRunStatus.StaleBadgeText(NestStaleKind.AutoOff, "et").EndsWith("automaatne arvutus on väljas.")
          && NestRunStatus.StaleBadgeText(NestStaleKind.Stopped, "en").Contains("cancelled") && NestRunStatus.StaleBadgeText(NestStaleKind.Error, "et").Contains("olekurida"),
        "märgi tekst nimetab põhjuse (et/en)");
    // Kiirklahvid: F5 alati (ka tekstiväljal ja arvutuse ajal, muidu värskendaks Frame lehte), Ctrl/Shift+F5 täpsem, Esc ainult arvutuse ajal ja mitte tekstiväljal/menüüs.
    Check(NestRunStatus.ShortcutFor(true, false, false, false, false, false, false, false) == NestShortcut.Recalculate
          && NestRunStatus.ShortcutFor(true, false, true, false, false, false, true, false) == NestShortcut.Precise
          && NestRunStatus.ShortcutFor(true, false, false, true, false, true, false, false) == NestShortcut.Precise
          && NestRunStatus.ShortcutFor(true, false, false, false, true, false, false, false) == NestShortcut.None,
        "F5 = arvuta uuesti, Ctrl+F5 / Shift+F5 = täpsem nesting, Alt+F5 = mitte midagi");
    Check(NestRunStatus.ShortcutFor(false, true, false, false, false, true, false, false) == NestShortcut.Stop
          && NestRunStatus.ShortcutFor(false, true, false, false, false, false, false, false) == NestShortcut.None
          && NestRunStatus.ShortcutFor(false, true, false, false, false, true, true, false) == NestShortcut.None
          && NestRunStatus.ShortcutFor(false, true, false, false, false, true, false, true) == NestShortcut.None
          && NestRunStatus.ShortcutFor(false, true, true, false, false, true, false, false) == NestShortcut.None
          && NestRunStatus.ShortcutFor(false, false, false, false, false, true, false, false) == NestShortcut.None,
        "Esc peatab ainult arvutuse ajal; tekstiväljal, avatud menüüs ja Ctrl+Esc-iga jääb tavaline töö");
    // Ajalimiit ilma paigutuseta: tegutsemist juhatav tekst; „vali pikem aeg” ainult siis, kui pikemat saab valida.
    string quickEt = NestRunReport.EmptyResultText(NestEndReason.TimeLimit, null, null, null, 1, null, "et", new NestRunReport.NoLayoutContext(10.2, true, true));
    string quickEn = NestRunReport.EmptyResultText(NestEndReason.TimeLimit, null, null, null, 2, null, "en", new NestRunReport.NoLayoutContext(9.6, true, true));
    string shortEt = NestRunReport.EmptyResultText(NestEndReason.TimeLimit, null, null, null, 1, null, "et", new NestRunReport.NoLayoutContext(60, false, false));
    string maxEt = NestRunReport.EmptyResultText(NestEndReason.TimeLimit, null, null, null, 2, null, "et", new NestRunReport.NoLayoutContext(300, false, true));
    string maxEn = NestRunReport.EmptyResultText(NestEndReason.TimeLimit, null, null, null, 1, null, "en", new NestRunReport.NoLayoutContext(300, false, true));
    Check(quickEt == "Mootor ei leidnud paigutust ajaga 10 s. Proovi „Täpsem nesting” (Ctrl+F5) või kontrolli detaili kontuuri."
          && quickEn == "The engine found no layout in 10 s. Try “Precise nesting” (Ctrl+F5), fewer sheet sizes or check the part outline.",
        $"kiire nesting ilma paigutuseta: aeg ja „Täpsem nesting” („{quickEt}” / „{quickEn}”)");
    Check(shortEt == "Mootor ei leidnud paigutust ajaga 60 s. Vali pikem arvutusaeg (Reeglid → Täpsem) või kontrolli detaili kontuuri.",
        $"valitud lühem aeg: soovitab pikemat aega („{shortEt}”)");
    Check(maxEt == "Mootor ei leidnud paigutust ajaga 300 s. Kontrolli detaili kontuuri või kasuta vähem lehesuurusi."
          && maxEn == "The engine found no layout in 300 s. Check the part outline." && !maxEt.Contains("pikem") && !maxEn.Contains("longer"),
        $"automaatne/suurim aeg: ei ütle „vali pikem aeg” („{maxEt}” / „{maxEn}”)");
    Check(NestRunReport.EmptyResultText(NestEndReason.UserStop, null, null, null, 1, null, "et", new NestRunReport.NoLayoutContext(3, true, true))
          == "Arvutus peatati (Stopp) enne esimest paigutust.",
        "kasutaja Stopp: tekst muutmata");
}

// ── Kiri v2 (Jüri 08.11): kogus failinimest (linnuke „Võta kogus failinimest”), arvuti seade, Monitoris puuduvad töökeskused ──
{
    var cases = new (string File, int? Quantity)[]
    {
        ("detail_16TK.dxf", 16), ("detail_16tk.DXF", 16), ("plaat-4 pcs v2.dxf", 4), ("osa 3шт.dxf", 3), ("osa 3 ШТ.dxf", 3),
        (@"C:\joonised\5mm\EM-2758_7688+B_12TK.dxf", 12), ("/home/x/kast 2 tk.dxf", 2), ("kast_2\ttk.dxf", 2), ("A1_2TK_joonis3.dxf", 2),
        ("0756 3 pce.dxf", 3), ("0838+B-4pcs.dxf", 4), ("E_5 PC.dxf", 5), ("F (6tk).dxf", 6), ("plaat_10tk_v2.dxf", 10),
        ("vana_2tk_uus_5tk.dxf", 5), ("detail_007TK.dxf", 7),
        ("A2TK.dxf", null), ("PLAAT_10.dxf", null), ("D_0TK.dxf", null), ("kast_2tkx.dxf", null), ("kast_2tkõ.dxf", null), ("kast_2штук.dxf", null),
        ("16TK_detail.dxf", null), ("detail.dxf", null), ("", null), ("detail_99999999999TK.dxf", null), ("kast-3pcsa.dxf", null), ("kast 5 tk2.dxf", 5),
        // Ülevaatus: üle 99999 ei ole kogus (tellimuse number) – sobitus ei loe, impordil 1; piiril 99999 on kogus.
        ("tellimus_100000TK.dxf", null), ("detail_99999TK.dxf", 99999), ("detail_4tk_1234567tk.dxf", 4),
    };
    foreach (var (file, quantity) in cases)
        Check(FileNameQuantity.Find(file) == quantity, $"kogus failinimest: „{file}” → {(quantity?.ToString() ?? "puudub")} (sai {FileNameQuantity.Find(file)?.ToString() ?? "puudub"})");
    Check(FileNameQuantity.QuantityOrOne("detail.dxf") == 1 && FileNameQuantity.QuantityOrOne("detail_8TK.dxf") == 8 && FileNameQuantity.QuantityOrOne(null) == 1
          && FileNameQuantity.QuantityOrOne("tellimus_250000TK.dxf") == 1 && FileNameQuantity.MaxQuantity == 99_999,
        "kogus failinimest: sobituseta 1");

    string kiriDir = Path.Combine(Path.GetTempPath(), "kiri-v2-" + Guid.NewGuid().ToString("N")[..8]);
    try
    {
        string localJson = Path.Combine(kiriDir, "local.json");
        Check(!LocalSettings.Load(localJson).QuantityFromFileName, "local.json: „Võta kogus failinimest” vaikimisi väljas");
        var local = LocalSettings.Load(localJson);
        local.QuantityFromFileName = true;
        Check(local.Save(out _, localJson) && LocalSettings.Load(localJson).QuantityFromFileName && File.ReadAllText(localJson).Contains("\"quantity_from_file_name\": true"),
            "local.json: „Võta kogus failinimest” salvestub arvuti seadena (quantity_from_file_name)");
    }
    finally { if (Directory.Exists(kiriDir)) Directory.Delete(kiriDir, true); }

    Check(OperationCatalogRules.RetiredDefaultCodes.SequenceEqual(new[] { "WELD", "PAINT" }), "Monitoris puuduvad töökeskused: WELD, PAINT");
    Check(OperationCatalogRules.IsRetiredDefault("WELD", "Keevitus") && OperationCatalogRules.IsRetiredDefault(" paint ", "värvimine ")
          && !OperationCatalogRules.IsRetiredDefault("WELD", "Keevitus Monitori koodiga") && !OperationCatalogRules.IsRetiredDefault("PAINDE1", "Painutus 1")
          && !OperationCatalogRules.IsRetiredDefault("KOMPL", "Komplekteerimine") && !OperationCatalogRules.IsRetiredDefault(null, null),
        "tarnitud WELD/PAINT peidetakse, kasutaja ümbernimetatud kirje ja Monitori töökeskused jäävad");
    // Tarnitud vaikefail: ainult Monitori töökeskused (PAINDE1/2, KEERE, LIHV, LISATOO, ALLHANGE, KOMPL), WELD ja PAINT eemaldatud.
    string repo = AppContext.BaseDirectory;
    while (!File.Exists(Path.Combine(repo, "Calculaator.sln"))) repo = Path.GetDirectoryName(repo) ?? throw new Exception("Calculaator.sln puudub");
    var shipped = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "src", "Calculaator.App", "ConfigData", "part_operations.json")))
        .RootElement.EnumerateArray().Select(e => e.GetProperty("code").GetString()!).ToList();
    Check(shipped.Count > 0 && !shipped.Intersect(OperationCatalogRules.RetiredDefaultCodes).Any() && shipped.Contains("PAINDE1") && shipped.Contains("KOMPL"),
        $"ConfigData/part_operations.json ilma WELD/PAINT-ita ({string.Join(", ", shipped)})");
}

// ── Jüri 10.11: jäägiladu (JaagiladuTests.cs) ──
await WorkspaceTests.JaagiladuTests.RunAsync(Check);

Console.WriteLine($"Workspace: {passed} checks passed.");

namespace WorkspaceTests { public sealed record NamedPart(string Name); }
