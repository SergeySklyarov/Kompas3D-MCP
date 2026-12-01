"""Проба дефектов заказчика KMCP-A (отчёт 29.11.2026): где ядро ставит тело sweep, кто поднимает
ревизию и dirty у read_only, что читается в связанной ячейке штампа, висит ли построение видов.

Зачем отдельным прибором. Наряд `CLIENT_BUGS_KMCP_A` требует не пересказать наблюдения заказчика, а
ИЗМЕРИТЬ их на `HEAD` и на копиях его моделей: положение тела кинематической операции в мировых
координатах, последовательность «ревизия / dirty» у документа, открытого `read_only`, поведение
`set_title_block` на связанной ячейке и наличие модального диалога при построении видов.

Границы. Модели заказчика НЕ правятся: работа идёт с копиями в `scratch/kmcp-a/`. Проба не судит
продукт - она называет ответы и пишет их в JSON.

Usage:
  python scripts/probe-kmcp-a.py --host <KompasMcp.Host.exe> --models <каталог models> \
      --item sweep|readonly|title|views|all [--out <файл.json>] [--source <модель для views>]
"""

import ctypes
import ctypes.wintypes as wt
import json
import math
import os
import queue
import shutil
import subprocess
import sys
import threading
import time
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


def revision_of(session, document_id):
    return body(session.tool("kompas_get_context", {"document_id": document_id,
                                                    "detail": "minimal"})).get("revision")


def context_row(session, document_id):
    """Строка контекста как есть: ревизия, dirty и отпечаток в одном месте."""
    row = body(session.tool("kompas_get_context", {"document_id": document_id, "detail": "minimal"}))
    return {key: row.get(key) for key in ("revision", "dirty", "fingerprint", "feature_count",
                                          "body_count", "external_change_detection")}


def sketch_ref(session, document_id, name):
    listing = body(session.tool("kompas_list_sketches", {"document_id": document_id}))
    return next((row.get("sketch_ref") for row in listing.get("rows") or []
                 if row.get("name") == name), None)


def bodies(session, document_id):
    return body(session.tool("kompas_list_bodies", {"document_id": document_id})) or []


def box_of(row):
    box = row.get("bbox") or {}
    return {"min": box.get("min_mm"), "max": box.get("max_mm")}


# ---- окна процесса: есть ли модальный диалог -----------------------------------------------

user32 = ctypes.WinDLL("user32", use_last_error=True)
EnumWindowsProc = ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)


def _window_text(hwnd):
    length = user32.GetWindowTextLengthW(hwnd)
    buffer = ctypes.create_unicode_buffer(length + 1)
    user32.GetWindowTextW(hwnd, buffer, length + 1)
    return buffer.value


def _class_name(hwnd):
    buffer = ctypes.create_unicode_buffer(256)
    user32.GetClassNameW(hwnd, buffer, 256)
    return buffer.value


def windows_of(pid):
    """Видимые и скрытые окна процесса: класс, заголовок, видимость, владелец."""
    found = []

    def visit(hwnd, _param):
        owner = wt.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        if owner.value == pid:
            found.append({
                "hwnd": int(hwnd),
                "class": _class_name(hwnd),
                "title": _window_text(hwnd),
                "visible": bool(user32.IsWindowVisible(hwnd)),
                "enabled": bool(user32.IsWindowEnabled(hwnd)),
                "owner": int(user32.GetWindow(hwnd, wt.UINT(4)) or 0),
            })
        return True

    user32.EnumWindows(EnumWindowsProc(visit), 0)
    return found


def dialogs_of(pid):
    """Окна класса #32770 (стандартный диалог Windows) - признак модального вопроса."""
    return [row for row in windows_of(pid) if row["class"] == "#32770"]


def kompas_pids():
    result = subprocess.run(
        ["powershell", "-NoProfile", "-Command",
         "Get-Process KOMPAS -ErrorAction SilentlyContinue | ForEach-Object { $_.Id }"],
        capture_output=True, text=True)
    return [int(line) for line in result.stdout.split() if line.strip().isdigit()]


def kill_kompas():
    """Своя проба поднимает СВОЙ экземпляр; после прогона он закрывается, чтобы диалог не висел."""
    for pid in kompas_pids():
        subprocess.run(["taskkill", "/PID", str(pid), "/F"], capture_output=True)


