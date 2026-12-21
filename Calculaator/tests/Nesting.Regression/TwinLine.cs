// 2.7.29 (Jüri 14.10): TwinLine (ühislõige) detaili kaupa. Kahe TwinLine-detaili vahel on kiire laius (twinline_beam_mm, vaikimisi 0,125 mm),
// kõigil teistel paaridel tavaline vahe (paksuse järgi) – MITTE KUNAGI väiksem kui nõutud. Detail on TwinLine, kui kasutaja nii seadis või (seadmata
// detail) kui ta on neljakandiline. Lahendaja teab ühte vahet (item_item_minimum_spacing): TwinLine-detailide ruudustikud (plokid) nestitakse üheks
// üksuseks tavavahega teiste suhtes ja laiendatakse pärast tegelikeks detailideks. 0 mm ei ole enam vahe.
// Ainult sünteetilised detailid. "--twinline" käivitab ainult selle osa.
using System.Text.Json;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

static class TwinLine
{
    private static Part Rect(string name, double w, double h, int qty, double thickness = 3) => TwinLineGeometry.Rect(name, w, h, qty, thickness);
    private static Part Make(string name, int qty, double thickness, params List<Point2D>[] rings) => TwinLineGeometry.Make(name, qty, thickness, rings);
    private static List<Point2D> Box(double x, double y, double w, double h) => TwinLineGeometry.Box(x, y, w, h);
    private static List<Point2D> Ellipse(double cx, double cy, double a, double b, int n = 90) => TwinLineGeometry.Ellipse(cx, cy, a, b, n);
    private static List<Point2D> Banana(double inner, double outer, double spanDeg, int n = 60) => TwinLineGeometry.Banana(inner, outer, spanDeg, n);
    private static double Closest(IEnumerable<NestSheet> sheets, double cap = 3) => TwinLineGeometry.Closest(sheets, cap);
    private static double ClosestWhere(IEnumerable<NestSheet> sheets, Func<PlacedPart, PlacedPart, bool> pair, double cap = 3) => TwinLineGeometry.ClosestWhere(sheets, pair, cap);
    private static bool BothTwin(PlacedPart a, PlacedPart b) => TwinLineGeometry.BothTwin(a, b);
    private static bool Mixed(PlacedPart a, PlacedPart b) => TwinLineGeometry.Mixed(a, b);
    private static bool NeitherTwin(PlacedPart a, PlacedPart b) => TwinLineGeometry.NeitherTwin(a, b);

    private static int _passed, _failed;
    private static void Check(bool condition, string name)
    {
        if (condition) { _passed++; Console.WriteLine("PASS: " + name); }
        else { _failed++; Console.WriteLine("FAIL: " + name); }
    }

    private static Part Twin(Part p, bool on = true) { p.TwinLineSetting = on; return p; }
    private static Part Auto(Part p) { p.TwinLineSetting = null; return p; }

    private static PlacedPart At(Part part, double x, double y, double angle = 0, bool mx = false, bool my = false)
    {
        var pp = new PlacedPart { Part = part, X = x, Y = y };
        PartPlacement.Apply(pp, angle, mx, my);
        pp.X = x; pp.Y = y;
        return pp;
    }

    private static NestSheet Sheet(double w, double h, params PlacedPart[] parts) => new() { Width = w, Height = h, PlacedParts = parts.ToList() };

    public static async Task RunAsync(string psExe)
    {
        RuleByShape();
        PartSettingAndJson();
        PairRules();
        Validator();
        LayoutRebuildAndRemnant();
        BlockPlanning();
        BlockExpansion();
        ZeroGap();
        await LegacyService();
        await RealSolver(psExe);
        Console.WriteLine($"TwinLine: {_passed} checks passed, {_failed} failed.");
        if (_failed > 0) throw new Exception($"FAIL: {_failed} TwinLine check(s) failed");
    }

    // ── Vaikimisi: neljakandiline detail on TwinLine, muu mitte ─────────────────────────────────────────────
    private static void RuleByShape()
    {
        var lshape = new List<Point2D> { new(0, 0), new(180, 0), new(180, 45), new(45, 45), new(45, 150), new(0, 150) };
        var rotated = Box(0, 0, 100, 40).Select(p => new Point2D(p.X * Math.Cos(0.5) - p.Y * Math.Sin(0.5) + 300, p.X * Math.Sin(0.5) + p.Y * Math.Cos(0.5) + 200)).ToList();
        var chamfer = new List<Point2D> { new(10, 0), new(100, 0), new(100, 50), new(0, 50), new(0, 10) };
        var withMidpoints = new List<Point2D> { new(0, 0), new(50, 0), new(100, 0), new(100, 25), new(100, 50), new(50, 50), new(0, 50), new(0, 25) };
        var notched = new List<Point2D> { new(0, 0), new(40, 0), new(40, 10), new(60, 10), new(60, 0), new(100, 0), new(100, 50), new(0, 50) };
        var rounded = new List<Point2D>();
        for (int c = 0; c < 4; c++)
        {
            double cx = c is 0 or 3 ? 90 : 10, cy = c is 0 or 1 ? 40 : 10;
            for (int i = 0; i <= 6; i++) { double t = (c * 90 + i * 15) * Math.PI / 180; rounded.Add(new(cx + 10 * Math.Cos(t), cy + 10 * Math.Sin(t))); }
        }
        var parallelogram = new List<Point2D> { new(0, 0), new(100, 0), new(130, 50), new(30, 50) };
        Check(TwinLineRule.IsRectangular(new List<List<Point2D>> { Box(0, 0, 100, 50) }), "rectangle: TwinLine by default");
        Check(TwinLineRule.IsRectangular(new List<List<Point2D>> { Box(0, 0, 210, 140), Box(30, 30, 40, 80), Box(140, 30, 40, 80) }), "rectangle with two holes: TwinLine by default (holes are allowed)");
        Check(TwinLineRule.IsRectangular(new List<List<Point2D>> { rotated }), "rectangle turned by a small angle: still a rectangle (four right angles)");
        Check(TwinLineRule.IsRectangular(new List<List<Point2D>> { withMidpoints }), "rectangle with extra points on its edges: still a rectangle");
        Check(TwinLineRule.IsRectangular(new List<List<Point2D>>()) && TwinLineRule.IsRectangular(null), "a part without outlines is its width × height rectangle");
        Check(!TwinLineRule.IsRectangular(new List<List<Point2D>> { lshape }), "L-shape: not TwinLine by default");
        Check(!TwinLineRule.IsRectangular(new List<List<Point2D>> { Ellipse(30, 30, 30, 30) }), "disc: not TwinLine by default");
        Check(!TwinLineRule.IsRectangular(new List<List<Point2D>> { chamfer }), "rectangle with a chamfered corner: not TwinLine by default");
        Check(!TwinLineRule.IsRectangular(new List<List<Point2D>> { notched }), "rectangle with a notch: not TwinLine by default");
        Check(!TwinLineRule.IsRectangular(new List<List<Point2D>> { rounded }), "rectangle with rounded corners: not TwinLine by default");
        Check(!TwinLineRule.IsRectangular(new List<List<Point2D>> { parallelogram }), "parallelogram: not TwinLine by default (the angles are not right angles)");
        Check(!TwinLineRule.IsRectangular(new List<List<Point2D>> { Box(0, 0, 100, 50), Box(200, 0, 100, 50) }), "two separate rectangles in one part: not TwinLine by default");
        Check(!TwinLineRule.IsRectangular(new List<List<Point2D>> { new List<Point2D> { new(0, 0), new(100, 0), new(50, 70) } }), "triangle: not TwinLine by default");
        Check(Math.Abs(TwinLineRule.FillRatio(new List<List<Point2D>> { Box(0, 0, 100, 50) }) - 1) < 1e-9 && TwinLineRule.FillRatio(new List<List<Point2D>> { lshape }) < 0.6,
            "fill ratio: 1 for a rectangle, below 0.6 for the L-shape");
    }

