// Jüri 10.11: jäägilao API (/api/v1/remnants ja /api/web/remnants) integratsioonitest päris serveriga (loopback HTTP, ajutine andmekaust).
// Käivitus: node tests/server-remnants.test.cjs [Calculaator.Server.dll]  (vaikimisi bin/Release/net8.0). Vajab Node 18+ ja dotnet 8.
const fs = require('node:fs'), os = require('node:os'), path = require('node:path'), crypto = require('node:crypto'), net = require('node:net');
const assert = require('node:assert/strict'), { spawn } = require('node:child_process');
const dll = path.resolve(process.argv[2] || path.join(__dirname, '../src/Calculaator.Server/bin/Release/net8.0/Calculaator.Server.dll'));
const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'CalculaatorRemnantsTest-'));
const key = crypto.randomBytes(24).toString('hex'), adminKey = crypto.randomBytes(24).toString('hex');
const adminPassword = crypto.randomBytes(12).toString('hex'), salt = crypto.randomBytes(24);
fs.writeFileSync(path.join(temp, 'server.auth.json'), JSON.stringify({ Username: 'integration', Salt: salt.toString('base64'),
  Hash: crypto.pbkdf2Sync(adminPassword, salt, 100000, 32, 'sha256').toString('base64'), Iterations: 100000 }));
const basic = (u, p) => ({ Authorization: 'Basic ' + Buffer.from(u + ':' + p).toString('base64') });
const admin = basic('integration', adminPassword), worker = basic('worker', 'worker-password-123'), other = basic('teine', 'teine-password-123');
let base, server, passed = 0;
const pass = text => { passed++; console.log('PASS: ' + text); };

async function freePort() { return new Promise(resolve => { const s = net.createServer().listen(0, '127.0.0.1', () => { const p = s.address().port; s.close(() => resolve(p)); }); }); }
async function call(method, url, { auth = worker, body, headers = {} } = {}) {
  const init = { method, headers: { ...auth, ...headers } };
  if (body !== undefined) { init.headers['Content-Type'] = 'application/json'; init.body = JSON.stringify(body); }
  const response = await fetch(base + url, init); const text = await response.text();
  let json = null; try { json = JSON.parse(text); } catch { }
  return { status: response.status, json };
}
const id = () => crypto.randomUUID();
const remnant = (extra = {}) => ({ id: id(), materialKey: 'S355-5', materialName: '5 mm S355', thicknessMm: 5, widthMm: 1500, heightMm: 2900, weightKg: 170.7,
  sourceProject: 'Kärcher kiik', sourceBatch: 'Partii 1', sourceSheet: 2, sourceKey: 'abc123', location: 'riiul 3', ...extra });

