using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Printable A4 landscape nesting report. Each page is rendered losslessly by WPF
/// (including Unicode customer/part names), then written as an RGB image into a PDF.
/// No installed printer, external executable or PDF package is required.
/// </summary>
public static class NestingPdfExportService
{
    private const int PageW = 1123, PageH = 794, PixelScale = 2;
    private static readonly Brush Navy = Brush("#142239");
    private static readonly Brush Muted = Brush("#52657d");
    private static readonly Brush Blue = Brush("#1762aa");
    private static readonly Brush Danger = Brush("#bd1820");
    private static readonly Brush Pale = Brush("#f1f6fc");
    private static readonly Brush Border = Brush("#d5e0ed");
    private static readonly Brush White = Brushes.White;
    private static readonly Brush[] Colors =
    {
        Brush("#cee5ff"), Brush("#d3f2e5"), Brush("#ffe5ba"), Brush("#e8d9fa"),
        Brush("#caeef4"), Brush("#f9d9d9"), Brush("#e5efc8"), Brush("#f6e4d0")
    };

    /// <param name="machineConfig">Valitud masin inimfaktori (käsitsemisajad, Core.Services.HumanFactor) reaks kokkuvõttes: rida
    /// „Inimfaktor (käsitsemine): N min” ja „Lõikeaeg + inimfaktor: M min”, kui seadetes on human_factor_in_pdf (vaikimisi) ja masinal
    /// on ajad seatud; null või lõikeaja peitmine (kliendi-PDF) jätab need välja.</param>
    /// <param name="jobTime">2.7.16 (w2-total-ui, ptk 3): töö koguaeg. null → arvutatakse <see cref="JobTimeService.For"/>-iga
    /// (<c>SharedState.HumanFactor</c>, Kalkulatsiooni read), kui seadistus on laetud ja masin kaalupõhine. Kaalupõhise töö korral on
    /// kokkuvõttes read „Masinaaeg”, „Inimfaktor”, „Koguaeg” ja eraldi leht „TÖÖ KOGUAEG” tegevuste tabeliga (Jüri järjekord);
    /// kinnitamata ajad märkega „hinnang, kinnitamata”. <c>HumanFactorConfig == null</c>, legacy-masin või legacy/fassaadi
    /// režiimis töö → täpselt 2.7.15 read. Kliendi-PDF (lõikeaeg peidetud) peidab kõik ajaread.</param>
    public static void Export(string path, IReadOnlyList<NestSheet> sheets, string? client, string? machine,
        double gapMm, double marginMm, bool hideCutTime, AppSettings? companySettings = null,
        NestingPdfExportOptions? privacy = null, MachineConfig? machineConfig = null, JobTimeBreakdown? jobTime = null,
        bool twinLine = false, double? twinLineBeamMm = null, IEnumerable<Part>? currentParts = null)
        => WritePdf(path, RenderPages(sheets, client, machine, gapMm, marginMm, hideCutTime, companySettings, privacy, machineConfig, jobTime,
            twinLine, twinLineBeamMm, currentParts, batch: null));

    /// <summary>Kiri p 1.1: ühe partii andmed mitme partii PDF-i jaoks. <paramref name="Title"/> = päise eesliide (nt „PARTII 2”);
    /// <paramref name="JobTime"/> = selle partii töö koguaeg (aktiivse partii ridadest seda ei arvutata).</summary>
    public sealed record Batch(string Title, IReadOnlyList<NestSheet> Sheets, string? Machine, MachineConfig? MachineConfig,
        double GapMm, double MarginMm, bool TwinLine, double? TwinLineBeamMm, IEnumerable<Part>? CurrentParts, JobTimeBreakdown? JobTime);

    /// <summary>Kiri p 1.1: mitme partiiga töö üheks PDF-iks – iga partii oma kokkuvõtte (masin, materjal, paksus), koguaja ja lehtede
    /// lehekülgedega järjest, päises partii nimi; lehekülgede numeratsioon üle kogu dokumendi.</summary>
    public static void ExportBatches(string path, IReadOnlyList<Batch> batches, string? client, bool hideCutTime,
        AppSettings? companySettings = null, NestingPdfExportOptions? privacy = null)
    {
        if (batches.Count == 0) throw new InvalidDataException("Nestingu lehed puuduvad.");
        bool hide = hideCutTime || privacy?.HideCutTime == true;
        var counts = batches.Select(b => PageCount(b.Sheets,
            TotalTimeFor(b.Sheets, hide, companySettings, b.MachineConfig, b.JobTime, stateFallback: false) != null)).ToList();
        int total = counts.Sum(), offset = 0;
        var pages = new List<byte[]>();
        for (int i = 0; i < batches.Count; i++)
        {
            var b = batches[i];
            pages.AddRange(RenderPages(b.Sheets, client, b.Machine, b.GapMm, b.MarginMm, hideCutTime, companySettings, privacy, b.MachineConfig,
                b.JobTime, b.TwinLine, b.TwinLineBeamMm, b.CurrentParts, new BatchPages(b.Title, offset, total)));
            offset += counts[i];
        }
        WritePdf(path, pages);
    }

    /// <summary>Partii lehekülgede asukoht dokumendis: päise eesliide, eelnevate lehekülgede arv ja dokumendi lehekülgi kokku.</summary>
    private sealed record BatchPages(string Title, int PageOffset, int DocumentPages);

