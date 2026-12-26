#!/usr/bin/env python3
"""Порождает coverage/solid-v24/matrix.md и сверяет целостность каталога, матрицы и профилей.

Знаменатели считаются раздельно (plan §6), и это главное отличие от прежней версии:

* **метрика 1** — обязательные режимы и общие зависимости профиля выпуска
  (`release-profiles/*.json`), по его фиксированному составу;
* **метрика 2** — весь нормализованный каталог P6: строкой считается режим, а если режимов у
  операции нет — сама операция. Строки, которых нет в `matrix.json`, существуют и имеют честный
  `not_started`: «реализации нет» не требует живой пробы, но и не выпадает из знаменателя.

Отдельно показываются `runtime_verified` и `mcp_verified` уровня каталога: статус исследовательской
пробы не переносится на основной MCP автоматом.

Проверки: валидные JSON, уникальность id, известые статусы и действия, существование ссылок
каталога и профиля, опубликованность схемы, обоснование `not_applicable`, доказательство у каждого
`verified`, отсутствие разъезда между очередями каталога и матрицы.

Запуск: python scripts\\emit-coverage-matrix.py
"""
import collections
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
COVERAGE = os.path.join(ROOT, "coverage", "solid-v24")
PROFILE_DIR = os.path.join(COVERAGE, "release-profiles")
CATALOG_LEVELS = ("documented", "metadata_found", "runtime_verified", "mcp_implemented",
                  "mcp_verified")
MODE_CONTAINERS = ("modes", "variants", "copy_variants")

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass


def load(*parts):
    # `utf-8-sig`, а НЕ `utf-8`: файлы покрытия записаны с BOM (проектное соглашение), и обычный
    # `utf-8` оставляет BOM в первой строке — `json.load` падает на «Unexpected UTF-8 BOM». Дефект
    # был скрыт ровно до первой перезаписи файла из скрипта: пока BOM случайно совпадал с тем, что
    # ожидал парсер, чтение проходило. `utf-8-sig` снимает BOM, если он есть, и не мешает, если нет.
    with open(os.path.join(ROOT, *parts), encoding="utf-8-sig") as handle:
        return json.load(handle)


def catalog_counters(catalog):
    """The counters `meta.counters` claims, RECOMPUTED from the document itself.

    They were 99 operations and 146 modes while the document held 124 operations and 209
    modes/variants: the numbers had been written once and never recomputed, and the emitter fell back
    to them, so the published matrix printed a stale denominator. Recomputing here is what makes the
    counter unable to drift: the guard below refuses to emit when the file disagrees with itself.
    """
    operations = set()
    modes = set()
    for family in catalog.get("families") or []:
        for operation in family.get("operations") or []:
            if not isinstance(operation, dict) or not operation.get("id"):
                continue
            operations.add(operation["id"])
            for key in MODE_CONTAINERS:
                for index, item in enumerate(operation.get(key) or []):
                    if isinstance(item, dict) and item.get("id"):
                        modes.add(item["id"])
                    else:
                        # Строковый режим места в инвентаре не теряет: он всё равно в знаменателе.
                        modes.add(f"{operation['id']}.{key}[{index}]")
    return {"families": len(catalog.get("families") or []),
            "operations": len(operations),
            "modes_and_variants": len(modes)}


def counters_problems(catalog):
    """Disagreements between the counters written in the file and the recomputed ones."""
    declared = catalog.get("meta", {}).get("counters") or {}
    actual = catalog_counters(catalog)
    return [f"{key}: в файле {declared.get(key)}, пересчёт {value}"
            for key, value in actual.items()
            if declared.get(key) != value]


def fix_counters():
    """Rewrite `meta.counters` from the document. Not a hand edit: the number comes from the file."""
    path = os.path.join(COVERAGE, "catalog.json")
    with open(path, "rb") as handle:
        raw_bytes = handle.read()
    # BOM сохраняется: файлы покрытия записаны с ним (проектное соглашение), и запись без BOM
    # отличала бы весь файл, а не одно поле.
    bom = raw_bytes[:3] == b"\xef\xbb\xbf"
    raw = raw_bytes.decode("utf-8-sig")
    catalog = json.loads(raw)
    problems = counters_problems(catalog)
    if not problems:
        print("счётчики каталога согласованы, изменений нет")
        return 0
    before = dict(catalog["meta"]["counters"])
    catalog["meta"]["counters"] = {**before, **catalog_counters(catalog)}
    # `indent=1` - тот же отступ, что в файле: другой отступ переписал бы все 7 400 строк, и правка
    # одного поля выглядела бы как переписанный каталог.
    payload = json.dumps(catalog, ensure_ascii=False, indent=1) + "\n"
    if payload == raw:
        print("счётчики каталога согласованы, изменений нет")
        return 0
    with open(path, "w", encoding="utf-8-sig" if bom else "utf-8") as handle:
        handle.write(payload)
    print("счётчики каталога пересчитаны:")
    for item in problems:
        print("  -", item)
    print("было:", before)
    print("стало:", catalog["meta"]["counters"])
    return 0


def catalog_rows(catalog):
    """{row_id: (family, operation_id, name, level)} — режим, либо операция без режимов."""
    rows = collections.OrderedDict()
    for family in catalog["families"]:
        for op in family.get("operations") or []:
            modes = []
            for key in MODE_CONTAINERS:
                modes += [m for m in (op.get(key) or []) if isinstance(m, dict) and m.get("id")]
            if modes:
                for mode in modes:
                    rows[mode["id"]] = (family["id"], op["id"], mode.get("name"),
                                        mode.get("level") or op.get("level"))
            else:
                rows[op["id"]] = (family["id"], op["id"], op.get("name"), op.get("level"))
    return rows


def catalog_levels(catalog):
    """{id: level} for every operation and mode; a mode without a level inherits its operation's."""
    levels = {}
    for family in catalog.get("families") or []:
        for operation in family.get("operations") or []:
            if not isinstance(operation, dict) or not operation.get("id"):
                continue
            levels[operation["id"]] = operation.get("level")
            for key in MODE_CONTAINERS:
                for mode in operation.get(key) or []:
                    if isinstance(mode, dict) and mode.get("id"):
                        levels[mode["id"]] = mode.get("level") or operation.get("level")
    return levels


