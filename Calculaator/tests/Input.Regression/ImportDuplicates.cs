using FinestSteelCalculator.App.Wpf;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Models;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

// 2.7.17 (U3): DXF-impordi duplikaadiotsing ja ridade lisamine ei tohi kasutajaliidest külmutada.
// 2.7.16: CalcPage.FindDuplicate arvutas iga uue faili jaoks KÕIGI olemasolevate ridade kontuuride JSON-i ja SHA-256 uuesti
// (O(n²), 1175 failiga 255–423 s UI-lõimes). Siin: (A) tulemus on täpselt sama mis 2.7.16 algoritmil (allpool ReferenceKey),
// ka pärast rea muutmist (võtme vahemälu tühistub); (B) ajapiir. Ridade lisamise tsükkel ise (ajalõigud, UI-lõim vabaks) on
// komplektis Ui.Smoke (ImportLoopSmoke.cs) – see vajab töötavat dispetšerit, mida siin ei pumbata.
// Ainult sünteetilised detailid (kliendifaile ei kasutata).
static class ImportDuplicates
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    /// <summary>The 2.7.16 duplicate key, copied verbatim from CalcPage.DupKey @ 25a17a4: the oracle of this test.</summary>
    static string ReferenceKey(CalcRowItem r)
    {
        var geometry = System.Text.Json.JsonSerializer.Serialize(r.Outlines);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(geometry)));
        string material = r.SourceType == "BOX" && r.SourceMeta.TryGetValue("box_material", out var m)
            ? m.ToString() ?? "" : r.MaterialKey;
        return FormattableString.Invariant($"{r.Name.Trim().ToLowerInvariant()}|{r.Width:R}|{r.Height:R}|{r.Thickness:R}|{material}|{r.Perimeter:R}|{r.PierceCount}|{hash}");
    }

    /// <summary>Plate with corner notches and round holes (24-gons), about <paramref name="vertices"/> points – the size of a real flat pattern.</summary>
    static List<List<Point2D>> Rings(int seed, int vertices = 500)
    {
        var rnd = new Random(seed);
        double w = 150 + rnd.NextDouble() * 900, h = 100 + rnd.NextDouble() * 500, n = Math.Min(w, h) * 0.08;
        var outer = new List<Point2D> { new(n, 0), new(w - n, 0), new(w - n, n), new(w, n), new(w, h - n), new(w - n, h - n), new(w - n, h), new(n, h), new(n, h - n), new(0, h - n), new(0, n), new(n, n) };
        var rings = new List<List<Point2D>> { outer };
        int holes = Math.Max(0, (vertices - outer.Count) / 24);
        int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(holes * w / h))), rows = (int)Math.Ceiling((double)holes / cols);
        double dx = (w - 4 * n) / cols, dy = (h - 4 * n) / Math.Max(1, rows), r = Math.Max(1.5, Math.Min(dx, dy) * 0.3);
        for (int k = 0; k < holes; k++)
        {
            double cx = 2 * n + dx * (k % cols + 0.5), cy = 2 * n + dy * (k / cols + 0.5);
            var hole = new List<Point2D>();
            for (int s = 0; s < 24; s++) { double a = 2 * Math.PI * s / 24; hole.Add(new(cx + r * Math.Cos(a), cy + r * Math.Sin(a))); }
            rings.Add(hole);
        }
        return rings;
    }

    static List<List<Point2D>> Copy(List<List<Point2D>> rings) => rings.Select(r => r.Select(p => new Point2D(p.X, p.Y)).ToList()).ToList();

    static CalcRowItem Row(string name, List<List<Point2D>> rings, double thickness = 10, string material = "S355", int pierce = 0, double perimeter = 0)
    {
        double w = rings.Count == 0 ? 100 : rings[0].Max(p => p.X) - rings[0].Min(p => p.X), h = rings.Count == 0 ? 50 : rings[0].Max(p => p.Y) - rings[0].Min(p => p.Y);
        return new CalcRowItem { Name = name, Width = w, Height = h, Thickness = thickness, MaterialKey = material, Quantity = 1, Outlines = rings,
            Perimeter = perimeter > 0 ? perimeter : 2 * (w + h), PierceCount = pierce > 0 ? pierce : Math.Max(1, rings.Count), Area = w * h };
    }

    static CalcRowItem Twin(CalcRowItem r) => new()
    {
        Name = r.Name, Width = r.Width, Height = r.Height, Thickness = r.Thickness, MaterialKey = r.MaterialKey, Quantity = 1, SourceType = r.SourceType,
        SourceMeta = new(r.SourceMeta), Outlines = Copy(r.Outlines), Perimeter = r.Perimeter, PierceCount = r.PierceCount, Area = r.Area
    };

    public static void Run(Action<bool, string> suiteCheck, CalcPage calc)
    {
        var failures = new List<string>();
        void Check(bool ok, string name) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name); if (!ok) failures.Add(name); }

        var rows = (ObservableCollection<CalcRowItem>)typeof(CalcPage).GetField("_rows", Private)!.GetValue(calc)!;
        var saved = rows.ToList();
        rows.Clear();
        try
        {
            Equality(calc, rows, Check);
            Timing(calc, rows, Check);
        }
        finally
        {
            rows.Clear();
            foreach (var r in saved) rows.Add(r);
        }
        suiteCheck(failures.Count == 0, $"import duplicates (2.7.17 U3): {(failures.Count == 0 ? "all checks passed" : failures.Count + " failed – " + string.Join(" | ", failures))}");
    }

    static CalcRowItem? Find(CalcPage calc, CalcRowItem candidate)
        => (CalcRowItem?)typeof(CalcPage).GetMethod("FindDuplicate", Private)!.Invoke(calc, new object[] { candidate });

    // ── A: the same answer as the 2.7.16 algorithm, row by row, also after rows change ──────────────────────────────
    static void Equality(CalcPage calc, ObservableCollection<CalcRowItem> rows, Action<bool, string> check)
    {
        const int n = 80;
        for (int i = 0; i < n; i++) rows.Add(Row($"P-{i:000}", Rings(i)));
        rows.Add(Twin(rows[10]));                                     // two rows with one key: the first one in list order is the duplicate
        rows.Add(Row("Blokeeritud", new List<List<Point2D>>()));       // a blocked import has no trusted contours
        var box = Row("Karp", Rings(900), material: "BOX:1.4301");
        box.SourceType = "BOX"; box.SourceMeta["box_material"] = "1.4301";
        rows.Add(box);

        // Oracle keys are computed once per row state (the oracle is the slow algorithm) and refreshed for a row the test changes.
        var oracle = rows.ToDictionary(r => r, ReferenceKey);
        CalcRowItem? Expected(CalcRowItem candidate) { string key = ReferenceKey(candidate); return rows.FirstOrDefault(r => oracle[r] == key); }
        int compared = 0, different = 0;
        string firstDifference = "";
        void Same(CalcRowItem candidate, string what)
        {
            var expected = Expected(candidate);
            var actual = Find(calc, candidate);
            compared++;
            if (!ReferenceEquals(expected, actual)) { different++; if (firstDifference.Length == 0) firstDifference = $"{what}: expected {(expected == null ? "none" : expected.Name)}, got {(actual == null ? "none" : actual.Name)}"; }
        }
        CalcRowItem With(CalcRowItem source, Action<CalcRowItem> change) { var t = Twin(source); change(t); return t; }

        foreach (var r in rows.ToList()) Same(Twin(r), "identical copy of every row");
        var p3 = rows[3];
        Same(With(p3, t => t.Name = "  p-003 "), "name differs in case and outer spaces only");
        Same(With(p3, t => t.Name = "P-003b"), "other name");
        Same(With(p3, t => t.Width += 0.001), "other width");
        Same(With(p3, t => t.Height += 0.001), "other height");
        Same(With(p3, t => t.Thickness = 8), "other thickness");
        Same(With(p3, t => t.MaterialKey = "S235"), "other material");
        Same(With(p3, t => t.Perimeter += 0.5), "other cut length");
        Same(With(p3, t => t.PierceCount += 1), "other pierce count");
        Same(With(p3, t => t.Outlines[2][5] = new Point2D(t.Outlines[2][5].X + 1e-9, t.Outlines[2][5].Y)), "one vertex moved by 1e-9");
        Same(With(p3, t => t.Outlines.Reverse()), "ring order reversed");
        Same(With(p3, t => t.Outlines[0].Reverse()), "outer ring direction reversed");
        Same(With(p3, t => t.Outlines.RemoveAt(t.Outlines.Count - 1)), "one hole fewer");
        Same(With(p3, t => t.Outlines = new()), "no contours");
        Same(With(box, t => t.MaterialKey = "BOX:muu"), "BOX row: box_material decides, not the material key");
        Same(With(box, t => t.SourceMeta["box_material"] = "1.4404"), "BOX row: other box_material");
        Same(With(box, t => t.SourceType = "DXF"), "same geometry as the BOX row, but a DXF row");
        check(different == 0 && compared == n + 3 + 16, $"duplicate search: {compared} candidates give the same row as the 2.7.16 algorithm" + (different == 0 ? "" : $" – {different} differ, first: {firstDifference}"));

        // The cached key of a row must follow the row: geometry replaced, geometry extended in place, every key field edited.
        compared = different = 0; firstDifference = "";
        var before = new Dictionary<string, CalcRowItem> { ["geometry"] = Twin(rows[5]), ["ring added"] = Twin(rows[6]), ["name"] = Twin(rows[7]),
            ["thickness"] = Twin(rows[8]), ["material"] = Twin(rows[9]), ["perimeter"] = Twin(rows[11]), ["pierce"] = Twin(rows[12]), ["width"] = Twin(rows[13]), ["height"] = Twin(rows[14]) };
        rows[5].Outlines = Rings(5005);
        rows[6].Outlines.Add(new List<Point2D> { new(1, 1), new(2, 1), new(2, 2) });
        rows[7].Name = "Ümber nimetatud";
        rows[8].Thickness = 12;
        rows[9].MaterialKey = "S700";
        rows[11].Perimeter += 10;
        rows[12].PierceCount += 3;
        rows[13].Width += 2;
        rows[14].Height += 2;
        foreach (int i in new[] { 5, 6, 7, 8, 9, 11, 12, 13, 14 }) oracle[rows[i]] = ReferenceKey(rows[i]);
        foreach (var (what, old) in before) Same(old, $"row as it was before its {what} changed");
        foreach (int i in new[] { 5, 6, 7, 8, 9, 11, 12, 13, 14 }) Same(Twin(rows[i]), "changed row as it is now");
        var removed = rows[20];
        rows.Remove(removed);
        Same(Twin(removed), "row removed from the table");
        var renamedTwin = rows[^3];                                   // the second row of the pair (same key as rows[10])
        rows[10].Name = "P-010 uus"; oracle[rows[10]] = ReferenceKey(rows[10]);
        Same(Twin(renamedTwin), "pair: the first row was renamed, the second is now the duplicate");
        check(different == 0 && compared == 20, $"duplicate search after edits: {compared} candidates give the same row as the 2.7.16 algorithm (key cache follows the row)"
            + (different == 0 ? "" : $" – {different} differ, first: {firstDifference}"));
        rows.Clear();
    }

    // ── B: timing guard – the search of an import of 300 parts (≈ 500 points each) ───────────────────────────────────
    static void Timing(CalcPage calc, ObservableCollection<CalcRowItem> rows, Action<bool, string> check)
    {
        const int n = 300;
        var incoming = Enumerable.Range(0, n).Select(i => Row($"T-{i:000}", Rings(2000 + i))).ToList();
        var search = new Stopwatch();
        int found = 0;
        foreach (var row in incoming)
        {
            search.Start();
            var existing = Find(calc, row);
            search.Stop();
            if (existing != null) found++; else rows.Add(row);
            if (search.Elapsed.TotalSeconds > 20) break;              // the verdict is clear long before
        }
        // 2.7.16: n²/2 × (JSON + SHA-256 of ≈ 500 points) = 11,6 s for 300 parts on an idle PC (measured), more than 20 s on a
        // loaded one; with a key per row (one hash per part) 0,2–0,9 s, 1,5 s on a heavily loaded PC.
        check(found == 0 && rows.Count == n && search.Elapsed.TotalSeconds < 5,
            $"duplicate search for an import of {n} parts takes {search.Elapsed.TotalSeconds:0.00} s (limit 5 s; rows added {rows.Count})");
        rows.Clear();
    }
}
