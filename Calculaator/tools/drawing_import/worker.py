"""Local drawing preparation. JSON request/response files; never overwrites input.
Modes: DXF geometry cleanup, PDF vector paths or raster, raster silhouette/line drawing.
Output contours remain candidates until the user confirms scale and selection.
"""
from __future__ import annotations
import io, json, math, re, sys
from pathlib import Path
from collections import defaultdict, deque
import numpy as np
from PIL import Image, ImageOps

ANNOTATION = re.compile(r'(^|[ _\-])(dim\w*|text\w*|anno\w*|defpoints|center\w*|centre\w*|hidden\w*|mõõ\w*|abijoon\w*)([ _\-]|$)', re.I)
MAX_SEGMENTS = 150000
LANG = 'et'


def T(et, en):
    """2.7.28: the texts of the worker are Estonian by default (byte for byte as before); the request key 'language' = 'en' selects the English twin."""
    return en if LANG == 'en' else et


def area(p):
    return sum(a[0]*b[1]-b[0]*a[1] for a,b in zip(p,p[1:]+p[:1]))/2


def contains(poly,p):
    inside=False
    for a,b in zip(poly,poly[1:]+poly[:1]):
        if (a[1]>p[1])!=(b[1]>p[1]) and p[0]<(b[0]-a[0])*(p[1]-a[1])/(b[1]-a[1])+a[0]:inside=not inside
    return inside


def rdp(points,tol):
    # Iterative RDP avoids recursion failures on noisy photographs.
    if len(points)<3:return points
    keep={0,len(points)-1};pending=[(0,len(points)-1)]
    while pending:
        start,end=pending.pop()
        if end-start<2:continue
        a=np.asarray(points[start],dtype=float);b=np.asarray(points[end],dtype=float)
        p=np.asarray(points[start+1:end],dtype=float);v=b-a;den=float(v@v)
        t=np.clip(((p-a)@v)/den,0,1) if den else np.zeros(len(p))
        dist=np.sum((p-a-t[:,None]*v)**2,axis=1);idx=int(np.argmax(dist))
        if dist[idx]>tol*tol:
            mid=start+1+idx;keep.add(mid);pending.extend(((start,mid),(mid,end)))
    return [points[i] for i in sorted(keep)]


def simplify_closed(p,tol):
    if len(p)<4:return p
    if p[0]==p[-1]:p=p[:-1]
    k=max(range(len(p)),key=lambda i:math.dist(p[0],p[i]))
    return rdp(p[:k+1],tol)[:-1]+rdp(p[k:]+[p[0]],tol)[:-1]


def stitch(segments,tol,stats):
    """Snap nearby endpoints, deduplicate undirected edges, remove dangling branches.
    Branching residual components are rejected instead of guessing a cutting contour.
    """
    if len(segments)>MAX_SEGMENTS:raise ValueError(T('Liiga palju jooni. Piira lehte, kihte või valitud ala.','Too many lines. Limit the sheet, the layers or the selected area.'))
    nodes=[];grid=defaultdict(list);edges=set();snap=max(tol,1e-7)
    def node(p):
        if not all(math.isfinite(v) for v in p):raise ValueError(T('Vigane koordinaat.','Invalid coordinate.'))
        key=(math.floor(p[0]/snap),math.floor(p[1]/snap));candidates=[]
        for dx in (-1,0,1):
            for dy in (-1,0,1):
                for i in grid[(key[0]+dx,key[1]+dy)]:
                    d=math.dist(nodes[i],p)
                    if d<=snap:candidates.append((d,i))
        if candidates:return min(candidates)[1]
        i=len(nodes);nodes.append(tuple(p));grid[key].append(i);return i
    for a,b in segments:
        u,v=node(a),node(b)
        if u==v:stats['zero_segments']=stats.get('zero_segments',0)+1;continue
        edge=tuple(sorted((u,v)))
        if edge in edges:stats['duplicate_segments']=stats.get('duplicate_segments',0)+1
        edges.add(edge)
    adj=defaultdict(set)
    for u,v in edges:adj[u].add(v);adj[v].add(u)
    leaves=deque(u for u in adj if len(adj[u])<2)
    while leaves:
        u=leaves.popleft()
        for v in list(adj[u]):
            adj[v].remove(u);adj[u].remove(v);stats['open_segments_removed']=stats.get('open_segments_removed',0)+1
            if len(adj[v])==1:leaves.append(v)
    visited=set();rings=[]
    for first in adj:
        if first in visited or not adj[first]:continue
        component=set();todo=[first]
        while todo:
            u=todo.pop()
            if u in component:continue
            component.add(u);todo.extend(adj[u]-component)
        visited.update(component)
        if any(len(adj[u])!=2 for u in component):
            stats['ambiguous_components']=stats.get('ambiguous_components',0)+1;continue
        ring=[];prev=None;u=first
        while True:
            ring.append(nodes[u]);v=next(v for v in sorted(adj[u]) if v!=prev)
            prev,u=u,v
            if u==first:break
        if len(ring)>=3 and abs(area(ring))>1e-10:rings.append(ring)
    return rings


