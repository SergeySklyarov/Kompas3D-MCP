"""Boolean difference bodies of one attempt against the reference, inside the OCCT environment.

WHY THIS EXISTS. `docs/decisions/bench.md#viewer-diff`: the site shows the extra and the missing
material of an attempt as EXACT bodies, cut by the kernel on the same files and in the same frame
that the judge measured. `result \\ reference` is the material the part has and the reference has
not (red on the page), `reference \\ result` is the material the reference has and the part has not
(blue). A picture of an approximation would claim a measurement it does not have (TZ §4.3).

WHY THE GREY LAYER IS `result ∩ reference` AND NOT THE WHOLE PART. INVARIANT: the layers of the
scene must not share a face with the same normal side. MEASURED: the whole part carries the extra
material's own outer surface, so the grey and red bodies fight for the same depth and the part is
covered with a grey-red moire. The common material touches the extra and the missing layer only on
a face that their own outer surface hides, so each layer reads on its own.

WHY THE ALIGNMENT IS `geom-verify.py`'s. The judge put the model into the reference frame before
measuring the IoU, so the cuts are made in that frame and nowhere else: a second alignment would be
a second measurement of the same pair. `--align` takes the task's mode, exactly as the judge's call.

WHY THE PICTURES COME FROM `bench-site-preview.py`. The previews of one task are rendered through
ONE camera solved from the reference box; the difference layers are rendered through the same
camera, so a layer lies on the preview and on the other layers.

WHAT AN EMPTY DIFFERENCE IS. A cut with no material left is recorded as `empty: true` and gets no
file: an empty GLB would be a picture that promises a body (TZ §4.3), and an empty PNG a white box.

Usage (the OCCT environment `<venv>` lives outside the product tree):
  <venv>\\Scripts\\python.exe -I scripts\\bench-site-diff.py <job.json>
  <venv>\\Scripts\\python.exe -I scripts\\bench-site-diff.py --self-test

The job is written by `bench-site.py`: {"reference", "align", "tol", "orbit", "field_of_view",
"fill", "width", "height", "deflection" (optional, 0.6), "items": [{"model", "out"}]}. Every item
writes `<out>/diff.json` and the files it names; a refusal is a record of its own, not a crash.

Exit code 0 - every item recorded, 2 - the job itself is unusable.
"""

import argparse
import importlib.util
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
# INVARIANT: two colour spaces, because two writers. The GLB material takes RGB in 0..1, the PNG
# renderer multiplies a 0..255 body colour by its shading. The shades are the page's own: the grey of
# every preview, the red of the fail pill, the blue of the site's accent.
GREY = ((0.55, 0.58, 0.62), (140, 148, 158))
RED = ((0.86, 0.15, 0.12), (220, 38, 38))
BLUE = ((0.13, 0.39, 0.92), (37, 99, 235))
COLOURS = {"shared": GREY, "extra": RED, "missing": BLUE}
# The parts of one comparison are told apart by a shade, because one scene has no captions per body.
# INVARIANT: the shade is a LABEL next to the words of the page's legend, never the only label.
COMPARE_SHADES = ((0.55, 0.58, 0.62), (0.78, 0.80, 0.84), (0.33, 0.35, 0.39))
# INVARIANT: a cut smaller than this share of the reference is the kernel's noise, not material.
# MEASURED: two identical solids answer a symmetric difference that is pure fuzz, and a cut of that
# size has no body to show, so the page must say `нет` instead of naming a volume it cannot draw.
EMPTY_SHARE = 1e-6
# INVARIANT: the two cuts and the kernel's own symmetric difference describe the same pair, so their
# volumes may differ by the kernel's fuzz and nothing more; beyond this share of the reference the
# booleans contradict each other and no body of theirs may be shown.
# MEASURED: a pair whose faces coincide made one cut report shared material that the other did not
# see, while the recorded runs stay inside the kernel's fuzz.
# History: docs/decisions/bench.md#viewer-diff
CUT_AGREEMENT = 0.005


def load_module(name, filename):
    spec = importlib.util.spec_from_file_location(name, os.path.join(HERE, filename))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


READER = None
WRITER = None
PREVIEW = None


def modules():
    """The three instruments this one stands on: the reader, the GLB writer and the renderer."""
    global READER, WRITER, PREVIEW
    if READER is None:
        READER = load_module("geom_verify", "geom-verify.py")
        WRITER = load_module("bench_site_glb", "bench-site-glb.py")
        PREVIEW = load_module("bench_site_preview", "bench-site-preview.py")
    return READER, WRITER, PREVIEW