def level_problems(catalog, matrix):
    """INVARIANT: matrix catalog_level equals the catalog level; dep.* rows are not catalog records."""
    levels = catalog_levels(catalog)
    problems = []
    for row in matrix.get("rows") or []:
        row_id = row.get("operation_id")
        if not row_id or row_id.startswith("dep."):
            continue
        # A row without a declared level has nothing to compare; absence is not a mismatch.
        if row.get("catalog_level") is None or row_id not in levels:
            continue
        catalog_level = levels[row_id]
        if row.get("catalog_level") != catalog_level:
            problems.append(
                f"{row_id}: уровень матрицы {row.get('catalog_level')!r}, уровень каталога "
                f"{catalog_level!r} — расхождение")
    return problems


NO_ROUTE_DOC = os.path.join(ROOT, "docs", "decisions", "part-ops.md")


def no_route_ids(text):
    """Row ids under the #no-route anchor of the decision doc, or None when the anchor is absent."""
    marker = '<a id="no-route"></a>'
    if marker not in text:
        return None
    section = text.split(marker, 1)[1]
    next_heading = re.search(r"\n## ", section)
    if next_heading:
        section = section[:next_heading.start()]
    ids = []
    for line in section.splitlines():
        match = re.match(r"\|\s*`([^`]+)`\s*\|", line)
        if match:
            ids.append(match.group(1))
    return ids


def metric2_route_counts(row_ids, no_route):
    """Rows with and without a documented software route: the full count and the route count."""
    known = set(row_ids)
    excluded = []
    unknown = []
    seen = set()
    for row_id in no_route:
        if row_id in seen:
            continue
        seen.add(row_id)
        (excluded if row_id in known else unknown).append(row_id)
    return {"total": len(known), "with_route": len(known) - len(excluded),
            "no_route": len(excluded), "excluded": excluded, "unknown": unknown}


TOOL_TOKEN = re.compile(r"kompas_[a-z0-9_]+")
# INVARIANT: a mcp_verified operation does not open next_step with a probe or calibration request.
# A factual report followed by a narrow remaining area (class C) is allowed.
# History: docs/decisions/contracts.md#catalog-guards
PROBE_REQUEST = re.compile(
    r"^(?:OQ-[A-Za-z0-9-]+\s+)?(?:проба|пробы|пробу|пробой|калибровк)", re.IGNORECASE)


def support_level(value):
    """The declared level of a catalog `mcp_support` value; the dict form is read by `level` only."""
    if isinstance(value, dict):
        value = value.get("level")
    return value if isinstance(value, str) else ""


def support_tool_names(value):
    """Tool names a catalog `mcp_support` value names; notes are not tool declarations."""
    return set(TOOL_TOKEN.findall(support_level(value)))


def support_is_none(value):
    level = support_level(value).strip().lower()
    return not level or level.startswith("none")


def matrix_row_tools(row):
    """Tools a matrix row declares by schema name or by a route field."""
    names = set()

    def walk(item):
        if isinstance(item, dict):
            tool = item.get("tool")
            if isinstance(tool, str) and tool.startswith("kompas_"):
                names.add(tool)
            for inner in item.values():
                walk(inner)
        elif isinstance(item, list):
            for inner in item:
                walk(inner)

    for key, value in row.items():
        if key == "parameters_schema" or key.endswith("_schema") or key == "schemas":
            for item in value if isinstance(value, list) else [value]:
                if isinstance(item, str):
                    base = os.path.splitext(os.path.basename(item))[0]
                    if base.startswith("kompas_"):
                        names.add(base)
        if key.endswith("_route") or key == "adapter_route":
            if isinstance(value, str):
                names.update(TOOL_TOKEN.findall(value))
            else:
                walk(value)
    return names


def support_problems(catalog, matrix, schemas_dir):
    """INVARIANT: `mcp_support` does not deny support proved by a mode level or a matrix row."""
    published = {name[:-5] for name in os.listdir(schemas_dir)
                 if name.startswith("kompas_") and name.endswith(".json")}
    rows_by_id = {row.get("operation_id"): row for row in matrix.get("rows") or []}
    problems = []
    for family in catalog.get("families") or []:
        for operation in family.get("operations") or []:
            modes = []
            for key in MODE_CONTAINERS:
                modes += [mode for mode in (operation.get(key) or [])
                          if isinstance(mode, dict) and mode.get("id")]
            for node in modes or [operation]:
                row_id = node.get("id")
                value = node.get("mcp_support", operation.get("mcp_support"))
                level = support_level(value)
                for name in sorted(support_tool_names(value) - published):
                    problems.append(f"{row_id}: mcp_support называет неопубликованный инструмент {name}")
                if not support_is_none(value):
                    continue
                declared = str(node.get("level") or operation.get("level") or "")
                row = rows_by_id.get(row_id)
                tools = sorted(matrix_row_tools(row)) if row else []
                matrix_supported = bool(row) and any(
                    action == "verified" for action in (row.get("actions") or {}).values()) and bool(tools)
                if declared in ("mcp_verified", "mcp_implemented") or matrix_supported:
                    problems.append(
                        f"{row_id}: mcp_support={level or 'пусто'!r}, но поддержка подтверждена "
                        f"(уровень {declared or 'не назван'}"
                        + (f", матрица: {', '.join(tools)}" if matrix_supported else "") + ")")
    return problems


def next_step_problems(catalog):
    """INVARIANT: a mcp_verified operation does not ask for a probe as its next step."""
    problems = []
    for family in catalog.get("families") or []:
        for operation in family.get("operations") or []:
            if operation.get("level") != "mcp_verified":
                continue
            text = (operation.get("next_step") or "").strip()
            if PROBE_REQUEST.match(text):
                problems.append(
                    f"{operation.get('id')}: next_step операции уровня mcp_verified "
                    f"начинается с просьбы о пробе или калибровке: {text[:120]}")
    return problems


