using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

// Lehemeister veebiversioon Synology NAS-i paketiks (.spk, DSM 7).
// Pakett paneb avaldatud veebifailid Web Stationi veebiteenusena aadressile http://<NAS>/lehemeister/.
// Arvutus käib brauseris. NAS hoiab ainult ühist andmebaasi (api.php, PHP 8.2): samad failid mis Windowsi programmi kaustas
// %LOCALAPPDATA%\DxfSorter\Painutus, paketi andmekaustas /var/packages/lehemeister/var/data (säilib uuendamisel).
// PHP on Synology oma pakett ja töötab kõigil mudelitel (Intel/AMD ja ARM), seega pakett on "noarch".
// Sisselogimine (api.php + auth.php): kasutajad ja seansid samas andmekaustas (data/auth). Profiil lülitab sisse laienduse openssl
// (SMTP STARTTLS/SSL kutsekirjadele). 15.12.2026 oli 502 põhjus vale backend (10 = PHP 8.1), mitte openssl. Kui openssl puudub,
// näitab auth.php kutse linki kirja asemel.
// Kasutus: Lehemeister.NasPackage --web <wwwroot> --out <fail.spk> --version 1.12.14 [--icons <kaust>]

const string PackageName = "lehemeister";
const string Alias = "lehemeister";
// DSM-i peamenüü (Synology arendusjuhend, Desktop Application / config): "Lehemeister" tuleb Web Stationi portaalist
// (1.12.48: teenuse "icon", portaali display_name ja dsmappname võeti ära – 1.12.46/47 järel ei töötanud NAS-is veeb ega PHP), "Lehemeistri haldus" on ui/config url-rakendus. url peab olema täisaadress või 3rdparty/<pakett>/…:
// url on täistee /webman/3rdparty/… (juhendi "3rdparty/…" avas DSM-is https://…:5001/3rdparty/… → 404, 1.12.50); haldus.html (ui kaustas) suunab sama hosti aadressile /lehemeister/?haldus (DSM-i port 5000/5001 → veeb port 80).
const string AppId = "SYNO.SDS._ThirdParty.App.lehemeister_haldus";
const string UiConfig =
    "{\n" +
    "  \".url\": {\n" +
    "    \"" + AppId + "\": {\n" +
    "      \"type\": \"url\",\n" +
    "      \"icon\": \"images/icon_{0}.png\",\n" +
    "      \"title\": \"Lehemeistri haldus\",\n" +
    "      \"desc\": \"Kasutajad, konto taotlused, vead ja ühine andmebaas (administraator)\",\n" +
    "      \"url\": \"/webman/3rdparty/" + PackageName + "/haldus.html\",\n" +
    "      \"allUsers\": true\n" +
    "    }\n" +
    "  }\n" +
    "}\n";
const string HaldusHtml =
    "<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>Lehemeistri haldus</title></head><body>\n" +
    "<p>Avan Lehemeistri haldust… <a id=\"l\" href=\"/" + Alias + "/?haldus\">Ava</a></p>\n" +
    "<script>var u='http://'+location.hostname+'/" + Alias + "/?haldus&dsm='+encodeURIComponent(location.origin);document.getElementById('l').href=u;location.replace(u);</script>\n" +
    "</body></html>\n";
