"""Convert STEP bodies to a GLB for the benchmark site, inside the OCCT environment.

WHY A SEPARATE PROCESS. `bench-site.py` runs on the plain interpreter, while the kernel lives in the
OCCT environment outside the product tree (`docs/decisions/geometry.md#occt-verify`). The site
generator starts this file with that interpreter, exactly as `bench-run.py` starts `geom-verify.py`.

WHY THE SHAPE COMES FROM `geom-verify.py`. That reader already applies the unit declared in the file
and keeps solids only, so the browser shows the same body the judge measures, in millimetres.

DOC: the writer is `RWGltf_CafWriter` ("The triangulation data should be precomputed within shapes"),
so the mesh is built before the document is written.

Usage (the OCCT environment `<venv>` lives outside the product tree):
  <venv>\\Scripts\\python.exe -I scripts\\bench-site-glb.py <model.step> <model.glb> [--deflection 0.6]

Exit code 0 - written, 2 - refused (unreadable file, no solid, unwritable target).
"""

import argparse
import importlib.util
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
READER = os.path.join(HERE, "geom-verify.py")
# MEASURED: an uncoloured GLB renders white on the page's light background and the shading tells
# little; one grey material gives the body readable edges without pretending to be its colour.
GREY = (0.55, 0.58, 0.62)


def load_reader():
    spec = importlib.util.spec_from_file_location("geom_verify", READER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def write_glb_bodies(bodies, target, deflection):
    """Write several coloured bodies as ONE scene: each body a node with its own RGB colour (0..1).

    INVARIANT: one scene means one depth buffer and one scale. MEASURED: `model-viewer` frames every
    model by its own bounding box - a requested distance is clamped to about 1,05 of that framing, so
    two viewers of one page can never share one scale. Bodies of one scene keep their proportions
    exactly as built, which is what `docs/decisions/bench.md#viewer-diff` relies on.
    """
    from OCP.BRepMesh import BRepMesh_IncrementalMesh
    from OCP.Message import Message_ProgressRange
    from OCP.Quantity import Quantity_Color, Quantity_TOC_RGB
    from OCP.RWGltf import RWGltf_CafWriter
    from OCP.TCollection import TCollection_AsciiString, TCollection_ExtendedString
    from OCP.TColStd import TColStd_IndexedDataMapOfStringString
    from OCP.TDocStd import TDocStd_Document
    from OCP.XCAFApp import XCAFApp_Application
    from OCP.XCAFDoc import XCAFDoc_ColorGen, XCAFDoc_DocumentTool

    # MEASURED: without a mesh the writer produces an empty file; the deviation is coarse on purpose,
    # a site picture needs the shape, not a surface deviation a hundredth of a millimetre wide.
    for shape, _colour in bodies:
        BRepMesh_IncrementalMesh(shape, deflection, False, deflection, True)
    application = XCAFApp_Application.GetApplication_s()
    document = TDocStd_Document(TCollection_ExtendedString("XmlXCAF"))
    application.NewDocument(TCollection_ExtendedString("XmlXCAF"), document)
    tool = XCAFDoc_DocumentTool.ShapeTool_s(document.Main())
    for shape, _colour in bodies:
        tool.AddShape(shape, False)
    tool.UpdateAssemblies()
    colours = XCAFDoc_DocumentTool.ColorTool_s(document.Main())
    for shape, colour in bodies:
        colours.SetColor(shape, Quantity_Color(float(colour[0]), float(colour[1]), float(colour[2]),
                                              Quantity_TOC_RGB), XCAFDoc_ColorGen)
    writer = RWGltf_CafWriter(TCollection_AsciiString(target), True)
    writer.SetParallel(True)
    written = writer.Perform(document, TColStd_IndexedDataMapOfStringString(),
                             Message_ProgressRange())
    if not written or not os.path.isfile(target) or os.path.getsize(target) == 0:
        raise RuntimeError("the writer produced no file: %s" % target)


def write_glb(shape, target, deflection, colour=GREY):
    """One body as a GLB of its own, in the colour given."""
    write_glb_bodies([(shape, colour)], target, deflection)


def convert(source, target, deflection):
    gv = load_reader()
    shape, info = gv.read_shape(source, "model")
    write_glb(shape, target, deflection)
    return info


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    parser = argparse.ArgumentParser()
    parser.add_argument("source")
    parser.add_argument("target")
    parser.add_argument("--deflection", type=float, default=0.6,
                        help="mesh deflection in millimetres")
    args = parser.parse_args(argv)
    try:
        info = convert(args.source, args.target, args.deflection)
    except Exception as exc:  # noqa: BLE001 - the caller reads the refusal, not a traceback
        print("glb: refused: %s" % exc, flush=True)
        return 2
    print("glb: %s -> %s (%s solids, %s faces dropped as non-solid)"
          % (os.path.basename(args.source), os.path.basename(args.target),
             info["solids"], info["dropped"]), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
