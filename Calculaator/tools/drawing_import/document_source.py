"""Immutable local source snapshots and native-coordinate document inspection."""
from contextlib import contextmanager
import hashlib, io, math
from pathlib import Path
from document_pdf import PdfFile, PasswordRequired, InvalidPdf
from PIL import Image, ImageOps
from document_contracts import (DocumentError, ResourcePolicy, Deadline, validate_request,
    check_count, check_pixels, artifact_name, write_image)
from document_coordinates import IDENTITY, then, points, rect_points, page_coordinates

def wire_rect(rect): return dict(zip(('x0','y0','x1','y1'),rect))

def source_bytes(req,policy,deadline):
    deadline.check(); path=Path(req['input_path'])
    if not path.is_file(): raise DocumentError('INPUT_NOT_FOUND')
    check_count(path.stat().st_size,policy.input_bytes,'INPUT_BYTE_LIMIT')
    # A bounded snapshot prevents a source swap between hashing and decoding.
    with path.open('rb') as stream: data=stream.read(policy.input_bytes+1)
    check_count(len(data),policy.input_bytes,'INPUT_BYTE_LIMIT'); deadline.check()
    digest=hashlib.sha256(data).hexdigest()
    if req.get('source_sha256') is not None and req['source_sha256']!=digest: raise DocumentError('SOURCE_CHANGED')
    return data,digest

@contextmanager
def open_source(req,policy,deadline):
    validate_request(req); data,digest=source_bytes(req,policy,deadline)
    try:
        if data.lstrip().startswith(b'%PDF-'):
            try: document=PdfFile(data)
            except PasswordRequired as exc: raise DocumentError('PASSWORD_REQUIRED') from exc
            try:
                if req['page_number']>len(document): raise DocumentError('PAGE_OUT_OF_RANGE')
                yield 'pdf',document.page(req['page_number']-1),len(document),digest
            finally: document.close()
        else:
            with Image.open(io.BytesIO(data)) as image:
                if req['page_number']!=1: raise DocumentError('PAGE_OUT_OF_RANGE')
                check_pixels(image.width,image.height,policy,'source')
                if getattr(image,'n_frames',1)!=1: raise DocumentError('MULTIFRAME_IMAGE_UNSUPPORTED')
                yield 'image',image,1,digest
    except DocumentError: raise
    except Image.DecompressionBombError as exc: raise DocumentError('SOURCE_PIXEL_LIMIT') from exc
    except (OSError,ValueError,RuntimeError,InvalidPdf) as exc: raise DocumentError('INVALID_SOURCE') from exc

def image_orientation(image):
    w,h=image.size; orientation=image.getexif().get(274,1)
    matrices={1:[1,0,0,1,0,0],2:[-1,0,0,1,w,0],3:[-1,0,0,-1,w,h],4:[1,0,0,-1,0,h],5:[0,1,1,0,0,0],6:[0,1,-1,0,h,0],7:[0,-1,-1,0,h,w],8:[0,-1,1,0,0,w]}
    return matrices.get(orientation,IDENTITY),((h,w) if orientation in (5,6,7,8) else (w,h))

