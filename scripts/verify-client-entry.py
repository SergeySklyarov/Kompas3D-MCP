"""Проверка записи о сервере в конфигурации рабочего MCP-клиента.

Зачем отдельным шагом. Приёмка поставки запускает Host «руками» скрипта (`--host <путь>`) и потому
не проверяет главное: **запускается ли та запись, которую получит клиент**. Ошибка в пути, в
относительном аргументе, в рабочем каталоге или в лишней переменной окружения проявится не в отчёте
приёмки, а у пользователя — и выглядеть будет как «сервер не отвечает».

Здесь запись берётся ИЗ КОНФИГА КЛИЕНТА и запускается ровно так, как её запустит клиент: та же
команда, те же аргументы, рабочий каталог — домашний (клиент другого не обещает). Проверяются
контракт (`initialize`/`tools/list`), самодиагностика, а затем реальный CAD-канал: подключение,
создание документа, чтение контекста, отсоединение.

Клиент - `dsh web` (решение заказчика 06.11.2026): запись живёт в слое правок профиля
`~/.dsh/profiles/web/cordis.patch.yml` как запись пакета `@deepseek-ai/dsh-mcp-client` с
`config.serverName: kompas` (формат - README пакета). Разбор и отказы - в `localconfig.dsh_mcp_entry`.

Клиент Google Antigravity (наряд `ANTIGRAVITY_CLIENT`): запись читается из глобального файла
`~/.gemini/config/mcp_config.json`, объект `mcpServers` (DOC: https://antigravity.google/docs/mcp).
Дальше проверка одна и та же: команда и аргументы записи запускаются буквально, поэтому формат
клиента - только способ прочитать запись, а не отдельная проверка.

Это НЕ заменяет §6.3 наряда: там инструменты вызывает клиент, а здесь — проверка того, что клиенту
будет что вызывать. Разница названа в отчёте отдельной строкой.

Usage:
  PY -I scripts/verify-client-entry.py [--client dsh|antigravity] [--config <файл записи>]
      [--name kompas] [--passport docs/acceptance/<поставка>/delivery-passport.json]
      [--out docs/acceptance/evidence/<поставка>/installed/client-entry-check.json] [--force]
  PY -I scripts/verify-client-entry.py --self-test

Without `--passport` the passport belongs to the delivery the entry points at, and without `--out`
the report goes into that delivery's evidence directory. An existing report naming another delivery
is not overwritten without `--force`. An entry written through
`<InstallRoot>/current` resolves to `versions/<tag>` (the installation's `installed.json` first, the
link target second), and the passport is found BY TAG: `current` is a junction name, not a delivery
name. History: docs/decisions/tests.md#current-layout

ПОПРАВКА 21.09.2026, 20:4x (наряд `JOURNAL_SHARING_FIX_DEVELOPER_PROMPT.md`). Здесь стоял выбор
паспорта ПО СВЕЖЕСТИ (`newest_passport()`): брался самый новый паспорт в `docs/acceptance/*/`, а не
паспорт поставки, на которую ведёт запись. Пока у каждой поставки паспорт издавался сразу, это
случайно совпадало; но наряд §0.4 и §7 ЗАПРЕЩАЕТ издавать паспорт новой поставки до повторной
клиентской приёмки — и тогда проверка входа упиралась в паспорт ЧУЖОЙ поставки, то есть отказывала
записи за дефект своего операнда. Это второй прибор того же класса, что и `_build_api_compliance.py`
(там паспорт читался безусловно и сборка падала `FileNotFoundError`).

Теперь опознание поставки берётся ИЗМЕРЕНИЕМ (`docs/acceptance/evidence/delivery-<поставка>/package-check.json`),
тот же вход, из которого паспорт строит свой блок `package`), а паспорт ЭТОЙ поставки используется,
ЕСЛИ издан, — и ищется он ПО ХЕШУ Host.dll, а не по свежести файла. Расхождение паспорта с
измерением — названный отказ (`E03b`), а не молчаливый выбор одного из двух.
"""

import argparse
import contextlib
import datetime
import glob
import importlib.util
import io
import json
import os
import subprocess
import sys
import time
import uuid

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# INVARIANT: the instrument runs as `PY -I scripts/<name>.py`; `-I` keeps the script directory off
# `sys.path`, so the shared modules are reachable only by adding that directory here.
sys.path.insert(0, os.path.join(ROOT, "scripts"))
from localconfig import client_delivery, isolate_config as shared_isolate_config, \
    dsh_mcp_entry, dsh_profile_path, antigravity_mcp_entry, antigravity_config_path  # noqa: E402

# The client is chosen by the flag, and the label names it in the report; the reading function is the
# only client-specific step, so an entry is verified the same way whichever client wrote it.
CLIENTS = {
    "dsh": ("dsh web", dsh_profile_path, dsh_mcp_entry),
    "antigravity": ("Google Antigravity", antigravity_config_path, antigravity_mcp_entry),
}

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

_spec = importlib.util.spec_from_file_location("verify_delivery", os.path.join(ROOT, "scripts", "verify-delivery.py"))
vd = importlib.util.module_from_spec(_spec)
_saved_argv = sys.argv
sys.argv = ["verify-delivery.py"]
_spec.loader.exec_module(vd)
sys.argv = _saved_argv


def parse_args(argv):
    """Command line of the instrument; argparse refuses unknown flags before any check runs.

    INVARIANT: --help and an unknown flag leave the filesystem untouched - the check, its report
    and the client configuration are not read or written. History: docs/decisions/releases.md#client-entry-arguments
    """
    parser = argparse.ArgumentParser(
        prog="verify-client-entry.py",
        description="Проверка записи о сервере KompasMCP в конфигурации MCP-клиента.")
    parser.add_argument("--client", default="dsh", choices=sorted(CLIENTS),
                        help="клиент, чью запись проверять (по умолчанию dsh)")
    parser.add_argument("--config", help="файл записи клиента (по умолчанию - путь клиента)")
    parser.add_argument("--name", default="kompas", help="имя записи сервера (по умолчанию kompas)")
    parser.add_argument("--passport", help="паспорт поставки для опознания")
    parser.add_argument("--out", help="путь отчёта; по умолчанию рядом с опознанием поставки")
    parser.add_argument("--force", action="store_true",
                        help="перезаписать существующий отчёт другой поставки")
    parser.add_argument("--self-test", action="store_true", help="выполнить самопроверку прибора")
    return parser.parse_args(argv)


