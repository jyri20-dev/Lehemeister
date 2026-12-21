using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FinestSteelCalculator.Core.Models;

namespace FinestSteelCalculator.Infrastructure.Services.Lst;

/// <summary>Impordi valikud: alates kuupäevast (programmi EINRICHTEPLAN_INFO.Datum), masinad (LTT grupp + võimsus; tühi = kõik),
/// veerunimed (null = TruTopsi rpt standardveerud <see cref="LstLttImporter.StandardColumns"/>).</summary>
public sealed class LstImportOptions
{
    public DateTime? Since { get; set; }
    /// <summary>(grupp, võimsus W) paarid; tühi = kõik leitud masinad. Masin tuvastatakse LTT_STAMM.Maschinentyp + Lasernennleistung järgi.</summary>
    public List<(string Group, int PowerW)> Machines { get; set; } = new();
    /// <summary>rpt veerunimed (nt cutting_parameters.json ColumnNames); null = <see cref="LstLttImporter.StandardColumns"/>.</summary>
    public string[]? TemplateColumns { get; set; }
    /// <summary>Paralleelsete failide arv (≤ 0 = protsessorite arv).</summary>
    public int MaxParallelism { get; set; }
}

/// <summary>Impordi aruanne: failid, programmid, grupiti tabelid ja kuupäevad, vahele jäetud failid põhjusega.</summary>
public sealed class LstImportReport
{
    public int FilesScanned { get; set; }
    public long BytesRead { get; set; }
    public int ProgramsRead { get; set; }
    public int ProgramsSkippedSince { get; set; }
    public int ProgramsSkippedMachine { get; set; }
    public int ProgramsWithoutLtt { get; set; }
    /// <summary>Programmid (EINRICHTEPLAN_INFO / SHEET_TECH / LTT_STAMM / LEAD_IN tabelitega), kus vähemalt üks importija väli on
    /// tabelis olemas id järgi, aga teise nimega kui kanooniline (TruTopsi väljaannete nimevariandid; nimepõhine lugeja ei leiaks
    /// neid, id järgi loetakse).</summary>
    public int ProgramsWithNameVariants { get; set; }
    /// <summary>Variantnimed: „TABEL id N: tegelik nimi” → programmide arv.</summary>
    public SortedDictionary<string, int> NameVariants { get; } = new(StringComparer.Ordinal);
    public List<(string File, string Reason)> SkippedFiles { get; } = new();
    public List<LstGroupSummary> Groups { get; } = new();

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Faile: {FilesScanned} ({BytesRead / 1024.0 / 1024.0:0.0} MB), programme loetud: {ProgramsRead}, " +
                      $"vahele jäetud: kuupäev {ProgramsSkippedSince}, masin {ProgramsSkippedMachine}, LTT_STAMM puudub {ProgramsWithoutLtt}");
        if (ProgramsWithNameVariants > 0)
            sb.AppendLine($"Veerunimede variandid (loetud id järgi): {ProgramsWithNameVariants} programmi, {NameVariants.Count} erinevat nime");
        foreach (var g in Groups)
            sb.AppendLine($"  {g.Group} {g.PowerW} W{(g.MachineId.Length > 0 ? " (" + g.MachineId + ")" : "")}: {g.Tables} tabelit, {g.Programs} programmi, " +
                          $"{(g.FirstDate is { } a ? a.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "?")} … {(g.LastDate is { } b ? b.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "?")}");
        if (SkippedFiles.Count > 0)
        {
            sb.AppendLine($"Vahele jäetud faile: {SkippedFiles.Count}");
            foreach (var (f, r) in SkippedFiles) sb.AppendLine($"  {f}: {r}");
        }
        return sb.ToString();
    }
}

/// <summary>Grupi (masina) kokkuvõte impordiaruandes.</summary>
public sealed record LstGroupSummary(string Group, int PowerW, string MachineId, int Tables, int Programs, DateTime? FirstDate, DateTime? LastDate);

