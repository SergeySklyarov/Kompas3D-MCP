"""Static benchmark views. All numbers and media belong to the supplied selection."""

from html import escape
import json
import math


PATHS = {
    "arrow": "M4 12h16m-6-6 6 6-6 6",
    "external": "M6 18 18 6M6 6h12v12",
    "drop": "m6 9 6 6 6-6",
    "check": "m5 12 4 4L19 6",
    "info": "M12 11v5m0-9v.3M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z",
    "difference": "M12 8v5m0 3v.2M12 2l10 18H2Z",
    "match": "m8 12 3 3 5-6M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z",
    "cube": "m12 2 9 5v10l-9 5-9-5V7Zm0 10 9-5m-9 5L3 7m9 5v10M7.5 4.5l9 5",
    "sheet": "M3 4h18v16H3Zm4 4h6v6H7Zm10 0v5m-2 4h2M7 17h4",
    "copy": "M8 3h13v13H8Zm-4 5H3v13h13v-1",
    "draft": "M3 20 4 15 16 3 21 8 9 20Zm1-5 5 5M14 5l5 5M14 20h7",
    "download": "M12 3v12m-5-5 5 5 5-5M4 16v4h16v-4",
    "expand": "M4 9V4h5m6 0h5v5M4 15v5h5m6 0h5v-5",
    "reset": "M4 10a8 8 0 1 1 1 7M4 4v6h6",
    "plus": "M5 12h14M12 5v14",
    "minus": "M5 12h14",
    "close": "m5 5 14 14m0-14L5 19",
    "search": "M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0Zm-2 5 6 6",
    "axes": "M4 6v11l9 4m-9-4 15-7M4 6 2 9m2-3 2 3m13 1-1 3m1-3h-3",
    "book": "M12 6Q8 3 2 5v14q6-2 10 1 4-3 10-1V5q-6-2-10 1Zm0 0v14",
    "layers": "m12 3 10 5-10 5L2 8Zm-10 9 10 5 10-5M2 16l10 5 10-5",
    "turn": "M7 8c-3 1-5 2-5 4s4 4 10 4 10-2 10-4-2-3-5-4m-8 5 3 3-3 3",
}
DIRECTIONS = {
    "drawing_to_3d": ("cube", "3D по чертежу", "Drawing to 3D"),
    "drawing_reproduction": ("copy", "Чертёж по образцу", "Redraw a sheet"),
    "3d_to_drawing": ("draft", "Чертёж по 3D", "3D to drawing"),
}
AUDIT_CLASSES = {
    "tool_defect": ("дефект инструмента", "tool defect"),
    "description_defect": ("дефект описания", "description defect"),
    "capability_gap": ("нехватка возможности", "missing capability"),
    "environment_failure": ("сбой среды", "environment failure"),
    "model_error": ("ошибка модели", "model error"),
}
GITHUB = ('<svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">'
          '<path d="M12 .5a12 12 0 0 0-3.8 23.4c.6.1.8-.3.8-.6v-2.2c-3.4.7-4.1-1.6-4.1-1.6'
          'C4.3 18 3.5 17.6 3.5 17.6c-1.1-.7.1-.7.1-.7 1.2.1 1.9 1.3 1.9 1.3 1.1 1.9 '
          '2.8 1.3 3.5 1 .1-.8.4-1.3.8-1.6-2.7-.3-5.5-1.4-5.5-6 0-1.3.5-2.4 1.3-3.3'
          '-.1-.3-.6-1.6.1-3.2 0 0 1-.3 3.4 1.3a12 12 0 0 1 6.2 0c2.3-1.6 3.3-1.3 '
          '3.3-1.3.7 1.6.2 2.9.1 3.2.8.9 1.3 2 1.3 3.3 0 4.6-2.8 5.7-5.5 6 .5.4.8 1.2'
          '.8 2.4v4.3c0 .3.2.7.8.6A12 12 0 0 0 12 .5Z"/></svg>')


def icon(name):
    return (f'<svg class="icon" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" '
            f'stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="{PATHS[name]}"/></svg>')


