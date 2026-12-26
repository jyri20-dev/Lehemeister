using ClosedXML.Excel;
using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Services;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Excel eksport — porteeritud fscc/export.py loogikast.
/// Lehed: Table p. 1 (tootmise marsruut) | Kokkuvõte | Detailid | Hinnajaotus | Nesting (kiri v2: praak % iga paigutuse kohta ja kokku –
/// <see cref="NestingScrapSheet"/>; alates 2.7.37 on ka „Table p. 1” veerus B praak %, mitte lehe kaal)
/// 2.7.16 (w2-total-ui, ptk 3): Kokkuvõttes masinaaeg, tegevused (Jüri järjekord) ja koguaeg (JobTime; human_factor.json laadimata →
/// ainult 2.7.15 read), Hinnajaotuses veerud „Inimfaktor min/tk” ja „Koguaeg min/tk” ning lülitiga total_time_in_price sama hind mis
/// Kalkulatsiooni tabelis. „Table p. 1” vorm on puutumata; ainus muudatus on inimfaktori uus overload (ptk 6.3).
/// </summary>
public static class ExcelExportService
{
    private static readonly XLColor NavyColor = XLColor.FromHtml("#1E3A5F");
    private static readonly XLColor AltRowColor = XLColor.FromHtml("#EFF6FF");

    /// <summary>Kirjutab faili ja tagastab "Table p. 1" lehe hoiatused (kalibreerimata aeg jms), et kutsuja need näitaks.</summary>
    public static MonitorSheetResult Export(
        string filePath,
        IReadOnlyList<CalcRowItem> rows,
        IReadOnlyList<NestSheet> sheets,
        MachineConfig machine,
        AppSettings settings)
    {
        using var wb = Build(rows, sheets, machine, settings, out var monitor);
        wb.SaveAs(filePath);
        return monitor;
    }

    /// <summary>Töövihik mällu (testid: „Table p. 1” rakkude võrdlus MonitorSheetWriter-iga, Kokkuvõte ja Hinnajaotus).</summary>
    public static XLWorkbook Build(IReadOnlyList<CalcRowItem> rows, IReadOnlyList<NestSheet> sheets, MachineConfig machine, AppSettings settings,
        out MonitorSheetResult monitor)
    {
        var wb = new XLWorkbook();
        monitor = WriteMonitorSheet(wb, rows, sheets, machine);
        // Töö koguaeg: nest ainult siis, kui see klapib ridadega (nagu JobTimeService.Current), muidu lehtede hinnang.
        var job = JobTimeService.For(JobTimeService.NestMatches(sheets, rows) ? sheets : null, rows, machine);
        WriteSummary(wb, rows, machine, settings, job);
        WritePartsSheet(wb, rows.Select(r => (r, (string?)null)).ToList());
        WriteBreakdownSheet(wb, rows.Select(r => new BreakdownItem(r, machine, SharedState.SelectedCutGas, job, null)).ToList(), settings);
        // Kiri v2: praak % lehel „Nesting” Nestingu lehe jäägi reegliga (2.7.37: sama reegliga ka Monitori „Table p. 1” veeru B praak %).
        if (sheets.Count > 0)
        {
            var rule = NestTrimState.For(sheets) ?? NestingScrapSheet.WholeSheet;
            NestingScrapSheet.Write(wb, sheets.Select(s => (s, (string?)null, rule)).ToList());
        }
        return wb;
    }

    // ── 2.7.31 partiid: kõik partiid ühte faili ─────────────────────────────

    /// <summary>2.7.31 (partiid, Jüri 26.10): mitme partiiga töö ühte faili. "Table p. 1" sisaldab kõik partiid järjest, igaüks oma
    /// masinakoodiga (<see cref="MonitorSheetWriter.Write(IXLWorkbook, IReadOnlyList{MonitorSheetJob})"/>); Kokkuvõttes on iga partii rida
    /// ja koondsummad; Detailid, Hinnajaotus ja Nesting sisaldavad kõigi partiide ridu lisaveeruga „Partii” (hinnajaotus arvutatakse iga
    /// partii enda masina ja gaasiga). Partii ilma ridadeta jäetakse välja.</summary>
    public static MonitorSheetResult ExportBatches(string filePath, IReadOnlyList<BatchExportData> batches, AppSettings settings)
    {
        using var wb = BuildBatches(batches, settings, out var monitor);
        wb.SaveAs(filePath);
        return monitor;
    }

