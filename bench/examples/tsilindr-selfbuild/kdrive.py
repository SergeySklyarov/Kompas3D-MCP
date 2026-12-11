"""Minimal MCP driver over the bench instrument: one Host, every call logged like an agent run.

The log row format is the one `scripts/bench-run.py` writes from a dsh transcript (calls.jsonl), so
`scripts/bench-audit.py` reads it unchanged. This driver is the scripted client of the sample run
`bench/examples/korpus-selfbuild/`: the headless agent is replaced by a script, while the Host,
its config and the journal stay the same as in a measured run.

Usage: imported by the other scripts of this directory; not a command-line tool.
"""
import datetime
import importlib.util
import json
import os
import sys
import time
import uuid

# INVARIANT: every path resolves from the checkout, so the sample runs from any copy of the tree.
ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))


def load_bench():
    spec = importlib.util.spec_from_file_location("bench_run", os.path.join(ROOT, "scripts", "bench-run.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def now_iso():
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%fZ")


class Refused(Exception):
    def __init__(self, tool, env):
        self.tool, self.env = tool, env
        err = (env or {}).get("error") or {}
        super().__init__("%s refused: %s %s" % (tool, err.get("code"), (err.get("message") or "")[:600]))


class Driver:
    def __init__(self, run_dir, host_dir):
        self.bench = load_bench()
        self.run_dir = run_dir
        os.makedirs(run_dir, exist_ok=True)
        self.config = os.path.join(run_dir, "kompas-mcp.json")
        self.bench.write_config(run_dir, self.config)
        os.environ["TMP"] = os.environ["TEMP"] = os.path.join(run_dir, "tmp")
        os.makedirs(os.environ["TMP"], exist_ok=True)
        self.client = self.bench.smoke_client(host_dir, self.config)
        self.client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                        "clientInfo": {"name": "selfbuild", "version": "1"}})
        self.client.notify("notifications/initialized")
        self.log_path = os.path.join(run_dir, "calls.jsonl")
        self.seq = 0
        self.rev = None
        self.doc = None
        self.app = None
        self.trace = []

    def close(self):
        try:
            self.client.close()
        except Exception:
            pass

    def needs(self, tool, field):
        try:
            schema = self.client.input_schema_of(tool)
        except Exception:
            schema = None
        if not schema:
            return True
        return field in (schema.get("properties") or {})

    def call(self, tool, ok_codes=(), **args):
        args = {k: v for k, v in args.items() if v is not None}
        if self.client.declares_operation_id(tool):
            args.setdefault("operation_id", str(uuid.uuid4()))
        if self.doc and "document_id" not in args and self._declares(tool, "document_id"):
            args["document_id"] = self.doc
        if self.rev is not None and "expected_revision" not in args and self._declares(tool, "expected_revision"):
            args["expected_revision"] = self.rev
        started = now_iso()
        t0 = time.monotonic()
        is_error, env, raw = self.client.tool(tool, args, timeout=600)
        ms = int((time.monotonic() - t0) * 1000)
        text = "".join(part.get("text", "") for part in (raw or {}).get("content") or [] if part.get("type") == "text")
        self.seq += 1
        row = {"tool": tool, "started_utc": started, "duration_ms": ms, "arguments": args,
               "is_error": bool(is_error), "text": text, "text_chars": len(text), "structured": env, "seq": self.seq}
        with open(self.log_path, "a", encoding="utf-8", newline="\n") as handle:
            handle.write(json.dumps(row, ensure_ascii=False) + "\n")
        env = env or {}
        if env.get("revision_after") is not None:
            self.rev = env["revision_after"]
        code = (env.get("error") or {}).get("code")
        level = (env.get("verification") or {}).get("level")
        result = env.get("result")
        if isinstance(result, dict):
            warn = env.get("warnings") or result.get("warnings")
        else:
            warn = env.get("warnings")
        line = "#%d %s %s %dms rev=%s %s" % (self.seq, tool, code or env.get("status"), ms, self.rev, level)
        print(line, flush=True)
        if warn:
            print("   warnings:", json.dumps(warn, ensure_ascii=False)[:600], flush=True)
        if code and code not in ok_codes:
            raise Refused(tool, env)
        return env.get("result") if not code else env

    def _declares(self, tool, field):
        path = os.path.join(ROOT, "schemas", tool + ".json")
        if not os.path.isfile(path):
            return False
        with open(path, encoding="utf-8") as handle:
            schema = json.load(handle)
        return field in (schema.get("properties") or {})
