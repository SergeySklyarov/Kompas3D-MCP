"""Audit one benchmark run's MCP call journal for product defects.

WHAT THIS INSTRUMENT IS. A benchmark run is also a server check: an agent that "coped" and an agent
that "made a mistake" look the same in a verdict, and a product defect can hide in either. The audit
reads the run's `calls.jsonl` (full argument, full answer, its moment) and marks CANDIDATES; the class
of every candidate is given by the executor, by call number, as the order requires.

WHY CANDIDATES, NOT VERDICTS. Half of the checks need a reading of intent: "success without change" is
a defect only for a tool that promised a change. The instrument therefore never says "defect"; it
names the calls that a person must read, so a green run can be shown to produce none.

CHECKS (each one is a list of calls, never a bare count):
 1. the answer does not satisfy the tool's published `outputSchema` (`schemas/output/`);
 2. internal error, unhandled exception, broken answer, refusal without a code;
 3. a mutating call answered success, yet the document revision did not move;
 4. a read shows a revision the last mutation did not name;
 5. the answer contradicts itself (`succeeded` with an error, `failed` without one, text against JSON);
 6. a refusal on a valid input: the same tool with the same arguments passed later in the run;
 7. `\\uXXXX` in the text block, or an answer longer than 100 000 characters;
 8. a server warning, after which the agent's next call failed.

THE PER-TOOL TABLE. Besides the checks the audit builds one row per operation: calls, refusals by the
codes they carry, refusals of the SCHEMA (`INVALID_ARGUMENT`), calls repeated back to back, calls that
carried a warning, "success" answers on a part the judge then failed, and the model's own review lines.
Every finding carries a SUGGESTED class of the methodology (tool defect, description defect, capability
gap, environment failure); the final class is given by the run analysis.

LIMIT: checks 3 and 4 judge by the document revision the envelope reports. A tool that changes the
document without bumping the revision is invisible to them; the executor reads the candidates, and
the absence of a candidate is not a proof of absence of the defect.

LIMIT: a model mistake is never assigned automatically - the journal of a wrong but successful build
looks like a tool defect, so `model_error` is left to the run analysis.

Usage:
  PY -I scripts/bench-audit.py <run dir or calls.jsonl> [--out audit.json]
                              [--judge verify.json] [--review mcp_review.json]
  PY -I scripts/bench-audit.py --self-test

Exit code 0 - the audit ran; 2 - the instrument refused.
"""

import argparse
import datetime
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCHEMAS = os.path.join(ROOT, "schemas", "output")

# INVARIANT: these tools legitimately answer success without moving the revision. A save writes the
# file, not the model; a close or an export changes no document state that a revision counts.
NO_REVISION_TOOLS = {"kompas_save_document", "kompas_close_document", "kompas_export_image",
                     "kompas_export_drawing", "kompas_release_session", "kompas_disconnect"}
NO_REVISION_PREFIXES = ("kompas_export_", "kompas_save_", "kompas_close_")
# A read reports the revision it saw; "the revision did not move" is a defect only for a write.
READ_PREFIXES = ("kompas_get_", "kompas_list_", "kompas_check_", "kompas_find_",
                 "kompas_describe_", "kompas_health", "kompas_capabilities")
INTERNAL_MARKERS = ("unhandled exception", "stacktrace", "stack trace", "system.nullreference",
                    "system.invalidoperation", "system.argumentexception", "object reference not set",
                    "internal server error", "internal_error")
TEXT_ESCAPE = re.compile(r"\\u[0-9a-fA-F]{4}")
LONG_ANSWER = 100000

# The model's own review lives in the run directory; the runner also records it in `result.json`.
REVIEW_RELATIVE = os.path.join("out", "mcp_review.json")
REVIEW_FINDINGS_LIMIT = 50
REVIEW_FIELD_LIMIT = 2000

# INVARIANT: a class is a SUGGESTION of the methodology; the run analysis gives the final one.
# History: docs/decisions/bench.md#methodology-v2
CLASS_TOOL = "tool_defect"
CLASS_DESCRIPTION = "description_defect"
CLASS_CAPABILITY = "capability_gap"
CLASS_ENVIRONMENT = "environment_failure"
CLASSES = (CLASS_TOOL, CLASS_DESCRIPTION, CLASS_CAPABILITY, CLASS_ENVIRONMENT)
# INVARIANT: a schema refusal means the model read a field differently, which is a description defect.
# History: docs/decisions/bench.md#methodology-v2
CODE_CLASS = {
    "INVALID_ARGUMENT": CLASS_DESCRIPTION,
    "STALE_REFERENCE": CLASS_DESCRIPTION,
    "REVISION_CONFLICT": CLASS_DESCRIPTION,
    "OPERATION_ID_CONFLICT": CLASS_DESCRIPTION,
    "AMBIGUOUS_SELECTION": CLASS_DESCRIPTION,
    "NOT_SUPPORTED": CLASS_CAPABILITY,
    "UNSUPPORTED": CLASS_CAPABILITY,
    "NOT_IMPLEMENTED": CLASS_CAPABILITY,
    "APPLICATION_DISCONNECTED": CLASS_ENVIRONMENT,
    "SESSION_NOT_ACQUIRED": CLASS_ENVIRONMENT,
    "SESSION_OWNER_ACTIVE": CLASS_ENVIRONMENT,
    "TIMEOUT": CLASS_ENVIRONMENT,
    "DOCUMENT_STATE_UNKNOWN": CLASS_ENVIRONMENT,
}
# A judge item names a part of the drawing, and the part names the tool that produced it: a "success"
# from that tool against a failed item is a false-success candidate. 3D rows measure the whole body.
JUDGE_PARTS = {
    "kompas_set_sheet_format": ("sheet_format", "sheet_orientation"),
    "kompas_create_drawing_views": ("views_base", "scale"),
    "kompas_create_section_view": ("views_sections",),
    "kompas_add_dimension": ("dimensions",),
    "kompas_set_title_block": ("title_name", "title_material"),
    "kompas_set_technical_demand": ("technical_demand_",),
}
REFUSAL_STATUSES = ("failed", "outcome_unknown")

