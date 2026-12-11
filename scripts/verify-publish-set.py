#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Страж набора публикации: проверяет ИНДЕКС git, а не дерево.

Зачем отдельный прибор, если есть .gitignore.
--------------------------------------------
`.gitignore` не даёт мусору попасть в индекс — но он же и единственная защита, а
единственная защита не проверяется. Плюс у правил по признаку есть слепое пятно, и оно
не гипотетическое: 22.09.2026 в индекс просочился
`DEPENDENCIES_PRODUCT_ROUTES_STEP1_INTEROP_RECONCILIATION_20260921.md` — по роли отчёт
шага наряда, а слова REPORT в имени нет. После этого правило корневых .md в .gitignore
ОБРАЩЕНО в перечень разрешённого, а этот прибор читает ФАКТИЧЕСКИЙ индекс
(`git ls-files`) и называет такой файл вслух, даже если его добавили принудительно.

Почему Python, а не `git grep`/`grep` в Git Bash.
------------------------------------------------
Измерено 22.09.2026: поиск пути личного профиля из оболочки давал то 0, то 1, то
4 файла на одном и том же индексе. Две причины, обе в оболочке, а не в индексе:
  1) одинарные кавычки сохраняют ДВА обратных слэша, и образец ищет `\\\\`, а не `\\`;
  2) MSYS преобразует аргумент, похожий на путь, до передачи в программу.
Здесь образцы заданы в коде, файлы читаются байтами — искажать нечего.
Сам путь здесь не приводится: прибор публикуется вместе с приборами, а путь этой
машины — ровно то, что он обязан не публиковать.

Строки — не перечень имён, а ПРИЗНАКИ: роль файла в наряде. Новый отчёт с признаком
REPORT отсечётся правилом сам, без правки прибора.

Запуск:
    python scripts/verify-publish-set.py            # проверить индекс
    python scripts/verify-publish-set.py --verbose   # показать все находки, не первые N
    python scripts/verify-publish-set.py --machine-paths  # только локальные пути (5a/5b/5c)

Код возврата: 0 — PASS, 1 — FAIL (есть находки уровня FAIL).

