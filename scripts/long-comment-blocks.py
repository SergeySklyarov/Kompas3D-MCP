"""Acceptance probe: no LONG comment block, no LONG comment line, no comment GARBAGE.

Three rules, all counted by this one instrument, in C# (`//`) and Python (`#`):

  1. BLOCK. A block is a maximal run of consecutive physical lines that are whole-line comments,
     i.e. `//` or `#` is the first non-space text of the line. A block is LONG when it has MORE
     THAN 8 such lines AND carries no verbatim КОМПАС help quotation, i.e. no run of text in
     guillemets «...». A 9+ line block that contains a «...» quotation is exempt: the quotation
     is documentation quoted in the original language.

  2. LINE. A comment line is the stripped text of such a line, slashes/hash included, counted
     with any indentation-free prefix. It is LONG when it is longer than 120 characters. A line
     that carries a «...» help quotation may exceed 120 by the length of the quotation(s)
     themselves: its own limit is 120 + len(quotation runs).

  3. GARBAGE. A comment line is dirty when it names run-specific or foreign facts that belong in
     docs/decisions, not in code: a dd.mm.yyyy date; a 16+ hex run id; a 7+ hex token carrying
     both a digit and a hex letter (a run id or a reference, not a measured number); a semantic
     version N.N.N; a third-party MCP client name. Justified exceptions are listed in the
     report; the target is 0.

DECIDED: a Python docstring is NOT a comment line. It is a string literal (the module/function
`__doc__`, printed by help()), the rules speak about comments, and a docstring carries usage or
contract text that a comment-length rule would force to be split. The decision and its grounds:
docs/decisions/releases.md#guard-py-comments. Inline (trailing) comments are not comment lines
in either language: only whole-line comments count, so `x = 1  # note` is out of scope.

A named path the probe cannot read is never a silent 0 - that silence was the defect this
instrument had (docs/status/TECH_DEBT.md, line 114). Exit codes: 0 - no violation; 1 -
violations found; 2 - a named path is missing, is not a supported file (`.cs`/`.py`), or cannot
be tokenized as Python. Code 2 refuses instead of reporting an empty scan.

Usage:
  python scripts/long-comment-blocks.py [<root|file> ...] [--min N] [--no-garbage] [--self-test]
  Default roots: src tests scripts.
  Exit code 0 when no violation is found, 1 otherwise, 2 when the scan cannot be performed.

History: docs/decisions/releases.md#guard-py-comments
"""

import contextlib
import io
import os
import re
import sys
import tempfile
import tokenize

# History narration markers. The flag is a heuristic to help a human triage; it does NOT enter
# the pass/fail decision.
HISTORY = re.compile(r"\b(former|formerly|previously|earlier|until)\b", re.IGNORECASE)

# Rule 2: a comment line longer than this (plus the length of any «...» quotation on it) is LONG.
LINE_LIMIT = 120
QUOTE = re.compile(r"\u00ab[^\u00bb]*\u00bb")

# Rule 3: run-specific or foreign facts that must live in docs/decisions, not in code.
GARBAGE = (
    ("date", re.compile(r"\d{2}\.\d{2}\.\d{4}")),
    ("runid", re.compile(r"\b[0-9a-f]{16,}\b")),
    # INVARIANT: a hex letter is required, so a measured decimal value in a comment is not run id.
    ("hex7", re.compile(r"\b(?=[0-9a-f]*[0-9])(?=[0-9a-f]*[a-f])[0-9a-f]{7,}\b")),
    ("version", re.compile(r"\b\d+\.\d+\.\d+\b")),
    ("client", re.compile(
        r"\b(WorkBuddy|Claude|Cursor|VS ?Code|Postman|MCP ?Inspector|Insomnia|Kiro|Windsurf|"
        r"Cline|Codex|Copilot|JetBrains|Zed)\b", re.IGNORECASE)),
)

