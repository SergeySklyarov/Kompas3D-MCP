"""Korpus drawing from the scripted model: A2 landscape, top view, sections A-A, B-B, V-V, dims, title, TT.

This is the second half of the sample run: the drawing is built by the MCP tools from the STEP the
build script exported, and the judge reads it back (`judge2d.py`).

MEASURED: dimension points and positions are VIEW coordinates, and the view origin is the model
origin; sheet coordinates sent every dimension outside the frame.

Usage: <PY> -I bench/examples/korpus-selfbuild/korpus_draw.py <run_dir> <host_dir> [<model.step>]
A reference run of `korpus-3d-to-2d` passes no model: the run directory holds the task's own
`korpus_meh.m3d` and that is what the drawing is built from.
"""
import json
import math
import os
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(__file__))
from kdrive import Driver, Refused  # noqa: E402

RUN_DIR, HOST_DIR = sys.argv[1], sys.argv[2]
MODEL = (sys.argv[3] if len(sys.argv) > 3
         else os.path.join(RUN_DIR, "korpus_meh.m3d"))
d = Driver(RUN_DIR, HOST_DIR)
facts = {"dims": [], "refused": []}
OUT = os.path.join(RUN_DIR, "out")
os.makedirs(OUT, exist_ok=True)
c30, s30 = math.cos(math.radians(30)), math.sin(math.radians(30))


def show(label, value):
    print("   %s: %s" % (label, json.dumps(value, ensure_ascii=False)[:1500]), flush=True)


def dim(view, kind, p1, p2=None, pos=None, value=None, label=""):
    args = {"view_ref": view, "dimension_type": kind, "point1": list(p1) + [0.0]}
    if p2 is not None:
        args["point2"] = list(p2) + [0.0]
    if pos is not None:
        args["position"] = list(pos) + [0.0]
    if value is not None:
        args["value_mm"] = value
    try:
        res = d.call("kompas_add_dimension", **args)
        back = (res.get("dimension") or {}).get("value_mm")
        facts["dims"].append({"label": label, "value": value, "read_back": back})
        if back is not None and value is not None and abs(back - value) > 0.01:
            print("   !! read back %s for %s" % (back, value))
    except Refused as exc:
        facts["refused"].append({"label": label, "code": (exc.env.get("error") or {}).get("code"),
                                 "message": ((exc.env.get("error") or {}).get("message") or "")[:300]})