    private static List<byte[]> RenderPages(IReadOnlyList<NestSheet> sheets, string? client, string? machine,
        double gapMm, double marginMm, bool hideCutTime, AppSettings? companySettings,
        NestingPdfExportOptions? privacy, MachineConfig? machineConfig, JobTimeBreakdown? jobTime,
        bool twinLine, double? twinLineBeamMm, IEnumerable<Part>? currentParts, BatchPages? batch)
    {
        bool en = companySettings?.Language == "en";
        privacy ??= new NestingPdfExportOptions(HideCutTime: hideCutTime);
        hideCutTime |= privacy.HideCutTime;
        if (sheets.Count == 0) throw new InvalidDataException("Nestingu lehed puuduvad.");
        if (sheets.All(s => s.PlacedParts.Count == 0)) throw new InvalidDataException("Paigutustes ei ole detaile.");
        if (sheets.SelectMany(s => s.PlacedParts).Any(p => p.Part.IsEstimateOnly))
            throw new InvalidDataException("Hinnanguline PDF-i mõõdumudel ei ole tootmispaigutus ega kliendile kinnitatud lõikearuanne. Asenda see tegeliku kontuuriga.");
        foreach (var sheet in sheets)
        {
            if (!double.IsFinite(sheet.Width) || !double.IsFinite(sheet.Height) || sheet.Width <= 0 || sheet.Height <= 0)
                throw new InvalidDataException("Lehe mõõdud ei sobi PDF aruandesse.");
        }
        if (!double.IsFinite(gapMm) || !double.IsFinite(marginMm))
            throw new InvalidDataException("Detailide vahe või ääre mõõt on vigane.");

        // Like Monitor XLSX, use current calculation times after settings change without changing placement geometry.
        if (currentParts != null)
        {
            var current = currentParts.GroupBy(p => p.Id, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var placed in sheets.SelectMany(s => s.PlacedParts))
                if (current.TryGetValue(placed.Part.Id, out var part))
                {
                    placed.Part.CutTimeMin = part.CutTimeMin;
                    placed.Part.CutTimeStatus = part.CutTimeStatus;
                    placed.Part.WeightKg = part.WeightKg;
                }
        }

        var pages = new List<byte[]>();
        // 2.7.16: kaalupõhine töö koguaeg (JobTime) – ainult inimfaktori lülitiga, lõikeaeg nähtaval, seadistus laetud ja masin
        // kaalupõhine; muidu (null, legacy, fassaad) jäävad 2.7.15 read.
        var jobTotal = TotalTimeFor(sheets, hideCutTime, companySettings, machineConfig, jobTime, stateFallback: batch == null);
        int summaryPages = SummaryPageCount(sheets.Count);
        int pageCount = batch?.DocumentPages ?? PageCount(sheets, jobTotal != null);
        int pageOffset = batch?.PageOffset ?? 0;
        string Title(string title) => batch == null ? title : batch.Title + " · " + title;   // kiri p 1.1: partii päises
        var logo = LoadCompanyLogo(companySettings);
        string customer = string.IsNullOrWhiteSpace(client) ? E(en, "Määramata", "Not specified") : client.Trim();
        string machineName = string.IsNullOrWhiteSpace(machine) ? E(en, "Määramata", "Not specified") : machine.Trim();
        int producedSheets = sheets.Sum(s => Math.Max(1, s.RepeatCount));
        int producedParts = sheets.Sum(s => s.ProducedPartCount);
        double used = sheets.Sum(s => s.ProducedArea) / 1e6;
        double area = sheets.Sum(s => s.Width * s.Height * Math.Max(1, s.RepeatCount)) / 1e6;
        double? totalTime = SumCutMinutes(sheets.SelectMany(s => s.PlacedParts.Select(p => (p.Part, Math.Max(1, s.RepeatCount)))));
        // Inimfaktor: masina käsitsemisajad × füüsilised lehed + detailid; eraldi rida ja töö koguaeg, peidetud koos lõikeajaga.
        // 2.7.16: kaalupõhise töö korral asendavad neid read Masinaaeg / Inimfaktor / Koguaeg (totalTime).
        bool showHumanFactor = jobTotal == null && !hideCutTime && (companySettings?.HumanFactorInPdf ?? true) && HumanFactor.IsConfigured(machineConfig);
        double humanFactorMin = showHumanFactor ? HumanFactor.JobMinutes(machineConfig, sheets) : 0.0;
        string materialSummary = string.Join(", ", sheets.SelectMany(s => s.PlacedParts)
            .Select(p => MaterialName(p.Part.MaterialKey, en)).Distinct(StringComparer.OrdinalIgnoreCase));
        if (materialSummary.Length == 0) materialSummary = E(en, "Määramata", "Not specified");
        string thicknessSummary = string.Join(", ", sheets.SelectMany(s => s.PlacedParts)
            .Select(p => Mm(p.Part.ThicknessMm) + " mm").Distinct());
        string sheetSizes = string.Join("  /  ", sheets.GroupBy(s => (s.Width, s.Height))
            .Select(g => $"{Mm(g.Key.Width)} × {Mm(g.Key.Height)} mm — {g.Sum(s => Math.Max(1, s.RepeatCount))} "
                + E(en, "lehte", "sheets")));
        // Kasulik jääk on kõige vähem kasutatud lehel (sama reegel kui Nestingu lehel: SheetRemnant.TailIndex), mitte viimasel.
        // 2.7.29: gapMm is the ordinary spacing; with TwinLine (common cut) on, two TwinLine parts are at the beam width instead and the spacing text says so.
        string spacingText = twinLine
            ? Mm(gapMm) + " mm; TwinLine " + Beam(PartSpacingPolicy.NormalizeBeamMm(twinLineBeamMm ?? PartSpacingPolicy.DefaultTwinLineBeamMm)) + " mm"
            : Mm(gapMm) + " mm";
        int tail = SheetRemnant.TailIndex(sheets, gapMm);
        SheetRemnant? tailRemnant = tail >= 0 ? SheetRemnant.Of(sheets[tail], gapMm) : null;
        // Peidetud vahega (kliendi-PDF) ei trükita vahe väärtust kuskil; 0 mm risk jääb alati punaselt (Jüri reegel), aga ilma väärtuseta.
        string zeroGapHiddenRisk = E(en, "Paigutus on tehtud ilma detailide vaheta operaatori kinnitusel (risk).",
            "The layout was made without part spacing on the operator's confirmation (risk).");

        for (int chunk = 0; chunk < summaryPages; chunk++)
        {
            int page = pageOffset + chunk + 1;
            pages.Add(Render(dc =>
            {
                Background(dc);
                Header(dc, Title(E(en, "NESTINGU KOKKUVÕTE", "NESTING SUMMARY")), page, pageCount, companySettings, logo, en);
                Text(dc, E(en, "Klient", "Customer"), 45, 112, 12, Muted);
                Text(dc, customer, 45, 135, 19, Navy, true, 485);
                if (!privacy.HideMachine)
                {
                    Text(dc, E(en, "Masin", "Machine"), 585, 112, 12, Muted);
                    Text(dc, machineName, 585, 135, 16, Navy, true, 480);
                }
                Text(dc, E(en, "Materjal", "Material"), 45, 173, 12, Muted);
                Text(dc, materialSummary, 45, 193, 15, Navy, true, 520);
                Text(dc, E(en, "Paksus", "Thickness"), 585, 173, 12, Muted);
                Text(dc, thicknessSummary, 585, 193, 15, Navy, true, 490);
                Text(dc, E(en, "Lehemõõdud ja kogused", "Sheet sizes and quantities"), 45, 215, 12, Muted);
                Text(dc, sheetSizes, 45, 233, 12, Navy, false, 875);
                Text(dc, E(en, "Koostatud ", "Created ") + DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture),
                    910, 234, 10, Muted, false, 170);
                if (gapMm == 0)
                    Text(dc, privacy.HidePartSpacing ? zeroGapHiddenRisk
                        : E(en, "OHTLIK DETAILIDE VAHE: 0 mm. Kasutaja kinnitas joonestuse kontrolli ja riski.",
                            "DANGEROUS PART SPACING: 0 mm. Operator confirmed drawing review and risk."),
                        45, 251, 11, Danger, true, 1020);

                if (chunk == 0)
                {
                    Metric(dc, 45, 263, E(en, "PAIGUTUSED", "LAYOUTS"), sheets.Count.ToString(), 192);
                    Metric(dc, 251, 263, E(en, "LEHTI LÕIGATA", "SHEETS TO CUT"), producedSheets.ToString(), 192);
                    Metric(dc, 457, 263, E(en, "DETAILE KOKKU", "PARTS TOTAL"), producedParts.ToString(), 192);
                    if (!privacy.HideMaterialArea)
                    {
                        Metric(dc, 663, 263, E(en, "MATERJALI", "SHEET AREA"), Mm(area) + " m²", 192);
                        Text(dc, E(en, "Detailide pind ", "Part area ") + Mm(used) + " m²"
                            + (privacy.HideRemnant ? "" : "  ·  " + E(en, "Vaba pind ", "Unused area ")
                                + Mm(Math.Max(0, area - used)) + " m²"), 45, 356, 11, Muted);
                    }
                    if (!privacy.HideUtilization)
                        Metric(dc, privacy.HideMaterialArea ? 663 : 869, 263, E(en, "KASUTUS", "UTILIZATION"),
                            area > 0 ? Mm(used / area * 100) + " %" : "—", 210);
                    if (!privacy.HideRemnant && tailRemnant is { } summaryRemnant)
                        // Kiri v2: kitsam riba kui jäägi miinimum laius (Seaded) ei ole kasulik jääk, vaid praak.
                        Text(dc, summaryRemnant.IsReusable(NestTrimState.MinRemnantMm())
                            ? E(en, "Kasulik jääk lehel #", "Reusable remnant on sheet #") + (tail + 1) + ": "
                                + Mm(summaryRemnant.Width) + " × " + Mm(summaryRemnant.Height) + " mm"
                            : E(en, "Kasulikku jääki pole", "No reusable remnant"), 663, 356, 11, Muted, false, 416);
                }
                Text(dc, E(en, "LEHTEDE LOEND", "SHEET LIST"), 45, 381, 14, Navy, true);
                TableHead(dc, 45, 408, en
                    ? new[] { "Layout", "Sheet (mm)", "Material / thickness", "Copies", "Parts total",
                        privacy.HideUtilization ? "" : "Utilization" }
                    : new[] { "Paigutus", "Leht (mm)", "Materjal / paksus", "Kordus", "Detaile kokku",
                        privacy.HideUtilization ? "" : "Kasutus" },
                    new[] { 55d, 267, 445, 786, 877, 1003 });
                foreach (var entry in sheets.Select((s, i) => (s, i)).Skip(chunk * 14).Take(14))
                {
                    var s = entry.s;
                    int offset = entry.i - chunk * 14;
                    double y = 445 + offset * 20.5;
                    if (offset % 2 == 0) dc.DrawRectangle(Pale, null, new Rect(45, y - 3, 1034, 21));
                    Text(dc, (entry.i + 1).ToString(), 55, y, 11, Navy);
                    // Jüri 10.11 (jäägiladu): laojäägi leht nimega („J-0012”).
                    Text(dc, Mm(s.Width) + " × " + Mm(s.Height) + (s.IsStockRemnant ? "  · " + s.StockRemnantNumber : string.Empty), 267, y, 11, Navy, false, 170);
                    Text(dc, string.Join("; ", s.PlacedParts.Select(p => Material(p.Part, en))
                        .Distinct(StringComparer.OrdinalIgnoreCase)), 445, y, 10, Navy, false, 330);
                    Text(dc, Math.Max(1, s.RepeatCount) + "×", 786, y, 11, Navy);
                    Text(dc, s.ProducedPartCount.ToString(), 877, y, 11, Navy);
                    if (!privacy.HideUtilization) Text(dc, Mm(s.UtilPct) + " %", 1003, y, 11, Navy);
                }
                if (!hideCutTime && chunk == 0)
                    Text(dc, E(en, "Lõikeaeg kokku: ", "Total cutting time: ")
                        + (totalTime is double t ? Mm(t) + E(en, " min (hinnang)", " min (estimate)")
                            : E(en, "andmed puuduvad", "data unavailable")),
                        45, 749, 13, Blue, true);
                // Samal real lõikeajaga (jalus algab y = 770): inimfaktor eraldi ja töö koguaeg lõikeaeg + inimfaktor.
                if (showHumanFactor && chunk == 0)
                {
                    Text(dc, E(en, "Inimfaktor (käsitsemine): ", "Human factor (handling): ") + Mm(humanFactorMin) + " min",
                        445, 751, 11, Blue, true, 320);
                    Text(dc, E(en, "Lõikeaeg + inimfaktor: ", "Cutting time + human factor: ")
                        + (totalTime is double tt ? Mm(tt + humanFactorMin) + " min" : E(en, "andmed puuduvad", "data unavailable")),
                        786, 751, 11, Blue, true, 293);
                }
                // 2.7.16: töö koguaeg (JobTime) kolme reana samal real lõikeajaga; jaotus järgmisel lehel „TÖÖ KOGUAEG”.
                if (jobTotal != null && chunk == 0)
                {
                    Text(dc, E(en, "Masinaaeg: ", "Machine time: ") + JobTimeText.Min(jobTotal.MachineMin, en), 400, 751, 11, Blue, true, 185);
                    Text(dc, E(en, "Inimfaktor: ", "Human factor: ") + JobTimeText.Min(jobTotal.HumanMin, en), 590, 751, 11, Blue, true, 185);
                    Text(dc, E(en, "Koguaeg: ", "Total time: ") + JobTimeText.Min(jobTotal.TotalMin, en)
                        + (jobTotal.Confirmed ? "" : " (" + JobTimeText.UnconfirmedNote(en) + ")"), 780, 751, 11, Blue, true, 299);
                }
            }));
        }

