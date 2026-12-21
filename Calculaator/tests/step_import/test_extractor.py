"""Tests of the STEP extractor (tools\\step_import\\sheet_step.py) and of its batch worker (worker.py) on the synthetic fixtures
of tests\\step_import\\fixtures (analytic truth in expected.json).  They need OCP (cadquery-ocp-novtk) and numpy: without them every
test is skipped with the reason (the suite stays green on a computer without the STEP component).

    python -m unittest discover -s tests\\step_import -q          (run from the repository root, with the python of the import runtime)
"""
import json
import math
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
TOOLS = ROOT / "tools" / "step_import"
FX = HERE / "fixtures"
sys.path.insert(0, str(TOOLS))

try:
    import OCP  # noqa: F401
    import numpy  # noqa: F401
    import sheet_step as ss
    MISSING = ""
except ImportError as ex:  # the STEP component is optional
    ss = None
    MISSING = f"STEP component not installed ({ex})"

EXPECTED = json.loads((FX / "expected.json").read_text(encoding="utf-8"))
_CACHE = {}


def analyse(name):
    if name not in _CACHE:
        _CACHE[name] = ss.file_to_json(ss.analyse_file(str(FX / f"{name}.step")))
    return _CACHE[name]


def part(name, which=0):
    return analyse(name)["parts"][which]


def tail(part_name):
    """The part name of the row name of an assembly part: "<file> - <part>"."""
    return part_name.split(" – ", 1)[-1]


def part_named(name, part_name):
    return next(p for p in analyse(name)["parts"] if tail(p["name"]) == part_name)


def rel(a, b):
    return abs(a - b) / max(abs(b), 1e-9)


@unittest.skipIf(ss is None, MISSING)
class FlatPlates(unittest.TestCase):
    def test_all_flat_fixtures_match_the_analytic_truth(self):
        checked = 0
        for name, e in EXPECTED.items():
            if e["cls"] != "flat" or e.get("subtype") == "surface_face":
                continue
            with self.subTest(name):
                p = part(name)
                s = p["stats"]
                self.assertEqual(p["class"], "flat", p.get("reason"))
                self.assertAlmostEqual(p["thickness_mm"], e["thickness"], places=3)
                self.assertLess(rel(s["area_outer_mm2"], e["area_outer"]), 1e-4)
                self.assertLess(rel(s["area_net_mm2"], e["area_net"]), 1e-4)
                self.assertLess(rel(s["cut_length_mm"], e["cut"]), 1e-4)
                self.assertEqual(s["hole_count"], e["holes"])
                self.assertEqual(s["pierce_count"], e["holes"] + 1)
                self.assertEqual(sorted(p["bbox_mm"][:2], reverse=True), [float(x) for x in e["bbox"]])
                self.assertEqual(p["flags"], e.get("flags", []))
                self.assertEqual(p["instances"], 1)
                self.assertEqual(p["name"], name)                      # the name of the file when the STEP carries no product name
                checked += 1
        self.assertGreaterEqual(checked, 9)

    def test_plate_turned_in_space_gives_the_same_profile(self):
        a, b = part("p1_plate_holes"), part("p10_rotated")
        self.assertEqual(a["shape_key"], b["shape_key"])
        self.assertAlmostEqual(a["stats"]["area_net_mm2"], b["stats"]["area_net_mm2"], places=2)
        self.assertEqual(sorted(b["bbox_mm"][:2], reverse=True), [200.0, 100.0])

    def test_arcs_and_circles_are_kept_as_exact_segments(self):
        p = part("p1_plate_holes")
        self.assertEqual(p["stats"]["seg_kinds"], {"L": 4, "A": 4, "C": 2})
        outer = next(g for g in p["segments"] if g["outer"])
        arcs = [s for s in outer["segs"] if s[0] == "A"]
        self.assertEqual(len(arcs), 4)
        for a in arcs:                                                 # centre, radius 10, quarter turn
            self.assertAlmostEqual(a[9], 10.0, places=3)
            self.assertAlmostEqual(a[11], 90.0, places=2)
        circles = sorted(s[3] for g in p["segments"] if not g["outer"] for s in g["segs"] if s[0] == "C")
        self.assertEqual(circles, [6.5, 8.5])

    def test_contours_have_the_prepared_drawing_shape_and_exact_extents(self):
        p = part("p1_plate_holes")
        cs = p["contours"]
        self.assertEqual([c["parent"] for c in cs], [-1, 0, 0])
        self.assertEqual([c["outer"] for c in cs], [True, False, False])
        xs = [pt["x"] for pt in cs[0]["points"]]
        ys = [pt["y"] for pt in cs[0]["points"]]
        self.assertAlmostEqual(min(xs), 0.0, places=3)
        self.assertAlmostEqual(min(ys), 0.0, places=3)
        self.assertAlmostEqual(max(xs), 200.0, places=3)
        self.assertAlmostEqual(max(ys), 100.0, places=3)
        # the corner arcs reach the box with a vertex at their ends (quadrant points are vertices as in the DXF reader)
        washer = part("p9_washer")["contours"][0]["points"]
        self.assertAlmostEqual(max(q["x"] for q in washer) - min(q["x"] for q in washer), 60.0, places=3)
        self.assertAlmostEqual(max(q["y"] for q in washer) - min(q["y"] for q in washer), 60.0, places=3)

    def test_flattened_rings_keep_the_chord_error_of_0_02_mm(self):
        hole = part("p1_plate_holes")["contours"][1]
        pts = [(q["x"], q["y"]) for q in hole["points"]]
        cx, cy = sum(x for x, _ in pts) / len(pts), sum(y for _, y in pts) / len(pts)
        r = math.hypot(pts[0][0] - cx, pts[0][1] - cy)
        worst = 0.0
        for (x0, y0), (x1, y1) in zip(pts, pts[1:] + pts[:1]):
            chord = math.hypot(x1 - x0, y1 - y0)
            worst = max(worst, r - math.sqrt(max(r * r - chord * chord / 4, 0.0)))
        self.assertLessEqual(worst, 0.0201)
        self.assertGreater(len(pts), 20)

    def test_ellipse_is_flattened_within_the_chord_tolerance(self):
        p = part("p7_ellipse")
        self.assertEqual(p["stats"]["seg_kinds"].get("P", 0) + p["stats"]["seg_kinds"].get("A", 0) >= 1, True)
        self.assertLess(rel(p["stats"]["area_net_mm2"], EXPECTED["p7_ellipse"]["area_net"]), 1e-4)

    def test_partial_depth_features_are_reported_not_cut(self):
        pocket = part("p4_pocket")
        self.assertEqual(pocket["stats"]["hole_count"], 1)             # the blind pocket is material, only the d10 hole is cut
        self.assertEqual([f["type"] for f in pocket["features"]], ["pocket"])
        self.assertAlmostEqual(pocket["features"][0]["depth_mm"], 4.0, places=2)
        csk = part("p3_countersink")
        self.assertEqual(csk["stats"]["holes"][0]["kind"], "circle")
        self.assertAlmostEqual(csk["stats"]["holes"][0]["diameter"], 9.0, places=2)   # the through hole, not the countersink
        self.assertEqual([f["type"] for f in part("p5_engraving")["features"]], ["engraving", "engraving"])   # two grooves

    def test_surface_model_is_a_flat_part_without_thickness(self):
        p = part("f1_face_2d")
        e = EXPECTED["f1_face_2d"]
        self.assertEqual((p["class"], p["subtype"]), ("flat", "surface_face"))
        self.assertIsNone(p["thickness_mm"])
        self.assertLess(rel(p["stats"]["area_net_mm2"], e["area_net"]), 1e-4)
        self.assertEqual(p["stats"]["hole_count"], 1)