def dxf_geometry(path,req,stats,preview):
    import ezdxf
    from ezdxf.path import make_path
    from ezdxf.units import conversion_factor
    doc=ezdxf.readfile(path);units=int(doc.header.get('$INSUNITS',0))
    if units:
        try:factor=conversion_factor(units,4)
        except Exception:raise ValueError(T('DXF ühik pole toetatud. Määra joonisel millimeetrid.','The DXF unit is not supported. Set millimetres in the drawing.'))
    else:factor=1.;stats['warnings'].append(T('DXF on ühikuta: mõõtkava tuleb kinnitada teadaoleva mõõdu järgi.','The DXF has no unit: confirm the scale against a known dimension.'))
    layers=sorted(layer.dxf.name for layer in doc.layers);stats['layers']=layers;stats['units_known']=bool(units)
    wanted={s.strip().casefold() for s in req.get('layers','').split(',') if s.strip()}
    stats['excluded_layers']=[];segments=[]
    allowed={'LINE','ARC','CIRCLE','LWPOLYLINE','POLYLINE','ELLIPSE','SPLINE'}
    def process(entity,parent_layer='0',depth=0):
        if depth>16:raise ValueError(T('DXF plokkide pesastus on liiga sügav.','The DXF blocks are nested too deeply.'))
        kind=entity.dxftype();layer=entity.dxf.get('layer','0');layer=parent_layer if layer=='0' else layer
        # INSERT must be expanded before applying layer selection to its children.
        if kind=='INSERT':
            for child in entity.virtual_entities():process(child,layer,depth+1)
            return
        try:hidden=doc.layers.get(layer).is_off() or doc.layers.get(layer).is_frozen()
        except Exception:hidden=False
        if (wanted and layer.casefold() not in wanted) or (not wanted and (ANNOTATION.search(layer) or hidden)):
            stats['excluded_layers'].append(layer);return
        if kind not in allowed:
            stats['removed_entities'][kind]=stats['removed_entities'].get(kind,0)+1;return
        try:
            # Nonplanar geometry cannot be flattened silently to XY.
            poly=list(make_path(entity).flattening(distance=float(req['tolerance'])/factor,segments=8))
            if any(abs(float(p.z))>1e-5 for p in poly):raise ValueError(T('3D/Z-geomeetria vajab eraldi tasandamist.','3D/Z geometry needs to be flattened separately.'))
            pts=[(float(p.x)*factor,float(p.y)*factor) for p in poly]
            segments.extend(zip(pts,pts[1:]))
            if len(segments)>MAX_SEGMENTS:raise ValueError(T('DXF on liiga keerukas; vali vajalik kiht.','The DXF is too complex; choose the layer you need.'))
        except Exception as exc:raise ValueError(T(f'DXF {kind}, kiht {layer}: {exc}',f'DXF {kind}, layer {layer}: {exc}')) from exc
    for entity in doc.modelspace():process(entity)
    stats['excluded_layers']=sorted(set(stats['excluded_layers']))
    try:
        from ezdxf.addons.drawing import Frontend,RenderContext
        from ezdxf.addons.drawing.matplotlib import MatplotlibBackend
        from ezdxf.addons.drawing.config import Configuration,BackgroundPolicy,ColorPolicy
        from matplotlib.figure import Figure
        from matplotlib.backends.backend_agg import FigureCanvasAgg
        # A 250 x 200 mm page at 120 dpi; Figure/Agg directly, no pyplot GUI state.
        figure=Figure(figsize=(250/25.4,200/25.4),dpi=120);FigureCanvasAgg(figure)
        axes=figure.add_axes((0,0,1,1))
        Frontend(RenderContext(doc),MatplotlibBackend(axes,adjust_figure=False),config=Configuration(background_policy=BackgroundPolicy.WHITE,color_policy=ColorPolicy.BLACK)).draw_layout(doc.modelspace(),finalize=True)
        axes.set_aspect('equal',adjustable='datalim');axes.margins(.02);axes.set_axis_off()
        buffer=io.BytesIO();figure.savefig(buffer,format='png',dpi=120,facecolor='white')
        Image.open(buffer).convert('RGB').save(preview)
    except Exception:
        stats['warnings'].append(T('DXF originaali pildieelvaadet ei saanud luua; kontuurid on allpool kontrollitavad.','The image preview of the original DXF could not be created; the contours can be checked below.'))
    stats['source']='dxf';return segments,None,None


