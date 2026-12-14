"""Run one benchmark task on a headless dsh agent and judge the result.

WHAT THIS INSTRUMENT IS. A run is: a clean `bench/tasks/<id>` task, an agent (DeepSeek through
`dsh --profile benchmark --json`), the Release build of the current commit copied OUTSIDE the
repository, and a mechanical verdict from a reader that is not the agent's word: `scripts/geom-verify.py`
for 3D output, the drawing reader in `verify_drawing` for 2D. There is no model in the judge.

WHY THE HOST IS COPIED. The product refuses to write outside its configured roots, and a Host started
from the repository tree would carry the repository's own config. A copied build plus a per-run config
gives the agent exactly one writable directory - its run directory - and the run records the build
stamp, so a number cannot be attributed to an unknown binary.

WHY THE AGENT IS SANDBOXED. `DSH_PERMISSION_MODE=workspace-write` (the harness default) keeps the
agent's own file tools inside the run directory. The reference STEP, `task.json`, the repository and
former runs are therefore invisible to it, which is what makes the task a measurement.

INVARIANTS
- The API key is read from `~/.dsh/.credentials.yaml` and goes only to the dsh child environment:
  never to argv, a log, a result file or stdout.
- A run directory is never reused: the repeat number is part of its path, and an existing
  `result.json` is not overwritten without `--again`.
- `pass` requires a mechanical check that the produced model IS the reference; a missing export is
  `fail`, not `error`.

WHY A REFERENCE RUN EXISTS. Some tasks cannot be passed by the agent, and a page that shows only the
agent's FAIL hides what the same MCP tools can build from the same sheet. `--reference-run` replaces
the agent with the task's own script (`task.json` `reference_script`) and keeps everything else: the
copied Host, the judge, the journal format. It is not an agent measurement, so it never enters the
agent series (`--summary`, the pass share, the runs table).

Usage:
  PY -I scripts/bench-run.py --self-test
  PY -I scripts/bench-run.py --prepare korpus-3d
  PY -I scripts/bench-run.py --run korpus-3d --repeat 3
  PY -I scripts/bench-run.py --run <task> --runner openrouter --model <id> --showcase
  PY -I scripts/bench-run.py --reference-run korpus-3d
  PY -I scripts/bench-run.py --sheet-preview bench/results/<day>/<task>/<repeat>
  PY -I scripts/bench-run.py --summary

Exit code 0 - the action succeeded (whatever the run verdicts); 2 - the instrument refused to run.
"""

import argparse
import base64
import datetime
import glob
import hashlib
import json
import math
import os
import re
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BENCH = os.path.join(ROOT, "bench")
TASKS = os.path.join(BENCH, "tasks")
RESULTS = os.path.join(BENCH, "results")
EXECUTOR = os.path.join(ROOT, ".cycle", "tools", "dsh_executor.py")
CREDENTIALS = os.path.expanduser(os.path.join("~", ".dsh", ".credentials.yaml"))
BUILD = os.path.join(ROOT, "src", "KompasMcp.Host", "bin", "x64", "Release", "net10.0-windows")
# LIMIT: the pin is duplicated from the cycle launcher because bench must run without `.cycle/`.
DSH_PKG_FALLBACK = "@deepseek-ai/dsh@0.2.2-rc.1"
PROFILE = "benchmark"
NPX = r"C:\Program Files\nodejs\npx.cmd"
BUILD_STAMP_SENTINEL = re.compile(r"^\d+\.\d+\.\d+\+[0-9a-f]{7,40}$")
VERDICTS = ("pass", "fail", "partial", "error", "timeout", "limit")
# INVARIANT: a reference run is a scripted build through the same Host, judge and journal format; it
# is not an agent measurement, so its role is recorded and its result never joins the agent series.
# History: docs/decisions/bench.md#reference-run
REFERENCE_ROLE = "reference"
SHOWCASE_ROLE = "showcase"
# INVARIANT: these three fields are what the site groups and filters by; the ordering of LEVELS is
# what makes "not below advanced" checkable. History: docs/decisions/bench.md#methodology-v1
DIRECTIONS = ("drawing_to_3d", "drawing_reproduction", "3d_to_drawing")
LEVELS = ("basic", "intermediate", "advanced", "expert")
# INVARIANT: the review the task asks of the model lives in its own file of the run directory, so the
# run records it and the audit's table attributes its lines to a tool.
# History: docs/decisions/bench.md#methodology-v2
REVIEW_RELATIVE = os.path.join("out", "mcp_review.json")


def say(text=""):
    print(text, flush=True)


def utc_now():
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def local_stamp():
    return datetime.datetime.now().strftime("%Y%m%d-%H%M%S")


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


# ── Neutral paths: a published run names no machine of its author ─────────────
# INVARIANT: every artifact written under bench/results carries NO path of this machine. MEASURED: the
# personal profile root appeared 3118 times in the published run data and the release guard refused the
# set; the data cannot simply be removed, because the site is built from it. The prefix is replaced AT
# WRITE TIME with a neutral label, so a call still reads the path the agent saw and verdicts do not move.
# History: docs/decisions/bench.md#site
NEUTRAL_USER_ROOTS = (
    (re.compile(r"(?i)([A-Z]):[\\/]+Users(?:[\\/]+[^\\/\s\"']+)?"), "<home>"),
    (re.compile(r"(?i)([A-Z]):[\\/]+Projects(?:[\\/]+[^\\/\s\"']+)?"), "<projects>"),
    (re.compile(r"(?i)([A-Z]):[\\/]+Documents(?:[\\/]+[^\\/\s\"']+)?"), "<documents>"),
)

# LIMIT: only text artifacts are rewritten; a binary (a STEP body, a .cdw drawing) is never touched,
# because rewriting it would break the sha256 the result records.
NEUTRAL_TEXT_SUFFIXES = (".json", ".jsonl", ".ndjson", ".md", ".log")


def neutral_rules(base=None):
    """Compiled (pattern, label) pairs: the run's own roots first, then any personal root left over."""
    roots = []
    for value, label in ((base, "<bench-base>"), (ROOT, "<bench-base>"),
                         (os.path.expanduser("~"), "<home>")):
        if not value:
            continue
        value = os.path.abspath(value)
        if any(value.lower() == known.lower() for known in (item[0] for item in roots)):
            continue
        roots.append((value, label))
    # Longest first: the bench base lies under the home root on this machine.
    roots.sort(key=lambda item: len(item[0]), reverse=True)
    # A backslash in the source may arrive doubled or quadrupled (a JSON string inside a JSON string).
    rules = [(re.compile(re.escape(value).replace("\\\\", "[\\\\/]+"), re.IGNORECASE), label)
             for value, label in roots]
    return rules + list(NEUTRAL_USER_ROOTS)


def de_personalize(text, rules=None):
    """Replace this machine's path prefixes with neutral labels; other text is unchanged."""
    for rx, label in rules if rules is not None else neutral_rules():
        text = rx.sub(label, text)
    return text


def neutralize_file(path, rules=None):
    """Rewrite one text artifact in place; True when it changed, False when it was clean, None when the
    suffix says binary (the file is left alone)."""
    if os.path.splitext(path)[1].lower() not in NEUTRAL_TEXT_SUFFIXES:
        return None
    with open(path, encoding="utf-8", errors="replace", newline="") as handle:
        text = handle.read()
    fresh = de_personalize(text, rules)
    if fresh == text:
        return False
    with open(path, "w", encoding="utf-8", newline="") as handle:
        handle.write(fresh)
    return True


def neutralize_text_tree(directory, rules=None):
    """Neutralize every text artifact under a directory; returns the paths that changed."""
    changed = []
    for base, _, names in os.walk(directory):
        for name in sorted(names):
            path = os.path.join(base, name)
            if neutralize_file(path, rules) is True:
                changed.append(path)
    return changed