@unittest.skipIf(ss is None, MISSING)
class OtherClasses(unittest.TestCase):
    def test_bent_bracket_is_not_flat(self):
        p = part("b1_bent_L")
        e = EXPECTED["b1_bent_L"]
        self.assertEqual(p["class"], "bent")
        self.assertAlmostEqual(p["thickness_mm"], e["thickness"], places=2)
        self.assertEqual(p["bend_count"], 1)
        self.assertAlmostEqual(p["bends"][0]["r_in"], e["r_in"], places=2)
        self.assertGreaterEqual(p["blank_area_est_mm2"], e["blank_area_lo"] * 0.99)
        self.assertLessEqual(p["blank_area_est_mm2"], e["blank_area_hi"])
        self.assertNotIn("contours", p)

    def test_tubes_bars_and_blocks_are_not_sheet(self):
        for name in ("n1_block", "n2_square_bar", "n3_thick", "n4_round_tube", "n5_rhs"):
            with self.subTest(name):
                p = part(name)
                self.assertEqual(p["class"], "not_sheet", p.get("reason"))
                self.assertNotIn("contours", p)
                if "subtype" in EXPECTED[name]:
                    self.assertEqual(p["subtype"], EXPECTED[name]["subtype"])
                # the size of the part along its principal axes (a round tube has no vertices but a seam: the edge points give it)
                for got, want in zip(p["extents_mm"], EXPECTED[name]["extents"]):
                    self.assertAlmostEqual(got, want, delta=0.6, msg=name)
        self.assertIn(part("n1_block")["subtype"], ("compact_solid",))


@unittest.skipIf(ss is None, MISSING)
class Assemblies(unittest.TestCase):
    def test_nested_assembly_multiplies_the_instances(self):
        j = analyse("a1_nested_assembly")
        e = EXPECTED["a1_nested_assembly"]
        self.assertEqual(j["occurrences"], e["occurrences"])
        self.assertGreaterEqual(j["assembly"]["max_depth"], 2)
        got = {tail(p["name"]): p["instances"] for p in j["parts"]}
        self.assertTrue(all(p["name"] == "a1_nested_assembly – " + tail(p["name"]) for p in j["parts"]))
        self.assertEqual(got, e["instances"])
        for p in j["parts"]:
            self.assertEqual(p["class"], "flat")
            self.assertAlmostEqual(p["thickness_mm"], e["thickness"][tail(p["name"])], places=3)

    def test_mirror_pair_keeps_two_geometries_and_a_copy_shares_one(self):
        e = EXPECTED["a2_mirror_pair"]
        left, right, copy = (part_named("a2_mirror_pair", n) for n in ("BracketL", "BracketR", "CopyL"))
        self.assertEqual({tail(left["name"]): left["instances"], tail(right["name"]): right["instances"], tail(copy["name"]): copy["instances"]}, e["instances"])
        self.assertEqual(left["shape_key"], copy["shape_key"])
        self.assertIn("same_geometry_as", copy)                        # the geometry of an identical plate is sent once
        self.assertNotIn("contours", copy)
        self.assertNotEqual(left["shape_key"], right["shape_key"])
        self.assertEqual(right["mirror_of_key"], left["shape_key"])
        self.assertIn("contours", right)
        for p in (left, right, copy):
            self.assertLess(rel(p["stats"]["area_net_mm2"], e["area_net"]), 1e-6)
        # the mirror image really is mirrored: the centroid of the outline sits on the other side of the box middle
        def centroid(p):
            pts = p["contours"][0]["points"]
            return sum(q["x"] for q in pts) / len(pts), sum(q["y"] for q in pts) / len(pts)
        (lx, ly), (rx, ry) = centroid(left), centroid(right)
        self.assertGreater(abs(lx - rx) + abs(ly - ry), 5.0)


