#!/usr/bin/env python3
"""Measure how much of an agent run goes to finding a face or an edge.

The instrument reads the call journals of the benchmark runs (`bench/results/*/*/*/
calls.jsonl`). A CAD call arrives as `kompas_run` with `{"id": ..., "args": {...}}`,
so the OPERATION id is counted, not the outer tool name: counting `kompas_run`
would hide which operations were really called.

Output: a stable text report plus, with `--json`, the same numbers as JSON for the
acceptance evidence folder.

TEST: `--self-test` builds a two-run fixture and checks the counts and the
refusal split.
"""
import argparse
import collections
import glob
import json
import os
import re
import sys
import tempfile

ELEMENT_HANDLE_KEYS = (
    "edge_refs", "face_refs", "edge_ref", "face_ref", "base_line_edge_refs",
    "section_refs", "curve_refs", "path_ref",
)
BODY_HANDLE_KEYS = ("body_ref", "target_body_ref", "component_ref")
READ_TOOL = "kompas_read_topology"
RESOLVE_TOOL = "kompas_resolve_selection"
BODY_LIST_TOOL = "kompas_list_bodies"
FILTER_KEYS = ("body_ref", "component_ref", "curve_types", "surface_types",
               "region_mm", "radius_range_mm", "limit", "detail")


def operation(row):
    """(operation id, its own arguments) of one journal row."""
    arguments = row.get("arguments") or {}
    if row.get("tool") == "kompas_run":
        return arguments.get("id"), (arguments.get("args") or {})
    return row.get("tool"), arguments


def error_code(row):
    match = re.search(r'"code"\s*:\s*"([A-Z_]+)"', row.get("text") or "")
    return match.group(1) if match else ""


def refusal_reason(row):
    """Which address the refused topology read was missing.

    MEASURED: the two shapes are 'neither body_ref nor component_ref' and
    'body_ref without document_id'; the message names the missing field.
    """
    text = row.get("text") or ""
    if "задан ни один" in text:
        return "no_body_ref"
    if "Обязательное поле `document_id` отсутствует" in text:
        return "body_ref_without_document_id"
    return "other"


def read_journal(path):
    rows = []
    with open(path, encoding="utf-8") as handle:
        for line in handle:
            line = line.strip()
            if line:
                rows.append(json.loads(line))
    return rows


def measure(journals):
    """Count operations, handles, topology reads and refusals over the journals."""
    report = {
        "runs": 0,
        "calls": 0,
        "operations": collections.Counter(),
        "handle_calls": collections.Counter(),
        "body_handle_calls": collections.Counter(),
        "topology_reads": 0,
        "topology_by_task": collections.Counter(),
        "topology_shapes": collections.Counter(),
        "topology_refusals": collections.Counter(),
        "topology_refusal_reasons": collections.Counter(),
        "resolve_calls": 0,
        "resolve_predicates": collections.Counter(),
        "body_list_calls": 0,
        "scenario_calls": 0,
        "refusals": collections.Counter(),
    }
    for journal in journals:
        task = os.path.basename(os.path.dirname(os.path.dirname(journal)))
        rows = read_journal(journal)
        report["runs"] += 1
        report["calls"] += len(rows)
        for row in rows:
            op, call_args = operation(row)
            report["operations"][op] += 1
            if op == READ_TOOL:
                report["topology_reads"] += 1
                report["topology_by_task"][task] += 1
                shape = "+".join(key for key in FILTER_KEYS if call_args.get(key))
                report["topology_shapes"][shape or "plain"] += 1
                if row.get("is_error"):
                    report["topology_refusals"][error_code(row)] += 1
                    report["topology_refusal_reasons"][refusal_reason(row)] += 1
            if op == RESOLVE_TOOL:
                report["resolve_calls"] += 1
                predicate = call_args.get("predicate") or {}
                report["resolve_predicates"]["+".join(sorted(predicate))] += 1
            if op == BODY_LIST_TOOL:
                report["body_list_calls"] += 1
            if op == "kompas_run_scenario":
                report["scenario_calls"] += 1
            if any(call_args.get(key) for key in ELEMENT_HANDLE_KEYS):
                report["handle_calls"][op] += 1
            if any(call_args.get(key) for key in BODY_HANDLE_KEYS):
                report["body_handle_calls"][op] += 1
            if row.get("is_error"):
                report["refusals"][(op, error_code(row))] += 1
    return report