def isolate_config(config, out):
    """Копия конфигурации сервера с журналами в каталоге проверки.

    Зачем. Запись клиента передаёт серверу `--config <kompas-mcp.local.json>`, а тот указывает
    `log_path` на `scratch/logs/host.jsonl` — ТОТ ЖЕ файл, куда пишет сервер, запущенный КЛИЕНТОМ.
    Проверка, запускающая Host по записи, обрезала бы журнал клиентского сеанса, то есть стирала бы
    доказательства ровно того сеанса, ради которого её и запускают.

    Измерено 18.09.2026: прогон этой проверки сменил `sha256(scratch/logs/host.jsonl)` с `9755e3de…`
    на `0dbb4c28…` — журнал клиента перезаписан. Тот же класс дефекта, что был у
    `probe-concurrent-calls.py` (см. `instrument_defects` в `client-acceptance.json`).

    Путь к копии подставляется только в аргумент `--config`. Команда и остальные аргументы берутся
    из записи буквально: проверяется запись, а не удобный её вариант. Сам исходный файл не меняется.

    С 18.09.2026 реализация ОДНА на весь проект — `localconfig.isolate_config`: этот же дефект
    измерялся у четырёх приборов подряд, и четвёртая копия функции была бы четвёртым местом, где
    её можно забыть.
    """
    return shared_isolate_config(config, os.path.dirname(out), "entry")


def newest_passport():
    """Паспорт самой свежей поставки — вместо зашитого имени предыдущей очереди.

    Измерено 19.09.2026: в `docs/acceptance/` лежали паспорта четырёх поставок, а проверка записи
    B3 брала константой паспорт поставки B2. Она не «ошибалась» — она честно сравнивала запись с
    чужим паспортом и отказывала (`E03b`: запись `c51ee6b0…` / паспорт `4de6f121…`; `E07`: 36
    инструментов против 32 в паспорте). Оба отказа принадлежали операнду прибора.

    ОСТАВЛЕНА ТОЛЬКО ДЛЯ ЯВНОГО ОПЕРАНДА И ДЛЯ ОТЧЁТНОСТИ. В опознании поставки больше НЕ
    участвует: свежесть файла не говорит, о какой поставке он написан (см. поправку 21.09.2026 в
    заголовке). Ищется паспорт ЭТОЙ поставки по хешу Host.dll — `passport_for_delivery`.
    """
    found = glob.glob(os.path.join(ROOT, "docs", "acceptance", "*", "delivery-passport.json"))
    if not found:
        return os.path.join(ROOT, "docs", "acceptance", "delivery-passport.json")
    return max(found, key=os.path.getmtime)


def expected_command(root=ROOT):
    """The `command` the entry must name; read from the newest measured delivery, never guessed.

    INVARIANT: the refusal names a measured path - `host_path` of the newest
    `docs/acceptance/evidence/delivery-*/package-check.json`. MEASURED: at the stop before client
    acceptance the entry is normally absent, so E01 has to say WHICH command to write; the operator
    writes the profile and restarts the client, the instrument does neither.
    """
    found = sorted(glob.glob(os.path.join(root, "docs", "acceptance", "evidence", "delivery-*",
                                          "package-check.json")), key=os.path.getmtime)
    if not found:
        return None
    try:
        with open(found[-1], encoding="utf-8") as handle:
            return (json.load(handle) or {}).get("host_path")
    except (OSError, ValueError):
        return None


def delivery_dir_of(command):
    """Каталог поставки по команде записи: `<...>/artifacts/<поставка>/KompasMcp.Host.exe`."""
    return os.path.dirname(os.path.abspath(command))


def measurement_path_for(delivery_dir):
    """`package-check.json` этой поставки.

    Путь выводится ИЗ ИМЕНИ КАТАЛОГА ПОСТАВКИ тем же правилом, что у `scripts/verify-delivery.py`:
    `artifacts/publish-<стадия>` → `docs/acceptance/evidence/delivery-<стадия>/package-check.json`.

    INVARIANT: this reads where `verify-delivery.py` WRITES, not where it used to write. MEASURED:
    the report lives under the permanent evidence root since that instrument moved it there, so a
    `scratch/mcp-smoke/...` path named a file nothing creates - and `scratch/` is cleaned anyway.
    History: docs/decisions/tests.md#evidence-rebuild
    """
    name = os.path.basename(os.path.normpath(delivery_dir))
    stage = name[len("publish-"):] if name.startswith("publish-") else name
    return os.path.join(ROOT, "docs", "acceptance", "evidence", delivery_dir_name(stage),
                        "package-check.json")


def delivery_dir_name(stage):
    """Evidence directory of a delivery stage: `delivery-<stage>` - the same rule as the other
    instrument, kept here rather than imported because both are standalone scripts."""
    return stage if stage.startswith("delivery-") else "delivery-" + stage


def passport_for_delivery(measurement):
    """Паспорт ЭТОЙ поставки, если издан. Признак — хеш Host.dll, а не время изменения файла.

    Паспорт — ПРОИЗВОДНЫЙ документ, и наряд §0.4 запрещает издавать его до повторной клиентской
    приёмки. Поэтому «паспорта нет» здесь — ЗАКОННОЕ состояние, а не отказ: опознание берётся из
    измерения поставки. Паспорт, описывающий ДРУГУЮ поставку, не подставляется молча.
    """
    target = (measurement or {}).get("host_dll_sha256")
    if not target:
        return None
    for path in sorted(glob.glob(os.path.join(ROOT, "docs", "acceptance", "*", "delivery-passport.json"))):
        try:
            with open(path, encoding="utf-8") as fh:
                package = (json.load(fh).get("package") or {})
        except (OSError, ValueError):
            continue
        if package.get("host_dll_sha256") == target:
            return path
    return None


IDENTITY_FIELDS = ("host_sha256", "host_dll_sha256", "tools_count")


