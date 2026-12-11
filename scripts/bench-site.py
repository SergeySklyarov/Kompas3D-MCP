"""Static site of the benchmark: tasks, runs, verdicts and 3D models, built from the result files.

WHY THIS EXISTS. The benchmark is published as a site that is REBUILT from `bench/results` whenever a
release is prepared (`coverage/solid-v24/implementation-plan.md`, map point 8). Every number on a page
is read from a result file, so a page cannot drift from what the judge measured, and no number is
typed into a template.

WHAT IS PUBLISHED. A task appears only when its `task.json` carries `publish` (`source` and `license`
come from there); a task without the field stays off the site. A run appears whenever its
`result.json` exists: failed, partial, timed-out and over-limit runs are shown as such, never dropped.
The site goes to a directory outside git (`artifacts/bench-site` by default).

WHAT A PAGE SHOWS. Verdict, tolerance, the judge's assertions, the agent route, calls, tokens, time,
server and KOMPAS versions, every run of the task with a scored/other mark, downloads of the input
and of the agent's output, and the reference and the agent's body as GLB.

A task page also carries the tool ceiling when the task has a reference run
(`bench/results/<day>/reference/`): the same Host, tools and judge, with the task's own script instead
of the model. That run is not part of the pass share, the verdict counts or the runs table; the home
page marks it separately. The paragraph explaining the agent's FAIL is the task's own text
(`why_agent_fails`), so no wording lives in a template.

LIMIT: no deviation map. The judge reports a two-sided Hausdorff distance and the symmetric-difference
volume over sampled surfaces, not a distance per point; the page says that instead of estimating one.
LIMIT: GLB needs the OCCT environment (`--occt-python`), which lives outside the product tree; a
build without it is refused, because a page promising a 3D view and showing none is worse than none.

Usage:
  PY -I scripts/bench-site.py --self-test
  PY -I scripts/bench-site.py --out artifacts/bench-site --occt-python <venv>\\Scripts\\python.exe

Exit code 0 - built or self-test passed, 1 - refused.
"""

import argparse
import datetime
import html
import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BENCH = os.path.join(ROOT, "bench")
TASKS = os.path.join(BENCH, "tasks")
RESULTS = os.path.join(BENCH, "results")
GLB_TOOL = os.path.join(ROOT, "scripts", "bench-site-glb.py")
REPO_URL = "https://github.com/SergeySklyarov/Kompas3D-MCP"
VIEWER_VERSION = "4.1.0"
VIEWER_URL = ("https://unpkg.com/@google/model-viewer@%s/dist/model-viewer.min.js"
              % VIEWER_VERSION)
# The integrity value is the SHA-384 of the pinned file, so a changed CDN file stops the viewer
# instead of running silently. DOC: model-viewer, Apache-2.0 (docs/decisions/bench.md#site).
VIEWER_INTEGRITY = "sha384-T4vc5AP9W2o3EVVQC6Is5mbKqFE2eysxg1XHwaZLquK0SjtY+4cLHoN3j1mK/MmB"
# The paragraph about the agent's FAIL links here: the source names the measurement and the limits.
# History: docs/decisions/bench.md#reference-run
WHY_AGENT_FAILS_SOURCE = REPO_URL + "/blob/main/docs/decisions/bench.md#reference-run"
VERDICTS = ("pass", "partial", "fail", "error", "timeout", "limit")
LANG_NAMES = {"ru": "Русский", "en": "English"}

CSS = """
body{font:15px/1.5 -apple-system,Segoe UI,Roboto,sans-serif;margin:0;color:#1d1d1f;background:#fff}
main{max-width:1080px;margin:0 auto;padding:24px 20px 64px}
header{border-bottom:1px solid #e5e5e5;margin-bottom:24px;padding-bottom:12px}
h1{font-size:28px;margin:10px 0 6px}
h2{font-size:20px;margin:28px 0 10px;border-bottom:1px solid #eee;padding-bottom:4px}
h3{font-size:16px;margin:16px 0 6px}
a{color:#0b57d0;text-decoration:none}
a:hover{text-decoration:underline}
nav{font-size:13px;color:#666}
.badge{display:inline-block;padding:1px 7px;border-radius:9px;font-size:12px;color:#fff}
.pass{background:#1a7f37}.partial{background:#bf8700}.fail{background:#b42318}
.error{background:#8250df}.timeout{background:#6e7781}.limit{background:#9a6700}
table{border-collapse:collapse;width:100%;font-size:13px;margin:8px 0}
th,td{border-bottom:1px solid #eee;padding:4px 6px;text-align:left;vertical-align:top}
th{background:#fafafa;font-weight:600}
td.num{white-space:nowrap}
.svc{color:#999}
.meta{color:#555;font-size:13px}
.mono{font-family:Consolas,monospace}
pre.prompt{white-space:pre-wrap;background:#f6f8fa;padding:14px;border-radius:6px;font-size:13px}
.model{width:100%;height:400px;background:#f2f4f7;border-radius:8px}
.viewers{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:20px}
@media (max-width:820px){.viewers{grid-template-columns:1fr}}
details{margin:6px 0;border-bottom:1px solid #f0f0f0}
summary{cursor:pointer;padding:4px 0}
.thumbs img{max-height:220px;border:1px solid #ddd;border-radius:4px}
.thumbs figure{display:inline-block;vertical-align:top;margin:8px 10px 8px 0}
figcaption{font-size:12px;color:#666}
footer{margin-top:40px;border-top:1px solid #e5e5e5;padding-top:12px;color:#666;font-size:12px}
"""

