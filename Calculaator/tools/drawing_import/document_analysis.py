"""Full-resolution ROI tiles, seeded proposals, and unconfirmed source evidence."""
import math
from dataclasses import replace
from PIL import Image, ImageOps
from document_contracts import (ResourcePolicy, Deadline, DocumentError, rectangle,
    check_pixels, check_count, correlation, artifact_name, artifact_path, write_image)
from document_coordinates import inverse, minimum_scale, map_point, rect_points
from document_source import open_source, pdf_metadata, image_orientation, rgba_on_white
from document_contours import extract_seeded_contours
from document_measurements import extract_reference_primitives, verify_pdf_references

def build_analysis_tile(req,output,policy=ResourcePolicy(),deadline=None):
    deadline=deadline or Deadline.after(policy.analyze_seconds)
    with open_source(req,policy,deadline) as (kind,source,_,digest):
        area=rectangle(req['work_area']); x0,y0,x1,y1=area
        if kind=='pdf':
            bounds,placements,_,_,_=pdf_metadata(source,policy,deadline)
        else:
            _,(width,height)=image_orientation(source); bounds=[0,0,width,height]; placements=[]
        if x0<bounds[0] or y0<bounds[1] or x1>bounds[2] or y1>bounds[3]: raise DocumentError('INVALID_ROI')
        seed=req.get('seed_point')
        if seed is not None and not (x0<=seed['x']<=x1 and y0<=seed['y']<=y1): raise DocumentError('INVALID_ROI')
        if kind=='pdf':
            density=300/72
            for placement in placements:
                quad=[map_point(placement['native_to_source'],p) for p in rect_points((0,0,placement['native_width'],placement['native_height']))]
                if max(p[0] for p in quad)>x0 and min(p[0] for p in quad)<x1 and max(p[1] for p in quad)>y0 and min(p[1] for p in quad)<y1:
                    density=max(density,1/minimum_scale(placement['native_to_source']))
            # The clip is rounded outward to integer pixel edges.
            left,top,right,bottom=source.pixel_rect(density,area)
            check_pixels(right-left,bottom-top,policy,'roi'); deadline.check()
            image,left,top=source.render(density,clip=area)
            check_pixels(image.width,image.height,policy,'roi'); deadline.check()
            transform=[1/density,0,0,1/density,left/density,top/density]
        else:
            left,top,right,bottom=math.floor(x0),math.floor(y0),math.ceil(x1),math.ceil(y1)
            check_pixels(right-left,bottom-top,policy,'roi'); deadline.check()
            # Native pixels are cropped before any colour conversion; no reduction.
            oriented=ImageOps.exif_transpose(source)
            image=rgba_on_white(oriented.crop((left,top,right,bottom)))
            transform=[1,0,0,1,left,top]
        deadline.check(); relative=write_image(image,output,artifact_name(req,'tile'),req['input_path'])
        return {**correlation(req),'image_path':relative,'native_width':image.width,'native_height':image.height,'tile_to_source':transform,'source_to_tile':inverse(transform)}

def analyze_document(req,output,policy=ResourcePolicy(),deadline=None):
    deadline=deadline or Deadline.after(policy.analyze_seconds)
    tile=build_analysis_tile(req,output,policy,deadline)
    if req['threshold_mode']=='manual' and not 1<=req['threshold']<=254:
        raise DocumentError('INVALID_THRESHOLD')
    with open_source(req,policy,deadline) as (kind,source,_,_):
        if kind=='pdf':
            bounds,placements,spans,references,issues=pdf_metadata(source,policy,deadline)
            # Raw PDF strokes may be clipped/hidden. No numeric raster floor or
            # automatic membership is fabricated from an unknown clip polygon.
            for ref in references:
                ref.update(start_uncertainty_px=None,end_uncertainty_px=None,raster_placement_id=None)
            # Conservative source-unit cap over all potentially relevant raster
            # placements; this does not assert that any particular one is visible.
            scales=[minimum_scale(p['native_to_source']) for p in placements]
            native_scale=min(scales) if scales else minimum_scale(tile['tile_to_source'])
            context={}
        else:
            native,(width,height)=image_orientation(source)
            bounds=[0,0,width,height]; spans=[]; references=[]; issues=[]
            native_scale=minimum_scale(native)
            context={'native_to_source':native,'raster_placement_id':'raster-0'}
    options={k:req[k] for k in ('threshold_mode','threshold','simplification_source_units')}
    options.update(tile_to_source=tile['tile_to_source'],native_to_source=[native_scale,0,0,native_scale,0,0],
                   whole_page=rectangle(req['work_area'])==bounds)
    seed=req.get('seed_point')
    if seed is not None: seed=map_point(tile['source_to_tile'],(seed['x'],seed['y']))
    with Image.open(artifact_path(output,tile['image_path'])) as image:
        if kind=='pdf':
            references=verify_pdf_references(references,image,tile['tile_to_source'],policy,deadline)
            if any(not r['visibility_verified'] for r in references):
                issues.append('PDF_VECTOR_VISIBILITY_UNVERIFIED')
        extracted={'contour_proposals':[],'issues':[]}
        if req['mode']=='trace':
            try: extracted=extract_seeded_contours(image,seed,options,policy,deadline)
            except DocumentError as exc:
                if exc.code not in {'SEED_REQUIRED','INVALID_SEED','SEED_ON_STROKE','SEED_REGION_OPEN','WORK_AREA_AMBIGUOUS','BOUNDARY_TOPOLOGY_UNRESOLVED'}:
                    raise
                issues.append(exc.code)
        consumed=extracted.get('_boundary_edge_count',0)+sum(max(0,len(r['points'])-1) for r in references)
        check_count(consumed,policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
        reference_policy=replace(policy,vector_segments=policy.vector_segments-consumed)
        raster=extract_reference_primitives({'image':image,**context},tile['tile_to_source'],reference_policy,deadline)
        check_count(consumed+sum(max(0,len(r['points'])-1) for r in raster),policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
        references+=raster
    issues+=extracted['issues']
    if references: issues.append('REFERENCE_CANDIDATES_UNCONFIRMED')
    deadline.check()
    return {**correlation(req),'tile':tile,'contour_proposals':extracted['contour_proposals'],
        'text_spans':spans,'reference_primitives':references,'issues':issues,'approximation_origin':'raster_trace'}