def delivery_identity(command, passport_arg):
    """Delivery identity for `E03`/`E03b`/`E07`: the fields and the source they came from.

    An explicit `--passport` is an operand: taken as given, and a missing file is a refusal. An entry
    through `<InstallRoot>/current` is resolved by the shared rule (`localconfig.client_delivery`):
    installation tag first, then the passport by tag - a junction name is not a delivery name.
    Otherwise the delivery measurement is mandatory (nothing else identifies it) and an issued
    passport joins only if it describes the SAME delivery; a disagreement is a named refusal, since
    picking one of the two would compare an entry with the numbers of another delivery.
    Returns `(identity, source, passport, measurement, installed | None, refusal | None)`.
    """
    delivery_dir = delivery_dir_of(command)
    if passport_arg:
        passport_path = os.path.abspath(passport_arg)
        if not os.path.isfile(passport_path):
            return None, None, None, None, None, f"указан --passport, но файла нет: {passport_path}"
        with open(passport_path, encoding="utf-8") as fh:
            package = (json.load(fh).get("package") or {})
        return ({f: package.get(f) for f in IDENTITY_FIELDS}, passport_path, passport_path,
                None, None, None)
    installed, problem = client_delivery(command, ROOT)
    if installed is None:
        return None, None, None, None, None, problem
    if installed["passport"]:
        with open(installed["passport"], encoding="utf-8") as fh:
            package = (json.load(fh).get("package") or {})
        return ({f: package.get(f) for f in IDENTITY_FIELDS}, installed["passport"],
                installed["passport"], None, installed, None)
    measure_path = measurement_path_for(delivery_dir)
    measurement = None
    if os.path.isfile(measure_path):
        with open(measure_path, encoding="utf-8-sig") as fh:
            measurement = json.load(fh)
    if measurement is None:
        return None, None, None, None, None, (
            f"поставку нечем опознать: нет ни паспорта поставки {installed['evidence_dir']}, "
            f"ни измерения {measure_path}, ни --passport.\n"
            f"         Переснимите: python scripts\\verify-delivery.py --delivery {delivery_dir}")
    passport_path = passport_for_delivery(measurement)
    if passport_path is None:
        # Паспорт не издан — законное состояние (наряд §0.4), а не пробел: опознание из измерения.
        return ({f: measurement.get(f) for f in IDENTITY_FIELDS}, measure_path, None,
                measure_path, installed, None)
    with open(passport_path, encoding="utf-8") as fh:
        package = (json.load(fh).get("package") or {})
    mismatch = [f for f in IDENTITY_FIELDS if package.get(f) != measurement.get(f)]
    if mismatch:
        return None, None, passport_path, measure_path, None, (
            "паспорт и измерение поставки РАСХОДЯТСЯ — опознание неоднозначно: " + ", ".join(
                f"{f} (паспорт {package.get(f)!r} / измерение {measurement.get(f)!r})" for f in mismatch))
    return ({f: package.get(f) for f in IDENTITY_FIELDS}, passport_path, passport_path,
            measure_path, installed, None)


# DOC: the Host answers `running` with the warning "повторите тот же вызов с тем же operation_id"
#   (src/KompasMcp.Host/ToolInvoker.cs); docs/operator-guide/mcp-config.md calls that repeat "опрос";
#   docs/02_TOOL_CONTRACTS.md §SESSION_RELEASE_BUSY says a mutation over `sync_budget_ms` keeps
#   running inside COM.
# INVARIANT: `running` is a documented continuation, NOT a refusal: E10 repeats the SAME call with the
#   SAME operation_id until the status leaves `running`, bounded by the budget below. Only the
#   operation's outcome decides PASS/FAIL; exhausting the budget is a FAIL naming how long it waited.
# History: docs/decisions/releases.md#client-entry-running
CONNECT_RUNNING_BUDGET_S = 240.0
CONNECT_RUNNING_POLL_S = 5.0


def await_connect(call, arguments, budget_s=CONNECT_RUNNING_BUDGET_S, poll_s=CONNECT_RUNNING_POLL_S,
                  sleep=time.sleep):
    """Poll `kompas_connect` while it answers `running`; return `(envelope, waits, waited_s)`.

    The SAME `arguments` mapping is passed on every repeat, so the `operation_id` is the same one -
    that is what makes a repeat a poll of one operation rather than a second launch. `sleep` is
    injectable so the self-test exercises both halves (waited-out and budget-exhausted) without
    waiting in real time.
    """
    envelope = call("kompas_connect", arguments)
    waits, waited = 0, 0.0
    while envelope.get("status") == "running" and waited < budget_s:
        sleep(poll_s)
        waited += poll_s
        waits += 1
        envelope = call("kompas_connect", arguments)
    return envelope, waits, waited


