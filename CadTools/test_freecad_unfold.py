"""Optional installed-FreeCAD integration regression.
Run with FREECAD_SHEETMETAL_PATH pointing to the installed workbench.
Uses FreeCAD's Python, Part, Draft, TechDraw and NetworkX modules.
"""
import os
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

@unittest.skipUnless(os.environ.get('FREECAD_SHEETMETAL_PATH'), 'Installed FreeCAD + SheetMetal required')
class UnfoldTest(unittest.TestCase):
 def test_bent_sheet_and_hole(self):
  import FreeCAD as App
  import Part
  from freecad_unfold import run_request
  v=App.Vector
  outer=Part.makeCylinder(5,40,v(30,0,5),v(0,1,0))
  inner=Part.makeCylinder(3,40,v(30,0,5),v(0,1,0))
  bend=outer.cut(inner).common(Part.makeBox(5,40,5,v(30,0,0)))
  left=Part.makeBox(30,40,2).cut(Part.makeCylinder(2,4,v(10,20,-1)))
  right=Part.makeBox(2,40,30,v(33,0,5))
  shape=left.fuse(bend).fuse(right).removeSplitter()
  self.assertTrue(shape.isValid());self.assertEqual(len(shape.Solids),1)
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);source=root/'bend.step';output=root/'unfold.dxf'
   shape.exportStep(str(source))
   request={'input':str(source),'output':str(output),'sheetmetal':os.environ['FREECAD_SHEETMETAL_PATH'],'face':1,'k_factor':.4,'inspect':True}
   inspection=run_request(request);self.assertTrue(inspection['faces'])
   request['inspect']=False
   for face in inspection['faces']:
    if abs(face['area_mm2']-(1200-4*3.141592653589793))<.01:
     request['face']=face['face'];break
   else:self.fail('Base face missing')
   result=run_request(request);self.assertEqual(result['bends'],1)
   self.assertEqual(set(result['files']),{'cut_dxf'})
   self.assertFalse(output.with_name('unfold_painutus.dxf').exists())
   # Round-trip through FreeCAD: outer dimensions and circular hole preserved.
   doc=App.newDocument('ReadBack')
   import importDXF
   try:
    importDXF.insert(str(output),doc.Name)
    objects=[o for o in doc.Objects if hasattr(o,'Shape') and not o.Shape.isNull()]
    allshape=Part.makeCompound([o.Shape for o in objects])
    box=allshape.BoundBox
    self.assertAlmostEqual(max(box.XLength,box.YLength),60+3.8*3.141592653589793/2,places=5)
    self.assertTrue(any(e.Curve.TypeId=='Part::GeomCircle' and abs(e.Curve.Radius-2)<1e-6 for e in allshape.Edges))
   finally:App.closeDocument(doc.Name)
   before=source.read_bytes()
   with self.assertRaises(FileExistsError):run_request(request)
   self.assertEqual(source.read_bytes(),before)
   request['output']=str(root/'separate.dxf');request['include_bend_outputs']=True
   result=run_request(request)
   data=json.loads(Path(result['files']['bend_data_json']).read_text(encoding='utf-8'))
   self.assertEqual(data['source_sha256'],hashlib.sha256(before).hexdigest())
   self.assertAlmostEqual(data['thickness_mm'],2,places=6)
   self.assertEqual(len(data['bends']),1)
   self.assertAlmostEqual(abs(data['bends'][0]['sheetmetal_signed_included_angle_deg']),90,places=6)
   self.assertTrue(data['bends'][0]['line_segments'])
   self.assertAlmostEqual(data['bends'][0]['sheetmetal_surface_radius_mm'],3,places=6)
   self.assertEqual(source.read_bytes(),before)
   bend_file=Path(result['files']['bend_dxf'])
   # Both layers have geometry; cutting output stays independent of bend lines.
   lines=bend_file.read_text().splitlines()
   layers={lines[i+1].strip() for i in range(0,len(lines)-1,2) if lines[i].strip()=='8'}
   self.assertTrue({'CUT','BEND'}<=layers, layers)
   plain=output.read_bytes()
   self.assertEqual(Path(result['files']['cut_dxf']).read_bytes(),plain)
   # Preflight protects all outputs, including an existing sidecar.
   request['output']=str(root/'collision.dxf')
   request['bend_output']=str(bend_file)
   bend_before=bend_file.read_bytes()
   with self.assertRaises(FileExistsError):run_request(request)
   self.assertFalse(Path(request['output']).exists())
   self.assertEqual(bend_file.read_bytes(),bend_before)
   # An I/O failure while publishing the final sidecar rolls back both new DXFs.
   request.pop('bend_output');request['output']=str(root/'rollback.dxf')
   real_open=Path.open
   def failing_open(path,mode='r',*args,**kwargs):
    if path.name=='rollback_painutus.json' and mode=='xb':
     raise OSError('Simulated disk write failure')
    return real_open(path,mode,*args,**kwargs)
   with patch.object(Path,'open',failing_open):
    with self.assertRaises(OSError):run_request(request)
   self.assertFalse((root/'rollback.dxf').exists())
   self.assertFalse((root/'rollback_painutus.dxf').exists())
   self.assertFalse((root/'rollback_painutus.json').exists())
   self.assertEqual(source.read_bytes(),before)

 def test_rotated_single_part_alignment(self):
  import FreeCAD as App
  import Part
  from freecad_unfold import run_request
  v=App.Vector
  bend=Part.makeCylinder(5,40,v(30,0,5),v(0,1,0)).cut(Part.makeCylinder(3,40,v(30,0,5),v(0,1,0))).common(Part.makeBox(5,40,5,v(30,0,0)))
  shape=Part.makeBox(30,40,2).fuse(bend).fuse(Part.makeBox(2,40,30,v(33,0,5))).removeSplitter()
  shape.rotate(v(0,0,0),v(1,1,1),37);shape.translate(v(100,-50,22))
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);source=root/'rotated.step';shape.exportStep(str(source))
   request={'input':str(source),'output':str(root/'rotated.dxf'),'sheetmetal':os.environ['FREECAD_SHEETMETAL_PATH'],'face':1,'k_factor':.4,'inspect':True}
   faces=run_request(request)['faces']
   request['face']=next(face['face'] for face in faces if abs(face['area_mm2']-1200)<.01)
   request['inspect']=False;request['include_bend_outputs']=True
   result=run_request(request)
   records=json.loads(Path(result['files']['bend_data_json']).read_text())['bends']
   self.assertEqual(len(records),1)
   for segment in records[0]['line_segments']:
    for point in (segment['start_mm'],segment['end_mm']):
     self.assertAlmostEqual(point[2],0,places=5)
     self.assertGreaterEqual(point[0],-1e-5);self.assertGreaterEqual(point[1],-1e-5)

 def test_flat_plate_has_no_invented_bends(self):
  import FreeCAD as App
  import Part
  from freecad_unfold import run_request
  shape=Part.makeBox(30,40,2)
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);source=root/'plate.step';shape.exportStep(str(source))
   request={'input':str(source),'output':str(root/'plate.dxf'),'sheetmetal':os.environ['FREECAD_SHEETMETAL_PATH'],'face':1,'k_factor':.4,'inspect':True}
   faces=run_request(request)['faces']
   request['face']=next(face['face'] for face in faces if abs(face['area_mm2']-1200)<.01)
   request['inspect']=False;request['include_bend_outputs']=True
   result=run_request(request)
   self.assertEqual(result['bends'],0)
   self.assertEqual(json.loads(Path(result['files']['bend_data_json']).read_text())['bends'],[])
   request['output']=str(source)
   before=source.read_bytes()
   with self.assertRaises(ValueError):run_request(request)
   self.assertEqual(source.read_bytes(),before)
if __name__=='__main__':unittest.main()
