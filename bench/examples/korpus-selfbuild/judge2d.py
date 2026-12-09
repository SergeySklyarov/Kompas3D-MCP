"""Judge one sample drawing with the bench reader and write `verify-2d.json` next to it.

The judge is `scripts/bench-run.py`'s `verify_drawing`: the same code a benchmark run is scored by,
so the sample is measured by the instrument and not by the script that drew it.

Usage: <PY> -I bench/examples/korpus-selfbuild/judge2d.py <run_dir> <host_dir>
"""
import json
import os
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(__file__))
from kdrive import load_bench

b = load_bench()
RD, HOST = sys.argv[1], sys.argv[2]
task = json.load(open(os.path.join(b.ROOT, "bench", "tasks", "korpus-2d", "task.json"), encoding="utf-8"))
res = b.verify_drawing(RD, task, HOST, os.path.join(RD, "out", "korpus.cdw"))
json.dump(res, open(os.path.join(RD, "verify-2d.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("verdict", res.get("verdict"), res.get("reason"))
for it in res.get("items") or []:
    print(" %-22s %s %s" % (it["id"], "PASS" if it["passed"] else "FAIL",
                            json.dumps({k: v for k, v in it.items() if k not in ("id", "passed")},
                                       ensure_ascii=False)[:200]))
print("coverage", json.dumps(res.get("coverage"), ensure_ascii=False)[:600])