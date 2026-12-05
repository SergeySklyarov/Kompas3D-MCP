"""Проба цвета и оптических свойств модели: маршрут IColorParam7 на детали, теле и экземпляре.

Зачем отдельным прибором. Наряд `MODEL_COLOR_0_18` требует не пересказать справку, а НАЗВАТЬ
измеренное: читается ли IColorParam7 через документированную цепочку (`IKompasDocument3D.TopPart` →
`IModelObject` → `IColorParam7` на модели, `IBody7` → `IColorParam7` на теле, `IPart7` → на
экземпляре), возвращает ли обратное чтение записанное значение, с какой точностью, попадает ли цвет
в файл (save → close → open) и какие отказы приходят до записи.

Что измеряется, по шагам (один документ-пластина и одна сборка):
  part_read        - чтение без адреса: верхний компонент документа;
  part_write        - запись цвета, режима и шести оптических свойств, обратное чтение;
  part_offgrid      - значение НЕ на шаге панели (0.375): как его возвращает ядро;
  body_read/write   - то же по адресу тела из `kompas_list_bodies`;
  component_write   - то же по адресу экземпляра сборки;
  reopen            - значения после save → close → open (три адреса);
  refusals          - use_color=owner у модели, оптика вне 0…1, оба адреса, чужая ссылка.

Границы. Проба не правит продукт и не судит его: она называет ответы. Порядок байтов в `Color`
справка не называет, поэтому проба пишет значение, ПРОЧИТАННОЕ из модели (оно заведомо годное), а не
выдуманный «красный».

Usage:
  python scripts/probe-model-color.py --host <KompasMcp.Host.exe> --label run --out <файл>

Журналы прибора изолированы: Host получает КОПИЮ конфигурации с перенаправленными путями
(`localconfig.isolate_config`), иначе проба затирала бы журнал клиентского сеанса.
"""

import datetime
import hashlib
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

OPTICS = ("ambient", "diffuse", "specularity", "shininess", "transparency", "emission")
WANTED = {"ambient": 0.2, "diffuse": 0.7, "specularity": 0.3, "shininess": 0.5,
          "transparency": 0.4, "emission": 0.1}
OFFGRID = 0.375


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

    def call(self, method, params=None, timeout=300):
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
                msg = json.loads(line)
            except json.JSONDecodeError:
                continue
            if msg.get("id") == request_id:
                if "error" in msg:
                    raise RuntimeError(f"{method}: {msg['error']}")
                return msg.get("result")

    def notify(self, method):
        self._send({"jsonrpc": "2.0", "method": method})

    def tool(self, name, args, timeout=300):
        result = self.call("tools/call", {"name": name, "arguments": args}, timeout=timeout)
        return result.get("structuredContent") or result

    def close(self):
        try:
            self._proc.stdin.close()
        except Exception:  # noqa: BLE001
            pass
        try:
            self._proc.wait(timeout=30)
        except Exception:  # noqa: BLE001
            self._proc.kill()


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def code_of(env):
    error = (env or {}).get("error")
    return error.get("code") if isinstance(error, dict) else None


def error_of(env):
    error = (env or {}).get("error")
    return error if isinstance(error, dict) else {}


def result_of(env):
    return (env or {}).get("result") or {}


def verification_of(env):
    return (env or {}).get("verification") or {}


def ref_id(value):
    if isinstance(value, dict):
        return value.get("id")
    return value


