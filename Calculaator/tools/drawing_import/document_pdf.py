"""PDF access with permissive libraries only.

PDFium through pypdfium2 (BSD-3/Apache-2.0) opens, checks passwords and renders;
pdfminer.six (MIT) reads vector paths, text and image placements.

Every coordinate this module returns is in one space, called page space here:
unrotated, local to the effective crop box, y pointing down, in PDF points times
/UserUnit. This is the space the previous MuPDF-based code used. The displayed
(rotated) page is page space mapped by rotation_matrix().
"""
import ctypes, io, itertools, math
from pathlib import Path

import pypdfium2 as pdfium
import pypdfium2.raw as pdfium_c
from pdfminer.converter import PDFPageAggregator
from pdfminer.layout import LTChar, LTCurve, LTFigure, LTImage
from pdfminer.pdfdocument import PDFDocument
from pdfminer.pdfinterp import PDFPageInterpreter, PDFResourceManager
from pdfminer.pdfpage import PDFPage
from pdfminer.pdfparser import PDFParser
from pdfminer.pdftypes import list_value, resolve1, stream_value
from pdfminer.psparser import literal_name

FUZZ = 1e-3  # outward pixel rounding tolerance, as MuPDF's fz_round_rect


class PasswordRequired(Exception):
    """The PDF needs a user password."""


class InvalidPdf(ValueError):
    """The PDF cannot be opened or read."""


def _then(first, second):
    a, b, c, d, e, f = first; g, h, i, j, k, l = second
    return [g*a+i*b, h*a+j*b, g*c+i*d, h*c+j*d, g*e+i*f+k, h*e+j*f+l]


def _inverse(m):
    a, b, c, d, e, f = m; det = a*d-b*c
    ia, ib, ic, id_ = d/det, -b/det, -c/det, a/det
    return [ia, ib, ic, id_, -ia*e-ic*f, -ib*e-id_*f]


def _apply(m, p):
    a, b, c, d, e, f = m; x, y = p
    return (a*x+c*y+e, b*x+d*y+f)


def _rotation(width, height, rotation):
    """Page space (unrotated w x h, y down) to the displayed page, clockwise."""
    return {0: [1, 0, 0, 1, 0, 0], 90: [0, 1, -1, 0, height, 0],
            180: [-1, 0, 0, -1, width, height], 270: [0, -1, 1, 0, 0, width]}[rotation]


class _Aggregator(PDFPageAggregator):
    """Keeps each glyph's oriented quad, which pdfminer reduces to an axis-aligned box.

    Pattern fills and strokes are not line art (MuPDF's drawing extraction leaves them
    out too); a path painted only with a pattern is dropped.
    """

    def paint_path(self, gstate, stroke, fill, evenodd, path):
        fill = fill and getattr(gstate.ncs, 'name', None) != 'Pattern'
        stroke = stroke and getattr(gstate.scs, 'name', None) != 'Pattern'
        if stroke or fill:
            super().paint_path(gstate, stroke, fill, evenodd, path)

    def render_char(self, matrix, font, fontsize, scaling, rise, cid, ncs, graphicstate):
        adv = super().render_char(matrix, font, fontsize, scaling, rise, cid, ncs, graphicstate)
        item = self.cur_item._objs[-1]
        if font.is_vertical():
            x0, y0, x1, y1 = item.bbox
            item.quad_user = [(x0, y1), (x1, y1), (x1, y0), (x0, y0)]
        else:
            low = font.get_descent()*fontsize+rise; high = low+fontsize
            item.quad_user = [_apply(matrix, p) for p in ((0, high), (adv, high), (adv, low), (0, low))]
        item.fontsize = fontsize
        return adv


