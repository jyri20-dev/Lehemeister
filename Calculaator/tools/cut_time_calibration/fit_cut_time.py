"""Lõikeaja kalibreerimine, samm 2: mudeli sobitamine ja kalibreerimistabeli kirjutamine.

Sisend: extract_ncp.py CSV (üks rida BySofti programmi = ühe lehe kohta).
Väljund:
  * kalibreerimistabel (JSON, ainult agregeeritud koefitsiendid ja päritolu) -> --out-json
  * täpsustabel (CSV + Markdown, kihtide kaupa enne/pärast) -> --report-dir (repo-väline)

Mudel kihi (materjaliperekond × gaas × paksus) kohta, BySofti Cuttingtime sekundites ühe lehe kohta:
    aeg_s = kontuuripikkus_mm / v_mm_min × 60 + kontuurid × t_läbistus_s + detailid × t_detail_s [+ lehe konstant]
  * kontuuripikkus = detailide lõikekontuurid (ilma sisenemiste ja märkimiseta) = kalkulaatori „Perimeeter”;
  * kontuurid = läbistuste arv kalkulaatori moodi (üks läbistus kontuuri kohta);
  * detailid = paigutatud detailide arv (kiirkäik detailide vahel, sisenemised, jäägi tükeldamine jaotuvad siia).
STAR12 BySofti Cuttingtime ei sisalda lehe vahetust; vabaliiget (lehe kohta) mudelis pole; --compare-intercept sobitab
selle lisaks ja trükib kontrollvalimi võrdluse (tarnitavat tabelit see ei muuda). FIBER1 Cuttingtime sisaldab lehe kohta
≈ 52 s (laua vahetus 25 + serva otsing 18 + pea kalibreerimine 9): --sheet-time-s 52 lahutab selle igast programmist üks
kord lehe kohta (sobitus ja kontroll võrdlevad mudel + 52 s täis-Cuttingtime'iga, koefitsiendid on detaili aeg ilma lehe
konstandita) ja kirjutab sheet_time_s[masin].
Sobitus: mittenegatiivne vähimruutude meetod suhtelise vea L1-normiga (IRLS), sest hinnatakse mediaanset % viga.

Kontrollvalim ajas: treening = aasta <= --train-until (vaikimisi 2024), kontroll = hilisemad aastad.
Tarnitav tabel sobitatakse kõigil andmetel (kaasa arvatud 2025–2026 praktika, nt N2 paksemal mustal terasel).

Kasutus:
    python tools/cut_time_calibration/fit_cut_time.py <ncp_programs.csv> --config src/Calculaator.App/ConfigData \
        --out-json src/Calculaator.App/ConfigData/cut_time_calibration.json --report-dir <väljaspool repot>
    FIBER1 (2.7.16; teiste masinate kirjed ja päritolu jäävad, Jüri valim sobitusest välja):
    python tools/cut_time_calibration/fit_cut_time.py <fiber1_ncp_programs.csv> --machine fiiber --sheet-time-s 52 \
        --exclude-files <B_star_fiiber.csv> --exclude-machine FIBER1 --config src/Calculaator.App/ConfigData \
        --merge-into src/Calculaator.App/ConfigData/cut_time_calibration.json \
        --out-json src/Calculaator.App/ConfigData/cut_time_calibration.json --report-dir <väljaspool repot>
Valideerimiseks: --holdout-json <tee> kirjutab ainult treeningandmetel (aasta <= --train-until, aastapõhise jaotusega kihid)
sobitatud kihid samas kujus, et kalkulaatori harness saaks kontrollvalimit hinnata ilma andmeleketa.
"""
from __future__ import annotations

import argparse
import datetime as dt
import json
import math
import os

import numpy as np
import pandas as pd
from scipy.optimize import nnls

MACHINE_ID = "star12"  # vaikimisi masin; --machine muudab
MIN_N = 30            # kihis vähemalt nii palju programme, muidu kalibreerimata
MIN_TRAIN, MIN_TEST = 20, 10

