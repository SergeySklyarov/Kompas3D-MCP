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

WHAT A PAGE SHOWS. The home page explains the benchmark without CAD or MCP, names the two directions
and shows a real example (sheet, reference and the best measured agent result) or says that there are
no results. A task page shows the sheet, the reference and one card per model next to each other; the
card carries the model, the preview, volumetric IoU (`Геометрическое совпадение`) or the drawing score
(`Оценка чертежа`), the engineering verdict, time, calls, tokens and cost. Every other attempt is in
the table below, with the IoU of each run; the tool ceiling is separate.

WHY PREVIEWS EXIST. A browser without WebGL, and a reader who does not wait for a model, must still
see the shape. `scripts/bench-site-preview.py` renders the reference and every agent model with ONE
camera per task, taken from the reference's bounding box; the same numbers become the `camera-orbit`
attributes of every `<model-viewer>` of that task, so the interactive view starts where the pictures
start. A build without the OCCT environment refuses instead of publishing a page without previews.

LIMIT: no deviation map. The judge reports a two-sided Hausdorff distance and the symmetric-difference
volume over sampled surfaces, not a distance per point; the page says that instead of estimating one.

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
# The paragraph about the agent's FAIL links here: the source names the measurement and the limits.
# History: docs/decisions/bench.md#reference-run
WHY_AGENT_FAILS_SOURCE = REPO_URL + "/blob/main/docs/decisions/bench.md#reference-run"
VERDICTS = ("pass", "partial", "fail", "error", "timeout", "limit")
LANG_NAMES = {"ru": "Русский", "en": "English"}
_BENCH_MODULE = None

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
.scenarios{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:16px}
.scenario{border:1px solid #e5e5e5;border-radius:8px;padding:12px 14px}
.flow{font-size:17px;font-weight:600;margin-bottom:4px}
.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(250px,1fr));gap:16px}
.card{border:1px solid #e5e5e5;border-radius:8px;overflow:hidden}
.card img{display:block;width:100%;height:180px;object-fit:contain;background:#f2f4f7}
.card .body{padding:0 12px 12px}
.card .title{font-weight:600;margin:8px 0 2px}
.gallery{display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:16px}
.gallery figure{margin:0}
.gallery img{display:block;width:100%;height:220px;object-fit:contain;background:#f2f4f7;
  border:1px solid #eee;border-radius:6px}
.results{display:grid;grid-template-columns:repeat(auto-fit,minmax(260px,1fr));gap:16px}
.result{border:1px solid #e5e5e5;border-radius:8px;padding:10px 12px}
.result img{display:block;width:100%;height:180px;object-fit:contain;background:#f2f4f7;
  border-radius:6px}
.metric{font-size:20px;font-weight:600;margin:6px 0 2px}
.placeholder{height:180px;background:#f2f4f7;border-radius:6px;display:flex;align-items:center;
  justify-content:center;color:#888;font-size:13px;text-align:center;padding:8px}
footer{margin-top:40px;border-top:1px solid #e5e5e5;padding-top:12px;color:#666;font-size:12px}
"""

TEXT = {
    "ru": {
        "lang": "ru", "other_lang": "en",
        "site_title": "KompasMCP - AI CAD Benchmark",
        "tagline": "Что умеют современные ИИ-модели в механическом CAD?",
        "lead": "Открытый воспроизводимый benchmark: насколько современные ИИ-модели создают "
                "3D-детали и инженерные чертежи в КОМПАС-3D через KompasMCP. Результат сравнивается "
                "с эталоном автоматически, а не на глаз.",
        "audience": "Читать можно без знания CAD и MCP: ниже - что дают модели на вход, что должно "
                    "получиться и что получилось на самом деле. Проценты и технические подробности "
                    "идут после примеров.",
        "scenarios_title": "Два сценария",
        "scenario_d3d": "Чертёж → 3D",
        "scenario_d3d_note": "модель получает лист и строит по нему деталь",
        "scenario_3d2d": "3D → Чертёж",
        "scenario_3d2d_note": "модель получает деталь и делает по ней чертёж",
        "example": "Пример теста", "example_note": "лист, эталон и лучший измеренный результат агента",
        "example_best": "лучший измеренный результат агента",
        "no_results": "Результатов пока нет: опубликованных прогонов у задач ещё нет.",
        "catalog": "Тестовые детали", "catalog_note": "На сайте только сложные детали; простейшие "
                                                     "плиты остаются внутренней проверкой связки.",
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
        "direction": "направление", "level": "сложность", "task_version": "версия задачи",
        "levels": {"basic": "Basic", "intermediate": "Intermediate", "advanced": "Advanced",
                   "expert": "Expert"},
        "directions": {"drawing_to_3d": "Drawing → 3D",
                       "drawing_reproduction": "Drawing Reproduction",
                       "3d_to_drawing": "3D → Drawing"},
        "results_title": "Результаты LLM",
        "comparison": "Чертёж, эталон и результаты",
        "results_note": "Карточка на модель: зачётная попытка пары «модель + задание». Остальные "
                        "попытки - в таблице ниже, опорный прогон без агента показан отдельно и в "
                        "сравнение не входит.",
        "attempt": "попытка", "attempt_of": "из",
        "iou": "Геометрическое совпадение", "drawing_score": "Оценка чертежа",
        "iou_note": "Объёмное совпадение с эталоном в процентах. Инженерную проверку (PASS/FAIL) "
                    "оно не заменяет.",
        "drawing_score_note": "Доля выполненных пунктов проверки чертежа. Проценты IoU здесь не "
                              "применимы: у чертежа нет тела.",
        "engineering": "инженерная проверка", "cost": "стоимость",
        "no_data": "нет данных", "no_preview": "превью нет",
        "no_preview_2d": "превью нет: результат задачи - чертёж",
        "all_attempts": "Все попытки",
        "one_attempt": "одна попытка",
        "one_attempt_note": "Зачётная попытка пары «модель + задание» - одна; повтор разрешён только "
                            "после сбоя среды и остаётся в таблице со своей причиной.",
        "retries": "повторов из-за сбоя", "pair_cost": "итого по паре",
        "run_route": "маршрут", "run_mcp_version": "версия MCP", "run_reasoning": "рассуждения",
        "drawing": "Чертёж (растр листа)", "reference_3d": "Эталон",
        "reference_sheet": "Эталонный лист (у судьи и на сайте)",
        "reference_sheet_note": "агенту лист не виден: в задании только модель",
        "score_by_criteria": "Оценка по критериям",
        "criterion": "критерий", "weight": "вес", "points": "баллы",
        "criteria_names": {"projections": "геометрия проекций", "dimensions": "размеры",
                           "views_sections": "виды и разрезы",
                           "technical_demand": "технические требования и обозначения",
                           "layout": "компоновка, масштаб и оформление"},
        "pass_threshold": "порог pass",
        "critical_errors": "Критические ошибки",
        "critical_names": {"no_export": "чертёж не сохранён",
                           "no_model_view": "ни одного вида по модели задачи",
                           "foreign_model": "вид построен не по модели задачи"},
        "missing": "недостающие элементы", "wrong": "лишние или неверные элементы",
        "none_missing": "нет - на чертеже все числа перечня",
        "none_wrong": "нет",
        "direction_notes": {
            "3d_to_drawing": "Агент получает одну модель детали: эталонного листа в задании нет, "
                             "поэтому числа размеров снимаются с модели, а чертёж судится по "
                             "критериям «Оценки чертежа». Лист рядом - для судьи и посетителя."},
        "input_images": "Фрагменты листа",
        "preview_note": "Превью снято той же камерой, что и остальные модели задачи: общий масштаб "
                        "и ракурс.",
        "open_task": "Открыть задачу", "download": "скачать",
        "viewer_note": "Интерактивный просмотр показывает форму, а не размер: каждый просмотрщик "
                       "кадрирует свою модель сам. Общий масштаб и ракурс задают статические "
                       "превью выше - по ним и сравнивайте размеры.",
        "methodology_note": "Задание с подсказками: проверяется MCP, а не ум модели. Все данные для "
                            "построения даны в задании; инструменты модель выбирает сама по их "
                            "описаниям.",
        "mcp_work": "Работа MCP: находки по инструментам",
        "mcp_work_note": "Главный показатель прогона. Каждая строка - инструмент: сколько раз его "
                         "вызвали, сколько отказов и с какими кодами, сколько раз повторяли подряд, "
                         "были ли предупреждения, ответил ли он «успехом» там, где судья потом "
                         "нашёл ошибку, и что о нём написала сама модель.",
        "tool": "инструмент", "refusals": "отказы", "schema_refusals": "отказы схемы",
        "repeats": "повторы подряд", "warnings": "предупреждения", "review_lines": "строки отзыва",
        "false_success": "успех при провале судьи", "classes": "классы находок",
        "class_names": {"tool_defect": "дефект инструмента",
                        "description_defect": "дефект описания",
                        "capability_gap": "нехватка возможности",
                        "environment_failure": "сбой среды"},
        "class_note": "Класс - предложение прибора; окончательный класс ставит разбор прогона.",
        "findings_total": "находок в таблице",
        "review_title": "Отзыв модели о работе инструментов",
        "review_note": "Модель пишет его сама в конце прогона: где инструмент вёл себя не так, как "
                       "она ожидала.",
        "review_expected": "ожидала", "review_got": "получила",
        "review_empty": "Замечаний нет: модель не назвала расхождений в работе инструментов.",
        "review_missing": "Отзыв не записан",
        "review_missing_note": "Прогон сделал до того, как задание стало требовать отзыв, или модель "
                               "его не написала - это находка прогона, а не повод его не считать.",
        "judge_result": "Результат судьи: подтверждение",
        "judge_result_note": "Судья доказывает, что «успех» инструментов дал верную геометрию. Он "
                             "стоит рядом с находками как подтверждение, а не как главный показатель.",
        "no_findings_table": "Прогон сделан до появления таблицы находок: в его записи нет разбора по "
                             "инструментам.",
        "task_version_note": "Версия задания записана прогоном. У прежних прогонов поля нет - они "
                             "сделаны на версии 1, и до неё текст задания не менялся.",
        "runs_findings": "находки прогонов",
        "findings_by_tool": "Находки по инструментам",
        "home_mcp_note": "Что показали инструменты MCP на опубликованных прогонах: находки по "
                         "инструментам и классам. Результат судьи и рейтинг моделей - ниже и вторичны.",
    },
    "en": {
        "lang": "en", "other_lang": "ru",
        "site_title": "KompasMCP - AI CAD Benchmark",
        "tagline": "What can today's AI models do in mechanical CAD?",
        "lead": "An open, reproducible benchmark of how well current AI models build 3D parts and "
                "engineering drawings in KOMPAS-3D through KompasMCP. Results are compared with the "
                "reference automatically, not by eye.",
        "audience": "No CAD or MCP knowledge is needed: what the model is given, what it should have "
                    "produced and what it did produce come first. Percentages and technical details "
                    "come after the examples.",
        "scenarios_title": "Two scenarios",
        "scenario_d3d": "Drawing → 3D",
        "scenario_d3d_note": "the model is given a sheet and builds the part from it",
        "scenario_3d2d": "3D → Drawing",
        "scenario_3d2d_note": "the model is given a part and produces the drawing",
        "example": "Test example", "example_note": "sheet, reference and the best measured agent result",
        "example_best": "best measured agent result",
        "no_results": "No results yet: the published tasks have no runs.",
        "catalog": "Test parts", "catalog_note": "Only complex parts are published; the simplest "
                                                 "plates stay an internal check of the toolchain.",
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
        "direction": "direction", "level": "level", "task_version": "task version",
        "levels": {"basic": "Basic", "intermediate": "Intermediate", "advanced": "Advanced",
                   "expert": "Expert"},
        "directions": {"drawing_to_3d": "Drawing → 3D",
                       "drawing_reproduction": "Drawing Reproduction",
                       "3d_to_drawing": "3D → Drawing"},
        "results_title": "LLM results",
        "comparison": "Sheet, reference and results",
        "results_note": "One card per model: the scored attempt of the model + task pair. The other "
                        "attempts are in the table below, and the reference run without an agent is "
                        "shown separately and is not part of the comparison.",
        "attempt": "attempt", "attempt_of": "of",
        "iou": "Geometric match", "drawing_score": "Drawing score",
        "iou_note": "Volumetric match with the reference, in percent. It does not replace the "
                    "engineering verdict (PASS/FAIL).",
        "drawing_score_note": "The share of passed drawing checks. IoU does not apply here: a "
                              "drawing has no body.",
        "engineering": "engineering check", "cost": "cost",
        "no_data": "no data", "no_preview": "no preview",
        "no_preview_2d": "no preview: the result of this task is a drawing",
        "all_attempts": "All attempts",
        "one_attempt": "one attempt",
        "one_attempt_note": "A model + task pair has ONE scored attempt; a retry is allowed only "
                            "after an environment failure and stays in the table with its reason.",
        "retries": "retries after a failure", "pair_cost": "pair total",
        "run_route": "route", "run_mcp_version": "MCP version", "run_reasoning": "reasoning",
        "drawing": "Drawing (sheet raster)", "reference_3d": "Reference",
        "reference_sheet": "Reference sheet (judge and site only)",
        "reference_sheet_note": "the agent never sees this sheet: the task gives the model alone",
        "score_by_criteria": "Score by criterion",
        "criterion": "criterion", "weight": "weight", "points": "points",
        "criteria_names": {"projections": "geometry of the projections",
                           "dimensions": "dimensions",
                           "views_sections": "views and sections",
                           "technical_demand": "technical requirements and designations",
                           "layout": "layout, scale and sheet"},
        "pass_threshold": "pass threshold",
        "critical_errors": "Critical errors",
        "critical_names": {"no_export": "no drawing saved",
                           "no_model_view": "no view of the task model",
                           "foreign_model": "a view built from another model"},
        "missing": "missing elements", "wrong": "extra or wrong elements",
        "none_missing": "none - every number of the list is on the drawing",
        "none_wrong": "none",
        "direction_notes": {
            "3d_to_drawing": "The agent gets one part model: the task carries no reference sheet, so "
                             "the dimension numbers are taken from the model and the drawing is "
                             "judged by the criteria of the drawing score. The sheet beside it is "
                             "for the judge and the visitor."},
        "input_images": "Sheet fragments",
        "preview_note": "The preview is taken with the same camera as every other model of the task: "
                        "one scale, one point of view.",
        "open_task": "Open the task", "download": "download",
        "viewer_note": "The interactive view shows form, not size: each viewer frames its own model. "
                       "The common scale and point of view are the static previews above - compare "
                       "sizes there.",
        "methodology_note": "The task comes with hints on purpose: what is tested is MCP, not the "
                            "model's wits. Every number needed to build is given in the task; the model "
                            "picks the tools itself from their descriptions.",
        "mcp_work": "MCP work: findings by tool",
        "mcp_work_note": "The main indicator of a run. One row per tool: how often it was called, its "
                         "refusals and their codes, how often it was called again back to back, whether "
                         "it warned, whether it answered success where the judge then found an error, "
                         "and what the model itself wrote about it.",
        "tool": "tool", "refusals": "refusals", "schema_refusals": "schema refusals",
        "repeats": "repeats back to back", "warnings": "warnings", "review_lines": "review lines",
        "false_success": "success where the judge failed", "classes": "finding classes",
        "class_names": {"tool_defect": "tool defect",
                        "description_defect": "description defect",
                        "capability_gap": "capability gap",
                        "environment_failure": "environment failure"},
        "class_note": "The class is the instrument's suggestion; the run analysis gives the final one.",
        "findings_total": "findings in the table",
        "review_title": "The model's review of the tools",
        "review_note": "The model writes it at the end of the run: where a tool behaved unlike it "
                       "expected.",
        "review_expected": "expected", "review_got": "got",
        "review_empty": "No remarks: the model named no mismatch in the tools.",
        "review_missing": "Review not recorded",
        "review_missing_note": "The run was made before the task asked for a review, or the model "
                               "wrote none - that is a finding of the run, not a reason to drop it.",
        "judge_result": "Judge result: the confirmation",
        "judge_result_note": "The judge proves that the tools' success did produce the right geometry. "
                             "It stands next to the findings as confirmation, not as the main "
                             "indicator.",
        "no_findings_table": "This run was made before the findings table existed: its record has no "
                             "per-tool analysis.",
        "task_version_note": "The task version is recorded by the run. Earlier runs have no such field "
                             "- they were made on version 1, and the task text never changed before it.",
        "runs_findings": "findings of the runs",
        "findings_by_tool": "Findings by tool",
        "home_mcp_note": "What the MCP tools did on the published runs: findings by tool and class. "
                         "The judge's result and the model ranking come below and are secondary.",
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


def orbit_attributes(text, camera):
    """The camera attributes of every `<model-viewer>` of one task: the same numbers, one raкурс.

    INVARIANT: the three viewers of a task start at the same point of view, so two models are
    compared from one direction. LIMIT: the distance and the target are model-viewer's own - it
    frames each model by its own bounding box and does not accept a prescriptive radius in the units
    of the file, so the common SCALE is the job of the previews, not of the interactive view.
    History: docs/decisions/bench.md#site
    """
    if not camera:
        return 'camera-controls touch-action="pan-y"'
    return ('camera-orbit="%sdeg %sdeg" camera-controls touch-action="pan-y"'
            % (fmt_number(camera["theta"]), fmt_number(camera["phi"])))


def iou_text(text, verify):
    """`Геометрическое совпадение` for one run: a percentage, or `N/A` with the code of the reason."""
    value = bench_module().iou(verify)
    if value["percent"] is None:
        return "N/A %s" % value["reason"]
    return percent_text(value["percent"])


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


def cost_text(run):
    """The run's cost when a tariff was published with it, `нет данных` otherwise - never a zero."""
    cost = run.get("cost")
    if isinstance(cost, dict):
        value = cost.get("usd")
        if isinstance(value, (int, float)):
            return "%.2f USD" % value
    return None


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


def run_percent(task, run):
    """The task's published metric for one run - IoU for a body, the drawing score for a sheet."""
    if (task.get("verify") or {}).get("kind") == "geom":
        return bench_module().iou(run.get("verify"))["percent"]
    score = (run.get("verify") or {}).get("score")
    return 100.0 * score if isinstance(score, (int, float)) else None


def best_run(task, runs):
    """The best measured agent result of a task, or None when nothing was measured."""
    measured = [(run_percent(task, run), run) for run in runs]
    measured = [(value, run) for value, run in measured if isinstance(value, float)]
    return max(measured, key=lambda pair: pair[0])[1] if measured else None


def sheet_input(entry):
    """The sheet raster of a task: the first input picture the task publishes."""
    for item in entry["inputs"]:
        if item["name"].lower().endswith(".png"):
            return item
    return None


def sheet_figure(text, entry):
    """The sheet the page shows first: the agent's input, or the judge's reference sheet.

    INVARIANT: in the 3D -> drawing direction the agent never sees a sheet, so the raster on the page
    is the judge's reference and is captioned as such - a visitor must not read it as the input.
    History: docs/decisions/bench.md#drawing-score-v1
    """
    if entry.get("reference_sheet"):
        item = entry["reference_sheet"]
        return preview_figure(text, item["path"], text["reference_sheet"], item["path"])
    sheet = sheet_input(entry)
    return preview_figure(text, sheet["path"] if sheet else None, text["drawing"],
                          sheet["path"] if sheet else None)


def sheet_preview_figure(text, mine, caption):
    """One drawing result: the sheet picture exported by the instrument, linking to its full size."""
    path = (mine or {}).get("sheet")
    if not path:
        return '<div class="placeholder">%s</div>' % esc(text["no_preview_2d"])
    return ('<a href="%s"><img class="sheet" src="%s" alt="%s" loading="lazy"></a>'
            % (esc(path), esc(path), esc(caption)))


def preview_figure(text, relative, caption, link=None):
    """One figure of a picture: the raster is lazy, and a figure may link to the full file."""
    if not relative:
        return ('<figure><div class="placeholder">%s</div><figcaption>%s</figcaption></figure>'
                % (esc(text["no_preview"]), esc(caption)))
    image = '<img src="%s" alt="%s" loading="lazy">' % (esc(relative), esc(caption))
    if link:
        image = '<a href="%s">%s</a>' % (esc(link), image)
    return '<figure>%s<figcaption>%s</figcaption></figure>' % (image, esc(caption))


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


def run_task_version(run):
    """The task version a run was made on: recorded by the run, else 1 (the field came with v2).

    INVARIANT: a page never shows the CURRENT version of a task as the version of an old run: a run of
    another task text is not comparable with a new one.
    History: docs/decisions/bench.md#tasks
    """
    value = run.get("task_version")
    return value if isinstance(value, int) else 1


def findings_of(run_dir, run):
    """The run's per-tool table and its review: from `audit.json`, falling back to the result's copy."""
    report = None
    path = os.path.join(run_dir, "audit.json")
    if os.path.isfile(path):
        try:
            report = json.loads(read_text(path))
        except ValueError:
            report = None
    tools = report.get("tools") if isinstance(report, dict) else None
    classes = report.get("classes") if isinstance(report, dict) else None
    review = report.get("review") if isinstance(report, dict) else None
    if not isinstance(review, dict):
        review = run.get("mcp_review")
    if not isinstance(review, dict):
        review = {"file": "", "read": False, "error": "no_file", "findings": []}
    return {"tools": tools or [], "classes": classes or {}, "review": review}


def class_list(text, item):
    """The suggested classes of one tool's findings, worded for the page."""
    names = [text["class_names"].get(name, name) for name in (item.get("classes") or {})]
    return ", ".join(names) if names else "-"


def findings_table(text, data):
    """One row per tool: calls, refusals, schema refusals, repeats, warnings, review lines, class."""
    tools = data.get("tools") or []
    if not tools:
        return '<p class="meta">%s</p>' % esc(text["no_findings_table"])
    head = ('<tr><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th>'
            '<th>%s</th><th>%s</th><th>%s</th></tr>'
            % (esc(text["tool"]), esc(text["calls"]), esc(text["refusals"]),
               esc(text["schema_refusals"]), esc(text["repeats"]), esc(text["warnings"]),
               esc(text["false_success"]), esc(text["review_lines"]), esc(text["classes"])))
    body = []
    for item in tools:
        refused = ", ".join("%s %d" % (code, count)
                            for code, count in (item.get("refused") or {}).items())
        body.append('<tr><td class="mono">%s</td><td class="num">%s</td><td>%s</td>'
                    '<td class="num">%s</td><td class="num">%s</td><td class="num">%s</td>'
                    '<td class="num">%s</td><td class="num">%s</td><td>%s</td></tr>'
                    % (esc(item.get("tool")), esc(item.get("calls")), esc(refused or "-"),
                       esc(item.get("schema_refusals")), esc(item.get("repeats")),
                       esc(item.get("warnings")), esc(item.get("false_success")),
                       esc(item.get("review")), esc(class_list(text, item))))
    return ('<table><thead>%s</thead><tbody>%s</tbody></table>'
            % (head, "\n".join(body)))


def review_block(text, review):
    """The model's own lines about the tools, or the named reason there are none."""
    if not (review or {}).get("read"):
        return ('<h3>%s</h3><p class="meta">%s (%s). %s</p>'
                % (esc(text["review_title"]), esc(text["review_missing"]),
                   esc((review or {}).get("error") or "?"), esc(text["review_missing_note"])))
    findings = review.get("findings") or []
    if not findings:
        return ('<h3>%s</h3><p class="meta">%s</p>'
                % (esc(text["review_title"]), esc(text["review_empty"])))
    body = []
    for item in findings:
        body.append('<tr><td class="mono">%s</td><td>%s</td><td>%s</td></tr>'
                    % (esc(item.get("tool") or "?"), esc(item.get("expected")),
                       esc(item.get("got"))))
    return ('<h3>%s</h3><p class="meta">%s</p><table><thead><tr><th>%s</th><th>%s</th>'
            '<th>%s</th></tr></thead><tbody>%s</tbody></table>'
            % (esc(text["review_title"]), esc(text["review_note"]), esc(text["tool"]),
               esc(text["review_expected"]), esc(text["review_got"]), "\n".join(body)))


def mcp_work_block(text, run_dir, run):
    """The main indicator of a run: the per-tool table, the model's review, the class rule."""
    data = findings_of(run_dir, run)
    counted = ""
    if data["tools"]:
        total = sum(len(item.get("findings") or []) for item in data["tools"])
        counted = '<p class="meta">%s: %d</p>' % (esc(text["findings_total"]), total)
    return ('<h2>%s</h2><p class="meta">%s</p>%s<p class="meta">%s</p>%s%s'
            % (esc(text["mcp_work"]), esc(text["mcp_work_note"]), counted, esc(text["class_note"]),
               findings_table(text, data), review_block(text, data["review"])))


def home_findings(text, tasks, runs_by_task):
    """The published runs' findings summed by tool and class: the main indicator of the home page."""
    tools = {}
    for task in tasks:
        for run in runs_by_task[task["id"]]:
            for item in findings_of(run["_dir"], run)["tools"]:
                name = str(item.get("tool") or "?")
                row = tools.setdefault(name, {"tool": name, "findings": 0, "classes": {}})
                row["findings"] += len(item.get("findings") or [])
                for key, count in (item.get("classes") or {}).items():
                    row["classes"][key] = row["classes"].get(key, 0) + count
    ordered = sorted(tools.values(), key=lambda row: (-row["findings"], row["tool"]))
    head = ('<tr><th>%s</th><th>%s</th><th>%s</th></tr>'
            % (esc(text["tool"]), esc(text["findings_total"]), esc(text["classes"])))
    body = ['<tr><td class="mono">%s</td><td class="num">%s</td><td>%s</td></tr>'
            % (esc(row["tool"]), esc(row["findings"]), esc(class_list(text, row)))
            for row in ordered]
    total = sum(row["findings"] for row in ordered)
    return ('<h2>%s</h2><p class="meta">%s</p><p class="meta">%s: %d</p>'
            '<table><thead>%s</thead><tbody>%s</tbody></table><p class="meta">%s</p>'
            % (esc(text["findings_by_tool"]), esc(text["home_mcp_note"]),
               esc(text["findings_total"]), total, head, "\n".join(body),
               esc(text["class_note"])))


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


def original_reference(task, compared, tasks_dir=TASKS):
    """The declared reference file when the verdict was given against a re-export of it.

    MEASURED: the korpus reference declares INCH over inch numbers, so `bench-run.py` judges against
    a millimetre re-export; publishing only that copy would hide the task's source material. The
    units are stated by the task's own note, because only the task knows what its file declares.
    """
    declared = task["reference"]
    if declared.get("kind") != "step" or not declared.get("path"):
        return None
    source = os.path.abspath(os.path.join(tasks_dir, task["id"], declared["path"]))
    if not os.path.isfile(source) or not compared or not os.path.isfile(compared):
        return None
    if os.path.samefile(source, compared):
        return None
    return source


def collect(task, runs, artifacts, base, reference_run=None, tasks_dir=TASKS):
    """Copy the published files of one task, build its GLB and render its previews."""
    entry = {"inputs": [], "reference": None, "runs": {}, "reference_run": None,
             "reference_result": None, "camera": None, "reference_sheet": None}
    for item in task.get("inputs") or []:
        source = os.path.abspath(os.path.join(tasks_dir, task["id"], item))
        if not os.path.isfile(source):
            continue
        name = os.path.basename(source)
        relative = artifacts.copy(source, os.path.join("files", task["id"], name))
        entry["inputs"].append({"path": relative, "name": name})
    # INVARIANT: the reference sheet of a self-made drawing is a published file of its own - it is not
    # among the agent's inputs and never becomes one. History: bench.md#drawing-score-v1
    declared_sheet = task.get("reference_sheet")
    if declared_sheet:
        source = os.path.abspath(os.path.join(tasks_dir, task["id"], declared_sheet))
        if os.path.isfile(source):
            relative = artifacts.copy(source, os.path.join(
                "files", task["id"], "reference-sheet" + os.path.splitext(source)[1].lower()))
            entry["reference_sheet"] = {"path": relative, "name": os.path.basename(source)}
    source = reference_step(task, base, artifacts.occt, tasks_dir)
    if source and os.path.isfile(source):
        relative = artifacts.copy(source, os.path.join("files", task["id"], "reference.step"))
        entry["reference"] = {"step": relative,
                              "glb": artifacts.glb(relative, "reference.glb"),
                              "note": task["reference"].get("original_note"),
                              "note_en": task["reference"].get("original_note_en")}
        original = original_reference(task, source, tasks_dir)
        if original:
            entry["reference"]["original"] = artifacts.copy(
                original, os.path.join("files", task["id"], "reference-original.step"))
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
    entry["reference_run"] = collect_reference(task, reference_run, artifacts)
    entry["reference_result"] = reference_run
    entry["camera"] = render_previews(task, entry, artifacts)
    return entry


def render_previews(task, entry, artifacts):
    """One preview pass per task: the reference, every agent model and the reference run.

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
    scripted = entry.get("reference_run") or {}
    if scripted.get("step"):
        scripted["preview"] = "preview/%s-reference-run.png" % task["id"]
        items.append({"step": scripted["step"], "png": scripted["preview"]})
    if not entry.get("reference"):
        return None
    return artifacts.previews(task["id"], entry["reference"]["step"], items)


def collect_reference(task, run, artifacts):
    """Copy the reference run's export and build its GLB, next to the agent's models.

    A reference run has no `.cdw` output; only its STEP is published, under its own `reference/`
    directory so a name cannot collide with an agent run of the same day. A task without a reference
    run returns None, and every reader of `entry["reference_run"]` then knows there is none.
    """
    if not run:
        return None
    entry = {"files": [], "glb": None, "step": None, "preview": None}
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


def metric_of(task, run):
    """The task's published metric of one run: its label and its value, or `None` when unmeasured."""
    if (task.get("verify") or {}).get("kind") == "geom":
        value = bench_module().iou(run.get("verify"))
        return "iou", (percent_text(value["percent"]) if value["percent"] is not None
                       else "N/A %s" % value["reason"])
    return "drawing_score", drawing_score_text(run.get("verify"))


def scenarios(text):
    """The two directions of the benchmark as two cards, each naming what the model gets and gives."""
    cells = []
    for label, note in (("scenario_d3d", "scenario_d3d_note"),
                        ("scenario_3d2d", "scenario_3d2d_note")):
        cells.append('<div class="scenario"><div class="flow">%s</div><div class="meta">%s</div></div>'
                     % (esc(text[label]), esc(text[note])))
    return '<div class="scenarios">%s</div>' % "".join(cells)


def example_section(text, tasks, runs_by_task, entries):
    """The first screen's real example: the sheet, the reference and the best measured result.

    INVARIANT: a real number from a result file or the explicit "no results" line; the example is
    never a placeholder percentage, and a task without a measured run does not furnish it.
    """
    for task in tasks:
        runs = runs_by_task[task["id"]]
        best = best_run(task, runs)
        if best is None:
            continue
        entry = entries[task["id"]]
        sheet = sheet_input(entry)
        mine = entry["runs"].get(best["_key"]) or {}
        label, value = metric_of(task, best)
        cells = [preview_figure(text, sheet["path"] if sheet else None, text["drawing"],
                                sheet["path"] if sheet else None),
                 preview_figure(text, (entry.get("reference") or {}).get("preview"),
                                text["reference_3d"]),
                 preview_figure(text, mine.get("preview"), text["example_best"])]
        return ('<h2>%s: %s</h2><p class="meta">%s · %s</p><div class="gallery">%s</div>'
                '<p class="meta">%s: <strong>%s</strong> %s · <a href="task-%s.%s.html">%s</a></p>'
                % (esc(text["example"]), esc(task_title(task, text["lang"])), esc(text["example_note"]),
                   esc(text["preview_note"]), "".join(cells), esc(text[label]), esc(value or "-"),
                   badge(best.get("verdict")), esc(task["id"]), esc(text["lang"]),
                   esc(text["open_task"])))
    return '<h2>%s</h2><p class="lead">%s</p>' % (esc(text["example"]), esc(text["no_results"]))


def task_card(text, task, runs, entry):
    """One catalogue card: the task's own preview, its level, its direction group, its numbers."""
    preview = (entry.get("reference") or {}).get("preview")
    if preview:
        image = '<img src="%s" alt="%s" loading="lazy">' % (esc(preview),
                                                            esc(task_title(task, text["lang"])))
    else:
        image = '<div class="placeholder">%s</div>' % esc(text["no_preview"])
    counts = verdict_counts(runs)
    reference = entry.get("reference_result")
    facts = ["%s %s" % (esc(text["level"]), esc(text["levels"].get(task.get("level"), "-"))),
             "%s %d" % (esc(text["runs"]), len(runs)),
             "%s %d / %d (%.2f)" % (esc(text["pass_share"]), counts["pass"], len(runs),
                                    pass_share(runs))]
    if reference:
        facts.append("%s: %s" % (esc(text["without_agent"]), badge(reference.get("verdict"))))
    return ('<div class="card">%s<div class="body"><div class="title">'
            '<a href="task-%s.%s.html">%s</a></div><div class="meta">%s</div></div></div>'
            % (image, esc(task["id"]), esc(text["lang"]), esc(task_title(task, text["lang"])),
               " · ".join(facts)))


def catalog(text, tasks, runs_by_task, entries):
    """The published tasks as cards, one group per direction, `Drawing Reproduction` separate.

    INVARIANT: a direction that publishes a note carries it under its own heading, so the direction of
    a self-made drawing is named as its own section and not read as a reproduction of a sheet.
    History: docs/decisions/bench.md#drawing-score-v1
    """
    groups = []
    for direction in bench_module().DIRECTIONS:
        group = [task for task in tasks if task.get("direction") == direction]
        if not group:
            continue
        cards = "".join(task_card(text, task, runs_by_task[task["id"]], entries[task["id"]])
                        for task in group)
        note = (text.get("direction_notes") or {}).get(direction)
        groups.append('<h3>%s</h3>%s<div class="cards">%s</div>'
                      % (esc(text["directions"][direction]),
                         '<p class="meta">%s</p>' % esc(note) if note else "", cards))
    return "".join(groups)


def result_card(text, task, run, entry, pair):
    """One model's card: preview, the published metric, the verdict, the run's and the pair's facts."""
    provider, model = model_key(run)
    mine = entry["runs"].get(run["_key"]) or {}
    label, value = metric_of(task, run)
    parts = []
    if isinstance(run.get("elapsed_s"), (int, float)):
        parts.append("%s %s" % (esc(text["seconds"]), esc(fmt_number(run["elapsed_s"]))))
    calls = (run.get("calls") or {}).get("mcp_calls")
    if isinstance(calls, int):
        parts.append("%s %s" % (esc(text["calls"]), esc(calls)))
    tokens = (run.get("tokens") or {}).get("total")
    if isinstance(tokens, int):
        parts.append("%s %s" % (esc(text["tokens"]), esc(tokens)))
    parts.append("%s %s" % (esc(text["cost"]), esc(cost_text(run) or text["no_data"])))
    if pair["attempts"] <= 1:
        attempt = ('<div class="meta" title="%s">%s</div>'
                   % (esc(text["one_attempt_note"]), esc(text["one_attempt"])))
    else:
        attempt = ('<div class="meta">%s %s %s %s</div>'
                   % (esc(text["attempt"]), esc(run["_repeat"]), esc(text["attempt_of"]),
                      esc(pair["attempts"])))
    if pair["retries"]:
        attempt += '<div class="meta">%s %s</div>' % (esc(text["retries"]), esc(pair["retries"]))
    if isinstance(pair["usd"], float) and pair["usd"] > 0:
        attempt += '<div class="meta">%s %.2f USD</div>' % (esc(text["pair_cost"]), pair["usd"])
    picture = sheet_preview_figure(text, mine, model) if mine.get("sheet") else (
        '<img src="%s" alt="%s" loading="lazy">' % (esc(mine["preview"]), esc(model))
        if mine.get("preview") else '<div class="placeholder">%s</div>'
        % esc(text["no_preview_2d"] if (task.get("verify") or {}).get("kind") in
               ("drawing", "drawing_score") else text["no_preview"]))
    return ('<div class="result"><div class="meta">%s/%s</div>%s'
            '<div class="metric">%s</div><div class="meta">%s</div>'
            '<div class="meta">%s: %s</div><div class="meta">%s</div>%s'
            '<div class="meta"><a href="#run-%s">%s</a></div></div>'
            % (esc(provider), esc(model), picture, esc(value or text["no_data"]),
               esc("%s - %s" % (text[label], text["iou_note"] if label == "iou"
                               else text["drawing_score_note"])),
               esc(text["engineering"]), badge(run.get("verdict")),
               " · ".join(parts), attempt, esc(run["_key"]), esc(text["all_attempts"])))


def result_cards(text, task, runs, entry):
    """One card per model + task pair, the pair's official attempt shown, all attempts kept below."""
    if not runs:
        return '<p class="meta">%s</p>' % esc(text["no_runs"])
    groups = {}
    for run in runs:
        groups.setdefault(model_key(run), []).append(run)
    cards = []
    for key in sorted(groups):
        chosen, _attempts = attempt_for(groups[key])
        cards.append(result_card(text, task, chosen, entry, pair_facts(groups[key])))
    return '<div class="results">%s</div>' % "".join(cards)


def home_page(text, tasks, runs_by_task, entries, reference_runs, built, version):
    body = page_meta(text, built, version)
    body += '<p class="lead"><strong>%s</strong></p>' % esc(text["tagline"])
    body += '<p class="lead">%s</p>' % esc(text["lead"])
    body += '<p class="meta">%s</p>' % esc(text["methodology_note"])
    body += '<p class="meta">%s</p>' % esc(text["audience"])
    body += '<h2>%s</h2>%s' % (esc(text["scenarios_title"]), scenarios(text))
    body += home_findings(text, tasks, runs_by_task)
    body += example_section(text, tasks, runs_by_task, entries)
    body += '<h2>%s</h2><p class="meta">%s</p>%s' % (
        esc(text["catalog"]), esc(text["catalog_note"]),
        catalog(text, tasks, runs_by_task, entries))
    return page(text, text["site_title"], body, "index")


def criteria_block(text, verify):
    """The drawing score by criterion: weight, points, PASS/FAIL, and what is missing or wrong.

    INVARIANT: a criterion shows its own weight and its own points, so a reader sees where the drawing
    lost marks; a critical error is named before any number, because it decides the verdict at any
    score. History: docs/decisions/bench.md#drawing-score-v1
    """
    criteria = verify.get("criteria") or []
    if not criteria:
        return ""
    head = ('<tr><th>%s</th><th>%s</th><th>%s</th><th>%s</th></tr>'
            % (esc(text["criterion"]), esc(text["weight"]), esc(text["points"]),
               esc(text["verdict"])))
    rows = []
    for row in criteria:
        rows.append('<tr><td>%s</td><td class="num">%s</td><td class="num">%s</td><td>%s</td></tr>'
                    % (esc(text["criteria_names"].get(row.get("id"), row.get("id"))),
                       esc(fmt_number(row.get("weight"))), esc(fmt_number(row.get("points"))),
                       badge("pass" if row.get("passed") else "fail")))
    block = ['<h3>%s</h3>' % esc(text["score_by_criteria"]),
             '<p class="meta">%s <strong>%s</strong> / 100 · %s %s</p>'
             % (esc(text["drawing_score"]), esc(fmt_number(verify.get("score_100"))),
                esc(text["pass_threshold"]), esc(fmt_number(verify.get("pass_threshold"))))]
    critical = verify.get("critical") or []
    if critical:
        block.append('<p class="meta"><strong>%s:</strong> %s</p>'
                     % (esc(text["critical_errors"]),
                        esc(", ".join(text["critical_names"].get(code, code) for code in critical))))
    block.append('<table><thead>%s</thead><tbody>%s</tbody></table>'
                 % (head, "\n".join(rows)))
    missing = verify.get("missing") or []
    block.append('<p class="meta">%s: %s</p>'
                 % (esc(text["missing"]),
                    esc(", ".join(fmt_number(value) for value in missing) or text["none_missing"])))
    wrong = verify.get("wrong") or []
    block.append('<p class="meta">%s: %s</p>'
                 % (esc(text["wrong"]),
                    esc(", ".join(fmt_number(value) for value in wrong) or text["none_wrong"])))
    return "".join(block)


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


def run_details(text, run, mine=None):
    """All runs, collapsed: the verdict line is visible, the judge's rows open on request.

    INVARIANT: every run of a 3D task is shown with its own preview, so a picture is never rendered
    for a page that does not carry it, and an attempt is never hidden behind the representative one.
    """
    verify = run.get("verify") or {}
    data = findings_of(run["_dir"], run)
    extra = ""
    if (mine or {}).get("preview"):
        extra = '<div class="thumbs"><figure><img src="%s" alt="%s" loading="lazy">' \
                '<figcaption>%s</figcaption></figure></div>' % (
                    esc(mine["preview"]), esc(run_line(run)), esc(text["preview_note"]))
    if verify.get("items_passed") is not None:
        extra += '<div class="meta">%s: %s / %s</div>' % (esc(text["items"]),
                                                          esc(verify.get("items_passed")),
                                                          esc(verify.get("items_total")))
    # INVARIANT: a compared run names the route that ANSWERED, not the one that was requested: the
    # display name is on the card, the id, provider, reasoning and MCP version are here.
    agent = run.get("agent") or {}
    if run.get("runner") == "openrouter":
        extra += ('<div class="meta">%s: %s / %s · %s: %s · %s: %s</div>'
                  % (esc(text["run_route"]),
                     esc(agent.get("provider_resolved") or agent.get("provider") or "-"),
                     esc(agent.get("model_resolved") or agent.get("model_id") or "-"),
                     esc(text["run_mcp_version"]), esc(run.get("mcp_version") or "-"),
                     esc(text["run_reasoning"]), esc(agent.get("reasoning_effort") or "-")))
    extra += '<h3>%s</h3><p class="meta">%s</p>' % (esc(text["mcp_work"]),
                                                    esc(text["mcp_work_note"]))
    extra += findings_table(text, data)
    extra += review_block(text, data["review"])
    return ('<details id="run-%s"><summary>%s %s</summary>%s%s</details>'
            % (esc(run["_key"]), badge(run.get("verdict")), esc(run_line(run)), extra,
               assertion_table(text, verify)))


def viewer(text, caption, source, camera, extra=""):
    """One `<model-viewer>` of a task, carrying the camera every other viewer of the task carries."""
    return ('<model-viewer %s class="model" src="%s" loading="eager" reveal="auto" %s '
            'shadow-intensity="0.35" exposure="1" alt="%s"></model-viewer>'
            % (extra, esc(source), orbit_attributes(text, camera), esc(caption)))


def models_block(text, runs, entry, camera=None):
    reference = entry.get("reference") or {}
    scripted = entry.get("reference_run") or {}
    agent_models = [(current, entry["runs"][current["_key"]])
                    for current in reversed(runs)
                    if (entry["runs"].get(current["_key"]) or {}).get("glb")]
    block = ["<h2>%s</h2>" % esc(text["models"])]
    if reference.get("glb") or scripted.get("glb"):
        cells = []
        if reference.get("glb"):
            cells.append('<div><h3>%s</h3>%s</div>'
                         % (esc(text["model_reference"]),
                            viewer(text, text["model_reference"], reference["glb"], camera)))
        cells.append("<div><h3>%s</h3>" % esc(text["model_agent"]))
        if agent_models:
            options = "".join('<option value="%s">%s</option>'
                              % (esc(mine["glb"]), esc(run_line(current)))
                              for current, mine in agent_models)
            cells.append('<p class="meta">%s <select id="run-select">%s</select></p>'
                         % (esc(text["choose_run"]), options))
            cells.append(viewer(text, text["model_agent"], agent_models[0][1]["glb"], camera,
                                extra='id="agent-model"'))
        else:
            cells.append('<p class="meta">%s</p>' % esc(text["no_models"]))
        cells[-1] += "</div>"
        if scripted.get("glb"):
            cells.append('<div><h3>%s</h3>%s</div>'
                         % (esc(text["reference_model"]),
                            viewer(text, text["reference_model"], scripted["glb"], camera)))
        block.append('<div class="viewers">%s</div><p class="meta">%s</p>'
                     % ("".join(cells), esc(text["viewer_note"])))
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
    block = ['<h2 id="run-reference">%s</h2>' % esc(text["tool_ceiling"]),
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


def task_page(text, task, runs, entry, reference_run, built, version, tasks_dir=TASKS):
    publish = task["publish"]
    last = runs[-1] if runs else None
    counts = verdict_counts(runs)
    body = page_meta(text, built, version)
    body += '<p class="meta">%s: %s · %s: %s · %s: %s · %s: %s</p>' % (
        esc(text["direction"]), esc(text["directions"].get(task.get("direction"), "-")),
        esc(text["level"]), esc(text["levels"].get(task.get("level"), "-")),
        esc(text["task_version"]), esc(task.get("task_version")),
        esc(text["kind"]), esc(task.get("kind")))
    body += '<p class="meta">%s: %s · %s: %s</p>' % (
        esc(text["source"]), esc(publish.get("source")),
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
    # INVARIANT: the main indicator of a page is the work of the MCP tools - the per-tool findings and
    # the model's review - and the judge's rows stand right there as its confirmation.
    # History: docs/decisions/bench.md#methodology-v2
    body += '<p class="lead">%s</p>' % esc(text["methodology_note"])
    if last:
        body += mcp_work_block(text, last["_dir"], last)
        verify = last.get("verify") or {}
        tolerance = verify.get("tolerance_mm", (task.get("verify") or {}).get("tol_mm"))
        body += ('<h3>%s</h3><p class="meta">%s</p>'
                 '<p class="meta">%s · %s %s · %s %s · %s %s</p>'
                 % (esc(text["judge_result"]), esc(text["judge_result_note"]),
                    esc("%s: %s" % (text["assertions"], run_line(last))),
                    esc(text["tolerance"]), esc(fmt_number(tolerance)), esc(text["agent"]),
                    esc("%s/%s" % ((last.get("agent") or {}).get("provider") or "unknown",
                                   (last.get("agent") or {}).get("model") or "unknown")),
                    esc(text["calls"]), esc((last.get("calls") or {}).get("mcp_calls"))))
        body += criteria_block(text, verify)
        body += assertion_table(text, verify)
        if any(row.get("id") == "centroid" for row in verify.get("rows") or []):
            body += '<p class="meta">%s</p>' % esc(text["centroid_note"])
    else:
        body += '<p class="meta">%s</p>' % esc(text["no_runs"])
    # INVARIANT: the sheet, the reference and the results stand together, so the page answers "what was
    # given, what was expected, what came out" before any technical number. The previews share one
    # camera, which is what makes two results comparable by eye. History: docs/decisions/bench.md#site
    sheet = sheet_input(entry)
    gallery = [sheet_figure(text, entry),
               preview_figure(text, (entry.get("reference") or {}).get("preview"),
                              text["reference_3d"])]
    body += ('<h2>%s</h2><p class="meta">%s · %s</p><div class="gallery">%s</div>'
             % (esc(text["comparison"]), esc(text["preview_note"]), esc(text["results_note"]),
                "".join(gallery)))
    body += '<h3>%s</h3>%s' % (esc(text["results_title"]), result_cards(text, task, runs, entry))
    body += why_agent_fails(text, task)
    prompt = read_text(os.path.join(tasks_dir, task["id"], task["prompt"]))
    body += '<h2>%s</h2><pre class="prompt">%s</pre>' % (esc(text["assignment"]), esc(prompt))
    images = [item for item in entry["inputs"]
              if item["name"].lower().endswith(".png") and (not sheet or item is not sheet)]
    if images:
        body += '<h3>%s</h3><div class="thumbs">%s</div>' % (esc(text["input_images"]), "".join(
            '<figure><a href="%s"><img src="%s" alt="%s" loading="lazy"></a>'
            '<figcaption>%s</figcaption></figure>'
            % (esc(item["path"]), esc(item["path"]), esc(item["name"]), esc(item["name"]))
            for item in images))
    body += models_block(text, runs, entry, entry.get("camera"))
    body += reference_block(text, reference_run, entry, version)
    body += ('<h2>%s</h2><table><thead><tr><th>#</th><th>%s</th><th>%s</th><th>%s</th>'
             '<th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th><th>%s</th>'
             '<th>%s</th><th>%s</th></tr></thead><tbody>'
             % (esc(text["all_attempts"]), esc(text["verdict"]), esc(text["scored"]),
                esc(text["task_version"]), esc(text["started"]), esc(text["commit"]),
                esc(text["agent"]), esc(text["calls"]), esc(text["tokens"]),
                esc(text["seconds"]), esc(text["kompas"]),
                esc(text["iou"] if (task.get("verify") or {}).get("kind") == "geom"
                    else text["drawing_score"]),
                esc(text["audit"])))
    rows = []
    for current in reversed(runs):
        agent = current.get("agent") or {}
        tokens = current.get("tokens") or {}
        label, value = metric_of(task, current)
        rows.append('<tr><td class="num"><a href="#run-%s">%s</a></td><td>%s</td>'
                    '<td>%s</td><td class="num">%s</td><td class="num">%s</td><td class="num">%s</td>'
                    '<td>%s</td><td class="num">%s</td><td class="num">%s</td><td class="num">%s</td>'
                    '<td>%s</td><td class="num">%s</td><td class="num">%s</td></tr>'
                    % (esc(current["_key"]), esc(current["_repeat"]), badge(current.get("verdict")),
                       esc(text["scored"] if scored(current) else text["other"]),
                       esc(run_task_version(current)),
                       esc((current.get("started_utc") or "-")[:10]),
                       esc((current.get("commit") or "-")[:8]),
                       esc("%s/%s" % (agent.get("provider") or "unknown",
                                      agent.get("model") or "unknown")),
                       esc((current.get("calls") or {}).get("mcp_calls")),
                       esc(tokens.get("total")), esc(fmt_number(current.get("elapsed_s"))),
                       esc(kompas_version(current["_dir"]) or "unknown"),
                       esc(value or text["no_data"]),
                       esc(audit_candidates(current["_dir"], current))))
    body += "\n".join(rows) + "</tbody></table>"
    body += '<p class="meta">%s %s</p>' % (esc(text["scored_note"]),
                                           esc(text["task_version_note"]))
    body += "".join(run_details(text, current, entry["runs"].get(current["_key"]))
                    for current in reversed(runs))
    body += '<h2>%s</h2>' % esc(text["files"])
    links = ['<li><a href="%s">%s</a></li>' % (esc(item["path"]), esc(item["name"]))
             for item in entry["inputs"]]
    if entry.get("reference_sheet"):
        links.append('<li><a href="%s">%s</a> - %s</li>'
                     % (esc(entry["reference_sheet"]["path"]), esc(text["reference_sheet"]),
                        esc(text["reference_sheet_note"])))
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
    reference_runs = load_reference_runs(results_dir, {task["id"] for task in tasks})
    runs_by_task = {task["id"]: [current for current in runs
                                 if current.get("task") == task["id"]] for task in tasks}
    out_dir = clear_output(out_dir)
    artifacts = Artifacts(out_dir, occt, verbose,
                          previewer or (occt_previewer(occt) if occt else None))
    built = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%MZ")
    version = product_version()
    entries = {}
    for task in tasks:
        if verbose:
            say("task %s: %d runs%s" % (task["id"], len(runs_by_task[task["id"]]),
                                        ", reference run" if task["id"] in reference_runs else ""))
        entries[task["id"]] = collect(task, runs_by_task[task["id"]], artifacts, base,
                                      reference_runs.get(task["id"]), tasks_dir)
    written = []
    write_text(os.path.join(out_dir, "index.html"), landing_page(TEXT["ru"]))
    written.append("index.html")
    for lang in ("ru", "en"):
        text = TEXT[lang]
        name = "index.%s.html" % lang
        write_text(os.path.join(out_dir, name),
                   home_page(text, tasks, runs_by_task, entries, reference_runs, built, version))
        written.append(name)
        for task in tasks:
            name = "task-%s.%s.html" % (task["id"], lang)
            write_text(os.path.join(out_dir, name),
                       task_page(text, task, runs_by_task[task["id"]], entries[task["id"]],
                                 reference_runs.get(task["id"]), built, version, tasks_dir))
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
        result = {"task": task_id, "repeat": int(repeat), "task_version": 2 if repeat == "2" else None,
                  "verdict": verdict, "reason": None,
                  "started_utc": "2026-12-01T0%s:00:00Z" % repeat, "elapsed_s": seconds,
                  "commit": "abcdef1234567890", "version": "0.19.0", "tree_dirty": False,
                  "build_stamp": "0.19.0+abcdef1234567890",
                  "agent": {"provider": "fixture", "model": "flash"},
                  "calls": {"mcp_calls": calls}, "tokens": {"total": tokens},
                  "audit": {"candidates": 0}, "artifacts_copied": copied, "verify": verify}
        write_text(os.path.join(run_dir, "result.json"),
                   json.dumps(result, ensure_ascii=False, indent=2))
        for name in copied:
            write_text(os.path.join(run_dir, name), "ISO-10303-21;" if name.endswith(".step") else "x")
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

    try:
        fixture(root)
        tasks_dir = os.path.join(root, "tasks")
        results_dir = os.path.join(root, "results")
        out = os.path.join(root, "site")
        names = build()
        check(len(names) == 9, "pages written: %s" % ", ".join(names))
        landing = read_text(os.path.join(out, "index.html"))
        check("index.ru.html" in landing and "index.en.html" in landing,
              "the site root points at both language home pages")
        home = read_text(os.path.join(out, "index.ru.html"))
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        drawing = read_text(os.path.join(out, "task-korpus-2d.ru.html"))
        check("KompasMCP - AI CAD Benchmark" in home, "the home page carries the site title")
        check("Корпус: модель" in home and "Корпус: чертёж" in home,
              "home lists the published tasks")
        check("Черновик" not in home, "a task without publish is not on the site")
        check(not os.path.isfile(os.path.join(out, "task-not-published.ru.html")),
              "no page for a task without publish")
        check("Drawing → 3D" in home and "Drawing Reproduction" in home,
              "the catalogue groups the tasks by direction, Drawing Reproduction separately")
        check("Advanced" in home, "a catalogue card names the level of the task")
        check("1 / 2 (0.50)" in home, "pass share comes from the two runs of the task")
        check("Drawing → 3D" in home and "3D → Чертёж" in home,
              "both scenarios of the home page are named")
        check("Эталон" in home and "лист" in home.lower(),
              "the first screen shows the sheet, the reference and a result")
        check("fail" in task and "pass" in task, "failed and passed runs are both shown")
        check("partial" in drawing, "a partial run is shown as partial")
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
        # The main indicator: the per-tool findings, the model's review and the class of a finding.
        check("Работа MCP: находки по инструментам" in task,
              "the page's main indicator is the MCP work")
        check("kompas_extrude" in task and "INVALID_ARGUMENT 1" in task,
              "a tool and its refused code reach the findings table")
        check("дефект описания" in task and "дефект инструмента" in task,
              "a finding carries its suggested class")
        check("два тела" in task, "the model's review reaches the page")
        check("Находки по инструментам" in home and "дефект инструмента" in home,
              "the home page carries the findings by tool and class")
        check("Задание с подсказками" in task and "Задание с подсказками" in home,
              "the methodology caption is on the russian pages")
        check("The task comes with hints on purpose" in english,
              "the methodology caption is on the english page")
        check("Отзыв не записан" in drawing,
              "a run without a review says so instead of showing an empty list")
        check("Прогон сделан до появления таблицы находок" in drawing,
              "a run without the findings table says so")
        check(run_task_version({"task_version": 3}) == 3 and run_task_version({}) == 1,
              "a run's task version is its own, and a run without the field is version 1")
        # The metric: one function of the runner, the number and its N/A code on the page.
        check("60%" in task, "the volumetric IoU of the run reaches the page: 60%")
        check("Геометрическое совпадение" in task, "the 3D metric is labelled as the geometric match")
        check("N/A symdiff_inconclusive" in task,
              "an unmeasured run shows N/A with the code of the reason")
        check("Оценка чертежа" in drawing and "Геометрическое совпадение" not in drawing,
              "a drawing task shows the drawing score and no IoU")
        check("90.9%" in drawing, "the drawing score of the run reaches the page")
        check("нет данных" in drawing, "a value no file holds is shown as no data, not as zero")
        # Previews: one per reference and per 3D run, lazy, and one camera for every viewer.
        check('loading="lazy"' in task and "preview/korpus-3d-reference.png" in task,
              "the reference preview is on the page and lazy")
        check("preview/korpus-3d-20261201-abcdef1-1.png" in task,
              "the preview of a 3D run is on the page")
        check('loading="lazy"' in task and "files/korpus-3d/drawing.png" in task,
              "the sheet raster is on the page and lazy")
        body = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        check(body.count('camera-orbit="%sdeg %sdeg"' % (PREVIEW_ORBIT["theta"],
                                                         PREVIEW_ORBIT["phi"]))
              == body.count("<model-viewer "),
              "every viewer of the task carries the same camera")
        check('id="run-20261201-abcdef1-1"' in task and 'href="#run-20261201-abcdef1-1"' in task,
              "every run has an anchor and the card links to it")
        check("Эталон" in drawing and "Оценка чертежа" in drawing,
              "the drawing task still shows its reference")
        # INVARIANT: in the 3D -> drawing direction the page shows the judge's sheet, the agent's own
        # input (the model) and the sheet the instrument exported from the produced drawing; the
        # reference sheet never becomes the agent's input. History: bench.md#drawing-score-v1
        scored_page = read_text(os.path.join(out, "task-korpus-3d-to-2d.ru.html"))
        check("3D → Drawing" in home and "Агент получает одну модель детали" in home,
              "the 3D -> drawing direction is its own section on the home page")
        check("Drawing Reproduction" in home,
              "korpus-2d stays a reproduction of a sheet, not a self-made drawing")
        check("Эталонный лист (у судьи и на сайте)" in scored_page,
              "the page shows the judge's reference sheet and says whose it is")
        check("files/korpus-3d-to-2d/reference-sheet.png" in scored_page,
              "the reference sheet is a published file of the page")
        check("files/korpus-3d-to-2d/korpus_meh.m3d" in scored_page,
              "the agent's input is the model, and it is listed as such")
        check("files/korpus-3d-to-2d/20261201-abcdef1-1/sheet.png" in scored_page,
              "the result card shows the sheet the instrument exported from the drawing")
        check("Оценка по критериям" in scored_page and "порог pass 80" in scored_page,
              "the score is shown by criterion with the declared pass threshold")
        check("геометрия проекций" in scored_page and "компоновка, масштаб и оформление" in scored_page,
              "every criterion is named on the page")
        check("недостающие элементы: 76.2" in scored_page
              and "лишние или неверные элементы: 12" in scored_page,
              "the missing and the wrong elements are listed")
        check("86%" in scored_page, "the drawing score of the run reaches the page")
        scored_en = read_text(os.path.join(out, "task-korpus-3d-to-2d.en.html"))
        check("Score by criterion" in scored_en and "Reference sheet (judge and site only)" in scored_en,
              "the english page carries the same judgement")
        # INVARIANT: the judge's sheet is not an artifact of the agent's run - it is the task's file.
        run_result = json.loads(read_text(os.path.join(results_dir, "20261201-abcdef1",
                                                      "korpus-3d-to-2d", "1", "result.json")))
        check("reference-sheet" not in json.dumps(run_result),
              "no reference sheet in the agent's own result")
        # A rejudged judgement wins over the recorded one, and the recorded file is not rewritten.
        recorded = os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "2", "result.json")
        before = read_text(recorded)
        rejudged = json.loads(before)
        rejudged["verify"]["rows"] = [
            {"id": "volume", "status": "passed", "model": 100.0, "reference": 100.0},
            {"id": "symdiff", "status": "passed", "model": 0.0, "reference": 0.0}]
        write_text(os.path.join(os.path.dirname(recorded), "rejudged.json"),
                   json.dumps(rejudged, ensure_ascii=False, indent=2))
        build()
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        check("100%" in task and "N/A symdiff_inconclusive" not in task,
              "a rejudged result replaces the recorded one on the page")
        check(read_text(recorded) == before, "the recorded result file is not rewritten")
        os.remove(os.path.join(os.path.dirname(recorded), "rejudged.json"))
        # A stale page and a stale model of an unpublished task must not survive a rebuild.
        write_text(os.path.join(out, "task-loop-pocket.ru.html"), "stale")
        write_text(os.path.join(out, "files", "loop-pocket", "model.glb"), "stale")
        build()
        check(not os.path.isfile(os.path.join(out, "task-loop-pocket.ru.html"))
              and not os.path.isfile(os.path.join(out, "files", "loop-pocket", "model.glb")),
              "the build writes into an empty directory: a stale page and GLB are gone")
        # INVARIANT: a reference run is not an agent run - its result adds a block and a mark, and
        # moves neither the pass share nor the verdict counts.
        # History: docs/decisions/bench.md#reference-run
        reference_path = fixture_reference(root)
        build()
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        home = read_text(os.path.join(out, "index.ru.html"))
        check("Граница инструментов: сборка без агента" in task,
              "the tool ceiling block appears with the reference result")
        check("вызовы 707" in task and "421.7" in task,
              "the block carries the reference run's own numbers")
        check("1 / 2 (0.50)" in home and "1 / 2 (0.50)" in task,
              "a reference run does not move the pass share")
        check(task.count('id="run-') == 3, "the runs table still has two agent runs and a reference")
        check("без агента: " in home, "the home page marks the build without an agent")
        reference = json.loads(read_text(reference_path))
        reference["calls"]["mcp_calls"] = 7070
        write_text(reference_path, json.dumps(reference, ensure_ascii=False, indent=2))
        build()
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        check("вызовы 7070" in task and "вызовы 707 " not in task,
              "a number changed in the reference result changes the page")
        names = build()
        bad = check_dashes(out, names)
        check(not bad, "no long dashes in the output%s" % (": " + ", ".join(bad) if bad else ""))
        missing = broken_links(out, names)
        check(not missing, "every relative link names a shipped file%s"
              % (": " + ", ".join(missing) if missing else ""))
        # The mutation check: a changed file must change the page, and a number that no file holds
        # must not appear at all. This is what "no number in a template" means in practice.
        path = os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "1", "result.json")
        result = json.loads(read_text(path))
        result["calls"]["mcp_calls"] = 8123
        write_text(path, json.dumps(result, ensure_ascii=False, indent=2))
        build()
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        check("8123" in task, "the mutated call count reached the page")
        check(">81<" not in task, "the old call count is gone")
        check("999999" not in task, "a number no file holds is absent from the page")
        # The findings table is a reading of its own file: a changed review changes the page.
        audit_path = os.path.join(results_dir, "20261201-abcdef1", "korpus-3d", "1", "audit.json")
        report = json.loads(read_text(audit_path))
        report["review"]["findings"][0]["got"] = "три тела"
        report["tools"][0]["calls"] = 44
        write_text(audit_path, json.dumps(report, ensure_ascii=False, indent=2))
        build()
        task = read_text(os.path.join(out, "task-korpus-3d.ru.html"))
        check("три тела" in task and "два тела" not in task,
              "the review text comes from the audit file, not from a template")
        check('class="num">44<' in task, "a tool's call count comes from the audit file")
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
