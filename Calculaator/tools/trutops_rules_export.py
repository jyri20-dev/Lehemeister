"""TruTops Calculate'i reeglistikud (TcRegelwerk) → ConfigData/trutops_rules.json. Python 3 stdlib only.

Sisend: TruTopsi SYSTEM-andmebaasi PSV-eksport (sqlcmd, eraldaja "|", UTF-8 BOM), üks fail tabeli kohta:
  SYSTEM_TcRegelwerk.psv, SYSTEM_TcLaserTechnoTabRegelwerk.psv, SYSTEM_TcLaserTechnoTab.psv,
  SYSTEM_TcLaserbereich.psv, SYSTEM_TcNCZyklus.psv, SYSTEM_TcMaschinenGruppe.psv (+ <tabel>.columns.txt veerunimedega;
  sqlcmd lõikab pika veerurea 256 märgi pealt, siis kasutatakse skripti sisseehitatud veerunimesid).
Väljund (TRUMPFi andmed → .gitignore'is, ei kommitita):
  {"schema": 1, "source": {...}, "rules": {"<regelwerk_id>": {...}}, "lttRules": {"<ltt_id>": [regelwerk_id, ...]},
   "lttNames": {"<ltt_id>": "<LTT rea nimi>"}   (id-nihke kaitse: rakendus võrdleb laaditud loikeparameetrid.rpt rea nimega),
   "machines": {"<trutops_machine_id>": {"vmaxMs", "accelMs2", "jerkMs3", "ncCycle01ClassS", "ncCyclesS"}}}
Vaikimisi eksporditakse ainult machines.json masinate LTT gruppide ja võimsuste read (ltt_group × ltt_power_w).

Kasutus (repo juurest):
  python tools/trutops_rules_export.py --csv-dir "C:/.../analyys/trutops_db/csv"
  python tools/trutops_rules_export.py --csv-dir ... --groups TC16,TC30,TC41,TC44   (grupp ilma võimsuseta)
  python tools/trutops_rules_export.py --csv-dir ... --all                          (kõik 33 336 seost, ~5 MB)
"""
import argparse, json, sys
from datetime import datetime, timezone
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
DEFAULT_OUT = REPO / "src" / "Calculaator.App" / "ConfigData" / "trutops_rules.json"
DEFAULT_MACHINES = REPO / "src" / "Calculaator.App" / "ConfigData" / "machines.json"

# Veerunimed andmebaasi skeemist (INFORMATION_SCHEMA.COLUMNS), kui <tabel>.columns.txt on lõigatud või puudub.
KNOWN_COLUMNS = {
    "TcRegelwerk": (
        "m_id|m_bezeichnung|m_text_id|m_abdampfArt|m_schnText|m_kennzText|m_kennzKontur|m_koernen|m_schnSprintLas|"
        "m_kennzSprintLas|m_optionPCS|m_einstechen_GK|m_einstechen_MK|m_einstechen_KK|m_einstechart_GK|m_einstechart_MK|"
        "m_einstechart_KK|m_flaeche_min_GK|m_flaeche_min_MK|m_flaeche_min_KK|m_anfahrWeg_GK|m_anfahrWeg_MK|m_anfahrWeg_KK|"
        "m_anfahrRed_GK|m_anfahrRed_MK|m_anfahrRed_KK|m_vorschnitt_GK|m_vorschnitt_MK|m_vorschnitt_KK|m_vorschnittLaenge|"
        "m_vorschnittGeschw").split("|"),
    "TcLaserTechnoTabRegelwerk": ["m_laserTechnoTab_id", "m_regelWerk_id"],
    "TcLaserbereich": (
        "m_id|m_vxMax_m|m_vyMax_m|m_vzMax_m|m_ax_m|m_ay_m|m_az_m|m_xRuck_m|m_yRuck_m|m_zRuck_m|m_sprintlasTyp|m_pcsTyp|"
        "m_tPaWechselStd|m_tPaWechselMin|m_tPaWechselSec|m_tPaWechselMilli|m_tSchneidkopfWechselStd|m_tSchneidkopfWechsellMin|"
        "m_tSchneidkopfWechselSec|m_tSchneidkopfWechselMilli|m_tLaserTextSize1|m_tLaserTextSize100|m_hasPalettenWechsler|"
        "m_performancePaket").split("|"),
    "TcNCZyklus": "m_id|m_MaschTechno_id|m_SteuerungsVersion|m_SteuerungsVersionMin|m_SteuerungsVersionMax|m_NCZyklus|m_NCZyklusZeit".split("|"),
    "TcMaschinenGruppe": ["m_maschine_id", "m_gruppe", "m_laserTyp"],
}
# TcLaserTechnoTab: ainult vajalikud veerud (fail on 86 veeruga, columns.txt lõigatud); indeksid päisest või 0/1/2/3.
LTT_NEEDED = ["m_id", "m_bezeichnung", "m_gruppe", "m_laserLeistung"]