def cubic(a,b,c,d,tolerance):
    result=[a];stack=[(a,b,c,d,0)]
    while stack:
        a,b,c,d,depth=stack.pop()
        v=np.asarray(d)-a;length=np.linalg.norm(v)
        flat=max(abs(v[0]*(p[1]-a[1])-v[1]*(p[0]-a[0]))/length if length else math.dist(a,p) for p in (b,c))
        if flat<=tolerance or depth>=18:result.append(d);continue
        ab=tuple((x+y)/2 for x,y in zip(a,b));bc=tuple((x+y)/2 for x,y in zip(b,c));cd=tuple((x+y)/2 for x,y in zip(c,d))
        abc=tuple((x+y)/2 for x,y in zip(ab,bc));bcd=tuple((x+y)/2 for x,y in zip(bc,cd));mid=tuple((x+y)/2 for x,y in zip(abc,bcd))
        stack.extend(((mid,bcd,cd,d,depth+1),(a,ab,abc,mid,depth+1)))
    return result


TITLE_BLOCK_LABEL = re.compile(r'\b(?:scale|drawing\s*(?:number|no\.?)|joonise\s*number|date|sheet|rev(?:ision)?\.?|mõõtkava|kuupäev|leht)\b', re.I)


def drawing_area_dimensions(page):
    """Numbers standing alone on a text line inside the drawing area, as explicit dimensions.

    Title-block rows (at the height of or below a Scale/Drawing number/Date/Sheet/Rev label, and the
    bottom 20 % of the page) hold order numbers, years, mass and sheet sizes, never part dimensions.
    Years and 5–6 digit numbers (order/drawing numbers) are not dimensions either.
    """
    lines = [(line['bbox'][1], line['bbox'][3], line['text']) for line in page.text_lines()]
    # Only labels in the lower half of the page count as the title block: a revision table or a note near the top
    # ('Rev', 'Sheet metal 3 mm') must not push the title block up and hide the whole drawing area.
    title_top = min([top for top, _, text in lines if TITLE_BLOCK_LABEL.search(text) and top >= page.height * .5]
                    + [page.height * .8])
    dimensions = []
    for _, bottom, text in lines:
        # A line reaching below the topmost label is on a title-block row (even in a larger font) or under it.
        if bottom > title_top + .5: continue
        for value in re.findall(r'^\s*(\d{3,4}(?:[.,]\d+)?)\s*$', text):
            number = float(value.replace(',', '.'))
            if not (number == int(number) and 1990 <= number <= 2100): dimensions.append(number)
    return dimensions


def check_pdf_cut_view(page, req, stats):
    """Warn when a compressed/broken engineering view may pass as a complete cut contour.

    A title-block scale and an explicit dimension longer than the whole physical page mean that the
    view probably cannot contain the complete outline: the user must confirm the view is complete
    before the contours may be exported or added. This is checked even for raster mode and cropped
    views, but it no longer stops the import: order numbers, years and sheet sizes used to be read
    as dimensions and blocked complete drawings.
    """
    text = page.text()
    if not re.search(r'\b(?:drawing number|drawing no\.?|joonise number|lasercut)\b', text, re.I):
        return
    # Title-block labels and values may be in separate PDF text blocks (as in SolidWorks PDFs).
    scales = [(int(a), int(b)) for a,b in re.findall(r'(?<!\d)(\d{1,2})\s*:\s*(\d{1,3})(?!\d)', text)
              if int(b) and int(a) <= int(b)] if re.search(r'\bscale\b', text, re.I) else []
    dimensions = drawing_area_dimensions(page) if scales else []
    if scales and dimensions:
        page_max_mm = max(page.width, page.height) * 25.4 / 72
        for dimension in sorted(dimensions, reverse=True):
            if all(dimension * numerator / denominator > page_max_mm * 1.1 for numerator, denominator in scales):
                stats['partial_view_suspect'] = True
                stats['warnings'].append(T(
                    f'Võimalik katkestatud või osaline vaade: mõõt {dimension:g} mm ei mahu lehe mõõtkavas paberile '
                    f'(mõõtkava {scales[-1][0]}:{scales[-1][1]}, leht {page_max_mm:.0f} mm). '
                    'Kontrolli originaali eelvaatest, et vaade on täielik, enne DXF-i salvestamist või kalkulatsiooni lisamist.',
                    f'Possibly a broken or partial view: the dimension {dimension:g} mm does not fit on the paper at the scale of the sheet '
                    f'(scale {scales[-1][0]}:{scales[-1][1]}, sheet {page_max_mm:.0f} mm). '
                    'Check in the preview of the original that the view is complete before saving the DXF or adding it to the calculation.'))
                break
    if req.get('crop', [0,0,100,100]) == [0,0,100,100]:
        raise ValueError(T('Tehniline PDF sisaldab mitut vaadet, mõõte ja tiitelnurka. '
                           'Määra kärbe (%), mis hõlmab ainult üht täielikku lõikevaadet; '
                           'seejärel kinnita mõõt ja iga kontuur eraldi.',
                           'The technical PDF contains several views, dimensions and a title block. '
                           'Set a crop (%) that covers only one complete cutting view; '
                           'then confirm the dimension and each contour separately.'))