# TEST: only the self-test sets this; a real audit reads `schemas/output/` and never guesses.
SCHEMA_OVERRIDE = None


def say(text=""):
    print(text, flush=True)


def utc_now():
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def row_text(row):
    """The answer's text block, whether the journal kept a text field or a raw MCP result."""
    if isinstance(row.get("text"), str):
        return row["text"]
    result = row.get("result") or {}
    parts = [part.get("text", "") for part in result.get("content") or []
             if isinstance(part, dict) and part.get("type") == "text"]
    return "".join(parts)


def row_envelope(row):
    """The response envelope, whether the journal kept it parsed or inside a raw MCP result."""
    if isinstance(row.get("structured"), dict):
        return row["structured"]
    result = row.get("result") or {}
    envelope = result.get("structuredContent")
    return envelope if isinstance(envelope, dict) else None


def operation_of(row):
    """The operation whose answer this call carries: `kompas_run` carries the id it was given."""
    tool = str(row.get("tool") or "")
    if tool == "kompas_run":
        return str((row.get("arguments") or {}).get("id") or "")
    return tool


def load_calls(path):
    """Journal rows of one run: a directory with `calls.jsonl`, or the file itself."""
    if os.path.isdir(path):
        path = os.path.join(path, "calls.jsonl")
    if not os.path.isfile(path):
        raise SystemExit("audit: no calls journal at %s" % path)
    rows = []
    with open(path, encoding="utf-8", errors="replace") as handle:
        for index, line in enumerate(handle, 1):
            line = line.strip()
            if not line:
                continue
            try:
                row = json.loads(line)
            except ValueError:
                rows.append({"seq": index, "tool": "?", "broken_line": True})
                continue
            rows.append(row)
    return rows, os.path.abspath(path)


def schema_of(operation):
    """The published output schema of an operation, or None when the catalog has none."""
    path = os.path.join(SCHEMAS, operation + ".json")
    if not operation or not os.path.isfile(path):
        return None
    with open(path, encoding="utf-8-sig") as handle:
        return json.load(handle)


def violations(schema, value, path="", root=None):
    """Paths where a value leaves a JSON-schema subset: type, enum, required, properties, items, ref."""
    root = root if root is not None else schema
    found = []
    if not isinstance(schema, dict):
        return found
    if "$ref" in schema:
        target = resolve_ref(root, schema["$ref"])
        return violations(target, value, path, root) if target else found
    for key in ("anyOf", "oneOf"):
        if key in schema:
            branches = schema[key] or []
            if not any(not violations(branch, value, path, root) for branch in branches):
                found.append({"path": path or "<answer>", "rule": key,
                              "message": "no branch of %s matched" % key})
            return found
    expected = schema.get("type")
    if expected is not None:
        allowed = expected if isinstance(expected, list) else [expected]
        if not any(type_matches(item, value) for item in allowed):
            found.append({"path": path or "<answer>", "rule": "type",
                          "message": "expected %s, got %s" % (allowed, json_type(value))})
    if "enum" in schema and value not in schema["enum"]:
        found.append({"path": path or "<answer>", "rule": "enum", "message": repr(value)})
    if isinstance(value, dict):
        for name in schema.get("required") or []:
            if name not in value:
                found.append({"path": join(path, name), "rule": "required",
                              "message": "required field is absent"})
        properties = schema.get("properties") or {}
        for name, child in value.items():
            if name in properties:
                found.extend(violations(properties[name], child, join(path, name), root))
            elif schema.get("additionalProperties") is False:
                found.append({"path": join(path, name), "rule": "additional_field",
                              "message": "field is not declared, object is closed"})
    elif isinstance(value, list) and isinstance(schema.get("items"), dict):
        for index, child in enumerate(value):
            found.extend(violations(schema["items"], child, "%s[%d]" % (path, index), root))
    return found


