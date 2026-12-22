"""Audit step 2: is every COM member the adapter calls DOCUMENTED in the v24 SDK help?

  python scripts/api-audit-docs.py [--routes <routes.json>] [--out <json>] [--self-test]

"Documented" means one thing here: a page of the OFFICIAL v24 SDK help, cited by URL. A member found
in the TLB, in the interop assembly or by reflection is NOT evidence of documentation; it is recorded
as "member found in the interface" and does not make the route official.

A CONFIRMATION NEEDS THE SAME INTERFACE AND THE SAME MEMBER. HTTP 200, a matching `<title>`, or
membership in the same family confer nothing. The member lists are taken from the interface's OWN
pages (`<iface>_methods.html`, `<iface>_props.html`, `<iface>_propers.html`) rather than guessed, and
the member page is matched by its `<title>` - never by the first `<h1>`, which on every page of this
site is the header «Справочная система SDK КОМПАС-3D».

BOTH RENDERINGS OF THE SAME INTERFACE LIST ITS MEMBERS, AND THE LISTS DIFFER. The listing exists as
`<iface>_<suffix>.html` and as `ksapi_<iface>_<suffix>.html`, and the ksAPI one may name a member the
Automation one does not. MEASURED: `idismantlestep_methods.html` answers `404` while
`ksapi_idismantlestep_methods.html` names «Update - Обновить шаг» and links its page, so
`IDismantleStep.Update` read as undocumented only because one rendering was read. A member missing
from the first listing is looked up in the second; the second is fetched ONLY then, because reading
both for every interface would double the requests for a difference few interfaces have.

THE SAME MEMBER MAY BE DOCUMENTED ON AN ANCESTOR. The help prints the inheritance chain in the
«Иерархия» line of the interface's own page (`ichamfer.html` -> «IDispatch IKompasAPIObject
IModelObject IChamfer»), and an inherited member is documented THERE (`imodelobject_update.html`),
not on the interface's own page. The chain is read from that line and NEVER guessed: an interface
without the line is judged by its own pages alone. `documented_on` names the interface whose page
carries the confirmation.

THE SAME INTERFACE HAS TWO PAGES, AND THE ksAPI ONE MAY NAME MORE ANCESTORS. The help describes an
interface twice - the Automation page `<interface>.html` and the ksAPI page `ksapi_<interface>.html`
- and both print an «Иерархия» line. MEASURED: `imateconstraint3d.html` prints «IDispatch
IKompasAPIObject IMateConstraint3D» while `ksapi_imateconstraint3d.html` prints «IAPIObject
IKompasAPIObject IModelObject IMateConstraint3D», and `imateconstraints3d.html` prints an EMPTY line
while `ksapi_imateconstraints3d.html` names `IKompasCollection` and `IModelObjects`. The chain is the
UNION of the two lines of the SAME help, read from both pages; `ancestors_read_from` names the pages
it came from. `IAPIObject` is dropped with `IDispatch` - ksAPI plumbing with no page of its own.

ONE PAGE MAY DOCUMENT A GROUP OF MEMBERS. The help groups related members and names them together in
the listing (`ksmassinertiaparam_props.html`: «jx, jy, jz - Осевые моменты инерции»); every name of
such a group is documented by that one page.

THE LISTING NAMES THE MEMBER, NOT ALWAYS THE PAGE. A member page is usually named
`<interface>_<member>.html`, but not always: `idrawingobject1_props.html` links `ConstraintsState` to
`constraintsstate.html`. The interface's OWN listing naming the member is the evidence, so the name
is taken from the listing TEXT as well as from the file name.

A TITLE MAY MISSPELL THE MEMBER. Where the page's ADDRESS carries the member
(`ksfeature_isvalid.html`) while its title misspells it («IsVIalid»), the page is still the member's
own page: it is confirmed with the misspelling NAMED (`doc_typo`), never reported as "the member has
no page".

A FEW MEMBERS THE HELP SPELLS DIFFERENTLY ARE CONFIRMED BY NAME, ONE BY ONE. Where the help
describes the SAME member under another spelling (`ksBody.CalcMassInertiaProperties` on a page
titled `MassInertiaParam`; `ksPart.density` on `kspart_getdensity.html`, which prints `GetDensity`;
`ksPlacement.GetMatrix3D` on `ksplacement_getmatrix.html`, which prints `GetMatrix`), no rule can
tell "another spelling of one member" from "a different member" - and a rule that tried would
confirm routes nobody checked. These are listed in `NAMED_NAME_MISMATCH`, each with its page and a
verbatim quote proving the member is the same; the way is named `named_name_mismatch`.

Three outcomes, never two: `confirmed` (200, same interface, same member), `broken` (404 - an
instrument defect if it is cited as evidence), `not_checked` (network failure - NOT counted as good).

`--self-test` fetches one page that exists and one that does not, in the same run: a checker that
only proves the positive half cannot tell "verified" from "never looked".
"""

from __future__ import annotations

import argparse
import collections
import datetime
import json
import os
import re
import sys
import time
import urllib.error
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from api_audit_common import ROOT, default_out, load_json, save_json, stamp  # noqa: E402

HELP_ROOT = "https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/"
CACHE = os.path.join(ROOT, "scratch", "api-audit", "help-cache")
# ЗЕРКАЛО СПРАВКИ — ВТОРАЯ ОСНОВА, И ОНА НАЗЫВАЕТСЯ. `reference/kompas-sdk-v24/` лежит в
# репозитории (не публикуется) и покрывает ЧАСТЬ справки: 2977 файлов против полного перечня в
# ~25 800. Когда провод отвечает отказом, страница ищется в зеркале, и у вердикта появляется
# `basis`: `wire` (страница открыта по проводу, HTTP 200) или `mirror` (страница прочитана из
# зеркала). Смешивать их нельзя: подтверждение по зеркалу — это подтверждение по копии, и оно
# названо, а не выдано за провод.
MIRROR_DIR = os.path.join(ROOT, "reference", "kompas-sdk-v24", "sdk-docs")
TITLE = re.compile(r"<title[^>]*>(.*?)</title>", re.S | re.I)
LINK = re.compile(r"""<a\s[^>]*href\s*=\s*["']([^"'#]+)["'][^>]*>(.*?)</a>""", re.S | re.I)
# THE HIERARCHY LINE of an interface page: one <p class="p_Hier_N_..."> per name, the deepest being
# the interface itself. The meta description repeats the same names as plain text and is read only
# when the body paragraphs are absent.
HIER_P = re.compile(r'<p class="p_Hier_[^"]*">(.*?)</p>', re.S)
HIER_META = re.compile(r"Иерархия:\s*([A-Za-z_][A-Za-z0-9_]*(?:\s+[A-Za-z_][A-Za-z0-9_]*)*)")
# The description separator of a listing entry: «Name - Описание». A link WITHOUT it is not a member
# entry (the interface links to other interfaces as «Интерфейс IX», with no separator).
ENTRY = re.compile(r"\s+[-–—]\s+")