# ---------------------------------------------------------------------------------------------------------------------------------------
# The viewing side of a plate profile (review round 1, finding 1): the laser profile is the view from the face whose outward normal points
# up in the model of the part (first non-zero component of z, y, x), independent of which face is the larger one.  The expected shapes
# are computed here from the corners of the plate in space, not by the extractor.
# ---------------------------------------------------------------------------------------------------------------------------------------

def up_direction(n):
    """The documented rule, written independently of sheet_step: n or -n, whichever has a positive first non-zero component of (z, y, x)."""
    import numpy as np
    n = np.asarray(n, float)
    n = n / np.linalg.norm(n)
    for k in (2, 1, 0):
        if abs(n[k]) > 1e-6:
            return n if n[k] > 0 else -n
    return n


def expected_view(corners_3d, normal):
    """The corners seen from up_direction(normal) (looking against it, counter-clockwise as drawn), as an (n, 2) array."""
    import numpy as np
    d = up_direction(normal)
    helper = np.array([1.0, 0, 0]) if abs(d[0]) < 0.9 else np.array([0, 1.0, 0])
    u = np.cross(helper, d)
    u /= np.linalg.norm(u)
    v = np.cross(d, u)
    pts = np.array([[np.dot(c, u), np.dot(c, v)] for c in corners_3d])
    x, y = pts[:, 0], pts[:, 1]
    if 0.5 * (np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))) < 0:
        pts = pts[::-1]
    return pts


def proper_fit(found, wanted):
    """Smallest largest-point-error (mm) with which the polygon `wanted` can be turned and moved - not mirrored - onto `found`
    (any start corner); a mirror image gives an error of several mm for a shape that is not symmetric."""
    import numpy as np
    found = np.asarray(found, float)
    wanted = np.asarray(wanted, float)
    if len(found) != len(wanted):
        return float("inf")
    best = float("inf")
    pc = found - found.mean(0)
    for shift in range(len(wanted)):
        q = np.roll(wanted, shift, axis=0)
        qc = q - q.mean(0)
        u, _, vt = np.linalg.svd(qc.T @ pc)
        sign = np.sign(np.linalg.det(vt.T @ u.T)) or 1.0
        rot = vt.T @ np.diag([1.0, sign]) @ u.T
        best = min(best, float(np.abs((rot @ qc.T).T - pc).max()))
    return best


def outer_ring(p):
    return [(q["x"], q["y"]) for q in p["contours"][0]["points"]]


