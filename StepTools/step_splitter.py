"""Split STEP/XCAF definitions while retaining the assembly occurrence tree.

Requires Python 3.11 and cadquery-ocp-novtk==7.8.1.1.post1 (or cadquery-ocp at the same version). The Windows Forms
application calls this worker; no STEP syntax is parsed by this program.
"""
from __future__ import annotations

import argparse
import contextlib
import csv
import json
import math
import os
from pathlib import Path
import re
import shutil
import sys
import tempfile
from collections import Counter


@contextlib.contextmanager
def native_output_to_stderr():
    """Keep Open CASCADE's native progress messages out of JSON stdout."""
    sys.stdout.flush()
    saved = os.dup(1)
    try:
        os.dup2(2, 1)
        yield
    finally:
        sys.stdout.flush()
        os.dup2(saved, 1)
        os.close(saved)


def load_ocp():
    try:
        from OCP.BRepGProp import BRepGProp
        from OCP.GProp import GProp_GProps
        from OCP.IFSelect import IFSelect_RetDone
        from OCP.STEPCAFControl import STEPCAFControl_Reader, STEPCAFControl_Writer
        from OCP.TCollection import TCollection_AsciiString, TCollection_ExtendedString
        from OCP.TDataStd import TDataStd_Name
        from OCP.TDF import TDF_Label, TDF_LabelSequence, TDF_Tool
        from OCP.TDocStd import TDocStd_Document
        from OCP.TopAbs import TopAbs_FACE, TopAbs_SOLID
        from OCP.TopExp import TopExp_Explorer
        from OCP.TopLoc import TopLoc_Location
        from OCP.XCAFDoc import XCAFDoc_DocumentTool, XCAFDoc_ShapeTool
    except ImportError as exc:
        raise RuntimeError("STEP-tugi puudub. Kasuta Build-Exe.cmd täispaketti või käivita Initialize-StepEngine.ps1 -RuntimeDirectory runtime.") from exc
    return locals()


def safe_name(value: str) -> str:
    value = re.sub(r'[<>:"/\\|?*\x00-\x1f]', '-', value).strip().rstrip(' .')
    value = value[:120].rstrip(' .') or 'Detail'
    if value.split('.')[0].upper() in {'CON', 'PRN', 'AUX', 'NUL', *(f'COM{i}' for i in range(1, 10)), *(f'LPT{i}' for i in range(1, 10))}:
        value = '_' + value
    return value


