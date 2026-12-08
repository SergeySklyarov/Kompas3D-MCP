"""Размер ответов инструментов по журналу Хоста: сколько символов читает модель и сколько читала бы.

  python scripts/answer-sizes.py --run-dir scratch/mcp-smoke/runs/<прогон> [--json <out.json>]
  python scripts/answer-sizes.py --log <host.jsonl> [--log ...] [--top 15]
  python scripts/answer-sizes.py --self-test

Строку размера Хост пишет на каждый ответ (сообщение `answer size`): `text_chars` - длина
текстового блока, `text_chars_escaped` - та же строка, записанная кодировщиком по умолчанию,
`image_bytes` - размер картинки (0, если её нет). Таблица - по инструменту и операции: число
вызовов, медиана и максимум `text_chars`, суммы обеих мер и доля выигрыша
(`1 - сумма text_chars / сумма text_chars_escaped`).

`--run-dir` читает все журналы Хоста каталога прогона (рекурсивно, `*host*.jsonl`). Прибор только
читает журналы: `--json` пишет итог туда, куда его назвали, и ничего больше не меняет.
History: docs/decisions/host.md#text-block-unescaped"""

from __future__ import annotations

import argparse
import glob
import json
import os
import statistics
import sys
import tempfile

for stream in (sys.stdout, sys.stderr):
    try:
        stream.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass

MESSAGE = "answer size"
COLUMNS = ("tool", "operation", "calls", "median", "max", "sum_text", "sum_escaped", "win")


def log_paths(run_dir):
    """Host logs of one run directory, in a stable order."""
    return sorted(glob.glob(os.path.join(run_dir, "**", "*host*.jsonl"), recursive=True))


def read_rows(paths):
    """`answer size` records of the named logs, and the number of lines that did not parse.

    INVARIANT: a broken line is counted, not silently dropped and not a crash: a log being written
    while the instrument reads it can end in half a line, and that is not a reason to measure nothing.
    """
    rows = []
    unparsed = 0
    for path in paths:
        with open(path, encoding="utf-8-sig", errors="replace") as handle:
            for line in handle:
                line = line.strip()
                if not line:
                    continue
                try:
                    record = json.loads(line)
                except ValueError:
                    unparsed += 1
                    continue
                if not isinstance(record, dict) or record.get("message") != MESSAGE:
                    continue
                text_chars = record.get("text_chars")
                escaped = record.get("text_chars_escaped")
                if not isinstance(text_chars, int) or not isinstance(escaped, int):
                    unparsed += 1
                    continue
                rows.append({
                    "tool": str(record.get("tool") or ""),
                    "operation": record.get("operation"),
                    "text_chars": text_chars,
                    "text_chars_escaped": escaped,
                    "image_bytes": record.get("image_bytes") or 0,
                })
    return rows, unparsed


def aggregate(rows):
    """One row per (tool, operation), sorted by the characters the model reads, biggest first."""
    groups = {}
    for row in rows:
        key = (row["tool"], row["operation"])
        group = groups.setdefault(key, {
            "tool": row["tool"], "operation": row["operation"], "calls": 0,
            "text": [], "sum_text": 0, "sum_escaped": 0, "image_bytes": 0,
        })
        group["calls"] += 1
        group["text"].append(row["text_chars"])
        group["sum_text"] += row["text_chars"]
        group["sum_escaped"] += row["text_chars_escaped"]
        group["image_bytes"] += row["image_bytes"]

    result = []
    for group in groups.values():
        escaped = group["sum_escaped"]
        result.append({
            "tool": group["tool"],
            "operation": group["operation"],
            "calls": group["calls"],
            "median": statistics.median(group["text"]),
            "max": max(group["text"]),
            "sum_text": group["sum_text"],
            "sum_escaped": escaped,
            "win": round(1 - group["sum_text"] / escaped, 4) if escaped else 0.0,
            "image_bytes": group["image_bytes"],
        })
    result.sort(key=lambda item: (-item["sum_text"], item["tool"], str(item["operation"])))
    return result


def totals(rows, groups):
    sum_text = sum(row["sum_text"] for row in groups)
    sum_escaped = sum(row["sum_escaped"] for row in groups)
    return {
        "calls": len(rows),
        "tools": len(groups),
        "sum_text": sum_text,
        "sum_escaped": sum_escaped,
        "win": round(1 - sum_text / sum_escaped, 4) if sum_escaped else 0.0,
        "image_bytes": sum(row["image_bytes"] for row in groups),
    }


