"""Andmefailide (.dxf.json) ja lõikedetailide sõltumatu kontroll ezdxf-iga (E3a, docs/cut-part.md §3–4).

Kasutus: python verify_sidecars.py <kaust> [<kaust> ...]

Iga *.dxf kõrval peab olema <fail>.dxf.json skeemiga 1: output.file_name ja output.sha256 vastavad failile, teadmata väärtusel ei ole
päritolu. Režiimis "part" (lõikedetail): $INSUNITS = 4, kihid ainult CUT, BEND ja ANNOTATION, kihil CUT ainult suletud LWPOLYLINE ja
CIRCLE, nende arv = outer + holes, kaarte ja ringide arv = geometry.segments, BEND/ANNOTATION arv = andmefail, operaator kinnitas.
Iga DXF peab avanema ja ezdxf audit ei tohi leida vigu.
"""
import hashlib
import json
import sys
from pathlib import Path

import ezdxf

REQUIRED = ("schema_version", "tool", "source", "output", "part", "scale", "geometry", "removed", "operator")
PART_LAYERS = {"CUT", "BEND", "ANNOTATION"}


def check_file(dxf: Path, errors: list):
    sidecar = dxf.with_name(dxf.name + ".json")
    if not sidecar.is_file():
        errors.append(f"{dxf}: andmefail {sidecar.name} puudub")
        return None
    data = json.loads(sidecar.read_text(encoding="utf-8"))
    missing = [key for key in REQUIRED if key not in data]
    if missing:
        errors.append(f"{sidecar}: puuduvad plokid {missing}")
        return None
    if data["schema_version"] != 1:
        errors.append(f"{sidecar}: schema_version {data['schema_version']} != 1")
    output = data["output"]
    if output["file_name"] != dxf.name:
        errors.append(f"{sidecar}: output.file_name {output['file_name']} != {dxf.name}")
    if output["sha256"] != hashlib.sha256(dxf.read_bytes()).hexdigest():
        errors.append(f"{sidecar}: output.sha256 ei vasta failile")
    mode = data["tool"]["mode"]
    if mode not in ("part", "sorter"):
        errors.append(f"{sidecar}: tundmatu tool.mode {mode}")
        return None
    for key in ("quantity", "thickness_mm"):
        value = data["part"][key]
        if (value["value"] is None) != (value["origin"] is None):
            errors.append(f"{sidecar}: part.{key} väärtus ja päritolu peavad olema koos (null = teadmata): {value}")
    doc = ezdxf.readfile(dxf)
    auditor = doc.audit()
    if auditor.has_errors:
        errors.append(f"{dxf}: ezdxf audit leidis {len(auditor.errors)} viga")
    if mode == "sorter":
        if data["scale"]["factor_origin"] != "not_scaled":
            errors.append(f"{sidecar}: eraldaja ei skaleeri (factor_origin not_scaled)")
        return mode
    if doc.header.get("$INSUNITS") != 4 or output["insunits"] != 4:
        errors.append(f"{dxf}: $INSUNITS peab olema 4 (mm)")
    msp = doc.modelspace()
    layers = {entity.dxf.layer for entity in msp}
    if not layers <= PART_LAYERS:
        errors.append(f"{dxf}: lubamatud kihid {sorted(layers - PART_LAYERS)}")
    cut = [entity for entity in msp if entity.dxf.layer == "CUT"]
    arcs = circles = 0
    for entity in cut:
        if entity.dxftype() == "LWPOLYLINE":
            if not entity.closed:
                errors.append(f"{dxf}: CUT LWPOLYLINE ei ole suletud")
            arcs += sum(1 for (bulge,) in entity.get_points("b") if bulge != 0)
        elif entity.dxftype() == "CIRCLE":
            circles += 1
        else:
            errors.append(f"{dxf}: kihil CUT on {entity.dxftype()}")
    geometry = data["geometry"]
    if len(cut) != geometry["outer"] + geometry["holes"]:
        errors.append(f"{dxf}: CUT objekte {len(cut)}, andmefailis {geometry['outer']} + {geometry['holes']}")
    if (arcs, circles) != (geometry["segments"]["arcs"], geometry["segments"]["circles"]):
        errors.append(f"{dxf}: kaari/ringe {arcs}/{circles}, andmefailis {geometry['segments']['arcs']}/{geometry['segments']['circles']}")
    for layer, key in (("BEND", "bend_lines"), ("ANNOTATION", "annotation_entities")):
        count = sum(1 for entity in msp if entity.dxf.layer == layer)
        if count != geometry[key]:
            errors.append(f"{dxf}: kihil {layer} {count} objekti, andmefailis {geometry[key]}")
    if data["operator"]["confirmed"] is not True:
        errors.append(f"{sidecar}: lõikedetail peab olema operaatori kinnitatud")
    if not (isinstance(data["scale"]["factor"], (int, float)) and data["scale"]["factor"] > 0):
        errors.append(f"{sidecar}: scale.factor peab olema positiivne arv")
    return mode


def main(folders):
    # Teated on eesti keeles; Windowsi toru vaikekodeering ei pruugi kõiki märke (nt failinimedes) kirjutada.
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    errors = []
    counts = {"part": 0, "sorter": 0}
    for folder in folders:
        files = sorted(Path(folder).rglob("*.dxf"))
        if not files:
            errors.append(f"{folder}: DXF-faile ei ole")
        for dxf in files:
            mode = check_file(dxf, errors)
            if mode:
                counts[mode] += 1
    if errors:
        print("\n".join(errors))
        sys.exit(1)
    print(f"PASS: {counts['part'] + counts['sorter']} andmefaili (lõikedetail {counts['part']}, eraldaja {counts['sorter']}) vastavad DXF-failidele; ezdxf audit vigadeta.")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit("Kasutus: verify_sidecars.py <kaust> [<kaust> ...]")
    main(sys.argv[1:])
