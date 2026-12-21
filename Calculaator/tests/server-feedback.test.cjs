// Kasutusandmete (/usage) ja ettepanekute (/suggestions) API integratsioonitest päris serveriga (loopback HTTP, ajutine andmekaust).
// Eraldi fail ja server, et päringud ei ületaks serveri üldist päringupiiri (120 minutis IP kohta) koos server-projects testiga.
// Käivitus: node tests/server-feedback.test.cjs [Calculaator.Server.dll]  (vaikimisi bin/Release/net8.0). Vajab Node 18+ ja dotnet 8.
const fs = require('node:fs'), os = require('node:os'), path = require('node:path'), crypto = require('node:crypto'), net = require('node:net');
const assert = require('node:assert/strict'), { spawn } = require('node:child_process');
const dll = path.resolve(process.argv[2] || path.join(__dirname, '../src/Calculaator.Server/bin/Release/net8.0/Calculaator.Server.dll'));
const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'CalculaatorFeedbackTest-'));
const key = crypto.randomBytes(24).toString('hex'), adminKey = crypto.randomBytes(24).toString('hex');
const adminPassword = crypto.randomBytes(12).toString('hex'), salt = crypto.randomBytes(24);
fs.writeFileSync(path.join(temp, 'server.auth.json'), JSON.stringify({ Username: 'integration', Salt: salt.toString('base64'),
  Hash: crypto.pbkdf2Sync(adminPassword, salt, 100000, 32, 'sha256').toString('base64'), Iterations: 100000 }));
const basic = (u, p) => ({ Authorization: 'Basic ' + Buffer.from(u + ':' + p).toString('base64') });
const admin = basic('integration', adminPassword), worker = basic('worker', 'worker-password-123'), other = basic('teine', 'teine-password-123');
// Vana (2.7.32 eelne) usage_events tabel ilma event_id veeruta: server peab selle käivitusel uuendama ja vana rea alles jätma.
const { DatabaseSync } = require('node:sqlite');
{
  const db = new DatabaseSync(path.join(temp, 'shared.sqlite'));
  db.exec("CREATE TABLE usage_events(id INTEGER PRIMARY KEY,at TEXT NOT NULL,day TEXT NOT NULL,user TEXT NOT NULL,client_id TEXT NOT NULL DEFAULT ''," +
    "app_version TEXT NOT NULL DEFAULT '',session TEXT NOT NULL DEFAULT '',kind TEXT NOT NULL,name TEXT NOT NULL,page TEXT NOT NULL DEFAULT '',value REAL,detail TEXT NOT NULL DEFAULT '')");
  const old = new Date(Date.now() - 200 * 86400000).toISOString();
  db.prepare("INSERT INTO usage_events(at,day,user,kind,name) VALUES(?,?,?,?,?)").run(old, old.slice(0, 10), 'vana', 'page', 'Seaded');
  db.close();
}
let base, server, passed = 0;
const pass = text => { passed++; console.log('PASS: ' + text); };

async function freePort() { return new Promise(resolve => { const s = net.createServer().listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => resolve(p)); }); }); }
async function call(method, url, { auth = worker, body, headers = {} } = {}) {
  const init = { method, headers: { ...auth, ...headers } };
  if (body !== undefined) { init.headers['Content-Type'] = 'application/json'; init.body = JSON.stringify(body); }
  const response = await fetch(base + url, init); const buffer = Buffer.from(await response.arrayBuffer());
  let json = null; try { json = JSON.parse(buffer.toString('utf8')); } catch { }
  return { status: response.status, json, buffer, headers: response.headers };
}
const id = () => crypto.randomUUID();