def estimate_pdf_envelope(page, stats):
    """An explicitly requested pricing envelope, never a recovered cutting contour."""
    text = page.text()
    pairs = re.findall(r'\b(?:PLT|PLATE)\s*(\d+(?:[.,]\d+)?)\s*[-–]\s*(\d+(?:[.,]\d+)?)\s*[x×]\s*(\d+(?:[.,]\d+)?)', text, re.I)
    if len(pairs) != 1:
        raise ValueError(T('Tiitelnurgast ei leitud ühte üheselt mõistetavat lehe mõõdupaari. '
                           'Hinnangulise mudeli jaoks sisesta detail kalkulatsiooni käsitsi või küsi mõõtudega lähtefail.',
                           'No single unambiguous pair of sheet dimensions was found in the title block. '
                           'For an estimated model enter the part into the calculation by hand or ask for the source file with dimensions.'))
    thickness,a,b=(float(v.replace(',','.')) for v in pairs[0]);length,width=max(a,b),min(a,b)
    if not all(math.isfinite(v) and .1<=v<=100000 for v in (length,width,thickness)):
        raise ValueError(T('Joonise tiitelnurga mõõdud ei sobi hinnanguliseks mudeliks.','The dimensions in the title block of the drawing do not suit an estimated model.'))
    stats.update(source='pdf-estimate',estimated_only=True,units_known=True,
                 estimated_length_mm=length,estimated_width_mm=width,suggested_thickness_mm=thickness)
    material=re.search(r'\b(?:PLT|PLATE)\s*\d+(?:[.,]\d+)?\s*[-–]\s*\d+(?:[.,]\d+)?\s*[x×]\s*\d+(?:[.,]\d+)?\s*\n\s*([^\n]{3,60})',text,re.I)
    if material:stats['suggested_material']=material.group(1).strip()
    stats['warnings'].append(T(
        f'AINULT KALKULATSIOONIKS: mõõt {length:g} × {width:g} mm, paksus {thickness:g} mm'
        + (f', materjal {stats["suggested_material"]}' if 'suggested_material' in stats else '') + ' on tiitelnurgast. '
        'Ristkülik on lehepinna hinnang, mitte detaili kontuur: avad, sälgud, täpne kaal ja lõikeaeg puuduvad. '
        'Lõike-DXF eksport on keelatud.',
        f'FOR THE CALCULATION ONLY: size {length:g} × {width:g} mm, thickness {thickness:g} mm'
        + (f', material {stats["suggested_material"]}' if 'suggested_material' in stats else '') + ' are from the title block. '
        'The rectangle is an estimate of the sheet area, not the contour of the part: holes, notches, the exact weight and the cutting time are missing. '
        'Export of a cutting DXF is disabled.'))
    return [[(0,0),(length,0),(length,width),(0,width)]],(0,0,length,width)


def pdf_geometry(path,req,stats,preview):
    from document_pdf import PdfFile,PasswordRequired
    try:doc=PdfFile(path)
    except PasswordRequired:raise ValueError(T('PDF on parooliga kaitstud.','The PDF is password protected.'))
    with doc:
        page_number=int(req.get('page',1))-1
        if not 0<=page_number<len(doc):raise ValueError(T(f'PDF-is on {len(doc)} lehte.',f'The PDF has {len(doc)} pages.'))
        # The page is read and shown unrotated (/Rotate ignored), as drawn.
        page=doc.page(page_number);stats['pages']=len(doc)
        estimate = req.get('estimate_outline',False)
        if not estimate:check_pdf_cut_view(page, req, stats)
        zoom=min(2,2048/max(page.width,page.height))
        page.render(zoom,rotated=False,gray=False)[0].save(preview)
        if estimate:
            rings,bounds=estimate_pdf_envelope(page,stats)
            outline=rings[0]
            return list(zip(outline,outline[1:]+outline[:1])),None,bounds
        if req.get('pdf_mode','vector')=='raster':
            stats['warnings'].append(T('PDF rasterrežiim: täpsus sõltub pildi lahutusest.','PDF raster mode: the accuracy depends on the resolution of the image.'))
            return None,Image.open(preview).copy(),None
        scale=25.4/72;height=page.height
        cv=lambda p:(float(p[0])*scale,(height-float(p[1]))*scale)
        paths=page.drawings();stats['pdf_paths']=len(paths);stats['pdf_text_removed']=page.text_block_count()
        segments=path_segments(paths,cv,float(req['tolerance']))
        stats['source']='pdf-vector';stats['units_known']=False
        stats['warnings'].append(T('PDF-i paberimõõt ei tõenda detaili mõõtkava. Kinnita tegelik laius.','The paper size of the PDF does not prove the scale of the part. Confirm the real width.'))
        if not segments:
            stats['warnings'].append(T('PDF-is pole vektorjooni: proovin skannitud lehe kontuuri automaatselt tuvastada. Kontrolli tulemus ja mõõtkava.','The PDF has no vector lines: trying to detect the contour of the scanned sheet automatically. Check the result and the scale.'))
            return None,Image.open(preview).copy(),None
        return segments,None,(0,0,page.width*scale,page.height*scale)


