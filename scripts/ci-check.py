#!/usr/bin/env python3
"""One command that checks the repository: the same steps on the stand and on a cloud runner.

    python scripts/ci-check.py [--no-kompas] [--out <dir>] [--skip-tests]

Steps, one row of the final table each:

  restore     dotnet restore of what this mode builds
  build       Release x64 (Platform=x64 is fixed by Directory.Build.props) of the same set
  tests       unit tests that need no vendor interop
  schemas     schema dump of the built Host vs the committed `schemas/` - a drift is a FAIL
  contract    published `tools/list` vs the committed schemas, read by scripts/contract-diff.py
  sbom        CycloneDX bill of materials of this build, written into `--out`
  profiles    release profiles vs matrix rows, read by scripts/sync-matrix-rows.py --dry-run
  guards      lint-dashes.py, long-comment-blocks.py, check-evidence-links.py,
              check-history-anchors.py
  self-tests  --self-test of the release instruments named in SELF_TESTS

MODES. A machine without the KOMPAS interop cannot build `KompasMcp.Api5Adapter` (the only assembly
allowed to touch COM), the Worker that hosts it, or the P0 probe; five test files need the adapter
itself. So `--no-kompas`, or a machine where Directory.Build.props finds no interop, builds
Contracts, Domain, Host, the InteropScan tool and the unit tests, and PRINTS what it therefore did
not check. Without the key the whole solution is built and every test runs.

LIMIT: this instrument is not the acceptance run. `scripts/mcp-smoke.py --all` drives a live KOMPAS
and stays the full run of AGENTS.md; the cloud cannot replace it.
History: docs/decisions/releases.md#ci-cloud
"""

from __future__ import annotations

import argparse
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PY = sys.executable
PROTOCOL = "2025-06-18"

SOLUTION = "KompasMcp.sln"
# What builds without the vendor interop, in dependency order; the test project comes last because
# building it builds the Host, and the schema/contract steps need that Host anyway.
CLOUD_PROJECTS = [
    "src/KompasMcp.Contracts/KompasMcp.Contracts.csproj",
    "src/KompasMcp.Domain/KompasMcp.Domain.csproj",
    "tools/KompasMcp.InteropScan/KompasMcp.InteropScan.csproj",
    "src/KompasMcp.Host/KompasMcp.Host.csproj",
]
UNIT_PROJECT = "tests/Unit/KompasMcp.Unit/KompasMcp.Unit.csproj"
INTEROP_PROJECTS = ["src/KompasMcp.Api5Adapter", "src/KompasMcp.Worker", "tools/KompasMcp.P0Probe"]
HOST_EXE = os.path.join(ROOT, "src", "KompasMcp.Host", "bin", "x64", "Release", "net10.0-windows",
                        "KompasMcp.Host.exe")
UNIT_PROJECT_PATH = os.path.join(ROOT, UNIT_PROJECT)

# INVARIANT: the release instruments are self-tested here, in the same run the release passes
# through. A tool whose own battery is red cannot vouch for a release, and the cloud would otherwise
# run only the instruments it happens to call.
SELF_TESTS = [
    "scripts/package-release.py",
    "scripts/verify-delivery.py",
    "scripts/sync-matrix-rows.py",
    "scripts/lint-dashes.py",
    "scripts/long-comment-blocks.py",
    "scripts/check-evidence-links.py",
    "scripts/check-history-anchors.py",
    "scripts/bench-site.py",
    "scripts/bench-site-findings.py",
    "scripts/bench-site-native.py",
]


class Step:
    """One row of the table: what ran, how long, and the log it wrote."""

    def __init__(self, name, title):
        self.name = name
        self.title = title
        self.ok = False
        self.summary = ""
        self.seconds = 0.0
        self.log = None

    def fail(self, summary):
        self.ok = False
        self.summary = summary
        return self

    def pass_(self, summary):
        self.ok = True
        self.summary = summary
        return self