    // ── Detaili seadistus: automaatne / kasutaja valik, projekt (JSON) ────────────────────────────────────
    private static void PartSettingAndJson()
    {
        var rect = Rect("R", 100, 50, 2); var disc = Make("D", 2, 3, Ellipse(30, 30, 30, 30));
        Check(rect.TwinLineSetting == null && rect.TwinLineAllowed && !disc.TwinLineAllowed, "a part nobody has set is automatic: the rectangle is on, the disc is off");
        disc.TwinLineAllowed = true; rect.TwinLineAllowed = false;
        // 2.7.30 (Jüri 22.10): TwinLine ainult kandilistel detailidel – ka käsitsi ei saa kaarjat/ümarat detaili sisse lülitada.
        Check(!disc.TwinLineAllowed && rect.TwinLineSetting == false && !rect.TwinLineAllowed,
            "a disc switched on by hand stays off (TwinLine only for rectangular parts, 2.7.30); a rectangle can be switched off");
        var arc = Make("Kaar", 1, 3, Banana(70, 95, 90)); arc.TwinLineSetting = true;
        var oldDisc = JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(disc))!;
        Check(!arc.TwinLineAllowed && oldDisc.TwinLineSetting == true && !oldDisc.TwinLineAllowed,
            "an arced part and a disc read from an older project with TwinLine=true are not TwinLine parts");
        var onRect = Rect("O", 40, 30, 1); onRect.TwinLineSetting = true; var back = JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(onRect))!;
        var backRect = JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(rect))!;
        var auto = Rect("A", 20, 20, 1); var backAuto = JsonSerializer.Deserialize<Part>(JsonSerializer.Serialize(auto))!;
        Check(back.TwinLineAllowed && backRect.TwinLineSetting == false && backAuto.TwinLineSetting == null && backAuto.TwinLineAllowed,
            "the setting survives a copy through JSON (LayoutRebuild, snapshots): true, false and automatic");
        // 2.7.28 salvestas Part.TwinLineAllowed = false kõigile; see võti ei tohi uut vaikimisi reeglit blokeerida
        var old = JsonSerializer.Deserialize<Part>("{\"Id\":\"x\",\"Name\":\"x\",\"TwinLineAllowed\":false,\"Outlines\":[[{\"X\":0,\"Y\":0},{\"X\":10,\"Y\":0},{\"X\":10,\"Y\":10},{\"X\":0,\"Y\":10}]]}")!;
        Check(old.TwinLineSetting == null && old.TwinLineAllowed, "a 2.7.28 part JSON with TwinLineAllowed=false is read as automatic (the rectangle is on)");
        // Kontuurid vahetuvad: automaatne väärtus järgib
        var changing = Rect("C", 100, 50, 1);
        Check(changing.TwinLineAllowed, "before the outline changes: rectangle");
        changing.Outlines = new() { Ellipse(30, 30, 30, 30) };
        Check(!changing.TwinLineAllowed, "after the outlines are replaced the automatic value follows the new shape");
    }

    // ── Paaripõhine vahe ───────────────────────────────────────────────────────────────────────────
    private static void PairRules()
    {
        var t1 = Twin(Rect("T1", 20, 20, 1)); var t2 = Twin(Rect("T2", 30, 30, 1)); var x = Twin(Rect("X", 20, 20, 1), false);
        var on = new NestRules(5, 10, TwinLine: true);
        Check(on.PairGap(t1, t2) == 0.125 && on.PairGap(t1, x) == 5 && on.PairGap(x, t1) == 5 && on.PairGap(x, x) == 5, "pair gaps with TwinLine on: TwinLine+TwinLine 0.125, every other pair the ordinary 5 mm");
        var off = new NestRules(5, 10);
        Check(off.PairGap(t1, t2) == 5 && !off.IsTwinLinePair(t1, t2) && !off.IsTwinLine, "TwinLine off: every pair the ordinary spacing");
        Check(new NestRules(7.5, 10, TwinLine: true, TwinLineBeamMm: 0.2).PairGap(t1, t2) == 0.2, "the beam is a setting: 0.2 mm");
        Check(new NestRules(5, 10, TwinLine: true, TwinLineBeamMm: 0).PairGap(t1, t2) == 0 && new NestRules(5, 10, TwinLine: true, TwinLineBeamMm: 9).BeamMm == 2 && new NestRules(5, 10, TwinLine: true, TwinLineBeamMm: -1).BeamMm == 0,
            "beam 0 allowed (two TwinLine parts touch), a damaged beam is corrected (9 → 2, -1 → 0)");
        Check(new NestRules(1, 10, TwinLine: true, TwinLineBeamMm: 2).PairGap(t1, t2) == 1, "TwinLine never makes a pair wider than the ordinary spacing");
        Check(Math.Abs(on.PairToleranceMm(t1, t2) - 0.001) < 1e-12 && on.PairToleranceMm(t1, x) == 0.01 && off.PairToleranceMm(t1, t2) == 0.01, "tolerance: 0.001 mm between two TwinLine parts, the ordinary 0.01 mm elsewhere");
        Check(Math.Abs(on.PairTestGap(t1, t2) - 0.124) < 1e-12 && Math.Abs(on.PairTestGap(t1, x) - 4.99) < 1e-12, "PairTestGap = pair gap − tolerance (manual editing and the validator use it)");
        Check(on.EffectiveGap == 5 && off.EffectiveGap == 5, "EffectiveGap is the ordinary spacing (the largest any pair needs)");
        // Töö-rühm
        Check(on.AllTwinLine(new[] { t1, t2 }) && !on.AllTwinLine(new[] { t1, x }) && !on.AllTwinLine(Array.Empty<Part>()) && !off.AllTwinLine(new[] { t1, t2 }), "AllTwinLine: only with the switch on and every part on");
        var all = on.ForGroup(new[] { t1, t2 });
        Check(all.Gap == 0.125 && !all.TwinLine && all.EffectiveGap == 0.125 && Math.Abs(all.ToleranceMm - 0.001) < 1e-12, "a group of TwinLine parts only is solved with the beam as one spacing");
        var mixed = on.ForGroup(new[] { t1, x });
        Check(mixed.Gap == 5 && !mixed.TwinLine && mixed.ToleranceMm == 0.01, "a mixed group is solved with the ordinary spacing (the blocks carry the beam)");
        Check(off.ForGroup(new[] { t1, t2 }).Gap == 5, "TwinLine off: the group spacing is the ordinary one");
        Check(new AppSettings().TwinLineBeamMm == 0.125 && PartSpacingPolicy.DefaultTwinLineBeamMm == 0.125, "default beam is 0.125 mm");
    }

    // ── Lõplik valideerija ─────────────────────────────────────────────────────────────────────────
    private static void Validator()
    {
        var t = Twin(Rect("T", 20, 20, 2)); var x = Twin(Rect("X", 20, 20, 2), false);
        var on = new NestRules(5, 5, TwinLine: true);
        NestSheet Two(Part a, Part b, double bx) => Sheet(400, 100, At(a, 10, 10), At(b, bx, 10));
        Check(NestValidator.Validate(new[] { Two(t, t, 30.125) }, on).Count == 0, "TwinLine+TwinLine at exactly 0.125 mm: valid");
        Check(NestValidator.Validate(new[] { Two(t, t, 30.1245) }, on).Count == 0 && NestValidator.Validate(new[] { Two(t, t, 30.123) }, on).Any() && NestValidator.Validate(new[] { Two(t, t, 30) }, on).Any(),
            "TwinLine+TwinLine: 0.1245 valid (0.001 slack), 0.123 and touching refused");
        Check(NestValidator.Validate(new[] { Two(t, x, 30.125) }, on).Any(v => v.Kind == NestViolationKind.TooClose), "TwinLine part next to another part at 0.125 mm: refused (the pair needs 5 mm)");
        Check(NestValidator.Validate(new[] { Two(x, t, 30.125) }, on).Any(), "…and the order of the two parts does not matter");
        Check(NestValidator.Validate(new[] { Two(t, x, 35) }, on).Count == 0 && NestValidator.Validate(new[] { Two(t, x, 34.99) }, on).Count == 0 && NestValidator.Validate(new[] { Two(t, x, 34.9) }, on).Any(),
            "TwinLine part next to another part: 5 mm valid, 4.99 valid (0.01 slack), 4.9 refused");
        Check(NestValidator.Validate(new[] { Two(x, x, 30.125) }, on).Any() && NestValidator.Validate(new[] { Two(x, x, 35) }, on).Count == 0, "two parts without TwinLine: the ordinary 5 mm");
        var off = new NestRules(5, 5);
        Check(NestValidator.Validate(new[] { Two(t, t, 30.125) }, off).Any() && NestValidator.Validate(new[] { Two(t, t, 35) }, off).Count == 0, "TwinLine off: two TwinLine-capable parts still need the ordinary 5 mm");
        var message = NestValidator.Validate(new[] { Two(t, x, 30.125) }, on).First(v => v.Kind == NestViolationKind.TooClose).Message;
        Check(message.Contains("5") && !message.Contains("0,125") && !message.Contains("TwinLine"), "the message of a mixed pair names the 5 mm: " + message);
        var message2 = NestValidator.Validate(new[] { Two(t, t, 30) }, on).First(v => v.Kind == NestViolationKind.TooClose).Message;
        Check((message2.Contains("0,125") || message2.Contains("0.125")) && message2.Contains("TwinLine"), "the message of a TwinLine pair names 0.125 and TwinLine: " + message2);
        // Servavaru ei muutu
        var edge = Sheet(100, 50, At(t, 5, 5));
        Check(NestValidator.Validate(new[] { edge }, on).Count == 0 && NestValidator.Validate(new[] { edge }, new NestRules(5, 5.5, TwinLine: true)).Any(v => v.Kind == NestViolationKind.OutsideSheet),
            "the edge margin is not touched by TwinLine");
        // Kolm detaili: TwinLine-paar korras, kolmas (muu) liiga lähedal → eemaldatakse üks, jääk kehtib
        var three = Sheet(400, 100, At(t, 10, 10), At(t, 30.125, 10), At(x, 50.25, 10));
        var removed = NestValidator.RemoveInvalid(new List<NestSheet> { three }, on);
        Check(removed.Count == 1 && NestValidator.Validate(new[] { three }, on).Count == 0, "RemoveInvalid on a TwinLine pair with a close other part: one part is removed, the rest is valid");
        // Käsitsi muutmise reegel: sama paarireegel
        var shape = on.ShapeOf(At(t, 10, 10));
        Check(NestGeometry.Conflicts(shape, 10, 10, shape, 30.115, 10, on.PairTestGap(t, t)) && !NestGeometry.Conflicts(shape, 10, 10, shape, 30.1245, 10, on.PairTestGap(t, t))
              && NestGeometry.Conflicts(shape, 10, 10, shape, 30.2, 10, on.PairTestGap(t, x)) && !NestGeometry.Conflicts(shape, 10, 10, shape, 35, 10, on.PairTestGap(t, x)),
            "manual move check (PairTestGap): TwinLine pair 0.115 refused / 0.1245 accepted, mixed pair 0.2 refused / 5 accepted");
    }

    // ── Kordusleht / lehe säästmine / jääk ──────────────────────────────────────────────────────────
    private static void LayoutRebuildAndRemnant()
    {
        var t = Twin(Rect("R", 100, 50, 2)); var x = Twin(Rect("Y", 100, 50, 2), false);
        var rules = new NestRules(5, 0, TwinLine: true);
        NestSheet One(Part p) => Sheet(300, 50, At(p, 0, 0));
        NestSheet Both(Part a, Part b, double bx) => Sheet(300, 50, At(a, 0, 0), At(b, bx, 0));
        var original = new List<NestSheet> { One(t), One(t) };
        Check(LayoutRebuild.CanReplace(original, new[] { Both(t, t, 100.125) }, rules), "sheet saving: two TwinLine parts 0.125 mm apart are accepted");
        Check(!LayoutRebuild.CanReplace(original, new[] { Both(t, t, 100.1) }, rules), "sheet saving: 0.1 mm between two TwinLine parts is refused");
        var originalMixed = new List<NestSheet> { One(t), One(x) };
        Check(!LayoutRebuild.CanReplace(originalMixed, new[] { Both(t, x, 100.125) }, rules), "sheet saving: a TwinLine part and another part 0.125 mm apart: refused");
        Check(LayoutRebuild.CanReplace(originalMixed, new[] { Both(t, x, 105) }, rules), "sheet saving: …and 5 mm apart accepted");
        // Kordus-kloonid kannavad seadistuse
        var parts = LayoutRebuild.Parts(new[] { Sheet(300, 50, At(t, 0, 0), At(x, 110, 0)) });
        Check(parts.Single(p => p.Id == "R").TwinLineAllowed && !parts.Single(p => p.Id == "Y").TwinLineAllowed, "LayoutRebuild.Parts keeps each part's TwinLine setting");
        Check(Math.Abs(SheetRemnant.Of(Both(t, x, 105), rules.EffectiveGap).UsedLength - 210) < 1e-9, "remnant uses the ordinary spacing");
    }

    // ── Plokkide planeerimine ───────────────────────────────────────────────────────────────────────
    private static void BlockPlanning()
    {
        var sheets = new[] { (3000.0, 1500.0, "3000x1500") };
        var rules = new NestRules(5, 10, TwinLine: true);
        // Jaotus
        int Members(List<(int Columns, int Rows, int Count)> d) => d.Sum(b => b.Columns * b.Rows * b.Count);
        foreach (int n in new[] { 2, 3, 7, 10, 13, 40, 97, 225, 500, 1001 })
        {
            var d = TwinLineBlocks.Decompose(n, 29, 14, 100.125, 50.125);
            Check(Members(d) == n && d.All(b => b.Columns >= 1 && b.Columns <= 29 && b.Rows >= 1 && b.Rows <= 14), $"decomposition of {n} copies adds up and respects the sheet limits ({string.Join(", ", d.Select(b => $"{b.Count}×{b.Columns}×{b.Rows}"))})");
        }
        var ten = TwinLineBlocks.Decompose(10, 29, 14, 100.125, 100.125);
        Check(ten.Count == 1 && ten[0].Columns * ten[0].Rows == 10 && ten[0].Count == 1, "10 equal copies make one block (no loose copies)");
        var prime = TwinLineBlocks.Decompose(7, 29, 14, 100.125, 100.125);
        Check(prime.All(b => b.Columns * b.Rows >= 2) && Members(prime) == 7, "7 copies make blocks without a loose copy");
        // Plaan
        var t = Rect("T", 200, 100, 40); var one = Rect("Yks", 200, 100, 1); var disc = Make("D", 20, 3, Ellipse(30, 30, 30, 30)); var offRect = Twin(Rect("Va", 150, 80, 12), false);
        var parts = new List<Part> { t, one, disc, offRect };
        var plan = TwinLineBlocks.Plan(parts, sheets, rules);
        Check(plan.HasBlocks && plan.Blocks.Count >= 1, "the plan makes blocks of the 40 TwinLine copies");
        Check(plan.SolverParts.Contains(one) && plan.SolverParts.Contains(disc) && plan.SolverParts.Contains(offRect), "a single TwinLine copy, a non-TwinLine disc and a switched-off rectangle go to the solver as they are (the same objects)");
        Check(!plan.SolverParts.Contains(t), "the TwinLine rectangle itself is replaced by blocks");
        int blocked = plan.SolverParts.Where(p => plan.Blocks.ContainsKey(p.Id)).Sum(p => p.Quantity * plan.Blocks[p.Id].Members.Count);
        int loose = plan.SolverParts.Where(p => p.Id == "T").Sum(p => p.Quantity);
        Check(blocked + loose == 40, $"every copy is in a block or loose: {blocked} + {loose} = 40");
        Check(plan.Blocks.Values.All(b => b.Members.All(m => ReferenceEquals(m.Part, t))), "block members are the real part objects");
        var block = plan.Blocks.Values.First();
        Check(Math.Abs(block.Part.WidthMm - (block.Columns * 200 + (block.Columns - 1) * 0.125)) < 1e-9 && Math.Abs(block.Part.HeightMm - (block.Rows * 100 + (block.Rows - 1) * 0.125)) < 1e-9,
            "block box = columns × 200 + (columns − 1) × 0.125 by rows × 100 + (rows − 1) × 0.125");
        Check(Math.Abs(NestGeometry.NetArea(block.Part) - block.Members.Count * 20000) < 1e-6 && Math.Abs(new NestSheet { PlacedParts = { At(block.Part, 0, 0) } }.UsedArea - block.Members.Count * 20000) < 1e-6,
            "block area (and the sheet used area the search scores with) = members × 20000 mm²");
        Check(plan.Blocks.Values.All(b => b.Part.Id.StartsWith("tlb:") && b.Part.ThicknessMm == 3 && b.Part.MaterialKey == "S355"), "blocks carry the thickness and material of their part");
        // Lüliti väljas / TwinLine-detaile pole
        Check(!TwinLineBlocks.Plan(parts, sheets, new NestRules(5, 10)).HasBlocks, "TwinLine off: no blocks");
        Check(!TwinLineBlocks.Plan(new List<Part> { disc, offRect }, sheets, rules).HasBlocks, "no TwinLine part: no blocks");
        // Tükeldus
        var halves = TwinLineBlocks.Plan(new List<Part> { Rect("Suur", 200, 100, 400) }, sheets, rules, new TwinLineBlockOptions(2, 1));
        var full = TwinLineBlocks.Plan(new List<Part> { Rect("Suur", 200, 100, 400) }, sheets, rules, new TwinLineBlockOptions(1, 1));
        Check(halves.Blocks.Values.Max(b => b.Part.WidthMm * b.Part.HeightMm) < full.Blocks.Values.Max(b => b.Part.WidthMm * b.Part.HeightMm) + 1e-9
              && halves.Blocks.Values.All(b => b.Part.WidthMm * b.Part.HeightMm <= 0.5 * 2980 * 1480 + 1e-6),
            "split 2×1 makes blocks of at most half a sheet's area");
        // Detail, mis ei mahu plokina: hiiglaslik
        var huge = Plan1(Rect("Hiid", 1400, 700, 4));
        Check(huge.SolverParts.Sum(p => huge.Blocks.TryGetValue(p.Id, out var b) ? p.Quantity * b.Members.Count : p.Quantity) == 4,
            "a large part (1400 × 700) still accounts for all 4 copies (blocks that fit the sheet, or loose copies)");
        // Mittetäisnurkne ... aga TwinLine sees: täitetegur alla 0,8 ei moodusta plokke
        var thin = Twin(Make("Kolmnurk", 10, 3, new List<Point2D> { new(0, 0), new(90, 0), new(30, 70) }));
        Check(!Plan1(thin).HasBlocks, "a part that fills less than 80 % of its box (a triangle) makes no blocks even when switched on");
        TwinLinePlan Plan1(Part p) => TwinLineBlocks.Plan(new List<Part> { p }, sheets, rules);
    }

    // ── Plokkide laiendamine: täpne tagasiviimine tegelikeks detailideks ─────────────────────────────────────
    private static void BlockExpansion()
    {
        var sheets = new[] { (1000.0, 800.0, "1000x800") };
        var frame = Make("Raam", 12, 3, Box(0, 0, 80, 60), Box(10, 10, 20, 40), Box(50, 10, 20, 40)); // rectangle with two holes
        foreach (bool trueShape in new[] { true, false })
        {
            var rules = new NestRules(5, 10, trueShape, true, TwinLine: true);
            var plan = TwinLineBlocks.Plan(new List<Part> { frame }, sheets, rules);
            var block = plan.Blocks.Values.OrderByDescending(b => b.Members.Count).First();
            int bad = 0, total = 0; double nearest = double.MaxValue;
            foreach (double angle in new[] { 0.0, 90, 180, 270, 45, 17.5 })
                foreach (bool mx in new[] { false, true })
                    foreach (bool my in new[] { false, true })
                    {
                        var pp = At(block.Part, 100, 120, angle, mx, my);
                        var members = TwinLinePlan.ExpandOne(block, pp, rules);
                        total++;
                        if (members.Count != block.Members.Count) { bad++; continue; }
                        // vertex sets: the union of member rings must be the block's rings (true shape); every member lies inside the block footprint
                        var blockRings = PartPlacement.SheetRings(pp);
                        var blockPoints = blockRings.SelectMany(r => r).ToList();
                        var memberPoints = members.SelectMany(m => PartPlacement.SheetRings(m)).SelectMany(r => r).ToList();
                        bool Covered(List<Point2D> from, List<Point2D> by) => from.All(p => by.Any(q => Math.Abs(p.X - q.X) < 1e-6 && Math.Abs(p.Y - q.Y) < 1e-6));
                        if (trueShape && !(Covered(memberPoints, blockPoints) && Covered(blockPoints, memberPoints))) bad++;
                        if (!trueShape) // the box of the block holds the boxes of the members
                        {
                            foreach (var m in members)
                            {
                                var shape = rules.ShapeOf(m);
                                if (m.X < pp.X - 1e-6 || m.Y < pp.Y - 1e-6 || m.X + shape.Width > pp.X + pp.Width + 1e-6 || m.Y + shape.Height > pp.Y + pp.Height + 1e-6) bad++;
                            }
                        }
                        var sheet = Sheet(1000, 800, members.ToArray());
                        double least = ClosestWhere(new[] { sheet }, (_, _) => true, 1);
                        nearest = Math.Min(nearest, least);
                        var violations = NestValidator.Validate(new[] { sheet }, new NestRules(5, 0, trueShape, true, TwinLine: true));
                        if (violations.Any(v => v.Kind == NestViolationKind.TooClose)) bad++;
                    }
            Check(bad == 0, $"block expansion ({(trueShape ? "true shape" : "boxes")}): {total} placements (6 angles × 4 mirrors) expand exactly – member rings equal the block rings, every pair passes the 0.125 mm check");
            Check(trueShape ? nearest >= 0.125 - 1e-6 && nearest < 0.125 + 1e-6 : nearest >= 0.125 - 1e-6, $"members are {nearest:0.########} mm apart ({(trueShape ? "exactly the beam" : "at least the beam")})");
        }
        // Täisnurkse pöörde puhul on sammud ruudustiku sammud
        var r2 = new NestRules(5, 10, TwinLine: true);
        var p2 = TwinLineBlocks.Plan(new List<Part> { frame }, sheets, r2);
        var b2 = p2.Blocks.Values.OrderByDescending(b => b.Members.Count).First();
        var ex = TwinLinePlan.ExpandOne(b2, At(b2.Part, 50, 60, 0), r2);
        var xs = ex.Select(m => Math.Round(m.X - 50, 6)).Distinct().OrderBy(v => v).ToList();
        Check(xs.Count == b2.Columns && xs.Zip(xs.Skip(1), (a, b) => Math.Round(b - a, 6)).All(d => Math.Abs(d - 80.125) < 1e-6), "the columns of the grid are 80 + 0.125 = 80.125 mm apart");
        // Sheet-level Expand: tavaline detail jääb, plokk laieneb, kordused säilivad
        var plain = Rect("Tavaline", 30, 30, 1);
        var sheetsIn = new List<NestSheet> { new() { Width = 1000, Height = 800, RepeatCount = 3, SheetName = "L", PlacedParts = { At(plain, 5, 5), At(b2.Part, 100, 100) } } };
        var expanded = p2.Expand(sheetsIn, r2);
        Check(expanded.Count == 1 && expanded[0].RepeatCount == 3 && expanded[0].SheetName == "L" && expanded[0].PlacedParts.Count == 1 + b2.Members.Count && expanded[0].PlacedParts.All(p => !p.Part.Id.StartsWith("tlb:")),
            "Expand keeps the sheet (repeat count, name), keeps ordinary parts and replaces the block by its members");
    }

    // ── 0 mm ei ole enam vahe ────────────────────────────────────────────────────────────────────────
    private static void ZeroGap()
    {
        Check(!PartSpacingPolicy.IsAllowed(0, 3) && !PartSpacingPolicy.IsAllowed(0, 25), "0 mm is not an allowed spacing (any thickness)");
        Check(PartSpacingPolicy.IsAllowed(5, 3) && !PartSpacingPolicy.IsAllowed(4.9, 3) && PartSpacingPolicy.IsAllowed(7.5, 8) && !PartSpacingPolicy.IsAllowed(7, 8) && PartSpacingPolicy.IsAllowed(10, 20) && PartSpacingPolicy.IsAllowed(15, 25) && !PartSpacingPolicy.IsAllowed(14, 25),
            "the minimum by thickness still applies: 5 (≤5 mm), 7.5 (≤10), 10 (≤20), 15 mm");
        Check(PartSpacingPolicy.AutomaticMm(3) == 5 && PartSpacingPolicy.AutomaticMm(8) == 10 && PartSpacingPolicy.AutomaticMm(20) == 14 && PartSpacingPolicy.AutomaticMm(25) == 25, "the automatic (blank) spacing by thickness is unchanged");
        Check(!PartSpacingPolicy.IsAllowed(double.NaN, 3) && !PartSpacingPolicy.IsAllowed(5, 0) && !PartSpacingPolicy.IsAllowed(-1, 3), "NaN, thickness 0 and negative spacing are refused");
    }

    // ── Vana nestingu teenus (varuheuristika) ───────────────────────────────────────────────────────
    private static async Task LegacyService()
    {
        var legacy = new NestingService();
        var rules = new NestRules(5, 0, TwinLine: true);
        var sheets = await legacy.BuildNestAsync(new[] { Rect("L", 40, 30, 6) }, 400, 100, rules.EffectiveGap, 0);
        Check(sheets.Sum(s => s.ProducedPartCount) == 6 && NestValidator.Validate(sheets, rules).Count == 0 && ClosestWhere(sheets, (_, _) => true, 9) >= 5 - 1e-6,
            "legacy heuristic with TwinLine on: the ordinary 5 mm spacing everywhere (it knows no pairs), all parts placed, result valid");
    }

    // ── Päris lahendaja ────────────────────────────────────────────────────────────────────────────
    private static async Task RealSolver(string psExe)
    {
        var ps = new PackingSolverNestingService(exePath: psExe) { TimeLimitSeconds = _ => 5 };
        Task<NestOutcome> Nest(Part[] parts, (double, double, string)[] sheets, NestRules rules, int step = 90, double seconds = 6)
            => ps.NestAsync(new NestRequest(parts, sheets, rules, step, seconds, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);

        // 1) ainult TwinLine-detailid: kiire kõigil paaridel (nagu 2.7.28)
        var rect = Rect("A", 100, 50, 2);
        var allOn = new NestRules(5, 0, TwinLine: true);
        var narrow = await Nest(new[] { rect }, new[] { (200.2, 50.0, "kitsas") }, allOn);
        double tt = ClosestWhere(narrow.Sheets, BothTwin, 3);
        Check(narrow.Sheets.Count == 1 && narrow.Sheets[0].PlacedParts.Count == 2 && narrow.Removed.Count == 0 && tt >= 0.125 - 1e-6 && tt < 0.21,
            $"TwinLine parts only, 200.2 mm sheet: both 100 mm parts side by side, {tt:0.####} mm apart (the beam)");
        Check(narrow.Rules != null && narrow.Rules.IsTwinLine && narrow.Rules.Gap == 5 && narrow.Rules.EffectiveGap == 5 && narrow.Rules.BeamMm == 0.125, "the outcome carries the job rules (ordinary 5 mm + the TwinLine switch) for manual editing");
        var tooNarrow = await Nest(new[] { rect }, new[] { (200.1, 50.0, "liiga kitsas") }, allOn);
        Check(tooNarrow.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) == 2, "TwinLine parts only, 200.1 mm sheet: 200 + 0.125 does not fit, two sheets (the beam is real)");

        // 2) TwinLine väljas: tavaline vahe kõigile
        var offRules = new NestRules(5, 0);
        var off = await Nest(new[] { rect }, new[] { (205.3, 50.0, "5 mm") }, offRules);
        var offSplit = await Nest(new[] { rect }, new[] { (204.9, 50.0, "5 mm kitsas") }, offRules);
        Check(off.Sheets.Count == 1 && off.Sheets[0].PlacedParts.Count == 2 && Closest(off.Sheets, 9) >= 5 - 1e-6 && offSplit.Sheets.Sum(s => Math.Max(1, s.RepeatCount)) == 2,
            "TwinLine off: 205.3 mm fits two parts (gap ≥ 5), 204.9 mm needs two sheets – as in 2.7.28 with the switch off");

        // 3) Segatud töö: ristkülikud TwinLine, kettad mitte
        var lbracket = new List<Point2D> { new(0, 0), new(60, 0), new(60, 15), new(15, 15), new(15, 50), new(0, 50) };
        Part[] MixedParts() => new[] { Rect("R100x50", 100, 50, 24), Rect("R60x60", 60, 60, 10), Make("Ketas", 10, 3, Ellipse(25, 25, 25, 25)), Make("L", 8, 3, lbracket) };
        var onRules = new NestRules(5, 10, TwinLine: true);
        var mixed = await Nest(MixedParts(), new[] { (1000.0, 600.0, "1000x600") }, onRules);
        var totals = MixedParts().Sum(p => p.Quantity);
        int placed = mixed.Sheets.Sum(s => s.ProducedPartCount);
        double mtt = ClosestWhere(mixed.Sheets, BothTwin, 6), mtx = ClosestWhere(mixed.Sheets, Mixed, 6), mxx = ClosestWhere(mixed.Sheets, NeitherTwin, 6);
        Console.WriteLine($"MEASURE mixed: sheets {mixed.Sheets.Sum(s => Math.Max(1, s.RepeatCount))}, placed {placed}/{totals}, closest TwinLine-TwinLine {mtt:0.####}, TwinLine-other {mtx:0.####}, other-other {mxx:0.####}");
        Check(placed == totals && mixed.Removed.Count == 0 && mixed.Skipped.Count == 0, "mixed job (rectangles + discs + L-brackets), TwinLine on: every part placed, nothing removed or skipped");
        Check(mixed.Sheets.SelectMany(s => s.PlacedParts).All(p => !p.Part.Id.StartsWith("tlb:")), "the result holds the real parts, no block objects");
        Check(mixed.Sheets.SelectMany(s => s.PlacedParts).GroupBy(p => p.Part.Id).All(g => g.Count() == MixedParts().First(p => p.Id == g.Key).Quantity), "the quantities of every part type are exactly as asked");
        Check(NestValidator.Validate(mixed.Sheets, onRules).Count == 0, "the pair rule validator accepts the whole layout");
        Check(mtx >= 5 - 1e-6 && mxx >= 5 - 1e-6, $"a TwinLine part and any other part: {mtx:0.####} mm, two other parts: {mxx:0.####} mm – never closer than the required 5 mm");
        Check(mtt >= 0.125 - 1e-6, $"two TwinLine parts: {mtt:0.######} mm – never closer than the beam");
        Check(mixed.Sheets.SelectMany(s => s.PlacedParts).Where(p => p.Part.Id == "R100x50").All(p => Math.Abs(p.Part.Outlines[0].Max(q => q.X) - 100) < 1e-9), "part geometry is unchanged (outlines, size)");
        var offMixed = await Nest(MixedParts(), new[] { (1000.0, 600.0, "1000x600") }, new NestRules(5, 10));
        double allMin = Closest(offMixed.Sheets, 9);
        int sheetsOn = mixed.Sheets.Sum(s => Math.Max(1, s.RepeatCount)), sheetsOff = offMixed.Sheets.Sum(s => Math.Max(1, s.RepeatCount));
        Console.WriteLine($"MEASURE mixed: sheets with TwinLine {sheetsOn}, without {sheetsOff}; closest pair without TwinLine {allMin:0.####}");
        Check(allMin >= 5 - 1e-6 && offMixed.Sheets.Sum(s => s.ProducedPartCount) == totals, "TwinLine off on the same job: every pair at 5 mm or more, all placed");
        Check(sheetsOn <= sheetsOff, $"TwinLine on never needs more sheets than off on this job ({sheetsOn} ≤ {sheetsOff})");

        // 3b) Suurem segatud töö: TwinLine-detailid saavad oma lehtedel kiire vahe, teised tavavahe, ükski paar ei ole nõutust lähemal
        Part[] BigMixed() => new[] { Rect("B100x50", 100, 50, 280), Rect("B60x60", 60, 60, 90), Make("BKetas", 24, 3, Ellipse(25, 25, 25, 25)), Make("BL", 20, 3, lbracket) };
        var bigTotal = BigMixed().Sum(p => p.Quantity);
        var bigOn = await Nest(BigMixed(), new[] { (1000.0, 600.0, "1000x600") }, onRules, seconds: 20);
        var bigOff = await Nest(BigMixed(), new[] { (1000.0, 600.0, "1000x600") }, new NestRules(5, 10), seconds: 20);
        double bTT = ClosestWhere(bigOn.Sheets, BothTwin, 6), bTX = ClosestWhere(bigOn.Sheets, Mixed, 6), bXX = ClosestWhere(bigOn.Sheets, NeitherTwin, 6);
        int bigSheetsOn = bigOn.Sheets.Sum(s => Math.Max(1, s.RepeatCount)), bigSheetsOff = bigOff.Sheets.Sum(s => Math.Max(1, s.RepeatCount));
        Console.WriteLine($"MEASURE big mixed: sheets with TwinLine {bigSheetsOn}, without {bigSheetsOff}; closest TwinLine-TwinLine {bTT:0.####}, TwinLine-other {bTX:0.####}, other-other {bXX:0.####}");
        Console.WriteLine($"MEASURE big mixed detail: placed {bigOn.Sheets.Sum(s => s.ProducedPartCount)}/{bigTotal}, removed {bigOn.Removed.Count}, skipped {bigOn.Skipped.Sum(k => k.Quantity)}, violations {NestValidator.Validate(bigOn.Sheets, onRules).Count}, end {bigOn.EndReason}");
        Check(bigOn.Sheets.Sum(s => s.ProducedPartCount) == bigTotal && bigOn.Removed.Count == 0 && bigOn.Skipped.Count == 0 && NestValidator.Validate(bigOn.Sheets, onRules).Count == 0,
            "bigger mixed job, TwinLine on: all parts placed, the pair rule validator accepts the layout");
        Check(bTT >= 0.125 - 1e-6 && bTT < 0.2, $"…two TwinLine parts are at the beam ({bTT:0.######} mm) on the TwinLine sheets");
        Check(bTX >= 5 - 1e-6 && bXX >= 5 - 1e-6, $"…a TwinLine part and another part {bTX:0.####} mm, two other parts {bXX:0.####} mm: never closer than 5");
        Check(bigSheetsOn <= bigSheetsOff, $"…and it needs no more sheets than the ordinary spacing ({bigSheetsOn} ≤ {bigSheetsOff})");

        // 3c) Plokkide variant (mõõtmise jaoks, ei ole vaikimisi): sama reegel, detailid terved
        var savedVariants = PackingSolverNestingService.TwinLineVariants;
        try
        {
            PackingSolverNestingService.TwinLineVariants = new[] { new TwinLineBlockOptions(2, 2, 90, 24) };
            var blockRun = await Nest(MixedParts(), new[] { (1000.0, 600.0, "1000x600") }, onRules, seconds: 8);
            check_blocks(blockRun);
        }
        finally { PackingSolverNestingService.TwinLineVariants = savedVariants; }
        void check_blocks(NestOutcome run)
        {
            Check(run.Sheets.Sum(s => s.ProducedPartCount) == totals && run.Removed.Count == 0 && run.Skipped.Count == 0 && NestValidator.Validate(run.Sheets, onRules).Count == 0
                  && run.Sheets.SelectMany(s => s.PlacedParts).All(p => !p.Part.Id.StartsWith("tlb:")),
                "block variant (2×2, at most 24 copies): all parts placed as real parts, the pair rule validator accepts the layout");
            Check(ClosestWhere(run.Sheets, Mixed, 6) >= 5 - 1e-6 && ClosestWhere(run.Sheets, NeitherTwin, 6) >= 5 - 1e-6 && ClosestWhere(run.Sheets, BothTwin, 6) >= 0.125 - 1e-6,
                "block variant: independently measured pairs hold (mixed ≥ 5, other ≥ 5, TwinLine ≥ 0.125)");
        }

        // 4) Kasutaja lülitas ristkülikud välja: sama mis väljas
        var userOff = MixedParts().Select(p => { p.TwinLineSetting = false; return p; }).ToArray();
        var offByUser = await Nest(userOff, new[] { (1000.0, 600.0, "1000x600") }, onRules);
        Check(Closest(offByUser.Sheets, 9) >= 5 - 1e-6 && offByUser.Sheets.Sum(s => s.ProducedPartCount) == totals, "the user switched every part off: all pairs at 5 mm or more (as with the switch off)");

        // 5) Nurgad 45° ja plokid
        var rotRules = new NestRules(5, 10, TwinLine: true);
        var rotated = await Nest(MixedParts(), new[] { (1000.0, 600.0, "1000x600") }, rotRules, step: 45, seconds: 8);
        Check(rotated.Sheets.Sum(s => s.ProducedPartCount) == totals && rotated.Removed.Count == 0 && NestValidator.Validate(rotated.Sheets, rotRules).Count == 0
              && ClosestWhere(rotated.Sheets, Mixed, 6) >= 5 - 1e-6 && ClosestWhere(rotated.Sheets, NeitherTwin, 6) >= 5 - 1e-6 && ClosestWhere(rotated.Sheets, BothTwin, 6) >= 0.125 - 1e-6,
            "45° rotation step with blocks: all placed, pair rule holds (independently measured)");

        // 6) Mitu lehesuurust
        var several = await ps.NestAsync(new NestRequest(MixedParts(), new[] { (1000.0, 600.0, "1000x600"), (600.0, 400.0, "600x400") }, onRules, 90, 8, UseFullTime: true), null, CancellationToken.None, CancellationToken.None);
        Check(several.Sheets.Sum(s => s.ProducedPartCount) == totals && several.Removed.Count == 0 && NestValidator.Validate(several.Sheets, onRules).Count == 0
              && ClosestWhere(several.Sheets, Mixed, 6) >= 5 - 1e-6 && ClosestWhere(several.Sheets, BothTwin, 6) >= 0.125 - 1e-6,
            "several sheet sizes with blocks: all placed, pair rule holds");

        // 7) Detail teise detaili augus (TwinLine-raam, kettaga augus): vahe ≥ 5, sest ketas ei ole TwinLine
        var frame = Make("Raam", 6, 3, Box(0, 0, 120, 120), Box(20, 20, 80, 80));
        var disc = Make("Ketas", 6, 3, Ellipse(30, 30, 30, 30));
        var holeRules = new NestRules(5, 0, true, true, TwinLine: true);
        var hole = await Nest(new[] { frame, disc }, new[] { (600.0, 400.0, "600x400") }, holeRules);
        Check(hole.Sheets.Sum(s => s.ProducedPartCount) == 12 && hole.Removed.Count == 0 && NestValidator.Validate(hole.Sheets, holeRules).Count == 0
              && ClosestWhere(hole.Sheets, Mixed, 6) >= 5 - 1e-6,
            "TwinLine frames with discs (some may sit in the holes): all placed; a disc is never closer than 5 mm to a frame");

        // 8) Ei kaota detaile: väga väike töö ja üks TwinLine-detail
        var tiny = await Nest(new[] { Rect("A", 100, 50, 1), Make("Ketas", 1, 3, Ellipse(25, 25, 25, 25)) }, new[] { (300.0, 100.0, "väike") }, onRules);
        Check(tiny.Sheets.Sum(s => s.ProducedPartCount) == 2 && tiny.Removed.Count == 0, "one TwinLine part and one disc: no block is possible, both placed with the ordinary spacing");
        var tinyMin = Closest(tiny.Sheets, 9);
        Check(tinyMin >= 5 - 1e-6, $"…{tinyMin:0.####} mm apart (at least 5)");

    }
}
