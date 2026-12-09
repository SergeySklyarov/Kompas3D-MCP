"""Probe the `symdiff` row: the same boolean on the pair before and after the surface mesh.

MEASURED: on the korpus export the boolean answered 160675 mm3 after `geom-verify.py` had meshed
the faces and 643 mm3 before it, so the instrument now runs the boolean first. This probe
reproduces both numbers on any model and reference and prints them side by side.

Usage: <PY> -I symdiff_probe.py <model.step> <reference.step> [samples] [tol]
"""
import importlib.util
import os
import sys

from OCP.BRepCheck import BRepCheck_Analyzer

HERE = os.path.dirname(os.path.abspath(__file__))
VERIFY = os.path.join(HERE, "..", "..", "..", "scripts", "geom-verify.py")
spec = importlib.util.spec_from_file_location("geom_verify", VERIFY)
gv = importlib.util.module_from_spec(spec)
spec.loader.exec_module(gv)

model_path, reference_path = sys.argv[1], sys.argv[2]
samples = int(sys.argv[3]) if len(sys.argv) > 3 else 600
tol = float(sys.argv[4]) if len(sys.argv) > 4 else 1.1
model, model_facts = gv.read_shape(model_path, "model")
reference, reference_facts = gv.read_shape(reference_path, "reference")
print("columns: volume, dropped non-solid roots")
print("model    ", round(gv.volume_of(model), 1), model_facts["dropped"],
      "valid", BRepCheck_Analyzer(model).IsValid())
print("reference", round(gv.volume_of(reference), 1), reference_facts["dropped"],
      "valid", BRepCheck_Analyzer(reference).IsValid())
model_measure = gv.measure(model)
reference_measure = gv.measure(reference)
aligned, note = gv.align(model, model_measure, reference_measure, "principal")
aligned_measure = gv.measure(aligned)
print("before the mesh:", round(gv.symmetric_difference(
    aligned, reference, aligned_measure["volume"], reference_measure["volume"]), 1), "mm3;", note)
gv.surface_samples(aligned, samples, tol)
gv.surface_samples(reference, samples, tol)
print("after the mesh: ", round(gv.symmetric_difference(
    aligned, reference, aligned_measure["volume"], reference_measure["volume"]), 1), "mm3")
