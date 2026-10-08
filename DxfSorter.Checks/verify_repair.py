"""Independent geometry and topology check for the supplied R12 repair sample."""
import json
import math
import sys
from collections import Counter
from pathlib import Path

import ezdxf


def geometry(entity):
    fields = {"LINE": ("start", "end"), "ARC": ("center", "radius", "start_angle", "end_angle"), "CIRCLE": ("center", "radius")}[entity.dxftype()]
    values = []
    for key in fields:
        value = entity.dxf.get(key)
        values.extend(tuple(value) if hasattr(value, "x") else (value,))
    return values


def endpoints(document):
    points = []
    for entity in document.modelspace():
        if entity.dxftype() == "LINE":
            points.extend([(entity.dxf.layer, entity.dxf.start), (entity.dxf.layer, entity.dxf.end)])
        elif entity.dxftype() == "ARC":
            points.extend([(entity.dxf.layer, entity.start_point), (entity.dxf.layer, entity.end_point)])
    return points


def open_count(document, tolerance):
    points = endpoints(document)
    return sum(sum(layer.casefold() == other_layer.casefold() and p.distance(q) <= tolerance for other_layer, q in points) == 1 for layer, p in points)


def main():
    source_path, output_path = map(Path, sys.argv[1:3])
    source, output = ezdxf.readfile(source_path), ezdxf.readfile(output_path)
    audit = output.audit()
    assert not audit.errors and not audit.fixes, (audit.errors, audit.fixes)
    assert output.dxfversion == source.dxfversion and output.units == source.units
    original = list(source.modelspace())
    retained = {entity.dxf.handle: entity for entity in output.modelspace()}
    for entity in original:
        other = retained[entity.dxf.handle]
        assert other.dxftype() == entity.dxftype()
        assert other.dxf.layer == entity.dxf.layer
        assert len(geometry(other)) == len(geometry(entity))
        assert all(math.isclose(a, b, rel_tol=0, abs_tol=1e-12) for a, b in zip(geometry(entity), geometry(other)))
        for key, default in [("color", 256), ("linetype", "BYLAYER"), ("thickness", 0)]:
            assert other.dxf.get(key, default) == entity.dxf.get(key, default)
    original_handles = {entity.dxf.handle for entity in original}
    additions = [entity for entity in output.modelspace() if entity.dxf.handle not in original_handles]
    assert len(original) == 454 and len(additions) == 7
    assert all(entity.dxftype() == "LINE" for entity in additions)
    assert all(0 < entity.dxf.start.distance(entity.dxf.end) <= 0.01 for entity in additions)
    assert Counter(entity.dxftype() for entity in output.modelspace()) == Counter({"LINE": 136, "ARC": 276, "CIRCLE": 49})
    assert open_count(source, 0.00001) == 14
    assert open_count(output, 0.00001) == 0
    report = json.loads(output_path.with_suffix(".parandus.json").read_text(encoding="utf-8"))
    assert report["open_endpoints_before"] == 14 and report["open_endpoints_after"] == 0
    assert len(report["bridges"]) == 7
    print("PASS: repair independently audited; 454 original objects/curves/holes unchanged, 7 short lines added, 14 -> 0 open endpoints at 0.00001 drawing units.")


if __name__ == "__main__":
    main()
