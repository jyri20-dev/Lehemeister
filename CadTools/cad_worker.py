"""Vector CAD interchange. No inferred PDF scale and no raster autotracing."""
import argparse
import hashlib
import json
import math
from pathlib import Path
import sys
import tempfile


def new_dxf():
    import ezdxf
    doc = ezdxf.new('R2000')
    doc.units = 4
    return doc


def pdf_to_dxf(source, target, page_number, scale, crop, tolerance):
    import pdfplumber
    from ezdxf.math import Bezier4P, Vec3
    doc = new_dxf()
    model = doc.modelspace()
    warnings = []
    box = None
    with pdfplumber.open(source) as pdf:
        if not 1 <= page_number <= len(pdf.pages):
            raise ValueError('PDF-i lehe number ei ole kehtiv.')
        page = pdf.pages[page_number - 1]
        if crop:
            box = tuple(float(x) for x in crop.split(','))
            if len(box) != 4 or box[0] >= box[2] or box[1] >= box[3]:
                raise ValueError('Ala peab olema x1,y1,x2,y2 PDF-punktides, vasakult ülalt.')
            page = page.crop(box, strict=True)
        factor = 25.4 / 72 * scale
        def point(p):
            return (p[0] * factor, (page.root_page.height - p[1]) * factor, 0)
        def line(a, b, layer):
            # Liang-Barsky clipping: page.crop alone only filters object boxes.
            if box:
                xmin,xmax=box[0]*factor,box[2]*factor
                ymin,ymax=(page.root_page.height-box[3])*factor,(page.root_page.height-box[1])*factor
                dx,dy=b[0]-a[0],b[1]-a[1]; low,high=0.,1.
                for p,q in [(-dx,a[0]-xmin),(dx,xmax-a[0]),(-dy,a[1]-ymin),(dy,ymax-a[1])]:
                    if abs(p)<1e-15:
                        if q<0:return
                    elif p<0:low=max(low,q/p)
                    else:high=min(high,q/p)
                if low>high:return
                b=(a[0]+high*dx,a[1]+high*dy,0);a=(a[0]+low*dx,a[1]+low*dy,0)
            if math.dist(a,b)>1e-12:model.add_line(a,b,dxfattribs={'layer':layer})
        for obj in page.lines + page.rects + page.curves:
            # Filled areas and glyph outlines are not automatically cutting lines.
            if not obj.get('stroke', False):
                continue
            if obj.get('dash') and obj['dash'][0]:
                layer = 'DASHED'
            else:
                layer = 'CUT'
            if layer not in doc.layers:
                doc.layers.new(layer)
            path = obj.get('path')
            if not path:
                warnings.append('Vektoril puudub täielik teekond; teisendus peatatud.')
                raise ValueError(warnings[-1])
            current = start = None
            for command in path:
                op = command[0]
                if op == 'm':
                    current = start = point(command[1])
                elif op == 'l':
                    end = point(command[1])
                    line(current, end, layer)
                    current = end
                elif op == 'c':
                    end = point(command[3])
                    curve = Bezier4P([Vec3(p) for p in [current, point(command[1]), point(command[2]), end]])
                    pts = list(curve.flattening(tolerance))
                    for a,b in zip(pts,pts[1:]):line(a,b,layer)
                    current = end
                elif op == 'h':
                    line(current, start, layer)
                    current = start
                else:
                    raise ValueError('Toetamata PDF-i teekond: ' + op)
        if not len(model):
            raise ValueError('PDF-is ei leitud joonestatud vektorkontuure. Skannitud pilti ei saa automaatselt täpseks lõikefailiks muuta.')
        if page.images:
            warnings.append('PDF-is on pilte; need jäeti välja. Vektorjoonise täielikkust tuleb eelvaates kontrollida.')
        warnings.append('PDF-i mõõtkava on kasutaja sisestatud. Kontrolli tuntud mõõtu; teksti ja täiteid ei ekspordita, mõõdujooned vajavad puhastamist.')
        warnings.append('Katkendlikud jooned on kihil DASHED; ära kasuta neid lõikamiseks enne kontrolli.')
        doc.saveas(target)
        return {'entities': len(model), 'pages': len(pdf.pages), 'page': page_number, 'scale': scale, 'warnings': warnings}


