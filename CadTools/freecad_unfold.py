"""FreeCAD/SheetMetal adapter; invoked in a separate installed FreeCAD process."""
import hashlib
import json
import math
import sys
import tempfile
from pathlib import Path
import FreeCAD as App
import Part


def _bend_records(info, aligned_bends):
    """Use workbench metadata only after matching its line to exported geometry.

    The supported getUnfold API returns trimmed lines in the source face plane,
    but BendInfo lines already in its origin-aligned XY plane. Match those
    coordinates rather than applying the source-plane transform twice.
    """
    records = []
    for index, bend in enumerate(info, 1):
        if not all(math.isfinite(value) for value in (bend.angle, bend.radius)) or bend.radius <= 0:
            raise ValueError('SheetMetal tagastas vigased painutuse andmed.')
        records.append({'id':index, 'sheetmetal_signed_included_angle_deg':bend.angle,
                        'sheetmetal_surface_radius_mm':bend.radius, 'line_segments':[]})
    tolerance = 1e-5
    for edge in aligned_bends.Edges:
        if edge.Curve.TypeId != 'Part::GeomLine':
            raise ValueError('Painutusjoon ei ole sirge; seda tööpingi versiooni ei toetata.')
        start, end = edge.Vertexes[0].Point, edge.Vertexes[-1].Point
        matches = []
        for index, bend in enumerate(info):
            # Workbench trimming can split one line around a hole.
            a, b = bend.line.Vertexes[0].Point, bend.line.Vertexes[-1].Point
            direction = b - a
            length = direction.Length
            if length <= tolerance:
                continue
            if all((p-a).cross(direction).Length/length <= tolerance and
                   -tolerance <= (p-a).dot(direction)/length <= length+tolerance
                   for p in (start, end)):
                matches.append(index)
        if len(matches) != 1:
            raise ValueError('Painutusjoonte asukoht ei ühti SheetMetal andmetega. Faile ei salvestatud.')
        records[matches[0]]['line_segments'].append({
            'start_mm':[start.x,start.y,start.z], 'end_mm':[end.x,end.y,end.z]})
    if any(not record['line_segments'] for record in records):
        raise ValueError('Mõnel painutusel puudub kontrollitud painutusjoon. Faile ei salvestatud.')
    return records


def _output_paths(request):
    cut = Path(request['output']).resolve()
    paths = {'cut_dxf':cut}
    if request.get('include_bend_outputs', False):
        paths['bend_dxf'] = Path(request.get('bend_output') or cut.with_name(cut.stem+'_painutus.dxf')).resolve()
        paths['bend_data_json'] = Path(request.get('bend_data_output') or cut.with_name(cut.stem+'_painutus.json')).resolve()
    if len(set(paths.values())) != len(paths) or Path(request['input']).resolve() in paths.values():
        raise ValueError('Väljundfailid peavad olema erinevad ja algfailist eraldi.')
    for path in paths.values():
        if path.exists():
            raise FileExistsError('Fail on juba olemas: '+str(path))
        if not path.parent.is_dir():
            raise FileNotFoundError('Salvestuskaust puudub: '+str(path.parent))
    return paths