NEXT_STEP_ID = re.compile(
    r"(?<![\w./-])(?:"
    r"[A-Za-z][A-Za-z0-9]*(?:-[A-Za-z0-9]+)*(?:\.[A-Za-z0-9_]+)+\.\*"
    r"|[A-Za-z][A-Za-z0-9]*(?:-[A-Za-z0-9]+)*(?:\.[A-Za-z0-9_]+)+"
    r"|[A-Z][A-Za-z0-9]*(?:-[A-Za-z0-9]+)+\.\*"
    r"|[A-Z][A-Za-z0-9]*\.\*"
    r")(?![\w/.-])")


def next_step_matrix_problems(catalog, matrix):
    """INVARIANT: every row id named before "(matrix.json)" exists in matrix.json."""
    row_ids = {row.get("operation_id") for row in matrix.get("rows") or []}
    problems = []

    def nodes(family):
        yield family
        for operation in family.get("operations") or []:
            yield operation
            for key in MODE_CONTAINERS:
                for mode in operation.get(key) or []:
                    if isinstance(mode, dict):
                        yield mode

    for family in catalog.get("families") or []:
        for node in nodes(family):
            text = node.get("next_step") or ""
            for marker in re.finditer(r"\(matrix\.json", text):
                head = text[:marker.start()]
                cut = max(head.rfind(";"), head.rfind("\n"), head.rfind("("))
                segment = head[cut + 1:]
                for match in NEXT_STEP_ID.finditer(segment):
                    token = match.group(0)
                    if token.endswith(".*"):
                        prefix = token[:-1]
                        ok = any(row_id and row_id.startswith(prefix) for row_id in row_ids)
                    else:
                        ok = token in row_ids
                    if not ok:
                        problems.append(
                            f"{node.get('id')}: next_step называет строку {token}, "
                            f"которой нет в matrix.json")
    return problems


def self_test():
    """Checks the catalog guards on synthetic records; the repository data is not read."""
    import tempfile
    failures, checks = [], 0

    def check(ok, message):
        nonlocal checks
        checks += 1
        if not ok:
            failures.append(message)

    with tempfile.TemporaryDirectory() as tmp:
        with open(os.path.join(tmp, "kompas_known.json"), "w", encoding="utf-8") as handle:
            handle.write("{}")
        catalog = {"families": [{"id": "F", "operations": [
            {"id": "A", "level": "metadata_found", "mcp_support": "none", "modes": [
                {"id": "A.v", "level": "mcp_verified"},
                {"id": "A.r", "level": "metadata_found"}]},
            {"id": "B", "level": "metadata_found", "mcp_support": "none",
             "modes": [{"id": "B.v", "level": "metadata_found"}]},
            {"id": "C", "level": "metadata_found", "mcp_support": "none"},
            {"id": "D", "level": "mcp_verified", "mcp_support": "kompas_known"},
            {"id": "E", "level": "mcp_verified", "mcp_support": "kompas_missing"},
            {"id": "G", "level": "metadata_found",
             "mcp_support": {"level": "none", "notes": "kompas_known отсутствует"}},
        ]}]}
        matrix = {"rows": [
            {"operation_id": "B.v", "actions": {"create": "verified"},
             "parameters_schema": "schemas/kompas_known.json"}]}
        text = "\n".join(support_problems(catalog, matrix, tmp))
        check("A.v:" in text, "режим mcp_verified при mcp_support=none не найден")
        check("A.r:" not in text, "неподтверждённый режим ошибочно назван расхождением")
        check("B.v:" in text, "подтверждённая строка матрицы при mcp_support=none не найдена")
        check("C:" not in text and "D:" not in text and "G:" not in text,
              "подтверждённые записи ошибочно названы расхождением")
        check("E:" in text and "неопубликованный" in text,
              "неопубликованный инструмент в mcp_support не пойман")

        next_catalog = {"families": [{"id": "NF", "operations": [
            {"id": "BAD_PROBE", "level": "mcp_verified", "next_step": "проба: эталон"},
            {"id": "BAD_CALIB", "level": "mcp_verified",
             "next_step": "калибровка единиц пробой"},
            {"id": "BAD_OQ", "level": "mcp_verified", "next_step": "OQ-A1 проба: маршрут"},
            {"id": "GOOD_FACT", "level": "mcp_verified",
             "next_step": "Сделано: строка X (matrix.json); остаётся узкий режим"},
            {"id": "GOOD_CLOSED", "level": "mcp_verified",
             "next_step": "Режим закрыт строкой X (matrix.json)."},
            {"id": "OTHER_LEVEL", "level": "runtime_verified", "next_step": "проба: эталон"},
        ]}]}
        next_text = "\n".join(next_step_problems(next_catalog))
        check("BAD_PROBE:" in next_text and "BAD_CALIB:" in next_text
              and "BAD_OQ:" in next_text,
              "просьба о пробе/калибровке у mcp_verified операции не поймана")
        check("GOOD_FACT:" not in next_text and "GOOD_CLOSED:" not in next_text
              and "OTHER_LEVEL:" not in next_text,
              "факт с узким остатком или другой уровень ошибочно названы расхождением")

        matrix_catalog = {"families": [{"id": "MF", "operations": [
            {"id": "GOOD_INLINE", "level": "metadata_found",
             "next_step": "Строка X.real (matrix.json); X.other не в строке."},
            {"id": "GOOD_WILDCARD", "level": "metadata_found",
             "next_step": "Строки X.* (matrix.json)."},
            {"id": "BAD_INLINE", "level": "metadata_found",
             "next_step": "Строка X.missing (matrix.json)."},
            {"id": "BAD_WILDCARD", "level": "metadata_found",
             "next_step": "Строки Y.* (matrix.json)."},
            {"id": "GOOD_WILDCARD_DEEPER", "level": "metadata_found",
             "next_step": "Строки X.real.* (matrix.json)."},
        ]}]}
        matrix_rows = {"rows": [{"operation_id": "X.real"},
                                {"operation_id": "X.real.deep"}]}
        matrix_text = "\n".join(next_step_matrix_problems(matrix_catalog, matrix_rows))
        check("BAD_INLINE:" in matrix_text and "BAD_WILDCARD:" in matrix_text,
              "next_step со строкой, которой нет в matrix.json, не пойман")
        check("GOOD_INLINE:" not in matrix_text and "GOOD_WILDCARD:" not in matrix_text
              and "GOOD_WILDCARD_DEEPER:" not in matrix_text,
              "существующая строка или шаблон X.* ошибочно названы расхождением")

        level_catalog = {"families": [{"id": "LF", "operations": [
            {"id": "L.equal", "level": "mcp_verified"},
            {"id": "L.parent", "level": "metadata_found",
             "modes": [{"id": "L.high", "level": "metadata_found"}],
             "copy_variants": [{"id": "L.variant", "level": "mcp_verified"}]},
        ]}]}
        level_matrix = {"rows": [
            {"operation_id": "L.high", "catalog_level": "mcp_verified"},
            {"operation_id": "L.variant", "catalog_level": "mcp_implemented"},
            {"operation_id": "L.equal", "catalog_level": "mcp_verified"},
            {"operation_id": "L.absent", "catalog_level": "mcp_verified"},
            {"operation_id": "dep.guard", "catalog_level": "mcp_verified"},
        ]}
        level_text = "\n".join(level_problems(level_catalog, level_matrix))
        check("L.high:" in level_text and "mcp_verified" in level_text
              and "metadata_found" in level_text,
              "завышенный уровень режима не назван с обоими уровнями")
        check("L.variant:" in level_text and "mcp_implemented" in level_text
              and "mcp_verified" in level_text,
              "заниженный уровень варианта не назван с обоими уровнями")
        check("L.equal:" not in level_text and "L.absent:" not in level_text
              and "dep.guard:" not in level_text,
              "равный уровень, строка вне каталога или dep.* ошибочно названы расхождением")

    route_text = ('## <a id="no-route"></a>Список\n\n'
                  '| Идентификатор строки | Причина |\n|---|---|\n'
                  '| `R.a` | маршрута нет |\n\n'
                  '## <a id="matrix-errors"></a>Другое\n\n'
                  '| `R.unknown` | это уже не список |\n')
    route_ids = no_route_ids(route_text)
    check(route_ids == ["R.a"], "строки безмаршрутных операций разобраны неверно: %r" % route_ids)
    counts = metric2_route_counts({"R.a": {}, "R.b.v": {}}, route_ids or [])
    check(counts["total"] == 2 and counts["with_route"] == 1 and counts["no_route"] == 1,
          "вычитание безмаршрутных строк неверно: %r" % counts)
    unknown_counts = metric2_route_counts({"R.a": {}, "R.b.v": {}}, ["R.a", "R.unknown"])
    check(unknown_counts["unknown"] == ["R.unknown"],
          "неизвестная безмаршрутная строка не названа: %r" % unknown_counts)
    check(no_route_ids("## текст без якоря") is None,
          "отсутствие якоря no-route не названо")

    print(f"самопроверка: проверок {checks}, провалов {len(failures)}")
    for item in failures:
        print("  -", item)
    return 1 if failures else 0


