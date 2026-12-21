"""Strict v2 boundary validation, bounded I/O and controlled work artifacts."""
from dataclasses import dataclass
import hashlib, json, math, os, re, tempfile, time
from pathlib import Path, PureWindowsPath

class DocumentError(ValueError):
    def __init__(self, code, message=None):
        self.code=code
        super().__init__(code if message is None else f'{code}: {message}')

@dataclass(frozen=True)
class ResourcePolicy:
    input_bytes: int = 256 * 1024 * 1024
    source_pixels: int = 67108864
    roi_pixels: int = 16777216
    roi_side: int = 16384
    preview_side: int = 2048
    image_references: int = 256
    text_spans: int = 10000
    vector_segments: int = 150000
    contours: int = 2000
    json_bytes: int = 16 * 1024 * 1024
    inspect_seconds: float = 20
    analyze_seconds: float = 75

@dataclass(frozen=True)
class Deadline:
    expires: float
    cancelled: object = None

    @classmethod
    def after(cls, seconds, cancelled=None):
        return cls(time.monotonic()+seconds,cancelled)

    def check(self):
        if self.cancelled is not None and self.cancelled(): raise DocumentError('CANCELLED')
        if time.monotonic() >= self.expires: raise DocumentError('DEADLINE_EXCEEDED')

def check_count(count, limit, code):
    if count>limit: raise DocumentError(code)

def check_pixels(width,height,policy,kind):
    if width<=0 or height<=0: raise DocumentError('INVALID_IMAGE')
    if kind=='roi':
        if max(width,height)>policy.roi_side: raise DocumentError('ROI_PIXEL_LIMIT')
        check_count(width*height,policy.roi_pixels,'ROI_PIXEL_LIMIT')
    else: check_count(width*height,policy.source_pixels,'SOURCE_PIXEL_LIMIT')

def finite(value):
    try: return type(value) in (int,float) and math.isfinite(value)
    except OverflowError: return False

def rectangle(value):
    if not isinstance(value,dict) or set(value)!= {'x0','y0','x1','y1'}: raise DocumentError('INVALID_ROI')
    result=[value[k] for k in ('x0','y0','x1','y1')]
    if not all(finite(v) for v in result) or result[2]<=result[0] or result[3]<=result[1]: raise DocumentError('INVALID_ROI')
    return result

def validate_request(req):
    if not isinstance(req,dict): raise DocumentError('INVALID_REQUEST')
    if type(req.get('version')) is not int or req['version']!=2: raise DocumentError('PROTOCOL_VERSION')
    if req.get('operation') not in ('document.inspect','document.analyze'): raise DocumentError('UNKNOWN_OPERATION')
    for field in ('request_id','source_id','input_path'):
        if not isinstance(req.get(field),str) or not req[field].strip() or '\x00' in req[field]: raise DocumentError('INVALID_REQUEST')
    if type(req.get('page_number')) is not int or req['page_number']<1: raise DocumentError('INVALID_REQUEST')
    if req['operation']=='document.analyze':
        if not isinstance(req.get('part_id'),str) or not req['part_id'].strip(): raise DocumentError('INVALID_REQUEST')
        if type(req.get('revision')) is not int or not 0<=req['revision']<=9223372036854775807: raise DocumentError('INVALID_REQUEST')
        if not isinstance(req.get('source_sha256'),str) or re.fullmatch('[0-9a-f]{64}',req['source_sha256']) is None: raise DocumentError('INVALID_REQUEST')
        rectangle(req.get('work_area'))
        if req.get('mode') not in ('trace','manual') or req.get('threshold_mode') not in ('auto','manual'): raise DocumentError('INVALID_REQUEST')
        threshold=req.get('threshold')
        if threshold is not None and (type(threshold) is not int or not 0<=threshold<=255): raise DocumentError('INVALID_REQUEST')
        if req['threshold_mode']=='manual' and threshold is None: raise DocumentError('INVALID_REQUEST')
        if not finite(req.get('simplification_source_units')) or req['simplification_source_units']<0: raise DocumentError('INVALID_REQUEST')
        seed=req.get('seed_point')
        if seed is not None and (not isinstance(seed,dict) or set(seed)!= {'x','y'} or not all(finite(v) for v in seed.values())): raise DocumentError('INVALID_REQUEST')
    return req

