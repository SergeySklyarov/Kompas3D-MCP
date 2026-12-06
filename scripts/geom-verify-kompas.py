"""Run the reference solids through КОМПАС and verify the copies that come back.

WHY THIS IS A SEPARATE SCRIPT. `geom-verify.py` must not touch КОМПАС at all: it reads two finished
STEP files with an external kernel, and that is what makes its verdict independent. The pairs that do
involve КОМПАС - a reference imported by `kompas_import_step` and written back by
`kompas_export_step` - are produced here and then handed to the same verification code.

WHAT IT CHECKS, and why each check is there:
  * every reference of a family, written by CadQuery, imported and exported by КОМПАС, must still
    pass against its own file - that is the "same solid through another kernel" case;
  * every declared pair of the family, re-run on the round-tripped copies, must keep the verdict it
    had on the CadQuery files - a difference must not disappear because the kernel re-wrote both
    sides of it.

The КОМПАС version is read from the `kompas_connect` answer, never assumed. The stand tool
`.cycle/tools/kompas_switch.py` switches the version and is not called from here.

Usage (the OCCT environment, because the verification code is imported):
  C:\\Projects\\KompasMCP-tools\\occt-venv\\Scripts\\python.exe -I scripts\\geom-verify-kompas.py \
      --out <dir> [--family plate-thickness] [--host <KompasMcp.Host.exe>]

Exit code 0 - every expectation held; 1 - at least one did not; 2 - the driver could not run.
"""

import argparse
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import uuid

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "scripts"))

from localconfig import local_config  # noqa: E402

DEFAULT_HOST = os.path.join("src", "KompasMcp.Host", "bin", "x64", "Release", "net10.0-windows",
                            "KompasMcp.Host.exe")


