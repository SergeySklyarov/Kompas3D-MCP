"""Tsilindr drawing from the scripted model: A1 landscape 1:5, views, sections A-A and B-B, dims, title, TT.

The second half of the sample run: the drawing is built by the MCP tools from the part file the build
script saved, and the judge reads it back (`judge2d.py`).

INVARIANT: the model frame is the standard one (X bore axis, Y up, Z toward the main view), so the
standard views front, top and left are the sheet's main view, top view and left view.
MEASURED: dimension points and positions are VIEW coordinates in model millimetres with the model
origin at the view origin: front (x, y), top (x, -z), left (z, y), section A-A (x, y), B-B (z, y).
LIMIT: what the tools cannot put on a sheet is listed in LIMITS and written to facts.json.

Usage: <PY> -I bench/examples/tsilindr-selfbuild/tsilindr_draw.py <run_dir> <host_dir> <model.m3d>
"""
import json
import os
import shutil
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(__file__))
from kdrive import Driver, Refused  # noqa: E402

RUN_DIR, HOST_DIR, MODEL = sys.argv[1], sys.argv[2], sys.argv[3]
OUT = os.path.join(RUN_DIR, "out")
DRAWING = os.path.join(OUT, "tsilindr.cdw")
SCALE = 0.2
# Sheet layout, mm of the A1 sheet: anchor of the view group (model origin of the main view),
# the gaps between the views, and the origins of the sections and of the isometric.
LAYOUT = {"group": (70.0, 455.0), "dx": 95.0, "dy": 80.0, "aa": (400.0, 195.0), "bb": (718.0, 200.0),
          "iso_box": (575.0, 325.0)}
LAYOUT.update(json.loads(os.environ.get("TSILINDR_LAYOUT", "{}")))
TT = ("1. Неуказанные радиусы скруглений 2 мм.\n"
      "2. Литейные уклоны: внешние 1°, внутренние - 2,5...3°.\n"
      "3. Отливка II гр. по ОСТ Г0.021.192.\n"
      "4. Точность отливки 5т-6-7-10 ГОСТ 26645-85.\n"
      "5. Термическая обработка: закалка Т4 Р4.054.004-89.\n"
      "6. Допускается применение в качестве материала отливки сплава АЛ23.")
TITLE = {"1": "Цилиндр", "3": "Сплав АЛ8 ГОСТ 2685-75", "5": "27,8"}
LIMITS = [
    "А-А на листе ломаный (верх - плоскость y = 0, низ - диагональ 45°, вид повёрнут): инструмент "
    "строит простой и ступенчатый разрез, поэтому А-А - простой разрез по y = 0 через всю высоту",
    "Б-Б на листе - местный разрез ушка с вида сверху: разрез с вида сверху КОМПАС кладёт перевёрнутым, "
    "а повернуть вид инструментом нельзя, поэтому Б-Б - сечение с главного вида плоскостью x = 37 "
    "по осям отверстий ушек",
    "знак Ø перед линейными размерами диаметров на разрезах, допуски и квалитеты (871 -0,9, 410H11, "
    "370H9 и т.д.): у kompas_add_dimension нет полей текста и допуска",
    "подписи резьбы M16-7H, M20-7H, M62-G2, M36-7H и надписи «4 отв.», «8 отв.», «2 места»",
    "угловые размеры 60°, 30°±10', 15°, 10°±10'",
    "база В, допуск перпендикулярности 0,01 (2 рамки), шероховатость Ra 12,5 (√), Ra 3,2, Ra 1,25",
]

d = Driver(RUN_DIR, HOST_DIR)
facts = {"model": MODEL, "outputs": [DRAWING], "views": {}, "dims": [], "refused": [], "limits": LIMITS}


def show(label, value):
    print("   %s: %s" % (label, json.dumps(value, ensure_ascii=False)[:1200]), flush=True)


def dim(view, kind, p1, p2=None, pos=None, value=None, label=""):
    args = {"view_ref": facts["views"][view], "dimension_type": kind, "point1": list(p1) + [0.0]}
    if p2 is not None:
        args["point2"] = list(p2) + [0.0]
    if pos is not None:
        args["position"] = list(pos) + [0.0]
    if value is not None:
        args["value_mm"] = value
    try:
        res = d.call("kompas_add_dimension", **args)
        back = (res.get("dimension") or {}).get("value_mm")
        facts["dims"].append({"view": view, "label": label, "value": value, "read_back": back})
    except Refused as exc:
        err = exc.env.get("error") or {}
        facts["refused"].append({"view": view, "label": label, "code": err.get("code"),
                                 "message": (err.get("message") or "")[:300]})


