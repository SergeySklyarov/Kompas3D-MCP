"""Живая проверка блока габарита: компонент, скрытый от габарита, назван.

Прибор, а не продукт: поднимает Хост по stdio, открывает ДВЕ сохранённые сборки Aurender и читает
`kompas_get_context` с `detail=full`.

- A7 - положительный контроль: крышка вставлена компонентом с `hidden = true`, габарит сборки по Y
  равен 0-85, и `gabarit.excluded_components` обязан назвать её с причиной `hidden`, ссылкой и числом
  тел, а `gabarit.warnings` - сказать, что материал лежит ЗА габаритом.
- A4 - отрицательный: та же деталь не скрыта, габарит 90 мм, списка исключённых нет и предупреждений о
  выходе за габарит нет.

Usage:
  python scripts/probe-gabarit-excluded.py --host <KompasMcp.Host.exe> [--a7 <A7.a3d>] [--a4 <A4.a3d>]
"""

import json
import os
import queue
import subprocess
import sys
import threading
import uuid

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from localconfig import isolate_config  # noqa: E402

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_CONFIG = os.path.join(ROOT, "config", "kompas-mcp.local.json")
WORK = os.path.join(ROOT, "scratch", "gabarit-excluded-probe")
DEFAULT_A7 = os.path.join(ROOT, "scratch", "aurender-repro", "models", "A7", "A-boards.a3d")
DEFAULT_A4 = os.path.join(ROOT, "scratch", "aurender-repro", "models", "A4", "A-boards.a3d")


def argument(name, default=None):
    if name in sys.argv:
        index = sys.argv.index(name)
        if index + 1 < len(sys.argv):
            return sys.argv[index + 1]
    return default


class Session:
    """Один Хост по stdio."""

    def __init__(self, host, config):
        self._proc = subprocess.Popen(
            [host, "--config", config],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", errors="replace",
            cwd=os.path.expanduser("~"), bufsize=1,
        )
        self._lines = queue.Queue()
        threading.Thread(target=self._pump, daemon=True).start()
        self._next_id = 1
        self._declares_operation_id = set()

    def _pump(self):
        try:
            for line in self._proc.stdout:
                self._lines.put(line)
        except Exception:  # noqa: BLE001
            pass
        finally:
            self._lines.put(None)

    def call(self, method, params=None, timeout=300):
        request_id = self._next_id
        self._next_id += 1
        payload = {"jsonrpc": "2.0", "id": request_id, "method": method}
        if params is not None:
            payload["params"] = params
        self._proc.stdin.write(json.dumps(payload) + "\n")
        self._proc.stdin.flush()
        while True:
            try:
                line = self._lines.get(timeout=timeout)
            except queue.Empty:
                raise RuntimeError("timeout waiting for %s" % method)
            if line is None:
                raise RuntimeError("stdout closed while waiting for %s" % method)
            try:
                message = json.loads(line)
            except json.JSONDecodeError:
                continue
            if message.get("id") == request_id:
                if "error" in message:
                    raise RuntimeError("%s: %s" % (method, message["error"]))
                return message.get("result")

    def notify(self, method):
        self._proc.stdin.write(json.dumps({"jsonrpc": "2.0", "method": method}) + "\n")
        self._proc.stdin.flush()

    def tool(self, name, arguments, timeout=300):
        payload = dict(arguments)
        if name in self._declares_operation_id:
            payload.setdefault("operation_id", str(uuid.uuid4()))
        result = self.call("tools/call", {"name": name, "arguments": payload}, timeout=timeout)
        return result.get("structuredContent") or result

    def load_tools(self):
        tools = self.call("tools/list", {}).get("tools") or []
        self._declares_operation_id = {
            t.get("name") for t in tools
            if "operation_id" in ((t.get("inputSchema") or {}).get("properties") or {})}

    def close(self):
        try:
            self._proc.stdin.close()
        except Exception:  # noqa: BLE001
            pass
        try:
            self._proc.wait(timeout=30)
        except Exception:  # noqa: BLE001
            self._proc.kill()


def code_of(env):
    error = (env or {}).get("error")
    return error.get("code") if isinstance(error, dict) else None


def result_of(env):
    return (env or {}).get("result") or {}


