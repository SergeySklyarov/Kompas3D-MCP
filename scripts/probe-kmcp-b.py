"""Проба дефектов заказчика KMCP-B (отчёт 29.11.2026): поля STL против вида файла, актуализация
состояния эскиза и счётчик операций на сверку в `kompas_session_status`.

Зачем отдельным прибором. Наряд `CLIENT_BUGS_KMCP_B` требует не пересказать наблюдения заказчика, а
ИЗМЕРИТЬ их на `HEAD` и на копиях его моделей: называют ли поля ответа `kompas_export_stl` то, чем
являются (настройка прочитана обратно vs вид файла), меняется ли `kompas_get_sketch_status` от
предварительного чтения ограничений и что его актуализирует, и что попадает в счётчик
`operations_needing_reconciliation`.

Границы. Модели заказчика НЕ правятся: работа идёт с копиями в `--work`. Проба не судит продукт -
она называет ответы и пишет их в JSON.

Usage:
  python scripts/probe-kmcp-b.py --host <KompasMcp.Host.exe> --models <каталог models> \
      --item stl|sketch|session|all [--out <файл.json>] [--work <каталог>]
"""

import json
import os
import queue
import shutil
import subprocess
import sys
import threading
import time
import uuid

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from localconfig import isolate_config, local_config  # noqa: E402

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def argument(name, default=None):
    if name in sys.argv:
        index = sys.argv.index(name)
        if index + 1 < len(sys.argv):
            return sys.argv[index + 1]
    return default


class Session:
    """Один Host по stdio. Читатель ровно один."""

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

    def _pump(self):
        try:
            for line in self._proc.stdout:
                self._lines.put(line)
        except Exception:  # noqa: BLE001
            pass
        finally:
            self._lines.put(None)

    def _send(self, payload):
        self._proc.stdin.write(json.dumps(payload) + "\n")
        self._proc.stdin.flush()

    def call(self, method, params=None, timeout=600):
        request_id = self._next_id
        self._next_id += 1
        payload = {"jsonrpc": "2.0", "id": request_id, "method": method}
        if params is not None:
            payload["params"] = params
        self._send(payload)
        while True:
            try:
                line = self._lines.get(timeout=timeout)
            except queue.Empty:
                raise RuntimeError(f"timeout waiting for {method}")
            if line is None:
                raise RuntimeError(f"stdout closed while waiting for {method}")
            try:
                message = json.loads(line)
            except json.JSONDecodeError:
                continue
            if message.get("id") == request_id:
                if "error" in message:
                    raise RuntimeError(f"{method}: {message['error']}")
                return message.get("result")

    def notify(self, method):
        self._send({"jsonrpc": "2.0", "method": method})

    def tool(self, name, args, timeout=600):
        result = self.call("tools/call", {"name": name, "arguments": args}, timeout=timeout)
        envelope = result.get("structuredContent")
        if envelope:
            return envelope
        text = next((block.get("text") for block in (result.get("content") or [])
                     if block.get("type") == "text"), None)
        if text:
            try:
                return json.loads(text)
            except json.JSONDecodeError:
                return {"text": text}
        return result

    def mutate(self, name, args, timeout=600):
        payload = dict(args)
        payload.setdefault("operation_id", str(uuid.uuid4()))
        return self.tool(name, payload, timeout=timeout)

    def close(self):
        try:
            self._proc.stdin.close()
        except Exception:  # noqa: BLE001
            pass
        try:
            self._proc.wait(timeout=30)
        except Exception:  # noqa: BLE001
            self._proc.kill()


def body(envelope):
    return (envelope or {}).get("result") or {}


def code_of(envelope):
    error = (envelope or {}).get("error") or {}
    return error.get("code") if isinstance(error, dict) else None


def message_of(envelope):
    error = (envelope or {}).get("error") or {}
    return error.get("message") if isinstance(error, dict) else None


def details_of(envelope):
    error = (envelope or {}).get("error") or {}
    return (error.get("details") or {}) if isinstance(error, dict) else {}


def status_of(envelope):
    return (envelope or {}).get("status")