def main():
    if "--fix-counters" in sys.argv:
        # Явный режим правки: число берётся из САМОГО документа, а не вписывается рукой.
        return fix_counters()
    if "--check-counters" in sys.argv:
        problems = counters_problems(load("coverage", "solid-v24", "catalog.json"))
        for item in problems:
            print("  -", item)
        print("счётчики каталога:", "РАСХОДЯТСЯ" if problems else "согласованы")
        return 1 if problems else 0
    problems = []
    catalog = load("coverage", "solid-v24", "catalog.json")
    # Страж ПЕРЕД выгрузкой: счётчик, записанный в файле, попадает в метрику `matrix.md`, и
    # расхождение с самим документом печатало бы устаревший знаменатель молча.
    problems += [f"счётчики каталога {item}" for item in counters_problems(catalog)]
    matrix = load("coverage", "solid-v24", "matrix.json")
    try:
        with open(NO_ROUTE_DOC, encoding="utf-8-sig") as handle:
            no_route = no_route_ids(handle.read())
    except OSError as error:
        no_route = None
        problems.append(f"docs/decisions/part-ops.md не прочитан: {error}")
    if no_route is None:
        if not any("part-ops.md" in item for item in problems):
            problems.append("docs/decisions/part-ops.md: нет раздела #no-route")
        no_route = []
    problems += support_problems(catalog, matrix, os.path.join(ROOT, "schemas"))
    problems += next_step_problems(catalog)
    problems += next_step_matrix_problems(catalog, matrix)
    problems += level_problems(catalog, matrix)
    profiles = collections.OrderedDict()
    if os.path.isdir(PROFILE_DIR):
        for name in sorted(os.listdir(PROFILE_DIR)):
            if name.endswith(".json"):
                profile = load("coverage", "solid-v24", "release-profiles", name)
                profiles[profile["meta"]["profile_id"]] = profile

    meta = matrix["meta"]
    actions = meta["actions"]
    statuses = set(meta["statuses"])
    families = {f["id"] for f in catalog["families"]}
    rows_index = catalog_rows(catalog)
    operation_ids = {op["id"] for f in catalog["families"] for op in (f.get("operations") or [])}
    family_ids = families

    # --- строки матрицы -------------------------------------------------------------
    by_id = collections.OrderedDict()
    seen = set()
    for row in matrix["rows"]:
        rid = row["operation_id"]
        if rid in seen:
            problems.append(f"дубликат operation_id: {rid}")
        seen.add(rid)

        ref = row.get("catalog_ref")
        if ref and ref not in families:
            problems.append(f"{rid}: catalog_ref {ref} нет в catalog.json")

        kind = row.get("kind", "evidence")
        if kind in ("profile_mode", "profile_operation", "catalog_mode", "evidence_from_catalog"):
            if rid not in rows_index and rid not in operation_ids:
                problems.append(f"{rid}: строка {kind} ссылается на несуществующую запись каталога")
        elif kind == "common_dependency":
            if row.get("catalog_refs"):
                for dep_ref in row["catalog_refs"]:
                    if dep_ref not in family_ids and dep_ref not in rows_index \
                            and dep_ref not in operation_ids:
                        problems.append(f"{rid}: catalog_refs → {dep_ref} не найдено в каталоге")
        elif rid not in rows_index and rid not in operation_ids and kind != "aux_family":
            problems.append(f"{rid}: ни строка профиля, ни запись каталога — неизвестный тип строки")

        schema = row.get("parameters_schema")
        if schema and not os.path.exists(os.path.join(ROOT, schema.replace("/", os.sep))):
            problems.append(f"{rid}: схема не опубликована: {schema}")

        unknown = set(row["actions"]) - set(actions)
        if unknown:
            problems.append(f"{rid}: неизвестные действия {sorted(unknown)}")
        missing = set(actions) - set(row["actions"])
        if missing:
            problems.append(f"{rid}: действий не хватает: {sorted(missing)}")
        for name, status in row["actions"].items():
            if status not in statuses:
                problems.append(f"{rid}: недопустимый статус {name}={status}")
        na_reasons = row.get("not_applicable_reasons") or {}
        for name, status in row["actions"].items():
            if status == "not_applicable" and name not in na_reasons:
                problems.append(f"{rid}: not_applicable без обоснования: {name}")
        # verified без ссылки на доказательство — ровно та подмена, которую запрещает план.
        if any(v == "verified" for v in row["actions"].values()):
            if not (row.get("tests") or row.get("evidence")):
                problems.append(f"{rid}: verified без теста и без ссылки на доказательство")
        # ССЫЛКА НА ДОКАЗАТЕЛЬСТВО, КОТОРОГО НЕТ НА ДИСКЕ, — НЕ ДОКАЗАТЕЛЬСТВО. Прежняя редакция
        # довольствовалась НЕПУСТЫМ списком `evidence` и существование файла не проверяла: строка
        # могла сослаться на несуществующий артефакт и пройти. ИЗМЕРЕНО (R5 повторного
        # ревью): все шесть строк DRW ссылались на `docs/acceptance/drawings/drawings-acceptance.json`,
        # которого на диске не было, и объявляли действия `verified`. Это класс «молчание прибора —
        # тоже утверждение»: проверка того, что ПОЛЕ заполнено, выдавалась за проверку того, что
        # доказательство СУЩЕСТВУЕТ. Правило: каждая ссылка `evidence` обязана разрешаться в файл.
        #
        # ССЫЛКА БЫВАЕТ ДВУХ ВИДОВ, И ОБА ЗАКОННЫ: `путь#якорь` и `путь (пояснение)`. Первая
        # редакция сторожа резала только по `#`, поэтому запись с пояснением в скобках принималась
        # за путь целиком и падала НА СУЩЕСТВУЮЩЕМ файле — дефект ПРИБОРА, а не факт о данных
        # (эталон `4/tan`): `docs/acceptance/api7/b5-sweep-loft-shell.json (проба B5.2–B5.22…)`
        # лежит на диске, но сторож объявлял его битым. Путь отделяется от хвоста по ПЕРВОМУ из
        # `#` или пробела-скобки, и только если левая часть действительно является файлом.
        for ref in row.get("evidence") or []:
            path = ref.split("#", 1)[0]
            if " (" in path:
                path = path.split(" (", 1)[0]
            path = path.strip()
            if path and not os.path.exists(os.path.join(ROOT, path.replace("/", os.sep))):
                # Хвост мог быть якорем каталога без `#` — тогда битым считается только путь
                # целиком. Повторная попытка по полной строке исключает ложный отказ на записи
                # вида `путь (пояснение)`, где пояснение случайно совпало с именем файла.
                whole = ref.strip()
                if not os.path.exists(os.path.join(ROOT, whole.replace("/", os.sep))):
                    problems.append(f"{rid}: ссылка на доказательство не разрешается в файл: {ref}")
        # Уровень каталога не имеет права быть выше фактического состояния строки.
        # `mcp_verified`/`runtime_verified` означают «маршрут подтверждён приёмкой», но если в строке
        # ЕСТЬ заблокированное действие, строка заявляет о себе больше, чем измерено. Именно так
        # уровень `mcp_verified` уживался рядом с `edit = blocked_api`.
        # `mcp_implemented` — ниже: маршрут написан, подтверждения нет, поэтому он допустим.
        blocked = sorted(name for name, status in row["actions"].items()
                         if status.startswith("blocked_"))
        if blocked and row.get("catalog_level") in ("mcp_verified", "runtime_verified"):
            problems.append(
                f"{rid}: уровень каталога {row['catalog_level']} при заблокированных действиях "
                f"{blocked} — уровень не может быть выше фактического состояния строки")
        by_id[rid] = row

    # --- каталог целиком: строки по умолчанию ---------------------------------------
    complete = lambda r: all(v in ("verified", "not_applicable") for v in r["actions"].values())

    def synthesized(row_id, level):
        return {"operation_id": row_id, "kind": "catalog_row", "catalog_level": level,
                "actions": {a: "not_started" for a in actions}, "tests": [],
                "evidence": ["coverage/solid-v24/catalog.json"]}

    full_catalog = collections.OrderedDict()
    for row_id, (family, op_id, name, level) in rows_index.items():
        full_catalog[row_id] = by_id.get(row_id) or synthesized(row_id, level)
    extra_rows = [r for rid, r in by_id.items() if rid not in full_catalog]
    for row in extra_rows:
        full_catalog[row["operation_id"]] = row

    route_counts = metric2_route_counts(full_catalog, no_route)
    for unknown_row in route_counts["unknown"]:
        problems.append(
            f"список безмаршрутных операций называет строку, которой нет в каталоге: {unknown_row}")

    # --- инварианты очередей ---------------------------------------------------------
    covered = {row["catalog_ref"] for row in matrix["rows"] if row.get("catalog_ref")}
    pending = set(matrix.get("pending_families", []))
    missing_families = family_ids - covered - pending
    if missing_families:
        problems.append(f"семейства без строки матрицы и без явной очереди: {sorted(missing_families)}")
    unknown_pending = pending - family_ids
    if unknown_pending:
        problems.append(f"pending_families ссылается на неизвестные ID: {sorted(unknown_pending)}")
    derived_pending = {f["id"] for f in catalog["families"]} - covered
    if derived_pending != pending:
        problems.append("pending_families матрицы не равен множеству семейств без строк; "
                        f"разница: {sorted(derived_pending ^ pending)}")
    catalog_pending = set(catalog.get("families_pending_entry", {}).get("ids", []))
    overlap = catalog_pending & family_ids
    if overlap:
        problems.append(f"семейство одновременно раскрыто и в очереди каталога: {sorted(overlap)}")

    # --- метрика 1: профиль выпуска ---------------------------------------------------
    metric_profiles = collections.OrderedDict()
    for profile_id, profile in profiles.items():
        required = [m for m in profile.get("modes") or []
                    if m.get("priority") == "practical_required"]
        deps = profile.get("common_dependencies") or []
        closed_modes, open_modes = [], []
        for entry in required:
            row = by_id.get(entry["ref"])
            if row is not None and complete(row):
                closed_modes.append(entry["ref"])
            else:
                open_modes.append(entry["ref"])
        closed_deps, open_deps = [], []
        for dep in deps:
            row = by_id.get(dep["id"])
            if row is None:
                open_deps.append(dep["id"] + " (строки нет)")
                continue
            needed = dep.get("required_actions") or actions
            done = all(row["actions"].get(a) in ("verified", "not_applicable") for a in needed)
            (closed_deps if done else open_deps).append(dep["id"])
        per_queue = collections.OrderedDict()
        for entry in required:
            bucket = per_queue.setdefault(entry.get("queue") or "—", [0, 0])
            bucket[0] += 1
            if entry["ref"] in closed_modes:
                bucket[1] += 1
        total = len(required) + len(deps)
        done = len(closed_modes) + len(closed_deps)
        metric_profiles[profile_id] = {
            "profile_title": profile["meta"]["title"],
            "обязательных_режимов": len(required),
            "режимов_закрыто": len(closed_modes),
            "общих_зависимостей": len(deps),
            "зависимостей_закрыто": len(closed_deps),
            "профиль_закрыт": "да" if done == total else "нет",
            "готовность_процента": f"{done / total:.1%}" if total else "н/д",
            "по_очередям": {q: f"{c}/{n}" for q, (n, c) in sorted(per_queue.items())},
            "открытые_режимы": open_modes,
            "открытые_зависимости": open_deps,
        }

    # --- метрика 2: полный каталог ----------------------------------------------------
    per_status = collections.Counter()
    applicable_total = verified_total = 0
    closed_rows = 0
    started_rows = 0
    for row in full_catalog.values():
        for action in actions:
            status = row["actions"][action]
            per_status[status] += 1
            if status != "not_applicable":
                applicable_total += 1
                if status == "verified":
                    verified_total += 1
        if complete(row):
            closed_rows += 1
        if any(v != "not_started" for v in row["actions"].values()):
            started_rows += 1

    levels = collections.Counter()
    for family in catalog["families"]:
        levels[family.get("level")] += 1
    op_levels = collections.Counter()
    mode_levels = collections.Counter()
    for family in catalog["families"]:
        for op in family.get("operations") or []:
            op_levels[op.get("level")] += 1
            for key in MODE_CONTAINERS:
                for mode in op.get(key) or []:
                    if isinstance(mode, dict):
                        mode_levels[mode.get("level") or "не указан"] += 1

    # Порядок ключей = порядок разделов в matrix.md. Сводка метрики 1 идёт ПЕРВОЙ, отдельным
    # ключом `профиль <id>`; ключа-заголовка с тем же именем не существует намеренно — пустая
    # строка-заголовок оставляла в готовом файле раздел без содержимого.
    numbers = collections.OrderedDict()
    for profile_id, values in metric_profiles.items():
        numbers[f"профиль {profile_id}"] = values
    numbers.update({
        "Метрика 2 — полный нормализованный каталог P6": "",
        "строк_каталога": len(full_catalog),
        "строк_каталога_с_маршрутом": route_counts["with_route"],
        "строк_без_маршрута": route_counts["no_route"],
        "строк_полностью_закрыто": closed_rows,
        "строк_с_каким_либо_прогрессом": started_rows,
        "семейств_в_каталоге": len(catalog["families"]),
        "семейств_без_строк": len(pending),
        "операций": catalog["meta"].get("counters", {}).get("operations", len(operation_ids)),
        "режимов_и_вариантов": catalog["meta"].get("counters", {}).get("modes_and_variants",
                                                                       len(rows_index)),
        "применимых_действий": applicable_total,
        "действий_verified": verified_total,
        "покрытие_действий": (f"{verified_total / applicable_total:.1%}"
                             if applicable_total else "н/д"),
        "распределение_статусов": dict(per_status),
        "уровни_каталога_операций": dict(op_levels),
        "уровни_каталога_режимов": dict(mode_levels),
        "осторожно": "проценты двух метрик не сводятся к одному числу; доля verified-действий — "
                     "по строкам каталога, а прогресс выпуска — по фиксированному составу профиля. "
                     "«начато» не означает «пригодно»",
    })

    warnings = []
    for row_id, row in full_catalog.items():
        # Наследовать можно только статус MCP: runtime_verified — это проба, у неё свой артефакт,
        # и отсутствие закрытой строки матрицы здесь ожиданием не является.
        if row.get("kind") == "catalog_row" and row.get("catalog_level") in \
                ("mcp_implemented", "mcp_verified"):
            warnings.append(f"{row_id}: уровень каталога {row['catalog_level']}, а в матрице "
                            f"not_started — маршрут MCP заявлен, но строка приёмки по нему "
                            f"не развёрнута")

    write_markdown(matrix, profiles, full_catalog, rows_index, numbers, warnings, pending)

    print("строк каталога:", len(full_catalog), "; строк матрицы с доказательством:",
          len(matrix["rows"]))
    print(f"метрика 2 без безмаршрутных: {route_counts['with_route']} из {route_counts['total']} "
          f"(безмаршрутных строк: {route_counts['no_route']})")
    for key, value in numbers.items():
        print(f"  {key}: {value}")
    if warnings:
        print("\nРАСХОЖДЕНИЯ КАТАЛОГ↔МАТРИЦА (не блокирующие):")
        for item in warnings:
            print("  -", item)
    if problems:
        print("\nНАРУШЕНИЯ ЦЕЛОСТНОСТИ:")
        for item in problems:
            print("  -", item)
        return 1
    print("\nцелостность: OK")
    return 0