def brand(run):
    key = run["_slug"]
    if "gemini" in key:
        symbol = '<span class="gemini"></span>'
    elif "deepseek" in key:
        symbol = ('<svg viewBox="0 0 32 32" fill="#436dff"><path d="M30 7c-3 0-4 2-5 4-2-1-3-1-5-1'
                  ' 1 2 2 4 4 4-1 3-3 4-5 4L13 12C8 8 1 11 1 17c0 5 6 10 13 10s12-5 13-12'
                  'c3-1 5-4 4-6l-2 1Z"/><path fill="white" d="M5 15c5-3 8 6 14 7-5 4-14-2-14-7Z"/>'
                  '<circle cx="9" cy="15" r="1.2" fill="#436dff"/></svg>')
    elif "claude" in key:
        symbol = '<img src="claude-spark-clay.svg" alt="">'
    elif "openai" in key or "gpt-" in key:
        symbol = '<img src="openai-blossom-black-tight.svg" alt="">'
    else:
        symbol = f'<span class="letter">{escape(run["_name"][:1].upper())}</span>'
    return f'<span class="model"><span class="symbol" aria-hidden="true">{symbol}</span>{escape(run["_name"])}</span>'


def pretty_percent(value):
    """Truncate the last decimal so an imperfect match never appears as 100%."""
    if value is None:
        return None
    shown = math.floor(value * 10 + 1e-9) / 10
    return f"{shown:.1f}".removesuffix(".0") + "%"


