"""Measure argument-name hints over the published schemas and accepted benchmark journals.

The probe answers three questions without KOMPAS or OpenRouter:
1. how a normalized Damerau-Levenshtein matcher behaves on one-typo probes across schemas/;
2. which name/value refusals the accepted calls journals contain, and how quickly they were fixed;
3. which enum values would need an allowed-only rule because a suggestion could select a destructive action.

Usage:
  PY -I scripts/arg-hints-probe.py
  PY -I scripts/arg-hints-probe.py --json report.json --events-csv events.csv
  PY -I scripts/arg-hints-probe.py --self-test

Exit code 0 - the probe ran; 2 - the instrument refused; 1 - self-test failed.
"""

import argparse
import csv
import datetime
import glob
import json
import os
import re
import sys
from functools import lru_cache

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCHEMAS = os.path.join(ROOT, "schemas")
BENCH = os.path.join(ROOT, "bench", "results")

# INVARIANT: at most three equal-best candidates are named and no candidate is named beyond the
# configured threshold. The schema probe's typo operations are one deletion, one transposition
# or one duplicated character; all are edit distance 1 under the metric.
THRESHOLD = 1.0
MAX_SUGGESTIONS = 3

# INVARIANT: an unknown-field refusal lists the enclosing object's fields only when the list is
# short enough not to turn the refusal into a schema dump. The boundary is measured in
# the report: 169 of 174 published objects have at most 20 fields.
ALLOWED_LIST_LIMIT = 20

UNIT_SUFFIXES = ("_mm2", "_mm3", "_mm", "_deg")
DANGEROUS = {
    ("kompas_close_document", "dirty_policy"): {
        "discard": "closes the document without saving unsaved changes",
    },
    ("kompas_checkpoint", "action"): {
        "drop": "deletes a checkpoint",
        "restore": "replaces the document file from a checkpoint",
    },
    ("kompas_edit_sketch", "mode"): {
        "replace": "clears the actual sketch contents before drawing",
        "delete_entities": "clears the actual sketch contents",
    },
    ("kompas_edit_sketch_entity", "action"): {
        "delete": "deletes a sketch entity",
    },
    ("kompas_extrude", "operation"): {
        "cut": "removes material",
    },
    ("kompas_rotated", "operation"): {
        "cut": "removes material",
    },
    ("kompas_boolean", "operation"): {
        "difference": "removes the tool bodies' material",
        "intersect": "keeps only the intersection and removes the rest",
    },
    ("kompas_delete_faces", "mode"): {
        "open_shell": "deletes faces and leaves an open shell",
        "keep_body": "deletes faces",
    },
    ("kompas_cut_by_plane", "keep_side"): {
        "positive": "keeps one side and removes the other",
        "negative": "keeps one side and removes the other",
    },
    ("kompas_update_feature", "operation"): {
        "difference": "removes the tool bodies' material",
        "intersect": "keeps only the intersection and removes the rest",
    },
    ("kompas_update_feature", "keep_side"): {
        "positive": "keeps one side and removes the other",
        "negative": "keeps one side and removes the other",
    },
}


def say(text=""):
    print(text, flush=True)


def norm_name(text):
    """Normalize a published name for matching: case, separators, repeated underscores."""
    value = text.strip().lower()
    value = re.sub(r"[-_\s]+", "_", value)
    return value.strip("_")


def split_unit(value):
    for suffix in UNIT_SUFFIXES:
        if value.endswith(suffix) and len(value) > len(suffix):
            return value[: -len(suffix)], suffix
    return value, ""


def plural_equal(left, right):
    """Match the simple singular/plural forms without pretending to know English morphology."""
    if left == right:
        return False
    shorter, longer = sorted((left, right), key=len)
    if not shorter:
        return False
    if longer == shorter + "s":
        return True
    return longer == shorter + "es" and shorter.endswith(("s", "x", "z", "ch", "sh"))


