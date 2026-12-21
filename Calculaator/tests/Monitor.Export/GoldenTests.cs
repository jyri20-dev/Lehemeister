// Monitori "Table p. 1" kuldfailid (2.7.16 spetsifikatsioon ptk 6.1): kolm deterministlikku sünteetilist tööd kirjutatakse
// mällu (MonitorSheetWriter.Write → XLWorkbook) ja iga lehe iga kasutatud raku aadress, väärtus (invariantne tekst),
// numbrivorming, paksus kiri ja andmetüüp, lisaks ühendatud alad ja veerulaiused, võrreldakse failiga Golden\<nimi>.json.
// Kuldfailid tehti 2.7.15 koodi (c5c875e) peal ja ei sõltu lõikeaja mudelist (ajad on sisendis antud).
// Uuesti genereerimine AINULT keskkonnamuutujaga MONITOR_GOLDEN_UPDATE=1 (kirjutab lähtekausta tests\Monitor.Export\Golden).
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClosedXML.Excel;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using FinestSteelCalculator.Infrastructure.Services;
using FinestSteelCalculator.Infrastructure.Services.Monitor;

internal static class GoldenTests
{
    public const string UpdateVariable = "MONITOR_GOLDEN_UPDATE";

    // ── Sünteetilised sisendid (detailide nimed on väljamõeldud, mitte kliendi omad) ──────────────────────────────
    public static MaterialConfig Material() => new()
    {
        Key = "alumiinium__id55__2__20_aw5754_h22", Name = "2,0 AW5754 H22", Group = "alumiinium",
        Mark = "AW5754 H22", ThicknessMm = 2.0, Density = 2.7,
    };

    public static MachineConfig Machine() => new() { Id = "star12", Name = "Star 12" }; // monitor_code tühi → STAR12

    public static Part MakePart(string id, string name, double w, double h, int qty, double cutMin, double kg, string status, bool hole = false)
    {
        var p = new Part
        {
            Id = id, Name = name, WidthMm = w, HeightMm = h, ThicknessMm = 2.0, Quantity = qty, MaterialKey = Material().Key,
            CutTimeMin = cutMin, WeightKg = kg, CutTimeStatus = status, UnitPrice = 12.34, TotalPrice = 12.34 * qty,
            Outlines = new() { new() { new(0, 0), new(w, 0), new(w, h), new(0, h) } },
        };
        if (hole) { p.Outlines.Add(new() { new(20, 20), new(60, 20), new(60, 60), new(20, 60) }); p.PierceCount = 2; }
        return p;
    }

    public static Part PartA() => MakePart("g1", "KULD-A", 257.69, 200, 5, 0.15, 0.233, CutTimeStatuses.Calibrated);
    public static Part PartB() => MakePart("g2", "KULD-B", 560, 312, 3, 0.5, 0.938, CutTimeStatuses.Uncalibrated, hole: true);
    public static Part PartC() => MakePart("g3", "KULD-C", 2620, 350, 1, 1.25, 4.949, CutTimeStatuses.Ltt);

    /// <summary>Nesting teeb iga eksemplari kohta ühe PlacedPart'i (Quantity = 1 kloon).</summary>
    public static PlacedPart Place(Part p, double x, double y) => new()
    {
        Part = new Part
        {
            Id = p.Id, Name = p.Name, WidthMm = p.WidthMm, HeightMm = p.HeightMm, ThicknessMm = p.ThicknessMm, Quantity = 1,
            MaterialKey = p.MaterialKey, CutTimeMin = p.CutTimeMin, CutTimeStatus = p.CutTimeStatus, WeightKg = p.WeightKg,
            UnitPrice = p.UnitPrice, Outlines = p.Outlines, PierceCount = p.PierceCount,
        },
        X = x, Y = y, Width = p.WidthMm, Height = p.HeightMm,
    };

