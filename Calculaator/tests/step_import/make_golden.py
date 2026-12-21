"""make_golden.py - writes the worker's result line of every synthetic fixture to tests\\Step.Import\\Golden\\<case>.json.

    python tests\\step_import\\make_golden.py [outdir]     (default: tests\\Step.Import\\Golden; needs the STEP component)

The C# tests (tests\\Step.Import) use these files as the answer of a stub worker, so the service, the mapping and the dialog are
tested on the real protocol shape without Python.  The same tests compare the files with a fresh run of the real worker when the
runtime is installed, so a change of the extractor that is not reflected here is noticed.  Timings are zeroed for stable diffs.
"""
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
FX = HERE / "fixtures"
WORKER = ROOT / "tools" / "step_import" / "worker.py"


def main(out_dir):
    out = Path(out_dir)
    out.mkdir(parents=True, exist_ok=True)
    cases = sorted(p.stem for p in FX.glob("*.step"))
    with tempfile.TemporaryDirectory() as d:
        req = {"version": 1, "inputs": [{"id": c, "path": str(FX / f"{c}.step")} for c in cases], "options": {}}
        (Path(d) / "request.json").write_text(json.dumps(req), encoding="utf-8")
        cp = subprocess.run([sys.executable, str(WORKER), str(Path(d) / "request.json"), str(Path(d) / "response.json")],
                            capture_output=True, text=True, timeout=600, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
                            env={**os.environ, "PYTHONUTF8": "1"})
        if cp.returncode != 0:
            sys.stderr.write(cp.stderr)
            return 1
        for line in (Path(d) / "results.jsonl").read_text(encoding="utf-8").splitlines():
            ent = json.loads(line)
            ent["read_s"] = 0.0
            ent["total_s"] = 0.0
            (out / f"{ent['id']}.json").write_text(json.dumps(ent, ensure_ascii=False, allow_nan=False) + "\n", encoding="utf-8", newline="\n")
    print(f"{len(cases)} golden files in {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else ROOT / "tests" / "Step.Import" / "Golden"))
