using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using DxfSorter.Bending;

namespace DxfSorter.Web.Services;

/// <summary>
/// Painutuse andmebaas (pingid ja tabelid, oma read, kinnitatud PL-id, reeglid, BySofti pakett): samad failid, mis Windowsi programmil
/// kaustas %LOCALAPPDATA%\DxfSorter\Painutus. Failid hoitakse NAS-is (api.php) ja laaditakse avamisel brauseri virtuaalsesse kausta
/// <see cref="Folder"/>; Core loeb neid sealt nagu Windowsi programm. Muudatused saadetakse NAS-i (<see cref="SaveAsync"/>) kontrolliga,
/// et keegi teine ei muutnud faili vahepeal. Kui NAS-i andmebaasi ei ole (nt arendus), hoitakse faile brauseri mälus kuni lehe sulgemiseni.
/// </summary>
public static class UserData
{
    public const string Folder = WebApp.WorkRoot + "/andmed";
    private const string Api = "api.php";
    private const int PartSize = 512 * 1024;

    private static HttpClient http;
    private static readonly Dictionary<string, string> known = new(StringComparer.Ordinal);

    /// <summary>"nas" = ühine NAS-i andmebaas, "local" = ainult selles brauseris (ei salvestu), "" = laadimata.</summary>
    public static string Store { get; private set; } = "";
    public static string Status { get; private set; } = "Andmebaasi laaditakse…";
    public static bool Loaded { get; private set; }
    public static List<string> Problems { get; } = new();
    public static event Action Changed;

    public static bool Shared => Store == "nas";