def render(report):
    lines = [
        "== runs: %d, journal rows: %d" % (report["runs"], report["calls"]),
        "== operations",
    ]
    for op, count in report["operations"].most_common():
        lines.append("   %4d %s" % (count, op))
    lines.append("== faces and edges")
    lines.append("   %4d %s" % (report["topology_reads"], READ_TOOL))
    lines.append("   %4d %s" % (report["resolve_calls"], RESOLVE_TOOL))
    lines.append("   %4d %s" % (report["body_list_calls"], BODY_LIST_TOOL))
    lines.append("   %4d calls carry a face/edge handle" % sum(report["handle_calls"].values()))
    for op, count in report["handle_calls"].most_common():
        lines.append("        %4d %s" % (count, op))
    lines.append("   %4d calls carry a body handle" % sum(report["body_handle_calls"].values()))
    for op, count in report["body_handle_calls"].most_common():
        lines.append("        %4d %s" % (count, op))
    lines.append("== topology reads per task")
    for task, count in sorted(report["topology_by_task"].items()):
        lines.append("   %4d %s" % (count, task))
    lines.append("== topology read shapes")
    for shape, count in report["topology_shapes"].most_common():
        lines.append("   %4d %s" % (count, shape))
    lines.append("== topology refusals")
    for code, count in report["topology_refusals"].most_common():
        lines.append("   %4d %s" % (count, code or "no_code"))
    for reason, count in report["topology_refusal_reasons"].most_common():
        lines.append("        %4d %s" % (count, reason))
    lines.append("== resolve_selection predicates")
    for predicate, count in report["resolve_predicates"].most_common():
        lines.append("   %4d %s" % (count, predicate or "empty"))
    lines.append("== refusals by operation")
    for (op, code), count in report["refusals"].most_common():
        lines.append("   %4d %s %s" % (count, op, code or "no_code"))
    return "\n".join(lines)


def as_json(report):
    return {
        "runs": report["runs"],
        "calls": report["calls"],
        "operations": dict(report["operations"]),
        "handle_calls": dict(report["handle_calls"]),
        "body_handle_calls": dict(report["body_handle_calls"]),
        "topology_reads": report["topology_reads"],
        "topology_by_task": dict(report["topology_by_task"]),
        "topology_shapes": dict(report["topology_shapes"]),
        "topology_refusals": dict(report["topology_refusals"]),
        "topology_refusal_reasons": dict(report["topology_refusal_reasons"]),
        "resolve_calls": report["resolve_calls"],
        "resolve_predicates": dict(report["resolve_predicates"]),
        "body_list_calls": report["body_list_calls"],
        "scenario_calls": report["scenario_calls"],
        "refusals": {"%s|%s" % key: count for key, count in report["refusals"].items()},
    }


def journals(root):
    return sorted(glob.glob(os.path.join(root, "*", "*", "*", "calls.jsonl")))


