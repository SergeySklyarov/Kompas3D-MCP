"""Build the bilingual, static KompasMCP benchmark.

Only published tasks and one measured best per task and AI model go into the gallery.
The selected record supplies the score, files and engineering observations together.
The original runs, the judge and the comparable-set statistics stay independent of this
selection. Rebuild with the OCCT interpreter supplied via --occt-python, or run --self-test.
"""

import argparse
import base64
import importlib.util
import json
import math
import os
import re
import shutil
import statistics
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BENCH = os.path.join(ROOT, "bench")
TASKS = os.path.join(BENCH, "tasks")
RESULTS = os.path.join(BENCH, "results")
GLB_TOOL = os.path.join(ROOT, "scripts", "bench-site-glb.py")
PREVIEW_TOOL = os.path.join(ROOT, "scripts", "bench-site-preview.py")
# INVARIANT: all results share the reference camera so the scale stays comparable.
PREVIEW_WIDTH = 640
PREVIEW_HEIGHT = 480
# MEASURED: this orbit shows the top, side and front. The renderer solves the distance from the reference box.
PREVIEW_ORBIT = {"theta": 35, "phi": 62}
FIELD_OF_VIEW = 45.0
REPO_URL = "https://github.com/SergeySklyarov/Kompas3D-MCP"
VERDICTS = ("pass", "fail")
# INVARIANT: a legacy partial result may have a measured score. Discarding it would lose the best drawing.
STATUSES = ("completed", "timeout", "limit", "infrastructure_error", "invalid_output", "not_tested")
STATUS_OF_VERDICT = {"pass": "completed", "fail": "completed", "partial": "completed",
                     "timeout": "timeout", "limit": "limit", "error": "infrastructure_error"}
# INVARIANT: an interrupted run cannot contribute to a mean because the work was not completed.
UNRATED_STATUSES = ("timeout", "limit", "infrastructure_error")
DIRECTIONS = ("drawing_to_3d", "drawing_reproduction", "3d_to_drawing")
MODELS_FILE = os.path.join(BENCH, "config", "models.json")
SUITE_FILE = os.path.join(BENCH, "suite.json")
_BENCH_MODULE = None
_MODEL_NAMES = None


def say(text=""):
    print(text, flush=True)


def run(argv):
    done = subprocess.run(argv, capture_output=True, text=True, encoding="utf-8",
                          errors="replace")
    return done.returncode, done.stdout or "", done.stderr or ""


def read_text(path):
    with open(path, encoding="utf-8-sig") as handle:
        return handle.read()