def print_table(groups, total, top):
    print("{:<34} {:<34} {:>6} {:>8} {:>8} {:>10} {:>12} {:>7}".format(*COLUMNS))
    for group in groups[:top]:
        print("{:<34} {:<34} {:>6} {:>8.0f} {:>8} {:>10} {:>12} {:>6.1%}".format(
            group["tool"], group["operation"] or "", group["calls"], group["median"],
            group["max"], group["sum_text"], group["sum_escaped"], group["win"]))
    print("{:<34} {:<34} {:>6} {:>8} {:>8} {:>10} {:>12} {:>6.1%}".format(
        "ИТОГО", "", total["calls"], "", "", total["sum_text"], total["sum_escaped"], total["win"]))
    print(f"инструментов и операций: {total['tools']}; картинка: {total['image_bytes']} байт")


def summarize(paths, top=15, out=None):
    rows, unparsed = read_rows(paths)
    groups = aggregate(rows)
    total = totals(rows, groups)
    print(f"журналов: {len(paths)}; строк размера: {len(rows)}; не разобрано: {unparsed}")
    if not rows:
        raise SystemExit("в названных журналах нет строк 'answer size': нечего измерять")
    print_table(groups, total, top)
    payload = {"logs": paths, "rows": len(rows), "unparsed": unparsed,
               "totals": total, "by_tool": groups}
    if out:
        os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
        with open(out, "w", encoding="utf-8") as handle:
            json.dump(payload, handle, ensure_ascii=False, indent=1)
        print(f"json={out}")
    return payload


def self_test():
    lines = [
        {"message": "answer size", "tool": "kompas_health", "operation": None, "text_chars": 100,
         "text_chars_escaped": 200, "image_bytes": 0},
        {"message": "answer size", "tool": "kompas_health", "operation": None, "text_chars": 300,
         "text_chars_escaped": 600, "image_bytes": 0},
        {"message": "answer size", "tool": "kompas_run", "operation": "kompas_extrude",
         "text_chars": 1000, "text_chars_escaped": 1800, "image_bytes": 7},
        {"message": "tool call", "tool": "kompas_health", "text_chars": 1,
         "text_chars_escaped": 1},
    ]
    with tempfile.TemporaryDirectory() as folder:
        path = os.path.join(folder, "host.jsonl")
        with open(path, "w", encoding="utf-8") as handle:
            for line in lines:
                handle.write(json.dumps(line, ensure_ascii=False) + "\n")
            handle.write('{"message": "answer size", "tool": "broken"\n')
        rows, unparsed = read_rows([path])
    assert unparsed == 1, unparsed  # half a line is counted, an unrelated record is not
    assert len(rows) == 3, rows  # the `tool call` record is not a size record
    groups = aggregate(rows)
    assert groups[0]["tool"] == "kompas_run", groups  # sorted by what the model reads
    assert groups[0]["calls"] == 1 and groups[0]["max"] == 1000, groups[0]
    health = groups[1]
    assert health["median"] == 200 and health["max"] == 300 and health["calls"] == 2, health
    total = totals(rows, groups)
    assert total["calls"] == 3 and total["tools"] == 2, total
    assert total["sum_text"] == 1400 and total["sum_escaped"] == 2600, total
    assert abs(total["win"] - 0.4615) < 1e-4, total  # 1 - 1400/2600
    assert total["image_bytes"] == 7, total
    print("self-test: OK")


def main():
    parser = argparse.ArgumentParser(description="Размер ответов инструментов по журналу Хоста.")
    parser.add_argument("--log", action="append", default=[], help="журнал Хоста (можно повторять)")
    parser.add_argument("--run-dir", default=None, help="каталог прогона: все *host*.jsonl внутри")
    parser.add_argument("--top", type=int, default=15, help="сколько строк таблицы печатать")
    parser.add_argument("--json", default=None, help="записать итог в этот файл")
    parser.add_argument("--self-test", action="store_true", help="проверить прибор на встроенном образце")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return 0
    paths = list(args.log)
    if args.run_dir:
        paths += log_paths(args.run_dir)
    if not paths:
        parser.error("нужен --log или --run-dir")
    missing = [path for path in paths if not os.path.isfile(path)]
    if missing:
        raise SystemExit("нет журнала: " + ", ".join(missing))
    summarize(paths, args.top, args.json)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
