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
    check('ise kasutusele välja', a.call('release_auto_set', {'on': False})[1]['auto'] is False and Client(main).call('release_auto_set', {'on': True})[0] == 401)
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


def wait(test, seconds=15):
    end = time.time() + seconds
    while time.time() < end:
        if test():
            return True
        time.sleep(.3)
    return False


def auto(main, main_data, a, share):
    """1.39.0: kausta pandud uuem programm läheb ise kasutusse, ka siis, kui varem laaditi programm üles paketi andmekausta."""
    ping = lambda: Client(main).call('ping')[1]
    now = lambda: (ping()['release'] or {}).get('version')
    own, box = Path(main_data) / 'release', Path(share)
    # Jüri 25.12.2026: fail oli paketi andmekaustas (üles laaditud enne ühise kausta tegemist), uus pandi ühisesse kausta
    own.mkdir(exist_ok=True)
    for name in ('Lehemeister.exe', 'release.json', 'eelmine-Lehemeister.exe'):
        if (box / name).exists():
            shutil.move(box / name, own / name)
    check('kasutusel paketi kaustast', now() == '1.34.0' and a.call('release_folder')[1]['active'] == '', a.call('release_folder'))
    third = exe((1, 35, 0), 6_000_000)
    old = time.time() - 86400
    (box / 'Lehemeister.exe').write_bytes(third)
    os.utime(box / 'Lehemeister.exe', (old, old))       # koopia hoiab algse faili aja
    check('välja lülitatult jääb ootele', ping()['release_pending'] == '' and now() == '1.34.0' and a.call('release_folder')[1]['found'] == '1.35.0')
    check('sisse', a.call('release_auto_set', {'on': True})[1]['auto'] is True)
    check('ping ütleb, et uus on tulemas', ping()['release_pending'] == '1.35.0')
    check('läks ise kasutusse', wait(lambda: now() == '1.35.0') and Client(main).call('release_get') == (200, third) and (box / 'Lehemeister.exe').read_bytes() == third)
    check('turvalogis', any('võetud ise kasutusele' in e['text'] and '1.35.0' in e['text'] for e in a.call('audit')[1]['rows']))
    r = a.call('release_folder')[1]
    check('kaustade olek', r['found'] == '' and any(f['folder'] == share and f['ok'] and f['version'] == '1.35.0' for f in r['folders']), r)
    # vanem versioon ei lähe, alamkaustas uuem läheb; pooleli kopeerimine ootab
    (box / 'Lehemeister.exe').write_bytes(exe((1, 20, 0), 5_000_000))
    check('vanem ei lähe', ping()['release_pending'] == '' and now() == '1.35.0')
    sub = box / 'Windows-1.36.0'
    sub.mkdir()
    fourth = exe((1, 36, 0), 7_000_000)
    (sub / 'Lehemeister.exe').write_bytes(fourth[:3_000_000])
    ping()
    (sub / 'Lehemeister.exe').write_bytes(fourth)
    check('alamkaustast, terve fail', wait(lambda: now() == '1.36.0') and Client(main).call('release_get') == (200, fourth))
    (sub / 'Lehemeister.exe').write_bytes(b'MZ praht' * 1000)
    check('vigane fail ei tee midagi', ping()['release_pending'] == '' and now() == '1.36.0')
    # eemaldamine: kaustas olev fail ei tule kohe tagasi, uus tuleb
    (sub / 'Lehemeister.exe').write_bytes(fourth)
    ping()
    check('eemaldamine', a.call('release_delete', {})[0] == 200 and now() is None and ping()['release_pending'] == '')
    fifth = exe((1, 37, 0), 7_000_000)
    (box / 'Lehemeister.exe').write_bytes(fifth)
    check('pärast eemaldamist uus tuleb', wait(lambda: now() == '1.37.0') and Client(main).call('release_get') == (200, fifth))
    # kasutusel fail kirjutati üle sama versiooniga (uuesti ehitatud)
    again = exe((1, 37, 0), 7_000_000)
    target = next(p for p in (own / 'Lehemeister.exe', box / 'Lehemeister.exe') if (p.parent / 'release.json').exists())
    target.write_bytes(again)
    check('üle kirjutatud fail', wait(lambda: now() == '1.37.0' and Client(main).call('release_get') == (200, again)) and ping()['release']['sha'] == hashlib.sha256(again).hexdigest().upper(), ping())


