using System.Globalization;
using ClosedXML.Excel;
using FinestSteelCalculator.Core.Geometry;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Core.Services;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// Monitor ERP impordilehe "Table p. 1" AINUS kirjutaja — Nesting lehe "XLSX" nupp (NestingXlsxExportService) ja
/// Kalkulatsiooni Excel (ExcelExportService) kutsuvad mõlemad seda. Monitori pistik ("pistik") on kirjutatud TruTops
/// Calculate'i väljundi jaoks ja loeb sealt lõikeajad, lehtede arvu ja detailide kogused; vorming peab vastama
/// TruTopsi failile TÄPSELT (kliendi näidis "Trutops calculaatori loodud Peab tulema selline.xlsx", 21.09.2026):
/// <list type="bullet">
/// <item>päiserida puudub, lehel ei ole muid lehti ega veerge;</item>
/// <item>materjaligrupi kohta üks rida IGA FÜÜSILISE lehe kohta (NestSheet.RepeatCount laiendatakse):
///   A "Part group : {masina kood} / {materjali nimi}", B praak % tekstina komadega ("33,07"), C "1,00".
///   2.7.37 (Jüri 26.12.2026, TruTopsi näidisfail ja TruTops Calculate'i aken): B on TruTopsi „Waste” = praak %, MITTE lehe kaal –
///   endine pistik loeb selle protsendina (materjali kogus = netokaal / ((100 − B) / 100)). Näidistes on 20 mm terasel 39,70 ja
///   19,60, 8 mm terasel 14,80; TruTopsi aknas näidisdetailil Waste 92,7 % = 1 − netopind / materjalikulu (riba detailide servani).
///   Varem (28.10) kirjutati siia täislehe kaal: näidise „86,50” oli praak %, mitte 6250 × 2600 lehe kaal. Arv on üks masina ja
///   materjali kohta, kuluga kaalutud (<see cref="ToPistikInput"/>): 100 × (1 − Σ detailide netokaal / Σ lehtede materjalikulu),
///   kulu jäägireegliga (<see cref="MonitorSheetJob.Trim"/>), reeglita täisleht. TruTops kirjutab iga paigutuse oma protsendi ja
///   korduste arvu veergu C; pistik võtab neist tsüklitega kaalutud keskmise, mis siin on juba välja arvutatud, nii et detailide
///   materjaliridade summa on lehtede kulu;</item>
/// <item>KÕIK „Part group” read on lehe alguses (kõigi tööde/partiide ja materjaligruppide lehed järjest), alles siis kõigi
///   detailide read samas järjekorras – nagu TruTops Calculate'i väljund, mida Monitor impordib (Jüri 28.10);</item>
/// <item>iga unikaalse detaili kohta kolm rida (10 / Operation: JOONEST, 20 / Operation: {masina kood},
///   30 / Operation: KOMPL): A nimi (joonise failinimi ilma laiendita koos koguse tähisega, nt „EM-2758_7688+B_16TK”,
///   kui rea nimi on sellest tuletatud – <see cref="MonitorPartLine.MonitorName"/>; muidu rea nimi), C aeg kokku = tüki aeg × kogus,
///   D tüki aeg (mõlemad tekst, koma, 2 kohta;
///   10 ja 30 real "0,00"), E materjali nimi täpselt nagu TruTopsi TcMaterial.m_name (materials.json "name": "2,0 AW5754 H22",
///   "10 S355 J2"; nimeta materjalil "{paksus 0,0##} {mark}"), F tüki KAAL kg ARVUNA (TruTops ei ekspordi hinda — hind on
///   Monitori asi), G kogus tekstina, H ettevõtte/kliendi nimi (seadetest, tühi = ei kirjutata), I = A.</item>
/// </list>
/// Veerg G: TruTopsi näidises G = "5" ja iga detaili kogus on 5 (C = D × 5); varasemas näidises G = "1" kogusega 1.
/// Kummastki ei ole võimalik näidata, et G oleks komplektide arv — mõlemas on see võrdne detaili kogusega, seega
/// kirjutatakse G = kogus (Jüri "komplektid / seade" loogikat ei säilitatud).
/// Kõik tekstiarvud on komaga ja ei sõltu Windowsi lokaadist; F on arv (Excel/Monitor loeb selle lokaadist sõltumata).
/// Eksport ei ole kunagi vaikne: osaline nest, kalibreerimata või arvutamata lõikeaeg, LTT aeg ilma torkeajata, puuduv
/// masin või materjal tulevad hoiatustena (<see cref="MonitorSheetJob.Warnings"/>), mida kutsuja näitab.
/// </summary>
public static partial class MonitorSheetWriter
{
    public const string SheetName = "Table p. 1";
    /// <summary>2.7.37: töövihiku kohandatud omadus, mis ütleb, et „Part group” veerg B on praak % (mitte lehe kaal nagu kuni 2.7.36).</summary>
    public const string ScrapMarkerName = "CalculaatorPartGroupB";
    public const string ScrapMarkerValue = "scrap-percent";
    /// <summary>CalcRowItem/Part.CutTimeStatus väärtus, mille eest eksport hoiatab (<see cref="CutTimeStatuses.Uncalibrated"/>).
    /// Kalibreeritud on nii BySofti kalibreering kui TruTops LTT aeg (<see cref="CutTimeStatuses.IsCalibrated"/>): kumbki ei hoiata.</summary>
    public const string UncalibratedStatus = CutTimeStatuses.Uncalibrated;
    /// <summary>LTT rida on, aga torkeaeg puudub (torge 0 s): oma hoiatus torkeajast, mitte „kalibreerimata”.</summary>
    public const string LttPierceMissingStatus = CutTimeStatuses.LttPierceMissing;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ─── Töö koostamine ──────────────────────────────────────────────────────