# DOC: PEP 263 - a coding line and a shebang are read by the interpreter as directives, not text.
DIRECTIVE = re.compile(r"^#\s*(-\*-(.*?)\*-|coding[:=]\s*\S+)")
SUPPORTED = (".cs", ".py")


class BadPath(Exception):
    """A named path cannot be scanned: missing, unsupported extension, or not Python."""


def read_text(path):
    return open(path, "r", encoding="utf-8").read()


def rel_of(path):
    """Path relative to CWD; a path on another drive is kept as it is rather than refused.

    MEASURED: a cloud runner checks out the tree on one drive and puts %TEMP% on another, and
    os.path.relpath then refuses to cross mounts with ValueError. The name of a finding is still
    what a reader needs, so the path itself is the fallback.
    History: docs/decisions/releases.md#ci-cloud
    """
    try:
        rel = os.path.relpath(path)
    except ValueError:
        rel = path
    return rel.replace(os.sep, "/")


def cs_comment_lines(path):
    """Whole-line `//` comments of a C# file, as {lineno: stripped text}."""
    found = {}
    for idx, line in enumerate(read_text(path).split("\n"), 1):
        stripped = line.strip()
        if stripped.startswith("//"):
            found[idx] = stripped
    return found


def py_comment_lines(path):
    """Whole-line `#` comments of a Python file, as {lineno: stripped text}.

    MEASURED: `#` inside a string literal is not a comment, and only tokenize can tell the two
    apart; a line-based scan would count a `#` line of a docstring or of a template string.
    """
    text = read_text(path)
    lines = text.split("\n")
    found = {}
    try:
        for tok in tokenize.generate_tokens(io.StringIO(text).readline):
            if tok.type != tokenize.COMMENT:
                continue
            row, col = tok.start
            if row > len(lines):
                continue
            line = lines[row - 1]
            stripped = line.strip()
            if line[:col].strip():
                continue
            if row == 1 and stripped.startswith("#!"):
                continue
            if DIRECTIVE.match(stripped):
                continue
            found[row] = stripped
    except (tokenize.TokenError, IndentationError, SyntaxError) as exc:
        raise BadPath(f"{rel_of(path)}: cannot tokenize as Python ({exc})")
    return found


def comment_lines(path):
    if path.endswith(".cs"):
        return cs_comment_lines(path)
    return py_comment_lines(path)


def line_limit_of(stripped):
    """Rule 2 limit for one line: 120 plus the total length of the «...» quotations it carries."""
    return LINE_LIMIT + sum(len(m.group(0)) for m in QUOTE.finditer(stripped))


def garbage_of(stripped):
    """Return the list of garbage kinds found on one comment line (empty when clean)."""
    hits = []
    for kind, pattern in GARBAGE:
        if pattern.search(stripped):
            hits.append(kind)
    return hits


def long_blocks(comments, min_len):
    """(first line, length) of every block longer than min_len and without a «...» quotation."""
    runs = []
    run = []
    for lineno in sorted(comments):
        if run and lineno != run[-1][0] + 1:
            runs.append(run)
            run = []
        run.append((lineno, comments[lineno]))
    if run:
        runs.append(run)
    return [(r[0][0], len(r)) for r in runs
            if len(r) > min_len and "«" not in "".join(text for _, text in r)]


def source_files(roots):
    """(path, rel) of every supported file under the roots.

    MEASURED: os.walk() yields nothing for a plain file path and for a missing root, so a file
    argument is taken directly and every root is required to exist.
    """
    seen = []
    for root in roots:
        if os.path.isfile(root):
            if not root.endswith(SUPPORTED):
                raise BadPath(f"{rel_of(root)}: extension is not checked (only .cs and .py)")
            seen.append((root, rel_of(root)))
            continue
        if not os.path.isdir(root):
            raise BadPath(f"{root}: no such file or directory")
        for dirpath, _dirs, files in os.walk(root):
            if os.sep + "obj" + os.sep in dirpath + os.sep or os.sep + "bin" + os.sep in dirpath + os.sep:
                continue
            for name in sorted(files):
                if name.endswith(SUPPORTED):
                    path = os.path.join(dirpath, name)
                    seen.append((path, rel_of(path)))
    return seen


