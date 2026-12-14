"""Korpus: the reference sheet rebuilt from the imported STEP through MCP, element by element.

Criterion (plan amendments 133/135): A2 landscape, scale 1:1, the end view, sections A-A, B-B, V-V, the
numbers printed on the reference sheet, technical requirements and the title block. The expectation list
is `bench/tasks/korpus-2d/task.json` - one source for the numbers and for the tolerance - and the drawing
is read back by `bench-run.verify_drawing`, i.e. the same reader a benchmark run is judged by. The
script writes the table "sheet element -> reproduced / not - why"; a non-reproduced element is a finding
with a reason, never a silent pass.

MEASURED: dimension points are VIEW coordinates and the view origin is the model origin; the imported
STEP carries the same coordinates as the scripted model the sample used.
LIMIT: the letters of the cut lines are not readable through a documented route of this build
(`ICutLine.Text` is read-only), so sections are counted and named by the plan, not read back.
Usage:
  <PY> -I scripts/korpus-drawing.py [--host <dir>] [--step <file>] [--out <dir>]
  <PY> -I scripts/korpus-drawing.py --self-test
"""

from __future__ import annotations

import argparse
import importlib.util
import json
import math
import os
import shutil
import sys
import uuid

sys.stdout.reconfigure(encoding="utf-8", errors="replace")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TASK = os.path.join(ROOT, "bench", "tasks", "korpus-2d", "task.json")
DEFAULT_STEP = os.path.join(ROOT, "task-drawings", "cnc-code-lesson3-korpus", "korpus_meh.step")
TITLE = {"1": "Корпус", "3": "Алюминиевый сплав"}
OVERLAP_ELEMENT = "наложения надписей (их быть не должно)"
PLACEMENT_ELEMENT = "нарушения размещения P3 (их быть не должно)"
DEMAND = ("1. Неуказанные предельные отклонения размеров: H14, h14, ±IT14/2.\n"
          "2. Неуказанные радиусы 2,54 мм.\n3. Острые кромки притупить.")
SECTIONS = (("А", [-60, 0, 60, 0], 130, 255), ("Б", [0, 60, 0, -60], 300, 130),
            ("В", [-60 * math.cos(math.radians(30)), -60 * math.sin(math.radians(30)),
                   60 * math.cos(math.radians(30)), 60 * math.sin(math.radians(30))], 460, 255))


def bench():
    spec = importlib.util.spec_from_file_location("bench_run", os.path.join(ROOT, "scripts", "bench-run.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class Driver:
    """One Host, one session, every call in the run's journal; `document_id` and revision are filled in."""

    def __init__(self, run_dir, host):
        self.bench = bench()
        self.run_dir = run_dir
        self.config = os.path.join(run_dir, "kompas-mcp.json")
        self.bench.write_config(run_dir, self.config)
        os.environ["TMP"] = os.environ["TEMP"] = os.path.join(run_dir, "tmp")
        os.makedirs(os.environ["TMP"], exist_ok=True)
        self.client = self.bench.smoke_client(host, self.config)
        self.client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                        "clientInfo": {"name": "korpus-drawing", "version": "1"}})
        self.client.notify("notifications/initialized")
        self.doc = self.app = None
        self.rev = None
        self.rows = []

    def close(self):
        try:
            self.client.close()
        except Exception:
            pass

    def call(self, tool, ok_codes=(), **args):
        args = {k: v for k, v in args.items() if v is not None}
        if self.client.declares_operation_id(tool):
            args.setdefault("operation_id", str(uuid.uuid4()))
        if self.doc and "document_id" not in args and self.declares(tool, "document_id"):
            args["document_id"] = self.doc
        if self.rev is not None and "expected_revision" not in args and self.declares(tool, "expected_revision"):
            args["expected_revision"] = self.rev
        error, envelope, _raw = self.client.tool(tool, args, timeout=600)
        envelope = envelope or {}
        if envelope.get("revision_after") is not None:
            self.rev = envelope["revision_after"]
        self.rows.append({"tool": tool, "error": ((envelope.get("error") or {}).get("code")),
                          "status": envelope.get("status"),
                          "level": (envelope.get("verification") or {}).get("level")})
        code = (envelope.get("error") or {}).get("code")
        if code and code not in ok_codes:
            raise SystemExit("korpus-drawing: %s refused %s: %s" % (
                tool, code, ((envelope.get("error") or {}).get("message") or "")[:600]))
        return envelope.get("result") or {}

    def declares(self, tool, field):
        path = os.path.join(ROOT, "schemas", tool + ".json")
        if not os.path.isfile(path):
            return False
        with open(path, encoding="utf-8-sig") as handle:
            return field in (json.load(handle).get("properties") or {})