def resolve_ref(root, reference):
    if not reference.startswith("#/"):
        return None
    node = root
    for part in reference[2:].split("/"):
        if not isinstance(node, dict) or part not in node:
            return None
        node = node[part]
    return node


def join(path, name):
    return name if not path else path + "." + name


def json_type(value):
    if value is None:
        return "null"
    if isinstance(value, bool):
        return "boolean"
    if isinstance(value, int):
        return "integer"
    if isinstance(value, float):
        return "number"
    if isinstance(value, str):
        return "string"
    if isinstance(value, list):
        return "array"
    return "object"


def type_matches(expected, value):
    actual = json_type(value)
    if expected == "number":
        return actual in ("number", "integer")
    return expected == actual


def error_code(envelope):
    error = (envelope or {}).get("error")
    return error.get("code") if isinstance(error, dict) else None


def comparable_arguments(row):
    """The arguments minus the per-call ids: a retry after a refusal uses a new operation id."""
    arguments = dict(row.get("arguments") or {})
    for key in ("operation_id", "expected_revision", "timeout_ms"):
        arguments.pop(key, None)
    return arguments


def check_schema(rows):
    """1. The answer against its published outputSchema."""
    candidates, checked, missing = [], 0, {}
    for row in rows:
        envelope = row_envelope(row)
        operation = operation_of(row)
        if not isinstance(envelope, dict):
            continue
        if SCHEMA_OVERRIDE is not None:
            schema = SCHEMA_OVERRIDE.get(operation)
        else:
            schema = schema_of(operation)
        if schema is None:
            missing[operation] = missing.get(operation, 0) + 1
            continue
        checked += 1
        for trouble in violations(schema, envelope):
            candidates.append({"seq": row.get("seq"), "tool": operation,
                               "path": trouble["path"], "rule": trouble["rule"],
                               "message": trouble["message"]})
    note = None
    if missing:
        note = "schema not found for: " + ", ".join("%s (%d)" % item for item in sorted(missing.items()))
    return candidates, {"checked": checked, "missing": missing}, note


def check_internal(rows):
    """2. Internal error, unhandled exception, broken answer, refusal without a code."""
    candidates = []
    for row in rows:
        envelope = row_envelope(row)
        text = row_text(row).lower()
        marker = next((item for item in INTERNAL_MARKERS if item in text), None)
        if marker:
            candidates.append({"seq": row.get("seq"), "tool": row.get("tool"),
                               "why": "text carries %r" % marker})
            continue
        if not isinstance(envelope, dict):
            if row.get("is_error") or row.get("broken_line"):
                candidates.append({"seq": row.get("seq"), "tool": row.get("tool"),
                                   "why": "error answer without a readable envelope"})
            continue
        status = envelope.get("status")
        if status == "failed" and not error_code(envelope):
            candidates.append({"seq": row.get("seq"), "tool": row.get("tool"),
                               "why": "failed without an error code"})
        elif status == "succeeded" and envelope.get("error"):
            candidates.append({"seq": row.get("seq"), "tool": row.get("tool"),
                               "why": "succeeded with an error object"})
    return candidates, {}, None


def declared_no_change(row, envelope):
    """Whether the answer itself says the request needed no change: then the revision cannot move.

    MEASURED: a repeated title-block write answers `title_block_unchanged` with `document_changed=false`,
    and a repeated sheet format answers the same `before` and `after`. Both are honest no-ops, not a
    "success without change" defect, so check 3 must not report them.
    """
    text = row_text(row).lower()
    if "document_changed=false" in text.replace(" ", "") or "unchanged" in text:
        return True
    payload = envelope.get("result")
    if isinstance(payload, dict):
        before, after = payload.get("before"), payload.get("after")
        return isinstance(before, dict) and before == after
    return False


def check_no_change(rows):
    """3. A mutating call answered success, yet the revision did not move."""
    candidates = []
    for row in rows:
        envelope = row_envelope(row)
        if not isinstance(envelope, dict) or envelope.get("status") != "succeeded":
            continue
        operation = operation_of(row)
        before, after = envelope.get("revision_before"), envelope.get("revision_after")
        if not isinstance(before, int) or not isinstance(after, int):
            continue
        if before == after and operation not in NO_REVISION_TOOLS \
                and not operation.startswith(NO_REVISION_PREFIXES) \
                and not operation.startswith(READ_PREFIXES) \
                and not declared_no_change(row, envelope):
            candidates.append({"seq": row.get("seq"), "tool": operation,
                               "document_id": envelope.get("document_id"),
                               "revision": before,
                               "why": "success did not move the revision"})
    return candidates, {}, None


def check_unnamed_change(rows):
    """4. A read shows a revision the last mutation did not name."""
    candidates, last = [], {}
    for row in rows:
        envelope = row_envelope(row)
        if not isinstance(envelope, dict):
            continue
        document = envelope.get("document_id")
        if not isinstance(document, str):
            continue
        after, before = envelope.get("revision_after"), envelope.get("revision_before")
        named = after if isinstance(after, int) else before
        payload = envelope.get("result")
        seen = payload.get("revision") if isinstance(payload, dict) else None
        previous = last.get(document, 0)
        if isinstance(seen, int) and seen > previous and seen != after:
            candidates.append({"seq": row.get("seq"), "tool": operation_of(row),
                               "document_id": document,
                               "why": "read saw revision %d, last named %d"
                                      % (seen, previous)})
        if isinstance(seen, int):
            last[document] = max(previous, seen)
        if isinstance(named, int):
            last[document] = max(last.get(document, 0), named)
        if operation_of(row) == "kompas_close_document":
            last.pop(document, None)
    return candidates, {}, None


