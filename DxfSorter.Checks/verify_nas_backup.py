"""Käivita: python DxfSorter.Checks/verify_nas_backup.py [php]. Kaks ajutist NAS-i (php -S): põhi ja varu (1.31.0, varu.php)."""
from http.cookiejar import CookieJar
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.error import HTTPError, URLError
from urllib.request import HTTPCookieProcessor, Request, build_opener
import hashlib, json, os, re, struct, shutil, socket, subprocess, sys, time

PHP = sys.argv[1] if len(sys.argv) > 1 else 'php'
SRC = Path(__file__).resolve().parents[1] / 'DxfSorter.Web' / 'wwwroot'
OWNER = re.search(r"const OWNER_EMAIL = '([^']+)';", (SRC / 'auth.php').read_text(encoding='utf-8')).group(1)
PW = 'Proov-parool-123'
count = 0


def check(name, ok, detail=''):
    global count
    count += 1
    if not ok:
        raise SystemExit('VIGA: %s -> %s' % (name, detail))


class Client:
    def __init__(self, base, outside=''):
        self.base, self.outside, self.jar = base, outside, CookieJar()
        self.opener = build_opener(HTTPCookieProcessor(self.jar))

    def call(self, action, body=None, raw=None, token=''):
        headers = {'X-Lehemeister': '1', 'Content-Type': 'application/json'}
        if self.outside:
            headers['X-Forwarded-For'] = self.outside
        if token:
            headers['Cookie'] = token
        data = raw if raw is not None else None if body is None else json.dumps(body).encode()
        try:
            reply = self.opener.open(Request(self.base + 'api.php?a=' + action, data, headers), timeout=30)
        except HTTPError as error:
            reply = error
        with reply:
            text = reply.read()
            try:
                return reply.code, json.loads(text)
            except ValueError:
                return reply.code, text


def port():
    with socket.socket() as sock:
        sock.bind(('127.0.0.1', 0))
        return sock.getsockname()[1]


def exe(version, size):
    """Väikseim EXE, millest NAS versiooni loeb: PE-päis, .rsrc sektsioon ja versiooniressurss; ülejäänu juhuslik täide."""
    major, minor, build = version
    info = b'\0' * 40 + struct.pack('<IIII', 0xFEEF04BD, 0x10000, major << 16 | minor, build << 16) + b'\0' * 40
    table = lambda ident, offset: b'\0' * 12 + struct.pack('<HHII', 0, 1, ident, offset)
    rsrc = table(16, 0x80000018) + table(1, 0x80000030) + table(0, 0x48) + struct.pack('<IIII', 0x1000 + 0x58, len(info), 0, 0) + info
    head = b'MZ' + b'\0' * 58 + struct.pack('<I', 64) + b'PE\0\0' + struct.pack('<HHIIIHH', 0x8664, 1, 0, 0, 0, 0, 0)
    head += b'.rsrc\0\0\0' + struct.pack('<IIII', len(rsrc), 0x1000, len(rsrc), 0x200) + b'\0' * 16
    data = head.ljust(0x200, b'\0') + rsrc
    return data + os.urandom(size - len(data))