@unittest.skipIf(ss is None, MISSING)
class ViewingSide(unittest.TestCase):
    L = [(0, 0), (100, 0), (100, 30), (30, 30), (30, 80), (0, 80)]

    def test_the_fit_helper_tells_a_shape_from_its_mirror_image(self):
        import numpy as np
        mirrored = np.array([(-x, y) for x, y in self.L][::-1], float)
        self.assertLess(proper_fit(self.L, self.L), 1e-9)
        self.assertGreater(proper_fit(self.L, mirrored), 5.0)

    def test_committed_L_plates_follow_the_rule(self):
        for name in ("p11_L_plate", "p12_L_flipped", "p13_L_oblique_far"):
            with self.subTest(name):
                e = EXPECTED[name]
                got = outer_ring(part(name))
                self.assertLess(proper_fit(got, expected_view(e["corners_3d"], e["normal_3d"])), 0.02)

    def test_plate_as_modelled_is_the_L_as_drawn_and_the_turned_over_plate_its_mirror_image(self):
        plain = outer_ring(part("p11_L_plate"))
        self.assertLess(proper_fit(plain, self.L), 0.02)                                      # z up: the drawing as modelled
        flipped = outer_ring(part("p12_L_flipped"))
        self.assertLess(proper_fit(flipped, [(-x, y) for x, y in self.L][::-1]), 0.02)       # turned over: seen from above it is mirrored
        self.assertGreater(proper_fit(flipped, self.L), 5.0)
        self.assertGreater(proper_fit(flipped, plain), 5.0)

    def test_every_orientation_in_space_gives_the_view_of_the_rule(self):
        import make_fixtures as mf
        from OCP.BRepBuilderAPI import BRepBuilderAPI_Transform
        kinds = ("as_modelled", "flipped", "flipped_y", "turned_90", "turned_37", "standing_x", "standing_y", "oblique", "oblique_far")
        with tempfile.TemporaryDirectory() as d:
            for kind in kinds:
                with self.subTest(kind):
                    trsf = mf.l_plate_trsf(kind)
                    path = os.path.join(d, kind + ".step")
                    mf.write_step(BRepBuilderAPI_Transform(mf.L_plate(), trsf, True).Shape(), path)
                    p = ss.file_to_json(ss.analyse_file(path))["parts"][0]
                    self.assertEqual(p["class"], "flat", p.get("reason"))
                    want = expected_view(mf.l_plate_vertices(trsf), mf.l_plate_normal(trsf))
                    self.assertLess(proper_fit(outer_ring(p), want), 0.02, kind)
                    self.assertAlmostEqual(p["stats"]["area_net_mm2"], 4500, places=1)

    def test_the_view_does_not_depend_on_which_face_is_larger(self):
        """A groove on one face makes that face the smaller one (it used to switch the reference face): the profile stays the same."""
        import make_fixtures as mf
        with tempfile.TemporaryDirectory() as d:
            rings = {}
            for groove in (None, "bottom", "top"):
                path = os.path.join(d, f"g_{groove}.step")
                mf.write_step(mf.L_plate(groove), path)
                p = ss.file_to_json(ss.analyse_file(path))["parts"][0]
                self.assertEqual(p["class"], "flat", p.get("reason"))
                rings[groove] = outer_ring(p)
            for groove in ("bottom", "top"):
                self.assertLess(proper_fit(rings[groove], rings[None]), 0.02, groove)
                self.assertLess(proper_fit(rings[groove], self.L), 0.02, groove)

    def test_left_and_right_plate_stay_a_mirror_pair_whatever_face_carries_a_groove(self):
        import make_fixtures as mf
        cases = {
            "plain_plain": (None, None), "groove_bottom_on_left": ("bottom", None), "groove_top_on_left": ("top", None),
            "groove_bottom_on_right": (None, "bottom"), "groove_top_on_right": (None, "top"), "grooves_on_both": ("bottom", "top"),
        }
        with tempfile.TemporaryDirectory() as d:
            for tag, (gl, gr) in cases.items():
                with self.subTest(tag):
                    path = os.path.join(d, tag + ".step")
                    mf.write_assembly(path, [(mf.L_plate(gl), "PlateL"), (mf.mirrored_x(mf.L_plate(gr)), "PlateR")])
                    j = ss.file_to_json(ss.analyse_file(path))
                    left = next(p for p in j["parts"] if tail(p["name"]) == "PlateL")
                    right = next(p for p in j["parts"] if tail(p["name"]) == "PlateR")
                    self.assertEqual((left["class"], right["class"]), ("flat", "flat"))
                    self.assertNotEqual(left["shape_key"], right["shape_key"], tag)
                    self.assertEqual(right.get("mirror_of_key"), left["shape_key"], tag)
                    self.assertLess(proper_fit(outer_ring(left), self.L), 0.02, tag)

    def test_committed_pair_with_a_groove(self):
        e = EXPECTED["a3_mirror_pair_groove"]
        left, right = (part_named("a3_mirror_pair_groove", n) for n in e["mirror_pair"])
        self.assertNotEqual(left["shape_key"], right["shape_key"])
        self.assertEqual(right["mirror_of_key"], left["shape_key"])
        self.assertEqual([f["type"] for f in left["features"]], ["engraving"])
        self.assertEqual(right["features"], [])

    def test_a_2D_face_is_viewed_from_the_same_side_whatever_its_orientation(self):
        import make_fixtures as mf
        from OCP.TopoDS import TopoDS
        with tempfile.TemporaryDirectory() as d:
            rings = {}
            for tag in ("up", "reversed"):
                face = mf.polygon_face(self.L)
                if tag == "reversed":
                    face = TopoDS.Face(face.Reversed())
                path = os.path.join(d, tag + ".step")
                mf.write_step(face, path)
                p = ss.file_to_json(ss.analyse_file(path))["parts"][0]
                self.assertEqual((p["class"], p["subtype"]), ("flat", "surface_face"))
                rings[tag] = outer_ring(p)
            self.assertLess(proper_fit(rings["up"], self.L), 0.02)
            self.assertLess(proper_fit(rings["reversed"], self.L), 0.02)

    def test_feature_sides_are_given_as_seen_in_the_drawing(self):
        """"top" is the face the drawing shows (up in the model): a groove on the underside of a plate turned over is a top groove."""
        import make_fixtures as mf
        from OCP.BRepBuilderAPI import BRepBuilderAPI_Transform
        with tempfile.TemporaryDirectory() as d:
            sides = {}
            for tag, groove, kind in (("top_up", "top", "as_modelled"), ("bottom_up", "bottom", "as_modelled"),
                                      ("bottom_flipped", "bottom", "flipped"), ("top_flipped", "top", "flipped")):
                path = os.path.join(d, tag + ".step")
                mf.write_step(BRepBuilderAPI_Transform(mf.L_plate(groove), mf.l_plate_trsf(kind), True).Shape(), path)
                p = ss.file_to_json(ss.analyse_file(path))["parts"][0]
                sides[tag] = p["features"][0]["side"]
            self.assertEqual(sides, {"top_up": "top", "bottom_up": "bottom", "bottom_flipped": "top", "top_flipped": "bottom"})


