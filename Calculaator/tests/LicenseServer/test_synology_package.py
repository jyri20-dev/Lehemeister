"""Exercise package setup and upgrades against fixture-only storage.

Windowsis kasutab Git Bashi, Linuxis /bin/bash; lisaks kontrollitakse süntaksit POSIX sh-ga (dash/sh), sest DSM käivitab /bin/sh.
"""
from pathlib import Path
import json, os, shutil, subprocess, tempfile

root=Path(__file__).resolve().parents[2]
synology=root/"tools/LicenseServer/synology"
scripts=synology/"scripts"
candidates=[Path("C:/Program Files/Git/bin/bash.exe"),Path("/bin/bash"),Path(shutil.which("bash") or "/nonexistent")]
bash=next((c for c in candidates if c.exists()),None)
if os.environ.get("SPK_TEST_SHELL"):
    bash=Path(os.environ["SPK_TEST_SHELL"])  # nt dash: käivitab skriptid päris POSIX sh-ga nagu DSM
if bash is None:
    raise SystemExit("bash required for package script checks (Git Bash on Windows, /bin/bash on Linux)")
posix=[Path(p) for p in (shutil.which("dash"),"/bin/sh") if p and Path(p).exists() and os.name!="nt"]
shell_files=list(scripts.iterdir())+[synology/"WIZARD_UIFILES/upgrade_uifile.sh",synology/"ui/api.cgi"]
for script in shell_files:
    assert script.read_bytes().startswith(b"#!/bin/sh\n") and b"\r" not in script.read_bytes(), script
    subprocess.run([str(bash),"-n",str(script)],check=True)
    for sh in posix[:1]:
        subprocess.run([str(sh),"-n",str(script)],check=True)