(async () => {
  assert.ok(fs.existsSync(dll), 'Serveri DLL puudub: ' + dll);
  const port = await freePort(); base = 'http://127.0.0.1:' + port;
  server = spawn('dotnet', [dll], { env: { ...process.env, FS_SERVER_DATA: temp, FS_SERVER_KEY: key, FS_SERVER_ADMIN_KEY: adminKey,
    ASPNETCORE_URLS: base, FS_TIMEZONE: 'Europe/Tallinn', FS_SUGGESTIONS_PER_HOUR: '3' }, stdio: ['ignore', 'pipe', 'pipe'] });
  let log = ''; server.stdout.on('data', d => log += d); server.stderr.on('data', d => log += d);
  for (let i = 0; ; i++) { try { if ((await fetch(base + '/health')).ok) break; } catch { } if (i > 150 || server.exitCode !== null) throw new Error('Server ei käivitunud:\n' + log); await new Promise(r => setTimeout(r, 100)); }

  for (const [name, password] of [['worker', 'worker-password-123'], ['teine', 'teine-password-123']])
    assert.equal((await call('POST', '/api/v1/users', { auth: admin, body: { username: name, role: 'user', enabled: true, password, revision: 0 } })).status, 200);

  const login = await fetch(base + '/api/web/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Origin: base }, body: JSON.stringify({ username: 'teine', password: 'teine-password-123' }) });
  // Sisselogimine kustutab enne vana seansi küpsise (tühi Set-Cookie), seega võetakse viimane.
  const session = await login.json(); const cookie = login.headers.getSetCookie().at(-1).split(';')[0];
  let r;
  {
    const db = new DatabaseSync(path.join(temp, 'shared.sqlite'));
    const columns = db.prepare("SELECT name FROM pragma_table_info('usage_events')").all().map(c => c.name);
    const index = db.prepare("SELECT sql FROM sqlite_master WHERE name='idx_usage_event_id'").get();
    const oldRows = db.prepare("SELECT COUNT(*) n FROM usage_events WHERE user='vana' AND event_id IS NULL").get().n;
    db.close();
    assert.ok(columns.includes('event_id')); assert.match(index.sql, /UNIQUE/); assert.equal(oldRows, 1);
    pass('Vana usage_events tabel sai veeru event_id (UNIQUE indeks), vana rida jäi alles');
  }
  // Kasutusandmed: vastuvõtt (/api/v1), kokkuvõte ja kustutamine ainult adminile
  const ago = (days, ms = 0) => new Date(Date.now() - days * 86400000 - ms).toISOString();
  const ev = (kind, name, extra = {}) => ({ at: ago(0, 60000), session: 'sess-1', kind, name, ...extra });
  const batch = { clientId: 'pc-1', appVersion: '2.7.32', anonymous: false, events: [
    ev('session', 'start'), ev('page', 'Calculaator', { value: 60000 }), ev('action', 'BtnNestAuto', { page: 'Calculaator' }), ev('action', 'BtnNestAuto', { page: 'Calculaator' }),
    ...[1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map(n => ev('timing', 'nesting', { value: n * 1000 })),
    ev('error', 'InvalidOperationException', { detail: 'Ei saanud avada C:\\Joonised\\Kärcher\\osa_2TK.dxf ega \\\\nas\\tööd\\x.fsp – faili kliendile.xlsx' }),
    ev('session', 'end', { value: 120000 }),
    ev('nonsense', 'x'), ev('action', 'x'.repeat(121)), { ...ev('action', 'Tulevik'), at: new Date(Date.now() + 3 * 86400000).toISOString() }, { ...ev('action', 'Vana'), at: ago(100) }, ev('session', 'paus')] };
  r = await call('POST', '/api/v1/usage', { body: batch }); assert.equal(r.status, 200); assert.deepEqual(r.json, { accepted: 16, rejected: 5 });
  r = await call('POST', '/api/v1/usage', { auth: other, body: { clientId: 'pc-2', appVersion: '2.7.31', anonymous: true, events: [{ ...ev('action', 'BtnVana'), at: ago(60) }, { ...ev('page', 'Seaded', { value: 1000 }), session: 'sess-2' }] } });
  assert.deepEqual(r.json, { accepted: 2, rejected: 0 }); pass('Kasutusandmed vastu võetud; vigased sündmused jäetakse vahele');
  assert.equal((await call('POST', '/api/v1/usage', { body: { ...batch, clientId: '' } })).status, 400);
  assert.equal((await call('POST', '/api/v1/usage', { body: { ...batch, events: Array.from({ length: 501 }, () => ev('action', 'A')) } })).status, 400);
  assert.equal((await call('POST', '/api/v1/usage', { auth: {} , body: batch })).status, 401); pass('Puuduv clientId, üle 500 sündmuse ja autentimata päring lükatakse tagasi');
  assert.equal((await call('GET', '/api/v1/usage/summary')).status, 403);
  assert.equal((await call('GET', '/api/web/usage/summary', { auth: { Cookie: cookie } })).status, 403); pass('Kokkuvõte ainult administraatorile');
  r = await call('GET', '/api/v1/usage/summary', { auth: admin }); assert.equal(r.status, 200); let u = r.json;
  assert.deepEqual(u.totals, { events: 17, users: 2, sessions: 2, clients: 1 });
  assert.equal(u.perDay.reduce((a, d) => a + d.events, 0), 17); assert.equal(u.pages[0].name, 'Calculaator'); assert.equal(u.pages[0].totalMs, 60000);
  assert.deepEqual(u.actions[0], { name: 'BtnNestAuto', page: 'Calculaator', count: 2, users: 1 });
  assert.deepEqual(u.timings[0], { name: 'nesting', count: 10, avgMs: 5500, p90Ms: 9000, maxMs: 10000 });
  assert.equal(u.errors[0].count, 1); assert.doesNotMatch(u.errors[0].lastDetail, /Joonised|osa_2TK|x\.fsp|kliendile\.xlsx/); assert.match(u.errors[0].lastDetail, /^Ei saanud avada <fail>/);
  assert.deepEqual(u.users.map(x => x.user).sort(), ['anonüümne', 'worker']); assert.equal(u.users.find(x => x.user === 'worker').version, '2.7.32');
  assert.deepEqual(u.versions.map(v => [v.version, v.clients]), [['2.7.32', 1], ['2.7.31', 0]]); assert.deepEqual(u.unused, ['BtnVana']);
  pass('Kokkuvõte: kokku, päevad, lehed, nupud, ajamõõdud (p90), vead ilma failinimedeta, versioonid, kasutajad, kasutamata nupud');
  r = await call('GET', '/api/v1/usage/summary?user=worker&version=2.7.32', { auth: admin }); assert.equal(r.json.totals.users, 1); assert.equal(r.json.totals.events, 16);
  r = await call('GET', '/api/v1/usage/summary?from=' + ago(70).slice(0, 10), { auth: admin }); assert.equal(r.json.totals.events, 18); assert.deepEqual(r.json.unused, []);
  assert.equal((await call('GET', '/api/v1/usage/summary?from=eile', { auth: admin })).status, 400); pass('Kokkuvõtte filtrid ja periood');
  // Sündmuse tunnus: sama pakk uuesti (vastus kadus) ei loe sündmusi kaks korda; korduv loetakse vastuvõetuks.
  const ids = [id(), id(), id()], withIds = { clientId: 'pc-1', appVersion: '2.7.32', anonymous: false,
    events: ids.map(eventId => ({ ...ev('action', 'BtnKordus', { page: 'Calculaator' }), id: eventId })) };
  r = await call('POST', '/api/v1/usage', { body: withIds }); assert.deepEqual(r.json, { accepted: 3, rejected: 0 });
  r = await call('POST', '/api/v1/usage', { body: withIds }); assert.deepEqual(r.json, { accepted: 3, rejected: 0 });
  r = await call('POST', '/api/v1/usage', { body: { ...withIds, events: [...withIds.events.slice(1), { ...withIds.events[0], id: id() }, { ...ev('action', 'BtnKordus'), id: 'x'.repeat(65) }] } });
  assert.deepEqual(r.json, { accepted: 3, rejected: 1 });
  r = await call('GET', '/api/v1/usage/summary', { auth: admin }); assert.equal(r.json.totals.events, 21); assert.equal(r.json.actions.find(a => a.name === 'BtnKordus').count, 4);
  pass('Korduvalt saadetud sündmused (sama id) salvestatakse üks kord; liiga pikk id lükatakse tagasi');
  const tomorrow = new Date(Date.now() + 2 * 86400000).toISOString().slice(0, 10);
  assert.equal((await call('DELETE', '/api/v1/usage?before=' + tomorrow)).status, 403);
  assert.equal((await call('DELETE', '/api/v1/usage', { auth: admin })).status, 400);
  r = await call('DELETE', '/api/v1/usage?before=' + ago(30).slice(0, 10), { auth: admin }); assert.deepEqual(r.json, { deleted: 2 });
  r = await call('DELETE', '/api/v1/usage?before=' + tomorrow, { auth: admin }); assert.deepEqual(r.json, { deleted: 21 });
  assert.equal((await call('GET', '/api/v1/usage/summary', { auth: admin })).json.totals.events, 0); pass('Vanemate kasutusandmete kustutamine ainult adminile');

  // Ettepanekud: kõik näevad, hääletus, autor muudab kuni „Uus”, admin staatus ja vastus
  const s1 = id();
  r = await call('POST', '/api/v1/suggestions', { body: { id: s1, title: 'Lisa tume teema', text: 'Rida 1\nRida 2', category: 'ui', page: 'Seaded', appVersion: '2.7.32' } });
  assert.equal(r.status, 200); assert.equal(r.json.number, 1); assert.equal(r.json.votes, 1); assert.equal(r.json.votedByMe, true); assert.equal(r.json.status, 'new'); assert.equal(r.json.author, 'worker'); assert.equal(r.json.text, 'Rida 1\nRida 2');
  assert.equal((await call('POST', '/api/v1/suggestions', { body: { id: s1, title: 'Lisa tume teema', category: 'ui' } })).json.number, 1);
  assert.equal((await call('POST', '/api/v1/suggestions', { auth: other, body: { id: s1, title: 'Võõras', category: 'ui' } })).status, 409); pass('Ettepanek #1; sama id uuesti on idempotentne, teise autoriga 409');
  r = await call('POST', '/api/v1/suggestions', { auth: other, body: { title: 'Nesting jookseb kokku', category: 'bug' } }); const s2 = r.json.id; assert.equal(r.json.number, 2);
  assert.equal((await call('POST', '/api/v1/suggestions', { body: { title: 'ab', category: 'ui' } })).status, 400);
  assert.equal((await call('POST', '/api/v1/suggestions', { body: { title: 'Kategooria', category: 'muu' } })).status, 400);
  assert.equal((await call('POST', '/api/v1/suggestions', { body: { title: 'Pikk', text: 'x'.repeat(4001) } })).status, 400);
  assert.equal((await call('POST', '/api/v1/suggestions', { body: { title: 'Rida\nkaks' } })).status, 400); pass('Ettepaneku pealkiri, kategooria ja pikkus kontrollitakse');
  r = await call('POST', '/api/v1/suggestions/' + s1 + '/vote', { auth: other, body: { vote: true } }); assert.deepEqual(r.json, { votes: 2, votedByMe: true });
  r = await call('POST', '/api/v1/suggestions/' + s1 + '/vote', { auth: other, body: { vote: true } }); assert.deepEqual(r.json, { votes: 2, votedByMe: true });
  assert.equal((await call('POST', '/api/v1/suggestions/' + id() + '/vote', { body: { vote: true } })).status, 404);
  r = await call('GET', '/api/v1/suggestions', { auth: other }); assert.deepEqual(r.json.map(s => [s.number, s.votes, s.votedByMe]), [[1, 2, true], [2, 1, true]]); pass('Üks hääl kasutaja kohta; enim hääli eespool');
  assert.deepEqual((await call('GET', '/api/v1/suggestions?mine=true')).json.map(s => s.number), [1]);
  assert.deepEqual((await call('GET', '/api/v1/suggestions?status=done')).json, []);
  assert.equal((await call('GET', '/api/v1/suggestions?status=valmis')).status, 400); pass('Filtrid „Ainult minu” ja staatus');
  assert.equal((await call('PUT', '/api/v1/suggestions/' + s2, { body: { title: 'Muudan võõrast' } })).status, 403);
  assert.equal((await call('PUT', '/api/v1/suggestions/' + s1, { body: { status: 'done' } })).status, 403);
  r = await call('PUT', '/api/v1/suggestions/' + s1, { body: { title: 'Lisa tume teema kõigile vaadetele' } }); assert.equal(r.status, 200); assert.equal(r.json.text, 'Rida 1\nRida 2'); assert.equal(r.json.category, 'ui');
  r = await call('PUT', '/api/v1/suggestions/' + s1, { auth: admin, body: { status: 'planned', adminReply: 'Tuleb 2.8-s.' } });
  assert.equal(r.json.status, 'planned'); assert.equal(r.json.adminReply, 'Tuleb 2.8-s.'); assert.equal(r.json.repliedBy, 'integration'); assert.ok(r.json.repliedAt);
  assert.equal((await call('PUT', '/api/v1/suggestions/' + s1, { body: { text: 'hiljem' } })).status, 403);
  assert.equal((await call('DELETE', '/api/v1/suggestions/' + s1)).status, 403); pass('Autor muudab ainult staatusega „Uus”; admin muudab staatust ja vastab');
  assert.equal((await call('DELETE', '/api/v1/suggestions/' + s2, { auth: other })).status, 200);
  assert.equal((await call('DELETE', '/api/v1/suggestions/' + s2, { auth: other })).status, 404);
  r = await call('POST', '/api/v1/suggestions/' + s1 + '/vote', { auth: other, body: { vote: false } }); assert.deepEqual(r.json, { votes: 1, votedByMe: false });
  assert.equal((await call('PUT', '/api/v1/suggestions/' + s1, { auth: admin, body: { status: 'done' } })).status, 200);
  assert.equal((await call('POST', '/api/web/suggestions', { auth: { Cookie: cookie }, body: { title: 'Veebist' } })).status, 403);
  r = await call('POST', '/api/web/suggestions', { auth: { Cookie: cookie, Origin: base, 'X-Calculaator-CSRF': session.csrf }, body: { title: 'Veebist ettepanek', category: 'feature' } });
  assert.equal(r.json.number, 3); assert.equal(r.json.author, 'teine');
  r = await call('GET', '/api/web/suggestions', { auth: { Cookie: cookie } }); assert.deepEqual(r.json.map(s => [s.number, s.status]), [[3, 'new'], [1, 'done']]);
  pass('Autor kustutab oma uue ettepaneku; numbrit ei kasutata uuesti; veebis CSRF; lahtised enne tehtuid');
  assert.equal((await call('DELETE', '/api/v1/suggestions/' + s1, { auth: admin })).status, 200); pass('Administraator kustutab iga ettepaneku');
  // Piir uutele ettepanekutele (testis FS_SUGGESTIONS_PER_HOUR=3): worker lõi juba ühe (s1, kustutatud – loeb ikka); korduv saatmine ei loe.
  const s4 = id();
  assert.equal((await call('POST', '/api/v1/suggestions', { body: { id: s4, title: 'Teine minult' } })).status, 200);
  assert.equal((await call('POST', '/api/v1/suggestions', { body: { title: 'Kolmas minult' } })).status, 200);
  assert.equal((await call('POST', '/api/v1/suggestions', { body: { id: s4, title: 'Teine minult' } })).status, 200);
  r = await call('POST', '/api/v1/suggestions', { body: { title: 'Neljas minult' } }); assert.equal(r.status, 429); assert.match(r.json.error, /Liiga palju uusi ettepanekuid/);
  assert.equal((await call('POST', '/api/v1/suggestions', { auth: other, body: { title: 'Teise kasutaja oma' } })).status, 200);
  pass('Uute ettepanekute piir kasutaja kohta tunnis (429 eestikeelse teatega); korduv saatmine ja teine kasutaja ei loe');
  console.log(passed + ' kontrolli läbitud.');
})().catch(error => { console.error(error); process.exitCode = 1; }).finally(() => {
  if (server && server.exitCode === null) server.kill();
  // Koristus ainult testi enda ajutises kaustas.
  if (path.basename(temp).startsWith('CalculaatorFeedbackTest-')) fs.rmSync(temp, { recursive: true, force: true });
});