def mainserver(main, home, main_data, home_data, a, h, share):
    """1.39.0: kodune server on peaserver – kõik õigused, muudatused lähevad töö NAS-i."""
    who = lambda c: {u['email']: u for u in c.call('users')[1]['users']}
    push = lambda: check('saatmine', a.call('backup_push', {})[1]['last_error'] == '', a.call('backup_state'))
    audit = lambda c, text: any(text in e['text'] for e in c.call('audit')[1]['rows'])
    check('peaserveri õigust peaserver ise ei võta', h.call('backup_home_main', {'on': True})[0] == 400)
    check('tavalises varus kinni', h.call('settings_save', {'login_pin': False})[0] == 503 and h.call('errors')[0] == 503)
    # töö poolel andmed: viga, taotlus, ettepanek, arvuti
    mari = Client(main)
    a.call('user_update', {'email': 'mari@naidis.ee', 'name': 'Mari Tamm', 'active': True, 'seat_limit': 5})
    check('mari sees', mari.call('login', {'email': 'mari@naidis.ee', 'name': 'Mari Tamm', 'device_id': 'cd' * 16, 'device_name': 'PC2'})[0] == 200)
    ids = [mari.call('error_report', {'message': 'Proovi viga %d' % i, 'log': 'rida\n' * 200, 'file': 'proov.dxf'})[1]['id'] for i in range(4)]
    check('arvuti', mari.call('client_hello', {'computer': 'PC2', 'version': '1.39.0'})[0] == 200)
    check('taotlused', all(Client(main).call('register', {'name': n, 'email': e})[0] == 200 for n, e in (('Tiit Kask', 'tiit@naidis.ee'), ('Vale Taotlus', 'vale@naidis.ee'))))
    sugg = []
    for i in range(3):
        sid = time.strftime('%Y%m%d-%H%M%S-') + '%08x' % (i + 1)
        st, r = mari.call('share_send', {'id': sid, 'to': OWNER, 'title': 'Ettepanek %d' % i, 'question': 'Tekst', 'suggestion': True, 'job': {'plain': True}, 'files': []})
        check('ettepanek', st == 200, r)
        sugg.append(r['id'])
    a.call('settings_save', {'smtp': {'host': 'smtp.naidis.ee', 'port': 465, 'security': 'ssl', 'user': 'lm', 'password': 'salajane', 'from_email': 'lm@naidis.ee', 'from_name': 'LM'}})
    check('sisse', a.call('backup_home_main', {'on': True})[1]['home_main'] is True, a.call('backup_state'))
    st, r = h.call('auth_state')
    check('peaserver teab', r['home_main'] is True and a.call('auth_state')[1]['work_side'] is True, r)
    check('vead kohal', {e['id'] for e in h.call('errors')[1]['errors']} == set(ids) and 'rida' in h.call('error_get&id=' + ids[0])[1]['error']['log'], h.call('errors'))
    check('ettepanekud kohal', {e['id'] for e in h.call('suggestions')[1]['suggestions']} == set(sugg))
    check('arvutid ja taotlused kohal', len(h.call('clients')[1]['clients']) == 1 and len(h.call('requests')[1]['requests']) == 2)
    check('kirjade seaded kohal', h.call('settings')[1]['smtp']['host'] == 'smtp.naidis.ee' and h.call('settings')[1]['smtp']['password_set'])
    check('töö turvalogi', any(e.get('place') == 'töö NAS' for e in h.call('audit')[1]['rows']) and any(e.get('place') == 'peaserver' for e in h.call('audit')[1]['rows']))
    check('ootel midagi ei ole', h.call('auth_state')[1]['mirror_waiting'] == 0, h.call('auth_state'))
    check('andmebaas ja vestlused jäävad tööle', h.call('put&p=x.csv&base=new&id=x9&part=0&last=1', raw=b'1')[0] == 503 and h.call('share_list')[0] == 503)
    # kõik muudatused korraga peaserveris
    check('administraator', h.call('user_add', {'role': 'admin', 'email': 'juht@naidis.ee', 'name': 'Juht', 'password': PW})[0] == 200)
    check('aadress', h.call('user_update', {'email': 'mari@naidis.ee', 'name': 'Mari Uus', 'new_email': 'mari.uus@naidis.ee'})[0] == 200)
    st, r = h.call('settings_save', {'hidden': ['laser'], 'known': ['laser'], 'login_pin': True, 'update_folder': '\\\\NAS\\Uus\\Kaust', 'smtp': {'host': 'post.naidis.ee', 'port': 587, 'security': 'starttls', 'user': 'lm2', 'password': 'uus', 'from_email': 'lm2@naidis.ee', 'from_name': 'LM2'}})
    check('seaded', st == 200, r)
    reqs = {r['name']: r['id'] for r in h.call('requests')[1]['requests']}
    check('taotluse kinnitamine', h.call('request_approve', {'id': reqs['Tiit Kask'], 'team': 'drafter'})[0] == 200 and h.call('request_reject', {'id': reqs['Vale Taotlus']})[0] == 200)
    st, r = h.call('errors_delete', {'ids': ids[:3]})
    check('vigade kustutamine', r.get('count') == 3 and [e['id'] for e in h.call('errors')[1]['errors'] if e['file']] == [ids[3]], h.call('errors'))
    check('ettepanekud', h.call('suggestion_delete', {'ids': sugg[:1]})[1]['count'] == 1 and h.call('suggestion_done', {'id': sugg[1], 'done': True, 'note': 'korras'})[0] == 200)
    check('omaniku parool', h.call('change_password', {'old': PW, 'new': PW + '-uus'})[0] == 200)
    st, inv = h.call('invite', {'email': 'uuskutse@naidis.ee', 'name': 'Kutsutu', 'role': 'user', 'send': False})
    check('kutse viitab töö NAS-ile', st == 200 and inv['link'].startswith(main), inv)
    check('ootab', h.call('auth_state')[1]['mirror_waiting'] >= 10, h.call('auth_state'))
    m = who(a)
    check('töös veel vana', 'mari@naidis.ee' in m and 'juht@naidis.ee' not in m)
    # töö NAS küsib ise (kerge päring minuti järel), saatmise nuppu ei vajuta keegi
    old = time.time() - 100
    os.utime(Path(main_data) / 'auth' / '.varu-kysitud', (old, old)) if (Path(main_data) / 'auth' / '.varu-kysitud').exists() else None
    a.call('auth_state')
    b = Client(main)
    check('uus parool töös', wait(lambda: b.call('login', {'email': OWNER, 'password': PW + '-uus'})[0] == 200), Path(main_data, 'auth', 'varu.json').read_text(encoding='utf-8'))
    a.jar.clear(); [a.jar.set_cookie(c) for c in b.jar]
    m = who(a)
    check('administraator töös', m['juht@naidis.ee']['role'] == 'admin' and Client(main).call('login', {'email': 'juht@naidis.ee', 'password': PW})[0] == 200, m)
    check('aadress töös', 'mari@naidis.ee' not in m and m['mari.uus@naidis.ee']['name'] == 'Mari Uus' and m['mari.uus@naidis.ee']['seat_limit'] == 5, m)
    check('sõnumid läksid uuele aadressile', any(s['from']['email'] == 'mari.uus@naidis.ee' for s in a.call('suggestions')[1]['suggestions']))
    s = a.call('settings')[1]
    check('seaded töös', s['hidden'] == ['laser'] and s['login_pin'] and s['update_folder'] == '\\\\NAS\\Uus\\Kaust' and s['smtp']['host'] == 'post.naidis.ee', s)
    check('kirjade parool töös', json.loads((Path(main_data) / 'auth' / 'settings.json').read_text(encoding='utf-8'))['smtp']['password'] == 'uus')
    check('taotlused töös', a.call('requests')[1]['requests'] == [] and any(u['name'] == 'Tiit Kask' and u['team'] == 'drafter' for u in m.values()))
    check('vead töös', [e['id'] for e in a.call('errors')[1]['errors'] if e['file']] == [ids[3]])
    check('peaserveri enda vead jäävad', any(not e['file'] for e in h.call('errors')[1]['errors']))
    left = {e['id']: e for e in a.call('suggestions')[1]['suggestions']}
    check('ettepanekud töös', set(left) == set(sugg[1:]) and left[sugg[1]]['done'] and left[sugg[1]]['done_note'] == 'korras', left)
    st, r = Client(main).call('accept', {'token': inv['link'].split('kutse=')[1], 'name': 'Kutsutu', 'password': PW})
    check('kutse avaneb töös', st == 200, r)
    check('turvalogis', audit(a, 'Peaserverist: konto lisatud: juht@naidis.ee') and audit(a, 'Peaserverist: konto e-post muudetud') and audit(a, 'Peaserverist: vigade logist kustutatud 3'))
    push()
    check('kõik kohal', h.call('auth_state')[1]['mirror_waiting'] == 0 and 'uuskutse@naidis.ee' in who(h) and set(who(h)) == set(who(a)), (sorted(who(h)), sorted(who(a))))
    # sama väli mõlemas: peaserveri oma jääb
    h.call('user_update', {'email': 'mari.uus@naidis.ee', 'seat_limit': 7}); a.call('user_update', {'email': 'mari.uus@naidis.ee', 'seat_limit': 6}); push()
    check('peaserveri oma jääb', who(a)['mari.uus@naidis.ee']['seat_limit'] == 7 == who(h)['mari.uus@naidis.ee']['seat_limit'])
    a.call('user_update', {'email': 'mari.uus@naidis.ee', 'seat_limit': 4}); push(); push()
    check('töö muudatus jõuab peaserverisse', who(a)['mari.uus@naidis.ee']['seat_limit'] == 4 == who(h)['mari.uus@naidis.ee']['seat_limit'])
    # administraatori õigus ära, kustutamine, kood ja seadmekoht
    code = h.call('user_pin', {'email': 'mari.uus@naidis.ee'})[1]['pin']
    juht = Client(main); juht.call('login', {'email': 'juht@naidis.ee', 'password': PW})
    check('õigus ära', h.call('user_update', {'email': 'juht@naidis.ee', 'role': 'user'})[0] == 200); push()
    check('töös samuti ja seanss läbi', who(a)['juht@naidis.ee']['role'] == 'user' and juht.call('auth_state')[1]['user'] is None)
    st, r = Client(main).call('login', {'email': 'mari.uus@naidis.ee', 'name': 'Mari Uus', 'device_id': 'ef' * 16, 'device_name': 'PC3', 'pin': code})
    check('peaserveris antud kood kehtib töös', st == 200, r); push()
    dev = next(d['id'] for d in who(h)['mari.uus@naidis.ee']['devices'] if d['name'] == 'PC3')
    check('seadmekoht', h.call('device_revoke', {'email': 'mari.uus@naidis.ee', 'device': dev})[0] == 200); push()
    check('seadmekoht vaba mõlemas', all(all(d['name'] != 'PC3' for d in who(c)['mari.uus@naidis.ee']['devices']) for c in (a, h)), who(a)['mari.uus@naidis.ee']['devices'])
    check('omanikku ei saa kustutada', h.call('user_delete', {'email': OWNER})[0] == 409)
    check('kustutamine', h.call('user_delete', {'email': 'juht@naidis.ee'})[0] == 200); push()
    check('kustutatud', 'juht@naidis.ee' not in who(a) and 'juht@naidis.ee' not in who(h))
    check('arvuti kustutamine', h.call('client_delete', {'id': h.call('clients')[1]['clients'][0]['id']})[0] == 200); push()
    check('arvuti kadus', a.call('clients')[1]['clients'] == [] == h.call('clients')[1]['clients'])
    check('kõik vead korraga', h.call('errors_delete', {'all': True})[0] == 200); push()
    check('vigu ei ole', a.call('errors')[1]['errors'] == [] == h.call('errors')[1]['errors'])
    # programm peaserverist tööle
    data = exe((1, 40, 0), 9_000_000)
    size = 2 * 1024 * 1024
    for i in range(0, len(data), size):
        st, r = h.call('release_put&id=pea&part=%d&last=%d' % (i // size, i + size >= len(data)), raw=data[i:i + size])
        check('üleslaadimine peaserverisse', st == 200, r)
    push()
    check('programm tuli tööle', wait(lambda: Client(main).call('ping')[1]['release']['version'] == '1.40.0') and Client(main).call('release_get') == (200, data), a.call('backup_state'))
    decisions(main, home, main_data, home_data, a, h, share)
    # võõraste väljadega teade peaserverist: omanik jääb omanikuks
    f = Path(home_data) / 'auth' / 'users.json'
    u = json.loads(f.read_text(encoding='utf-8'))
    for x in u['users']:
        if x['email'] == OWNER: x['role'] = 'user'; x['active'] = False; x['hash'] = 'vale'
    u['users'].append({'email': 'paha@naidis.ee', 'name': 'Paha', 'role': 'admin', 'active': True, 'hash': 'vale'})
    f.write_text(json.dumps(u), encoding='utf-8'); push()
    m = {x['email']: x for x in json.loads((Path(main_data) / 'auth' / 'users.json').read_text(encoding='utf-8'))['users']}
    check('omanik puutumata', m[OWNER]['role'] == 'admin' and m[OWNER]['active'] and m[OWNER]['hash'].startswith('$'), m[OWNER])
    check('vigase parooliga administraatorit ei teki', m.get('paha@naidis.ee', {}).get('role') != 'admin', m.get('paha@naidis.ee'))
    a.call('user_delete', {'email': 'paha@naidis.ee'})
    # õigused ära: ootel muudatus jõuab enne kohale; kättesaamatu peaserveri järjekord tühjeneb hiljem
    a.call('user_update', {'email': 'paha@naidis.ee', 'active': False})
    check('aadress enne väljalülitamist', h.call('user_update', {'email': 'mari.uus@naidis.ee', 'name': 'Mari Uus', 'new_email': 'mari.viis@naidis.ee'})[0] == 200)
    check('väljas ja kohal', a.call('backup_home_main', {'on': False})[0] == 200 and 'mari.viis@naidis.ee' in who(a) and 'mari.viis@naidis.ee' in who(h), sorted(who(a)))
    a.call('backup_home_main', {'on': True}); push()
    check('aadress tagasi', h.call('user_update', {'email': 'mari.viis@naidis.ee', 'name': 'Mari Uus', 'new_email': 'mari.kuus@naidis.ee'})[0] == 200)
    conf = Path(main_data) / 'auth' / 'varu.json'; c = json.loads(conf.read_text(encoding='utf-8')); url = c['url']; c['url'] = 'http://127.0.0.1:9/'; conf.write_text(json.dumps(c), encoding='utf-8')
    a.call('backup_home_main', {'on': False})
    c = json.loads(conf.read_text(encoding='utf-8')); check('väljas', c['home_main'] is False); c['url'] = url; conf.write_text(json.dumps(c), encoding='utf-8'); push()
    check('ootel toiming jäi ära', 'mari.viis@naidis.ee' in who(h) and 'mari.kuus@naidis.ee' not in who(h) and h.call('auth_state')[1]['mirror_waiting'] == 0 and audit(h, 'jäi tegemata'), (sorted(who(h)), h.call('auth_state')))
    a.call('user_update', {'email': 'mari.viis@naidis.ee', 'name': 'Mari Uus', 'new_email': 'mari.uus@naidis.ee'})
    # õigused tagasi
    check('peaserver välja', a.call('backup_home_main', {'on': False})[1]['home_main'] is False)
    check('jälle ainult varu', h.call('settings_save', {'login_pin': False})[0] == 503 and h.call('user_update', {'email': 'uuskutse@naidis.ee', 'role': 'admin'})[0] == 503)
    a.call('settings_save', {'hidden': [], 'known': ['laser'], 'login_pin': False, 'update_folder': ''})
    a.call('change_password', {'old': PW + '-uus', 'new': PW}); a.call('user_update', {'email': 'mari.uus@naidis.ee', 'name': 'Mari Tamm', 'new_email': 'mari@naidis.ee'}); push()


def upload(client, data, name='ules'):
    size = 2 * 1024 * 1024
    for i in range(0, len(data), size):
        st, r = client.call('release_put&id=%s&part=%d&last=%d' % (name, i // size, i + size >= len(data)), raw=data[i:i + size])
        if st != 200:
            return st, r
    return st, r


def decisions(main, home, main_data, home_data, a, h, share):
    """1.39.0: kehtib hilisem otsus, mitte suurem number; poolik EXE kasutusse ei lähe."""
    push = lambda: check('saatmine', a.call('backup_push', {})[1]['last_error'] == '', a.call('backup_state'))
    now = lambda base: (Client(base).call('ping')[1]['release'] or {}).get('version')
    # vigane versioon tagasi: peaserveris pannakse vanem, töö NAS võtab selle
    old = exe((1, 38, 0), 5_000_000)
    check('vanem peaserverisse', upload(h, old)[0] == 200 and now(home) == '1.38.0'); push()
    check('vanem tuli tööle', wait(lambda: now(main) == '1.38.0') and Client(main).call('release_get') == (200, old), (now(main), a.call('backup_state')))
    push(); push()
    check('uuem ei tule tagasi', now(main) == '1.38.0' == now(home))
    # töös valitud vanem jääb samuti kehtima ja läheb peaserverisse
    older = exe((1, 37, 5), 5_000_000)
    check('vanem tööle', upload(a, older)[0] == 200); push()
    check('vanem peaserveris', wait(lambda: now(home) == '1.37.5') and now(main) == '1.37.5', (now(main), now(home)))
    # eemaldamine kummaski serveris
    check('eemaldamine peaserveris', h.call('release_delete', {})[0] == 200 and now(home) is None); push()
    check('eemaldatud töös', wait(lambda: now(main) is None), now(main)); push()
    check('jääb eemaldatuks', now(main) is None and now(home) is None)
    check('uus tööle', upload(a, older)[0] == 200); push()
    check('uus peaserveris', wait(lambda: now(home) == '1.37.5'))
    check('eemaldamine töös', a.call('release_delete', {})[0] == 200); push()
    check('eemaldatud peaserveris', wait(lambda: now(home) is None), now(home))
    # poolik fail: versioon on loetav, aga lõpp puudub
    whole = exe((1, 41, 0), 6_000_000)
    end = struct.unpack('<I', whole[64 + 24 + 16:64 + 24 + 20])[0]
    mark = bytes.fromhex('8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae')
    head = bytearray(whole)
    struct.pack_into('<I', head, 64 + 24 + 16, 1_000_000)                       # sektsioon 1 MB
    head[500_000:500_040] = struct.pack('<q', 5_900_000) + mark                 # sisukord faili lõpus
    head[5_900_000:5_900_012] = struct.pack('<III', 6, 0, 12)
    bundle = bytes(head)
    half = bundle[:3_000_000] + bytes(3_000_000)                                 # eraldatud ruum, sisu veel puudu
    check('poolik üleslaadimine', upload(a, half)[0] == 400 and upload(a, bundle[:900_000])[0] == 400 and end > 0)
    box = Path(share) / 'Lehemeister.exe'
    for stale in Path(share).glob('Windows-*/Lehemeister.exe'):
        stale.unlink()
    for part in (bundle[:900_000], bundle[:3_000_000], half):
        box.write_bytes(part); time.sleep(1.2)
        r = a.call('release_folder')[1]
        check('poolik fail ei lähe kasutusse', r['found'] == '' and not r['coming'] and Client(main).call('ping')[1]['release_pending'] == '' and a.call('release_adopt', {})[0] == 404
              and any('poolik' in f['note'] for f in r['folders']), r)
    box.write_bytes(bundle)
    check('terve fail läheb', wait(lambda: now(main) == '1.41.0') and Client(main).call('release_get') == (200, bundle), a.call('release_folder'))
    # eemaldatud fail kaustas: ise ei tule, nupust tuleb
    check('eemaldatud', a.call('release_delete', {})[0] == 200)
    box.write_bytes(bundle); os.utime(box, (time.time() - 50, time.time() - 50)); a.call('release_folder')
    check('taas kasutusel', wait(lambda: now(main) == '1.41.0'))
    seen = Path(main_data) / 'release-seen.json'
    check('eemaldatud uuesti', a.call('release_delete', {})[0] == 200)
    if not box.exists():
        box.write_bytes(bundle); a.call('release_folder')
        s = json.loads(seen.read_text(encoding='utf-8')); s['files'][str(box)]['ignored'] = True; seen.write_text(json.dumps(s), encoding='utf-8')
    r = a.call('release_folder')[1]
    if now(main) is None:
        check('nupust saab võtta', r['found'] == '1.41.0' and not r['coming'] and a.call('release_adopt', {})[0] == 200 and now(main) == '1.41.0', r)
    push()
    # kausta pandud uus fail: teise serveri vana versioon ei tohi seda üle kirjutada, ka siis, kui saatmine sattus ooteaja sisse
    check('sama versioon mõlemas', wait(lambda: now(home) == '1.41.0'), now(home))
    served = next(p for p in (Path(share), Path(main_data) / 'release') if (p / 'release.json').exists()) / 'Lehemeister.exe'
    fresh = exe((1, 42, 0), 5_200_000)
    served.write_bytes(fresh)
    a.call('backup_push', {}); a.call('backup_push', {})
    check('uus fail töö kaustas jäi alles', served.read_bytes() == fresh, now(main))
    check('uus läks tööl kasutusse', wait(lambda: Client(main).call('ping')[1]['release_pending'] == '' and now(main) == '1.42.0'), now(main)); push()
    check('uus jõudis peaserverisse', wait(lambda: now(home) == '1.42.0') and Client(home).call('release_get') == (200, fresh), now(home))
    at_home = Path(home_data) / 'release' / 'Lehemeister.exe'
    newer = exe((1, 43, 0), 5_100_000)
    at_home.write_bytes(newer)
    a.call('backup_push', {})
    check('uus fail peaserveri kaustas jäi alles', at_home.read_bytes() == newer, now(home))
    # peaserverit keegi ei ava: fail läheb kasutusse töö NAS-i saatmise peale
    time.sleep(1.5); a.call('backup_push', {}); time.sleep(2); a.call('backup_push', {})
    check('peaserveri uus jõudis tööle', wait(lambda: now(main) == '1.43.0') and Client(main).call('release_get') == (200, newer), (now(main), now(home)))
    # teise serveri kell on ees: siin tehtud hilisem otsus kehtib ikka
    choice = Path(home_data) / 'release-choice.json'
    ahead = json.loads(choice.read_text(encoding='utf-8')); ahead['time'] = time.time() + 180
    choice.write_text(json.dumps(ahead), encoding='utf-8')
    check('vanem peaserverisse, kell ees', upload(h, old)[0] == 200 and json.loads(choice.read_text(encoding='utf-8'))['time'] > ahead['time']); push()
    check('vanem tuli tööle ka siis', wait(lambda: now(main) == '1.38.0') and now(home) == '1.38.0', (now(main), now(home)))
    # peaserveris lisatud konto ja kohe tehtud paroolilink: link avab töö NAS-i ja peab seal kehtima
    st, r = h.call('user_add', {'email': 'uus.konto@naidis.ee', 'name': 'Uus Konto', 'role': 'user'})
    st, link = h.call('invite', {'email': 'uus.konto@naidis.ee', 'name': 'Uus Konto', 'role': 'user', 'send': False}) if st == 200 else (st, r)
    check('konto ja link', st == 200 and 'kutse=' in link.get('link', ''), link); push(); push()
    st, r = Client(main).call('accept', {'token': link['link'].split('kutse=')[1], 'name': 'Uus Konto', 'password': PW})
    check('link kehtib töös', st == 200, r); push()
    a.call('user_delete', {'email': 'uus.konto@naidis.ee'}); push()
    # kutse, mida peaserveris juba kasutati, töös enam ei kehti
    st, inv = h.call('invite', {'email': 'korra@naidis.ee', 'name': 'Üks Kord', 'role': 'user', 'send': False}); push()
    token = inv['link'].split('kutse=')[1]
    st, r = Client(main).call('accept', {'token': token, 'name': 'Üks Kord', 'password': PW})
    check('kasutamine töös', st == 200, r); push()
    st, r = Client(home).call('accept', {'token': token, 'name': 'Keegi Teine', 'password': PW + 'x'})
    check('teist korda peaserveris ei saa', st != 200, r)
    st, inv = h.call('invite', {'email': 'korra2@naidis.ee', 'name': 'Teine Kord', 'role': 'user', 'send': False})
    token = inv['link'].split('kutse=')[1]
    st, r = Client(home).call('accept', {'token': token, 'name': 'Teine Kord', 'password': PW})
    check('kasutamine peaserveris', st == 200, r); push()
    st, r = Client(main).call('accept', {'token': token, 'name': 'Keegi Teine', 'password': PW + 'x'})
    check('teist korda töös ei saa', st == 404 and Client(main).call('login', {'email': 'korra2@naidis.ee', 'password': PW})[0] == 200, r)
    # taastatud varukoopia: järjekorra number ei alga uuesti
    done = json.loads(Path(main_data, 'auth', 'varu.json').read_text(encoding='utf-8'))['queue_done']
    Path(home_data, 'auth', 'varu-jark.json').unlink(missing_ok=True)
    push()
    check('uus number on suurem', h.call('user_pin', {'email': 'mari.uus@naidis.ee'})[0] == 200 and json.loads(Path(home_data, 'auth', 'varu-jark.json').read_text(encoding='utf-8'))['items'][-1]['n'] > done)
    push()
    for email in ('korra@naidis.ee', 'korra2@naidis.ee'):
        a.call('user_delete', {'email': email})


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


def login(main, a):
    c = Client(main)
    check('mari uuesti sees', c.call('login', {'email': 'mari@naidis.ee', 'name': 'Mari Tamm', 'device_id': 'ab' * 16, 'device_name': 'PC1'})[0] == 200)
    return '; '.join(x.name + '=' + x.value for x in c.jar)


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

    check('vaikimisi peaserver', h.call('auth_state')[1]['home_main'] is True)
    check('peaserver välja', a.call('backup_home_main', {'on': False})[0] == 200)
    st, r = h.call('settings_save', {'hidden': []})
    check('seadeid varus ei saa muuta', st == 503, r)
    sync(main, home, main_data, home_data, a, h)
    check('varu omaniku seanss jäi alles', h.call('backup_state')[0] == 200)
    check('rämps ei lähe läbi', Client(home).call('mirror_put', raw=b'x' * 100)[0] == 403)
    check('põhi ei võta vastu', Client(main).call('mirror_put', raw=b'x' * 100)[0] == 404)

    release(main, home, main_data, home_data, a, share)
    auto(main, main_data, a, share)
    mainserver(main, home, main_data, home_data, a, h, share)
    token = login(main, a)
    outside = Client(home, '203.0.113.9')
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
                servers.append(subprocess.Popen([PHP, '-S', '127.0.0.1:%d' % number, '-t', web], env=dict(os.environ, LEHEMEISTER_DATA=folder, LEHEMEISTER_SETTLE='1', LEHEMEISTER_UPDATE=share if folder == d1 else '/ei/ole'), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL))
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
