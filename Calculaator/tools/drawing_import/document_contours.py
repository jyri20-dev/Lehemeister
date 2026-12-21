"""Seeded pixel-cell boundaries. No gap filling, smoothing, or role confirmation."""
import hashlib
import math
import numpy as np
from scipy import ndimage
from PIL import Image
from document_contracts import DocumentError, check_count, check_pixels, finite
from document_coordinates import IDENTITY, minimum_scale, points


def gray_pixels(image, policy, deadline, preview=False):
    deadline.check()
    if not isinstance(image, Image.Image):
        raise DocumentError('INVALID_IMAGE')
    if preview:
        if max(image.size)>policy.preview_side: raise DocumentError('PREVIEW_PIXEL_LIMIT')
    else:
        check_pixels(image.width,image.height,policy,'roi')
    # Transparency is background, never an invented black edge.
    rgba=image.convert('RGBA')
    white=Image.new('RGBA',image.size,'white'); white.alpha_composite(rgba)
    result=np.asarray(white.convert('L'))
    deadline.check()
    return result


def propose_detail_regions(preview, transform, policy, deadline):
    """At most 64 preview-only boxes in source coordinates; not cutting geometry."""
    pixels=gray_pixels(preview,policy,deadline,preview=True)
    labels,count=ndimage.label(pixels<224,structure=np.ones((3,3)))
    deadline.check()
    check_count(count,policy.contours,'CONTOUR_LIMIT')
    regions=[]
    for box in ndimage.find_objects(labels):
        deadline.check()
        y,x=box; width=x.stop-x.start; height=y.stop-y.start
        if min(width,height)<3 or (width>.8*preview.width and height>.8*preview.height):
            continue
        # Margin is only a convenient editable ROI proposal.
        margin=3
        corners=points(transform,[(max(0,x.start-margin),max(0,y.start-margin)),
            (min(preview.width,x.stop+margin),max(0,y.start-margin)),
            (min(preview.width,x.stop+margin),min(preview.height,y.stop+margin)),
            (max(0,x.start-margin),min(preview.height,y.stop+margin))])
        regions.append({'id':f'view-{len(regions)}','work_area':{
            'x0':min(p['x'] for p in corners),'y0':min(p['y'] for p in corners),
            'x1':max(p['x'] for p in corners),'y1':max(p['y'] for p in corners)},
            'reasons':['PREVIEW_COMPONENT_ONLY','OPERATOR_WORK_AREA_REQUIRED']})
        if len(regions)==64: break
    deadline.check()
    return regions


