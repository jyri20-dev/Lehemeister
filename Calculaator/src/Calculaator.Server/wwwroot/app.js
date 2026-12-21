'use strict';
// Calculaator WEB 2.7.32 – sama tööala mis arvutiversioonis: vasakul detailid ja partii, keskel nesting (arvutab ise uuesti),
// paremal Reeglid | Detail | Tulemus, all lehed ja eelvaated. Andmed ja arvutus tulevad peaarvutist (/api/web/*).
// Ühised tööd (/api/web/projects), pakkumised (/api/web/quotes), jäägiladu (/api/web/remnants) ja ettepanekud (/api/web/suggestions) on kõigile sisseloginutele;
// Admin (kasutajad, kasutusandmed /api/web/usage, litsents) ainult administraatorile.
const $ = id => document.getElementById(id);
const money = x => Number(x || 0).toLocaleString('et-EE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const num = x => Number(x || 0).toLocaleString('et-EE', { maximumFractionDigits: 2 });
const SVG = 'http://www.w3.org/2000/svg';
// Sama palett mis arvutiversioonis (NestPage.PartColors): punane/oranž/kollane jäävad hoiatustele, jäägile ja valikule.
const PART_COLORS = ['#60A5FA', '#34D399', '#C084FC', '#22D3EE', '#F472B6', '#A3E635', '#818CF8', '#2DD4BF', '#38BDF8', '#E879F9'];
const STANDARD_FORMATS = [[2000, 1000], [2500, 1250], [3000, 1500], [4000, 1500], [4000, 2000], [6000, 1500], [6000, 2000], [6000, 2500]];

let catalog, session, parts = [], selected = new Set(), result = null, jobId = '', activeSheet = 0, box, pollTimer, editingUser;
let sheetSizes = [[3000, 1500]], selectedSheetSize = 0, isBusy = false, autoTimer, autoPending = false, stale = false, baseQuantities = new Map();
let nestSelectedPartId = null, zoomFactor = 1;
let projectList = [], quoteList = [], highlightProject = '', quoteTimer;
let suggestionList = [], currentSuggestion = null, editingSuggestion = null, usageData = null;
let remnantList = [];

function element(tag, text, cls) { const el = document.createElement(tag); if (text !== undefined) el.textContent = text; if (cls) el.className = cls; return el; }
function svgEl(tag, attrs = {}) { const el = document.createElementNS(SVG, tag); for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, v); return el; }
function message(text, error = false) { $('status').textContent = text; $('status').classList.toggle('error', error); }
async function api(path, { method = 'GET', body, headers = {}, raw = false, blob = false } = {}) {
  if (method !== 'GET') headers['X-Calculaator-CSRF'] = session?.csrf || '';
  if (body !== undefined && !raw) { headers['Content-Type'] = 'application/json'; body = JSON.stringify(body); }
  const response = await fetch('/api/' + path, { method, body, headers, credentials: 'same-origin' });
  if (!response.ok) {
    let data; try { data = await response.json(); } catch { }
    if (response.status === 401 && !path.endsWith('/login')) showLogin();
    throw new Error(data?.error || (response.status === 401 ? 'Logi uuesti sisse.' : response.status === 403 ? 'Selleks puudub õigus või seanss on aegunud.' : 'Serveri vastus: ' + response.status));
  }
  if (blob) return response.blob();
  const text = await response.text(); return text ? JSON.parse(text) : {};
}

// ── Sisselogimine ────────────────────────────────────────────────────────────
function showLogin() { session = null; clearTimeout(pollTimer); clearTimeout(autoTimer); $('loginScreen').hidden = false; $('appScreen').hidden = true; }
async function loggedIn(data) {
  session = data; $('loginScreen').hidden = true; $('appScreen').hidden = false; $('signedUser').textContent = data.user;
  $('usersCard').hidden = data.role !== 'admin'; $('serverLicenseForm').hidden = data.role !== 'admin'; $('navAdmin').hidden = data.role !== 'admin'; $('usageCard').hidden = data.role !== 'admin';
  showView('production');
  await loadCatalog();
}
$('loginForm').addEventListener('submit', async event => {
  event.preventDefault(); $('loginError').textContent = '';
  try { const data = await api('web/login', { method: 'POST', body: { username: $('loginUser').value, password: $('loginPassword').value } }); $('loginPassword').value = ''; await loggedIn(data); }
  catch (error) { $('loginError').textContent = error.message; }
});
$('logout').onclick = async () => { try { await api('web/logout', { method: 'POST' }); } finally { parts = []; selected.clear(); invalidate(false); renderParts(); $('client').value = ''; catalog = null; showLogin(); } };

// ── Baasandmed: materjalid otsinguga (kiri p 1.2.2), masinad ─────────────────
function materialLabel(m) { return num(m.thicknessMm) + ' mm  ' + m.grade + (m.groupLabel ? '  · ' + m.groupLabel : ''); }
function fillMaterials(keep = '') {
  const q = $('materialSearch').value.trim().toLowerCase().split(/\s+/).filter(Boolean);
  const list = catalog.materials.filter(m => { const text = (num(m.thicknessMm) + ' ' + m.grade + ' ' + m.groupLabel + ' ' + m.group).toLowerCase(); return q.every(w => text.includes(w)); })
    .sort((a, b) => a.groupLabel.localeCompare(b.groupLabel, 'et') || a.grade.localeCompare(b.grade, 'et') || a.thicknessMm - b.thicknessMm);
  const sel = $('material'); sel.replaceChildren();
  for (const m of list) { const opt = element('option', materialLabel(m)); opt.value = m.key; sel.append(opt); }
  if (keep && list.some(m => m.key === keep)) sel.value = keep;
  updateBatchSummary();
}
async function loadCatalog() {
  const previous = { material: $('material').value, machine: $('machine').value };
  catalog = await api('web/catalog');
  const sel = $('machine'); sel.replaceChildren(); const none = element('option', 'Vali masin'); none.value = ''; sel.append(none);
  for (const m of catalog.machines) { const opt = element('option', m.name); opt.value = m.id; sel.append(opt); }
  $('clientNames').replaceChildren(...catalog.clients.map(c => element('option', c.name)));
  $('version').textContent = 'v' + catalog.version;
  if (catalog.gap) $('gap').value = catalog.gap; if (catalog.margin) $('margin').value = catalog.margin;
  fillMaterials(previous.material); $('machine').value = previous.machine; onMachineChanged(false);
  try { const license = await api('web/license'); $('licenseState').textContent = license.message; $('adminLicenseState').textContent = license.message; } catch { }
  message('Baasandmed laaditud. Lohista DXF-failid vasakule.');
}
function currentMaterial() { return catalog?.materials.find(m => m.key === $('material').value) || null; }
function currentMachine() { return catalog?.machines.find(m => m.id === $('machine').value) || null; }
function updateBatchSummary() {
  const m = currentMaterial(), mc = currentMachine();
  $('batchSummary').textContent = [m ? num(m.thicknessMm) + ' mm ' + m.grade : '', mc?.name || ''].filter(Boolean).join(' · ');
  $('twinLine').disabled = !mc?.twinLine; if (!mc?.twinLine) $('twinLine').checked = false;
}
function onMachineChanged(invalidateToo = true) {
  const mc = currentMachine();
  // Lehe formaadid pingi järgi (kiri p 2.1.6.4.4): mahuvad pingi lauale.
  const formats = formatsFor(mc);
  if (mc && !sheetSizes.every(([l, w]) => l <= mc.bedWidthMm && w <= mc.bedHeightMm)) {
    sheetSizes = [formats.at(-1) || [3000, 1500]]; selectedSheetSize = 0;
    message('Lehed pandi pingi ' + mc.name + ' laua järgi: ' + sheetSizes.map(s => s.join(' × ')).join(', ') + ' mm.');
  }
  updateBatchSummary(); renderSheetSizes(); if (invalidateToo) invalidate();
}
function formatsFor(mc) {
  if (!mc) return STANDARD_FORMATS;
  const fits = STANDARD_FORMATS.filter(([l, w]) => l <= mc.bedWidthMm + 0.5 && w <= mc.bedHeightMm + 0.5);
  return fits.length ? fits : [[mc.bedWidthMm, mc.bedHeightMm]];
}
$('materialSearch').oninput = () => fillMaterials($('material').value);
$('material').onchange = () => { const m = currentMaterial(); if (m?.sheetSizes?.length) { const parsed = m.sheetSizes.map(parseSize).filter(Boolean); if (parsed.length) { sheetSizes = parsed.slice(0, 5); selectedSheetSize = 0; renderSheetSizes(); } } updateBatchSummary(); invalidate(); };
$('machine').onchange = () => onMachineChanged();
for (const id of ['gap', 'twinLine', 'margin', 'rotation', 'layingDirection', 'longSide', 'trim', 'useHoles', 'timeLimit']) $(id).addEventListener('change', () => invalidate());
$('showLabels').onchange = () => drawSheet();
$('client').addEventListener('change', updateExportState);

