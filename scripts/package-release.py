"""Packs an accepted delivery folder into the public release assets.

Usage:
  python scripts/package-release.py --delivery artifacts/<delivery> --tag vX.Y.Z
                                    --passport docs/acceptance/<delivery>/delivery-passport.json
                                    --title "KompasMCP X.Y.Z - <темы выпуска>"
                                    [--out artifacts/release/<tag>]
  python scripts/package-release.py --self-test

INVARIANT (release identity), checked before a single file is written:
  - the tag is "v" + <Version> from Directory.Build.props;
  - every own assembly carries the same stamp "<Version>+<commit>"; that commit is the build commit;
  - the passport belongs to this delivery (Host.dll hash), says PASS / fully_ready, from a clean tree;
  - product sources are identical at the build commit and at the passport commit. The SDK stamps HEAD
    even for a dirty tree, so this diff is what reveals a delivery built from uncommitted sources.
History: docs/decisions/releases.md#versioning

INVARIANT (release text), checked at the same point: the title is "KompasMCP <Version> - <themes>",
the notes docs/distribution/<tag>.md open with that title, and neither they nor any text file of the
ZIP carries a long dash (scripts/lint-dashes.py). The release is published with the printed command.
History: docs/decisions/releases.md#dashes

Writes the release assets next to each other, ready for a GitHub Release:
  KompasMCP-<tag>-win-x64.zip   the delivery as is, plus LICENSE, notices, install notes, installer
  kompas-mcp-<Version>-win-x64.mcpb  the same delivery under `server/`, plus the rendered MCPB manifest
  release-manifest.json         public manifest: tag, scope, requirements, own assembly hashes
  KompasMCP-<tag>-sbom.cdx.json  CycloneDX bill of materials of the delivery (see docs/decisions/releases.md#sbom)
  SHA256SUMS.txt                SHA-256 of every asset above
and, next to them but NOT a release asset:
  server.json                   catalog entry of the .mcpb, for `mcp-publisher publish`

INVARIANT: the delivery is copied byte for byte; this script adds files, never rebuilds or edits a
binary. A release that needs a different binary needs a new accepted delivery first.
"""

