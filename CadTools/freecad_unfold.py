"""FreeCAD/SheetMetal adapter; invoked in a separate installed FreeCAD process."""
import sys
from pathlib import Path
import FreeCAD as App
import Part


def run_request(request):
    doc = None
    try:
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
            # Only cutting edges, no bend lines or bend labels.
            importDXF.export([flat], request['output'])
            if not Path(request['output']).is_file():
                raise ValueError('FreeCAD ei loonud DXF-faili.')
            result = {'ok':True,'bends':len(info),'k_factor':request['k_factor'],'thickness_mm':sm.EstimateThickness.using_best_method(obj.Shape,face_number-1),
                      'warnings':['Lahtivolditud ühe detaili kontuur ANSI K-teguriga. Kontrolli paksust, painutuse raadiust ja tootmise painutusvaru. Painutusjooned jäeti lõikefailist välja.']}
        return result
    finally:
        if doc is not None: App.closeDocument(doc.Name)