# 1.4.0: peamenüü ikoon on DSM-i sisene rakenduseaken (tüüp "app"), ui/config on staatiline ja ühtib INFO dsmappname-ga.
APP_ID="SYNO.SDS.CalculaatorLicense.Application"
config=json.loads((synology/"ui/config").read_text(encoding="utf-8"))
app=config["litsents.js"][APP_ID]
assert app["type"]=="app" and app["appWindow"]=="SYNO.SDS.CalculaatorLicense.MainWindow" and app["allUsers"] is False and ".url" not in config
assert f'dsmappname="{APP_ID}"' in (synology/"INFO").read_text(encoding="utf-8")
with tempfile.TemporaryDirectory(prefix="calculaator-spk-fixture-") as temporary:
    location=Path(temporary)/"var"
    target=Path(temporary)/"target"
    (target/"ui").mkdir(parents=True)
    shutil.copy(synology/"ui/config",target/"ui/config")
    original_config=(target/"ui/config").read_bytes()
    cgi=target/"ui/api.cgi"
    shutil.copy(synology/"ui/api.cgi",cgi); cgi.chmod(0o644)
    env=dict(os.environ,SYNOPKG_PKGVAR=location.as_posix(),SYNOPKG_PKGDEST=target.as_posix(),SYNOPKG_PKG_STATUS="INSTALL",
             wizard_smtp_password="Fixture only: $quotes ' chars !",wizard_admin_url="")
    def run(name,*args,**changes):
        return subprocess.run([str(bash),str(scripts/name),*args],env=dict(env,**changes),capture_output=True)
    admin_url=location/"admin_url.txt"
    assert run("preinst").returncode==0
    result=run("postinst")
    assert result.returncode==0, result.stderr.decode()
    secret=location/"secrets/smtp_password.txt"
    before=secret.read_bytes()
    assert before==env["wizard_smtp_password"].encode()
    assert not result.stdout and not result.stderr
    assert not admin_url.exists(), "Tühi domeeniväli ei tohi faili luua"
    # 1.4.1: DSM-i silla saladus (64 hex, 600) ja api.cgi käivitusõigus.
    bridge=location/"secrets/dsm_bridge.txt"
    import re as _re
    first_secret=bridge.read_text()
    assert _re.fullmatch(r"[0-9a-f]{64}\n",first_secret), first_secret
    assert oct(bridge.stat().st_mode & 0o777)=="0o600" and oct((location/"secrets").stat().st_mode & 0o777)=="0o700"
    assert oct(cgi.stat().st_mode & 0o777)=="0o755", "postinst ei teinud api.cgi käivitatavaks"
    # Valikuline HTTPS-domeen: normaliseeritakse kujule https://domeen/.
    assert run("preinst",wizard_admin_url="https://Litsents.Firma.ee").returncode==0
    assert run("postinst",wizard_admin_url="https://Litsents.Firma.ee").returncode==0
    assert admin_url.read_text()=="https://litsents.firma.ee/\n"
    # Vigased aadressid lükatakse preinst-is tagasi ja postinst ei muuda senist.
    for bad in ("http://litsents.firma.ee","https://firma.ee/haldus","https://x.ee\",\"allUsers\":true","javascript:alert(1)","https://user@host.ee"):
        failed=run("preinst",wizard_admin_url=bad)
        assert failed.returncode!=0 and "https://" in failed.stderr.decode(), bad
        assert run("postinst",wizard_admin_url=bad).returncode==0
        assert admin_url.read_text()=="https://litsents.firma.ee/\n", bad
    vault=location/"data/issuer.keyvault"
    vault.write_bytes(b"encrypted fixture placeholder")
    devices=location/"data/devices.json"
    devices.write_text("[]")
    # Uuendus (1.3.0 → 1.4.0): uus target, tühi wizard → andmed, saladus ja domeen jäävad; ui/config jääb paketi omaks.
    assert run("preinst",SYNOPKG_PKG_STATUS="UPGRADE",wizard_smtp_password="").returncode==0
    assert run("postinst",SYNOPKG_PKG_STATUS="UPGRADE",wizard_smtp_password="").returncode==0
    assert secret.read_bytes()==before and vault.read_bytes()==b"encrypted fixture placeholder" and devices.exists()
    assert admin_url.read_text()=="https://litsents.firma.ee/\n", "Uuendus kaotas HTTPS-domeeni"
    assert (target/"ui/config").read_bytes()==original_config, "Skriptid ei tohi ui/config-i muuta"
    assert bridge.read_text()==first_secret, "Uuendus vahetas DSM-i silla saladuse"
    cgi.chmod(0o644); bridge.chmod(0o644)
    assert run("preupgrade").returncode==0 and run("postupgrade").returncode==0
    assert bridge.read_text()==first_secret and oct(bridge.stat().st_mode & 0o777)=="0o600" and oct(cgi.stat().st_mode & 0o777)=="0o755"
    bridge.write_text("rikutud\n")
    assert run("postupgrade").returncode==0
    assert _re.fullmatch(r"[0-9a-f]{64}\n",bridge.read_text()) and bridge.read_text()!=first_secret, "Vigast saladust ei asendatud"
    # Uuendusaken näitab senist domeeni.
    log=Path(temporary)/"wizard.json"
    shown=subprocess.run([str(bash),str(synology/"WIZARD_UIFILES/upgrade_uifile.sh")],env=dict(env,SYNOPKG_TEMP_LOGFILE=log.as_posix()),capture_output=True)
    assert shown.returncode==0, shown.stderr.decode()
    json.loads(log.read_text(encoding="utf-8"))
    assert run("start-stop-status","start").returncode==0 and run("start-stop-status","stop").returncode==0
    assert run("preuninst").returncode==0
    assert run("postuninst").returncode==0
    assert vault.exists() and secret.exists()
    assert run("preinst",wizard_smtp_password="").returncode!=0
print("Package script syntax (bash + POSIX sh, incl. api.cgi), DSM app config, DSM bridge secret (generated, kept, 600), api.cgi mode, exact secret preservation, upgrade retention, HTTPS domain validation and uninstall retention passed.")
