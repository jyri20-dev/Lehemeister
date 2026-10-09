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
        Console.WriteLine("PASS: DrawingPrep testjoonised kirjutatud: " + dir);
        return 0;
    }
}