def load_module(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def build_references(out_dir):
    """Build the CadQuery references through the generator; returns the directory of the files."""
    builder = os.path.join(ROOT, "scripts", "geom-ref-build.py")
    refs = os.path.join(os.path.abspath(out_dir), "refs")
    done = subprocess.run([sys.executable, "-I", builder, "--out", refs],
                          capture_output=True, text=True, encoding="utf-8", errors="replace")
    if done.returncode != 0:
        raise SystemExit("the reference families did not build: " + (done.stdout + done.stderr)[-800:])
    return refs


def import_export(client, application_id, source, target, timeout):
    """One STEP in and one STEP out through КОМПАС; returns a report of what happened."""
    report = {"source": source, "target": target, "steps": []}
    is_error, envelope, _ = client.tool("kompas_import_step", {
        "application_id": application_id, "input_path": source, "desired_kind": "part",
        "target_path": None, "operation_id": str(uuid.uuid4())}, timeout=timeout)
    report["steps"].append({"call": "kompas_import_step", "is_error": is_error,
                            "status": (envelope or {}).get("status"),
                            "error": ((envelope or {}).get("error") or {}).get("code")})
    if is_error:
        report["failed"] = "import"
        return report
    documents = ((envelope or {}).get("result") or {}).get("created_document_ids") or []
    if not documents:
        report["failed"] = "import_without_document"
        return report
    document = documents[0]
    _, context, _ = client.tool("kompas_get_context", {"document_id": document, "detail": "full"},
                                timeout=timeout)
    revision = ((context or {}).get("result") or {}).get("revision")
    is_error, envelope, _ = client.tool("kompas_export_step", {
        "document_id": document, "expected_revision": revision, "output_path": target,
        "operation_id": str(uuid.uuid4())}, timeout=timeout)
    result = (envelope or {}).get("result") or {}
    report["steps"].append({"call": "kompas_export_step", "is_error": is_error,
                            "status": (envelope or {}).get("status"),
                            "units": result.get("units"),
                            "unique_solids": result.get("unique_solids"),
                            "error": ((envelope or {}).get("error") or {}).get("code")})
    client.tool("kompas_close_document", {"document_id": document, "dirty_policy": "discard",
                                         "operation_id": str(uuid.uuid4())}, timeout=timeout)
    if is_error:
        report["failed"] = "export"
    return report


def referenced_parts(document):
    """Every part a declared pair names, as `family/part`."""
    names = set()
    for pair in document["pairs"]:
        names.add(pair["model"])
        names.add(pair["reference"])
    return sorted(names)


def round_trip_all(client, application_id, refs, out_dir, families, timeout, verify):
    """Import and export every referenced solid; returns (document, copies, reports)."""
    with open(os.path.join(refs, "pairs.json"), encoding="utf-8") as handle:
        document = json.load(handle)
    copies, reports = {}, []
    for name in referenced_parts(document):
        family, _, filename = name.partition("/")
        if families and family not in families:
            continue
        source = os.path.join(refs, family, filename)
        if verify.read_units(source)["factor_mm"] is None:
            continue
        target = os.path.join(out_dir, "kompas", family + "--" + filename)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        report = import_export(client, application_id, source, target, timeout)
        report["part"] = name
        reports.append(report)
        if not report.get("failed"):
            copies[name] = target
    return document, copies, reports


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    parser = argparse.ArgumentParser(description="Verify the КОМПАС round trip of the references.")
    parser.add_argument("--out", required=True, help="directory for the evidence of this run")
    parser.add_argument("--work", default=os.path.join(ROOT, "scratch", "geom-verify-kompas-work"),
                        help="directory the Host may write to (a configured writable root)")
    parser.add_argument("--family", action="append", default=[], help="only these families")
    parser.add_argument("--host", default=os.path.join(ROOT, DEFAULT_HOST))
    parser.add_argument("--timeout", type=int, default=600)
    args = parser.parse_args(argv)
    if not os.path.isfile(args.host):
        print("Хост не собран: " + args.host)
        return 2

    verify = load_module("geom_verify", os.path.join(ROOT, "scripts", "geom-verify.py"))
    smoke = load_module("smoke", os.path.join(ROOT, "scripts", "mcp-smoke.py"))
    work = os.path.abspath(args.work)
    os.makedirs(work, exist_ok=True)
    refs = build_references(work)

    client = smoke.Client(args.host, local_config(ROOT))
    application_id = None
    application = None
    try:
        client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                   "clientInfo": {"name": "geom-verify-kompas", "version": "0"}},
                    timeout=60)
        client.notify("notifications/initialized")
        _, envelope, _ = client.tool("kompas_connect", {"mode": "launch", "make_visible": False,
                                                       "operation_id": str(uuid.uuid4())},
                                     timeout=args.timeout)
        application_id = (envelope or {}).get("application_id")
        application = ((envelope or {}).get("result") or {}).get("application")
        if not application_id:
            print("КОМПАС не подключился: " + json.dumps(envelope, ensure_ascii=False)[:600])
            return 2
        document, copies, reports = round_trip_all(client, application_id, refs, work,
                                                  set(args.family), args.timeout, verify)
    finally:
        if application_id:
            try:
                client.tool("kompas_disconnect", {"application_id": application_id,
                                                 "close_owned_application": True,
                                                 "operation_id": str(uuid.uuid4())},
                            timeout=args.timeout)
            except Exception as exc:  # noqa: BLE001
                print("отключение не удалось: " + str(exc))
        client.close()

    outcomes = []
    for name in sorted(copies):
        reference = os.path.join(refs, name)
        result = verify.compare(copies[name], reference, 0.1, "none", verify.DEFAULT_SAMPLES)
        outcomes.append({"pair": name, "kind": "roundtrip_against_itself", "expect": "passed",
                         "got": result["verdict"], "result": result})
    for pair in document["pairs"]:
        if pair["model"] not in copies or pair["reference"] not in copies:
            continue
        result = verify.compare(copies[pair["model"]], copies[pair["reference"]], 0.1, "none",
                                verify.DEFAULT_SAMPLES)
        outcomes.append({"pair": pair["id"], "kind": "declared_pair_on_copies",
                         "expect": pair["expect"], "got": result["verdict"], "result": result})

    payload = {"application": application, "host": args.host,
               "round_trips": reports, "outcomes": outcomes,
               "verdicts_matched": sum(1 for item in outcomes if item["got"] == item["expect"]),
               "outcomes_total": len(outcomes)}
    os.makedirs(args.out, exist_ok=True)
    # The Host writes only inside a configured root, so the STEP files are produced in `--work` and
    # copied into the evidence directory afterwards, unchanged. MEASURED: the import leaves an `.m3d`
    # file named after the source STEP next to the export, and those are not evidence of this run.
    for folder in ("refs", "kompas"):
        shutil.copytree(os.path.join(work, folder), os.path.join(args.out, folder),
                        dirs_exist_ok=True, ignore=shutil.ignore_patterns("*.m3d"))
    with open(os.path.join(args.out, "kompas-pairs.json"), "w", encoding="utf-8",
              newline="\n") as handle:
        json.dump(payload, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    lines = ["# geom-verify through КОМПАС", "",
             "- application: " + json.dumps(application, ensure_ascii=False),
             "- round trips: %d; outcomes: %d" % (len(reports), len(outcomes)), "",
             "| pair | kind | expect | got |", "|---|---|---|---|"]
    for item in outcomes:
        lines.append("| %s | %s | %s | %s |" % (item["pair"], item["kind"], item["expect"],
                                               item["got"]))
    with open(os.path.join(args.out, "kompas-pairs.md"), "w", encoding="utf-8",
              newline="\n") as handle:
        handle.write("\n".join(lines) + "\n")
    print("\n".join(lines))
    missed = [item for item in outcomes if item["got"] != item["expect"]]
    failed_imports = [report for report in reports if report.get("failed")]
    return 0 if not missed and not failed_imports else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
