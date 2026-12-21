namespace FinestSteelCalculator.Infrastructure.Services.Lst;

/// <summary>
/// TRUMPFi .LST veerg on tuvastatav <b>id</b> järgi (rida <c>MM,AT,1,&lt;id&gt;,1,1,,'&lt;nimi&gt;',,'&lt;ühik&gt;',T|Z</c>; TRUMPFi
/// programmeerimisjuhend P338EN ptk 1: veeru id on püsiv võti), mitte nime järgi: sama id all on eri TruTopsi väljaannetes erinev
/// nimi. Register sisaldab väljad, mida <see cref="LstLttImporter"/> loeb (2.7.17 nc N2). Id-d on tuletatud 14 477 kohaliku
/// .LST-faili päistest (24 660 programmi, TC16 / TC33 / TC41 / TC44): igal kanoonilisel nimel on korpuses täpselt üks id ja igal
/// sellel id-l ainult nimevariandid, mitte teine väli.
/// <list type="bullet">
/// <item>PierceLine-N/-R väljad: „PCS-EINS-N Zeit” (vanem nimi, 3 faili) ja „LT_EINST_NOR_ZEIT_PCS” (andmebaasi veerunimi, 4 faili);</item>
/// <item>kõik LTT_STAMM väljad: andmebaasi veerunimed „LT_ALL_…”, „LT_SCH_…”, „LT_EINST_…”, „LT2_…” (4 faili; üks neist nimetab
///   Tabellenidentifikatori „LT2_VIEWER_NAME”);</item>
/// <item>EINRICHTEPLAN_INFO, SHEET_TECH, LEAD_IN: ingliskeelsed nimed („Date”, „Thickness”, „LengthLarge”; 3 faili).</item>
/// </list>
/// Veeruotsing (<see cref="LstTable.IndexOf(string)"/>): kanoonilisele nimele vastav id kui see tabelis on, muidu nimi
/// (normaliseeritult). Registris puuduv nimi otsitakse ainult nime järgi nagu varem.
/// </summary>
public static class LstColumnIds
{
    /// <summary>tabel (suurtähtedega) → kanooniline nimi → id.</summary>
    private static readonly Dictionary<string, (string Name, int Id)[]> Source = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EINRICHTEPLAN_INFO"] = new (string Name, int Id)[]
        {
            ("Datum", 80),
        },
        ["SHEET_TECH"] = new (string Name, int Id)[]
        {
            ("Blechmass Z", 40), ("Werkstoffkennung", 290),
        },
        ["LEAD_IN"] = new (string Name, int Id)[]
        {
            ("Geradenlaenge kleine Kontur", 170), ("Geradenlaenge grosse Kontur", 190),
        },
        ["LTT_STAMM"] = new (string Name, int Id)[]
        {
            ("Tabellenidentifikator", 10), ("Maschinentyp", 80), ("Lasernennleistung", 90),
            ("Material", 100), ("Materialdicke", 110), ("Linsenbrennweite", 120),
            ("Duesentyp Duesendurchmesser", 130), ("Gasspuelen Schneiden-Einst", 150), ("Gasspuelen Einst-Schneiden", 160),
            ("SCHN red. Beschleunigung", 180), ("SCHN Beschleunigung", 190), ("SCHN Eckenkuehlzeit", 200),
            ("SCHN Gasart Schneiden", 220), ("SCHN-GR Schnittspalt", 240), ("SCHN-GR-N Laserleistung", 250),
            ("SCHN-GR-N Geschwindigkeit", 270), ("SCHN-GR-N Duesenabstand", 280), ("SCHN-GR-N Gasdruck", 290),
            ("SCHN-GR-R Laserleistung", 300), ("SCHN-GR-R Geschwindigkeit", 320), ("SCHN-GR-R Duesenabstand", 330),
            ("SCHN-GR-R Gasdruck", 340), ("SCHN-MI Schnittspalt", 350), ("SCHN-MI-N Laserleistung", 360),
            ("SCHN-MI-N Geschwindigkeit", 380), ("SCHN-MI-N Duesenabstand", 390), ("SCHN-MI-N Gasdruck", 400),
            ("SCHN-MI-R Laserleistung", 410), ("SCHN-MI-R Geschwindigkeit", 430), ("SCHN-MI-R Duesenabstand", 440),
            ("SCHN-MI-R Gasdruck", 450), ("SCHN-KL Schnittspalt", 460), ("SCHN-KL-N Laserleistung", 470),
            ("SCHN-KL-N Geschwindigkeit", 490), ("SCHN-KL-N Duesenabstand", 500), ("SCHN-KL-N Gasdruck", 510),
            ("SCHN-KL-R Laserleistung", 520), ("SCHN-KL-R Geschwindigkeit", 540), ("SCHN-KL-R Duesenabstand", 550),
            ("SCHN-KL-R Gasdruck", 560), ("EINS-N Zeit", 580), ("EINS-N Duesenabstand", 600),
            ("EINS-N Gasart", 620), ("EINS-N Gasdruck", 630), ("EINS-R Zeit", 650),
            ("EINS-R Duesenabstand", 670), ("EINS-R Gasart", 690), ("EINS-R Gasdruck", 700),
            ("ABDA Zeit", 730), ("ABDA Duesenabstand", 740), ("ABDA Laserleistung", 750),
            ("ABDA Geschwindigkeit", 770), ("ABDA Gasart", 780), ("ABDA Gasdruck", 790),
            ("KENN Duesenabstand", 810), ("KENN Laserleistung", 820), ("KENN Geschwindigkeit", 840),
            ("KENN Gasart", 850), ("KENN Gasdruck", 860), ("EINS-N Zeit SprintLas", 1150),
            ("Beschleunigung Sonderbearb.", 2060), ("PierceLine-N Zeit", 2090), ("PierceLine-N Duesenabstand", 2110),
            ("PierceLine-N Gasart", 2130), ("PierceLine-N Gasdruck", 2140), ("PierceLine-R Zeit", 2190),
            ("PierceLine-R Duesenabstand", 2210), ("PierceLine-R Gasart", 2230), ("PierceLine-R Gasdruck", 2240),
            ("Material-Standard", 2290), ("ISO-Material Name", 2630),
        },
    };

    /// <summary>tabel → normaliseeritud kanooniline nimi → id (<see cref="LstFileReader.NormalizeName"/>).</summary>
    private static readonly Dictionary<string, Dictionary<string, int>> ByName = Build(n => LstFileReader.NormalizeName(n));
    /// <summary>tabel → id → normaliseeritud kanooniline nimi.</summary>
    private static readonly Dictionary<string, Dictionary<int, string>> ById = BuildReverse();

    private static Dictionary<string, Dictionary<string, int>> Build(Func<string, string> norm)
    {
        var all = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (table, fields) in Source)
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (name, id) in fields) d[norm(name)] = id;
            all[table] = d;
        }
        return all;
    }

    private static Dictionary<string, Dictionary<int, string>> BuildReverse()
    {
        var all = new Dictionary<string, Dictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (table, byName) in ByName)
            all[table] = byName.ToDictionary(kv => kv.Value, kv => kv.Key);
        return all;
    }

    /// <summary>Registri tabelid (suurtähtedega, nagu LST-is).</summary>
    public static IEnumerable<string> Tables => Source.Keys;

    /// <summary>Kanooniline nimi → id registris; <paramref name="normalizedName"/> = <see cref="LstFileReader.NormalizeName"/> tulemus.</summary>
    public static bool TryGetId(string table, string normalizedName, out int id)
    {
        id = 0;
        return table != null && ByName.TryGetValue(table, out var d) && d.TryGetValue(normalizedName, out id);
    }

    private static readonly Dictionary<string, (string NormalizedName, int Id)[]> FieldList = ByName.ToDictionary(
        kv => kv.Key, kv => kv.Value.Select(f => (f.Key, f.Value)).ToArray(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Tabeli registrisse kuuluvad väljad (normaliseeritud kanooniline nimi, id); tundmatu tabel → tühi.</summary>
    public static IReadOnlyList<(string NormalizedName, int Id)> Fields(string table)
        => table != null && FieldList.TryGetValue(table, out var f) ? f : Array.Empty<(string, int)>();

    /// <summary>Id → normaliseeritud kanooniline nimi registris (puudub → false).</summary>
    public static bool TryGetName(string table, int id, out string normalizedName)
    {
        normalizedName = string.Empty;
        return table != null && ById.TryGetValue(table, out var d) && d.TryGetValue(id, out normalizedName!);
    }

    /// <summary>Registri väljad (tabel, kanooniline nimi, id): aruanded ja testid.</summary>
    public static IEnumerable<(string Table, string Name, int Id)> All
        => Source.SelectMany(kv => kv.Value.Select(f => (kv.Key, f.Name, f.Id)));
}
