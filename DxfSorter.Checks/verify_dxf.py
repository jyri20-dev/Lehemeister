"""Independently reopen exports and compare all geometry with the input DXF."""
import sys
import json
import hashlib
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


def verify(source_path, output_path, manifest_path=None):
    source = ezdxf.readfile(source_path)
    reference = None
    if manifest_path:
        reference = json.loads(Path(manifest_path).read_text(encoding="utf-8"))
        if hashlib.sha256(Path(source_path).read_bytes()).hexdigest() != reference["sha256"]:
            raise AssertionError("The position-table fixture has changed")
        handles = [h for part in reference["parts"] for h in part["handles"]]
        if len(handles) != len(set(handles)):
            raise AssertionError("Reference contains repeated contour handles")
        expected = Counter(geometry_key(source.entitydb[h]) for h in handles)
    else:
        expected = Counter(geometry_key(e) for e in source.modelspace()
                           if e.dxftype() not in {"TEXT", "MTEXT"})
    actual = Counter()
    files = list(Path(output_path).rglob("*.dxf"))
    expected_count = len(reference["parts"]) if reference else 90
    if len(files) != expected_count:
        raise AssertionError(f"Expected {expected_count} exports, found {len(files)}")
    if reference:
        expected_paths = set()
        for part in reference["parts"]:
            filename = f"EM2746_{part['name']}_{part['quantity']}TK.dxf"
            path = Path(output_path) / (part["thickness"] + "mm") / filename
            expected_paths.add(path)
            document = ezdxf.readfile(path)
            expected_part = Counter(geometry_key(source.entitydb[h]) for h in part["handles"])
            actual_part = Counter(geometry_key(e) for e in document.modelspace())
            if actual_part != expected_part:
                raise AssertionError(f"{filename}: incorrect assigned contour geometry")
        if set(files) != expected_paths:
            raise AssertionError("Incorrect position names, quantities or thickness folders")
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
    if len(sys.argv) not in {3, 4}:
        raise SystemExit("Usage: verify_dxf.py source.dxf output_folder")
    verify(sys.argv[1], sys.argv[2], sys.argv[3] if len(sys.argv) == 4 else None)
