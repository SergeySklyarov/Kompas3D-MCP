"""Tsilindr (customer sheet, 10.12.2026) built through KompasMCP by a scripted client, every call logged.

The sample run "по листу без агента" for `tsilindr-3d`: the headless agent is replaced by this script,
so the result is the techlead's reading of the sheet built with the same tools an agent has.

INVARIANT: geometry is read from the sheet `bench/tasks/tsilindr-3d/inputs/` only. Model frame: bore
axis = X, the left end face of the shell at x = 0, Y up, Z toward the viewer of the main view (the
face with the 140x140 pad at z = +410), so the standard views front, top and left are the sheet's.
INVARIANT: A-A shows no wall around a valve pocket inside the cavity: the hole 234 opens into it,
so the diagonal bosses are built before the cavity is cut and lose their inside with it.
ASSUMPTION: what the sheet does not dimension (walls, cavity, ring rib, depths of threaded holes,
the bottom feet, the back pad opening) is the techlead's reading, listed in
docs/decisions/bench.md#tsilindr; unspecified radii R2 and casting drafts are not modelled.

Usage: <PY> -I bench/examples/tsilindr-selfbuild/tsilindr_build.py <run_dir> <host_dir>
"""
import json
import math
import os
import sys

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(__file__))
from kdrive import Driver, Refused  # noqa: E402

RUN_DIR, HOST_DIR = sys.argv[1], sys.argv[2]
OUT = os.path.join(RUN_DIR, "out")
MODEL_STEP = os.path.join(OUT, "model.step")
MODEL_M3D = os.path.join(OUT, "tsilindr.m3d")
STOP_AFTER = os.environ.get("STOP_AFTER", "")
# MEASURED: local sketch axes of the standard planes (probe body bbox): xy (u, v) = (x, y);
# xz (u, v) = (x, -z); yz (u, v) = (-z, -y), and a yz plane with offset -a lies at x = +a.

# ---- dimensions (mm) read from the sheet; ASSUMPTION marks a reading, not a printed number ----
L = 850.0                    # shell length (850 -0.9)
FL_T = 10.5                  # end flange proud of the shell: (871 - 850) / 2
R_SHELL = 400.0              # ASSUMPTION: outer shell, measured R 397..400 on the left view
R_FLANGE = 595.0 / 2         # end flange 595 +-0.3
EAR_Z, EAR_R = 310.0, 50.0   # 2 holes M62 at 620 +-0.2, bosses R50
R_BOSS_TOP = 200.0           # ASSUMPTION: top/bottom boss, 400 on the top view; top at 850/2
Y_TOP = 425.0
LUG_X, LUG_Z = (0.0, 80.0), (44.0, 115.0)       # ASSUMPTION: lugs read on the top view
LUG_HOLE_X, LUG_HOLE_Z = 37.0, 159.0 / 2        # 776 +-0.2 and 159 +-0.2
FOOT_X, FOOT_Z = (0.0, 139.0), 104.0            # ASSUMPTION: bottom feet, main and left views
PAD_HALF, PAD_FACE = 90.0, 410.0                # ASSUMPTION: side pads 180x180, faces at 820/2
BACK_HOLE_D = 144.0          # ASSUMPTION: back pad opening, read from its arc on A-A
VALVE_X = (160.0, L - 160.0)                    # 160 on A-A
VALVE_FACE, VALVE_BOSS_R = 420.0, 140.0         # ASSUMPTION: boss 280 read on the views
VALVE_D, VALVE_CB_D, VALVE_CB_DEPTH = 234.0, 244.0, 10.0
R_LINER, R_JACKET = 211.0, 376.0                # ASSUMPTION: liner and shell walls read on A-A
X_JACKET = (27.0, L - 27.0)                     # ASSUMPTION: end walls 27
BORE_L_D, BORE_R_D, BORE_CB_D, BORE_CB_DEPTH = 375.0, 370.0, 410.0, 8.0
X_BORE_STEP = 587.0          # ASSUMPTION: 264 + 323 on A-A, right part 370H9
TOP_CB_D, TOP_CB_DEPTH, TOP_HOLE_D = 320.0, 10.0, 260.0
# ASSUMPTION: ring rib round the liner between the pockets, (radius, half-length) read on A-A,
# with a cored ring void inside and a solid boss of the oil hole across the void at the top.
RING_HALF = ((209.0, 147.0), (220.0, 145.0), (235.0, 140.0), (250.0, 138.0), (262.0, 133.0),
             (270.0, 126.0), (277.0, 119.0))