/// <summary>
/// Masina LTT tabel TruTopsi .LST-failidest (spetsifikatsioon 2.7.16 ptk 1.3.5 ja 8.1; tööriist tools\LttFromLst, laine 2 Seadete nupp).
/// Iga programmi (BD…ED) LTT_STAMM-i read → üks rida (grupp, võimsus, tabeli nimi) kohta, väärtused uusimast programmist
/// (EINRICHTEPLAN_INFO.Datum), <see cref="CuttingParameterRow.PracticeCount"/> = programmide arv, Id = 9 000 000 + n,
/// fs_source = "LST". Veerud rpt kujul (koma komakohaks, torkeajad ms), et <see cref="CuttingParameterRow.FromRaw"/> ja
/// <see cref="LttCutTimeModel"/> kasutaksid neid nagu rpt-ridu. Masin tuvastatakse LTT_STAMM.Maschinentyp + Lasernennleistung
/// järgi (mitte kausta järgi). Veerud leitakse LST veeru <b>id</b> järgi (<see cref="LstColumnIds"/>; nimi on tagavara), seega
/// loetakse ka TruTopsi väljaannete nimevariandid („PCS-EINS-N Zeit”, „LT_EINST_NOR_ZEIT_PCS”, ingliskeelsed nimed); neid
/// programme loendab <see cref="LstImportReport.ProgramsWithNameVariants"/>. Allikaid ainult loetakse; väljund on kohalik
/// ltt_lst.json (.gitignore-is, proprietaarne).
/// </summary>
public static class LstLttImporter
{
    public const int IdBase = 9_000_000;
    public const string SourceLst = "LST";

    /// <summary>TruTopsi LTT rpt ekspordi 86 veergu (loikeparameetrid.rpt päis).</summary>
    public static readonly string[] StandardColumns =
    {
        "m_id", "m_bezeichnung", "m_gruppe", "m_laserLeistung", "m_werkstoffName", "m_werkstoff_id", "m_blechdicke", "m_linsenBrennweite",
        "m_duesenDurchmesser", "m_gasspuehlzeit_eins_schn", "m_gasspuehlzeit_schn_eins", "m_schnBeschleuRed", "m_schnBeschleu", "m_schneidgas_id",
        "m_schnittspalt_GK", "m_schnLeistung_GK", "m_schnVorschub_GK", "m_schnDuesenAbstand_GK", "m_schnGasdruck_GK", "m_schnLeistungRed_GK",
        "m_schnVorschubRed_GK", "m_schnDuesenAbstandRed_GK", "m_schnGasdruckRed_GK", "m_schnittspalt_MK", "m_schnLeistung_MK", "m_schnVorschub_MK",
        "m_schnDuesenAbstand_MK", "m_schnGasdruck_MK", "m_schnLeistungRed_MK", "m_schnVorschubRed_MK", "m_schnDuesenAbstandRed_MK", "m_schnGasdruckRed_MK",
        "m_schnittspalt_KK", "m_schnLeistung_KK", "m_schnVorschub_KK", "m_schnDuesenAbstand_KK", "m_schnGasdruck_KK", "m_schnLeistungRed_KK",
        "m_schnVorschubRed_KK", "m_schnDuesenAbstandRed_KK", "m_schnGasdruckRed_KK", "m_einstTNorm", "m_einstDuesenAbstand", "m_einstGasNorm_id",
        "m_einstGasdruckNorm", "m_einstTPCS", "m_einstTRed", "m_einstDuesenAbstandRed", "m_einstGasRed_id", "m_einstGasdruckRed", "m_abdPunktZeit",
        "m_abdDuesenAbstand", "m_abdLeistung", "m_abdVorschub", "m_abdGas_id", "m_abdGasdruck", "m_kennzDuesenAbstand", "m_kennzLeistung",
        "m_kennzVorschub", "m_kennzGas_id", "m_kennzGasdruck", "m_koeDuesenAbstandGeo", "m_koeLeistung", "m_koeVorschubGeo", "m_koeGasGeo_id",
        "m_koeGasdruckGeo", "m_koePunktZeit", "m_koeDuesenAbstandPkt", "m_koeGasPkt_id", "m_koeGasdruckPkt", "m_beschlSonder", "m_einstTSprintLas",
        "m_einstDuesenAbstandPCS", "m_einstGasPCS_id", "m_einstGasdruckPCS", "m_einstTPCSRed", "m_einstDuesenAbstandPCSRed", "m_einstGasPCSRed_id",
        "m_einstGasdruckPCSRed", "m_laserOnly", "m_istInch", "m_ltt_variante", "m_einstTPCS_Tops", "m_einstTPCSRed_Tops", "m_materialStandard", "m_isTubeLtt",
    };

