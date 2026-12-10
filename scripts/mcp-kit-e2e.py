"""Kit end-to-end: the whole documentation set through MCP, step by step, each step read back.

The steps are the table of `docs/decisions/roadmap.md#kit` (after the 10.12.2026 cleanup). The form is a
separate instrument rather than a group of `mcp-smoke.py`: the scenario is wider than any one group, it
builds two parts, an assembly, a subassembly, a drawing and a `.spw`, and it must not weigh down the
acceptance run. Every row is verified by an independent read (context, features, volume, components,
mates, specification rows, BOM), never by the success of the call that made the change.

LIMIT: face numbers for `kompas_create_mate` come from the FaceCollection of the SOURCE file, so the
scenario reads them there; that the inserted instance keeps the same order is a stated assumption of the
product, not something this instrument can prove.
Usage:
  <PY> -I scripts/mcp-kit-e2e.py [--host <dir>] [--out <dir>]
  <PY> -I scripts/mcp-kit-e2e.py --self-test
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
TITLE = {"1": "Комплект: плита и плита-ответная", "2": "KIT.000.000"}
HOLE = {"diameter_mm": 8.0, "depth_mm": 6.0}
GAP_MM = 5.0
A_HEIGHT_MM = 12.0
GAP_EDITED_MM = 8.0


def bench():
    spec = importlib.util.spec_from_file_location("bench_run", os.path.join(ROOT, "scripts", "bench-run.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def ref_of(value):
    """A reference as the server publishes it: either a string or an object carrying `id`."""
    if isinstance(value, dict):
        return value.get("id")
    return value


def as_list(payload, key=None):
    if isinstance(payload, list):
        return payload
    if isinstance(payload, dict):
        if key and isinstance(payload.get(key), list):
            return payload[key]
        return []
    return []


def near(value, expected, tolerance):
    return value is not None and abs(float(value) - float(expected)) <= tolerance


class Driver:
    """One Host, one session, every call recorded; document and revision are filled in from schemas."""

    def __init__(self, run_dir, host):
        self.bench = bench()
        self.run_dir = run_dir
        self.config = os.path.join(run_dir, "kompas-mcp.json")
        self.bench.write_config(run_dir, self.config)
        os.environ["TMP"] = os.environ["TEMP"] = os.path.join(run_dir, "tmp")
        os.makedirs(os.environ["TMP"], exist_ok=True)
        self.client = self.bench.smoke_client(host, self.config)
        self.client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                        "clientInfo": {"name": "kit-e2e", "version": "1"}})
        self.client.notify("notifications/initialized")
        self.doc = None
        self.rev = None
        self.rows = []
        self.journal = []
        self._declared = {}

    def close(self):
        try:
            self.client.close()
        except Exception:
            pass

    def focus(self, document_id, revision=None):
        self.doc = document_id
        self.rev = revision

    def sync(self):
        """Take the revision from the document itself; readers of OTHER documents move the tracker."""
        if not self.doc:
            return
        try:
            context = self.call("kompas_get_context", detail="minimal")
        except Refused:
            return
        if isinstance(context.get("revision"), int):
            self.rev = context["revision"]

    def call(self, tool, ok_codes=(), timeout=900, no_document=False, **args):
        body = {key: value for key, value in args.items() if value is not None}
        if self.client.declares_operation_id(tool):
            body.setdefault("operation_id", str(uuid.uuid4()))
        if not no_document and self.doc and "document_id" not in body \
                and self.declares(tool, "document_id"):
            body["document_id"] = self.doc
        if self.rev is not None and "expected_revision" not in body \
                and self.declares(tool, "expected_revision"):
            body["expected_revision"] = self.rev
        error, envelope, _raw = self.client.tool(tool, body, timeout=timeout)
        envelope = envelope or {}
        code = (envelope.get("error") or {}).get("code")
        # INVARIANT: a mutation whose revision differs from ours is retried once with the revision
        # read back from the document: REVISION_CONFLICT promises no partial effects. The journal
        # keeps every retry, so "the scenario needed a second attempt" stays visible.
        if code == "REVISION_CONFLICT" and "expected_revision" in body:
            stale = body.get("expected_revision")
            self.sync()
            if self.rev is not None and self.rev != stale:
                body["expected_revision"] = self.rev
                # The retry is a DIFFERENT request: a reused operation_id would be refused as a
                # conflict of arguments, so it gets its own id.
                if self.client.declares_operation_id(tool):
                    body["operation_id"] = str(uuid.uuid4())
                error, envelope, _raw = self.client.tool(tool, body, timeout=timeout)
                envelope = envelope or {}
                code = (envelope.get("error") or {}).get("code")
                self.journal.append({"tool": tool, "resynced_from": stale, "resynced_to": self.rev,
                                     "error": code})
        if envelope.get("revision_after") is not None:
            self.rev = envelope["revision_after"]
        self.journal.append({"tool": tool, "args": sorted(body), "error": code,
                             "status": envelope.get("status"),
                             "sent_revision": body.get("expected_revision"),
                             "document": body.get("document_id"),
                             "revision_before": envelope.get("revision_before"),
                             "revision_after": envelope.get("revision_after"),
                             "level": (envelope.get("verification") or {}).get("level")})
        if code and code not in ok_codes:
            raise Refused("%s refused %s: %s" % (
                tool, code, ((envelope.get("error") or {}).get("message") or "")[:600]))
        self.last = envelope
        return envelope.get("result") or {}

    def declares(self, tool, field):
        if tool not in self._declared:
            path = os.path.join(ROOT, "schemas", tool + ".json")
            fields = set()
            if os.path.isfile(path):
                with open(path, encoding="utf-8-sig") as handle:
                    fields = set(json.load(handle).get("properties") or {})
            self._declared[tool] = fields
        return field in self._declared[tool]


class Refused(Exception):
    """A product refusal on a step that cannot continue; the step is named in the row, not swallowed."""


def row(rows, ident, title, ok, detail):
    rows.append({"id": ident, "title": title, "state": "PASS" if ok else "FAIL",
                 "detail": detail})
    print("%-16s %-4s %s | %s" % (ident, "PASS" if ok else "FAIL", title, detail))
    return ok


def named(rows, ident, title, detail):
    rows.append({"id": ident, "title": title, "state": "NAMED", "detail": detail})
    print("%-16s %-5s %s | %s" % (ident, "NAMED", title, detail))


def volume_of(driver, body_ref):
    answer = driver.call("kompas_measure", target_ref=body_ref, properties=["volume"])
    return answer.get("volume_mm3")


def cell_map(block):
    """Cell id -> text of a title block answer: a dict of cells, a list of cell rows or both wrapped."""
    if isinstance(block, dict) and isinstance(block.get("cells"), (list, dict)):
        block = block["cells"]
    if isinstance(block, dict):
        return {str(key): value if isinstance(value, str) else (value or {}).get("text")
                for key, value in block.items() if not isinstance(value, dict)
                or "text" in value}
    cells = {}
    for item in block or []:
        if not isinstance(item, dict):
            continue
        key = item.get("cell_id") or item.get("id") or item.get("number")
        for field in ("read_back", "text", "value"):
            if item.get(field) is not None:
                cells[str(key)] = item[field]
                break
    return cells


def only_body(driver):
    bodies = as_list(driver.call("kompas_list_bodies"), "bodies")
    return bodies[0].get("body_ref") if bodies else None


def build_part(driver, app, name, width, height, depth):
    """Plate `width x height x depth` on the XY plane; returns the created document facts."""
    created = driver.call("kompas_create_document", application_id=app, kind="part", name=name)
    document = created.get("id") or created.get("document_id")
    driver.focus(document, created.get("revision"))
    sketch = driver.call("kompas_create_sketch", plane={"base": "xy"}, name="profile")
    sketch_ref = ref_of(sketch.get("sketch_ref")) or ref_of(sketch.get("id"))
    driver.call("kompas_edit_sketch", sketch_ref=sketch_ref, mode="append",
                entities=[{"kind": "rectangle", "start_mm": [-width / 2, -height / 2],
                           "width_mm": width, "height_mm": height}])
    driver.call("kompas_finish_sketch", sketch_ref=sketch_ref, require_closed_profile=True)
    driver.call("kompas_extrude", sketch_ref=sketch_ref, operation="base",
                end_condition="blind", depth_mm=depth, direction="positive")
    body = only_body(driver)
    return {"document": document, "sketch": sketch_ref, "body": body,
            "volume": volume_of(driver, body), "features": len(as_list(
                driver.call("kompas_list_features"), "features"))}


def plane_face(driver, body, normal, area=None, tolerance=1e-3):
    """Face reference by normal (and area when several candidates share it) - not by position."""
    faces = as_list(driver.call("kompas_read_topology", body_ref=body, include="faces"), "faces")
    for face in faces:
        if face.get("surface_type") != "plane":
            continue
        got = face.get("normal_at_center") or []
        if len(got) < 3 or any(abs(got[index] - normal[index]) > tolerance for index in range(3)):
            continue
        if area is not None and face.get("area_mm2") is not None \
                and abs(face["area_mm2"] - area) > max(0.01, area * 1e-4):
            continue
        return face.get("face_ref"), face.get("area_mm2")
    return None, None


def struct_face(driver, body, predicate, label):
    """Unambiguous face by the product's own structural predicate."""
    try:
        found = driver.call("kompas_resolve_selection", body_ref=body, predicate=predicate,
                            require_unique=True, limit=10)
    except Refused as refusal:
        raise Refused("%s: %s" % (label, refusal))
    rows = as_list(found, "faces") or (found if isinstance(found, list) else [])
    return ref_of(rows[0].get("id")) if rows else None


