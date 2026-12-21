"""Build and verify the DSM container-backed package, without any private credentials.

Kaks režiimi (1.3.0):
- binaarpakett: kui artifacts/NAS-LicenseServer/publish/LicenseServer.dll on olemas (linux-x64 publish), pakitakse see nagu 1.2.0;
- lähtekoodipakett: muidu pakitakse ainult serveri lähtekood + LicenseProtocol.cs ja Container Manager ehitab pildi NAS-is
  (mitmeastmeline Dockerfile: dotnet/sdk:8.0 restore+publish → dotnet/aspnet:8.0).
Paketti ei lähe kunagi võtmehoidlaid, saladusi ega ehitusjääke.
"""
from pathlib import Path
import gzip, hashlib, io, json, re, shutil, subprocess, sys, tarfile, tempfile
from PIL import Image

VERSION="1.4.3"
APP_ID="SYNO.SDS.CalculaatorLicense.Application"
UI_WEB=("index.html","admin.js","styles.css")  # halduse leht DSM-i sees (sama mis teenuse wwwroot)
ICON_SIZES=(16,24,32,48,64,72,256)
root=Path(__file__).resolve().parents[2]
source=Path(__file__).resolve().parent
synology=source/"synology"
publish=root/"artifacts/NAS-LicenseServer/publish"
output=root/f"artifacts/Calculaator-License-DS920-{VERSION}.spk"
mode="source" if "--source" in sys.argv or not (publish/"LicenseServer.dll").is_file() else "binary"
protocol=root/"src/Calculaator.Infrastructure/Licensing/LicenseProtocol.cs"
FORBIDDEN_NAME=re.compile(r"(\.keyvault|smtp_password|secrets?/|\.env$|\.pem$|\.pfx$|\.key$|/bin/|/obj/|\.pdb$|admin_url\.txt|devices\.json|dsm_bridge)",re.I)
FORBIDDEN_TEXT=(b"PRIVATE KEY",b"BEGIN RSA",b"BEGIN EC PRIVATE")

def add_bytes(tar, name, data, mode=0o644):
    item=tarfile.TarInfo(name)
    item.size=len(data); item.mode=mode; item.uid=item.gid=0; item.mtime=0
    tar.addfile(item,io.BytesIO(data))

def text(path):
    """Tekstifailid LF-reavahetusega (DSM-i sh ei talu CRLF-i)."""
    return path.read_text(encoding="utf-8").replace("\r\n","\n").encode()

def source_files():
    """Lähtekoodipaketi failid: serveri .cs + csproj + wwwroot ja lingitud LicenseProtocol.cs (sama suhteline tee kui repos)."""
    files={}
    for file in sorted(source.rglob("*")):
        rel=file.relative_to(source)
        if not file.is_file() or rel.parts[0] in ("bin","obj","synology","third-party-licenses"):
            continue
        if file.suffix==".cs" or file.name=="LicenseServer.csproj" or rel.parts[0]=="wwwroot":
            files["server/tools/LicenseServer/"+rel.as_posix()]=file
    files["server/src/Calculaator.Infrastructure/Licensing/LicenseProtocol.cs"]=protocol
    return files

def icon_pngs():
    with Image.open(root/"src/Calculaator.App/Assets/Calculaator.ico") as icon:
        sizes=sorted(icon.info.get("sizes") or [icon.size])
        largest=max(sizes)
        icon.size=largest
        image=icon.convert("RGBA")
    result={}
    for size in sorted(set(ICON_SIZES)|{64,256}):
        png=io.BytesIO();image.resize((size,size),Image.Resampling.LANCZOS).save(png,format="PNG",optimize=True)
        result[size]=png.getvalue()
    return result

