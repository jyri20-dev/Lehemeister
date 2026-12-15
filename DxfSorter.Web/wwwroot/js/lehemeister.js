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
        canvas.addEventListener('pointerdown', e => { drag = { x: e.clientX, y: e.clientY }; canvas.setPointerCapture(e.pointerId); });
        canvas.addEventListener('pointermove', e => {
            if (!drag) return;
            v.yaw += (e.clientX - drag.x) * 0.5;
            v.pitch = Math.max(-89, Math.min(89, v.pitch + (e.clientY - drag.y) * 0.5));
            drag = { x: e.clientX, y: e.clientY };
            draw(v);
        });
        canvas.addEventListener('pointerup', () => { drag = null; });
        canvas.addEventListener('wheel', e => {
            e.preventDefault();
            v.zoom = Math.max(0.2, Math.min(20, v.zoom * (e.deltaY < 0 ? 1.15 : 1 / 1.15)));
            draw(v);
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

    function setMesh(id, mesh) {
        const v = views[id];
        if (!v) return;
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
        return { mesh: v.model, bounds: v.bounds };
    }

    function draw(v) {
        const canvas = v.canvas, ctx = v.ctx;
        const ratio = window.devicePixelRatio || 1;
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
        const light = [0.3, 0.5, 0.81], lightLength = Math.hypot(0.3, 0.5, 0.81);
        for (const k of order) {
            const a = t[3 * k], c = t[3 * k + 1], d = t[3 * k + 2];
            // Normaal vaate koordinaatides (kahepoolne: varjutus |n·valgus|).
            const ux = sx[c] - sx[a], uy = -(sy[c] - sy[a]), uz = sz[c] - sz[a];
            const vx = sx[d] - sx[a], vy = -(sy[d] - sy[a]), vz = sz[d] - sz[a];
            let nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            const len = Math.hypot(nx, ny, nz);
            if (len < 1e-9) continue;
            nx /= len; ny /= len; nz /= len;
            const shade = 0.35 + 0.65 * Math.abs(nx * light[0] + ny * light[1] + nz * light[2]) / lightLength;
            const color = 'rgb(' + Math.round(150 * shade) + ',' + Math.round(172 * shade) + ',' + Math.round(198 * shade) + ')';
            ctx.fillStyle = color;
            ctx.strokeStyle = color;
            ctx.lineWidth = 0.6;
            ctx.beginPath();
            ctx.moveTo(sx[a], sy[a]);
            ctx.lineTo(sx[c], sy[c]);
            ctx.lineTo(sx[d], sy[d]);
            ctx.closePath();
            ctx.fill();
            ctx.stroke();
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
        return [point.x, point.y];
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

    return { init, setMesh, showModel, setSimulation, showSimulation, simAction, download, svgPoint, toPng };
})();
