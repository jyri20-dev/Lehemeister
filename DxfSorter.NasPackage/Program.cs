using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

// Lehemeister veebiversioon Synology NAS-i paketiks (.spk, DSM 7).
// Pakett paneb avaldatud veebifailid Web Stationi staatilise veebiteenusena aadressile http://<NAS>/lehemeister/.
// Kasutus: Lehemeister.NasPackage --web <wwwroot> --out <fail.spk> --version 1.12.14 [--icons <kaust>]

const string PackageName = "lehemeister";
const string Alias = "lehemeister";

var options = ParseArgs(args);
if (!options.TryGetValue("web", out var webFolder) || !options.TryGetValue("out", out var outFile) || !options.TryGetValue("version", out var version))
{
    Console.Error.WriteLine("Kasutus: Lehemeister.NasPackage --web <wwwroot> --out <fail.spk> --version 1.12.14 [--icons <kaust>]");
    return 2;
}
webFolder = Path.GetFullPath(webFolder);
outFile = Path.GetFullPath(outFile);
var iconFolder = options.TryGetValue("icons", out var icons) ? Path.GetFullPath(icons) : null;
var index = Path.Combine(webFolder, "index.html");
if (!File.Exists(index))
{
    Console.Error.WriteLine("Veebikaustas ei ole index.html: " + webFolder);
    return 3;
}
if (!File.Exists(Path.Combine(webFolder, "_framework", "blazor.webassembly.js")))
{
    Console.Error.WriteLine("Veebikaustas ei ole _framework/blazor.webassembly.js: avalda kõigepealt DxfSorter.Web.");
    return 3;
}
if (File.Exists(outFile))
{
    Console.Error.WriteLine("Fail on juba olemas: " + outFile);
    return 4;
}