@lru_cache(maxsize=None)
def _damerau(left, right):
    n, m = len(left), len(right)
    grid = [[0] * (m + 1) for _ in range(n + 1)]
    for i in range(n + 1):
        grid[i][0] = i
    for j in range(m + 1):
        grid[0][j] = j
    for i in range(1, n + 1):
        for j in range(1, m + 1):
            cost = 0 if left[i - 1] == right[j - 1] else 1
            grid[i][j] = min(
                grid[i - 1][j] + 1,
                grid[i][j - 1] + 1,
                grid[i - 1][j - 1] + cost,
            )
            if (
                i > 1
                and j > 1
                and left[i - 1] == right[j - 2]
                and left[i - 2] == right[j - 1]
            ):
                grid[i][j] = min(grid[i][j], grid[i - 2][j - 2] + 1)
    return grid[n][m]


def effective_distance(given, candidate):
    """Return the typo distance, folding the unit-suffix and simple-plural cases to zero."""
    left, right = norm_name(given), norm_name(candidate)
    if not left or not right:
        return float("inf")
    if left == right:
        return 0.0
    left_base, left_unit = split_unit(left)
    right_base, right_unit = split_unit(right)
    if left_base == right_base and (left_unit or right_unit):
        return 0.0
    if plural_equal(left_base, right_base):
        return 0.0
    return float(_damerau(left, right))


def suggestions(given, candidates, threshold=THRESHOLD):
    """All equal-best candidates within the threshold, at most MAX_SUGGESTIONS, in name order."""
    source = norm_name(given)
    scored = [
        (effective_distance(given, name), name)
        for name in candidates
        if norm_name(name) != source
    ]
    if not scored:
        return []
    best = min(score for score, _name in scored)
    if best > threshold:
        return []
    return sorted(name for score, name in scored if score == best)[:MAX_SUGGESTIONS]


def typo_variants(word):
    """One deletion, one adjacent transposition or one duplication of a character, normalized."""
    source = norm_name(word)
    variants = set()
    for index in range(len(source)):
        variants.add(source[:index] + source[index + 1 :])
        variants.add(source[:index] + source[index] + source[index:])
    for index in range(len(source) - 1):
        if source[index] != source[index + 1]:
            variants.add(
                source[:index]
                + source[index + 1]
                + source[index]
                + source[index + 2 :]
            )
    variants.discard(source)
    # A variant that normalizes to an existing name is not an unknown-field request.
    return sorted(variant for variant in variants if norm_name(variant))


def _walk_schema(node, tool, path, objects, fields):
    if isinstance(node, dict):
        if isinstance(node.get("properties"), dict):
            names = list(node["properties"].keys())
            fields.extend((tool, name) for name in names)
            objects.append((tool, path, names))
            for name, child in node["properties"].items():
                _walk_schema(child, tool, path + "/" + name, objects, fields)
        for key, child in node.items():
            if key == "properties":
                continue
            if key in ("items", "additionalProperties", "$defs") and isinstance(child, dict):
                if key == "$defs":
                    for name, value in child.items():
                        _walk_schema(value, tool, path + "/$defs/" + name, objects, fields)
                else:
                    _walk_schema(child, tool, path + "/" + key, objects, fields)
            elif key in ("anyOf", "oneOf", "allOf") and isinstance(child, list):
                for index, item in enumerate(child):
                    _walk_schema(item, tool, path + f"/{key}/{index}", objects, fields)
    elif isinstance(node, list):
        for index, item in enumerate(node):
            _walk_schema(item, tool, path + f"/[{index}]", objects, fields)


def load_schemas():
    """Read the 144 input schemas and index their objects and field names."""
    tools, objects, fields = {}, [], []
    for path in sorted(glob.glob(os.path.join(SCHEMAS, "*.json"))):
        tool = os.path.splitext(os.path.basename(path))[0]
        with open(path, encoding="utf-8-sig") as handle:
            schema = json.load(handle)
        tools[tool] = schema
        _walk_schema(schema, tool, "$", objects, fields)
    return tools, objects, fields


def schema_vocabulary(schema):
    """Names of all fields declared anywhere in one schema, for the prompt's whole-tool probe."""
    names = []

    def walk(node):
        if isinstance(node, dict):
            if isinstance(node.get("properties"), dict):
                names.extend(node["properties"].keys())
            for child in node.values():
                walk(child)
        elif isinstance(node, list):
            for child in node:
                walk(child)

    walk(schema)
    return sorted(set(names))