def collect(files, min_len, with_garbage):
    """Findings of the three rules: block, line and garbage rows plus scanned file counts."""
    res = {"blocks": [], "lines": [], "garbage": [], "cs": 0, "py": 0}
    for path, rel in files:
        res["cs" if path.endswith(".cs") else "py"] += 1
        comments = comment_lines(path)
        for start, count in long_blocks(comments, min_len):
            res["blocks"].append((rel, start, count))
        for lineno, stripped in comments.items():
            limit = line_limit_of(stripped)
            if len(stripped) > limit:
                res["lines"].append((rel, lineno, len(stripped), limit))
            kinds = garbage_of(stripped) if with_garbage else []
            if kinds:
                res["garbage"].append((rel, lineno, kinds))
    res["blocks"].sort(key=lambda r: (-r[2], r[0], r[1]))
    res["lines"].sort(key=lambda r: (-r[2], r[0], r[1]))
    res["garbage"].sort(key=lambda r: (r[0], r[1]))
    return res


def report(res, min_len, with_garbage):
    """Print the findings in the order of the three rules."""
    for rel, start, count in res["blocks"]:
        print(f"{rel}:{start} — {count} lines")
    print(f"LONG COMMENT BLOCKS (> {min_len} lines, no help quotation): {len(res['blocks'])}")

    for rel, lineno, length, limit in res["lines"]:
        print(f"{rel}:{lineno} — {length} chars (limit {limit})")
    print(f"LONG COMMENT LINES (> {LINE_LIMIT} chars, quote-adjusted): {len(res['lines'])}")

    if with_garbage:
        for rel, lineno, kinds in res["garbage"]:
            print(f"{rel}:{lineno} — {','.join(kinds)}")
        print(f"COMMENT GARBAGE (dates, run ids, hex, versions, clients): {len(res['garbage'])}")

    print(f"FILES SCANNED: {res['cs']} .cs, {res['py']} .py")


def failing(res, with_garbage):
    return bool(res["blocks"] or res["lines"] or (with_garbage and res["garbage"]))


def write_fixture(dirpath, name, text):
    path = os.path.join(dirpath, name)
    open(path, "w", encoding="utf-8", newline="\n").write(text)
    return path


def block_of(count, prefix):
    return "\n".join(f"{prefix} note {i}" for i in range(count))


