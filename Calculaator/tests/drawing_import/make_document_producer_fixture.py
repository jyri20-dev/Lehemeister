"""Synthetic sources for the .NET producer/consumer regressions; no customer files.

Written as raw PDF so it runs in the import runtime itself, which has no PDF writer.
"""
from pathlib import Path
import sys

WIDTH, HEIGHT = 700, 450


def text(x, y, size, value):
    # Page space has y down; PDF user space has y up.
    return f'BT /F1 {size} Tf {x} {HEIGHT - y} Td ({value}) Tj ET'


content = '\n'.join([
    # Stroked rectangle (100,100)-(600,300) in page space.
    f'0 0 0 RG 1 w 100 {HEIGHT - 300} 500 200 re S',
    text(300, 70, 12, '100.0 mm'),
    # Outside the tracing ROI, but within the dimension/metadata work area.
    text(300, 45, 10, 'Thickness: 3 mm'),
]).encode('ascii')
objects = [
    b'<< /Type /Catalog /Pages 2 0 R >>',
    b'<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    f'<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {WIDTH} {HEIGHT}] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>'.encode('ascii'),
    b'<< /Length %d >>\nstream\n' % len(content) + content + b'\nendstream',
    b'<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>',
]
data = bytearray(b'%PDF-1.4\n')
offsets = []
for number, body in enumerate(objects, 1):
    offsets.append(len(data))
    data += b'%d 0 obj\n' % number + body + b'\nendobj\n'
xref = len(data)
data += b'xref\n0 %d\n0000000000 65535 f \n' % (len(objects) + 1)
data += b''.join(b'%010d 00000 n \n' % offset for offset in offsets)
data += b'trailer\n<< /Size %d /Root 1 0 R >>\nstartxref\n%d\n%%%%EOF\n' % (len(objects) + 1, xref)
(Path(sys.argv[1]) / 'vector.pdf').write_bytes(bytes(data))
