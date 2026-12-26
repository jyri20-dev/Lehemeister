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
// Kasutus: Lehemeister.NasPackage --web <wwwroot> --out <fail.spk> --version 1.12.14 [--icons <kaust>] [--varu-port 53492]
// 1.33.0 (kasutaja 24.12.2026: "eraldi backup litsentsi server mingi kindla pordiga … eraldi bat fail"): --varu-port teeb samadest
// veebifailidest teise paketi "Lehemeister varuserver" (lehemeister-varu): oma andmekaust, oma HTTPS-port (Web Stationi "server"
// portaal, leht on aadressi juurikaustas) ja paigaldusaknas kohustuslik varu-NAS-i võti. Ehitab Build-KODU-NAS.cmd.

var varuPort = int.TryParse(ParseArgs(args).GetValueOrDefault("varu-port"), out var portNumber) ? portNumber : 0;
if (varuPort is < 0 or > 65535) { Console.Error.WriteLine("Vigane port: " + varuPort); return 2; }
var varu = varuPort > 0;
var PackageName = varu ? "lehemeister-varu" : "lehemeister";
var Title = varu ? "Lehemeister varuserver" : "Lehemeister";
const string Alias = "lehemeister";
// DSM-i peamenüü (Synology arendusjuhend, Desktop Application / config): "Lehemeister" tuleb Web Stationi portaalist
// (1.12.48: teenuse "icon", portaali display_name ja dsmappname võeti ära – 1.12.46/47 järel ei töötanud NAS-is veeb ega PHP), "Lehemeistri haldus" on ui/config url-rakendus. url peab olema täisaadress või 3rdparty/<pakett>/…:
// url on täistee /webman/3rdparty/… (juhendi "3rdparty/…" avas DSM-is https://…:5001/3rdparty/… → 404, 1.12.50); haldus.html (ui kaustas) suunab sama hosti aadressile /lehemeister/?haldus (DSM-i port 5000/5001 → veeb port 80).
var AppId = "SYNO.SDS._ThirdParty.App." + (varu ? "lehemeister_varu" : "lehemeister_haldus");
var UiConfig =
    "{\n" +
    "  \".url\": {\n" +
    "    \"" + AppId + "\": {\n" +
    "      \"type\": \"url\",\n" +
    "      \"icon\": \"images/icon_{0}.png\",\n" +
    "      \"title\": \"" + (varu ? Title : "Lehemeistri haldus") + "\",\n" +
    "      \"desc\": \"Kasutajad, konto taotlused, vead ja ühine andmebaas (administraator)\",\n" +
    "      \"url\": \"/webman/3rdparty/" + PackageName + "/haldus.html\",\n" +
    "      \"allUsers\": true\n" +
    "    }\n" +
    "  }\n" +
    "}\n";
var HaldusHtml = varu
    // 1.36.0 (kasutaja 24.12.2026: "siin peaks ta ikka üritama nasi enda ip"): DSM on kaugelt avatud QuickConnecti kaudu, mis varuserveri
    // porti ei vahenda. Siis minnakse NAS-i avalikule aadressile: aadress.js (skriptid, FindAddress) või üks kord käsitsi sisestatud.
    ? "<!DOCTYPE html>\n<html lang=\"et\"><head><meta charset=\"utf-8\"><title>Lehemeister varuserver</title><style>body{font:16px sans-serif;margin:40px;max-width:560px}input{font:inherit;padding:6px;width:260px}button{font:inherit;padding:6px 14px}</style></head><body>\n" +
      "<div id=\"ask\" hidden><h2>Lehemeister varuserver</h2><p>QuickConnect avab ainult DSM-i. Sisesta selle NAS-i avalik IP või nimi; edaspidi avaneb leht ise.</p>" +
      "<p><input id=\"a\" placeholder=\"80.0.0.1\"> <button id=\"b\">Ava</button></p></div>\n" +
      "<script src=\"aadress.js\"></script>\n" +
      "<script>\nvar port=" + varuPort + ",h=location.hostname,ok=/^[A-Za-z0-9.-]{3,253}$/;\n" +
      "function go(x){location.replace('https://'+x+':'+port+'/?haldus');}\n" +
      "if(!/(^|\\.)quickconnect\\.(to|cn)$/i.test(h)){go(h);}\n" +
      "else{var s='';try{s=localStorage.getItem('lehemeister-varu')||'';}catch(e){}\n" +
      "s=s||window.lehemeisterAadress||'';if(ok.test(s)){go(s);}else{document.getElementById('ask').hidden=false;}\n" +
      "document.getElementById('b').onclick=function(){var v=document.getElementById('a').value.trim().replace(/^https?:\\/\\//,'').replace(/[:\\/].*$/,'');if(!ok.test(v))return;try{localStorage.setItem('lehemeister-varu',v);}catch(e){}go(v);};}\n" +
      "</script>\n</body></html>\n"
    : "<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>Lehemeistri haldus</title></head><body>\n" +
      "<p>Avan Lehemeistri haldust… <a id=\"l\" href=\"/" + Alias + "/?haldus\">Ava</a></p>\n" +
      "<script>var u='http://'+location.hostname+'/" + Alias + "/?haldus';document.getElementById('l').href=u;location.replace(u);</script>\n" +
      "</body></html>\n";