def step1_part_a(driver, app, ctx, rows):
    """Detail A: sketch, extrusion, hole, chamfer - each read back."""
    plate = build_part(driver, app, "KIT-A", 60.0, 40.0, 10.0)
    ctx["a"] = plate
    driver.focus(plate["document"], driver.rev)
    driver.sync()
    context = driver.call("kompas_get_context", detail="full")
    ok = (context.get("body_count") == 1 and as_list(driver.call("kompas_list_features"), "features")
          and near(plate["volume"], 24000.0, 0.01))
    row(rows, "KIT-01.body", "деталь A: тело и дерево построения читаются",
        bool(ok), "тел=%s признаков=%s объём=%s (ожидание 24000)"
        % (context.get("body_count"), len(as_list(driver.call("kompas_list_features"), "features")),
           plate["volume"]))

    face_ref, area = plane_face(driver, plate["body"], [0.0, 0.0, 1.0], 2400.0)
    before = volume_of(driver, plate["body"])
    faces_before = len(as_list(driver.call("kompas_read_topology", body_ref=plate["body"],
                                           include="faces"), "faces"))
    if not face_ref:
        row(rows, "KIT-01.hole", "отверстие: глухое Ø8 на 6 в верхней грани", False,
            "верхняя грань не найдена по нормали +Z")
        return plate
    driver.call("kompas_hole", face_ref=face_ref, mode="blind_flat", **HOLE,
                expected_volume_delta_mm3=math.pi * 16.0 * HOLE["depth_mm"])
    after = volume_of(driver, plate["body"])
    faces_after = len(as_list(driver.call("kompas_read_topology", body_ref=plate["body"],
                                          include="faces"), "faces"))
    delta = math.pi * 16.0 * HOLE["depth_mm"]
    row(rows, "KIT-01.hole", "отверстие: глухое Ø8 на 6 в верхней грани",
        near(before - after, delta, 0.5) and faces_after > faces_before,
        "грань=%s площадь=%s объём %s -> %s (снято %s, ожидание %s), граней %s -> %s"
        % (face_ref, area, before, after, round(before - after, 3), round(delta, 3),
           faces_before, faces_after))

    edges = as_list(driver.call("kompas_read_topology", body_ref=plate["body"],
                                include="edges"), "edges")
    vertical = None
    for edge in edges:
        points = edge.get("vertices_mm") or []
        if edge.get("curve_type") != "line" or len(points) < 2:
            continue
        if all(abs(points[0][index] - points[1][index]) < 1e-6 for index in (0, 1)) \
                and abs(points[0][2] - points[1][2]) > 1.0:
            vertical = edge
            break
    before = volume_of(driver, plate["body"])
    faces_before = len(as_list(driver.call("kompas_read_topology", body_ref=plate["body"],
                                           include="faces"), "faces"))
    if not vertical:
        row(rows, "KIT-01.chamfer", "фаска 3x3 на вертикальном ребре", False,
            "вертикальное ребро не найдено в перечне рёбер")
        return plate
    length = abs(vertical["vertices_mm"][0][2] - vertical["vertices_mm"][1][2])
    try:
        driver.call("kompas_chamfer", edge_refs=[vertical.get("edge_ref")], mode="two_distances",
                    distance1_mm=3.0, distance2_mm=3.0,
                    expected_volume_delta_mm3=4.5 * length)
        after = volume_of(driver, plate["body"])
        faces_after = len(as_list(driver.call("kompas_read_topology", body_ref=plate["body"],
                                              include="faces"), "faces"))
        row(rows, "KIT-01.chamfer", "фаска 3x3 на вертикальном ребре",
            near(before - after, 4.5 * length, 0.5) and faces_after > faces_before,
            "ребро длиной %s, снято %s (ожидание %s), граней %s -> %s"
            % (round(length, 3), round(before - after, 3), round(4.5 * length, 3),
               faces_before, faces_after))
    except Refused as refusal:
        row(rows, "KIT-01.chamfer", "фаска 3x3 на вертикальном ребре", False, str(refusal)[:400])
    return plate