# ---- геометрия: где ДОЛЖНО быть тело при движении сечения по траектории ---------------------

def tube_box(start, end, radius):
    """Габарит тела, полученного движением круга radius по отрезку start->end (мировые мм)."""
    dx, dy = end[0] - start[0], end[1] - start[1]
    length = math.hypot(dx, dy)
    ux, uy = dx / length, dy / length
    # Сечение - круг в плоскости YZ: его вклад в X и Y считается по нормали к траектории.
    ex, ey = abs(uy), abs(ux)
    return {
        "min": [min(start[0], end[0]) - radius * ex, min(start[1], end[1]) - radius * ey, -radius],
        "max": [max(start[0], end[0]) + radius * ex, max(start[1], end[1]) + radius * ey, radius],
        "length": length,
    }


def box_distance(measured, expected):
    """Наибольшее расхождение углов габаритов, мм."""
    if not measured.get("min") or not expected.get("min"):
        return None
    return max(abs(a - b) for a, b in zip(measured["min"] + measured["max"],
                                          expected["min"] + expected["max"]))


def describe_shift(measured, expected):
    """Сдвиг измеренного габарита относительно ожидаемого, мм (по каждому углу отдельно)."""
    if not measured.get("min") or not expected.get("min"):
        return None
    return [round(m - e, 6) for m, e in zip(measured["min"] + measured["max"],
                                            expected["min"] + expected["max"])]


# ---- сценарии --------------------------------------------------------------------------------

SWEEP_8 = {"line": ((42.0, 18.359459165297608), (47.35, 19.111352630955402)),
           "center": 18.359459165297608}
SWEEP_20 = {"line": ((42.0, 12.136029765733797), (47.35, 14.08327051905798)),
            "center": 12.136029765733797}


def sweep_scenario(session, app_id, document_id, tag, scenario, out):
    """Один сценарий заказчика: траектория на XY, сечение на YZ+-42, sweep orthogonal."""
    revision = revision_of(session, document_id)
    session.mutate("kompas_create_sketch", {
        "document_id": document_id, "expected_revision": revision,
        "plane": {"base": "xy"}, "name": "path-" + tag})
    path_ref = sketch_ref(session, document_id, "path-" + tag)
    start, end = scenario["line"]
    session.mutate("kompas_edit_sketch", {
        "sketch_ref": path_ref, "expected_revision": revision_of(session, document_id),
        "mode": "append",
        "entities": [{"kind": "line", "start_mm": list(start), "end_mm": list(end)}]})
    session.mutate("kompas_create_sketch", {
        "document_id": document_id, "expected_revision": revision_of(session, document_id),
        "plane": {"base": "yz", "offset_mm": -42.0}, "name": "section-" + tag})
    section_ref = sketch_ref(session, document_id, "section-" + tag)
    session.mutate("kompas_edit_sketch", {
        "sketch_ref": section_ref, "expected_revision": revision_of(session, document_id),
        "mode": "append",
        "entities": [{"kind": "circle", "center_mm": [0.0, scenario["center"]], "radius_mm": 0.4}]})
    before = bodies(session, document_id)
    sweep = session.mutate("kompas_sweep", {
        "sketch_ref": section_ref, "path_ref": path_ref, "shift_mode": "orthogonal",
        "expected_revision": revision_of(session, document_id)})
    after = bodies(session, document_id)
    # Новое тело - то, которого не было до операции (сравнение по габариту, а не по индексу).
    known = {json.dumps(box_of(row), sort_keys=True) for row in before}
    fresh = [row for row in after if json.dumps(box_of(row), sort_keys=True) not in known]
    expected = tube_box(start, end, 0.4)
    measured = box_of(fresh[0]) if len(fresh) == 1 else None
    out[tag] = {
        "sweep_status": status_of(sweep), "sweep_code": code_of(sweep),
        "checks": (sweep or {}).get("verification", {}).get("checks"),
        "body_count": body(sweep).get("body_count"),
        "volume_mm3": body(sweep).get("volume_mm3"),
        "bodies_before": len(before), "bodies_after": len(after),
        "new_bodies": [box_of(row) for row in fresh],
        "expected_box": expected,
        "deviation_mm": box_distance(measured, expected) if measured else None,
        "corner_shift_mm": describe_shift(measured, expected) if measured else None,
        "path_length_mm": body(sweep).get("path_length_mm"),
    }