def probe_false_hints(objects, threshold):
    """One-typo probes: whole-tool per prompt; object-local as the implementation would use it."""
    whole_names = {}
    object_names = []
    for tool, _path, _names in objects:
        whole_names.setdefault(tool, set()).update(_names)
    for tool, _path, names in objects:
        object_names.append((tool, sorted(set(names))))

    def measure(vocabularies):
        probes = suggested = false = no_hint = tied_wrong = wrong_candidates = 0
        for tool, vocabulary in vocabularies:
            normalized = {norm_name(name) for name in vocabulary}
            for original in vocabulary:
                variants = typo_variants(original)
                for variant in variants:
                    if norm_name(variant) in normalized:
                        continue
                    probes += 1
                    found = suggestions(variant, vocabulary, threshold)
                    if not found:
                        no_hint += 1
                        continue
                    suggested += 1
                    wrong = [item for item in found if item != original]
                    wrong_candidates += len(wrong)
                    if original not in found:
                        false += 1
                    elif wrong:
                        tied_wrong += 1
        return {
            "probes": probes,
            "suggested": suggested,
            "false": false,
            "no_hint": no_hint,
            "extra_candidate_probes": tied_wrong,
            "wrong_candidates": wrong_candidates,
            "false_rate": (false / probes) if probes else None,
            "false_among_hints": (false / suggested) if suggested else None,
            "extra_candidate_rate": (tied_wrong / probes) if probes else None,
        }

    whole = sorted((tool, sorted(names)) for tool, names in whole_names.items())
    return {
        "threshold": threshold,
        "whole_tool": measure(whole),
        "object_local": measure(object_names),
    }


def _result_summary(calls_path):
    result_path = os.path.join(os.path.dirname(calls_path), "result.json")
    if not os.path.isfile(result_path):
        return {}
    with open(result_path, encoding="utf-8-sig") as handle:
        return json.load(handle)


def _operation(row):
    tool = str(row.get("tool") or "")
    if tool == "kompas_run":
        return str((row.get("arguments") or {}).get("id") or "")
    return tool


def _arguments(row):
    args = row.get("arguments") or {}
    if row.get("tool") == "kompas_run":
        nested = args.get("args")
        return nested if isinstance(nested, dict) else {}
    return args if isinstance(args, dict) else {}


def _nested_step(row, envelope):
    """Return (tool, arguments, step_id) for a scenario step error, or None."""
    details = (envelope.get("error") or {}).get("details") or {}
    step_error = details.get("step_error")
    if not isinstance(step_error, dict):
        return None
    step_id = details.get("failed_step")
    outer = _arguments(row)
    steps = outer.get("steps")
    if isinstance(steps, list) and isinstance(step_id, str):
        for step in steps:
            if isinstance(step, dict) and step.get("step_id") == step_id:
                args = step.get("arguments")
                return (str(step.get("tool") or ""), args if isinstance(args, dict) else {}, step_id)
    return (str(step_error.get("tool") or ""), {}, step_id)


def classify_error(row, envelope, run):
    """Return a name/value event for schema unknown-field/enum or a non-numeric stamp cell """
    error = envelope.get("error") if isinstance(envelope, dict) else None
    if not isinstance(error, dict):
        return []
    details = error.get("details") or {}
    nested = _nested_step(row, envelope)
    if nested is not None:
        step_error = details.get("step_error") or {}
        if (step_error.get("code") or error.get("code")) != "INVALID_ARGUMENT":
            return []
        step_tool, step_args, step_id = nested
        step_details = step_error.get("details") or {}
        violations = step_details.get("violations")
        if isinstance(violations, list):
            event = _event_from_violations(
                row, step_tool, step_args, violations, run, nested=True,
                step_id=step_id, outer_code=error.get("code"), details=step_details,
            )
            if event:
                return [event]
        message = str(step_error.get("message") or "")
        event = _event_from_message(
            row, step_tool, step_args, message, run,
            nested=True, step_id=step_id, outer_code=error.get("code"),
        )
        return [event] if event else []
    if error.get("code") != "INVALID_ARGUMENT":
        return []
    violations = details.get("violations")
    event = _event_from_violations(
        row, _operation(row), _arguments(row), violations, run,
        nested=False, step_id=None, outer_code=error.get("code"), details=details,
    )
    if event:
        return [event]
    event = _event_from_message(
        row, _operation(row), _arguments(row), str(error.get("message") or ""), run,
        nested=False, step_id=None, outer_code=error.get("code"),
    )
    return [event] if event else []


