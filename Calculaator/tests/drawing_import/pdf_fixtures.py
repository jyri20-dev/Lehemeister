"""Synthetic test PDFs, built with reportlab (BSD) and pypdf (BSD).

Coordinates are page space as the drawing import reads it: origin at the
top-left corner of the unrotated page, y down, in points. Each drawing call is
one PDF operation, so tests can say exactly what a page contains.
"""
import io
from pathlib import Path

import pypdf
from pypdf.generic import FloatObject, NameObject, NumberObject, RectangleObject
from reportlab.lib.utils import ImageReader
from reportlab.pdfgen import canvas as rl_canvas


class Sketch:
    """One page: drawing calls are replayed in order onto a reportlab canvas."""

    def __init__(self, width=595, height=842):
        self.width = width; self.height = height; self.ops = []

    def _y(self, y):
        return self.height - y

    def line(self, start, end, color=(0, 0, 0), width=1):
        def op(c):
            c.setStrokeColorRGB(*color); c.setLineWidth(width)
            c.line(start[0], self._y(start[1]), end[0], self._y(end[1]))
        self.ops.append(op); return self

    def rect(self, rect, color=(0, 0, 0), fill=None, width=1):
        x0, y0, x1, y1 = rect
        def op(c):
            if color is not None: c.setStrokeColorRGB(*color)
            if fill is not None: c.setFillColorRGB(*fill)
            c.setLineWidth(width)
            c.rect(x0, self._y(y1), x1-x0, y1-y0, stroke=int(color is not None), fill=int(fill is not None))
        self.ops.append(op); return self

    def circle(self, center, radius, color=(0, 0, 0), width=1):
        def op(c):
            c.setStrokeColorRGB(*color); c.setLineWidth(width)
            c.circle(center[0], self._y(center[1]), radius, stroke=1, fill=0)
        self.ops.append(op); return self

    def text(self, origin, text, fontsize=11):
        """Helvetica text with its baseline starting at origin."""
        def op(c):
            c.setFillColorRGB(0, 0, 0); c.setFont('Helvetica', fontsize)
            c.drawString(origin[0], self._y(origin[1]), text)
        self.ops.append(op); return self

    def image(self, rect, data):
        """An image (PNG/JPEG bytes or a path) filling rect; transparency is kept as a soft mask.

        The same image placed twice is written once and referenced twice.
        """
        x0, y0, x1, y1 = rect
        source = io.BytesIO(data) if isinstance(data, (bytes, bytearray)) else str(data)
        def op(c):
            c.drawImage(ImageReader(source), x0, self._y(y1), x1-x0, y1-y0, mask='auto')
        self.ops.append(op); return self

    def clip(self, rect):
        """Clip every later operation to rect."""
        x0, y0, x1, y1 = rect
        def op(c):
            path = c.beginPath(); path.rect(x0, self._y(y1), x1-x0, y1-y0)
            c.clipPath(path, stroke=0, fill=0)
        self.ops.append(op); return self

    def transform(self, a, b, c_, d, e, f):
        """Apply a PDF 'cm' matrix (PDF user space, y up) to every later operation."""
        self.ops.append(lambda c: c.transform(a, b, c_, d, e, f)); return self


def pdf_bytes(*sketches, crop=None, rotation=0, user_unit=None):
    """A PDF with one page per sketch; crop is a page-space rectangle of every page."""
    raw = io.BytesIO(); c = rl_canvas.Canvas(raw, pageCompression=0)
    for sketch in sketches:
        c.setPageSize((sketch.width, sketch.height)); c.saveState()
        for op in sketch.ops: op(c)
        c.restoreState(); c.showPage()
    c.save()
    if crop is None and not rotation and user_unit is None:
        return raw.getvalue()
    reader = pypdf.PdfReader(io.BytesIO(raw.getvalue())); writer = pypdf.PdfWriter()
    for sketch, page in zip(sketches, reader.pages):
        if crop is not None:
            x0, y0, x1, y1 = crop
            page.cropbox = RectangleObject((x0, sketch.height-y1, x1, sketch.height-y0))
        if rotation:
            page[NameObject('/Rotate')] = NumberObject(rotation)
        if user_unit is not None:
            page[NameObject('/UserUnit')] = FloatObject(user_unit)
        writer.add_page(page)
    out = io.BytesIO(); writer.write(out)
    return out.getvalue()


def save_pdf(path, *sketches, **options):
    Path(path).write_bytes(pdf_bytes(*sketches, **options)); return Path(path)
