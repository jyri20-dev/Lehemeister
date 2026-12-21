"""Double precision source coordinates; PDF API coordinates are crop-local already."""
import math

IDENTITY = [1., 0., 0., 1., 0., 0.]

def checked(matrix):
    if len(matrix) != 6 or not all(math.isfinite(v) for v in matrix):
        raise ValueError('INVALID_TRANSFORM')
    a,b,c,d,_,_=matrix
    scale=max(abs(a),abs(b),abs(c),abs(d))
    if scale == 0 or abs((a/scale)*(d/scale)-(b/scale)*(c/scale)) <= 1e-12:
        raise ValueError('INVALID_TRANSFORM')
    return list(matrix)

def map_point(matrix, point):
    a,b,c,d,e,f=checked(matrix); x,y=point
    result=(a*x+c*y+e,b*x+d*y+f)
    if not all(math.isfinite(v) for v in result): raise ValueError('INVALID_TRANSFORM')
    return result

def then(first, second):
    a,b,c,d,e,f=checked(first); g,h,i,j,k,l=checked(second)
    return checked([g*a+i*b,h*a+j*b,g*c+i*d,h*c+j*d,g*e+i*f+k,h*e+j*f+l])

def inverse(matrix):
    a,b,c,d,e,f=checked(matrix)
    scale=max(abs(a),abs(b),abs(c),abs(d)); aa,bb,cc,dd=(v/scale for v in (a,b,c,d))
    det=aa*dd-bb*cc
    ia,ib,ic,id=(dd/det/scale,-bb/det/scale,-cc/det/scale,aa/det/scale)
    return checked([ia,ib,ic,id,-ia*e-ic*f,-ib*e-id*f])

def minimum_scale(matrix):
    a,b,c,d,_,_=checked(matrix)
    scale=max(abs(a),abs(b),abs(c),abs(d)); a,b,c,d=(v/scale for v in (a,b,c,d))
    largest=math.sqrt(((a*a+b*b+c*c+d*d)+math.hypot(a*a+b*b-c*c-d*d,2*(a*c+b*d)))/2)
    return abs(a*d-b*c)/largest*scale

def page_coordinates(crop_box, rotation):
    x0,y0,x1,y1=crop_box; w,h=x1-x0,y1-y0
    if not all(math.isfinite(v) for v in crop_box) or w<=0 or h<=0 or rotation not in (0,90,180,270):
        raise ValueError('INVALID_PAGE')
    matrix={0:[1,0,0,1,0,0],90:[0,1,-1,0,h,0],180:[-1,0,0,-1,w,h],270:[0,-1,1,0,0,w]}[rotation]
    return matrix,[0,0,*( (h,w) if rotation in (90,270) else (w,h))]

def points(matrix, values):
    return [{'x':x,'y':y} for x,y in (map_point(matrix,p) for p in values)]

def rect_points(rect):
    x0,y0,x1,y1=rect
    return [(x0,y0),(x1,y0),(x1,y1),(x0,y1)]