// Administraatori taastamine NAS-i kaudu (kasutaja soov 16.12.2026: parool ununes või kirjad ei tööta). CGI DSM-i all
// (/webman/3rdparty/lehemeister/taasta.cgi): DSM-i sisselogimine (login.cgi → SynoToken → authenticate.cgi, DSM 7 muster) ja
// grupp administrators (gid 101). Ilma CGI-ta (Ülesannete ajasti root-kasutajana või SSH) prindib lingi. Kirjutab
// data/auth/dsm-taaste.json (sha256, 30 min, ühekordne); auth.php annab sellega administraatori parooli/konto (kutse liik "dsm").
const string TaastaCgi =
    "#!/bin/sh\n" +
    "AUTH=/var/packages/" + PackageName + "/var/data/auth\n" +
    "make_token() {\n" +
    "  TOKEN=$(head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \\n')\n" +
    "  HASH=$(printf '%s' \"$TOKEN\" | sha256sum | cut -d' ' -f1)\n" +
    "  EXP=$(( $(date +%s) + 1800 ))\n" +
    "  BY=$(printf '%s' \"$1\" | tr -cd 'A-Za-z0-9._@-')\n" +
    "  mkdir -p \"$AUTH\" || return 1\n" +
    "  printf '{\"hash\":\"%s\",\"expires\":%s,\"by\":\"%s\"}\\n' \"$HASH\" \"$EXP\" \"$BY\" > \"$AUTH/dsm-taaste.json\" || return 1\n" +
    "  chmod 0660 \"$AUTH/dsm-taaste.json\" 2>/dev/null\n" +
    "  [ \"$(id -u)\" = \"0\" ] && chown " + PackageName + ":http \"$AUTH/dsm-taaste.json\" 2>/dev/null\n" +
    "  return 0\n" +
    "}\n" +
    "if [ -z \"$GATEWAY_INTERFACE\" ]; then\n" +
    "  make_token \"${SUDO_USER:-$(id -un)}\" || { echo \"Ei saanud kirjutada kausta $AUTH\"; exit 1; }\n" +
    "  echo \"Lehemeistri administraatori taastamine: ava 30 minuti jooksul brauseris\"\n" +
    "  echo \"http://<NAS-i aadress>/" + Alias + "/?kutse=$TOKEN\"\n" +
    "  exit 0\n" +
    "fi\n" +
    "page() {\n" +
    "  printf 'Content-Type: text/html; charset=utf-8\\r\\n\\r\\n'\n" +
    "  printf '<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Lehemeistri haldus</title></head><body style=\"font-family:sans-serif;max-width:640px;margin:40px auto\"><h2>Lehemeistri administraatori taastamine</h2>%s</body></html>\\n' \"$1\"\n" +
    "  exit 0\n" +
    "}\n" +
    "[ \"$REQUEST_METHOD\" = \"POST\" ] && REQUEST_METHOD=GET\n" +
    "export REQUEST_METHOD\n" +
    "LOGIN=$(/usr/syno/synoman/webman/login.cgi 2>/dev/null)\n" +
    "SYNOTOKEN=$(printf '%s' \"$LOGIN\" | tr -d '\\r\\n' | sed -n 's/.*\"SynoToken\" *: *\"\\([^\"]*\\)\".*/\\1/p')\n" +
    "if [ -n \"$SYNOTOKEN\" ]; then\n" +
    "  if [ -z \"$QUERY_STRING\" ]; then QUERY_STRING=\"SynoToken=$SYNOTOKEN\"; else QUERY_STRING=\"$QUERY_STRING&SynoToken=$SYNOTOKEN\"; fi\n" +
    "  export QUERY_STRING\n" +
    "fi\n" +
    "DSMUSER=$(/usr/syno/synoman/webman/modules/authenticate.cgi 2>/dev/null | tr -d '\\r\\n')\n" +
    "[ -z \"$DSMUSER\" ] && page '<p>DSM-i sisselogimist ei leitud. Logi DSM-i sisse (administraatorina) ja ava „Lehemeistri haldus“ → „Taasta ligipääs NAS-i kaudu“ uuesti.</p><p>Teine võimalus: DSM → Juhtpaneel → Ülesannete ajasti → Loo → Plaanitud ülesanne → Kasutaja määratud skript, kasutaja root, skript <code>/var/packages/" + PackageName + "/target/ui/taasta.cgi</code>; käivita ja vaata „Kuva tulemus“.</p>'\n" +
    "ADMIN=no\n" +
    "id -G \"$DSMUSER\" 2>/dev/null | tr ' ' '\\n' | grep -qx 101 && ADMIN=yes\n" +
    "grep -q \"^administrators:.*[:,]$DSMUSER\\(,\\|$\\)\" /etc/group 2>/dev/null && ADMIN=yes\n" +
    "[ \"$ADMIN\" = \"yes\" ] || page \"<p>DSM-i kasutaja $DSMUSER ei ole NAS-i administraator. Taastada saab ainult administrators grupi liige.</p>\"\n" +
    "make_token \"$DSMUSER\" || page '<p>Andmekausta ei saanud kirjutada. Kasuta Ülesannete ajastit (kasutaja root), vt eespool.</p>'\n" +
    "page \"<p>DSM-i administraator <b>$DSMUSER</b> kinnitatud. Avan Lehemeistri, seal paned administraatori e-posti ja uue parooli (link kehtib 30 min).</p><p><a id=\\\"l\\\" href=\\\"/" + Alias + "/?kutse=$TOKEN\\\">Ava Lehemeister</a></p><script>var u='http://'+location.hostname+'/" + Alias + "/?kutse=$TOKEN';document.getElementById('l').href=u;location.replace(u);</script>\"\n";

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
if (!File.Exists(Path.Combine(webFolder, "api.php")))
{
    Console.Error.WriteLine("Veebikaustas ei ole api.php (ühine andmebaas): avalda DxfSorter.Web uuesti.");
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
            // BOM enne <?php: declare(strict_types=1) ei ole enam esimene lause → PHP fatal, NAS vastab kõigele 500 (1.12.46, 15.12.2026).
            if (file.EndsWith(".php", StringComparison.OrdinalIgnoreCase) && data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                throw new InvalidDataException(name + " algab BOM-iga (UTF-8 märgis): salvesta ilma BOM-ita, muidu PHP annab vea 500.");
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
        // DSM-i peamenüüsse kaks otseteed (kasutaja soov 15.12.2026): "Lehemeister" (töötajad) ja "Lehemeistri haldus"
        // (administraator: sisselogimine e-posti ja parooliga, siis Haldus). INFO dsmuidir="ui".
        if (UiIcon(iconFolder) is { } iconBytes)
        {
            AddDirectory(tar, "ui");
            AddDirectory(tar, "ui/images");
            foreach (var size in new[] { 16, 24, 32, 48, 64, 72, 256 })
                AddFile(tar, "ui/images/icon_" + size + ".png", iconBytes, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            AddFile(tar, "ui/config", Encoding.UTF8.GetBytes(UiConfig), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            AddFile(tar, "ui/haldus.html", Encoding.UTF8.GetBytes(HaldusHtml), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            AddFile(tar, "ui/taasta.cgi", new UTF8Encoding(false).GetBytes(TaastaCgi.Replace("\r\n", "\n")),
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }
    packageTgz = tgz.ToArray();
}

// 2) INFO, skriptid ja conf (DSM 7: pakett jookseb oma kasutajana, Web Station serveerib staatilisi faile).
// PHP profiili "backend" Synology arendusjuhendi järgi: 3 = PHP 5.6, 4 = 7.0, 5 = 7.1, 6 = 7.2, 7 = 7.3, edasi 8 = 7.4, 9 = 8.0,
// 10 = 8.1, 11 = 8.2. Ettevõtte NAS-is (15.12.2026) andis 10 = PHP 8.1, mida polnud paigaldatud: DSM näitas profiilis "PHP 7.4"
// ja api.php vastas 502. SynoCommunity tabel (10 = 8.2) on vale. Pakett nõuab PHP8.2 → backend 11.
// Ehitusnumber = minutid alates 2026-01-01 (kasvab iga ehitusega), et Paketikeskus pakuks uuendust sama versiooni peale.
var buildNumber = (long)(DateTime.UtcNow - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMinutes;
var buildVersion = version.Trim() + "-" + buildNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
var checksum = Convert.ToHexString(MD5.HashData(packageTgz)).ToLowerInvariant();
var info = new StringBuilder()
    .AppendLine("package=\"" + PackageName + "\"")
    .AppendLine("version=\"" + buildVersion + "\"")
    .AppendLine("os_min_ver=\"7.2-64551\"")
    .AppendLine("displayname=\"Lehemeister\"")
    .AppendLine("description=\"Lehemeister brauseris: Painutus (joonis, mõõdud, joonistamine, 3D, simulatsioon, STEP, lõike-DXF), Laserile (mitu joonist korraga, mõõtkava kontroll), detailide eraldaja ja jooniste puhastaja. Sisselogimine e-postiga, administraator kutsub kasutajad. Arvutus käib kasutaja brauseris; NAS hoiab ainult ühist andmebaasi (pingid, tabelid, kinnitatud PL-id) ja kasutajaid. Jooniseid NAS-i ei salvestata.\"")
    .AppendLine("maintainer=\"Jüri Vahter\"")
    .AppendLine("arch=\"noarch\"")
    .AppendLine("install_dep_packages=\"WebStation:PHP8.2\"")
    .AppendLine("adminprotocol=\"http\"")
    .AppendLine("adminport=\"80\"")
    .AppendLine("adminurl=\"" + Alias + "/\"")
    .AppendLine("thirdparty=\"yes\"")
    .AppendLine(UiIcon(iconFolder) != null ? "dsmuidir=\"ui\"" : "")
    .AppendLine("checksum=\"" + checksum + "\"")
    .AppendLine("extractsize=\"" + ((extractBytes + 1023) / 1024) + "\"")
    .ToString().Replace("\r\n", "\n");

const string Privilege = "{\n  \"defaults\": {\n    \"run-as\": \"package\"\n  },\n  \"username\": \"" + PackageName + "\",\n  \"join-groupname\": \"http\"\n}\n";
var resource =
    "{\n" +
    "  \"webservice\": {\n" +
    "    \"services\": [{\n" +
    "      \"service\": \"" + PackageName + "\",\n" +
    "      \"display_name\": \"Lehemeister\",\n" +
    "      \"support_alias\": true,\n" +
    "      \"support_server\": true,\n" +
    "      \"type\": \"nginx_php\",\n" +
    "      \"root\": \"" + PackageName + "\",\n" +
    "      \"index\": [\"index.html\", \"index.php\"],\n" +
    "      \"connect_timeout\": 60,\n" +
    "      \"read_timeout\": 600,\n" +
    "      \"send_timeout\": 60,\n" +
    "      \"php\": {\n" +
    "        \"profile_name\": \"Lehemeister\",\n" +
    "        \"profile_desc\": \"Lehemeistri ühine andmebaas\",\n" +
    "        \"backend\": 11,\n" +
    "        \"open_basedir\": \"/var/services/web_packages/" + PackageName + ":/var/packages/" + PackageName + "/var:/tmp:/var/services/tmp:/volume1/Lehemeister:/volume2/Lehemeister\",\n" +
    "        \"extensions\": [\"openssl\"],\n" +
    "        \"php_settings\": {\n" +
    "          \"post_max_size\": \"16M\",\n" +
    "          \"upload_max_filesize\": \"16M\",\n" +
    "          \"memory_limit\": \"256M\"\n" +
    "        },\n" +
    "        \"user\": \"" + PackageName + "\",\n" +
    "        \"group\": \"http\"\n" +
    "      }\n" +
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
// Andmekaust (paketi var-kaust säilib uuendamisel). Skriptid jooksevad paketi kasutajana (DSM 7), PHP samuti.
const string PrepareData = "#!/bin/sh\nDATA=\"${SYNOPKG_PKGVAR:-/var/packages/" + PackageName + "/var}/data\"\nmkdir -p \"$DATA/files\" \"$DATA/uploads\" || exit 1\nchmod 0770 \"$DATA\" \"$DATA/files\" \"$DATA/uploads\" 2>/dev/null\nexit 0\n";
const string StartStop = "#!/bin/sh\n# Web Station serveerib veebilehte ja api.php-d, eraldi protsessi ei ole.\ncase \"$1\" in\n  start|stop|status) exit 0 ;;\nesac\nexit 0\n";

Directory.CreateDirectory(Path.GetDirectoryName(outFile)!);
using (var output = File.Create(outFile))
using (var spk = new TarWriter(output, TarEntryFormat.Gnu, leaveOpen: false))
{
    var readable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    var executable = readable | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
    AddFile(spk, "INFO", Encoding.UTF8.GetBytes(info), readable);
    AddFile(spk, "package.tgz", packageTgz, readable);
    AddDirectory(spk, "scripts");
    foreach (var script in new[] { "preinst", "preuninst", "postuninst", "preupgrade" })
        AddFile(spk, "scripts/" + script, Encoding.ASCII.GetBytes(EmptyScript), executable);
    foreach (var script in new[] { "postinst", "postupgrade" })
        AddFile(spk, "scripts/" + script, Encoding.ASCII.GetBytes(PrepareData), executable);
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

static byte[]? UiIcon(string? folder)
{
    if (folder == null) return null;
    var path = Path.Combine(folder, "PACKAGE_ICON_256.PNG");
    return File.Exists(path) ? File.ReadAllBytes(path) : null;
}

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
