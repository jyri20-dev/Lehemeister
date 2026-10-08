import importlib.util
import tempfile
from pathlib import Path
import unittest
import ezdxf
from reportlab.pdfgen import canvas
from reportlab.lib.units import mm
import pdfplumber
from cad_worker import pdf_to_dxf,dxf_to_pdf,face_to_dxf,shape_faces,normalize_dxf

class CadTests(unittest.TestCase):
 def test_vector_pdf_scale_crop_holes(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);source=root/'drawing.pdf';target=root/'drawing.dxf'
   c=canvas.Canvas(str(source),pagesize=(200*mm,150*mm))
   c.rect(20*mm,20*mm,100*mm,50*mm,stroke=1,fill=0)
   c.circle(50*mm,40*mm,5*mm,stroke=1,fill=0)
   c.drawString(30*mm,90*mm,'REMOVE TEXT');c.showPage();c.save()
   r=pdf_to_dxf(source,target,1,2,'',.01)
   doc=ezdxf.readfile(target);self.assertEqual(doc.units,4)
   self.assertFalse(doc.audit().has_errors)
   from ezdxf import bbox
   bounds=bbox.extents(doc.modelspace());self.assertAlmostEqual(bounds.size.x,200,places=3);self.assertAlmostEqual(bounds.size.y,100,places=3)
   self.assertFalse(doc.modelspace().query('TEXT MTEXT'))
   dxf_to_pdf(target,root/'clean.pdf',.01)
   with pdfplumber.open(root/'clean.pdf') as p:self.assertEqual(len(p.pages[0].chars),0);self.assertGreater(len(p.pages[0].lines)+len(p.pages[0].curves),0)
   pdf_to_dxf(source,root/'crop.dxf',1,1,'0,0,200,425',.01)
   cropped=bbox.extents(ezdxf.readfile(root/'crop.dxf').modelspace());self.assertLessEqual(cropped.extmax.x,200*25.4/72+1e-8)
 def test_blank_pdf_rejected(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);c=canvas.Canvas(str(root/'blank.pdf'));c.drawString(20,20,'text only');c.showPage();c.save()
   with self.assertRaises(ValueError):pdf_to_dxf(root/'blank.pdf',root/'no.dxf',1,1,'',.01)
 def test_step_planar_face(self):
  from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
  from OCP.STEPControl import STEPControl_Writer,STEPControl_AsIs
  from OCP.IFSelect import IFSelect_RetDone
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);source=root/'box.step';writer=STEPControl_Writer()
   writer.Transfer(BRepPrimAPI_MakeBox(100,50,5).Shape(),STEPControl_AsIs);self.assertEqual(writer.Write(str(source)),IFSelect_RetDone)
   faces=shape_faces(source);self.assertEqual(len(faces),6)
   face=max(faces,key=lambda x:x['area_mm2']);face_to_dxf(source,root/'face.dxf',face['face'],.01)
   doc=ezdxf.readfile(root/'face.dxf');self.assertEqual(len(doc.modelspace()),4);self.assertFalse(doc.audit().has_errors)
 def test_iges_face(self):
  from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
  from OCP.IGESControl import IGESControl_Writer
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);source=root/'box.igs';writer=IGESControl_Writer('MM',0)
   writer.AddShape(BRepPrimAPI_MakeBox(100,50,5).Shape());writer.ComputeModel();self.assertTrue(writer.Write(str(source)))
   faces=shape_faces(source);self.assertTrue(faces)
   face_to_dxf(source,root/'iges.dxf',max(faces,key=lambda x:x['area_mm2'])['face'],.01)
   self.assertEqual(len(ezdxf.readfile(root/'iges.dxf').modelspace()),4)
 def test_existing_output_and_missing_units(self):
  import subprocess,sys
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);source=root/'unknown.dxf';doc=ezdxf.new('R2000');doc.units=0;doc.modelspace().add_line((0,0),(10,0));doc.saveas(source)
   with self.assertRaises(ValueError):dxf_to_pdf(source,root/'no.pdf',.01)
   target=root/'existing.pdf';target.write_bytes(b'keep')
   result=subprocess.run([sys.executable,str(Path(__file__).with_name('cad_worker.py')),'print','--input',str(source),'--output',str(target)],capture_output=True,text=True)
   self.assertEqual(result.returncode,1);self.assertEqual(target.read_bytes(),b'keep')
 def test_blocks_curved_polylines_and_splines(self):
  from ezdxf.math import Vec3
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);source=root/'complex.dxf';target=root/'normalized.dxf'
   doc=ezdxf.new('R2000');doc.units=4
   block=doc.blocks.new('PART');block.add_line((0,0),(10,0))
   block.add_mtext('PART_NAME=A\\PQUANTITY=2\\PTHICKNESS=5',dxfattribs={'insert':(5,5,0)})
   doc.modelspace().add_blockref('PART',(100,50))
   doc.modelspace().add_lwpolyline([(0,0,1),(10,0,0)],format='xyb')
   doc.modelspace().add_spline(fit_points=[(0,20,0),(5,25,0),(10,20,0)])
   doc.saveas(source);normalize_dxf(source,target,.01)
   normalized=ezdxf.readfile(target);self.assertFalse(normalized.audit().has_errors)
   self.assertFalse(normalized.modelspace().query('INSERT SPLINE LWPOLYLINE'))
   self.assertTrue(any(e.dxf.start.isclose(Vec3(100,50,0)) for e in normalized.modelspace().query('LINE')))
   self.assertIn('PART_NAME=A',next(iter(normalized.modelspace().query('MTEXT'))).text)
 def test_normalization_rejects_3d(self):
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);doc=ezdxf.new('R2000');doc.modelspace().add_line((0,0,2),(10,0,2));doc.saveas(root/'3d.dxf')
   with self.assertRaises(ValueError):normalize_dxf(root/'3d.dxf',root/'no.dxf',.01)
 def test_reversed_plane_and_construction_points(self):
  from ezdxf import bbox
  with tempfile.TemporaryDirectory() as d:
   root=Path(d);doc=ezdxf.new('R2000');doc.units=4
   doc.modelspace().add_circle((10,20),5,dxfattribs={'extrusion':(0,0,-1)})
   doc.modelspace().add_point((999,999))
   doc.saveas(root/'reversed.dxf');normalize_dxf(root/'reversed.dxf',root/'prepared.dxf',.01)
   prepared=ezdxf.readfile(root/'prepared.dxf');bounds=bbox.extents(prepared.modelspace())
   self.assertAlmostEqual(bounds.extmin.x,-15,places=2);self.assertAlmostEqual(bounds.extmax.x,-5,places=2)
   self.assertFalse(prepared.modelspace().query('POINT'))
if __name__=='__main__':unittest.main()
