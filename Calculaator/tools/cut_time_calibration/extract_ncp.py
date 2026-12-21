"""Lõikeaja kalibreerimine, samm 1: BySoft 7 .ncp programmidest tunnuste väljavõte.

Loeb kausta kõik .ncp failid (ainult lugemine) ja kirjutab ühe CSV rea programmi kohta:
materjal, paksus, gaas, BySofti Cuttingtime, lõikepikkused (detailide kontuurid, sisenemised,
märkimine, jäägi tükeldamine, masina operatsioonid), läbistuste ja kontuuride arv, paigutuste arv,
kiirkäikude pikkus detailide sees ja detailide vahel ning kalkulaatori sisendite ekvivalent
(iga detailitüübi kontuuripikkus, kontuuride arv ja mõõdud).

CSV sisaldab failinimesid ja detailikoode, seega on see kliendiandmestik: kirjuta see repo-väliselt.
Repo läheb ainult agregeeritud koefitsiendid (vt fit_cut_time.py).

Kasutus:
    python tools/cut_time_calibration/extract_ncp.py <ncp_kaust> <väljund.csv> [--workers 8] [--limit N]

Vorming: FinEst_Steel_nest/docs/ncp-format.md. Kokkulepped:
  * M4 = kiir sisse (enne sama rea liikumist), M5 = kiir välja (pärast sama rea liikumist);
  * G0 = kiirkäik; G1/G2/G3 kiirega = lõige; I/J = kaare keskpunkt absoluutkoordinaatides, modaalne;
  * (<Contour>)...(</Contour>) = detaili kontuur, kiirega liikumine väljaspool seda = sisenemine;
  * G10 S<n> = tehnoloogiakomplekt; S2 = märkimine/graveerimine (PAR MacroName ENGRAVING, eraldi pikkus), S7 = kile
    aurustamine / pinna puhastus (eraldi pikkus); kumbki ei ole lõikekontuur ega läbistus (2.7.16 parandus: varem loeti S7
    märkimiseks ja S2 lõikeks, S_star12_bysoft.md p 7);
  * paigutus: maailm = (X, Y) + R(C) · kohalik (G52 plaanis, C kraadides);
  * G29 H = sama plaani lehtede arv; G28 X Y = detaili mõõdud (ümbritsev ristkülik).
"""
from __future__ import annotations

import argparse
import csv
import datetime as dt
import json
import math
import os
import re
import sys
from concurrent.futures import ProcessPoolExecutor

WORD = re.compile(r"([A-Z])(-?\d+\.?\d*|-?\.\d+)")
ATTR = re.compile(r'(\w+)="([^"]*)"')
RESIDUAL = re.compile(r"^(?:residualsheetcuts.*|manualresidualcut\d*|skeletoncut(?:_\d+)?)$", re.I)
OPERATION = re.compile(r"^(?:prepiercing_part\d*|vaporization_part\d*)$", re.I)
MARK_TECH = 2   # G10 S2: märkimine / graveerimine (PAR MacroName „ENGRAVING”)
VAPOR_TECH = 7  # G10 S7: kile aurustamine / pinna puhastus (PAR „EVAPORATE FOIL / CLEAN SURFACE”)

FIELDS = [
    "file", "mtime", "year", "job_code", "label", "material_code", "thickness", "dim_x", "dim_y",
    "weight", "waste", "gas", "parameter_file", "clamping", "cuttingtime_s", "sheet_repeat",
    "n_placements", "n_part_types", "n_unknown_placements",
    # detailid (kõik paigutused kokku)
    "part_contour_len", "part_lead_len", "part_mark_len", "part_n_contours", "part_n_pierce",
    "part_n_mark", "part_vapor_len", "part_n_vapor", "part_rapid_inside", "inter_part_rapid",
    "part_len_s0", "part_len_s1", "part_len_s2", "part_len_s3", "part_len_other",
    "part_n_s0", "part_n_s1", "part_n_s2", "part_n_s3", "part_n_other",
    "part_n_small", "part_len_small",
    # kalkulaatori sisendi ekvivalent: kontuuride pikkus ja arv DXF-i moodi (ilma sisenemiste ja märkimiseta)
    "calc_perimeter", "calc_pierces",
    # jäägi tükeldamine ja masina operatsioonid
    "residual_len", "residual_n_pierce", "prepierce_n", "vapor_len", "vapor_n_pierce",
    "total_cut_len", "total_n_pierce",
    "part_types_json", "parse_warnings",
]