# Customer exception of: `ksCBisector` is supported on a MEASURED role assignment (the
# object is the bisector itself, the partner and the direction are named separately), and that
# measurement - not a help page - is its basis. It is named here as an EXCEPTION with a reference to
# the record, never as "documented".
EXCEPTIONS = {
    "ksCBisector": "исключение заказчика 11.10.2026: измеренная постановка ролей (AGENTS.md, "
                   "раздел о маршрутах); основание - измерение, а не страница справки",
}

# A CLOSED, BY-NAME LIST, NOT A RULE. Seven routes call a member the help documents under another
# spelling or on an ancestor's page that the interface's own «Иерархия» line does not name. A general
# rule ("another spelling", "Get<Member>", "the name from Синтаксис") would also confirm members
# nobody checked, so the seven are listed by hand - `(interface, member) -> page, quote`. Each quote is
# verbatim from the page and is what makes the member the SAME one; the page is fetched and the
# documented name must be found in it, so the table alone never confirms a route.
# INVARIANT: an entry confirms exactly its own route; any other route is left to the rules above.
NAMED_NAME_MISMATCH = {
    ("ksplacement", "getmatrix3d"): {
        "page": "ksplacement_getmatrix.html",
        "documented_on": "ksPlacement",
        "doc_name": "GetMatrix",
        "kind": "справка называет аксессор `GetMatrix`, интероп - `GetMatrix3D`; соседний член той же "
                "страницы носит суффикс в обоих (`InitByMatrix3D`)",
        "quote": "«Automation : VARIANT GetMatrix();» и «Синтаксис COM : HRESULT GetMatrix( VARIANT * "
                 "Result );», «Возвращаемое значение : - массив SafeAttray типа (VT_ARRAY | VT_R8)»: "
                 "«1. Элементы матрицы возвращаются в виде одномерного массива из 16 элементов. "
                 "2. Матрица имеет размер 4х4» - та же матрица размещения, которую читает адаптер",
    },
    ("ksbaseloftdefinition", "sketchs"): {
        "page": "ksbaseloftdefinition_sketches.html",
        "documented_on": "ksBaseLoftDefinition",
        "doc_name": "Sketches",
        "kind": "опечатка библиотеки типов: интероп и справка API7 пишут `Sketchs` "
                "(`iloft_sketchs.html`), страница названа `Sketches`",
        "quote": "«LPDISPATCH Sketches();» - тот же метод по тому же адресу",
    },
    ("ksbossloftdefinition", "sketchs"): {
        "page": "ksbossloftdefinition_sketches.html",
        "documented_on": "ksBossLoftDefinition",
        "doc_name": "Sketches",
        "kind": "то же расхождение написания, что у `ksBaseLoftDefinition.Sketchs`",
        "quote": "«LPENTITYCOLLECTION Sketches();» - тот же метод по тому же адресу",
    },
    ("ksbody", "calcmassinertiaproperties"): {
        "page": "ksbody_massinertiaparam.html",
        "documented_on": "ksBody",
        "doc_name": "CalcMassInertiaProperties",
        "kind": "имя страницы и заголовка - `MassInertiaParam`, а документирует она другой член",
        "quote": "«Automation : LPDISPATCH CalcMassInertiaProperties (long bitVector);» - раздел "
                 "«Синтаксис» называет член, который вызывает адаптер",
    },
    ("kspart", "density"): {
        "page": "kspart_getdensity.html",
        "documented_on": "ksPart",
        "doc_name": "GetDensity",
        "kind": "имя справки - аксессор `GetDensity`; интероп отдаёт то же свойство как `density`",
        "quote": "«double GetDensity()» - возвращает «плотность (г/куб.мм)»",
    },
    ("ifeaturepattern", "update"): {
        "page": "imodelobject_update.html",
        "documented_on": "IModelObject",
        "doc_name": "Update",
        "kind": "член предка; страница САМОГО интерфейса цепочку предков не называет",
        "quote": "«BOOL Update( );» - метод, который документирует `IModelObject`",
        "contradiction": "`ifeaturepattern.html` печатает «Иерархия: IDispatch IFeaturePattern», "
                         "тогда как страницы наследников ставят `IModelObject` перед "
                         "`IFeaturePattern`",
        "hierarchy_from": ["ilinearpattern.html", "icircularpattern.html", "imirrorpattern.html"],
    },
    ("ifeaturepattern", "owner"): {
        "page": "imodelobject_props.html",
        "documented_on": "IModelObject",
        "doc_name": "Owner",
        "kind": "член предка; страница САМОГО интерфейса цепочку предков не называет",
        "quote": "страница «IModelObject - свойства» перечисляет `Owner`",
        "contradiction": "то же противоречие справки, что у `IFeaturePattern.Update`: своя страница "
                         "интерфейса предка не называет, страницы наследников называют",
        "hierarchy_from": ["ilinearpattern.html", "icircularpattern.html", "imirrorpattern.html"],
    },
}


# A BROWSER-LIKE USER AGENT, AND RETRIES. MEASURED: this help server answers `445` (a non-standard
# status) to a script-like agent and to bursts, and answers the same URL `200` a moment later. A
# single GET whose non-200 answer is written down turns the server's throttling into "the member is
# undocumented" - 66 such findings were manufactured before this was caught, and the audit's whole
# documentation column would have been a measurement of the network instead of the help.
USER_AGENT = ("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) "
              "Chrome/124.0 Safari/537.36")
# Network failures (a dropped connection, a timeout): the server is there, the request did not arrive.
RETRY_DELAYS = (3.0, 8.0)
# THE PAUSE BETWEEN REQUESTS - MEASURED, not chosen. Measured against
# `https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/`: a burst of 1500 requests with NO pause (2.3
# requests/s) was served - 1467 answered 200, 33 dropped the connection and the next request
# answered 200 again - and 20 distinct pages at 0.5 s spacing answered 20/20. 1.0 s therefore sits
# below a rate the server demonstrably tolerates, and is the value the column is measured at.
POLITE_DELAY_S = 1.0
# REFUSALS THAT MEAN "SLOW DOWN", and the backoff for them. `429` is the standard status and `445` is
# this server's own; both are transient, so neither may be written down as "the member is
# undocumented". MEASURED: the `445` could NOT be reproduced - 1500 rapid requests drew
# only dropped connections, which recovered on the very next request - while the earlier ~2000-request
# burst (recorded in `docs/decisions/api-audit.md`) made the server answer `445` to every page "for
# several minutes". The first wait is therefore the shortest value that record admits (one minute),
# and each further wait doubles it; a refusal that survives the first wait is not the same event as
# one that survives the third.
REFUSAL_CODES = (429, 445)
REFUSAL_BACKOFF_S = (60.0, 120.0, 240.0)
# The breaker no longer stops the run: it counts how many routes could not be measured at all, so
# `documentation_column_complete` is derived from the ROUTES rather than from the server's mood.
CIRCUIT_BREAKER_AFTER = 5
_STATE = {"refusals": 0, "open": False, "max_consecutive_refusals": 0, "refusal_backoffs": 0}
# INVARIANT: a confirmed 404 is remembered in memory for this run only and is never written to disk.
_MISSING = set()