// ── Detailid (kiri p 2.1.4): nimekiri, kogused, komplektid ───────────────────
function partColor(id) { const i = parts.findIndex(p => p.id === id); return PART_COLORS[(i < 0 ? 0 : i) % PART_COLORS.length]; }
function renderParts() {
  const ul = $('partList'); ul.replaceChildren();
  parts.forEach(p => {
    const li = element('li'); li.dataset.id = p.id; li.classList.toggle('sel', selected.has(p.id)); li.classList.toggle('nest-sel', nestSelectedPartId === p.id);
    const row = element('div', undefined, 'part-row');
    const dot = element('span', undefined, 'part-dot'); dot.style.background = partColor(p.id);
    const nameBox = element('div'); const name = element('div', p.name, 'part-name'); name.title = p.name + '\n' + num(p.widthMm) + ' × ' + num(p.heightMm) + ' mm';
    nameBox.append(name, element('div', num(p.widthMm) + ' × ' + num(p.heightMm) + ' mm' + (p.calculated ? ' · ' + money(p.calculated.unitPrice) + ' €' : ''), 'part-size'));
    const qty = element('input'); qty.type = 'number'; qty.min = 1; qty.max = 10000; qty.step = 1; qty.value = p.quantity; qty.title = 'Selle detaili kogus';
    qty.onchange = () => { const q = Math.max(1, Math.min(10000, Math.round(Number(qty.value) || 1))); p.quantity = q; baseQuantities.set(p.id, q / Math.max(1, Number($('wsSets').value) || 1)); invalidate(); renderParts(); };
    qty.onclick = e => e.stopPropagation();
    row.append(dot, nameBox, qty);
    const steps = element('div', undefined, 'part-steps');
    const mc = currentMachine(); const code = mc ? mc.name.replace(/\s+/g, '').toUpperCase() : 'PINK';
    steps.append(element('div', '10 / JOONEST'), element('div', '20 / ' + code), element('div', '30 / KOMPL'));
    li.append(row, steps);
    li.onclick = e => {
      if (e.ctrlKey || e.metaKey) { selected.has(p.id) ? selected.delete(p.id) : selected.add(p.id); }
      else if (e.shiftKey && selected.size) { const ids = parts.map(x => x.id); const last = ids.indexOf([...selected].at(-1)), cur = ids.indexOf(p.id); for (let i = Math.min(last, cur); i <= Math.max(last, cur); i++) selected.add(ids[i]); }
      else { selected = new Set([p.id]); }
      nestSelectedPartId = p.id; renderParts(); drawSheet(); showPartInfo(p.id);
    };
    ul.append(li);
  });
  $('emptyParts').hidden = parts.length > 0;
  const qtySum = parts.reduce((s, p) => s + p.quantity, 0);
  $('partsSummary').textContent = parts.length ? (selected.size > 1 ? selected.size + ' valitud · ' : '') + parts.length + ' det. · ' + qtySum + ' tk' : '';
}
$('wsQuantity').onkeydown = e => {
  if (e.key !== 'Enter') return; const q = Math.round(Number($('wsQuantity').value)); if (!(q >= 1)) return;
  const targets = selected.size ? parts.filter(p => selected.has(p.id)) : parts;
  for (const p of targets) { p.quantity = q; baseQuantities.set(p.id, q / Math.max(1, Number($('wsSets').value) || 1)); }
  $('wsQuantity').value = ''; invalidate(); renderParts(); message('Kogus ' + q + ' – ' + targets.length + ' detaili.');
};
$('wsSets').onchange = $('wsSets').onkeydown = e => {
  if (e.type === 'keydown' && e.key !== 'Enter') return; const sets = Math.max(1, Math.round(Number($('wsSets').value) || 1)); $('wsSets').value = sets;
  for (const p of parts) { if (!baseQuantities.has(p.id)) baseQuantities.set(p.id, p.quantity); p.quantity = Math.max(1, Math.round(baseQuantities.get(p.id) * sets)); }
  invalidate(); renderParts();
};
$('addPart').onclick = () => { const p = { id: crypto.randomUUID(), name: 'Detail ' + (parts.length + 1), widthMm: 100, heightMm: 100, quantity: 1, perimeterMm: 400, pierceCount: 1, outlines: [], contours: [], sourceMeta: {}, sourceType: 'WEB' }; parts.push(p); baseQuantities.set(p.id, 1); selected = new Set([p.id]); invalidate(); renderParts(); };
$('deleteParts').onclick = () => { if (!selected.size) { message('Vali enne detail(id) nimekirjast.', true); return; } parts = parts.filter(p => !selected.has(p.id)); selected.clear(); nestSelectedPartId = null; invalidate(); renderParts(); showPartInfo(null); };
$('dropZone').onclick = () => $('dxfFiles').click();
$('dxfFiles').onchange = async () => { await importFiles([...$('dxfFiles').files]); $('dxfFiles').value = ''; };
for (const ev of ['dragenter', 'dragover']) $('dropZone').addEventListener(ev, e => { e.preventDefault(); $('dropZone').classList.add('drag'); });
for (const ev of ['dragleave', 'drop']) $('dropZone').addEventListener(ev, e => { e.preventDefault(); $('dropZone').classList.remove('drag'); });
$('dropZone').addEventListener('drop', e => importFiles([...e.dataTransfer.files]));
async function importFiles(files) {
  if (isBusy) { message('Oota, kuni nesting lõpetab.', true); return; }
  setBusy(true);
  try {
    for (let index = 0; index < files.length; index++) {
      const file = files[index];
      if (!file.name.toLowerCase().endsWith('.dxf')) { message('Lubatud on DXF-failid (' + file.name + ' jäeti vahele).', true); continue; }
      message('Loen ' + (index + 1) + ' / ' + files.length + ': ' + file.name);
      const imported = await api('web/import-dxf', { method: 'POST', body: file, raw: true, headers: { 'Content-Type': 'application/octet-stream', 'X-File-Name': encodeURIComponent(file.name) } });
      // Kogus failinimest (_2TK, 3 pce) nagu arvutiversioonis.
      const m = file.name.replace(/\.dxf$/i, '').match(/[_\s-](\d{1,4})\s*(?:tk|pcs?|pce|x)$/i);
      if (m && imported.part.quantity <= 1) { imported.part.quantity = Number(m[1]); imported.part.name = imported.part.name.replace(/[_\s-]\d{1,4}\s*(?:tk|pcs?|pce|x)$/i, ''); }
      parts.push(imported.part); baseQuantities.set(imported.part.id, imported.part.quantity); selected.add(imported.part.id);
      renderParts(); message(imported.warnings?.join(' ') || 'Imporditud: ' + file.name);
    }
  } catch (error) { message(error.message, true); }
  finally { setBusy(false); invalidate(); }
}

// ── Lehed (kiri p 2.1.6): nimekiri, uus/kustuta, formaadid pingi järgi ──────
function parseSize(text) { const m = String(text).match(/^\s*([\d.,]+)\s*[x×*]\s*([\d.,]+)\s*$/i); return m ? [Number(m[1].replace(',', '.')), Number(m[2].replace(',', '.'))] : null; }
function sheetCount(l, w) { if (!result?.sheets?.length) return ''; return result.sheets.filter(s => Math.abs(s.width - l) < .5 && Math.abs(s.height - w) < .5).reduce((n, s) => n + Math.max(1, s.repeatCount), 0); }
function renderSheetSizes() {
  const tbody = $('sheetSizeRows'); tbody.replaceChildren(); const m = currentMaterial();
  sheetSizes.forEach(([l, w], i) => {
    const tr = element('tr'); tr.classList.toggle('sel', i === selectedSheetSize);
    tr.append(element('td', m ? num(m.thicknessMm) + ' mm ' + m.grade : '— materjal valimata —'), element('td', num(l) + ' mm'), element('td', num(w) + ' mm'), element('td', String(sheetCount(l, w))));
    tr.onclick = () => { selectedSheetSize = i; renderSheetSizes(); }; tbody.append(tr);
  });
}
$('sheetNew').onclick = () => {
  const mc = currentMachine(); const sel = $('sheetFormat'); sel.replaceChildren();
  for (const [l, w] of formatsFor(mc)) { const o = element('option', l + ' × ' + w); o.value = l + 'x' + w; sel.append(o); }
  const custom = element('option', 'Muu mõõt'); custom.value = ''; sel.append(custom);
  const def = formatsFor(mc).at(-1); $('sheetLength').value = def[0]; $('sheetWidth').value = def[1]; sel.value = def[0] + 'x' + def[1];
  $('sheetDialogNote').textContent = mc ? 'Pink ' + mc.name + ': laud kuni ' + num(mc.bedWidthMm) + ' × ' + num(mc.bedHeightMm) + ' mm.' : 'Vali enne masin, siis pakutakse pingi formaate.';
  $('sheetDialog').showModal();
};
$('sheetFormat').onchange = () => { const v = $('sheetFormat').value; if (v) { const [l, w] = v.split('x'); $('sheetLength').value = l; $('sheetWidth').value = w; } };
$('confirmSheet').onclick = e => {
  const l = Number($('sheetLength').value), w = Number($('sheetWidth').value), mc = currentMachine();
  if (!(l >= 100 && w >= 100)) { e.preventDefault(); $('sheetDialogNote').textContent = 'Sisesta pikkus ja laius (vähemalt 100 mm).'; return; }
  if (mc && (l > mc.bedWidthMm + 0.5 || w > mc.bedHeightMm + 0.5)) { e.preventDefault(); $('sheetDialogNote').textContent = 'Leht ei mahu pingi ' + mc.name + ' lauale (' + num(mc.bedWidthMm) + ' × ' + num(mc.bedHeightMm) + ' mm).'; return; }
  if (sheetSizes.length >= 5) { e.preventDefault(); $('sheetDialogNote').textContent = 'Kuni 5 leheformaati.'; return; }
  sheetSizes.push([l, w]); selectedSheetSize = sheetSizes.length - 1; renderSheetSizes(); invalidate();
};
$('sheetDelete').onclick = () => { if (sheetSizes.length <= 1) { message('Vähemalt üks leht peab jääma.', true); return; } sheetSizes.splice(selectedSheetSize, 1); selectedSheetSize = Math.max(0, selectedSheetSize - 1); renderSheetSizes(); invalidate(); };