def boolean(kind, body, tool):
    """The kernel's boolean of two solids - `cut` or `common`; None when no solid is left."""
    from OCP.BRepAlgoAPI import BRepAlgoAPI_Common, BRepAlgoAPI_Cut
    from OCP.TopAbs import TopAbs_SOLID

    operation = {"cut": BRepAlgoAPI_Cut, "common": BRepAlgoAPI_Common}[kind](body, tool)
    operation.Build()
    if not operation.IsDone() or operation.Shape().IsNull():
        raise RuntimeError("boolean_failed: the %s did not build" % kind)
    result = operation.Shape()
    gv, _, _ = modules()
    if gv.count_of(result, TopAbs_SOLID) == 0:
        return None
    return result


def layer(shape, out_dir, name, colours, camera, job):
    """One layer: its volume and box, then the GLB and PNG that show it.

    INVARIANT: the volume and the box are measured BEFORE the writer meshes the body. MEASURED: the
    kernel answers a wrong volume for a shape whose faces already carry a triangulation, so a mesh
    built by an earlier layer must not be in place when the next number is taken.
    """
    gv, writer, preview = modules()
    volume = gv.volume_of(shape)
    box = gv.measure(shape)["bbox"]
    # INVARIANT: the sink meshes a COPY of the body. MEASURED: a boolean result shares faces with its
    # arguments, a face that carries a triangulation makes the next operation answer a wrong volume,
    # and the batch job keeps the reference alive across attempts - so the shared faces stay clean.
    from OCP.BRepBuilderAPI import BRepBuilderAPI_Copy
    body = BRepBuilderAPI_Copy(shape).Shape()
    glb = name + ".glb"
    png = name + ".png"
    writer.write_glb(body, os.path.join(out_dir, glb), job["deflection"], colours[0])
    triangles = preview.triangles_of(body, job["deflection"])
    image = preview.render(triangles, camera, job["width"], job["height"], colours[1])
    preview.write_png(os.path.join(out_dir, png), image)
    return {"volume": volume, "empty": False, "glb": glb, "png": png,
            "bbox": box, "triangles": len(triangles)}


def measure_attempt(job, item, reference_shape, reference_measure, camera):
    """The record of one attempt: the common material, the two differences, or a named refusal."""
    gv, _, _ = modules()
    record = {"model": item["model"], "align": job["align"], "tolerance_mm": job["tol"],
              "camera": camera, "reference_volume": reference_measure["volume"]}
    try:
        model_shape, _units = gv.read_shape(item["model"], "model")
    except gv.Refused as exc:
        record.update({"refused": exc.reason, "detail": exc.detail})
        return record
    model_measure = gv.measure(model_shape)
    record["model_volume"] = model_measure["volume"]
    try:
        aligned, note = gv.align(model_shape, model_measure, reference_measure, job["align"])
    except gv.Refused as exc:
        record.update({"refused": exc.reason, "detail": exc.detail})
        return record
    record["align_note"] = note
    if note:
        model_measure = gv.measure(aligned)
        record["model_volume"] = model_measure["volume"]
    floor = EMPTY_SHARE * abs(reference_measure["volume"])
    bodies = {}
    try:
        volumes = {}
        for name, kind, body, tool in (("extra", "cut", aligned, reference_shape),
                                       ("missing", "cut", reference_shape, aligned),
                                       ("shared", "common", aligned, reference_shape)):
            difference = boolean(kind, body, tool)
            volumes[name] = 0.0 if difference is None else gv.volume_of(difference)
            bodies[name] = None if volumes[name] <= floor else difference
        # INVARIANT: the judge's own symmetric difference of the SAME pair confirms the cuts.
        # MEASURED: the kernel contradicts itself on coincident faces - one cut found shared material
        # that the other and the common-volume route did not. Such a pair gets a named refusal,
        # because two numbers that disagree are not a measurement (TZ §4.3). The number is read
        # without the judge's unmeasurable-pair guard: it decides nothing here.
        judge = gv.symmetric_difference(aligned, reference_shape, model_measure["volume"],
                                        reference_measure["volume"], confirm=False)
    except Exception as exc:  # noqa: BLE001 - a kernel failure is a named refusal
        record.update({"refused": "boolean_failed", "detail": str(exc)})
        return record
    total = volumes["extra"] + volumes["missing"]
    record["judge_symdiff"] = judge
    if abs(total - judge) > CUT_AGREEMENT * abs(reference_measure["volume"]):
        record.update({"refused": "boolean_inconsistent", "symdiff": total,
                       "detail": "the two cuts give %.3f mm3, the symmetric difference of the same "
                                 "pair gives %.3f mm3: the boolean operations disagree"
                                 % (total, judge)})
        return record
    os.makedirs(item["out"], exist_ok=True)
    for name in ("shared", "extra", "missing"):
        if bodies[name] is None:
            record[name] = {"volume": 0.0, "empty": True, "glb": None, "png": None, "bbox": None}
        else:
            record[name] = layer(bodies[name], item["out"], name, COLOURS[name], camera, job)
    record["scenes"] = scenes(item["out"], bodies, job)
    record["symdiff"] = total
    return record