@unittest.skipIf(ss is None, MISSING)
class PartialDepthEdgeCases(unittest.TestCase):
    """Review round 1, finding 3: three edge cases of the through-cut / slab rules (each used to give a wrong profile or thickness)."""

    def run_shape(self, shape, tag):
        import make_fixtures as mf
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, tag + ".step")
            mf.write_step(shape, path)
            return ss.file_to_json(ss.analyse_file(path))["parts"][0]

    def pocket_plate(self, side, web):
        """80 x 50 x 10 plate with a 30 x 20 pocket open to `side` that leaves a web of `web` mm on the other face."""
        import make_fixtures as mf
        depth = 10 - web
        return mf.cut(mf.box(80, 50, 10), mf.moved(mf.box(30, 20, depth + 1), 10, 15, web if side == "top" else -1))

    def test_a_pocket_with_a_thin_web_is_cut_through_and_says_so_a_thicker_web_is_material(self):
        """A web thinner than 8 % of t (here 0.8 mm) is treated as cut through - a laser cuts it and the customers' own drawings
        have the hole (a 20 mm plate with two 19.7 mm pockets: 1 of the 132 STEP + DXF pairs) - and the part carries a warning;
        a thicker web is material."""
        for side in ("top", "bottom"):
            for web in (0.3, 0.5, 0.79, 1.0, 2.0, 5.0):
                with self.subTest(side=side, web=web):
                    p = self.run_shape(self.pocket_plate(side, web), f"web_{side}_{web}")
                    self.assertEqual(p["class"], "flat", p.get("reason"))
                    s = p["stats"]
                    thin = web < 0.8
                    self.assertEqual(s["hole_count"], 1 if thin else 0)
                    self.assertAlmostEqual(s["area_net_mm2"], 4000 - (600 if thin else 0), places=1)
                    self.assertAlmostEqual(s["cut_length_mm"], 260 + (100 if thin else 0), places=1)
                    self.assertEqual([f["type"] for f in p["features"]], ["pocket"])
                    self.assertEqual(any(w.startswith("thin web") for w in p["warnings"]), thin)

    def test_a_through_hole_in_a_pocket_with_a_proper_web_is_a_hole_of_its_own(self):
        import make_fixtures as mf
        shape = mf.cut(self.pocket_plate("top", 2.0), mf.cyl(25, 25, -1, 4, 12))                   # a d8 hole through the 2 mm web
        p = self.run_shape(shape, "web_and_hole")
        self.assertEqual(p["class"], "flat", p.get("reason"))
        self.assertEqual(p["stats"]["hole_count"], 1)
        self.assertAlmostEqual(p["stats"]["holes"][0]["diameter"], 8.0, places=2)

    def test_a_folded_lip_at_the_edge_is_not_a_flat_part_but_a_pad_inside_the_outline_is(self):
        import make_fixtures as mf
        plate = mf.box(200, 100, 3)
        for height in (6, 9):                          # 3 / 6 mm above the plate: 2.9 % and 5.7 % of the volume
            with self.subTest(lip=height):
                shape = mf.fuse(plate, mf.box(200, 3, height))
                p = self.run_shape(shape, f"lip_{height}")
                self.assertNotEqual(p["class"], "flat", f"lip {height}")
        pad = mf.fuse(plate, mf.moved(mf.box(30, 30, 3), 80, 35, 3))        # 30 x 30 x 3 pad inside the outline: 4.3 % of the volume
        p = self.run_shape(pad, "pad_inside")
        self.assertEqual(p["class"], "flat", p.get("reason"))
        self.assertAlmostEqual(p["thickness_mm"], 3.0, places=2)
        self.assertEqual(p["flags"], ["raised_pad_or_boss"])

    def test_a_raised_pad_does_not_add_to_the_thickness(self):
        import make_fixtures as mf
        shape = mf.fuse(mf.box(100, 60, 5), mf.moved(mf.box(30, 30, 3), 35, 15, 5))          # a 30 x 30 x 3 pad on 100 x 60 x 5: 8 % of the volume
        p = self.run_shape(shape, "pad_big")
        self.assertFalse(p["class"] == "flat" and abs(p["thickness_mm"] - 8.0) < 0.1, f"a 5 mm plate with a pad became a flat 8 mm plate: {p}")
        self.assertFalse(any(f["type"] == "counterbore" for f in p.get("features", [])))

    def test_a_plate_with_a_large_shallow_recess_is_thick_and_the_recess_is_not_a_counterbore(self):
        import make_fixtures as mf
        shape = mf.fuse(mf.box(100, 60, 5), mf.box(100, 24, 8))               # raised strip along the edge (its outer wall runs the full 8 mm)
        p = self.run_shape(shape, "recess_large")
        self.assertEqual(p["class"], "flat", p.get("reason"))
        self.assertAlmostEqual(p["thickness_mm"], 8.0, places=2)
        self.assertEqual([f["type"] for f in p["features"]], ["large_recess"])

    def test_a_countersunk_and_a_counterbored_hole_keep_their_labels(self):
        self.assertEqual([f["type"] for f in part("p8_counterbore")["features"]], ["counterbore"])
        self.assertEqual([f["type"] for f in part("p3_countersink")["features"]], ["countersink"])

    # ---- review round 2 (06.10.2026) ----

    def test_a_through_hole_in_a_small_pad_and_the_plate_is_no_wall_of_the_outline(self):
        """The wall of a hole that goes through a pad AND the plate is ONE face from the bottom of the plate to the top of the pad.  It is
        an inner wall, not the outline: it must not stretch a 3 mm plate to the height of the pad and it is no folded lip."""
        import make_fixtures as mf
        plate = mf.fuse(mf.box(200, 100, 3), mf.moved(mf.box(30, 30, 3), 80, 35, 3))              # 30 x 30 x 3 pad inside the outline (4.3 %)
        shape = mf.cut(plate, mf.cyl(95, 50, -1, 4, 10))                                          # d8 through the pad and the plate
        p = self.run_shape(shape, "pad_hole_flat")
        self.assertEqual(p["class"], "flat", p.get("reason"))
        self.assertAlmostEqual(p["thickness_mm"], 3.0, places=2)
        self.assertEqual(p["flags"], ["raised_pad_or_boss"])
        self.assertEqual(p["stats"]["hole_count"], 1)
        self.assertAlmostEqual(p["stats"]["holes"][0]["diameter"], 8.0, places=2)
        self.assertAlmostEqual(p["stats"]["area_net_mm2"], 20000 - math.pi * 16, places=1)
        self.assertAlmostEqual(p["stats"]["cut_length_mm"], 600 + 2 * math.pi * 4, places=1)

    def test_a_through_hole_in_a_bigger_pad_does_not_turn_the_plate_into_a_thicker_one(self):
        """A 30 x 30 x 3 pad (8 % of the volume) on a 5 mm plate, a hole through both: not an 8 mm plate (the hole wall runs 8 mm, the outline
        does not)."""
        import make_fixtures as mf
        plate = mf.fuse(mf.box(100, 60, 5), mf.moved(mf.box(30, 30, 3), 35, 15, 5))
        shape = mf.cut(plate, mf.cyl(50, 30, -1, 4, 12))
        p = self.run_shape(shape, "pad_hole_big")
        self.assertFalse(p["class"] == "flat" and abs(p["thickness_mm"] - 8.0) < 0.1, f"the hole wall made a flat 8 mm plate: {p}")
        self.assertFalse(any(f["type"] == "large_recess" for f in p.get("features", [])))

    def test_an_edge_strip_with_holes_through_it_is_still_a_stepped_plate(self):
        """The outline wall of a raised strip runs the whole height and keeps making a thicker plate when holes go through the strip."""
        import make_fixtures as mf
        shape = mf.fuse(mf.box(100, 60, 5), mf.box(100, 24, 8))
        shape = mf.cut(shape, mf.cyl(30, 10, -1, 4, 12))
        p = self.run_shape(shape, "strip_hole")
        self.assertEqual(p["class"], "flat", p.get("reason"))
        self.assertAlmostEqual(p["thickness_mm"], 8.0, places=2)
        self.assertEqual(p["stats"]["hole_count"], 1)

    def test_a_part_that_is_no_plate_says_what_the_flat_test_rejected_on(self):
        """The calculator shows the reason ("8 % of the volume lies outside the plate", "terav painutus"): the worker sends what the flat test
        rejected on and the thickness of a sharp bend."""
        import make_fixtures as mf
        pad = mf.fuse(mf.box(100, 60, 5), mf.moved(mf.box(30, 30, 3), 35, 15, 5))              # a pad with 8.3 % of the volume
        p = self.run_shape(pad, "reason_pad")
        self.assertEqual(p["class"], "not_sheet")
        self.assertEqual(p["subtype"], "thin_but_not_sheet")
        self.assertIn("volume outside slab 0.083", p["flat_reject"])
        self.assertFalse(p["sharp_bend_candidate"])
        lip = mf.fuse(mf.box(200, 100, 3), mf.box(200, 3, 6))                                  # a folded edge strip without a bend radius
        p = self.run_shape(lip, "reason_lip")
        self.assertEqual(p["class"], "not_sheet")
        self.assertIn("wall continues from the plate into the protrusion", p["flat_reject"])
        self.assertTrue(p["sharp_bend_candidate"])
        self.assertAlmostEqual(p["sheet_thickness_mm"], 3.0, places=2)
        self.assertGreater(p["paired_area_frac"], 0.85)
        self.assertAlmostEqual(p["protrusion_mm"], 3.0, places=2)                              # the fold stands 3 mm above the 3 mm plate: a flange
        flat = self.run_shape(mf.box(100, 60, 5), "reason_none")                               # a plate has no reason
        self.assertEqual(flat["class"], "flat")
        self.assertNotIn("flat_reject", flat)

    def test_a_low_rim_on_a_thick_plate_reports_its_height_so_that_it_is_not_taken_for_a_fold(self):
        """A 10 mm plate with a 2 mm rim along one edge has a constant thickness and no bend radius too, but the rim is lower than the plate is
        thick: the worker sends the height (protrusion_mm), and the calculator names a sharp bend only for a flange (height >= thickness)."""
        import make_fixtures as mf
        rim = mf.fuse(mf.box(328, 300, 10), mf.moved(mf.box(328, 4, 2), 0, 0, 10))
        p = self.run_shape(rim, "rim_low")
        self.assertEqual(p["class"], "not_sheet")
        self.assertIn("wall continues from the plate into the protrusion", p["flat_reject"])
        self.assertAlmostEqual(p["protrusion_mm"], 2.0, places=2)
        self.assertAlmostEqual(p["sheet_thickness_mm"], 10.0, places=2)
        plain = self.run_shape(mf.box(100, 60, 5), "rim_none")                               # a plate: no rejection, no height
        self.assertNotIn("protrusion_mm", plain)

    def test_an_ordinary_counterbore_on_a_small_part_stays_a_counterbore(self):
        """A d16 counterbore (3 mm deep) over a d9 hole on a 30 x 20 x 5 plate: its floor is a third of the face, but only 137 mm2 in absolute
        terms - a counterbore, not a 'large recess' (a stepped plate)."""
        import make_fixtures as mf
        shape = mf.cut(mf.box(30, 20, 5), mf.cyl(15, 10, -1, 4.5, 7))
        shape = mf.cut(shape, mf.cyl(15, 10, 2, 8, 4))
        p = self.run_shape(shape, "cbore_small")
        self.assertEqual(p["class"], "flat", p.get("reason"))
        self.assertEqual([f["type"] for f in p["features"]], ["counterbore"])
        self.assertEqual(p["flags"], ["counterbore"])

    def test_a_recess_that_is_large_in_both_senses_is_still_a_large_recess(self):
        import make_fixtures as mf
        shape = mf.cut(mf.box(150, 100, 8), mf.cyl(75, 50, -1, 10, 10))                 # d20 hole in a 150 x 100 x 8 plate ...
        shape = mf.cut(shape, mf.cyl(75, 50, 4, 40, 5))                                 # ... with a d80 recess 4 mm deep: floor 4712 mm2 = 32 % of the face
        p = self.run_shape(shape, "recess_round_hole")
        self.assertEqual(p["class"], "flat", p.get("reason"))
        self.assertEqual([f["type"] for f in p["features"]], ["large_recess"])


