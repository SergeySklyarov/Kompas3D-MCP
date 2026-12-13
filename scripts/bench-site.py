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
benchmark in three steps, shows a card per task and a table of models against tasks. A task page shows
what the model was given (the sheet, or the part in the 3D -> drawing direction) and one tab per model:
its model turning in the browser or its sheet, the metric, the verdict, time, actions and cost, the
shape check in words or the drawing score by criterion. Below the tabs of a 3D task, a folded mode
shows the EXACT difference from the reference - the extra and the missing material as boolean bodies
of the kernel, with a legend and layer switches - and a compare section puts the best part of every
model side by side in one scale and one point of view. Every attempt and the task text are folded
below. Per-tool findings, judge rows, the reference as an answer and runs without a named model are
not published.

WHY THE DIFFERENCES AGREE WITH THE JUDGE. `scripts/bench-site-diff.py` cuts the extra material
(`result` minus `reference`) and the missing one (`reference` minus `result`) in the frame
`geom-verify.py` aligned the pair in, so their volumes add up to the `symdiff` row of the same result
file. A build where they do not add up is refused: a page that shows a number no measurement holds is
worse than no page.

WHY PREVIEWS EXIST. A browser without WebGL, and a reader who does not wait for a model, must still
see the shape. `scripts/bench-site-preview.py` renders the reference and every agent model with ONE
camera per task, taken from the reference's bounding box; the same numbers become the `camera-orbit`
attributes of every `<model-viewer>` of that task, so the interactive view starts where the pictures
start. A build without the OCCT environment refuses instead of publishing a page without previews.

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
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BENCH = os.path.join(ROOT, "bench")
TASKS = os.path.join(BENCH, "tasks")
RESULTS = os.path.join(BENCH, "results")
GLB_TOOL = os.path.join(ROOT, "scripts", "bench-site-glb.py")
PREVIEW_TOOL = os.path.join(ROOT, "scripts", "bench-site-preview.py")
DIFF_TOOL = os.path.join(ROOT, "scripts", "bench-site-diff.py")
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
VERDICTS = ("pass", "partial", "fail", "error", "timeout", "limit")
# INVARIANT: the instrument measures the judge's own symmetric difference of the same pair next to
# the two cuts, and that number must be the one the result file recorded. A row beyond this share of
# the reference is a changed file, not a rounding, and stops the build.
# MEASURED: the recomputation is deterministic on the same files, so the fuzz of the two boolean
# routes stays inside the instrument (`bench-site-diff.py CUT_AGREEMENT`) and never reaches here.
DIFF_AGREEMENT = 0.001
_BENCH_MODULE = None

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
# plain link, so the page never depends on this code to show a number. The `webgl` class swaps the
# static difference pictures for the turning layers, so a browser without WebGL keeps the pictures
# (TZ §9.2); the camera helper makes two viewers share one scale and one point of view (TZ §4.2).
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
    "document.querySelectorAll('.diff-legend input[data-layer]').forEach(function(toggle){"
    "toggle.addEventListener('change',function(){"
    "var box=toggle.closest('.diff-box');"
    "var viewer=box&&box.querySelector('model-viewer');if(!viewer)return;"
    "var pick=function(name){return box.querySelector('input[data-layer=\"'+name+'\"]');};"
    "var extra=pick('extra'),missing=pick('missing');"
    "var showExtra=!!(extra&&extra.checked),showMissing=!!(missing&&missing.checked);"
    "var name=!showExtra&&!showMissing?'part':(showExtra&&showMissing?'all':"
    "(showExtra?'extra':'missing'));"
    "var src=viewer.getAttribute('data-src-'+name);"
    "if(src)viewer.setAttribute('src',src);});});"
    "document.querySelectorAll('[data-reset]').forEach(function(button){"
    "button.addEventListener('click',function(){"
    "var root=button.closest('section')||document;"
    "root.querySelectorAll('model-viewer[data-orbit]').forEach(function(v){"
    "v.cameraOrbit=v.dataset.orbit;if(v.jumpCameraToGoal)v.jumpCameraToGoal();});});});")

