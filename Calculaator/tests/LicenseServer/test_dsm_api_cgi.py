"""DSM-i sisese halduse API vahendaja (synology/ui/api.cgi, 1.4.1) kontroll võlts-authenticate.cgi ja kohaliku testserveriga.

Käivitab CGI päris POSIX sh-ga (dash/sh) ja bashiga. Vajab curl-i (DSM-is /usr/bin/curl). Windowsis jäetakse vahele.
Vastus on alati HTTP 200; tegelik olek on päises X-Calc-Status (DSM-i veebiserver ei asenda veavastust oma lehega).
"""
from pathlib import Path
import base64, http.server, json, os, shutil, socket, subprocess, sys, tempfile, threading

root=Path(__file__).resolve().parents[2]
cgi=root/"tools/LicenseServer/synology/ui/api.cgi"
curl=shutil.which("curl")
if os.name=="nt" or not curl:
    print("SKIP: api.cgi test needs a POSIX shell and curl"); sys.exit(0)
shells=[s for s in dict.fromkeys(filter(None,[shutil.which("dash"),"/bin/sh",shutil.which("bash")])) if Path(s).exists()]
TOKEN="AB"*32
SECRET="c0ffee"*10+"beef"
seen=[]

class Backend(http.server.BaseHTTPRequestHandler):
    def log_message(self,*args): pass
    def respond(self,status,body,ctype="application/json",extra=()):
        self.send_response(status); self.send_header("Content-Type",ctype)
        for k,v in extra: self.send_header(k,v)
        self.send_header("Content-Length",str(len(body))); self.end_headers(); self.wfile.write(body)
    def record(self):
        length=int(self.headers.get("Content-Length") or 0)
        seen.append({"method":self.command,"path":self.path,"headers":{k.lower():v for k,v in self.headers.items()},"body":self.rfile.read(length)})
    def do_GET(self):
        self.record()
        if self.path=="/vault/backup":
            self.respond(200,bytes(range(256))*4,"application/octet-stream",[("Content-Disposition",'attachment; filename=Calculaator-issuer.keyvault'),("X-Secret","no")])
        elif self.path=="/licenses/history":
            self.respond(401,b'{"message":"no session"}')
        elif self.path=="/vault/public-key":
            self.respond(200,b"PEM",'application/x-pem-file',[("Content-Disposition",'attachment; filename="key.pem"\r\nSet-Cookie: x=1')])
        else:
            self.respond(200,b'{"service":"Calculaator owner licensing","version":"1.4.3"}')
    def do_POST(self):
        self.record()
        if self.path=="/owner/dsm":
            ok=seen[-1]["headers"].get("x-calc-bridge")==SECRET
            user=json.loads(seen[-1]["body"])["user"]
            self.respond(200 if ok else 401,json.dumps({"token":TOKEN,"email":"DSM: "+user,"expires":"2030-01-01T00:00:00Z"} if ok else {"message":"bad bridge"}).encode())
        else:
            self.respond(200,json.dumps({"echo":seen[-1]["body"].decode()}).encode())

