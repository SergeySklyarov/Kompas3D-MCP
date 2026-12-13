"""Independent geometry verification of a STEP model against a STEP reference (OCCT kernel).

WHY THIS EXISTS. The product's own checks read volume, bounding box and inertia from the same kernel
that built the model, so a mistake of that kernel shows up on both sides of the comparison. This
instrument reads two finished STEP files with an external kernel (Open CASCADE) and decides whether
the model IS the reference, not whether two numbers happen to match.

THE RULE THIS INSTRUMENT IS BUILT ON. `inconclusive` is never a pass. A file that is not readable, a
length unit that is not declared, a boolean operation that failed, a sample that could not be
measured - each of those makes the whole verdict `inconclusive`, because "could not check" and
"checked and equal" are different statements.

WHICH ROWS DRIVE THE VERDICT. Volume, area, bounding box, centroid and the principal moments are
coarse: two different solids can share all of them, and the `holes-mirrored` acceptance pair is such
a pair. The rows that separate form from numbers are `hausdorff` (two-sided distance between the
surfaces, measured on surface samples) and `symdiff` (volume of the symmetric difference by booleans).

ONLY SOLIDS ARE MEASURED. A STEP file may carry a `GEOMETRIC_CURVE_SET` next to the body: the
construction axes of a revolution are written there. Measuring the whole file adds those curves to
the bounding box and to the surface distance, so the instrument keeps the solids in one compound and
names how many non-solid roots it dropped.

THE BOOLEAN RUNS BEFORE THE MESH. MEASURED: the kernel answers a wrong volume for a shape whose
faces already carry a triangulation - the korpus model gave 160675 mm3 through the mesh and 643 mm3
without it. `surface_samples` meshes the faces, so `symdiff` must be computed first; this order is
part of the measurement, not an optimisation.

THE STEP READER DOES NOT CONVERT UNITS. MEASURED: OCCT reads coordinates exactly as written and
ignores the declared length unit, so a millimetre file and an inch file of the same solid come out
as shapes 25.4 times apart. This instrument therefore reads the declared unit out of the file itself
and scales the shape before any measurement. A file whose unit cannot be read is `inconclusive`.

Usage (the OCCT environment `<venv>` lives outside the product tree):
  <venv>\\Scripts\\python.exe -I scripts\\geom-verify.py \
      --model <model.step> --reference <reference.step> [--tol 0.1] [--align none|bbox|principal] \
      [--samples 1500] [--out <dir>]
  <venv>\\Scripts\\python.exe -I scripts\\geom-verify.py --self-test

Exit code 0 - passed, 1 - failed, 2 - inconclusive, 3 - the instrument itself could not run.
"""

import argparse
import hashlib
import json
import math
import os
import re
import subprocess
import sys
import tempfile
import time

REQUIREMENTS = "scripts/geom-verify-requirements.txt"
FAMILIES_DIR = "scripts/geom-ref-families"
REF_BUILDER = "scripts/geom-ref-build.py"

MISSING_KERNEL = """Ядро OCCT не найдено в этом интерпретаторе: {exc}

Прибор работает в отдельном окружении вне дерева продукта (решение и причина - в
docs/decisions/geometry.md#occt-verify). Создайте его и запустите прибор его интерпретатором:

  {python} -I -m venv <venv>
  <venv>\\Scripts\\python.exe -m pip install -r {req}
  <venv>\\Scripts\\python.exe -I {script} --self-test
"""

try:
    import numpy as np
    from OCP.BRep import BRep_Tool
    from OCP.BRepAdaptor import BRepAdaptor_Surface
    from OCP.BRepMesh import BRepMesh_IncrementalMesh
    from OCP.BRepAlgoAPI import BRepAlgoAPI_Common, BRepAlgoAPI_Cut, BRepAlgoAPI_Fuse
    from OCP.BRepBndLib import BRepBndLib
    from OCP.BRepBuilderAPI import BRepBuilderAPI_MakeVertex, BRepBuilderAPI_Transform
    from OCP.BRep import BRep_Builder
    from OCP.BRepExtrema import BRepExtrema_DistShapeShape
    from OCP.BRepGProp import BRepGProp
    from OCP.Bnd import Bnd_Box
    from OCP.GProp import GProp_GProps
    from OCP.GeomAbs import (GeomAbs_Plane, GeomAbs_Cylinder, GeomAbs_Cone, GeomAbs_Sphere,
                             GeomAbs_Torus, GeomAbs_BezierSurface, GeomAbs_BSplineSurface,
                             GeomAbs_SurfaceOfRevolution, GeomAbs_SurfaceOfExtrusion)
    from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox, BRepPrimAPI_MakeCylinder
    from OCP.gp import gp_Ax2, gp_Dir, gp_Pnt, gp_Trsf
    from OCP.IFSelect import IFSelect_RetDone
    from OCP.STEPControl import STEPControl_Reader, STEPControl_Writer, STEPControl_AsIs
    from OCP.TopAbs import TopAbs_COMPOUND, TopAbs_FACE, TopAbs_SOLID
    from OCP.TopExp import TopExp_Explorer
    from OCP.TopLoc import TopLoc_Location
    from OCP.TopoDS import TopoDS, TopoDS_Compound, TopoDS_Iterator
except ImportError as exc:  # noqa: BLE001 - the message is the point, not the traceback
    print(MISSING_KERNEL.format(exc=exc, python=sys.executable, req=REQUIREMENTS,
                                script=os.path.join("scripts", "geom-verify.py")))
    raise SystemExit(3)

KIND_NAMES = {GeomAbs_Plane: "plane", GeomAbs_Cylinder: "cylinder", GeomAbs_Cone: "cone",
              GeomAbs_Sphere: "sphere", GeomAbs_Torus: "torus",
              GeomAbs_BezierSurface: "bezier", GeomAbs_BSplineSurface: "bspline",
              GeomAbs_SurfaceOfRevolution: "revolution", GeomAbs_SurfaceOfExtrusion: "extrusion"}