def path_segments(paths,cv,tolerance):
    """Line segments from subpaths of ('l',p,q), ('c',p0,p1,p2,p3) and ('qu',p0,p1,p2,p3) items."""
    segments=[]
    for drawing in paths:
        for item in drawing:
            kind=item[0]
            if kind=='l':points=[cv(item[1]),cv(item[2])]
            elif kind=='c':points=cubic(*(cv(p) for p in item[1:]),tolerance)
            elif kind=='qu':points=[cv(p) for p in item[1:]];points.append(points[0])
            else:continue
            segments.extend(zip(points,points[1:]))
    return segments


def svg_geometry(path,req,stats,preview):
    """SVG shapes as segments in mm (1 px = 1 pt, as the previous SVG-to-PDF route); text is left out."""
    from svgelements import SVG,Shape,Path as SvgPath,Text,Move,Line,Close,CubicBezier,QuadraticBezier,Arc
    try:svg=SVG.parse(str(path),ppi=72)
    except Exception as exc:raise ValueError(T(f'SVG-faili ei saanud lugeda: {exc}',f'The SVG file could not be read: {exc}')) from exc
    width=float(svg.width or 0);height=float(svg.height or 0)
    paths=[];filled=[];texts=0
    for element in svg.elements():
        if isinstance(element,Text):texts+=1;continue
        if not isinstance(element,Shape):continue
        shape=abs(SvgPath(element));subpaths=[];items=[];start=current=None
        for segment in shape.segments():
            if isinstance(segment,Move):
                if items:subpaths.append(items)
                items=[];start=current=(segment.end.x,segment.end.y);continue
            if current is None:continue
            end=(segment.end.x,segment.end.y) if segment.end is not None else start
            if isinstance(segment,Close):
                if end!=current:items.append(('l',current,end))
            elif isinstance(segment,Line):items.append(('l',current,end))
            elif isinstance(segment,CubicBezier):items.append(('c',current,(segment.control1.x,segment.control1.y),(segment.control2.x,segment.control2.y),end))
            elif isinstance(segment,QuadraticBezier):
                c=(segment.control.x,segment.control.y)
                items.append(('c',current,tuple(a+2/3*(b-a) for a,b in zip(current,c)),tuple(a+2/3*(b-a) for a,b in zip(end,c)),end))
            elif isinstance(segment,Arc):
                for piece in segment.as_cubic_curves():
                    items.append(('c',(piece.start.x,piece.start.y),(piece.control1.x,piece.control1.y),(piece.control2.x,piece.control2.y),(piece.end.x,piece.end.y)))
            current=end
        if items:subpaths.append(items)
        paths.extend(subpaths)
        if subpaths and element.fill is not None and element.fill.value is not None and element.fill.alpha:filled.append(subpaths)
    if width<=0 or height<=0:
        xs=[p[0] for d in paths for i in d for p in i[1:]];ys=[p[1] for d in paths for i in d for p in i[1:]]
        width=max(xs,default=1);height=max(ys,default=1)
    stats['pages']=1;stats['pdf_paths']=len(paths);stats['pdf_text_removed']=texts
    scale=25.4/72;tolerance=float(req['tolerance'])
    segments=path_segments(paths,lambda p:(float(p[0])*scale,(height-float(p[1]))*scale),tolerance)
    # Preview: the outlines (and even-odd fills) drawn with Pillow at up to 2048 px.
    zoom=min(2,2048/max(width,height));size=(max(1,math.ceil(width*zoom)),max(1,math.ceil(height*zoom)))
    image=Image.new('RGB',size,'white');from PIL import ImageDraw,ImageChops
    pixel_tolerance=max(.25,tolerance/scale*zoom)
    def rings(subpaths):
        for items in subpaths:
            ring=[]
            for a,b in path_segments([items],lambda p:(p[0]*zoom,p[1]*zoom),pixel_tolerance):
                if not ring:ring.append(a)
                ring.append(b)
            if len(ring)>=2:yield ring
    for subpaths in filled:
        mask=Image.new('1',size,0)
        for ring in rings(subpaths):
            if len(ring)>=3:
                one=Image.new('1',size,0);ImageDraw.Draw(one).polygon(ring,fill=1);mask=ImageChops.logical_xor(mask,one)
        image.paste((0,0,0),mask=mask)
    draw=ImageDraw.Draw(image)
    for ring in rings(paths):draw.line(ring,fill=(0,0,0),width=1)
    image.save(preview)
    stats['warnings'].append(T('SVG-i lehe mõõt ei tõenda detaili mõõtkava. Kinnita tegelik laius.','The page size of the SVG does not prove the scale of the part. Confirm the real width.'))
    if not segments:raise ValueError(T('SVG-is pole joonelemente.','The SVG has no line elements.'))
    return segments,None,(0,0,width*scale,height*scale)