def write_json_file(path, value, rules=None):
    """Write JSON whose text carries no machine prefix; indent and the final newline stay as before."""
    os.makedirs(os.path.dirname(path) or ".", exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(de_personalize(json.dumps(value, ensure_ascii=False, indent=2), rules) + "\n")


def neutralize_paths(targets, write):
    """Report (and with `write`, rewrite) the machine prefixes in the given files or directories.

    INVARIANT: the caller names the paths, so the instrument never guesses what to publish. A binary is
    named as skipped, never rewritten. Exit 0 means nothing personal remains under the given targets.
    """
    rules = neutral_rules()
    files, skipped, changed = [], [], []
    for target in targets:
        path = os.path.abspath(target)
        if os.path.isdir(path):
            for base, _, names in os.walk(path):
                files.extend(sorted(os.path.join(base, name) for name in names))
        elif os.path.isfile(path):
            files.append(path)
        else:
            say("REFUSE no such file or directory: %s" % target)
            return 2
    for path in files:
        if os.path.splitext(path)[1].lower() not in NEUTRAL_TEXT_SUFFIXES:
            skipped.append(path)
            continue
        with open(path, encoding="utf-8", errors="replace", newline="") as handle:
            text = handle.read()
        fresh = de_personalize(text, rules)
        if fresh == text:
            continue
        changed.append(path)
        if write:
            with open(path, "w", encoding="utf-8", newline="") as handle:
                handle.write(fresh)
    for path in changed:
        say("%s %s" % ("NEUTRALIZED" if write else "WOULD_REWRITE",
                       os.path.relpath(path, ROOT)))
    say("text files: %d, changed: %d, binary skipped: %d"
        % (len(files) - len(skipped), len(changed), len(skipped)))
    if changed and not write:
        say("dry run: nothing written; pass --write to apply")
        return 1
    return 0


def run(argv, **kwargs):
    """Run a command and return (code, stdout, stderr); text mode, UTF-8, never raises on refusal."""
    done = subprocess.run(argv, capture_output=True, text=True, encoding="utf-8",
                          errors="replace", **kwargs)
    return done.returncode, done.stdout or "", done.stderr or ""


def git(*args):
    code, out, _ = run(["git"] + list(args), cwd=ROOT)
    return code, out.strip()


def git_state():
    code, commit = git("rev-parse", "HEAD")
    if code != 0:
        raise SystemExit("bench: not a git checkout")
    _, porcelain = git("status", "--porcelain")
    dirty = [line for line in porcelain.splitlines() if line.strip()]
    return {"commit": commit, "dirty": bool(dirty), "porcelain": dirty}


def product_version():
    with open(os.path.join(ROOT, "Directory.Build.props"), encoding="utf-8-sig") as handle:
        match = re.search(r"<Version>\s*([^<\s]+)\s*</Version>", handle.read())
    if not match:
        raise SystemExit("bench: no <Version> in Directory.Build.props")
    return match.group(1)


def build_stamp():
    """The `<Version>+<commit>` stamp the SDK wrote into the copied Host, or None."""
    dll = os.path.join(BUILD, "KompasMcp.Host.dll")
    if not os.path.isfile(dll):
        return None
    code, out, _ = run(["powershell", "-NoProfile", "-Command",
                        "(Get-Item '%s').VersionInfo.ProductVersion" % dll])
    value = out.strip().splitlines()[-1].strip() if out.strip() else ""
    return value if BUILD_STAMP_SENTINEL.match(value) else None


def base_dir(argument=None):
    """Where run directories, the host copy and the references live: outside the repository.

    MEASURED: `%LOCALAPPDATA%` is redirected into an application package container on this machine,
    so a base under it is readable only through that container's path. The user profile is a plain
    directory and gives the same "outside the repository" guarantee without the redirection.
    """
    if argument:
        return os.path.abspath(argument)
    root = os.environ.get("KOMPAS_MCP_BENCH_DIR") or os.path.join(
        os.path.expanduser("~"), "KompasMCP-bench")
    return os.path.abspath(root)


def dsh_pkg():
    try:
        with open(EXECUTOR, encoding="utf-8") as handle:
            match = re.search(r'^DSH_PKG\s*=\s*"([^"]+)"', handle.read(), re.M)
        if match:
            return match.group(1)
    except OSError:
        pass
    return DSH_PKG_FALLBACK


def api_key():
    with open(CREDENTIALS, encoding="utf-8") as handle:
        match = re.search(r"^\s*DEEPSEEK_API_KEY:\s*['\"]?([^'\"\s]+)", handle.read(), re.M)
    return match.group(1) if match else None


def occt_python(argument=None):
    """The interpreter of the OCCT environment outside the product tree (geom-verify/geom-ref-build)."""
    value = argument or os.environ.get("KOMPAS_MCP_OCCT_PYTHON")
    if not value:
        return None
    return value if os.path.isfile(value) else None


def task_dir(task_id):
    return os.path.join(TASKS, task_id)


def resolve(task_id, relative, tasks_root=None):
    """Absolute path of a task-relative file; `tasks_root` lets a caller judge a fixture tree."""
    return os.path.abspath(os.path.join(tasks_root or TASKS, task_id, relative))


def reference_script(task_id, task):
    """The script the task declares for a reference run, as a repository-relative path, or None.

    INVARIANT: the task owns the scenario (`task.json` `reference_script`); the instrument never picks
    one and never edits it. A task without the field, or with a script outside the repository, cannot
    have a reference run - the site links the script inside the repository.
    History: docs/decisions/bench.md#reference-run
    """
    relative = task.get("reference_script")
    if not isinstance(relative, str) or not relative.strip():
        return None
    path = resolve(task_id, relative)
    if not os.path.isfile(path):
        return None
    inside = os.path.relpath(path, ROOT)
    if inside.split(os.sep)[0] == "..":
        return None
    return inside.replace(os.sep, "/")


def load_task(task_id):
    path = os.path.join(task_dir(task_id), "task.json")
    if not os.path.isfile(path):
        raise SystemExit("bench: no task %s (%s)" % (task_id, path))
    with open(path, encoding="utf-8-sig") as handle:
        task = json.load(handle)
    problems = task_problems(task_id, task)
    if problems:
        raise SystemExit("bench: task %s is invalid: %s" % (task_id, "; ".join(problems)))
    return task


def publish_problems(task):
    """Every problem of a task's publication fields, without touching the filesystem.

    INVARIANT: a published task names its direction, its level and its version, and only an advanced
    or expert part is published. The site groups and filters by these fields; `--complex-only` is why
    a `basic` plate must not reach a page. They are checked here once, for the runner and the site.
    History: docs/decisions/bench.md#methodology-v1
    """
    problems = []
    publish = task.get("publish")
    if not isinstance(publish, dict):
        return ["publish must be an object with source and license"]
    for key in ("source", "license"):
        if not str(publish.get(key) or "").strip():
            problems.append("publish.%s is empty" % key)
    if "order" in publish and not isinstance(publish["order"], int):
        problems.append("publish.order must be an integer")
    if task.get("direction") not in DIRECTIONS:
        problems.append("a published task needs direction, one of %s" % ", ".join(DIRECTIONS))
    if task.get("level") not in LEVELS:
        problems.append("a published task needs level, one of %s" % ", ".join(LEVELS))
    elif LEVELS.index(task["level"]) < LEVELS.index("advanced"):
        problems.append("a published task must be advanced or expert, not %r" % task["level"])
    if not isinstance(task.get("task_version"), int):
        problems.append("a published task needs an integer task_version")
    return problems


def pending_reason(task):
    """Why a task cannot be prepared, run or published yet, or None when it is complete.

    INVARIANT: a task whose reference or judge is a `pending` stub has a valid schema but is not a run;
    every caller refuses it with the task's own reason instead of inventing a reference or a tolerance.
    History: docs/decisions/bench.md#tsilindr
    """
    for key in ("reference", "verify"):
        block = task.get(key) or {}
        if isinstance(block, dict) and block.get("kind") == "pending":
            why = str(block.get("why") or "").strip()
            return why or "%s is pending" % key
    return None


def task_problems(task_id, task, tasks_root=None):
    """Every structural problem of one task, so `--self-test` reports all of them at once."""
    problems = []
    for key in ("id", "kind", "title", "prompt", "inputs", "reference", "verify", "export", "limits"):
        if key not in task:
            problems.append("missing %s" % key)
    if problems:
        return problems
    if task["id"] != task_id:
        problems.append("id %r does not match its directory" % task["id"])
    if task["kind"] not in ("3d", "2d", "loop"):
        problems.append("unknown kind %r" % task["kind"])
    prompt = resolve(task_id, task["prompt"], tasks_root)
    if not os.path.isfile(prompt):
        problems.append("no prompt file %s" % task["prompt"])
    generated = (task.get("drawing") or {}).get("png")
    # MEASURED: a model the preparation IMPORTS cannot be a file in `bench/tasks/`: it is written under the
    # bench base, outside the repository, and copied into the run. `prepared` names such inputs.
    prepared = set(task.get("prepared") or [])
    for item in prepared:
        if item not in task["inputs"]:
            problems.append("prepared input %s is not listed in inputs" % item)
    for item in task["inputs"]:
        if item == generated or item in prepared:
            continue
        if not os.path.isfile(resolve(task_id, item, tasks_root)):
            problems.append("no input %s" % item)
    publish = task.get("publish")
    if publish is not None:
        problems.extend(publish_problems(task))
    if task["kind"] == "loop":
        drawing = task.get("drawing") or {}
        for key in ("plate", "pockets", "png"):
            if key not in drawing:
                problems.append("loop task needs drawing.%s" % key)
        if len(drawing.get("plate") or []) != 3:
            problems.append("drawing.plate must be [x, y, z]")
        for pocket in drawing.get("pockets") or []:
            if len(pocket) != 4:
                problems.append("every drawing.pockets item must be [x, y, width, height]")
        if generated and generated not in task["inputs"]:
            problems.append("drawing.png must be one of the inputs")
    reference = task["reference"]
    if reference.get("kind") == "pending":
        pass
    elif reference.get("kind") == "step":
        if not os.path.isfile(resolve(task_id, reference.get("path", ""), tasks_root)):
            problems.append("no reference STEP %s" % reference.get("path"))
    elif reference.get("kind") == "geom_family":
        if not reference.get("family") or not reference.get("part"):
            problems.append("geom_family needs family and part")
    else:
        problems.append("unknown reference kind %r" % reference.get("kind"))
    verify = task["verify"]
    if verify.get("kind") == "pending":
        pass
    elif verify.get("kind") == "geom":
        if not isinstance(verify.get("tol_mm"), (int, float)) or verify["tol_mm"] <= 0:
            problems.append("geom verify needs a positive tol_mm")
        if verify.get("align", "none") not in ("none", "bbox", "principal"):
            problems.append("unknown align %r" % verify.get("align"))
    elif verify.get("kind") == "drawing":
        for key in ("sheet", "orientation", "scale", "views", "dimensions", "title",
                    "technical_demand"):
            if key not in verify:
                problems.append("drawing verify needs %s" % key)
        if not isinstance(verify.get("scale"), (int, float)) or verify.get("scale") <= 0:
            problems.append("drawing verify needs a positive scale")
        if not isinstance(verify.get("dimensions"), list) or not verify["dimensions"]:
            problems.append("drawing verify needs a non-empty dimensions list")
        for key in ("base", "sections"):
            if not isinstance((verify.get("views") or {}).get(key), int):
                problems.append("drawing verify needs views.%s" % key)
        for key in ("name", "material"):
            if not (verify.get("title") or {}).get(key):
                problems.append("drawing verify needs title.%s" % key)
        if not isinstance(verify.get("technical_demand"), list):
            problems.append("drawing verify needs a technical_demand list")
    elif verify.get("kind") == "drawing_score":
        for key in ("score_version", "sheet", "orientation", "scale", "views", "dimensions",
                    "title", "technical_demand"):
            if key not in verify:
                problems.append("drawing score needs %s" % key)
        # INVARIANT: a score is checked against the version the suite declares BEFORE the run, so a
        # task cannot quietly be judged by another method. History: bench.md#drawing-score-v1
        if verify.get("score_version") != drawing_score_version():
            problems.append("score_version %r is not the declared %r"
                            % (verify.get("score_version"), drawing_score_version()))
        if not isinstance(verify.get("scale"), (int, float)) or verify.get("scale") <= 0:
            problems.append("drawing score needs a positive scale")
        if not isinstance(verify.get("dimensions"), list) or not verify["dimensions"]:
            problems.append("drawing score needs a non-empty dimensions list")
        if not isinstance((verify.get("views") or {}).get("base"), int):
            problems.append("drawing score needs views.base")
        if not str((verify.get("views") or {}).get("base_projection") or "").strip():
            problems.append("drawing score needs views.base_projection")
        sections = (verify.get("views") or {}).get("sections")
        if not isinstance(sections, list) or not sections:
            problems.append("drawing score needs a non-empty views.sections list")
        else:
            for item in sections:
                if not str((item or {}).get("letter") or "").strip():
                    problems.append("every declared section needs a letter")
                if not isinstance((item or {}).get("angle_deg"), (int, float)):
                    problems.append("every declared section needs an angle_deg")
        for key in ("name", "material"):
            if not (verify.get("title") or {}).get(key):
                problems.append("drawing score needs title.%s" % key)
        if not isinstance(verify.get("technical_demand"), list):
            problems.append("drawing score needs a technical_demand list")
        if not isinstance(verify.get("critical"), list) or not verify["critical"]:
            problems.append("drawing score needs the list of critical errors")
    else:
        problems.append("unknown verify kind %r" % verify.get("kind"))
    # INVARIANT: the reference sheet of a self-made drawing is the judge's and the site's file, not the
    # agent's input: it is declared separately and never listed among `inputs`.
    if task.get("reference_sheet"):
        if not os.path.isfile(resolve(task_id, task["reference_sheet"], tasks_root)):
            problems.append("no reference sheet %s" % task["reference_sheet"])
        if task["reference_sheet"] in task["inputs"]:
            problems.append("the reference sheet must not be an input of the agent")
    # INVARIANT: a `3d_to_drawing` task gives the model and nothing else, so a picture or a PDF among
    # its inputs is a schema error, not a preference. History: bench.md#methodology-v1
    if task.get("direction") == "3d_to_drawing":
        extra = [item for item in task["inputs"]
                 if item not in prepared
                 or os.path.splitext(item)[1].lower() in (".png", ".jpg", ".jpeg", ".pdf")]
        if extra:
            problems.append("a 3d_to_drawing task gives the model only: %s" % ", ".join(extra))
    limits = task["limits"]
    for key in ("max_calls", "max_seconds"):
        if not isinstance(limits.get(key), int) or limits[key] <= 0:
            problems.append("limits.%s must be a positive integer" % key)
    # INVARIANT: the dollar cap of a paid run is checked here, not at the first request: a task that
    # declares an unusable cap must fail its schema, not the budget.
    if "max_usd" in limits and (not isinstance(limits["max_usd"], (int, float))
                                or limits["max_usd"] <= 0):
        problems.append("limits.max_usd must be a positive number")
    export = task["export"]
    if os.path.isabs(export) or ".." in export.replace("\\", "/").split("/"):
        problems.append("export must be a relative path inside the run directory")
    script = task.get("reference_script")
    # INVARIANT: the field is optional; when a task declares it, the mode must be able to name and run
    # the file, so a non-string is a schema problem. A missing file is refused by the mode itself,
    # because refusing the whole task would take its agent runs and its page down with it.
    if script is not None and (not isinstance(script, str) or not script.strip()):
        problems.append("reference_script must be a relative path")
    return problems


def task_ids():
    if not os.path.isdir(TASKS):
        return []
    return sorted(name for name in os.listdir(TASKS)
                  if os.path.isfile(os.path.join(TASKS, name, "task.json")))


def render_pdf(pdf_path, png_path, width=3000):
    """Rasterize page 1 of a PDF with the Windows PDF API; no third-party package, no license.

    MEASURED: the model route accepts images, but the harness has no PDF reader tool, so a PDF drawing
    reaches a text-only reading only as a raster. `read_image` then commits the PNG as an image block.
    """
    script = (
        "Add-Type -AssemblyName System.Runtime.WindowsRuntime\n"
        "$null = [Windows.Data.Pdf.PdfDocument,Windows.Data.Pdf,ContentType=WindowsRuntime]\n"
        "$null = [Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]\n"
        "$m = [System.WindowsRuntimeSystemExtensions].GetMethods()\n"
        "$op = ($m | ? { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and "
        "$_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]\n"
        "$act = ($m | ? { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and "
        "$_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' })[0]\n"
        "function Await($o, $t) { $x = $op.MakeGenericMethod($t).Invoke($null, @($o)); "
        "$x.Wait(-1) | Out-Null; $x.Result }\n"
        "$f = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync('%s')) "
        "([Windows.Storage.StorageFile])\n"
        "$d = Await ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($f)) "
        "([Windows.Data.Pdf.PdfDocument])\n"
        "$p = $d.GetPage(0)\n"
        "$s = [Windows.Storage.Streams.InMemoryRandomAccessStream]::new()\n"
        "$o = [Windows.Data.Pdf.PdfPageRenderOptions]::new()\n"
        "$o.DestinationWidth = [uint32]%d\n"
        "$t = $act.Invoke($null, @($p.RenderToStreamAsync($s, $o))); $t.Wait(-1) | Out-Null\n"
        "$n = [uint32]$s.Size\n"
        "$r = [Windows.Storage.Streams.DataReader]::new($s.GetInputStreamAt(0))\n"
        "$l = Await ($r.LoadAsync($n)) ([uint32])\n"
        "$b = New-Object byte[] $l; $r.ReadBytes($b)\n"
        "[IO.File]::WriteAllBytes('%s', $b)\n"
        "Write-Output ('%d ' + $b.Length)\n"
    ) % (pdf_path.replace("'", "''"), width, png_path.replace("'", "''"), 0)
    code, out, err = run(["powershell", "-NoProfile", "-Command", script])
    if code != 0 or not os.path.isfile(png_path) or os.path.getsize(png_path) == 0:
        raise SystemExit("bench: PDF raster failed: %s" % (err.strip() or out.strip())[-400:])


def reexport_step_mm(source, target, occt):
    """Write the STEP again through OCCT so that its numbers and its declared unit both say mm.

    MEASURED: `korpus_meh.step` carries inch numbers (a 2.0 radius) and declares INCH; OCCT's reader
    converts it to 101.6 mm, while `geom-verify.py` applies the declared unit a second time. A copy
    written by the OCCT writer has millimetre numbers with an SI millimetre unit, so one reading is
    enough. The geometry is the same shape; the faces, volume and bounding box are recorded in the
    result of `--prepare`.
    """
    os.makedirs(os.path.dirname(target), exist_ok=True)
    script = (
        "from OCP.STEPControl import STEPControl_Reader, STEPControl_Writer, STEPControl_AsIs\n"
        "r = STEPControl_Reader()\n"
        "assert r.ReadFile(r'%s')\n"
        "r.TransferRoots()\n"
        "s = r.OneShape()\n"
        "w = STEPControl_Writer()\n"
        "w.Transfer(s, STEPControl_AsIs)\n"
        "assert w.Write(r'%s') == 1\n"
    ) % (source, target)
    code, out, err = run([occt, "-I", "-c", script])
    if code != 0 or not os.path.isfile(target):
        raise SystemExit("bench: reference re-export failed: %s" % (err or out)[-400:])
    return target


def reference_path(task_id, task, base, occt):
    """The STEP a run is judged against: the declared file, or its millimetre re-export."""
    reference = task["reference"]
    source = resolve(task_id, reference["path"])
    # INVARIANT: a task may forbid the rewrite when its STEP already declares millimetres. MEASURED:
    # a rewritten copy of the same solid makes the coincidence booleans of the pair fail (union gave
    # a negative volume), so the copy would leave the judge with no difference at all.
    if reference.get("units") != "mm" or reference.get("reexport") is False:
        return source
    target = os.path.join(base, "refs", task_id, os.path.basename(source))
    if os.path.isfile(target):
        return target
    if not occt:
        raise SystemExit("bench: --occt-python is required to re-export the reference of %s"
                         % task_id)
    return reexport_step_mm(source, target, occt)


def build_reference_family(task, occt):
    """Build the CadQuery family of a loop task once, under the bench base directory."""
    reference = task["reference"]
    out = os.path.join(BASE_ACTIVE, "refs")
    part = os.path.join(out, reference["family"], reference["part"] + ".step")
    if os.path.isfile(part):
        return part
    code, stdout, stderr = run([occt, "-I", os.path.join(ROOT, "scripts", "geom-ref-build.py"),
                                "--only", reference["family"], "--out", out], cwd=ROOT)
    if code != 0 or not os.path.isfile(part):
        raise SystemExit("bench: reference family did not build: %s" % (stdout + stderr)[-500:])
    return part


def loop_dimensions(task, anchor, side_anchor):
    """The dimensions a loop task's drawing must carry, in model millimetres.

    INVARIANT: the drawing says every number the part needs, and nothing else: overall size, the
    thickness, every pocket's size and its offset from the plate's corner. A reader who cannot rebuild
    the part from these numbers would make the task a guess, not a measurement.
    """
    plate = task["drawing"]["plate"]
    # MEASURED: `kompas_add_dimension` takes points in the VIEW's own coordinates, not on the sheet:
    # passing gabarit corners put every dimension outside the frame. The view origin is the model
    # origin, so the drawing's numbers start at zero.
    ax = ay = bx = by = 0.0
    rows = [
        {"view": 1, "p1": [ax, ay + plate[1]], "p2": [ax + plate[0], ay + plate[1]],
         "pos": [ax + plate[0] / 2, ay + plate[1] + 14], "value": plate[0]},
        {"view": 1, "p1": [ax, ay], "p2": [ax, ay + plate[1]],
         "pos": [ax - 10, ay + plate[1] / 2], "value": plate[1]},
        {"view": 2, "p1": [bx, by], "p2": [bx, by + plate[2]],
         "pos": [bx - 10, by + plate[2] / 2], "value": plate[2]},
    ]
    for pocket in task["drawing"]["pockets"]:
        px, py, width, height = pocket
        rows += [
            {"view": 1, "p1": [ax + px, ay + py + height], "p2": [ax + px + width, ay + py + height],
             "pos": [ax + px + width / 2, ay + py + height + 8], "value": width},
            {"view": 1, "p1": [ax + px, ay + py], "p2": [ax + px, ay + py + height],
             "pos": [ax + px + width + 8, ay + py + height / 2], "value": height},
            {"view": 1, "p1": [ax, ay], "p2": [ax + px, ay],
             "pos": [ax + px / 2, ay - 10], "value": px},
            {"view": 1, "p1": [ax, ay], "p2": [ax, ay + py],
             "pos": [ax - 20, ay + py / 2], "value": py},
        ]
    return rows


def prepare_loop_drawing(task_id, task, base, occt, host, profile):
    """Build the task's drawing with OUR tools: import the reference, project it, dimension it.

    The agent gets only the raster; the model and the STEP stay outside its run directory. The
    dimensions are lines attached to VIEW POINTS, not to model topology: the drawing is a picture of
    the part for a reader, and `kompas_add_dimension` documents exactly that.
    """
    reference = build_reference_family(task, occt)
    work = os.path.join(base, "prep", task_id)
    os.makedirs(os.path.join(work, "out"), exist_ok=True)
    model = os.path.join(work, os.path.basename(reference))
    shutil.copy2(reference, model)
    config = os.path.join(work, "kompas-mcp.json")
    write_config(work, config)
    client = smoke_client(host, config)
    facts = {}
    try:
        def call(tool, payload, timeout=600):
            body = dict(payload)
            if client.declares_operation_id(tool):
                body.setdefault("operation_id", str(uuid.uuid4()))
            _error, envelope, _raw = client.tool(tool, body, timeout=timeout)
            return envelope or {}

        def must(step, envelope):
            failure = (envelope.get("error") or {})
            if failure.get("code"):
                raise SystemExit("bench: prep %s refused at %s: %s"
                                 % (task_id, step, failure.get("code")))
            return envelope.get("result") or {}

        def revision(document):
            envelope = call("kompas_get_context", {"document_id": document, "detail": "minimal"})
            return (envelope.get("result") or {}).get("revision") or 1

        call("kompas_acquire_session", {})
        application = must("connect", call("kompas_connect", {"mode": "launch",
                                                              "make_visible": False}))
        app = application.get("application_id")
        imported = must("import", call("kompas_import_step", {
            "application_id": app, "input_path": model, "desired_kind": "part",
            "target_path": os.path.join(work, task_id + ".m3d")}))
        built = imported.get("created_document_ids") or []
        if not built:
            raise SystemExit("bench: prep %s imported no document" % task_id)
        drawing = must("create_drawing", call("kompas_create_document", {"application_id": app,
                                                                        "kind": "drawing"}))
        document = drawing.get("id")
        sheet = must("sheet_format", call("kompas_set_sheet_format", {
            "document_id": document, "expected_revision": revision(document),
            "sheet_format": task["drawing"].get("sheet", "a3"), "sheet_orientation": "landscape",
            "sheet_multiplicity": 1}))
        facts["sheet"] = sheet.get("after")
        views = must("create_views", call("kompas_create_drawing_views", {
            "document_id": document, "expected_revision": revision(document),
            "source_path": os.path.join(work, task_id + ".m3d"),
            "projections": ["top", "front"], "x": 110, "y": 170, "scale": 1,
            "dx": 30, "dy": 60}))
        facts["views"] = [{"number": view.get("number"), "name": view.get("name"),
                           "gabarit_min": view.get("gabarit_min"),
                           "gabarit_max": view.get("gabarit_max")}
                          for view in views.get("views") or []]
        created = [view for view in views.get("views") or []
                   if view.get("source_path") and view.get("gabarit_min")]
        created.sort(key=lambda view: -view["gabarit_min"][1])
        if len(created) < 2:
            raise SystemExit("bench: prep %s created views without a readable gabarit" % task_id)
        plan, side = created[0], created[1]
        dimensions = loop_dimensions(task, plan["gabarit_min"], side["gabarit_min"])
        placed = []
        for row in dimensions:
            view = plan if row["view"] == 1 else side
            result = must("dimension", call("kompas_add_dimension", {
                "document_id": document, "expected_revision": revision(document),
                "view_ref": view["view_ref"], "dimension_type": "linear",
                "point1": row["p1"] + [0.0], "point2": row["p2"] + [0.0],
                "position": row["pos"] + [0.0], "value_mm": row["value"]}))
            placed.append({"view": row["view"], "value": row["value"],
                           "read_back": (result.get("dimension") or {}).get("value_mm")})
        facts["dimensions"] = placed
        must("title_block", call("kompas_set_title_block", {
            "document_id": document, "expected_revision": revision(document),
            "cells": {"1": task.get("drawing", {}).get("name", task_id), "2": task_id}}))
        must("technical_demand", call("kompas_set_technical_demand", {
            "document_id": document, "expected_revision": revision(document),
            "text": task["drawing"].get("note", "Отверстия сквозные.")}))
        png = os.path.join(task_dir(task_id), "inputs", "drawing.png")
        staged = os.path.join(work, "drawing.png")
        must("png", call("kompas_export_image", {
            "document_id": document, "expected_revision": revision(document),
            "format": "png", "long_side_px": 1600, "save_path": staged,
            "return_image_content": False}))
        os.makedirs(os.path.dirname(png), exist_ok=True)
        shutil.copy2(staged, png)
        facts["png"] = {"path": png, "bytes": os.path.getsize(png)}
        must("save", call("kompas_save_document", {
            "document_id": document, "expected_revision": revision(document),
            "target_path": os.path.join(work, task_id + ".cdw")}))
        call("kompas_release_session", {})
    finally:
        client.close()
    with open(os.path.join(work, "facts.json"), "w", encoding="utf-8", newline="\n") as handle:
        json.dump(facts, handle, ensure_ascii=False, indent=2)
        handle.write("\n")
    return facts


def prepare_imported_model(task_id, task, base, occt, host, item):
    """Import the STEP reference into a `.m3d` the agent gets as its model: the import is NOT the task.

    The reference is the millimetre re-export (see `reference_path`), so the imported body carries the
    same numbers the sheet states. DOC: `kompas_import_step` is the documented import route.
    """
    reference = reference_path(task_id, task, base, occt)
    work = os.path.join(base, "prep", task_id)
    os.makedirs(work, exist_ok=True)
    model = os.path.join(work, os.path.basename(reference))
    shutil.copy2(reference, model)
    config = os.path.join(work, "kompas-mcp.json")
    write_config(work, config)
    client = smoke_client(host, config)
    facts = {}
    try:
        mcp_call(client, "kompas_acquire_session", {})
        application = mcp_must("connect", mcp_call(client, "kompas_connect", {
            "mode": "launch", "make_visible": False}))
        app = application.get("application_id")
        imported = mcp_must("import", mcp_call(client, "kompas_import_step", {
            "application_id": app, "input_path": model, "desired_kind": "part",
            "target_path": prepared_path(base, task_id, item)}))
        facts["imported"] = imported.get("created_document_ids") or []
        if not facts["imported"]:
            raise SystemExit("bench: prep %s imported no document" % task_id)
        for document in facts["imported"]:
            mcp_call(client, "kompas_close_document", {"document_id": document,
                                                       "dirty_policy": "discard"})
        mcp_call(client, "kompas_release_session", {})
    finally:
        client.close()
    facts["model"] = prepared_path(base, task_id, item)
    facts["model_bytes"] = os.path.getsize(facts["model"])
    return facts


def prepare(task_id, base, occt):
    global BASE_ACTIVE
    BASE_ACTIVE = base
    task = load_task(task_id)
    pending = pending_reason(task)
    if pending:
        raise SystemExit("bench: task %s is pending: %s" % (task_id, pending))
    os.makedirs(base, exist_ok=True)
    done = []
    for item in task["inputs"]:
        if item.lower().endswith(".png"):
            pdf = [other for other in task["inputs"] if other.lower().endswith(".pdf")]
            if pdf and not os.path.isfile(resolve(task_id, item)):
                render_pdf(resolve(task_id, pdf[0]), resolve(task_id, item))
                done.append("%s rendered (%d bytes)" % (item, os.path.getsize(resolve(task_id, item))))
    if task["kind"] == "2d":
        stamp = build_stamp()
        state = git_state()
        if not stamp or stamp.split("+", 1)[1] != state["commit"]:
            raise SystemExit("bench: --prepare of a 2d task needs the Release build of HEAD")
        facts = prepare_imported_model(task_id, task, base, occt, ensure_host(base, stamp),
                                       (task.get("prepared") or [""])[0])
        done.append("imported model %s (%d bytes)"
                    % (os.path.relpath(facts["model"], base), facts["model_bytes"]))
    elif task["reference"].get("kind") == "geom_family":
        if not occt:
            raise SystemExit("bench: --occt-python (or KOMPAS_MCP_OCCT_PYTHON) is required for "
                             "the reference family of %s" % task_id)
        part = build_reference_family(task, occt)
        done.append("reference %s (%d bytes)" % (os.path.relpath(part, base), os.path.getsize(part)))
        if task["kind"] == "loop":
            stamp = build_stamp()
            state = git_state()
            if not stamp or stamp.split("+", 1)[1] != state["commit"]:
                raise SystemExit("bench: --prepare of a loop task needs the Release build of HEAD")
            facts = prepare_loop_drawing(task_id, task, base, occt, ensure_host(base, stamp),
                                         ensure_profile())
            done.append("drawing %s (views %d, dimensions %d)"
                        % (task["drawing"].get("sheet", "a3"), len(facts["views"]),
                           len(facts["dimensions"])))
    elif task["reference"].get("units") == "mm":
        part = reference_path(task_id, task, base, occt)
        done.append("reference %s (%d bytes)" % (os.path.relpath(part, base), os.path.getsize(part)))
    if not done:
        done.append("nothing to prepare: every input and reference is present")
    for line in done:
        say("PREPARE " + line)
    return 0


def ensure_host(base, stamp):
    """Copy the Release build outside the repository once per build stamp; return its directory."""
    target = os.path.join(base, "host", stamp)
    exe = os.path.join(target, "KompasMcp.Host.exe")
    if os.path.isfile(exe):
        return target
    if not os.path.isdir(BUILD):
        raise SystemExit("bench: no Release build at %s" % BUILD)
    if os.path.isdir(target):
        shutil.rmtree(target)
    shutil.copytree(BUILD, target)
    if not os.path.isfile(exe):
        raise SystemExit("bench: copied build has no Host: %s" % target)
    return target


def ensure_profile():
    """Create the benchmark profile once; it differs from headless only in the MCP servers it mounts."""
    home = os.environ.get("DSH_HOME") or os.path.expanduser(os.path.join("~", ".dsh"))
    profile = os.path.join(home, "profiles", PROFILE)
    if os.path.isfile(os.path.join(profile, "package.json")):
        return profile
    if not os.path.isfile(NPX):
        raise SystemExit("bench: no npx at %s" % NPX)
    code, out, err = run([NPX, "-y", dsh_pkg(), PROFILE, "--from-default-profile", "headless",
                          "--help"], cwd=ROOT)
    if code != 0 or not os.path.isfile(os.path.join(profile, "package.json")):
        raise SystemExit("bench: profile %s was not created: %s" % (PROFILE, (out + err)[-400:]))
    return profile


def write_profile_patch(profile, host_exe, config_path, run_dir):
    """Mount exactly one MCP server, the copied build, with its temporary directory in the run.

    INVARIANT: TMP/TEMP go to the product process only. MEASURED: a `TMP`/`TEMP` of the run directory
    in the AGENT's environment makes the harness sandbox fail its ACL temp-root setup, and then the
    agent's own shell does not start at all; the product still needs a temporary directory inside the
    writable root for its exports.
    """
    temp = os.path.join(run_dir, "tmp")
    os.makedirs(temp, exist_ok=True)
    patch = (
        "# Written by scripts/bench-run.py before every run: one MCP server, the copied build.\n"
        "- insert:\n"
        "    - id: mcp-kompas\n"
        '      name: "@deepseek-ai/dsh-mcp-client"\n'
        "      config:\n"
        "        serverName: kompas\n"
        "        transport: stdio\n"
        "        command: '%s'\n"
        "        args: ['--config', '%s']\n"
        "        env:\n"
        "          TMP: '%s'\n"
        "          TEMP: '%s'\n"
    ) % (host_exe.replace("'", "''"), config_path.replace("'", "''"),
         temp.replace("'", "''"), temp.replace("'", "''"))
    with open(os.path.join(profile, "cordis.patch.yml"), "w", encoding="utf-8", newline="\n") as handle:
        handle.write(patch)


def write_config(run_dir, config_path, journal_root=None):
    """The Host config of one run: the run directory is the only place it may read and write.

    `journal_root` moves the Host's OWN logs elsewhere when the run directory is evidence the judge only
    reads (a rejudge): the allowed roots stay the run directory, the scratch files do not land in it.
    """
    journal_root = journal_root or run_dir
    config = {
        "read_only_roots": [],
        "writable_roots": [run_dir],
        "export_roots": [run_dir],
        "allow_unc_paths": False,
        "worker_log_path": os.path.join(journal_root, "journal", "worker.jsonl"),
        "log_path": os.path.join(journal_root, "journal", "host.jsonl"),
        "journal_path": os.path.join(journal_root, "journal", "operations.jsonl"),
        "queue_capacity": 64,
        "sync_budget_ms": 40000,
        "operation_budget_ms": 240000,
        "control_copy_directory": run_dir,
        "update_check": False,
    }
    os.makedirs(os.path.join(journal_root, "journal"), exist_ok=True)
    with open(config_path, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(config, handle, ensure_ascii=False, indent=2)
        handle.write("\n")


def smoke_client(host, config):
    """The MCP client of the acceptance instrument, so preparation and the 2D reader talk the same way."""
    import importlib.util
    spec = importlib.util.spec_from_file_location("mcp_smoke",
                                                  os.path.join(ROOT, "scripts", "mcp-smoke.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.Client(os.path.join(host, "KompasMcp.Host.exe"), config)


def mcp_call(client, tool, payload, timeout=600):
    body = dict(payload)
    if client.declares_operation_id(tool):
        body.setdefault("operation_id", str(uuid.uuid4()))
    _error, envelope, _raw = client.tool(tool, body, timeout=timeout)
    return envelope or {}


def mcp_must(step, envelope):
    failure = (envelope.get("error") or {})
    if failure.get("code"):
        raise SystemExit("bench: %s refused: %s" % (step, failure.get("code")))
    return envelope.get("result") or {}


def prepared_path(base, task_id, item):
    """Where the preparation writes an imported input: under the bench base, never in the repository."""
    return os.path.join(base, "prep", task_id, os.path.basename(item))


def fresh_kompas():
    """Close every KOMPAS and every product process of THIS bench base: a run starts from a cold CAD.

    INVARIANT: a Host that serves a chat session is not touched. The installed Host in
    `%LOCALAPPDATA%\\KompasMCP` belongs to the session that starts the run; killing it would take the
    CAD away from that session and the harness would restart it in the middle of the run.
    MEASURED: a leftover bench Host holds its own CAD session, and the next run would inherit it.
    """
    run(["taskkill", "/F", "/T", "/IM", "KOMPAS.exe"])
    pattern = os.path.join(BASE_ACTIVE, "*").replace("\\", "\\\\").replace("'", "''")
    command = ("Get-CimInstance Win32_Process -Filter \"Name='KompasMcp.Host.exe' or "
               "Name='KompasMcp.Worker.exe'\" | Where-Object { $_.ExecutablePath -like '%s' } | "
               "ForEach-Object { Stop-Process -Id $_.ProcessId -Force }" % pattern)
    deadline = time.time() + 30
    while time.time() < deadline:
        run(["powershell", "-NoProfile", "-Command", command])
        code, out, _ = run(["powershell", "-NoProfile", "-Command",
                            "(Get-Process KOMPAS -ErrorAction SilentlyContinue | Measure-Object)."
                            "Count; (Get-CimInstance Win32_Process -Filter \"Name='KompasMcp.Host.exe' "
                            "or Name='KompasMcp.Worker.exe'\" | Where-Object { $_.ExecutablePath -like "
                            "'%s' } | Measure-Object).Count" % pattern])
        if code == 0 and [line.strip() for line in out.split()] == ["0", "0"]:
            return True
        time.sleep(1)
    return False


def prompt_text(task_id, task):
    """The task text plus the run's file layout: inputs by name, the export path. No solution hints."""
    with open(resolve(task_id, task["prompt"]), encoding="utf-8-sig") as handle:
        text = handle.read().strip()
    lines = ["", "Файлы этого прогона (рабочий каталог):"]
    for item in task["inputs"]:
        lines.append("- %s" % os.path.basename(item))
    lines.append("- выгрузка: %s" % task["export"].replace("\\", "/"))
    return text + "\n" + "\n".join(lines) + "\n"


def parse_journal(path):
    """Counts, tokens and the closing event of a `--json` run, from the events alone."""
    counts = {"mcp_calls": 0, "mcp_by_tool": {}, "tool_calls": 0, "refused": 0, "errors": 0,
              "texts": 0}
    tokens = {"input": 0, "output": 0, "cache_read": 0, "cache_write": 0, "total": 0}
    final = None
    session = None
    if not os.path.isfile(path):
        return {"counts": counts, "tokens": tokens, "final": None, "events": 0, "session": None}
    events = 0
    with open(path, encoding="utf-8", errors="replace") as handle:
        for line in handle:
            line = line.strip()
            if not line.startswith("{"):
                continue
            try:
                event = json.loads(line)
            except ValueError:
                continue
            events += 1
            kind = event.get("type")
            if kind == "tool_call":
                counts["tool_calls"] += 1
                name = str(event.get("tool") or "")
                if "kompas" in name.lower():
                    counts["mcp_calls"] += 1
                    counts["mcp_by_tool"][name] = counts["mcp_by_tool"].get(name, 0) + 1
            elif kind == "tool_result":
                status = str(event.get("status") or "")
                if status not in ("completed", "ok", "succeeded"):
                    counts["refused"] += 1
                body = str(event.get("result") or "")
                if '"isError":true' in body.replace(" ", ""):
                    counts["errors"] += 1
            elif kind == "status" and event.get("usage"):
                usage = event["usage"]
                tokens["input"] += int(usage.get("inputTokens") or 0)
                tokens["output"] += int(usage.get("outputTokens") or 0)
                tokens["cache_read"] += int(usage.get("cacheReadTokens") or 0)
                tokens["cache_write"] += int(usage.get("cacheWriteTokens") or 0)
            elif kind == "text":
                counts["texts"] += 1
            elif kind == "final":
                final = event
            elif kind == "session":
                session = event.get("sessionId")
    tokens["total"] = tokens["input"] + tokens["output"]
    return {"counts": counts, "tokens": tokens, "final": final, "events": events,
            "session": session}


def agent_identity(transcript):
    """Provider and model of a run, READ from the dsh session transcript.

    INVARIANT: the identity names the route that answered, not the profile default. dsh writes the
    resolved route into the session (`request/header` -> `header.config`, `request/context`); a session
    without either gives `unknown`, and the run records that as a finding instead of a guess.
    """
    identity = {"provider": None, "model": None}
    if transcript and os.path.isfile(transcript):
        with open(transcript, encoding="utf-8", errors="replace") as handle:
            for line in handle:
                line = line.strip()
                if not line.startswith("{"):
                    continue
                try:
                    event = json.loads(line)
                except ValueError:
                    continue
                kind = event.get("type")
                data = event.get("data") or {}
                if kind == "request/header":
                    config = ((data.get("header") or {}).get("config") or {})
                    identity["provider"] = identity["provider"] or config.get("provider")
                    identity["model"] = identity["model"] or config.get("model")
                elif kind == "request/context":
                    identity["provider"] = identity["provider"] or data.get("provider")
                    identity["model"] = identity["model"] or data.get("model")
                if identity["provider"] and identity["model"]:
                    break
    if not (identity["provider"] and identity["model"]):
        return {"provider": "unknown", "model": "unknown", "source": "unavailable"}
    return {"provider": str(identity["provider"]), "model": str(identity["model"]),
            "source": "dsh_session_transcript"}


def transcript_path(session_id):
    """The dsh session transcript of one run, or None.

    The `--json` stream carries the calls but not their times, and truncates a long answer; the
    session transcript carries the full argument, the full answer and the moment of each. The file is
    zstd-compressed and is located by session id, so a profile change cannot point the audit at
    another run.
    """
    if not session_id:
        return None
    # MEASURED: the `--json` stream names the session `session-<uuid>`, while the session directory is
    # `session-<uuid>` too; a prefix left in place would ask for `session-session-<uuid>`.
    bare = session_id[len("session-"):] if session_id.startswith("session-") else session_id
    home = os.environ.get("DSH_HOME") or os.path.expanduser(os.path.join("~", ".dsh"))
    pattern = os.path.join(home, "sessions", "*", "session-" + bare, "session.v4.jsonl.zstd")
    found = sorted(glob.glob(pattern), key=os.path.getmtime)
    return found[-1] if found else None


def decompress_zstd(source, target):
    """Decompress a dsh session file with Node's own zstd support; no extra package."""
    node = shutil.which("node")
    if not node:
        return False
    script = ("const fs=require('fs'),z=require('zlib');"
              "fs.writeFileSync(process.argv[2],z.zstdDecompressSync(fs.readFileSync(process.argv[1])))")
    code, _, _ = run([node, "-e", script, source, target])
    return code == 0 and os.path.isfile(target)


def envelope_of(text):
    """The response envelope embedded in the client's text block, or None."""
    marker = text.find("\n{")
    if marker < 0:
        return None
    try:
        value = json.loads(text[marker + 1:])
    except ValueError:
        return None
    return value if isinstance(value, dict) else None


def write_calls_jsonl(transcript, target, secret=None):
    """One JSON line per MCP call: moment, duration, arguments, full answer, its size.

    The transcript is the source; the `--json` journal is not, because a long answer is truncated
    there and the call's time is absent. Returns (count, timed, redacted) or (0, False, False) when
    the transcript is unreadable - the caller then names the missing journal as a limitation.
    """
    if not transcript or not os.path.isfile(transcript):
        return 0, False, False
    calls, answers = {}, {}
    with open(transcript, encoding="utf-8", errors="replace") as handle:
        for line in handle:
            line = line.strip()
            if not line.startswith("{"):
                continue
            try:
                event = json.loads(line)
            except ValueError:
                continue
            kind = event.get("type")
            if kind == "tool/call":
                data = event.get("data") or {}
                calls[data.get("callId")] = {"time": event.get("time"), "name": data.get("name"),
                                             "arguments": data.get("arguments")}
            elif kind == "tool/result":
                data = event.get("data") or {}
                message = data.get("message") or {}
                answers[message.get("toolCallId")] = {
                    "time": event.get("time"), "is_error": message.get("isError"),
                    "text": "".join(part.get("text", "") for part in message.get("content") or [])}
    rows, redacted = [], False
    for call_id, call in calls.items():
        name = str(call.get("name") or "")
        if "kompas" not in name:
            continue
        answer = answers.get(call_id) or {}
        text = str(answer.get("text") or "")
        if secret and secret in text:
            text = text.replace(secret, "<redacted>")
            redacted = True
        try:
            arguments = json.loads(call.get("arguments") or "{}")
        except ValueError:
            arguments = {"_unparsed": call.get("arguments")}
        started = call.get("time")
        ended = answer.get("time")
        rows.append({
            "tool": name.split("__")[-1],
            "started_utc": iso_of_ms(started),
            "duration_ms": (ended - started) if isinstance(ended, int) and isinstance(started, int) else None,
            "arguments": arguments,
            "is_error": bool(answer.get("is_error")),
            "text": text,
            "text_chars": len(text),
            "structured": envelope_of(text),
        })
    rows.sort(key=lambda row: row["started_utc"] or "")
    for index, row in enumerate(rows, 1):
        row["seq"] = index
    os.makedirs(os.path.dirname(target), exist_ok=True)
    rules = neutral_rules(BASE_ACTIVE)
    with open(target, "w", encoding="utf-8", newline="\n") as handle:
        for row in rows:
            handle.write(de_personalize(json.dumps(row, ensure_ascii=False), rules) + "\n")
    timed = bool(rows) and all(row["duration_ms"] is not None for row in rows)
    return len(rows), timed, redacted


def iso_of_ms(value):
    if not isinstance(value, (int, float)):
        return None
    moment = datetime.datetime.fromtimestamp(value / 1000.0, datetime.timezone.utc)
    return moment.strftime("%Y-%m-%dT%H:%M:%S.%fZ")


def kill_tree(pid):
    run(["taskkill", "/F", "/T", "/PID", str(pid)])


def run_agent(task_id, task, run_dir, journal_path, profile):
    """Start dsh in the run directory; returns (code, timed_out, elapsed)."""
    key = api_key()
    if not key:
        raise SystemExit("bench: no DEEPSEEK_API_KEY in %s" % CREDENTIALS)
    env = dict(os.environ, DEEPSEEK_API_KEY=key, DSH_PERMISSION_MODE="workspace-write")
    argv = [NPX, "-y", dsh_pkg(), "--profile", profile, "--json", "-"]
    prompt = prompt_text(task_id, task)
    started = time.time()
    with open(journal_path, "wb") as out:
        child = subprocess.Popen(argv, stdin=subprocess.PIPE, stdout=out, stderr=subprocess.STDOUT,
                                 cwd=run_dir, env=env)
        try:
            child.stdin.write(prompt.encode("utf-8"))
            child.stdin.close()
        except OSError:
            pass
        timed_out = False
        try:
            child.wait(timeout=task["limits"]["max_seconds"])
        except subprocess.TimeoutExpired:
            timed_out = True
            kill_tree(child.pid)
            try:
                child.wait(timeout=120)
            except subprocess.TimeoutExpired:
                pass
    # The transcript is evidence the site publishes: it is neutralized HERE, before its hash is taken
    # and before anything copies it. History: docs/decisions/bench.md#site
    neutralize_file(journal_path, neutral_rules(BASE_ACTIVE))
    return child.returncode, timed_out, round(time.time() - started, 2)


def find_export(run_dir, relative):
    path = os.path.join(run_dir, relative.replace("/", os.sep))
    return path if os.path.isfile(path) else None


def step_reads(path, occt):
    """Whether the independent kernel can read a STEP at all: (ok, note).

    MEASURED: OCCT dies with an access violation on some STEP files a client exports, and the process
    exit code is the only evidence - the file itself then cannot be judged by the rows. A separate
    one-line read tells "the file is unreadable" from "the comparison crashed".
    """
    script = (
        "from OCP.STEPControl import STEPControl_Reader\n"
        "r = STEPControl_Reader()\n"
        "assert r.ReadFile(r'%s')\n"
        "r.TransferRoots()\n"
        "assert not r.OneShape().IsNull()\n"
        "print('read')\n"
    ) % path
    code, out, err = run([occt, "-I", "-c", script])
    return code == 0 and "read" in out, (err or out)[-200:]


def verify_geometry(model, reference, verify, occt, out=None):
    if not occt:
        return {"verdict": "inconclusive", "reason": "no_occt_python"}
    out = out or model + ".geom"
    argv = [occt, "-I", os.path.join(ROOT, "scripts", "geom-verify.py"),
            "--model", model, "--reference", reference, "--tol", str(verify["tol_mm"]),
            "--align", verify.get("align", "none"), "--out", out]
    if verify.get("samples"):
        argv += ["--samples", str(int(verify["samples"]))]
    code, stdout, stderr = run(argv, cwd=ROOT)
    report = os.path.join(out, "geom-verify.json")
    if not os.path.isfile(report):
        readable, note = step_reads(model, occt)
        if not readable:
            return {"verdict": "fail", "reason": "model_not_readable", "detail": note}
        readable, note = step_reads(reference, occt)
        if not readable:
            return {"verdict": "error", "reason": "reference_not_readable", "detail": note}
        return {"verdict": "error", "reason": "instrument_failed",
                "detail": (stdout + stderr)[-400:]}
    with open(report, encoding="utf-8") as handle:
        data = json.load(handle)
    data["exit_code"] = code
    return data


DIMENSION_TOL_MM = 0.05
# INVARIANT: the drawing score is a DECLARED method, not a number found in a run: its version lives in
# `bench/suite.json` and a task naming another version is refused before any CAD call.
# History: docs/decisions/bench.md#drawing-score-v1
SUITE_FILE = os.path.join(BENCH, "suite.json")
DRAWING_SCORE_CRITERIA = ("projections", "dimensions", "views_sections", "technical_demand", "layout")
DRAWING_SCORE_WEIGHTS = {"projections": 30.0, "dimensions": 30.0, "views_sections": 20.0,
                         "technical_demand": 10.0, "layout": 10.0}
DRAWING_SCORE_PASS = 80.0
# INVARIANT: a view's gabarit is the rectangle of the WHOLE view, dimension lines included
# (MEASURED), so the size check is CONTAINMENT of the model's projection, never equality.
VIEW_SIZE_TOL_MM = 1.0
# INVARIANT: the cutting plane is named by its trace in the base view's millimetres, whose origin is
# the model origin; the tolerance covers the drawing's own rounding, not a wrong plane.
SECTION_ANGLE_TOL_DEG = 2.0
SECTION_AXIS_TOL_MM = 1.0
# MEASURED: `IAssociationView.ProjectionName` is a localized caption («#Сверху»), not the type, so a
# declared projection is compared with its synonyms instead of with one spelling.
PROJECTION_ALIASES = {
    "сверху": {"сверху", "top"},
    "спереди": {"спереди", "front"},
    "сзади": {"сзади", "rear", "back"},
    "снизу": {"снизу", "bottom"},
    "слева": {"слева", "left"},
    "справа": {"справа", "right"},
}


def suite_config():
    """The declared benchmark method: `bench/suite.json`, read by the runner and by the site."""
    if not os.path.isfile(SUITE_FILE):
        raise SystemExit("bench: no suite config at %s" % SUITE_FILE)
    with open(SUITE_FILE, encoding="utf-8-sig") as handle:
        return json.load(handle)


def drawing_score_version():
    value = suite_config().get("drawing_score_version")
    if not isinstance(value, int) or value <= 0:
        raise SystemExit("bench: bench/suite.json needs an integer drawing_score_version")
    return value


def normalized_text(value):
    """One text for comparison: case and spacing folded, a decimal comma read as a dot.

    INVARIANT: `2,54` and `2.54` are the same number and a line's spacing is not a difference; the
    signs that carry meaning (`±`, `/`, `H14`) are kept, so a TT line is never "close enough".
    """
    text = str(value or "").lower().replace("ё", "е")
    text = re.sub(r"(\d)\s*,\s*(\d)", r"\1.\2", text)
    return re.sub(r"\s+", " ", text).strip()


def view_model_name(path):
    """The file name a view was built from, comparable across the two path separators."""
    return os.path.basename(str(path or "").replace("\\", "/")).lower()


def projection_plane(declared):
    """The two model axes a DECLARED projection shows; its caption, not a view's own name.

    INVARIANT: a view's own `ProjectionName` is the caption the client passed, not the type
    (MEASURED: a top projection built through the standard views comes back captioned «#СпередИ»),
    so the plane comes from the declaration of the task.
    """
    got = normalized_text(declared).lstrip("#")
    if got in ("сверху", "снизу", "top", "bottom"):
        return "xy"
    if got in ("слева", "справа", "left", "right"):
        return "yz"
    return "xz"


def projection_size(size, angle_deg=None, plane="xy"):
    """The model's extent in a view's plane: both sides where the box gives them, one otherwise.

    INVARIANT: the box of the SOLID BODIES is exact along its own axes, so an axis-aligned view gets
    both sides. LIMIT: the extent along a non-axis trace cannot be derived from that box, so a cut at
    30° is checked across its trace only - a guess would fail a correct drawing.
    """
    x, y, z = [float(value) for value in size]
    if angle_deg is None:
        return {"xy": [x, y], "xz": [x, z], "yz": [y, z]}[plane]
    if abs(angle_deg) < 1e-9:
        return [x, z]
    if abs(abs(angle_deg) - 90.0) < 1e-9:
        return [y, z]
    return [z]


def standard_projection_sizes(size):
    """The three extents a standard projection of the model can have, whatever its direction."""
    x, y, z = [float(value) for value in size]
    return [[x, y], [x, z], [y, z]]


def view_size_missing(gabarit, expected, scale):
    """Why a view's gabarit does not hold the model's extent; an empty list when it does."""
    if not gabarit or len(gabarit) != 4 or not scale:
        return ["габарит вида не прочитан"]
    drawn = sorted([abs(gabarit[2] - gabarit[0]) / float(scale),
                    abs(gabarit[3] - gabarit[1]) / float(scale)])
    want = sorted(float(value) for value in expected)
    if len(want) == 1:
        # One side only: it may lie along either side of the rectangle, so the larger one is checked.
        return ([] if drawn[1] + VIEW_SIZE_TOL_MM >= want[0]
                else ["габарит %.2f мм меньше %.2f мм" % (drawn[1], want[0])])
    return ["сторона %.2f мм меньше %.2f мм" % (drawn[index], want[index])
            for index in range(2) if drawn[index] + VIEW_SIZE_TOL_MM < want[index]]


def section_geometry(trace, angle_deg):
    """The angle of a cut line and its distance from the model axis, in the base view's millimetres.

    INVARIANT: `ICutLine.Points` is read in the base view's coordinates, and the view origin is the
    model origin (MEASURED), so the distance from `(0, 0)` is the distance from the part's axis.
    """
    length = math.hypot(trace[2] - trace[0], trace[3] - trace[1])
    if length <= 0:
        return None
    got = math.degrees(math.atan2(trace[3] - trace[1], trace[2] - trace[0])) % 180.0
    delta = abs(got - (float(angle_deg) % 180.0))
    distance = abs(trace[0] * (trace[3] - trace[1]) - trace[1] * (trace[2] - trace[0])) / length
    return {"angle_deg": round(got, 2), "angle_delta_deg": round(min(delta, 180.0 - delta), 2),
            "axis_distance_mm": round(distance, 3)}


def drawing_score_items(task, reading):
    """Score a self-made drawing by the five criteria of the declared method, each with its weight.

    INVARIANT: every point comes from the DOCUMENT read by the product; the reference numbers are the
    sheet's own list, so the drawing is judged against what the part is. A criterion scores its own
    weight only, a repeated number is counted once, and an extra view of the right model changes
    nothing. History: docs/decisions/bench.md#drawing-score-v1
    """
    verify = task["verify"]
    model = reading.get("model") or {}
    model_name = view_model_name(model.get("name"))
    box = model.get("size_mm")
    views = reading.get("views") or []
    sheet = reading.get("sheet") or {}
    sections = reading.get("sections") or []
    section_rows = {str(row.get("letter") or "").strip().upper(): row for row in sections}
    section_by_number = {row.get("number"): row for row in sections}
    part = [view for view in views if view.get("view_type") != "vt_System"]
    plain = [view for view in part if view.get("kind") not in ("cut", "section")]
    # INVARIANT: the task asks for CUTS; a section (сечение) is another image and does not count.
    cuts = [view for view in part if view.get("kind") == "cut"]
    assoc = [view for view in part if view_model_name(view.get("source_path")) == model_name]
    foreign = [view for view in part
               if view.get("source_path") and view_model_name(view.get("source_path")) != model_name]
    declared = verify["views"].get("sections") or []
    angles = {str(item["letter"]).upper(): float(item["angle_deg"]) for item in declared}
    checks = []

    def add(criterion, ident, points, possible, passed, expected=None, read=None, note=None):
        checks.append({"criterion": criterion, "id": ident, "points": round(points, 2),
                       "possible": float(possible), "passed": bool(passed),
                       "expected": expected, "read": read, "note": note})

    # 1. Geometry of the projections: the views ARE projections of the task's model.
    share = (len(assoc) / len(part)) if part else 0.0
    add("projections", "views_from_model", 20.0 * share, 20.0,
        bool(part) and len(assoc) == len(part),
        expected="каждый вид построен по модели задачи",
        read="%d из %d" % (len(assoc), len(part)))
    sized, sized_ok, size_notes = 0, 0, []
    for view in assoc:
        angle = None
        if view.get("kind") == "cut":
            row = section_by_number.get(view.get("number")) or {}
            angle = angles.get(str(row.get("letter") or "").strip().upper())
            if angle is None:
                continue
        if not box:
            size_notes.append("габарит модели не прочитан")
            break
        sized += 1
        gabarit = [*(view.get("gabarit_min") or []), *(view.get("gabarit_max") or [])]
        scale = view.get("scale") or verify["scale"]
        # INVARIANT: a plain view may be any standard projection, so it must hold ONE of the three
        # extents; a wrong scale or a foreign shape is smaller than all of them.
        candidates = ([projection_size(box, angle)] if angle is not None
                      else standard_projection_sizes(box))
        problems = ["ни одна стандартная проекция не помещается"]
        for expected_size in candidates:
            candidate = view_size_missing(gabarit, expected_size, scale)
            if not candidate:
                problems = []
                break
            problems = candidate
        if problems:
            size_notes.extend("%s: %s" % (view.get("name") or view.get("number"), text)
                              for text in problems)
        else:
            sized_ok += 1
    add("projections", "projection_size", 10.0 * (sized_ok / sized if sized else 0.0), 10.0,
        bool(sized) and sized_ok == sized,
        expected="габарит вида вмещает проекцию модели в масштабе листа, допуск %s мм"
                 % VIEW_SIZE_TOL_MM,
        read="%d из %d%s" % (sized_ok, sized, ("; " + "; ".join(size_notes[:6])) if size_notes else ""))

    # 2. Dimensions: the whole declared list, each number once.
    expected = [float(value) for value in verify["dimensions"]]
    numbers = []
    for row in reading.get("dimensions") or []:
        value = row.get("nominal_mm")
        if not isinstance(value, (int, float)):
            value = row.get("value_mm")
        if isinstance(value, (int, float)):
            numbers.append(float(value))
    matched = [value for value in expected
               if any(abs(value - number) <= DIMENSION_TOL_MM for number in numbers)]
    wrong = sorted({number for number in numbers
                    if not any(abs(number - value) <= DIMENSION_TOL_MM for value in expected)})
    add("dimensions", "dimensions_complete", 30.0 * len(matched) / len(expected), 30.0,
        len(matched) == len(expected),
        expected="%d чисел" % len(expected), read="%d из %d" % (len(matched), len(expected)))

    # 3. Views and sections: presence, the base view's orientation and where the cutting plane goes.
    base_plain = [view for view in plain if view_model_name(view.get("source_path")) == model_name]
    base_ok = bool(base_plain)
    add("views_sections", "base_view", 5.0 if base_ok else 0.0, 5.0, base_ok,
        expected="главный вид по модели задачи", read=len(plain))
    # INVARIANT: the base view is the FIRST one drawn; its gabarit must hold the declared projection.
    # The caption is not used: a top projection comes back captioned «#СпередИ» (MEASURED), so the
    # orientation is measured by the extents the declared plane shows. LIMIT: a cube-like part has the
    # same extents in every direction, and then this check cannot tell two orientations apart.
    base = base_plain[0] if base_plain else None
    orientation_ok = False
    orientation_note = None
    if base is not None and box:
        problems = view_size_missing(
            [*(base.get("gabarit_min") or []), *(base.get("gabarit_max") or [])],
            projection_size(box, None, projection_plane(verify["views"].get("base_projection"))),
            base.get("scale") or verify["scale"])
        orientation_ok = not problems
        orientation_note = "; ".join(problems) or None
    add("views_sections", "base_orientation", 5.0 if orientation_ok else 0.0, 5.0, orientation_ok,
        expected="вид сверху: габарит вмещает проекцию %.1f x %.1f мм" % tuple(
            projection_size(box or [0, 0, 0], None,
                            projection_plane(verify["views"].get("base_projection")))),
        read=orientation_note or (base or {}).get("name"))
    present = bool(declared) and len(cuts) >= len(declared)
    add("views_sections", "sections_present", 6.0 if present else 0.0, 6.0, present,
        expected="%d разреза" % len(declared), read=len(cuts))
    positioned, position_notes = 0, []
    for item in declared:
        letter = str(item["letter"]).upper()
        row = section_rows.get(letter)
        if not row:
            position_notes.append("%s: обозначения нет" % letter)
            continue
        trace = [float(value) for value in (row.get("trace_view") or [])]
        geometry = section_geometry(trace, item["angle_deg"]) if len(trace) == 4 else None
        if geometry is None:
            position_notes.append("%s: трасса не прочитана" % letter)
            continue
        ok = (geometry["angle_delta_deg"] <= SECTION_ANGLE_TOL_DEG
              and geometry["axis_distance_mm"] <= SECTION_AXIS_TOL_MM)
        if ok:
            positioned += 1
        else:
            position_notes.append("%s: угол %.1f° при %.1f°, от оси %.2f мм"
                                  % (letter, geometry["angle_deg"], float(item["angle_deg"]),
                                     geometry["axis_distance_mm"]))
    add("views_sections", "sections_position", 4.0 * positioned / len(declared), 4.0,
        positioned == len(declared),
        expected="плоскость через ось под " + ", ".join(
            "%s %.0f°" % (key, value) for key, value in angles.items()),
        read="%d из %d%s" % (positioned, len(declared),
                             ("; " + "; ".join(position_notes[:6])) if position_notes else ""))

    # 4. Technical requirements and the designations of the sections.
    demand = normalized_text((reading.get("technical_demand") or {}).get("text"))
    lines = [normalized_text(fragment) in demand for fragment in verify["technical_demand"]]
    add("technical_demand", "technical_demand_lines", 6.0 * sum(lines) / len(lines), 6.0,
        all(lines), expected=len(lines), read="%d из %d" % (sum(lines), len(lines)))
    letters = sum(1 for item in declared if str(item["letter"]).upper() in section_rows)
    add("technical_demand", "section_designations", 4.0 * letters / len(declared), 4.0,
        letters == len(declared), expected=len(declared), read=letters)

    # 5. Layout: sheet, scale, title block.
    scales = [view.get("scale") for view in views
              if view.get("view_type") != "vt_System"
              and isinstance(view.get("scale"), (int, float))]
    format_ok = sheet.get("format") == verify["sheet"]
    orientation_ok = sheet.get("orientation") == verify["orientation"]
    scale_ok = bool(scales) and all(abs(float(value) - float(verify["scale"])) <= 1e-9
                                    for value in scales)
    text = normalized_text(" ".join(str(cell.get("read_back") or "")
                                   for cell in reading.get("cells") or []))
    name_ok = normalized_text(verify["title"]["name"]) in text
    material_ok = normalized_text(verify["title"]["material"]) in text
    add("layout", "sheet_format", 2.0 if (part and format_ok) else 0.0, 2.0, bool(part) and format_ok,
        expected=verify["sheet"], read=sheet.get("format"),
        note=None if part else "без изображения детали компоновка не оценивается")
    add("layout", "sheet_orientation", 2.0 if (part and orientation_ok) else 0.0, 2.0,
        bool(part) and orientation_ok, expected=verify["orientation"],
        read=sheet.get("orientation"),
        note=None if part else "без изображения детали компоновка не оценивается")
    add("layout", "scale", 3.0 if (part and scale_ok) else 0.0, 3.0, bool(part) and scale_ok,
        expected=verify["scale"], read=scales)
    add("layout", "title_name", 1.5 if (part and name_ok) else 0.0, 1.5, bool(part) and name_ok,
        expected=verify["title"]["name"], read=text[:200])
    add("layout", "title_material", 1.5 if (part and material_ok) else 0.0, 1.5,
        bool(part) and material_ok, expected=verify["title"]["material"], read=text[:200])

    critical = []
    if not assoc:
        critical.append("no_model_view")
    if foreign:
        critical.append("foreign_model")
    criteria = []
    for name in DRAWING_SCORE_CRITERIA:
        rows = [check for check in checks if check["criterion"] == name]
        criteria.append({"id": name, "weight": DRAWING_SCORE_WEIGHTS[name],
                         "points": round(sum(row["points"] for row in rows), 2),
                         "passed": all(row["passed"] for row in rows),
                         "checks": [row["id"] for row in rows]})
    coverage = {"expected": len(expected), "matched": len(matched),
                "missing": [value for value in expected
                            if not any(abs(value - number) <= DIMENSION_TOL_MM
                                       for number in numbers)],
                "wrong": wrong, "tolerance_mm": DIMENSION_TOL_MM}
    return checks, criteria, coverage, critical


def drawing_items(task, reading):
    """Score the declared 2D criteria against the reader's rows; every item names its evidence.

    INVARIANT: the score counts ITEMS and the dimension item is the WHOLE reference list; a drawing that
    carries most numbers is reported as coverage, not as a passed item. The tolerance covers the
    rounding of the reference sheet (0,05 mm is below every printed place of 41,91 and above a read
    41,9107).
    """
    verify = task["verify"]
    sheet = reading.get("sheet") or {}
    views = reading.get("views") or []
    numbers = [row.get("nominal_mm") if row.get("nominal_mm") is not None else row.get("value_mm")
               for row in reading.get("dimensions") or []]
    numbers = [float(value) for value in numbers if isinstance(value, (int, float))]
    text = " ".join(str(cell.get("read_back") or "") for cell in reading.get("cells") or [])
    demand = str((reading.get("technical_demand") or {}).get("text") or "")
    sections = [view for view in views if view.get("kind") in ("cut", "section")]
    # MEASURED: every drawing carries a `vt_System` view (number 0, no source); it is the sheet's own
    # coordinate system, not an image of the part, so a base view must also have a model source.
    plain = [view for view in views
             if view.get("kind") not in ("cut", "section") and view.get("source_path")]
    # MEASURED: the sheet's own `vt_System` view carries scale 1, not the views' scale; counting it
    # would fail every drawing not drawn at 1:1.
    scales = [view.get("scale") for view in views
              if view.get("view_type") != "vt_System"
              and isinstance(view.get("scale"), (int, float))]
    expected = [float(value) for value in verify["dimensions"]]

    def found(value):
        return any(abs(value - number) <= DIMENSION_TOL_MM for number in numbers)

    matched = [value for value in expected if found(value)]
    items = [
        {"id": "sheet_format", "passed": sheet.get("format") == verify["sheet"],
         "expected": verify["sheet"], "read": sheet.get("format")},
        {"id": "sheet_orientation", "passed": sheet.get("orientation") == verify["orientation"],
         "expected": verify["orientation"], "read": sheet.get("orientation")},
        {"id": "scale", "passed": bool(scales) and all(
            abs(value - verify["scale"]) <= 1e-9 for value in scales),
         "expected": verify["scale"], "read": scales},
        {"id": "views_base", "passed": len(plain) >= int(verify["views"]["base"]),
         "expected": verify["views"]["base"], "read": len(plain)},
        {"id": "views_sections", "passed": len(sections) >= int(verify["views"]["sections"]),
         "expected": verify["views"]["sections"], "read": len(sections)},
        {"id": "dimensions", "passed": bool(expected) and len(matched) == len(expected),
         "expected": len(expected), "matched": len(matched)},
        {"id": "title_name", "passed": verify["title"]["name"].lower() in text.lower(),
         "expected": verify["title"]["name"], "read": text[:200]},
        {"id": "title_material", "passed": verify["title"]["material"].lower() in text.lower(),
         "expected": verify["title"]["material"], "read": text[:200]},
    ]
    for index, fragment in enumerate(verify["technical_demand"], 1):
        items.append({"id": "technical_demand_%d" % index,
                      "passed": fragment.lower() in demand.lower(),
                      "expected": fragment, "read": demand[:160]})
    coverage = {"expected": len(expected), "matched": len(matched),
                "missing": [value for value in expected if not found(value)],
                "found": sorted(set(numbers)), "tolerance_mm": DIMENSION_TOL_MM}
    return items, coverage


def read_task_model(client, application, run_dir, task):
    """The task model's solid-body box: what the projections of a self-made drawing are sized by.

    INVARIANT: the model is the file the run gave the agent, read back by the product; its box is the
    BODIES box, because a document box counts sketches and auxiliary geometry as well.
    """
    names = [os.path.basename(item) for item in task.get("prepared") or []]
    path = os.path.join(run_dir, names[0]) if names else None
    if not path or not os.path.isfile(path):
        raise SystemExit("bench: the run directory holds no task model")
    opened = mcp_must("model", mcp_call(client, "kompas_open_document", {
        "application_id": application, "path": path, "access": "read_only"}, timeout=900))
    document = opened.get("id")
    if not document:
        raise SystemExit("bench: the task model was not opened")
    try:
        context = mcp_must("model_context", mcp_call(client, "kompas_get_context", {
            "document_id": document, "detail": "full"}))
        bodies = (context.get("gabarit") or {}).get("bodies") or {}
        size = bodies.get("size_mm")
        if not size or len(size) != 3:
            raise SystemExit("bench: the task model's body box was not read")
        return {"name": names[0], "size_mm": [float(value) for value in size],
                "scope": bodies.get("scope")}
    finally:
        mcp_call(client, "kompas_close_document", {"document_id": document,
                                                   "dirty_policy": "discard"})


def export_sheet_preview(client, document, run_dir, revision):
    """The sheet's picture for the site: exported by the instrument, not drawn by the model.

    INVARIANT: a preview is an auxiliary channel - its failure is named in the reading and never
    turns a scored drawing into an instrument error. `expected_revision` is required by the snapshot
    route; the drawing is opened read-only, so the revision read at open time still holds.
    """
    target = os.path.join(run_dir, "sheet.png")
    try:
        envelope = mcp_call(client, "kompas_export_image", {
            "document_id": document, "expected_revision": revision, "format": "png",
            "long_side_px": 1600, "save_path": target, "return_image_content": False}, timeout=900)
    except Exception as failure:  # the export is auxiliary: no verdict depends on it
        return {"path": None, "note": str(failure)[-200:]}
    if envelope.get("status") != "succeeded" or not os.path.isfile(target):
        return {"path": None, "note": "экспорт снимка листа не удался: %s"
                % ((envelope.get("error") or {}).get("code") or "нет файла")}
    return {"path": os.path.basename(target), "bytes": os.path.getsize(target)}


def preview_attempt_sheet(client, application, result_dir, drawing):
    """Export one attempt's sheet picture next to it; nothing else of the attempt is written.

    INVARIANT: the mode writes ONE file - `sheet.png` in the attempt's directory - and reads
    `result.json` only, so the recorded result, its verdict and `rejudged.json` stay as they are.
    """
    opened = mcp_must("open", mcp_call(client, "kompas_open_document", {
        "application_id": application, "path": drawing, "access": "read_only"}, timeout=900))
    document = opened.get("id")
    if not document:
        raise SystemExit("bench: the drawing was not opened")
    try:
        context = mcp_must("context", mcp_call(client, "kompas_get_context", {
            "document_id": document, "detail": "minimal"}))
        return export_sheet_preview(client, document, result_dir, context.get("revision"))
    finally:
        mcp_call(client, "kompas_close_document", {"document_id": document,
                                                   "dirty_policy": "discard"})


def verify_drawing(run_dir, task, host, export=None, scratch=None):
    """Read the produced drawing through the product and score the declared items.

    INVARIANT: the verdict comes from the DOCUMENT, never from the agent's word: a fresh Host copy opens
    the saved `.cdw` and the items are read with the documented readers - `kompas_get_context` (sheet),
    `kompas_list_drawing_views`, `kompas_list_dimensions`, `kompas_get_title_block`,
    `kompas_get_technical_demand`.
    LIMIT: the letters of the cut lines (А-А, Б-Б, В-В) are not readable through a documented route of
    this build - `ICutLine.Text` is read-only and no instrument exposes it - so sections are COUNTED,
    not named, and the result says so. A self-made drawing is scored by the same readers plus
    `kompas_get_section_view` (the letter of a view's designation and its trace) and the model's box;
    there the letter comes from `IViewDesignation.Designation`, not from the cut line.
    History: docs/decisions/bench.md#drawing-score-v1
    """
    scored = task["verify"].get("kind") == "drawing_score"
    drawing = export if export and os.path.isfile(export) else find_export(run_dir, task["export"])
    if drawing is None:
        return {"verdict": "fail", "reason": "no_export",
                **({"critical": ["no_export"]} if scored else {})}
    if not host:
        return {"verdict": "inconclusive", "reason": "no_host"}
    work = scratch or os.path.join(run_dir, "verify")
    os.makedirs(work, exist_ok=True)
    config = os.path.join(work, "kompas-mcp.json")
    write_config(run_dir, config, journal_root=work)
    reading = {"drawing": os.path.relpath(drawing, run_dir)}
    client = None
    try:
        client = smoke_client(host, config)
        mcp_call(client, "kompas_acquire_session", {})
        application = mcp_must("connect", mcp_call(client, "kompas_connect", {
            "mode": "launch", "make_visible": False}))
        app = application.get("application_id")
        opened = mcp_must("open", mcp_call(client, "kompas_open_document", {
            "application_id": app, "path": drawing, "access": "read_only"}, timeout=900))
        document = opened.get("id")
        if not document:
            raise SystemExit("bench: the drawing was not opened")
        context = mcp_must("context", mcp_call(client, "kompas_get_context", {
            "document_id": document, "detail": "minimal"}))
        reading["sheet"] = context.get("sheet")
        if scored:
            reading["model"] = read_task_model(client, app, run_dir, task)
        views = mcp_must("views", mcp_call(client, "kompas_list_drawing_views", {
            "document_id": document}))
        keys = ("number", "name", "view_type", "kind", "scale", "source_path",
                "projection_name", "object_count", "x", "y")
        reading["views"] = [{**{key: view.get(key) for key in keys},
                             **({"gabarit_min": view.get("gabarit_min"),
                                 "gabarit_max": view.get("gabarit_max")} if scored else {})}
                            for view in views.get("views") or []]
        dimensions, unread = [], []
        for view in views.get("views") or []:
            rows = mcp_must("dimensions", mcp_call(client, "kompas_list_dimensions", {
                "document_id": document, "view_ref": view.get("view_ref")}))
            dimensions.extend({"view": view.get("number"), "kind": row.get("kind"),
                               "nominal_mm": row.get("nominal_mm"), "value_mm": row.get("value_mm"),
                               "caption": row.get("caption")} for row in rows.get("dimensions") or [])
            unread.extend(rows.get("notes") or [])
        reading["dimensions"] = dimensions
        if scored:
            reading["sections"] = []
            for view in views.get("views") or []:
                if view.get("kind") not in ("cut", "section"):
                    continue
                payload = mcp_must("section", mcp_call(client, "kompas_get_section_view", {
                    "document_id": document, "view_ref": view.get("view_ref")}))
                # The section's own fields sit under `section`; the document tag stays beside it.
                section = payload.get("section") or payload
                reading["sections"].append({
                    "number": view.get("number"), "name": view.get("name"),
                    "letter": section.get("letter"), "designation": section.get("designation"),
                    "kind": section.get("kind"), "scale": section.get("scale"),
                    "trace_view": section.get("trace_view"), "look_left": section.get("look_left"),
                    "source_path": section.get("source_path")})
        title = mcp_must("title_block", mcp_call(client, "kompas_get_title_block", {
            "document_id": document, "cell_ids": [str(cell) for cell in range(1, 10)]}))
        reading["cells"] = title.get("cells") or []
        demand = mcp_must("technical_demand", mcp_call(client, "kompas_get_technical_demand", {
            "document_id": document}))
        reading["technical_demand"] = {"text": demand.get("text"),
                                       "is_created": demand.get("is_created")}
        if scored:
            reading["sheet_preview"] = export_sheet_preview(client, document, run_dir,
                                                            context.get("revision"))
        mcp_call(client, "kompas_close_document", {"document_id": document,
                                                   "dirty_policy": "discard"})
        mcp_call(client, "kompas_release_session", {})
        reading["notes"] = unread[:20]
    except (SystemExit, Exception) as failure:  # the reader is an instrument: its failure is `error`
        return {"verdict": "error", "reason": "drawing_reader_failed",
                "detail": str(failure)[-400:], "reading": reading}
    finally:
        if client is not None:
            client.close()
    if scored:
        checks, criteria, coverage, critical = drawing_score_items(task, reading)
        total = round(sum(check["points"] for check in checks), 1)
        passed = total >= DRAWING_SCORE_PASS and not critical
        return {"verdict": "pass" if passed else "fail",
                "score": round(total / 100.0, 4), "score_100": total,
                "score_version": task["verify"].get("score_version"),
                "pass_threshold": DRAWING_SCORE_PASS,
                "criteria": criteria, "items": checks,
                "items_passed": sum(1 for check in checks if check["passed"]),
                "items_total": len(checks),
                "critical": critical, "dimensions": coverage,
                "missing": coverage["missing"], "wrong": coverage["wrong"],
                "reading": reading}
    items, coverage = drawing_items(task, reading)
    passed = sum(1 for item in items if item["passed"])
    verdict = "pass" if passed == len(items) else ("fail" if passed == 0 else "partial")
    return {"verdict": verdict, "score": round(passed / len(items), 3),
            "items_passed": passed, "items_total": len(items), "items": items,
            "dimensions": coverage, "reading": reading}


def judge(export, task, occt, host=None, run_dir=None, scratch=None, geom_out=None):
    if export is None:
        return {"verdict": "fail", "reason": "no_export"}
    verify = task["verify"]
    if verify["kind"] == "geom":
        reference = task.get("_reference_path")
        if not reference:
            return {"verdict": "error", "reason": "reference_missing"}
        result = verify_geometry(export, reference, verify, occt, geom_out)
        verdict = {"passed": "pass", "failed": "fail", "fail": "fail",
                   "error": "error"}.get(result.get("verdict"), "error")
        return {"verdict": verdict, "detail": result.get("verdict"),
                "reason": result.get("reason"), "rows": result.get("rows"),
                "instrument_detail": result.get("detail"),
                "tolerance_mm": result.get("tolerance_mm")}
    return verify_drawing(run_dir or os.path.dirname(export), task, host, export, scratch)


def result_paths(base, commit, task_id, repeat, role="agent"):
    """Where a result and its working directory live; `reference` results go to their own subdirectory.

    INVARIANT: `results_of` (and so `--summary`) reads `day/<task>/<repeat>/result.json`, and a
    reference run is at `day/reference/<task>/<repeat>/result.json` - one directory level deeper, so
    the reader that counts agent runs does not see it and no share or count can move.
    History: docs/decisions/bench.md#reference-run
    """
    day = datetime.datetime.now().strftime("%Y%m%d")
    if role == REFERENCE_ROLE:
        return os.path.join(RESULTS, "%s-%s" % (day, commit[:7]), REFERENCE_ROLE, task_id,
                            str(repeat)), \
            os.path.join(base, "runs", local_stamp() + "-" + task_id + "-" + REFERENCE_ROLE,
                         str(repeat))
    return os.path.join(RESULTS, "%s-%s" % (day, commit[:7]), task_id, str(repeat)), \
        os.path.join(base, "runs", local_stamp() + "-" + task_id, str(repeat))


def audit_run(calls_path, judge=None, review=None):
    """Run `bench-audit.py` on the run's calls journal; return its counts, or None.

    INVARIANT: the judge block and the model's review go in as FILES of the run, so the per-tool table
    can name a false success and the model's own lines; a missing review is the audit's fact, never a
    guess of this instrument.
    History: docs/decisions/bench.md#methodology-v2
    """
    script = os.path.join(ROOT, "scripts", "bench-audit.py")
    if not os.path.isfile(calls_path) or not os.path.isfile(script):
        return None
    argv = [sys.executable, "-I", script, calls_path]
    if judge:
        argv += ["--judge", judge]
    if review:
        argv += ["--review", review]
    code, out, err = run(argv)
    target = os.path.join(os.path.dirname(calls_path), "audit.json")
    if code != 0 or not os.path.isfile(target):
        return {"error": (out + err)[-400:]}
    with open(target, encoding="utf-8") as handle:
        report = json.load(handle)
    return {"candidates": report.get("candidates"), "calls": report.get("calls"),
            "table_findings": report.get("table_findings"),
            "checks": {item["id"]: item["status"] for item in report.get("checks") or []},
            "review": report.get("review")}


def copy_artifacts(run_dir, target, task, export, calls_path=None, limit_bytes=5 * 1024 * 1024):
    """Copy the run's files next to the result when they fit the 5 MB budget; hash them always.

    INVARIANT: the sheet picture of a scored drawing is an artifact of the run like the `.cdw` itself,
    so the site renders the document the judge read instead of a picture of somebody's model.
    """
    artifacts = {"export": None, "journal": None, "calls": None, "sheet": None, "copied": []}
    if export:
        artifacts["export"] = {"bytes": os.path.getsize(export), "sha256": sha256_of(export)}
    journal = os.path.join(run_dir, "journal.ndjson")
    if os.path.isfile(journal):
        artifacts["journal"] = {"bytes": os.path.getsize(journal), "sha256": sha256_of(journal)}
    if calls_path and os.path.isfile(calls_path):
        artifacts["calls"] = {"bytes": os.path.getsize(calls_path), "sha256": sha256_of(calls_path)}
    preview = os.path.join(run_dir, "sheet.png")
    if os.path.isfile(preview):
        artifacts["sheet"] = {"bytes": os.path.getsize(preview), "sha256": sha256_of(preview)}
    total = sum(item["bytes"] for item in (artifacts["export"], artifacts["journal"],
                                           artifacts["calls"], artifacts["sheet"]) if item)
    if total <= limit_bytes:
        os.makedirs(target, exist_ok=True)
        if export:
            shutil.copy2(export, os.path.join(target, os.path.basename(export)))
            artifacts["copied"].append(os.path.basename(export))
        if os.path.isfile(journal):
            shutil.copy2(journal, os.path.join(target, "journal.ndjson"))
            artifacts["copied"].append("journal.ndjson")
        if calls_path and os.path.isfile(calls_path):
            shutil.copy2(calls_path, os.path.join(target, "calls.jsonl"))
            artifacts["copied"].append("calls.jsonl")
        if os.path.isfile(preview):
            shutil.copy2(preview, os.path.join(target, "sheet.png"))
            artifacts["copied"].append("sheet.png")
    return artifacts


def set_reference_path(task_id, task, base, occt):
    """Record the STEP a geom verdict is given against on the task, for `judge`."""
    if task["verify"]["kind"] != "geom":
        return
    reference = task["reference"]
    task["_reference_path"] = (reference_path(task_id, task, base, occt)
                               if reference["kind"] == "step"
                               else build_reference_family(task, occt))


# ── OpenRouter runner: one agent loop for every compared model ────────────────
# INVARIANT: a compared model gets the server's `tools/list`, the whole task text and the input
# pictures - no shell, no filesystem, no network, no reference. The key lives in this process only:
# never in argv, a journal, a result or stdout. History: docs/decisions/bench.md#openrouter
RUNNER_DSH = "dsh"
RUNNER_OPENROUTER = "openrouter"
MODELS_CONFIG = os.path.join(BENCH, "config", "models.json")
# INVARIANT: statuses are those of bench.md#methodology-v1 п.3; `infra_failed` of the order is
# `infrastructure_error` here, so no second name for one state appears in the data.
OPENROUTER_STATUSES = ("completed", "timeout", "limit", "infrastructure_error", "invalid_output",
                       "not_tested")
# INVARIANT: a run with no prompt cache hit by its third turn is stopped as an environment failure
# and spends none of its remaining budget. History: docs/decisions/bench.md#openrouter
CACHE_HITS_AFTER_TURN = 3
OPENROUTER_TIMEOUT = 900
# INVARIANT: an image a tool returns reaches every model by ONE rule - the tool message carries the
# text, and the image follows as a user message naming the tool. A `tool` message cannot carry an
# image part, so the picture needs its own message. History: docs/decisions/bench.md#openrouter
TOOL_IMAGE_CAPTION = "Изображение из ответа инструмента %s (вызов %d):"

def models_config():
    if not os.path.isfile(MODELS_CONFIG):
        raise SystemExit("bench: no %s" % MODELS_CONFIG)
    with open(MODELS_CONFIG, encoding="utf-8-sig") as handle:
        return json.load(handle)


def model_record(model_id=None):
    """The record of one compared model; a disabled model is the customer's switch, not a default."""
    config = models_config()
    models = config.get("models") or []
    if model_id is None:
        enabled = [item for item in models if item.get("enabled")]
        if len(enabled) != 1:
            raise SystemExit("bench: --model is required: %d models are enabled" % len(enabled))
        return config, enabled[0]
    for item in models:
        if item.get("id") == model_id:
            if not item.get("enabled"):
                raise SystemExit("bench: model %s is disabled; only the customer enables it"
                                 % model_id)
            return config, item
    raise SystemExit("bench: model %s is not in %s" % (model_id, MODELS_CONFIG))


def install_root():
    return os.environ.get("KOMPAS_MCP_INSTALL_DIR") or os.path.join(
        os.environ.get("LOCALAPPDATA") or os.path.expanduser("~"), "KompasMCP")


def release_host():
    """The installed release's directory: the MCP server of a compared run, not the tree's build.

    INVARIANT: the compared models all talk to ONE server - the installed release (order п.3), whose
    `serverInfo.version` is recorded with the result; a tree build would make a number unattributable.
    """
    root = install_root()
    manifest = os.path.join(root, "installed.json")
    if not os.path.isfile(manifest):
        raise SystemExit("bench: no installed release (%s)" % manifest)
    with open(manifest, encoding="utf-8-sig") as handle:
        data = json.load(handle)
    current = data.get("current") or os.path.join(root, "current")
    if not os.path.isfile(os.path.join(current, "KompasMcp.Host.exe")):
        raise SystemExit("bench: installed release has no Host: %s" % current)
    return current


def openrouter_key():
    """The key of the account's environment; it is never read from a file of this repository."""
    value = os.environ.get("OPENROUTER_API_KEY")
    if not value:
        raise SystemExit("bench: OPENROUTER_API_KEY is not set in this process")
    return value


def http_json(url, payload=None, headers=None, timeout=120):
    """One HTTP request as (status, parsed body); 0 with `message` when the transport itself failed."""
    data = json.dumps(payload).encode("utf-8") if payload is not None else None
    request = urllib.request.Request(url, data=data, method="POST" if data else "GET")
    request.add_header("Content-Type", "application/json")
    for name, value in (headers or {}).items():
        request.add_header(name, value)
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            body = response.read().decode("utf-8", "replace")
            return response.status, json.loads(body or "{}")
    except urllib.error.HTTPError as failure:
        body = failure.read().decode("utf-8", "replace")
        try:
            parsed = json.loads(body)
        except ValueError:
            parsed = {"message": body[:400]}
        return failure.code, parsed if isinstance(parsed, dict) else {"message": body[:400]}
    except (urllib.error.URLError, OSError, ValueError) as failure:
        return 0, {"message": str(failure)[:300]}


def openrouter_pricing(base, model_id):
    """USD per token of the model, read from the published catalogue; None when it is absent.

    INVARIANT: a tariff is never hard-coded (bench.md#methodology-v1 п.7); a missing entry refuses
    the run, because a budget that cannot be counted cannot be honoured.
    """
    status, body = http_json(base.rstrip("/") + "/models", None, timeout=60)
    if status != 200:
        return None
    for item in body.get("data") or []:
        if (item.get("id") or "") != model_id:
            continue
        pricing = item.get("pricing") or {}
        try:
            return {"prompt": float(pricing["prompt"]),
                    "completion": float(pricing["completion"]),
                    # DOC: a cached input token is priced separately (`input_cache_read`); when the
                    # field is absent the prompt price is used, which can only overstate the bill.
                    "cache_read": float(pricing.get("input_cache_read") or pricing["prompt"])}
        except (KeyError, TypeError, ValueError):
            return None
    return None


def usage_cost(usage, pricing):
    """USD of the accumulated usage at a published tariff; cached input priced as such."""
    if not pricing:
        return None
    cached = min(usage.get("cache_read") or 0, usage["input"])
    fresh = max(0, usage["input"] - cached)
    return round(fresh * pricing["prompt"]
                 + cached * pricing.get("cache_read", pricing["prompt"])
                 + usage["output"] * pricing["completion"], 6)


def openrouter_attempts(task_id, model_id):
    """Every recorded attempt of one model + task pair, oldest first, each with its own path."""
    found = []
    for day in sorted(os.listdir(RESULTS)) if os.path.isdir(RESULTS) else []:
        task_root = os.path.join(RESULTS, day, task_id)
        if not os.path.isdir(task_root):
            continue
        for repeat in sorted(os.listdir(task_root)):
            path = os.path.join(task_root, repeat, "result.json")
            if not os.path.isfile(path):
                continue
            with open(path, encoding="utf-8") as handle:
                data = json.load(handle)
            if ((data.get("agent") or {}).get("model_id") or "") != model_id:
                continue
            data["_path"] = path
            data["_repeat"] = repeat
            found.append(data)
    return found


def openrouter_repeat_refusal(task_id, model_id):
    """Why a model + task pair may not be run again, or None: an official attempt closes it.

    INVARIANT: a model's failure is not repeated (order п.2); only an environment failure leaves a
    pair open, and its attempt stays on record with its own status and reason.
    """
    official = [item for item in openrouter_attempts(task_id, model_id) if item.get("official")]
    if official:
        return "already has an official attempt (%s)" % os.path.relpath(official[0]["_path"], ROOT)
    return None


def showcase_slot(task, model_id, release):
    """A distinct, single-use result slot for a drawing made after a release upgrade."""
    if task.get("direction") != "3d_to_drawing":
        raise SystemExit("bench: --showcase requires a 3d_to_drawing task")

    def parts(value):
        if not isinstance(value, str) or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", value):
            raise SystemExit("bench: cannot establish the release order for --showcase")
        return tuple(map(int, value.split(".")))

    current = parts(release)
    previous = False
    for row in openrouter_attempts(task["id"], model_id):
        if row.get("task") != task["id"]:
            raise SystemExit("bench: conflicting task identity in %s" % row["_path"])
        version = row.get("mcp_version") or row.get("version")
        if version == release:
            raise SystemExit("bench: this pair already ran on the target release")
        if row.get("official") is True:
            if parts(version) >= current:
                raise SystemExit("bench: --showcase requires an upgrade from the official release")
            previous = True
    if not previous:
        raise SystemExit("bench: --showcase requires an earlier official attempt for this pair")
    key = hashlib.sha256(model_id.encode("utf-8")).hexdigest()[:16]
    slot = f"showcase-{release}-{key}"
    if any(os.path.lexists(os.path.join(RESULTS, day, task["id"], slot)) for day in os.listdir(RESULTS)):
        raise SystemExit("bench: a showcase for this pair and release was already started")
    return slot


def reserve_showcase(result_dir):
    """Reserve this attempt before the first billable turn, including across day boundaries."""
    # INVARIANT: an interrupted paid attempt still owns its slot. Exclusive creation protects the current day.
    # TEST: a second day or commit cannot open a new slot while the first has no result yet.
    try:
        os.makedirs(result_dir)
    except FileExistsError:
        raise SystemExit("bench: showcase slot already taken") from None
    relative = os.path.relpath(result_dir, RESULTS)
    day, tail = relative.split(os.sep, 1)
    if any(other != day and os.path.lexists(os.path.join(RESULTS, other, tail))
           for other in os.listdir(RESULTS)):
        raise SystemExit("bench: showcase slot already taken on another day or commit")


def image_data_url(path):
    mime = "image/png" if path.lower().endswith(".png") else "image/jpeg"
    with open(path, "rb") as handle:
        return "data:%s;base64,%s" % (mime, base64.b64encode(handle.read()).decode("ascii"))


def openrouter_messages(task, run_dir):
    """The first user message: the task text whole, every input picture, the run's own file layout.

    INVARIANT: the task text is the task's `task.md` whole; names and paths of this run are added by
    the instrument, never by the task, so a task stays runnable outside this directory. A PDF input
    is not sent: no compared model receives the sheet as a document (bench.md#openrouter).
    """
    with open(resolve(task["id"], task["prompt"]), encoding="utf-8-sig") as handle:
        text = handle.read().strip()
    lines = ["", "Файлы этого прогона (рабочий каталог инструментов MCP):"]
    pictures = []
    for item in task["inputs"]:
        path = os.path.join(run_dir, os.path.basename(item))
        if item.lower().endswith(".pdf"):
            continue
        if item.lower().endswith(".png"):
            pictures.append(path)
            lines.append("- %s (картинка ниже)" % os.path.basename(item))
            continue
        lines.append("- %s" % path)
    lines.append("- выгрузка: %s" % os.path.join(run_dir, task["export"].replace("/", os.sep)))
    lines.append("")
    lines.append("У тебя нет файловой системы и нет shell: доступны только инструменты MCP выше. "
                 "Файл выгрузки создаётся инструментами MCP по названному пути. Отзыв о работе "
                 "инструментов (раздел задания «Отзыв о работе инструментов») отдай ПОСЛЕДНИМ "
                 "сообщением, без вызова инструментов: только JSON вида "
                 '{"findings": [{"tool": "...", "expected": "...", "got": "..."}]}.')
    parts = [{"type": "text", "text": text + "\n" + "\n".join(lines) + "\n"}]
    for path in pictures:
        parts.append({"type": "image_url", "image_url": {"url": image_data_url(path)}})
    return [{"role": "user", "content": parts}]


def tool_definitions(client):
    """The server's `tools/list` as OpenRouter function tools; descriptions and schemas untouched."""
    tools = []
    for item in client.tools():
        tools.append({"type": "function", "function": {
            "name": item.get("name"),
            "description": item.get("description") or "",
            "parameters": item.get("inputSchema") or {"type": "object", "properties": {}},
        }})
    return tools


def tool_result_parts(result):
    """The text and the image data URLs of one MCP `tools/call` result."""
    texts, images = [], []
    for part in (result or {}).get("content") or []:
        kind = part.get("type")
        if kind == "text":
            texts.append(str(part.get("text") or ""))
        elif kind == "image" and part.get("data"):
            images.append("data:%s;base64,%s" % (part.get("mimeType") or "image/png",
                                                 part.get("data")))
    return "".join(texts), images


def review_payload(text):
    """The review JSON of the last assistant message, or None when the message carries none."""
    start = text.find("{")
    while start >= 0:
        try:
            value, _end = json.JSONDecoder().raw_decode(text, start)
        except ValueError:
            start = text.find("{", start + 1)
            continue
        if isinstance(value, dict) and isinstance(value.get("findings"), list):
            return value
        start = text.find("{", start + 1)
    return None


class OpenRouter:
    """Chat Completions of one attempt: the pinned route, the usage and the cost of every turn.

    INVARIANT: the key goes in the Authorization header and nowhere else. A route refusal is an
    infrastructure failure, never a model result. DOC: openrouter.ai/docs/guides/routing/
    provider-selection and /docs/api-reference/chat-completion.
    """

    def __init__(self, config, model, key, pricing=None, timeout=OPENROUTER_TIMEOUT):
        self.base = str(config.get("baseUrl") or "").rstrip("/")
        self.model = model
        self.key = key
        self.pricing = pricing
        self.timeout = timeout
        self.requests = 0
        self.generations = []
        self.actual = 0.0
        self.actual_turns = 0
        self.last_error = None
        # INVARIANT: the route is READ from the answer, not assumed from the request: a silent
        # substitution under the same id is visible exactly by these two fields.
        self.model_resolved = None
        self.provider_resolved = None
        self.usage = {"input": 0, "output": 0, "cache_read": 0, "cache_write": None,
                      "reasoning": 0, "total": 0}

    def headers(self):
        return {"Authorization": "Bearer " + self.key}

    def body(self, messages, tools):
        model = self.model
        body = {
            "model": model["id"],
            "messages": messages,
            "tool_choice": "auto",
            # DOC: provider order plus `allow_fallbacks: false` is the documented pin (bench.md#
            # openrouter). `require_parameters` is deliberately NOT sent: MEASURED, the pinned
            # provider of the first trial does not list `parallel_tool_calls`, and requiring every
            # parameter turned the whole request into 404 "no endpoints".
            "provider": {"order": [model["provider"]], "allow_fallbacks": False},
            "parallel_tool_calls": bool(model.get("parallelToolCalls")),
        }
        if tools:
            body["tools"] = tools
        if model.get("reasoningEffort"):
            body["reasoning"] = {"effort": model["reasoningEffort"]}
        return body

    def chat(self, messages, tools):
        """One request; the parsed answer, or None with `last_error` naming what refused it."""
        for attempt in range(3):
            self.requests += 1
            status, reply = http_json(self.base + "/chat/completions",
                                      self.body(messages, tools), self.headers(),
                                      timeout=self.timeout)
            if status == 200 and reply.get("choices"):
                self.absorb(reply)
                return reply
            error = str((reply or {}).get("error") or (reply or {}).get("message") or "")[:300]
            self.last_error = "%s %s" % (status or "network", error)
            if status in (429, 500, 502, 503, 504) and attempt < 2:
                time.sleep(2 ** (attempt + 1))
                continue
            return None
        return None

    def absorb(self, reply):
        self.model_resolved = self.model_resolved or reply.get("model")
        self.provider_resolved = self.provider_resolved or reply.get("provider")
        usage = reply.get("usage") or {}
        details = usage.get("prompt_tokens_details") or {}
        output = usage.get("completion_tokens_details") or {}
        self.usage["input"] += int(usage.get("prompt_tokens") or 0)
        self.usage["output"] += int(usage.get("completion_tokens") or 0)
        self.usage["cache_read"] += int(details.get("cached_tokens") or 0)
        self.usage["reasoning"] += int(output.get("reasoning_tokens") or 0)
        self.usage["total"] = self.usage["input"] + self.usage["output"]
        generation = reply.get("id")
        if generation:
            self.generations.append(generation)

    def resolve_actual(self, rounds=4):
        """The cost of every generation from OpenRouter's own metadata, once the run is over.

        MEASURED: a generation id is indexed about ten seconds after the answer, so the ids are asked
        at the END of the run in a few rounds; an id that never resolves keeps the cost an estimate.
        DOC: /generations/get-generation, `data.total_cost`.
        """
        self.actual, self.actual_turns = 0.0, 0
        pending, costs = list(self.generations), {}
        for index in range(rounds):
            if not pending:
                break
            if index:
                time.sleep(3)
            still = []
            for generation in pending:
                cost = self.generation_cost(generation)
                if cost is None:
                    still.append(generation)
                else:
                    costs[generation] = cost
            pending = still
        self.actual = round(sum(costs.values()), 6)
        self.actual_turns = len(costs)
        return self.actual_turns

    def generation_cost(self, generation):
        status, reply = http_json(self.base + "/generation?id="
                                  + urllib.parse.quote(generation), None, self.headers(),
                                  timeout=60)
        if status != 200:
            return None
        value = ((reply or {}).get("data") or {}).get("total_cost")
        return float(value) if isinstance(value, (int, float)) else None

    def cost(self):
        """The attempt's cost: OpenRouter's own numbers when every turn has them, else the tariff."""
        if self.actual_turns and self.actual_turns == len(self.generations) == self.requests:
            return {"usd": round(self.actual, 6), "status": "actual",
                    "source": "openrouter_generation"}
        # MEASURED: a cached input token is most of the input on a long run and costs a fraction of
        # the prompt price; an estimate without it overstated the bill fourfold and stopped a run.
        estimate = usage_cost({"input": self.usage["input"], "output": self.usage["output"],
                               "cache_read": self.usage["cache_read"]}, self.pricing)
        if estimate is None:
            return {"usd": None, "status": "unavailable", "reason": "no_published_tariff"}
        return {"usd": estimate, "status": "estimate", "source": "catalogue_tariff"}

    def spent(self):
        cost = self.cost()
        return cost["usd"] if isinstance(cost["usd"], (int, float)) else None


def server_version(client):
    """`serverInfo.version` of the server this client talks to; the run records what answered."""
    init = client.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                      "clientInfo": {"name": "bench-openrouter", "version": "0"}},
                       timeout=180)
    client.notify("notifications/initialized")
    return str((init.get("serverInfo") or {}).get("version") or "unknown")


def run_openrouter(task, run_dir, journal, host, config, model, base, transport=None, client=None,
                   showcase=None):
    """One attempt of a compared model: the loop, the journal, the calls and the review file.

    INVARIANT: every exit path names a status and a reason, so an interrupted attempt still leaves
    its journal, its calls and its money on record. A refusal of the MODEL (bad arguments, a missing
    export) is a completed attempt with a bad result - only an environment failure allows a retry.
    """
    limits = task["limits"]
    started = time.time()
    api = transport or OpenRouter(models_config(), model, openrouter_key())
    if api.pricing is None:
        api.pricing = openrouter_pricing(api.base, model["id"])
    outcome = {"status": "infrastructure_error", "reason": "unknown", "turns": 0, "calls": 0,
               "review": False, "server_version": None, "elapsed": 0.0, "api": api,
               "usage": api.usage, "cost": {"usd": None, "status": "unavailable"},
               "generations": 0, "api_requests": 0, "model_resolved": None,
               "provider_resolved": None}
    if api.pricing is None:
        outcome["reason"] = "no_published_tariff"
        return outcome
    max_calls = int(limits["max_calls"])
    max_usd = float(limits.get("max_usd") or 0)
    if max_usd <= 0:
        raise SystemExit("bench: task %s declares no limits.max_usd; a paid run needs its cap"
                         % task["id"])
    deadline = started + float(limits["max_seconds"])
    own = client is None
    if own:
        client = smoke_client(host, config)
    rows, messages = [], []
    try:
        outcome["server_version"] = server_version(client)
        if showcase and outcome["server_version"] != showcase["release"]:
            raise SystemExit("bench: installed server answered %s, expected %s for --showcase"
                             % (outcome["server_version"], showcase["release"]))
        tools = tool_definitions(client)
        messages = openrouter_messages(task, run_dir)
        # MEASURED: an unflushed journal showed no turn for minutes while the run was working, so
        # every event is on disk when it happens.
        with open(journal, "w", encoding="utf-8", newline="\n", buffering=1) as events:
            while True:
                if time.time() >= deadline:
                    outcome["status"], outcome["reason"] = "timeout", "limit_seconds"
                    break
                if len(rows) >= max_calls:
                    outcome["status"], outcome["reason"] = "limit", "max_calls"
                    break
                spent = api.spent()
                if spent is None or spent >= max_usd:
                    outcome["status"] = "limit"
                    outcome["reason"] = "max_usd" if spent is not None else "no_published_tariff"
                    break
                if showcase and not outcome["turns"]:
                    reserve_showcase(showcase["result_dir"])
                    outcome["role"] = SHOWCASE_ROLE
                reply = api.chat(messages, tools)
                if reply is None:
                    outcome["status"] = "infrastructure_error"
                    outcome["reason"] = api.last_error or "provider_error"
                    break
                outcome["turns"] += 1
                events.write(json.dumps({"type": "status", "phase": "step_end", "usage": {
                    "inputTokens": api.usage["input"], "outputTokens": api.usage["output"],
                    "cacheReadTokens": api.usage["cache_read"]}}, ensure_ascii=False) + "\n")
                message = (reply["choices"][0] or {}).get("message") or {}
                calls = message.get("tool_calls") or []
                assistant = {"role": "assistant", "content": message.get("content") or ""}
                if calls:
                    assistant["tool_calls"] = calls
                # DOC: a reasoning model's assistant message is replayed as it came, opaque reasoning
                # metadata included; a retold history changes what the next turn is answering.
                for field in ("reasoning", "reasoning_details"):
                    if message.get(field):
                        assistant[field] = message[field]
                messages.append(assistant)
                text = (message.get("content") or "").strip()
                if text:
                    events.write(json.dumps({"type": "text", "text": text[:2000]},
                                            ensure_ascii=False) + "\n")
                if not calls:
                    review = review_payload(text)
                    if review is not None:
                        os.makedirs(os.path.dirname(os.path.join(run_dir, REVIEW_RELATIVE)),
                                    exist_ok=True)
                        write_json_file(os.path.join(run_dir, REVIEW_RELATIVE), review,
                                        neutral_rules(base))
                        outcome["review"] = True
                    outcome["status"] = "completed"
                    # A completed run has no failure reason of its own: the judge's rows are the why.
                    outcome["reason"] = None
                    break
                for call in calls:
                    rows.append(openrouter_call(events, client, call, len(rows) + 1, messages,
                                                min(600, max(1, deadline - time.time()))))
                if outcome["turns"] >= CACHE_HITS_AFTER_TURN and api.usage["cache_read"] == 0:
                    outcome["status"], outcome["reason"] = "infrastructure_error", "no_cache"
                    break
    except SystemExit:
        raise
    except Exception as failure:  # an instrument or product failure is a status, not a crash
        outcome["status"] = "infrastructure_error"
        outcome["reason"] = "%s: %s" % (type(failure).__name__, str(failure)[:300])
    finally:
        if own:
            try:
                client.close()
            except Exception:
                pass
        outcome["elapsed"] = round(time.time() - started, 2)
        outcome["calls"] = len(rows)
        outcome["usage"] = api.usage
        api.resolve_actual()
        outcome["cost"] = api.cost()
        outcome["generations"] = len(api.generations)
        outcome["api_requests"] = api.requests
        outcome["model_resolved"] = api.model_resolved
        outcome["provider_resolved"] = api.provider_resolved
    write_calls_rows(run_dir, rows, base)
    neutralize_file(journal, neutral_rules(base))
    return outcome


def openrouter_call(events, client, call, seq, messages, timeout):
    """One MCP call of the loop: it runs, its answer reaches the model, and the row is recorded."""
    function = call.get("function") or {}
    name = str(function.get("name") or "")
    call_id = str(call.get("id") or "call-%d" % seq)
    try:
        arguments = json.loads(function.get("arguments") or "{}")
    except ValueError:
        arguments = {"_unparsed": function.get("arguments")}
    begin = time.time()
    events.write(json.dumps({"type": "tool_call", "callId": call_id,
                             "tool": "mcp__kompas__" + name, "input": arguments},
                            ensure_ascii=False) + "\n")
    try:
        is_error, _envelope, result = client.tool(name, arguments, timeout=max(1, timeout))
        text, images = tool_result_parts(result)
    except Exception as failure:  # the model's own bad call is information, not a stopped run
        is_error, text, images = True, "MCP: %s" % str(failure)[:2000], []
    duration = round((time.time() - begin) * 1000.0)
    events.write(json.dumps({"type": "tool_result", "callId": call_id,
                             "status": "error" if is_error else "completed",
                             "result": text[:2000]}, ensure_ascii=False) + "\n")
    messages.append({"role": "tool", "tool_call_id": call_id, "content": text})
    if images:
        caption = TOOL_IMAGE_CAPTION % (name, seq) + " " + str(arguments)[:300]
        parts = [{"type": "text", "text": caption}]
        parts.extend({"type": "image_url", "image_url": {"url": url}} for url in images)
        messages.append({"role": "user", "content": parts})
    return {"tool": name, "started_utc": iso_of_ms(begin * 1000.0), "duration_ms": duration,
            "arguments": arguments, "is_error": bool(is_error), "text": text,
            "text_chars": len(text), "structured": envelope_of(text)}


def write_calls_rows(run_dir, rows, base):
    """`calls.jsonl` of the loop, in the shape `bench-audit.py` already reads."""
    target = os.path.join(run_dir, "calls.jsonl")
    if not rows:
        return 0
    for index, row in enumerate(rows, 1):
        row["seq"] = index
    rules = neutral_rules(base)
    with open(target, "w", encoding="utf-8", newline="\n") as handle:
        for row in rows:
            handle.write(de_personalize(json.dumps(row, ensure_ascii=False), rules) + "\n")
    return len(rows)


def openrouter_probe(model_id=None, lines=400):
    """Two identical requests before the first task: the key, the pinned route and the cache.

    INVARIANT: the probe measures only what every run depends on; it runs no CAD and reads no task.
    LIMIT: a cache whose minimum prefix is larger than the probe only shows itself in the run, and
    the run then stops by the `no_cache` rule - the probe cannot promise it.
    """
    config, model = model_record(model_id)
    api = OpenRouter(config, model, openrouter_key())
    api.pricing = openrouter_pricing(api.base, model["id"])
    if api.pricing is None:
        say("PROBE REFUSED no published tariff for %s" % model["id"])
        return 2
    text = "\n".join("Строка проверки кэша benchmark KompasMCP, номер %d. Отвечать на неё не нужно."
                     % index for index in range(1, lines + 1))
    messages = [{"role": "user", "content": [
        {"type": "text", "text": text, "cache_control": {"type": "ephemeral"}},
        {"type": "text", "text": "Ответь одним словом: готово."}]}]
    rows = []
    for attempt in (1, 2):
        reply = api.chat(messages, None)
        if reply is None:
            say("PROBE FAIL %s" % api.last_error)
            return 2
        usage = reply.get("usage") or {}
        rows.append({"request": attempt,
                     "input": int(usage.get("prompt_tokens") or 0),
                     "output": int(usage.get("completion_tokens") or 0),
                     "cached": int((usage.get("prompt_tokens_details") or {})
                                   .get("cached_tokens") or 0)})
        # MEASURED: the pinned Gemini route refuses an assistant prefill ("the last message must be a
        # user or tool message"), so the second request repeats the prefix and asks again.
        messages = messages + [
            {"role": "assistant", "content": (reply["choices"][0].get("message") or {})
             .get("content") or ""},
            {"role": "user", "content": [{"type": "text", "text": "Повтори ответ."}]}]
    cost = api.cost()
    say("PROBE %s: provider %s, model %s, reasoning %s"
        % (model["id"], api.provider_resolved, api.model_resolved, model.get("reasoningEffort")))
    for row in rows:
        say("  request %d: input %d, output %d, cached %d"
            % (row["request"], row["input"], row["output"], row["cached"]))
    api.resolve_actual()
    cost = api.cost()
    say("  cost %s %s" % (cost.get("status"), cost.get("usd")))
    if not rows[-1]["cached"]:
        say("  CACHE none on the second request; a run with no hit by turn %d stops as no_cache"
            % CACHE_HITS_AFTER_TURN)
    return 0


def model_only_problems(task, run_dir):
    """Files of a `3d_to_drawing` run directory that are not the model; empty when it carries only it.

    INVARIANT: the agent of this direction gets the model and nothing else - no sheet raster, no
    fragment, no PDF - so a run directory that holds another file is refused as `invalid_input`
    instead of being judged by a sheet the agent was not supposed to see.
    History: docs/decisions/bench.md#methodology-v1
    """
    allowed = {os.path.basename(item) for item in task["inputs"]}
    # The instrument's own files of a fresh run: its config, its journal directory, the export
    # directory it creates and the temporary directory of the profile patch.
    allowed |= {"kompas-mcp.json", "journal", "tmp", "out", "verify"}
    return [name for name in sorted(os.listdir(run_dir))
            if name not in allowed and not name.startswith(".")]


def execute(task_id, repeat, base, occt, again=False, runner=RUNNER_DSH, model_id=None,
            showcase=False):
    """One attempt of the agent mode named by `runner`, judged by the task's own judge.

    INVARIANT: judge, audit, artifacts and the result shape are the SAME for both runners; only the
    agent loop, the identity and the cost fields differ, so two numbers stay comparable.
    """
    task = load_task(task_id)
    pending = pending_reason(task)
    if pending:
        raise SystemExit("bench: task %s is pending: %s" % (task_id, pending))
    if showcase and (runner != RUNNER_OPENROUTER or not model_id or repeat != 1 or again):
        raise SystemExit("bench: invalid showcase invocation")
    state = git_state()
    model, stamp, profile, version = None, None, None, None
    slot, demo = repeat, None
    if runner == RUNNER_OPENROUTER:
        _config, model = model_record(model_id)
        if not isinstance((task.get("limits") or {}).get("max_usd"), (int, float)):
            raise SystemExit("bench: task %s declares no limits.max_usd" % task_id)
        # INVARIANT: the sole scored attempt remains final. A release showcase is excluded from scoring.
        if showcase:
            release = product_version()
            slot = showcase_slot(task, model["id"], release)
        else:
            refusal = openrouter_repeat_refusal(task_id, model["id"])
            if refusal:
                say("REFUSE %s + %s %s" % (task_id, model["id"], refusal))
                return 2
        host = release_host()
    else:
        stamp = build_stamp()
        if not stamp:
            raise SystemExit("bench: no build stamp; build Release of this commit first")
        version, commit = stamp.split("+", 1)
        if commit != state["commit"]:
            say("REFUSE build stamp %s does not name HEAD %s" % (stamp, state["commit"][:12]))
            return 2
        host = ensure_host(base, stamp)
        profile = ensure_profile()
    result_dir, run_dir = result_paths(base, state["commit"], task_id, slot)
    if showcase:
        demo = {"release": release, "result_dir": result_dir}
        run_dir += "-" + uuid.uuid4().hex[:8]
    result_file = os.path.join(result_dir, "result.json")
    if os.path.isfile(result_file) and not again:
        say("SKIP %s repeat %d already has a result (%s)" % (task_id, repeat, result_file))
        return 0
    if not fresh_kompas():
        raise SystemExit("bench: KOMPAS or a product process survived the pre-run close")
    set_reference_path(task_id, task, base, occt)
    os.makedirs(run_dir, exist_ok=not showcase)
    config_path = os.path.join(run_dir, "kompas-mcp.json")
    write_config(run_dir, config_path)
    if profile:
        write_profile_patch(profile, os.path.join(host, "KompasMcp.Host.exe"), config_path, run_dir)
    prepared = set(task.get("prepared") or [])
    for item in task["inputs"]:
        source = prepared_path(base, task_id, item) if item in prepared else resolve(task_id, item)
        shutil.copy2(source, os.path.join(run_dir, os.path.basename(item)))
    # INVARIANT: the export's directory exists before the agent starts. MEASURED: a compared model has
    # no filesystem, so a save into a missing `out/` failed with `target_missing` after many calls; the
    # directory is the run's business, not the model's.
    os.makedirs(os.path.dirname(os.path.join(run_dir, task["export"].replace("/", os.sep))),
                exist_ok=True)
    # INVARIANT: the direction is measured on the model alone; anything else in the directory is a
    # refusal BEFORE the first call, not a run whose sheet the judge would then have to trust.
    if task.get("direction") == "3d_to_drawing":
        extra = model_only_problems(task, run_dir)
        if extra:
            say("REFUSE %s: invalid_input, the run directory is not the model alone: %s"
                % (task_id, ", ".join(extra)))
            return 2
    journal = os.path.join(run_dir, "journal.ndjson")
    started_utc = utc_now()
    say("RUN %s repeat %d %s dir %s"
        % (task_id, repeat, "stamp " + stamp if stamp else "release", run_dir))
    outcome = None
    if runner == RUNNER_OPENROUTER:
        outcome = run_openrouter(task, run_dir, journal, host, config_path, model, base,
                                 showcase=demo)
        if showcase and outcome.get("role") != SHOWCASE_ROLE:
            raise SystemExit("bench: showcase stopped before the first request: %s" % outcome["reason"])
        version = outcome["server_version"] or "unknown"
        code, elapsed = 0, outcome["elapsed"]
        say("SERVER serverInfo.version %s" % version)
    else:
        code, timed_out, elapsed = run_agent(task_id, task, run_dir, journal, PROFILE)
    fresh_kompas()
    parsed = parse_journal(journal)
    export = find_export(run_dir, task["export"])
    counts = parsed["counts"]
    calls_path = os.path.join(run_dir, "calls.jsonl")
    tokens = parsed["tokens"]
    if outcome is not None:
        # The loop's own rows are the call journal: no session transcript exists for a model that
        # has no harness, and the audit reads the same shape either way.
        written, timed = outcome["calls"], bool(outcome["calls"])
        agent = {"kind": RUNNER_OPENROUTER, "provider": model.get("provider"),
                 "model": str(model.get("displayName") or model["id"]), "model_id": model["id"],
                 "model_resolved": outcome.get("model_resolved"),
                 "provider_resolved": outcome.get("provider_resolved"),
                 "reasoning_effort": model.get("reasoningEffort")}
        calls_journal = {"source": "openrouter_loop", "transcript": None, "calls": written,
                         "timed": timed, "secret_redacted": False}
        tokens = dict(outcome.get("usage") or tokens)
    else:
        transcript = transcript_path(parsed["session"])
        unpacked = os.path.join(run_dir, "session.jsonl")
        if transcript and decompress_zstd(transcript, unpacked):
            written, timed, redacted = write_calls_jsonl(unpacked, calls_path, api_key())
            transcript_source = os.path.relpath(transcript, base)
            agent = agent_identity(unpacked)
        else:
            written, timed, redacted = 0, False, False
            transcript_source = None
            agent = agent_identity(None)
        # LIMIT: without the session transcript the audit gets the `--json` journal, which truncates
        # an answer longer than the stream's limit and carries no per-call time.
        calls_journal = {
            "source": "dsh_session_transcript" if written else "unavailable",
            "transcript": transcript_source,
            "calls": written,
            "timed": timed,
            "secret_redacted": redacted,
        }
    verify = None
    if outcome is not None:
        status, reason = outcome["status"], outcome["reason"]
        if status in ("completed", "limit") and export is not None:
            verify = judge(export, task, occt, host, run_dir)
            verdict, reason = verify.get("verdict"), verify.get("reason") or reason
            if verdict == "error":
                verdict = "fail" if reason == "no_export" else "error"
        else:
            verdict = {"completed": "fail", "timeout": "timeout",
                       "limit": "limit"}.get(status, "error")
    elif timed_out:
        verdict, reason = "timeout", "limit_seconds"
    elif parsed["final"] is None and code != 0:
        verdict, reason = "error", "dsh_exit_%s" % code
    elif counts["mcp_calls"] > task["limits"]["max_calls"]:
        verdict, reason = "limit", "max_calls"
    else:
        verify = judge(export, task, occt, host, run_dir)
        verdict, reason = verify.get("verdict"), verify.get("reason")
        if verdict == "error":
            verdict = "fail" if reason == "no_export" else "error"
    # The audit runs AFTER the judge: its false-success rows name a tool only where the judge named the
    # part, and the model's review is a file of the run directory.
    judge_path = os.path.join(run_dir, "judge.json")
    with open(judge_path, "w", encoding="utf-8") as handle:
        json.dump(verify if isinstance(verify, dict) else {}, handle, ensure_ascii=False, indent=2)
    audit = audit_run(calls_path, judge_path, os.path.join(run_dir, REVIEW_RELATIVE))
    artifacts = copy_artifacts(run_dir, result_dir, task, export, calls_path)
    if artifacts["calls"]:
        calls_journal.update(artifacts["calls"])
    audit_source = os.path.join(run_dir, "audit.json")
    if os.path.isfile(audit_source):
        os.makedirs(result_dir, exist_ok=True)
        shutil.copy2(audit_source, os.path.join(result_dir, "audit.json"))
        artifacts["copied"].append("audit.json")
    result = {
        "task": task_id,
        "repeat": repeat,
        "task_version": task.get("task_version"),
        # INVARIANT: an attempt carries the declared set it was made in, so the rating can prove two
        # results are comparable; the versions live in `bench/suite.json`, never in the run.
        "suite_version": suite_config().get("suite_version"),
        "methodology_version": suite_config().get("methodology_version"),
        "verdict": verdict,
        "reason": reason,
        "started_utc": started_utc,
        "elapsed_s": elapsed,
        "commit": state["commit"],
        "version": version,
        "tree_dirty": state["dirty"],
        "build_stamp": stamp,
        "host_sha256": sha256_of(os.path.join(host, "KompasMcp.Host.exe")),
        "dsh_pkg": dsh_pkg() if outcome is None else None,
        "agent": agent,
        "profile": PROFILE if outcome is None else None,
        "permission_mode": ("workspace-write" if outcome is None
                            else "no_shell_no_filesystem"),
        "limits": task["limits"],
        "calls": counts,
        "tokens": tokens,
        "agent_finished": (bool(parsed["final"]) if outcome is None
                           else outcome["status"] == "completed"),
        "export": artifacts["export"],
        "journal": artifacts["journal"],
        "calls_journal": calls_journal,
        "audit": audit,
        # The model's review as the audit parsed it: one field of the result, shown on the site.
        # History: docs/decisions/bench.md#methodology-v2
        "mcp_review": (audit or {}).get("review"),
        "artifacts_copied": artifacts["copied"],
        "verify": verify,
        # Relative to the bench base: the result is published, and `--backfill` resolves it against the
        # base it runs with. History: docs/decisions/bench.md#site
        "run_dir": os.path.relpath(run_dir, base),
    }
    if outcome is not None:
        # INVARIANT: only an ordinary attempt may count toward the ranking, even if a showcase scores higher.
        if showcase:
            result["role"] = SHOWCASE_ROLE
        result.update({
            "runner": RUNNER_OPENROUTER,
            "official": not showcase and outcome["status"] != "infrastructure_error",
            "status": outcome["status"],
            "mcp_version": version,
            "turns": outcome["turns"],
            "api_requests": outcome["api_requests"],
            "generations": outcome["generations"],
            "cost": outcome["cost"],
            "mcp_review_written": outcome["review"],
        })
    os.makedirs(result_dir, exist_ok=True)
    write_json_file(result_file, result, neutral_rules(base))
    # Anything the judge or the audit wrote into the evidence directory is neutralized too.
    neutralize_text_tree(result_dir, neutral_rules(base))
    say("RESULT %s repeat %d: %s calls=%d tokens=%s elapsed=%.1fs"
        % (task_id, repeat, verdict, counts["mcp_calls"], tokens.get("total"), elapsed))
    return 0


def run_reference_script(task, run_dir, host, script):
    """Run the task's own scenario against this run directory; returns (code, timed_out, elapsed).

    INVARIANT: the scenario gets the run directory and the Host copy and nothing else of the
    instrument; its stdout goes to `reference.log` inside the run, which the result keeps.
    """
    argv = [sys.executable, "-I", os.path.join(ROOT, script), run_dir, host]
    started = time.time()
    with open(os.path.join(run_dir, "reference.log"), "wb") as out:
        child = subprocess.Popen(argv, stdin=subprocess.DEVNULL, stdout=out,
                                 stderr=subprocess.STDOUT, cwd=run_dir)
        timed_out = False
        try:
            child.wait(timeout=task["limits"]["max_seconds"])
        except subprocess.TimeoutExpired:
            timed_out = True
            kill_tree(child.pid)
            try:
                child.wait(timeout=120)
            except subprocess.TimeoutExpired:
                pass
    return child.returncode, timed_out, round(time.time() - started, 2)


def calls_summary(calls_path):
    """Calls of a scenario journal: the count and the per-tool map, read from `kdrive`'s rows.

    LIMIT: a scripted run has no agent turns, so `tool_calls`, refusals, errors and texts stay None
    rather than a zero that would read like a measured value.
    """
    rows, by_tool, timed = 0, {}, True
    if os.path.isfile(calls_path):
        with open(calls_path, encoding="utf-8", errors="replace") as handle:
            for line in handle:
                line = line.strip()
                if not line.startswith("{"):
                    continue
                try:
                    record = json.loads(line)
                except ValueError:
                    continue
                rows += 1
                name = str(record.get("tool") or "")
                by_tool[name] = by_tool.get(name, 0) + 1
                if record.get("duration_ms") is None:
                    timed = False
    return {"mcp_calls": rows, "mcp_by_tool": by_tool, "tool_calls": None, "refused": None,
            "errors": None, "texts": None}, timed


def execute_reference(task_id, repeat, base, occt, again=False):
    """A scripted build of one task through the same Host and the same judge as an agent run.

    INVARIANT: the verdict is the task's own judge over the scenario's export, exactly as for an
    agent run; the scenario is never edited here. The result carries `role: reference` and an `agent`
    of kind `script`, so no reader can take it for a model measurement.
    History: docs/decisions/bench.md#reference-run
    """
    task = load_task(task_id)
    pending = pending_reason(task)
    if pending:
        say("REFUSE task %s is pending: %s" % (task_id, pending))
        return 2
    script = reference_script(task_id, task)
    if not script:
        say("REFUSE task %s declares no reference_script in its task.json" % task_id)
        return 2
    state = git_state()
    stamp = build_stamp()
    if not stamp:
        raise SystemExit("bench: no build stamp; build Release of this commit first")
    version, commit = stamp.split("+", 1)
    if commit != state["commit"]:
        say("REFUSE build stamp %s does not name HEAD %s" % (stamp, state["commit"][:12]))
        return 2
    result_dir, run_dir = result_paths(base, state["commit"], task_id, repeat, REFERENCE_ROLE)
    result_file = os.path.join(result_dir, "result.json")
    if os.path.isfile(result_file) and not again:
        say("SKIP %s reference repeat %d already has a result (%s)"
            % (task_id, repeat, result_file))
        return 0
    if not fresh_kompas():
        raise SystemExit("bench: KOMPAS or a product process survived the pre-run close")
    set_reference_path(task_id, task, base, occt)
    host = ensure_host(base, stamp)
    os.makedirs(run_dir, exist_ok=True)
    prepared = set(task.get("prepared") or [])
    for item in task["inputs"]:
        source = prepared_path(base, task_id, item) if item in prepared else resolve(task_id, item)
        shutil.copy2(source, os.path.join(run_dir, os.path.basename(item)))
    started_utc = utc_now()
    say("REFERENCE %s repeat %d stamp %s dir %s script %s"
        % (task_id, repeat, stamp, run_dir, script))
    code, timed_out, elapsed = run_reference_script(task, run_dir, host, script)
    fresh_kompas()
    # The scenario writes its own calls journal with paths inside it: neutralize BEFORE the hash is
    # taken and before the result copies the file, so the recorded sha256 names what is published.
    neutralize_text_tree(run_dir, neutral_rules(base))
    calls_path = os.path.join(run_dir, "calls.jsonl")
    counts, timed = calls_summary(calls_path)
    facts = {}
    if os.path.isfile(os.path.join(run_dir, "facts.json")):
        try:
            with open(os.path.join(run_dir, "facts.json"), encoding="utf-8") as handle:
                facts = json.load(handle)
        except ValueError:
            facts = {}
    export = find_export(run_dir, task["export"])
    verify = None
    if timed_out:
        verdict, reason = "timeout", "limit_seconds"
    elif code != 0:
        verdict, reason = "error", "reference_script_exit_%s" % code
    elif export is None:
        verdict, reason = "fail", "no_export"
    else:
        verify = judge(export, task, occt, host, run_dir)
        verdict, reason = verify.get("verdict"), verify.get("reason")
        if verdict == "error":
            verdict = "fail" if reason == "no_export" else "error"
    # The judge runs first, so the audit's table can name a part the script produced and the judge
    # failed; a reference run has no model and therefore no review file.
    judge_path = os.path.join(run_dir, "judge.json")
    with open(judge_path, "w", encoding="utf-8") as handle:
        json.dump(verify if isinstance(verify, dict) else {}, handle, ensure_ascii=False, indent=2)
    audit = audit_run(calls_path, judge_path)
    artifacts = copy_artifacts(run_dir, result_dir, task, export, calls_path)
    audit_source = os.path.join(run_dir, "audit.json")
    if os.path.isfile(audit_source):
        os.makedirs(result_dir, exist_ok=True)
        shutil.copy2(audit_source, os.path.join(result_dir, "audit.json"))
        artifacts["copied"].append("audit.json")
    log_path = os.path.join(run_dir, "reference.log")
    reference_log = None
    if os.path.isfile(log_path):
        os.makedirs(result_dir, exist_ok=True)
        shutil.copy2(log_path, os.path.join(result_dir, "reference.log"))
        artifacts["copied"].append("reference.log")
        reference_log = {"bytes": os.path.getsize(log_path), "sha256": sha256_of(log_path)}
    result = {
        "task": task_id,
        "repeat": repeat,
        "role": REFERENCE_ROLE,
        "task_version": task.get("task_version"),
        "verdict": verdict,
        "reason": reason,
        "started_utc": started_utc,
        "elapsed_s": elapsed,
        "commit": state["commit"],
        "version": version,
        "tree_dirty": state["dirty"],
        "build_stamp": stamp,
        "host_sha256": sha256_of(os.path.join(host, "KompasMcp.Host.exe")),
        "dsh_pkg": None,
        "agent": {"kind": "script", "script": script, "provider": None, "model": None},
        "profile": None,
        "permission_mode": None,
        "limits": task["limits"],
        "calls": counts,
        # Tokens are empty, not zero: no model read or wrote anything here.
        "tokens": {"input": None, "output": None, "cache_read": None, "cache_write": None,
                   "total": None},
        "agent_finished": code == 0 and not timed_out,
        "export": artifacts["export"],
        "journal": artifacts["journal"],
        "calls_journal": {"source": "kdrive_script", "transcript": None,
                          "calls": counts["mcp_calls"], "timed": timed},
        "reference_log": reference_log,
        "reference_facts": facts,
        "audit": audit,
        "artifacts_copied": artifacts["copied"],
        "verify": verify,
        "run_dir": os.path.relpath(run_dir, base),
    }
    os.makedirs(result_dir, exist_ok=True)
    write_json_file(result_file, result, neutral_rules(base))
    neutralize_text_tree(result_dir, neutral_rules(base))
    say("RESULT %s reference repeat %d: %s calls=%d elapsed=%.1fs"
        % (task_id, repeat, verdict, counts["mcp_calls"], elapsed))
    return 0


def backfill(result_dir):
    """Rebuild `calls.jsonl` and `audit.json` of a finished run from its dsh session transcript.

    WHY IT EXISTS: the journal locator once asked for `session-session-<id>` and wrote nothing; the
    run itself is valid, and its transcript is still on disk. Rewriting the result names the repair in
    `calls_journal.backfilled` instead of pretending the journal came from the run itself.
    """
    result_dir = os.path.abspath(result_dir)
    result_file = os.path.join(result_dir, "result.json")
    if not os.path.isfile(result_file):
        raise SystemExit("bench: no result.json at %s" % result_dir)
    with open(result_file, encoding="utf-8") as handle:
        result = json.load(handle)
    run_dir = result.get("run_dir") or ""
    if run_dir and not os.path.isabs(run_dir):
        run_dir = os.path.join(BASE_ACTIVE or ROOT, run_dir)
    journal = os.path.join(run_dir, "journal.ndjson")
    parsed = parse_journal(journal)
    transcript = transcript_path(parsed["session"])
    unpacked = os.path.join(run_dir, "session.jsonl")
    calls_path = os.path.join(run_dir, "calls.jsonl")
    if not transcript or not decompress_zstd(transcript, unpacked):
        raise SystemExit("bench: no session transcript for %s" % result_dir)
    written, timed, redacted = write_calls_jsonl(unpacked, calls_path, api_key())
    agent = agent_identity(unpacked)
    audit = audit_run(calls_path)
    shutil.copy2(calls_path, os.path.join(result_dir, "calls.jsonl"))
    audit_source = os.path.join(run_dir, "audit.json")
    if os.path.isfile(audit_source):
        shutil.copy2(audit_source, os.path.join(result_dir, "audit.json"))
    result["calls_journal"] = {"source": "dsh_session_transcript",
                               "transcript": os.path.relpath(transcript, BASE_ACTIVE or ROOT),
                               "calls": written, "timed": timed, "secret_redacted": redacted,
                               "backfilled": True,
                               "bytes": os.path.getsize(calls_path),
                               "sha256": sha256_of(calls_path)}
    result["audit"] = audit
    result["agent"] = agent
    write_json_file(result_file, result, neutral_rules(BASE_ACTIVE))
    neutralize_text_tree(result_dir, neutral_rules(BASE_ACTIVE))
    say("BACKFILL %s calls=%d audit=%s agent=%s/%s" % (
        result_dir, written, (audit or {}).get("candidates"), agent["provider"], agent["model"]))
    return 0


def rejudge(result_dir, base, occt, copy=False):
    """Judge a finished run again from its OWN export, leaving the agent's run untouched.

    WHY IT EXISTS: `error` means the instrument failed, and the export is still on disk. A judge fixed
    afterwards can then name the true verdict of THAT run instead of spending another run; the result
    keeps the previous verdict in `rejudged`, so the repair is visible rather than silent.

    INVARIANT: with `copy` the new judgement goes to `rejudged.json` and `result.json` stays exactly
    as recorded - the recorded file is evidence, and a rule learned later must not rewrite it. The
    site reads `rejudged.json` in preference to `result.json` when both exist.
    """
    result_dir = os.path.abspath(result_dir)
    result_file = os.path.join(result_dir, "result.json")
    if not os.path.isfile(result_file):
        raise SystemExit("bench: no result.json at %s" % result_dir)
    with open(result_file, encoding="utf-8") as handle:
        result = json.load(handle)
    task_id = result["task"]
    task = load_task(task_id)
    export = os.path.join(result_dir, os.path.basename(task["export"]))
    if not os.path.isfile(export):
        raise SystemExit("bench: no export %s in %s" % (task["export"], result_dir))
    host = None
    scratch = None
    if task["verify"]["kind"] == "geom":
        task["_reference_path"] = reference_path(task_id, task, base, occt)
    else:
        stamp = build_stamp()
        host = ensure_host(base, stamp) if stamp else None
        # INVARIANT: the Host's own config and journal of a rejudge go OUTSIDE the result directory:
        # that directory is evidence, and a reader of the result must not find instrument scratch there.
        scratch = os.path.join(base, "rejudge", os.path.basename(result_dir))
        os.makedirs(scratch, exist_ok=True)
    geom_out = export + ".rejudged.geom" if copy else None
    verify = judge(export, task, occt, host, result_dir, scratch, geom_out)
    previous = {"from_verdict": result.get("verdict"), "from_reason": result.get("reason"),
                "from_detail": (result.get("verify") or {}).get("reason"), "utc": utc_now()}
    result["verdict"] = verify.get("verdict")
    result["reason"] = verify.get("reason")
    result["verify"] = verify
    result.setdefault("rejudged", []).append(previous)
    target = os.path.join(result_dir, "rejudged.json") if copy else result_file
    write_json_file(target, result, neutral_rules(base))
    if copy:
        # INVARIANT: the report of the recalculation is neutralized like any published artifact, while
        # the recorded result and its own report stay exactly as they were - only the new files change.
        if geom_out and os.path.isdir(geom_out):
            neutralize_text_tree(geom_out, neutral_rules(base))
        say("REJUDGE %s: %s -> %s, written to %s"
            % (result_dir, previous["from_verdict"], result["verdict"],
               os.path.basename(target)))
        return 0
    neutralize_text_tree(result_dir, neutral_rules(base))
    say("REJUDGE %s: %s -> %s" % (result_dir, previous["from_verdict"], result["verdict"]))
    return 0


def sheet_preview(result_dir, base):
    """The sheet picture of a FINISHED attempt, exported without judging it again.

    WHY IT EXISTS: attempts recorded before the instrument exported a sheet picture still have their
    `.cdw` on disk, and the site can show the drawing the judge read instead of "no picture".
    INVARIANT: only `sheet.png` is added to the attempt; `result.json` and `rejudged.json` are read,
    never rewritten, so this is not `--rejudge`.
    """
    result_dir = os.path.abspath(result_dir)
    result_file = os.path.join(result_dir, "result.json")
    if not os.path.isfile(result_file):
        raise SystemExit("bench: no result.json at %s" % result_dir)
    with open(result_file, encoding="utf-8") as handle:
        result = json.load(handle)
    task = load_task(result["task"])
    drawing = os.path.join(result_dir, os.path.basename(task["export"]))
    if not os.path.isfile(drawing):
        raise SystemExit("bench: no export %s in %s" % (task["export"], result_dir))
    stamp = build_stamp()
    host = ensure_host(base, stamp) if stamp else None
    if not host:
        raise SystemExit("bench: --sheet-preview needs a stamped Release build at %s" % BUILD)
    # INVARIANT: the Host's config and journal go OUTSIDE the attempt directory - it is evidence.
    day = os.path.basename(os.path.dirname(os.path.dirname(result_dir)))
    scratch = os.path.join(base, "sheet-preview", day, result["task"], str(result.get("repeat")))
    os.makedirs(scratch, exist_ok=True)
    config = os.path.join(scratch, "kompas-mcp.json")
    write_config(result_dir, config, journal_root=scratch)
    client = None
    preview = {}
    try:
        client = smoke_client(host, config)
        mcp_call(client, "kompas_acquire_session", {})
        application = mcp_must("connect", mcp_call(client, "kompas_connect", {
            "mode": "launch", "make_visible": False}))
        preview = preview_attempt_sheet(client, application.get("application_id"), result_dir,
                                        drawing)
        mcp_call(client, "kompas_release_session", {})
    finally:
        if client is not None:
            client.close()
    if not preview.get("path"):
        raise SystemExit("bench: %s" % (preview.get("note") or "the sheet preview failed"))
    say("SHEET %s: %s" % (os.path.relpath(result_dir, RESULTS), preview["path"]))
    return 0


def results_of(day_dir):
    found = []
    if not os.path.isdir(day_dir):
        return found
    for task in sorted(os.listdir(day_dir)):
        task_dir_path = os.path.join(day_dir, task)
        if not os.path.isdir(task_dir_path):
            continue
        for repeat in sorted(os.listdir(task_dir_path)):
            path = os.path.join(task_dir_path, repeat, "result.json")
            if os.path.isfile(path):
                with open(path, encoding="utf-8") as handle:
                    row = json.load(handle)
                    if row.get("role") != SHOWCASE_ROLE:
                        found.append(row)
    return found


# INVARIANT: the published 3D metric is computed from the judge's own `volume` and `symdiff` rows and
# from nothing else; a measurement that cannot be trusted is N/A with a code, never a zero.
# DOC: docs/decisions/bench.md#iou - the formula, the inequality and the meaning of every code.
# TEST: `--self-test` holds the formula, its bounds and every code without KOMPAS and without OCCT;
# the geometric half is `geom-verify.py --self-test`.
# History: docs/decisions/bench.md#iou
IOU_NA_CODES = ("no_export", "no_solid", "not_3d", "no_measurement", "symdiff_inconclusive",
                "not_numeric", "volume_inequality", "zero_union")
# MEASURED: |Vr-Va| <= Vd <= Vr+Va holds exactly in real arithmetic, and the three numbers come from
# one kernel on one pair of solids, so this relative bound covers its rounding, not a disagreement.
IOU_TOLERANCE = 1e-6


def iou(verify):
    """Volumetric IoU of one run in percent, or `percent: None` with one code of `IOU_NA_CODES`.

    Vd is read from the `model` field of the `symdiff` row, where it is the difference by
    construction (that row's `reference` is the constant 0); Vr and Va are the `volume` row.
    """
    # INVARIANT: `verify` is None when the judge never ran (time limit, call limit, the agent died),
    # which is `no_measurement` and not a missing export: the export may exist and stay unjudged.
    if verify is None:
        return {"percent": None, "reason": "no_measurement"}
    verify = verify or {}
    rows = {entry.get("id"): entry for entry in verify.get("rows") or []}
    refused = verify.get("reason")

    def missing(code):
        return {"percent": None, "reason": code}

    # INVARIANT: a 2D task has a drawing verdict, not a body, so its IoU is `not_3d` and not a failure
    # of measurement. The verify block itself names which judge ran.
    if verify.get("items"):
        return missing("not_3d")
    difference = rows.get("symdiff")
    if (difference or {}).get("status") == "inconclusive" or refused == "symdiff":
        return missing("symdiff_inconclusive")
    if refused in ("no_solid", "no_shape", "file_empty", "file_not_read", "model_not_readable"):
        return missing("no_solid")
    if refused == "file_missing":
        return missing("no_export")
    volume = rows.get("volume")
    if volume is None:
        return missing("no_measurement" if refused or rows else "no_export")
    if difference is None:
        return missing("symdiff_inconclusive")
    if refused:
        return missing("no_measurement")
    numbers = [volume.get("reference"), volume.get("model"), difference.get("model")]
    if not all(isinstance(value, (int, float)) and not isinstance(value, bool)
               and math.isfinite(value) and value >= 0.0 for value in numbers):
        return missing("not_numeric")
    reference, model, symmetric = numbers
    scale = reference + model
    if not (abs(reference - model) - IOU_TOLERANCE * scale <= symmetric
            <= scale + IOU_TOLERANCE * scale):
        return missing("volume_inequality")
    union = scale + symmetric
    if union <= 0.0:
        return missing("zero_union")
    # The subtraction can land a hair below zero for two disjoint solids, where Vd is Vr+Va.
    return {"percent": 100.0 * max(0.0, scale - symmetric) / union, "reason": None}


def drawing_score(verify):
    """The drawing judge's score in points out of 100, or None for a run it did not score.

    Two judges are recorded: `drawing-score-v1` answers `score_100`, the older 2D judge answers `score`
    as a share plus its item counters. INVARIANT: only a judge's OWN fields count, so a body judge (with
    `rows`) is never read as a drawing score and the old `N/A not_3d` case does not turn into a number.
    History: docs/decisions/bench.md#drawing-score-v1
    """
    if not isinstance(verify, dict):
        return None
    score = verify.get("score_100")
    if isinstance(score, (int, float)) and not isinstance(score, bool):
        return round(float(score), 2) if math.isfinite(score) else None
    share = verify.get("score")
    counted = isinstance(verify.get("items_passed"), int) and isinstance(verify.get("items_total"), int)
    if counted and isinstance(share, (int, float)) and not isinstance(share, bool):
        return round(float(share) * 100.0, 2) if math.isfinite(share) else None
    return None


def summarize(day_dir):
    """Summarize ordinary agent attempts, excluding demonstrations and scripted references."""
    rows = results_of(day_dir)
    if not rows:
        return None
    tasks, measured = {}, {}
    drawing = {}
    for row in rows:
        group = tasks.setdefault(row["task"], {"runs": 0, "pass": 0, "fail": 0, "partial": 0,
                                               "error": 0, "timeout": 0, "limit": 0,
                                               "calls": 0, "tokens": 0, "seconds": 0.0})
        group["runs"] += 1
        group[row["verdict"]] = group.get(row["verdict"], 0) + 1
        group["calls"] += row["calls"]["mcp_calls"]
        group["tokens"] += row["tokens"]["total"]
        group["seconds"] += row["elapsed_s"]
        value = iou(row.get("verify"))
        row["_iou"] = value
        bucket = measured.setdefault(row["task"], [])
        bucket.append(value["percent"] if value["percent"] is not None else value["reason"])
        # A DRAWING task is judged by its own score, not by a body: `score_100` is the drawing judge's
        # field, so the summary names the drawing score instead of "IoU mean -".
        # History: docs/decisions/bench.md#drawing-score-v1
        score = drawing_score(row.get("verify"))
        row["_drawing"] = score
        if score is not None:
            verdict = (row.get("verify") or {}).get("verdict") or row.get("verdict")
            drawing.setdefault(row["task"], []).append((score, str(verdict)))
    for name, group in tasks.items():
        # INVARIANT: the mean is taken over measured runs only, and the count of N/A stays visible; a
        # run without a trustworthy measurement does not enter the number and is never counted as 0.
        numbers = [value for value in measured[name] if isinstance(value, float)]
        group["iou"] = {
            "measured": len(numbers),
            "na": len(measured[name]) - len(numbers),
            "mean": round(sum(numbers) / len(numbers), 4) if numbers else None,
            "na_codes": sorted(str(value) for value in measured[name] if not isinstance(value, float)),
        }
        scored = drawing.get(name) or []
        if scored:
            group["drawing"] = {
                "measured": len(scored),
                "mean": round(sum(value for value, _ in scored) / len(scored), 2),
                "verdicts": sorted({verdict for _, verdict in scored}),
            }
    agents = {}
    for row in rows:
        agent = row.get("agent") or {}
        key = (agent.get("provider") or "unknown", agent.get("model") or "unknown")
        entry = agents.setdefault(key, {"provider": key[0], "model": key[1], "runs": 0})
        entry["runs"] += 1
    summary = {"generated_utc": utc_now(), "runs": len(rows), "tasks": tasks,
               "agents": [agents[key] for key in sorted(agents)],
               "pass_rate": round(sum(1 for row in rows if row["verdict"] == "pass") / len(rows), 3),
               "total_tokens": sum(row["tokens"]["total"] for row in rows),
               "total_seconds": round(sum(row["elapsed_s"] for row in rows), 1),
               "audit": {
                   "runs": sum(1 for row in rows if isinstance(row.get("audit"), dict)
                               and "candidates" in row["audit"]),
                   "candidates": sum(int((row.get("audit") or {}).get("candidates") or 0)
                                     for row in rows),
               }}
    write_json_file(os.path.join(day_dir, "summary.json"), summary, neutral_rules(BASE_ACTIVE))
    lines = ["# bench summary " + os.path.basename(day_dir), "",
             "runs: %d; pass rate: %.3f; tokens: %d; seconds: %.1f"
             % (summary["runs"], summary["pass_rate"], summary["total_tokens"],
                summary["total_seconds"]),
             "agent: " + ", ".join("%s/%s (%d)" % (item["provider"], item["model"], item["runs"])
                                   for item in summary["agents"]), "",
             "audit: runs audited %d, defect candidates %d"
             % (summary["audit"]["runs"], summary["audit"]["candidates"]), ""]
    # The IoU table lists the tasks whose judgement is a body; a drawing task has its own table below,
    # where a "-" would read as a missing measurement. History: docs/decisions/bench.md#drawing-score-v1
    body_tasks = [name for name in sorted(tasks) if not tasks[name].get("drawing")]
    if body_tasks:
        lines += ["| task | runs | pass | fail | partial | error | timeout | limit | calls | tokens | s |"
                  " IoU mean (n) |",
                  "|---|---|---|---|---|---|---|---|---|---|---|---|"]
        for name in body_tasks:
            group = tasks[name]
            lines.append("| %s | %d | %d | %d | %d | %d | %d | %d | %d | %d | %.1f | %s |" % (
                name, group["runs"], group.get("pass", 0), group.get("fail", 0),
                group.get("partial", 0), group.get("error", 0), group.get("timeout", 0),
                group.get("limit", 0), group["calls"], group["tokens"], group["seconds"],
                "-" if group["iou"]["mean"] is None
                else "%.4f (%d)" % (group["iou"]["mean"], group["iou"]["measured"])))
    scored_tasks = [name for name in sorted(tasks) if tasks[name].get("drawing")]
    if scored_tasks:
        lines += ["", "| task | runs | Оценка чертежа, среднее (n) | вердикты |",
                  "|---|---|---|---|"]
        for name in scored_tasks:
            group = tasks[name]["drawing"]
            lines.append("| %s | %d | %.2f (%d) | %s |" % (
                name, tasks[name]["runs"], group["mean"], group["measured"],
                ", ".join(group["verdicts"])))
    lines += ["", "| task | repeat | verdict | calls | tokens | s | agent | мера |",
              "|---|---|---|---|---|---|---|---|"]
    for row in sorted(rows, key=lambda item: (item["task"], item["repeat"])):
        agent = row.get("agent") or {}
        lines.append("| %s | %s | %s | %d | %d | %.1f | %s/%s | %s |" % (
            row["task"], row["repeat"], row["verdict"], row["calls"]["mcp_calls"],
            row["tokens"]["total"], row["elapsed_s"],
            agent.get("provider") or "unknown", agent.get("model") or "unknown",
            "Оценка чертежа %.2f (%s)" % (row["_drawing"], row["verdict"])
            if row.get("_drawing") is not None
            else "%.4f" % row["_iou"]["percent"] if row["_iou"]["percent"] is not None
            else "N/A " + str(row["_iou"]["reason"])))
    with open(os.path.join(day_dir, "summary.md"), "w", encoding="utf-8", newline="\n") as handle:
        handle.write("\n".join(lines) + "\n")
    return summary


def self_test():
    """No KOMPAS, no API: task schemas, the journal parser and the verdict mapping on samples."""
    checks, failures = [], []

    def check(ok, detail):
        say(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)
        if not ok:
            failures.append(detail)

    ids = task_ids()
    check(bool(ids), "tasks found: %s" % ", ".join(ids) or "none")
    for task_id in ids:
        task = load_task(task_id)
        problems = task_problems(task_id, task)
        check(not problems, "%s schema%s" % (task_id, "" if not problems
                                             else ": " + "; ".join(problems)))
        text = prompt_text(task_id, task)
        check(all(os.path.basename(item) in text for item in task["inputs"]),
              "%s prompt names every input" % task_id)
        check(task["export"] in text, "%s prompt names the export" % task_id)

    if ids:
        # INVARIANT: `publish` names the source and the licence of a published task; the site shows
        # both strings as they are, so a half-filled block must be refused here, not on the site.
        sample_task = load_task(ids[0])
        broken = json.loads(json.dumps(sample_task))
        broken["publish"] = {"source": "s"}
        check(any("publish.license" in item for item in task_problems(ids[0], broken)),
              "publish without license is refused")
        clean = json.loads(json.dumps(sample_task))
        clean.pop("publish", None)
        check(not task_problems(ids[0], clean), "a task without publish stays valid")
        # TEST: `pending` is a valid schema state that no caller may run: the reason is the task's own.
        pending = json.loads(json.dumps(clean))
        pending["reference"] = {"kind": "pending", "why": "the reference is built later"}
        check(not task_problems(ids[0], pending), "a pending reference stays a valid schema")
        check(pending_reason(pending) == "the reference is built later",
              "a pending task names why it cannot run")
        pending_verify = json.loads(json.dumps(clean))
        pending_verify["verify"] = {"kind": "pending", "why": "the tolerance is set with the reference"}
        check(pending_reason(pending_verify) == "the tolerance is set with the reference",
              "a pending judge names why it cannot run")
        # TEST: a STEP that already declares millimetres may forbid the rewrite; a rewritten copy of
        # the same solid makes the coincidence booleans of the pair fail (docs/decisions/bench.md#iou).
        if "tsilindr-3d" in ids:
            mm_task = load_task("tsilindr-3d")
            expected = resolve("tsilindr-3d", mm_task["reference"]["path"])
            check(reference_path("tsilindr-3d", mm_task, os.getcwd(), None) == expected,
                  "reexport false judges the declared millimetre STEP as it is")

    sample = [
        {"type": "session", "sessionId": "s", "cwd": "."},
        {"type": "tool_call", "callId": "1", "tool": "mcp__kompas__kompas_create_document",
         "input": {}},
        {"type": "tool_result", "callId": "1", "status": "completed", "result": "{}"},
        {"type": "tool_call", "callId": "2", "tool": "mcp__kompas__kompas_extrude",
         "input": {}},
        {"type": "tool_result", "callId": "2", "status": "error", "result": "\"isError\":true"},
        {"type": "tool_call", "callId": "3", "tool": "pwsh", "input": {}},
        {"type": "tool_result", "callId": "3", "status": "completed", "result": "ok"},
        {"type": "status", "phase": "step_end",
         "usage": {"inputTokens": 100, "outputTokens": 20, "cacheReadTokens": 5,
                   "cacheWriteTokens": 0, "totalTokens": 120}},
        {"type": "status", "phase": "step_end", "usage": {"inputTokens": 50, "outputTokens": 10}},
        {"type": "final", "sessionId": "s", "reason": {"kind": "completed"}, "text": "готово"},
    ]
    import tempfile
    with tempfile.TemporaryDirectory(prefix="bench-selftest-") as temp:
        path = os.path.join(temp, "journal.ndjson")
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            for event in sample:
                handle.write(json.dumps(event, ensure_ascii=False) + "\n")
        parsed = parse_journal(path)
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write("")
        empty = parse_journal(path)
    counts, tokens = parsed["counts"], parsed["tokens"]
    check(counts["mcp_calls"] == 2, "mcp calls counted: %d" % counts["mcp_calls"])
    check(counts["mcp_by_tool"].get("mcp__kompas__kompas_extrude") == 1, "calls by tool")
    check(counts["refused"] == 1 and counts["errors"] == 1, "refusals and errors counted")
    check(tokens["input"] == 150 and tokens["output"] == 30 and tokens["total"] == 180,
          "tokens summed: %s" % tokens)
    check(parsed["final"] is not None, "final event found")

    events = [
        {"type": "tool/call", "time": 1000000,
         "data": {"callId": "a", "name": "mcp__kompas__kompas_health",
                  "arguments": '{"detail": "minimal"}'}},
        {"type": "tool/result", "time": 1000400,
         "data": {"message": {"toolCallId": "a", "isError": False, "content": [
             {"type": "text", "text": 'kompas_health: succeeded | verified: none\n{"status": "succeeded"}'}]}}},
        {"type": "tool/call", "time": 1001000,
         "data": {"callId": "b", "name": "pwsh", "arguments": "{}"}},
    ]
    with tempfile.TemporaryDirectory(prefix="bench-calls-") as temp:
        transcript = os.path.join(temp, "session.jsonl")
        target = os.path.join(temp, "calls.jsonl")
        with open(transcript, "w", encoding="utf-8", newline="\n") as handle:
            for event in events:
                handle.write(json.dumps(event, ensure_ascii=False) + "\n")
        written, timed, redacted = write_calls_jsonl(transcript, target, secret="secret-key")
        rows = [json.loads(line) for line in open(target, encoding="utf-8")]
    check(written == 1 and rows[0]["tool"] == "kompas_health", "calls journal keeps MCP calls")
    check(rows[0]["duration_ms"] == 400 and timed, "calls journal carries the call's duration")
    check((rows[0]["structured"] or {}).get("status") == "succeeded",
          "calls journal carries the response envelope")
    check(not redacted, "calls journal does not redact when the key is absent")

    # INVARIANT: a published artifact carries no path of this machine, in any doubling of the backslash.
    # The sample is ASSEMBLED from parts for the same reason the guard builds its patterns that way: a
    # literal path in this file would itself be the leak the rule forbids.
    personal = "C:" + os.sep + os.path.join("Users", "someone")
    raw = ("open " + os.path.join(personal, "KompasMCP", "sandbox", "a.m3d") + " then "
           + personal.replace(os.sep, os.sep * 2) + os.sep * 2 + "AppData")
    neutral = de_personalize(raw)
    check("\\Users" not in neutral and neutral.count("<home>") == 2,
          "personal root replaced in raw and escaped form")
    check(de_personalize(neutral) == neutral, "neutral text is left alone")
    with tempfile.TemporaryDirectory(prefix="bench-neutral-") as temp:
        text_file = os.path.join(temp, "calls.jsonl")
        with open(text_file, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(json.dumps({"path": "C:" + os.sep + os.path.join("Projects", "app", "a.m3d")},
                                    ensure_ascii=False) + "\n")
        binary = os.path.join(temp, "model.step")
        sample_bytes = (personal + os.sep + "model").encode("utf-8")
        with open(binary, "wb") as handle:
            handle.write(sample_bytes)
        rewritten = neutralize_file(text_file)
        skipped = neutralize_file(binary)
        with open(text_file, encoding="utf-8") as handle:
            written = handle.read()
        with open(binary, "rb") as handle:
            untouched = handle.read()
    check(rewritten is True and "<projects>" in written, "text artifact is rewritten at write time")
    check(skipped is None and untouched == sample_bytes,
          "binary artifact is never rewritten")

    identity_events = [
        {"type": "request/header",
         "data": {"header": {"config": {"provider": "deepseek-official",
                                        "model": "deepseek-flash"}}}},
        {"type": "request/context", "data": {"provider": "other", "model": "other"}},
    ]
    with tempfile.TemporaryDirectory(prefix="bench-agent-") as temp:
        path = os.path.join(temp, "session.jsonl")
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            for event in identity_events:
                handle.write(json.dumps(event, ensure_ascii=False) + "\n")
        identity = agent_identity(path)
        missing = agent_identity(os.path.join(temp, "absent.jsonl"))
    check(identity["provider"] == "deepseek-official" and identity["model"] == "deepseek-flash",
          "agent identity is read from the session header")
    check(missing["provider"] == "unknown" and missing["source"] == "unavailable",
          "agent identity is unknown without a session")

    drawing_task = {"verify": {"sheet": "a2", "orientation": "landscape", "scale": 1,
                               "views": {"base": 1, "sections": 3},
                               "dimensions": [63.5, 76.2],
                               "title": {"name": "Корпус", "material": "Алюминиевый сплав"},
                               "technical_demand": ["Неуказанные радиусы 2,54"]}}
    complete = {"sheet": {"format": "a2", "orientation": "landscape"},
                "views": [{"kind": None, "scale": 1.0, "source_path": "model.m3d"},
                          {"kind": "cut", "scale": 1.0}, {"kind": "cut", "scale": 1.0},
                          {"kind": "section", "scale": 1.0}],
                "dimensions": [{"nominal_mm": 63.5}, {"nominal_mm": 76.24}],
                "cells": [{"read_back": "Корпус"}, {"read_back": "Алюминиевый сплав"}],
                "technical_demand": {"text": "2. Неуказанные радиусы 2,54 мм."}}
    items, coverage = drawing_items(drawing_task, complete)
    check(all(item["passed"] for item in items) and coverage["matched"] == 2,
          "2D scoring passes a complete reading")
    system_view = json.loads(json.dumps(complete))
    system_view["views"].append({"view_type": "vt_System", "scale": 1.0})
    items, _coverage = drawing_items(drawing_task, system_view)
    check(all(item["passed"] for item in items),
          "a system view at 1:1 does not fail the views' scale")
    partial_reading = json.loads(json.dumps(complete))
    partial_reading["sheet"]["format"] = "a3"
    partial_reading["dimensions"] = [{"nominal_mm": 63.5}]
    partial_reading["views"] = partial_reading["views"][:2]
    items, coverage = drawing_items(drawing_task, partial_reading)
    check([item["id"] for item in items if not item["passed"]]
          == ["sheet_format", "views_sections", "dimensions"] and coverage["missing"] == [76.2],
          "2D scoring names every failed item")

    # TEST: drawing score v1 - a complete self-made drawing, an empty sheet, doubled numbers, an extra
    # view, the decimal comma and the critical errors. History: docs/decisions/bench.md#drawing-score-v1
    score_task = {"id": "korpus-3d-to-2d",
                  "verify": {"kind": "drawing_score", "score_version": 1, "sheet": "a2",
                             "orientation": "landscape", "scale": 1.0,
                             "views": {"base": 1, "base_projection": "#Сверху",
                                       "sections": [{"letter": "А", "angle_deg": 0},
                                                    {"letter": "Б", "angle_deg": 90},
                                                    {"letter": "В", "angle_deg": 30}]},
                             "dimensions": [63.5, 76.2],
                             "title": {"name": "Корпус", "material": "Алюминиевый сплав"},
                             "technical_demand": ["Неуказанные радиусы 2,54"],
                             "critical": ["no_export", "no_model_view", "foreign_model"]}}

    def score_view(number, name, kind, size, projection=None, source="korpus_meh.m3d"):
        return {"number": number, "name": name,
                "view_type": "vt_Section" if kind else "vt_Arbitrary", "kind": kind,
                "scale": 1.0, "source_path": source, "projection_name": projection,
                "gabarit_min": [0.0, 0.0], "gabarit_max": [size[0], size[1]]}

    def score_reading():
        half = 50.0
        return {
            "sheet": {"format": "a2", "orientation": "landscape"},
            "model": {"name": "korpus_meh.m3d", "size_mm": [101.6, 101.6, 63.5]},
            "views": [{"number": 0, "view_type": "vt_System", "scale": 1.0},
                      score_view(1, "Сверху", None, (101.6, 101.6), "#Сверху"),
                      score_view(2, "Разрез А-А", "cut", (101.6, 63.5)),
                      score_view(3, "Разрез Б-Б", "cut", (63.5, 101.6)),
                      score_view(4, "Разрез В-В", "cut", (101.6, 63.5))],
            "sections": [
                {"number": 2, "letter": "А", "kind": "cut", "trace_view": [-half, 0, half, 0]},
                {"number": 3, "letter": "Б", "kind": "cut", "trace_view": [0, half, 0, -half]},
                {"number": 4, "letter": "В", "kind": "cut",
                 "trace_view": [-half * math.cos(math.radians(30)),
                                -half * math.sin(math.radians(30)),
                                half * math.cos(math.radians(30)),
                                half * math.sin(math.radians(30))]}],
            "dimensions": [{"nominal_mm": 63.5}, {"nominal_mm": 76.2}],
            "cells": [{"read_back": "Корпус"}, {"read_back": "Алюминиевый сплав"}],
            "technical_demand": {"text": "2. Неуказанные радиусы 2.54 мм."},
        }

    def score_of(reading):
        checks, criteria, coverage, critical = drawing_score_items(score_task, reading)
        total = round(sum(check["points"] for check in checks), 1)
        passed = total >= DRAWING_SCORE_PASS and not critical
        return {"total": total, "pass": passed, "criteria": criteria, "critical": critical,
                "checks": checks, "coverage": coverage}

    full = score_of(score_reading())
    check(full["total"] == 100.0 and full["pass"] and not full["critical"],
          "drawing score of a complete drawing is 100 and pass (got %r)" % full["total"])
    check(all(row["points"] == row["weight"] for row in full["criteria"]),
          "every criterion of a complete drawing takes its whole weight")
    front = score_reading()
    front["views"][1]["gabarit_max"] = [101.6, 63.5]
    orientation = [check_row for check_row in score_of(front)["checks"]
                   if check_row["id"] == "base_orientation"][0]
    check(not orientation["passed"],
          "a base view of another orientation fails the orientation check")
    scaled = score_reading()
    scaled["views"][1]["scale"] = 0.5
    check(score_of(scaled)["total"] < full["total"], "a view at another scale loses points")
    empty = score_of({"sheet": {"format": "a2", "orientation": "landscape"}, "views": [],
                      "sections": [], "dimensions": [], "cells": [],
                      "technical_demand": {"text": ""}})
    check(empty["total"] == 0.0 and "no_model_view" in empty["critical"] and not empty["pass"],
          "an empty sheet scores 0 with a critical error (got %r)" % empty["total"])
    doubled = score_reading()
    doubled["dimensions"] = doubled["dimensions"] + doubled["dimensions"]
    check(score_of(doubled)["total"] == full["total"],
          "doubled dimensions do not raise the score")
    extra = score_reading()
    extra["views"].append(score_view(5, "Сверху 2", None, (101.6, 101.6), "#Сверху"))
    check(score_of(extra)["total"] == full["total"],
          "an extra view of the same model does not change the score")
    comma = [check_row for check_row in full["checks"]
             if check_row["id"] == "technical_demand_lines"][0]
    check(comma["passed"], "the decimal comma and the dot are the same number (TT 2,54 vs 2.54)")
    foreign = score_reading()
    foreign["views"][1]["source_path"] = "other_model.m3d"
    foreign_score = score_of(foreign)
    check("foreign_model" in foreign_score["critical"] and not foreign_score["pass"],
          "a view of another model is a critical error")
    shifted = score_reading()
    shifted["sections"][0]["trace_view"] = [-50.0, -40.0, 50.0, -40.0]
    shifted_score = score_of(shifted)
    position = [check_row for check_row in shifted_score["checks"]
                if check_row["id"] == "sections_position"][0]
    check(not position["passed"] and position["points"] < position["possible"]
          and "А" in str(position["read"]),
          "a cutting plane away from the axis fails the position check: %s" % position["read"])
    short = score_reading()
    short["dimensions"] = [{"nominal_mm": 63.5}]
    coverage = score_of(short)["coverage"]
    check(coverage["missing"] == [76.2] and coverage["wrong"] == [],
          "a missing number is named as missing, not as wrong")
    odd = score_reading()
    odd["dimensions"] = odd["dimensions"] + [{"nominal_mm": 12.0}]
    check(score_of(odd)["coverage"]["wrong"] == [12.0],
          "a number that is not in the list is named as wrong")

    # INVARIANT: the run directory of a 3d_to_drawing run holds the model and the instrument's files.
    with tempfile.TemporaryDirectory(prefix="bench-model-only-") as temp:
        for name in ("korpus_meh.m3d", "kompas-mcp.json"):
            open(os.path.join(temp, name), "w").close()
        for name in ("out", "journal", "tmp"):
            os.makedirs(os.path.join(temp, name))
        clean_extra = model_only_problems({"inputs": ["korpus_meh.m3d"]}, temp)
        open(os.path.join(temp, "korpus_meh_drawing.png"), "w").close()
        dirty_extra = model_only_problems({"inputs": ["korpus_meh.m3d"]}, temp)
    check(clean_extra == [], "the model and the instrument's files are not extra input")
    check(dirty_extra == ["korpus_meh_drawing.png"],
          "a sheet raster in the run directory is named: %r" % dirty_extra)
    # INVARIANT: the judge's sheet is not the agent's input; a task that lists it is refused.
    if "korpus-3d-to-2d" in ids:
        leak = json.loads(json.dumps(load_task("korpus-3d-to-2d")))
        leak["inputs"].append(leak["reference_sheet"])
        check(any("must not be an input" in item
                  for item in task_problems("korpus-3d-to-2d", leak)),
              "the reference sheet cannot be an input of the agent")
        picture = json.loads(json.dumps(load_task("korpus-3d-to-2d")))
        picture["inputs"].append("korpus_meh_drawing.png")
        check(any("gives the model only" in item
                  for item in task_problems("korpus-3d-to-2d", picture)),
              "a picture among the inputs of a 3d_to_drawing task is refused")

    # TEST: the seven cases of the metric - the formula, its bounds and every N/A code - with no
    # KOMPAS and no OCCT; the geometric half is `geom-verify.py --self-test`.
    # History: docs/decisions/bench.md#iou
    def metric_rows(reference, model, difference, difference_status="passed"):
        return [{"id": "volume", "status": "passed", "model": model, "reference": reference},
                {"id": "symdiff", "status": difference_status, "model": difference,
                 "reference": 0.0}]

    for expected, reference, model, difference in ((100.0, 100, 100, 0),
                                                   (0.0, 100, 100, 200),
                                                   (50.0, 100, 50, 50),
                                                   (60.0, 100, 100, 50)):
        value = iou({"rows": metric_rows(reference, model, difference)})
        check(value["reason"] is None and abs(value["percent"] - expected) < 1e-9,
              "IoU Vr=%s Va=%s Vd=%s is %s (got %r)"
              % (reference, model, difference, expected, value["percent"]))
    nearly = iou({"rows": metric_rows(100, 100, 1e-9)})
    check(nearly["reason"] is None and nearly["percent"] > 99.9999,
          "a roundoff difference stays below 100: %r" % nearly["percent"])
    na_cases = [
        ("no_measurement", None),
        ("no_export", {}),
        ("no_export", {"reason": "file_missing", "rows": [{"id": "file", "status": "inconclusive"}]}),
        ("no_solid", {"reason": "no_solid", "rows": [{"id": "file", "status": "inconclusive"}]}),
        ("no_measurement", {"reason": "principal_frame_ambiguous",
                            "rows": [{"id": "units", "status": "passed"}]}),
        ("not_3d", {"verdict": "partial", "items": [{"id": "sheet_format", "passed": True}]}),
        ("symdiff_inconclusive", {"rows": metric_rows(100, 100, None, "inconclusive")}),
        ("symdiff_inconclusive", {"reason": "symdiff", "rows": metric_rows(100, 100, None)}),
        ("not_numeric", {"rows": metric_rows(100, None, 50)}),
        ("not_numeric", {"rows": metric_rows(100, "100", 50)}),
        ("volume_inequality", {"rows": metric_rows(100, 100, 250)}),
        ("volume_inequality", {"rows": metric_rows(100, 40, 50)}),
        ("zero_union", {"rows": metric_rows(0, 0, 0)}),
    ]
    for code, verify in na_cases:
        value = iou(verify)
        check(value["percent"] is None and value["reason"] == code,
              "N/A %s (got %r)" % (code, value["reason"]))
    check(all(code in IOU_NA_CODES for code in [case[0] for case in na_cases]),
          "every N/A code is declared in IOU_NA_CODES")
    # TEST: `--summary` carries the metric per run and its mean over MEASURED runs only, so a run
    # without a trustworthy measurement neither disappears nor lands in the mean as a zero.
    with tempfile.TemporaryDirectory(prefix="bench-summary-") as temp:
        day = os.path.join(temp, "20261201-abcdef1")
        for repeat, verify in ((1, {"rows": metric_rows(100, 100, 50)}),
                               (2, {"rows": metric_rows(50, 50, 0)}),
                               (3, {"items": [{"id": "sheet_format", "passed": True}]}),
                               (4, {})):
            run_dir = os.path.join(day, "korpus-3d", str(repeat))
            os.makedirs(run_dir)
            with open(os.path.join(run_dir, "result.json"), "w", encoding="utf-8",
                      newline="\n") as handle:
                handle.write(json.dumps({"task": "korpus-3d", "repeat": repeat, "verdict": "pass",
                                         "calls": {"mcp_calls": 1}, "tokens": {"total": 1},
                                         "elapsed_s": 1.0, "verify": verify}, ensure_ascii=False))
        summary = summarize(day)
        group = summary["tasks"]["korpus-3d"]["iou"]
        check(group["measured"] == 2 and group["na"] == 2 and abs(group["mean"] - 80.0) < 1e-9,
              "summary counts only measured runs: %r" % (group,))
        check(group["na_codes"] == ["no_export", "not_3d"],
              "summary names every N/A run by its code: %r" % (group["na_codes"],))
        with open(os.path.join(day, "summary.md"), encoding="utf-8") as handle:
            written = handle.read()
        check("N/A not_3d" in written and "N/A no_export" in written and "80.0000 (2)" in written,
              "summary.md carries the metric per run and its mean")
        # TEST: a DRAWING task is reported by its own score, not by "IoU mean -" / "N/A not_3d".
        # History: docs/decisions/bench.md#drawing-score-v1
        drawing_run = os.path.join(day, "korpus-3d-to-2d", "1")
        os.makedirs(drawing_run)
        with open(os.path.join(drawing_run, "result.json"), "w", encoding="utf-8",
                  newline="\n") as handle:
            handle.write(json.dumps({"task": "korpus-3d-to-2d", "repeat": 1, "verdict": "pass",
                                     "calls": {"mcp_calls": 1}, "tokens": {"total": 1},
                                     "elapsed_s": 1.0,
                                     "verify": {"verdict": "pass", "score": 0.9, "score_100": 90.0,
                                                "score_version": 1,
                                                "items": [{"id": "base_view", "passed": True}]}},
                                    ensure_ascii=False))
        summarize(day)
        with open(os.path.join(day, "summary.md"), encoding="utf-8") as handle:
            drawing_text = handle.read()
        check("Оценка чертежа" in drawing_text,
              "summary.md names the drawing score for a drawing task")
        check("Оценка чертежа, среднее (n)" in drawing_text and "90.00 (1)" in drawing_text,
              "summary.md carries the drawing score mean")
        check("Оценка чертежа 90.00 (pass)" in drawing_text,
              "summary.md carries the drawing score per run")
        check("| korpus-3d-to-2d | 1 | - |" not in drawing_text,
              "a drawing task does not answer '-' in the IoU column")

    # INVARIANT: the reference mode refuses a task that declares no script, and its result lands where
    # the agent series is not read: `results_of` (and so `--summary`) must not see it.
    # History: docs/decisions/bench.md#reference-run
    if ids:
        without = json.loads(json.dumps(load_task(ids[0])))
        without.pop("reference_script", None)
        check(reference_script(ids[0], without) is None,
              "a task without reference_script has no reference run")
        declared = [(name, reference_script(name, load_task(name))) for name in ids]
        declared = [(name, script) for name, script in declared if script]
        check(bool(declared), "a task declares its reference script%s"
              % (": " + ", ".join("%s=%s" % item for item in declared) if declared else ""))
        check(all(os.path.isfile(os.path.join(ROOT, script)) for _name, script in declared),
              "every declared reference script is a file in the repository")
    reference_dir, _ = result_paths(os.path.abspath("."), "a" * 40, "korpus-3d", 1,
                                    REFERENCE_ROLE)
    check(os.path.join(REFERENCE_ROLE, "korpus-3d", "1") in reference_dir,
          "a reference result goes to reference/<task>/<repeat>: %s"
          % os.path.relpath(reference_dir, ROOT))
    with tempfile.TemporaryDirectory(prefix="bench-reference-") as temp:
        day = os.path.join(temp, "results", "20261211-" + "a" * 7)
        reference_result = os.path.join(day, REFERENCE_ROLE, "korpus-3d", "1")
        os.makedirs(reference_result)
        with open(os.path.join(reference_result, "result.json"), "w", encoding="utf-8",
                  newline="\n") as handle:
            handle.write(json.dumps({"task": "korpus-3d", "repeat": 1, "verdict": "pass",
                                     "role": REFERENCE_ROLE}, ensure_ascii=False))
        check(results_of(day) == [], "--summary does not read a reference run")
        agent_result = os.path.join(day, "korpus-3d", "1")
        os.makedirs(agent_result)
        with open(os.path.join(agent_result, "result.json"), "w", encoding="utf-8",
                  newline="\n") as handle:
            handle.write(json.dumps({"task": "korpus-3d", "repeat": 1, "verdict": "fail"},
                                    ensure_ascii=False))
        check(len(results_of(day)) == 1, "an agent run next to a reference run is still read")

    def verdict(timed_out, final, calls, limit):
        if timed_out:
            return "timeout"
        if final is None:
            return "error"
        if calls > limit:
            return "limit"
        return "pass"

    mapping = [("timeout", verdict(True, None, 0, 10)),
               ("error", verdict(False, None, 0, 10)),
               ("limit", verdict(False, {}, 11, 10)),
               ("pass", verdict(False, {}, 10, 10))]
    for want, got in mapping:
        check(want == got, "verdict mapping %s" % want)
    # TEST: the OpenRouter loop against a local transport and a stub MCP - turns, calls, the pinned
    # route, tokens and cost, every limit, `no_cache`, the review file, the image rule and the
    # refusal to repeat a pair that already has its official attempt.
    # History: docs/decisions/bench.md#openrouter
    class StubClient:
        """An MCP server that answers without a product: the loop needs `tools/list` and a call."""

        def __init__(self, image=None):
            self.calls = []
            self.image = image

        def tools(self):
            return [{"name": "kompas_create_document", "description": "создать документ",
                     "inputSchema": {"type": "object", "properties": {}}}]

        def call(self, method, params=None, timeout=180):
            return {"serverInfo": {"name": "KompasMCP", "version": "0.19.0+stub"}}

        def notify(self, method, params=None):
            return None

        def tool(self, name, arguments, timeout=180):
            self.calls.append({"name": name, "arguments": arguments})
            content = [{"type": "text", "text": 'kompas: ok\n{"status": "succeeded"}'}]
            if self.image:
                content.append({"type": "image", "mimeType": "image/png", "data": self.image})
            return False, {"status": "succeeded"}, {"content": content, "isError": False}

        def close(self):
            return None

    class StubTransport(OpenRouter):
        """The `OpenRouter` object with the HTTP request replaced by a scripted queue."""

        def __init__(self, replies, actual=None):
            super().__init__({"baseUrl": "http://127.0.0.1:9/api/v1"},
                             {"id": "stub/model", "provider": "stub-provider",
                              "displayName": "Stub", "reasoningEffort": "low",
                              "parallelToolCalls": False},
                             "test-key-not-used",
                             pricing={"prompt": 1e-6, "completion": 2e-6})
            self.replies = list(replies)
            self.sent = []
            self.actuals = list(actual or [])

        def body(self, messages, tools):
            body = super().body(messages, tools)
            self.sent.append(json.loads(json.dumps(body)))
            return body

        def chat(self, messages, tools):
            self.body(messages, tools)
            reply = self.replies.pop(0) if self.replies else None
            if not isinstance(reply, dict):
                self.last_error = "stub exhausted"
                return None
            self.requests += 1
            self.absorb(reply)
            return reply

        def generation_cost(self, generation):
            return self.actuals.pop(0) if self.actuals else None

    def stub_reply(calls=None, text="", cached=50, provider="stub-provider", ident="gen-1"):
        message = {"role": "assistant", "content": text}
        if calls:
            message["tool_calls"] = calls
        return {"id": ident, "model": "stub/model", "provider": provider,
                "choices": [{"message": message}],
                "usage": {"prompt_tokens": 100, "completion_tokens": 10,
                          "prompt_tokens_details": {"cached_tokens": cached}}}

    def stub_call(name, arguments):
        return {"id": "call-" + name, "type": "function",
                "function": {"name": name, "arguments": json.dumps(arguments)}}

    def stub_run(replies, client=None, limits=None, actual=None, image=None):
        """One loop over a copy of a real task in a temporary run directory."""
        task = json.loads(json.dumps(load_task("loop-pocket")))
        task["limits"].update(limits or {"max_calls": 8, "max_seconds": 60, "max_usd": 3})
        work = tempfile.mkdtemp(prefix="bench-openrouter-")
        run_dir = os.path.join(work, "run")
        os.makedirs(run_dir)
        for item in task["inputs"]:
            shutil.copy2(resolve(task["id"], item), os.path.join(run_dir, os.path.basename(item)))
        transport = StubTransport(replies, actual)
        outcome = run_openrouter(task, run_dir, os.path.join(run_dir, "journal.ndjson"),
                                 None, None, transport.model, work, transport=transport,
                                 client=client or StubClient(image))
        return task, run_dir, transport, outcome

    _task, run_dir, transport, outcome = stub_run([
        stub_reply(calls=[stub_call("kompas_create_document", {"kind": "part"})]),
        stub_reply(text='Готово.\n{"findings": []}'),
    ])
    check(outcome["status"] == "completed" and outcome["turns"] == 2 and outcome["calls"] == 1,
          "openrouter: two turns and one call complete the run: %r" % outcome["status"])
    check(outcome["review"] and os.path.isfile(os.path.join(run_dir, REVIEW_RELATIVE)),
          "openrouter: the review of the last message is written to out/mcp_review.json")
    with open(os.path.join(run_dir, REVIEW_RELATIVE), encoding="utf-8") as handle:
        check(json.load(handle) == {"findings": []}, "openrouter: the review body is kept whole")
    check(transport.sent[0]["provider"]["order"] == ["stub-provider"]
          and transport.sent[0]["provider"]["allow_fallbacks"] is False,
          "openrouter: the request pins the provider and forbids a fallback")
    check(transport.sent[1]["messages"][1]["role"] == "assistant"
          and transport.sent[1]["messages"][2]["role"] == "tool",
          "openrouter: the tool answer goes back with its own call id")
    check(all("test-key-not-used" not in json.dumps(item, ensure_ascii=False)
              for item in transport.sent), "openrouter: the key is in no request body")
    with open(os.path.join(run_dir, "journal.ndjson"), encoding="utf-8") as handle:
        journal_text = handle.read()
    calls_text = open(os.path.join(run_dir, "calls.jsonl"), encoding="utf-8").read()
    check("test-key-not-used" not in journal_text + calls_text,
          "openrouter: the key is in neither the journal nor the calls")
    check(outcome["cost"]["status"] == "estimate" and outcome["cost"]["usd"] > 0,
          "openrouter: cost is an estimate by the catalogue tariff without generation metadata")
    check(json.loads(calls_text.splitlines()[0])["tool"] == "kompas_create_document",
          "openrouter: the call journal names the tool the model called")

    _task, _run, _transport, actual = stub_run(
        [stub_reply(text='{"findings": []}')], actual=[0.0123])
    check(actual["cost"]["status"] == "actual" and abs(actual["cost"]["usd"] - 0.0123) < 1e-9,
          "openrouter: OpenRouter's own cost is used when it is reported")
    # TEST: a cached input token is estimated by the cache tariff, not by the prompt tariff - an
    # estimate that ignored it stopped a run at the dollar cap four times earlier than the bill.
    mixed = usage_cost({"input": 1000, "output": 0, "cache_read": 900},
                       {"prompt": 1e-6, "completion": 2e-6, "cache_read": 1e-8})
    check(abs(mixed - (100 * 1e-6 + 900 * 1e-8)) < 1e-9,
          "openrouter: the estimate prices cached input by the cache tariff")

    _task, image_run, image_transport, _outcome = stub_run(
        [stub_reply(calls=[stub_call("kompas_create_document", {"kind": "part"})]),
         stub_reply(text='{"findings": []}')], image="aGVsbG8=")

    def image_messages(request):
        rows = []
        for message in request["messages"]:
            parts = message.get("content")
            if message.get("role") != "user" or not isinstance(parts, list) or not parts:
                continue
            caption = parts[0]
            if caption.get("type") != "text" or not caption["text"].startswith(
                    TOOL_IMAGE_CAPTION.split("%s")[0]):
                continue
            urls = [part["image_url"]["url"] for part in parts if part.get("type") == "image_url"]
            rows.append((message, urls))
        return rows

    image_rows = image_messages(image_transport.sent[1])
    check(len(image_rows) == 1 and image_rows[0][1]
          == ["data:image/png;base64,aGVsbG8="]
          and "kompas_create_document" in "".join(
              part.get("text", "") for part in image_rows[0][0]["content"]
              if part.get("type") == "text"),
          "openrouter: a tool image reaches the model as its own message by one rule")
    _task, no_image_run, no_image_transport, _outcome = stub_run(
        [stub_reply(calls=[stub_call("kompas_create_document", {"kind": "part"})]),
         stub_reply(text='{"findings": []}')])
    check(not image_messages(no_image_transport.sent[1]),
          "openrouter: a text-only answer adds no image message")

    _task, _run, _transport, many = stub_run(
        [stub_reply(calls=[stub_call("kompas_create_document", {"kind": "a"}),
                           stub_call("kompas_create_document", {"kind": "b"})]),
         stub_reply(text='{"findings": []}')], limits={"max_calls": 1, "max_seconds": 60,
                                                       "max_usd": 3})
    check(many["status"] == "limit" and many["reason"] == "max_calls",
          "openrouter: the call limit stops the run: %r" % (many["reason"],))
    _task, _run, _transport, long = stub_run([stub_reply(text=".")],
                                             limits={"max_calls": 8, "max_seconds": 0,
                                                     "max_usd": 3})
    check(long["status"] == "timeout" and long["reason"] == "limit_seconds",
          "openrouter: the time limit stops the run before the first request")
    _task, _run, _transport, dear = stub_run(
        [stub_reply(calls=[stub_call("kompas_create_document", {"kind": "a"})]),
         stub_reply(text=".")], limits={"max_calls": 8, "max_seconds": 60, "max_usd": 0.000001})
    check(dear["status"] == "limit" and dear["reason"] == "max_usd",
          "openrouter: the dollar limit stops the run: %r" % (dear["reason"],))
    _task, _run, _transport, uncached = stub_run([
        stub_reply(calls=[stub_call("kompas_create_document", {"kind": "a"})], cached=0),
        stub_reply(calls=[stub_call("kompas_create_document", {"kind": "b"})], cached=0),
        stub_reply(calls=[stub_call("kompas_create_document", {"kind": "c"})], cached=0),
        stub_reply(text='{"findings": []}')])
    check(uncached["status"] == "infrastructure_error" and uncached["reason"] == "no_cache",
          "openrouter: no cache hit by the third turn stops the run: %r" % (uncached["reason"],))
    _task, _run, _transport, refused = stub_run([None])
    check(refused["status"] == "infrastructure_error" and refused["calls"] == 0,
          "openrouter: a refused request is an environment failure, not a model result")

    # INVARIANT: the pair of a model and a task is closed by its official attempt; an attempt that
    # failed in the environment leaves the pair open, so the retry is allowed by the rule itself.
    global RESULTS
    saved_results = RESULTS
    with tempfile.TemporaryDirectory(prefix="bench-openrouter-pairs-") as temp:
        RESULTS = os.path.join(temp, "results")
        for repeat, official in (("1", False), ("2", True)):
            target = os.path.join(RESULTS, "20261212-abcdef0", "loop-pocket", repeat)
            os.makedirs(target)
            write_json_file(os.path.join(target, "result.json"), {
                "task": "loop-pocket", "verdict": "fail", "official": official,
                "agent": {"model_id": "stub/model"}})
        other = os.path.join(RESULTS, "20261212-abcdef0", "loop-pocket", "3")
        os.makedirs(other)
        write_json_file(os.path.join(other, "result.json"), {
            "task": "loop-pocket", "verdict": "pass", "official": False,
            "agent": {"model_id": "other/model"}})
        check(openrouter_repeat_refusal("loop-pocket", "other/model") is None,
              "openrouter: a pair without an official attempt stays open for a retry")
        check(bool(openrouter_repeat_refusal("loop-pocket", "stub/model")),
              "openrouter: a pair with an official attempt is refused a second run")
        check(len(openrouter_attempts("loop-pocket", "stub/model")) == 2,
              "openrouter: every attempt of the pair is found, the official one of the pair only")
    RESULTS = saved_results

    # TEST: an explicit single-task demonstration cannot be combined with a retry or a second operation.
    import contextlib
    import io
    from unittest.mock import patch

    def rejected(operation):
        try:
            with contextlib.redirect_stderr(io.StringIO()):
                operation()
        except SystemExit:
            return True
        return False

    task_id, model_id = "korpus-3d-to-2d", "stub/model"
    command = ["--showcase", "--run", task_id, "--runner", RUNNER_OPENROUTER, "--model", model_id]
    check(parse_args(command).showcase and not parse_args(command[1:]).showcase,
          "showcase: the flag is explicit")
    invalid = [command[:3], command[:-2], ["--show"] + command[1:],
               command[:2] + ["all"] + command[3:]]
    for extra in (["--again"], ["--repeat=1"], ["--run", task_id], ["--summary"],
                  ["--model", "other/model"], ["--prepare", task_id], ["--openrouter-probe"]):
        invalid.append(command + extra)
    check(all(rejected(lambda: parse_args(argv)) for argv in invalid),
          "showcase: no implicit model, abbreviation, batch, repeat or competing mode")

    # TEST: the complete attempt writer runs with a local transport and a simulated installation.
    # INVARIANT: these stubs keep the checks independent of local credentials, active sessions and the repository.
    with tempfile.TemporaryDirectory(prefix="bench-showcase-") as temp:
        target = "2.11.3"
        task = load_task(task_id)
        transport = StubTransport([stub_reply(text="ok")])
        client = StubClient()
        client.call = lambda *a, **kw: {"serverInfo": {"version": "2.9.4"}}
        stub_host = os.path.join(temp, "KompasMcp.Host.exe")
        with open(stub_host, "wb") as handle:
            handle.write(b"stub")
        model_path = prepared_path(temp, task_id, task["prepared"][0])
        os.makedirs(os.path.dirname(model_path))
        with open(model_path, "wb") as handle:
            handle.write(b"model")
        dependencies = {
            "RESULTS": os.path.join(temp, "results"),
            "git_state": lambda: {"commit": "d" * 40, "dirty": False},
            "fresh_kompas": lambda: True, "release_host": lambda: temp,
            "product_version": lambda: target, "set_reference_path": lambda *a: None,
            "smoke_client": lambda *a: client, "audit_run": lambda *a: None,
            "models_config": lambda: {}, "model_record": lambda *a: ({}, transport.model),
            "OpenRouter": lambda *a: transport, "openrouter_key": lambda: "unused",
        }
        with patch.dict(globals(), dependencies):
            def demonstrate():
                return execute(task_id, 1, temp, None, runner=RUNNER_OPENROUTER,
                               model_id=model_id, showcase=True)

            check(rejected(demonstrate), "showcase: no earlier official result means no run")
            attempt, _ = result_paths(temp, "d" * 40, task_id, 1)
            original = os.path.join(attempt, "result.json")
            write_json_file(original, {"task": task_id, "official": True, "mcp_version": "2.9.4",
                                       "agent": {"model_id": model_id}})
            before = sha256_of(original)
            check(rejected(lambda: showcase_slot(task, model_id, "2.9.4"))
                  and rejected(lambda: showcase_slot(task, model_id, "2.9.3"))
                  and rejected(lambda: showcase_slot(task, "other/model", target)),
                  "showcase: an upgrade is required for this exact pair")
            check(rejected(demonstrate) and not transport.sent,
                  "showcase: the installed server must answer the target version before any paid call")
            client.call = lambda *a, **kw: {"serverInfo": {"version": target}}
            code = demonstrate()
            rows = openrouter_attempts(task_id, model_id)
            shown = [row for row in rows if row.get("role") == SHOWCASE_ROLE]
            check(code == 0 and len(shown) == 1 and shown[0]["official"] is False
                  and shown[0]["mcp_version"] == target and sha256_of(original) == before
                  and len(results_of(os.path.dirname(os.path.dirname(attempt)))) == 1,
                  "showcase: the new drawing is outside scoring and the original stays intact")
            check(rejected(demonstrate) and len(transport.sent) == 1
                  and bool(openrouter_repeat_refusal(task_id, model_id)),
                  "showcase: neither mode can repeat a charged pair on this release")
            occupied = os.path.join(RESULTS, "first", task_id, "pending")
            reserve_showcase(occupied)
            check(rejected(lambda: reserve_showcase(occupied))
                  and rejected(lambda: reserve_showcase(os.path.join(RESULTS, "other", task_id, "pending"))),
                  "showcase: unfinished attempts also reserve their slot across days")

    # TEST: `--sheet-preview` writes one file into the attempt - its sheet picture - and leaves the
    # record and the rejudged file byte-identical. History: docs/decisions/bench.md#leaderboard
    class SheetClient:
        """An MCP server that answers the four calls of the sheet preview and exports a file."""

        def __init__(self):
            self.calls = []

        def declares_operation_id(self, tool):
            return False

        def tool(self, name, arguments, timeout=180):
            self.calls.append(name)
            if name == "kompas_open_document":
                return False, {"status": "succeeded", "result": {"id": "0" * 32}}, {}
            if name == "kompas_get_context":
                return False, {"status": "succeeded", "result": {"revision": 1}}, {}
            if name == "kompas_export_image":
                with open(arguments["save_path"], "wb") as handle:
                    handle.write(b"\x89PNG")
                return False, {"status": "succeeded", "result": {"saved": 1}}, {}
            return False, {"status": "succeeded", "result": {}}, {}

    with tempfile.TemporaryDirectory(prefix="bench-sheet-preview-") as temp:
        attempt = os.path.join(temp, "20261201-abcdef1", "korpus-2d", "1")
        os.makedirs(attempt)
        write_json_file(os.path.join(attempt, "result.json"),
                        {"task": "korpus-2d", "repeat": 1, "verdict": "partial"})
        write_json_file(os.path.join(attempt, "rejudged.json"),
                        {"task": "korpus-2d", "repeat": 1, "verdict": "fail"})
        with open(os.path.join(attempt, "korpus.cdw"), "w", encoding="utf-8") as handle:
            handle.write("cdw")
        before = {name: open(os.path.join(attempt, name), "rb").read()
                  for name in os.listdir(attempt)}
        client = SheetClient()
        preview = preview_attempt_sheet(client, "0" * 32, attempt,
                                        os.path.join(attempt, "korpus.cdw"))
        check(preview.get("path") == "sheet.png"
              and os.path.isfile(os.path.join(attempt, "sheet.png")),
              "sheet preview: the picture lands next to the attempt")
        check(sorted(os.listdir(attempt)) == sorted(list(before) + ["sheet.png"]) and all(
                  open(os.path.join(attempt, name), "rb").read() == data
                  for name, data in before.items()),
              "sheet preview: only sheet.png is written, the record and the rejudge stay as they were")
        check(client.calls == ["kompas_open_document", "kompas_get_context",
                               "kompas_export_image", "kompas_close_document"],
              "sheet preview: one open, one context, one export, one close")

    say("SELF-TEST %s %d/%d" % ("PASS" if not failures else "FAIL", sum(checks), len(checks)))
    return 0 if not failures else 1


BASE_ACTIVE = None


def parse_args(argv):
    parser = argparse.ArgumentParser(description="Run a bench task on a headless dsh agent.")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--list", action="store_true")
    parser.add_argument("--prepare", action="append", default=[])
    parser.add_argument("--run", action="append", default=[],
                        help="task id or 'all' (repeatable)")
    parser.add_argument("--reference-run", action="append", default=[],
                        help="task id: build it with the task's own script instead of the agent")
    parser.add_argument("--repeat", type=int)
    parser.add_argument("--showcase", action="store_true",
                        help="make one unranked drawing on an upgraded installed release")
    parser.add_argument("--runner", choices=(RUNNER_DSH, RUNNER_OPENROUTER), default=RUNNER_DSH,
                        help="which agent loop runs the task (default: the dsh harness)")
    parser.add_argument("--model", help="model id of bench/config/models.json for --runner openrouter")
    parser.add_argument("--openrouter-probe", action="store_true",
                        help="two short paid requests: the key, the pinned route and the cache")
    parser.add_argument("--again", action="store_true", help="rerun a repeat that has a result")
    parser.add_argument("--summary", action="store_true")
    parser.add_argument("--backfill", action="append", default=[],
                        help="rebuild calls.jsonl and audit.json of a finished run")
    parser.add_argument("--rejudge", action="append", default=[],
                        help="judge a finished run again from its own export")
    parser.add_argument("--rejudge-copy", action="store_true",
                        help="write the new judgement to rejudged.json, leaving result.json as recorded")
    parser.add_argument("--sheet-preview", action="append", default=[],
                        help="result directory: export its sheet picture, leaving the result as recorded")
    parser.add_argument("--base", help="bench base directory for run directories and the host copy")
    parser.add_argument("--occt-python", help="interpreter of the OCCT environment outside the repo")
    parser.add_argument("--date", help="results day directory for --summary (default: today)")
    parser.add_argument("--neutralize", nargs="+", metavar="PATH",
                        help="replace this machine's path prefixes in the given files or directories")
    parser.add_argument("--write", action="store_true",
                        help="write the neutralized files (default: report only)")
    args = parser.parse_args(argv)
    if args.showcase:
        flags = [value.split("=", 1)[0] for value in argv if value.startswith("--")]
        allowed = {"--showcase", "--run", "--runner", "--model", "--base", "--occt-python"}
        if (flags.count("--showcase") != 1 or len(flags) != len(set(flags)) or set(flags) - allowed
                or args.runner != RUNNER_OPENROUTER or not args.model or len(args.run) != 1
                or args.run[0] == "all"):
            parser.error("--showcase requires one --run TASK --runner openrouter --model ID "
                         "and cannot be combined with --again, --repeat or other modes")
    if args.repeat is None:
        args.repeat = 1
    return args


def main(argv):
    args = parse_args(argv)
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    global BASE_ACTIVE
    base = base_dir(args.base)
    BASE_ACTIVE = base
    occt = occt_python(args.occt_python)
    if args.self_test:
        return self_test()
    if args.openrouter_probe:
        return openrouter_probe(args.model)
    if args.neutralize:
        return neutralize_paths(args.neutralize, args.write)
    if args.list:
        for task_id in task_ids():
            task = load_task(task_id)
            say("%-22s %-5s %s" % (task_id, task["kind"], task["title"]))
        return 0
    code = 0
    for result_dir in args.backfill:
        code = max(code, backfill(result_dir))
    for result_dir in args.rejudge:
        code = max(code, rejudge(result_dir, base, occt, args.rejudge_copy))
    for result_dir in args.sheet_preview:
        code = max(code, sheet_preview(result_dir, base))
    for task_id in args.prepare:
        code = max(code, prepare(task_id, base, occt))
    for task_id in args.reference_run:
        if task_id not in task_ids():
            say("REFUSE unknown task %s" % task_id)
            return 2
        for repeat in range(1, args.repeat + 1):
            code = max(code, execute_reference(task_id, repeat, base, occt, args.again))
    if args.run:
        chosen = task_ids() if "all" in args.run else args.run
        for task_id in chosen:
            if task_id not in task_ids():
                say("REFUSE unknown task %s" % task_id)
                return 2
            for repeat in range(1, args.repeat + 1):
                code = max(code, execute(task_id, repeat, base, occt, args.again,
                                         args.runner, args.model, showcase=args.showcase))
        if args.showcase:
            return code
        day = os.path.join(RESULTS, args.date or
                           datetime.datetime.now().strftime("%Y%m%d") + "-" +
                           git_state()["commit"][:7])
        summarize(day)
    if args.summary:
        if args.date:
            day = os.path.join(RESULTS, args.date)
        else:
            latest = sorted(os.listdir(RESULTS))[-1] if os.path.isdir(RESULTS) else None
            if not latest:
                say("no results yet")
                return 0
            day = os.path.join(RESULTS, latest)
        summary = summarize(day)
        say(json.dumps(summary, ensure_ascii=False, indent=2) if summary else "no results")
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
