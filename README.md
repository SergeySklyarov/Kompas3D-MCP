<h1 align="center">
  <a href="https://sergeysklyarov.github.io/Kompas3D-MCP/">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="docs/assets/logo/kompas3d-mcp-dark.svg">
      <img src="docs/assets/logo/kompas3d-mcp.svg" alt="Kompas3D MCP" width="420">
    </picture>
  </a>
</h1>

**MCP-сервер для КОМПАС-3D v24 и v25: ИИ-агент строит и проверяет настоящие детали и сборки, а сервер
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

> *English summary.* An MCP server that lets an AI agent drive a real, licensed KOMPAS-3D v24 or v25 (x64):
> parts, sketches, features, assemblies and mates (including component patterns and nested components),
> a bill of materials with CSV/JSON export, component properties, native model specification rows
> (create, edit, delete) and specification documents (`.spw`: read, and create, edit or delete their
> rows together with extra columns such as format, note and mass), drawings, sheet metal, direct face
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
> sheet. On KOMPAS-3D v25 it also reads
> thread designation and standard, thread limit points, an arbitrary dimension text and the stamp
> table gabarits. Every tool publishes an `outputSchema`. Each mutating call reports a measured
> verification level, is journaled for safe retries and is confined to configured disk roots. No
> arbitrary code execution. Dual-licensed MIT / Apache-2.0. Documentation is in Russian. Release
> announcements: [Telegram @kompas3d_mcp](https://t.me/kompas3d_mcp). A benchmark site
> ([sergeysklyarov.github.io/Kompas3D-MCP](https://sergeysklyarov.github.io/Kompas3D-MCP/)) shows
> tasks that are real drawings: an AI agent may build the model or the drawing only with these
> tools, and an instrument - not the agent's own words - judges the result. The site also carries a
> model leaderboard built from scored runs: a place is given only when the coverage is complete and
> comparable, otherwise the page says so.

## Быстрая установка

Нужны Windows x64, установленный и лицензированный **КОМПАС-3D v24 или v25 x64** и **.NET 10 Runtime x64**.
Скопируйте агенту одну фразу - он сам скачает пакет из Releases, сверит контрольную сумму, создаст
конфигурацию и подключит сервер. Разрешите ему скачивание и запуск установщика, когда он спросит.

<p>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/openai-blossom-white-tight.svg">
    <img src="docs/assets/openai-blossom-black-tight.svg" alt="Логотип OpenAI" height="40" align="absmiddle">
  </picture>
  &nbsp;&nbsp;<b><a href="https://developers.openai.com/codex">ChatGPT Codex</a></b>
</p>

```text
https://github.com/SergeySklyarov/Kompas3D-MCP
Установи и подключи последнюю принятую версию KompasMCP из этого репозитория на этой Windows-машине по инструкции docs/operator-guide/codex-setup.md; проверь зависимости, checksum и доступность инструментов; мои модели не изменяй.
```

<p>
  <img src="docs/assets/claude-spark-clay.svg" alt="Логотип Claude" height="40" align="absmiddle">
  &nbsp;&nbsp;<b><a href="https://code.claude.com">Claude Code</a></b>
</p>

```text
https://github.com/SergeySklyarov/Kompas3D-MCP
Установи и подключи последнюю принятую версию KompasMCP из этого репозитория на этой Windows-машине по инструкции docs/operator-guide/claude-setup.md; проверь зависимости, checksum и доступность инструментов; мои модели не изменяй.
```

<p>
  <b>Google Antigravity</b>
</p>

```text
https://github.com/SergeySklyarov/Kompas3D-MCP
Установи и подключи последнюю принятую версию KompasMCP из этого репозитория на этой Windows-машине по инструкции docs/operator-guide/antigravity-setup.md; проверь зависимости, checksum и доступность инструментов; мои модели не изменяй.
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

- **Контрольные точки.** Копия файла модели снимается перед рискованной правкой и возвращается
  обратно: деталь и чертёж - файлом, сборка - вместе с файлами компонентов. Точки перечисляются,
  лимит и цена записи названы в ответе; несохранённый документ не копируется молча, путь вне
  разрешённого корня отвергается, а испорченная точка не восстанавливается наполовину.
- **Адресация по смыслу.** Ссылку на грань или ребро можно получить без адреса тела: резолвер берёт
  единственное тело документа и документ из самой ссылки, а если подходящего нет - честно отвечает
  `NO_MATCH` с составом тела вместо пустого списка.
- **Детали.** Эскизы, выдавливание, вращение, по траектории и по сечениям, оболочка, скругления,
  фаски, отверстия, резьба, уклоны, булевы операции, массивы.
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
  документа-спецификации `.spw`, создание, правка и удаление строки спецификации модели и строки
  документа-спецификации с дополнительными колонками (формат, зона, примечание, масса и др.).
  Документ-спецификация подключается к сборке или чертежу связью с пересчётом позиций или без него.
- **Листовой металл.** Листовое тело, сгибы, отверстия и вырезы, развёртка и её выгрузка в DXF.
- **Чертежи.** Ассоциативные виды (в том числе виды сборки по её сохранённой модели), разрезы,
  размеры (у диаметрального ответ называет и число на чертеже, и угол надписи), основная надпись,
  технические требования, которые вписываются в свободное место листа, экспорт в DXF/DWG. Формат
  листа задаётся при создании, меняется и читается обратно; наложения надписей лист называет сам, а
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

Чего пока нет и что в работе: [состояние и планы](docs/project-status.md).

## Benchmark

[Сайт benchmark](https://sergeysklyarov.github.io/Kompas3D-MCP/) - задачи, которые проверяют не слова
агента, а модель. Задача начинается с настоящего чертежа; ИИ-агент видит лист и строит модель или
чертёж ТОЛЬКО инструментами KompasMCP, а результат судит прибор - сверка геометрии с эталоном и
чтение выпущенного чертежа. Числа сайта берутся из файлов прогонов, а не правятся руками; неудачные
прогоны видны наравне с удачными, потому что сайт существует и для них. У каждой задачи на странице
есть вход, 3D-просмотр эталона и модели агента и журнал вызовов MCP. Первой страницей - «Корпус».
Там же рейтинг моделей: он собирается по методике из зачётных прогонов, а место даётся только при
полном сопоставимом покрытии - иначе страница честно говорит, что сопоставимых результатов
недостаточно.

Текущий выпуск - **0.20.0**: 142 операции, 14 прямых инструментов, 24 профиля приёмки, режимов
**151/151** и зависимостей **82/82**, открытых нет. Одна поставка работает с КОМПАС-3D **v24 и v25**, а
ответ сервера называет версию, с которой он работает. Кроме архива сервер поставляется пакетом `.mcpb`
для официального каталога MCP, а в файлах выпуска лежит SBOM (CycloneDX 1.6). Заметки выпуска:
[distribution/v0.20.0.md](docs/distribution/v0.20.0.md).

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

<sub>ChatGPT, Codex и логотип OpenAI являются товарными знаками OpenAI; Claude и логотип Claude -
товарными знаками Anthropic. Проект не связан с OpenAI и Anthropic и не одобрен ими.</sub>