// ── Automaatne nesting (kiri p 2.1.3) ────────────────────────────────────────
function canNest() { return parts.length > 0 && !!$('material').value && !!$('machine').value; }
function invalidate(schedule = true) {
  result = null; jobId = ''; stale = true; for (const p of parts) delete p.calculated;
  $('utilBadge').hidden = true; $('selInfo').hidden = true; clearTimeout(autoTimer);
  renderSheetSizes(); renderSheetCards(); drawSheet(); updateUsage(); updateExportState();
  if (!schedule || !canNest()) { $('nestState').hidden = true; return; }
  $('nestState').textContent = 'Nesting arvutatakse uuesti…'; $('nestState').hidden = false;
  autoTimer = setTimeout(() => { if (isBusy) autoPending = true; else startNest(); }, 1500);
}
function work() {
  if (!$('machine').value || !$('material').value) throw new Error('Vali partiile materjal ja masin (vasakul all).');
  if (!parts.length) throw new Error('Lisa vähemalt üks detail.');
  return {
    parts: structuredClone(parts).map(p => { delete p.calculated; return p; }), machineId: $('machine').value, materialKey: $('material').value,
    sheets: [...sheetSizes].sort((a, b) => b[0] * b[1] - a[0] * a[1]).map(([width, height]) => ({ width, height })),
    gap: Number($('gap').value), twinLine: $('twinLine').checked, margin: Number($('margin').value), rotationStepDeg: Number($('rotation').value),
    useHoles: $('useHoles').checked, timeLimitSeconds: Number($('timeLimit').value), clientName: $('client').value,
    layingDirection: $('layingDirection').value, longSideAlong: $('longSide').checked, trim: $('trim').value,
  };
}
function setBusy(value) { isBusy = value; for (const id of ['addPart', 'deleteParts', 'nestNow', 'sheetNew', 'sheetDelete']) $(id).disabled = value; $('partList').classList.toggle('busy', value); }
async function startNest() {
  try { const payload = work(); setBusy(true); $('nestState').textContent = 'Saadan töö peaarvutisse…'; $('nestState').hidden = false; const job = await api('web/jobs', { method: 'POST', body: payload }); jobId = job.id; $('stopJob').hidden = false; $('cancelJob').hidden = false; await pollJob(); }
  catch (error) { message(error.message, true); finishJob(); }
}
async function pollJob() {
  try {
    const job = await api('web/jobs/' + jobId); $('nestState').textContent = job.message;
    if (['queued', 'running'].includes(job.state)) { pollTimer = setTimeout(pollJob, 1500); return; }
    if (job.result) { stale = false; showResult(job.result); }
    message(job.message, job.state === 'failed'); finishJob();
  } catch (error) { message(error.message, true); finishJob(); }
}
function finishJob() {
  clearTimeout(pollTimer); $('stopJob').hidden = true; $('cancelJob').hidden = true; setBusy(false); $('nestState').hidden = !stale || !canNest();
  if (autoPending) { autoPending = false; invalidate(); }
}
$('nestNow').onclick = () => { clearTimeout(autoTimer); if (!isBusy) { stale = true; startNest(); } };
$('stopJob').onclick = async () => { try { await api('web/jobs/' + jobId + '/stop', { method: 'POST' }); message('Peatan otsingu ja jätan parima tulemuse…'); } catch (error) { message(error.message, true); } };
$('cancelJob').onclick = async () => { try { await api('web/jobs/' + jobId + '/cancel', { method: 'POST' }); } catch (error) { message(error.message, true); } };

// ── Nestingu tulemus, vahekaardid Tulemus ja Detail ──────────────────────────────────
function showResult(value) {
  result = value; for (const p of parts) p.calculated = value.rows.find(r => r.id === p.id);
  renderParts(); renderSheetSizes(); renderSheetCards(); activeSheet = 0; drawSheet(true); updateUsage(); updateExportState();
  if (nestSelectedPartId) showPartInfo(nestSelectedPartId);
}
function utilClass(pct) { return pct >= 80 ? 'good' : pct >= 60 ? 'mid' : 'low'; }
function renderSheetCards() {
  const wrap = $('sheetTabs'); wrap.replaceChildren();
  const sheets = result?.sheets || [];
  $('sheetLabel').textContent = sheets.length ? (activeSheet + 1) + ' / ' + sheets.length : '0 / 0';
  $('prevSheet').disabled = activeSheet <= 0; $('nextSheet').disabled = activeSheet >= sheets.length - 1;
  sheets.forEach((s, i) => {
    const card = element('button', undefined, 'sheet-card' + (i === activeSheet ? ' active' : '')); card.type = 'button';
    const svg = svgEl('svg', { viewBox: [-s.width * .03, -s.height * .03, s.width * 1.06, s.height * 1.06].join(' '), preserveAspectRatio: 'xMidYMid meet' }); svg.append(layoutSvg(s, true));
    const info = element('div');
    info.append(element('div', num(s.width) + ' × ' + num(s.height) + ' mm  #' + (i + 1), 't'), element('div', num(s.utilPct) + ' %', 'u ' + utilClass(s.utilPct)),
      element('div', s.placedParts.length + ' detaili' + (s.repeatCount > 1 ? ' · sama leht ' + s.repeatCount + '×' : ' · üksik leht') + (s.remnantWidth > 0 && s.remnantHeight > 0 ? '\nJääk ' + num(s.remnantWidth) + ' × ' + num(s.remnantHeight) + ' mm' : ''), 'm'));
    const bar = element('div', undefined, 'bar'); const fill = element('i'); fill.style.width = Math.min(100, s.utilPct) + '%'; fill.style.background = s.utilPct >= 80 ? '#34d399' : s.utilPct >= 60 ? '#fbbf24' : '#f87171'; bar.append(fill); info.append(bar);
    card.append(svg, info); card.onclick = () => { activeSheet = i; drawSheet(true); renderSheetCards(); updateUsage(); }; wrap.append(card);
  });
}
function layoutSvg(sheet, thumb = false) {
  const g = svgEl('g');
  g.append(svgEl('rect', { x: 0, y: 0, width: sheet.width, height: sheet.height, class: 'sheet-outline' }));
  if (!thumb) for (let x = 500; x < sheet.width; x += 500) g.append(svgEl('line', { x1: x, y1: 0, x2: x, y2: sheet.height, class: 'sheet-grid' }));
  if (!thumb) for (let y = 500; y < sheet.height; y += 500) g.append(svgEl('line', { x1: 0, y1: sheet.height - y, x2: sheet.width, y2: sheet.height - y, class: 'sheet-grid' }));
  // Jääk (kiri p 3.3): neutraalne hall ala valitud arvestusega.
  const trim = result?.trim || $('trim').value;
  if (!thumb && trim !== 'NoRemainder' && sheet.remnantArea > 1) {
    const rects = trim === 'OneCommonCut'
      ? (sheet.cutAlongX ? [[sheet.usedX, 0, sheet.width - sheet.usedX, sheet.height]] : [[0, sheet.usedY, sheet.width, sheet.height - sheet.usedY]])
      : [[sheet.usedX, 0, sheet.width - sheet.usedX, sheet.height], [0, sheet.usedY, sheet.usedX, sheet.height - sheet.usedY]];
    let labelled = false;
    for (const [x, y, w, h] of rects.filter(r => r[2] > 1 && r[3] > 1)) {
      g.append(svgEl('rect', { x, y: sheet.height - y - h, width: w, height: h, class: 'remnant' }));
      if (!labelled && w > 300 && h > 60) { const t = svgEl('text', { x: x + 20, y: sheet.height - y - h + 40, class: 'remnant-label', 'font-size': Math.max(18, sheet.width / 60) }); t.textContent = 'Jääk ' + num(sheet.remnantArea / 1e6) + ' m²'; g.append(t); labelled = true; }
    }
  }
  const showLabels = $('showLabels').checked && !thumb;
  for (const placed of sheet.placedParts) {
    const path = placed.rings.map(r => 'M' + r.map(p => p.x + ',' + (sheet.height - p.y)).join(' L') + ' Z').join(' ');
    const color = partColor(placed.partId); const sel = !thumb && placed.partId === nestSelectedPartId;
    const shape = svgEl('path', { d: path, class: 'part-shape' + (sel ? ' sel' : ''), fill: color, stroke: sel ? '#ffd232' : color });
    const title = svgEl('title'); title.textContent = placed.name + ' · ' + num(placed.width) + ' × ' + num(placed.height) + ' mm'; shape.append(title);
    if (!thumb) shape.onclick = e => { e.stopPropagation(); nestSelectedPartId = placed.partId; selected = new Set([placed.partId]); renderParts(); drawSheet(); showPartInfo(placed.partId); $('selInfo').textContent = placed.name + '  |  ' + num(placed.width) + ' × ' + num(placed.height) + ' mm  |  X: ' + num(placed.x) + '  Y: ' + num(placed.y); $('selInfo').hidden = false; };
    g.append(shape);
    if (showLabels || (sel && !thumb)) { const text = svgEl('text', { x: placed.x + placed.width / 2, y: sheet.height - (placed.y + placed.height / 2), 'font-size': Math.max(9, Math.min(placed.width / 12, placed.height / 5, 32)), class: 'part-label' }); text.textContent = placed.name.slice(0, 25); g.append(text); }
  }
  if (!thumb) { const t1 = svgEl('text', { x: sheet.width / 2, y: sheet.height + 28, class: 'dim', 'text-anchor': 'middle', 'font-size': Math.max(14, sheet.width / 90) }); t1.textContent = num(sheet.width) + ' mm'; const t2 = svgEl('text', { x: sheet.width + 12, y: sheet.height / 2, class: 'dim', 'font-size': Math.max(14, sheet.width / 90) }); t2.textContent = num(sheet.height); g.append(t1, t2); }
  return g;
}
function drawSheet(refit = false) {
  const svg = $('sheetSvg'); svg.replaceChildren();
  const sheet = result?.sheets?.[activeSheet];
  if (!sheet) { // tühi leht valitud mõõdus
    const [l, w] = sheetSizes[selectedSheetSize] || sheetSizes[0] || [3000, 1500];
    const g = svgEl('g'); g.append(svgEl('rect', { x: 0, y: 0, width: l, height: w, class: 'sheet-outline' })); svg.append(g);
    box = { x: -l * .05, y: -w * .08, w: l * 1.1, h: w * 1.2 }; applyBox(); zoomFactor = 1; $('zoomBadge').textContent = '100%'; $('utilBadge').hidden = true; return;
  }
  svg.append(layoutSvg(sheet));
  if (refit || !box) fit();
  $('utilBadge').textContent = num(sheet.utilPct) + ' %'; $('utilBadge').className = 'util-badge ' + utilClass(sheet.utilPct); $('utilBadge').hidden = false;
  $('sheetLabel').textContent = (activeSheet + 1) + ' / ' + result.sheets.length;
}
function applyBox() { $('sheetSvg').setAttribute('viewBox', [box.x, box.y, box.w, box.h].join(' ')); }
function fit() { const s = result?.sheets?.[activeSheet]; const l = s ? s.width : (sheetSizes[selectedSheetSize] || [3000, 1500])[0], w = s ? s.height : (sheetSizes[selectedSheetSize] || [3000, 1500])[1]; box = { x: -l * .05, y: -w * .08, w: l * 1.1, h: w * 1.2 }; zoomFactor = 1; $('zoomBadge').textContent = '100%'; applyBox(); }
function zoom(factor, x = .5, y = .5) {
  if (!box) return; const next = zoomFactor / factor;
  if (next < 1) { fit(); return; }   // kiri p 2.1.6.2.3: välja suumimine peatub, kui leht mahub tervikuna
  if (next > 8) return;
  const w = box.w * factor, h = box.h * factor; box.x += (box.w - w) * x; box.y += (box.h - h) * y; box.w = w; box.h = h; zoomFactor = next; $('zoomBadge').textContent = Math.round(zoomFactor * 100) + '%'; applyBox();
}
$('fit').onclick = () => fit();
$('prevSheet').onclick = () => { if (activeSheet > 0) { activeSheet--; drawSheet(true); renderSheetCards(); updateUsage(); } };
$('nextSheet').onclick = () => { if (result && activeSheet < result.sheets.length - 1) { activeSheet++; drawSheet(true); renderSheetCards(); updateUsage(); } };
$('sheetSvg').addEventListener('wheel', event => {
  if (!event.ctrlKey) return;   // kiri p 2.1.6.2.2: suum ainult Ctrl + rull
  event.preventDefault(); const rect = $('sheetSvg').getBoundingClientRect(); zoom(event.deltaY > 0 ? 1.2 : 1 / 1.2, (event.clientX - rect.left) / rect.width, (event.clientY - rect.top) / rect.height);
}, { passive: false });
let pan;
$('sheetSvg').onpointerdown = e => { if (!box || e.button !== 0) return; pan = { x: e.clientX, y: e.clientY, box: { ...box } }; $('sheetSvg').setPointerCapture(e.pointerId); };
$('sheetSvg').onpointermove = e => { if (!pan) return; const rect = $('sheetSvg').getBoundingClientRect(); box.x = pan.box.x - (e.clientX - pan.x) * pan.box.w / rect.width; box.y = pan.box.y - (e.clientY - pan.y) * pan.box.h / rect.height; applyBox(); };
$('sheetSvg').onpointerup = $('sheetSvg').onpointercancel = () => pan = null;
$('sheetSvg').onkeydown = e => { if (e.key === 'ArrowLeft') $('prevSheet').click(); if (e.key === 'ArrowRight') $('nextSheet').click(); };
$('sheetSvg').onclick = () => { nestSelectedPartId = null; $('selInfo').hidden = true; renderParts(); drawSheet(); };