def load_shape(source):
    from OCP.IFSelect import IFSelect_RetDone
    if Path(source).suffix.lower() in {'.iges', '.igs'}:
        from OCP.IGESControl import IGESControl_Reader
        reader = IGESControl_Reader()
    else:
        from OCP.STEPControl import STEPControl_Reader
        reader = STEPControl_Reader()
    if reader.ReadFile(str(source)) != IFSelect_RetDone:
        raise ValueError('3D-faili ei saanud lugeda.')
    if not reader.TransferRoots():
        raise ValueError('3D-failis puudub geomeetria.')
    return reader.OneShape()


def shape_faces(source):
    from OCP.TopAbs import TopAbs_FACE
    from OCP.TopExp import TopExp_Explorer
    from OCP.TopoDS import TopoDS
    from OCP.BRepAdaptor import BRepAdaptor_Surface
    from OCP.GeomAbs import GeomAbs_Plane
    from OCP.GProp import GProp_GProps
    from OCP.BRepGProp import BRepGProp
    result = []
    exp = TopExp_Explorer(load_shape(source), TopAbs_FACE)
    number = 0
    while exp.More():
        number += 1
        face = TopoDS.Face_s(exp.Current())
        surface = BRepAdaptor_Surface(face)
        if surface.GetType() == GeomAbs_Plane:
            props = GProp_GProps()
            BRepGProp.SurfaceProperties_s(face, props)
            n = surface.Plane().Axis().Direction()
            result.append({'face': number, 'area_mm2': props.Mass(), 'normal': [n.X(), n.Y(), n.Z()]})
        exp.Next()
    return result


def face_to_dxf(source, target, face_number, tolerance):
    from OCP.TopAbs import TopAbs_FACE, TopAbs_EDGE
    from OCP.TopExp import TopExp_Explorer
    from OCP.TopoDS import TopoDS
    from OCP.BRepAdaptor import BRepAdaptor_Surface, BRepAdaptor_Curve
    from OCP.GeomAbs import GeomAbs_Plane, GeomAbs_Line, GeomAbs_Circle
    from OCP.GCPnts import GCPnts_QuasiUniformDeflection
    exp = TopExp_Explorer(load_shape(source), TopAbs_FACE)
    for _ in range(face_number - 1):
        if not exp.More(): raise ValueError('Pinna number ei ole kehtiv.')
        exp.Next()
    if not exp.More(): raise ValueError('Pinna number ei ole kehtiv.')
    face = TopoDS.Face_s(exp.Current())
    surface = BRepAdaptor_Surface(face)
    if surface.GetType() != GeomAbs_Plane:
        raise ValueError('Valitud pind ei ole tasapinnaline. Painutatud detail vajab lahtivoltimist.')
    position = surface.Plane().Position()
    origin, xaxis, yaxis = position.Location(), position.XDirection(), position.YDirection()
    def xy(p):
        v = (p.X()-origin.X(), p.Y()-origin.Y(), p.Z()-origin.Z())
        return (sum(a*b for a,b in zip(v, (xaxis.X(),xaxis.Y(),xaxis.Z()))), sum(a*b for a,b in zip(v, (yaxis.X(),yaxis.Y(),yaxis.Z()))))
    doc = new_dxf(); model = doc.modelspace(); approximated = 0
    edges = TopExp_Explorer(face, TopAbs_EDGE)
    while edges.More():
        edge = TopoDS.Edge_s(edges.Current()); curve = BRepAdaptor_Curve(edge)
        first, last = curve.FirstParameter(), curve.LastParameter()
        if curve.GetType() == GeomAbs_Line:
            model.add_line(xy(curve.Value(first)), xy(curve.Value(last)))
        elif curve.GetType() == GeomAbs_Circle:
            circle = curve.Circle(); center = xy(circle.Location())
            if abs(last-first-2*math.pi) < 1e-7:
                model.add_circle(center, circle.Radius())
            else:
                a,b = xy(curve.Value(first)),xy(curve.Value(last))
                start,end = [math.degrees(math.atan2(p[1]-center[1],p[0]-center[0]))%360 for p in (a,b)]
                axis = circle.Axis().Direction(); normal = position.Direction()
                if axis.Dot(normal) < 0: start,end = end,start
                model.add_arc(center,circle.Radius(),start,end)
        else:
            sampler = GCPnts_QuasiUniformDeflection(curve, tolerance, first, last)
            if not sampler.IsDone() or sampler.NbPoints() < 2:
                raise ValueError('Kõvera täpne lähendamine ebaõnnestus.')
            pts=[xy(sampler.Value(i)) for i in range(1,sampler.NbPoints()+1)]
            for a,b in zip(pts,pts[1:]):model.add_line(a,b)
            approximated += 1
        edges.Next()
    if not len(model): raise ValueError('Valitud pinnal puuduvad servad.')
    doc.saveas(target)
    return {'entities':len(model),'face':face_number,'warnings':[f'{approximated} kõverat lähendati sirglõikudeks tolerantsiga {tolerance} mm. See on valitud pinna kontuur, mitte lahtivolditud detail.']}