try:
    d.call("kompas_acquire_session")
    app = d.call("kompas_connect", mode="launch", make_visible=False)
    d.app = app["application_id"]
    doc = d.call("kompas_create_document", application_id=d.app, kind="drawing",
                 sheet_format="a2", sheet_orientation="landscape")
    d.doc, d.rev = doc["id"], doc["revision"]
    views = d.call("kompas_create_drawing_views", source_path=MODEL, projections=json.loads(os.environ.get("PROJ", "[\"top\"]")),
                   x=130, y=130, scale=1)
    show("views", views)
    base = [v for v in views.get("views") or [] if v.get("source_path")][0]
    top = base["view_ref"]
    sections = {}
    for key, trace, x, y in (("A", [-60, 0, 60, 0], 130, 255),
                             ("B", [0, 60, 0, -60], 300, 130),
                             ("V", [-60 * c30, -60 * s30, 60 * c30, 60 * s30], 460, 255)):
        sec = d.call("kompas_create_section_view", base_view_ref=top, mode="simple", kind="cut",
                     trace_model=trace, look=os.environ.get("LOOK", "right"), x=x, y=y, scale=1)
        show("section " + key, {k: sec["section"].get(k) for k in ("view_ref", "letter", "trace_view", "look_left")})
        sections[key] = sec["section"]["view_ref"]
    listed = d.call("kompas_list_drawing_views")
    show("list views", listed)

    # ---- dimensions; section views: view x = along the trace, view y = model z -------------------
    A, B, V = sections["A"], sections["B"], sections["V"]
    # top view (view coords = model X, Y)
    dim(top, "diametral", (0, 0), value=50.8, label="101.6")
    dim(top, "diametral", (0, 0), value=44.45, label="88.9")
    dim(top, "diametral", (44.45, 0), value=4.76 / 2, label="4.76")
    dim(top, "diametral", (-28.575, 0), value=6.35 / 2, label="6.35")
    dim(top, "radial", (31.43, 31.43), value=1.52, pos=(45, 45), label="R1.52")
    dim(top, "linear", (-28.575, 0), (28.575, 0), pos=(0, -36), value=57.15, label="57.15")
    # A-A
    for h, x in ((63.5, -70), (57.15, -64), (44.45, -58), (6.35, -55)):
        dim(A, "linear", (-50.8 if h == 6.35 else 0, 0), (-50.8 if h == 6.35 else 0, h), pos=(x, h / 2), value=h,
            label=str(h))
    for h, x in ((41.91, 60), (54.61, 66), (60.96, 72)):
        dim(A, "linear", (0, 0), (0, h), pos=(x, h / 2), value=h, label=str(h))
    for dia, y in ((76.2, -10), (38.1, 70), (19.05, 66)):
        dim(A, "linear", (-dia / 2, 0), (dia / 2, 0), pos=(0, y), value=dia, label=str(dia))
    dim(A, "radial", (8.005, 61.98), value=1.52, pos=(-12, 72), label="R1.52 A")
    # B-B: the cut is along model Y and the image lies on its side: view x = model z, view y = model Y
    def bb(p):
        return (p[1], p[0])
    for dia, y in ((13.97, 75), (6.35, 70), (33.02, 50)):
        dim(B, "linear", bb((-dia / 2, 60)), bb((dia / 2, 60)), pos=bb((0, y)), value=dia, label=str(dia))
    dim(B, "linear", bb((-48.26, 31.67 - 12.62)), bb((-48.26, 31.67 + 12.62)), pos=bb((-58, 31.67)), value=25.24, label="25.24")
    dim(B, "linear", bb((48.26, 31.67 - 6.27)), bb((48.26, 31.67 + 6.27)), pos=bb((58, 31.67)), value=12.54, label="12.54")
    dim(B, "linear", bb((41.91, 46)), bb((48.26, 46)), pos=bb((45, 58)), value=6.35, label="6.35 B")
    dim(B, "linear", bb((50.8, 0)), bb((50.8, 31.67)), pos=bb((64, 16)), value=31.67, label="31.67")
    dim(B, "linear", bb((-35.56, 0)), bb((35.56, 0)), pos=bb((0, -8)), value=71.12, label="71.12")
    dim(B, "linear", bb((-48.26, 20)), bb((48.26, 20)), pos=bb((0, -15)), value=96.52, label="96.52")
    # V-V: the cut line is at 30 degrees and the image keeps that angle: rotate (u, z) by 30 degrees
    def vv(p):
        return (p[0] * c30 - p[1] * s30, p[0] * s30 + p[1] * c30)
    dim(V, "linear", vv((43.18, 27.43 - 6.255)), vv((43.18, 27.43 + 6.255)), pos=vv((52, 27.43)), value=12.51, label="12.51")
    dim(V, "linear", vv((50.8, 0)), vv((50.8, 27.43)), pos=vv((60, 14)), value=27.43, label="27.43")
    dim(V, "linear", vv((0, 0)), vv((43.18, 0)), pos=vv((21, -10)), value=43.18, label="43.18")

    d.call("kompas_set_title_block", cells={"1": "Корпус", "3": "Алюминиевый сплав"})
    d.call("kompas_set_technical_demand",
           text="1. Неуказанные предельные отклонения размеров: H14, h14, ±IT14/2.\n"
                "2. Неуказанные радиусы 2,54 мм.\n3. Острые кромки притупить.")
    d.call("kompas_export_image", format="png", long_side_px=1600, save_path=os.path.join(OUT, "korpus.png"),
           return_image_content=False)
    d.call("kompas_save_document", target_path=os.path.join(OUT, "korpus.cdw"))
    facts["ok"] = True
except Refused as exc:
    print("REFUSED:", exc)
    print(json.dumps(exc.env, ensure_ascii=False)[:2500])
    facts["fatal"] = str(exc)
finally:
    with open(os.path.join(RUN_DIR, "facts.json"), "w", encoding="utf-8") as handle:
        json.dump(facts, handle, ensure_ascii=False, indent=2)
    print(json.dumps(facts, ensure_ascii=False, indent=1)[:3000])
    d.close()
