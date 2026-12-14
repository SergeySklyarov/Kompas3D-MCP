"""Сборка машинного отчёта о поставке из журналов прогонов.

Числа берутся из отчётов, а не переписываются руками: отчёт, набранный вручную, расходится с
прогоном ровно в тот момент, когда это важнее всего.

Порядок: сначала приёмка поставки её же бинарями, затем этот генератор.

    python scripts/mcp-smoke.py --host artifacts/publish-b2-20260918/KompasMcp.Host.exe \
        --config config/kompas-mcp.local.json --report scratch/mcp-smoke/delivery-20260918/<группа>.json
    python scripts/verify-delivery.py --delivery artifacts/publish-b2-20260918
    python scripts/verify-client-entry.py
    python scripts/make-delivery-passport.py

Клиентская приёмка (`docs/acceptance/delivery-20260918/client-acceptance.json`) — **отдельный**
результат и отдельный блок паспорта. Проверка записи отвечает на вопрос «запускается ли то, что
записано в конфиге»; клиентская приёмка — «видит ли агент инструменты и что они делают». Зелёный
исход одной не подтверждает другую, поэтому они лежат рядом и не заменяют друг друга.
"""

import collections
import contextlib
import datetime
import glob
import importlib.util
import io
import json
import os
import shutil
import sys

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

# INVARIANT: the installation measured by the passport is the one the shared root names, never a
# literal of this script. The facts below are hashes of a real file, so a wrong root would describe a
# foreign installation under the name of the delivered product.
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import kompas_install  # noqa: E402
from run_reports import FULL_RUN_REPORT  # noqa: E402


def find_root(start):
    """Корень ищется по файлу решения, а не по числу уровней: скрипт запускают и из scripts/, и из
    scratch/tmp/, и ошибка в счёте уровней молча указала бы на чужой каталог."""
    current = os.path.abspath(start)
    for _ in range(6):
        if os.path.exists(os.path.join(current, "KompasMcp.sln")):
            return current
        parent = os.path.dirname(current)
        if parent == current:
            break
        current = parent
    raise SystemExit("не найден корень репозитория (KompasMcp.sln)")


ROOT = find_root(os.path.dirname(os.path.abspath(__file__)))
# Значения по умолчанию описывают поставку (B2). Каждая следующая поставка задаёт свои
# каталоги ключами `--delivery/--reports/--out`: иначе паспорт новой поставки пришлось бы собирать
# копией скрипта, а копия расходится с оригиналом ровно тогда, когда это важнее всего.
DELIVERY = os.path.join(ROOT, "artifacts", "publish-b2-20260918")
REPORTS = os.path.join(ROOT, "scratch", "mcp-smoke", "delivery-20260918")
OUT_DIR = os.path.join(ROOT, "docs", "acceptance", "delivery-20260918")
# Имя прогона попадает в паспорт и в отчёты. По умолчанию выводится из каталога поставки, чтобы
# паспорт новой поставки не назывался именем прежней.
RUN_ID = "delivery-" + os.path.basename(DELIVERY)

# Клиентская приёмка ищется в двух местах: структурный результат там, где его назвал наряд (§6), и
# рядом с сырыми отчётами прогонов, где лежит client-entry-check.json. Порядок — приоритет.
CLIENT_ACCEPTANCE_PATHS = (
    os.path.join(OUT_DIR, "client-acceptance.json"),
    os.path.join(REPORTS, "client-acceptance.json"),
)

_spec = importlib.util.spec_from_file_location(
    "verify_delivery", os.path.join(ROOT, "scripts", "verify-delivery.py"))
vd = importlib.util.module_from_spec(_spec)
_saved_argv = sys.argv
sys.argv = ["verify-delivery.py"]
_spec.loader.exec_module(vd)
sys.argv = _saved_argv
sha256_of = vd.sha256_of
pe_machine = vd.pe_machine

# Правила сведения уровней и закрытия обязательного объёма читаются из ОДНОГО места. Своя копия
# здесь разошлась бы с клиентской приёмкой ровно тогда, когда расхождение опаснее всего.
_levels_spec = importlib.util.spec_from_file_location(
    "acceptance_levels", os.path.join(ROOT, "scripts", "acceptance-levels.py"))
levels = importlib.util.module_from_spec(_levels_spec)
_levels_spec.loader.exec_module(levels)


def load(name):
    # `utf-8-sig`, not `utf-8`: some group reports carry a BOM, and reading them as `utf-8` failed on
    # the BOM rather than on the report. A MISSING report is a NAMED refusal, not a FileNotFoundError
    # traceback: the reader must be told what is absent and which key names the directory.
    path = os.path.join(REPORTS, name)
    if not os.path.exists(path):
        raise SystemExit(
            "отчёта нет: " + rel(path) + "\n"
            "Каталог отчётов задаётся ключом --reports (сейчас: " + rel(REPORTS) + "). "
            "Доказательства приёмки поставки лежат в docs/acceptance/evidence/<дата>-<группа>-<коммит>/; "
            "укажите --reports <каталог, где лежат отчёты групп и package-check.json>.")
    with open(path, encoding="utf-8-sig") as fh:
        return json.load(fh)


def default_reports_dir():
    """Reports directory of a delivery, by default: a SEARCH, not a hardcoded path.

    INVARIANT: what tells a delivery's reports directory from a group's is `package-check.json` inside
    it (written by `verify-delivery.py`). MEASURED: a hardcoded `scratch/mcp-smoke/delivery-20260918`
    stopped resolving once `scratch/` was cleaned, and the passport without keys failed on the input
    instead of naming `--reports`. An empty result is NOT invented: the caller refuses and names the
    key. History: docs/decisions/tests.md#evidence-rebuild
    """
    roots = (os.path.join(ROOT, "docs", "acceptance", "evidence"),
             os.path.join(ROOT, "docs", "acceptance"),
             os.path.join(ROOT, "scratch", "mcp-smoke"))
    found = []
    for root in roots:
        if not os.path.isdir(root):
            continue
        for name in os.listdir(root):
            candidate = os.path.join(root, name)
            if os.path.isfile(os.path.join(candidate, "package-check.json")):
                found.append(candidate)
    return max(found, key=os.path.getmtime) if found else None


def report_path(name):
    """Path and file name of a group report, or `(None, None)` when the report is absent.

    INVARIANT: the full-run name is the constant the writer uses, never a literal copy here.
    MEASURED: the passport looked for `full.json`/`smoke-report.json` while `--all` wrote
    `smoke-all-report.json`, so a delivery bypassed the gap with a hard link, and a passport without
    one counted a partial set. History: docs/decisions/releases.md#full-run-report-name
    """
    candidates = (name + ".json", name + "-acceptance.json")
    if name == "full":
        candidates = (FULL_RUN_REPORT,)
    for candidate in candidates:
        path = os.path.join(REPORTS, candidate)
        if os.path.exists(path):
            return path, candidate
    return None, None


def full_run_report(directory):
    """Path of the full-run report, or a NAMED refusal saying where it was looked for.

    INVARIANT: the full run has exactly ONE file name, `FULL_RUN_REPORT`, and a report set without
    it is not a delivery. MEASURED: an absent report used to reach the verdict as `rows 0`, so a
    wrong file name read as an empty run instead of a missing one. `all.json` is named in the reason
    when it lies beside: it was the second name, and one delivery carried it as a hard link.
    History: docs/decisions/releases.md#full-run-report-name
    """
    path = os.path.join(directory, FULL_RUN_REPORT)
    if os.path.exists(path):
        return path, None
    problem = "нет отчёта полного прогона " + rel(path)
    legacy = os.path.join(directory, "all.json")
    if os.path.exists(legacy):
        problem += ("; рядом лежит all.json (" + rel(legacy) + ") - второе имя того же отчёта, "
                    "полный прогон пишется только как " + FULL_RUN_REPORT)
    return None, problem


def self_test_full_run_report():
    """Both halves of one rule: the report is found under its single name, and its absence is a
    refusal naming the path, with `all.json` named as the second name.

    THE DIRECTORIES ARE BUILT HERE: a control reading a delivery on disk would measure that delivery
    and stop running when it is archived. History: docs/decisions/releases.md#full-run-report-name
    """
    import tempfile

    failures = []
    with tempfile.TemporaryDirectory(prefix="passport-full-run-") as tmp:
        path, problem = full_run_report(tmp)
        if path is not None or "нет отчёта полного прогона" not in (problem or ""):
            failures.append("пустой каталог: ожидался отказ с названной причиной, получено %r"
                            % (path or problem))
        with open(os.path.join(tmp, "all.json"), "w", encoding="utf-8") as fh:
            fh.write("{}")
        path, problem = full_run_report(tmp)
        if path is not None or "all.json" not in (problem or ""):
            failures.append("только all.json: отказ обязан назвать второе имя, получено %r"
                            % (problem,))
        os.replace(os.path.join(tmp, "all.json"), os.path.join(tmp, FULL_RUN_REPORT))
        path, problem = full_run_report(tmp)
        if problem is not None or os.path.basename(path or "") != FULL_RUN_REPORT:
            failures.append("отчёт под верным именем не найден: %r" % (path or problem))
    if failures:
        print("самопроверка отчёта полного прогона: " + "; ".join(failures))
        return 1
    print("самопроверка отчёта полного прогона: отказ с причиной и единственное имя - верно")
    return 0


def counts(report):
    result = {}
    for row in report.get("rows", []):
        result[row["verdict"]] = result.get(row["verdict"], 0) + 1
    return result


# Сборки, которые РАЗЛИЧАЮТ поставку. Apphost-заглушка `KompasMcp.Host.exe` побайтово одинакова в
# Debug и в Release (измерено: один и тот же размер 162304 в обеих конфигурациях), поэтому
# «хеш Host» по одному .exe не отличает сборку, которой измеряли, от сборки, которую поставляем.
# Отличают управляемые сборки.
MEASURED_BINARY_FIELDS = ("host_dll_sha256", "worker_dll_sha256", "adapter_sha256")