def dimension_plan():
    """Every dimension of the sheet: (view, kind, points, position, value, label).

    The section views use the server's default placement (P4). The base (end) view names an explicit
    position for its dimensions, derived from its own contour: its NURBS gabarit reads zero before
    dimensioning, so AutoPosition refuses and leaves the kernel default. Three section dimensions
    whose captions collided with a designation also keep explicit positions: R1.52 А, 31.67, 12.54.
    """
    c30, s30 = math.cos(math.radians(30)), math.sin(math.radians(30))
    plan = []

    def add(view, kind, p1, p2=None, pos=None, value=None, label=""):
        plan.append((view, kind, p1, p2, pos, value, label))

    # end view: view coordinates are model X and Y
    # The two large diameters share the centre with the central ring. A diametral caption cannot leave
    # that centre (position is undocumented, angle only turns around it), so the same numbers are taken
    # as linear dimensions across the circles and placed outside by the server.
    add("end", "linear", (-50.8, 0), (50.8, 0), value=101.6, label="101.6")
    add("end", "linear", (-44.45, 0), (44.45, 0), value=88.9, label="88.9")
    add("end", "diametral", (44.45, 0), value=2.38, label="4.76")
    add("end", "linear", (-31.75, 0), (-25.4, 0), value=6.35, label="6.35")
    add("end", "radial", (31.43, 31.43), pos=(45, 45), value=1.52, label="R1.52")
    add("end", "linear", (-28.575, 0), (28.575, 0), pos=(0, -36), value=57.15, label="57.15")
    # А-А
    for h, x in ((63.5, -70), (57.15, -64), (44.45, -58), (6.35, -55)):
        add("А", "linear", (-50.8 if h == 6.35 else 0, 0),
            (-50.8 if h == 6.35 else 0, h), pos=(x, h / 2), value=h, label=str(h))
    for h, x in ((41.91, 60), (54.61, 66), (60.96, 72)):
        add("А", "linear", (0, 0), (0, h), pos=(x, h / 2), value=h, label=str(h))
    for dia, y in ((76.2, -10), (38.1, 70), (19.05, 66)):
        add("А", "linear", (-dia / 2, 0), (dia / 2, 0), pos=(0, y), value=dia, label=str(dia))
    add("А", "radial", (8.005, 61.98), pos=(60, 70), value=1.52, label="R1.52 А")
    # Б-Б: the cut runs along model Y, so the image lies on its side
    def bb(point):
        return (point[1], point[0])
    for dia, y in ((13.97, 75), (6.35, 70), (33.02, 50)):
        add("Б", "linear", bb((-dia / 2, 60)), bb((dia / 2, 60)), pos=bb((0, y)), value=dia, label=str(dia))
    add("Б", "linear", bb((-48.26, 31.67 - 12.62)), bb((-48.26, 31.67 + 12.62)),
        pos=bb((-58, 31.67)), value=25.24, label="25.24")
    add("Б", "linear", bb((48.26, 31.67 - 6.27)), bb((48.26, 31.67 + 6.27)),
        pos=bb((-70, 31.67)), value=12.54, label="12.54")
    add("Б", "linear", bb((41.91, 46)), bb((48.26, 46)), pos=bb((45, 58)), value=6.35, label="6.35 Б")
    add("Б", "linear", bb((50.8, 0)), bb((50.8, 31.67)), pos=bb((90, 16)), value=31.67, label="31.67")
    add("Б", "linear", bb((-35.56, 0)), bb((35.56, 0)), pos=bb((0, -8)), value=71.12, label="71.12")
    add("Б", "linear", bb((-48.26, 20)), bb((48.26, 20)), pos=bb((0, -15)), value=96.52, label="96.52")

    # В-В: the cut line is at 30 degrees and the image keeps the angle
    def vv(point):
        return (point[0] * c30 - point[1] * s30, point[0] * s30 + point[1] * c30)
    add("В", "linear", vv((43.18, 27.43 - 6.255)), vv((43.18, 27.43 + 6.255)),
        pos=vv((52, 27.43)), value=12.51, label="12.51")
    add("В", "linear", vv((50.8, 0)), vv((50.8, 27.43)), pos=vv((60, 14)), value=27.43, label="27.43")
    add("В", "linear", vv((0, 0)), vv((43.18, 0)), pos=vv((21, -10)), value=43.18, label="43.18")
    return plan