    /// <summary>Nesting lehe eksport: detaili kogus = nestis toodetud eksemplaride arv (PlacedParts sama Part.Id-ga
    /// × lehe RepeatCount). <paramref name="calcParts"/> on Kalkulatsiooni read (CalcRowItem.ToPart: Id, Name, Quantity,
    /// CutTimeMin, CutTimeStatus, WeightKg). Kui detail on seal olemas, võetakse tüki aeg, selle olek ja kaal SEALT:
    /// nestis olev Part on nestimise hetke koopia — projektifailist laetud paigutus kaalu ei kanna (ProjectPlacedPart)
    /// ja pärast masina vahetust Kalkulatsiooni lehel oleks nesti aeg vana masina oma, kuigi kood (veerg B) on uue.
    /// Kui mõne detaili nesti kogus erineb kalkulatsiooni omast (osaline nest, eemaldatud detail, käsitsi muudatus),
    /// märgitakse töö osaliseks (<see cref="MonitorSheetJob.IsPartial"/>) — kutsuja küsib enne kirjutamist kinnitust.
    /// null = kalkulatsiooni ridu pole: nesti väärtused ja ei mingit võrdlust.</summary>
    public static MonitorSheetJob FromNest(IReadOnlyList<NestSheet> sheets, IEnumerable<Part>? calcParts,
        IReadOnlyList<MaterialConfig> materials, MachineConfig? machine, string? company)
    {
        var used = sheets.Where(s => s.PlacedParts.Count > 0).ToList();
        var (produced, firstSeen) = CountProduced(used);

        // Kalkulatsiooni read Id järgi: sama Id mitmel real (ei tohiks juhtuda) liidab kogused, väärtused esimeselt.
        var calc = new Dictionary<string, (Part Part, int Quantity)>(StringComparer.Ordinal);
        if (calcParts != null)
            foreach (var e in calcParts)
                calc[e.Id] = calc.TryGetValue(e.Id, out var prev) ? (prev.Part, prev.Quantity + e.Quantity) : (e, e.Quantity);

        var lines = firstSeen.Select(p =>
        {
            var line = MonitorPartLine.From(p, produced[p.Id]);
            return calc.TryGetValue(p.Id, out var c)
                ? line with { CutTimeMin = c.Part.CutTimeMin, CutTimeStatus = c.Part.CutTimeStatus ?? string.Empty, WeightKg = c.Part.WeightKg,
                    ExtraOperations = WorkPlans.CleanExtras((c.Part.Operations ?? new()).Select(o => o.Code)),
                    DrawingName = DrawingName(c.Part) is { Length: > 0 } drawing ? drawing : line.DrawingName }
                : line;
        }).ToList();

        var job = Build(used, lines, materials, machine, company);
        if (calcParts != null)
        {
            var differences = new List<string>();
            foreach (var (id, (part, quantity)) in calc)
            {
                int nested = produced.TryGetValue(id, out var n) ? n : 0;
                if (nested != quantity) differences.Add($"{part.Name} (nestis {nested}, kalkulatsioonis {quantity})");
            }
            foreach (var line in lines)
                if (!calc.ContainsKey(line.Id)) differences.Add($"{line.Name} (nestis {line.Quantity}, kalkulatsioonis 0)");
            MarkPartial(job, differences, "Eksporditakse nesti kogused.");
        }
        return job;
    }

    /// <summary>Kalkulatsiooni lehe eksport: detaili kogus = rea kogus. Lehtede read kirjutatakse ainult nestist, mis
    /// kuulub nende detailide juurde (leht, millel on mõni muu detail, jäetakse hoiatusega välja). Kui nesti lehed
    /// lähevad faili, aga neil toodetud kogus erineb rea kogusest (osaline nest, pärast nestimist muudetud kogus või
    /// lisatud rida), oleks lehtede arv ja kogused Monitoris omavahel vastuolus — töö märgitakse osaliseks
    /// (<see cref="MonitorSheetJob.IsPartial"/>) ja hoiatus ütleb, et eksporditakse kalkulatsiooni kogused.</summary>
    public static MonitorSheetJob FromParts(IReadOnlyList<Part> parts, IReadOnlyList<NestSheet>? sheets,
        IReadOnlyList<MaterialConfig> materials, MachineConfig? machine, string? company)
    {
        var lines = new List<MonitorPartLine>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in parts)
            if (seen.Add(p.Id)) lines.Add(MonitorPartLine.From(p, p.Quantity));

