// Ühiste tööde (/projects) ja pakkumiste (/quotes) API integratsioonitest päris serveriga (loopback HTTP, ajutine andmekaust).
// Käivitus: node tests/server-projects.test.cjs [Calculaator.Server.dll]  (vaikimisi bin/Release/net8.0). Vajab Node 18+ ja dotnet 8.
const fs = require('node:fs'), os = require('node:os'), path = require('node:path'), crypto = require('node:crypto'), net = require('node:net');
const assert = require('node:assert/strict'), { spawn } = require('node:child_process');
const dll = path.resolve(process.argv[2] || path.join(__dirname, '../src/Calculaator.Server/bin/Release/net8.0/Calculaator.Server.dll'));
const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'CalculaatorProjectsTest-'));
const projectsDir = path.join(temp, 'Projektid');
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
  const response = await fetch(base + url, init); const buffer = Buffer.from(await response.arrayBuffer());
  let json = null; try { json = JSON.parse(buffer.toString('utf8')); } catch { }
  return { status: response.status, json, buffer, headers: response.headers };
}
const id = () => crypto.randomUUID();
const content = text => Buffer.from(text, 'utf8').toString('base64');

(async () => {
  assert.ok(fs.existsSync(dll), 'Serveri DLL puudub: ' + dll);
  const port = await freePort(); base = 'http://127.0.0.1:' + port;
  server = spawn('dotnet', [dll], { env: { ...process.env, FS_SERVER_DATA: temp, FS_PROJECTS_DIR: projectsDir, FS_SERVER_KEY: key, FS_SERVER_ADMIN_KEY: adminKey,
    ASPNETCORE_URLS: base, FS_TIMEZONE: 'Europe/Tallinn' }, stdio: ['ignore', 'pipe', 'pipe'] });
  let log = ''; server.stdout.on('data', d => log += d); server.stderr.on('data', d => log += d);
  for (let i = 0; ; i++) { try { if ((await fetch(base + '/health')).ok) break; } catch { } if (i > 150 || server.exitCode !== null) throw new Error('Server ei käivitunud:\n' + log); await new Promise(r => setTimeout(r, 100)); }

  for (const [name, password] of [['worker', 'worker-password-123'], ['teine', 'teine-password-123']])
    assert.equal((await call('POST', '/api/v1/users', { auth: admin, body: { username: name, role: 'user', enabled: true, password, revision: 0 } })).status, 200);
  assert.equal((await call('GET', '/api/v1/projects', { auth: {} })).status, 401); pass('Autentimata päring lükatakse tagasi');
  assert.deepEqual((await call('GET', '/api/v1/projects')).json, []); pass('Tühi tööde nimekiri');

  // Loomine, failinimi, versioon
  const p1 = id();
  let r = await call('PUT', '/api/v1/projects/' + p1, { body: { name: 'Kärcher: kiik/2', client: 'Õun OÜ', summary: '2 lehte', revision: 0, contentBase64: content('esimene') } });
  assert.equal(r.status, 200); assert.deepEqual(r.json, { id: p1, revision: 1 });
  const firstName = 'Kärcher_ kiik_2__' + p1.replace(/-/g, '').slice(0, 8) + '.fsp';
  assert.equal(fs.readFileSync(path.join(projectsDir, firstName), 'utf8'), 'esimene'); pass('Töö loodud, fail ' + firstName);
  r = await call('PUT', '/api/v1/projects/' + p1, { auth: other, body: { name: 'X', revision: 0, contentBase64: content('võõras') } });
  assert.equal(r.status, 409); assert.equal(r.json.modifiedBy, 'worker'); assert.equal(r.json.revision, 1); pass('Vana versiooniga salvestus annab 409 ja muutja');
  r = await call('GET', '/api/v1/projects/' + p1 + '/file', { auth: other });
  assert.equal(r.status, 200); assert.equal(r.buffer.toString('utf8'), 'esimene'); assert.equal(r.headers.get('x-revision'), '1'); pass('Faili allalaadimine ja X-Revision');
  r = await call('GET', '/api/v1/projects');
  assert.equal(r.json[0].author, 'worker'); assert.equal(r.json[0].client, 'Õun OÜ'); assert.equal(r.json[0].sizeBytes, 7); assert.equal(r.json[0].lock, null); pass('Nimekirja väljad');

  // Lukk
  r = await call('POST', '/api/v1/projects/' + p1 + '/lock', { body: { machine: 'TOOARVUTI-1' } });
  assert.equal(r.status, 200); assert.equal(r.json.lock.user, 'worker'); assert.equal(r.json.lock.machine, 'TOOARVUTI-1');
  r = await call('POST', '/api/v1/projects/' + p1 + '/lock', { auth: other, body: { machine: 'PC2' } });
  assert.equal(r.status, 423); assert.equal(r.json.lock.user, 'worker'); pass('Teise kasutaja lukk annab 423');
  r = await call('PUT', '/api/v1/projects/' + p1, { auth: other, body: { name: 'X', revision: 1, contentBase64: content('võõras') } });
  assert.equal(r.status, 423); pass('Lukus tööd ei saa teine kasutaja salvestada');
  r = await call('PUT', '/api/v1/projects/' + p1, { body: { name: 'Kärcher: kiik/2', client: 'Õun OÜ', summary: '', revision: 1, contentBase64: content('teine') } });
  assert.equal(r.status, 200); assert.equal(r.json.revision, 2);
  assert.equal(fs.readFileSync(path.join(projectsDir, firstName + '.bak'), 'utf8'), 'esimene'); pass('Luku hoidja salvestab, eelmine versioon .bak');
  assert.equal((await call('POST', '/api/v1/projects/' + p1 + '/lock')).status, 200); pass('Sama kasutaja uuendab lukku (tühi keha)');
  assert.equal((await call('POST', '/api/v1/projects/' + p1 + '/unlock', { auth: other })).status, 403); pass('Mitte-hoidja ei saa lukku vabastada');
  assert.equal((await call('POST', '/api/v1/projects/' + p1 + '/unlock', { auth: admin })).status, 200); pass('Administraator vabastab luku');
  assert.equal((await call('POST', '/api/v1/projects/' + id() + '/unlock')).status, 200); pass('Tundmatu töö vabastus = 200');
  assert.equal((await call('POST', '/api/v1/projects/' + id() + '/lock')).status, 404); pass('Tundmatu töö lukk = 404');

  // Ümbernimetamine: fail saab uue nime, andmed ei kao
  r = await call('PUT', '/api/v1/projects/' + p1, { auth: other, body: { name: 'Uus nimi', client: '', summary: '', revision: 2, contentBase64: content('kolmas') } });
  assert.equal(r.status, 200);
  const renamed = 'Uus nimi__' + p1.replace(/-/g, '').slice(0, 8) + '.fsp';
  assert.equal(fs.readFileSync(path.join(projectsDir, renamed), 'utf8'), 'kolmas'); assert.equal(fs.readFileSync(path.join(projectsDir, renamed + '.bak'), 'utf8'), 'teine');
  assert.ok(!fs.existsSync(path.join(projectsDir, firstName))); pass('Ümbernimetamine viib faili ja .bak-i uue nime alla');

  // Allalaadimine salvestuse ajal (ka ümbernimetamisel): alati 200 ja sisu vastab X-Revision päisele – mitte 404 ega teise versiooni fail.
  const p4 = id(), big = n => content(('v' + n + ':').padEnd(2 * 1024 * 1024, String(n % 10)));
  assert.equal((await call('PUT', '/api/v1/projects/' + p4, { body: { name: 'Samaaegne', revision: 0, contentBase64: big(1) } })).status, 200);
  const seen = [];
  for (let rev = 1; rev <= 4; rev++) {
    const [save, ...reads] = await Promise.all([
      call('PUT', '/api/v1/projects/' + p4, { body: { name: rev % 2 ? 'Samaaegne uus' : 'Samaaegne', revision: rev, contentBase64: big(rev + 1) } }),
      call('GET', '/api/v1/projects/' + p4 + '/file'), call('GET', '/api/v1/projects/' + p4 + '/file')]);
    assert.equal(save.status, 200); seen.push(...reads);
  }
  for (const d of seen) { assert.equal(d.status, 200); assert.ok(d.buffer.toString('utf8', 0, 8).startsWith('v' + d.headers.get('x-revision') + ':'), 'sisu ja versioon ei klapi'); }
  assert.deepEqual(fs.readdirSync(projectsDir).filter(f => f.startsWith('Samaaegne')).sort(),
    ['Samaaegne__' + p4.replace(/-/g, '').slice(0, 8) + '.fsp', 'Samaaegne__' + p4.replace(/-/g, '').slice(0, 8) + '.fsp.bak']);
  pass('Allalaadimine salvestuse ajal: fail ja versioon alati kokku sobivad, vana nime failid koristatud');

  // Valideerimine
  assert.equal((await call('PUT', '/api/v1/projects/abc', { body: { name: 'x', revision: 0, contentBase64: content('x') } })).status, 400);
  assert.equal((await call('GET', '/api/v1/projects/..%2F..%2Fserver.auth.json/file')).status >= 400, true);
  assert.equal((await call('PUT', '/api/v1/projects/' + id(), { body: { name: '', revision: 0, contentBase64: content('x') } })).status, 400);
  assert.equal((await call('PUT', '/api/v1/projects/' + id(), { body: { name: 'a\u0001', revision: 0, contentBase64: content('x') } })).status, 400);
  assert.equal((await call('PUT', '/api/v1/projects/' + id(), { body: { name: 'a', revision: 0, contentBase64: '%%%' } })).status, 400);
  assert.equal((await call('PUT', '/api/v1/projects/' + id(), { body: { name: 'a', revision: 3, contentBase64: content('x') } })).status, 404);
  pass('Vigane id, nimi, base64 ja olematu versioon lükatakse tagasi');

  // Võtmega ühendus: autor päisest X-FS-User (URL-kodeeritud täpitähed)
  const p2 = id();
  r = await call('PUT', '/api/v1/projects/' + p2, { auth: { 'X-FS-Key': key, 'X-FS-User': 'J%C3%BCri' }, body: { name: 'Võtmega', revision: 0, contentBase64: content('k') } });
  assert.equal(r.status, 200);
  r = await call('GET', '/api/v1/projects');
  assert.equal(r.json[0].id, p2); assert.equal(r.json[0].author, 'Jüri'); pass('Uusim esimesena; võtmega autor X-FS-User päisest');
  r = await call('PUT', '/api/v1/projects/' + id(), { auth: { 'X-FS-Key': key }, body: { name: 'Nimetu', revision: 0, contentBase64: content('k') } });
  assert.equal((await call('GET', '/api/v1/projects')).json[0].author, 'tundmatu'); pass('Päiseta võtmeühenduse autor = tundmatu');

  // Kustutamine
  assert.equal((await call('DELETE', '/api/v1/projects/' + p1)).status, 403); pass('Tavakasutaja ei saa kustutada');
  assert.equal((await call('DELETE', '/api/v1/projects/' + p1, { auth: admin })).status, 200);
  const trash = fs.readdirSync(path.join(projectsDir, '_kustutatud'));
  assert.ok(trash.some(f => f.startsWith('Uus nimi__') && f.endsWith('.fsp')) && trash.some(f => f.endsWith('.fsp.bak')));
  assert.ok(!(await call('GET', '/api/v1/projects')).json.some(p => p.id === p1)); pass('Administraator kustutab: fail prügikasti, rida eemaldatud');

  // Brauseri seanss: sama API /api/web all, CSRF nõutud
  const login = await fetch(base + '/api/web/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Origin: base }, body: JSON.stringify({ username: 'teine', password: 'teine-password-123' }) });
  // Sisselogimine kustutab enne vana seansi küpsise (tühi Set-Cookie), seega võetakse viimane.
  const session = await login.json(); const cookie = login.headers.getSetCookie().at(-1).split(';')[0];
  assert.equal((await call('GET', '/api/web/projects', { auth: { Cookie: cookie } })).status, 200);
  const p3 = id(), webBody = { name: 'Veebist', revision: 0, contentBase64: content('w') };
  assert.equal((await call('PUT', '/api/web/projects/' + p3, { auth: { Cookie: cookie }, body: webBody })).status, 403);
  r = await call('PUT', '/api/web/projects/' + p3, { auth: { Cookie: cookie, Origin: base, 'X-Calculaator-CSRF': session.csrf }, body: webBody });
  assert.equal(r.status, 200); assert.equal((await call('GET', '/api/web/projects', { auth: { Cookie: cookie } })).json[0].author, 'teine');
  assert.equal((await call('DELETE', '/api/web/projects/' + p3, { auth: { Cookie: cookie, Origin: base, 'X-Calculaator-CSRF': session.csrf } })).status, 403);
  pass('Veebiseanss: lugemine, CSRF-kaitse, autor = seansi kasutaja, kustutamine ainult adminile');

  // Pakkumised
  const n1 = (await call('POST', '/api/v1/quotes/next-number')).json.quoteNumber, n2 = (await call('POST', '/api/v1/quotes/next-number', { auth: other })).json.quoteNumber;
  assert.match(n1, /^FSC-\d{6}-\d{4}$/); assert.notEqual(n1, n2); pass('Pakkumisnumbrid unikaalsed: ' + n1 + ', ' + n2);
  const q1 = id(), quote = { quoteNumber: n1, clientName: 'Müürsepp AS', machineId: 'laser', materialKey: 's355-3', status: 'draft', rowsJson: '[{"name":"Detail"}]',
    totalEur: 123.45, totalKg: 6.5, totalMin: 12, notes: 'kiire töö', machineMin: 14.5, humanMin: null, jobMin: 20, timeBreakdownJson: '{"rows":[]}', cutTimeModel: '2.7.16', projectId: p2, revision: 0 };
  r = await call('PUT', '/api/v1/quotes/' + q1, { body: quote }); assert.equal(r.status, 200); assert.deepEqual(r.json, { id: q1, revision: 1 });
  r = await call('PUT', '/api/v1/quotes/' + q1, { auth: other, body: quote }); assert.equal(r.status, 409); assert.equal(r.json.quoteNumber, n1); assert.equal(r.json.author, 'worker');
  pass('Pakkumine salvestatud; vana versioon annab 409 koos nimekirjareaga');
  r = await call('GET', '/api/v1/quotes/' + q1, { auth: other });
  assert.equal(r.json.rowsJson, '[{"name":"Detail"}]'); assert.equal(r.json.humanMin, null); assert.equal(r.json.machineMin, 14.5); assert.equal(r.json.projectId, p2); assert.equal(r.json.notes, 'kiire töö');
  pass('Pakkumise detailid');
  assert.equal((await call('PUT', '/api/v1/quotes/' + q1, { body: { ...quote, revision: 1, status: 'sent', clientName: 'Teine klient' } })).status, 200);
  const q2 = id(); assert.equal((await call('PUT', '/api/v1/quotes/' + q2, { body: { ...quote, quoteNumber: n2, clientName: 'Muu', notes: '', status: 'accepted', projectId: null } })).status, 200);
  r = await call('GET', '/api/v1/quotes?search=TEINE'); assert.deepEqual(r.json.map(q => q.id), [q1]);
  r = await call('GET', '/api/v1/quotes?search=KIIRE'); assert.deepEqual(r.json.map(q => q.id), [q1]);
  r = await call('GET', '/api/v1/quotes?status=accepted'); assert.deepEqual(r.json.map(q => q.id), [q2]);
  r = await call('GET', '/api/v1/quotes'); assert.deepEqual(r.json.map(q => q.id), [q2, q1]);
  r = await call('GET', '/api/v1/quotes?from=2000-01-01&to=2000-12-31'); assert.deepEqual(r.json, []);
  assert.equal((await call('GET', '/api/v1/quotes?status=bogus')).status, 400);
  assert.equal((await call('GET', '/api/v1/quotes?from=eile')).status, 400);
  pass('Pakkumiste otsing (number/klient/märkused), staatus, kuupäevad, uusim esimesena');
  assert.equal((await call('PUT', '/api/v1/quotes/' + id(), { body: { ...quote, status: 'valmis' } })).status, 400);
  assert.equal((await call('PUT', '/api/v1/quotes/' + id(), { body: { ...quote, rowsJson: '{katki' } })).status, 400);
  assert.equal((await call('PUT', '/api/v1/quotes/' + id(), { body: { ...quote, projectId: 'x' } })).status, 400);
  pass('Vigane staatus, rowsJson ja projectId lükatakse tagasi');
  const prefix = n1.slice(0, 11);
  assert.equal((await call('PUT', '/api/v1/quotes/' + id(), { body: { ...quote, quoteNumber: prefix + '9990' } })).status, 200);
  assert.equal((await call('POST', '/api/v1/quotes/next-number')).json.quoteNumber, prefix + '9991'); pass('Numbrijada algab olemasolevast suurimast');
  r = await call('GET', '/api/web/quotes?search=m%C3%BC%C3%BCr', { auth: { Cookie: cookie } }); assert.equal(r.status, 200);
  assert.equal((await call('DELETE', '/api/v1/quotes/' + q2)).status, 403);
  assert.equal((await call('DELETE', '/api/v1/quotes/' + q2, { auth: admin })).status, 200);
  assert.equal((await call('GET', '/api/v1/quotes/' + q2)).status, 404); pass('Pakkumist kustutab ainult administraator');

  console.log(passed + ' kontrolli läbitud.');
})().catch(error => { console.error(error); process.exitCode = 1; }).finally(() => {
  if (server && server.exitCode === null) server.kill();
  // Koristus ainult testi enda ajutises kaustas.
  if (path.basename(temp).startsWith('CalculaatorProjectsTest-')) fs.rmSync(temp, { recursive: true, force: true });
});