def check_measured_binaries(package, groups):
    """Расхождения между сборкой, которой измеряли, и сборкой, которую поставляем.

    Пустой список — приёмка проведена ИМЕННО на поставленных двоичных файлах. Непустой — паспорт
    описывал бы не то, что кладут заказчику. `--host` у scripts/mcp-smoke.py существует ровно для
    этого («the package is only proven by the binary it actually ships»), а приёмка, прогнанная на
    Debug-выходе рядом с исходниками, приёмкой поставки не является.

    Измерено 19.09.2026 на поставке `publish-b3-20260919-read-unclosed`: все одиннадцать отчётов
    несли `adapter_sha256 = 420e977e…` (Debug), тогда как в поставке лежал `949c2dbf…`
    (Release/win-x64), и паспорт публиковал оба числа РЯДОМ, ничем их не сверяя, — при том что в
    его же `notes` было записано «Приёмка идёт по бинарям поставки». Утверждение, которого никто не
    проверял, оказалось неверным.
    """
    out = []
    for field in MEASURED_BINARY_FIELDS:
        expected = package.get(field)
        if not expected:
            out.append(f"в отчёте проверки пакета нет {field} — сверять нечем")
            continue
        for group in groups:
            measured = group.get(field)
            if not measured:
                out.append(f"группа {group['group']}: в отчёте нет {field} — "
                           f"неизвестно, какой сборкой измеряли")
            elif measured != expected:
                out.append(f"группа {group['group']}: {field} = {measured[:12]}…, "
                           f"а в поставке {expected[:12]}…")
    return out


def self_test_measured_binaries():
    """Отрицательный контроль сторожа сборок: подмена в ОДНОЙ группе обязана быть названа.

    Сторож без отрицательного контроля не доказан: он может возвращать пустой список ВСЕГДА, и
    тогда «согласовано» не значит ничего. Обе половины ставятся в одной постановке: чистый набор
    обязан пройти, испорченный — быть назван.
    """
    package = {"host_dll_sha256": "a" * 64, "worker_dll_sha256": "b" * 64,
               "adapter_sha256": "c" * 64}
    clean = [{"group": "full", **package}]
    clean_problems = check_measured_binaries(package, clean)
    if clean_problems:
        print("самопроверка сторожа сборок: ЧИСТЫЙ набор назван расхождением —", clean_problems)
        return 1
    broken = json.loads(json.dumps(clean))
    broken[0]["adapter_sha256"] = "d" * 64
    problems = check_measured_binaries(package, broken)
    if not any(p.startswith("группа full:") and "adapter_sha256" in p for p in problems):
        print("самопроверка сторожа сборок: подмена adapter_sha256 в группе full НЕ названа —",
              problems)
        return 1
    print(f"самопроверка сторожа сборок: чисто — [], подмена названа — {len(problems)} сообщение")
    return 0


# THE SESSION-2 ARTEFACTS ARE NO LONGER AN INPUT. Path constants into `scratch/` used to live here;
# cleaning `scratch/` made the verdict control un-runnable, and a control that cannot run measures
# nothing. The control builds its own data now (`self_test_client_gate`, tempfile) and depends on no
# run on disk. History: docs/decisions/tests.md#evidence-rebuild


def _run_generator(argv):
    """Прогон генератора В ЭТОМ ЖЕ процессе с подменённым `sys.argv`.

    Глобальные DELIVERY/REPORTS/OUT_DIR/RUN_ID сохраняются и возвращаются на место: контроль не
    имеет права оставить прибор настроенным на временный каталог.
    """
    saved = (sys.argv, DELIVERY, REPORTS, OUT_DIR, CLIENT_ACCEPTANCE_PATHS, RUN_ID)
    sys.argv = ["make-delivery-passport.py"] + argv
    captured = io.StringIO()
    try:
        with contextlib.redirect_stdout(captured):
            code = main()
    finally:
        (sys.argv, globals()["DELIVERY"], globals()["REPORTS"], globals()["OUT_DIR"],
         globals()["CLIENT_ACCEPTANCE_PATHS"], globals()["RUN_ID"]) = saved
    return code, captured.getvalue()


def _write_synthetic_reports(tmp, package_hashes, client_hashes, client_verdict):
    """Synthetic reports of ONE delivery: package, full run, client entry and client acceptance.

    INVARIANT: the hashes of the client report are a separate argument, so a control that needs a
    FOREIGN delivery changes that report alone - otherwise the binary guard would refuse before the
    rule under test, and the control would measure the guard.
    """
    work = os.path.join(tmp, "reports")
    os.makedirs(work, exist_ok=True)
    delivery = os.path.join(tmp, "delivery")
    os.makedirs(delivery, exist_ok=True)
    package = {"verdict": "PASS", "file_count": 1, "problems": [], "schema_mismatches": [],
               "repo_drift": [], "tools_count": 0, "protocol_version": "2025-06-18",
               "host_path": os.path.join(delivery, "KompasMcp.Host.exe"),
               "worker_path": os.path.join(delivery, "KompasMcp.Worker.exe"), **package_hashes}
    full = {"title": "синтетический полный прогон", "context": dict(package_hashes),
            "rows": [{"id": "SYN.%02d" % i, "description": "синтетика", "verdict": "PASS"}
                     for i in range(1, 11)]}
    entry = {"verdict": "PASS", "config_path": os.path.join(tmp, "mcp.json"),
             "rows": [{"id": "A01", "verdict": "PASS"}]}
    acceptance = {"verdict": client_verdict, **client_hashes,
                  "rows": [{"id": "C01", "verdict": client_verdict}]}
    for name, doc in (("package-check.json", package), (FULL_RUN_REPORT, full),
                      ("client-entry-check.json", entry),
                      ("client-acceptance.json", acceptance)):
        with open(os.path.join(work, name), "w", encoding="utf-8") as fh:
            json.dump(doc, fh, ensure_ascii=False, indent=2)
    return work


def self_test_client_gate():
    """Verdict control: with the client acceptance failed the verdict must be FAIL, and it must FLIP to
    PASS when exactly one input - the client acceptance - is replaced by a passing one.

    THE DATA IS BUILT HERE, not read from another run: the control used to take the session-2
    artefacts from `scratch/`, and once those were cleaned it stopped running altogether - the
    survival of a directory was passed off as the state of the rule. The synthetic set checks THE SAME
    THING through the generator itself: both arms run `main()` on the SAME reports, and only the client
    gate differs, which is what makes the control able to refuse. PREMISE CHECKED EXPLICITLY: the
    release scope must be `COMPLETE`, otherwise the refusal would come from another level.
    History: docs/decisions/tests.md#evidence-rebuild
    """
    import tempfile

    scope = levels.evaluate_release_scope(ROOT)
    if scope.get("verdict") != "COMPLETE":
        print("контроль вердикта по клиентской приёмке НЕ ВЫПОЛНЕН: обязательный объём выпуска не "
              f"COMPLETE (вердикт {scope.get('verdict')!r}, открыто {scope.get('open_total')}, "
              f"расхождений {len(scope.get('problems') or [])}) — отказ пришёл бы не от гейта.")
        return 1

    # Hashes in the group reports and in the client acceptance are THE SAME as in the package:
    # otherwise the build guard and the client-acceptance guard would refuse first, and the control
    # would check them rather than the gate.
    hashes = {"host_dll_sha256": "1" * 64, "worker_dll_sha256": "2" * 64,
              "adapter_sha256": "3" * 64}
    failures = []
    with tempfile.TemporaryDirectory(prefix="passport-gate-") as tmp:
        work = _write_synthetic_reports(tmp, hashes, hashes, "FAIL")

        def read_passport(out_dir):
            with open(os.path.join(out_dir, "delivery-passport.json"), encoding="utf-8-sig") as fh:
                return json.load(fh)

        def run(out_dir):
            # `--allow-dirty-tree`: the self-check runs from a working tree that may be dirty, and the
            # "no passport from a dirty tree" refusal is a separate rule with its own control.
            code, output = _run_generator(["--reports", work, "--out", out_dir,
                                           "--allow-dirty-tree"])
            path = os.path.join(out_dir, "delivery-passport.json")
            if code is not None or not os.path.exists(path):
                return None, output
            return read_passport(out_dir), output

        fail_out = os.path.join(tmp, "out-fail")
        passport, output = run(fail_out)
        if passport is None:
            failures.append("плечо (а): генератор не записал паспорт\n" + output)
        else:
            got = passport["acceptance"]
            levels_seen = {k: got[k]["verdict"] for k in
                           ("transport_and_delivery", "functional_acceptance", "mandatory_scope",
                            "client_acceptance")}
            if got["verdict"] != "FAIL" or got["fully_ready"] is not False:
                failures.append(f"плечо (а): итог {got['verdict']!r} / fully_ready "
                                f"{got['fully_ready']!r}, ожидание FAIL / False — генератор снова "
                                f"игнорирует клиентскую приёмку (уровни: {levels_seen})")
            elif got["client_acceptance"]["verdict"] != "FAIL":
                failures.append(f"плечо (а): итог FAIL, но уровень клиентской приёмки назван "
                                f"{got['client_acceptance']['verdict']!r} — отказ пришёл не от него")
            elif passport["client_entry"].get("verdict") != "PASS":
                failures.append("плечо (а): проверка записи клиента не PASS — предпосылка изменилась")
            elif levels_seen["transport_and_delivery"] != "PASS" \
                    or levels_seen["functional_acceptance"] != "PASS" \
                    or levels_seen["mandatory_scope"] != "COMPLETE":
                failures.append(f"плечо (а): отказ пришёл не от клиентской приёмки, а от уровней "
                                f"{levels_seen} — тогда контроль не проверяет гейт")

        # Плечо (б): тот же отчёт, но клиент принял. Меняется РОВНО один вход.
        _write_synthetic_reports(tmp, hashes, hashes, "PASS")
        pass_out = os.path.join(tmp, "out-pass")
        passport, output = run(pass_out)
        if passport is None:
            failures.append("плечо (б): генератор не записал паспорт\n" + output)
        else:
            got = passport["acceptance"]
            if got["verdict"] != "PASS" or got["fully_ready"] is not True:
                failures.append(f"плечо (б): итог {got['verdict']!r} / fully_ready "
                                f"{got['fully_ready']!r}, ожидание PASS / True — итог не следует за "
                                f"клиентской приёмкой (причина уровня: "
                                f"{got['client_acceptance'].get('reason')!r})")
            elif not str((got.get("full_run") or {}).get("report") or "").endswith(FULL_RUN_REPORT):
                failures.append(f"плечо (б): паспорт PASS, но отчёт полного прогона назван "
                                f"{(got.get('full_run') or {}).get('report')!r} вместо "
                                f"{FULL_RUN_REPORT!r} — имя отчёта снова не из одного источника")

        # Плечо (в): всё пройдено, а отчёта полного прогона нет. Меняется РОВНО один вход, и
        # итог обязан отказать, назвав отсутствие: сумма групповых прогонов полным не является.
        os.remove(os.path.join(work, FULL_RUN_REPORT))
        nofull_out = os.path.join(tmp, "out-nofull")
        passport, output = run(nofull_out)
        if passport is None:
            failures.append("плечо (в): генератор не записал паспорт\n" + output)
        else:
            got = passport["acceptance"]
            reason = (got.get("full_run") or {}).get("reason")
            if got["verdict"] != "FAIL" or got["fully_ready"] is not False:
                failures.append(f"плечо (в): итог {got['verdict']!r} / fully_ready "
                                f"{got['fully_ready']!r} без отчёта полного прогона, ожидание "
                                f"FAIL / False — паспорт объявляет готовность по неполному набору")
            elif not reason or FULL_RUN_REPORT not in reason:
                failures.append("плечо (в): итог FAIL, но отсутствие отчёта полного прогона не "
                                f"названо путём — причина {reason!r}")

    if failures:
        print("КОНТРОЛЬ ВЕРДИКТА НЕ ПРОЙДЕН:")
        for line in failures:
            print("  -", line)
        return 1
    print("контроль вердикта по клиентской приёмке пройден: на синтетическом наборе итог FAIL "
          "(уровень client_acceptance FAIL, entry PASS), с пройденной клиентской приёмкой — PASS, "
          "без отчёта полного прогона — FAIL с названной причиной")
    return 0