        var own = new List<NestSheet>();
        int foreign = 0;
        foreach (var sheet in (sheets ?? Array.Empty<NestSheet>()).Where(s => s.PlacedParts.Count > 0))
        {
            if (sheet.PlacedParts.All(pp => seen.Contains(pp.Part.Id))) own.Add(sheet);
            else foreign++;
        }
        var job = Build(own, lines, materials, machine, company);
        if (foreign > 0)
            job.Warnings.Add($"{foreign} nesti lehte jäeti välja: neil on detaile, mida kalkulatsioonis ei ole");
        if (own.Count > 0)
        {
            var (produced, _) = CountProduced(own);
            var differences = new List<string>();
            foreach (var line in lines)
            {
                int nested = produced.TryGetValue(line.Id, out var n) ? n : 0;
                if (nested != line.Quantity) differences.Add($"{line.Name} (nestis {nested}, kalkulatsioonis {line.Quantity})");
            }
            MarkPartial(job, differences, "Eksporditakse kalkulatsiooni kogused.");
        }
        return job;
    }

    /// <summary>Nestis toodetud eksemplarid Part.Id järgi (PlacedParts × lehe RepeatCount) ja detailid esinemise järjekorras.</summary>
    private static (Dictionary<string, int> Produced, List<Part> FirstSeen) CountProduced(IEnumerable<NestSheet> sheets)
    {
        var produced = new Dictionary<string, int>(StringComparer.Ordinal);
        var firstSeen = new List<Part>();
        foreach (var sheet in sheets)
        {
            int repeat = Math.Max(1, sheet.RepeatCount);
            foreach (var placed in sheet.PlacedParts)
            {
                if (!produced.ContainsKey(placed.Part.Id)) { produced[placed.Part.Id] = 0; firstSeen.Add(placed.Part); }
                produced[placed.Part.Id] += repeat;
            }
        }
        return (produced, firstSeen);
    }

    /// <summary>Nesti ja kalkulatsiooni koguste erinevus teeb töö osaliseks: hoiatus esimeseks, et kutsuja seda kindlasti näitaks.</summary>
    private static void MarkPartial(MonitorSheetJob job, List<string> differences, string exported)
    {
        if (differences.Count == 0) return;
        job.IsPartial = true;
        job.PartialMessage = $"Nesting on OSALINE: {differences.Count} detaili kogus erineb kalkulatsioonist: "
            + string.Join("; ", differences) + ". " + exported;
        job.Warnings.Insert(0, job.PartialMessage);
    }

    private static MonitorSheetJob Build(IReadOnlyList<NestSheet> sheets, IReadOnlyList<MonitorPartLine> parts,
        IReadOnlyList<MaterialConfig> materials, MachineConfig? machine, string? company)
    {
        var job = new MonitorSheetJob
        {
            Sheets = sheets,
            Parts = parts,
            Materials = materials,
            MachineCode = machine?.MonitorCodeOrDefault ?? string.Empty,
            MachineName = machine?.Name ?? string.Empty,
            Company = company?.Trim() ?? string.Empty,
        };

        if (machine == null || string.IsNullOrWhiteSpace(job.MachineCode))
            job.Warnings.Add("Masin on valimata: operatsioonikood (veerg B, Part group) jääb tühjaks");

        string machineLabel = string.IsNullOrWhiteSpace(job.MachineName) ? job.MachineCode : job.MachineName;
        int uncalibrated = parts.Count(p => p.CutTimeStatus == UncalibratedStatus);
        if (uncalibrated > 0)
            job.Warnings.Add($"{uncalibrated} detaili lõikeaeg on kalibreerimata (masin {machineLabel})");

        // LTT aeg on Monitori jaoks kalibreeritud (TruTopsiga võrreldav); ilma torkeajata LTT aeg on liiga väike → oma hoiatus.
        int pierceMissing = parts.Count(p => p.CutTimeStatus == LttPierceMissingStatus);
        if (pierceMissing > 0)
            job.Warnings.Add($"{pierceMissing} detaili LTT lõikeajal puudub torkeaeg (LTT reas pole torkeaega, torge arvestatud 0 s; masin {machineLabel})");

        int missingTime = parts.Count(p => p.CutTimeStatus != UncalibratedStatus && p.CutTimeMin <= 0);
        if (missingTime > 0)
            job.Warnings.Add($"{missingTime} detaili lõikeaeg on 0,00 (arvutamata — arvuta Kalkulatsiooni lehel)");

        var matMap = materials.ToDictionary(m => m.Key, m => m);
        var unknownMaterials = parts.Select(p => p.MaterialKey)
            .Concat(sheets.Select(SheetMaterialKey))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(key => FindMaterial(matMap, key) == null)
            .ToList();
        if (unknownMaterials.Count > 0)
            job.Warnings.Add("Materjal puudub materials.json-ist (veerg E ilma margita, veeru B praak 0,00): "
                + string.Join(", ", unknownMaterials.Select(k => string.IsNullOrWhiteSpace(k) ? "(tühi)" : k)));

        return job;
    }

    /// <summary>2.7.33: vead, millega Monitor arvestaks valesti (aeg, kaal või kogus 0, materjal või masina kood puudu). Kutsuja küsib nende
    /// kohta ENNE faili kirjutamist; varem ütles seda alles hoiatus pärast, kui fail oli juba Monitori ekspordikaustas. Tühi loend = korras.</summary>
    public static IReadOnlyList<string> DataErrors(IEnumerable<MonitorPartLine> parts, IReadOnlyList<MaterialConfig> materials, string machineCode)
    {
        var list = parts.ToList();
        var matMap = new Dictionary<string, MaterialConfig>();
        foreach (var m in materials) matMap.TryAdd(m.Key, m);
        var errors = new List<string>();
        void Add(string what, List<MonitorPartLine> hits)
        {
            if (hits.Count > 0)
                errors.Add($"{what}: {string.Join(", ", hits.Take(3).Select(p => p.Name))}{(hits.Count > 3 ? $" … kokku {hits.Count}" : string.Empty)}");
        }
        if (list.Count > 0 && string.IsNullOrWhiteSpace(machineCode)) errors.Add("masina kood puudub");
        Add("lõikeaeg on 0", list.Where(p => !(p.CutTimeMin > 0)).ToList());
        Add("kaal on 0", list.Where(p => !(p.WeightKg > 0)).ToList());
        Add("kogus on 0 (faili läheks 1)", list.Where(p => p.Quantity <= 0).ToList());
        Add("materjali ei ole materjalide tabelis", list.Where(p => FindMaterial(matMap, p.MaterialKey) == null).ToList());
        return errors;
    }

    // ─── Inimfaktor (Seaded: human_factor_in_monitor) ────────────────────────

    /// <summary>Lisab ekspordi aegadesse inimfaktori (masina käsitsemisajad, <see cref="HumanFactor"/>) – kutsutakse AINULT siis,
    /// kui Seadetes on „Inimfaktor lisatakse Monitori xlsx aegadesse” sees; vaikimisi jääb xlsx TruTopsiga võrdseks. Iga detaili tüki
    /// ajale (veerg D) lisatakse tema osa lehtede käsitsemisajast (iga lehe minutid / lehel olevate tükkide arv, kõigi selle detaili
    /// nestitud eksemplaride keskmine; nestimata detailil 0) + detaili käsitsemine (handling_per_part_s / 60); veerg C = D × kogus
    /// nagu enne. Tagastab kokku lisatud minutid (Σ tüki lisa × eksporditav kogus) ja kirjutab hoiatuse, et ajad ei võrdu
    /// TruTopsiga; 0 (ajad seadmata) ei muuda midagi.</summary>
    public static double ApplyHumanFactor(MonitorSheetJob job, MachineConfig? machine)
    {
        if (machine == null || !HumanFactor.IsConfigured(machine) || job.Parts.Count == 0) return 0.0;
        double sheetMinutes = HumanFactor.SheetMinutes(machine);
        double perPartMin = HumanFactor.PartMinutes(machine, 1);

        // Lehtede käsitsemisaeg detaili id kohta: iga füüsiline leht (RepeatCount) jagatakse võrdselt lehel olevate tükkide vahel.
        var shareMin = new Dictionary<string, double>(StringComparer.Ordinal);
        var nested = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var sheet in job.Sheets)
        {
            int pieces = sheet.PlacedParts.Count;
            if (pieces == 0) continue;
            int repeat = Math.Max(1, sheet.RepeatCount);
            double perPiece = sheetMinutes / pieces;
            foreach (var placed in sheet.PlacedParts)
            {
                shareMin[placed.Part.Id] = shareMin.GetValueOrDefault(placed.Part.Id) + perPiece * repeat;
                nested[placed.Part.Id] = nested.GetValueOrDefault(placed.Part.Id) + repeat;
            }
        }

        double added = 0.0;
        job.Parts = job.Parts.Select(p =>
        {
            double perPieceSheet = nested.TryGetValue(p.Id, out var n) && n > 0 ? shareMin[p.Id] / n : 0.0;
            double extra = perPieceSheet + perPartMin;
            added += extra * Math.Max(1, p.Quantity);
            return p with { CutTimeMin = p.CutTimeMin + extra };
        }).ToList();
        job.HumanFactorMin = added;
        if (added > 0)
        {
            // Nestimata detailidel (kalkulatsiooni eksport ilma nestinguta) on lehtede arv teadmata: lisandub ainult s/tk osa.
            int withoutSheets = job.Parts.Count(p => !nested.ContainsKey(p.Id));
            string sheetNote = sheetMinutes > 0 && withoutSheets > 0
                ? $"; {withoutSheets} detailil lehe käsitsemine arvestamata (nesting puudub, lisatud ainult detaili käsitsemine)"
                : "";
            job.Warnings.Add($"Inimfaktor lisatud Monitori aegadesse ({Num1(added)} min); ajad ei võrdu TruTopsiga{sheetNote}");
        }
        return added;
    }

    /// <summary>2.7.16 inimfaktor Monitori aegadesse (spetsifikatsioon ptk 6.3) – kutsutakse AINULT Seadete lüliti
    /// human_factor_in_monitor sisselülitatuna (Nesting lehe XLSX: NestingXlsxExportService.Prepare; Kalkulatsiooni Excel:
    /// ExcelExportService), lüliti väljas jääb xlsx muutumatuks.
    /// <list type="bullet">
    /// <item><paramref name="cfg"/> null (human_factor.json laadimata) või masin legacy-režiimis (ka migratsioon veel tegemata:
    ///   <see cref="HumanFactorConfig.IsLegacyFor"/>) → 2.7.15 käitumine (<see cref="ApplyHumanFactor(MonitorSheetJob, MachineConfig?)"/>,
    ///   masina handling_*);</item>
    /// <item>kaalupõhine ja ajad kinnitatud (<c>updated_by</c> ei ole tühi) → iga detaili tüki ajale (veerg D) lisandub
    ///   <see cref="JobTime"/> <c>PerPartShare(id).HumanMinPerPiece</c> (lehe read jagatud lehel olevate tükkide vahel, töö read kõigi
    ///   tükkide vahel, detaili read detailile); masinapoolset osa (lehe tsükkel, detailidevaheline aeg, seadistus) EI lisata (K6);
    ///   C = D × kogus nagu enne; hoiatus nagu 2.7.15-s (nesti töös „N detailil lehe käsitsemine arvestamata” nestis puuduvate
    ///   ridade kohta, nestita töös lehtede hinnang) ja enne seda <see cref="JobTimeBreakdown.Warnings"/> (nt tundmatu tihedus);</item>
    /// <item>kaalupõhine, aga ajad kinnitamata → midagi ei muudeta, hoiatus „Inimfaktor kinnitamata, Monitori ei lisatud”.</item>
    /// </list>
    /// Nestita töö (Kalkulatsiooni eksport) kasutab lehtede hinnangut; MonitorPartLine ei kanna detaili mõõte, seega hinnangu pind
    /// tuletatakse kaalust ja mõõdureegel (P2 → P3) jääb rakendamata. Tagastab kokku lisatud minutid.</summary>
    public static double ApplyHumanFactor(MonitorSheetJob job, MachineConfig? machine, HumanFactorConfig? cfg)
    {
        if (cfg == null || machine == null || cfg.IsLegacyFor(machine))
            return ApplyHumanFactor(job, machine);
        if (job.Parts.Count == 0) return 0.0;
        if (!cfg.IsConfirmed)
        {
            job.Warnings.Add("Inimfaktor kinnitamata, Monitori ei lisatud");
            return 0.0;
        }

        // Töö sisend: detailid ekspordi kogustega, mõõdud ja kontuur nesti koopiast (kui detail on nestis).
        var nestCopies = new Dictionary<string, Part>(StringComparer.Ordinal);
        foreach (var sheet in job.Sheets)
            foreach (var placed in sheet.PlacedParts)
                nestCopies.TryAdd(placed.Part.Id, placed.Part);
        var lineParts = job.Parts.Select(p => new Part
        {
            Id = p.Id, Name = p.Name, MaterialKey = p.MaterialKey, ThicknessMm = p.ThicknessMm, Quantity = Math.Max(1, p.Quantity),
            CutTimeMin = p.CutTimeMin, CutTimeStatus = p.CutTimeStatus, WeightKg = p.WeightKg, WidthMm = 0, HeightMm = 0,
        }).ToList();
        bool nested = job.Sheets.Any(s => s.PlacedParts.Count > 0);
        var input = nested
            ? JobInput.FromNest(job.Sheets, lineParts, job.Materials, null)
            : JobInput.FromParts(lineParts, job.Materials, null);
        foreach (var part in lineParts)
        {
            var existing = input.Parts.FirstOrDefault(x => x.Id == part.Id);
            if (existing != null) existing.Quantity = part.Quantity;
            else input.Parts.Add(JobPartInput.From(part, part.Quantity, job.Materials, null, nestCopies.GetValueOrDefault(part.Id)));
        }
        var breakdown = JobTime.Compute(input, machine, cfg);

        double added = 0.0;
        job.Parts = job.Parts.Select(p =>
        {
            double extra = breakdown.PerPartShare(p.Id).HumanMinPerPiece;
            added += extra * Math.Max(1, p.Quantity);
            return p with { CutTimeMin = p.CutTimeMin + extra };
        }).ToList();
        job.HumanFactorMin = added;
        if (added > 0)
        {
            // Arvutuse hoiatused (tundmatu tihedus, detail ei mahu lehele, klassitabel …) enne kokkuvõtet. Nestimata ridade hoiatus
            // (JobTime.NotNestedWarning) räägib ka lehe tsüklist, mida Monitori ei lisata – see asendub allpool 2.7.15 märkusega.
            string notNestedWarning = JobTime.NotNestedWarning(breakdown.PartsNotNested.Count);
            foreach (var w in breakdown.Warnings)
                if (w != notNestedWarning)
                    job.Warnings.Add(w.StartsWith("Inimfaktor", StringComparison.Ordinal) ? w : "Inimfaktor: " + w);
            // Nagu 2.7.15: nesti töös saavad nestis puuduvad read ainult detaili käsitsemise (ja töö ühiste tegevuste) osa.
            int withoutSheets = nested ? job.Parts.Count(p => !nestCopies.ContainsKey(p.Id)) : 0;
            string sheetNote = breakdown.SheetsEstimated
                ? $"; lehtede arv hinnanguline (≈ {Num1(breakdown.SheetsCount)}, nesting puudub)"
                : withoutSheets > 0
                    ? $"; {withoutSheets} detailil lehe käsitsemine arvestamata (nesting puudub, lisatud ainult detaili käsitsemine ja töö ühiste tegevuste osa)"
                    : "";
            job.Warnings.Add($"Inimfaktor lisatud Monitori aegadesse ({Num1(added)} min); ajad ei võrdu TruTopsiga{sheetNote}");
        }
        return added;
    }

    /// <summary>"34,5": üks koht pärast koma, koma kümnendmärgina, lokaadist sõltumata (hoiatuse tekst).</summary>
    private static string Num1(double value)
        => value.ToString("0.#", Inv).Replace('.', ',');

    // ─── Kirjutamine ─────────────────────────────────────────────────────────

    /// <summary>Kirjutab "Table p. 1" lehe töövihikusse (leht peab puuduma). Tagastab ridade arvu ja hoiatused.</summary>
    public static MonitorSheetResult Write(IXLWorkbook wb, MonitorSheetJob job)
        => Write(wb, new[] { job });

    /// <summary>2.7.31 (partiid, Jüri 26.10): mitu tööd ühele "Table p. 1" lehele – iga partii (oma masin, materjal ja paksus) on oma töö
    /// oma masinakoodiga ("Part group : {kood} / {materjal}" ja "20 / Operation: {kood}"), ilma vahe- või päisereata. Jüri 28.10 (TruTopsi
    /// näidis, sama detail kolmel masinal): kõigepealt KÕIGI tööde „Part group” read (tööde ja materjaligruppide järjekorras), siis kõigi
    /// detailide marsruudid samas järjekorras – nii loeb Monitor faili nagu TruTops Calculate'i väljundit. Ühe tööga on leht sama mis
    /// <see cref="Write(IXLWorkbook, MonitorSheetJob)"/>-il. Mitme töö hoiatustele lisatakse ette partii nimi (<see cref="MonitorSheetJob.BatchLabel"/>).</summary>
    public static MonitorSheetResult Write(IXLWorkbook wb, IReadOnlyList<MonitorSheetJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        if (jobs.Count == 0) throw new ArgumentException("Monitori lehel peab olema vähemalt üks töö.", nameof(jobs));
        var ws = wb.Worksheets.Add(SheetName);
        ws.ShowGridLines = false;

        // Jüri 28.10 (TruTopsi näidis): kõigepealt kõigi tööde kõik „Part group” read, siis kõigi detailide marsruudid samas järjekorras.
        var groups = jobs.SelectMany(Groups).ToList();
        // 2.7.37: veerg B on praak % (TruTops Calculate'i „Waste”), üks arv masina ja materjali kohta – sama, mida kasutab Pistiku vaade.
        var scrap = new Dictionary<(string, string), double>();
        var pistikInput = ToPistikInput(jobs);
        foreach (var pg in pistikInput.Groups) scrap[(pg.WorkCenter, pg.Material)] = pg.ScrapPercent;
        // Märgis, et selle faili veerg B on praak % (kuni 2.7.36 oli seal lehe kaal): Pistiku lugeja (PistikExcel) hoiatab märgiseta Calculaatori faili eest.
        if (!wb.CustomProperties.Any(p => p.Name == ScrapMarkerName)) wb.CustomProperties.Add(ScrapMarkerName, ScrapMarkerValue);
        int row = 1, sheetRows = 0;
        foreach (var g in groups)
            foreach (var sheet in g.Sheets)
            {
                double scrapPercent = scrap.TryGetValue((g.Job.MachineCode, g.MaterialSpec), out double found) ? found : 0.0;
                for (int i = 0; i < Math.Max(1, sheet.RepeatCount); i++)
                {
                    Text(ws, row, 1, g.Label);
                    Text(ws, row, 2, Num(scrapPercent));
                    Text(ws, row, 3, "1,00");
                    row++; sheetRows++;
                }
            }
        foreach (var g in groups)
            row = WriteParts(ws, g, row);

        ws.Column(1).Width = 20; ws.Column(2).Width = 26; ws.Column(5).Width = 20; ws.Column(9).Width = 20;

        bool many = jobs.Count > 1;
        return new MonitorSheetResult
        {
            RowCount = row - 1,
            SheetRowCount = sheetRows,
            PartCount = jobs.Sum(j => j.Parts.Count),
            IsPartial = jobs.Any(j => j.IsPartial),
            Warnings = jobs.SelectMany(j => j.Warnings.Select(w => many && !string.IsNullOrWhiteSpace(j.BatchLabel) ? $"{j.BatchLabel.Trim()}: {w}" : w)).ToList(),
            // 2.7.37: veeru B praagi märkused (üle 60 %, kulu ei saa arvutada, detailid kulust raskemad) – kutsuja näitab neid koos hoiatustega.
            ScrapNotes = pistikInput.Notes.Where(n => n.Contains("praa", StringComparison.Ordinal) && !n.Contains("paigutus puudub", StringComparison.Ordinal)).ToList(),
        };
    }

    /// <summary>Ühe töö materjaligrupp: „Part group” tekst, lehed ja detailid.</summary>
    private sealed record SheetGroup(MonitorSheetJob Job, string Label, string MaterialSpec, MaterialConfig? Material, double ThicknessMm,
        IReadOnlyList<NestSheet> Sheets, IReadOnlyList<MonitorPartLine> Parts);

    /// <summary>Töö materjaligrupid esinemise järjekorras: kõigepealt lehtede materjalid, siis detailid, millel lehti pole
    /// (Kalkulatsiooni eksport ilma nestita). Materjalid/paksused ei jaga kunagi sama lehte (vt PackingSolverNestingService),
    /// seega lehe materjal on selle esimese paigutatud detaili oma.</summary>
    private static IEnumerable<SheetGroup> Groups(MonitorSheetJob job)
    {
        var matMap = job.Materials.ToDictionary(m => m.Key, m => m);
        var comparer = StringComparer.OrdinalIgnoreCase;
        var groupKeys = new List<string>();
        foreach (var key in job.Sheets.Select(SheetMaterialKey).Concat(job.Parts.Select(p => p.MaterialKey)))
            if (!groupKeys.Contains(key, comparer)) groupKeys.Add(key);

        foreach (var key in groupKeys)
        {
            var mat = FindMaterial(matMap, key);
            var groupSheets = job.Sheets.Where(s => comparer.Equals(SheetMaterialKey(s), key)).ToList();
            var groupParts = job.Parts.Where(p => comparer.Equals(p.MaterialKey, key)).ToList();
            double thicknessMm = mat?.ThicknessMm
                ?? (groupParts.FirstOrDefault()?.ThicknessMm ?? groupSheets.FirstOrDefault()?.PlacedParts[0].Part.ThicknessMm ?? 0);
            string materialSpec = MaterialSpec(mat, thicknessMm);
            yield return new SheetGroup(job, $"Part group : {job.MachineCode} / {materialSpec}", materialSpec, mat, thicknessMm, groupSheets, groupParts);
        }
    }

    /// <summary>Grupi iga unikaalse detaili marsruut alates reast <paramref name="row"/>: 10 JOONEST, 20 pink, 2.7.31: lisaoperatsioonid
    /// (30, 40 … – töökava ja Alt+G), viimasena KOMPL; lisaoperatsioonideta detailil kolm rida. Tagastab järgmise vaba rea.</summary>
    private static int WriteParts(IXLWorksheet ws, SheetGroup g, int row)
    {
        var job = g.Job;
        foreach (var part in g.Parts)
        {
            int quantity = Math.Max(1, part.Quantity);
            string perPiece = Num(part.CutTimeMin);
            string total = Num(part.CutTimeMin * quantity);
            foreach (var step in WorkPlans.Route(job.MachineCode, part.ExtraOperations))
            {
                bool machineStep = step.Number == 20;
                WriteOp(ws, row++, part, $"{step.Number} / Operation: {(machineStep ? job.MachineCode : step.Code)}",
                    machineStep ? total : "0,00", machineStep ? perPiece : "0,00", g.MaterialSpec, quantity, job.Company);
            }
        }
        return row;
    }

    private static void WriteOp(IXLWorksheet ws, int row, MonitorPartLine part, string operation,
        string cTime, string dTime, string materialSpec, int quantity, string company)
    {
        Text(ws, row, 1, part.MonitorName);                       // A: joonise nimi (failinimi koguse tähisega) või detaili nimi
        Text(ws, row, 2, operation);                              // B: operatsiooni number + nimi
        Text(ws, row, 3, cTime);                                  // C: aeg kokku (tüki aeg × kogus)
        Text(ws, row, 4, dTime);                                  // D: aeg ühe tüki kohta
        Text(ws, row, 5, materialSpec);                           // E: paksus + materjali mark
        var f = ws.Cell(row, 6);                                  // F: tüki kaal kg (arv, 2 kohta) — MITTE hind
        f.Value = Math.Round(part.WeightKg, 2, MidpointRounding.AwayFromZero);
        f.Style.NumberFormat.Format = "0.00";
        Text(ws, row, 7, quantity.ToString(Inv));                 // G: kogus
        if (!string.IsNullOrWhiteSpace(company))
            Text(ws, row, 8, company);                            // H: ettevõtte/kliendi nimi, kui seadistatud
        Text(ws, row, 9, part.MonitorName);                       // I: kordab veergu A
    }

    /// <summary>Tekstilahter täpselt nagu TruTopsil (vorming "@", nii et ka "5" või "0,77" jäävad tekstiks).</summary>
    private static void Text(IXLWorksheet ws, int row, int col, string value)
    {
        var cell = ws.Cell(row, col);
        cell.Value = value;
        cell.Style.NumberFormat.Format = "@";
    }

    // ─── Abi ─────────────────────────────────────────────────────────────────

    /// <summary>"0,77": kaks kohta pärast koma, koma kümnendmärgina, lokaadist sõltumata.</summary>
    public static string Num(double value)
        => value.ToString("0.00", Inv).Replace('.', ',');

    /// <summary>Veeru E ja „Part group” materjalitekst. TruTops kirjutab sinna täpselt materjali nime (TcMaterial.m_name =
    /// materials.json "name": „2,0 AW5754 H22”, „10 S355 J2” – paksus ≥ 10 mm ilma komata), seega eelistatakse
    /// <see cref="MaterialConfig.Name"/>, kui see on olemas. Nimeta materjalil koostatakse senine „{paksus} {mark}”: paksus komaga,
    /// vähemalt üks koht, aga ümardamata ("1,25 AW5754 H22", "0,75 DC01" — "0,0" vorming teeks neist "1,3" ja "0,8", mille järgi
    /// Monitor materjali ei leia); tundmatu materjal → "2,0 mm".</summary>
    public static string MaterialSpec(MaterialConfig? mat, double thicknessMm)
    {
        if (mat != null && !string.IsNullOrWhiteSpace(mat.Name))
            return mat.Name.Trim();
        string thickness = (mat?.ThicknessMm ?? thicknessMm).ToString("0.0##", Inv).Replace('.', ',');
        return mat != null ? $"{thickness} {mat.Mark}".Trim() : $"{thickness} mm";
    }

    /// <summary>Detaili veeru E materjalitekst nagu <see cref="Write(IXLWorkbook, MonitorSheetJob)"/> selle kirjutab (Monitori API
    /// pakkumise rea kirjeldus, Integrations.MonitorErpRowMapping).</summary>
    public static string PartMaterialSpec(MonitorSheetJob job, MonitorPartLine part)
    {
        var mat = FindMaterial(job.Materials.ToDictionary(m => m.Key, m => m), part.MaterialKey);
        return MaterialSpec(mat, mat?.ThicknessMm ?? part.ThicknessMm);
    }

    /// <summary>Täisliku lehe kaal kg-des (mõõdud × paksus × tihedus): materjalikulu, kui jäägireeglit ei ole. (Kuni 2.7.36 kirjutati
    /// see ekslikult „Part group” rea veergu B; seal on praak %.)</summary>
    public static double SheetWeightKg(NestSheet sheet, double thicknessMm, double densityGCm3)
    {
        double areaM2 = (sheet.Width * sheet.Height) / 1_000_000.0;
        double thicknessM = thicknessMm / 1000.0;
        double densityKgM3 = densityGCm3 * 1000.0;
        return areaM2 * thicknessM * densityKgM3;
    }

    /// <summary>Koguse tähis ja korrastaja <c>_joonisN</c> failinime lõpus (sama reegel mis SorterOutputFolder.ParseFileName: <c>_16TK</c>,
    /// <c>_2 tk</c>, <c>-3pce</c>, <c>(6tk)</c>, seejärel valikuline <c>_joonis2</c>).</summary>
    private static readonly System.Text.RegularExpressions.Regex DrawingNameSuffix = new(
        @"^(?:(?:[_\-\s]+|\s*\()\d+\s*(?:TK|PCE|PCS|PC)\.?\)?)?\s*(?:_joonis\d+)?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Jüri 28.10: Monitori veergude A ja I nimi nagu TruTopsil = joonise failinimi ilma laiendita (koos koguse tähisega,
    /// „EM-2758_7688+B_16TK.dxf” → „EM-2758_7688+B_16TK”). Ainult siis, kui rea nimi on failinimest tuletatud (failinimi = nimi +
    /// koguse tähis / <c>_joonisN</c>); ümbernimetatud rida, mitme detailiga joonis (POS1 …) või failita rida → tühi (kasutatakse rea nime).</summary>
    public static string DrawingName(Part part)
    {
        string name = part?.Name?.Trim() ?? string.Empty;
        string path = part?.FilePath?.Trim() ?? string.Empty;
        if (name.Length == 0 || path.Length == 0) return string.Empty;
        string file = path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
        string stem = Path.GetFileNameWithoutExtension(file).Trim();
        if (stem.Length < name.Length || !stem.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return string.Empty;
        return DrawingNameSuffix.IsMatch(stem[name.Length..]) ? stem : string.Empty;
    }

    private static string SheetMaterialKey(NestSheet sheet)
        => sheet.PlacedParts.Count > 0 ? sheet.PlacedParts[0].Part.MaterialKey : string.Empty;

    /// <summary>Otsib materjali võtme järgi; kui täpne vaste puudub (nt tühikud/suurtäheerinevus mõne vanema
    /// projektifaili salvestises), proovitakse trimmitud, tõstutundetut vastet enne alistumist.</summary>
    private static MaterialConfig? FindMaterial(Dictionary<string, MaterialConfig> matMap, string materialKey)
    {
        if (string.IsNullOrWhiteSpace(materialKey)) return null;
        if (matMap.TryGetValue(materialKey, out var exact)) return exact;
        return matMap.Values.FirstOrDefault(m =>
            string.Equals(m.Key?.Trim(), materialKey.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Üks eksporditav detail: kalkulatsiooni tulemused tüki kohta ja eksporditav kogus.</summary>
public sealed record MonitorPartLine(string Id, string Name, string MaterialKey, double ThicknessMm,
    double CutTimeMin, string CutTimeStatus, double WeightKg, int Quantity)
{
    /// <summary>Jüri 28.10: joonise failinimi ilma laiendita (<see cref="MonitorSheetWriter.DrawingName"/>); tühi = rea nimi.</summary>
    public string DrawingName { get; init; } = string.Empty;

    /// <summary>Monitori veergude A ja I nimi: <see cref="DrawingName"/>, puudumisel <see cref="Name"/>. Hoiatused kasutavad rea nime.</summary>
    public string MonitorName => string.IsNullOrWhiteSpace(DrawingName) ? Name : DrawingName;

    /// <summary>2.7.31: lisaoperatsioonid pingi ja KOMPL-i vahel (detaili lisatööde koodid järjekorras); tühi = ainult 10/20/30.</summary>
    public IReadOnlyList<string> ExtraOperations { get; init; } = Array.Empty<string>();

    public static MonitorPartLine From(Part p, int quantity)
        => new(p.Id, p.Name, p.MaterialKey, p.ThicknessMm, p.CutTimeMin, p.CutTimeStatus ?? string.Empty, p.WeightKg, quantity)
        { ExtraOperations = WorkPlans.CleanExtras((p.Operations ?? new()).Select(o => o.Code)), DrawingName = MonitorSheetWriter.DrawingName(p) };
}

/// <summary>Kirjutamiseks valmis töö: lehed, unikaalsed detailid kogustega ja enne kirjutamist leitud hoiatused.</summary>
public sealed class MonitorSheetJob
{
    public IReadOnlyList<NestSheet> Sheets { get; init; } = Array.Empty<NestSheet>();
    /// <summary>Unikaalsed detailid kogustega; <see cref="MonitorSheetWriter.ApplyHumanFactor"/> asendab need inimfaktoriga aegadega.</summary>
    public IReadOnlyList<MonitorPartLine> Parts { get; set; } = Array.Empty<MonitorPartLine>();
    public IReadOnlyList<MaterialConfig> Materials { get; init; } = Array.Empty<MaterialConfig>();
    public string MachineCode { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public string Company { get; init; } = string.Empty;
    /// <summary>2.7.31: partii nimi mitme partii failis (hoiatuste ees, nt „Partii 2 · 15 mm S355”); tühi = üks töö.</summary>
    public string BatchLabel { get; set; } = string.Empty;
    /// <summary>Nesti kogused erinevad kalkulatsioonist — kutsuja peab enne kirjutamist kinnitust küsima ja olek ütleb OSALINE.</summary>
    public bool IsPartial { get; set; }
    public string PartialMessage { get; set; } = string.Empty;
    /// <summary>Aegadesse lisatud inimfaktor minutites kokku (0 = lisamata, xlsx = TruTopsi ajad).</summary>
    public double HumanFactorMin { get; set; }
    /// <summary>2.7.32 (kiri p 3.3): Nestingu valitud jäägi äralõige ja vahe (töö kirjeldus). Monitori lehte see EI muuda: veerg B on alati
    /// täislehe kaal (<see cref="MonitorSheetWriter.SheetWeightKg"/>, Jüri 28.10 TruTopsi näidise järgi); kulu kg on Tulemuse statistikas
    /// (<see cref="NestMaterialUse.ConsumedWeightKg"/>).</summary>
    public NestTrimRule? Trim { get; set; }
    public List<string> Warnings { get; } = new();
}

public sealed class MonitorSheetResult
{
    public int RowCount { get; init; }
    public int SheetRowCount { get; init; }
    public int PartCount { get; init; }
    public bool IsPartial { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    /// <summary>2.7.37: märkused veeru B praagi kohta (nt praak üle 60 % – nii palju läheb pistikus detailide materjaliridadele).</summary>
    public IReadOnlyList<string> ScrapNotes { get; init; } = Array.Empty<string>();
}
