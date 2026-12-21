"""make_fixtures.py - synthetic STEP files with KNOWN geometry for the STEP import tests (own work, no customer data).

    python tests\\step_import\\make_fixtures.py [outdir]     (default: tests\\step_import\\fixtures)

Writes <outdir>\\<case>.step and <outdir>\\expected.json (analytic truth: thickness, areas, cut length, hole count, flags ...).
Needs OCP (cadquery-ocp-novtk, the STEP component of the import runtime). The generated files are committed: the tests of the
C# side (tests\\Step.Import) and of the extractor (test_extractor.py) read them, so the tests do not need this generator.
Cases (the spike of 05.10.2026 validated the same shapes: relative deviation <= 2.4e-6, ellipse 4.2e-5):
  p1_plate_holes     200x100x10 plate, corner radius 10, holes d17 and d13           flat
  p2_slot_rect_tri   150x90x6 plate: obround slot, rectangle and triangle cut-outs    flat
  p3_countersink     60x60x8, d9 hole with a 90-degree countersink d20                flat, flag countersink
  p4_pocket          80x50x10, blind pocket 30x20 (not a hole) + d10 through hole     flat, flag pocket
  p5_engraving       100x60x5 with two 0.4 mm deep grooves                            flat, flag engraving
  p6_chamfer         120x70x8 with 2x2 chamfers on the top edges                      flat, flag bevel_chamfer
  p7_ellipse         120x80x4 with an elliptical cut-out (B-spline / ellipse edge)    flat
  p8_counterbore     60x60x10, d16 counterbore 4 deep over a d9 hole                  flat, flag counterbore
  p9_washer          d60 disc with d20 hole, 5 mm                                     flat (circles)
  p10_rotated        the plate of p1 turned about an oblique axis in 3D space          flat, same numbers as p1
  f1_face_2d         planar face 80x40 with one hole d10, no thickness (surface model) flat, subtype surface_face
  b1_bent_L          60 + 40 legs, t=3, inner radius 4, width 50                      bent
  n1_block           50x50x40 block                                                    not_sheet
  n2_square_bar      500x8x8 bar                                                       not_sheet
  n3_thick           200x100x60 slab (thicker than 40 mm)                              not_sheet
  n4_round_tube      D40x3, length 300                                                 not_sheet (tube)
  n5_rhs             60x40x3 rectangular tube, length 300                              not_sheet (tube)
  a1_nested_assembly TopAsm -> 2 x SubAsm -> [PlateA x1, PlateB x3] + PlateA x1          A: 3, B: 6
  a2_mirror_pair     BracketL x2 + BracketR (mirrored L, own prototype) x1 + CopyL x3  L and CopyL share a shape, R is its mirror
  p11_L_plate        asymmetric L plate 5 mm as modelled (z up)                          flat, profile = the L as drawn
  p12_L_flipped      the same plate turned over (x axis, 180 degrees)                    flat, profile = the mirror image of the L
  p13_L_oblique_far  the same plate tilted about an oblique axis, 1e5 mm from the origin flat, profile by the viewing-side rule
  a3_mirror_pair_groove  PlateL with a 0.4 mm groove on its bottom face + PlateR (plain, mirrored)  still a mirror pair
  a4_generated_names two plates with generated product names ("product-<uuid>-body 1.0.0.0") + Bracket-A  rows "<file> - #1", "<file> - #2", "<file> - Bracket-A"
"""
import contextlib
import json
import math
import os
import sys

from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox, BRepPrimAPI_MakeCylinder, BRepPrimAPI_MakeCone, BRepPrimAPI_MakePrism
from OCP.BRepAlgoAPI import BRepAlgoAPI_Cut, BRepAlgoAPI_Fuse, BRepAlgoAPI_Common
from OCP.BRepFilletAPI import BRepFilletAPI_MakeFillet, BRepFilletAPI_MakeChamfer
from OCP.BRepBuilderAPI import BRepBuilderAPI_Transform, BRepBuilderAPI_MakeWire, BRepBuilderAPI_MakeEdge, BRepBuilderAPI_MakeFace
from OCP.gp import gp_Pnt, gp_Ax2, gp_Dir, gp_Trsf, gp_Vec, gp_Ax1, gp_Elips, gp_Circ
from OCP.TopExp import TopExp_Explorer
from OCP.TopAbs import TopAbs_EDGE
from OCP.TopoDS import TopoDS
from OCP.BRepAdaptor import BRepAdaptor_Curve
from OCP.GeomAbs import GeomAbs_Line
from OCP.STEPControl import STEPControl_Writer, STEPControl_AsIs
from OCP.STEPCAFControl import STEPCAFControl_Writer
from OCP.TDocStd import TDocStd_Document
from OCP.TCollection import TCollection_ExtendedString
from OCP.XCAFDoc import XCAFDoc_DocumentTool
from OCP.TDataStd import TDataStd_Name
from OCP.TopLoc import TopLoc_Location
from OCP.ShapeUpgrade import ShapeUpgrade_UnifySameDomain