CSS = """
:root{--ink:#0f172a;--muted:#5b6478;--line:#e6e9f2;--bg:#f5f7fb;--card:#fff;--brand:#4f6bff;
--brand2:#22d3ee;--night:#0b1020;--pass:#16a34a;--partial:#d97706;--fail:#dc2626;--error:#7c3aed;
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
.viewer{height:520px;border-radius:16px;background:radial-gradient(circle at 50% 35%,#ffffff 0%,
#e8ecf6 75%)}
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
.thumb{height:220px;background:linear-gradient(180deg,#f1f4fb,#e4e9f5);display:flex;align-items:center;
justify-content:center;overflow:hidden}
.thumb img{width:100%;height:100%;object-fit:contain;padding:12px}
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
.chip.pass{background:var(--pass)}.chip.partial{background:var(--partial)}.chip.fail{background:var(--fail)}
.chip.error{background:var(--error)}.chip.limit{background:var(--limit)}
.pill{display:inline-block;font-size:12px;font-weight:600;border-radius:999px;padding:3px 10px;
margin-left:8px;background:#f1f5f9;color:var(--timeout)}
.pill.pass{background:#dcfce7;color:#166534}.pill.partial{background:#fef3c7;color:#92400e}
.pill.fail{background:#fee2e2;color:#991b1b}.pill.error{background:#ede9fe;color:#5b21b6}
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
.bar-row{display:grid;grid-template-columns:1fr 110px 56px;gap:10px;align-items:center;font-size:14px;
margin:8px 0}
.meter{height:8px;background:#eef1f7;border-radius:99px;overflow:hidden}
.meter i{display:block;height:100%;background:linear-gradient(90deg,var(--brand),var(--brand2))}
.bar-row b{text-align:right;font-size:13px}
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
.diff-box{margin-top:16px;background:#fff;border:1px solid var(--line);border-radius:16px}
.diff-box summary{cursor:pointer;padding:14px 18px;font-weight:600;list-style:none;display:flex;
gap:10px;flex-wrap:wrap;align-items:baseline}
.diff-box summary span{color:var(--muted);font-weight:400;font-size:14px}
.diff-box summary::after{content:"\\203A";margin-left:auto;transition:transform .2s ease}
.diff-box[open] summary::after{transform:rotate(90deg)}
.diff-body{padding:0 18px 18px}
.diff-note{color:var(--muted);font-size:14px;margin:0 0 12px}
.diff-live{display:none}
.webgl .diff-live{display:block}
.webgl .diff-static{display:none}
.diff-static{display:grid;grid-template-columns:repeat(3,1fr);gap:12px;margin:0}
.diff-static img{width:100%;border-radius:12px;border:1px solid var(--line);background:#f1f4fb}
.diff-static figcaption{font-size:13px;color:var(--muted);margin-top:6px;text-align:center}
.diff-static figcaption b{display:block;color:var(--ink)}
.diff-legend{display:flex;flex-wrap:wrap;gap:8px 18px;margin:12px 0 0;font-size:14px;
list-style:none;padding:0}
.diff-legend li{display:flex;align-items:center;gap:8px}
.diff-legend li.empty{color:var(--muted)}
.diff-legend label{display:inline-flex;align-items:center;gap:8px;cursor:pointer}
.diff-legend input{margin:0}
.diff-legend .tick{width:13px;height:13px;flex:none}
.diff-legend b{font-weight:600}
.sw{width:14px;height:14px;border-radius:4px;display:inline-block;border:1px solid rgba(0,0,0,.15)}
.sw.base{background:#8c949e}.sw.extra{background:#dc2626}.sw.missing{background:#2563eb}
.diff-reset,.compare-reset{margin-top:12px;border:1px solid var(--line);background:#fff;
border-radius:10px;padding:8px 14px;font:inherit;font-size:14px;font-weight:600;color:var(--ink);
cursor:pointer}
.diff-viewer,.compare-viewer{margin-top:4px}
.compare-legend li{gap:10px}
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
.diff-static{grid-template-columns:1fr}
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
        "verdicts": {"pass": "Пройдено", "partial": "Частично", "fail": "Не пройдено",
                     "error": "Ошибка", "timeout": "Время вышло", "limit": "Лимит исчерпан"},
        "open_task": "Открыть задачу →", "back": "← Все задачи",
        "input_title": "Что получила модель", "input_sheet": "Чертёж из задания",
        "input_model": "3D-модель из задания",
        "zoom_hint": "Нажмите на лист, чтобы рассмотреть его в полном размере.",
        "rotate_hint": "Модель можно вращать мышью или пальцем.",
        "results_title": "Что сделали модели",
        "no_model": "Модель не выгрузила деталь.",
        "no_sheet": "Снимок листа для этой попытки не сохранён.",
        "no_preview": "изображения нет", "no_data": "нет данных",
        "no_runs": "Попыток пока нет.",
        "time": "Время", "minutes": "%.1f мин", "calls": "Действий в КОМПАС", "cost": "Стоимость",
        "date": "Дата", "attempts_label": "Попыток", "result": "Результат",
        "checks_title": "Проверка формы",
        "diff_title": "Отличия от эталона",
        "diff_shared": "совпадающий с эталоном материал",
        "diff_extra": "лишний материал",
        "diff_missing": "недостающий материал",
        "diff_none": "нет",
        "diff_amount": "%s мм³, %s объёма эталона",
        "diff_note": "Отличия построены булевой операцией по тем же файлам и в том же совмещении, "
                     "что и оценка: серое - материал, который совпал с эталоном, красное - материал "
                     "сверх эталона, синее - материал эталона, которого нет в детали. Сам эталон "
                     "отдельной моделью не показан.",
        "diff_failed": "Отличия не построены: %s",
        "compare_title": "Сравнить модели",
        "compare_lead": "Лучшая деталь каждой модели в одном масштабе и ракурсе: камера общая по "
                        "габаритам всех деталей. Вращайте любую - остальные повторяют.",
        "compare_reset": "Сброс камеры",
        "compare_note": "Детали приведены к системе координат эталона тем же совмещением, с которым "
                        "считали совпадение.",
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
        "verdicts": {"pass": "Passed", "partial": "Partial", "fail": "Failed", "error": "Error",
                     "timeout": "Timed out", "limit": "Limit reached"},
        "open_task": "Open the task →", "back": "← All tasks",
        "input_title": "What the model was given", "input_sheet": "The drawing of the task",
        "input_model": "The 3D model of the task",
        "zoom_hint": "Click the sheet to see it full size.",
        "rotate_hint": "Turn the model with the mouse or a finger.",
        "results_title": "What the models made",
        "no_model": "The model exported no part.",
        "no_sheet": "No sheet picture was saved for this attempt.",
        "no_preview": "no picture", "no_data": "no data",
        "no_runs": "No attempts yet.",
        "time": "Time", "minutes": "%.1f min", "calls": "Actions in KOMPAS", "cost": "Cost",
        "date": "Date", "attempts_label": "Attempts", "result": "Result",
        "checks_title": "Shape check",
        "diff_title": "Difference from the reference",
        "diff_shared": "material that matches the reference",
        "diff_extra": "extra material",
        "diff_missing": "missing material",
        "diff_none": "none",
        "diff_amount": "%s mm³, %s of the reference volume",
        "diff_note": "The difference is built by a boolean operation on the same files and in the "
                     "same alignment as the score: grey is the material that matches the reference, "
                     "red is material beyond it, blue is material of the reference the part has not. "
                     "The reference itself is not shown as a model of its own.",
        "diff_failed": "The difference was not built: %s",
        "compare_title": "Compare the models",
        "compare_lead": "The best part of every model in one scale and one point of view: the "
                        "camera is shared by the bounding box of all parts. Turn any of them and "
                        "the others follow.",
        "compare_reset": "Reset the camera",
        "compare_note": "The parts are moved into the reference frame by the same alignment the "
                        "score was measured with.",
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

    def diff(self, reference_relative, model_relative, folder, verify):
        """The difference bodies of one attempt, built next to its model in the OCCT environment.

        INVARIANT: the instrument reads the same two files the judge read, with the task's own
        alignment and tolerance, so `extra + missing` is the judge's symmetric difference and not a
        second measurement. A refusal comes back as a record: the page then says the difference was
        not built instead of showing an approximation of it (TZ §4.3).
        History: docs/decisions/bench.md#viewer-diff
        """
        if not self.occt:
            return None
        target = os.path.join(self.out_dir, folder)
        job = {"reference": os.path.join(self.out_dir, reference_relative),
               "align": verify.get("align") or "none",
               "tol": float(verify.get("tol_mm") or 0.0),
               "orbit": PREVIEW_ORBIT, "field_of_view": FIELD_OF_VIEW,
               "width": PREVIEW_WIDTH, "height": PREVIEW_HEIGHT, "fill": 0.92,
               "items": [{"model": os.path.join(self.out_dir, model_relative), "out": target}]}
        job_path = os.path.join(target, "diff.job.json")
        write_text(job_path, json.dumps(job, ensure_ascii=False, indent=2))
        code, out, err = run([self.occt, "-I", DIFF_TOOL, job_path])
        record_path = os.path.join(target, "diff.json")
        if code != 0 or not os.path.isfile(record_path):
            raise SystemExit("site: the difference failed for %s: %s"
                             % (model_relative, (out + err).strip()[-400:]))
        os.remove(job_path)
        record = json.loads(read_text(record_path))
        if self.verbose:
            say("  diff %s: %s" % (folder, record["refused"] if "refused" in record
                                   else "extra %.1f mm3, missing %.1f mm3"
                                   % (record["extra"]["volume"], record["missing"]["volume"])))
        return record

    def compare(self, reference_relative, model_steps, folder, verify):
        """The parts of several models in ONE scene, in the order given, in the OCCT environment.

        INVARIANT: the scene is one model, so the browser frames it once and every part keeps its own
        size next to the others (TZ §4.2). A refusal comes back as a record; the page then publishes
        no comparison rather than one framed per part.
        History: docs/decisions/bench.md#viewer-diff
        """
        if not self.occt or len(model_steps) < 2:
            return None
        target = os.path.join(self.out_dir, folder)
        job = {"reference": os.path.join(self.out_dir, reference_relative),
               "align": verify.get("align") or "none",
               "tol": float(verify.get("tol_mm") or 0.0),
               "orbit": PREVIEW_ORBIT, "field_of_view": FIELD_OF_VIEW,
               "width": PREVIEW_WIDTH, "height": PREVIEW_HEIGHT, "fill": 0.92,
               "items": [], "compare": {"out": target, "items": [{"model": step}
                                                                 for step in model_steps]}}
        job_path = os.path.join(target, "compare.job.json")
        write_text(job_path, json.dumps(job, ensure_ascii=False, indent=2))
        code, out, err = run([self.occt, "-I", DIFF_TOOL, job_path])
        record_path = os.path.join(target, "compare.json")
        if code != 0 or not os.path.isfile(record_path):
            raise SystemExit("site: the comparison failed for %s: %s"
                             % (folder, (out + err).strip()[-400:]))
        os.remove(job_path)
        record = json.loads(read_text(record_path))
        if self.verbose:
            say("  compare %s: %s" % (folder, record.get("refused") or record["glb"]))
        return record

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
        for name in current.get("artifacts_copied") or []:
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
    verify = task.get("verify") or {}
    if verify.get("kind") == "geom" and entry["reference"]:
        for current in runs:
            mine = entry["runs"].get(current["_key"]) or {}
            if not mine.get("step"):
                continue
            mine["folder"] = os.path.dirname(mine["step"])
            mine["diff"] = artifacts.diff(entry["reference"]["step"], mine["step"],
                                          mine["folder"], verify)
        chosen = compare_bodies(task, runs, entry)
        if len(chosen) >= 2:
            folder = os.path.join("files", task["id"], "compare").replace(os.sep, "/")
            record = artifacts.compare(entry["reference"]["step"],
                                       [os.path.join(artifacts.out_dir,
                                                     entry["runs"][run["_key"]]["step"])
                                        for _key, run, _record in chosen], folder, verify)
            if record:
                record["glb"] = site_path(folder, record["glb"]) if record.get("glb") else None
                entry["compare"] = record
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
    return (run.get("agent") or {}).get("model") or "unknown"


def model_slug(key):
    return re.sub(r"[^a-z0-9]+", "-", ("%s-%s" % key).lower()).strip("-")


def verdict_pill(text, verdict):
    name = verdict if verdict in VERDICTS else "error"
    return '<span class="pill %s">%s</span>' % (name, esc(text["verdicts"].get(name, name)))


def pairs_of(runs):
    """The model + task pairs of one task: the shown attempt and the facts of every attempt."""
    groups = {}
    for run in runs:
        groups.setdefault(model_key(run), []).append(run)
    pairs = []
    for key in sorted(groups):
        chosen, _count = attempt_for(groups[key])
        facts = pair_facts(groups[key])
        facts["runs"] = groups[key]
        pairs.append({"key": key, "run": chosen, "facts": facts, "runs": groups[key]})
    return pairs


def best_visual(task, entry, runs):
    """The picture of a task's card: the best agent result that has one, else the task's own sheet."""
    ordered = sorted(runs, key=lambda run: -(metric_value(task, run) or -1.0))
    for run in ordered:
        mine = entry["runs"].get(run["_key"]) or {}
        if mine.get("preview"):
            return mine["preview"]
        if mine.get("sheet"):
            return mine["sheet"]
    sheet = sheet_input(entry)
    return sheet["path"] if sheet else None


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


def angles_of(camera):
    """The point of view of a task: the same two numbers for every viewer of its pages."""
    return "%sdeg %sdeg" % (fmt_number(camera["theta"]), fmt_number(camera["phi"]))


def orbit(camera, scene=False):
    """The orbit attribute of a viewer: the task's angles and the distance its own framing solves.

    INVARIANT: every viewer of a task looks from the same side, so two pictures of one task are
    comparable. MEASURED: `model-viewer` 4.1.0 clamps a requested distance to about 1,05 of the
    framing it solves for the model itself (asked 210,482 and 400 for one body, got 164,37), so a
    radius in millimetres is not honoured and each model is framed by its own box. A scene therefore
    takes the angles alone (`auto`): its bodies are ONE model, so they share the scale by
    construction. History: docs/decisions/bench.md#viewer-diff
    """
    if not camera:
        return ""
    return 'camera-orbit="%s%s"' % (angles_of(camera), "" if scene else " 140%")


def viewer(source, caption, camera, css="viewer", scene=False, still=False, extra=""):
    """One interactive model: it turns by itself until touched, and the mouse or a finger takes over.

    INVARIANT: a viewer shows ONE model, so the browser frames it by that model's box; the page never
    puts two models in two viewers and calls them one scale (TZ §4.2). Zoom is off: a wheel over a
    model must scroll the page. `scene` is a one-model scene of several bodies; `still` keeps the
    parts where they stand, because a row of bodies that turns hides one behind another (TZ §4.2);
    `extra` carries attributes only that viewer uses. History: docs/decisions/bench.md#site-design
    """
    reset = ' data-orbit="%s%s"' % (angles_of(camera), "" if scene else " 140%") if camera else ""
    motion = "" if still else ('auto-rotate auto-rotate-delay="1500" rotation-per-second="18deg" ')
    return ('<model-viewer class="%s" src="%s" alt="%s" %s camera-controls disable-zoom %s'
            'interaction-prompt="none" touch-action="pan-y" shadow-intensity="0.6" exposure="1.05" '
            'environment-image="neutral" loading="lazy"%s%s></model-viewer>'
            % (esc(css), esc(source), esc(caption), orbit(camera, scene), motion, reset, extra))


def zoom_image(source, caption, css="sheet"):
    """A sheet picture that opens full size over the page; without scripts it is a plain link."""
    return ('<a class="zoom" href="%s" data-zoom><img class="%s" src="%s" alt="%s" loading="lazy">'
            '</a>' % (esc(source), esc(css), esc(source), esc(caption)))


def topbar(text, canonical, prefix=""):
    other = TEXT[text["other_lang"]]
    home = "index.%s.html" % text["lang"]
    return ('<header class="topbar"><div class="wrap bar"><a class="brand" href="%s">%s'
            '<span>%s</span></a><nav><a href="%s#tasks">%s</a><a href="%s#models">%s</a>'
            '<a href="%s#how">%s</a><a href="%s">GitHub</a>'
            '<a class="lang" href="%s.%s.html">%s</a></nav></div></header>'
            % (esc(home), LOGO, esc(text["brand"]), esc(home), esc(text["nav_tasks"]),
               esc(home), esc(text["nav_models"]), esc(home), esc(text["nav_how"]),
               esc(REPO_URL), esc(canonical), esc(text["other_lang"]),
               esc(other["lang"].upper())))


def page(text, title, body, canonical, built, version):
    """The shell every page shares: the bar, the footer and the scripts the body needs."""
    script = ""
    if "<model-viewer" in body:
        script = ('<script type="module" src="%s" integrity="%s" crossorigin="anonymous">'
                  '</script>' % (esc(VIEWER_URL), esc(VIEWER_INTEGRITY)))
    footer = ('<footer class="footer"><div class="wrap foot"><div><div class="brand">%s<span>%s'
              '</span></div><p>%s</p></div><div class="foot-meta"><a href="%s">%s</a>'
              '<span>%s %s</span><span>%s %s</span></div></div></footer>'
              % (LOGO, esc(text["brand"]), esc(text["footer_about"]), esc(REPO_URL),
                 esc(text["repo"]), esc(text["server"]), esc(version), esc(text["built"]),
                 esc(built)))
    return ("<!DOCTYPE html>\n<html lang=\"%s\"><head><meta charset=\"utf-8\">"
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            "<meta name=\"description\" content=\"%s\"><title>%s</title><style>%s</style>"
            "</head><body>%s%s%s<div class=\"lightbox\" hidden><img alt=\"\"></div>"
            "<script>%s</script>%s</body></html>\n"
            % (esc(text["lang"]), esc(text["hero_lead"]), esc(title), CSS,
               topbar(text, canonical), body, footer, PAGE_SCRIPT, script))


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
                  % (viewer(mine["glb"], model_name(run), camera, "viewer hero-viewer"),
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
    name = run.get("verdict") if run.get("verdict") in VERDICTS else "error"
    return '<span class="chip %s">%s</span>' % (name, esc(pretty_percent(value) or text["no_data"]))


def task_card(text, task, runs, entry):
    picture = best_visual(task, entry, runs)
    image = ('<img src="%s" alt="%s" loading="lazy">' % (esc(picture), esc(task_title(task, text["lang"])))
             if picture else '<div class="noimg">%s</div>' % esc(text["no_preview"]))
    rows = "".join('<li><span>%s</span>%s</li>' % (esc(model_name(pair["run"])),
                                                    score_chip(text, task, pair["run"]))
                   for pair in pairs_of(runs))
    return ('<a class="task-card" href="task-%s.%s.html"><div class="thumb">%s</div>'
            '<div class="task-body"><div class="tags"><span class="tag">%s</span></div>'
            '<h3>%s</h3><p>%s</p><div class="mini-label">%s</div><ul class="mini">%s</ul>'
            '<span class="more">%s</span></div></a>'
            % (esc(task["id"]), esc(text["lang"]), image,
               esc(text["directions"].get(task.get("direction"), "-")),
               esc(task_title(task, text["lang"])),
               esc(text["direction_blurbs"].get(task.get("direction"), "")),
               esc(metric_label(text, task)), rows or '<li>%s</li>' % esc(text["no_runs"]),
               esc(text["open_task"])))


def tasks_section(text, tasks, runs_by_task, entries):
    cards = "".join(task_card(text, task, runs_by_task[task["id"]], entries[task["id"]])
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
            cells.append('<td>%s%s</td>' % (score_chip(text, task, run),
                                            verdict_pill(text, run.get("verdict"))))
        spent = [run for runs in runs_by_task.values() for run in runs if model_key(run) == key]
        cells.append('<td class="spent"><b>%s</b><small>%s</small></td>'
                     % (esc(money(text, spent) or text["cost_none"]), esc(money_note(text, spent))))
        rows.append('<tr id="model-%s"><th><b>%s</b><span>%s</span></th>%s</tr>'
                    % (esc(model_slug(key)), esc(key[1]), esc(provider_name(key[0])),
                       "".join(cells)))
    return ('<section id="models" class="section"><div class="wrap"><h2>%s</h2>'
            '<p class="section-lead">%s</p><div class="table-wrap"><table class="matrix"><thead>'
            '<tr><th>%s</th>%s<th>%s</th></tr></thead><tbody>%s</tbody></table></div></div></section>'
            % (esc(text["nav_models"]), esc(text["models_lead"]), esc(text["model_col"]), head,
               esc(text["spent"]), "".join(rows)))


def home_page(text, tasks, runs_by_task, entries, built, version):
    body = hero(text, tasks, runs_by_task, entries)
    body += how_section(text)
    body += tasks_section(text, tasks, runs_by_task, entries)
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


def criteria_bars(text, verify):
    """The drawing score by criterion as bars: the points out of the weight of each criterion.

    INVARIANT: a critical error is named before the bars, because it decides the verdict at any
    score. History: docs/decisions/bench.md#drawing-score-v1
    """
    criteria = verify.get("criteria") or []
    block = []
    critical = verify.get("critical") or []
    if critical:
        block.append('<p class="critical">%s: %s</p>'
                     % (esc(text["critical_errors"]),
                        esc(", ".join(text["critical_names"].get(code, code) for code in critical))))
    if criteria:
        bars = []
        for row in criteria:
            weight = row.get("weight") or 0
            points = row.get("points") or 0
            share = 100.0 * points / weight if weight else 0.0
            bars.append('<div class="bar-row"><span>%s</span><div class="meter"><i style="width:%s%%">'
                        '</i></div><b>%s / %s</b></div>'
                        % (esc(text["criteria_names"].get(row.get("id"), row.get("id"))),
                           esc(fmt_number(round(share, 1))), esc(fmt_number(points)),
                           esc(fmt_number(weight))))
        block.append('<div class="block-label">%s</div>%s' % (esc(text["score_by_criteria"]),
                                                              "".join(bars)))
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


def site_path(folder, name):
    """A site-relative path of a file in `folder`: a page addresses files with forward slashes."""
    return folder.rstrip("/") + "/" + name if folder else name


def layer_amount(text, layer, reference_volume):
    """`нет`, or a layer's volume and its share of the reference volume - from the built body."""
    if not layer or layer.get("empty"):
        return text["diff_none"]
    share = 100.0 * float(layer["volume"]) / reference_volume if reference_volume else 0.0
    return text["diff_amount"] % (fmt_number(round(float(layer["volume"]), 1)), pretty_percent(share))