def short_cell(status):
    return {"not_started": "—", "research": "исслед", "implemented": "код",
            "verified": "OK", "blocked_api": "b-api", "blocked_license": "b-лиц",
            "blocked_version": "b-верс", "not_applicable": "н/п"}.get(status, status)


# A build is written as `major.minor.release.build`; `target_environment` carries it inside prose
# ("КОМПАС-3D v24. x64"), so the number is extracted instead of being duplicated in the header.
VERSION_RE = re.compile(r"\d+\.\d+\.\d+\.\d+")


def profile_build(profile):
    """The KOMPAS build this profile's evidence was taken on, or None when it names no build."""
    meta = profile.get("meta") or {}
    if meta.get("target_build"):
        return str(meta["target_build"])
    found = VERSION_RE.search(str(meta.get("target_environment") or ""))
    return found.group(0) if found else None


def evidence_build_line(matrix, profiles):
    """The header line naming the build(s) the evidence was taken on - read from the files.

    INVARIANT: the matrix names the version of its own evidence and does not claim a single supported
    version: the capability matrix is evidence, and the product serves both v24 and v25. Roles stay
    apart - the build comes from `meta.target_build`/`meta.target_environment`, never from a literal
    here, so a profile re-taken on another build moves the number with it.
    History: docs/decisions/kompas-v25.md#probes-and-matrix
    """
    matrix_build = str((matrix.get("meta") or {}).get("target_build") or "") or None
    per_build = collections.OrderedDict()
    unnamed = []
    for profile_id, profile in profiles.items():
        build = profile_build(profile)
        if build is None:
            unnamed.append(profile_id)
            continue
        per_build.setdefault(build, []).append(profile_id)
    named = ", ".join(f"`{build}` — профилей {len(ids)} из {len(profiles)}"
                      for build, ids in sorted(per_build.items()))
    lines = ["> Версия КОМПАС, на которой сняты доказательства: " + (named or "НЕ НАЗВАНА ни одним "
             "профилем выпуска — это пробел записи, а не отсутствие версии"),
             "> `matrix.json` → `meta.target_build`: " + (f"`{matrix_build}`" if matrix_build
                                                          else "НЕ НАЗВАН"),
             "> Версия — свойство сборки, на которой снято доказательство, а не единственная "
             "поддерживаемая: продукт обслуживает v24 и v25, а прогон на другой версии называется "
             "в отчёте приёмки."]
    if unnamed:
        lines.append("> Профили без названной сборки: "
                     + ", ".join(f"`{profile_id}`" for profile_id in sorted(unnamed)) + ".")
    return "\n".join(lines)


