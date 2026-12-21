using System.Globalization;
using System.IO;
using System.Text;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// Konfiguratsioonifaili (machines.json, settings.json) import ja eksport: kontroll enne asendust, asendus atomaarselt
/// (ajutine fail samas kaustas + <see cref="File.Replace(string, string, string?)"/>) ja vana fail jääb varukoopiaks
/// <c>&lt;fail&gt;.backup_yyyyMMdd_HHmmss</c> (sama muster, mida Tehnoloogiad leht ja clients.json / cutting_parameters.json
/// varukoopiad kasutavad). Lehed (Masinad, Seaded, Tehnoloogiad) kasutavad seda; failidialoogid on lehtedes.
/// </summary>
public static class ConfigFileExchange
{
    public static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Import: <paramref name="kind"/> = "machines" või "settings". Error-kirjed = importi ei tohi teha.</summary>
    public static List<ValidationIssue> Validate(string kind, string json)
        => kind switch
        {
            "machines" => ConfigValidator.ValidateMachinesJson(json),
            "settings" => ConfigValidator.ValidateSettingsJson(json),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "machines või settings"),
        };

    public static bool HasErrors(IEnumerable<ValidationIssue> issues) => issues.Any(i => i.Severity == Severity.Error);

    /// <summary>Kirjutab <paramref name="content"/> faili <paramref name="targetPath"/> asemele: sisu kirjutatakse ajutisse
    /// faili samas kaustas ja vahetatakse ühe sammuga (poolikut faili ei teki); olemasolev fail jääb varukoopiaks
    /// <c>targetPath.backup_yyyyMMdd_HHmmss</c> (sama sekundi sees _2, _3 …). Tagastab varukoopia tee või tühja, kui
    /// sihtfaili ei olnud.</summary>
    public static string ReplaceFile(string targetPath, string content)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(targetPath)) ?? ".";
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, Path.GetFileName(targetPath) + ".tmp");
        File.WriteAllText(tmp, content, Utf8NoBom);
        if (!File.Exists(targetPath))
        {
            File.Move(tmp, targetPath);
            return string.Empty;
        }
        string backup = BackupPath(targetPath);
        File.Replace(tmp, targetPath, backup, ignoreMetadataErrors: true);
        return backup;
    }

    /// <summary>Nagu <see cref="ReplaceFile(string, string)"/>, aga sisu baitidena (seadete pakett ja varukoopia taastamine:
    /// fail jääb baitidena identseks, kodeeringut ega reavahetusi ei muudeta).</summary>
    public static string ReplaceFile(string targetPath, byte[] content)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(targetPath)) ?? ".";
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, Path.GetFileName(targetPath) + ".tmp");
        File.WriteAllBytes(tmp, content);
        if (!File.Exists(targetPath))
        {
            File.Move(tmp, targetPath);
            return string.Empty;
        }
        string backup = BackupPath(targetPath);
        File.Replace(tmp, targetPath, backup, ignoreMetadataErrors: true);
        return backup;
    }

    /// <summary>Mitme faili tehing (2.7.16 seadete pakett, konfiguratsiooni uuendus, varukoopia taastamine): failid
    /// asendatakse antud järjekorras <see cref="ReplaceFile(string, byte[])"/>-ga; kui mõni samm ebaõnnestub (ka
    /// <paramref name="afterEach"/> viskab – testide süstitud viga), taastatakse kõik juba asendatud failid nende
    /// varukoopiatest ja uued failid kustutatakse, siis visatakse algne erind edasi. Kõik või mitte midagi.
    /// <paramref name="keepBackups"/> = false: õnnestumise korral kustutatakse <c>.backup_</c> failid (zip-varukoopia on
    /// olemas). Tagastab iga faili varukoopia tee (tühi = faili ei olnud).</summary>
    public static IReadOnlyList<string> ReplaceFiles(IReadOnlyList<KeyValuePair<string, byte[]>> files,
        bool keepBackups = true, Action<string>? afterEach = null)
    {
        var done = new List<KeyValuePair<string, string>>();          // siht → varukoopia ("" = uus fail)
        string current = string.Empty;
        try
        {
            foreach (var file in files)
            {
                current = file.Key;
                string backup = ReplaceFile(file.Key, file.Value);
                done.Add(new KeyValuePair<string, string>(file.Key, backup));
                current = string.Empty;
                afterEach?.Invoke(file.Key);
            }
        }
        catch
        {
            if (current.Length > 0) TryDelete(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(current)) ?? ".", Path.GetFileName(current) + ".tmp"));
            RollBack(done);
            throw;
        }
        if (!keepBackups)
            foreach (var d in done)
                if (d.Value.Length > 0) TryDelete(d.Value);
        return done.Select(d => d.Value).ToList();
    }

    /// <summary>Tagurpidi järjekorras: asendatud fail saab tagasi oma varukoopia (File.Replace tõstab selle tagasi, baidid ja
    /// ajatempel nagu enne), uus fail kustutatakse. Üks ebaõnnestunud taastamine ei peata teisi.</summary>
    private static void RollBack(List<KeyValuePair<string, string>> done)
    {
        for (int i = done.Count - 1; i >= 0; i--)
        {
            string target = done[i].Key, backup = done[i].Value;
            try
            {
                if (backup.Length == 0) File.Delete(target);
                else File.Replace(backup, target, null, ignoreMetadataErrors: true);
            }
            catch
            {
                try { if (backup.Length > 0) File.Copy(backup, target, overwrite: true); } catch { /* jääb varukoopiana alles */ }
            }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ajutine või varufail jääb alles */ }
    }

    public static string BackupPath(string targetPath)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string backup = $"{targetPath}.backup_{stamp}";
        for (int n = 2; File.Exists(backup); n++)
            backup = $"{targetPath}.backup_{stamp}_{n}";
        return backup;
    }

    /// <summary>Loetav kokkuvõte kontrollist: kuni <paramref name="max"/> rida "[Error] allikas: sõnum".</summary>
    public static string Describe(IEnumerable<ValidationIssue> issues, int max = 12)
    {
        var list = issues.OrderByDescending(i => i.Severity).ToList();
        var lines = list.Take(max).Select(i => i.ToString()).ToList();
        if (list.Count > max) lines.Add($"… ja veel {list.Count - max}");
        return string.Join("\n", lines);
    }
}