def write_fixture(folder):
    """Two runs: one refuses a read without a body, the other a read without a document."""
    def row(tool, arguments, is_error=False, code="", message=""):
        body = {"code": code, "message": message} if is_error else {}
        return {"tool": tool, "arguments": arguments, "is_error": is_error,
                "text": json.dumps({"error": body} if is_error else {}, ensure_ascii=False)}

    first = [
        row("kompas_run", {"id": "kompas_list_bodies", "args": {}}),
        row("kompas_run", {"id": READ_TOOL, "args": {"document_id": "d1", "include": "faces"}},
            True, "INVALID_ARGUMENT", "Топология читается либо по body_ref, задан ни один."),
        row("kompas_run", {"id": READ_TOOL, "args": {"document_id": "d1", "body_ref": "body:1",
                                                    "include": "edges", "region_mm": {}}}),
        row("kompas_run", {"id": "kompas_fillet", "args": {"edge_refs": ["edge:1"]}}),
        row(RESOLVE_TOOL, {"body_ref": "body:1", "predicate": {"surface_type": "plane"}}),
    ]
    second = [
        row("kompas_run", {"id": READ_TOOL, "args": {"body_ref": "body:2", "include": "faces"}},
            True, "INVALID_ARGUMENT", "Обязательное поле `document_id` отсутствует."),
        row("kompas_run", {"id": "kompas_hole", "args": {"face_ref": "face:1"}}),
    ]
    for task, rows in (("task-a", first), ("task-b", second)):
        folder_path = os.path.join(folder, "task-a" if task == "task-a" else "task-b")
        os.makedirs(os.path.join(folder_path, task, "1"), exist_ok=True)
        with open(os.path.join(folder_path, task, "1", "calls.jsonl"), "w",
                  encoding="utf-8") as handle:
            for item in rows:
                handle.write(json.dumps(item, ensure_ascii=False) + "\n")


def self_test():
    failures = []

    def check(name, condition, detail=""):
        if not condition:
            failures.append("%s %s" % (name, detail))

    with tempfile.TemporaryDirectory() as folder:
        write_fixture(folder)
        report = measure(journals(folder))
        check("runs", report["runs"] == 2, "=%d" % report["runs"])
        check("rows", report["calls"] == 7, "=%d" % report["calls"])
        check("topology", report["topology_reads"] == 3, "=%d" % report["topology_reads"])
        check("body_list", report["body_list_calls"] == 1, "=%d" % report["body_list_calls"])
        check("resolve", report["resolve_calls"] == 1, "=%d" % report["resolve_calls"])
        check("handles", sum(report["handle_calls"].values()) == 2,
              "=%d" % sum(report["handle_calls"].values()))
        check("body_handles", sum(report["body_handle_calls"].values()) == 3,
              "=%d" % sum(report["body_handle_calls"].values()))
        check("refusals", report["topology_refusals"] == {"INVALID_ARGUMENT": 2},
              "=%s" % dict(report["topology_refusals"]))
        check("refusal_reasons",
              report["topology_refusal_reasons"] == {"no_body_ref": 1,
                                                     "body_ref_without_document_id": 1},
              "=%s" % dict(report["topology_refusal_reasons"]))
        check("by_task", report["topology_by_task"]["task-a"] == 2,
              "=%s" % dict(report["topology_by_task"]))
        check("shape", report["topology_shapes"]["body_ref"] == 2,
              "=%s" % dict(report["topology_shapes"]))
        check("json", as_json(report)["topology_reads"] == 3)
        check("text", "== runs: 2" in render(report))
    for failure in failures:
        print("FAIL", failure)
    print("self-test: %d checks, %d failed" % (12, len(failures)))
    return 0 if not failures else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", default=None, help="bench/results directory")
    parser.add_argument("--json", default=None, help="write the numbers as JSON here")
    parser.add_argument("--self-test", action="store_true", help="check the instrument itself")
    options = parser.parse_args()
    if options.self_test:
        return self_test()
    root = options.root or os.path.join(os.path.dirname(os.path.dirname(
        os.path.abspath(__file__))), "bench", "results")
    found = journals(root)
    if not found:
        print("no call journals under %s" % root)
        return 1
    report = measure(found)
    print(render(report))
    if options.json:
        with open(options.json, "w", encoding="utf-8") as handle:
            json.dump(as_json(report), handle, ensure_ascii=False, indent=1)
    return 0


if __name__ == "__main__":
    sys.exit(main())