# BySofti MaterialCode -> kalkulaatori kalibreerimisperekond. Mustal terasel valib BySoft koodi paksuse järgi
# (DC01 <= 3 mm, DD11 4–12 mm, RuukkiLaser250C 15–25 mm), seega on need üks perekond.
BYSOFT_FAMILY = {
    "DD11": "must_teras", "DC01": "must_teras", "RuukkiLaser250C": "must_teras", "S235JR": "must_teras",
    "1.4301": "roostevaba",
    "AW5754": "alumiinium", "AW5083": "alumiinium", "AW6082": "alumiinium",
    "DX51D": "tsingitud", "DC01+ZE": "tsingitud",
    "CuZn37": "messing", "CuZn39": "messing",
    "OF-Cu": "vask",
}

# Kalkulaatori materjal (grupp + mark) -> perekond. Esimene sobiv reegel võidab; family = null tähendab
# teadlikult kalibreerimata (mitte-metall või ebaselge mark). Vt README.md.
MATERIAL_RULES = [
    {"family": None, "mark_regex": r"kumm|\bpom\b|plastik|polüst|titaan|tsink|nikkel|pronks|ramax",
     "note": "mitte-teras või ebaselge (kumm, plastik, titaan, tsink, nikkel, pronks, Ramax): kalibreerimata"},
    {"family": "alumiinium", "mark_regex": r"\bAW[\s-]?\d{4}|alumiinium",
     "note": "AWxxxx või 'alumiinium' märgis, sõltumata grupist (nt AW5754 musta terase grupis)"},
    {"family": "roostevaba", "mark_regex": r"\b(EN\s?)?1[.,]4\d{3}|AISI\s?-?[34]\d\d|\b253\s?MA\b",
     "note": "EN 1.4xxx / AISI 3xx–4xx / 253MA (EN 1.4835), sõltumata grupist"},
    {"family": "tsingitud", "mark_regex": r"\+Z|\+AZ|\+ZE|\+ZM|DX5\dD|S\d{3}GD|\bZM\d",
     "note": "tsingitud leht (DX51D, +Z, +ZE, +AZ, ZM): BySoftis eraldi parameetrid, andmeid vähe"},
    {"family": "messing", "mark_regex": r"messing|CuZn|CW[56]\d\d[LN]|\bMS\s?\d\d",
     "note": "messing: andmeid vähe"},
    {"family": "vask", "mark_regex": r"vask|CW0\d\dA|CuOf|OF-Cu",
     "note": "vask: andmeid vähe"},
    {"family": "must_teras", "groups": ["must_teras"],
     "note": "ülejäänud musta terase grupp (S235/S355, DC01, DD11, Domex, Strenx, Hardox jt) = BySofti DC01/DD11/RuukkiLaser250C"},
    {"family": None, "groups": ["roostevaba"],
     "note": "roostevaba grupis, kuid mark ei ole roostevaba (nt 13CrMo4-5, 42CrMo, AISI 5140, vedruteras): kalibreerimata"},
    {"family": "alumiinium", "groups": ["alumiinium"], "note": "alumiiniumi grupp"},
]

# Kalkulaatori praegune valem (PricingService @ 2bcc55d), „enne” võrdluseks.
BASE_SPEEDS = {
    "must_teras": ([1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20], [6000, 4200, 2800, 2000, 1400, 1100, 700, 500, 400, 280, 180]),
    "roostevaba": ([1, 2, 3, 4, 5, 6, 8, 10, 12], [5000, 3500, 2400, 1700, 1200, 900, 550, 380, 260]),
    "alumiinium": ([1, 2, 3, 4, 5, 6, 8, 10], [7000, 5000, 3600, 2600, 1900, 1400, 900, 600]),
    "eri": ([1, 2, 3, 4, 5, 6], [4000, 2800, 2000, 1400, 1000, 800]),
}
FAMILY_GROUP = {"must_teras": "must_teras", "roostevaba": "roostevaba", "alumiinium": "alumiinium"}