        int number = pageOffset + summaryPages;
        if (jobTotal != null)
        {
            int page = ++number;
            pages.Add(Render(dc => DrawTotalTimePage(dc, jobTotal, page, pageCount, companySettings, logo, en, customer, machineName, privacy, batch?.Title)));
        }
        for (int i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            var groups = sheet.PlacedParts.GroupBy(p => p.Part.Id).OrderBy(g => g.First().Part.Name,
                StringComparer.CurrentCultureIgnoreCase).ToList();
            // The illustrated page has less room than continuation pages. Keep real line spacing.
            int chunks = DetailPageCount(groups.Count);
            int repeat = Math.Max(1, sheet.RepeatCount);
            for (int chunk = 0; chunk < chunks; chunk++)
            {
                int page = ++number;
                pages.Add(Render(dc =>
                {
                    Background(dc);
                    Header(dc, Title(E(en, "LEHT ", "SHEET ") + (i + 1) + " / " + sheets.Count), page, pageCount, companySettings, logo, en);
                    Text(dc, E(en, "Klient: ", "Customer: ") + customer, 45, 108, 13, Navy, true, 520);
                    if (!privacy.HideMachine)
                        Text(dc, E(en, "Masin: ", "Machine: ") + machineName, 580, 108, 12, Navy, false, 495);
                    Text(dc, E(en, "Leht ", "Sheet ") + Mm(sheet.Width) + " × " + Mm(sheet.Height) + " mm   ·   "
                        + (sheet.IsStockRemnant ? E(en, "Laojääk ", "Stock remnant ") + sheet.StockRemnantNumber + "   ·   " : string.Empty)   // Jüri 10.11
                        + E(en, "Sama paigutust lõigata ", "Cut this layout ") + repeat + "×",
                        45, 134, 13, Blue, true);
                    Text(dc, E(en, "Materjal: ", "Material: ") + string.Join(", ", sheet.PlacedParts.Select(p => Material(p.Part, en))
                        .Distinct(StringComparer.OrdinalIgnoreCase)), 45, 157, 12, Navy, false, 1010);
                    Text(dc, (privacy.HidePartSpacing ? "" : E(en, "Detailide vahe ", "Part spacing ") + spacingText
                        + "   ·   " + E(en, "Äär ", "Edge margin ") + Mm(marginMm) + " mm   ·   ")
                        + sheet.LayoutPartCount + E(en, " tk lehel   ·   ", " per sheet   ·   ")
                        + sheet.ProducedPartCount + E(en, " tk kokku", " total")
                        + (privacy.HideUtilization ? "" : E(en, "   ·   Kasutus ", "   ·   Utilization ")
                            + Mm(sheet.UtilPct) + " %"), 45, 179, 11, Muted, false, 1030);
                    if (!privacy.HideMaterialArea && gapMm != 0)
                        Text(dc, E(en, "Detailide pind ", "Part area ") + Mm(sheet.ProducedArea / 1e6) + " m²"
                            + (privacy.HideRemnant ? "" : "  ·  " + E(en, "Vaba pind ", "Unused area ")
                                + Mm(Math.Max(0, (sheet.Width * sheet.Height * repeat - sheet.ProducedArea) / 1e6)) + " m²"),
                            45, 197, 10, Muted);
                    if (gapMm == 0)
                        Text(dc, privacy.HidePartSpacing ? zeroGapHiddenRisk
                            : E(en, "OHTLIK DETAILIDE VAHE: 0 mm. Joonestus kontrollitud ja risk kinnitatud.",
                                "DANGEROUS PART SPACING: 0 mm. Drawing checked and risk acknowledged."),
                            45, 199, 11, Danger, true, 1030);
                    if (chunk == 0) DrawLayout(dc, sheet, i == tail && !privacy.HideRemnant, gapMm, en);
                    else Text(dc, E(en, "Paigutusjoonis on selle lehe esimesel aruandelehel.",
                        "The layout drawing is on this sheet's first report page."), 45, 244, 13, Muted);

                    double top = chunk == 0 ? 538 : 299;
                    Text(dc, E(en, "DETAILID SELLEL PAIGUTUSEL", "PARTS ON THIS LAYOUT"), 45, top, 13, Navy, true);
                    double heading = top + 24;
                    TableHead(dc, 45, heading,
                        hideCutTime
                            ? (en ? new[] { "Part", "Size (mm)", "Per sheet", "Sheets", "Total" }
                                  : new[] { "Detail", "Mõõt (mm)", "Ühel lehel", "Lehti", "Kokku" })
                            : (en ? new[] { "Part", "Size (mm)", "Per sheet", "Sheets", "Total", "Time / part", "Total cut time" }
                                  : new[] { "Detail", "Mõõt (mm)", "Ühel lehel", "Lehti", "Kokku", "Lõikeaeg/tk", "Lõikeaeg kokku" }),
                        hideCutTime ? new[] { 55d, 491, 706, 836, 948 }
                                    : new[] { 55d, 348, 504, 610, 695, 785, 924 });
                    int skip = chunk == 0 ? 0 : 7 + (chunk - 1) * 18;
                    int take = chunk == 0 ? 7 : 18;
                    foreach (var item in groups.Skip(skip).Take(take).Select((g, j) => (g, j)))
                    {
                        var g = item.g;
                        var part = g.First().Part;
                        double y = heading + 38 + item.j * 20;
                        if (item.j % 2 == 0) dc.DrawRectangle(Pale, null, new Rect(45, y - 3, 1034, 20));
                        Text(dc, part.Name, 55, y, 11, Navy, false, hideCutTime ? 420 : 280);
                        Text(dc, Mm(part.WidthMm) + " × " + Mm(part.HeightMm), hideCutTime ? 491 : 348, y, 11, Navy, false,
                            hideCutTime ? 200 : 145);
                        Text(dc, g.Count().ToString(), hideCutTime ? 706 : 504, y, 11, Navy);
                        Text(dc, repeat.ToString(), hideCutTime ? 836 : 610, y, 11, Navy);
                        Text(dc, (g.Count() * repeat).ToString(), hideCutTime ? 948 : 695, y, 11, Navy, true);
                        if (!hideCutTime)
                        {
                            // Same part ID can appear several times on one layout. Keep the
                            // per-piece time separate from the time for all repeated sheets.
                            var groupTime = SumCutMinutes(g.Select(p => (p.Part, repeat)));
                            bool samePerPiece = g.All(p => p.Part.CutTimeMin > 0 && double.IsFinite(p.Part.CutTimeMin)
                                && Math.Abs(p.Part.CutTimeMin - part.CutTimeMin) < 0.00001);
                            Text(dc, samePerPiece ? Mm(part.CutTimeMin) + " min" : "—", 785, y, 11, Navy, false, 130);
                            Text(dc, groupTime is double minutes ? Mm(minutes) + " min" : "—", 924, y, 11, Navy, false, 150);
                        }
                    }
                    if (!hideCutTime && chunk == chunks - 1)
                    {
                        var time = SumCutMinutes(sheet.PlacedParts.Select(p => (p.Part, repeat)));
                        Text(dc, E(en, "Lehe lõikeaeg: ", "Sheet cutting time: ")
                            + (time is double t ? Mm(t) + E(en, " min (hinnang)", " min (estimate)")
                                : E(en, "andmed puuduvad", "data unavailable")),
                            45, 751, 12, Blue, true);
                    }
                }));
            }
        }