def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1",0)); return s.getsockname()[1]
port=free_port()
server=http.server.ThreadingHTTPServer(("127.0.0.1",port),Backend)
threading.Thread(target=server.serve_forever,daemon=True).start()
def b64url(data): return base64.urlsafe_b64encode(data).rstrip(b"=").decode()
checks=0
try:
    with tempfile.TemporaryDirectory(prefix="calc-cgi-") as tmp:
        tmp=Path(tmp)
        auth=tmp/"authenticate.cgi"
        authlog=tmp/"auth.log"
        # Võlts-authenticate.cgi: logib meetodi, proovib sisendit lugeda (päris DSM-is võib POST-i korral nii juhtuda).
        auth.write_text('#!/bin/sh\nprintf "%s %s\\n" "${REQUEST_METHOD:-}" "$(cat | wc -c | tr -d " ")" >> "$AUTH_LOG"\nprintf "%s\\n" "${FAKE_DSM_USER:-}"\n'); auth.chmod(0o755)
        group=tmp/"group"
        group.write_text("administrators:x:101:jyri,other admin,DOM\\boss,jüri\nusers:x:100:mari,jyri\n")
        admin_url=tmp/"admin_url.txt"; admin_url.write_text("https://litsents.firma.ee/\n")
        bridge=tmp/"dsm_bridge.txt"; bridge.write_text(SECRET+"\n"); bridge.chmod(0o600)
        marker=tmp/"pwned"
        for shell in shells:
            def call(query,method="GET",body=b"",user="jyri",token="abc123",extra=None,backend=f"http://127.0.0.1:{port}"):
                env={"PATH":"/usr/bin:/bin","REQUEST_METHOD":method,"QUERY_STRING":query,"CONTENT_LENGTH":str(len(body)),
                     "CALC_AUTH_CGI":str(auth),"AUTH_LOG":str(authlog),"CALC_CURL":curl,"CALC_BACKEND":backend,"CALC_GROUP_FILE":str(group),
                     "CALC_ADMIN_URL_FILE":str(admin_url),"CALC_BRIDGE_FILE":str(bridge),"FAKE_DSM_USER":user,"HTTP_COOKIE":"id=dsm-session",
                     "HTTP_ORIGIN":"https://evil.example.com","TMPDIR":str(tmp)}
                if token: env["HTTP_X_SYNO_TOKEN"]=token
                env.update(extra or {})
                out=subprocess.run([shell,str(cgi)],input=body,env=env,capture_output=True,timeout=30).stdout
                head,_,payload=out.partition(b"\r\n\r\n")
                headers={}
                for line in head.decode().split("\r\n"):
                    k,_,v=line.partition(":"); headers[k.strip().lower()]=v.strip()
                assert headers.get("status")=="200 OK" and headers.get("x-calc-cgi")=="1.4.3", headers
                return int(headers.get("x-calc-status","0")),headers,payload
            def check(ok,why):
                global checks
                if not ok: raise AssertionError(f"[{shell}] {why}")
                checks+=1
            seen.clear(); authlog.write_text("")
            # 1. DSM-i administraator (SynoToken päises või päringus)
            check(call("p=/health",token="")[0]==401,"missing SynoToken accepted")
            check(call("p=/health",user="")[0]==401,"anonymous DSM user accepted")
            check(call("p=/health",user="mari")[0]==403,"non-admin accepted")
            check(call("p=/health",user="-x")[0]==403,"option-like user accepted")
            check(call("p=/health",user="a;id")[0]==403,"odd user name accepted")
            check(not seen,"backend called before admin verification")
            check(call("p=/health",user="jüri")[0]==200,"admin with umlaut in name (jüri) rejected")
            check(call("p=/health",user="märi")[0]==403,"non-admin with umlaut accepted")
            check(call("p=/health",user='a"b')[0]==403 and call("p=/health",user="a$(id)")[0]==403,"quote/dollar in user accepted")
            status,_,body=call("p=%2Fhealth&SynoToken=xyz",user="other admin",token="")
            check(status==200 and b"1.4.3" in body,"admin (SynoToken in query, space in name) rejected")
            check(call("p=/health",extra={"HTTP_X_SYNO_TOKEN":"hdr"})[0]==200,"SynoToken header rejected")
            check("cookie" not in seen[-1]["headers"] and "origin" not in seen[-1]["headers"],"Cookie/Origin forwarded")
            # authenticate.cgi käib GET-ina ja ei saa POST-i keha tarbida
            authlog.write_text("")
            body=b'{"email":"jyri.vahter@hotmail.com"}'
            status,_,payload=call("p=/owner/code","POST",body)
            check(status==200 and json.loads(payload)["echo"]==body.decode(),"POST body lost around authenticate.cgi")
            check(authlog.read_text().split()==["GET","0"],"authenticate.cgi not run as GET with empty input")
            # 2. Marsruudid
            for query,method in (("p=/licenses/heartbeat","POST"),("p=/activation/request","POST"),("p=/../etc/passwd","GET"),("p=/health","PUT"),
                                 ("p=/health%3Bid","GET"),("p=/vault/backup;id","GET"),("p=$(touch%20"+str(marker)+")","GET"),("p=`id`","GET"),
                                 ("","GET"),("p=http://evil/","GET"),("p=/owner/code","GET"),("p=/health%0d%0aX:1","GET"),
                                 ("p=/owner/dsm","POST"),("p=/owner/dsm","GET"),("p=/dsm/session","POST"),("p=/dsm/ping","GET")):
                check(call(query,method)[0]==403,f"route {method} {query} not rejected")
            check(not marker.exists(),"command injection through query")
            check(all(r["path"]!="/owner/dsm" for r in seen),"bridge reachable through whitelist")
            count=len(seen)
            # 3. Edastus: POST keha, päised, halduri võti
            body=json.dumps({"id":"a"*64,"code":"12345678","weird":"\"; rm -rf / #$(id)`id`"}).encode()
            status,headers,payload=call("p=/owner/verify","POST",body,extra={"HTTP_X_CALC_AUTH":TOKEN,"HTTP_X_CALC_BRIDGE":SECRET})
            req=seen[-1]
            check(status==200 and json.loads(payload)["echo"]==body.decode(),"POST body not forwarded exactly")
            check(req["path"]=="/owner/verify" and req["method"]=="POST" and req["headers"].get("content-type")=="application/json","forwarded request shape")
            check(req["headers"].get("authorization")=="Bearer "+TOKEN,"owner token not forwarded as Bearer")
            check("x-calc-bridge" not in req["headers"],"client-supplied bridge header forwarded")
            check("cookie" not in req["headers"] and "origin" not in req["headers"] and "x-syno-token" not in req["headers"],"DSM headers leaked to service")
            status,_,_=call("p=/owner/code","POST",b'{"email":"x"}',extra={"HTTP_AUTHORIZATION":"Bearer "+TOKEN.lower()})
            check(status==200 and seen[-1]["headers"].get("authorization")=="Bearer "+TOKEN.lower(),"Authorization header fallback")
            check(call("p=/owner/logout","POST",b"{}",extra={"HTTP_X_CALC_AUTH":"zz\r\nX-Evil: 1"})[0]==400,"bad owner token accepted")
            check(call("p=/vault/import","POST",b"x"*32769)[0]==413,"oversized body accepted")
            check(call("p=/vault/import","POST",b"{}",extra={"CONTENT_LENGTH":"abc"})[0]==411,"bad content length accepted")
            check(call("p=/vault/import","POST",b"{}",extra={"CONTENT_LENGTH":"10"})[0]==400,"short body accepted")
            # 4. GET-tunnel
            body=json.dumps({"email":"jyri.vahter@hotmail.com","note":"ä ö $(id) `id` \"x\""},ensure_ascii=False).encode()
            status,_,payload=call("p=/owner/code&m=POST&b="+b64url(body))
            check(status==200 and json.loads(payload)["echo"]==body.decode() and seen[-1]["method"]=="POST","tunnel body not forwarded as POST")
            status,_,payload=call("p=/dsm/ping&m=POST&b="+b64url(b'{"probe":1}'))
            check(status==200 and json.loads(payload)=={"ok":True,"method":"GET","tunnel":True,"bytes":11},"tunnel ping")
            for bad in ("m=PUT&b=e30","m=GET&b=e30","m=POST&b=e30%3D","m=POST&b=e3+0","m=POST&b=$(id)","m=POST&b=e30;id","m=POST&b=a"):
                check(call("p=/owner/code&"+bad)[0] in (400,403),f"tunnel accepted {bad}")
            check(call("p=/licenses/heartbeat&m=POST&b=e30")[0]==403,"tunnel bypasses route whitelist")
            check(call("p=/dsm/session&m=POST&b=e30")[0]==403,"tunnel reaches session as POST")
            check(call("p=/vault/import&m=POST&b="+b64url(b"x"*6145))[0]==413,"tunnel size cap missing")
            check(call("p=/vault/import&m=POST&b="+"A"*8200)[0]==413,"tunnel encoded size cap missing")
            check(call("p=/owner/code&m=POST&b="+b64url(b"{}"),user="mari")[0]==403,"tunnel skips admin check")
            # 5. Allalaadimine ja oleku edastus
            status,headers,payload=call("p=/vault/backup",extra={"HTTP_X_CALC_AUTH":TOKEN})
            check(status==200 and payload==bytes(range(256))*4,"binary download altered")
            check(headers.get("content-disposition")=="attachment; filename=Calculaator-issuer.keyvault" and headers.get("content-type")=="application/octet-stream","download headers lost")
            check("x-secret" not in headers,"unexpected backend header passed through")
            status,headers,payload=call("p=/vault/public-key")
            check(status==200 and "set-cookie" not in headers and "\n" not in headers.get("content-disposition","x"),"header injection from backend")
            status,_,payload=call("p=/licenses/history")
            check(status==401 and b"no session" in payload,"backend status not preserved")
            check(call("p=/health",backend="http://127.0.0.1:9")[0]==502,"backend down not reported")
            # 6. POST-proov, diagnostika, seadistus
            status,_,payload=call("p=/dsm/ping","POST",b'{"probe":1}')
            check(status==200 and json.loads(payload)=={"ok":True,"method":"POST","tunnel":False,"bytes":11},"POST ping")
            check(call("p=/dsm/ping","POST",b"{}",user="mari")[0]==403,"ping without admin")
            status,_,payload=call("p=/dsm/diag")
            diag=json.loads(payload)
            check(status==200 and diag["user"]=="jyri" and diag["admin"] is True and diag["bridgeSecretReadable"] is True and diag["backendHealth"]=="200" and diag["runAs"] and diag["token"] is True,f"diag content {diag}")
            check(SECRET not in payload.decode(),"diag leaks the bridge secret")
            diag=json.loads(call("p=/dsm/diag",user="mari")[2])
            check(diag["admin"] is False and diag["backendHealth"]=="-","diag for non-admin")
            diag=json.loads(call("p=/dsm/diag",token="")[2])
            check(diag["token"] is False and diag["user"]=="" and diag["admin"] is False,"diag without token")
            status,_,payload=call("p=/dsm/config")
            check(status==200 and json.loads(payload)["adminUrl"]=="https://litsents.firma.ee/","admin URL not returned")
            admin_url.write_text('https://x.ee/","evil":"1\n')
            check(json.loads(call("p=/dsm/config")[2])["adminUrl"]=="","malformed admin URL passed")
            admin_url.write_text("https://litsents.firma.ee/\n")
            # 7. DSM-i sild: ainult pärast administraatori kontrolli, saladus ainult /owner/dsm-ile, mitte brauserisse
            before=len(seen)
            check(call("p=/dsm/session",token="")[0]==401 and call("p=/dsm/session",user="")[0]==401 and call("p=/dsm/session",user="mari")[0]==403,"session without admin")
            check(len(seen)==before,"bridge called before admin verification")
            status,_,payload=call("p=/dsm/session",user="DOM\\boss")
            req=seen[-1]
            check(status==200 and json.loads(payload)["token"]==TOKEN and json.loads(payload)["email"]=="DSM: DOM\\boss","session not created")
            check(req["path"]=="/owner/dsm" and req["method"]=="POST" and req["headers"].get("x-calc-bridge")==SECRET and json.loads(req["body"])=={"user":"DOM\\boss"},"bridge request shape")
            check("authorization" not in req["headers"] and "cookie" not in req["headers"],"extra headers on bridge request")
            check(SECRET not in payload.decode(),"secret leaked to browser")
            bridge.write_text("not-a-secret\n")
            check(call("p=/dsm/session")[0]==503,"invalid secret file accepted")
            bridge.chmod(0o000)
            if not os.access(bridge,os.R_OK):
                check(call("p=/dsm/session")[0]==503 and json.loads(call("p=/dsm/diag")[2])["bridgeSecretReadable"] is False,"unreadable secret")
            bridge.chmod(0o600); bridge.write_text(SECRET+"\n")
            check(len(seen)>count,"nothing forwarded")
            check(not list(tmp.glob("calc-api.*")),"temporary files left behind")
finally:
    server.shutdown()
print(f"{checks} api.cgi checks passed with {', '.join(shells)}: DSM admin/SynoToken gate, route whitelist, injection, body forwarding, GET tunnel, diag, DSM bridge, downloads, status passthrough.")