def split_step(input_path, output_path, prefix='', include_quantity=False, include_assemblies=False):
    api = load_ocp()
    globals().update(api)
    source = Path(input_path).resolve()
    destination = Path(output_path).resolve()
    if source.suffix.lower() not in {'.step', '.stp'}:
        raise ValueError('Vali STEP (.step või .stp) fail.')
    if not source.is_file():
        raise ValueError('STEP sisendfaili ei leitud.')
    warnings = []
    with tempfile.TemporaryDirectory(prefix='step-sorter-') as temporary:
        staging = Path(temporary)
        snapshot = staging / 'source.step'
        before = source.stat()
        shutil.copyfile(source, snapshot)
        after = source.stat()
        if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
            raise ValueError('STEP-fail muutus lugemise ajal. Salvesta fail ja proovi uuesti.')
        doc, shape_tool = read_document(snapshot)
        roots = TDF_LabelSequence()
        shape_tool.GetFreeShapes(roots)
        if not roots.Length():
            raise ValueError('STEP-fail ei sisalda eraldatavaid kujusid.')
        definitions = {}
        occurrences = []
        counts = Counter()

        def visit(label, parent_path, parent_location, ancestors):
            definition = label
            if shape_tool.IsReference_s(label):
                definition = TDF_Label()
                if not shape_tool.GetReferredShape_s(label, definition):
                    raise ValueError('Koostu komponendi viide ei ole loetav.')
            key = label_id(definition)
            if key in ancestors:
                raise ValueError('STEP-koostus leiti tsükliline komponentide viide.')
            assembly = shape_tool.IsAssembly_s(definition)
            if key not in definitions:
                raw_name = label_name(definition)
                if not raw_name:
                    raw_name = ('Koost' if assembly else 'Detail') + f'_{len(definitions)+1:04d}'
                    warnings.append(f'Nimi puudus: {key}; kasutati nime {raw_name}.')
                    TDataStd_Name.Set_s(definition, TCollection_ExtendedString(raw_name, True))
                definitions[key] = {'id': key, 'name': raw_name, 'kind': 'assembly' if assembly else 'part', 'label': definition}
            record = definitions[key]
            local = shape_tool.GetLocation_s(label)
            world = parent_location.Multiplied(local)
            # Label entries identify components without conflating equally named definitions.
            path = parent_path + '/' + label_id(label)
            instance_name = label_name(label)
            if instance_name.startswith('=>['):
                instance_name = record['name']
            occurrence = {'path': path, 'parent': parent_path or None, 'definition': key,
                          'name': instance_name or record['name'], 'kind': record['kind'],
                          'local_transform': matrix(local), 'world_transform': matrix(world)}
            occurrences.append(occurrence)
            counts[key] += 1
            if len(occurrences) > 100000:
                raise ValueError('Koost sisaldab üle 100 000 komponendi esinemise; eksport katkestati.')
            if assembly:
                children = TDF_LabelSequence()
                shape_tool.GetComponents_s(definition, children)
                if not children.Length():
                    raise ValueError(f'Koostul {record["name"]} puuduvad komponendid.')
                for index in range(1, children.Length() + 1):
                    visit(children.Value(index), path, world, ancestors | {key})
            elif shape_tool.GetShape_s(definition).IsNull():
                raise ValueError(f'Detailil {record["name"]} puudub geomeetria.')

        for index in range(1, roots.Length() + 1):
            visit(roots.Value(index), '', TopLoc_Location(), set())
        filenames = set()
        exports = []
        for record in definitions.values():
            record['quantity'] = counts[record['id']]
            if record['kind'] == 'assembly' and not include_assemblies:
                record['file'] = None
                continue
            directory = 'Koostud' if record['kind'] == 'assembly' else 'Detailid'
            basename = safe_name(prefix.strip() + record['name'])
            suffix = f'_{record["quantity"]}TK' if include_quantity else ''
            filename = basename + suffix + '.step'
            serial = 2
            while (directory + '/' + filename).casefold() in filenames:
                filename = basename + suffix + f'_joonis{serial}.step'
                serial += 1
            relative = directory + '/' + filename
            filenames.add(relative.casefold())
            record['file'] = relative
            if (destination / relative).exists():
                raise FileExistsError(f'Fail on juba olemas: {destination / relative}. Vali uus kaust.')
            exports.append(record)
        if not exports:
            raise ValueError('STEP-failis ei leitud eksporditavaid detaile.')
        manifest_names = ['step-manifest.json', 'step-manifest.csv']
        for filename in manifest_names:
            if (destination / filename).exists():
                raise FileExistsError(f'Fail on juba olemas: {destination / filename}. Vali uus kaust.')
        for index, record in enumerate(exports):
            staged = staging / f'export-{index:05d}.step'
            writer = STEPCAFControl_Writer()
            writer.SetNameMode(True)
            writer.SetColorMode(True)
            writer.SetLayerMode(True)
            from OCP.Interface import Interface_Static
            Interface_Static.SetCVal_s('write.step.unit', 'MM')
            if not writer.Transfer(record['label']) or writer.Write(str(staged)) != IFSelect_RetDone:
                raise ValueError(f'STEP eksport ebaõnnestus: {record["name"]}.')
            exported_doc, exported_tool = read_document(staged)
            exported_roots = TDF_LabelSequence()
            exported_tool.GetFreeShapes(exported_roots)
            if exported_roots.Length() != 1:
                raise ValueError(f'STEP järelkontroll ebaõnnestus: {record["name"]}.')
            original = shape_signature(shape_tool.GetShape_s(record['label']))
            restored = shape_signature(exported_tool.GetShape_s(exported_roots.Value(1)))
            if original[:2] != restored[:2] or not math.isclose(original[2], restored[2], rel_tol=1e-7, abs_tol=1e-7):
                raise ValueError(f'Eksporditud STEP geomeetria muutus: {record["name"]}.')
            if record['kind'] == 'assembly' and not exported_tool.IsAssembly_s(exported_roots.Value(1)):
                raise ValueError(f'Eksporditud STEP kaotas koostu struktuuri: {record["name"]}.')
            if structure_signature(shape_tool, record['label']) != structure_signature(exported_tool, exported_roots.Value(1)):
                raise ValueError(f'Eksporditud STEP kaotas nime, komponendi või asukoha: {record["name"]}.')
            record['staged'] = staged
        public_definitions = [{k: v for k, v in record.items() if k not in {'label', 'staged'}} for record in definitions.values()]
        manifest = {'format_version': 1, 'source': str(source), 'length_unit': 'mm',
                    'quantity_scope': 'total occurrences across all source roots',
                    'coordinates': 'definitions in local coordinates; occurrence transforms in manifest',
                    'definitions': public_definitions, 'occurrences': occurrences, 'warnings': warnings}
        staged_json = staging / manifest_names[0]
        staged_json.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding='utf-8')
        staged_csv = staging / manifest_names[1]
        with staged_csv.open('w', encoding='utf-8-sig', newline='') as stream:
            rows = csv.DictWriter(stream, fieldnames=['id', 'name', 'kind', 'quantity', 'file'])
            rows.writeheader()
            rows.writerows(public_definitions)
        destination.mkdir(parents=True, exist_ok=True)
        committed = []
        try:
            for record in exports:
                target = destination / record['file']
                target.parent.mkdir(parents=True, exist_ok=True)
                copy_exclusive(record['staged'], target, committed)
            for staged in [staged_json, staged_csv]:
                copy_exclusive(staged, destination / staged.name, committed)
        except BaseException:
            for target in committed:
                target.unlink(missing_ok=True)
            raise
        return {'ok': True, 'parts': sum(d['kind'] == 'part' for d in public_definitions),
                'assemblies': sum(d['kind'] == 'assembly' for d in public_definitions),
                'occurrences': len(occurrences), 'manifest': str(destination / manifest_names[0]),
                'files': [str(destination / d['file']) for d in public_definitions if d['file']],
                'warnings': warnings}