def self_test():
    """Fixtures for every rule in both languages plus both refusal paths; 0 when all pass."""
    checks = []

    def expect(name, got, want):
        checks.append((name, got == want, got, want))

    root = tempfile.mkdtemp(prefix="lcb-selftest-")
    good = os.path.join(root, "good")
    bad = os.path.join(root, "bad")
    os.makedirs(good)
    os.makedirs(bad)

    # Good fixtures: exactly 8 comment lines, exactly 120 characters, no garbage, a quoted block
    # longer than 8 lines, a measured decimal value, and Python directives before the comments.
    write_fixture(good, "Good.cs", block_of(8, "//") + "\nclass Good {}\n// " + "y" * 117 + "\n")
    write_fixture(good, "Good.py", block_of(8, "#") + "\nvalue = 1\n# " + "y" * 117 + "\n")
    write_fixture(good, "Quote.cs", block_of(9, "//") + "\n// «цитата справки»\n"
                  + "// " + "z" * 113 + " «цитата»\n")
    write_fixture(good, "Number.py", "# measured 18849555920 and 0.5\nvalue = 2\n")
    write_fixture(good, "Directives.py", "#!/usr/bin/env python3\n# -*- coding: utf-8 -*-\n"
                  + block_of(8, "#") + "\nvalue = 3\n")
    write_fixture(good, "StringHash.py", 'TEXT = """\n# 01.01.2026 not a comment\n"""\nvalue = 4\n')

    # Bad fixtures: one 9-line block, one 122-character line, one line per garbage kind.
    for name, prefix in (("Bad.cs", "//"), ("Bad.py", "#")):
        write_fixture(bad, name, block_of(9, prefix) + "\nvalue = 5\n" + prefix + " " + "x" * 120 + "\n"
                      + prefix + " date 01.01.2026\n" + prefix + " release 0.15.0\n"
                      + prefix + " id deadbeef1\n" + prefix + " client Cursor\n")

    good_res = collect(source_files([good]), 8, True)
    expect("good: files", (good_res["cs"], good_res["py"]), (2, 4))
    expect("good: blocks", len(good_res["blocks"]), 0)
    expect("good: lines", len(good_res["lines"]), 0)
    expect("good: garbage", len(good_res["garbage"]), 0)
    expect("good: exit", 0 if not failing(good_res, True) else 1, 0)

    bad_res = collect(source_files([bad]), 8, True)
    expect("bad: blocks", len(bad_res["blocks"]), 2)
    expect("bad: block sizes", sorted(c for _, _, c in bad_res["blocks"]), [9, 9])
    expect("bad: lines", len(bad_res["lines"]), 2)
    expect("bad: garbage", len(bad_res["garbage"]), 8)
    expect("bad: exit", 1 if failing(bad_res, True) else 0, 1)
    expect("bad: no-garbage", len(collect(source_files([bad]), 8, False)["garbage"]), 0)
    expect("min 9: no block", len(collect(source_files([bad]), 9, True)["blocks"]), 0)

    # INVARIANT: a file on another drive is named by its own path, and a cross-mount scan never crashes.
    # MEASURED: a cloud runner checks out the tree on one drive and puts %TEMP% on another, where
    # os.path.relpath raises ValueError. A second writable drive is not guaranteed on a stand, so the
    # branch is provoked by replacing the call instead of by a real mount.
    real_relpath = os.path.relpath

    def on_another_mount(*_args, **_kwargs):
        raise ValueError("path is on mount 'D:', start on mount 'C:'")

    os.path.relpath = on_another_mount
    try:
        expect("other drive: rel_of keeps the path",
               rel_of("D:" + os.sep + os.path.join("work", "note.py")), "D:/work/note.py")
        names = [rel for _, rel in source_files([good])]
        kept = sorted(os.path.join(good, name).replace(os.sep, "/") for name in os.listdir(good))
        expect("other drive: every name kept", sorted(names), kept)
    finally:
        os.path.relpath = real_relpath

    unsupported = write_fixture(root, "notes.js", "// " + "x" * 130 + "\n")
    with contextlib.redirect_stdout(io.StringIO()) as quiet:
        expect("explicit .js", main([unsupported]), 2)
        expect("explicit missing", main([os.path.join(root, "absent.py")]), 2)
        expect("explicit good .py", main([os.path.join(good, "Good.py")]), 0)
    expect("refusal names the file", "notes.js" in quiet.getvalue(), True)

    failed = [c for c in checks if not c[1]]
    for name, ok, got, want in checks:
        print(f"{'PASS' if ok else 'FAIL'} {name}: got {got!r}, want {want!r}")
    print(f"SELF-TEST {'PASS' if not failed else 'FAIL'} {len(checks) - len(failed)}/{len(checks)}")
    return 0 if not failed else 1


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    min_len = 8
    if "--min" in argv:
        i = argv.index("--min")
        min_len = int(argv[i + 1])
        argv = argv[:i] + argv[i + 2:]
    with_garbage = "--no-garbage" not in argv
    argv = [a for a in argv if a != "--no-garbage"]
    if "--self-test" in argv:
        return self_test()
    roots = argv or ["src", "tests", "scripts"]

    try:
        res = collect(source_files(roots), min_len, with_garbage)
    except BadPath as exc:
        print(f"REFUSED: {exc}")
        return 2
    report(res, min_len, with_garbage)
    return 1 if failing(res, with_garbage) else 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
