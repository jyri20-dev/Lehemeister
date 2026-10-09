"""Independently audit a DWG reader's reference DXF against default cleanup.

This checks the retained geometry after DWG decoding, not the decoder itself.
The reference must include the original model and referenced block entities.
"""
from collections import Counter
from pathlib import Path
import sys
import ezdxf
from verify_cleaning import key as simple_key, attr, REMOVED_TYPES, DUPLICATE_TYPES
from verify_dxf import number, vector


def freeze(value):
    if isinstance(value, (str, bool, int)) or value is None:
        return value
    if isinstance(value, float):
        return number(value)
    if isinstance(value, dict):
        return tuple(sorted((k, freeze(v)) for k, v in value.items()
                            if k != "source_boundary_objects"))
    if hasattr(value, "__dict__"):
        return type(value).__name__, freeze(vars(value))
    return tuple(freeze(item) for item in value)


def key(entity):
    kind = entity.dxftype()
    if kind in DUPLICATE_TYPES | {"INSERT", "POINT", "SPLINE"}:
        signature = simple_key(entity)
        if kind == "SPLINE":
            signature += (tuple(vector(p) for p in entity.fit_points),
                          vector(entity.dxf.get("start_tangent", (0, 0, 0))),
                          vector(entity.dxf.get("end_tangent", (0, 0, 0))))
        return signature
    # Compare geometric parameters rather than document-specific handles.
    fields = {
        "ELLIPSE": ("center", "major_axis", "ratio", "start_param", "end_param"),
        "SOLID": ("vtx0", "vtx1", "vtx2", "vtx3"),
        "TRACE": ("vtx0", "vtx1", "vtx2", "vtx3"),
        "POLYLINE": ("flags", "elevation", "default_start_width", "default_end_width"),
        "HATCH": ("elevation", "pattern_name", "solid_fill", "hatch_style", "pattern_type",
                  "pattern_angle", "pattern_scale", "pattern_double"),
    }
    assert kind in fields, f"Add an explicit preservation check for {kind}"
    attributes = tuple((name, freeze(entity.dxf.get(name))) for name in fields[kind])
    # Use the same style/default handling as the simple shape signatures.
    style = simple_key_style(entity)
    extra = ()
    if kind == "POLYLINE":
        extra = tuple((vector(v.dxf.location), number(v.dxf.get("bulge", 0)),
                       number(v.dxf.get("start_width", 0)), number(v.dxf.get("end_width", 0)))
                      for v in entity.vertices)
    elif kind == "HATCH":
        extra = freeze(list(entity.paths)), freeze(entity.pattern)
    return kind, style, attributes, extra


def simple_key_style(entity):
    return (entity.dxf.layer, entity.dxf.get("color", 256), entity.dxf.get("true_color"),
            entity.dxf.get("linetype", "BYLAYER").upper(), entity.dxf.get("lineweight", -1),
            number(entity.dxf.get("ltscale", 1)), entity.dxf.get("invisible", 0),
            number(attr(entity, "thickness", 0)), vector(attr(entity, "extrusion", (0, 0, 1))))


def geometry(document):
    result, visited = {}, set()

    def visit(layout, name):
        retained = [e for e in layout if e.dxftype() not in REMOVED_TYPES | {"ATTRIB", "ATTDEF"}]
        result[name] = Counter(key(e) for e in retained)
        for insert in (e for e in retained if e.dxftype() == "INSERT"):
            block_name = insert.dxf.name
            if block_name not in visited:
                visited.add(block_name)
                block = document.blocks[block_name]
                # Block origin is part of its placement contract.
                result[block_name + ":origin"] = vector(block.block.dxf.base_point)
                visit(block, block_name)

    visit(document.modelspace(), "*Model_Space")
    return result


def verify(reference_path, cleaned_path):
    before, after = ezdxf.readfile(reference_path), ezdxf.readfile(cleaned_path)
    audit = after.audit()
    assert not audit.errors and not audit.fixes, [i.message for i in audit.errors + audit.fixes]
    assert before.header.get("$INSUNITS", 0) == after.header.get("$INSUNITS", 0), "Units changed"
    expected, actual = geometry(before), geometry(after)
    assert expected.keys() == actual.keys(), "Referenced blocks changed"
    for block_name, counter in expected.items():
        other = actual[block_name]
        if not isinstance(counter, Counter):
            assert other == counter, f"Block origin changed: {block_name}"
            continue
        assert set(counter) == set(other), f"Geometry changed in {block_name}: {counter - other} / {other - counter}"
        for signature, count in counter.items():
            assert other[signature] == count or (block_name == "*Model_Space" and
                   signature[0] in DUPLICATE_TYPES and other[signature] == 1), "Geometry multiplicity changed"
    print(f"PASS: {Path(cleaned_path).name}; no DXF repairs; model/block geometry and units preserved.")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("Usage: verify_dwg_cleaning.py original-reference.dxf cleaned.dxf")
    verify(sys.argv[1], sys.argv[2])