def item_sweep(session, app_id, models, work, out):
    """KMCP-02: где ядро ставит тело кинематической операции и где на самом деле стоит сечение."""
    copy = os.path.join(work, "sweep-baseline.m3d")
    shutil.copy2(os.path.join(models, "01-sweep-baseline.m3d"), copy)
    opened = session.mutate("kompas_open_document",
                            {"application_id": app_id, "path": copy, "access": "edit"})
    document_id = (opened or {}).get("document_id")
    out["sweep_open"] = {"code": code_of(opened), "message": message_of(opened),
                         "revision": revision_of(session, document_id)}
    out["sweep"] = {}
    try:
        sweep_scenario(session, app_id, document_id, "8deg", SWEEP_8, out["sweep"])
        sweep_scenario(session, app_id, document_id, "20deg", SWEEP_20, out["sweep"])
    finally:
        session.mutate("kompas_close_document",
                       {"document_id": document_id, "dirty_policy": "discard"})

    # Где стоит САМО сечение: выдавливание того же эскиза на YZ+-42 даёт его габарит без sweep.
    for toward in ("positive", "negative"):
        created = session.mutate("kompas_create_document",
                                 {"application_id": app_id, "kind": "part",
                                  "name": "section-probe-" + toward})
        probe_id = (created or {}).get("document_id")
        if not probe_id:
            out["section_" + toward] = {"code": code_of(created)}
            continue
        try:
            session.mutate("kompas_create_sketch", {
                "document_id": probe_id, "expected_revision": revision_of(session, probe_id),
                "plane": {"base": "yz", "offset_mm": -42.0}, "name": "section"})
            ref = sketch_ref(session, probe_id, "section")
            session.mutate("kompas_edit_sketch", {
                "sketch_ref": ref, "expected_revision": revision_of(session, probe_id),
                "mode": "append",
                "entities": [{"kind": "circle", "center_mm": [0.0, SWEEP_8["center"]],
                              "radius_mm": 0.4}]})
            extruded = session.mutate("kompas_extrude", {
                "sketch_ref": ref, "expected_revision": revision_of(session, probe_id),
                "operation": "base", "end_condition": "blind", "depth_mm": 5.0,
                "direction": toward})
            rows = bodies(session, probe_id)
            out["section_" + toward] = {
                "extrude_status": status_of(extruded), "extrude_code": code_of(extruded),
                "extrude_message": message_of(extruded),
                "body_boxes": [box_of(row) for row in rows],
            }
        finally:
            session.mutate("kompas_close_document",
                           {"document_id": probe_id, "dirty_policy": "discard"})


def item_readonly(session, app_id, models, work, out):
    """KMCP-07: какой шаг поднимает ревизию и dirty у документа, открытого read_only."""
    copy = os.path.join(work, "readonly.m3d")
    shutil.copy2(os.path.join(models, "02-bearing-before-undercut.m3d"), copy)
    steps = []
    opened = session.mutate("kompas_open_document",
                            {"application_id": app_id, "path": copy, "access": "read_only"})
    document_id = (opened or {}).get("document_id")
    out["readonly_open"] = {"code": code_of(opened), "document_id": document_id}
    if not document_id:
        out["readonly"] = {"open_failed": code_of(opened), "message": message_of(opened)}
        return
    steps.append({"step": "open", "context": context_row(session, document_id)})
    try:
        steps.append({"step": "get_context", "context": context_row(session, document_id)})
        listing = body(session.tool("kompas_list_sketches", {"document_id": document_id}))
        steps.append({"step": "list_sketches", "sketch_rows": len(listing.get("rows") or []),
                      "context": context_row(session, document_id)})
        for row in (listing.get("rows") or [])[:2]:
            session.tool("kompas_list_sketch_entities", {"sketch_ref": row.get("sketch_ref")})
            steps.append({"step": "list_sketch_entities " + str(row.get("name")),
                          "context": context_row(session, document_id)})
        stl_path = os.path.join(work, "readonly.stl")
        first = session.mutate("kompas_export_stl", {
            "document_id": document_id, "expected_revision": 1, "target_path": stl_path,
            "binary": True, "max_edge_length_mm": 0.1, "normal_angle_deg": 3})
        steps.append({"step": "export_stl@1", "code": code_of(first),
                      "message": message_of(first), "details": details_of(first),
                      "context": context_row(session, document_id)})
        second = session.mutate("kompas_export_stl", {
            "document_id": document_id,
            "expected_revision": revision_of(session, document_id), "target_path": stl_path,
            "binary": True, "max_edge_length_mm": 0.1, "normal_angle_deg": 3})
        steps.append({"step": "export_stl@current", "code": code_of(second),
                      "status": status_of(second), "context": context_row(session, document_id)})
        closed = session.mutate("kompas_close_document",
                                {"document_id": document_id, "dirty_policy": "refuse"})
        steps.append({"step": "close refuse", "code": code_of(closed),
                      "details": details_of(closed)})
        if code_of(closed):
            session.mutate("kompas_close_document",
                           {"document_id": document_id, "dirty_policy": "discard"})
    finally:
        out["readonly"] = steps


