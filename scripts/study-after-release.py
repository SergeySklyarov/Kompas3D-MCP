"""Post-fix checks on the Study edition with the Release build: connect variants, short scenario, journal directory.

Usage: python scripts/study-after-release.py [--host <exe>]
Default host is the Release tree build; pass --host to check a delivery build.
"""
import argparse
import importlib.util
import json
import os
import shutil
import sys
import uuid

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(ROOT, "scripts")
sys.path.insert(0, SCRIPT)
from localconfig import local_config, isolate_config

spec = importlib.util.spec_from_file_location("smoke", os.path.join(SCRIPT, "mcp-smoke.py"))
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)

OUT = os.path.join(ROOT, "scratch", "study-repro")
os.makedirs(OUT, exist_ok=True)
DEFAULT_HOST = os.path.join(ROOT, "src", "KompasMcp.Host", "bin", "x64", "Release",
                            "net10.0-windows", "KompasMcp.Host.exe")
parser = argparse.ArgumentParser()
parser.add_argument("--host", default=DEFAULT_HOST)
HOST = os.path.abspath(parser.parse_args().host)
INTEROP = r"C:\Program Files\ASCON\KOMPAS-3D v24\Libs\PolynomLib\Bin\Client"
ENV = {"KOMPAS_MCP_INTEROP_DIR": INTEROP, "KOMPAS_MCP_UPDATE_CHECK": "0"}


def ops():
    return {"operation_id": str(uuid.uuid4())}


def call(client, tool, args, timeout=240):
    e, env, raw = client.tool(tool, args, timeout=timeout)
    code = ((env or {}).get("error") or {}).get("code")
    print("%-28s status=%-9s code=%s" % (tool, (env or {}).get("status"), code))
    if e or code:
        print(json.dumps(env, ensure_ascii=False, indent=1)[:3000])
    return env, code


def result(env):
    return (env or {}).get("result") or {}


def doc_id(env):
    return result(env).get("document_id") or (env or {}).get("document_id")