def correlation(req):
    return {key:req.get(key) for key in ('request_id','source_id','part_id','revision','source_sha256')}

def error_response(req,exc):
    req=req if isinstance(req,dict) else {}
    safe={key:value if isinstance(value,str) else None for key,value in correlation(req).items() if key!='revision'}
    revision=req.get('revision')
    safe['revision']=revision if type(revision) is int and 0<=revision<=9223372036854775807 else None
    operation=req.get('operation')
    return {'version':2,'operation':operation if isinstance(operation,str) else None,'ok':False,**safe,'error':{'code':exc.code,'message':str(exc)}}

def artifact_path(output,relative):
    path=Path(relative); windows=PureWindowsPath(relative)
    if not relative or path.is_absolute() or windows.is_absolute() or windows.drive or '..' in path.parts or '..' in windows.parts or ':' in relative:
        raise DocumentError('ARTIFACT_PATH')
    root=Path(output).resolve(); target=(root/path).resolve()
    if not target.is_relative_to(root) or target==root: raise DocumentError('ARTIFACT_PATH')
    return target

def artifact_name(req,kind):
    # Opaque request IDs are never interpreted as filesystem components.
    key=json.dumps([req.get(k) for k in ('request_id','source_id','part_id','revision','source_sha256')],ensure_ascii=True)
    return f'artifacts/{hashlib.sha256(key.encode()).hexdigest()[:24]}-{kind}.png'

def write_image(image,output,relative,source_path=None):
    target=artifact_path(output,relative)
    if source_path is not None and target == Path(source_path).resolve():
        raise DocumentError('ARTIFACT_SOURCE_COLLISION')
    target.parent.mkdir(parents=True,exist_ok=True)
    fd,temp=tempfile.mkstemp(prefix='.',suffix='.tmp',dir=target.parent); os.close(fd)
    try:
        image.save(temp,format='PNG'); os.replace(temp,target)
    finally:
        if os.path.exists(temp): os.unlink(temp)
    return relative

def json_bytes(value,policy):
    try: data=json.dumps(value,ensure_ascii=False,allow_nan=False,separators=(',',':')).encode('utf-8')
    except (ValueError,TypeError,OverflowError) as exc: raise DocumentError('INVALID_JSON') from exc
    check_count(len(data),policy.json_bytes,'JSON_BYTE_LIMIT'); return data

def atomic_response(path,value,policy=ResourcePolicy()):
    data=json_bytes(value,policy); path=Path(path); path.parent.mkdir(parents=True,exist_ok=True)
    fd,temp=tempfile.mkstemp(prefix='.',suffix='.tmp',dir=path.parent)
    try:
        with os.fdopen(fd,'wb') as stream: stream.write(data); stream.flush(); os.fsync(stream.fileno())
        os.replace(temp,path)
    finally:
        if os.path.exists(temp): os.unlink(temp)

def read_request(path,policy=ResourcePolicy()):
    check_count(Path(path).stat().st_size,policy.json_bytes,'JSON_BYTE_LIMIT')
    with open(path,'rb') as stream:data=stream.read(policy.json_bytes+1)
    check_count(len(data),policy.json_bytes,'JSON_BYTE_LIMIT')
    def invalid(value): raise ValueError('nonfinite JSON')
    def real(value):
        number=float(value)
        if not math.isfinite(number): raise ValueError('nonfinite JSON')
        return number
    def unique(pairs):
        result={}
        for key,value in pairs:
            if key in result: raise ValueError('duplicate JSON key')
            result[key]=value
        return result
    try: return json.loads(data.decode('utf-8-sig'),parse_constant=invalid,parse_float=real,object_pairs_hook=unique)
    except (ValueError,UnicodeError,RecursionError) as exc: raise DocumentError('INVALID_JSON') from exc