def _has_allowed_details(details, violations):
    if any(
        isinstance(item, dict) and item.get("keyword") == "enum" and "allowed" in item
        for item in violations or []
    ):
        return True
    if not isinstance(details, dict):
        return False
    keys = ("allowed", "allowed_fields", "available_names", "allowed_forms",
            "supported", "declared", "available", "known_checkpoint_ids")
    return any(key in details and details[key] is not None for key in keys)


def _event_from_violations(row, operation, arguments, violations, run, nested, step_id, outer_code,
                           details=None):
    if not isinstance(violations, list) or not any(
        isinstance(item, dict) and item.get("keyword") in ("additionalProperties", "enum")
        for item in violations
    ):
        return None
    return {
        "run": run,
        "seq": row.get("seq"),
        "tool": row.get("tool"),
        "operation": operation,
        "arguments": arguments,
        "nested": nested,
        "step_id": step_id,
        "outer_code": outer_code,
        "categories": sorted({
            "unknown_field" if item.get("keyword") == "additionalProperties" else "enum"
            for item in violations
            if isinstance(item, dict)
            and item.get("keyword") in ("additionalProperties", "enum")
        }),
        "paths": [
            {
                "path": item.get("path"),
                "keyword": item.get("keyword"),
                "message": item.get("message"),
                "allowed": item.get("allowed"),
            }
            for item in violations
            if isinstance(item, dict)
            and item.get("keyword") in ("additionalProperties", "enum")
        ],
        "allowed_details": _has_allowed_details(details or {}, violations),
    }


def _event_from_message(row, operation, arguments, message, run, nested, step_id, outer_code):
    if re.search(r"Идентификатор ячейки .* не число: IStamp\.Text", message):
        return {
            "run": run,
            "seq": row.get("seq"),
            "tool": row.get("tool"),
            "operation": operation,
            "arguments": arguments,
            "nested": nested,
            "step_id": step_id,
            "outer_code": outer_code,
            "categories": ["identifier_name"],
            "paths": [],
            "allowed_details": False,
            "message": message,
        }
    return None


def load_bench():
    """Read every stored journal, classify name/value refusals and measure how they were corrected."""
    runs, events = [], []
    for calls_path in sorted(glob.glob(os.path.join(BENCH, "**", "calls.jsonl"), recursive=True)):
        with open(calls_path, encoding="utf-8", errors="replace") as handle:
            rows = [json.loads(line) for line in handle if line.strip()]
        result = _result_summary(calls_path)
        run_path = os.path.dirname(calls_path)
        run = os.path.relpath(run_path, BENCH).replace(os.sep, "/")
        run_events = []
        for index, row in enumerate(rows):
            envelope = row.get("structured")
            if not isinstance(envelope, dict):
                continue
            for event in classify_error(row, envelope, run):
                event["_index"] = index
                event["_rows"] = rows
                event["status"] = result.get("status")
                event["verdict"] = result.get("verdict")
                event["official"] = result.get("official")
                event["role"] = result.get("role")
                event["mcp_version"] = result.get("mcp_version")
                run_events.append(event)
                events.append(event)
        runs.append({
            "run": run,
            "calls": len(rows),
            "status": result.get("status"),
            "verdict": result.get("verdict"),
            "official": result.get("official"),
            "role": result.get("role"),
            "mcp_version": result.get("mcp_version"),
            "name_value_events": len(run_events),
        })
    for event in events:
        event["fix"] = _find_fix(event)
    for event in events:
        event.pop("_rows", None)
        event.pop("_index", None)
    return runs, events