function infoRows(target, rows) { target.replaceChildren(); for (const [label, value, cls] of rows) { if (value === undefined) { target.append(element('div', label, 'head')); continue; } target.append(element('span', label), element('b', value, cls)); } }
function showPartInfo(id) {
  const p = parts.find(x => x.id === id); $('partInfoEmpty').hidden = !!p; $('partInfo').replaceChildren(); if (!p) return;
  const grid = element('div', undefined, 'info-grid'); const c = p.calculated; const m = currentMaterial();
  infoRows(grid, [['DETAIL'], ['Nimi', p.name], ['Laius × kõrgus', num(p.widthMm) + ' × ' + num(p.heightMm) + ' mm'], ['Paksus', m ? num(m.thicknessMm) + ' mm' : '—'], ['Materjal', m ? m.grade : '—'], ['Kogus', String(p.quantity)], ['Perimeeter', num(p.perimeterMm) + ' mm'], ['Läbistusi', String(p.pierceCount || 1)],
    ['AEG JA HIND'], ['Lõikeaeg / tk', c ? num(c.cutTimeMin) + ' min' : '—'], ['Aja allikas', c?.source || '—'], ['Kaal / tk', c ? num(c.weightKg) + ' kg' : '—'], ['Tükihind', c ? money(c.unitPrice) + ' €' : '—'], ['Kokku', c ? money(c.totalPrice) + ' €' : '—'],
    ['OPERATSIOONID'], ['Marsruut', '10 JOONEST · 20 ' + (currentMachine()?.name || 'pink') + ' · 30 KOMPL']]);
  $('partInfo').append(grid); if (!$('tab-part').hidden) return; activateTab('part');
}
function updateUsage() {
  const s = result?.sheets?.[activeSheet];
  infoRows($('usageSheet'), s ? [['Kasutus', num(s.utilPct) + ' %', 'big ' + utilClass(s.utilPct)], ['Leht', num(s.width) + ' × ' + num(s.height) + ' mm' + (s.repeatCount > 1 ? ' · ' + s.repeatCount + '×' : '')], ['Detaile lehel', String(s.placedParts.length)],
    ['Kulu', num(s.consumedArea / 1e6) + ' m²'], ['Jääk', num(s.remnantArea / 1e6) + ' m²' + (s.remnantWidth > 0 ? ' (' + num(s.remnantWidth) + ' × ' + num(s.remnantHeight) + ')' : '')], ['Praak', num(s.scrapArea / 1e6) + ' m²']] : [['Aktiivne leht', 'arvutamata']]);
  if (!result) { infoRows($('usageTotals'), [['Kogu töö', 'arvutamata']]); $('warnings').replaceChildren(); $('computeTime').textContent = ''; return; }
  const n = result.sheets.reduce((a, x) => a + Math.max(1, x.repeatCount), 0); const consumed = result.sheets.reduce((a, x) => a + x.consumedArea * Math.max(1, x.repeatCount), 0), remnant = result.sheets.reduce((a, x) => a + x.remnantArea * Math.max(1, x.repeatCount), 0), scrap = result.sheets.reduce((a, x) => a + x.scrapArea * Math.max(1, x.repeatCount), 0);
  infoRows($('usageTotals'), [['Lehti kokku', String(n)], ['Detaile', result.rows.reduce((a, r) => a + r.quantity, 0) + ' tk'], ['Materjali kulu', num(consumed / 1e6) + ' m²'], ['Jääk / praak', num(remnant / 1e6) + ' / ' + num(scrap / 1e6) + ' m²'],
    ['Lõikeaeg', num(result.cutTimeMin) + ' min'], ['Masina aeg', num(result.machineMin) + ' min'], ['Inimfaktor', num(result.humanMin) + ' min'], ['Koguaeg', num(result.totalMin) + ' min'], ['Summa', money(result.totalPrice) + ' €', 'big']]);
  $('warnings').replaceChildren(...result.warnings.map(t => element('div', t, 'warning'))); $('computeTime').textContent = 'Peaarvuti arvutusaeg ' + num(result.computeSeconds) + ' s' + (result.estimated ? ' · lehtede hinnang enne nestingut' : '');
}
function activateTab(name) { for (const b of document.querySelectorAll('.tab')) b.classList.toggle('active', b.dataset.tab === name); for (const n of ['rules', 'part', 'usage']) $('tab-' + n).hidden = n !== name; }
for (const b of document.querySelectorAll('.tab')) b.onclick = () => activateTab(b.dataset.tab);

