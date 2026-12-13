# bench - прогоны задач benchmark

Каталог корпуса benchmark: задачи (`tasks/`), результаты (`results/`) и прибор `scripts/bench-run.py`.
Правила, допуски и вердикты - `docs/decisions/bench.md`.

```
PY -I scripts/bench-run.py --self-test
PY -I scripts/bench-run.py --prepare korpus-3d --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --prepare korpus-2d --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --prepare loop-pocket --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --run korpus-3d --repeat 3 --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --reference-run korpus-3d --occt-python <venv>\Scripts\python.exe
PY -I scripts/bench-run.py --summary
PY -I scripts/bench-run.py --backfill bench/results/<каталог>/<задача>/<повтор>
PY -I scripts/bench-run.py --rejudge bench/results/<каталог>/<задача>/<повтор>
PY -I scripts/bench-run.py --rejudge bench/results/<каталог>/<задача>/<повтор> --rejudge-copy
PY -I scripts/bench-audit.py bench/results/<каталог>/<задача>/<повтор>
```

## Как читать числа набора

- **Геометрическое совпадение (3D)** - объёмный IoU: `100*(Vr+Va-Vd)/(Vr+Va+Vd)`, где `Vr`/`Va` -
  объёмы эталона и результата, `Vd` - объём симметричной разности. Это НЕ вердикт: высокий IoU при
  проваленной инженерной проверке - законный случай (форма не та при совпавшем объёме). Измерить
  нельзя - `N/A` с кодом причины (`docs/decisions/bench.md#iou`), нулём ошибка не заменяется.
- **Оценка чертежа (2D)** - доля выполненных пунктов проверки чертежа; IoU у чертежа нет, и эти две
  величины не складываются в одно число.
- **Три статуса.** `status` - что было с исполнением (`completed`, `timeout`, `limit`,
  `infrastructure_error`, ...), `verdict` - инженерная проверка (`pass`/`fail`), `measurement` -
  измерено или `na:<код>`. Прогон без `status` читается по своему `verdict`, а `partial` - доля
  пунктов, а не вердикт (`docs/decisions/bench.md#methodology-v1`); рейтинг и страница «Модели ИИ» -
  `docs/decisions/bench.md#leaderboard`.
- **Одна зачётная попытка на пару «модель + задание».** Повтор - только при сбое не по вине модели;
  прерванная попытка остаётся в журнале со статусом и причиной. Рейтинг усредняет по задачам, а не
  по попыткам, поэтому задача с пятью повторами не весит больше задачи с одним.


- `--prepare` задачи замкнутого цикла строит чертёж НАШИМИ инструментами (импорт эталона, виды,
  размеры, ТТ, снимок) и кладёт растр в `tasks/<id>/inputs/drawing.png`; агент видит только его.
- `--reference-run` строит задачу её же сценарием (`task.json` `reference_script`) вместо агента: та же
  подготовка, тот же Хост, тот же судья и формат журнала. Результат лежит в
  `results/<день>-<коммит>/reference/<задача>/<повтор>/`, в `result.json` - `role: reference` и
  `agent` вида `script`; в долю успеха, счёт вердиктов и таблицу прогонов агента он не входит
  (`docs/decisions/bench.md#reference-run`).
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
- `--rejudge` пересуживает готовый прогон по его же выгрузке и пишет `result.json` (прежний вердикт
  остаётся в `rejudged`); `--rejudge-copy` пишет новое суждение в `rejudged.json` и НЕ трогает
  записанный `result.json` - сайт читает `rejudged.json` первым, поэтому правило, узнанное после
  прогона, меняет страницу, а не доказательство.
- Копия сборки, профиль `benchmark`, каталоги прогонов и эталоны лежат вне репозитория:
  `%LOCALAPPDATA%\KompasMCP-bench` (переопределяется `--base` или `KOMPAS_MCP_BENCH_DIR`).
- `results/<ГГГГММДД>-<коммит>/<задача>/<повтор>/result.json` - по файлу на прогон;
  `summary.json` и `summary.md` - сводка каталога, порождаются прибором.
- Ключ DeepSeek берётся из `~/.dsh/.credentials.yaml` и уходит только в окружение дочернего `dsh`.
- Прогон идёт один за другим: КОМПАС один, второй прогон ждёт первого.

## <a id="site"></a>Сайт benchmark: `bench-site.py`

Статический сайт задач и прогонов; устройство и решения - `docs/decisions/bench.md#site`.

```
PY -I scripts/bench-site.py --self-test
PY -I scripts/bench-site.py --out artifacts/bench-site --occt-python <venv>\Scripts\python.exe
```

- Числа страниц берутся только из `task.json` и `result.json` прогонов (кандидаты-дефекты - из
  `audit.json`, а `rejudged.json` читается раньше `result.json`); в шаблонах чисел нет,
  `--self-test` проверяет это правкой фикстуры.