def check_contradiction(rows):
    """5. The answer contradicts itself."""
    candidates = []
    for row in rows:
        envelope = row_envelope(row)
        if not isinstance(envelope, dict):
            continue
        status, code = envelope.get("status"), error_code(envelope)
        if status == "succeeded" and code:
            candidates.append({"seq": row.get("seq"), "tool": operation_of(row),
                               "why": "succeeded with error code %s" % code})
        if status == "failed" and not code:
            candidates.append({"seq": row.get("seq"), "tool": operation_of(row),
                               "why": "failed without an error code"})
        prefix = row_text(row).split("\n", 1)[0]
        if status and (": %s" % status) not in prefix and prefix.startswith(operation_of(row)):
            candidates.append({"seq": row.get("seq"), "tool": operation_of(row),
                               "why": "text says %r, JSON says %r" % (prefix[:80], status)})
    return candidates, {}, None


def check_refusal_then_success(rows):
    """6. A refusal on a valid input: the same call passed later in the run."""
    candidates = []
    for index, row in enumerate(rows):
        envelope = row_envelope(row)
        if not isinstance(envelope, dict):
            continue
        if envelope.get("status") not in ("failed", "outcome_unknown"):
            continue
        tool, arguments = row.get("tool"), comparable_arguments(row)
        for later in rows[index + 1:]:
            later_envelope = row_envelope(later)
            if later.get("tool") != tool:
                continue
            if comparable_arguments(later) != arguments:
                continue
            if isinstance(later_envelope, dict) and later_envelope.get("status") == "succeeded":
                candidates.append({"seq": row.get("seq"), "tool": tool,
                                   "passed_at": later.get("seq"),
                                   "code": error_code(envelope),
                                   "why": "same call passed later: candidate for a kernel refusal "
                                          "with a snapshot, or for a defect without one"})
                break
    return candidates, {}, None


def check_text(rows):
    """7. Escaped characters in the text block; an answer over 100 000 characters."""
    candidates = []
    for row in rows:
        text = row_text(row)
        if TEXT_ESCAPE.search(text):
            candidates.append({"seq": row.get("seq"), "tool": row.get("tool"),
                               "why": "text block carries \\uXXXX escapes",
                               "sample": TEXT_ESCAPE.search(text).group(0)})
        if len(text) > LONG_ANSWER:
            candidates.append({"seq": row.get("seq"), "tool": row.get("tool"),
                               "why": "answer is %d characters" % len(text)})
    return candidates, {}, None


def check_warning_then_error(rows):
    """8. A warning, after which the agent's next call failed."""
    candidates = []
    for index, row in enumerate(rows):
        envelope = row_envelope(row)
        if not isinstance(envelope, dict) or not envelope.get("warnings"):
            continue
        following = rows[index + 1] if index + 1 < len(rows) else None
        if following is None:
            continue
        later = row_envelope(following)
        failed = (following.get("is_error")
                  or (isinstance(later, dict) and later.get("status") == "failed"))
        if failed:
            candidates.append({"seq": row.get("seq"), "tool": operation_of(row),
                               "next_seq": following.get("seq"), "next_tool": following.get("tool"),
                               "warning": str(envelope["warnings"][0])[:200]})
    return candidates, {}, None


CHECKS = (
    ("1", "answer against its published outputSchema", check_schema, CLASS_TOOL),
    ("2", "internal error, exception, broken answer", check_internal, CLASS_TOOL),
    ("3", "success without a change of the revision", check_no_change, CLASS_TOOL),
    ("4", "a change the last mutation did not name", check_unnamed_change, CLASS_TOOL),
    ("5", "the answer contradicts itself", check_contradiction, CLASS_TOOL),
    ("6", "a refusal on a valid input", check_refusal_then_success, CLASS_TOOL),
    ("7", "escaped characters or a very long answer", check_text, CLASS_TOOL),
    ("8", "a warning, then a failed call", check_warning_then_error, CLASS_DESCRIPTION),
)


def review_path(path):
    """The model's review file of a run: `out/mcp_review.json` beside `calls.jsonl`, or in the run dir."""
    base = path if os.path.isdir(path) else os.path.dirname(os.path.abspath(path))
    for candidate in (os.path.join(base, REVIEW_RELATIVE), os.path.join(base, "mcp_review.json")):
        if os.path.isfile(candidate):
            return candidate
    return None


