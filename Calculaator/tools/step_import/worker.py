"""worker.py - batch worker of the STEP import (Calculaator, coming in 2.7.27).

    python worker.py <request.json> <response.json>

One process analyses many STEP files (the start of OCP takes 1-6 s, a file about 0.1 s).  The calculator (StepImportService)
starts it hidden, watches progress.json and results.jsonl, and restarts it after the file that stalled or crashed.

request.json (UTF-8):
    {"version": 1,
     "inputs":  [{"id": "f0", "path": "C:\\\\...\\\\x.step"}, ...],
     "options": {"flatten_tol": 0.02, "poly_defl": 0.01, "max_thickness": 40, "min_width_over_t": 1.5,
                 "max_protrusion_frac": 0.05, "geometry": true},
     "results":  "<path of results.jsonl>",   (optional, default: next to response.json)
     "progress": "<path of progress.json>",   (optional)
     "cancel":   "<path of a flag file>"}     (optional: when the file exists the worker stops after the current file)

results.jsonl   one line per finished file, written and flushed at once (so a crash does not lose the finished files):
    {"id": "f0", "ok": true, "read_s", "total_s", "occurrences", "prototypes", "assembly": {...}, "header": {...},
     "parts": [{"index", "name", "name_source", "instances", "class": "flat|bent|not_sheet|error", "subtype", "reason",
                "thickness_mm", "bbox_mm", "flags", "warnings", "shape_key", ...}]}      (see README.md, schema 1)
    {"id": "f1", "ok": false, "error": "..."}                                         (a failing file never stops the batch)
progress.json   {"done": n, "total": m, "current": "<id of the file being analysed>", "started": <unix time>}, replaced atomically
                before every file
response.json   summary at the end: {"schema": 1, "engine": {...}, "elapsed_s", "done", "total", "cancelled", "files": [...]};
                a failure of the whole worker (OCP missing, unreadable request): {"error": "...", "code": "..."} and exit code 1.

stdout is not used (OCCT prints to it; it is redirected to NUL), NaN / infinity become null (allow_nan=False).
"""
import json
import math
import os
import sys
import time

# numpy's OpenBLAS reserves thread buffers for every logical core: 0.75-1.4 GB of commit memory per process and native crashes
# when the commit limit is reached (measured 05.10.2026).  Must be set before numpy is imported.
for _name in ("OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS"):
    os.environ.setdefault(_name, "1")

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

SCHEMA = 1


def silence_stdout():
    """OCCT writes its messages to the C stdout; the protocol uses files only."""
    try:
        sys.stdout.flush()
        fd = os.open(os.devnull, os.O_WRONLY)
        os.dup2(fd, 1)
        os.close(fd)
    except OSError:
        pass


def sanitize(o):
    if isinstance(o, float):
        return o if math.isfinite(o) else None
    if isinstance(o, dict):
        return {k: sanitize(v) for k, v in o.items()}
    if isinstance(o, (list, tuple)):
        return [sanitize(v) for v in o]
    if hasattr(o, "tolist"):
        return sanitize(o.tolist())
    return o


def write_json_atomic(path, obj, retries=10):
    """Writes <path>.tmp and replaces <path> with it.  The reader (the calculator, a virus scanner) may have the old file open without
    delete sharing: os.replace then fails with PermissionError for a moment, so it is retried.  Returns False when it did not succeed."""
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as fh:
        json.dump(sanitize(obj), fh, ensure_ascii=False, allow_nan=False)
    for attempt in range(retries):
        try:
            os.replace(tmp, path)
            return True
        except OSError:
            time.sleep(0.02 * (attempt + 1))
    return False


def write_progress(path, obj):
    """progress.json is advisory (the calculator uses it to show the file and to detect a stalled worker): a failure to replace it must
    never stop the batch.  Last resort: overwrite in place (the reader treats a half-written file as unreadable and polls again)."""
    try:
        if write_json_atomic(path, obj, retries=5):
            return
        with open(path, "w", encoding="utf-8") as fh:
            json.dump(sanitize(obj), fh, ensure_ascii=False, allow_nan=False)
    except OSError:
        pass


def fail(response_path, message, code):
    try:
        write_json_atomic(response_path, {"error": message, "code": code})
    except Exception:  # noqa
        pass
    sys.exit(1)


def check_component():
    """worker.py --check: loads the extractor (OCP + numpy) and prints the versions; used by Setup-Import.cmd step to prove
    that the installed component really starts (a missing VC++ runtime or a blocked DLL shows up here, not at the first import)."""
    try:
        import sheet_step as ss
        info = ss.engine_info()
    except Exception as ex:  # noqa
        sys.stderr.write(f"STEP component does not start: {type(ex).__name__}: {ex}\n")
        return 1
    sys.stdout.write("STEP component OK: " + json.dumps(info) + "\n")
    return 0


def main(argv):
    if len(argv) >= 2 and argv[1] == "--check":
        return check_component()
    if len(argv) < 3:
        sys.stderr.write("usage: worker.py <request.json> <response.json> | worker.py --check\n")
        return 2
    req_path, resp_path = argv[1], argv[2]
    folder = os.path.dirname(os.path.abspath(resp_path))
    silence_stdout()
    t_start = time.perf_counter()
    try:
        with open(req_path, encoding="utf-8-sig") as fh:
            req = json.load(fh)
        inputs = list(req["inputs"])
    except Exception as ex:  # noqa
        fail(resp_path, f"unreadable request: {type(ex).__name__}: {ex}", "bad_request")
    opts = req.get("options") or {}
    res_path = req.get("results") or os.path.join(folder, "results.jsonl")
    prog_path = req.get("progress") or os.path.join(folder, "progress.json")
    cancel_path = req.get("cancel") or ""
    try:
        import sheet_step as ss
    except ImportError as ex:
        fail(resp_path, f"{ex} (the STEP component is not installed: run Setup-Import.cmd step)", "ocp_missing")
    except Exception as ex:  # noqa
        fail(resp_path, f"{type(ex).__name__}: {ex}", "import_failed")
    engine = ss.engine_info()
    sopts = {k: opts[k] for k in ("poly_defl", "max_thickness", "min_width_over_t", "max_protrusion_frac") if k in opts}
    summary, cancelled = [], False
    with open(res_path, "a", encoding="utf-8") as results:
        for n, inp in enumerate(inputs):
            if cancel_path and os.path.exists(cancel_path):
                cancelled = True
                break
            fid = inp.get("id")
            write_progress(prog_path, {"done": n, "total": len(inputs), "current": fid, "started": time.time()})
            ent = {"id": fid, "ok": False}
            try:
                r = ss.analyse_file(inp["path"], sopts)
                ent = dict(ss.file_to_json(r, opts), id=fid)
            except Exception as ex:  # noqa - one bad file never stops the batch
                ent = {"id": fid, "ok": False, "error": f"{type(ex).__name__}: {ex}"[:400]}
            results.write(json.dumps(sanitize(ent), ensure_ascii=False, allow_nan=False) + "\n")
            results.flush()
            summary.append({"id": fid, "ok": bool(ent.get("ok")), "error": ent.get("error"), "parts": len(ent.get("parts", []))})
    write_progress(prog_path, {"done": len(summary), "total": len(inputs), "current": None, "started": time.time()})
    if not write_json_atomic(resp_path, {"schema": SCHEMA, "engine": engine, "elapsed_s": round(time.perf_counter() - t_start, 3),
                                  "done": len(summary), "total": len(inputs), "cancelled": cancelled, "files": summary}, retries=50):
        fail(resp_path, "could not write response.json", "write_failed")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