- Задача публикуется при поле `publish` в её `task.json` (`source`, `license`, `order`) И при полях
  `direction`, `level`, `task_version`; `level` ниже `advanced` сборку останавливает. Задача без
  `publish` на сайт не попадает. Прогон публикуется всегда, когда есть `result.json`, вместе с `fail`.
- `--occt-python` обязателен: без окружения OCCT не собрать ни GLB, ни превью, и генератор
  отказывает. GLB собирает `scripts/bench-site-glb.py`, статические превью - 
  `scripts/bench-site-preview.py` (одна камера на задачу, по габариту эталона).
- Сборка пишет в ЧИСТЫЙ каталог: прежнее содержимое каталога вывода удаляется, поэтому страница или
  GLB снятой с публикации задачи в выводе не остаются.
- Каталог сайта - вне git (`artifacts/bench-site` по умолчанию), вместе с копиями входа и выхода
  прогонов.
- Просмотрщик - `@google/model-viewer` 4.1.0 с CDN `unpkg` (версия и `integrity` закреплены,
  лицензия Apache-2.0).
- Выкладывание на GitHub Pages - шаг наряда выпуска после «да» заказчика: сборка из закоммиченного
  дерева, содержимое каталога в ветку `gh-pages` с `.nojekyll`, включение Pages, проверка главной
  страницы, страницы `korpus-3d` и загрузки GLB по URL.


## <a id="selfbuild"></a>Образец «по листу без агента»: `examples/korpus-selfbuild`

Тот же корпус, построенный СКРИПТОМ через MCP: агента нет, инструменты, Хост и судья те же. Образец
показывает верхнюю границу того, что этот лист позволяет построить нашими инструментами, и служит
эталоном для самих приборов: `korpus-3d` и `korpus-2d` на нём проходят все проверки, кроме той,
что названа сведением.

- `kdrive.py` - драйвер: один Хост, каждый вызов пишется в `calls.jsonl` тем же форматом, что у
  прогона агента, поэтому `bench-audit.py` читает журнал образца без правок.
- `korpus_build.py <прогон> <хост>` - сборка 3D: `out/model.step` (с осями вращения) и
  `out/korpus.m3d`; `SAVE_STAGES=1` сохраняет `.m3d` после каждого шага, `STOP_AFTER=<шаг>` - до.
- `korpus_draw.py <прогон> <хост> <out/korpus.m3d>` - чертёж А2: вид сверху, разрезы А-А, Б-Б, В-В,
  числа листа, ТТ, основная надпись; `out/korpus.cdw` и `out/korpus.png`. MEASURED: виды строятся из
  документа КОМПАС (`.m3d`); на `model.step` ядро отвечает `GEOMETRY_FAILED` (`AddStandartViews`).
- `judge2d.py <прогон> <хост>` - судья чертежа (`bench-run.py` `verify_drawing`), пишет
  `verify-2d.json` рядом с прогоном.
- `solids_only.py`, `symdiff_probe.py`, `align_variants.py` - пробы, которыми разобраны три дефекта
  прибора сверки; каждая печатает число до и после и ничего не меняет в репозитории.

Каталог прогона и Хост - вне репозитория: прогон, например, в `<база>\selfbuild\<метка>`, Хост -
любой каталог копии Release-сборки с `KompasMcp.Host.exe` (прибор берёт `<база>\host\<штамп>`).
Сборка и чертёж идут в РАЗНЫЕ каталоги прогона: каждый скрипт пишет свой `facts.json` и свой
`calls.jsonl`, и общий каталог оставил бы от сборки только последний. Модель для чертежа копируется
в каталог чертежа: политика файлов Хоста пускает чтение только внутри записываемого корня, и путь
в соседний каталог отвечает `PATH_NOT_ALLOWED`.

```
<venv>\Scripts\python.exe -I bench\examples\korpus-selfbuild\korpus_build.py <база>\selfbuild\<метка>\build <хост>
copy <база>\selfbuild\<метка>\build\out\korpus.m3d <база>\selfbuild\<метка>\draw\korpus.m3d
<venv>\Scripts\python.exe -I bench\examples\korpus-selfbuild\korpus_draw.py <база>\selfbuild\<метка>\draw <хост> <база>\selfbuild\<метка>\draw\korpus.m3d
<venv>\Scripts\python.exe -I scripts\geom-verify.py --model <база>\selfbuild\<метка>\build\out\model.step ^
    --reference <база>\refs\korpus-3d\korpus_meh.step --tol 1.1 --align principal --samples 600
<venv>\Scripts\python.exe -I bench\examples\korpus-selfbuild\judge2d.py <база>\selfbuild\<метка>\draw <хост>
```

Сверка 3D меряет только твёрдые тела и считает булеву операцию до сетки; сколько не-тел отброшено,
называет строка `topology` и блоки `model`/`reference` отчёта (`docs/decisions/bench.md#judge`).