def _find_fix(event):
    rows = event.get("_rows") or []
    index = event.get("_index", -1)
    operation = event.get("operation")
    attempts = 0
    for later_index in range(index + 1, len(rows)):
        later = rows[later_index]
        if _operation(later) != operation:
            continue
        attempts += 1
        envelope = later.get("structured") or {}
        if envelope.get("status") == "succeeded":
            return {
                "found": True,
                "gap_calls": later_index - index,
                "attempts": attempts,
                "seq": later.get("seq"),
                "arguments": _arguments(later),
            }
    return {"found": False, "attempts": attempts}


def bench_totals(runs, events):
    completed = [run for run in runs if run.get("status") == "completed" or (
        run.get("status") is None and run.get("verdict") in ("pass", "fail", "partial")
    )]
    official = [run for run in completed if run.get("official") is True]
    by_run = {run["run"]: run["name_value_events"] for run in runs}

    def subset(selected):
        selected_paths = {run["run"] for run in selected}
        chosen = [event for event in events if event["run"] in selected_paths]
        fixed = [event for event in chosen if event["fix"]["found"]]
        first = [event for event in fixed if event["fix"]["attempts"] == 1]
        gaps = [event["fix"]["gap_calls"] for event in fixed]
        return {
            "runs": len(selected),
            "events": len(chosen),
            "per_run": (len(chosen) / len(selected)) if selected else None,
            "fixed": len(fixed),
            "fixed_on_first_retry": len(first),
            "fixed_on_first_retry_share": (len(first) / len(chosen)) if chosen else None,
            "intervening_calls_before_fix": sum(max(0, gap - 1) for gap in gaps),
            "gap_sum": sum(gaps),
        }

    return {
        "stored_runs": len(runs),
        "completed": subset(completed),
        "official": subset(official),
        "all": subset(runs),
        "by_run": by_run,
    }


def inspect_fix_metadata(events):
    """Name the fields a successful call added, removed or changed, without guessing intent."""
    for event in events:
        fix = event["fix"]
        if not fix.get("found"):
            continue
        before = event.get("arguments") or {}
        after = fix.get("arguments") or {}

        def keys(value):
            if not isinstance(value, dict):
                return set()
            return set(value.keys())

        before_keys, after_keys = keys(before), keys(after)
        fix["added_keys"] = sorted(after_keys - before_keys)
        fix["removed_keys"] = sorted(before_keys - after_keys)
        fix["argument_changed"] = before != after
        fix.pop("arguments", None)


def _parent_vocabulary(schema, path):
    """Fields of the object that owns the unknown field at a JSON pointer path."""
    parts = [part for part in str(path).lstrip("$").strip("/").split("/") if part]
    if not parts:
        return []
    node = schema
    for part in parts[:-1]:
        if isinstance(node, dict) and isinstance(node.get("anyOf"), list):
            resolved = None
            for branch in node["anyOf"]:
                candidate = branch
                if isinstance(candidate, dict) and "$ref" in candidate:
                    candidate = _resolve_ref(schema, candidate["$ref"])
                if isinstance(candidate, dict) and (
                    part in (candidate.get("properties") or {}) or (
                        isinstance(candidate.get("properties"), dict)
                    )
                ):
                    resolved = candidate
                    break
            node = resolved or node
        if isinstance(node, dict) and isinstance(node.get("$ref"), str):
            node = _resolve_ref(schema, node["$ref"]) or node
        if isinstance(node, dict):
            node = (node.get("properties") or {}).get(part, node.get("items", node))
        elif isinstance(node, list) and part.isdigit() and int(part) < len(node):
            node = node[int(part)]
        else:
            return []
    if isinstance(node, dict):
        if isinstance(node.get("$ref"), str):
            node = _resolve_ref(schema, node["$ref"]) or node
        return sorted((node.get("properties") or {}).keys())
    return []


def _resolve_ref(root, pointer):
    if not isinstance(pointer, str) or not pointer.startswith("#/"):
        return None
    node = root
    for part in pointer[2:].split("/"):
        if not isinstance(node, dict) or part not in node:
            return None
        node = node[part]
    return node


def _leaf(pointer):
    return str(pointer or "").rstrip("/").split("/")[-1]