(async () => {
  assert.ok(fs.existsSync(dll), 'Serveri DLL puudub: ' + dll);
  const port = await freePort(); base = 'http://127.0.0.1:' + port;
  server = spawn('dotnet', [dll], { env: { ...process.env, FS_SERVER_DATA: temp, FS_SERVER_KEY: key, FS_SERVER_ADMIN_KEY: adminKey, ASPNETCORE_URLS: base, FS_TIMEZONE: 'Europe/Tallinn' },
    stdio: ['ignore', 'pipe', 'pipe'] });
  let log = ''; server.stdout.on('data', d => log += d); server.stderr.on('data', d => log += d);
  for (let i = 0; ; i++) { try { if ((await fetch(base + '/health')).ok) break; } catch { } if (i > 150 || server.exitCode !== null) throw new Error('Server ei käivitunud:\n' + log); await new Promise(r => setTimeout(r, 100)); }
  for (const [name, password] of [['worker', 'worker-password-123'], ['teine', 'teine-password-123']])
    assert.equal((await call('POST', '/api/v1/users', { auth: admin, body: { username: name, role: 'user', enabled: true, password, revision: 0 } })).status, 200);

  assert.equal((await call('GET', '/api/v1/remnants', { auth: {} })).status, 401); pass('Autentimata päring lükatakse tagasi');
  assert.deepEqual((await call('GET', '/api/v1/remnants')).json, []); pass('Tühi ladu');

  // Loomine: number serverist, pikem külg ees, autor päringust
  const a = remnant();
  let r = await call('POST', '/api/v1/remnants', { body: a });
  assert.equal(r.status, 200); assert.equal(r.json.id, a.id); assert.equal(r.json.number, 'J-0001'); assert.equal(r.json.author, 'worker');
  assert.equal(r.json.widthMm, 2900); assert.equal(r.json.heightMm, 1500); assert.equal(r.json.status, 'laos'); assert.equal(r.json.revision, 1);
  assert.equal(r.json.location, 'riiul 3'); assert.equal(r.json.sourceSheet, 2); assert.equal(r.json.pending, undefined);
  pass('Uus jääk: J-0001, pikem külg ees (2900×1500), autor = kasutaja, staatus laos');
  r = await call('POST', '/api/v1/remnants', { body: a });
  assert.equal(r.status, 200); assert.equal(r.json.number, 'J-0001'); assert.equal((await call('GET', '/api/v1/remnants')).json.length, 1);
  pass('Sama id-ga korduv saatmine (võrguta salvestatud jääk) on idempotentne');
  assert.equal((await call('POST', '/api/v1/remnants', { auth: other, body: a })).status, 409); pass('Sama id teise kasutajaga = 409');
  const b = remnant({ materialKey: 'AW5754-3', materialName: '3 mm AW5754', thicknessMm: 3, widthMm: 800, heightMm: 600, location: 'Õue riiul', sourceProject: 'Müür' });
  r = await call('POST', '/api/v1/remnants', { auth: { 'X-FS-Key': key, 'X-FS-User': 'J%C3%BCri' }, body: b });
  assert.equal(r.status, 200); assert.equal(r.json.number, 'J-0002'); assert.equal(r.json.author, 'Jüri'); pass('Võtmega ühendus: autor X-FS-User päisest, järgmine number');
  const c = remnant({ id: undefined, widthMm: 400, heightMm: 400 });
  r = await call('POST', '/api/v1/remnants', { body: c }); assert.equal(r.status, 200); assert.match(r.json.id, /^[0-9a-f-]{36}$/); assert.equal(r.json.number, 'J-0003');
  const cId = r.json.id; pass('Tunnuseta jääk saab serveri GUID-i');

  // Valideerimine
  for (const bad of [{ widthMm: 0 }, { heightMm: -5 }, { widthMm: 25000 }, { status: 'olemas' }, { location: 'x'.repeat(201) }, { location: 'a\u0001b' }, { id: 'abc' }, { thicknessMm: -1 }])
    assert.equal((await call('POST', '/api/v1/remnants', { body: remnant(bad) })).status, 400, JSON.stringify(bad));
  pass('Vigased mõõdud, staatus, tekst ja id lükatakse tagasi');

  // Nimekiri ja filtrid
  r = await call('GET', '/api/v1/remnants'); assert.deepEqual(r.json.map(x => x.number), ['J-0003', 'J-0002', 'J-0001']);
  r = await call('GET', '/api/v1/remnants?material=s355-5'); assert.deepEqual(r.json.map(x => x.number), ['J-0003', 'J-0001']);
  r = await call('GET', '/api/v1/remnants?thickness=3'); assert.deepEqual(r.json.map(x => x.number), ['J-0002']);
  r = await call('GET', '/api/v1/remnants?thickness=5,0'); assert.equal(r.json.length, 2);
  r = await call('GET', '/api/v1/remnants?search=%C3%95UE'); assert.deepEqual(r.json.map(x => x.number), ['J-0002']);
  r = await call('GET', '/api/v1/remnants?search=m%C3%BC%C3%BCr'); assert.deepEqual(r.json.map(x => x.number), ['J-0002']);
  assert.equal((await call('GET', '/api/v1/remnants?status=bogus')).status, 400); assert.equal((await call('GET', '/api/v1/remnants?thickness=paks')).status, 400);
  pass('Nimekiri uuemad ees; filter materjal (tõstutundetu), paksus, otsing täpitähtedega; vigane filter 400');

  // Staatus ja asukoht (iga kasutaja)
  r = await call('PUT', '/api/v1/remnants/' + a.id, { auth: other, body: { status: 'kasutatud', usedProject: 'Uus töö' } });
  assert.equal(r.status, 200); assert.equal(r.json.status, 'kasutatud'); assert.equal(r.json.usedProject, 'Uus töö'); assert.ok(r.json.usedAt.length > 0);
  assert.equal(r.json.modifiedBy, 'teine'); assert.equal(r.json.revision, 2); assert.equal(r.json.location, 'riiul 3');
  pass('Teine kasutaja märgib jäägi kasutatuks (töö, aeg, muutja); asukoht jääb');
  r = await call('GET', '/api/v1/remnants?status=laos'); assert.deepEqual(r.json.map(x => x.number), ['J-0003', 'J-0002']); pass('Staatuse filter');
  r = await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'laos' } });
  assert.equal(r.json.status, 'laos'); assert.equal(r.json.usedAt, ''); assert.equal(r.json.usedProject, ''); pass('Tagasi lattu tühjendab kasutamise');
  r = await call('PUT', '/api/v1/remnants/' + a.id, { body: { location: ' riiul 5 ' } }); assert.equal(r.json.location, 'riiul 5'); assert.equal(r.json.status, 'laos'); pass('Asukoha muutmine (kärbitud)');
  assert.equal((await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'kadunud' } })).status, 400);
  assert.equal((await call('PUT', '/api/v1/remnants/' + id(), { body: { status: 'laos' } })).status, 404);
  assert.equal((await call('PUT', '/api/v1/remnants/abc', { body: { status: 'laos' } })).status, 400);
  pass('Vigane staatus 400, tundmatu jääk 404, vigane id 400');

  // Ülevaatus 10.11: mitte „viimane kirjutaja võidab” – oodatud versioon ja lubatud üleminekud (reserveering töö kaupa)
  r = await call('GET', '/api/v1/remnants?search=J-0001'); let rev = r.json[0].revision;
  r = await call('PUT', '/api/v1/remnants/' + a.id, { body: { location: 'riiul 6', expectedRevision: rev - 1 } });
  assert.equal(r.status, 409); assert.match(r.json.error, /muudeti vahepeal/); assert.equal(r.json.remnant.location, 'riiul 5'); pass('Vana versiooniga muudatus = 409 koos praeguse kirjega');
  r = await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'reserveeritud', job: 'Töö A #aaaaaa', expectedRevision: rev } });
  assert.equal(r.status, 200); assert.equal(r.json.reservedFor, 'Töö A #aaaaaa'); assert.equal(r.json.revision, rev + 1); pass('Reserveerimine töö nimel (reservedFor)');
  r = await call('PUT', '/api/v1/remnants/' + a.id, { auth: other, body: { status: 'reserveeritud', job: 'Töö B #bbbbbb' } });
  assert.equal(r.status, 409); assert.match(r.json.error, /teise töö reserveeringus/); pass('Teise töö reserveeringus jääki ei saa teine töö reserveerida');
  assert.equal((await call('PUT', '/api/v1/remnants/' + a.id, { auth: other, body: { status: 'kasutatud', usedProject: 'B', job: 'Töö B #bbbbbb' } })).status, 409);
  assert.equal((await call('PUT', '/api/v1/remnants/' + a.id, { auth: other, body: { status: 'laos', job: 'Töö B #bbbbbb' } })).status, 409);
  pass('Teine töö ei saa teise reserveeringut kasutada ega lattu tagasi panna');
  assert.equal((await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'reserveeritud', job: 'Töö A #aaaaaa' } })).status, 200); pass('Sama töö reserveering uuesti on lubatud');
  r = await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'kasutatud', usedProject: 'Töö A', job: 'Töö A #aaaaaa' } });
  assert.equal(r.status, 200); assert.equal(r.json.status, 'kasutatud'); assert.equal(r.json.reservedFor, ''); assert.equal(r.json.usedProject, 'Töö A'); pass('Oma reserveering kasutatuks (reserveering tühjaks)');
  assert.equal((await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'kasutatud', usedProject: 'Töö C', job: 'Töö C #cccccc' } })).status, 409);
  assert.equal((await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'reserveeritud', job: 'Töö C #cccccc' } })).status, 409);
  assert.equal((await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'laos', job: 'Töö A #aaaaaa' } })).status, 409);
  pass('Kasutatud jääki ei saa uuesti kasutada, reserveerida ega töö nimel lattu tagasi panna');
  r = await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'laos' } }); assert.equal(r.status, 200); assert.equal(r.json.status, 'laos');
  pass('Käsitsi parandus (töö tunnuseta, nt veeb) paneb kasutatud jäägi lattu tagasi');
  assert.equal((await call('PUT', '/api/v1/remnants/' + a.id, { body: { status: 'reserveeritud', job: 'x'.repeat(301) } })).status, 400); pass('Liiga pikk töö tunnus 400');

  // Kustutamine: ainult administraator
  r = await call('DELETE', '/api/v1/remnants/' + cId); assert.equal(r.status, 403); assert.match(r.json.error, /administraator/);
  assert.equal((await call('DELETE', '/api/v1/remnants/' + cId, { auth: admin })).status, 200);
  assert.equal((await call('DELETE', '/api/v1/remnants/' + cId, { auth: admin })).status, 404);
  r = await call('POST', '/api/v1/remnants', { body: remnant() }); assert.equal(r.json.number, 'J-0004', 'kustutatud number ei tule tagasi');
  pass('Kustutab ainult administraator; kustutatud jäägi numbrit ei anta uuesti');

  // Brauseri seanss: sama API /api/web all, CSRF nõutud
  const login = await fetch(base + '/api/web/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Origin: base }, body: JSON.stringify({ username: 'teine', password: 'teine-password-123' }) });
  const session = await login.json(); const cookie = login.headers.getSetCookie().at(-1).split(';')[0];
  r = await call('GET', '/api/web/remnants?status=laos', { auth: { Cookie: cookie } }); assert.equal(r.status, 200); assert.equal(r.json.length, 3);
  assert.equal((await call('PUT', '/api/web/remnants/' + b.id, { auth: { Cookie: cookie }, body: { status: 'maha kantud' } })).status, 403);
  r = await call('PUT', '/api/web/remnants/' + b.id, { auth: { Cookie: cookie, Origin: base, 'X-Calculaator-CSRF': session.csrf }, body: { status: 'maha kantud' } });
  assert.equal(r.status, 200); assert.equal(r.json.status, 'maha kantud'); assert.equal(r.json.modifiedBy, 'teine');
  assert.equal((await call('DELETE', '/api/web/remnants/' + b.id, { auth: { Cookie: cookie, Origin: base, 'X-Calculaator-CSRF': session.csrf } })).status, 403);
  pass('Veebiseanss: lugemine, CSRF-kaitse, maha kandmine, kustutamine ainult adminile');

  console.log(passed + ' kontrolli läbitud.');
})().catch(error => { console.error(error); process.exitCode = 1; }).finally(() => {
  if (server && server.exitCode === null) server.kill();
  if (path.basename(temp).startsWith('CalculaatorRemnantsTest-')) fs.rmSync(temp, { recursive: true, force: true });
});
