"""Independent Python check of BOX bulge reconstruction against source dimensions.
This does NOT execute the C# importer or solver. Python 3 standard library only.
"""
import gzip, json, math, sys
import xml.etree.ElementTree as ET
from pathlib import Path

def reconstruct(root):
    points=[]
    for contour in root.findall('./Geometries/Contour'):
        vertices=contour.findall('./Vertices/Vertex')
        for a,b in zip(vertices,vertices[1:]):
            x,y=map(float,a.attrib['Location'].split());xx,yy=map(float,b.attrib['Location'].split())
            chord=math.hypot(xx-x,yy-y)
            if chord<1e-9:continue
            points.append((x,y));bulge=float(a.get('Bulge','0'))
            if abs(bulge)<1e-10:continue
            sweep=4*math.atan(bulge);radius=chord*(1+bulge*bulge)/(4*abs(bulge));k=(1-bulge*bulge)/(4*bulge)
            cx=(x+xx)/2-(yy-y)*k;cy=(y+yy)/2+(xx-x)*k;start=math.atan2(y-cy,x-cx)
            step=min(math.pi/36,2*math.acos(max(-1,min(1,1-.02/radius))))
            count=math.ceil(abs(sweep)/max(step,1e-6))
            if count>100000:raise ValueError('Arc segment limit')
            points.extend((cx+radius*math.cos(start+sweep*j/count),cy+radius*math.sin(start+sweep*j/count)) for j in range(1,count))
    if not points:raise ValueError('No contour points')
    return max(p[0] for p in points)-min(p[0] for p in points),max(p[1] for p in points)-min(p[1] for p in points)

if __name__=='__main__':
    folder=Path(sys.argv[1]);inventory=json.loads(Path(sys.argv[2]).read_text(encoding='utf-8'))
    rows=[]
    for row in inventory['files']:
        if row.get('root')!='Part' or row.get('open_contours') or any(t!='Contour' for t in row['geometry_types']):continue
        root=ET.fromstring(gzip.decompress((folder/row['path']).read_bytes()))
        w,h=reconstruct(root);expected=(float(root.attrib['SizeX']),float(root.attrib['SizeY']))
        delta=max(abs(w-expected[0]),abs(h-expected[1]))
        rows.append({'path':row['path'],'reconstructed':[w,h],'header':expected,'max_difference_mm':delta,'within_0_1_mm':delta<=.1})
    report={'method':'Independent Python bulge check, not execution of C# code','checked':len(rows),
        'within_0_1_mm':sum(r['within_0_1_mm'] for r in rows),'max_difference_mm':max(r['max_difference_mm'] for r in rows),
        'cases':rows}
    Path(sys.argv[3]).write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
    print({k:v for k,v in report.items() if k!='cases'})
