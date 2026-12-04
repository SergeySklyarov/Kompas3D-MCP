# Что здесь лежит

[На главную](../README.md)

## Главные документы

| Где | Что |
|---|---|
| [`KOMPAS3D_MCP.md`](../KOMPAS3D_MCP.md) | обзор проекта и границы возможностей |
| [`how-it-works.md`](how-it-works.md) | как устроен сервер и почему ему можно доверять модель |
| [`project-status.md`](project-status.md) | текущий выпуск, профили, приёмка, чего пока нет |
| [`STATUS.md`](STATUS.md) | журнал состояния, измеренные числа, известные отказы |
| [`TOOLS.md`](TOOLS.md) | все инструменты сервера таблицей |
| [`01_TECHNICAL_SPEC.md`](01_TECHNICAL_SPEC.md) | техническое задание и архитектура |
| [`02_TOOL_CONTRACTS.md`](02_TOOL_CONTRACTS.md) | контракты инструментов и данных |
| [`03_ACCEPTANCE_PLAN.md`](03_ACCEPTANCE_PLAN.md) | приёмочные испытания |
| [`04_KOMPAS_API_NOTES.md`](04_KOMPAS_API_NOTES.md) | опыт работы с API КОМПАС |
| [`API_COMPLIANCE.md`](API_COMPLIANCE.md) | сверка вызовов API с официальной справкой |
| [`operator-guide/`](operator-guide/) | сборка, установка, конфигурация, диагностика, откат |
| [`restore-environment.md`](restore-environment.md) | ошибка NuGet `path1` в окружении агента и как её обойти |
| [`AGENTS.md`](../AGENTS.md) | правила ведения репозитория |

**Что не входит в репозиторий.** Доказательства прогонов и приёмки, собранные поставки, рабочие
данные, модели заказчика и локальные конфигурации в публикацию не входят. Документы называют их по
имени: это указание на доказательство, которое читатель воспроизводит опубликованными приборами из
`scripts/` на своей установке КОМПАС. Полный перечень: [обзор](../KOMPAS3D_MCP.md), раздел «Что
намеренно не входит в публичный репозиторий». Набор публикации проверяет страж
[`verify-publish-set.py`](../scripts/verify-publish-set.py).

## Актуальный план

Текущее состояние, что считается сделанным и какие обязательные действия открыты -
[docs/STATUS.md](STATUS.md), раздел «Текущее состояние». План практического выпуска -
[implementation-plan.md](../coverage/solid-v24/implementation-plan.md): выбранные режимы семейств,
общие зависимости, проверки и отложенные возможности.

Ни изменение плана, ни запись в журнале сами по себе не повышают статусы возможностей в каталоге
или матрице.

Первичный вход - [README.md](../README.md) (что это и как подключить), техническое задание -
[01_TECHNICAL_SPEC.md](01_TECHNICAL_SPEC.md). Этот файл - указатель на **результаты работ**, чтобы
не искать их по дереву.

## Состояние и доказательства

Доказательства наряда - `docs/acceptance/` и сырые выгрузки - в публичный набор не входят (см.
[KOMPAS3D_MCP.md](../KOMPAS3D_MCP.md), раздел «Что намеренно не входит в публичный репозиторий»).
Строки таблицы, которые на них указывают, оставлены **названиями без ссылок**: адрес назван, чтобы
запись читалась, но открывать его в публичном репозитории нечем.