# A declared non-SI length unit, as the millimetres one written unit stands for.
CONVERSION_UNITS = {"INCH": 25.4, "IN": 25.4, "FOOT": 304.8, "FT": 304.8, "MIL": 0.0254,
                    "THOU": 0.0254}

SI_UNITS = {".MILLI.": ("mm", 1.0), ".CENTI.": ("cm", 10.0), ".MICRO.": ("um", 0.001),
            "$": ("m", 1000.0)}

# LIMIT: a shape difference confined to a region smaller than the sample spacing can be missed by
# the `hausdorff` row; the `symdiff` row does not depend on sampling and covers a volume difference.
DEFAULT_SAMPLES = 1500
VERDICTS = ("passed", "failed", "inconclusive")

# LIMIT: the boolean pair is trusted only when the intersection it reports is confirmed by the union.
# MEASURED: where the booleans agree, |A and B| + |A or B| = Vr + Va holds far inside one hundredth
# of the sum; where `Common` came back empty on overlapping solids it misses by a large share of it.
# History: docs/decisions/bench.md#iou
UNION_IDENTITY_TOLERANCE = 0.01


class Refused(Exception):
    """A row that cannot be decided; the verdict of the comparison cannot be `passed`."""

    def __init__(self, reason, detail=""):
        super().__init__(reason)
        self.reason = reason
        self.detail = detail


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def read_units(path):
    """The length unit DECLARED in the STEP file → {"name", "factor_mm", "source"}.

    A `CONVERSION_BASED_UNIT` wins over an `SI_UNIT`, because the conversion instance names the unit
    the file is written in while the SI instance it points at is only its base. INVARIANT: the numeric
    conversion wins over the name of the unit - a file that calls its unit INCH while declaring 25.4
    metres per unit is measured by what it declares, and that is the only reading a third-party
    reader would get as well.
    """
    with open(path, encoding="utf-8", errors="replace") as handle:
        text = handle.read()
    statements = {}
    for match in re.finditer(r"#(\d+)\s*=[^;]*;", text):
        statements[match.group(1)] = match.group(0)
    converted, si_prefix = None, None
    for chunk in statements.values():
        if "LENGTH_UNIT" not in chunk:
            continue
        named = re.search(r"CONVERSION_BASED_UNIT\(\s*'([^']+)'\s*,\s*#(\d+)", chunk)
        if named and converted is None:
            name, measure = named.group(1).strip().upper(), named.group(2)
            factor = declared_factor(statements, measure)
            if factor is None:
                factor = CONVERSION_UNITS.get(name)
            converted = {"name": name.lower(), "factor_mm": factor,
                         "source": "CONVERSION_BASED_UNIT"}
            continue
        prefix = re.search(r"SI_UNIT\(\s*(\.MILLI\.|\.CENTI\.|\.MICRO\.|\$)\s*,\s*\.METRE\.\s*\)",
                           chunk)
        if prefix and si_prefix is None:
            si_prefix = prefix.group(1)
    if converted is not None:
        return converted
    if si_prefix is not None:
        name, factor = SI_UNITS[si_prefix]
        return {"name": name, "factor_mm": factor, "source": "SI_UNIT"}
    return {"name": None, "factor_mm": None, "source": None}


def declared_factor(statements, measure_id):
    """Millimetres per unit from a `LENGTH_MEASURE_WITH_UNIT` instance, or None if unreadable."""
    chunk = statements.get(measure_id)
    if not chunk or "LENGTH_MEASURE_WITH_UNIT" not in chunk:
        return None
    value = re.search(r"LENGTH_MEASURE\(\s*([-+0-9.eE]+)\s*\)", chunk)
    base = re.search(r",\s*#(\d+)\s*\)", chunk)
    if not value or not base:
        return None
    base_chunk = statements.get(base.group(1)) or ""
    prefix = re.search(r"SI_UNIT\(\s*(\.MILLI\.|\.CENTI\.|\.MICRO\.|\$)\s*,\s*\.METRE\.\s*\)",
                       base_chunk)
    if not prefix:
        return None
    try:
        return float(value.group(1)) * SI_UNITS[prefix.group(1)][1]
    except ValueError:
        return None


def solid_body(shape):
    """The solids of `shape`, and how many non-solid roots were dropped.

    INVARIANT: the body holds solids only. MEASURED: a client export carries a curve set of
    construction axes as its own root, and measured over it the bounding box of a sample part grew
    to +-60 mm while the solid alone stayed within 0.23 mm of the reference.

    MEASURED: the kernel answers 0 for the distance from a point to a SOLID that contains it, and
    the distance to the faces for a compound of that same solid (1.77 against 0.66 mm on one part).
    The `hausdorff` row is a shape distance by design, so a single solid stays a solid; several are
    wrapped into one compound.
    """
    solids = []
    explorer = TopExp_Explorer(shape, TopAbs_SOLID)
    while explorer.More():
        solids.append(explorer.Current())
        explorer.Next()
    dropped = 0
    if shape.ShapeType() == TopAbs_COMPOUND:
        iterator = TopoDS_Iterator(shape)
        while iterator.More():
            if count_of(iterator.Value(), TopAbs_SOLID) == 0:
                dropped += 1
            iterator.Next()
    if len(solids) == 1:
        return solids[0], dropped
    builder = BRep_Builder()
    body = TopoDS_Compound()
    builder.MakeCompound(body)
    for solid in solids:
        builder.Add(body, solid)
    return body, dropped


