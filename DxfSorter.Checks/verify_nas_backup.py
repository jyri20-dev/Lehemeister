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

    st, r = h.call('user_add', {'role': 'user', 'email': 'x@naidis.ee', 'name': 'Keegi Uus'})
    check('varus ei saa muuta', st == 503, r)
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
