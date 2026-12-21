// Jüri 10.11 (jäägiladu): lehe jäägi ristkülikud lattu (iga jäägi äralõikega, miinimum laius), paigutuse sõrmejälg korduva salvestuse vastu,
// numbrid, kaal, valik nestingusse ja jääkide-ees nesting (RemnantFirstNesting) võltsteenusega ning päris teenuse varumootoriga (ilma exe-ta).
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

namespace WorkspaceTests;

public static class JaagiladuTests
{
    private static Part Box(string id, double w, double h, int quantity = 1, double thickness = 5, string material = "S355-5") => new()
    {
        Id = id, Name = id, WidthMm = w, HeightMm = h, ThicknessMm = thickness, Quantity = quantity, MaterialKey = material,
        Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } },
    };

    private static NestSheet Sheet(double w, double h, bool? alongX, params (double X, double Y, double W, double H)[] boxes) => new()
    {
        Width = w, Height = h, RemnantAlongX = alongX,
        PlacedParts = boxes.Select((b, i) => new PlacedPart { Part = Box("p" + i, b.W, b.H), X = b.X, Y = b.Y, Width = b.W, Height = b.H }).ToList(),
    };

    private static bool Near(double a, double b, double tol = 1e-6) => Math.Abs(a - b) <= tol;

    public static async Task RunAsync(Action<bool, string> check)
    {
        Rects(check);
        Records(check);
        await RemnantFirstAsync(check);
        await RealFallbackAsync(check);
    }

    private static void Rects(Action<bool, string> check)
    {
        const double g = 10;
        // Omaniku näide: 6000 × 1500, detailid vasakul 2600 mm ulatuses → üks lõige: parem riba 6000 − 2610 = 3390 × 1500.
        var one = Sheet(6000, 1500, null, (10, 10, 2600, 1480));
        var r1 = StockRemnants.ReusableRects(one, g, TrimMode.OneCommonCut, 300);
        check(r1.Count == 1 && Near(r1[0].X, 2620) && Near(r1[0].Width, 3380) && Near(r1[0].Height, 1500),
            $"jääk lattu, üks lõige: üks riba 3380 × 1500 (sai {string.Join("; ", r1.Select(r => $"{r.Width:0}×{r.Height:0}"))})");
        check(Near(r1.Sum(r => r.Width * r.Height), SheetConsumption.Of(one, g, TrimMode.OneCommonCut, 300).RemnantArea),
            "jääk lattu, üks lõige: pindala = Tulemuse „Jääk”");

        // Kaks lõiget: L-kujuline jääk → kaks eraldi laokirjet, suurim ees, kumbki ≥ miinimum mõlemal küljel.
        var l = Sheet(3000, 1500, null, (10, 10, 1000, 700));
        var r2 = StockRemnants.ReusableRects(l, g, TrimMode.TwoCommonCuts, 300);
        check(r2.Count == 2 && Near(r2[0].Width * r2[0].Height, 1980 * 1500) && Near(r2[1].Width, 1020) && Near(r2[1].Height, 780)
              && r2.All(r => r.Width >= 300 && r.Height >= 300),
            $"jääk lattu, kaks lõiget: suurim 1980 × 1500 ja ülejäänud 1020 × 780 (sai {string.Join("; ", r2.Select(r => $"{r.Width:0}×{r.Height:0}"))})");
        bool overlap = r2[0].X < r2[1].X + r2[1].Width && r2[1].X < r2[0].X + r2[0].Width && r2[0].Y < r2[1].Y + r2[1].Height && r2[1].Y < r2[0].Y + r2[0].Height;
        check(!overlap, "jääk lattu, kaks lõiget: tükid ei kattu");
        // Kitsas ülemine tükk (1500 − 1300 = 190 mm) ei ole laotükk: ainult parem riba.
        var narrowTop = Sheet(3000, 1500, null, (10, 10, 1000, 1280));
        var r3 = StockRemnants.ReusableRects(narrowTop, g, TrimMode.TwoCommonCuts, 300);
        check(r3.Count == 1 && Near(r3[0].Width, 1980) && Near(r3[0].Height, 1500), "jääk lattu, kaks lõiget: 210 mm tükk on praak (alla miinimumi), lattu ainult parem riba");
        check(StockRemnants.ReusableRects(narrowTop, g, TrimMode.TwoCommonCuts, 0).Count == 2
              && StockRemnants.ReusableRects(narrowTop, g, TrimMode.TwoCommonCuts, 0).All(r => Math.Min(r.Width, r.Height) >= StockRemnants.FloorMm),
            "jääk lattu, miinimum 0: ka 210 mm tükk, aga mitte kitsam kui 50 mm");

        // Astmeline: trepp → suurim ristkülik, siis järgmine suurim ülejäänust.
        var stair = Sheet(3000, 1500, false, (10, 10, 1800, 400), (10, 420, 600, 300));
        var graded = SheetConsumption.RemnantRects(stair, g, TrimMode.Graded, 300);
        var r4 = StockRemnants.ReusableRects(stair, g, TrimMode.Graded, 300);
        double covered = r4.Sum(r => r.Width * r.Height), all = graded.Sum(r => r.Width * r.Height);
        check(r4.Count >= 2 && r4.All(r => Math.Min(r.Width, r.Height) >= 300) && covered <= all + 1e-6 && r4[0].Width * r4[0].Height >= r4[1].Width * r4[1].Height
              && r4.All(r => graded.Any(gr => r.X >= gr.X - 1e-6 && r.Y >= gr.Y - 1e-6) ),
            $"jääk lattu, astmeline: {r4.Count} tükki, suurim ees, kõik ≥ 300 mm, kokku {covered / 1e6:0.###} / {all / 1e6:0.###} m²");
        check(StockRemnants.ReusableRects(stair, g, TrimMode.NoRemainder, 300).Count == 0 && StockRemnants.ReusableRects(new NestSheet { Width = 3000, Height = 1500 }, g, TrimMode.OneCommonCut, 300).Count == 0,
            "jääk lattu: „Ei eraldata” ja tühi leht → midagi");
        var full = Sheet(3000, 1500, null, (10, 10, 2900, 1480));
        check(!StockRemnants.HasReusable(full, g, TrimMode.OneCommonCut, 300), "jääk lattu: täis lehel (80 mm riba) pole kasutatavat jääki – nupp on keelatud");

        // Suur astmeline leht (150 erineva pikkusega detaili ridadena): trepi jagamine on kiire ka UI lõimel (nupu lubamine iga lehe valikul).
        var rows = Enumerable.Range(0, 150).Select(i => (X: 10.0, Y: 10 + i * 9.9, W: 200.0 + (i * 37) % 2500, H: 5.0)).ToArray();
        var big = Sheet(3000, 1500, false, rows);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var r5 = StockRemnants.ReusableRects(big, 2, TrimMode.Graded, 300);
        check(clock.Elapsed.TotalSeconds < 2 && r5.Count > 0 && r5.All(r => Math.Min(r.Width, r.Height) >= 300),
            $"jääk lattu, astmeline 150 riba: {r5.Count} tükki {clock.Elapsed.TotalMilliseconds:0} ms-ga");

        // Ristkülikute jagamine: ahne suurim, ühendi piires
        var pieces = StockRemnants.LargestRects(new[] { (0.0, 0.0, 1000.0, 500.0), (0.0, 500.0, 400.0, 500.0) }, 300, 4);
        check(pieces.Count == 2 && Near(pieces[0].Width * pieces[0].Height, 500000) && Near(pieces[1].Width * pieces[1].Height, 200000),
            "suurimad ristkülikud: 1000×500 + 400×500 (mitte 400×1000 + 600×500)");
    }

    private static void Records(Action<bool, string> check)
    {
        var sheet = Sheet(3000, 1500, null, (10, 10, 1000, 700), (1020, 10, 500, 500));
        string key = StockRemnants.SourceKey(sheet);
        var reordered = new NestSheet { Width = 3000, Height = 1500, PlacedParts = sheet.PlacedParts.AsEnumerable().Reverse().ToList() };
        var moved = Sheet(3000, 1500, null, (10, 10, 1000, 700), (1030, 10, 500, 500));
        check(key.Length == 16 && key == StockRemnants.SourceKey(reordered) && key != StockRemnants.SourceKey(moved),
            "sõrmejälg: sama paigutus (ka teises järjekorras) = sama, liigutatud detail = uus");
        var stock = new List<StockRemnant>
        {
            new() { Id = "a", Number = "J-0003", SourceKey = key, Status = StockRemnantStatus.InStock },
            new() { Id = "b", Number = "J-0004", SourceKey = key, Status = StockRemnantStatus.WrittenOff },
            new() { Id = "c", Number = "J-0011", SourceKey = "other", Status = StockRemnantStatus.Used },
        };
        check(StockRemnants.Duplicates(stock, key).Select(r => r.Number).SequenceEqual(new[] { "J-0003" }) && StockRemnants.Duplicates(stock, "").Count == 0,
            "korduv salvestus: sama paigutuse jääk laos (maha kantud ei loe)");
        check(StockRemnants.NextNumber(stock) == "J-0012" && StockRemnants.NextNumber(stock, 20) == "J-0021" && StockRemnants.NextNumber(Array.Empty<StockRemnant>()) == "J-0001"
              && StockRemnants.ParseNumber("j-0042") == 42 && StockRemnants.ParseNumber("X-1") == 0 && StockRemnants.FormatNumber(12345) == "J-12345",
            "jäägi number: J-0001…, suurim + 1, loendur, parsimine");
        check(Near(StockRemnants.WeightKg(3390, 1500, 5, 7.85), 3.39 * 1.5 * 0.005 * 7850), "jäägi kaal: mõõdud × paksus × tihedus");
        check(StockRemnants.SheetLabel("J-0012") == "Jääk J-0012" && StockRemnants.SheetLabel("J-0012", true) == "Remnant J-0012", "lehe nimi „Jääk J-0012”");

        var pick = new List<StockRemnant>
        {
            new() { Id = "1", Number = "J-0001", MaterialKey = "S355-5", ThicknessMm = 5, WidthMm = 1000, HeightMm = 500, Status = StockRemnantStatus.InStock },
            new() { Id = "2", Number = "J-0002", MaterialKey = "s355-5 ", ThicknessMm = 5, WidthMm = 3000, HeightMm = 1500, Status = StockRemnantStatus.InStock },
            new() { Id = "3", Number = "J-0003", MaterialKey = "S355-5", ThicknessMm = 5, WidthMm = 2000, HeightMm = 1500, Status = StockRemnantStatus.Used },
            new() { Id = "4", Number = "J-0004", MaterialKey = "S355-8", ThicknessMm = 8, WidthMm = 2000, HeightMm = 1500, Status = StockRemnantStatus.InStock },
            new() { Id = "5", Number = "", MaterialKey = "S355-5", ThicknessMm = 5, WidthMm = 2500, HeightMm = 1500, Status = StockRemnantStatus.InStock, Pending = true },
            new() { Id = "6", Number = "J-0006", MaterialKey = "S355-5", ThicknessMm = 5, WidthMm = 900, HeightMm = 900, Status = StockRemnantStatus.Reserved },
        };
        check(StockRemnants.Pickable(pick, "S355-5", 5).Select(r => r.Number).SequenceEqual(new[] { "J-0002", "J-0001" }),
            "„+ Jääk laost…”: laos, sama materjal (tõstutundetu) ja paksus, saatmata välja, suurim ees");
        check(StockRemnants.Pickable(pick, "S355-5", 5, new[] { "2" }).Select(r => r.Number).SequenceEqual(new[] { "J-0001" }),
            "„+ Jääk laost…”: juba lisatud välja, reserveeritud (teise töö) jääki ei pakuta");
        var keyless = new StockRemnant { Number = "J-0009", MaterialKey = "", ThicknessMm = 5 };
        check(!StockRemnants.Matches(keyless, "S355-5", 5) && StockRemnants.Matches(keyless, "", 5) && !StockRemnants.Matches(pick[0], "", 5) && !StockRemnants.Matches(pick[0], "S355-5", 8),
            "materjal: võtmeta jääk ainult võtmeta partiile, võtmega jääk ainult sama võtmega (ja paksusega)");
        check(!RemnantFirstNesting.Suits(Box("x", 10, 10, material: ""), new StockRemnantSheet("i", "J-1", 1000, 500, "S355-5", 5))
              && !RemnantFirstNesting.Suits(Box("x", 10, 10), new StockRemnantSheet("i", "J-1", 1000, 500, "", 5))
              && RemnantFirstNesting.Suits(Box("x", 10, 10, material: ""), new StockRemnantSheet("i", "J-1", 1000, 500, "", 5))
              && RemnantFirstNesting.Suits(Box("x", 10, 10, material: "s355-5"), new StockRemnantSheet("i", "J-1", 1000, 500, "S355-5", 5)),
            "jäägile ainult sama materjali võtmega detailid (tühi ainult tühjaga)");

        // Ülevaatus 10.11: üleminekud (server, kohalik ladu, võrguta järjekord kasutavad sama reeglit)
        var mine = new StockRemnant { Number = "J-0020", Status = StockRemnantStatus.Reserved, ReservedFor = "A #aaaaaa", Revision = 4 };
        check(StockRemnants.TransitionError(mine, new(StockRemnantStatus.Used, null, "A", Job: "A #aaaaaa")) == null
              && StockRemnants.TransitionError(mine, new(StockRemnantStatus.Used, null, "B", Job: "B #bbbbbb")) != null
              && StockRemnants.TransitionError(mine, new(StockRemnantStatus.Used, null, "B", Job: "")) != null
              && StockRemnants.TransitionError(mine, new(StockRemnantStatus.Reserved, Job: "B #bbbbbb")) != null
              && StockRemnants.TransitionError(mine, new(StockRemnantStatus.InStock, Job: "B #bbbbbb")) != null
              && StockRemnants.TransitionError(mine, new(StockRemnantStatus.InStock, Job: "A #aaaaaa")) == null
              && StockRemnants.TransitionError(mine, new(StockRemnantStatus.InStock)) == null,
            "üleminekud: oma reserveeringut saab kasutada ja vabastada, teise oma mitte; käsitsi (töö tunnuseta) võib");
        var used = new StockRemnant { Number = "J-0021", Status = StockRemnantStatus.Used, UsedProject = "A", Revision = 2 };
        check(StockRemnants.TransitionError(used, new(StockRemnantStatus.Used, Job: "C #c")) != null && StockRemnants.TransitionError(used, new(StockRemnantStatus.Reserved, Job: "C #c")) != null
              && StockRemnants.TransitionError(used, new(StockRemnantStatus.InStock, Job: "A #a")) != null && StockRemnants.TransitionError(used, new(StockRemnantStatus.InStock)) == null
              && StockRemnants.TransitionError(used, new(Location: "x", ExpectedRevision: 1)) != null && StockRemnants.TransitionError(used, new(Location: "x", ExpectedRevision: 2)) == null,
            "üleminekud: kasutatud jääki ei saa uuesti kasutada ega reserveerida; vana versioon = konflikt");
        check(StockRemnants.StillOurs(new StockRemnant { Status = StockRemnantStatus.InStock }, mine) && StockRemnants.StillOurs(mine.Clone(), mine)
              && !StockRemnants.StillOurs(new StockRemnant { Status = StockRemnantStatus.Reserved, ReservedFor = "B #b" }, mine)
              && !StockRemnants.StillOurs(used, mine), "töö võib jääki edasi kasutada: laos või oma reserveeringus");
        string token = StockRemnants.ReservationFor("Kärcher kiik");
        check(token.StartsWith("Kärcher kiik #") && token.Length == "Kärcher kiik #".Length + 6 && token != StockRemnants.ReservationFor("Kärcher kiik")
              && StockRemnants.ReservationFor("").StartsWith("töö #"), "reserveeringu tunnus: töö nimi + juhuslik osa");
        check(StockRemnants.ValidateSize(3000, 1400, 3000, 1500, 300) == null && StockRemnants.ValidateSize(3100, 1500, 3000, 1500, 300) != null
              && StockRemnants.ValidateSize(3000, 250, 3000, 1500, 300) != null && StockRemnants.ValidateSize(0, 100, 3000, 1500, 300) != null,
            "salvestusaken: mõõtu saab ainult vähendada, mõlemad küljed ≥ miinimum");
    }

    /// <summary>Võltsteenus: ühe lehemõõduga riiulipakkimine (read alt üles); SingleSheet = ainult üks leht (kui <see cref="HonourSingle"/>).</summary>
    private sealed class ShelfService : IAnytimeNestingService
    {
        public List<NestRequest> Requests { get; } = new();
        public bool HonourSingle { get; init; } = true;
        /// <summary>Jäägikäigu ajal (SingleSheet): nt kasutaja Stopp.</summary>
        public Action? DuringSingle { get; init; }
        /// <summary>Jäägikäigu lõpu põhjus (nt mälupiir).</summary>
        public NestEndReason SingleEndReason { get; init; }
        /// <summary>Jäägikäigu kestus (s) – päris mootor kulutab aega.</summary>
        public double SingleSeconds { get; init; }
        public Task<NestOutcome> NestAsync(NestRequest request, IProgress<NestProgress>? progress, CancellationToken stop, CancellationToken cancel)
        {
            Requests.Add(request);
            if (request.SingleSheet) DuringSingle?.Invoke();
            if (request.SingleSheet && SingleSeconds > 0) Thread.Sleep(TimeSpan.FromSeconds(SingleSeconds));
            var (w, h, name) = request.Sheets[0];
            double gap = request.Rules.Gap, margin = request.Rules.Margin;
            var sheets = new List<NestSheet>();
            NestSheet? current = null; double x = margin, y = margin, rowH = 0;
            var skipped = new List<NestSkippedPart>();
            foreach (var part in request.Parts)
                for (int n = 0; n < part.Quantity; n++)
                {
                    if (part.WidthMm > w - 2 * margin || part.HeightMm > h - 2 * margin) { skipped.Add(new(part, 1, NestSkipReason.NoFit, "ei mahu")); continue; }
                    if (current != null && x + part.WidthMm > w - margin) { x = margin; y += rowH + gap; rowH = 0; }
                    if (current == null || y + part.HeightMm > h - margin)
                    {
                        if (current != null && request.SingleSheet && HonourSingle) { skipped.Add(new(part, 1, NestSkipReason.NotPlaced, "leht täis")); continue; }
                        current = new NestSheet { Width = w, Height = h, SheetName = name, Index = sheets.Count }; sheets.Add(current); x = margin; y = margin; rowH = 0;
                    }
                    current.PlacedParts.Add(new PlacedPart { Part = part, X = x, Y = y, Width = part.WidthMm, Height = part.HeightMm });
                    x += part.WidthMm + gap; rowH = Math.Max(rowH, part.HeightMm);
                }
            progress?.Report(new NestProgress(sheets.ToList(), sheets.Sum(s => s.PlacedParts.Count), request.Parts.Sum(p => p.Quantity), TimeSpan.Zero, "võlts"));
            var reason = request.SingleSheet ? SingleEndReason : NestEndReason.None;
            return Task.FromResult(new NestOutcome(sheets, Array.Empty<NestViolation>(), false, TimeSpan.Zero, "võlts")
                { Skipped = skipped, Rules = request.Rules, Stage = name, EndReason = reason, EndReasonText = reason == NestEndReason.None ? "" : "Mootor kasutas mälupiiri ära." });
        }
    }

    private sealed class SyncProgress(List<NestProgress> seen) : IProgress<NestProgress> { public void Report(NestProgress value) => seen.Add(value); }

    private static async Task RemnantFirstAsync(Action<bool, string> check)
    {
        var rules = new NestRules(10, 10);
        var parts = new List<Part> { Box("a", 400, 300, 10), Box("b", 200, 200, 4), Box("kaheksa", 300, 300, 2, thickness: 8, material: "S355-8") };
        var request = new NestRequest(parts, new[] { (3000.0, 1500.0, "3000x1500") }, rules, 90, 60);
        var remnant = new StockRemnantSheet("11111111-2222-3333-4444-555555555555", "J-0012", 1000, 800, "S355-5", 5);
        var service = new ShelfService();
        var seen = new List<NestProgress>();
        var outcome = await RemnantFirstNesting.NestAsync(service, request, new[] { remnant }, new SyncProgress(seen), CancellationToken.None, CancellationToken.None);
        var first = outcome.Sheets[0];
        check(first.IsStockRemnant && first.StockRemnantId == remnant.Id && first.StockRemnantNumber == "J-0012" && first.SheetName == "Jääk J-0012"
              && first.RepeatCount == 1 && first.Width == 1000 && first.Height == 800 && first.PlacedParts.Count > 0,
            $"jääk enne täislehti: esimene leht on „Jääk J-0012” 1000 × 800, kordus 1 ({first.PlacedParts.Count} detaili)");
        check(outcome.Sheets.Count(s => s.IsStockRemnant) == 1 && outcome.Sheets.Skip(1).All(s => !s.IsStockRemnant && s.Width == 3000),
            "jääki kasutatakse täpselt üks kord, ülejäänu täislehtedel");
        int placed = outcome.Sheets.Sum(s => s.ProducedPartCount);
        check(placed == parts.Sum(p => p.Quantity) && outcome.Skipped.Count == 0
              && parts.All(p => outcome.Sheets.Sum(s => s.PlacedParts.Count(pp => pp.Part.Id == p.Id) * Math.Max(1, s.RepeatCount)) == p.Quantity),
            $"jääk + täislehed: kõik {placed} detaili täpselt üks kord");
        check(service.Requests.Count == 2 && service.Requests[0].SingleSheet && service.Requests[0].Sheets.Single() == (1000, 800, "Jääk J-0012")
              && service.Requests[0].KeepSheetOrder && service.Requests[0].Parts.All(p => p.ThicknessMm == 5) && !service.Requests[1].SingleSheet
              && service.Requests[1].Sheets.Single().Width == 3000 && service.Requests[1].Parts.Any(p => p.Id == "kaheksa"),
            "jäägi käik: üks leht (SingleSheet), ainult sama materjali ja paksusega detailid; täislehtede käik: algsed lehed, 8 mm detail seal");
        check(service.Requests[0].TimeLimitSeconds <= 0.4 * 60 + 1e-9 && service.Requests[0].TimeLimitSeconds <= RemnantFirstNesting.MaxPassSeconds
              && service.Requests[1].TimeLimitSeconds > 59 && service.Requests[1].TimeLimitSeconds <= 60,
            $"ajapiir: jäägikäik ≤ 40 % ja ≤ 20 s ({service.Requests[0].TimeLimitSeconds:0.#} s), täislehed ülejäänud aja ({service.Requests[1].TimeLimitSeconds:0.#} s), kokku ≤ 60 s");
        check(RemnantFirstNesting.PassSeconds(60, 0, 4) == 6 && RemnantFirstNesting.PassSeconds(60, 20, 2) == 2 && RemnantFirstNesting.PassSeconds(60, 23.5, 1) == 0
              && RemnantFirstNesting.PassSeconds(300, 0, 1) == RemnantFirstNesting.MaxPassSeconds && RemnantFirstNesting.TotalSeconds(request with { Quick = true }) == 10,
            "ajapiir: jäägikäigud jagavad 40 % kogu ajast (üle selle ei alustata), kiire nesting kokku 10 s");
        var quickSvc = new ShelfService { SingleSeconds = 0.5 };
        await RemnantFirstNesting.NestAsync(quickSvc, request with { Quick = true }, new[] { remnant }, null, CancellationToken.None, CancellationToken.None);
        check(quickSvc.Requests[0].TimeLimitSeconds <= 4 + 1e-6 && quickSvc.Requests[1].TimeLimitSeconds <= 10 - 0.5 + 1e-6,
            $"kiire nesting: jäägikäik ≤ 4 s, täislehed ainult ülejäänud aja – kokku ≤ 10 s ({string.Join(" + ", quickSvc.Requests.Select(r => r.TimeLimitSeconds.ToString("0.#")))} s)");
        check(outcome.Sheets.Select((s, i) => s.Index == i).All(x => x) && outcome.Stage.StartsWith("Jääk J-0012:", StringComparison.Ordinal),
            "lehtede järjekorranumbrid uuesti, staadium nimetab jäägi");
        check(seen.Count == 2 && seen[0].Sheets.Single().IsStockRemnant && seen[1].Sheets[0].IsStockRemnant && seen[1].Sheets.Count == outcome.Sheets.Count,
            "vaheseis: jäägi leht kohe näha, täislehtede ajal jäägi leht ees");

        // Teenus, mis SingleSheet-i ei toeta (varumootor): mitu jäägi mõõdus lehte → kõige täisam, ülejäänu täislehtedele.
        var ignorant = new ShelfService { HonourSingle = false };
        var many = await RemnantFirstNesting.NestAsync(ignorant, request, new[] { remnant }, null, CancellationToken.None, CancellationToken.None);
        check(many.Sheets.Count(s => s.IsStockRemnant) == 1 && many.Sheets.Count(s => s.Width == 1000) == 1
              && many.Sheets.Sum(s => s.ProducedPartCount) == parts.Sum(p => p.Quantity),
            "SingleSheet-ita teenus: jäägi mõõdus lehti võetakse üks (kõige täisam), kõik detailid paigutatud");

        // Kaks jääki: suurem enne; jääk, millele midagi ei mahu, jääb välja; teise materjali jääk ei saa detaile.
        var big = new StockRemnantSheet("22222222-2222-3333-4444-555555555555", "J-0020", 1400, 900, "S355-5", 5);
        var tiny = new StockRemnantSheet("33333333-2222-3333-4444-555555555555", "J-0021", 150, 150, "S355-5", 5);
        var other = new StockRemnantSheet("44444444-2222-3333-4444-555555555555", "J-0022", 2000, 1000, "AW-5", 5);
        var svc = new ShelfService();
        var two = await RemnantFirstNesting.NestAsync(svc, request, new[] { remnant, tiny, big, other }, null, CancellationToken.None, CancellationToken.None);
        check(two.Sheets.TakeWhile(s => s.IsStockRemnant).Select(s => s.StockRemnantNumber).SequenceEqual(new[] { "J-0020", "J-0012" })
              && !two.Sheets.Any(s => s.StockRemnantNumber is "J-0021" or "J-0022") && two.Sheets.Sum(s => s.ProducedPartCount) == parts.Sum(p => p.Quantity),
            "mitu jääki: suurim enne, liiga väike ja teise materjali jääk jäävad kasutamata, kõik detailid paigutatud");

        // Kõik mahub jäägile: täislehtede käiku pole.
        var small = new NestRequest(new List<Part> { Box("s", 100, 100, 3) }, request.Sheets, rules, 90, 60);
        var svc2 = new ShelfService();
        var onlyRemnant = await RemnantFirstNesting.NestAsync(svc2, small, new[] { remnant }, null, CancellationToken.None, CancellationToken.None);
        check(svc2.Requests.Count == 1 && onlyRemnant.Sheets.Count == 1 && onlyRemnant.Sheets[0].IsStockRemnant && onlyRemnant.Sheets[0].PlacedParts.Count == 3
              && onlyRemnant.EngineName == "võlts" && onlyRemnant.Rules == rules, "kõik mahub jäägile: üks leht, täislehti ei arvutata");
        var svc3 = new ShelfService();
        var none = await RemnantFirstNesting.NestAsync(svc3, request, Array.Empty<StockRemnantSheet>(), null, CancellationToken.None, CancellationToken.None);
        check(svc3.Requests.Count == 1 && !svc3.Requests[0].SingleSheet && none.Sheets.All(s => !s.IsStockRemnant), "jääkideta: tavaline nesting (üks käik)");

        // Stopp jäägikäigu ajal: täislehti ei arvutata, ülejäänud detailid „peatatud” (mitte ajalimiit), jäägileht jääb.
        using (var stopNow = new CancellationTokenSource())
        {
            var stopping = new ShelfService { DuringSingle = () => stopNow.Cancel() };
            var stopped = await RemnantFirstNesting.NestAsync(stopping, request, new[] { remnant }, null, stopNow.Token, CancellationToken.None);
            check(stopping.Requests.Count == 1 && stopped.Stopped && stopped.EndReason == NestEndReason.UserStop && stopped.EndReasonText.Contains("peatati")
                  && stopped.Sheets.Count == 1 && stopped.Sheets[0].IsStockRemnant
                  && stopped.Skipped.Sum(k => k.Quantity) == parts.Sum(p => p.Quantity) - stopped.Sheets[0].PlacedParts.Count && stopped.Skipped.All(k => k.Message.Contains("peatati")),
                $"Stopp jäägikäigu ajal: lõpp kohe, jäägileht jääb, {stopped.Skipped.Sum(k => k.Quantity)} detaili „peatatud”");
        }
        // Mälupiir jäägikäigus: märkus tulemusse (leht näitab hoiatust), paigutus muidu täielik.
        var memory = new ShelfService { SingleEndReason = NestEndReason.MemoryLimit };
        var withNotice = await RemnantFirstNesting.NestAsync(memory, request, new[] { remnant }, null, CancellationToken.None, CancellationToken.None);
        check(withNotice.EndReason == NestEndReason.None && withNotice.Notices.Count == 1 && withNotice.Notices[0].StartsWith("Jääk J-0012:") && withNotice.Notices[0].Contains("mälupiiri"),
            $"jäägikäigu mootoriviga: märkus tulemuse hoiatusse ({string.Join(" | ", withNotice.Notices)})");

        var copy = RemnantFirstNesting.WithQuantity(Box("x", 10, 20, 7), 3);
        check(copy.Quantity == 3 && copy.Id == "x" && copy.Outlines.Count == 1 && copy.MaterialKey == "S355-5", "detaili koopia teise kogusega");
    }

    /// <summary>Päris PackingSolverNestingService ilma mootori exe-ta (varumootor): jääk kasutatakse üks kord, paigutus kehtib.</summary>
    private static async Task RealFallbackAsync(Action<bool, string> check)
    {
        var service = new PackingSolverNestingService(new NestingService(), exePath: null);
        var rules = new NestRules(10, 10);
        var parts = new List<Part> { Box("r", 400, 400, 8) };
        var request = new NestRequest(parts, new[] { (3000.0, 1500.0, "3000x1500") }, rules, 90, 20);
        var remnant = new StockRemnantSheet("55555555-2222-3333-4444-555555555555", "J-0030", 1000, 900, "S355-5", 5);
        var outcome = await RemnantFirstNesting.NestAsync(service, request, new[] { remnant }, null, CancellationToken.None, CancellationToken.None);
        int onRemnant = outcome.Sheets.Where(s => s.IsStockRemnant).Sum(s => s.PlacedParts.Count);
        check(outcome.Sheets.Count(s => s.IsStockRemnant) == 1 && onRemnant >= 1 && outcome.Sheets.Sum(s => s.ProducedPartCount) == 8
              && NestValidator.Validate(outcome.Sheets, rules).Count == 0,
            $"päris teenus (varumootor): jääk üks kord ({onRemnant} detaili), kõik 8 paigutatud, paigutus kehtib");
    }
}