    public static XLWorkbook BuildBatches(IReadOnlyList<BatchExportData> batches, AppSettings settings, out MonitorSheetResult monitor)
    {
        var used = batches.Where(b => b.Rows.Count > 0 && b.Machine != null).ToList();
        if (used.Count == 0) throw new InvalidOperationException("Pole ühtegi partiid, millel oleks detaile ja masin.");
        var wb = new XLWorkbook();
        var jobs = used.Select(b =>
        {
            var job = MonitorJob(b.Rows, b.Sheets, b.Machine!);
            job.BatchLabel = b.Label;
            return job;
        }).ToList();
        monitor = MonitorSheetWriter.Write(wb, jobs);
        var times = used.Select(b => JobTimeService.For(JobTimeService.NestMatches(b.Sheets, b.Rows) ? b.Sheets : null, b.Rows, b.Machine)).ToList();
        WriteBatchSummary(wb, used, settings, times);
        WritePartsSheet(wb, used.SelectMany(b => b.Rows.Select(r => (r, (string?)b.Label))).ToList());
        WriteBreakdownSheet(wb, used.SelectMany((b, i) => b.Rows.Select(r => new BreakdownItem(r, b.Machine!, b.CutGas, times[i], b.Label))).ToList(), settings);
        // Kiri v2: iga partii praak % oma jäägi reegliga – reegel enne lehtede ühte loendisse panemist (NestTrimState tunneb partii lehti).
        var sheets = used.SelectMany(b =>
        {
            var rule = NestTrimState.For(b.Sheets) ?? NestingScrapSheet.WholeSheet;
            return b.Sheets.Select(s => (s, (string?)b.Label, rule));
        }).ToList();
        if (sheets.Count > 0) NestingScrapSheet.Write(wb, sheets);
        return wb;
    }