def context_row(session, document_id):
    row = body(session.tool("kompas_get_context", {"document_id": document_id, "detail": "minimal"}))
    return {key: row.get(key) for key in ("revision", "dirty", "fingerprint", "feature_count",
                                          "body_count")}


def sketch_rows(session, document_id):
    listing = body(session.tool("kompas_list_sketches", {"document_id": document_id}))
    return listing.get("rows") or []


def state_of(session, sketch_ref):
    envelope = session.tool("kompas_get_sketch_status", {"sketch_ref": sketch_ref})
    result = body(envelope)
    return {
        "status": status_of(envelope),
        "code": code_of(envelope),
        "raw_state": result.get("raw_state"),
        "state_name": result.get("native_state_name"),
        "definition_status": result.get("definition_status"),
        "limitations": result.get("limitations"),
        "diagnostics": result.get("diagnostics"),
    }


def states_all(session, document_id):
    rows = []
    for row in sketch_rows(session, document_id):
        entry = {"name": row.get("name"), "index": row.get("index")}
        entry.update(state_of(session, row.get("sketch_ref")))
        rows.append(entry)
    return rows


# ---- KMCP-06: поля ответа STL против вида файла ---------------------------------------------

def item_stl(session, models, work, out):
    source = os.path.join(models, "02-bearing-before-undercut.m3d")
    copy = os.path.join(work, "stl-source.m3d")
    shutil.copy2(source, copy)
    opened = session.mutate("kompas_open_document",
                            {"application_id": out["_app"], "path": copy, "access": "edit"})
    document_id = (opened or {}).get("document_id")
    out["stl"] = {"open": {"code": code_of(opened), "message": message_of(opened),
                           "document_id": document_id}}
    if not document_id:
        return

    try:
        revision = body(session.tool("kompas_get_context", {
            "document_id": document_id, "detail": "minimal"})).get("revision")
        for tag, binary in (("binary", True), ("text", False)):
            target = os.path.join(work, "stl-export-%s.stl" % tag)
            if os.path.exists(target):
                os.remove(target)
            envelope = session.mutate("kompas_export_stl", {
                "document_id": document_id, "expected_revision": revision,
                "target_path": target, "binary": binary,
                "max_edge_length_mm": 0.1, "normal_angle_deg": 3.0})
            result = body(envelope)
            out["stl"][tag] = {
                "status": status_of(envelope),
                "code": code_of(envelope),
                "message": message_of(envelope),
                "bytes_on_disk": os.path.getsize(target) if os.path.exists(target) else None,
                "binary_requested": result.get("binary_requested"),
                "file_kind_detected": result.get("file_kind_detected"),
                "format_binary_written": result.get("format_binary_written"),
                "format_binary_setting_read_back": result.get("format_binary_setting_read_back"),
                "triangle_count": result.get("triangle_count"),
                "triangle_count_source": result.get("triangle_count_source"),
                "warnings": (envelope or {}).get("warnings"),
                "checks": (result.get("verification") or {}).get("checks"),
                "unverified_aspects": result.get("unverified_aspects"),
            }
            # Вид файла по ПЕРВЫМ БАЙТАМ, независимо от ответа: "solid" - текстовый STL.
            if os.path.exists(target) and result:
                with open(target, "rb") as handle:
                    out["stl"][tag]["first_bytes"] = handle.read(5).decode("latin-1")
        out["stl"]["revision_after"] = body(session.tool("kompas_get_context", {
            "document_id": document_id, "detail": "minimal"})).get("revision")
    finally:
        session.mutate("kompas_close_document",
                       {"document_id": document_id, "dirty_policy": "discard"})


# ---- KMCP-03: состояние эскиза и что его актуализирует -------------------------------------