def _interp(xs, ys, x):
    if x <= xs[0]:
        return ys[0]
    if x >= xs[-1]:
        return ys[-1]
    for i in range(len(xs) - 1):
        if xs[i] <= x <= xs[i + 1]:
            t = (x - xs[i]) / (xs[i + 1] - xs[i])
            return ys[i] + t * (ys[i + 1] - ys[i])
    return ys[-1]


class OldCalculator:
    """PricingService.Calculate lõikeaja osa enne kalibreerimist (setup eraldi)."""

    def __init__(self, config_dir, machine_id=None):
        self.machine_id = machine_id or MACHINE_ID
        self.rules = json.load(open(os.path.join(config_dir, "technologies.json"), encoding="utf-8"))
        machines = json.load(open(os.path.join(config_dir, "machines.json"), encoding="utf-8"))
        m = next(x for x in machines if x["id"] == self.machine_id)
        self.power = float(m.get("power_kw", 0))
        self.pierce = float(m.get("pierce_time", 0.5))
        self.setup = float(m.get("setup_time", 0.3))
        self.rapid = float(m.get("rapid_mm_min", m.get("rapid_speed_mm_min", 30000.0)))

    def rule(self, group, t):
        c = [r for r in self.rules if r.get("enabled", True)
             and (not r.get("machine_id") or r["machine_id"].lower() == self.machine_id)
             and (not r.get("material_group") or r["material_group"] == group)
             and r.get("thickness_min_mm", 0) - 0.001 <= t <= r.get("thickness_max_mm", 1e300) + 0.001]
        width = lambda r: (r.get("thickness_max_mm", 1e300) - r.get("thickness_min_mm", 0)) or 1e300
        c.sort(key=lambda r: (-r.get("priority", 0), -bool(r.get("machine_id")), -bool(r.get("material_key")),
                              -bool(r.get("material_mark")), -bool(r.get("material_group")), abs(width(r))))
        return c[0] if c else None

    def part_minutes(self, group, t, perim, pierces, w, h):
        r = self.rule(group, t)
        if r and r.get("cut_speed_mm_min"):
            speed = r["cut_speed_mm_min"]
        else:
            xs, ys = BASE_SPEEDS.get(group, BASE_SPEEDS["must_teras"])
            speed = max(100, _interp(xs, ys, t) * (math.sqrt(self.power / 24.0) if self.power > 0 else 1))
        rapid_speed = (r or {}).get("rapid_speed_mm_min") or self.rapid
        pierce_s = (r or {}).get("pierce_time_sec", self.pierce)
        kerf = (r or {}).get("kerf_mm") or 0.0
        lead = (r or {}).get("lead_in_mm") or max(1.5 * kerf, 2.0 if kerf > 0 else 0.0)
        rf = (r or {}).get("rapid_factor") or 1.0
        p = max(1, pierces)
        w, h = max(w, 1), max(h, 1)
        rapid = ((w + h) * 1.35 + max(w, h) * 0.75 + p * max(min(w, h) * 0.35, 12.0)) * rf
        return (perim + lead * p + kerf * p * 2) / max(speed, 1) + p * pierce_s / 60 + rapid / max(rapid_speed, 1)

    def program_seconds(self, family, t, part_types_json, with_setup=False):
        group = FAMILY_GROUP[family]
        total = 0.0
        for perim, n_contours, w, h, count in json.loads(part_types_json):
            total += count * self.part_minutes(group, t, perim, n_contours, w, h) + (self.setup if with_setup else 0)
        return total * 60


FEATURES = ["part_contour_len", "calc_pierces", "n_placements"]

# Päritolu tekst masina kaupa (provenance.source / source_folder).
SOURCES = {
    "star12": "BySoft 7 NC-programmid (.ncp), ProcessInfo Cuttingtime (s, üks leht; G29 H lehekordus ei korruta seda); "
              "masin STAR12 = ByStar Fiber 6225, 12 kW, lõikepea L605",
    "fiiber": "BySoft 7 NC-programmid (.ncp), ProcessInfo Cuttingtime (s, üks leht, sisaldab lehe konstanti ≈ 52 s); "
              "masin FIBER1 = ByStar Fiber 3015, 6 kW, lõikepea L300",
}
SOURCE_FOLDERS = {"star12": r"Andmed\Paigutused (pingid)\STAR12", "fiiber": r"\\192.168.0.5\fiber1"}


