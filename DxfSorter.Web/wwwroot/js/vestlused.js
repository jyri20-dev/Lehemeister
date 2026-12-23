// Vestluse lehe brauseripool (1.16.0): failid (valik, lohistamine, kleepimine) ja nende üleslaadimine osadena, kirjutamisväli,
// ajajoone kerimine, joonise suurendamine, märguheli ja akna pealkiri. Failid jäävad brauserisse, C# hoiab ainult nende andmeid.
window.lmChat = (function () {
    const files = new Map();
    let seq = 0;
    let audio = null;
    const pastedNames = new Map();

    const two = n => String(n).padStart(2, '0');
    const coarse = () => !!(window.matchMedia && window.matchMedia('(pointer: coarse)').matches);
    const call = (ref, method, arg) => { if (ref) ref.invokeMethodAsync(method, arg).catch(() => { }); };

    function load(name) { try { return localStorage.getItem('lehemeister.vestlus.' + name) || ''; } catch (e) { return ''; } }
    function save(name, value) { try { localStorage.setItem('lehemeister.vestlus.' + name, value); } catch (e) { } }

    // NAS lubab failinime kuni 180 baiti: lühendame laiendit alles jättes.
    function fit(name) {
        const encoder = new TextEncoder();
        if (encoder.encode(name).length <= 180) return name;
        const dot = name.lastIndexOf('.'), ext = dot > 0 ? name.slice(dot) : '';
        const chars = Array.from(dot > 0 ? name.slice(0, dot) : name);
        while (chars.length && encoder.encode(chars.join('') + ext).length > 180) chars.pop();
        return chars.join('') + ext;
    }

    function add(list, pasted) {
        return Array.from(list).map(file => {
            let name = file.name || 'fail';
            if (pasted && /^image\.(png|jpe?g|gif|bmp|webp)$/i.test(name)) {
                const d = new Date();
                const stamp = 'Pilt ' + d.getFullYear() + '-' + two(d.getMonth() + 1) + '-' + two(d.getDate()) + ' ' +
                    two(d.getHours()) + '.' + two(d.getMinutes()) + '.' + two(d.getSeconds());
                const count = (pastedNames.get(stamp) || 0) + 1;
                pastedNames.set(stamp, count);
                name = stamp + (count > 1 ? '-' + count : '') + name.slice(name.lastIndexOf('.')).toLowerCase();
            }
            // eelvaade.png on NAS-is märgitud eelvaate nimi (peidetakse manustest): kasutaja faili nimetame ümber.
            if (name.toLowerCase() === 'eelvaade.png') name = 'eelvaade-pilt.png';
            const key = 'f' + (++seq) + '_' + Date.now();
            const url = /^image\/(png|jpe?g|gif|bmp|webp)$/i.test(file.type) ? URL.createObjectURL(file) : '';
            files.set(key, { file, url });
            return { key, name: fit(name), size: file.size, type: file.type || '', url };
        });
    }

    function remove(key) {
        const entry = files.get(key);
        if (entry && entry.url) URL.revokeObjectURL(entry.url);
        files.delete(key);
    }

    // Tühi tekst = õnnestus, muidu veateade.
    async function uploadPart(key, url, start, end) {
        const entry = files.get(key);
        if (!entry) return 'Fail ei ole enam saadaval – lisa see uuesti.';
        let response;
        try {
            response = await fetch(url, {
                method: 'POST', credentials: 'same-origin', body: entry.file.slice(start, end),
                headers: { 'X-Lehemeister': '1', 'Content-Type': 'application/octet-stream' }
            });
        } catch (e) {
            return 'Ühendus NAS-iga katkes.';
        }
        try {
            const data = await response.json();
            return data.ok ? '' : (data.error || 'NAS-i viga (' + response.status + ').');
        } catch (e) {
            return 'NAS vastas ootamatult (' + response.status + ').';
        }
    }

    function grow(area) {
        if (!area) return;
        area.style.height = 'auto';
        area.style.height = Math.min(area.scrollHeight + 2, 180) + 'px';
    }

    // Enter saadab (Shift+Enter teeb uue rea; puuteekraanil jääb Enter uueks reaks), kleebitud ja lohistatud failid lisatakse.
    function composer(area, input, ref) {
        if (area) {
            area._ref = ref;
            if (!area._lm) {
                area._lm = true;
                area.addEventListener('keydown', e => {
                    if (e.key !== 'Enter' || e.shiftKey || e.ctrlKey || e.altKey || e.isComposing || coarse()) return;
                    e.preventDefault();
                    call(area._ref, 'EnterAsync', area.value);
                });
                area.addEventListener('input', () => grow(area));
                area.addEventListener('paste', e => {
                    const data = e.clipboardData, list = data && data.files;
                    if (!list || !list.length) return;
                    // Word, Excel jt panevad teksti kõrvale sellest ka pildi: siis kleebitakse tekst, mitte pilt.
                    if (Array.from(data.types || []).includes('text/plain') && Array.from(list).every(f => f.type.startsWith('image/'))) return;
                    e.preventDefault();
                    call(area._ref, 'FilesAsync', add(list, true));
                });
            }
            grow(area);
        }
        if (input) {
            input._ref = ref;
            if (!input._lm) {
                input._lm = true;
                input.addEventListener('change', () => {
                    if (input.files.length) call(input._ref, 'FilesAsync', add(input.files, false));
                    input.value = '';
                });
            }
        }
        const zone = area && area.closest('.vs-pane');
        if (!zone) return;
        zone._ref = ref;
        if (zone._lm) return;
        zone._lm = true;
        let depth = 0;
        const hasFiles = e => e.dataTransfer && Array.from(e.dataTransfer.types || []).includes('Files');
        const over = on => zone.classList.toggle('vs-dropping', on);
        zone.addEventListener('dragenter', e => { if (hasFiles(e)) { e.preventDefault(); depth++; over(true); } });
        zone.addEventListener('dragover', e => { if (hasFiles(e)) e.preventDefault(); });
        zone.addEventListener('dragleave', e => { if (hasFiles(e) && --depth <= 0) { depth = 0; over(false); } });
        zone.addEventListener('drop', e => {
            if (!hasFiles(e)) return;
            e.preventDefault();
            depth = 0;
            over(false);
            if (zone.querySelector('.vs-composer textarea')) call(zone._ref, 'FilesAsync', add(e.dataTransfer.files, false));
        });
    }

    function insert(area, text) {
        if (!area) return;
        const start = area.selectionStart ?? area.value.length, end = area.selectionEnd ?? start;
        area.value = area.value.slice(0, start) + text + area.value.slice(end);
        area.selectionStart = area.selectionEnd = start + text.length;
        area.dispatchEvent(new Event('input', { bubbles: true }));
        area.focus();
    }

    function focus(element) { if (element) element.focus(); }

    // Arvutis saab väli kohe fookuse, puuteekraanil mitte (klaviatuur kataks vestluse).
    function autofocus(element) { if (element && !coarse()) element.focus(); }

    // Avanenud menüü keritakse ajajoonel nähtavale.
    function nearest(element) {
        const box = element && element.closest('.vs-scroll, .vs-rows');
        if (!box) return;
        const outer = box.getBoundingClientRect(), inner = element.getBoundingClientRect();
        if (inner.bottom > outer.bottom - 6) box.scrollTop += inner.bottom - outer.bottom + 6;
        else if (inner.top < outer.top + 6) box.scrollTop -= outer.top + 6 - inner.top;
    }

    // Ajajoon: kui lugeja on lõpus, jääb ta lõppu ka siis, kui sõnumeid või pilte lisandub.
    function watch(box) {
        if (!box || box._lm) return;
        box._lm = true;
        box._bottom = true;
        box.addEventListener('scroll', () => {
            box._bottom = box.scrollHeight - box.scrollTop - box.clientHeight < 90;
            box.parentElement.classList.toggle('vs-away', !box._bottom);
        }, { passive: true });
        const observer = new ResizeObserver(() => { if (box._bottom) box.scrollTop = box.scrollHeight; });
        observer.observe(box);
        if (box.firstElementChild) observer.observe(box.firstElementChild);
    }

    function scrollTo(box, element, offset) {
        box.scrollTop += element.getBoundingClientRect().top - box.getBoundingClientRect().top - offset;
    }

    // Vestluse avamine: esimese uue sõnumi juurde, muidu lõppu.
    function open(box, id) {
        if (!box) return;
        watch(box);
        const target = id && document.getElementById(id);
        if (target) {
            box._bottom = false;
            scrollTo(box, target, 24);
        } else {
            box._bottom = true;
            box.scrollTop = box.scrollHeight;
        }
        box.parentElement.classList.toggle('vs-away', !box._bottom && box.scrollHeight - box.scrollTop - box.clientHeight >= 90);
    }

    function bottom(box) {
        if (!box) return;
        box._bottom = true;
        box.scrollTop = box.scrollHeight;
        box.parentElement.classList.remove('vs-away');
    }

    function reveal(box, id) {
        const element = document.getElementById(id);
        if (!box || !element) return;
        scrollTo(box, element, box.clientHeight / 3);
        element.classList.add('vs-flash');
        setTimeout(() => element.classList.remove('vs-flash'), 1600);
    }

    // Joonise eelvaade: rullik ja näpistamine suurendavad, lohistamine nihutab, topeltklõps taastab.
    function zoom(host) {
        const svg = host && host.querySelector('svg');
        if (!svg || svg._lm) return;
        svg._lm = true;
        const base = svg.getAttribute('viewBox');
        const box = () => { const b = svg.viewBox.baseVal; return [b.x, b.y, b.width, b.height]; };
        const at = (x, y) => new DOMPoint(x, y).matrixTransform(svg.getScreenCTM().inverse());
        const set = b => svg.setAttribute('viewBox', b.join(' '));
        const scale = (f, x, y) => {
            const p = at(x, y), b = box();
            set([p.x - (p.x - b[0]) * f, p.y - (p.y - b[1]) * f, b[2] * f, b[3] * f]);
        };
        svg.addEventListener('wheel', e => { e.preventDefault(); scale(e.deltaY < 0 ? 0.8 : 1.25, e.clientX, e.clientY); }, { passive: false });
        const pointers = new Map();
        let spread = 0;
        svg.addEventListener('pointerdown', e => {
            e.preventDefault();
            svg.setPointerCapture(e.pointerId);
            pointers.set(e.pointerId, [e.clientX, e.clientY]);
            spread = 0;
        });
        svg.addEventListener('pointermove', e => {
            const last = pointers.get(e.pointerId);
            if (!last) return;
            if (pointers.size === 1) {
                const a = at(last[0], last[1]), c = at(e.clientX, e.clientY), b = box();
                set([b[0] - (c.x - a.x), b[1] - (c.y - a.y), b[2], b[3]]);
            }
            pointers.set(e.pointerId, [e.clientX, e.clientY]);
            if (pointers.size === 2) {
                const [p, q] = [...pointers.values()];
                const distance = Math.hypot(p[0] - q[0], p[1] - q[1]);
                if (spread && distance) scale(spread / distance, (p[0] + q[0]) / 2, (p[1] + q[1]) / 2);
                spread = distance;
            }
        });
        const up = e => { pointers.delete(e.pointerId); spread = 0; };
        svg.addEventListener('pointerup', up);
        svg.addEventListener('pointercancel', up);
        svg.addEventListener('dblclick', () => svg.setAttribute('viewBox', base));
        svg.addEventListener('contextmenu', e => e.preventDefault());
    }

    function beep() {
        try {
            audio = audio || new (window.AudioContext || window.webkitAudioContext)();
            if (audio.state === 'suspended') audio.resume();
            const now = audio.currentTime;
            [880, 1175].forEach((frequency, i) => {
                const tone = audio.createOscillator(), gain = audio.createGain(), at = now + i * 0.11;
                tone.type = 'sine';
                tone.frequency.value = frequency;
                gain.gain.setValueAtTime(0.0001, at);
                gain.gain.exponentialRampToValueAtTime(0.09, at + 0.02);
                gain.gain.exponentialRampToValueAtTime(0.0001, at + 0.18);
                tone.connect(gain).connect(audio.destination);
                tone.start(at);
                tone.stop(at + 0.2);
            });
        } catch (e) { }
    }

    function title(unread) { document.title = unread > 0 ? '(' + unread + ') Lehemeister' : 'Lehemeister'; }

    function visible() { return document.visibilityState !== 'hidden'; }

    // Kohtvõrgu http-lehel ei ole navigator.clipboard saadaval: siis vana kopeerimisviis.
    async function copy(text) {
        try { await navigator.clipboard.writeText(text); return true; } catch (e) { }
        const area = document.createElement('textarea');
        area.value = text;
        area.style.position = 'fixed';
        area.style.opacity = '0';
        document.body.appendChild(area);
        area.select();
        let ok = false;
        try { ok = document.execCommand('copy'); } catch (e) { }
        area.remove();
        return ok;
    }

    async function blob(url, type) {
        try {
            const response = await fetch(url, { credentials: 'same-origin' });
            if (!response.ok) return '';
            return URL.createObjectURL(new Blob([await response.arrayBuffer()], { type }));
        } catch (e) {
            return '';
        }
    }

    function revoke(url) { if (url) URL.revokeObjectURL(url); }

    return { load, save, remove, uploadPart, composer, insert, focus, autofocus, nearest, open, bottom, reveal, zoom, beep, title, visible, copy, blob, revoke };
})();
