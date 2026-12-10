"""Korpus (CNC Code lesson 3) built through KompasMCP by a scripted client, every call logged.

This is the sample run "по листу без агента": the headless agent is replaced by this script, so the
result is the upper bound of what the MCP tools can build from the same sheet. It is not a benchmark
run and is not scored as one.

INVARIANT: geometry is read from the vector PDF of the drawing (task input), never from the
reference STEP. Model frame: revolution axis = Z, base plane z = 0, side pads along Y, the
30-degree lug in XY.

Usage: <PY> -I bench/examples/korpus-selfbuild/korpus_build.py <run_dir> <host_dir>
"""
import json
import math
import os
import sys
import time

sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, os.path.dirname(__file__))
from kdrive import Driver, Refused  # noqa: E402

RUN_DIR = sys.argv[1]
HOST_DIR = sys.argv[2]
SKETCH_Y_SIGN = float(os.environ.get("XZ_SIGN", "-1"))  # local y of an xz sketch = SIGN * model z
STOP_AFTER = os.environ.get("STOP_AFTER", "")

# ---- dimensions (mm), from the drawing --------------------------------------------------------
R_FL, H_FL = 50.8, 6.35            # flange
R_BODY, H_SH = 38.1, 44.45         # body outer, shoulder
R_BOSS, H_BOSS = 19.05, 57.15      # middle boss
R_TOP, H_TOP = 9.525, 63.5         # top boss
T = 2.54                           # wall
RF = 2.54                          # unspecified radii
R_TOPRND = 1.52
PAD_R, PAD_Z, PAD_Y = 17.83, 31.67, 48.26
PAD_HOLE_R, PAD_CB_R, PAD_CB_D = 12.54 / 2, 25.24 / 2, 6.35
LUG_ANG = 30.0
LUG_U, LUG_V0, LUG_V1, LUG_Z0, LUG_Z1 = 43.18, -9.78, 9.27, 14.923, 36.936
LUG_HOLE_R, LUG_HOLE_Z = 12.51 / 2, 27.43
FL_HOLE_R, FL_HOLE_PCD_R = 4.76 / 2, 44.45
SMALL_HOLE_R = 6.35 / 2
SH_HOLE_X = 28.575

d = Driver(RUN_DIR, HOST_DIR)
facts = {"steps": []}

# INVARIANT: the body reference is taken from the ANSWER of the operation that just ran, never from a
# separate `kompas_list_bodies`: the kernel hands out a new body object on a form-building operation, and
# the answer carries the live reference (docs/decisions/contracts.md#body-refs-after-mutation). The list is
# kept only as a fallback for a build that does not publish the field.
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
        d.call("kompas_save_document", target_path=os.path.join(RUN_DIR, "stages", "%02d_%s.m3d" % (len(facts["steps"]), facts["steps"][-1])))
    print("== STEP", name, flush=True)
    facts["steps"].append(name)
    if STOP_AFTER and STOP_AFTER == name:
        raise SystemExit("stop requested after " + name)


def xz(r, z):
    return [r, SKETCH_Y_SIGN * z]


def arc_entity(center, start, end, through):
    """Arc by ends in LOCAL sketch coords; direction picked so that the arc passes `through`."""
    cx, cy = center
    radius = math.hypot(start[0] - cx, start[1] - cy)
    a0 = math.atan2(start[1] - cy, start[0] - cx)
    a1 = math.atan2(end[1] - cy, end[0] - cx)
    am = math.atan2(through[1] - cy, through[0] - cx)
    ccw_span = (a1 - a0) % (2 * math.pi)
    ccw_mid = (am - a0) % (2 * math.pi)
    clockwise = not (ccw_mid < ccw_span)
    return {"kind": "arc", "center_mm": [cx, cy], "radius_mm": radius,
            "start_point_mm": list(start), "end_point_mm": list(end), "clockwise": clockwise}


