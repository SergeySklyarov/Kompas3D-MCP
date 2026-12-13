"""Prepare and check a KOMPAS part download for a benchmark STEP file.

python -I scripts/bench-site-native.py --step model.step [--native model.m3d] --occt-python <python>
python -I scripts/bench-site-native.py --self-test

The site calls resolve() without starting an application. Only the preparation command requires
KOMPAS, the existing Release host and the geometry verification environment.
"""

import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import tempfile


ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / "artifacts" / "bench-native"
DOWNLOADS = Path(os.environ.get("KOMPAS_MCP_BENCH_NATIVE") or WORK / "downloads").resolve()


def step_key(step):
    """Keep the schema, units and model data in the key across fresh millimetre re-exports."""
    data = Path(step).read_bytes().replace(b"\r\n", b"\n")
    # MEASURED: matching reference exports differ only in the timestamp in HEADER/FILE_NAME.
    # INVARIANT: never replace anything inside DATA, even a timestamp used as a model parameter.
    header, separator, body = data.partition(b"\nDATA;")
    if separator:
        header = re.sub(rb"(FILE_NAME\('[^']*',\s*')\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d'",
                        rb"\1'", header, count=1)
    return hashlib.sha256(header + separator + body).hexdigest()


def resolve(step, directory=DOWNLOADS):
    """Return a checked (path, provenance) pair or None for a new STEP file."""
    name = step_key(step)
    manifest = directory / (name + ".json")
    if not manifest.exists():
        return None
    metadata = json.loads(manifest.read_text(encoding="utf-8"))
    part = directory / (name + ".m3d")
    if (metadata.get("source") not in {"original", "imported"} or not part.is_file()
            or hashlib.sha256(part.read_bytes()).hexdigest() != metadata.get("sha256")):
        raise SystemExit(f"site: invalid native download for {step}")
    return str(part), metadata["source"]


def record(step, part, source, directory=DOWNLOADS, verification=None):
    directory.mkdir(parents=True, exist_ok=True)
    name = step_key(step)
    metadata = {"source": source, "sha256": hashlib.sha256(part.read_bytes()).hexdigest()}
    if verification:
        metadata["round_trip"] = {
            "verdict": verification["verdict"],
            "reason": verification.get("reason"),
            "tolerance_mm": verification["tolerance_mm"],
            "checks": {r["id"]: {"status": r["status"], "deviation": r["deviation"]}
                       for r in verification["rows"]},
        }
    shutil.copyfile(part, directory / (name + ".m3d"))
    (directory / (name + ".json")).write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
    return resolve(step, directory)


def round_trip(bench, work, native):
    """Save a public copy and export the geometry after reopening that copy."""
    config = str(work / "kompas-mcp.json")
    bench.write_config(str(work), config)
    client = bench.smoke_client(bench.BUILD, config)

    def call(tool, **params):
        return bench.mcp_must(tool, bench.mcp_call(client, "kompas_" + tool, params))

    def close(document):
        call("close_document", document_id=document, dirty_policy="discard")

    def revision(document):
        return call("get_context", document_id=document, detail="minimal")["revision"]

    target = str(work / "model.m3d")
    try:
        call("acquire_session")
        app = call("connect", mode="launch", make_visible=False)["application_id"]
        try:
            # DOC: ksdocument3d_open.html, ksdocument3d_saveas.html. Edit only a staging copy:
            # the recorded native file must keep its original name and revision.
            if native:
                document = call("open_document", application_id=app,
                                path=str(work / "source.m3d"), access="edit")["id"]
                try:
                    call("save_document", document_id=document, expected_revision=revision(document),
                         target_path=target)
                finally:
                    close(document)
            else:
                # DOC: ksdocument3d_loadfromadditionformat.html. The imported body has no feature
                # history, so its provenance must be visible to the reader.
                result = call("import_step", application_id=app, input_path=str(work / "source.step"),
                              desired_kind="part", target_path=target)
                for document in result["created_document_ids"]:
                    close(document)
                if not result.get("body_count") or result.get("component_count"):
                    raise SystemExit("site: expected a standalone part")
            # DOC: ksdocument3d_saveastoadditionformat.html. A successful save does not verify units
            # or geometry; compare the reopened part with the STEP shown on the page.
            document = call("open_document", application_id=app, path=target, access="read_only")["id"]
            try:
                call("export_step", document_id=document, expected_revision=revision(document),
                     output_path=str(work / "reopened.step"))
            finally:
                close(document)
        finally:
            call("disconnect", application_id=app, close_owned_application=True)
            call("release_session")
    finally:
        client.close()


