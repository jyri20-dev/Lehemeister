"""Audit default cleanup with an independent CAD reader, including curves/blocks."""
from collections import Counter
from pathlib import Path
import sys
import ezdxf
from verify_dxf import geometry_key, number, vector

REMOVED_TYPES = {"TEXT", "MTEXT", "DIMENSION", "LEADER", "MULTILEADER", "MLEADER"}
DUPLICATE_TYPES = {"LINE", "ARC", "CIRCLE", "LWPOLYLINE"}


def attr(entity, name, default):
    return entity.dxf.get(name, default) if entity.dxf.is_supported(name) else default


def key(entity):
    kind = entity.dxftype()
    style = (entity.dxf.layer, entity.dxf.get("color", 256),
             entity.dxf.get("true_color", None), entity.dxf.get("linetype", "BYLAYER").upper(),
             entity.dxf.get("lineweight", -1), number(entity.dxf.get("ltscale", 1)),
             entity.dxf.get("invisible", 0), number(attr(entity, "thickness", 0)),
             vector(attr(entity, "extrusion", (0, 0, 1))))
    if kind in DUPLICATE_TYPES:
        shape = geometry_key(entity)
        if kind == "LINE":
            shape = shape[:2] + tuple(sorted(shape[2:]))
    elif kind == "SPLINE":
        shape = (kind, entity.dxf.degree, entity.dxf.flags,
                 tuple(vector(point) for point in entity.control_points),
                 tuple(map(number, entity.knots)), tuple(map(number, entity.weights)) if len(entity.weights) else (1.0,) * len(entity.control_points))
    elif kind == "INSERT":
        shape = (kind, entity.dxf.name, vector(entity.dxf.insert),
                 number(entity.dxf.get("xscale", 1)), number(entity.dxf.get("yscale", 1)),
                 number(entity.dxf.get("zscale", 1)), number(entity.dxf.get("rotation", 0)))
    elif kind == "POINT":
        shape = (kind, vector(entity.dxf.location))
    else:
        raise AssertionError(f"Add an explicit preservation check for {kind}")
    return kind, style, shape


def verify(source_path, output_path):
    source = ezdxf.readfile(source_path)
    result = ezdxf.readfile(output_path)
    audit = result.audit()
    assert not audit.errors and not audit.fixes, [issue.message for issue in audit.errors + audit.fixes]
    assert source.header.get("$INSUNITS", 0) == result.header.get("$INSUNITS", 0), "Units changed"
    original = Counter(key(entity) for entity in source.modelspace() if entity.dxftype() not in REMOVED_TYPES)
    actual = Counter(key(entity) for entity in result.modelspace())
    missing, extra = set(original)-set(actual), set(actual)-set(original)
    assert not missing and not extra, f"Missing/extra signatures {len(missing)}/{len(extra)}; example {list(missing)[:1]} / {list(extra)[:1]}"
    for signature, count in original.items():
        kind = signature[0]
        assert actual[signature] == count or (kind in DUPLICATE_TYPES and actual[signature] == 1), f"Unexpected geometry multiplicity: {signature}"
    for entity in source.modelspace().query("INSERT"):
        name = entity.dxf.name
        original_block = Counter(key(item) for item in source.blocks[name] if item.dxftype() not in REMOVED_TYPES)
        output_block = Counter(key(item) for item in result.blocks[name] if item.dxftype() not in REMOVED_TYPES)
        assert original_block == output_block, f"Block geometry changed: {name}"
        assert Counter(item.dxftype() for item in source.blocks[name]) == Counter(item.dxftype() for item in result.blocks[name]), f"Block objects changed: {name}"
    print(f"PASS: {Path(output_path).name} reopened without repairs; contours, splines, blocks and units preserved; {sum(actual.values())} model entities remain.")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Usage: verify_cleaning.py source.dxf cleaned.dxf")
    verify(sys.argv[1], sys.argv[2])