// ── Eksport (kiri p 2.1.2): päise menüü, Monitori fail nõuab klienti, vananenud nesting blokeerib ──
function updateExportState() {
  const ready = !!result && !stale && result.complete; const client = $('client').value.trim().length > 0;
  $('exportXlsx').disabled = !ready || !client; $('exportXlsx').title = !client ? 'Monitori fail vajab klienti (päises).' : !ready ? 'Nesting peab olema ajakohane ja kõik detailid paigutatud.' : '';
  $('exportDxf').disabled = !ready; $('printReport').disabled = !ready;
}
$('exportMenuBtn').onclick = e => { e.stopPropagation(); updateExportState(); $('exportMenu').hidden = !$('exportMenu').hidden; };
document.addEventListener('click', () => { $('exportMenu').hidden = true; });
$('exportMenu').onclick = e => e.stopPropagation();
function fileName(value) { return (value || 'Calculaator').replace(/[^\p{L}\p{N}_.-]+/gu, '_').slice(0, 100); }
function download(blob, name) { const url = URL.createObjectURL(blob); const link = element('a'); link.href = url; link.download = name; document.body.append(link); link.click(); link.remove(); setTimeout(() => URL.revokeObjectURL(url), 1000); }
async function exportFile(format) { try { if (format === 'xlsx' && !$('client').value.trim()) throw new Error('Monitori XLSX vajab klienti: kirjuta kliendi nimi päisesse.'); download(await api('web/jobs/' + jobId + '/export/' + format, { blob: true }), fileName(result.clientName || $('client').value) + '_' + fileName(result.materialName) + '_' + new Date().toISOString().slice(0, 10) + '.' + format); $('exportMenu').hidden = true; } catch (error) { message(error.message, true); } }
$('exportDxf').onclick = () => exportFile('dxf'); $('exportXlsx').onclick = () => exportFile('xlsx'); $('printReport').onclick = () => { $('exportMenu').hidden = true; $('printDialog').showModal(); };
$('confirmPrint').onclick = () => {
  const root = $('printView'); root.replaceChildren(); const page = element('div', undefined, 'print-page');
  page.append(element('h1', result.companyName || 'Kalkulatsioon')); page.append(element('p', [result.clientName, result.materialName, result.machineName].filter(Boolean).join(' · '), 'print-meta'));
  page.append(element('p', 'Detailide vahe ' + num(result.gap) + ' mm' + (result.twinLine ? '; TwinLine kahe TwinLine-detaili vahel' : '') + '; servavaru ' + num(result.margin) + ' mm.'));
  const table = element('table'), head = element('tr'); const headings = ['Detail', 'Mõõdud mm', 'Kogus']; if ($('printPrices').checked) headings.push('Ühikuhind €', 'Summa €'); if ($('printTimes').checked) headings.push('Lõikeaeg min/tk');
  head.append(...headings.map(h => element('th', h))); table.append(head);
  for (const row of result.rows) { const tr = element('tr'); const fields = [row.name, num(row.widthMm) + ' × ' + num(row.heightMm), row.quantity]; if ($('printPrices').checked) fields.push(money(row.unitPrice), money(row.totalPrice)); if ($('printTimes').checked) fields.push(num(row.cutTimeMin)); tr.append(...fields.map(f => element('td', f))); table.append(tr); }
  page.append(table); if ($('printPrices').checked) page.append(element('p', 'Kokku ' + money(result.totalPrice) + ' €')); if ($('printTimes').checked) page.append(element('p', 'Lõikeaeg ' + num(result.cutTimeMin) + ' min; inimfaktor ' + num(result.humanMin) + ' min; töö koguaeg ' + num(result.totalMin) + ' min.'));
  root.append(page);
  for (const [sindex, sheet] of result.sheets.entries()) { const sp = element('div', undefined, 'print-page'); sp.append(element('h2', 'Leht ' + (sindex + 1) + ' · ' + sheet.repeatCount + ' korda · ' + num(sheet.width) + ' × ' + num(sheet.height) + ' mm')); const svg = svgEl('svg', { viewBox: '-30 -30 ' + (sheet.width + 60) + ' ' + (sheet.height + 60) }); svg.append(layoutSvg(sheet, true)); sp.append(svg); if ($('printRemnant').checked) sp.append(element('p', 'Kasulik jääk ' + num(sheet.remnantWidth) + ' × ' + num(sheet.remnantHeight) + ' mm')); root.append(sp); }
  setTimeout(() => window.print(), 0);
};

// ── Projektifail (brauseris) ────────────────────────────────────────────────
function selectionState() { return { material: $('material').value, machine: $('machine').value, client: $('client').value, sheets: sheetSizes.map(s => s.join(' × ')).join('\n'), gap: $('gap').value, twinLine: $('twinLine').checked, margin: $('margin').value, rotation: $('rotation').value, timeLimit: $('timeLimit').value, useHoles: $('useHoles').checked, layingDirection: $('layingDirection').value, longSide: $('longSide').checked, trim: $('trim').value, sets: $('wsSets').value }; }
$('saveProject').onclick = () => { const draft = { schema: 'CalculaatorWeb/1', parts: parts.map(p => { const copy = { ...p }; delete copy.calculated; return copy; }), selection: selectionState() }; download(new Blob([JSON.stringify(draft, null, 2)], { type: 'application/json' }), fileName($('client').value) + '_' + new Date().toISOString().slice(0, 10) + '.calculaator.json'); $('exportMenu').hidden = true; };
$('openProject').onclick = () => { $('exportMenu').hidden = true; $('projectFile').click(); };
$('projectFile').onchange = async () => {
  try {
    const file = $('projectFile').files[0]; if (file.size > 30000000) throw new Error('Projektifail on liiga suur.');
    const draft = JSON.parse(await file.text());
    if (draft.schema !== 'CalculaatorWeb/1' || !Array.isArray(draft.parts) || draft.parts.length > 500 || draft.parts.some(p => !p || typeof p.id !== 'string' || typeof p.name !== 'string' || !Array.isArray(p.outlines) || !Array.isArray(p.contours) || !p.sourceMeta || !Number.isFinite(p.widthMm) || !Number.isFinite(p.heightMm) || !Number.isInteger(p.quantity))) throw new Error('See ei ole toetatud veebiprojekt.');
    parts = draft.parts; selected = new Set(parts.map(p => p.id)); baseQuantities = new Map(parts.map(p => [p.id, p.quantity])); const s = draft.selection || {};
    if (s.material) { $('materialSearch').value = ''; fillMaterials(s.material); } else if (s.group !== undefined) { const m = catalog.materials.find(x => x.key === s.material); if (m) fillMaterials(m.key); }
    $('machine').value = s.machine || ''; $('client').value = s.client || '';
    const parsedSheets = String(s.sheets || '').split(/\n|;/).map(parseSize).filter(Boolean); if (parsedSheets.length) { sheetSizes = parsedSheets.slice(0, 5); selectedSheetSize = 0; }
    for (const [id, key] of [['gap', 'gap'], ['margin', 'margin'], ['rotation', 'rotation'], ['timeLimit', 'timeLimit'], ['layingDirection', 'layingDirection'], ['trim', 'trim'], ['wsSets', 'sets']]) if (s[key] !== undefined) $(id).value = s[key];
    $('useHoles').checked = !!s.useHoles; $('twinLine').checked = !!s.twinLine; $('longSide').checked = !!s.longSide;
    updateBatchSummary(); renderParts(); invalidate(); message('Projekt avatud; nesting arvutatakse kehtivate serveriandmetega.');
  } catch (error) { message(error.message, true); } finally { $('projectFile').value = ''; }
};
$('newProject').onclick = () => { $('exportMenu').hidden = true; if (parts.length && !confirm('Alusta uut projekti? Salvesta praegune töö vajaduse korral enne failina.')) return; parts = []; selected.clear(); baseQuantities.clear(); nestSelectedPartId = null; $('client').value = ''; invalidate(false); renderParts(); showPartInfo(null); message('Uus projekt.'); };

// ── Vaated: tootmine, ühised tööd, pakkumised, seaded, admin (ainult administraatorile) ──
const VIEWS = { production: ['productionView', 'navCalc'], projects: ['projectsView', 'navProjects'], quotes: ['quotesView', 'navQuotes'], remnants: ['remnantsView', 'navRemnants'], suggestions: ['suggestionsView', 'navSuggestions'], settings: ['settingsView', 'showSettings'], admin: ['adminView', 'navAdmin'] };
function showView(name) {
  if (name === 'admin' && session?.role !== 'admin') name = 'production';
  for (const [key, [view, nav]] of Object.entries(VIEWS)) { $(view).hidden = key !== name; $(nav).classList.toggle('active', key === name); }
}
$('navCalc').onclick = $('backProduction').onclick = () => showView('production');
$('showSettings').onclick = () => showView('settings');
$('navProjects').onclick = () => { showView('projects'); loadProjects(); };
$('navQuotes').onclick = () => { showView('quotes'); loadQuotes(); };
$('navRemnants').onclick = () => { showView('remnants'); loadRemnants(); };
$('navSuggestions').onclick = () => { showView('suggestions'); loadSuggestions(); };
$('navAdmin').onclick = async () => { showView('admin'); if (session?.role !== 'admin') return; loadUsage(); try { await loadUsers(); } catch (error) { $('usersMessage').textContent = error.message; } };
function when(iso) { if (!iso) return ''; const d = new Date(iso); return Number.isNaN(d.getTime()) ? iso : d.toLocaleString('et-EE', { dateStyle: 'short', timeStyle: 'short' }); }