def release(main, home, main_data, home_data, a, share):
    """1.33.0: jagatud kaust, kasutuselevõtt, avatud allalaadimine ja programmifaili koopia varus."""
    st, r = a.call('release_folder')
    check('vaikimisi kaust', st == 200 and r['active'] == share and r['folder'] == '' and r['found'] == '', r)
    first = exe((1, 33, 0), 9_500_000)
    (Path(share) / 'Lehemeister.exe').write_bytes(first)
    check('kopeeritud fail ise kasutusse ei lähe', a.call('ping')[1]['release'] is None and Client(main).call('release_get')[0] == 404)
    check('uus fail on näha', a.call('release_folder')[1]['found'] == '1.33.0')
    check('võõras kasutusele ei võta', Client(main).call('release_adopt', {})[0] == 401)
    st, r = a.call('release_adopt', {})
    check('omanik võtab kasutusele', st == 200 and r['release']['version'] == '1.33.0' and r['release']['sha'] == hashlib.sha256(first).hexdigest().upper(), r)
    check('teist korda ei ole midagi', a.call('release_adopt', {})[0] == 404 and a.call('release_folder')[1]['found'] == '')
    out = Client(main, '203.0.113.50')
    st, r = out.call('ping')
    check('väljast on versioon näha, kausta aadress mitte', st == 200 and r['release']['version'] == '1.33.0' and r['update_folder'] == '', r)
    check('väljast laaditud fail on sama', out.call('release_get') == (200, first))
    check('muu on väljast kinni', all(out.call(x)[0] == 403 for x in ('auth_state', 'list', 'calc_get', 'users')))
    st, text = out.call('installer')
    check('paigaldusfailis on selle NAS-i aadress', st == 200 and ("$nas = '%sapi.php'\r\n" % main).encode() in text and text.count(b'$nas = ') == 1, text[:200])
    evil = Request(main + 'api.php?a=installer', None, {'Host': "x';calc;'"})
    check('vigane Host ei lähe paigaldusfaili', b"calc;" not in build_opener().open(evil).read())
    st, r = a.call('settings_save', {'public_download': False})
    check('omanik keelab', st == 200 and out.call('ping')[0] == 403 and out.call('release_get')[0] == 403 and Client(main).call('release_get')[0] == 200, r)
    check('omanik lubab', a.call('settings_save', {'public_download': True})[0] == 200 and out.call('ping')[0] == 200)
    # koopia varus
    st, r = a.call('backup_push', {})
    check('saatmine', st == 200 and r['last_error'] == '', r)
    check('varus on sama fail', Client(home, '203.0.113.50').call('release_get') == (200, first) and (Path(home_data) / 'release' / 'Lehemeister.exe').is_file())
    check('märge', 'on ka varu-NAS-is' in a.call('backup_state')[1]['release_note'], a.call('backup_state'))
    check('varu paigaldusfail viitab varule', ("$nas = '%sapi.php'" % home).encode() in Client(home, '203.0.113.50').call('installer')[1])
    # uus versioon üleslaadimisega; pooleli jäänud osa jätkub samast kohast
    second = exe((1, 34, 0), 9_000_000)
    size = 2 * 1024 * 1024
    parts = [second[i:i + size] for i in range(0, len(second), size)]
    for i, data in enumerate(parts):
        st, r = a.call('release_put&id=uus&part=%d&last=%d' % (i, i == len(parts) - 1), raw=data)
        check('üleslaadimine', st == 200, r)
    check('läks jagatud kausta', (Path(share) / 'Lehemeister.exe').read_bytes() == second and (Path(share) / 'eelmine-Lehemeister.exe').read_bytes() == first)
    sha = hashlib.sha256(second).hexdigest().upper()
    (Path(home_data) / 'uploads').mkdir(exist_ok=True)
    (Path(home_data) / 'uploads' / ('varu-%s.part' % sha)).write_bytes(second[:5_000_000])
    a.call('backup_push', {})
    check('pooleli saatmine jätkus', Client(home).call('release_get') == (200, second) and not list((Path(home_data) / 'uploads').glob('varu-*')))