def fetch(url, cache=CACHE, timeout=30):
    """(status, body). Status is an int for a definitive answer, or a string naming the failure.

    INVARIANT: ONLY a 200 is cached on disk. A 404 is confirmed once after POLITE_DELAY_S and then
    remembered in memory for this run, so a repeated URL costs no request. A refusal (429/445) is
    waited out with an escalating backoff; a network failure uses RETRY_DELAYS. A persistent 404 is
    returned as the int `404`; any other code as `http:<code>`, which the caller keeps in
    `not_checked` rather than "undocumented".
    MEASURED: the help server answers an absent page 404 at once, and a single transient 404 must
    not become "not documented".
    History: docs/decisions/api-audit.md#missing-404-memory
    """
    os.makedirs(cache, exist_ok=True)
    key = re.sub(r"[^A-Za-z0-9_.-]", "_", url)
    path = os.path.join(cache, key)
    if os.path.isfile(path):
        with open(path, encoding="utf-8", errors="replace") as handle:
            return 200, handle.read()
    if url in _MISSING:
        return 404, ""
    last = None
    attempts = 1 + max(len(RETRY_DELAYS), len(REFUSAL_BACKOFF_S))
    for attempt in range(attempts):
        request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT,
                                                       "Accept-Language": "ru,en;q=0.8"})
        try:
            with urllib.request.urlopen(request, timeout=timeout) as response:
                body = response.read().decode("utf-8", "replace")
            with open(path, "w", encoding="utf-8") as handle:
                handle.write(body)
            _STATE["refusals"] = 0
            time.sleep(POLITE_DELAY_S)
            return 200, body
        except urllib.error.HTTPError as error:
            last = error.code
            if error.code in REFUSAL_CODES and attempt < len(REFUSAL_BACKOFF_S):
                _STATE["refusal_backoffs"] += 1
                time.sleep(REFUSAL_BACKOFF_S[attempt])
                continue
            if error.code == 404:
                # INVARIANT: a 404 is confirmed by one repeat after the polite pause, never sooner.
                if attempt == 0:
                    time.sleep(POLITE_DELAY_S)
                    continue
                break
        except Exception as error:  # noqa: BLE001 - the class is reported, not swallowed
            last = f"network:{type(error).__name__}"
        if attempt < attempts - 1:
            time.sleep(RETRY_DELAYS[min(attempt, len(RETRY_DELAYS) - 1)])
    if isinstance(last, int) and last != 404:
        # INVARIANT: a 404 is the help's gap, not a server refusal; only other codes count here.
        _STATE["refusals"] += 1
        _STATE["max_consecutive_refusals"] = max(_STATE["max_consecutive_refusals"],
                                                 _STATE["refusals"])
        if _STATE["refusals"] >= CIRCUIT_BREAKER_AFTER:
            _STATE["open"] = True
    if last == 404:
        _MISSING.add(url)
        time.sleep(POLITE_DELAY_S)
        return 404, ""
    if isinstance(last, int) or str(last).startswith("network:"):
        # The wire did not return the page: the mirror is the NAMED second basis, not a substitute.
        # The verdict carries `basis = mirror`, so the reader sees what confirmed the member.
        mirrored = mirror_page(url)
        if mirrored is not None:
            return "mirror", mirrored
    return (last if isinstance(last, str) else f"http:{last}"), ""


def mirror_page(url):
    """Тело страницы из зеркала справки, или None. Имя файла — последний сегмент URL."""
    if not os.path.isdir(MIRROR_DIR):
        return None
    name = url.rstrip("/").rsplit("/", 1)[-1]
    path = os.path.join(MIRROR_DIR, name)
    if not os.path.isfile(path):
        return None
    with open(path, encoding="utf-8", errors="replace") as handle:
        return handle.read()


def mirror_info():
    """Зеркало как ВТОРАЯ ОСНОВА: каталог, дата снятия и число страниц.

    Зеркало покрывает ЧАСТЬ справки, поэтому «страницы нет» по зеркалу — утверждение о копии, а не о
    справке. Число страниц и дата снятия называются здесь, чтобы читатель видел границу копии.
    """
    if not os.path.isdir(MIRROR_DIR):
        return {"directory": os.path.relpath(MIRROR_DIR, ROOT).replace("\\", "/"), "present": False,
                "pages": 0, "captured": None,
                "note": "зеркала в репозитории нет: подтверждение возможно только по проводу"}
    pages = 0
    newest = 0.0
    for root, _dirs, files in os.walk(MIRROR_DIR):
        for name in files:
            if name.lower().endswith(".html"):
                pages += 1
                try:
                    newest = max(newest, os.path.getmtime(os.path.join(root, name)))
                except OSError:
                    pass
    captured = (datetime.datetime.fromtimestamp(newest).astimezone().date().isoformat()
                if newest else None)
    return {"directory": os.path.relpath(MIRROR_DIR, ROOT).replace("\\", "/"), "present": True,
            "pages": pages, "captured": captured,
            "note": "вторая основа, названная заказчиком 13.10.2026: страница читается из копии, когда "
                    "провод отказал, и вердикт помечается `basis = mirror`. Копия НЕПОЛНА, поэтому "
                    "«страницы нет» по ней не равно «страницы нет в справке»"}


def page_title(body):
    match = TITLE.search(body or "")
    return re.sub(r"\s+", " ", match.group(1)).strip() if match else ""


def hierarchy_entries(body):
    """Interface names of the page's own «Иерархия» line, in page order.

    The line is rendered as one `<p class="p_Hier_N_...">` per name; the meta description repeats the
    same names as plain text and is read only when the body paragraphs are absent. An empty list
    means the page carries no hierarchy line - the chain is then NOT invented.
    """
    names = [re.sub(r"<[^>]+>", "", chunk).strip() for chunk in HIER_P.findall(body or "")]
    names = [name for name in names if name]
    if names:
        return names
    match = HIER_META.search(body or "")
    return match.group(1).split() if match else []


def interface_pages(interface):
    """The two pages the help gives the SAME interface: the Automation one, then the ksAPI one."""
    base = interface.lower()
    return [f"{HELP_ROOT}{base}.html", f"{HELP_ROOT}ksapi_{base}.html"]


