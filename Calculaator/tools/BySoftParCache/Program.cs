using System.Globalization;
using System.Text;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

// BySofti PAR-vahemälu (bysoft_par.json) ühe masina kohta: loeb PAR-kausta (*.PAR XML) ja lõikereeglistiku kausta
// (ByFiber_N2.box, ByFiber_O2.box) AINULT LUGEMISEKS ja asendab väljundfailis ainult selle masina read; teiste masinate read
// jäävad. Väljundi olemasolul jääb vanast failist varukoopia <fail>.backup_<aeg>. --out on kohustuslik (repo ConfigData-sse
// vaikimisi ei kirjutata). Fail on Bystronicu omand: ära kommiti.
//
//   dotnet run -c Release --project tools\BySoftParCache -- --machine star12|fiiber --par <PAR-kaust> --rules <reeglistiku kaust> --out <bysoft_par.json>
//   [--dry-run]  (ainult aruanne, faili ei kirjutata)   [--verbose]  (vahelejäetud failid põhjustega)
Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

string? machine = null, par = null, rules = null, outPath = null;
bool dryRun = false, verbose = false;
for (int i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} vajab väärtust");
    switch (args[i])
    {
        case "--machine": machine = Next(); break;
        case "--par": par = Next(); break;
        case "--rules": rules = Next(); break;
        case "--out": outPath = Next(); break;
        case "--dry-run": dryRun = true; break;
        case "--verbose": verbose = true; break;
        case "-h" or "--help": Usage(); return 0;
        default: Console.Error.WriteLine($"Tundmatu argument: {args[i]}"); Usage(); return 2;
    }
}
if (string.IsNullOrWhiteSpace(machine) || string.IsNullOrWhiteSpace(par) || string.IsNullOrWhiteSpace(outPath))
{
    Console.Error.WriteLine("--machine, --par ja --out on kohustuslikud.");
    Usage();
    return 2;
}
if (string.IsNullOrWhiteSpace(rules))
    Console.Error.WriteLine("Hoiatus: --rules puudub – kõik augud arvutatakse komplektiga S0.");
if (machine is not ("star12" or "fiiber"))
    Console.Error.WriteLine($"Hoiatus: masin „{machine}” ei ole star12 ega fiiber (tarnitud PAR-mudeli parameetrid on ainult neil).");

try
{
    var (imported, report) = BySoftParImporter.Import(machine!, par!, rules ?? string.Empty);
    Console.WriteLine(report.Summary());
    foreach (var g in imported.Rows.Where(r => r.Set == 0).GroupBy(r => (r.Family, r.Gas)).OrderBy(g => g.Key.Family).ThenBy(g => g.Key.Gas))
        Console.WriteLine($"  {g.Key.Family} {g.Key.Gas}: {g.Count()} paksust {g.Min(r => r.ThicknessMm):0.##}–{g.Max(r => r.ThicknessMm):0.##} mm");
    var reasons = report.Skipped.GroupBy(s => s.Reason.Split(':')[0].Split('(')[0].Trim()).OrderByDescending(g => g.Count());
    foreach (var g in reasons)
        Console.WriteLine($"  vahele jäetud: {g.Key} × {g.Count()}");
    if (verbose)
        foreach (var (file, reason) in report.Skipped)
            Console.WriteLine($"    {file}: {reason}");
    if (imported.Rows.Count == 0)
    {
        Console.Error.WriteLine("Ühtegi PAR-rida ei loetud – väljundit ei muudeta.");
        return 1;
    }
    if (dryRun)
    {
        Console.WriteLine("--dry-run: faili ei kirjutatud.");
        return 0;
    }
    var table = BySoftParImporter.Load(outPath!) ?? new BySoftParTable();
    int others = table.Rows.Count(r => !string.Equals(r.MachineId, machine, StringComparison.OrdinalIgnoreCase));
    table.ReplaceMachine(machine!, imported);
    table.Generated = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
    string backup = BySoftParImporter.Save(table, outPath!);
    Console.WriteLine($"Kirjutatud {Path.GetFullPath(outPath!)}: {machine} {imported.Rows.Count} rida + {imported.Rules.Count} reeglit, "
        + $"teiste masinate ridu alles {others}; sõrmejälg {table.Fingerprint}" + (backup.Length > 0 ? $"; varukoopia {Path.GetFileName(backup)}" : ""));
    return 0;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException
                           or ArgumentException)
{
    Console.Error.WriteLine("Viga: " + ex.Message);
    return 1;
}

static void Usage() => Console.WriteLine(
    @"Kasutus: dotnet run -c Release --project tools\BySoftParCache -- --machine star12|fiiber --par <PAR-kaust> "
    + @"--rules <CuttingRuleSets kaust> --out <ConfigData\bysoft_par.json> [--dry-run] [--verbose]");