TEXT = {
    "ru": {
        "lang": "ru", "other_lang": "en",
        "site_title": "Benchmark агента KompasMCP",
        "lead": "Задачи, прогоны и вердикты прибора сверки. Каждое число страницы прочитано из "
                "файлов результатов в `bench/results`.",
        "built": "Сайт собран", "server": "Версия сервера", "repo": "Репозиторий",
        "tasks": "Задачи", "task": "Задача", "runs": "прогонов", "repeats": "повторов",
        "pass_share": "доля успеха", "last_run": "последний прогон", "verdict": "вердикт",
        "tolerance": "допуск", "assertions": "Утверждения сверки", "assignment": "Задание",
        "input": "Вход", "files": "Файлы", "outputs": "Выход агента",
        "models": "Модели", "model_reference": "Эталон", "model_agent": "Модель агента",
        "choose_run": "прогон", "agent": "Модель LLM", "calls": "вызовы", "tokens": "токены",
        "seconds": "время, с", "kompas": "КОМПАС", "started": "начат", "commit": "коммит",
        "scored": "зачётный", "other": "прочий", "service": "служебная",
        "scored_note": "Зачётный прогон - дерево было чистым, и подпись сборки называет тот же "
                       "коммит. Прочие прогоны показаны наравне и из доли успеха не исключены.",
        "no_runs": "Прогонов этой задачи пока нет.",
        "no_models": "У прогонов этой задачи нет выгруженной модели.",
        "reference_step": "STEP эталона", "back": "Все задачи",
        "reference_original": "исходный STEP эталона",
        "reference_units_note": "единицы объявлены в самом файле; сверка идёт по миллиметровому "
                                "перевыпуску.",
        "source": "источник", "license": "лицензия", "kind": "вид",
        "expected": "ожидалось", "read": "прочитано", "model": "модель",
        "reference": "эталон", "deviation": "отклонение",
        "deviation_title": "Карта отклонений",
        "deviation_note": "Не строится: прибор сверки считает двустороннее расстояние Хаусдорфа по "
                          "выборке поверхности и объём симметричной разности, а расстояний по "
                          "точкам не выдаёт. Оценку вместо карты страница не рисует.",
        "centroid_note": "Строка `centroid` при выравнивании principal совмещает центры масс: она "
                         "служебная, форма по ней не судится.",
        "viewer_missing": "3D не собрано: сайт собран без `--occt-python`.",
        "rejudged": "пересуживался", "audit": "кандидаты-дефекты", "score": "доля пунктов",
        "items": "пункты", "dimensions": "размеры",
        "tool_ceiling": "Граница инструментов: сборка без агента",
        "tool_ceiling_note": "Тот же Хост, те же инструменты и тот же судья, но вместо модели - "
                             "сценарий из репозитория. Прогон показан отдельно: он не входит в долю "
                             "успеха, счёт вердиктов и таблицу прогонов агента.",
        "without_agent": "без агента", "scenario": "сценарий",
        "why_agent_fails": "Почему агент не проходит",
        "reference_model": "Модель без агента",
        "reference_run": "опорный прогон",
        "reference_files": "Файлы опорного прогона",
    },
    "en": {
        "lang": "en", "other_lang": "ru",
        "site_title": "KompasMCP agent benchmark",
        "lead": "Tasks, runs and verdicts of the comparison instrument. Every number on a page is "
                "read from the result files under `bench/results`.",
        "built": "Site built", "server": "Server version", "repo": "Repository",
        "tasks": "Tasks", "task": "Task", "runs": "runs", "repeats": "repeats",
        "pass_share": "pass share", "last_run": "last run", "verdict": "verdict",
        "tolerance": "tolerance", "assertions": "Assertions of the comparison",
        "assignment": "Task statement", "input": "Input", "files": "Files",
        "outputs": "Agent output", "models": "Models", "model_reference": "Reference",
        "model_agent": "Agent model", "choose_run": "run", "agent": "LLM model",
        "calls": "calls", "tokens": "tokens", "seconds": "time, s", "kompas": "KOMPAS",
        "started": "started", "commit": "commit", "scored": "scored", "other": "other",
        "service": "service",
        "scored_note": "Scored means a clean tree and a build stamp naming the same commit. Other "
                       "runs are shown on equal terms and are not excluded from the pass share.",
        "no_runs": "This task has no runs yet.",
        "no_models": "The runs of this task have no exported model.",
        "reference_step": "reference STEP", "back": "All tasks",
        "reference_original": "original reference STEP",
        "reference_units_note": "units are declared inside the file; the verdict is given against "
                                "the millimetre re-export.",
        "source": "source", "license": "license", "kind": "kind",
        "expected": "expected", "read": "read", "model": "model",
        "reference": "reference", "deviation": "deviation",
        "deviation_title": "Deviation map",
        "deviation_note": "Not drawn: the comparison instrument reports a two-sided Hausdorff "
                          "distance over surface samples and the symmetric-difference volume, but no "
                          "distance per point. The page does not estimate one instead.",
        "centroid_note": "The `centroid` row under principal alignment moves the centres of mass "
                         "together: it is a service row, form is not judged by it.",
        "viewer_missing": "3D not built: the site was built without `--occt-python`.",
        "rejudged": "rejudged", "audit": "defect candidates", "score": "item share",
        "items": "items", "dimensions": "dimensions",
        "tool_ceiling": "Tool ceiling: build without an agent",
        "tool_ceiling_note": "The same Host, the same tools and the same judge, but a script from the "
                             "repository instead of the model. The run is shown separately: it is not "
                             "part of the pass share, the verdict counts or the agent run table.",
        "without_agent": "without an agent", "scenario": "scenario",
        "why_agent_fails": "Why the agent fails",
        "reference_model": "Model without an agent",
        "reference_run": "reference run",
        "reference_files": "Reference run files",
    },
}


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


def product_version():
    match = re.search(r"<Version>\s*([^<\s]+)\s*</Version>",
                      read_text(os.path.join(ROOT, "Directory.Build.props")))
    if not match:
        raise SystemExit("site: no <Version> in Directory.Build.props")
    return match.group(1)


def esc(value):
    return html.escape("" if value is None else str(value), quote=True)


def fmt_number(value):
    """A number as a page shows it: whole numbers plain, fractions to three digits, tiny scientific."""
    if value is None:
        return "-"
    if isinstance(value, bool):
        return "yes" if value else "no"
    if isinstance(value, int):
        return str(value)
    if isinstance(value, float):
        if value != 0 and abs(value) < 1e-4:
            return "%.2e" % value
        if abs(value - round(value)) < 1e-9:
            return str(int(round(value)))
        return ("%.3f" % value).rstrip("0").rstrip(".")
    return str(value)


def short(value):
    """One cell for a judge value: a scalar, a list, or the face-kind map of the topology row."""
    if isinstance(value, dict):
        return ", ".join("%s %s" % (key, short(item)) for key, item in value.items())
    if isinstance(value, (list, tuple)):
        return "[" + ", ".join(short(item) for item in value) + "]"
    return fmt_number(value)


def badge(verdict):
    name = verdict if verdict in VERDICTS else "error"
    return '<span class="badge %s">%s</span>' % (name, esc(verdict or "unknown"))