def read_shape(path, label):
    """The solids of a STEP file scaled to millimetres, plus what was read about them."""
    if not os.path.isfile(path):
        raise Refused("file_missing", f"{label}: {path}")
    size = os.path.getsize(path)
    if size == 0:
        raise Refused("file_empty", f"{label}: {path}")
    units = read_units(path)
    reader = STEPControl_Reader()
    if reader.ReadFile(path) != IFSelect_RetDone:
        raise Refused("file_not_read", f"{label}: {path}")
    reader.TransferRoots()
    whole = reader.OneShape()
    if whole.IsNull():
        raise Refused("no_shape", f"{label}: {path}")
    solids = count_of(whole, TopAbs_SOLID)
    if solids == 0:
        raise Refused("no_solid", f"{label}: {path}")
    factor = units["factor_mm"]
    if factor is None:
        raise Refused("unit_not_declared",
                      f"{label}: {path} declares no length unit this instrument can read")
    shape, dropped = solid_body(whole)
    if factor != 1.0:
        shape = scaled(shape, factor)
    return shape, dict(units, solids=solids, dropped=dropped)


def count_of(shape, kind):
    count = 0
    explorer = TopExp_Explorer(shape, kind)
    while explorer.More():
        count += 1
        explorer.Next()
    return count


def proper_rotation(matrix):
    """Whether the 3x3 part is a rotation: orthonormal columns and determinant +1."""
    for a in range(3):
        for b in range(3):
            dot = sum(matrix[k][a] * matrix[k][b] for k in range(3))
            if abs(dot - (1.0 if a == b else 0.0)) > 1e-6:
                return False
    det = (matrix[0][0] * (matrix[1][1] * matrix[2][2] - matrix[1][2] * matrix[2][1])
           - matrix[0][1] * (matrix[1][0] * matrix[2][2] - matrix[1][2] * matrix[2][0])
           + matrix[0][2] * (matrix[1][0] * matrix[2][1] - matrix[1][1] * matrix[2][0]))
    return abs(det - 1.0) <= 1e-6


def affine(shape, matrix, offset):
    """The shape transformed by `matrix` and then moved by `offset`; reflections are allowed.

    MEASURED: a general (G) transform turns every plane into a B-spline, which makes the surface
    distance and the sampling of a 152-face part take many minutes. Only a similarity keeps
    elementary surfaces elementary, so a reflection goes as a mirror followed by a proper rotation.
    MEASURED: `BRepBuilderAPI_GTransform` itself raised `Standard_OutOfRange` on a client export, so
    the general route is not used at all and a kernel failure becomes a NAMED refusal.
    """
    try:
        if proper_rotation(matrix):
            return similarity(shape, matrix, offset)
        mirror = gp_Trsf()
        mirror.SetMirror(gp_Ax2(gp_Pnt(0.0, 0.0, 0.0), gp_Dir(0.0, 0.0, 1.0)))
        flipped = BRepBuilderAPI_Transform(shape, mirror, True)
        if not flipped.IsDone():
            raise Refused("transform_failed")
        # A reflection composed with `diag(1, 1, -1)` is a proper rotation: the two steps together
        # carry the same matrix and stay similarities.
        negative = [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, -1.0]]
        proper = [[sum(matrix[r][k] * negative[k][c] for k in range(3)) for c in range(3)]
                  for r in range(3)]
        return similarity(flipped.Shape(), proper, offset)
    except Refused:
        raise
    except Exception as exc:  # noqa: BLE001 - a kernel exception is a refusal with its type
        raise Refused("transform_failed", f"{type(exc).__name__}: {exc}") from exc


def similarity(shape, matrix, offset):
    """One proper rotation plus a translation through `gp_Trsf`, which keeps surfaces elementary."""
    trsf = gp_Trsf()
    trsf.SetValues(float(matrix[0][0]), float(matrix[0][1]), float(matrix[0][2]), float(offset[0]),
                   float(matrix[1][0]), float(matrix[1][1]), float(matrix[1][2]), float(offset[1]),
                   float(matrix[2][0]), float(matrix[2][1]), float(matrix[2][2]), float(offset[2]))
    transformed = BRepBuilderAPI_Transform(shape, trsf, True)
    if not transformed.IsDone():
        raise Refused("transform_failed")
    return transformed.Shape()


def scaled(shape, factor):
    """The shape scaled uniformly about the origin.

    INVARIANT: a similarity keeps elementary surfaces elementary. MEASURED: the general transform
    turns every plane into a B-spline, which would make the face types of an inch file meaningless.
    """
    if factor == 1.0:
        return shape
    trsf = gp_Trsf()
    trsf.SetScale(gp_Pnt(0.0, 0.0, 0.0), factor)
    transformed = BRepBuilderAPI_Transform(shape, trsf, True)
    if not transformed.IsDone():
        raise Refused("scale_failed")
    return transformed.Shape()


def volume_of(shape):
    props = GProp_GProps()
    BRepGProp.VolumeProperties_s(shape, props)
    return props.Mass()


def measure(shape):
    """Volume, area, edge length, bbox, centroid and the principal moments about the centroid."""
    volume = GProp_GProps()
    BRepGProp.VolumeProperties_s(shape, volume)
    surface = GProp_GProps()
    BRepGProp.SurfaceProperties_s(shape, surface)
    linear = GProp_GProps()
    BRepGProp.LinearProperties_s(shape, linear)
    box = Bnd_Box()
    BRepBndLib.AddOptimal_s(shape, box, False, False)
    com = volume.CentreOfMass()
    shift = [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]]
    centred = affine(shape, shift, [-com.X(), -com.Y(), -com.Z()])
    moments = GProp_GProps()
    BRepGProp.VolumeProperties_s(centred, moments)
    matrix = moments.MatrixOfInertia()
    tensor = np.array([[matrix.Value(i, j) for j in (1, 2, 3)] for i in (1, 2, 3)], dtype=float)
    principal = sorted((float(value) for value in np.linalg.eigvalsh(tensor)), reverse=True)
    faces = count_of(shape, TopAbs_FACE)
    kinds = {}
    explorer = TopExp_Explorer(shape, TopAbs_FACE)
    while explorer.More():
        kind = BRepAdaptor_Surface(TopoDS.Face_s(explorer.Current()), True).GetType()
        name = KIND_NAMES.get(kind, "other")
        kinds[name] = kinds.get(name, 0) + 1
        explorer.Next()
    return {"volume": volume.Mass(), "area": surface.Mass(), "edge_length": linear.Mass(),
            "bbox": list(box.Get()), "centroid": [com.X(), com.Y(), com.Z()],
            "moments": principal, "solids": count_of(shape, TopAbs_SOLID), "faces": faces,
            "face_kinds": kinds, "matrix": tensor}