RING_TOP = 277.0
VOID_X, VOID_R, VOID_CHAMFER = (305.0, 545.0), (212.0, 262.0), 8.0
OIL_BOSS_R = 26.0
OIL = ((40.0, 6.0), (20.0, 46.0), (10.0, None))              # 40+0.25 / 20+0.21 / 10+0.15
PAD_HOLE_D, PAD_SCREW = 168.0, 70.0                          # 168, M16 at 140 +-0.2
M16_DRILL, M16_DEPTH = 14.0, 25.0                            # ASSUMPTION: depth not printed
M20_DRILL, M20_DEPTH, PCD = 17.5, 30.0, 503.0 / 2            # ASSUMPTION: depth not printed
M20_ANGLES = (10, 30, 60, 80)                                # from the vertical, both halves
M62_DRILL = 60.0                                             # ASSUMPTION: through into the cavity
M36_CB_D, M36_CB_DEPTH, M36_DRILL, M36_DEPTH = 45.0, 12.0, 31.5, 78.0
LUG_BOSS_R = 35.0            # ASSUMPTION: inner boss under each lug hole (A-A, B-B)

d = Driver(RUN_DIR, HOST_DIR)
facts = {"steps": []}
LAST = {}
_driver_call = d.call


def call(tool, ok_codes=(), **args):
    result = _driver_call(tool, ok_codes=ok_codes, **args)
    refs = result.get("body_refs") if isinstance(result, dict) else None
    if refs:
        LAST["body"] = refs[0]
    return result


d.call = call


def step(name):
    if os.environ.get("SAVE_STAGES") == "1" and facts["steps"] and d.doc:
        os.makedirs(os.path.join(RUN_DIR, "stages"), exist_ok=True)
        d.call("kompas_save_document", target_path=os.path.join(
            RUN_DIR, "stages", "%02d_%s.m3d" % (len(facts["steps"]), facts["steps"][-1])))
    print("== STEP", name, flush=True)
    facts["steps"].append(name)


def done(name):
    if STOP_AFTER and STOP_AFTER == name:
        raise SystemExit("stop requested after " + name)


def at_z(x, y):
    """Local point of a sketch on the plane z = const."""
    return [x, y]


def at_y(x, z):
    """Local point of a sketch on the plane y = const."""
    return [x, -z]


def at_x(y, z):
    """Local point of a sketch on the plane x = const."""
    return [-z, -y]


def plane_y(y0):
    return {"base": "xz", "offset_mm": y0}


def plane_z(z0):
    return {"base": "xy", "offset_mm": z0}


def plane_x(x0):
    return {"base": "yz", "offset_mm": -x0}


def poly(points):
    return {"kind": "polyline", "closed": True, "points_mm": points}


def circle(center, r):
    return {"kind": "circle", "center_mm": center, "radius_mm": r}


def line(a, b):
    return {"kind": "line", "start_mm": a, "end_mm": b}


def arc(center, start, end, through):
    """Arc by ends in LOCAL sketch coords; the direction is the one that passes `through`."""
    a0 = math.atan2(start[1] - center[1], start[0] - center[0])
    a1 = math.atan2(end[1] - center[1], end[0] - center[0])
    am = math.atan2(through[1] - center[1], through[0] - center[0])
    clockwise = not ((am - a0) % (2 * math.pi) < (a1 - a0) % (2 * math.pi))
    return {"kind": "arc", "center_mm": center, "radius_mm": math.dist(center, start),
            "start_point_mm": start, "end_point_mm": end, "clockwise": clockwise}