    /// <summary>Leht 1 (A, A, B) lõigatakse 2×, leht 2 (A, B, C) 1× → A 5, B 3, C 1.</summary>
    public static List<NestSheet> Sheets()
    {
        Part a = PartA(), b = PartB(), c = PartC();
        return new List<NestSheet>
        {
            new() { Index = 0, Width = 3000, Height = 1500, RepeatCount = 2, SheetName = "3000×1500",
                    PlacedParts = new() { Place(a, 0, 0), Place(a, 300, 0), Place(b, 0, 300) } },
            new() { Index = 1, Width = 3000, Height = 1500, RepeatCount = 1, SheetName = "3000×1500",
                    PlacedParts = new() { Place(a, 0, 0), Place(b, 300, 0), Place(c, 0, 400) } },
        };
    }

    /// <summary>Kalkulatsiooni rida nii, nagu NestingXlsxExportService.Prepare selle annab (CalcRowItem.ToPart).</summary>
    public static Part CalcRow(Part p, int qty) => new()
    {
        Id = p.Id, Name = p.Name, Quantity = qty, MaterialKey = p.MaterialKey, ThicknessMm = p.ThicknessMm, WidthMm = p.WidthMm,
        HeightMm = p.HeightMm, CutTimeMin = p.CutTimeMin, CutTimeStatus = p.CutTimeStatus, WeightKg = p.WeightKg, UnitPrice = p.UnitPrice,
        Outlines = p.Outlines, PierceCount = p.PierceCount,
    };

    public static List<Part> CalcRowsFull() => new() { CalcRow(PartA(), 5), CalcRow(PartB(), 3), CalcRow(PartC(), 1) };

    /// <summary>Osaline: B kalkulatsioonis 4 (nestis 3) ja D on ainult kalkulatsioonis.</summary>
    public static List<Part> CalcRowsPartial() => new()
    {
        CalcRow(PartA(), 5), CalcRow(PartB(), 4), CalcRow(PartC(), 1),
        new Part { Id = "g4", Name = "KULD-D", Quantity = 2, MaterialKey = Material().Key, ThicknessMm = 2.0, WidthMm = 100, HeightMm = 100,
                   CutTimeMin = 0.1, CutTimeStatus = CutTimeStatuses.Calibrated, WeightKg = 0.054 },
    };

    /// <summary>Kolm kuldtööd: nimi → uus töö (iga kutse annab värske, muutmata töö).</summary>
    public static IReadOnlyList<(string Name, Func<MonitorSheetJob> Build)> Jobs()
    {
        var materials = new List<MaterialConfig> { Material() };
        return new (string, Func<MonitorSheetJob>)[]
        {
            ("from_parts", () => MonitorSheetWriter.FromParts(new[] { PartA(), PartB(), PartC() }, null, materials, Machine(), "Test OÜ")),
            ("from_nest_full", () => MonitorSheetWriter.FromNest(Sheets(), CalcRowsFull(), materials, Machine(), "Test OÜ")),
            ("from_nest_partial", () => MonitorSheetWriter.FromNest(Sheets(), CalcRowsPartial(), materials, Machine(), "")),
        };
    }

