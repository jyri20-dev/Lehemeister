"""Käivita: python DxfSorter.Checks/verify_nas_seats.py [php]. Kasutab ajutist kohalikku NAS-i."""
from concurrent.futures import ThreadPoolExecutor
from http.cookiejar import CookieJar
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.error import HTTPError, URLError
from urllib.request import HTTPCookieProcessor, Request, build_opener
import hashlib
import json
import os
import re
import shutil
import signal
import socket
import subprocess
import sys
import time


def client(base):
    opener = build_opener(HTTPCookieProcessor(CookieJar()))

    def call(action, body=None, expected=200, remote=False):
        headers = {"Content-Type": "application/json", "X-Lehemeister": "1"}
        if remote:
            headers["X-Forwarded-For"] = "203.0.113.10"
        request = Request(
            f"{base}/api.php?a={action}",
            data=None if body is None else json.dumps(body).encode(),
            headers=headers,
        )
        try:
            response = opener.open(request, timeout=10)
        except HTTPError as error:
            response = error
        with response:
            result = json.load(response)
            assert response.code == expected, (action, expected, response.code, result)
        return result

    return call


def check(base, data):
    admin = client(base)
    # 1.29.0: esimene administraator saab olla ainult omanik (auth.php OWNER_EMAIL, loetakse failist).
    owner = re.search(r"const OWNER_EMAIL = '([^']+)';", (Path(__file__).resolve().parents[1] / "DxfSorter.Web" / "wwwroot" / "auth.php").read_text(encoding="utf-8")).group(1)
    admin_credentials = {"email": owner, "name": "Admin", "password": "Katse-admin-parool-42"}
    admin("setup", admin_credentials)
    for device_id in ("a" * 32, "b" * 32, "c" * 32):
        other_admin = client(base)
        other_admin("login", dict(admin_credentials, device_id=device_id))
        assert other_admin("auth_state")["user"]["seat_limit"] == 0

    user = {"email": "user@example.test", "name": "Katsekasutaja", "role": "user"}
    admin("user_add", user)
    first, same_machine, second, browser = (client(base) for _ in range(4))
    machine_a = dict(user, device_id="1" * 32, device_name="Katsearvuti A")
    machine_b = dict(user, device_id="2" * 32, device_name="Katsearvuti B")
    first("login", machine_a)
    same_machine("login", machine_a)
    assert first("auth_state")["user"]["seat_limit"] == 1
    admin("settings_save", {"allow_remote": True})
    session_folder = data / "auth" / "sessions"
    test_device = hashlib.sha256(machine_a["device_id"].encode()).hexdigest()

    def set_age(days):
        # Muudame ainult ajutise testi seansse, et kontrollida kuupäeva piire kella muutmata.
        verified = int(time.time()) - days * 86400
        for path in session_folder.glob("*.json"):
            session = json.loads(path.read_text())
            if session.get("device") == test_device:
                session["local_verified"] = verified
                path.write_text(json.dumps(session))
        return verified

    for days in (14, 15, 29):
        verified = set_age(days)
        state = first("auth_state", remote=True)
        assert state["user"] is not None
        assert state["license"]["local_verified"] == verified
        assert state["license"]["notice_due"] == (days >= 15)
    set_age(30)
    assert first("auth_state", remote=True)["user"] is None
    local = first("auth_state")
    assert local["user"] is not None and local["license"]["local"] and not local["license"]["notice_due"]
    # 1.29.0: teate tekst muutus juba 1.13.89-s ("Kõik seadmekohad on kasutusel (1/1): …"); kontroll oli vana teksti peal.
    assert "Kõik seadmekohad on kasutusel" in second("login", machine_b, 409)["error"]
    browser("login", user, 409)

    def account():
        return next(item for item in admin("users")["users"] if item["email"] == user["email"])

    one = account()
    assert one["seat_limit"] == 1 and len(one["devices"]) == 1
    assert one["devices"][0]["name"] == "Katsearvuti A"
    assert one["devices"][0]["id"] != machine_a["device_id"]
    admin("user_update", {"email": user["email"], "seat_limit": 0}, 400)
    admin("user_update", {"email": user["email"], "seat_limit": 2})
    second("login", machine_b)
    assert len(account()["devices"]) == 2
    admin("user_update", {"email": user["email"], "seat_limit": 1}, 409)
    revoke_a = {"email": user["email"], "device": one["devices"][0]["id"]}
    same_machine("device_revoke", revoke_a, 403)
    admin("device_revoke", revoke_a)
    assert first("auth_state")["device_revoked"]
    assert same_machine("auth_state")["user"] is None
    assert second("auth_state")["user"] is not None
    admin("user_update", {"email": user["email"], "seat_limit": 1})

    second("logout", {})
    assert account()["devices"] == []
    browser("login", dict(user, device_name="Brauser"))
    browser("login", dict(user, device_name="Brauser"))
    assert len(account()["devices"]) == 1
    first("login", machine_a, 409)
    browser("logout", {})
    with ThreadPoolExecutor(2) as pool:
        def compete(credentials):
            contender = client(base)
            try:
                contender("login", credentials)
                return True
            except AssertionError as error:
                assert error.args[0][:3] == ("login", 200, 409), error
                return False
        assert sum(pool.map(compete, (machine_a, machine_b))) == 1

    # Vana enne uuendust väljastatud seanss ei anna piirangust möödapääsu.
    token = "5" * 64
    key = hashlib.sha256(token.encode()).hexdigest()
    legacy = data / "auth" / "sessions" / (key + ".json")
    legacy.write_text(json.dumps({"email": user["email"], "expires": int(time.time()) + 600}))
    req = Request(base + "/api.php?a=auth_state", headers={"Cookie": "lehemeister_session=" + token})
    assert json.load(build_opener().open(req))["user"] is None

    backup = admin("auth_export")
    saved = next(item for item in backup["users"] if item["email"] == user["email"])
    assert saved["seat_limit"] == 1
    assert "devices" not in saved
    admin("user_update", {"email": user["email"], "seat_limit": 2})
    first("login", machine_a)
    second("login", machine_b)
    assert len(account()["devices"]) == 2
    admin("auth_import", backup)
    assert account()["seat_limit"] == 1 and len(account()["devices"]) == 1