def draw(run_dir, host, step):
    """Import the STEP, build the sheet, save it; returns the facts of the drawing half."""
    driver = Driver(run_dir, host)
    facts = {"step": step, "drawing": None, "model": None, "views": [], "sections": [],
             "dimensions": 0, "refused": [], "overlap": None, "calls": driver.rows}
    try:
        driver.call("kompas_acquire_session")
        driver.app = driver.call("kompas_connect", mode="launch", make_visible=False)["application_id"]
        model = os.path.join(run_dir, "korpus.m3d")
        imported = driver.call("kompas_import_step", application_id=driver.app, input_path=step,
                               desired_kind="part", target_path=model)
        facts["model"] = model
        for document in imported.get("created_document_ids") or []:
            driver.call("kompas_close_document", document_id=document, dirty_policy="discard",
                        operation_id=str(uuid.uuid4()))
        if not os.path.isfile(model):
            raise SystemExit("korpus-drawing: the import produced no .m3d at " + model)

        created = driver.call("kompas_create_document", application_id=driver.app, kind="drawing",
                              sheet_format="a2", sheet_orientation="landscape")
        driver.doc = created["id"]
        driver.rev = created.get("revision")
        views = driver.call("kompas_create_drawing_views", source_path=model, projections=["top"],
                            x=130, y=130, scale=1)
        base = [view for view in views.get("views") or [] if view.get("source_path")]
        if not base:
            raise SystemExit("korpus-drawing: no associative base view")
        facts["views"] = views.get("views") or []
        refs = {"end": base[0]["view_ref"]}
        base_top = float((base[0].get("contour_view_max") or [50.8, 50.8])[1])
        base_right = float((base[0].get("contour_view_max") or [50.8, 50.8])[0])
        base_levels = {"101.6": 0, "88.9": 1, "6.35": 2, "57.15": 3}
        for letter, trace, x, y in SECTIONS:
            section = driver.call("kompas_create_section_view", base_view_ref=refs["end"], mode="simple",
                                  kind="cut", trace_model=trace, look="right", x=x, y=y, scale=1)
            refs[letter] = section["section"]["view_ref"]
            facts["sections"].append({key: section["section"].get(key)
                                      for key in ("view_ref", "letter", "trace_view", "look_left")})

        for view, kind, p1, p2, pos, value, label in dimension_plan():
            args = {"view_ref": refs[view], "dimension_type": kind, "point1": list(p1) + [0.0],
                    "value_mm": value}
            if p2 is not None:
                args["point2"] = list(p2) + [0.0]
            # P4 is exercised on the section views. The base view gets positions derived from the P2
            # contour (10 + 7k above the top) because its NURBS gabarit is zero at add time.
            if view == "end" and label in base_levels:
                args["position"] = [0.0, round(base_top + 10.0 + (7.0 * base_levels[label]), 6), 0.0]
            elif view == "end" and label == "R1.52":
                args["position"] = [round(base_right + 30.0, 6), 31.43, 0.0]
            elif pos is not None and label in ('R1.52 А', '31.67', '12.54'):
                args["position"] = list(pos) + [0.0]
            try:
                driver.call("kompas_add_dimension", **args)
                facts["dimensions"] += 1
            except SystemExit as refusal:
                facts["refused"].append({"label": label, "why": str(refusal)[:300]})

        driver.call("kompas_set_title_block", cells=TITLE)
        driver.call("kompas_set_technical_demand", text=DEMAND)
        facts["overlap"] = driver.call("kompas_check_text_overlap")
        # INVARIANT: the Host may write only inside the run directory (its configured roots), so the
        # artifacts are produced there and copied to the report directory afterwards.
        facts["image"] = os.path.join(run_dir, "korpus.png")
        driver.call("kompas_export_image", format="png", long_side_px=1600,
                    save_path=facts["image"], return_image_content=False)
        drawing = os.path.join(run_dir, "korpus.cdw")
        driver.call("kompas_save_document", target_path=drawing)
        facts["drawing"] = drawing
        driver.call("kompas_release_session", operation_id=str(uuid.uuid4()))
    finally:
        driver.close()
    return facts