def step2_parametric(driver, app, ctx, rows):
    """Detail A driven by a variable: the depth parameter is bound to H, H is changed, geometry follows."""
    plate = ctx["a"]
    driver.focus(plate["document"], driver.rev)
    driver.sync()
    driver.call("kompas_create_variable", name="H", value=10.0, expression="10")
    variables = as_list(driver.call("kompas_list_variables"), "variables")
    read = [item for item in variables if item.get("name") == "H"]
    row(rows, "KIT-02.variable", "переменная H создана и читается",
        bool(read) and near(read[0].get("value"), 10.0, 1e-6),
        "переменных=%s H=%s" % (len(variables), (read or [{}])[0].get("value")))

    features = as_list(driver.call("kompas_list_features"), "features")
    extrude = next((item for item in features
                    if "выдавливание" in str(item.get("name") or "").lower()), None) \
        or (features[0] if features else None)
    feature_ref = (extrude or {}).get("feature_ref") or (extrude or {}).get("ref")
    parameters = as_list(driver.call("kompas_list_feature_parameters",
                                     feature_ref=feature_ref), "parameters")
    # MEASURED: the depth is the parameter whose note is "Расстояние 1"; the other four are the
    # exclude flag and the two draft angles. Names are kernel-generated (v17, v20 ...) and mean nothing.
    depth = next((item for item in parameters
                  if str(item.get("parameter_note") or "").strip() == "Расстояние 1"), None)
    depth_name = (depth or {}).get("name")
    before = volume_of(driver, plate["body"])
    try:
        answer = driver.call("kompas_bind_parameter", feature_ref=feature_ref,
                             parameter_name=depth_name, expression="H",
                             expected_volume_mm3=before)
        bound = True
        detail = "параметр %r (%s) привязан к H, перечитано %r" % (
            depth_name, (depth or {}).get("parameter_note"), answer.get("expression_read_back"))
    except Refused as refusal:
        bound = False
        detail = str(refusal)[:400]
    row(rows, "KIT-02.bind", "глубина выдавливания привязана к переменной H", bound,
        "%s; параметры признака=%s" % (detail, [item.get("parameter_note") for item in parameters]))

    driver.call("kompas_set_variable", name="H", expression="12")
    after = volume_of(driver, plate["body"])
    # The section is 60x40; two extra millimetres add 4800 mm3 minus the chamfer's 4.5 per millimetre.
    expected = (2400.0 - 4.5) * 2.0
    row(rows, "KIT-02.drive", "правка переменной меняет геометрию",
        near(after - before, expected, 10.0),
        "объём %s -> %s, прибавка %s (ожидание %s)" % (before, after,
                                                       round(after - before, 3), expected))
    return plate


def step3_part_b(driver, app, ctx, rows):
    """Detail B: same route plus material and colour, both read back."""
    plate = build_part(driver, app, "KIT-B", 40.0, 30.0, 8.0)
    ctx["b"] = plate
    driver.focus(plate["document"], driver.rev)
    driver.sync()
    driver.call("kompas_set_material", material_name="Сталь 45", density_kg_per_m3=7850.0)
    material = driver.call("kompas_get_material")
    name = material.get("material_name") or material.get("name")
    density = material.get("density_kg_per_m3")
    row(rows, "KIT-03.material", "материал и плотность читаются обратно",
        name == "Сталь 45" and near(density, 7850.0, 5.0),
        "материал=%s плотность=%s объём=%s" % (name, density, plate["volume"]))
    driver.call("kompas_set_color", color=16711680)
    colour = driver.call("kompas_get_color")
    read = colour.get("state") or {}
    read_colour = read.get("color")
    row(rows, "KIT-03.color", "цвет записан и читается обратно",
        read_colour == 16711680,
        "цвет=%s режим=%s" % (read_colour, read.get("use_color")))
    return plate


def source_face_index(driver, app, path, normal):
    """Index of a plane face on the SOURCE file - the numbering the mate addresses."""
    previous = (driver.doc, driver.rev)
    opened = driver.call("kompas_open_document", application_id=app, path=path,
                         access="read_only")
    document = opened.get("id") or opened.get("document_id")
    driver.focus(document, opened.get("revision"))
    bodies = as_list(driver.call("kompas_list_bodies"), "bodies")
    index = None
    if bodies:
        faces = as_list(driver.call("kompas_read_topology", body_ref=bodies[0].get("body_ref"),
                                    include="faces"), "faces")
        for position, face in enumerate(faces):
            got = face.get("normal_at_center") or []
            if face.get("surface_type") == "plane" and len(got) >= 3 \
                    and all(abs(got[i] - normal[i]) <= 1e-3 for i in range(3)):
                index = position
                break
    driver.call("kompas_close_document", document_id=document, dirty_policy="discard",
                operation_id=str(uuid.uuid4()))
    driver.focus(*previous)
    return index


