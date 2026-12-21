using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace FinestSteelCalculator.Infrastructure.Persistence;

/// <summary>
/// 2.7.16 konfiguratsiooni varukoopiad (D6, D8): kogu <c>ConfigData</c> kaust zip-failina
/// <c>%LOCALAPPDATA%\FinestSteelCalculator\backups\ConfigData_&lt;yyyyMMdd_HHmmss&gt;_&lt;põhjus&gt;.zip</c>; alles jääb
/// <see cref="Keep"/> viimast. Enne seadete paketi importi (<c>pre-import</c>), konfiguratsiooni uuendust (<c>pre-2.7.16</c>)
/// ja taastamist (<c>pre-restore</c>) tehakse alati uus varukoopia. Kaust on konstruktoris seatav (testid ei kirjuta
/// kasutaja profiili).
/// Kasutamine (laine 2): <c>new ConfigBackups().Create(App.ConfigDir, "pre-import")</c>, <c>.List()</c>, <c>.Restore(zip, App.ConfigDir)</c>.
/// </summary>
public sealed class ConfigBackups
{
    /// <summary>Mitu viimast varukoopiat alles jääb.</summary>
    public const int Keep = 20;
    public const string FilePrefix = "ConfigData_";

    /// <summary><c>%LOCALAPPDATA%\FinestSteelCalculator\backups</c>.</summary>
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinestSteelCalculator", "backups");

    public string Directory { get; }

    public ConfigBackups(string? directory = null)
        => Directory = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : directory;