def self_test_foreign_delivery():
    """Negative control of the demotion: a client summary from ANOTHER delivery never closes this one.

    FOUR ARMS through the generator itself, varying ONE input at a time - the hashes of the client
    report and its word. A foreign summary is FAIL in BOTH words of
    `acceptance_levels.CLIENT_ACCEPTANCE_WORDS` and the passport is not fully ready; the same summary
    of this delivery passes; a summary that claims no success keeps its word with `problems` named.
    MEASURED on the rule that read the literal "PASS": the foreign "ACCEPTED" arm kept its word and
    the passport answered PASS with `fully_ready true`, so this control refuses that rule.
    History: docs/decisions/releases.md#client-acceptance-words
    """
    import tempfile

    ours = {"host_dll_sha256": "1" * 64, "worker_dll_sha256": "2" * 64,
            "adapter_sha256": "3" * 64}
    foreign = {"host_dll_sha256": "a" * 64, "worker_dll_sha256": "b" * 64,
               "adapter_sha256": "c" * 64}
    # INVARIANT: one arm = (label, report hashes, word, level verdict, passport verdict, problems named).
    arms = (("чужая поставка + ACCEPTED", foreign, "ACCEPTED", "FAIL", "FAIL", True),
            ("чужая поставка + PASS", foreign, "PASS", "FAIL", "FAIL", True),
            ("своя поставка + ACCEPTED", ours, "ACCEPTED", "ACCEPTED", "PASS", False),
            ("чужая поставка + BLOCKED", foreign, "BLOCKED", "BLOCKED", "FAIL", True))
    failures = []
    with tempfile.TemporaryDirectory(prefix="passport-foreign-") as tmp:
        for index, (label, client_hashes, word, level_expected, verdict_expected,
                    problems_expected) in enumerate(arms):
            arm = os.path.join(tmp, "arm-%d" % index)
            work = _write_synthetic_reports(arm, ours, client_hashes, word)
            out = os.path.join(arm, "out")
            code, output = _run_generator(["--reports", work, "--out", out,
                                           "--allow-dirty-tree"])
            path = os.path.join(out, "delivery-passport.json")
            if code is not None or not os.path.exists(path):
                failures.append(f"плечо {index + 1} ({label}): генератор не записал паспорт\n"
                                + output)
                continue
            with open(path, encoding="utf-8-sig") as fh:
                passport = json.load(fh)
            level = passport["client_acceptance"]
            got = passport["acceptance"]
            named = " ".join(level.get("problems") or [])
            if level["verdict"] != level_expected:
                failures.append(f"плечо {index + 1} ({label}): слово {word!r} дало вердикт "
                                f"{level['verdict']!r}, ожидание {level_expected!r}")
            elif got["verdict"] != verdict_expected or got["fully_ready"] is not (
                    verdict_expected == "PASS"):
                failures.append(f"плечо {index + 1} ({label}): итог {got['verdict']!r} / "
                                f"fully_ready {got['fully_ready']!r}, ожидание "
                                f"{verdict_expected!r} / {verdict_expected == 'PASS'}")
            elif problems_expected and not level.get("problems"):
                failures.append(f"плечо {index + 1} ({label}): отказ без problems — причина "
                                f"расхождения не названа")
            elif problems_expected and word in levels.CLIENT_ACCEPTANCE_WORDS \
                    and repr(word) not in named:
                failures.append(f"плечо {index + 1} ({label}): прочитанное слово {word!r} в "
                                f"problems не названо — {named!r}")
            elif not problems_expected and level.get("problems"):
                failures.append(f"плечо {index + 1} ({label}): своя поставка названа чужой — "
                                f"{level['problems']!r}")

    if failures:
        print("КОНТРОЛЬ ЧУЖОЙ ПОСТАВКИ НЕ ПРОЙДЕН:")
        for line in failures:
            print("  -", line)
        return 1
    print("контроль чужой поставки пройден: 4 плеча — ACCEPTED и PASS чужой поставки дали FAIL, "
          "ACCEPTED своей поставки прошёл, BLOCKED чужой остался BLOCKED с problems")
    return 0


def self_test_client_identity():
    """Identity control: missing hashes are problems, one mismatch is named, matching hashes prove it.

    Four arms through the generator vary ONE input: the hashes of the client report, then the
    presence of that report. The absence arm requires a null verdict with a named reason.
    History: docs/decisions/releases.md#delivery-identity-confirmed
    """
    import tempfile

    hashes = {"host_dll_sha256": "1" * 64, "worker_dll_sha256": "2" * 64,
              "adapter_sha256": "3" * 64}
    failures = []
    with tempfile.TemporaryDirectory(prefix="passport-identity-") as tmp:
        def run_arm(name, client_hashes, client_file=True):
            arm = os.path.join(tmp, name)
            work = _write_synthetic_reports(arm, hashes, client_hashes, "PASS")
            if not client_file:
                os.remove(os.path.join(work, "client-acceptance.json"))
            out = os.path.join(arm, "out")
            code, output = _run_generator(["--reports", work, "--out", out,
                                           "--allow-dirty-tree"])
            path = os.path.join(out, "delivery-passport.json")
            if code is not None or not os.path.exists(path):
                failures.append(f"плечо {name}: генератор не записал паспорт\n" + output)
                return None
            with open(path, encoding="utf-8-sig") as fh:
                return json.load(fh)["client_acceptance"]

        def check(name, block, expected, must_name=()):
            if block is None:
                return
            got = block.get("delivery_matches_package")
            if got is not expected:
                failures.append(f"плечо {name}: delivery_matches_package {got!r}, "
                                f"ожидание {expected!r}")
            named = " ".join(block.get("problems") or [])
            for token in must_name:
                if token not in named:
                    failures.append(f"плечо {name}: в problems нет {token!r} — {named!r}")

        block = run_arm("no-hashes", {})
        check("приёмка есть, хешей нет", block, False,
              ("host_dll_sha256", "worker_dll_sha256", "adapter_sha256", "package-check.json"))
        mismatched = dict(hashes)
        mismatched["adapter_sha256"] = "d" * 64
        block = run_arm("one-mismatch", mismatched)
        check("один хеш не совпал", block, False, ("adapter_sha256",))
        block = run_arm("all-match", hashes)
        check("все совпали", block, True)
        if block is not None and block.get("problems"):
            failures.append(f"плечо все совпали: problems не пусты — {block['problems']!r}")
        block = run_arm("not-run", {}, client_file=False)
        if block is not None:
            if block.get("delivery_matches_package") is not None:
                failures.append("плечо без приёмки: delivery_matches_package "
                                f"{block.get('delivery_matches_package')!r}, ожидание null")
            reason = block.get("delivery_matches_package_reason") or ""
            if "приёмка" not in reason:
                failures.append(f"плечо без приёмки: причина не названа — {reason!r}")

    if failures:
        print("КОНТРОЛЬ ТОЖДЕСТВА ПОСТАВКИ НЕ ПРОЙДЕН:")
        for line in failures:
            print("  -", line)
        return 1
    print("контроль тождества поставки пройден: пустые хеши — проблема и false, один хеш не "
          "совпал — false, все совпали — true, приёмки нет — null с причиной")
    return 0


def kompas_facts():
    """Факты об установленном КОМПАСе: хеш и разрядность — измерены сейчас, версия — из паспорта
    окружения, снятого на этой же машине 18.09.2026 (проверять версию продукта заново незачем,
    а выдумывать её нельзя)."""
    exe = kompas_install.kompas_exe()
    facts = {"install_root": kompas_install.install_root(),
             "install_root_source": kompas_install.install_source(),
             "local_server_path": exe}
    facts["kompas_sha256"] = sha256_of(exe) if os.path.exists(exe) else None
    facts["local_server_pe_machine"] = f"0x{pe_machine(exe):04X}" if os.path.exists(exe) else None
    facts["kompas_file_version"] = None
    facts["kompas_file_version_source"] = None
    env_passport = os.path.join(ROOT, "docs", "acceptance", "api7", "env-passport.json")
    if os.path.exists(env_passport):
        with open(env_passport, encoding="utf-8-sig") as fh:
            env = json.load(fh).get("environment", {})
        if env.get("kompas_sha256") == facts["kompas_sha256"]:
            facts["kompas_file_version"] = env.get("kompas_file_version")
            facts["kompas_file_version_source"] = \
                "docs/acceptance/api7/env-passport.json (тот же хеш KOMPAS.Exe)"
    return facts


def client_entry(reports_dir):
    """The client-entry check: does the entry the config carries actually launch?

    INVARIANT: the report is searched beside the raw run reports, in `installed/` of the delivery's
    evidence directory (where the instrument writes by default) and in the acceptance directory of
    the delivery itself. MEASURED: a passport looking only at the run reports answered `not_run` for
    a check that HAD been run. History: docs/decisions/tests.md#approval-report-path
    """
    candidates = (os.path.join(reports_dir, "client-entry-check.json"),
                  os.path.join(reports_dir, "installed", "client-entry-check.json"),
                  os.path.join(OUT_DIR, "client-entry-check.json"))
    path = next((p for p in candidates if os.path.exists(p)), None)
    if path is None:
        return {"status": "not_run"}
    with open(path, encoding="utf-8-sig") as fh:
        entry = json.load(fh)
    return {
        # The instrument writes the client config path as `profile`; `config_path` is the older name.
        "config_path": entry.get("config_path") or entry.get("profile"),
        "entry": entry.get("entry"),
        "command_sha256": entry.get("command_sha256"),
        "recorded_host_sha256": entry.get("recorded_host_sha256"),
        "tools_count": entry.get("tools_count"),
        "model": entry.get("model"),
        "rows": len(entry.get("rows", [])),
        "verdicts": counts(entry),
        "verdict": entry.get("verdict"),
        "report": rel(path),
        "note": "вызовы инструментов выполнены проверкой, а не клиентом: включение записи "
                "требует действия пользователя",
    }