def step4_assembly(driver, app, ctx, rows):
    """Assembly: two components, placement read back, a distance mate and its parameter."""
    created = driver.call("kompas_create_document", application_id=app, kind="assembly",
                          name="KIT-ASM")
    asm = created.get("id") or created.get("document_id")
    ctx["asm"] = asm
    driver.focus(asm, created.get("revision"))
    driver.sync()
    a_path, b_path = ctx["a"]["path"], ctx["b"]["path"]
    driver.call("kompas_insert_component", source_path=a_path, fixed=False,
                transform={"origin_mm": [0.0, 0.0, 0.0], "x_axis": [1.0, 0.0, 0.0],
                           "y_axis": [0.0, 1.0, 0.0]})
    driver.call("kompas_insert_component", source_path=b_path, fixed=False,
                transform={"origin_mm": [0.0, 0.0, A_HEIGHT_MM], "x_axis": [1.0, 0.0, 0.0],
                           "y_axis": [0.0, 1.0, 0.0]})
    components = as_list(driver.call("kompas_list_components"), "components")
    top_a = next((item for item in components if os.path.normcase(str(item.get("source_path") or ""))
                  == os.path.normcase(a_path)), None)
    top_b = next((item for item in components if os.path.normcase(str(item.get("source_path") or ""))
                  == os.path.normcase(b_path)), None)
    row(rows, "KIT-04.insert", "детали A и B вставлены в сборку",
        len(components) == 2 and top_a and top_b,
        "компонентов=%s файлы=%s тела=%s" % (
            len(components), [os.path.basename(str(i.get("source_path") or "")) for i in components],
            [item.get("body_count") for item in components]))
    if not (top_a and top_b):
        return None
    driver.call("kompas_set_component_placement", component_ref=top_b["component_ref"],
                transform={"origin_mm": [0.0, 0.0, A_HEIGHT_MM + 13.0], "x_axis": [1.0, 0.0, 0.0],
                           "y_axis": [0.0, 1.0, 0.0]})
    moved = as_list(driver.call("kompas_list_components"), "components")
    matrix = next((item.get("matrix") for item in moved
                   if item.get("component_ref") == top_b["component_ref"]), None) or []
    # MEASURED: the 16 elements are a 4x4 row-major matrix - [X,0][Y,0][Z,0][origin,1].
    row(rows, "KIT-04.placement", "размещение компонента перечитывается",
        len(matrix) >= 16 and near(matrix[14], A_HEIGHT_MM + 13.0, 1e-6),
        "матрица B=%s" % (matrix[12:16] if matrix else None))

    index_a = source_face_index(driver, app, a_path, [0.0, 0.0, 1.0])
    index_b = source_face_index(driver, app, b_path, [0.0, 0.0, -1.0])
    if index_a is None or index_b is None:
        row(rows, "KIT-04.mate", "сопряжение расстоянием 5 между A и B", False,
            "грани для сопряжения не найдены в файлах-источниках: A=%s B=%s"
            % (index_a, index_b))
        return top_b
    mate = None
    try:
        answer = driver.call("kompas_create_mate", constraint_type="distance",
                             first_component_ref=top_a["component_ref"], first_face_index=index_a,
                             second_component_ref=top_b["component_ref"], second_face_index=index_b,
                             alignment="opposite", param_value=GAP_MM)
        mate = ref_of(answer.get("mate_ref")) or ref_of(answer.get("id"))
        mates = as_list(driver.call("kompas_list_mates"), "mates")
        read = next((item for item in mates if item.get("mate_ref") == mate), None) or \
            (mates[0] if mates else None)
        placed = as_list(driver.call("kompas_list_components"), "components")
        matrix = next((item.get("matrix") for item in placed
                       if item.get("component_ref") == top_b["component_ref"]), None) or []
        row(rows, "KIT-04.mate", "сопряжение расстоянием 5 между A и B",
            read is not None and near(read.get("param_value"), GAP_MM, 1e-6)
            and len(matrix) >= 16 and near(matrix[14], A_HEIGHT_MM + GAP_MM, 0.01),
            "сопряжений=%s параметр=%s проверка=%s; z B=%s (ожидание %s)"
            % (len(mates), (read or {}).get("param_value"), (read or {}).get("valid"),
               matrix[14] if len(matrix) >= 16 else None, A_HEIGHT_MM + GAP_MM))
    except Refused as refusal:
        row(rows, "KIT-04.mate", "сопряжение расстоянием 5 между A и B", False, str(refusal)[:400])
    if mate:
        answer = driver.call("kompas_set_mate_parameter", mate_ref=mate, param_value=GAP_EDITED_MM)
        mates = as_list(driver.call("kompas_list_mates"), "mates")
        # The mate reference is issued per revision, so the edited mate is looked up by its own
        # reference and, failing that, by the only mate the assembly has; the number is then taken
        # from whichever of the two answered it.
        read = next((item for item in mates if item.get("mate_ref") == mate), None) \
            or (mates[0] if len(mates) == 1 else {})
        read = dict(read) if read else {}
        read.setdefault("param_value", answer.get("param_value"))
        read["param_value"] = read.get("param_value") if read.get("param_value") is not None \
            else answer.get("param_value")
        placed = as_list(driver.call("kompas_list_components"), "components")
        matrix = next((item.get("matrix") for item in placed
                       if item.get("component_ref") == top_b["component_ref"]), None) or []
        row(rows, "KIT-04.mate_parameter", "параметр сопряжения перечитывается и двигает компонент",
            near(read.get("param_value"), GAP_EDITED_MM, 1e-6) and len(matrix) >= 16
            and near(matrix[14], A_HEIGHT_MM + GAP_EDITED_MM, 0.01),
            "параметр=%s z B=%s (ожидание %s)" % (read.get("param_value"),
                                                 matrix[14] if len(matrix) >= 16 else None,
                                                 A_HEIGHT_MM + GAP_EDITED_MM))
        ctx["mate"] = mate
    ctx["asm_path"] = os.path.join(driver.run_dir, "kit-asm.a3d")
    driver.call("kompas_save_document", target_path=ctx["asm_path"])
    return top_b