def sketch_pass(session, models, work, out, model_name, tag):
    copy = os.path.join(work, "sketch-%s.m3d" % tag)
    shutil.copy2(os.path.join(models, model_name), copy)
    opened = session.mutate("kompas_open_document",
                            {"application_id": out["_app"], "path": copy, "access": "edit"})
    document_id = (opened or {}).get("document_id")
    steps = {"open": {"code": code_of(opened), "message": message_of(opened),
                      "document_id": document_id}}
    if not document_id:
        out["sketch"][tag] = steps
        return

    def snapshot(label):
        steps[label] = {"context": context_row(session, document_id),
                        "states": states_all(session, document_id)}

    try:
        snapshot("after_open")
        session.mutate("kompas_rebuild", {"document_id": document_id})
        snapshot("after_rebuild")

        rows = sketch_rows(session, document_id)
        if rows:
            first = rows[0].get("sketch_ref")
            envelope = session.tool("kompas_list_sketch_constraints", {"sketch_ref": first})
            steps["constraints_first"] = {
                "sketch": rows[0].get("name"), "status": status_of(envelope),
                "code": code_of(envelope),
                "objects": len(body(envelope).get("objects") or []),
                "constraint_total": body(envelope).get("constraint_total")}
            snapshot("after_constraints_first")
        if len(rows) > 1:
            envelope = session.tool("kompas_list_sketch_constraints",
                                    {"sketch_ref": rows[1].get("sketch_ref")})
            steps["constraints_second"] = {"sketch": rows[1].get("name"),
                                           "status": status_of(envelope),
                                           "code": code_of(envelope)}
            snapshot("after_constraints_second")
        session.mutate("kompas_close_document",
                       {"document_id": document_id, "dirty_policy": "discard"})
        steps["closed"] = True

        reopened = session.mutate("kompas_open_document", {
            "application_id": out["_app"], "path": copy, "access": "read_only"})
        again = (reopened or {}).get("document_id")
        steps["reopen"] = {"code": code_of(reopened), "message": message_of(reopened),
                           "document_id": again}
        if again:
            steps["reopen"]["context"] = context_row(session, again)
            steps["reopen"]["states"] = states_all(session, again)
            session.mutate("kompas_close_document",
                           {"document_id": again, "dirty_policy": "discard"})
    finally:
        out["sketch"][tag] = steps


