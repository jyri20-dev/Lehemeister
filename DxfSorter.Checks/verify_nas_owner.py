"""Käivita: python DxfSorter.Checks/verify_nas_owner.py [php]. Kasutab ajutist kohalikku NAS-i (php -S) ja ainult Pythoni standardteeki.

1.29.0 (kasutaja 24.12.2026: "litsentsi saan ainult mina taastada … sisse ehitatud peab olema"): omaniku reeglid NAS-is.
Kontrollib päris api.php + auth.php vastu: esimene administraator on ainult omanik; omaniku kontot ei muuda keegi teine; ainult omanik
lisab administraatoreid, teeb neile parooli lingi, laeb kontod alla ja taastab need, muudab kirjade, ligipääsu ja uuenduste seadeid
ning paneb NAS-i Windowsi programmi; DSM-i taastelinki ja taasteaadresse ei ole; omanik taastab ligipääsu lingiga oma aadressile või
omaniku võtmega (väljakutse + ECDSA P-256 allkiri); turvalogi; üleminek vanast paigaldusest. Veebikaust on ajutine koopia (api.php ja
auth.php), et repo omanik.pub (päris omaniku võtme avalik pool) kontrolli ei segaks: siin kasutatakse ajutist proovivõtit.
"""
from http.cookiejar import CookieJar
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import HTTPCookieProcessor, Request, build_opener
import base64
import hashlib
import json
import os
import re
import secrets
import shutil
import signal
import socket
import subprocess
import sys
import threading
import time

OWNER = ''   # auth.php OWNER_EMAIL (loetakse failist, et aadress oleks ainult ühes kohas)
PREFIX = 'Lehemeister omaniku kinnitus v1\n'   # sama mis auth.php OWNER_SIGN_PREFIX ja OwnerKey.SignPrefix
BASE = ''
DATA = ''
WEB = ''
PHP = 'php'
MAIL_PORT = 0
results = []


def check(name, ok, detail=''):
    results.append((name, bool(ok), detail))
    if not ok:
        print('FAIL ' + name + '  -> ' + str(detail)[:400])


# ---- ECDSA P-256 ainult standardteegiga (proovivõti; päris omaniku võtme teeb Lehemeister.exe --omanik) ----
P = 0xffffffff00000001000000000000000000000000ffffffffffffffffffffffff
N = 0xffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551
B = 0x5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b
G = (0x6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296, 0x4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5)


def _add(p, q):
    if p is None:
        return q
    if q is None:
        return p
    if p[0] == q[0] and (p[1] + q[1]) % P == 0:
        return None
    if p == q:
        slope = (3 * p[0] * p[0] - 3) * pow(2 * p[1], -1, P) % P
    else:
        slope = (q[1] - p[1]) * pow(q[0] - p[0], -1, P) % P
    x = (slope * slope - p[0] - q[0]) % P
    return x, (slope * (p[0] - x) - p[1]) % P


def _mul(k, point):
    result = None
    while k:
        if k & 1:
            result = _add(result, point)
        point = _add(point, point)
        k >>= 1
    return result


def new_key():
    """Uus proovivõti: salajane arv; avalik pool PEM-ina funktsiooniga public_pem."""
    return secrets.randbelow(N - 1) + 1


def public_pem(key):
    x, y = _mul(key, G)
    der = bytes.fromhex('3059301306072a8648ce3d020106082a8648ce3d030107034200') + b'\x04' + x.to_bytes(32, 'big') + y.to_bytes(32, 'big')
    text = base64.b64encode(der).decode('ascii')
    return '-----BEGIN PUBLIC KEY-----\n' + '\n'.join(text[i:i + 64] for i in range(0, len(text), 64)) + '\n-----END PUBLIC KEY-----\n'