def table(verify, expected, facts=None):
    """Sheet element -> reproduced / not - why, from the reader's items and its dimension coverage."""
    rows = []
    reasons = {
        "sheet_format": "лист не А2",
        "sheet_orientation": "лист не альбомный",
        "scale": "вид не 1:1",
        "views_base": "ассоциативный вид по модели не прочитан",
        "views_sections": "разрез не построен или не прочитан",
        "title_name": "наименование в основной надписи не прочитано",
        "title_material": "материал в основной надписи не прочитан",
    }
    for item in verify.get("items") or []:
        reason = None if item["passed"] else reasons.get(item["id"], "не воспроизведено")
        if item["id"].startswith("technical_demand"):
            reason = None if item["passed"] else "текст технических требований не прочитан"
        rows.append({"element": item["id"], "reproduced": bool(item["passed"]), "reason": reason,
                     "expected": item.get("expected"), "read": item.get("read")})
    coverage = verify.get("dimensions") or {}
    found = [float(value) for value in coverage.get("found") or []]
    tolerance = float(coverage.get("tolerance_mm") or 0.0)

    def hit(number):
        return any(abs(float(number) - value) <= tolerance for value in found)

    for number in expected:
        rows.append({"element": "размер %s" % number, "reproduced": hit(number),
                     "reason": None if hit(number) else
                     "числа нет среди прочитанных размеров (допуск %s мм)" % tolerance})
    extra = [value for value in found if not any(abs(value - float(n)) <= tolerance for n in expected)]
    if extra:
        rows.append({"element": "размеры сверх эталона", "reproduced": True,
                     "reason": "на листе есть числа, которых нет в перечне эталона: %s" % extra})
    rows.append({"element": "буквы разрезов А-А, Б-Б, В-В", "reproduced": None,
                 "reason": "продукт не читает буквы линий разреза: ICutLine.Text только для чтения, "
                           "инструмента нет - разрезы посчитаны (3), а не прочитаны по буквам"})
    if facts is not None:
        overlap = facts.get("overlap") or {}
        pairs = overlap.get("overlaps") or []
        geometry = overlap.get("geometry_overlaps") or []
        texts = overlap.get("texts_checked") or 0
        if not texts:
            reason = "ни одной надписи не прочитано: чистота листа не доказана"
        elif pairs:
            reason = "наложений %d: %s" % (len(pairs), "; ".join(
                "%s и %s" % (pair.get("label_a"), pair.get("label_b")) for pair in pairs))
        else:
            reason = None
        rows.append({"element": OVERLAP_ELEMENT, "reproduced": not pairs if texts else None,
                     "reason": reason})
        if not texts:
            reason = "ни одной надписи не прочитано: размещение не доказано"
        elif geometry:
            reason = "нарушений %d: %s" % (len(geometry), "; ".join(
                "%s: %s (%s)" % (hit.get("kind"), hit.get("caption"), hit.get("geometry_kind"))
                for hit in geometry))
        else:
            reason = None
        rows.append({"element": PLACEMENT_ELEMENT,
                     "reproduced": not geometry if texts else None, "reason": reason})
    return rows