def box(x, y, z):
    return BRepPrimAPI_MakeBox(gp_Pnt(0, 0, 0), x, y, z).Shape()


def cyl(x, y, z0, r, h, d=(0, 0, 1)):
    return BRepPrimAPI_MakeCylinder(gp_Ax2(gp_Pnt(x, y, z0), gp_Dir(*d)), r, h).Shape()


def cut(a, b):
    return BRepAlgoAPI_Cut(a, b).Shape()


def fuse(a, b):
    return BRepAlgoAPI_Fuse(a, b).Shape()


def moved(shape, dx=0.0, dy=0.0, dz=0.0):
    t = gp_Trsf()
    t.SetTranslation(gp_Vec(dx, dy, dz))
    return BRepBuilderAPI_Transform(shape, t, True).Shape()


def fillet_vertical(s, r):
    mk = BRepFilletAPI_MakeFillet(s)
    e = TopExp_Explorer(s, TopAbs_EDGE)
    while e.More():
        ed = TopoDS.Edge(e.Current())
        c = BRepAdaptor_Curve(ed)
        if c.GetType() == GeomAbs_Line:
            d = c.Line().Direction()
            if abs(d.Z()) > 0.999:
                mk.Add(r, ed)
        e.Next()
    return mk.Shape()


@contextlib.contextmanager
def quiet_stdout():
    """OpenCascade prints a transfer report to the C stdout of the process on every write: keep it out of the test output."""
    sys.stdout.flush()
    saved = os.dup(1)
    try:
        devnull = os.open(os.devnull, os.O_WRONLY)
        os.dup2(devnull, 1)
        os.close(devnull)
        yield
    finally:
        try:                                    # OCCT's C stdio buffer must be written (to the null device) before fd 1 is restored
            import ctypes
            ctypes.CDLL("ucrtbase").fflush(None)
        except (OSError, AttributeError):
            pass
        os.dup2(saved, 1)
        os.close(saved)


def write_step(shape, path):
    with quiet_stdout():
        w = STEPControl_Writer()
        w.Transfer(shape, STEPControl_AsIs)
        assert w.Write(path) == 1


def polygon_face(pts):
    mk = BRepBuilderAPI_MakeWire()
    n = len(pts)
    for i in range(n):
        a, b = pts[i], pts[(i + 1) % n]
        mk.Add(BRepBuilderAPI_MakeEdge(gp_Pnt(a[0], a[1], 0), gp_Pnt(b[0], b[1], 0)).Edge())
    return BRepBuilderAPI_MakeFace(mk.Wire()).Face()


def polygon_prism(pts, h):
    return BRepPrimAPI_MakePrism(polygon_face(pts), gp_Vec(0, 0, h)).Shape()


def plate_p1():
    s = fillet_vertical(box(200, 100, 10), 10)
    s = cut(s, cyl(170, 50, -1, 8.5, 12))
    return cut(s, cyl(122, 20, -1, 6.5, 12))


P1_AOUT = 200 * 100 - (4 - math.pi) * 100
P1_HOLES = math.pi * 8.5 ** 2 + math.pi * 6.5 ** 2
P1_PERIM = 2 * (200 + 100) - 8 * 10 + 2 * math.pi * 10
P1_CUT = P1_PERIM + 2 * math.pi * 8.5 + 2 * math.pi * 6.5


def L_points():
    return [(0, 0), (100, 0), (100, 30), (30, 30), (30, 80), (0, 80)]