def diff_block(text, mine, entry):
    """The difference of one attempt: the exact bodies in one scene, a legend with words and switches.

    INVARIANT: the numbers are the volumes of the built difference bodies, read from the record of the
    instrument that cut them; a refused cut says so instead of drawing an approximation, and an empty
    one says `нет` instead of naming a file it does not have. The layer switches swap the ONE scene
    the page turns, because separate viewers would be framed one by one and lose the common scale.
    The grey body is the material the part shares with the reference, not the whole part: the whole
    part would put a second surface under the extra layer (see `bench-site-diff.py`).
    History: docs/decisions/bench.md#viewer-diff
    """
    record = mine.get("diff") or {}
    if not record:
        return ""
    if "refused" in record:
        return ('<p class="diff-note diff-refused">%s</p>'
                % esc(text["diff_failed"] % record["refused"]))
    reference_volume = record.get("reference_volume") or 0.0
    camera = entry.get("camera") or record.get("camera")
    folder = mine.get("folder") or ""
    scenes = record.get("scenes") or {}
    shared = record.get("shared") or {}
    extra = record.get("extra") or {}
    missing = record.get("missing") or {}
    def scene_of(name, fallback):
        chosen = scenes.get(name) or fallback
        return site_path(folder, chosen) if chosen else None
    sources = {"part": shared.get("glb") and site_path(folder, shared["glb"]),
               "extra": scene_of("extra", shared.get("glb")),
               "missing": scene_of("missing", shared.get("glb")),
               "all": scene_of("all", shared.get("glb"))}
    layers = (("base", text["diff_shared"], shared, None),
              ("extra", text["diff_extra"], extra, "extra"),
              ("missing", text["diff_missing"], missing, "missing"))
    pictures, legend, summary = [], [], []
    for name, caption, layer, css in layers:
        amount = layer_amount(text, layer, reference_volume)
        if css:
            summary.append("%s: %s" % (caption, amount))
        picture = site_path(folder, layer["png"]) if layer.get("png") else None
        if picture:
            pictures.append('<figure><img src="%s" alt="%s" loading="lazy"><figcaption><b>%s</b>%s'
                            '</figcaption></figure>'
                            % (esc(picture), esc(caption), esc(caption), esc(amount)))
        else:
            pictures.append('<figure><div class="noimg">%s</div><figcaption><b>%s</b>%s'
                            '</figcaption></figure>'
                            % (esc(text["diff_none"]), esc(caption), esc(amount)))
        swatch = '<i class="sw %s"></i>' % name
        if css and layer.get("glb"):
            legend.append('<li><label><input type="checkbox" data-layer="%s" checked>%s%s</label></li>'
                          % (esc(css), swatch, esc("%s: %s" % (caption, amount))))
        else:
            empty = ' class="empty"' if layer.get("empty") else ""
            legend.append('<li%s><span class="tick" aria-hidden="true"></span>%s%s</li>'
                          % (empty, swatch, esc("%s: %s" % (caption, amount))))
    attributes = "".join(' data-src-%s="%s"' % (name, esc(value))
                         for name, value in sources.items() if value)
    return ('<details class="diff-box"><summary>%s <span>%s</span></summary><div class="diff-body">'
            '<p class="diff-note">%s</p><div class="diff-static">%s</div>'
            '<div class="diff-live">%s<ul class="diff-legend">%s</ul></div></div></details>'
            % (esc(text["diff_title"]), esc(" · ".join(summary)), esc(text["diff_note"]),
               "".join(pictures),
               viewer(sources["all"], text["diff_title"], camera, "viewer diff-viewer",
                      scene=True, extra=attributes),
               "".join(legend)))