import argparse
import base64
import datetime
import hashlib
import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import uuid
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def _load_dash_guard():
    """scripts/lint-dashes.py as a module: one definition of a long dash for both tools."""
    spec = importlib.util.spec_from_file_location("lint_dashes", os.path.join(ROOT, "scripts", "lint-dashes.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


DASHES = _load_dash_guard()

OWN_ASSEMBLIES = [
    "KompasMcp.Host.exe", "KompasMcp.Host.dll", "KompasMcp.Worker.exe", "KompasMcp.Worker.dll",
    "KompasMcp.Api5Adapter.dll", "KompasMcp.Domain.dll", "KompasMcp.Contracts.dll",
]

# INVARIANT (release scope): the profile list and EVERY number in it come from the release profiles
# themselves, measured by acceptance-levels.py - never from a literal that can go stale. The
# release stopped because a hand-kept list missed one profile; here a profile present in
# coverage/solid-v24/release-profiles/ cannot be omitted, and its ratio is measured, not claimed.
# Only the wording below is editorial: a release title cannot be measured. A profile without wording
# is NOT dropped - it falls back to its own meta.title and is still named in the manifest. A title
# here names a capability, not a KOMPAS version: one delivery serves every version the installer takes.
PROFILE_TEXT = {
    "mechanical-core-v1": {"title": "Детали: твердотельное моделирование", "scope": "детали"},
    "assemblies-minimal-v1": {"title": "Сборки", "scope": "сборки"},
    "mates-minimal-v1": {"title": "Сопряжения", "scope": "сопряжения"},
    "drawings-minimal-v1": {
        "title": "Чертежи: виды, размеры, формат листа, штамп, DXF/DWG, техтребования",
        "scope": "чертежи"},
    "variables-material-minimal-v1": {
        "title": "Переменные и материал детали", "scope": "переменные и материал"},
    "assembly-interference-minimal-v1": {
        "title": "Пересечения и зазоры между компонентами сборки",
        "scope": "пересечения и зазоры сборки"},
    "sketch-bulk-minimal-v1": {
        "title": "Массовая геометрия эскиза: нативная полилиния, сплайн",
        "scope": "массовая геометрия эскиза"},
    "variables-bind-minimal-v1": {"title": "Создание переменных и привязка параметров"},
    "assembly-ext-v1": {
        "title": "Массивы компонентов, вложенный компонент, симметрия и зависимое положение"},
    "bom-minimal-v1": {"title": "Состав изделия"},
    "direct-faces-v1": {"title": "Прямая правка граней"},
    "dismantle-minimal-v1": {"title": "Разнесённый вид сборки"},
    "drafts-minimal-v1": {"title": "Уклоны граней"},
    "export-inertia-minimal-v1": {"title": "Экспорт STL и моменты инерции"},
    "master-geometry-minimal-v1": {"title": "Мастер-геометрия"},
    "material-toward-minimal-v1": {"title": "Сторона материала"},
    "mechanical-mates-minimal-v1": {"title": "Механические сопряжения: передача"},
    "rib-v1": {"title": "Рёбра жёсткости"},
    "sections-minimal-v1": {"title": "Динамическое сечение модели"},
    "sheet-metal-minimal-v1": {"title": "Листовой металл"},
    "sketch-constraints-minimal-v1": {"title": "Ограничения и размеры эскиза"},
    "spec-ext-v1": {"title": "Документ-спецификация и строки спецификации модели"},
    "spec-spw-v1": {"title": "Документ-спецификация (.spw): строки и дополнительные колонки"},
    "threads-minimal-v1": {"title": "Резьба: условное изображение"},
}

# Spelled-out count of profiles for the release text; the noun agrees with the numeral. Beyond the
# table the number is printed as digits, which is honest but visibly not the editorial style.
NUMERAL_WORDS = ("ноль", "один", "два", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять",
                 "десять", "одиннадцать", "двенадцать", "тринадцать", "четырнадцать", "пятнадцать",
                 "шестнадцать", "семнадцать", "восемнадцать", "девятнадцать", "двадцать")


def profiles_phrase(count):
    """«семь профилей» for a spelled-out count, digits beyond the table."""
    if count >= len(NUMERAL_WORDS):
        return f"{count} профилей"
    noun = "профиль" if count == 1 else ("профиля" if 2 <= count <= 4 else "профилей")
    return f"{NUMERAL_WORDS[count]} {noun}"


# INVARIANT (release wording): each «not included» line lives in data next to the profiles and names
# the tools whose presence in the delivery would make it false. The manifest must not describe the
# memory of whoever assembles the release. An empty tool list needs `why_no_tool`.
# History: docs/decisions/releases.md#not-included
NOT_INCLUDED_REL = "coverage/solid-v24/release-not-included.json"


def _load_levels():
    """scripts/acceptance-levels.py as a module: one definition of the release scope for both tools."""
    spec = importlib.util.spec_from_file_location(
        "acceptance_levels", os.path.join(ROOT, "scripts", "acceptance-levels.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def profile_title(root, profile_rel):
    """`meta.title` of one release profile, or None."""
    with open(os.path.join(root, profile_rel), encoding="utf-8-sig") as handle:
        return (json.load(handle).get("meta") or {}).get("title")


def measured_profiles(root):
    """Manifest entries {id, title, scope_label, modes, deps}: the set and the numbers are MEASURED."""
    scope = _load_levels().evaluate_release_scope(root)
    entries = []
    for profile in scope["profiles"]:
        profile_id = profile["profile_id"]
        text = PROFILE_TEXT.get(profile_id) or {}
        title = text.get("title") or profile_title(root, profile["profile_artifact"])
        if not title:
            sys.exit(f"профиль {profile_id} без заголовка: нет ни в PROFILE_TEXT, ни в meta.title")
        entries.append({
            "id": profile_id,
            "title": title,
            "scope_label": text.get("scope") or title,
            "modes": f'{profile["modes_closed"]}/{profile["modes_total"]}',
            "deps": f'{profile["deps_closed"]}/{profile["deps_total"]}',
        })
    return entries


def not_included_entries(root):
    """The «not included» entries as data: the wording plus the tools that would contradict it."""
    with open(os.path.join(root, NOT_INCLUDED_REL), encoding="utf-8-sig") as handle:
        return json.load(handle)["entries"]


def not_included_problems(entries, tools):
    """Why the wording cannot describe a release of `tools`; empty when it can.

    `tools` is the schema set of the DELIVERY - the same one the manifest `tools` is built from.
    """
    problems = []
    for index, entry in enumerate(entries, 1):
        text = (entry.get("text") or "").strip()
        if not text:
            problems.append(f"{NOT_INCLUDED_REL}: запись {index} без поля text")
            continue
        contradicted = entry.get("contradicted_by_tools")
        if not isinstance(contradicted, list):
            problems.append(f"{NOT_INCLUDED_REL}: строка «{text}» без списка contradicted_by_tools")
            continue
        if not contradicted and not (entry.get("why_no_tool") or "").strip():
            problems.append(f"{NOT_INCLUDED_REL}: строка «{text}» не назвала ни инструмента, "
                            "который её опроверг бы, ни why_no_tool: проверить её нечем")
            continue
        for tool in contradicted:
            if tool in tools:
                problems.append(f"{NOT_INCLUDED_REL}: строка «{text}» объявляет «не входит», "
                                f"а инструмент {tool} есть в наборе схем выпуска")
    return problems


def not_included_lines(entries, profile_count):
    """The manifest wording: the data lines in order, then the P6 line counted from the profiles."""
    return [entry["text"] for entry in entries] + [
        f"полный каталог P6 (выпуск закрывает {profiles_phrase(profile_count)} выше)"]


TAG_RE = re.compile(r"^v(\d+)\.(\d+)\.(\d+)$")
PROPS_VERSION_RE = re.compile(r"<Version>\s*([^<\s]+)\s*</Version>")
# The SDK writes "<Version>+<full commit>" into AssemblyInformationalVersion: UTF-8 in metadata and
# UTF-16 in the Win32 version resource. Either copy is enough to read the stamp.
STAMP_RE = re.compile(r"(\d+\.\d+\.\d+)\+([0-9a-f]{40})")


def product_version(props_text):
    """`<Version>` of Directory.Build.props, or None."""
    m = PROPS_VERSION_RE.search(props_text)
    return m.group(1) if m else None


def tag_problem(tag, version):
    """Why `tag` cannot name a release of `version`; None when it can."""
    if not TAG_RE.match(tag):
        return f"тег «{tag}» не в форме vMAJOR.MINOR.PATCH (например v0.1.0)"
    if version is None:
        return "в Directory.Build.props нет <Version>"
    if tag != "v" + version:
        return f"тег «{tag}» не совпадает с версией продукта «{version}» (ожидается «v{version}»)"
    return None


def dash_problems(label, text):
    """One problem per long dash in `text`, named by `label:line:column`."""
    return [f"{label}:{line}:{col}: {name} - в публикуемом тексте тире пишется дефисом «-»"
            for line, col, name in DASHES.dash_findings(text)]


def title_problems(title, version):
    """Why `title` cannot name the release of `version`; empty when it can."""
    problems = dash_problems("заголовок", title)
    prefix = f"KompasMCP {version} - "
    if not title.startswith(prefix) or not title[len(prefix):].strip():
        problems.append(f"заголовок «{title}» не в форме «{prefix}<темы выпуска>»")
    return problems


def notes_problems(notes_name, notes_text, title):
    """Why the notes cannot go out under `title`; empty when they can."""
    if notes_text is None:
        return [f"нет заметок к выпуску {notes_name}"]
    problems = dash_problems(notes_name, notes_text)
    first = notes_text.lstrip("﻿").splitlines()[0] if notes_text.strip() else ""
    if first != "# " + title:
        problems.append(f"{notes_name}: первая строка «{first}» не совпадает с «# {title}»")
    return problems


def stamps_in(data):
    """Every `(version, commit)` stamp found in a binary."""
    found = set(STAMP_RE.findall(data.decode("latin-1")))
    found |= set(STAMP_RE.findall(data.decode("utf-16-le", "ignore")))
    return found


def stamp_problem(name, stamps, version):
    """Why one assembly's stamp disagrees with the release version; None when it agrees."""
    if not stamps:
        return f"{name}: штамп «версия+коммит» не найден"
    if len(stamps) > 1:
        return f"{name}: несколько разных штампов {sorted(stamps)}"
    got_version, _ = next(iter(stamps))
    if got_version != version:
        return f"{name}: версия в сборке {got_version}, а у выпуска {version}"
    return None


def build_commit_problem(commits):
    """Why the assemblies do not name one build commit; None when they do."""
    if len(commits) != 1:
        return f"сборки поставки названы разными коммитами: {sorted(c[:12] for c in commits)}"
    return None


def passport_problems(passport, host_dll_sha256):
    """Why the passport does not admit this delivery to a release; empty when it does."""
    problems = []
    acceptance = passport.get("acceptance") or {}
    if acceptance.get("verdict") != "PASS" or acceptance.get("fully_ready") is not True:
        problems.append(f"паспорт не допускает выпуск: verdict={acceptance.get('verdict')}, "
                        f"fully_ready={acceptance.get('fully_ready')}")
    if (passport.get("package") or {}).get("host_dll_sha256") != host_dll_sha256:
        problems.append("паспорт описывает другую поставку: хеш KompasMcp.Host.dll не совпадает")
    source = passport.get("source") or {}
    if not source.get("measured") or not source.get("commit"):
        problems.append("в паспорте не измерен исходный коммит")
    elif source.get("tree_dirty") is not False:
        problems.append("паспорт выпущен из грязного дерева: исходник поставки не восстанавливается")
    return problems


def manifest_counts(passport, schemas):
    """The manifest's two counts, each taken from its own source.

    INVARIANT: `tools_count` is what `tools/list` publishes, `operations_count` is the number of
    registry operations (one schema file each). MEASURED: the two differ since the catalog became
    fixed, and a single number read as "tools" was wrong for every client of the manifest. The
    published count is the delivery's own `tools/list` measurement, carried by the passport as
    `package.tools_count`; the schema count is read from the delivery. A passport without the
    published number gives `None` and the release is refused, never a literal.
    History: docs/decisions/releases.md#manifest-counts
    """
    published = (passport.get("package") or {}).get("tools_count")
    if not isinstance(published, int) or isinstance(published, bool) or published <= 0:
        published = None
    return {"tools_count": published, "operations_count": len(schemas)}


# Paths whose content decides the binaries. Docs, coverage and scripts do not reach a delivery.
# INVARIANT: the build commit and the passport commit may differ; the sources below may not.
# History: docs/decisions/releases.md#build-passport-commits
PRODUCT_SOURCES = ["src", "Directory.Build.props", "Directory.Build.targets",
                   "Directory.Packages.props", "global.json", "NuGet.config"]


def sources_problem(build_commit, passport_commit):
    """Why product sources differ between the build commit and the passport commit; None if equal."""
    done = subprocess.run(["git", "diff", "--quiet", build_commit, passport_commit, "--", *PRODUCT_SOURCES],
                          cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if done.returncode == 0:
        return None
    if done.returncode == 1:
        return (f"исходники продукта в коммите сборки {build_commit[:12]} и в коммите паспорта "
                f"{passport_commit[:12]} различаются: поставка собрана не из закоммиченного исходника")
    return f"git diff не выполнен: {done.stderr.decode('utf-8', 'replace').strip()}"


def self_test_profile_catalog():
    """The manifest must name one entry per profile file, MEASURED from the copied directory.

    The hand-kept list this replaces failed by OMISSION - a new profile simply did not appear. So the
    check is about the count following the directory, not about a specific profile: the real catalog
    is copied, one more profile file is added, and the manifest must name exactly one entry more than
    the source directory held. The expected count is derived from that directory, not spelled out:
    the literal "eight" went stale the moment a new profile was added to the real catalog.
    """
    source = os.path.join(ROOT, "coverage", "solid-v24")
    profiles_dir = os.path.join(source, "release-profiles")
    copied = [name for name in os.listdir(profiles_dir) if name.endswith(".json")]
    with tempfile.TemporaryDirectory(prefix="profile-catalog-") as root:
        target = os.path.join(root, "coverage", "solid-v24")
        os.makedirs(os.path.join(target, "release-profiles"))
        shutil.copy(os.path.join(source, "matrix.json"), os.path.join(target, "matrix.json"))
        for name in copied:
            shutil.copy(os.path.join(profiles_dir, name),
                        os.path.join(target, "release-profiles", name))
        extra = {"meta": {"profile_id": "selftest-extra-v1", "revision": "1.0",
                          "title": "Дополнительный профиль контроля прибора"},
                 "modes": [], "common_dependencies": []}
        with open(os.path.join(target, "release-profiles", "selftest-extra-v1.json"), "w",
                  encoding="utf-8") as handle:
            json.dump(extra, handle)
        entries = measured_profiles(root)
    expected = len(copied) + 1
    return (len(entries) == expected,
            f"каталог из {len(copied)} профилей плюс один даёт {len(entries)} записей манифеста "
            f"(ожидание {expected})")


def self_test_not_included():
    """The «not included» guard on COPIES of both inputs: the wording file and the schema set.

    The literal this replaces went stale by itself, so the controls are about the check firing, not
    about one particular line: an injected line contradicting a tool the copy really carries must
    refuse, the same line without that tool must pass, and a line naming neither a tool nor a reason
    must refuse. The last control runs the SHIPPED wording against the SHIPPED schema set.
    """
    with tempfile.TemporaryDirectory(prefix="not-included-") as root:
        target = os.path.join(root, "coverage", "solid-v24")
        os.makedirs(target)
        shutil.copy(os.path.join(ROOT, NOT_INCLUDED_REL),
                    os.path.join(target, os.path.basename(NOT_INCLUDED_REL)))
        shutil.copytree(os.path.join(ROOT, "schemas"), os.path.join(root, "schemas"))
        real = not_included_entries(root)
        # Tool names carry the `kompas_` prefix, exactly as `schemas` does in main(): a copy that
        # dropped it would let every control pass without ever comparing a name.
        tools = sorted(name[:-len(".json")]
                       for name in os.listdir(os.path.join(root, "schemas"))
                       if name.startswith("kompas_") and name.endswith(".json"))
        tool = tools[0]
        injected = {"text": "контроль прибора: строка, противоречащая инструменту выпуска",
                    "contradicted_by_tools": [tool]}
        blind = {"text": "контроль прибора: строка без стражи", "contradicted_by_tools": []}
        without = [name for name in tools if name != tool]
        return [
            (not_included_problems(real + [injected], tools) != [],
             "строка, противоречащая инструменту набора схем, отвергнута"),
            (not_included_problems(real + [injected], without) == [],
             "та же строка без этого инструмента проходит"),
            (not_included_problems(real + [blind], tools) != [],
             "пустой contradicted_by_tools без why_no_tool отвергнут"),
            (not_included_problems(real, tools) == [],
             f"строк «не входит» в данных {len(real)} - против набора схем поставки расходятся 0"),
        ]


def write_bundle(path, payload, manifest_text):
    """A bundle shaped like `mcpb pack` output, written without `npx`: the self-test's fixture."""
    with zipfile.ZipFile(path, "w") as bundle:
        bundle.writestr("manifest.json", manifest_text)
        for rel, data in payload.items():
            bundle.writestr("server/" + rel, data)
    return path


def self_test_bundle():
    """The `.mcpb` and catalog arms: each refusal fires on fixed input, the shipped templates pass.

    No network and no `npx`: the arms call the decisions the release takes, and the bundle they read
    is written here. A leftover placeholder and a dash cannot be produced by the shipped templates,
    so each gets its own arm on an edited copy of the rendered text.
    """
    version, tag = "0.4.1", "v0.4.1"
    name = MCPB_NAME.format(version=version)
    url = RELEASE_ASSET_URL.format(tag=tag, name=name)
    manifest_text = render(read_template(MCPB_MANIFEST_REL), {"VERSION": version})
    with tempfile.TemporaryDirectory(prefix="bundle-selftest-") as root:
        delivery = os.path.join(root, "delivery")
        files, payload = [], {}
        for rel, data in (("KompasMcp.Host.exe", b"exe"), ("config/kompas-mcp.example.json", b"{}")):
            full = os.path.join(delivery, *rel.split("/"))
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, "wb") as handle:
                handle.write(data)
            files.append((rel, full))
            payload[rel] = data
        expected = {rel: sha256(full) for rel, full in files}
        bundle = write_bundle(os.path.join(root, name), payload, manifest_text)
        server_text = render(read_template(CATALOG_SERVER_REL),
                             {"VERSION": version, "MCPB_URL": url, "MCPB_SHA256": sha256(bundle)})
        good = json.loads(server_text)
        short = dict(good, description="я" * DESCRIPTION_LIMIT)
        long = dict(good, description="я" * (DESCRIPTION_LIMIT + 1))
        original, shutil.which = shutil.which, lambda tool: None
        try:
            no_npx, no_npx_problems = pack_mcpb(files, manifest_text, name, root)
        finally:
            shutil.which = original
        return [
            (no_npx is None and no_npx_problems != [], "без npx .mcpb не собран, причина названа"),
            (template_problems(MCPB_MANIFEST_REL, manifest_text) == [],
             f"шаблон {MCPB_MANIFEST_REL} подставлен полностью"),
            (template_problems("t", manifest_text.replace(version, "@VERSION@")) != [],
             "неподставленный @VERSION@ отвергнут"),
            (dash_problems(CATALOG_SERVER_REL, server_text) == [],
             f"шаблон {CATALOG_SERVER_REL} без длинных тире"),
            (dash_problems("s", server_text.replace("BOM", "BOM \u2014")) != [],
             "длинное тире в тексте server.json отвергнуто"),
            (mcpb_validation_problem(0, "Manifest schema validation passes!") is None,
             "прошедший validate принят"),
            (mcpb_validation_problem(1, "ERROR: server.type: Invalid enum value") is not None,
             "отказ validate назван причиной"),
            (bundle_version_problem(MCPB_MANIFEST_REL, json.loads(manifest_text), version) is None,
             "версия манифеста совпадает с <Version>"),
            (bundle_version_problem(MCPB_MANIFEST_REL, {"version": "0.4.0"}, version) is not None,
             "чужая версия манифеста отвергнута"),
            (bundle_version_problem(CATALOG_SERVER_REL, good, version) is None,
             "версия server.json совпадает с <Version>"),
            (mcpb_payload_problems(bundle, expected) == [],
             "server/ в .mcpb равен поставке"),
            (mcpb_payload_problems(write_bundle(
                os.path.join(root, "changed.mcpb"), dict(payload, **{"KompasMcp.Host.exe": b"ex"}),
                manifest_text), expected) != [], "другие байты файла в server/ отвергнуты"),
            (mcpb_payload_problems(write_bundle(
                os.path.join(root, "extra.mcpb"), dict(payload, **{"extra.txt": b"x"}), manifest_text),
                expected) != [], "лишний файл в server/ отвергнут"),
            (mcpb_payload_problems(write_bundle(
                os.path.join(root, "short.mcpb"), {"KompasMcp.Host.exe": b"exe"}, manifest_text),
                expected) != [], "недостающий файл в server/ отвергнут"),
            (server_problems(good, version, bundle, url) == [], "server.json описывает этот .mcpb"),
            (server_problems(dict(good, packages=[dict(good["packages"][0], fileSha256="0" * 64)]),
                             version, bundle, url) != [], "чужой fileSha256 отвергнут"),
            (server_problems(dict(good, packages=[dict(good["packages"][0], version="0.4.0")]),
                             version, bundle, url) != [], "чужая версия пакета отвергнута"),
            (server_problems(dict(good, packages=[dict(good["packages"][0], identifier="https://x")]),
                             version, bundle, url) != [], "чужой адрес пакета отвергнут"),
            (server_problems(long, version, bundle, url) != [],
             f"description длиннее {DESCRIPTION_LIMIT} символов отвергнут"),
            (server_problems(short, version, bundle, url) == [],
             f"description ровно {DESCRIPTION_LIMIT} символов принят"),
        ]


def self_test_sbom():
    """The BOM arms: one document that passes and one refusal per rule that keeps it honest.

    The fixture is a delivery of two files plus a restore graph of one package and one project, so
    every number in the document is read, not written by the test.
    """
    version = "0.4.1"
    with tempfile.TemporaryDirectory(prefix="sbom-selftest-") as root:
        delivery = os.path.join(root, "delivery")
        os.makedirs(delivery)
        own = []
        for name in ("KompasMcp.Host.exe", "KompasMcp.Domain.dll"):
            path = os.path.join(delivery, name)
            with open(path, "wb") as handle:
                handle.write(name.encode("utf-8"))
            own.append((name, path))
        with open(os.path.join(delivery, "KompasMcp.Host.runtimeconfig.json"), "w",
                  encoding="utf-8") as handle:
            json.dump({"runtimeOptions": {"framework": {
                "name": "Microsoft.NETCore.App", "version": "10.0.0"}}}, handle)
        assets = os.path.join(root, "project.assets.json")
        with open(assets, "w", encoding="utf-8") as handle:
            json.dump({"libraries": {
                "ModelContextProtocol/2.2.0": {
                    "type": "package", "sha512": base64.b64encode(b"x" * 64).decode("ascii")},
                "KompasMcp.Domain/0.4.1": {"type": "project"}}}, handle)
        names = [name for name, _ in own]
        good = sbom_document(version, own, [assets], framework_version(delivery))
        packages = [c for c in good["components"] if str(c.get("purl") or "").startswith("pkg:nuget/")]
        interop = next(c for c in good["components"]
                       if c.get("bom-ref") == INTEROP_COMPONENT["bom-ref"])
        without_domain = [c for c in good["components"] if c.get("name") != "KompasMcp.Domain.dll"]
        return [
            (sbom_problems(good, version, names) == [],
             f"годный SBOM принят, компонентов {len(good['components'])}"),
            (good["specVersion"] == SBOM_SPEC and good["bomFormat"] == "CycloneDX",
             f"формат CycloneDX {SBOM_SPEC}"),
            (good["serialNumber"].startswith("urn:uuid:")
             and sbom_document(version, own, [assets], framework_version(delivery))["serialNumber"]
             == good["serialNumber"], "серийный номер urn:uuid один и тот же на тех же данных"),
            (len(packages) == 1 and packages[0]["purl"] == "pkg:nuget/" + "ModelContextProtocol" + "@" + "2.2.0"
             and packages[0]["hashes"][0]["alg"] == "SHA-512", "пакет NuGet с purl и хешем из restore"),
            (any(c.get("type") == "framework" and c.get("version") == "10.0.0"
                 for c in good["components"]), "среда .NET названа из runtimeconfig поставки"),
            (not interop.get("hashes") and interop.get("properties"),
             "interop КОМПАС без файлов и с пометкой об установленной программе"),
            (sbom_problems(good, "0.4.2", names) != [], "чужая версия выпуска отвергнута"),
            (sbom_problems(dict(good, components=without_domain), version, names) != [],
             "пропавшая собственная сборка отвергнута"),
            (sbom_problems(dict(good, components=good["components"] + [good["components"][0]]),
                           version, names) != [], "повтор bom-ref отвергнут"),
            (sbom_problems(dict(good, specVersion="1.4"), version, names) != [],
             "спецификация старше 1.5 отвергнута"),
            (sbom_problems(dict(good, components=[c for c in good["components"]
                                                  if not str(c.get("purl") or "").startswith("pkg:nuget/")]),
                           version, names) != [], "SBOM без пакетов NuGet отвергнут"),
            (sbom_problems(dict(good, components=[dict(interop, hashes=[{"alg": "SHA-256",
                                                                         "content": "0" * 64}])
                                                   if c is interop else c
                                                   for c in good["components"]]), version, names) != [],
             "interop с файлами отвергнут"),
            (sbom_problems(dict(good, dependencies=[{"ref": "kompasmcp:release",
                                                     "dependsOn": ["kompasmcp:gone"]}]), version, names) != [],
             "зависимость на неизвестный bom-ref отвергнута"),
        ]


def self_test():
    """The pure checks on fixed inputs: each refusal fires, and the clean case passes."""
    props = "<Project><PropertyGroup><Version>0.4.1</Version></PropertyGroup></Project>"
    sha = "a" * 40
    good = {"acceptance": {"verdict": "PASS", "fully_ready": True},
            "package": {"host_dll_sha256": "h"},
            "source": {"measured": True, "commit": sha, "tree_dirty": False}}
    dirty = dict(good, source=dict(good["source"], tree_dirty=True))
    failed_passport = dict(good, acceptance={"verdict": "FAIL", "fully_ready": False})
    cases = [
        (product_version(props) == "0.4.1", "версия читается из props"),
        (tag_problem("v0.4.1", "0.4.1") is None, "верный тег принят"),
        (tag_problem("v24-core-assemblies-v1", "0.4.1") is not None, "тег-описание отвергнут"),
        (tag_problem("v0.4", "0.4.1") is not None, "неполный номер отвергнут"),
        (tag_problem("v0.4.2", "0.4.1") is not None, "тег, отличный от версии, отвергнут"),
        (tag_problem("v0.4.1", None) is not None, "нет <Version> - отказ"),
        (stamps_in(f"x0.4.1+{sha}x".encode("utf-16-le")) == {("0.4.1", sha)}, "штамп UTF-16 читается"),
        (stamps_in(f"x0.4.1+{sha}x".encode("utf-8")) == {("0.4.1", sha)}, "штамп UTF-8 читается"),
        (stamp_problem("a.dll", {("0.4.1", sha)}, "0.4.1") is None, "верный штамп принят"),
        (stamp_problem("a.dll", {("1.0.0", sha)}, "0.4.1") is not None, "чужая версия отвергнута"),
        (stamp_problem("a.dll", set(), "0.4.1") is not None, "нет штампа - отказ"),
        (build_commit_problem({sha}) is None, "один коммит у всех сборок принят"),
        (build_commit_problem({sha, "b" * 40}) is not None, "разные коммиты у сборок отвергнуты"),
        (passport_problems(good, "h") == [], "годный паспорт принят"),
        (passport_problems(good, "other") != [], "паспорт чужой поставки отвергнут"),
        (passport_problems(dirty, "h") != [], "паспорт из грязного дерева отвергнут"),
        (passport_problems(failed_passport, "h") != [], "паспорт без PASS отвергнут"),
        (title_problems("KompasMCP 0.4.1 - уклоны", "0.4.1") == [], "заголовок с дефисом принят"),
        (title_problems("KompasMCP 0.4.1 \u2014 уклоны", "0.4.1") != [], "заголовок с длинным тире отвергнут"),
        (title_problems("KompasMCP 0.4.1 \u2013 уклоны", "0.4.1") != [], "заголовок со средним тире отвергнут"),
        (title_problems("KompasMCP 0.4.0 - уклоны", "0.4.1") != [], "заголовок с чужой версией отвергнут"),
        (title_problems("KompasMCP 0.4.1 - ", "0.4.1") != [], "заголовок без темы отвергнут"),
        (notes_problems("n.md", "# KompasMCP 0.4.1 - уклоны\n\nтекст - дефис\n",
                        "KompasMCP 0.4.1 - уклоны") == [], "заметки с дефисом приняты"),
        (notes_problems("n.md", "# KompasMCP 0.4.1 - уклоны\n\nтекст \u2014 тире\n",
                        "KompasMCP 0.4.1 - уклоны") != [], "заметки с длинным тире отвергнуты"),
        (notes_problems("n.md", "# KompasMCP 0.4.1 - другое\n", "KompasMCP 0.4.1 - уклоны") != [],
         "заметки под другим заголовком отвергнуты"),
        (notes_problems("n.md", None, "KompasMCP 0.4.1 - уклоны") != [], "нет заметок - отказ"),
# The delivery publishes 14 tools for 105 operations: the two numbers must be told apart.
        (manifest_counts({"package": {"tools_count": 14}}, ["op%d" % i for i in range(105)])
         == {"tools_count": 14, "operations_count": 105}, "числа манифеста из своих источников"),
        (manifest_counts({"package": {}}, ["op"])["tools_count"] is None, "нет числа инструментов - отказ"),
        (manifest_counts({"package": {"tools_count": "14"}}, ["op"])["tools_count"] is None,
         "число инструментов строкой отвергнуто"),
        self_test_profile_catalog(),
        *self_test_delivery(),
        *self_test_not_included(),
        *self_test_bundle(),
        *self_test_sbom(),
    ]
    failed = [title for ok, title in cases if not ok]
    for ok, title in cases:
        print(("PASS " if ok else "FAIL ") + title)
    return 1 if failed else 0


# INVARIANT: vendor binaries never ship; the interop comes from the user's KOMPAS installation.
FORBIDDEN = re.compile(r"(^|/)(Interop\.Kompas|Kompas6|KAPITypes|.*\.local\.json$)", re.IGNORECASE)

# INVARIANT: the acceptance run's apparatus is never shipped. The run needs EVProbe.* beside the
# Host, so the packager skips and names those files instead of refusing the whole delivery directory.
# History: docs/decisions/releases.md#delivery-apparatus
APPARATUS = re.compile(r"(^|/)EVProbe\.[^/]*$", re.IGNORECASE)

EXTRA_FILES = {
    "LICENSE.txt": "LICENSE",
    "LICENSE-MIT.txt": "LICENSE-MIT",
    "LICENSE-APACHE.txt": "LICENSE-APACHE",
    "THIRD-PARTY-NOTICES.txt": "docs/distribution/THIRD-PARTY-NOTICES.txt",
    "INSTALL.md": "docs/distribution/INSTALL.md",
    "Install-KompasMcp.ps1": "scripts/Install-KompasMcp.ps1",
}


def delivery_files(delivery):
    """Files of the delivery that ship, and the apparatus files skipped by name.

    INVARIANT: the archive and the bundle share this one filtered list, so a skipped file cannot reach
    either asset. The skipped names are returned to the caller and named in its output.
    """
    files, skipped = [], []
    for base, _, names in os.walk(delivery):
        for name in names:
            full = os.path.join(base, name)
            rel = os.path.relpath(full, delivery).replace(os.sep, "/")
            if FORBIDDEN.search(rel):
                sys.exit(f"в поставке запрещённый файл: {rel}")
            if APPARATUS.search(rel):
                skipped.append(rel)
                continue
            files.append((rel, full))
    return files, sorted(skipped)


def write_delivery_zip(path, files):
    """Write the delivery archive; fixed timestamps make the same inputs give the same ZIP."""
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for rel, full in files:
            info = zipfile.ZipInfo(rel, date_time=(2026, 10, 6, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            with open(full, "rb") as handle:
                archive.writestr(info, handle.read())


def self_test_delivery():
    """The apparatus arm: EVProbe.* beside the Host is skipped, the server files still ship.

    The run needs the probe next to the Host, so the delivery directory is accepted, the skipped
    files are named, and the archive and the bundle carry only the filtered list.
    """
    server = {"KompasMcp.Host.exe": b"exe", "KompasMcp.Domain.dll": b"dll",
              "config/kompas-mcp.example.json": b"{}"}
    probes = {"EVProbe.exe": b"probe", "EVProbe.dll": b"probe", "EVProbe.pdb": b"probe",
              "EVProbe.deps.json": b"{}", "EVProbe.runtimeconfig.json": b"{}"}
    with tempfile.TemporaryDirectory(prefix="delivery-selftest-") as root:
        delivery = os.path.join(root, "delivery")
        for rel, data in dict(server, **probes).items():
            full = os.path.join(delivery, *rel.split("/"))
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, "wb") as handle:
                handle.write(data)
        files, skipped = delivery_files(delivery)
        zip_path = os.path.join(root, "delivery.zip")
        write_delivery_zip(zip_path, files)
        with zipfile.ZipFile(zip_path) as archive:
            names = set(archive.namelist())
            own = {name: hashlib.sha256(archive.read(name)).hexdigest()
                   for name in ("KompasMcp.Host.exe", "KompasMcp.Domain.dll")}
        payload = {}
        for rel, full in files:
            with open(full, "rb") as handle:
                payload[rel] = handle.read()
        bundle = write_bundle(os.path.join(root, "delivery.mcpb"), payload, '{"version": "0.4.1"}')
        with zipfile.ZipFile(bundle) as archive:
            bundled = set(archive.namelist())
        expected = {rel: hashlib.sha256(data).hexdigest() for rel, data in server.items()}
        own_expected = {name: expected[name] for name in own}
        return [
            (skipped == sorted(probes), f"файлы прибора пропущены и названы: {len(skipped)}"),
            (names == set(server), f"в ZIP ровно файлы сервера: {len(names)}"),
            (own == own_expected, "sha256 собственных сборок взят из архива"),
            (not any("EVProbe" in name for name in bundled) and "manifest.json" in bundled,
             "в .mcpb нет файлов пробы событий"),
            (mcpb_payload_problems(bundle, expected) == [],
             "server/ .mcpb равен отфильтрованной поставке"),
        ]


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


# INVARIANT (SBOM): the bill of materials describes what the release SHIPS, and every fact in it is
# read from a file that exists - the delivery, its runtimeconfig and the restore graph. A component
# with no file (the vendor interop) is named as such instead of guessed.
# DOC: CycloneDX JSON reference, https://cyclonedx.org/docs/1.6/json/ - `bomFormat`, `specVersion` and
# `version` are required at the top, and a component needs `type` and `name`.
# History: docs/decisions/releases.md#sbom
SBOM_SPEC = "1.6"
SBOM_NAME = "KompasMCP-{tag}-sbom.cdx.json"
SBOM_TOOL = "package-release.py"
COMPONENT_TYPES = {"application", "container", "device", "file", "framework", "library",
                   "operating-system", "platform"}

# The restore graph of every product project: the union is the delivery's NuGet set. `libraries` of
# project.assets.json is written by restore itself, so the SBOM cannot name a package the build does
# not resolve.
PRODUCT_PROJECTS = ["src/KompasMcp.Host", "src/KompasMcp.Worker", "src/KompasMcp.Api5Adapter",
                    "src/KompasMcp.Domain", "src/KompasMcp.Contracts"]

# The vendor interop is referenced at build time and never redistributed, so it is a component
# WITHOUT files: the copy that runs comes from the installed KOMPAS-3D.
INTEROP_COMPONENT = {
    "type": "library",
    "bom-ref": "kompasmcp:kompas-interop",
    "name": "KOMPAS-3D interop assemblies",
    "version": "from-installed-kompas",
    "description": "Interop.Kompas6API5, Interop.Kompas6Constants, Interop.Kompas6Constants3D and "
                   "Interop.KompasAPI7 are referenced at build time only; the release carries no "
                   "ASCON binary and the installed KOMPAS-3D supplies them at run time.",
    "properties": [{"name": "kompasmcp:provided_by", "value": "installed KOMPAS-3D v24 or v25"}],
}


def assets_paths(root):
    """`project.assets.json` of every product project, or a named refusal."""
    found = [os.path.join(root, *project.split("/"), "obj", "project.assets.json")
             for project in PRODUCT_PROJECTS]
    missing = [path for path in found if not os.path.isfile(path)]
    if missing:
        sys.exit("ОТКАЗ: SBOM не собран.\n  - нет графа restore: " + "\n  - ".join(missing)
                 + "\n  Выполните `dotnet restore KompasMcp.sln` и повторите.")
    return found


def nuget_components(paths):
    """One component per NuGet package of the union restore graph, with the SHA-512 of its package."""
    packages = {}
    for path in paths:
        with open(path, encoding="utf-8-sig") as handle:
            libraries = (json.load(handle).get("libraries") or {})
        for key, entry in libraries.items():
            if entry.get("type") != "package" or "/" not in key:
                continue
            name, version = key.rsplit("/", 1)
            packages[(name.lower(), version)] = (name, version, entry.get("sha512"))
    components = []
    for (_, _), (name, version, sha512) in sorted(packages.items()):
        component = {
            "type": "library",
            "bom-ref": f"pkg:nuget/{name}@{version}",
            "name": name,
            "version": version,
            "purl": f"pkg:nuget/{name}@{version}",
        }
        # assets.json carries the NuGet content hash as base64 SHA-512; CycloneDX wants hex.
        if sha512:
            try:
                component["hashes"] = [{"alg": "SHA-512",
                                        "content": base64.b64decode(sha512).hex()}]
            except (ValueError, TypeError):
                component["properties"] = [{"name": "kompasmcp:hash_note",
                                            "value": "sha512 из restore не разобран"}]
        components.append(component)
    return components


def framework_version(delivery):
    """The .NET runtime the delivery asks for, from its own runtimeconfig; None when unreadable."""
    for name in ("KompasMcp.Host.runtimeconfig.json", "KompasMcp.Worker.runtimeconfig.json"):
        path = os.path.join(delivery, name)
        if not os.path.isfile(path):
            continue
        with open(path, encoding="utf-8-sig") as handle:
            options = (json.load(handle) or {}).get("runtimeOptions") or {}
        for entry in options.get("frameworks") or []:
            if entry.get("name") and entry.get("version"):
                return entry["name"], entry["version"]
        framework = options.get("framework") or {}
        if framework.get("name") and framework.get("version"):
            return framework["name"], framework["version"]
    return None


def sbom_document(version, own_files, restore_assets, framework):
    """The CycloneDX document of one release: own files, NuGet set, .NET runtime and the interop."""
    components = []
    for name, path in own_files:
        components.append({
            "type": "application" if name.endswith(".exe") else "library",
            "bom-ref": f"kompasmcp:{name}",
            "name": name,
            "version": version,
            "hashes": [{"alg": "SHA-256", "content": sha256(path)}],
        })
    components += nuget_components(restore_assets)
    if framework:
        components.append({"type": "framework", "bom-ref": f"framework:{framework[0]}@{framework[1]}",
                           "name": framework[0], "version": framework[1]})
    components.append(dict(INTEROP_COMPONENT))
    references = [component["bom-ref"] for component in components]
    # A serial number that follows the content: two runs over the same delivery name the same BOM.
    serial = uuid.uuid5(uuid.NAMESPACE_URL, "kompasmcp-sbom:" + "|".join(references))
    return {
        "bomFormat": "CycloneDX",
        "specVersion": SBOM_SPEC,
        "serialNumber": "urn:uuid:" + str(serial),
        "version": 1,
        "metadata": {
            "timestamp": datetime.datetime.now(datetime.timezone.utc)
                                    .strftime("%Y-%m-%dT%H:%M:%SZ"),
            "tools": {"components": [{"type": "application", "name": SBOM_TOOL, "version": version}]},
            "component": {"type": "application", "bom-ref": "kompasmcp:release",
                          "name": "KompasMCP", "version": version},
        },
        "components": components,
        "dependencies": [{"ref": "kompasmcp:release", "dependsOn": references}]
                 + [{"ref": reference} for reference in references],
    }


def sbom_problems(sbom, version, own_names):
    """Why `sbom` cannot describe this release; empty when it can."""
    problems = []
    if sbom.get("bomFormat") != "CycloneDX":
        problems.append(f"SBOM: bomFormat «{sbom.get('bomFormat')}», а нужен CycloneDX")
    if sbom.get("specVersion") not in ("1.5", "1.6"):
        problems.append(f"SBOM: specVersion «{sbom.get('specVersion')}», а нужны 1.5 или новее")
    released = ((sbom.get("metadata") or {}).get("component") or {})
    if released.get("version") != version:
        problems.append(f"SBOM: версия корневого компонента «{released.get('version')}», "
                        f"а у выпуска «{version}»")
    components = sbom.get("components") or []
    references = [component.get("bom-ref") for component in components]
    duplicates = sorted({ref for ref in references if references.count(ref) > 1})
    if duplicates:
        problems.append("SBOM: повторяются bom-ref: " + ", ".join(str(ref) for ref in duplicates))
    for component in components:
        missing = [field for field in ("type", "name", "bom-ref") if not component.get(field)]
        if missing:
            problems.append("SBOM: компонент без " + ", ".join(missing)
                            + f": {component.get('name') or component.get('bom-ref')}")
        elif component["type"] not in COMPONENT_TYPES:
            problems.append(f"SBOM: тип компонента «{component['type']}» не из CycloneDX")
    by_name = {component.get("name"): component for component in components}
    for name in own_names:
        component = by_name.get(name)
        if component is None:
            problems.append(f"SBOM: нет собственной сборки {name}")
        elif component.get("version") != version:
            problems.append(f"SBOM: {name} с версией «{component.get('version')}», а у выпуска «{version}»")
    packages = [component for component in components
                if str(component.get("purl") or "").startswith("pkg:nuget/")]
    if not packages:
        problems.append("SBOM: нет ни одного пакета NuGet - граф restore не прочитан")
    if INTEROP_COMPONENT["bom-ref"] not in references:
        problems.append("SBOM: нет компонента interop КОМПАС (файлов у него быть не должно)")
    else:
        interop = next(component for component in components
                       if component.get("bom-ref") == INTEROP_COMPONENT["bom-ref"])
        if interop.get("hashes"):
            problems.append("SBOM: у interop КОМПАС есть файлы - он берётся из установленного КОМПАС")
        if not interop.get("properties"):
            problems.append("SBOM: interop КОМПАС не помечен, что он берётся из установленной программы")
    dependency = {entry.get("ref"): set(entry.get("dependsOn") or [])
                  for entry in sbom.get("dependencies") or []}
    unknown = sorted({ref for refs in dependency.values() for ref in refs} - set(references))
    if unknown:
        problems.append("SBOM: зависимости называют неизвестные bom-ref: " + ", ".join(unknown))
    if not dependency.get("kompasmcp:release"):
        problems.append("SBOM: у корневого компонента нет списка зависимостей")
    return problems


# INVARIANT (bundle): the `.mcpb` and the catalog entry are rendered from these tracked templates;
# version, release address and hash are MEASURED here, so no published text repeats a number by hand.
# LIMIT: `mcpb pack` stamps the current time into every entry, so the same inputs give another file
# hash on the next run; only the hash of THIS bundle is published.
# History: docs/decisions/releases.md#mcp-registry
MCPB_MANIFEST_REL = "packaging/mcpb/manifest.json"
CATALOG_SERVER_REL = "packaging/registry/server.json"
MCPB_NAME = "kompas-mcp-{version}-win-x64.mcpb"
RELEASE_ASSET_URL = "https://github.com/SergeySklyarov/Kompas3D-MCP/releases/download/{tag}/{name}"
CATALOG_QUERY = "https://registry.modelcontextprotocol.io/v0/servers?search=kompas3d-mcp"
DESCRIPTION_LIMIT = 100
PLACEHOLDER_RE = re.compile(r"@[A-Z][A-Z0-9_]*@")


def read_template(rel):
    """The tracked template as text; a missing template is a named refusal, not a traceback."""
    path = os.path.join(ROOT, rel)
    if not os.path.isfile(path):
        sys.exit(f"ОТКАЗ: выпуск не собран.\n  - нет шаблона {rel}")
    with open(path, encoding="utf-8-sig") as handle:
        return handle.read()


def render(template, values):
    """The template with every `@NAME@` replaced from `values`."""
    for name, value in values.items():
        template = template.replace(f"@{name}@", value)
    return template


def template_problems(label, text):
    """Why the rendered text still names a placeholder: the tool does not know that name."""
    return [f"{label}: не подставлено {name} - шаблон собран не прибором"
            for name in sorted(set(PLACEHOLDER_RE.findall(text)))]


def bundle_version_problem(label, data, version):
    """Why the rendered JSON asset names another version; None when it names `<Version>`."""
    if data.get("version") == version:
        return None
    return f"{label}: версия «{data.get('version')}», а у выпуска «{version}»"


def mcpb_validation_problem(returncode, output):
    """Why `mcpb validate` refuses the manifest; None when it passed."""
    if returncode == 0:
        return None
    return f"{MCPB_MANIFEST_REL}: mcpb validate отверг манифест: {' '.join(output.split())[:400]}"


def mcpb_payload_problems(mcpb_path, expected):
    """Why the `server/` part of the bundle is not the delivery byte for byte; empty when it is.

    `expected` maps a posix path to the SHA-256 of the file as it goes into the ZIP. The bundle is
    that same set under `server/`, so a file present on one side only, or with other bytes, means the
    two assets a client chooses between describe different deliveries.
    """
    with zipfile.ZipFile(mcpb_path) as bundle:
        got = {name[len("server/"):]: hashlib.sha256(bundle.read(name)).hexdigest()
               for name in bundle.namelist() if name.startswith("server/") and not name.endswith("/")}
    label = os.path.basename(mcpb_path)
    problems = [f"{label}: в server/ нет файла поставки {rel}" for rel in sorted(set(expected) - set(got))]
    problems += [f"{label}: в server/ лишний файл {rel}" for rel in sorted(set(got) - set(expected))]
    problems += [f"{label}: байты server/{rel} не равны байтам поставки"
                 for rel in sorted(set(got) & set(expected)) if got[rel] != expected[rel]]
    return problems


def server_problems(server, version, mcpb_path, expected_url):
    """Why `server.json` cannot describe this `.mcpb` in the catalog; empty when it can."""
    packages = server.get("packages") or []
    if len(packages) != 1:
        return [f"{CATALOG_SERVER_REL}: ожидается ровно один пакет, а их {len(packages)}"]
    package = packages[0]
    problems = []
    if package.get("version") != version:
        problems.append(f"{CATALOG_SERVER_REL}: packages[0].version «{package.get('version')}», "
                        f"а у выпуска «{version}»")
    if package.get("identifier") != expected_url:
        problems.append(f"{CATALOG_SERVER_REL}: identifier «{package.get('identifier')}» не адрес "
                        f"файла в релизе «{expected_url}»")
    measured = sha256(mcpb_path)
    if package.get("fileSha256") != measured:
        problems.append(f"{CATALOG_SERVER_REL}: fileSha256 «{package.get('fileSha256')}» не равен "
                        f"хешу файла «{measured}»")
    description = server.get("description") or ""
    if len(description) > DESCRIPTION_LIMIT:
        problems.append(f"{CATALOG_SERVER_REL}: description длиной {len(description)} символов, "
                        f"предел каталога {DESCRIPTION_LIMIT}")
    return problems


def pack_mcpb(files, manifest_text, name, workdir):
    """Stage the delivery under `server/`, validate the manifest and pack the bundle.

    Returns `(path, problems)`; the path is None when nothing was packed. `npx @anthropic-ai/mcpb`
    is the documented route (docs/decisions/releases.md#mcp-registry), so a missing `npx` stops the
    release instead of falling back to a ZIP written here without validation.
    """
    npx = shutil.which("npx")
    if not npx:
        return None, ["npx не найден в PATH: без `npx @anthropic-ai/mcpb` .mcpb не собрать"]
    stage = os.path.join(workdir, "mcpb")
    os.makedirs(stage, exist_ok=True)
    for rel, full in files:
        target = os.path.join(stage, "server", *rel.split("/"))
        os.makedirs(os.path.dirname(target), exist_ok=True)
        shutil.copyfile(full, target)
    manifest_path = os.path.join(stage, "manifest.json")
    with open(manifest_path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(manifest_text)
    done = subprocess.run([npx, "--yes", "@anthropic-ai/mcpb", "validate", manifest_path],
                          capture_output=True, text=True, encoding="utf-8", errors="replace",
                          timeout=600)
    problem = mcpb_validation_problem(done.returncode, (done.stdout or "") + (done.stderr or ""))
    if problem:
        return None, [problem]
    bundle = os.path.join(workdir, name)
    done = subprocess.run([npx, "--yes", "@anthropic-ai/mcpb", "pack", stage, bundle],
                          capture_output=True, text=True, encoding="utf-8", errors="replace",
                          timeout=600)
    if done.returncode != 0 or not os.path.isfile(bundle):
        return None, [f"{MCPB_MANIFEST_REL}: mcpb pack не собрал {name}: "
                      f"{' '.join(((done.stdout or '') + (done.stderr or '')).split())[:400]}"]
    return bundle, []


def main():
    if "--self-test" in sys.argv[1:]:
        sys.exit(self_test())

    ap = argparse.ArgumentParser()
    ap.add_argument("--delivery", required=True)
    ap.add_argument("--tag", required=True)
    ap.add_argument("--passport", required=True)
    ap.add_argument("--title", required=True)
    ap.add_argument("--out")
    a = ap.parse_args()

    delivery = os.path.abspath(a.delivery)

    # Release identity is checked BEFORE anything is written: a refused release leaves no assets.
    with open(os.path.join(ROOT, "Directory.Build.props"), encoding="utf-8-sig") as f:
        version = product_version(f.read())
    problems = [p for p in [tag_problem(a.tag, version)] if p]
    problems += title_problems(a.title, version)
    notes_rel = f"docs/distribution/{a.tag}.md"
    notes_path = os.path.join(ROOT, notes_rel)
    notes_text = None
    if os.path.isfile(notes_path):
        with open(notes_path, encoding="utf-8-sig") as f:
            notes_text = f.read()
    problems += notes_problems(notes_rel, notes_text, a.title)
    for rel, src in list(EXTRA_FILES.items()) + [("config/kompas-mcp.example.json", None)]:
        path = os.path.join(ROOT, src) if src else os.path.join(delivery, rel)
        if os.path.isfile(path):
            with open(path, encoding="utf-8-sig") as f:
                problems += dash_problems(rel, f.read())
    commits = set()
    for name in OWN_ASSEMBLIES:
        with open(os.path.join(delivery, name), "rb") as f:
            stamps = stamps_in(f.read())
        commits |= {commit for _, commit in stamps}
        p = stamp_problem(name, stamps, version) if version is not None else None
        if p:
            problems.append(p)
    p = build_commit_problem(commits)
    if p:
        problems.append(p)
    build_commit = next(iter(commits)) if len(commits) == 1 else None

    with open(a.passport, encoding="utf-8-sig") as f:
        passport = json.load(f)
    problems += passport_problems(passport, sha256(os.path.join(delivery, "KompasMcp.Host.dll")))
    passport_commit = (passport.get("source") or {}).get("commit")
    if build_commit and passport_commit:
        p = sources_problem(build_commit, passport_commit)
        if p:
            problems.append(p)
    if problems:
        sys.exit("ОТКАЗ: выпуск не собран.\n  - " + "\n  - ".join(problems))

    # The scope is MEASURED here, before a single asset is written: a profile without wording stops
    # the release instead of producing a manifest that silently misses it.
    profiles = measured_profiles(ROOT)
    scope_text = (" + ".join(entry["scope_label"] for entry in profiles)
                  + " (" + ", ".join(entry["id"] for entry in profiles) + " закрыты полностью)")
    manifest_profiles = [{"id": entry["id"], "title": entry["title"],
                          "modes": entry["modes"], "deps": entry["deps"]} for entry in profiles]

    out = os.path.abspath(a.out or os.path.join(ROOT, "artifacts", "release", a.tag))
    zip_name = f"KompasMCP-{a.tag}-win-x64.zip"
    zip_path = os.path.join(out, zip_name)

    files, skipped = delivery_files(delivery)
    for rel in EXTRA_FILES:
        if any(r == rel for r, _ in files):
            sys.exit(f"добавляемый файл уже есть в поставке: {rel}")
    files += [(rel, os.path.join(ROOT, src)) for rel, src in EXTRA_FILES.items()]
    files.sort()

    schemas = sorted(r[len("schemas/"):-len(".json")] for r, _ in files
                     if r.startswith("schemas/kompas_") and r.endswith(".json"))
    counts = manifest_counts(passport, schemas)
    if counts["tools_count"] is None:
        sys.exit("ОТКАЗ: выпуск не собран.\n  - в паспорте нет package.tools_count: число "
                 "опубликованных инструментов (tools/list) взять неоткуда")
    if not os.path.isfile(os.path.join(delivery, "config", "kompas-mcp.example.json")):
        sys.exit("в поставке нет шаблона config/kompas-mcp.example.json")

    # INVARIANT: the manifest cannot declare «not included» something the delivery carries. The
    # schema set above is the very one the manifest `tools` is built from, so the two cannot drift.
    entries = not_included_entries(ROOT)
    problems = not_included_problems(entries, schemas)
    if problems:
        sys.exit("ОТКАЗ: выпуск не собран.\n  - " + "\n  - ".join(problems))

    # INVARIANT: the bundle and the catalog entry are built and checked BEFORE any asset is written,
    # so a refused release leaves nothing in `out`. The bundle itself lives in a temp directory.
    workdir = tempfile.mkdtemp(prefix="release-mcpb-")
    mcpb_name = MCPB_NAME.format(version=version)
    mcpb_url = RELEASE_ASSET_URL.format(tag=a.tag, name=mcpb_name)
    manifest_text = render(read_template(MCPB_MANIFEST_REL), {"VERSION": version})
    problems = template_problems(MCPB_MANIFEST_REL, manifest_text)
    problems += dash_problems(MCPB_MANIFEST_REL, manifest_text)
    bundle, bundle_problems = pack_mcpb(files, manifest_text, mcpb_name, workdir)
    problems += bundle_problems
    server_text = ""
    mcpb_sha = None
    if bundle:
        mcpb_sha = sha256(bundle)
        problems += mcpb_payload_problems(bundle, {rel: sha256(full) for rel, full in files})
        server_text = render(read_template(CATALOG_SERVER_REL),
                             {"VERSION": version, "MCPB_URL": mcpb_url, "MCPB_SHA256": mcpb_sha})
        problems += template_problems(CATALOG_SERVER_REL, server_text)
        problems += dash_problems(CATALOG_SERVER_REL, server_text)
        for label, text in ((MCPB_MANIFEST_REL, manifest_text), (CATALOG_SERVER_REL, server_text)):
            try:
                data = json.loads(text)
            except json.JSONDecodeError as error:
                problems.append(f"{label}: не разбирается как JSON после подстановки: {error}")
                continue
            problem = bundle_version_problem(label, data, version)
            if problem:
                problems.append(problem)
            if label == CATALOG_SERVER_REL:
                problems += server_problems(data, version, bundle, mcpb_url)
    if problems:
        shutil.rmtree(workdir, ignore_errors=True)
        sys.exit("ОТКАЗ: выпуск не собран.\n  - " + "\n  - ".join(problems))

    os.makedirs(out, exist_ok=True)

    # INVARIANT: the SBOM is built and checked BEFORE any asset is written, like the manifest: a
    # refused release leaves nothing in `out`. Its hash goes into the manifest, so the file is written
    # from the same bytes that hash names.
    sbom_name = SBOM_NAME.format(tag=a.tag)
    sbom = sbom_document(version, [(name, os.path.join(delivery, name)) for name in OWN_ASSEMBLIES],
                         assets_paths(ROOT), framework_version(delivery))
    sbom_text = json.dumps(sbom, ensure_ascii=False, indent=2) + "\n"
    problems = sbom_problems(sbom, version, OWN_ASSEMBLIES)
    problems += dash_problems(sbom_name, sbom_text)
    if problems:
        sys.exit("ОТКАЗ: выпуск не собран.\n  - " + "\n  - ".join(problems))
    sbom_sha = hashlib.sha256(sbom_text.encode("utf-8")).hexdigest()

    write_delivery_zip(zip_path, files)
    # INVARIANT: the archive holds exactly the listed files and the manifest hashes them from its
    # entries, so the composition the client receives is what the manifest describes.
    with zipfile.ZipFile(zip_path) as packed:
        packed_names = sorted(entry.filename for entry in packed.infolist())
        if packed_names != sorted(rel for rel, _ in files) or not set(OWN_ASSEMBLIES) <= set(packed_names):
            os.remove(zip_path)
            sys.exit("ОТКАЗ: выпуск не собран.\n  - состав ZIP не равен перечню файлов поставки")
        own_assemblies = {name: hashlib.sha256(packed.read(name)).hexdigest()
                          for name in OWN_ASSEMBLIES}

    manifest = {
        "name": "KompasMCP",
        "tag": a.tag,
        "version": version,
        "platform": "win-x64",
        "zip": zip_name,
        "mcpb": mcpb_name,
        "mcpb_sha256": mcpb_sha,
        "installer": "Install-KompasMcp.ps1",
        "scope": scope_text,
        "profiles": manifest_profiles,
        "not_included": not_included_lines(entries, len(profiles)),
        "tools_count": counts["tools_count"],
        "operations_count": counts["operations_count"],
        "tools": schemas,
        "server_info": {"name": "kompas-mcp", "version": version, "protocol": "2025-06-18"},
        "requirements": [
            "Windows x64",
            "КОМПАС-3D v24 или v25 x64, установленный, лицензированный и зарегистрированный для COM у текущего пользователя",
            ".NET 10 Runtime x64 (Microsoft.NETCore.App 10.x); подходит и .NET 10 Desktop Runtime x64. .NET SDK не нужен",
        ],
        "build_source_commit": build_commit,
        "file_count": len(files),
        "own_assemblies": own_assemblies,
        "sbom": {"file": sbom_name, "sha256": sbom_sha, "spec_version": SBOM_SPEC,
                 "components": len(sbom["components"])},
        "integrity_note": "SHA256SUMS.txt проверяет целостность скачанного файла, а не личность издателя: "
                          "цифровой подписи у выпуска нет.",
    }
    manifest["title"] = a.title
    # INVARIANT: a refused release leaves no assets, so the ZIP written above goes too.
    problems = dash_problems("release-manifest.json", json.dumps(manifest, ensure_ascii=False, indent=2))
    if problems:
        os.remove(zip_path)
        sys.exit("ОТКАЗ: выпуск не собран.\n  - " + "\n  - ".join(problems))
    manifest_path = os.path.join(out, "release-manifest.json")
    with open(manifest_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
        f.write("\n")

    sbom_path = os.path.join(out, sbom_name)
    with open(sbom_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(sbom_text)

    installer = os.path.join(out, "Install-KompasMcp.ps1")
    with open(os.path.join(ROOT, EXTRA_FILES["Install-KompasMcp.ps1"]), "rb") as src, open(installer, "wb") as dst:
        dst.write(src.read())

    mcpb_path = os.path.join(out, mcpb_name)
    shutil.copyfile(bundle, mcpb_path)
    server_path = os.path.join(out, "server.json")
    with open(server_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(server_text)
    shutil.rmtree(workdir, ignore_errors=True)

    with open(os.path.join(out, "SHA256SUMS.txt"), "w", encoding="ascii", newline="\n") as f:
        for p in (zip_path, mcpb_path, manifest_path, sbom_path, installer):
            f.write(f"{sha256(p)}  {os.path.basename(p)}\n")

    assets = " ".join(f'"{os.path.join(out, n)}"' for n in
                      (zip_name, mcpb_name, "release-manifest.json", sbom_name, "SHA256SUMS.txt",
                       "Install-KompasMcp.ps1"))
    catalog_steps = [
        f'mcp-publisher validate "{server_path}"',
        "mcp-publisher login github  # код устройства вводит заказчик на github.com/login/device",
        f'mcp-publisher publish "{server_path}"',
        f"проверить запись: GET {CATALOG_QUERY} - version isLatest, identifier и fileSha256 "
        "совпадают с файлом, скачанным из релиза",
        "прежний релиз удаляется ПОСЛЕ проверки записи каталога",
    ]
    print(json.dumps({"out": out, "zip": zip_name, "zip_sha256": sha256(zip_path),
                      "mcpb": mcpb_name, "mcpb_sha256": mcpb_sha, "server_json": server_path,
                      "sbom": sbom_name, "sbom_sha256": sbom_sha,
                      "sbom_components": len(sbom["components"]),
                      "files": len(files), "skipped": skipped,
                      "tools": counts["tools_count"], "operations": counts["operations_count"],
                      "title": a.title, "notes": notes_rel,
                      "publish_command": f'gh release create {a.tag} --title "{a.title}" '
                                         f'--notes-file {notes_rel} {assets}',
                      "after_publish_check": f"python scripts/lint-dashes.py --release {a.tag}",
                      "catalog_steps": catalog_steps},
                     ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