UUID = "3f2504e0-4f89-11d3-9a0c-0305e82c3301"


@unittest.skipIf(ss is None, MISSING)
class RowNames(unittest.TestCase):
    """Review round 2 (06.10.2026): the STEP-internal product names of the customer's CAD ("product-<uuid>-body 1.0.0.0") are no names; a
    single-part file is named after the file (as the DXF import does), the parts of an assembly "<file> - <part name or #n>"."""

    GENERATED = (f"product-{UUID}-body 1.0.0.0", f"Product-{UUID}-Body 1.0.0.0.0", f"product-{UUID}-body 2", "product-3f9a1c2b", "Product-A1B2C3D4E5",
                 UUID, "{" + UUID.upper() + "}", UUID.upper() + " 1.0", "3f9a1c2b4d5e6f708192a3b4c5d6e7f8", "Body 3", "Part-2", "Solid 10",
                 "Product", "Product1", "product_12", "Component 7", "PRODUCT-0A1B2C3D")
    REAL = ("XQ123456", "PZ1234.56.78.90", "Näidis 10 mm", "12345678", "Bracket-L", "F-100-ABC", "Part A", "Product-A", "Kinnitusplaat 3", "Bead",
            "Facade", "Äärik 40", "S355-12", "XY-100001_01")

    def test_generated_names_are_meaningless_and_real_names_are_not(self):
        for name in self.GENERATED:
            self.assertFalse(ss.is_meaningful(name), name)
        for name in self.REAL:
            self.assertTrue(ss.is_meaningful(name), name)

    def analyse_asm(self, stem, items):
        import make_fixtures as mf
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, stem + ".step")
            mf.write_assembly(path, items)
            return ss.file_to_json(ss.analyse_file(path))["parts"]

    def test_a_single_part_file_is_named_after_the_file_whatever_the_product_is_called(self):
        import make_fixtures as mf
        for tag, product in (("gen", f"product-{UUID}-body 1.0.0.0"), ("real", "XQ123456"), ("guid", UUID)):
            with self.subTest(tag):
                parts = self.analyse_asm(f"plaat {tag}", [(mf.box(100, 60, 5), product)])
                self.assertEqual([(p["name"], p["name_source"]) for p in parts], [(f"plaat {tag}", "file_name")])

    def test_the_parts_of_an_assembly_are_file_dash_part_name_or_number(self):
        import make_fixtures as mf
        parts = self.analyse_asm("order 17", [(mf.box(100, 60, 5), f"product-{UUID}-body 1.0.0.0"), (mf.box(80, 50, 4), "Bracket-A"),
                                              (mf.box(70, 40, 6), "Product-3f9a1c2b"), (mf.box(60, 30, 3), "Plate-B"), (mf.box(50, 20, 2), "order 17-C")])
        self.assertEqual([(p["name"], p["name_source"]) for p in parts],
                         [("order 17 – #1", "file_and_index"), ("order 17 – Bracket-A", "file_and_product"), ("order 17 – #3", "file_and_index"),
                          ("order 17 – Plate-B", "file_and_product"), ("order 17-C", "product")])       # a name that carries the file name already stays

    def test_identical_plates_under_different_product_ids_stay_two_rows_with_one_shape(self):
        import make_fixtures as mf
        parts = self.analyse_asm("twins", [(mf.box(100, 60, 5), f"product-{UUID}-body 1.0.0.0"), (mf.box(100, 60, 5), "product-0000aaaa-body 1.0.0.0")])
        self.assertEqual([p["name"] for p in parts], ["twins – #1", "twins – #2"])
        self.assertEqual(parts[0]["shape_key"], parts[1]["shape_key"])             # the parts dialog merges them (same shape and thickness)

    def test_committed_fixture_with_generated_names(self):
        j = analyse("a4_generated_names")
        e = EXPECTED["a4_generated_names"]
        self.assertEqual([p["name"] for p in j["parts"]], e["names"])
        self.assertEqual([p["name_source"] for p in j["parts"]], ["file_and_index", "file_and_index", "file_and_product"])
        self.assertEqual([p["thickness_mm"] for p in j["parts"]], [6.0, 4.0, 5.0])

    def test_the_bodies_of_one_product_get_a_body_number(self):
        import make_fixtures as mf
        from OCP.TopoDS import TopoDS_Compound
        from OCP.BRep import BRep_Builder
        comp, b = TopoDS_Compound(), BRep_Builder()
        b.MakeCompound(comp)
        b.Add(comp, mf.box(100, 60, 5))
        b.Add(comp, mf.moved(mf.box(40, 30, 3), 200, 0, 0))
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, "two bodies.step")
            mf.write_assembly(path, [(comp, f"product-{UUID}-body 1.0.0.0")])
            names = sorted(p["name"] for p in ss.file_to_json(ss.analyse_file(path))["parts"])
        self.assertEqual(names, ["two bodies [body 1]", "two bodies [body 2]"])


