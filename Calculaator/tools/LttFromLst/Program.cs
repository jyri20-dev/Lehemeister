using System.Diagnostics;
using System.Globalization;
using System.Text;
using FinestSteelCalculator.Infrastructure.Services.Lst;

// Masina LTT tabel TruTopsi .LST-failidest (Calculaator 2.7.16, spetsifikatsioon ptk 1.3.5 ja 8.1).
// Loeb kaustad rekursiivselt (*.LST, cp1252, mitu programmi failis), tuvastab masina LTT_STAMM.Maschinentyp + Lasernennleistung
// järgi (TC44/24000 → laser1, TC41/8000 → disc) ja kirjutab kohaliku ltt_lst.json-i (sama vorm kui cutting_parameters.json).
// Olemasolevas väljundfailis asendatakse ainult samade (grupp, võimsus) read. Allikaid ainult loetakse.
// Väljund on proprietaarne (TRUMPF/FinEst tehnoloogia): ConfigData\ltt_lst.json on .gitignore-is – ära kommiti.
//
// dotnet run -c Release --project tools\LttFromLst -- --src <kaust> [--src …] --out <tee\ltt_lst.json>
//     [--since yyyy-MM-dd] [--machine laser1|disc|all|TC44/24000]

Console.OutputEncoding = Encoding.UTF8;
var sources = new List<string>();
string? outPath = null;
DateTime? since = null;
var machines = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{a} vajab väärtust");
    try
    {
        switch (a)
        {
            case "--src": sources.Add(Next()); break;
            case "--out": outPath = Next(); break;
            case "--since":
                var s = Next();
                if (!DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return Usage($"--since peab olema kujul yyyy-MM-dd (oli „{s}”)");
                since = d;
                break;
            case "--machine": machines.Add(Next()); break;
            case "-h": case "--help": return Usage(null);
            default: return Usage($"tundmatu argument „{a}”");
        }
    }
    catch (ArgumentException ex) { return Usage(ex.Message); }
}
if (sources.Count == 0) return Usage("--src on kohustuslik (vähemalt üks kaust)");
if (string.IsNullOrWhiteSpace(outPath)) return Usage("--out on kohustuslik (vaikimisi repo ConfigData-sse ei kirjutata)");

var options = new LstImportOptions { Since = since };
foreach (var m in machines.SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
{
    if (m.Equals("all", StringComparison.OrdinalIgnoreCase)) { options.Machines.Clear(); break; }
    if (LstLttImporter.KnownMachines.TryGetValue(m, out var gp)) { options.Machines.Add(gp); continue; }
    var parts = m.Split('/');
    if (parts.Length == 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pw) && parts[0].Trim().Length > 0)
    {
        options.Machines.Add((parts[0].Trim().ToUpperInvariant(), pw));
        continue;
    }
    return Usage($"tundmatu masin „{m}” (laser1, disc, fiiber, all või GRUPP/VÕIMSUS, nt TC44/24000)");
}

var sw = Stopwatch.StartNew();
Console.WriteLine($"LST → LTT: {sources.Count} allikat, masinad: {(options.Machines.Count == 0 ? "kõik" : string.Join(", ", options.Machines.Select(x => $"{x.Group}/{x.PowerW}")))}"
                  + (since is { } sd ? $", alates {sd:yyyy-MM-dd}" : ""));
var (table, report) = LstLttImporter.Import(sources, options);
Console.Write(report.ToString());
if (table.RowCount == 0)
{
    Console.WriteLine("Ühtegi LTT tabelit ei leitud – väljundfaili ei kirjutatud.");
    return 1;
}
var saved = LstLttImporter.Save(table, outPath!);
Console.WriteLine($"Kirjutatud {Path.GetFullPath(outPath!)}: {saved.RowCount} rida ({table.RowCount} uut/uuendatud), sõrmejälg {saved.Fingerprint}, {sw.Elapsed.TotalSeconds:0.0} s");
return 0;

static int Usage(string? error)
{
    if (error != null) Console.Error.WriteLine("Viga: " + error);
    Console.WriteLine("Kasutus: dotnet run -c Release --project tools\\LttFromLst -- --src <kaust> [--src …] --out <tee\\ltt_lst.json> [--since yyyy-MM-dd] [--machine laser1|disc|all]");
    return error == null ? 0 : 2;
}