    private static void WriteBatchSummary(XLWorkbook wb, IReadOnlyList<BatchExportData> batches, AppSettings settings,
        IReadOnlyList<JobTimeBreakdown?> times)
    {
        var ws = wb.Worksheets.Add("Kokkuvõte");
        ws.ShowGridLines = false;
        var title = ws.Cell(1, 1);
        title.Value = (string.IsNullOrWhiteSpace(settings.CompanyName) ? "Calculaator" : settings.CompanyName) + " — Kokkuvõte";
        title.Style.Font.Bold = true; title.Style.Font.FontSize = 15;
        title.Style.Font.FontColor = XLColor.FromHtml("#1E3A5F");
        ws.Range("A1:H1").Merge();

        ws.Cell(3, 1).Value = "Kuupäev"; ws.Cell(3, 2).Value = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
        ws.Cell(4, 1).Value = "Mootori versioon"; ws.Cell(4, 2).Value = PricingService.EngineVersion;
        ws.Cell(5, 1).Value = "Partiisid"; ws.Cell(5, 2).Value = batches.Count;
        for (int r = 3; r <= 5; r++) ws.Cell(r, 1).Style.Font.FontColor = XLColor.FromHtml("#64748B");

        string[] hdrs = { "Partii", "Pink", "Materjal", "Detailiridu", "Kogus", "Kaal kg", "Lõikeaeg min", "Masinaaeg min", "Koguaeg min", "Hind €" };
        WriteHeader(ws, 7, hdrs);
        for (int i = 0; i < batches.Count; i++)
        {
            var b = batches[i]; var rows = b.Rows; var job = times[i]; int row = 8 + i; bool alt = i % 2 == 1;
            var mat = SharedState.Materials.FirstOrDefault(m => m.Key == rows.FirstOrDefault(r => r.MaterialKey.Length > 0)?.MaterialKey);
            SetCell(ws, row, 1, b.Label, alt);
            SetCell(ws, row, 2, b.Machine?.Name ?? "", alt);
            SetCell(ws, row, 3, mat != null ? MonitorSheetWriter.MaterialSpec(mat, mat.ThicknessMm) : "", alt);
            SetCell(ws, row, 4, rows.Count, alt);
            SetCell(ws, row, 5, rows.Sum(r => r.Quantity), alt);
            SetCell(ws, row, 6, Math.Round(rows.Sum(r => r.WeightKg * r.Quantity), 3), alt);
            SetCell(ws, row, 7, Math.Round(rows.Sum(r => r.CutTimeMin * r.Quantity), 1), alt);
            SetCell(ws, row, 8, job != null ? Math.Round(job.MachineMin, 1) : null, alt);
            SetCell(ws, row, 9, job != null ? Math.Round(job.TotalMin, 1) : null, alt);
            SetCell(ws, row, 10, Math.Round(rows.Sum(r => r.TotalPrice), 2), alt);
        }
        int tot = 8 + batches.Count;
        var all = batches.SelectMany(b => b.Rows).ToList();
        ws.Cell(tot, 1).Value = "KOKKU";
        ws.Cell(tot, 4).Value = all.Count;
        ws.Cell(tot, 5).Value = all.Sum(r => r.Quantity);
        ws.Cell(tot, 6).Value = Math.Round(all.Sum(r => r.WeightKg * r.Quantity), 3);
        ws.Cell(tot, 7).Value = Math.Round(all.Sum(r => r.CutTimeMin * r.Quantity), 1);
        if (times.All(t => t != null))
        {
            ws.Cell(tot, 8).Value = Math.Round(times.Sum(t => t!.MachineMin), 1);
            ws.Cell(tot, 9).Value = Math.Round(times.Sum(t => t!.TotalMin), 1);
        }
        ws.Cell(tot, 10).Value = Math.Round(all.Sum(r => r.TotalPrice), 2);
        for (int c = 1; c <= hdrs.Length; c++) ws.Cell(tot, c).Style.Font.Bold = true;
        ws.Cell(tot, 10).Style.Font.FontColor = XLColor.FromHtml("#166534");

        int note = tot + 2;
        ws.Cell(note, 1).Value = "Üldkulud";  ws.Cell(note, 2).Value = $"{settings.OverheadPct:0.##} %";
        ws.Cell(note + 1, 1).Value = "Marginaal"; ws.Cell(note + 1, 2).Value = $"{settings.MarginPct:0.##} %";
        ws.Cell(note + 2, 1).Value = "KOGUHIND"; ws.Cell(note + 2, 2).Value = $"{all.Sum(r => r.TotalPrice):0.00} €";
        ws.Cell(note + 2, 1).Style.Font.Bold = true;
        ws.Cell(note + 2, 2).Style.Font.Bold = true;
        ws.Cell(note + 2, 2).Style.Font.FontColor = XLColor.FromHtml("#166534");
        ws.Cell(note + 2, 2).Style.Font.FontSize = 14;
        ws.Columns().AdjustToContents();
        ws.Column(1).Width = Math.Max(ws.Column(1).Width, 30);
    }

