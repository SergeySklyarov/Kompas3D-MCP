"""Probe the alignment of one model against a reference over the four sign variants of the axes.

The principal frame fixes the axes up to a sign, and the sign chosen by the dominant component can
turn the model into its mirror. This probe compares the four sign combinations by the symmetric
difference and the surface distance, so a reader sees whether the frame or the form carries the
difference.

Usage: <PY> -I align_variants.py <model.step> <reference.step> [more models ...]
"""
import importlib.util
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
VERIFY = os.path.join(HERE, "..", "..", "..", "scripts", "geom-verify.py")
spec = importlib.util.spec_from_file_location("geom_verify", VERIFY)
gv = importlib.util.module_from_spec(spec)
spec.loader.exec_module(gv)

RUNS = ((1, 1, 1), (1, -1, -1), (-1, 1, -1), (-1, -1, 1))
reference_path = sys.argv[2]
reference = gv.read_shape(reference_path, "reference")[0]
reference_measure = gv.measure(reference)
reference_axes, reference_centroid, _ = gv.principal_frame(reference_measure["matrix"],
                                                          reference_measure["centroid"])
for path in sys.argv[1:2] + sys.argv[3:]:
    model = gv.read_shape(path, "model")[0]
    model_measure = gv.measure(model)
    model_axes, model_centroid, _ = gv.principal_frame(model_measure["matrix"],
                                                       model_measure["centroid"])
    print("==", os.path.basename(path))
    for signs in RUNS:
        rotation = reference_axes @ np.diag(signs) @ model_axes.T
        offset = [reference_centroid[k] - float(rotation[k] @ np.array(model_centroid))
                  for k in range(3)]
        aligned = gv.affine(model, rotation.tolist(), offset)
        aligned_measure = gv.measure(aligned)
        difference = gv.symmetric_difference(aligned, reference, aligned_measure["volume"],
                                             reference_measure["volume"])
        fresh = gv.read_shape(reference_path, "reference")[0]
        model_points = gv.surface_samples(gv.affine(model, rotation.tolist(), offset), 600, 1.1)
        reference_points = gv.surface_samples(fresh, 600, 1.1)
        distance = max(gv.one_sided_distance(model_points, fresh),
                       gv.one_sided_distance(reference_points, aligned))
        print("  signs %s symdiff %.1f hausdorff %.3f" % (signs, difference, distance))