def consistent(verified, native):
    """Keep the original verdict even when the import cannot be compared by booleans."""
    if verified.get("verdict") == "passed":
        return True
    # MEASURED: after STEP import and re-export the kernel may report a common volume larger
    # than the smaller body. Only a direct import may rely on the other checks in this case.
    # INVARIANT: an external native file must independently match the full comparison.
    if native or verified.get("verdict") != "inconclusive" or verified.get("reason") != "symdiff":
        return False
    rows = {r["id"]: r for r in verified["rows"]}
    required = {"units", "topology", "volume", "area", "bbox", "centroid", "moments", "hausdorff"}
    return (set(rows) == required | {"symdiff"}
            and all(rows[key]["status"] == "passed" for key in required)
            and rows["symdiff"]["status"] == "inconclusive"
            and "boolean_inconsistent" in rows["symdiff"]["note"])


def prepare(step, native, occt):
    current = resolve(step)
    if current and not native:
        return current
    spec = importlib.util.spec_from_file_location("bench_run", ROOT / "scripts" / "bench-run.py")
    bench = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(bench)
    if not (Path(bench.BUILD) / "KompasMcp.Host.exe").is_file():
        raise SystemExit("site: build the Release host first")
    WORK.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="part-", dir=WORK))
    print(f"site: checking {step} in {work}", flush=True)
    shutil.copyfile(step, work / "source.step")
    if native:
        shutil.copyfile(native, work / "source.m3d")
    round_trip(bench, work, native)
    verified = bench.verify_geometry(str(work / "reopened.step"), str(work / "source.step"),
                                     {"tol_mm": 0.01, "samples": 600}, occt, str(work / "geometry"))
    if not consistent(verified, native):
        raise SystemExit(f"site: geometry mismatch or unavailable comparison, see {work}")
    if verified["verdict"] != "passed":
        print(f"site: imported body, boolean comparison inconclusive, see {work}")
    return record(work / "source.step", work / "model.m3d", "original" if native else "imported",
                  verification=verified)


def self_test():
    checks = [{"id": name, "status": "passed"} for name in
              ("units", "topology", "volume", "area", "bbox", "centroid", "moments", "hausdorff")]
    checks.append({"id": "symdiff", "status": "inconclusive", "note": "boolean_inconsistent"})
    verification = {"rows": checks, "verdict": "inconclusive", "reason": "symdiff"}
    assert consistent(verification, False)
    assert not consistent(verification, True)
    checks[0]["status"] = "failed"
    assert not consistent(verification, False)
    with tempfile.TemporaryDirectory() as td:
        folder = Path(td)
        step = folder / "test.step"
        part = folder / "test.m3d"
        part.write_bytes(b"fixture")
        step.write_bytes(b"FILE_NAME('test','2000-01-01T10:00:00');\nDATA;\n#1=test;")
        assert resolve(step, folder) is None
        path, mode = record(step, part, "imported", folder)
        assert mode == "imported" and Path(path).read_bytes() == part.read_bytes()
        step.write_bytes(step.read_bytes().replace(b"10:00:00", b"11:00:00").replace(b"\n", b"\r\n"))
        assert resolve(step, folder) == (path, mode)
        step.write_bytes(step.read_bytes() + b"#2=another;")
        assert resolve(step, folder) is None
        path, mode = record(step, part, "original", folder)
        assert mode == "original"
        Path(path).write_bytes(b"wrong file")
        try:
            resolve(step, folder)
        except SystemExit:
            print("native self-test OK")
            return
        raise AssertionError("corrupt download accepted")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--step", type=Path)
    parser.add_argument("--native", type=Path, help="original model with its feature history")
    parser.add_argument("--occt-python", default=os.environ.get("KOMPAS_MCP_OCCT_PYTHON"))
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    if not args.step or not args.occt_python or not Path(args.occt_python).is_file():
        parser.error("--step and --occt-python are required")
    print(*prepare(args.step, args.native, args.occt_python))


if __name__ == "__main__":
    main()