def item_fixed_point(session, models, work, out):
    """Сопутствующее KMCP-03: ksCFixedPoint с индексом точки на ОКРУЖНОСТИ."""
    copy = os.path.join(work, "fixedpoint-source.m3d")
    shutil.copy2(os.path.join(models, "03-bearing-final-30KhGSA.m3d"), copy)
    opened = session.mutate("kompas_open_document",
                            {"application_id": out["_app"], "path": copy, "access": "edit"})
    document_id = (opened or {}).get("document_id")
    out["fixed_point"] = {"open": {"code": code_of(opened), "document_id": document_id}}
    if not document_id:
        return
    try:
        row = next((r for r in sketch_rows(session, document_id)
                    if "отверстия" in (r.get("name") or "")), None)
        out["fixed_point"]["sketch"] = row.get("name") if row else None
        if row:
            entities = body(session.tool("kompas_list_sketch_entities",
                                         {"sketch_ref": row.get("sketch_ref"), "limit": 500}))
            rows = entities.get("rows") or []
            out["fixed_point"]["row_keys"] = sorted(rows[0]) if rows else []
            circles = [e for e in rows if e.get("kind") == "ksDrCircle"]
            out["fixed_point"]["circles"] = len(circles)
            if circles:
                circle = circles[0]
                for index in (1, 0):
                    revision = body(session.tool("kompas_get_context", {
                        "document_id": document_id, "detail": "minimal"})).get("revision")
                    envelope = session.mutate("kompas_create_sketch_constraint", {
                        "sketch_ref": row.get("sketch_ref"), "expected_revision": revision,
                        "constraint_type": "ksCFixedPoint",
                        "object_ref": circle.get("address"), "point_index": index})
                    out["fixed_point"]["index_%d" % index] = {
                        "status": status_of(envelope),
                        "code": code_of(envelope),
                        "message": message_of(envelope),
                        "details": details_of(envelope),
                        "revision_after": body(session.tool("kompas_get_context", {
                            "document_id": document_id, "detail": "minimal"})).get("revision"),
                    }
    finally:
        session.mutate("kompas_close_document",
                       {"document_id": document_id, "dirty_policy": "discard"})

    # Синтетическая постановка: окружность и отрезок в НОВОМ эскизе, чтобы отличить индекс от вида
    # объекта. Положительный контроль - точка на ОТРЕЗКЕ (0), отрицательный - индекс 1 на окружности.
    created = session.mutate("kompas_create_document",
                             {"application_id": out["_app"], "kind": "part",
                              "name": "KMCP_B_FIXEDPOINT"})
    part_id = (created or {}).get("document_id")
    out["fixed_point"]["synthetic"] = {"document_id": part_id, "code": code_of(created)}
    if not part_id:
        return
    try:
        revision = body(session.tool("kompas_get_context", {
            "document_id": part_id, "detail": "minimal"})).get("revision")
        sketch = session.mutate("kompas_create_sketch", {
            "document_id": part_id, "expected_revision": revision,
            "plane": {"base": "xy"}, "name": "fixedpoint"})
        sketch_ref = body(sketch).get("id")
        sketch_ref = sketch_ref.get("id") if isinstance(sketch_ref, dict) else sketch_ref
        revision = body(session.tool("kompas_get_context", {
            "document_id": part_id, "detail": "minimal"})).get("revision")
        session.mutate("kompas_edit_sketch", {
            "sketch_ref": sketch_ref, "expected_revision": revision, "mode": "append",
            "entities": [
                {"kind": "circle", "center_mm": [20.0, 20.0], "radius_mm": 5.0},
                {"kind": "line", "start_mm": [0.0, 0.0], "end_mm": [10.0, 0.0]},
            ]})
        entities = body(session.tool("kompas_list_sketch_entities",
                                     {"sketch_ref": sketch_ref, "limit": 500}))
        rows = entities.get("rows") or []
        circle = next((e for e in rows if e.get("kind") == "ksDrCircle"), None)
        line = next((e for e in rows if e.get("kind") == "ksDrLineSeg"), None)
        out["fixed_point"]["synthetic"]["circle"] = bool(circle)
        out["fixed_point"]["synthetic"]["line"] = bool(line)
        for tag, ref, index in (("circle_0", circle, 0), ("circle_1", circle, 1),
                                ("line_0", line, 0)):
            if not ref:
                continue
            revision = body(session.tool("kompas_get_context", {
                "document_id": part_id, "detail": "minimal"})).get("revision")
            envelope = session.mutate("kompas_create_sketch_constraint", {
                "sketch_ref": sketch_ref, "expected_revision": revision,
                "constraint_type": "ksCFixedPoint", "object_ref": ref.get("address"),
                "point_index": index})
            out["fixed_point"]["synthetic"][tag] = {
                "status": status_of(envelope), "code": code_of(envelope),
                "message": message_of(envelope),
                "created": details_of(envelope).get("created"),
                "cleanup": details_of(envelope).get("cleanup"),
                "revision_after": body(session.tool("kompas_get_context", {
                    "document_id": part_id, "detail": "minimal"})).get("revision"),
            }
    finally:
        session.mutate("kompas_close_document",
                       {"document_id": part_id, "dirty_policy": "discard"})


# ---- KMCP-08: что попадает в счётчик операций на сверку ------------------------------------