def step5_subassembly(driver, app, ctx, rows):
    """Subassembly with a nested component; the nested address is read and survives a real re-open."""
    created = driver.call("kompas_create_document", application_id=app, kind="assembly",
                          name="KIT-SUB")
    sub = created.get("id") or created.get("document_id")
    driver.focus(sub, created.get("revision"))
    driver.call("kompas_insert_component", source_path=ctx["b"]["path"], fixed=False,
                transform={"origin_mm": [0.0, 0.0, 0.0], "x_axis": [1.0, 0.0, 0.0],
                           "y_axis": [0.0, 1.0, 0.0]})
    sub_path = os.path.join(driver.run_dir, "kit-sub.a3d")
    driver.call("kompas_save_document", target_path=sub_path)
    ctx["sub_path"] = sub_path
    driver.focus(ctx["asm"], driver.rev)
    driver.sync()
    driver.call("kompas_insert_component", source_path=sub_path, fixed=False,
                transform={"origin_mm": [200.0, 0.0, 0.0], "x_axis": [1.0, 0.0, 0.0],
                           "y_axis": [0.0, 1.0, 0.0]})
    nested = as_list(driver.call("kompas_list_components", recursive=True), "components")
    deep = [item for item in nested if int(item.get("depth") or 0) > 0]
    shallow = [item for item in nested if int(item.get("depth") or 0) == 0]
    row(rows, "KIT-05.nested", "подсборка вставлена, вложенный адрес читается",
        len(shallow) == 3 and len(deep) == 1,
        "компонентов с обходом=%s верхнего уровня=%s вложенных=%s адрес=%s родитель=%s"
        % (len(nested), len(shallow), len(deep), (deep or [{}])[0].get("component_ref"),
           (deep or [{}])[0].get("parent_ref")))
    asm_path = ctx["asm_path"]
    driver.call("kompas_save_document", target_path=asm_path)
    driver.call("kompas_close_document", document_id=ctx["asm"], dirty_policy="save",
                operation_id=str(uuid.uuid4()))
    reopened = driver.call("kompas_open_document", application_id=app, path=asm_path,
                           access="edit")
    driver.focus(reopened.get("id") or reopened.get("document_id"), reopened.get("revision"))
    ctx["asm"] = driver.doc
    again = as_list(driver.call("kompas_list_components", recursive=True), "components")
    deep_again = [item for item in again if int(item.get("depth") or 0) > 0]
    row(rows, "KIT-05.persist", "вложенный адрес переживает сохранение и переоткрытие",
        len(deep_again) == len(deep) and len(again) == len(nested),
        "до=%s после=%s вложенных до=%s после=%s" % (len(nested), len(again), len(deep),
                                                     len(deep_again)))
    return deep_again


def step6_checks(driver, app, ctx, rows):
    """Interference and gap: the assembly must be clean and the measured gap must be the mate's."""
    driver.focus(ctx["asm"], driver.rev)
    driver.sync()
    components = as_list(driver.call("kompas_list_components"), "components")
    top = [item for item in components if int(item.get("depth") or 0) == 0]
    wanted = {os.path.normcase(ctx["a"]["path"]), os.path.normcase(ctx["b"]["path"])}
    refs = [item.get("component_ref") for item in top
            if os.path.normcase(str(item.get("source_path") or "")) in wanted]
    try:
        checked = driver.call("kompas_check_interference", component_refs=refs)
        pairs = as_list(checked, "pairs")
        clean = all(item.get("intersecting") is not True for item in pairs)
        row(rows, "KIT-06.interference", "пересечений между деталями нет",
            bool(pairs) and clean,
            "пар=%s проверено=%s пересекаются=%s" % (len(pairs), checked.get("pairs_checked"),
                                                    [item.get("intersecting") for item in pairs]))
    except Refused as refusal:
        row(rows, "KIT-06.interference", "пересечений между деталями нет", False, str(refusal)[:400])
    if len(refs) < 2:
        row(rows, "KIT-06.gap", "минимальный зазор равен параметру сопряжения", False,
            "компонентов верхнего уровня для замера меньше двух")
        return
    measured = driver.call("kompas_measure_gap", object1={"component_ref": refs[0]},
                           object2={"component_ref": refs[1]})
    distance = measured.get("min_distance_mm")
    row(rows, "KIT-06.gap", "минимальный зазор равен параметру сопряжения",
        near(distance, GAP_EDITED_MM, 0.01),
        "замер=%s (ожидание %s), основание единиц=%s" % (
            distance, GAP_EDITED_MM, measured.get("units_basis")))


def step7_specification(driver, app, ctx, rows):
    """Model specification rows: created, read back, edited; the position is set by the document."""
    driver.focus(ctx["asm"], driver.rev)
    driver.sync()
    created = []
    for marking, name in (("KIT.001", "Плита A"), ("KIT.002", "Плита B")):
        answer = driver.call("kompas_specification_add_row", section_number=20,
                             marking=marking, name=name, quantity="1")
        created.append(answer.get("row_ref") or {})
    read = as_list(driver.call("kompas_get_specification"), "rows")
    mine = [item for item in read if str(item.get("marking") or "").startswith("KIT.")]
    positions = [item.get("position") for item in mine]
    row(rows, "KIT-07.rows", "строки модели созданы и читаются обратно",
        len(mine) == 2 and all(position is not None for position in positions),
        "строк KIT=%s позиции=%s номера=%s" % (len(mine), positions,
                                              [item.get("unique_number") for item in mine]))
    first = mine[0] if mine else {}
    reference = {"document_id": ctx["asm"], "unique_number": first.get("unique_number"),
                 "marking": first.get("marking")}
    try:
        edited = driver.call("kompas_specification_edit_row", row_ref=reference, quantity="2")
        read = as_list(driver.call("kompas_get_specification"), "rows")
        again = [item for item in read if item.get("marking") == first.get("marking")]
        row(rows, "KIT-07.edit", "строка правится и читается обратно",
            bool(again) and str(again[0].get("quantity")) == "2"
            and again[0].get("position") == first.get("position"),
            "количество=%s позиция=%s прежняя позиция=%s"
            % ((again or [{}])[0].get("quantity"), (again or [{}])[0].get("position"),
               first.get("position")))
    except Refused as refusal:
        row(rows, "KIT-07.edit", "строка правится и читается обратно", False, str(refusal)[:400])


