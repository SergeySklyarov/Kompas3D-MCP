"""Probe: save -> reopen, many times, on the "Korpus" shape (наряд SELFBUILD_DEFECTS_0_19, §2.1 п.(б)).

WHY IT EXISTS. The order's evidence was a saved file KOMPAS refused to open, and the only way to tell
"the save lied" from "another KOMPAS release was asked to open it" was to save and reopen many times on
one release. The cause is now established (docs/decisions/files.md#open-version-refusal), so this probe
measures the STABILITY of the save: every run builds the bench scenario's feature set (revolution with an
axis from two points, a boss on the same axis), writes a NEW file, closes the document and reopens the
written file.

The check is the FILE: after the reopen the feature count, body count and fingerprint must equal the ones
the live model had before the save. A run that saves and cannot be reopened is a FAIL with the file named.

Usage: python -I scripts/probe-save-reopen.py --runs 20 [--host <dir>] [--out <dir>]
Exit: 0 - every run saved and reopened; 1 - at least one run failed; 2 - bad arguments.
"""
import argparse
import importlib.util
import json
import os
import shutil
import sys
import time
import uuid

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def load_smoke():
    path = os.path.join(ROOT, "scripts", "mcp-smoke.py")
    spec = importlib.util.spec_from_file_location("mcp_smoke", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class Driver:
    """One Host, one session, one document at a time; every call carries its own operation_id."""

    def __init__(self, host_dir, workdir):
        smoke = load_smoke()
        self.config = os.path.join(workdir, "kompas-mcp.json")
        self._write_config(workdir)
        self.client = smoke.Client(os.path.join(host_dir, "KompasMcp.Host.exe"), self.config)
        self.client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                        "clientInfo": {"name": "probe-save-reopen", "version": "1"}})
        self.client.notify("notifications/initialized")
        self.app = None
        self.doc = None
        self.rev = None

    def _write_config(self, workdir):
        log_dir = os.path.join(workdir, "journal")
        os.makedirs(log_dir, exist_ok=True)
        config = {
            "read_only_roots": [],
            "writable_roots": [workdir],
            "export_roots": [workdir],
            "allow_unc_paths": False,
            "worker_log_path": os.path.join(log_dir, "worker.jsonl"),
            "log_path": os.path.join(log_dir, "host.jsonl"),
            "journal_path": os.path.join(log_dir, "operations.jsonl"),
            "queue_capacity": 64,
            "sync_budget_ms": 40000,
            "operation_budget_ms": 240000,
            "control_copy_directory": workdir,
            "update_check": False,
        }
        with open(self.config, "w", encoding="utf-8", newline="\n") as handle:
            json.dump(config, handle, ensure_ascii=False, indent=2)
            handle.write("\n")

    def call(self, tool, ok_codes=(), **args):
        payload = {key: value for key, value in args.items() if value is not None}
        if self.client.declares_operation_id(tool):
            payload.setdefault("operation_id", str(uuid.uuid4()))
        if self.doc and "document_id" not in payload and self._declares(tool, "document_id"):
            payload["document_id"] = self.doc
        if self.rev is not None and "expected_revision" not in payload \
                and self._declares(tool, "expected_revision"):
            payload["expected_revision"] = self.rev
        _error, envelope, _raw = self.client.tool(tool, payload, timeout=600)
        envelope = envelope or {}
        if envelope.get("revision_after") is not None:
            self.rev = envelope["revision_after"]
        code = (envelope.get("error") or {}).get("code")
        if code and code not in ok_codes:
            failure = envelope.get("error") or {}
            raise RuntimeError(f"{tool}: {code} {failure.get('message')}")
        return envelope.get("result") if not code else envelope

    def _declares(self, tool, field):
        path = os.path.join(ROOT, "schemas", tool + ".json")
        if not os.path.isfile(path):
            return False
        with open(path, encoding="utf-8") as handle:
            schema = json.load(handle)
        return field in (schema.get("properties") or {})

    def close(self):
        try:
            self.client.close()
        except Exception:
            pass


def context(driver):
    """Feature count, body count and fingerprint of the live document — what the file must hold."""
    _error, envelope, _raw = driver.client.tool(
        "kompas_get_context", {"document_id": driver.doc, "detail": "minimal"})
    result = (envelope or {}).get("result") or {}
    return {key: result.get(key) for key in ("feature_count", "body_count", "fingerprint")}


def sketch(driver, plane, entities, name):
    ref = driver.call("kompas_create_sketch", plane=plane, name=name)["id"]
    driver.call("kompas_edit_sketch", sketch_ref=ref, mode="append", entities=entities)
    driver.call("kompas_finish_sketch", sketch_ref=ref, require_closed_profile=True)
    return ref


