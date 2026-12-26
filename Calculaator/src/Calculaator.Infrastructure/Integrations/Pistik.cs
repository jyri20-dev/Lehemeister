using System.Globalization;
using System.Text.Json;

namespace FinestSteelCalculator.Infrastructure.Integrations;

/// <summary>Pistiku töökeskuse seaded (endise pistiku config.json rida): käivitusaeg ja tsükli (lehe) vahetuse aeg minutites ning kas
/// masina seadistusaeg jagatakse sama operatsiooni ja materjali detailide vahel kaalu järgi.</summary>
public sealed class PistikWorkCenter
{
    public string Code { get; set; } = "";
    public double StartupMin { get; set; }
    public double CycleExchangeMin { get; set; }
    public bool SetupDivided { get; set; } = true;
}

/// <summary>
/// 2.7.36 (Jüri 26.12.2026: „Vaata E:\ pistik, ja lisa need või selle funksioon ka kohe sinna calculaatorisse, oleks eraldi see pistik"):
/// seaded, mis endisel pistikul olid failides config.ini ja config.json. Ühenduse seaded (server, ettevõte, kasutaja) on
/// <see cref="MonitorErpSettings"/>-is; siin on ainult pistiku enda omad. Fail: <see cref="PistikSettingsStore"/>.
/// </summary>
public sealed class PistikSettings
{
    public List<PistikWorkCenter> WorkCenters { get; set; } = DefaultWorkCenters();
    /// <summary>Uue artikli ühiku kood Monitoris (Common/Units, Code).</summary>
    public string UnitCode { get; set; } = "Tk";
    /// <summary>Joonisega artiklile lisatava revisjoni number.</summary>
    public string Revision { get; set; } = "UUS";
    /// <summary>Jooniste juurkaust (võrgukaust); selle all on kaust kliendi nimega. Tühi = jooniseid ei otsita.</summary>
    public string FilesPath { get; set; } = "";
    /// <summary>Monitori failitee kirjeldus (Common/FilePaths, Description), mille alla joonised lingitakse.</summary>
    public string FilesDescription { get; set; } = "Joonised";
    /// <summary>Planeerimisinfo partii suuruse reegel (Monitori LotSizingRule).</summary>
    public int LotSizingRule { get; set; } = 5;
    /// <summary>Tööjaama täht artiklinumbris (üks märk; igal arvutil oma, et numbrid ei kattuks). Vaikimisi määramata: valik on kasutaja
    /// teha, sest endine pistik kasutab oma arvutis juba tähte (C) ja sama täht annaks samal päeval samale kliendile sama numbri.</summary>
    public string Workstation { get; set; } = "";
    /// <summary>Päeva artiklinumbrite loendur: kuupäev kujul yymmdd ja viimane kasutatud number.</summary>
    public string CounterDate { get; set; } = "";
    public int Counter { get; set; }

    /// <summary>Endise pistiku config.json väärtused (seis 26.12.2026).</summary>
    public static List<PistikWorkCenter> DefaultWorkCenters() => new()
    {
        new() { Code = "JOONEST", StartupMin = 15, CycleExchangeMin = 0, SetupDivided = false },
        new() { Code = "DISCL1", StartupMin = 15, CycleExchangeMin = 5, SetupDivided = true },
        new() { Code = "TORU1", StartupMin = 30, CycleExchangeMin = 2, SetupDivided = true },
        new() { Code = "TORU2", StartupMin = 30, CycleExchangeMin = 2, SetupDivided = true },
        new() { Code = "FIBER1", StartupMin = 15, CycleExchangeMin = 5, SetupDivided = true },
        new() { Code = "GAAS", StartupMin = 30, CycleExchangeMin = 30, SetupDivided = true },
        new() { Code = "PLASMA", StartupMin = 30, CycleExchangeMin = 30, SetupDivided = true },
        new() { Code = "PAINDE1", StartupMin = 15, CycleExchangeMin = 0, SetupDivided = false },
        new() { Code = "PAINDE2", StartupMin = 15, CycleExchangeMin = 0, SetupDivided = false },
        new() { Code = "ALLHANGE", StartupMin = 0, CycleExchangeMin = 0, SetupDivided = true },
        new() { Code = "LISATOO", StartupMin = 15, CycleExchangeMin = 0, SetupDivided = true },
        new() { Code = "KEERE", StartupMin = 15, CycleExchangeMin = 0, SetupDivided = true },
        new() { Code = "STAR12", StartupMin = 20, CycleExchangeMin = 10, SetupDivided = true },
        new() { Code = "LIHV", StartupMin = 15, CycleExchangeMin = 0, SetupDivided = true },
        new() { Code = "KOMPL", StartupMin = 9, CycleExchangeMin = 0, SetupDivided = false },
    };