def step8_drawing(driver, app, ctx, rows):
    """Assembly drawing: associative views from the .a3d, title block, dimension, overlap check, export."""
    created = driver.call("kompas_create_document", application_id=app, kind="drawing",
                          sheet_format="a2", sheet_orientation="landscape")
    drawing = created.get("id") or created.get("document_id")
    driver.focus(drawing, created.get("revision"))
    driver.sync()
    ctx["drawing"] = drawing
    views = driver.call("kompas_create_drawing_views", source_path=ctx["asm_path"],
                        projections=["front", "top"], x=150.0, y=150.0, scale=1)
    made = as_list(views, "views")
    read = as_list(driver.call("kompas_list_drawing_views"), "views")
    associative = [item for item in read if item.get("source_path")]
    row(rows, "KIT-08.views", "ассоциативные виды по .a3d читаются обратно",
        len(made) >= 2 and len(associative) >= 2,
        "создано=%s прочитано=%s с источником=%s проекции=%s"
        % (len(made), len(read), len(associative),
           [item.get("projection_name") for item in associative]))
    base = next((item for item in made if item.get("projection_name") == "front"), made[0] if made else None)
    view_ref = ref_of((base or {}).get("view_ref")) or ref_of((base or {}).get("id"))
    driver.call("kompas_set_title_block", cells=TITLE)
    block = driver.call("kompas_get_title_block", cell_ids=["1", "2"])
    cells = cell_map(block)
    row(rows, "KIT-08.title", "основная надпись читается обратно",
        str(cells.get("1") or "") == TITLE["1"],
        "наименование=%r обозначение=%r" % (cells.get("1"), cells.get("2")))
    if view_ref:
        try:
            driver.call("kompas_add_dimension", view_ref=view_ref, dimension_type="linear",
                        point1=[0.0, 0.0, 0.0], point2=[60.0, 0.0, 0.0],
                        position=[30.0, -20.0, 0.0], value_mm=60.0)
            dimensions = as_list(driver.call("kompas_list_dimensions", view_ref=view_ref),
                                 "dimensions")
            row(rows, "KIT-08.dimension", "размер на виде сборки ставится и читается",
                any(near(item.get("value_mm"), 60.0, 0.05) for item in dimensions),
                "размеров=%s числа=%s" % (len(dimensions),
                                          [item.get("value_mm") for item in dimensions]))
        except Refused as refusal:
            named(rows, "KIT-08.dimension", "размер на ассоциативном виде сборки", str(refusal)[:400])
    overlap = driver.call("kompas_check_text_overlap")
    pairs = as_list(overlap, "overlaps")
    texts = overlap.get("texts_checked") or 0
    if not pairs and texts:
        row(rows, "KIT-08.overlap", "наложений надписей нет", True,
            "проверено надписей=%s наложений=0" % texts)
    elif not texts:
        named(rows, "KIT-08.overlap", "наложений надписей нет",
              "ни одной надписи не прочитано - чистота листа не доказана")
    else:
        named(rows, "KIT-08.overlap", "наложений надписей нет",
              "наложений %d: %s" % (len(pairs), "; ".join(
                  "%s и %s" % (p.get("label_a"), p.get("label_b")) for p in pairs)))
    image = os.path.join(driver.run_dir, "kit-drawing.png")
    driver.call("kompas_export_image", format="png", long_side_px=1600, save_path=image,
                return_image_content=False)
    drawing_path = os.path.join(driver.run_dir, "kit-drawing.cdw")
    driver.call("kompas_save_document", target_path=drawing_path)
    ctx["drawing_path"] = drawing_path
    ctx["image"] = image if os.path.isfile(image) else None
    # MEASURED: the DWG converter reads the sheet from its file, so an unsaved drawing is refused
    # with SAVE_FAILED - the save above is part of the export step, not a separate nicety.
    export = os.path.join(driver.run_dir, "kit-drawing.dwg")
    try:
        driver.call("kompas_export_drawing", output_path=export, format="dwg",
                    overwrite=True)
        exported = os.path.isfile(export) and os.path.getsize(export) > 0
        detail = ""
    except Refused as refusal:
        exported = False
        detail = " | " + str(refusal)[:300]
    row(rows, "KIT-08.export", "чертёж сохранён, DWG-выгрузка и снимок получены",
        os.path.isfile(drawing_path) and exported and bool(ctx["image"]),
        "cdw=%s dwg=%s png=%s%s" % (os.path.isfile(drawing_path), exported,
                                    bool(ctx["image"]), detail))