def interface_ancestors(interface, cache):
    """(ancestors, basis, urls) from the «Иерархия» lines of BOTH pages of the interface.

    Ancestors are the names listed BEFORE the interface itself; the names AFTER it belong to other
    interfaces that share the topic page (`iapplication.html` names `IApplication` and then
    `IAttrTypeMng`, `IPropertyMng`). `IDispatch` and `IAPIObject` are dropped - COM and ksAPI
    plumbing with no page of their own. When neither page names the interface, the list is empty.
    """
    if interface in cache:
        return cache[interface]
    urls = interface_pages(interface)
    ancestors = []
    seen = set()
    basis = None
    read = []
    for url in urls:
        status, body = fetch(url)
        if status not in (200, "mirror"):
            continue
        read.append(url)
        names = hierarchy_entries(body)
        target = interface.lower()
        index = next((i for i, name in enumerate(names) if name.lower() == target), None)
        if index is None:
            continue
        basis = basis or ("wire" if status == 200 else "mirror")
        for name in names[:index]:
            if name.lower() in ("idispatch", "iapiobject") or name.lower() in seen:
                continue
            seen.add(name.lower())
            ancestors.append(name)
    result = (ancestors, basis, read or urls[:1])
    cache[interface] = result
    return result


def address_names_interface(page, interface):
    """Whether the page's OWN file name carries the interface: `<interface>_<member>.html`.

    A SECOND, independent way to establish the SAME interface, beside the interface's listing page.
    The prefix must be the interface PLUS `_`, so `ipart7_x.html` does not confirm a member of `IPart`
    and a page of another interface never confirms this one.
    """
    return os.path.basename(page or "").lower().startswith(interface.lower() + "_")


def candidate_names(member):
    """Names a help page may use for a member.

    The interop exposes a property through its accessors (`get_PartsEx`), while the help page is
    named after the PROPERTY. Both spellings are tried, because a page missed for a naming reason
    would read as an undocumented member.
    """
    names = [member.lower()]
    for prefix in ("get_", "set_"):
        if member.lower().startswith(prefix):
            names.append(member.lower()[len(prefix):])
    return names


def names_member(title, member):
    """Whether a page title names the member (a title carries the member, e.g. «Radius - Радиус»)."""
    low = (title or "").lower()
    return any(name in low for name in candidate_names(member))


def edit_distance(left, right):
    """Levenshtein distance - used ONLY to recognise a misspelling, never to guess a member."""
    if left == right:
        return 0
    previous = list(range(len(right) + 1))
    for i, left_char in enumerate(left, 1):
        current = [i]
        for j, right_char in enumerate(right, 1):
            current.append(min(previous[j] + 1, current[j - 1] + 1,
                               previous[j - 1] + (left_char != right_char)))
        previous = current
    return previous[-1]


def near_miss_token(title, member):
    """The title token that is a ONE-MISSPELLING variant of the member, or None.

    The help has titled pages after a misspelling (`IsVIalid` for `IsValid`, `jxj0` for `jx0`,
    `jxjy` for `jxy`). The page is still the member's own page - its ADDRESS carries the member - so
    it is confirmed with the misspelling NAMED. Only a token within edit distance 2 counts: a title
    about a genuinely different member is a contradiction, not a misspelling.
    """
    member = member.lower()
    head = re.split(r"\s+[-–—]\s+", title or "", maxsplit=1)[0]
    for token in re.split(r"[,\s]+", head.strip()):
        token = token.strip().lower()
        if not token or token == member:
            continue
        if abs(len(token) - len(member)) <= 2 and edit_distance(token, member) <= 2:
            return token
    return None


def member_list(interface, prefix=""):
    """(listing, statuses, group_names) from ONE rendering of the interface's OWN member-list pages.

    `prefix` selects the rendering: `""` is the Automation help, `"ksapi_"` the ksAPI one. Both are
    the SAME interface's own listings, so both are evidence; neither is a duplicate of the other.

    `listing` maps a member name to the page that documents it. The name comes from the page's slug
    (`kspart_newentity.html` -> `newentity`) AND from the link TEXT, because the help does not always
    name a member page after the interface: `idrawingobject1_props.html` links `ConstraintsState` to
    `constraintsstate.html`. The text before the description separator is a comma-separated GROUP
    («jx, jy, jz - ...»), so every name of it is registered; `group_names` records those names.
    """
    base = prefix + interface.lower()
    listing = {}
    statuses = {}
    group_names = set()
    for suffix in ("_methods", "_props", "_propers"):
        url = f"{HELP_ROOT}{base}{suffix}.html"
        status, body = fetch(url)
        statuses[prefix + suffix.lstrip("_")] = status
        if status not in (200, "mirror"):
            continue
        for href, text in LINK.findall(body):
            href = href.strip()
            if not href.lower().endswith(".html") or "://" in href:
                continue
            page = HELP_ROOT + href.lstrip("./")
            plain = re.sub(r"<[^>]+>", "", text).strip().lower()
            head = ENTRY.split(plain, maxsplit=1)[0].strip()
            names = [name.strip() for name in head.split(",") if name.strip()]
            # A page named after the interface carries its member in the file name; any page is
            # registered through the listing TEXT, which is the interface naming its own member.
            if href.lower().startswith(base + "_"):
                listing.setdefault(href.lower()[len(base) + 1:-len(".html")], page)
            if names and not any(" " in name for name in names):
                for name in names:
                    listing.setdefault(name, page)
                if len(names) > 1:
                    group_names.update(names)
    return listing, statuses, group_names


def listing_of(interface, prefix, cache):
    """`member_list` of one rendering of the interface, fetched once per run."""
    key = (interface, prefix)
    if key not in cache:
        cache[key] = member_list(interface, prefix)
    return cache[key]


def confirm_member_on(interface, member, listing_cache):
    """How `member` is documented ON `interface`, or None.

    Three independent ways: the interface's own listing names the member, the page's ADDRESS is
    `<interface>_<member>.html`, or the OTHER rendering of the same interface names it. A page whose
    title misspells the member is confirmed with the misspelling NAMED - its address still carries the
    member.
    """
    listing, _statuses, group_names = listing_of(interface, "", listing_cache)
    # THE LISTING IS SEARCHED UNDER EVERY SPELLING the interop may use (`get_PartsEx` -> `PartsEx`),
    # not only under the name the route carries: the accessor form is how the interop exposes a
    # property, and the help names the page after the property.
    listed = next((listing[name] for name in candidate_names(member) if name in listing), None)
    if listed:
        candidates = [(listed, "перечень интерфейса", group_names)]
    else:
        # The second listing of the SAME interface. Fetched only after the first one missed: reading
        # both for every interface would pay six requests where three answer, for a difference few
        # interfaces have (`IDismantleStep.Update` is named on the ksAPI page only).
        ks_listing, _ks_statuses, ks_groups = listing_of(interface, "ksapi_", listing_cache)
        ks_listed = next((ks_listing[name] for name in candidate_names(member)
                          if name in ks_listing), None)
        candidates = [(ks_listed, "перечень интерфейса", ks_groups)] if ks_listed else []
    address = f"{HELP_ROOT}{interface.lower()}_{member.lower()}.html"
    if all(page != address for page, _how, _names in candidates):
        candidates.append((address, "имя файла страницы", set()))
    for page, how, groups in candidates:
        status, body = fetch(page)
        if status not in (200, "mirror"):
            continue
        title = page_title(body)
        basis = "wire" if status == 200 else "mirror"
        if names_member(title, member):
            if how == "перечень интерфейса" and any(name in groups
                                                   for name in candidate_names(member)):
                how = "групповая страница"
            return {"page": page, "basis": basis, "how": how, "title": title, "doc_typo": None}
        if page == address:
            typo = near_miss_token(title, member)
            if typo:
                return {"page": page, "basis": basis, "how": how, "title": title, "doc_typo": typo}
    return None


