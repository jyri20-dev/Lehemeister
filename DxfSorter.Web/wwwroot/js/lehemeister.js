// Lehemeister veebis: 3D-vaade (painutatud detail ja simulatsioon) ning failide allalaadimine.
// Joonistus nagu Windowsi programmi Bend3DCanvas: ortograafiline projektsioon, maalri algoritm, varjutus valguse suuna järgi.
window.lm = (function () {
    'use strict';
    const views = {};

    function init(id) {
        const canvas = document.getElementById(id);
        if (!canvas) return;
        const v = {
            canvas, ctx: canvas.getContext('2d'), yaw: -35, pitch: 25, zoom: 1,
            model: null, steps: null, mode: 'model', step: 0, fraction: 1, playing: false, timer: null, bounds: null, simBounds: null
        };
        views[id] = v;
        let drag = null;
        canvas.addEventListener('pointerdown', e => { drag = { x: e.clientX, y: e.clientY }; v.moved = 0; canvas.setPointerCapture(e.pointerId); });
        canvas.addEventListener('pointermove', e => {
            if (!drag) return;
            v.moved += Math.abs(e.clientX - drag.x) + Math.abs(e.clientY - drag.y);
            v.yaw += (e.clientX - drag.x) * 0.5;
            v.pitch = Math.max(-89, Math.min(89, v.pitch + (e.clientY - drag.y) * 0.5));
            drag = { x: e.clientX, y: e.clientY };
            interact(v);
        });
        canvas.addEventListener('pointerup', () => { drag = null; });
        canvas.addEventListener('wheel', e => {
            e.preventDefault();
            v.zoom = Math.max(0.2, Math.min(20, v.zoom * (e.deltaY < 0 ? 1.15 : 1 / 1.15)));
            interact(v);
        }, { passive: false });
        canvas.addEventListener('dblclick', () => { v.yaw = -35; v.pitch = 25; v.zoom = 1; draw(v); });
        new ResizeObserver(() => draw(v)).observe(canvas);
        draw(v);
    }

    // Lehe tasapind horisontaalseks: mudeli (x, y, z) → vaate (x, z, −y), Y üles.
    function toView(mesh) {
        if (!mesh || !mesh.p || mesh.p.length === 0) return null;
        const p = mesh.p, n = p.length / 3, out = new Float64Array(p.length);
        for (let i = 0; i < n; i++) {
            out[3 * i] = p[3 * i];
            out[3 * i + 1] = p[3 * i + 2];
            out[3 * i + 2] = -p[3 * i + 1];
        }
        return { p: out, t: mesh.t };
    }

    function boundsOf(meshes) {
        let minX = Infinity, minY = Infinity, minZ = Infinity, maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
        for (const m of meshes) {
            if (!m) continue;
            const p = m.p;
            for (let i = 0; i < p.length; i += 3) {
                if (p[i] < minX) minX = p[i]; if (p[i] > maxX) maxX = p[i];
                if (p[i + 1] < minY) minY = p[i + 1]; if (p[i + 1] > maxY) maxY = p[i + 1];
                if (p[i + 2] < minZ) minZ = p[i + 2]; if (p[i + 2] > maxZ) maxZ = p[i + 2];
            }
        }
        if (!isFinite(minX)) return null;
        return {
            cx: (minX + maxX) / 2, cy: (minY + maxY) / 2, cz: (minZ + maxZ) / 2,
            r: Math.max(1, Math.sqrt((maxX - minX) ** 2 + (maxY - minY) ** 2 + (maxZ - minZ) ** 2) / 2)
        };
    }

    // Lõige (1.13.12): arvutus on C#-is (MeshMeasure.CutTriangles); siin näidatakse lõigatud võrku algse mudeli raamis ja punast lõikejoont.
    function setSection(id, mesh, segments) {
        const v = views[id];
        if (!v) return;
        const cut = toView(mesh);
        if (!cut) { v.section = null; draw(v); return; }
        const s = segments || [], lines = new Float64Array(s.length);
        for (let i = 0; i + 2 < s.length; i += 3) { lines[i] = s[i]; lines[i + 1] = s[i + 2]; lines[i + 2] = -s[i + 1]; }
        v.section = { mesh: cut, lines };
        draw(v);
    }

    // Mõõtmise märgid mudeli koordinaatides (x, y, z järjest; üks või kaks punkti).
    function setMarks(id, points) {
        const v = views[id];
        if (!v) return;
        const s = points || [], marks = new Float64Array(s.length);
        for (let i = 0; i + 2 < s.length; i += 3) { marks[i] = s[i]; marks[i + 1] = s[i + 2]; marks[i + 2] = -s[i + 1]; }
        v.marks = marks;
        draw(v);
    }

    function projector(v, b) {
        const w = v.canvas.clientWidth, h = v.canvas.clientHeight;
        const yaw = v.yaw * Math.PI / 180, pitch = v.pitch * Math.PI / 180;
        const cyw = Math.cos(yaw), syw = Math.sin(yaw), cp = Math.cos(pitch), sp = Math.sin(pitch);
        const fit = Math.min(w, h) / (2 * b.r) * 0.9 * v.zoom;
        return (x, y, z) => {
            x -= b.cx; y -= b.cy; z -= b.cz;
            const x1 = cyw * x + syw * z, z1 = -syw * x + cyw * z;
            return [w / 2 + x1 * fit, h / 2 - (cp * y - sp * z1) * fit, sp * y + cp * z1];
        };
    }

    // Klõpsatud punkt detaili pinnal mudeli koordinaatides: [x, y, z, haaras tipu külge]; null, kui lohistati või detaili ei tabatud.
    function pick3d(id, clientX, clientY) {
        const v = views[id];
        if (!v || v.moved > 6) return null;
        const current = currentMesh(v), mesh = current.mesh, b = current.bounds;
        if (!mesh || !b) return null;
        const rect = v.canvas.getBoundingClientRect(), px = clientX - rect.left, py = clientY - rect.top;
        const project = projector(v, b), p = mesh.p, t = mesh.t;
        let best = null, bestDepth = -Infinity;
        for (let k = 0; k + 2 < t.length; k += 3) {
            const ia = 3 * t[k], ib = 3 * t[k + 1], ic = 3 * t[k + 2];
            const a = project(p[ia], p[ia + 1], p[ia + 2]), c = project(p[ib], p[ib + 1], p[ib + 2]), d = project(p[ic], p[ic + 1], p[ic + 2]);
            const det = (c[1] - d[1]) * (a[0] - d[0]) + (d[0] - c[0]) * (a[1] - d[1]);
            if (Math.abs(det) < 1e-9) continue;
            const u = ((c[1] - d[1]) * (px - d[0]) + (d[0] - c[0]) * (py - d[1])) / det;
            const w2 = ((d[1] - a[1]) * (px - d[0]) + (a[0] - d[0]) * (py - d[1])) / det;
            const r = 1 - u - w2;
            if (u < 0 || w2 < 0 || r < 0) continue;
            const depth = u * a[2] + w2 * c[2] + r * d[2];
            if (depth > bestDepth) { bestDepth = depth; best = { ia, ib, ic, u, w2, r, a, c, d }; }
        }
        if (!best) return null;
        let x = best.u * p[best.ia] + best.w2 * p[best.ib] + best.r * p[best.ic];
        let y = best.u * p[best.ia + 1] + best.w2 * p[best.ib + 1] + best.r * p[best.ic + 1];
        let z = best.u * p[best.ia + 2] + best.w2 * p[best.ib + 2] + best.r * p[best.ic + 2];
        let snapped = 0, nearest = 9;
        for (const [index, s] of [[best.ia, best.a], [best.ib, best.c], [best.ic, best.d]]) {
            const gap = Math.hypot(s[0] - px, s[1] - py);
            if (gap <= nearest) { nearest = gap; snapped = 1; x = p[index]; y = p[index + 1]; z = p[index + 2]; }
        }
        // Vaate (x, y, z) = mudeli (x, z, −y).
        return [x, -z, y, snapped];
    }

    function setMesh(id, mesh) {
        const v = views[id];
        if (!v) return;
        v.section = null;
        v.marks = null;
        v.model = toView(mesh);
        v.bounds = boundsOf([v.model]);
        if (v.mode === 'model') draw(v);
    }

    function showModel(id) {
        const v = views[id];
        if (!v) return;
        stop(v);
        v.mode = 'model';
        draw(v);
    }

    function setSimulation(id, steps) {
        const v = views[id];
        if (!v) return;
        stop(v);
        v.steps = (steps || []).map(s => ({ label: s.label, angle: s.angle, frames: (s.frames || []).map(toView) }));
        const all = [];
        for (const s of v.steps) for (const f of s.frames) all.push(f);
        v.simBounds = boundsOf(all);
        v.step = Math.max(0, v.steps.length - 1);
        v.fraction = 1;
    }

    function showSimulation(id) {
        const v = views[id];
        if (!v) return;
        v.mode = 'sim';
        draw(v);
    }

    function stop(v) {
        v.playing = false;
        if (v.timer) { clearInterval(v.timer); v.timer = null; }
    }

    function simAction(id, action) {
        const v = views[id];
        if (!v) return;
        if (action === 'fit') { v.zoom = 1; draw(v); return; }
        if (!v.steps || v.steps.length === 0) return;
        if (action === 'play') {
            if (v.playing) { stop(v); draw(v); return; }
            v.mode = 'sim'; v.step = 0; v.fraction = 0; v.playing = true;
            v.timer = setInterval(() => {
                v.fraction += 0.03;
                if (v.fraction >= 1.4) {
                    if (v.step >= v.steps.length - 1) { v.fraction = 1; stop(v); }
                    else { v.step++; v.fraction = 0; }
                }
                draw(v);
            }, 40);
        } else if (action === 'prev') {
            stop(v);
            if (v.fraction < 1) v.fraction = 1; else v.step = Math.max(0, v.step - 1);
            v.fraction = 1;
        } else if (action === 'next') {
            stop(v);
            v.step = Math.min(v.steps.length - 1, v.step + 1);
            v.fraction = 1;
        }
        draw(v);
    }

    function currentMesh(v) {
        if (v.mode === 'sim' && v.steps && v.steps.length > 0) {
            const s = v.steps[Math.min(v.step, v.steps.length - 1)];
            const f = Math.min(1, Math.max(0, v.fraction));
            const k = Math.round(f * (s.frames.length - 1));
            return { mesh: s.frames[k], bounds: v.simBounds };
        }
        return { mesh: v.section ? v.section.mesh : v.model, bounds: v.bounds };
    }

    // Pööramisel/suumimisel: üks joonistus ekraani kaadri kohta, kerge kvaliteet (ilma servajoonteta, 1× pikslid);
    // 150 ms pärast viimast liigutust täiskvaliteediga (veebis oli 3D lohistades uimane, 15.12.2026).
    function interact(v) {
        v.fast = true;
        if (v.idle) clearTimeout(v.idle);
        v.idle = setTimeout(() => { v.fast = false; v.idle = null; draw(v); }, 150);
        if (v.frame) return;
        v.frame = requestAnimationFrame(() => { v.frame = null; paint(v); });
    }

    function draw(v) {
        if (v.frame) return;
        v.frame = requestAnimationFrame(() => { v.frame = null; paint(v); });
    }

    // Kolmnurkade normaalid mudeli koordinaatides (arvutatakse mudeli kohta üks kord).
    function normalsOf(mesh) {
        if (mesh.n) return mesh.n;
        const p = mesh.p, t = mesh.t, count = t.length / 3, out = new Float32Array(count * 3);
        for (let k = 0; k < count; k++) {
            const a = 3 * t[3 * k], c = 3 * t[3 * k + 1], d = 3 * t[3 * k + 2];
            const ux = p[c] - p[a], uy = p[c + 1] - p[a + 1], uz = p[c + 2] - p[a + 2];
            const vx = p[d] - p[a], vy = p[d + 1] - p[a + 1], vz = p[d + 2] - p[a + 2];
            let nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            const len = Math.hypot(nx, ny, nz);
            if (len < 1e-12) { nx = ny = nz = 0; } else { nx /= len; ny /= len; nz /= len; }
            out[3 * k] = nx; out[3 * k + 1] = ny; out[3 * k + 2] = nz;
        }
        mesh.n = out;
        return out;
    }

    const shadeColors = [];
    for (let i = 0; i <= 64; i++) {
        const s = 0.35 + 0.65 * i / 64;
        shadeColors.push('rgb(' + Math.round(150 * s) + ',' + Math.round(172 * s) + ',' + Math.round(198 * s) + ')');
    }

    function paint(v) {
        const canvas = v.canvas, ctx = v.ctx;
        const ratio = v.fast ? 1 : (window.devicePixelRatio || 1);
        const w = canvas.clientWidth, h = canvas.clientHeight;
        if (w === 0 || h === 0) return;
        if (canvas.width !== Math.round(w * ratio) || canvas.height !== Math.round(h * ratio)) {
            canvas.width = Math.round(w * ratio);
            canvas.height = Math.round(h * ratio);
        }
        ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
        ctx.clearRect(0, 0, w, h);
        const current = currentMesh(v);
        const mesh = current.mesh, b = current.bounds;
        if (!mesh || !b) {
            ctx.fillStyle = '#8693a0';
            ctx.font = '15px Segoe UI, Arial';
            ctx.textAlign = 'center';
            ctx.fillText(v.mode === 'sim' ? 'Simulatsioon ilmub, kui joonis on avatud.' : '3D-vaade ilmub, kui joonis on avatud.', w / 2, h / 2);
            return;
        }
        const yaw = v.yaw * Math.PI / 180, pitch = v.pitch * Math.PI / 180;
        const cyw = Math.cos(yaw), syw = Math.sin(yaw), cp = Math.cos(pitch), sp = Math.sin(pitch);
        const fit = Math.min(w, h) / (2 * b.r) * 0.9 * v.zoom;
        const p = mesh.p, t = mesh.t, n = p.length / 3;
        const sx = new Float64Array(n), sy = new Float64Array(n), sz = new Float64Array(n);
        for (let i = 0; i < n; i++) {
            const x = p[3 * i] - b.cx, y = p[3 * i + 1] - b.cy, z = p[3 * i + 2] - b.cz;
            const x1 = cyw * x + syw * z, z1 = -syw * x + cyw * z;
            sx[i] = w / 2 + x1 * fit;
            sy[i] = h / 2 - (cp * y - sp * z1) * fit;
            sz[i] = sp * y + cp * z1;
        }
        const count = t.length / 3, order = new Array(count), depth = new Float64Array(count);
        for (let k = 0; k < count; k++) {
            order[k] = k;
            depth[k] = sz[t[3 * k]] + sz[t[3 * k + 1]] + sz[t[3 * k + 2]];
        }
        order.sort((a, c) => depth[a] - depth[c]);
        const lightLength = Math.hypot(0.3, 0.5, 0.81), lx = 0.3 / lightLength, ly = 0.5 / lightLength, lz = 0.81 / lightLength;
        const normals = normalsOf(mesh), fast = v.fast;
        ctx.lineWidth = 0.6;
        ctx.lineJoin = 'round';
        let last = -1;
        for (const k of order) {
            const nx = normals[3 * k], ny = normals[3 * k + 1], nz = normals[3 * k + 2];
            if (nx === 0 && ny === 0 && nz === 0) continue;
            // Normaal vaate koordinaatides (kahepoolne: varjutus |n·valgus|).
            const vxn = cyw * nx + syw * nz, z1 = -syw * nx + cyw * nz;
            const vyn = cp * ny - sp * z1, vzn = sp * ny + cp * z1;
            const shade = Math.round(64 * Math.abs(vxn * lx + vyn * ly + vzn * lz));
            if (shade !== last) {
                last = shade;
                ctx.fillStyle = shadeColors[shade];
                ctx.strokeStyle = shadeColors[shade];
            }
            const a = t[3 * k], c = t[3 * k + 1], d = t[3 * k + 2];
            ctx.beginPath();
            ctx.moveTo(sx[a], sy[a]);
            ctx.lineTo(sx[c], sy[c]);
            ctx.lineTo(sx[d], sy[d]);
            ctx.closePath();
            ctx.fill();
            if (!fast) ctx.stroke();
        }
        if (v.mode !== 'sim') {
            const project = projector(v, b);
            ctx.strokeStyle = '#d61f45';
            ctx.lineWidth = 2;
            if (v.section) {
                const s = v.section.lines;
                ctx.beginPath();
                for (let i = 0; i + 5 < s.length; i += 6) {
                    const a = project(s[i], s[i + 1], s[i + 2]), c = project(s[i + 3], s[i + 4], s[i + 5]);
                    ctx.moveTo(a[0], a[1]);
                    ctx.lineTo(c[0], c[1]);
                }
                ctx.stroke();
            }
            if (v.marks && v.marks.length >= 3) {
                const m = v.marks, a = project(m[0], m[1], m[2]);
                ctx.strokeRect(a[0] - 4, a[1] - 4, 8, 8);
                if (m.length >= 6) {
                    const c = project(m[3], m[4], m[5]);
                    ctx.strokeRect(c[0] - 4, c[1] - 4, 8, 8);
                    ctx.beginPath();
                    ctx.moveTo(a[0], a[1]);
                    ctx.lineTo(c[0], c[1]);
                    ctx.stroke();
                }
            }
        }
        if (v.mode === 'sim' && v.steps && v.steps.length > 0) {
            const s = v.steps[Math.min(v.step, v.steps.length - 1)];
            const f = Math.min(1, Math.max(0, v.fraction));
            ctx.fillStyle = '#006070';
            ctx.font = 'bold 15px Segoe UI, Arial';
            ctx.textAlign = 'left';
            ctx.fillText('Samm ' + (v.step + 1) + '/' + v.steps.length + ' · ' + s.label + ' · ' + (Math.round(s.angle * f * 10) / 10).toLocaleString() + '° / ' + s.angle.toLocaleString() + '°', 12, 22);
            ctx.font = '12px Segoe UI, Arial';
            ctx.fillStyle = '#5b6876';
            ctx.fillText('Painutamise järjekord 3D-s; kokkupõrkeid tööriistade ja pingiga ei kontrollita.', 12, 40);
        }
    }

    function download(name, bytes) {
        const data = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
        const url = URL.createObjectURL(new Blob([data], { type: 'application/octet-stream' }));
        const link = document.createElement('a');
        link.href = url;
        link.download = name;
        document.body.appendChild(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 5000);
    }

    // Hiire asukoht SVG-i kasutajaühikutes (joonistamine): ekraanikoordinaadid → viewBox.
    function svgPoint(id, clientX, clientY) {
        const svg = document.getElementById(id);
        if (!svg || !svg.getScreenCTM) return null;
        const matrix = svg.getScreenCTM();
        if (!matrix) return null;
        const point = new DOMPoint(clientX, clientY).matrixTransform(matrix.inverse());
        const box = svg.viewBox && svg.viewBox.baseVal;
        return [point.x, point.y, box ? box.width : 0, box ? box.height : 0];
    }

    // Vaataja suum (1.13.11): ratas suumib hiire kohalt, parem või keskmine nupp nihutab, topeltklõps taastab. Blazor asendab SVG iga
    // ümberjoonistusega, seepärast hoitakse vaadet siin (id + key) ja pannakse pärast joonistamist tagasi.
    const svgViews = {};
    function svgView(id, key) {
        const svg = document.getElementById(id);
        if (!svg) return;
        const base = svg.getAttribute('viewBox');
        let state = svgViews[id];
        if (!state || state.key !== key || state.base !== base) state = svgViews[id] = { key, base, box: null };
        if (state.box) svg.setAttribute('viewBox', state.box.join(' '));
        if (svg.dataset.lmZoom) return;
        svg.dataset.lmZoom = '1';
        const current = () => { const b = svg.viewBox.baseVal; return [b.x, b.y, b.width, b.height]; };
        const at = e => new DOMPoint(e.clientX, e.clientY).matrixTransform(svg.getScreenCTM().inverse());
        const apply = box => { svgViews[id].box = box; svg.setAttribute('viewBox', box.join(' ')); };
        svg.addEventListener('wheel', e => {
            e.preventDefault();
            const p = at(e), b = current(), f = e.deltaY < 0 ? 0.8 : 1.25;
            apply([p.x - (p.x - b[0]) * f, p.y - (p.y - b[1]) * f, b[2] * f, b[3] * f]);
        }, { passive: false });
        let drag = null;
        svg.addEventListener('pointerdown', e => {
            if (e.button !== 1 && e.button !== 2) return;
            e.preventDefault();
            drag = { p: at(e), b: current() };
            svg.setPointerCapture(e.pointerId);
        });
        svg.addEventListener('pointermove', e => {
            if (!drag) return;
            const p = at(e), b = current();
            apply([b[0] - (p.x - drag.p.x), b[1] - (p.y - drag.p.y), b[2], b[3]]);
        });
        svg.addEventListener('pointerup', e => { if (drag) { drag = null; svg.releasePointerCapture(e.pointerId); } });
        svg.addEventListener('contextmenu', e => e.preventDefault());
        svg.addEventListener('dblclick', () => { svgViews[id].box = null; svg.setAttribute('viewBox', svgViews[id].base); });
    }

    // Pilt (JPG, BMP, GIF, WEBP) → PNG brauseri enda dekoodriga, sest Core loeb ainult PNG-d (Windowsis teeb seda System.Drawing).
    async function toPng(bytes) {
        const data = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
        const bitmap = await createImageBitmap(new Blob([data]));
        const canvas = document.createElement('canvas');
        canvas.width = bitmap.width;
        canvas.height = bitmap.height;
        const context = canvas.getContext('2d');
        context.fillStyle = '#fff';
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.drawImage(bitmap, 0, 0);
        const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
        return new Uint8Array(await blob.arrayBuffer());
    }

    // Windowsi programmi (Lehemeister.exe) üleslaadimine NAS-i osadena (kasutaja soov 19.12.2026: koht NAS-is, kuhu exe panna).
    // Fail loetakse kettalt File.slice-iga, sest ~170 MB ei mahu Blazori mällu. Väli asub .drop-zone sees: klõps valib, lohistamine töötab ka.
    // ref: DotNetObjectReference meetoditega Progress(protsent) ja Done(ok, tekst).
    // calculator = true: kalkulaatori pakk (Calculaator.zip, kaust valmis\\Calculaator kokku pakituna); versioon võetakse failinimest.
    // calculator = null (1.13.37, Haldus → Arvutid): mitu faili korraga, liik laiendi järgi (.exe = Lehemeister, .zip = kalkulaator).
    function releaseUpload(inputId, ref, calculator) {
        const input = document.getElementById(inputId);
        if (!input || input.dataset.bound) return;
        input.dataset.bound = '1';
        let busy = false;
        input.addEventListener('change', async () => {
            const files = Array.from(input.files || []);
            if (files.length === 0 || busy) return;
            busy = true;
            try {
                const kinds = files.map(file => calculator === null ? /\.zip$/i.test(file.name) : calculator);
                files.forEach((file, i) => {
                    if (kinds[i] && !/\.zip$/i.test(file.name)) throw new Error('Vali kalkulaatori ZIP-fail (Build-Exe loob artifacts\\Calculaator-X.zip).');
                    if (!kinds[i] && !/\.exe$/i.test(file.name)) throw new Error('Vali Lehemeister.exe (Build-Exe loodud kaust artifacts\\Windows-X).');
                });
                if (kinds.filter(k => k).length > 1 || kinds.filter(k => !k).length > 1) throw new Error('Vali üks Lehemeister.exe ja/või üks kalkulaatori ZIP.');
                const total = files.reduce((sum, file) => sum + Math.max(1, file.size), 0);
                let sent = 0;
                const done = [];
                await ref.invokeMethodAsync('Progress', 0);
                for (let i = 0; i < files.length; i++) {
                    const file = files[i], calc = kinds[i];
                    const named = calc ? /(\d+(?:\.\d+){1,3})/.exec(file.name) : null;
                    const action = (calc ? 'calc_put' : 'release_put') + (named ? '&v=' + named[1] : '');
                    const size = 1536 * 1024, parts = Math.max(1, Math.ceil(file.size / size));
                    const id = Array.from(crypto.getRandomValues(new Uint8Array(12)), b => b.toString(16).padStart(2, '0')).join('');
                    let reply = null;
                    for (let part = 0; part < parts; part++) {
                        const body = file.slice(part * size, Math.min(file.size, (part + 1) * size));
                        const response = await fetch('api.php?a=' + action + '&id=' + id + '&part=' + part + '&last=' + (part === parts - 1 ? '1' : '0'), {
                            method: 'POST', credentials: 'same-origin', headers: { 'X-Lehemeister': '1', 'Content-Type': 'application/octet-stream' }, body
                        });
                        try { reply = await response.json(); } catch (e) { reply = null; }
                        if (!response.ok || !reply || reply.ok !== true) throw new Error((done.length ? done.join(', ') + ' on NAS-is. ' : '') + file.name + ': ' + (reply && reply.error ? reply.error : 'NAS vastas ' + response.status + '.'));
                        sent += body.size;
                        await ref.invokeMethodAsync('Progress', Math.min(99, Math.round(sent * 100 / total)));
                    }
                    const version = reply && reply.release ? String(reply.release.version) : '';
                    done.push(calculator === null ? (calc ? 'kalkulaator ' : 'Lehemeister ') + version : version);
                }
                await ref.invokeMethodAsync('Done', true, done.join(', '));
            } catch (e) {
                await ref.invokeMethodAsync('Done', false, e && e.message ? e.message : 'Üleslaadimine katkes.');
            } finally {
                busy = false;
                input.value = '';
            }
        });
    }

    return { init, setMesh, setSection, setMarks, pick3d, showModel, setSimulation, showSimulation, simAction, download, svgPoint, svgView, toPng, releaseUpload };
})();
