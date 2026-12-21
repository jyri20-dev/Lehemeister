"""Conservative raster reference candidates; never confirmed dimension associations."""
import math
import numpy as np
from scipy import ndimage
from document_contracts import check_count
from document_coordinates import inverse, minimum_scale, points, then, map_point
from document_contours import gray_pixels


def _runs(values):
    changes=np.diff(np.r_[False,values,False].astype(np.int8))
    return zip(np.flatnonzero(changes==1),np.flatnonzero(changes==-1))


def _segments(ink, policy, deadline):
    """Axis-aligned and 45-degree observed runs; no bridging missing pixels."""
    segments=[]; observed=0
    def append(a,b,width):
        nonlocal observed
        observed+=1; check_count(observed,policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
        segments.append((a,b,width))
    # Equal adjacent scan runs form one thick observed stroke.
    for vertical in (False,True):
        matrix=ink.T if vertical else ink
        active={}
        for row in range(matrix.shape[0]+1):
            deadline.check()
            runs=set((int(a),int(b)) for a,b in _runs(matrix[row]) if b-a>=6) if row<matrix.shape[0] else set()
            for run,start in list(active.items()):
                if run in runs: continue
                a,b=run; middle=(start+row)/2
                first=(middle,a+.5) if vertical else (a+.5,middle)
                last=(middle,b-.5) if vertical else (b-.5,middle)
                append(first,last,row-start); del active[run]
            for run in runs:
                if run not in active:
                    check_count(observed+len(active)+1,policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
                    active[run]=row
    # Short diagonal observed runs are arrow-leg candidates, not assumed arrows.
    h,w=ink.shape
    # Taxicab distance is a conservative overestimate of Euclidean half width.
    # Read interior samples so an attached stem does not become arrow-leg width.
    distance=ndimage.distance_transform_cdt(ink,metric='taxicab')
    deadline.check()
    for reflected in (False,True):
        matrix=ink[:,::-1] if reflected else ink
        for offset in range(-h+1,w):
            deadline.check()
            for a,b in _runs(np.diagonal(matrix,offset)):
                length=int(b-a)
                if not 6<=length<=32: continue
                x0=max(offset,0)+int(a); y0=max(-offset,0)+int(a)
                x1=x0+length-1; y1=y0+length-1
                if reflected: x0=w-1-x0; x1=w-1-x1
                samples=np.arange(2,length-2)
                xx=x0+samples*(1 if x1>x0 else -1); yy=y0+samples
                half_width=float(distance[yy,xx].max())-.5
                append((x0+.5,y0+.5),(x1+.5,y1+.5),max(1,2*half_width))
    return segments


def _extension_width(ink, first, last, tip, stem, arms, arm_width, deadline):
    """Conservative width of this extension, excluding the attached junction.

    The stem/arrow junction contains superposed ink from other constituents.
    Measure every cross-section of the independently visible extension instead.
    No independent support means unknown, never a borrowed dimension-stem width.
    The effective width includes displacement of the emitted scan from the
    observed support centre; it therefore also bounds an edge-aligned scan.
    """
    stem_first,stem_last,stem_width=stem
    vertical=first[0]==last[0]
    matrix=ink if vertical else ink.T
    cross=first[0] if vertical else first[1]
    along=1 if vertical else 0
    # Both arrow arms and the full stem band obscure extension ownership here.
    junction_start=min(tip[along]-stem_width/2,*(p[along] for p in arms))
    junction_end=max(tip[along]+stem_width/2,*(p[along] for p in arms))
    first_row=math.floor(min(first[along],last[along]))
    last_row=math.floor(max(first[along],last[along]))
    column=math.floor(cross)
    effective_width=None; junction_profiles=[]
    for row in range(first_row,last_row+1):
        deadline.check()
        left=column
        while left>0 and matrix[row,left-1]: left-=1
        right=column+1
        while right<matrix.shape[1] and matrix[row,right]: right+=1
        if junction_start<=row+.5<=junction_end:
            junction_profiles.append((row,left,right)); continue
        # Distance to the more distant support edge equals half-width plus
        # scan-to-centre displacement. Retain the maximum over the full body.
        width=2*max(cross-left,right-cross)
        effective_width=max(effective_width or 0,width)
    if effective_width is None: return None
    # Do not simply ignore a local widening inside the junction. Any support
    # beyond the measured extension band must be attributable to the observed
    # stem/arms, otherwise its independent width is unavailable.
    branches=[(stem_first,stem_last,stem_width),*((tip,arm,arm_width) for arm in arms)]
    def supported(point,branch):
        a,b,width=branch
        dx,dy=b[0]-a[0],b[1]-a[1]
        if dx==0:
            # _segments groups identical adjacent axial scan runs. Their
            # pixel centres, not a possible antialiased footprint, are known.
            return min(a[1],b[1])<=point[1]<=max(a[1],b[1]) and abs(point[0]-a[0])<=(width-1)/2
        if dy==0:
            return min(a[0],b[0])<=point[0]<=max(a[0],b[0]) and abs(point[1]-a[1])<=(width-1)/2
        # Diagonal extraction observed only this exact 45-degree pixel run.
        # Its thickness/error estimate cannot prove ownership of neighbouring
        # pixels. Such excess support must leave extension uncertainty unknown.
        px,py=point[0]-a[0],point[1]-a[1]
        return px*dy==py*dx and 0<=px*dx+py*dy<=dx*dx+dy*dy
    for row,left,right in junction_profiles:
        deadline.check()
        for col in range(left,right):
            if abs(col+.5-cross)<=effective_width/2: continue
            point=(col+.5,row+.5) if vertical else (row+.5,col+.5)
            if not any(supported(point,branch) for branch in branches): return None
    return effective_width


def extract_reference_primitives(tile, transform, policy, deadline):
    """tile={'image':PIL.Image, optional native_to_source/raster_placement_id}.

    Unknown PDF visibility/placement deliberately leaves both uncertainties null.
    Supported automatic shape suggestions are orthogonal lines and 45-degree
    arrow legs. Other geometry remains available for manual measurement in tile.
    """
    pixels=gray_pixels(tile['image'],policy,deadline)
    ink=pixels<192
    segments=_segments(ink,policy,deadline)
    native=tile.get('native_to_source'); placement=tile.get('raster_placement_id')
    multiplier=None
    if native is not None and placement is not None:
        tile_to_native=then(transform,inverse(native))
        multiplier=1/minimum_scale(inverse(tile_to_native))
    result=[]; output_edges=0
    def primitive(kind,a,b,width,extra=(),axis=None):
        nonlocal output_edges
        output_edges+=1+len(extra)
        check_count(output_edges,policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
        # Pixel-cell projection along the measured axis plus half observed
        # stroke width. A clean one-pixel axial stroke is 1px; thicker or oblique
        # strokes are larger. This is endpoint *span* uncertainty, not a radial
        # localization confidence circle.
        dx,dy=axis or (b[0]-a[0],b[1]-a[1])
        sampling=(abs(dx)+abs(dy))/(2*math.hypot(dx,dy))
        uncertainty=(sampling+width/2)*multiplier if multiplier is not None and width is not None else None
        result.append({'id':f'raster-reference-{len(result)}','kind':kind,
            'points':points(transform,[a,b,*extra]),'origin':'raster_trace',
            'start_uncertainty_px':uncertainty,'end_uncertainty_px':uncertainty,
            'raster_placement_id':placement if multiplier is not None else None,
            'visibility_verified':True})
    for a,b,width in segments:
        deadline.check(); primitive('stroke',a,b,width)
    # Spatial endpoint index keeps classification bounded; no quadratic all-pairs.
    endpoint_legs={}
    for a,b,width in segments:
        if abs(a[0]-b[0])<5 or abs(a[1]-b[1])<5: continue
        endpoint_legs.setdefault(a,[]).append((b,width))
        endpoint_legs.setdefault(b,[]).append((a,width))
    tips={}
    for tip,legs in endpoint_legs.items():
        deadline.check()
        if len(legs)!=2: continue
        (a,wa),(b,wb)=legs
        va=(a[0]-tip[0],a[1]-tip[1]); vb=(b[0]-tip[0],b[1]-tip[1])
        if va[0]*vb[0]+va[1]*vb[1]!=0: continue
        # The arms must point in the same horizontal or vertical half-plane.
        if not (va[0]*vb[0]>0 or va[1]*vb[1]>0): continue
        tips[tip]=(a,b,max(wa,wb))
    for a,b,width in segments:
        deadline.check()
        if a not in tips or b not in tips or math.dist(a,b)<20: continue
        if a[0]!=b[0] and a[1]!=b[1]: continue
        for tip in (a,b):
            leg_a,leg_b,leg_width=tips[tip]
            primitive('arrow_tip',tip,leg_a,max(width,leg_width),(leg_b,),(b[0]-a[0],b[1]-a[1]))
        # Only suggest extension lines when a two-tip candidate exists.
        for tip in (a,b):
            tx,ty=tip
            leg_a,leg_b,leg_width=tips[tip]
            if a[1]==b[1]:
                start=ty
                while start>=.5 and ink[int(start-.5),int(tx-.5)]: start-=1
                end=ty
                while end<ink.shape[0]-.5 and ink[int(end+.5),int(tx-.5)]: end+=1
                if end-start>=6:
                    first,last=(tx,start+1),(tx,end)
                    extension_width=_extension_width(ink,first,last,tip,(a,b,width),(leg_a,leg_b),leg_width,deadline)
                    primitive('extension',first,last,extension_width)
            else:
                start=tx
                while start>=.5 and ink[int(ty-.5),int(start-.5)]: start-=1
                end=tx
                while end<ink.shape[1]-.5 and ink[int(ty-.5),int(end+.5)]: end+=1
                if end-start>=6:
                    first,last=(start+1,ty),(end,ty)
                    extension_width=_extension_width(ink,first,last,tip,(a,b,width),(leg_a,leg_b),leg_width,deadline)
                    primitive('extension',first,last,extension_width)
    deadline.check()
    return result


def verify_pdf_references(references, image, transform, policy, deadline):
    """Retain native PDF coordinates; prove observed straight paths in composite.

    Unverified raw segments are retained with false eligibility. No curve is
    flattened into an invented control polygon. Every sample must be dark in
    its own composite pixel; no nearest-black snapping or morphology is used.
    """
    pixels=gray_pixels(image,policy,deadline)
    to_tile=inverse(transform); result=[]; verified=[]; edge_count=0
    for reference in references:
        for index,(first,last) in enumerate(zip(reference['points'],reference['points'][1:])):
            deadline.check(); edge_count+=1
            check_count(edge_count,policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
            a=(first['x'],first['y']); b=(last['x'],last['y'])
            ta=map_point(to_tile,a); tb=map_point(to_tile,b)
            # Bound sample allocation independently from an out-of-ROI path.
            visible=all(0<=x<pixels.shape[1] and 0<=y<pixels.shape[0] for x,y in (ta,tb))
            if visible:
                length=math.dist(ta,tb); steps=max(1,math.ceil(length*2))
                for start in range(0,steps+1,1024):
                    deadline.check()
                    fraction=np.arange(start,min(start+1024,steps+1))/steps
                    xs=np.floor(ta[0]+fraction*(tb[0]-ta[0])).astype(int)
                    ys=np.floor(ta[1]+fraction*(tb[1]-ta[1])).astype(int)
                    if not np.all(pixels[ys,xs]<192): visible=False; break
            value={**reference,'id':f'{reference["id"]}-segment-{index}','points':[first,last],
                'kind':'stroke','start_uncertainty_px':None,'end_uncertainty_px':None,
                'raster_placement_id':None,'visibility_verified':visible}
            result.append(value)
            if visible and a!=b: verified.append((a,b,value))
    # Exact native endpoint incidence, rather than a text-proximity association.
    legs={}
    horizontal={}; vertical={}
    for a,b,value in verified:
        if a[1]==b[1]: horizontal.setdefault(a[1],[]).append((a,b,value))
        elif a[0]==b[0]: vertical.setdefault(a[0],[]).append((a,b,value))
        else:
            legs.setdefault(a,[]).append((b,value))
            legs.setdefault(b,[]).append((a,value))
    tips={}
    for tip,arms in legs.items():
        deadline.check()
        if len(arms)!=2: continue
        (a,_),(b,_)=arms
        va=(a[0]-tip[0],a[1]-tip[1]); vb=(b[0]-tip[0],b[1]-tip[1])
        dot=va[0]*vb[0]+va[1]*vb[1]
        # Narrow V through right-angle V only; reject opposed straight strokes.
        if dot<0 or not (va[0]*vb[0]>0 or va[1]*vb[1]>0): continue
        tips[tip]=(a,b)
    def add(value,kind,geometry):
        nonlocal edge_count
        edge_count+=len(geometry)-1
        check_count(edge_count,policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
        result.append({**value,'id':f'pdf-reference-{len(result)}','kind':kind,
                       'points':[{'x':x,'y':y} for x,y in geometry]})
    for a,b,value in verified:
        deadline.check()
        if a not in tips or b not in tips: continue
        is_horizontal=a[1]==b[1]; is_vertical=a[0]==b[0]
        if not is_horizontal and not is_vertical: continue
        axis=(b[0]-a[0],b[1]-a[1])
        if any((arm[0]-a[0])*axis[0]+(arm[1]-a[1])*axis[1]<=0 for arm in tips[a]): continue
        if any((arm[0]-b[0])*axis[0]+(arm[1]-b[1])*axis[1]>=0 for arm in tips[b]): continue
        for tip in (a,b):
            add(value,'arrow_tip',[tip,*tips[tip]])
            candidates=vertical.get(tip[0],[]) if is_horizontal else horizontal.get(tip[1],[])
            for first,last,extension in candidates:
                deadline.check()
                index=1 if is_horizontal else 0
                if min(first[index],last[index])<tip[index]<max(first[index],last[index]):
                    add(extension,'extension',[first,last])
    deadline.check()
    return result