    public PistikWorkCenter? Find(string code)
        => WorkCenters.FirstOrDefault(w => string.Equals(w.Code.Trim(), (code ?? "").Trim(), StringComparison.Ordinal));

    public PistikSettings Clone()
    {
        var copy = (PistikSettings)MemberwiseClone();
        copy.WorkCenters = WorkCenters.Select(w => new PistikWorkCenter { Code = w.Code, StartupMin = w.StartupMin, CycleExchangeMin = w.CycleExchangeMin, SetupDivided = w.SetupDivided }).ToList();
        return copy;
    }
}

/// <summary>Pistiku seadete fail arvuti ja Windowsi kasutaja kohta: <c>%LOCALAPPDATA%\FinestSteelCalculator\pistik.json</c>
/// (nagu monitor.json). Salasõnu siin ei ole. Kirjutus on aatomiline.</summary>
public static class PistikSettingsStore
{
    /// <summary>Faili tee; keskkonnamuutuja CALCULAATOR_PISTIK_JSON asendab selle (testid).</summary>
    public static string ConfigPath =>
        Environment.GetEnvironmentVariable("CALCULAATOR_PISTIK_JSON") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator", "pistik.json");

    /// <summary>Faili puudumisel vaikeseaded. Vigane JSON → <see cref="InvalidDataException"/>.</summary>
    public static PistikSettings Read()
    {
        string path = ConfigPath;
        if (!File.Exists(path)) return new PistikSettings();
        try
        {
            var result = JsonSerializer.Deserialize<PistikSettings>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException($"pistik.json on tühi ({path}).");
            result.WorkCenters ??= PistikSettings.DefaultWorkCenters();
            return result;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"pistik.json ei ole korrektne JSON ({path}): {ex.Message}", ex);
        }
    }

    public static void Save(PistikSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string path = ConfigPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, true);
    }
}

/// <summary>Üks leht (või lehtede rühm) masinal: endise Exceli „Part group" rida – töökeskus, materjal, praak % ja tsüklite (lehtede) arv.</summary>
public sealed record PistikGroup(string WorkCenter, string Material, double ScrapPercent, double Cycles);

/// <summary>Üks detaili operatsioonirida: endise Exceli detailirida (A nimi, B „NN / Operation: KOOD", D tükiaeg, E materjal, F netokaal, G kogus).</summary>
public sealed record PistikRow(string PartName, int OperationNumber, string WorkCenter, double UnitTimeMin, string Material, double NetWeightKg, double Quantity)
{
    /// <summary>Operatsiooni tekst täpselt nagu Exceli veerus B.</summary>
    public string OperationText => $"{OperationNumber.ToString(CultureInfo.InvariantCulture)} / Operation: {WorkCenter}";
}

public sealed class PistikInput
{
    public List<PistikGroup> Groups { get; } = new();
    public List<PistikRow> Rows { get; } = new();
    /// <summary>Märkused sisendi koostamisest (nt paigutus puudub: praak 0 %).</summary>
    public List<string> Notes { get; } = new();
}

public sealed record PistikOperation(int Number, string WorkCenter, double SetupMin, double UnitMin);