// ── Ühised tööd: kõigi kasutajate serverisse salvestatud .fsp-failid ─────────
async function loadProjects() {
  $('projectsMessage').textContent = 'Laadin…';
  try { projectList = await api('web/projects'); renderProjects(); } catch (error) { $('projectsMessage').textContent = error.message; }
}
function renderProjects() {
  const q = $('projectsFilter').value.trim().toLowerCase();
  const rows = projectList.filter(p => !q || [p.name, p.client, p.summary, p.author, p.modifiedBy, p.lock?.user].join(' ').toLowerCase().includes(q));
  $('projectsRows').replaceChildren(...rows.map(p => {
    const tr = element('tr'); if (p.id === highlightProject) tr.className = 'highlight';
    const name = element('td'); name.append(element('b', p.name)); if (p.summary) name.append(element('div', p.summary, 'muted'));
    const lock = p.lock ? p.lock.user + (p.lock.machine ? ' (' + p.lock.machine + ')' : '') + ', kuni ' + when(p.lock.until) : '—';
    const actions = element('td', undefined, 'row-actions');
    const get = element('button', 'Laadi alla'); get.title = 'Laadi .fsp-fail alla'; get.onclick = () => downloadProject(p); actions.append(get);
    if (session?.role === 'admin' && p.lock) { const free = element('button', 'Vabasta lukk'); free.onclick = () => unlockProject(p); actions.append(free); }
    if (session?.role === 'admin') { const del = element('button', 'Kustuta', 'danger'); del.onclick = () => deleteProject(p); actions.append(del); }
    tr.append(name, element('td', p.client || '—'), element('td', p.author), element('td', p.modifiedBy + ', ' + when(p.modifiedAt)), element('td', lock, p.lock ? 'locked' : ''), actions);
    return tr;
  }));
  $('projectsMessage').textContent = projectList.length ? (rows.length === projectList.length ? projectList.length + ' tööd' : rows.length + ' / ' + projectList.length + ' tööd') : 'Ühiseid töid veel ei ole.';
}
async function downloadProject(p) {
  try { download(await api('web/projects/' + encodeURIComponent(p.id) + '/file', { blob: true }), fileName(p.name) + '.fsp'); }
  catch (error) { $('projectsMessage').textContent = error.message; }
}
async function unlockProject(p) {
  if (!confirm('Vabasta töö „' + p.name + '” lukk? Kasutaja ' + p.lock.user + ' muudatused võivad salvestamisel konflikti minna.')) return;
  try { await api('web/projects/' + encodeURIComponent(p.id) + '/unlock', { method: 'POST' }); await loadProjects(); }
  catch (error) { $('projectsMessage').textContent = error.message; }
}
async function deleteProject(p) {
  if (!confirm('Kustuta ühine töö „' + p.name + '”?\nFail liigub serveris kausta _kustutatud.')) return;
  try { await api('web/projects/' + encodeURIComponent(p.id), { method: 'DELETE' }); await loadProjects(); $('projectsMessage').textContent = 'Töö „' + p.name + '” kustutatud.'; }
  catch (error) { $('projectsMessage').textContent = error.message; }
}
$('projectsFilter').oninput = () => renderProjects();
$('refreshProjects').onclick = () => loadProjects();

// ── Pakkumised: serveri andmebaasist, otsing serveris ────────────────────────
const QUOTE_STATUS = { draft: 'Mustand', sent: 'Saadetud', accepted: 'Aktsepteeritud', rejected: 'Tagasi lükatud' };
async function loadQuotes() {
  const query = [['search', $('quotesSearch').value.trim()], ['status', $('quotesStatus').value]].filter(([, v]) => v).map(([k, v]) => k + '=' + encodeURIComponent(v)).join('&');
  $('quotesMessage').textContent = 'Laadin…';
  try { quoteList = await api('web/quotes' + (query ? '?' + query : '')); renderQuotes(); } catch (error) { $('quotesMessage').textContent = error.message; }
}
function renderQuotes() {
  $('quotesRows').replaceChildren(...quoteList.map(q => {
    const tr = element('tr'); const job = element('td');
    if (q.projectId) { const open = element('button', 'Ava töö'); open.onclick = () => openLinkedProject(q.projectId); job.append(open); } else job.textContent = '—';
    tr.append(element('td', q.quoteNumber), element('td', q.clientName || '—'), element('td', money(q.totalEur), 'num'), element('td', QUOTE_STATUS[q.status] || q.status, 'status-' + q.status),
      element('td', q.author), element('td', q.modifiedBy + ', ' + when(q.modifiedAt)), job);
    return tr;
  }));
  $('quotesMessage').textContent = quoteList.length ? quoteList.length + ' pakkumist' : 'Pakkumisi ei leitud.';
}
async function openLinkedProject(id) {
  showView('projects'); await loadProjects();
  const p = projectList.find(x => x.id === id);
  if (!p) { $('projectsMessage').textContent = 'Seotud tööd serveris ei ole (võib-olla kustutati).'; return; }
  highlightProject = id; $('projectsFilter').value = p.name; renderProjects();
}
$('quotesSearch').oninput = () => { clearTimeout(quoteTimer); quoteTimer = setTimeout(loadQuotes, 350); };
$('quotesStatus').onchange = () => loadQuotes();
$('refreshQuotes').onclick = () => loadQuotes();

// ── Jäägiladu (Jüri 10.11): kõigi töökohtade jäägid serveri andmebaasis; asukoht ja staatus muudetavad, kustutab ainult admin ──
const REMNANT_STATUS = { 'laos': 'Laos', 'reserveeritud': 'Reserveeritud', 'kasutatud': 'Kasutatud', 'maha kantud': 'Maha kantud' };
async function loadRemnants() {
  $('remnantsMessage').textContent = 'Laadin…';
  try { remnantList = await api('web/remnants'); fillRemnantFilters(); renderRemnants(); } catch (error) { $('remnantsMessage').textContent = error.message; }
}
function fillRemnantFilters() {
  const keepMaterial = $('remnantsMaterial').value, keepThickness = $('remnantsThickness').value;
  const materials = [...new Map(remnantList.map(r => [r.materialKey, r.materialName || r.materialKey])).entries()].filter(([k]) => k).sort((a, b) => a[1].localeCompare(b[1], 'et'));
  const first = element('option', 'Kõik materjalid'); first.value = '';
  $('remnantsMaterial').replaceChildren(first, ...materials.map(([k, label]) => { const o = element('option', label); o.value = k; return o; }));
  if (materials.some(([k]) => k === keepMaterial)) $('remnantsMaterial').value = keepMaterial; else $('remnantsMaterial').value = '';
  const thicknesses = [...new Set(remnantList.map(r => Number(r.thicknessMm)))].sort((a, b) => a - b);
  const all = element('option', 'Kõik paksused'); all.value = '';
  $('remnantsThickness').replaceChildren(all, ...thicknesses.map(t => { const o = element('option', num(t) + ' mm'); o.value = String(t); return o; }));
  if (thicknesses.some(t => String(t) === keepThickness)) $('remnantsThickness').value = keepThickness; else $('remnantsThickness').value = '';
}
function remnantRows() {
  const q = $('remnantsSearch').value.trim().toLowerCase(), material = $('remnantsMaterial').value, thickness = $('remnantsThickness').value, status = $('remnantsStatus').value;
  return remnantList.filter(r => (!material || r.materialKey === material) && (!thickness || Math.abs(Number(r.thicknessMm) - Number(thickness)) < 0.001)
    && (!status || r.status === status)
    && (!q || [r.number, r.materialName, r.materialKey, r.location, r.sourceProject, r.usedProject, r.reservedFor, r.author].join(' ').toLowerCase().includes(q)));
}
function renderRemnants() {
  const rows = remnantRows();
  $('remnantsRows').replaceChildren(...rows.map(r => {
    const tr = element('tr');
    const location = element('input'); location.value = r.location || ''; location.maxLength = 200; location.placeholder = 'nt riiul 3'; location.setAttribute('aria-label', 'Asukoht ' + r.number);
    location.onchange = () => updateRemnant(r, { location: location.value.trim(), expectedRevision: r.revision });
    const status = element('select'); status.setAttribute('aria-label', 'Staatus ' + r.number);
    for (const [code, label] of Object.entries(REMNANT_STATUS)) { const o = element('option', label); o.value = code; status.append(o); }
    status.value = r.status; status.className = 'status-' + r.status.replace(' ', '_');
    status.onchange = () => updateRemnant(r, { status: status.value, expectedRevision: r.revision });
    const source = element('td', undefined, 'wrap');
    source.append(element('div', (r.sourceProject || '—') + (r.sourceSheet ? ' · leht #' + r.sourceSheet : '') + (r.sourceBatch ? ' · ' + r.sourceBatch : '')));
    source.append(element('div', r.author + ', ' + when(r.createdAt) + (r.reservedFor ? ' · reserveeritud: ' + r.reservedFor : '') + (r.usedProject ? ' · kasutatud: ' + r.usedProject : ''), 'muted'));
    const actions = element('td', undefined, 'row-actions');
    if (session?.role === 'admin') { const del = element('button', 'Kustuta', 'danger'); del.onclick = () => deleteRemnant(r); actions.append(del); }
    const locTd = element('td'); locTd.append(location); const statusTd = element('td'); statusTd.append(status);
    tr.append(element('td', r.number), element('td', r.materialName || r.materialKey || '—'), element('td', num(r.widthMm) + ' × ' + num(r.heightMm), 'num'),
      element('td', num(r.widthMm * r.heightMm / 1e6), 'num'), element('td', num(r.weightKg), 'num'), locTd, statusTd, source, actions);
    return tr;
  }));
  const area = rows.filter(r => r.status === 'laos').reduce((sum, r) => sum + r.widthMm * r.heightMm / 1e6, 0);
  $('remnantsMessage').textContent = remnantList.length ? (rows.length === remnantList.length ? rows.length + ' jääki' : rows.length + ' / ' + remnantList.length + ' jääki') + (area > 0 ? ' · laos ' + num(area) + ' m²' : '') : 'Ladu on tühi. Töölaual: Nesting → lehe kaart → „Salvesta jääk lattu”.';
}
async function updateRemnant(r, change) {
  try {
    const saved = await api('web/remnants/' + encodeURIComponent(r.id), { method: 'PUT', body: change });
    const i = remnantList.findIndex(x => x.id === r.id); if (i >= 0) remnantList[i] = saved;
    renderRemnants(); $('remnantsMessage').textContent = saved.number + ' salvestatud (' + (REMNANT_STATUS[saved.status] || saved.status) + (saved.location ? ', ' + saved.location : '') + ').';
  } catch (error) {
    // 409: keegi muutis jääki vahepeal (versioon) või see on teise töö reserveeringus – värske nimekiri, siis teade.
    try { remnantList = await api('web/remnants'); fillRemnantFilters(); } catch { }
    renderRemnants(); $('remnantsMessage').textContent = error.message;
  }
}
async function deleteRemnant(r) {
  if (!confirm('Kustuta jääk ' + r.number + ' (' + num(r.widthMm) + ' × ' + num(r.heightMm) + ' mm) laost?\nTavaliselt piisab staatusest „Maha kantud” – siis jääb ajalugu alles. Kustutamist ei saa tagasi võtta.')) return;
  try { await api('web/remnants/' + encodeURIComponent(r.id), { method: 'DELETE' }); await loadRemnants(); $('remnantsMessage').textContent = 'Jääk ' + r.number + ' kustutatud.'; }
  catch (error) { $('remnantsMessage').textContent = error.message; }
}
$('remnantsSearch').oninput = () => renderRemnants();
$('remnantsMaterial').onchange = $('remnantsThickness').onchange = $('remnantsStatus').onchange = () => renderRemnants();
$('refreshRemnants').onclick = () => loadRemnants();