def raster_rings(image,req,stats):
    from scipy import ndimage
    image=ImageOps.exif_transpose(image).convert('RGBA')
    bg=Image.new('RGBA',image.size,'white');bg.alpha_composite(image);image=bg.convert('L')
    image.thumbnail((2048,2048));a=np.asarray(image);mask=a<int(req.get('threshold',160))
    if req.get('invert',False):mask=~mask
    if req.get('raster_mode','silhouette')=='line':
        labels,count=ndimage.label(~mask)
        outside=set(np.unique(np.concatenate((labels[0],labels[-1],labels[:,0],labels[:,-1]))))
        sizes=np.bincount(labels.ravel());sizes[0]=0
        for i in outside:sizes[i]=0
        if not np.any(sizes):raise ValueError(T('Suletud joonise sisepinda ei leitud. Sulge jooned või kasuta silueti režiimi.','No inner area of a closed drawing was found. Close the lines or use the silhouette mode.'))
        mask=labels==int(np.argmax(sizes))
        stats['warnings'].append(T('Joonpildi režiim kasutab suurimat suletud heledat sisepinda. Mitme detaili korral töötle iga ala eraldi.','The line image mode uses the largest closed light inner area. With several parts, process each area separately.'))
    stats['source']='raster';stats['units_known']=False;stats['image_pixels']=[image.width,image.height]
    stats['warnings'].append(T('Pildikontuur on läviväärtusega tuvastatud lähendus. Määra tegelik laius ja kontrolli auke.','The image contour is an approximation detected with a threshold. Set the real width and check the holes.'))
    # Clockwise pixel boundary edges, traced with a right turn at diagonal contacts.
    padded=np.pad(mask,1);center=padded[1:-1,1:-1];edges=defaultdict(list)
    for neighbour,kind in ((padded[:-2,1:-1],0),(padded[1:-1,2:],1),(padded[2:,1:-1],2),(padded[1:-1,:-2],3)):
        ys,xs=np.nonzero(center & ~neighbour)
        if sum(map(len,edges.values()))+len(xs)>MAX_SEGMENTS:raise ValueError(T('Pilt on liiga mürane. Kärbi tausta või muuda läve.','The image is too noisy. Crop the background or change the threshold.'))
        for x,y in zip(xs.tolist(),ys.tolist()):
            endpoints=(((x,y),(x+1,y)),((x+1,y),(x+1,y+1)),((x+1,y+1),(x,y+1)),((x,y+1),(x,y)))
            u,v=endpoints[kind];edges[u].append(v)
    rings=[]
    while edges:
        start=next(iter(edges));u=start;prev=(start[0]-1,start[1]);ring=[]
        while True:
            ring.append((u[0],image.height-u[1]));choices=edges.get(u)
            if not choices:raise ValueError(T('Pildikontuuri ahel katkes.','The chain of the image contour broke.'))
            direction=(u[0]-prev[0],u[1]-prev[1]);angle=math.atan2(direction[1],direction[0])
            # In image coordinates positive angle turns right.
            v=min(choices,key=lambda p:((math.atan2(p[1]-u[1],p[0]-u[0])-angle)%(2*math.pi)-math.pi/2)%(2*math.pi))
            choices.remove(v)
            if not choices:del edges[u]
            prev,u=u,v
            if u==start:break
        ring=simplify_closed(ring,float(req.get('pixel_simplify',.75)))
        if len(ring)>=3 and abs(area(ring))>=float(req.get('min_pixels',12)):rings.append(ring)
    return rings,(0,0,image.width,image.height)