def run_request(request):
    doc = None
    created = []
    try:
        source_hash = hashlib.sha256(Path(request['input']).read_bytes()).hexdigest()
        targets = {} if request.get('inspect') else _output_paths(request)
        sys.path.insert(0, request['sheetmetal'])
        import SheetMetalNewUnfolder as sm
        import importDXF
        doc = App.newDocument('CadUnfold')
        obj = doc.addObject('Part::Feature', 'ImportedSheet')
        obj.Shape = Part.read(request['input'])
        if len(obj.Shape.Solids) != 1:
            raise ValueError('Lahtivoltimiseks vali üks lehtmetalli detail; kooste tuleb enne eraldada.')
        if request.get('inspect'):
            result = {'ok':True,'faces':[{'face':i+1,'area_mm2':f.Area} for i,f in enumerate(obj.Shape.Faces) if f.Surface.TypeId == 'Part::GeomPlane']}
        else:
            face_number = request['face']
            if not 1 <= face_number <= len(obj.Shape.Faces):
                raise ValueError('Pinna number ei ole kehtiv.')
            root = obj.Shape.Faces[face_number-1]
            if root.Surface.TypeId != 'Part::GeomPlane':
                raise ValueError('Lahtivoltimise lähtepind peab olema tasapinnaline.')
            if not 0 < request['k_factor'] <= 0.5:
                raise ValueError('ANSI K-tegur peab olema suurem kui 0 ja kuni 0,5.')
            bac = sm.BendAllowanceCalculator.from_single_value(request['k_factor'], 'ansi')
            selected, shape, bends, normal, info = sm.getUnfold(bac, obj, f'Face{face_number}')
            profile, inner, holes = sm.SketchExtraction.extract_manually(shape, normal)
            align = sm.SketchExtraction.move_to_origin(profile, selected)
            cut = Part.makeCompound([profile, *inner, *holes]).transformed(align)
            flat = doc.addObject('Part::Feature', 'CutContours')
            flat.Shape = cut
            doc.recompute()
            thickness = sm.EstimateThickness.using_best_method(obj.Shape,face_number-1)
            with tempfile.TemporaryDirectory(prefix='CadUnfoldExport-') as temporary:
                staging = Path(temporary)
                # The cutting file always contains only cutting edges.
                importDXF.export([flat], str(staging/'cut_dxf.dxf'))
                if request.get('include_bend_outputs', False):
                    aligned_bends = bends.transformed(align)
                    records = _bend_records(info, aligned_bends)
                    # Native FreeCAD exporter uses feature names as layers;
                    # legacy exporter uses their groups. Define both alike.
                    drawing_cut = doc.addObject('Part::Feature','CUT')
                    drawing_cut.Shape = cut
                    cut_group = doc.addObject('App::DocumentObjectGroup','CutLayer')
                    cut_group.Label = 'CUT'; cut_group.addObject(drawing_cut)
                    export_objects = [drawing_cut]
                    if aligned_bends.Edges:
                        bend_object = doc.addObject('Part::Feature','BEND')
                        bend_object.Shape = aligned_bends
                        bend_group = doc.addObject('App::DocumentObjectGroup','BendLayer')
                        bend_group.Label = 'BEND'; bend_group.addObject(bend_object)
                        export_objects.append(bend_object)
                    doc.recompute()
                    importDXF.export(export_objects, str(staging/'bend_dxf.dxf'))
                    data = {'schema_version':1,'source':str(Path(request['input']).resolve()),
                            'source_sha256':source_hash,'units':'mm','k_factor_standard':'ANSI',
                            'k_factor':request['k_factor'],'thickness_mm':thickness,'bends':records,
                            'angle_convention':'SheetMetal signed included angle: sign follows its UP/DOWN convention; magnitude is 180 degrees minus the cylindrical sweep.',
                            'radius_convention':'Radius of the selected cylindrical surface; not necessarily the inner bend radius.',
                            'purpose':'Bending drawing and workbench metadata; not a machine-specific bending program.'}
                    (staging/'bend_data_json.json').write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')
                if hashlib.sha256(Path(request['input']).read_bytes()).hexdigest() != source_hash:
                    raise ValueError('Algfail muutus lahtivoltimise ajal. Faile ei salvestatud.')
                for kind, target in targets.items():
                    staged = staging/(kind+('.json' if kind=='bend_data_json' else '.dxf'))
                    if not staged.is_file() or not staged.stat().st_size:
                        raise ValueError('FreeCAD ei loonud väljundfaili: '+kind)
                    with target.open('xb') as destination:
                        created.append(target)
                        destination.write(staged.read_bytes())
            result = {'ok':True,'bends':len(info),'k_factor':request['k_factor'],'thickness_mm':sm.EstimateThickness.using_best_method(obj.Shape,face_number-1),
                      'files':{kind:str(path) for kind,path in targets.items()},'source_sha256':source_hash,
                      'warnings':['Lahtivolditud ühe detaili kontuur ANSI K-teguriga. Kontrolli paksust, painutuse raadiust ja tootmise painutusvaru. Painutusjooned jäeti lõikefailist välja.']}
            if request.get('include_bend_outputs', False):
                if info:
                    result['warnings'].append('Eraldi painutusjoonis sisaldab CUT- ja BEND-kihte; nurk ja pinnaraadius pärinevad SheetMetal tööpingist. See ei ole painutuspingi juhtprogramm.')
                else:
                    result['warnings'].append('Detailil ei tuvastatud painutusi: eraldi joonis sisaldab ainult CUT-kihti ja painutuste tabel on tühi.')
        return result
    except Exception:
        for path in created:
            path.unlink(missing_ok=True)
        raise
    finally:
        if doc is not None: App.closeDocument(doc.Name)
