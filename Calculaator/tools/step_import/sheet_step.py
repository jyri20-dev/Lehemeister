"""sheet_step.py - STEP -> sheet-metal classification + laser cut profile of FLAT parts (Calculaator, coming in 2.7.27).

Product version of the 05.10.2026 spike (analyys\\step_sheet_2026-10-05\\spike\\sheet_step.py, 3673 files / 5294 parts run
without an error, flat parts agree with the same-name DXF files in 95.5 % of the cases).

Reads a STEP file with XCAF (OCP = OpenCascade python binding, cadquery-ocp-novtk 8.0.1.0.0), walks the assembly tree
(nested assemblies multiply instance counts) and for every distinct solid decides

    flat      two large opposite planar faces at constant distance t, everything else is side wall / feature
    bent      constant thickness t with cylindrical bend zones (bend count / radii reported, no unfolding)
    not_sheet tube, profile, block, casting, surface model ... (left to future tube work)
    error     the analysis of that solid failed

For FLAT parts it returns the laser cut profile in the part's own plane (outer loop + inner loops with lines and arcs
kept, B-splines approximated with a chord tolerance), thickness, areas, bounding box, cut length, pierce count and the
partial-depth features (countersinks, chamfers/bevels, pockets, engravings, thread-like geometry) as flags.

Attribution: the XCAF reading / name handling / header parsing ideas and the face-pair thickness heuristic follow
Vares_TubeCalc/web_port/step_spike/tubestep.py (read-only reference, small functions re-written here).
Licences: OCCT = LGPL-2.1 + Open CASCADE exception, OCP (cadquery-ocp-novtk) = Apache-2.0.

Through-cut definition: the laser contour is the boundary of the UNION of the cross sections taken near the top, in the
middle and near the bottom of the plate (material present at ANY level). The voids of that union are the real
through-holes, a pocket or engraving is material (not cut through), a countersink / chamfer cut leaves the narrowest
(through) hole, and an outline chamfer leaves the full (widest) outline.  The "material present across the full
thickness" (intersection) reading would turn every blind pocket into a hole, so it is not used.  A pocket that leaves a web
thinner than 8 % of the thickness is the one exception: it is cut through (the customers' drawings do the same) and the part
is warned ("thin web ...").

Viewing side (view_direction): the profile is the view from the face of the plate that points up in the coordinate system of the part
(first non-zero component of z, y, x), never "the larger face": the drawing of an asymmetric plate and the handedness of a left /
right pair do not depend on which face is the bigger one or comes first.  Feature sides ("top" = the viewing side) follow it.
"""
from __future__ import annotations

import contextlib
import math
import os
import re
import shutil
import tempfile
import time
from collections import Counter, defaultdict
from pathlib import Path

import numpy as np

from OCP.STEPCAFControl import STEPCAFControl_Reader
from OCP.TDocStd import TDocStd_Document
from OCP.TCollection import TCollection_ExtendedString, TCollection_AsciiString
from OCP.XCAFDoc import XCAFDoc_DocumentTool, XCAFDoc_ShapeTool
from OCP.TDF import TDF_Label, TDF_Tool
from OCP.collections import (
    Sequence_TDF_Label,
    IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher as ShapeIndex,
    IndexedDataMap_TopoDS_Shape_List_TopoDS_Shape_TopTools_ShapeMapHasher as ShapeAncestors,
)
from OCP.TDataStd import TDataStd_Name
from OCP.IFSelect import IFSelect_RetDone
from OCP.TopAbs import TopAbs_SOLID, TopAbs_FACE, TopAbs_EDGE, TopAbs_VERTEX, TopAbs_REVERSED, TopAbs_WIRE, TopAbs_SHELL
from OCP.TopExp import TopExp, TopExp_Explorer
from OCP.TopoDS import TopoDS
from OCP.BRep import BRep_Tool
from OCP.BRepAdaptor import BRepAdaptor_Surface, BRepAdaptor_Curve
from OCP.BRepTools import BRepTools, BRepTools_WireExplorer
from OCP.BRepGProp import BRepGProp
from OCP.GProp import GProp_GProps
from OCP.GeomAbs import (GeomAbs_Plane, GeomAbs_Cylinder, GeomAbs_Cone, GeomAbs_Sphere, GeomAbs_Torus,
                         GeomAbs_SurfaceOfExtrusion, GeomAbs_SurfaceOfRevolution, GeomAbs_BSplineSurface,
                         GeomAbs_BezierSurface, GeomAbs_Line, GeomAbs_Circle)
from OCP.GCPnts import GCPnts_QuasiUniformDeflection
from OCP.gp import gp_Pln, gp_Pnt, gp_Dir, gp_Trsf, gp_Vec
from OCP.Bnd import Bnd_Box
from OCP.BRepBndLib import BRepBndLib
from OCP.BRepBuilderAPI import BRepBuilderAPI_MakeFace, BRepBuilderAPI_Transform
from OCP.BRepAlgoAPI import BRepAlgoAPI_Common, BRepAlgoAPI_Fuse
from OCP.ShapeUpgrade import ShapeUpgrade_UnifySameDomain

VERSION = "1.0"
EN_DASH = chr(0x2013)          # (en dash) between the file name and the part in the name of an assembly row

DEFAULTS = dict(
    max_thickness=40.0,      # mm; thicker "plates" are treated as blocks
    min_thickness=0.2,
    min_width_over_t=1.5,    # smallest in-plane dimension / thickness for a plate (below: bar / block)
    tol_z=0.01,              # mm; level tolerance for top / bottom / floor planes
    poly_defl=0.01,          # mm; chord tolerance for B-spline / ellipse edges and for the flattened rings
    max_loop_points=30000,   # the calculator's DrawingContours.Validate limit
    max_protrusion_frac=0.05,  # volume outside the plate slab (pads, bosses) as a fraction of the solid
    large_recess_frac=0.2,     # a recess is "large" when its floor is at least this fraction of the plate face ...
    large_recess_min_area=1000.0,   # ... AND at least this many mm2 (a counterbore on a 30 x 20 plate has a third of the face, but is no stepped plate)
)

# ---------------------------------------------------------------------------------------------------------------
# small numpy helpers
# ---------------------------------------------------------------------------------------------------------------


def _v(d):
    return np.array([d.X(), d.Y(), d.Z()], dtype=float)


def _unit(a):
    n = float(np.linalg.norm(a))
    return a / n if n > 0 else a


def poly_area(P):
    """Signed area (CCW positive) of a closed polygon given as an (n,2) array (no repeated first point)."""
    x, y = P[:, 0], P[:, 1]
    return 0.5 * float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1)))


def _r(x, n=4):
    return round(float(x), n)


# ---------------------------------------------------------------------------------------------------------------
# STEP reading, names, assembly tree
# ---------------------------------------------------------------------------------------------------------------

_MEANINGLESS = re.compile(r"^(|none|\d{1,3}|id\d*|part\d*|solid\d*|body\d*|unnamed.*|noname|default|"
                          r"open cascade (step translator|shape model).*|component\d*|nauo\d+|"
                          r"(product|brep|shape|assembly|object|geometry|instance)[\s_-]*\d*)$", re.I)