def copies(pairs):
    """Deep copies of the bodies: a writer meshes what it gets, and a mesh on a shared face is what
    makes the next boolean of the same reference answer a wrong volume (see `layer`). MEASURED: a
    batch whose first attempt wrote its scenes read the second attempt's reference as already meshed
    and reported a difference many times larger than the one that pair has.
    History: docs/decisions/bench.md#viewer-diff
    """
    from OCP.BRepBuilderAPI import BRepBuilderAPI_Copy
    return [(BRepBuilderAPI_Copy(shape).Shape(), colour) for shape, colour in pairs]


def scenes(out_dir, bodies, job):
    """The one scene the page turns: the common material with the differences, and with each alone.

    INVARIANT: the bodies share ONE coordinate system and one depth buffer, so a layer sits exactly
    where it was cut and a difference sits on the material it belongs to. MEASURED: separate viewers
    cannot do this - `model-viewer` frames every model by its own box. The grey body is the common
    material, never the whole part (see the module docstring).
    History: docs/decisions/bench.md#viewer-diff
    """
    _, writer, _ = modules()
    written = {}
    for name, layers in (("all", ("shared", "extra", "missing")),
                         ("extra", ("shared", "extra")),
                         ("missing", ("shared", "missing"))):
        present = [(bodies[layer], COLOURS[layer][0]) for layer in layers
                   if bodies[layer] is not None]
        glb = "diff-%s.glb" % name
        writer.write_glb_bodies(copies(present), os.path.join(out_dir, glb), job["deflection"])
        written[name] = glb
    return written


def compare_scene(job, reference_measure, camera):
    """One scene of the compared parts in a row: their real sizes, one frame, one scale.

    INVARIANT: a body keeps its own geometry and is only MOVED aside by its own width, so a part that
    is twice too big looks twice too big (TZ §4.2). MEASURED: `model-viewer` frames each model by its
    own bounding box, so separate viewers would normalise exactly what the reader must see.
    """
    gv, writer, _ = modules()
    reference_box = reference_measure["bbox"]
    gap = 0.2 * (reference_box[3] - reference_box[0])
    bodies, facts, offset, note = [], [], 0.0, None
    for index, item in enumerate(job["compare"]["items"]):
        try:
            shape, _units = gv.read_shape(item["model"], "model")
            measure = gv.measure(shape)
            aligned, note = gv.align(shape, measure, reference_measure, job["align"])
        except gv.Refused as exc:
            return {"refused": exc.reason, "detail": exc.detail,
                    "camera": camera, "align": job["align"]}
        box = gv.measure(aligned)["bbox"]
        width = box[3] - box[0]
        placed = gv.affine(aligned, gv.identity(), [offset - box[0], 0.0, 0.0])
        shade = COMPARE_SHADES[index % len(COMPARE_SHADES)]
        bodies.append((placed, shade))
        facts.append({"model": item["model"], "width": width,
                      "volume": gv.measure(aligned)["volume"],
                      "colour": "#%02x%02x%02x" % tuple(int(round(255.0 * value))
                                                        for value in shade),
                      "bbox": [offset, box[1], box[2], offset + width, box[4], box[5]]})
        offset += width + gap
    if len(bodies) < 2:
        return {"refused": "too_few_bodies", "detail": "%d bodies" % len(bodies),
                "camera": camera, "align": job["align"]}
    out = job["compare"]["out"]
    os.makedirs(out, exist_ok=True)
    writer.write_glb_bodies(bodies, os.path.join(out, "compare.glb"), job["deflection"])
    return {"glb": "compare.glb", "align": job["align"], "note": note,
            "models": [item["model"] for item in job["compare"]["items"]], "bodies": facts,
            "camera": camera}