/// <summary>Üks Monitori loodav artikkel koos ettevalmistusega.</summary>
public sealed class PistikPart
{
    public string PartName { get; init; } = "";
    public string ArticleNumber { get; set; } = "";
    public string Material { get; init; } = "";
    public double NetWeightKg { get; init; }
    public double Quantity { get; init; }
    /// <summary>Materjalirea kogus kg: netokaal / ((100 − praak %) / 100), 2 kohta.</summary>
    public double MaterialQuantityKg { get; init; }
    /// <summary>Praak %, millega materjali kogus arvutati (operatsiooni 20 masin ja materjal).</summary>
    public double ScrapPercent { get; init; }
    public List<PistikOperation> Operations { get; init; } = new();
    /// <summary>Leitud joonisefailid kujul, mille Monitor saab (<see cref="PistikFiles"/>); täidab eelkontroll.</summary>
    public List<string> DrawingFiles { get; } = new();
    /// <summary>Eelkontrolli märkus selle rea kohta (nt sama kirjeldusega artikkel on Monitoris juba olemas).</summary>
    public string Note { get; set; } = "";
}

public sealed class PistikPlan
{
    public List<PistikPart> Parts { get; } = new();
    /// <summary>Vead, mille tõttu saata ei saa.</summary>
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    /// <summary>Kuupäev (yymmdd) ja viimane loenduri väärtus pärast nummerdamist – salvestatakse saatmise alguses.</summary>
    public string CounterDate { get; set; } = "";
    public int Counter { get; set; }
    public bool CanSend => Errors.Count == 0 && Parts.Count > 0;
}

/// <summary>
/// Pistiku arvutus täpselt endise pistiku (Finest-pistik-yhendus 1.2.3, calculations.py) valemitega – sama sisend peab andma sama
/// tulemuse (kontroll: tests/Monitor.Api, võrdlus käsitsi arvutatud näidetega):
/// <list type="number">
/// <item>praak % masina ja materjali kohta = Σ(praak % × tsüklid) / Σ(tsüklid);</item>
/// <item>masina seadistusaeg = käivitusaeg + (Σ tsüklid − 1) × tsükli vahetuse aeg; operatsioon, mida lehtede ridades ei ole
///   (JOONEST, PAINDE, KOMPL …): seadistusaeg = käivitusaeg, praak 0;</item>
/// <item>materjali kogus (detailil on operatsioon 20) = netokaal / ((100 − praak %) / 100), ümardatud 2 kohta;</item>
/// <item>detaili seadistusaeg: jagamata töökeskusel käivitusaeg; muidu masina aeg / Σ(kogus × netokaal) × (netokaal × kogus)
///   üle sama operatsiooni ja materjali detailide;</item>
/// <item>artiklinumber = kliendi nime 4 esimest märki suurtähtedena + yymmdd + tööjaama täht + 5-kohaline päeva loendur.</item>
/// </list>
/// Erinevus endisest: sama nimega detail kahe eri materjali või kaaluga ning kaal või kogus 0 on siin viga (endine pistik saatis
/// vaikselt esimese rea andmed või asendas kaalu 0,01-ga).
/// </summary>
public static class PistikCalculator
{
    public const int ArticleNumberMax = 20;

    public static string DateKey(DateTime day) => day.ToString("yyMMdd", CultureInfo.InvariantCulture);

    public static PistikPlan Calculate(PistikInput input, PistikSettings settings, string customerName, DateTime today)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(settings);
        var plan = new PistikPlan();
        plan.Warnings.AddRange(input.Notes);
        string customer = (customerName ?? "").Trim();
        if (input.Rows.Count == 0) { plan.Errors.Add("Saadetavaid detaile ei ole."); return plan; }