if __name__ == "__main__":
    with TemporaryDirectory() as folder, TemporaryDirectory() as web, socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
        sock.close()
        php = sys.argv[1] if len(sys.argv) > 1 else "php"
        # 1.29.0: veebikaust on ajutine koopia (api.php ja auth.php), et repo omanik.pub (omaniku võtme avalik pool) kontrolli ei
        # segaks: koos võtmega nõuab esimese administraatori loomine omaniku allkirja (vt verify_nas_owner.py).
        for name in ("api.php", "auth.php", "varu.php"):
            shutil.copy(Path(__file__).resolve().parents[1] / "DxfSorter.Web" / "wwwroot" / name, Path(web) / name)
        env = dict(os.environ, LEHEMEISTER_DATA=folder)
        if os.name == "posix":
            env["PHP_CLI_SERVER_WORKERS"] = "4"
        server = subprocess.Popen([php, "-S", f"127.0.0.1:{port}", "-t", str(web)], env=env,
                                  stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                  start_new_session=os.name == "posix")
        base = f"http://127.0.0.1:{port}"
        try:
            for attempt in range(50):
                try:
                    client(base)("ping")
                    break
                except URLError:
                    if server.poll() is not None or attempt == 49:
                        raise
                    time.sleep(.1)
            check(base, Path(folder))
        finally:
            if server.poll() is None:
                if os.name == "posix":
                    os.killpg(server.pid, signal.SIGTERM)
                else:
                    server.terminate()
            server.wait(timeout=10)
    print("NAS-i seadmekohtade kontroll läbitud.")
