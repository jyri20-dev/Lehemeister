"""Generate vector/3D fixtures for independent .NET and Windows form checks."""
from pathlib import Path
import sys
from reportlab.pdfgen import canvas
from reportlab.lib.units import mm
from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
from OCP.STEPControl import STEPControl_Writer,STEPControl_AsIs
from OCP.IFSelect import IFSelect_RetDone
# CI runs this with python -I (isolated mode, implies -P), which does not put the
# script folder on sys.path. Add it explicitly for the sibling cad_worker module
# instead of dropping -I; appended so it cannot shadow installed packages.
sys.path.append(str(Path(__file__).resolve().parent))
from cad_worker import pdf_to_dxf,face_to_dxf,shape_faces

root=Path(sys.argv[1]);root.mkdir(parents=True,exist_ok=False)
pdf=root/'drawing.pdf';c=canvas.Canvas(str(pdf),pagesize=(200*mm,150*mm))
c.rect(20*mm,20*mm,100*mm,50*mm,stroke=1,fill=0)
c.circle(50*mm,40*mm,5*mm,stroke=1,fill=0)
c.drawString(30*mm,100*mm,'annotation omitted');c.showPage();c.save()
pdf_to_dxf(pdf,root/'pdf.dxf',1,1,'',.01)
step=root/'box.step';writer=STEPControl_Writer();writer.Transfer(BRepPrimAPI_MakeBox(100,50,5).Shape(),STEPControl_AsIs)
assert writer.Write(str(step))==IFSelect_RetDone
face=max(shape_faces(step),key=lambda f:f['area_mm2'])
face_to_dxf(step,root/'step-face.dxf',face['face'],.01)