def process(req,output):
    global LANG
    LANG='en' if str(req.get('language','')).strip().lower()=='en' else 'et'
    path=Path(req['input']).resolve();output=Path(output);output.mkdir(parents=True,exist_ok=True)
    if not path.is_file():raise ValueError(T('Sisendfaili ei leitud.','Input file not found.'))
    req.setdefault('tolerance',.05);req.setdefault('join_tolerance',.1)
    for key in ('tolerance','join_tolerance'):
        req[key]=float(req[key])
        if not math.isfinite(req[key]) or not .0001<=req[key]<=10:raise ValueError(T('Tolerants peab olema 0,0001–10.','The tolerance must be 0.0001–10.'))
    stats={'warnings':[],'removed_entities':{}};preview=output/'source.png';ext=path.suffix.lower();rings=None
    if ext=='.dxf':segments,image,bounds=dxf_geometry(path,req,stats,preview)
    elif ext=='.pdf':segments,image,bounds=pdf_geometry(path,req,stats,preview)
    elif ext=='.svg':
        segments,image,bounds=svg_geometry(path,req,stats,preview)
        stats['source']='svg';stats['units_known']=False;stats['warnings'].append(T('SVG: tekst eemaldatakse ainult siis, kui see on tekst, mitte kontuurideks teisendatud kujund.','SVG: text is removed only when it is text, not a shape converted to contours.'))
    elif ext in ('.png','.jpg','.jpeg','.bmp','.tif','.tiff','.webp'):
        image=Image.open(path);image.seek(int(req.get('page',1))-1);image=ImageOps.exif_transpose(image).convert('RGBA')
        display=image.copy();display.thumbnail((2048,2048));display.save(preview);segments=None;bounds=None
    else:raise ValueError(T('Toetatud: DXF, PDF, SVG, PNG, JPG, BMP, TIFF, WebP.','Supported: DXF, PDF, SVG, PNG, JPG, BMP, TIFF, WebP.'))
    crop=req.get('crop',[0,0,100,100])
    if len(crop)!=4 or not all(math.isfinite(float(v)) for v in crop) or not (0<=crop[0]<crop[2]<=100 and 0<=crop[1]<crop[3]<=100):raise ValueError(T('Kärpeala: vasak/ülal/parem/all protsentides 0–100.','Crop area: left/top/right/bottom in percent 0–100.'))
    if image is None:
        rings=stitch(segments,req['join_tolerance'],stats)
        # Some PDFs have vector annotations over a scanned part drawing.
        if not rings and ext=='.pdf' and req.get('pdf_mode','vector')=='vector':
            stats['warnings'].append(T('PDF-i vektorjoontest ei tekkinud suletud lõikekontuuri; proovin skannitud lehe pilti. Kontrolli tulemus ja mõõtkava.','The vector lines of the PDF gave no closed cutting contour; trying the image of the scanned sheet. Check the result and the scale.'))
            image=Image.open(preview).copy()
            bounds=None
        elif not rings and ext=='.dxf':
            excluded=', '.join(stats['excluded_layers'][:8]) or T('puuduvad','none')
            raise ValueError(T(f'DXF-is ei leitud suletud lõikekontuure. Välja jäetud kihid: {excluded}. Vali vajadusel lõikekiht käsitsi või suurenda otspunktide ühendust (mm).',
                               f'No closed cutting contours were found in the DXF. Excluded layers: {excluded}. If needed choose the cutting layer by hand or increase the endpoint join (mm).'))
    if image is not None:
        cropped=crop!=[0,0,100,100]
        if cropped:
            image=image.crop((int(image.width*crop[0]/100),int(image.height*crop[1]/100),math.ceil(image.width*crop[2]/100),math.ceil(image.height*crop[3]/100)))
        raster_request=req
        if ext=='.pdf' and req.get('pdf_mode','vector')=='vector':
            # Sparse black lines describe a closed outline; filled shapes need their outer silhouette.
            rgba=ImageOps.exif_transpose(image).convert('RGBA')
            composed=Image.new('RGBA',rgba.size,'white');composed.alpha_composite(rgba)
            sample=composed.convert('L');sample.thumbnail((512,512))
            fraction=float(np.mean(np.asarray(sample)<int(req.get('threshold',160))))
            mode='line' if fraction<.2 else 'silhouette'
            raster_request=dict(req,raster_mode=mode)
            stats['warnings'].append(T(f'Automaatne pildituvastus ({"joon" if mode=="line" else "siluett"}): kontrolli eelvaates lõikekontuure enne DXF-i eksporti.',f'Automatic image detection ({"line" if mode=="line" else "silhouette"}): check the cutting contours in the preview before exporting the DXF.'))
        rings,bounds=raster_rings(image,raster_request,stats)
        if cropped and any(any(x<=0 or y<=0 or x>=bounds[2] or y>=bounds[3] for x,y in r) for r in rings):
            raise ValueError(T('Kärpepiir lõikab kujundit. Jäta detaili ümber taustavaru.','The crop border cuts the shape. Leave a margin of background around the part.'))
        crop=[0,0,100,100]
    if rings and bounds is None:
        allpts=[p for r in rings for p in r];bounds=(min(p[0] for p in allpts),min(p[1] for p in allpts),max(p[0] for p in allpts),max(p[1] for p in allpts))
    if bounds:
        x0,y0,x1,y1=bounds;cw=x1-x0;ch=y1-y0
        left=x0+crop[0]/100*cw;right=x0+crop[2]/100*cw;bottom=y1-crop[3]/100*ch;top=y1-crop[1]/100*ch
        rings=[r for r in rings if all(left-1e-6<=x<=right+1e-6 and bottom-1e-6<=y<=top+1e-6 for x,y in r)]
    if not rings:raise ValueError(T('Sobivaid suletud kontuure ei leitud. Kontrolli kihte, kärpeala ja režiimi.','No suitable closed contours were found. Check the layers, the crop area and the mode.'))
    rings.sort(key=lambda r:abs(area(r)),reverse=True)
    if len(rings)>2000:raise ValueError(T('Üle 2000 kontuuri: vali väiksem ala või puhasta müra.','Over 2000 contours: choose a smaller area or clean up the noise.'))
    # Parent is the smallest enclosing ring; hierarchy is later recomputed on selection.
    records=[]
    for i,r in enumerate(rings):
        parents=[j for j in range(i) if contains(rings[j],r[0])]
        parent=parents[-1] if parents else -1
        records.append({'id':i,'parent':parent,'area':abs(area(r)),'points':[{'x':x,'y':y} for x,y in r],
            'selected':i==0 or (parent>=0 and records[parent]['selected'])})
    pts=[p for r in rings for p in r];width=max(p[0] for p in pts)-min(p[0] for p in pts);height=max(p[1] for p in pts)-min(p[1] for p in pts)
    stats['candidate_contours']=len(rings)
    return {'version':1,'input':str(path),'preview':str(preview) if preview.exists() else '',
        'width':width,'height':height,'stats':stats,'contours':records}