    // ── "Table p. 1" — tootmise marsruudi leht (Monitorisse importimiseks) ─
    //
    // Sama leht ja sama kirjutaja (MonitorSheetWriter) kui Nesting lehe "XLSX" ekspordil: iga detaili kohta kolm
    // rida — 10/JOONEST (lõikamise ettevalmistus), 20/{masina Monitori kood} (laserlõikus, tegelik masinaaeg
    // veerus C/D), 30/KOMPL (komplekteerimine) — ning enne neid üks rida iga füüsilise nesti lehe kohta, kui
    // nesting on tehtud. Veerg F on tüki kaal (TruTops ei ekspordi hinda), veerg G rea kogus; kui nestis toodetud
    // kogus erineb rea kogusest, tuleb hoiatus "Nesting on OSALINE" (kutsuja näitab selle "Valmis" aknas). Monitori
    // pistik on kirjutatud TruTopsi väljundi jaoks, seega uusi veerge siia ei lisata; vormingu üksikasjad on kirjutaja juures.
    private static MonitorSheetResult WriteMonitorSheet(XLWorkbook wb, IReadOnlyList<CalcRowItem> rows,
        IReadOnlyList<NestSheet> sheets, MachineConfig machine)
    {
        if (rows.Count == 0) return new MonitorSheetResult();
        return MonitorSheetWriter.Write(wb, MonitorJob(rows, sheets, machine));
    }

    /// <summary>Kalkulatsiooni ridade Monitori töö (üks partii): detailid ridade kogustega, selle nesti lehed, inimfaktor Seadete lülitiga.</summary>
    private static MonitorSheetJob MonitorJob(IReadOnlyList<CalcRowItem> rows, IReadOnlyList<NestSheet> sheets, MachineConfig machine)
    {
        var parts = rows.Select(r => r.ToPart()).ToList();
        string company = string.IsNullOrWhiteSpace(SharedState.SelectedClientName)
            ? SharedState.Settings.MonitorCompanyName : SharedState.SelectedClientName;
        var job = MonitorSheetWriter.FromParts(parts, sheets, SharedState.Materials, machine, company);
        job.Trim = NestTrimState.For(sheets);   // 2.7.37: veeru B praak % sama jäägireegliga mis leht „Nesting”
        // Inimfaktor (masina käsitsemisajad) läheb xlsx aegadesse AINULT Seadete lülitiga; vaikimisi ajad = TruTops.
        // 2.7.16 (ptk 6.3): uus overload – cfg == null või legacy-masin → täpselt vana käitumine; kaalupõhine ainult kinnitatud failiga
        // (sama mis Nestingu XLSX-il, et Kalkulatsiooni Excel ja Nestingu XLSX annaksid Monitorile sama aja).
        if (SharedState.Settings.HumanFactorInMonitor)
            MonitorSheetWriter.ApplyHumanFactor(job, machine, SharedState.HumanFactor);
        return job;
    }

    // ── Kokkuvõte ──────────────────────────────────────────────────────────