def named_name_mismatch(interface, member, cache):
    """The by-name confirmation of a member the help spells differently, or None.

    Reads `NAMED_NAME_MISMATCH` by `(interface, member)` and then FETCHES the page: the entry alone
    proves nothing, so the page must answer (wire or mirror) and carry the documented name. The
    confirmation is named `named_name_mismatch`, so a reader sees it was reached by name, not by rule.
    """
    key = (interface.lower(), member.lower())
    if key in cache:
        return cache[key]
    record = NAMED_NAME_MISMATCH.get(key)
    result = None
    if record:
        page = HELP_ROOT + record["page"]
        status, body = fetch(page)
        plain = re.sub(r"<[^>]+>", " ", body or "").lower()
        if status in (200, "mirror") and record["doc_name"].lower() in plain:
            result = {"page": page, "title": page_title(body),
                      "basis": "wire" if status == 200 else "mirror",
                      "documented_on": record["documented_on"], "kind": record["kind"],
                      "quote": record["quote"], "doc_name": record["doc_name"],
                      "contradiction": record.get("contradiction"),
                      "hierarchy_from": record.get("hierarchy_from")}
    cache[key] = result
    return result


def check_route(route, listing_cache, hierarchy_cache, named_cache):
    """One route: confirmed on its interface or on an ancestor, else named unconfirmed."""
    interface = route["declared_on"]
    member = route["member"]
    ancestors, _basis, ancestor_pages = interface_ancestors(interface, hierarchy_cache)
    chain = [interface] + ancestors
    for position, owner in enumerate(chain):
        hit = confirm_member_on(owner, member, listing_cache)
        if hit:
            return {"route": route["route"], "member": member, "status": "Подтверждено",
                    "page": hit["page"], "title": hit["title"], "basis": hit["basis"],
                    "documented_on": owner,
                    "relation": "сам интерфейс" if position == 0 else "предок",
                    "how": hit["how"], "doc_typo": hit["doc_typo"],
                    "ancestors_checked": ancestors, "ancestors_read_from": ancestor_pages,
                    "source": [hit["page"]]}

    # The closed by-name list, AFTER the rules: a member the help spells differently is confirmed
    # only by its own named entry, and the page is fetched before the confirmation stands.
    named = named_name_mismatch(interface, member, named_cache)
    if named:
        return {"route": route["route"], "member": member, "status": "Подтверждено",
                "page": named["page"], "title": named["title"], "basis": named["basis"],
                "documented_on": named["documented_on"],
                "relation": "сам интерфейс" if named["documented_on"].lower() == interface.lower()
                            else "предок",
                "how": "named_name_mismatch", "doc_typo": None,
                "named_mismatch": {"kind": named["kind"], "quote": named["quote"],
                                   "doc_name": named["doc_name"],
                                   "contradiction": named["contradiction"],
                                   "hierarchy_from": named["hierarchy_from"]},
                "ancestors_checked": ancestors, "ancestors_read_from": ancestor_pages,
                "source": [named["page"]]}

    listing, statuses, _groups = listing_of(interface, "", listing_cache)
    if not listing and all(status != 200 for status in statuses.values()):
        # Ни одна из страниц перечня интерфейса не открылась: спрашивать его членов нечем, и
        # повторять запрос на каждого члена значило бы умножить один отказ сервера на число членов.
        reason = "; ".join(f"{suffix}={status}" for suffix, status in sorted(statuses.items()))
        return {"route": route["route"], "member": member,
                "page": f"{HELP_ROOT}{interface.lower()}_methods.html", "status": "не проверено",
                "reason": f"перечень интерфейса не прочитан: {reason}",
                "ancestors_checked": ancestors, "ancestors_read_from": ancestor_pages,
                "source": [f"{HELP_ROOT}{interface.lower()}_methods.html"]}
    page = f"{HELP_ROOT}{interface.lower()}_{member.lower()}.html"
    status, body = fetch(page)
    title = page_title(body)
    if status in (200, "mirror"):
        return {"route": route["route"], "member": member, "page": page, "status": "Противоречие",
                "reason": f"заголовок страницы не называет тот же член: {title}",
                "title": title, "ancestors_checked": ancestors,
                "ancestors_read_from": ancestor_pages, "source": [page]}
    if isinstance(status, int):
        return {"route": route["route"], "member": member, "page": page, "status": "не подтверждено",
                "reason": f"HTTP {status}", "ancestors_checked": ancestors,
                "ancestors_read_from": ancestor_pages, "source": [page]}
    return {"route": route["route"], "member": member, "page": page, "status": "не проверено",
            "reason": status, "ancestors_checked": ancestors,
            "ancestors_read_from": ancestor_pages, "source": [page]}


TABLE_CELL = re.compile(r'<span class="f_Table_Cell">([^<]+)</span>')
OBJECT_TYPE_PAGE = HELP_ROOT + "obj3dtype.html"


def documented_object_types():
    """`{o3d_name lowercased: value}` out of the documented table `obj3dtype.html`.

    A numeric id is checked against the table by the constant's OWN documented name: two numbering
    systems live side by side in API5 (a creation/factory number and a tree number), and resolving a
    constant by a number alone confuses them.
    """
    status, body = fetch(OBJECT_TYPE_PAGE)
    if status != 200:
        return None, status
    table = {}
    cells = [cell.strip() for cell in TABLE_CELL.findall(body)]
    for index, cell in enumerate(cells):
        if cell.lower().startswith("o3d_") and index + 1 < len(cells):
            value = cells[index + 1].strip()
            if value.isdigit():
                table.setdefault(cell.lower(), int(value))
    return table, 200