def write_text(path, text):
    folder = os.path.dirname(path)
    if folder:
        os.makedirs(folder, exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def model_key(run):
    agent = run.get("agent") or {}
    return (agent.get("provider") or "unknown", agent.get("model") or "unknown")


def load_tasks(tasks_dir):
    """Published tasks in catalogue order; a task the instrument would refuse stops the build.

    INVARIANT: the page never shows a task that the runner refuses to judge, and a published task
    without its direction, level or version cannot be grouped or filtered - both are decided by the
    runner's own `task_problems`, not by a second rule here.
    History: docs/decisions/bench.md#methodology-v1
    """
    bench = bench_module()
    published = []
    for name in sorted(os.listdir(tasks_dir)):
        path = os.path.join(tasks_dir, name, "task.json")
        if not os.path.isfile(path):
            continue
        task = json.loads(read_text(path))
        if not task.get("publish"):
            continue
        problems = bench.publish_problems(task) + bench.task_problems(name, task, tasks_dir)
        if problems:
            raise SystemExit("site: task %s is invalid: %s" % (name, "; ".join(problems)))
        pending = bench.pending_reason(task)
        if pending:
            raise SystemExit("site: task %s is pending: %s" % (name, pending))
        published.append(task)
    published.sort(key=lambda item: (item["publish"].get("order", 99), item["id"]))
    return published


def load_result(run_dir):
    """One run's judgement: `rejudged.json` wins over `result.json` when both exist.

    INVARIANT: a rule learned after a run changes the judgement without rewriting the recorded
    result, so the recalculated file is read first and the recorded one stays as evidence.
    History: docs/decisions/bench.md#iou
    """
    path = os.path.join(run_dir, "rejudged.json")
    if not os.path.isfile(path):
        path = os.path.join(run_dir, "result.json")
    return json.loads(read_text(path))


def load_runs(results_dir, task_ids):
    runs = []
    if not os.path.isdir(results_dir):
        return runs
    for day in sorted(os.listdir(results_dir)):
        day_dir = os.path.join(results_dir, day)
        if not os.path.isdir(day_dir):
            continue
        for name in sorted(os.listdir(day_dir)):
            task_dir = os.path.join(day_dir, name)
            if not os.path.isdir(task_dir) or name not in task_ids:
                continue
            for repeat in sorted(os.listdir(task_dir)):
                run_dir = os.path.join(task_dir, repeat)
                path = os.path.join(run_dir, "result.json")
                if not os.path.isfile(path):
                    continue
                result = load_result(run_dir)
                result["_day"] = day
                result["_repeat"] = repeat
                result["_dir"] = run_dir
                result["_key"] = "%s-%s" % (day, repeat)
                runs.append(result)
    runs.sort(key=lambda item: (item.get("started_utc") or "", item["_day"], item["_repeat"]))
    return runs


def kompas_version(run):
    """The KOMPAS-3D build a run worked in, read from the `kompas_connect` answer it recorded.

    INVARIANT: the site neither asks the installed KOMPAS nor guesses: the version is evidence of the
    run, and a run whose journal has no connect answer has no version (the page says so). The answer is
    cached on the run, because one build asks every table for it.
    LIMIT: only the recorded connect answer is read; a journal without it gives no version.
    """
    if "_kompas_version" in run:
        return run["_kompas_version"] or None
    found = None
    path = os.path.join(run.get("_dir") or "", "calls.jsonl")
    if os.path.isfile(path):
        with open(path, encoding="utf-8", errors="replace") as handle:
            for line in handle:
                if "application_version" not in line:
                    continue
                # MEASURED: a health answer also carries `application_version`, as null, before the
                # connect answer does; the first non-empty one is the version the run worked in.
                try:
                    text = json.loads(line).get("text") or ""
                    answer = json.loads(text[text.index("{"):])
                    application = (answer.get("result") or {}).get("application") or {}
                    if application.get("application_version"):
                        found = application["application_version"]
                        break
                except (ValueError, AttributeError):
                    continue
    run["_kompas_version"] = str(found or "")
    return found or None


def load_suite(path=SUITE_FILE, tasks_dir=TASKS):
    """The declared benchmark set: its versions, its tasks and the version of every task in it.

    INVARIANT: a rating is a comparison inside ONE declared set, so the set names its own suite and
    methodology version and the ids of the tasks it holds; a task's version lives in its `task.json`
    only, so the set and the task cannot disagree silently.
    History: docs/decisions/bench.md#leaderboard
    """
    suite = json.loads(read_text(path))
    for key in ("suite_version", "methodology_version"):
        if not str(suite.get(key) or "").strip():
            raise SystemExit("site: bench/suite.json needs %s" % key)
    versions = {}
    for item in suite.get("tasks") or []:
        task_id = item.get("id")
        if not task_id:
            continue
        task_file = os.path.join(tasks_dir, task_id, "task.json")
        versions[task_id] = (json.loads(read_text(task_file)).get("task_version")
                             if os.path.isfile(task_file) else None)
    return {"suite_version": str(suite["suite_version"]),
            "methodology_version": str(suite["methodology_version"]), "tasks": versions}


def run_status(run):
    """What happened in the run: the recorded field, or the verdict it replaced (methodology v1 p.3)."""
    status = run.get("status")
    if status in STATUSES:
        return status
    return STATUS_OF_VERDICT.get(run.get("verdict") or "", "not_tested")


def run_verdict(run):
    """The engineering verdict: `partial` is a share of points and becomes pass or fail."""
    verdict = run.get("verdict")
    if verdict in VERDICTS:
        return verdict
    if verdict == "partial":
        score = (run.get("verify") or {}).get("score")
        return "pass" if isinstance(score, (int, float)) and score >= 1.0 else "fail"
    return "not_tested"


class Artifacts:
    """Files copied into the site, the GLB built next to them, and the task's previews."""

    def __init__(self, out_dir, occt, verbose, previewer=None, prepare_native=False):
        self.out_dir = out_dir
        self.occt = occt
        self.verbose = verbose
        self.previewer = previewer
        self.prepare_native = prepare_native

    def copy(self, source, relative):
        target = os.path.join(self.out_dir, relative)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        shutil.copyfile(source, target)
        return relative.replace(os.sep, "/")

    def glb(self, step_relative, name):
        relative = os.path.join(os.path.dirname(step_relative), name).replace(os.sep, "/")
        if not self.occt:
            return None
        code, out, err = run([self.occt, "-I", GLB_TOOL,
                              os.path.join(self.out_dir, step_relative),
                              os.path.join(self.out_dir, relative)])
        target = os.path.join(self.out_dir, relative)
        if code != 0 or not os.path.isfile(target):
            raise SystemExit("site: GLB failed for %s: %s"
                             % (step_relative, (out + err).strip()[-400:]))
        if self.verbose:
            say("  glb %s" % relative)
        # INVARIANT: local file URLs cannot fetch a binary neighbour. A script wrapper carries
        # the same mesh so the archive works offline, while hosted pages load the smaller binary.
        with open(target, "rb") as stream:
            encoded = base64.b64encode(stream.read()).decode("ascii")
        write_text(target + ".js", 'document.currentScript.dataset.mesh="' + encoded + '";')
        return relative

    def previews(self, task_id, reference_relative, items):
        """Render every picture of one task with one camera; returns the camera the page reuses.

        INVARIANT: the reference's bounding box sets the camera for the reference and for every
        result, and the same numbers become the orbit attributes of the page's viewers. A build
        without the renderer refuses here instead of publishing a page without previews.
        History: docs/decisions/bench.md#site
        """
        if not items:
            return None
        if self.previewer is None:
            raise SystemExit("site: --occt-python is required to render the previews")
        reference = os.path.join(self.out_dir, reference_relative)
        rendered = [{"step": os.path.join(self.out_dir, item["step"]),
                     "png": os.path.join(self.out_dir, item["png"])} for item in items]
        if self.verbose:
            say("  previews %s: %d pictures" % (task_id, len(rendered)))
        return self.previewer(reference, rendered, os.path.join(self.out_dir, "preview",
                                                               task_id + ".camera.json"))


def occt_previewer(occt):
    """The renderer of one task's previews, started in the OCCT environment like the GLB tool."""
    def render(reference, rendered, camera_path):
        job = {"reference": reference, "camera": camera_path, "items": rendered,
               "width": PREVIEW_WIDTH, "height": PREVIEW_HEIGHT, "orbit": PREVIEW_ORBIT,
               "field_of_view": FIELD_OF_VIEW, "fill": 0.92}
        job_path = camera_path.replace(".camera.json", ".job.json")
        write_text(job_path, json.dumps(job, ensure_ascii=False, indent=2))
        code, out, err = run([occt, "-I", PREVIEW_TOOL, job_path])
        if code != 0 or not os.path.isfile(camera_path):
            raise SystemExit("site: previews failed for %s: %s"
                             % (os.path.basename(reference), (out + err).strip()[-400:]))
        os.remove(job_path)
        return json.loads(read_text(camera_path))
    return render


def bench_module():
    """`bench-run.py` as a module: the site shows the reference that the verdict was given against."""
    global _BENCH_MODULE
    if _BENCH_MODULE is None:
        spec = importlib.util.spec_from_file_location(
            "bench_run", os.path.join(ROOT, "scripts", "bench-run.py"))
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        _BENCH_MODULE = module
    return _BENCH_MODULE


def reference_step(task, base, occt, tasks_dir=TASKS):
    """The STEP the judge compares against: the declared file, or its millimetre re-export.

    The re-export is `bench-run.py`'s own rule (the korpus original declares INCH over inch numbers,
    and applying the declared unit twice would be wrong). Without OCCT - the self-test only - the
    declared file is used as it is.
    """
    bench = bench_module()
    bench.BASE_ACTIVE = base
    bench.TASKS = tasks_dir
    reference = task["reference"]
    if reference.get("kind") == "geom_family":
        return bench.build_reference_family(task, occt) if occt else None
    if occt:
        return bench.reference_path(task["id"], task, base, occt)
    source = os.path.abspath(os.path.join(tasks_dir, task["id"], reference["path"]))
    return source if os.path.isfile(source) else None


def render_previews(task, entry, artifacts):
    """One preview pass per task: the reference and every agent model.

    INVARIANT: the pictures are rendered after every STEP of the task is copied, from ONE camera,
    because the camera is what makes two results comparable by eye.
    """
    items = []
    if (entry.get("reference") or {}).get("glb"):
        entry["reference"]["preview"] = "preview/%s-reference.png" % task["id"]
        items.append({"step": entry["reference"]["step"],
                      "png": entry["reference"]["preview"]})
    for key, mine in entry["runs"].items():
        if not mine.get("step"):
            continue
        mine["preview"] = "preview/%s-%s.png" % (task["id"], key)
        items.append({"step": mine["step"], "png": mine["preview"]})
    if not entry.get("reference"):
        return None
    return artifacts.previews(task["id"], entry["reference"]["step"], items)


def metric_value(task, run):
    """The task's metric of one run as a number in percent, or None when the judge did not give one."""
    if (task.get("verify") or {}).get("kind") == "geom":
        return bench_module().iou(run.get("verify"))["percent"]
    verify = run.get("verify") or {}
    if isinstance(verify.get("score_100"), (int, float)):
        return float(verify["score_100"])
    score = verify.get("score")
    if isinstance(score, (int, float)):
        return 100.0 * float(score)
    passed, total = verify.get("items_passed"), verify.get("items_total")
    if isinstance(passed, int) and isinstance(total, int) and total:
        return 100.0 * passed / total
    return None


def run_measurement(task, run):
    """`measured` or `na:<code>`: whether the attempt's metric was actually measured.

    INVARIANT: a number the judge did not produce is N/A with its code, never a zero. The recorded
    field wins when a run carries it; otherwise the same rule the summary applies decides.
    History: docs/decisions/bench.md#iou
    """
    recorded = run.get("measurement")
    if isinstance(recorded, str) and recorded:
        return recorded
    if (task.get("verify") or {}).get("kind") == "geom":
        measured = bench_module().iou(run.get("verify") or {})
        return "measured" if measured["percent"] is not None else "na:%s" % measured["reason"]
    return "measured" if metric_value(task, run) is not None else "na:no_measurement"


def model_names():
    """`displayName` of every model in `bench/config/models.json`, by its model id."""
    global _MODEL_NAMES
    if _MODEL_NAMES is None:
        _MODEL_NAMES = {}
        if os.path.isfile(MODELS_FILE):
            for item in json.loads(read_text(MODELS_FILE)).get("models") or []:
                if item.get("id") and item.get("displayName"):
                    _MODEL_NAMES[item["id"]] = item["displayName"]
    return _MODEL_NAMES


def load_helper(name):
    spec = importlib.util.spec_from_file_location(name, os.path.join(ROOT, "scripts", "bench-site-" + name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def model_name(run):
    agent = run.get("agent") or {}
    for key in ("model_id", "model_resolved", "model"):
        if agent.get(key) in model_names():
            return model_names()[agent[key]]
    return {"deepseek-flash": "DeepSeek Flash"}.get(agent["model"], agent["model"])


def model_slug(key):
    return re.sub(r"[^a-z0-9]+", "-", ("%s-%s" % key).lower()).strip("-") or "ai"


def showcase_score(task, run):
    """Use a measured result only. A recorded zero and a missing measurement have different meanings."""
    if run_status(run) != "completed" or run_measurement(task, run) != "measured":
        return None
    value = metric_value(task, run)
    if isinstance(value, (float, int)) and math.isfinite(value) and 0 <= value <= 100:
        return value
    return None


def best_results(task, runs):
    """One best measured attempt per model, with the most recent attempt breaking ties."""
    winners = {}
    excluded = (task.get("publish") or {}).get("exclude_runs") or []
    for run in runs:
        if (run.get("task") != task["id"] or run.get("role") == "reference" or run["_key"] in excluded
                or not (run.get("agent") or {}).get("model")):
            continue
        key = model_key(run)
        score = showcase_score(task, run)
        rank = (score if score is not None else -1, run.get("started_utc") or "", run["_key"])
        if key not in winners or rank > winners[key][0]:
            winners[key] = (rank, run)
    selected = []
    for key, (rank, run) in sorted(winners.items(), key=lambda item: (-item[1][0][0], item[0])):
        selected.append({**run, "_score": rank[0] if rank[0] >= 0 else None,
                         "_name": model_name(run), "_slug": model_slug(key)})
    if len({item["_slug"] for item in selected}) != len(selected):
        raise SystemExit("site: ambiguous model names for %s" % task["id"])
    return selected


def require_showcases(selected, requirements, version):
    """Check that the actual winner is the requested demonstration on the installed release."""
    for requirement in requirements:
        task_id, _, model_id = requirement.partition("=")
        qualifying = [run for run in selected.get(task_id, [])
                      if run.get("role") == "showcase" and run.get("official") is False
                      and run["_score"] is not None and (run.get("agent") or {}).get("model_id") == model_id
                      and str(run.get("mcp_version") or "").split("+")[0] == version]
        if not model_id or len(qualifying) != 1:
            raise SystemExit(f"site: required showcase missing for {requirement} on {version}")
        say(f"site: showcase {task_id} {qualifying[0]['_key']} on {version}")


def add_native(artifacts, part, provided=None):
    if not part or not part.get("step"):
        return
    if provided:
        part["native"] = provided
        return
    if not artifacts.occt:
        return
    path = os.path.join(artifacts.out_dir, part["step"])
    native = load_helper("native")
    resolved = native.resolve(path)
    if not resolved and artifacts.prepare_native:
        resolved = native.prepare(path, None, artifacts.occt)
    if resolved:
        source, kind = resolved
        part["native"] = artifacts.copy(source, os.path.splitext(part["step"])[0] + ".m3d")
        part["imported"] = kind == "imported"
    else:
        say("site: no native file for %s; prepare with bench-site-native.py --step %s" % (part["step"], path))


def drawing_downloads(artifacts, entries):
    sheets = [part for entry in entries.values() for part in [entry, *entry["runs"].values()]
              if part.get("sheet")]
    if not sheets:
        return
    if not artifacts.occt:
        for part in sheets:
            for fmt, ext in (("pdf", ".pdf"), ("jpeg", ".jpg")):
                part[fmt] = os.path.splitext(part["sheet"])[0] + ext
                write_text(os.path.join(artifacts.out_dir, part[fmt]), fmt)
        return
    items = [{"image": part["sheet"], "pdf": part.get("pdf")} for part in sheets]
    with tempfile.TemporaryDirectory(prefix="bench-sheets-") as temp:
        job = os.path.join(temp, "sheets.json")
        write_text(job, json.dumps({"out_dir": artifacts.out_dir, "items": items}))
        tool = os.path.join(ROOT, "scripts", "bench-site-drawings.py")
        code, stdout, err = run([artifacts.occt, "-I", tool, "--batch", job])
        if code:
            raise SystemExit("site: sheet conversion: " + (stdout + err)[-800:])
        for part, files in zip(sheets, json.loads(stdout), strict=True):
            part.update(pdf=files["pdf"], jpeg=files["jpeg"])


def result_cost(task, run, runs):
    """USD the shown work cost: every paid attempt of the same model on the task, broken ones too.

    INVARIANT: the site shows this one sum and nothing else about money; an attempt with no recorded
    cost adds nothing, and a work with no recorded cost at all shows no sum rather than a zero.
    History: docs/decisions/bench.md#result-cost
    """
    total, known = 0.0, False
    for other in runs:
        if other.get("task") != task["id"] or other.get("role") == "reference":
            continue
        if model_key(other) != model_key(run):
            continue
        usd = (other.get("cost") or {}).get("usd")
        if isinstance(usd, (int, float)) and math.isfinite(usd):
            total, known = total + float(usd), True
    return round(total, 2) if known else None


def collect(task, runs, artifacts, base, tasks_dir=TASKS):
    """Keep the geometry, downloads and measurements of a selected attempt together."""
    task_id = task["id"]
    folder = os.path.join("files", task_id)
    entry = {"reference": None, "runs": {}, "camera": None}
    inputs = {}
    declared = task.get("inputs") or []
    main_sheet = task["publish"].get("sheet")
    if main_sheet and main_sheet not in declared:
        raise SystemExit("site: publish.sheet must be a declared input for %s" % task_id)
    for item in declared:
        source = os.path.abspath(os.path.join(tasks_dir, task_id, item))
        ext = os.path.splitext(source)[1].lower()
        if main_sheet and item != main_sheet and ext in (".png", ".jpg", ".jpeg"):
            continue
        if os.path.isfile(source) and ext in (".pdf", ".png", ".m3d", ".jpg", ".jpeg"):
            inputs.setdefault(ext, source)
    for ext, key in ((".png", "sheet"), (".jpg", "sheet"), (".jpeg", "sheet"), (".pdf", "pdf")):
        if ext in inputs and not entry.get(key):
            entry[key] = artifacts.copy(inputs[ext], os.path.join(folder, "input" + ext))
    source = reference_step(task, base, artifacts.occt, tasks_dir)
    if source and os.path.isfile(source):
        relative = artifacts.copy(source, os.path.join(folder, "reference.step"))
        entry["reference"] = {"step": relative}
        if task["direction"] != "drawing_to_3d":
            part = entry["reference"]
            part["glb"] = artifacts.glb(relative, "reference.glb")
            original = artifacts.copy(inputs[".m3d"], os.path.join(folder, "input.m3d")) if ".m3d" in inputs else None
            add_native(artifacts, part, original)
    for current in runs:
        mine = {}
        files = list(current.get("artifacts_copied") or [])
        for extra in ("sheet.png", "model.m3d"):
            if extra not in files and os.path.isfile(os.path.join(current["_dir"], extra)):
                files.append(extra)
        for name in files:
            ext = os.path.splitext(name)[1].lower()
            key = {".step": "step", ".stp": "step", ".cdw": "cdw", ".png": "sheet",
                   ".m3d": "native", ".pdf": "pdf"}.get(ext)
            if not key or os.path.basename(name) != name or (key == "sheet" and name != "sheet.png"):
                continue
            if (task["direction"] == "drawing_to_3d") != (key in ("step", "native")):
                continue
            source = os.path.join(current["_dir"], name)
            if os.path.isfile(source):
                mine[key] = artifacts.copy(source, os.path.join(folder, current["_slug"], "result" + ext))
        if mine.get("step"):
            mine["glb"] = artifacts.glb(mine["step"], "model.glb")
            add_native(artifacts, mine, mine.get("native"))
        entry["runs"][current["_slug"]] = mine
        mine["original_pdf"] = bool(mine.get("pdf"))
    entry["camera"] = render_previews(task, entry, artifacts)
    if task["direction"] == "drawing_to_3d" and entry["reference"]:
        os.remove(os.path.join(artifacts.out_dir, entry["reference"]["step"]))
        entry["reference"] = None
    return entry


def published_work(task, run):
    """Selected work the site shows: measured, or a completed comparison the judge left inconclusive."""
    if run.get("_score") is not None:
        return True
    return run_status(run) == "completed" and run_measurement(task, run) == "na:symdiff_inconclusive"


def missing_downloads(tasks, selected, entries):
    """Report absent media for published works and their inputs before publishing."""
    missing = []
    for task in tasks:
        task_id = task["id"]
        entry = entries[task_id]
        works = [run for run in selected[task_id] if published_work(task, run)]
        parts = []
        if not works:
            missing.append(f"{task_id}: no measured work")
        if task["direction"] != "3d_to_drawing":
            parts.append(("input", entry, ("pdf", "jpeg")))
        if task["direction"] != "drawing_to_3d":
            parts.append(("input", entry.get("reference") or {}, ("native", "step")))
        for run in works:
            slug = run["_slug"]
            # INVARIANT: an inconclusive comparison still ships its STEP; a KOMPAS file is optional
            # there because importing the STEP does not reproduce the work's geometry.
            # History: docs/decisions/bench.md#inconclusive-native
            if run_measurement(task, run) == "na:symdiff_inconclusive":
                required = ("step",)
            else:
                required = ("native", "step") if task["direction"] == "drawing_to_3d" else ("pdf", "jpeg")
            parts.append((slug, entry["runs"][slug], required))
        for name, part, required in parts:
            for key in required:
                if not part.get(key):
                    missing.append(f"{task_id}/{name}: {key}")
    return missing


def model_attempts(runs, task):
    """The counted attempt of a model + task pair and, separately, its measured value.

    INVARIANT: a pair has ONE counted attempt (its `official` one), so a task weighs once however many
    attempts its record holds; an attempt stopped by time, call limit or the environment is published
    in the history and stays out of every mean. History: docs/decisions/bench.md#methodology-v1
    """
    official = [run for run in runs
                if run.get("official") is True and run.get("role") != "reference"]
    chosen = official[-1] if official else None
    if chosen is None:
        return None, None
    value = metric_value(task, chosen)
    if run_status(chosen) in UNRATED_STATUSES or not isinstance(value, (int, float)):
        return chosen, None
    return chosen, value


def attempt_set(run):
    """Identity of the comparable set an attempt belongs to; a field that was not recorded stays None."""
    agent = run.get("agent") or {}
    return (run.get("suite_version"), run.get("methodology_version"),
            run.get("mcp_version") or run.get("version"), kompas_version(run),
            agent.get("kind"), agent.get("reasoning_effort"))


def token_sums(runs):
    """Input, output and cache tokens of a set of attempts; a field nothing recorded stays None."""
    sums = {"input": None, "output": None, "cache_read": None, "reasoning": None}
    for run in runs:
        tokens = run.get("tokens") or {}
        for name in sums:
            value = tokens.get(name)
            if isinstance(value, (int, float)):
                sums[name] = (sums[name] or 0) + int(value)
    return sums


def versions_of(runs):
    """The MCP and KOMPAS versions a set of attempts was made with, or None when none was recorded."""
    mcp = sorted({str(run.get("mcp_version") or run.get("version")) for run in runs
                  if run.get("mcp_version") or run.get("version")})
    kompas = sorted({kompas_version(run) for run in runs if kompas_version(run)})
    return {"mcp": ", ".join(mcp) if mcp else None,
            "kompas": ", ".join(kompas) if kompas else None}


def rating_rows(tasks, runs_by_task, suite):
    """One row per model in one direction: the published numbers and whether the model can be ranked.

    INVARIANT: the average is taken over TASKS, never over attempts; a row gets a place only when every
    published task of the direction has a measured result in ONE declared set of versions.
    History: docs/decisions/bench.md#leaderboard
    """
    keys = sorted({model_key(run) for task in tasks for run in runs_by_task[task["id"]]})
    rows = []
    for key in keys:
        sample = next(run for task in tasks for run in runs_by_task[task["id"]]
                      if model_key(run) == key)
        attempts, values = {}, {}
        for task in tasks:
            mine = [run for run in runs_by_task[task["id"]] if model_key(run) == key]
            chosen, value = model_attempts(mine, task)
            if chosen is None:
                continue
            attempts[task["id"]] = chosen
            if value is not None:
                values[task["id"]] = value
        # INVARIANT: only official attempts enter comparable-set statistics. The gallery is independent.
        if not attempts:
            continue
        ordered = [values[task["id"]] for task in tasks if task["id"] in values]
        seconds = [run["elapsed_s"] for run in attempts.values()
                   if isinstance(run.get("elapsed_s"), (int, float))]
        passes = sum(1 for run in attempts.values() if run_verdict(run) == "pass")
        row = {"key": key, "name": model_name(sample),
               "values": ordered, "done": len(values), "plan": len(tasks),
               "attempts": len(attempts), "passes": passes, "runs": list(attempts.values()),
               "mean": statistics.fmean(ordered) if ordered else None,
               "median": statistics.median(ordered) if ordered else None,
               "best": max(ordered) if ordered else None,
               "pass_rate": (passes / len(attempts)) if attempts else None,
               "seconds": statistics.median(seconds) if seconds else None,
               "tokens": token_sums(attempts.values()), "versions": versions_of(attempts.values()),
               "place": None, "ranked": None, "missing": [], "why": None}
        row["missing"] = [task["id"] for task in tasks if task["id"] not in values]
        groups = {}
        for task in tasks:
            run = attempts.get(task["id"])
            if run is not None and task["id"] in values:
                groups.setdefault(attempt_set(run), []).append(task["id"])
        for identity in groups:
            if (len(groups[identity]) == len(tasks) and identity[0] == suite["suite_version"]
                    and identity[1] == suite["methodology_version"]
                    and all(attempts[task["id"]].get("task_version") == suite["tasks"][task["id"]]
                            for task in tasks)):
                row["ranked"] = identity
                break
        if row["ranked"] is None:
            if row["missing"]:
                row["why"] = "missing"
            elif all(identity[0] is None and identity[1] is None for identity in groups):
                row["why"] = "unstamped"
            else:
                row["why"] = "sets"
        rows.append(row)
    return rows


def leaderboard(tasks, runs_by_task, suite):
    """The rating of each direction and the overall 50/50 where it is allowed."""
    tables = []
    for direction in DIRECTIONS:
        mine = [task for task in tasks if task.get("direction") == direction]
        if not mine:
            continue
        rows = rating_rows(mine, runs_by_task, suite)
        ranked = sorted([row for row in rows if row["ranked"] is not None],
                        key=lambda row: -row["mean"])
        for row in ranked:
            row["place"] = 1 + sum(1 for other in ranked if other["mean"] > row["mean"])
        tables.append({"direction": direction, "tasks": mine, "rows": rows})
    return {"tables": tables, "overall": overall_rows(tables)}


def overall_rows(tables):
    """The 50/50 rating: only a model ranked in EVERY direction, on one declared set, has a row.

    INVARIANT: 50 % of the score is building the part from a drawing, 50 % is the drawing itself, and
    the number is withheld rather than shown over a partial set. History: docs/decisions/bench.md#leaderboard
    """
    if len(tables) < 2:
        return []
    drawing = [table for table in tables if table["direction"] != "drawing_to_3d"]
    third = [table for table in tables if table["direction"] == "drawing_to_3d"]
    if not drawing or not third:
        return []
    keys = sorted({row["key"] for table in tables for row in table["rows"] if row["ranked"]})
    rows = []
    for key in sorted(keys):
        per = {}
        for table in tables:
            row = next((row for row in table["rows"] if row["key"] == key), None)
            if row is None or row["ranked"] is None:
                per = None
                break
            per[table["direction"]] = row
        if not per:
            continue
        third_values = per["drawing_to_3d"]["values"]
        drawing_values = [value for table in drawing for value in per[table["direction"]]["values"]]
        rows.append({"key": key, "name": per["drawing_to_3d"]["name"],
                     "score_3d": statistics.fmean(third_values),
                     "score_2d": statistics.fmean(drawing_values),
                     "overall": 0.5 * statistics.fmean(third_values)
                     + 0.5 * statistics.fmean(drawing_values)})
    ranked = sorted(rows, key=lambda row: -row["overall"])
    for row in rows:
        row["place"] = 1 + sum(1 for other in ranked if other["overall"] > row["overall"])
    return ranked


def clear_output(out_dir):
    """Make sure the output directory starts empty; returns the path the build writes into.

    INVARIANT: the build writes into an empty directory, so a page or a model of a task that is no
    longer published cannot survive from an earlier build. MEASURED: the stale `loop-*` pages and
    their twelve GLB were what an earlier release would have published. The directory is refused
    when it is the repository itself or one of its parents - a clean build deletes its output.
    """
    out_dir = os.path.abspath(out_dir)
    guarded = [os.path.abspath(ROOT)] + [os.path.dirname(os.path.abspath(ROOT))]
    if out_dir in guarded:
        raise SystemExit("site: --out %s would delete the repository" % out_dir)
    if os.path.isdir(out_dir):
        shutil.rmtree(out_dir)
    return out_dir


def generate(out_dir, tasks_dir=TASKS, results_dir=RESULTS, base=None, occt=None, verbose=True,
             previewer=None, suite=None, prepare_native=False, require_downloads=False,
             require_showcase=()):
    """Build the site into a CLEAN `out_dir`; returns the written page names."""
    if base is None:
        base = os.environ.get("KOMPAS_MCP_BENCH_DIR") or os.path.abspath(
            os.path.expanduser(os.path.join("~", "KompasMCP-bench")))
    tasks = load_tasks(tasks_dir)
    suite = suite or load_suite(tasks_dir=tasks_dir)
    # INVARIANT: the site and the runner must agree on the task set before any results are shown.
    for task in tasks:
        if not isinstance(suite["tasks"].get(task["id"]), int):
            raise SystemExit("site: published task %s is not declared in bench/suite.json" % task["id"])
    runs = load_runs(results_dir, {task["id"] for task in tasks})
    selected = {task["id"]: best_results(task, runs) for task in tasks}
    for task in tasks:
        for run in selected[task["id"]]:
            run["_cost"] = result_cost(task, run, runs)
            audit_path = os.path.join(run["_dir"], "audit.json")
            if os.path.isfile(audit_path):
                with open(audit_path, encoding="utf-8-sig") as handle:
                    run["_audit_full"] = json.load(handle)
    if require_showcase:
        require_showcases(selected, require_showcase, bench_module().product_version())
    out_dir = clear_output(out_dir)
    artifacts = Artifacts(out_dir, occt, verbose, previewer or (occt_previewer(occt) if occt else None),
                          prepare_native=prepare_native)
    entries = {}
    for task in tasks:
        task_id = task["id"]
        if verbose:
            say("task %s: %d models" % (task_id, len(selected[task_id])))
        entries[task_id] = collect(task, selected[task_id], artifacts, base, tasks_dir)
    drawing_downloads(artifacts, entries)
    if require_downloads or require_showcase:
        missing = missing_downloads(tasks, selected, entries)
        if missing:
            raise SystemExit("site: missing downloads: " + ", ".join(missing))
    for name in ("site.css", "site.js", "viewer.js"):
        artifacts.copy(os.path.join(ROOT, "scripts", "bench-site", name), name)
    for asset in ("logo/kompas3d-mcp.svg", "logo/kompas3d-icon.svg",
                  "openai-blossom-black-tight.svg", "claude-spark-clay.svg"):
        artifacts.copy(os.path.join(ROOT, "docs", "assets", asset), os.path.basename(asset))
    pages = load_helper("pages")
    findings = load_helper("findings").findings
    written = []
    for lang in ("ru", "en"):
        for name, content in pages.render(lang, tasks, selected, entries, findings, REPO_URL).items():
            write_text(os.path.join(out_dir, name), content)
            written.append(name)
    return written


def check_dashes(out_dir, names):
    """Line numbers of long dashes in the output: the guard `lint-dashes.py` does not read pages."""
    bad = []
    for name in names:
        with open(os.path.join(out_dir, name), encoding="utf-8") as handle:
            for lineno, line in enumerate(handle, 1):
                if any(char in line for char in "\u2012\u2013\u2014\u2015"):
                    bad.append("%s:%d" % (name, lineno))
    return bad


def broken_links(out_dir, names):
    """Relative links that name no file in the site: a page must not promise what it does not ship."""
    broken = []
    for name in names:
        text = read_text(os.path.join(out_dir, name))
        for target in re.findall(r'(?:href|src|data-glb)="([^"]+)"', text):
            if target.startswith(("http://", "https://", "#", "mailto:")):
                continue
            path = os.path.join(out_dir, target.split("#")[0].replace("/", os.sep))
            if not os.path.isfile(path):
                broken.append("%s -> %s" % (name, target))
    return broken


def fixture(root):
    """Two published tasks (a body and a drawing), one unpublished task and three runs."""
    tasks = {
        "korpus-3d": {"id": "korpus-3d", "kind": "3d", "title": "Корпус: модель",
                      "title_en": "Korpus: model", "direction": "drawing_to_3d",
                      "level": "advanced", "task_version": 1,
                      "prompt": "task.md", "inputs": ["inputs/drawing.png"],
                      "reference": {"kind": "step", "path": "reference.step", "units": "mm"},
                      "verify": {"kind": "geom", "tol_mm": 1.1, "align": "principal"},
                      "export": "out/model.step", "limits": {"max_calls": 10, "max_seconds": 60},
                      "reference_script": "../../examples/korpus-selfbuild/korpus_build.py",
                      "why_agent_fails": "Модель агента не читает мелкие надписи листа.",
                      "why_agent_fails_en": "The agent model cannot read the small labels.",
                      "publish": {"source": "fixture", "license": "fixture", "order": 1}},
        "korpus-2d": {"id": "korpus-2d", "kind": "2d", "title": "Корпус: чертёж",
                      "direction": "drawing_reproduction", "level": "advanced", "task_version": 1,
                      "prompt": "task.md", "inputs": ["inputs/drawing.png"],
                      "reference": {"kind": "step", "path": "reference.step", "units": "mm"},
                      "verify": {"kind": "drawing", "sheet": "a2", "orientation": "landscape",
                                 "scale": 1.0, "views": {"base": 1, "sections": 3},
                                 "dimensions": [24.0], "title": {"name": "Корпус",
                                                                "material": "Сталь"},
                                 "technical_demand": ["ТТ"]},
                      "export": "out/korpus.cdw", "limits": {"max_calls": 10, "max_seconds": 60},
                      "publish": {"source": "fixture", "license": "fixture", "order": 2}},
        "korpus-3d-to-2d": {"id": "korpus-3d-to-2d", "kind": "2d",
                            "title": "Корпус: чертёж по модели", "direction": "3d_to_drawing",
                            "level": "advanced", "task_version": 1,
                            "prompt": "task.md", "inputs": ["korpus_meh.m3d"],
                            "prepared": ["korpus_meh.m3d"],
                            "reference": {"kind": "step", "path": "reference.step", "units": "mm"},
                            "reference_sheet": "inputs/sheet.png",
                            "reference_script": "../../examples/korpus-selfbuild/korpus_draw.py",
                            "verify": {"kind": "drawing_score", "score_version": 1, "sheet": "a2",
                                       "orientation": "landscape", "scale": 1.0,
                                       "views": {"base": 1, "base_projection": "#Сверху",
                                                 "sections": [{"letter": "А", "angle_deg": 0}]},
                                       "dimensions": [63.5, 76.2],
                                       "title": {"name": "Корпус", "material": "Сталь"},
                                       "technical_demand": ["ТТ"],
                                       "critical": ["no_export", "no_model_view",
                                                    "foreign_model"]},
                            "export": "out/korpus.cdw",
                            "limits": {"max_calls": 10, "max_seconds": 60},
                            "publish": {"source": "fixture", "license": "fixture", "order": 3}},
        "not-published": {"id": "not-published", "kind": "3d", "title": "Черновик",
                          "prompt": "task.md", "inputs": [],
                          "reference": {"kind": "step", "path": "reference.step"},
                          "verify": {"kind": "geom"}, "export": "out/model.step",
                          "limits": {"max_calls": 1, "max_seconds": 1}},
    }
    for task_id, task in tasks.items():
        task_dir = os.path.join(root, "tasks", task_id)
        write_text(os.path.join(task_dir, "task.json"),
                   json.dumps(task, ensure_ascii=False, indent=2))
        write_text(os.path.join(task_dir, "task.md"), "Построй корпус, выгрузка: out/model.step")
        write_text(os.path.join(task_dir, "inputs", "drawing.png"), "png")
        write_text(os.path.join(task_dir, "reference.step"), "ISO-10303-21;")
    write_text(os.path.join(root, "tasks", "korpus-3d-to-2d", "korpus_meh.m3d"), "m3d")
    write_text(os.path.join(root, "tasks", "korpus-3d-to-2d", "inputs", "sheet.png"), "png")
    day = os.path.join(root, "results", "20261201-abcdef1")
    samples = [
        ("korpus-3d", "1", "fail", 81, 336288, 1468.5,
         {"verdict": "fail", "tolerance_mm": 1.1, "rows": [
             {"id": "volume", "status": "passed", "model": 100.0, "reference": 100.0},
             {"id": "hausdorff", "status": "failed", "model": 7.5, "reference": None,
              "deviation": 7.5, "tolerance": 1.1, "note": "distance"},
             {"id": "symdiff", "status": "passed", "model": 50.0, "reference": 0.0},
             {"id": "centroid", "status": "passed", "model": [0.5, 0.25, 24.5],
              "reference": [0.5, 0.25, 24.5], "deviation": 0.0, "tolerance": 1.1}]},
         ["model.step"]),
        ("korpus-3d", "2", "pass", 62, 168221, 868.6,
         {"verdict": "pass", "tolerance_mm": 1.1, "rows": [
             {"id": "volume", "status": "passed", "model": 100.0, "reference": 100.0},
             {"id": "hausdorff", "status": "passed", "model": 0.5, "reference": None,
              "deviation": 0.5, "tolerance": 1.1},
             {"id": "symdiff", "status": "inconclusive", "model": None, "reference": 0.0,
              "note": "boolean_inconsistent"}]},
         []),
        ("korpus-2d", "1", "partial", 30, 51925, 219.4,
         {"verdict": "partial", "score": 0.909, "items_passed": 10, "items_total": 11, "items": [
             {"id": "sheet_format", "passed": True, "expected": "a2", "read": "a2"},
             {"id": "dimensions", "passed": False, "expected": 24, "matched": 23}]},
         ["korpus.cdw"]),
        ("korpus-3d-to-2d", "1", "pass", 88, 700000, 300.0,
         {"verdict": "pass", "score": 0.86, "score_100": 86.0, "score_version": 1,
          "pass_threshold": 80, "critical": [], "missing": [76.2], "wrong": [12.0],
          "criteria": [{"id": "projections", "weight": 30, "points": 30, "passed": True,
                        "checks": []},
                       {"id": "dimensions", "weight": 30, "points": 26, "passed": False,
                        "checks": []},
                       {"id": "views_sections", "weight": 20, "points": 20, "passed": True,
                        "checks": []},
                       {"id": "technical_demand", "weight": 10, "points": 10, "passed": True,
                        "checks": []},
                       {"id": "layout", "weight": 10, "points": 10, "passed": True, "checks": []}],
          "items": [{"id": "dimensions_complete", "passed": False, "points": 26, "possible": 30,
                     "expected": "2 чисел", "read": "1 из 2"}]},
         ["korpus.cdw", "sheet.png"]),
    ]
    for task_id, repeat, verdict, calls, tokens, seconds, verify, copied in samples:
        run_dir = os.path.join(day, task_id, repeat)
        review = None
        audit = {"candidates": 0}
        if task_id == "korpus-3d":
            review = {"file": "out/mcp_review.json", "read": True, "error": None,
                      "findings": [{"tool": "kompas_extrude", "expected": "одно тело",
                                    "got": "два тела"}]}
            audit = {"calls": calls, "candidates": 2, "table_findings": 1,
                     "checks": {"6": "candidates"}, "review": review}
        result = {"task": task_id, "repeat": int(repeat), "task_version": 1,
                  "verdict": verdict, "reason": None,
                  "started_utc": "2026-12-01T0%s:00:00Z" % repeat, "elapsed_s": seconds,
                  "commit": "abcdef1234567890", "version": "0.19.0", "tree_dirty": False,
                  "build_stamp": "0.19.0+abcdef1234567890",
                  "suite_version": "fixture-set", "methodology_version": "1",
                  "official": (task_id, repeat) in (("korpus-3d", "1"), ("korpus-2d", "1"),
                                                    ("korpus-3d-to-2d", "1")),
                  "agent": {"provider": "fixture", "model": "flash"},
                  "calls": {"mcp_calls": calls}, "tokens": {"total": tokens},
                  "audit": audit, "artifacts_copied": copied, "verify": verify}
        if review:
            result["mcp_review"] = review
        # TEST: A bill, a tariff estimate and no cost at all: the three ways a run records its money.
        result["cost"] = {"korpus-3d-to-2d": {"usd": 1.25, "status": "actual"},
                          "korpus-2d": {"usd": 0.5, "status": "estimate"}}.get(task_id)
        write_text(os.path.join(run_dir, "result.json"),
                   json.dumps(result, ensure_ascii=False, indent=2))
        for name in copied:
            write_text(os.path.join(run_dir, name), "ISO-10303-21;" if name.endswith(".step") else "x")
    # TEST: an interrupted run must never replace a measured result.
    write_text(os.path.join(day, "korpus-2d", "2", "result.json"), json.dumps({
        "task": "korpus-2d", "repeat": 2, "task_version": 1, "verdict": "limit",
        "status": "limit", "official": False, "reason": "max_calls",
        "started_utc": "2026-12-01T02:00:00Z", "elapsed_s": 60.0, "suite_version": "fixture-set",
        "methodology_version": "1", "commit": "abcdef1234567890", "version": "0.19.0",
        "tree_dirty": False, "build_stamp": "0.19.0+abcdef1234567890",
        "agent": {"provider": "fixture", "model": "flash"}, "calls": {"mcp_calls": 10},
        "tokens": {}, "audit": {"candidates": 0}, "artifacts_copied": [], "verify": None,
        "cost": None}, ensure_ascii=False, indent=2))
    # TEST: audit.json carries the full findings; the page reads it while result.json keeps the summary.
    write_text(os.path.join(day, "korpus-3d", "1", "audit.json"), json.dumps({
        "generated_utc": "2026-12-01T01:00:00Z", "calls": 81, "candidates": 2,
        "checks_candidates": 1, "table_findings": 1,
        "checks": [{"id": "6", "title": "a refusal on a valid input", "status": "candidates",
                    "candidates": [{"seq": 2, "tool": "kompas_fillet", "class": "tool_defect",
                                    "code": "REFUSAL", "why": "refused"}]}],
        "review": {"file": "out/mcp_review.json", "read": True, "error": None,
                   "findings": [{"tool": "kompas_extrude", "expected": "одно тело",
                                 "got": "два тела"}]},
        "tools": [
            {"tool": "kompas_extrude", "calls": 4, "refused": {"INVALID_ARGUMENT": 1},
             "schema_refusals": 1, "repeats": 2, "warnings": 0, "false_success": 0, "review": 1,
             "classes": {"description_defect": 1},
             "findings": [{"kind": "refusal", "class": "description_defect", "seq": 3,
                           "why": "refusal INVALID_ARGUMENT"}]},
            {"tool": "kompas_get_context", "calls": 2, "refused": {}, "schema_refusals": 0,
             "repeats": 0, "warnings": 0, "false_success": 0, "review": 0, "classes": {},
             "findings": []}],
        "classes": {"description_defect": 1}}, ensure_ascii=False, indent=2))
    return day


def stub_previewer(reference, rendered, camera_path):
    """A stand-in for the OCCT renderer: writes the files the pages link to and one camera.

    INVARIANT: the self-test measures the PAGES, not the raster, so a picture has to exist and be
    named; that the camera comes from the reference box is `bench-site-preview.py --self-test`.
    """
    for item in rendered:
        write_text(item["png"], "png")
    camera = {"target": [0.0, 0.0, 10.0], "radius": 120.0, "theta": PREVIEW_ORBIT["theta"],
              "phi": PREVIEW_ORBIT["phi"], "field_of_view": FIELD_OF_VIEW}
    write_text(camera_path, json.dumps(camera, ensure_ascii=False, indent=2))
    return camera




def self_test():
    checks = []
    tasks_dir = None
    results_dir = None
    root = tempfile.mkdtemp(prefix="bench-site-")

    def check(ok, detail):
        say(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)

    def stub_glb(self, step_relative, name):
        relative = os.path.join(os.path.dirname(step_relative), name).replace(os.sep, "/")
        write_text(os.path.join(self.out_dir, relative), "glb")
        return relative

    def build(target=None):
        return generate(target or os.path.join(root, "site"), tasks_dir, results_dir,
                        base=os.path.join(root, "base"), occt=None, verbose=False,
                        previewer=stub_previewer, suite=suite)

    def refused(call, wanted):
        try:
            call()
        except SystemExit as exc:
            return wanted in str(exc)
        return False

    def read(name):
        return read_text(os.path.join(out, name))

    suite = {"suite_version": "fixture-set", "methodology_version": "1",
             "tasks": {"korpus-3d": 1, "korpus-2d": 1, "korpus-3d-to-2d": 1}}

    # TEST: the GLB tool needs OCCT, so the self-test stands in for it the way it does for previews.
    real_glb = Artifacts.glb
    Artifacts.glb = stub_glb
    try:
        fixture(root)
        tasks_dir = os.path.join(root, "tasks")
        results_dir = os.path.join(root, "results")
        out = os.path.join(root, "site")
        names = build()
        check(len(names) == 11, "pages written: %s" % ", ".join(names))
        home, english_home = read("index.ru.html"), read("index.en.html")
        task, english = read("task-korpus-3d.ru.html"), read("task-korpus-3d.en.html")
        drawing, scored_page = read("task-korpus-2d.ru.html"), read("task-korpus-3d-to-2d.ru.html")
        models = read("models.ru.html")
        every = "".join(read(name) for name in names)
        english_every = "".join(read(name) for name in names if ".en." in name)
        check(read("index.html") == home and "index.en.html" in home, "root and languages")
        check("Корпус" in home and "Korpus" in english and "Drawing to 3D" in english_home, "localized headings")
        check(all('src="kompas3d-mcp.svg"' in read(name) and 'href="kompas3d-icon.svg"' in read(name)
                  for name in names), "README logo and project icon on every page")
        check("Черновик" not in every and "not-published" not in every, "only published tasks")
        check(home.count("data-show=") == 3 and "data-action=\"expand\"" in home, "three examples and zoom")
        check("8123" not in every and "out/model.step" not in every and "C:\\\\" not in every,
              "no usage details, prompts or machine paths")
        check(all(value not in every.lower() for value in ("fail", "провал", "не пройден", 'id="history"',
                                                            "abcdef1", "токен", "версия mcp")),
              "no verdict, attempt history or machine metadata")
        # TEST: money appears only as the one result sum, never as a zero for a work without a cost.
        check("Стоимость результата: 1,25 USD" in every and "Result cost: 1.25 USD" in english_every
              and "0,00 USD" not in every and every.count("USD") == every.count("Стоимость результата")
              + every.count("Result cost"),
              "the work shows only its result cost")
        check("Поведение MCP" in task and "Находок аудита: 2" in task
              and "kompas_fillet" in task and "kompas_extrude" in task,
              "the task page shows the audit findings table")
        check("одно тело" in task and "два тела" in task, "the task page shows the model review")
        check("MCP behaviour" in english and "description defect" in english
              and "What the model expected" in english, "audit and review are localized")
        check("reference.glb" not in task and "reference.glb" in scored_page, "reference is only an input")
        check('data-glb="files/korpus-3d/fixture-flash/model.glb"' in home and 'data-camera=' in task,
              "interactive model and shared camera")
        check("60%" in home and "60%" in models and task.count("data-model=") == 1, "one measured example")
        check("90,9%" in drawing and "90.9%" in read("task-korpus-2d.en.html"), "localized drawing scores")
        check("86%" in scored_page and "26 / 30" in scored_page, "criterion points")
        check("input.png" in drawing and "result.png" in scored_page, "input and selected sheet")
        check(all('download="' in page and ".jpg" in page and ".pdf" in page for page in (drawing, task, scored_page)),
              "PDF and JPEG downloads")
        check(".step" in task and ".m3d" in scored_page and ".cdw" in drawing, "CAD files are downloadable")
        check("fixture-flash" in models and 'class="symbol"' in every, "icons and direct links")
        pretty_percent = load_helper("pages").pretty_percent
        check(pretty_percent(99.987) == "99.9%" and pretty_percent(60.0) == "60%"
              and pretty_percent(None) is None, "no rounding up to 100")
        check(refused(lambda: generate(os.path.join(root, "strict"), tasks_dir, results_dir,
                                       previewer=stub_previewer, suite=suite, require_downloads=True,
                                       verbose=False), "missing downloads"), "missing native file stops strict build")
        sheet_path = os.path.join(results_dir, "20261201-abcdef1", "korpus-2d", "1", "sheet.png")
        write_text(sheet_path, "png")
        build()
        check("result.png" in read("task-korpus-2d.ru.html"), "late sheet preview")
        os.remove(sheet_path)
        record = os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "1", "result.json")
        before = read_text(record)
        rejudged = json.loads(before)
        rejudged["verify"]["rows"] = [
            {"id": "volume", "status": "passed", "model": 100.0, "reference": 100.0},
            {"id": "hausdorff", "status": "failed", "deviation": 2.5, "tolerance": 1.1},
            {"id": "symdiff", "status": "passed", "model": 0.0, "reference": 0.0}]
        write_text(os.path.join(os.path.dirname(record), "rejudged.json"), json.dumps(rejudged))
        build()
        task = read("task-korpus-3d.ru.html")
        check("100%" in task and "2,5 мм" in task and "1,1 мм" in task, "rejudged geometry and deviation")
        check("2.5 mm" in read("task-korpus-3d.en.html"), "translated deviation")
        check(read_text(record) == before, "the recorded result file is not rewritten")
        os.remove(os.path.join(os.path.dirname(record), "rejudged.json"))
        # TEST: an older, stronger result replaces the official one together with its own CAD file.
        winner = json.loads(before)
        winner.update(official=False, started_utc="2026-11-01T00:00:00Z")
        winner["verify"]["rows"][2]["model"] = 20.0
        extra = os.path.join(os.path.dirname(os.path.dirname(record)), "3")
        write_text(os.path.join(extra, "result.json"), json.dumps(winner))
        write_text(os.path.join(extra, "model.step"), "winner")
        build()
        task = read("task-korpus-3d.ru.html")
        check("81,8%" in task and "60%" not in task and task.count('data-model="') == 1,
              "the highest score wins even when an official or newer record exists")
        check(read("files/korpus-3d/fixture-flash/result.step") == "winner", "the winner supplies the file")
        winner.update(agent={"provider": "google", "model": "Gemini"})
        write_text(os.path.join(extra, "result.json"), json.dumps(winner))
        build()
        task = read("task-korpus-3d.ru.html")
        check(task.count('data-model="') == 2 and "Gemini" in task and "60%" in task,
              "a second model gets an independent example")
        for agent, role in [(None, None), ({"model": "excluded"}, "reference")]:
            winner.update(agent=agent, role=role)
            write_text(os.path.join(extra, "result.json"), json.dumps(winner))
            build()
            check("81,8%" not in read("task-korpus-3d.ru.html"), "anonymous and reference builds are excluded")
        probe = {"id": "a", "verify": {"kind": "drawing"}}
        sample = {"_key": "1", "agent": {"model": "x"}, "task": "a", "verify": {"score": 0}, "status": "completed"}
        check(best_results(probe, [sample])[0]["_score"] == 0, "a measured zero remains zero")
        removed = {**sample, "_key": "old", "official": True, "verify": {"score": 1}}
        public = {**probe, "publish": {"exclude_runs": ["old"]}}
        check(best_results(public, [removed]) == [], "a withdrawn drawing stays out of the gallery")
        demo = {**sample, "role": "showcase", "official": False, "mcp_version": "1.2.3",
                "agent": {"model": "x", "model_id": "test/model"}}
        chosen = {"a": best_results(public, [removed, demo])}
        check(chosen["a"][0]["_key"] == demo["_key"], "the withdrawn sheet cannot displace the new one")
        check(require_showcases(chosen, ["a=test/model"], "1.2.3") is None, "release showcase matches")
        for key, version in (("a=test/model", "1.2.4"), ("a=other/model", "1.2.3"), ("b=test/model", "1.2.3")):
            check(refused(lambda: require_showcases(chosen, [key], version), "required showcase missing"),
                  "a different release, model or task prevents publication")
        for key, value in (("measurement", "na:unknown"), ("status", "timeout"), ("status", "limit")):
            check(best_results(probe, [{**sample, key: value}])[0]["_score"] is None, "missing score is not zero")
        check(best_results(probe, [sample, {**sample, "_key": "2"}])[0]["_key"] == "2", "stable tie break")
        # TEST: a measured task whose only work has an inconclusive shape comparison is still published,
        # and its downloads are required; a task without any work stays a refusal.
        sym = os.path.join(root, "inconclusive")
        sym_task = {"id": "one", "kind": "3d", "title": "Один", "title_en": "One",
                    "direction": "drawing_to_3d", "level": "advanced", "task_version": 1,
                    "prompt": "task.md", "inputs": ["inputs/drawing.png"],
                    "reference": {"kind": "step", "path": "reference.step", "units": "mm"},
                    "verify": {"kind": "geom", "tol_mm": 1.1}, "export": "out/model.step",
                    "limits": {"max_calls": 1, "max_seconds": 1},
                    "publish": {"source": "fixture", "license": "fixture", "order": 1}}
        write_text(os.path.join(sym, "tasks", "one", "task.json"),
                   json.dumps(sym_task, ensure_ascii=False, indent=2))
        write_text(os.path.join(sym, "tasks", "one", "task.md"), "Построй деталь")
        write_text(os.path.join(sym, "tasks", "one", "inputs", "drawing.png"), "png")
        write_text(os.path.join(sym, "tasks", "one", "reference.step"), "ISO-10303-21;")
        run_dir = os.path.join(sym, "results", "20261201-abcdef1", "one", "1")
        result = {"task": "one", "repeat": 1, "task_version": 1, "verdict": "fail", "status": "completed",
                  "reason": None, "started_utc": "2026-12-01T01:00:00Z", "elapsed_s": 60.0,
                  "suite_version": "fixture-set", "methodology_version": "1", "version": "0.19.0",
                  "official": True, "agent": {"provider": "fixture", "model": "flash"},
                  "artifacts_copied": ["model.step"],
                  "verify": {"rows": [{"id": "symdiff", "status": "inconclusive"}]}}
        write_text(os.path.join(run_dir, "result.json"), json.dumps(result, ensure_ascii=False, indent=2))
        write_text(os.path.join(run_dir, "model.step"), "ISO-10303-21;")
        sym_suite = {"suite_version": "fixture-set", "methodology_version": "1", "tasks": {"one": 1}}
        sym_out = os.path.join(sym, "site")
        names = generate(sym_out, os.path.join(sym, "tasks"), os.path.join(sym, "results"),
                         base=os.path.join(root, "base"), occt=None, verbose=False,
                         previewer=stub_previewer, suite=sym_suite, require_downloads=True)
        page = read_text(os.path.join(sym_out, "task-one.ru.html"))
        check("task-one.ru.html" in names and "Нет оценки" in page and "Нет измерения" in page,
              "only an inconclusive shape comparison still publishes the work honestly")
        check("result.step" in page and ".m3d" not in page
              and "Файл КОМПАС не выдаётся: импорт STEP прогона в КОМПАС "
                  "не воспроизводит его геометрию" in page,
              "an inconclusive work without native still publishes STEP with an honest note")
        os.remove(os.path.join(run_dir, "model.step"))
        check(refused(lambda: generate(os.path.join(sym, "site-strict"), os.path.join(sym, "tasks"),
                                       os.path.join(sym, "results"), base=os.path.join(root, "base"),
                                       occt=None, verbose=False, previewer=stub_previewer, suite=sym_suite,
                                       require_downloads=True), "missing downloads"),
              "an inconclusive work without STEP refuses the strict build")
        write_text(os.path.join(run_dir, "model.step"), "ISO-10303-21;")
        check(refused(lambda: generate(os.path.join(sym, "site-empty"), os.path.join(sym, "tasks"),
                                       os.path.join(sym, "no-results"), base=os.path.join(root, "base"),
                                       occt=None, verbose=False, previewer=stub_previewer, suite=sym_suite,
                                       require_downloads=True), "no measured work"),
              "a task without any work refuses the strict build")
        # TEST: A stale page and a stale model of an unpublished task must not survive a rebuild.
        write_text(os.path.join(out, "task-loop-pocket.ru.html"), "stale")
        write_text(os.path.join(out, "files", "loop-pocket", "model.glb"), "stale")
        names = build()
        check(not os.path.isfile(os.path.join(out, "task-loop-pocket.ru.html"))
              and not os.path.isfile(os.path.join(out, "files", "loop-pocket", "model.glb")),
              "the build writes into an empty directory: a stale page and GLB are gone")
        bad = check_dashes(out, names)
        check(not bad, "no long dashes in the output%s" % (": " + ", ".join(bad) if bad else ""))
        missing = broken_links(out, names)
        check(not missing, "every relative link names a shipped file%s"
              % (": " + ", ".join(missing) if missing else ""))
        # TEST: Refusals: no renderer, and a published task that breaks the level rule.
        check(refused(lambda: generate(os.path.join(root, "no-preview"), tasks_dir, results_dir,
                                       base=os.path.join(root, "base"), occt=None, verbose=False,
                                       suite=suite),
                      "previews"),
              "a build without the renderer refuses instead of publishing without previews")
        task_path = os.path.join(tasks_dir, "korpus-3d", "task.json")
        original = read_text(task_path)
        broken = json.loads(original)
        broken["level"] = "basic"
        write_text(task_path, json.dumps(broken, ensure_ascii=False, indent=2))
        check(refused(lambda: generate(os.path.join(root, "no-level"), tasks_dir, results_dir,
                                       base=os.path.join(root, "base"), occt=None, verbose=False,
                                       previewer=stub_previewer, suite=suite),
                      "advanced or expert"),
              "a published task below advanced stops the build")
        pending = json.loads(original)
        pending["reference"] = {"kind": "pending", "why": "the reference is built later"}
        write_text(task_path, json.dumps(pending, ensure_ascii=False, indent=2))
        check(refused(lambda: generate(os.path.join(root, "pending"), tasks_dir, results_dir,
                                       base=os.path.join(root, "base"), occt=None, verbose=False,
                                       previewer=stub_previewer, suite=suite),
                      "pending"),
              "a published task with a pending reference stops the build")
        write_text(task_path, original)
        # TEST: the aggregator on its own - a task weighs once, a stopped attempt stays out, a set
        # without its version is shown without a place, and an unknown cost is never a zero.
        def probe_task(task_id):
            return {"id": task_id, "direction": "drawing_reproduction", "level": "advanced",
                    "title": task_id, "verify": {"kind": "drawing"}}

        def probe_run(score, **extra):
            run = {"agent": {"kind": "openrouter", "model": "probe", "model_id": "probe/model"},
                   "official": True, "status": "completed", "verdict": "pass",
                   "suite_version": "fixture-set", "methodology_version": "1", "task_version": 1,
                   "mcp_version": "0.19.0", "elapsed_s": 60.0, "cost": None,
                   "tokens": {"input": 10, "output": 5, "cache_read": 0},
                   "verify": {"score": score}}
            run.update(extra)
            return run

        probe = {"suite_version": "fixture-set", "methodology_version": "1",
                 "tasks": {"one": 1, "two": 1}}
        board = leaderboard([probe_task("one"), probe_task("two")],
                            {"one": [probe_run(1.0), probe_run(0.0)], "two": [probe_run(0.5)]},
                            probe)
        row = board["tables"][0]["rows"][0]
        check(abs(row["mean"] - 25.0) < 1e-9 and row["done"] == 2 and row["place"] == 1,
              "a task with two attempts weighs once: the average is over tasks, not attempts")
        board = leaderboard([probe_task("one"), probe_task("two")],
                            {"one": [probe_run(1.0)],
                             "two": [probe_run(0.9, status="limit", verdict="limit")]}, probe)
        row = board["tables"][0]["rows"][0]
        check(abs(row["mean"] - 100.0) < 1e-9 and row["done"] == 1 and row["place"] is None
              and row["why"] == "missing",
              "an attempt stopped by the limit stays out of the average and the places")
        board = leaderboard([probe_task("one")],
                            {"one": [probe_run(1.0, suite_version=None, methodology_version=None)]},
                            probe)
        row = board["tables"][0]["rows"][0]
        check(row["place"] is None and row["why"] == "unstamped",
              "a result recorded without the set version is shown without a place")
        # MEASURED: `kompas_health` names `application_version` as null before `kompas_connect` answers
        # with the real one, so the reader skips the empty answer instead of reporting "no version".
        probe_dir = os.path.join(root, "probe-run")
        write_text(os.path.join(probe_dir, "calls.jsonl"), "\n".join([
            json.dumps({"text": 'kompas_health: succeeded\n'
                               '{"result": {"application": {"application_version": null}}}'}),
            json.dumps({"text": 'kompas_connect: succeeded\n'
                               '{"result": {"application": {"application_version": "24.0.7.0"}}}'}),
        ]) + "\n")
        check(kompas_version({"_dir": probe_dir}) == "24.0.7.0",
              "the KOMPAS version comes from the connect answer, not from the empty health answer")
    finally:
        Artifacts.glb = real_glb
        shutil.rmtree(root, ignore_errors=True)

    # TEST: one source of a task version - its `task.json`; the declared set names only the tasks, so
    # the two files cannot disagree silently. History: docs/decisions/bench.md#leaderboard
    with tempfile.TemporaryDirectory(prefix="bench-suite-") as temp:
        write_text(os.path.join(temp, "tasks", "one", "task.json"),
                   json.dumps({"id": "one", "task_version": 3}))
        declared = os.path.join(temp, "suite.json")
        write_text(declared, json.dumps({"suite_version": "s", "methodology_version": "m",
                                         "tasks": [{"id": "one"}, {"id": "gone"}]}))
        loaded = load_suite(declared, os.path.join(temp, "tasks"))
    check(loaded["tasks"] == {"one": 3, "gone": None},
          "the declared set takes every task version from task.json")
    say("%d checks, %d failed" % (len(checks), len(checks) - sum(checks)))
    return 0 if all(checks) else 1


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", default=os.path.join(ROOT, "artifacts", "bench-site"))
    parser.add_argument("--tasks", default=TASKS)
    parser.add_argument("--results", default=RESULTS)
    parser.add_argument("--base", default=None, help="the bench base directory (references)")
    parser.add_argument("--occt-python", default=os.environ.get("KOMPAS_MCP_OCCT_PYTHON"))
    parser.add_argument("--prepare-native", action="store_true",
                        help="use KOMPAS to import and validate missing .m3d downloads")
    parser.add_argument("--require-downloads", action="store_true",
                        help="require PDF and JPEG for sheets, KOMPAS and STEP for parts")
    parser.add_argument("--require-showcase", metavar="TASK=MODEL_ID", action="append", default=[],
                        help="require a selected demonstration on the product release and all downloads")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args(argv)
    if args.self_test:
        return self_test()
    occt = args.occt_python if args.occt_python and os.path.isfile(args.occt_python) else None
    if not occt:
        raise SystemExit("site: --occt-python is required to build the 3D models")
    out = os.path.abspath(args.out)
    names = generate(out, os.path.abspath(args.tasks), os.path.abspath(args.results),
                     args.base, occt, prepare_native=args.prepare_native, require_downloads=args.require_downloads,
                     require_showcase=args.require_showcase)
    bad = check_dashes(out, names)
    if bad:
        raise SystemExit("site: long dashes in the output: %s" % ", ".join(bad))
    missing = broken_links(out, names)
    if missing:
        raise SystemExit("site: pages link to files that are not on the site: %s"
                         % ", ".join(missing))
    say("site: %d pages in %s" % (len(names), out))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