def lin(view, p1, p2, pos, label):
    dim(view, "linear", p1, p2, pos, label=label)


def dia(view, center, d_mm, label):
    dim(view, "diametral", center, value=d_mm / 2, label=label)


def dimensions():
    # main view (x, y): the pad 140 x 140 under 4 x M16 and the opening 168
    lin("front", (355, -70), (495, -70), (425, -150), "140 гор.")
    lin("front", (495, -70), (495, 70), (580, 0), "140 верт.")
    dia("front", (425, 0), 168, "Ø168")
    # left view (z, y): height, width, the ears, the bolt circle
    lin("left", (200, 425), (200, -425), (500, 0), "850 высота")
    lin("left", (-410, -90), (410, -90), (0, -560), "820")
    lin("left", (-310, 0), (310, 0), (0, -505), "620")
    dia("left", (0, 0), 503, "Ø503")
    for z in (-310, 310):
        dim("left", "radial", (z, 0), value=50, pos=(z * 1.35, 140), label="R50")
    # top view (x, -z): lug holes and the top opening
    lin("top", (37, 79.5), (813, 79.5), (425, 470), "776")
    lin("top", (37, -79.5), (37, 79.5), (-80, 0), "159")
    # LIMIT: a diametral dimension takes no position, so 260 on the same centre as 320 goes linear.
    lin("top", (295, 0), (555, 0), (425, -60), "Ø260")
    dia("top", (425, 0), 320, "Ø320")
    # A-A (x, y): lengths, bores, valve pockets, the top counterbore and the oil hole
    lin("aa", (-10.5, -290), (860.5, -290), (425, -600), "871")
    lin("aa", (0, -425), (850, -425), (425, -555), "850")
    lin("aa", (-10.5, -297.5), (-10.5, 297.5), (-170, 0), "Ø595")
    lin("aa", (-10.5, -205), (-10.5, 205), (-115, 0), "Ø410")
    lin("aa", (100, -187.5), (100, 187.5), (-60, 0), "Ø375")
    lin("aa", (800, -185), (800, 185), (920, 0), "Ø370")
    lin("aa", (264, -100), (587, -100), (425, -100), "323")
    lin("aa", (-10.5, -150), (-2.5, -150), (-6.5, -110), "8")
    lin("aa", (43, -400), (277, -400), (160, -470), "Ø234")
    lin("aa", (38, -410), (282, -410), (160, -510), "Ø244")
    lin("aa", (690, -300), (850, -300), (770, -470), "160")
    lin("aa", (225, 425), (225, 415), (190, 420), "10")
    lin("aa", (405, 277), (445, 277), (425, 350), "Ø40")
    lin("aa", (415, 271), (435, 271), (425, 310), "Ø20")
    lin("aa", (420, 200), (430, 200), (425, 120), "Ø10")
    lin("aa", (445, 277), (445, 271), (520, 274), "6")
    lin("aa", (435, 277), (435, 231), (570, 254), "46")
    # B-B (z, y), the lug hole M36 at z = 79.5; the lugs are symmetric in z, so the sign of the
    # horizontal view axis does not move the dimensions off the hole.
    lin("bb", (95.25, 425), (95.25, 347), (190, 386), "78")
    lin("bb", (95.25, 425), (95.25, 352), (150, 388), "73")
    # The section caption sits right above the lugs, so 12 goes on the left lug and the counterbore
    # Ø45 is dimensioned on the top view, where the same circle is free.
    lin("bb", (-102, 425), (-102, 413), (-160, 419), "12")
    dia("top", (813, -79.5), 45, "Ø45")