def dxf_to_pdf(source, target, tolerance):
    import ezdxf
    from ezdxf.disassemble import recursive_decompose
    from ezdxf.path import make_path
    from ezdxf import bbox
    from reportlab.pdfgen import canvas
    from reportlab.lib.units import mm
    doc = ezdxf.readfile(source)
    factor = ezdxf.units.conversion_factor(doc.units, 4) if doc.units else None
    if factor is None:
        raise ValueError('DXF-i ühikud pole määratud. Määra millimeetrid enne PDF-i salvestamist.')
    paths = []
    for e in recursive_decompose(doc.modelspace()):
        if e.dxftype() in {'TEXT','MTEXT','ATTRIB','ATTDEF','DIMENSION','HATCH'}: continue
        try: path = make_path(e)
        except Exception as exc: raise ValueError('PDF ei toeta objekti ' + e.dxftype()) from exc
        vertices = list(path.flattening(tolerance/factor))
        if any(abs(p.z) > 1e-6 for p in vertices): raise ValueError('PDF-i jaoks peab joonis olema XY-tasandil.')
        if vertices: paths.append(vertices)
    if not paths: raise ValueError('Joonisel pole PDF-i jaoks kontuure.')
    xs=[p.x*factor for ps in paths for p in ps];ys=[p.y*factor for ps in paths for p in ps]
    width,height=max(xs)-min(xs)+20,max(ys)-min(ys)+20
    if width*mm>14400 or height*mm>14400: raise ValueError('1:1 PDF-leht on liiga suur (üle 5080 mm).')
    out=canvas.Canvas(str(target),pagesize=(width*mm,height*mm),pageCompression=1)
    out.setTitle(Path(source).stem+' — 1:1 mm');out.setLineWidth(0.2)
    for ps in paths:
        p=out.beginPath();p.moveTo((ps[0].x*factor-min(xs)+10)*mm,(ps[0].y*factor-min(ys)+10)*mm)
        for v in ps[1:]:p.lineTo((v.x*factor-min(xs)+10)*mm,(v.y*factor-min(ys)+10)*mm)
        out.drawPath(p,stroke=1,fill=0)
    out.showPage();out.save()
    return {'paths':len(paths),'width_mm':width,'height_mm':height,'warnings':['PDF on 1:1 millimeetrites. Printimisel vali tegelik suurus; sirgeks lähendatud kõverate tolerants '+str(tolerance)+' mm.']}