def rect_y(x0, x1, z0, z1):
    """Rectangle on a plane y = const by model x and z ranges."""
    return poly([at_y(x0, z0), at_y(x1, z0), at_y(x1, z1), at_y(x0, z1)])


def sketch(plane, entities, name):
    sk = d.call("kompas_create_sketch", plane=plane, name=name)
    ref = sk["id"]
    d.call("kompas_edit_sketch", sketch_ref=ref, mode="append", entities=entities)
    d.call("kompas_finish_sketch", sketch_ref=ref, require_closed_profile=True)
    return ref


def extrude(ref, operation, depth, toward):
    d.call("kompas_extrude", sketch_ref=ref, operation=operation, depth_mm=depth,
           material_toward=toward, target_body_ref=main_body())


def bodies():
    return d.call("kompas_list_bodies") or []


def main_body():
    if LAST.get("body"):
        return LAST["body"]
    found = bodies()
    return found[0]["body_ref"] if found else None


def gabarit(tag=""):
    ctx = d.call("kompas_get_context", detail="full")
    print("   gabarit%s:" % tag, json.dumps(ctx.get("gabarit"), ensure_ascii=False)[:300], "bodies",
          ctx.get("body_count"), "features", ctx.get("feature_count"))
    return ctx


def cut_down(y, entities, depth, name):
    """Cut down (-Y) from a sketch on the horizontal plane at height y."""
    extrude(sketch(plane_y(y), entities, name), "cut", depth, "-y")


def revolve_x(profile, operation, name, target=None):
    """Profile (x, r) in the xy sketch, revolved 360 degrees about the model X axis."""
    ref = sketch(plane_z(0), [poly([at_z(x, r) for x, r in profile])], name)
    d.call("kompas_rotated", sketch_ref=ref, operation=operation, angle_deg=360,
           axis_point1_mm=[0, 0, 0], axis_point2_mm=[1, 0, 0],
           target_body_ref=target if operation != "base" else None)


def aux_ref(answer):
    return answer.get("reference_id")


def diagonal_planes():
    """Two planes through the X axis at 45 degrees to XY; their normals are the valve diagonals.

    MEASURED: on the plane with the default direction the normal is (0, -1, 1)/sqrt2 and the local
    (u, v) of a sketch is (x along X, along (0, 1, 1)/sqrt2); with direction=false the normal is
    (0, 1, 1)/sqrt2. A sketch point (x, 0) lies on the X axis in both. A body made by rotation or by
    stacked extrusions is not turned by kompas_reposition (NO_GEOMETRY_CHANGE), so the diagonal
    features are extruded along these normals instead. History: docs/decisions/bench.md#tsilindr
    """
    axis = aux_ref(d.call("kompas_create_aux_geometry", kind="axis", mode="by_2_points",
                          point1_mm=[0, 0, 0], point2_mm=[1, 0, 0], name="Ось цилиндра"))
    planes = []
    for direction, label in ((None, "Диагональ 1"), (False, "Диагональ 2")):
        planes.append(aux_ref(d.call("kompas_create_aux_geometry", kind="plane", mode="angle",
                                     base_plane="xy", base_axis_ref=axis, angle_deg=45,
                                     direction=direction, name=label)))
    return planes


def offset_plane(base, offset, name):
    return aux_ref(d.call("kompas_create_aux_geometry", kind="plane", mode="offset",
                          base_face_ref=base, offset_mm=offset, name=name))


def valve_circles(r):
    return [circle([vx, 0], r) for vx in VALVE_X]