class _Interpreter(PDFPageInterpreter):
    """Reads in raw, unrotated PDF user space; pdfminer itself applies /Rotate and the MediaBox origin."""

    def process_page(self, page):
        identity = (1, 0, 0, 1, 0, 0)
        self.device.begin_page(page, identity)
        self.render_contents(page.resources, page.contents, ctm=identity)
        self.device.end_page(page)

    # Clipping, as MuPDF's drawing extraction applies it: a painted path whose box lies
    # wholly outside the current clip box is invisible and is not returned. The clip is
    # tracked as an axis-aligned box in user space (W/W* paths and form BBoxes).
    _clip = None
    _pending_clip = False
    _form_bbox = None

    def dup(self):
        interp = super().dup()
        interp._clip = self._clip
        return interp

    def init_state(self, ctm):
        super().init_state(ctm)
        if self._form_bbox is not None:
            x0, y0, x1, y1 = self._form_bbox
            self._clip = _intersect(self._clip, _box([_apply(ctm, p) for p in ((x0, y0), (x1, y0), (x1, y1), (x0, y1))]))
            self._form_bbox = None

    def do_Do(self, xobjid_arg):
        # The form's sub-interpreter is created by dup() inside super().do_Do; pass its BBox along.
        original = self.dup
        def dup_with_bbox():
            interp = original()
            try:
                xobj = stream_value(self.xobjmap[literal_name(xobjid_arg)])
                interp._form_bbox = [float(resolve1(v)) for v in list_value(xobj['BBox'])]
            except Exception:
                interp._form_bbox = None
            return interp
        self.dup = dup_with_bbox
        try:
            super().do_Do(xobjid_arg)
        finally:
            del self.dup

    def get_current_state(self):
        ctm, text, graphic = super().get_current_state()
        graphic.clip_box = self._clip
        return ctm, text, graphic

    def set_current_state(self, state):
        super().set_current_state(state)
        self._clip = getattr(state[2], 'clip_box', None)

    def do_W(self):
        self._pending_clip = True

    def do_W_a(self):
        self._pending_clip = True

    def _path_box(self):
        points = []
        for op in self.curpath:
            values = op[1:]
            points.extend(_apply(self.ctm, (float(values[i]), float(values[i+1]))) for i in range(0, len(values)-1, 2))
        return _box(points) if points else None

    def _paint(self, paint):
        box = self._path_box()
        visible = True
        if box is not None and self._clip is not None:
            a, b, c, d, _, _ = self.ctm
            margin = float(self.graphicstate.linewidth or 0)*math.sqrt(abs(a*d-b*c))/2
            x0, y0, x1, y1 = self._clip
            visible = not (box[2]+margin < x0 or box[0]-margin > x1 or box[3]+margin < y0 or box[1]-margin > y1)
        if self._pending_clip:
            self._clip = _intersect(self._clip, box)
            self._pending_clip = False
        if visible:
            paint()
        else:
            self.curpath = []

    def do_n(self): self._paint(super().do_n)
    def do_S(self): self._paint(super().do_S)
    def do_s(self): self._paint(super().do_s)
    def do_f(self): self._paint(super().do_f)
    def do_F(self): self._paint(super().do_F)
    def do_f_a(self): self._paint(super().do_f_a)
    def do_B(self): self._paint(super().do_B)
    def do_B_a(self): self._paint(super().do_B_a)
    def do_b(self): self._paint(super().do_b)
    def do_b_a(self): self._paint(super().do_b_a)


def _box(points):
    xs = [p[0] for p in points]; ys = [p[1] for p in points]
    return (min(xs), min(ys), max(xs), max(ys))


def _intersect(clip, box):
    if box is None:
        return clip
    if clip is None:
        return box
    x0, y0 = max(clip[0], box[0]), max(clip[1], box[1])
    # An empty intersection stays as an empty box: everything after it is clipped away.
    return (x0, y0, max(x0, min(clip[2], box[2])), max(y0, min(clip[3], box[3])))


class PdfFile:
    """An open PDF. Use as a context manager."""

    def __init__(self, source):
        data = bytes(source) if isinstance(source, (bytes, bytearray, memoryview)) else Path(source).read_bytes()
        self._data = data
        try:
            self._pdf = pdfium.PdfDocument(data)
        except pdfium.PdfiumError as exc:
            if exc.err_code == pdfium_c.FPDF_ERR_PASSWORD:
                raise PasswordRequired() from exc
            raise InvalidPdf(str(exc)) from exc
        self._miner = None

    def __len__(self):
        return len(self._pdf)

    def __enter__(self):
        return self

    def __exit__(self, *exc):
        self.close()

    def close(self):
        if self._pdf is not None:
            self._pdf.close(); self._pdf = None

    def _miner_page(self, index):
        try:
            if self._miner is None:
                self._miner = PDFDocument(PDFParser(io.BytesIO(self._data)))
            return next(itertools.islice(PDFPage.create_pages(self._miner), index, None))
        except StopIteration as exc:
            raise InvalidPdf('page tree') from exc
        except Exception as exc:
            raise InvalidPdf(str(exc)) from exc

    def page(self, index):
        if not 0 <= index < len(self):
            raise IndexError(index)
        return PdfPage(self, index)


