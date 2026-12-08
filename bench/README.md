# bench - прогоны задач benchmark

Каталог корпуса benchmark: задачи (`tasks/`), результаты (`results/`) и прибор `scripts/bench-run.py`.
Правила, допуски и вердикты - `docs/decisions/bench.md`.

```
PY -I scripts/bench-run.py --self-test
PY -I scripts/bench-run.py --prepare korpus-3d --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --run korpus-3d --repeat 3 --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --summary
```

- `--occt-python` - интерпретатор окружения OCCT вне дерева продукта (`KOMPAS_MCP_OCCT_PYTHON`);
  нужен для сверки геометрии и сборки эталонных семейств.
- Копия сборки, профиль `benchmark`, каталоги прогонов и эталоны лежат вне репозитория:
  `%LOCALAPPDATA%\KompasMCP-bench` (переопределяется `--base` или `KOMPAS_MCP_BENCH_DIR`).
- `results/<ГГГГММДД>-<коммит>/<задача>/<повтор>/result.json` - по файлу на прогон;
  `summary.json` и `summary.md` - сводка каталога, порождаются прибором.
- Ключ DeepSeek берётся из `~/.dsh/.credentials.yaml` и уходит только в окружение дочернего `dsh`.
- Прогон идёт один за другим: КОМПАС один, второй прогон ждёт первого.