def task_title(task, lang):
    """The page title in the page language: `title_en` when the task carries one, else `title`."""
    if lang == "en" and task.get("title_en"):
        return task["title_en"]
    return task["title"]


def load_tasks(tasks_dir):
    published = []
    for name in sorted(os.listdir(tasks_dir)):
        path = os.path.join(tasks_dir, name, "task.json")
        if not os.path.isfile(path):
            continue
        task = json.loads(read_text(path))
        if not task.get("publish"):
            continue
        published.append(task)
    published.sort(key=lambda item: (item["publish"].get("order", 99), item["id"]))
    return published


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
                result = json.loads(read_text(path))
                result["_day"] = day
                result["_repeat"] = repeat
                result["_dir"] = run_dir
                result["_key"] = "%s-%s" % (day, repeat)
                runs.append(result)
    runs.sort(key=lambda item: (item.get("started_utc") or "", item["_day"], item["_repeat"]))
    return runs


def load_reference_runs(results_dir, task_ids):
    """The reference run of each task, read from the `reference/` subdirectory of a day.

    INVARIANT: a reference run is not an agent run. It lives one directory level deeper than
    `load_runs` reads, and only a result whose `role` is `reference` is taken here, so the pass share,
    the verdict counts and the runs table cannot move because of it.
    History: docs/decisions/bench.md#reference-run
    """
    found = {}
    if not os.path.isdir(results_dir):
        return found
    for day in sorted(os.listdir(results_dir)):
        day_dir = os.path.join(results_dir, day)
        root = os.path.join(day_dir, "reference")
        if not os.path.isdir(root):
            continue
        for name in sorted(os.listdir(root)):
            task_dir = os.path.join(root, name)
            if not os.path.isdir(task_dir) or name not in task_ids:
                continue
            for repeat in sorted(os.listdir(task_dir)):
                run_dir = os.path.join(task_dir, repeat)
                path = os.path.join(run_dir, "result.json")
                if not os.path.isfile(path):
                    continue
                result = json.loads(read_text(path))
                if result.get("role") != "reference" or result.get("task") != name:
                    continue
                result["_day"] = day
                result["_repeat"] = repeat
                result["_dir"] = run_dir
                result["_key"] = "%s-%s" % (day, repeat)
                # A later day replaces an earlier one: the page shows the newest reference run.
                found[name] = result
    return found


def kompas_version(run_dir):
    """KOMPAS version from the run's call journal: the `kompas_connect` answer names it."""
    path = os.path.join(run_dir, "calls.jsonl")
    if not os.path.isfile(path):
        return None
    with open(path, encoding="utf-8") as handle:
        for line in handle:
            if "application_version" not in line:
                continue
            try:
                record = json.loads(line)
            except ValueError:
                continue
            if record.get("tool") != "kompas_connect":
                continue
            application = ((record.get("structured") or {}).get("result") or {}).get("application")
            if application:
                return application.get("application_version")
    return None


def audit_candidates(run_dir, run):
    """Defect candidates from the run's own `audit.json`, falling back to the copy inside result."""
    path = os.path.join(run_dir, "audit.json")
    if os.path.isfile(path):
        try:
            report = json.loads(read_text(path))
        except ValueError:
            report = None
        if isinstance(report, dict) and report.get("candidates") is not None:
            return report["candidates"]
    return (run.get("audit") or {}).get("candidates")


def scored(run):
    """A run counts as scored when its tree was clean and the build stamp names the same commit."""
    stamp = run.get("build_stamp") or ""
    commit = run.get("commit") or ""
    return run.get("tree_dirty") is False and bool(commit) and stamp.endswith(commit)


def verdict_counts(runs):
    counts = {name: 0 for name in VERDICTS}
    for run in runs:
        name = run.get("verdict") or "error"
        counts[name] = counts.get(name, 0) + 1
    return counts


def pass_share(runs):
    if not runs:
        return 0.0
    return sum(1 for run in runs if run.get("verdict") == "pass") / len(runs)


def run_line(run):
    """One line naming a run: repeat, verdict, start date, commit."""
    return "%s · %s · %s · %s" % (run["_repeat"], run.get("verdict") or "unknown",
                                  (run.get("started_utc") or "-")[:16].replace("T", " "),
                                  (run.get("commit") or "-")[:8])


class Artifacts:
    """Files copied into the site, and the GLB built next to them."""

    def __init__(self, out_dir, occt, verbose):
        self.out_dir = out_dir
        self.occt = occt
        self.verbose = verbose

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
        return relative