SMALL_CONTOUR_MM = 30.0  # kontuur, mille ümbritseva ristküliku suurem külg ≤ 30 mm (väike ava)


def _arc_len(x0, y0, x1, y1, cx, cy, ccw):
    r = math.hypot(x0 - cx, y0 - cy)
    a0 = math.atan2(y0 - cy, x0 - cx)
    a1 = math.atan2(y1 - cy, x1 - cx)
    sweep = (a1 - a0) if ccw else (a0 - a1)
    sweep %= 2 * math.pi
    if sweep < 1e-9:
        sweep = 2 * math.pi
    return r * sweep


class _Sub:
    """Ühe alamprogrammi (detaili) kohalikud summad."""

    def __init__(self, code, l_id, w, h):
        self.code, self.l_id, self.w, self.h = code, l_id, w, h
        self.kind = "residual" if RESIDUAL.match(code) else "operation" if OPERATION.match(code) else "part"
        self.contour_len = self.lead_len = self.mark_len = self.vapor_len = self.rapid_inside = 0.0
        self.n_contours = self.n_pierce = self.n_mark = self.n_vapor = 0
        self.len_by_s: dict[int, float] = {}
        self.n_by_s: dict[int, int] = {}
        self.n_small = 0
        self.len_small = 0.0
        self.first = None  # esimese G0 sihtpunkt (kohalik)
        self.last = None   # viimane asukoht (kohalik)
        self.n_g0 = 0


