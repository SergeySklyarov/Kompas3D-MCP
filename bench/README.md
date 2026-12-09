# bench - прогоны задач benchmark

Каталог корпуса benchmark: задачи (`tasks/`), результаты (`results/`) и прибор `scripts/bench-run.py`.
Правила, допуски и вердикты - `docs/decisions/bench.md`.

```
PY -I scripts/bench-run.py --self-test
PY -I scripts/bench-run.py --prepare korpus-3d --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --prepare korpus-2d --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --prepare loop-pocket --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --run korpus-3d --repeat 3 --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --summary
PY -I scripts/bench-run.py --backfill bench/results/<каталог>/<задача>/<повтор>
PY -I scripts/bench-run.py --rejudge bench/results/<каталог>/<задача>/<повтор>
PY -I scripts/bench-audit.py bench/results/<каталог>/<задача>/<повтор>
```

- `--prepare` задачи замкнутого цикла строит чертёж НАШИМИ инструментами (импорт эталона, виды,
  размеры, ТТ, снимок) и кладёт растр в `tasks/<id>/inputs/drawing.png`; агент видит только его.
- `--prepare korpus-2d` импортирует эталон в `.m3d` (`kompas_import_step` из миллиметрового
  перевыпуска) и кладёт его вне репозитория, в `<база>/prep/korpus-2d/`; прогон копирует файл в свой
  каталог. Такой вход назван в `task.json` полем `prepared`: в git его нет.
- `result.json` и сводка называют `agent.provider`/`agent.model`, прочитанные из журнала сеанса dsh;
  `--backfill` заполняет их у уже сделанных прогонов, `--rejudge` пересуживает готовый прогон по его
  же выгрузке (прежний вердикт остаётся в `rejudged`).
- сверка `korpus-2d` - чтение документа: лист, виды, масштаб, числа размеров, ТТ, основная надпись
  (`docs/decisions/bench.md#korpus-2d`).
- `calls.jsonl` рядом с `result.json` - полный журнал вызовов MCP (аргументы, ответ, время); его
  источник - журнал сеанса dsh. `audit.json` - разбор этого журнала на кандидатов-дефектов
  (`scripts/bench-audit.py`, проверки и границы - `docs/decisions/bench.md#audit`).
- `mcp-smoke.py --dump-calls <файл>` пишет журнал вызовов прибора приёмки в том же формате: им
  проверяется сам разбор на зелёном прогоне.

- `--occt-python` - интерпретатор окружения OCCT вне дерева продукта (`KOMPAS_MCP_OCCT_PYTHON`);
  нужен для сверки геометрии и сборки эталонных семейств.
- Копия сборки, профиль `benchmark`, каталоги прогонов и эталоны лежат вне репозитория:
  `%LOCALAPPDATA%\KompasMCP-bench` (переопределяется `--base` или `KOMPAS_MCP_BENCH_DIR`).
- `results/<ГГГГММДД>-<коммит>/<задача>/<повтор>/result.json` - по файлу на прогон;
  `summary.json` и `summary.md` - сводка каталога, порождаются прибором.
- Ключ DeepSeek берётся из `~/.dsh/.credentials.yaml` и уходит только в окружение дочернего `dsh`.
- Прогон идёт один за другим: КОМПАС один, второй прогон ждёт первого.