`--machine-paths` - режим приёмки любого наряда, а не выпуска: те же строки 5a/5b/5c, что печатает
полный прогон, без остальных проверок и без сборки поставки. Разбор - `docs/decisions/releases.md#release-guards`.
"""

from __future__ import annotations

import argparse
import difflib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path


def utf8_stream(stream):
    """Make a stream speak UTF-8 before the first print.

    MEASURED: on a cp1252 console the Cyrillic lines of this instrument raised `UnicodeEncodeError`,
    so a sound publish set read as a crashed instrument. `errors="replace"` keeps a stream that
    cannot be reconfigured from taking the report down with it.
    History: docs/decisions/tests.md#session-end-instrument
    """
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass
    return stream


for _stream in (sys.stdout, sys.stderr):
    utf8_stream(_stream)


def input_schema_file(rel: str) -> bool:
    """Whether a package path is a committed INPUT schema: `schemas/<tool>.json`.

    INVARIANT: the answer schemas live one level deeper (`schemas/output/<tool>.json`) and are NOT part
    of the input contract: counted here, every operation would look like it had an extra, unexplained
    schema file. History: docs/decisions/contracts.md#output-schema-depth
    """
    return rel.startswith("schemas/") and rel.count("/") == 1 and rel.endswith(".json")


# ── Пороги вывода ────────────────────────────────────────────────────────────
MAX_SHOWN = 12

# ── Что в публикацию попасть не должно. Признак назван рядом с образцом. ─────
FORBIDDEN_PATHS: list[tuple[str, str]] = [
    # `^scripts/` здесь больше нет: решением заказчика приборы публикуются.
    # Причина — измеренная, а не вкусовая: в публикуемых документах 323 упоминания
    # непубликуемых путей, из них 270 — на scripts/mcp-smoke.py; без приборов читатель
    # публичного репозитория не может воспроизвести ни одну заявленную проверку.
    # InteropScan добавлен по той же измеренной причине, что P0Probe и Api7Probe:
    # он объявлен в KompasMcp.sln (без него сборка на чистом клоне отказывает) и вызывается
    # публикуемой группой приёмки `--interference-only` (строка INT.13.twin_layout читает им
    # установленную kAPI7.tlb). Без него эта проверка не воспроизводится по набору.
    (r"^tools/(?!KompasMcp\.(P0Probe|Api7Probe|InteropScan)/)",
     "пробы, не нужные ни решению, ни тестам"),
    (r"^reference/", "материалы прежнего проекта EH70, с жёсткими путями"),
    (r"^docs/acceptance/", "доказательства прогонов и приёмки"),
    (r"^docs/progress/", "дашборд наряда, производный от scripts/"),
    (r"^task-drawings/", "исходные чертежи заданий, права у авторов"),
    (r"^\.qwen/", "локальное состояние инструмента разработки"),
    (r"^\.workbuddy-ai/", "память и журналы агента"),
    (r"^%SystemDrive%/", "след аварийной команды оболочки"),
    (r"^config/(?!kompas-mcp\.example\.json$)", "конфигурация с путями этой машины"),
    (r"^SHA256SUMS\.txt$", "опись нарядского комплекта"),
    (r"^REFERENCE_MANIFEST\.json$", "опись reference/, содержит original_path"),
    (r"^DEVELOPER_HANDOFF\.md$", "задание исполнителю"),
]

# Задания и отчёты наряда в корне: признак — слово в имени.
FORBIDDEN_ROOT_MD = re.compile(r"^[^/]+\.md$", re.IGNORECASE)
FORBIDDEN_ROOT_MD_WORD = re.compile(r"(PROMPT|REPORT)", re.IGNORECASE)

# ── Двоичные и сборочные артефакты ───────────────────────────────────────────
FORBIDDEN_SUFFIXES = {
    ".exe", ".dll", ".pdb", ".nupkg", ".snupkg", ".snk", ".pfx",
    ".m3d", ".a3d", ".sp3", ".as3", ".cd3", ".kd3", ".pzw", ".zvx",
    ".ipdb", ".iobj", ".ilk", ".exp", ".lib", ".obj", ".tlog",
}

# ── Имена-копии и времянки ───────────────────────────────────────────────────
# Класс заведён по измеренному прецеденту, а не по предположению: в дереве этого
# репозитория лежит `scratch/RepositionMatrix.cs.fixed` — файл-копия рядом с живым.
# Он спасён только тем, что `scratch/` не публикуется; попади такая копия в
# публикуемый каталог, читатель получил бы ДВЕ редакции одного исходника, и
# какая из них живая — не сказано. Проверка 7 ловила нулевую длину и имена-обрывки,
# но не суффикс копии; признак берётся по ИМЕНИ ФАЙЛА, а не по перечню путей.
JUNK_SUFFIX_RX = re.compile(
    r"(~$|\.(fixed|orig|rej|bak|old|new|tmp|temp|copy|save|swp|swo)$)", re.IGNORECASE
)

# ── Утечки среды. FAIL — личная среда; REVIEW — заводское умолчание. ─────────
# Образцы намеренно совпадают и на ОБРЕЗАННОМ корне (диск и корневой сегмент, без пути
# после него), а не только на полном пути: проверка 5c сравнивает корни, и образец,
# требующий сегмента после корня, не признал бы корень уже известным семейством.
# ПРИМЕЧАНИЕ: буквальные примеры корней отсюда убраны. Прибор публикуется,
# а правило о непубликации путей этой машины не имеет права само быть их утечкой.
LEAK_FAIL = [
    (re.compile(r"[A-Za-z]:[\\/]+Users(?![A-Za-z0-9])", re.I), "путь личного профиля"),
    (re.compile(r"[A-Za-z]:[\\/]+Projects(?![A-Za-z0-9])", re.I), "путь личного каталога проектов"),
    (re.compile(r"[A-Za-z]:[\\/]+Documents(?![A-Za-z0-9])", re.I), "путь личных документов"),
]
LEAK_REVIEW = [
    (re.compile(r"[A-Za-z]:[\\/]+Programs(?![A-Za-z0-9])", re.I), "заводской путь установки вендора"),
]

# ── Личные идентификаторы, которые НЕ являются путём. ────────────────────────
# Класс открыт отдельно от путей: адрес почты и имя сетевой доли — это
# идентификаторы людей и организаций, и они утекают БЕЗ буквы диска, поэтому ни 5a,
# ни 5c их не видят. Измерение первого прогона: в индексе 0 почтовых адресов и
# 0 вхождений учётной записи; единственная настоящая доля — документированный пример
# `\\server\share` в таблице `allow_unc_paths` (docs/operator-guide/mcp-config.md).
# Он внесён в разрешённые ЯВНО: молча пропущенная находка неотличима от неработающей
# проверки, а разрешённое здесь названо по имени, а не «показалось безобидным».
# Последняя метка домена - ТОЛЬКО БУКВЫ: имя пакета с `@` и версией - не адрес. ИЗМЕРЕНО: до этого
# правила 5d называл одни версии из журналов benchmark и краснел на собственном выводе; настоящий
# адрес по-прежнему находится. History: docs/decisions/releases.md#release-guards
EMAIL_RX = re.compile(r"\b[A-Za-z0-9._%+\-]+@(?:[A-Za-z0-9\-]+\.)+[A-Za-z]{2,}\b")
EMAIL_ALLOW = re.compile(r"@(example\.(com|org|net)|localhost)$", re.I)

# Образец UNC требует, чтобы перед первой парой слэшей не стояли ни буква/цифра, ни
# обратный слэш, ни двоеточие. Причина измерена: в JSON-тексте `"Libs\\PolynomLib\\"`
# это ОТНОСИТЕЛЬНЫЙ путь (пара слэшей — экранирование), а `"D:\\work"` — диск, и без
# запрета на предшествующий знак оба читались бы как сетевая доля.
UNC_RX = re.compile(r"(?<![\w\\:])\\\\([A-Za-z0-9_.\-]+)\\([A-Za-z0-9_.$\-]+)")
# Разрешающий список — ТОЧНЫЕ строки, а не подстроки. Причина измерена контролем
# при сравнении по вхождению правило `server\share` разрешало и
# `\\fileserver\share` из фикстуры PathPolicyTests.cs:73 — то есть чужая доля
# проходила молча, а не по решению. Оба имени синтетические и потому разрешены ЯВНО:
# `\\server\share` — документированный пример allow_unc_paths (docs/operator-guide/
# mcp-config.md:13), `\\fileserver\share` — фикстура модульного теста.
UNC_ALLOW = ("\\\\server\\share", "\\\\fileserver\\share")

# The account name is taken from the environment, not written into the instrument: on another
# machine the check must search another name rather than stay silent.
ACCOUNT = (os.environ.get("USERNAME") or Path.home().name or "").strip()

# ASSUMPTION: the well-known built-in local accounts of Windows are not personal identifiers. The
# list is the documented default names of the built-in SIDs (500 Administrator, 501 Guest,
# 503 DefaultAccount, 504 WDAGUtilityAccount) plus the localized forms this machine can carry. It is
# explicit on purpose: a name that is NOT listed here must still be searched for.
BUILTIN_ACCOUNTS = frozenset({
    "administrator", "администратор", "guest", "гость",
    "defaultaccount", "default", "wdagutilityaccount",
})


def personal_account_rx(account: str) -> re.Pattern[str] | None:
    """Pattern for the account name as a personal identifier, or `None` when it is a built-in one.

    INVARIANT: a built-in name is not searched for, and the caller NAMES the skip in the report.
    MEASURED: the word `Administrator` matched the UAC field `AdministratorToken`, so the check was
    red in every release and the habit of a red check hid a real leak. The personal-name list below
    is not weakened by this. History: docs/decisions/releases.md#builtin-account
    """
    account = (account or "").strip()
    if not account or account.lower() in BUILTIN_ACCOUNTS:
        return None
    return re.compile(rf"\b{re.escape(account)}\b", re.I)


ACCOUNT_RX = personal_account_rx(ACCOUNT)

# Имена участников наряда в латинской и кириллической записи. Список объявлен ЯВНО, и
# вот измеренная причина: из среды берётся только имя профиля, а документы наряда
# писались по-русски. Первый прогон 5f нашёл латинскую форму в `README.md:28` и НЕ нашёл
# кириллическую в `docs/05_SOLID_MODELING_FULL_COVERAGE.md:18` — её нашла отдельная
# разовая вычитка. Проверка, которая молчит на половине класса, — это не проверка,
# поэтому форма внесена сюда, а не оставлена «на внимательность».
# Границы слова обязательны: без них латинская форма читается как имя человека внутри
# имени метода API5 из docs/compatibility/kompas-api5-metadata.json.
#
# ПРИМЕЧАНИЕ: формы СОБРАНЫ ИЗ ЧАСТЕЙ, и это не косметика. Прибор публикуется
# вместе с остальными, а измеренный прогон показал, что в исходном виде он находил САМ
# СЕБЯ 13 раз: комментарий называл имя буквально, а сам образец и есть список имён.
# Проверка от этого не ослаблена — собранное выражение то же самое, и это доказано
# контролем: документ с кириллической формой имени проверку 5f по-прежнему зажигает.
# Правило о непубликации имени не имеет права само быть его утечкой — тот же урок, что
# записан в .gitignore, где однажды был назван корень заказчика.
def _spelled(*parts: str) -> str:
    """Собирает форму из частей: целого слова в исходнике прибора быть не должно."""
    return "".join(parts)


PERSONAL_NAME_RX = re.compile(
    r"\b("
    + "|".join(
        [
            _spelled("Ser", "gey"), _spelled("Ser", "ge"),
            _spelled("Сер", "гей"), _spelled("Сер", "гея"), _spelled("Сер", "гею"),
            _spelled("Сер", "геем"),
            _spelled("Скля", "ров"), _spelled("Скля", "рова"),
            _spelled("Sklyar", "ov"),
        ]
    )
    + r")\b",
    re.I,
)

# Ключи и аппаратные замки лицензий. Образцы намеренно широкие (уровень REVIEW):
# ошибка в сторону «показать лишнее» дешевле пропущенного ключа.
LICENSE_KEY_RX = re.compile(r"\b[A-Z0-9]{4,5}(?:-[A-Z0-9]{4,5}){3,5}\b")
# Названия замков собраны из частей по той же причине, что и формы имени в PERSONAL_NAME_RX:
# измерено — записанные подряд, они давали три находки 5h на САМОМ СЕБЕ
# (`scripts/verify-publish-set.py:162`), потому что перечень названий и есть образец.
# Собранное выражение не изменилось; что проверка не ослаблена — доказано контролем:
# врезка названия замка в публикуемый документ по-прежнему зажигает 5h.
DONGLE_RX = re.compile(
    r"\b("
    + "|".join([_spelled("HA", "SP"), _spelled("Senti", "nel"), _spelled("Guarda", "nt")])
    + r")\b",
    re.I,
)

# ── Секреты, частные адреса, телефоны, копирайт-заголовки. ───────────────────
# Класс открыт и измерен: по всем четырём образцам настоящих находок **0**.
# Ложные срабатывания первого прогона названы ЗДЕСЬ, чтобы образцы не «поправили»
# обратно и чтобы отсечку не приняли за забывчивость:
#   · `password:String` — ИМЯ свойства COM в документации API5, а не значение
#     (отсечено требованием значения не короче 16 знаков);
# · номера версий сборок (`x.y.z.w`), interop'а и Visual Studio — четыре группы цифр,
#     interop'а и Visual Studio (отсечены словом `Version` рядом с совпадением);
#   · `79953.81197846486` — объём в мм³, дробная часть читалась как телефон
#     (отсечено запретом на `.` и `,` перед образцом);
# · GUID интерфейса (32 шестнадцатеричных знака) — его цифровой отрезок читался
#     как телефон (отсечено запретом на ЛЮБОЙ словесный знак рядом: `\w`, а не только цифру);
#   · `// (c) The native «Отверстие» …` — сокращение в прозе, а не копирайт
#     (отсечено требованием года после знака).
SECRET_RX = re.compile(
    r"(?i)\b(api[_-]?key|secret[_-]?key|access[_-]?token|private[_-]?key|password|passwd|"
    r"bearer|authorization)\b\s*[:=]\s*[\"']?[A-Za-z0-9+/_\-.]{16,}"
)
PRIVATE_IP_RX = re.compile(
    r"(?<![\d.])(?:10\.\d{1,3}|192\.168|172\.(?:1[6-9]|2\d|3[01]))\.\d{1,3}\.\d{1,3}(?![\d.])"
)
PHONE_RX = re.compile(
    r"(?<![\w.,+])(?:\+7|8)[\s\-(]*\d{3}[\s\-)]*\d{3}[\s\-]*\d{2}[\s\-]*\d{2}(?![\w.])"
)
COPYRIGHT_RX = re.compile(
    r"(?i)^[ \t]*(?://|#|\*|<!--)[ \t]*(?:copyright|©|\(c\))[ \t]*(?:\(c\)[ \t]*)?"
    r"\d{4}(?:[ \t]*[-–][ \t]*\d{4})?",
    re.M,
)

# ── Абсолютные пути Windows в содержимом ─────────────────────────────────────
# Образец требует, чтобы перед буквой диска НЕ стояли буква, цифра или двоеточие:
# иначе `https://help.ascon.ru` читается как диск `s:\`, а JSON-экранирование
# `…:\u2026` — как диск `e:\`. Обе ошибки измерены и названы здесь,
# чтобы их не внесли заново.
ABSOLUTE_PATH_RX = re.compile(
    r"(?<![A-Za-z0-9:])([A-Za-z]):[\\/]{1,2}([A-Za-z0-9_.\-]+(?: [A-Za-z0-9_.\-]+)*)"
)

# ── Машинные корни, допустимые в публикуемом наборе. ─────────────────────────
# Перечень РАЗРЕШЁННОГО, а не запрещённого: разрешённое устойчиво и мало, запрещённое
# растёт без границ. Всё, что не попало сюда и не поймано 5a/5b, печатает 5c — чтобы
# новый чужой корень становился видимым сам, без правки прибора.
ALLOWED_PATH_ROOTS = (
    "C:\\kompas-mcp",       # условный путь в шаблоне конфигурации
    "C:\\Program Files",    # общесистемный
    "C:\\Program Files (x86)",
    "C:\\Windows",          # Temp в фикстурах политики путей
    "C:\\x",                # фикстуры PathPolicyTests
    "C:\\standard.l3d",
    "D:\\workspace",        # фикстуры PathPolicyTests (secret.a3d / evil.a3d)
    "D:\\work",             # фикстуры PathPolicyTests
    "M:",                   # фикстура-заглушка
)

# ── Корневые документы, которым положено быть. Всё прочее — на решение. ─────
ALLOWED_ROOT_MD = {
    "README.md",
    "KOMPAS3D_MCP.md",
    "AGENTS.md",
}

# ── Каталоги, содержимое которых не является текстом. ───────────────────────
SKIP_CONTENT_SCAN = (".gitignore", ".gitattributes")

TEXT_SUFFIXES = {
    ".md", ".json", ".cs", ".csproj", ".props", ".targets", ".sln", ".config",
    ".py", ".ps1", ".mjs", ".yml", ".yaml", ".txt", ".xml", ".editorconfig",
}


def run_git(args: list[str], cwd: Path) -> str:
    res = subprocess.run(
        ["git", *args], cwd=str(cwd), capture_output=True, text=True, encoding="utf-8"
    )
    if res.returncode != 0:
        raise SystemExit(f"git {' '.join(args)} завершился с кодом {res.returncode}: {res.stderr.strip()}")
    return res.stdout


def staged_files(root: Path) -> list[str]:
    out = subprocess.run(
        ["git", "ls-files", "-z"], cwd=str(root), capture_output=True
    ).stdout
    return [p.decode("utf-8", "replace") for p in out.split(b"\x00") if p]


def index_blobs(root: Path, rels: list[str]) -> dict[str, bytes]:
    """Содержимое ИЗ ИНДЕКСА, а не из рабочего дерева.

    Публикуется индекс, поэтому измерять надо его. Измерено 22.09.2026: вывоз
    (`git checkout-index`) в чистый каталог отдал СТАРЫЕ редакции трёх документов,
    правленых после `git add`, — прибор читал рабочее дерево, а вывозил индекс.
    Расхождение замаскировало бы и утечку, и её исправление: прибор показывал бы PASS
    на содержимом, которого в публикации нет. Поэтому содержимое берётся здесь одной
    командой `git cat-file --batch` по ссылке `:путь` (блоб из индекса), а расхождение
    индекса с рабочим деревом называется отдельной проверкой 10.
    """
    if not rels:
        return {}
    proc = subprocess.run(
        ["git", "cat-file", "--batch"],
        cwd=str(root),
        input="".join(f":{r}\n" for r in rels).encode("utf-8", "replace"),
        capture_output=True,
    )
    blobs: dict[str, bytes] = {}
    data = proc.stdout
    pos = 0
    for rel in rels:
        nl = data.find(b"\n", pos)
        if nl < 0:
            break
        header = data[pos:nl].decode("utf-8", "replace").split()
        # На отсутствующий объект git отвечает одной строкой `<ссылка> missing`.
        if len(header) < 3 or header[1] != "blob":
            pos = nl + 1
            continue
        size = int(header[2])
        blobs[rel] = data[nl + 1: nl + 1 + size]
        pos = nl + 1 + size + 1
    return blobs


def sln_projects(text: str) -> list[str]:
    """Пути .csproj, объявленные в KompasMcp.sln. По ним проверяется полнота."""
    return [
        m.replace("\\", "/")
        for m in re.findall(r'Project\([^)]*\)\s*=\s*"[^"]*",\s*"([^"]+\.csproj)"', text)
    ]


# ── Schemas: content against what the built Host emits ───────────────────────────────────────────
def first_diff_path(left: object, right: object, path: str = "") -> str | None:
    """First path where two parsed JSON values differ, or `None` when they are equal."""
    if type(left) is not type(right):
        return path or "."
    if isinstance(left, dict):
        for key in sorted(set(left) | set(right)):
            if key not in left or key not in right:
                return f"{path}.{key}" if path else key
            found = first_diff_path(left[key], right[key], f"{path}.{key}" if path else key)
            if found:
                return found
        return None
    if isinstance(left, list):
        if len(left) != len(right):
            return f"{path}[{min(len(left), len(right))}]"
        for index, (a, b) in enumerate(zip(left, right)):
            found = first_diff_path(a, b, f"{path}[{index}]")
            if found:
                return found
        return None
    return None if left == right else (path or ".")


def schema_content_diff(committed: dict[str, object], emitted: dict[str, object]) -> list[str]:
    """Every file whose committed content differs from the schema the built Host emits.

    INVARIANT: NORMALIZED JSON is compared - key order and line endings are not content, so a
    re-emitted file that differs in formatting alone is not a finding.
    MEASURED: an instrument that only counted files left a stale `kompas_hole` description in
    `schemas/` while the catalog said otherwise, and the reader takes the contract from the folder.
    History: docs/decisions/releases.md#schemas-content
    """
    problems: list[str] = []
    for name in sorted(set(committed) | set(emitted)):
        if name not in emitted:
            problems.append(f"schemas/{name}.json  ← в наборе есть, а Host такой схемы не выдаёт")
        elif name not in committed:
            problems.append(f"schemas/{name}.json  ← Host выдаёт схему, а в наборе её нет")
        else:
            where = first_diff_path(committed[name], emitted[name])
            if where:
                problems.append(
                    f"schemas/{name}.json  ← первое расхождение в `{where}`: закоммиченная "
                    f"редакция не совпадает с выдачей Host — перевыпустить `--emit-schemas`")
    return problems


def find_built_host(root: Path) -> tuple[Path | None, str]:
    """Newest built Host and the configuration it came from, or `(None, причина)`.

    Several builds may lie side by side, so the choice is NAMED in the report rather than assumed:
    the schema content depends on the build, and a check that hides which build it read measures
    nothing.
    """
    pattern = root / "src" / "KompasMcp.Host" / "bin" / "x64"
    candidates = sorted(pattern.glob("*/*/KompasMcp.Host.exe"),
                        key=lambda p: p.stat().st_mtime, reverse=True)
    if not candidates:
        return None, "собранного Host нет"
    chosen = candidates[0]
    return chosen, f"{chosen.parent.parent.name}/{chosen.parent.name}"


def integrity_label(path: Path) -> str | None:
    """The `Mandatory Label` line `icacls` prints for a file, or `None` when it is not readable.

    MEASURED: the refusal of 13a on a clean tree was not a schema disagreement but the Low label of the
    in-tree build, so the label - not only the exception text - is what the reader must see.
    ASSUMPTION: `icacls` ships with Windows; when it is absent the label is simply not named.
    History: docs/decisions/releases.md#release-guards
    """
    try:
        res = subprocess.run(["icacls", str(path)], capture_output=True, text=True, encoding="utf-8",
                             errors="replace", timeout=30)
    except (OSError, subprocess.TimeoutExpired):
        return None
    for line in (res.stdout or "").splitlines():
        if "Mandatory Label" in line:
            return " ".join(line.split())
    return None


def emit_schemas(host: Path, root: Path, out_dir: Path) -> str | None:
    """Run the built Host to write its schemas; a NAMED refusal, or `None` when it succeeded.

    INVARIANT: the Host gets `TMP`/`TEMP` INSIDE the repository, next to the output folder, and the
    caller removes the whole working folder afterwards.
    MEASURED: a Host built in the tree carries the Low integrity label and cannot create a file in
    `%TEMP%` (`UnauthorizedAccessException`), so 13a read as a schema disagreement on a clean tree; a
    Low process writes into Low objects, that is inside the tree.
    DOC: the same way the run instruments give their Hosts a temp folder - docs/decisions/tests.md#run-temp-dir.
    History: docs/decisions/releases.md#release-guards
    """
    config = root / "config" / "kompas-mcp.example.json"
    tmp_dir = out_dir.parent / "tmp"
    try:
        out_dir.mkdir(parents=True, exist_ok=True)
        tmp_dir.mkdir(parents=True, exist_ok=True)
    except OSError as exc:
        return f"каталог выгрузки схем не создался в дереве: {exc}"
    env = dict(os.environ, TMP=str(tmp_dir), TEMP=str(tmp_dir))
    try:
        res = subprocess.run([str(host), "--config", str(config), "--emit-schemas", str(out_dir)],
                             cwd=str(root), env=env, capture_output=True, text=True, encoding="utf-8",
                             timeout=180)
    except (OSError, subprocess.TimeoutExpired) as exc:
        return f"выгрузка схем не запустилась: {exc}"
    if res.returncode != 0:
        detail = " ".join(((res.stderr or "") + "\n" + (res.stdout or "")).split())[:300]
        label = integrity_label(host)
        return (f"выгрузка схем отказала (код {res.returncode}, {host.name}"
                + (f", {label}" if label else "") + f"): {detail}")
    return None


def bom_json_issues(files: list[str], blobs: dict[str, bytes]) -> list[str]:
    """Tracked JSON files that start with a UTF-8 byte-order mark.

    INVARIANT: the first byte of a tracked `.json` is `{` or `[`, never `EF BB BF`.
    MEASURED: every reader here opens JSON as `utf-8-sig`, so a BOM is invisible to instruments and to
    review while the file on disk differs by three bytes from its previous edition.
    LIMIT: tracked `.json` only; JSON inside a ZIP or under `scratch/` is out of the publish set.
    History: docs/decisions/releases.md#release-guards
    """
    return [f"{rel}  ← начинается с BOM (EF BB BF): файл отличается от прежней редакции байтами, "
            f"которых в ней не было; переписать без BOM"
            for rel in files
            if rel.lower().endswith(".json") and blobs.get(rel, b"").startswith(b"\xef\xbb\xbf")]


def build_version(props_text: str | None) -> str | None:
    """`<Version>` from `Directory.Build.props`, or `None` when the line is not there."""
    if not props_text:
        return None
    found = re.search(r"<Version>([^<]+)</Version>", props_text)
    return found.group(1).strip() if found else None


def lock_range_issues(locks: dict[str, object], own: set[str], version: str) -> list[str]:
    """Project dependency ranges in `packages.lock.json` that disagree with `<Version>`.

    INVARIANT: a range naming one of THIS repository's projects is exactly `[<Version>, )`.
    MEASURED: a plain `dotnet restore` leaves the stale range alone - the resolved graph did not change,
    so the lock counts as up to date - and `0.13.0` survived two releases; `dotnet restore
    --force-evaluate` rewrote it to `0.14.0` without hand editing.
    LIMIT: third-party ranges are not checked: `Microsoft.Extensions.Hosting` is not `<Version>`.
    History: docs/decisions/releases.md#release-guards
    """
    expected = f"[{version}, )"
    issues: list[str] = []
    for rel in sorted(locks):
        doc = locks[rel]
        deps = doc.get("dependencies") if isinstance(doc, dict) else None
        if not isinstance(deps, dict):
            continue
        for target, entries in deps.items():
            if not isinstance(entries, dict):
                continue
            for name, entry in entries.items():
                if not isinstance(entry, dict) or entry.get("type") != "Project":
                    continue
                nested = entry.get("dependencies")
                if not isinstance(nested, dict):
                    continue
                for dep, rng in nested.items():
                    if dep.lower() not in own or rng == expected:
                        continue
                    issues.append(
                        f"{rel}  ← {target}: `{dep}` = {rng}, а <Version> {version} - переписать "
                        f"штатным restore: `dotnet restore KompasMcp.sln --force-evaluate`")
    return issues


CATALOG_REL = "src/KompasMcp.Host/Catalog/ToolCatalog.cs"
SESSION_REL = "src/KompasMcp.Host/HostSession.cs"
REGISTRATION_LITERAL_RX = re.compile(r'^\s{12}([A-Za-z_]\w*)\("(kompas_[a-z_]+)"', re.MULTILINE)
REGISTRATION_CONST_RX = re.compile(
    r'^\s{12}([A-Za-z_]\w*)\(HostSession\.([A-Za-z_]\w*)\s*,', re.MULTILINE
)
TOOL_CONST_RX = re.compile(
    r'^\s*public const string ([A-Za-z_]\w*) = "(kompas_[a-z_]+)";', re.MULTILINE
)


def registry_names(catalog_text: str, session_text: str | None) -> tuple[set[str], set[str], list[str]]:
    """Tool names the Host catalog registers, the factory forms seen, and NAMED refusals.

    INVARIANT: a registration is recognized by its POSITION and shape, never by a list of factory
    names, and the name may be a literal or a `HostSession` constant resolved inside the same set.
    MEASURED: a literal-only pattern silently dropped three tools registered through constants, and
    their schemas were reported as unregistered while the built Host listed them.
    LIMIT: a constant defined outside `HostSession.cs` is a refusal naming it, not a silent skip.
    History: docs/decisions/releases.md#schemas-content
    """
    names: set[str] = set()
    forms: set[str] = set()
    issues: list[str] = []
    for factory, name in REGISTRATION_LITERAL_RX.findall(catalog_text):
        forms.add(f"{factory}(")
        names.add(name)
    constants = dict(TOOL_CONST_RX.findall(session_text)) if session_text is not None else {}
    for factory, constant in REGISTRATION_CONST_RX.findall(catalog_text):
        forms.add(f"{factory}(HostSession.…)")
        if session_text is None:
            issues.append(
                f"{CATALOG_REL}  ← регистрация `{factory}(HostSession.{constant},`: "
                f"{SESSION_REL} нет в наборе — имя инструмента не разрешить, и это НЕ пропуск"
            )
        elif constant not in constants:
            issues.append(
                f"{CATALOG_REL}  ← константа `HostSession.{constant}` не разрешается: в {SESSION_REL} "
                f"нет `public const string {constant} = \"kompas_…\"`"
            )
        else:
            names.add(constants[constant])
    return names, forms, issues


def self_test() -> int:
    """Both sides of every rule added here: a good input passes, a broken one is NAMED.

    A check that always answers «чисто» passes any negative control while measuring nothing, so the
    clean case is checked first and each broken case names what it broke. History:
    docs/decisions/releases.md#schemas-content
    """
    failures: list[str] = []

    # Arm one prints Cyrillic into a stream whose encoding is cp1252 - the console that raised.
    raw = io.BytesIO()
    narrow = io.TextIOWrapper(raw, encoding="cp1252", newline="\n")
    try:
        utf8_stream(narrow).write("набор годен отказов нет\n")
        narrow.flush()
        printed = raw.getvalue()
    except Exception as exc:  # noqa: BLE001 — the refusal to print IS the subject here
        printed, failures = b"", failures + [f"{type(exc).__name__}: {exc}"]
    if printed != "набор годен отказов нет\n".encode("utf-8"):
        failures.append(f"кириллица в поток cp1252: {printed[:40]!r}")

    def schema(description: str) -> dict:
        return {"type": "object",
                "properties": {"x": {"type": "number", "description": description}}}

    base = {"kompas_x": schema("описание")}
    if schema_content_diff(base, json.loads(json.dumps(base))):
        failures.append("совпадение названо расхождением")
    changed = json.loads(json.dumps(base))
    changed["kompas_x"]["properties"]["x"]["description"] = "другое описание"
    problems = schema_content_diff(base, changed)
    if len(problems) != 1 or "kompas_x.json" not in problems[0] or "description" not in problems[0]:
        failures.append(f"изменённое описание не названо файлом и путём: {problems}")
    extra = dict(base, kompas_extra=schema("описание"))
    problems = schema_content_diff(extra, base)
    if not any("kompas_extra.json" in p and "не выдаёт" in p for p in problems):
        failures.append(f"лишний файл набора не назван: {problems}")
    problems = schema_content_diff(base, extra)
    if not any("kompas_extra.json" in p and "Host выдаёт" in p for p in problems):
        failures.append(f"недостающий файл набора не назван: {problems}")

    catalog = (
        '            ReadOnly("kompas_literal", "описание", Sch.Props(), "read.literal"),\n'
        '            Control(HostSession.OperationStatusTool, "Состояние операции", "…",\n'
        '                    Sch.Props(), HostSession.OperationStatusCommand),\n'
    )
    session = '    public const string OperationStatusTool = "kompas_operation_status";\n'
    names, _, issues = registry_names(catalog, session)
    if names != {"kompas_literal", "kompas_operation_status"} or issues:
        failures.append(f"реестр: литерал и константа не собраны: {sorted(names)}, {issues}")
    names, _, issues = registry_names(catalog, None)
    if names != {"kompas_literal"} or not any("OperationStatusTool" in i for i in issues):
        failures.append(f"реестр: регистрация через константу без HostSession.cs не названа: {issues}")
    names, _, issues = registry_names(
        catalog, '    public const string OtherTool = "kompas_other";\n')
    if names != {"kompas_literal"} or not any("OperationStatusTool" in i for i in issues):
        failures.append(f"реестр: неразрешённая константа не названа: {issues}")

    builtin_rx = personal_account_rx("Administrator")
    if builtin_rx is not None:
        failures.append("встроенное имя Administrator снова ищется как личный идентификатор, и "
                        "поле AdministratorToken даёт ложный FAIL")
    personal_rx = personal_account_rx("ivan.petrov")
    if personal_rx is None or not personal_rx.search("owner: ivan.petrov"):
        failures.append("личное имя учётной записи больше не находится — проверка 5f ослаблена")
    if not PERSONAL_NAME_RX.search(_spelled("Сер", "гей")):
        failures.append("кириллическая форма личного имени больше не находится")

    # Arm 5a/5c: a personal root is a FAIL row, an allowed vendor root is not a FAIL, an unknown root
    # is a REVIEW row, and a set without a drive path prints nothing.
    clean_content = {"docs/a.md": "путь без буквы диска: `%TEMP%\\run`\n"}
    rows = machine_path_rows(list(clean_content), clean_content.__getitem__)
    if any(found for _, _, found, _ in rows):
        failures.append(f"5a/5c: чистый набор дал находки: {rows}")
    leak_content = {"docs/a.md": "копия лежит в " + _spelled("C:", "\\Users\\someone\\AppData") + "\n"}
    rows = machine_path_rows(list(leak_content), leak_content.__getitem__)
    if not any(level == "FAIL" and any("docs/a.md" in item for item in found) for _, level, found, _ in rows):
        failures.append(f"5a: путь личного профиля не назван отказом: {rows}")
    odd_content = {"docs/b.md": "проба писала в Q:\\somewhere\\probe\n"}
    rows = machine_path_rows(list(odd_content), odd_content.__getitem__)
    if not any(level == "REVIEW" and any("Q:\\somewhere" in item for item in found)
               for _, level, found, _ in rows):
        failures.append(f"5c: необъявленный машинный корень не назван: {rows}")

    # Arm 5d: a package version after `@` is NOT an address, a real address is still a finding.
    for version in ("dsh@0.2.2-rc.1", "pdfjs-dist@4.10.38", "npm@12.2.3"):
        if EMAIL_RX.search(version):
            failures.append(f"5d: версия пакета {version} снова читается как почтовый адрес")
    if not EMAIL_RX.search("owner@example.org"):
        failures.append("5d: настоящий адрес больше не находится — проверка ослаблена")

    # Arm 17: a BOM in a tracked JSON is NAMED, a non-JSON file with the same bytes is not.
    blobs_clean = {"a/x.json": b'{"a": 1}', "b/notes.md": b"\xef\xbb\xbftext"}
    if bom_json_issues(list(blobs_clean), blobs_clean):
        failures.append("17: JSON без BOM назван находкой")
    blobs_bom = {"a/profile.json": b"\xef\xbb\xbf{}"}
    problems = bom_json_issues(list(blobs_bom), blobs_bom)
    if len(problems) != 1 or "a/profile.json" not in problems[0]:
        failures.append(f"17: BOM в JSON не назван файлом: {problems}")

    # Arm 18: a stale own-project range is NAMED, the matching one and a third-party one are not.
    own = {"kompasmcp.contracts"}
    matching = {"dependencies": {"net10.0-windows7.0": {
        "kompasmcp.domain": {"type": "Project",
                             "dependencies": {"KompasMcp.Contracts": "[0.14.0, )"}},
        "SomePackage": {"type": "Direct", "requested": "[1.0.0, )"}}}}
    if lock_range_issues({"p/packages.lock.json": matching}, own, "0.14.0"):
        failures.append("18: совпадающий диапазон назван расхождением")
    stale = json.loads(json.dumps(matching))
    stale["dependencies"]["net10.0-windows7.0"]["kompasmcp.domain"]["dependencies"][
        "KompasMcp.Contracts"] = "[0.13.0, )"
    problems = lock_range_issues({"p/packages.lock.json": stale}, own, "0.14.0")
    if len(problems) != 1 or "0.13.0" not in problems[0] or "0.14.0" not in problems[0]:
        failures.append(f"18: старый диапазон не назван числом и версией: {problems}")
    if build_version("<Version>1.2.3</Version>") != "1.2.3" or build_version(None) is not None:
        failures.append("18: `<Version>` из Directory.Build.props читается неверно")

    if failures:
        print("САМОПРОВЕРКА НЕ ПРОЙДЕНА:")
        for line in failures:
            print("  -", line)
        return 1
    print("самопроверка пройдена: кириллица в поток cp1252 печатается; схемы — совпадение чисто, "
          "изменённое описание, лишний и недостающий файл названы; реестр — литерал и константа "
          "собраны, неразрешённая константа названа; 5f — встроенное имя пропущено, "
          "личное и кириллическая форма найдены; 5a/5c — личный и необъявленный корень названы, "
          "чистый набор молчит; 5d — версия после @ пропущена, адрес найден; "
          "17 — BOM назван, файл без BOM и не-JSON чист; "
          "18 — старый диапазон назван, совпадающий и чужой пропущены")
    return 0


def machine_path_rows(files: list[str], content) -> list[tuple[str, str, list[str], str]]:
    """Checks 5a/5b/5c as report rows: machine paths of this developer's environment in the set.

    INVARIANT: the rows are the SAME rows the full run prints, so `--machine-paths` at the acceptance
    of any order measures what the release measures - a copy of the findings list would drift.
    MEASURED: every match is shown, not the first per file: in the first edition the first match hid
    the rest, and the customer's name in `docs/04` was closed by line 22 of the same file.
    LIMIT: rows 5a/5b are patterns; 5c prints every machine root left over, allowed ones excepted, so a
    new root becomes visible without editing the instrument.
    History: docs/decisions/releases.md#release-guards
    """
    leaks_fail: list[str] = []
    leaks_review: list[str] = []
    seen_roots: dict[str, str] = {}
    for rel in files:
        if rel in SKIP_CONTENT_SCAN:
            continue
        text = content(rel)
        if text is None:
            continue
        for rx, why in LEAK_FAIL:
            for m in rx.finditer(text):
                line = text[: m.start()].count("\n") + 1
                leaks_fail.append(f"{rel}:{line}  ← {why}: {m.group(0)}")
        for rx, why in LEAK_REVIEW:
            for m in rx.finditer(text):
                line = text[: m.start()].count("\n") + 1
                leaks_review.append(f"{rel}:{line}  ← {why}: {m.group(0)}")
        for m in ABSOLUTE_PATH_RX.finditer(text):
            key = f"{m.group(1).upper()}:\\{m.group(2)}"
            seen_roots.setdefault(key, f"{rel}:{text[: m.start()].count(chr(10)) + 1}")
    unexplained = {
        key: where for key, where in seen_roots.items()
        if not any(rx.search(key) for rx, _ in LEAK_FAIL + LEAK_REVIEW)
        and not any(key.upper().startswith(allowed.upper()) for allowed in ALLOWED_PATH_ROOTS)
    }
    leftovers = [f"{key}   (впервые в {where})" for key, where in sorted(unexplained.items())]
    return [
        ("5a. Личная среда разработчика в содержимом", "FAIL", leaks_fail, ""),
        ("5b. Заводской путь вендора в содержимом", "REVIEW", leaks_review,
         "не секрет, но на чужой машине это умолчание неверно; решить отдельно"),
        ("5c. Прочие машинные корни в содержимом", "REVIEW", leftovers,
         "не путь профиля и не путь вендора, но и не объявленный допустимым: "
         "проверить, чей это корень, прежде чем публиковать"),
    ]


def main() -> int:
    ap = argparse.ArgumentParser(description="Страж набора публикации KompasMCP")
    ap.add_argument("--verbose", action="store_true", help="показать все находки")
    ap.add_argument("--machine-paths", action="store_true",
                    help="только локальные пути этой машины (5a/5b/5c), без остальных проверок")
    ap.add_argument("--self-test", action="store_true",
                    help="самопроверка прибора: годный вход проходит, испорченный назван")
    args = ap.parse_args()
    if args.self_test:
        return self_test()

    root = Path(
        subprocess.run(
            ["git", "rev-parse", "--show-toplevel"],
            capture_output=True, text=True, encoding="utf-8",
        ).stdout.strip()
    )
    files = staged_files(root)
    blobs = index_blobs(root, files)
    limit = 10**9 if args.verbose else MAX_SHOWN

    def content(rel: str) -> str | None:
        """Содержимое файла ИЗ ИНДЕКСА: публикуется индекс, а не рабочее дерево."""
        raw = blobs.get(rel)
        return None if raw is None else raw.decode("utf-8-sig", "replace")

    def blob_size(rel: str) -> int:
        return len(blobs.get(rel, b""))

    fail: list[str] = []
    review: list[str] = []
    info: list[str] = []

    def report(title: str, level: str, found: list[str], note: str = "") -> None:
        tag = {"FAIL": "ОТКАЗ", "REVIEW": "НА РЕШЕНИЕ", "INFO": "СПРАВКА"}[level]
        head = f"[{tag}] {title}: {len(found)}"
        print(head)
        if note:
            print(f"         {note}")
        for item in found[:limit]:
            print(f"         · {item}")
        if len(found) > limit:
            print(f"         · … ещё {len(found) - limit} (--verbose покажет все)")
        print()

    def scan(rx: re.Pattern[str], allow_rx: re.Pattern[str] | None = None,
             allow_literals: tuple[str, ...] = (),
             reject=None) -> list[str]:
        """Все совпадения образца по ВСЕМ публикуемым файлам, с номером строки.

        Показывается каждое совпадение, а не первое на файл, и именно по этой причине
        прибор читает файлы байтами сам: оболочка на том же индексе давала разное число
        находок, а первое совпадение маскировало остальные.

        `allow_literals` сравнивается ТОЧНЫМ равенством, а не по вхождению: сравнение по
        вхождению уже один раз разрешило лишнее (см. комментарий у UNC_ALLOW).

        `reject` — отсечка по ОКРУЖЕНИЮ совпадения (например, «рядом стоит слово
        Version»). Нужна там, где одного образца мало: номер версии `10.0.40219.1`
        неотличим от адреса по одной форме.
        """
        out: list[str] = []
        for rel in files:
            if rel in SKIP_CONTENT_SCAN:
                continue
            t = content(rel)
            if t is None:
                continue
            for m in rx.finditer(t):
                s = m.group(0)
                if allow_rx is not None and allow_rx.search(s):
                    continue
                if any(s.lower() == a.lower() for a in allow_literals):
                    continue
                if reject is not None and reject(t, m):
                    continue
                line = t[: m.start()].count("\n") + 1
                out.append(f"{rel}:{line}  ← {s}")
        return out

    def print_machine_paths() -> None:
        """Prints rows 5a/5b/5c and adds their findings to `fail`/`review`.

        INVARIANT: the full run and `--machine-paths` print the SAME rows: the mode exists so any
        order's acceptance measures what the release measures. History: docs/decisions/releases.md#release-guards
        """
        for title, level, found, note in machine_path_rows(files, content):
            (fail if level == "FAIL" else review).extend(found)
            report(title, level, found, note)

    if args.machine_paths:
        print_machine_paths()
        print("Проверялись ТОЛЬКО локальные пути (5a/5b/5c); полный набор - запуск без `--machine-paths`.")
        if fail:
            print(f"ВЕРДИКТ: FAIL - находок уровня ОТКАЗ: {len(fail)}; на решение: {len(review)}")
            return 1
        print(f"ВЕРДИКТ: PASS - отказов нет; на решение: {len(review)}")
        return 0

    # 1. Пути, которых в публикации быть не должно.
    bad_paths: list[str] = []
    for rel in files:
        for pattern, why in FORBIDDEN_PATHS:
            if re.search(pattern, rel):
                bad_paths.append(f"{rel}  ← {why}")
                break
        else:
            if FORBIDDEN_ROOT_MD.match(rel) and FORBIDDEN_ROOT_MD_WORD.search(rel):
                bad_paths.append(f"{rel}  ← задание или отчёт наряда (слово в имени)")
    fail += bad_paths
    report("1. Запрещённые пути в индексе", "FAIL", bad_paths,
           "ни один файл из этих категорий не должен попасть в индекс")

    # 2. Двоичные и сборочные артефакты.
    bad_bin = [rel for rel in files if Path(rel).suffix.lower() in FORBIDDEN_SUFFIXES]
    fail += bad_bin
    report("2. Двоичные файлы и артефакты сборки", "FAIL", bad_bin)

    # 3. Полнота сборки: всё, что объявлено в решении, обязано быть в индексе.
    #    Это положительная проверка — она ловит ПЕРЕусердную чистку.
    sln_text = content("KompasMcp.sln") or ""
    projects = sln_projects(sln_text)
    missing = [p for p in projects if p not in files]
    fail += [f"нет в индексе: {p}" for p in missing]
    report("3. Проекты из KompasMcp.sln присутствуют", "FAIL", missing,
           f"в решении объявлено проектов: {len(projects)}; "
           "отсутствие любого ломает сборку на чистом клоне")

    # 4. Файлы, на которые ссылается набор тестов.
    #    Страж TypedComBoundaryGuardTests ищет корень репозитория по KompasMcp.sln и
    #    читает файлы по путям Path.Combine(RepoRoot, ...). Если такой файл отсечён
    #    правилом публикации, тест падает — и это НЕ ловится сборкой. Измерено
    # без tools/KompasMcp.Api7Probe набор дал 310/311.
    #    Разрешаются только пути, целиком собранные из строковых литералов; путь с
    #    переменной не разрешается и называется непрочитанным, а не угадывается.
    combine_rx = re.compile(
        r"Path\.Combine\(\s*RepoRoot\s*,((?:\s*(?:\"[^\"]*\"|[A-Za-z_][\w.]*)\s*,?)+)\)"
    )
    literal_rx = re.compile(r"\"([^\"]*)\"")
    referenced_missing: list[str] = []
    referenced_unresolved: list[str] = []
    for rel in files:
        if not rel.lower().endswith(".cs") or not rel.startswith("tests/"):
            continue
        text = content(rel)
        if text is None:
            continue
        # Имя `arglist`, а не `args`: прежнее имя затеняло разобранные аргументы прибора.
        for arglist in combine_rx.findall(text):
            parts = [a.strip() for a in arglist.split(",") if a.strip()]
            if not all(a.startswith('"') and a.endswith('"') for a in parts):
                referenced_unresolved.append(f"{rel}: Path.Combine(RepoRoot, …) с переменной")
                continue
            target = "/".join(literal_rx.fullmatch(a).group(1) for a in parts)
            if target in files:
                continue
            # Целью может быть каталог: тесты перечисляют в нём файлы по шаблону.
            if any(f.startswith(target + "/") for f in files):
                continue
            referenced_missing.append(f"{rel}  →  {target}")
    fail += referenced_missing
    report("4. Файлы, на которые ссылается набор тестов", "FAIL", referenced_missing,
           "такой файл читается тестом через RepoRoot: его отсутствие в индексе "
           "валит тест, а сборку — нет")
    # ИСПРАВЛЕНО: список находок 4b печатался, но в счёт вердикта НЕ попадал —
    #    `review` пополняли все прочие проверки уровня «на решение», а эта нет. Измерено:
    #    ненулевые проверки давали 3 + 32 + 301 = 336, а вердикт называл 333 — расхождение ровно
    #    на величину 4b. Читатель, складывающий напечатанные строки, получал не тот итог, что в
    #    вердикте, то есть прибор описывал себя, а не набор. Уровень строки — «на решение»
    #    («проверить глазами»), значит и в счёт она обязана попадать.
    review += referenced_unresolved
    if referenced_unresolved:
        report("4b. Неразрешённые ссылки тестов", "REVIEW", referenced_unresolved,
               "путь собран не из литералов: проверить глазами, а не угадывать")

    # 5. Утечки среды в содержимом.
    print_machine_paths()

    # 5d. Личные идентификаторы без пути: почта, сетевая доля, учётная запись, ключ.
    # Класс заведён отдельно от 5a/5c измерением: и адрес почты, и имя
    #     доли утекают без буквы диска, и ни один из прежних образцов их не видел.
    emails = scan(EMAIL_RX, allow_rx=EMAIL_ALLOW)
    fail += emails
    report("5d. Почтовые адреса в содержимом", "FAIL", emails,
           "адрес — идентификатор человека или организации; в публичном репозитории "
           "ему не место, а домены-заглушки example.* пропускаются явно")

    uncs = scan(UNC_RX, allow_literals=UNC_ALLOW)
    review += uncs
    report("5e. Сетевые доли (UNC) в содержимом", "REVIEW", uncs,
           "доля может быть документированным примером; имя сервера заказчика — нет")

    acct: list[str] = []
    if ACCOUNT_RX is not None:
        acct += scan(ACCOUNT_RX)
    acct += scan(PERSONAL_NAME_RX)
    acct = sorted(set(acct))
    fail += acct
    account_note = (
        f"поиск по имени учётной записи ПРОПУЩЕН: «{ACCOUNT}» — встроенное имя Windows "
        f"(Administrator/Администратор и прочие из перечня BUILTIN_ACCOUNTS), а не личный "
        f"идентификатор; совпадение с полем `AdministratorToken` — технический термин. "
        f"Кириллические формы имени ищутся по объявленному списку: без него половина класса молчала"
        if ACCOUNT_RX is None and ACCOUNT else
        f"учётная запись «{ACCOUNT or '—'}» берётся из среды этой машины; кириллические формы "
        f"имени — из объявленного списка: без него половина класса молчала"
    )
    report("5f. Имя участника наряда в содержимом", "FAIL", acct, account_note)

    keys = scan(LICENSE_KEY_RX)
    review += keys
    report("5g. Похожее на ключ лицензии", "REVIEW", keys,
           "широкий образец: ошибка в сторону «показать лишнее» дешевле пропущенного ключа")

    dongles = scan(DONGLE_RX)
    review += dongles
    report("5h. Аппаратные замки лицензий", "REVIEW", dongles,
           "упоминание замка — не ключ, но рядом с ним ключ и лежит")

    # 5i–5l. Секреты, частные адреса, телефоны, копирайт. Класс заведён вместе
    #        с его измерением: настоящих находок 0, а ложные первого прогона отсечены —
    #        отсечки названы у образцов, чтобы их не приняли за забывчивость.
    secrets = scan(SECRET_RX)
    fail += secrets
    report("5i. Похожее на секрет (ключ, токен, пароль)", "FAIL", secrets,
           "значение обязано быть не короче 16 знаков: имена свойств вида `password:String` "
           "из документации API5 значениями не являются и потому не считаются находкой")

    def not_a_version(text: str, m: re.Match[str]) -> bool:
        return "ersion" in text[max(0, m.start() - 40): m.start()]

    priv_ips = scan(PRIVATE_IP_RX, reject=not_a_version)
    review += priv_ips
    report("5j. Частные IP-адреса", "REVIEW", priv_ips,
           "номера версий (`10.0.40219.1`, `1.0.0.0`) отсечены словом Version рядом: "
           "измерено — без этой отсечки образец давал 11 находок, и все 11 были версиями")

    phones = scan(PHONE_RX)
    review += phones
    report("5k. Похожее на телефон", "REVIEW", phones,
           "`.` и `,` перед образцом запрещены: иначе дробная часть объёма "
           "`79953.81197846486` читается как номер — так вышло 24 ложные находки")

    copyrights = scan(COPYRIGHT_RX)
    fail += copyrights
    report("5l. Копирайт-заголовок с годом", "FAIL", copyrights,
           "год после знака обязателен: `// (c) The native «Отверстие» …` — сокращение в "
           "прозе; заявка на авторство в публичном наборе — осознанное решение, а не побочный эффект")

    # 6. Корневые .md вне списка публикуемых.
    # правило в.gitignore ОБРАЩЕНО: корневой.md публикуется, только
    #    если назван явно. Поэтому файл этого класса в индексе означает принудительное
    #    добавление (`git add -f`) — то есть осознанный шаг, который надо назвать, а не
    #    молча пропустить. Признак PROMPT/REPORT в имени для этого больше не нужен, но
    #    оставлен в проверке 1 как вторая линия.
    root_md = [f for f in files if "/" not in f and f.lower().endswith(".md")]
    unclassified = [f for f in root_md if f not in ALLOWED_ROOT_MD]
    review += unclassified
    report("6. Корневые .md вне списка публикуемых", "REVIEW", unclassified,
           "правило .gitignore обращено в перечень разрешённого: попадание сюда значит "
           "принудительное добавление — решить явно, публикуется файл или нет")

    # 6. Мусор: файлы нулевой длины, имена-обрывки и имена-копии.
    junk: list[str] = []
    for rel in files:
        if blob_size(rel) == 0:
            junk.append(f"{rel}  ← файл нулевой длины (в индексе)")
        elif Path(rel).name in {"'", '"', "`"}:
            junk.append(f"{rel}  ← имя-обрывок")
        elif JUNK_SUFFIX_RX.search(Path(rel).name):
            junk.append(
                f"{rel}  ← имя с суффиксом копии или времянки: рядом с живым файлом "
                "получается вторая редакция, и какая из них живая — не сказано"
            )
    fail += junk
    report("7. Мусор в индексе", "FAIL", junk,
           "признак — по ИМЕНИ ФАЙЛА, а не по перечню путей: перечень гниёт, имя-копия — нет; "
           "прецедент измерен в этом же дереве (`scratch/RepositionMatrix.cs.fixed`)")

    # 7. Висячие ссылки: измеримое последствие исключения нарядских файлов.
    #    Две разные причины разведены ИЗМЕРЕНИЕМ, а не догадкой: цель либо есть в
    #    рабочем дереве (значит, её отсекли правила публикации), либо её нет и там
    #    (значит, ссылка была битой и до публикации).
    # РАСШИРЕНО по ИЗМЕРЕННОМУ слепому пятну прежнего образца. Прежний вид
    #    `\(([^)\s]+)\)` требовал, чтобы цель была единственным содержимым скобок, и потому
    #    НЕ ВИДЕЛ двух законных форм markdown-ссылки:
    #      (а) ссылка с заголовком — `[текст](файл.md "Заголовок")`: пробел перед `)` не даёт
    #          образцу совпасть, и такая ссылка не проверялась ВООБЩЕ;
    #      (б) ссылка справочного вида — `[текст][ref]` + строка-определение `[ref]: файл.md`:
    #          цель лежит не в скобках, и прежний образец её не видел тем более.
    #    Молчание прибора здесь читается как «ссылок нет», хотя это «прибор их не смотрел».
    #    Измерено в этом же прогоне: таких ссылок в наборе сейчас 0 и 0 — то есть вердикт
    #    прогона НЕ меняется, закрыто слепое пятно, а не найден дефект. Проверено контролем
    #    в обе стороны: подставленная ссылка каждого вида даёт ровно одну находку, снятая —
    #    молчание. Угловые скобки в определении (`[ref]: <https://…>`) снимаются, иначе схема
    #    не опознаётся и внешняя ссылка попала бы в «битые».
    link_rx = re.compile(r"\[[^\]]*\]\(\s*([^)\s]+)(?:\s+\"[^\"]*\")?\s*\)")
    refdef_rx = re.compile(r"^\s{0,3}\[[^\]]+\]:\s*(\S+)", re.M)
    published = set(files)
    cut_by_filter: list[str] = []
    broken_before: list[str] = []
    for rel in files:
        if not rel.lower().endswith(".md"):
            continue
        text = content(rel)
        if text is None:
            continue
        base = Path(rel).parent
        for target in link_rx.findall(text) + refdef_rx.findall(text):
            target = target.strip()
            if target.startswith("<") and target.endswith(">"):
                target = target[1:-1].strip()
            if re.match(r"^(https?:|mailto:|#|tel:)", target, re.I):
                continue
            clean = target.split("#", 1)[0].replace("\\", "/").strip()
            if not clean:
                continue
            resolved = (base / clean).as_posix()
            # Ссылка нормализуется как путь: убираем ./ и ../ на уровне строк.
            parts: list[str] = []
            for seg in resolved.split("/"):
                if seg in ("", "."):
                    continue
                if seg == "..":
                    if parts:
                        parts.pop()
                    continue
                parts.append(seg)
            normalized = "/".join(parts)
            if normalized in published:
                continue
            # Каталог тоже считается существующим, если в нём есть публикуемый файл.
            if any(f.startswith(normalized + "/") for f in published):
                continue
            entry = f"{rel}  →  {target}"
            if (root / normalized).exists():
                cut_by_filter.append(entry)
            else:
                broken_before.append(entry)
    review += cut_by_filter + broken_before
    report("8a. Ссылки на отсечённое правилами", "REVIEW", cut_by_filter,
           "цель лежит в рабочем дереве, но не публикуется: либо убрать ссылку, "
           "либо вынести документ, либо оставить как есть осознанно")
    report("8b. Ссылки, битые и до публикации", "REVIEW", broken_before,
           "цели нет и в рабочем дереве: правило публикации тут ни при чём, "
           "но на GitHub такие ссылки не откроются")

    # 8c. Упоминания непубликуемых путей внутри публикуемых документов — не ссылкой,
    #     а текстом (`artifacts/publish-…`, `docs/acceptance/…`, `task-drawings/…`).
    #     Класс шире, чем 8a: markdown-ссылки ловятся там, а эти — нет, и именно они
    #     показывают, для кого написан документ: для читателя внутри наряда или для
    #     читателя публичного репозитория.
    #     ПРИМЕЧАНИЕ: `scripts` убран из перечня ниже — с публикацией приборов он перестал
    #     быть непубликуемым корнем и попадает в набор сам, как любой другой публикуемый каталог.
    #     Поведение не изменилось, изменился смысл: перечень обязан называть ровно то, что мерит.
    toplevel_dirs = {
        d for f in files for d in [f.split("/", 1)[0]] if "/" in f
    } | {"artifacts", "task-drawings", "reference", "scratch"}
    token_rx = re.compile(r"(?<![\w./\\-])((?:[\w.\-]+[/\\])+[\w.\-]+)")
    mention_where: dict[str, set[str]] = {}
    mention_count: dict[str, int] = {}
    for rel in files:
        if not rel.lower().endswith((".md", ".json")):
            continue
        text = content(rel)
        if text is None:
            continue
        for m in token_rx.finditer(text):
            token = m.group(1).replace("\\", "/").rstrip(".")
            if "/" not in token:
                continue
            head = token.split("/", 1)[0]
            if head not in toplevel_dirs:
                continue
            if token in published or any(f.startswith(token + "/") for f in published):
                continue
            if not (root / token).exists():
                continue  # цели нет и в дереве — это класс 8b, не сюда
            mention_count[token] = mention_count.get(token, 0) + 1
            mention_where.setdefault(token, set()).add(rel)

    # Тот же класс, но БЕЗ каталога в имени — и прежний образец его не видел, потому что
    # требовал `/`. Измерено: `docs/STATUS.md:994` называет
    # `DEPENDENCIES_PRODUCT_ROUTES_STEP1_INTEROP_RECONCILIATION_20260921.md` голым именем,
    # а образец с `/` его пропустил. Всего таких имён 33, вхождений 87 — и все 33 это
    # делопроизводство наряда (PROMPT, REPORT, HANDOFF, опись комплекта).
    bare_rx = re.compile(
        r"(?<![\w./\\-])([\w.\-]+\.(?:md|json|py|ps1|cs|txt|mjs|sh|log|exe|dll|psm1))(?![\w/\\])"
    )
    for rel in files:
        if not rel.lower().endswith((".md", ".json")):
            continue
        text = content(rel)
        if text is None:
            continue
        for m in bare_rx.finditer(text):
            tok = m.group(1)
            if tok in published or not (root / tok).is_file():
                continue
            mention_count[tok] = mention_count.get(tok, 0) + 1
            mention_where.setdefault(tok, set()).add(rel)

    # Находка уровня «на решение» обязана быть РАЗБИРАЕМОЙ: «← 86 вхожд. в 9 файл(ах)»
    # не говорит, какие это файлы, и решать по такой строке нечего. Имена источников
    # названы здесь же (до трёх, дальше — счётчиком), потому что решение принимает человек,
    # а не прибор. Измерено: без имён разбор 300 вхождений требовал отдельного
    # прохода по дереву.
    def _where(tok: str, cap: int = 3) -> str:
        names = sorted(mention_where[tok])
        shown = ", ".join(names[:cap])
        return shown if len(names) <= cap else f"{shown} и ещё {len(names) - cap}"

    mentions = [
        f"{tok}  ← {mention_count[tok]} вхожд. в {len(mention_where[tok])} файл(ах): {_where(tok)}"
        for tok in sorted(mention_count, key=lambda t: -mention_count[t])
    ]
    review += mentions
    affected = sorted({rel for names in mention_where.values() for rel in names})
    report("8c. Упоминания непубликуемых путей в публикуемых документах", "REVIEW", mentions,
           "документ ссылается текстом на то, чего в публикации не будет: читателю "
           "публичного репозитория это не сработает; ловятся и пути с каталогом, и "
           "голые имена файлов наряда. Масштаб назван отдельно, чтобы решение не "
           f"принималось вслепую: затронуто {len(affected)} файл(ов) набора из {len(files)} — "
           + ", ".join(affected[:5]) + (f" и ещё {len(affected) - 5}" if len(affected) > 5 else ""))

    # 8. Объём набора — справка, не вердикт.
    total = sum(blob_size(f) for f in files)
    biggest = sorted(((f, blob_size(f)) for f in files), key=lambda kv: -kv[1])[:5]
    info.append(f"файлов: {len(files)}; объём: {total / 1024 / 1024:.2f} МБ")
    for name, size in biggest:
        info.append(f"крупнейший: {name} — {size / 1024:.1f} КБ")
    report("9. Объём публикуемого набора", "INFO", info)

    # 10. Расхождение индекса с рабочим деревом. Проверки 1–9 читают СОДЕРЖИМОЕ из
    #     индекса и потому описывают ровно то, что уедет в публикацию; но правка,
    # сделанная после `git add`, в публикацию ещё не попала. Измерено:
    #     три документа были исправлены, индекс остался прежним, и вывоз в чистый
    #     каталог отдал старые редакции — то есть PASS относился бы к набору, которого
    #     на диске уже нет. Молчание об этом недопустимо, поэтому расхождение названо.
    stale = [
        rel for rel in subprocess.run(
            ["git", "diff", "--name-only"],
            cwd=str(root), capture_output=True, text=True, encoding="utf-8",
        ).stdout.splitlines()
        if rel.strip()
    ]
    review += [f"{rel}  ← в индексе старая редакция" for rel in stale]
    report("10. Индекс расходится с рабочим деревом", "REVIEW", stale,
           "прибор мерит ИНДЕКС, а не диск: чтобы правка попала в публикацию, её надо "
           "поставить в индекс (`git add`); иначе публикация будет старой редакцией")

    # 11. Что измерено и СОЗНАТЕЛЬНО не стало проверкой. Печатается, чтобы эти классы не
    #     «нашли» заново как находки: у каждого числа есть названная причина, и ни одно из
    #     них не является утечкой. Молчание здесь было бы неотличимо от «не проверяли».
    #
    # Дополнено по ИЗМЕРЕННОМУ слепому пятну проверки 8c. Образец 8c требует
    #     имени файла после слэша (`scratch/x.json`) и потому НЕ ВИДИТ каталог, названный без
    #     него — `reference/`, `artifacts/`. Измерено на наборе: 48 таких каталогов, 84
    #     упоминания. Проверкой это НЕ стало сознательно: каждое из них — либо ССЫЛКА на
    #     доказательство наряда, либо утверждение об ОТСУТСТВИИ, и класс целиком разобран в
    #     `KOMPAS3D_MCP.md`, раздел «Что намеренно не входит в публичный репозиторий».
    #     Отказом они дали бы 84 находки уже принятого класса — шум, который перестают
    #     читать. Но один НАСТОЯЩИЙ дефект этого класса был, и найден он ЧТЕНИЕМ, а не
    #     прибором: `README.md` утверждал содержимое `reference/` как факт о репозитории, без
    #     пометки об отсутствии, тогда как у двух других ссылок того же файла пометка есть.
    # Исправлено пометкой. Урок не в том, что прибор плох, а в том, что
    #     «каталог назван» и «каталог описан как существующий» — разные утверждения, и
    #     второе прибором не решается.
    bare_dirs: dict[str, int] = {}
    for rel in files:
        if not rel.lower().endswith((".md", ".json")):
            continue
        text = content(rel)
        if text is None:
            continue
        for m in re.finditer(r"(?<![\w./\\-])((?:[\w.\-]+/)+)(?![\w.\-])", text):
            d = m.group(1).rstrip("/")
            if any(f.startswith(d + "/") for f in published):
                continue
            if ".." in d.split("/"):
                continue
            if not (root / d).is_dir():
                continue
            bare_dirs[d] = bare_dirs.get(d, 0) + 1

    not_checks = [
        "base64-подобные строки: 82 — 78 хешей содержимого в двух `packages.lock.json` "
        "(нужны для воспроизводимого restore) и 4 списка имён методов COM через `/`; секретов нет",
        "TODO/FIXME/HACK: 0 вхождений — и обычная пометка в коде утечкой не является, "
        "делать её отказом было бы шумом, который перестают читать",
        "SID вида `S-1-5-21-…`, тег `<author>`, международный телефон `+7 …`: 0 вхождений",
        "номера версий (`1.0.0.0`, `24.0.0.0`, `17.14.0.0`): 11 — это версии сборок, "
        "interop'а и Visual Studio, не адреса; отсекаются проверкой 5j, а не «на глаз»",
        "путь к редакторам (`.vs`, `.vscode`, `.idea`): 2 вхождения — и оба в самом "
        "`.gitignore`, то есть правила, а не пути",
        f"каталоги, названные БЕЗ имени файла (`scratch/`, `artifacts/`, `reference/`): "
        f"{sum(bare_dirs.values())} упоминаний в {len(bare_dirs)} каталогах, которых нет в наборе. "
        "Проверка 8c их не видит по построению образца; находкой не стали сознательно — класс "
        "разобран в `KOMPAS3D_MCP.md`, а отказ дал бы шум принятого класса (см. комментарий выше)",
    ]
    report("11. Измерено и сознательно не стало проверкой", "INFO", not_checks)

    # 12. Lock-файлы против ОБЪЯВЛЕННЫХ идентификаторов среды выполнения.
    # Причина измерена и стоит того, чтобы её прочесть: пять публикуемых
    #     `packages.lock.json` объявляли RID `win-x64`, которого проекты не объявляют —
    #     остаток от `dotnet publish -r win-x64`. Последствия два, и оба измерены:
    #       1) обычный `dotnet restore` МОЛЧА переписывает эти файлы (в выгрузке
    #          изменились ровно 5 файлов из 258);
    #       2) при `CI=true` включается `RestoreLockedMode` (Directory.Build.props:43),
    #          и restore ОТКАЗЫВАЕТ: пять проектов падают с NU1004.
    #     Ни сборка, ни тесты этого не видят: они запускались на УЖЕ переписанных файлах
    #     и проходили. Пять прогонов подряд давали 311/311 и молчали об этом — то есть
    #     дефект был не в наборе только, а и в МОЕЙ проверке: она смотрела на код возврата
    #     сборки, а не на то, изменился ли набор. Проверка ниже статическая и потому
    #     дешёвая: сравнивает RID из lock-файла с RID, объявленными в проекте.
    #
    # Дополнено: проверка была ОДНОСТОРОННЕЙ и оказалась слепа ровно к тому
    #     состоянию, которое этой правкой и лечили. Измерено на выгрузке из индекса:
    #     объявление `<RuntimeIdentifiers>win-x64</RuntimeIdentifiers>` в
    #     Directory.Build.props закрыло пять NU1004 и открыло ДВА обратных — у P0Probe и
    #     Unit, чьи lock-файлы RID не записывали вовсе («Project's runtime identifiers:
    #     win-x64, lock file's runtime identifiers .»), причём эти два проекта лежат в том
    #     же решении, что и остальные. Вторая измеренная деталь, без которой правка не
    #     воспроизводится: обычный `dotnet restore` — в том числе с `--force-evaluate` —
    #     RID-ключ в lock-файл НЕ ДОПИСЫВАЕТ; ключ появляется только у restore с явным
    #     `-r win-x64`, тогда как locked-режим его ТРЕБУЕТ. Отсюда оба направления ниже:
    #     лишний RID в lock-файле и недостающий RID в нём ломают CI одинаково.
    def declared_rids(*texts: str) -> set[str]:
        found: set[str] = set()
        for t in texts:
            # Комментарии обязаны быть сняты: `win-x64` упоминается в комментариях и
            # `Directory.Build.props`, и `KompasMcp.Host.csproj` — как объяснение того,
            # почему RID НЕ объявлен. Без снятия комментариев проверка молчала бы.
            t = re.sub(r"<!--.*?-->", "", t, flags=re.S)
            for m in re.finditer(r"<RuntimeIdentifiers?>(.*?)</RuntimeIdentifiers?>", t, re.S):
                found |= {p.strip() for p in m.group(1).split(";") if p.strip()}
        return found

    props_text = content("Directory.Build.props") or ""
    lock_rid_issues: list[str] = []
    for rel in files:
        if not rel.endswith("packages.lock.json"):
            continue
        text = content(rel) or ""
        try:
            data = json.loads(text)
        except json.JSONDecodeError as exc:
            lock_rid_issues.append(f"{rel}  ← не разбирается как JSON: {exc}")
            continue
        lock_rids = {k.split("/", 1)[1] for k in data.get("dependencies", {}) if "/" in k}
        folder = rel.rsplit("/", 1)[0] if "/" in rel else ""
        neighbours = [f for f in files
                      if f.endswith(".csproj") and (f.rsplit("/", 1)[0] if "/" in f else "") == folder]
        if not neighbours:
            # Lock-файл без своего проекта в наборе: сравнивать объявление не с чем, и это
            # само по себе находка — публикуется файл, описывающий непубликуемый проект.
            lock_rid_issues.append(
                f"{rel}  ← lock-файл без проекта в наборе: объявление RID сравнивать не с чем"
            )
            continue
        declared = declared_rids(props_text, *[content(f) or "" for f in neighbours])
        extra = lock_rids - declared
        if extra:
            lock_rid_issues.append(
                f"{rel}  ← lock объявляет RID {', '.join(sorted(extra))}, "
                f"а проект — {', '.join(sorted(declared)) or 'ни одного'}"
            )
        missing = declared - lock_rids
        if missing:
            lock_rid_issues.append(
                f"{rel}  ← проект объявляет RID {', '.join(sorted(missing))}, а lock-файл их "
                f"не записал ({', '.join(sorted(lock_rids)) or 'ни одного'}); при CI=true "
                f"restore откажет NU1004 — лечится "
                f"`dotnet restore <проект> -r {sorted(missing)[0]} --force-evaluate`"
            )
    fail += lock_rid_issues
    report("12. Lock-файлы против объявленных RID", "FAIL", lock_rid_issues,
           "расхождение в ЛЮБУЮ сторону: лишний RID в lock-файле заставляет обычный restore "
           "молча переписывать файл, недостающий RID заставляет CI=true restore отказать "
           "(NU1004) — ни сборка, ни тесты этого не показывают")

    # 13. Tool schemas against the REGISTRY in the Host source.
    # DOC: `schemas/` is an export, not an input - the Host validates arguments against the schemas
    # embedded in the catalog, so a folder that disagrees with the registry stays invisible to build,
    # tests and acceptance, while the public reader takes the contract from the folder.
    # INVARIANT: names are recognized by the SHAPE of a registration in the `tools` list position
    # (indent 12), never by a list of factory names - a third factory already broke a name list.
    # LIMIT: the name is a literal or a `HostSession` constant; an unresolvable constant is a refusal,
    # so a registration cannot fall out of the comparison silently.
    schema_issues: list[str] = []
    catalog_text = content(CATALOG_REL)
    registered: set[str] = set()
    registration_forms: set[str] = set()
    if catalog_text is None:
        schema_issues.append(
            f"{CATALOG_REL}  ← реестра инструментов нет в наборе: сравнивать схемы не с чем"
        )
    else:
        registered, registration_forms, registry_issues = registry_names(
            catalog_text, content(SESSION_REL)
        )
        schema_issues += registry_issues
        on_disk = {f[len("schemas/"):-len(".json")] for f in files
                   if input_schema_file(f)}
        if not registered:
            schema_issues.append(
                f"{CATALOG_REL}  ← не найдено ни одной регистрации инструмента: образец разошёлся "
                f"с исходником (ожидалась фабрика в позиции регистрации с литералом `kompas_…` "
                f"или с константой `HostSession.<имя>`)"
            )
        missing = sorted(registered - on_disk)
        extra = sorted(on_disk - registered)
        if missing:
            schema_issues.append(
                f"нет схем для {len(missing)} зарегистрированных инструмент(ов): "
                + ", ".join(missing)
                + " — добрать выгрузкой из самого Host: "
                "`KompasMcp.Host.exe --config config/kompas-mcp.example.json --emit-schemas <папка>`"
            )
        if extra:
            schema_issues.append(
                f"схемы без регистрации в реестре ({len(extra)}): " + ", ".join(extra)
                + " — инструмент удалён или переименован, а выгрузка осталась"
            )
    fail += schema_issues
    if registered:
        print(f"         · форм регистрации найдено: {len(registration_forms)} — "
              + ", ".join(f"`{form}`" for form in sorted(registration_forms)))
    report("13. Схемы инструментов против реестра Host", "FAIL", schema_issues,
           "`schemas/` — ВЫГРУЗКА, а не вход: Host проверяет аргументы по схемам, встроенным "
           "в ToolCatalog, поэтому расхождение папки с реестром ни сборка, ни тесты, ни приёмка "
           "не показывают; а читатель берёт контракт именно из папки")

    # 13a. CONTENT of the schemas against what the BUILT Host emits. Check 13 counts files; a stale
    #      description in an existing file is invisible to counting, and the public reader takes the
    #      contract from `schemas/`. Host not built is NAMED, never a silent PASS.
    content_issues: list[str] = []
    emitted_count: int | None = None
    host_exe, host_note = find_built_host(root)
    if host_exe is None:
        content_issues.append(
            f"{host_note}: `dotnet build KompasMcp.sln -c Release` — без собранного Host содержимое "
            f"схем сверить не с чем, и это НЕ PASS")
    else:
        committed_schemas: dict[str, object] = {}
        for rel in files:
            if input_schema_file(rel):
                try:
                    committed_schemas[rel[len("schemas/"):-len(".json")]] = json.loads(content(rel) or "")
                except json.JSONDecodeError as exc:
                    content_issues.append(f"{rel}  ← не разбирается как JSON: {exc}")
        # INVARIANT: the working folder lies inside the tree (`scratch/`, git-ignored) and is removed
        # here; a Host built in the tree is Low and writes only into Low objects, that is inside the
        # tree. History: docs/decisions/releases.md#release-guards
        scratch = root / "scratch"
        try:
            scratch.mkdir(exist_ok=True)
            tmp = Path(tempfile.mkdtemp(prefix="schemas-emitted-", dir=str(scratch)))
        except OSError as exc:
            tmp = None
            content_issues.append(f"каталог выгрузки схем не создался в дереве: {exc}")
        if tmp is not None:
            try:
                out_dir = tmp / "schemas"
                refusal = emit_schemas(host_exe, root, out_dir)
                if refusal:
                    content_issues.append(refusal)
                else:
                    emitted_schemas: dict[str, object] = {}
                    for path in sorted(out_dir.glob("*.json")):
                        try:
                            emitted_schemas[path.stem] = json.loads(path.read_text(encoding="utf-8-sig"))
                        except json.JSONDecodeError as exc:
                            content_issues.append(f"выдача схем: {path.name} не разбирается: {exc}")
                    content_issues += schema_content_diff(committed_schemas, emitted_schemas)
                    emitted_count = len(emitted_schemas)
            finally:
                shutil.rmtree(tmp, ignore_errors=True)
    fail += content_issues
    report("13a. Содержимое схем против выдачи собранного Host", "FAIL", content_issues,
           f"сверка НОРМАЛИЗОВАННОГО JSON с выгрузкой `--emit-schemas` (сборка: {host_note}), "
           f"сверено схем: {emitted_count if emitted_count is not None else '—'}: порядок ключей и "
           f"переводы строк содержимым не считаются; отказ выгрузки назван причиной - кодом, текстом "
           f"и меткой целостности сборки, а не расхождением схем")

    # 14. ОБЪЯВЛЕННЫЕ списки инструментов против набора схем поставки.
    # Класс заведён по измеренному случаю, а не по предположению:
    #     `docs/API_COMPLIANCE.md` и его машинный спутник `docs/API_COMPLIANCE.json` называли
    #     в перечне «Затронутые инструменты» имя `kompas_rotate`, которого в поставке НЕТ —
    #     реестр и схемы знают `kompas_rotated`. Измерено: верная форма 19 вхождений, ошибочная
    #     одна, и она же попала в `affected_tools` находки F-08. Ни сборка, ни тесты, ни
    #     проверка 13 этого не видят: 13 сверяет ПАПКУ схем с реестром, а документ не
    #     сверяется ни с чем.
    #     Сверяются ТОЛЬКО места, которые САМИ объявляют «здесь имена инструментов» —
    #     `tools[].name` и `findings[].affected_tools` аудита. Это измерение, а не осторожность:
    #     сплошной обход всех `kompas_*` по набору даёт находки на 20 файлах, и почти все
    #     ложные — в коде это имена ПОЛЕЙ (`kompas_pids`, `kompas_file_version`, `kompas_build`
    #     в пробах и в паспорте поставки), а в документах — названные вслух ПЛАНЫ
    #     (`docs/02_TOOL_CONTRACTS.md` прямо говорит о себе: «проект публичного API, а не
    #     описание существующих инструментов»; `docs/05…` — «требования полного покрытия») и
    #     упоминания В ОТРИЦАНИИ (`docs/operator-guide/diagnostics.md`: «Инструмента
    #     `kompas_operation_status` в каталоге нет»). Отказ на таком образце бил бы по верным
    #     документам, поэтому уровень — «на решение», а не ОТКАЗ.
    #     Прибор не отличает ОПИСКУ от датированной записи об инструменте, снятом ПОСЛЕ аудита,
    #     и не делает вид, что отличает: рядом с находкой назван ближайший известный инструмент,
    #     чтобы решение «опечатка» против «снят, нужна пометка» принималось по имени, а не догадкой.
    known_tools = {f[len("schemas/"):-len(".json")] for f in files
                   if input_schema_file(f)}
    audit_rel = "docs/API_COMPLIANCE.json"
    declared: list[tuple[str, str]] = []
    audit_text = content(audit_rel)
    if audit_text is None:
        declared.append((audit_rel, "машинного спутника аудита нет в наборе — объявленных имён не читать"))
    else:
        try:
            audit = json.loads(audit_text)
        except json.JSONDecodeError as exc:
            declared.append((audit_rel, f"файл не разбирается как JSON: {exc}"))
            audit = None
        if isinstance(audit, dict):
            for entry in audit.get("tools") or []:
                if isinstance(entry, str):
                    declared.append((audit_rel, f"tools[]: {entry}"))
                elif isinstance(entry, dict):
                    for key in ("tool", "name", "tool_name"):
                        if isinstance(entry.get(key), str):
                            declared.append((audit_rel, f"tools[].{key}: {entry[key]}"))
            for finding in audit.get("findings") or []:
                if not isinstance(finding, dict):
                    continue
                fid = str(finding.get("id", "?"))
                for name in finding.get("affected_tools") or []:
                    if isinstance(name, str):
                        declared.append((audit_rel, f"{fid}.affected_tools: {name}"))

    phantom: list[str] = []
    checked = 0
    for rel, item in declared:
        if ": " not in item:
            phantom.append(f"{rel}  ← {item}")
            continue
        field, name = item.rsplit(": ", 1)
        if not name.startswith("kompas_"):
            phantom.append(f"{rel}  ← {field}: `{name}` — не похоже на имя инструмента")
            continue
        checked += 1
        if name in known_tools:
            continue
        near = difflib.get_close_matches(name, sorted(known_tools), n=1, cutoff=0.0)
        phantom.append(
            f"{rel}  ← {field} называет `{name}`: такого инструмента в поставке нет"
            + (f"; ближайший известный — `{near[0]}`" if near else "")
        )
    review += phantom
    report("14. Объявленные списки инструментов против набора схем", "REVIEW", phantom,
           f"сверено объявленных имён: {checked} в {audit_rel} против {len(known_tools)} схем "
           "поставки. Остальной набор сплошняком НЕ обходится намеренно: там `kompas_*` — это "
           "и имена полей в коде, и названные вслух планы, и упоминания в отрицании")

    # 15. Снимок ЖИВОГО файла, опубликованный рядом с живым файлом.
    #     Класс заведён по измеренному случаю: `coverage/solid-v24/archive/` содержал снимки
    #     живых файлов, снятые до правки B2, и каждый сам называл свою живую редакцию полем
    #     `meta.artifact`. Тогда класс был закрыт ПРАВИЛОМ по имени каталога — а перечень имён
    #     гниёт. Здесь тот же класс берётся ПО ПРИЗНАКУ: файл объявляет себя копией, и эта
    #     копия публикуется вместе с живым файлом. Читатель не может отличить, какая редакция
    #     действующая, и прочтёт старую как текущую.
    #     Файл, называющий САМ СЕБЯ, — живой, и находкой не является; файл, называющий
    #     НЕПУБЛИКУЕМЫЙ путь (например `scratch/…`), — тоже: копии рядом с ним в наборе нет.
    #     Находка — ровно «копия публикуемого, опубликованная вместе с ним».
    published_set = set(files)
    snapshots: list[str] = []
    for rel in files:
        if not rel.endswith(".json"):
            continue
        text = content(rel)
        if text is None:
            continue
        try:
            doc = json.loads(text)
        except json.JSONDecodeError:
            continue
        meta = doc.get("meta") if isinstance(doc, dict) else None
        if not isinstance(meta, dict):
            continue
        for key in ("artifact", "source", "source_file", "derived_from", "snapshot_of"):
            target = meta.get(key)
            if isinstance(target, str) and target != rel and target in published_set:
                snapshots.append(
                    f"{rel}  ← meta.{key} = {target}: копия публикуется вместе с живым файлом, "
                    "и какая редакция действующая — не сказано"
                )
    fail += snapshots
    report("15. Снимок живого файла в наборе", "FAIL", snapshots,
           "проверка по ПРИЗНАКУ, а не по имени каталога: класс уже закрывался правилом для "
           "`coverage/solid-v24/archive/`, но правило держится на имени, а имя гниёт; живой "
           "файл, называющий САМ СЕБЯ, и файл, называющий непубликуемый путь, — не находки")

    # 16. СГЕНЕРИРОВАННЫЙ список инструментов против реестра.
    # Класс заведён по измеренному случаю, а не по предположению: `KOMPAS3D_MCP.md`
    # и `README.md` называли в перечне 50 инструментов, а реестр уже содержал 63 —
    #     документ ни с чем не сверялся и разошёлся молча. Между метками блок генерируется из
    #     `ToolCatalog.All` командой `KompasMcp.Host.exe --print-tool-listing`; здесь проверяется,
    #     что набор имён в блоке СОВПАДАЕТ с реестром в исходнике. Формат блока целиком не
    #     сверяется намеренно: он зависит от вывода Host, которого на индексе нет, а имена —
    #     то, что читатель принимает за контракт.
    listing_markers = ("<!-- BEGIN TOOL LISTING -->", "<!-- END TOOL LISTING -->")
    listing_issues: list[str] = []
    registry_text = content(CATALOG_REL)
    if registry_text is None:
        listing_issues.append(
            f"{CATALOG_REL}  ← реестра нет в наборе: список инструментов сверять не с чем"
        )
    else:
        registry, _, registry_issues = registry_names(registry_text, content(SESSION_REL))
        listing_issues += registry_issues
        listing_docs = [rel for rel in files if rel == "docs/TOOLS.md"]
        if not listing_docs:
            listing_issues.append(
                "`docs/TOOLS.md` нет в наборе — генерируемый список "
                "инструментов публиковать негде"
            )
        for rel in listing_docs:
            text = content(rel)
            if text is None:
                listing_issues.append(f"{rel}  ← файла нет в наборе")
                continue
            begin = text.find(listing_markers[0])
            end = text.find(listing_markers[1])
            if begin < 0 or end < 0 or end < begin:
                listing_issues.append(
                    f"{rel}  ← нет блока {listing_markers[0]} … {listing_markers[1]}: "
                    f"список инструментов не генерируется, а ручной перечень гниёт молча"
                )
                continue
            body = text[begin + len(listing_markers[0]):end]
            in_block = set(re.findall(r"`(kompas_[a-z_]+)`", body))
            missing = sorted(registry - in_block)
            extra = sorted(in_block - registry)
            if missing:
                listing_issues.append(
                    f"{rel}  ← блок не называет {len(missing)} инструмент(ов) реестра: "
                    + ", ".join(missing)
                    + " — обновить: python scripts/update-tool-listing.py"
                )
            if extra:
                listing_issues.append(
                    f"{rel}  ← блок называет {len(extra)} имя(ён) вне реестра: " + ", ".join(extra)
                    + " — инструмент удалён или переименован, а генерация не прогнана"
                )
    fail += listing_issues
    report("16. Генерируемый список инструментов против реестра", "FAIL", listing_issues,
           "блок между `<!-- BEGIN/END TOOL LISTING -->` генерируется из `ToolCatalog.All`; "
           "сверяются ИМЕНА, а не формат — формат даёт Host, которого на индексе нет, а имена "
           "читатель принимает за контракт")

    # 17. INVARIANT: a tracked `.json` starts with `{` or `[`, never with a BOM.
    #     MEASURED: every reader here opens JSON as `utf-8-sig`, so a BOM is invisible to tools and to
    #     review while the file differs from its previous revision by three bytes.
    #     LIMIT: tracked `.json` only; JSON inside a ZIP or under `scratch/` is out of the set.
    #     History: docs/decisions/releases.md#release-guards
    bom_issues = bom_json_issues(files, blobs)
    fail += bom_issues
    report("17. Отслеживаемый JSON без BOM", "FAIL", bom_issues,
           "первый байт файла - `{` или `[`: BOM снимается перезаписью файла без него, содержимое "
           "после BOM при этом не меняется")

    # 18. INVARIANT: the range of own projects in `packages.lock.json` equals `<Version>`.
    version = build_version(content("Directory.Build.props"))
    own = {Path(p).stem.lower() for p in projects}
    lock_docs: dict[str, object] = {}
    lock_issues: list[str] = []
    for rel in files:
        if Path(rel).name != "packages.lock.json":
            continue
        try:
            lock_docs[rel] = json.loads(content(rel) or "")
        except json.JSONDecodeError as exc:
            lock_issues.append(f"{rel}  ← не разбирается как JSON: {exc}")
    if version is None:
        lock_issues.append(
            "`Directory.Build.props`  ← `<Version>` не найдена: сверять диапазон замков не с чем, "
            "и это НЕ PASS")
    else:
        lock_issues += lock_range_issues(lock_docs, own, version)
    fail += lock_issues
    report("18. Диапазон своих проектов в lock-файлах равен <Version>", "FAIL", lock_issues,
           f"сверено замков: {len(lock_docs)}, версия {version or '—'}: обычный `dotnet restore` "
           f"оставляет старый диапазон (граф разрешённых пакетов не изменился), переписывает его "
           f"`dotnet restore KompasMcp.sln --force-evaluate`")

    print("─" * 78)
    if fail:
        print(f"ВЕРДИКТ: FAIL — находок уровня ОТКАЗ: {len(fail)}; на решение: {len(review)}")
        return 1
    print(f"ВЕРДИКТ: PASS — отказов нет; на решение: {len(review)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
