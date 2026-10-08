"""Optional installed-FreeCAD integration regression.
Run with FREECAD_SHEETMETAL_PATH pointing to the installed workbench.
Uses FreeCAD's Python, Part, Draft, TechDraw and NetworkX modules.
"""
import os
from pathlib import Path
import tempfile
import unittest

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
if __name__=='__main__':unittest.main()