try:
    os.makedirs(OUT, exist_ok=True)
    d.call("kompas_acquire_session")
    app = d.call("kompas_connect", mode="launch", make_visible=False)
    d.app = app["application_id"]
    doc = d.call("kompas_create_document", application_id=d.app, kind="part", name="Цилиндр",
                 marking="Цилиндр")
    d.doc, d.rev = doc["id"], doc["revision"]

    # ---- 1. shell with the end flanges, solid of revolution about X ------------------------------
    step("shell")
    revolve_x([(-FL_T, 0), (-FL_T, R_FLANGE), (0, R_FLANGE), (0, R_SHELL), (L, R_SHELL),
               (L, R_FLANGE), (L + FL_T, R_FLANGE), (L + FL_T, 0)], "base", "Корпус")
    facts["main_body"] = main_body()
    gabarit()
    done("shell")

    # ---- 2. ears of the M62 holes on both flanges ------------------------------------------------
    step("ears")
    for x0, toward, label in ((0.0, "-x", "Ушки слева"), (L, "+x", "Ушки справа")):
        ents = []
        for side in (-1, 1):
            cz, inner = side * EAR_Z, side * (R_FLANGE - 40)
            ents += [line(at_x(EAR_R, inner), at_x(-EAR_R, inner)),
                     line(at_x(-EAR_R, inner), at_x(-EAR_R, cz)),
                     arc(at_x(0, cz), at_x(-EAR_R, cz), at_x(EAR_R, cz), at_x(0, cz + side * EAR_R)),
                     line(at_x(EAR_R, cz), at_x(EAR_R, inner))]
        extrude(sketch(plane_x(x0), ents, label), "boss", FL_T, toward)
    done("ears")

    # ---- 3. top and bottom bosses, lugs, feet, side pads (their insides go with the cavity) -------
    step("bosses")
    for toward, label in (("+y", "Прилив верхний"), ("-y", "Прилив нижний")):
        extrude(sketch(plane_y(0), [circle(at_y(L / 2, 0), R_BOSS_TOP)], label), "boss", Y_TOP, toward)
    lugs = [rect_y(x0, x1, z0, z1) for x0, x1 in (LUG_X, (L - LUG_X[1], L - LUG_X[0]))
            for z0, z1 in (LUG_Z, (-LUG_Z[1], -LUG_Z[0]))]
    extrude(sketch(plane_y(0), lugs, "Лапы верхние"), "boss", Y_TOP, "+y")
    feet = [rect_y(x0, x1, -FOOT_Z, FOOT_Z) for x0, x1 in (FOOT_X, (L - FOOT_X[1], L - FOOT_X[0]))]
    extrude(sketch(plane_y(0), feet, "Опоры нижние"), "boss", Y_TOP, "-y")
    pad = [poly([at_z(L / 2 - PAD_HALF, -PAD_HALF), at_z(L / 2 + PAD_HALF, -PAD_HALF),
                 at_z(L / 2 + PAD_HALF, PAD_HALF), at_z(L / 2 - PAD_HALF, PAD_HALF)])]
    for toward, label in (("+z", "Площадка передняя"), ("-z", "Площадка задняя")):
        extrude(sketch(plane_z(0), pad, label), "boss", PAD_FACE, toward)
    gabarit()
    done("bosses")

    # ---- 4. valve bosses on the four diagonals at both ends; their inside goes with the cavity ---
    step("valve_bosses")
    diag = diagonal_planes()
    for i, plane in enumerate(diag):
        ref = sketch({"reference": plane}, valve_circles(VALVE_BOSS_R), "Клапанные приливы %d" % (i + 1))
        d.call("kompas_extrude", sketch_ref=ref, operation="boss", depth_mm=VALVE_FACE,
               direction="symmetric", target_body_ref=main_body())
    gabarit()
    done("valve_bosses")

    # ---- 5. cavity between the liner and the shell (A-A: open to the valve pockets) -------------
    step("jacket")
    revolve_x([(X_JACKET[0], R_LINER), (X_JACKET[1], R_LINER), (X_JACKET[1], R_JACKET),
               (X_JACKET[0], R_JACKET)], "cut", "Полость", target=main_body())
    done("jacket")

    # ---- 6. ring rib with its cored void and the oil-hole boss; bosses under the lug holes -------
    step("inner_bosses")
    ring = [(L / 2 - h, r) for r, h in RING_HALF] + [(L / 2 + h, r) for r, h in reversed(RING_HALF)]
    revolve_x(ring, "boss", "Пояс", target=main_body())
    (a, b), (r0, r1), c = VOID_X, VOID_R, VOID_CHAMFER
    revolve_x([(a + c, r0), (b - c, r0), (b, r0 + c), (b, r1 - c), (b - c, r1), (a + c, r1), (a, r1 - c),
               (a, r0 + c)], "cut", "Полость пояса", target=main_body())
    ref = sketch(plane_y(VOID_R[0] - 5), [circle(at_y(L / 2, 0), OIL_BOSS_R)], "Бобышка смазки")
    extrude(ref, "boss", RING_TOP - 5 - VOID_R[0], "+y")
    lug_holes = [(x, z) for x in (LUG_HOLE_X, L - LUG_HOLE_X) for z in (-LUG_HOLE_Z, LUG_HOLE_Z)]
    y0 = Y_TOP - M36_DEPTH - 15
    ref = sketch(plane_y(y0), [circle(at_y(x, z), LUG_BOSS_R) for x, z in lug_holes], "Бобышки лап")
    extrude(ref, "boss", R_JACKET + 5 - y0, "+y")
    done("inner_bosses")

    # ---- 7. bore: counterbore 410H11 x 8 at the left flange, 375H12, then 370H9 to the right ----
    step("bore")
    x_in, x_out = -FL_T - 1, L + FL_T + 1
    revolve_x([(x_in, 0), (x_in, BORE_CB_D / 2), (-FL_T + BORE_CB_DEPTH, BORE_CB_D / 2),
               (-FL_T + BORE_CB_DEPTH, BORE_L_D / 2), (X_BORE_STEP, BORE_L_D / 2),
               (X_BORE_STEP, BORE_R_D / 2), (x_out, BORE_R_D / 2), (x_out, 0)], "cut", "Расточка",
              target=main_body())
    gabarit()
    done("bore")

    # ---- 8. valve pockets 234 through to the bore, seats 244 x 10 -------------------------------
    step("valve_pockets")
    for i, plane in enumerate(diag):
        ref = sketch({"reference": plane}, valve_circles(VALVE_D / 2), "Клапанные гнёзда %d" % (i + 1))
        d.call("kompas_extrude", sketch_ref=ref, operation="cut", depth_mm=VALVE_FACE + 10,
               direction="symmetric", target_body_ref=main_body())
        for sign in (1, -1):
            seat = offset_plane(plane, sign * (VALVE_FACE - VALVE_CB_DEPTH),
                                "Сёдла %d%s" % (i + 1, "+" if sign > 0 else "-"))
            ref = sketch({"reference": seat}, valve_circles(VALVE_CB_D / 2),
                         "Выточки 244 %d%s" % (i + 1, "+" if sign > 0 else "-"))
            # INVARIANT: a cut with direction=positive removes AGAINST the sketch normal, so the
            # outward seat on the +normal side is "negative" and on the -normal side "positive".
            d.call("kompas_extrude", sketch_ref=ref, operation="cut", depth_mm=VALVE_CB_DEPTH + 5,
                   direction="negative" if sign > 0 else "positive", target_body_ref=main_body())
    gabarit()
    done("valve_pockets")

    # ---- 9. top opening 320 x 10 / 260 into the cavity, oil hole 40 / 20 / 10 ---------------------
    step("top_holes")
    cut_down(Y_TOP, [circle(at_y(L / 2, 0), TOP_CB_D / 2)], TOP_CB_DEPTH, "Выточка 320")
    cut_down(Y_TOP - TOP_CB_DEPTH, [circle(at_y(L / 2, 0), TOP_HOLE_D / 2)],
             Y_TOP - TOP_CB_DEPTH - R_JACKET + 10, "Окно 260")
    depth_to_bore = RING_TOP - BORE_L_D / 2 + 5
    for (dia, depth), label in zip(OIL, ("Смазка 40", "Смазка 20", "Смазка 10")):
        cut_down(RING_TOP, [circle(at_y(L / 2, 0), dia / 2)], depth or depth_to_bore, label)
    done("top_holes")

    # ---- 10. front pad: opening 168 and 4 x M16; back pad: opening into the cavity ------------
    step("pad_holes")
    cut = PAD_FACE - R_JACKET + 10
    extrude(sketch(plane_z(PAD_FACE), [circle(at_z(L / 2, 0), PAD_HOLE_D / 2)], "Окно 168"),
            "cut", cut, "-z")
    screws = [circle(at_z(L / 2 + sx * PAD_SCREW, sy * PAD_SCREW), M16_DRILL / 2)
              for sx in (-1, 1) for sy in (-1, 1)]
    extrude(sketch(plane_z(PAD_FACE), screws, "4 отв. M16"), "cut", M16_DEPTH, "-z")
    extrude(sketch(plane_z(-PAD_FACE), [circle(at_z(L / 2, 0), BACK_HOLE_D / 2)],
                   "Окно задней площадки"), "cut", cut, "+z")
    done("pad_holes")

    # ---- 11. end faces: 16 x M20 on 503 and 2 x M62 in the ears, both ends ----------------------
    step("end_holes")
    m20 = []
    for a in M20_ANGLES:
        for b in (a, -a, 180 - a, 180 + a):
            t = math.radians(b)
            m20.append(circle(at_x(PCD * math.cos(t), PCD * math.sin(t)), M20_DRILL / 2))
    m62 = [circle(at_x(0, s * EAR_Z), M62_DRILL / 2) for s in (-1, 1)]
    for x0, toward, tag in ((-FL_T, "+x", "слева"), (L + FL_T, "-x", "справа")):
        extrude(sketch(plane_x(x0), m20, "16 отв. M20 " + tag), "cut", M20_DEPTH, toward)
        extrude(sketch(plane_x(x0), m62, "2 отв. M62 " + tag), "cut", X_JACKET[0] + FL_T + 5, toward)
    done("end_holes")

    # ---- 12. lug holes: spot face 45 x 12, M36 drilled to 78 --------------------------------------
    step("lug_holes")
    cut_down(Y_TOP, [circle(at_y(x, z), M36_CB_D / 2) for x, z in lug_holes], M36_CB_DEPTH, "Цековка 45")
    cut_down(Y_TOP, [circle(at_y(x, z), M36_DRILL / 2) for x, z in lug_holes], M36_DEPTH, "4 отв. M36")
    gabarit()
    done("lug_holes")

    # ---- 13. result: volume, STEP, part file ----------------------------------------------------
    step("export")
    found = bodies()
    facts["body_count"] = len(found)
    m = d.call("kompas_measure", target_ref=main_body(), properties=["volume", "bbox", "centroid"])
    facts["measure"] = m
    print("   measure:", json.dumps(m, ensure_ascii=False)[:800])
    d.call("kompas_export_step", output_path=MODEL_STEP)
    d.call("kompas_save_document", target_path=MODEL_M3D)
    facts["ok"] = True
except Refused as exc:
    print("REFUSED:", exc)
    print(json.dumps(exc.env, ensure_ascii=False)[:3000])
    facts["refused"] = str(exc)
except SystemExit as exc:
    print(exc)
finally:
    with open(os.path.join(RUN_DIR, "facts.json"), "w", encoding="utf-8", newline="\n") as handle:
        json.dump(facts, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    if os.environ.get("KEEP_OPEN") != "1":
        d.close()
