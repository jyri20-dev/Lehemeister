"""Independently reopen exports and compare all geometry with the input DXF."""
import sys
from collections import Counter
from pathlib import Path
import ezdxf


def number(value):
    return round(float(value), 7)


def vector(value):
    return tuple(map(number, value))


def geometry_key(entity):
    kind = entity.dxftype()
    base = (kind, entity.dxf.layer)
    if kind == "LINE":
        return base + (vector(entity.dxf.start), vector(entity.dxf.end))
    if kind == "CIRCLE":
        return base + (vector(entity.dxf.center), number(entity.dxf.radius))
    if kind == "ARC":
        return base + (vector(entity.dxf.center), number(entity.dxf.radius),
                       number(entity.dxf.start_angle % 360), number(entity.dxf.end_angle % 360))
    if kind == "LWPOLYLINE":
        return base + (bool(entity.closed), number(entity.dxf.elevation),
                       tuple(tuple(map(number, v)) for v in entity.get_points("xyseb")))
    raise AssertionError(f"Unexpected geometry: {kind}")


def verify(source_path, output_path):
    source = ezdxf.readfile(source_path)
    expected = Counter(geometry_key(e) for e in source.modelspace()
                       if e.dxftype() not in {"TEXT", "MTEXT"})
    actual = Counter()
    files = list(Path(output_path).rglob("*.dxf"))
    if len(files) != 90:
        raise AssertionError(f"Expected 90 exports, found {len(files)}")
    for path in files:
        document = ezdxf.readfile(path)
        audit = document.audit()
        if audit.errors or audit.fixes:
            issues = [e.message for e in audit.errors + audit.fixes]
            raise AssertionError(f"{path.name}: {issues}")
        if document.dxfversion != "AC1015":
            raise AssertionError(f"{path.name}: expected AutoCAD 2000 DXF")
        if document.header.get("$INSUNITS", 0) != source.header.get("$INSUNITS", 0):
            raise AssertionError(f"{path.name}: units changed")
        actual.update(geometry_key(e) for e in document.modelspace()
                      if e.dxftype() not in {"TEXT", "MTEXT"})
    if actual != expected:
        raise AssertionError(f"Missing geometry: {expected - actual}; extra geometry: {actual - expected}")
    print(f"PASS: {len(files)} DXF files reopened independently; no repairs; "
          f"{sum(actual.values())} original geometry objects preserved.")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Usage: verify_dxf.py source.dxf output_folder")
    verify(sys.argv[1], sys.argv[2])
