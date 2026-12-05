#!/usr/bin/env python3
"""Guard: every `History:` link in code must name a file and an anchor that exist.

WHY THIS EXISTS. INVARIANT: a `History:` line in a comment sends the reader of the code to the
decision record that explains it. A link whose file is missing, or whose anchor is not defined,
looks like history and leads nowhere - and nothing else in the repository reads it: the evidence
guard cuts a link at `#`, the comment guard never looks at anchors.

HOW A LINK IS RESOLVED. `docs/decisions/<file>.md#<anchor>`: the file must exist under the root and
the anchor must be DEFINED in it. Anchors are defined in two ways:
  * explicit marker `<a id="anchor">` (most files), anywhere in the file;
  * a heading that carries its anchor: `## #anchor - title` (`bom.md`) or `### Title {#anchor}`
    (`adapter-features.md`).
A link without `#anchor` is checked for its file only.

Exit code 0 - every link resolves; 1 - at least one does not, each one named as `file:line -> link`.
"""

from __future__ import annotations

import os
import re
import sys
import tempfile

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

SCAN_DIRS = ("src", "tests", "scripts")
SCAN_EXTENSIONS = (".cs", ".py", ".ps1", ".csproj", ".props", ".targets")
SKIP_DIRS = {"bin", "obj", ".git", ".vs", "node_modules"}

# INVARIANT: the reference ends where the anchor ends. A regex that takes `\S+` swallows the
# `</remarks>` XML tag that follows a `History:` line in a .cs doc comment.
LINK = re.compile(r"docs/decisions/([A-Za-z0-9._-]+\.md)(?:#([A-Za-z0-9_.:-]+))?")
EXPLICIT_ANCHOR = re.compile(r"""<a\s+(?:id|name)=["']([^"']+)["']""")
HEADING_ANCHOR = re.compile(r"^#{1,6}\s+#([A-Za-z0-9_.:-]+)", re.MULTILINE)
HEADING_BRACED = re.compile(r"^#{1,6}\s+.*\{#([A-Za-z0-9_.:-]+)\}", re.MULTILINE)


def anchor_names(text):
    """Every anchor the document defines, by every heading and explicit style."""
    return (set(EXPLICIT_ANCHOR.findall(text)) | set(HEADING_ANCHOR.findall(text))
            | set(HEADING_BRACED.findall(text)))


def scan_files(root):
    """Repo-relative posix paths of the code files the guard reads."""
    found = []
    for directory in SCAN_DIRS:
        base = os.path.join(root, directory)
        if not os.path.isdir(base):
            continue
        for dirpath, dirnames, filenames in os.walk(base):
            dirnames[:] = sorted(name for name in dirnames if name not in SKIP_DIRS)
            for name in sorted(filenames):
                if os.path.splitext(name)[1].lower() not in SCAN_EXTENSIONS:
                    continue
                path = os.path.join(dirpath, name)
                found.append(os.path.relpath(path, root).replace("\\", "/"))
    return found


def findings(root):
    """(source, line, link, problem) for every `History:` link that does not resolve."""
    cache = {}
    out = []
    for source in scan_files(root):
        try:
            with open(os.path.join(root, source), encoding="utf-8-sig", errors="replace") as fh:
                text = fh.read()
        except OSError as exc:
            out.append((source, 0, "", "НЕ ЧИТАЕТСЯ: %s: %s" % (type(exc).__name__, exc)))
            continue
        for number, line in enumerate(text.splitlines(), 1):
            if "History:" not in line:
                continue
            for match in LINK.finditer(line):
                file_name, anchor = match.group(1), match.group(2)
                # A `History:` line often ends the sentence: `...#feature-left.` - the dot is
                # punctuation, not part of the anchor.
                if anchor:
                    anchor = anchor.rstrip(".,;:")
                link = "docs/decisions/" + file_name + ("#" + anchor if anchor else "")
                if file_name not in cache:
                    path = os.path.join(root, "docs", "decisions", file_name)
                    try:
                        with open(path, encoding="utf-8-sig", errors="replace") as fh:
                            cache[file_name] = anchor_names(fh.read())
                    except OSError:
                        cache[file_name] = None
                names = cache[file_name]
                if names is None:
                    out.append((source, number, link, "файла решения нет"))
                elif anchor and anchor not in names:
                    out.append((source, number, link, "якорь в файле не задан"))
    return out