def main():
    if not os.path.isfile(MODEL):
        raise SystemExit("tsilindr_draw: no model %s" % MODEL)
    os.makedirs(os.path.join(RUN_DIR, "in"), exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    # INVARIANT: the Host opens files only under its run roots, so the model is copied into the run.
    source = os.path.join(RUN_DIR, "in", os.path.basename(MODEL))
    shutil.copy2(MODEL, source)
    try:
        d.call("kompas_acquire_session")
        app = d.call("kompas_connect", mode="launch", make_visible=False)
        d.app = app["application_id"]
        doc = d.call("kompas_create_document", application_id=d.app, kind="drawing",
                     sheet_format="a1", sheet_orientation="landscape")
        d.doc, d.rev = doc["id"], doc["revision"]
        gx, gy = LAYOUT["group"]
        views = d.call("kompas_create_drawing_views", source_path=source,
                       projections=["front", "top", "left", "isometric"],
                       x=gx, y=gy, scale=SCALE, dx=LAYOUT["dx"], dy=LAYOUT["dy"])
        show("views", views)
        # MEASURED: the projected views come back as "Проекционный вид N" with an empty projection
        # name, so they are told apart by place: the top view lies below the main view, the left one
        # to its right (first-angle layout of the sheet).
        placed = [v for v in views.get("views") or [] if v.get("source_path")]
        main_view = [v for v in placed if "#Спереди" in str(v.get("projection_name"))][0]
        facts["views"]["front"] = main_view["view_ref"]
        for view in placed:
            if view is main_view:
                continue
            if "Изометрия" in str(view.get("name")):
                key = "iso"
            else:
                key = ("top" if view["y"] < main_view["y"] - 1 else
                       "left" if abs(view["y"] - main_view["y"]) <= 1 and view["x"] > main_view["x"] else None)
            if key:
                facts["views"][key] = view["view_ref"]
                if key == "iso":
                    # MEASURED: the group puts the isometric off the sheet; it is moved by its gabarit
                    # so that its lower left corner lands on iso_box.
                    bx0, by0 = LAYOUT["iso_box"]
                    d.call("kompas_edit_view", view_ref=view["view_ref"],
                           x=view["x"] + bx0 - view["gabarit_min"][0], y=view["y"] + by0 - view["gabarit_min"][1])
        # A-A: vertical trace through the bore axis on the left view.
        # MEASURED: look="left" on this downward trace gives the sheet's A-A: bore axis horizontal,
        # the left end face on the left, the top of the part up.
        ax, ay = LAYOUT["aa"]
        sec = d.call("kompas_create_section_view", base_view_ref=facts["views"]["left"], mode="simple",
                     kind="cut", trace_view=[0, 470, 0, -470], look="left", x=ax, y=ay, scale=SCALE)
        facts["views"]["aa"] = sec["section"]["view_ref"]
        show("A-A", {k: sec["section"].get(k) for k in ("letter", "trace_view", "look_left")})
        # B-B: the plane x = 37 through the lug hole axes, traced on the main view.
        # MEASURED: a section traced on the top view comes out upside down (the lugs at the bottom)
        # whatever the trace direction and side, and a view cannot be rotated by the tools.
        bx, by = LAYOUT["bb"]
        sec = d.call("kompas_create_section_view", base_view_ref=facts["views"]["front"], mode="simple",
                     kind="section", trace_view=[37, 470, 37, -470], look="left", x=bx, y=by, scale=SCALE)
        facts["views"]["bb"] = sec["section"]["view_ref"]
        show("B-B", {k: sec["section"].get(k) for k in ("letter", "trace_view", "look_left")})
        show("list", d.call("kompas_list_drawing_views"))
        if os.environ.get("TSILINDR_NO_DIMS") != "1":
            dimensions()
        d.call("kompas_set_title_block", cells=TITLE)
        try:
            # ASSUMPTION: the sheet's designation cell is empty; the model's marking fills it otherwise.
            d.call("kompas_set_title_block", cells={"2": ""})
        except Refused as exc:
            facts["refused"].append({"view": "title", "label": "2", "code": (exc.env.get("error") or {}).get("code")})
        d.call("kompas_set_technical_demand", text=TT)
        overlap = d.call("kompas_check_text_overlap")
        facts["text_overlaps"] = overlap.get("overlaps") if isinstance(overlap, dict) else overlap
        show("overlaps", facts["text_overlaps"])
        d.call("kompas_export_image", format="png", long_side_px=1600,
               save_path=os.path.join(OUT, "tsilindr.png"), return_image_content=False)
        d.call("kompas_save_document", target_path=DRAWING)
        facts["ok"] = True
    except Refused as exc:
        print("REFUSED:", exc)
        print(json.dumps(exc.env, ensure_ascii=False)[:2500])
        facts["fatal"] = str(exc)
    finally:
        d.close()
        with open(os.path.join(RUN_DIR, "facts.json"), "w", encoding="utf-8", newline="\n") as handle:
            json.dump(facts, handle, ensure_ascii=False, indent=2)
            handle.write("\n")
        print(json.dumps({k: facts[k] for k in ("views", "refused")}, ensure_ascii=False, indent=1)[:3000])


if __name__ == "__main__":
    main()