def reference_rows(rows):
    """The rows that ARE elements of the reference sheet: the overlap state is a property of the sheet,
    not an element the reference prints."""
    return [row for row in rows if row["element"] not in (OVERLAP_ELEMENT, PLACEMENT_ELEMENT)]


def render(facts, verify, expected):
    lines = ["# Корпус: чертёж из STEP - таблица элементов листа", "",
             "Источник - `%s`, лист - А2 альбомный, 1:1. Читатель - `bench-run.verify_drawing`."
             % os.path.basename(facts.get("step") or ""), "",
             "| Элемент листа | Воспроизведён | Причина |", "|---|---|---|"]
    rows = table(verify, expected, facts)
    for row in rows:
        mark = "нет" if row["reproduced"] is False else ("да" if row["reproduced"] else "не читается")
        lines.append("| %s | %s | %s |" % (row["element"], mark, row["reason"] or ""))
    elements = reference_rows(rows)
    good = sum(1 for row in elements if row["reproduced"] is True)
    bad = sum(1 for row in elements if row["reproduced"] is False)
    pairs = len(((facts or {}).get("overlap") or {}).get("overlaps") or [])
    geometry = len(((facts or {}).get("overlap") or {}).get("geometry_overlaps") or [])
    lines.extend(["", "Итог: воспроизведено %d, нет %d, не читается %d; наложений надписей %d, "
                      "нарушений P3 %d%s." % (
        good, bad, len(elements) - good - bad, pairs, geometry,
        "" if pairs == 0 and geometry == 0 else " (есть нарушения)"), ""])
    return "\n".join(lines)