def read_psv(csv_dir, table, needed=None):
    """Read SYSTEM_<table>.psv → list of dicts keyed by column name."""
    path = Path(csv_dir) / f"SYSTEM_{table}.psv"
    if not path.is_file():
        sys.exit(f"puudub: {path}")
    rows = [l.rstrip("\r\n").split("|") for l in path.open(encoding="utf-8-sig") if l.strip()]
    if not rows:
        sys.exit(f"tühi: {path}")
    width = max(len(r) for r in rows)
    cols = None
    cpath = path.with_name(f"SYSTEM_{table}.columns.txt")
    if cpath.is_file():
        header = cpath.read_text(encoding="utf-8-sig").strip().split("|")
        if len(header) == width:
            cols = [h.strip() for h in header]
    if cols is None and table in KNOWN_COLUMNS and len(KNOWN_COLUMNS[table]) == width:
        cols = KNOWN_COLUMNS[table]
    if cols is None:
        if needed and cpath.is_file():
            header = [h.strip() for h in cpath.read_text(encoding="utf-8-sig").strip().split("|")]
            if all(n in header for n in needed):
                cols = header + [f"col{i}" for i in range(len(header), width)]
        if cols is None:
            sys.exit(f"{table}: veerunimesid ei leia ({cpath.name} on lõigatud ja sisseehitatud nimekiri ei sobi, {width} veergu)")
    out = []
    for r in rows:
        if len(r) < len(cols):
            r = r + [""] * (len(cols) - len(r))
        out.append(dict(zip(cols, r)))
    return out


def num(s, default=0.0):
    s = (s or "").strip()
    if not s or s.upper() == "NULL":
        return default
    try:
        return float(s.replace(",", "."))
    except ValueError:
        return default


def integer(s, default=0):
    return int(round(num(s, default)))


def flag(s):
    s = (s or "").strip().lower()
    return s in ("1", "true", "1.0")


def variant_of(name):
    """'AL020MD0-N2S0-30-2:TC30-…:1P' → '1P'; TC16 'ST059O50-6P' → '6P'; ilma eraldajata tühi."""
    name = (name or "").strip()
    if ":" in name:
        return name.rsplit(":", 1)[1].strip()
    if "-" in name:
        return name.rsplit("-", 1)[1].strip()
    return ""


def rule_json(r):
    return {
        "name": r["m_bezeichnung"].strip(),
        "variant": variant_of(r["m_bezeichnung"]),
        "areaMinGkCm2": num(r["m_flaeche_min_GK"]), "areaMinMkCm2": num(r["m_flaeche_min_MK"]), "areaMinKkCm2": num(r["m_flaeche_min_KK"]),
        "anfahrWegGk": num(r["m_anfahrWeg_GK"]), "anfahrWegMk": num(r["m_anfahrWeg_MK"]), "anfahrWegKk": num(r["m_anfahrWeg_KK"]),
        "anfahrRedGk": flag(r["m_anfahrRed_GK"]), "anfahrRedMk": flag(r["m_anfahrRed_MK"]), "anfahrRedKk": flag(r["m_anfahrRed_KK"]),
        "optionPcs": flag(r["m_optionPCS"]),
        "einstechenGk": flag(r["m_einstechen_GK"]), "einstechenMk": flag(r["m_einstechen_MK"]), "einstechenKk": flag(r["m_einstechen_KK"]),
        "einstechartGk": integer(r["m_einstechart_GK"]), "einstechartMk": integer(r["m_einstechart_MK"]), "einstechartKk": integer(r["m_einstechart_KK"]),
        "sprintLasCut": flag(r["m_schnSprintLas"]),
        "vorschnittGk": flag(r["m_vorschnitt_GK"]), "vorschnittMk": flag(r["m_vorschnitt_MK"]), "vorschnittKk": flag(r["m_vorschnitt_KK"]),
        "vorschnittLaengeMm": num(r["m_vorschnittLaenge"]), "vorschnittGeschw": num(r["m_vorschnittGeschw"]),
        "abdampfArt": integer(r["m_abdampfArt"]),
    }