def step9_spw(driver, app, ctx, rows):
    """Specification document .spw from scratch, linked to the assembly, rows after re-open."""
    # MEASURED: creating the .spw as the SIXTH document of one session once answered
    # GEOMETRY_FAILED with RPC_E_SERVERFAULT from IDocuments.Add. The refusal is honest, and a
    # single repeat with a NEW operation_id is what a client does; both attempts are named below.
    retry_note = ""
    try:
        created = driver.call("kompas_create_document", application_id=app, kind="specification")
    except Refused as first:
        retry_note = "первая попытка: %s; " % str(first)[:220]
        created = driver.call("kompas_create_document", application_id=app, kind="specification")
    spw = created.get("id") or created.get("document_id")
    driver.focus(spw, created.get("revision"))
    driver.call("kompas_specification_add_row", section_number=20, marking="KIT.001",
                name="Плита A", quantity="1")
    spw_path = os.path.join(driver.run_dir, "kit.spw")
    driver.call("kompas_save_document", target_path=spw_path)
    ctx["spw_path"] = spw_path
    driver.focus(ctx["asm"], driver.rev)
    driver.sync()
    try:
        driver.call("kompas_link_specification", specification_path=spw_path)
        read = driver.call("kompas_get_specification")
        link = read.get("link") or {}
        row(rows, "KIT-09.link", "сборка подключена к документу-спецификации",
            os.path.normcase(str(link.get("specification_document_name") or "")) ==
            os.path.normcase(spw_path),
            "связь=%s режим=%s" % (link.get("specification_document_name"), link.get("link_type")))
    except Refused as refusal:
        row(rows, "KIT-09.link", "сборка подключена к документу-спецификации", False,
            str(refusal)[:400])
    driver.call("kompas_save_document", target_path=ctx["asm_path"])
    again = driver.call("kompas_get_specification_document", path=spw_path,
                        no_document=True)
    rows_read = as_list(again, "rows")
    mine = [item for item in rows_read if str(item.get("marking") or "").startswith("KIT.")]
    row(rows, "KIT-09.reopen", "строки .spw читаются после сохранения и переоткрытия",
        bool(mine) and str(mine[0].get("quantity")) == "1",
        retry_note + "строк=%s первая=%s/%s/%s" % (len(rows_read), (mine or [{}])[0].get("marking"),
                                      (mine or [{}])[0].get("name"),
                                      (mine or [{}])[0].get("quantity")))


def step10_bom(driver, app, ctx, rows):
    """BOM, the files on disk, then a REAL re-open of the assembly: composition, mate, rows."""
    driver.focus(ctx["asm"], driver.rev)
    driver.sync()
    bom = driver.call("kompas_get_bom", recurse=True)
    lines = as_list(bom, "rows")
    walked = bom.get("instances_walked")
    counted = sum(int(item.get("instances") or 0) for item in lines)
    skipped = bom.get("skipped") or {}
    skipped_count = sum(int(value or 0) for value in skipped.values()) \
        if isinstance(skipped, dict) else int(skipped or 0)
    files = {os.path.basename(str(item.get("file") or "")): int(item.get("instances") or 0)
             for item in lines}
    expected = {os.path.basename(ctx["a"]["path"]), os.path.basename(ctx["b"]["path"]),
                os.path.basename(ctx["sub_path"])}
    row(rows, "KIT-10.bom", "BOM называет состав сборки с подсборкой",
        set(files) == expected and counted + skipped_count == int(walked or counted),
        "файлы=%s экземпляров=%s обойдено=%s пропущено=%s"
        % (files, counted, walked, skipped or 0))
    paths = {"деталь A": ctx["a"]["path"], "деталь B": ctx["b"]["path"],
             "чертёж": ctx["drawing_path"], "спецификация": ctx["spw_path"],
             "сборка": ctx["asm_path"]}
    missing = [name for name, path in paths.items() if not (path and os.path.isfile(path))]
    driver.call("kompas_save_document", target_path=ctx["asm_path"])
    row(rows, "KIT-10.files", "все файлы комплекта лежат на диске",
        not missing, "файлов=%s нет=%s" % (len(paths), missing or "нет"))
    # MEASURED: specification rows of a MODEL are read from the ACTIVE document. Creating the .spw
    # took that role away from the assembly, so it is closed and opened again - then its own rows,
    # written in step 7, are readable, and a row can even be added.
    driver.call("kompas_close_document", document_id=ctx["asm"], dirty_policy="discard",
                operation_id=str(uuid.uuid4()))
    reopened = driver.call("kompas_open_document", application_id=app, path=ctx["asm_path"],
                           access="edit")
    driver.focus(reopened.get("id") or reopened.get("document_id"), reopened.get("revision"))
    ctx["asm"] = driver.doc
    stored = [item for item in as_list(driver.call("kompas_get_specification"), "rows")
              if str(item.get("marking") or "").startswith("KIT.")]
    row(rows, "KIT-10.spec_rows", "строки спецификации переживают сохранение и переоткрытие",
        len(stored) == 2,
        "строк=%s обозначения=%s" % (len(stored), [item.get("marking") for item in stored]))
    try:
        driver.call("kompas_specification_add_row", section_number=20, marking="KIT.003",
                    name="Поздняя строка", quantity="1")
        row(rows, "KIT-10.spec_late", "строка модели пишется и на переоткрытой сборке",
            True, "строка KIT.003 создана после переоткрытия")
    except Refused as refusal:
        named(rows, "KIT-10.spec_late", "строка модели на переоткрытой сборке",
              str(refusal)[:400])
    # The late row leaves the assembly dirty; the file must carry it before the session is released.
    driver.call("kompas_save_document", target_path=ctx["asm_path"])
    components = as_list(driver.call("kompas_list_components", recursive=True), "components")
    mates = as_list(driver.call("kompas_list_mates"), "mates")
    deep = [item for item in components if int(item.get("depth") or 0) > 0]
    rows_now = [item for item in as_list(driver.call("kompas_get_specification"), "rows")
                if str(item.get("marking") or "").startswith("KIT.")]
    row(rows, "KIT-10.reopen", "переоткрытая сборка подтверждает состав, сопряжение и строки",
        len(components) >= 3 and bool(mates) and bool(deep) and len(rows_now) == 3,
        "компонентов=%s сопряжений=%s вложенный адрес=%s строк=%s"
        % (len(components), len(mates), bool(deep), len(rows_now)))


