using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Core.Models;

namespace WorkspaceTests;

/// <summary>
/// Jüri 08.11 (kiri v2): detailide nimekirja vaated ja valik (<see cref="PartsListLogic"/>), detaili kustutamine partii hetktõmmisest ja
/// lehtedelt ning nestingu lõuendi suum kursori kohale (<see cref="CanvasZoom"/>) – ilma WPF-ita. Kutsutakse Program.cs-ist.
/// </summary>
public static class PartsListTests
{
    public static void Run(Action<bool, string> check)
    {
        bool Near(double a, double b, double tol = 1e-9) => Math.Abs(a - b) <= tol;

        // ── Suum kursori kohale ──
        // Lehe nurk lõuendil 36 px (joonlaud 28 + 8). Hiir vaates x = 300, kerimisnihe 100 → lõuendil 400. Mõõtkava 0,2 → 0,24 (×1,2).
        double origin = 36, oldScale = 0.2, newScale = 0.24, mouse = 300, offset = 100, canvas = offset + mouse;
        double world = (canvas - origin) / oldScale;
        double next = CanvasZoom.OffsetToKeepPoint(canvas, mouse, origin, oldScale, newScale);
        check(Near(next, 172.8, 1e-9), $"suum: uus kerimisnihe 172,8 ({next})");
        check(Near((next + mouse - origin) / newScale, world), "suum: kursori all olev lehe punkt jääb kursori alla (sama maailma punkt)");
        double back = CanvasZoom.OffsetToKeepPoint(next + mouse, mouse, origin, newScale, oldScale);
        check(Near(back, offset, 1e-9), $"suum sisse ja välja samas kohas annab algse kerimisnihke ({back})");
        // Y-telg: lehe y = 300 mm 1500 mm lehel on lõuendil origin + (1500 − 300) × mõõtkava – sama valem (lineaarne mõõtkavas).
        double sheetH = 1500, y = 300, viewY = 120;
        double cy = origin + (sheetH - y) * oldScale, offY = cy - viewY;
        double nextY = CanvasZoom.OffsetToKeepPoint(cy, viewY, origin, oldScale, newScale);
        check(Near(origin + (sheetH - y) * newScale - nextY, viewY), "suum Y-teljel: lehe punkt jääb kursori alla");
        check(Near(nextY - offY, (sheetH - y) * (newScale - oldScale)), "suum Y-teljel: nihe kasvab punkti kaugusega lehe ülaservast");
        check(CanvasZoom.Clamp(-12, 2000, 800) == 0 && CanvasZoom.Clamp(1500, 2000, 800) == 1200 && CanvasZoom.Clamp(50, 600, 800) == 0
              && CanvasZoom.Clamp(double.NaN, 2000, 800) == 0, "suum: kerimisnihe piiratakse vahemikku 0 … sisu − vaade");
        check(CanvasZoom.NextZoom(1, 1 / 1.2, 1, 8) == 1 && Near(CanvasZoom.NextZoom(1, 1.2, 1, 8), 1.2) && CanvasZoom.NextZoom(7.5, 1.2, 1, 8) == 8,
            "suum: tegur 100 % … 800 % (välja suumimine peatub, kui leht mahub)");
        check(Near(CanvasZoom.OffsetToKeepPoint(400, 300, origin, 0, 0.24), 100), "suum: vigane mõõtkava jätab vaate paigale");

        // ── Vaade seadetes ──
        check(new AppSettings().PartsListView == PartsListViews.Hybrid && PartsListViews.Normalize(null) == PartsListViews.Hybrid
              && PartsListViews.Normalize(" TruTops ") == PartsListViews.TruTops && PartsListViews.Normalize("muu") == PartsListViews.Hybrid,
            "detailide nimekirja vaade: vaikimisi hübriid, „trutops” tõstutundetu, tundmatu = hübriid");

        // ── Tekstid ──
        check(PartsListLogic.ThicknessText(8) == "8,0" && PartsListLogic.ThicknessText(1.5) == "1,5" && PartsListLogic.ThicknessText(0.75) == "0,75"
              && PartsListLogic.ThicknessText(12) == "12,0", "paksus TruTopsi kujul: 8,0 · 1,5 · 0,75 · 12,0");
        check(PartsListLogic.GroupText("Star 12", 8, "HARDOX450") == "Star 12 · 8,0 HARDOX450"
              && PartsListLogic.GroupText(null, null, "S355") == "pink? · ? S355" && PartsListLogic.GroupText(" ", 4, "", english: true) == "machine? · 4,0",
            "hübriidvaate päis: „Star 12 · 8,0 HARDOX450”, puuduv pink/paksus märgitud");
        check(PartsListLogic.MaterialKey("Must teras", "S355", "", 8) == PartsListLogic.MaterialKey(" must teras", "s355 ", null, 8.0004)
              && PartsListLogic.MaterialKey("Must teras", "S355", "", 8) != PartsListLogic.MaterialKey("Must teras", "S355", "", 10)
              && PartsListLogic.MaterialKey("Must teras", "S355", "", null).EndsWith("|?"),
            "materjali võti: rühm, mark, seisund, paksus (tõstutundetu, paksus 3 kohta)");
        check(PartsListLogic.MaterialKey("Must teras", "S355", "", 8, "S355 JR 8") != PartsListLogic.MaterialKey("Must teras", "S355", "", 8, "S355 J2 8")
              && PartsListLogic.MaterialKey("Must teras", "S355", "", 8, " s355 jr 8") == PartsListLogic.MaterialKey("Must teras", "S355", "", 8, "S355 JR 8"),
            "materjali võti: sama kuvanimega S355 JR ja S355 J2 on eri materjal");

        // ── Ctrl+Shift valik ──
        string s355_8 = PartsListLogic.MaterialKey("Must teras", "S355", "", 8), hardox8 = PartsListLogic.MaterialKey("Must teras", "HARDOX450", "", 8),
            s355_10 = PartsListLogic.MaterialKey("Must teras", "S355", "", 10);
        var a = new PartsListLogic.Entry("a", 0, "STAR12", s355_8);
        var b = new PartsListLogic.Entry("b", 0, "STAR12", s355_8);
        var c = new PartsListLogic.Entry("c", 1, "LASER1", s355_8);
        var d = new PartsListLogic.Entry("d", 2, "STAR12", hardox8);
        var e = new PartsListLogic.Entry("e", 3, "star12", s355_10);
        var all = new[] { a, b, c, d, e };
        check(PartsListLogic.GroupSelect(all, a, PartsListLogic.Cell.Material).SequenceEqual(new[] { "a", "b", "c" }),
            "Ctrl+Shift+klõps materjalil: kõik sama materjaliga detailid (ka teisel pingil)");
        var byMachine = PartsListLogic.GroupSelect(all, a, PartsListLogic.Cell.Machine);
        check(byMachine.SequenceEqual(new[] { "a", "b" }) && !byMachine.Contains("d") && !byMachine.Contains("e"),
            "Ctrl+Shift+klõps pingil: sama pink JA sama materjal (TruTopsi viga – kõik sama pingi detailid – ei kordu)");
        check(PartsListLogic.GroupSelect(all, d, PartsListLogic.Cell.Machine).SequenceEqual(new[] { "d" })
              && PartsListLogic.GroupSelect(all, e, PartsListLogic.Cell.Material).SequenceEqual(new[] { "e" }),
            "Ctrl+Shift valik: teine materjal / paksus jääb välja");
        var header = new PartsListLogic.Entry("", 1, "LASER1", s355_8);   // hübriidvaate päis ankruna (rea id puudub)
        check(PartsListLogic.GroupSelect(all, header, PartsListLogic.Cell.Machine).SequenceEqual(new[] { "c" }),
            "Ctrl+Shift+klõps päise pingil: selle partii (pink + materjal) detailid");

        // ── Materjali / pingi muutmine valikul ──
        var toHardox = PartsListLogic.PlanChange(new[] { a, c }, null, hardox8);
        check(toHardox.Count == 2 && toHardox[0].Target == new PartsListLogic.Target("STAR12", hardox8) && toHardox[0].Entries.Single() == a
              && toHardox[1].Target == new PartsListLogic.Target("LASER1", hardox8) && toHardox[1].Entries.Single() == c,
            "„Muuda materjali…”: iga detail oma pingiga uue materjali partiisse");
        var toLaser = PartsListLogic.PlanChange(new[] { a, b, c }, "LASER1", null);
        check(toLaser.Count == 1 && toLaser[0].Target == new PartsListLogic.Target("LASER1", s355_8) && toLaser[0].Entries.Select(x => x.RowId).SequenceEqual(new[] { "a", "b" }),
            "„Muuda pinki…”: oma materjaliga uue pingi partiisse; juba sellel pingil olev detail ei liigu");
        check(PartsListLogic.PlanChange(new[] { a, a, b }, "star12", s355_8).Count == 0, "muutmine samale pingile ja materjalile: midagi ei liigu");
        var batches = new[] { new PartsListLogic.Target("STAR12", s355_8), new PartsListLogic.Target("LASER1", s355_8),
            new PartsListLogic.Target("STAR12", hardox8), new PartsListLogic.Target("STAR12", s355_10) };
        check(PartsListLogic.FindBatch(batches, toLaser[0].Target) == 1 && PartsListLogic.FindBatch(batches, toHardox[1].Target) == -1
              && PartsListLogic.FindBatch(batches, new PartsListLogic.Target("star12", hardox8)) == 2,
            "sihtpartii: olemasolev sama pingi ja materjaliga partii, muidu uus (-1)");

        // ── Valik avab partii ──
        check(PartsListLogic.BatchToOpen(new[] { c }, 0) == 1 && PartsListLogic.BatchToOpen(new[] { a }, 0) == null
              && PartsListLogic.BatchToOpen(new[] { a, c }, 0) == null && PartsListLogic.BatchToOpen(Array.Empty<PartsListLogic.Entry>(), 0) == null,
            "detaili valik teises partiis avab selle partii; mitme detaili valik partiid ei vaheta");
        check(!PartsListLogic.DeleteNeedsConfirmation(1, 0) && PartsListLogic.DeleteNeedsConfirmation(1, 2) && PartsListLogic.DeleteNeedsConfirmation(2, 0),
            "kustutamine küsib kinnitust, kui detail on paigutatud või kustutatakse mitu");

        // ── Nimekirja read ──
        var hybrid = PartsListLogic.Layout(5, all, hybrid: true, collapsed: new HashSet<int> { 1 });
        string Show(IEnumerable<PartsListLogic.Row> rows) => string.Join(" ", rows.Select(r => r.IsHeader ? "H" + r.Batch : r.Entry!.RowId));
        check(Show(hybrid) == "H0 a b H1 H2 d H3 e H4", $"hübriidvaade: päis + detailid, kokku pandud partii ainult päisena, tühi partii päisega ({Show(hybrid)})");
        var flat = PartsListLogic.Layout(5, all, hybrid: false, collapsed: new HashSet<int> { 1 });
        check(Show(flat) == "a b c d e", $"TruTopsi vaade: kõik detailid ühes nimekirjas ({Show(flat)})");

        // ── Kustutamine teise partii hetktõmmisest ──
        ProjectPlacedPart P(string id) => new() { Id = id, Name = id };
        var snap = new ProjectFile
        {
            Rows = new() { new ProjectRow { Id = "x" }, new ProjectRow { Id = "y" }, new ProjectRow { Id = "z" } },
            Nesting = new ProjectNestingState
            {
                CurrentSheetIndex = 2,
                Sheets = new()
                {
                    new ProjectNestingSheet { Index = 0, PlacedParts = new() { P("x"), P("y") } },
                    new ProjectNestingSheet { Index = 1, PlacedParts = new() { P("x") } },
                    new ProjectNestingSheet { Index = 2, PlacedParts = new() { P("z") }, RepeatCount = 3 },
                },
            },
        };
        check(PartsListLogic.PlacedCount(snap.Nesting, "x") == 2 && PartsListLogic.PlacedCount(snap.Nesting, "z") == 3
              && PartsListLogic.PlacedCount((ProjectNestingState?)null, "x") == null, "teise partii paigutatud kogus lehtedelt (lehe kordused arvestatud)");
        int removed = PartsListLogic.RemoveRows(snap, new HashSet<string> { "x" });
        check(removed == 1 && snap.Rows.Select(r => r.Id).SequenceEqual(new[] { "y", "z" }), "kustutamine: rida kaob partii hetktõmmisest");
        check(snap.Nesting!.Sheets.Count == 2 && snap.Nesting.Sheets[0].PlacedParts.Single().Id == "y" && snap.Nesting.Sheets[1].PlacedParts.Single().Id == "z"
              && snap.Nesting.Sheets.Select(s => s.Index).SequenceEqual(new[] { 0, 1 }) && snap.Nesting.CurrentSheetIndex == 1 && snap.Nesting.NestStale,
            "kustutamine: paigutused kaovad, tühi leht kaob, lehed nummerdatakse, nesting vananenuks");
        var noNest = new ProjectFile { Rows = new() { new ProjectRow { Id = "q" } } };
        check(PartsListLogic.RemoveRows(noNest, new HashSet<string> { "q" }) == 1 && noNest.Rows.Count == 0 && noNest.Nesting == null,
            "kustutamine nestinguta partiist");

        // ── Kustutamine elavatelt lehtedelt ──
        Part Pt(string id) => new() { Id = id, Name = id };
        var sheets = new List<NestSheet>
        {
            new() { Index = 0, PlacedParts = new() { new PlacedPart { Part = Pt("x") }, new PlacedPart { Part = Pt("y"), SheetIndex = 0 } } },
            new() { Index = 1, PlacedParts = new() { new PlacedPart { Part = Pt("x"), SheetIndex = 1 } } },
            new() { Index = 2, RepeatCount = 2, PlacedParts = new() { new PlacedPart { Part = Pt("y"), SheetIndex = 2 } } },
        };
        check(PartsListLogic.PlacedCount(sheets, "y") == 3 && PartsListLogic.PlacedCount(Array.Empty<NestSheet>(), "y") == null,
            "elavate lehtede paigutatud kogus (kordused arvestatud)");
        var kept = PartsListLogic.RemovePlacements(sheets, new HashSet<string> { "x" }, out int gone);
        check(gone == 2 && kept.Count == 2 && kept.All(s => s.PlacedParts.All(p => p.Part.Id == "y"))
              && kept.Select(s => s.Index).SequenceEqual(new[] { 0, 1 }) && kept[1].PlacedParts[0].SheetIndex == 1,
            "kustutatud detaili eksemplarid kaovad lehtedelt, tühi leht kaob, lehed nummerdatakse");
    }
}