def item_title(session, app_id, models, work, out):
    """KMCP-05: что читается в связанной ячейке штампа и что делает запись литерала."""
    copy = os.path.join(work, "historical.cdw")
    shutil.copy2(os.path.join(models, "04-bearing-drawing-historical.cdw"), copy)
    opened = session.mutate("kompas_open_document",
                            {"application_id": app_id, "path": copy, "access": "edit"})
    document_id = (opened or {}).get("document_id")
    out["title_open"] = {"code": code_of(opened), "message": message_of(opened)}
    if not document_id:
        out["title"] = {"open_failed": code_of(opened)}
        return
    try:
        cells = [str(number) for number in range(1, 11)]
        read = session.tool("kompas_get_title_block",
                            {"document_id": document_id, "cell_ids": cells})
        out["title"] = {"read_before": body(read).get("cells"),
                        "read_before_code": code_of(read),
                        "read_before_message": message_of(read),
                        "revision_before": revision_of(session, document_id)}
        write = session.mutate("kompas_set_title_block", {
            "document_id": document_id, "expected_revision": revision_of(session, document_id),
            "cells": {"1": "Корпус подшипника"}})
        out["title"]["write"] = {"status": status_of(write), "code": code_of(write),
                                 "message": message_of(write), "details": details_of(write),
                                 "revision_after": (write or {}).get("revision_after")}
        after = session.tool("kompas_get_title_block",
                             {"document_id": document_id, "cell_ids": cells})
        out["title"]["read_after"] = body(after).get("cells")
        out["title"]["context_after"] = context_row(session, document_id)
        # Контроль: ячейка, которую документ ПРИНИМАЕТ, должна записаться — иначе «отказ» неотличим от
        # «инструмент вообще не пишет в этот чертёж».
        for candidate in ("9", "10", "7", "4", "5"):
            attempt = session.mutate("kompas_set_title_block", {
                "document_id": document_id, "expected_revision": revision_of(session, document_id),
                "cells": {candidate: "KompasMCP"}})
            out["title"].setdefault("writable_cell_attempts", []).append({
                "cell": candidate, "status": status_of(attempt), "code": code_of(attempt),
                "message": message_of(attempt),
                "revision_after": (attempt or {}).get("revision_after")})
            if not code_of(attempt) and status_of(attempt) == "succeeded":
                break
        out["title"]["context_final"] = context_row(session, document_id)
    finally:
        session.mutate("kompas_close_document",
                       {"document_id": document_id, "dirty_policy": "discard"})