icons=icon_pngs()
payload=io.BytesIO()
payload_size=0
# gzip mtime=0: sama lähtekood annab baidi-täpselt sama paketi (kontrollsumma ei muutu ehitusajaga).
with gzip.GzipFile(filename="",fileobj=payload,mode="wb",mtime=0) as compressed, tarfile.open(fileobj=compressed,mode="w",format=tarfile.PAX_FORMAT) as tar:
    def put(name,data,mode=0o644):
        global payload_size
        payload_size+=len(data); add_bytes(tar,name,data,mode)
    if mode=="binary":
        for file in sorted(publish.rglob("*")):
            if file.is_file() and file.suffix!=".pdb":
                put("server/publish/"+file.relative_to(publish).as_posix(),file.read_bytes(),0o755 if file.name=="LicenseServer" else 0o644)
        for file in (source/"Dockerfile",source/".dockerignore"):
            put("server/"+file.name,text(file))
    else:
        for name,file in source_files().items():
            put(name,text(file) if file.suffix in (".cs",".csproj",".html",".js",".css") else file.read_bytes())
        put("server/Dockerfile",text(synology/"server/Dockerfile.source"))
        put("server/.dockerignore",text(synology/"server/dockerignore.source"))
    put("server/compose.yaml",text(synology/"server/compose.yaml"))
    # DSM-i peamenüü rakendus (dsmuidir="ui", tüüp "app"): aken iframe'iga halduse lehele, API läbi api.cgi (1.4.0, QuickConnect).
    put("ui/config",text(synology/"ui/config"))
    put("ui/litsents.js",text(synology/"ui/litsents.js"))
    put("ui/api.cgi",text(synology/"ui/api.cgi"),0o755)
    for name in UI_WEB:
        put("ui/"+name,text(source/"wwwroot"/name))
    for size in ICON_SIZES:
        put(f"ui/images/litsents_{size}.png",icons[size])
    put("PAIGALDUS.md",text(synology/"PAIGALDUS.md"))
    put("THIRD_PARTY_NOTICES.md",text(source/"THIRD_PARTY_NOTICES.md"))
    for file in sorted((source/"third-party-licenses").iterdir()):
        put("third-party-licenses/"+file.name,file.read_bytes())
package=payload.getvalue()
extractsize=payload_size//1024+128
info=(synology/"INFO").read_text(encoding="utf-8").replace("\r\n","\n").rstrip()+"\nchecksum=\""+hashlib.md5(package).hexdigest()+"\"\nextractsize=\""+str(extractsize)+"\"\n"
output.parent.mkdir(parents=True,exist_ok=True)
with tarfile.open(output,"w",format=tarfile.USTAR_FORMAT) as tar:
    add_bytes(tar,"INFO",info.encode())
    add_bytes(tar,"package.tgz",package)
    for folder in ("scripts","conf","WIZARD_UIFILES"):
        for file in sorted((synology/folder).iterdir()):
            executable=folder=="scripts" or file.suffix==".sh"
            add_bytes(tar,folder+"/"+file.name,text(file),0o755 if executable else 0o644)
    add_bytes(tar,"LICENSE",(synology/"LICENSE").read_bytes())
    add_bytes(tar,"PACKAGE_ICON.PNG",icons[64])
    add_bytes(tar,"PACKAGE_ICON_256.PNG",icons[256])

# ---- Kontroll ----
def info_keys(raw):
    return dict(re.findall(r'^([a-z_]+)="([^"]*)"$',raw,re.M))
with tarfile.open(output) as tar:
    names=tar.getnames()
    assert tar.extractfile("package.tgz").read()==package
    raw_info=tar.extractfile("INFO").read().decode()
    keys=info_keys(raw_info)
    assert keys["checksum"]==hashlib.md5(package).hexdigest()
    assert keys["package"]=="CalculaatorLicense", "Pakett peab jääma samaks (uuendus säilitab andmed)"
    assert keys["version"]==VERSION+"-0001"
    assert keys["dsmuidir"]=="ui" and keys["dsmappname"]==APP_ID
    for required in ("displayname","os_min_ver","arch","maintainer","description","install_dep_packages","extractsize"):
        assert keys.get(required), required
    assert "\r" not in raw_info
    for name in ("conf/resource","conf/privilege","WIZARD_UIFILES/install_uifile"):
        json.loads(tar.extractfile(name).read())
    wizard=json.dumps(json.loads(tar.extractfile("WIZARD_UIFILES/install_uifile").read()))
    assert "wizard_admin_url" in wizard and "wizard_smtp_password" in wizard
    assert "WIZARD_UIFILES/upgrade_uifile.sh" in names
    for file in tar.getmembers():
        assert not file.name.startswith("/") and ".." not in Path(file.name).parts
        assert not FORBIDDEN_NAME.search(file.name), file.name
        if file.name.startswith("scripts/") or file.name.endswith(".sh"):
            content=tar.extractfile(file).read()
            assert file.mode==0o755 and content.startswith(b"#!/bin/sh\n") and b"\r" not in content, file.name
    for size,name in ((64,"PACKAGE_ICON.PNG"),(256,"PACKAGE_ICON_256.PNG")):
        with Image.open(io.BytesIO(tar.extractfile(name).read())) as icon:
            assert icon.size==(size,size)