// ── Admin: kasutajad ja serveri litsents ────────────────────────────────────
$('refreshCatalog').onclick = () => loadCatalog().catch(error => message(error.message, true));
async function loadUsers() { const users = await api('web/users'); $('usersRows').replaceChildren(...users.map(user => { const row = element('tr'); row.append(element('td', user.username), element('td', user.role === 'admin' ? 'Administraator' : 'Kasutaja'), element('td', user.enabled ? 'Aktiivne' : 'Keelatud')); const td = element('td'); const button = element('button', 'Muuda'); button.onclick = () => openUser(user); td.append(button); row.append(td); return row; })); }
function openUser(user) { editingUser = user || null; $('userDialogTitle').textContent = user ? 'Muuda kasutajat' : 'Lisa kasutaja'; $('editUsername').value = user?.username || ''; $('editUsername').readOnly = !!user; $('editRole').value = user?.role || 'user'; $('editEnabled').checked = user?.enabled ?? true; $('editPassword').value = ''; $('editPassword').required = !user; $('userError').textContent = ''; $('userDialog').showModal(); }
$('addUser').onclick = () => openUser(); $('cancelUser').onclick = () => $('userDialog').close();
$('userForm').onsubmit = async e => { e.preventDefault(); try { await api('web/users', { method: 'POST', body: { username: $('editUsername').value, role: $('editRole').value, password: $('editPassword').value, enabled: $('editEnabled').checked, revision: editingUser?.revision ?? 0 } }); $('userDialog').close(); await loadUsers(); } catch (error) { $('userError').textContent = error.message; } };
$('serverLicenseFile').onchange = async () => {
  const input = $('serverLicenseFile'), file = input.files?.[0]; if (!file) return;
  try { if (file.size > 65536) throw new Error('Litsentsifail on liiga suur.'); const data = JSON.parse(await file.text()); if (data.Format !== 'CalculaatorLicense/1' || typeof data.Email !== 'string' || data.Email.length > 254 || typeof data.Token !== 'string' || !data.Token.trim() || data.Token.length > 16000) throw new Error('Vigane litsentsifail.'); $('serverLicenseEmail').value = data.Email; $('serverLicenseToken').value = data.Token; $('serverLicenseMessage').textContent = 'Fail loetud. Vajuta Salvesta, et server kontrolliks ja salvestaks võtme.'; }
  catch (error) { $('serverLicenseMessage').textContent = error.message; } finally { input.value = ''; }
};
$('serverLicenseForm').onsubmit = async e => { e.preventDefault(); try { const state = await api('web/license', { method: 'POST', body: { email: $('serverLicenseEmail').value, token: $('serverLicenseToken').value } }); $('licenseState').textContent = state.message; $('adminLicenseState').textContent = state.message; $('serverLicenseMessage').textContent = 'Võti salvestatud.'; $('serverLicenseToken').value = ''; } catch (error) { $('serverLicenseMessage').textContent = error.message; } };

// ── Ettepanekud: kõik näevad kõiki, hääletus, autor muudab kuni „Uus”, admin staatus ja vastus ──
const SUGGESTION_STATUS = { new: 'Uus', planned: 'Plaanis', in_progress: 'Töös', done: 'Tehtud', rejected: 'Ei tee' };
const SUGGESTION_CATEGORY = { bug: 'Viga', feature: 'Uus võimalus', ui: 'Kasutajaliides', other: 'Muu' };
const sameUser = (a, b) => String(a || '').toLowerCase() === String(b || '').toLowerCase();
const canEditSuggestion = s => sameUser(s.author, session?.user) && s.status === 'new';
async function loadSuggestions(selectId = currentSuggestion?.id) {
  const query = [['status', $('suggestionsStatus').value], ['mine', $('suggestionsMine').checked ? 'true' : '']].filter(([, v]) => v).map(([k, v]) => k + '=' + encodeURIComponent(v)).join('&');
  $('suggestionsMessage').textContent = 'Laadin…';
  try { suggestionList = await api('web/suggestions' + (query ? '?' + query : '')); renderSuggestions(); const s = suggestionList.find(x => x.id === selectId); s ? showSuggestion(s) : hideSuggestion(); }
  catch (error) { $('suggestionsMessage').textContent = error.message; }
}
function filteredSuggestions() {
  const q = $('suggestionsSearch').value.trim().toLowerCase(), category = $('suggestionsCategory').value;
  return suggestionList.filter(s => (!category || s.category === category) && (!q || ['#' + s.number, s.title, s.text, s.author, s.adminReply].join(' ').toLowerCase().includes(q)));
}
function voteButton(s) {
  const b = element('button', '▲ ' + s.votes, 'vote' + (s.votedByMe ? ' voted' : '')); b.type = 'button';
  b.title = s.votedByMe ? 'Võta oma hääl tagasi' : 'Hääleta selle ettepaneku poolt'; b.setAttribute('aria-pressed', String(!!s.votedByMe));
  b.onclick = e => { e?.stopPropagation?.(); return voteSuggestion(s); }; return b;
}
function renderSuggestions() {
  const rows = filteredSuggestions();
  $('suggestionsRows').replaceChildren(...rows.map(s => {
    const tr = element('tr', undefined, 'clickable' + (s.id === currentSuggestion?.id ? ' highlight' : '')); tr.onclick = () => showSuggestion(s);
    const title = element('td'); title.append(element('b', s.title)); if (s.page) title.append(element('div', s.page + (s.appVersion ? ' · v' + s.appVersion : ''), 'muted'));
    const votes = element('td', undefined, 'num'); votes.append(voteButton(s));
    const reply = (s.adminReply || '').replace(/\s+/g, ' ');
    tr.append(element('td', '#' + s.number, 'num'), title, element('td', SUGGESTION_CATEGORY[s.category] || s.category), element('td', SUGGESTION_STATUS[s.status] || s.status, 'pill status-' + s.status),
      votes, element('td', s.author), element('td', when(s.createdAt)), element('td', reply.length > 80 ? reply.slice(0, 79) + '…' : reply || '—', reply ? '' : 'muted'));
    return tr;
  }));
  const open = suggestionList.filter(s => ['new', 'planned', 'in_progress'].includes(s.status)).length;
  $('suggestionsMessage').textContent = suggestionList.length ? (rows.length === suggestionList.length ? suggestionList.length + ' ettepanekut' : rows.length + ' / ' + suggestionList.length + ' ettepanekut') + ' · lahtisi ' + open : 'Ettepanekuid veel ei ole. Lisa esimene!';
}
function showSuggestion(s) {
  currentSuggestion = s; const admin = session?.role === 'admin';
  $('suggestionDetail').hidden = false; $('suggestionDetailTitle').textContent = '#' + s.number + ' ' + s.title;
  $('suggestionDetailMeta').textContent = [SUGGESTION_CATEGORY[s.category] || s.category, SUGGESTION_STATUS[s.status] || s.status, s.author + ', ' + when(s.createdAt),
    s.modifiedAt && s.modifiedAt !== s.createdAt ? 'muudetud ' + when(s.modifiedAt) : '', s.page ? 'leht ' + s.page : '', s.appVersion ? 'v' + s.appVersion : ''].filter(Boolean).join(' · ');
  $('suggestionDetailText').textContent = s.text || '(kirjelduseta)';
  $('suggestionReplyBox').hidden = !s.adminReply; $('suggestionDetailReply').textContent = s.adminReply || ''; $('suggestionDetailReplied').textContent = s.repliedBy ? s.repliedBy + ', ' + when(s.repliedAt) : '';
  const vote = $('suggestionVote'); vote.textContent = (s.votedByMe ? '▲ Hääletatud (' : '▲ Hääleta (') + s.votes + ')'; vote.onclick = () => voteSuggestion(s);
  $('suggestionEdit').hidden = !canEditSuggestion(s); $('suggestionDelete').hidden = !(admin || canEditSuggestion(s));
  $('suggestionAdminForm').hidden = !admin; $('suggestionAdminStatus').value = s.status; $('suggestionAdminReply').value = s.adminReply || '';
  $('suggestionDetailMessage').textContent = ''; renderSuggestions();
}
function hideSuggestion() { currentSuggestion = null; $('suggestionDetail').hidden = true; renderSuggestions(); }
async function voteSuggestion(s) {
  try { const r = await api('web/suggestions/' + encodeURIComponent(s.id) + '/vote', { method: 'POST', body: { vote: !s.votedByMe } }); s.votes = r.votes; s.votedByMe = r.votedByMe; currentSuggestion?.id === s.id ? showSuggestion(s) : renderSuggestions(); }
  catch (error) { $('suggestionsMessage').textContent = error.message; }
}
function openSuggestion(s) {
  editingSuggestion = s || null; $('suggestionDialogTitle').textContent = s ? 'Muuda ettepanekut #' + s.number : 'Uus ettepanek';
  $('suggestionTitle').value = s?.title || ''; $('suggestionCategory').value = s?.category || 'feature'; $('suggestionText').value = s?.text || ''; $('suggestionError').textContent = ''; $('suggestionDialog').showModal();
}
$('newSuggestion').onclick = () => openSuggestion(); $('cancelSuggestion').onclick = () => $('suggestionDialog').close();
$('suggestionEdit').onclick = () => currentSuggestion && openSuggestion(currentSuggestion);
$('suggestionForm').onsubmit = async e => {
  e.preventDefault(); const body = { title: $('suggestionTitle').value.trim(), category: $('suggestionCategory').value, text: $('suggestionText').value.trim() };
  if (body.title.length < 3) { $('suggestionError').textContent = 'Pealkiri peab olema vähemalt 3 märki.'; return; }
  try {
    const saved = editingSuggestion ? await api('web/suggestions/' + encodeURIComponent(editingSuggestion.id), { method: 'PUT', body })
      : await api('web/suggestions', { method: 'POST', body: { id: crypto.randomUUID(), ...body } });
    $('suggestionDialog').close(); await loadSuggestions(saved.id);
    $('suggestionsMessage').textContent = editingSuggestion ? 'Ettepanek #' + saved.number + ' muudetud.' : 'Ettepanek #' + saved.number + ' lisatud. Aitäh!';
  } catch (error) { $('suggestionError').textContent = error.message; }
};
$('suggestionAdminForm').onsubmit = async e => {
  e.preventDefault(); const s = currentSuggestion; if (!s) return;
  try { const saved = await api('web/suggestions/' + encodeURIComponent(s.id), { method: 'PUT', body: { status: $('suggestionAdminStatus').value, adminReply: $('suggestionAdminReply').value.trim() } }); await loadSuggestions(saved.id); $('suggestionDetailMessage').textContent = 'Salvestatud.'; }
  catch (error) { $('suggestionDetailMessage').textContent = error.message; }
};
$('suggestionDelete').onclick = async () => {
  const s = currentSuggestion; if (!s || !confirm('Kustuta ettepanek #' + s.number + ' „' + s.title + '”?')) return;
  try { await api('web/suggestions/' + encodeURIComponent(s.id), { method: 'DELETE' }); currentSuggestion = null; await loadSuggestions(); $('suggestionsMessage').textContent = 'Ettepanek #' + s.number + ' kustutatud.'; }
  catch (error) { $('suggestionDetailMessage').textContent = error.message; }
};
$('suggestionClose').onclick = () => hideSuggestion();
$('suggestionsSearch').oninput = $('suggestionsCategory').onchange = () => renderSuggestions();
$('suggestionsStatus').onchange = $('suggestionsMine').onchange = () => loadSuggestions();
$('refreshSuggestions').onclick = () => loadSuggestions();