def report(facts, verify, expected, out):
    with open(os.path.join(out, "korpus-drawing.json"), "w", encoding="utf-8", newline="\n") as handle:
        json.dump({"facts": facts, "verify": verify, "table": table(verify, expected, facts)}, handle,
                  ensure_ascii=False, indent=1)
        handle.write("\n")
    text = render(facts, verify, expected)
    with open(os.path.join(out, "korpus-drawing.md"), "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text + "\n")
    print(text)


def run(args):
    out = os.path.abspath(args.out)
    os.makedirs(out, exist_ok=True)
    step = os.path.abspath(args.step)
    if not os.path.isfile(step):
        raise SystemExit("korpus-drawing: no STEP at " + step)
    run_dir = os.path.join(out, "run")
    os.makedirs(run_dir, exist_ok=True)
    local_step = os.path.join(run_dir, os.path.basename(step))
    shutil.copy2(step, local_step)
    facts = draw(run_dir, args.host, local_step)
    task = json.load(open(TASK, encoding="utf-8-sig"))
    expected = [float(value) for value in task["verify"]["dimensions"]]
    if not facts.get("drawing"):
        raise SystemExit("korpus-drawing: the drawing was not saved")
    verify = bench().verify_drawing(run_dir, task, args.host, export=facts["drawing"],
                                    scratch=os.path.join(out, "verify"))
    artifacts = {}
    for key in ("drawing", "image"):
        source = facts.get(key)
        if source and os.path.isfile(source):
            target = os.path.join(out, os.path.basename(source))
            shutil.copy2(source, target)
            artifacts[key] = target
            facts[key] = target
    report(facts, verify, expected, out)
    print("чертёж=%s изображение=%s" % (artifacts.get("drawing"), artifacts.get("image")))
    bad = [row for row in reference_rows(table(verify, expected, facts)) if row["reproduced"] is False]
    pairs = len((facts.get("overlap") or {}).get("overlaps") or [])
    geometry = len((facts.get("overlap") or {}).get("geometry_overlaps") or [])
    print("verdict=%s элементов_эталона_не_воспроизведено=%d наложений=%d нарушений_P3=%d" % (
        verify.get("verdict"), len(bad), pairs, geometry))
    return 0 if verify.get("verdict") == "pass" and not bad and not geometry else 1


def self_test():
    """The table says "not reproduced" for a missing number and keeps the reader's items, without COM."""
    read = {"items": [
        {"id": "sheet_format", "passed": True, "expected": "a2", "read": "a2"},
        {"id": "views_sections", "passed": False, "expected": 3, "read": 2},
        {"id": "title_name", "passed": True, "expected": "Корпус", "read": "Корпус"},
        {"id": "technical_demand_1", "passed": True, "expected": "радиусы", "read": "радиусы"},
    ], "dimensions": {"expected": 2, "matched": 1, "missing": [63.5], "found": [41.91],
                      "tolerance_mm": 0.05}}
    rows = table(read, [63.5, 41.91])
    problems = []
    by_element = {row["element"]: row for row in rows}
    if by_element.get("размер 63.5", {}).get("reproduced") is not False:
        problems.append("missing dimension is not reported as not reproduced")
    if by_element.get("размер 41.91", {}).get("reproduced") is not True:
        problems.append("found dimension is not reported as reproduced")
    if by_element.get("views_sections", {}).get("reason") is None:
        problems.append("failed view has no reason")
    if by_element.get("sheet_format", {}).get("reason") is not None:
        problems.append("passed item carries a reason")
    if len([row for row in rows if row["reproduced"] is None]) != 1:
        problems.append("the unreadable cut letters are not named exactly once")
    clean = {row["element"]: row for row in table(read, [63.5, 41.91], {"overlap": {
        "texts_checked": 30, "overlaps": []}})}
    if clean.get(OVERLAP_ELEMENT, {}).get("reproduced") is not True:
        problems.append("a clean sheet with read texts is not reported as clean")
    blind = {row["element"]: row for row in table(read, [63.5], {"overlap": {"texts_checked": 0}})}
    if blind.get(OVERLAP_ELEMENT, {}).get("reproduced") is not None:
        problems.append("zero read texts is not reported as unproven instead of clean")
    dirty = {row["element"]: row for row in table(read, [63.5], {"overlap": {
        "texts_checked": 30, "overlaps": [{"label_a": "101,6", "label_b": "88,9"}]}})}
    if dirty.get(OVERLAP_ELEMENT, {}).get("reproduced") is not False:
        problems.append("named overlaps are not reported as not reproduced")
    placement = {row["element"]: row for row in table(read, [63.5], {"overlap": {
        "texts_checked": 30, "overlaps": [], "geometry_overlaps": [
            {"kind": "caption_on_geometry", "caption": "60", "geometry_kind": "circle"}]}})}
    if placement.get(PLACEMENT_ELEMENT, {}).get("reproduced") is not False:
        problems.append("a named P3 violation is not reported as not reproduced")
    task = json.load(open(TASK, encoding="utf-8-sig"))
    if "dimensions" not in (task.get("verify") or {}):
        problems.append("task has no reference dimension list")
    print("self-test: %s" % ("OK" if not problems else "; ".join(problems)))
    return 0 if not problems else 1


def main(argv):
    parser = argparse.ArgumentParser(description="Чертёж Корпуса из STEP и таблица элементов листа.")
    parser.add_argument("--host", default=os.path.join(
        ROOT, "src", "KompasMcp.Host", "bin", "x64", "Release", "net10.0-windows"),
        help="каталог с KompasMcp.Host.exe")
    parser.add_argument("--step", default=DEFAULT_STEP, help="STEP эталона в миллиметрах")
    parser.add_argument("--out", default=os.path.join(ROOT, "scratch", "korpus-drawing"),
                        help="каталог чертежа и отчёта")
    parser.add_argument("--self-test", action="store_true", help="проверить таблицу без КОМПАС")
    args = parser.parse_args(argv)
    return self_test() if args.self_test else run(args)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