def item_views(session, app_id, models, work, out, source_name):
    """KMCP-04: построение видов по открытому и изменённому источнику - висит ли вызов на диалоге."""
    source = os.path.join(work, "views-source.m3d")
    shutil.copy2(source_name, source)
    opened = session.mutate("kompas_open_document",
                            {"application_id": app_id, "path": source, "access": "edit"})
    source_id = (opened or {}).get("document_id")
    out["views_open"] = {"code": code_of(opened), "message": message_of(opened)}
    if not source_id:
        out["views"] = {"open_failed": code_of(opened)}
        return
    # Источник делается dirty ШТАТНОЙ мутацией: иначе вопрос о сохранении не поднимается.
    out["views"] = {}
    edited = session.mutate("kompas_create_sketch", {
        "document_id": source_id, "expected_revision": revision_of(session, source_id),
        "plane": {"base": "xy"}, "name": "probe-dirty"})
    out["views"]["dirty_mutation"] = {"code": code_of(edited),
                                     "context": context_row(session, source_id)}
    created = session.mutate("kompas_create_document",
                             {"application_id": app_id, "kind": "drawing"})
    drawing_id = (created or {}).get("document_id")
    out["views"]["drawing_document"] = {"code": code_of(created)}
    if not drawing_id:
        return
    started = time.time()
    views = None
    error = None
    try:
        views = session.mutate("kompas_create_drawing_views", {
            "document_id": drawing_id, "expected_revision": revision_of(session, drawing_id),
            "source_path": source, "projections": ["right"], "x": 62.0, "y": 200.0,
            "scale": 1.0}, timeout=180)
    except RuntimeError as failure:
        error = str(failure)
    elapsed = round(time.time() - started, 1)
    dialogs = []
    for pid in kompas_pids():
        dialogs.extend(dialogs_of(pid))
    out["views"]["create_views"] = {
        "elapsed_s": elapsed, "status": status_of(views) if views else None,
        "code": code_of(views) if views else None,
        "message": message_of(views) if views else None,
        "details": details_of(views) if views else None,
        "transport_error": error,
        "dialogs": dialogs,
        "windows": [row for row in sum((windows_of(pid) for pid in kompas_pids()), [])
                    if row["visible"] and row["class"] != "IME"],
        "source_context": context_row(session, source_id),
    }


def main():
    host = os.path.abspath(argument("--host", os.path.join(
        ROOT, "src", "KompasMcp.Host", "bin", "x64", "Debug", "net10.0-windows",
        "KompasMcp.Host.exe")))
    models = os.path.abspath(argument("--models", os.path.join(ROOT, "scratch", "kmcp-repro",
                                                               "models")))
    item = argument("--item", "all")
    out_path = os.path.abspath(argument("--out", os.path.join(ROOT, "scratch", "kmcp-a",
                                                              "probe-%s.json" % item)))
    source_name = os.path.abspath(argument(
        "--source", os.path.join(models, "02-bearing-before-undercut.m3d")))
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    work = os.path.join(ROOT, "scratch", "kmcp-a", item)
    os.makedirs(work, exist_ok=True)

    config_dir = os.path.join(work, "config")
    os.makedirs(config_dir, exist_ok=True)
    config = isolate_config(DEFAULT_CONFIG, config_dir)

    session = Session(host, config)
    out = {"host": host, "models": models, "item": item, "work": work,
           "kompas_installed": subprocess.run(
               ["powershell", "-NoProfile", "-Command",
                "(Get-Item 'C:\\Program Files\\ASCON\\KOMPAS-3D v24\\Bin\\KOMPAS.exe')"
                " -ErrorAction SilentlyContinue | ForEach-Object { $_.VersionInfo.FileVersion }"],
               capture_output=True, text=True).stdout.strip().splitlines(),
           "kompas_pids_before": kompas_pids()}
    items = {"sweep": item_sweep, "readonly": item_readonly, "title": item_title,
             "views": item_views}
    selected = list(items) if item == "all" else [item]
    try:
        session.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                    "clientInfo": {"name": "probe-kmcp-a", "version": "1"}})
        session.notify("notifications/initialized")
        visible = "views" in selected
        connect = session.mutate("kompas_connect", {"mode": "launch", "make_visible": visible})
        app_id = (connect or {}).get("application_id")
        out["connect"] = {"code": code_of(connect), "message": message_of(connect),
                          "application_id": app_id,
                          "application": body(connect).get("application")}
        for name in selected:
            if name == "views":
                item_views(session, app_id, models, work, out, source_name)
            else:
                items[name](session, app_id, models, work, out)
    finally:
        session.close()
        kill_kompas()
        with open(out_path, "w", encoding="utf-8") as handle:
            json.dump(out, handle, ensure_ascii=False, indent=1)
        print(json.dumps({"out": out_path, "item": item}, ensure_ascii=False))


if __name__ == "__main__":
    main()