def read_review(path):
    """The model's own account of the tools that behaved unlike it expected: parsed, never repaired.

    INVARIANT: the review is recorded as written and never changes a verdict; a missing or unparsed
    file is a fact of the run (`read: false`, `error`), and the page shows that instead of nothing.
    History: docs/decisions/bench.md#methodology-v2
    """
    found = review_path(path) if path else None
    facts = {"file": (found or "").replace(os.sep, "/"), "read": False, "error": None,
             "findings": []}
    if not found:
        facts["error"] = "no_file"
        return facts
    try:
        with open(found, encoding="utf-8-sig") as handle:
            payload = json.load(handle)
    except ValueError as trouble:
        facts["error"] = "not_json: %s" % str(trouble)[-160:]
        return facts
    findings = payload.get("findings") if isinstance(payload, dict) else None
    if not isinstance(findings, list):
        facts["error"] = "no_findings_list"
        return facts
    facts["read"] = True
    for item in findings[:REVIEW_FINDINGS_LIMIT]:
        if not isinstance(item, dict):
            facts["error"] = "a finding is not an object"
            continue
        facts["findings"].append({key: str(item.get(key) or "").strip()[:REVIEW_FIELD_LIMIT]
                                  for key in ("tool", "expected", "got")})
    if len(findings) > REVIEW_FINDINGS_LIMIT:
        facts["error"] = "only the first %d findings are kept" % REVIEW_FINDINGS_LIMIT
    return facts


def new_tool_row(tool):
    return {"tool": tool, "calls": 0, "refused": {}, "schema_refusals": 0, "repeats": 0,
            "warnings": 0, "false_success": 0, "review": 0, "classes": {}, "findings": []}


def add_finding(row, kind, suggested, seq=None, why=None):
    """One finding of a tool: what was seen, where, and the class the instrument suggests."""
    row["classes"][suggested] = row["classes"].get(suggested, 0) + 1
    row["findings"].append({"kind": kind, "class": suggested, "seq": seq, "why": why})


def tool_table(rows, judge=None, review=None):
    """One row per operation: calls, refusals, schema refusals, repeats, warnings, false successes.

    INVARIANT: a repeat is the SAME call — same operation and the same arguments — made again right
    after itself, as `docs/decisions/bench.md#methodology-v2` defines it. Two different calls of one
    operation in a row are ordinary work: a model that places 24 different dimensions calls
    `kompas_add_dimension` 24 times, and counting that as repeats said 32 on a run with none.
    """
    table, previous = {}, None
    for row in rows:
        tool = operation_of(row)
        item = table.setdefault(tool, new_tool_row(tool))
        item["calls"] += 1
        envelope = row_envelope(row)
        status = envelope.get("status") if isinstance(envelope, dict) else None
        code = error_code(envelope)
        if status in REFUSAL_STATUSES:
            item["refused"][str(code or "no_code")] = item["refused"].get(str(code or "no_code"), 0) + 1
            if code == "INVALID_ARGUMENT":
                item["schema_refusals"] += 1
            # MEASURED: a code that names its kind is a candidate by itself; a geometry refusal of the
            # kernel is a column count only, because the run analysis reads it with its snapshot.
            suggested = CODE_CLASS.get(str(code or ""))
            if suggested:
                add_finding(item, "refusal", suggested, row.get("seq"), "refusal %s" % code)
        if isinstance(envelope, dict) and envelope.get("warnings"):
            item["warnings"] += 1
        signature = (tool, json.dumps(comparable_arguments(row), sort_keys=True, default=str))
        if previous is not None and previous[0] == tool and previous[1] == signature:
            item["repeats"] += 1
            if status == "succeeded" and previous[2] == "succeeded":
                add_finding(item, "repeat", CLASS_DESCRIPTION, row.get("seq"),
                            "the same call repeated after a success")
        previous = (tool, signature, status)
    for tool, found in false_success(rows, judge).items():
        item = table.setdefault(tool, new_tool_row(tool))
        for finding in found:
            item["false_success"] += 1
            add_finding(item, finding["kind"], finding["class"], finding["seq"], finding["why"])
    for finding in (review or {}).get("findings") or []:
        tool = finding.get("tool") or "?"
        item = table.setdefault(tool, new_tool_row(tool))
        item["review"] += 1
        add_finding(item, "review", CLASS_DESCRIPTION, None, "the model's own report")
    ordered = sorted(table.values(), key=lambda item: (-item["calls"], item["tool"]))
    for item in ordered:
        item["refused"] = dict(sorted(item["refused"].items()))
    return ordered


def false_success(rows, judge):
    """Tools that answered success on a part of the drawing the judge then failed.

    INVARIANT: only a judge that names its parts can be matched to a tool (`items` of the 2D judge);
    the 3D rows measure the whole body, so no tool is named there and the table says nothing rather
    than guessing. History: docs/decisions/bench.md#methodology-v2
    """
    failed_parts = [str(item.get("id") or "") for item in (judge or {}).get("items") or []
                    if item.get("passed") is False]
    if not failed_parts:
        return {}
    blamed = set()
    for tool, parts in JUDGE_PARTS.items():
        if any(prefix == part or part.startswith(prefix)
               for part in failed_parts for prefix in parts):
            blamed.add(tool)
    found = {}
    for row in rows:
        tool = operation_of(row)
        envelope = row_envelope(row)
        if tool not in blamed or not isinstance(envelope, dict):
            continue
        if envelope.get("status") != "succeeded":
            continue
        found.setdefault(tool, []).append(
            {"kind": "false_success", "class": CLASS_TOOL, "seq": row.get("seq"),
             "why": "success while the judge failed the same part"})
    return found