// 1) package.tgz: veebifailid kausta web/ (NAS-is /var/packages/lehemeister/target/web).
byte[] packageTgz;
long extractBytes = 0;
using (var tgz = new MemoryStream())
{
    using (var gzip = new GZipStream(tgz, CompressionLevel.Optimal, leaveOpen: true))
    using (var tar = new TarWriter(gzip, TarEntryFormat.Gnu, leaveOpen: true))
    {
        AddDirectory(tar, "web");
        foreach (var directory in Directory.GetDirectories(webFolder, "*", SearchOption.AllDirectories).OrderBy(d => d, StringComparer.Ordinal))
            AddDirectory(tar, "web/" + Relative(webFolder, directory));
        foreach (var file in Directory.GetFiles(webFolder, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            var name = "web/" + Relative(webFolder, file);
            var data = File.ReadAllBytes(file);
            // Gzip/Brotli koopiaid NAS-i veebiserver ei kasuta.
            if (file.EndsWith(".br", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(name, "web/index.html", StringComparison.Ordinal))
            {
                var html = Encoding.UTF8.GetString(data);
                if (!html.Contains("<base href=\"/\" />", StringComparison.Ordinal))
                    throw new InvalidDataException("index.html-is ei ole rida <base href=\"/\" />: aadressi /" + Alias + "/ ei saa seada.");
                data = Encoding.UTF8.GetBytes(html.Replace("<base href=\"/\" />", "<base href=\"/" + Alias + "/\" />", StringComparison.Ordinal));
            }
            AddFile(tar, name, data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            extractBytes += data.Length;
        }
    }
    packageTgz = tgz.ToArray();
}

// 2) INFO, skriptid ja conf (DSM 7: pakett jookseb oma kasutajana, Web Station serveerib staatilisi faile).
// Ehitusnumber = minutid alates 2026-01-01 (kasvab iga ehitusega), et Paketikeskus pakuks uuendust sama versiooni peale.
var buildNumber = (long)(DateTime.UtcNow - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMinutes;
var buildVersion = version.Trim() + "-" + buildNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
var checksum = Convert.ToHexString(MD5.HashData(packageTgz)).ToLowerInvariant();
var info = new StringBuilder()
    .AppendLine("package=\"" + PackageName + "\"")
    .AppendLine("version=\"" + buildVersion + "\"")
    .AppendLine("os_min_ver=\"7.0-40000\"")
    .AppendLine("displayname=\"Lehemeister\"")
    .AppendLine("description=\"Lehemeister Painutus brauseris: PDF/DXF/DWG pinnalaotus, painded, 3D, simulatsioon, STEP ja lõike-DXF. Arvutus käib kasutaja brauseris, jooniseid NAS-i ei salvestata.\"")
    .AppendLine("maintainer=\"Jüri Vahter\"")
    .AppendLine("arch=\"noarch\"")
    .AppendLine("install_dep_packages=\"WebStation\"")
    .AppendLine("adminprotocol=\"http\"")
    .AppendLine("adminport=\"80\"")
    .AppendLine("adminurl=\"" + Alias + "/\"")
    .AppendLine("thirdparty=\"yes\"")
    .AppendLine("checksum=\"" + checksum + "\"")
    .AppendLine("extractsize=\"" + ((extractBytes + 1023) / 1024) + "\"")
    .ToString().Replace("\r\n", "\n");

const string Privilege = "{\n  \"defaults\": {\n    \"run-as\": \"package\"\n  }\n}\n";
var resource =
    "{\n" +
    "  \"webservice\": {\n" +
    "    \"services\": [{\n" +
    "      \"service\": \"" + PackageName + "\",\n" +
    "      \"display_name\": \"Lehemeister\",\n" +
    "      \"support_alias\": true,\n" +
    "      \"support_server\": true,\n" +
    "      \"type\": \"static\",\n" +
    "      \"root\": \"" + PackageName + "\",\n" +
    "      \"index\": [\"index.html\"]\n" +
    "    }],\n" +
    "    \"portals\": [{\n" +
    "      \"service\": \"" + PackageName + "\",\n" +
    "      \"type\": \"alias\",\n" +
    "      \"name\": \"Lehemeister\",\n" +
    "      \"alias\": \"" + Alias + "\"\n" +
    "    }],\n" +
    "    \"pkg_dir_prepare\": [{\n" +
    "      \"source\": \"/var/packages/" + PackageName + "/target/web\",\n" +
    "      \"target\": \"" + PackageName + "\",\n" +
    "      \"mode\": \"0755\",\n" +
    "      \"user\": \"" + PackageName + "\",\n" +
    "      \"group\": \"http\"\n" +
    "    }]\n" +
    "  }\n" +
    "}\n";
const string EmptyScript = "#!/bin/sh\nexit 0\n";
const string StartStop = "#!/bin/sh\n# Staatiline veebileht: Web Station serveerib faile, eraldi protsessi ei ole.\ncase \"$1\" in\n  start|stop|status) exit 0 ;;\nesac\nexit 0\n";

Directory.CreateDirectory(Path.GetDirectoryName(outFile)!);
using (var output = File.Create(outFile))
using (var spk = new TarWriter(output, TarEntryFormat.Gnu, leaveOpen: false))
{
    var readable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    var executable = readable | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
    AddFile(spk, "INFO", Encoding.UTF8.GetBytes(info), readable);
    AddFile(spk, "package.tgz", packageTgz, readable);
    AddDirectory(spk, "scripts");
    foreach (var script in new[] { "preinst", "postinst", "preuninst", "postuninst", "preupgrade", "postupgrade" })
        AddFile(spk, "scripts/" + script, Encoding.ASCII.GetBytes(EmptyScript), executable);
    AddFile(spk, "scripts/start-stop-status", Encoding.UTF8.GetBytes(StartStop), executable);
    AddDirectory(spk, "conf");
    AddFile(spk, "conf/privilege", Encoding.ASCII.GetBytes(Privilege), readable);
    AddFile(spk, "conf/resource", Encoding.ASCII.GetBytes(resource), readable);
    if (iconFolder != null)
    {
        foreach (var icon in new[] { "PACKAGE_ICON.PNG", "PACKAGE_ICON_256.PNG" })
        {
            var path = Path.Combine(iconFolder, icon);
            if (File.Exists(path)) AddFile(spk, icon, File.ReadAllBytes(path), readable);
        }
    }
}
Console.WriteLine("NAS-i pakett: " + outFile);
Console.WriteLine("Versioon " + buildVersion + ", veebifaile " + (extractBytes / 1024 / 1024) + " MB, package.tgz " + (packageTgz.Length / 1024 / 1024) + " MB.");
return 0;

static Dictionary<string, string> ParseArgs(string[] items)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i + 1 < items.Length; i += 2)
        if (items[i].StartsWith("--", StringComparison.Ordinal)) result[items[i][2..]] = items[i + 1];
    return result;
}

static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

static void AddDirectory(TarWriter tar, string name)
{
    tar.WriteEntry(new GnuTarEntry(TarEntryType.Directory, name.TrimEnd('/') + "/")
    {
        Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
               UnixFileMode.OtherRead | UnixFileMode.OtherExecute,
        ModificationTime = DateTimeOffset.UtcNow,
    });
}

static void AddFile(TarWriter tar, string name, byte[] data, UnixFileMode mode)
{
    tar.WriteEntry(new GnuTarEntry(TarEntryType.RegularFile, name)
    {
        Mode = mode,
        ModificationTime = DateTimeOffset.UtcNow,
        DataStream = new MemoryStream(data, writable: false),
    });
}