def check_object_types(constants):
    table, status = documented_object_types()
    if table is None:
        return {"documented_table": OBJECT_TYPE_PAGE, "status": status,
                "matched": [], "mismatched": [], "unnamed": [],
                "note": "таблица не прочитана - проверки НЕ БЫЛО, а не «всё сходится»"}
    matched, mismatched, unnamed = [], [], []
    for item in constants:
        name = (item.get("documented") or "").lower()
        if not name:
            unnamed.append(item)
            continue
        if name in table:
            record = {"constant": item["constant"], "value": item["value"],
                      "documented": item["documented"], "site": item["site"],
                      "documented_value": table[name]}
            (matched if table[name] == item["value"] else mismatched).append(record)
        else:
            mismatched.append({**item, "reason": "имя не названо таблицей obj3dtype.html"})
    return {"documented_table": OBJECT_TYPE_PAGE, "status": 200, "table_entries": len(table),
            "matched": matched, "mismatched": mismatched,
            "unnamed": [{"constant": item["constant"], "value": item["value"], "site": item["site"]}
                        for item in unnamed],
            "note": "константа без названного в её собственном doc-блоке имени o3d_* проверена быть не "
                    "может: имя не выводится из числа"}


def collect(routes_path):
    payload = load_json(routes_path)
    routes = payload["routes"]
    # СОБСТВЕННЫЕ ТИПЫ АДАПТЕРА — не интерфейсы КОМПАС, и страницы справки у них нет ПО ПОСТРОЕНИЮ.
    # `*Twin` объявлены самим адаптером (`assembly: adapter-twins`); требовать для них страницу
    # означало бы требовать документ вендора на чужую конструкцию. Класс назван отдельно и НЕ слит с
    # находками «член без страницы»; в подтверждённые он не попадает.
    twins = [route for route in routes if route.get("assembly") == "adapter-twins"]
    judged = [route for route in routes if route.get("assembly") != "adapter-twins"]
    listing_cache = {}
    hierarchy_cache = {}
    named_cache = {}
    checked = [check_route(route, listing_cache, hierarchy_cache, named_cache) for route in judged]
    counts = collections.Counter(item["status"] for item in checked)
    bases = collections.Counter(item.get("basis", "нет") for item in checked)
    exceptions = [{"route": name, "note": note} for name, note in EXCEPTIONS.items()
                  if any(route["route"].split(".")[0] == name for route in routes)]
    unmeasured = [item for item in checked if item["status"] == "не проверено"]
    unconfirmed = [item for item in checked if item["status"] != "Подтверждено"]
    confirmed = [item for item in checked if item["status"] == "Подтверждено"]
    inherited = [item for item in confirmed if item["relation"] == "предок"]
    groups = [item for item in confirmed if item["how"] == "групповая страница"]
    typos = [item for item in confirmed if item["doc_typo"]]
    named = [item for item in confirmed if item["how"] == "named_name_mismatch"]
    return {
        "instrument": "api-audit-docs",
        "date": stamp(),
        "source": os.path.relpath(routes_path, ROOT).replace("\\", "/"),
        "help_root": HELP_ROOT,
        "interfaces_checked": len({route["declared_on"] for route in judged}),
        "routes_checked": len(checked),
        "routes_outside_documentation": [{"route": route["route"],
                                          "reason": "собственный тип адаптера (`*Twin`), объявленный "
                                                    "самим адаптером, а не интерфейс КОМПАС: страницы "
                                                    "справки вендора у него нет по построению"}
                                         for route in twins],
        "statuses": dict(counts),
        "bases": dict(bases),
        # Полнота столбца — свойство МАРШРУТОВ, а не настроения сервера: столбец полон, когда у
        # каждого маршрута есть ответ (подтверждено / страницы нет / противоречие), и НЕ полон, пока
        # хоть один остался `не проверено`. Прежде это выводилось из предохранителя, и открытый
        # предохранитель назывался неполнотой даже там, где ответ был получен по зеркалу.
        "documentation_column_complete": not unmeasured,
        "unmeasured": [item["route"] for item in unmeasured],
        "unconfirmed": unconfirmed,
        "confirmed": sorted(item["route"] for item in confirmed),
        # HOW each confirmation was reached: the interface itself, an ancestor's page, one page
        # documenting a group, or a page whose title misspells the member. Named separately so that
        # the reader sees which part of the column rests on an inherited page.
        "confirmation_ways": {
            "own_interface": len([item for item in confirmed if item["relation"] == "сам интерфейс"
                                  and item["how"] != "named_name_mismatch"]),
            "inherited": len([item for item in inherited if item["how"] != "named_name_mismatch"]),
            "group_page": len(groups),
            "title_typo": len(typos),
            "named_name_mismatch": len(named),
        },
        "inherited": [{"route": item["route"], "documented_on": item["documented_on"],
                       "page": item["page"]} for item in inherited
                      if item["how"] != "named_name_mismatch"],
        "group_pages": [{"route": item["route"], "documented_on": item["documented_on"],
                         "page": item["page"]} for item in groups],
        "title_typos": [{"route": item["route"], "documented_on": item["documented_on"],
                         "typo": item["doc_typo"], "title": item["title"]} for item in typos],
        # The routes confirmed BY NAME: each with its kind of mismatch and the verbatim quote that
        # makes the member the same one. Named separately so a reader can re-check them by hand.
        "named_name_mismatches": [{"route": item["route"], "documented_on": item["documented_on"],
                                   "page": item["page"], "kind": item["named_mismatch"]["kind"],
                                   "quote": item["named_mismatch"]["quote"],
                                   "doc_name": item["named_mismatch"]["doc_name"],
                                   "contradiction": item["named_mismatch"]["contradiction"],
                                   "hierarchy_from": item["named_mismatch"]["hierarchy_from"]}
                                  for item in named],
        "mirror": mirror_info(),
        "exceptions": exceptions,
        "object_types": check_object_types(payload.get("object_type_constants") or []),
        "circuit_breaker": {
            "open": _STATE["open"], "after_consecutive_refusals": CIRCUIT_BREAKER_AFTER,
            "max_consecutive_refusals": _STATE["max_consecutive_refusals"],
            "refusal_backoffs": _STATE["refusal_backoffs"],
            "refusal_backoff_s": list(REFUSAL_BACKOFF_S),
            "polite_delay_s": POLITE_DELAY_S,
            "note": "отказы 429/445 пережидаются отступом и повторяются; предохранитель только "
                    "СЧИТАЕТ, сколько отказов шло подряд, и больше не обрывает прогон. Полнота "
                    "столбца выводится из маршрутов (`documentation_column_complete`), а не отсюда",
        },
        "routes": checked,
    }


