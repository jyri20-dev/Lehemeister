"""Read-only inventory of BySoft BOX, NCP and companion previews. Python 3 stdlib only.
Usage: python tools/analyze_reference.py path/to/extracted/archive --output docs/reference_inventory.json
"""
import argparse, collections, gzip, json, math, re
import xml.etree.ElementTree as ET
from pathlib import Path

def analyze(folder):
    result = {'files': [], 'errors': [], 'counts': {}, 'box_roots': {}, 'geometry_types': {}}
    counts, roots, types = collections.Counter(), collections.Counter(), collections.Counter()
    for path in sorted(Path(folder).rglob('*')):
        if not path.is_file(): continue
        suffix = path.suffix.lower(); counts[suffix] += 1
        row = {'path': str(path.relative_to(folder)), 'type': suffix, 'bytes': path.stat().st_size}
        try:
            if suffix == '.box':
                data = gzip.decompress(path.read_bytes())
                if len(data) > 64*1024*1024: raise ValueError('XML exceeds 64 MiB')
                if b'<!DOCTYPE' in data.upper(): raise ValueError('DTD not supported')
                root = ET.fromstring(data); roots[root.tag] += 1
                row.update(root=root.tag, name=root.get('Name'), thickness=root.get('Thickness'),
                    dimensions=[root.get('SizeX'), root.get('SizeY')], net_area=root.get('EffectiveArea'),
                    nesting=(root.find('NestingSettings').attrib if root.find('NestingSettings') is not None else {}))
                geoms = root.find('Geometries')
                row['geometry_types'] = dict(collections.Counter(e.tag for e in geoms)) if geoms is not None else {}
                types.update(row['geometry_types'])
                row['contours'] = len(root.findall('./Geometries/Contour'))
                row['open_contours'] = 0; row['arc_segments'] = 0
                for contour in root.findall('./Geometries/Contour'):
                    vertices = contour.findall('./Vertices/Vertex')
                    pts = [list(map(float, v.get('Location', '').split())) for v in vertices]
                    if not pts or any(len(p)!=2 or not all(math.isfinite(x) for x in p) for p in pts):
                        raise ValueError('Invalid contour coordinates')
                    row['open_contours'] += int(math.dist(pts[0],pts[-1]) > 0.001)
                    row['arc_segments'] += sum(abs(float(v.get('Bulge','0'))) > 1e-10 for v in vertices[:-1])
                row['requested_parts'] = sum(int(e.get('Quantity','0')) for e in root.findall('./Parts/NestPart'))
                row['external_references'] = sum(1 for e in root.iter() for a in e.attrib if a.endswith('}uri'))
            elif suffix == '.ncp':
                text = path.read_text(encoding='utf-8-sig',errors='replace')
                row['metadata'] = {}
                for tag in ('MaterialInfo','ProcessInfo'):
                    m = re.search(r'<'+tag+r'\b[^>]*?/?>',text)
                    if m: row['metadata'][tag] = ET.fromstring(m[0]).attrib
                row['part_definitions'] = len(re.findall(r'<Part\s',text))
                row['commands'] = dict(collections.Counter(re.findall(r'(?<![A-Z])(?:G|M)\d+',re.sub(r'\([^\n]*\)','',text))))
            elif suffix == '.png':
                row['matching_box'] = path.with_suffix('.box').exists()
        except Exception as exc:
            result['errors'].append({'path': row['path'], 'error': str(exc)})
        result['files'].append(row)
    result.update(counts=dict(counts), box_roots=dict(roots), geometry_types=dict(types))
    return result

if __name__ == '__main__':
    parser=argparse.ArgumentParser();parser.add_argument('folder',type=Path);parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args(); report=analyze(args.folder)
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({k:v for k,v in report.items() if k!='files'},ensure_ascii=False,indent=2))
