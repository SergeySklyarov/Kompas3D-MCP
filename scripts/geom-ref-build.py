"""Build the CadQuery reference solids of `scripts/geom-ref-families/` as STEP files.

WHY A SEPARATE GENERATOR. The instrument `scripts/geom-verify.py` compares a model with a reference,
and a reference built by the same kernel that built the model would share its defects: a mistake of
the КОМПАС kernel or of the adapter would land in both sides and cancel out. The references are
therefore built by CadQuery from the parameters in the JSON files next to this script, and only those
parameters and this generator are kept in git - the STEP files go to the evidence directory.

The families also decide what `geom-verify.py --self-test` expects: each JSON file lists its parts
and the pairs of them with the expected verdict. That makes the acceptance set data, not code.

Usage (the OCCT environment `<venv>` outside the product tree):
  <venv>\\Scripts\\python.exe -I scripts\\geom-ref-build.py --out <dir>

Exit code 0 - every part written and `pairs.json` produced; 2 - an unknown family, part or kind.
"""

import argparse
import json
import os
import re
import sys

import cadquery as cq

from OCP.BRep import BRep_Builder
from OCP.BRepBuilderAPI import BRepBuilderAPI_MakeEdge, BRepBuilderAPI_Transform
from OCP.gp import gp_Pnt, gp_Trsf
from OCP.STEPControl import STEPControl_Writer, STEPControl_AsIs
from OCP.TopoDS import TopoDS_Compound

FAMILIES_DIR = "scripts/geom-ref-families"

# A length in the file is this many millimetres; the STEP writer always writes millimetres.
UNIT_FACTOR_MM = {"mm": 1.0, "inch": 25.4}

BROKEN_STEP = """ISO-10303-21;
HEADER;
FILE_DESCRIPTION(('truncated on purpose'),'2;1');
FILE_NAME('broken','',(''),(''),'','','');
FILE_SCHEMA(('AP242_MANAGED_MODEL_BASED_3D_ENGINEERING_MIM_LF { 1 0 10303 442 1 1 4 }'));
ENDSEC;
DATA;
#1 = CARTESIAN_POINT('',(0.,0.,0.));
#2 = CARTESIAN_POINT('',(100.,0.,0.));
#3 = DIRECTION('',(0.,0.,1.));
#4 = VECTOR('',#3,1.);
"""


def build_plate(params):
    """A plate with through pockets, through holes and cylindrical bosses on top, in millimetres."""
    x, y, z = float(params["x"]), float(params["y"]), float(params["z"])
    body = cq.Workplane("XY").box(x, y, z, centered=(False, False, False))
    for x0, y0, w, h in params.get("cut_boxes", []):
        pocket = (cq.Workplane("XY").box(w, h, z + 2, centered=(False, False, False))
                  .translate((x0, y0, -1.0)))
        body = body.cut(pocket)
    for cx, cy, r in params.get("cut_cylinders", []):
        hole = (cq.Workplane("XY").center(cx, cy).circle(r).extrude(z + 2)
                .translate((0, 0, -1.0)))
        body = body.cut(hole)
    for cx, cy, r, h in params.get("bosses", []):
        boss = cq.Workplane("XY").workplane(offset=z).center(cx, cy).circle(r).extrude(h)
        body = body.union(boss)
    return body.val().wrapped


def build_plate_axes(params):
    """The plate plus one free edge far outside it as its own root.

    MEASURED: the STEP writer exports a free edge as a geometric curve set, and the reader returns
    it as a second, non-solid root - the shape a client export of construction axes produces.
    """
    body = build_plate(params)
    edge = BRepBuilderAPI_MakeEdge(gp_Pnt(-200.0, 0.0, -50.0), gp_Pnt(200.0, 0.0, -50.0)).Edge()
    builder = BRep_Builder()
    compound = TopoDS_Compound()
    builder.MakeCompound(compound)
    builder.Add(compound, body)
    builder.Add(compound, edge)
    return compound


BUILDERS = {"plate": build_plate, "plate_axes": build_plate_axes}


def scaled(shape, factor):
    """The shape scaled uniformly about the origin; the identity factor returns it untouched."""
    if factor == 1.0:
        return shape
    trsf = gp_Trsf()
    trsf.SetScale(gp_Pnt(0.0, 0.0, 0.0), factor)
    return BRepBuilderAPI_Transform(shape, trsf, True).Shape()


def write_step(shape, path):
    writer = STEPControl_Writer()
    writer.Transfer(shape, STEPControl_AsIs)
    if writer.Write(path) != 1:
        raise SystemExit("STEP writer refused: " + path)