@unittest.skipIf(ss is None, MISSING)
class FileReading(unittest.TestCase):
    def test_utf8_byte_order_mark_is_accepted(self):
        with tempfile.TemporaryDirectory() as d:
            path = Path(d) / "bom.step"
            path.write_bytes(b"\xef\xbb\xbf" + (FX / "p9_washer.step").read_bytes())
            j = ss.file_to_json(ss.analyse_file(str(path)))
            self.assertEqual(j["parts"][0]["class"], "flat")
            self.assertAlmostEqual(j["parts"][0]["thickness_mm"], 5.0, places=3)
            self.assertEqual([p.name for p in Path(d).iterdir()], ["bom.step"])             # no temporary copy left behind

    def test_unreadable_files_say_what_is_wrong(self):
        with tempfile.TemporaryDirectory() as d:
            for tag, content in (("garbage", b"this is not a STEP file"), ("empty", b""), ("truncated", (FX / "p9_washer.step").read_bytes()[:300])):
                path = Path(d) / (tag + ".step")
                path.write_bytes(content)
                with self.assertRaises(ValueError) as caught:
                    ss.analyse_file(str(path))
                self.assertIn("not a readable STEP file", str(caught.exception), tag)


WORKER = TOOLS / "worker.py"


def run_worker(workdir, inputs, options=None, python=None, extra=None):
    """Runs the worker as the calculator does (hidden, UTF-8); python="no-site" runs it without site-packages (no OCP)."""
    req = {"version": 1, "inputs": inputs, "options": options or {}}
    req.update(extra or {})
    rq, rs = Path(workdir) / "request.json", Path(workdir) / "response.json"
    rq.write_text(json.dumps(req), encoding="utf-8")
    cmd = [sys.executable] + (["-S"] if python == "no-site" else []) + [str(WORKER), str(rq), str(rs)]
    cp = subprocess.run(cmd, capture_output=True, text=True, timeout=300, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
                        env={**os.environ, "PYTHONUTF8": "1"})
    resp = json.loads(rs.read_text(encoding="utf-8")) if rs.exists() else None
    results = []
    rj = Path(workdir) / "results.jsonl"
    if rj.exists():
        results = [json.loads(line) for line in rj.read_text(encoding="utf-8").splitlines() if line.strip()]
    prog = Path(workdir) / "progress.json"
    return cp, resp, results, (json.loads(prog.read_text(encoding="utf-8")) if prog.exists() else None)