def self_test():
    """The `running` branch, on a substituted answer and without a live KOMPAS.

    Both halves of one rule: a `running` answer that turns `succeeded` must be waited out with the
    same `operation_id`, and a `running` answer that never leaves `running` must stop at the budget
    and stay `running` - the row then reports a named refusal rather than a bare FAIL.
    """
    failures = []
    checks = 0

    def check(name, condition, detail=""):
        nonlocal checks
        checks += 1
        print(f"  [{'PASS' if condition else 'FAIL'}] {name}" + (f" - {detail}" if detail else ""))
        if not condition:
            failures.append(name)

    seen = []

    def answered(script):
        answers = list(script)

        def call(tool, arguments):
            seen.append((tool, arguments.get("operation_id")))
            return answers.pop(0) if answers else {"status": "running"}

        return call

    arguments = {"mode": "launch", "operation_id": "op-1"}
    envelope, waits, waited = await_connect(
        answered([{"status": "running"}, {"status": "running"}, {"status": "succeeded"}]),
        arguments, budget_s=60.0, poll_s=5.0, sleep=lambda _seconds: None)
    check("running ожидается, а не считается отказом", envelope.get("status") == "succeeded")
    check("ожиданий ровно два", waits == 2, f"waits={waits}")
    check("ждали два опроса по 5 с", waited == 10.0, f"waited={waited}")
    check("повтор идёт с ТЕМ ЖЕ operation_id",
          {op for _tool, op in seen} == {"op-1"} and len(seen) == 3, str(seen))
    check("повтор идёт тем же инструментом",
          {tool for tool, _op in seen} == {"kompas_connect"}, str(seen))

    seen.clear()
    envelope, waits, waited = await_connect(answered([{"status": "running"}] * 100), arguments,
                                            budget_s=20.0, poll_s=5.0, sleep=lambda _seconds: None)
    check("незавершающийся running останавливается по сроку",
          envelope.get("status") == "running" and waits == 4 and waited == 20.0,
          f"status={envelope.get('status')} waits={waits} waited={waited}")
    check("первый вызов и четыре повтора посчитаны", len(seen) == 5, f"вызовов={len(seen)}")

    # The client record is a dsh profile patch layer. A missing, duplicated or unsupported entry is a
    # refusal with a reason: an empty record would read as "the client runs nothing", which is a
    # different fact. The layer is built HERE, so the control measures the rule, not this machine.
    #
    # DOC: `@deepseek-ai/dsh-base` README, "Changing the defaults" - a NEW line exists only inside
    # `insert`; a flat `- id:` item is applied as a patch of an EXISTING line by id. MEASURED: the flat
    # form was read as a present entry while dsh mounted nothing.
    # History: docs/decisions/tests.md#dsh-insert-form
    import tempfile

    dsh_sample = (
        "- insert:\n"
        "    - id: mcp-other\n"
        "      name: '@deepseek-ai/dsh-mcp-client'\n"
        "      config:\n"
        "        serverName: other\n"
        "        transport: stdio\n"
        "        command: C:\\install\\other.exe\n"
        "    - id: mcp-kompas\n"
        "      name: '@deepseek-ai/dsh-mcp-client'\n"
        "      config:\n"
        "        serverName: kompas\n"
        "        transport: stdio\n"
        "        command: C:\\install\\current\\KompasMcp.Host.exe\n"
        "        args: ['--config', 'D:\\Kompas Data\\A B\\kompas.json']\n"
        "        env:\n"
        "          KOMPAS_MCP_LOG: C:\\logs\\host.jsonl\n"
    )
    flat_sample = (
        "- id: mcp-kompas\n"
        "  name: '@deepseek-ai/dsh-mcp-client'\n"
        "  config:\n"
        "    serverName: kompas\n"
        "    transport: stdio\n"
        "    command: C:\\install\\current\\KompasMcp.Host.exe\n"
    )
    with tempfile.TemporaryDirectory(prefix="_client-entry-dsh-") as scratch:
        path = os.path.join(scratch, "cordis.patch.yml")

        def write(text):
            with open(path, "w", encoding="utf-8") as handle:
                handle.write(text)

        write(dsh_sample)
        entry, problem = dsh_mcp_entry(path, "kompas")
        check("запись dsh разобрана: команда, аргументы, переменная окружения",
              entry is not None and entry["command"].endswith("KompasMcp.Host.exe")
              and entry["args"] == ["--config", "D:\\Kompas Data\\A B\\kompas.json"]
              and "KOMPAS_MCP_LOG" in entry["env"], str(problem))
        entry, problem = dsh_mcp_entry(path, "absent")
        check("нет записи - отказ называет файл и то, что в нём есть",
              entry is None and "нет записи" in problem and "mcp-other/other" in problem, str(problem))
        write(dsh_sample.replace("serverName: other", "serverName: kompas"))
        entry, problem = dsh_mcp_entry(path, "kompas")
        check("две записи одного serverName - отказ, а не выбор первой",
              entry is None and "несколько записей" in problem, str(problem))
        write(flat_sample)
        entry, problem = dsh_mcp_entry(path, "kompas")
        check("плоская запись верхнего уровня - FAIL с подсказкой формы insert",
              entry is None and "ПЛОСКОЙ" in (problem or "") and "insert" in (problem or ""),
              str(problem))
        write("- id: broken\n  just text\n")
        entry, problem = dsh_mcp_entry(path, "kompas")
        check("неподдерживаемый слой - отказ с причиной, а не пустая запись",
              entry is None and "ValueError" in (problem or ""), str(problem))

    # The Antigravity record is a JSON file with a root `mcpServers` map; the reader returns the same
    # entry shape as the dsh one, and every way the client would NOT launch the server is a refusal
    # with a reason instead of a found entry. THE FILE IS BUILT HERE.
    with tempfile.TemporaryDirectory(prefix="_client-entry-antigravity-") as scratch:
        path = os.path.join(scratch, "mcp_config.json")

        def write_ag(text):
            with open(path, "w", encoding="utf-8") as handle:
                handle.write(text)

        write_ag(json.dumps({"mcpServers": {"kompas": {
            "command": "C:\\install\\current\\KompasMcp.Host.exe",
            "args": ["--config", "D:\\Kompas Data\\A B\\kompas.json"],
            "env": {"KOMPAS_MCP_LOG": "C:\\logs\\host.jsonl"},
            "cwd": "C:\\install"}}}, ensure_ascii=False))
        entry, problem = antigravity_mcp_entry(path, "kompas")
        check("запись Antigravity разобрана: команда, аргументы, окружение и cwd",
              entry is not None and entry["command"].endswith("KompasMcp.Host.exe")
              and entry["args"] == ["--config", "D:\\Kompas Data\\A B\\kompas.json"]
              and "KOMPAS_MCP_LOG" in entry["env"] and entry["cwd"] == "C:\\install", str(problem))

        entry, problem = antigravity_mcp_entry(path, "absent")
        check("нет записи Antigravity - отказ называет файл и то, что в нём есть",
              entry is None and "нет записи" in problem and "kompas" in problem, str(problem))

        write_ag(json.dumps({"mcpServers": {"kompas": {"serverUrl": "https://example.com/mcp/"}}}))
        entry, problem = antigravity_mcp_entry(path, "kompas")
        check("удалённая запись Antigravity - отказ: KompasMCP локальный stdio",
              entry is None and "serverUrl" in problem, str(problem))

        write_ag(json.dumps({"mcpServers": {"kompas": {"command": "x", "disabled": True}}}))
        entry, problem = antigravity_mcp_entry(path, "kompas")
        check("отключённая запись Antigravity - отказ, а не найденная запись",
              entry is None and "disabled" in problem, str(problem))

        write_ag(json.dumps({"mcpServers": {"kompas": {"command": "x", "args": "not-a-list"}}}))
        entry, problem = antigravity_mcp_entry(path, "kompas")
        check("args не список строк - отказ с причиной", entry is None and "args" in problem,
              str(problem))

        write_ag("not json")
        entry, problem = antigravity_mcp_entry(path, "kompas")
        check("нечитаемый файл Antigravity - отказ, а не пустая запись",
              entry is None and "JSONDecodeError" in problem, str(problem))

    entry, problem = antigravity_mcp_entry(os.path.join(tempfile.gettempdir(), "_absent-mcp.json"),
                                           "kompas")
    check("нет файла записи Antigravity - отказ называет файл",
          entry is None and "FileNotFoundError" in problem, str(problem))
    check("файл Antigravity по умолчанию - глобальная запись ~/.gemini/config",
          antigravity_config_path("C:\\profiles\\u").replace("\\", "/").endswith(
              ".gemini/config/mcp_config.json"), antigravity_config_path("C:\\profiles\\u"))

    # The measurement is read from the PERMANENT evidence root, where `verify-delivery.py` writes it:
    # a path under `scratch/` names a file nothing creates, and `scratch/` is cleaned.
    measured = measurement_path_for(os.path.join(ROOT, "artifacts", "publish-v0.10.0-f679843"))
    check("измерение поставки ищется в постоянном каталоге доказательств",
          measured.replace("\\", "/").endswith(
              "docs/acceptance/evidence/delivery-v0.10.0-f679843/package-check.json"), measured)
    rel_measured = os.path.relpath(measured, ROOT).replace("\\", "/")
    check("измерение поставки не ищется в scratch/",
          "scratch" not in rel_measured.split("/"), rel_measured)

    # The command to write is read from the newest measurement, not hardcoded: the stop before client
    # acceptance has to name a path that a measurement described. THE TREE IS BUILT HERE.
    with tempfile.TemporaryDirectory(prefix="_client-entry-expected-") as scratch:
        for folder, host in (("delivery-old", "C:\\old\\KompasMcp.Host.exe"),
                             ("delivery-new", "C:\\new\\KompasMcp.Host.exe")):
            directory = os.path.join(scratch, "docs", "acceptance", "evidence", folder)
            os.makedirs(directory)
            path = os.path.join(directory, "package-check.json")
            with open(path, "w", encoding="utf-8") as handle:
                json.dump({"host_path": host}, handle)
            os.utime(path, (1, 1) if folder == "delivery-old" else None)
        check("ожидаемая команда записи - Host самой свежей измеренной поставки",
              expected_command(scratch) == "C:\\new\\KompasMcp.Host.exe", str(expected_command(scratch)))
        check("без измерений ожидаемая команда не выдумывается",
              expected_command(os.path.join(scratch, "empty")) is None)

    # The `current` layout: the junction name is not a delivery name, so the tag decides which
    # passport describes the installed delivery. THE TREE IS BUILT HERE - a control reading a real
    # installation would measure that machine, not the rule.
    import shutil
    import tempfile

    with tempfile.TemporaryDirectory(prefix="_client-entry-selftest-") as scratch:
        install = os.path.join(scratch, "install")
        repo = os.path.join(scratch, "repo")
        os.makedirs(os.path.join(install, "current"))
        os.makedirs(os.path.join(install, "versions", "v9.9.9"))
        passport_dir = os.path.join(repo, "docs", "acceptance", "delivery-v9.9.9-selftest")
        evidence_dir = os.path.join(repo, "docs", "acceptance", "evidence",
                                    "delivery-v9.9.9-selftest")
        os.makedirs(passport_dir)
        os.makedirs(evidence_dir)
        with open(os.path.join(install, "installed.json"), "w", encoding="utf-8") as fh:
            json.dump({"tag": "v9.9.9"}, fh)
        with open(os.path.join(passport_dir, "delivery-passport.json"), "w", encoding="utf-8") as fh:
            json.dump({"package": {"host_sha256": "a", "host_dll_sha256": "b", "tools_count": 1}}, fh)
        command = os.path.join(install, "current", "KompasMcp.Host.exe")

        info, problem = client_delivery(command, repo)
        check("запись через current разрешена в versions/<тег>",
              info is not None and os.path.normcase(info["version_dir"]) == os.path.normcase(
                  os.path.join(install, "versions", "v9.9.9")), str(problem or (info or {}).get("tag")))
        check("по тегу найден паспорт поставки и её каталог доказательств",
              info is not None and os.path.normcase(info["passport"]) == os.path.normcase(
                  os.path.join(passport_dir, "delivery-passport.json"))
              and os.path.normcase(info["evidence_dir"]) == os.path.normcase(evidence_dir),
              str(problem or (info or {}).get("passport")))

        shutil.move(os.path.join(passport_dir, "delivery-passport.json"),
                    os.path.join(scratch, "passport-moved.json"))
        info, problem = client_delivery(command, repo)
        check("нет паспорта поставки - отказ с причиной, а не поиск delivery-current",
              info is None and "паспорт поставки v9.9.9 не найден" in problem
              and "delivery-current" not in problem, str(problem))

        os.remove(os.path.join(install, "installed.json"))
        info, problem = client_delivery(command, repo)
        check("тег не найден - отказ с причиной, а не догадка по имени каталога",
              info is None and "тег установки не найден" in problem, str(problem))

    # Arguments are parsed before any check: --help and an unknown flag must not create or overwrite
    # a report. The config is deliberately absent, so a regression would fail before launching Host.
    with tempfile.TemporaryDirectory(prefix="_client-entry-args-") as scratch:
        script = os.path.abspath(__file__)
        absent_config = os.path.join(scratch, "absent-config.yml")
        for label, argv, expected_code in (
            ("--help", ["--help", "--config", absent_config,
                        "--out", os.path.join(scratch, "help.json")], 0),
            ("неизвестный флаг", ["--definitely-unknown", "--config", absent_config,
                                  "--out", os.path.join(scratch, "unknown.json")], 2),
        ):
            out_path = argv[-1]
            completed = subprocess.run([sys.executable, "-I", script] + argv,
                                       stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                       timeout=60)
            check(f"{label}: код {expected_code} и файл не создан",
                  completed.returncode == expected_code and not os.path.exists(out_path),
                  f"код={completed.returncode}, есть={os.path.exists(out_path)}")

        out_path = os.path.join(scratch, "report", "client-entry-check.json")
        report = {"client": "test", "rows": [{"id": "T01", "verdict": "PASS"}],
                  "recorded_host_dll_sha256": "a" * 64}
        with contextlib.redirect_stdout(io.StringIO()):
            code = finish(report, out_path)
        check("отчёт пишется в названный временный путь",
              code == 0 and os.path.isfile(out_path), out_path)

        foreign = {"client": "test", "rows": [{"id": "T01", "verdict": "PASS"}],
                   "recorded_host_dll_sha256": "b" * 64}
        with open(out_path, "w", encoding="utf-8") as fh:
            json.dump(foreign, fh)
        with open(out_path, encoding="utf-8") as fh:
            before = fh.read()
        with contextlib.redirect_stdout(io.StringIO()):
            code = finish(report, out_path)
        with open(out_path, encoding="utf-8") as fh:
            unchanged = fh.read() == before
        check("отчёт другой поставки не затирается без --force",
              code != 0 and unchanged, f"код={code}")
        with contextlib.redirect_stdout(io.StringIO()):
            code = finish(report, out_path, force=True)
        with open(out_path, encoding="utf-8") as fh:
            written = json.load(fh)
        check("--force разрешает перезапись",
              code == 0 and written.get("recorded_host_dll_sha256") == "a" * 64, f"код={code}")

    print(f"\nСамопроверка прибора: {checks} проверок, "
          f"{len(failures)} FAIL" + (f" - {failures}" if failures else ""))
    return 1 if failures else 0