def rotated(shape, axis, deg, origin=(0, 0, 0)):
    t = gp_Trsf()
    t.SetRotation(gp_Ax1(gp_Pnt(*origin), gp_Dir(*axis)), math.radians(deg))
    return BRepBuilderAPI_Transform(shape, t, True).Shape()


def mirrored_x(shape):
    """The mirror image of a shape in the plane x = 0 (a left plate becomes its right twin)."""
    t = gp_Trsf()
    t.SetMirror(gp_Ax2(gp_Pnt(0, 0, 0), gp_Dir(1, 0, 0)))
    return BRepBuilderAPI_Transform(shape, t, True).Shape()


def l_plate_trsf(kind):
    """Rigid motions of the asymmetric L plate (z up as modelled) used by the viewing-side tests: the plate as modelled, turned over,
    turned in its plane, standing on an edge, and tilted about an oblique axis and moved 1e5 mm from the origin."""
    t = gp_Trsf()
    if kind == "as_modelled":
        return t
    if kind == "flipped":                                 # turned over about the x axis: the bottom face now looks up
        t.SetRotation(gp_Ax1(gp_Pnt(0, 0, 0), gp_Dir(1, 0, 0)), math.pi)
    elif kind == "flipped_y":
        t.SetRotation(gp_Ax1(gp_Pnt(0, 0, 0), gp_Dir(0, 1, 0)), math.pi)
    elif kind == "turned_90":                             # turned in its own plane
        t.SetRotation(gp_Ax1(gp_Pnt(0, 0, 0), gp_Dir(0, 0, 1)), math.radians(90))
    elif kind == "turned_37":
        t.SetRotation(gp_Ax1(gp_Pnt(50, 40, 0), gp_Dir(0, 0, 1)), math.radians(37))
    elif kind == "standing_x":                            # the plate normal along -y / +y
        t.SetRotation(gp_Ax1(gp_Pnt(0, 0, 0), gp_Dir(1, 0, 0)), math.radians(90))
    elif kind == "standing_y":                            # the plate normal along x
        t.SetRotation(gp_Ax1(gp_Pnt(0, 0, 0), gp_Dir(0, 1, 0)), math.radians(90))
    elif kind == "oblique":
        t.SetRotation(gp_Ax1(gp_Pnt(10, 20, 30), gp_Dir(1, 1, 1)), math.radians(37))
    elif kind == "oblique_far":                           # as "oblique", then 1e5 mm away from the origin
        t.SetRotation(gp_Ax1(gp_Pnt(10, 20, 30), gp_Dir(1, 1, 1)), math.radians(37))
        t2 = gp_Trsf()
        t2.SetTranslation(gp_Vec(100000, -50000, 20000))
        t = t2.Multiplied(t)
    else:
        raise ValueError(kind)
    return t


def l_plate_vertices(trsf):
    """The six corners of the L polygon on the bottom face (z = 0) of the plate after the motion, as plain triples (the truth of the tests)."""
    out = []
    for x, y in L_points():
        p = gp_Pnt(x, y, 0).Transformed(trsf)
        out.append([p.X(), p.Y(), p.Z()])
    return out


def l_plate_normal(trsf):
    d = gp_Dir(0, 0, 1).Transformed(trsf)
    return [d.X(), d.Y(), d.Z()]


def write_assembly(path, items, spacing=200.0, top_name="Asm"):
    """Writes a STEP assembly of named solids (each its own prototype, once): items = [(shape, name), ...]."""
    doc = TDocStd_Document(TCollection_ExtendedString("XmlOcaf"))
    st = XCAFDoc_DocumentTool.ShapeTool_s(doc.Main())
    labs = []
    for shape, name in items:
        lab = st.AddShape(shape, False)
        TDataStd_Name.Set_s(lab, TCollection_ExtendedString(name))
        labs.append(lab)
    top = st.NewShape()
    for i, lab in enumerate(labs):
        t = gp_Trsf()
        t.SetTranslation(gp_Vec(i * spacing, 0, 0))
        st.AddComponent(top, lab, TopLoc_Location(t))
    TDataStd_Name.Set_s(top, TCollection_ExtendedString(top_name))
    st.UpdateAssemblies()
    with quiet_stdout():
        w = STEPCAFControl_Writer()
        w.SetNameMode(True)
        w.Transfer(doc, STEPControl_AsIs)
        assert w.Write(path) == 1