def convert(job):
    gv, _, preview = modules()
    job["deflection"] = float(job.get("deflection") or 0.6)
    reference_shape, _units = gv.read_shape(job["reference"], "reference")
    reference_measure = gv.measure(reference_shape)
    camera = preview.camera_from_box(reference_measure["bbox"],
                                     job.get("orbit") or {"theta": 35, "phi": 62},
                                     float(job.get("field_of_view") or 45.0),
                                     float(job.get("fill") or 0.92),
                                     float(job["width"]) / float(job["height"]))
    written = []
    for item in job["items"]:
        record = measure_attempt(job, item, reference_shape, reference_measure, camera)
        os.makedirs(item["out"], exist_ok=True)
        path = os.path.join(item["out"], "diff.json")
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            json.dump(record, handle, ensure_ascii=False, indent=2)
            handle.write("\n")
        written.append(record)
    compared = None
    if job.get("compare"):
        compared = compare_scene(job, reference_measure, camera)
        out = job["compare"]["out"]
        os.makedirs(out, exist_ok=True)
        with open(os.path.join(out, "compare.json"), "w", encoding="utf-8", newline="\n") as handle:
            json.dump(compared, handle, ensure_ascii=False, indent=2)
            handle.write("\n")
    return camera, written, compared


def self_test():
    """A moved pocket, an identical part and a rotated copy: the volumes and the files, measured.

    INVARIANT: `extra + missing` is the judge's own symmetric difference of the same pair, so the two
    pictures and the `symdiff` row of a run are one measurement; the common material plus the extra
    one is the part; an empty difference writes no file.
    """
    import struct
    import tempfile

    from OCP.BRepAlgoAPI import BRepAlgoAPI_Cut
    from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
    from OCP.STEPControl import STEPControl_AsIs, STEPControl_Writer
    from OCP.gp import gp_Ax1, gp_Dir, gp_Pnt, gp_Trsf
    from OCP.BRepBuilderAPI import BRepBuilderAPI_Transform

    gv, _, _ = modules()
    checks = []

    def check(ok, detail):
        print(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)

    root = tempfile.mkdtemp(prefix="bench-diff-")

    def materials(path):
        """The materials of a GLB: one per coloured body, so the count is the count of bodies."""
        data = open(path, "rb").read()
        length = struct.unpack("<I", data[12:16])[0]
        return json.loads(data[20:20 + length].decode("utf-8")).get("materials") or []

    def write(shape, name):
        path = os.path.join(root, name + ".step")
        writer = STEPControl_Writer()
        writer.Transfer(shape, STEPControl_AsIs)
        if writer.Write(path) != 1:
            raise RuntimeError("step write failed: %s" % path)
        return path

    plate = BRepPrimAPI_MakeBox(gp_Pnt(0.0, 0.0, 0.0), 100.0, 60.0, 10.0).Shape()

    def pocketed(x0):
        tool = BRepPrimAPI_MakeBox(gp_Pnt(x0, 20.0, -1.0), 20.0, 20.0, 12.0).Shape()
        return BRepAlgoAPI_Cut(plate, tool).Shape()

    reference = write(pocketed(20.0), "reference")
    moved = write(pocketed(30.0), "moved")
    rotation = gp_Trsf()
    rotation.SetRotation(gp_Ax1(gp_Pnt(0.0, 0.0, 0.0), gp_Dir(0.0, 0.0, 1.0)), 0.5)
    turned = BRepBuilderAPI_Transform(pocketed(20.0), rotation, True).Shape()
    turned_path = write(turned, "turned")
    job = {"reference": reference, "align": "none", "tol": 0.1, "orbit": {"theta": 35, "phi": 62},
           "field_of_view": 45.0, "fill": 0.92, "width": 120, "height": 90, "deflection": 0.6,
           "items": [{"model": moved, "out": os.path.join(root, "moved")},
                     {"model": reference, "out": os.path.join(root, "same")}]}
    camera, written, _compared = convert(job)
    first = written[0]
    check(abs(first["extra"]["volume"] - 2000.0) < 1e-6
          and abs(first["missing"]["volume"] - 2000.0) < 1e-6,
          "a pocket moved by 10 mm leaves 2000 mm3 extra and 2000 mm3 missing")
    check(abs(first["shared"]["volume"] - 54000.0) < 1e-6
          and abs(first["shared"]["volume"] + first["extra"]["volume"]
                  - first["model_volume"]) < 1e-6,
          "the common material is the part minus its extra material, %s mm3"
          % first["shared"]["volume"])
    judge = gv.symmetric_difference(gv.read_shape(moved, "model")[0],
                                    gv.read_shape(reference, "reference")[0],
                                    first["model_volume"], first["reference_volume"])
    check(abs(first["symdiff"] - judge) <= 1e-6 * first["reference_volume"],
          "the two cuts add up to the judge's symmetric difference: %.3f against %.3f"
          % (first["symdiff"], judge))
    for name in ("shared", "extra", "missing"):
        path = os.path.join(root, "moved", name + ".glb")
        check(os.path.isfile(path) and os.path.getsize(path) > 0,
              "the %s layer has a GLB with a body in it" % name)
        image = open(os.path.join(root, "moved", name + ".png"), "rb").read()
        check(image[:8] == b"\x89PNG\r\n\x1a\n", "the %s layer has a PNG" % name)
    same = written[1]
    check(same["extra"]["empty"] and same["missing"]["empty"]
          and not same["shared"]["empty"]
          and not os.path.isfile(os.path.join(root, "same", "extra.glb")),
          "an identical part has no difference and writes no empty file")
    check(same["extra"]["volume"] == 0.0 and abs(same["symdiff"]) <= 1e-6,
          "an empty difference is recorded as zero, not left out")
    turned_job = dict(job, align="principal",
                      items=[{"model": turned_path, "out": os.path.join(root, "turned")}])
    _, turned_written, _unused = convert(turned_job)
    turned_record = turned_written[0]
    check("refused" not in turned_record and turned_record["extra"]["empty"]
          and turned_record["missing"]["empty"],
          "a rotated copy of the reference coincides with it after the judge's principal alignment")
    check(all(entry["camera"]["radius"] > 0 for entry in written),
          "every attempt is recorded with the camera of its task")
    for name in ("all", "extra", "missing"):
        path = os.path.join(root, "moved", "diff-%s.glb" % name)
        check(os.path.isfile(path) and os.path.getsize(path) > 0,
              "the scene %s has one GLB with the common material and that layer" % name)
    check(len(materials(os.path.join(root, "moved", "diff-all.glb"))) == 3
          and len(materials(os.path.join(root, "moved", "diff-extra.glb"))) == 2,
          "the all-scene holds three bodies and the extra scene two")
    # INVARIANT: the compared parts keep their own sizes and are only moved apart (TZ §4.2).
    two = dict(job, compare={"out": os.path.join(root, "compare"),
                             "items": [{"model": moved}, {"model": reference}]})
    _, _, compared = convert(two)
    widths = [body["width"] for body in compared["bodies"]]
    check(len(compared["bodies"]) == 2 and abs(widths[0] - 100.0) < 1e-6
          and abs(widths[1] - 100.0) < 1e-6,
          "the compare scene keeps both parts at their own width: %s" % (widths,))
    check(compared["bodies"][1]["bbox"][0] > compared["bodies"][0]["bbox"][3],
          "the compared parts stand side by side and do not overlap")
    check(os.path.isfile(os.path.join(root, "compare", "compare.glb")),
          "the compare scene is one GLB, so its parts share one scale")
    # INVARIANT: a pair whose two booleans contradict each other is refused, not drawn. MEASURED:
    # the kernel did contradict itself on coincident faces, so the guard is fed a symmetric difference
    # that the two cuts cannot confirm.
    real_difference = gv.symmetric_difference
    gv.symmetric_difference = lambda *args, **kwargs: 10.0 * real_difference(*args, **kwargs)
    try:
        _, contradicted, _unused = convert(dict(job, items=[{"model": moved,
                                                             "out": os.path.join(root,
                                                                                 "contradicted")}]))
    finally:
        gv.symmetric_difference = real_difference
    check(contradicted[0].get("refused") == "boolean_inconsistent"
          and not os.path.isfile(os.path.join(root, "contradicted", "extra.glb")),
          "two booleans that contradict each other are refused and draw no body")
    print("SELF-TEST %s %d/%d" % ("PASS" if all(checks) else "FAIL", sum(checks), len(checks)))
    return 0 if all(checks) else 1


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    if argv and argv[0] == "--self-test":
        return self_test()
    if not argv:
        print("usage: bench-site-diff.py <job.json> | --self-test")
        return 2
    with open(argv[0], encoding="utf-8-sig") as handle:
        job = json.load(handle)
    try:
        camera, written, _compared = convert(job)
    except Exception as exc:  # noqa: BLE001 - the caller reads the refusal, not a traceback
        print("diff: refused: %s" % exc, flush=True)
        return 2
    for record in written:
        if "refused" in record:
            print("diff: %s refused: %s" % (os.path.basename(os.path.dirname(record["model"])),
                                            record["refused"]), flush=True)
        else:
            print("diff: %s extra %.1f mm3, missing %.1f mm3"
                  % (os.path.basename(os.path.dirname(record["model"])),
                     record["extra"]["volume"], record["missing"]["volume"]), flush=True)
    print("diff: %d attempts, camera radius %.1f" % (len(written), camera["radius"]), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