def _boundary_loops(region, policy, deadline, used_edges=0, used_contours=0):
    """Trace only existing directed cell edges, counting before edge allocation."""
    # Region is known not to touch the ROI edge.
    horizontal=region[1:,:]!=region[:-1,:]
    vertical=region[:,1:]!=region[:,:-1]
    count=int(np.count_nonzero(horizontal))+int(np.count_nonzero(vertical))
    check_count(used_edges+count,policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
    deadline.check()
    outgoing={}
    def add(a,b):
        outgoing.setdefault(a,[]).append(b)
    for row in range(region.shape[0]-1):
        deadline.check()
        for x in np.flatnonzero(horizontal[row]):
            x=int(x); y=row+1
            if region[y,x]: add((x,y),(x+1,y))
            else: add((x+1,y),(x,y))
    for row in range(region.shape[0]):
        deadline.check()
        for col in np.flatnonzero(vertical[row]):
            x=int(col)+1; y=row
            if region[y,x]: add((x,y+1),(x,y))
            else: add((x,y),(x,y+1))
    loops=[]
    directions={(1,0):0,(0,1):1,(-1,0):2,(0,-1):3}
    while outgoing:
        deadline.check(); check_count(used_contours+len(loops)+1,policy.contours,'CONTOUR_LIMIT')
        start=next(iter(outgoing)); current=start; previous=None; loop=[start]
        while True:
            if len(loop)%256==0: deadline.check()
            choices=outgoing.get(current)
            if not choices: raise DocumentError('BOUNDARY_TOPOLOGY_UNRESOLVED')
            if previous is None or len(choices)==1: nxt=choices[0]
            else:
                incoming=directions[(current[0]-previous[0],current[1]-previous[1])]
                # Keep the foreground on the right at diagonal vertex contacts.
                def turn(p):
                    direction=directions[(p[0]-current[0],p[1]-current[1])]
                    return {1:0,0:1,3:2,2:3}[(direction-incoming)%4]
                nxt=min(choices,key=turn)
            choices.remove(nxt)
            if not choices: del outgoing[current]
            previous,current=current,nxt
            loop.append(current)
            if current==start: break
        # Remove only exact collinearity. No approximate corner displacement.
        raw=loop[:-1]
        simple=[p for i,p in enumerate(raw)
                if (p[0]-raw[i-1][0],p[1]-raw[i-1][1]) !=
                   (raw[(i+1)%len(raw)][0]-p[0],raw[(i+1)%len(raw)][1]-p[1])]
        if len(simple)<3: raise DocumentError('BOUNDARY_TOPOLOGY_UNRESOLVED')
        simple.append(simple[0]); loops.append(simple)
    return loops,count


def extract_seeded_contours(tile, seed, options, policy, deadline):
    """Seed is tile-pixel (x,y); output rings are mapped through tile_to_source."""
    pixels=gray_pixels(tile,policy,deadline)
    if seed is None: raise DocumentError('SEED_REQUIRED')
    if len(seed)!=2 or not all(finite(v) for v in seed): raise DocumentError('INVALID_SEED')
    x,y=(math.floor(v) for v in seed)
    if not (0<=x<tile.width and 0<=y<tile.height): raise DocumentError('INVALID_SEED')
    transform=options.get('tile_to_source',IDENTITY)
    # Raster native scale can differ from composite tile sampling (PDF).
    native=options.get('native_to_source',transform)
    unit=minimum_scale(native)
    simplification=options.get('simplification_source_units',.25*unit)
    if not finite(simplification) or not 0<=simplification<=.5*unit:
        raise DocumentError('SIMPLIFICATION_LIMIT')
    mode=options.get('threshold_mode','auto')
    if mode=='auto': thresholds=(160,192,208,224)
    elif mode=='manual':
        value=options.get('threshold')
        if type(value) is not int or not 1<=value<=254: raise DocumentError('INVALID_THRESHOLD')
        thresholds=(value,)
    else: raise DocumentError('INVALID_THRESHOLD')
    proposals=[]; issues=[]; seen=set(); failure='SEED_REGION_OPEN'
    used_edges=0; used_contours=0
    for threshold in thresholds:
        deadline.check()
        if pixels[y,x]<threshold:
            failure='SEED_ON_STROKE'; issues.append(f'{failure}:{threshold}'); continue
        labels,_=ndimage.label(pixels>=threshold)
        deadline.check(); region=labels==labels[y,x]; del labels
        if region[0,:].any() or region[-1,:].any() or region[:,0].any() or region[:,-1].any():
            failure='SEED_REGION_OPEN'; issues.append(f'{failure}:{threshold}'); continue
        signature=hashlib.sha256(np.packbits(region).tobytes()).digest()
        if signature in seen: continue
        seen.add(signature)
        loops,edge_count=_boundary_loops(region,policy,deadline,used_edges,used_contours)
        used_edges+=edge_count; used_contours+=len(loops)
        def area(loop):
            return sum(a[0]*b[1]-b[0]*a[1] for a,b in zip(loop,loop[1:]))/2
        outer=[loop for loop in loops if area(loop)>0]
        if len(outer)!=1: raise DocumentError('BOUNDARY_TOPOLOGY_UNRESOLVED')
        loops=outer+[loop for loop in loops if area(loop)<0]
        border=outer[0]
        if options.get('whole_page',False) and (
            max(p[0] for p in border)-min(p[0] for p in border)>.8*tile.width and
            max(p[1] for p in border)-min(p[1] for p in border)>.8*tile.height):
            failure='WORK_AREA_AMBIGUOUS'; issues.append(f'{failure}:{threshold}'); continue
        ident=f'threshold-{threshold}'
        rings=[{'id':f'{ident}-ring-{i}','points':points(transform,loop),
                'closed':True,'role':'unresolved','origin':'raster_trace',
                'reasons':['OUTER_ROLE_SUGGESTED' if i==0 else 'HOLE_ROLE_SUGGESTED',
                           'OPERATOR_REVIEW_REQUIRED','PIXEL_CELL_BOUNDARY',
                           'LINE_THICKNESS_UNRESOLVED']} for i,loop in enumerate(loops)]
        proposals.append({'id':ident,'threshold_used':threshold,'rings':rings,
            'reasons':['SEEDED_MATERIAL_REGION','NO_GAP_REPAIR','NO_APPROXIMATE_SIMPLIFICATION',
                       'RASTER_SAMPLING_AND_STROKE_WIDTH_REQUIRE_REVIEW']})
    deadline.check()
    if not proposals: raise DocumentError(failure)
    return {'contour_proposals':proposals,'issues':issues,'_boundary_edge_count':used_edges}