def parse(path: str) -> dict:
    with open(path, encoding="latin-1") as f:
        lines = f.read().splitlines()
    info: dict[str, dict] = {}
    plan: list[tuple] = []
    g29: dict = {}
    subs: dict[int, _Sub] = {}
    warnings: list[str] = []
    in_plan = False
    modal = {"X": None, "Y": None, "L": None, "C": 0.0}
    part_attrs: dict | None = None
    cur: _Sub | None = None
    x = y = 0.0
    ci = cj = 0.0
    mode = 0
    on = False
    tech = 0
    in_contour = False
    c_len = 0.0
    c_box = None
    for raw in lines:
        s = raw.strip()
        if not s or s in ("%", "&"):
            continue
        if s.startswith("("):
            m = re.match(r"\(<(/?\w+)", s)
            if not m:
                continue
            tag = m.group(1)
            if tag in ("MaterialInfo", "ProcessInfo", "NcpProgram"):
                info[tag] = dict(ATTR.findall(s))
            elif tag == "Plan":
                in_plan = True
                info["Plan"] = dict(ATTR.findall(s))
            elif tag == "/Plan":
                in_plan = False
            elif tag == "Part":
                part_attrs = dict(ATTR.findall(s))
                cur = None
            elif tag == "/Part":
                cur, part_attrs = None, None
            elif tag == "Contour" and cur is not None:
                in_contour, c_len, c_box = True, 0.0, [x, y, x, y]
            elif tag == "/Contour" and cur is not None:
                in_contour = False
                if tech == MARK_TECH:
                    cur.mark_len += c_len
                elif tech == VAPOR_TECH:
                    cur.vapor_len += c_len
                else:
                    cur.contour_len += c_len
                    cur.n_contours += 1
                    key = tech if tech in (0, 1, 2, 3) else -1
                    cur.len_by_s[key] = cur.len_by_s.get(key, 0.0) + c_len
                    cur.n_by_s[key] = cur.n_by_s.get(key, 0) + 1
                    if max(c_box[2] - c_box[0], c_box[3] - c_box[1]) <= SMALL_CONTOUR_MM:
                        cur.n_small += 1
                        cur.len_small += c_len
            continue
        words = WORD.findall(s)
        if not words:
            continue
        codes = {k + str(int(float(v))) for k, v in words if k in "GM"}
        vals = {k: float(v) for k, v in words if k not in "NGM"}
        if in_plan:
            if "G29" in codes:
                g29 = vals
            elif "G99" in codes:
                continue
            elif "X" in vals or "Y" in vals or "L" in vals:
                for k in ("X", "Y", "L", "C"):
                    if k in vals:
                        modal[k] = vals[k]
                plan.append((modal["X"], modal["Y"], modal["L"], modal["C"]))
            continue
        if "G28" in codes and part_attrs is not None:
            l_id = int(vals.get("L", -1))
            code = part_attrs.get("PartCode", "?")
            cur = _Sub(code, l_id, vals.get("X", 0.0), vals.get("Y", 0.0))
            if l_id in subs:
                warnings.append(f"dup_L{l_id}")
            subs[l_id] = cur
            x = y = 0.0
            mode, on, tech, in_contour = 0, False, 0, False
            continue
        if cur is None:
            continue
        if "G98" in codes:
            cur.last = (x, y)
            cur = None
            continue
        if "G10" in codes and "S" in vals:
            tech = int(vals["S"])
            continue
        if "M4" in codes:
            on = True
            if tech == MARK_TECH:
                cur.n_mark += 1
            elif tech == VAPOR_TECH:
                cur.n_vapor += 1
            else:
                cur.n_pierce += 1
        for g in (0, 1, 2, 3):
            if f"G{g}" in codes:
                mode = g
        if "I" in vals:
            ci = vals["I"]
        if "J" in vals:
            cj = vals["J"]
        if "X" in vals or "Y" in vals:
            nx, ny = vals.get("X", x), vals.get("Y", y)
            if mode == 0:
                if cur.first is None:
                    cur.first = (nx, ny)
                else:
                    cur.rapid_inside += math.hypot(nx - x, ny - y)
                cur.n_g0 += 1
            elif on:
                ln = math.hypot(nx - x, ny - y) if mode == 1 else _arc_len(x, y, nx, ny, ci, cj, mode == 3)
                if in_contour:
                    c_len += ln
                    c_box[0], c_box[1] = min(c_box[0], nx), min(c_box[1], ny)
                    c_box[2], c_box[3] = max(c_box[2], nx), max(c_box[3], ny)
                else:
                    cur.lead_len += ln
            x, y = nx, ny
        if "M5" in codes:
            on = False

    mi, pi = info.get("MaterialInfo", {}), info.get("ProcessInfo", {})

    def num(d, k):
        try:
            v = float(d.get(k, ""))
            return v if math.isfinite(v) else None
        except ValueError:
            return None

    row = {k: "" for k in FIELDS}
    row.update(
        job_code=info.get("Plan", {}).get("JobCode", ""), label=mi.get("Label", ""),
        material_code=mi.get("MaterialCode", ""), thickness=num(mi, "Thickness"),
        dim_x=num(mi, "DimX"), dim_y=num(mi, "DimY"), weight=num(mi, "Weight"), waste=num(mi, "Waste"),
        gas=pi.get("ProcessGas", ""), parameter_file=pi.get("ParameterFile", "").split("\\")[-1],
        clamping=pi.get("Clamping", ""), cuttingtime_s=num(pi, "Cuttingtime"),
        sheet_repeat=int(g29["H"]) if "H" in g29 else "",
    )
    # paigutused
    counts: dict[int, int] = {}
    unknown = 0
    world_seq = []  # (first_world, last_world) plaani järjekorras, ainult detailid
    for (px, py, l_id, c) in plan:
        if l_id is None or int(l_id) not in subs:
            unknown += 1
            continue
        sub = subs[int(l_id)]
        counts[sub.l_id] = counts.get(sub.l_id, 0) + 1
        if sub.first is not None and sub.last is not None:
            a = math.radians(c or 0.0)
            ca, sa = math.cos(a), math.sin(a)

            def w(p):
                return (px + ca * p[0] - sa * p[1], py + sa * p[0] + ca * p[1])
            world_seq.append((w(sub.first), w(sub.last)))
    inter = 0.0
    for i in range(1, len(world_seq)):
        (ax, ay), (bx, by) = world_seq[i - 1][1], world_seq[i][0]
        inter += math.hypot(bx - ax, by - ay)

    agg = {k: 0.0 for k in ("contour_len", "lead_len", "mark_len", "vapor_len", "rapid_inside", "n_contours", "n_pierce",
                            "n_mark", "n_vapor", "n_small", "len_small")}
    by_s_len = {0: 0.0, 1: 0.0, 2: 0.0, 3: 0.0, -1: 0.0}
    by_s_n = {0: 0, 1: 0, 2: 0, 3: 0, -1: 0}
    residual_len = residual_p = prepierce = vapor_len = vapor_p = 0.0
    total_len = total_p = 0.0
    n_place = 0
    types = []
    for l_id, n in counts.items():
        sub = subs[l_id]
        total_len += n * (sub.contour_len + sub.lead_len + sub.mark_len + sub.vapor_len)
        total_p += n * (sub.n_pierce + sub.n_mark + sub.n_vapor)
        if sub.kind == "residual":
            residual_len += n * (sub.contour_len + sub.lead_len + sub.mark_len + sub.vapor_len)
            residual_p += n * (sub.n_pierce + sub.n_mark + sub.n_vapor)
            continue
        if sub.kind == "operation":
            if sub.code.lower().startswith("prepiercing"):
                prepierce += n * (sub.n_pierce + sub.n_mark + sub.n_vapor)
            else:
                vapor_len += n * (sub.contour_len + sub.lead_len + sub.mark_len + sub.vapor_len)
                vapor_p += n * (sub.n_pierce + sub.n_mark + sub.n_vapor)
            continue
        n_place += n
        for k in agg:
            agg[k] += n * getattr(sub, k)
        for k in by_s_len:
            by_s_len[k] += n * sub.len_by_s.get(k, 0.0)
            by_s_n[k] += n * sub.n_by_s.get(k, 0)
        types.append([round(sub.contour_len, 1), sub.n_contours, round(sub.w, 1), round(sub.h, 1), n])
    row.update(
        n_placements=n_place, n_part_types=len(types), n_unknown_placements=unknown,
        part_contour_len=agg["contour_len"], part_lead_len=agg["lead_len"], part_mark_len=agg["mark_len"],
        part_n_contours=int(agg["n_contours"]), part_n_pierce=int(agg["n_pierce"]), part_n_mark=int(agg["n_mark"]),
        part_vapor_len=agg["vapor_len"], part_n_vapor=int(agg["n_vapor"]),
        part_rapid_inside=agg["rapid_inside"], inter_part_rapid=inter,
        part_len_s0=by_s_len[0], part_len_s1=by_s_len[1], part_len_s2=by_s_len[2], part_len_s3=by_s_len[3],
        part_len_other=by_s_len[-1], part_n_s0=by_s_n[0], part_n_s1=by_s_n[1], part_n_s2=by_s_n[2],
        part_n_s3=by_s_n[3], part_n_other=by_s_n[-1], part_n_small=int(agg["n_small"]),
        part_len_small=agg["len_small"],
        calc_perimeter=agg["contour_len"], calc_pierces=int(agg["n_contours"]),
        residual_len=residual_len, residual_n_pierce=int(residual_p), prepierce_n=int(prepierce),
        vapor_len=vapor_len, vapor_n_pierce=int(vapor_p), total_cut_len=total_len, total_n_pierce=int(total_p),
        part_types_json=json.dumps(types, separators=(",", ":")),
        parse_warnings=";".join(warnings),
    )
    if not any("</NcpProgram>" in ln for ln in lines[-3:]):
        row["parse_warnings"] = (row["parse_warnings"] + ";truncated").strip(";")
    return row


