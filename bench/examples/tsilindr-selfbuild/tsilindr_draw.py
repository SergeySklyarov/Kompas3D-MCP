"""Tsilindr drawing through KompasMCP - the skeleton of the scripted reference run's second half.

The drawing is the techlead's step (TECHLEAD.md). This file wires only the run directory, the Host,
the model input, the output path and `calls.jsonl`: it creates no view, no dimension and no title.

Usage: <PY> -I bench/examples/tsilindr-selfbuild/tsilindr_draw.py <run_dir> <host_dir> <model.m3d>
"""
import json
import os
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(__file__))
from kdrive import Driver  # noqa: E402

RUN_DIR, HOST_DIR, MODEL = sys.argv[1], sys.argv[2], sys.argv[3]
OUT = os.path.join(RUN_DIR, "out")
DRAWING = os.path.join(OUT, "tsilindr.cdw")


def main():
    if not os.path.isfile(MODEL):
        raise SystemExit("tsilindr_draw: no model %s" % MODEL)
    os.makedirs(OUT, exist_ok=True)
    driver = Driver(RUN_DIR, HOST_DIR)
    facts = {"stub": True, "model": MODEL, "outputs": [DRAWING], "views": [], "dims": []}
    try:
        driver.call("kompas_health", detail="minimal")
        # LIMIT: views, dimensions, TT and the title are the techlead's step, not this skeleton's.
        raise SystemExit("tsilindr_draw: the drawing is built by the techlead; "
                         "this stub only wires the run, the output and calls.jsonl")
    finally:
        driver.close()
        with open(os.path.join(RUN_DIR, "facts.json"), "w", encoding="utf-8",
                  newline="\n") as handle:
            json.dump(facts, handle, ensure_ascii=False, indent=2)
            handle.write("\n")


if __name__ == "__main__":
    main()