def read_gabarit(session, path, app):
    """Открыть сборку и прочитать контекст detail=full → (gabarit, отказ)."""
    env = session.tool("kompas_open_document", {
        "application_id": app, "path": path, "access": "read_only"})
    if code_of(env):
        return None, "open: %s" % (env.get("error") or {})
    document_id = env.get("document_id") or result_of(env).get("id")
    env = session.tool("kompas_get_context", {"document_id": document_id, "detail": "full"})
    if code_of(env):
        return None, "get_context: %s" % (env.get("error") or {})
    context = result_of(env)
    return {"document_id": document_id, "context": context,
            "gabarit": context.get("gabarit") or {}}, None


def y_extent(gabarit, block):
    box = gabarit.get(block) or {}
    minima, maxima = box.get("min_mm") or [], box.get("max_mm") or []
    if len(minima) < 3 or len(maxima) < 3:
        return None
    return [minima[1], maxima[1]]


def main():
    host = argument("--host")
    if not host:
        print("нужен --host <KompasMcp.Host.exe>")
        return 2
    a7_path = argument("--a7", DEFAULT_A7)
    a4_path = argument("--a4", DEFAULT_A4)
    for path in (a7_path, a4_path):
        if not os.path.exists(path):
            print("нет файла модели:", path)
            return 2

    os.makedirs(WORK, exist_ok=True)
    config = isolate_config(DEFAULT_CONFIG, WORK)
    rows = []
    session = Session(host, config)
    try:
        session.call("initialize", {
            "protocolVersion": "2025-06-18", "capabilities": {},
            "clientInfo": {"name": "probe-gabarit-excluded", "version": "0"}}, timeout=60)
        session.notify("notifications/initialized")
        session.load_tools()
        connect = session.tool("kompas_connect", {"mode": "launch", "make_visible": False})
        app = connect.get("application_id")
        if not app:
            print("kompas_connect не дал application_id:", json.dumps(connect, ensure_ascii=False)[:600])
            return 2

        for label, path, expected_max in (("A7", a7_path, 85.0), ("A4", a4_path, 90.0)):
            got, problem = read_gabarit(session, path, app)
            if problem:
                print("%s: ОТКАЗ %s" % (label, problem))
                rows.append({"case": label, "verdict": "FAIL", "reason": problem})
                continue

            gabarit = got["gabarit"]
            excluded = gabarit.get("excluded_components") or []
            warnings = gabarit.get("warnings") or []
            extent = y_extent(gabarit, "full")
            y_max = extent[1] if extent else None
            named = [row for row in excluded
                     if "крышк" in str(row.get("name") or "").lower()]
            print("%s: габарит full по Y = %s, исключённых %d, предупреждений %d"
                  % (label, extent, len(excluded), len(warnings)))
            for row in excluded:
                print("   исключён: %s | reason=%s | ref=%s | тел %s"
                      % (row.get("name"), row.get("reason"), row.get("component_ref"),
                         row.get("body_count")))
            for warning in warnings:
                print("   warning:", warning)

            if label == "A7":
                ok = (y_max is not None and abs(y_max - expected_max) < 0.01
                      and bool(named)
                      and named[0].get("reason") == "hidden"
                      and bool(named[0].get("component_ref"))
                      and any(str(w).startswith("excluded_components_outside_gabarit")
                              and "Y:" in str(w) for w in warnings))
                rows.append({"case": label, "verdict": "PASS" if ok else "FAIL",
                             "y_max": y_max, "excluded": excluded, "warnings": warnings})
            else:
                ok = (y_max is not None and abs(y_max - expected_max) < 0.01
                      and not excluded
                      and not any("outside_gabarit" in str(w) for w in warnings))
                rows.append({"case": label, "verdict": "PASS" if ok else "FAIL",
                             "y_max": y_max, "excluded": excluded, "warnings": warnings})
            print("   вердикт:", rows[-1]["verdict"])
            session.tool("kompas_close_document",
                         {"document_id": got["document_id"], "dirty_policy": "discard"})

        out = os.path.join(WORK, "gabarit-excluded.json")
        with open(out, "w", encoding="utf-8") as handle:
            json.dump(rows, handle, ensure_ascii=False, indent=2)
        print("отчёт:", out)
        return 0 if all(row["verdict"] == "PASS" for row in rows) else 1
    finally:
        session.close()


if __name__ == "__main__":
    sys.exit(main())