def main(argv=None):
    args = parse_args(argv)
    if args.self_test:
        return self_test()
    client_kind = args.client
    client_label, default_config, read_entry = CLIENTS[client_kind]
    config_path = os.path.abspath(args.config or default_config())
    wanted = args.name or "kompas"
    passport_arg = args.passport
    out_arg = args.out
    force = args.force
    passport_path = os.path.abspath(passport_arg) if passport_arg else newest_passport()
    # Отчёт ложится рядом с паспортом, по которому сверяли: иначе проверка новой поставки
    # перезаписывала бы отчёт предыдущей. Паспорт ЭТОЙ поставки не издан — рядом с ИЗМЕРЕНИЕМ
    # поставки; умолчание уточняется ниже, когда опознание уже разрешено. Ранние отказы (нет
    # конфигурации, нет записи, нет команды) печатают отчёт по прежнему пути — он не должен
    # пропасть из-за того, что предмет не опознан.
    out = os.path.abspath(out_arg) if out_arg else os.path.join(os.path.dirname(passport_path),
                                                                "client-entry-check.json")

    rows = []

    def row(cid, description, ok, detail=""):
        rows.append({"id": cid, "description": description, "verdict": "PASS" if ok else "FAIL", "detail": detail})
        print(f"  [{'PASS' if ok else 'FAIL':4}] {cid:5} {description}" + (f"\n         {detail[:240]}" if detail else ""))
        return ok

    report = {"client": client_label, "client_kind": client_kind, "profile": config_path,
              "rows": rows, "calls": []}

    entry, entry_problem = read_entry(config_path, wanted)
    if entry is None:
        want = expected_command()
        report["expected_command"] = want
        detail = entry_problem + (f"; ожидается запись с command={want}" if want else "")
        row("E01", f"запись сервера '{wanted}' есть в файле клиента {client_label}", False, detail)
        return finish(report, out, force)

    command = entry.get("command")
    extra_args = entry.get("args") or []
    report["entry"] = {"server_name": entry.get("server_name"), "plugin_id": entry.get("id"),
                       "plugin": entry.get("plugin"), "transport": entry.get("transport"),
                       "command": command, "args": extra_args,
                       "env_keys": sorted((entry.get("env") or {}).keys()),
                       "cwd": entry.get("cwd")}
    row("E01", f"запись '{wanted}' найдена и разобрана", True,
        f"файл={config_path} transport={entry.get('transport')} "
        f"command={command} args={extra_args}")

    exists = bool(command) and os.path.isfile(command)
    row("E02", "команда записи — существующий файл (транспорт stdio)", exists,
        f"command={command} transport={entry.get('transport')}")
    if not exists:
        return finish(report, out, force)

    identity, identity_path, identity_passport, identity_measure, installed, identity_problem = \
        delivery_identity(command, passport_arg)
    report["identity"] = {
        "source": identity_path,
        "passport": identity_passport,
        "measurement": identity_measure,
        "layout": ({"tag": installed["tag"], "version_dir": installed["version_dir"],
                    "evidence_dir": installed["evidence_dir"],
                    "resolved_from": installed["source"]} if installed else None),
        "note": ("паспорт ЭТОЙ поставки не издан — опознание взято измерением поставки. Это законное "
                 "состояние: наряд §0.4 запрещает издавать паспорт до повторной клиентской приёмки"
                 if identity is not None and identity_passport is None else None),
    }
    if identity is None:
        row("E03", "поставка для сверки опознана", False, identity_problem)
        row("E03b", "поставка для сверки опознана", False, identity_problem)
        report["identity_problem"] = identity_problem
        return finish(report, out, force)
    if out_arg is None:
        out = (os.path.join(installed["evidence_dir"], "installed", "client-entry-check.json")
               if installed else os.path.join(os.path.dirname(identity_path),
                                              "client-entry-check.json"))
    print(f"  опознание поставки: {identity_path}"
          + (f" (паспорт ЭТОЙ поставки: {identity_passport})" if identity_passport
             else " (паспорт ЭТОЙ поставки не издан — опознание измерением)"))
    if installed:
        print(f"  установка: {installed['version_dir']} (тег {installed['tag']}, "
              f"источник {installed['source']})")

    recorded = identity.get("host_sha256")
    actual = vd.sha256_of(command)
    report["command_sha256"] = actual
    report["recorded_host_sha256"] = recorded
    if recorded:
        row("E03", "запись указывает на тот же Host, что принят в поставке", actual == recorded,
            f"запись {actual} / поставка {recorded} [{identity_path}]")
    else:
        row("E03", "хеш поставки для сверки найден", False, f"нет в {identity_path}")

    # E03 сверяет apphost-ЗАГЛУШКУ. Он одинаков у ВСЕХ поставок: `KompasMcp.Host.exe` — apphost,
    # который не пересобирается при правке кода, поэтому расхождение поставок он поймать НЕ может.
    # это и произошло: E03 давал PASS, пока запись вела на прежнюю поставку
    # (`publish-b2-20260918-b2closed`), а паспорт описывал новую. Настоящая опора — хеш РАБОЧЕЙ
    # `.dll` рядом с записью: доказательство поставки это `.dll`, а `.exe` — только обёртка.
    dll_path = os.path.join(os.path.dirname(command), "KompasMcp.Host.dll")
    recorded_dll = identity.get("host_dll_sha256")
    actual_dll = vd.sha256_of(dll_path) if os.path.isfile(dll_path) else None
    report["host_dll_sha256"] = actual_dll
    report["recorded_host_dll_sha256"] = recorded_dll
    same_delivery = bool(recorded_dll) and actual_dll == recorded_dll
    if recorded_dll:
        detail = f"запись {actual_dll} / поставка {recorded_dll} [{identity_path}]"
        if not same_delivery:
            # Расхождение может означать и «запись ведёт не туда», и «взят документ другой
            # поставки». Различить их прибор обязан сам: иначе отказ читается как факт о продукте.
            detail += (f". Сверяли с {identity_path}; если он описывает ДРУГУЮ поставку, "
                       f"это дефект операнда, а не записи — укажите --passport паспорта этой поставки")
        row("E03b", "запись ведёт на ТУ ЖЕ поставку, что описывает опознание (хеш Host.dll)",
            same_delivery, detail)
    else:
        row("E03b", "хеш рабочей .dll поставки для сверки найден", False, f"нет в {identity_path}")

    # Пути — только те аргументы, что на путь похожи. Первая редакция считала путём КАЖДЫЙ
    # аргумент и объявила отказом флаг `--config`: проверка описывала себя, а не запись.
    def looks_like_path(value):
        return bool(value) and not value.startswith("-") and ("\\" in value or "/" in value or ":" in value)

    relative = [a for a in [command] + list(extra_args) if looks_like_path(a) and not os.path.isabs(a)]
    row("E04", "в записи нет относительных путей", not relative,
        f"относительные: {relative}" if relative else "все пути абсолютные")

    env_from_entry = entry.get("env") or {}
    worker_env = env_from_entry.get("KOMPAS_MCP_WORKER_PATH") or os.environ.get("KOMPAS_MCP_WORKER_PATH")
    row("E05", "KOMPAS_MCP_WORKER_PATH не задан (Worker берётся рядом с Host)", not worker_env,
        f"задан: {worker_env}" if worker_env else "не задан ни в записи, ни в окружении")

    # Рабочий каталог — домашний: клиент не обещает никакого другого, а значит запись не имеет права
    # на него полагаться.
    home = os.path.expanduser("~")
    child_env = dict(os.environ)
    child_env.update({k: str(v) for k, v in env_from_entry.items()})

    # Журналы сервера уводим в каталог проверки. Запись передаёт серверу `--config`, а его
    # `log_path` — тот же `scratch/logs/host.jsonl`, куда пишет сервер клиента. Без этой подмены
    # проверка обрезает журнал измеряемого клиентского сеанса (измерено).
    launch_args = list(extra_args)
    config_value = None
    if "--config" in launch_args:
        index = launch_args.index("--config")
        if index + 1 < len(launch_args):
            config_value = launch_args[index + 1]
    if config_value and os.path.isfile(config_value):
        isolated = isolate_config(config_value, out)
        launch_args[launch_args.index("--config") + 1] = isolated
        report["config_for_launch"] = isolated
        report["logs_isolated"] = True
        row("E06a", "журналы сервера уведены из общего файла клиента", True,
            f"подставлена копия конфигурации: {isolated}")
    else:
        report["logs_isolated"] = False
        row("E06a", "журналы сервера уведены из общего файла клиента", False,
            f"конфигурация сервера не найдена: {config_value}")

    client = vd.Host(command, extra_args=launch_args, cwd=home, env=child_env)
    try:
        init = client.call("initialize", {
            "protocolVersion": "2025-06-18",
            "capabilities": {},
            "clientInfo": {"name": "verify-client-entry", "version": "0"},
        })
        info = init.get("serverInfo", {})
        row("E06", "initialize проходит: сервер отвечает по stdio из домашнего каталога",
            bool(info.get("name")), f"cwd={home} serverInfo={json.dumps(info, ensure_ascii=False)}")
        client.notify("notifications/initialized")

        tools = client.call("tools/list", {}).get("tools", [])
        names = sorted(t["name"] for t in tools)
        report["tools_count"] = len(names)
        report["tools"] = names
        expected = identity.get("tools_count")
        # Сверка с документом ДРУГОЙ поставки ничего не измеряет: совпавшее число инструментов у
        # двух поставок — совпадение, а не подтверждение (у обеих по 36). Признак сравнимости —
        # E03b, хеш рабочей `.dll`.
        if not same_delivery:
            row("E07", "tools/list отвечает и совпадает с принятой поставкой", False,
                f"сравнение с опознанием ДРУГОЙ поставки: запись Host.dll {actual_dll}, "
                f"опознание {recorded_dll}; инструментов {len(names)}, в опознании {expected}. "
                f"Число инструментов совпасть может и при чужой поставке — судить по нему нельзя.")
        else:
            row("E07", "tools/list отвечает и совпадает с принятой поставкой",
                bool(names) and (expected is None or len(names) == expected),
                f"инструментов {len(names)}, в опознании поставки {expected} [{identity_path}]")

        def call(tool, arguments, timeout=180):
            is_error, envelope, raw = client.tool(tool, arguments, timeout=timeout)
            report["calls"].append({"tool": tool, "arguments": arguments, "is_error": is_error,
                                    "envelope": envelope})
            return envelope or {}

        health = call("kompas_health", {"detail": "diagnostic"})
        row("E08", "kompas_health отвечает без подключения к КОМПАС",
            (health.get("status") == "succeeded"), f"status={health.get('status')}")

        caps = call("kompas_capabilities", {})
        caps_result = caps.get("result") or {}
        # `capabilities` отдаёт окружение, а не список инструментов: первая редакция печатала
        # «инструментов_поддержано=0», то есть выдуманное поле. Печатаем то, что там есть.
        row("E09", "kompas_capabilities отвечает",
            (caps.get("status") == "succeeded"),
            f"status={caps.get('status')} worker={caps_result.get('worker_runtime')} "
            f"process={caps_result.get('process_bitness')} local_server={caps_result.get('local_server')} "
            f"running_instances={caps_result.get('running_instances')}")

        # A cold KOMPAS start can outlast `sync_budget_ms`, so the first answer is often `running`.
        # That answer is polled, not refused: see `await_connect` and the DOC/INVARIANT block above.
        connect_op = str(uuid.uuid4())
        connect_args = {"mode": "launch", "make_visible": False, "operation_id": connect_op}
        connect, waits, waited = await_connect(lambda tool, args: call(tool, args, timeout=300),
                                               connect_args)
        connect_result = connect.get("result") or {}
        app_id = connect.get("application_id") or connect_result.get("application_id")
        report["connect_wait"] = {"operation_id": connect_op, "waits": waits,
                                  "waited_s": round(waited, 1), "last_status": connect.get("status")}
        evidence = (f"app_id={app_id} ownership={connect_result.get('ownership')} "
                    f"pid={connect_result.get('process_id')}; ответов running={waits}, "
                    f"ждали={waited:.0f} с, последний статус={connect.get('status')}")
        if connect.get("status") == "running":
            row("E10", "kompas_connect(launch) поднимает сеанс КОМПАС", False,
                f"общий срок ожидания исчерпан: ждали {waited:.0f} с, последний статус running; "
                f"operation_id={connect_op}")
        else:
            row("E10", "kompas_connect(launch) поднимает сеанс КОМПАС",
                (connect.get("status") == "succeeded") and bool(app_id), evidence)

        if app_id:
            created = call("kompas_create_document", {"application_id": app_id, "kind": "part",
                                                     "name": "entry-check",
                                                     "operation_id": str(uuid.uuid4())}, timeout=300)
            doc_id = created.get("document_id") or (created.get("result") or {}).get("document_id")
            row("E11", "kompas_create_document создаёт деталь через этот же запуск",
                (created.get("status") == "succeeded") and bool(doc_id), f"document_id={doc_id}")

            if doc_id:
                context = call("kompas_get_context", {"document_id": doc_id, "detail": "minimal"})
                result = context.get("result") or {}
                report["model"] = {"document_id": doc_id, "revision": context.get("revision_after")}
                row("E12", "kompas_get_context читает контекст и ревизию",
                    (context.get("status") == "succeeded"),
                    f"ревизия={context.get('revision_after')} kind={result.get('kind')}")

            disconnect = call("kompas_disconnect", {"application_id": app_id,
                                                   "close_owned_application": True,
                                                   "operation_id": str(uuid.uuid4())}, timeout=180)
            row("E13", "kompas_disconnect закрывает только свой экземпляр КОМПАС",
                disconnect.get("status") == "succeeded", f"status={disconnect.get('status')}")
    except Exception as exc:  # noqa: BLE001 — отчёт обязан появиться даже при сбое проверки
        # Иначе сбой проверки неотличим от «отчёта нет»: падение скрипта не должно прятать
        # уже собранные строки.
        row("E99", "проверка дошла до конца без исключения", False, f"{type(exc).__name__}: {exc}")
    finally:
        client.close()

    report["stderr_tail"] = client.tail()
    return finish(report, out, force)