with tarfile.open(fileobj=io.BytesIO(package),mode="r:gz") as tar:
    names=tar.getnames()
    for member in tar.getmembers():
        assert not member.name.startswith("/") and ".." not in Path(member.name).parts
        assert not FORBIDDEN_NAME.search(member.name), member.name
        data=tar.extractfile(member).read()
        assert not any(marker in data for marker in FORBIDDEN_TEXT), member.name
    config=json.loads(tar.extractfile("ui/config").read())
    app=config["litsents.js"][APP_ID]
    assert app["type"]=="app" and app["title"]=="Calculaator litsents" and app["icon"]=="images/litsents_{0}.png" and app["allUsers"] is False
    assert app["appWindow"] in config["litsents.js"] and ".url" not in config, "ikoon peab avama DSM-i sisese akna (mitte välise URL-i)"
    script=tar.extractfile("ui/litsents.js").read().decode()
    assert app["appWindow"] in script and "webman/3rdparty/CalculaatorLicense/index.html" in script
    cgi=tar.getmember("ui/api.cgi"); cgi_text=tar.extractfile(cgi).read()
    assert cgi.mode==0o755 and cgi_text.startswith(b"#!/bin/sh\n") and b"\r" not in cgi_text
    assert not any(re.search(rb"\beval\b",line) for line in cgi_text.splitlines() if not line.lstrip().startswith(b"#")), "api.cgi ei tohi eval-i kasutada"
    assert b"authenticate.cgi" in cgi_text and b"administrators" in cgi_text and b"127.0.0.1:5088" in cgi_text
    assert b"X-Calc-Status" in cgi_text and f'CALC_VERSION="{VERSION}"'.encode() in cgi_text and not re.search(rb"\b[0-9a-f]{64}\b",cgi_text)
    shell=shutil.which("dash") or shutil.which("sh")
    if shell:
        with tempfile.NamedTemporaryFile(suffix=".cgi",delete=False) as handle:
            handle.write(cgi_text)
        try: subprocess.run([shell,"-n",handle.name],check=True)
        finally: Path(handle.name).unlink()
    for name in UI_WEB:
        assert tar.extractfile("ui/"+name).read()==text(source/"wwwroot"/name), name
    index=tar.extractfile("ui/index.html").read().decode()
    assert 'src="admin.js?v='+VERSION+'"' in index and 'href="styles.css?v='+VERSION+'"' in index, "DSM-i lehel peavad viited olema suhtelised"
    for size in ICON_SIZES:
        with Image.open(io.BytesIO(tar.extractfile("ui/"+app["icon"].replace("{0}",str(size))).read())) as icon:
            assert icon.size==(size,size) and icon.mode=="RGBA", size
    compose=tar.extractfile("server/compose.yaml").read().decode()
    assert "127.0.0.1:5088:8080" in compose and "build: ." in compose and f"calculaator-license-spk:{VERSION}" in compose and "DSM_BRIDGE_FILE: /config/secrets/dsm_bridge.txt" in compose
    if mode=="binary":
        assert "server/publish/LicenseServer.dll" in names
        assert "server/publish/wwwroot/index.html" in names
        assert "server/publish/wwwroot/admin.js" in names
    else:
        docker=tar.extractfile("server/Dockerfile").read().decode()
        assert "mcr.microsoft.com/dotnet/sdk:8.0" in docker and "mcr.microsoft.com/dotnet/aspnet:8.0" in docker
        for required in ("Program.cs","LicenseRegistry.cs","OwnerAuthentication.cs","DeviceRegistry.cs","Crypto/KeyVault.cs","LicenseServer.csproj",
                         "wwwroot/index.html","wwwroot/admin.js","wwwroot/styles.css","wwwroot/request.html","wwwroot/request.js"):
            assert "server/tools/LicenseServer/"+required in names, required
        assert "server/src/Calculaator.Infrastructure/Licensing/LicenseProtocol.cs" in names
        assert "server/.dockerignore" in names
        allowed=re.compile(r"^(server/(tools/LicenseServer/[\w./-]+\.(cs|csproj|html|js|css)|src/Calculaator\.Infrastructure/Licensing/LicenseProtocol\.cs|Dockerfile|\.dockerignore|compose\.yaml)|ui/(config|litsents\.js|api\.cgi|index\.html|admin\.js|styles\.css|images/litsents_\d+\.png)|PAIGALDUS\.md|THIRD_PARTY_NOTICES\.md|third-party-licenses/[\w.-]+)$")
        unexpected=[n for n in names if not allowed.match(n)]
        assert not unexpected, unexpected
print(f"Built and verified {output.name} ({mode} mode): {output.stat().st_size} bytes")
print("SHA256 "+hashlib.sha256(output.read_bytes()).hexdigest())