class PdfPage:
    def __init__(self, file, index):
        self._file = file; self.index = index
        self._page = file._pdf[index]
        self.rotation = self._page.get_rotation() % 360
        left, bottom, right, top = self._page.get_bbox()
        self._box = (min(left, right), min(bottom, top), max(left, right), max(bottom, top))
        self._miner = None
        unit = 1.0
        try:
            raw = file._miner_page(index).attrs.get('UserUnit', 1)
            unit = float(raw.resolve() if hasattr(raw, 'resolve') else raw)
        except InvalidPdf:
            raise
        except Exception:
            unit = 1.0
        self.user_unit = unit if math.isfinite(unit) and unit > 0 else 1.0
        l, b, r, t = self._box
        # Unrotated page-space size.
        self.width = (r-l)*self.user_unit; self.height = (t-b)*self.user_unit
        self._layout = None
        self._lines = None

    # -- geometry -----------------------------------------------------------
    @property
    def displayed_size(self):
        """Width and height of the page as shown, after /Rotate."""
        return (self.height, self.width) if self.rotation in (90, 270) else (self.width, self.height)

    def rotation_matrix(self):
        return _rotation(self.width, self.height, self.rotation)

    def _user_to_page(self):
        l, b, r, t = self._box; u = self.user_unit
        return [u, 0, 0, -u, -l*u, t*u]

    def _point(self, p):
        return _apply(self._user_to_page(), p)

    # -- content ------------------------------------------------------------
    def _analyse(self):
        if self._layout is None:
            manager = PDFResourceManager(caching=True)
            # No layout analysis: glyphs stay in content order (text_lines builds the lines).
            device = _Aggregator(manager, laparams=None)
            try:
                _Interpreter(manager, device).process_page(self._file._miner_page(self.index))
            except InvalidPdf:
                raise
            except Exception as exc:
                raise InvalidPdf(str(exc)) from exc
            self._layout = device.get_result()
        return self._layout

    def _walk(self, container, parent=None):
        for item in container:
            yield item, parent
            if isinstance(item, LTFigure):
                yield from self._walk(item, item)

    def drawings(self):
        """Painted paths as subpaths of ('l', p, q) and ('c', p0, p1, p2, p3) items.

        A closed subpath ends with an explicit closing line; a closed four-sided
        subpath is one ('qu', p0, p1, p2, p3) item. Lines to the current point are
        dropped except right after a move (a dot), and pattern-only paints and paths
        wholly outside the clip are left out, all as MuPDF's get_drawings does. Clipping paths are not
        painted and are not returned.
        """
        result = []
        for item, _ in self._walk(self._analyse()):
            if not isinstance(item, LTCurve):
                continue
            path = getattr(item, 'original_path', None)
            if not path:
                continue
            items = []; start = current = None; fresh = False
            for op in path:
                kind = op[0]
                pts = [self._point(p) for p in op[1:]]
                if kind == 'm':
                    start = current = pts[0]; fresh = True
                elif current is None:
                    break
                elif kind == 'l':
                    # As MuPDF builds paths: a line to the current point is dropped, except
                    # directly after a move, where it is kept as a dot.
                    if pts[0] != current or fresh:
                        items.append(('l', current, pts[0]))
                    current = pts[0]
                elif kind == 'c':
                    items.append(('c', current, pts[0], pts[1], pts[2])); current = pts[2]
                elif kind == 'v':
                    items.append(('c', current, current, pts[0], pts[1])); current = pts[1]
                elif kind == 'y':
                    items.append(('c', current, pts[0], pts[1], pts[1])); current = pts[1]
                elif kind == 'h':
                    if start is not None and current != start:
                        items.append(('l', current, start))
                    current = start
                if kind != 'm':
                    fresh = False
            ops = ''.join(op[0] for op in path)
            if ops in ('mlllh', 'mllllh') and len(items) == 4 and all(i[0] == 'l' for i in items):
                # Three or four lines closed with 'h' (as 're' draws them) are one quad, as MuPDF reports it.
                items = [('qu', *(i[1] for i in items))]
            if items:
                result.append(items)
        return result

    def text_lines(self):
        """Text lines in content order, built like MuPDF's text extraction.

        Glyphs join a line while they continue along its writing direction (so text
        rotated on the page stays one line); a gap wider than a fifth of the font size
        becomes a space. A span is a run of glyphs with one font and size; quads are
        oriented (upper-left, upper-right, lower-right, lower-left) over the em box.
        Lines close to each other in one direction share a block number.
        """
        if self._lines is not None:
            return self._lines
        lines = []; block = -1; prev = None
        for glyph, _ in self._walk(self._analyse()):
            if not isinstance(glyph, LTChar):
                continue
            ul, ur, lr, ll = glyph.quad_user
            size = math.hypot(ul[0]-ll[0], ul[1]-ll[1]) or 1.0
            dx, dy = lr[0]-ll[0], lr[1]-ll[1]; length = math.hypot(dx, dy)
            # A zero-width glyph takes the direction perpendicular to its height.
            d = (dx/length, dy/length) if length > 1e-9 else ((ul[1]-ll[1])/size, -(ul[0]-ll[0])/size)
            text = glyph.get_text()
            key = (glyph.fontname, round(glyph.fontsize, 3))
            quad = [self._point(p) for p in glyph.quad_user]
            joined = space = False; along = across = None
            if prev is not None and d[0]*prev['d'][0]+d[1]*prev['d'][1] > 0.99:
                scale = max(size, prev['size'])
                rel = (ll[0]-prev['end'][0], ll[1]-prev['end'][1])
                along = (rel[0]*d[0]+rel[1]*d[1])/scale
                across = (rel[1]*d[0]-rel[0]*d[1])/scale  # > 0: below the previous baseline
                joined = abs(across) < 0.3 and -0.5 < along < 2.5
                space = joined and along > 0.2 and not text.isspace() and not prev['text'].endswith(' ')
            if not joined:
                if not (prev is not None and along is not None and 0.3 <= across <= 2.0):
                    block += 1
                line = {'block': block, 'spans': [], 'points': []}; lines.append(line); key_now = None
            else:
                line = lines[-1]; key_now = prev['key']
            spans = line['spans']
            if space:
                spans[-1]['text'] += ' '
            if spans and key == key_now:
                span = spans[-1]; span['text'] += text; span['quad'][1] = quad[1]; span['quad'][2] = quad[2]
            else:
                spans.append({'text': text, 'quad': quad, 'font': glyph.fontname, 'size': glyph.fontsize})
            line['points'].extend(quad)
            prev = {'d': d, 'end': lr, 'size': size, 'key': key, 'text': spans[-1]['text']}
        for line in lines:
            points = line.pop('points'); xs = [p[0] for p in points]; ys = [p[1] for p in points]
            line['bbox'] = (min(xs), min(ys), max(xs), max(ys))
            line['spans'][-1]['text'] = line['spans'][-1]['text'].rstrip(' ')
            line['text'] = ''.join(s['text'] for s in line['spans'])
        self._lines = [line for line in lines if line['text'].strip()]
        return self._lines

    def text(self):
        """Plain text, one line per text line."""
        return ''.join(line['text']+'\n' for line in self.text_lines())

    def text_block_count(self):
        return len({line['block'] for line in self.text_lines()})

    def images(self):
        """Image placements: pixel size and the matrix from the unit square (y down) to page space."""
        result = []
        flip = [1, 0, 0, -1, 0, 1]
        for item, parent in self._walk(self._analyse()):
            if not isinstance(item, LTImage) or parent is None:
                continue
            width, height = item.srcsize
            if not isinstance(width, (int, float)) or not isinstance(height, (int, float)) or width <= 0 or height <= 0:
                continue
            result.append({'width': int(width), 'height': int(height),
                           'transform': _then(_then(flip, list(parent.matrix)), self._user_to_page())})
        return result

    # -- rendering ----------------------------------------------------------
    def pixel_rect(self, scale, clip=None, rotated=True):
        """Integer pixel rectangle that render() produces, rounded outward like MuPDF."""
        width, height = self.displayed_size if rotated else (self.width, self.height)
        x0, y0, x1, y1 = clip if clip is not None else (0, 0, width, height)
        return (math.floor(x0*scale+FUZZ), math.floor(y0*scale+FUZZ),
                math.ceil(x1*scale-FUZZ), math.ceil(y1*scale-FUZZ))

    def render(self, scale, clip=None, rotated=True, gray=True):
        """Render the page (or a clip of it, in displayed page space) at scale pixels per unit.

        Returns the PIL image and its integer pixel origin (left, top) in the scaled page.
        """
        left, top, right, bottom = self.pixel_rect(scale, clip, rotated)
        width, height = right-left, bottom-top
        if width <= 0 or height <= 0:
            raise ValueError('empty render')
        l, b, r, t = self._box
        pt_w, pt_h = r-l, t-b
        # PDFium's base: user space to the displayed page at one pixel per point.
        base = _then([1, 0, 0, -1, -l, t], _rotation(pt_w, pt_h, self.rotation))
        wanted = self._user_to_page()
        if rotated:
            wanted = _then(wanted, self.rotation_matrix())
        wanted = _then(wanted, [scale, 0, 0, scale, -left, -top])
        matrix = _then(_inverse(base), wanted)
        bitmap = pdfium.PdfBitmap.new_native(width, height, pdfium_c.FPDFBitmap_Gray if gray else pdfium_c.FPDFBitmap_BGR,
                                             rev_byteorder=not gray)
        try:
            bitmap.fill_rect((255, 255, 255, 255), 0, 0, width, height)
            flags = pdfium_c.FPDF_ANNOT | (pdfium_c.FPDF_GRAYSCALE if gray else 0)
            pdfium_c.FPDF_RenderPageBitmapWithMatrix(
                bitmap.raw, self._page.raw, ctypes.byref(pdfium_c.FS_MATRIX(*matrix)),
                ctypes.byref(pdfium_c.FS_RECTF(0, 0, width, height)), flags)
            image = bitmap.to_pil().copy()
        finally:
            bitmap.close()
        return image.convert('L' if gray else 'RGB'), left, top