def pdf_metadata(page,policy,deadline):
    # document_pdf returns unrotated, crop-local coordinates that include
    # /UserUnit; page.width/height are that space's size before /Rotate.
    width,height=page.width,page.height
    if not all(math.isfinite(v) for v in (width,height)) or width<=0 or height<=0:
        raise DocumentError('INVALID_PAGE')
    rotation,bounds=page_coordinates((0,0,width,height),page.rotation)
    placements=[]; spans=[]; references=[]; issues=[]
    # Placements only: image pixel samples are not decoded.
    images=page.images()
    check_count(len(images),policy.image_references,'IMAGE_REFERENCE_LIMIT')
    total_pixels=0
    for index,image in enumerate(images):
        deadline.check(); w,h=image['width'],image['height']; total_pixels+=w*h
        check_count(total_pixels,policy.source_pixels,'SOURCE_PIXEL_LIMIT')
        matrix=then(then([1/w,0,0,1/h,0,0],list(image['transform'])),rotation)
        ident=f'raster-{index}'
        placements.append({'id':ident,'image_path':None,'native_width':w,'native_height':h,'native_to_source':matrix,'clip_polygon':[]})
        issues.append(f'PDF_CLIP_REQUIRES_COMPOSITE:{ident}')
    for line in page.text_lines():
        for span in line['spans']:
            deadline.check(); check_count(len(spans)+1,policy.text_spans,'TEXT_SPAN_LIMIT')
            spans.append({'id':f'text-{len(spans)}','original_text':span['text'],'quad':points(rotation,span['quad']),'origin':'pdf_text','confidence':None,'verification':None})
    # Preserve linear references only; these are not confirmed cutting geometry.
    # Curve classification/flattening belongs to Task 3 and remains explicit below.
    count=0
    for drawing in page.drawings():
        for item in drawing:
            deadline.check(); kind=item[0]; raw=list(item[1:])
            if kind=='qu': raw.append(raw[0])
            count+=len(raw)-1 if kind!='c' else 1; check_count(count,policy.vector_segments,'VECTOR_SEGMENT_LIMIT')
            if kind=='c':
                issues.append('PDF_CURVE_REFERENCE_REQUIRES_ANALYSIS'); continue
            references.append({'id':f'vector-{len(references)}','kind':'stroke','points':points(rotation,raw),'origin':'pdf_vector'})
    return bounds,placements,spans,references,issues

def rgba_on_white(image):
    rgba=image.convert('RGBA'); background=Image.new('RGBA',rgba.size,'white'); background.alpha_composite(rgba)
    return background.convert('L')

def inspect_document(req,output,policy=ResourcePolicy(),deadline=None):
    deadline=deadline or Deadline.after(policy.inspect_seconds)
    with open_source(req,policy,deadline) as (kind,source,count,digest):
        if kind=='pdf':
            bounds,placements,spans,references,issues=pdf_metadata(source,policy,deadline)
            width,height=bounds[2:]; scale=min(1,policy.preview_side/max(width,height))
            # Preflight the integer pixel rectangle that the renderer allocates,
            # not the raw PDF CropBox.
            left,top,right,bottom=source.pixel_rect(scale)
            planned=(right-left,bottom-top)
            if min(planned)<=0 or max(planned)>policy.preview_side:
                raise DocumentError('PREVIEW_PIXEL_LIMIT')
            check_count(planned[0]*planned[1],policy.preview_side**2,'PREVIEW_PIXEL_LIMIT')
            deadline.check(); preview,left,top=source.render(scale)
            if min(preview.size)<=0 or max(preview.size)>policy.preview_side:
                raise DocumentError('PREVIEW_PIXEL_LIMIT')
            transform=[1/scale,0,0,1/scale,left/scale,top/scale]
        else:
            native, (width,height)=image_orientation(source); bounds=[0,0,width,height]
            placements=[{'id':'raster-0','image_path':None,'native_width':source.width,'native_height':source.height,'native_to_source':native,'clip_polygon':points(IDENTITY,rect_points(bounds))}]
            spans=[];references=[];issues=[]
            preview=ImageOps.exif_transpose(source); preview.thumbnail((policy.preview_side,policy.preview_side),Image.Resampling.LANCZOS)
            if preview.mode=='CMYK': preview=preview.convert('RGB')
            transform=[width/preview.width,0,0,height/preview.height,0,0]
        deadline.check(); relative=write_image(preview,output,artifact_name(dict(req,source_sha256=digest),'preview'),req['input_path'])
        from document_contours import propose_detail_regions
        proposals=propose_detail_regions(preview,transform,policy,deadline)
        return {'id':f'{req["source_id"]}:page:{req["page_number"]}','source_id':req['source_id'],'source_sha256':digest,'page_number':req['page_number'],'page_count':count,'bounds':wire_rect(bounds),'source_unit':'pdf_point' if kind=='pdf' else 'image_pixel','preview_path':relative,'preview_to_source':transform,'raster_placements':placements,'text_spans':spans,'reference_primitives':references,'view_proposals':proposals,'issues':issues}