    // ── Kuldfaili kuju ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Töövihiku kanooniline JSON: lehed järjekorras, rakud rea ja veeru järgi, võtmed tähestiku järgi, "\n" reavahetus.</summary>
    public static string Dump(string jobName, IXLWorkbook wb, MonitorSheetResult? result)
    {
        var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("job", jobName);
            if (result != null)
            {
                w.WriteStartObject("result");
                w.WriteBoolean("is_partial", result.IsPartial);
                w.WriteNumber("part_count", result.PartCount);
                w.WriteNumber("row_count", result.RowCount);
                w.WriteNumber("sheet_row_count", result.SheetRowCount);
                w.WriteEndObject();
            }
            w.WriteStartArray("worksheets");
            foreach (var ws in wb.Worksheets.OrderBy(s => s.Position))
            {
                w.WriteStartObject();
                w.WriteStartArray("cells");
                foreach (var cell in ws.CellsUsed().OrderBy(c => c.Address.RowNumber).ThenBy(c => c.Address.ColumnNumber))
                {
                    w.WriteStartObject();
                    w.WriteString("address", cell.Address.ToString());
                    w.WriteBoolean("bold", cell.Style.Font.Bold);
                    w.WriteString("data_type", cell.DataType.ToString());
                    w.WriteString("number_format", cell.Style.NumberFormat.Format);
                    w.WriteString("value", cell.Value.ToString(CultureInfo.InvariantCulture));
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartObject("column_widths");
                int lastColumn = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
                for (int col = 1; col <= lastColumn; col++)
                    w.WriteNumber(XLHelper.GetColumnLetterFromNumber(col), ws.Column(col).Width);
                w.WriteEndObject();
                w.WriteStartArray("merged_ranges");
                foreach (var range in ws.MergedRanges.Select(r => r.RangeAddress.ToString()).OrderBy(s => s, StringComparer.Ordinal))
                    w.WriteStringValue(range);
                w.WriteEndArray();
                w.WriteString("name", ws.Name);
                w.WriteBoolean("show_grid_lines", ws.ShowGridLines);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Normalize(Encoding.UTF8.GetString(buffer.ToArray())) + "\n";
    }

    public static string Normalize(string text) => text.Replace("\r\n", "\n").TrimEnd('\n', '\r', ' ');

    /// <summary>Kirjutab töö mällu ja tagastab kanoonilise JSON-i.</summary>
    public static string DumpJob(string jobName, MonitorSheetJob job)
    {
        using var wb = new XLWorkbook();
        var result = MonitorSheetWriter.Write(wb, job);
        return Dump(jobName, wb, result);
    }

    public static bool UpdateRequested => Environment.GetEnvironmentVariable(UpdateVariable) == "1";

    /// <summary>Lähtekausta Golden (kompileerimise hetke tee) – ainult uuendusrežiimis.</summary>
    private static string SourceGoldenDir([CallerFilePath] string sourceFile = "")
        => Path.Combine(Path.GetDirectoryName(sourceFile)!, "Golden");

    /// <summary>Väljundkausta Golden (csproj kopeerib Golden\*.json).</summary>
    public static string ExpectedGolden(string jobName)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", jobName + ".json"), Encoding.UTF8);

    /// <summary>Esimene erinev rida (vea kirjelduseks).</summary>
    public static string FirstDifference(string expected, string actual)
    {
        var e = Normalize(expected).Split('\n');
        var a = Normalize(actual).Split('\n');
        for (int i = 0; i < Math.Max(e.Length, a.Length); i++)
        {
            string el = i < e.Length ? e[i] : "<puudub>";
            string al = i < a.Length ? a[i] : "<puudub>";
            if (el != al) return $"rida {i + 1}: oodatud «{el.Trim()}», saadud «{al.Trim()}»";
        }
        return "erinevust pole";
    }

    /// <summary>Kuldfailide kontroll: iga töö väljund = Golden\&lt;nimi&gt;.json (või uuendus MONITOR_GOLDEN_UPDATE=1 korral).</summary>
    public static void Run(Action<bool, string> check)
    {
        foreach (var (name, build) in Jobs())
        {
            string actual = DumpJob(name, build());
            if (UpdateRequested)
            {
                string dir = SourceGoldenDir();
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, name + ".json"), actual, new UTF8Encoding(false));
                check(true, $"kuldfail {name}.json UUENDATUD lähtekaustas ({UpdateVariable}=1)");
                continue;
            }
            string expected = ExpectedGolden(name);
            check(Normalize(expected) == Normalize(actual), $"kuldfail {name}.json: xlsx rakud, vormingud, laiused identsed ({FirstDifference(expected, actual)})");
            // Sama töö teist korda: väljund on deterministlik.
            check(DumpJob(name, build()) == actual, $"kuldfail {name}: sama sisend annab sama väljundi");
        }
    }