def surface_samples(shape, target, tol):
    """Points INSIDE the triangulated surface: the mesh is trimmed to the face, a parameter box is not.

    MEASURED: a grid over a face's parameter box puts points into the holes of that face, and a plate
    with a pocket then reported the pocket depth as a distance against an identical copy of itself.
    INVARIANT: every point returned lies on the triangulation of the shape, so a distance it measures
    is a distance of the surface and not of a region the face does not cover.
    """
    BRepMesh_IncrementalMesh(shape, max(tol / 8.0, 1e-3), False, 0.5, True)
    triangles = []
    explorer = TopExp_Explorer(shape, TopAbs_FACE)
    while explorer.More():
        face = TopoDS.Face_s(explorer.Current())
        location = TopLoc_Location()
        mesh = BRep_Tool.Triangulation_s(face, location)
        explorer.Next()
        if mesh is None:
            continue
        transform = location.Transformation()
        nodes = [mesh.Node(index).Transformed(transform)
                 for index in range(1, mesh.NbNodes() + 1)]
        array = mesh.Triangles()
        for index in range(1, array.Length() + 1):
            triangle = array.Value(index)
            triangles.append([nodes[triangle.Value(corner) - 1] for corner in (1, 2, 3)])
    if not triangles:
        raise Refused("no_triangles")
    if len(triangles) >= target:
        # MEASURED: a 152-face part meshes into about 9400 triangles and one distance solve per
        # triangle costs 0.02 s, so an unsampled run spends minutes in the `hausdorff` row alone.
        # A uniform stride keeps the requested sample count meaningful on detailed parts.
        stride = max(1, int(math.ceil(len(triangles) / float(target))))
        triangles = triangles[::stride]
        level = 0
    else:
        level = max(1, min(12, int(math.ceil(math.sqrt(2.0 * target / len(triangles))))))
    points = []
    for first, second, third in triangles:
        if level == 0:
            points.append(gp_Pnt((first.X() + second.X() + third.X()) / 3.0,
                                 (first.Y() + second.Y() + third.Y()) / 3.0,
                                 (first.Z() + second.Z() + third.Z()) / 3.0))
            continue
        for i in range(level + 1):
            for j in range(level + 1 - i):
                weight_first = (level - i - j) / level
                weight_second = i / level
                weight_third = j / level
                points.append(gp_Pnt(
                    first.X() * weight_first + second.X() * weight_second + third.X() * weight_third,
                    first.Y() * weight_first + second.Y() * weight_second + third.Y() * weight_third,
                    first.Z() * weight_first + second.Z() * weight_second + third.Z() * weight_third))
    return points

def one_sided_distance(points, shape):
    """Furthest distance from `points` to `shape`; one solver is reused for every point."""
    solver = BRepExtrema_DistShapeShape()
    solver.LoadS1(shape)
    worst = 0.0
    for point in points:
        solver.LoadS2(BRepBuilderAPI_MakeVertex(point).Vertex())
        solver.Perform()
        if not solver.IsDone():
            raise Refused("distance_not_computed")
        worst = max(worst, solver.Value())
    return worst


def confirmed_intersection(shared, joined, total):
    """True when the two booleans agree: |A and B| + |A or B| equals Vr + Va within the tolerance.

    INVARIANT: `shared` of zero is a measurement only when the union leaves nothing out; otherwise
    the kernel failed on one of the two operations and no difference may be reported from the pair.
    """
    return abs(joined - (total - shared)) <= UNION_IDENTITY_TOLERANCE * total


def symmetric_difference(model, reference, model_volume, reference_volume, confirm=True):
    """Volume of the symmetric difference of the two solids, by the kernel's boolean operation.

    INVARIANT: with `confirm` the empty intersection is checked against the union before it becomes
    a difference; a caller that only needs the NUMBER of the same formula may pass `False`, and then
    the pair whose booleans disagree answers a number instead of `Refused`. The site's difference
    instrument uses it that way: its number decides nothing, it confirms two cuts of its own.
    """
    common = BRepAlgoAPI_Common(model, reference)
    common.Build()
    if not common.IsDone() or common.Shape().IsNull():
        raise Refused("boolean_failed")
    shared = volume_of(common.Shape())
    if shared < -1e-6 * max(model_volume, reference_volume):
        raise Refused("boolean_inconsistent", f"common volume {shared!r} is negative")
    if shared > min(model_volume, reference_volume) * (1.0 + 1e-6) + 1e-9:
        raise Refused("boolean_inconsistent",
                      f"common volume {shared!r} exceeds {min(model_volume, reference_volume)!r}")
    total = model_volume + reference_volume
    # INVARIANT: an empty intersection is confirmed by the union before it becomes a difference.
    # MEASURED: `Common` answered an empty body for two pairs whose `Fuse` was smaller than Vr + Va,
    # i.e. the solids do share material; a difference of Vr + Va there is the boolean's failure, not
    # a measurement. History: docs/decisions/bench.md#iou
    if confirm and shared <= UNION_IDENTITY_TOLERANCE * total:
        union = BRepAlgoAPI_Fuse(model, reference)
        union.Build()
        if not union.IsDone() or union.Shape().IsNull():
            raise Refused("boolean_inconsistent", "the union of the pair could not be built")
        joined = volume_of(union.Shape())
        if not confirmed_intersection(shared, joined, total):
            raise Refused("boolean_inconsistent",
                          f"intersection {shared!r} and union {joined!r} do not add up to "
                          f"{total!r}: the two booleans disagree")
    return max(0.0, model_volume + reference_volume - 2.0 * shared)


