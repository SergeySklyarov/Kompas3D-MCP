"""Connection check on the active stand version with the Release build.

Usage: python scripts/stand-connect-check-release.py [KOMPAS|kStudy] [--host <exe>]
Default host is the Release tree build; pass --host to check a delivery build.
"""
import argparse
import importlib.util
import json
import os
import sys
import uuid

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(ROOT, "scripts")
sys.path.insert(0, SCRIPT)
from localconfig import local_config, isolate_config

spec = importlib.util.spec_from_file_location("smoke", os.path.join(SCRIPT, "mcp-smoke.py"))
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)

DEFAULT_HOST = os.path.join(ROOT, "src", "KompasMcp.Host", "bin", "x64", "Release",
                            "net10.0-windows", "KompasMcp.Host.exe")
parser = argparse.ArgumentParser()
parser.add_argument("expected", nargs="?", default="KOMPAS")
parser.add_argument("--host", default=DEFAULT_HOST)
args = parser.parse_args()
expected = args.expected
OUT = os.path.join(ROOT, "scratch", "study-repro")
os.makedirs(OUT, exist_ok=True)
HOST = os.path.abspath(args.host)
ENV = {"KOMPAS_MCP_UPDATE_CHECK": "0"}


def ops():
    return {"operation_id": str(uuid.uuid4())}


def show(label, env):
    res = (env or {}).get("result") or {}
    err = (env or {}).get("error") or {}
    print("\n=== %s: status=%r code=%r" % (label, (env or {}).get("status"), err.get("code")))
    if err:
        print("details:", json.dumps(err.get("details"), ensure_ascii=False))
    for key in ("application_id", "process_id", "ownership"):
        if res.get(key) is not None:
            print("%s=%r" % (key, res.get(key)))
    for key in ("kompas_process_name", "kompas_process_name_source", "running_instances",
                "rot_kompas_entries", "local_server"):
        if key in res:
            print("%s=%r" % (key, res.get(key)))
    return res


config = isolate_config(local_config(ROOT), OUT, prefix="connect-release-" + expected.lower())
client = smoke.Client(HOST, config, ENV)
verdicts = {}
try:
    client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                               "clientInfo": {"name": "connect-check", "version": "0"}}, timeout=90)
    client.notify("notifications/initialized")
    e, env, _ = client.tool("kompas_acquire_session", {}, timeout=180)
    e, env, _ = client.tool("kompas_capabilities", {}, timeout=120)
    res = show("capabilities before launch", env)
    verdicts["name"] = "PASS" if res.get("kompas_process_name") == expected else "FAIL"
    verdicts["running_before"] = "PASS" if res.get("running_instances") == 0 else "FAIL"

    e, env, _ = client.tool("kompas_connect", {"mode": "attach", "make_visible": False, **ops()}, timeout=180)
    res = show("attach with no instance", env)
    details = ((env or {}).get("error") or {}).get("details") or {}
    verdicts["attach_refusal"] = (
        "PASS" if ((env or {}).get("error") or {}).get("code") == "APPLICATION_DISCONNECTED"
        and details.get("kompas_process_name") == expected
        and details.get("kompas_process_name_source") else "FAIL")

    e, env, _ = client.tool("kompas_connect", {"mode": "launch", "make_visible": False, **ops()}, timeout=300)
    res = show("launch", env)
    app = (env or {}).get("application_id") or res.get("application_id")
    pid = res.get("process_id")
    verdicts["launch"] = "PASS" if app else "FAIL"

    e, env, _ = client.tool("kompas_capabilities", {}, timeout=120)
    res = show("capabilities after launch", env)
    verdicts["running_after"] = "PASS" if res.get("running_instances") == 1 else "FAIL"
    verdicts["rot_after"] = "PASS" if res.get("rot_kompas_entries") == 1 else "FAIL"

    e, env, _ = client.tool("kompas_connect", {"mode": "attach", "make_visible": False, **ops()}, timeout=180)
    show("attach", env)
    verdicts["attach"] = "PASS" if (env or {}).get("status") == "succeeded" else "FAIL"

    e, env, _ = client.tool("kompas_connect", {
        "mode": "attach", "process_id": pid, "make_visible": False, **ops()}, timeout=180)
    show("attach by pid", env)
    verdicts["attach_by_pid"] = "PASS" if (env or {}).get("status") == "succeeded" else "FAIL"

    if app:
        client.tool("kompas_disconnect", {
            "application_id": app, "close_owned_application": True, **ops()}, timeout=180)
finally:
    client.close()

print("\n=== VERDICTS (%s)" % expected)
for key in sorted(verdicts):
    print("%-20s %s" % (key, verdicts[key]))
failed = sorted(key for key, value in verdicts.items() if value != "PASS")
print("FAILED: %s" % (", ".join(failed) if failed else "none"))
sys.exit(1 if failed else 0)