def fit_l1(X, y, iters=40, offset=0.0):
    """min Σ |(X·c + offset) / y − 1|, c >= 0 (IRLS; vähimruutude algus). offset = lehe konstant (s) programmi kohta."""
    t = y - offset
    sc = np.maximum(np.abs(X / y[:, None]).max(0), 1e-12)
    w = 1 / y
    c = np.zeros(X.shape[1])
    for _ in range(iters):
        coef, _ = nnls((X * w[:, None]) / sc, t * w)
        c = coef / sc
        r = np.abs((X @ c + offset) / y - 1)
        w = 1 / y / np.sqrt(np.maximum(r, 0.01))
    return c


def metrics(pred, y):
    r = pred / y
    ape = np.abs(r - 1)
    return dict(mdape=float(np.median(ape) * 100), within15=float(np.mean(ape <= 0.15) * 100),
                median_ratio=float(np.median(r)), n=int(len(y)))


def coef_row(c):
    return dict(cut_speed_mm_min=round(60.0 / c[0]) if c[0] > 0 else None,
                pierce_time_s=round(float(c[1]), 3), part_time_s=round(float(c[2]), 3))


def predict(row_coef, X, offset=0.0):
    c = np.array([60.0 / row_coef["cut_speed_mm_min"], row_coef["pierce_time_s"], row_coef["part_time_s"]])
    return X @ c + offset


def finite_round(v, k):
    """JSON-i ei tohi minna NaN (kalkulaator ei loe seda): mittelõplik → None."""
    return round(float(v), k) if v is not None and np.isfinite(v) else None


def exclude_set(csv_path, machine=None):
    """Failinimed, mis jäetakse sobitusest välja (nt Jüri valim B_star_fiiber.csv; veerg file, valikuline veerg machine)."""
    ex = pd.read_csv(csv_path, low_memory=False)
    if machine and "machine" in ex.columns:
        ex = ex[ex.machine.astype(str).str.upper() == machine.upper()]
    return set(ex.file.astype(str))