def compare_bodies(task, runs, entry):
    """One part per model that has a built difference: the best attempt of that model, up to three."""
    chosen = []
    for pair in pairs_of(runs):
        best = None
        for run in pair["runs"]:
            record = (entry["runs"].get(run["_key"]) or {}).get("diff") or {}
            if not record.get("shared") or "refused" in record:
                continue
            value = metric_value(task, run)
            score = value if isinstance(value, float) else -1.0
            if best is None or score > best[0]:
                best = (score, run, record)
        if best:
            chosen.append((pair["key"], best[1], best[2]))
    return chosen[:3]


def compare_section(text, task, runs, entry):
    """The compared parts in ONE scene: one scale, one point of view, turned together (TZ §4.2).

    INVARIANT: the parts are bodies of one model, so the browser cannot frame them one by one, and a
    part that is twice too big looks twice too big. The legend names each part and its colour in
    words, because the colour alone is not a label (TZ §9.2).
    History: docs/decisions/bench.md#viewer-diff
    """
    record = entry.get("compare") or {}
    bodies = compare_bodies(task, runs, entry)
    if record.get("refused") or not record.get("glb") or len(bodies) < 2:
        return ""
    shades = record.get("bodies") or []
    rows = []
    for index, (key, run, _record) in enumerate(bodies):
        shade = (shades[index] or {}).get("colour") if index < len(shades) else None
        swatch = ('<i class="sw" style="background:%s"></i>' % esc(shade)) if shade else ""
        rows.append('<li>%s<b>%s</b> %s - %s</li>'
                    % (swatch, esc(model_name(run)), esc(provider_name(key[0])),
                       esc(pretty_percent(metric_value(task, run)) or text["no_data"])))
    return ('<section class="section alt"><div class="wrap"><h2>%s</h2><p class="section-lead">%s</p>'
            '%s<ul class="diff-legend compare-legend">%s</ul>'
            '<button class="compare-reset" data-reset type="button">%s</button>'
            '<p class="diff-note">%s</p></div></section>'
            % (esc(text["compare_title"]), esc(text["compare_lead"]),
               viewer(record["glb"], text["compare_title"], entry.get("camera"),
                      "viewer compare-viewer", True, True),
               "".join(rows), esc(text["compare_reset"]), esc(text["compare_note"])))