def L_plate(groove=None):
    """The L plate (5 mm, z 0..5) with an optional 0.4 mm deep marking groove 30 x 6 on the bottom ("bottom") or the top ("top") face."""
    plate = polygon_prism(L_points(), 5)
    if groove == "bottom":
        plate = cut(plate, moved(box(30, 6, 1), 10, 10, -0.6))
    elif groove == "top":
        plate = cut(plate, moved(box(30, 6, 1), 10, 10, 5 - 0.4))
    return plate


GENERATED_NAME_1 = "product-3f2504e0-4f89-11d3-9a0c-0305e82c3301-body 1.0.0.0"
GENERATED_NAME_2 = "product-9b2c1d7a-5e43-4a0e-8f61-2d5b7c9e0a14-body 1.0.0.0"


def make_a4(out):
    """The customers' CAD names every part "product-<uuid>-body 1.0.0.0": such a name is no name of the part, the row is named after the file
    ("a4_generated_names - #1"); a real product name is kept after the file name ("a4_generated_names - Bracket-A")."""
    write_assembly(f"{out}/a4_generated_names.step", [(cut(box(120, 60, 6), cyl(30, 30, -1, 8, 8)), GENERATED_NAME_1), (box(90, 40, 4), GENERATED_NAME_2),
                                                      (box(80, 50, 5), "Bracket-A")], top_name="NamesAsm")
    return dict(cls="assembly", occurrences=3, instances={"#1": 1, "#2": 1, "Bracket-A": 1}, thickness={"#1": 6, "#2": 4, "Bracket-A": 5},
                names=["a4_generated_names \u2013 #1", "a4_generated_names \u2013 #2", "a4_generated_names \u2013 Bracket-A"])