class Probe:
    def __init__(self, session, app_id):
        self.s = session
        self.app = app_id
        self._with_operation_id = self._read_operation_id_tools()
        self._without_operation_id = set()

    def _read_operation_id_tools(self):
        """Какие ОПУБЛИКОВАННЫЕ инструменты объявляют operation_id (у остальных лишнее поле — отказ)."""
        listing = self.s.call("tools/list", {})
        names = set()
        for tool in (listing or {}).get("tools") or []:
            schema = tool.get("inputSchema") or {}
            if "operation_id" in (schema.get("properties") or {}):
                names.add(tool.get("name"))
        return names

    def _declares_operation_id(self, tool):
        """Инструмент каталога: `operation_id` объявлен или нет — спрашивается у самого каталога.

        Нужно потому, что инструменты реестра (как `kompas_set_color`) не публикуются в `tools/list`,
        и их схема известна только `kompas_describe_operation`.
        """
        if tool in self._with_operation_id:
            return True
        if tool in self._without_operation_id:
            return False
        env = self.s.tool("kompas_describe_operation", {"id": tool})
        result = result_of(env) or env or {}
        behaviour = result.get("behaviour") or {}
        if not behaviour:
            schema = (result.get("schema") or {}).get("properties") or {}
            declared = "operation_id" in schema
        else:
            declared = bool(behaviour.get("requires_operation_id"))
        (self._with_operation_id if declared else self._without_operation_id).add(tool)
        return declared

    def call(self, tool, args, timeout=300):
        payload = dict(args)
        if self._declares_operation_id(tool):
            payload.setdefault("operation_id", str(uuid.uuid4()))
        return self.s.tool(tool, payload, timeout=timeout)

    def revision(self, doc):
        env = self.call("kompas_get_context", {"document_id": doc, "detail": "minimal"})
        return result_of(env).get("revision") or 1

    def state(self, doc, **address):
        env = self.call("kompas_get_color", dict({"document_id": doc}, **address))
        return {"code": code_of(env), "state": result_of(env).get("state") or {},
                "target": result_of(env).get("target"),
                "verification": verification_of(env),
                "error": error_of(env)}

    def write(self, doc, fields, **address):
        payload = dict({"document_id": doc, "expected_revision": self.revision(doc)}, **address)
        payload.update(fields)
        env = self.call("kompas_set_color", payload)
        return {"code": code_of(env),
                "result": {key: result_of(env).get(key) for key in
                           ("target", "target_ref", "before", "after", "written_fields",
                            "changed_fields", "document_changed_before", "document_changed_after")},
                "verification": verification_of(env),
                "revision_after": env.get("revision_after"),
                "error": error_of(env), "notes": (env or {}).get("warnings") or []}


def build_plate(p, app_id):
    env = p.call("kompas_create_document", {"application_id": app_id, "kind": "part",
                                           "name": "COLORPLATE"})
    doc = result_of(env).get("document_id") or result_of(env).get("id")
    rev = env.get("revision_after") or 1
    if not doc:
        return None, None
    env = p.call("kompas_create_sketch", {"document_id": doc, "expected_revision": rev,
                                          "plane": {"base": "xy", "offset_mm": 0.0},
                                          "name": "COLORPLATE-plate"})
    sketch = ref_id(result_of(env).get("id") or result_of(env).get("sketch_ref"))
    rev = env.get("revision_after") or rev
    env = p.call("kompas_edit_sketch", {"sketch_ref": sketch, "expected_revision": rev,
                                        "mode": "append",
                                        "entities": [{"kind": "rectangle",
                                                      "start_mm": [-50, -40],
                                                      "width_mm": 100, "height_mm": 80}]})
    rev = env.get("revision_after") or rev
    env = p.call("kompas_finish_sketch", {"sketch_ref": sketch,
                                          "require_closed_profile": False})
    rev = env.get("revision_after") or rev
    env = p.call("kompas_extrude", {"sketch_ref": sketch, "expected_revision": rev,
                                    "operation": "base", "depth_mm": 10.0,
                                    "direction": "positive", "end_condition": "blind"})
    rev = env.get("revision_after") or rev
    return doc, rev


def compare(written, after):
    """Совпало ли записанное с прочитанным: по каждому записанному полю, с разностью."""
    rows = {}
    for field, value in written.items():
        observed = (after or {}).get(field)
        rows[field] = {"written": value, "observed": observed,
                       "diff": None if observed is None else observed - value,
                       "equal": observed is not None and abs(observed - value) <= 1e-12}
    return rows