def result_panel(text, task, pair, entry, active):
    run = pair["run"]
    mine = entry["runs"].get(run["_key"]) or {}
    kind = (task.get("verify") or {}).get("kind")
    if kind == "geom":
        visual = (viewer(mine["glb"], model_name(run), entry.get("camera"))
                  if mine.get("glb") else '<div class="noimg tall">%s</div>' % esc(text["no_model"]))
        visual += diff_block(text, mine, entry)
    else:
        visual = (zoom_image(mine["sheet"], model_name(run)) if mine.get("sheet")
                  else '<div class="noimg tall">%s</div>' % esc(text["no_sheet"]))
    verify = run.get("verify") or {}
    value = metric_value(task, run)
    detail = geom_checks(text, verify) if kind == "geom" else criteria_bars(text, verify)
    return ('<div class="panel%s" id="run-%s" data-panel="%s"><div class="panel-visual">%s</div>'
            '<div class="panel-side"><div class="who"><b>%s</b><span>%s</span></div>'
            '<div class="score"><div class="score-num">%s</div><div class="score-label">%s</div>'
            '</div>%s%s%s</div></div>'
            % (" active" if active else "", esc(run["_key"]), esc(model_slug(pair["key"])), visual,
               esc(model_name(run)), esc(provider_name(pair["key"][0])),
               esc(pretty_percent(value) or text["no_data"]), esc(metric_label(text, task)),
               verdict_pill(text, run.get("verdict")), run_facts(text, run, pair["facts"]), detail))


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
    hint = text["rotate_hint"] if (task.get("verify") or {}).get("kind") == "geom" else text["zoom_hint"]
    return ('<section class="section"><div class="wrap"><h2>%s</h2><p class="section-lead">%s</p>'
            '<div class="tabs">%s</div><div class="panels">%s</div></div></section>'
            % (esc(text["results_title"]), esc(hint), tabs, panels))