def rel(path):
    """Относительный путь для отчёта. `os.path.relpath` бросает ValueError, если файл лежит на
    другом диске, — генератор паспорта падать из-за этого не должен."""
    try:
        return os.path.relpath(path, ROOT).replace("\\", "/")
    except ValueError:
        return path.replace("\\", "/")


def _continuation_prompts(limit=3):
    """Задания на продолжение, которые действительно лежат в репозитории.

    Прежняя редакция перечисляла имена константами, и паспорт отправлял читателя к наряду
    предыдущей очереди: к моменту приёмки B3 в корне уже лежал
    `B3_FINAL_CLIENT_CONTINUATION_PROMPT.md`, а паспорт его не называл вовсе. Список читается с
    диска и упорядочен по времени правки — свежайшее задание идёт первым.
    """
    found = glob.glob(os.path.join(ROOT, "*CONTINUATION_PROMPT*.md"))
    found.sort(key=os.path.getmtime, reverse=True)
    return [os.path.basename(p) for p in found[:limit]] or ["RESUME.md"]


def _git(*args):
    """Один вызов git в корне репозитория. `(ok, text)`: отсутствие git — НАЗВАННОЕ состояние, а не
    «коммита нет»."""
    import subprocess
    try:
        done = subprocess.run(("git",) + args, cwd=ROOT, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, timeout=30)
    except (OSError, subprocess.SubprocessError) as exc:
        return False, f"{type(exc).__name__}: {exc}"
    if done.returncode != 0:
        return False, done.stderr.decode("utf-8", "replace").strip()
    return True, done.stdout.decode("utf-8", "replace").strip()


def _porcelain_path(line):
    """Path part of one `git status --porcelain` line."""
    # INVARIANT: the path is split off by whitespace, never by a fixed `[3:]` offset. `_git` strips the
    # whole output, so the FIRST line loses the leading blank of its XY status (" M a" -> "M a"), and
    # a fixed offset then ate the first letter of the path ("docs/…" -> "ocs/…").
    parts = line.strip().split(maxsplit=1)
    return parts[1] if len(parts) == 2 else line.strip()


def _source_state():
    """Исходное состояние, из которого собрана поставка.

    FIX M14 ревью 05.10.2026. Прежде паспорт связывал поставку только с хешами сборок: хеши
    совпадают — а восстановить исходник принятой поставки из репозитория НЕЛЬЗЯ, потому что
    правки не закоммичены и признака грязного дерева в паспорте нет. Хеш сборки утверждает «что
    поставлено», но не «из чего», и второе обязано быть названо.
    """
    ok_commit, commit = _git("rev-parse", "HEAD")
    ok_status, status = _git("status", "--porcelain")
    if not ok_commit or not ok_status:
        return {
            "measured": False,
            "commit": None,
            "tree_dirty": None,
            "note": "исходное состояние НЕ ИЗМЕРЕНО: " + (commit if not ok_commit else status)
                    + ". Паспорт без него не утверждает, что поставку можно восстановить из "
                      "репозитория.",
        }

    changed = [line for line in status.splitlines() if line.strip()]
    # Список изменённых файлов печатается с ПОМЕТКОЙ об обрезке: срез без пометки неотличим от
    # полного списка и читается как утверждение «это всё».
    return {
        "measured": True,
        "commit": commit,
        "commit_short": commit[:12],
        "tree_dirty": bool(changed),
        "changed_files": len(changed),
        "changed_files_sample": [_porcelain_path(line) for line in changed[:20]],
        "changed_files_truncated": len(changed) > 20,
        "rule": "паспорт издаётся из закоммиченного дерева: грязное дерево означает, что исходник "
                "поставки из репозитория не восстанавливается, и паспорт не издаётся без явного "
                "--allow-dirty-tree",
    }


def _diagnosis_report():
    """Отчёт, в котором ИЗМЕРЕНА причина отсутствия клиентской приёмки.

    Очередь меняется (B2 закрыт, идёт B3), поэтому документ ищется по свежести, а не по имени:
    паспорт поставки B3 не должен отправлять читателя к отчёту предыдущей очереди.
    """
    candidates = glob.glob(os.path.join(ROOT, "docs", "acceptance", "B*_CLIENT_ACCEPTANCE.md"))
    if not candidates:
        return "docs/acceptance/INDEX.md"
    return rel(max(candidates, key=os.path.getmtime))


def client_acceptance(package):
    """Вызовы `kompas_*`, выполненные РАБОЧИМ КЛИЕНТОМ, — отдельно от проверки записи.

    Файла нет — блок честно отвечает `not_run`. Подставлять сюда прежний `client_entry` или
    выводить `PASS` по предположению запрещено: это ровно та подмена, ради неразличения которой
    наряд §6 и требует двух разных результатов.
    """
    path = next((p for p in CLIENT_ACCEPTANCE_PATHS if os.path.exists(p)), None)
    if path is None:
        # ИСПРАВЛЕНО: прежде этот блок утверждал конкретную причину — «подтверждение не
        # выдано, mcp-approvals.json пуст». Утверждение оказалось неверным как общее: подтверждение
# было выдано (ключ …::kompas), клиент Host запустил, а приёмки всё равно не было —
        # потому что вызовы падали на дефекте транспорта, а после его исправления ждали новой сессии.
        # Паспорт не прибор и причину измерить не может: теперь он её НЕ называет, а отправляет к
        # отчёту, где причина измерена. Иначе отсутствие файла снова получило бы правдоподобное
        # объяснение, которое некому опровергнуть.
        return {
            "status": "not_run",
            "verdict": None,
            "report": None,
            "note": "вызовы инструментов клиентом не выполнены: файл client-acceptance.json "
                    "отсутствует; ожидаемые места — " + rel(OUT_DIR) + "/ и " + rel(REPORTS) + "/. "
                    "Задание на продолжение — " + ", ".join(_continuation_prompts()),
            "blocker": "причина в этом блоке не измеряется. Состояние подтверждений смотри в "
                       "scripts/verify-mcp-approval.py, состояние запуска клиентом — в "
                       "scratch/logs/host.jsonl (записи с клиентом 'kompas'), измеренную причину "
                       "отсутствия приёмки — в " + _diagnosis_report(),
            "diagnosis_report": _diagnosis_report(),
            # INVARIANT: no acceptance means identity is NOT checked; null with a reason, never true.
            # History: docs/decisions/releases.md#delivery-identity-confirmed
            "delivery_matches_package": None,
            "delivery_matches_package_reason": "клиентская приёмка не проводилась: тождество "
                                               "поставки не проверялось",
        }

    with open(path, encoding="utf-8-sig") as fh:
        report = json.load(fh)

    rows = report.get("rows") or []
    verdicts = {}
    for row in rows:
        key = row.get("verdict")
        verdicts[key] = verdicts.get(key, 0) + 1

    # INVARIANT: all three build hashes are required operands of the delivery identity; a missing
    # hash is a named problem, never a silent match.
    # History: docs/decisions/releases.md#delivery-identity-confirmed
    problems = []
    for field in ("host_dll_sha256", "worker_dll_sha256", "adapter_sha256"):
        measured = report.get(field)
        expected = package.get(field)
        if not measured:
            source = ("ожидался хеш поставки из package-check.json" +
                      (f" ({expected})" if expected else " — хеша нет и там"))
            problems.append(f"{field}: в клиентской приёмке хеш пуст; {source}")
        elif not expected:
            problems.append(f"{field}: в package-check.json хеша поставки нет — сверять нечем; "
                            f"в клиентской приёмке {measured}")
        elif measured != expected:
            problems.append(f"{field}: в отчёте {measured}, в пакете {expected}")
    verdict = report.get("verdict")
    if problems:
        # INVARIANT: an identity problem demotes EVERY word of success, and the words come from the
        # one list `acceptance_levels.CLIENT_ACCEPTANCE_WORDS` - a second literal here demoted only
        # "PASS" while the gate accepted the same foreign summary spelled "ACCEPTED". A summary
        # claiming no success keeps its word: FAIL means "checked and not passed", and nothing was
        # checked here.
        # History: docs/decisions/releases.md#client-acceptance-words
        if verdict in levels.CLIENT_ACCEPTANCE_WORDS:
            problems.append("клиентская приёмка не подтверждает тождество поставки, описанной в "
                            f"паспорте; слово {verdict!r} понижено до FAIL")
            verdict = "FAIL"
        else:
            problems.append("клиентская приёмка не подтверждает тождество поставки, описанной в "
                            "паспорте")

    return {
        "status": "run",
        "client": report.get("client"),
        "client_version": report.get("client_version"),
        "session_id": report.get("session_id"),
        "host_pid": report.get("host_pid"),
        "worker_pid": report.get("worker_pid"),
        "checked_at": report.get("checked_at"),
        "delivery_dir": report.get("delivery_dir"),
        "host_dll_sha256": report.get("host_dll_sha256"),
        # Хеш поставки ПОСЛЕ исправления текстового канала: клиент его ещё не запускал, но читателю
        # паспорта нужно видеть, что расхождение с problems — это «ещё не перемерено», а не «стало
        # хуже». Добавлено.
        "host_dll_sha256_after_text_channel_fix": report.get("host_dll_sha256_after_text_channel_fix"),
        "delivery_republished_same_path": report.get("delivery_republished_same_path"),
        "worker_dll_sha256": report.get("worker_dll_sha256"),
        "adapter_sha256": report.get("adapter_sha256"),
        "config_path": report.get("config_path"),
        "tool_source": report.get("tool_source"),
        "tools_visible": report.get("tools_visible"),
        "tools_invoked": report.get("tools_invoked"),
        "trust": report.get("trust"),
        "scenarios": report.get("scenarios"),
        "models": report.get("models"),
        "rows": len(rows),
        "verdicts": verdicts,
        "evidence_limit": report.get("evidence_limit"),
        # Причина незавершённости едет в паспорт вместе с приёмкой: без неё «BLOCKED» читается как
        # «что-то не так с продуктом», а с ней — как «осталось одно внешнее действие, и вот какое».
        "blocker": report.get("blocker"),
        # ИСПРАВЛЕНО (19:40). Прежде здесь читался только ключ `defect_found`, а отчёт
        # сеанса 19:10 назвал дефект транспорта `defect_found_transport` — паспорт молча отдавал
        # `null`, то есть читатель паспорта не видел, что IPC-CONCURRENT-READ закрыт клиентским
        # подтверждением. Ровно класс «прибор читает то, чего в отчёте нет»: отсутствие ключа
        # выглядело как отсутствие дефекта. Теперь читаются оба имени, новое первым.
        "defect_found": report.get("defect_found_transport") or report.get("defect_found"),
        # Дефект ТЕКСТОВОГО канала едет отдельным блоком: он найден ПОСЛЕ дефекта транспорта, той же
        # клиентской приёмкой, и исправлен уже в этой поставке. Добавлено.
        "defect_found_text_channel": report.get("defect_found_text_channel"),
        # Дефект НАРЯДА (не продукта и не прибора) едет отдельным блоком по той же причине, по
        # которой отделены дефекты приборов: иначе читатель искал бы в поставке то, чего в ней нет.
        # Измерено: «дословный» блок наряда задавал ось вращения перпендикулярно эскизу.
        "instruction_defects": report.get("instruction_defects"),
        # Дефекты ПРИБОРОВ едут отдельно от дефектов продукта: смешав их, паспорт заставил бы
        # читателя искать в поставке то, чего в ней нет. Добавлено — прибор приёмки
        # затирал журнал измеряемого клиентского сеанса.
        "instrument_defects": report.get("instrument_defects"),
        "report": rel(path),
        "delivery_matches_package": not problems,
        "problems": problems,
        "verdict": verdict,
        # Уровни клиентской приёмки едут отдельно и целиком: «канал клиента работал» и «обязательный
        # объём выполнен» — разные утверждения, и паспорт не имеет права их сливать.
        "transport_and_delivery": report.get("transport_and_delivery"),
        "functional_acceptance": report.get("functional_acceptance"),
        "mandatory_scope": report.get("mandatory_scope"),
        "fully_ready": report.get("fully_ready"),
        "verdict_rule": report.get("verdict_rule"),
        "verdict_basis": report.get("verdict_basis"),
        "corrections": report.get("corrections"),
        "reacceptance": report.get("reacceptance"),
    }