def audit(rows, judge=None, review=None):
    checks, total = [], 0
    for number, title, function, suggested in CHECKS:
        candidates, facts, note = function(rows)
        for item in candidates:
            item.setdefault("class", suggested)
        total += len(candidates)
        checks.append({"id": number, "title": title,
                       "status": "candidates" if candidates else "clean",
                       "facts": facts, "note": note, "candidates": candidates})
    tools = tool_table(rows, judge, review)
    # INVARIANT: one call is reported once. A table finding that a check already names keeps its row in
    # the tool's counters and is marked as seen, but it does not raise the candidate count again.
    reported = {item.get("seq") for record in checks for item in record["candidates"]}
    table_findings = 0
    for item in tools:
        kept = [finding for finding in item["findings"]
                if finding.get("seq") is None or finding["seq"] not in reported]
        item["reported_by_check"] = len(item["findings"]) - len(kept)
        item["findings"] = kept
        table_findings += len(kept)
        item["classes"] = {}
        for finding in kept:
            item["classes"][finding["class"]] = item["classes"].get(finding["class"], 0) + 1
    review = review or {"file": "", "read": False, "error": "no_file", "findings": []}
    return {"generated_utc": utc_now(), "calls": len(rows),
            "candidates": total + table_findings,
            "checks_candidates": total, "table_findings": table_findings,
            "checks": checks, "tools": tools, "review": review,
            "classes": class_counts(tools)}


def class_counts(tools):
    """How many findings of the table carry each suggested class: what the page's first table says."""
    counts = {}
    for item in tools:
        for name, value in item["classes"].items():
            counts[name] = counts.get(name, 0) + value
    return dict(sorted(counts.items()))