config = isolate_config(local_config(ROOT), OUT, prefix="study-release")
client = smoke.Client(HOST, config, ENV)
verdicts = {}
try:
    client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                               "clientInfo": {"name": "study-after", "version": "0"}}, timeout=90)
    client.notify("notifications/initialized")

    env, code = call(client, "kompas_acquire_session", {}, 180)
    verdicts["acquire"] = "PASS" if not code else "FAIL"
    env, code = call(client, "kompas_capabilities", {})
    res = result(env)
    print("capabilities before launch: process=%r source=%r running=%r rot=%r" % (
        res.get("kompas_process_name"), res.get("kompas_process_name_source"),
        res.get("running_instances"), res.get("rot_kompas_entries")))
    verdicts["capabilities_name"] = (
        "PASS" if res.get("kompas_process_name") == "kStudy"
        and res.get("running_instances") == 0 else "FAIL")

    env, code = call(client, "kompas_connect", {"mode": "launch", "make_visible": False, **ops()}, 300)
    app = (env or {}).get("application_id") or result(env).get("application_id")
    pid = result(env).get("process_id")
    verdicts["launch"] = "PASS" if not code and app and pid else "FAIL"
    print("launch: app=%s pid=%s" % (app, pid))

    env, code = call(client, "kompas_capabilities", {})
    res = result(env)
    print("capabilities after launch: process=%r source=%r running=%r rot=%r" % (
        res.get("kompas_process_name"), res.get("kompas_process_name_source"),
        res.get("running_instances"), res.get("rot_kompas_entries")))
    verdicts["capabilities_after_launch"] = (
        "PASS" if res.get("kompas_process_name") == "kStudy"
        and res.get("running_instances") == 1 and res.get("rot_kompas_entries") == 1 else "FAIL")

    env, code = call(client, "kompas_connect", {"mode": "attach", "make_visible": False, **ops()}, 180)
    attached_pid = result(env).get("process_id")
    print("attach: pid=%s" % attached_pid)
    verdicts["attach"] = "PASS" if not code and attached_pid == pid else "FAIL"

    env, code = call(client, "kompas_connect", {
        "mode": "attach", "process_id": pid, "make_visible": False, **ops()}, 180)
    attached_pid = result(env).get("process_id")
    print("attach by pid: pid=%s" % attached_pid)
    verdicts["attach_by_pid"] = "PASS" if not code and attached_pid == pid else "FAIL"

    env, code = call(client, "kompas_create_document", {
        "application_id": app, "kind": "part", "name": "StudyCheck", **ops()})
    doc = doc_id(env)
    verdicts["create_document"] = "PASS" if not code and doc else "FAIL"

    env, code = call(client, "kompas_create_sketch", {
        "document_id": doc, "expected_revision": 1, "plane": {"base": "xy"}, **ops()})
    sketch = result(env).get("id")
    rev = (env or {}).get("revision_after") or 1
    verdicts["create_sketch"] = "PASS" if not code and sketch else "FAIL"

    env, code = call(client, "kompas_edit_sketch", {
        "sketch_ref": sketch, "expected_revision": rev, "mode": "replace",
        "entities": [{"kind": "rectangle", "start_mm": [0, 0], "width_mm": 100, "height_mm": 80}],
        **ops()})
    rev = (env or {}).get("revision_after") or rev
    verdicts["edit_sketch"] = "PASS" if not code else "FAIL"

    env, code = call(client, "kompas_finish_sketch", {
        "sketch_ref": sketch, "require_closed_profile": False, **ops()})
    rev = (env or {}).get("revision_after") or rev
    verdicts["finish_sketch"] = "PASS" if not code else "FAIL"

    env, code = call(client, "kompas_extrude", {
        "sketch_ref": sketch, "expected_revision": rev, "operation": "base",
        "depth_mm": 10, "direction": "positive", **ops()})
    verdicts["extrude"] = "PASS" if not code else "FAIL"

    env, code = call(client, "kompas_get_context", {"document_id": doc, "detail": "full"})
    ctx = result(env)
    verdicts["extrude_body"] = "PASS" if not code and ctx.get("body_count") == 1 else "FAIL"
    print("context: body_count=%r revision=%r" % (ctx.get("body_count"), ctx.get("revision")))

    target = os.path.join(OUT, "study-check-release-%s.m3d" % uuid.uuid4().hex[:8])
    env, code = call(client, "kompas_save_document", {
        "document_id": doc, "expected_revision": ctx.get("revision"),
        "target_path": target, **ops()})
    verdicts["save"] = "PASS" if not code and os.path.isfile(target) else "FAIL"
    print("saved:", target, os.path.isfile(target))

    call(client, "kompas_close_document", {"document_id": doc, "dirty_policy": "discard", **ops()})
    if app:
        env, code = call(client, "kompas_disconnect", {
            "application_id": app, "close_owned_application": True, **ops()}, 180)
        verdicts["disconnect_owned"] = "PASS" if not code else "FAIL"
finally:
    client.close()

# Journal directory on first run: a clean, absent directory must be created by ownership.
missing = os.path.join(OUT, "journal-release")
if os.path.isdir(missing):
    shutil.rmtree(missing)
cfg = json.load(open(local_config(ROOT), encoding="utf-8-sig"))
cfg["journal_path"] = os.path.join(missing, "nested", "operations.jsonl")
cfg["log_path"] = os.path.join(OUT, "journal-release-host.jsonl")
cfg["worker_log_path"] = os.path.join(OUT, "journal-release-worker.jsonl")
cfg_path = os.path.join(OUT, "journal-release-config.json")
with open(cfg_path, "w", encoding="utf-8") as fh:
    json.dump(cfg, fh, ensure_ascii=False, indent=2)
client = smoke.Client(HOST, cfg_path, ENV)
try:
    client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                               "clientInfo": {"name": "study-after", "version": "0"}}, timeout=90)
    client.notify("notifications/initialized")
    env, code = call(client, "kompas_acquire_session", {}, 180)
    verdicts["journal_directory"] = "PASS" if not code and os.path.isdir(missing) else "FAIL"
    print("journal dir created:", os.path.isdir(missing))
finally:
    client.close()

print("\n=== VERDICTS")
for key in sorted(verdicts):
    print("%-28s %s" % (key, verdicts[key]))
failed = sorted(key for key, value in verdicts.items() if value != "PASS")
print("FAILED: %s" % (", ".join(failed) if failed else "none"))
sys.exit(1 if failed else 0)
