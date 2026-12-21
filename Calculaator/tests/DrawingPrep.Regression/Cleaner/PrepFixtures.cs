using ACadSharp.IO;
using static DwgScaleFixtures;

/// <summary>Kirjutab DxfSorter.Checks --prep-checks jaoks sünteetilised joonised (ainult ACadSharp; kliendifaile ei kasutata).</summary>
static class PrepFixtures
{
    public static int Write(string dir)
    {
        Directory.CreateDirectory(dir);
        // 1:6 — detail 100 × 50 mm joonistatud 6× väiksemana, A3 leht ja kirjanurk (Calculaatori T3).
        var scale6 = NewDoc("Millimeters");
        PartView(scale6, 6, 100, 50);
        SheetWithTitleBlock(scale6, 1);
        DwgScaleFixtures.Write(scale6, Path.Combine(dir, "scale6.dwg"));   // nimega, sest PrepFixtures.Write(string) varjaks using static Write(CadDocument, string)
        DxfWriter.Write(Path.Combine(dir, "scale6.dxf"), scale6, false, null, (_, _) => { });
        // Kolm sarnast mõõdetud vaadet üksteise kohal (Calculaatori V1 "stack").
        var stack = DwgViewChoiceChecks.StackDoc(new[] { new DwgViewChoiceChecks.View(150, 50, 1), new DwgViewChoiceChecks.View(150, 45, 1), new DwgViewChoiceChecks.View(150, 40, 1) });
        DwgScaleFixtures.Write(stack, Path.Combine(dir, "three-views.dwg"));
        // Ühikuta, mõõtudeta, lehe ja kirjanurgata: mõõtkava ei saa teada (Calculaatori T4).
        var unitless = NewDoc("Unitless");
        Rect(unitless, 0, 10, 100, 50);
        Hole(unitless, 50, 35, 5);
        DxfWriter.Write(Path.Combine(dir, "unitless.dxf"), unitless, false, null, (_, _) => { });
        // Millimeetrid, leht ja kirjanurk, aga mõõtudeta: mõõtkava ×1 on eeldatud (Calculaatori T4).
        var assumed = NewDoc("Millimeters");
        Rect(assumed, 0, 0, 100, 50);
        SheetWithTitleBlock(assumed, 1);
        Hole(assumed, 50, 25, 5);
        DxfWriter.Write(Path.Combine(dir, "assumed.dxf"), assumed, false, null, (_, _) => { });
        // Kaks mõõtu ×6 ja kaks ×1 samal vaatel: mõõtkava vastuolu, põhjendus on mõõtkava hoiatuses (Calculaatori T5).
        var conflict = NewDoc("Millimeters");
        Rect(conflict, 0, 0, 40, 20);
        Hole(conflict, 20, 10, 2);
        SheetWithTitleBlock(conflict, 1);
        var six = Style(conflict, "S6", 6);
        var one = Style(conflict, "S1", 1);
        Linear(conflict, six, 0, 0, 40, 0);
        Linear(conflict, six, 0, 0, 0, 20, vertical: true);
        Linear(conflict, one, 0, 10, 20, 10);
        Linear(conflict, one, 10, 0, 10, 20, vertical: true);
        DxfWriter.Write(Path.Combine(dir, "conflict.dxf"), conflict, false, null, (_, _) => { });
        Console.WriteLine("PASS: DrawingPrep testjoonised kirjutatud: " + dir);
        return 0;
    }
}