def profile_entities(items, mapper):
    """items: ('p', (r,z)) points and ('a', center, through) arcs in (r,z); a closed loop."""
    pts = list(items)
    n = len(pts)
    out = []
    i = 0
    while i < n:
        cur = pts[i]
        nxt = pts[(i + 1) % n]
        if cur[0] == "p" and nxt[0] == "p":
            a, b = mapper(*cur[1]), mapper(*nxt[1])
            if math.dist(a, b) > 1e-9:
                out.append({"kind": "line", "start_mm": a, "end_mm": b})
            i += 1
        elif cur[0] == "p" and nxt[0] == "a":
            after = pts[(i + 2) % n]
            out.append(arc_entity(mapper(*nxt[1]), mapper(*cur[1]), mapper(*after[1]), mapper(*nxt[2])))
            i += 2
        else:
            i += 1
    return out


def arc_pts(c, rad, a_start, a_end):
    """(start point, arc marker, end point) for an arc from angle a_start to a_end (deg) the short way."""
    s = (c[0] + rad * math.cos(math.radians(a_start)), c[1] + rad * math.sin(math.radians(a_start)))
    e = (c[0] + rad * math.cos(math.radians(a_end)), c[1] + rad * math.sin(math.radians(a_end)))
    am = math.radians((a_start + a_end) / 2)
    m = (c[0] + rad * math.cos(am), c[1] + rad * math.sin(am))
    return [("p", s), ("a", c, m), ("p", e)]


def sketch(plane, entities, name):
    sk = d.call("kompas_create_sketch", plane=plane, name=name)
    ref = sk["id"]
    d.call("kompas_edit_sketch", sketch_ref=ref, mode="append", entities=entities)
    d.call("kompas_finish_sketch", sketch_ref=ref, require_closed_profile=True)
    return ref


def body_ref():
    if LAST.get("body"):
        return LAST["body"]
    bodies = d.call("kompas_list_bodies")
    return bodies[0]["body_ref"] if bodies else None


def gabarit():
    ctx = d.call("kompas_get_context", detail="full")
    print("   gabarit:", json.dumps(ctx.get("gabarit"), ensure_ascii=False), "bodies", ctx.get("body_count"),
          "features", ctx.get("feature_count"))
    return ctx