    private static void WriteSummary(XLWorkbook wb, IReadOnlyList<CalcRowItem> rows,
        MachineConfig machine, AppSettings settings, JobTimeBreakdown? job)
    {
        var ws = wb.Worksheets.Add("Kokkuvõte");
        ws.ShowGridLines = false;

        var title = ws.Cell(1, 1);
        title.Value = (string.IsNullOrWhiteSpace(settings.CompanyName) ? "Calculaator" : settings.CompanyName)
            + " — Kokkuvõte";
        title.Style.Font.Bold = true; title.Style.Font.FontSize = 15;
        title.Style.Font.FontColor = XLColor.FromHtml("#1E3A5F");
        ws.Range("A1:D1").Merge();

        var data = new List<(string L, string V)>
        {
            ("Kuupäev",         DateTime.Now.ToString("dd.MM.yyyy HH:mm")),
            ("Mootori versioon",PricingService.EngineVersion),
            ("Pink",            machine.Name),
            ("Tunnihind",       $"{machine.HourlyRate:0.00} €/h"),
            ("Üldkulud",        $"{settings.OverheadPct:0.##} %"),
            ("Marginaal",       $"{settings.MarginPct:0.##} %"),
            ("", ""),
            ("Detailiridu",     rows.Count.ToString()),
            ("Kogus kokku",     rows.Sum(r => r.Quantity).ToString()),
            ("Pindala kokku",   $"{rows.Sum(r => r.Area * r.Quantity) / 1e6:0.000} m²"),
            ("Kaal kokku",      $"{rows.Sum(r => r.WeightKg * r.Quantity):0.000} kg"),
            ("Lõikeaeg kokku",  $"{rows.Sum(r => r.CutTimeMin * r.Quantity):0.0} min"),
        };
        // 2.7.16: töö koguaeg (JobTime) – masinaaeg, tegevused Jüri järjekorras ja koguaeg; human_factor.json laadimata või plokita
        // masin → ainult 2.7.15 read.
        if (job != null && JobTimeText.HasHumanFactor(SharedState.HumanFactor, machine))
        {
            data.Add(("", ""));
            data.Add(("Masinaaeg kokku", JobTimeText.Min(job.MachineMin)));
            foreach (var l in job.MachineLines)
                data.Add(("  " + JobTime.MachineLineLabel(l.Key), JobTimeText.Min(l.Minutes) + (l.Units > 0 ? $" ({JobTimeText.Num(l.Units)} {l.UnitLabel})" : "")));
            foreach (var g in JobTimeText.Groups(job).Where(g => g.Key != JobTimeText.MachineKey))
                data.Add(("  " + g.Label, JobTimeText.Min(g.Minutes) + (string.IsNullOrWhiteSpace(g.Note) ? "" : $" – {g.Note}")));
            data.Add(("Inimfaktor kokku", JobTimeText.Min(job.HumanMin) + $" (inimminutid {JobTimeText.Num1(job.PersonMin)} min)"));
            data.Add(("Koguaeg kokku", JobTimeText.Min(job.TotalMin) + $" (läbilaskeaeg {JobTimeText.Num1(job.ThroughputMin)} min)"));
            var notes = new List<string>();
            string estimate = JobTimeText.EstimateNote(job);
            if (estimate.Length > 0) notes.Add(estimate);
            if (job.Mode == HumanFactorConfig.ModeWeighted && !job.Confirmed) notes.Add(JobTimeText.UnconfirmedNote());
            string notWeighted = JobTimeText.NotWeightedNote(SharedState.HumanFactor, machine);
            if (notWeighted.Length > 0) notes.Add(notWeighted);
            if (notes.Count > 0) data.Add(("Märkus", string.Join(" · ", notes)));
        }
        data.Add(("KOGUHIND", $"{rows.Sum(r => r.TotalPrice):0.00} €"));

        for (int i = 0; i < data.Count; i++)
        {
            int row = i + 3;
            ws.Cell(row, 1).Value = data[i].L;
            ws.Cell(row, 2).Value = data[i].V;
            if (data[i].L == "KOGUHIND")
            {
                ws.Cell(row, 1).Style.Font.Bold = true;
                ws.Cell(row, 2).Style.Font.Bold = true;
                ws.Cell(row, 2).Style.Font.FontColor = XLColor.FromHtml("#166534");
                ws.Cell(row, 2).Style.Font.FontSize = 14;
            }
            else if (data[i].L is "Masinaaeg kokku" or "Inimfaktor kokku" or "Koguaeg kokku")
            {
                ws.Cell(row, 1).Style.Font.Bold = true;
                ws.Cell(row, 2).Style.Font.Bold = true;
            }
            else if (!string.IsNullOrEmpty(data[i].L))
            {
                ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#64748B");
            }
        }
        ws.Column(1).Width = 34; ws.Column(2).Width = 44;
    }

    // ── Detailide leht ─────────────────────────────────────────────────────