def main():
    global DELIVERY, REPORTS, OUT_DIR, CLIENT_ACCEPTANCE_PATHS, RUN_ID

    # Каталоги поставки, её отчётов и вывода задаются ключами. Значения по умолчанию — поставка
    # (B2); поставка B3 лежит рядом и задаётся явно.
    argv = sys.argv[1:]
    opts = {}
    index = 0
    while index + 1 < len(argv):
        if argv[index].startswith("--"):
            opts[argv[index]] = argv[index + 1]
            index += 2
        else:
            index += 1
    if "--delivery" in opts:
        DELIVERY = os.path.abspath(opts["--delivery"])
        RUN_ID = "delivery-" + os.path.basename(DELIVERY)
    if "--reports" in opts:
        REPORTS = os.path.abspath(opts["--reports"])
    else:
        # The default is SEARCHED, not hardcoded: the reports directory is named by the run itself,
        # and the old constant outlived its run. Not found - a refusal naming the key, not a crash.
        discovered = default_reports_dir()
        if discovered is None:
            print("ОТКАЗ: каталог отчётов поставки не найден и не задан.\n"
                  "Укажите --reports <каталог>, где лежат отчёты групп и package-check.json; "
                  "доказательства приёмки лежат в docs/acceptance/evidence/<дата>-<группа>-<коммит>/.")
            return 2
        REPORTS = discovered
        print("каталог отчётов (найден поиском): " + rel(REPORTS))
    if "--out" in opts:
        OUT_DIR = os.path.abspath(opts["--out"])
    run_id_from_cli = "--run-id" in opts
    if run_id_from_cli:
        RUN_ID = opts["--run-id"]
    # Пересобирается ЗДЕСЬ: константа вычислена при импорте из значений по умолчанию, и без
    # пересборки паспорт B3 искал бы клиентскую приёмку в каталоге B2 — то есть отвечал бы
    # `not_run` на существующий отчёт.
    CLIENT_ACCEPTANCE_PATHS = (
        os.path.join(OUT_DIR, "client-acceptance.json"),
        os.path.join(REPORTS, "client-acceptance.json"),
    )

    package = load("package-check.json")

    # Каталог поставки берётся из отчёта проверки пакета, а не из константы. Константа означала бы,
    # что паспорт описывает имя, набранное в скрипте, а не ту поставку, которую действительно
    # проверили: после переиздания поставки паспорт уже разошёлся с отчётами — хеши были
    # новые, а `delivery_dir` и `launch_command` указывали на прежний каталог.
    delivery = DELIVERY
    reported_host = package.get("host_path")
    if reported_host:
        delivery = os.path.dirname(reported_host)

    # RUN_ID обязан называть ТУ поставку, которую паспорт описывает. Прежде он вычислялся из ключа
    # `--delivery` (или из значения по умолчанию) и НЕ пересчитывался, когда каталог подменялся на
    # взятый из `package-check.json`. Паспорт из-за этого назывался
    # `delivery-publish-b2-20260918`, описывал `publish-b2-20260918-b2closed` и нёс 32 инструмента
    # при 36 фактических — расхождение, на котором упала проверка входа E07. Имя — тоже утверждение.
    if not run_id_from_cli:
        RUN_ID = "delivery-" + os.path.basename(delivery)

    groups = []
    # INVARIANT: a passport is built from a FULL run, and the report set must contain it under its
    # single name. MEASURED: a wrong file name read as `rows 0` - an empty run instead of a missing
    # report - so the reason below names the path it looked for.
    full_path, full_problem = full_run_report(REPORTS)
    # Имена строк каждой группы — по ним считается, что «групповые прогоны» и «полный прогон» —
    # это одни и те же проверки по частям, а не два независимых набора.
    ids_by_group = {}
    # Порядок групп не произвольный: --sketch-status-only сеет документ, который затем открывают
    # другие группы, поэтому он идёт раньше полного прогона. Группы, которых нет в отчётах,
    # пропускаются молча — паспорт описывает измеренное, а не ожидаемое.
    for name in (
        "contract",
        "rotation",
        "hole",
        "fillet",
        "sketch-status",
        "chamfer",
        "extrusion",
        "b3",
        "b3l",
        "b3m",
        # Группа B3C (последовательные ОДНОИМЁННЫЕ преобразования и жизненный цикл признака) заведена
        # Пока её не было в этом перечне, её отчёт лежал рядом и в паспорт не попадал:
        # «группы, которых нет в отчётах, пропускаются молча» работало и в обратную сторону —
        # отчёт, которого нет в перечне, молча пропускался.
        "b3c",
        # Группа DL (сохранённость документа и политика закрытия) заведена нарядом F-02.
        # Тот же класс ошибки, что и с B3C: отчёт `dirty-acceptance.json` лежал в каталоге, но имя
        # группы отсутствовало в перечне — а «группы, которых нет в отчётах, пропускаются молча»
        # работает и в обратную сторону. Доказательство §1 не попадало в паспорт, хотя прогон был.
        "dirty",
        "concurrent-calls",
        # Группа F08 (десять действий на каждый режим B1/B2 плюс строка AUX-SKETCH) заведена
        # нарядом SM07 §3.4. Тот же класс, что B3C/DL/MANIA, и он же — измеренный
        # дважды: отчёт `f08.json` лежал бы рядом, а имя группы отсутствовало бы в перечне, и
        # «группы, которых нет в отчётах, пропускаются молча» сработало бы в обратную сторону.
        # Отдельной группой она стоит потому, что действие `edit` шести строк SM-07 обязано
        # находиться ПО ИМЕНИ строки (`F08.15.edit` … `F08.20.edit`), а в полном прогоне эти строки
        # тонули бы среди тысячи чужих.
        "f08",
        # Группа MANIA (сценарий «Скоба Model Mania 2021», наряд §3.3) — тот же класс,
        # что B3C и DL: отчёт `mania.json` лежал бы рядом, а имя группы отсутствовало бы в перечне, и
        # «группы, которых нет в отчётах, пропускаются молча» снова сработало бы в обратную сторону.
        # Строки этой группы входят и в полный прогон; здесь она стоит отдельной группой, чтобы её
        # отказ был виден по имени, а не растворялся в тысяче строк.
        "mania",
        # Группа IMG (растровый снимок модели, наряд KOMPAS_EXPORT_IMAGE) — тот же
        # класс, что B3C, DL, F08 и MANIA: отчёт `image-acceptance.json` лежал бы рядом, а имя
        # группы отсутствовало бы в перечне, и «группы, которых нет в отчётах, пропускаются молча»
        # сработало бы в обратную сторону. Строки этой группы входят и в полный прогон; здесь она
        # стоит отдельной группой, чтобы отказ был виден по имени, а не растворялся в тысяче строк.
        "image",
        # Группа NEST (критерий «несколько замкнутых контуров и вложенные отверстия» зависимости
        # `dep.sketch.entities`, заведена) — ТОТ ЖЕ КЛАСС, ЧТО №31: перечень групп здесь
        # ЖЁСТКИЙ СПИСОК имён, и отчёт `nested-acceptance.json`, лежащий рядом с остальными, без
        # имени в списке пропускался бы МОЛЧА. Строки группы входят и в полный прогон; здесь она
        # стоит отдельной группой, чтобы её отказ был виден по имени, а не растворялся среди чужих.
        "nested",
        # Группа DRW (блок DRW, профиль `drawings-minimal-v1`) — ТОТ ЖЕ КЛАСС, ЧТО №28/№31/№32/№33, И
        # ЭТО ЕГО ПОВТОР, ИЗМЕРЕННЫЙ при издании паспорта поставки `publish-vm-r2-20261006`.
        # Перечень групп здесь — ЖЁСТКИЙ СПИСОК имён; отчёт `drawing-acceptance.json` (79 PASS) лежал
        # рядом с остальными, а имени группы в списке не было — и группа пропускалась МОЛЧА (прибор
        # называет такие отчёты только хвостовой строкой «отчёты в каталоге»). Строки группы DRW НЕ
        # входят в полный прогон — измерено: `grep -c 'DRW' full.json` = 0, группа запускается только
        # веткой `--drawing-only`, поэтому пропуск здесь означал бы ПОЛНУЮ потерю доказательства блока
        # DRW на этой поставке, а не частичную. Имя группы обязано быть в списке, иначе молчание.
        "drawing",
        # Группа DEP (общие зависимости профиля: строка на пару «зависимость × действие») —
        # ТОТ ЖЕ КЛАСС, ЧТО №28, И ЭТО ДЕФЕКТ ПРИБОРА №31, измеренный нарядом
        # `AUX_SKETCH_PLANE_EDIT_DEVELOPER_PROMPT.md` §3.3 при переиздании паспорта: перечень групп
        # здесь — ЖЁСТКИЙ СПИСОК имён, `dep.json` лежал рядом с остальными отчётами, а имени группы
        # в списке не было, и группа пропускалась МОЛЧА. Следствие измеримо: `rows_group_runs`
        # показывал 381 (= 301 + 43 + 37) вместо 461, а вердикт группы DEP (80 PASS) в паспорте не
        # был виден вовсе. `report_path("dep")` при этом находил отчёт правильно — не хватало только
        # имени в списке, то есть ровно та же ошибка, что «умолчание по шаблону имени» в №28.
        "dep",
        # Группы ASM (блок C1, профиль `assemblies-minimal-v1`) и MATE (блок C2, профиль
        # `mates-minimal-v1`) — ТОТ ЖЕ КЛАСС, ЧТО №28/№31/№32. Перечень групп здесь — ЖЁСТКИЙ СПИСОК имён;
        # отчёты `assembly.json` (62 строки, 41 из них `ASM.*`) и `mate.json` (55 строк, 34 из них
        # `MATE.*`) лежали рядом, а имён групп в списке не было — и обе группы пропускались МОЛЧА.
        # Измерено: `full.json` содержит 0 строк `ASM.*` и 0 строк `MATE.*` (группы запускаются только
        # ветками `--assembly-only`/`--mate-only`), поэтому пропуск означал бы ПОЛНУЮ потерю
        # доказательства, а не частичную. Правка перечня, а не только ключей запуска: имя группы обязано
        # быть в списке, иначе молчание.
        "assembly",
        "mate",
        # Группа VM (блок VM, профиль `variables-material-minimal-v1`) — ТОТ ЖЕ КЛАСС, ЧТО №28/№31/№32/№33:
        # перечень групп здесь — ЖЁСТКИЙ СПИСОК имён, и отчёт `variables-material-acceptance.json`,
        # лежащий рядом с остальными, без имени в списке пропускался бы МОЛЧА. Строки этой группы НЕ
        # входят в полный прогон (группа запускается только веткой `--variables-material-only`), поэтому
        # пропуск здесь означал бы ПОЛНУЮ потерю доказательства блока VM, а не частичную.
        "variables-material",
        # Группы SB (блок G2, профиль `sketch-bulk-minimal-v1`) и SKC (блок G6, профиль
        # `sketch-constraints-minimal-v1`) — ТОТ ЖЕ КЛАСС, ЧТО №28/№31/№32/№33, И ОН ИЗМЕРЕН ДВАЖДЫ.
        # Перечень групп здесь — ЖЁСТКИЙ СПИСОК имён: отчёт `sketch-bulk-acceptance.json` (33 строки)
        # лежал рядом с остальными, а имени группы в списке не было — и группа пропускалась МОЛЧА,
        # тогда как `report_path("sketch-bulk")` находил бы её правильно. Строки SB входят в полный
        # прогон, поэтому потеря была бы ЧАСТИЧНОЙ — и именно поэтому незаметной: прогон показывал бы
        # строки, а паспорт не называл бы группу. Имя группы обязано быть в списке СРАЗУ при заведении
        # блока, иначе новая группа пропускалась бы молча с первого дня.
        "sketch-bulk",
        "sketch-constraints",
        # Группа DC (наряд READ_DISCONNECT: чтение при потерянной связи отвечает
        # APPLICATION_DISCONNECTED, а не ложным успехом) — ТОТ ЖЕ КЛАСС, ЧТО №28/№31/№32/№33:
        # перечень здесь ЖЁСТКИЙ СПИСОК имён, и отчёт `disconnect-acceptance.json`, лежащий рядом с
        # остальными, без имени в списке пропускался бы МОЛЧА. Строки DC НЕ входят в полный прогон:
        # группа запускается только веткой `--disconnect-only` и в `--all` идёт своим свежим сеансом,
        # потому что ЗАВЕРШАЕТ процесс своего КОМПАС. Пропуск здесь означал бы ПОЛНУЮ потерю
        # доказательства наряда, а не частичную.
        "disconnect",
        "full",
    ):
        path, filename = report_path(name)
        if path is None:
            continue
        report = load(filename)
        context = report.get("context") or {}
        row_ids = [str(r.get("id")) for r in report.get("rows", [])]
        ids_by_group[name] = set(row_ids)
        groups.append({
            "group": name,
            "title": report.get("title"),
            "rows": len(report.get("rows", [])),
            # УНИКАЛЬНЫЕ ИМЕНА СТРОК — рядом со числом строк, потому что разницу между «594» и «503»
            # объясняют именно имена, а не количества. Внутри группы имена тоже повторяются
            # (группа вращения: 106 строк при 83 именах — измерено), и это названо, а не скрыто.
            "unique_rows": len(set(row_ids)),
            "verdicts": counts(report),
            "report": rel(path),
            "host_path": context.get("host_path"),
            "host_sha256": context.get("host_sha256"),
            # И .dll, а не только .exe: apphost одинаков в обеих конфигурациях, и группа, у которой
            # записан один `host_sha256`, «совпадала» с поставкой другой сборки. Здесь записано то,
            # чем сторож сборок ниже действительно сверяет.
            "host_dll_sha256": context.get("host_dll_sha256"),
            "worker_sha256": context.get("worker_sha256"),
            "worker_dll_sha256": context.get("worker_dll_sha256"),
            "adapter_sha256": context.get("adapter_sha256"),
        })

    # СБОРКА, КОТОРОЙ ИЗМЕРЯЛИ, ОБЯЗАНА БЫТЬ СБОРКОЙ, КОТОРУЮ ПОСТАВЛЯЕМ. Сторож стоит ДО записи
    # файла: паспорт, собранный по чужой сборке, — это паспорт не той поставки.
    measured_binaries = check_measured_binaries(package, groups)
    if measured_binaries and "--allow-foreign-binaries" not in sys.argv[1:]:
        print("ОТКАЗ ПАСПОРТА: отчёты сняты не на той сборке, которая лежит в поставке:")
        for problem in measured_binaries:
            print("  -", problem)
        print("Приёмка поставки проводится её собственными двоичными файлами: "
              "scripts/mcp-smoke.py --host <поставка>/KompasMcp.Host.exe. "
              "Осознанное исключение — ключ --allow-foreign-binaries: тогда расхождения "
              "остаются в паспорте полем measured_binaries, а не исчезают.")
        return 1

    # ПОЛНЫЙ ПРОГОН И ГРУППОВЫЕ ПРОГОНЫ — РАЗНЫЕ ПРОГОНЫ, И ИХ НЕЛЬЗЯ СКЛАДЫВАТЬ.
    # Прежде здесь стояло `total_rows = sum(g["rows"] for g in groups)`, и паспорт публиковал
    # одно число «строк», склеенное из полного прогона И из групповых прогонов тех же самых
    # проверок. На прогоне это давало 1095 «строк» там, где полный прогон измеряет 502,
    # а групповые — подмножества его же: измерено, что объединение имён строк групповых прогонов
    # (399) ЦЕЛИКОМ входит в полный прогон (479 имён), то есть каждая групповая строка посчитана
    # в сумме дважды. Число, полученное сложением, не является числом проверок и вводило в
    # заблуждение. Правило: вердикт приёмки выводится из ПОЛНОГО прогона; групповые прогоны
    # публикуются рядом отдельно, как измерение ТЕХ ЖЕ проверок по частям.
    #
    # Числа в этом пояснении НЕ ЗАШИТЫ: они считаются из тех же отчётов, что и сам паспорт, и
    # потому не устаревают при изменении состава строк (измерение после добавления
    # строки B3.58: 400 имён групповых против 480 имён полного).
    complete = next((g for g in groups if g["group"] == "full"), None)
    group_runs = [g for g in groups if g["group"] != "full"]
    if complete is not None:
        total_counts = collections.Counter(complete["verdicts"])
        rows_complete = complete["rows"]
        complete_source = complete["group"]
        # ПОДСКАЗКА ПЕРЕПИСЫВАЕТСЯ НИЖЕ, ПОСЛЕ ИЗМЕРЕНИЯ ПЕРЕСЕЧЕНИЯ. Здесь стояло «групповые
        # прогоны — подмножества его же проверок», и это утверждение печаталось ДО того, как
        # пересечение измерялось; для блоков C1/C2 оно ложно (измерено: строк ASM.*/MATE.*
        # в полном прогоне ноль). Оставляем как значение по умолчанию на случай, если измерение не
        # состоится, и заменяем измеренным ниже.
        rows_note = ("Вердикт приёмки выведен из ПОЛНОГО прогона. Групповые прогоны ниже — "
                     "подмножества его же проверок и в это число НЕ входят: складывать их с "
                     "полным прогоном нельзя, это посчитало бы одни проверки дважды.")
    else:
        # Полного прогона в отчётах нет — тогда и только тогда берём объединение групп, и
        # говорим об этом прямо, а не выдаём сумму за полный прогон.
        total_counts = collections.Counter()
        for group in group_runs:
            total_counts.update(group["verdicts"])
        rows_complete = sum(g["rows"] for g in group_runs)
        complete_source = "сумма групповых прогонов (полного прогона в отчётах нет)"
        rows_note = ("Полного прогона в отчётах нет: вердикт выведен по групповым прогонам. "
                     "Группы могли пересекаться между собой, поэтому число строк — сумма, а не "
                     "число различных проверок.")
    total_failed = total_counts.get("FAIL", 0)
    rows_group_runs = sum(g["rows"] for g in group_runs)

    # ИМЕНА СТРОК, А НЕ ТОЛЬКО ЧИСЛА. Числа «594 против 503» объясняются только именами: сколько
    # имён даёт объединение групповых прогонов и входят ли они в полный прогон ЦЕЛИКОМ. Обе
    # величины измеряются здесь, а не берутся из прежнего прогона.
    union_group_ids = set()
    for group in group_runs:
        union_group_ids |= ids_by_group.get(group["group"], set())
    complete_ids = ids_by_group.get(complete_source, set())
    only_in_groups = sorted(union_group_ids - complete_ids)
    only_in_complete = sorted(complete_ids - union_group_ids)
    distinct_union = len(union_group_ids | complete_ids)
    if complete is None:
        subset_text = ("полного прогона в отчётах нет, поэтому «входят ли группы в него» не "
                       "измерялось")
    elif union_group_ids <= complete_ids:
        subset_text = ("имена строк групповых прогонов ЦЕЛИКОМ входят в полный прогон")
    else:
        subset_text = ("имена строк групповых прогонов входят в полный прогон НЕ ВСЕ — "
                       "различающиеся названы в отчётах групп")
    # СЛОЖЕНИЕ ЗАПРЕЩЕНО В ОБОИХ СЛУЧАЯХ, НО ПРИЧИНА РАЗНАЯ, И ЭТО НАЗЫВАЕТСЯ. ИЗМЕРЕНО
    # на `delivery-core-c1-c2-20261005`: `assembly` (67 строк) и `mate` (55) в полный прогон НЕ
    # входят — строк `ASM.*`/`MATE.*` в нём НОЛЬ, потому что ветки `--assembly-only`/`--mate-only`
    # полным прогоном не вызываются. Прежняя редакция объясняла запрет ОДНОЙ причиной («те же
    # проверки по частям»), и для блоков C1/C2 это было неверно: там группы ДОПОЛНЯЮТ полный прогон,
    # поэтому «проверок ровно rows_complete_run» тоже неверно.
    if complete is None:
        double_count_note = (
            f"Полного прогона в отчётах нет: вердикт выведен по групповым прогонам, и число строк — "
            f"сумма ({rows_group_runs}), а не число различных проверок ({distinct_union}).")
    elif not only_in_groups:
        double_count_note = (
            f"СТРОКИ ПОЛНОГО ПРОГОНА И ГРУППОВЫХ ПРОГОНОВ НЕ СКЛАДЫВАЮТСЯ: {subset_text} (измерено "
            f"при сборке паспорта: {len(union_group_ids)} имён групповых против "
            f"{len(complete_ids)} имён полного). Сумма дала бы {rows_group_runs + rows_complete} "
            f"«строк» там, где проверок {rows_complete}, то есть посчитала бы одни проверки дважды. "
            f"Паспорт публикует оба числа РЯДОМ: `rows_complete_run` (он же `rows`) и "
            f"`rows_group_runs`.")
    else:
        double_count_note = (
            f"ГРУППОВЫЕ ПРОГОНЫ НЕ ВХОДЯТ В ПОЛНЫЙ ЦЕЛИКОМ, И СКЛАДЫВАТЬ ИХ ВСЁ РАВНО НЕЛЬЗЯ. "
            f"Измерено при сборке паспорта: {len(only_in_groups)} имён есть ТОЛЬКО в группах "
            f"({', '.join(only_in_groups[:8])}{'…' if len(only_in_groups) > 8 else ''}), "
            f"{len(only_in_complete)} — ТОЛЬКО в полном прогоне. Причина у блоков C1/C2 своя: "
            f"`assembly_checks`/`mate_checks` вызываются ветками `--assembly-only`/`--mate-only`, "
            f"которые полный прогон не запускает, поэтому блоки ДОПОЛНЯЮТ его, а не повторяют по "
            f"частям. Общее число РАЗЛИЧНЫХ проверок — {distinct_union} (объединение по именам "
            f"строк), а НЕ {rows_complete} и НЕ {rows_group_runs + rows_complete}: последнее "
            f"посчитало бы общие строки дважды. Паспорт публикует оба числа РЯДОМ: "
            f"`rows_complete_run` (он же `rows`) = {rows_complete} и `rows_group_runs` = "
            f"{rows_group_runs}.")

    # ПОДСКАЗКА О ГРУППАХ — ИЗ ИЗМЕРЕННОГО ПЕРЕСЕЧЕНИЯ, а не из утверждения «они подмножества».
    # ИЗМЕРЕНО на `delivery-core-c1-c2-20261005`: `assembly` (67 строк) и `mate` (55) в
    # полный прогон НЕ входят — строк `ASM.*`/`MATE.*` в нём НОЛЬ, потому что `assembly_checks` и
    # `mate_checks` вызываются только ветками `--assembly-only`/`--mate-only`. Запрет «не складывать»
    # остаётся в силе, но ПРИЧИНА у него другая, и читатель обязан видеть её, а не общее правило.
    if complete is not None:
        if not only_in_groups:
            rows_note = ("Вердикт приёмки выведен из ПОЛНОГО прогона. Групповые прогоны ниже — "
                         "подмножества его же проверок и в это число НЕ входят: складывать их с "
                         "полным прогоном нельзя, это посчитало бы одни проверки дважды.")
        else:
            rows_note = (
                f"Вердикт приёмки выведен из ПОЛНОГО прогона ({rows_complete} строк). Групповые "
                f"прогоны ниже входят в него НЕ ЦЕЛИКОМ и в это число НЕ входят: измерено "
                f"{len(only_in_groups)} имён строк, которые есть ТОЛЬКО в группах "
                f"({', '.join(only_in_groups[:8])}{'…' if len(only_in_groups) > 8 else ''}). Причина "
                f"у блоков C1/C2 своя: ветки `--assembly-only` и `--mate-only`, которыми сняты "
                f"`assembly.json` ({next((g['rows'] for g in group_runs if g['group'] == 'assembly'), '?')} строк) "
                f"и `mate.json` ({next((g['rows'] for g in group_runs if g['group'] == 'mate'), '?')} строк), "
                f"полным прогоном НЕ вызываются, поэтому блоки ДОПОЛНЯЮТ его, а не повторяют по "
                f"частям. Складывать всё равно нельзя: общее число различных имён строк — "
                f"{distinct_union}, а сумма посчитала бы общие строки дважды.")

    # ТРИ УРОВНЯ ОТДЕЛЬНО. Прежде здесь стоял один вердикт «PASS, если строк с FAIL нет», и он
    # читался как «обязательный объём выполнен» — то есть канал и объём подменяли друг друга.
    # Добавлено вместе с правилом закрытия объёма в scripts/acceptance-levels.py.
    #
    # ЧЕТВЁРТЫЙ УРОВЕНЬ — КЛИЕНТСКАЯ ПРИЁМКА — считается ЗДЕСЬ ЖЕ И ДО ВЕРДИКТА. Добавлено
    # по наряду JOURNAL_SHARING_FIX_DEVELOPER_PROMPT.md §B. Прежде блок
    # `client_acceptance` вычислялся в самом литерале паспорта, уже ПОСЛЕ вердикта, и в правило не
    # попадал вовсе; следствие измерено на артефактах сеанса 2
    # (`scratch/image-client-session-20260921-run2/passport-dryrun/delivery-passport.json`):
    # `acceptance.verdict PASS`, `fully_ready true` — при `client_acceptance.verdict FAIL` и
    # `tools_visible 0`. Заголовок «PASS» поверх провалившейся клиентской приёмки — не опечатка, а
    # ровно то, что даёт правило, не спрашивающее об уровне.
    scope = levels.evaluate_release_scope(ROOT)
    entry = client_entry(REPORTS)
    transport = {
        "verdict": "PASS" if (package.get("verdict") == "PASS"
                              and entry.get("verdict") == "PASS") else "FAIL",
        "subject": "поставка и запись клиента: доходят ли файлы и запускается ли записанное",
        "package_verdict": package.get("verdict"),
        "package_files": package.get("file_count"),
        "package_problems": package.get("problems"),
        "schema_mismatches": package.get("schema_mismatches"),
        "repo_drift": package.get("repo_drift"),
        "client_entry_verdict": entry.get("verdict"),
        "client_entry_report": entry.get("report"),
    }
    client_acceptance_block = client_acceptance(package)
    # INVARIANT: the delivery verdict comes from the full run only. Group runs are published beside
    # it, and their sum is not a full run, so an absent report is a NAMED refusal, not a PASS.
    full_run = None if complete is None else {"report": complete["report"], "rows": complete["rows"]}
    acceptance_levels = levels.summarize_levels(dict(total_counts), scope, transport,
                                                client_acceptance_block, full_run)
    if complete is None:
        # The rule already refuses without a full run; the passport is the only place that knows
        # WHERE it looked, so the named path (and `all.json` beside it) replaces the generic reason.
        acceptance_levels["full_run"]["reason"] = full_problem
    acceptance_levels["mandatory_scope"]["profile_revision"] = scope.get("profile_revision")
    if scope["problems"]:
        acceptance_levels["mandatory_scope"]["problems"] = scope["problems"]

    source = _source_state()

    passport = {
        "run_id": RUN_ID,
        "generated_utc": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
        # ИЗ ЧЕГО СОБРАНА ПОСТАВКА — отдельно от «что поставлено» (хеши сборок). Без этого поля
        # хеши совпадают, а исходник принятой поставки из репозитория не восстанавливается
        # (дефект M14 ревью).
        "source": source,
        "environment": {
            "os": "Microsoft Windows 10.0.26200",
            "runtime": ".NET 10.0.12 (Microsoft.WindowsDesktop.App 10.0.12 установлен — "
                       "поставка --self-contained false)",
            "delivery_dir": delivery,
            "launch_command": os.path.join(delivery, "KompasMcp.Host.exe") + " --config "
                              + os.path.join(ROOT, "config", "kompas-mcp.local.json"),
            "local_config": os.path.join(ROOT, "config", "kompas-mcp.local.json"),
            "local_config_note": "содержит абсолютные пути этой машины и в поставку не входит; "
                                 "в поставке только шаблон config/kompas-mcp.example.json",
            "worker_path_env": package.get("worker_path_env"),
            **kompas_facts(),
        },
        "package": {
            "file_count": package.get("file_count"),
            "size_mb": package.get("size_mb"),
            "pe_machine": package.get("pe_machine"),
            "host_path": package.get("host_path"),
            "host_sha256": package.get("host_sha256"),
            "host_dll_sha256": package.get("host_dll_sha256"),
            "worker_path": package.get("worker_path"),
            "worker_sha256": package.get("worker_sha256"),
            "worker_dll_sha256": package.get("worker_dll_sha256"),
            "adapter_sha256": package.get("adapter_sha256"),
            "server_info": package.get("server_info"),
            "protocol_version": package.get("protocol_version"),
            "tools_count": package.get("tools_count"),
            "schemas_shipped_count": package.get("schemas_shipped_count"),
            "schema_mismatches": package.get("schema_mismatches"),
            "repo_drift": package.get("repo_drift"),
            "problems": package.get("problems"),
            "verdict": package.get("verdict"),
        },
        "acceptance": {
            "groups": groups,
            # `rows` — строки ПОЛНОГО прогона: это и есть полный набор проверок в одном процессе.
            "rows": rows_complete,
            "rows_complete_run": rows_complete,
            "rows_complete_run_source": complete_source,
            "rows_group_runs": rows_group_runs,
            "rows_group_runs_note": rows_note,
            "failed": total_failed,
            "measured_binaries": {
                "rule": "Приёмка поставки проводится её собственными двоичными файлами: "
                        "scripts/mcp-smoke.py --host <поставка>/KompasMcp.Host.exe, Worker берётся "
                        "рядом с Host. apphost-заглушка .exe в Debug и Release одинакова, поэтому "
                        "сверяются управляемые сборки.",
                "fields": list(MEASURED_BINARY_FIELDS),
                "package": {field: package.get(field) for field in MEASURED_BINARY_FIELDS},
                "divergences": measured_binaries,
                "verdict": "PASS" if not measured_binaries else "FAIL",
                "note": ("Пусто — отчёты групп сняты на сборке поставки. Непусто — паспорт "
                         "описывает поставку, приёмка которой проведена на другой сборке; такое "
                         "публикуется только осознанно, ключом --allow-foreign-binaries, и "
                         "расхождения остаются здесь перечисленными."),
            },
            "transport_and_delivery": acceptance_levels["transport_and_delivery"],
            "functional_acceptance": acceptance_levels["functional_acceptance"],
            "mandatory_scope": acceptance_levels["mandatory_scope"],
            # Четвёртый уровень: он входит в `fully_ready`, поэтому печатается рядом с тремя — иначе
            # читатель увидел бы FAIL, не видя, от какого уровня он пришёл.
            "client_acceptance": acceptance_levels["client_acceptance"],
            # The full run is published as a level of its own: the verdict rests on it, and an
            # absent report is named here rather than replaced by the sum of the group runs.
            "full_run": acceptance_levels["full_run"],
            "fully_ready": acceptance_levels["fully_ready"],
            "verdict": acceptance_levels["verdict"],
            "verdict_rule": acceptance_levels["verdict_rule"],
            "verdict_note": ("Вердикт обязательного объёма НЕ выводится из строк приёмки: приёмка "
                             "покрывает часть режимов, а объём считается по строкам матрицы тем же "
                             "правилом, что и в coverage/solid-v24/matrix.md."),
        },
        "client_entry": entry,
        # Тот же объект, что ушёл в правило уровней: вердикт и блок отчёта обязаны быть ОДНИМ
        # чтением, иначе паспорт снова мог бы напечатать вердикт по одной редакции блока, а рядом
        # положить другую.
        "client_acceptance": client_acceptance_block,
        "notes": [
            "Приёмка идёт по бинарям поставки: scripts/mcp-smoke.py --host <поставка>; "
            "KOMPAS_MCP_WORKER_PATH не задаётся, Worker берётся рядом с Host. Это СВЕРЯЕТСЯ, а не "
            "заявляется: блок acceptance.measured_binaries сравнивает управляемые сборки каждой "
            "группы с поставкой и при расхождении ОТКАЗЫВАЕТ в записи паспорта (ключ "
            "--allow-foreign-binaries публикует расхождение полем, а не прячет).",
            "Полный прогон не заменяет отдельные группы вращения, отверстия и скругления — они "
            "измеряют больше строк на ту же возможность.",
            double_count_note,
            "Группа определённости эскиза идёт первой: она создаёт внешний документ, который "
            "открывает строка KS.09 полного прогона.",
            "client_entry и client_acceptance — разные утверждения: первое про запуск записи из "
            "конфига, второе про реальные вызовы инструментов агентом клиента. Одно не заменяет "
            "другое.",
            "Подтверждение записи клиентом проверяется отдельно (scripts/verify-mcp-approval.py): "
            "и client_entry, и client_acceptance запускают Host сами и потому не различают "
            "«запись рабочая» и «клиент её запустит».",
            "Вердикт паспорта — производная ЧЕТЫРЁХ уровней (транспорт/доставка, функциональная "
            "приёмка, обязательный объём, клиентская приёмка) и не может быть PASS, если хоть один "
            "не пройден. Правило и контроль к нему (положительный плюс по одному отрицательному на "
            "уровень) живут в scripts/acceptance-levels.py (--self-test); своя копия правила в "
            "паспорте разошлась бы с клиентской приёмкой. Клиентская приёмка вошла в правило "
            "21.09.2026: до этого паспорт печатал `verdict PASS` и `fully_ready true` рядом с "
            "собственным `client_acceptance.verdict FAIL` (измерено на артефактах сеанса 2), а "
            "`client_acceptance: not_run` не мешал вердикту вовсе.",
            "`client_acceptance` встречается ДВАЖДЫ и это разные вещи: в `acceptance` лежит "
            "УРОВЕНЬ (вердикт и причина отказа, он входит в `fully_ready`), в корне паспорта — "
            "ПОЛНЫЙ блок отчёта клиентской приёмки (сеанс, pid, сценарии, строки). Один без другого "
            "читается неверно: вердикт без блока не объясняет, что именно клиент не сделал, а блок "
            "без вердикта не говорит, как он повлиял на выпуск.",
            "ОБЪЁМ ВЫПУСКА — ТРИ ПРОФИЛЯ (`mechanical-core-v1`, `assemblies-minimal-v1`, "
            "`mates-minimal-v1`). `mandatory_scope.profiles` печатает числители и знаменатели "
            "КАЖДОГО профиля рядом со сводкой; вердикт `COMPLETE` требует закрытия ВСЕХ трёх. "
            "Знаменатель ядра не подменяется расширенным составом: прежний `COMPLETE 54/54 · 15/15` "
            "описывал только ядро и не является gate объединённого выпуска.",
        ],
    }

    # ПОСТАВКА ИЗ ГРЯЗНОГО ДЕРЕВА НЕ ПРИНИМАЕТСЯ МОЛЧА.
    #
    # Хеши сборки утверждают «что поставлено», но не «из чего»: при незакоммиченных правках
    # восстановить исходник принятой поставки из репозитория нельзя, и паспорт, который этого не
    # называет, выдаёт поставку за воспроизводимую (дефект M14 ревью). Отказ снимается
    # только ЯВНЫМ ключом, то есть осознанным решением, а не умолчанием.
    if source.get("tree_dirty") and "--allow-dirty-tree" not in sys.argv[1:]:
        print(f"ОТКАЗ: дерево репозитория не чистое — {source['changed_files']} изменённых файлов "
              f"поверх коммита {source.get('commit_short')}.")
        for line in source.get("changed_files_sample", [])[:10]:
            print("  -", line)
        print("Паспорт поставки не издаётся из грязного дерева: закоммитьте исходное состояние "
              "поставки либо укажите --allow-dirty-tree, если невоспроизводимость осознана.")
        return 1

    os.makedirs(OUT_DIR, exist_ok=True)
    out = os.path.join(OUT_DIR, "delivery-passport.json")
    # Паспорт пишется в файл с ФИКСИРОВАННЫМ именем, поэтому прогон без ключей затирает паспорт
    # ДРУГОЙ поставки. Так был потерян прежний
    # `docs/acceptance/delivery-20260918/delivery-passport.json`: скрипт вызвали без ключей, и он
    # молча записал поверх. Теперь запись поверх паспорта другой поставки отказывает и требует
    # явного `--force` — потеря обязана быть решением, а не побочным эффектом.
    if os.path.exists(out) and "--force" not in sys.argv[1:]:
        try:
            with open(out, encoding="utf-8-sig") as fh:
                previous_run_id = (json.load(fh) or {}).get("run_id")
        except (OSError, ValueError):
            previous_run_id = None
        if previous_run_id and previous_run_id != RUN_ID:
            print(f"ОТКАЗ: {out} описывает поставку {previous_run_id!r}, "
                  f"а собирается {RUN_ID!r}.")
            print("Паспорт другой поставки не перезаписывается молча: "
                  "укажите --out для своего каталога либо --force, если потеря прежнего паспорта "
                  "осознана.")
            return 1
    with open(out, "w", encoding="utf-8") as fh:
        json.dump(passport, fh, ensure_ascii=False, indent=2)
    print("записано:", out)
    print(json.dumps({
        "acceptance": passport["acceptance"]["verdict"],
        "fully_ready": passport["acceptance"]["fully_ready"],
        "levels": {k: passport["acceptance"][k]["verdict"]
                   for k in ("transport_and_delivery", "functional_acceptance", "mandatory_scope")},
        "mandatory_scope": f"{passport['acceptance']['mandatory_scope']['modes_closed']}/"
                           f"{passport['acceptance']['mandatory_scope']['modes_total']} режимов, "
                           f"{passport['acceptance']['mandatory_scope']['deps_closed']}/"
                           f"{passport['acceptance']['mandatory_scope']['deps_total']} зависимостей",
        "rows_complete_run": rows_complete,
        "rows_complete_run_source": complete_source,
        "rows_group_runs": rows_group_runs,
        # ПОДСКАЗКА ЧИТАТЕЛЮ — ИЗ ИЗМЕРЕНИЯ, а не вписана текстом. Здесь стояло «подмножества
        # полного прогона; НЕ прибавлять к нему», и для блоков C1/C2 это ЛОЖЬ: `assembly` и `mate`
        # в полный прогон не входят (строк `ASM.*`/`MATE.*` в нём ноль). Запрет «не прибавлять»
        # остаётся верным, но ПРИЧИНА у него другая, и читатель обязан её видеть.
        "rows_group_runs_note": (
            "подмножества полного прогона; НЕ прибавлять к нему" if not only_in_groups else
            f"в полный прогон входят НЕ ЦЕЛИКОМ: {len(only_in_groups)} имён есть только в группах "
            f"({', '.join(only_in_groups[:6])}{'…' if len(only_in_groups) > 6 else ''}); блоки C1/C2 "
            f"дополняют полный прогон (их ветки полным прогоном не вызываются). Всё равно НЕ "
            f"прибавлять: общее число различных проверок — {distinct_union}, а сумма посчитала бы "
            f"общие строки дважды"),
        "failed": total_failed,
        "groups": [(g["group"], g["rows"], g["verdicts"]) for g in groups],
        # `.get`, а не `[...]`: когда проверки записи клиента не было, блок отвечает
        # `{"status": "not_run"}` и ключа `verdict` в нём НЕТ. Прямое обращение роняло генератор
        # паспорта на KeyError уже ПОСЛЕ записи файла — то есть паспорт оставался, а код возврата
        # говорил об отказе (найдено при сборке паспорта поставки
        # publish-b3-20260919-identity-fixed). Отсутствие проверки — это состояние, а не ошибка.
        "client_entry": passport["client_entry"].get("verdict"),
        "client_entry_status": passport["client_entry"].get("status"),
        "client_acceptance": passport["client_acceptance"]["status"],
        "client_acceptance_verdict": passport["client_acceptance"]["verdict"],
    }, ensure_ascii=False, indent=2))
    print("отчёты в каталоге:",
          [os.path.basename(p) for p in sorted(glob.glob(os.path.join(REPORTS, "*.json")))])


if __name__ == "__main__":
    # Самопроверка прибора: правило уровней (положительный набор и по одному отрицательному на
    # каждый уровень), сторож сборок и контроль вердикта НА АРТЕФАКТАХ СЕАНСА 2 — генератор обязан
    # дать FAIL при провалившейся клиентской приёмке и PASS при пройденной, на одних и тех же
    # отчётах. Все три обязаны уметь отказать; ни один не имеет права «пройти» молча.
    if "--self-test" in sys.argv[1:]:
        raise SystemExit(levels.self_test() or self_test_measured_binaries()
                         or self_test_client_gate() or self_test_foreign_delivery()
                         or self_test_full_run_report() or self_test_client_identity())
    # `main()` возвращает код: без `SystemExit` отказ (например, защита от перезаписи чужого
    # паспорта) печатался, но наружу отдавал 0 — вызывающая цепочка видела успех там, где записи
    # НЕ было. Возврат значения обязан быть видимым.
    raise SystemExit(main())