def bench_module():
    """`bench-run.py` as a module: the site shows the reference that the verdict was given against."""
    spec = importlib.util.spec_from_file_location(
        "bench_run", os.path.join(ROOT, "scripts", "bench-run.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def reference_step(task, base, occt):
    """The STEP the judge compares against: the declared file, or its millimetre re-export.

    The re-export is `bench-run.py`'s own rule (the korpus original declares INCH over inch numbers,
    and applying the declared unit twice would be wrong). Without OCCT - the self-test only - the
    declared file is used as it is.
    """
    bench = bench_module()
    bench.BASE_ACTIVE = base
    reference = task["reference"]
    if reference.get("kind") == "geom_family":
        return bench.build_reference_family(task, occt) if occt else None
    if occt:
        return bench.reference_path(task["id"], task, base, occt)
    source = bench.resolve(task["id"], reference["path"])
    return source if os.path.isfile(source) else None


def original_reference(task, compared):
    """The declared reference file when the verdict was given against a re-export of it.

    MEASURED: the korpus reference declares INCH over inch numbers, so `bench-run.py` judges against
    a millimetre re-export; publishing only that copy would hide the task's source material. The
    units are stated by the task's own note, because only the task knows what its file declares.
    """
    declared = task["reference"]
    if declared.get("kind") != "step" or not declared.get("path"):
        return None
    source = os.path.abspath(os.path.join(TASKS, task["id"], declared["path"]))
    if not os.path.isfile(source) or not compared or not os.path.isfile(compared):
        return None
    if os.path.samefile(source, compared):
        return None
    return source


def collect(task, runs, artifacts, base):
    """Copy the published files of one task and build its GLB; return what the page links to."""
    entry = {"inputs": [], "reference": None, "runs": {}}
    for item in task.get("inputs") or []:
        source = os.path.abspath(os.path.join(TASKS, task["id"], item))
        if not os.path.isfile(source):
            continue
        name = os.path.basename(source)
        relative = artifacts.copy(source, os.path.join("files", task["id"], name))
        entry["inputs"].append({"path": relative, "name": name})
    source = reference_step(task, base, artifacts.occt)
    if source and os.path.isfile(source):
        relative = artifacts.copy(source, os.path.join("files", task["id"], "reference.step"))
        entry["reference"] = {"step": relative,
                              "glb": artifacts.glb(relative, "reference.glb"),
                              "note": task["reference"].get("original_note"),
                              "note_en": task["reference"].get("original_note_en")}
        original = original_reference(task, source)
        if original:
            entry["reference"]["original"] = artifacts.copy(
                original, os.path.join("files", task["id"], "reference-original.step"))
    for current in runs:
        mine = {"files": [], "glb": None, "step": None}
        for name in current.get("artifacts_copied") or []:
            if os.path.splitext(name)[1].lower() not in (".step", ".cdw"):
                continue
            source = os.path.join(current["_dir"], name)
            if not os.path.isfile(source):
                continue
            relative = artifacts.copy(source, os.path.join("files", task["id"],
                                                           current["_key"], name))
            mine["files"].append({"path": relative, "name": name})
            if name.lower().endswith(".step"):
                mine["step"] = relative
                mine["glb"] = artifacts.glb(relative, "model.glb")
        entry["runs"][current["_key"]] = mine
    return entry


def collect_reference(task, run, artifacts):
    """Copy the reference run's export and build its GLB, next to the agent's models.

    A reference run has no `.cdw` output; only its STEP is published, under its own `reference/`
    directory so a name cannot collide with an agent run of the same day.
    """
    entry = {"files": [], "glb": None, "step": None}
    if not run:
        return entry
    for name in run.get("artifacts_copied") or []:
        if os.path.splitext(name)[1].lower() != ".step":
            continue
        source = os.path.join(run["_dir"], name)
        if not os.path.isfile(source):
            continue
        relative = artifacts.copy(source, os.path.join("files", task["id"], "reference", name))
        entry["files"].append({"path": relative, "name": name})
        entry["step"] = relative
        entry["glb"] = artifacts.glb(relative, "model.glb")
    return entry


def page(text, title, body, canonical):
    """The shell every page shares: navigation, heading, language switch, viewer script."""
    other = TEXT[text["other_lang"]]
    header = ('<header><nav><a href="index.%s.html">%s</a> · <a href="%s">%s</a> · '
              '<a href="%s.%s.html">%s</a></nav><h1>%s</h1></header>'
              % (esc(text["lang"]), esc(text["site_title"]), esc(REPO_URL), esc(text["repo"]),
                 esc(canonical), esc(text["other_lang"]), esc(LANG_NAMES[other["lang"]]),
                 esc(title)))
    script = ""
    if "<model-viewer" in body:
        script = ('<script type="module" src="%s" integrity="%s" crossorigin="anonymous">'
                  '</script>' % (esc(VIEWER_URL), esc(VIEWER_INTEGRITY)))
    if 'id="run-select"' in body:
        script += ('<script>var s=document.getElementById("run-select"),'
                   'm=document.getElementById("agent-model");'
                   'if(s&&m)s.addEventListener("change",function(){m.setAttribute("src",this.value)});'
                   '</script>')
    return ("<!DOCTYPE html>\n<html lang=\"%s\"><head><meta charset=\"utf-8\">"
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            "<title>%s</title><style>%s</style></head><body><main>%s%s"
            "<footer>%s · <a href=\"%s\">%s</a></footer></main>%s</body></html>\n"
            % (esc(text["lang"]), esc(title), CSS, header, body, esc(text["site_title"]),
               esc(REPO_URL), esc(REPO_URL), script))


def page_meta(text, built, version):
    return '<p class="meta">%s %s · %s %s</p>' % (esc(text["server"]), esc(version),
                                                  esc(text["built"]), esc(built))


def landing_page(text):
    """The site root: GitHub Pages answers `/` with `index.html` only, and the site has a page per
    language, so the root points at the Russian home page and offers the English one.

    INVARIANT: the root URL opens the site. The README links there, so a 404 at `/` would make the
    link dead for every reader.
    """
    return ('<!DOCTYPE html>\n<html lang="ru"><head><meta charset="utf-8">'
            '<meta name="viewport" content="width=device-width, initial-scale=1">'
            '<meta http-equiv="refresh" content="0; url=index.ru.html">'
            '<title>%s</title></head><body><p><a href="index.ru.html">Русский</a> · '
            '<a href="index.en.html">English</a></p></body></html>\n' % esc(text["site_title"]))


def home_page(text, tasks, runs_by_task, reference_runs, built, version):
    rows = []
    for task in tasks:
        runs = runs_by_task.get(task["id"], [])
        counts = verdict_counts(runs)
        last = runs[-1] if runs else None
        reference = reference_runs.get(task["id"])
        rows.append(
            '<tr><td><a href="task-%s.%s.html">%s</a><div class="meta">%s</div></td>'
            '<td class="num">%d</td><td class="num">%s</td><td>%s</td><td>%s</td><td>%s</td></tr>'
            % (esc(task["id"]), esc(text["lang"]), esc(task_title(task, text["lang"])), esc(task.get("kind")),
               len(runs),
               esc("%d / %d (%.2f)" % (counts["pass"], len(runs), pass_share(runs))),
               badge(last.get("verdict")) if last else "-",
               esc((last.get("started_utc") or "-")[:10]) if last else "-",
               (esc(text["without_agent"]) + ": " + badge(reference.get("verdict")))
               if reference else "-"))
    body = page_meta(text, built, version)
    body += ('<p class="lead">%s</p><h2>%s</h2><table><thead><tr><th>%s</th><th>%s</th>'
             '<th>%s</th><th>%s</th><th>%s</th><th>%s</th></tr></thead><tbody>%s</tbody></table>'
             % (esc(text["lead"]), esc(text["tasks"]), esc(text["task"]), esc(text["runs"]),
                esc(text["pass_share"]), esc(text["verdict"]), esc(text["last_run"]),
                esc(text["without_agent"]), "\n".join(rows)))
    return page(text, text["site_title"], body, "index")


def assertion_table(text, verify):
    """The judge's rows for one run: geometry rows, or the items of a drawing comparison."""
    rows = verify.get("rows") or []
    if rows:
        head = ('<tr><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th></tr>'
                % (esc("id"), esc(text["verdict"]), esc(text["model"]), esc(text["reference"]),
                   esc(text["deviation"]), esc(text["tolerance"])))
        body = []
        for row in rows:
            css = ' class="svc"' if row.get("id") == "centroid" else ""
            body.append('<tr%s><td class="mono">%s</td><td>%s</td><td>%s</td><td>%s</td>'
                        '<td class="num">%s</td><td class="num">%s</td></tr>'
                        % (css, esc(row.get("id")), esc(row.get("status")),
                           esc(short(row.get("model"))), esc(short(row.get("reference"))),
                           esc(short(row.get("deviation"))), esc(short(row.get("tolerance")))))
        return "<table><thead>%s</thead><tbody>%s</tbody></table>" % (head, "\n".join(body))
    items = verify.get("items") or []
    if items:
        body = []
        for item in items:
            body.append('<tr><td class="mono">%s</td><td>%s</td><td>%s</td><td>%s</td></tr>'
                        % (esc(item.get("id")),
                           esc("pass" if item.get("passed") else "fail"),
                           esc(short(item.get("expected"))), esc(short(item.get("read")))))
        return ('<table><thead><tr><th>%s</th><th>%s</th><th>%s</th><th>%s</th></tr></thead>'
                '<tbody>%s</tbody></table>' % (esc(text["items"]), esc(text["verdict"]),
                                               esc(text["expected"]), esc(text["read"]),
                                               "\n".join(body)))
    return '<p class="meta">%s</p>' % esc(text["no_runs"])


def run_details(text, run):
    """All runs, collapsed: the verdict line is visible, the judge's rows open on request."""
    verify = run.get("verify") or {}
    extra = ""
    if verify.get("items_passed") is not None:
        extra = '<div class="meta">%s: %s / %s</div>' % (esc(text["items"]),
                                                         esc(verify.get("items_passed")),
                                                         esc(verify.get("items_total")))
    return ('<details id="run-%s"><summary>%s %s</summary>%s%s</details>'
            % (esc(run["_key"]), badge(run.get("verdict")), esc(run_line(run)), extra,
               assertion_table(text, verify)))


def models_block(text, runs, entry):
    reference = entry.get("reference") or {}
    scripted = entry.get("reference_run") or {}
    agent_models = [(current, entry["runs"][current["_key"]])
                    for current in reversed(runs)
                    if (entry["runs"].get(current["_key"]) or {}).get("glb")]
    block = ["<h2>%s</h2>" % esc(text["models"])]
    if reference.get("glb") or scripted.get("glb"):
        cells = []
        if reference.get("glb"):
            cells.append('<div><h3>%s</h3><model-viewer class="model" '
                         'src="%s" loading="eager" reveal="auto" camera-controls '
                         'touch-action="pan-y" shadow-intensity="0.35" exposure="1" '
                         'alt="%s"></model-viewer></div>'
                         % (esc(text["model_reference"]), esc(reference["glb"]),
                            esc(text["model_reference"])))
        cells.append("<div><h3>%s</h3>" % esc(text["model_agent"]))
        if agent_models:
            options = "".join('<option value="%s">%s</option>'
                              % (esc(mine["glb"]), esc(run_line(current)))
                              for current, mine in agent_models)
            cells.append('<p class="meta">%s <select id="run-select">%s</select></p>'
                         % (esc(text["choose_run"]), options))
            cells.append('<model-viewer id="agent-model" class="model" src="%s" loading="eager" '
                         'reveal="auto" camera-controls touch-action="pan-y" '
                         'shadow-intensity="0.35" exposure="1" alt="%s"></model-viewer>'
                         % (esc(agent_models[0][1]["glb"]), esc(text["model_agent"])))
        else:
            cells.append('<p class="meta">%s</p>' % esc(text["no_models"]))
        cells[-1] += "</div>"
        if scripted.get("glb"):
            cells.append('<div><h3>%s</h3><model-viewer class="model" '
                         'src="%s" loading="eager" reveal="auto" camera-controls '
                         'touch-action="pan-y" shadow-intensity="0.35" exposure="1" '
                         'alt="%s"></model-viewer></div>'
                         % (esc(text["reference_model"]), esc(scripted["glb"]),
                            esc(text["reference_model"])))
        block.append('<div class="viewers">%s</div>' % "".join(cells))
    elif entry.get("reference"):
        block.append('<p class="meta">%s</p>' % esc(text["viewer_missing"]))
    else:
        return ""
    block.append('<h3>%s</h3><p class="meta">%s</p>'
                 % (esc(text["deviation_title"]), esc(text["deviation_note"])))
    return "".join(block)


def reference_block(text, run, entry, version):
    """The tool ceiling: the same Host, tools and judge, with the task's script instead of the model.

    INVARIANT: the block exists only when the task has a reference result, and every number in it is
    read from that result; the pass share and the verdict counts are not touched by it.
    History: docs/decisions/bench.md#reference-run
    """
    if not run:
        return ""
    model = entry.get("reference_run") or {}
    verify = run.get("verify") or {}
    calls = (run.get("calls") or {}).get("mcp_calls")
    script = (run.get("agent") or {}).get("script") or ""
    block = ["<h2>%s</h2>" % esc(text["tool_ceiling"]),
             '<p class="meta">%s</p>' % esc(text["tool_ceiling_note"])]
    block.append('<p class="meta">%s %s · %s %s · %s %s · %s %s · %s %s</p>'
                 % (esc(text["verdict"]), badge(run.get("verdict")),
                    esc(text["calls"]), esc(calls),
                    esc(text["seconds"]), esc(fmt_number(run.get("elapsed_s"))),
                    esc(text["server"]), esc(run.get("version") or version),
                    esc(text["kompas"]), esc(kompas_version(run["_dir"]) or "unknown")))
    if script:
        block.append('<p class="meta">%s: <a href="%s">%s</a></p>'
                     % (esc(text["scenario"]),
                        esc("%s/blob/main/%s" % (REPO_URL, script)), esc(script)))
    block.append(assertion_table(text, verify))
    downloads = ['<li><a href="%s">%s</a></li>' % (esc(item["path"]), esc(item["name"]))
                 for item in model.get("files") or []]
    if model.get("glb"):
        downloads.append('<li><a href="%s">%s</a></li>'
                         % (esc(model["glb"]), esc(os.path.basename(model["glb"]))))
    if downloads:
        block.append('<h3>%s</h3><ul>%s</ul>' % (esc(text["reference_files"]), "".join(downloads)))
    return "".join(block)


def why_agent_fails(text, task):
    """The paragraph explaining the agent's FAIL, from the task's own text and a public source.

    INVARIANT: the words are the task's (`why_agent_fails` and its English version); a task without
    the field gets no paragraph. The model is not repeated as a literal here: the runs table names it.
    History: docs/decisions/bench.md#reference-run
    """
    value = task.get("why_agent_fails_en" if text["lang"] == "en" else "why_agent_fails")
    if not value:
        return ""
    return ('<h2>%s</h2><p class="lead">%s</p><p class="meta"><a href="%s">%s</a></p>'
            % (esc(text["why_agent_fails"]), esc(value),
               esc(WHY_AGENT_FAILS_SOURCE), esc(text["source"])))


def task_page(text, task, runs, entry, reference_run, built, version):
    publish = task["publish"]
    last = runs[-1] if runs else None
    counts = verdict_counts(runs)
    body = page_meta(text, built, version)
    body += '<p class="meta">%s · %s: %s · %s: %s</p>' % (
        esc(task.get("kind")), esc(text["source"]), esc(publish.get("source")),
        esc(text["license"]), esc(publish.get("license")))
    tolerance = ((last or {}).get("verify") or {}).get(
        "tolerance_mm", (task.get("verify") or {}).get("tol_mm"))
    share = "%d / %d (%.2f)" % (counts["pass"], len(runs), pass_share(runs))
    body += ('<table class="summary"><tbody><tr><th>%s</th><th>%s</th><th>%s</th><th>%s</th></tr>'
             '<tr><td>%s</td><td class="num">%s</td><td class="num">%s</td><td>%s</td></tr>'
             '<tr><td colspan="4" class="meta">%s</td></tr></tbody></table>'
             % (esc(text["verdict"]), esc(text["tolerance"]), esc(text["pass_share"]),
                esc(text["runs"]),
                badge(last.get("verdict")) if last else "-", esc(fmt_number(tolerance)),
                esc(share), esc(len(runs)),
                esc(("%s: %s" % (text["last_run"], (last.get("started_utc") or "-")[:10]))
                    if last else text["no_runs"])))
    body += why_agent_fails(text, task)
    prompt = read_text(os.path.join(TASKS, task["id"], task["prompt"]))
    body += '<h2>%s</h2><pre class="prompt">%s</pre>' % (esc(text["assignment"]), esc(prompt))
    images = [item for item in entry["inputs"] if item["name"].lower().endswith(".png")]
    if images:
        body += '<div class="thumbs">%s</div>' % "".join(
            '<figure><a href="%s"><img src="%s" alt="%s"></a><figcaption>%s</figcaption></figure>'
            % (esc(item["path"]), esc(item["path"]), esc(item["name"]), esc(item["name"]))
            for item in images)
    if last:
        verify = last.get("verify") or {}
        tolerance = verify.get("tolerance_mm", (task.get("verify") or {}).get("tol_mm"))
        body += '<h2>%s</h2><p class="meta">%s · %s %s · %s %s · %s %s</p>' % (
            esc(text["assertions"]), esc(run_line(last)), esc(text["tolerance"]),
            esc(fmt_number(tolerance)), esc(text["agent"]),
            esc("%s/%s" % ((last.get("agent") or {}).get("provider") or "unknown",
                           (last.get("agent") or {}).get("model") or "unknown")),
            esc(text["calls"]), esc((last.get("calls") or {}).get("mcp_calls")))
        body += assertion_table(text, verify)
        if any(row.get("id") == "centroid" for row in verify.get("rows") or []):
            body += '<p class="meta">%s</p>' % esc(text["centroid_note"])
    body += models_block(text, runs, entry)
    body += reference_block(text, reference_run, entry, version)
    body += ('<h2>%s</h2><table><thead><tr><th>#</th><th>%s</th><th>%s</th><th>%s</th>'
             '<th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th>'
             '</tr></thead><tbody>'
             % (esc(text["runs"]), esc(text["verdict"]), esc(text["scored"]),
                esc(text["started"]), esc(text["commit"]), esc(text["agent"]),
                esc(text["calls"]), esc(text["tokens"]), esc(text["seconds"]),
                esc(text["kompas"]), esc(text["audit"])))
    rows = []
    for current in reversed(runs):
        agent = current.get("agent") or {}
        tokens = current.get("tokens") or {}
        rows.append('<tr><td class="num"><a href="#run-%s">%s</a></td><td>%s</td>'
                    '<td>%s</td><td class="num">%s</td><td class="num">%s</td><td>%s</td>'
                    '<td class="num">%s</td><td class="num">%s</td><td class="num">%s</td>'
                    '<td>%s</td><td class="num">%s</td></tr>'
                    % (esc(current["_key"]), esc(current["_repeat"]), badge(current.get("verdict")),
                       esc(text["scored"] if scored(current) else text["other"]),
                       esc((current.get("started_utc") or "-")[:10]),
                       esc((current.get("commit") or "-")[:8]),
                       esc("%s/%s" % (agent.get("provider") or "unknown",
                                      agent.get("model") or "unknown")),
                       esc((current.get("calls") or {}).get("mcp_calls")),
                       esc(tokens.get("total")), esc(fmt_number(current.get("elapsed_s"))),
                       esc(kompas_version(current["_dir"]) or "unknown"),
                       esc(audit_candidates(current["_dir"], current))))
    body += "\n".join(rows) + "</tbody></table>"
    body += '<p class="meta">%s</p>' % esc(text["scored_note"])
    body += "".join(run_details(text, current) for current in reversed(runs))
    body += '<h2>%s</h2>' % esc(text["files"])
    links = ['<li><a href="%s">%s</a></li>' % (esc(item["path"]), esc(item["name"]))
             for item in entry["inputs"]]
    if entry.get("reference"):
        links.append('<li><a href="%s">%s</a></li>'
                     % (esc(entry["reference"]["step"]), esc(text["reference_step"])))
        if entry["reference"].get("original"):
            note = (entry["reference"].get("note_en" if text["lang"] == "en" else "note")
                    or text["reference_units_note"])
            links.append('<li><a href="%s">%s</a> - %s</li>'
                         % (esc(entry["reference"]["original"]),
                            esc(text["reference_original"]), esc(note)))
    if links:
        body += "<h3>%s</h3><ul>%s</ul>" % (esc(text["input"]), "".join(links))
    outputs = []
    for current in reversed(runs):
        for item in (entry["runs"].get(current["_key"]) or {"files": []})["files"]:
            outputs.append('<li><a href="%s">%s</a> · %s</li>'
                           % (esc(item["path"]), esc(item["name"]), esc(run_line(current))))
    if outputs:
        body += "<h3>%s</h3><ul>%s</ul>" % (esc(text["outputs"]), "".join(outputs))
    return page(text, task_title(task, text["lang"]), body, "task-%s" % task["id"])


def generate(out_dir, tasks_dir=TASKS, results_dir=RESULTS, base=None, occt=None, verbose=True):
    """Build the site into `out_dir`; returns the written page names."""
    if base is None:
        base = os.environ.get("KOMPAS_MCP_BENCH_DIR") or os.path.abspath(
            os.path.expanduser(os.path.join("~", "KompasMCP-bench")))
    tasks = load_tasks(tasks_dir)
    runs = load_runs(results_dir, {task["id"] for task in tasks})
    reference_runs = load_reference_runs(results_dir, {task["id"] for task in tasks})
    runs_by_task = {task["id"]: [current for current in runs
                                 if current.get("task") == task["id"]] for task in tasks}
    artifacts = Artifacts(out_dir, occt, verbose)
    built = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%MZ")
    version = product_version()
    entries = {}
    for task in tasks:
        if verbose:
            say("task %s: %d runs%s" % (task["id"], len(runs_by_task[task["id"]]),
                                        ", reference run" if task["id"] in reference_runs else ""))
        entries[task["id"]] = collect(task, runs_by_task[task["id"]], artifacts, base)
        entries[task["id"]]["reference_run"] = collect_reference(
            task, reference_runs.get(task["id"]), artifacts)
    written = []
    write_text(os.path.join(out_dir, "index.html"), landing_page(TEXT["ru"]))
    written.append("index.html")
    for lang in ("ru", "en"):
        text = TEXT[lang]
        name = "index.%s.html" % lang
        write_text(os.path.join(out_dir, name),
                   home_page(text, tasks, runs_by_task, reference_runs, built, version))
        written.append(name)
        for task in tasks:
            name = "task-%s.%s.html" % (task["id"], lang)
            write_text(os.path.join(out_dir, name),
                       task_page(text, task, runs_by_task[task["id"]], entries[task["id"]],
                                 reference_runs.get(task["id"]), built, version))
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
        for target in re.findall(r'(?:href|src)="([^"]+)"', text):
            if target.startswith(("http://", "https://", "#", "mailto:")):
                continue
            path = os.path.join(out_dir, target.replace("/", os.sep))
            if not os.path.isfile(path):
                broken.append("%s -> %s" % (name, target))
    return broken


def fixture(root):
    """Two published tasks, one unpublished and three runs: every verdict a page can show."""
    tasks = {
        "korpus-3d": {"id": "korpus-3d", "kind": "3d", "title": "Корпус: модель",
                      "title_en": "Korpus: model",
                      "prompt": "task.md", "inputs": ["inputs/drawing.png"],
                      "reference": {"kind": "step", "path": "reference.step", "units": "mm"},
                      "verify": {"kind": "geom", "tol_mm": 1.1, "align": "principal"},
                      "export": "out/model.step", "limits": {"max_calls": 10, "max_seconds": 60},
                      "reference_script": "../../examples/korpus-selfbuild/korpus_build.py",
                      "why_agent_fails": "Модель агента не читает мелкие надписи листа.",
                      "why_agent_fails_en": "The agent model cannot read the small labels.",
                      "publish": {"source": "fixture", "license": "fixture", "order": 1}},
        "loop-pocket": {"id": "loop-pocket", "kind": "loop", "title": "Плита",
                        "prompt": "task.md", "inputs": ["inputs/drawing.png"],
                        "reference": {"kind": "geom_family", "family": "plate",
                                      "part": "pocket"},
                        "verify": {"kind": "geom", "tol_mm": 0.5, "align": "principal"},
                        "export": "out/model.step", "limits": {"max_calls": 10, "max_seconds": 60},
                        "publish": {"source": "fixture", "license": "fixture", "order": 2}},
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
    day = os.path.join(root, "results", "20261201-abcdef1")
    samples = [
        ("korpus-3d", "1", "fail", 81, 336288, 1468.5,
         {"verdict": "fail", "tolerance_mm": 1.1, "rows": [
             {"id": "hausdorff", "status": "failed", "model": 7.5, "reference": None,
              "deviation": 7.5, "tolerance": 1.1, "note": "distance"},
             {"id": "centroid", "status": "passed", "model": [0.5, 0.25, 24.5],
              "reference": [0.5, 0.25, 24.5], "deviation": 0.0, "tolerance": 1.1}]}),
        ("korpus-3d", "2", "pass", 62, 168221, 868.6,
         {"verdict": "pass", "tolerance_mm": 1.1, "rows": [
             {"id": "hausdorff", "status": "passed", "model": 0.5, "reference": None,
              "deviation": 0.5, "tolerance": 1.1}]}),
        ("loop-pocket", "1", "partial", 30, 51925, 219.4,
         {"verdict": "partial", "score": 0.909, "items_passed": 10, "items_total": 11, "items": [
             {"id": "sheet_format", "passed": True, "expected": "a3", "read": "a3"},
             {"id": "dimensions", "passed": False, "expected": 24, "matched": 23}]}),
    ]
    for task_id, repeat, verdict, calls, tokens, seconds, verify in samples:
        run_dir = os.path.join(day, task_id, repeat)
        result = {"task": task_id, "repeat": int(repeat), "verdict": verdict, "reason": None,
                  "started_utc": "2026-12-01T0%s:00:00Z" % repeat, "elapsed_s": seconds,
                  "commit": "abcdef1234567890", "version": "0.19.0", "tree_dirty": False,
                  "build_stamp": "0.19.0+abcdef1234567890",
                  "agent": {"provider": "fixture", "model": "flash"},
                  "calls": {"mcp_calls": calls}, "tokens": {"total": tokens},
                  "audit": {"candidates": 0}, "artifacts_copied": [], "verify": verify}
        write_text(os.path.join(run_dir, "result.json"),
                   json.dumps(result, ensure_ascii=False, indent=2))


def fixture_reference(root):
    """One reference run of `korpus-3d`, in the `reference/` subdirectory of the same day.

    It is written after the agent runs on purpose: the self-test first builds the site without it and
    then with it, so the block's "only when the result exists" rule is measured, not assumed.
    """
    run_dir = os.path.join(root, "results", "20261201-abcdef1", "reference", "korpus-3d", "1")
    result = {"task": "korpus-3d", "repeat": 1, "role": "reference", "verdict": "pass",
              "reason": None, "started_utc": "2026-12-01T09:00:00Z", "elapsed_s": 421.7,
              "commit": "abcdef1234567890", "version": "0.19.0", "tree_dirty": False,
              "build_stamp": "0.19.0+abcdef1234567890",
              "agent": {"kind": "script",
                        "script": "bench/examples/korpus-selfbuild/korpus_build.py",
                        "provider": None, "model": None},
              "calls": {"mcp_calls": 707}, "tokens": {"total": None},
              "audit": {"candidates": 0}, "artifacts_copied": [],
              "verify": {"verdict": "pass", "tolerance_mm": 1.1, "rows": [
                  {"id": "hausdorff", "status": "passed", "model": 0.5, "reference": None,
                   "deviation": 0.5, "tolerance": 1.1}]}}
    write_text(os.path.join(run_dir, "result.json"),
               json.dumps(result, ensure_ascii=False, indent=2))
    return os.path.join(run_dir, "result.json")


def self_test():
    checks = []

    def check(ok, detail):
        say(("PASS " if ok else "FAIL ") + detail)
        checks.append(ok)

    root = tempfile.mkdtemp(prefix="bench-site-")
    try:
        fixture(root)
        out = os.path.join(root, "site")
        names = generate(out, os.path.join(root, "tasks"), os.path.join(root, "results"),
                         base=os.path.join(root, "base"), occt=None, verbose=False)
        check(len(names) == 7, "pages written: %s" % ", ".join(names))
        landing = read_text(os.path.join(out, "index.html"))
        check("index.ru.html" in landing and "index.en.html" in landing,
              "the site root points at both language home pages")
        home = read_text(os.path.join(out, "index.ru.html"))
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        check("Корпус: модель" in home and "Плита" in home, "home lists the published tasks")
        check("Черновик" not in home, "a task without publish is not on the site")
        check(not os.path.isfile(os.path.join(out, "task-not-published.ru.html")),
              "no page for a task without publish")
        check("1 / 2 (0.50)" in home, "pass share comes from the two runs of the task")
        check("fail" in task and "pass" in task, "failed and passed runs are both shown")
        check("partial" in read_text(os.path.join(out, "task-loop-pocket.ru.html")),
              "a partial run is shown as partial")
        check("7.5" in task, "a judge value reached the page")
        english = read_text(os.path.join(out, "task-korpus-3d.en.html"))
        check("7.5" in english and "Assertions of the comparison" in english,
              "the english page carries the same numbers")
        check("Korpus: model" in english, "the english page uses title_en")
        check("Граница инструментов" not in task,
              "no tool ceiling block without a reference result")
        check("без агента: " not in home, "no reference mark on the home page without a result")
        check("Модель агента не читает мелкие надписи листа." in task,
              "the agent-failure paragraph is on the russian page")
        check("The agent model cannot read the small labels." in english,
              "the agent-failure paragraph is on the english page")
        check("docs/decisions/bench.md#reference-run" in task,
              "the paragraph names its source")
        # INVARIANT: a reference run is not an agent run - its result adds a block and a mark, and
        # moves neither the pass share nor the verdict counts.
        # History: docs/decisions/bench.md#reference-run
        reference_path = fixture_reference(root)
        names = generate(out, os.path.join(root, "tasks"), os.path.join(root, "results"),
                         base=os.path.join(root, "base"), occt=None, verbose=False)
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        home = read_text(os.path.join(out, "index.ru.html"))
        check("Граница инструментов: сборка без агента" in task,
              "the tool ceiling block appears with the reference result")
        check("вызовы 707" in task and "421.7" in task,
              "the block carries the reference run's own numbers")
        check("1 / 2 (0.50)" in home and "1 / 2 (0.50)" in task,
              "a reference run does not move the pass share")
        check(task.count('id="run-') == 2, "the runs table still has two agent runs")
        check("без агента: " in home, "the home page marks the build without an agent")
        reference = json.loads(read_text(reference_path))
        reference["calls"]["mcp_calls"] = 7070
        write_text(reference_path, json.dumps(reference, ensure_ascii=False, indent=2))
        names = generate(out, os.path.join(root, "tasks"), os.path.join(root, "results"),
                         base=os.path.join(root, "base"), occt=None, verbose=False)
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        check("вызовы 7070" in task and "вызовы 707 " not in task,
              "a number changed in the reference result changes the page")
        bad = check_dashes(out, names)
        check(not bad, "no long dashes with a reference run%s"
              % (": " + ", ".join(bad) if bad else ""))
        missing = broken_links(out, names)
        check(not missing, "every link names a shipped file with a reference run%s"
              % (": " + ", ".join(missing) if missing else ""))
        bad = check_dashes(out, names)
        check(not bad, "no long dashes in the output%s" % (": " + ", ".join(bad) if bad else ""))
        missing = broken_links(out, names)
        check(not missing, "every relative link names a shipped file%s"
              % (": " + ", ".join(missing) if missing else ""))
        # The mutation check: a changed file must change the page, and a number that no file holds
        # must not appear at all. This is what "no number in a template" means in practice.
        path = os.path.join(root, "results", "20261201-abcdef1", "korpus-3d", "1", "result.json")
        result = json.loads(read_text(path))
        result["calls"]["mcp_calls"] = 8123
        write_text(path, json.dumps(result, ensure_ascii=False, indent=2))
        names = generate(out, os.path.join(root, "tasks"), os.path.join(root, "results"),
                         base=os.path.join(root, "base"), occt=None, verbose=False)
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        check("8123" in task, "the mutated call count reached the page")
        check(">81<" not in task, "the old call count is gone")
        check("999999" not in task, "a number no file holds is absent from the page")
    finally:
        shutil.rmtree(root, ignore_errors=True)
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
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args(argv)
    if args.self_test:
        return self_test()
    occt = args.occt_python if args.occt_python and os.path.isfile(args.occt_python) else None
    if not occt:
        raise SystemExit("site: --occt-python is required to build the 3D models")
    out = os.path.abspath(args.out)
    names = generate(out, os.path.abspath(args.tasks), os.path.abspath(args.results),
                     args.base, occt)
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
