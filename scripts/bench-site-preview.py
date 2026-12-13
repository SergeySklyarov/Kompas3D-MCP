"""Render the static previews of one benchmark task, inside the OCCT environment.

WHY A SEPARATE PROCESS. `bench-site.py` runs on the plain interpreter, while the kernel lives in the
OCCT environment outside the product tree (`docs/decisions/geometry.md#occt-verify`), exactly like
`bench-site-glb.py`. The site generator starts this file with `--occt-python`.

WHY ONE CAMERA PER TASK. The task's reference sets the camera: its bounding box gives the target and
the distance, the orbit is fixed, so every picture of a task - the reference and every agent model -
shows the same scale and the same point of view. The same numbers go to the `camera-orbit`,
`camera-target` and `field-of-view` attributes of every `<model-viewer>` of that task, so the
interactive view starts where the pictures start.

THE PROJECTION IS model-viewer's. The GLB keeps the CAD coordinates and model-viewer treats +Y as
up, so the orbit is read the way the viewer reads it: theta around +Y, phi from +Y, radius in the
file's units, and the camera looks along -forward with +Y as screen up.

LIMIT: flat shading with one fixed light. A preview shows the body's outline and its form, not the
material the interactive viewer shows; scale, orientation and point of view are what it must share.

Usage:
  <venv>\\Scripts\\python.exe -I scripts\\bench-site-preview.py <job.json>
  <venv>\\Scripts\\python.exe -I scripts\\bench-site-preview.py --self-test

The job is written by `bench-site.py`: {"reference", "camera", "items": [{"step", "png"}], "width",
"height", "deflection", "orbit": {"theta", "phi"}, "field_of_view", "margin"}.

Exit code 0 - every picture written, 2 - refused (unreadable file, no solid, unwritable target).
"""

import argparse
import importlib.util
import json
import math
import os
import struct
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
READER = os.path.join(HERE, "geom-verify.py")
BACKGROUND = (242, 244, 247)
BODY = (140, 148, 158)
LIGHT = (0.35, 0.55, 0.75)
AMBIENT = 0.30


