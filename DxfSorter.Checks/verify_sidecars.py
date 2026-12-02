"""Andmefailide (.dxf.json) ja lõikedetailide sõltumatu kontroll ezdxf-iga (E3a, docs/cut-part.md §3–4).

Kasutus: python verify_sidecars.py <kaust> [<kaust> ...] [--expect <väli>=<väärtus> ...]

Iga *.dxf kõrval peab olema <fail>.dxf.json skeemiga 1: output.file_name ja output.sha256 vastavad failile, programmi nimi, versioon ja
commit on kehtivad, teadmata väärtusel ei ole päritolu ning päritolu kuulub lubatud hulka (kogus: label, position_label; paksus: label,
position_label, table_header; mõõtkava: dimensions, assumed_mm, file_units, operator). Iga DXF peab avanema ja ezdxf audit ei tohi leida vigu.

Režiim "part" (lõikedetail): $INSUNITS = 4, kihid ainult CUT, BEND ja ANNOTATION, kihil CUT ainult suletud LWPOLYLINE ja CIRCLE, nende arv =
outer + holes, kaarte ja ringide arv = geometry.segments, BEND/ANNOTATION arv = andmefail, kogus ja paksus on teadmata (null), operaator
kinnitas (Export keeldub kinnitamata päringust), mõõtkava päritolu "operator" ainult siis, kui operaator mõõtkava sisestas.

Režiim "sorter" (eraldaja): mõõtkava ei analüüsita (not_scaled), kogus on alati päritoluga ja võrdub faili nime lõpuga "_<n>TK", paksus on
võrdne paksuskaustaga ("<paksus>mm" või "Paksuseta"), operaatori kinnitust ja käsitsi mõõtkava ei ole (operator.confirmed ja scale.operator_override on null), failis on geometry.entities objekti ning lisaks
üks silt täpselt siis, kui removed.label_text on false.

--expect nõuab, et iga eraldaja andmefail kaustades oleks väärtusega: quantity=<päritolu>, thickness=<päritolu> või label_text=true|false.
Nii kinnitab CI, et positsioonitabeli näidise paksus tuli veerupäisest (table_header) ja infotekstiga väljundi silt on failis (label_text=false).
"""
import argparse
import hashlib
import json
import re
import sys
from collections import Counter
from pathlib import Path

import ezdxf

REQUIRED = ("schema_version", "tool", "source", "output", "part", "scale", "geometry", "removed", "operator")
PART_LAYERS = {"CUT", "BEND", "ANNOTATION"}
# Lubatud päritolud ja väärtused (docs/cut-part.md §4): refaktor, mis päritolu ümber nimetab, ära jätab või teise vastu vahetab, kukub siin.
QUANTITY_ORIGINS = {"label", "position_label", "file_name", "operator"}
THICKNESS_ORIGINS = {"label", "position_label", "table_header", "file_name", "operator"}
SCALE_ORIGINS = {"dimensions", "assumed_mm", "file_units", "operator"}
SCALE_STATES = {"Ok", "Check", "Assumed", "Conflict", "Unknown"}
SOURCE_FORMATS = {"dxf", "dxf-binary", "dwg", "pdf", "step", "iges"}
EXPECT_KEYS = ("quantity", "thickness", "label_text")
QUANTITY_SUFFIX = re.compile(r"_(\d+)TK(?:_joonis\d+)?\.dxf$")
HEX40 = re.compile(r"^[0-9a-f]{40}$")
HEX64 = re.compile(r"^[0-9a-f]{64}$")