# „0,1 s klass” = NC-tsüklid, mille aeg on masinal ~0,1 s suurusjärgus (torge/lõige/kontuurivahetus; A2 ptk 2, D ptk 3.5):
# STAR12 0,090–0,110 s, FIBER1/DISCL1 0,138–0,181 s, GAAS 0,144–0,229 s. Nurga püsikulu kandidaat on selle klassi tsükkel 93
# (STAR12 0,090, FIBER1/DISCL1 0,138, GAAS 0,147 = machines.json ltt_corner_cycle_s); tsükli 93 puudumisel klassi väikseim.
# Väärtus tuleb masina enda TcNCZyklus ridadest (2.7.15 otsis fikseeritud vahemikku 0,09…0,125 s ja andis FIBER1/DISCL1-le 0).
CLASS01_CYCLES = (7, 8, 9, 15, 16, 17, 21, 80, 81, 84, 91, 93, 116)
CLASS01_PREFERRED = 93


def nc_cycle_01_class(nc):
    """Masina „0,1 s klassi” aeg tema enda tsüklitest (nc: {tsükli nr (str): aeg s}); tsüklid puuduvad → 0."""
    if str(CLASS01_PREFERRED) in nc and nc[str(CLASS01_PREFERRED)] > 0:
        return nc[str(CLASS01_PREFERRED)]
    values = [nc[str(c)] for c in CLASS01_CYCLES if str(c) in nc and nc[str(c)] > 0]
    return min(values) if values else 0