def principal_frame(matrix, centroid):
    """(axes as columns, centroid, ambiguous) of the inertia tensor principal directions."""
    values, vectors = np.linalg.eigh(matrix)
    order = np.argsort(values)[::-1]
    axes = vectors[:, order]
    ambiguous = False
    for col in range(3):
        column = axes[:, col]
        ordered = sorted((abs(float(value)) for value in column), reverse=True)
        if ordered[1] > 0.0 and ordered[0] - ordered[1] <= 1e-3 * ordered[0]:
            ambiguous = True
        pivot = int(np.argmax(np.abs(column)))
        if column[pivot] < 0.0:
            axes[:, col] = -column
    return axes, centroid, ambiguous


def align(shape, model_measure, reference_measure, mode):
    """Transform the model for comparison; returns (shape, note) or raises Refused."""
    if mode == "none":
        return shape, None
    if mode == "bbox":
        model_box = model_measure["bbox"]
        reference_box = reference_measure["bbox"]
        offset = [((reference_box[k] + reference_box[k + 3]) - (model_box[k] + model_box[k + 3])) / 2.0
                  for k in range(3)]
        return affine(shape, identity(), offset), "bounding boxes centred before comparison"
    model_axes, model_centroid, model_ambiguous = principal_frame(
        model_measure["matrix"], model_measure["centroid"])
    reference_axes, reference_centroid, reference_ambiguous = principal_frame(
        reference_measure["matrix"], reference_measure["centroid"])
    if model_ambiguous or reference_ambiguous:
        raise Refused("principal_frame_ambiguous",
                      "a principal axis of one solid has two nearly equal components")
    rotation = reference_axes @ model_axes.T
    offset = [reference_centroid[k] - float(rotation[k] @ np.array(model_centroid))
              for k in range(3)]
    note = "principal frames: axes by eigenvalue, sign by the dominant component"
    if float(np.linalg.det(rotation)) < 0.0:
        note += "; the frames differ by a reflection, so mirror evidence is removed"
    return affine(shape, rotation.tolist(), offset), note


def identity():
    return [[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]]


def row(identifier, status, model=None, reference=None, deviation=None, tolerance=None, note=None):
    return {"id": identifier, "status": status, "model": model, "reference": reference,
            "deviation": deviation, "tolerance": tolerance, "note": note}


def decide(value, tolerance):
    return "passed" if value <= tolerance else "failed"