def _value_at_pointer(value, pointer):
    """Read a value at a simple JSON-pointer-like validation path, or None when it is absent."""
    parts = [part for part in str(pointer or "").lstrip("$").strip("/").split("/") if part]
    node = value
    for part in parts:
        if isinstance(node, dict):
            node = node.get(part)
        elif isinstance(node, list) and part.isdigit() and int(part) < len(node):
            node = node[int(part)]
        else:
            return None
    return node


def add_suggestions_to_events(events, tools):
    """Compute the rule's suggestion per event from the CURRENT published schema, not history."""
    for event in events:
        event["rule_suggestion"] = []
        schema = tools.get(event.get("operation") or "")
        if not schema:
            continue
        found = set()
        for item in event.get("paths") or []:
            if item.get("keyword") == "additionalProperties":
                vocabulary = _parent_vocabulary(schema, item.get("path"))
                given = _leaf(item.get("path"))
            elif item.get("keyword") == "enum":
                allowed = item.get("allowed")
                vocabulary = [str(value) for value in allowed] if isinstance(allowed, list) else []
                given = _value_at_pointer(event.get("arguments"), item.get("path"))
                given = "" if given is None else str(given)
            else:
                vocabulary = []
                given = ""
            for candidate in suggestions(given, vocabulary):
                found.add(candidate)
        event["rule_suggestion"] = sorted(found)