    public static async Task InitAsync(HttpClient client)
    {
        http = client;
        Directory.CreateDirectory(Folder);
        try
        {
            var ping = await http.GetFromJsonAsync<JsonElement>(Api + "?a=ping");
            if (ping.TryGetProperty("ok", out var ok) && ok.GetBoolean())
            {
                Store = "nas";
                await DownloadAllAsync();
                Status = "Ühine andmebaas NAS-is (" + known.Count + " faili).";
            }
            else
            {
                throw new InvalidOperationException("NAS-i andmebaas ei vastanud.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is JsonException || ex is InvalidOperationException || ex is NotSupportedException || ex is TaskCanceledException)
        {
            Store = "local";
            Status = "NAS-i andmebaasi ei leitud: kasutusel on sisseehitatud tabelid ja muudatused jäävad ainult selle lehe ellu. (" + ex.Message + ")";
        }
        Workshop.Reload();
        Loaded = true;
        Changed?.Invoke();
    }

    private sealed class RemoteFile
    {
        public string path { get; set; }
        public long size { get; set; }
        public long mtime { get; set; }
        public string sha { get; set; }
    }

    private sealed class ListReply
    {
        public bool ok { get; set; }
        public List<RemoteFile> files { get; set; }
        public string error { get; set; }
    }

    public sealed class BackupItem
    {
        public string name { get; set; }
        public string path { get; set; }
        public long size { get; set; }
        public long mtime { get; set; }
        public DateTime When => DateTimeOffset.FromUnixTimeSeconds(mtime).LocalDateTime;
    }

    private sealed class BackupReply
    {
        public bool ok { get; set; }
        public List<BackupItem> backups { get; set; }
    }

    private sealed class PutReply
    {
        public bool ok { get; set; }
        public string sha { get; set; }
        public string error { get; set; }
    }

    private static async Task DownloadAllAsync()
    {
        var list = await http.GetFromJsonAsync<ListReply>(Api + "?a=list") ?? throw new InvalidOperationException("NAS-i failide loend puudub.");
        // 1.13.32: enne laaditi otse andmekausta, mis oli selleks juba tühjaks tehtud: ühenduse katkemisel jäi poolik andmebaas.
        // Nüüd laaditakse kõik failid ajutisse kausta ja senine kaust asendatakse alles siis, kui kõik õnnestus.
        var fresh = Folder + ".uus";
        if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
        Directory.CreateDirectory(fresh);
        var loaded = new List<RemoteFile>();
        try
        {
            foreach (var file in list.files ?? new List<RemoteFile>())
            {
                var bytes = await http.GetByteArrayAsync(Api + "?a=get&p=" + Uri.EscapeDataString(file.path));
                var temp = Path.Combine(fresh, file.path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
                await File.WriteAllBytesAsync(temp, bytes);
                loaded.Add(file);
            }
        }
        catch
        {
            // Katkes: ajutine kaust ära, senine andmekaust ja teadaolevad sha-d jäävad puutumata.
            if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
            throw;
        }
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        Directory.CreateDirectory(Folder);
        known.Clear();
        foreach (var file in loaded)
        {
            var target = Local(file.path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(Path.Combine(fresh, file.path.Replace('/', Path.DirectorySeparatorChar)), target, true);
            known[file.path] = file.sha;
        }
        Directory.Delete(fresh, true);
    }

    private static string Local(string relative) => Path.Combine(Folder, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string Sha(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();

    private static IEnumerable<string> LocalFiles()
    {
        if (!Directory.Exists(Folder)) yield break;
        foreach (var file in Directory.GetFiles(Folder, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(Folder, file).Replace('\\', '/');
            if (relative.Split('/').Any(s => s.StartsWith('.'))) continue;
            yield return relative;
        }
    }

    /// <summary>Saadab muudetud, uued ja kustutatud failid NAS-i. Tagastab teated (tühi = kõik salvestati).</summary>
    public static async Task<List<string>> SaveAsync()
    {
        var notes = new List<string>();
        if (!Shared)
        {
            Workshop.Reload();
            Changed?.Invoke();
            return notes;
        }
        var present = LocalFiles().ToList();
        var conflict = false;
        foreach (var relative in present)
        {
            var file = Local(relative);
            var sha = Sha(file);
            if (known.TryGetValue(relative, out var previous) && previous == sha) continue;
            var (error, isConflict) = await UploadAsync(relative, File.ReadAllBytes(file), known.TryGetValue(relative, out var baseSha) ? baseSha : "new");
            if (error == null) continue;
            if (isConflict) { notes.Add(error); conflict = true; }
            // NAS ei võtnud faili vastu (nt nimi): teade eraldi, teised failid ja kohalik koopia jäävad alles.
            else notes.Add("NAS ei salvestanud faili " + relative + ": " + error);
        }
        foreach (var relative in known.Keys.Where(k => !present.Contains(k)).ToList())
        {
            using var response = await http.PostAsync(Api + "?a=delete&p=" + Uri.EscapeDataString(relative) + "&base=" + known[relative], new ByteArrayContent(Array.Empty<byte>()));
            if (response.IsSuccessStatusCode) known.Remove(relative);
            else
            {
                notes.Add(relative + ": " + await ErrorText(response));
                conflict |= response.StatusCode == System.Net.HttpStatusCode.Conflict;
            }
        }
        if (conflict)
        {
            notes.Add("Mõnda faili muudeti vahepeal teises arvutis. Laadisin NAS-i seisu uuesti: tee oma muudatus uuesti.");
            await DownloadAllAsync();
        }
        Workshop.Reload();
        Status = "Ühine andmebaas NAS-is (" + known.Count + " faili), salvestatud " + DateTime.Now.ToString("HH:mm") + ".";
        Changed?.Invoke();
        return notes;
    }

    private static async Task<(string Error, bool Conflict)> UploadAsync(string relative, byte[] bytes, string baseSha)
    {
        var id = Guid.NewGuid().ToString("N");
        var parts = Math.Max(1, (bytes.Length + PartSize - 1) / PartSize);
        for (var part = 0; part < parts; part++)
        {
            var offset = part * PartSize;
            var length = Math.Min(PartSize, bytes.Length - offset);
            using var content = new ByteArrayContent(bytes, offset, Math.Max(0, length));
            var url = Api + "?a=put&p=" + Uri.EscapeDataString(relative) + "&base=" + baseSha + "&id=" + id + "&part=" + part + "&last=" + (part == parts - 1 ? "1" : "0");
            using var response = await http.PostAsync(url, content);
            if (!response.IsSuccessStatusCode) return (relative + ": " + await ErrorText(response), response.StatusCode == System.Net.HttpStatusCode.Conflict);
            if (part == parts - 1)
            {
                var reply = await response.Content.ReadFromJsonAsync<PutReply>();
                if (reply?.sha != null) known[relative] = reply.sha;
            }
        }
        return (null, false);
    }

    private static async Task<string> ErrorText(HttpResponseMessage response)
    {
        try
        {
            var reply = await response.Content.ReadFromJsonAsync<PutReply>();
            if (!string.IsNullOrEmpty(reply?.error)) return reply.error;
        }
        catch (JsonException)
        {
        }
        return ((int)response.StatusCode).ToString() + " " + response.ReasonPhrase;
    }

    /// <summary>Laadib NAS-i seisu uuesti (nt teine arvuti muutis tabeleid).</summary>
    public static async Task ReloadAsync()
    {
        if (Shared) await DownloadAllAsync();
        Workshop.Reload();
        Status = Shared ? "Ühine andmebaas NAS-is (" + known.Count + " faili), laaditud " + DateTime.Now.ToString("HH:mm") + "." : Status;
        Changed?.Invoke();
    }

    /// <summary>Windowsi programmi andmekausta (%LOCALAPPDATA%\DxfSorter\Painutus) ZIP: failid kopeeritakse andmebaasi ja salvestatakse NAS-i.</summary>
    public static async Task<List<string>> ImportZipAsync(byte[] zipBytes)
    {
        var notes = new List<string>();
        using (var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
        {
            // Kasutajakontod (_kasutajad.json) taastab Andmebaasi leht eraldi (Auth.ImportAccountsAsync), mitte failina.
            var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) && !string.Equals(e.FullName, AccountsFile, StringComparison.OrdinalIgnoreCase)).ToList();
            // ZIP-is võib olla ülemine kaust "Painutus/" (kausta enda pakkimine): see jäetakse ära.
            var prefix = "";
            var tops = entries.Select(e => e.FullName.Replace('\\', '/').Split('/')[0]).Distinct().ToList();
            if (tops.Count == 1 && entries.All(e => e.FullName.Replace('\\', '/').Contains('/'))) prefix = tops[0] + "/";
            var count = 0;
            foreach (var entry in entries)
            {
                var relative = entry.FullName.Replace('\\', '/');
                if (prefix != "" && relative.StartsWith(prefix, StringComparison.Ordinal)) relative = relative.Substring(prefix.Length);
                if (relative.Split('/').Any(s => s == ".." || s.StartsWith('.')) || relative.StartsWith("varukoopiad/", StringComparison.OrdinalIgnoreCase)) continue;
                var target = Local(relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                // Kinnitused liidetakse (veebis lisatud „Kinnita PL“ read ei kao), mitte ei kirjutata üle.
                if (string.Equals(relative, VerifiedBends.FileName, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                {
                    using var reader = new StreamReader(entry.Open());
                    var existing = File.ReadAllLines(target).ToList();
                    var seen = new HashSet<string>(existing, StringComparer.Ordinal);
                    var added = 0;
                    foreach (var line in reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim() != ""))
                        if (seen.Add(line)) { existing.Add(line); added++; }
                    File.WriteAllLines(target, existing);
                    notes.Add(VerifiedBends.FileName + ": liideti " + added + " uut rida (olemasolevad jäid alles).");
                    count++;
                    continue;
                }
                using (var source = entry.Open())
                using (var output = File.Create(target))
                {
                    source.CopyTo(output);
                }
                count++;
            }
            notes.Add("Imporditi " + count + " faili.");
        }
        notes.AddRange(await SaveAsync());
        return notes;
    }

    /// <summary>Täisvarukoopia ZIP-is NAS-i kasutajakontode fail (ainult admin).</summary>
    public const string AccountsFile = "_kasutajad.json";

    public static byte[] ExportZip()
    {
        var files = LocalFiles().Select(Local).ToList();
        return WebApp.Zip(Folder, files);
    }

    public static IReadOnlyList<string> Files() => LocalFiles().OrderBy(f => f, StringComparer.Ordinal).ToList();

    public static async Task<List<BackupItem>> BackupsAsync()
    {
        if (!Shared) return new List<BackupItem>();
        var reply = await http.GetFromJsonAsync<BackupReply>(Api + "?a=backups");
        return reply?.backups ?? new List<BackupItem>();
    }

    public static async Task<string> RestoreAsync(BackupItem item)
    {
        using var response = await http.PostAsync(Api + "?a=restore&b=" + Uri.EscapeDataString(item.name), new ByteArrayContent(Array.Empty<byte>()));
        if (!response.IsSuccessStatusCode) return await ErrorText(response);
        await ReloadAsync();
        return null;
    }
}

/// <summary>
/// Töökoja andmed nagu Windowsi BendCheckForm.LoadData: Bystronicu tabelid koos kasutaja kaustaga, Xpert 320 BySofti pakett,
/// kinnitatud PL-id, pingi seaded, painutajate reeglid ja tööriistastatistika.
/// </summary>
public static class Workshop
{
    public static BystronicData DefaultData { get; private set; } = BystronicData.LoadEmbedded();
    public static BystronicData Xpert320Data { get; private set; }
    public static BendTools Xpert320Contours { get; private set; }
    public static VerifiedBends Verified { get; private set; }
    /// <summary>Tööriistade pikkused: kasutaja tooriistade_pikkused.csv + sisseehitatud (nagu Windowsi LoadData).</summary>
    public static ToolInventory Inventory { get; private set; } = ToolInventory.BuiltIn;
    public static List<string> Problems { get; } = new();

    public static string Folder => UserData.Folder;

    public static void Reload()
    {
        Problems.Clear();
        Directory.CreateDirectory(Folder);
        try { PressSettings.Active = PressSettings.Load(Folder); }
        catch (Exception ex)
        {
            PressSettings.Active = PressSettings.CreateDefault();
            Problems.Add("Pingi seaded (" + PressSettings.FileName + "): " + ex.Message);
        }
        try { DefaultData = BystronicData.LoadDefault(Folder); }
        catch (Exception ex)
        {
            DefaultData = BystronicData.LoadEmbedded();
            Problems.Add("Bystronicu tabelid: " + ex.Message);
        }
        Xpert320Data = null;
        Xpert320Contours = null;
        var package = Path.Combine(Folder, BySoftPackage.FileName);
        if (File.Exists(package))
        {
            try
            {
                Xpert320Data = BystronicData.LoadDefault(Folder, BySoftPackage.Load(package));
                Xpert320Contours = BySoftPackage.LoadToolContours(package);
            }
            catch (Exception ex)
            {
                Problems.Add("Xpert 320 andmebaas: " + ex.Message);
            }
        }
        try
        {
            Verified = VerifiedBends.Load(Path.Combine(Folder, VerifiedBends.FileName));
            if (Verified.Problems.Count > 0) Problems.Add(VerifiedBends.FileName + ": " + Verified.Problems.Count + " rida jäeti vahele (" + Verified.Problems[0] + ")");
        }
        catch (Exception ex)
        {
            Verified = null;
            Problems.Add("Kinnitused: " + ex.Message);
        }
        try
        {
            BendRules.Active = BendRules.LoadDefault(Folder);
            ShopToolStats.Active = ShopToolStats.LoadDefault(Folder);
            Problems.AddRange(BendRules.Active.Problems.Concat(ShopToolStats.Active.Problems));
        }
        catch (Exception ex)
        {
            Problems.Add("Painutajate reeglid: " + ex.Message);
        }
        try { Inventory = ToolInventory.LoadDefault(Folder); }
        catch (Exception ex)
        {
            Inventory = ToolInventory.BuiltIn;
            Problems.Add("Tööriistade pikkused (" + ToolInventory.FileName + "): " + ex.Message);
        }
        // Windows loeb reeglid viitefaili (reeglite_asukoht.txt) kaudu võrgukaustast; brauser ei pääse sinna.
        if (File.Exists(Path.Combine(Folder, "reeglite_asukoht.txt")) && !File.Exists(Path.Combine(Folder, BendRules.FileName)))
            Problems.Add("Windowsi reeglid on võrgukaustas (reeglite_asukoht.txt), veebis kehtivad sisseehitatud reeglid: lisa " + BendRules.FileName + " andmebaasi (Haldus → Andmebaas), et tulemus oleks sama.");
    }

    /// <summary>Pingi andmed nagu Windowsi ApplyMachineData: Xpert 320 kasutab BySofti paketti, kui see on andmebaasis.</summary>
    public static BystronicData DataFor(string machine) =>
        string.Equals(machine, PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase) && Xpert320Data != null ? Xpert320Data
        : PressBrakeMachine.IsRobot(machine) ? RobotPress.Data(DefaultData) : DefaultData;

    public static BendTools ContoursFor(string machine) =>
        string.Equals(machine, PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase) && Xpert320Data != null ? Xpert320Contours : null;
}