def sync(main, home, main_data, home_data, a, h):
    """1.35.0: kasutajate ja rühmade muutmine mõlemas serveris."""
    who = lambda c: {u['email']: u for u in c.call('users')[1]['users']}
    push = lambda: check('saatmine', a.call('backup_push', {})[1]['last_error'] == '', a.call('backup_state'))
    push()
    check('lisamine varus', h.call('user_add', {'role': 'user', 'email': 'uus@naidis.ee', 'name': 'Uus Inimene', 'team': 'operator'})[0] == 200)
    check('nimi ja kohad varus', h.call('user_update', {'email': 'mari@naidis.ee', 'name': 'Mari Mets', 'new_email': 'mari@naidis.ee', 'seat_limit': 3})[0] == 200)
    check('ülesanded varus', h.call('user_features', {'email': 'mari@naidis.ee', 'hidden': ['laser'], 'known': ['laser']})[0] == 200)
    st, g = h.call('group_save', {'name': 'Öövahetus', 'features': ['bend', 'chat'], 'members': ['uus@naidis.ee']})
    check('rühm varus', st == 200, g)
    check('ootab saatmist', h.call('auth_state')[1]['mirror_waiting'] == 3, h.call('auth_state'))
    check('töös veel ei ole', 'uus@naidis.ee' not in who(a))
    check('muutus töös samal ajal', a.call('user_update', {'email': 'mari@naidis.ee', 'seat_limit': 5})[0] == 200 and a.call('user_add', {'role': 'user', 'email': 'too@naidis.ee', 'name': 'Töö Inimene'})[0] == 200)
    push()
    m, v = who(a), who(h)
    check('uus konto on töös', m['uus@naidis.ee']['team'] == g['key'] and not m['uus@naidis.ee']['password'] and m['uus@naidis.ee']['role'] == 'user', m)
    check('nimi ja ülesanded töös', m['mari@naidis.ee']['name'] == 'Mari Mets' and m['mari@naidis.ee']['hidden'] == ['laser'], m)
    check('sama väli: töö oma jääb', m['mari@naidis.ee']['seat_limit'] == 5 and v['mari@naidis.ee']['seat_limit'] == 5)
    strip = lambda d: {k: {x: y for x, y in u.items() if x != 'last_login'} for k, u in d.items()}
    check('mõlemas sama', {k: u for k, u in strip(m).items() if u['role'] == 'user'} == {k: u for k, u in strip(v).items() if u['role'] == 'user'}, (m, v))
    check('rühmad samad', any(x['name'] == 'Öövahetus' for x in a.call('auth_state')[1]['groups']) and a.call('auth_state')[1]['groups'] == h.call('auth_state')[1]['groups'])
    check('ootel midagi ei ole', h.call('auth_state')[1]['mirror_waiting'] == 0)
    check('turvalogis', any('Varuserverist: konto lisatud: uus@naidis.ee' in e['text'] for e in a.call('audit')[1]['rows']), a.call('audit')[1])
    # töös tagasi muudetud väärtus ei tule varust uuesti
    a.call('user_update', {'email': 'mari@naidis.ee', 'name': 'Mari Tamm'}); push(); push()
    check('vana väärtus ei tule tagasi', who(a)['mari@naidis.ee']['name'] == 'Mari Tamm' == who(h)['mari@naidis.ee']['name'])
    # vastus läks kaduma: muudatus tuleb järgmisel korral
    h.call('user_operators', {'email': 'mari@naidis.ee', 'operators': ['Anu', 'Tiit']})
    keep = {n: (Path(main_data) / 'auth' / n).read_bytes() for n in ('users.json', 'settings.json')}
    push()
    for n, b in keep.items(): (Path(main_data) / 'auth' / n).write_bytes(b)
    base = Path(home_data) / 'auth' / 'varu-base.json'
    b = json.loads(base.read_text(encoding='utf-8')); b['users']['mari@naidis.ee'].pop('operators', None); base.write_text(json.dumps(b), encoding='utf-8')
    push()
    check('kadunud vastus saadetakse uuesti', who(a)['mari@naidis.ee']['operators'] == ['Anu', 'Tiit'])
    # kustutamine ja väljalülitamine varus; kustutamine töös
    check('kustutamine varus', h.call('user_delete', {'email': 'uus@naidis.ee'})[0] == 200 and h.call('group_delete', {'key': g['key']})[0] == 200 and h.call('user_update', {'email': 'too@naidis.ee', 'active': False})[0] == 200)
    push()
    m = who(a)
    check('kustutatud ja väljas ka töös', 'uus@naidis.ee' not in m and m['too@naidis.ee']['active'] is False and all(x['key'] != g['key'] for x in a.call('auth_state')[1]['groups']))
    h.call('user_update', {'email': 'too@naidis.ee', 'name': 'Teine Nimi'}); a.call('user_delete', {'email': 'too@naidis.ee'}); push()
    check('töös kustutatut varu tagasi ei too', 'too@naidis.ee' not in who(a) and 'too@naidis.ee' not in who(h))
    # administraatorid ja aadress ainult töös
    for name, body in (('user_add', {'role': 'admin', 'email': 'a@naidis.ee', 'name': 'A', 'password': PW}), ('user_update', {'email': 'mari@naidis.ee', 'role': 'admin'}),
                       ('user_update', {'email': OWNER, 'name': 'X'}), ('user_update', {'email': 'mari@naidis.ee', 'new_email': 'teine@naidis.ee'}), ('user_delete', {'email': OWNER})):
        check('varus keelatud ' + name, h.call(name, body)[0] == 503)
    # ülevõetud varuserver: failid käsitsi muudetud
    f = Path(home_data) / 'auth' / 'users.json'
    u = json.loads(f.read_text(encoding='utf-8')); clean = f.read_bytes()
    for x in u['users']:
        x['hash'] = 'vale'; x['name'] = x['name'] + ' <b>' if x['role'] == 'user' else 'Võõras'
        if x['role'] == 'user': x['role'] = 'user'
    u['users'] += [{'email': 'paha@naidis.ee', 'name': 'Paha', 'role': 'admin', 'active': True, 'hash': 'x'}, {'email': 'paha2@naidis.ee', 'name': 'Paha Kaks', 'role': 'user', 'active': True, 'hash': 'x', 'seat_limit': 99999}]
    f.write_text(json.dumps(u), encoding='utf-8')
    before = json.loads((Path(main_data) / 'auth' / 'users.json').read_text(encoding='utf-8'))['users']
    push()
    after = json.loads((Path(main_data) / 'auth' / 'users.json').read_text(encoding='utf-8'))['users']
    check('omanik ja paroolid puutumata', after[:len(before)] == before, (before, after))
    extra = after[len(before):]
    check('administraatorit ei teki', [x['email'] for x in extra] == ['paha2@naidis.ee'] and extra[0]['role'] == 'user' and extra[0]['hash'] == '' and extra[0]['seat_limit'] == 1000, extra)
    a.call('user_delete', {'email': 'paha2@naidis.ee'}); push()
    # ligipääs varuserveri haldusele
    conf = Path(home_data) / 'auth' / 'varu.json'
    c = json.loads(conf.read_text()); c['work_ip'] = '198.51.100.20'; conf.write_text(json.dumps(c))
    work, other = Client(home, '198.51.100.20'), Client(home, '198.51.100.21')
    check('ettevõtte võrgust saab sisse', work.call('auth_state')[1]['manage'] and work.call('login', {'email': OWNER, 'password': PW})[0] == 200 and work.call('users')[0] == 200)
    check('mujalt ei saa', not other.call('auth_state')[1]['manage'] and other.call('login', {'email': OWNER, 'password': PW})[0] == 403 and other.call('user_add', {'name': 'X'})[0] == 403)