def load_reader():
    spec = importlib.util.spec_from_file_location("geom_verify", READER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def triangles_of(shape, deflection):
    """Every triangle of the shape's mesh, in the file's millimetres after the reader's unit fix."""
    from OCP.BRep import BRep_Tool
    from OCP.BRepMesh import BRepMesh_IncrementalMesh
    from OCP.TopAbs import TopAbs_FACE
    from OCP.TopExp import TopExp_Explorer
    from OCP.TopLoc import TopLoc_Location
    from OCP.TopoDS import TopoDS

    BRepMesh_IncrementalMesh(shape, deflection, False, deflection, True)
    found = []
    explorer = TopExp_Explorer(shape, TopAbs_FACE)
    while explorer.More():
        face = TopoDS.Face_s(explorer.Current())
        location = TopLoc_Location()
        mesh = BRep_Tool.Triangulation_s(face, location)
        explorer.Next()
        if mesh is None:
            continue
        transform = location.Transformation()
        nodes = []
        for index in range(1, mesh.NbNodes() + 1):
            point = mesh.Node(index).Transformed(transform)
            nodes.append((point.X(), point.Y(), point.Z()))
        array = mesh.Triangles()
        for index in range(1, array.Length() + 1):
            triangle = array.Value(index)
            found.append([nodes[triangle.Value(corner) - 1] for corner in (1, 2, 3)])
    return found


def camera_from_box(box, orbit, field_of_view, fill, aspect=1.0):
    """The one camera of a task: the bbox centre, and the distance at which the bbox fills `fill`.

    INVARIANT: the distance is solved from the reference bounding box, the fixed orbit and the frame's
    aspect only, so two models of the same task are photographed from one point with one scale;
    nothing is framed per model, because framing each result by itself would hide a wrong size.
    """
    low = (box[0], box[1], box[2])
    high = (box[3], box[4], box[5])
    target = [(low[k] + high[k]) / 2.0 for k in range(3)]
    diagonal = math.sqrt(sum((high[k] - low[k]) ** 2 for k in range(3))) or 1.0
    corners = [(x, y, z) for x in (low[0], high[0]) for y in (low[1], high[1])
               for z in (low[2], high[2])]
    camera = {"target": target, "radius": diagonal, "theta": orbit["theta"],
              "phi": orbit["phi"], "field_of_view": field_of_view}

    def extent(distance, frame_aspect):
        camera["radius"] = distance
        return max(max(abs(project(corner, camera, frame_aspect)[0]),
                       abs(project(corner, camera, frame_aspect)[1])) for corner in corners)

    # The extent falls as the distance grows, so a bisection lands on the frame that just holds the box.
    low_distance, high_distance = diagonal * 0.25, diagonal * 40.0
    for _ in range(60):
        middle = (low_distance + high_distance) / 2.0
        if extent(middle, aspect) > fill:
            low_distance = middle
        else:
            high_distance = middle
    camera["radius"] = high_distance
    return camera


def eye_of(camera):
    theta = math.radians(camera["theta"])
    phi = math.radians(camera["phi"])
    direction = (math.sin(phi) * math.sin(theta), math.cos(phi), math.sin(phi) * math.cos(theta))
    return [camera["target"][k] + camera["radius"] * direction[k] for k in range(3)]


def normalize(vector):
    length = math.sqrt(sum(value * value for value in vector)) or 1.0
    return [value / length for value in vector]


def cross(first, second):
    return [first[1] * second[2] - first[2] * second[1],
            first[2] * second[0] - first[0] * second[2],
            first[0] * second[1] - first[1] * second[0]]


def dot(first, second):
    return sum(first[k] * second[k] for k in range(3))


def view_axes(camera):
    """(eye, forward, right, up) of the orbit, in the world the GLB and model-viewer share."""
    eye = eye_of(camera)
    forward = normalize([camera["target"][k] - eye[k] for k in range(3)])
    right = normalize(cross(forward, [0.0, 1.0, 0.0]))
    return eye, forward, right, cross(right, forward)


def project(point, camera, aspect):
    """(x, y, z) of a world point on the screen, normalized to half the frame; z is the view depth."""
    eye, forward, right, up = view_axes(camera)
    view = [point[k] - eye[k] for k in range(3)]
    depth = dot(view, forward)
    focal = 1.0 / math.tan(math.radians(camera["field_of_view"]) / 2.0)
    return (dot(view, right) / depth * focal / aspect,
            dot(view, up) / depth * focal, depth)


def render(triangles, camera, width, height, colour=BODY):
    """RGB rows of the shape seen through `camera`; a z-buffer keeps the nearest triangle.

    INVARIANT: the colour is a parameter because the difference layers of one attempt are three
    pictures of three bodies through ONE camera (`docs/decisions/bench.md#viewer-diff`).
    """
    import numpy as np

    eye, forward, right, up = view_axes(camera)
    aspect = float(width) / float(height)
    focal = 1.0 / math.tan(math.radians(camera["field_of_view"]) / 2.0)
    image = np.zeros((height, width, 3), dtype=np.float32)
    image[:, :] = BACKGROUND
    depth = np.full((height, width), np.inf, dtype=np.float32)
    light = normalize(LIGHT)

    def screen(point):
        view = [point[k] - eye[k] for k in range(3)]
        z = dot(view, forward)
        if z <= 1e-6:
            return None
        x = dot(view, right) / z * focal / aspect
        y = dot(view, up) / z * focal
        return ((x + 1.0) * 0.5 * width, (1.0 - y) * 0.5 * height, z)

    for corners in triangles:
        points = [screen(corner) for corner in corners]
        if any(point is None for point in points):
            continue
        (x0, y0, z0), (x1, y1, z1), (x2, y2, z2) = points
        left = max(0, int(math.floor(min(x0, x1, x2))))
        right_edge = min(width - 1, int(math.ceil(max(x0, x1, x2))))
        top = max(0, int(math.floor(min(y0, y1, y2))))
        bottom = min(height - 1, int(math.ceil(max(y0, y1, y2))))
        if left > right_edge or top > bottom:
            continue
        area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
        if abs(area) < 1e-9:
            continue
        first = [corners[1][k] - corners[0][k] for k in range(3)]
        second = [corners[2][k] - corners[0][k] for k in range(3)]
        normal = normalize(cross(first, second))
        shade = AMBIENT + (1.0 - AMBIENT) * abs(dot(normal, light))
        shaded = np.array([colour[k] * shade for k in range(3)], dtype=np.float32)
        xs = np.arange(left, right_edge + 1, dtype=np.float32) + 0.5
        ys = np.arange(top, bottom + 1, dtype=np.float32) + 0.5
        grid_x, grid_y = np.meshgrid(xs, ys)
        weight0 = ((x1 - grid_x) * (y2 - grid_y) - (x2 - grid_x) * (y1 - grid_y)) / area
        weight1 = ((x2 - grid_x) * (y0 - grid_y) - (x0 - grid_x) * (y2 - grid_y)) / area
        weight2 = 1.0 - weight0 - weight1
        inside = (weight0 >= -1e-6) & (weight1 >= -1e-6) & (weight2 >= -1e-6)
        if not inside.any():
            continue
        # A z-buffer on the reciprocal of the view depth is linear in screen space.
        inverse = (weight0 / z0 + weight1 / z1 + weight2 / z2)
        with np.errstate(divide="ignore", invalid="ignore"):
            candidate = np.where(inside, 1.0 / inverse, np.inf)
        window = depth[top:bottom + 1, left:right_edge + 1]
        nearer = candidate < window
        window[nearer] = candidate[nearer]
        pixels = image[top:bottom + 1, left:right_edge + 1]
        pixels[nearer] = shaded
    return image


def write_png(path, image):
    """A minimal RGB PNG writer: no imaging library is required in the OCCT environment."""
    height, width, _ = image.shape
    raw = bytearray()
    for row in image:
        raw.append(0)
        for pixel in row:
            raw.extend(min(255, max(0, int(round(float(value))))) for value in pixel)
    def chunk(kind, payload):
        body = kind + payload
        return (struct.pack(">I", len(payload)) + body
                + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF))
    header = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    folder = os.path.dirname(path)
    if folder:
        os.makedirs(folder, exist_ok=True)
    with open(path, "wb") as handle:
        handle.write(b"\x89PNG\r\n\x1a\n")
        handle.write(chunk(b"IHDR", header))
        handle.write(chunk(b"IDAT", zlib.compress(bytes(raw), 6)))
        handle.write(chunk(b"IEND", b""))