def make_all(out):
    exp = {}
    os.makedirs(out, exist_ok=True)

    write_step(plate_p1(), f"{out}/p1_plate_holes.step")
    exp["p1_plate_holes"] = dict(cls="flat", thickness=10, area_outer=P1_AOUT, area_net=P1_AOUT - P1_HOLES, holes=2,
                                 perimeter=P1_PERIM, cut=P1_CUT, bbox=[200, 100])

    s = box(150, 90, 6)
    slot = fuse(fuse(box(28, 12, 8), cyl(0, 6, -1, 6, 8)), cyl(28, 6, -1, 6, 8))
    s = cut(s, moved(slot, 30, 20, -1))
    s = cut(s, moved(box(30, 20, 8), 90, 50, -1))
    s = cut(s, moved(polygon_prism([(0, 0), (20, 0), (10, 15)], 8), 40, 55, -1))
    write_step(s, f"{out}/p2_slot_rect_tri.step")
    A_slot = 28 * 12 + math.pi * 36
    L_tri = 20 + 2 * math.hypot(10, 15)
    exp["p2_slot_rect_tri"] = dict(cls="flat", thickness=6, area_outer=150 * 90, area_net=150 * 90 - A_slot - 600 - 150, holes=3,
                                   perimeter=480, cut=480 + (2 * 28 + 2 * math.pi * 6) + 100 + L_tri, bbox=[150, 90])

    s = cut(box(60, 60, 8), cyl(30, 30, -1, 4.5, 10))
    s = cut(s, BRepPrimAPI_MakeCone(gp_Ax2(gp_Pnt(30, 30, 8 - 5.5), gp_Dir(0, 0, 1)), 4.5, 10, 5.5).Shape())
    write_step(s, f"{out}/p3_countersink.step")
    exp["p3_countersink"] = dict(cls="flat", thickness=8, area_outer=3600, area_net=3600 - math.pi * 4.5 ** 2, holes=1,
                                 flags=["countersink"], perimeter=240, cut=240 + 2 * math.pi * 4.5, bbox=[60, 60])

    s = cut(box(80, 50, 10), moved(box(30, 20, 5), 10, 15, 6))
    s = cut(s, cyl(60, 25, -1, 5, 12))
    write_step(s, f"{out}/p4_pocket.step")
    exp["p4_pocket"] = dict(cls="flat", thickness=10, area_outer=4000, area_net=4000 - math.pi * 25, holes=1, flags=["pocket"],
                            perimeter=260, cut=260 + 2 * math.pi * 5, bbox=[80, 50])

    s = box(100, 60, 5)
    for (x, y) in ((20, 20), (20, 35)):
        s = cut(s, moved(box(40, 1.5, 1), x, y, 5 - 0.4))
    write_step(s, f"{out}/p5_engraving.step")
    exp["p5_engraving"] = dict(cls="flat", thickness=5, area_outer=6000, area_net=6000, holes=0, flags=["engraving"],
                               perimeter=320, cut=320, bbox=[100, 60])

    s = box(120, 70, 8)
    mk = BRepFilletAPI_MakeChamfer(s)
    e = TopExp_Explorer(s, TopAbs_EDGE)
    top_edges = []
    while e.More():
        ed = TopoDS.Edge(e.Current())
        c = BRepAdaptor_Curve(ed)
        a, b = c.Value(c.FirstParameter()), c.Value(c.LastParameter())
        if abs(a.Z() - 8) < 1e-6 and abs(b.Z() - 8) < 1e-6:
            top_edges.append(ed)
        e.Next()
    for ed in top_edges:
        mk.Add(2.0, ed)
    write_step(mk.Shape(), f"{out}/p6_chamfer.step")
    exp["p6_chamfer"] = dict(cls="flat", thickness=8, area_outer=120 * 70, area_net=120 * 70, holes=0, flags=["bevel_chamfer"],
                             perimeter=380, cut=380, bbox=[120, 70])

    el = BRepBuilderAPI_MakeEdge(gp_Elips(gp_Ax2(gp_Pnt(60, 40, -1), gp_Dir(0, 0, 1)), 20, 12)).Edge()
    f = BRepBuilderAPI_MakeFace(BRepBuilderAPI_MakeWire(el).Wire()).Face()
    s = cut(box(120, 80, 4), BRepPrimAPI_MakePrism(f, gp_Vec(0, 0, 6)).Shape())
    write_step(s, f"{out}/p7_ellipse.step")
    h = ((20 - 12) / (20 + 12)) ** 2
    Pe = math.pi * (20 + 12) * (1 + 3 * h / (10 + math.sqrt(4 - 3 * h)))
    exp["p7_ellipse"] = dict(cls="flat", thickness=4, area_outer=9600, area_net=9600 - math.pi * 20 * 12, holes=1,
                             perimeter=400, cut=400 + Pe, bbox=[120, 80])

    s = cut(box(60, 60, 10), cyl(30, 30, -1, 4.5, 12))
    s = cut(s, cyl(30, 30, 6, 8, 5))
    write_step(s, f"{out}/p8_counterbore.step")
    exp["p8_counterbore"] = dict(cls="flat", thickness=10, area_outer=3600, area_net=3600 - math.pi * 4.5 ** 2, holes=1,
                                 flags=["counterbore"], perimeter=240, cut=240 + 2 * math.pi * 4.5, bbox=[60, 60])

    write_step(cut(cyl(0, 0, 0, 30, 5), cyl(0, 0, -1, 10, 7)), f"{out}/p9_washer.step")
    exp["p9_washer"] = dict(cls="flat", thickness=5, area_outer=math.pi * 900, area_net=math.pi * 800, holes=1,
                            perimeter=2 * math.pi * 30, cut=2 * math.pi * 40, bbox=[60, 60])

    # the plate of p1 turned about an oblique axis (37 degrees) and moved: the analysis must not depend on the orientation in space
    t = gp_Trsf()
    t.SetRotation(gp_Ax1(gp_Pnt(10, 20, 30), gp_Dir(1, 1, 1)), math.radians(37))
    rot = BRepBuilderAPI_Transform(plate_p1(), t, True).Shape()
    write_step(moved(rot, 500, -300, 120), f"{out}/p10_rotated.step")
    exp["p10_rotated"] = dict(exp["p1_plate_holes"])

    # a planar face without thickness (surface model): 80x40 with a d10 hole
    face_outer = polygon_face([(0, 0), (80, 0), (80, 40), (0, 40)])
    hole = BRepBuilderAPI_MakeWire(BRepBuilderAPI_MakeEdge(gp_Circ(gp_Ax2(gp_Pnt(40, 20, 0), gp_Dir(0, 0, -1)), 5)).Edge()).Wire()
    mkf = BRepBuilderAPI_MakeFace(face_outer)
    mkf.Add(hole)
    write_step(mkf.Face(), f"{out}/f1_face_2d.step")
    exp["f1_face_2d"] = dict(cls="flat", subtype="surface_face", area_outer=3200, area_net=3200 - math.pi * 25, holes=1,
                             perimeter=240, cut=240 + 2 * math.pi * 5, bbox=[80, 40])

    # bent L: 60 + 40 legs, t = 3, inner radius 4, width 50
    r_in, t_, w = 4.0, 3.0, 50.0
    L1, L2 = 60.0, 40.0
    cx, cz = L1, t_ + r_in
    ring = cut(BRepPrimAPI_MakeCylinder(gp_Ax2(gp_Pnt(cx, 0, cz), gp_Dir(0, 1, 0)), r_in + t_, w).Shape(),
               BRepPrimAPI_MakeCylinder(gp_Ax2(gp_Pnt(cx, -1, cz), gp_Dir(0, 1, 0)), r_in, w + 2).Shape())
    q = BRepPrimAPI_MakeBox(gp_Pnt(cx, -1, cz - (r_in + t_) - 1), r_in + t_ + 1, w + 2, (r_in + t_) + 1).Shape()
    quarter = BRepAlgoAPI_Common(ring, q).Shape()
    leg1 = BRepPrimAPI_MakeBox(gp_Pnt(0, 0, 0), L1, w, t_).Shape()
    leg2 = BRepPrimAPI_MakeBox(gp_Pnt(cx + r_in, 0, cz), t_, w, L2).Shape()
    u = ShapeUpgrade_UnifySameDomain(fuse(fuse(leg1, quarter), leg2), True, True, False)
    u.Build()
    write_step(u.Shape(), f"{out}/b1_bent_L.step")
    blank = (L1 + L2) * w + (math.pi / 2 * (r_in + t_ / 2)) * w
    exp["b1_bent_L"] = dict(cls="bent", thickness=t_, bends=1, r_in=r_in, blank_area_lo=(L1 + L2) * w, blank_area_hi=blank * 1.05)

    write_step(box(50, 50, 40), f"{out}/n1_block.step")
    exp["n1_block"] = dict(cls="not_sheet", extents=[50.0, 50.0, 40.0])
    write_step(box(500, 8, 8), f"{out}/n2_square_bar.step")
    exp["n2_square_bar"] = dict(cls="not_sheet", extents=[500.0, 8.0, 8.0])
    write_step(box(200, 100, 60), f"{out}/n3_thick.step")
    exp["n3_thick"] = dict(cls="not_sheet", extents=[200.0, 100.0, 60.0])
    write_step(cut(cyl(0, 0, 0, 20, 300), cyl(0, 0, -1, 17, 302)), f"{out}/n4_round_tube.step")
    exp["n4_round_tube"] = dict(cls="not_sheet", subtype="elongated(profile_or_tube_or_bar)", extents=[300.0, 40.0, 40.0])
    rhs = fillet_vertical(box(60, 40, 300), 6)
    inn = moved(fillet_vertical(box(54, 34, 302), 3), 3, 3, -1)
    write_step(cut(rhs, inn), f"{out}/n5_rhs.step")
    exp["n5_rhs"] = dict(cls="not_sheet", subtype="tube_closed_section", extents=[300.0, 60.0, 40.0])

    # assemblies (names, nested instance counts)
    def new_doc():
        doc = TDocStd_Document(TCollection_ExtendedString("XmlOcaf"))
        return doc, XCAFDoc_DocumentTool.ShapeTool_s(doc.Main())

    def named(st, shape, name):
        lab = st.AddShape(shape, False)
        TDataStd_Name.Set_s(lab, TCollection_ExtendedString(name))
        return lab

    def write_doc(doc, path):
        w_ = STEPCAFControl_Writer()
        w_.SetNameMode(True)
        w_.Transfer(doc, STEPControl_AsIs)
        assert w_.Write(path) == 1

    doc, st = new_doc()
    la = named(st, fillet_vertical(box(100, 50, 5), 5), "PlateA")
    lb = named(st, cut(box(80, 40, 8), cyl(40, 20, -1, 6, 10)), "PlateB")
    sub = st.NewShape()
    for lab, k in ((la, 1), (lb, 3)):
        for i in range(k):
            t = gp_Trsf()
            t.SetTranslation(gp_Vec(i * 120, 0, 0))
            st.AddComponent(sub, lab, TopLoc_Location(t))
    TDataStd_Name.Set_s(sub, TCollection_ExtendedString("SubAsm"))
    top = st.NewShape()
    for i in range(2):
        t = gp_Trsf()
        t.SetTranslation(gp_Vec(0, i * 300, 0))
        st.AddComponent(top, sub, TopLoc_Location(t))
    t = gp_Trsf()
    t.SetTranslation(gp_Vec(0, 700, 0))
    st.AddComponent(top, la, TopLoc_Location(t))
    TDataStd_Name.Set_s(top, TCollection_ExtendedString("TopAsm"))
    st.UpdateAssemblies()
    write_doc(doc, f"{out}/a1_nested_assembly.step")
    exp["a1_nested_assembly"] = dict(cls="assembly", occurrences=9, instances={"PlateA": 3, "PlateB": 6},
                                     thickness={"PlateA": 5, "PlateB": 8})

    # mirror pair: an L-shaped plate, its mirror image (own prototype) and a copy under another name
    doc, st = new_doc()
    left = polygon_prism(L_points(), 5)
    t = gp_Trsf()
    t.SetMirror(gp_Ax2(gp_Pnt(0, 0, 0), gp_Dir(1, 0, 0)))
    right = BRepBuilderAPI_Transform(left, t, True).Shape()
    ll = named(st, left, "BracketL")
    lr = named(st, right, "BracketR")
    lc = named(st, moved(left, 10, 10, 0), "CopyL")
    top = st.NewShape()
    for lab, k in ((ll, 2), (lr, 1), (lc, 3)):
        for i in range(k):
            t = gp_Trsf()
            t.SetTranslation(gp_Vec(i * 150, lab.Tag() * 10, 0))
            st.AddComponent(top, lab, TopLoc_Location(t))
    TDataStd_Name.Set_s(top, TCollection_ExtendedString("MirrorAsm"))
    st.UpdateAssemblies()
    write_doc(doc, f"{out}/a2_mirror_pair.step")
    area_L = 100 * 30 + 30 * 50
    exp["a2_mirror_pair"] = dict(cls="assembly", occurrences=6, instances={"BracketL": 2, "BracketR": 1, "CopyL": 3},
                                 thickness={"BracketL": 5, "BracketR": 5, "CopyL": 5}, area_net=area_L,
                                 same_shape=[["BracketL", "CopyL"]], mirror_pair=["BracketL", "BracketR"])

    # viewing side: the asymmetric L plate (area 4500, perimeter 360) as modelled, turned over and tilted far from the origin; the profile is
    # always the view from the face whose outward normal points up (+z first, then +y, then +x), so "as_modelled" is the L as drawn,
    # "flipped" its mirror image, "oblique_far" whatever that rule gives (the truth is the corners in space: l_plate_vertices)
    for case, kind in (("p11_L_plate", "as_modelled"), ("p12_L_flipped", "flipped"), ("p13_L_oblique_far", "oblique_far")):
        trsf = l_plate_trsf(kind)
        write_step(BRepBuilderAPI_Transform(L_plate(), trsf, True).Shape(), f"{out}/{case}.step")
        exp[case] = dict(cls="flat", thickness=5, area_outer=4500, area_net=4500, holes=0, perimeter=360, cut=360, bbox=[100, 80],
                         corners_3d=l_plate_vertices(trsf), normal_3d=l_plate_normal(trsf))

    # a left / right pair whose left plate has a marking groove on one face: the smaller face used to become the reference face of the
    # left plate only, so the pair lost its handedness; now both are viewed from the same side and stay mirror twins
    write_assembly(f"{out}/a3_mirror_pair_groove.step", [(L_plate("bottom"), "PlateL"), (mirrored_x(L_plate()), "PlateR")], top_name="GrooveAsm")
    exp["a3_mirror_pair_groove"] = dict(cls="assembly", occurrences=2, instances={"PlateL": 1, "PlateR": 1}, thickness={"PlateL": 5, "PlateR": 5},
                                        area_net=4500, mirror_pair=["PlateL", "PlateR"])

    exp["a4_generated_names"] = make_a4(out)

    with open(f"{out}/expected.json", "w", encoding="utf-8") as fh:
        json.dump(exp, fh, indent=1)
    return exp


if __name__ == "__main__":
    target = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "fixtures")
    make_all(target)
    print("written", target)