| Документ | Что это |
|---|---|
| [docs/TOOLS.md](TOOLS.md) | все инструменты сервера таблицей (генерируется из реестра) |
| [docs/STATUS.md](STATUS.md) | что реально работает и проверено, что реализовано без проверки, чего нет |
| [docs/status/TECH_DEBT.md](status/TECH_DEBT.md) | реестр технического долга: что, почему не блокирует, решение заказчика, ссылка на запись журнала |
| [docs/status/journal-2026-10.md](status/journal-2026-10.md) | журнал 10.2026 до цикла выпуска 0.6.0, дословно, новые сверху |
| [docs/status/journal-2026-09.md](status/journal-2026-09.md) | журнал 09.2026 и исходная карта от 10.09.2026, дословно |
| `docs/acceptance/INDEX.md` | реестр приёмочных прогонов PASS/FAIL/SKIPPED/BLOCKED - доказательство наряда, не публикуется |
| `docs/acceptance/p0/p0-probe-report.md` | P0: отчёт технического исследования (генерируется) - не публикуется |
| `docs/acceptance/p2/p2-probe-report.md` | P2: отчёт измерения COM-маршрутов на живом КОМПАС (генерируется) - не публикуется |
| [../coverage/solid-v24/catalog.json](../coverage/solid-v24/catalog.json) | P6.0: каталог операций, режимов и источников (машинный, первоисточник) |
| [../coverage/solid-v24/matrix.md](../coverage/solid-v24/matrix.md) | P6.0: матрица поддержки - порождена из `matrix.json`, вручную не правится |
| [docs/adr/ADR-001-runtime-com-session.md](adr/ADR-001-runtime-com-session.md) | runtime, разрядность, COM-адаптер, привязка сеанса |
| [docs/adr/ADR-002-p2-feature-tools.md](adr/ADR-002-p2-feature-tools.md) | группировка инструментов P2, маршрут правки признака, граница между эталоном G02 и семейством SM-07 |
| [docs/adr/ADR-003-api7-research-probe.md](adr/ADR-003-api7-research-probe.md) | рамка изолированной пробы API7: область исключения, граница «один владелец сеанса и одна STA-очередь», программа и критерии |
| [docs/compatibility/kompas-api5-metadata.json](compatibility/kompas-api5-metadata.json) | выгрузка сигнатур и enum-ов API5 с машины заказчика |
| [docs/research/api5-semantics-from-tlb.md](research/api5-semantics-from-tlb.md) | отфильтрованная семантика API с указанием, что подтверждено прогоном |
| `docs/research/api5-semantics-agent-report.raw.md` | сырой разбор TLB/SDK: входной материал, не подтверждённый факт - в публичный набор не входит |
| [docs/operator-guide/](operator-guide/) | сборка, установка, конфигурация MCP, диагностика, откат |
| [docs/operator-guide/codex-setup.md](operator-guide/codex-setup.md) | установка готового выпуска и подключение к Codex по ссылке на репозиторий |
| [docs/operator-guide/claude-setup.md](operator-guide/claude-setup.md) | установка готового выпуска и подключение к Claude Code и Claude Desktop |
| [docs/operator-guide/antigravity-setup.md](operator-guide/antigravity-setup.md) | установка готового выпуска и подключение к Google Antigravity (приложение, CLI, IDE) |
| [docs/distribution/](distribution/) | заметки выпуска, инструкция в архиве пакета, лицензии зависимостей |

## Пакеты выпуска

| Где | Что |
|---|---|
| [`packaging/mcpb/manifest.json`](../packaging/mcpb/manifest.json) | шаблон манифеста `.mcpb`; версию подставляет [`scripts/package-release.py`](../scripts/package-release.py) |
| [`packaging/registry/server.json`](../packaging/registry/server.json) | шаблон записи каталога MCP; адрес файла в релизе, версию и SHA-256 подставляет тот же прибор |

## Облачная проверка

| Где | Что |
|---|---|
| [`scripts/ci-check.py`](../scripts/ci-check.py) | одна команда проверки: restore, сборка Release x64, тесты, схемы, контракт, SBOM, стражи, самопроверки; `--no-kompas` - режим облака, и он печатает, что НЕ проверено |
| [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) | прогон этой команды на `windows-latest`: `push` в `main` и тегов `v*`, `pull_request`, `workflow_dispatch`; права `contents: read`, SBOM - артефактом |

## Код

```
src/KompasMcp.Contracts/   публичные DTO, конверт, коды ошибок, кадры IPC, строители схем
src/KompasMcp.Domain/      валидация по JSON Schema, трансформации, пути, журнал, очередь, единицы
src/KompasMcp.Api5Adapter/ единственный проект основного кода, знающий про COM (рамка пробы API7 - ADR-003)
src/KompasMcp.Worker/      STA + message pump, очередь CAD-команд, именованный канал
src/KompasMcp.Host/        MCP stdio, каталог инструментов, validation, journal, queue
tools/KompasMcp.P0Probe/   исследование на живом КОМПАС: --suite p0 и --suite p2
tests/Unit/                тесты без КОМПАС; число даёт `dotnet test tests\Unit\KompasMcp.Unit`
schemas/                   JSON Schema инструментов (генерируются из кода; список сверяется `tools/list`)
```

## Как проверить самой машиной

```powershell
dotnet build KompasMcp.sln -c Release
dotnet test tests\Unit\KompasMcp.Unit -c Debug
python scripts\lint-cjk.py                                  # текст без случайных иероглифов
dotnet run --project tools\KompasMcp.P0Probe -- --mode launch   # P0 (поднимет свой невидимый КОМПАС)
python scripts\mcp-smoke.py                                 # вертикаль через настоящий MCP
python scripts\ci-check.py                                  # одна проверка: сборка, тесты, схемы, контракт, SBOM, стражи
python scripts\ci-check.py --no-kompas                      # то же в режиме облака (без interop КОМПАС) и с перечнем непроверенного
```

`P0Probe` и `mcp-smoke` пишут в `scratch/` и `docs/acceptance/p0/`; исходники моделей они не
открывают - корней записи в конфигурации для этого хватает.