def machine_json(bereich, cycles):
    """TcLaserbereich X-telg + TcNCZyklus uusima kontrolleriversiooni tsüklid; „0,1 s klass” masina enda tsüklitest (nc_cycle_01_class)."""
    newest = {}
    for c in cycles:
        cid = integer(c["m_NCZyklus"])
        vmax = c["m_SteuerungsVersionMax"].strip()
        prev = newest.get(cid)
        if prev is None or vmax > prev[0]:
            newest[cid] = (vmax, num(c["m_NCZyklusZeit"]))
    nc = {str(k): round(v[1], 4) for k, v in sorted(newest.items())}
    return {
        "vmaxMs": round(num(bereich["m_vxMax_m"]), 4) if bereich else 0,
        "accelMs2": num(bereich["m_ax_m"]) if bereich else 0,
        "jerkMs3": num(bereich["m_xRuck_m"]) if bereich else 0,
        "ncCycle01ClassS": round(nc_cycle_01_class(nc), 4),
        "ncCyclesS": nc,
    }


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--csv-dir", required=True, help="kaust SYSTEM_*.psv failidega (TruTopsi LocalDB PSV-eksport)")
    ap.add_argument("--out", default=str(DEFAULT_OUT), help=f"väljundfail (vaikimisi {DEFAULT_OUT.relative_to(REPO)})")
    ap.add_argument("--machines", default=str(DEFAULT_MACHINES), help="machines.json, mille ltt_group × ltt_power_w read eksporditakse")
    ap.add_argument("--groups", default="", help="LTT grupid komaga (nt TC16,TC30,TC41,TC44): grupi kõik võimsused; asendab --machines filtri")
    ap.add_argument("--all", action="store_true", help="kõik LTT read ja reeglistikud (filtrita)")
    ap.add_argument("--database", default="TCALCSYSTEM_SQL1 (LocalDB PSV-eksport)", help="allika kirjeldus source.database väljale")
    a = ap.parse_args()

    ltt = read_psv(a.csv_dir, "TcLaserTechnoTab", needed=LTT_NEEDED)
    links = read_psv(a.csv_dir, "TcLaserTechnoTabRegelwerk")
    regelwerk = {integer(r["m_id"]): r for r in read_psv(a.csv_dir, "TcRegelwerk")}
    bereich = {integer(r["m_id"]): r for r in read_psv(a.csv_dir, "TcLaserbereich")}
    zyklus = read_psv(a.csv_dir, "TcNCZyklus")
    gruppe = read_psv(a.csv_dir, "TcMaschinenGruppe")

    # Filter: (grupp, võimsus) paarid machines.json-ist; --groups: ainult grupp; --all: kõik.
    pairs, groups = set(), set()
    if a.all:
        note = "kõik LTT read"
    elif a.groups:
        groups = {g.strip().upper() for g in a.groups.split(",") if g.strip()}
        note = "LTT grupid " + ", ".join(sorted(groups))
    else:
        machines = json.loads(Path(a.machines).read_text(encoding="utf-8-sig"))
        for m in machines:
            g = str(m.get("ltt_group", "")).strip().upper()
            p = int(m.get("ltt_power_w") or 0)
            if g and p > 0:
                pairs.add((g, p))
                groups.add(g)
        if not pairs:
            sys.exit(f"{a.machines}: ühelgi masinal pole ltt_group/ltt_power_w")
        note = "machines.json LTT seosed " + ", ".join(f"{g} {p} W" for g, p in sorted(pairs))

    def keep(row):
        g = row["m_gruppe"].strip().upper()
        if a.all:
            return True
        if a.groups:
            return g in groups
        return (g, integer(row["m_laserLeistung"])) in pairs

    ltt_by_id = {integer(r["m_id"]): r for r in ltt if keep(r)}
    ltt_rules, rules, missing = {}, {}, 0
    for l in links:
        lid, rid = integer(l["m_laserTechnoTab_id"]), integer(l["m_regelWerk_id"])
        if lid not in ltt_by_id:
            continue
        if rid not in regelwerk:
            missing += 1
            continue
        ltt_rules.setdefault(lid, []).append(rid)
        if rid not in rules:
            rules[rid] = rule_json(regelwerk[rid])

    # Masinad: TcMaschinenGruppe gruppide masinad (filtri grupid või kõik).
    machine_ids = sorted({integer(r["m_maschine_id"]) for r in gruppe if a.all or r["m_gruppe"].strip().upper() in groups})
    cycles_by_machine = {}
    for c in zyklus:
        cycles_by_machine.setdefault(integer(c["m_MaschTechno_id"]), []).append(c)
    machines_json = {str(mid): machine_json(bereich.get(mid), cycles_by_machine.get(mid, [])) for mid in machine_ids
                     if mid in bereich or mid in cycles_by_machine}

    out = {
        "schema": 1,
        "source": {
            "exportedAt": datetime.now(timezone.utc).astimezone().isoformat(timespec="seconds"),
            "database": a.database,
            "groups": sorted(groups) if groups else [],
            "lttRowCount": len(ltt_by_id),
            "note": f"tools/trutops_rules_export.py; {note}; TcRegelwerk {len(regelwerk)} rida, seoseid kokku {len(links)}",
        },
        "rules": {str(k): rules[k] for k in sorted(rules)},
        "lttRules": {str(k): ltt_rules[k] for k in sorted(ltt_rules)},
        "lttNames": {str(k): ltt_by_id[k]["m_bezeichnung"].strip() for k in sorted(ltt_rules)},
        "machines": machines_json,
    }
    out_path = Path(a.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(out, ensure_ascii=False, separators=(",", ":")), encoding="utf-8", newline="\n")
    per = [len(v) for v in ltt_rules.values()]
    print(f"{out_path}: {len(rules)} reeglit, {sum(per)} seost {len(ltt_rules)} LTT reale ({len(ltt_by_id)} filtreeritud rida, "
          f"{len(ltt_by_id) - len(ltt_rules)} ilma reeglistikuta), reegleid rea kohta max {max(per) if per else 0}, "
          f"{len(machines_json)} masinat; {out_path.stat().st_size / 1024:.0f} KB")
    if missing:
        print(f"hoiatus: {missing} seost viitab puuduvale reeglistikule")


if __name__ == "__main__":
    main()