try:
    d.call("kompas_acquire_session")
    app = d.call("kompas_connect", mode="launch", make_visible=False)
    d.app = app["application_id"]
    doc = d.call("kompas_create_document", application_id=d.app, kind="part", name="Корпус", marking="Корпус")
    d.doc = doc["id"]
    d.rev = doc["revision"]

    # ---- 1. outer solid of revolution with its unspecified radii -------------------------------
    step("outer")
    outer = [("p", (0, 0)), ("p", (R_FL, 0)),
             *arc_pts((R_FL - RF, H_FL - RF), RF, 0, 90),
             *arc_pts((R_BODY + RF, H_FL + RF), RF, -90, -180),
             *arc_pts((R_BODY - RF, H_SH - RF), RF, 0, 90),
             *arc_pts((R_BOSS + RF, H_SH + RF), RF, -90, -180),
             *arc_pts((R_BOSS - RF, H_BOSS - RF), RF, 0, 90),
             *arc_pts((R_TOP + RF, H_BOSS + RF), RF, -90, -180),
             *arc_pts((R_TOP - R_TOPRND, H_TOP - R_TOPRND), R_TOPRND, 0, 90),
             ("p", (0, H_TOP))]
    ents = profile_entities(outer, xz)
    ref = sketch({"base": "xz"}, ents, "Наружный контур")
    d.call("kompas_rotated", sketch_ref=ref, operation="base", angle_deg=360,
           axis_point1_mm=[0, 0, 0], axis_point2_mm=[0, 0, 1])
    ctx = gabarit()
    body = body_ref()
    facts["body"] = body

    # ---- 2. side pads: one cylinder along Y, axis at z = PAD_Z ---------------------------------
    step("pads")
    pad = [{"kind": "polyline", "closed": True,
            "points_mm": [[0, -PAD_Y], [PAD_R, -PAD_Y], [PAD_R, PAD_Y], [0, PAD_Y]]}]
    ref = sketch({"base": "xy", "offset_mm": PAD_Z}, pad, "Прилив")
    d.call("kompas_rotated", sketch_ref=ref, operation="boss", angle_deg=360,
           axis_point1_mm=[0, -PAD_Y, PAD_Z], axis_point2_mm=[0, PAD_Y, PAD_Z], target_body_ref=body_ref())
    gabarit()

    # ---- 3. 30-degree lug: block in XY extruded up -----------------------------------------------
    step("lug")
    c, s = math.cos(math.radians(LUG_ANG)), math.sin(math.radians(LUG_ANG))

    def uv(u, v):
        return [u * c - v * s, u * s + v * c]
    lug = [{"kind": "polyline", "closed": True,
            "points_mm": [uv(30, LUG_V0), uv(LUG_U, LUG_V0), uv(LUG_U, LUG_V1), uv(30, LUG_V1)]}]
    ref = sketch({"base": "xy", "offset_mm": LUG_Z0}, lug, "Бобышка")
    d.call("kompas_extrude", sketch_ref=ref, operation="boss", depth_mm=LUG_Z1 - LUG_Z0,
           material_toward="+z", target_body_ref=body_ref())
    gabarit()

    # ---- 4. inner cavity: revolve cut with its radii --------------------------------------------
    step("cavity")
    ri, rbi, rti = R_BODY - T, R_BOSS - T, R_TOP - T
    zi, zbi, zti = H_SH - T, H_BOSS - T, H_TOP - T
    cavity = [("p", (0, -1)), ("p", (R_BODY, -1)),
              *arc_pts((R_BODY, RF), RF, -90, -180),
              *arc_pts((ri - RF, zi - RF), RF, 0, 90),
              *arc_pts((R_BOSS, zi + RF), RF, -90, -180),
              *arc_pts((rbi - RF, zbi - RF), RF, 0, 90),
              *arc_pts((R_TOP, zbi + RF), RF, -90, -180),
              ("p", (rti, zti)), ("p", (0, zti))]
    ents = profile_entities(cavity, xz)
    ref = sketch({"base": "xz"}, ents, "Полость")
    d.call("kompas_rotated", sketch_ref=ref, operation="cut", angle_deg=360,
           axis_point1_mm=[0, 0, 0], axis_point2_mm=[0, 0, 1], target_body_ref=body_ref())
    gabarit()

    # ---- 5. holes ---------------------------------------------------------------------------------
    step("pad_holes")
    y0, y1, y2 = 30.0, PAD_Y - PAD_CB_D, PAD_Y + 2
    half = [[0, y0], [PAD_HOLE_R, y0], [PAD_HOLE_R, y1], [PAD_CB_R, y1], [PAD_CB_R, y2], [0, y2]]
    holes = [{"kind": "polyline", "closed": True, "points_mm": half},
             {"kind": "polyline", "closed": True, "points_mm": [[x, -y] for x, y in half]}]
    ref = sketch({"base": "xy", "offset_mm": PAD_Z}, holes, "Отверстия приливов")
    d.call("kompas_rotated", sketch_ref=ref, operation="cut", angle_deg=360,
           axis_point1_mm=[0, -60, PAD_Z], axis_point2_mm=[0, 60, PAD_Z], target_body_ref=body_ref())

    step("lug_hole")
    lh = [{"kind": "polyline", "closed": True,
           "points_mm": [uv(30, 0), uv(LUG_U + 2, 0), uv(LUG_U + 2, LUG_HOLE_R), uv(30, LUG_HOLE_R)]}]
    ref = sketch({"base": "xy", "offset_mm": LUG_HOLE_Z}, lh, "Отверстие бобышки")
    d.call("kompas_rotated", sketch_ref=ref, operation="cut", angle_deg=360,
           axis_point1_mm=uv(30, 0) + [LUG_HOLE_Z], axis_point2_mm=uv(LUG_U + 2, 0) + [LUG_HOLE_Z],
           target_body_ref=body_ref())

    step("flange_holes")
    fh = [{"kind": "circle", "radius_mm": FL_HOLE_R,
           "center_mm": [FL_HOLE_PCD_R * math.cos(math.radians(45 * k)),
                         FL_HOLE_PCD_R * math.sin(math.radians(45 * k))]} for k in range(8)]
    ref = sketch({"base": "xy"}, fh, "Отверстия фланца")
    d.call("kompas_extrude", sketch_ref=ref, operation="cut", depth_mm=H_FL, material_toward="+z",
           target_body_ref=body_ref())

    step("top_holes")
    th = [{"kind": "circle", "radius_mm": SMALL_HOLE_R, "center_mm": [x, 0]} for x in (0, -SH_HOLE_X, SH_HOLE_X)]
    ref = sketch({"base": "xy", "offset_mm": H_TOP + 0.5}, th, "Отверстия верха")
    d.call("kompas_extrude", sketch_ref=ref, operation="cut", depth_mm=25, material_toward="-z",
           target_body_ref=body_ref())
    gabarit()
    step("export_unfilleted")
    out = os.path.join(RUN_DIR, "out")
    os.makedirs(out, exist_ok=True)
    d.call("kompas_export_step", output_path=os.path.join(out, "model_nofillet.step"))

    # ---- 6. fillets on the pad and lug junctions: edges found by geometry, never by position ----
    # INVARIANT: the READ is narrowed (kind of curve, box around the feature, radius) and the pick below
    # still decides by measured vertices: the filter only keeps the answer from carrying 96 edges of the
    # whole body to find 1..3 (docs/decisions/adapter-core.md#topology-filter). The boxes follow from the
    # same drawing numbers the pick uses, with slack, never from what a run happened to return.
    def edges(**filters):
        args = {"body_ref": body_ref(), "include": "edges"}
        args.update({key: value for key, value in filters.items() if value is not None})
        topo = d.call("kompas_read_topology", **args)
        return topo.get("edges") or []

    def box(points, pad):
        out = []
        for axis in range(3):
            values = [p[axis] for p in points]
            out.append([min(values) - pad, max(values) + pad])
        return {"min_mm": [b[0] for b in out], "max_mm": [b[1] for b in out]}

    # The pad meets the body on the circles where the pad cylinder (axis Y, radius PAD_R at z = PAD_Z)
    # cuts each body cylinder; every such edge lies inside the box below, which also keeps the pad's own
    # ends out (they are the `pad_end` group). Each junction gets its own box: the shoulder is a flat
    # ring at one z, the boss meets a smaller cylinder.
    PAD_JOINT = dict(x=(PAD_R + 1.2,), y=(R_BODY + 1.0,), z=(PAD_Z - PAD_R - 1.0, PAD_Z + PAD_R + 1.0))
    PAD_REGION = {"min_mm": [-PAD_JOINT["x"][0], -PAD_JOINT["y"][0], PAD_JOINT["z"][0]],
                  "max_mm": [PAD_JOINT["x"][0], PAD_JOINT["y"][0], PAD_JOINT["z"][1]]}
    PAD_SHOULDER_REGION = {"min_mm": [-PAD_R - 1.2, -PAD_Y - 1.0, H_SH - 1.0],
                           "max_mm": [PAD_R + 1.2, PAD_Y + 1.0, H_SH + 1.0]}
    PAD_BOSS_REGION = {"min_mm": [-PAD_R - 1.2, -R_BOSS - 1.0, PAD_Z - PAD_R - 1.0],
                       "max_mm": [PAD_R + 1.2, R_BOSS + 1.0, PAD_Z + PAD_R + 1.0]}
    LUG_REGION = box([uv(u, v) + [z] for u in (30, LUG_U) for v in (LUG_V0, LUG_V1)
                      for z in (LUG_Z0, LUG_Z1)], 5)

    def on_pad(p, tol=0.05):
        return abs(math.hypot(p[0], p[2] - PAD_Z) - PAD_R) < tol

    def on_cyl_z(p, r, tol=0.05):
        return abs(math.hypot(p[0], p[1]) - r) < tol

    def lug_uvz(p):
        return (p[0] * c + p[1] * s, -p[0] * s + p[1] * c, p[2])

    # INVARIANT: an edge is chosen by its measured vertices, never by an index: the tree order of
    # edges is not part of the contract and moved between steps of the same build.
    groups = [
        ("pad_x_body", RF, dict(region_mm=PAD_REGION),
         lambda e: all(on_pad(v) and on_cyl_z(v, R_BODY) for v in e["vertices_mm"])),
        ("pad_end", RF, dict(curve_types=["circle"], radius_range_mm=[PAD_R - 0.01, PAD_R + 0.01]),
         lambda e: e.get("curve_type") == "circle" and abs((e.get("radius_mm") or 0) - PAD_R) < 0.01),
        ("pad_x_shoulder", RF, dict(region_mm=PAD_SHOULDER_REGION),
         lambda e: all(on_pad(v) and abs(v[2] - H_SH) < 0.05 for v in e["vertices_mm"])),
        ("pad_x_boss", RF, dict(region_mm=PAD_BOSS_REGION),
         lambda e: all(on_pad(v) and on_cyl_z(v, R_BOSS) for v in e["vertices_mm"])),
        ("lug_face", R_TOPRND, dict(curve_types=["line"], region_mm=LUG_REGION),
         lambda e: all(abs(lug_uvz(v)[0] - LUG_U) < 0.05 for v in e["vertices_mm"])
         and e.get("curve_type") == "line"),
        ("lug_x_body_sides", RF, dict(curve_types=["line"], region_mm=LUG_REGION),
         lambda e: e.get("curve_type") == "line" and all(
            on_cyl_z(v, R_BODY) and LUG_V0 - 0.05 <= lug_uvz(v)[1] <= LUG_V1 + 0.05
            and LUG_Z0 - 0.05 <= v[2] <= LUG_Z1 + 0.05 for v in e["vertices_mm"])),
        ("lug_x_body_top_bottom", R_TOPRND,
         dict(curve_types=["arc", "circle", "other"], region_mm=LUG_REGION),
         lambda e: e.get("curve_type") != "line" and all(
            on_cyl_z(v, R_BODY, 0.6) and LUG_V0 - 3 <= lug_uvz(v)[1] <= LUG_V1 + 3
            and (abs(v[2] - LUG_Z0) < 0.05 or abs(v[2] - LUG_Z1) < 0.05) for v in e["vertices_mm"])),
    ]
    facts["fillets"] = {}
    filters_used = {}
    for name, radius, filters, pick in groups:
        step("fillet_" + name)
        chosen = [e for e in edges(**filters) if e.get("vertices_mm") and pick(e)]
        filters_used[name] = filters
        print("   %s: %d edges %s" % (name, len(chosen), [(e["curve_type"], round(e.get("length_mm") or 0, 2)) for e in chosen]))
        if not chosen:
            facts["fillets"][name] = "no_edges"
            continue
        try:
            d.call("kompas_fillet", edge_refs=[e["edge_ref"] for e in chosen], radius_mm=radius)
            facts["fillets"][name] = "ok %d" % len(chosen)
        except Refused as exc:
            facts["fillets"][name] = "refused %s" % ((exc.env.get("error") or {}).get("code"))
            ok = 0
            for e in chosen:
                fresh = [x for x in edges(**filters) if x.get("vertices_mm") and pick(x)
                         and x["vertices_mm"] == e["vertices_mm"]]
                if not fresh:
                    continue
                try:
                    d.call("kompas_fillet", edge_refs=[fresh[0]["edge_ref"]], radius_mm=radius)
                    ok += 1
                except Refused:
                    pass
            facts["fillets"][name] += "; single ok %d/%d" % (ok, len(chosen))
    facts["edge_filters"] = filters_used
    gabarit()
    step("export")
    d.call("kompas_export_step", output_path=os.path.join(out, "model.step"))
    d.call("kompas_save_document", target_path=os.path.join(out, "korpus.m3d"))
    facts["ok"] = True
except Refused as exc:
    print("REFUSED:", exc)
    print(json.dumps(exc.env, ensure_ascii=False)[:3000])
    facts["refused"] = str(exc)
except SystemExit as exc:
    print(exc)
finally:
    with open(os.path.join(RUN_DIR, "facts.json"), "w", encoding="utf-8") as handle:
        json.dump(facts, handle, ensure_ascii=False, indent=2)
    if os.environ.get("KEEP_OPEN") != "1":
        d.close()