    /// <summary>FinEsti masinad LTT grupi ja võimsuse järgi (TC44/24000 → laser1, TC41/8000 → disc; spetsifikatsioon ptk 1.3.5).</summary>
    public static readonly IReadOnlyDictionary<string, (string Group, int PowerW)> KnownMachines = new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase)
    {
        ["laser1"] = ("TC44", 24000),
        ["disc"] = ("TC41", 8000),
        ["fiiber"] = ("TC41", 6000),
    };

    /// <summary>Masina id grupi ja võimsuse järgi (<see cref="KnownMachines"/>); tundmatu → tühi.</summary>
    public static string MachineIdFor(string group, int powerW)
        => KnownMachines.FirstOrDefault(kv => string.Equals(kv.Value.Group, group, StringComparison.OrdinalIgnoreCase) && kv.Value.PowerW == powerW).Key ?? string.Empty;

    private static readonly HashSet<string> WantedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "EINRICHTEPLAN_INFO", "SHEET_TECH", "LTT_STAMM", "LEAD_IN",
    };

    /// <summary>Loeb kaustad (rekursiivselt *.LST) ja ehitab LST-tabeli; vigased failid ja loetamatud (alam)kaustad → aruandesse
    /// (<see cref="LstImportReport.SkippedFiles"/>), import jätkub.</summary>
    public static (CuttingParameterTable Table, LstImportReport Report) Import(IEnumerable<string> folders, LstImportOptions? options = null)
    {
        options ??= new LstImportOptions();
        var report = new LstImportReport();
        var files = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            if (File.Exists(folder)) { files.Add(Path.GetFullPath(folder)); continue; }
            if (!Directory.Exists(folder)) { report.SkippedFiles.Add((folder, "kausta ei ole")); continue; }
            CollectLstFiles(folder, files, report.SkippedFiles);
        }
        var fileList = files.ToList();
        var perFile = new ProgramUse[fileList.Count][];
        var errors = new ConcurrentBag<(int Index, string File, string Reason)>();
        var variantNames = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        long bytes = 0;
        int skippedSince = 0, skippedMachine = 0, noLtt = 0, programs = 0, withVariants = 0;
        var machineFilter = options.Machines.Select(m => (G: m.Group.Trim().ToUpperInvariant(), m.PowerW)).ToHashSet();
        Parallel.For(0, fileList.Count, new ParallelOptions { MaxDegreeOfParallelism = options.MaxParallelism > 0 ? options.MaxParallelism : Environment.ProcessorCount }, i =>
        {
            string path = fileList[i];
            var uses = new List<ProgramUse>();
            try
            {
                Interlocked.Add(ref bytes, new FileInfo(path).Length);
                var sections = LstFileReader.ReadFile(path, WantedTables);
                int programsInFile = 0;
                for (int si = 0; si < sections.Count; si++)
                {
                    var s = sections[si];
                    var info = s.FirstRow("EINRICHTEPLAN_INFO");
                    if (s.Table("EINRICHTEPLAN_INFO") == null) continue; // töö päis, mitte programm
                    Interlocked.Increment(ref programs);
                    programsInFile++;
                    bool anyVariant = false;
                    foreach (var tbl in s.Tables.Values)
                        foreach (var (vid, _, actual) in tbl.NameVariants())
                        {
                            anyVariant = true;
                            variantNames.AddOrUpdate($"{tbl.Name.ToUpperInvariant()} id {vid}: {actual}", 1, (_, n) => n + 1);
                        }
                    if (anyVariant) Interlocked.Increment(ref withVariants);
                    var stamm = s.Table("LTT_STAMM");
                    if (stamm == null || stamm.Rows.Count == 0) { Interlocked.Increment(ref noLtt); continue; }
                    var date = LstFileReader.Date(info["Datum"]);
                    if (options.Since is { } since && (date == null || date.Value.Date < since.Date)) { Interlocked.Increment(ref skippedSince); continue; }
                    var sheet = s.FirstRow("SHEET_TECH");
                    var lead = s.FirstRow("LEAD_IN");
                    bool anyMachine = false;
                    foreach (var row in stamm.Rows)
                    {
                        string group = row["Maschinentyp"].Trim().ToUpperInvariant();
                        int power = (int)Math.Round(row.Num("Lasernennleistung") ?? 0);
                        string name = row["Tabellenidentifikator"].Trim();
                        if (group.Length == 0 || power <= 0 || name.Length == 0) continue;
                        if (machineFilter.Count > 0 && !machineFilter.Contains((group, power))) continue;
                        anyMachine = true;
                        uses.Add(new ProgramUse(group, power, name, date, path, si, Compact(row, sheet, lead)));
                    }
                    if (!anyMachine) Interlocked.Increment(ref skippedMachine);
                }
                if (programsInFile == 0) errors.Add((i, path, "NC-programmi (EINRICHTEPLAN_INFO) ei ole"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                errors.Add((i, path, ex.Message));
            }
            perFile[i] = uses.ToArray();
        });
        report.FilesScanned = fileList.Count;
        report.BytesRead = bytes;
        report.ProgramsRead = programs;
        report.ProgramsSkippedSince = skippedSince;
        report.ProgramsSkippedMachine = skippedMachine;
        report.ProgramsWithoutLtt = noLtt;
        report.ProgramsWithNameVariants = withVariants;
        foreach (var (name, count) in variantNames) report.NameVariants[name] = count;
        foreach (var e in errors.OrderBy(e => e.Index)) report.SkippedFiles.Add((e.File, e.Reason));

        // Rühmitus (grupp, võimsus, nimi): uusim programm (kuupäev, siis failitee, siis sektsioon), praktika = programmide arv.
        var groups = perFile.Where(u => u != null).SelectMany(u => u)
            .GroupBy(u => (u.Group, u.PowerW, Name: u.Name.ToUpperInvariant()))
            .OrderBy(g => g.Key.Group, StringComparer.Ordinal).ThenBy(g => g.Key.PowerW).ThenBy(g => g.Key.Name, StringComparer.Ordinal)
            .ToList();
        string[] columns = BuildColumns(options.TemplateColumns);
        var index = CuttingParameterTable.BuildIndex(columns);
        var rawRows = new List<string[]>();
        int n = 0;
        foreach (var g in groups)
        {
            var newest = g.OrderByDescending(u => u.Date ?? DateTime.MinValue).ThenByDescending(u => u.File, StringComparer.OrdinalIgnoreCase).ThenByDescending(u => u.Section).First();
            int practice = g.Select(u => (u.File.ToUpperInvariant(), u.Section)).Distinct().Count();
            var last = g.Max(u => u.Date);
            rawRows.Add(BuildRaw(columns, index, IdBase + ++n, newest, practice, last));
        }
        var table = new CuttingParameterTable
        {
            ColumnNames = columns,
            SourceFile = "LST",
            SourceBytes = bytes,
            ImportedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        };
        table.RebuildRows(rawRows);
        table.ColumnWidths = CuttingParameterFile.EffectiveWidths(table);
        table.Fingerprint = table.ComputeFingerprint();

        foreach (var gg in groups.GroupBy(g => (g.Key.Group, g.Key.PowerW)).OrderBy(x => x.Key.Group, StringComparer.Ordinal).ThenBy(x => x.Key.PowerW))
        {
            var all = gg.SelectMany(x => x).ToList();
            report.Groups.Add(new LstGroupSummary(gg.Key.Group, gg.Key.PowerW, MachineIdFor(gg.Key.Group, gg.Key.PowerW), gg.Count(),
                all.Select(u => (u.File.ToUpperInvariant(), u.Section)).Distinct().Count(), all.Min(u => u.Date), all.Max(u => u.Date)));
        }
        return (table, report);
    }

    /// <summary>Ühe kausta kirjete loend (mitte rekursiivselt, tõstutundetu muster; peidetud ja süsteemsed failid kaasa nagu
    /// SearchOption.AllDirectories puhul); juurdepääsuviga visatakse, et <see cref="CollectLstFiles"/> saaks selle aruandesse panna.</summary>
    private static readonly EnumerationOptions DirectoryListing = new()
    {
        RecurseSubdirectories = false, IgnoreInaccessible = false, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0,
    };

    /// <summary>Kausta *.LST failid rekursiivselt (tõstutundetult). Kaust, mida ei saa lugeda (juurdepääs puudub, võrguviga NAS-il),
    /// läheb aruandesse põhjusega ja otsing jätkub ülejäänud kaustadega; ükski (alam)kaust ei katkesta kogu importi.</summary>
    private static void CollectLstFiles(string root, ISet<string> files, List<(string File, string Reason)> skipped)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string dir = pending.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*.lst", DirectoryListing))
                    if (f.EndsWith(".lst", StringComparison.OrdinalIgnoreCase)) files.Add(Path.GetFullPath(f));
                foreach (var d in Directory.EnumerateDirectories(dir, "*", DirectoryListing))
                    pending.Push(d);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                skipped.Add((dir, "kausta ei saa lugeda: " + ex.Message));
            }
        }
    }

    /// <summary>
    /// Salvestab tabeli <paramref name="path"/>-i samas vormis nagu cutting_parameters.json (schema_version, provenance, columns, widths,
    /// rows). Olemasolevas failis asendatakse ainult samade (grupp, võimsus) read; teiste gruppide read jäävad (sama id-ga, veerud
    /// nime järgi). Uued read saavad id jätkuna (9 000 000 + n, üle alles jäänud ridade suurima id). Kirjutus on atomaarne.
    /// Tagastab faili kirjutatud tabeli.
    /// </summary>
    public static CuttingParameterTable Save(CuttingParameterTable table, string path)
    {
        ArgumentNullException.ThrowIfNull(table);
        var columns = table.ColumnNames.Length > 0 ? table.ColumnNames : BuildColumns(null);
        var replaced = table.Rows.Select(r => (r.Group.Trim().ToUpperInvariant(), r.PowerW)).ToHashSet();
        var kept = new List<string[]>();
        if (File.Exists(path))
        {
            var old = ReadStore(path);
            if (old.Columns is { Length: > 0 } oc && old.Rows != null)
            {
                var oldIndex = CuttingParameterTable.BuildIndex(oc);
                int gi = oldIndex.TryGetValue("m_gruppe", out var g0) ? g0 : -1, pi = oldIndex.TryGetValue("m_laserLeistung", out var p0) ? p0 : -1;
                foreach (var r in old.Rows)
                {
                    if (r == null) continue;
                    string grp = gi >= 0 && gi < r.Length ? (r[gi] ?? "").Trim().ToUpperInvariant() : "";
                    int pw = pi >= 0 && pi < r.Length ? LttValue.Int(r[pi]) ?? 0 : 0;
                    if (replaced.Contains((grp, pw))) continue;
                    kept.Add(columns.Select(c => oldIndex.TryGetValue(c, out var ci) && ci < r.Length ? r[ci] ?? string.Empty : string.Empty).ToArray());
                }
            }
        }
        var idIdx = Array.FindIndex(columns, c => string.Equals(c, "m_id", StringComparison.OrdinalIgnoreCase));
        int maxKept = kept.Select(r => idIdx >= 0 ? LttValue.Int(r[idIdx]) ?? 0 : 0).DefaultIfEmpty(IdBase).Max();
        int next = Math.Max(IdBase, maxKept);
        var colIndex = CuttingParameterTable.BuildIndex(table.ColumnNames);
        var fresh = table.Rows
            .OrderBy(r => r.Group, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.PowerW).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r =>
            {
                var raw = columns.Select(c => colIndex.TryGetValue(c, out var ci) && ci < r.Raw.Length ? r.Raw[ci] : string.Empty).ToArray();
                if (idIdx >= 0 && kept.Count > 0) raw[idIdx] = (++next).ToString(CultureInfo.InvariantCulture);
                return raw;
            }).ToList();
        var merged = new CuttingParameterTable
        {
            ColumnNames = columns,
            SourceFile = table.SourceFile.Length > 0 ? table.SourceFile : SourceLst,
            SourceBytes = table.SourceBytes,
            ImportedAt = table.ImportedAt.Length > 0 ? table.ImportedAt : DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        };
        merged.RebuildRows(kept.Concat(fresh)
            .OrderBy(r => Cell(r, columns, "m_gruppe"), StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => LttValue.Int(Cell(r, columns, "m_laserLeistung")) ?? 0)
            .ThenBy(r => Cell(r, columns, "m_bezeichnung"), StringComparer.OrdinalIgnoreCase));
        merged.ColumnWidths = CuttingParameterFile.EffectiveWidths(merged);
        merged.Fingerprint = merged.ComputeFingerprint();

        var store = new Store
        {
            SchemaVersion = 1,
            Provenance = new Provenance
            {
                SourceFile = merged.SourceFile, SourceBytes = merged.SourceBytes, Imported = merged.ImportedAt,
                RowCount = merged.RowCount, Fingerprint = merged.Fingerprint,
            },
            Columns = merged.ColumnNames,
            Widths = merged.ColumnWidths,
            Rows = merged.Rows.Select(r => r.Raw).ToArray(),
        };
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(store, StoreOptions), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
        return merged;
    }

    // ── Rea ehitus ───────────────────────────────────────────────────────────

    /// <summary>Programmi kasutatud tabel: ainult vajalikud väljad (normaliseeritud nime järgi), et 20 000 programmi mahuks mällu.</summary>
    private sealed record ProgramUse(string Group, int PowerW, string Name, DateTime? Date, string File, int Section, Fields Values);

    /// <summary>LTT_STAMM + SHEET_TECH + LEAD_IN väljad, mida rea ehitus kasutab.</summary>
    private sealed class Fields
    {
        private readonly Dictionary<string, string> _v = new(StringComparer.Ordinal);
        public string this[string field] => _v.TryGetValue(LstFileReader.NormalizeName(field), out var s) ? s : string.Empty;
        public double? Num(string field) => LstFileReader.Num(this[field]);
        public void Set(string field, string value) { if (!string.IsNullOrEmpty(value)) _v[LstFileReader.NormalizeName(field)] = value; }
    }

    private static string[]? _stammFields;
    // Laisk: staatilised väljad initsialiseeritakse tekstijärjekorras ja vastavustabelid on allpool.
    private static string[] StammFields => _stammFields ??= NumberMap.Select(m => m.Field).Concat(TimeMap.Select(m => m.Field)).Concat(GasIdMap.Select(m => m.Field))
        .Concat(new[] { "SCHN Gasart Schneiden", "Materialdicke", "Duesentyp Duesendurchmesser", "ISO-Material Name", "Material", "Material-Standard", "SCHN Eckenkuehlzeit" })
        .Distinct().ToArray();

    private static Fields Compact(LstRow stamm, LstRow sheet, LstRow lead)
    {
        var f = new Fields();
        foreach (var name in StammFields) f.Set(name, stamm[name]);
        f.Set("Blechmass Z", sheet["Blechmass Z"]);
        f.Set("Werkstoffkennung", sheet["Werkstoffkennung"]);
        f.Set("Geradenlaenge grosse Kontur", lead["Geradenlaenge grosse Kontur"]);
        f.Set("Geradenlaenge kleine Kontur", lead["Geradenlaenge kleine Kontur"]);
        return f;
    }

    private static string[] BuildColumns(string[]? template)
    {
        var cols = (template is { Length: > 0 } ? template : StandardColumns).Where(c => !CuttingParameterTable.IsExtraColumn(c)).ToList();
        foreach (var c in CuttingParameterTable.LstExtraColumns)
            if (!cols.Contains(c, StringComparer.OrdinalIgnoreCase)) cols.Add(c);
        return cols.ToArray();
    }

    private static string Cell(string[] raw, string[] columns, string name)
    {
        int i = Array.FindIndex(columns, c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i < raw.Length ? raw[i] : string.Empty;
    }

    /// <summary>rpt veergude vastavus LTT_STAMM väljadele (arvud rpt kujul komaga; määramata/negatiivne → "-1").</summary>
    private static readonly (string Column, string Field)[] NumberMap =
    {
        ("m_linsenBrennweite", "Linsenbrennweite"),
        ("m_gasspuehlzeit_eins_schn", "Gasspuelen Einst-Schneiden"), ("m_gasspuehlzeit_schn_eins", "Gasspuelen Schneiden-Einst"),
        ("m_schnBeschleuRed", "SCHN red. Beschleunigung"), ("m_schnBeschleu", "SCHN Beschleunigung"),
        ("m_schnittspalt_GK", "SCHN-GR Schnittspalt"), ("m_schnLeistung_GK", "SCHN-GR-N Laserleistung"), ("m_schnVorschub_GK", "SCHN-GR-N Geschwindigkeit"),
        ("m_schnDuesenAbstand_GK", "SCHN-GR-N Duesenabstand"), ("m_schnGasdruck_GK", "SCHN-GR-N Gasdruck"), ("m_schnLeistungRed_GK", "SCHN-GR-R Laserleistung"),
        ("m_schnVorschubRed_GK", "SCHN-GR-R Geschwindigkeit"), ("m_schnDuesenAbstandRed_GK", "SCHN-GR-R Duesenabstand"), ("m_schnGasdruckRed_GK", "SCHN-GR-R Gasdruck"),
        ("m_schnittspalt_MK", "SCHN-MI Schnittspalt"), ("m_schnLeistung_MK", "SCHN-MI-N Laserleistung"), ("m_schnVorschub_MK", "SCHN-MI-N Geschwindigkeit"),
        ("m_schnDuesenAbstand_MK", "SCHN-MI-N Duesenabstand"), ("m_schnGasdruck_MK", "SCHN-MI-N Gasdruck"), ("m_schnLeistungRed_MK", "SCHN-MI-R Laserleistung"),
        ("m_schnVorschubRed_MK", "SCHN-MI-R Geschwindigkeit"), ("m_schnDuesenAbstandRed_MK", "SCHN-MI-R Duesenabstand"), ("m_schnGasdruckRed_MK", "SCHN-MI-R Gasdruck"),
        ("m_schnittspalt_KK", "SCHN-KL Schnittspalt"), ("m_schnLeistung_KK", "SCHN-KL-N Laserleistung"), ("m_schnVorschub_KK", "SCHN-KL-N Geschwindigkeit"),
        ("m_schnDuesenAbstand_KK", "SCHN-KL-N Duesenabstand"), ("m_schnGasdruck_KK", "SCHN-KL-N Gasdruck"), ("m_schnLeistungRed_KK", "SCHN-KL-R Laserleistung"),
        ("m_schnVorschubRed_KK", "SCHN-KL-R Geschwindigkeit"), ("m_schnDuesenAbstandRed_KK", "SCHN-KL-R Duesenabstand"), ("m_schnGasdruckRed_KK", "SCHN-KL-R Gasdruck"),
        ("m_einstDuesenAbstand", "EINS-N Duesenabstand"), ("m_einstGasdruckNorm", "EINS-N Gasdruck"),
        ("m_einstDuesenAbstandRed", "EINS-R Duesenabstand"), ("m_einstGasdruckRed", "EINS-R Gasdruck"),
        ("m_abdDuesenAbstand", "ABDA Duesenabstand"), ("m_abdLeistung", "ABDA Laserleistung"), ("m_abdVorschub", "ABDA Geschwindigkeit"), ("m_abdGasdruck", "ABDA Gasdruck"),
        ("m_kennzDuesenAbstand", "KENN Duesenabstand"), ("m_kennzLeistung", "KENN Laserleistung"), ("m_kennzVorschub", "KENN Geschwindigkeit"), ("m_kennzGasdruck", "KENN Gasdruck"),
        ("m_beschlSonder", "Beschleunigung Sonderbearb."),
        ("m_einstDuesenAbstandPCS", "PierceLine-N Duesenabstand"), ("m_einstGasdruckPCS", "PierceLine-N Gasdruck"),
        ("m_einstDuesenAbstandPCSRed", "PierceLine-R Duesenabstand"), ("m_einstGasdruckPCSRed", "PierceLine-R Gasdruck"),
    };

    /// <summary>Ajad s → ms (rpt torkeveerud): PierceLine-N/-R → PCS/PCS-red, EINS-N/-R → TNorm/TRed.</summary>
    private static readonly (string Column, string Field)[] TimeMap =
    {
        ("m_einstTPCS", "PierceLine-N Zeit"), ("m_einstTPCSRed", "PierceLine-R Zeit"),
        ("m_einstTNorm", "EINS-N Zeit"), ("m_einstTRed", "EINS-R Zeit"),
        ("m_einstTSprintLas", "EINS-N Zeit SprintLas"), ("m_abdPunktZeit", "ABDA Zeit"),
    };

    /// <summary>Gaasi id-veerud LTT_STAMM gaasiväljadest (1 = O2, 2 = N2, 3 = AIR LST-s → rpt id).</summary>
    private static readonly (string Column, string Field)[] GasIdMap =
    {
        ("m_einstGasNorm_id", "EINS-N Gasart"), ("m_einstGasRed_id", "EINS-R Gasart"), ("m_abdGas_id", "ABDA Gasart"), ("m_kennzGas_id", "KENN Gasart"),
        ("m_einstGasPCS_id", "PierceLine-N Gasart"), ("m_einstGasPCSRed_id", "PierceLine-R Gasart"),
    };

    private static string[] BuildRaw(string[] columns, IReadOnlyDictionary<string, int> index, int id, ProgramUse u, int practice, DateTime? last)
    {
        var raw = new string[columns.Length];
        for (int i = 0; i < raw.Length; i++)
            raw[i] = columns[i].StartsWith("m_einstT", StringComparison.OrdinalIgnoreCase) || columns[i].Contains("Zeit", StringComparison.OrdinalIgnoreCase) ? "-1000"
                : CuttingParameterTable.IsExtraColumn(columns[i]) ? string.Empty : "-1";
        void Put(string col, string value) { if (index.TryGetValue(col, out var i) && i < raw.Length) raw[i] = value; }
        string Num(double? v) => v is { } d && d >= 0 ? LttValue.Format(d) : "-1";
        string Ms(double? s) => s is { } d && d >= 0 ? LttValue.Format(Math.Round(d * 1000.0, 3)) : "-1000";

        var s = u.Values;
        string gas = GasFromName(u.Name, s["SCHN Gasart Schneiden"]);
        double? thickness = s.Num("Materialdicke") is > 0 ? s.Num("Materialdicke") : s.Num("Blechmass Z");
        Put("m_id", id.ToString(CultureInfo.InvariantCulture));
        Put("m_bezeichnung", u.Name);
        Put("m_gruppe", u.Group);
        Put("m_laserLeistung", u.PowerW.ToString(CultureInfo.InvariantCulture));
        Put("m_werkstoffName", Material(s["ISO-Material Name"], s["Werkstoffkennung"], s["Material"], u.Name));
        Put("m_werkstoff_id", "-1");
        Put("m_blechdicke", Num(thickness));
        Put("m_duesenDurchmesser", s["Duesentyp Duesendurchmesser"]);
        Put("m_schneidgas_id", LttValue.GasId(gas).ToString(CultureInfo.InvariantCulture));
        foreach (var (col, field) in NumberMap) Put(col, Num(s.Num(field)));
        foreach (var (col, field) in TimeMap) Put(col, Ms(s.Num(field)));
        foreach (var (col, field) in GasIdMap) Put(col, GasIdFromLst(s[field]));
        Put("m_einstTPCS_Tops", "-1");
        Put("m_einstTPCSRed_Tops", "-1");
        Put("m_laserOnly", "1");
        Put("m_istInch", "0");
        Put("m_ltt_variante", "1");
        Put("m_materialStandard", s.Num("Material-Standard") is { } ms ? ((int)Math.Round(ms)).ToString(CultureInfo.InvariantCulture) : "0");
        Put("m_isTubeLtt", "0");
        Put("fs_source", SourceLst);
        Put("fs_practice_count", practice.ToString(CultureInfo.InvariantCulture));
        Put("fs_leadin_gk_mm", Num(s.Num("Geradenlaenge grosse Kontur")));
        Put("fs_leadin_kk_mm", Num(s.Num("Geradenlaenge kleine Kontur")));
        Put("fs_corner_cool_s", Num(s.Num("SCHN Eckenkuehlzeit")));
        Put("fs_last_date", last is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty);
        return raw;
    }

    private static readonly Regex GasInName = new(@"[-_](N2|O2|AIR|LUFT|AR|AI)(?=[A-Z0-9-]|$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Gaas tabeli nimest (…-N2S0…, …-O2B0…); varuks LTT_STAMM „SCHN Gasart Schneiden” (1 = O2, 2 = N2, 3 = AIR).</summary>
    public static string GasFromName(string name, string? gasArt = null)
    {
        var m = GasInName.Match(name ?? string.Empty);
        if (m.Success)
        {
            string g = m.Groups[1].Value.ToUpperInvariant();
            return g is "LUFT" or "AI" ? "AIR" : g;
        }
        return (LstFileReader.Num(gasArt) is { } v ? (int)Math.Round(v) : 0) switch { 1 => "O2", 2 => "N2", 3 => "AIR", _ => string.Empty };
    }

    private static string GasIdFromLst(string? value)
        => (LstFileReader.Num(value) is { } v ? (int)Math.Round(v) : -1) switch { 1 => "1", 2 => "2", 3 => "4", _ => "-1" };

    /// <summary>LTT materjal rpt nimekujul: LTT_STAMM „ISO-Material Name” (1.0038 / 1.4301 / AlMg3 …), varuks SHEET_TECH
    /// „Werkstoffkennung”, siis LTT materjali nimi / tabeli nime eesliide (ST/ES/OS/SC → 1.0038, SS/HS → 1.4301, AL → AlMg3).</summary>
    public static string Material(string? isoMaterial, string? werkstoffkennung, string? lttMaterial, string tableName)
    {
        foreach (var candidate in new[] { isoMaterial, werkstoffkennung })
        {
            string c = (candidate ?? string.Empty).Trim();
            if (c.Length > 0) return Canonical(c);
        }
        string mat = (lttMaterial ?? string.Empty).Trim();
        if (mat.Length > 0)
        {
            string canon = Canonical(mat);
            if (canon.Length > 0 && canon != mat) return canon;
        }
        string tn = tableName ?? string.Empty;
        string prefix = tn.Length >= 2 ? tn[..2].ToUpperInvariant() : string.Empty;
        return prefix switch
        {
            "ST" or "ES" or "OS" or "SC" => "1.0038",
            "SS" or "HS" => "1.4301",
            "AL" => "AlMg3",
            "CO" => "Cu",
            "BR" => "CuZn",
            "TI" => "Ti",
            _ => mat,
        };
    }

    private static string Canonical(string s)
    {
        string u = s.Trim().ToUpperInvariant();
        if (u.StartsWith("1.4")) return "1.4301";
        if (u.StartsWith("1.0") || u.StartsWith("ST37") || u.StartsWith("S235") || u.StartsWith("S355")) return "1.0038";
        if (u.StartsWith("ALMG") || u.StartsWith("AL")) return "AlMg3";
        if (u.StartsWith("CUZN") || u.StartsWith("MS")) return "CuZn";
        if (u.StartsWith("CU")) return "Cu";
        if (u.StartsWith("TI")) return "Ti";
        return s.Trim();
    }

    // ── Salvestusvorm (sama mis SettingsRepository cutting_parameters.json) ──

    private static readonly JsonSerializerOptions StoreOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static Store ReadStore(string path)
    {
        try { return JsonSerializer.Deserialize<Store>(File.ReadAllText(path), StoreOptions) ?? new Store(); }
        catch (JsonException ex) { throw new InvalidDataException($"{Path.GetFileName(path)} on vigane: {ex.Message}", ex); }
    }

    private sealed class Store
    {
        public int SchemaVersion { get; set; } = 1;
        public Provenance? Provenance { get; set; }
        public string[]? Columns { get; set; }
        public int[]? Widths { get; set; }
        public string?[]?[]? Rows { get; set; }
    }

    private sealed class Provenance
    {
        public string SourceFile { get; set; } = string.Empty;
        public long SourceBytes { get; set; }
        public string Imported { get; set; } = string.Empty;
        public int RowCount { get; set; }
        public string Fingerprint { get; set; } = string.Empty;
    }
}