def dispatch(req, output):
    """Missing operation retains the v1 API; explicit operations use strict v2."""
    if isinstance(req,dict) and 'operation' not in req:
        return process(req,output)
    from document_contracts import (DocumentError, ResourcePolicy, validate_request,
        correlation, error_response, json_bytes)
    from document_source import inspect_document
    from document_analysis import analyze_document
    try:
        validate_request(req)
        envelope={'version':2,'operation':req['operation'],'ok':True,**correlation(req)}
        if req['operation']=='document.inspect':
            page=inspect_document(req,output)
            envelope.update(page=page,source_sha256=page['source_sha256'])
        else:
            envelope['result']=analyze_document(req,output)
        json_bytes(envelope,ResourcePolicy())
        return envelope
    except DocumentError as exc:
        return error_response(req,exc)
    except MemoryError:
        return error_response(req,DocumentError('MEMORY_LIMIT'))
    except OSError:
        return error_response(req,DocumentError('IO_ERROR'))
    except Exception:
        return error_response(req,DocumentError('INTERNAL_ERROR'))


def main():
    # -I deliberately excludes the script directory: add only this trusted,
    # pinned worker location, never the request/input/current directory.
    sys.path.insert(0,str(Path(__file__).resolve().parent))
    from document_contracts import read_request, atomic_response, DocumentError, error_response
    request=Path(sys.argv[1]);response=Path(sys.argv[2]);req=None
    try:
        req=read_request(request)
        if isinstance(req,dict):
            source=req.get('input_path') if 'operation' in req else req.get('input')
            if isinstance(source,str) and response.resolve()==Path(source).resolve():
                # No response can be written to this destination safely.
                sys.stderr.write('ARTIFACT_SOURCE_COLLISION\n');sys.exit(1)
        data=dispatch(req,response.parent)
        atomic_response(response,data)
        if data.get('ok') is False:sys.exit(1)
    except Exception as exc:
        if isinstance(exc,DocumentError):
            data=error_response(req,exc)
        elif isinstance(req,dict) and 'operation' in req:
            data=error_response(req,DocumentError('IO_ERROR' if isinstance(exc,OSError) else 'INTERNAL_ERROR'))
        else:
            data={'error':str(exc)}
        atomic_response(response,data);sys.exit(1)

if __name__=='__main__':main()