def build(driver):
    """The bench scenario's feature set: a revolution from two points and a boss on the same axis."""
    created = driver.call("kompas_create_document", application_id=driver.app, kind="part", name="korpus")
    driver.doc = created["id"]
    driver.rev = (driver.call("kompas_get_context", detail="minimal") or {}).get("revision")
    outer = sketch(driver, {"base": "xz"},
                   [{"kind": "polyline", "closed": True,
                     "points_mm": [[0, 0], [50.8, 0], [50.8, -6.35], [38.1, -6.35],
                                   [38.1, -44.45], [19.05, -44.45], [19.05, -57.15], [9.525, -57.15],
                                   [9.525, -63.5], [0, -63.5]]}], "outer")
    driver.call("kompas_rotated", sketch_ref=outer, operation="base", angle_deg=360,
                axis_point1_mm=[0, 0, 0], axis_point2_mm=[0, 0, 1])
    boss = sketch(driver, {"base": "xy", "offset_mm": 31.67},
                  [{"kind": "polyline", "closed": True,
                    "points_mm": [[0, -48.26], [17.83, -48.26], [17.83, 48.26], [0, 48.26]]}], "boss")
    body = (driver.call("kompas_list_bodies") or [{}])[0].get("body_ref")
    driver.call("kompas_rotated", sketch_ref=boss, operation="boss", angle_deg=360,
                axis_point1_mm=[0, -48.26, 31.67], axis_point2_mm=[0, 48.26, 31.67],
                target_body_ref=body)


def one_run(driver, workdir, index):
    """Save the built model to a NEW file and reopen it; returns one row of evidence."""
    before = context(driver)
    path = os.path.join(workdir, f"korpus-{index:02d}.m3d")
    if os.path.exists(path):
        os.remove(path)
    started = time.monotonic()
    saved = driver.call("kompas_save_document", target_path=path)
    save_ms = int((time.monotonic() - started) * 1000)
    row = {"run": index, "bytes": saved.get("byte_length"),
           "sha256": (saved.get("sha256") or "")[:16], "file_kind": saved.get("file_kind"),
           "reopened": False, "same_model": False, "before": before, "after": None,
           "save_ms": save_ms}
    driver.call("kompas_close_document", dirty_policy="refuse")
    driver.doc = None
    driver.rev = None
    opened = driver.call("kompas_open_document", application_id=driver.app, path=path,
                         access="read_only", ok_codes=("DOCUMENT_NOT_FOUND", "DOCUMENT_VERSION_UNSUPPORTED"))
    if "id" not in opened:
        row["refused"] = (opened.get("error") or {}).get("code")
        return row, path
    driver.doc = opened["id"]
    driver.rev = opened.get("revision")
    row["reopened"] = True
    row["after"] = context(driver)
    row["same_model"] = (row["after"]["fingerprint"] is not None
                         and row["after"]["fingerprint"] == before["fingerprint"]
                         and row["after"]["feature_count"] == before["feature_count"]
                         and row["after"]["body_count"] == before["body_count"])
    return row, path


def main(argv):
    parser = argparse.ArgumentParser(add_help=True)
    parser.add_argument("--runs", type=int, required=True)
    parser.add_argument("--host", default=os.path.join(
        ROOT, "src", "KompasMcp.Host", "bin", "x64", "Debug", "net10.0-windows"))
    parser.add_argument("--out", default=os.path.join(ROOT, "scratch", "save-reopen"))
    args = parser.parse_args(argv)
    if args.runs < 1:
        print("--runs must be positive")
        return 2
    workdir = os.path.abspath(args.out)
    if os.path.isdir(workdir):
        shutil.rmtree(workdir)
    os.makedirs(workdir)
    os.environ["TMP"] = os.environ["TEMP"] = os.path.join(workdir, "tmp")
    os.makedirs(os.environ["TMP"], exist_ok=True)

    host_dir = os.path.abspath(args.host)
    if not os.path.isfile(os.path.join(host_dir, "KompasMcp.Host.exe")):
        print(f"no Host in {host_dir}")
        return 2

    rows = []
    driver = Driver(host_dir, workdir)
    try:
        driver.call("kompas_acquire_session")
        application = driver.call("kompas_connect", mode="launch", make_visible=False)
        driver.app = application["application_id"]
        print("host:", host_dir)
        print("app:", application["application"]["application_name"],
              application["application"]["application_version"])
        for index in range(1, args.runs + 1):
            build(driver)
            row, path = one_run(driver, workdir, index)
            rows.append(row)
            verdict = "PASS" if row["reopened"] and row["same_model"] else "FAIL"
            print(f"#{index:02d} {verdict} bytes={row['bytes']} kind={row['file_kind']} "
                  f"reopened={row['reopened']} same_model={row['same_model']} "
                  f"save={row['save_ms']}ms file={os.path.basename(path)}"
                  + (f" refused={row.get('refused')}" if row.get("refused") else ""))
    finally:
        driver.close()
    summary = {
        "runs": len(rows),
        "saved": sum(1 for row in rows if (row["bytes"] or 0) > 0),
        "reopened": sum(1 for row in rows if row["reopened"]),
        "same_model": sum(1 for row in rows if row["same_model"]),
        "failed": [row["run"] for row in rows if not (row["reopened"] and row["same_model"])],
        "rows": rows,
    }
    with open(os.path.join(workdir, "summary.json"), "w", encoding="utf-8", newline="\n") as handle:
        json.dump(summary, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    print(json.dumps({key: summary[key] for key in ("runs", "saved", "reopened", "same_model", "failed")},
                     ensure_ascii=False))
    return 0 if not summary["failed"] else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