def run(main, home, main_data, home_data, share):
    a, h = Client(main), Client(home)
    for c in (a, h):
        check('omanik', c.call('setup', {'email': OWNER, 'name': 'Omanik', 'password': PW})[0] == 200)
    check('kasutaja', a.call('user_add', {'role': 'user', 'email': 'mari@naidis.ee', 'name': 'Mari Tamm'})[0] == 200)
    mari = Client(main)
    st, r = mari.call('login', {'email': 'mari@naidis.ee', 'name': 'Mari Tamm', 'device_id': 'ab' * 16, 'device_name': 'PC1'})
    check('mari sees', st == 200, r)
    token = '; '.join(c.name + '=' + c.value for c in mari.jar)
    check('andmefail', a.call('put&p=pingid.csv&base=new&id=x1&part=0&last=1', raw=b'a;b\n1;2\n')[0] == 200)
    st, r = mari.call('backup_state')
    check('seadeid näeb ainult omanik', st == 403, r)
    st, r = h.call('backup_setup', {'role': 'mirror'})
    key = r.get('key', '')
    check('varu annab võtme', st == 200 and len(key) == 64, r)
    check('võtit hiljem ei näe', 'key' not in h.call('backup_state')[1])
    st, r = a.call('backup_setup', {'role': 'main', 'url': 'http://nas.naidis.ee/lehemeister/', 'key': key})
    check('avalik http keelatud', st == 400, r)
    st, r = a.call('backup_setup', {'role': 'main', 'url': 'https://nas.quickconnect.to/lehemeister/', 'key': key})
    check('QuickConnect keelatud', st == 400 and 'QuickConnect' in r['error'], r)
    st, r = a.call('backup_setup', {'role': 'main', 'url': home, 'key': 'f' * 64})
    check('vale võti', 'ei sobi' in r['last_error'] and r['last_ok'] == 0, r)
    st, r = a.call('backup_setup', {'role': 'main', 'url': home, 'key': key})
    check('saatmine õnnestub', st == 200 and r['last_error'] == '' and r['last_ok'] > 0, r)
    check('fail kohal', (Path(home_data) / 'files' / 'pingid.csv').read_bytes() == b'a;b\n1;2\n')
    st, r = mari.call('auth_state')
    check('programm saab varu aadressi', r['backup'] == home and r['mirror'] is False, r)
    check('sisselogimata aadressi ei näe', Client(main).call('auth_state')[1]['backup'] == '')

    outside = Client(home, '203.0.113.9')
    st, r = outside.call('auth_state', token=token)
    check('sama seanss kehtib varus ka väljast', st == 200 and r['user'] and r['user']['email'] == 'mari@naidis.ee' and r['mirror'], r)
    check('väljast ainult kontroll', outside.call('list', token=token)[0] == 403 and outside.call('login', {'email': OWNER, 'password': PW})[0] == 403)
    check('võõras seanss ei kehti', outside.call('auth_state', token=token[:-4] + '0000')[1]['user'] is None)
    # litsentsi pikendab varu ainult ettevõtte aadressilt (sama, kust põhi-NAS saadab)
    sess = next(p for p in (Path(home_data) / 'auth' / 'sessions').glob('*.json') if json.loads(p.read_text())['email'] == 'mari@naidis.ee')
    s = json.loads(sess.read_text()); s['local_verified'] = int(time.time()) - 5 * 86400; sess.write_text(json.dumps(s))
    check('võõralt aadressilt litsents ei pikene', time.time() - outside.call('auth_state', token=token)[1]['license']['local_verified'] > 4 * 86400)
    conf = Path(home_data) / 'auth' / 'varu.json'
    c = json.loads(conf.read_text()); c['work_ip'] = '203.0.113.9'; conf.write_text(json.dumps(c))
    check('ettevõtte aadressilt pikeneb', time.time() - outside.call('auth_state', token=token)[1]['license']['local_verified'] < 60)

    st, r = h.call('settings_save', {'hidden': []})
    check('seadeid varus ei saa muuta', st == 503, r)
    sync(main, home, main_data, home_data, a, h)
    check('varu omaniku seanss jäi alles', h.call('backup_state')[0] == 200)
    check('rämps ei lähe läbi', Client(home).call('mirror_put', raw=b'x' * 100)[0] == 403)
    check('põhi ei võta vastu', Client(main).call('mirror_put', raw=b'x' * 100)[0] == 404)

    release(main, home, main_data, home_data, a, share)
    check('konto välja', a.call('user_update', {'email': 'mari@naidis.ee', 'active': False})[0] == 200)
    check('saada kohe', a.call('backup_push', {})[1]['last_error'] == '')
    check('väljalülitatud konto varus ei kehti', outside.call('auth_state', token=token)[1]['user'] is None)
    # tühjenenud põhi-NAS ei kirjuta varu üle
    for i in range(6):
        a.call('put&p=f%d.csv&base=new&id=y%d&part=0&last=1' % (i, i), raw=b'1')
    a.call('backup_push', {})
    shutil.rmtree(Path(main_data) / 'files')
    m = Path(main_data) / 'auth' / 'varu.json'
    c = json.loads(m.read_text()); c['last_try'] = 0; m.write_text(json.dumps(c))
    a.call('auth_state'); time.sleep(1.5)
    check('automaatne saatmine käis ja varu jäi alles', 'üle poole' in json.loads(m.read_text(encoding='utf-8'))['last_error'] and (Path(home_data) / 'files' / 'f5.csv').exists(), m.read_text(encoding='utf-8'))
    # põhi-NAS on kadunud: omanik teeb varust põhi-NAS-i
    check('varu välja lülitada', h.call('backup_setup', {'role': ''})[0] == 200 and h.call('user_add', {'role': 'user', 'email': 'x@naidis.ee', 'name': 'Keegi Uus'})[0] == 200)


if __name__ == '__main__':
    with TemporaryDirectory() as web, TemporaryDirectory() as d1, TemporaryDirectory() as d2, TemporaryDirectory() as share:
        for name in ('api.php', 'auth.php', 'varu.php', 'Paigalda-Lehemeister.cmd'):
            shutil.copy(SRC / name, Path(web) / name)
        servers, bases = [], []
        try:
            for folder in (d1, d2):
                number = port()
                bases.append('http://127.0.0.1:%d/' % number)
                servers.append(subprocess.Popen([PHP, '-S', '127.0.0.1:%d' % number, '-t', web], env=dict(os.environ, LEHEMEISTER_DATA=folder, LEHEMEISTER_UPDATE=share if folder == d1 else '/ei/ole'), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL))
            for base in bases:
                for _ in range(50):
                    try:
                        Client(base).call('ping')
                        break
                    except URLError:
                        time.sleep(.1)
            run(bases[0], bases[1], d1, d2, share)
        finally:
            for server in servers:
                server.terminate()
                server.wait()
    print('Varu-NAS-i kontroll läbitud (%d kontrolli).' % count)