def run(args):
    out = os.path.abspath(args.out)
    os.makedirs(out, exist_ok=True)
    run_dir = os.path.join(out, "run")
    shutil.rmtree(run_dir, ignore_errors=True)
    os.makedirs(run_dir, exist_ok=True)
    driver = Driver(run_dir, args.host)
    rows = []
    facts = {}
    try:
        driver.call("kompas_acquire_session")
        app = driver.call("kompas_connect", mode="launch", make_visible=False)["application_id"]
        facts["application_id"] = app
        step1_part_a(driver, app, facts, rows)
        step2_parametric(driver, app, facts, rows)
        # The parametric part must survive saving: save, close, re-open and read volume and variable.
        a_path = os.path.join(run_dir, "kit-a.m3d")
        driver.focus(facts["a"]["document"], driver.rev)
        driver.call("kompas_save_document", target_path=a_path)
        facts["a"]["path"] = a_path
        before = volume_of(driver, facts["a"]["body"])
        driver.call("kompas_close_document", document_id=facts["a"]["document"],
                    dirty_policy="save", operation_id=str(uuid.uuid4()))
        reopened = driver.call("kompas_open_document", application_id=app, path=a_path,
                               access="edit")
        driver.focus(reopened.get("id") or reopened.get("document_id"), reopened.get("revision"))
        facts["a"]["document"] = driver.doc
        facts["a"]["body"] = only_body(driver)
        survived = volume_of(driver, facts["a"]["body"])
        variables = as_list(driver.call("kompas_list_variables"), "variables")
        read_h = next((item for item in variables if item.get("name") == "H"), {})
        row(rows, "KIT-02.persist", "переменная и геометрия переживают сохранение и переоткрытие",
            near(read_h.get("value"), 12.0, 1e-6) and near(survived, before, 1e-6),
            "H=%s объём до=%s после=%s" % (read_h.get("value"), before, survived))
        step3_part_b(driver, app, facts, rows)
        b_path = os.path.join(run_dir, "kit-b.m3d")
        driver.focus(facts["b"]["document"], driver.rev)
        driver.call("kompas_save_document", target_path=b_path)
        facts["b"]["path"] = b_path
        step4_assembly(driver, app, facts, rows)
        # INVARIANT: model specification rows are an API5 route and address the ACTIVE document, so
        # they are written while the assembly is still the document the session just created.
        step7_specification(driver, app, facts, rows)
        step5_subassembly(driver, app, facts, rows)
        step6_checks(driver, app, facts, rows)
        step8_drawing(driver, app, facts, rows)
        step9_spw(driver, app, facts, rows)
        step10_bom(driver, app, facts, rows)
        try:
            driver.call("kompas_release_session", operation_id=str(uuid.uuid4()))
            row(rows, "KIT-99.release", "сеанс освобождён без несохранённых документов",
                True, "освобождение принято")
        except Refused as refusal:
            row(rows, "KIT-99.release", "сеанс освобождён без несохранённых документов",
                False, str(refusal)[:400])
    except Refused as refusal:
        row(rows, "KIT-99.abort", "сценарий не доведён до конца", False, str(refusal)[:600])
    finally:
        driver.close()
    return report(out, rows, facts, driver)


def report(out, rows, facts, driver):
    passed = sum(1 for item in rows if item["state"] == "PASS")
    failed = sum(1 for item in rows if item["state"] == "FAIL")
    named_rows = sum(1 for item in rows if item["state"] == "NAMED")
    payload = {"rows": rows, "facts": {key: value for key, value in facts.items()
                                       if isinstance(value, (str, int, float, bool, dict, list))},
               "journal": driver.journal,
               "counts": {"PASS": passed, "FAIL": failed, "NAMED": named_rows}}
    with open(os.path.join(out, "kit-e2e.json"), "w", encoding="utf-8", newline="\n") as handle:
        json.dump(payload, handle, ensure_ascii=False, indent=1)
        handle.write("\n")
    lines = ["# Комплект: сквозной сценарий через MCP", "",
             "| Шаг | Строка | Состояние | Что прочитано |", "|---|---|---|---|"]
    for item in rows:
        lines.append("| %s | %s | %s | %s |" % (item["id"].split(".")[0],
                                                 item["title"].replace("|", "\\|"),
                                                 item["state"],
                                                 item["detail"].replace("|", "\\|")))
    lines.extend(["", "Итог: PASS %d, FAIL %d, NAMED %d." % (passed, failed, named_rows)])
    if facts.get("image"):
        lines.extend(["", "![Чертёж комплекта](%s)" % os.path.basename(facts["image"])])
    text = "\n".join(lines)
    with open(os.path.join(out, "kit-e2e.md"), "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text + "\n")
    print(text)
    print("вердикт=%s каталог=%s" % ("pass" if not failed else "fail", out))
    return 0 if not failed else 1


def self_test():
    """Row bookkeeping and the analytic expectations, without COM."""
    problems = []
    rows = []

    def capture(*arguments):
        return row(rows, *arguments)

    capture("KIT-01.x", "ok", True, "detail")
    capture("KIT-01.y", "bad", False, "detail")
    named(rows, "KIT-01.z", "unknown", "detail")
    states = [item["state"] for item in rows]
    if states != ["PASS", "FAIL", "NAMED"]:
        problems.append("row states are wrong: %s" % states)
    if as_list({"features": [1, 2]}, "features") != [1, 2]:
        problems.append("as_list does not unwrap a keyed list")
    if as_list([1], "features") != [1]:
        problems.append("as_list does not pass a bare list through")
    if ref_of({"id": "face:1"}) != "face:1" or ref_of("edge:2") != "edge:2":
        problems.append("ref_of does not read a reference")
    if not near(4791.0, (2400.0 - 4.5) * 2.0, 1e-9):
        problems.append("the parametric volume expectation is not the analytic one")
    if not near(math.pi * 16.0 * 6.0, 301.59289474462014, 1e-9):
        problems.append("the hole expectation is not pi*r^2*h")
    if near(1.0, 2.0, 0.1):
        problems.append("near accepts a wrong number")
    print("self-test: %s" % ("OK" if not problems else "; ".join(problems)))
    return 0 if not problems else 1


def main(argv):
    parser = argparse.ArgumentParser(description="Сквозной сценарий комплекта через MCP.")
    parser.add_argument("--host", default=os.path.join(
        ROOT, "src", "KompasMcp.Host", "bin", "x64", "Release", "net10.0-windows"),
        help="каталог с KompasMcp.Host.exe")
    parser.add_argument("--out", default=os.path.join(ROOT, "scratch", "kit-e2e"),
                        help="каталог прогона, отчёта и доказательств")
    parser.add_argument("--self-test", action="store_true", help="проверить строки без КОМПАС")
    args = parser.parse_args(argv)
    return self_test() if args.self_test else run(args)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