def input_section(text, task, entry):
    """What the model was given: the sheet of the task, or the part when the task gives a model."""
    if task.get("direction") == "3d_to_drawing":
        glb = (entry.get("reference") or {}).get("glb")
        visual = (viewer(glb, text["input_model"], entry.get("camera")) if glb
                  else '<div class="noimg tall">%s</div>' % esc(text["no_preview"]))
        caption, hint = text["input_model"], text["rotate_hint"]
    else:
        sheet = sheet_input(entry)
        visual = (zoom_image(sheet["path"], text["input_sheet"], "sheet wide") if sheet
                  else '<div class="noimg tall">%s</div>' % esc(text["no_preview"]))
        caption, hint = text["input_sheet"], text["zoom_hint"]
    return ('<section class="section alt"><div class="wrap"><h2>%s</h2><p class="section-lead">%s'
            '</p><figure class="input">%s<figcaption>%s</figcaption></figure></div></section>'
            % (esc(text["input_title"]), esc(hint), visual, esc(caption)))


def attempts_section(text, task, runs, tasks_dir):
    prompt = read_text(os.path.join(tasks_dir, task["id"], task["prompt"]))
    rows = []
    for current in reversed(runs):
        value = metric_value(task, current)
        rows.append('<tr><td>%s</td><td>%s</td><td>%s</td><td class="num">%s</td>'
                    '<td class="num">%s</td><td class="num">%s</td></tr>'
                    % (esc(model_name(current)), esc((current.get("started_utc") or "-")[:10]),
                       verdict_pill(text, current.get("verdict")),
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
    body += compare_section(text, task, runs, entry)
    body += attempts_section(text, task, runs, tasks_dir)
    return page(text, task_title(task, text["lang"]), body, "task-%s" % task["id"], built, version)


def diff_problems(task, runs, entry):
    """Attempts whose recomputed symmetric difference the result file tells differently.

    INVARIANT: `judge_symdiff` is the symmetric difference of the same pair, measured by the judge's
    own function in the frame the judge used, so it repeats the `symdiff` row of the run. A row that
    no longer matches was changed in the file, and a page must not show a number that file denies.
    History: docs/decisions/bench.md#viewer-diff
    """
    problems = []
    for run in runs:
        record = (entry["runs"].get(run["_key"]) or {}).get("diff") or {}
        if not record or "refused" in record or "judge_symdiff" not in record:
            continue
        rows = {row.get("id"): row for row in (run.get("verify") or {}).get("rows") or []}
        recorded = (rows.get("symdiff") or {}).get("model")
        if not isinstance(recorded, (int, float)) or isinstance(recorded, bool):
            continue
        limit = max(DIFF_AGREEMENT * abs(record.get("reference_volume") or 0.0), 1e-6)
        if abs(record["judge_symdiff"] - recorded) > limit:
            problems.append("%s: the measured symmetric difference is %.3f mm3, the result file "
                            "says %.3f mm3" % (run["_key"], record["judge_symdiff"], recorded))
    return problems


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
             previewer=None):
    """Build the site into a CLEAN `out_dir`; returns the written page names."""
    if base is None:
        base = os.environ.get("KOMPAS_MCP_BENCH_DIR") or os.path.abspath(
            os.path.expanduser(os.path.join("~", "KompasMCP-bench")))
    tasks = load_tasks(tasks_dir)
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
        problems = diff_problems(task, runs_by_task[task["id"]], entries[task["id"]])
        if problems:
            raise SystemExit("site: the differences of %s disagree with the judge: %s"
                             % (task["id"], "; ".join(problems)))
    written = []
    write_text(os.path.join(out_dir, "index.html"), landing_page(TEXT["ru"]))
    written.append("index.html")
    for lang in ("ru", "en"):
        text = TEXT[lang]
        name = "index.%s.html" % lang
        write_text(os.path.join(out_dir, name),
                   home_page(text, tasks, runs_by_task, entries, built, version))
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
    """Relative links that name no file in the site: a page must not promise what it does not ship.

    INVARIANT: `data-src-*` are links too - the difference mode swaps the scene through them, so a
    missing scene file is a broken link exactly like an `<img src>` that leads nowhere.
    """
    broken = []
    for name in names:
        text = read_text(os.path.join(out_dir, name))
        for target in re.findall(r'(?:href|src|data-src-[a-z]+)="([^"]+)"', text):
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
        # A second and a third model of the same task: one with a built difference and one whose
        # boolean failed, so both states of the difference mode are on the page.
        ("korpus-3d", "4", "fail", 40, 100000, 400.0,
         {"verdict": "fail", "tolerance_mm": 1.1, "rows": [
             {"id": "volume", "status": "passed", "model": 70.0, "reference": 100.0},
             {"id": "symdiff", "status": "failed", "model": 60.0, "reference": 0.0}]},
         ["model.step"]),
        ("korpus-3d", "5", "error", 12, 20000, 90.0,
         {"verdict": "error", "tolerance_mm": 1.1, "rows": [
             {"id": "volume", "status": "passed", "model": 100.0, "reference": 100.0},
             {"id": "symdiff", "status": "failed", "model": 90.0, "reference": 0.0}]},
         ["model.step"]),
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
        result = {"task": task_id, "repeat": int(repeat), "task_version": 2 if repeat == "2" else None,
                  "verdict": verdict, "reason": None,
                  "started_utc": "2026-12-01T0%s:00:00Z" % repeat, "elapsed_s": seconds,
                  "commit": "abcdef1234567890", "version": "0.19.0", "tree_dirty": False,
                  "build_stamp": "0.19.0+abcdef1234567890",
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
    # The two extra runs are other models of the same task: a pair is a model AND a task.
    for repeat, name in (("4", "pro"), ("5", "slow")):
        path = os.path.join(day, "korpus-3d", repeat, "result.json")
        result = json.loads(read_text(path))
        result["agent"] = {"provider": "fixture", "model": name}
        write_text(path, json.dumps(result, ensure_ascii=False, indent=2))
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


# TEST: the difference volumes of the fixture's attempts, keyed by attempt; `None` is a refused cut.
# The numbers come from this table and not from `result.json`, so the page's volume and the judge's
# `symdiff` row are two readings of one measurement rather than one reading of itself.
FIXTURE_DIFFS = {"20261201-abcdef1-1": (30.0, 20.0, 80.0, [0.0, 0.0, 0.0, 100.0, 60.0, 10.0]),
                 "20261201-abcdef1-4": (15.0, 45.0, 55.0, [0.0, 0.0, 0.0, 100.0, 60.0, 12.0]),
                 "20261201-abcdef1-5": None}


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

    stub_camera = {"target": [0.0, 0.0, 10.0], "radius": 120.0, "theta": PREVIEW_ORBIT["theta"],
                   "phi": PREVIEW_ORBIT["phi"], "field_of_view": FIELD_OF_VIEW}

    def stub_diff(self, reference_relative, model_relative, folder, verify):
        """The OCCT instrument, stood in for: the record and the files of the fixture's attempt.

        INVARIANT: the volumes come from `FIXTURE_DIFFS`, not from the run's `result.json`, so the
        build's agreement check compares two files rather than a file with itself. TEST: the refusal
        branch is what puts `отличия не построены` on a page without a body to draw.
        """
        key = os.path.basename(folder)
        target = os.path.join(self.out_dir, folder)
        volumes = FIXTURE_DIFFS.get(key)
        if volumes is None:
            record = {"refused": "boolean_failed", "detail": "the stub cut did not build",
                      "reference_volume": 100.0, "camera": stub_camera}
        else:
            extra, missing, shared, box = volumes
            record = {"align": verify.get("align") or "none", "camera": stub_camera,
                      "reference_volume": 100.0, "symdiff": extra + missing,
                      "judge_symdiff": extra + missing,
                      "shared": {"volume": shared, "empty": shared == 0.0, "bbox": box,
                                 "glb": None if shared == 0.0 else "shared.glb",
                                 "png": None if shared == 0.0 else "shared.png"},
                      "extra": {"volume": extra, "empty": extra == 0.0, "bbox": box,
                                "glb": None if extra == 0.0 else "extra.glb",
                                "png": None if extra == 0.0 else "extra.png"},
                      "missing": {"volume": missing, "empty": missing == 0.0, "bbox": box,
                                  "glb": None if missing == 0.0 else "missing.glb",
                                  "png": None if missing == 0.0 else "missing.png"}}
            for name in ("shared", "extra", "missing"):
                for kind in ("glb", "png"):
                    if record[name][kind]:
                        write_text(os.path.join(target, record[name][kind]), kind)
            record["scenes"] = {}
            for name in ("all", "extra", "missing"):
                record["scenes"][name] = "diff-%s.glb" % name
                write_text(os.path.join(target, record["scenes"][name]), "glb")
        write_text(os.path.join(target, "diff.json"),
                   json.dumps(record, ensure_ascii=False, indent=2))
        return record

    def stub_compare(self, reference_relative, model_steps, folder, verify):
        """The one scene of the compared parts, stood in for: a GLB and the record of its bodies.

        INVARIANT: the record names one file for all bodies, which is what makes the compared parts
        share a scale; the stub keeps that shape so the page is built around it.
        """
        record = {"glb": "compare.glb", "align": verify.get("align") or "none",
                  "models": list(model_steps),
                  "bodies": [{"model": step, "width": 100.0, "volume": 100.0, "colour": "#8c949e"}
                             for step in model_steps]}
        write_text(os.path.join(self.out_dir, folder, "compare.glb"), "glb")
        write_text(os.path.join(self.out_dir, folder, "compare.json"),
                   json.dumps(record, ensure_ascii=False, indent=2))
        return record

    def build(target=None):
        return generate(target or os.path.join(root, "site"), tasks_dir, results_dir,
                        base=os.path.join(root, "base"), occt=None, verbose=False,
                        previewer=stub_previewer)

    def refused(call, wanted):
        try:
            call()
        except SystemExit as exc:
            return wanted in str(exc)
        return False

    def read(name):
        return read_text(os.path.join(out, name))

    # TEST: the GLB and the difference tools need OCCT, so the self-test stands in for them the way
    # it does for the previews.
    real_glb, real_diff = Artifacts.glb, Artifacts.diff
    real_compare = Artifacts.compare
    Artifacts.glb = stub_glb
    Artifacts.diff = stub_diff
    Artifacts.compare = stub_compare
    try:
        fixture(root)
        tasks_dir = os.path.join(root, "tasks")
        results_dir = os.path.join(root, "results")
        out = os.path.join(root, "site")
        names = build()
        check(len(names) == 9, "pages written: %s" % ", ".join(names))
        landing = read("index.html")
        check("index.ru.html" in landing and "index.en.html" in landing,
              "the site root points at both language home pages")
        home, english_home = read("index.ru.html"), read("index.en.html")
        task, english = read("task-korpus-3d.ru.html"), read("task-korpus-3d.en.html")
        drawing, scored_page = read("task-korpus-2d.ru.html"), read("task-korpus-3d-to-2d.ru.html")
        check("KompasMCP - AI CAD Benchmark" in home, "the home page carries the site title")
        check("Корпус: модель" in home and "Корпус: чертёж" in home,
              "home lists the published tasks")
        check("Черновик" not in home and not os.path.isfile(os.path.join(out, "task-not-published.ru.html")),
              "a task without publish has neither a card nor a page")
        check("Чертёж → 3D" in home and "3D → Чертёж" in home and "Чертёж по образцу" in home,
              "every direction of a published task is named on the home page")
        # INVARIANT: the site is a showcase - the internal review of a run stays out of it
        # (a customer decision). History: docs/decisions/bench.md#site-design
        every = home + english_home + task + english + drawing + scored_page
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
        # The hero turns the best agent body that has a model, with its own number.
        check('<model-viewer class="viewer hero-viewer" src="files/korpus-3d/20261201-abcdef1-1/model.glb"'
              in home and "60%" in home, "the first screen turns the best agent model and names its match")
        check('id="models"' in home and 'id="model-fixture-flash"' in home,
              "the models table has a row per model")
        check(plural(TEXT["ru"], 1, "models") == "модель ИИ" and plural(TEXT["ru"], 3, "tasks") == "задачи"
              and plural(TEXT["ru"], 11, "runs") == "прогонов" and plural(TEXT["en"], 1, "runs") == "run",
              "counted nouns agree with their numbers")
        # The 3D task page: the model turns, the miss is said in words, the camera is shared.
        check("files/korpus-3d/20261201-abcdef1-1/model.glb" not in task or "<model-viewer" in task,
              "an agent model on the page is an interactive viewer")
        # INVARIANT: a single model is framed by the viewer (a share of its own box); a scene of
        # several bodies is ONE model, so the browser frames it once and its parts keep the scale.
        # MEASURED: an absolute distance is clamped per model, so two viewers cannot share one scale.
        orbits = re.findall(r'camera-orbit="([^"]+)"', task)
        check(orbits and all(value.endswith("140%") or re.fullmatch(r"\d+deg \d+deg", value)
                             for value in orbits),
              "every viewer asks either for the task's margin or for the framing of its one model")
        check('camera-orbit="35deg 62deg" camera-controls' in task.replace("\n", " "),
              "a difference scene takes the angles alone: its bodies are one model")
        check('data-tab="fixture-flash"' in task and 'id="run-' in task,
              "the results are tabs by model, each panel anchored by its run")
        check("Модель не выгрузила деталь." in task,
              "the shown attempt without an exported model says so")
        check("пройдено 1 из 4" in task, "the pass count comes from the four runs of the task")
        check("нет данных" in task, "an unmeasured metric is shown as no data, not as zero")
        check("Действий в КОМПАС" in task and "<dd>62</dd>" in task,
              "the shown attempt's call count reaches the page")
        check("Модели ИИ" in task and "What the models made" in english and "Korpus: model" in english,
              "the english page is translated and uses title_en")
        check("Построй корпус" in task, "the task text is on the page, folded")
        # The difference mode: exact bodies, their volumes, the legend, and an honest refusal.
        check("Отличия от эталона" in task and "лишний материал: 15 мм³, 15% объёма эталона" in task
              and "недостающий материал: 45 мм³, 45% объёма эталона" in task
              and "совпадающий с эталоном материал: 55 мм³, 55% объёма эталона" in task,
              "the difference block shows the volumes of the built difference bodies")
        check("files/korpus-3d/20261201-abcdef1-4/diff-all.glb" in task
              and "files/korpus-3d/20261201-abcdef1-4/diff-extra.glb" in task
              and "files/korpus-3d/20261201-abcdef1-4/extra.png" in task
              and "files/korpus-3d/20261201-abcdef1-4/shared.png" in task
              and os.path.isfile(os.path.join(out, "files", "korpus-3d", "20261201-abcdef1-4",
                                              "missing.glb")),
              "the difference is a scene of its own, a body GLB and a static picture")
        check('data-src-extra=' in task and 'data-src-missing=' in task and 'data-src-part=' in task
              and 'data-src-part="files/korpus-3d/20261201-abcdef1-4/shared.glb"' in task,
              "the layer switches name the scene each combination turns")
        check('<input type="checkbox" data-layer="missing" checked>' in task
              and 'class="sw base"' in task and 'class="sw extra"' in task
              and "совпадающий с эталоном материал" in task,
              "the legend names every layer in words and switches it")
        check('<span class="tick" aria-hidden="true"></span><i class="sw base"></i>' in task,
              "a layer without a switch keeps the checkbox column, so the rows line up")
        check('content:"\\203A"' in task,
              "the folded title of the difference mode ends in a chevron, not a stray glyph")
        check('<details class="diff-box">' in task and 'diff-box" open' not in task,
              "the difference mode is folded until the reader opens it")
        check("Отличия не построены: boolean_failed" in task,
              "a boolean that failed says the difference was not built, not a picture of one")
        check("Difference from the reference" in english and "<h2>Compare the models</h2>" in english,
              "the english page names both new modes")
        check("<h2>Сравнить модели</h2>" in task
              and "files/korpus-3d/compare/compare.glb" in task
              and len(re.findall(r'class="viewer compare-viewer"', task)) == 1,
              "the compared parts are ONE scene, so the browser cannot frame them one by one")
        check("data-reset" in task and "Сброс камеры" in task,
              "the compared scene can be returned to its first point of view")
        # A recorded `symdiff` that the built difference denies stops the build: the two numbers are
        # one measurement, and a changed result file must not reach a page.
        pro = os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "4", "result.json")
        original_pro = read_text(pro)
        mutated = json.loads(original_pro)
        for row in mutated["verify"]["rows"]:
            if row["id"] == "symdiff":
                row["model"] = 80.0
        write_text(pro, json.dumps(mutated, ensure_ascii=False, indent=2))
        check(refused(build, "disagree with the judge"),
              "a mutated symdiff in a result file stops the build")
        write_text(pro, original_pro)
        build()
        check("15 мм³, 15% объёма эталона" in read("task-korpus-3d.ru.html"),
              "the restored result file builds the page again")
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
        check("90.9%" in drawing and "Частично" in drawing,
              "the drawing score and the partial verdict reach the page")
        check("Снимок листа для этой попытки не сохранён." in drawing,
              "an attempt without a sheet picture says so")
        check("files/korpus-3d-to-2d/20261201-abcdef1-1/sheet.png" in scored_page,
              "the result panel shows the sheet the instrument exported from the drawing")
        check("Оценка по критериям" in scored_page and "26 / 30" in scored_page and "86%" in scored_page,
              "the score is shown by criterion, points out of weight")
        check("Геометрия проекций" in scored_page and "Компоновка и оформление" in scored_page,
              "every criterion is named on the page")
        check(pretty_percent(99.987) == "99.9%" and pretty_percent(60.0) == "60%"
              and pretty_percent(None) is None, "a percentage is cut down, never rounded up to 100")
        # A geometry miss is said in words, from the judge's own row.
        record = os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "2", "result.json")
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
        # A difference GLB the page names must be shipped: a page must not promise a body it lost.
        lost = os.path.join(out, "files", "korpus-3d", "20261201-abcdef1-4", "diff-all.glb")
        kept = read_text(lost)
        os.remove(lost)
        check(any("diff-all.glb" in item for item in broken_links(out, names)),
              "a difference GLB that the site lacks is a broken link and stops the build")
        write_text(lost, kept)
        # The mutation check: a changed file must change the page, and a number that no file holds
        # must not appear at all. This is what "no number in a template" means in practice.
        result = json.loads(read_text(record))
        result["calls"]["mcp_calls"] = 8123
        write_text(record, json.dumps(result, ensure_ascii=False, indent=2))
        build()
        task = read("task-korpus-3d.ru.html")
        check("<dd>8123</dd>" in task and "<dd>62</dd>" not in task,
              "the mutated call count reached the page and the old one is gone")
        check("999999" not in task, "a number no file holds is absent from the page")
        # A run whose record names no model is not on the site: nobody could say who made it.
        unnamed = json.loads(read_text(record))
        unnamed["agent"] = None
        write_text(os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "3", "result.json"),
                   json.dumps(unnamed, ensure_ascii=False, indent=2))
        build()
        check("unknown" not in read("index.ru.html") and "пройдено 1 из 4" in read("task-korpus-3d.ru.html"),
              "a run without a named model is left out of the counts and the tables")
        # Refusals: no renderer, and a published task that breaks the level rule.
        check(refused(lambda: generate(os.path.join(root, "no-preview"), tasks_dir, results_dir,
                                       base=os.path.join(root, "base"), occt=None, verbose=False),
                      "previews"),
              "a build without the renderer refuses instead of publishing without previews")
        task_path = os.path.join(tasks_dir, "korpus-3d", "task.json")
        original = read_text(task_path)
        broken = json.loads(original)
        broken["level"] = "basic"
        write_text(task_path, json.dumps(broken, ensure_ascii=False, indent=2))
        check(refused(lambda: generate(os.path.join(root, "no-level"), tasks_dir, results_dir,
                                       base=os.path.join(root, "base"), occt=None, verbose=False,
                                       previewer=stub_previewer),
                      "advanced or expert"),
              "a published task below advanced stops the build")
        pending = json.loads(original)
        pending["reference"] = {"kind": "pending", "why": "the reference is built later"}
        write_text(task_path, json.dumps(pending, ensure_ascii=False, indent=2))
        check(refused(lambda: generate(os.path.join(root, "pending"), tasks_dir, results_dir,
                                       base=os.path.join(root, "base"), occt=None, verbose=False,
                                       previewer=stub_previewer),
                      "pending"),
              "a published task with a pending reference stops the build")
        write_text(task_path, original)
    finally:
        Artifacts.glb = real_glb
        Artifacts.diff = real_diff
        Artifacts.compare = real_compare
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