def structure_signature(tool, label, ancestors=frozenset()):
    definition = label
    if tool.IsReference_s(label):
        definition = TDF_Label()
        if not tool.GetReferredShape_s(label, definition):
            raise ValueError('Koostu järelkontrollis leiti puuduv viide.')
    key = label_id(definition)
    if key in ancestors:
        raise ValueError('Koostu järelkontrollis leiti tsükliline viide.')
    children = TDF_LabelSequence()
    tool.GetComponents_s(definition, children)
    items = []
    for index in range(1, children.Length() + 1):
        child = children.Value(index)
        transform = tuple(round(value, 7) for row in matrix(tool.GetLocation_s(child)) for value in row)
        items.append((transform, structure_signature(tool, child, ancestors | {key})))
    return (label_name(definition), bool(tool.IsAssembly_s(definition)), tuple(items))


def copy_exclusive(source, target, committed):
    with target.open('xb') as output:
        committed.append(target)
        with source.open('rb') as input_stream:
            shutil.copyfileobj(input_stream, output)


def read_document(path):
    from OCP.Interface import Interface_Static
    # OCCT converts source unit declarations into millimetres for this document.
    Interface_Static.SetCVal_s('xstep.cascade.unit', 'MM')
    reader = STEPCAFControl_Reader()
    reader.SetNameMode(True)
    reader.SetColorMode(True)
    reader.SetLayerMode(True)
    if reader.ReadFile(str(path)) != IFSelect_RetDone:
        raise ValueError('STEP-fail ei ole loetav või selle vorming ei ole toetatud.')
    doc = TDocStd_Document(TCollection_ExtendedString('BinXCAF'))
    XCAFDoc_DocumentTool.SetLengthUnit_s(doc, 0.001)
    if not reader.Transfer(doc):
        raise ValueError('STEP geomeetria import ebaõnnestus.')
    return doc, XCAFDoc_DocumentTool.ShapeTool_s(doc.Main())


def label_id(label):
    text = TCollection_AsciiString()
    TDF_Tool.Entry_s(label, text)
    return text.ToCString()


def label_name(label):
    attribute = TDataStd_Name()
    if label.FindAttribute(TDataStd_Name.GetID_s(), attribute):
        return attribute.Get().ToExtString().strip()
    return ''


def matrix(location):
    transform = location.Transformation()
    return [[transform.Value(row, column) for column in range(1, 5)] for row in range(1, 4)] + [[0.0, 0.0, 0.0, 1.0]]


def shape_signature(shape):
    counts = []
    for kind in (TopAbs_SOLID, TopAbs_FACE):
        explorer = TopExp_Explorer(shape, kind)
        count = 0
        while explorer.More():
            count += 1
            explorer.Next()
        counts.append(count)
    properties = GProp_GProps()
    BRepGProp.VolumeProperties_s(shape, properties)
    return (*counts, properties.Mass())


def main():
    parser = argparse.ArgumentParser(description='Eralda STEP-koostu detailid ja alamkoostud nimede järgi.')
    parser.add_argument('--input', required=True)
    parser.add_argument('--output', required=True)
    parser.add_argument('--prefix', default='')
    parser.add_argument('--include-quantity', action='store_true')
    parser.add_argument('--include-assemblies', action='store_true')
    args = parser.parse_args()
    try:
        with native_output_to_stderr():
            result = split_step(args.input, args.output, args.prefix, args.include_quantity, args.include_assemblies)
    except Exception as exc:
        print(json.dumps({'ok': False, 'error': str(exc)}, ensure_ascii=False))
        return 1
    print(json.dumps(result, ensure_ascii=False))
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