# Measurements and leaders are drawing annotations, not cutting geometry. Preparation leaves them out
# (with the anonymous *D blocks that draw them) and counts them, instead of exploding them into LINEs.
ANNOTATION_KINDS={'DIMENSION','ARC_DIMENSION','LARGE_RADIAL_DIMENSION','LEADER','MULTILEADER','MLEADER','TOLERANCE'}


def geometry_entities(entities,skipped):
    """ezdxf.disassemble.recursive_decompose without annotations: blocks are expanded the same way,
    but DIMENSION/LEADER/MULTILEADER/TOLERANCE and references to *D blocks are counted in skipped."""
    from ezdxf.entities import Insert
    from ezdxf.protocols import SupportsVirtualEntities,virtual_entities
    for entity in entities:
        kind=entity.dxftype()
        if kind in ANNOTATION_KINDS or (isinstance(entity,Insert) and entity.dxf.name.upper().startswith('*D')):
            key='*D' if isinstance(entity,Insert) else kind
            skipped[key]=skipped.get(key,0)+1
        elif isinstance(entity,Insert):
            if entity.mcount>1:
                yield from geometry_entities(entity.multi_insert(),skipped)
            else:
                yield from entity.attribs
                yield from geometry_entities(virtual_entities(entity),skipped)
        elif isinstance(entity,SupportsVirtualEntities):
            yield from geometry_entities(virtual_entities(entity),skipped)
        else:
            yield entity


def normalize_dxf(source,target,tolerance):
    import ezdxf
    from ezdxf.path import make_path
    from ezdxf.addons import Importer
    from ezdxf.math import Vec3
    original=ezdxf.readfile(source)
    doc=ezdxf.new('R2000');doc.units=original.units
    model=doc.modelspace(); importer=Importer(original,doc)
    approximated=annotations=0; skipped={}
    for entity in geometry_entities(original.modelspace(),skipped):
        kind=entity.dxftype()
        if kind in {'TEXT','MTEXT'}:
            if abs(entity.dxf.insert.z)>1e-7:raise ValueError('Infotekst ei ole XY-tasandil.')
            importer.import_entity(entity)
        elif kind=='ATTRIB':
            text=entity.copy()
            # Attribute labels must become ordinary positioned text after block expansion.
            model.add_text(text.dxf.text,dxfattribs={'insert':text.dxf.insert,'height':text.dxf.height,'rotation':text.dxf.rotation,'layer':text.dxf.layer})
        elif kind in {'HATCH','SOLID','TRACE','IMAGE','WIPEOUT','POINT'}:
            annotations+=1
        elif kind=='LINE' or (kind in {'ARC','CIRCLE'} and abs(Vec3(entity.dxf.get('extrusion',(0,0,1))).z-1)<1e-8):
            points=[entity.dxf.start,entity.dxf.end] if kind=='LINE' else [entity.dxf.center]
            if any(abs(Vec3(p).z)>1e-7 or not all(math.isfinite(c) for c in Vec3(p)) for p in points) or abs(entity.dxf.get('thickness',0))>1e-7:
                raise ValueError('3D-geomeetriat ei projitseerita automaatselt XY-tasandile.')
            entity=entity.copy()
            entity.dxf.extrusion=(0,0,1)
            if kind=='LINE':
                entity.dxf.start=(entity.dxf.start.x,entity.dxf.start.y,0)
                entity.dxf.end=(entity.dxf.end.x,entity.dxf.end.y,0)
            else:entity.dxf.center=(entity.dxf.center.x,entity.dxf.center.y,0)
            importer.import_entity(entity)
        elif kind in {'LWPOLYLINE','POLYLINE','SPLINE','ELLIPSE','ARC','CIRCLE'}:
            path=make_path(entity)
            pts=list(path.flattening(tolerance))
            if any(abs(p.z)>1e-7 or not all(math.isfinite(c) for c in p) for p in pts):raise ValueError('Kõver ei ole XY-tasandil või koordinaadid ei ole kehtivad.')
            for a,b in zip(pts,pts[1:]):
                if a.distance(b)>1e-12:model.add_line((a.x,a.y),(b.x,b.y),dxfattribs={'layer':entity.dxf.layer})
            approximated+=1
        else:
            raise ValueError('DXF-i ettevalmistus ei toeta objekti '+kind+'. Vali puhastajas sobivad kihid.')
    importer.finalize()
    if not len(model):raise ValueError('DXF-is puudub toetatud mudeliruumi geomeetria.')
    doc.saveas(target)
    warnings=[f'Plokid avati; {approximated} kõverat/polüjoont lähendati sirglõikudeks tolerantsiga {tolerance} jooniseühikut. {annotations} täite-, pildi- või abipunktiobjekti jäeti välja. Infotekstid säilivad. Kontrolli kontuure eelvaates.']
    if skipped:
        warnings.append(f'{sum(skipped.values())} mõõtu või viidet jäeti välja, neid ei lõigata ('+', '.join(f'{k} {v}' for k,v in sorted(skipped.items()))+').')
    return {'entities':len(model),'annotations_skipped':dict(sorted(skipped.items())),'warnings':warnings}


