<h1 align="center">
  <a href="https://sergeysklyarov.github.io/Kompas3D-MCP/">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="docs/assets/logo/kompas3d-mcp-dark.svg">
      <img src="docs/assets/logo/kompas3d-mcp.svg" alt="Kompas3D MCP" width="420">
    </picture>
  </a>
</h1>

**MCP-сервер для КОМПАС-3D v24, v25 и Учебной редакции v24: ИИ-агент строит и проверяет настоящие детали и сборки, а сервер
отвечает тем, что измерил на модели, а не тем, что вызов «прошёл».**

[![Telegram: @kompas3d_mcp](https://img.shields.io/badge/Telegram-%40kompas3d__mcp-26A5E4?logo=telegram&logoColor=white)](https://t.me/kompas3d_mcp)
[![Benchmark](https://img.shields.io/badge/Benchmark-%D1%81%D0%B0%D0%B9%D1%82%20%D0%B7%D0%B0%D0%B4%D0%B0%D1%87-2f6f4f)](https://sergeysklyarov.github.io/Kompas3D-MCP/)
[![License: MIT OR Apache-2.0](https://img.shields.io/badge/license-MIT%20%2F%20Apache--2.0-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-lightgrey)
![KOMPAS-3D](https://img.shields.io/badge/%D0%9A%D0%9E%D0%9C%D0%9F%D0%90%D0%A1--3D-v24%2Fv25-0a5eb0)
![.NET](https://img.shields.io/badge/.NET-10-512bd4)
![MCP](https://img.shields.io/badge/MCP-stdio-black)

![Kompas3D MCP: чертёж бутылки, построение агентом в КОМПАС-3D и готовая модель](docs/assets/kompas3d-mcp-readme-1440.jpg)

Подключите сервер к ИИ-агенту (Codex, Claude или другому MCP-клиенту), и агент будет работать в
вашем КОМПАС-3D: строить детали по чертежу, править их, собирать сборки, выпускать чертежи и
выгружать STEP и DXF. После каждого шага сервер перечитывает модель и сообщает, что именно
подтверждено измерением.

> **Новые версии - в Telegram-канале [@kompas3d_mcp](https://t.me/kompas3d_mcp).** Чтобы обновиться,
> попросите своего ИИ-агента «обнови KompasMCP до последней версии».

> *English summary.* KompasMCP 0.25.1 is an MCP server that lets an AI agent drive a real, licensed
> KOMPAS-3D v24 or v25, or the Study edition of v24 (x64): parts, sketches, features (including
> operation patterns by points and by table, a full fillet, a variable-radius fillet, a round pipe
> element, and removing selected bodies of a part while construction features stay in place),
> assemblies and mates (including component patterns, a component pattern by sample and
> nested components),
> a bill of materials with CSV/JSON export, component properties, native model specification rows
> (create, edit, delete) and specification documents (`.spw`: create from scratch, read, and create,
> edit or delete their rows together with extra columns such as format, note and mass), drawings,
> sheet metal, direct face
> editing (move, delete, restore), stiffening ribs, counterbored, countersunk, spherical-bottom and
> conical holes, STEP/DXF/IGES export, visibility control (a model snapshot without auxiliary
> geometry, plus hiding and showing an assembly instance or a body) and colour and optical properties
> (diffuse, specularity, shininess, transparency, emission) of a model, a body or an assembly
> instance. A checkpoint saves a copy of a model file and restores it - a part or a drawing as a
> file, an assembly together with the files of its components - and checkpoints are listed with their
> limit and cost. A selection reference needs no body address: the resolver takes the only body of the
> document, takes the document from the reference itself and answers `NO_MATCH` with the body make-up
> instead of an empty list. A specification document (`.spw`) is linked to an assembly or a drawing, a
> drawing sheet
> format is set, changed and read back, and a name-overlap check lists captions that collide on the
> sheet. Dimensions default to the outside of the view contour; the server reads the geometry
> contour, reports caption-over-geometry and dimension-line-inside-contour findings separately,
> offers local views, broken sections, view rotation, dimension text and tolerances, angular
> dimensions and drawing symbols, and a mirror pattern plane can be a base plane, a reference
> plane or flat face, or a point and normal. On KOMPAS-3D v25 it also reads
> thread designation and standard, thread limit points, an arbitrary dimension text and the stamp
> table gabarits. The Study edition of v24 is found through the registered COM server: the process
> name is read from `LocalServer32` (`kStudy.exe`), so attach, launch and attach by PID work, and
> diagnostics name the process searched for and its source; the journal directory is created before
> the first write. Removing bodies is a tree operation: the selected bodies disappear, the other
> bodies keep their volume and bounds, and deleting the operation returns the removed bodies. Removing
> a boolean result body succeeds after rebuild while the read-back reference of its base body is
> reported in `verification.unverified_aspects` (`operation_set_renumbered`). A
> fillet is retried once after an honest refusal, with a measured proof that the model was restored,
> and the answer names both attempts; an ordinary fillet and both chamfer kinds get the same single
> retry with a per-body proof (`fillet_retry` / `chamfer_retry` on success, `*_retry_not_restored` when
> the restore is not proven). A feature reference from construction, `kompas_get_feature`
> and `kompas_list_features` is one live identity; the `family` of a base extrusion is now
> `boss_extrusion`. A geometry reference is stable within a revision: repeated reads of auxiliary
> geometry and of edges or faces return the same id, and a mutation revokes it as stale; an edge
> arc reports its radius and `radius_range_mm` filters arcs by it. Every tool publishes an
> `outputSchema`; output schemas declare live result fields. Invalid arguments suggest the nearest
> allowed names without substituting them, stale
> references report their kind and revisions, a cold capabilities call answers without a Worker, a
> Worker start failure names its cause, and read-completeness checks always state what was expected.
> Each mutating call reports a measured
> verification level, is journaled for safe retries and is confined to configured disk roots. No
> arbitrary code execution. Dual-licensed MIT / Apache-2.0. Documentation is in Russian. Release
> announcements: [Telegram @kompas3d_mcp](https://t.me/kompas3d_mcp). A benchmark site
> ([sergeysklyarov.github.io/Kompas3D-MCP](https://sergeysklyarov.github.io/Kompas3D-MCP/)) shows
> each AI model’s best work on real CAD tasks, including the drawing-to-3D Tsilindr and Opora tasks.
> Inspect
> the part or sheet next to the input, see which dimensions or surfaces differ, and download the
> drawings and models.

## Быстрая установка

Нужны Windows x64, установленный и лицензированный **КОМПАС-3D v24 или v25 x64** и **.NET 10 Runtime x64**.
Скопируйте ИИ-агенту, в котором работаете (Codex, Claude Code, Antigravity или любой другой
MCP-клиент), одну фразу - он сам разберётся, как подключить сервер к себе: скачает пакет из Releases,
сверит контрольную сумму, создаст конфигурацию и зарегистрирует сервер. Той же фразой выполняется
обновление. Разрешите ему скачивание и запуск установщика, когда он спросит.

```text
https://github.com/SergeySklyarov/Kompas3D-MCP
Установи или обнови до последней версии KompasMCP из этого репозитория и подключи его к себе на этой Windows-машине; инструкции - в docs/operator-guide/; проверь зависимости, checksum и доступность инструментов; мои модели не изменяй.
```

После установки перезапустите клиент и в новом чате попросите «вызови kompas_health и
kompas_capabilities»: сервер ответит версией и списком инструментов. Подробно:
[Codex](docs/operator-guide/codex-setup.md), [Claude](docs/operator-guide/claude-setup.md),
[Antigravity](docs/operator-guide/antigravity-setup.md),
[другой MCP-клиент и ручная установка](docs/operator-guide/install.md),
[сборка из исходников](docs/operator-guide/build.md).

## Пример: деталь по чертежу, собранная агентом

Агенту дают чертёж и задачу, и он строит деталь сам, вызовами инструментов этого сервера. Каждый
шаг сервер подтверждает измерением.

![Model Mania 2021: чертёж задания, дерево построения в КОМПАС-3D и два ракурса модели](docs/assets/model-mania-2021-readme-collage.jpg)

*Слева чертёж задания конкурса **Model Mania 2021** (SOLIDWORKS; права на чертёж принадлежат
SOLIDWORKS). В центре дерево построения в КОМПАС-3D, которое агент (**ChatGPT 6.0 Astra, режим
размышлений Low**) собрал сам, и модель; справа та же деталь с обратной стороны.*

## Что умеет

- **Отказ подсказывает допустимое имя.** Опечатка в имени поля, режима, переменной, параметра или
  инструмента шага сценария получает `did_you_mean` (1-3 ближайших допустимых) и машинный список
  `allowed`/`allowed_fields`; сервер ничего не подставляет. Для 11 опасных перечислений подсказки
  значения нет - только список. Устаревшая ссылка называет вид и обе ревизии, неизвестное имя
  переменной - `available_names`.
- **Среда и ответы честные.** Без запущенного Worker `kompas_capabilities` отвечает по тому же
  контракту; ранний выход Worker даёт `WORKER_START_FAILED` с причиной, а `kompas_health` -
  `worker_start_failure`. Проверки полноты чтения всегда называют `expected`, а проверка строк
  вида судит только строки: непрочитанное поле вида остаётся в `unverified_aspects` и проваливает
  свою проверку. Схемы ответа объявляют живые поля `result` (70 операций).
- **Ссылки на геометрию устойчивы.** Вспомогательная геометрия и рёбра/грани получают одну живую
  ссылку на объект в ревизии: повторное чтение возвращает тот же идентификатор, а после мутации
  прежняя ссылка отвергается `STALE_REFERENCE`.
- **Ребро-дуга называет радиус.** `radius_mm` читается по документированному маршруту, а
  `radius_range_mm` отбирает дуги по радиусу; если радиус не прочитан, ответ говорит об этом и не
  пропускает дугу молча.
- **Массивы говорят об исходном объекте.** Описания кругового и сетчатого массивов называют, что
  исходный объект остаётся, экземпляр на 0° совпадает с ним и число позиций включает исходное
  положение.
- **Массивы операций детали.** `kompas_pattern_points` копирует операции по модельным точкам или
  эскизу, `kompas_pattern_table` - по строкам текстового файла из разрешённого корня (файл
  разбирается до обращения к КОМПАС, ошибка называет строку); сборка копирует компоненты по
  образцу массива (`kompas_pattern_derived`). Отказ до изменения модели называет причину, отказ
  после создания признака - признак, ревизию и остаток.
- **Удаление тел детали.** `kompas_remove_body` убирает выбранные тела операцией дерева:
  построения остаются, прочие тела сохраняют объём и габарит. Набор той же операции меняется
  `kompas_update_feature`, удаление операции возвращает тела, `kompas_get_feature` читает семейство
  `remove_body`. Все тела детали и уже удалённое тело в новом наборе отвергаются; без
  `confirm_dependents` отказ перечисляет кандидатов по дереву (перечень осматривает все признаки после
  источника удаляемого тела и может содержать лишние кандидаты без собственного тела). У тела -
  результата булевой операции `DeletingObjects` после перестроения отдаёт ссылку базового тела, а не
  результата (измерено на v24 и v25): ответ успешен, расхождение названо в
  `verification.unverified_aspects` (`operation_set_renumbered`). На v24 применённая операция
  называет `object_error=54` при верном результате.
- **Скругление и фаски с повторной попыткой.** Обычное скругление и обе фаски (по двум катетам и по
  углу) после честного отказа удаляют признак, доказывают возврат модели по каждому телу (объём и
  число граней), заново находят рёбра и строят вторую попытку; ответ называет обе. При успехе второй -
  предупреждение `fillet_retry` или `chamfer_retry`, при отказе - обе попытки и снимок, при
  неподтверждённом возврате - `*_retry_not_restored` с `partial_effects=true` и без второй попытки.
  Ложного успеха нет.
- **Живая ссылка на признак.** Построение, `kompas_get_feature` и `kompas_list_features` дают одну
  ссылку на признак; правка и перестроение её не меняют, удаление гасит. У базового выдавливания
  `family` теперь `boss_extrusion` (было `base_extrusion`).
- **Полное скругление, переменный радиус и труба.** Полное скругление убирает центральную грань и
  подтверждается прилеганием новой грани к трём запрошенным плоскостям; переменный радиус меняется
  вдоль одного ребра, концы сверяются с допуском 5% (не меньше 0,2 мм); круглый трубчатый элемент
  строится по эскизу или прямому ребру, правятся диаметры. Отказ называет оставленный в дереве
  признак.
- **Контрольные точки.** Копия файла модели снимается перед рискованной правкой и возвращается
  обратно: деталь и чертёж - файлом, сборка - вместе с файлами компонентов. Точки перечисляются,
  лимит и цена записи названы в ответе; несохранённый документ не копируется молча, путь вне
  разрешённого корня отвергается, а испорченная точка не восстанавливается наполовину.
- **Учебная редакция v24.** Имя процесса КОМПАС берётся из `LocalServer32` зарегистрированного
  COM-сервера, а не из литерала, поэтому attach, launch и attach по PID работают с `kStudy.exe`;
  диагностика называет искомое имя процесса и его источник. Каталог журнала создаётся до первой
  записи, так что `JOURNAL_UNAVAILABLE` на первом запуске не возникает.
- **Адресация по смыслу.** Ссылку на грань или ребро можно получить без адреса тела: резолвер берёт
  единственное тело документа и документ из самой ссылки, а если подходящего нет - честно отвечает
  `NO_MATCH` с составом тела вместо пустого списка.
- **Детали.** Эскизы, выдавливание, вращение, по траектории и по сечениям, оболочка, скругления,
  фаски, отверстия, резьба, уклоны, булевы операции, массивы; прямоугольник эскиза задаётся углом
  или центром (`center_mm`).
- **Зеркальный массив по плоскости.** Плоскость симметрии задаётся базовой плоскостью со смещением,
  ссылкой на вспомогательную плоскость или плоскую грань либо точкой с нормалью; если массив не
  удалось создать после построенной вспомогательной плоскости, отказ называет её ссылкой, а не
  молчит.
- **Правка, а не пересоздание.** Параметры существующего признака читаются и меняются на месте;
  признак можно подавить, восстановить или удалить.
- **Прямая правка граней.** Грани тела сдвигаются вдоль своей нормали, удаляются в двух режимах и
  восстанавливаются поверхностью по грани, без правки дерева построения.
- **Рёбра жёсткости и отверстия.** Ребро по разомкнутой цепочке эскиза с односторонней или
  симметричной толщиной и уклоном; отверстия с цековкой, зенковкой, сферическим дном, конусом
  насквозь и выточкой с зенковкой.
- **Сборки.** Вставка, замена и размещение компонентов, включая компонент внутри подсборки;
  массивы компонентов по сетке, окружности и кривой; сопряжения, включая «симметрию» и «зависимое
  положение»; разнесённый вид, сечения, проверка пересечений и зазоров.
- **Состав изделия (BOM) и спецификации.** Сводная ведомость сборки с деревом и количествами, её
  выгрузка в CSV и JSON, свойства компонента по ссылке; чтение родной спецификации модели и
  документа-спецификации `.spw`, создание документа-спецификации с нуля (`kompas_create_document`,
  `kind=specification`), создание, правка и удаление строки спецификации модели и строки
  документа-спецификации с дополнительными колонками (формат, зона, примечание, масса и др.).
  Документ-спецификация подключается к сборке или чертежу связью с пересчётом позиций или без него.
- **Листовой металл.** Листовое тело, сгибы, отверстия и вырезы, развёртка и её выгрузка в DXF.
- **Чертежи.** Ассоциативные виды (в том числе виды сборки по её сохранённой модели), разрезы, в том
  числе ломаные, местный вид или вырыв, поворот вида, размеры с текстом и допуском - линейные,
  радиальные, диаметральные и угловые, - обозначения шероховатости, базы и допуска формы, основная
  надпись, технические требования, которые вписываются в свободное место листа, экспорт в DXF/DWG.
  Формат листа задаётся при создании, меняется и читается обратно; размер по умолчанию выносится за
  контур вида (линейный и радиальный), а сервер сам читает контур геометрии и отдельно называет
  надпись на геометрии и размерную линию внутри контура. Наложения надписей лист называет сам, а
  постановка размера предупреждает о наложении, не отказывая. Правка, которая не применилась, - отказ
  с названным выходом, а перестроение называет виды, которые сдвинулись.
- **Видимость.** Снимок модели без вспомогательной геометрии (общий флаг документа возвращается после
  снимка, в том числе при отказе) и адресное скрытие или показ экземпляра сборки либо тела детали;
  признак `hidden` читается. Скрытие - не удаление: состав и объём не меняются.
- **Цвет и оптика.** Цвет, прозрачность, диффузия, зеркальность, блеск и излучение модели, тела детали
  или экземпляра сборки: чтение и запись только переданных полей, ответ - наблюдение после повторного
  чтения. Значения переживают сохранение и повторное открытие, режим `use_color` читается.
- **Только на КОМПАС-3D v25.** Обозначение и стандарт резьбы, её предельные точки, произвольный текст
  размера и габариты таблиц штампа читаются на v25; на v24 поля пусты, а причина названа.
- **Переменные и материал.** Внешние переменные и привязка к ним параметров; материал, плотность и
  масса.
- **Измерение и обмен.** Габарит, объём, центр масс, грани и рёбра; экспорт и импорт STEP, экспорт
  IGES и STL (с измеренным шагом сетки и честным уровнем проверки), выгрузка контура плоской детали
  в DXF, снимок модели картинкой прямо в чат.
- **Долгий замер не теряется.** Зазор и проверка пересечений могут считаться в ядре минутами: если
  клиент не дождётся ответа, посчитанное число остаётся в памяти Хоста и забирается по `request_id`
  (`kompas_operation_status`) - с названным возрастом и признаком `stale`.

![Дашборд прогресса профиля mechanical-core-v1, снимок 23.09.2026](docs/assets/dashboard-20260923.png)

*Дашборд приёмки по профилю `mechanical-core-v1`, снимок 23.09.2026: каждый режим инструмента
подтверждается живым прогоном. Числа на картинке - состояние на дату снимка, и от действующих они
отстают; действующие числа - в [состоянии и планах](docs/project-status.md).*

Приёмка выпуска 0.25.1: полные прогоны `--all` на файлах поставки на v24 и v25 - без FAIL (PASS 2675 /
NAMED 9 / UNKNOWN 3 / FAIL 0 и PASS 2675 / NAMED 10 / UNKNOWN 3 / FAIL 0); клиентская приёмка
`dsh web` - `ACCEPTED`: 6 строк PASS, одна строка с ошибкой в тексте ожидания сохранена как FAIL и
повторена с верным числом (отдельная строка - PASS); паспорт - `PASS`, `fully_ready=true`. Итог и
числа - в [состоянии и планах](docs/project-status.md).

Чего пока нет и что в работе: [состояние и планы](docs/project-status.md).

## Benchmark

На [сайте benchmark](https://sergeysklyarov.github.io/Kompas3D-MCP/) можно посмотреть, как ИИ с
KompasMCP строит корпус по чертежу, воспроизводит лист по образцу, оформляет чертёж по 3D-модели,
строит модель «Цилиндра» по чертежу и опору Model Mania December 2026. Выберите задачу и модель ИИ.
Рядом с заданием откроется её
лучшая работа. Деталь можно повернуть, чертёж увеличить, а в разборе увидеть расхождения и допуски.
Чертежи доступны в PDF и JPEG, детали в форматах КОМПАС и STEP.

## Почему ему можно доверять

Каждая операция возвращает измеренный уровень проверки и список того, что проверить не удалось.
Уровень не завышается: например, экспорт STL отвечает `structure_checked` и говорит, что точность
триангуляции ядру не передаётся, а локальный профиль сетки сервер не проверяет.
Повтор операции не применяет её дважды, устаревшие ссылки отвергаются, а не указывают на чужой
объект. Сервер пишет только в разрешённые каталоги, не выполняет произвольный код и пользуется
только документированным API КОМПАС. Подробно: [как устроено](docs/how-it-works.md).

## Документация

[Карта документации](docs/INDEX.md) · [инструменты](docs/TOOLS.md) ·
[состояние и планы](docs/project-status.md) · [как устроено](docs/how-it-works.md) ·
[обзор проекта](KOMPAS3D_MCP.md)

## Лицензия

[MIT](LICENSE-MIT) или [Apache-2.0](LICENSE-APACHE) на выбор получателя ([LICENSE](LICENSE)).
КОМПАС-3D является продуктом АСКОН и в репозиторий не входит; для работы нужна собственная лицензия.

<sub>ChatGPT и Codex являются товарными знаками OpenAI, Claude - товарным знаком Anthropic,
Antigravity - товарным знаком Google. Проект не связан с OpenAI, Anthropic и Google и не одобрен ими.</sub>