# Names a CAD system generates (the customers' exports call every part "product-<uuid>-body 1.0.0.0"): no name of a part.
_UUID = re.compile(r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", re.I)
_GENERIC_WORD = re.compile(r"^(product|prod|body|part|solid|shape|brep|component|assembly|object|item|geometry|instance|occurrence|node|nauo|"
                           r"id|v|ver|version|rev)$", re.I)
_COUNTER = re.compile(r"^\d{1,3}$")
_HEX_ID = re.compile(r"^(?=.*\d)(?=.*[a-f])[0-9a-f]{6,}$|^\d{8,}$", re.I)       # a hash or a long number inside a generated name
_LONG_HASH = re.compile(r"^(?=.*\d)(?=.*[a-f])[0-9a-f]{16,}$", re.I)            # a bare hash is a generated name, a bare number is a part number


def _label_name(lab):
    attr = TDataStd_Name()
    if lab.FindAttribute(TDataStd_Name.GetID_s(), attr):
        return attr.Get().ToExtString()
    return None


def _entry(lab):
    s = TCollection_AsciiString()
    TDF_Tool.Entry_s(lab, s)
    return s.ToCString()


def _is_generated(name):
    """True for the id-like names of a CAD system: a GUID (alone or with words and version numbers around it), a "product-<hex id>" /
    "body 3" style name made only of generic words, counters and ids, or a bare long hash.  A part number ("XQ123456", "12345678",
    "PZ1234.56.78.90") has a token that is none of these and stays a name."""
    text = name.strip()
    has_uuid = bool(_UUID.search(text))
    tokens = [t for t in re.split(r"[\s\-_.:;,#/\()\[\]{}<>]+", _UUID.sub(" ", text)) if t]
    words, has_id = 0, False
    for t in tokens:
        if _GENERIC_WORD.match(t):
            words += 1
        elif _COUNTER.match(t):
            continue
        elif _HEX_ID.match(t) and (words or has_uuid or len(tokens) > 1):
            has_id = True
        elif len(tokens) == 1 and _LONG_HASH.match(t):
            has_id = True
        else:
            return False                  # a real word or a part number
    return has_uuid or has_id or words > 0


def is_meaningful(name):
    return bool(name) and not _MEANINGLESS.match(name.strip()) and not _is_generated(name)


@contextlib.contextmanager
def _without_bom(path):
    """The path to read: the file itself, or - when it starts with a UTF-8 byte order mark that OpenCascade does not accept - a copy
    without the mark in a temporary file (removed afterwards)."""
    try:
        with open(path, "rb") as fh:
            has_bom = fh.read(3) == b"\xef\xbb\xbf"
    except OSError:
        has_bom = False                 # a missing / unreadable file: let ReadFile report it
    if not has_bom:
        yield path
        return
    fd, tmp = tempfile.mkstemp(suffix=".step")
    try:
        with os.fdopen(fd, "wb") as out, open(path, "rb") as src:
            src.seek(3)
            shutil.copyfileobj(src, out, 1 << 20)
        yield tmp
    finally:
        try:
            os.remove(tmp)
        except OSError:
            pass


def read_step_asm(path):
    """Read a STEP file into an XCAF document and flatten the assembly tree.

    Returns dict(protos=[{key,name,shape,instances}], read_s, n_free_roots, assembly_nodes, max_depth, occurrences).
    A prototype is a non-assembly label; instances = number of occurrences in the (nested) assembly tree.
    """
    t0 = time.perf_counter()
    doc = TDocStd_Document(TCollection_ExtendedString("XmlOcaf"))
    rd = STEPCAFControl_Reader()
    rd.SetNameMode(True)
    rd.SetColorMode(False)
    rd.SetLayerMode(False)
    with _without_bom(path) as readable:
        st = rd.ReadFile(readable)
    if st != IFSelect_RetDone:
        raise ValueError(f"not a readable STEP file (damaged, truncated or not STEP; {str(st).rsplit('.', 1)[-1]})")
    rd.Transfer(doc)
    read_s = time.perf_counter() - t0
    stool = XCAFDoc_DocumentTool.ShapeTool_s(doc.Main())
    free = Sequence_TDF_Label()
    stool.GetFreeShapes(free)

    protos = {}
    cache = {}
    stats = {"assembly_nodes": 0, "max_depth": 0, "references": 0}

    def occ(lab, depth):
        """Counter(prototype key -> instances) of ONE occurrence of lab (memoised: nested assemblies multiply)."""
        stats["max_depth"] = max(stats["max_depth"], depth)
        if XCAFDoc_ShapeTool.IsReference_s(lab):
            stats["references"] += 1
            ref = TDF_Label()
            XCAFDoc_ShapeTool.GetReferredShape_s(lab, ref)
            return occ(ref, depth)
        key = _entry(lab)
        if key in cache:
            return cache[key]
        if XCAFDoc_ShapeTool.IsAssembly_s(lab):
            stats["assembly_nodes"] += 1
            comps = Sequence_TDF_Label()
            XCAFDoc_ShapeTool.GetComponents_s(lab, comps)
            tot = Counter()
            for i in range(1, comps.Length() + 1):
                tot.update(occ(comps.Value(i), depth + 1))
            cache[key] = tot
            return tot
        protos[key] = {"key": key, "name": _label_name(lab), "shape": XCAFDoc_ShapeTool.GetShape_s(lab)}
        cache[key] = Counter({key: 1})
        return cache[key]

    total = Counter()
    for i in range(1, free.Length() + 1):
        total.update(occ(free.Value(i), 0))
    out = []
    for key, p in protos.items():
        if total.get(key, 0) > 0:
            p = dict(p)
            p["instances"] = total[key]
            out.append(p)
    return dict(protos=out, read_s=read_s, n_free_roots=free.Length(), doc=doc,
                assembly_nodes=stats["assembly_nodes"], max_depth=stats["max_depth"],
                occurrences=sum(p["instances"] for p in out))


def read_header(path):
    raw = Path(path).read_bytes()[:20000].decode("latin-1", "replace")
    raw = re.sub(r"/\*.*?\*/", "", raw, flags=re.S)
    out = {}
    m = re.search(r"FILE_NAME\s*\(\s*'((?:[^']|'')*)'", raw)
    if m:
        out["file_name"] = m.group(1)
    m = re.search(r"FILE_NAME\s*\((?:[^;]*?,){4}\s*'((?:[^']|'')*)'\s*,\s*'((?:[^']|'')*)'", raw, re.S)
    if m:
        out["originating_system"] = m.group(2).strip()
    m = re.search(r"FILE_SCHEMA\s*\(\s*\(\s*'([^']*)'", raw)
    if m:
        out["schema"] = m.group(1)
    return out


# ---------------------------------------------------------------------------------------------------------------
# faces
# ---------------------------------------------------------------------------------------------------------------

class FaceInfo:
    __slots__ = ("i", "face", "st", "area", "n", "o", "ax", "r", "semi", "verts", "adaptor", "zlo", "zhi", "role")

    def __init__(self, i, face, st, area):
        self.i, self.face, self.st, self.area = i, face, st, area
        self.n = self.o = self.ax = None
        self.r = self.semi = 0.0
        self.verts = np.zeros((0, 3))
        self.adaptor = None
        self.zlo = self.zhi = 0.0
        self.role = ""


_ST = {GeomAbs_Plane: "plane", GeomAbs_Cylinder: "cyl", GeomAbs_Cone: "cone", GeomAbs_Sphere: "sphere",
       GeomAbs_Torus: "torus", GeomAbs_SurfaceOfExtrusion: "extr", GeomAbs_SurfaceOfRevolution: "rev",
       GeomAbs_BSplineSurface: "bspl", GeomAbs_BezierSurface: "bspl"}


def face_area(f):
    p = GProp_GProps()
    BRepGProp.SurfaceProperties_s(f, p)
    return p.Mass()


def collect_faces(solid):
    fmap = ShapeIndex()
    TopExp.MapShapes_s(solid, TopAbs_FACE, fmap)
    infos = []
    for i in range(1, fmap.Extent() + 1):
        f = TopoDS.Face(fmap.FindKey(i))
        s = BRepAdaptor_Surface(f, True)
        t = s.GetType()
        fi = FaceInfo(i, f, _ST.get(t, "other"), face_area(f))
        fi.adaptor = s
        if t == GeomAbs_Plane:
            pl = s.Plane()
            n = _v(pl.Axis().Direction())
            fi.n = -n if f.Orientation() == TopAbs_REVERSED else n     # outward normal
            fi.o = _v(pl.Location())
        elif t == GeomAbs_Cylinder:
            cy = s.Cylinder()
            fi.ax, fi.o, fi.r = _unit(_v(cy.Axis().Direction())), _v(cy.Location()), cy.Radius()
        elif t == GeomAbs_Cone:
            co = s.Cone()
            fi.ax, fi.o, fi.r, fi.semi = _unit(_v(co.Axis().Direction())), _v(co.Location()), co.RefRadius(), co.SemiAngle()
        elif t == GeomAbs_SurfaceOfExtrusion:
            fi.ax = _unit(_v(s.Direction()))
        pts = []
        ex = TopExp_Explorer(f, TopAbs_VERTEX)
        while ex.More():
            p = BRep_Tool.Pnt_s(TopoDS.Vertex(ex.Current()))
            pts.append((p.X(), p.Y(), p.Z()))
            ex.Next()
        if pts:
            fi.verts = np.array(pts)
        infos.append(fi)
    return fmap, infos


def solid_volume(solid):
    g = GProp_GProps()
    BRepGProp.VolumeProperties_s(solid, g)
    return abs(g.Mass())


def tight_z_range(solid, a):
    """Exact (AddOptimal) extent of the solid along unit vector a (rotate a onto Z, take the bounding box)."""
    az = np.array([0.0, 0.0, 1.0])
    ax = np.cross(a, az)
    s = float(np.linalg.norm(ax))
    tr = gp_Trsf()
    if s > 1e-12:
        from OCP.gp import gp_Ax1
        tr.SetRotation(gp_Ax1(gp_Pnt(0, 0, 0), gp_Dir(*(ax / s))), math.atan2(s, float(np.dot(a, az))))
    elif np.dot(a, az) < 0:
        from OCP.gp import gp_Ax1
        tr.SetRotation(gp_Ax1(gp_Pnt(0, 0, 0), gp_Dir(1, 0, 0)), math.pi)
    sh = BRepBuilderAPI_Transform(solid, tr, True).Shape()
    b = Bnd_Box()
    BRepBndLib.AddOptimal_s(sh, b, False, False)
    g = b.GetGap()
    return b.CornerMin().Z() + g, b.CornerMax().Z() - g


# ---------------------------------------------------------------------------------------------------------------
# is a surface parallel to the sheet normal a?  (side wall test)
# ---------------------------------------------------------------------------------------------------------------

def _surface_parallel_to(fi, a, tol=1e-3):
    """True when the surface normal is perpendicular to a everywhere (extrusion along a)."""
    st = fi.st
    if st == "plane":
        return abs(float(np.dot(fi.n, a))) < tol
    if st in ("cyl", "extr"):
        return abs(float(np.dot(fi.ax, a))) > 1 - 1e-6
    if st == "cone":
        return False
    if st in ("bspl", "other", "rev"):
        s = fi.adaptor
        try:
            u0, u1, v0, v1 = BRepTools.UVBounds_s(fi.face)
            if not all(math.isfinite(x) for x in (u0, u1, v0, v1)):
                return False
            worst = 0.0
            for uu in np.linspace(u0, u1, 5)[1:-1]:
                for vv in np.linspace(v0, v1, 5)[1:-1]:
                    pnt, du, dv = gp_Pnt(), gp_Vec(), gp_Vec()
                    s.D1(float(uu), float(vv), pnt, du, dv)
                    nn = np.cross(_v(du), _v(dv))
                    ln = np.linalg.norm(nn)
                    if ln < 1e-12:
                        continue
                    worst = max(worst, abs(float(np.dot(nn / ln, a))))
            return worst < 0.02
        except Exception:
            return False
    return False


# ---------------------------------------------------------------------------------------------------------------
# section profile (laser contour) of a flat part
# ---------------------------------------------------------------------------------------------------------------

def _basis(a):
    ref = np.array([1.0, 0, 0]) if abs(a[0]) < 0.9 else np.array([0, 1.0, 0])
    u = _unit(np.cross(ref, a))
    v = np.cross(a, u)            # u x v = a  (right handed seen from +a)
    return u, v


def view_direction(n, tol=1e-6):
    """The side a plate profile is viewed from: of the two plate normals n and -n the one that points UP in the coordinate system of
    the part (the first non-zero component of z, y, x is positive; a component counts as zero up to tol).  It depends on the
    geometry of the part only - never on which of the two faces is the larger one or comes first in the file - so the profile of an
    asymmetric plate is the same drawing every time, and a left / right pair keeps its handedness.  CAD drawings (DXF) are views from
    +z in the model of the part: on 43 of 43 asymmetric customer plates this convention gives the drawing without mirroring."""
    n = np.asarray(n, dtype=float)
    for k in (2, 1, 0):
        if abs(n[k]) > tol:
            return n if n[k] > 0 else -n
    return n


def section_faces(solid, a, z, centre, big):
    org = centre - np.dot(centre, a) * a + a * z
    pln = gp_Pln(gp_Pnt(*org), gp_Dir(*a))
    face = BRepBuilderAPI_MakeFace(pln, -big, big, -big, big).Face()
    com = BRepAlgoAPI_Common(solid, face)
    if not com.IsDone():
        return []
    faces = []
    e = TopExp_Explorer(com.Shape(), TopAbs_FACE)
    while e.More():
        faces.append(TopoDS.Face(e.Current()))
        e.Next()
    return faces


def _faces_compound_area(faces):
    return sum(face_area(f) for f in faces)


def _union_faces(face_lists, a, zs, zref):
    """Fuse coplanar section faces (translated to zref) and unify; returns list of faces."""
    cur = None
    for faces, z in zip(face_lists, zs):
        tr = gp_Trsf()
        tr.SetTranslation(gp_Vec(*(a * (zref - z))))
        for f in faces:
            g = BRepBuilderAPI_Transform(f, tr, True).Shape()
            if cur is None:
                cur = g
            else:
                fu = BRepAlgoAPI_Fuse(cur, g)
                if not fu.IsDone():
                    return None
                cur = fu.Shape()
    if cur is None:
        return []
    try:
        us = ShapeUpgrade_UnifySameDomain(cur, True, True, False)
        us.Build()
        cur = us.Shape()
    except Exception:
        pass
    faces = []
    e = TopExp_Explorer(cur, TopAbs_FACE)
    while e.More():
        faces.append(TopoDS.Face(e.Current()))
        e.Next()
    return faces


class Seg:
    """One profile segment in 2D. kind: L line [p0,p1] | A arc [p0,pm,p1] | C full circle [p0,p_opposite] | P polyline."""
    __slots__ = ("kind", "pts")

    def __init__(self, kind, pts):
        self.kind, self.pts = kind, [np.asarray(p, float) for p in pts]

    def reversed(self):
        if self.kind == "C":
            return Seg("C", [self.pts[1], self.pts[0]])
        return Seg(self.kind, self.pts[::-1])

    def transform(self, R, t):
        return Seg(self.kind, [R @ p + t for p in self.pts])

    # derived geometry --------------------------------------------------------------------------------------
    def arc(self):
        """(centre, radius, ccw, sweep_rad) of an arc / circle segment."""
        if self.kind == "C":
            c = 0.5 * (self.pts[0] + self.pts[1])
            return c, float(np.linalg.norm(self.pts[0] - c)), True, 2 * math.pi
        p0, pm, p1 = self.pts
        ax_, ay_ = p0
        bx_, by_ = pm
        cx_, cy_ = p1
        d = 2 * (ax_ * (by_ - cy_) + bx_ * (cy_ - ay_) + cx_ * (ay_ - by_))
        if abs(d) < 1e-12:
            return 0.5 * (p0 + p1), float("inf"), True, 0.0
        ux = ((ax_ ** 2 + ay_ ** 2) * (by_ - cy_) + (bx_ ** 2 + by_ ** 2) * (cy_ - ay_) + (cx_ ** 2 + cy_ ** 2) * (ay_ - by_)) / d
        uy = ((ax_ ** 2 + ay_ ** 2) * (cx_ - bx_) + (bx_ ** 2 + by_ ** 2) * (ax_ - cx_) + (cx_ ** 2 + cy_ ** 2) * (bx_ - ax_)) / d
        c = np.array([ux, uy])
        r = float(np.linalg.norm(p0 - c))
        cross = (pm[0] - p0[0]) * (p1[1] - pm[1]) - (pm[1] - p0[1]) * (p1[0] - pm[0])
        ccw = cross > 0
        a0 = math.atan2(p0[1] - c[1], p0[0] - c[0])
        a1 = math.atan2(p1[1] - c[1], p1[0] - c[0])
        sw = (a1 - a0) if ccw else (a0 - a1)
        sw %= 2 * math.pi
        if sw < 1e-9:
            sw = 2 * math.pi
        return c, r, ccw, sw

    def length(self):
        if self.kind == "L":
            return float(np.linalg.norm(self.pts[1] - self.pts[0]))
        if self.kind in ("A", "C"):
            c, r, ccw, sw = self.arc()
            return r * sw if math.isfinite(r) else float(np.linalg.norm(self.pts[2] - self.pts[0]))
        P = np.array(self.pts)
        return float(np.linalg.norm(np.diff(P, axis=0), axis=1).sum())

    def tessellate(self, tol):
        """Points of the segment from start to end INCLUDING the start, EXCLUDING the end."""
        if self.kind == "L":
            return [self.pts[0]]
        if self.kind == "P":
            return list(self.pts[:-1])
        c, r, ccw, sw = self.arc()
        if not math.isfinite(r) or r < 1e-9:
            return [self.pts[0]]
        step = 2 * math.acos(max(0.0, 1 - tol / r)) if tol < r else math.pi / 2
        step = max(step, 1e-3)
        n = max(2 if self.kind == "A" else 8, int(math.ceil(sw / step)))
        a0 = math.atan2(self.pts[0][1] - c[1], self.pts[0][0] - c[0])
        sgn = 1 if ccw else -1
        offs = [sw * k / n for k in range(n)]
        # The quadrant points inside the sweep are vertices too (as in the calculator's DXF reader), so that the extents of
        # the flattened ring equal the exact extents of the arc.
        gap = 0.02 * sw / n
        half = math.pi / 2
        first = math.ceil((a0 if sgn > 0 else -a0) / half - 1e-9)
        cards, d, j = [], 0.0, 0
        while True:
            d = (first + j) * half - (a0 if sgn > 0 else -a0)
            if d >= sw - gap:
                break
            if d > gap:
                cards.append(d)
            j += 1
        offs = [o for o in offs if all(abs(o - q) > gap for q in cards)] + cards
        offs.sort()
        return [c + r * np.array([math.cos(a0 + sgn * o), math.sin(a0 + sgn * o)]) for o in offs]


class Loop:
    def __init__(self, segs, outer):
        self.segs = segs
        self.outer = outer
        self.gap = 0.0
        self.group = 0          # index of the section face the loop belongs to (a hole belongs to the face of its outer loop)

    def ring(self, tol):
        pts = []
        for s in self.segs:
            pts.extend(s.tessellate(tol))
        return np.array(pts)

    def area(self, tol=0.002):
        """Exact area of the loop: shoelace over the segment end points + circular-segment corrections for arcs
        (B-spline segments use their polyline, error <= the chord tolerance)."""
        if len(self.segs) == 1 and self.segs[0].kind == "C":
            return math.pi * self.segs[0].arc()[1] ** 2
        pts, corr = [], 0.0
        for sg in self.segs:
            pts.extend(sg.pts[:-1] if sg.kind in ("L", "P") else sg.pts[:1])
            if sg.kind == "A":
                c, r, ccw, sw = sg.arc()
                if math.isfinite(r):
                    corr += (1 if ccw else -1) * 0.5 * r * r * (sw - math.sin(sw))
        if len(pts) < 2:
            return 0.0
        return abs(poly_area(np.array(pts)) + corr)

    def length(self):
        return sum(s.length() for s in self.segs)

    def extents(self):
        """Exact axis-aligned extents (xmin, ymin, xmax, ymax): end points, B-spline points, arc cardinal points."""
        pts = []
        for sg in self.segs:
            if sg.kind in ("L", "P"):
                pts.extend(sg.pts)
            elif sg.kind == "C":
                c, r, _, _ = sg.arc()
                pts.extend([c + [r, 0], c + [-r, 0], c + [0, r], c + [0, -r]])
            else:
                pts.extend([sg.pts[0], sg.pts[2]])
                c, r, ccw, sw = sg.arc()
                if math.isfinite(r):
                    a0 = math.atan2(sg.pts[0][1] - c[1], sg.pts[0][0] - c[0])
                    for k in range(4):
                        ang = k * math.pi / 2
                        d = ((ang - a0) if ccw else (a0 - ang)) % (2 * math.pi)
                        if d < sw:
                            pts.append(c + r * np.array([math.cos(ang), math.sin(ang)]))
        P = np.array(pts)
        return float(P[:, 0].min()), float(P[:, 1].min()), float(P[:, 0].max()), float(P[:, 1].max())

    def reverse(self):
        self.segs = [s.reversed() for s in self.segs[::-1]]

    def transform(self, R, t):
        l = Loop([s.transform(R, t) for s in self.segs], self.outer)
        l.gap = self.gap
        l.group = self.group
        return l

    def hint(self):
        """circle (diameter) | slot | rect | poly | free (contains arcs / curves)"""
        kinds = [s.kind for s in self.segs]
        if kinds == ["C"]:
            return "circle", 2 * self.segs[0].arc()[1]
        arcs = [s for s in self.segs if s.kind in ("A", "C")]
        if arcs and all(k in ("A", "C") for k in kinds):
            cs = [s.arc() for s in arcs]
            c0, r0 = cs[0][0], cs[0][1]
            if all(np.linalg.norm(c[0] - c0) < 1e-3 and abs(c[1] - r0) < 1e-3 for c in cs) and abs(sum(c[3] for c in cs) - 2 * math.pi) < 1e-3:
                return "circle", 2 * r0
        if all(k == "L" for k in kinds):
            return ("rect" if len(kinds) == 4 else "poly"), 0.0
        if kinds.count("L") == 2 and kinds.count("A") == 2 and len(kinds) == 4:
            return "slot", 0.0
        return "free", 0.0


def _edge_segment(e, a, u, v, org, defl):
    """3D edge (in wire order) -> Seg in the (u,v) plane frame, traversed in the wire's direction."""
    c = BRepAdaptor_Curve(e)
    t = c.GetType()
    f, l = c.FirstParameter(), c.LastParameter()
    rev = e.Orientation() == TopAbs_REVERSED

    def p2(par):
        p = c.Value(par)
        d = np.array([p.X(), p.Y(), p.Z()]) - org
        return np.array([float(d @ u), float(d @ v)])

    if t == GeomAbs_Line:
        pa, pb = p2(f), p2(l)
        return Seg("L", [pb, pa] if rev else [pa, pb])
    if t == GeomAbs_Circle:
        span = abs(l - f)
        if span > 2 * math.pi - 1e-6:
            return Seg("C", [p2(f), p2(f + math.pi)])
        pa, pm, pb = p2(f), p2(0.5 * (f + l)), p2(l)
        return Seg("A", [pb, pm, pa] if rev else [pa, pm, pb])
    # B-spline, ellipse, ...: polyline within the chord tolerance
    try:
        d = GCPnts_QuasiUniformDeflection(c, defl)
        if d.IsDone() and d.NbPoints() >= 2:
            pts = []
            for i in range(1, d.NbPoints() + 1):
                q = d.Value(i)
                dd = np.array([q.X(), q.Y(), q.Z()]) - org
                pts.append(np.array([float(dd @ u), float(dd @ v)]))
        else:
            pts = [p2(f), p2(l)]
    except Exception:
        pts = [p2(f), p2(l)]
    return Seg("P", pts[::-1] if rev else pts)


def face_loops(face, a, u, v, org, defl):
    """Loops (outer first) of a planar section face, normalised: outer CCW, holes CW (as seen from +a)."""
    outer_w = BRepTools.OuterWire_s(face)
    loops = []
    ex = TopExp_Explorer(face, TopAbs_WIRE)
    while ex.More():
        w = TopoDS.Wire(ex.Current())
        segs = []
        we = BRepTools_WireExplorer(w)
        while we.More():
            e = we.Current()
            if not BRep_Tool.Degenerated_s(e):
                segs.append(_edge_segment(e, a, u, v, org, defl))
            we.Next()
        if segs:
            lp = Loop(segs, w.IsSame(outer_w))
            gap = 0.0
            for s1, s2 in zip(segs, segs[1:] + segs[:1]):
                gap = max(gap, float(np.linalg.norm(s1.pts[-1] - s2.pts[0])) if s1.kind != "C" else 0.0)
            lp.gap = gap
            sa = poly_area(lp.ring(0.005))
            if (lp.outer and sa < 0) or (not lp.outer and sa > 0):
                lp.reverse()
            loops.append(lp)
        ex.Next()
    return loops


def convex_hull(P):
    """Convex hull (Andrew's monotone chain) of an (n,2) array: the hull vertices in counter-clockwise order."""
    pts = sorted({(float(x), float(y)) for x, y in P})
    if len(pts) <= 2:
        return np.array(pts, dtype=float)

    def half(seq):
        h = []
        for p in seq:
            while len(h) >= 2 and (h[-1][0] - h[-2][0]) * (p[1] - h[-2][1]) - (h[-1][1] - h[-2][1]) * (p[0] - h[-2][0]) <= 0:
                h.pop()
            h.append(p)
        return h

    lo, up = half(pts), half(pts[::-1])
    return np.array(lo[:-1] + up[:-1], dtype=float)


def min_area_rect(P):
    """Minimum-area bounding rectangle of the points: (angle, length>=width, width). Rotating-calipers on the hull."""
    if len(P) < 3:
        return 0.0, 0.0, 0.0
    H = convex_hull(P)
    if len(H) < 3:
        H = np.asarray(P, dtype=float)
    best = None
    for i in range(len(H)):
        d = H[(i + 1) % len(H)] - H[i]
        ang = math.atan2(d[1], d[0])
        c, s = math.cos(-ang), math.sin(-ang)
        R = np.array([[c, -s], [s, c]])
        Q = H @ R.T
        w, h = np.ptp(Q[:, 0]), np.ptp(Q[:, 1])
        if best is None or w * h < best[0] - 1e-9:
            best = (w * h, ang, w, h)
    _, ang, w, h = best
    if h > w:
        ang += math.pi / 2
        w, h = h, w
    return ang, w, h


# ---------------------------------------------------------------------------------------------------------------
# main per-solid analysis
# ---------------------------------------------------------------------------------------------------------------

def _normal_candidates(infos, k=3):
    planes = sorted([f for f in infos if f.st == "plane"], key=lambda f: -f.area)
    out = []
    for f in planes:
        if not any(abs(float(np.dot(f.n, g.n))) > 1 - 1e-7 for g, _ in out):
            out.append((f, f.n))
        if len(out) >= k:
            break
    return out


def thickness_pairs(infos, planes_only=False):
    """Sheet thickness from antiparallel plane pairs and (unless planes_only) coaxial cylinder pairs (area weighted)."""
    votes = defaultdict(float)
    planes = [f for f in infos if f.st == "plane"]
    cyls = [] if planes_only else [f for f in infos if f.st == "cyl"]
    for i, f in enumerate(planes):
        for g in planes[i + 1:]:
            if float(np.dot(f.n, g.n)) < -1 + 1e-6:
                d = abs(float(np.dot(f.o - g.o, f.n)))
                if 0.2 < d <= 40:
                    votes[round(d, 2)] += min(f.area, g.area)
    for i, f in enumerate(cyls):
        for g in cyls[i + 1:]:
            if abs(float(np.dot(f.ax, g.ax))) > 1 - 1e-6 and abs(f.r - g.r) > 0.2 and abs(f.r - g.r) <= 40:
                if np.linalg.norm(np.cross(g.o - f.o, f.ax)) < 0.02:
                    votes[round(abs(f.r - g.r), 2)] += min(f.area, g.area)
    if not votes:
        return None, {}
    # cluster 0.01
    best = max(votes, key=lambda k: sum(w for kk, w in votes.items() if abs(kk - k) <= 0.011))
    return best, votes


def paired_fraction(infos, t, tol=0.012):
    total = sum(f.area for f in infos) or 1.0
    paired = 0.0
    planes = [f for f in infos if f.st == "plane"]
    cyls = [f for f in infos if f.st == "cyl"]
    for f in planes:
        for g in planes:
            if g is not f and float(np.dot(f.n, g.n)) < -1 + 1e-6 and abs(abs(float(np.dot(f.o - g.o, f.n))) - t) < tol:
                paired += f.area
                break
    for f in cyls:
        for g in cyls:
            if g is not f and abs(float(np.dot(f.ax, g.ax))) > 1 - 1e-6 and abs(abs(f.r - g.r) - t) < tol \
                    and np.linalg.norm(np.cross(g.o - f.o, f.ax)) < 0.02:
                paired += f.area
                break
    return paired / total


def bend_zones(infos, t, tol=0.012):
    """Coaxial cylinder pairs with |R1-R2| = t.  Returns list of dict(r_in, r_out, angle_deg, axis)."""
    cyls = [f for f in infos if f.st == "cyl"]
    used = set()
    zones = []
    for i, f in enumerate(cyls):
        for j, g in enumerate(cyls):
            if j <= i or f.i in used and g.i in used:
                continue
            if abs(float(np.dot(f.ax, g.ax))) > 1 - 1e-6 and abs(abs(f.r - g.r) - t) < tol \
                    and np.linalg.norm(np.cross(g.o - f.o, f.ax)) < 0.02:
                lo, hi = (f, g) if f.r < g.r else (g, f)
                u0, u1, _, _ = BRepTools.UVBounds_s(hi.face)
                ang = math.degrees(u1 - u0)
                zones.append(dict(r_in=_r(lo.r, 3), r_out=_r(hi.r, 3), angle_deg=_r(ang, 1), axis=hi.ax, ids=(lo.i, hi.i),
                                  area=lo.area + hi.area))
                used.update((f.i, g.i))
    return zones


def _wall_spans(solid, infos, fmap, a, tz=0.01):
    """Heights [zlo, zhi] (along a) of the connected groups of OUTLINE walls of the part: faces parallel to a that touch each other along an
    edge (the whole outline of a plate is one group, the four sides of a pad another).  A flat plate with a stepped top has an outline
    wall that runs the full height; a pad or boss standing on the plate has walls that start on its face.

    A group counts only when it is part of an outline: its lowest and its highest edge lie on the OUTER wire of a face across a (the
    plate's bottom face, a step, the top of a pad).  The wall of a hole is a group too, and a hole through a pad AND the plate is one
    face from the bottom of the plate to the top of the pad - but its edges lie on inner wires: it is no full-height wall of the
    plate, it neither makes the plate thicker nor a folded lip out of the pad (review round 2, 06.10.2026)."""
    walls = {f.i: f for f in infos if len(f.verts) and _surface_parallel_to(f, a)}
    if not walls:
        return []
    parent = {i: i for i in walls}

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    # Two wall faces are connected when they share an edge.  The edges are taken from the faces themselves (an explorer per face): the
    # ancestor map of the whole solid (TopExp.MapShapesAndAncestors_s + FindFromIndex per edge) costs about 1.5 ms per edge in OCP, i.e.
    # 0.3-1 s per solid of 150-200 faces (measured 06.10.2026: 38 of the 61 s of a 129-part assembly).
    edge_index = ShapeIndex()                      # IsSame hasher, like the ancestor map: the two faces of an edge find the same index
    outline = defaultdict(list)                    # edge index -> levels of the faces across a that have it on their OUTER wire
    for f in infos:
        if f.st == "plane" and abs(float(np.dot(f.n, a))) > 1 - 1e-6:
            try:
                ow = BRepTools.OuterWire_s(f.face)
            except Exception:  # noqa - a face without a wire has no outline edges
                continue
            z = float(f.o @ a)
            ex = TopExp_Explorer(ow, TopAbs_EDGE)
            while ex.More():
                outline[edge_index.Add(ex.Current())].append(z)
                ex.Next()
    owner = {}
    ends = defaultdict(list)                       # wall face -> levels at which it has an edge on an outer wire
    for i, f in walls.items():
        ex = TopExp_Explorer(f.face, TopAbs_EDGE)
        while ex.More():
            k = edge_index.Add(ex.Current())
            if k in outline:
                ends[i].extend(outline[k])
            if k in owner:
                rp, rq = find(owner[k]), find(i)
                if rp != rq:
                    parent[rp] = rq
            else:
                owner[k] = i
            ex.Next()
    span, levels = {}, defaultdict(list)
    for i, f in walls.items():
        zz = f.verts @ a
        r = find(i)
        lo, hi = span.get(r, (float("inf"), float("-inf")))
        span[r] = (min(lo, float(zz.min())), max(hi, float(zz.max())))
        levels[r].extend(ends[i])
    return [(lo, hi) for r, (lo, hi) in span.items()
            if any(abs(z - lo) <= 2 * tz for z in levels[r]) and any(abs(z - hi) <= 2 * tz for z in levels[r])]


def _flat_slab(infos, F, o, extend=True, spans=None):
    """Slab of a plate whose largest planar face is F (outward normal a = F.n, F is the 'top').

    top    = highest level (along a) with a planar face of normal +a and >= 5 % of F's level area
    bottom = lowest level with planar faces of normal -a, same 5 % rule; it must exist at >= 30 % of F's level
             area at SOME level below F (the partner face), otherwise this is no plate.
    The extended slab (levels above F, below the partner) is a thicker plate with a stepped face only when a wall of the part runs
    its whole height (spans() gives the wall heights); a pad standing on the plate has no such wall and does not add to the thickness.
    Returns dict(a, ztop, zbot, t, top, bot) or None.
    """
    tz = o["tol_z"]
    a = F.n
    zF = float(F.o @ a)
    same, opp = defaultdict(list), defaultdict(list)
    for f in infos:
        if f.st != "plane":
            continue
        d = float(np.dot(f.n, a))
        z = float(f.o @ a)
        if d > 1 - 1e-6:
            same[round(z / tz)].append(f)
        elif d < -1 + 1e-6:
            opp[round(z / tz)].append(f)
    lvl = lambda g: {k: (sum(f.area for f in fs), float(np.mean([float(f.o @ a) for f in fs]))) for k, fs in g.items()}
    ls, lo = lvl(same), lvl(opp)
    a_F = sum(f.area for f in same[round(zF / tz)]) or F.area
    # partner: biggest opposite level below F
    cand = [(ar, z) for ar, z in lo.values() if z < zF - o["min_thickness"] + 1e-9]
    if not cand:
        return None
    ar_p, z_p = max(cand, key=lambda x: x[0])
    if ar_p < 0.3 * a_F:
        return None
    if extend:
        ztop = max([z for ar, z in ls.values() if ar >= 0.05 * a_F and z >= zF - tz] + [zF])
        zbot = min([z for ar, z in lo.values() if ar >= 0.05 * a_F and z <= z_p + tz] + [z_p])
        if (ztop > zF + tz or zbot < z_p - tz) and spans is not None:
            if not any(lo_ <= zbot + 2 * tz and hi_ >= ztop - 2 * tz for lo_, hi_ in spans()):
                ztop, zbot = zF, z_p            # no wall runs the whole height: a pad on the plate, not a stepped plate
    else:
        ztop, zbot = zF, z_p
    t = ztop - zbot
    if not (o["min_thickness"] <= t <= o["max_thickness"]):
        return None
    top = [f for f in infos if f.st == "plane" and float(np.dot(f.n, a)) > 1 - 1e-6 and abs(float(f.o @ a) - ztop) < tz]
    bot = [f for f in infos if f.st == "plane" and float(np.dot(f.n, a)) < -1 + 1e-6 and abs(float(f.o @ a) - zbot) < tz]
    return dict(a=a, ztop=ztop, zbot=zbot, t=t, top=top, bot=bot, a_top=sum(f.area for f in top), a_bot=sum(f.area for f in bot))


def analyse_solid(solid, name, instances, opts=None):
    o = dict(DEFAULTS)
    if opts:
        o.update(opts)
    T0 = time.perf_counter()
    res = dict(name=name, instances=instances, cls="not_sheet", reason="", warnings=[], flags=[])
    fmap, infos = collect_faces(solid)
    res["n_faces"] = len(infos)
    res["face_types"] = dict(Counter(f.st for f in infos))
    vol = solid_volume(solid)
    res["volume_mm3"] = _r(vol, 2)
    allv = np.vstack([f.verts for f in infos if len(f.verts)]) if any(len(f.verts) for f in infos) else None
    if allv is None or vol <= 0:
        res["reason"] = "no_volume"
        return res
    centre = 0.5 * (allv.min(0) + allv.max(0))
    diag = float(np.linalg.norm(allv.max(0) - allv.min(0)))
    big = diag * 2 + 100

    cands = _normal_candidates(infos)
    if not cands:
        res["reason"] = "no_planar_face"
        _not_sheet_detail(res, infos, allv, solid)
        res["timing_s"] = _r(time.perf_counter() - T0, 3)
        return res

    # ---------- FLAT test: slab = the two big opposite planar faces (+ levels with >= 5 % of their area) --------
    tz = o["tol_z"]
    rejects = []
    wall_cache = {}

    def spans_for(n):
        """Heights of the connected wall groups along the direction n (computed once per direction, only when a rule asks)."""
        key = tuple(np.round(n, 6))
        if key not in wall_cache:
            wall_cache[key] = _wall_spans(solid, infos, fmap, n, tz)
        return wall_cache[key]

    lips = []                          # how far each rejected candidate plate is overtopped by the rest of the body (mm): a rim or a flange
    for big_face, n0 in cands:
        tried = []
        for ext in (False, True):
            slab = _flat_slab(infos, big_face, o, extend=ext, spans=lambda n=n0: spans_for(n))
            if slab is None:
                if not ext:
                    rejects.append("no opposite face / thickness out of range")
                continue
            key = (round(slab["ztop"], 4), round(slab["zbot"], 4))
            if key in tried:
                continue
            tried.append(key)
            r = _analyse_flat(solid, infos, fmap, slab, vol, centre, big, o, res, spans_for)
            if r:
                res.pop("flat_reject", None)
                res["timing_s"] = _r(time.perf_counter() - T0, 3)
                return res
            rejects.append(res.get("flat_reject", "?"))
            if isinstance(res.get("protrusion"), dict):
                lips.append(max(res["protrusion"].get("above_mm") or 0.0, res["protrusion"].get("below_mm") or 0.0))
            for k in ("features", "face_roles", "protrusion", "subtype"):
                res.pop(k, None)
    res["flat_reject"] = "; ".join(rejects)

    # ---------- BENT / NOT SHEET -------------------------------------------------------------------------
    ts, _ = thickness_pairs(infos, planes_only=True)
    src = "planes"
    if ts is None:
        ts, _ = thickness_pairs(infos)
        src = "cylinders"
    if ts:
        pf = paired_fraction(infos, ts)
        zones = [z for z in bend_zones(infos, ts) if z["angle_deg"] <= 300]     # a full ring is a tube, not a bend
        res["sheet_t_est"] = ts
        res["sheet_t_src"] = src
        res["paired_area_frac"] = _r(pf, 3)
        if pf >= 0.6 and zones:
            _bent_detail(solid, infos, ts, zones, vol, allv, res)
            res["timing_s"] = _r(time.perf_counter() - T0, 3)
            return res
        res["reason"] = f"paired_frac {pf:.2f}, bends {len(zones)}"
    _not_sheet_detail(res, infos, allv, solid)
    if ts and res.get("paired_area_frac", 0) >= 0.85 and res.get("subtype") != "tube_closed_section":
        res["sharp_bend_candidate"] = True       # constant thickness, no bend radius (sharp folds or a hot-rolled angle)
        if lips:
            # The height of the part that stands out of the nearest plate candidate: a leg at least as tall as it is thick is a flange (a fold),
            # a lower one is a rim / edge strip on a plate.  The calculator names a sharp bend only when the evidence is a flange.
            res["protrusion_mm"] = _r(min(lips), 3)
    res["timing_s"] = _r(time.perf_counter() - T0, 3)
    return res


def _edge_points(solid, defl=0.05, max_edges=4000, max_per_edge=72):
    """Points along all edges of the solid (lines: ends, circles: 72 steps, other curves: quasi-uniform deflection, at most 72 points):
    the vertices of a cylinder-walled solid (a round tube has one seam vertex per circle) say nothing about its size, the points of
    the circles do."""
    emap = ShapeIndex()
    TopExp.MapShapes_s(solid, TopAbs_EDGE, emap)
    pts = []
    for i in range(1, min(emap.Extent(), max_edges) + 1):
        try:
            c = BRepAdaptor_Curve(TopoDS.Edge(emap.FindKey(i)))
            if c.GetType() == GeomAbs_Line:
                ends = (c.Value(c.FirstParameter()), c.Value(c.LastParameter()))
                pts.extend((q.X(), q.Y(), q.Z()) for q in ends)
                continue
            if c.GetType() == GeomAbs_Circle:
                f, l = c.FirstParameter(), c.LastParameter()
                for k in range(max_per_edge + 1):
                    q = c.Value(f + (l - f) * k / max_per_edge)
                    pts.append((q.X(), q.Y(), q.Z()))
                continue
            d = GCPnts_QuasiUniformDeflection(c, defl)
            if d.IsDone() and d.NbPoints() >= 2:
                step = max(1, -(-d.NbPoints() // max_per_edge))
                for k in range(1, d.NbPoints() + 1, step):
                    q = d.Value(k)
                    pts.append((q.X(), q.Y(), q.Z()))
        except Exception:  # noqa - an edge without a usable curve adds nothing
            continue
    return np.array(pts, dtype=float) if len(pts) >= 4 else None


def _principal_extents(allv, solid=None):
    """Size of the solid along its principal axes (mm, largest first): from the points along its edges, the vertices as a fallback."""
    pe = _edge_points(solid) if solid is not None else None
    src = pe if pe is not None else allv
    P = src - src.mean(0)
    try:
        w, V = np.linalg.eigh(np.cov(P.T)) if len(P) > 3 else (np.ones(3), np.eye(3))
        return sorted([float(np.ptp(P @ V[:, k])) for k in range(3)], reverse=True)
    except Exception:  # noqa
        return sorted(np.ptp(allv, axis=0).tolist(), reverse=True)


def _not_sheet_detail(res, infos, allv, solid=None):
    """Coarse subtype of a non-sheet solid for the histogram (tubes/profiles are future work)."""
    ext = _principal_extents(allv, solid)
    res["extents_mm"] = [_r(x, 2) for x in ext]
    cyl_frac = sum(f.area for f in infos if f.st == "cyl") / max(sum(f.area for f in infos), 1e-9)
    if ext[0] >= 3 * ext[1]:
        sub = "elongated(profile_or_tube_or_bar)"
    elif ext[2] < 0.15 * ext[0]:
        sub = "thin_but_not_sheet"
    else:
        sub = "compact_solid"
    res["subtype"] = sub
    res["cyl_area_frac"] = _r(cyl_frac, 2)
    if not res.get("reason"):
        res["reason"] = sub


def _bent_detail(solid, infos, ts, zones, vol, allv, res):
    res["cls"] = "bent"
    axes = []
    for z in zones:
        if not any(abs(float(np.dot(z["axis"], q))) > 1 - 1e-6 for q in axes):
            axes.append(z["axis"])
    res["bends"] = [dict(r_in=z["r_in"], r_out=z["r_out"], angle_deg=z["angle_deg"]) for z in zones]
    res["bend_count"] = len(zones)
    res["bend_axes"] = len(axes)
    res["thickness"] = ts
    res["blank_area_est_mm2"] = _r(vol / ts, 1)
    res["bbox_mm"] = [_r(x, 2) for x in sorted(np.ptp(allv, axis=0).tolist(), reverse=True)]
    res["reason"] = "constant thickness with bends"
    # closed tube from sheet (RHS): elongated and a section across the long axis has an inner loop
    try:
        P = allv - allv.mean(0)
        w_, V_ = np.linalg.eigh(np.cov(P.T))
        wax = V_[:, int(np.argmax(w_))]
        pr = allv @ wax
        ext = [float(np.ptp(P @ V_[:, k])) for k in range(3)]
        ext.sort(reverse=True)
        if ext[0] >= 3 * ext[1]:
            lo, hi = float(pr.min()), float(pr.max())
            centre = 0.5 * (allv.min(0) + allv.max(0))
            big = 2 * float(np.linalg.norm(np.ptp(allv, axis=0))) + 100
            n_inner = 0
            for fr in (0.1, 0.3, 0.5, 0.7, 0.9):
                for f in section_faces(solid, wax, lo + fr * (hi - lo), centre, big):
                    ow = BRepTools.OuterWire_s(f)
                    ex = TopExp_Explorer(f, TopAbs_WIRE)
                    while ex.More():
                        if not TopoDS.Wire(ex.Current()).IsSame(ow):
                            n_inner += 1
                        ex.Next()
                if n_inner:
                    break
            res["elongated"] = True
            if n_inner >= 1:
                res["cls"] = "not_sheet"
                res["extents_mm"] = [_r(x, 2) for x in _principal_extents(allv, solid)]
                res["subtype"] = "tube_closed_section"
                res["reason"] = "closed section with constant wall (tube)"
                res.pop("blank_area_est_mm2", None)
    except Exception as ex:  # noqa
        res["warnings"].append(f"tube check failed: {ex!r}")


def _profile_loops(faces, a, centre, defl):
    """Loops of coplanar faces in the plane frame of normal a, normalised: min-area rectangle along x, bbox corner at the
    origin.  Returns (loops, L, W) or None."""
    u, v = _basis(a)
    org = centre - np.dot(centre, a) * a
    loops = []
    for fi, f in enumerate(faces):
        fl = face_loops(f, a, u, v, org, defl)
        for l in fl:
            l.group = fi
        loops.extend(fl)
    if not loops or not any(l.outer for l in loops):
        return None
    outer_pts = np.vstack([l.ring(defl) for l in loops if l.outer])
    ang, L0, W0 = min_area_rect(outer_pts)
    c, s_ = math.cos(-ang), math.sin(-ang)
    R = np.array([[c, -s_], [s_, c]])
    loops = [l.transform(R, np.zeros(2)) for l in loops]
    ex = np.array([l.extents() for l in loops if l.outer])
    x0, y0, x1, y1 = ex[:, 0].min(), ex[:, 1].min(), ex[:, 2].max(), ex[:, 3].max()
    loops = [l.transform(np.eye(2), -np.array([x0, y0])) for l in loops]
    return loops, float(x1 - x0), float(y1 - y0)


def _loops_summary(loops, L, W, defl, o):
    """Numbers of a laser profile (areas, perimeter, cut length, pierces, holes ...)."""
    outer = [l for l in loops if l.outer]
    holes = [l for l in loops if not l.outer]
    hole_info = []
    for h in holes:
        k, d = h.hint()
        hole_info.append(dict(kind=k, diameter=_r(d, 3) if k == "circle" else None, area=_r(h.area(), 3), length=_r(h.length(), 3)))
    gap = max([l.gap for l in loops] or [0])
    ring_pts = sum(len(l.ring(defl)) for l in loops)
    a_prof = sum(l.area() for l in outer) - sum(l.area() for l in holes)
    out = dict(
        area_outer_mm2=_r(sum(l.area() for l in outer), 3), area_net_mm2=_r(a_prof, 3),
        outer_perimeter_mm=_r(sum(l.length() for l in outer), 3),
        hole_count=len(holes), loop_count=len(loops), pierce_count=len(loops),
        cut_length_mm=_r(sum(l.length() for l in loops), 3), holes=hole_info,
        max_loop_gap_mm=_r(gap, 5), ring_points=ring_pts,
        seg_kinds=dict(Counter(s.kind for l in loops for s in l.segs)), loops=loops)
    warn = []
    if gap > 0.01:
        warn.append(f"loop gap {gap:.4f} mm")
    if ring_pts > o["max_loop_points"]:
        warn.append(f"ring has {ring_pts} points (> {o['max_loop_points']})")
    if len(outer) > 1:
        warn.append(f"{len(outer)} separate outer loops")
    return out, a_prof, warn


def _shape_key(res):
    """Coarse key of a flat part's geometry (areas, lengths, box, hole count): identical plates share it, but so do the two
    halves of a mirrored pair - assign_shape_keys() tells them apart."""
    import hashlib
    b = res.get("bbox_mm") or [0, 0, 0]
    raw = f"{res.get('area_net_mm2'):.1f}|{res.get('outer_perimeter_mm'):.1f}|{b[0]:.2f}|{b[1]:.2f}|{b[2]}|{res.get('hole_count')}|{res.get('cut_length_mm'):.1f}"
    return hashlib.sha1(raw.encode()).hexdigest()[:10]


def _loop_rows(loops, L, W):
    """Per loop (outer?, area, centroid offset from the middle of the bounding box) - the chirality fingerprint of a profile."""
    rows = []
    for l in loops:
        P = l.ring(0.02)
        if len(P) < 3:
            continue
        x, y = P[:, 0], P[:, 1]
        x1, y1 = np.roll(x, -1), np.roll(y, -1)
        cr = x * y1 - x1 * y
        a2 = float(cr.sum())
        if abs(a2) < 1e-12:
            cx, cy = float(x.mean()), float(y.mean())
        else:
            cx, cy = float(((x + x1) * cr).sum() / (3 * a2)), float(((y + y1) * cr).sum() / (3 * a2))
        rows.append((bool(l.outer), abs(a2) / 2, cx - L / 2, cy - W / 2))
    return rows


# The profile frame is normalised only up to the symmetries of its box: a half turn (and a quarter turn for a square box).
_ROT_KLEIN = (lambda x, y: (x, y), lambda x, y: (-x, -y))
_MIR_KLEIN = (lambda x, y: (x, -y), lambda x, y: (-x, y))
_ROT_QUARTER = (lambda x, y: (-y, x), lambda x, y: (y, -x))
_MIR_DIAGONAL = (lambda x, y: (y, x), lambda x, y: (-y, -x))


def _rows_match(a, b, f, tol_area=0.002, tol_pos=0.25):
    """True when every loop of a has a loop of b with the same kind and area at the transformed centroid position."""
    if len(a) != len(b):
        return False
    free = list(range(len(b)))
    bx = np.array([r[2] for r in b])
    by = np.array([r[3] for r in b])
    ba = np.array([r[1] for r in b])
    bo = np.array([r[0] for r in b])
    for r in sorted(a, key=lambda r: -r[1]):
        px, py = f(r[2], r[3])
        d = np.hypot(bx - px, by - py)
        ok = (bo == r[0]) & (np.abs(ba - r[1]) <= tol_area * max(r[1], 1.0) + 0.05) & (d <= tol_pos)
        cand = [i for i in free if ok[i]]
        if not cand:
            return False
        free.remove(min(cand, key=lambda i: d[i]))
    return True


def _congruence(a_rows, b_rows, square):
    """'same' (b is a rotation of a), 'mirror' (only a reflection of a fits) or 'different'."""
    rots = list(_ROT_KLEIN) + (list(_ROT_QUARTER) if square else [])
    mirs = list(_MIR_KLEIN) + (list(_MIR_DIAGONAL) if square else [])
    if any(_rows_match(a_rows, b_rows, f) for f in rots):
        return "same"
    if any(_rows_match(a_rows, b_rows, f) for f in mirs):
        return "mirror"
    return "different"


def assign_shape_keys(parts):
    """Gives every flat part its final shape_key: parts with the same coarse key and a congruent profile (up to a rotation)
    share a key; a mirrored twin gets '<key>m' (its own geometry, flagged mirror_of) and a different shape with the same coarse
    numbers '<key>x<n>'.  Mirror twins are NOT merged: the cut path of a left and a right part differs."""
    groups = defaultdict(list)
    for i, p in enumerate(parts):
        if p.get("cls") == "flat" and p.get("shape_key") and p.get("_rows") is not None:
            groups[p["shape_key"]].append(i)
    for key, idxs in groups.items():
        reps = []                      # one representative per congruence class: (part index, rows, final key)
        for i in idxs:
            p = parts[i]
            b = p.get("bbox_mm") or [0, 0, 0]
            square = abs(b[0] - b[1]) <= 0.3
            relations = [(j, fkey, _congruence(rows, p["_rows"], square)) for j, rows, fkey in reps]
            same = [fkey for j, fkey, rel in relations if rel == "same"]
            if same:
                p["shape_key"] = same[0]
                continue
            mirror = [(j, fkey) for j, fkey, rel in relations if rel == "mirror"]
            if not reps:
                final = key
            elif mirror:
                j, fkey = mirror[0]
                final = fkey + "m"
                p["mirror_of_key"] = fkey
                if any(r[2] == final for r in reps):          # a second mirrored class of the same group: keep keys unique
                    final = f"{key}m{len(reps)}"
            else:
                final = f"{key}x{len(reps)}"
            reps.append((i, p["_rows"], final))
            p["shape_key"] = final


def analyse_surface_part(shape, name, instances, opts=None):
    """A part that is a (set of coplanar) planar face(s) without volume: a 2D laser profile, thickness unknown."""
    o = dict(DEFAULTS)
    if opts:
        o.update(opts)
    T0 = time.perf_counter()
    res = dict(name=name, instances=instances, cls="not_sheet", reason="surface model", warnings=[], flags=[], subtype="no_solid")
    faces = []
    e = TopExp_Explorer(shape, TopAbs_FACE)
    while e.More():
        faces.append(TopoDS.Face(e.Current()))
        e.Next()
    res["n_faces"] = len(faces)
    if not faces:
        res["reason"] = "no geometry"
        return res
    ad = [BRepAdaptor_Surface(f, True) for f in faces]
    if not all(x.GetType() == GeomAbs_Plane for x in ad):
        res["reason"] = "surface model with curved faces"
        return res
    n0 = _v(ad[0].Plane().Axis().Direction())
    if faces[0].Orientation() == TopAbs_REVERSED:
        n0 = -n0
    z0 = float(_v(ad[0].Plane().Location()) @ n0)
    for x, f in zip(ad[1:], faces[1:]):
        n = _v(x.Plane().Axis().Direction())
        if abs(abs(float(np.dot(n, n0))) - 1) > 1e-6 or abs(float(_v(x.Plane().Location()) @ n0) - z0) > 0.01:
            res["reason"] = "surface model with several planes"
            return res
    pts = []
    for f in faces:
        ex = TopExp_Explorer(f, TopAbs_VERTEX)
        while ex.More():
            q = BRep_Tool.Pnt_s(TopoDS.Vertex(ex.Current()))
            pts.append((q.X(), q.Y(), q.Z()))
            ex.Next()
    centre = np.array(pts).mean(0)
    r = _profile_loops(faces, view_direction(n0), centre, o["poly_defl"])        # the same viewing side as a plate (the face's own sense is arbitrary)
    if r is None:
        res["reason"] = "surface face without outer wire"
        return res
    loops, L, W = r
    summ, a_prof, warn = _loops_summary(loops, L, W, o["poly_defl"], o)
    res.update(cls="flat", subtype="surface_face", reason="planar face (2D profile, thickness unknown)", thickness=None,
               bbox_mm=[_r(L, 3), _r(W, 3), None], profile_method="face", **summ)
    res["warnings"].extend(warn)
    res["shape_key"] = _shape_key(res)
    res["_rows"] = _loop_rows(loops, L, W)
    res["timing_s"] = _r(time.perf_counter() - T0, 3)
    return res


def _slab_volume(solid, a, zbot, zmax, centre, big):
    """Volume of the part of the solid inside the slab [zbot, zmax] along a (boolean with a big box)."""
    from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
    from OCP.gp import gp_Ax2
    u, v = _basis(a)
    base = centre - np.dot(centre, a) * a + a * zbot - u * big - v * big
    box = BRepPrimAPI_MakeBox(gp_Ax2(gp_Pnt(*base), gp_Dir(*a), gp_Dir(*u)), 2 * big, 2 * big, zmax - zbot).Shape()
    com = BRepAlgoAPI_Common(solid, box)
    if not com.IsDone():
        return None
    g = GProp_GProps()
    BRepGProp.VolumeProperties_s(com.Shape(), g)
    return abs(g.Mass())


def _analyse_flat(solid, infos, fmap, fl, vol, centre, big, o, res, spans_for=None):
    a, zmin, zmax, t = fl["a"], fl["zbot"], fl["ztop"], fl["t"]
    tz = o["tol_z"]
    u, v = _basis(a)
    # ---- anything sticking out of the slab (raised pads, bosses, domes, flanges of a bent part)? ----
    vol_in = vol
    try:
        z0, z1 = tight_z_range(solid, a)
        out_top, out_bot = z1 - zmax, zmin - z0
        if out_top > 2 * tz or out_bot > 2 * tz:
            vin = _slab_volume(solid, a, zmin, zmax, centre, big)
            if vin is None:
                res["flat_reject"] = "slab boolean failed"
                return False
            vol_in = vin
            frac_out = (vol - vin) / vol
            res["protrusion"] = dict(above_mm=_r(max(out_top, 0), 3), below_mm=_r(max(out_bot, 0), 3), volume_frac=_r(frac_out, 4))
            if frac_out > o["max_protrusion_frac"]:
                res["flat_reject"] = f"volume outside slab {frac_out:.3f}"
                return False
            zb = [z for z in bend_zones(infos, t) if z["angle_deg"] <= 300]
            if zb:
                res["flat_reject"] = f"bend zone next to the plate ({len(zb)})"
                return False
            # A wall that runs from the plate up into the protrusion is a folded lip or a rim (a sharp fold has no bend radius to
            # recognise it by), not a pad that stands on the face of the plate (a pad's walls start at the face).
            if spans_for is not None:
                for lo_, hi_ in spans_for(a):
                    protrudes = hi_ > zmax + 2 * tz or lo_ < zmin - 2 * tz
                    if protrudes and min(hi_, zmax) - max(lo_, zmin) > 0.5 * t:
                        res["flat_reject"] = "wall continues from the plate into the protrusion (folded lip or rim)"
                        return False
    except Exception as ex:  # noqa
        res["warnings"].append(f"tight bbox failed: {ex!r}")

    # ---- classify faces ----
    top_ids = {f.i for f in fl["top"]}
    bot_ids = {f.i for f in fl["bot"]}
    sgn = 1.0
    roles = {}
    for f in infos:
        if len(f.verts):
            zz = f.verts @ a
            f.zlo, f.zhi = float(zz.min()), float(zz.max())
        if f.i in top_ids:
            f.role = "top"
        elif f.i in bot_ids:
            f.role = "bottom"
        else:
            par = _surface_parallel_to(f, a)
            if len(f.verts) and (f.zhi > zmax + 2 * tz or f.zlo < zmin - 2 * tz):
                f.role = "outside"
            elif par and f.zlo <= zmin + tz and f.zhi >= zmax - tz:
                f.role = "wall"
            elif par:
                f.role = "wall_partial"
            elif f.st == "plane" and abs(float(np.dot(f.n, a))) > 1 - 1e-6:
                f.role = "floor"
            elif f.st == "plane":
                f.role = "tilted"
            elif f.st == "cone" and abs(float(np.dot(f.ax, a))) > 1 - 1e-6:
                f.role = "cone"
            elif f.st == "cyl" and abs(float(np.dot(f.ax, a))) < 1e-3:
                f.role = "cyl_perp"
            else:
                f.role = "other"
        roles[f.role] = roles.get(f.role, 0) + 1
    res["face_roles"] = roles
    partial = [f for f in infos if f.role not in ("top", "bottom", "wall")]

    # ---- sections: through-cut profile (union of top / mid / bottom sections) ----
    mid = 0.5 * (zmin + zmax)
    levels = [mid] if not partial else [zmax - 0.08 * t, mid, zmin + 0.08 * t]
    floor_levels = [f.o @ a for f in infos if f.role == "floor"]
    levels = [lv + (0.02 * t if any(abs(lv - fz) < 1e-3 for fz in floor_levels) else 0.0) for lv in levels]
    # A pocket (or counterbore) whose floor lies closer than 0.08 t to the opposite face leaves a web the top / bottom level of the
    # union does not see: such a web is treated as CUT THROUGH (a hole in the profile) - the customers' own drawings do the same
    # (a 280 x 220 x 20 plate with two pockets 19.7 mm deep has both as holes in its DXF; 1 of 132 pairs) - and the part is warned.
    thin = sorted({round(web, 2) for web in (
        (float(f.o @ a) - zmin) if float(np.dot(f.n, a)) > 0 else (zmax - float(f.o @ a)) for f in infos if f.role == "floor")
        if 2 * tz < web <= 0.08 * t + tz})
    secs = [section_faces(solid, a, lv, centre, big) for lv in levels]
    mid_faces = secs[len(secs) // 2]
    if not mid_faces:
        res["flat_reject"] = "section failed"
        return False
    faces = mid_faces
    prof_note = "mid"
    if len(secs) > 1:
        areas = [_faces_compound_area(s) for s in secs]
        if max(areas) - min(areas) > 1e-4 * max(areas):
            uf = _union_faces(secs, a, levels, levels[1])
            if uf:
                faces = uf
                prof_note = "union3"
            else:
                res["warnings"].append("union of sections failed; mid section used")
                prof_note = "mid(union failed)"
        else:
            prof_note = "identical"
    defl = o["poly_defl"]
    # The profile is the view from the face that points up in the part (see view_direction); the slab (a) may be the other way round.
    a_view = view_direction(a)
    flipped = float(np.dot(a_view, a)) < 0
    r = _profile_loops(faces, a_view, centre, defl)
    if r is None:
        res["flat_reject"] = "no profile loops"
        return False
    loops, L, W = r
    summ, a_prof, warn = _loops_summary(loops, L, W, defl, o)
    if a_prof <= 0:
        res["flat_reject"] = "profile area <= 0"
        return False
    fill = vol_in / (a_prof * t)
    if fill < 0.5 or fill > 1.02:
        res["flat_reject"] = f"volume/profile fill {fill:.2f}"
        return False
    if W < o["min_width_over_t"] * t:
        res["flat_reject"] = f"narrow bar: width {W:.1f} < {o['min_width_over_t']} x t"
        res["subtype"] = "bar"
        return False

    # ---- features ----
    feats = _features(solid, infos, fmap, partial, a, zmin, zmax, t, tz, sgn, face_area=max(fl["a_top"], fl["a_bot"]),
                      large_frac=o["large_recess_frac"], large_min=o["large_recess_min_area"])
    if flipped:                       # "top" is the face the drawing shows (the viewing side), "bottom" the one behind it
        swap = {"top": "bottom", "bottom": "top"}
        for f in feats:
            f["side"] = swap.get(f["side"], f["side"])
            f["outline_len_top_mm"], f["outline_len_bottom_mm"] = f["outline_len_bottom_mm"], f["outline_len_top_mm"]
    res["features"] = feats
    res["view_flipped"] = flipped
    res.update(cls="flat", reason="flat sheet part", thickness=_r(t, 3), bbox_mm=[_r(L, 3), _r(W, 3), _r(t, 3)],
               profile_method=prof_note, vol_fill=_r(fill, 4), partial_volume_mm3=_r(a_prof * t - vol_in, 2), **summ)
    res["warnings"].extend(warn)
    if thin:
        res["warnings"].append(f"thin web {thin[0]:.2f} mm under a pocket: treated as cut through (hole in the profile)")
    if t > 25:
        res["warnings"].append(f"thick plate t={t:.1f} mm (check that it is cut from plate, not sawn from bar)")
    if W < 3 * t:
        res["warnings"].append(f"bar-like section: width/thickness = {W / t:.1f}")
    # model-consistency: OCC face area vs exact ring area
    occ_area = sum(face_area(f) for f in faces)
    res["area_check_rel"] = _r(abs(occ_area - a_prof) / max(occ_area, 1e-9), 6)
    res["flags"] = sorted({f["type"] for f in feats})
    res["shape_key"] = _shape_key(res)
    res["_rows"] = _loop_rows(loops, L, W)
    return True


def _features(solid, infos, fmap, partial, a, zmin, zmax, t, tz, sgn, face_area=0.0, large_frac=0.2, large_min=1000.0):
    """Connected components of partial-depth faces -> countersink / counterbore / pocket / engraving / bevel ...
    face_area = area of the larger of the two main faces: a recess whose floor covers a fifth of it AND at least large_min mm2 is a
    stepped plate (large_recess), no counterbore; a counterbore on a small part is a counterbore however big a share of its face it takes."""
    if not partial:
        return []
    emap = ShapeAncestors()
    TopExp.MapShapesAndAncestors_s(solid, TopAbs_EDGE, TopAbs_FACE, emap)
    by_idx = {f.i: f for f in infos}
    parent = {f.i: f.i for f in partial}

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    edge_top = defaultdict(float)      # component root -> length of edges shared with top / bottom faces
    pend = []
    for i in range(1, emap.Extent() + 1):
        e = TopoDS.Edge(emap.FindKey(i))
        if BRep_Tool.Degenerated_s(e):
            continue
        idxs = []
        for fcs in emap.FindFromIndex(i):
            j = fmap.FindIndex(fcs)
            if j not in idxs:
                idxs.append(j)
        pf = [j for j in idxs if j in parent]
        for p, q in zip(pf, pf[1:]):
            ra, rb = find(p), find(q)
            if ra != rb:
                parent[ra] = rb
        if len(pf) == 1 and any(by_idx[j].role in ("top", "bottom") for j in idxs if j != pf[0]):
            pend.append((pf[0], by_idx[[j for j in idxs if j != pf[0] and by_idx[j].role in ("top", "bottom")][0]].role, e))
    comps = defaultdict(list)
    for f in partial:
        comps[find(f.i)].append(f)
    out = []
    from OCP.GCPnts import GCPnts_AbscissaPoint
    for root, fs in comps.items():
        roles = Counter(f.role for f in fs)
        zlo = min(f.zlo for f in fs if len(f.verts)) if any(len(f.verts) for f in fs) else zmin
        zhi = max(f.zhi for f in fs if len(f.verts)) if any(len(f.verts) for f in fs) else zmax
        touch_top = zhi >= zmax - tz
        touch_bot = zlo <= zmin + tz
        edges_len = {"top": 0.0, "bottom": 0.0}
        for pid, side, e in pend:
            if find(pid) == root:
                try:
                    edges_len[side] += GCPnts_AbscissaPoint.Length_s(BRepAdaptor_Curve(e))
                except Exception:
                    pass
        side = "both" if touch_top and touch_bot else ("top" if touch_top else ("bottom" if touch_bot else "inner"))
        if touch_top and not touch_bot:
            depth = zmax - zlo
        elif touch_bot and not touch_top:
            depth = zhi - zmin
        else:
            depth = zhi - zlo
        radii = [f.r for f in fs if f.st in ("cyl", "cone")]
        if roles.get("outside"):
            typ = "raised_pad_or_boss"
        elif roles.get("cone"):
            typ = "countersink" if side == "both" else "conical_recess"
        elif roles.get("tilted"):
            typ = "bevel_chamfer"
        elif roles.get("floor"):
            floor_area = sum(f.area for f in fs if f.role == "floor")
            if side == "both" and face_area > 0 and floor_area >= large_frac * face_area and floor_area >= large_min:
                typ = "large_recess"
            elif side == "both":
                typ = "counterbore"
            else:
                typ = "engraving" if depth <= 1.0 else "pocket"        # <= 1 mm deep: marking / engraving, deeper: pocket
        elif roles.get("other") and len(fs) >= 6:
            typ = "thread_or_complex_surface"
        elif roles.get("cyl_perp") or roles.get("other"):
            typ = "edge_round_fillet"
        elif roles.get("wall_partial"):
            typ = "step_or_notch"
        else:
            typ = "other_partial"
        out.append(dict(type=typ, side=side, depth_mm=_r(depth, 3), faces=len(fs),
                        area_mm2=_r(sum(f.area for f in fs), 2),
                        max_radius_mm=_r(max(radii), 3) if radii else None,
                        outline_len_top_mm=_r(edges_len["top"], 2), outline_len_bottom_mm=_r(edges_len["bottom"], 2)))
    out.sort(key=lambda d: (d["type"], -d["area_mm2"]))
    return out


# ---------------------------------------------------------------------------------------------------------------
# file level
# ---------------------------------------------------------------------------------------------------------------


def solids_of(shape):
    out = []
    e = TopExp_Explorer(shape, TopAbs_SOLID)
    while e.More():
        out.append(TopoDS.Solid(e.Current()))
        e.Next()
    return out


def _merge_key(p):
    """Parts that are the same thing under the same name (a duplicated prototype of the same file) are one row."""
    if p.get("cls") == "flat" and p.get("shape_key"):
        return ("flat", p.get("name"), p["shape_key"], p.get("thickness"))
    return (p.get("cls"), p.get("name"), p.get("subtype"), p.get("reason"), p.get("thickness"), p.get("blank_area_est_mm2"),
            tuple(p.get("extents_mm") or ()), tuple(p.get("bbox_mm") or ()), p.get("bend_count"))


def _merge_identical(parts):
    merged = {}
    out = []
    for p in parts:
        k = _merge_key(p)
        if k in merged:
            merged[k]["instances"] += p["instances"]
        else:
            merged[k] = p
            out.append(p)
    return out


def row_name(stem, product_name, ordinal, n_parts):
    """(name of the row, where it comes from) of part number `ordinal` (1-based, file order) of a file with `n_parts` distinct parts.

    A single-part file is named after the FILE on the disk, always (the calculator's DXF rows are named after the file as well; the
    product name inside a STEP file is mostly a generated id, "product-<uuid>-body 1.0.0.0").  The parts of an assembly are
    "<file> - <product name>" when the product name means something, "<file> - #<n>" otherwise (a name that carries the file name
    already is kept as it is).  The FILE_NAME of the header is the name of the file at the author and is only reported in the header."""
    if n_parts <= 1:
        return stem, "file_name"
    if is_meaningful(product_name):
        tail = product_name.strip()
        if tail.lower().startswith(stem.lower()):
            return tail, "product"
        return f"{stem} {EN_DASH} {tail}", "file_and_product"
    return f"{stem} {EN_DASH} #{ordinal}", "file_and_index"


def analyse_file(path, opts=None, upload_name=None):
    """Analyse one STEP file -> dict (python objects inside the flat parts: use file_to_json() for the worker output)."""
    t0 = time.perf_counter()
    upload_name = upload_name or Path(path).name
    asm = read_step_asm(str(path))
    header = read_header(str(path))
    out = dict(file=upload_name, header=header, read_s=_r(asm["read_s"], 3), occurrences=asm["occurrences"],
               prototypes_raw=len(asm["protos"]), assembly_nodes=asm["assembly_nodes"], max_depth=asm["max_depth"],
               parts=[])
    protos = asm["protos"]
    out["prototypes"] = len(protos)
    stem = Path(upload_name).stem
    for ordinal, p in enumerate(protos, 1):
        nm, src = row_name(stem, p["name"], ordinal, len(protos))
        sols = solids_of(p["shape"])
        if not sols:
            try:
                r = analyse_surface_part(p["shape"], nm, p["instances"], opts)
            except Exception as ex:  # noqa - one bad part never stops the file
                r = dict(name=nm, instances=p["instances"], cls="error", reason=repr(ex)[:300], warnings=[], flags=[])
            r["name_source"] = src
            out["parts"].append(r)
            continue
        for k, s in enumerate(sols):
            n = nm if len(sols) == 1 else f"{nm} [body {k + 1}]"
            try:
                r = analyse_solid(s, n, p["instances"], opts)
            except Exception as ex:  # noqa
                r = dict(name=n, instances=p["instances"], cls="error", reason=repr(ex)[:300], warnings=[], flags=[])
            r["name_source"] = src
            out["parts"].append(r)
    assign_shape_keys(out["parts"])
    out["parts"] = _merge_identical(out["parts"])
    out["total_s"] = _r(time.perf_counter() - t0, 3)
    return out


# ---------------------------------------------------------------------------------------------------------------
# JSON (schema 1; see README.md)
# ---------------------------------------------------------------------------------------------------------------

def loop_segments(l):
    """Exact segments of a loop: ["L",x0,y0,x1,y1] | ["A",x0,y0,xm,ym,x1,y1,cx,cy,r,ccw,sweep_deg] | ["C",cx,cy,r] | ["P",[x,y],...]"""
    segs = []
    for s in l.segs:
        if s.kind == "L":
            segs.append(["L"] + [_r(x) for p in s.pts for x in p])
        elif s.kind == "A":
            c, r, ccw, sw = s.arc()
            segs.append(["A"] + [_r(x) for p in s.pts for x in p] + [_r(c[0]), _r(c[1]), _r(r), bool(ccw), _r(math.degrees(sw), 3)])
        elif s.kind == "C":
            c, r, ccw, sw = s.arc()
            segs.append(["C", _r(c[0]), _r(c[1]), _r(r)])
        else:
            segs.append(["P"] + [[_r(p[0]), _r(p[1])] for p in s.pts])
    return segs


def contour_records(loops, tol):
    """Loops -> contours in the shape of the calculator's PreparedDrawing (id, parent, area, selected, points {x,y}); `outer` added.
    parent = outer loop of the same section face for a hole, -1 for an outer loop."""
    outer_of = {}
    for k, l in enumerate(loops):
        if l.outer:
            outer_of[l.group] = k
    recs = []
    for k, l in enumerate(loops):
        ring = l.ring(tol)
        recs.append({"id": k, "parent": -1 if l.outer else outer_of.get(l.group, -1), "area": _r(l.area(), 4), "outer": bool(l.outer),
                     "selected": True, "points": [{"x": _r(x, 3), "y": _r(y, 3)} for x, y in ring]})
    return recs


def engine_info():
    try:
        from importlib.metadata import version
        ocp = version("cadquery-ocp-novtk")
    except Exception:  # noqa
        ocp = "?"
    import sys
    return {"name": "sheet_step", "version": VERSION, "ocp": ocp, "python": sys.version.split()[0], "numpy": np.__version__}


def file_to_json(r, opts=None):
    """One analysed file -> JSON-serialisable dict of the worker protocol (identical plates carry their geometry once)."""
    opts = opts or {}
    flat_tol = float(opts.get("flatten_tol", 0.02))
    with_geometry = bool(opts.get("geometry", True))
    ent = {"ok": True, "read_s": r["read_s"], "total_s": r["total_s"], "occurrences": r["occurrences"], "prototypes": r["prototypes"],
           "assembly": {"nodes": r["assembly_nodes"], "max_depth": r["max_depth"]}, "header": r["header"], "parts": []}
    seen = {}
    for k, p in enumerate(r["parts"]):
        q = {"index": k, "name": p.get("name"), "name_source": p.get("name_source"), "instances": p["instances"],
             "class": p["cls"], "subtype": p.get("subtype"), "reason": p.get("reason"),
             "thickness_mm": p.get("thickness"), "bbox_mm": p.get("bbox_mm"), "flags": p.get("flags", []),
             "warnings": list(p.get("warnings", [])), "shape_key": p.get("shape_key")}
        if p.get("mirror_of_key"):
            q["mirror_of_key"] = p["mirror_of_key"]
        if p["cls"] == "flat":
            q["stats"] = {k2: p.get(k2) for k2 in ("area_outer_mm2", "area_net_mm2", "outer_perimeter_mm", "hole_count", "loop_count",
                                                    "pierce_count", "cut_length_mm", "holes", "profile_method", "vol_fill",
                                                    "partial_volume_mm3", "seg_kinds", "ring_points", "max_loop_gap_mm")}
            q["stats"]["units_known"] = True
            q["features"] = p.get("features", [])
            if p.get("shape_key") in seen:
                q["same_geometry_as"] = seen[p["shape_key"]]       # identical plate: the geometry is sent once
            elif with_geometry and p.get("loops"):
                seen[p.get("shape_key")] = k
                q["contours"] = contour_records(p["loops"], flat_tol)
                q["segments"] = [{"loop": i, "outer": bool(l.outer), "segs": loop_segments(l)} for i, l in enumerate(p["loops"])]
        elif p["cls"] == "bent":
            q["bend_count"], q["bends"] = p.get("bend_count"), p.get("bends")
            q["blank_area_est_mm2"] = p.get("blank_area_est_mm2")
            q["elongated"] = bool(p.get("elongated"))
            q["thickness_mm"] = p.get("thickness")
            q["bbox_mm"] = p.get("bbox_mm")
        elif p["cls"] == "not_sheet":
            q["extents_mm"] = p.get("extents_mm")
            q["sharp_bend_candidate"] = bool(p.get("sharp_bend_candidate"))
            # why it is no plate: what the flat test rejected on (the calculator shows the reason), and the thickness a sheet would have
            q["flat_reject"] = p.get("flat_reject")
            q["paired_area_frac"] = p.get("paired_area_frac")
            q["sheet_thickness_mm"] = p.get("sheet_t_est")
            if p.get("protrusion_mm") is not None:
                q["protrusion_mm"] = p["protrusion_mm"]
        ent["parts"].append(q)
    return ent


if __name__ == "__main__":
    import argparse
    import json
    ap = argparse.ArgumentParser(description="STEP -> sheet-metal classification + flat laser profile (one file, for debugging; the calculator uses worker.py)")
    ap.add_argument("step")
    ap.add_argument("--json", help="write the full result (with geometry) to this file")
    a = ap.parse_args()
    res = analyse_file(a.step)
    out = file_to_json(res)
    out["id"] = Path(a.step).name
    if a.json:
        with open(a.json, "w", encoding="utf-8") as fh:
            json.dump(out, fh, ensure_ascii=False, allow_nan=False)
    brief = {k: v for k, v in out.items() if k != "parts"}
    brief["parts"] = [{k: v for k, v in p.items() if k not in ("contours", "segments")} for p in out["parts"]]
    print(json.dumps(brief, indent=1, ensure_ascii=False))