def scenario(p, workdir):
    rec = {"steps": {}}
    doc, rev = build_plate(p, p.app)
    if not doc:
        rec["error"] = "документ не создан"
        return rec
    rec["document_id"] = doc
    try:
        # ── 1. чтение и запись САМОЙ МОДЕЛИ (без адреса) ────────────────────────────────────────
        read = p.state(doc)
        rec["steps"]["part_read"] = read
        if read["code"]:
            rec["error"] = "чтение модели отказало: %s" % read["code"]
            return rec

        colour = (read["state"] or {}).get("color")
        fields = {"color": colour}
        fields.update(WANTED)
        written = p.write(doc, fields)
        rec["steps"]["part_write"] = written
        rec["part_compare"] = compare(fields, (written["result"] or {}).get("after") or {})

        # ── 2. значение НЕ на шаге панели: как его возвращает ядро ──────────────────────────────
        offgrid = p.write(doc, {"transparency": OFFGRID})
        rec["steps"]["part_offgrid"] = offgrid
        rec["offgrid_observed"] = ((offgrid["result"] or {}).get("after") or {}).get("transparency")

        # ── 3. тело: адрес из kompas_list_bodies ────────────────────────────────────────────────
        bodies_env = p.call("kompas_list_bodies", {"document_id": doc})
        bodies = result_of(bodies_env) if isinstance(result_of(bodies_env), list) else []
        body_ref = bodies[0].get("body_ref") if bodies else None
        rec["body_ref"] = body_ref
        if body_ref:
            bref = p.state(doc, body_ref=body_ref)
            rec["steps"]["body_read"] = bref
            body_fields = {"color": colour}
            body_fields.update({k: v for k, v in WANTED.items() if k != "transparency"})
            bwrite = p.write(doc, body_fields, body_ref=body_ref)
            rec["steps"]["body_write"] = bwrite
            rec["body_compare"] = compare(body_fields,
                                          (bwrite["result"] or {}).get("after") or {})

        # ── 4. отказы до записи ─────────────────────────────────────────────────────────────────
        rec["steps"]["refuse_owner_on_part"] = p.write(doc, {"use_color": "owner"})
        rec["steps"]["refuse_range"] = p.write(doc, {"transparency": 1.5})
        rec["steps"]["refuse_both"] = p.state(doc, body_ref=body_ref, component_ref="whatever")
        rec["steps"]["refuse_foreign_ref"] = p.state(doc, body_ref="body-does-not-exist")

        # ── 5. сохранение и переоткрытие ────────────────────────────────────────────────────────
        path = os.path.join(workdir, "color-plate.m3d")
        save = p.call("kompas_save_document", {"document_id": doc, "target_path": path,
                                              "expected_revision": p.revision(doc)})
        close = p.call("kompas_close_document", {"document_id": doc, "dirty_policy": "refuse"})
        open_env = p.call("kompas_open_document", {"application_id": p.app, "path": path,
                                                  "access": "edit"})
        doc2 = result_of(open_env).get("document_id") or open_env.get("document_id")
        rec["steps"]["save_close_open"] = {"save": code_of(save), "close": code_of(close),
                                           "open": code_of(open_env), "path": path,
                                           "reopened": doc2}
        if doc2:
            rec["steps"]["reopened_part"] = p.state(doc2)
            bodies2 = result_of(p.call("kompas_list_bodies", {"document_id": doc2}))
            bodies2 = bodies2 if isinstance(bodies2, list) else []
            if bodies2:
                rec["steps"]["reopened_body"] = p.state(doc2, body_ref=bodies2[0].get("body_ref"))

            # ── 6. экземпляр сборки ────────────────────────────────────────────────────────────
            asm_env = p.call("kompas_create_document", {"application_id": p.app,
                                                       "kind": "assembly", "name": "COLORASM"})
            asm = result_of(asm_env).get("document_id") or result_of(asm_env).get("id")
            rec["assembly"] = asm
            if asm:
                insert = p.call("kompas_insert_component", {
                    "document_id": asm, "expected_revision": p.revision(asm),
                    "source_path": path, "fixed": False})
                component = ref_id(result_of(insert).get("component_ref"))
                rec["component_ref"] = component
                rec["steps"]["insert"] = {"code": code_of(insert), "error": error_of(insert)}
                if component:
                    rec["steps"]["component_read"] = p.state(asm, component_ref=component)
                    comp_fields = {"color": colour}
                    comp_fields.update({k: v for k, v in WANTED.items()})
                    # Три шага: (1) цвет и оптика без режима — меняет ли запись режим сама;
                    # (2) режим own отдельно; (3) цвет и оптика при режиме own — применяются ли они.
                    cwrite = p.write(asm, comp_fields, component_ref=component)
                    rec["steps"]["component_write"] = cwrite
                    rec["component_compare"] = compare(
                        comp_fields, (cwrite["result"] or {}).get("after") or {})
                    cmode = p.write(asm, {"use_color": "own"}, component_ref=component)
                    rec["steps"]["component_use_color_own"] = cmode
                    rec["component_mode_after_own"] = (
                        (cmode["result"] or {}).get("after") or {}).get("use_color")
                    cwrite2 = p.write(asm, comp_fields, component_ref=component)
                    rec["steps"]["component_write_after_own"] = cwrite2
                    rec["component_compare_after_own"] = compare(
                        comp_fields, (cwrite2["result"] or {}).get("after") or {})
                p.call("kompas_close_document", {"document_id": asm, "dirty_policy": "discard"})
            p.call("kompas_close_document", {"document_id": doc2, "dirty_policy": "discard"})
    finally:
        p.call("kompas_close_document", {"document_id": doc, "dirty_policy": "discard"})
    return rec