@unittest.skipIf(ss is None, MISSING)
class BatchWorker(unittest.TestCase):
    def test_batch_with_a_missing_and_a_corrupt_file_goes_on(self):
        with tempfile.TemporaryDirectory() as d:
            broken = Path(d) / "broken.step"
            broken.write_text("this is not a STEP file", encoding="utf-8")
            inputs = [{"id": "a", "path": str(FX / "p1_plate_holes.step")},
                      {"id": "b", "path": str(Path(d) / "does_not_exist.step")},
                      {"id": "c", "path": str(broken)},
                      {"id": "d", "path": str(FX / "a1_nested_assembly.step")},
                      {"id": "e", "path": str(FX / "b1_bent_L.step")}]
            cp, resp, results, prog = run_worker(d, inputs)
            self.assertEqual(cp.returncode, 0, cp.stderr)
            self.assertEqual([r["id"] for r in results], ["a", "b", "c", "d", "e"])
            self.assertEqual([r["ok"] for r in results], [True, False, False, True, True])
            self.assertTrue(results[1]["error"] and results[2]["error"])
            self.assertEqual({tail(p["name"]) for p in results[3]["parts"]}, {"PlateA", "PlateB"})
            self.assertEqual(resp["schema"], 1)
            self.assertEqual((resp["done"], resp["total"], resp["cancelled"]), (5, 5, False))
            self.assertEqual([f["ok"] for f in resp["files"]], [True, False, False, True, True])
            self.assertIn("ocp", resp["engine"])
            self.assertEqual(prog["done"], 5)
            self.assertIsNone(prog["current"])
            self.assertEqual(cp.stdout.strip(), "")                    # stdout is not used (OCCT prints are silenced)

    def test_result_lines_are_strict_json_without_nan(self):
        with tempfile.TemporaryDirectory() as d:
            cp, resp, results, _ = run_worker(d, [{"id": "x", "path": str(FX / "p7_ellipse.step")}])
            text = (Path(d) / "results.jsonl").read_text(encoding="utf-8")
            self.assertNotIn("NaN", text)
            self.assertNotIn("Infinity", text)
            self.assertEqual(len(results), 1)

    def test_cancel_flag_stops_before_the_next_file(self):
        with tempfile.TemporaryDirectory() as d:
            flag = Path(d) / "cancel.flag"
            flag.write_text("1", encoding="utf-8")
            cp, resp, results, _ = run_worker(d, [{"id": "a", "path": str(FX / "p1_plate_holes.step")}], extra={"cancel": str(flag)})
            self.assertEqual(cp.returncode, 0, cp.stderr)
            self.assertEqual(results, [])
            self.assertTrue(resp["cancelled"])
            self.assertEqual(resp["done"], 0)

    def test_unreadable_request_is_a_global_error_with_exit_code_1(self):
        with tempfile.TemporaryDirectory() as d:
            (Path(d) / "request.json").write_text("{not json", encoding="utf-8")
            cp = subprocess.run([sys.executable, str(WORKER), str(Path(d) / "request.json"), str(Path(d) / "response.json")],
                                capture_output=True, text=True, timeout=60, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            self.assertEqual(cp.returncode, 1)
            resp = json.loads((Path(d) / "response.json").read_text(encoding="utf-8"))
            self.assertEqual(resp["code"], "bad_request")

    def test_missing_ocp_is_reported_as_a_global_error(self):
        with tempfile.TemporaryDirectory() as d:
            cp, resp, results, _ = run_worker(d, [{"id": "a", "path": str(FX / "p1_plate_holes.step")}], python="no-site")
            self.assertEqual(cp.returncode, 1)
            self.assertEqual(resp["code"], "ocp_missing")
            self.assertIn("No module named", resp["error"])

    def test_check_option_proves_that_the_component_starts(self):
        flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
        ok = subprocess.run([sys.executable, str(WORKER), "--check"], capture_output=True, text=True, timeout=120, creationflags=flags,
                            env={**os.environ, "PYTHONUTF8": "1"})
        self.assertEqual(ok.returncode, 0, ok.stderr)
        info = json.loads(ok.stdout.split("STEP component OK:", 1)[1])
        self.assertEqual(info["ocp"], "8.0.1.0.0")
        bad = subprocess.run([sys.executable, "-S", str(WORKER), "--check"], capture_output=True, text=True, timeout=120, creationflags=flags)
        self.assertEqual(bad.returncode, 1)                            # without site-packages there is no OCP
        self.assertIn("does not start", bad.stderr)

    def test_utf8_path_with_estonian_letters(self):
        with tempfile.TemporaryDirectory() as d:
            target = Path(d) / "Ülemine õõnsus ääris.step"
            target.write_bytes((FX / "p9_washer.step").read_bytes())
            cp, resp, results, _ = run_worker(d, [{"id": "a", "path": str(target)}])
            self.assertEqual(cp.returncode, 0, cp.stderr)
            self.assertTrue(results[0]["ok"], results[0])
            self.assertEqual(results[0]["parts"][0]["name"], "Ülemine õõnsus ääris")


if __name__ == "__main__":
    unittest.main()