    /// <summary>Detailid; 2.7.31: mitme partiiga (Batch ≠ null) lisaveerg „Partii” lõpus, ühe partiiga leht nagu varem.</summary>
    private static void WritePartsSheet(XLWorkbook wb, IReadOnlyList<(CalcRowItem Row, string? Batch)> items)
    {
        var ws = wb.Worksheets.Add("Detailid");
        ws.ShowGridLines = false;
        var rows = items.Select(x => x.Row).ToList();
        bool batches = items.Any(x => x.Batch != null);

        string[] hdrs = { "Nimi","Laius mm","Kõrgus mm","Paksus mm",
                           "Kogus","Pindala cm²","Perimeetri mm","Läbistusi",
                           "Kaal kg","Tk hind €","Kokku €","Lõikeaeg min","Materjal" };
        if (batches) hdrs = hdrs.Append("Partii").ToArray();
        WriteHeader(ws, 1, hdrs);

        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; int row = i + 2; bool alt = i % 2 == 1;
            if (batches) SetCell(ws, row, 14, items[i].Batch ?? "", alt);
            SetCell(ws, row, 1, r.Name, alt);
            SetCell(ws, row, 2, Math.Round(r.Width, 2), alt);
            SetCell(ws, row, 3, Math.Round(r.Height, 2), alt);
            SetCell(ws, row, 4, Math.Round(r.Thickness, 2), alt);
            SetCell(ws, row, 5, r.Quantity, alt);
            SetCell(ws, row, 6, Math.Round(r.Area / 100.0, 2), alt);
            SetCell(ws, row, 7, Math.Round(r.Perimeter, 1), alt);
            SetCell(ws, row, 8, r.PierceCount, alt);
            SetCell(ws, row, 9, Math.Round(r.WeightKg, 3), alt);
            SetCell(ws, row, 10, Math.Round(r.UnitPrice, 2), alt);
            SetCell(ws, row, 11, Math.Round(r.TotalPrice, 2), alt);
            SetCell(ws, row, 12, Math.Round(r.CutTimeMin, 2), alt);
            SetCell(ws, row, 13, r.MaterialKey, alt);
        }

        int tot = rows.Count + 2;
        ws.Cell(tot, 1).Value = "KOKKU";
        ws.Cell(tot, 5).Value = rows.Sum(r => r.Quantity);
        ws.Cell(tot, 9).Value = Math.Round(rows.Sum(r => r.WeightKg * r.Quantity), 3);
        ws.Cell(tot, 11).Value = Math.Round(rows.Sum(r => r.TotalPrice), 2);
        ws.Cell(tot, 12).Value = Math.Round(rows.Sum(r => r.CutTimeMin * r.Quantity), 2);
        for (int c = 1; c <= hdrs.Length; c++) ws.Cell(tot, c).Style.Font.Bold = true;

