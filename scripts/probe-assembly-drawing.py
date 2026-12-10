"""Проба сборочного чертежа: вид по ДОКУМЕНТУ .a3d (наряд KIT_ASM_DRAWING_0_19, пункт 1 карты).

Прибор, а не продукт. Поднимает Хост по stdio, собирает деталь и сборку из двух экземпляров,
сохраняет `.a3d`, строит по нему чертёж и печатает ВИДЫ, ПЕРЕЧИТАННЫЕ из документа: имя, проекцию,
масштаб, число объектов и файл-источник. Доказательство - `source_path` каждого ассоциативного вида,
а не возврат вызова.

Тот же прогон записывает, почему позиционное обозначение 3D снято: обозначение создаётся, но цель
ему документированными членами не приписывается. Этот замер - в `docs/decisions/roadmap.md#assembly-drawing`;
здесь он не повторяется, потому что инструмент обозначения в продукт не вошёл.

Usage:
  python scripts/probe-assembly-drawing.py --host <KompasMcp.Host.exe> [--out <файл.json>]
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
WORK = os.path.join(ROOT, "scratch", "assembly-drawing-probe")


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
        self.reads = set()
        threading.Thread(target=self._pump, daemon=True).start()
        self._next_id = 1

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
        if name not in self.reads:
            payload.setdefault("operation_id", str(uuid.uuid4()))
        result = self.call("tools/call", {"name": name, "arguments": payload}, timeout=timeout)
        envelope = result.get("structuredContent") or result
        message = str(((envelope or {}).get("error") or {}).get("message") or "")
        if "Неизвестное поле" in message and "operation_id" in payload:
            self.reads.add(name)
            payload.pop("operation_id", None)
            result = self.call("tools/call", {"name": name, "arguments": payload}, timeout=timeout)
            envelope = result.get("structuredContent") or result
        return envelope

    def close(self):
        try:
            self._proc.stdin.close()
        except Exception:  # noqa: BLE001
            pass
        try:
            self._proc.wait(timeout=30)
        except Exception:  # noqa: BLE001
            self._proc.kill()


def code_of(envelope):
    error = (envelope or {}).get("error")
    return error.get("code") if isinstance(error, dict) else None


def result_of(envelope):
    return (envelope or {}).get("result") or {}


def ref_id(value):
    if isinstance(value, dict):
        return value.get("id")
    return value


def rev_after(envelope, fallback):
    value = (envelope or {}).get("revision_after")
    return value if isinstance(value, int) and value > 0 else fallback


def build_part(session, app, path, stamp):
    """Плита 40 x 40 x 10 на диске."""
    envelope = session.tool("kompas_create_document", {"application_id": app, "kind": "part",
                                                       "name": "PRB-" + stamp})
    part = result_of(envelope).get("document_id") or envelope.get("document_id")
    if not part:
        return None, "no_document"
    rev = rev_after(envelope, 1)
    sketch_env = session.tool("kompas_create_sketch",
                              {"document_id": part, "expected_revision": rev,
                               "plane": {"base": "xy"}})
    rev = rev_after(sketch_env, rev)
    sketch = (ref_id(result_of(sketch_env).get("sketch_ref"))
              or ref_id(result_of(sketch_env).get("id")))
    edit = session.tool("kompas_edit_sketch",
                        {"sketch_ref": sketch, "expected_revision": rev, "mode": "append",
                         "entities": [{"kind": "rectangle", "start_mm": [0, 0],
                                       "width_mm": 40, "height_mm": 40}]})
    rev = rev_after(edit, rev)
    finish = session.tool("kompas_finish_sketch",
                          {"sketch_ref": sketch, "require_closed_profile": False})
    rev = rev_after(finish, rev)
    extrude = session.tool("kompas_extrude",
                           {"sketch_ref": sketch, "expected_revision": rev,
                            "operation": "base", "end_condition": "blind", "depth_mm": 10,
                            "direction": "positive"})
    rev = rev_after(extrude, rev)
    save = session.tool("kompas_save_document",
                        {"document_id": part, "expected_revision": rev, "target_path": path})
    ok = (not code_of(extrude)) and (not code_of(save)) and os.path.isfile(path)
    session.tool("kompas_close_document", {"document_id": part, "dirty_policy": "discard"})
    return (path if ok else None), (code_of(extrude) or code_of(save) or "ok")


def main():
    host = argument("--host")
    if not host:
        print("нужен --host <KompasMcp.Host.exe>")
        return 2
    out = argument("--out") or os.path.join(WORK, "probe.json")
    os.makedirs(WORK, exist_ok=True)
    config = isolate_config(DEFAULT_CONFIG, WORK)
    rows = []

    session = Session(host, config)
    try:
        session.call("initialize", {
            "protocolVersion": "2025-06-18", "capabilities": {},
            "clientInfo": {"name": "probe-assembly-drawing", "version": "0"}}, timeout=60)
        session.notify("notifications/initialized")
        connect = session.tool("kompas_connect", {"mode": "launch", "make_visible": False})
        app = connect.get("application_id")
        if not app:
            print("kompas_connect не дал application_id:", json.dumps(connect, ensure_ascii=False)[:400])
            return 2
        print("приложение:", app)

        part_path = os.path.join(WORK, "probe-plate.m3d")
        if os.path.exists(part_path):
            os.remove(part_path)
        part, part_code = build_part(session, app, part_path, "A")
        rows.append({"row": "part", "code": part_code, "path": part_path})
        print("деталь:", part_code, part_path)
        if not part:
            return 2

        assembly_env = session.tool("kompas_create_document",
                                    {"application_id": app, "kind": "assembly", "name": "PRB-ASM"})
        asm = result_of(assembly_env).get("document_id") or assembly_env.get("document_id")
        rev = rev_after(assembly_env, 1)
        if not asm:
            print("сборка не создана:", json.dumps(assembly_env, ensure_ascii=False)[:400])
            return 2

        for origin in ([0, 0, 0], [60, 0, 0]):
            inserted = session.tool("kompas_insert_component",
                                    {"document_id": asm, "expected_revision": rev,
                                     "source_path": part_path, "fixed": False,
                                     "transform": {"origin_mm": origin, "x_axis": [1, 0, 0],
                                                   "y_axis": [0, 1, 0]}}, timeout=300)
            rev = rev_after(inserted, rev)
            print("вставка", origin, "→", code_of(inserted) or "ok")
            rows.append({"row": "insert", "origin": origin, "code": code_of(inserted)})

        asm_path = os.path.join(WORK, "probe-asm.a3d")
        if os.path.exists(asm_path):
            os.remove(asm_path)
        save = session.tool("kompas_save_document",
                            {"document_id": asm, "expected_revision": rev, "target_path": asm_path})
        print("сборка сохранена:", code_of(save) or "ok", asm_path,
              os.path.getsize(asm_path) if os.path.exists(asm_path) else None)
        rows.append({"row": "asm_save", "code": code_of(save), "path": asm_path,
                     "bytes": os.path.getsize(asm_path) if os.path.exists(asm_path) else None})

        # ---- чертёж по сборке: вид из ДОКУМЕНТА .a3d ----
        drawing_env = session.tool("kompas_create_document",
                                   {"application_id": app, "kind": "drawing", "name": "PRB-DRW"})
        drw = result_of(drawing_env).get("document_id") or drawing_env.get("document_id")
        drw_rev = rev_after(drawing_env, 1)
        views_env = session.tool("kompas_create_drawing_views", {
            "document_id": drw, "expected_revision": drw_rev, "source_path": asm_path,
            "projections": ["front", "top", "isometric"], "x": 150.0, "y": 150.0}, timeout=300)
        drw_rev = rev_after(views_env, drw_rev)
        views = result_of(views_env).get("views") or []
        print("виды сборки:", code_of(views_env) or "ok", "создано",
              result_of(views_env).get("created_count"))
        for view in views:
            print("  %-18s источник=%s проекция=%s масштаб=%s объектов=%s" % (
                view.get("name"), view.get("source_path"), view.get("projection_name"),
                view.get("scale"), view.get("object_count")))
        rows.append({"row": "asm_views", "code": code_of(views_env),
                     "created": result_of(views_env).get("created_count"),
                     "views": [(v.get("name"), v.get("source_path"), v.get("projection_name"),
                                v.get("scale"), v.get("object_count")) for v in views]})

        shot = session.tool("kompas_export_image", {
            "document_id": drw, "expected_revision": drw_rev, "format": "png",
            "resolution": 150, "save_path": os.path.join(WORK, "probe-drawing.png"),
            "return_image_content": False})
        print("снимок:", code_of(shot) or "ok")
        rows.append({"row": "shot", "code": code_of(shot)})

        with open(out, "w", encoding="utf-8") as handle:
            json.dump({"host": host, "rows": rows}, handle, ensure_ascii=False, indent=2)
        print("отчёт:", out)
        return 0
    finally:
        session.close()


if __name__ == "__main__":
    sys.exit(main())