class Site:
    def __init__(self, lang, tasks, results, entries, findings, repo):
        self.lang = lang
        self.tasks = tasks
        self.results = results
        self.entries = entries
        self.findings = findings
        self.repo = repo

    def t(self, ru, en):
        return ru if self.lang == "ru" else en

    def direction(self, task):
        _, ru, en = DIRECTIONS[task["direction"]]
        return self.t(ru, en)

    def title(self, task):
        title = task.get("title_en") if self.lang == "en" else task["title"]
        labels = task["publish"].get("part") or {}
        return escape(labels.get(self.lang) or (title or task["title"]).split(":", 1)[0].strip())

    def url(self, task, run=None):
        suffix = "#model-" + run["_slug"] if run else ""
        return f'task-{escape(task["id"])}.{self.lang}.html{suffix}'

    def percent(self, value):
        if value is None:
            return self.t("Нет оценки", "Not scored")
        text = pretty_percent(value)
        return self.t(text.replace(".", ","), text)

    def btn(self, action, glyph, ru, en):
        label = self.t(ru, en)
        return (f'<button type="button" class="tool interactive" data-action="{action}" title="{label}" '
                f'aria-label="{label}">{icon(glyph)}</button>')

    def downloads(self, data, caption):
        formats = (("pdf", "PDF"), ("jpeg", "JPEG"), ("cdw", "CDW"),
                   ("native", self.t("КОМПАС", "KOMPAS")), ("step", "STEP"))
        links = []
        for field, label in formats:
            path = data.get(field)
            if not path:
                continue
            hint = ""
            if field == "native" and data.get("imported"):
                hint = self.t(" (импорт STEP, без истории построения)", " (STEP import, no feature history)")
            name = "-".join(path.split("/")[1:]).replace("reference.", "input.")
            title = self.t("Скачать", "Download") + " " + caption + " · " + label + hint
            links.append(f'<a href="{escape(path)}" title="{title}" aria-label="{title}" '
                         f'download="{escape(name)}">{icon("download")}{label}</a>')
        return f'<div class="downloads">{"".join(links)}</div>' if links else ""

    def panel(self, task, data, source, body, extra=None):
        t = self.t
        data = data or {}
        if source:
            caption = t("Исходная модель", "Source part") if body else t("Исходный чертёж", "Source drawing")
        else:
            caption = t("3D-модель ИИ", "AI-generated part") if body else t("Чертёж ИИ", "AI drawing")
        media = ""
        tools = ""
        sheet = data.get("sheet")
        if body and data.get("glb"):
            camera = escape(json.dumps(self.entries[task["id"]]["camera"], separators=(",", ":")))
            media = (f'<div class="part" data-glb="{escape(data["glb"])}" data-camera="{camera}">'
                     f'<img src="{escape(data["preview"])}" alt="{caption}" loading="lazy">'
                     f'<canvas tabindex="0" aria-label="{caption}. {t("Стрелки для поворота", "Arrow keys to rotate")}">'
                     '</canvas></div>')
            tools = self.btn("reset", "reset", "Исходный ракурс", "Reset view")
        elif sheet:
            media = (f'<a class="sheet" href="{escape(sheet)}" data-action="expand">'
                     f'<img src="{escape(sheet)}" alt="{caption}" loading="lazy"></a>')
        if media:
            tools += self.btn("expand", "expand", "Развернуть", "Expand")
        else:
            media = '<p class="missing">' + t("Изображения пока нет", "No preview available") + '</p>'
        ext = ""
        if extra:
            ext = (f'<details class="extra"><summary>{icon("cube")}{t("3D-образец", "3D source")}'
                   f'{icon("drop")}</summary>{self.downloads(extra, t("исходную модель", "source part"))}</details>')
        zoom = (self.btn("zoom-out", "minus", "Уменьшить", "Zoom out")
                + self.btn("zoom-in", "plus", "Увеличить", "Zoom in"))
        if not body:
            zoom += self.btn("reset", "reset", "Вписать лист", "Fit sheet")
        close = self.btn("close", "close", "Закрыть", "Close")
        view = "solid" if body else "paper"
        label = "cube" if body else "sheet"
        orient = ""
        if body and media and data.get("glb"):
            orient = (f'<span class="orient" title="{t("Повернуть деталь", "Rotate part")}">'
                      f'{icon("turn")}360°</span>')
        kind = "source" if source else "output"
        return (f'<section class="pane {kind} {view}" aria-label="{caption}">'
                f'<div class="pane-top"><h3>{icon(label)}{caption}</h3><div class="tools">{tools}{close}</div></div>'
                f'{media}<div class="pane-foot">{self.downloads(data, caption)}{ext}'
                f'{orient}<div class="zoom-tools">{zoom}</div></div></section>')

    def audit(self, run):
        t = self.t

        def clean(value):
            return str(value or "").replace("\u2014", "-").replace("\u2013", "-")

        audit = run.get("_audit_full") or run.get("audit") or {}
        review = run.get("mcp_review") or audit.get("review") or {}
        if not audit and not review:
            return ""
        rows = []
        checks = audit.get("checks")
        for check in checks if isinstance(checks, list) else []:
            if not isinstance(check, dict):
                continue
            for candidate in (check.get("candidates") or []):
                if not isinstance(candidate, dict):
                    continue
                rows.append({"class": candidate.get("class"), "tool": candidate.get("tool"),
                             "seq": candidate.get("seq"), "kind": "check",
                             "why": candidate.get("why") or candidate.get("rule")
                             or candidate.get("code"),
                             "check": check.get("id")})
        tools = audit.get("tools")
        for tool in tools if isinstance(tools, list) else []:
            if not isinstance(tool, dict):
                continue
            for item in (tool.get("findings") or []):
                if not isinstance(item, dict):
                    continue
                rows.append({"class": item.get("class"), "tool": tool.get("tool"),
                             "seq": item.get("seq"), "kind": item.get("kind"),
                             "why": item.get("why")})
        kinds = {"refusal": ("отказ", "refusal"), "repeat": ("повтор", "repeat"),
                 "false_success": ("ложный успех", "false success"),
                 "review": ("отзыв модели", "model review")}

        def class_name(value):
            label = AUDIT_CLASSES.get(value)
            if label:
                return t(label[0], label[1])
            return clean(value) or t("не указан", "not specified")

        def kind_name(value):
            label = kinds.get(value)
            if label:
                return t(label[0], label[1])
            return clean(value)

        table = []
        for row in rows:
            why = clean(row.get("why"))
            if row.get("kind") == "check":
                why = t("проверка %s: %s", "check %s: %s") % (clean(row.get("check") or "-"), why)
            else:
                why = "%s: %s" % (kind_name(row.get("kind")), why)
            seq = "-" if row.get("seq") is None else clean(row.get("seq"))
            table.append(f'<tr><td>{escape(class_name(row.get("class")))}</td>'
                         f'<td><code>{escape(clean(row.get("tool")))}</code></td>'
                         f'<td>{escape(seq)}</td><td>{escape(why)}</td></tr>')
        call_count = (run.get("calls") or {}).get("mcp_calls")
        if call_count is None:
            call_count = audit.get("calls")
        summary = ""
        if call_count is not None:
            summary += t("Вызовов MCP: %s. ", "MCP calls: %s. ") % call_count
        summary += t("Находок аудита: %s.", "Audit findings: %s.") % (audit.get("candidates", len(rows)))
        summary += " " + t("Класс находки - предложение прибора; окончательный класс ставит разбор прогона.",
                           "A finding's class is the instrument's suggestion; the final class comes from "
                           "the run analysis.")
        finding_table = ""
        if table:
            finding_table = (f'<div class="table-wrap"><table><thead><tr>'
                             f'<th>{t("Класс", "Class")}</th><th>{t("Инструмент", "Tool")}</th>'
                             f'<th>{t("Вызов", "Call")}</th>'
                             f'<th>{t("Что заметил прибор", "What the instrument saw")}</th>'
                             f'</tr></thead><tbody>{"".join(table)}</tbody></table></div>')
        elif audit.get("candidates"):
            finding_table = f'<p>{t("Подробности находок записаны в audit.json прогона.",
                                     "Finding details are recorded in the run's audit.json.")}</p>'
        elif audit:
            finding_table = f'<p>{t("Кандидатов в дефекты не найдено.", "No defect candidates found.")}</p>'
        review_text = ""
        review_table = ""
        if review.get("read") is False:
            review_text = t("Отзыв модели недоступен: %s.", "The model review is unavailable: %s.") % (
                clean(review.get("error")) or t("файл не прочитан", "file not read"))
        elif review:
            findings = review.get("findings") or []
            review_text = t("Модель записала отзыв о работе инструментов; замечаний: %s.",
                            "The model recorded a review of the tools; findings: %s.") % len(findings)
            if findings:
                review_rows = []
                for item in findings:
                    review_rows.append(
                        f'<tr><td><code>{escape(clean(item.get("tool")))}</code></td>'
                        f'<td>{escape(clean(item.get("expected")))}</td>'
                        f'<td>{escape(clean(item.get("got")))}</td></tr>')
                review_table = (
                    f'<div class="table-wrap"><table><thead><tr>'
                    f'<th>{t("Инструмент", "Tool")}</th>'
                    f'<th>{t("Что ожидала модель", "What the model expected")}</th>'
                    f'<th>{t("Что получила модель", "What the model received")}</th>'
                    f'</tr></thead><tbody>{"".join(review_rows)}</tbody></table></div>')
            else:
                review_table = f'<p>{t("Замечаний нет.", "No findings.")}</p>'
        else:
            review_text = t("Отзыв модели не записан.", "The model review was not written.")
        return (f'<section class="audit"><h2>{t("Поведение MCP", "MCP behaviour")}</h2>'
                f'<p>{escape(summary)}</p>{finding_table}'
                f'<h3>{t("Отзыв модели", "Model review")}</h3><p>{escape(review_text)}</p>'
                f'{review_table}</section>')

    def report(self, task, run):
        t = self.t
        rows = self.findings(task, run, self.lang)
        groups = []
        for kind, heading in (("difference", t("Расхождения", "Differences")),
                              ("match", t("Что совпало", "Matches")),
                              ("info", t("Без измерения", "Not measured"))):
            items = []
            for item in rows:
                if item["kind"] != kind:
                    continue
                score = escape(item.get("score") or "")
                items.append(f'<li>{icon(kind)}<div><b>{escape(item["title"])}</b>'
                             f'<p>{escape(item["detail"])}</p></div><strong>{score}</strong></li>')
            if items:
                groups.append(f'<section class="{kind}"><h3>{heading}</h3><ul>{"".join(items)}</ul></section>')
        note = ""
        part = self.entries[task["id"]]["runs"][run["_slug"]]
        if part.get("imported"):
            note = t("Файл КОМПАС получен из STEP. В нём сохранена форма детали без истории построения.",
                     "The KOMPAS file contains the solid imported from STEP without feature history.")
        elif part.get("step") and not part.get("native"):
            note = t("Файл КОМПАС не выдаётся: импорт STEP прогона в КОМПАС "
                     "не воспроизводит его геометрию.",
                     "The KOMPAS file is not provided: importing the run's STEP into KOMPAS "
                     "does not reproduce its geometry.")
        elif part.get("sheet") and not part.get("original_pdf"):
            note = t("PDF и JPEG передают вид листа. Для работы в масштабе откройте чертёж в КОМПАС.",
                     "PDF and JPEG show the sheet as an image. Use the KOMPAS drawing for work to scale.")
        if note:
            note = f'<p class="note">{icon("info")}{note}</p>'
        if not groups:
            groups.append(f'<p>{t("Подробных измерений пока нет.", "No detailed measurements yet.")}</p>')
        cost = ""
        if isinstance(run.get("_cost"), (int, float)):
            usd = "%.2f" % run["_cost"]
            cost = (f'<p class="cost">{t("Стоимость результата: %s USD", "Result cost: %s USD")}</p>'
                    % (usd.replace(".", ",") if self.lang == "ru" else usd))
        return (f'<div class="report" id="report-{run["_slug"]}"><h2>{t("Разбор результата", "Result details")}</h2>'
                f'<div class="checks">{"".join(groups)}</div>{note}{cost}{self.audit(run)}</div>')

    def selector(self, task, run):
        runs = self.results[task["id"]]
        if not run:
            return self.t("Пока нет результатов", "No results yet")
        if len(runs) == 1:
            return brand(run)
        links = []
        for choice in runs:
            href = self.url(task, choice)
            active = ' aria-current="true"' if choice is run else ""
            links.append(f'<a href="{href}" data-pick="{choice["_slug"]}"{active}>{brand(choice)}'
                         f'<b>{self.percent(choice["_score"])}</b></a>')
        return (f'<details class="picker"><summary>{brand(run)}{icon("drop")}</summary>'
                f'<div class="options">{"".join(links)}</div></details>')

    def exhibit(self, task, run, detail):
        t = self.t
        data = self.entries[task["id"]]
        source3d = task["direction"] == "3d_to_drawing"
        output3d = task["direction"] == "drawing_to_3d"
        extra = data["reference"] if task["direction"] == "drawing_reproduction" else None
        before = self.panel(task, data["reference"] if source3d else data, True, source3d, extra)
        after = self.panel(task, data["runs"][run["_slug"]] if run else {}, False, output3d)
        score = self.percent(run["_score"] if run else None)
        metric = t("Совпадение формы", "Shape overlap") if output3d else t("Оценка чертежа", "Drawing score")
        slug = run["_slug"] if run else ""
        action = ""
        if run:
            label = t("Разбор результата", "Result details")
            href = ("" if detail else self.url(task)) + f"#report-{slug}"
            action = f'<a class="primary" href="{href}">{label}{icon("arrow")}</a>'
        result = self.report(task, run) if detail and run else ""
        anchor = f' id="model-{slug}"' if detail else ""
        switch = (f'<div class="switch interactive"><button data-side="source">{t("Задание", "Input")}</button>'
                  f'<button data-side="output" aria-pressed="true">{t("Результат", "Output")}</button></div>')
        return (f'<article data-model="{slug}"{anchor}><div class="bench">'
                f'<div class="views" data-view="output">{before}<span class="flow">{icon("arrow")}</span>{after}</div>'
                f'{switch}<div class="summary"><div class="by">{self.selector(task, run)}</div>'
                f'<div class="metric"><strong>{score}</strong><span>{metric}</span></div>{action}</div></div>'
                f'{result}</article>')

    def project(self, task, detail=False):
        items = [self.exhibit(task, run, detail) for run in self.results[task["id"]] or [None]]
        return f'<div class="project" data-task="{escape(task["id"])}">{"".join(items)}</div>'

    def catalogue(self):
        t = self.t
        cards = []
        for task in self.tasks:
            title = self.title(task)
            runs = self.results[task["id"]]
            labels = "".join(f'<a href="{self.url(task, run)}">{brand(run)}'
                             f'<b>{self.percent(run["_score"])}</b></a>' for run in runs)
            name = self.direction(task)
            entry = self.entries[task["id"]]
            best = entry["runs"][runs[0]["_slug"]] if runs else {}
            image = best.get("preview") or best.get("sheet") or entry.get("sheet")
            visual = f'<img src="{escape(image)}" alt="" loading="lazy">' if image else icon("layers")
            kind = "part-thumb" if best.get("preview") else "drawing-thumb"
            cards.append(f'<section class="card" data-dir="{task["direction"]}">'
                         f'<a class="card-top" href="{self.url(task)}"><div class="thumb {kind}">{visual}</div>'
                         f'<div><span>{title}</span><h3>{name}</h3></div>{icon("external")}</a>'
                         f'<div class="lines">{labels}</div></section>')
        search = t("Найти деталь или модель ИИ", "Find a part or AI model")
        return (f'<section id="tasks"><div class="section-head"><h2>{t("Все задачи", "All tasks")}'
                f'<span class="count">{len(cards)}</span></h2><label class="search interactive">{icon("search")}'
                f'<input type="search" aria-label="{search}" placeholder="{search}"></label></div>'
                f'<div class="cards">{"".join(cards)}</div><p class="empty" hidden role="status">'
                f'{t("Нет совпадений. Попробуйте другое название.", "No matches. Try a different name.")}</p></section>')

    def home(self):
        t = self.t
        samples = {}
        for task in self.tasks:
            samples.setdefault(task["direction"], task)
        tabs = []
        views = []
        for direction, task in samples.items():
            current = ' aria-current="true"' if not tabs else ""
            tabs.append(f'<a href="{self.url(task)}" data-show="{escape(task["id"])}"{current}>'
                        f'{icon(DIRECTIONS[direction][0])}{self.direction(task)}</a>')
            views.append(self.project(task))
        label = t("Примеры задач", "Example tasks")
        parts = "".join(f'<span data-part="{escape(task["id"])}">{self.title(task)}</span>'
                        for task in samples.values())
        return (f'<div class="intro"><h1>{t("Как ИИ проектирует в КОМПАС-3D", "AI design in KOMPAS-3D")}</h1>'
                f'<p>{self.description()}</p></div>'
                f'<section class="demo"><div class="toolbar"><nav class="tabs" aria-label="{label}">'
                f'{"".join(tabs)}</nav><div class="part-label">{icon("layers")}{t("Деталь", "Part")} '
                f'{parts}</div></div>{"".join(views)}</section>{self.catalogue()}')

    def description(self):
        return self.t("С KompasMCP нейросети строят детали и оформляют чертежи. "
                      "Сравните задание с лучшим результатом каждой модели.",
                      "AI models use KompasMCP to build parts and create drawings. "
                      "Compare the inputs with each model’s best work.")

    def task(self, task):
        t = self.t
        name = self.direction(task)
        title = self.title(task)
        brief = {
            "drawing_to_3d": t("Построить объёмную деталь по видам, разрезам и размерам на чертеже.",
                               "Build the part using the drawing’s views, sections and dimensions."),
            "drawing_reproduction": t("Воссоздать чертёж по образцу и 3D-модели. Повторить виды, размеры и оформление.",
                                      "Recreate the views, dimensions and layout using the source sheet and part."),
            "3d_to_drawing": t("Подготовить чертёж по одной 3D-модели. Выбрать виды и разрезы, проставить размеры.",
                               "Produce a drawing using the part alone. Choose views and sections and add dimensions."),
        }
        note = (task["publish"].get("brief") or {}).get(self.lang) or brief[task["direction"]]
        return (f'<div class="intro detail"><a class="back" href="index.{self.lang}.html#tasks">'
                f'{icon("arrow")}{t("Все задачи", "All tasks")}</a>'
                f'<h1>{title} <span> / </span> {name}</h1><p>{escape(note)}</p></div>{self.project(task, True)}')

    def models(self):
        t = self.t
        unique = {run["_slug"]: run for runs in self.results.values() for run in runs}
        cards = []
        for slug, sample in sorted(unique.items(), key=lambda item: item[1]["_name"]):
            rows = []
            for task in self.tasks:
                run = next((r for r in self.results[task["id"]] if r["_slug"] == slug), None)
                if run:
                    rows.append(f'<a href="{self.url(task, run)}"><div><small>{self.title(task)}</small>'
                                f'{self.direction(task)}</div><b>{self.percent(run["_score"])}</b>'
                                f'{icon("external")}</a>')
            cards.append(f'<section class="profile"><h2>{brand(sample)}</h2>'
                         f'<div class="lines">{"".join(rows)}</div></section>')
        intro = t("Для каждой задачи показан лучший результат модели с KompasMCP. "
                  "Выберите оценку, чтобы увидеть работу и расхождения с образцом.",
                  "Each task shows the model’s best result with KompasMCP. "
                  "Select a score to see the work and how it differs from the reference.")
        empty = "" if cards else t("Оценок пока нет.", "No scores yet.")
        return (f'<div class="intro"><h1>{t("Модели ИИ", "AI models")}</h1><p>{intro}</p></div>'
                f'<div class="profiles">{"".join(cards)}{empty}</div>')

    def method(self):
        t = self.t
        items = [
            (t("Как выбираем работу", "How work is selected"),
             t("Для каждой задачи и модели ИИ берём завершённую работу с самой высокой оценкой. "
               "При равенстве показываем более свежую. Это лучший результат, а не среднее за несколько попыток.",
               "We show each AI model’s highest measured score for each task. The latest result wins a tie. "
               "These are best results, not averages.")),
            (t("Совпадение формы", "Shape overlap"),
             t("Совмещаем две детали и делим объём их общей части на объём объединения. "
               "Чем ближе число к 100%, тем точнее форма. Даже при высоком проценте отдельные поверхности "
               "могут выходить за допуск. Отклонения указаны в разборе.",
               "After alignment, we divide the shared volume by the combined volume. "
               "A high overlap can still hide local deviations. The breakdown shows the measured tolerances.")),
            (t("Оценка чертежа", "Drawing score"),
             t("Для копии листа считаем долю выполненных требований. Для чертежа по 3D складываем баллы "
               "за проекции, размеры, виды и разрезы, технические требования и оформление. "
               "100% относится только к проверенным критериям.",
               "For a copy we count the share of requirements met. For a drawing from 3D we add points "
               "for projections, dimensions, views and sections, drawing notes and layout. "
               "100% covers the evaluated criteria only.")),
            (t("Файлы для скачивания", "Downloadable files"),
             t("Для чертежей доступны PDF и JPEG. Копии, созданные из изображений, предназначены для просмотра. "
               "Модели можно открыть в КОМПАС или скачать в STEP. Импортированные детали не содержат историю построения.",
               "Drawings are available in PDF and JPEG. Raster copies are for viewing. "
               "Download parts for KOMPAS or as STEP. Imported solids have no feature history.")),
        ]
        return "".join(f'<section><h3>{heading}</h3><p>{body}</p></section>' for heading, body in items)

    def layout(self, canonical, title, content):
        t = self.t
        other = t("en", "ru")
        home = f"index.{self.lang}.html"
        method = t("Как оцениваем", "Scoring")
        language = "".join(f'<a hreflang="{lang}" lang="{lang}" href="{canonical}.{lang}.html"'
                           + (' aria-current="true"' if lang != other else ' data-lang')
                           + f'>{lang.upper()}</a>' for lang in ("ru", "en"))
        links = (("index", home, t("Обзор", "Overview")),
                 ("tasks", home + "#tasks", t("Задачи", "Tasks")),
                 ("models", f"models.{self.lang}.html", t("Модели ИИ", "AI models")),
                 ("method", "#method", method))
        menu = ""
        for key, href, text in links:
            active = ' aria-current="page"' if key == canonical or (
                key == "tasks" and canonical.startswith("task-")) else ""
            menu += f'<a href="{href}" data-nav="{key}"{active}>{text}</a>'
        close = self.btn("close", "close", "Закрыть", "Close")
        return f"""<!doctype html>
<html lang="{self.lang}"><head>
<meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>{title} | KompasMCP</title><meta name="description" content="{self.description()}">
<link rel="icon" href="kompas3d-icon.svg"><link rel="stylesheet" href="site.css">
<script defer src="site.js"></script><script defer src="viewer.js"></script></head>
<body><header><div class="wrap head">
<a class="logo" href="{home}"><img width="190" height="39" src="kompas3d-mcp.svg" alt="Kompas3D MCP"></a>
<nav class="main-nav" aria-label="{t("Меню", "Menu")}">{menu}</nav>
<div class="utilities"><nav class="languages" aria-label="{t("Язык", "Language")}">{language}</nav>
<a href="{self.repo}" class="github" aria-label="GitHub" title="GitHub">{GITHUB}</a></div>
</div></header>
<main class="wrap">{content}</main>
<footer class="wrap"><span>KompasMCP · {t("Бенчмарк", "Benchmark")}</span>
<a href="#method">{icon("book")}{method}</a><a href="{self.repo}">GitHub {icon("external")}</a></footer>
<section id="method" class="wrap explanation"><div class="section-head"><h2>{method}</h2>{close}</div>
{self.method()}</section>
<dialog id="modal" aria-label="{t("Просмотр", "Preview")}"></dialog>
</body></html>
"""


def render(lang, tasks, results, entries, findings, repo):
    site = Site(lang, tasks, results, entries, findings, repo)
    home = site.layout("index", site.t("Бенчмарк КОМПАС-3D", "KOMPAS-3D benchmark"), site.home())
    pages = {f"index.{lang}.html": home,
                   f"models.{lang}.html": site.layout("models", site.t("Модели ИИ", "AI models"), site.models())}
    if lang == "ru":
        pages["index.html"] = home
    for task in tasks:
        title = f"{site.title(task)} · {site.direction(task)}"
        pages[site.url(task)] = site.layout("task-" + escape(task["id"]), title, site.task(task))
    return pages
