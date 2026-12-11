"""Tsilindr build through KompasMCP - the skeleton of the scripted reference run.

The geometry of the drawing is the techlead's step (TECHLEAD.md). This file wires only the run
directory, the Host, the output paths and `calls.jsonl`: it writes no sketch, no body and no STEP.

Usage: <PY> -I bench/examples/tsilindr-selfbuild/tsilindr_build.py <run_dir> <host_dir>
"""
import json
import os
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(__file__))
from kdrive import Driver  # noqa: E402

RUN_DIR, HOST_DIR = sys.argv[1], sys.argv[2]
OUT = os.path.join(RUN_DIR, "out")
MODEL_STEP = os.path.join(OUT, "model.step")
MODEL_M3D = os.path.join(OUT, "tsilindr.m3d")


def main():
    os.makedirs(OUT, exist_ok=True)
    driver = Driver(RUN_DIR, HOST_DIR)
    facts = {"stub": True, "outputs": [MODEL_STEP, MODEL_M3D], "steps": []}
    try:
        driver.call("kompas_health", detail="minimal")
        # LIMIT: the geometry, the body and the export are the techlead's step, not this skeleton's.
        raise SystemExit("tsilindr_build: the geometry is built by the techlead; "
                         "this stub only wires the run, the outputs and calls.jsonl")
    finally:
        driver.close()
        with open(os.path.join(RUN_DIR, "facts.json"), "w", encoding="utf-8",
                  newline="\n") as handle:
            json.dump(facts, handle, ensure_ascii=False, indent=2)
            handle.write("\n")


if __name__ == "__main__":
    main()