def merge_calibration(base, out, machine_id, sheet):
    """--merge-into: teiste masinate kirjed, päritolu ja kõik muud võtmed jäävad; selle masina kirjed asendatakse (lõppu),
    kirjutatakse sheet_time_s[masin] ja provenance_by_machine[masin]. STAR12 (tabeli esimene masin) uuendab ka ülemist
    provenance't. uncalibrated_strata: selle masina read asendatakse (ilma machine_id-ta vanad read = star12)."""
    merged = dict(base)
    merged["entries"] = [e for e in base.get("entries", []) if e.get("machine_id") != machine_id] + out["entries"]
    strata_owner = lambda s: s.get("machine_id", "star12")
    merged["uncalibrated_strata"] = [s for s in base.get("uncalibrated_strata", []) if strata_owner(s) != machine_id] \
        + [dict(s, machine_id=machine_id) for s in out["uncalibrated_strata"]]
    prov = out["provenance"]
    pbm = dict(base.get("provenance_by_machine", {}))
    pbm[machine_id] = {k: prov[k] for k in ("source", "date_from", "date_to", "programs_used", "generated", "holdout_pooled")}
    pbm[machine_id].update({k: prov[k] for k in ("source_folder", "programs_in_folder", "programs_with_cuttingtime",
                                                 "recent_from", "fit", "holdout", "not_included", "excluded_programs")
                            if k in prov})
    merged["provenance_by_machine"] = pbm
    if machine_id == "star12":
        merged["provenance"] = prov
    st = dict(base.get("sheet_time_s", {}))
    if sheet > 0:
        st[machine_id] = sheet
    else:
        st.pop(machine_id, None)
    if st:
        merged["sheet_time_s"] = st
    else:
        merged.pop("sheet_time_s", None)
    note = ("Masinal, millel on sheet_time_s (FIBER1 52 s), lahutati sobitusel igast BySofti Cuttingtime-ist üks lehe konstant: "
            "koefitsiendid on detaili aeg ilma lehe konstandita (see on masinaaja lehe tsükkel).")
    if st and note not in merged.get("description", ""):
        merged["description"] = (merged.get("description", "") + " " + note).strip()
    return merged


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("csv")
    ap.add_argument("--config", required=True, help="kalkulaatori ConfigData (technologies.json, machines.json)")
    ap.add_argument("--out-json", required=True)
    ap.add_argument("--report-dir", required=True)
    ap.add_argument("--train-until", type=int, default=2024)
    ap.add_argument("--machine", default=MACHINE_ID, help="masina id kalkulaatoris (vaikimisi star12; FIBER1 = fiiber)")
    ap.add_argument("--sheet-time-s", type=float, default=0.0,
                    help="lehe konstant s, mis lahutatakse igast programmi Cuttingtime-ist üks kord lehe kohta (FIBER1 52)")
    ap.add_argument("--merge-into", default=None,
                    help="olemasolev cut_time_calibration.json: teiste masinate kirjed, päritolu ja muud võtmed jäävad alles")
    ap.add_argument("--exclude-files", default=None, help="CSV (veerg file), mille programmid jäetakse sobitusest välja")
    ap.add_argument("--exclude-machine", default=None, help="--exclude-files CSV-st ainult selle masina read (veerg machine)")
    ap.add_argument("--holdout-json", default=None,
                    help="kirjuta ka ainult treeningandmetel sobitatud kihid (valideerimise harnessile; mitte tarnimiseks)")
    ap.add_argument("--compare-intercept", action="store_true",
                    help="sobita lisaks lehe kohta vabaliikmega ja trüki kontrollvalimi võrdlus (tabelit ei muuda)")
    a = ap.parse_args(argv)
    machine_id = a.machine.strip()
    sheet = float(a.sheet_time_s or 0.0)

    raw = pd.read_csv(a.csv, low_memory=False)
    excluded = 0
    if a.exclude_files:
        ex = exclude_set(a.exclude_files, a.exclude_machine)
        mask = raw.file.astype(str).isin(ex)
        excluded = int(mask.sum())
        raw = raw[~mask]
    total_programs = len(raw)
    d = raw[(raw.cuttingtime_s > 0) & (raw.n_placements > 0) & (raw.part_contour_len > 0)
            & (raw.thickness > 0) & (raw.n_unknown_placements == 0)
            & (raw.parse_warnings.fillna("") == "")].copy()
    with_ct = int((raw.cuttingtime_s > 0).sum())
    d["family"] = d.material_code.map(BYSOFT_FAMILY)
    unmapped = d[d.family.isna()].material_code.value_counts().to_dict()
    d = d[d.family.notna() & d.gas.isin(["N2", "O2"])]
    d["T"] = d.cuttingtime_s.astype(float)
    # Viimase 12 kuu praktika automaatse gaasi valikuks (nt must teras 8–15 mm liikus 2025. a teisel poolel O2 -> N2).
    recent_from = (pd.Timestamp(d.mtime.max()) - pd.Timedelta(days=365)).strftime("%Y-%m-%d")
    d["recent"] = d.mtime >= recent_from
    old = OldCalculator(a.config, machine_id)
    d["before_s"] = [old.program_seconds(f, t, j) if f in FAMILY_GROUP else np.nan
                     for f, t, j in zip(d.family, d.thickness, d.part_types_json)]
    d["before_setup_s"] = [old.program_seconds(f, t, j, True) if f in FAMILY_GROUP else np.nan
                           for f, t, j in zip(d.family, d.thickness, d.part_types_json)]

    entries, report, skipped, holdout_entries = [], [], [], []
    test_after, test_before, test_ids = [], [], []
    test_after_int, intercepts = [], []  # --compare-intercept: sama kontrollvalim, mudel + vabaliige lehe kohta
    for (fam, gas, t), g in d.groupby(["family", "gas", "thickness"]):
        g = g.sort_values("mtime")
        X, y = g[FEATURES].values.astype(float), g["T"].values
        if len(g) < MIN_N:
            skipped.append(dict(family=fam, gas=gas, thickness=t, n=len(g)))
            continue
        final = coef_row(fit_l1(X, y, offset=sheet))
        if final["cut_speed_mm_min"] is None:
            skipped.append(dict(family=fam, gas=gas, thickness=t, n=len(g), reason="v=0"))
            continue
        fin = metrics(predict(final, X, sheet), y)
        tr, te = g[g.year <= a.train_until], g[g.year > a.train_until]
        split = f"treening <= {a.train_until}, kontroll {a.train_until + 1}+"
        if len(tr) < MIN_TRAIN or len(te) < MIN_TEST:
            k = int(len(g) * 0.6)  # ajaline 60/40 kihi sees, kui aastapõhist valimit pole
            tr, te = g.iloc[:k], g.iloc[k:]
            split = "ajaline 60/40 kihi sees"
        hold = coef_row(fit_l1(tr[FEATURES].values.astype(float), tr["T"].values, offset=sheet))
        Xte, yte = te[FEATURES].values.astype(float), te["T"].values
        after = metrics(predict(hold, Xte, sheet), yte) if hold["cut_speed_mm_min"] else None
        before = metrics(te.before_s.values, yte)
        before_setup = metrics(te.before_setup_s.values, yte)
        if after and split.startswith("treening"):
            test_after += list(predict(hold, Xte, sheet) / yte)
            test_before += list(te.before_s.values / yte)
            holdout_entries.append(dict(machine_id=machine_id, family=fam, gas=gas, thickness_mm=float(t), **hold,
                                        n=len(tr), n_recent=0, holdout=split, holdout_n_train=len(tr), holdout_n_test=len(te)))
            if a.compare_intercept:
                ones = lambda M: np.hstack([M, np.ones((len(M), 1))])
                c_int = fit_l1(ones(tr[FEATURES].values.astype(float)), tr["T"].values, offset=sheet)
                test_after_int += list((ones(Xte) @ c_int + sheet) / yte)
                intercepts.append((f"{fam} {gas} {t:g} mm", float(fit_l1(ones(X), y, offset=sheet)[3])))
        entry = dict(machine_id=machine_id, family=fam, gas=gas, thickness_mm=float(t), **final,
                     n=len(g), n_recent=int(g.recent.sum()), date_from=str(g.mtime.min()), date_to=str(g.mtime.max()),
                     fit_mdape_pct=round(fin["mdape"], 1),
                     holdout=split, holdout_n_train=len(tr), holdout_n_test=len(te),
                     holdout_mdape_pct=round(after["mdape"], 1) if after else None,
                     holdout_within15_pct=round(after["within15"], 0) if after else None,
                     before_holdout_mdape_pct=finite_round(before["mdape"], 1),
                     bysoft_codes=sorted(g.material_code.unique().tolist()))
        entries.append(entry)
        report.append(dict(stratum=f"{fam} {gas} {t:g} mm", n=len(g), split=split, n_train=len(tr), n_test=len(te),
                           before_mdape=before["mdape"], before_within15=before["within15"],
                           before_ratio=before["median_ratio"], before_setup_ratio=before_setup["median_ratio"],
                           after_mdape=after["mdape"] if after else None,
                           after_within15=after["within15"] if after else None,
                           after_ratio=after["median_ratio"] if after else None,
                           v=final["cut_speed_mm_min"], tp=final["pierce_time_s"], tn=final["part_time_s"],
                           fit_mdape=fin["mdape"]))

    gas_n = d.groupby(["family", "gas", "thickness"]).size()
    rep = pd.DataFrame(report)
    ta, tb = np.array(test_after), np.array(test_before)
    tb = tb[np.isfinite(tb)]  # „enne” valemit pole perekonnal, mida vana kalkulaator ei tundnud (nt tsingitud)
    pooled = dict(n=len(ta), after_mdape=float(np.median(np.abs(ta - 1)) * 100),
                  after_within15=float(np.mean(np.abs(ta - 1) <= 0.15) * 100),
                  before_mdape=finite_round(np.median(np.abs(tb - 1)) * 100, 3) if len(tb) else None,
                  before_within15=finite_round(np.mean(np.abs(tb - 1) <= 0.15) * 100, 3) if len(tb) else None,
                  before_ratio=finite_round(np.median(tb), 3) if len(tb) else None, after_ratio=float(np.median(ta)))
    if len(tb) and len(tb) < len(ta):
        pooled["before_n"] = int(len(tb))
    calibrated = {(e["family"], e["gas"], e["thickness_mm"]) for e in entries}
    used = d[[k in calibrated for k in zip(d.family, d.gas, d.thickness.astype(float))]]
    out = {
        "schema_version": 1,
        "description": "Lõikeaja kalibreerimine BySofti arvutatud lõikeaja järgi. aeg_s = perimeeter_mm / "
                       "cut_speed_mm_min × 60 + läbistused × pierce_time_s + part_time_s (detaili kohta). "
                       "Paksuste vahel interpoleeritakse lineaarselt; automaatne gaas = selle masina viimase 12 kuu "
                       "(n_recent) enim kasutatud gaas. Kalibreeritud paksuste servast kuni 1 mm väljas kasutatakse "
                       "lähimat kihti, kaugemal, teistel masinatel ja kaardistamata materjalidel tehnoloogiareegleid "
                       "(mõlemal juhul kalibreerimata).",
        "provenance": {
            "source": SOURCES.get(machine_id, SOURCES["star12"]),
            "source_folder": SOURCE_FOLDERS.get(machine_id, ""),
            "programs_in_folder": total_programs,
            "programs_with_cuttingtime": with_ct,
            "programs_used": int(len(used)),
            "date_from": str(used.mtime.min()),
            "date_to": str(used.mtime.max()),
            "recent_from": recent_from,
            "generated": dt.date.today().isoformat(),
            "generator": "tools/cut_time_calibration/extract_ncp.py + fit_cut_time.py",
            "fit": "mittenegatiivne L1 suhtelise vea järgi (IRLS), kiht = perekond × gaas × paksus, vähemalt "
                   f"{MIN_N} programmi" + (f"; lehe konstant {sheet:g} s programmi kohta lahutatud" if sheet > 0 else ""),
            "holdout": f"treening <= {a.train_until}, kontroll {a.train_until + 1}–; kui kihis pole piisavalt, "
                       "ajaline 60/40",
            "holdout_pooled": {k: round(v, 3) if isinstance(v, float) else v for k, v in pooled.items()},
            "not_included": ("lehe konstant (sheet_time_s), töö seadistus, märkimine (S2) ja kile aurustamine (S7)" if sheet > 0
                             else "lehe vahetus ja töö seadistus (BySofti Cuttingtime neid ei sisalda), märkimine"),
            **({"excluded_programs": excluded} if excluded else {}),
        },
        "bysoft_material_map": BYSOFT_FAMILY,
        "material_rules": MATERIAL_RULES,
        "entries": sorted(entries, key=lambda e: (e["machine_id"], e["family"], e["gas"], e["thickness_mm"])),
        "uncalibrated_strata": [dict(s, thickness=float(s["thickness"])) for s in skipped],
    }
    if a.merge_into:
        with open(a.merge_into, encoding="utf-8") as f:
            out = merge_calibration(json.load(f), out, machine_id, sheet)
    elif sheet > 0:
        out["sheet_time_s"] = {machine_id: sheet}
    os.makedirs(os.path.dirname(os.path.abspath(a.out_json)), exist_ok=True)
    with open(a.out_json, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, ensure_ascii=False, indent=2)
        f.write("\n")
    if a.holdout_json:
        hold_out = {"note": "VALIDEERIMISEKS, mitte tarnimiseks: kihid sobitatud ainult treeningandmetel "
                            f"(aasta <= {a.train_until}, aastapõhise jaotusega kihid)",
                    "material_rules": MATERIAL_RULES, "entries": holdout_entries}
        if sheet > 0:
            hold_out["sheet_time_s"] = {machine_id: sheet}
        with open(a.holdout_json, "w", encoding="utf-8", newline="\n") as f:
            json.dump(hold_out, f, ensure_ascii=False, indent=2)

    os.makedirs(a.report_dir, exist_ok=True)
    rep.to_csv(os.path.join(a.report_dir, "accuracy_by_stratum.csv"), index=False)
    lines = ["| Kiht | n | kontroll | n treen/kontr | enne MdAPE | enne ±15% | enne mediaan suhe | pärast MdAPE | "
             "pärast ±15% | v mm/min | t_läbistus s | t_detail s |",
             "|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|"]
    for r in report:
        lines.append(f"| {r['stratum']} | {r['n']} | {'aastad' if r['split'].startswith('treening') else '60/40'} | "
                     f"{r['n_train']}/{r['n_test']} | {r['before_mdape']:.0f} % | {r['before_within15']:.0f} % | "
                     f"{r['before_ratio']:.2f} | "
                     + (f"{r['after_mdape']:.1f} % | {r['after_within15']:.0f} % | " if r['after_mdape'] is not None else "— | — | ")
                     + f"{r['v']} | {r['tp']:.2f} | {r['tn']:.2f} |")
    fmt = lambda v, f: "—" if v is None else format(v, f)
    lines.append(f"| **Kokku (aastapõhine kontroll)** | | | {pooled['n']} | {fmt(pooled['before_mdape'], '.0f')} % | "
                 f"{fmt(pooled['before_within15'], '.0f')} % | {fmt(pooled['before_ratio'], '.2f')} | {pooled['after_mdape']:.1f} % | "
                 f"{pooled['after_within15']:.0f} % | | | |")
    md = "\n".join(lines)
    with open(os.path.join(a.report_dir, "accuracy_by_stratum.md"), "w", encoding="utf-8") as f:
        f.write(md + "\n")
    print(md)
    # Kiirus peaks paksusega kahanema; õhukesel lehel määrab aja kiirendus ja väikesed detailid, seega on
    # sobitatud „kiirus” seal efektiivne suurus. Mittemonotoonsed kohad trükitakse ülevaatuseks.
    for (fam, gas), g in pd.DataFrame(entries).groupby(["family", "gas"]):
        g = g.sort_values("thickness_mm")
        v = g.cut_speed_mm_min.values
        bad = [f"{a:g}->{b:g} mm ({va}->{vb})" for a, b, va, vb in
               zip(g.thickness_mm.values, g.thickness_mm.values[1:], v, v[1:]) if vb > va]
        if bad:
            print(f"mittemonotoonne kiirus {fam} {gas}: " + "; ".join(bad))
    if a.compare_intercept and test_after_int:
        ti = np.array(test_after_int)
        print(f"\nvabaliige lehe kohta (aastapõhine kontroll, n={len(ti)}): "
              f"MdAPE {np.median(np.abs(ta - 1)) * 100:.1f} % -> {np.median(np.abs(ti - 1)) * 100:.1f} %, "
              f"±15 % sees {np.mean(np.abs(ta - 1) <= 0.15) * 100:.0f} % -> {np.mean(np.abs(ti - 1) <= 0.15) * 100:.0f} %")
        iv = [v for _, v in intercepts]
        print(f"vabaliige kõigil andmetel: {min(iv):.1f}–{max(iv):.1f} s lehe kohta, mediaan {np.median(iv):.1f} s; "
              + ", ".join(f"{k} {v:.1f}" for k, v in intercepts if v > 0))
    print(f"\nmasin {machine_id}, lehe konstant {sheet:g} s, sobitusest välja jäetud {excluded} programmi; "
          f"kontroll (aastapõhine) n = {pooled['n']}: MdAPE {pooled['after_mdape']:.2f} %, ±15 % sees {pooled['after_within15']:.1f} %, "
          f"mediaansuhe {pooled['after_ratio']:.3f}")
    print("\nkalibreerimata kihid (n < %d):" % MIN_N, ", ".join(f"{s['family']} {s['gas']} {s['thickness']:g} ({s['n']})" for s in skipped))
    print("kaardistamata BySofti koodid:", unmapped)
    print("gaasi jaotus:", gas_n.to_dict())


if __name__ == "__main__":
    main()