def run(argv, log_path, cwd=ROOT, env=None):
    """Run one command, tee its output to `log_path`; returns (returncode, text)."""
    os.makedirs(os.path.dirname(log_path), exist_ok=True)
    started = time.time()
    done = subprocess.run(argv, cwd=cwd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          text=True, encoding="utf-8", errors="replace", env=env)
    text = done.stdout or ""
    with open(log_path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write("$ " + " ".join(argv) + f"\n# exit {done.returncode}, "
                     f"{time.time() - started:.1f} s\n\n" + text)
    return done.returncode, text


def last_lines(text, count=12):
    lines = [line for line in text.splitlines() if line.strip()]
    return "\n".join(lines[-count:])


def dotnet_property(project, name):
    """One evaluated MSBuild property of `project`, or None when the query itself failed.

    MEASURED: `-getProperty:X` alone prints the bare value ("true"), while two names print an object
    with a "Properties" map. A second name is asked for so the answer has one shape.
    """
    done = subprocess.run(["dotnet", "msbuild", os.path.join(ROOT, project), "-p:Configuration=Release",
                           f"-getProperty:{name}", "-getProperty:Configuration"], cwd=ROOT,
                          stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True,
                          encoding="utf-8", errors="replace")
    if done.returncode != 0:
        return None
    try:
        return (json.loads(done.stdout).get("Properties") or {}).get(name)
    except (json.JSONDecodeError, AttributeError):
        return None


def removed_test_files():
    """The `Compile Remove` entries of the unit project: what a build without interop leaves out."""
    import xml.etree.ElementTree as ElementTree
    try:
        tree = ElementTree.parse(UNIT_PROJECT_PATH)
    except (OSError, ElementTree.ParseError):
        return []
    names = []
    for group in tree.getroot().findall("ItemGroup"):
        if (group.get("Condition") or "").replace(" ", "") != "'$(KompasInteropAvailable)'!='true'":
            continue
        for item in group.findall("Compile"):
            names += [name.strip() for name in (item.get("Remove") or "").split(";") if name.strip()]
    return names


def step_restore(step, cloud):
    targets = CLOUD_PROJECTS + [UNIT_PROJECT] if cloud else [SOLUTION]
    extra = ["-p:KompasInteropAvailable=false"] if cloud else []
    built = 0
    for index, target in enumerate(targets):
        code, text = run(["dotnet", "restore", target, *extra],
                         os.path.join(step.dir, f"restore-{index}.log"))
        if code != 0:
            return step.fail(f"restore {target} - код {code}:\n{last_lines(text)}")
        built += 1
    return step.pass_(f"restore: {built} проекта(ов)")


def step_build(step, cloud):
    targets = CLOUD_PROJECTS + [UNIT_PROJECT] if cloud else [SOLUTION]
    extra = ["-p:KompasInteropAvailable=false"] if cloud else []
    for index, target in enumerate(targets):
        code, text = run(["dotnet", "build", target, "-c", "Release", "--no-restore", *extra],
                         os.path.join(step.dir, f"build-{index}.log"))
        if code != 0:
            return step.fail(f"build {target} - код {code}:\n{last_lines(text)}")
    return step.pass_(f"собрано Release x64: {len(targets)}")


def step_tests(step, cloud):
    target = UNIT_PROJECT if cloud else SOLUTION
    code, text = run(["dotnet", "test", target, "-c", "Release", "--no-build",
                      *(["-p:KompasInteropAvailable=false"] if cloud else [])],
                     os.path.join(step.dir, "tests.log"))
    counts = ""
    for line in text.splitlines():
        if "Passed:" in line and "Failed:" in line:
            counts = " ".join(line.split())
    # MEASURED: the summary line is `Passed!  - Failed:     0, Passed:  2196, ...`; the whitespace is
    # collapsed before the comparison, so the pattern carries one space.
    if code != 0 or "Failed: 0," not in counts:
        return step.fail(f"тесты - код {code}: {counts or last_lines(text, 6)}")
    return step.pass_(counts)


def tools_from_schemas(directory):
    """`tools/list`-shaped entries materialised from a schema folder (input + optional output)."""
    tools = []
    for name in sorted(os.listdir(directory)):
        path = os.path.join(directory, name)
        if not name.endswith(".json") or os.path.isdir(path):
            continue
        with open(path, encoding="utf-8-sig") as handle:
            tool = {"name": name[:-len(".json")], "inputSchema": json.load(handle)}
        answer = os.path.join(directory, "output", name)
        if os.path.isfile(answer):
            with open(answer, encoding="utf-8-sig") as handle:
                tool["outputSchema"] = json.load(handle)
        tools.append(tool)
    return tools


def schema_text(path):
    """A schema file as one comparable line: key order and line breaks must not look like a drift."""
    with open(path, encoding="utf-8-sig") as handle:
        return json.dumps(json.load(handle), sort_keys=True, ensure_ascii=False)


def step_schemas(step):
    """The Host writes its schema set; every file must equal the committed one."""
    emitted = os.path.join(step.dir, "schemas")
    if not os.path.isfile(HOST_EXE):
        return step.fail(f"нет сборки Хоста: {HOST_EXE}")
    host_log = os.path.join(step.dir, "emit-schemas.log")
    code, text = run([HOST_EXE, "--emit-schemas", emitted], host_log)
    if code != 0:
        return step.fail(f"схемы не выгружены, код {code}:\n{last_lines(text)}")
    committed = os.path.join(ROOT, "schemas")
    problems, checked = [], 0
    for base, _, names in os.walk(committed):
        for name in sorted(names):
            if not name.endswith(".json"):
                continue
            path = os.path.join(base, name)
            rel = os.path.relpath(path, committed)
            fresh = os.path.join(emitted, rel)
            checked += 1
            if not os.path.isfile(fresh):
                problems.append(f"в выгрузке нет {rel}")
            elif schema_text(path) != schema_text(fresh):
                problems.append(f"схема {rel} разошлась с закоммиченной")
    for base, _, names in os.walk(emitted):
        for name in sorted(names):
            if name.endswith(".json") and not os.path.isfile(
                    os.path.join(committed, os.path.relpath(os.path.join(base, name), emitted))):
                problems.append(f"в выгрузке лишний {os.path.relpath(os.path.join(base, name), emitted)}")
    if problems:
        return step.fail("дрейф схем: " + "; ".join(problems[:5])
                         + (f" и ещё {len(problems) - 5}" if len(problems) > 5 else ""))
    return step.pass_(f"сверено схем: {checked}, дрейфа нет")


def host_tools_list(step):
    """`tools/list` of the built Host over stdio: the published catalog, not the schema folder."""
    sys.path.insert(0, os.path.join(ROOT, "scripts"))
    from api_audit_common import HostClient  # noqa: E402 - the one stdio client of the instruments
    config = os.path.join(step.dir, "host-config.json")
    # INVARIANT: `update_check` is off - the check must not turn a CI run into an outbound request.
    with open(config, "w", encoding="utf-8", newline="\n") as handle:
        json.dump({"log_path": os.path.join(step.dir, "host.jsonl"),
                   "journal_path": os.path.join(step.dir, "journal.jsonl"),
                   "control_copy_directory": os.path.join(step.dir, "control-copies"),
                   "update_check": False}, handle, ensure_ascii=False, indent=2)
    client = HostClient(HOST_EXE, config)
    try:
        client.call("initialize", {"protocolVersion": PROTOCOL, "capabilities": {},
                                   "clientInfo": {"name": "ci-check", "version": "1"}}, timeout=120)
        client.send({"jsonrpc": "2.0", "method": "notifications/initialized"})
        return client.call("tools/list", {}, timeout=180).get("tools", [])
    finally:
        client.close()


def step_contract(step):
    """For every tool the catalog publishes and `schemas/` describes, the two must agree.

    MEASURED: `tools/list` publishes 14 tools while `schemas/` holds one file per registry operation,
    so comparing the two SETS would report every run-subset operation as lost. The comparison is
    therefore over the intersection, and by tool name - a schema edited in code without regenerating
    `schemas/` shows up as a lost field or enum. Operations reachable only through `kompas_run` are
    covered by the schema drift step, which compares all of them.
    """
    if not os.path.isfile(HOST_EXE):
        return step.fail(f"нет сборки Хоста: {HOST_EXE}")
    schema_tools = tools_from_schemas(os.path.join(ROOT, "schemas"))
    committed = os.path.join(step.dir, "schemas-tools.json")
    with open(committed, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(schema_tools, handle, ensure_ascii=False)
    try:
        published_tools = host_tools_list(step)
    except (RuntimeError, TimeoutError, OSError) as error:
        return step.fail(f"Хост не отдал tools/list: {error}")
    published = os.path.join(step.dir, "tools-list.json")
    with open(published, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(published_tools, handle, ensure_ascii=False)
    both = sorted({tool["name"] for tool in schema_tools} & {tool["name"] for tool in published_tools})
    if not both:
        return step.fail("ни одного общего инструмента: каталог и схемы описывают разные наборы")
    code, text = run([PY, "-I", os.path.join(ROOT, "scripts", "contract-diff.py"), committed,
                      published, *both], os.path.join(step.dir, "contract-diff.log"))
    breaks = [line for line in text.splitlines() if line.startswith("tools with a structural break:")]
    if code != 0:
        return step.fail(f"контракт - код {code}: " + (breaks[0] if breaks else last_lines(text, 8)))
    return step.pass_(f"{breaks[0] if breaks else 'ломок нет'}; сверено инструментов {len(both)} "
                      f"из {len(published_tools)} опубликованных")


def step_sbom(step, cloud, out_dir):
    """The bill of materials of THIS build, built by the release instrument's own function."""
    spec = importlib.util.spec_from_file_location(
        "package_release", os.path.join(ROOT, "scripts", "package-release.py"))
    package_release = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(package_release)
    version = package_release.product_version(
        open(os.path.join(ROOT, "Directory.Build.props"), encoding="utf-8-sig").read())
    host_bin = os.path.dirname(HOST_EXE)
    candidates = ["KompasMcp.Host.exe", "KompasMcp.Host.dll", "KompasMcp.Worker.exe",
                  "KompasMcp.Worker.dll", "KompasMcp.Api5Adapter.dll", "KompasMcp.Domain.dll",
                  "KompasMcp.Contracts.dll"]
    own_files = [(name, os.path.join(host_bin, name)) for name in candidates
                 if os.path.isfile(os.path.join(host_bin, name))]
    projects = list(CLOUD_PROJECTS) + ([] if cloud else [
        "src/KompasMcp.Api5Adapter/KompasMcp.Api5Adapter.csproj",
        "src/KompasMcp.Worker/KompasMcp.Worker.csproj"])
    assets = [os.path.join(ROOT, *project.split("/")[:-1], "obj", "project.assets.json")
              for project in projects]
    assets = [path for path in assets if os.path.isfile(path)]
    if not own_files or not assets:
        return step.fail("нечего описать: нет ни собранных файлов, ни графа restore")
    sbom = package_release.sbom_document(version, own_files, assets,
                                         package_release.framework_version(host_bin))
    problems = package_release.sbom_problems(sbom, version, [name for name, _ in own_files])
    path = os.path.join(out_dir, f"KompasMCP-{version}-sbom.cdx.json")
    os.makedirs(out_dir, exist_ok=True)
    text = json.dumps(sbom, ensure_ascii=False, indent=2) + "\n"
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)
    if problems:
        return step.fail("SBOM: " + "; ".join(problems))
    return step.pass_(f"CycloneDX {package_release.SBOM_SPEC}, компонентов "
                      f"{len(sbom['components'])}: {os.path.relpath(path, ROOT)}")


def step_profiles(step):
    """A delivered operation that no profile takes leaves a matrix row with proof nobody owns.

    INVARIANT: every matrix row that names a release profile is named by that profile, and both
    agree. The instrument is read-only and needs no KOMPAS, so the step is the same on the stand
    and in the cloud; a red profile instrument used to be invisible to both acceptance runs.
    History: docs/decisions/releases.md#ci-cloud
    """
    code, text = run([PY, "-I", os.path.join(ROOT, "scripts", "sync-matrix-rows.py"), "--dry-run"],
                     os.path.join(step.dir, "sync-matrix-rows.log"))
    if code != 0:
        problems = [line.strip()[2:] for line in text.splitlines() if line.startswith("  - ")]
        return step.fail(f"профили и матрица - код {code}: "
                         + ("; ".join(problems) or last_lines(text, 8)))
    summary = [line.strip() for line in text.splitlines()
               if line.startswith(("строк матрицы:", "создано/обновлено:"))]
    return step.pass_("; ".join(summary) or "профили и матрица сопоставлены")


def step_guards(step, cloud):
    commands = [
        ("lint-dashes", [PY, "-I", os.path.join(ROOT, "scripts", "lint-dashes.py")]),
        ("long-comment-blocks", [PY, "-I", os.path.join(ROOT, "scripts", "long-comment-blocks.py"),
                                 "src", "tests", "scripts"]),
        ("check-evidence-links", [PY, "-I", os.path.join(ROOT, "scripts", "check-evidence-links.py")]
         + (["--tracked-only"] if cloud else [])),
        ("check-history-anchors", [PY, "-I", os.path.join(ROOT, "scripts",
                                                          "check-history-anchors.py")]),
    ]
    for index, (name, argv) in enumerate(commands):
        code, text = run(argv, os.path.join(step.dir, f"guard-{index}-{name}.log"))
        if code != 0:
            return step.fail(f"{name} - код {code}:\n{last_lines(text)}")
    return step.pass_("стражи: " + ", ".join(name for name, _ in commands) + " - 0")


def step_self_tests(step):
    failed = []
    for index, script in enumerate(SELF_TESTS):
        name = os.path.basename(script)
        code, text = run([PY, "-I", os.path.join(ROOT, script), "--self-test"],
                         os.path.join(step.dir, f"self-test-{index}-{name}.log"))
        if code != 0:
            failed.append(f"{name} - код {code}: {last_lines(text, 4)}")
    if failed:
        return step.fail("; ".join(failed))
    return step.pass_(f"приборов проверено: {len(SELF_TESTS)}")


def not_checked(cloud):
    """What this run did not check: the cloud checks less than the stand, and that must be visible."""
    lines = []
    if cloud:
        lines.append("не собираются (нужен interop КОМПАС): "
                     + ", ".join(os.path.basename(path) for path in INTEROP_PROJECTS))
        removed = removed_test_files()
        if removed:
            lines.append(f"не компилируются и не идут {len(removed)} файлов тестов адаптера: "
                         + ", ".join(removed))
        lines.append("check-evidence-links читает только отслеживаемые файлы: ссылки на "
                     "docs/acceptance и scratch в облаке непроверяемы")
    lines.append("`scripts/mcp-smoke.py --all` (живой КОМПАС) и клиентская приёмка - отдельно: "
                 "этот прибор их не заменяет")
    return lines


def report(steps, cloud):
    width = max(len(step.title) for step in steps)
    print("")
    print(f"{'шаг'.ljust(width)}  итог   сек  подробности")
    for step in steps:
        verdict = "PASS" if step.ok else "FAIL"
        summary = step.summary.splitlines()[0] if step.summary else ""
        print(f"{step.title.ljust(width)}  {verdict}  {step.seconds:5.1f}  {summary}")
    print("")
    for step in steps:
        if not step.ok:
            print(f"--- {step.title}: " + (f"лог {step.log}" if step.log else "лога нет"))
            print(step.summary)
            print("")
    print("не проверено этим запуском:")
    for line in not_checked(cloud):
        print("  - " + line)
    failed = [step.title for step in steps if not step.ok]
    if failed:
        print("\nИТОГ: FAIL - " + ", ".join(failed))
        return 1
    print("\nИТОГ: 0 - все шаги прошли")
    return 0


def main():
    parser = argparse.ArgumentParser(description="Единая проверка репозитория: стенд и облако.")
    parser.add_argument("--no-kompas", action="store_true",
                        help="режим облака: только то, что собирается и тестируется без interop КОМПАС")
    parser.add_argument("--out", default=os.path.join(ROOT, "artifacts", "ci"),
                        help="каталог артефактов и логов (по умолчанию artifacts/ci)")
    parser.add_argument("--skip-tests", action="store_true", help="не запускать модульные тесты")
    args = parser.parse_args()

    out_dir = os.path.abspath(args.out)
    detected = dotnet_property(CLOUD_PROJECTS[3], "KompasInteropAvailable")
    cloud = args.no_kompas or detected != "true"
    if cloud and not args.no_kompas:
        print("interop КОМПАС не найден: включён режим облака (как --no-kompas)")
    os.makedirs(out_dir, exist_ok=True)

    commit = subprocess.run(["git", "rev-parse", "--short", "HEAD"], cwd=ROOT, stdout=subprocess.PIPE,
                            text=True, encoding="utf-8", errors="replace").stdout.strip()
    print(f"ci-check: {os.path.basename(ROOT)} @ {commit or '?'}, python {sys.version.split()[0]}, "
          f"режим {'облака' if cloud else 'стенда'}")
    print(f"артефакты и логи: {out_dir}")

    steps = []
    with tempfile.TemporaryDirectory(prefix="ci-check-", ignore_cleanup_errors=True) as work:
        def start(name, title):
            step = Step(name, title)
            step.dir = os.path.join(work, name)
            os.makedirs(step.dir, exist_ok=True)
            step.log = step.dir
            steps.append(step)
            return step

        def timed(step, action, *extra):
            started = time.time()
            try:
                action(step, *extra)
            finally:
                step.seconds = time.time() - started
            return step

        timed(start("restore", "restore"), step_restore, cloud)
        timed(start("build", "сборка"), step_build, cloud)
        if args.skip_tests:
            skipped = Step("tests", "тесты")
            skipped.log = None
            steps.append(skipped.fail("пропущен ключом --skip-tests"))
        else:
            timed(start("tests", "тесты"), step_tests, cloud)
        timed(start("schemas", "схемы"), step_schemas)
        timed(start("contract", "контракт"), step_contract)
        timed(start("sbom", "SBOM"), step_sbom, cloud, out_dir)
        timed(start("profiles", "профили"), step_profiles)
        timed(start("guards", "стражи"), step_guards, cloud)
        timed(start("self-tests", "самопроверки"), step_self_tests)

        for step in steps:
            if step.log and not step.log.endswith(".log"):
                kept = os.path.join(out_dir, "logs", step.name)
                shutil.copytree(step.dir, kept, dirs_exist_ok=True)
                step.log = kept
        return report(steps, cloud)


if __name__ == "__main__":
    raise SystemExit(main())