def declare_unit(path, name, factor):
    """Rewrite the length unit of a written STEP as `factor` millimetres per `name`.

    MEASURED: the OCCT STEP writer ignores its own unit setting and always writes millimetres with
    `SI_UNIT(.MILLI.,.METRE.)`, so an inch file has to be declared by rewriting that one instance.
    The coordinates stay as written, which is why the caller scales the solid first.
    """
    with open(path, encoding="utf-8", errors="replace") as handle:
        text = handle.read()
    pattern = re.compile(r"#(\d+) = \( LENGTH_UNIT\(\) NAMED_UNIT\(\*\) SI_UNIT\(\.MILLI\.,\.METRE\.\) \);")
    found = pattern.search(text)
    if not found:
        raise SystemExit("no millimetre length unit to rewrite in " + path)
    base = found.group(1)
    highest = max(int(number) for number in re.findall(r"#(\d+)", text))
    dimensions, conversion, milli = (str(highest + 1), str(highest + 2), str(highest + 3))
    text = text[:found.start()] + (
        f"#{base} = ( LENGTH_UNIT() NAMED_UNIT(#{dimensions}) "
        f"CONVERSION_BASED_UNIT('{name.upper()}',#{conversion}) );") + text[found.end():]
    extra = (f"#{dimensions} = DIMENSIONAL_EXPONENTS(1.,0.,0.,0.,0.,0.,0.);\n"
             f"#{conversion} = LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE({factor!r}),#{milli});\n"
             f"#{milli} = ( LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.) );\n")
    marker = text.rfind("ENDSEC;")
    text = text[:marker] + extra + text[marker:]
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def strip_unit(path):
    """Remove the length unit instance and every reference to it, leaving a file without one.

    INVARIANT: the file stays syntactically readable - the reference is dropped from the unit context
    as well, otherwise the reader would meet an unresolved id and the case would test a broken file
    instead of a file whose scale is simply not stated.
    """
    with open(path, encoding="utf-8", errors="replace") as handle:
        text = handle.read()
    found = re.search(r"#(\d+) = \( LENGTH_UNIT\(\) [^;]*\);", text)
    if not found:
        raise SystemExit("no LENGTH_UNIT to strip in " + path)
    base = found.group(1)
    text = text.replace(found.group(0), "")
    leading = re.compile(r"(GLOBAL_UNIT_ASSIGNED_CONTEXT\s*\(\s*\()\s*#" + base + r"\s*,")
    if leading.search(text):
        text = leading.sub(r"\1", text)
    else:
        text = re.sub(r",\s*#" + base + r"(?=\s*[,)])", "", text)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def build_part(spec, out_dir, by_name):
    """Write one part of a family; `by_name` resolves the `from` of a derived part."""
    name = spec["name"]
    path = os.path.join(out_dir, name + ".step")
    kind = spec["kind"]
    if kind == "empty":
        open(path, "wb").close()
        return path
    if kind == "broken":
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(BROKEN_STEP)
        return path
    if kind == "unit_less":
        source = by_name[spec["from"]]
        if source["kind"] not in BUILDERS:
            raise SystemExit(f"{name}: 'from' must name a built part, not {source['kind']!r}")
        write_step(scaled(BUILDERS[source["kind"]](source["params"]), 1.0), path)
        strip_unit(path)
        return path
    if kind not in BUILDERS:
        raise SystemExit("unknown part kind: " + kind)
    units = spec.get("units", "mm")
    if units not in UNIT_FACTOR_MM:
        raise SystemExit("unknown unit: " + units)
    unit_factor = UNIT_FACTOR_MM[units]
    shape = scaled(BUILDERS[kind](spec["params"]), 1.0 / unit_factor)
    write_step(shape, path)
    if unit_factor != 1.0:
        declare_unit(path, units, unit_factor)
    return path


def build_family(path, out_root):
    """Build every part of one family file and return its pairs with paths relative to `out_root`."""
    with open(path, encoding="utf-8-sig") as handle:
        family = json.load(handle)
    name = family["family"]
    out_dir = os.path.join(out_root, name)
    os.makedirs(out_dir, exist_ok=True)
    by_name = {spec["name"]: spec for spec in family["parts"]}
    for spec in family["parts"]:
        build_part(spec, out_dir, by_name)
    pairs = []
    for pair in family["pairs"]:
        for side in ("model", "reference"):
            if pair[side] not in by_name:
                raise SystemExit(f"{name}: pair {pair['id']} names an unknown part {pair[side]!r}")
        pairs.append({"id": pair["id"], "family": name,
                      "model": f"{name}/{pair['model']}.step",
                      "reference": f"{name}/{pair['reference']}.step",
                      "expect": pair["expect"],
                      "expect_rows_passed": pair.get("expect_rows_passed", []),
                      "why": pair.get("why", "")})
    return name, pairs


def main(argv):
    parser = argparse.ArgumentParser(description="Build the CadQuery reference STEP files.")
    parser.add_argument("--out", required=True, help="directory for the STEP files and pairs.json")
    parser.add_argument("--families", default=FAMILIES_DIR, help="directory of family JSON files")
    parser.add_argument("--only", action="append", default=[], help="build only this family (repeatable)")
    args = parser.parse_args(argv)

    if not os.path.isdir(args.families):
        print("нет каталога семейств: " + args.families)
        return 2
    os.makedirs(args.out, exist_ok=True)
    names, pairs = [], []
    for name in sorted(os.listdir(args.families)):
        if not name.endswith(".json"):
            continue
        family_path = os.path.join(args.families, name)
        if args.only:
            with open(family_path, encoding="utf-8-sig") as handle:
                if json.load(handle)["family"] not in args.only:
                    continue
        built, family_pairs = build_family(family_path, args.out)
        names.append(built)
        pairs.extend(family_pairs)
    with open(os.path.join(args.out, "pairs.json"), "w", encoding="utf-8", newline="\n") as handle:
        json.dump({"families": names, "pairs": pairs}, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    print(f"families: {', '.join(names)}; pairs: {len(pairs)}; out: {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
