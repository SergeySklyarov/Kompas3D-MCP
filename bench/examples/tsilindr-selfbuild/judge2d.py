"""Judge the Tsilindr drawing with the bench reader and the sheet's full list.

The base verdict is `scripts/bench-run.py`'s `verify_drawing`: the same code a benchmark run is
scored by. This script adds the full row list from `bench/tasks/tsilindr-2d/verify-2d.json`, so a
row the documented reader cannot see is reported as `not_readable` instead of guessed or dropped.

Usage: <PY> -I bench/examples/tsilindr-selfbuild/judge2d.py <run_dir> <host_dir>
       <PY> -I bench/examples/tsilindr-selfbuild/judge2d.py --self-test
"""
import json
import os
import re
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(__file__))
from kdrive import load_bench  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
TASK_ID = "tsilindr-2d"
TASK_DIR = os.path.join(ROOT, "bench", "tasks", TASK_ID)
DATA = os.path.join(TASK_DIR, "verify-2d.json")
CHECKS = ("dimension", "caption", "technical_demand", "title", "sheet", "sheet_orientation",
          "view_scale", "unreadable")


def read_json(path):
    with open(path, encoding="utf-8-sig") as handle:
        return json.load(handle)


def normalize(text):
    text = str(text or "").lower().replace("ё", "е").replace("\u00a0", " ")
    for dash in "\u2010\u2011\u2012\u2013\u2014\u2015":
        text = text.replace(dash, "-")
    return re.sub(r"\s+", " ", text.replace(",", ".")).strip()


def thread_key(text):
    key = normalize(text)
    for source, target in (("м", "m"), ("н", "h"), ("г", "g")):
        key = key.replace(source, target)
    return re.sub(r"[\s-]+", "", key)


def reading_parts(reading):
    numbers = []
    for row in reading.get("dimensions") or []:
        value = row.get("nominal_mm")
        if value is None:
            value = row.get("value_mm")
        if isinstance(value, (int, float)):
            numbers.append(float(value))
    captions = [row.get("caption") for row in reading.get("dimensions") or []
                if row.get("caption")]
    cells = " ".join(str(cell.get("read_back") or "") for cell in reading.get("cells") or [])
    demand = str((reading.get("technical_demand") or {}).get("text") or "")
    views = reading.get("views") or []
    return numbers, captions, cells, demand, views


def audit(rows, reading):
    numbers, captions, cells, demand, views = reading_parts(reading)
    sheet = reading.get("sheet") or {}
    items = []
    for row in rows:
        check = row["check"]
        if check not in CHECKS:
            raise SystemExit("judge2d: unknown check %r in %s" % (check, row["id"]))
        if check == "unreadable":
            items.append({"id": row["id"], "status": "not_readable", "passed": False,
                          "text": row["text"], "where": row["where"],
                          "fragment": row["fragment"], "reason": row["reader_limit"]})
            continue
        read, passed = None, False
        if check == "dimension":
            value = float(row["value"])
            read = [number for number in numbers if abs(number - value) <= 0.05]
            passed = bool(read)
        elif check == "caption":
            key = thread_key(row.get("check_text") or row["text"])
            read = [caption for caption in captions if key in thread_key(caption)]
            passed = bool(read)
        elif check == "technical_demand":
            key = normalize(row.get("check_text") or row["text"])
            passed = key in normalize(demand)
            read = demand[:200]
        elif check == "title":
            key = normalize(row.get("check_text") or row["text"])
            passed = key in normalize(cells)
            read = cells[:200]
        elif check == "sheet":
            read = sheet.get("format")
            passed = str(read or "").lower() == str(row["check_text"]).lower()
        elif check == "sheet_orientation":
            read = sheet.get("orientation")
            passed = str(read or "").lower() == str(row["check_text"]).lower()
        elif check == "view_scale":
            # MEASURED: every drawing carries the sheet's own `vt_System` view with scale 1; counting
            # it makes the row fail on every drawing not drawn at 1:1. `verify_drawing` skips it too.
            read = [view.get("scale") for view in views
                    if view.get("view_type") != "vt_System"
                    and isinstance(view.get("scale"), (int, float))]
            passed = bool(read) and all(abs(value - float(row["value"])) <= 1e-9
                                        for value in read)
        items.append({"id": row["id"], "status": "passed" if passed else "missed",
                      "passed": passed, "text": row["text"], "where": row["where"],
                      "fragment": row["fragment"], "read": read})
    passed = sum(1 for item in items if item["status"] == "passed")
    missed = sum(1 for item in items if item["status"] == "missed")
    return {"items": items, "counts": {"expected": len(rows), "checkable": passed + missed,
                                       "passed": passed, "missed": missed,
                                       "not_readable": len(rows) - passed - missed}}


def synthetic_reading(rows):
    dimensions = []
    for row in rows:
        if row["check"] == "dimension":
            value = float(row["value"])
            dimensions.append({"view": 1, "kind": row["kind"], "nominal_mm": value,
                               "value_mm": value, "caption": None})
        elif row["check"] == "caption":
            dimensions.append({"view": 1, "kind": "thread", "nominal_mm": None,
                               "value_mm": None,
                               "caption": row.get("check_text") or row["text"]})
    demand = " ".join(row["text"] for row in rows if row["check"] == "technical_demand")
    cells = [{"cell_id": str(index), "read_back": row["text"]}
             for index, row in enumerate(rows, 1) if row["check"] == "title"]
    return {"sheet": {"format": "a1", "orientation": "landscape"},
            "views": [{"number": 0, "view_type": "vt_System", "scale": 1.0},
                      {"number": 1, "kind": "base", "scale": 0.2, "source_path": "part.m3d"},
                      {"number": 2, "kind": "base", "scale": 0.2, "source_path": "part.m3d"},
                      {"number": 3, "kind": "base", "scale": 0.2, "source_path": "part.m3d"},
                      {"number": 4, "kind": "cut", "scale": 0.2},
                      {"number": 5, "kind": "cut", "scale": 0.2}],
            "dimensions": dimensions, "cells": cells,
            "technical_demand": {"text": demand, "is_created": True}, "notes": []}