def run_audit(path, out=None, judge=None, review=None):
    rows, calls_path = load_calls(path)
    report = audit(rows, load_judge(judge), read_review(review or path))
    report["source"] = calls_path
    target = out or os.path.join(os.path.dirname(calls_path), "audit.json")
    os.makedirs(os.path.dirname(os.path.abspath(target)), exist_ok=True)
    with open(target, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(report, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    say("AUDIT calls=%d candidates=%d (checks %d, table %d)"
        % (report["calls"], report["candidates"], report["checks_candidates"],
           report["table_findings"]))
    for check in report["checks"]:
        say("  %s %-46s %s" % (check["id"], check["title"], check["status"]))
        for candidate in check["candidates"][:5]:
            say("      seq=%s %s %s" % (candidate.get("seq"), candidate.get("tool"),
                                        candidate.get("why") or candidate.get("rule")))
    for item in report["tools"]:
        if item["findings"]:
            say("  tool %-32s calls=%d findings=%d" % (item["tool"], item["calls"],
                                                      len(item["findings"])))
    if not report["review"]["read"]:
        say("  review %s" % report["review"]["error"])
    say("AUDIT_OUT " + os.path.abspath(target))
    return 0


def load_judge(path):
    """The judge's block of a run, given as a file: the parts of a drawing the verdict names."""
    if not path:
        return None
    if not os.path.isfile(path):
        raise SystemExit("audit: no judge file at %s" % path)
    with open(path, encoding="utf-8-sig") as handle:
        return json.load(handle)


def sample_rows():
    """A green journal plus one planted defect per check; the self-test judges both sides."""
    base = {"contract_version": "1.0", "operation_id": None, "status": "succeeded",
            "application_id": None, "document_id": None, "revision_before": None,
            "revision_after": None, "result": {"document_id": None, "bodies": 1},
            "verification": {"level": "structure_checked", "checks": [], "unverified_aspects": []},
            "warnings": [], "artifacts": [], "error": None}
    sample_schema = {
        "type": "object",
        "required": ["contract_version", "operation_id", "status", "application_id", "document_id",
                     "revision_before", "revision_after", "result", "verification", "warnings",
                     "artifacts", "error"],
        "properties": {"status": {"type": "string", "enum": ["succeeded", "failed"]},
                       "contract_version": {"type": "string"},
                       "document_id": {"type": ["string", "null"]},
                       "revision_before": {"type": ["integer", "null"]},
                       "revision_after": {"type": ["integer", "null"]}},
        "additionalProperties": True,
    }

    def make(tool, arguments, envelope, text=None, is_error=False):
        row = {"tool": tool, "arguments": arguments, "is_error": is_error,
               "structured": envelope,
               "text": text if text is not None else "%s: %s\n%s" % (
                   tool, (envelope or {}).get("status"), json.dumps(envelope, ensure_ascii=False))}
        row["text_chars"] = len(row["text"])
        return row

    green = [
        make("kompas_extrude", {"application_id": "a" * 32},
             dict(base, document_id="d" * 32, revision_before=0, revision_after=1)),
        make("kompas_get_context", {"document_id": "d" * 32},
             dict(base, document_id="d" * 32, revision_before=1, revision_after=1,
                  result={"document_id": "d" * 32, "revision": 1})),
        make("kompas_extrude", {"document_id": "d" * 32},
             dict(base, document_id="d" * 32, revision_before=1, revision_after=2,
                  result={"document_id": "d" * 32, "revision": 2})),
    ]
    for index, row in enumerate(green, 1):
        row["seq"] = index
    planted = []
    for number, _title, _function, _suggested in CHECKS:
        rows = json.loads(json.dumps(green))
        last = len(rows) - 1
        if number == "1":
            rows[last]["structured"]["status"] = 7
        elif number == "2":
            rows[last]["structured"]["status"] = "failed"
        elif number == "3":
            rows[last]["structured"]["revision_after"] = rows[last]["structured"]["revision_before"]
        elif number == "4":
            rows.insert(last, make("kompas_get_context", {"document_id": "d" * 32},
                                  dict(base, document_id="d" * 32, revision_before=2,
                                       revision_after=2,
                                       result={"document_id": "d" * 32, "revision": 9})))
        elif number == "5":
            rows[last]["structured"]["error"] = {"code": "X"}
        elif number == "6":
            call = {"document_id": "d" * 32, "point": [0, 0, 0]}
            rows.insert(1, make("kompas_locate_point", call,
                                dict(base, status="failed", document_id="d" * 32,
                                     error={"code": "GEOMETRY_FAILED"}), is_error=True))
            rows.insert(2, make("kompas_locate_point", call, dict(base, document_id="d" * 32)))
        elif number == "7":
            rows[last]["text"] = "kompas_extrude: succeeded\n" + "x" * (LONG_ANSWER + 1)
        elif number == "8":
            rows.insert(0, make("kompas_get_context", {}, dict(base, warnings=["careful"])))
            rows[1]["is_error"] = True
        for position, row in enumerate(rows, 1):
            row["seq"] = position
        planted.append(rows)
    return green, planted, sample_schema


def make_row(tool, arguments, envelope, sample_schema):
    """One journal row of a fixture: the shape `calls.jsonl` really has."""
    row = {"tool": tool, "arguments": arguments, "is_error": envelope.get("status") != "succeeded",
           "structured": envelope}
    row["text"] = "%s: %s\n%s" % (tool, envelope.get("status"),
                                  json.dumps(envelope, ensure_ascii=False))
    return row


def table_fixtures(sample_schema):
    """One fixture per finding kind of the per-tool table, with the class it must be given.

    INVARIANT: every class the instrument suggests has a fixture, so a class that stops being
    assigned fails the self-test instead of vanishing silently.
    """
    envelope = {"contract_version": "1.0", "operation_id": None, "status": "succeeded",
                "application_id": None, "document_id": "d" * 32, "revision_before": 0,
                "revision_after": 1, "result": {"document_id": "d" * 32}, "verification": {},
                "warnings": [], "artifacts": [], "error": None}

    def rows_of(*items):
        found = []
        for index, item in enumerate(items, 1):
            item["seq"] = index
            found.append(item)
        return found

    def refused(tool, code):
        return make_row(tool, {"document_id": "d" * 32},
                        dict(envelope, status="failed", error={"code": code}), sample_schema)

    repeat = rows_of(make_row("kompas_extrude", {"document_id": "d" * 32}, dict(envelope),
                              sample_schema),
                     make_row("kompas_extrude", {"document_id": "d" * 32},
                              dict(envelope, revision_before=1, revision_after=2), sample_schema))
    return {
        "repeat": (repeat, None, None, "repeat", CLASS_DESCRIPTION),
        "schema_refusal": (rows_of(refused("kompas_extrude", "INVALID_ARGUMENT")), None, None,
                           "refusal", CLASS_DESCRIPTION),
        "capability": (rows_of(refused("kompas_boolean", "NOT_SUPPORTED")), None, None,
                       "refusal", CLASS_CAPABILITY),
        "environment": (rows_of(refused("kompas_connect", "APPLICATION_DISCONNECTED")), None, None,
                        "refusal", CLASS_ENVIRONMENT),
        "false_success": (rows_of(make_row("kompas_add_dimension", {"document_id": "d" * 32},
                                           dict(envelope), sample_schema)),
                          {"verdict": "partial",
                           "items": [{"id": "dimensions", "passed": False},
                                     {"id": "sheet_format", "passed": True}]},
                          None, "false_success", CLASS_TOOL),
        "review": (rows_of(make_row("kompas_fillet", {"document_id": "d" * 32}, dict(envelope),
                                    sample_schema)),
                   None, {"file": "out/mcp_review.json", "read": True, "error": None,
                          "findings": [{"tool": "kompas_fillet", "expected": "скругление",
                                        "got": "отказ"}]},
                   "review", CLASS_DESCRIPTION),
    }


def self_test():
    """No KOMPAS, no API: a green journal gives no candidate, each planted defect gives one."""
    rows, failures = [], []

    def check(ok, detail):
        say(("PASS " if ok else "FAIL ") + detail)
        rows.append(ok)
        if not ok:
            failures.append(detail)

    global SCHEMA_OVERRIDE
    green, planted, schema = sample_rows()
    SCHEMA_OVERRIDE = {"kompas_extrude": schema, "kompas_get_context": schema,
                       "kompas_locate_point": schema}
    try:
        clean = audit(green)
        check(clean["candidates"] == 0, "green journal gives no candidate (%d)"
              % clean["candidates"])
        check(bool(clean["tools"]) and not any(item["findings"] for item in clean["tools"]),
              "green journal gives a row per tool and no finding")
        check(clean["review"]["error"] == "no_file", "no review file is a named fact")
        for (number, title, _function, suggested), rows_sample in zip(CHECKS, planted):
            report = audit(rows_sample)
            found = [item for record in report["checks"] if record["id"] == number
                     for item in record["candidates"]]
            check(bool(found), "check %s catches its defect: %s" % (number, title))
            check(all(item.get("class") == suggested for item in found),
                  "check %s suggests %s" % (number, suggested))
        for name, (rows_sample, judge, review, kind, suggested) in table_fixtures(schema).items():
            report = audit(rows_sample, judge, review)
            findings = [finding for item in report["tools"] for finding in item["findings"]]
            check(any(finding["kind"] == kind for finding in findings),
                  "table fixture %s gives a %s finding" % (name, kind))
            check(any(finding["class"] == suggested for finding in findings),
                  "table fixture %s suggests %s" % (name, suggested))
            check(report["candidates"] >= 1, "table fixture %s raises the candidate count" % name)
        body_judge = {"verdict": "fail",
                      "rows": [{"id": "hausdorff", "status": "failed"},
                               {"id": "symdiff", "status": "failed"}]}
        check(not [item for item in audit(green, body_judge)["tools"] if item["false_success"]],
              "a whole-body judge blames no tool: the mapping does not exist")
        # The reported defect: 24 DIFFERENT calls of one operation in a row are work, not repeats.
        envelope = {"contract_version": "1.0", "operation_id": None, "status": "succeeded",
                    "application_id": None, "document_id": "d" * 32, "revision_before": 0,
                    "revision_after": 1, "result": {"document_id": "d" * 32},
                    "verification": {}, "warnings": [], "artifacts": [], "error": None}
        many = []
        for index in range(24):
            item = make_row("kompas_add_dimension",
                            {"document_id": "d" * 32, "dimension_type": "linear",
                             "point1": [index, 0, 0], "point2": [index, 10, 0]},
                            dict(envelope), schema)
            item["seq"] = index + 1
            many.append(item)
        many_report = audit(many)
        many_row = [item for item in many_report["tools"] if item["tool"] == "kompas_add_dimension"]
        check(bool(many_row) and many_row[0]["repeats"] == 0,
              "24 different calls of one operation are not repeats (%s)"
              % (many_row[0]["repeats"] if many_row else "no row"))
        check(not any(finding["kind"] == "repeat" for item in many_report["tools"]
                      for finding in item["findings"]),
              "24 different calls raise no repeat finding")
        empty = audit(green, None, {"file": "out/mcp_review.json", "read": True, "error": None,
                                    "findings": []})
        check(empty["candidates"] == 0, "a review with no finding adds no candidate")
    finally:
        SCHEMA_OVERRIDE = None
    broken = violations({"type": "object", "required": ["a"],
                         "properties": {"a": {"type": "string"}},
                         "additionalProperties": False}, {"b": 1})
    rules = {item["rule"] for item in broken}
    check("required" in rules and "additional_field" in rules, "schema validator: required+extra")
    check(bool(violations({"anyOf": [{"type": "string"}, {"type": "null"}]}, None)) is False,
          "schema validator: anyOf accepts a branch")
    check(CLASSES == (CLASS_TOOL, CLASS_DESCRIPTION, CLASS_CAPABILITY, CLASS_ENVIRONMENT),
          "every class of the methodology has a name")
    say("SELF-TEST %s %d/%d" % ("PASS" if not failures else "FAIL", sum(rows), len(rows)))
    return 0 if not failures else 1


def main(argv):
    parser = argparse.ArgumentParser(description="Audit a bench run's MCP calls for defects.")
    parser.add_argument("path", nargs="?", help="run directory or calls.jsonl")
    parser.add_argument("--out", help="audit.json path (default: next to calls.jsonl)")
    parser.add_argument("--judge", help="the run's judge block, so a failed part can name a tool")
    parser.add_argument("--review", help="the model's review file (default: out/mcp_review.json)")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args(argv)
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    if args.self_test:
        return self_test()
    if not args.path:
        say("audit: a run directory or calls.jsonl is required")
        return 2
    return run_audit(args.path, args.out, args.judge, args.review)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