// 1.29.0 (kasutaja 24.12.2026: "litsentsi saan ainult mina taastada … sisse ehitatud peab olema"): DSM-i taastelinki (ui/taasta.cgi,
// 16.12.2026) enam paketis ei ole – sellega sai iga NAS-i administraator teha ükskõik millise e-posti Lehemeistri administraatoriks.
// Halduse ligipääsu taastab ainult omanik: lingiga oma aadressile või omaniku võtmega (veebikausta omanik.pub = võtme avalik pool,
// vt auth.php "omanik"). Paketi uuendamisel kaob vana taasta.cgi NAS-ist koos vana target-kaustaga; auth.php seda faili enam ei loe.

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
                if (!varu) data = Encoding.UTF8.GetBytes(html.Replace("<base href=\"/\" />", "<base href=\"/" + Alias + "/\" />", StringComparison.Ordinal));
            }
            if (varu && string.Equals(name, "web/api.php", StringComparison.Ordinal))
            {
                // Varuserveril on oma andmekaust (paketi kasutaja teise paketi kausta ei pääse).
                const string main = "'/var/packages/lehemeister/var/data'";
                var php = Encoding.UTF8.GetString(data);
                if (!php.Contains(main, StringComparison.Ordinal)) throw new InvalidDataException("api.php-s ei ole andmekausta rida: varuserverit ei saa teha.");
                data = Encoding.UTF8.GetBytes(php.Replace(main, "'/var/packages/" + PackageName + "/var/data'", StringComparison.Ordinal));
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
            if (varu) AddFile(tar, "ui/aadress.js", Encoding.UTF8.GetBytes("window.lehemeisterAadress='';\n"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            AddFile(tar, "ui/haldus.html", Encoding.UTF8.GetBytes(HaldusHtml), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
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
    .AppendLine("displayname=\"" + Title + "\"")
    .AppendLine(varu ? "description=\"Lehemeistri varuserver: kontode ja litsentside koopia ning programmi allalaadimine, kui põhiserver ei vasta.\"" : "description=\"Lehemeistri server: Windowsi programmi allalaadimine, kasutajad ja litsentsid, vestlused ning ühine andmebaas (pingid, tabelid, kinnitatud PL-id). Töö ise käib Windowsi programmis.\"")
    .AppendLine("maintainer=\"Jüri Vahter\"")
    .AppendLine("arch=\"noarch\"")
    .AppendLine("install_dep_packages=\"WebStation:PHP8.2\"")
    .AppendLine("adminprotocol=\"" + (varu ? "https" : "http") + "\"")
    .AppendLine("adminport=\"" + (varu ? varuPort : 80) + "\"")
    .AppendLine("adminurl=\"" + (varu ? "" : Alias + "/") + "\"")
    .AppendLine("thirdparty=\"yes\"")
    .AppendLine(UiIcon(iconFolder) != null ? "dsmuidir=\"ui\"" : "")
    .AppendLine("checksum=\"" + checksum + "\"")
    .AppendLine("extractsize=\"" + ((extractBytes + 1023) / 1024) + "\"")
    .ToString().Replace("\r\n", "\n");

var Privilege = "{\n  \"defaults\": {\n    \"run-as\": \"package\"\n  },\n  \"username\": \"" + PackageName + "\",\n  \"join-groupname\": \"http\"\n}\n";
var resource =
    "{\n" +
    "  \"webservice\": {\n" +
    "    \"services\": [{\n" +
    "      \"service\": \"" + PackageName + "\",\n" +
    "      \"display_name\": \"" + Title + "\",\n" +
    "      \"support_alias\": true,\n" +
    "      \"support_server\": true,\n" +
    "      \"type\": \"nginx_php\",\n" +
    "      \"root\": \"" + PackageName + "\",\n" +
    "      \"index\": [\"index.html\", \"index.php\"],\n" +
    "      \"connect_timeout\": 60,\n" +
    "      \"read_timeout\": 600,\n" +
    "      \"send_timeout\": 60,\n" +
    "      \"php\": {\n" +
    "        \"profile_name\": \"" + Title + "\",\n" +
    "        \"profile_desc\": \"Lehemeistri ühine andmebaas\",\n" +
    "        \"backend\": 11,\n" +
    "        \"open_basedir\": \"/var/services/web_packages/" + PackageName + ":/var/packages/" + PackageName + "/var:/tmp:/var/services/tmp:/volume1:/volume2:/volume3:/volume4\",\n" +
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
    "      \"type\": \"" + (varu ? "server" : "alias") + "\",\n" +
    "      \"name\": \"" + Title + "\",\n" +
    (varu ? "      \"https_port\": [" + varuPort + "]\n" : "      \"alias\": \"" + Alias + "\"\n") +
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
var PrepareData = "#!/bin/sh\nDATA=\"${SYNOPKG_PKGVAR:-/var/packages/" + PackageName + "/var}/data\"\nmkdir -p \"$DATA/files\" \"$DATA/uploads\" || exit 1\nchmod 0770 \"$DATA\" \"$DATA/files\" \"$DATA/uploads\" 2>/dev/null\n";
// 1.32.0 (kasutaja 24.12.2026: "ma ei saa ka varu nas seadistada"; alates 1.33.0 ainult varuserveri paketis): väljast (QuickConnect) pääseb ainult DSM-i, mitte paketi veebilehele.
// Varu-NAS-i võti küsitakse seetõttu Paketikeskuse paigaldusaknas; postinst teeb NAS-ist varu (auth/varu.json, vt varu.php).
const string BackupKey = "KEY=$(printf '%s' \"$wizard_varu_voti\" | tr 'A-F' 'a-f')\nif [ ${#KEY} -eq 64 ] && [ -z \"$(printf '%s' \"$KEY\" | tr -d '0-9a-f')\" ]; then\n" +
    "  mkdir -p \"$DATA/auth\" && chmod 0770 \"$DATA/auth\" || exit 1\n  (umask 077; printf '{\"role\":\"mirror\",\"key\":\"%s\"}' \"$KEY\" > \"$DATA/auth/varu.json\") || exit 1\nfi\n";
const string InstallWizard = "[{\n  \"step_title\": \"Varuserveri võti\",\n  \"items\": [{\n    \"type\": \"textfield\",\n" +
    "    \"desc\": \"Kleebi siia võti, mille lõid töö NAS-i Lehemeistri halduses (Haldus, Seaded, Varu-NAS, Loo võti).\",\n" +
    "    \"subitems\": [{\n      \"key\": \"wizard_varu_voti\",\n      \"desc\": \"Varu-NAS-i võti\",\n      \"validator\": {\n        \"allowBlank\": false,\n" +
    "        \"regex\": { \"expr\": \"/^[a-fA-F0-9]{64}$/\", \"errorText\": \"Võti on 64 märki (0-9, a-f).\" }\n      }\n    }]\n  }]\n}]\n";
// NAS-i avalik IP Synology enda teenusest (sama, mida kasutab DSM-i DDNS); ebaõnnestumine ei sega paigaldamist (haldus.html küsib siis aadressi).
const string FindAddress = "IP=$(curl -s -m 8 http://checkip.synology.com/ 2>/dev/null | grep -oE '[0-9]{1,3}(\\.[0-9]{1,3}){3}' | head -n 1)\n" +
    "if [ -n \"$IP\" ]; then printf \"window.lehemeisterAadress='%s';\\n\" \"$IP\" > \"${SYNOPKG_PKGDEST:-/var/packages/lehemeister-varu/target}/ui/aadress.js\" 2>/dev/null; fi\n";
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
    AddFile(spk, "scripts/postinst", Encoding.ASCII.GetBytes(PrepareData + (varu ? BackupKey + FindAddress : "") + "exit 0\n"), executable);
    AddFile(spk, "scripts/postupgrade", Encoding.ASCII.GetBytes(PrepareData + (varu ? FindAddress : "") + "exit 0\n"), executable);
    if (varu)
    {
        AddDirectory(spk, "WIZARD_UIFILES");
        AddFile(spk, "WIZARD_UIFILES/install_uifile", Encoding.UTF8.GetBytes(InstallWizard), readable);
    }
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
// 1.29.0: omaniku võtme avalik pool (Lehemeister.exe --omanik → DxfSorter.Web/wwwroot/omanik.pub). Ilma selleta saab omanik ligipääsu
// taastada ainult lingiga oma e-postile ja tühja paigalduse esimese konto saab teha kohtvõrgust ilma allkirjata.
Console.WriteLine(File.Exists(Path.Combine(webFolder, "omanik.pub"))
    ? "Omaniku võti: avalik pool (omanik.pub) on paketis."
    : "Omaniku võti: PUUDUB (omanik.pub ei ole veebikaustas). Loo võti: Lehemeister.exe --omanik, salvesta avalik pool faili DxfSorter.Web\\wwwroot\\omanik.pub ja ehita uuesti.");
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