def _one(path: str) -> dict:
    st = os.stat(path)
    try:
        row = parse(path)
    except Exception as exc:  # üks katkine fail ei peata kogu väljavõtet
        row = {k: "" for k in FIELDS}
        row["parse_warnings"] = f"error:{type(exc).__name__}:{exc}"[:200]
    t = dt.datetime.fromtimestamp(st.st_mtime)
    row.update(file=os.path.basename(path), mtime=t.strftime("%Y-%m-%d"), year=t.year)
    for k, v in row.items():
        if isinstance(v, float):
            row[k] = round(v, 3)
    return row


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("folder")
    ap.add_argument("out_csv")
    ap.add_argument("--workers", type=int, default=max(1, (os.cpu_count() or 2) - 1))
    ap.add_argument("--limit", type=int, default=0)
    a = ap.parse_args(argv)
    paths = sorted(e.path for e in os.scandir(a.folder) if e.is_file() and e.name.lower().endswith(".ncp"))
    if a.limit:
        paths = paths[: a.limit]
    os.makedirs(os.path.dirname(os.path.abspath(a.out_csv)), exist_ok=True)
    done = 0
    with open(a.out_csv, "w", newline="", encoding="utf-8") as f, ProcessPoolExecutor(a.workers) as ex:
        wr = csv.DictWriter(f, fieldnames=FIELDS)
        wr.writeheader()
        for row in ex.map(_one, paths, chunksize=32):
            wr.writerow(row)
            done += 1
            if done % 1000 == 0:
                print(f"{done}/{len(paths)}", file=sys.stderr, flush=True)
    print(f"kirjutatud {done} rida -> {a.out_csv}", file=sys.stderr)


if __name__ == "__main__":
    main()