def _der_int(value):
    raw = value.to_bytes((value.bit_length() + 8) // 8 or 1, 'big')
    return b'\x02' + bytes([len(raw)]) + raw


def sign(key, challenge):
    """Väljakutse allkiri nagu Lehemeister.exe --omanik: ECDSA P-256 + SHA-256, DER, base64."""
    digest = int.from_bytes(hashlib.sha256((PREFIX + challenge).encode('utf-8')).digest(), 'big')
    while True:
        k = secrets.randbelow(N - 1) + 1
        r = _mul(k, G)[0] % N
        s = pow(k, -1, N) * (digest + r * key) % N
        if r and s:
            body = _der_int(r) + _der_int(s)
            return base64.b64encode(b'\x30' + bytes([len(body)]) + body).decode('ascii')


def reset(key=None):
    """Tühi andmekaust; omaniku võtme avalik pool veebikausta või ära."""
    for name in os.listdir(DATA):
        path = os.path.join(DATA, name)
        shutil.rmtree(path) if os.path.isdir(path) else os.remove(path)
    pub = os.path.join(WEB, 'omanik.pub')
    if key is None:
        if os.path.exists(pub):
            os.remove(pub)
    else:
        with open(pub, 'w', encoding='ascii', newline='\n') as handle:
            handle.write(public_pem(key))


class Client:
    def __init__(self, remote=False, device=None, name=None):
        self.opener = build_opener(HTTPCookieProcessor(CookieJar()))
        self.remote = remote
        self.device = device
        self.name = name

    def _call(self, action, params, data, post):
        headers = {'Content-Type': 'application/json'}
        if post:
            headers['X-Lehemeister'] = '1'
        if self.remote:
            headers['X-Forwarded-For'] = '203.0.113.9'
        request = Request(BASE + '/api.php?' + urlencode(dict(a=action, **params)), data=data, headers=headers)
        try:
            response = self.opener.open(request, timeout=20)
        except HTTPError as error:
            response = error
        with response:
            text = response.read().decode('utf-8', 'replace')
            try:
                return response.code, json.loads(text)
            except ValueError:
                return response.code, {'raw': text[:300]}

    def get(self, action, **params):
        return self._call(action, params, None, False)

    def post(self, action, body=None, **params):
        return self._call(action, params, json.dumps(body if body is not None else {}).encode('utf-8'), True)

    def raw(self, action, data, **params):
        return self._call(action, params, data, True)

    def login(self, email, password='', name=''):
        body = {'email': email, 'password': password, 'name': name}
        if self.device:
            body['device_id'] = self.device
            body['device_name'] = self.name or 'ARVUTI'
        return self.post('login', body)


def read_data(rel, default=None):
    path = os.path.join(DATA, rel)
    if not os.path.exists(path):
        return default
    with open(path, encoding='utf-8') as handle:
        return json.load(handle)


def write_data(rel, value):
    path = os.path.join(DATA, rel)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8') as handle:
        json.dump(value, handle, ensure_ascii=False)


def audit_text():
    path = os.path.join(DATA, 'auth', 'audit.log')
    if not os.path.exists(path):
        return ''
    with open(path, encoding='utf-8') as handle:
        return handle.read()


class MailSink(threading.Thread):
    """Väga lihtne SMTP vastuvõtja (ilma TLS-ita): jätab kirjad meelde."""

    def __init__(self, port):
        super().__init__(daemon=True)
        self.mails = []
        self.sock = socket.socket()
        self.sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self.sock.bind(('127.0.0.1', port))
        self.sock.listen(5)

    def run(self):
        while True:
            try:
                conn, _ = self.sock.accept()
            except OSError:
                return
            threading.Thread(target=self.serve, args=(conn,), daemon=True).start()

    def serve(self, conn):
        stream = conn.makefile('rwb')

        def say(line):
            stream.write((line + '\r\n').encode())
            stream.flush()
        say('220 sink')
        rcpt, data, in_data = [], [], False
        while True:
            line = stream.readline()
            if not line:
                break
            text = line.decode('utf-8', 'replace').rstrip('\r\n')
            if in_data:
                if text == '.':
                    in_data = False
                    self.mails.append({'to': list(rcpt), 'text': '\n'.join(data)})
                    rcpt, data = [], []
                    say('250 ok')
                else:
                    data.append(text)
                continue
            upper = text.upper()
            if upper.startswith('RCPT TO'):
                rcpt.append(re.sub(r'.*<(.*)>.*', r'\1', text))
                say('250 ok')
            elif upper == 'DATA':
                in_data = True
                say('354 go')
            elif upper == 'QUIT':
                say('221 bye')
                break
            else:
                say('250 sink' if upper.startswith(('EHLO', 'HELO')) else '250 ok')
        conn.close()

    def links(self, to):
        found = []
        for mail in self.mails:
            if to not in mail['to']:
                continue
            tokens = re.findall(r'\?kutse=([a-f0-9]{48})', mail['text'])
            if not tokens:
                try:
                    decoded = base64.b64decode(''.join(mail['text'].split('\n\n', 1)[1].split())).decode('utf-8', 'replace')
                    tokens = re.findall(r'\?kutse=([a-f0-9]{48})', decoded)
                except (IndexError, ValueError):
                    tokens = []
            found.extend(tokens)
        return found


def run_checks():
    PW = 'Parool-12345'
    PW2 = 'TeineParool-9'
    DEV1 = 'a' * 40
    DEV2 = 'b' * 40


    def owner_setup(key=None):
        """Tühi paigaldus -> omanik sisse logitud."""
        reset(key)
        c = Client()
        body = {'email': OWNER, 'name': 'Omanik', 'password': PW}
        if key is not None:
            st, r = c.post('owner_challenge', {'purpose': 'setup'})
            body['challenge'] = r['challenge']
            body['signature'] = sign(key, r['challenge'])
        st, r = c.post('setup', body)
        assert st == 200, (st, r)
        return c


    def add_admin(owner, email='teine@naidis.ee', name='Teine Admin'):
        st, r = owner.post('user_add', {'role': 'admin', 'email': email, 'name': name, 'password': PW2})
        assert st == 200, (st, r)
        c = Client()
        st, r = c.login(email, PW2)
        assert st == 200, (st, r)
        return c


    # ---------------------------------------------------------------- A. tühi paigaldus ilma võtmeta
    reset()
    c = Client()
    st, r = c.get('auth_state')
    check('A1 tühi paigaldus: setup_needed ja omaniku võtit ei ole', st == 200 and r['setup_needed'] and r['owner'] == {'exists': False, 'key': False, 'email': OWNER, 'claim': False}, r.get('owner'))
    st, r = c.post('setup', {'email': 'keegi@naidis.ee', 'name': 'Keegi', 'password': PW})
    check('A2 esimene administraator võõra aadressiga -> 403', st == 403, (st, r))
    st, r = Client(remote=True).post('setup', {'email': OWNER, 'name': 'X', 'password': PW})
    check('A3 setup väljastpoolt kohtvõrku -> 403', st == 403, (st, r))
    st, r = c.post('setup', {'email': OWNER.upper(), 'name': 'Omanik', 'password': PW})
    check('A4 setup omaniku aadressiga -> 200, owner=true, võti väiketähtedega', st == 200 and r['user']['owner'] is True and r['user']['email'] == OWNER, (st, r))
    st, r = c.get('auth_state')
    check('A5 omanik näeb: exists, email', r['owner']['exists'] and r['owner']['email'] == OWNER and r['user']['owner'], r.get('owner'))
    st, r = Client().get('auth_state')
    check('A6 sisselogimata ei näe omaniku aadressi', r['owner'] == {'exists': True, 'key': False, 'email': '', 'claim': False}, r.get('owner'))
    st, r = Client().post('setup', {'email': OWNER, 'name': 'Y', 'password': PW})
    check('A7 teine setup -> 409', st == 409, (st, r))
    st, r = Client().post('owner_challenge', {})
    check('A8 väljakutse ilma võtmeta -> 409', st == 409, (st, r))
    owner = c

    # ---------------------------------------------------------------- B. senised teed
    st, r = owner.post('user_add', {'role': 'user', 'email': 'mari@naidis.ee', 'name': 'Mari Tamm'})
    check('B1 omanik lisab tavakasutaja', st == 200 and r['user']['owner'] is False, (st, r))
    u = Client(device=DEV1, name='KONTOR-02')
    st, r = u.login('mari@naidis.ee', '', 'Mari Tamm')
    check('B2 tavakasutaja logib kohtvõrgust e-posti ja nimega', st == 200, (st, r))
    st, r = Client(remote=True).login('mari@naidis.ee', '', 'Mari Tamm')
    check('B3 väljast ilma lubamata -> 403', st == 403, (st, r))
    st, r = Client(device=DEV2, name='KONTOR-03').login('mari@naidis.ee', '', 'Mari Tamm')
    check('B4 teine arvuti, üks seadmekoht -> 409', st == 409, (st, r))
    st, r = Client().login(OWNER, 'vale')
    check('B5 vale parool -> 401', st == 401, (st, r))
    st, r = Client().login(OWNER, '', 'Omanik')
    check('B6 omanik e-posti ja nimega (ilma paroolita) -> 403', st == 403, (st, r))
    st, r = u.get('users')
    check('B7 tavakasutaja ei näe kasutajate loendit', st == 403, (st, r))
    st, r = u.get('audit')
    check('B8 tavakasutaja ei näe turvalogi', st == 403, (st, r))
    st, r = Client().post('register', {'name': 'Uus Inimene', 'email': 'uus@naidis.ee'})
    check('B9 konto taotlus kohtvõrgust', st == 200, (st, r))
    st, r = Client().post('register', {'name': 'Petis', 'email': OWNER})
    check('B10 konto taotlus omaniku aadressiga -> 409', st == 409, (st, r))

    admin2 = add_admin(owner)
    st, r = admin2.get('requests')
    rid = r['requests'][0]['id']
    st, r = admin2.post('request_approve', {'id': rid})
    check('B11 teine administraator kinnitab taotluse', st == 200, (st, r))

    # ---------------------------------------------------------------- C. omaniku kaitse (teine administraator)
    for field, value in [('name', 'Uus Nimi'), ('role', 'user'), ('active', False), ('new_email', 'muu@naidis.ee'), ('seat_limit', 1)]:
        st, r = admin2.post('user_update', {'email': OWNER, field: value})
        check('C1 teine administraator muudab omaniku kontot (%s) -> 403' % field, st == 403, (st, r))
    st, r = admin2.post('user_delete', {'email': OWNER})
    check('C2 omaniku kustutamine -> 409', st == 409, (st, r))
    st, r = admin2.post('user_features', {'email': OWNER, 'hidden': ['bend'], 'known': ['bend']})
    check('C3 omaniku tööülesanded -> 403', st == 403, (st, r))
    st, r = admin2.post('user_operators', {'email': OWNER, 'operators': ['X']})
    check('C4 omaniku konto töötajad -> 403', st == 403, (st, r))
    st, r = owner.get('users')
    owner_devices = [x for x in r['users'] if x['email'] == OWNER][0]['devices']
    st, r = admin2.post('device_revoke', {'email': OWNER, 'device': owner_devices[0]['id'] if owner_devices else 'c' * 64})
    check('C5 omaniku seadmekoha vabastamine -> 403', st == 403, (st, r))
    st, r = admin2.post('invite', {'email': OWNER, 'send': False})
    check('C6 parooli link omanikule -> 403 (linki ei tule)', st == 403 and 'link' not in r, (st, r))
    st, r = admin2.post('invite', {'email': 'kolmas@naidis.ee', 'role': 'admin', 'name': 'Kolmas', 'send': False})
    check('C7 administraatori kutse -> 403', st == 403 and 'link' not in r, (st, r))
    st, r = admin2.post('user_add', {'role': 'admin', 'email': 'kolmas@naidis.ee', 'name': 'Kolmas', 'password': PW2})
    check('C8 administraatori lisamine -> 403', st == 403, (st, r))
    st, r = owner.post('invite', {'email': 'paroolikas@naidis.ee', 'role': 'user', 'name': 'Parooliga Kasutaja', 'send': False})
    tok = r['link'].split('kutse=')[1]
    st, r = Client().post('accept', {'token': tok, 'password': PW2, 'name': 'Parooliga Kasutaja'})
    check('C9 tavakasutaja kutse ja parooli panemine', st == 200 and r['user']['role'] == 'user', (st, r))
    st, r = admin2.post('user_update', {'email': 'paroolikas@naidis.ee', 'role': 'admin'})
    check('C10 kasutaja tegemine administraatoriks -> 403', st == 403, (st, r))
    st, r = admin2.post('user_update', {'email': 'teine@naidis.ee', 'role': 'user'})
    check('C11 iseenda rolli muutmine -> 403', st == 403, (st, r))
    st, r = admin2.post('user_update', {'email': 'teine@naidis.ee', 'new_email': OWNER})
    check('C12 omaniku aadressi võtmine, kui omanik on olemas -> 409/403', st in (403, 409), (st, r))
    st, r = admin2.get('auth_export')
    check('C13 kontode varukoopia -> 403', st == 403 and 'users' not in r, (st, r))
    st, r = admin2.post('auth_import', {'users': [{'email': 'teine@naidis.ee', 'role': 'admin', 'hash': 'x', 'active': True}]})
    check('C14 kontode taastamine -> 403', st == 403, (st, r))
    st, r = admin2.get('settings')
    check('C15 teine administraator loeb seadeid, owner=false', st == 200 and r['owner'] is False and 'recovery' not in r, (st, r))
    smtp = dict(r['smtp']); smtp.pop('password_set', None); smtp['password'] = ''
    st, r = admin2.post('settings_save', {'smtp': smtp, 'allow_remote': False, 'public_url': '', 'update_folder': '', 'hidden': [], 'known': []})
    check('C16 sama vormi salvestamine ilma muutmata -> 200', st == 200, (st, r))
    st, r = admin2.post('settings_save', {'smtp': dict(smtp, host='kuri.naidis.ee', from_email='x@naidis.ee')})
    check('C17 SMTP muutmine -> 403', st == 403, (st, r))
    st, r = admin2.post('settings_save', {'allow_remote': True})
    check('C18 ligipääs väljast -> 403', st == 403, (st, r))
    st, r = admin2.post('settings_save', {'public_url': 'http://kuri.naidis.ee/'})
    check('C19 avalik aadress -> 403', st == 403, (st, r))
    st, r = admin2.post('settings_save', {'update_folder': '\\\\KURI\\jagatud\\kaust'})
    check('C20 uuenduste kaust -> 403', st == 403, (st, r))
    st, r = admin2.post('settings_save', {'recovery': ['kuri@naidis.ee']})
    check('C21 taasteaadress: eiratakse', st == 200 and 'recovery' not in read_data('auth/settings.json'), (st, r, read_data('auth/settings.json')))
    st, r = admin2.raw('release_put', b'MZ' + b'0' * 100, id='abc', part=0, last=1)
    check('C22 Windowsi programmi üleslaadimine -> 403', st == 403, (st, r))
    st, r = admin2.post('release_folder_set', {'folder': ''})
    check('C23 programmifailide kaust -> 403', st == 403, (st, r))
    st, r = admin2.post('release_delete', {})
    check('C24 programmi kustutamine -> 403', st == 403, (st, r))
    st, r = admin2.get('audit')
    check('C25 turvalogi -> 403', st == 403 and 'rows' not in r, (st, r))

    # teine administraator: mida ta tohib
    st, r = admin2.post('user_add', {'role': 'user', 'email': 'peeter@naidis.ee', 'name': 'Peeter Kask'})
    check('C26 lisab tavakasutaja', st == 200, (st, r))
    st, r = admin2.post('user_update', {'email': 'peeter@naidis.ee', 'name': 'Peeter K', 'seat_limit': 2, 'active': False})
    check('C27 muudab tavakasutajat', st == 200 and r['user']['active'] is False, (st, r))
    st, r = admin2.post('invite', {'email': 'paroolikas@naidis.ee', 'send': False})
    check('C28 parooli link tavakasutajale', st == 200 and 'kutse=' in r.get('link', ''), (st, r))
    st, r = admin2.post('user_delete', {'email': 'peeter@naidis.ee'})
    check('C29 kustutab tavakasutaja', st == 200, (st, r))
    st, r = admin2.post('user_update', {'email': 'teine@naidis.ee', 'name': 'Teine A.'})
    check('C30 muudab oma nime', st == 200 and r['user']['name'] == 'Teine A.', (st, r))
    st, r = admin2.post('settings_save', {'hidden': ['laser'], 'known': ['sort', 'laser', 'clean', 'measure', 'sketch', 'bend', 'calc', 'service', 'chat']})
    check('C31 peidab tööülesande kõigilt', st == 200 and read_data('auth/settings.json')['hidden'] == ['laser'], (st, r))
    st, r = owner.get('users')
    users_before = {x['email']: x for x in r['users']}
    st, r = admin2.post('group_save', {'name': 'Proovirühm', 'features': ['bend', 'chat'], 'known': ['sort', 'laser', 'clean', 'measure', 'sketch', 'bend', 'calc', 'service', 'chat'],
                                       'members': [OWNER, 'mari@naidis.ee'], 'apply': 'all'})
    st2, r2 = owner.get('users')
    users_after = {x['email']: x for x in r2['users']}
    check('C32 rühma kaudu omanikku ei muudeta, kasutajat muudetakse', st == 200 and users_after[OWNER]['team'] == users_before[OWNER]['team'] and users_after[OWNER]['hidden'] == users_before[OWNER]['hidden']
          and users_after['mari@naidis.ee']['team'] == r['key'], (st, r, users_after[OWNER], users_after['mari@naidis.ee']))
    st, r = u.get('auth_state')
    st2, r2 = admin2.get('users')
    mari_devices = [x for x in r2['users'] if x['email'] == 'mari@naidis.ee'][0]['devices']
    st, r = admin2.post('device_revoke', {'email': 'mari@naidis.ee', 'device': mari_devices[0]['id']})
    check('C33 vabastab tavakasutaja seadmekoha', st == 200, (st, r))

    # 1.38.0: üks lahter halduse tabelis ("mida keegi näeb"). Haldus ei tunne tööülesannet "service": võrreldakse ainult tuntuid.
    page = ['sort', 'laser', 'clean', 'measure', 'sketch', 'bend', 'chat', 'calc']
    def group_of(key):
        return [g for g in owner.get('auth_state')[1]['groups'] if g['key'] == key][0]
    def person(email):
        return [x for x in owner.get('users')[1]['users'] if x['email'] == email][0]
    basic = [g for g in owner.get('auth_state')[1]['groups'] if 'service' not in g['features']][0]
    admin2.post('user_update', {'email': 'mari@naidis.ee', 'team': basic['key']})
    admin2.post('user_features', {'email': 'mari@naidis.ee', 'hidden': [f for f in page if f not in basic['features']], 'known': page})
    off = [f for f in page if f not in basic['features']][0]
    st, r = admin2.post('group_save', {'key': basic['key'], 'feature': off, 'on': True, 'known': page})
    check('C34 rühma tööülesanne sisse: ka valikust rühma tõstetud liige näeb seda', st == 200 and r['kept'] == 0 and off in group_of(basic['key'])['features']
          and off not in person('mari@naidis.ee')['hidden'] and group_of(basic['key'])['name'] == basic['name'], (st, r, person('mari@naidis.ee')))
    st, r = admin2.post('group_save', {'key': basic['key'], 'name': 'Uus nimi', 'one': '', 'color': '#123456', 'known': page})
    check('C35 nime muutmine ilma tööülesannete ja liikmeteta: need jäävad', st == 200 and group_of(basic['key'])['name'] == 'Uus nimi' and off in group_of(basic['key'])['features']
          and person('mari@naidis.ee')['team'] == basic['key'], (st, r))
    st, r = admin2.post('user_features', {'email': 'mari@naidis.ee', 'hidden': ['sort', 'chat'], 'known': page})
    st, r = admin2.post('group_save', {'key': basic['key'], 'feature': off, 'on': False, 'known': page})
    check('C36 eraldi valitud tööülesannetega liige jääb samaks ja seda öeldakse', st == 200 and r['kept'] == 1 and off not in person('mari@naidis.ee')['hidden'], (st, r, person('mari@naidis.ee')))
    st, r = admin2.post('group_save', {'key': 'puudub', 'feature': 'bend', 'on': True, 'known': page})
    check('C37 kustutatud rühma lahter: selge viga', st == 404, (st, r))
    st, r = admin2.post('group_save', {'key': basic['key'], 'feature': 'muu', 'on': True, 'known': page})
    check('C38 tundmatu tööülesanne: viga', st == 400, (st, r))
    for one in group_of(basic['key'])['features']:
        st, r = admin2.post('group_save', {'key': basic['key'], 'feature': one, 'on': False, 'known': page})
    left = [f for f in group_of(basic['key'])['features'] if f in page and f != 'laser']
    check('C39 viimane nähtav tööülesanne ei lähe välja', st == 400 and len(left) == 1, (st, r, left))
    owner.post('user_update', {'email': OWNER, 'team': basic['key']})
    st, r = admin2.post('group_save', {'key': basic['key'], 'feature': 'measure' if 'measure' not in left else 'bend', 'on': True, 'known': page})
    check('C40 teine administraator: omaniku konto jääb muutmata ja seda öeldakse', st == 200 and r['locked'] == 1 and person(OWNER)['hidden'] == [], (st, r, person(OWNER)))
    owner.post('user_update', {'email': OWNER, 'team': ''})
    # Rühma tõstmine võtab tööülesanded serveri rühmast, mitte veebilehe vanast koopiast.
    other = [g for g in owner.get('auth_state')[1]['groups'] if g['key'] != basic['key']][0]
    st, r = admin2.post('user_update', {'email': 'mari@naidis.ee', 'team': other['key'], 'follow_team': True})
    everything = page + ['service']
    check('C41 rühma tõstmine: tööülesanded nagu rühmal', st == 200 and sorted(person('mari@naidis.ee')['hidden']) == sorted(f for f in everything if f not in other['features']), (st, r, other))
    st, r = admin2.post('user_update', {'email': 'mari@naidis.ee', 'team': 'puudub', 'follow_team': True})
    check('C42 kustutatud rühma ei tõsteta, vana rühm jääb', st == 404 and person('mari@naidis.ee')['team'] == other['key'], (st, r))
    st, r = admin2.post('user_add', {'name': 'Uno Uus', 'email': 'uno@naidis.ee', 'team': other['key'], 'follow_team': True})
    check('C43 uus inimene kohe rühma tööülesannetega', st == 200 and sorted(person('uno@naidis.ee')['hidden']) == sorted(person('mari@naidis.ee')['hidden']), (st, r))
    admin2.post('user_delete', {'email': 'uno@naidis.ee'})

    # ---------------------------------------------------------------- D. omanik tohib
    st, r = owner.post('invite', {'email': 'teine@naidis.ee', 'send': False})
    check('D1 omanik teeb administraatorile parooli lingi', st == 200 and r['kind'] == 'reset', (st, r))
    tok = r['link'].split('kutse=')[1]
    st, r = Client().get('invite_info', t=tok)
    check('D2 omaniku tehtud link kehtib', st == 200 and r['email'] == 'teine@naidis.ee', (st, r))
    st, r = Client().post('accept', {'token': tok, 'password': 'Kolmas-Parool-1'})
    check('D3 administraator paneb lingiga uue parooli', st == 200, (st, r))
    admin2 = Client(); st, r = admin2.login('teine@naidis.ee', 'Kolmas-Parool-1')
    check('D4 ja logib sellega sisse', st == 200, (st, r))
    st, r = owner.post('user_update', {'email': 'paroolikas@naidis.ee', 'role': 'admin'})
    check('D5 omanik teeb kasutaja administraatoriks', st == 200 and r['user']['role'] == 'admin', (st, r))
    st, r = owner.post('user_update', {'email': 'paroolikas@naidis.ee', 'role': 'user'})
    check('D6 ja võtab õiguse ära', st == 200 and r['user']['role'] == 'user', (st, r))
    st, r = owner.post('user_update', {'email': OWNER, 'name': 'Jüri'})
    check('D7 omanik muudab oma nime', st == 200 and r['user']['name'] == 'Jüri', (st, r))
    for body, label in [({'role': 'user'}, 'roll'), ({'active': False}, 'aktiivne'), ({'new_email': 'muu@naidis.ee'}, 'e-post')]:
        st, r = owner.post('user_update', dict(email=OWNER, **body))
        check('D8 omanik ei saa oma kontot rikkuda (%s) -> 400' % label, st == 400, (st, r))
    st, r = owner.post('user_delete', {'email': OWNER})
    check('D9 omanik ei saa end kustutada', st == 409, (st, r))
    st, r = owner.post('settings_save', {'allow_remote': True, 'public_url': BASE + '/', 'smtp': {'host': '127.0.0.1', 'port': MAIL_PORT, 'security': 'none', 'user': '', 'password': '', 'from_email': 'lehemeister@naidis.ee', 'from_name': 'Lehemeister'}})
    check('D10 omanik muudab kirjade ja ligipääsu seadeid', st == 200, (st, r))
    st, r = owner.get('auth_export')
    check('D11 omanik laeb kontod alla', st == 200 and any(x['email'] == OWNER and x['hash'] for x in r['users']), st)
    backup = r
    st, r = owner.post('auth_import', {'users': [x for x in backup['users'] if x['email'] != OWNER], 'settings': backup['settings']})
    check('D12 taastamine ilma omaniku kontota -> 400', st == 400, (st, r))
    dup = [dict(x) for x in backup['users']] + [{'email': OWNER, 'name': 'Teisik', 'role': 'user', 'hash': '', 'active': True}]
    st, r = owner.post('auth_import', {'users': dup, 'settings': backup['settings']})
    check('D13 taastamine kahe omaniku aadressiga -> 400', st == 400, (st, r))
    st, r = owner.post('auth_import', {'users': backup['users'], 'invites': backup['invites'], 'settings': dict(backup['settings'], recovery=['kuri@naidis.ee']), 'requests': backup['requests']})
    check('D14 taastamine õige varukoopiaga', st == 200 and 'recovery' not in read_data('auth/settings.json') and read_data('auth/settings.json').get('owner_split') is True, (st, r))
    st, r = owner.post('device_revoke', {'email': 'teine@naidis.ee', 'device': 'c' * 64})
    check('D15 omanik vabastab administraatori seadmekoha', st == 200, (st, r))
    st, r = owner.raw('release_put', b'ei ole exe', id='abc', part=0, last=1)
    check('D16 omanik jõuab üleslaadimiseni (vale fail -> 400, mitte 403)', st == 400, (st, r))
    st, r = owner.get('audit')
    texts = [x['text'] for x in r.get('rows', [])]
    check('D17 omanik loeb turvalogi', st == 200 and len(texts) > 20, (st, len(texts)))
    for needle in ['Omaniku konto loodud', 'Administraator logis sisse', 'Keelatud: konto muutmine', 'Keelatud: administraatori kutse', 'Keelatud: kontode varukoopia allalaadimine',
                   'Keelatud: kirjade, ligipääsu või uuenduste seadete muutmine', 'Keelatud: Windowsi programmi üleslaadimine', 'Keelatud: turvalogi lugemine', 'Kasutaja lisatud: peeter@naidis.ee',
                   'Konto muudetud: peeter@naidis.ee', 'Konto kustutatud: peeter@naidis.ee', 'Seadmekoht vabastatud: mari@naidis.ee', 'Parooli link tehtud: teine@naidis.ee (administraator)',
                   'Uus parool pandud lingiga (administraator)', 'Seaded muudetud: kirjade saatmine, ligipääs väljast lubatud, avalik aadress', 'Kontode varukoopia alla laaditud',
                   'Kontod taastatud varukoopiast', 'Konto taotlus kinnitatud', 'Rühm lisatud: Proovirühm', 'Seaded muudetud: tööülesanded kõigile']:
        check('D18 turvalogis: ' + needle, any(needle in t for t in texts), [t for t in texts][:3])
    row = [x for x in r['rows'] if 'Keelatud: konto muutmine' in x['text']][0]
    check('D19 logireal on tegija, aeg ja aadress', row['who'] == 'teine@naidis.ee' and row['ip'] == '127.0.0.1' and abs(row['t'] - time.time()) < 300, row)
    check('D20 logi uuemad eespool', r['rows'][0]['t'] >= r['rows'][-1]['t'], (r['rows'][0], r['rows'][-1]))

    # ---------------------------------------------------------------- E. vana administraatori link (enne uuendust tehtud)
    inv = read_data('auth/invites.json')['invites']
    tok_bad = secrets.token_hex(24)
    inv.append({'hash': hashlib.sha256(tok_bad.encode()).hexdigest(), 'email': OWNER, 'name': '', 'role': 'admin', 'kind': 'reset', 'created': int(time.time()), 'expires': int(time.time()) + 3600, 'by': 'teine@naidis.ee'})
    tok_bad2 = secrets.token_hex(24)
    inv.append({'hash': hashlib.sha256(tok_bad2.encode()).hexdigest(), 'email': 'uusadmin@naidis.ee', 'name': '', 'role': 'admin', 'kind': 'invite', 'created': int(time.time()), 'expires': int(time.time()) + 3600, 'by': 'teine@naidis.ee'})
    write_data('auth/invites.json', {'invites': inv})
    st, r = Client().get('invite_info', t=tok_bad)
    check('E1 teise administraatori tehtud omaniku link: info -> 404', st == 404, (st, r))
    st, r = Client().post('accept', {'token': tok_bad, 'password': 'Kuri-Parool-1'})
    check('E2 ja vastuvõtmine -> 404', st == 404, (st, r))
    st, r = Client().post('accept', {'token': tok_bad2, 'password': 'Kuri-Parool-1', 'name': 'Kuri'})
    check('E3 teise administraatori tehtud administraatori kutse -> 404', st == 404, (st, r))
    st, r = Client().login(OWNER, 'Kuri-Parool-1')
    check('E4 omaniku parool jäi samaks', st == 401, (st, r))
    st, r = Client().login(OWNER, PW)
    check('E5 omanik logib oma parooliga', st == 200, (st, r))

    # ---------------------------------------------------------------- F. unustatud parool: link ainult konto enda aadressile
    sink = MailSink(MAIL_PORT); sink.start()
    st, r = Client().post('forgot', {'email': OWNER})
    time.sleep(0.5)
    check('F1 unustatud parool: vastus ei reeda', st == 200 and r == {'ok': True, 'mail': True}, (st, r))
    links = sink.links(OWNER)
    check('F2 link läks omaniku aadressile ja ainult sinna', len(links) == 1 and all(m['to'] == [OWNER] for m in sink.mails), [m['to'] for m in sink.mails])
    st, r = Client().post('accept', {'token': links[0], 'password': 'Uus-Omaniku-Parool-1'})
    check('F3 omanik paneb lingiga uue parooli', st == 200 and r['user']['owner'], (st, r))
    st, r = owner.get('auth_state')
    check('F4 vana seanss lõppes', r['user'] is None, r.get('user'))
    owner = Client(); st, r = owner.login(OWNER, 'Uus-Omaniku-Parool-1')
    check('F5 omanik logib uue parooliga', st == 200, (st, r))
    n = len(sink.mails)
    st, r = Client().post('forgot', {'email': 'teine@naidis.ee'})
    time.sleep(0.5)
    check('F6 administraatori link läheb ainult talle endale', len(sink.mails) == n + 1 and sink.mails[-1]['to'] == ['teine@naidis.ee'], [m['to'] for m in sink.mails[n:]])

    # ---------------------------------------------------------------- G. omaniku võti
    key = new_key()
    owner = owner_setup(key)
    st, r = owner.get('auth_state')
    check('G1 võtmega paigaldus: esimene käivitus allkirjaga', r['user']['owner'] and r['owner']['key'] is True, r.get('owner'))
    reset(key)
    st, r = Client().post('setup', {'email': OWNER, 'name': 'X', 'password': PW})
    check('G2 võtmega paigaldus: setup ilma allkirjata -> 403', st == 403, (st, r))
    c = Client(); st, r = c.post('owner_challenge', {'purpose': 'setup'})
    st, r = c.post('setup', {'email': OWNER, 'name': 'X', 'password': PW, 'challenge': r['challenge'], 'signature': sign(new_key(), r['challenge'])})
    check('G3 setup võõra võtme allkirjaga -> 403', st == 403, (st, r))
    st, r = c.post('owner_challenge', {'purpose': 'recover'})
    st, r = c.post('setup', {'email': OWNER, 'name': 'X', 'password': PW, 'challenge': r['challenge'], 'signature': sign(key, r['challenge'])})
    check('G4 taastamise väljakutse ei kõlba esimeseks käivituseks -> 403', st == 403, (st, r))

    owner = owner_setup(key)
    admin2 = add_admin(owner)
    st, r = Client().post('owner_challenge', {})
    ch = r.get('challenge', '')
    check('G5 väljakutse sisselogimata: 40 märki, 15 minutit', st == 200 and len(ch) == 40 and r['minutes'] == 15, (st, r))
    stored = read_data('auth/omaniku-kinnitus.json')
    check('G6 NAS hoiab ainult väljakutse räsi', ch not in json.dumps(stored) and stored['hash'] == hashlib.sha256(ch.encode()).hexdigest(), stored)
    st, r = Client().post('owner_recover', {'challenge': ch, 'signature': sign(new_key(), ch), 'password': 'Taastatud-1234'})
    check('G7 taastamine võõra võtmega -> 403', st == 403, (st, r))
    st, r = Client().post('owner_recover', {'challenge': ch, 'signature': sign(key, ch), 'password': 'Taastatud-1234'})
    check('G8 sama väljakutse teist korda (pärast valet allkirja) -> 403', st == 403, (st, r))
    st, r = Client().post('owner_challenge', {}); ch = r['challenge']
    pretty = ' '.join(ch[i:i + 4].upper() for i in range(0, 40, 4))
    rec = Client()
    st, r = rec.post('owner_recover', {'challenge': pretty, 'signature': sign(key, ch), 'password': 'Taastatud-1234'})
    check('G9 taastamine omaniku võtmega (väljakutse tühikute ja suurtähtedega)', st == 200 and r['user']['owner'], (st, r))
    st, r = owner.get('auth_state')
    check('G10 vanad omaniku seansid lõppesid', r['user'] is None, r.get('user'))
    st, r = rec.get('users')
    check('G11 taastaja on sisse logitud omanikuna', st == 200, st)
    st, r = Client().login(OWNER, PW)
    check('G12 vana parool ei kehti', st == 401, (st, r))
    st, r = Client().post('owner_recover', {'challenge': ch, 'signature': sign(key, ch), 'password': 'Veel-Uks-1234'})
    check('G13 kasutatud väljakutse uuesti -> 403', st == 403, (st, r))
    st, r = Client().post('owner_challenge', {}); ch = r['challenge']
    stored = read_data('auth/omaniku-kinnitus.json'); stored['expires'] = int(time.time()) - 1; write_data('auth/omaniku-kinnitus.json', stored)
    st, r = Client().post('owner_recover', {'challenge': ch, 'signature': sign(key, ch), 'password': 'Veel-Uks-1234'})
    check('G14 aegunud väljakutse -> 403', st == 403, (st, r))
    st, r = Client().post('owner_challenge', {}); ch = r['challenge']
    st, r = Client().post('owner_recover', {'challenge': ch, 'signature': sign(key, ch), 'password': 'lühike'})
    check('G15 liiga lühike parool -> 400, väljakutse jääb alles', st == 400 and read_data('auth/omaniku-kinnitus.json') is not None, (st, r))
    st, r = Client().post('owner_recover', {'challenge': ch, 'signature': sign(key, 'x' * 40), 'password': 'Veel-Uks-1234'})
    check('G16 teise teksti allkiri -> 403', st == 403, (st, r))
    text = audit_text()
    check('G17 turvalogis: taastamine ja vale allkiri', 'Omaniku ligipääs taastatud omaniku võtmega' in text and 'Omaniku võtme allkiri ei sobinud' in text, text[-400:])
    # omaniku kontot ei ole (kustutatud käsitsi failist): taastamine loob selle
    users = read_data('auth/users.json'); users['users'] = [x for x in users['users'] if x['email'] != OWNER]; write_data('auth/users.json', users)
    shutil.rmtree(os.path.join(DATA, 'auth', 'attempts'), ignore_errors=True)
    st, r = Client().post('owner_challenge', {}); ch = r['challenge']
    st, r = Client().post('owner_recover', {'challenge': ch, 'signature': sign(key, ch), 'password': 'Loodud-Uuesti-1', 'name': 'Jüri'})
    check('G18 omaniku konto puudub: taastamine loob selle', st == 200 and r['user']['owner'] and r['user']['name'] == 'Jüri', (st, r))
    shutil.rmtree(os.path.join(DATA, 'auth', 'attempts'), ignore_errors=True)
    codes = [Client().post('owner_challenge', {})[0] for _ in range(10)]
    check('G19 väljakutsete piir: 8 korda 15 minutis', codes[:8] == [200] * 8 and codes[8:] == [429, 429], codes)

    # ---------------------------------------------------------------- H. vana paigaldus: administraator teise aadressiga
    reset()
    os.makedirs(os.path.join(DATA, 'auth'))
    hash_old = subprocess.run([PHP, '-r', 'echo password_hash("%s", PASSWORD_DEFAULT);' % PW], capture_output=True, text=True).stdout
    write_data('auth/users.json', {'users': [
        {'email': 'vana.admin@naidis.ee', 'name': 'Vana Admin', 'role': 'admin', 'active': True, 'hash': hash_old, 'created': 1, 'last_login': 1},
        {'email': 'Mari Tamm', 'name': 'Mari Tamm', 'contact': 'mari@naidis.ee', 'role': 'user', 'active': True, 'hash': '', 'created': 1, 'last_login': 0}]})
    write_data('auth/settings.json', {'smtp': {'host': '127.0.0.1', 'port': MAIL_PORT, 'security': 'none', 'user': '', 'password': '', 'from_email': 'lehemeister@naidis.ee', 'from_name': 'Lehemeister'},
                                      'allow_remote': False, 'public_url': BASE + '/', 'recovery': ['kuri@naidis.ee'],
                                      'measure_split': True, 'service_split': True, 'chat_split': True, 'order_split': True, 'sketch_split': True})
    write_data('auth/dsm-taaste.json', {'hash': 'x' * 64, 'expires': int(time.time()) + 1000, 'by': 'admin'})
    tok_old = secrets.token_hex(24)
    write_data('auth/invites.json', {'invites': [
        {'hash': hashlib.sha256(tok_old.encode()).hexdigest(), 'email': 'vana.admin@naidis.ee', 'name': '', 'role': 'admin', 'kind': 'reset', 'created': int(time.time()), 'expires': int(time.time()) + 3600, 'by': 'keegi.teine@naidis.ee'},
        {'hash': 'y' * 64, 'email': 'tava@naidis.ee', 'name': 'Tava', 'role': 'user', 'kind': 'invite', 'created': int(time.time()), 'expires': int(time.time()) + 3600, 'by': 'vana.admin@naidis.ee'}]})
    old = Client(); st, r = old.login('vana.admin@naidis.ee', PW)
    check('H1 vana administraator logib pärast uuendust sisse', st == 200 and r['user']['owner'] is False, (st, r))
    settings = read_data('auth/settings.json')
    check('H2 üleminek: taasteaadressid ja DSM-i link kadusid, märge tehtud', 'recovery' not in settings and settings.get('owner_split') is True and not os.path.exists(os.path.join(DATA, 'auth', 'dsm-taaste.json')), settings)
    left = read_data('auth/invites.json')['invites']
    check('H3 üleminek: võõras administraatori link kustutati, tavakasutaja kutse jäi', [x['email'] for x in left] == ['tava@naidis.ee'], left)
    st, r = old.get('auth_state')
    check('H4 ainus administraator võib omaniku aadressi võtta (claim)', r['owner'] == {'exists': False, 'key': False, 'email': OWNER, 'claim': True}, r.get('owner'))
    st, r = old.get('auth_export')
    check('H5 enne ei ole ta omanik: varukoopia -> 403', st == 403, (st, r))
    st, r = old.post('user_update', {'email': 'Mari Tamm', 'new_email': OWNER})
    check('H6 omaniku aadressi ei saa panna teisele kontole -> 403', st == 403, (st, r))
    st, r = old.post('user_update', {'email': 'vana.admin@naidis.ee', 'new_email': OWNER})
    check('H7 ainus administraator muudab oma aadressi omaniku omaks', st == 200 and r['user']['owner'] and r['user']['email'] == OWNER, (st, r))
    st, r = old.get('auth_export')
    check('H8 ja on kohe omanik (seanss jätkub)', st == 200, (st, r))
    st, r = Client().login(OWNER, PW)
    check('H9 edaspidi logib sisse omaniku aadressiga', st == 200, (st, r))
    st, r = Client().login('vana.admin@naidis.ee', PW)
    check('H10 vana aadress enam ei kehti', st == 401, (st, r))

    # kaks administraatorit, omanikku ei ole: aadressi võtta ei saa; omanik tuleb lingiga oma aadressile
    reset()
    os.makedirs(os.path.join(DATA, 'auth'))
    write_data('auth/users.json', {'users': [
        {'email': 'a1@naidis.ee', 'name': 'A Üks', 'role': 'admin', 'active': True, 'hash': hash_old, 'created': 1, 'last_login': 1},
        {'email': 'a2@naidis.ee', 'name': 'A Kaks', 'role': 'admin', 'active': True, 'hash': hash_old, 'created': 1, 'last_login': 1}]})
    write_data('auth/settings.json', {'smtp': {'host': '127.0.0.1', 'port': MAIL_PORT, 'security': 'none', 'user': '', 'password': '', 'from_email': 'lehemeister@naidis.ee', 'from_name': 'Lehemeister'},
                                      'allow_remote': False, 'public_url': BASE + '/'})
    a1 = Client(); a1.login('a1@naidis.ee', PW)
    st, r = a1.get('auth_state')
    check('H11 kaks administraatorit: claim=false', r['owner']['claim'] is False, r.get('owner'))
    st, r = a1.post('user_update', {'email': 'a1@naidis.ee', 'new_email': OWNER})
    check('H12 kaks administraatorit: omaniku aadressi võtmine -> 403', st == 403, (st, r))
    st, r = a1.post('user_add', {'role': 'admin', 'email': 'a3@naidis.ee', 'name': 'A Kolm', 'password': PW2})
    check('H13 ilma omanikuta ei lisa keegi administraatorit', st == 403, (st, r))
    st, r = a1.post('user_add', {'role': 'user', 'email': OWNER, 'name': 'Petis'})
    check('H14 omaniku aadressiga kasutajat ei saa lisada', st == 409, (st, r))
    st, r = a1.post('invite', {'email': OWNER, 'role': 'admin', 'send': False})
    check('H15 omaniku aadressile kutset teha ei saa', st == 403, (st, r))
    n = len(sink.mails)
    st, r = Client().post('forgot', {'email': OWNER})
    time.sleep(0.5)
    links = sink.links(OWNER)
    check('H16 omaniku konto puudub: link läheb omaniku aadressile', st == 200 and len(sink.mails) == n + 1 and sink.mails[-1]['to'] == [OWNER], [m['to'] for m in sink.mails[n:]])
    st, r = Client().post('accept', {'token': links[-1], 'password': 'Omaniku-Parool-77', 'name': 'Jüri'})
    check('H17 omanik loob lingiga oma konto', st == 200 and r['user']['owner'] and r['user']['role'] == 'admin', (st, r))
    st, r = a1.post('user_update', {'email': OWNER, 'active': False})
    check('H18 ja teised administraatorid seda enam muuta ei saa', st == 403, (st, r))

    # ---------------------------------------------------------------- K. lukk ja logi
    owner = owner_setup()
    for i in range(9):
        st, r = Client().login(OWNER, 'vale-%d' % i)
    check('K1 9. vale parool -> 429', st == 429, (st, r))
    text = audit_text()
    check('K2 turvalogis üks rida luku kohta', text.count('8 valet parooli kontole ' + OWNER) == 1, text[-300:])
    st, r = Client().login(OWNER, PW)
    check('K3 lukus kontole õige parool -> 429', st == 429, (st, r))
    check('K4 turvalogis iga vale parool administraatori kontole (8 rida), tühja parooli ei loeta', text.count('Vale parool administraatori kontole ' + OWNER) == 8, text[-300:])

    owner = owner_setup()
    st, r = Client().login(OWNER, '')
    st, r = Client(device='ab' * 16, name='KONTOR-PC').login(OWNER, PW)
    st2, r2 = Client().post('login', {'email': OWNER, 'password': PW, 'device_name': 'Brauser'})
    text = audit_text()
    check('K5 logi eristab Windowsi programmi (seadme tunnus) ja brauserit; tühi parool ei ole vale parool', st == 200 and st2 == 200
          and 'Administraator logis sisse (Windowsi programm, KONTOR-PC)' in text and 'Administraator logis sisse (brauser)' in text
          and 'Vale parool administraatori kontole' not in text, text[-400:])

    # ---------------------------------------------------------------- P. ühekordne kood uues arvutis (1.32.0)
    owner = owner_setup()
    owner.post('user_add', {'role': 'user', 'email': 'mari@naidis.ee', 'name': 'Mari Tamm', 'seat_limit': 5})
    owner.post('user_update', {'email': 'mari@naidis.ee', 'seat_limit': 5})
    old = Client(device='ab' * 16, name='VANA-PC'); st, r = old.login('mari@naidis.ee', '', 'Mari Tamm')
    check('P1 kood väljas: sisse nagu enne', st == 200, (st, r))
    st, r = owner.post('settings_save', {'login_pin': True})
    check('P2 ilma kirjade seadeteta sisse lülitada ei saa', st == 400, (st, r))
    smtp = {'host': '127.0.0.1', 'port': MAIL_PORT, 'security': 'none', 'user': '', 'password': '', 'from_email': 'lehemeister@naidis.ee', 'from_name': 'Lehemeister'}
    st, r = owner.post('settings_save', {'login_pin': True, 'smtp': smtp})
    check('P3 omanik lülitab sisse', st == 200 and owner.get('settings')[1]['login_pin'] is True, (st, r))
    st, r = Client(device='ab' * 16, name='VANA-PC').login('mari@naidis.ee', '', 'Mari Tamm')
    check('P4 tuntud arvuti koodi ei küsi', st == 200, (st, r))
    n = len(sink.mails)
    new = Client(device='cd' * 16, name='UUS-PC')
    st, r = new.post('login', {'email': 'mari@naidis.ee', 'name': 'Mari Tamm', 'device_id': 'cd' * 16, 'device_name': 'UUS-PC', 'auto': True})
    time.sleep(.3)
    check('P5 automaatne katse kirja ei saada', st == 428 and len(sink.mails) == n, (st, r))
    st, r = new.login('mari@naidis.ee', '', 'Mari Tamm'); time.sleep(.5)
    check('P6 uus arvuti: kood e-postile, seanssi ei ole', st == 428 and len(sink.mails) == n + 1 and sink.mails[-1]['to'] == ['mari@naidis.ee'] and new.get('auth_state')[1]['user'] is None, (st, r))
    text = sink.mails[-1]['text']
    try:
        text += base64.b64decode(''.join(text.split('\n\n', 1)[1].split())).decode('utf-8', 'replace')
    except (IndexError, ValueError):
        pass
    code = re.search(r'Kood: (\d{6})', text).group(1)
    check('P7 koodi ei ole vastuses ega failis', code not in str(r) and code not in json.dumps(read_data('auth/pins.json')), r)
    st, r = new.login('mari@naidis.ee', '', 'Mari Tamm'); time.sleep(.3)
    check('P8 minuti jooksul uut kirja ei saadeta', st == 428 and len(sink.mails) == n + 1, (st, r))
    pin = lambda c, d, value: c.post('login', {'email': 'mari@naidis.ee', 'name': 'Mari Tamm', 'device_id': d, 'device_name': 'UUS-PC', 'pin': value})
    st, r = pin(new, 'cd' * 16, '000000' if code != '000000' else '111111')
    check('P9 vale kood', st == 428, (st, r))
    st, r = pin(Client(), 'ef' * 16, code)
    check('P10 kood kehtib ainult küsinud arvutis', st == 428, (st, r))
    st, r = pin(new, 'cd' * 16, code[:3] + ' ' + code[3:])
    check('P11 õige kood', st == 200, (st, r))
    new.post('logout')
    st, r = Client(device='cd' * 16, name='UUS-PC').login('mari@naidis.ee', '', 'Mari Tamm')
    check('P12 kinnitatud arvuti jääb meelde', st == 200, (st, r))
    st, r = pin(Client(), 'ef' * 16, code)
    check('P13 kasutatud kood ei kehti', st == 428, (st, r))
    st, r = new.post('user_pin', {'email': 'mari@naidis.ee'})
    check('P14 koodi annab ainult administraator', st in (401, 403), (st, r))
    st, r = owner.post('user_pin', {'email': 'mari@naidis.ee'})
    st2, r2 = pin(Client(), 'ef' * 16, r.get('pin', ''))
    check('P15 administraatori kood', st == 200 and st2 == 200, (r, st2, r2))
    users = owner.get('users')[1]['users']
    check('P16 usaldatud arvuteid ega räsi välja ei anta', 'trusted' not in json.dumps(users), users)
    device = hashlib.sha256(('cd' * 16).encode()).hexdigest()
    st, r = owner.post('device_revoke', {'email': 'mari@naidis.ee', 'device': device})
    st2, r2 = Client(device='cd' * 16, name='TEINE').login('mari@naidis.ee', '', 'Mari Tamm')
    check('P17 vabastatud arvuti küsib jälle koodi', st == 200 and st2 == 428, (st, r, st2, r2))
    bad = [pin(Client(), '12' * 16, '%06d' % i)[0] for i in range(9)]
    check('P18 äraarvamine lukustub', bad[-1] == 429, bad)
    check('P19 omanik logib parooliga nagu enne', Client(remote=False).login(OWNER, PW)[0] in (200, 429))


def free_port():
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        return sock.getsockname()[1]


if __name__ == '__main__':
    PHP = sys.argv[1] if len(sys.argv) > 1 else 'php'
    source = Path(__file__).resolve().parents[1] / 'DxfSorter.Web' / 'wwwroot'
    with TemporaryDirectory() as web_folder, TemporaryDirectory() as data_folder:
        for name in ('api.php', 'auth.php', 'varu.php'):
            shutil.copy(source / name, Path(web_folder) / name)
        OWNER = re.search(r"const OWNER_EMAIL = '([^']+)';", (source / 'auth.php').read_text(encoding='utf-8')).group(1)
        WEB, DATA = web_folder, data_folder
        port, MAIL_PORT = free_port(), free_port()
        BASE = 'http://127.0.0.1:%d' % port
        env = dict(os.environ, LEHEMEISTER_DATA=data_folder)
        if os.name == 'posix':
            env['PHP_CLI_SERVER_WORKERS'] = '4'
        server = subprocess.Popen([PHP, '-S', '127.0.0.1:%d' % port, '-t', web_folder], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                  start_new_session=os.name == 'posix')
        try:
            for attempt in range(50):
                try:
                    if Client().get('ping')[0] == 200:
                        break
                except URLError:
                    pass
                if server.poll() is not None or attempt == 49:
                    raise SystemExit('PHP server ei käivitunud: ' + PHP)
                time.sleep(.1)
            run_checks()
        finally:
            if server.poll() is None:
                if os.name == 'posix':
                    os.killpg(server.pid, signal.SIGTERM)
                else:
                    server.terminate()
            server.wait(timeout=10)
    failed = [item for item in results if not item[1]]
    if failed:
        print('NAS-i omaniku kontroll EBAÕNNESTUS: %d kontrollist %d.' % (len(results), len(failed)))
        sys.exit(1)
    print('NAS-i omaniku kontroll läbitud (%d kontrolli).' % len(results))
