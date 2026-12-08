"""Живая проба долга 125: вставка и перечень обязаны вернуть ОДНУ ссылку на экземпляр.

Прибор, а не продукт: поднимает Хост по stdio, строит деталь-источник, вставляет её в сборку ДВА РАЗА,
затем дважды читает структуру. Тождество COM-объекта здесь не измеряется - его измеряет проба .NET
(scripts/probes/component-ref-identity/); эта проба отвечает на вопрос протокола: сколько ЖИВЫХ ссылок
клиент получает на один экземпляр и на одной ли ревизии они выданы.

- R1 «ссылка вставки равна ссылке перечня»: `component_ref` второй вставки против строки перечня того
  же экземпляра.
- R2 «перечень не выдаёт вторую ссылку»: два подряд перечня на неизменной ревизии дают те же строки.
- R3 «обе ссылки живые на одной ревизии»: обе ссылки принимаются `kompas_get_component_properties`
  без STALE_REFERENCE, ревизия контекста между вызовами не меняется.

Usage:
  python scripts/probe-component-ref-identity.py --host <KompasMcp.Host.exe> [--out <json>]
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
WORK = os.path.join(ROOT, "scratch", "component-ref-identity")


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
        self._published = set()
        self._registry = set()
        self._declares_operation_id = set()
        self._describe = {}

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
        if self.declares_operation_id(name):
            payload.setdefault("operation_id", str(uuid.uuid4()))
        # The catalog publishes only a few tools; every other operation is reached through
        # `kompas_run` with the operation id as a field. A probe that called the id as a tool name
        # would report a product refusal for its own mistake.
        if name in self._published or name not in self._registry:
            wire_name, wire_payload = name, payload
        else:
            wire_name, wire_payload = "kompas_run", {"id": name, "args": payload}
        result = self.call("tools/call", {"name": wire_name, "arguments": wire_payload},
                           timeout=timeout)
        return result.get("structuredContent") or result

    def declares_operation_id(self, name):
        """Принимает ли операция `operation_id`: у опубликованного инструмента — из его схемы, у
        операции реестра — из `kompas_describe_operation` (схема на проводе та же)."""
        if name in self._published:
            return name in self._declares_operation_id
        if name not in self._describe:
            described = self.call("tools/call", {
                "name": "kompas_describe_operation", "arguments": {"id": name}}, timeout=120)
            envelope = described.get("structuredContent") or {}
            self._describe[name] = (envelope.get("result") or {}).get("schema") or {}
        properties = (self._describe[name] or {}).get("properties") or {}
        return "operation_id" in properties

    def load_tools(self):
        tools = self.call("tools/list", {}).get("tools") or []
        self._published = {t.get("name") for t in tools}
        self._declares_operation_id = {
            t.get("name") for t in tools
            if "operation_id" in ((t.get("inputSchema") or {}).get("properties") or {})}
        catalog = self.tool("kompas_capabilities", {})
        self._registry = set(catalog.get("operations") or catalog.get("registry") or [])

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


def message_of(env):
    error = (env or {}).get("error")
    return error.get("message") if isinstance(error, dict) else None


def result_of(env):
    return (env or {}).get("result") or {}


def ref_id(value):
    """Ссылка компонента приходит строкой из перечня и объектом из вставки."""
    if isinstance(value, dict):
        return value.get("id")
    return value


def build_source_part(session, app, directory):
    """Деталь-источник: эскиз-прямоугольник, выдавливание, сохранение. Возвращает (путь, ошибка)."""
    def revision_of(document):
        env = session.tool("kompas_get_context",
                           {"document_id": document, "detail": "minimal"})
        return result_of(env).get("revision") or 1

    env = session.tool("kompas_create_document",
                       {"application_id": app, "kind": "part", "name": "REF-src"})
    document = env.get("document_id") or result_of(env).get("document_id")
    if not document:
        return None, "create_document: %s" % code_of(env)
    env = session.tool("kompas_create_sketch", {
        "document_id": document, "expected_revision": revision_of(document),
        "plane": {"base": "xy", "offset_mm": 0}, "name": "src-sketch"})
    sketch = result_of(env).get("id")
    if not sketch:
        return None, "create_sketch: %s %s" % (code_of(env), message_of(env))
    session.tool("kompas_edit_sketch", {
        "sketch_ref": sketch, "expected_revision": revision_of(document), "mode": "append",
        "entities": [{"kind": "rectangle", "start_mm": [-50, -40], "width_mm": 100, "height_mm": 80}]})
    session.tool("kompas_finish_sketch", {"sketch_ref": sketch, "require_closed_profile": False})
    env = session.tool("kompas_extrude", {
        "sketch_ref": sketch, "expected_revision": revision_of(document), "operation": "base",
        "depth_mm": 10, "direction": "positive"})
    if code_of(env):
        return None, "extrude: %s %s" % (code_of(env), message_of(env))
    path = os.path.join(directory, "ref-source.m3d")
    if os.path.exists(path):
        os.remove(path)
    env = session.tool("kompas_save_document", {
        "document_id": document, "expected_revision": revision_of(document), "target_path": path})
    saved = (not code_of(env)) and os.path.isfile(path)
    session.tool("kompas_close_document", {"document_id": document, "dirty_policy": "discard"})
    return (path, None) if saved else (None, "save_document: %s" % code_of(env))


def main():
    host = argument("--host")
    if not host:
        print("нужен --host <KompasMcp.Host.exe>")
        return 2
    out_path = argument("--out", os.path.join(WORK, "host-probe.json"))
    os.makedirs(WORK, exist_ok=True)
    config = isolate_config(DEFAULT_CONFIG, WORK)

    rows = []
    session = Session(host, config)
    try:
        session.call("initialize", {
            "protocolVersion": "2025-06-18", "capabilities": {},
            "clientInfo": {"name": "probe-component-ref-identity", "version": "0"}}, timeout=60)
        session.notify("notifications/initialized")
        session.load_tools()
        connect = session.tool("kompas_connect", {"mode": "launch", "make_visible": False})
        app = connect.get("application_id")
        if not app:
            print("kompas_connect не дал application_id:",
                  json.dumps(connect, ensure_ascii=False)[:600])
            return 2

        source, problem = build_source_part(session, app, WORK)
        rows.append({"case": "R0.source", "verdict": "PASS" if source else "FAIL",
                     "observed": source or problem})

        env = session.tool("kompas_create_document",
                           {"application_id": app, "kind": "assembly", "name": "REF-asm"})
        assembly = env.get("document_id") or result_of(env).get("document_id")
        if not assembly:
            print("create_document(assembly):", code_of(env))
            return 2

        def revision():
            env = session.tool("kompas_get_context",
                               {"document_id": assembly, "detail": "minimal"})
            return result_of(env).get("revision")

        insert_refs = []
        revision_before = None
        for index in (1, 2):
            env = session.tool("kompas_insert_component", {
                "document_id": assembly, "expected_revision": revision(),
                "source_path": source, "fixed": False})
            insert_refs.append(ref_id(result_of(env).get("component_ref")))
            rows.append({"case": "R0.insert.%d" % index,
                         "verdict": "PASS" if not code_of(env) and insert_refs[-1] else "FAIL",
                         "observed": "ref=%s error=%s %s" % (insert_refs[-1], code_of(env),
                                                             message_of(env) or "")})

        revision_before = revision()
        env = session.tool("kompas_list_components", {"document_id": assembly})
        first = result_of(env).get("components") or []
        first_refs = [ref_id(row.get("component_ref")) for row in first]
        env = session.tool("kompas_list_components", {"document_id": assembly})
        second = result_of(env).get("components") or []
        second_refs = [ref_id(row.get("component_ref")) for row in second]
        revision_after = revision()

        print("вставка дала ссылки:", insert_refs)
        print("перечень #1:", first_refs)
        print("перечень #2:", second_refs)
        print("ревизия:", revision_before, "->", revision_after)

        rows.append({"case": "R1.insert_equals_list", "verdict":
                     "PASS" if (len(insert_refs) == 2 and len(first_refs) == 2
                                and insert_refs == first_refs) else "FAIL",
                     "observed": "вставка %s, перечень %s" % (insert_refs, first_refs)})
        rows.append({"case": "R2.list_is_stable", "verdict":
                     "PASS" if (first_refs and first_refs == second_refs) else "FAIL",
                     "observed": "перечень #1 %s, перечень #2 %s" % (first_refs, second_refs)})
        rows.append({"case": "R2.list_is_distinct", "verdict":
                     "PASS" if (len(first_refs) == 2 and len(set(first_refs)) == 2) else "FAIL",
                     "observed": "две строки, различных ссылок %d" % len(set(first_refs))})

        # R3: обе ссылки ЖИВЫЕ на одной ревизии. Отказ STALE_REFERENCE означал бы, что «вторая ссылка»
        # на самом деле не живёт, и тогда довод «ссылки равнозначны» был бы неправдой.
        live = {}
        for label, ref in [("insert[0]", insert_refs[0] if insert_refs else None),
                           ("insert[1]", insert_refs[1] if len(insert_refs) > 1 else None),
                           ("list[0]", first_refs[0] if first_refs else None),
                           ("list[1]", first_refs[1] if len(first_refs) > 1 else None)]:
            if not ref:
                live[label] = "нет ссылки"
                continue
            env = session.tool("kompas_get_component_properties",
                               {"document_id": assembly, "component_ref": ref})
            live[label] = "PASS" if not code_of(env) else "%s %s" % (code_of(env), message_of(env))
        rows.append({"case": "R3.both_live", "verdict":
                     "PASS" if all(value == "PASS" for value in live.values()) else "FAIL",
                     "observed": json.dumps(live, ensure_ascii=False)})
        rows.append({"case": "R3.same_revision", "verdict":
                     "PASS" if revision_before == revision_after else "FAIL",
                     "observed": "%s -> %s" % (revision_before, revision_after)})

        session.tool("kompas_close_document", {"document_id": assembly, "dirty_policy": "discard"})
        session.tool("kompas_disconnect", {"application_id": app, "close_owned_application": True})

        with open(out_path, "w", encoding="utf-8") as handle:
            json.dump({"probe": "component-ref-identity-host", "rows": rows}, handle,
                      ensure_ascii=False, indent=2)
        print()
        for row in rows:
            print("%-22s %-5s %s" % (row["case"], row["verdict"], row["observed"]))
        print("отчёт:", out_path)
        return 0 if all(row["verdict"] == "PASS" for row in rows) else 1
    finally:
        session.close()


if __name__ == "__main__":
    sys.exit(main())