// ── Admin: kasutusandmed (kokkuvõte serveris, siin ainult kuvamine; tekst alati textContent-iga) ──
const isoDay = d => d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
const seconds = ms => num(Number(ms || 0) / 1000);
function usageQuery() {
  if (!$('usageTo').value) $('usageTo').value = isoDay(new Date());
  if (!$('usageFrom').value) { const d = new Date(); d.setDate(d.getDate() - 29); $('usageFrom').value = isoDay(d); }
  return [['from', $('usageFrom').value], ['to', $('usageTo').value], ['user', $('usageUser').value.trim()], ['version', $('usageVersion').value.trim()]].filter(([, v]) => v).map(([k, v]) => k + '=' + encodeURIComponent(v)).join('&');
}
async function loadUsage() {
  if (session?.role !== 'admin') return; $('usageMessage').textContent = 'Laadin…';
  try { usageData = await api('web/usage/summary?' + usageQuery()); renderUsage(usageData); } catch (error) { $('usageMessage').textContent = error.message; }
}
function usageRows(target, list, cells, empty = 'Andmeid pole.') {
  if (!list.length) { const tr = element('tr'); const td = element('td', empty, 'muted'); td.setAttribute('colspan', '6'); tr.append(td); $(target).replaceChildren(tr); return; }
  $(target).replaceChildren(...list.map(item => { const tr = element('tr'); for (const [text, cls, title] of cells(item)) { const td = element('td', String(text ?? ''), cls); if (title) td.title = title; tr.append(td); } return tr; }));
}
function renderUsage(u) {
  const t = u.totals; $('usageTiles').replaceChildren(...[['Sündmusi', t.events], ['Kasutajaid', t.users], ['Käivitusi', t.sessions], ['Arvuteid', t.clients]].map(([label, value]) => { const tile = element('div', undefined, 'tile'); tile.append(element('b', num(value)), element('span', label)); return tile; }));
  drawUsageChart(u);
  usageRows('usagePages', u.pages, p => [[p.name], [num(p.count), 'num'], [num(p.users), 'num'], [num(p.totalMs / 3600000), 'num']]);
  usageRows('usageActions', u.actions, a => [[a.name], [a.page || '—'], [num(a.count), 'num'], [num(a.users), 'num']]);
  usageRows('usageTimings', u.timings, m => [[m.name], [num(m.count), 'num'], [seconds(m.avgMs), 'num'], [seconds(m.p90Ms), 'num'], [seconds(m.maxMs), 'num']]);
  usageRows('usageErrors', u.errors, e => [[e.name, '', e.lastDetail], [num(e.count), 'num'], [num(e.users), 'num'], [when(e.lastAt) + (e.lastDetail ? ' – ' + e.lastDetail : ''), 'wrap']], 'Vigu ei ole.');
  usageRows('usageVersions', u.versions, v => [[v.version || '—'], [num(v.clients), 'num'], [num(v.users), 'num'], [when(v.lastAt)]]);
  usageRows('usageUsers', u.users, x => [[x.user], [num(x.events), 'num'], [num(x.sessions), 'num'], [when(x.lastAt)], [x.version || '—']]);
  $('usageUnused').replaceChildren(...(u.unused.length ? u.unused.map(name => element('span', name, 'chip')) : [element('span', 'Kõiki varem kasutatud nuppe on sel perioodil vajutatud.', 'muted')]));
  $('usageMessage').textContent = t.events ? 'Periood ' + u.from + ' … ' + u.to : 'Valitud perioodil andmeid ei ole. Arvutiversioon saadab need, kui kasutusandmete saatmine on sees.';
}
function drawUsageChart(u) {
  const svg = $('usageChart'); svg.replaceChildren();
  const byDay = new Map(u.perDay.map(d => [d.day, d])), days = [];
  for (let d = new Date(u.from + 'T12:00:00'), end = new Date(u.to + 'T12:00:00'); d <= end && days.length < 3700; d.setDate(d.getDate() + 1)) days.push(isoDay(d));
  const max = Math.max(1, ...u.perDay.map(d => d.events)), w = 10, h = 100;
  svg.setAttribute('viewBox', '0 0 ' + Math.max(1, days.length * w) + ' ' + h);
  days.forEach((day, i) => {
    const d = byDay.get(day), bh = d ? Math.max(1, d.events / max * (h - 4)) : 0;
    const bar = svgEl('rect', { x: i * w + 1, y: h - bh, width: w - 2, height: bh, class: 'usage-bar' });
    const title = svgEl('title'); title.textContent = day + ': ' + (d ? num(d.events) + ' sündmust, ' + d.users + ' kasutajat, ' + d.sessions + ' käivitust' : 'andmeid pole'); bar.append(title); svg.append(bar);
  });
  $('usageChartRange').textContent = days.length ? days[0] + ' … ' + days.at(-1) + ' · suurim ' + num(max) + ' päevas' : '';
}
$('usageForm').onsubmit = e => { e.preventDefault(); loadUsage(); };
$('usageDelete').onclick = async () => {
  // Kuupäeva ei pakuta ette (varem oli see perioodi algus, vaikimisi 30 päeva tagasi): administraator kirjutab selle ise ja kinnitab täpse kuupäeva.
  const before = (prompt('Kustuta KÕIGIST arvutitest kasutusandmed, mis on salvestatud enne kuupäeva. Kirjuta kuupäev (AAAA-KK-PP):', '') || '').trim();
  if (!before) return;
  const day = /^\d{4}-\d{2}-\d{2}$/.test(before) ? new Date(before + 'T12:00:00') : null;
  if (!day || isNaN(day) || isoDay(day) !== before) { $('usageMessage').textContent = 'Kuupäev peab olema kujul AAAA-KK-PP (nt 2026-01-01).'; return; }
  const last = new Date(day); last.setDate(last.getDate() - 1);
  const shown = d => String(d.getDate()).padStart(2, '0') + '.' + String(d.getMonth() + 1).padStart(2, '0') + '.' + d.getFullYear();
  if (!confirm('Kustutan jäädavalt kõik kasutusandmed kuni ' + shown(last) + ' (k.a), st enne ' + shown(day) + ' (' + before + ').\nSeda ei saa tagasi võtta. Kas kustutan?')) return;
  try { const r = await api('web/usage?before=' + encodeURIComponent(before), { method: 'DELETE' }); await loadUsage(); $('usageMessage').textContent = 'Kustutatud ' + num(r.deleted) + ' sündmust (enne ' + before + ').'; }
  catch (error) { $('usageMessage').textContent = error.message; }
};

renderSheetSizes(); drawSheet(); updateUsage(); updateExportState();
api('web/session').then(loggedIn).catch(() => showLogin());