def main():
    host = os.path.abspath(argument("--host"))
    label = argument("--label") or "run"
    out = os.path.abspath(argument("--out") or os.path.join(
        ROOT, "scratch", "model-color", "probe-model-color-%s.json" % label))
    config = os.path.abspath(argument("--config") or DEFAULT_CONFIG)
    isolated = isolate_config(config, os.path.dirname(out), "probe-model-color-" + label)

    report = {
        "title": "Проба цвета и оптики модели (IColorParam7) — деталь, тело, экземпляр",
        "label": label,
        "host_path": host,
        "host_sha256": sha256(host),
        "config_path": isolated,
        "when": datetime.datetime.now().isoformat(timespec="seconds"),
        "wanted": WANTED,
        "offgrid_value": OFFGRID,
        "scenarios": {},
    }

    os.makedirs(os.path.dirname(out), exist_ok=True)
    workdir = os.path.join(os.path.dirname(out), "models")
    os.makedirs(workdir, exist_ok=True)

    session = Session(host, isolated)
    try:
        init = session.call("initialize", {
            "protocolVersion": "2025-06-18", "capabilities": {},
            "clientInfo": {"name": "probe-model-color", "version": "0"}}, timeout=60)
        report["build_stamp"] = (init.get("serverInfo") or {}).get("version")
        session.notify("notifications/initialized")

        connect = session.tool("kompas_connect", {
            "mode": "launch", "make_visible": False, "operation_id": str(uuid.uuid4())})
        app_id = connect.get("application_id")
        if not app_id:
            raise RuntimeError("kompas_connect не вернул application_id")
        report["application_id"] = app_id
        report["application"] = connect.get("application")

        probe = Probe(session, app_id)
        report["scenarios"]["plate"] = scenario(probe, workdir)

        session.tool("kompas_disconnect", {
            "application_id": app_id, "close_owned_application": True,
            "operation_id": str(uuid.uuid4())}, timeout=120)
    finally:
        session.close()

    with open(out, "w", encoding="utf-8") as fh:
        json.dump(report, fh, ensure_ascii=False, indent=2)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    print("\nЗаписано: " + out)


if __name__ == "__main__":
    main()