def self_test():
    failures = []
    checks = 0

    def check(name, condition, detail=""):
        nonlocal checks
        checks += 1
        print(f"  [{'PASS' if condition else 'FAIL'}] {name}" + (f" - {detail}" if detail else ""))
        if not condition:
            failures.append(name)

    status_ok, body = fetch(f"{HELP_ROOT}kspart_newentity.html")
    # Основа НАЗЫВАЕТСЯ: `200` - страница открыта по проводу, `mirror` - прочитана из зеркала.
    # Проверка «получена» без этого различала бы провод и зеркало только на глаз.
    check("страница справки получена, и основа названа", status_ok in (200, "mirror") and body,
          f"основа={status_ok}, {len(body)} байт")
    check("заголовок страницы читается", "NewEntity" in page_title(body), page_title(body))
    missing = f"{HELP_ROOT}zzz-audit-selftest-404.html"
    status_bad, _ = fetch(missing)
    check("отрицательный контроль: несуществующая страница НЕ открывается", status_bad != 200,
          f"ответ {status_bad}")
    check("404 отличается от сетевого отказа и от ограничения сервера",
          status_bad == 404 or (isinstance(status_bad, str) and status_bad.startswith("http:")),
          f"ответ {status_bad}")
    # Неудача НЕ кэшируется: закэшированный не-200 замораживает временный отказ сервера как факт о
    # справке, и повторный прогон его не перепроверит.
    key = re.sub(r"[^A-Za-z0-9_.-]", "_", missing)
    check("неудачный ответ не попал в кэш", not os.path.isfile(os.path.join(CACHE, key)),
          os.path.join(CACHE, key))

    # A confirmed 404 within one run, against a substituted opener: no network, requests counted.
    import tempfile

    real_open = urllib.request.urlopen
    real_sleep = time.sleep
    calls = []
    delays = []
    answers = []

    class _Response:
        def __init__(self, body):
            self.body = body

        def __enter__(self):
            return self

        def __exit__(self, *_args):
            return False

        def read(self):
            return self.body

    def fake_open(request, timeout=None):
        calls.append(request.full_url)
        code = answers.pop(0) if answers else 404
        if code == 200:
            return _Response(b"<title>OK</title>")
        raise urllib.error.HTTPError(request.full_url, code, "test", {}, None)

    def fake_sleep(seconds):
        delays.append(seconds)

    with tempfile.TemporaryDirectory(prefix="audit-docs-selftest-") as tmp:
        cache = os.path.join(tmp, "cache")
        url = f"{HELP_ROOT}zzz-audit-selftest-fake.html"
        other = f"{HELP_ROOT}zzz-audit-selftest-fake2.html"
        urllib.request.urlopen = fake_open
        time.sleep = fake_sleep
        try:
            answers[:] = [404, 200]
            status, _body = fetch(url, cache=cache)
            check("первый 404 и второй 200 дают 200", status == 200 and len(calls) == 2,
                  f"ответ {status}, запросов {len(calls)}")
            calls.clear()
            delays.clear()
            answers[:] = [404, 404]
            status, _body = fetch(other, cache=cache)
            key_other = re.sub(r"[^A-Za-z0-9_.-]", "_", other)
            check("два 404 дают 404 ровно за два запроса",
                  status == 404 and len(calls) == 2,
                  f"ответ {status}, запросов {len(calls)}")
            check("404 не записан в кэш",
                  not os.path.isfile(os.path.join(cache, key_other)),
                  os.path.join(cache, key_other))
            check("пауза подтверждения не короче POLITE_DELAY_S",
                  bool(delays) and min(delays) >= POLITE_DELAY_S, str(delays))
            count = len(calls)
            status, _body = fetch(other, cache=cache)
            check("повторный вызов подтверждённого 404 запроса не добавляет",
                  status == 404 and len(calls) == count,
                  f"ответ {status}, запросов {len(calls) - count}")
        finally:
            urllib.request.urlopen = real_open
            time.sleep = real_sleep
            _MISSING.discard(url)
            _MISSING.discard(other)

    listing, statuses, _groups = member_list("ksPart")
    check("перечень членов читается со страниц САМОГО интерфейса", bool(listing),
          f"членов {len(listing)}, статусы {statuses}")
    check("названный член присутствует в перечне", "newentity" in listing,
          str([name for name in listing if name.startswith("new")][:5]))

    check("аксессор и свойство считаются одним именем",
          candidate_names("get_PartsEx") == ["get_partsex", "partsex"],
          str(candidate_names("get_PartsEx")))

    # Адрес страницы называет СВОЙ интерфейс. Обе половины в одной постановке: страница своего
    # интерфейса подтверждает, страница ДРУГОГО интерфейса - нет (иначе правило «тот же интерфейс»
    # перестало бы различать и подтверждало бы по имени члена).
    check("адрес страницы называет свой интерфейс",
          address_names_interface(f"{HELP_ROOT}ksdocument2d_kslineseg.html", "ksDocument2D"))
    check("адрес страницы ЧУЖОГО интерфейса не подтверждает",
          not address_names_interface(f"{HELP_ROOT}ipart7_measurement3d.html", "IPart")
          and not address_names_interface(f"{HELP_ROOT}iaxis3d_name.html", "IAxes3D"))

    # §1.1: the ancestor chain, read from the interface's OWN page, and its two controls.
    ancestors, basis, _url = interface_ancestors("IChamfer", {})
    check("цепочка предков читается со строки «Иерархия» страницы интерфейса",
          ancestors == ["IKompasAPIObject", "IModelObject"], f"{ancestors}, основа={basis}")
    owner = None
    for candidate in ["IChamfer"] + ancestors:
        if confirm_member_on(candidate, "Name", {}):
            owner = candidate
            break
    check("член предка подтверждается через цепочку", owner == "IModelObject", f"владелец={owner}")
    check("отрицательный контроль: члена нет ни у интерфейса, ни у предков",
          confirm_member_on("IChamfer", "ZzzAuditAbsent", {}) is None)
    check("чужой интерфейс с тем же именем члена вне цепочки НЕ подтверждает (урок F-06)",
          "IFeaturePattern" not in ancestors
          and confirm_member_on("IChamfer", "GeometryPattern", {}) is None)

    # §1.1b: BOTH pages of the same interface carry the chain, and the ksAPI one may be fuller. Both
    # halves in one setting: the omitted ancestor is found, and an interface whose two pages name no
    # extra ancestor keeps the short chain - the union must not invent one.
    shared, _basis, pages = interface_ancestors("IMateConstraint3D", {})
    check("предок берётся из обеих страниц одного интерфейса (ksAPI называет `IModelObject`)",
          shared == ["IKompasAPIObject", "IModelObject"] and len(pages) == 2,
          f"{shared}, страниц={len(pages)}")
    collection, _basis, _pages = interface_ancestors("IMateConstraints3D", {})
    check("пустая строка «Иерархия» дополняется страницей ksAPI",
          collection == ["IKompasAPIObject", "IKompasCollection", "IModelObjects"], str(collection))
    count = check_route({"route": "IMateConstraints3D.Count", "declared_on": "IMateConstraints3D",
                         "member": "Count"}, {}, {}, {})
    check("член документации коллекции подтверждается предком с ksAPI-страницы",
          count.get("status") == "Подтверждено" and count.get("documented_on") == "IKompasCollection"
          and count.get("relation") == "предок", f"{count.get('status')}/{count.get('documented_on')}")
    short, _basis, _pages = interface_ancestors("IDismantleStep", {})
    check("интерфейс без предка в ОБЕИХ страницах остаётся с короткой цепочкой",
          short == ["IKompasAPIObject"], str(short))
    check("члена, которого не называет ни одна страница, цепочка предков не подтверждает",
          check_route({"route": "IDismantleStep.ZzzAuditAbsent", "declared_on": "IDismantleStep",
                       "member": "ZzzAuditAbsent"}, {}, {}, {}).get("status") != "Подтверждено")

    # §1.1c: the member LISTING comes from both renderings of the same interface. Both halves in one
    # setting: `Update` is named on the ksAPI page only (the Automation `_methods` page answers 404),
    # and a member named on NEITHER page is still unconfirmed.
    auto_listing, _auto_statuses, _auto_groups = member_list("IDismantleStep")
    ksapi = confirm_member_on("IDismantleStep", "Update", {})
    check("член подтверждается перечнем ksAPI-страницы того же интерфейса",
          bool(ksapi) and ksapi["page"].endswith("ksapi_idismantlestep_update.html")
          and ksapi["how"] == "перечень интерфейса", str(ksapi and ksapi["page"]))
    check("перечень Automation этого члена не называет - подтверждение не из него",
          "update" not in auto_listing, str(sorted(auto_listing)))
    check("перечень одного интерфейса не подтверждает члена СОСЕДНЕГО интерфейса",
          confirm_member_on("IDismantleParameters", "Update", {}) is None)

    # §1.2: one page documenting a group of members.
    _listing, _statuses, group_names = member_list("ksMassInertiaParam")
    check("групповая страница называет каждого члена группы",
          {"jy", "jz", "jy0", "jz0"} <= set(group_names), str(sorted(group_names)))
    check("член группы подтверждается своей группой",
          (confirm_member_on("ksMassInertiaParam", "jz", {}) or {}).get("how") == "групповая страница")

    # The listing is searched under the accessor spelling too: the route carries `get_PartsEx` while
    # the help names the page after the property `PartsEx`.
    check("аксессор находит страницу свойства в перечне интерфейса",
          bool(confirm_member_on("IPart7", "get_PartsEx", {})))

    # §1.3: a page whose ADDRESS carries the member but whose title misspells it.
    typo = confirm_member_on("ksFeature", "IsValid", {})
    check("опечатка заголовка названа, а не выдана за противоречие",
          bool(typo) and typo.get("doc_typo") == "isvialid", str(typo and typo.get("doc_typo")))

    # The closed by-name list. Both halves in ONE setting: an entry confirms its own route, and the
    # same way confirms no other route - a table that confirmed everything would confirm nothing.
    direct = named_name_mismatch("ksPart", "density", {})
    check("запись поимённого перечня подтверждает РОВНО свой маршрут",
          bool(direct) and direct["documented_on"] == "ksPart"
          and direct["page"].endswith("kspart_getdensity.html"), str(direct and direct["page"]))
    matrix = named_name_mismatch("ksPlacement", "GetMatrix3D", {})
    check("матрица размещения подтверждается страницей `GetMatrix` той же справки",
          bool(matrix) and matrix["page"].endswith("ksplacement_getmatrix.html")
          and matrix["doc_name"] == "GetMatrix", str(matrix and matrix["page"]))
    check("обратного направления у этой записи нет: `GetMatrix` как имя маршрута не подтверждается",
          named_name_mismatch("ksPlacement", "GetMatrix", {}) is None)
    check("маршрут, которого нет в перечне, тем же способом НЕ подтверждается",
          named_name_mismatch("ksPart", "newentity", {}) is None
          and named_name_mismatch("ksPart", "material", {}) is None)
    ancestor_named = named_name_mismatch("IFeaturePattern", "Owner", {})
    check("расхождение подтверждается страницей ПРЕДКА, и противоречие справки названо",
          bool(ancestor_named) and ancestor_named["documented_on"] == "IModelObject"
          and bool(ancestor_named["contradiction"]),
          str(ancestor_named and ancestor_named["documented_on"]))
    # The TABLE alone must not confirm: an entry whose page does not answer confirms nothing, so this
    # control proves the page is really fetched rather than the table really read.
    probe = ("zzzaudit", "zzzabsent")
    NAMED_NAME_MISMATCH[probe] = {"page": "zzz-audit-selftest-404.html", "documented_on": "ZzzAudit",
                                  "doc_name": "ZzzAbsent", "kind": "контроль", "quote": "контроль"}
    try:
        check("запись перечня без отвечающей страницы НЕ подтверждает",
              named_name_mismatch("ZzzAudit", "ZzzAbsent", {}) is None)
    finally:
        del NAMED_NAME_MISMATCH[probe]
    verdict = check_route({"route": "ksPart.density", "declared_on": "ksPart", "member": "density"},
                          {}, {}, {})
    check("маршрут остатка подтверждён способом `named_name_mismatch`",
          verdict.get("status") == "Подтверждено" and verdict.get("how") == "named_name_mismatch",
          f"{verdict.get('status')}/{verdict.get('how')}")

    print(f"\nСамопроверка прибора: {checks} проверок, "
          f"{len(failures)} FAIL" + (f" - {failures}" if failures else ""))
    return 1 if failures else 0