        // 1.–2. Masin + materjal: praak % ja masina seadistusaeg.
        var machine = new Dictionary<(string Wc, string Material), (double Scrap, double Setup)>();
        foreach (var g in input.Groups.GroupBy(g => (g.WorkCenter, g.Material)))
        {
            double cycles = g.Sum(x => x.Cycles);
            if (cycles <= 0) { plan.Errors.Add($"Töökeskuse {g.Key.WorkCenter} materjalil {g.Key.Material} on lehtede arv 0."); continue; }
            double scrap = g.Sum(x => x.ScrapPercent * x.Cycles) / cycles;
            if (settings.Find(g.Key.WorkCenter) is not { } wc) { MissingWorkCenter(plan, g.Key.WorkCenter); continue; }
            machine[g.Key] = (scrap, wc.StartupMin + (cycles - 1) * wc.CycleExchangeMin);
        }
        foreach (var row in input.Rows)
        {
            var key = (row.WorkCenter, row.Material);
            if (machine.ContainsKey(key)) continue;
            if (settings.Find(row.WorkCenter) is not { } wc) { MissingWorkCenter(plan, row.WorkCenter); continue; }
            machine[key] = (0, wc.StartupMin);
        }
        if (plan.Errors.Count > 0) return plan;

        // Sama nimi = üks artikkel: andmed peavad kõigil ridadel samad olema.
        var names = new List<string>();
        foreach (var byName in input.Rows.GroupBy(r => r.PartName, StringComparer.Ordinal))
        {
            names.Add(byName.Key);
            var first = byName.First();
            if (string.IsNullOrWhiteSpace(byName.Key)) plan.Errors.Add("Detailil puudub nimi.");
            if (byName.Any(r => r.Material != first.Material || r.NetWeightKg != first.NetWeightKg || r.Quantity != first.Quantity))
                plan.Errors.Add($"Detail „{byName.Key}” esineb mitu korda eri materjali, kaalu või kogusega – Monitoris on see üks artikkel. Muuda nime või ühenda read.");
            else if (byName.GroupBy(r => r.OperationNumber).Any(o => o.Count() > 1))
                plan.Errors.Add($"Detail „{byName.Key}” on töös mitu korda (näiteks mitmes partiis) – Monitoris on see üks artikkel. Ühenda read üheks või muuda nime.");
            if (first.NetWeightKg <= 0) plan.Errors.Add($"Detailil „{byName.Key}” puudub kaal.");
            if (first.Quantity <= 0) plan.Errors.Add($"Detailil „{byName.Key}” on kogus 0.");
        }
        if (plan.Errors.Count > 0) return plan;

        // 5. Artiklinumbrid ridade järjekorras.
        plan.CounterDate = DateKey(today);
        int counter = settings.CounterDate == plan.CounterDate ? settings.Counter : 0;
        string prefix = (customer.Length > 4 ? customer[..4] : customer).ToUpperInvariant();
        if (prefix.Length == 0) plan.Errors.Add("Klient on valimata: artiklinumber algab kliendi nime nelja esimese tähega.");
        string station = (settings.Workstation ?? "").Trim();
        if (station.Length != 1) plan.Errors.Add("Pistiku seadetes on tööjaama täht määramata (üks märk). Vali täht, mida ükski teine arvuti ei kasuta – endine pistik kasutab oma arvutis tähte C – ja vajuta „Salvesta seaded ja arvuta uuesti”.");

