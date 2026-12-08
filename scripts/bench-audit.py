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

LIMIT: checks 3 and 4 judge by the document revision the envelope reports. A tool that changes the
document without bumping the revision is invisible to them; the executor reads the candidates, and
the absence of a candidate is not a proof of absence of the defect.

Usage:
  PY -I scripts/bench-audit.py <run dir or calls.jsonl> [--out audit.json]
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
    ("1", "answer against its published outputSchema", check_schema),
    ("2", "internal error, exception, broken answer", check_internal),
    ("3", "success without a change of the revision", check_no_change),
    ("4", "a change the last mutation did not name", check_unnamed_change),
    ("5", "the answer contradicts itself", check_contradiction),
    ("6", "a refusal on a valid input", check_refusal_then_success),
    ("7", "escaped characters or a very long answer", check_text),
    ("8", "a warning, then a failed call", check_warning_then_error),
)


def audit(rows):
    checks, total = [], 0
    for number, title, function in CHECKS:
        candidates, facts, note = function(rows)
        total += len(candidates)
        checks.append({"id": number, "title": title,
                       "status": "candidates" if candidates else "clean",
                       "facts": facts, "note": note, "candidates": candidates})
    return {"generated_utc": utc_now(), "calls": len(rows), "candidates": total, "checks": checks}


def run_audit(path, out=None):
    rows, calls_path = load_calls(path)
    report = audit(rows)
    report["source"] = calls_path
    target = out or os.path.join(os.path.dirname(calls_path), "audit.json")
    os.makedirs(os.path.dirname(os.path.abspath(target)), exist_ok=True)
    with open(target, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(report, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    say("AUDIT calls=%d candidates=%d" % (report["calls"], report["candidates"]))
    for check in report["checks"]:
        say("  %s %-46s %s" % (check["id"], check["title"], check["status"]))
        for candidate in check["candidates"][:5]:
            say("      seq=%s %s %s" % (candidate.get("seq"), candidate.get("tool"),
                                        candidate.get("why") or candidate.get("rule")))
    say("AUDIT_OUT " + os.path.abspath(target))
    return 0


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
    for number, _title, _function in CHECKS:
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
        for (number, title, _function), rows_sample in zip(CHECKS, planted):
            report = audit(rows_sample)
            found = [item for check_result in report["checks"] if check_result["id"] == number
                     for item in check_result["candidates"]]
            check(bool(found), "check %s catches its defect: %s" % (number, title))
    finally:
        SCHEMA_OVERRIDE = None
    broken = violations({"type": "object", "required": ["a"],
                         "properties": {"a": {"type": "string"}},
                         "additionalProperties": False}, {"b": 1})
    rules = {item["rule"] for item in broken}
    check("required" in rules and "additional_field" in rules, "schema validator: required+extra")
    check(bool(violations({"anyOf": [{"type": "string"}, {"type": "null"}]}, None)) is False,
          "schema validator: anyOf accepts a branch")
    say("SELF-TEST %s %d/%d" % ("PASS" if not failures else "FAIL", sum(rows), len(rows)))
    return 0 if not failures else 1


def main(argv):
    parser = argparse.ArgumentParser(description="Audit a bench run's MCP calls for defects.")
    parser.add_argument("path", nargs="?", help="run directory or calls.jsonl")
    parser.add_argument("--out", help="audit.json path (default: next to calls.jsonl)")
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
    return run_audit(args.path, args.out)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