        ws.Columns().AdjustToContents();
        ws.Column(1).Width = Math.Max(ws.Column(1).Width, 20);
    }

    // ── Hinnajaotuse leht ──────────────────────────────────────────────────

    /// <summary>Hinnajaotuse rida: rida koos selle partii masina, gaasi ja töö koguajaga (2.7.31: Batch ≠ null = mitme partiiga fail).</summary>
    private sealed record BreakdownItem(CalcRowItem Row, MachineConfig Machine, string CutGas, JobTimeBreakdown? Job, string? Batch);

    private static void WriteBreakdownSheet(XLWorkbook wb, IReadOnlyList<BreakdownItem> items, AppSettings settings)
    {
        var rows = items.Select(x => x.Row).ToList();
        bool batches = items.Any(x => x.Batch != null);
        var ws = wb.Worksheets.Add("Hinnajaotus");
        ws.ShowGridLines = false;

        // "Operaator €" (TruTops Calculate: aeg × aktiivsusfaktor × tunnihind) on eraldi veerg; tunnihinnata (0 €/h) on väärtus 0.
        // 2.7.16: „Inimfaktor min/tk” ja „Koguaeg min/tk” (JobTime.PerPartShare) lõikeaja järel.
        string[] hdrs = { "Nimi","Materjal €","Jääk €","Lõikamine €",
                           "Gaas €","Kulumaterj €","Operaator €","Üldkulud €","Marginaal €",
                           "Neto €","Ühikuhind €","Kogus","Kokku €",
                           "Lõikeaeg min","Inimfaktor min/tk","Koguaeg min/tk","Kaal kg","Kiirus mm/min","Lõikeaja allikas" };
        if (batches) hdrs = hdrs.Append("Partii").ToArray();
        WriteHeader(ws, 1, hdrs);

        var matMap = SharedState.Materials.ToDictionary(m => m.Key, m => m);
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; int row = i + 2; bool alt = i % 2 == 1;
            var machine = items[i].Machine; var job = items[i].Job;
            CalcResult res = matMap.TryGetValue(r.MaterialKey, out var mat)
                ? PricingService.Calculate(r.Width, r.Height, r.Area, r.Perimeter, r.Thickness, r.PierceCount, r.Quantity, mat, machine, settings, SharedState.Technologies,
                    SharedState.CutTimeCalibration, items[i].CutGas, SharedState.CuttingParameters, Views.CalcPage.ContoursFor(r), SharedState.TruTopsRules)
                : new CalcResult();
            // 2.7.16: lüliti total_time_in_price sees → sama teine käik nagu Kalkulatsiooni tabelis (CalcPage.TotalTime.cs).
            if (mat != null && Views.CalcPage.TryGetPriceExtras(r, machine, job, out double em, out double ep, out double factor, out double blocking))
                res = PricingService.ApplyQuantityCosts(res, r.Quantity, machine, settings, em, ep, factor, blocking);
            var share = job?.PerPartShare(r.Id);
            double humanPiece = share != null && share.Quantity > 0 ? share.HumanMinPerPiece : 0.0;
            double totalPiece = share != null && share.Quantity > 0 ? res.CutTimeMin + share.MachineExtraMinPerPiece + share.HumanMinPerPiece : res.CutTimeMin;

            SetCell(ws, row, 1, r.Name, alt);
            SetCell(ws, row, 2, Math.Round(res.MaterialCostEur, 2), alt);
            SetCell(ws, row, 3, Math.Round(res.RemnantCostEur, 2), alt);
            SetCell(ws, row, 4, Math.Round(res.CutCostEur, 2), alt);
            SetCell(ws, row, 5, Math.Round(res.GasCostEur, 2), alt);
            SetCell(ws, row, 6, Math.Round(res.ConsumablesCostEur, 2), alt);
            SetCell(ws, row, 7, Math.Round(res.OperatorCostEur, 2), alt);
            SetCell(ws, row, 8, Math.Round(res.OverheadEur, 2), alt);
            SetCell(ws, row, 9, Math.Round(res.MarginEur, 2), alt);
            SetCell(ws, row, 10, Math.Round(res.NetCostEur, 2), alt);
            SetCell(ws, row, 11, Math.Round(res.TotalPriceEur, 2), alt);
            SetCell(ws, row, 12, r.Quantity, alt);
            SetCell(ws, row, 13, Math.Round(res.TotalPriceEur * r.Quantity, 2), alt);
            SetCell(ws, row, 14, Math.Round(res.CutTimeMin, 2), alt);
            SetCell(ws, row, 15, Math.Round(humanPiece, 2), alt);
            SetCell(ws, row, 16, Math.Round(totalPiece, 2), alt);
            SetCell(ws, row, 17, Math.Round(res.WeightKg, 3), alt);
            SetCell(ws, row, 18, Math.Round(res.CutSpeedMmMin, 0), alt);
            SetCell(ws, row, 19, res.CutTimeSource, alt);
            if (batches) SetCell(ws, row, 20, items[i].Batch ?? "", alt);
        }
        ws.Columns().AdjustToContents();
    }

    // ── Nesting leht: NestingScrapSheet (kiri v2 – praak % oma veerus, „Praak kokku %”) ─────────────

    // ── Abi ────────────────────────────────────────────────────────────────

    private static void WriteHeader(IXLWorksheet ws, int row, string[] headers)
    {
        for (int c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(row, c + 1);
            cell.Value = headers[c];
            cell.Style.Fill.BackgroundColor = NavyColor;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Font.Bold = true;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }
    }

    private static void SetCell(IXLWorksheet ws, int row, int col, object? val, bool alt)
    {
        var cell = ws.Cell(row, col);
        cell.Value = val switch
        {
            double d => d,
            int n => n,
            _ => val?.ToString() ?? ""
        };
        if (alt) cell.Style.Fill.BackgroundColor = AltRowColor;
    }
}