def compare(model_path, reference_path, tol, align_mode, samples):
    """Every row of one comparison plus the verdict; raises nothing the caller cannot report."""
    result = {"model": {"path": os.path.abspath(model_path)},
              "reference": {"path": os.path.abspath(reference_path)},
              "tolerance_mm": tol, "align": align_mode, "samples": samples,
              "kernel": kernel_versions(), "rows": [], "limits": []}
    started = time.time()
    try:
        model_shape, model_units = read_shape(model_path, "model")
        reference_shape, reference_units = read_shape(reference_path, "reference")
    except Refused as exc:
        result["rows"].append(row("file", "inconclusive", note=f"{exc.reason} {exc.detail}".strip()))
        result["verdict"] = "inconclusive"
        result["reason"] = exc.reason
        result["elapsed_s"] = round(time.time() - started, 2)
        return result
    for side, path, units in (("model", model_path, model_units),
                              ("reference", reference_path, reference_units)):
        result[side].update({"bytes": os.path.getsize(path), "sha256": sha256_of(path),
                             "declared_units": units["name"],
                             "unit_factor_mm": units["factor_mm"],
                             "unit_source": units["source"],
                             "solids": units["solids"],
                             "dropped_non_solids": units["dropped"]})
    model_measure = measure(model_shape)
    reference_measure = measure(reference_shape)
    rows = result["rows"]
    rows.append(row("units", "passed",
                    model=f"{model_units['name']} x{model_units['factor_mm']}",
                    reference=f"{reference_units['name']} x{reference_units['factor_mm']}",
                    note="declared unit read from each file and applied to millimetres"))
    try:
        model_shape, align_note = align(model_shape, model_measure, reference_measure, align_mode)
    except Refused as exc:
        rows.append(row("align", "inconclusive", model=align_mode, reference=align_mode,
                        note=f"{exc.reason} {exc.detail}".strip()))
        result["verdict"] = "inconclusive"
        result["reason"] = exc.reason
        result["elapsed_s"] = round(time.time() - started, 2)
        return result
    if align_note:
        model_measure = measure(model_shape)
        rows.append(row("align", "passed", model=align_mode, reference=align_mode,
                        note=align_note))

    same_solids = model_measure["solids"] == reference_measure["solids"]
    rows.append(row("topology", "passed" if same_solids else "failed",
                    model={"solids": model_measure["solids"], "faces": model_measure["faces"],
                           "face_kinds": model_measure["face_kinds"],
                           "dropped_non_solids": model_units["dropped"]},
                    reference={"solids": reference_measure["solids"],
                               "faces": reference_measure["faces"],
                               "face_kinds": reference_measure["face_kinds"],
                               "dropped_non_solids": reference_units["dropped"]},
                    deviation=None if same_solids else "solid count differs",
                    note="the solid count is judged; faces by surface type and dropped non-solid "
                         "roots are reported, not judged"))

    volume_tolerance = max(tol * reference_measure["area"],
                           1e-6 * abs(reference_measure["volume"]))
    volume_deviation = abs(model_measure["volume"] - reference_measure["volume"])
    rows.append(row("volume", decide(volume_deviation, volume_tolerance),
                    model=model_measure["volume"], reference=reference_measure["volume"],
                    deviation=volume_deviation, tolerance=volume_tolerance,
                    note="tolerance is the tolerance of form times the reference surface area"))

    area_tolerance = max(tol * reference_measure["edge_length"],
                         1e-6 * reference_measure["area"])
    area_deviation = abs(model_measure["area"] - reference_measure["area"])
    rows.append(row("area", decide(area_deviation, area_tolerance),
                    model=model_measure["area"], reference=reference_measure["area"],
                    deviation=area_deviation, tolerance=area_tolerance,
                    note="tolerance is a boundary-sweep estimate, not a proof of form"))

    box_deviation = max(abs(a - b) for a, b in zip(model_measure["bbox"],
                                                  reference_measure["bbox"]))
    rows.append(row("bbox", decide(box_deviation, tol),
                    model=model_measure["bbox"], reference=reference_measure["bbox"],
                    deviation=box_deviation, tolerance=tol,
                    note="the largest absolute difference of the six bounding numbers"))

    centroid_deviation = math.dist(model_measure["centroid"], reference_measure["centroid"])
    rows.append(row("centroid", decide(centroid_deviation, tol),
                    model=model_measure["centroid"], reference=reference_measure["centroid"],
                    deviation=centroid_deviation, tolerance=tol, note="distance between centres of mass"))

    shortest = min(reference_measure["bbox"][3] - reference_measure["bbox"][0],
                   reference_measure["bbox"][4] - reference_measure["bbox"][1],
                   reference_measure["bbox"][5] - reference_measure["bbox"][2])
    if shortest <= 0.0:
        raise Refused("degenerate_reference_box")
    moment_tolerance = 3.0 * tol / shortest
    moment_deviation = max(abs(m - r) / max(abs(r), 1e-12) for m, r in
                           zip(model_measure["moments"], reference_measure["moments"]))
    rows.append(row("moments", decide(moment_deviation, moment_tolerance),
                    model=model_measure["moments"], reference=reference_measure["moments"],
                    deviation=moment_deviation, tolerance=moment_tolerance,
                    note="largest relative difference of the principal moments about the centroid"))

    # INVARIANT: the boolean runs BEFORE `surface_samples` meshes the faces. MEASURED: on a shape
    # whose faces carry a triangulation the kernel answered the whole part volume (160675 instead
    # of 643 mm3), so this order is part of the measurement and not an optimisation.
    try:
        difference = symmetric_difference(model_shape, reference_shape,
                                          model_measure["volume"], reference_measure["volume"])
        difference_failure = None
    except Refused as exc:
        difference, difference_failure = None, exc

    try:
        model_points = surface_samples(model_shape, samples, tol)
        reference_points = surface_samples(reference_shape, samples, tol)
        result["sample_counts"] = {"model": len(model_points),
                                   "reference": len(reference_points)}
        forward = one_sided_distance(model_points, reference_shape)
        backward = one_sided_distance(reference_points, model_shape)
        distance = max(forward, backward)
        rows.append(row("hausdorff", decide(distance, tol), model=distance,
                        deviation=distance, tolerance=tol,
                        note="two-sided distance between the surfaces, measured on surface samples"))
    except Refused as exc:
        rows.append(row("hausdorff", "inconclusive", note=f"{exc.reason} {exc.detail}".strip()))

    if difference_failure is None:
        difference_tolerance = tol * reference_measure["area"]
        rows.append(row("symdiff", decide(difference, difference_tolerance),
                        model=difference, reference=0.0, deviation=difference,
                        tolerance=difference_tolerance,
                        note="volume of the symmetric difference, by a boolean operation"))
    else:
        rows.append(row("symdiff", "inconclusive",
                        note=f"{difference_failure.reason} "
                             f"{difference_failure.detail}".strip()))

    statuses = [entry["status"] for entry in rows]
    if "failed" in statuses:
        verdict = "failed"
    elif "inconclusive" in statuses:
        verdict = "inconclusive"
    else:
        verdict = "passed"
    result["verdict"] = verdict
    result["elapsed_s"] = round(time.time() - started, 2)
    if verdict == "inconclusive":
        result["reason"] = next(entry["id"] for entry in rows if entry["status"] == "inconclusive")
    result["limits"].append("a form difference confined to a region smaller than the sample "
                            "spacing can be missed by the hausdorff row; the symdiff row does not "
                            "depend on sampling")
    return result


def kernel_versions():
    """The kernel and package versions the report has to name."""
    import importlib.metadata as metadata
    versions = {"python": sys.version.split()[0]}
    for package in ("cadquery", "cadquery-ocp", "numpy"):
        try:
            versions[package] = metadata.version(package)
        except metadata.PackageNotFoundError:
            versions[package] = None
    versions["occt"] = (versions.get("cadquery-ocp") or "").split(".")[:3]
    versions["occt"] = ".".join(versions["occt"]) if versions["occt"] else None
    return versions


def render_markdown(result):
    """The human report: one line per row with the numbers and the tolerance."""
    lines = ["# geom-verify: " + result["verdict"], ""]
    lines.append(f"- model: `{result['model']['path']}`")
    lines.append(f"- reference: `{result['reference']['path']}`")
    lines.append(f"- tolerance: {result['tolerance_mm']} mm; align: {result['align']}")
    kernel = result.get("kernel") or {}
    lines.append(f"- kernel: OCCT {kernel.get('occt')} via {kernel.get('cadquery')} "
                 f"(cadquery-ocp {kernel.get('cadquery-ocp')})")
    if result.get("reason"):
        lines.append(f"- reason: {result['reason']}")
    lines.append("")
    lines.append("| check | model | reference | deviation | tolerance | status |")
    lines.append("|---|---|---|---|---|---|")
    for entry in result.get("rows", []):
        lines.append("| {} | {} | {} | {} | {} | {} |".format(
            entry["id"], short(entry["model"]), short(entry["reference"]),
            short(entry["deviation"]), short(entry["tolerance"]), entry["status"]))
    if result.get("limits"):
        lines.append("")
        for limit in result["limits"]:
            lines.append(f"- limit: {limit}")
    return "\n".join(lines) + "\n"