        foreach (string name in names)
        {
            var rows = input.Rows.Where(r => r.PartName == name).OrderBy(r => r.OperationText, StringComparer.Ordinal).ToList();
            var first = rows[0];
            // 3. Materjali kogus: operatsiooni 20 masina ja materjali praak.
            double scrap = 0, materialKg = first.NetWeightKg;
            if (rows.FirstOrDefault(r => r.OperationText.StartsWith("20", StringComparison.Ordinal)) is { } cut)
            {
                scrap = machine[(cut.WorkCenter, cut.Material)].Scrap;
                if (scrap >= 100 || scrap < 0)
                {
                    plan.Errors.Add($"Töökeskuse {cut.WorkCenter} materjali {cut.Material} praak on {scrap.ToString("0.##", CultureInfo.InvariantCulture)} % – peab olema 0 kuni alla 100.");
                    continue;
                }
                materialKg = Math.Round(first.NetWeightKg / ((100 - scrap) / 100), 2, MidpointRounding.ToEven);
            }
            var part = new PistikPart
            {
                PartName = name, Material = first.Material, NetWeightKg = first.NetWeightKg, Quantity = first.Quantity,
                MaterialQuantityKg = materialKg, ScrapPercent = scrap,
            };
            // 4. Seadistusaeg operatsiooni kaupa.
            foreach (var row in rows)
            {
                var wc = settings.Find(row.WorkCenter)!;
                double setup;
                if (!wc.SetupDivided) setup = wc.StartupMin;
                else
                {
                    // Endine pistik: operation LIKE '%KOOD' AND material_name = materjal.
                    double weights = input.Rows.Where(r => r.Material == row.Material && r.OperationText.EndsWith(row.WorkCenter, StringComparison.Ordinal))
                        .Sum(r => r.Quantity * r.NetWeightKg);
                    setup = weights > 0 ? machine[(row.WorkCenter, row.Material)].Setup / weights * (row.NetWeightKg * row.Quantity) : 0;
                }
                part.Operations.Add(new PistikOperation(row.OperationNumber, row.WorkCenter, setup, row.UnitTimeMin));
            }
            counter++;
            part.ArticleNumber = $"{prefix}{plan.CounterDate}{station}{counter.ToString("00000", CultureInfo.InvariantCulture)}";
            if (part.ArticleNumber.Length > ArticleNumberMax)
                plan.Errors.Add($"Artiklinumber {part.ArticleNumber} on pikem kui {ArticleNumberMax} märki.");
            plan.Parts.Add(part);
        }
        plan.Counter = counter;
        return plan;
    }

    private static void MissingWorkCenter(PistikPlan plan, string code)
    {
        string text = $"Töökeskus {code} puudub Pistiku seadete tabelist (käivitusaeg, tsükli vahetuse aeg).";
        if (!plan.Errors.Contains(text)) plan.Errors.Add(text);
    }

    /// <summary>Monitori aeg: minutid × 600 000 000 (100 ns ühikud), täisarvuks kärbitud nagu endises pistikus.</summary>
    public static long MonitorTicks(double minutes) => (long)(minutes * 600_000_000d);
}

/// <summary>Jooniste otsing nagu endises pistikus: kaustast <c>{FilesPath}\{kliendi nimi}</c> kõik failid, mille nimi on
/// <c>{detaili nimi}.*</c> (ka alamkaustadest). Monitorile antav nimi on <c>\\{klient}\\{suhteline tee}</c> – kahekordsed
/// kaldkriipsud täpselt nagu endine pistik neid saatis.</summary>
public static class PistikFiles
{
    public static string ClientFolder(string filesPath, string customerName)
        => Path.Combine((filesPath ?? "").Trim(), (customerName ?? "").Trim());

    public static string MonitorFileName(string customerName, string relativePath)
        => "\\\\" + customerName + "\\\\" + relativePath;

    /// <summary>Leitud failid detaili nime kaupa. Kausta puudumine ei ole viga (tühi tulemus + märkus kutsujalt).</summary>
    public static Dictionary<string, List<string>> Find(string filesPath, string customerName, IEnumerable<string> partNames, CancellationToken ct = default)
    {
        var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        string folder = ClientFolder(filesPath, customerName);
        if (string.IsNullOrWhiteSpace(filesPath) || string.IsNullOrWhiteSpace(customerName) || !Directory.Exists(folder)) return found;
        var wanted = partNames.Distinct(StringComparer.Ordinal).ToList();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        foreach (string file in Directory.EnumerateFiles(folder, "*", options))
        {
            ct.ThrowIfCancellationRequested();
            string leaf = Path.GetFileName(file);
            // Endine pistik: rglob("{nimi}.*") – nimi + punkt + ükskõik mis.
            foreach (string name in wanted)
                if (leaf.Length > name.Length + 1 && leaf[name.Length] == '.' && leaf.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    string relative = Path.GetRelativePath(folder, file);
                    if (!found.TryGetValue(name, out var list)) found[name] = list = new List<string>();
                    list.Add(MonitorFileName(customerName.Trim(), relative));
                }
        }
        foreach (var list in found.Values) list.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }
}