def write_markdown(matrix, profiles, full_catalog, rows_index, numbers, warnings, pending):
    actions = matrix["meta"]["actions"]
    action_head = {
        "discover": "поиск", "create": "созд", "read": "чтен", "edit": "правк",
        "rebuild": "перестр", "save_reopen": "reopen", "suppress_restore": "подавл",
        "delete_dependencies": "удал", "negative_tests": "отказ",
        "geometry_validation": "геом",
    }
    missing_heads = [a for a in actions if a not in action_head]
    if missing_heads:
        raise SystemExit(f"матрица содержит действия без короткой подписи: {missing_heads}")

    out = ["# Матрица покрытия твердотельных операций", "",
           "> Файл порождён: `coverage/solid-v24/catalog.json` + `matrix.json` + "
           "`release-profiles/*.json` → `python scripts\\emit-coverage-matrix.py`.",
           "> Вручную не правится. Строка = режим (а если режимов нет — операция) в контексте.",
           "> Строки, которых нет в `matrix.json`, существуют как `not_started`: отсутствие "
           "реализации не требует живой пробы, но остаётся в знаменателе.",
           evidence_build_line(matrix, profiles), "",
           "## Метрики", "",
           "Числа двух метрик не сводятся к одному проценту (план §6). Ноль показывается нулём: "
           "закрытая возможность не отличается от незакрытой по громкости печати.", ""]
    # Заголовок метрики 1 печатается здесь, а не пустым ключом `numbers`: иначе порядок разделов
    # зависел бы от того, что сводка профиля кладётся в словарь раньше счётчиков каталога.
    # Признак наличия сводки — сам ключ `профиль <id>`, который кладёт `main`.
    if any(isinstance(v, dict) and "profile_title" in v for v in numbers.values()):
        out += ["", "## Метрика 1 — обязательные режимы профиля выпуска", ""]
    for key, value in numbers.items():
        if value == "":
            out += ["", f"### {key}", ""]
            continue
        if isinstance(value, dict) and "profile_title" in value:
            out += ["", f"### {key} — {value['profile_title']}", ""]
            for sub, sub_value in value.items():
                if sub == "profile_title":
                    continue
                if isinstance(sub_value, list) and sub_value:
                    out.append(f"- **{sub}:**")
                    out += [f"  - `{item}`" for item in sub_value]
                elif isinstance(sub_value, dict) and sub_value:
                    out.append(f"- **{sub}:** " + "; ".join(f"{k} {v}"
                                                            for k, v in sub_value.items()))
                else:
                    out.append(f"- **{sub}:** {sub_value}")
            continue
        out.append(f"- **{key}:** {value}")

    head = ("| режим/операция | семья | приоритет | очередь | уровень каталога | "
            + " | ".join(action_head[a] for a in actions) + " | проверки |")
    rule = "|---|---|---|---|---|" + "---|" * len(actions) + "|---|"

    for profile_id, profile in profiles.items():
        required = [m for m in profile.get("modes") or []
                    if m.get("priority") == "practical_required"]
        if not required:
            continue
        out += ["", f"## Метрика 1 — обязательные режимы профиля `{profile_id}`", "", head, rule]
        for entry in required:
            row = full_catalog.get(entry["ref"]) or {}
            cells = " | ".join(short_cell((row.get("actions") or {}).get(a, "not_started"))
                              for a in actions)
            out.append(f"| `{entry['ref']}` | {entry.get('family')} | {entry.get('priority')} | "
                       f"{entry.get('queue')} | {row.get('catalog_level') or entry.get('current_level')} "
                       f"| {cells} | {', '.join(row.get('tests') or []) or '—'} |")
        out += ["", f"### Общие зависимости профиля `{profile_id}`", "",
                "| зависимость | закрыто | приоритетные действия | проверки |",
                "|---|---|---|---|"]
        for dep in profile.get("common_dependencies") or []:
            row = full_catalog.get(dep["id"]) or {}
            done = bool(row) and all((row.get("actions") or {}).get(a)
                                     in ("verified", "not_applicable")
                                     for a in (dep.get("required_actions") or actions))
            out.append(f"| `{dep['id']}` | {'да' if done else 'нет'} | "
                       f"{', '.join(dep.get('required_actions') or [])} | "
                       f"{', '.join(row.get('tests') or []) or '—'} |")

    out += ["", "## Метрика 2 — весь нормализованный каталог", "",
            "Отложенные операции остаются видимыми: `later` и `next` не удаляются из матрицы, "
            "когда считается прогресс выпуска.", "", head, rule]
    priority_by_ref = {}
    for profile in profiles.values():
        for entry in profile.get("modes") or []:
            priority_by_ref[entry["ref"]] = (entry.get("priority"), entry.get("queue"),
                                             profile["meta"]["profile_id"])
    for row_id, row in full_catalog.items():
        family, op_id, name, level = rows_index.get(row_id, (row.get("catalog_ref"), "", "", ""))
        priority, queue, _profile = priority_by_ref.get(row_id, (None, None, None))
        row_priority = row.get("priority") or priority or "later"
        row_queue = row.get("queue") or queue or "—"
        cells = " | ".join(short_cell(row["actions"].get(a, "not_started")) for a in actions)
        mark = "" if row_id in rows_index else " *(вне каталога)*"
        out.append(f"| `{row_id}`{mark} | {family or '—'} | {row_priority} | {row_queue} | "
                   f"{row.get('catalog_level') or level or '—'} | {cells} | "
                   f"{', '.join(row.get('tests') or []) or '—'} |")

    out += ["", "## Ограничения и незакрытое", ""]
    out += ["Строка помечается «закрыт», только когда все её применимые действия `verified` "
            "(или `not_applicable` с обоснованием). Ограничения закрытой строки остаются "
            "обязательными к прочтению: они задают измеренную границу действия, а не отменяют "
            "закрытие. Ограничение и незакрытость — разные вещи.", ""]
    # Заблокированные действия печатаются ОТДЕЛЬНЫМ разделом: `blocked_api` в таблице показывает,
    # что строка открыта, но не показывает, ПОЧЕМУ. Без причины «b-api» неотличимо от «не успели»,
    # а это ровно та подмена, которую запрещает правило закрытия.
    blocked_rows = [(rid, row) for rid, row in full_catalog.items()
                    if any(str(v).startswith("blocked_") for v in (row.get("actions") or {}).values())]
    if blocked_rows:
        out += ["", "## Заблокированные действия (строки открыты, и вот чем)", "",
                "Причина названа ПОИМЁННО для каждого действия. Отказ ядра — это измеренный факт, "
                "но он НЕ закрывает положительное действие: строка остаётся открытой.", ""]
        for rid, row in blocked_rows:
            reasons = row.get("blocked_reasons") or {}
            for name, status in (row.get("actions") or {}).items():
                if not str(status).startswith("blocked_"):
                    continue
                reason = reasons.get(name)
                out.append(f"- `{rid}` / **{name}** = `{status}`")
                out.append(f"  - {reason}" if reason
                           else "  - ПРИЧИНА НЕ ЗАПИСАНА — это дефект записи, а не «нет причин»")

    for row_id, row in full_catalog.items():
        limitations = row.get("limitations") or []
        if limitations:
            # То же правило закрытия, что и у метрики (см. `complete` рядом с каталогом):
            # «ограничение есть» != «строка не закрыта».
            # Локаль названа `row_actions`: прежнее имя `actions` затирало список действий из
            # `matrix["meta"]`, и следующая правка, читающая `actions` после этого цикла, молча
            # получила бы словарь одной строки вместо десяти имён.
            row_actions = row.get("actions") or {}
            closed = bool(row_actions) and all(v in ("verified", "not_applicable")
                                              for v in row_actions.values())
            out.append(f"- `{row_id}` — {'закрыт целиком' if closed else 'не закрыт'}")
            out.extend(f"  - {item}" for item in limitations)

    if warnings:
        out += ["", "## Расхождения каталога и матрицы (не блокирующие)", "",
                "Уровень доказательства в каталоге и статус строки матрицы — разные вещи: "
                "проба или написанный код не делают режим закрытым в матрице.", ""]
        out += [f"- {item}" for item in warnings]

    out += ["", "## Семьи без строк матрицы (инвентаризация не завершена)", "",
            ", ".join(f"`{i}`" for i in matrix.get("pending_families", [])) or "—", "",
            "Полнота инвентаризации не является полнотой реализации (docs/05 §8), а закрытый "
            "профиль не является полным P6 (план §1).", ""]

    with open(os.path.join(COVERAGE, "matrix.md"), "w", encoding="utf-8", newline="\n") as handle:
        handle.write("\n".join(out))


if __name__ == "__main__":
    sys.exit(self_test() if "--self-test" in sys.argv else main())