    // ── 2.7.16: inimfaktor Monitoris (ptk 6.3) ja IMonitorExporter (ptk 6.4) kuldfailide vastu ─────────────────────────

    /// <summary>Rakud aadressi järgi: (andmetüüp, vorming, väärtus, paksus).</summary>
    public static Dictionary<string, (string Type, string Format, string Value, bool Bold)> Cells(IXLWorkbook wb)
        => wb.Worksheet(MonitorSheetWriter.SheetName).CellsUsed().ToDictionary(c => c.Address.ToString()!,
            c => (c.DataType.ToString(), c.Style.NumberFormat.Format, c.Value.ToString(CultureInfo.InvariantCulture), c.Style.Font.Bold));

    static string Num1(double value) => value.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>NestingXlsxExportService.Prepare otsus: lüliti human_factor_in_monitor sees → uus overload, väljas → ei midagi.</summary>
    static void PrepareLike(MonitorSheetJob job, bool humanFactorInMonitor, MachineConfig? machine, HumanFactorConfig? cfg)
    {
        if (humanFactorInMonitor) MonitorSheetWriter.ApplyHumanFactor(job, machine, cfg);
    }

    public static async Task RunHumanFactorAndExporterAsync(Action<bool, string> check)
    {
        if (UpdateRequested) return; // uuendusrežiimis ainult kuldfailid
        var materials = new List<MaterialConfig> { Material() };
        var confirmed = HumanFactorConfig.Defaults();
        confirmed.UpdatedBy = "test";
        var unconfirmed = HumanFactorConfig.Defaults();
        // 2.7.15 käsitsemisajad (4 min lehe kohta + 30 s tüki kohta) star12-l.
        MachineConfig HandlingMachine() => new() { Id = "star12", Name = "Star 12", HandlingSheetLoadMin = 1, HandlingSheetUnloadMin = 2,
            HandlingTableCleanMin = 0.5, HandlingPalletChangeMin = 0.5, HandlingPerPartS = 30 };
        var legacyCfg = HumanFactorConfig.Defaults();
        legacyCfg.UpdatedBy = "test";
        HumanFactorRepository.Migrate(legacyCfg, new[] { HandlingMachine() });

        foreach (var (name, build) in Jobs())
        {
            string golden = Normalize(ExpectedGolden(name));

            // Lüliti väljas → ApplyHumanFactor'it ei kutsuta: identne kuldfailiga (ka kinnitatud seadistuse ja käsitsemisaegadega).
            var off = build();
            PrepareLike(off, false, HandlingMachine(), confirmed);
            check(Normalize(DumpJob(name, off)) == golden && off.HumanFactorMin == 0, $"inimfaktor {name}: human_factor_in_monitor väljas → identne kuldfailiga");

            // Sees, cfg == null → 2.7.15 (vana overload): handling 0 → identne; handling seatud → sama mis vana overload.
            var nullCfg = build();
            PrepareLike(nullCfg, true, Machine(), null);
            check(Normalize(DumpJob(name, nullCfg)) == golden && nullCfg.HumanFactorMin == 0 && !nullCfg.Warnings.Any(w => w.Contains("Inimfaktor")),
                $"inimfaktor {name}: sees, cfg == null, masina handling 0 → identne kuldfailiga (2.7.15)");
            var viaNew = build();
            var viaOld = build();
            double addedNew = MonitorSheetWriter.ApplyHumanFactor(viaNew, HandlingMachine(), null);
            double addedOld = MonitorSheetWriter.ApplyHumanFactor(viaOld, HandlingMachine());
            check(addedNew == addedOld && addedOld > 0 && DumpJob(name, viaNew) == DumpJob(name, viaOld) && viaNew.Warnings.SequenceEqual(viaOld.Warnings),
                $"inimfaktor {name}: sees, cfg == null, handling seatud → täpselt vana overload ({Num1(addedOld)} min)");
            var viaLegacy = build();
            double addedLegacy = MonitorSheetWriter.ApplyHumanFactor(viaLegacy, HandlingMachine(), legacyCfg);
            check(addedLegacy == addedOld && DumpJob(name, viaLegacy) == DumpJob(name, viaOld) && viaLegacy.Warnings.SequenceEqual(viaOld.Warnings),
                $"inimfaktor {name}: sees, masin legacy-režiimis → täpselt vana overload (2.7.15)");
            var noMachine = build();
            check(MonitorSheetWriter.ApplyHumanFactor(noMachine, null, confirmed) == 0 && Normalize(DumpJob(name, noMachine)) == golden,
                $"inimfaktor {name}: masin valimata → midagi ei lisata");
            // Migratsioon tegemata (star12 plokk ilma mode'ita, masinal handling_* > 0, nt masin lisati pärast laadimist) → 2.7.15.
            var viaPending = build();
            double addedPendingMigration = MonitorSheetWriter.ApplyHumanFactor(viaPending, HandlingMachine(), confirmed);
            check(confirmed.IsMigrationPending(HandlingMachine()) && addedPendingMigration == addedOld && DumpJob(name, viaPending) == DumpJob(name, viaOld)
                  && viaPending.Warnings.SequenceEqual(viaOld.Warnings),
                $"inimfaktor {name}: sees, migratsioon tegemata (handling_* > 0, plokk ilma mode'ita) → täpselt vana overload");

            // Sees, kaalupõhine, kinnitamata → identne kuldfailiga + hoiatus.
            var pending = build();
            int warningsBefore = pending.Warnings.Count;
            double addedPending = MonitorSheetWriter.ApplyHumanFactor(pending, Machine(), unconfirmed);
            check(addedPending == 0 && pending.HumanFactorMin == 0 && Normalize(DumpJob(name, pending)) == golden
                  && pending.Warnings.Count == warningsBefore + 1 && pending.Warnings[^1] == "Inimfaktor kinnitamata, Monitori ei lisatud",
                $"inimfaktor {name}: sees, kaalupõhine kinnitamata → identne kuldfailiga + hoiatus „Inimfaktor kinnitamata, Monitori ei lisatud”");

            // Sees, kaalupõhine kinnitatud → iga D kasvab HumanMinPerPiece võrra, C = D × kogus, muud rakud identsed.
            var baseJob = build();
            var applied = build();
            double added = MonitorSheetWriter.ApplyHumanFactor(applied, Machine(), confirmed);
            var calcParts = name == "from_parts" ? null : name == "from_nest_full" ? CalcRowsFull() : CalcRowsPartial();
            // Sõltumatu arvutus JobTime'iga: nesti töö JobInput.FromNest (kalkulatsiooni read), nestita töö FromParts ekspordi ridadest.
            var expectedInput = calcParts != null
                ? JobInput.FromNest(Sheets(), calcParts, materials, null)
                : JobInput.FromParts(baseJob.Parts.Select(p => new Part { Id = p.Id, Name = p.Name, MaterialKey = p.MaterialKey, ThicknessMm = p.ThicknessMm,
                    Quantity = p.Quantity, CutTimeMin = p.CutTimeMin, WeightKg = p.WeightKg, WidthMm = 0, HeightMm = 0 }), materials, null);
            var breakdown = JobTime.Compute(expectedInput, Machine(), confirmed);
            using var wbBase = new XLWorkbook();
            using var wbApplied = new XLWorkbook();
            MonitorSheetWriter.Write(wbBase, baseJob);
            var appliedResult = MonitorSheetWriter.Write(wbApplied, applied);
            var before = Cells(wbBase);
            var after = Cells(wbApplied);
            var ws = wbBase.Worksheet(MonitorSheetWriter.SheetName);
            var machineRows = ws.CellsUsed().Where(c => c.Address.ColumnNumber == 2 && c.GetText().StartsWith("20 / Operation")).Select(c => c.Address.RowNumber).ToList();
            bool dOk = true, otherOk = before.Keys.SequenceEqual(after.Keys);
            double sumAdded = 0;
            var details = new List<string>();
            for (int i = 0; i < baseJob.Parts.Count; i++)
            {
                var line = baseJob.Parts[i];
                int row = machineRows[i];
                double share = breakdown.PerPartShare(line.Id).HumanMinPerPiece;
                double d = line.CutTimeMin + share;
                int qty = Math.Max(1, line.Quantity);
                sumAdded += share * qty;
                string expectedD = MonitorSheetWriter.Num(d);
                string expectedC = MonitorSheetWriter.Num(d * qty);
                dOk &= share > 0 && after[$"D{row}"].Value == expectedD && after[$"C{row}"].Value == expectedC
                       && after[$"D{row}"].Type == "Text" && after[$"D{row}"].Format == "@"
                       && Math.Abs(applied.Parts[i].CutTimeMin - d) < 1e-12;
                details.Add($"{line.Name} D {before[$"D{row}"].Value} → {after[$"D{row}"].Value}, C {after[$"C{row}"].Value}");
            }
            var changed = before.Keys.Where(k => before[k] != after[k]).ToList();
            otherOk &= changed.All(k => (k.StartsWith("C") || k.StartsWith("D")) && machineRows.Contains(int.Parse(k[1..])));
            check(dOk && otherOk && Math.Abs(added - sumAdded) < 1e-9 && Math.Abs(applied.HumanFactorMin - added) < 1e-12,
                $"inimfaktor {name}: kinnitatud → D += HumanMinPerPiece, C = D × kogus, muud rakud identsed ({string.Join("; ", details)})");
            check(appliedResult.RowCount == baseJob.Sheets.Sum(sh => Math.Max(1, sh.RepeatCount)) + 3 * baseJob.Parts.Count
                  && applied.Warnings[^1].StartsWith($"Inimfaktor lisatud Monitori aegadesse ({Num1(added)} min); ajad ei võrdu TruTopsiga")
                  && (name == "from_parts") == applied.Warnings[^1].Contains("lehtede arv hinnanguline"),
                $"inimfaktor {name}: kinnitatud → struktuur muutumatu, hoiatus nagu 2.7.15 (nestita: lehtede hinnang): {applied.Warnings[^1]}");
            double withMachineSide = baseJob.Parts.Sum(p => (breakdown.PerPartShare(p.Id).HumanMinPerPiece + breakdown.PerPartShare(p.Id).MachineExtraMinPerPiece) * Math.Max(1, p.Quantity));
            check(withMachineSide > added + 1e-6, $"inimfaktor {name}: masinapoolset osa (seadistus, lehe tsükkel) ei lisata (K6): {Num1(added)} < {Num1(withMachineSide)} min");
        }

        // Kalkulatsiooni eksport (FromParts) osalise nestiga, kinnitatud: nestis puuduv rida saab ainult detaili osa ja hoiatus ütleb
        // seda nagu 2.7.15 („N detailil lehe käsitsemine arvestamata”); JobTime'i „lehe tsükkel” hoiatust Monitori ei tule.
        {
            Part a = PartA(), b = PartB();
            List<NestSheet> PartialSheets() => new() { new() { Index = 0, Width = 3000, Height = 1500, RepeatCount = 1, SheetName = "3000×1500",
                PlacedParts = new() { Place(a, 0, 0), Place(a, 300, 0) } } };
            MonitorSheetJob PartialJob() => MonitorSheetWriter.FromParts(new[] { CalcRow(a, 2), CalcRow(b, 3) }, PartialSheets(), materials, Machine(), "Test OÜ");
            var partialNew = PartialJob();
            double addedPartial = MonitorSheetWriter.ApplyHumanFactor(partialNew, Machine(), confirmed);
            // Sõltumatu arvutus: nesti detailid FromNest'iga, nestis puuduv rida lisatakse eraldi (kogus = rea kogus).
            var partialInput = JobInput.FromNest(PartialSheets(), new[] { CalcRow(a, 2), CalcRow(b, 3) }, materials, null);
            partialInput.Parts.Add(JobPartInput.From(CalcRow(b, 3), 3, materials, null, null));
            var partialBreakdown = JobTime.Compute(partialInput, Machine(), confirmed);
            double shareB = partialBreakdown.PerPartShare(b.Id).HumanMinPerPiece;
            double shareA = partialBreakdown.PerPartShare(a.Id).HumanMinPerPiece;
            string last = partialNew.Warnings[^1];
            check(partialNew.IsPartial && addedPartial > 0 && partialBreakdown.PartsNotNested.SequenceEqual(new[] { b.Id })
                  && last.StartsWith($"Inimfaktor lisatud Monitori aegadesse ({Num1(addedPartial)} min); ajad ei võrdu TruTopsiga")
                  && last.Contains("; 1 detailil lehe käsitsemine arvestamata (nesting puudub")
                  && !partialNew.Warnings.Any(w => w.Contains("lehe tsükkel on arvestamata")),
                $"inimfaktor FromParts + osaline nest, kinnitatud → hoiatus „1 detailil lehe käsitsemine arvestamata” nagu 2.7.15: {last}");
            var lineA = partialNew.Parts.Single(p => p.Id == a.Id);
            var lineB = partialNew.Parts.Single(p => p.Id == b.Id);
            check(shareB > 0 && shareA > shareB && Math.Abs(lineB.CutTimeMin - (b.CutTimeMin + shareB)) < 1e-12 && Math.Abs(lineA.CutTimeMin - (a.CutTimeMin + shareA)) < 1e-12
                  && Math.Abs(addedPartial - (2 * shareA + 3 * shareB)) < 1e-9 && partialBreakdown.Sheets.Count == 1,
                $"inimfaktor FromParts + osaline nest: nestis puuduv rida saab ainult detaili ja töö ühise osa ({Num1(shareB)} < {Num1(shareA)} min/tk)");
            var partialOld = PartialJob();
            MonitorSheetWriter.ApplyHumanFactor(partialOld, HandlingMachine());
            check(partialOld.Warnings[^1].Contains("; 1 detailil lehe käsitsemine arvestamata (nesting puudub, lisatud ainult detaili käsitsemine)"),
                "inimfaktor FromParts + osaline nest, 2.7.15 overload: sama hoiatus (võrdlus)");

            // Arvutuse hoiatused (nt tundmatu tihedus) jõuavad Monitori hoiatustesse enne kokkuvõtet.
            var unknownMaterial = MonitorSheetWriter.FromNest(Sheets(), CalcRowsFull(), new List<MaterialConfig>(), Machine(), "Test OÜ");
            double addedUnknown = MonitorSheetWriter.ApplyHumanFactor(unknownMaterial, Machine(), confirmed);
            int densityIndex = unknownMaterial.Warnings.FindIndex(w => w.StartsWith("Inimfaktor: Materjali tihedus teadmata", StringComparison.Ordinal));
            check(addedUnknown > 0 && densityIndex >= 0 && densityIndex < unknownMaterial.Warnings.Count - 1
                  && unknownMaterial.Warnings[^1].StartsWith("Inimfaktor lisatud Monitori aegadesse"),
                "inimfaktor kinnitatud: JobTime'i hoiatus (tundmatu tihedus) Monitori hoiatustes, kokkuvõte viimane: " + string.Join(" | ", unknownMaterial.Warnings));
        }

        // ── IMonitorExporter: fail = 2.7.15 NestingXlsxExportService.Export fail (rakkude kaupa) ──────────────────────────
        IMonitorExporter exporter = new MonitorXlsxFileExporter();
        var settings = new AppSettings();
        check(exporter.Id == "xlsx-file" && exporter.DisplayName == "Monitori xlsx fail (Table p. 1)" && exporter.IsAvailable(settings),
            "IMonitorExporter: xlsx-file „Monitori xlsx fail (Table p. 1)”, alati kasutatav");
        var implementations = typeof(IMonitorExporter).Assembly.GetTypes().Where(t => typeof(IMonitorExporter).IsAssignableFrom(t) && !t.IsInterface).ToList();
        check(implementations.Count == 1 && implementations[0] == typeof(MonitorXlsxFileExporter),
            "IMonitorExporter: ainus teostus on MonitorXlsxFileExporter (API-teostust pole, midagi ei saadeta)");
        string dir = Path.Combine(Path.GetTempPath(), $"monitor-exporter-{Guid.NewGuid():N}");
        try
        {
            foreach (var (name, build) in Jobs())
            {
                string newFile = Path.Combine(dir, "uus", name + ".xlsx");
                string oldFile = Path.Combine(dir, "vana", name + ".xlsx");
                var job = build();
                var exported = await exporter.ExportAsync(job, new MonitorExportTarget(newFile));
                // 2.7.15 NestingXlsxExportService.Export samm-sammult.
                MonitorSheetResult oldResult;
                using (var wb = new XLWorkbook())
                {
                    oldResult = MonitorSheetWriter.Write(wb, build());
                    Directory.CreateDirectory(Path.GetDirectoryName(oldFile)!);
                    wb.SaveAs(oldFile);
                }
                using var newWb = new XLWorkbook(newFile);
                using var oldWb = new XLWorkbook(oldFile);
                string newDump = Dump(name, newWb, oldResult);
                string oldDump = Dump(name, oldWb, oldResult);
                check(exported.Success && exported.Rows == oldResult.RowCount && exported.Location == newFile && exported.Warnings.SequenceEqual(oldResult.Warnings),
                    $"IMonitorExporter {name}: Success, ridu {exported.Rows}, hoiatused ja asukoht");
                check(newDump == oldDump && newWb.Worksheets.Count == 1 && Cells(newWb).SequenceEqual(Cells(oldWb)),
                    $"IMonitorExporter {name}: fail = 2.7.15 Export fail rakkude kaupa ({FirstDifference(oldDump, newDump)})");
                check(Normalize(newDump) == Normalize(ExpectedGolden(name)), $"IMonitorExporter {name}: salvestatud fail = kuldfail ({FirstDifference(ExpectedGolden(name), newDump)})");
                var sync = new MonitorXlsxFileExporter().WriteFile(build(), Path.Combine(dir, "sync", name + ".xlsx"));
                check(sync.RowCount == oldResult.RowCount && sync.SheetRowCount == oldResult.SheetRowCount && sync.PartCount == oldResult.PartCount
                      && sync.IsPartial == oldResult.IsPartial && sync.Warnings.SequenceEqual(oldResult.Warnings),
                    $"MonitorXlsxFileExporter.WriteFile {name}: sama MonitorSheetResult mis 2.7.15 (NestingXlsxExportService.Export signatuur muutmata)");
            }
            var noPath = await exporter.ExportAsync(Jobs()[0].Build(), new MonitorExportTarget(null));
            check(!noPath.Success && noPath.Location == null && noPath.Warnings[^1].Contains("tee puudub"), "IMonitorExporter: tee puudub → Success false, hoiatus");
            string blocker = Path.Combine(dir, "fail-mitte-kaust");
            File.WriteAllText(blocker, "x");
            var failed = await exporter.ExportAsync(Jobs()[0].Build(), new MonitorExportTarget(Path.Combine(blocker, "x.xlsx")));
            check(!failed.Success && failed.Warnings[^1].StartsWith("Monitori xlsx faili ei saanud kirjutada"), "IMonitorExporter: kirjutamise viga → Success false, põhjus hoiatustes");
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }
}