        return pages;
    }

    /// <summary>Aruande lehtede koguarv jaluse „lehekülg / kokku” jaoks: kokkuvõttelehed + iga paigutuse detailide lehed.
    /// Sama valem, mida lehtede tsükkel kasutab — jaluse summa on alati võrdne tegelikult renderdatud lehtede arvuga.</summary>
    public static int PageCount(IReadOnlyList<NestSheet> sheets)
        => SummaryPageCount(sheets.Count)
           + sheets.Sum(s => DetailPageCount(s.PlacedParts.Select(p => p.Part.Id).Distinct().Count()));

    /// <summary>2.7.16: kaalupõhise töö koguaja korral (<paramref name="totalTimePage"/>) on kokkuvõtte järel üks leht „TÖÖ KOGUAEG” juures.</summary>
    public static int PageCount(IReadOnlyList<NestSheet> sheets, bool totalTimePage) => PageCount(sheets) + (totalTimePage ? 1 : 0);

    /// <summary>2.7.16 töö koguaeg PDF-i: antud <paramref name="jobTime"/> või <see cref="JobTimeService.For"/> (SharedState.HumanFactor,
    /// Kalkulatsiooni read); null, kui lõikeaeg on peidetud, lüliti human_factor_in_pdf väljas, masinat pole, seadistus laadimata,
    /// masin legacy-režiimis või töö ei ole kaalupõhine (legacy / 2.7.15 fassaad) – siis jäävad 2.7.15 read.</summary>
    /// <param name="stateFallback">false (mitme partii PDF): aega ei arvutata ekraanil oleva partii ridadest.</param>
    private static JobTimeBreakdown? TotalTimeFor(IReadOnlyList<NestSheet> sheets, bool hideCutTime, AppSettings? settings,
        MachineConfig? machineConfig, JobTimeBreakdown? jobTime, bool stateFallback = true)
    {
        if (hideCutTime || !(settings?.HumanFactorInPdf ?? true) || machineConfig == null) return null;
        var job = jobTime;
        if (job == null && stateFallback && JobTimeText.IsWeighted(SharedState.HumanFactor, machineConfig))
        {
            try { job = JobTimeService.For(sheets, SharedState.CalcRows, machineConfig); }
            catch (Exception ex) { AppLogger.Log("Nesting", $"PDF: töö koguaega ei arvutatud, jäävad 2.7.15 read: {ex.Message}"); job = null; }
        }
        return job != null && job.Mode == HumanFactorConfig.ModeWeighted ? job : null;
    }

    /// <summary>Leht „TÖÖ KOGUAEG”: kolm summat, märked, masina read ja Jüri valemi liikmed tema järjekorras (tegevus, ühikud, min, märkus).</summary>
    private static void DrawTotalTimePage(DrawingContext dc, JobTimeBreakdown job, int page, int pageCount, AppSettings? company,
        BitmapImage? logo, bool en, string customer, string machineName, NestingPdfExportOptions privacy, string? titlePrefix = null)
    {
        Background(dc);
        Header(dc, (titlePrefix == null ? "" : titlePrefix + " · ") + E(en, "TÖÖ KOGUAEG", "TOTAL JOB TIME"), page, pageCount, company, logo, en);
        Text(dc, E(en, "Klient: ", "Customer: ") + customer, 45, 108, 13, Navy, true, 520);
        if (!privacy.HideMachine)
            Text(dc, E(en, "Masin: ", "Machine: ") + machineName, 580, 108, 12, Navy, false, 495);
        Metric(dc, 45, 134, E(en, "MASINAAEG", "MACHINE TIME"), JobTimeText.Min(job.MachineMin, en), 240);
        Metric(dc, 300, 134, E(en, "INIMFAKTOR", "HUMAN FACTOR"), JobTimeText.Min(job.HumanMin, en), 240);
        Metric(dc, 555, 134, E(en, "KOGUAEG", "TOTAL TIME"), JobTimeText.Min(job.TotalMin, en), 240);
        Metric(dc, 810, 134, E(en, "LÄBILASKEAEG", "THROUGHPUT TIME"), JobTimeText.Min(job.ThroughputMin, en), 269);
        var notes = new List<string> { E(en, "Töö koguaeg (masinaaeg + inimfaktor)", "Total job time (machine time + human factor)") + "; "
            + E(en, "inimminutid ", "person minutes ") + JobTimeText.Min(job.PersonMin, en) };
        string estimate = JobTimeText.EstimateNote(job, en);
        if (estimate.Length > 0) notes.Add(estimate);
        else notes.Add(E(en, "Lehed nestist: ", "Sheets from the nest: ") + JobTimeText.Num(job.SheetsCount)
            + (string.IsNullOrWhiteSpace(job.SheetFormatText) ? "" : " (" + job.SheetFormatText + ")"));
        Text(dc, string.Join("   ·   ", notes), 45, 232, 11, Muted, false, 1034);
        double y = 262;
        if (!job.Confirmed)
        {
            // Kinnitamata märge oma real: inglise keeles ei mahu kolm märget ühele 1034 px reale.
            Text(dc, JobTimeText.UnconfirmedNote(en) + E(en, " – human_factor.json ajad kinnitamata (Seaded → Kinnita inimfaktori ajad)",
                " – human_factor.json times unconfirmed (Settings → Confirm human factor times)"), 45, 248, 11, Muted, false, 1034);
            y = 278;
        }

        // Masina read. Veerud: rida/tegevus 55–430, ühikud 440–550, min 560–650, märkus 660–1075 (inglise märkused on pikemad).
        var columns = new[] { 55d, 440, 560, 660 };
        Text(dc, E(en, "MASINAAEG", "MACHINE TIME"), 45, y, 13, Navy, true);
        TableHead(dc, 45, y + 24, en ? new[] { "Line", "Units", "Min", "Note" } : new[] { "Rida", "Ühikud", "Min", "Märkus" }, columns);
        double rowY = y + 24 + 34;
        foreach (var (l, i) in job.MachineLines.Select((l, i) => (l, i)))
        {
            if (i % 2 == 0) dc.DrawRectangle(Pale, null, new Rect(45, rowY - 3, 1034, 20));
            Text(dc, JobTime.MachineLineLabel(l.Key, en), 55, rowY, 11, Navy, false, 375);
            Text(dc, l.Units > 0 ? JobTimeText.Num(l.Units) + " " + JobTimeText.UnitLabel(l.UnitLabel, en) : "—", 440, rowY, 11, Navy, false, 110);
            Text(dc, JobTimeText.Num1(l.Minutes), 560, rowY, 11, Navy, true, 90);
            Text(dc, JobTimeText.NoteText(l.Note, en), 660, rowY, 10, Muted, false, 415);
            rowY += 20;
        }

        // Inimtegevused Jüri järjekorras (kaalupõhine: 7 liiget; masina lõikeaeg on ülal eraldi).
        y = rowY + 14;
        Text(dc, E(en, "INIMFAKTOR – TEGEVUSED (Jüri järjekord)", "HUMAN FACTOR – ACTIVITIES"), 45, y, 13, Navy, true);
        TableHead(dc, 45, y + 24, en ? new[] { "Activity", "Units", "Min", "Note" } : new[] { "Tegevus", "Ühikud", "Min", "Märkus" }, columns);
        rowY = y + 24 + 34;
        var groups = JobTimeText.Groups(job, en).Where(g => g.Key != JobTimeText.MachineKey).ToList();
        foreach (var (g, i) in groups.Select((g, i) => (g, i)))
        {
            if (i % 2 == 0) dc.DrawRectangle(Pale, null, new Rect(45, rowY - 3, 1034, 20));
            Text(dc, g.Label, 55, rowY, 11, Navy, false, 375);
            Text(dc, g.Units > 0 ? JobTimeText.Num(g.Units) + " " + g.UnitLabel : "—", 440, rowY, 11, Navy, false, 110);
            Text(dc, JobTimeText.Num1(g.Minutes), 560, rowY, 11, Navy, true, 90);
            Text(dc, g.Note, 660, rowY, 10, Muted, false, 415);
            rowY += 20;
        }
        dc.DrawRectangle(Border, null, new Rect(45, rowY - 4, 1034, 1));
        Text(dc, E(en, "Inimfaktor kokku", "Human factor total"), 55, rowY, 11, Navy, true, 375);
        Text(dc, JobTimeText.Num1(job.HumanMin), 560, rowY, 11, Navy, true, 90);
        rowY += 20;
        Text(dc, E(en, "Koguaeg = masinaaeg + inimfaktor", "Total time = machine time + human factor"), 55, rowY, 11, Blue, true, 375);
        Text(dc, JobTimeText.Num1(job.TotalMin), 560, rowY, 11, Blue, true, 90);
        if (job.Warnings.Count > 0)
            Text(dc, string.Join("  ·  ", job.Warnings.Take(3)), 45, 749, 10, Danger, false, 1034);
    }

    /// <summary>Kokkuvõttelehti: 14 paigutuse rida lehel, vähemalt üks leht.</summary>
    private static int SummaryPageCount(int sheetCount) => Math.Max(1, (sheetCount + 13) / 14);

    /// <summary>Ühe paigutuse aruandelehti: joonisega lehel on ruumi 7 detailireale, igal jätkulehel 18.</summary>
    private static int DetailPageCount(int partGroups) => 1 + Math.Max(0, (partGroups - 7 + 17) / 18);

    /// <summary>Firma logo päisesse. Puuduv või loetamatu logofail ei blokeeri aruannet: logo jäetakse vahele ja logisse jääb hoiatus.</summary>
    private static BitmapImage? LoadCompanyLogo(AppSettings? company)
    {
        if (string.IsNullOrWhiteSpace(company?.CompanyLogoPath)) return null;
        if (!File.Exists(company.CompanyLogoPath))
        {
            AppLogger.Log("Nesting", $"PDF: seadistatud firma logo faili ei leitud, aruanne tehakse ilma logota: {company.CompanyLogoPath}");
            return null;
        }
        try
        {
            var logo = new BitmapImage();
            logo.BeginInit();
            logo.CacheOption = BitmapCacheOption.OnLoad;
            logo.UriSource = new Uri(Path.GetFullPath(company.CompanyLogoPath), UriKind.Absolute);
            logo.EndInit();
            return logo;
        }
        catch (Exception ex)
        {
            AppLogger.Log("Nesting", $"PDF: firma logo faili ei õnnestunud lugeda, aruanne tehakse ilma logota: {company.CompanyLogoPath} ({ex.Message})");
            return null;
        }
    }

    private static string E(bool english, string et, string en) => english ? en : et;

    private static string Material(Part part, bool en)
        => MaterialName(part.MaterialKey, en) + " · " + Mm(part.ThicknessMm) + " mm";

    private static string MaterialName(string? key, bool en)
    {
        if (string.IsNullOrWhiteSpace(key)) return E(en, "Määramata", "Not specified");
        var aw = Regex.Match(key, @"aw[_ -]?(\d{4})", RegexOptions.IgnoreCase);
        if (aw.Success && (key.Contains("alumiinium", StringComparison.OrdinalIgnoreCase)
            || key.Contains("aluminium", StringComparison.OrdinalIgnoreCase)))
            return E(en, "Alumiinium AW", "Aluminium AW") + aw.Groups[1].Value;
        return key.Trim();
    }

    private static double? SumCutMinutes(IEnumerable<(Part Part, int Repeats)> parts)
    {
        var items = parts.ToArray();
        return items.All(item => item.Part.CutTimeMin > 0 && double.IsFinite(item.Part.CutTimeMin))
            ? items.Sum(item => item.Part.CutTimeMin * item.Repeats) : null;
    }

    private static string Mm(double value) => value.ToString("0.##", CultureInfo.CurrentCulture);
    /// <summary>Beam width with up to three decimals (0,125), not rounded to two like <see cref="Mm"/>.</summary>
    private static string Beam(double value) => value.ToString("0.###", CultureInfo.CurrentCulture);
    private static Brush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    /// <summary>Paigutuse joonis; <paramref name="isTailSheet"/> = kõige vähem kasutatud leht (SheetRemnant.TailIndex),
    /// millele joonistatakse kasulik jääk ja mahalõike joon.</summary>
    private static void DrawLayout(DrawingContext dc, NestSheet sheet, bool isTailSheet, double gapMm, bool en)
    {
        var region = new Rect(45, 216, 1034, 302);
        dc.DrawRoundedRectangle(Pale, new Pen(Border, 1), region, 8, 8);
        double scale = Math.Min((region.Width - 50) / sheet.Width, (region.Height - 40) / sheet.Height);
        double w = sheet.Width * scale, h = sheet.Height * scale;
        double x = region.X + (region.Width - w) / 2, y = region.Y + (region.Height - h) / 2;
        dc.DrawRectangle(White, new Pen(Blue, 1.5), new Rect(x, y, w, h));
        dc.PushClip(new RectangleGeometry(new Rect(x, y, w, h)));
        for (int i = 0; i < sheet.PlacedParts.Count; i++)
        {
            var placed = sheet.PlacedParts[i];
            var rings = PartPlacement.SheetRings(placed);
            var figureList = new List<PathFigure>();
            foreach (var ring in rings.Where(r => r.Count >= 3))
            {
                var points = ring.Select(p => new Point(x + p.X * scale, y + (sheet.Height - p.Y) * scale)).ToArray();
                var figure = new PathFigure { StartPoint = points[0], IsClosed = true, IsFilled = true };
                figure.Segments.Add(new PolyLineSegment(points.Skip(1), true));
                figureList.Add(figure);
            }
            if (figureList.Count == 0) throw new InvalidDataException("Detailil " + placed.Part.Name + " puudub joonistatav kontuur.");
            var geometry = new PathGeometry(figureList) { FillRule = FillRule.EvenOdd };
            dc.DrawGeometry(Colors[i % Colors.Length], new Pen(Blue, 0.8), geometry);
            if (placed.Width * scale > 65 && placed.Height * scale > 19)
                Text(dc, placed.Part.Name, x + placed.X * scale + 3,
                    y + (sheet.Height - placed.Y - placed.Height) * scale + 4, 9, Navy, false,
                    placed.Width * scale - 6);
        }
        dc.Pop();
        if (isTailSheet && sheet.PlacedParts.Count > 0)
        {
            var remnant = SheetRemnant.Of(sheet, gapMm);
            if (remnant.IsReusable(NestTrimState.MinRemnantMm()))   // kiri v2: kitsas riba on praak, mitte kasulik jääk
            {
                // Jüri 28.10: jääk on alguse nurga (sheet.StartCorner) vastasküljel; vaikimisi alt vasak = jääk paremal / üleval nagu varem.
                bool fromRight = sheet.StartCorner.FromRight(), fromTop = sheet.StartCorner.FromTop();
                double cutX = x + (fromRight ? sheet.Width - remnant.UsedLength : remnant.UsedLength) * scale;
                double cutY = y + (sheet.Height - (fromTop ? sheet.Height - remnant.UsedLength : remnant.UsedLength)) * scale;
                var dashPen = new Pen(Brush("#dc5535"), 2) { DashStyle = DashStyles.Dash };
                if (remnant.AlongX)
                {
                    dc.DrawRectangle(Brush("#20d98d37"), null, new Rect(fromRight ? x : cutX, y, remnant.Width * scale, h));
                    dc.DrawLine(dashPen, new Point(cutX, y), new Point(cutX, y + h));
                }
                else
                {
                    dc.DrawRectangle(Brush("#20d98d37"), null, new Rect(x, fromTop ? cutY : y, w, remnant.Height * scale));
                    dc.DrawLine(dashPen, new Point(x, cutY), new Point(x + w, cutY));
                }
                Text(dc, E(en, "Kasulik jääk ", "Reusable remnant ") + Mm(remnant.Width) + " × "
                    + Mm(remnant.Height) + E(en, " mm (mahalõike joon)", " mm (cutoff line)"),
                    55, 520, 11, Navy, true, 990);
            }
        }
        if (!isTailSheet)
            Text(dc, Mm(sheet.Width) + " mm", x + w / 2 - 38, y + h + 4, 10, Muted);
    }

    private static void Background(DrawingContext dc)
        => dc.DrawRectangle(White, null, new Rect(0, 0, PageW, PageH));

    private static void Header(DrawingContext dc, string title, int page, int total, AppSettings? company, BitmapImage? logo, bool en)
    {
        dc.DrawRectangle(Navy, null, new Rect(0, 0, PageW, 78));
        double titleX = 45;
        if (logo != null)
        {
            double scale = Math.Min(130.0 / logo.PixelWidth, 61.0 / logo.PixelHeight);
            double logoW = logo.PixelWidth * scale, logoH = logo.PixelHeight * scale;
            dc.DrawRoundedRectangle(White, null, new Rect(40, 6, 140, 66), 6, 6);
            dc.DrawImage(logo, new Rect(45 + (130 - logoW) / 2, 8 + (61 - logoH) / 2, logoW, logoH));
            titleX = 191;
        }
        if (!string.IsNullOrWhiteSpace(company?.CompanyName))
            Text(dc, company.CompanyName, titleX, 11, 14, White, true, 545 - titleX);
        Text(dc, title, titleX, 38, 21, White, true, 715 - titleX);
        if (company != null)
        {
            var lines = new[]
            {
                company.CompanyAddress,
                string.Join("  ·  ", new[] { company.CompanyRegistryCode, company.CompanyVatCode }
                    .Where(s => !string.IsNullOrWhiteSpace(s))),
                string.Join("  ·  ", new[] { company.CompanyEmail, company.CompanyPhone }
                    .Where(s => !string.IsNullOrWhiteSpace(s)))
            }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            for (int line = 0; line < Math.Min(3, lines.Length); line++)
                Text(dc, lines[line], 747, 12 + line * 18, 10, White, false, 335);
        }
        dc.DrawRectangle(Border, null, new Rect(45, 770, 1034, 1));
        Text(dc, !string.IsNullOrWhiteSpace(company?.CompanyName) ? company.CompanyName
            : E(en, "Nestingu aruanne", "Nesting report"),
            45, 776, 9, Muted);
        Text(dc, page + " / " + total, 1037, 776, 9, Muted);
    }

    private static void Metric(DrawingContext dc, double x, double y, string label, string value, double width)
    {
        dc.DrawRoundedRectangle(Pale, null, new Rect(x, y, width, 88), 8, 8);
        Text(dc, label, x + 12, y + 16, 10, Muted, true);
        Text(dc, value, x + 12, y + 41, 23, Navy, true, width - 22);
    }

    private static void TableHead(DrawingContext dc, double x, double y, string[] labels, double[] positions)
    {
        dc.DrawRectangle(Navy, null, new Rect(x, y, 1034, 28));
        for (int i = 0; i < labels.Length; i++)
            Text(dc, labels[i], positions[i], y + 6, 10, White, true);
    }

    /// <summary>Testikonks: kui on seatud, saab iga aruandesse joonistatud tekstirea koopia — PDF ise on rasterpilt, teksti sealt ei loe.</summary>
    [ThreadStatic] public static ICollection<string>? DrawnTextSink;

    private static void Text(DrawingContext dc, string value, double x, double y, double font,
        Brush color, bool bold = false, double maxWidth = double.PositiveInfinity)
    {
        DrawnTextSink?.Add(value);
        var text = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            font, color, 1.0);
        if (double.IsFinite(maxWidth)) { text.MaxTextWidth = Math.Max(1, maxWidth); text.Trimming = TextTrimming.CharacterEllipsis; text.MaxLineCount = 1; }
        dc.DrawText(text, new Point(x, y));
    }

    private static byte[] Render(Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var bitmap = new RenderTargetBitmap(PageW * PixelScale, PageH * PixelScale,
            96 * PixelScale, 96 * PixelScale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        int stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        using var output = new MemoryStream();
        using (var deflate = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            var rgb = new byte[bitmap.PixelWidth * 3];
            for (int row = 0; row < bitmap.PixelHeight; row++)
            {
                int start = row * stride;
                for (int col = 0; col < bitmap.PixelWidth; col++)
                {
                    int pixel = start + col * 4, dest = col * 3;
                    rgb[dest] = pixels[pixel + 2];
                    rgb[dest + 1] = pixels[pixel + 1];
                    rgb[dest + 2] = pixels[pixel];
                }
                deflate.Write(rgb);
            }
        }
        return output.ToArray();
    }

    private static void WritePdf(string path, IReadOnlyList<byte[]> images)
    {
        // All image lengths, object offsets and cross-references are computed from the written byte stream.
        // Write into a sibling temporary file, so a failed export cannot replace an existing PDF.
        string temporary = path + ".tmp_" + Guid.NewGuid().ToString("N");
        try
        {
            using (var fs = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                var offsets = new List<long> { 0 };
                void Raw(string value)
                {
                    byte[] data = Encoding.ASCII.GetBytes(value);
                    fs.Write(data, 0, data.Length);
                }
                void Begin(int id)
                {
                    offsets.Add(fs.Position);
                    Raw(id + " 0 obj\n");
                }
                Raw("%PDF-1.4\n%");
                fs.Write(new byte[] { 0xe2, 0xe3, 0xcf, 0xd3, 0x0a });
                Begin(1); Raw("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
                Begin(2);
                Raw("<< /Type /Pages /Count " + images.Count + " /Kids [");
                for (int i = 0; i < images.Count; i++) Raw(3 + i * 3 + " 0 R ");
                Raw("] >>\nendobj\n");
                for (int i = 0; i < images.Count; i++)
                {
                    int page = 3 + i * 3, content = page + 1, image = page + 2;
                    Begin(page);
                    Raw("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 841.89 595.28] " +
                        "/Resources << /XObject << /Im0 " + image + " 0 R >> >> /Contents " + content + " 0 R >>\nendobj\n");
                    var drawing = Encoding.ASCII.GetBytes("q 841.89 0 0 595.28 0 0 cm /Im0 Do Q\n");
                    Begin(content);
                    Raw("<< /Length " + drawing.Length + " >>\nstream\n");
                    fs.Write(drawing);
                    Raw("endstream\nendobj\n");
                    Begin(image);
                    Raw("<< /Type /XObject /Subtype /Image /Width " + (PageW * PixelScale) +
                        " /Height " + (PageH * PixelScale) +
                        " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length " +
                        images[i].Length + " >>\nstream\n");
                    fs.Write(images[i]);
                    Raw("\nendstream\nendobj\n");
                }
                long xref = fs.Position;
                Raw("xref\n0 " + offsets.Count + "\n0000000000 65535 f \n");
                foreach (long offset in offsets.Skip(1))
                    Raw(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
                Raw("trailer\n<< /Size " + offsets.Count + " /Root 1 0 R >>\nstartxref\n" +
                    xref.ToString(CultureInfo.InvariantCulture) + "\n%%EOF\n");
                fs.Flush(true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