def overwrite_refusal(out, report):
    """Why an existing report must not be overwritten, or None when writing is allowed.

    INVARIANT: a report naming a different delivery is not replaced without --force. The identity
    named in a report is the Host.dll hash it recorded; a report that names no delivery or cannot
    be read is not proof of the current one when it is overwritten.
    History: docs/decisions/releases.md#client-entry-arguments
    """
    if not os.path.exists(out):
        return None
    try:
        with open(out, encoding="utf-8-sig") as fh:
            previous = json.load(fh)
    except (OSError, ValueError) as exc:
        return (f"существующий отчёт {out} не читается ({type(exc).__name__}) — нельзя "
                "подтвердить, что это та же поставка")
    if not isinstance(previous, dict):
        return f"существующий отчёт {out} не является объектом — нельзя подтвердить поставку"
    named = previous.get("recorded_host_dll_sha256")
    if not named:
        return None
    current = report.get("recorded_host_dll_sha256")
    if not current:
        return (f"существующий отчёт {out} называет поставку Host.dll {named[:12]}…, а эта "
                "проверка поставку не опознала — подтвердить, что это та же поставка, нечем")
    if current != named:
        return (f"существующий отчёт {out} называет поставку Host.dll {named[:12]}…, а "
                f"проверяется {current[:12]}…")
    return None


def finish(report, out, force=False):
    refusal = overwrite_refusal(out, report)
    if refusal and not force:
        print("\nОТКАЗ: " + refusal + ". Укажите --out для своего пути или --force, чтобы "
              "перезаписать осознанно")
        print("Отчёт: НЕ записан " + out)
        return 2
    os.makedirs(os.path.dirname(out), exist_ok=True)
    failed = [r for r in report["rows"] if r["verdict"] != "PASS"]
    report["verdict"] = "PASS" if report["rows"] and not failed else "FAIL"
    with open(out, "w", encoding="utf-8") as fh:
        json.dump(report, fh, ensure_ascii=False, indent=2)
    print(f"\nИтог: {report['verdict']} — строк {len(report['rows'])}, отказов {len(failed)}")
    print("Отчёт: " + out)
    return 0 if report["verdict"] == "PASS" else 1


if __name__ == "__main__":
    sys.exit(main())