def short(value):
    if value is None:
        return "-"
    if isinstance(value, float):
        return f"{value:.6g}"
    if isinstance(value, (list, tuple)):
        return "[" + ", ".join(short(item) for item in value) + "]"
    if isinstance(value, dict):
        return ", ".join(f"{key}: {short(item)}" for key, item in value.items())
    return str(value).replace("|", "/")


def write_reports(result, out_dir):
    os.makedirs(out_dir, exist_ok=True)
    with open(os.path.join(out_dir, "geom-verify.json"), "w", encoding="utf-8",
              newline="\n") as handle:
        json.dump(result, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    with open(os.path.join(out_dir, "geom-verify.md"), "w", encoding="utf-8",
              newline="\n") as handle:
        handle.write(render_markdown(result))


def reflection_check():
    """None when a reflected solid survives `affine`; otherwise what went wrong.

    INVARIANT: the mirror route must keep one solid of the same volume. MEASURED: the general
    transform raised `Standard_OutOfRange` in the kernel on a client export, so this row holds the
    replacement against regressing to it.
    """
    try:
        box = BRepPrimAPI_MakeBox(gp_Pnt(0.0, 0.0, 0.0), 10.0, 20.0, 30.0).Shape()
        before = measure(box)
        moved = affine(box, [[-1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]],
                       [0.0, 0.0, 0.0])
        after = measure(moved)
        if after["solids"] != 1:
            return "no solid after the reflection"
        if abs(after["volume"] - before["volume"]) > 1e-6 * before["volume"]:
            return "volume changed"
        return None
    except Exception as exc:  # noqa: BLE001 - the reason is the answer, not the traceback
        return f"{type(exc).__name__}: {exc}"


def symdiff_order_check(model_path, reference_path):
    """None when `compare` runs the boolean before the surface mesh; otherwise what went wrong.

    MEASURED: the kernel answers a wrong volume for a shape whose faces already carry a
    triangulation, so the order is what makes the `symdiff` row a measurement. The check watches
    the two calls instead of reproducing the kernel's wrong answer, which needs a cast part.
    """
    order = []
    real_samples, real_symdiff = surface_samples, symmetric_difference

    def watched_samples(*args, **kwargs):
        order.append("mesh")
        return real_samples(*args, **kwargs)

    def watched_symdiff(*args, **kwargs):
        order.append("symdiff")
        return real_symdiff(*args, **kwargs)

    globals()["surface_samples"] = watched_samples
    globals()["symmetric_difference"] = watched_symdiff
    try:
        compare(model_path, reference_path, 0.1, "none", DEFAULT_SAMPLES)
    finally:
        globals()["surface_samples"] = real_samples
        globals()["symmetric_difference"] = real_symdiff
    if "mesh" not in order or "symdiff" not in order:
        return "the pair did not reach both rows: " + ", ".join(order)
    if order.index("mesh") < order.index("symdiff"):
        return "the boolean ran after the surface mesh"
    return None


def iou_geometry_check(workdir):
    """The metric on real bodies: (ok, detail) pairs for the geometric half of the metric's tests.

    INVARIANT: the metric reads only rows this judge produces, so the bodies are built, compared and
    passed to the ONE function that computes IoU (`bench-run.py iou`); a change of the row shape
    breaks here rather than on a page. LIMIT: a form difference in a region smaller than the sample
    spacing is not a failed row - see the missing-hole case.
    """
    import importlib.util
    here = os.path.dirname(os.path.abspath(__file__))
    spec = importlib.util.spec_from_file_location("bench_run_iou", os.path.join(here, "bench-run.py"))
    metric = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(metric)

    def write(shape, name):
        path = os.path.join(workdir, name + ".step")
        writer = STEPControl_Writer()
        writer.Transfer(shape, STEPControl_AsIs)
        if writer.Write(path) != 1:
            raise Refused("step_write_failed", path)
        return path

    def pocket(shape, x0, y0):
        tool = BRepPrimAPI_MakeBox(gp_Pnt(x0, y0, -1.0), 20.0, 20.0, 12.0).Shape()
        return BRepAlgoAPI_Cut(shape, tool).Shape()

    def hole(shape, radius):
        # MEASURED: a hole at the centre of the face sits exactly on a sample of the coarse mesh, so
        # the distance row sees it at any radius; the hole is placed off the diagonal on purpose.
        axis = gp_Ax2(gp_Pnt(30.0, 20.0, -1.0), gp_Dir(0.0, 0.0, 1.0))
        tool = BRepPrimAPI_MakeCylinder(axis, radius, 12.0).Shape()
        return BRepAlgoAPI_Cut(shape, tool).Shape()

    plate = BRepPrimAPI_MakeBox(gp_Pnt(0.0, 0.0, 0.0), 100.0, 60.0, 10.0).Shape()
    cases = [
        ("identical bodies", plate, plate),
        ("equal volume, another form", pocket(plate, 60.0, 30.0), pocket(plate, 10.0, 10.0)),
        ("missing hole r1.0", plate, hole(plate, 1.0)),
        ("missing hole r7.0", plate, hole(plate, 7.0)),
    ]
    found = []
    for index, (label, model, reference) in enumerate(cases):
        verify = compare(write(model, "iou-model-%d" % index),
                         write(reference, "iou-reference-%d" % index), 0.1, "none", 100)
        value = metric.iou(verify)
        statuses = {entry["id"]: entry["status"] for entry in verify["rows"]}
        found.append((label, verify["verdict"], value, statuses))
    checks = []

    def check(ok, detail):
        checks.append((ok, detail))

    identical = found[0][2]
    check(identical["reason"] is None and identical["percent"] >= 99.999,
          "IoU of identical bodies is 100: %r" % identical["percent"])
    other = found[1]
    check(other[3].get("volume") == "passed" and other[3].get("symdiff") == "failed",
          "equal volume and another form: the volume row passes, the symdiff row fails")
    check(other[2]["reason"] is None and other[2]["percent"] < 100.0,
          "IoU of equal volumes with another form is below 100: %r" % other[2]["percent"])
    # LIMIT: the judge has no rule for a critical element. MEASURED: at 0.1 mm the symdiff tolerance
    # is the tolerance times the reference area (1520 mm3 on this plate), so a hole of 31 mm3 fails no
    # row by arithmetic and only the distance row can see it - when a sample lands in the hole. The
    # task rule for critical elements is what must turn this into a FAIL, and the IoU stays high.
    small = found[2]
    check(small[3].get("volume") == "passed" and small[3].get("symdiff") == "passed"
          and small[2]["percent"] > 99.0,
          "a missing hole of r1.0 passes the volume rows at a high IoU: %r, %s"
          % (small[2]["percent"], small[3]))
    print("note: a missing r1.0 hole at 0.1 mm, 100 samples: verdict %s" % small[1])
    big = found[3]
    check(big[3].get("volume") == "failed" and big[3].get("symdiff") == "failed"
          and big[2]["percent"] < 98.0,
          "a missing hole of r7.0 fails the volume rows by their own tolerance: %r"
          % big[2]["percent"])
    return checks


def boolean_identity_check():
    """The rule that decides whether an empty intersection may become a difference.

    The cases are the recorded ones: an honest pair (three numbers from the judge of `korpus-3d`),
    a pair whose union is short of the sum while the intersection is empty, and a union that lost
    the whole body. LIMIT: the rule is arithmetic; that the kernel can fail this way is measured on
    the recorded runs, not rebuilt here.
    """
    total = 245001.0
    return [
        (confirmed_intersection(0.0, total, total),
         "an empty intersection with a union equal to the sum is confirmed"),
        (confirmed_intersection(63709.627, 181183.239, total),
         "an honest pair satisfies the identity inside the tolerance"),
        (not confirmed_intersection(0.0, total - 54147.0, total),
         "an empty intersection against a smaller union is refused"),
        (not confirmed_intersection(0.0, 0.0, total),
         "a union that lost the body is refused"),
    ]


def self_test():
    """Build the CadQuery families and check every expected verdict of every pair.

    Returns 0 only when every pair produced exactly the expected verdict AND every row the pair
    declares `expect_rows_passed` came back `passed` - that second half is what proves the
    instrument separates form from numbers rather than merely reporting a difference somewhere.
    """
    workdir = tempfile.mkdtemp(prefix="geom-verify-selftest-")
    builder = os.path.join(os.path.dirname(os.path.abspath(__file__)), "geom-ref-build.py")
    built = subprocess.run([sys.executable, "-I", builder, "--out", workdir],
                           capture_output=True, text=True, encoding="utf-8", errors="replace")
    if built.returncode != 0:
        print("FAIL the reference families did not build: " + (built.stdout + built.stderr)[-800:])
        return 1
    with open(os.path.join(workdir, "pairs.json"), encoding="utf-8") as handle:
        pairs = json.load(handle)["pairs"]
    checks, failures = [], []
    for pair in pairs:
        result = compare(os.path.join(workdir, pair["model"]),
                         os.path.join(workdir, pair["reference"]), 0.1, "none",
                         DEFAULT_SAMPLES)
        ok = result["verdict"] == pair["expect"]
        detail = f"{pair['id']}: got {result['verdict']}, want {pair['expect']}"
        if ok and result["verdict"] == "inconclusive":
            ok = result["verdict"] != "passed" and "inconclusive" in [
                entry["status"] for entry in result["rows"]]
        for identifier in pair.get("expect_rows_passed", []):
            entry = next((item for item in result["rows"] if item["id"] == identifier), None)
            if entry is None or entry["status"] != "passed":
                ok = False
                detail += f"; row {identifier} is {entry['status'] if entry else 'absent'}"
        for side, wanted in (pair.get("expect_dropped_non_solids") or {}).items():
            got = (result.get(side) or {}).get("dropped_non_solids")
            if got != wanted:
                ok = False
                detail += f"; {side} dropped {got}, want {wanted}"
        print(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)
        if not ok:
            failures.append(pair["id"])
    first = pairs[0]
    ordered = symdiff_order_check(os.path.join(workdir, first["model"]),
                                  os.path.join(workdir, first["reference"]))
    print(("PASS " if ordered is None else "FAIL ")
          + "symdiff runs before the surface mesh: " + (ordered or "boolean first"))
    checks.append(ordered is None)
    if ordered:
        failures.append("symdiff_order")
    reflected = reflection_check()
    print(("PASS " if reflected is None else "FAIL ")
          + "affine handles a reflection: " + (reflected or "one solid, same volume"))
    checks.append(reflected is None)
    if reflected:
        failures.append("affine_reflection")
    for ok, detail in iou_geometry_check(workdir) + boolean_identity_check():
        print(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)
        if not ok:
            failures.append(detail)
    print(f"SELF-TEST {'PASS' if not failures else 'FAIL'} {sum(checks)}/{len(checks)}")
    return 0 if not failures else 1


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    parser = argparse.ArgumentParser(description="Verify a STEP model against a STEP reference.")
    parser.add_argument("--model")
    parser.add_argument("--reference")
    parser.add_argument("--tol", type=float, default=0.1, help="tolerance of form, millimetres")
    parser.add_argument("--align", choices=("none", "bbox", "principal"), default="none")
    parser.add_argument("--samples", type=int, default=DEFAULT_SAMPLES)
    parser.add_argument("--out", help="directory for geom-verify.json and geom-verify.md")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args(argv)

    if args.self_test:
        return self_test()
    if not args.model or not args.reference:
        parser.print_usage()
        print("нужны --model и --reference (или --self-test)")
        return 3
    if args.tol <= 0.0:
        print("--tol обязан быть больше нуля")
        return 3
    result = compare(args.model, args.reference, args.tol, args.align, args.samples)
    print(render_markdown(result))
    if args.out:
        write_reports(result, args.out)
    return {"passed": 0, "failed": 1, "inconclusive": 2}[result["verdict"]]


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