def convert(job):
    import numpy as np

    gv = load_reader()
    reference, _ = gv.read_shape(job["reference"], "reference")
    measure = gv.measure(reference)
    width = int(job.get("width") or 640)
    height = int(job.get("height") or 480)
    camera = camera_from_box(measure["bbox"], job.get("orbit") or {"theta": 35, "phi": 62},
                             float(job.get("field_of_view") or 45.0),
                             float(job.get("fill") or 0.92), float(width) / float(height))
    deflection = float(job.get("deflection") or 0.6)
    written = []
    for item in job["items"]:
        shape, _ = gv.read_shape(item["step"], "model")
        triangles = triangles_of(shape, deflection)
        if not triangles:
            raise RuntimeError("no mesh for %s" % item["step"])
        image = render(triangles, camera, width, height)
        write_png(item["png"], image)
        written.append({"png": item["png"], "triangles": len(triangles)})
    camera_path = job["camera"]
    folder = os.path.dirname(camera_path)
    if folder:
        os.makedirs(folder, exist_ok=True)
    with open(camera_path, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(camera, handle, ensure_ascii=False, indent=2)
    return camera, written


def self_test():
    """A box rendered through the camera, its numbers, and the picture it must not be.

    INVARIANT: the camera of a task comes from the reference box alone, and a picture of a body is
    not the background: an empty render would publish a page whose previews promise nothing.
    """
    import tempfile
    import numpy as np

    gv = load_reader()
    from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
    from OCP.STEPControl import STEPControl_AsIs, STEPControl_Writer
    from OCP.gp import gp_Pnt

    checks = []

    def check(ok, detail):
        print(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)

    root = tempfile.mkdtemp(prefix="bench-preview-")
    source = os.path.join(root, "box.step")
    writer = STEPControl_Writer()
    writer.Transfer(BRepPrimAPI_MakeBox(gp_Pnt(0.0, 0.0, 0.0), 100.0, 60.0, 10.0).Shape(),
                    STEPControl_AsIs)
    writer.Write(source)
    job = {"reference": source, "camera": os.path.join(root, "camera.json"),
           "items": [{"step": source, "png": os.path.join(root, "box.png")}],
           "width": 160, "height": 120, "orbit": {"theta": 35, "phi": 62}}
    camera, written = convert(job)
    centre = [50.0, 30.0, 5.0]
    check(all(abs(camera["target"][k] - centre[k]) < 1e-6 for k in range(3)),
          "the target is the centre of the reference box: %s" % camera["target"])
    corners = [(x, y, z) for x in (0.0, 100.0) for y in (0.0, 60.0) for z in (0.0, 10.0)]
    screen = [project(corner, camera, float(job["width"]) / job["height"]) for corner in corners]
    reach = max(max(abs(point[0]), abs(point[1])) for point in screen)
    check(all(point[2] > 0.0 for point in screen) and reach <= 0.921
          and reach >= 0.90,
          "the frame holds the whole reference box and fills it: edge at %.3f" % reach)
    with open(job["camera"], encoding="utf-8") as handle:
        check(json.load(handle)["radius"] == camera["radius"],
              "the camera is written for the page that shares it")
    png = open(job["items"][0]["png"], "rb").read()
    width_written, height_written = struct.unpack(">II", png[16:24])
    check(png[:8] == b"\x89PNG\r\n\x1a\n" and png[12:16] == b"IHDR"
          and (width_written, height_written) == (job["width"], job["height"]),
          "a PNG of the requested size is written (%dx%d)"
          % (width_written, height_written))
    # MEASURED: the box fills a large part of the frame at this distance; a render that kept only
    # the background would pass every other check, so the share of body pixels is what is measured.
    image = render(triangles_of(gv.read_shape(source, "reference")[0], 0.6), camera,
                   job["width"], job["height"])
    body = np.any(np.abs(image - np.array(BACKGROUND, dtype=np.float32)) > 1.0, axis=2)
    check(body.mean() > 0.05, "the body covers %.1f%% of the picture" % (100.0 * body.mean()))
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
        print("usage: bench-site-preview.py <job.json> | --self-test")
        return 2
    with open(argv[0], encoding="utf-8-sig") as handle:
        job = json.load(handle)
    try:
        camera, written = convert(job)
    except Exception as exc:  # noqa: BLE001 - the caller reads the refusal, not a traceback
        print("preview: refused: %s" % exc, flush=True)
        return 2
    print("preview: %d pictures, radius %.1f, target %s"
          % (len(written), camera["radius"],
             ", ".join("%.1f" % value for value in camera["target"])), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
