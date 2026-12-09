"""Write the first solid of a STEP file to another STEP file: the solids-only probe of the sample.

Why it exists: a client export carries the construction axes of a revolution as a
`GEOMETRIC_CURVE_SET` next to the body, and a judge that measures the whole file sees them in the
bounding box and in the surface distance. The probe shows the body alone; `scripts/geom-verify.py`
does the same filtering by itself and names how many non-solid roots it dropped.

Usage: <PY> -I solids_only.py <model.step> <solids-only.step>
"""
import sys

from OCP.Interface import Interface_Static
from OCP.STEPControl import STEPControl_AsIs, STEPControl_Reader, STEPControl_Writer
from OCP.TopAbs import TopAbs_SOLID
from OCP.TopExp import TopExp_Explorer

reader = STEPControl_Reader()
reader.ReadFile(sys.argv[1])
reader.TransferRoots()
shape = reader.OneShape()
explorer = TopExp_Explorer(shape, TopAbs_SOLID)
solids = []
while explorer.More():
    solids.append(explorer.Current())
    explorer.Next()
print("solids", len(solids))
Interface_Static.SetCVal_s("write.step.unit", "MM")
writer = STEPControl_Writer()
writer.Transfer(solids[0], STEPControl_AsIs)
writer.Write(sys.argv[2])