def is_number(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def check_valued(sidecar, key, value, allowed, errors):
    """Väärtus ja päritolu on koos null (teadmata) või koos olemas, päritolu on lubatud hulgast."""
    if (value["value"] is None) != (value["origin"] is None):
        errors.append(f"{sidecar}: part.{key} väärtus ja päritolu peavad olema koos (null = teadmata): {value}")
    elif value["origin"] is not None and value["origin"] not in allowed:
        errors.append(f"{sidecar}: part.{key} päritolu {value['origin']!r} ei ole lubatud ({sorted(allowed)})")


def check_common(sidecar, dxf, data, errors):
    output = data["output"]
    if output["file_name"] != dxf.name:
        errors.append(f"{sidecar}: output.file_name {output['file_name']} != {dxf.name}")
    if output["sha256"] != hashlib.sha256(dxf.read_bytes()).hexdigest():
        errors.append(f"{sidecar}: output.sha256 ei vasta failile")
    tool = data["tool"]
    if tool.get("name") != "DXF korrastaja" or not isinstance(tool.get("version"), str) or not tool["version"] or "+" in tool["version"]:
        errors.append(f"{sidecar}: tool.name/version: {tool}")
    if tool.get("commit") is not None and not HEX40.match(str(tool["commit"])):
        errors.append(f"{sidecar}: tool.commit peab olema 40 väiketähelist kuueteistkümnendmärki või null: {tool.get('commit')}")
    source = data["source"]
    if source.get("format") is not None and source["format"] not in SOURCE_FORMATS:
        errors.append(f"{sidecar}: source.format {source['format']!r} ei ole lubatud ({sorted(SOURCE_FORMATS)})")
    if source.get("sha256") is not None and not HEX64.match(str(source["sha256"])):
        errors.append(f"{sidecar}: source.sha256 peab olema 64 väiketähelist kuueteistkümnendmärki või null")
    for key, allowed in (("quantity", QUANTITY_ORIGINS), ("thickness_mm", THICKNESS_ORIGINS)):
        check_valued(sidecar, key, data["part"][key], allowed, errors)


def check_sorter(sidecar, dxf, data, doc, errors):
    if data["scale"]["factor_origin"] != "not_scaled" or data["scale"]["factor"] is not None:
        errors.append(f"{sidecar}: eraldaja ei skaleeri (factor_origin not_scaled, factor null)")
    if data["operator"]["confirmed"] is not None and data["operator"]["confirmed"] is not True:
        errors.append(f"{sidecar}: eraldaja operator.confirmed peab olema null või true")
    if data["scale"]["operator_override"] is not None:
        errors.append(f"{sidecar}: eraldajal ei ole käsitsi mõõtkava (scale.operator_override null), sai {data['scale']['operator_override']!r}")
    quantity, thickness = data["part"]["quantity"], data["part"]["thickness_mm"]
    if not (isinstance(quantity["value"], int) and not isinstance(quantity["value"], bool) and quantity["value"] > 0) or quantity["origin"] is None:
        errors.append(f"{sidecar}: eraldaja kogus peab olema positiivne täisarv päritoluga: {quantity}")
    if thickness["value"] is not None and not (is_number(thickness["value"]) and thickness["value"] > 0):
        errors.append(f"{sidecar}: paksus peab olema positiivne arv või null: {thickness}")
    # Kogus ja paksus kooskõlas väljundi nime ja paksuskaustaga (verify_dxf.py kontrollib samu nimesid eraldi).
    suffix = QUANTITY_SUFFIX.search(dxf.name)
    if suffix and quantity["value"] != int(suffix.group(1)):
        errors.append(f"{sidecar}: kogus {quantity['value']} ei vasta faili nimele {dxf.name}")
    folder = dxf.parent.name
    if thickness["value"] is None:
        if folder != "Paksuseta":
            errors.append(f"{sidecar}: paksus on teadmata, kaust peab olema Paksuseta, mitte {folder}")
    elif not (folder.endswith("mm") and re.fullmatch(r"[0-9.]+", folder[:-2]) and abs(float(folder[:-2]) - thickness["value"]) < 1e-9):
        errors.append(f"{sidecar}: paksus {thickness['value']} ei vasta kaustale {folder}")
    label_text = data["removed"]["label_text"]
    if not isinstance(label_text, bool):
        errors.append(f"{sidecar}: removed.label_text peab olema tõeväärtus: {label_text!r}")
    else:
        # label_text = true: silt eemaldati; false: silt on failis (Export includeLabels), seega üks objekt rohkem kui geomeetria.
        expected = data["geometry"]["entities"] + (0 if label_text else 1)
        count = sum(1 for _ in doc.modelspace())
        if count != expected:
            errors.append(f"{dxf}: failis {count} objekti, andmefailis geometry.entities {data['geometry']['entities']} ja label_text {label_text} annavad {expected}")


def check_part(sidecar, dxf, data, doc, errors):
    output = data["output"]
    if doc.header.get("$INSUNITS") != 4 or output["insunits"] != 4:
        errors.append(f"{dxf}: $INSUNITS peab olema 4 (mm)")
    for key in ("quantity", "thickness_mm"):
        if data["part"][key]["value"] is not None:
            errors.append(f"{sidecar}: lõikedetaili part.{key} peab olema teadmata (null): {data['part'][key]}")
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
    operator, scale = data["operator"], data["scale"]
    # Export keeldub kinnitamata päringust ja kirjutab päringu kinnituse: andmefail ei väida kinnitust, mida ei olnud.
    if operator["confirmed"] is not True:
        errors.append(f"{sidecar}: lõikedetail peab olema operaatori kinnitatud")
    if not (is_number(scale["factor"]) and scale["factor"] > 0):
        errors.append(f"{sidecar}: scale.factor peab olema positiivne arv")
    if scale["factor_origin"] not in SCALE_ORIGINS:
        errors.append(f"{sidecar}: scale.factor_origin {scale['factor_origin']!r} ei ole lubatud ({sorted(SCALE_ORIGINS)})")
    if scale["state"] is not None and scale["state"] not in SCALE_STATES:
        errors.append(f"{sidecar}: scale.state {scale['state']!r} ei ole lubatud ({sorted(SCALE_STATES)})")
    entered = operator["scale_entered"]
    if not isinstance(entered, bool) or entered != scale["operator_override"] or entered != (scale["factor_origin"] == "operator"):
        errors.append(f"{sidecar}: operator.scale_entered {entered!r}, scale.operator_override {scale['operator_override']!r} ja factor_origin {scale['factor_origin']!r} peavad kokku langema")
    if data["removed"]["label_text"] is not None:
        errors.append(f"{sidecar}: lõikedetailil ei ole removed.label_text (null)")


def check_expectations(sidecar, data, expect, errors, origins):
    """--expect: iga eraldaja andmefaili päritolu või label_text vastab nõutule; päritolud loetakse kokkuvõtteks."""
    found = {
        "quantity": data["part"]["quantity"]["origin"],
        "thickness": data["part"]["thickness_mm"]["origin"],
        "label_text": data["removed"]["label_text"],
    }
    for key in ("quantity", "thickness", "label_text"):
        origins[key][found[key]] += 1
    for key, wanted in expect.items():
        if found[key] != wanted:
            errors.append(f"{sidecar}: {key} on {found[key]!r}, nõuti {wanted!r}")


def check_file(dxf: Path, errors: list, expect: dict, origins: dict):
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
    mode = data["tool"]["mode"]
    if mode not in ("part", "sorter"):
        errors.append(f"{sidecar}: tundmatu tool.mode {mode}")
        return None
    check_common(sidecar, dxf, data, errors)
    doc = ezdxf.readfile(dxf)
    auditor = doc.audit()
    if auditor.has_errors:
        errors.append(f"{dxf}: ezdxf audit leidis {len(auditor.errors)} viga")
    output_units = data["output"]["insunits"]
    if output_units is not None and doc.header.get("$INSUNITS") != output_units:
        errors.append(f"{dxf}: output.insunits {output_units} != $INSUNITS {doc.header.get('$INSUNITS')}")
    if mode == "sorter":
        check_sorter(sidecar, dxf, data, doc, errors)
        check_expectations(sidecar, data, expect, errors, origins)
    else:
        check_part(sidecar, dxf, data, doc, errors)
    return mode


def parse_expectations(items):
    expect = {}
    for item in items:
        key, separator, value = item.partition("=")
        if not separator or key not in EXPECT_KEYS or not value:
            sys.exit(f"--expect {item}: kasuta {', '.join(k + '=…' for k in EXPECT_KEYS)}")
        if key == "label_text":
            if value not in ("true", "false"):
                sys.exit(f"--expect {item}: label_text=true või label_text=false")
            expect[key] = value == "true"
        elif value not in (QUANTITY_ORIGINS if key == "quantity" else THICKNESS_ORIGINS):
            sys.exit(f"--expect {item}: tundmatu päritolu {value}")
        else:
            expect[key] = value
    return expect


def main(folders, expect):
    # Teated on eesti keeles; Windowsi toru vaikekodeering ei pruugi kõiki märke (nt failinimedes) kirjutada.
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    errors = []
    counts = {"part": 0, "sorter": 0}
    origins = {key: Counter() for key in ("quantity", "thickness", "label_text")}
    for folder in folders:
        files = sorted(Path(folder).rglob("*.dxf"))
        if not files:
            errors.append(f"{folder}: DXF-faile ei ole")
        for dxf in files:
            mode = check_file(dxf, errors, expect, origins)
            if mode:
                counts[mode] += 1
    if expect and counts["sorter"] == 0:
        errors.append(f"--expect {expect}: ühtegi eraldaja andmefaili ei kontrollitud")
    if errors:
        print("\n".join(errors))
        sys.exit(1)
    if counts["sorter"]:
        print("Eraldaja päritolud: " + "; ".join(f"{key} {dict(sorted(counter.items(), key=lambda item: str(item[0])))}" for key, counter in origins.items()))
    print(f"PASS: {counts['part'] + counts['sorter']} andmefaili (lõikedetail {counts['part']}, eraldaja {counts['sorter']}) vastavad DXF-failidele; ezdxf audit vigadeta.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Andmefailide (.dxf.json) sõltumatu kontroll ezdxf-iga.")
    parser.add_argument("folders", nargs="+", help="kaustad, kust otsitakse *.dxf ja nende kõrval olevaid *.dxf.json faile")
    parser.add_argument("--expect", action="append", default=[], metavar="VÄLI=VÄÄRTUS", help="quantity=<päritolu>, thickness=<päritolu> või label_text=true|false (eraldaja andmefailid)")
    arguments = parser.parse_intermixed_args()
    main(arguments.folders, parse_expectations(arguments.expect))