def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('mode',choices=['pdf','face','faces','print','normalize'])
    ap.add_argument('--input',required=True);ap.add_argument('--output')
    ap.add_argument('--page',type=int,default=1);ap.add_argument('--scale',type=float,default=1)
    ap.add_argument('--crop',default='');ap.add_argument('--face',type=int,default=1)
    ap.add_argument('--tolerance',type=float,default=0.01)
    args=ap.parse_args()
    if not math.isfinite(args.scale) or args.scale<=0 or not math.isfinite(args.tolerance) or args.tolerance<=0:raise ValueError('Mõõtkava ja tolerants peavad olema positiivsed.')
    if args.mode=='faces': return {'ok':True,'faces':shape_faces(args.input)}
    target=Path(args.output)
    if target.exists(): raise FileExistsError('Väljundfail on juba olemas: '+str(target))
    if target.resolve()==Path(args.input).resolve(): raise ValueError('Algfaili ei kirjutata üle.')
    target.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='cad-import-') as tmp:
        staged=Path(tmp)/target.name
        if args.mode=='pdf': result=pdf_to_dxf(args.input,staged,args.page,args.scale,args.crop,args.tolerance)
        elif args.mode=='face': result=face_to_dxf(args.input,staged,args.face,args.tolerance)
        elif args.mode=='normalize':result=normalize_dxf(args.input,staged,args.tolerance)
        else:result=dxf_to_pdf(args.input,staged,args.tolerance)
        created=False
        try:
            with target.open('xb') as output:
                created=True
                output.write(staged.read_bytes())
        except Exception:
            if created:target.unlink(missing_ok=True)
            raise
    return dict(ok=True,output=str(target),source_sha256=hashlib.sha256(Path(args.input).read_bytes()).hexdigest(),**result)

if __name__=='__main__':
    # The JSON on stdout carries Cyrillic and Estonian names; a Windows pipe defaults to the ANSI code page (cp1252),
    # so the worker sets UTF-8 itself instead of relying on every caller to pass -X utf8.
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8')
    # Tracebacks and warnings go to the diagnostics log, which CadBridge.RunProcessAsync reads as UTF-8.
    if hasattr(sys.stderr, 'reconfigure'):
        sys.stderr.reconfigure(encoding='utf-8', errors='backslashreplace')
    try: result=main()
    except Exception as exc:result={'ok':False,'error':str(exc)}
    print(json.dumps(result,ensure_ascii=False))
    sys.exit(0 if result['ok'] else 1)