def self_test():
    """The battery must resolve both conventions and NAME a broken link of each kind.

    A guard that never reports passes every broken input, so the failing half is the point: a
    missing file and an unknown anchor are planted, and both must come back as findings.
    """
    checks, failures = [], []

    def check(name, ok, detail=""):
        checks.append(name)
        if not ok:
            failures.append(name)
        print("  [%s] %s%s" % ("PASS" if ok else "FAIL", name, (" - " + detail) if detail else ""))

    with tempfile.TemporaryDirectory(prefix="history-anchors-selftest-") as tmp:
        os.makedirs(os.path.join(tmp, "docs", "decisions"))
        os.makedirs(os.path.join(tmp, "src"))
        with open(os.path.join(tmp, "docs", "decisions", "explicit.md"), "w", encoding="utf-8") as fh:
            fh.write("# Решение\n\n## <a id=\"present\"></a>Раздел\n")
        with open(os.path.join(tmp, "docs", "decisions", "heading.md"), "w", encoding="utf-8") as fh:
            fh.write("# Решение\n\n## #heading-anchor - раздел\n")
        with open(os.path.join(tmp, "docs", "decisions", "braced.md"), "w", encoding="utf-8") as fh:
            fh.write("# Решение\n\n### Раздел {#braced-anchor}\n")
        code = os.path.join(tmp, "src", "sample.cs")

        def history(link):
            """One fixture code line; assembled so the guard does not scan its own battery."""
            return "// " + "History:" + " " + link

        with open(code, "w", encoding="utf-8") as fh:
            fh.write(history("docs/decisions/explicit.md#present") + "\n"
                     + history("docs/decisions/heading.md#heading-anchor") + "\n"
                     + history("docs/decisions/braced.md#braced-anchor") + "\n"
                     + history("docs/decisions/explicit.md") + "\n")
        clean = findings(tmp)
        check("все соглашения якоря разрешаются", clean == [], str(clean))

        with open(code, "w", encoding="utf-8") as fh:
            fh.write(history("docs/decisions/explicit.md#missing-anchor") + "\n"
                     + history("docs/decisions/absent.md#present") + "\n"
                     + history("docs/decisions/explicit.md#present</remarks>") + "\n")
        broken = findings(tmp)
        links = {(source, link, problem) for source, _line, link, problem in broken}
        check("неразрешённый якорь назван",
              ("src/sample.cs", "docs/decisions/explicit.md#missing-anchor", "якорь в файле не задан")
              in links, str(sorted(links)))
        check("отсутствующий файл назван",
              ("src/sample.cs", "docs/decisions/absent.md#present", "файла решения нет")
              in links, str(sorted(links)))
        check("тег после ссылки не попадает в якорь", len(broken) == 2, str(len(broken)))
        check("строчный номер назван", all(line > 0 for _s, line, _l, _p in broken), str(broken))

        # The heading rule is narrow on purpose: a heading without the leading `#anchor` does not
        # define anything, so `#heading-anchor` must stop resolving when the marker is removed.
        with open(os.path.join(tmp, "docs", "decisions", "heading.md"), "w", encoding="utf-8") as fh:
            fh.write("# Решение\n\n## heading-anchor - раздел\n")
        with open(code, "w", encoding="utf-8") as fh:
            fh.write(history("docs/decisions/heading.md#heading-anchor") + "\n")
        broken = findings(tmp)
        check("заголовок без # не задаёт якорь", len(broken) == 1, str(broken))

    print("  проверок пройдено: %d из %d" % (len(checks) - len(failures), len(checks)))
    if failures:
        print("  батарея: КРАСНАЯ - " + ", ".join(failures))
        return 1
    print("  батарея: ЗЕЛЁНАЯ")
    return 0


def main():
    if "--self-test" in sys.argv[1:]:
        return self_test()
    root = os.path.abspath(ROOT)
    if "--root" in sys.argv[1:]:
        index = sys.argv.index("--root")
        if index + 1 < len(sys.argv):
            root = os.path.abspath(sys.argv[index + 1])
    if not os.path.isdir(root):
        print("каталог не найден: " + root)
        return 2
    missing = findings(root)
    if not missing:
        print("ссылки History: разрешаются (корень %s)" % root)
        return 0
    print("ссылки History: не разрешаются: %d" % len(missing))
    for source, number, link, problem in missing:
        print("  - %s:%d -> %s" % (source, number, link))
        print("      %s" % problem)
    print("\nСсылка History: обязана вести в раздел решения. Поставьте <a id=\"...\"> на раздел, "
          "где решение записано, переведите ссылку на существующий якорь того же решения или "
          "снимите History:, сохранив правило в комментарии (AGENTS.md).")
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
