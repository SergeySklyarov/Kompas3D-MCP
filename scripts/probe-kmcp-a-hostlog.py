"""Проба KMCP-01: может ли ВТОРОЙ Host писать в общий журнал `host.jsonl`.

Зачем отдельным прибором. Наряд `CLIENT_BUGS_KMCP_A` (пункт 5) требует не пересказать наблюдение
заказчика, а измерить: два Host на одной конфигурации, второй в `kompas_health.config_warnings`
сообщает, что журнал занят другим процессом. Проба поднимает ДВА настоящих Host по stdio на одной
конфигурации и читает `config_warnings` у каждого.

Гипотеза, которая проверяется: журнал открывается с `FileShare.ReadWrite`, поэтому сам по себе он
второму писателю не мешает; отказ даёт УСЕЧЕНИЕ при 16 МБ (`File.Delete` открытого файла без
`FileShare.Delete`). Поэтому прогонов два: с малым журналом и с журналом больше 16 МБ.

Usage:
  python scripts/probe-kmcp-a-hostlog.py --host <KompasMcp.Host.exe> [--out <файл.json>]
"""

import json
import os
import queue
import subprocess
import sys
import threading

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from localconfig import isolate_config  # noqa: E402

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_CONFIG = os.path.join(ROOT, "config", "kompas-mcp.local.json")
BIG = 17 * 1024 * 1024


def argument(name, default=None):
    if name in sys.argv:
        index = sys.argv.index(name)
        if index + 1 < len(sys.argv):
            return sys.argv[index + 1]
    return default


class Host:
    """Один Host по stdio: инициализация, вызов инструмента, закрытие."""

    def __init__(self, exe, config):
        self.proc = subprocess.Popen(
            [exe, "--config", config],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", errors="replace",
            cwd=os.path.expanduser("~"), bufsize=1,
        )
        self._lines = queue.Queue()
        threading.Thread(target=self._pump, daemon=True).start()
        self._next_id = 1

    def _pump(self):
        try:
            for line in self.proc.stdout:
                self._lines.put(line)
        except Exception:  # noqa: BLE001
            pass
        finally:
            self._lines.put(None)

    def call(self, method, params=None, timeout=120):
        request_id = self._next_id
        self._next_id += 1
        payload = {"jsonrpc": "2.0", "id": request_id, "method": method}
        if params is not None:
            payload["params"] = params
        self.proc.stdin.write(json.dumps(payload) + "\n")
        self.proc.stdin.flush()
        while True:
            line = self._lines.get(timeout=timeout)
            if line is None:
                raise RuntimeError("stdout closed: " + method)
            try:
                message = json.loads(line)
            except json.JSONDecodeError:
                continue
            if message.get("id") == request_id:
                if "error" in message:
                    raise RuntimeError(f"{method}: {message['error']}")
                return message.get("result")

    def tool(self, name, args):
        result = self.call("tools/call", {"name": name, "arguments": args})
        envelope = result.get("structuredContent")
        if envelope:
            return envelope
        text = next((block.get("text") for block in (result.get("content") or [])
                     if block.get("type") == "text"), None)
        return json.loads(text) if text else result

    def initialize(self):
        self.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                 "clientInfo": {"name": "probe-hostlog", "version": "1"}})
        self.proc.stdin.write(json.dumps({"jsonrpc": "2.0", "method": "notifications/initialized"}) + "\n")
        self.proc.stdin.flush()

    def health(self):
        """Предупреждения конфигурации лежат в РЕЗУЛЬТАТЕ конверта, а не в его корне."""
        envelope = self.tool("kompas_health", {"detail": "minimal"})
        return (envelope or {}).get("result") or envelope

    def close(self):
        try:
            self.proc.stdin.close()
        except Exception:  # noqa: BLE001
            pass
        try:
            self.proc.wait(timeout=30)
        except Exception:  # noqa: BLE001
            self.proc.kill()


def run_case(exe, work, label, fill_bytes):
    os.makedirs(work, exist_ok=True)
    config_dir = os.path.join(work, "config")
    os.makedirs(config_dir, exist_ok=True)
    config = isolate_config(DEFAULT_CONFIG, config_dir)
    with open(config, encoding="utf-8") as handle:
        settings = json.load(handle)
    log_path = settings["log_path"]
    os.makedirs(os.path.dirname(log_path), exist_ok=True)
    with open(log_path, "wb") as handle:
        if fill_bytes:
            handle.write(b'{"pad":"' + b"x" * fill_bytes + b'"}\n')
        else:
            handle.write(b"")
    size_before = os.path.getsize(log_path)

    first = Host(exe, config)
    second = Host(exe, config)
    result = {"case": label, "log_path": log_path, "size_before_bytes": size_before}
    try:
        first.initialize()
        result["first"] = {"config_warnings": first.health().get("config_warnings")}
        second.initialize()
        result["second"] = {"config_warnings": second.health().get("config_warnings")}
        result["second"]["session_status"] = second.tool(
            "kompas_session_status", {}) .get("result")
        result["second"]["session_status_code"] = (second.tool(
            "kompas_session_status", {}).get("error") or {}).get("code")
        result["second"]["health_after"] = second.health().get("config_warnings")
    finally:
        second.close()
        first.close()
    result["size_after_bytes"] = os.path.getsize(log_path) if os.path.exists(log_path) else None
    # Каждый Host пишет свою строку "host starting": две такие строки и два разных pid доказывают,
    # что в общий файл писали ОБА, а не только первый.
    with open(log_path, "rb") as handle:
        lines = [line for line in handle.read().split(b"\n") if line]
    starting = [line for line in lines if b'"message":"host starting"' in line]
    pids = set()
    for line in starting:
        try:
            pids.add(json.loads(line.decode("utf-8", "replace")).get("host_pid"))
        except json.JSONDecodeError:
            pass
    result["log_lines"] = len(lines)
    result["host_starting_lines"] = len(starting)
    result["host_starting_pids"] = sorted(pid for pid in pids if pid)
    result["both_hosts_wrote"] = len(pids - {None}) >= 2
    result["first_pid"] = first.proc.pid
    result["second_pid"] = second.proc.pid
    return result


def main():
    exe = os.path.abspath(argument("--host", os.path.join(
        ROOT, "src", "KompasMcp.Host", "bin", "x64", "Debug", "net10.0-windows",
        "KompasMcp.Host.exe")))
    out_path = os.path.abspath(argument("--out", os.path.join(ROOT, "scratch", "kmcp-a",
                                                              "probe-hostlog.json")))
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    out = {"host": exe, "cases": []}
    try:
        out["cases"].append(run_case(exe, os.path.join(ROOT, "scratch", "kmcp-a", "hostlog-small"),
                                     "small_log", 0))
        out["cases"].append(run_case(exe, os.path.join(ROOT, "scratch", "kmcp-a", "hostlog-big"),
                                     "over_16mb", BIG))
    finally:
        with open(out_path, "w", encoding="utf-8") as handle:
            json.dump(out, handle, ensure_ascii=False, indent=1)
        print(json.dumps({"out": out_path}, ensure_ascii=False))


if __name__ == "__main__":
    main()