def item_session(host, config, work, out):
    """Журнал с записями ПРЕЖНЕГО процесса: сколько из них называет счётчик сеанса."""
    journal = os.path.join(work, "session-journal", "operations.jsonl")
    os.makedirs(os.path.dirname(journal), exist_ok=True)
    with open(journal, "w", encoding="utf-8") as handle:
        for number in range(53):
            handle.write(json.dumps({
                "operation_id": str(uuid.uuid4()),
                "tool": "kompas_extrude",
                "arguments_hash": "a" * 64,
                "document_id": uuid.uuid4().hex,
                "base_revision": 1,
                "started_utc": "2026-11-29T00:00:00+00:00",
                "outcome": "in_flight",
                "result_json": None,
                "error": None,
                "finished_utc": None,
                "needs_reconciliation": False,
            }, ensure_ascii=False) + "\n")

    with open(config, encoding="utf-8-sig") as handle:
        data = json.load(handle)
    data["log_path"] = os.path.join(work, "session-logs", "host.jsonl")
    data["worker_log_path"] = os.path.join(work, "session-logs", "worker.jsonl")
    data["journal_path"] = journal
    data["artifact_directory"] = os.path.join(work, "session-artifacts")
    os.makedirs(os.path.dirname(data["log_path"]), exist_ok=True)
    session_config = os.path.join(work, "session-config.json")
    with open(session_config, "w", encoding="utf-8") as handle:
        json.dump(data, handle, ensure_ascii=False, indent=2)

    session = Session(host, session_config)
    try:
        session.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                    "clientInfo": {"name": "probe-kmcp-b", "version": "0"}},
                     timeout=120)
        session.notify("notifications/initialized")
        session.mutate("kompas_acquire_session", {})
        status = body(session.tool("kompas_session_status", {}))
        health = body(session.tool("kompas_health", {"detail": "minimal"}))
        out["session"] = {
            "journal_records": 53,
            "session_state": status.get("session_state"),
            "operations_needing_reconciliation": status.get("operations_needing_reconciliation"),
            "this_host": status.get("this_host"),
            "health_needs_reconciliation": health.get("needs_reconciliation"),
            "reconciliation_history": health.get("reconciliation_history"),
        }
    finally:
        session.close()


# ---- запуск ---------------------------------------------------------------------------------

def main():
    host = argument("--host")
    models = argument("--models") or os.path.join(ROOT, "scratch", "kmcp-repro", "models")
    item = argument("--item", "all")
    work = argument("--work") or os.path.join(ROOT, "scratch", "kmcp-b")
    out_path = argument("--out") or os.path.join(work, "probe-kmcp-b-%s.json" % item)
    if not host:
        raise SystemExit("нужен --host <KompasMcp.Host.exe>")
    if not os.path.isdir(models):
        raise SystemExit("нет каталога моделей: %s" % models)
    os.makedirs(work, exist_ok=True)

    config = local_config(ROOT)
    out = {"item": item, "host": host, "started_at": time.strftime("%Y-%m-%dT%H:%M:%S")}

    if item in ("session", "all"):
        item_session(host, config, os.path.join(work, "session"), out)

    if item in ("stl", "sketch", "fixedpoint", "all"):
        session = Session(host, isolate_config(config, work, "kmcp-b"))
        try:
            session.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                        "clientInfo": {"name": "probe-kmcp-b", "version": "0"}},
                         timeout=120)
            session.notify("notifications/initialized")
            connected = session.mutate("kompas_connect", {"mode": "launch", "make_visible": False},
                                       timeout=300)
            app_id = body(connected).get("application_id") or (connected or {}).get("application_id")
            out["connect"] = {"code": code_of(connected), "message": message_of(connected),
                              "application_id": app_id,
                              "application_version": body(connected).get("application_version")}
            out["_app"] = app_id
            if not app_id:
                raise SystemExit("КОМПАС не подключён: %s" % message_of(connected))
            if item in ("stl", "all"):
                item_stl(session, models, work, out)
            if item in ("sketch", "all"):
                out["sketch"] = {}
                sketch_pass(session, models, work, out, "02-bearing-before-undercut.m3d", "02")
                sketch_pass(session, models, work, out, "03-bearing-final-30KhGSA.m3d", "03")
            if item in ("fixedpoint", "sketch", "all"):
                item_fixed_point(session, models, work, out)
            session.mutate("kompas_disconnect",
                           {"application_id": app_id, "close_owned_application": True}, timeout=300)
        finally:
            session.close()

    out.pop("_app", None)
    out["finished_at"] = time.strftime("%Y-%m-%dT%H:%M:%S")
    with open(out_path, "w", encoding="utf-8") as handle:
        json.dump(out, handle, ensure_ascii=False, indent=1)
    print(out_path)


if __name__ == "__main__":
    main()