def main():
    parser = argparse.ArgumentParser(description="Сверка COM-маршрутов со справкой v24 по проводу.")
    parser.add_argument("--routes", default=None, help="измерение api-audit-routes (JSON)")
    parser.add_argument("--out", default=None, help="куда записать измерение (JSON)")
    parser.add_argument("--self-test", action="store_true", help="проверить прибор, ничего не измеряя")
    args = parser.parse_args()

    if args.self_test:
        return self_test()

    routes_path = args.routes or default_out("routes")
    if not os.path.isfile(routes_path):
        raise SystemExit(f"нет инвентаря маршрутов: {routes_path} (сначала api-audit-routes.py)")
    started = time.time()
    result = collect(routes_path)
    result["seconds"] = round(time.time() - started, 1)
    out = args.out or default_out("docs")
    save_json(out, result)
    print(f"интерфейсов проверено: {result['interfaces_checked']}, маршрутов: {result['routes_checked']}")
    print(f"статусы: {result['statuses']}")
    print(f"способы подтверждения: {result['confirmation_ways']}")
    print(f"не подтверждено: {len(result['unconfirmed'])}")
    for item in result["unconfirmed"][:10]:
        print(f"  {item['route']} - {item.get('reason')}")
    print(f"исключения: {[item['route'] for item in result['exceptions']]}")
    print(f"записано: {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
