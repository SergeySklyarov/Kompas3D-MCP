"""Static site of the benchmark: tasks, runs, verdicts, previews and 3D models, built from the files.

WHY THIS EXISTS. The benchmark is published as a site that is REBUILT from `bench/results` whenever a
release is prepared (`coverage/solid-v24/implementation-plan.md`, map point 8). Every number on a page
is read from a result file, so a page cannot drift from what the judge measured, and no number is
typed into a template.

WHAT IS PUBLISHED. A task appears only when its `task.json` carries `publish` AND names its
`direction`, `level` and `task_version`, with a level of advanced or expert (#complex-only); the task's
own structural problems stop the build (`bench-run.py task_problems`). A run appears whenever its
`result.json` exists: failed, partial, timed-out and over-limit runs are shown as such, never dropped.
A `rejudged.json` next to a result is read in preference to it: a rule learned after the run changes
the judgement without rewriting the recorded evidence. The site goes to a directory outside git
(`artifacts/bench-site` by default), which is rebuilt from an empty directory.

WHAT A PAGE SHOWS. The site is a showcase of what KompasMCP lets different AI models do, not a run
review (docs/decisions/bench.md#site-design). The home page turns the best agent model, explains the
benchmark in three steps and shows a table of models against tasks. A task page shows what the model
was given (the sheet, or the part in the 3D -> drawing direction) and one tab per model: its model
turning in the browser or its sheet, the metric, the verdict, time, actions and cost, the shape check
in words or the drawing score by criterion. Every attempt and the task text are folded below.
Per-tool findings, judge rows, the reference as an answer, diagrams, result thumbnails and runs
without a named model are not published: the only pictures are the model and the drawing.

WHY PREVIEWS EXIST. A browser without WebGL, and a reader who does not wait for a model, must still
see the shape, so every viewer carries the preview of the same body in the same frame and the `webgl`
class swaps the picture for the turning model. `scripts/bench-site-preview.py` renders the reference
and every agent model with ONE camera per task, taken from the reference's bounding box; the same
numbers become the `camera-orbit` attributes of every `<model-viewer>` of that task, so the
interactive view starts where the picture starts. A build without the OCCT environment refuses
instead of publishing a page without previews.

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
# One frame for every picture of every task: the aspect ratio is part of the camera the pages share.
PREVIEW_WIDTH = 640
PREVIEW_HEIGHT = 480
# MEASURED: theta and phi of an isometric view that shows a top face, a side and the front of the
# korpus; phi is read from +Y the way model-viewer reads `camera-orbit`. The distance is solved by
# the preview tool from the reference bounding box, so it is not a constant here.
PREVIEW_ORBIT = {"theta": 35, "phi": 62}
FIELD_OF_VIEW = 45.0
REPO_URL = "https://github.com/SergeySklyarov/Kompas3D-MCP"
VIEWER_VERSION = "4.1.0"
VIEWER_URL = ("https://unpkg.com/@google/model-viewer@%s/dist/model-viewer.min.js"
              % VIEWER_VERSION)
# The integrity value is the SHA-384 of the pinned file, so a changed CDN file stops the viewer
# instead of running silently. DOC: model-viewer, Apache-2.0 (docs/decisions/bench.md#site).
VIEWER_INTEGRITY = "sha384-T4vc5AP9W2o3EVVQC6Is5mbKqFE2eysxg1XHwaZLquK0SjtY+4cLHoN3j1mK/MmB"
VERDICTS = ("pass", "fail")
# The three status fields of methodology v1 p.3: what happened in the run, the engineering verdict and
# whether the metric was measured. `partial` is a share of points, never a verdict.
STATUSES = ("completed", "timeout", "limit", "infrastructure_error", "invalid_output", "not_tested")
STATUS_OF_VERDICT = {"pass": "completed", "fail": "completed", "partial": "completed",
                     "timeout": "timeout", "limit": "limit", "error": "infrastructure_error"}
# A status that keeps an attempt out of every mean: the run did not finish the work (methodology v1 p.4).
UNRATED_STATUSES = ("timeout", "limit", "infrastructure_error")
DIRECTIONS = ("drawing_to_3d", "drawing_reproduction", "3d_to_drawing")
MODELS_FILE = os.path.join(BENCH, "config", "models.json")
SUITE_FILE = os.path.join(BENCH, "suite.json")
_BENCH_MODULE = None
_MODEL_NAMES = None

PROVIDER_NAMES = {"deepseek-official": "DeepSeek", "google-ai-studio": "Google",
                  "openrouter": "OpenRouter", "anthropic": "Anthropic", "openai": "OpenAI",
                  "google": "Google", "deepseek": "DeepSeek"}

LOGO = ('<svg class="logo" viewBox="0 0 32 32" aria-hidden="true"><defs><linearGradient id="lg" '
        'x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#7c9cff"/><stop offset="1" '
        'stop-color="#22d3ee"/></linearGradient></defs><path d="M16 2 29 9.5v13L16 30 3 22.5v-13Z" '
        'fill="url(#lg)"/><path d="M16 8.5 23 12.5v7L16 23.5 9 19.5v-7Z" fill="#0b1020" '
        'opacity=".55"/><path d="M16 8.5v15M9 12.5l7 4 7-4" stroke="#fff" stroke-width="1.4" '
        'fill="none" opacity=".9"/></svg>')

# The tabs and the zoom are progressive: without scripts every result is listed and a sheet is a
# plain link, so the page never depends on this code to show a number. `webgl` is the one probe: a
# browser without it keeps the static picture in place of the model (docs/decisions/bench.md#viewer-diff).
PAGE_SCRIPT = (
    "document.documentElement.classList.add('js');"
    "var probe=document.createElement('canvas');"
    "if(probe.getContext('webgl2')||probe.getContext('webgl'))"
    "document.documentElement.classList.add('webgl');"
    "document.querySelectorAll('.tabs').forEach(function(bar){"
    "var root=bar.parentNode;bar.addEventListener('click',function(e){"
    "var b=e.target.closest('.tab');if(!b)return;"
    "root.querySelectorAll('.tab').forEach(function(t){t.classList.toggle('active',t===b)});"
    "root.querySelectorAll('.panel').forEach(function(p){"
    "p.classList.toggle('active',p.dataset.panel===b.dataset.tab)});});});"
    "var box=document.querySelector('.lightbox');"
    "document.addEventListener('click',function(e){var a=e.target.closest('a[data-zoom]');"
    "if(a&&box){e.preventDefault();box.querySelector('img').src=a.href;box.hidden=false;return;}"
    "if(box&&!box.hidden&&e.target.closest('.lightbox'))box.hidden=true;});"
    "document.addEventListener('keydown',function(e){if(e.key==='Escape'&&box)box.hidden=true;});"
    "var bar=document.querySelector('.filters');"
    "if(bar){bar.querySelectorAll('select').forEach(function(sel){sel.addEventListener('change',"
    "function(){var want={};bar.querySelectorAll('select').forEach(function(s){"
    "if(s.value)want[s.dataset.filter]=s.value;});"
    "document.querySelectorAll('tr[data-dir]').forEach(function(row){var ok=true;"
    "for(var key in want){if(row.dataset[key]!==want[key])ok=false;}row.hidden=!ok;});});});}")

CSS = """
:root{--ink:#0f172a;--muted:#5b6478;--line:#e6e9f2;--bg:#f5f7fb;--card:#fff;--brand:#4f6bff;
--brand2:#22d3ee;--night:#0b1020;--pass:#16a34a;--fail:#dc2626;--error:#7c3aed;
--timeout:#64748b;--limit:#b45309;--radius:18px;--shadow:0 10px 30px rgba(15,23,42,.08)}
*{box-sizing:border-box}
html{scroll-behavior:smooth}
body{margin:0;font:16px/1.6 Inter,-apple-system,"Segoe UI",Roboto,"Helvetica Neue",Arial,sans-serif;
color:var(--ink);background:var(--bg);-webkit-font-smoothing:antialiased}
a{color:var(--brand);text-decoration:none}
img{max-width:100%}
.wrap{max-width:1180px;margin:0 auto;padding:0 24px}
.wrap.narrow{max-width:900px}
.topbar{position:sticky;top:0;z-index:20;background:rgba(11,16,32,.78);backdrop-filter:blur(14px);
-webkit-backdrop-filter:blur(14px);border-bottom:1px solid rgba(255,255,255,.08)}
.bar{display:flex;align-items:center;justify-content:space-between;height:64px}
.brand{display:flex;align-items:center;gap:10px;color:#fff;font-weight:700;letter-spacing:.2px}
.logo{width:30px;height:30px}
.topbar nav{display:flex;gap:22px;align-items:center}
.topbar nav a{color:#cbd5f5;font-size:14px;font-weight:500}
.topbar nav a:hover{color:#fff}
.topbar .lang{border:1px solid rgba(255,255,255,.25);border-radius:999px;padding:3px 10px}
.hero{position:relative;overflow:hidden;color:#fff;background:radial-gradient(1200px 600px at 85% -10%,
#2a3a8f 0%,transparent 60%),radial-gradient(800px 500px at 0% 110%,#0e4a5c 0%,transparent 55%),
var(--night);padding:72px 0 84px}
.hero-grid{display:grid;grid-template-columns:1.05fr 1fr;gap:48px;align-items:center}
.eyebrow{display:inline-block;font-size:13px;font-weight:600;letter-spacing:.6px;text-transform:uppercase;
color:#a5b4fc;background:rgba(124,156,255,.12);border:1px solid rgba(124,156,255,.3);border-radius:999px;
padding:5px 12px}
.hero h1{font-size:clamp(34px,4.6vw,56px);line-height:1.08;margin:18px 0 16px;letter-spacing:-1px;
background:linear-gradient(90deg,#fff 0%,#c7d2fe 55%,#67e8f9 100%);-webkit-background-clip:text;
background-clip:text;color:transparent}
.lead{font-size:18px;color:#c3cbe0;margin:0 0 28px;max-width:600px}
.actions{display:flex;gap:12px;flex-wrap:wrap}
.btn{display:inline-flex;align-items:center;border-radius:12px;padding:12px 20px;font-weight:600;
font-size:15px;transition:transform .15s ease,box-shadow .15s ease}
.btn:hover{transform:translateY(-1px)}
.btn.primary{color:#fff;background:linear-gradient(135deg,var(--brand),#7c3aed);
box-shadow:0 8px 24px rgba(79,107,255,.4)}
.btn.ghost{color:#e2e8f0;border:1px solid rgba(255,255,255,.25)}
.stats{display:flex;gap:36px;margin-top:40px}
.stat b{display:block;font-size:34px;line-height:1;color:#fff}
.stat span{font-size:14px;color:#94a3c4}
.hero-visual{position:relative;border-radius:24px;background:radial-gradient(circle at 50% 40%,
#1f2b5e 0%,#111833 70%);border:1px solid rgba(255,255,255,.1);box-shadow:0 30px 80px rgba(0,0,0,.45)}
.hero-viewer{height:460px}
.hero-tag{position:absolute;left:16px;bottom:16px;right:16px;display:flex;flex-wrap:wrap;gap:6px 12px;
align-items:baseline;background:rgba(11,16,32,.72);backdrop-filter:blur(8px);border-radius:14px;
padding:12px 14px;font-size:13px;color:#c3cbe0}
.hero-tag b{color:#fff;font-size:15px}
.hero-tag em{font-style:normal;color:#67e8f9;margin-left:auto}
model-viewer{display:block;width:100%;--poster-color:transparent;--progress-bar-color:#4f6bff}
.viewer,.fallback{height:520px;border-radius:16px;background:radial-gradient(circle at 50% 35%,
#ffffff 0%,#e8ecf6 75%)}
.fallback{display:block;width:100%;object-fit:contain}
.webgl .fallback{display:none}
html:not(.webgl) model-viewer{display:none}
.section{padding:72px 0}
.section.alt{background:#fff;border-top:1px solid var(--line);border-bottom:1px solid var(--line)}
.section h2{font-size:clamp(26px,3vw,36px);letter-spacing:-.5px;margin:0 0 10px}
.section-lead{color:var(--muted);margin:0 0 32px;max-width:720px}
.muted{color:var(--muted)}
.task-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(320px,1fr));gap:24px}
.task-card{display:flex;flex-direction:column;background:var(--card);border:1px solid var(--line);
border-radius:var(--radius);overflow:hidden;color:var(--ink);box-shadow:var(--shadow);
transition:transform .2s ease,box-shadow .2s ease}
.task-card:hover{transform:translateY(-4px);box-shadow:0 18px 40px rgba(15,23,42,.14)}
.task-body{padding:20px 22px 22px;display:flex;flex-direction:column;flex:1}
.task-body h3{margin:10px 0 6px;font-size:20px}
.task-body p{color:var(--muted);margin:0 0 16px;font-size:15px}
.tags{display:flex;gap:8px;flex-wrap:wrap}
.tag{font-size:12px;font-weight:600;color:var(--brand);background:#eef1ff;border-radius:999px;
padding:4px 10px}
.tag.light{color:#c7d2fe;background:rgba(124,156,255,.15)}
.mini-label{font-size:12px;text-transform:uppercase;letter-spacing:.5px;color:#94a3b8;font-weight:600}
.mini{list-style:none;padding:0;margin:8px 0 18px}
.mini li{display:flex;justify-content:space-between;align-items:center;padding:7px 0;
border-bottom:1px dashed var(--line);font-size:15px}
.more{margin-top:auto;font-weight:600;color:var(--brand)}
.chip{display:inline-block;min-width:58px;text-align:center;font-weight:700;font-size:13px;
border-radius:8px;padding:3px 8px;color:#fff;background:var(--timeout)}
.chip.pass{background:var(--pass)}.chip.fail{background:var(--fail)}
.chip.timeout,.chip.not_tested{background:var(--timeout)}.chip.limit{background:var(--limit)}
.chip.infrastructure_error,.chip.invalid_output{background:var(--error)}
.pill{display:inline-block;font-size:12px;font-weight:600;border-radius:999px;padding:3px 10px;
margin-left:8px;background:#f1f5f9;color:var(--timeout)}
.pill.pass{background:#dcfce7;color:#166534}.pill.fail{background:#fee2e2;color:#991b1b}
.pill.timeout,.pill.not_tested{background:#f1f5f9;color:var(--timeout)}
.pill.limit{background:#fef3c7;color:#b45309}
.pill.infrastructure_error,.pill.invalid_output{background:#ede9fe;color:#5b21b6}
.filters{display:none;gap:12px;flex-wrap:wrap;margin:0 0 18px}
.js .filters{display:flex}
.filters label{display:flex;flex-direction:column;gap:4px;font-size:12px;color:var(--muted)}
.filters select{font:inherit;font-size:14px;color:var(--ink);background:#fff;border:1px solid var(--line);
border-radius:10px;padding:7px 10px}
.rating td.num,.rating th.num{text-align:right;white-space:nowrap}
.rating th:first-child,.rating td:first-child{width:52px}
.rating td small{display:block;font-size:12px;color:var(--muted);max-width:420px;line-height:1.5}
.history td small{display:block;font-size:12px;color:var(--muted);line-height:1.45}
.history td:first-child{white-space:nowrap}
.history td.num,.history td:nth-child(4),.history td:nth-child(5){white-space:nowrap}
.history td:nth-child(2){min-width:210px}
.history td:nth-child(3){min-width:190px}
.rating tr.ranked td{background:#fff}
.none{color:var(--muted);font-weight:600}
.table-wrap{overflow-x:auto;background:#fff;border:1px solid var(--line);border-radius:var(--radius);
box-shadow:var(--shadow)}
.matrix{width:100%;border-collapse:collapse}
.matrix th,.matrix td{padding:16px 18px;text-align:left;border-bottom:1px solid var(--line)}
.matrix thead th{font-size:13px;color:var(--muted);font-weight:600;background:#fafbff}
.matrix tbody th b{display:block}
.matrix tbody th span{font-size:13px;color:var(--muted);font-weight:400}
.matrix tr:last-child th,.matrix tr:last-child td{border-bottom:0}
.matrix .pill{margin-left:6px}
.empty{color:#cbd5e1}
.steps{display:grid;grid-template-columns:repeat(3,1fr);gap:24px}
.step{background:#fff;border:1px solid var(--line);border-radius:var(--radius);padding:28px;
box-shadow:var(--shadow)}
.step .num{width:40px;height:40px;border-radius:12px;display:flex;align-items:center;justify-content:center;
font-weight:700;color:#fff;background:linear-gradient(135deg,var(--brand),var(--brand2))}
.step h3{margin:16px 0 8px}
.step p{margin:0;color:var(--muted)}
.task-hero{color:#fff;background:radial-gradient(900px 400px at 90% 0%,#2a3a8f 0%,transparent 60%),
var(--night);padding:40px 0 48px}
.task-hero h1{font-size:clamp(28px,3.6vw,44px);margin:14px 0 10px;letter-spacing:-.6px}
.task-hero .lead{margin:0}
.back{color:#a5b4fc;font-size:14px;display:inline-block;margin-bottom:16px}
.input{margin:0}
.input figcaption{color:var(--muted);font-size:14px;margin-top:10px;text-align:center}
.zoom{display:block;cursor:zoom-in}
.sheet{display:block;width:100%;border-radius:14px;border:1px solid var(--line);background:#fff;
box-shadow:var(--shadow)}
.noimg{display:flex;align-items:center;justify-content:center;color:#94a3b8;font-size:14px;height:100%;
min-height:200px;text-align:center;padding:16px}
.noimg.tall{min-height:420px;background:#f1f4fb;border-radius:16px}
.tabs{display:flex;gap:10px;flex-wrap:wrap;margin-bottom:20px}
.tab{display:none;align-items:center;gap:10px;border:1px solid var(--line);background:#fff;
border-radius:12px;padding:10px 14px;font-family:inherit;font-weight:600;font-size:15px;line-height:1;color:var(--ink);cursor:pointer}
.js .tab{display:inline-flex}
.tab.active{border-color:var(--brand);box-shadow:0 0 0 3px rgba(79,107,255,.15)}
.panel{display:grid;grid-template-columns:1.6fr 1fr;gap:28px;background:#fff;border:1px solid var(--line);
border-radius:24px;padding:20px;box-shadow:var(--shadow);margin-bottom:24px}
.js .panel{display:none}
.js .panel.active{display:grid}
.panel-visual{min-width:0}
.panel-side{padding:8px 8px 8px 0}
.who b{font-size:22px;display:block}
.who span{color:var(--muted);font-size:14px}
.score{display:flex;align-items:baseline;gap:10px;margin:18px 0 6px}
.score-num{font-size:52px;font-weight:800;letter-spacing:-1.5px;line-height:1;
background:linear-gradient(135deg,var(--brand),#7c3aed);-webkit-background-clip:text;background-clip:text;
color:transparent}
.score-label{color:var(--muted);font-size:14px}
.panel-side .pill{margin:0}
.facts{display:grid;grid-template-columns:1fr 1fr;gap:12px;margin:22px 0}
.facts div{background:var(--bg);border-radius:12px;padding:10px 12px}
.facts dt{font-size:12px;color:var(--muted)}
.facts dd{margin:0;font-weight:700}
.facts small{display:block;font-size:11px;color:var(--muted)}
.spent b{display:block;white-space:nowrap}
.spent small{font-size:12px;color:var(--muted)}
.block-label{font-size:12px;text-transform:uppercase;letter-spacing:.5px;color:#94a3b8;font-weight:600;
margin:6px 0 10px}
.checks{list-style:none;padding:0;margin:0}
.checks li{display:flex;flex-wrap:wrap;align-items:center;gap:10px;padding:6px 0;font-size:15px}
.checks i{font-style:normal;width:22px;height:22px;border-radius:50%;display:inline-flex;align-items:center;
justify-content:center;font-size:12px;color:#fff;background:var(--pass)}
.checks li.bad i{background:var(--fail)}
.checks small{flex-basis:100%;padding-left:32px;color:var(--fail)}
.points{margin:0}
.point{display:flex;justify-content:space-between;gap:12px;padding:6px 0;font-size:15px;
border-bottom:1px dashed var(--line)}
.point:last-child{border-bottom:0}
.point b{font-size:13px;font-weight:700;white-space:nowrap}
.critical{color:var(--fail);font-weight:600}
.more-box{background:#fff;border:1px solid var(--line);border-radius:16px;margin-bottom:16px}
.more-box summary{cursor:pointer;padding:18px 22px;font-weight:600;list-style:none}
.more-box summary span{color:var(--muted);font-weight:400;margin-left:8px}
.more-box[open] summary{border-bottom:1px solid var(--line)}
.runs{width:100%;border-collapse:collapse;font-size:14px}
.runs th,.runs td{padding:10px 22px;text-align:left;border-bottom:1px solid var(--line)}
.runs th{color:var(--muted);font-weight:600;font-size:13px}
.runs .pill{margin:0}
td.num{white-space:nowrap}
.prompt{white-space:pre-wrap;margin:0;padding:20px 22px;font:13px/1.6 Consolas,"SFMono-Regular",monospace;
color:#334155;max-height:480px;overflow:auto}
.lightbox{position:fixed;inset:0;z-index:50;background:rgba(11,16,32,.92);display:flex;align-items:center;
justify-content:center;padding:24px;cursor:zoom-out}
.lightbox[hidden]{display:none}
.lightbox img{max-width:100%;max-height:100%;background:#fff;border-radius:8px}
.footer{background:var(--night);color:#94a3c4;padding:40px 0}
.foot{display:flex;justify-content:space-between;gap:32px;flex-wrap:wrap}
.foot p{max-width:520px;font-size:14px}
.foot-meta{display:flex;flex-direction:column;gap:6px;font-size:13px;text-align:right}
.foot-meta a{color:#c7d2fe}
@media (max-width:900px){.hero-grid,.panel{grid-template-columns:1fr}.steps{grid-template-columns:1fr}
.topbar nav a:not(.lang){display:none}.hero-viewer{height:340px}.viewer{height:380px}
.stats{gap:24px}.foot-meta{text-align:left}}
"""

TEXT = {
    "ru": {
        "lang": "ru", "other_lang": "en",
        "site_title": "KompasMCP - AI CAD Benchmark",
        "brand": "KompasMCP Benchmark",
        "nav_tasks": "Задачи", "nav_models": "Модели ИИ", "nav_how": "Как это работает",
        "repo": "Репозиторий на GitHub",
        "eyebrow": "AI CAD Benchmark · КОМПАС-3D",
        "hero_title": "Что умеют ИИ-модели в инженерном CAD",
        "hero_lead": "Мы даём языковым моделям настоящие инженерные задачи: построить 3D-деталь по "
                     "чертежу или оформить чертёж по модели. Модель работает в КОМПАС-3D сама, через "
                     "KompasMCP, а результат проверяет программа.",
        "cta_tasks": "Смотреть результаты", "cta_repo": "KompasMCP на GitHub",
        "hero_caption": "Эту деталь построила по чертежу модель",
        "plurals": {"models": ("модель ИИ", "модели ИИ", "моделей ИИ"),
                    "tasks": ("задача", "задачи", "задач"),
                    "runs": ("прогон", "прогона", "прогонов")},
        "steps": [("Задание",
                   "Модель получает то же, что получил бы инженер: чертёж или 3D-модель детали и "
                   "короткое задание."),
                  ("Работа в КОМПАС-3D",
                   "Через KompasMCP модель сама вызывает инструменты КОМПАС: эскизы, операции, виды, "
                   "размеры. Человек не вмешивается."),
                  ("Автоматическая проверка",
                   "Деталь сравнивается с эталоном по геометрии, чертёж проверяется по критериям. "
                   "Оценку ставит программа, а не человек.")],
        "tasks_lead": "Каждая задача - настоящая деталь. Откройте задачу, чтобы увидеть, что получила "
                      "модель и что у неё вышло.",
        "models_lead": "Зачётная попытка каждой модели в каждой задаче и сколько денег модель фактически потратила.",
        "model_col": "Модель ИИ",
        "directions": {"drawing_to_3d": "Чертёж → 3D",
                       "drawing_reproduction": "Чертёж по образцу",
                       "3d_to_drawing": "3D → Чертёж"},
        "direction_blurbs": {
            "drawing_to_3d": "Модель получает чертёж детали и строит по нему 3D-модель.",
            "drawing_reproduction": "Модель получает лист и 3D-модель детали и воспроизводит чертёж "
                                    "в КОМПАС-3D.",
            "3d_to_drawing": "Модель получает только 3D-деталь и сама оформляет по ней чертёж."},
        "levels": {"basic": "Базовый уровень", "intermediate": "Средний уровень",
                   "advanced": "Сложная деталь", "expert": "Экспертный уровень"},
        "iou": "совпадение с эталоном", "drawing_score": "оценка чертежа",
        "verdicts": {"pass": "Пройдено", "fail": "Не пройдено", "not_tested": "Не проверялось"},
        "statuses": {"completed": "Завершено", "timeout": "Время вышло", "limit": "Лимит исчерпан",
                     "infrastructure_error": "Сбой окружения", "invalid_output": "Негодная выгрузка",
                     "not_tested": "Не проверялось"},
        "measure": {"measured": "измерено", "na": "не измерено"},
        "open_task": "Открыть задачу →", "back": "← Все задачи",
        "back_home": "← На главную", "rating_link": "Весь рейтинг и история попыток →",
        "input_title": "Что получила модель", "input_sheet": "Чертёж из задания",
        "input_model": "3D-модель из задания",
        "zoom_hint": "Нажмите на лист, чтобы рассмотреть его в полном размере.",
        "results_title": "Что сделали модели",
        "no_model": "Модель не выгрузила деталь.",
        "no_sheet": "Снимок листа для этой попытки не сохранён.",
        "no_preview": "изображения нет", "no_data": "нет данных",
        "no_runs": "Попыток пока нет.",
        "time": "Время", "minutes": "%.1f мин", "calls": "Действий в КОМПАС", "cost": "Стоимость",
        "date": "Дата", "attempts_label": "Попыток", "result": "Результат",
        "checks_title": "Проверка формы",
        "check_names": {"topology": "Число тел", "volume": "Объём", "area": "Площадь поверхности",
                        "bbox": "Габариты", "moments": "Распределение массы",
                        "hausdorff": "Точность поверхности",
                        "symdiff": "Объём несовпадающих частей"},
        "hausdorff_miss": "наибольшее отклонение %s мм при допуске %s мм",
        "score_by_criteria": "Оценка по критериям",
        "criteria_names": {"projections": "Геометрия проекций", "dimensions": "Размеры",
                           "views_sections": "Виды и разрезы",
                           "technical_demand": "Технические требования",
                           "layout": "Компоновка и оформление"},
        "critical_errors": "Критическая ошибка",
        "critical_names": {"no_export": "чертёж не сохранён",
                           "no_model_view": "нет ни одного вида по модели",
                           "foreign_model": "вид построен не по модели задачи"},
        "items_passed": "Выполнено пунктов проверки: %s из %s",
        "attempts_title": "Все попытки", "passed_of": "пройдено %d из %d",
        "cost_actual": "фактически, по счёту", "cost_estimate": "оценка по тарифу",
        "cost_mixed": "по счёту, часть - оценка по тарифу",
        "cost_none": "не записана", "cost_all": "Всего за все попытки",
        "spent": "Потрачено на все задачи",
        "prompt_title": "Текст задания для модели",
        "models_page_lead": "Рейтинг моделей по направлениям, история попыток и из чего сложились числа.",
        "rating_title": "Рейтинг по направлению",
        "formula_title": "Как считается рейтинг",
        "formula_lead": "Сначала берётся оценка модели в каждой задаче направления, затем среднее по "
                        "задачам: задача с несколькими попытками не весит больше задачи с одной. В "
                        "рейтинг входят только зачётные попытки; попытка, прерванная по времени или "
                        "лимиту, видна в истории, но в среднее не входит. Место получает модель, у "
                        "которой есть результат по каждой задаче набора в одном наборе версий; иначе "
                        "строка видна без места.",
        "not_comparable": "Недостаточно сопоставимых результатов",
        "why_missing": "нет результата по задаче: %s",
        "why_sets": "попытки сделаны в разных наборах версий",
        "why_unstamped": "в записях нет версии набора и методики",
        "place": "Место", "model": "Модель", "mean": "Среднее", "median": "Медиана",
        "best": "Лучший", "pass_rate": "Успешных попыток", "coverage": "Покрытие",
        "median_time": "Время, медиана", "tokens": "Токены (вход / выход / кэш)",
        "mcp_version": "Версия MCP", "kompas_version": "Версия КОМПАС", "unknown": "нет данных",
        "coverage_text": "%d из %d задач, попыток: %d",
        "overall_title": "Общий рейтинг 50/50",
        "overall_lead": "Половина оценки - за построение детали по чертежу, половина - за чертёж по "
                        "модели. Показывается только при полном сопоставимом покрытии.",
        "score_3d": "Построение детали", "score_2d": "Чертёж", "overall": "Общий балл",
        "history_title": "История попыток",
        "history_lead": "Каждая записанная попытка: дата, задача, статус, вердикт, оценка, время и цена. "
                        "Попытки вне рейтинга помечены.",
        "outside": "вне рейтинга", "all": "Все",
        "filters": {"dir": "Направление", "level": "Сложность", "suite": "Версия набора",
                    "mcp": "Версия MCP", "model": "Модель", "date": "Дата"},
        "task_col": "Задача", "status": "Статус", "verdict": "Вердикт", "score": "Оценка",
        "footer_about": "KompasMCP - сервер MCP, через который ИИ-модели работают в КОМПАС-3D. "
                        "Сайт собирается автоматически из записанных результатов.",
        "server": "Версия сервера", "built": "Сайт собран",
    },
    "en": {
        "lang": "en", "other_lang": "ru",
        "site_title": "KompasMCP - AI CAD Benchmark",
        "brand": "KompasMCP Benchmark",
        "nav_tasks": "Tasks", "nav_models": "AI models", "nav_how": "How it works",
        "repo": "Repository on GitHub",
        "eyebrow": "AI CAD Benchmark · KOMPAS-3D",
        "hero_title": "What AI models can do in engineering CAD",
        "hero_lead": "We give language models real engineering tasks: build a 3D part from a drawing "
                     "or produce a drawing from a model. The model works in KOMPAS-3D on its own "
                     "through KompasMCP, and a program checks the result.",
        "cta_tasks": "See the results", "cta_repo": "KompasMCP on GitHub",
        "hero_caption": "This part was built from the drawing by",
        "plurals": {"models": ("AI model", "AI models"), "tasks": ("task", "tasks"),
                    "runs": ("run", "runs")},
        "steps": [("The task",
                   "The model gets what an engineer would get: a drawing or a 3D part and a short "
                   "statement."),
                  ("Work in KOMPAS-3D",
                   "Through KompasMCP the model calls the KOMPAS tools itself: sketches, features, "
                   "views, dimensions. No human steps in."),
                  ("Automatic check",
                   "A part is compared with the reference by its geometry, a drawing is checked "
                   "against criteria. A program gives the score, not a person.")],
        "tasks_lead": "Every task is a real part. Open a task to see what the model was given and "
                      "what it made.",
        "models_lead": "The scored attempt of every model in every task, and the money the model actually spent.",
        "model_col": "AI model",
        "directions": {"drawing_to_3d": "Drawing → 3D",
                       "drawing_reproduction": "Drawing from a sample",
                       "3d_to_drawing": "3D → Drawing"},
        "direction_blurbs": {
            "drawing_to_3d": "The model gets the drawing of a part and builds its 3D model.",
            "drawing_reproduction": "The model gets a sheet and the 3D part and reproduces the "
                                    "drawing in KOMPAS-3D.",
            "3d_to_drawing": "The model gets the 3D part alone and produces its drawing itself."},
        "levels": {"basic": "Basic", "intermediate": "Intermediate", "advanced": "Complex part",
                   "expert": "Expert"},
        "iou": "match with the reference", "drawing_score": "drawing score",
        "verdicts": {"pass": "Passed", "fail": "Failed", "not_tested": "Not checked"},
        "statuses": {"completed": "Completed", "timeout": "Timed out", "limit": "Limit reached",
                     "infrastructure_error": "Environment failure",
                     "invalid_output": "Unusable export", "not_tested": "Not checked"},
        "measure": {"measured": "measured", "na": "not measured"},
        "open_task": "Open the task →", "back": "← All tasks",
        "back_home": "← Home", "rating_link": "The whole rating and the history of attempts →",
        "input_title": "What the model was given", "input_sheet": "The drawing of the task",
        "input_model": "The 3D model of the task",
        "zoom_hint": "Click the sheet to see it full size.",
        "results_title": "What the models made",
        "no_model": "The model exported no part.",
        "no_sheet": "No sheet picture was saved for this attempt.",
        "no_preview": "no picture", "no_data": "no data",
        "no_runs": "No attempts yet.",
        "time": "Time", "minutes": "%.1f min", "calls": "Actions in KOMPAS", "cost": "Cost",
        "date": "Date", "attempts_label": "Attempts", "result": "Result",
        "checks_title": "Shape check",
        "check_names": {"topology": "Number of bodies", "volume": "Volume", "area": "Surface area",
                        "bbox": "Overall size", "moments": "Mass distribution",
                        "hausdorff": "Surface accuracy",
                        "symdiff": "Volume of mismatched parts"},
        "hausdorff_miss": "largest deviation %s mm, tolerance %s mm",
        "score_by_criteria": "Score by criterion",
        "criteria_names": {"projections": "Geometry of the projections", "dimensions": "Dimensions",
                           "views_sections": "Views and sections",
                           "technical_demand": "Technical requirements",
                           "layout": "Layout and sheet"},
        "critical_errors": "Critical error",
        "critical_names": {"no_export": "no drawing saved",
                           "no_model_view": "no view of the model",
                           "foreign_model": "a view of another model"},
        "items_passed": "Checks passed: %s of %s",
        "attempts_title": "All attempts", "passed_of": "%d of %d passed",
        "cost_actual": "actual, as billed", "cost_estimate": "estimate by tariff",
        "cost_mixed": "as billed, part estimated by tariff",
        "cost_none": "not recorded", "cost_all": "All attempts in total",
        "spent": "Spent on all tasks",
        "prompt_title": "The task text given to the model",
        "models_page_lead": "Model rating by direction, the history of attempts and where the numbers "
                            "come from.",
        "rating_title": "Rating in this direction",
        "formula_title": "How the rating is counted",
        "formula_lead": "First the model's score in each task of the direction, then the average over "
                        "tasks: a task with several attempts does not weigh more than a task with one. "
                        "Only counted attempts enter the rating; an attempt stopped by time or by a "
                        "limit is shown in the history but stays out of the average. A place is given "
                        "only when the model has a result for every task of the set in one set of "
                        "versions; otherwise the row is shown without a place.",
        "not_comparable": "Not enough comparable results",
        "why_missing": "no result for the task: %s",
        "why_sets": "the attempts were made in different sets of versions",
        "why_unstamped": "the records carry no set or methodology version",
        "place": "Place", "model": "Model", "mean": "Average", "median": "Median",
        "best": "Best", "pass_rate": "Pass rate", "coverage": "Coverage",
        "median_time": "Time, median", "tokens": "Tokens (input / output / cache)",
        "mcp_version": "MCP version", "kompas_version": "KOMPAS version", "unknown": "no data",
        "coverage_text": "%d of %d tasks, attempts: %d",
        "overall_title": "Overall rating 50/50",
        "overall_lead": "Half of the score is for building a part from a drawing, half for a drawing "
                        "from a model. It is shown only at full comparable coverage.",
        "score_3d": "Part built", "score_2d": "Drawing", "overall": "Overall score",
        "history_title": "History of attempts",
        "history_lead": "Every recorded attempt: date, task, status, verdict, score, time and price. "
                        "Attempts outside the rating are marked.",
        "outside": "outside the rating", "all": "All",
        "filters": {"dir": "Direction", "level": "Level", "suite": "Set version",
                    "mcp": "MCP version", "model": "Model", "date": "Date"},
        "task_col": "Task", "status": "Status", "verdict": "Verdict", "score": "Score",
        "footer_about": "KompasMCP is the MCP server through which AI models work in KOMPAS-3D. "
                        "The site is built automatically from the recorded results.",
        "server": "Server version", "built": "Site built",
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




def percent_text(value):
    """A percentage with the significant digits kept: 100 stays 100, 99.987 does not become 100."""
    if value is None:
        return "-"
    shown = ("%.4f" % value).rstrip("0").rstrip(".")
    return shown + "%"


def drawing_score_text(verify):
    """`Оценка чертежа`: the share of passed checks, or `нет данных` when the judge did not score it."""
    if not verify:
        return None
    score = verify.get("score")
    if not isinstance(score, (int, float)):
        passed, total = verify.get("items_passed"), verify.get("items_total")
        if not isinstance(passed, int) or not isinstance(total, int) or not total:
            return None
        score = float(passed) / float(total)
    return percent_text(100.0 * float(score))


def model_key(run):
    agent = run.get("agent") or {}
    return (agent.get("provider") or "unknown", agent.get("model") or "unknown")


def attempt_for(runs):
    """The shown attempt of one model + task pair, and how many attempts that pair has.

    INVARIANT: the shown attempt is the pair's `official` one when the instrument marked it, and the
    newest scored attempt otherwise; a pair has one scored attempt (bench.md#methodology-v1 п.4), and
    the legacy series holds several, so the page says how many there are and keeps every one below.
    """
    official = [run for run in runs if run.get("official") is True]
    if official:
        return official[-1], len(runs)
    counted = [run for run in runs if scored(run)] or runs
    return counted[-1], len(runs)


def pair_facts(runs):
    """What a model + task pair cost and how many retries a failure of the environment forced.

    INVARIANT: the money is the sum over EVERY attempt of the pair, interrupted ones included, and a
    retry is counted only when an attempt ended in an environment failure.
    """
    total, known = 0.0, False
    for run in runs:
        cost = (run.get("cost") or {}).get("usd")
        if isinstance(cost, (int, float)):
            total += cost
            known = True
    retries = [run for run in runs if run.get("status") == "infrastructure_error"]
    return {"attempts": len(runs), "retries": len(retries), "usd": total if known else None}


def sheet_input(entry):
    """The sheet raster of a task: the first input picture the task publishes."""
    for item in entry["inputs"]:
        if item["name"].lower().endswith(".png"):
            return item
    return None




def task_title(task, lang):
    """The page title in the page language: `title_en` when the task carries one, else `title`."""
    if lang == "en" and task.get("title_en"):
        return task["title_en"]
    return task["title"]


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


def scored(run):
    """A run counts as scored when its tree was clean and the build stamp names the same commit."""
    stamp = run.get("build_stamp") or ""
    commit = run.get("commit") or ""
    return run.get("tree_dirty") is False and bool(commit) and stamp.endswith(commit)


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


def verdict_counts(runs):
    counts = {name: 0 for name in VERDICTS}
    for run in runs:
        name = run_verdict(run)
        counts[name] = counts.get(name, 0) + 1
    return counts


def pass_share(runs):
    if not runs:
        return 0.0
    return sum(1 for run in runs if run_verdict(run) == "pass") / len(runs)


def run_line(run):
    """One line naming a run: repeat, verdict, start date, commit."""
    return "%s · %s · %s · %s" % (run["_repeat"], run.get("verdict") or "unknown",
                                  (run.get("started_utc") or "-")[:16].replace("T", " "),
                                  (run.get("commit") or "-")[:8])


class Artifacts:
    """Files copied into the site, the GLB built next to them, and the task's previews."""

    def __init__(self, out_dir, occt, verbose, previewer=None):
        self.out_dir = out_dir
        self.occt = occt
        self.verbose = verbose
        self.previewer = previewer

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
    reference = task["reference"]
    if reference.get("kind") == "geom_family":
        return bench.build_reference_family(task, occt) if occt else None
    if occt:
        return bench.reference_path(task["id"], task, base, occt)
    source = os.path.abspath(os.path.join(tasks_dir, task["id"], reference["path"]))
    return source if os.path.isfile(source) else None


def collect(task, runs, artifacts, base, tasks_dir=TASKS):
    """Copy the published files of one task, build its GLB and render its previews.

    INVARIANT: the reference is read for the camera and, in the 3D -> drawing direction, as the
    part the model was given; it is never shown as an answer to compare with (a customer decision).
    History: docs/decisions/bench.md#site-design
    """
    entry = {"inputs": [], "reference": None, "runs": {}, "camera": None}
    for item in task.get("inputs") or []:
        source = os.path.abspath(os.path.join(tasks_dir, task["id"], item))
        if not os.path.isfile(source):
            continue
        name = os.path.basename(source)
        relative = artifacts.copy(source, os.path.join("files", task["id"], name))
        entry["inputs"].append({"path": relative, "name": name})
    source = reference_step(task, base, artifacts.occt, tasks_dir)
    if source and os.path.isfile(source):
        relative = artifacts.copy(source, os.path.join("files", task["id"], "reference.step"))
        entry["reference"] = {"step": relative, "glb": artifacts.glb(relative, "reference.glb")}
    for current in runs:
        mine = {"files": [], "glb": None, "step": None, "preview": None, "sheet": None}
        # MEASURED: a sheet picture can be exported after the attempt was recorded
        # (`bench-run.py --sheet-preview`), so it is read from the attempt's own directory too.
        names = list(current.get("artifacts_copied") or [])
        if "sheet.png" not in names and os.path.isfile(os.path.join(current["_dir"], "sheet.png")):
            names.append("sheet.png")
        for name in names:
            if os.path.splitext(name)[1].lower() not in (".step", ".cdw", ".png"):
                continue
            source = os.path.join(current["_dir"], name)
            if not os.path.isfile(source):
                continue
            relative = artifacts.copy(source, os.path.join("files", task["id"],
                                                           current["_key"], name))
            mine["files"].append({"path": relative, "name": name})
            if name.lower().endswith(".png"):
                # The sheet picture the instrument exported from the drawing the judge read.
                mine["sheet"] = relative
            elif name.lower().endswith(".step"):
                mine["step"] = relative
                mine["glb"] = artifacts.glb(relative, "model.glb")
        entry["runs"][current["_key"]] = mine
    entry["camera"] = render_previews(task, entry, artifacts)
    return entry


def render_previews(task, entry, artifacts):
    """One preview pass per task: the reference and every agent model.

    INVARIANT: the pictures are rendered after every STEP of the task is copied, from ONE camera,
    because the camera is what makes two results comparable by eye.
    """
    items = []
    if entry.get("reference"):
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


def pretty_percent(value):
    """A showcase percentage: one decimal, cut down and never rounded up, so 99.97 stays below 100."""
    if not isinstance(value, (int, float)):
        return None
    shown = math.floor(float(value) * 10.0 + 1e-9) / 10.0
    return ("%.1f" % shown).rstrip("0").rstrip(".") + "%"


def money(text, runs):
    """What the runs cost, as recorded: the sum, whether any part is an estimate, or None.

    INVARIANT: only a cost the run recorded is shown - an OpenRouter bill as it is, a tariff
    estimate marked as one, and a run without a cost is never counted as zero.
    History: docs/decisions/bench.md#site-design
    """
    total, known, estimate = 0.0, False, False
    for run in runs:
        cost = run.get("cost") if isinstance(run.get("cost"), dict) else {}
        if isinstance(cost.get("usd"), (int, float)):
            total += float(cost["usd"])
            known = True
            estimate = estimate or cost.get("status") != "actual"
    if not known:
        return None
    return ("≈ " if estimate else "") + "%.2f USD" % total


def money_note(text, runs):
    """Whether a shown cost is the bill, an estimate, or absent - said next to the number."""
    statuses = {((run.get("cost") or {}) if isinstance(run.get("cost"), dict) else {}).get("status")
                for run in runs if isinstance(((run.get("cost") or {}) if isinstance(run.get("cost"), dict)
                                               else {}).get("usd"), (int, float))}
    if not statuses:
        return ""
    if statuses == {"actual"}:
        return text["cost_actual"]
    return text["cost_mixed"] if "actual" in statuses else text["cost_estimate"]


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


def metric_label(text, task):
    return text["iou"] if (task.get("verify") or {}).get("kind") == "geom" else text["drawing_score"]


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
    return "measured" if drawing_score_text(run.get("verify")) else "na:no_measurement"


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


def plural(text, count, key):
    """A counted noun in the page language: Russian picks one of three forms, English one of two."""
    forms = text["plurals"][key]
    if text["lang"] != "ru":
        return forms[0] if count == 1 else forms[1]
    tail, tens = count % 10, count % 100
    if tail == 1 and tens != 11:
        return forms[0]
    if 2 <= tail <= 4 and not 12 <= tens <= 14:
        return forms[1]
    return forms[2]


def provider_name(provider):
    return PROVIDER_NAMES.get(provider or "", provider or "unknown")


def model_name(run):
    """The model as a visitor reads it: `displayName` of `models.json`, never the raw id."""
    agent = run.get("agent") or {}
    for key in ("model_id", "model_resolved", "model"):
        if agent.get(key) and agent[key] in model_names():
            return model_names()[agent[key]]
    return agent.get("model") or "unknown"


def model_slug(key):
    return re.sub(r"[^a-z0-9]+", "-", ("%s-%s" % key).lower()).strip("-")


def state_pill(text, run):
    """The execution status when it replaces the verdict, the verdict otherwise.

    INVARIANT: `timeout`, `limit` and `infrastructure_error` are published as the status they are, and
    only a completed attempt carries the engineering verdict; `partial` is never shown as one.
    History: docs/decisions/bench.md#methodology-v1
    """
    status = run_status(run)
    if status != "completed":
        return '<span class="pill %s">%s</span>' % (status, esc(text["statuses"].get(status, status)))
    verdict = run_verdict(run)
    return '<span class="pill %s">%s</span>' % (verdict, esc(text["verdicts"].get(verdict, verdict)))


def pairs_of(runs):
    """The model + task pairs of one task: the shown attempt and the facts of every attempt.

    INVARIANT: the pair whose shown attempt is `official` comes first, the experimental pairs after -
    the first tab of a task is the attempt the rating counts (a customer decision).
    """
    groups = {}
    for run in runs:
        groups.setdefault(model_key(run), []).append(run)
    pairs = []
    for key in sorted(groups):
        chosen, _count = attempt_for(groups[key])
        facts = pair_facts(groups[key])
        facts["runs"] = groups[key]
        pairs.append({"key": key, "run": chosen, "facts": facts, "runs": groups[key]})
    pairs.sort(key=lambda pair: (pair["run"].get("official") is not True, pair["key"]))
    return pairs


def hero_model(tasks, runs_by_task, entries):
    """The model the first screen turns: the best agent body of a 3D task that has a GLB."""
    best = None
    for task in tasks:
        if (task.get("verify") or {}).get("kind") != "geom":
            continue
        for run in runs_by_task[task["id"]]:
            mine = entries[task["id"]]["runs"].get(run["_key"]) or {}
            value = metric_value(task, run)
            if mine.get("glb") and isinstance(value, float) and (best is None or value > best[0]):
                best = (value, task, run, mine, entries[task["id"]].get("camera"))
    return best


def orbit(camera):
    if not camera:
        return ""
    return 'camera-orbit="%sdeg %sdeg 140%%"' % (fmt_number(camera["theta"]),
                                                fmt_number(camera["phi"]))


def viewer(source, caption, camera, preview=None, css="viewer"):
    """One interactive model: it turns by itself until touched, and the mouse or a finger takes over.

    INVARIANT: every viewer of one task starts from the camera the previews were rendered with, so
    two models are first seen from the same side. Zoom is off: a wheel over a model must scroll the
    page, not trap the reader inside the viewer. `preview` is the same body in the same frame: the
    `webgl` class of the page hides it, and a browser without WebGL shows it instead of a blank box.
    History: docs/decisions/bench.md#viewer-diff
    """
    model = ('<model-viewer class="%s" src="%s" alt="%s" %s camera-controls disable-zoom auto-rotate '
             'auto-rotate-delay="1500" rotation-per-second="18deg" interaction-prompt="none" '
             'touch-action="pan-y" shadow-intensity="0.6" exposure="1.05" '
             'environment-image="neutral" loading="lazy"></model-viewer>'
             % (esc(css), esc(source), esc(caption), orbit(camera)))
    if not preview:
        return model
    return '%s<img class="fallback %s" src="%s" alt="%s" loading="lazy">' % (
        model, esc(css), esc(preview), esc(caption))


def zoom_image(source, caption, css="sheet"):
    """A sheet picture that opens full size over the page; without scripts it is a plain link."""
    return ('<a class="zoom" href="%s" data-zoom><img class="%s" src="%s" alt="%s" loading="lazy">'
            '</a>' % (esc(source), esc(css), esc(source), esc(caption)))


def topbar(text, canonical, prefix=""):
    other = TEXT[text["other_lang"]]
    home = "index.%s.html" % text["lang"]
    return ('<header class="topbar"><div class="wrap bar"><a class="brand" href="%s">%s'
            '<span>%s</span></a><nav><a href="%s#tasks">%s</a><a href="models.%s.html">%s</a>'
            '<a href="%s#how">%s</a><a href="%s">GitHub</a>'
            '<a class="lang" href="%s.%s.html">%s</a></nav></div></header>'
            % (esc(home), LOGO, esc(text["brand"]), esc(home), esc(text["nav_tasks"]),
               esc(text["lang"]), esc(text["nav_models"]), esc(home), esc(text["nav_how"]),
               esc(REPO_URL), esc(canonical), esc(text["other_lang"]),
               esc(other["lang"].upper())))


def page(text, title, body, canonical, built, version):
    """The shell every page shares: the bar, the footer and the scripts the body needs."""
    script = ""
    if "<model-viewer" in body:
        script = ('<script type="module" src="%s" integrity="%s" crossorigin="anonymous">'
                  '</script>' % (esc(VIEWER_URL), esc(VIEWER_INTEGRITY)))
    # INVARIANT: the zoom box exists only on a page that has a sheet to zoom, so a page of tables
    # carries no picture at all - a rating page is text and tables (docs/decisions/bench.md#viewer-diff).
    lightbox = '<div class="lightbox" hidden><img alt=""></div>' if "data-zoom" in body else ""
    footer = ('<footer class="footer"><div class="wrap foot"><div><div class="brand">%s<span>%s'
              '</span></div><p>%s</p></div><div class="foot-meta"><a href="%s">%s</a>'
              '<span>%s %s</span><span>%s %s</span></div></div></footer>'
              % (LOGO, esc(text["brand"]), esc(text["footer_about"]), esc(REPO_URL),
                 esc(text["repo"]), esc(text["server"]), esc(version), esc(text["built"]),
                 esc(built)))
    return ("<!DOCTYPE html>\n<html lang=\"%s\"><head><meta charset=\"utf-8\">"
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            "<meta name=\"description\" content=\"%s\"><title>%s</title><style>%s</style>"
            "</head><body>%s%s%s%s<script>%s</script>%s</body></html>\n"
            % (esc(text["lang"]), esc(text["hero_lead"]), esc(title), CSS,
               topbar(text, canonical), body, footer, lightbox, PAGE_SCRIPT, script))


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


def hero(text, tasks, runs_by_task, entries):
    models = {model_key(run) for runs in runs_by_task.values() for run in runs}
    count_runs = sum(len(runs) for runs in runs_by_task.values())
    stats = "".join('<div class="stat"><b>%d</b><span>%s</span></div>'
                    % (count, esc(plural(text, count, key)))
                    for count, key in ((len(models), "models"), (len(tasks), "tasks"),
                                       (count_runs, "runs")))
    best = hero_model(tasks, runs_by_task, entries)
    if best:
        value, task, run, mine, camera = best
        visual = ('<div class="hero-visual">%s<div class="hero-tag"><span>%s</span><b>%s</b>'
                  '<em>%s %s</em></div></div>'
                  % (viewer(mine["glb"], model_name(run), camera, mine.get("preview"),
                            "viewer hero-viewer"),
                     esc(text["hero_caption"]), esc(model_name(run)), esc(text["iou"]),
                     esc(pretty_percent(value))))
    else:
        visual = ""
    return ('<section class="hero"><div class="wrap hero-grid"><div class="hero-text">'
            '<div class="eyebrow">%s</div><h1>%s</h1><p class="lead">%s</p>'
            '<div class="actions"><a class="btn primary" href="#tasks">%s</a>'
            '<a class="btn ghost" href="%s">%s</a></div><div class="stats">%s</div></div>%s'
            '</div></section>'
            % (esc(text["eyebrow"]), esc(text["hero_title"]), esc(text["hero_lead"]),
               esc(text["cta_tasks"]), esc(REPO_URL), esc(text["cta_repo"]), stats, visual))


def how_section(text):
    steps = "".join('<div class="step"><div class="num">%d</div><h3>%s</h3><p>%s</p></div>'
                    % (index + 1, esc(title), esc(note))
                    for index, (title, note) in enumerate(text["steps"]))
    return ('<section id="how" class="section"><div class="wrap"><h2>%s</h2>'
            '<div class="steps">%s</div></div></section>' % (esc(text["nav_how"]), steps))


def score_chip(text, task, run):
    value = metric_value(task, run)
    name = run_status(run) if run_status(run) != "completed" else run_verdict(run)
    return '<span class="chip %s">%s</span>' % (name, esc(pretty_percent(value) or text["no_data"]))


def task_card(text, task, runs):
    """One task as a text card: its direction, the score of every model and the way in.

    INVARIANT: the card carries no picture. A result thumbnail is graphics beyond the model and the
    drawing, which is all the site shows (a customer decision, docs/decisions/bench.md#viewer-diff).
    """
    rows = "".join('<li><span>%s</span>%s</li>' % (esc(model_name(pair["run"])),
                                                    score_chip(text, task, pair["run"]))
                   for pair in pairs_of(runs))
    return ('<a class="task-card" href="task-%s.%s.html">'
            '<div class="task-body"><div class="tags"><span class="tag">%s</span></div>'
            '<h3>%s</h3><p>%s</p><div class="mini-label">%s</div><ul class="mini">%s</ul>'
            '<span class="more">%s</span></div></a>'
            % (esc(task["id"]), esc(text["lang"]),
               esc(text["directions"].get(task.get("direction"), "-")),
               esc(task_title(task, text["lang"])),
               esc(text["direction_blurbs"].get(task.get("direction"), "")),
               esc(metric_label(text, task)), rows or '<li>%s</li>' % esc(text["no_runs"]),
               esc(text["open_task"])))


def tasks_section(text, tasks, runs_by_task):
    cards = "".join(task_card(text, task, runs_by_task[task["id"]])
                    for task in tasks)
    return ('<section id="tasks" class="section alt"><div class="wrap"><h2>%s</h2>'
            '<p class="section-lead">%s</p><div class="task-grid">%s</div></div></section>'
            % (esc(text["nav_tasks"]), esc(text["tasks_lead"]), cards))


def models_section(text, tasks, runs_by_task):
    """Models against tasks: one cell per pair, the pair's shown attempt and its verdict colour."""
    keys = sorted({model_key(run) for runs in runs_by_task.values() for run in runs})
    if not keys:
        return ""
    head = "".join('<th><a href="task-%s.%s.html">%s</a></th>'
                   % (esc(task["id"]), esc(text["lang"]), esc(task_title(task, text["lang"])))
                   for task in tasks)
    rows = []
    for key in keys:
        cells = []
        for task in tasks:
            mine = [run for run in runs_by_task[task["id"]] if model_key(run) == key]
            if not mine:
                cells.append('<td class="empty">-</td>')
                continue
            run, _count = attempt_for(mine)
            cells.append('<td>%s%s</td>' % (score_chip(text, task, run), state_pill(text, run)))
        spent = [run for runs in runs_by_task.values() for run in runs if model_key(run) == key]
        cells.append('<td class="spent"><b>%s</b><small>%s</small></td>'
                     % (esc(money(text, spent) or text["cost_none"]), esc(money_note(text, spent))))
        rows.append('<tr id="model-%s"><th><b>%s</b><span>%s</span></th>%s</tr>'
                    % (esc(model_slug(key)), esc(model_name(spent[0])),
                       esc(provider_name(key[0])), "".join(cells)))
    return ('<section id="models" class="section"><div class="wrap"><h2>%s</h2>'
            '<p class="section-lead">%s <a href="models.%s.html">%s</a></p>'
            '<div class="table-wrap"><table class="matrix"><thead>'
            '<tr><th>%s</th>%s<th>%s</th></tr></thead><tbody>%s</tbody></table></div></div></section>'
            % (esc(text["nav_models"]), esc(text["models_lead"]), esc(text["lang"]),
               esc(text["rating_link"]), esc(text["model_col"]), head,
               esc(text["spent"]), "".join(rows)))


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


def fmt_count(value):
    """A token count as a reader sees it: thousands apart, `N/A` when nothing was recorded."""
    if not isinstance(value, (int, float)):
        return "N/A"
    return "{:,}".format(int(value)).replace(",", " ")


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
        # INVARIANT: only `official` attempts enter the rating, so a model whose runs are all
        # experimental has no row here; its attempts stay in the history, marked as outside.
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


def comparable_note(text, row, tasks):
    """Why a row has no place: the missing tasks or the set that could not be confirmed."""
    reason = text["why_unstamped"]
    if row["why"] == "missing":
        titles = {task["id"]: task_title(task, text["lang"]) for task in tasks}
        reason = text["why_missing"] % ", ".join(titles.get(item, item) for item in row["missing"])
    elif row["why"] == "sets":
        reason = text["why_sets"]
    return ('<small><b>%s</b> %s</small>' % (esc(text["not_comparable"]), esc(reason)))


def rating_table(text, table):
    """One direction as a text table: the numbers in columns, the money and versions under the name.

    INVARIANT: every published number of the rating is on the page, yet the table stays readable:
    tokens, cost and both versions are small lines under the model name, not five more columns.
    History: docs/decisions/bench.md#leaderboard
    """
    head = "".join("<th%s>%s</th>" % (' class="num"' if name in ("place", "mean", "median", "best",
                                                                 "pass_rate") else "", esc(text[name]))
                   for name in ("place", "model", "mean", "median", "best", "pass_rate", "coverage",
                                "median_time"))
    rows = []
    for row in sorted(table["rows"], key=lambda item: (item["place"] is None,
                                                       item["place"] or 0,
                                                       -(item["mean"] or 0.0), item["name"])):
        tokens = row["tokens"]
        facts = "%s: %s, reasoning: %s" % (
            text["tokens"],
            " / ".join(fmt_count(tokens[name]) for name in ("input", "output", "cache_read")),
            fmt_count(tokens["reasoning"]) if isinstance(tokens["reasoning"], (int, float)) else "N/A")
        facts += " · %s: %s (%s)" % (text["cost"],
                                     money(text, row["runs"]) or text["cost_none"],
                                     money_note(text, row["runs"]) or "-")
        facts += " · %s %s · %s %s" % (text["mcp_version"], row["versions"]["mcp"] or text["unknown"],
                                       text["kompas_version"],
                                       row["versions"]["kompas"] or text["unknown"])
        note = comparable_note(text, row, table["tasks"]) if row["ranked"] is None else ""
        cells = [
            '<td class="num">%s</td>' % (row["place"] if row["place"] else '<span class="none">-</span>'),
            '<td><b>%s</b>%s<small>%s</small></td>' % (esc(row["name"]), note, esc(facts)),
            '<td class="num">%s</td>' % esc(pretty_percent(row["mean"]) or text["unknown"]),
            '<td class="num">%s</td>' % esc(pretty_percent(row["median"]) or text["unknown"]),
            '<td class="num">%s</td>' % esc(pretty_percent(row["best"]) or text["unknown"]),
            '<td class="num">%s</td>' % esc(pretty_percent(
                100.0 * row["pass_rate"]) if row["pass_rate"] is not None else text["unknown"]),
            '<td class="num">%s</td>' % esc(text["coverage_text"] % (row["done"], row["plan"],
                                                                     row["attempts"])),
            '<td class="num">%s</td>' % esc(text["minutes"] % (row["seconds"] / 60.0)
                                            if isinstance(row["seconds"], (int, float))
                                            else text["unknown"]),
        ]
        rows.append('<tr class="%s">%s</tr>'
                    % ("ranked" if row["ranked"] is not None else "unranked", "".join(cells)))
    return ('<div class="table-wrap"><table class="matrix rating"><thead><tr>%s</tr></thead>'
            '<tbody>%s</tbody></table></div>' % (head, "".join(rows)))


def overall_table(text, rows):
    head = "".join('<th%s>%s</th>' % (' class="num"' if index else "", esc(name))
                   for index, name in enumerate(("place", "model", "score_3d", "score_2d", "overall")))
    body = []
    for row in rows:
        body.append('<tr>%s</tr>' % "".join([
            '<td class="num">%s</td>' % row["place"],
            '<td><b>%s</b></td>' % esc(row["name"]),
            '<td class="num">%s</td>' % esc(pretty_percent(row["score_3d"])),
            '<td class="num">%s</td>' % esc(pretty_percent(row["score_2d"])),
            '<td class="num"><b>%s</b></td>' % esc(pretty_percent(row["overall"])),
        ]))
    return ('<div class="table-wrap"><table class="matrix rating"><thead><tr>%s</tr></thead>'
            '<tbody>%s</tbody></table></div>' % (head, "".join(body)))


def filter_bar(text, options):
    """One select per published field; the table is visible without it, so it needs no script."""
    fields = ("dir", "level", "suite", "mcp", "model", "date")
    selects = []
    for name in fields:
        values = options.get(name) or []
        if not values:
            continue
        choices = "".join('<option value="%s">%s</option>' % (esc(value), esc(label))
                          for value, label in values)
        selects.append('<label>%s<select data-filter="%s"><option value="">%s</option>%s</select>'
                       '</label>' % (esc(text["filters"][name]), name, esc(text["all"]), choices))
    return '<div class="filters">%s</div>' % "".join(selects)


def history_section(text, tasks, runs_by_task):
    """Every recorded attempt as a table row, filterable in the page and complete without the script."""
    rows, options = [], {name: {} for name in ("dir", "level", "suite", "mcp", "model", "date")}
    for task in tasks:
        for run in runs_by_task[task["id"]]:
            status = run_status(run)
            verdict = run_verdict(run)
            value = metric_value(task, run)
            key = model_key(run)
            date = (run.get("started_utc") or "")[:10]
            cells = [
                "<td>%s%s</td>" % (esc(date),
                                   "" if run.get("official") is True
                                   else '<small>%s</small>' % esc(text["outside"])),
                '<td><a href="task-%s.%s.html">%s</a></td>' % (esc(task["id"]), esc(text["lang"]),
                                                               esc(task_title(task, text["lang"]))),
                '<td><b>%s</b><small>%s</small></td>'
                % (esc(model_name(run)), esc(model_detail(run))),
                "<td>%s</td>" % esc(text["statuses"].get(status, status)),
                "<td>%s</td>" % esc(text["verdicts"].get(verdict, verdict)),
                '<td class="num">%s<small>%s</small></td>'
                % (esc(pretty_percent(value) or text["no_data"]),
                   esc(text["measure"]["measured"] if run_measurement(task, run) == "measured"
                       else text["measure"]["na"])),
                '<td class="num">%s</td>' % esc(text["minutes"] % (float(run["elapsed_s"]) / 60.0)
                                                if isinstance(run.get("elapsed_s"), (int, float))
                                                else text["unknown"]),
                '<td class="num">%s</td>' % esc(money(text, [run]) or text["cost_none"]),
            ]
            rows.append((run.get("started_utc") or "", "<tr%s>%s</tr>" % (
                ' data-model="%s" data-date="%s" data-dir="%s" data-level="%s" data-suite="%s"'
                ' data-mcp="%s"' % (esc(model_slug(key)), esc(date), esc(task["direction"]),
                                    esc(task.get("level") or ""), esc(run.get("suite_version") or ""),
                                    esc(run.get("mcp_version") or run.get("version") or "")),
                "".join(cells))))
            options["dir"][task["direction"]] = text["directions"].get(task["direction"], task["direction"])
            options["level"][task.get("level") or ""] = text["levels"].get(task.get("level") or "", "")
            options["suite"][run.get("suite_version") or ""] = run.get("suite_version") or ""
            options["mcp"][run.get("mcp_version") or run.get("version") or ""] = (
                run.get("mcp_version") or run.get("version") or "")
            options["model"][model_slug(key)] = model_name(run)
            options["date"][date] = date
    ordered = {name: sorted(((value, label) for value, label in values.items() if value))
               for name, values in options.items()}
    head = "".join("<th>%s</th>" % esc(text[name])
                   for name in ("date", "task_col", "model", "status", "verdict", "score", "time", "cost"))
    table = ""
    if rows:
        table = ('<div class="table-wrap"><table class="matrix history"><thead><tr>%s</tr></thead>'
                 '<tbody>%s</tbody></table></div>'
                 % (head, "".join(row for _date, row in sorted(rows, reverse=True))))
    return ('<section id="history" class="section alt"><div class="wrap"><h2>%s</h2>'
            '<p class="section-lead">%s</p>%s%s</div></section>'
            % (esc(text["history_title"]), esc(text["history_lead"]), filter_bar(text, ordered), table))


def model_detail(run):
    """The attempt's own model identity: id, provider and reasoning level, as the page words it."""
    agent = run.get("agent") or {}
    parts = [agent.get("model_id") or agent.get("model_resolved") or agent.get("model"),
             agent.get("provider_resolved") or provider_name(agent.get("provider")),
             agent.get("reasoning_effort")]
    return " · ".join(str(part) for part in parts if part)


def models_page(text, tasks, runs_by_task, suite, built, version):
    """The `AI models` page: a rating per direction, the overall 50/50 and the history of attempts.

    INVARIANT: text and tables only - no diagram, picture, `<canvas>`, `<model-viewer>` or icon: the
    site shows graphics of the model and the drawing alone (a customer decision).
    History: docs/decisions/bench.md#viewer-diff
    """
    board = leaderboard(tasks, runs_by_task, suite)
    body = ('<section class="task-hero"><div class="wrap"><a class="back" href="index.%s.html">%s</a>'
            '<h1>%s</h1><p class="lead">%s</p></div></section>'
            % (esc(text["lang"]), esc(text["back_home"]), esc(text["nav_models"]),
               esc(text["models_page_lead"])))
    body += ('<section class="section"><div class="wrap"><h2>%s</h2><p class="section-lead">%s</p>'
             '</div></section>' % (esc(text["formula_title"]), esc(text["formula_lead"])))
    for table in board["tables"]:
        inner = rating_table(text, table) if table["rows"] else '<p class="muted">%s</p>' % esc(
            text["no_runs"])
        body += ('<section class="section alt"><div class="wrap"><h2>%s: %s</h2>'
                 '<p class="section-lead">%s</p>%s</div></section>'
                 % (esc(text["rating_title"]), esc(text["directions"].get(table["direction"], "-")),
                    esc(text["direction_blurbs"].get(table["direction"], "")), inner))
    if board["overall"]:
        body += ('<section class="section"><div class="wrap"><h2>%s</h2><p class="section-lead">%s</p>'
                 '%s</div></section>' % (esc(text["overall_title"]), esc(text["overall_lead"]),
                                         overall_table(text, board["overall"])))
    body += history_section(text, tasks, runs_by_task)
    return page(text, text["nav_models"], body, "models", built, version)


def home_page(text, tasks, runs_by_task, entries, built, version):
    body = hero(text, tasks, runs_by_task, entries)
    body += how_section(text)
    body += tasks_section(text, tasks, runs_by_task)
    body += models_section(text, tasks, runs_by_task)
    return page(text, text["site_title"], body, "index", built, version)


def geom_checks(text, verify):
    """The judge's geometry rows in plain words: what matched and, for a miss, by how much."""
    items = []
    for row in verify.get("rows") or []:
        name = text["check_names"].get(row.get("id"))
        if not name or row.get("status") not in ("passed", "failed"):
            continue
        ok = row.get("status") == "passed"
        detail = ""
        if not ok and row.get("id") == "hausdorff":
            detail = text["hausdorff_miss"] % (fmt_number(round(row.get("deviation") or 0, 2)),
                                               fmt_number(row.get("tolerance")))
        items.append('<li class="%s"><i>%s</i>%s%s</li>'
                     % ("ok" if ok else "bad", "✓" if ok else "✕", esc(name),
                        '<small>%s</small>' % esc(detail) if detail else ""))
    if not items:
        return ""
    return '<div class="block-label">%s</div><ul class="checks">%s</ul>' % (
        esc(text["checks_title"]), "".join(items))


def criteria_points(text, verify):
    """The drawing score by criterion as text lines: the points out of the weight of each one.

    INVARIANT: a critical error is named before the lines, because it decides the verdict at any
    score. No bar, bar diagram or icon: the site shows no graphics but the model and the drawing.
    History: docs/decisions/bench.md#viewer-diff
    """
    criteria = verify.get("criteria") or []
    block = []
    critical = verify.get("critical") or []
    if critical:
        block.append('<p class="critical">%s: %s</p>'
                     % (esc(text["critical_errors"]),
                        esc(", ".join(text["critical_names"].get(code, code) for code in critical))))
    if criteria:
        rows = []
        for row in criteria:
            weight = row.get("weight") or 0
            points = row.get("points") or 0
            rows.append('<div class="point"><span>%s</span><b>%s / %s</b></div>'
                        % (esc(text["criteria_names"].get(row.get("id"), row.get("id"))),
                           esc(fmt_number(points)), esc(fmt_number(weight))))
        block.append('<div class="block-label">%s</div><div class="points">%s</div>'
                     % (esc(text["score_by_criteria"]), "".join(rows)))
    elif verify.get("items_total"):
        block.append('<p class="muted">%s</p>' % esc(text["items_passed"] % (
            verify.get("items_passed"), verify.get("items_total"))))
    return "".join(block)


def run_facts(text, run, facts=None):
    parts = []
    if isinstance(run.get("elapsed_s"), (int, float)):
        parts.append((text["time"], text["minutes"] % (float(run["elapsed_s"]) / 60.0)))
    calls = (run.get("calls") or {}).get("mcp_calls")
    if isinstance(calls, int):
        parts.append((text["calls"], str(calls)))
    parts.append((text["cost"], money(text, [run]) or text["cost_none"], money_note(text, [run])))
    parts.append((text["date"], (run.get("started_utc") or "-")[:10]))
    if facts and facts["attempts"] > 1:
        parts.append((text["attempts_label"], str(facts["attempts"])))
        attempts = facts.get("runs") or []
        parts.append((text["cost_all"], money(text, attempts) or text["cost_none"],
                      money_note(text, attempts)))
    cells = []
    for part in parts:
        note = '<small>%s</small>' % esc(part[2]) if len(part) > 2 and part[2] else ""
        cells.append('<div><dt>%s</dt><dd>%s</dd>%s</div>' % (esc(part[0]), esc(part[1]), note))
    return '<dl class="facts">%s</dl>' % "".join(cells)


def result_panel(text, task, pair, entry, active):
    run = pair["run"]
    mine = entry["runs"].get(run["_key"]) or {}
    kind = (task.get("verify") or {}).get("kind")
    if kind == "geom":
        visual = (viewer(mine["glb"], model_name(run), entry.get("camera"), mine.get("preview"))
                  if mine.get("glb") else '<div class="noimg tall">%s</div>' % esc(text["no_model"]))
    else:
        visual = (zoom_image(mine["sheet"], model_name(run)) if mine.get("sheet")
                  else '<div class="noimg tall">%s</div>' % esc(text["no_sheet"]))
    verify = run.get("verify") or {}
    value = metric_value(task, run)
    detail = geom_checks(text, verify) if kind == "geom" else criteria_points(text, verify)
    return ('<div class="panel%s" id="run-%s" data-panel="%s"><div class="panel-visual">%s</div>'
            '<div class="panel-side"><div class="who"><b>%s</b><span>%s</span></div>'
            '<div class="score"><div class="score-num">%s</div><div class="score-label">%s</div>'
            '</div>%s%s%s</div></div>'
            % (" active" if active else "", esc(run["_key"]), esc(model_slug(pair["key"])), visual,
               esc(model_name(run)), esc(provider_name(pair["key"][0])),
               esc(pretty_percent(value) or text["no_data"]), esc(metric_label(text, task)),
               state_pill(text, run), run_facts(text, run, pair["facts"]), detail))


def results_section(text, task, runs, entry):
    pairs = pairs_of(runs)
    if not pairs:
        return ('<section class="section"><div class="wrap"><h2>%s</h2><p class="muted">%s</p>'
                '</div></section>' % (esc(text["results_title"]), esc(text["no_runs"])))
    tabs = "".join('<button class="tab%s" data-tab="%s">%s%s</button>'
                   % (" active" if index == 0 else "", esc(model_slug(pair["key"])),
                      esc(model_name(pair["run"])), score_chip(text, task, pair["run"]))
                   for index, pair in enumerate(pairs))
    panels = "".join(result_panel(text, task, pair, entry, index == 0)
                     for index, pair in enumerate(pairs))
    # INVARIANT: a hint is printed only where it names something on the page: the sheet hint for a
    # drawing, nothing under a model (a customer decision).
    hint = "" if (task.get("verify") or {}).get("kind") == "geom" else text["zoom_hint"]
    return ('<section class="section"><div class="wrap"><h2>%s</h2>%s'
            '<div class="tabs">%s</div><div class="panels">%s</div></div></section>'
            % (esc(text["results_title"]),
               '<p class="section-lead">%s</p>' % esc(hint) if hint else "", tabs, panels))


def input_section(text, task, entry):
    """What the model was given: the sheet of the task, or the part when the task gives a model."""
    if task.get("direction") == "3d_to_drawing":
        glb = (entry.get("reference") or {}).get("glb")
        visual = (viewer(glb, text["input_model"], entry.get("camera"),
                         (entry.get("reference") or {}).get("preview")) if glb
                  else '<div class="noimg tall">%s</div>' % esc(text["no_preview"]))
        caption, hint = "", ""
    else:
        sheet = sheet_input(entry)
        visual = (zoom_image(sheet["path"], text["input_sheet"], "sheet wide") if sheet
                  else '<div class="noimg tall">%s</div>' % esc(text["no_preview"]))
        caption, hint = text["input_sheet"], text["zoom_hint"]
    # INVARIANT: a caption or a hint is printed only where it names something on the page: a model
    # carries neither, a sheet carries both.
    return ('<section class="section alt"><div class="wrap"><h2>%s</h2>%s'
            '<figure class="input">%s%s</figure></div></section>'
            % (esc(text["input_title"]),
               '<p class="section-lead">%s</p>' % esc(hint) if hint else "", visual,
               '<figcaption>%s</figcaption>' % esc(caption) if caption else ""))


def attempts_section(text, task, runs, tasks_dir):
    prompt = read_text(os.path.join(tasks_dir, task["id"], task["prompt"]))
    rows = []
    for current in reversed(runs):
        value = metric_value(task, current)
        rows.append('<tr><td>%s</td><td>%s</td><td>%s</td><td class="num">%s</td>'
                    '<td class="num">%s</td><td class="num">%s</td></tr>'
                    % (esc(model_name(current)), esc((current.get("started_utc") or "-")[:10]),
                       state_pill(text, current),
                       esc(pretty_percent(value) or text["no_data"]),
                       esc(text["minutes"] % (float(current.get("elapsed_s") or 0) / 60.0)),
                       esc(money(text, [current]) or text["cost_none"])))
    counts = verdict_counts(runs)
    table = ('<details class="more-box"><summary>%s <span>%s</span></summary><table class="runs">'
             '<thead><tr><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th></tr>'
             '</thead><tbody>%s</tbody></table></details>'
             % (esc(text["attempts_title"]),
                esc(text["passed_of"] % (counts["pass"], len(runs))),
                esc(text["model_col"]), esc(text["date"]), esc(text["result"]),
                esc(metric_label(text, task)), esc(text["time"]), esc(text["cost"]),
                "".join(rows))) if runs else ""
    return ('<section class="section"><div class="wrap narrow">%s<details class="more-box">'
            '<summary>%s</summary><pre class="prompt">%s</pre></details></div></section>'
            % (table, esc(text["prompt_title"]), esc(prompt)))


def task_page(text, task, runs, entry, built, version, tasks_dir=TASKS):
    head = ('<section class="task-hero"><div class="wrap"><a class="back" href="index.%s.html#tasks">'
            '%s</a><div class="tags"><span class="tag light">%s</span><span class="tag light">%s'
            '</span></div><h1>%s</h1><p class="lead">%s</p></div></section>'
            % (esc(text["lang"]), esc(text["back"]),
               esc(text["directions"].get(task.get("direction"), "-")),
               esc(text["levels"].get(task.get("level"), "-")), esc(task_title(task, text["lang"])),
               esc(text["direction_blurbs"].get(task.get("direction"), ""))))
    body = head + input_section(text, task, entry) + results_section(text, task, runs, entry)
    body += attempts_section(text, task, runs, tasks_dir)
    return page(text, task_title(task, text["lang"]), body, "task-%s" % task["id"], built, version)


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
             previewer=None, suite=None):
    """Build the site into a CLEAN `out_dir`; returns the written page names."""
    if base is None:
        base = os.environ.get("KOMPAS_MCP_BENCH_DIR") or os.path.abspath(
            os.path.expanduser(os.path.join("~", "KompasMCP-bench")))
    tasks = load_tasks(tasks_dir)
    suite = suite or load_suite(tasks_dir=tasks_dir)
    # INVARIANT: a published task that the declared set does not hold cannot be compared, so the build
    # refuses instead of printing a rating over a set it does not know.
    for task in tasks:
        if not isinstance(suite["tasks"].get(task["id"]), int):
            raise SystemExit("site: published task %s is not declared in bench/suite.json" % task["id"])
    runs = load_runs(results_dir, {task["id"] for task in tasks})
    # INVARIANT: the site compares AI models, so a run whose record names no model is not shown:
    # the page could not say who made it. History: docs/decisions/bench.md#site-design
    runs_by_task = {task["id"]: [current for current in runs if current.get("task") == task["id"]
                                 and (current.get("agent") or {}).get("model")] for task in tasks}
    out_dir = clear_output(out_dir)
    artifacts = Artifacts(out_dir, occt, verbose,
                          previewer or (occt_previewer(occt) if occt else None))
    built = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%MZ")
    version = product_version()
    entries = {}
    for task in tasks:
        if verbose:
            say("task %s: %d runs" % (task["id"], len(runs_by_task[task["id"]])))
        entries[task["id"]] = collect(task, runs_by_task[task["id"]], artifacts, base, tasks_dir)
    written = []
    write_text(os.path.join(out_dir, "index.html"), landing_page(TEXT["ru"]))
    written.append("index.html")
    for lang in ("ru", "en"):
        text = TEXT[lang]
        name = "index.%s.html" % lang
        write_text(os.path.join(out_dir, name),
                   home_page(text, tasks, runs_by_task, entries, built, version))
        written.append(name)
        name = "models.%s.html" % lang
        write_text(os.path.join(out_dir, name),
                   models_page(text, tasks, runs_by_task, suite, built, version))
        written.append(name)
        for task in tasks:
            name = "task-%s.%s.html" % (task["id"], lang)
            write_text(os.path.join(out_dir, name),
                       task_page(text, task, runs_by_task[task["id"]], entries[task["id"]],
                                 built, version, tasks_dir))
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
                  "audit": {"candidates": 0}, "artifacts_copied": copied, "verify": verify}
        # A bill, a tariff estimate and no cost at all: the three ways a run records its money.
        result["cost"] = {"korpus-3d-to-2d": {"usd": 1.25, "status": "actual"},
                          "korpus-2d": {"usd": 0.5, "status": "estimate"}}.get(task_id)
        write_text(os.path.join(run_dir, "result.json"),
                   json.dumps(result, ensure_ascii=False, indent=2))
        for name in copied:
            write_text(os.path.join(run_dir, name), "ISO-10303-21;" if name.endswith(".step") else "x")
    # An attempt stopped by the call limit: published with its status, counted in no mean.
    write_text(os.path.join(day, "korpus-2d", "2", "result.json"), json.dumps({
        "task": "korpus-2d", "repeat": 2, "task_version": 1, "verdict": "limit",
        "status": "limit", "official": False, "reason": "max_calls",
        "started_utc": "2026-12-01T02:00:00Z", "elapsed_s": 60.0, "suite_version": "fixture-set",
        "methodology_version": "1", "commit": "abcdef1234567890", "version": "0.19.0",
        "tree_dirty": False, "build_stamp": "0.19.0+abcdef1234567890",
        "agent": {"provider": "fixture", "model": "flash"}, "calls": {"mcp_calls": 10},
        "tokens": {}, "audit": {"candidates": 0}, "artifacts_copied": [], "verify": None,
        "cost": None}, ensure_ascii=False, indent=2))
    # The per-tool findings and the model's review: the page's main indicator, from the run's own
    # `audit.json`. Only one run has them here, so "a run without the table says so" is measured too.
    write_text(os.path.join(day, "korpus-3d", "1", "audit.json"), json.dumps({
        "generated_utc": "2026-12-01T01:00:00Z", "calls": 81, "candidates": 2,
        "checks_candidates": 1, "table_findings": 1, "checks": [],
        "review": {"file": "out/mcp_review.json", "read": True, "error": None,
                   "findings": [{"tool": "kompas_extrude", "expected": "одно тело",
                                 "got": "два тела"}]},
        "tools": [
            {"tool": "kompas_extrude", "calls": 4, "refused": {"INVALID_ARGUMENT": 1},
             "schema_refusals": 1, "repeats": 2, "warnings": 0, "false_success": 0, "review": 1,
             "classes": {"description_defect": 1, "tool_defect": 1},
             "findings": [{"kind": "refusal", "class": "description_defect", "seq": 3},
                          {"kind": "false_success", "class": "tool_defect", "seq": 9}]},
            {"tool": "kompas_get_context", "calls": 2, "refused": {}, "schema_refusals": 0,
             "repeats": 0, "warnings": 0, "false_success": 0, "review": 0, "classes": {},
             "findings": []}],
        "classes": {"description_defect": 1, "tool_defect": 1}}, ensure_ascii=False, indent=2))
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
        landing = read("index.html")
        check("index.ru.html" in landing and "index.en.html" in landing,
              "the site root points at both language home pages")
        home, english_home = read("index.ru.html"), read("index.en.html")
        task, english = read("task-korpus-3d.ru.html"), read("task-korpus-3d.en.html")
        drawing, scored_page = read("task-korpus-2d.ru.html"), read("task-korpus-3d-to-2d.ru.html")
        models, english_models = read("models.ru.html"), read("models.en.html")
        check("KompasMCP - AI CAD Benchmark" in home, "the home page carries the site title")
        check("Корпус: модель" in home and "Корпус: чертёж" in home,
              "home lists the published tasks")
        check("Черновик" not in home and not os.path.isfile(os.path.join(out, "task-not-published.ru.html")),
              "a task without publish has neither a card nor a page")
        check("Чертёж → 3D" in home and "3D → Чертёж" in home and "Чертёж по образцу" in home,
              "every direction of a published task is named on the home page")
        # INVARIANT: the site is a showcase - the internal review of a run stays out of it
        # (a customer decision). History: docs/decisions/bench.md#site-design
        every = home + english_home + task + english + drawing + scored_page + models + english_models
        check("Находки" not in every and "Findings" not in every and "kompas_extrude" not in every,
              "no per-tool findings on any page")
        check("Тестовые детали" not in home and "Test parts" not in english_home,
              "no catalogue of test parts on the home page")
        check("Граница инструментов" not in every and "без агента" not in every,
              "no build without an agent on any page")
        check("reference.glb" not in task and "reference-sheet" not in scored_page,
              "the reference is not shown as an answer")
        check("files/korpus-3d-to-2d/reference.glb" in scored_page,
              "in the 3D -> drawing direction the part the model was given turns in a viewer")
        # INVARIANT: no hint text and no caption under a model (a customer decision); the sheet keeps
        # its own hint and caption. History: docs/decisions/bench.md#site-design
        check("вращать мышью" not in every and "Turn the model" not in every,
              "no hint text under a model on any page")
        check("<figcaption>3D-модель" not in scored_page
              and "<figcaption>The 3D model" not in scored_page,
              "no caption under a model")
        # The hero turns the best agent body that has a model, with its own number.
        check('<model-viewer class="viewer hero-viewer" src="files/korpus-3d/20261201-abcdef1-1/model.glb"'
              in home and "60%" in home, "the first screen turns the best agent model and names its match")
        check('id="models"' in home and 'id="model-fixture-flash"' in home,
              "the models table has a row per model")
        check('href="models.ru.html"' in home and 'id="history"' in models,
              "the models menu points at the rating page, which carries the attempt history")
        check(plural(TEXT["ru"], 1, "models") == "модель ИИ" and plural(TEXT["ru"], 3, "tasks") == "задачи"
              and plural(TEXT["ru"], 11, "runs") == "прогонов" and plural(TEXT["en"], 1, "runs") == "run",
              "counted nouns agree with their numbers")
        # The 3D task page: the model turns, the miss is said in words, the camera is shared.
        check("files/korpus-3d/20261201-abcdef1-1/model.glb" not in task or "<model-viewer" in task,
              "an agent model on the page is an interactive viewer")
        check(task.count('camera-orbit="%sdeg %sdeg 140%%"' % (PREVIEW_ORBIT["theta"],
                                                              PREVIEW_ORBIT["phi"]))
              == task.count("<model-viewer "), "every viewer of the task starts from the same camera")
        check('data-tab="fixture-flash"' in task and 'id="run-' in task,
              "the results are tabs by model, each panel anchored by its run")
        check("<dd>81</dd>" in task and "<dd>62</dd>" not in task,
              "the task page shows the pair's OFFICIAL attempt, not the newest recorded one")
        check("пройдено 1 из 2" in task, "the pass count comes from the two runs of the task")
        check("нет данных" in models, "an unmeasured metric is shown as no data, not as zero")
        check("Действий в КОМПАС" in task and "<dd>81</dd>" in task,
              "the shown attempt's call count reaches the page")
        check("Модели ИИ" in task and "What the models made" in english and "Korpus: model" in english,
              "the english page is translated and uses title_en")
        check("Построй корпус" in task, "the task text is on the page, folded")
        check("1.25 USD" in scored_page and "фактически, по счёту" in scored_page,
              "a billed cost is shown as it is and named as the bill")
        check("≈ 0.50 USD" in drawing and "оценка по тарифу" in drawing,
              "a tariff estimate is marked as one")
        check("не записана" in task and "0.00 USD" not in task,
              "a run without a cost says so and is never shown as zero")
        check("≈ 1.75 USD" in home and "Потрачено на все задачи" in home
              and "по счёту, часть - оценка по тарифу" in home,
              "the models table sums what each model spent, an estimate marked")
        # The drawing pages: the sheet opens full size, the score is shown by criterion.
        check('data-zoom' in drawing and "files/korpus-2d/drawing.png" in drawing,
              "the drawing of the task opens full size")
        check("90.9%" in drawing and "Не пройдено" in drawing,
              "the drawing score stays a score, and a partial attempt is not a verdict of its own")
        check("Снимок листа для этой попытки не сохранён." in drawing,
              "an attempt without a sheet picture says so")
        check("files/korpus-3d-to-2d/20261201-abcdef1-1/sheet.png" in scored_page,
              "the result panel shows the sheet the instrument exported from the drawing")
        # MEASURED: an attempt recorded before the instrument exported a sheet can still get one
        # (`bench-run.py --sheet-preview`); the site reads the picture from the attempt directory.
        sheet_path = os.path.join(results_dir, "20261201-abcdef1", "korpus-2d", "1", "sheet.png")
        write_text(sheet_path, "png")
        build()
        with_sheet = read("task-korpus-2d.ru.html")
        check("files/korpus-2d/20261201-abcdef1-1/sheet.png" in with_sheet
              and "Снимок листа для этой попытки не сохранён." not in with_sheet,
              "a sheet exported after the attempt is shown and the page stops saying it is missing")
        os.remove(sheet_path)
        check("Оценка по критериям" in scored_page and "26 / 30" in scored_page and "86%" in scored_page,
              "the score is shown by criterion, points out of weight")
        check("Геометрия проекций" in scored_page and "Компоновка и оформление" in scored_page,
              "every criterion is named on the page")
        # Only the model and the drawing are graphics: no diagram, no result thumbnail, no scene of
        # several bodies (a customer decision). History: docs/decisions/bench.md#viewer-diff
        pictures = [src for page_text in (home, task, drawing, scored_page)
                    for src in re.findall(r'<img[^>]*\ssrc="([^"]+)"', page_text)]
        check(pictures and all(src.startswith("preview/") or src.endswith(("/sheet.png",
                                                                           "/drawing.png"))
                               for src in pictures),
              "every picture of a page is the model's own preview or a drawing")
        check("bar-row" not in every and "meter" not in every and "<canvas" not in every
              and "diff-" not in every and "compare-" not in every,
              "no diagram, difference image or compared scene on any page")
        bodies = [src for page_text in (task, scored_page)
                  for src in re.findall(r'<model-viewer[^>]*\ssrc="([^"]+)"', page_text)]
        check(bodies and all(src.endswith(("model.glb", "reference.glb")) for src in bodies),
              "every viewer turns one body: no scene of several parts")
        check(pretty_percent(99.987) == "99.9%" and pretty_percent(60.0) == "60%"
              and pretty_percent(None) is None, "a percentage is cut down, never rounded up to 100")
        # A geometry miss is said in words, from the judge's own row.
        record = os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "1", "result.json")
        before = read_text(record)
        rejudged = json.loads(before)
        rejudged["verify"]["rows"] = [
            {"id": "volume", "status": "passed", "model": 100.0, "reference": 100.0},
            {"id": "hausdorff", "status": "failed", "deviation": 2.5, "tolerance": 1.1},
            {"id": "symdiff", "status": "passed", "model": 0.0, "reference": 0.0}]
        write_text(os.path.join(os.path.dirname(record), "rejudged.json"),
                   json.dumps(rejudged, ensure_ascii=False, indent=2))
        build()
        task = read("task-korpus-3d.ru.html")
        check("100%" in task and "2.5 мм при допуске 1.1 мм" in task,
              "a rejudged result replaces the recorded one, and a miss is named with its numbers")
        check("largest deviation 2.5 mm" in read("task-korpus-3d.en.html"),
              "the english page names the miss too")
        check(read_text(record) == before, "the recorded result file is not rewritten")
        os.remove(os.path.join(os.path.dirname(record), "rejudged.json"))
        # A stale page and a stale model of an unpublished task must not survive a rebuild.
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
        # The mutation check: a changed file must change the page, and a number that no file holds
        # must not appear at all. This is what "no number in a template" means in practice.
        result = json.loads(read_text(record))
        result["calls"]["mcp_calls"] = 8123
        write_text(record, json.dumps(result, ensure_ascii=False, indent=2))
        build()
        task = read("task-korpus-3d.ru.html")
        check("<dd>8123</dd>" in task and "<dd>81</dd>" not in task,
              "the mutated call count reached the page and the old one is gone")
        check("999999" not in task, "a number no file holds is absent from the page")
        # A run whose record names no model is not on the site: nobody could say who made it.
        unnamed = json.loads(read_text(record))
        unnamed["agent"] = None
        write_text(os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "3", "result.json"),
                   json.dumps(unnamed, ensure_ascii=False, indent=2))
        build()
        check("unknown" not in read("index.ru.html") and "пройдено 1 из 2" in read("task-korpus-3d.ru.html"),
              "a run without a named model is left out of the counts and the tables")
        # Refusals: no renderer, and a published task that breaks the level rule.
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
        # --- the rating page: numbers come from the attempts, and the place obeys the declared set.
        check("Общий рейтинг 50/50" in models and "74.2%" in models,
              "at full comparable coverage the overall 50/50 is shown and counted from the tasks")
        check("60%" in models and "90.9%" in models and "86%" in models
              and "Среднее" in models and "Медиана" in models and "Успешных попыток" in models
              and "Покрытие" in models and "Версия КОМПАС" in models,
              "the rating publishes average, median, best, pass rate, coverage and versions")
        check(models.count('data-dir="') == 5 and ".filters{display:none;" in models,
              "the history lists every attempt without a script and the filters need one")
        check(all('data-filter="%s"' % name in models
                  for name in ("dir", "level", "suite", "mcp", "model", "date")),
              "every declared filter - direction, level, set, MCP, model, date - is on the page")
        check("Лимит исчерпан" in models and "вне рейтинга" in models,
              "an attempt stopped by the limit is published with its status and marked outside")
        # INVARIANT: the rating is text and tables - the site's only graphics are the model and the
        # drawing. History: docs/decisions/bench.md#viewer-diff
        check("<img" not in models and "<canvas" not in models and "<model-viewer" not in models
              and "<svg" not in models.replace(LOGO, ""),
              "the rating page has no picture, canvas, viewer or icon: only the logo is a picture")
        # A model whose attempts are not one declared set loses its place and the page says why.
        record = os.path.join(results_dir, "20261201-abcdef1", "korpus-2d", "1", "result.json")
        before = read_text(record)
        other = json.loads(before)
        other["suite_version"] = "other-set"
        write_text(record, json.dumps(other, ensure_ascii=False, indent=2))
        build()
        split = read("models.ru.html")
        check("Недостаточно сопоставимых результатов" in split
              and "попытки сделаны в разных наборах версий" in split,
              "a row whose attempts are not from one declared set has no place and says why")
        check("Общий рейтинг 50/50" not in split,
              "the overall 50/50 is withheld when a direction cannot be ranked")
        write_text(record, before)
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
        check(money(TEXT["ru"], [probe_run(1.0)]) is None
              and "не записана" in models,
              "an unknown cost stays without a number and is never counted as zero")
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

    # TEST: a pair shows its official attempt, and the page's money is the sum over every attempt.
    # History: docs/decisions/bench.md#openrouter
    runs = [{"_repeat": "1", "status": "infrastructure_error", "tree_dirty": False,
             "commit": "a" * 40, "build_stamp": "x+" + "a" * 40, "cost": {"usd": 0.4}},
            {"_repeat": "2", "official": True, "verdict": "fail", "tree_dirty": True,
             "cost": {"usd": 1.6}}]
    chosen, attempts = attempt_for(runs)
    facts = pair_facts(runs)
    check(chosen["_repeat"] == "2" and attempts == 2,
          "the shown attempt of a pair is its official one, not the newest scored one")
    check(facts["retries"] == 1 and abs(facts["usd"] - 2.0) < 1e-9,
          "a pair counts its environment retries and the money of every attempt")
    check(pair_facts([{"cost": {"usd": None}}])["usd"] is None,
          "a pair without a single known cost stays without a number, not at zero")
    # TEST: the official attempt's tab comes first; a probe sorts the experimental pair first by its
    # model key, so only the rule can put the official one ahead.
    tabs = pairs_of([{"agent": {"provider": "a", "model": "experimental"}, "official": False},
                     {"agent": {"provider": "b", "model": "official"}, "official": True}])
    check([pair["run"]["official"] for pair in tabs] == [True, False],
          "the official attempt's tab comes first, the experimental pairs after")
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