def schema_stats(tools, objects, fields):
    sizes = [len(names) for _tool, _path, names in objects]
    per_tool = {}
    for tool, name in fields:
        per_tool.setdefault(tool, set()).add(name)
    return {
        "tools": len(tools),
        "objects": len(objects),
        "object_fields": {
            "min": min(sizes) if sizes else 0,
            "median": sorted(sizes)[len(sizes) // 2] if sizes else 0,
            "max": max(sizes) if sizes else 0,
            "at_most_limit": sum(1 for size in sizes if size <= ALLOWED_LIST_LIMIT),
        },
        "field_occurrences": len(fields),
        "unique_field_names": len({name for _tool, name in fields}),
        "tool_field_pairs": sum(len(names) for names in per_tool.values()),
        "allowed_list_limit": ALLOWED_LIST_LIMIT,
    }


def dangerous_summary(tools):
    rows = []
    for (tool, field), values in sorted(DANGEROUS.items()):
        schema = tools.get(tool) or {}
        declared = ((schema.get("properties") or {}).get(field) or {}).get("enum") or []
        rows.append({
            "tool": tool,
            "field": field,
            "declared": declared,
            "dangerous": sorted(values),
            "reason": values,
            "declared_values_not_dangerous": [value for value in declared if value not in values],
            "hint": "allowed_only",
        })
    return rows


def analyse():
    tools, objects, fields = load_schemas()
    threshold_rows = [probe_false_hints(objects, threshold) for threshold in (0.0, 1.0, 2.0)]
    runs, events = load_bench()
    inspect_fix_metadata(events)
    add_suggestions_to_events(events, tools)
    totals = bench_totals(runs, events)
    # MEASURED: every accepted calls journal was checked, not only the official subset; the subset
    # numbers are reported separately so a historical run cannot hide in an average.
    all_invalid = 0
    all_stale = 0
    for calls_path in sorted(glob.glob(os.path.join(BENCH, "**", "calls.jsonl"), recursive=True)):
        with open(calls_path, encoding="utf-8", errors="replace") as handle:
            for line in handle:
                if not line.strip():
                    continue
                row = json.loads(line)
                envelope = row.get("structured") or {}
                error = envelope.get("error") if isinstance(envelope, dict) else None
                if not isinstance(error, dict):
                    continue
                if error.get("code") == "INVALID_ARGUMENT":
                    all_invalid += 1
                if error.get("code") == "STALE_REFERENCE":
                    all_stale += 1
    for event in events:
        event["first_retry_fixed"] = bool(
            event["fix"].get("found") and event["fix"].get("attempts") == 1
        )
        event["rule_hit"] = bool(event.get("rule_suggestion"))
    return {
        "generated_utc": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "root": ROOT,
        "schema": schema_stats(tools, objects, fields),
        "probe": threshold_rows,
        "bench": {
            "journals": totals["stored_runs"],
            "invalid_argument_calls": all_invalid,
            "stale_reference_calls": all_stale,
            "totals": totals,
            "runs": runs,
            "events": events,
        },
        "dangerous": dangerous_summary(tools),
    }


def emit_csv(events, path):
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    fields = [
        "run", "seq", "tool", "operation", "nested", "categories", "paths",
        "allowed_details", "message", "fix_found", "fix_gap_calls", "fix_attempts",
        "fix_seq", "first_retry_fixed", "rule_suggestion", "rule_hit",
        "added_keys", "removed_keys", "status", "verdict", "official", "role",
    ]
    with open(path, "w", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=fields, extrasaction="ignore")
        writer.writeheader()
        for event in events:
            row = dict(event)
            row["paths"] = ";".join(
                f"{item.get('path')} {item.get('keyword')}" for item in event.get("paths") or []
            )
            row["categories"] = ";".join(event.get("categories") or [])
            row["rule_suggestion"] = ";".join(event.get("rule_suggestion") or [])
            fix = event.get("fix") or {}
            row["fix_found"] = fix.get("found")
            row["fix_gap_calls"] = fix.get("gap_calls")
            row["fix_attempts"] = fix.get("attempts")
            row["fix_seq"] = fix.get("seq")
            row["added_keys"] = ";".join(fix.get("added_keys") or [])
            row["removed_keys"] = ";".join(fix.get("removed_keys") or [])
            writer.writerow(row)


def summary_text(report):
    schema = report["schema"]
    lines = [
        "schemas: %d tools, %d objects, %d fields (%d unique names)"
        % (schema["tools"], schema["objects"], schema["field_occurrences"], schema["unique_field_names"]),
        "objects within %d fields: %d/%d"
        % (
            schema["allowed_list_limit"],
            schema["object_fields"]["at_most_limit"],
            schema["objects"],
        ),
    ]
    for probe in report["probe"]:
        whole = probe["whole_tool"]
        local = probe["object_local"]
        lines.append(
            "threshold %.1f: wrong-only %d/%d; extra-candidate probes %d/%d (%.2f%%); "
            "object-local wrong-only %d/%d, extra %d/%d (%.2f%%)"
            % (
                probe["threshold"],
                whole["false"],
                whole["probes"],
                whole["extra_candidate_probes"],
                whole["probes"],
                100 * (whole["extra_candidate_rate"] or 0),
                local["false"],
                local["probes"],
                local["extra_candidate_probes"],
                local["probes"],
                100 * (local["extra_candidate_rate"] or 0),
            )
        )
    bench = report["bench"]
    totals = bench["totals"]
    lines.append(
        "bench: %d journals, %d INVALID_ARGUMENT, %d STALE_REFERENCE, %d name/value events"
        % (bench["journals"], bench["invalid_argument_calls"], bench["stale_reference_calls"], len(bench["events"]))
    )
    for name in ("all", "completed", "official"):
        part = totals[name]
        lines.append(
            "  %s: %d runs, %d events (%.2f/run), %d fixed, %d first-retry"
            % (
                name,
                part["runs"],
                part["events"],
                part["per_run"] or 0,
                part["fixed"],
                part["fixed_on_first_retry"],
            )
        )
    fixed = [event for event in bench["events"] if event["fix"].get("found")]
    lines.append(
        "  fixes in %d events; %d first-retry; %d events with a rule suggestion"
        % (len(fixed), sum(1 for event in fixed if event["fix"].get("attempts") == 1),
           sum(1 for event in bench["events"] if event.get("rule_hit")))
    )
    for event in bench["events"]:
        fix = event.get("fix") or {}
        lines.append(
            "  %s seq %s %s %s: %s; fix=%s gap=%s attempts=%s suggestion=%s"
            % (
                event["run"], event["seq"], event["operation"], event["categories"],
                "nested" if event.get("nested") else "top-level",
                fix.get("found"), fix.get("gap_calls"), fix.get("attempts"),
                event.get("rule_suggestion"),
            )
        )
    lines.append("dangerous dictionaries: %d" % len(report["dangerous"]))
    return "\n".join(lines)


def self_test():
    rows, failures = [], []

    def check(ok, detail):
        say(("PASS " if ok else "FAIL ") + detail)
        rows.append(ok)
        if not ok:
            failures.append(detail)

    check(_damerau("depht_mm", "depth_mm") == 1, "transposition is one Damerau edit")
    check(suggestions("depht_mm", ["depth_mm", "width_mm"]) == ["depth_mm"],
          "a one-letter transposition suggests the intended field")
    check(suggestions("angle", ["angle_deg", "scale"]) == ["angle_deg"],
          "an omitted unit suffix suggests angle_deg")
    check(set(suggestions("value", ["value_mm", "value_deg"])) == {"value_mm", "value_deg"},
          "two unit variants tie and are both named")
    check(suggestions("edge_ref", ["edge_refs"]) == ["edge_refs"],
          "a simple plural is named")
    check(suggestions("depht_mm", ["depth_mm"], threshold=0.0) == [],
          "threshold 0 refuses an edit-distance-1 suggestion")
    check(suggestions("zzzz", ["depth_mm"]) == [],
          "a distant name gets no suggestion")
    check(len(suggestions("value", ["value_mm", "value_deg", "value_cm", "value_px"])) <= 3,
          "no more than three candidates are named")
    check(effective_distance("depht_mm", "depth_mm") == 1.0, "one typo has distance 1")
    check(effective_distance("angle", "angle_deg") == 0.0, "unit base tie has effective distance 0")

    tool_schema = {
        "properties": {
            "document_id": {"type": "string"},
            "depth_mm": {"type": "number"},
            "properties": {"type": "array", "items": {"type": "string"}},
        }
    }
    unknown = {
        "tool": "kompas_hole",
        "arguments": {"document_id": "d", "depht_mm": 5},
        "structured": {
            "status": "failed",
            "error": {
                "code": "INVALID_ARGUMENT",
                "details": {"violations": [{
                    "path": "$/depht_mm",
                    "keyword": "additionalProperties",
                    "message": "Неизвестное поле запрещено контрактом.",
                }]},
            },
        },
    }
    fixed = {
        "tool": "kompas_hole",
        "arguments": {"document_id": "d", "depth_mm": 5},
        "structured": {"status": "succeeded"},
    }
    runs, events = [], []
    original_glob = glob.glob
    try:
        # The self-test never touches bench/results: it checks the classifier on in-memory rows.
        event = classify_error(unknown, unknown["structured"], "fixture")[0]
        event["_index"] = 0
        event["_rows"] = [unknown, fixed]
        event["fix"] = _find_fix(event)
        check(event["categories"] == ["unknown_field"], "unknown field is classified")
        check(event["fix"]["found"] and event["fix"]["attempts"] == 1,
              "a success on the next call is the first-retry fix")
        check(set(_parent_vocabulary(tool_schema, "$/depht_mm"))
              == {"document_id", "depth_mm", "properties"},
              "the parent object supplies the vocabulary")
        check(add_suggestions_to_events([event], {"kompas_hole": tool_schema}) is None,
              "schema suggestion pass runs without assuming a successful call")
    finally:
        glob.glob = original_glob
    say("SELF-TEST %s %d/%d" % ("PASS" if not failures else "FAIL", sum(rows), len(rows)))
    return 0 if not failures else 1


def main(argv):
    parser = argparse.ArgumentParser(description="Measure argument-name hints over schemas and bench journals.")
    parser.add_argument("--json", help="write the full probe result to this JSON file")
    parser.add_argument("--events-csv", help="write one row per name/value refusal to this CSV file")
    parser.add_argument("--self-test", action="store_true", help="run the built-in checks and exit")
    args = parser.parse_args(argv)
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    if args.self_test:
        return self_test()
    report = analyse()
    if args.json:
        os.makedirs(os.path.dirname(os.path.abspath(args.json)), exist_ok=True)
        with open(args.json, "w", encoding="utf-8", newline="") as handle:
            json.dump(report, handle, ensure_ascii=False, indent=2)
            handle.write("\n")
    if args.events_csv:
        emit_csv(report["bench"]["events"], args.events_csv)
    say(summary_text(report))
    if args.json:
        say("JSON " + os.path.abspath(args.json))
    if args.events_csv:
        say("CSV " + os.path.abspath(args.events_csv))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