def self_test():
    checks = []

    def check(ok, detail):
        print(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)

    task = read_json(os.path.join(TASK_DIR, "task.json"))
    data = read_json(DATA)
    rows = data["rows"]
    check(data["task"] == task["id"], "the data file names its task")
    check(data["sheet"] == task["verify"]["sheet"], "the data file names the sheet format")
    ids = [row["id"] for row in rows]
    check(len(ids) == len(set(ids)), "every row id is unique")
    check(all(row["check"] in CHECKS for row in rows), "every row has a known check")
    for row in rows:
        path = os.path.join(TASK_DIR, row["fragment"])
        check(os.path.isfile(path), "%s fragment exists" % row["id"])
    expected = [float(value) for value in task["verify"]["dimensions"]]
    for row in rows:
        if row["check"] == "dimension":
            check(any(abs(float(row["value"]) - value) <= 1e-9 for value in expected),
                  "%s is declared in the task" % row["id"])
    demand = task["verify"]["technical_demand"]
    for row in rows:
        if row["check"] == "technical_demand":
            check(any(normalize(row["check_text"]) == normalize(item) for item in demand),
                  "%s is declared in the task" % row["id"])
    title = task["verify"]["title"]
    for row in rows:
        if row["check"] == "title" and row["id"] in ("title_name", "title_material"):
            field = "name" if row["id"] == "title_name" else "material"
            check(normalize(row["check_text"]) in normalize(title[field]),
                  "%s is declared in the task" % row["id"])

    full = audit(rows, synthetic_reading(rows))
    check(full["counts"]["missed"] == 0, "a complete reading has no missed row")
    check(full["counts"]["passed"] == full["counts"]["checkable"],
          "every readable row passes on a complete reading")
    check(full["counts"]["not_readable"] == sum(1 for row in rows
                                                if row["check"] == "unreadable"),
          "every unreadable row is named, not guessed")

    broken = synthetic_reading(rows)
    broken["dimensions"] = [row for row in broken["dimensions"]
                            if row["nominal_mm"] != 871]
    result = audit(rows, broken)
    check(any(item["id"] == "len_871" and item["status"] == "missed"
              for item in result["items"]), "a missing number is missed by its own row")

    broken = synthetic_reading(rows)
    for row in broken["dimensions"]:
        if row.get("caption") == "M20-7H":
            row["caption"] = "M20-6H"
    result = audit(rows, broken)
    check(any(item["id"] == "thread_m20" and item["status"] == "missed"
              for item in result["items"]), "a wrong thread is missed by its own row")

    unreadable = [item for item in full["items"] if item["status"] == "not_readable"]
    check(len(unreadable) == 11, "the known reader limits are counted: %d" % len(unreadable))

    only_system = synthetic_reading(rows)
    only_system["views"] = [{"number": 0, "view_type": "vt_System", "scale": 1.0}]
    result = audit(rows, only_system)
    check(any(item["id"] == "view_scale" and item["status"] == "missed"
              for item in result["items"]), "the sheet's system view is not a view scale")
    print("%d checks, %d failed" % (len(checks), len(checks) - sum(checks)))
    return 0 if all(checks) else 1


def run(run_dir, host_dir):
    bench = load_bench()
    task = read_json(os.path.join(TASK_DIR, "task.json"))
    data = read_json(DATA)
    export = os.path.join(run_dir, "out", "tsilindr.cdw")
    base = bench.verify_drawing(run_dir, task, host_dir, export)
    extended = audit(data["rows"], base.get("reading") or {})
    result = {"task": TASK_ID, "drawing": os.path.relpath(export, run_dir),
              "base": base, "rows": extended["items"], "counts": extended["counts"]}
    with open(os.path.join(run_dir, "verify-2d.json"), "w", encoding="utf-8",
              newline="\n") as handle:
        json.dump(result, handle, ensure_ascii=False, indent=1)
        handle.write("\n")
    print("verdict", base.get("verdict"), base.get("reason"))
    for item in base.get("items") or []:
        print(" %-22s %s %s" % (item["id"], "PASS" if item["passed"] else "FAIL",
                                json.dumps({key: value for key, value in item.items()
                                            if key not in ("id", "passed")},
                                           ensure_ascii=False)[:200]))
    counts = extended["counts"]
    print("rows: expected %d, checkable %d, passed %d, missed %d, not_readable %d"
          % (counts["expected"], counts["checkable"], counts["passed"], counts["missed"],
             counts["not_readable"]))
    for item in extended["items"]:
        if item["status"] == "missed":
            print(" missed %-20s %s (%s)" % (item["id"], item["text"], item["where"]))
    return 0


def main(argv):
    if "--self-test" in argv:
        return self_test()
    if len(argv) < 2:
        raise SystemExit("usage: judge2d.py <run_dir> <host_dir> | --self-test")
    return run(argv[0], argv[1])


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