    private static readonly Regex NamePattern = new(@"^ConfigData_(\d{8}_\d{6})_(.+)\.zip$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Kas fail kuulub varukoopiasse: ajutised (<c>.tmp</c>) ja failipõhised varukoopiad (<c>.backup_</c>) mitte.</summary>
    public static bool IsBackedUp(string relativePath)
    {
        string name = Path.GetFileName(relativePath);
        return !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
               && name.IndexOf(".backup_", StringComparison.OrdinalIgnoreCase) < 0;
    }

    /// <summary>Pakib <paramref name="configDir"/> kõik failid (ka alamkaustad, v.a <c>.tmp</c> ja <c>.backup_</c>) zip-i,
    /// kirjutab selle atomaarselt (ajutine fail + ümbernimetus) ja kustutab üle <see cref="Keep"/> vanemad varukoopiad.
    /// Tagastab zip-faili tee.</summary>
    public string Create(string configDir, string reason)
    {
        if (!System.IO.Directory.Exists(configDir))
            throw new DirectoryNotFoundException($"ConfigData kausta ei ole: {configDir}");
        System.IO.Directory.CreateDirectory(Directory);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string safeReason = SafeReason(reason);
        string path = Path.Combine(Directory, $"{FilePrefix}{stamp}_{safeReason}.zip");
        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(Directory, $"{FilePrefix}{stamp}_{safeReason}_{n}.zip");

        string tmp = path + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                string root = Path.GetFullPath(configDir);
                foreach (var file in System.IO.Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string relative = Path.GetRelativePath(root, file);
                    if (!IsBackedUp(relative)) continue;
                    var entry = zip.CreateEntry(relative.Replace('\\', '/'), CompressionLevel.Optimal);
                    using var target = entry.Open();
                    using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    source.CopyTo(target);
                }
            }
            File.Move(tmp, path);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ajutine fail jääb */ }
            throw;
        }
        Prune(path);
        return path;
    }

    /// <summary>Varukoopiad uuemast vanemani.</summary>
    public IReadOnlyList<ConfigBackupInfo> List()
    {
        if (!System.IO.Directory.Exists(Directory)) return Array.Empty<ConfigBackupInfo>();
        return System.IO.Directory.EnumerateFiles(Directory, FilePrefix + "*.zip")
            .Select(f => new FileInfo(f))
            .Select(fi =>
            {
                var m = NamePattern.Match(fi.Name);
                DateTime created = m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal, out var t) ? t : fi.LastWriteTime;
                return new ConfigBackupInfo(fi.FullName, fi.Name, created, m.Success ? m.Groups[2].Value : string.Empty, fi.Length, fi.LastWriteTimeUtc);
            })
            .OrderByDescending(b => b.WrittenUtc).ThenByDescending(b => b.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Uusim varukoopia, mille põhjus algab <paramref name="reason"/>-iga (nt <c>pre-2.7.16</c>); null = puudub.</summary>
    public ConfigBackupInfo? Latest(string reason)
        => List().FirstOrDefault(b => b.Reason.StartsWith(SafeReason(reason), StringComparison.OrdinalIgnoreCase));

    /// <summary>Taastab zip-i kõik failid kausta <paramref name="configDir"/>: kõik või mitte midagi. Enne tehakse praegusest
    /// seisust uus varukoopia põhjusega <c>pre-restore</c>. Failid, mida zip-is ei ole (nt hiljem tehtud kohalik tabel),
    /// jäävad alles ja on tulemuses <see cref="ConfigRestoreResult.KeptFiles"/>.</summary>
    public ConfigRestoreResult Restore(string zipPath, string configDir)
    {
        var files = ReadZip(zipPath);
        if (files.Count == 0)
            throw new InvalidDataException($"Varukoopias ei ole ühtegi faili: {Path.GetFileName(zipPath)}");
        System.IO.Directory.CreateDirectory(configDir);
        string preRestore = Create(configDir, "pre-restore");
        string root = Path.GetFullPath(configDir);
        var targets = files.Select(f => new KeyValuePair<string, byte[]>(Path.Combine(root, f.Key.Replace('/', Path.DirectorySeparatorChar)), f.Value)).ToList();
        ConfigFileExchange.ReplaceFiles(targets, keepBackups: false);
        var restored = new HashSet<string>(files.Keys.Select(k => k.Replace('/', '\\')), StringComparer.OrdinalIgnoreCase);
        var kept = System.IO.Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f))
            .Where(r => IsBackedUp(r) && !restored.Contains(r.Replace('/', '\\')))
            .OrderBy(r => r, StringComparer.OrdinalIgnoreCase).ToList();
        return new ConfigRestoreResult(preRestore, files.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(), kept);
    }

    /// <summary>Loeb zip-i kõik failid mällu (kaustakirjed vahele); tee ei tohi olla absoluutne ega minna kaustast välja.</summary>
    public static Dictionary<string, byte[]> ReadZip(string zipPath)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.Name.Length == 0) continue;
            string name = entry.FullName.Replace('\\', '/');
            if (Path.IsPathRooted(name) || name.Split('/').Any(p => p == ".." || p.Length == 0) || name.Contains(':'))
                throw new InvalidDataException($"Varukoopias on lubamatu failitee: {entry.FullName}");
            using var s = entry.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            result[name] = ms.ToArray();
        }
        return result;
    }

    private void Prune(string justCreated)
    {
        foreach (var old in List().Skip(Keep))
        {
            if (string.Equals(old.Path, justCreated, StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Delete(old.Path); } catch { /* lukus fail jääb järgmise korrani */ }
        }
    }

    /// <summary>Failinimes lubatud põhjus: tähed, numbrid, punkt, sidekriips ja alakriips; muu → sidekriips.</summary>
    public static string SafeReason(string reason)
    {
        string s = Regex.Replace((reason ?? string.Empty).Trim(), @"[^A-Za-z0-9._-]", "-");
        return s.Length == 0 ? "manual" : s;
    }
}

/// <param name="Path">zip-faili täielik tee</param>
/// <param name="CreatedAt">failinime ajatempel (kohalik aeg)</param>
/// <param name="Reason">põhjus failinimest (<c>pre-import</c>, <c>pre-2.7.16</c>, <c>pre-restore</c>, …)</param>
public sealed record ConfigBackupInfo(string Path, string FileName, DateTime CreatedAt, string Reason, long Bytes, DateTime WrittenUtc);

/// <param name="PreRestoreBackup">enne taastamist tehtud varukoopia</param>
/// <param name="RestoredFiles">taastatud failid (suhtelised teed)</param>
/// <param name="KeptFiles">kaustas olnud failid, mida varukoopias polnud (jäid puutumata)</param>
public sealed record ConfigRestoreResult(string PreRestoreBackup, IReadOnlyList<string> RestoredFiles, IReadOnlyList<string> KeptFiles);
