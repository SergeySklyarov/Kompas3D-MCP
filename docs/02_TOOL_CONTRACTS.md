# 2. Контракты инструментов и данных

Это проект публичного API, а не описание существующих инструментов. Имена ниже зафиксированы для v1; переименование документировать миграцией. Полные JSON Schema для каждого входа/выхода и контрактные тесты - обязательный результат разработки. Поддержку инструментов по этапам сообщает capabilities; не регистрировать мутацию-пустышку, возвращающую успех.

## 2.1. Общие правила

- JSON Schema: `additionalProperties:false` для объектов запроса; required поля явные. Reject неизвестных полей, NaN, Infinity, отрицательных длин, недопустимых enum.
- Во всех CAD-командах `document_id` обязателен, кроме создания/открытия и session discovery. Операция create/open принимает `application_id`.
- Все мутации, включая экспорт/сохранение файлов: `operation_id` UUID обязателен. Для правки существующего документа также `expected_revision`.
- Публичный `timeout_ms` влияет на бюджет наблюдения; не меняет семантику отмены.
- Контекстные ссылки - непрозрачные строки, например `face:uuid`. Реальный COM pointer и raw numeric ref наружу не выходят.
- Пакет работы возвращается как MCP tool result с `structuredContent` и коротким text summary. **Конверт обязан ехать и в ТЕКСТОВОМ блоке** - не только в `structuredContent`. Правило уточнено 18.09.2026 после клиентской приёмки: клиент, который читает только текстовые блоки (измерено на WorkBuddy AI 5.5.2, build `910352f0`: его `convertMcpResult` собирает видимый модели ответ исключительно из `content`, а `structuredContent` уводит в `mcpMeta` - это видит интерфейс, но не агент), при «короткой сводке» не получает ни `application_id`, ни `document_id`, ни ревизии, ни кода ошибки, ни объёма, и не может выполнить ни одного сценария. MCP 2025-06-18 требует обратной совместимости ровно по этой причине. Формат ответа: первая строка - сводка (`<tool>: <status> | … | verified: <level>`, её читает человек), со второй строки - сериализованный конверт. Ошибки инструмента - `isError:true` и стабильный error DTO; протокольные ошибки отличать от CAD-ошибок. Schema контракта проверяется на выбранном SDK; не вручную реализовывать MCP transport. Проверяется приёмкой: строки `S03c`/`S03d` в `scripts/mcp-smoke.py`. **Подтверждено клиентом 18.09.2026, 19:35** (сеанс `c9a82310`, сценарий §5 выполнен целиком): в сыром транскрипте беседы 74 результата `DeferExecuteTool` несут полный конверт именно в блоке `output` типа `text` (2308…27609 байт), при том что `structuredContent` по-прежнему лежит отдельно в `providerData.toolResult.mcpMeta`. То есть обе ветки работают, и та, которую читает агент, теперь несёт данные.
- MCP annotations readOnly/destructive/idempotent проставить корректно, но не использовать их вместо реальной защиты.

## 2.2. Конверт результата

```json
{
  "contract_version": "1.0",
  "operation_id": "13fa6ab8-3674-4e67-a052-41f070b072a1",
  "status": "succeeded",
  "application_id": "app-uuid",
  "document_id": "doc-uuid",
  "revision_before": 17,
  "revision_after": 18,
  "result": {"feature_id": "feature:uuid", "body_count": 1},
  "verification": {
    "level": "geometry_checked",
    "checks": [{"name": "body_count", "passed": true}],
    "unverified_aspects": []
  },
  "warnings": [],
  "artifacts": [],
  "error": null
}
```

Поля application/document/revision могут быть null для host-only операций. `status` - queued/running/succeeded/failed/cancelled/outcome_unknown. `succeeded` означает выполнение заявленного контракта, а не автоматически доказанную технологичность.

Ошибка:

```json
{
  "code": "STALE_REFERENCE",
  "message": "Грань относится к предыдущей ревизии документа.",
  "retry_policy": "reacquire_context",
  "hresult": null,
  "partial_effects": false,
  "details": {"reference_revision": 17, "current_revision": 18}
}
```

`retry_policy`: never / same_operation_id / reacquire_context / after_reconciliation. Не использовать один флаг retriable для всех случаев.

**Форма `details.violations[]` и необязательная подсказка (18.12.2026, MINOR).** Отказ
`INVALID_ARGUMENT` по схеме несёт в `error.details.violations[]` строки с прежними `path`,
`keyword`, `message` (и `allowed` у `enum`). Необязательное `did_you_mean` - массив 1-3 имён,
равно близких к неверному; при пустом результате поля нет. У неизвестного поля дополнительно
приходит `allowed` - поля охватывающего объекта, только если их не больше 20, а сообщение при
наличии кандидатов называет их после «Возможно:». У `enum` `allowed` остаётся полным, но для
опасных перечислений (потеря изменений, удаление, `drop`/`restore`, `cut`, `difference`,
`intersect`) подсказка не выдаётся. Словарь выбора `element` публикует `did_you_mean` рядом с
`foreign_fields`/`allowed_fields`. Сервер ничего не подставляет: отказ остаётся отказом.
Правило и таблица - `docs/decisions/contracts.md#did-you-mean`; отличие от `nearest_ids` - там же.

**Подсказка в остальных слоях (18.12.2026, `ARG_HINTS_ADAPTER`).** Domain (поле чужого вида
эскиза), Worker (режим `external_parts` и поле чужого действия контрольной точки) и адаптер (набор
полей режима/семейства/вида, форма плоскости зеркала, расширение файла, тип колонки) публикуют
`did_you_mean` в `error.details` или в строке `details.violations[]`; отсутствующий машинный список
получает `allowed` или `allowed_fields`, если он не длиннее 20. Поле чужого режима, совпавшее с
полем схемы, обычно не получает подсказку: это не опечатка. Опасные перечисления, включая
`checkpoint.action`, подсказки значения не получают и в этих слоях. Неизвестное имя переменной или
параметра признака добавляет `available_names` (не больше 20; при большем числе только подсказку)
и `did_you_mean`. `STALE_REFERENCE` реестра ссылок добавляет `reference_kind`, `reference_revision`
и `current_revision` для ссылки, отозванной в этом сеансе; для никогда не выданной или вытесненной
из ограниченной памяти - только `reference_id` и `current_revision` плюс `reference_kind` по
известному префиксу. Ключ ячейки штампа не является числом - отказ называет ожидаемую форму в
тексте и в `details.expected_form`. Неизвестный инструмент шага сценария несёт `nearest_ids` тем же
путём, что `kompas_run`.

**`revision_after` у ОТКАЗА мутации (уточнено 09.10.2026, наряды `ENTITY_CREATE_FALSE` и `ENTITY_CREATE_FALSE_FOLLOWUP`).** Успешный вызов несёт ревизию в `result`; у отказа `result` нет вовсе, поэтому ревизия едет в `error.details.revision_after`, и конверт читает её оттуда (`EnvelopeRevisions.After`: сначала `result`, затем `error.details`). Правило: если отказ оставил изменения (`partial_effects = true` — признак остался в дереве), ответ несёт ФАКТИЧЕСКУЮ ревизию после операции; если откат прошёл, ответ несёт ревизию после отката (модель в памяти КОМПАСа не откатывается, поэтому это текущая ревизия документа). `null` остаётся только там, где ревизия не названа вовсе — отказ до COM или обрыв связи. Причина правила измерена: `kompas_extrude`, отказавший `NO_GEOMETRY_CHANGE`, отвечал `revision_after = null`, и следующий вызов клиента с прежней ревизией получал `REVISION_CONFLICT` («ожидалась 6, фактически 7»), хотя ответил не он. Проверяется строками `EC9.16`/`EC9.17`.

Минимальный каталог ошибок: INVALID_ARGUMENT, CAPABILITY_UNAVAILABLE, KOMPAS_NOT_INSTALLED, COM_REGISTRATION_ERROR, BITNESS_MISMATCH, LICENSE_UNAVAILABLE, AMBIGUOUS_APPLICATION, APPLICATION_DISCONNECTED, WRONG_DOCUMENT_KIND, DOCUMENT_NOT_FOUND, DOCUMENT_DIRTY, REVISION_CONFLICT, STALE_REFERENCE, AMBIGUOUS_SELECTION, NO_BODY, GEOMETRY_FAILED, NO_GEOMETRY_CHANGE, INTERSECTION_UNKNOWN, COM_BUSY, WORKER_UNRESPONSIVE, WORKER_START_FAILED, OUTCOME_UNKNOWN, QUEUE_FULL, OPERATION_ID_CONFLICT, PATH_NOT_ALLOWED, FILE_EXISTS, SAVE_FAILED, EXTERNAL_REFERENCES, EXPORT_FAILED, IMPORT_FAILED, UNITS_UNVERIFIED, NOT_CONSTANT_THICKNESS, AMBIGUOUS_FLAT_PATTERN, VERIFICATION_FAILED, CANCEL_NOT_CONFIRMED, SESSION_OWNER_ACTIVE, JOURNAL_UNAVAILABLE,
SESSION_NOT_ACQUIRED, SESSION_RELEASE_BUSY, SESSION_RELEASE_FAILED, OWNERSHIP_STATE_UNKNOWN,
CONFIG_INVALID.

`WORKER_START_FAILED` добавлен 17.12.2026 нарядом `WORKER_START_FAILURE_0_22` (строка долга 149):
процесс Worker завершился до открытия IPC-канала, поэтому канала не существовало и `WORKER_UNRESPONSIVE`
называл бы не ту причину. `details` несёт `exit_code`, `reason`, `probed` и `remedy` от самого Worker
(строка stderr `[worker] start-failure {...}`); без строки `reason` - последняя непустая строка stderr,
иначе `null`. Настоящий таймаут канала остаётся `WORKER_UNRESPONSIVE`.

`CONFIG_INVALID` добавлен 22.10.2026 нарядом `HOST_START_REFUSAL` (строка долга 55): конфигурация
Хоста негодна - корень записи не канонизируется либо лежит внутри только-для-чтения (или совпадает с
ним). Отказ приходит **до записи в журнал операций и до COM**, несёт перечень проблем в сообщении и в
`details.problems`, а сам перечень всегда виден в `kompas_health` (поле `config_errors`). Отличается
от `PATH_NOT_ALLOWED` тем, что говорит о ПРОЦЕССЕ, а не об одном пути одного вызова: лечится файлом
конфигурации, а не другим путём.

Два кода добавлены 30.10.2026 нарядом `OPS_CONTRACT` и говорят о состоянии ОПЕРАЦИИ, а не о вызове:

- `OPERATION_NOT_FOUND` - в журнале нет записи с таким `operation_id` (`kompas_operation_status`,
  `kompas_operation_cancel`, `kompas_operation_reconcile`). Отличается от `INVALID_ARGUMENT` тем, что
  id корректен по форме, а лечится не правкой поля, а чтением id из ответа, который выдал операцию.
- `OPERATION_NOT_APPLIED` - согласование доказало, что команда не исполнялась: Хост знает, что она не
  передавалась в Worker. Отличается от `OUTCOME_UNKNOWN` тем, что исход теперь ИЗВЕСТЕН, и повтор с тем
  же `operation_id` допустим (`retry_policy: same_operation_id`). Равная ревизия документа этим
  доказательством НЕ является: ревизия сдвигается только после успешных вызовов COM, поэтому при
  истёкшем бюджете Worker, исключении в мутации или откате файла она остаётся прежней, хотя команда
  могла ещё исполняться.
- `DOCUMENT_NEEDS_RECONCILIATION` - у документа есть операция с неопределённым исходом, поэтому мутация
  ТОГО ЖЕ документа отклонена **до журнала и до Worker**; `details.operation_id` называет запись,
  `retry_policy: after_reconciliation`. Отличается от `OUTCOME_UNKNOWN` тем, что исход отклонённого
  вызова известен (ничего не произошло), а лечение - `kompas_operation_reconcile` либо закрытие и
  повторное открытие документа (новый `document_id` снимает запрет). Чтение и мутации других
  документов не блокируются. Запрет пропускает ровно один вызов мутации: `kompas_close_document` с
  `dirty_policy` `refuse` (по умолчанию) или `discard` - закрытие без сохранения прекращает держать
  неизвестное состояние в сеансе, и несохранённые изменения при `discard` теряются. `dirty_policy=save`
  и `kompas_save_document` остаются под запретом: это запись неизвестного состояния в файл клиента.
  **Граница (уточнена 07.11.2026, наряд `DEBT_DOCUMENT_BINDING_0_14`):** запрет и согласование работают
  у ВСЕХ мутаций каталога. У мутаций без аргумента `document_id` документ берётся из ССЫЛОК, которые вызов
  называет (`sketch_ref`, `face_ref`, `edge_refs`, `body_ref`, `feature_ref`), и берётся до журнальной
  записи и до отправки команды: Хост спрашивает Worker (`ref.documents`), а реестр ссылок отвечает, какому
  документу принадлежит каждая. Документ, который ссылками не определяется (устаревшая или чужая ссылка,
  ссылки разных документов), в запись не попадает и не может: запись тогда несёт причину
  (`document_unresolved`), и `kompas_operation_reconcile` называет её в `reason`. Пустого документа без
  причины не бывает. Подробности - `docs/decisions/host.md#reference-document`.

Метка `needs_reconciliation` видна снаружи в трёх местах: в `error.details.needs_reconciliation`
конверта отказа (вместе с `retry_policy: after_reconciliation`), полем `needs_reconciliation` в ответе
`kompas_operation_status` и счётчиком `operations_needing_reconciliation` в
`kompas_session_status`. Счётчик отвечает о ТЕКУЩЕМ сеансе — о записях, написанных этим процессом
Хоста; записи журнала прежних процессов в него не входят, их число и возраст называет
`kompas_health.reconciliation_history`. 0 означает, что сверка не нужна (уточнено 01.12.2026).

Четыре последних добавлены 04.10.2026 нарядом `MCP_SESSION_RELEASE_DEVELOPER_PROMPT.md` и описывают
владение CAD-сеансом, а не отказ запуска:

- `SESSION_NOT_ACQUIRED` - CAD-вызов пришёл от Хоста, который сеансом не владеет. Отказ приходит
  **до записи в журнал операций и до обращения к COM**: ни одна операция не начата, ни один документ
  не тронут. Отличается от `SESSION_OWNER_ACTIVE` исходом, а не строгостью: тот означает «владение
  взять нельзя, им владеет другой», этот - «взять можно, но только явно». У них разные инструкции,
  и смешивать их значило бы отвечать двумя разными советами на один вопрос.
- `SESSION_RELEASE_BUSY` - освобождение отклонено, потому что работа ещё идёт: выполняющийся вызов,
  очередная операция либо фоновая, чей синхронный ответ уже ушёл. **Пустая очередь не sufficient**:
  мутация, не уложившаяся в `sync_budget_ms`, отвечает `running` и снимается из очереди, оставаясь
  внутри COM.
- `SESSION_RELEASE_FAILED` - освобождение не подтверждено: Worker не подтвердил завершение либо
  состояние `released` не записано. Успехом не считается ни при каких условиях; сеанс остаётся в
  `releasing`, повтор вызова продолжает очистку, а не повторяет разрушительное действие.
- `OWNERSHIP_STATE_UNKNOWN` - запись владельца не читается (или именованную блокировку получить не
  удалось). «Не прочиталось» **не** выдаётся за свободный сеанс: `kompas_session_status` отвечает
  `session_state: unknown`, а захват отказывается.

`SESSION_OWNER_ACTIVE` и `JOURNAL_UNAVAILABLE` добавлены 21.09.2026 нарядом
`JOURNAL_SHARING_FIX_DEVELOPER_PROMPT.md` §A. **Формулировка от 21.09.2026 уточнена 04.10.2026**
(прежняя описывала модель, в которой владение бралось на старте транспорта; она заменена - см. §2.5):

- `SESSION_OWNER_ACTIVE` - сеансом владеет другой живой Хост (состояния `starting`, `serving`,
  `releasing` или `draining`). Отказ доставляется **конвертом вызова** (`status: failed`), а не
  отказом на `initialize`: с 04.10.2026 второй Хост проходит `initialize`, публикует каталог и
  остаётся на связи, чтобы иметь возможность освободить сеанс или прочитать его состояние.
- `JOURNAL_UNAVAILABLE` - журнал операций недоступен для записи (права, занятый файл, диск). Работа
  без журнала безопасности **не начинается молча**: отказ приходит ответом `kompas_acquire_session`.

Коды объявляются здесь потому, что вводить их молча запрещено: до 21.09.2026 ни один из них в каталоге не значился, а `tools/list` при этом их уже отдавал.

## 2.3. Типы данных

**DocumentContext:** id, application_id, kind(part/assembly/drawing/fragment), path|null, dirty, revision, feature_count|null, body_count|null, component_count|null, unverified_aspects, unit_system, origin, fingerprint, external_change_detection(reliable/conservative/unavailable). Три счётчика необязательные: `null` означает «не прочитано» (или «неприменимо» - у чертежа нет трёхмерной модели), и причина каждого названа строкой в `unverified_aspects`. `-1` в ответе не публикуется вовсе, `0` означает только измеренный ноль (наряд `READ_DISCONNECT`, `docs/decisions/adapter-core.md#unread-counters`).

Значение `external_change_detection` зависит от вида документа и от того, удалась ли подписка: `reliable` - у детали и сборки, к чьим событиям перестроения модели сервер подписан (`ksDocument3D::GetDocument3DNotify`, событие `Rebuild`); `conservative` - у чертежа и спецификации (их события в этом наряде не подписываются) и у документа, чья подписка не удалась, - открытие из-за неудачной подписки не отказывает. При `reliable` внешняя правка, перестроившая модель, поднимает ревизию на 1 без переоткрытия, помечает документ изменённым и гасит старые ссылки (`STALE_REFERENCE`). Правка, которая модель не перестраивает (имя детали, сохранение в файл), события не даёт вовсе: её ловит только сверка отпечатка перед следующей мутацией, а не отметка. Предел подписки: правка, сделанная между своей мутацией и следующей командой, считается своей и ревизию не двигает - её видит только сверка отпечатка перед следующей мутацией, и при правке без смены отпечатка не видит и она. Граница «своё/чужое» и её предел измерены в `docs/decisions/adapter-core.md#document-events`.

**Reference:** id, kind, document_id, revision, persistent_feature_id|null, bbox, semantic_hint. Реестр хранит COM-объект только внутри Worker.

**Transform:** origin_mm[3], x_axis[3], y_axis[3]; правую Z ось вычислить. Матрица UI при необходимости строится из этого представления. Указать порядок композиции, тестировать на некоммутирующих повороте и переносе.

**Artifact:** id, relative_path, absolute_path (только разрешённый путь), media_type, byte_length, sha256, created_at_utc, operation_id, source_revision, provenance. Ссылки resources вида `kompas://artifacts/{id}` не дают произвольного доступа к файлам.

**PagedResult:** items, next_cursor|null, total_known|null. Cursor привязан к ревизии; при изменении модели вернуть REVISION_CONFLICT, не смешивать страницы.

**BOMRow:** part_key, marking, name, source_path, configuration, classification, quantity, material|null, specification|null, source_instances[], warnings[]. Материал из имени файла не угадывать.

## 2.4. Session, очередь, документы - P0/P1

| Инструмент | Вход сверх общих полей | Результат и условия |
|---|---|---|
| `kompas_health` | detail: minimal/diagnostic | Host жив, Worker состояние, очередь; без обращения к COM при busy; поле `update` (см. ниже), поля `config_errors`/`config_warnings` (см. ниже) |
| `kompas_diagnostic_package` | output_path (файл .zip), overwrite=false | Zip диагностики: манифест, окружение, процессы, хвосты журнала операций и лога Хоста; без COM и без Worker, поэтому отвечает и при мёртвом Worker (см. ниже) |
| `kompas_capabilities` | optional application_id | Реально поддержанные инструменты, API и ограничения |
| `kompas_connect` | mode attach/launch, optional application_selector, `make_visible` | application_id, PID, ownership, version; launch только явно |
| `kompas_disconnect` | application_id, close_owned_application=false | По умолчанию отсоединение, не закрытие документов |
| `kompas_operation_status` | operation_id | Durable state, result, partial_effects |
| `kompas_operation_cancel` | operation_id | cancel_requested/confirmed; не притворяться, что COM отменён |
| `kompas_operation_reconcile` | operation_id | Чтение фактического результата неопределённой операции |
| `kompas_list_documents` | application_id, cursor, limit | id, type, path, dirty; без сохранения |
| `kompas_get_context` | document_id, detail | Контекст, ревизия, fingerprint |
| `kompas_create_document` | application_id, kind | Новый unsaved документ с UUID |
| `kompas_open_document` | application_id, path, access read_only/edit | Если уже открыт - возвращает тот же id; проверка типа |
| `kompas_save_document` | document_id, optional target_path, overwrite=false | Файл и хеш, обновлённый контекст; явная семантика SaveAs |
| `kompas_close_document` | document_id, dirty_policy refuse/save/discard | refuse по умолчанию; discard должен быть явно задан |
| `kompas_checkpoint` | action create/restore/drop; document_id (create обязателен, restore необязателен, drop отвергается); checkpoint_id (restore/drop обязателен, create отвергает); label, save_first=false, external_parts copy/read_only (только сборка), reopen=true (только restore) | Копия файла или графа сборки в служебном каталоге; create требует файл и при изменённом документе - save_first; restore возвращает файлы и переоткрывает документ (новый document_id, прежние ссылки мертвы); drop удаляет точку; неатомарность записи сборки и `partial_effects` названы |
| `kompas_list_checkpoints` | ровно одно из document_id и path | Чтение точек документа: каталог, предел 8, `checkpoints[]` с checkpoint_id, created_at, label, revision, kind, saved, dirty_before, files, files_count, bytes_total; нечитаемые манифесты - в `unreadable` с причиной |

`kompas_connect` и `kompas_checkpoint action=restore` - мутации сеанса, тоже журналируются. Documents API должен различать чтение неизменённого файла и редактирование уже открытого пользователем документа. Не открывать второй экземпляр того же файла молча.

**Пакет диагностики `kompas_diagnostic_package`** (новый инструмент, наряд `DIAG_PACKAGE`,
31.10.2026; спец. 1.4 п.10 и 1.12). Контракт только расширяется: прежние инструменты не меняются.
Пакет - zip из пяти файлов: `manifest.json` (версия формата `diag-1`, штамп сборки `<Version>+<коммит>`,
`captured_at` UTC, по каждому файлу размер, `sha256`, прочитано/оставлено/отброшено, `truncated`; соли
в манифесте нет), `environment.json` (версия Windows, разрядность, версия .NET, версия КОМПАС - `null` с
причиной, если Host её не знает, и конфигурация только по непутевым ключам), `processes.json` (только
`KOMPAS.exe` и `KompasMcp.*`: имя, pid, время запуска), `operations.jsonl` и `host-log.jsonl` (хвосты).
В пакет попадает только перечень разрешённых полей: аргументы вызовов, имена документов и деталей,
тексты чертежей, сообщения об ошибках, переменные окружения, буфер обмена и окна не читаются, любой
путь заменяется меткой `path:…` с солью пакета. Хвост - не больше 2000 записей на файл, пакет - не
больше 8 МиБ; срезанное названо в манифесте полем `truncated`. Перезапись по умолчанию запрещена,
публикация атомарная через временный файл на том же томе. Ответ: `path`, `size_bytes`, `sha256`,
`captured_at` и по файлам прочитано/оставлено/отброшено/`truncated`; сам пакет в ответ не вкладывается.
`LIMIT:` режима «с содержимым моделей» нет - это отдельная граница безопасности. Тот же сборщик
доступен ключом Хоста `--diagnostic-package <файл.zip>` (коды 0/64/73) для случая, когда клиент не
подключается и инструмент вызвать нечем. Решения и таблица полей - `docs/decisions/diagnostics.md`.

**Поле `update` в ответе `kompas_health`** (новое необязательное поле, выпуск `0.10.0`). Собирается в
Host, поэтому есть и без рабочего процесса. `status`: `up_to_date` | `available` | `unknown` |
`disabled` | `pending` (`pending` - проверка ещё не завершилась и итога в файле нет). Поля:
`current_version`, `latest_version` (если известна), `checked_utc`, `release_url`, `release_title`;
`may_break` только при `available` - `true`, если меняется MAJOR либо (при MAJOR = 0) MINOR; `reason`
при `unknown`; `how_to_update` при `available` - одна строка: запустить установщик выпуска без `-Tag`
(он переключает `<InstallRoot>\current`), перезапустить сервер в клиенте, при `may_break` прочитать
заметки выпуска по `release_url`. Host ничего не скачивает и не устанавливает. Проверка идёт в фоне,
не чаще раза в сутки, и не задерживает `initialize`, `tools/list` и вызовы; `initialize.instructions`
несёт одну строку «установлена X, доступна Y» только при `available`, из итога прошлой проверки.
Выключатель - `update_check` (по умолчанию `true`) и `KOMPAS_MCP_UPDATE_CHECK` (`0`/`1`).

**Поля `config_errors` и `config_warnings` в ответе `kompas_health`** (новые необязательные поля, наряд
`HOST_START_REFUSAL`, 22.10.2026). Собираются в Host из `HostOptions.Validate()` и `HostLog`, поэтому
есть и без рабочего процесса; обе присутствуют всегда, пустые списки - это ответ «проблем нет», а не
отсутствие проверки. `config_errors` - негодная конфигурация: корень записи не канонизируется либо
лежит внутри только-для-чтения (или совпадает с ним). При непустом `config_errors` **любой** вызов
инструмента, кроме `kompas_health`, отвечает `CONFIG_INVALID` до записи в журнал операций и до COM.
`config_warnings` - работа возможна: не задан ни один корень записи/экспорта (работа только на чтение
законна) либо журнал Хоста не открывается; вызовы не блокируются. Процесс на старте не завершается ни
при одной категории: выход отнял бы у клиента все инструменты без читаемой причины.

**Видимость (`make_visible`).** Режим по умолчанию - невидимый: сервер не крадёт фокус (P0.4b).
`make_visible=true` показывает экземпляр, и семантика зависит от его происхождения: `launch` -
экземпляр наш, `false` его явно прячет; `attach` - экземпляр пользовательский, `false` уже видимое
окно **не** скрывает, `true` показывает. Никакая видимость не применяется к экземпляру, не
зарегистрированному в сеансе MCP.

Документы наследуют **наблюдённую** видимость экземпляра, а не запрошенную: создаваемые и
открываемые в видимом сеансе документы видимы, в скрытом - скрыты. Поля ответа разделены и не
подменяют друг друга: `visible` (истина только когда COM-свойство `Visible` и win32
`IsWindowVisible` согласны), `application_visible_by_com`, `application_window_visible_by_windows`,
`window_handle`, `visibility_observation_error` - про приложение; `document_visible`
(перечитанный `!invisibleMode` документа), `documents_visible_mode` (запрошенный режим экземпляра),
`document_active_reported` (возврат `SetActive()`) - про документ. Наличие HWND или определимый по
нему PID видимостью не считаются: скрытое окно КОМПАС даёт и то, и другое - на этом псевдониме и
держался пропущенный дефект. Обновление вида после мутации делается `ksRefreshActiveWindow()` и
только в видимом режиме; сброс камеры (`ZoomPrevNextOrAll`, `ksZoom*`) запрещён и контролируется
статическим тестом. Приёмка: `python scripts\mcp-visibility-test.py` (проверяет и окнами Windows).

### 2.4.1. Владение CAD-сеансом и передача его между чатами (04.10.2026)

Одновременно моделью работает **один владелец**. Владение - отдельный ресурс: оно не совпадает с
MCP-транспортом и не берётся его стартом. Хост, не владеющий сеансом, остаётся на связи, публикует
каталог и отвечает на диагностику.

| Инструмент | Вход сверх общих полей | Результат и условия |
|---|---|---|
| `kompas_session_status` | - | `session_state`, `can_acquire`, `requires_explicit_acquire`, `owner`, `this_host`, `reason`, `remedy`. Владение НЕ берёт, Worker не запускает, к COM не обращается |
| `kompas_acquire_session` | - | `acquired`, `already_owner`, `new_generation`, `generation`. При живом владельце - `SESSION_OWNER_ACTIVE` с pid, состоянием и инструкцией |
| `kompas_release_session` | `operation_id` | `released`, `released_by_this_request`, `worker{pid, confirmed, exit_code, kill_used}`. Отказ при несохранённых документах - `DOCUMENT_DIRTY` с перечнем; при незавершённой работе - `SESSION_RELEASE_BUSY`. Повтор с тем же `operation_id` возвращает записанный исход и освобождения заново не выполняет; новый `operation_id` начинает освобождение заново |

**`operation_id` у освобождения - объявлен и ИСПОЛЬЗУЕТСЯ (04.10.2026).** Строка `S03b` прибора
`scripts/mcp-smoke.py` требует от инструмента с `destructiveHint=true` объявить `operation_id`
(§2.1). Прежде `kompas_release_session` его не объявлял, и строка отвечала FAIL; §2.1 не менялась -
к ней приведён продукт. Поле НЕ обязательно (Хост не проверяет схемы инструментов сеанса: они
обязаны отвечать без Worker, и «обязательное» объявление было бы неисполненным обещанием), но если
оно пришло, Хост сам воспроизводит исход повтора: тот же `operation_id` с теми же аргументами
возвращает записанный результат, тот же id с другими аргументами - `OPERATION_ID_CONFLICT`, новый id
начинает освобождение заново. Записывается только терминальный успех; отказы (`DOCUMENT_DIRTY`,
`SESSION_RELEASE_BUSY`) и незавершённые ветки не записываются - их лечение в том и состоит, чтобы
повторить вызов. Журнал операций инструмент по-прежнему НЕ пишет: исходы живут в памяти процесса и
очищаются при новом захвате сеанса, поэтому перезапуск Хоста историю повторов не несёт.

**Состояния записи владельца** (`journal_path + ".owner.json"`):

| Состояние | Что означает | Можно захватить |
|---|---|---|
| `starting` | владелец захватил сеанс, но ещё не обслужил запрос | нет, пока жив |
| `serving` | владелец ведёт сеанс: держит Worker, журнал и право на CAD-вызовы | нет, пока жив |
| `releasing` | владелец освобождает сеанс, ресурсы ещё не отпущены | **нет** - исключительное право сохраняется |
| `draining` | транспорт завершён или Хост снимается, очистка не подтверждена | **нет** - то же отличие, что у `releasing` |
| `released` | владение снято ЯВНЫМ `kompas_release_session`, очистка подтверждена | да, только ЯВНО |
| `free` | владения нет, очистка подтверждена (транспорт завершён штатно) | да, и первым CAD-вызовом |

Разделение `releasing`/`draining` и `released`/`free` - исправление измеренного дефекта: до
04.10.2026 состояние `draining` писалось до подтверждённого конца очистки и читалось вторым Хостом
как «можно брать».

**Как берётся владение.** Старт транспорта, `initialize`, `tools/list` и диагностический
`kompas_health` владения **не берут** - измерено 04.10.2026, что вспомогательное обнаружение
инструментов занимало сеанс одним `tools/list`, и основной чат получал `SESSION_OWNER_ACTIVE`.
Владение даётся либо явным `kompas_acquire_session`, либо **согласованным допуском реальной
CAD-операции** - и никогда обнаружением каталога. Допуск запрещён, если прежний владелец снял
владение ЯВНО: после `release` обычный CAD-вызов отвечает `SESSION_NOT_ACQUIRED`.

**Поколение.** Каждый захват создаёт новый UUID-поколение; все обновления записи сверяют pid **и**
поколение. Запоздалый callback, `MarkServing`, `tools/list`, `health` или `finally` старого
поколения не обновляют состояние нового владельца. После захвата создаются новый журнал, очередь и
Invoker; прежние `document_id`, `revision` и ссылки **недействительны** - следующий шаг
`kompas_connect` и `kompas_get_context`.

**Освобождение** - одна согласованная процедура: `serving → releasing` → запрет новых CAD-вызовов и
проверка занятости в одном захвате замка → проверка несохранённых документов → подтверждённая
остановка Worker → `released`. Пустая очередь свободным сеанс не делает: мутация, не уложившаяся в
`sync_budget_ms`, отвечает `running` и снимается из очереди, оставаясь внутри COM. Отказ до очистки
возвращает `serving`. Частичная очистка отвечает `SESSION_RELEASE_FAILED` с фактическим состоянием и
возможностью безопасного повтора; успехом она не считается. MCP-транспорт после release сохраняется,
и прежний Хост может занять сеанс снова.

**Документированная политика экземпляра КОМПАС.** Завершение Worker закрывает зарегистрированные
документы `ksDocument3D.close()`
(<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/ksdocument3d_close.html>) и завершает только
собственный (`launched`) экземпляр `KompasObject.Quit()`
(<https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/kompasobject_quit.html>); пользовательский `attached`
КОМПАС не завершается никогда. Документация `close()` не обещает сохранения, поэтому несохранённые
документы - отказ release, а не «закроется само». Дерево процессов при снятии не отвечающего
Worker не убивается: launched-экземпляр КОМПАС - его потомок. **Измерено 04.10.2026:** на
экземпляре, зарегистрированном как `Attached`, освобождение сеанса закрыло его документ
(`open_document_count = 0`, прежний `document_id` → `DOCUMENT_NOT_FOUND`), а сам процесс остался жив.

## 2.5. Чтение и выбор геометрии - P1/P2

| Инструмент | Вход | Результат |
|---|---|---|
| `kompas_list_features` | document_id, cursor, limit | Тип, имя, state, feature_id, родители/зависимости где доступны |
| `kompas_list_bodies` | document_id | Тела, bbox, solid/sheet, refs |
| `kompas_list_faces` | body_ref, filters, cursor | Тип поверхности, площадь с единицами, центр, нормаль если однозначна |
| `kompas_list_edges` | body_ref или face_ref, cursor | Линия/дуга/окружность/иная кривая, длина, вершины, refs |
| `kompas_measure` | target_ref, requested properties | Bbox, объём, площадь; масса только при известной плотности |
| `kompas_resolve_selection` | document_id (необязателен при ссылке), body_ref (необязателен - правило одного тела), element = face/edge, predicate (для грани), require_unique = true | Грань: одна подтверждённая ссылка или `AMBIGUOUS_SELECTION` с `candidates`; ребро: `semantic_hint` с видом кривой и радиусом или площадью; подходящих нет: `NO_MATCH` с `present` |
| `kompas_snapshot` | document_id, include tree/topology/properties | Структурированный снимок, artifact для большого результата |
| `kompas_compare_snapshots` | before_id, after_id | Добавленные/изменённые/удалённые элементы и свойства |

Predicate v1 структурный, а не свободный русский текст: surface_type, normal_direction, normal_angle_tolerance_deg, area_range_mm2. Нормаль задаётся в системе координат детали, которой принадлежит тело. Объект предиката закрыт (additionalProperties=false): поле вне набора отвергается схемой. Два одинаковых подходящих кандидата - AMBIGUOUS_SELECTION.

_С 0.20.0 (`SEMREF_0_20`) резолвер принимает ещё `element` (`face`|`edge`) и необязательный `document_id`: без `body_ref` тело берётся по правилу одного тела (одно - оно, ноль - `NO_BODY`, больше - `AMBIGUOUS_BODY` с `candidates`), а `document_id` берётся из ссылки (расходящийся - `STALE_REFERENCE`). Грань отвечает одной подтверждённой ссылкой или `AMBIGUOUS_SELECTION` со списком кандидатов; ребро - ссылкой и словарём чтения топологии (`semantic_hint`: вид кривой, радиус или площадь); подходящих нет - `NO_MATCH` с `present` (состав, виды, диапазоны, выбросы, `notes`), а не пустой список. Поле вне словаря `element` - `INVALID_ARGUMENT` с `allowed_fields`. Раскладка ответа и рёбра описаны в `docs/decisions/adapter-core.md#semantic-selection`._

_Правка 07.10.2026 (наряд о `coordinate_space` и выравнивании сопряжений). Прежде строка обещала ещё `coordinate_space`, `extremum_axis`, `extremum_mode`, `bbox_range` — этих полей в контракте нет и не было: `coordinate_space` объявлялся, но отвергался при любом значении, а остальные были мёртвыми членами DTO. Ошибочное требование удалено; обоснование — `docs/decisions/contracts.md#selection-predicate-coordinate-space`._

## 2.6. Геометрические мутации - P2

| Инструмент | Минимальные параметры |
|---|---|
| `kompas_create_plane` | base_plane XY/XZ/YZ или planar_face_ref; offset_mm, optional orientation |
| `kompas_create_sketch` | plane_ref, name; явный sketch_local frame |
| `kompas_edit_sketch` | sketch_ref, mode append/replace/delete_entities, entities[] |
| `kompas_finish_sketch` | sketch_ref; проверка замкнутости при требовании профиля |
| `kompas_extrude` | sketch_ref, operation base/boss/cut, depth_mm, ровно одно из direction positive/negative/symmetric и material_toward +x/-x/+y/-y/+z/-z, target_body_ref для boss/cut |
| `kompas_revolve` | sketch_ref, axis definition, angle_deg, operation |
| `kompas_loft` | ordered section_refs[] (не менее двух), operation, target_body_ref при добавлении/вырезе; `building` auto/by_normal/by_object/cupola, `closed`; документ берётся по `document_id` |
| `kompas_sweep` | sketch_ref (профиль, задаёт документ), path_ref (траектория, обязана быть в той же детали), `shift_mode` parallel/keep_angle/orthogonal |
| `kompas_shell` | document_id, face_refs[] удаляемых граней (НЕПУСТОЙ список), thickness_mm, `thin_direction` inward/outward, `tangent_faces` (объявлен, `true` отвергается - см. ниже) |
| `kompas_draft` | document_id, face_refs[] плоских граней одного тела (НЕПУСТОЙ, без повторов), ровно одно из `base_face_ref` (плоская грань) и `base_plane` (объект `plane`), `angle_deg` 0 < \|a\| < 90 в ГРАДУСАХ, обязательное `direction` outward/inward ОТНОСИТЕЛЬНО ТЕЛА |
| `kompas_draft_from_edges` | document_id, base_line_edge_refs[] (ребро или цепочка, НЕПУСТОЙ), ровно одно из `direction_ref` (грань, ребро, ось) и `direction_plane`, необязательный `side_face_ref`, `angle_deg`, `reverse` (по умолчанию false) |
| `kompas_create_thread` | document_id, ровно одно из `edge_ref` (круговое ребро цилиндра) и `face_ref` (цилиндрическая грань); при базе-грани обязательны `initial_border_ref` и `final_border_ref`; ровно одно из `nominal_diameter_mm` > 0 и `auto_diameter: true`; ровно одно из `length_mm` > 0 и `auto_length: true` (последнее требует обеих границ); `pitch_mm` > 0 обязателен; `left_hand` (по умолчанию false). Обозначение, а не геометрия: объём тела и число граней обязаны совпасть |
| `kompas_fillet` | edge_refs[], radius_mm, tangent_propagation |
| `kompas_chamfer` | edge_refs[], explicit mode distance_distance/distance_angle и размеры |
| `kompas_update_feature` | feature_ref, typed changes, supported_feature_type; у семейства `draft` правятся `angle_deg`, `direction`, `face_refs`, `base_face_ref`/`base_plane` (смена основания только вместе с `direction`); у семейства `draft_from_edges` - только `angle_deg` и `reverse`, а базовая линия, направляющий объект и сторона отвергаются по имени поля |
| `kompas_rebuild` | document_id; новые refs/context после перестроения |
| `kompas_pattern_grid` | copy_kind operations/bodies, source_refs[], axis1_point1_mm/axis1_point2_mm, step1_mm, count1, step2_mm/count2 или axis2_*, angle2_deg; `choose_bodies_type` all_bodies/new_body для копий тел |
| `kompas_pattern_circular` | copy_kind operations/bodies, source_refs[], axis point/direction, count, angle_deg или полный круг; `reverse_direction`, `save_initial_orientation` (по умолчанию false - экземпляры доворачиваются до радиального направления); ответ несёт перечитанное `save_initial_orientation` и `save_initial_orientation_defaulted` |
| `kompas_pattern_mirror` | mode mirror_all/selected_operations, source_refs[], plane или base+offset_mm, `save_initial_objects`, `choose_bodies_type` |
| `kompas_pattern_path` | document_id, source_refs[] (`component:` верхнего уровня), `curve_refs[]` — РОВНО ОДНА ссылка `edge:` на ребро компонента (читается `kompas_read_topology` с `component_ref`), `count` >= 2 включая исходный, `step_mm` (обязателен при `by_step=true`), `by_step` (по умолчанию true; false — экземпляры по всей длине, крайние на концах), `reverse_direction`, `save_initial_orientation` (по умолчанию true — измеренный режим). Доказательство: прирост компонентов = источник×(count−1), `GetExemplarsCounts` = count×1, СМЕЩЕНИЯ начал от начала источника = k·шаг вдоль ребра ±0.01 мм (начала не лежат на самой кривой — измерено) |
| `kompas_get_pattern` | feature_ref; чтение семейства и параметров существующего массива или зеркала; у семейства `path` дополнительно `curve_count` и `by_step`, а `count1`/`step1` несут `IPathPattern.Count`/`Step` |
| `kompas_read_topology` | document_id и РОВНО ОДНО из `body_ref` (тело документа) и `component_ref` (первое тело компонента сборки; строки в ЕГО координатах, причина в `notes`); `include` faces/edges/both. Вторая форма нужна массиву по кривой: тело компонента не имеет ссылки `body:` |

**Сторона выдавливания: `direction` ИЛИ `material_toward` (наряд `EXTRUDE_MATERIAL_TOWARD`, 12.10.2026).**
Сторону задаёт ровно одно из двух полей; оба или ни одного - `INVALID_ARGUMENT` до COM. `direction`
(`positive`/`negative`/`symmetric`) - слово КОМПАС, и у выреза и у base/boss `positive` означает
ПРОТИВОПОЛОЖНЫЕ стороны (справка v24: «для вырезаемого элемента выдавливания направление
противоположно нормали»), поэтому клиенту оно неудобно. `material_toward`
(`+x`/`-x`/`+y`/`-y`/`+z`/`-z`) называет сторону В КООРДИНАТАХ ДЕТАЛИ, и сервер переводит её в
`positive`/`negative` по нормали плоскости эскиза. Ось обязана совпадать с нормалью (или быть ей
обратной) в допуске: иначе `INVALID_ARGUMENT` до создания признака, с нормалью, углом и допуском в
`details` (на наклонной опоре задавайте `direction`). `symmetric` и режим `end_condition=through`
выражаются только через `direction`. В ответе при `material_toward`: `material_toward_requested`,
`direction_resolved` и сверка фактической стороны с запрошенной (расхождение - в `warnings` и
`unverified_aspects`). Знак минус принимается и как дефис, и как U+2212 из ответа. Снятие
обязательности `direction` - не ломающее изменение: прежние вызовы работают как раньше.

**Опубликовано ли это - измерено 21.09.2026, а не подразумевается.** Таблица выше есть контракт
проекта (§2), а не список инструментов на проводе. Из **57** имён, названных в этом документе, на
проводе **31**, не опубликованы **26** (`kompas_create_plane`, `kompas_create_hole`,
`kompas_list_faces`, `kompas_list_edges`, `kompas_snapshot`, `kompas_compare_snapshots`,
`kompas_revolve`, `kompas_insert_component`, `kompas_export_image` и другие). `kompas_create_plane`
– одно из неопубликованных: измерено, что на проводе его нет (инструментов **43**, схем **43**, и
среди них нет ни `kompas_create_plane`, ни `kompas_create_axis`, ни `kompas_create_point`). Запись
каталога `AUX-SKETCH.plane_and_profile_lifecycle`, называвшая его как поддержку MCP, приведена к
измеренному состоянию 21.09.2026 - поле `mcp_support` плюс причина в `limitations`. Плоскость для
эскиза выражается **существующим** `kompas_create_sketch`: его поле `plane` принимает `base`
(xy/xz/yz) **либо** `reference` (ссылку вида `face:…`) плюс `offset_mm`; наклонная плоскость вокруг
оси (`ksPlaneAngleDefinition`) программного маршрута **не имеет** и названа таковой. Инструмент
**не публиковался**: §14.3 наряда о зависимостях запрещает заводить дубли под каждую зависимость.

Массивы: `copy_kind=bodies` копирует ТЕЛА, `operations` - признаки. Это разные признаки и в дереве: измерено 20.09.2026, что у копирования тел СВОЙ номер типа (`o3d_BodiesMeshCopy=528`, `o3d_BodiesCircularCopy=529`) против копирования операций (`o3d_meshCopy=35`, `o3d_circularCopy=36`), при ОДНОМ отображаемом имени («Массив по сетке:1»). `choose_bodies_type=new_body` даёт отдельное тело на экземпляр - измерено: 4 тела по 4000 вместо 2 по 8000. Углы (`angle1_deg`, `angle2_deg`) задаются необязательными и пишутся ТОЛЬКО когда переданы: запись нуля вместо неуказанного угла уничтожает умолчание модели. `angle2_deg` - угол МЕЖДУ направлениями сетки (90° прямоугольная сетка, 0° вырождает её в линию, 270° нормализуется в 180°); `angle1_deg` отводит направление от построенной оси. `save_initial_objects` работает ТОЛЬКО для `o3d_mirrorAllOperation`: у прочих операций зеркального копирования возможность скрыть экземпляры справкой отсутствует, и запись `false` на операции 48 читается обратно как `true` без изменения геометрии - это не «не принято молча», а названная граница. Ссылка на признак берётся ИЗ ДЕРЕВА (`kompas_list_features`), а не из ответа операции: создание массива поднимает ревизию, и ссылка из ответа к следующему вызову уже мертва.

`save_initial_orientation` есть ТОЛЬКО у кругового массива (`icircularpattern_saveinitialorientation.html`: «TRUE - сохранять исходную ориентацию, FALSE - доворачивать до радиального направления»; умолчание справка не называет). Умолчание продукта - **false**: экземпляры доворачиваются вокруг оси, что и есть обычный смысл кругового массива для отверстий, пазов и зубьев. При `true` экземпляры только переносятся, и для несимметричного источника это ДРУГАЯ геометрия: на диске R20×2 с пазом 19..21 × −0,5..0,5 при `count2=73` измерено 2367,578 мм³ против 2373,607 мм³ (наряд `MCP015_CIRCULAR_ORIENTATION_DEFAULT_DEVELOPER_PROMPT.md`). Правка признака (`kompas_update_feature`, поле `pattern`) своего умолчания не применяет: пишется только переданное значение.

Три семейства очереди B5 (`kompas_sweep`, `kompas_loft`, `kompas_shell`) и их измеренные границы (20.09.2026, проба `--b5`). **Кинематика** идёт маршрутом API5 `o3d_baseEvolution=45` → `ksBaseEvolutionDefinition`; справка объявляет этот интерфейс устаревшим («Рекомендуется использовать вместо него интерфейс `ksBossLoftDefinition`»), а рекомендованный `o3d_bossEvolution=46` измерен отдельно и строит ТО ЖЕ тело - базовый тип выбран потому, что обязанные строки описаны как базовые. `shift_mode` документирован страницей `ksbaseevolutiondefinition_sketchshifttype.html` (0 parallel / 1 keep_angle / 2 orthogonal). Различающая постановка режима - только ДУГА: на прямой траектории `parallel` и `orthogonal` дают одно тело, на R50/90° - `24674.011002723353` против `15707.963267948984`. **Сечения** идут маршрутом API7, и это следует из состава обязательных строк: цепочек соответствия сечений в API5 нет вовсе, а `AddCoupling`/`CouplingsCount` документированы и измерены (`KompasAPI7.CouplingClass`, `CouplingsCount = 1`). Фабрика документирована для приклеенного типа (`ilofts_add.html` перечисляет `o3d_bossLoft`/`o3d_cutLoft`), поэтому используется 31, а не базовый 30. **Оболочка** идёт маршрутом API5 `o3d_shellOperation=43`; `thin_direction` (в схеме именно это имя - оно же в контракте записи; прежнее `direction` в этом документе было расхождением документа со схемой, исправлено 20.09.2026) подтверждено дважды - справкой (`ksshelldefinition_thintype.html`: TRUE внутрь, FALSE наружу) и объёмом на обоих API (`21632` внутрь, `24832` наружу при t=2). `tangent_faces` ОБЪЯВЛЕН, но `true` отвергается именованным `CAPABILITY_UNAVAILABLE`: у API5 `ksShellDefinition` члена «касательные грани» нет вовсе, а молчаливое игнорирование вернуло бы успех за работу, которой не было. **Пустой список `face_refs` отвергается до COM**: измерено на ОБОИХ API, что при пустом списке операция принимается (`Create`/`Update = true`), но тело не меняется - объём остаётся `80000` при 6 гранях, тогда как открытая оболочка даёт `21632` при 11. Ожидание наряда `36224` («замкнутая оболочка») **не подтвердилось ни на одном API** и остаётся названным расхождением, а не закрытым режимом.

Sketch entities v1: line(start/end), circle(center/radius), arc(center/radius/start_deg/sweep_deg), rectangle(origin/width/height), polyline(points/closed), spline(points/closed). Все в sketch-local мм. Отрицательный sweep имеет определённое направление. Контроль отсутствия нулевых длин и случайно открытого профиля.

Полилиния и сплайн - ОДИН объект каждая, а не набор отрезков (изменено 08.10.2026, блок G2). Полилиния рисуется `ksPolylineByParam` с блоком `ksPolylineParam` (`closed` - собственный признак замкнутости; `ksPolyline` параметра замкнутости не имеет вовсе); сплайн - кривой Безье `ksBezier` + `ksBezierPoint` + `ksEndObj`, то есть кривой ЧЕРЕЗ заданные вершины. Поля `degree` и `on_poles` не объявлены: у `ksBezier` нет ни порядка, ни признака «по полюсам», а объявленное и неприменённое поле - тот же дефект, что обещанная и невыполненная возможность. Маршрут `ksNurbs` измерен и отвергнут: его узлы - полюса, и замкнутая кривая уходит внутрь контура на проценты (объём 6045,2 против 6283,19 аналитических на замкнутом 16-угольнике R=20), тогда как Безье даёт 6279,53. Чтение возвращает ОДНУ строку на объект: `kind` - измеренное имя вида (`ksDrPolyline`, `ksDrBezier`), рядом `entity_kind` в словаре входного контракта (`polyline`, `spline`), плюс `points_count` и `closed`; `collection_counts` несёт `view<n>.poly_lines`, `view<n>.beziers`, `view<n>.nurbses`. Непрочитанное поле - `null` с причиной в `notes`, а не ноль. Поля чужого вида в примитиве отклоняются по имени.

Пределы эскизного вызова (08.10.2026): `entities` - 5000 примитивов на вызов, `points_mm` - 2000 вершин на примитив. Оба числа заданы СХЕМОЙ MCP, а не ядром, живут в одном месте (`KompasMcp.Contracts.SketchLimits`) и выбраны измерением: это наибольшие проверенные объёмы, чей худший замер укладывается в половину бюджета синхронизации (15 с). Превышение - `INVALID_ARGUMENT` до COM.

Площадь профиля со сплайном на стороне сервера НЕ считается: `profile_area_mm2` = `null` с причиной, а проверка объёма выдавливания помечается в `unverified_aspects` («посчитать нельзя»), а не `passed=false`. Собственной аппроксимации кривой сервер не делает.

Наблюдаемость профиля (09.10.2026, наряд `SKETCH_PROFILE_DIAGNOSIS`). Причина пустой площади НАЗЫВАЕТСЯ и называет МЕСТО: `kompas_edit_sketch` отдаёт необязательное `profile_area_unavailable` — причину от `ProfileArea.Compute` с номерами примитивов (нумерация с нуля, в порядке передачи в профиль) и координатой точки дефекта; поле равно `null` ровно тогда, когда площадь вычислена. `kompas_finish_sketch` публикует свой разбор входа необязательными `profile_input_check` (`passed` / `failed` / `not_available`) и `profile_input_reason` (тот же текст); `passed` означает «вход согласован по анализу СЕРВЕРА», а не подтверждение ядра, поэтому `profile_closed_confirmed` остаётся `false` всегда. При `require_closed_profile=true` и `failed` вызов НЕ отказывает — первой строкой `warnings` приходит предупреждение; решает выдавливание. Отказ `SetSketch=false` у выдавливания несёт в `details` тот же набор чтений, что снимок `Create()=false`, в части, применимой до создания признака (состояние эскиза, `sketch_profile_entities`, `sketch_profile_area_mm2`, `sketch_profile_area_unavailable`, код ошибки КОМПАС), и называет причину профиля ПЕРВОЙ — как анализ ВХОДА сервером, а не как ответ ядра. Сервер профиль клиента не правит и в `edit_sketch`/`finish_sketch` по своему анализу не отказывает. Обоснование — `docs/decisions/adapter-sketch.md#profile-input-diagnosis`, `#finish-sketch-input-check`, `#set-sketch-refusal`.

Вставка контура из файла фрагмента (`.frw`) в эскиз в объём не входит: справка описывает вставку в графический документ и ни на одной странице не описывает документ-эскиз, а измеренный `ksFragmentDefinition` на редакторе эскиза не возвращает управления. Инструмент не публикуется.

Параметрические размеры и ограничения эскиза - отдельная capability. Создание геометрии по координатам не называть полностью constrained sketch. `update_feature` поддерживает сначала выдавливание, отверстие и радиус скругления; неподдержанный тип возвращает ошибку без изменения. Не удалять/перестраивать произвольную историю незаметно.

Отверстие с резьбой: использовать структурную спецификацию `{kind:metric, nominal_diameter_mm:5, pitch_mm:0.8, depth_mm:10, handedness:right, representation:cosmetic|native|nominal_envelope}`. Указывать реально реализованный representation. Диаметр резьбы не равен диаметру сверла под метчик. `kompas_create_hole` можно добавить как типизированную композицию sketch+cut с отдельными метаданными резьбы; это должно быть отражено в результате.

После каждой мутации: проверить наличие признака и ожидаемое изменение геометрии, а не только bool Create. Для требуемого изменения объёма сравнить до/после с допуском; допускаются явные операции без изменения объёма, например изменение имени.

## 2.7. Сборки - P3

| Инструмент | Параметры и поведение |
|---|---|
| `kompas_list_components` | recursive, include_suppressed, include_hidden, cursor; экземпляры с parent_id, transform, source_path |
| `kompas_insert_component` | assembly document_id, file_path, transform, fixed=true; новая instance_ref |
| `kompas_set_component_transform` | instance_ref, transform, coordinate_space; проверить фактическое положение после rebuild |
| `kompas_replace_component` | instance_ref, new_file_path, preserve_transform=true; отдельная проверка refs и BOM |
| `kompas_check_intersections` | explicit target sets, contact_policy, tolerance_mm, limit; AABB+exact ядро |
| `kompas_check_positions` | instance_refs, transforms[], exclude_instance_refs; выполняется на scratch/checkpoint-копии, результат дискретный |
| `kompas_extract_bom` | recursive, filters, grouping, classification_rules, optional output_path/format json/html | 
| `kompas_validate_references` | allowed model roots, resolve_relative=true; missing/external/cycles |

set_transform не считается успешным по одному возврату SetPlacement: перечитать transform и bbox. Провал движения не маскировать созданием второй детали. Для check_positions временные вставки допустимы в изолированной копии и перечисляются как артефакты проверки; исходную сборку не менять.

Пример проверки пересечений: касание двух пластин по Z=1 при толщине1 - contact; перекрытие0,25 - overlap; разнесение10 - clear. Ошибка COM - unknown, не clear.

### 2.7.1. Пересечения и зазоры между компонентами (блок G1, 08.10.2026)

Таблица выше - редакция ПЛАНА: имена в ней (`kompas_set_component_transform`,
`kompas_check_intersections`) в поставке не заведены, а `AABB+exact ядро` из её последней строки
нарядом G1 прямо запрещено (старые пороги 0,005/0,015 мм теряли малые пересечения). Действующие
контракты блока G1:

| Инструмент | Параметры и поведение |
|---|---|
| `kompas_check_interference` | `document_id`, `component_refs` (необязательно; по умолчанию все адресуемые компоненты верхнего уровня; не менее двух РАЗНЫХ), `check_tangent` (bool, умолчание false), `include_faces` (bool, умолчание false), `timeout_ms`. READ: `requires_operation_id: false` |
| `kompas_measure_gap` | `document_id`, `object1` и `object2` - каждый `{component_ref}` или `{component_ref, face_index}`, `timeout_ms`. READ: `requires_operation_id: false` |

**Что возвращает `kompas_check_interference`.** `pairs_checked`, `pairs` (по строке на пару:
`component_a`, `component_b`, `intersecting`, `volumetric`, `intersections` с `body_a`/`body_b`/`type`
и, при `include_faces`, номерами пересекаемых и совпадающих граней каждого тела в нумерации
`FaceCollection`, `basis`), `check_tangent` эхом и в смысле, `route`, `revision`, `notes`.

**Что возвращает `kompas_measure_gap`.** `measure_result` (имя из `ksMeasureResultEnum`),
`min_distance_mm` и `min_points_mm`, `angle_deg` при `is_angle_valid`, `units_basis`, `route`,
`revision`, `notes`.

**Правила, отличающие эти инструменты от «просто вызова ядра».**

- `NULL` от `ksBody.CheckIntersectionWithBody` - ДОКУМЕНТИРОВАННЫЙ ответ «пересечений нет»
  (`ksbody_checkintersectionwithbody.html`: «Интерфейс ksIntersectionResult - в случае успеха, NULL -
  если пересечений нет»), и он даёт `intersecting = false` с основанием
  `kernel_null_documented_as_no_intersection`. COM-исключение - НЕ «нет пересечений»: пара остаётся
  НЕИЗВЕСТНОЙ (`intersecting = null`) с основанием `kernel_call_failed`, а остальные пары считаются.
- `itBody` (4) - объёмное пересечение; `itTangentPoint` (1), `itTangentCurve` (2),
  `itTangentSurface` (3) - касания, и они появляются только при `check_tangent = true`.
- Непрочитанное расстояние и непрочитанный отрезок приходят как `null` с причиной в `notes`, а не
  как `0`: справка оговаривает «Система определяет значение расстояния между объектами (если оно не
  нулевое)».
- Единица `Lmin` и точек справкой НЕ названа: `units_basis` называет её допущением, а живая строка
  INT-04 сверяет числа с аналитически известным зазором.
- Адресация - только компоненты ВЕРХНЕГО уровня; вложенный компонент отвергается
  `CAPABILITY_UNAVAILABLE`, потому что `ksDocument3D.PartCollection(true)` перечисляет компоненты
  плоско и адреса API5 у вложенного нет.
- Документ не-сборка - `WRONG_DOCUMENT_KIND` (см. `docs/decisions/contracts.md#wrong-document-kind`).
- Серия положений компонента отдельным инструментом НЕ вводится: она делается связкой с
  `kompas_set_component_placement` и повторным вызовом проверки на каждом шаге.

### 2.7.2. Удаление компонента сборки (наряд `COMPONENT_DELETE`, 12.10.2026)

| Инструмент | Параметры и поведение |
|---|---|
| `kompas_delete_component` | `document_id`, `expected_revision`, `component_ref` (ссылка из `kompas_list_components`), `confirm_dependents` (bool, умолчание false). MUTATION: `requires_operation_id: true` |

**Что возвращает.** `component_ref` (удалённого), `source_path` (файл-источник, НЕ удаляется),
`dependent_mates` (строки перечня `kompas_list_mates`), `dependent_mates_disposition` (ИЗМЕРЕННАЯ судьба
зависимых сопряжений), `components_before`, `components_after`, `verification`, `warnings`.

**Правила, отличающие этот инструмент от «просто вызова `DeleteObject`».**

- Маршрут - документированный `ksDocument3D.DeleteObject(obj)`
  (`ksdocument3d_deleteobject.html`: «Удалить объект: деталь, операцию, сопряжение»; «Удалить можно
  любой трехмерный объект»). Живое измерение - `docs/04` §4.78, проба DC.
- **Удаляется ВХОЖДЕНИЕ в сборку, а не файл детали.** Файл-источник не трогается; результат называет
  `source_file_untouched`.
- **Только компонент верхнего уровня.** Вложенный компонент - `CAPABILITY_UNAVAILABLE` с причиной
  (`ksDocument3D.PartCollection(true)` перечисляет компоненты плоско, и API5 его не адресует; размещение
  и замена источника вложенного работают маршрутом API7 - см. 2.7.3). Ссылка устарела или чужая -
  `STALE_REFERENCE` ДО обращения к COM. Документ не-сборка -
  `WRONG_DOCUMENT_KIND` (то же расхождение с прочими командами C1, что у блока G1: см.
  `docs/decisions/contracts.md#wrong-document-kind`).
- **Зависимые сопряжения перечисляются ДО удаления ДВУМЯ документированными маршрутами**, и оба
  обязаны сойтись: перебор `MateConstraintCollection` с проверкой `IMateConstraint3D.BaseObject1/2` →
  `IModelObject.Part` (совпадение ТОЛЬКО по тождеству RCW - имя и файл две вставки одного файла не
  различают) и ответ ядра `IMateConstraints3D.ObjectConstraints(компонент)`. Расхождение - ОТКАЗ
  `CAPABILITY_UNAVAILABLE`: перебор может НЕДОСЧИТАТЬ, а удаление по короткому списку унесло бы
  компонент при живом сопряжении. Правило вынесено в ЧИСТУЮ функцию `DependentMates.Decide`.
- **Есть зависимые и `confirm_dependents=false`** - отказ `DEPENDENT_FEATURES` с перечнем в
  `details.dependent_mates`, БЕЗ обращения к COM: состав сборки не меняется.
- **Подтверждение по факту.** После `DeleteObject()==true` состав перечитывается: компонентов стало на
  один меньше, ушёл ИМЕННО адресованный (по источнику и размещению, а не по порядковому номеру -
  номера остальных сдвигаются), остальные на месте с прежними размещениями. Правило вынесено в ЧИСТУЮ
  функцию `ComponentRemoval.Decide`. `true` без подтверждения - не успех: отказ `VERIFICATION_FAILED` с
  частичными эффектами. Два компонента с ОДНИМ источником и ОДНИМ размещением неразличимы - это НАЗВАНО
  отметкой `addressed_instance_indistinguishable`, а не выдано за подтверждённое.
- **Судьба зависимых сопряжений ИЗМЕРЯЕТСЯ и называется.** ИЗМЕРЕНО (проба DC): ядро удаляет зависимые
  сопряжения ВМЕСТЕ с компонентом (сопряжений 1 → 0), недействительных остатков не наблюдалось. Если
  ожидаемое «минус зависимые» не подтвердилось, это НАЗВАНО в `dependent_mates_disposition` и в
  `verification.unverified_aspects`, а не выдано за удалённые сопряжения.
- **Ссылки.** После удаления порядковые номера остальных компонентов сдвигаются: ревизия поднимается, и
  ВСЕ ссылки на компоненты прежней ревизии устаревают. Их надо перечитать `kompas_list_components`.
- Сверка перестроения (`REBUILD_SETTLE`) выполняется как у прочих мутаций над телом.

### 2.7.3. Компонент ВНУТРИ подсборки (наряд `ASM_NESTED_COMPONENTS`, 10.11.2026)

| Инструмент | Что делает вложенная ссылка |
|---|---|
| `kompas_list_components` (recursive=true) | выдаёт такие ссылки и читает вложенные строки |
| `kompas_set_component_placement` | принимает: адрес - путь, запись маршрутом API7 |
| `kompas_replace_component` | принимает: адрес - путь, замена маршрутом API7 |
| `kompas_save_document` | ссылку не принимает; на сборке с подсборками называет записанные файлы подсборок |
| `kompas_delete_component`, `kompas_check_interference`, `kompas_get_bom`, `kompas_set_dismantle`, `kompas_pattern_grid`, `kompas_pattern_circular` | отвергают `CAPABILITY_UNAVAILABLE` с причиной: эти маршруты идут через API5 и плоский `PartCollection(true)` |

**Адрес.** Ссылка `component:` вложенного компонента несёт ПУТЬ индексов
(`component:<uuid>/0/1`): уровень за уровнем - номер в `IPart7.Parts` → `IParts7.Part(index)` от
верхней сборки. Формат расширен АДДИТИВНО: у компонента верхнего уровня пути нет, и все прежние
ссылки остаются валидными. Ссылка разрешается путём ЗАНОВО, а не по сохранённому указателю, и
экземпляр сверяется по `IPart7.Reference` (измерено: он переживает и запись размещения, и замену
источника). Путь, который не разрешается, и путь, приведший к другому экземпляру, - `STALE_REFERENCE`;
`LoadState`, отличный от `ksLCompletely`, - `CAPABILITY_UNAVAILABLE` (`ksloadstateenum.html`: «Компонент
не загружен … Редактировать нельзя»).

**Размещение.** `IPart7.Placement` (свойство только для чтения) → `IPlacement3D.InitByMatrix3D` →
`IPart7.UpdatePlacement(false)` → перестроение родителей → `ksDocument3D.RebuildDocument`. Успех
называет ПЕРЕЧИТЫВАНИЕ: `IPart7.Placement.GetMatrix3D` (12 значимых элементов, допуск 0.01 мм) равно
записанному. ИЗМЕРЕНО: `UpdatePlacement` отвечает `false` на применённой записи, поэтому его BOOL
признаком успеха не является.

**Система координат.** `transform` вложенного компонента - ЛОКАЛЬНАЯ система координат в его родителе,
а не координаты документа: измерено, что `GetSummMatrix(родитель, компонент)` отвечает те же числа и
начало родителя не прибавляет. Поэтому `matrix` вложенной строки `kompas_list_components` и
`placement_before/after_matrix` ответа - тоже локальные: у подсборки в (100,0,0) запись (0,0,20)
читается как (0,0,20), а не (100,0,20).

**Сохранение.** Правка вложенного переживает сохранение ТОЛЬКО верхней сборки, и при этом
ЗАПИСЫВАЕТСЯ файл подсборки (измерено: сдвигаются размер и время записи). Поэтому ответ
`kompas_save_document` несёт аддитивное поле `saved_subassembly_files` - файлы подсборок, которые
записало ИМЕННО это сохранение; файл, отметка которого не сдвинулась, не называется, а несверенная
отметка названа в `warnings`. Признака `IPart7.NeedRebuild` в интероп-сборке нет (ошибка компиляции),
поэтому перед сохранением сборки с подсборками перестроение ждётся по бюджету (3 × `RebuildDocument`
с паузой 300 мс).

**Отказы.** `INVALID_ARGUMENT` до COM - вырожденный кадр; `STALE_REFERENCE` - адрес не найден или
указывает на другой экземпляр, а также ссылка прежней ревизии; `CAPABILITY_UNAVAILABLE` - компонент
не загружен, ссылка выпущена для ДРУГОГО документа, маршрут идёт через API5; `GEOMETRY_FAILED` с
`partial_effects` - запись прервалась COM-исключением; `VERIFICATION_FAILED` с `partial_effects` и
`details.failure_snapshot` - матрица или источник не перечитались. Отсутствующий файл-источник -
`DOCUMENT_NOT_FOUND`, как во всех инструментах сборки (кода `FILE_NOT_FOUND` в продукте нет).

## 2.8. Экспорт - P4

Таблица ниже - редакция ПЛАНА: `kompas_export_flat_dxf`, `kompas_export_sheet_unfold`,
`kompas_validate_export` и `kompas_prepare_package` в поставке не заведены. Действующие имена
реестра: `kompas_export_step`, `kompas_export_stl`, `kompas_import_step`, `kompas_export_image`,
`kompas_export_iges` и `kompas_export_sheet_metal_flat_dxf` (последнее - только развёртка листовой
детали, `SMB-09`; плоская деталь без листового тела не выгружается).

Вид развёртки в ответе назван явно: `unfold_kind = native_sheet_metal`. Маршрут строит собственную
развёртку ядра (`IAssociationView.Unfold`, справка `iassociationview_unfold.html` - «Листовая деталь в
разогнутом виде»), поэтому второго вида из ТЗ §1.11 - `calculated_prototype` - продукт не строит и
называть не может: это `LIMIT`, а не непроверенное поле. Поле появляется только у выгрузки, дошедшей
до файла; отказ `INVALID_ARGUMENT` с `details.field = body_ref` на теле без листовых признаков ответа с
полем не имеет.

| Инструмент | Параметры | Особенности |
|---|---|---|
| `kompas_export_step` | document_id, output_path, overwrite=false, validation_level | Результат содержит фактически достигнутую проверку |
| `kompas_export_stl` | document_id, target_path, binary, max_edge_length_mm, normal_angle_deg | Файл STL; вид файла определён по содержимому, число треугольников прочитано ИЗ ФАЙЛА, габарит сверен с телом |
| `kompas_import_step` | application_id, input_path, desired_kind auto/part/assembly, target_path|null | `created_document_ids` — идентификаторы документов Хоста (принимаются `kompas_get_context`/`kompas_list_documents`); `target_path` применяется документированным `ksDocument3D.SaveAs`; неудачный импорт не оставляет зарегистрированных документов |
| `kompas_export_flat_dxf` | part document_id, face_ref|null, output_path, tolerance_mm, kerf_compensation=false | Только доказанно плоская деталь постоянной толщины |
| `kompas_export_sheet_unfold` | document_id, method native/calculated, bend_parameters, output paths | Дополнительная capability; без поддержки вернуть ошибку |
| `kompas_export_image` | document_id, view, pixel_size, output_path | Растр документа; состояние камеры и источник явно |
| `kompas_validate_export` | artifact_id, requested checks | Не подменять геометрический roundtrip структурной проверкой |
| `kompas_prepare_package` | document_id, destination, formats, classification_rules, overwrite=false | Сценарий: references→BOM→exports→verify→manifest; partial и failed стадии видны |

Для выданного артефакта обязательны source_revision и SHA256. Экспорт в процессе изменения документа должен быть сериализован; итоговый пакет не смешивает разные ревизии.

## 2.9. Ограниченные сценарии - P5 (действующий контракт с 29.10.2026, наряд `SCENARIO_RUN`)

`kompas_run_scenario` оркеструет УЖЕ зарегистрированные инструменты на стороне сервера: каждый шаг
идёт тем же путём, что обычный вызов (та же проверка схемы аргументов, `expected_revision`, журнал
операций и форма ответа). Своей копии проверок у сценария нет.

| Поле | Смысл |
|---|---|
| `scenario_version` | Версия плана. Поддерживается 1; иная отвергается до первого шага |
| `document_id` | Документ плана; подставляется в шаги, которые объявляют это поле |
| `operation_id` | Родительский идентификатор: от него выводятся `operation_id` шагов |
| `checkpoint_policy` | `document_copy` — копия перед первым изменяющим шагом: деталь — копия файла, сборка — копия графа зависимостей; `none` — без копии (`none` запрещён при `restore_checkpoint`) |
| `external_parts` | `copy` (по умолчанию) — компоненты сборки копируются, ссылки копии ведут внутрь её каталога; `read_only` — компоненты не копируются, ссылка остаётся на файле клиента и контрольная точка его НЕ защищает. На детали не влияет |
| `on_error` | `stop` — остановиться на отказавшем шаге; `restore_checkpoint` — попытаться вернуть документ из копии |
| `steps` | Массив `{step_id, tool, arguments}`, не больше 100 |

**Ссылки.** Значение поля шага можно задать ссылкой `{"from_step":"s1","field":"result.sketch_ref"}`
либо `{"from_step":"s1","field":"revision.after"}` (ревизия после шага). Разрешены только ссылки
назад, на уже выполненные шаги: ссылка вперёд, на себя или на несуществующий шаг отвергается ДО
первого шага, с указанием шага и поля, без единого эффекта.

**Запреты шага.** Никакого eval, импортов, файлового ввода-вывода, shell, сети и произвольных
циклов. Шаг не вызывает вложенный сценарий, файловые операции, открытие и закрытие документов и
управление сеансом — отказ до выполнения. Остальные инструменты реестра разрешены.

**Ответ.** По каждому шагу: `step_id`, `tool`, `status` (`succeeded|failed|skipped`), производный
`operation_id`, `revision_before/after`, `result` (компактная часть: без `diagnostics`, списки до 5
элементов, строки до 300 символов, факт обрезки — `result_truncated`), `error`. По сценарию:
`status`, `failed_step`, `partial_effects` (шаги, успевшие изменить документ), `checkpoint`,
`restore` (`attempted`, `succeeded`, `document_id_after`, `revision_after`, `copy_path`, `reason`).

**Это не транзакция.** Успешные шаги до отказавшего остаются в модели; так и сказано в ответе.
`restore_checkpoint` — попытка восстановления с ОТДЕЛЬНЫМ подтверждённым результатом: документ
закрывается без сохранения, копия открывается заново, и у восстановленного документа ДРУГОЙ
`document_id`. Чертёж копией не восстанавливается — отказ до выполнения (у чертежа нет графа
зависимостей). Сборка восстанавливается из копии графа (наряд `ASSEMBLY_CHECKPOINT`).

**Где лежит результат.** После снятия контрольной точки план продолжается В КОПИИ: изменяющие шаги,
их ревизии и итог относятся к файлу копии. Ответ называет её путь полем `document_path` (и
`checkpoint.path`), рядом с `document_id_after`; файл клиента при этом не изменён побайтно.
Документированного инструмента, который вернул бы результат из копии в файл клиента, нет — это
сказано и в описании инструмента, и здесь, чтобы клиент не искал правку в своём файле.

**Отказ контрольной точки.** Причина у всех отказов одна: `reason = copy_not_written`. Конкретика —
в `details.cause` (`component_file_missing`, `component_dirty`, `graph_too_large`, `disk_space`,
`copy_not_verified`, `manifest_not_written`, `drawing_not_in_policy`,
`reopen_failed`, `graph_not_read`, `copy_folder_unavailable`, `copy_not_saved`,
`top_refs_not_reassigned`, `revision_not_read`), поимённый перечень — в `details.files`. Причина и
перечень доходят до клиента и в отчёте шага, и на верхнем уровне ответа (поля `checkpoint_cause`,
`checkpoint_files` в `error.details`). Отказ, случившийся ДО `SaveAs` живого документа, каталога не
оставляет; отказ ПОСЛЕ него каталог не удаляет и называет состояние: `document_id_after`, путь копии
и прямую фразу, что документ теперь на копии, а файл клиента не изменён. `copy_not_verified`
наступает ПОСЛЕ `SaveAs`: копия снята, документ остался на копии, каталог остался, файл клиента
прежний; `document_id_after` в этом ответе — идентификатор документа, открытого на копии после
проверки (на `reopen_failed` его нет вовсе: документ закрыт).

Параметрические циклы можно добавить позже как декларативный bounded repeat с явным верхним
пределом. Не начинать с execute_python_script или универсальной строки COM-кода.
Решения и измерения — `docs/decisions/scenario.md`.

## 2.10. Иллюстративный запрос

```json
{
  "document_id": "doc-uuid",
  "expected_revision": 7,
  "operation_id": "35fc1d4a-58a4-441c-91dc-108426c0ce5a",
  "sketch_ref": "sketch-uuid",
  "operation": "base",
  "depth_mm": 10,
  "direction": "positive"
}
```

Повтор с тем же operation_id не создаёт второе выдавливание. После успешной операции возвращается новая ревизия и refs. После внешнего изменения до выполнения - REVISION_CONFLICT без частичных эффектов.

## 2.11. Переменные детали и параметры операций (блок G3, 10.10.2026)

Профиль `variables-bind-minimal-v1`, очередь G3. Три инструмента; эталон приёмки строит геометрию
(плита 100×80×10 = 80000 мм³ и отдельное тело 20×20×10 = 4000 мм³) сам, а переменные и привязки создаёт
ПРОДУКТ.

| Инструмент | Параметры и поведение |
|---|---|
| `kompas_create_variable` | `document_id`, `expected_revision`, `name` (латиница/цифры/`_`), `value` (конечное число), `note` (необязательно), `expression` (необязательно), `external` (bool, умолчание true), `operation_id`. МУТАЦИЯ |
| `kompas_list_feature_parameters` | `document_id`, `feature_ref` (ссылка из `kompas_list_features`). READ: без `operation_id` и `expected_revision`, ревизию не меняет |
| `kompas_bind_parameter` | `document_id`, `expected_revision`, `feature_ref`, `parameter_name` (ТОЧНОЕ `name` из предыдущего), `expression` (непустая строка), `expected_volume_mm3` (необязательно), `operation_id`. МУТАЦИЯ |

**Что возвращает `kompas_create_variable`.** `name`, `value`, `expression`, `external`, `note` - все
ПРОЧИТАННЫЕ из заново полученной `ksPart.VariableCollection`, а не эхо запроса; рядом запрошенные
`requested_*`, `read_back_verified`, `revision_before`/`revision_after`, `verification` с проверками
`name_read_back`/`value_read_back`/`expression_read_back`/`external_read_back`, `diagnostics`.

**Что возвращает `kompas_list_feature_parameters`.** `feature_ref`, `feature_name`, `total`, `revision`,
`parameters` - по строке на переменную-параметр: `ordinal`, `name`, `display_name`, `parameter_note`,
`value`, `expression`, `external`, `diagnostics`. Непрочитанное поле - `null` с причиной, а не `0` и не
пустая строка.

**Что возвращает `kompas_bind_parameter`.** `parameter_name`, `parameter_note`, `expression_read_back`,
`value_after`, `rebuild_succeeded`, `volume_before_mm3`, `volume_after_mm3`, `volume_delta_mm3`,
`expected_volume_mm3`/`expected_volume_matched`, ревизии, `verification` с проверками
`expression_read_back`/`value_computed`/`rebuild_succeeded`/`volume_after_bind`, `diagnostics` и
`warnings`.

**Правила, отличающие эти инструменты от «просто вызова ядра».**

- **Параметр адресуется ТОЧНЫМ ИМЕНЕМ** (`name`), а не значением и не позицией. Ноль или несколько
  совпадений - `INVALID_ARGUMENT` с перечнем доступных имён, и запись НЕ выполняется. Причина названа:
  у параметров операции по значению различить их нельзя (`docs/04_KOMPAS_API_NOTES.md` §4.64).
- **Пустое выражение отвергается до COM** (`INVALID_ARGUMENT`): ядро его не поддерживает - запись пустой
  строки сообщает об успехе, выражение остаётся прежним, а переменная покидает коллекцию. Если
  `expression` у `kompas_create_variable` не задано, ставится константа, равная `value`. Снятие
  привязки - `kompas_bind_parameter` с числовой константой; отдельного режима нет.
- **Имя проверяется ДО записи** (`IPart7.IsVariableNameValid`), и существующее имя не перезаписывается.
- **«Создана, но не внешняя» и «создана, но нет в коллекции»** - названные отказы с последствиями
  (`partial_effects`), а не ложный успех.
- **«Записано» и «применилось» - разные утверждения:** ответ привязки строится перечитыванием выражения
  и вычисленного значения из заново полученного признака после `ksDocument3D.RebuildDocument`; иначе -
  названный отказ с `revision_after` в `details`. Выражение считает КОМПАС; собственного вычислителя
  сервер не содержит.
- **`expected_volume_mm3`** - заявленное ожидание: несовпадение даёт непройденную проверку и
  предупреждение, а не отказ; несравнимая величина уходит в `unverified_aspects`.
- **Вне объёма, не как долг:** удаление и переименование переменных, функциональные и интервальные
  переменные, таблица переменных `IVariableTable`, переменные компонентов сборки и привязка размеров
  эскиза (наряд `OMEGA_G6_SKETCH_CONSTRAINTS_DEVELOPER_PROMPT.md`, после выпуска 0.7.0).

## 2.12. Общие поля ОТКАЗА мутации (10.10.2026)

Любой отказ МУТАЦИИ (ответ `status: failed`) несёт в `error.details` общие поля; они одинаковы для
всех инструментов, поэтому описаны здесь, а не в каждом инструменте.

| Поле | Смысл |
|---|---|
| `control_copy` | строка для человека: «снята: <путь>» либо «не снята (причина)» |
| `control_copy_made` | снята ли контрольная копия перед мутацией |
| `control_copy_path` | путь копии; присутствует в КАЖДОМ отказе с частичным эффектом |
| `restore_attempted` | была ли попытка вернуть файл документа из копии |
| `restore_decision` | код решения (намерение): `copy_not_made`, `document_read_only`, `copy_kept_document_open`, `failure_before_com`, `restore_from_copy` |
| `restore_decision_reason` | текст причины (прежнее содержимое `restore_decision`) |
| `restored` | вернулся ли файл документа |
| `restore_failure` | причина неудачи восстановления, если она была |
| `rollback_scope_code` | `nothing_rolled_back` / `file_restored` / `file_restore_failed` |
| `rollback_scope` | то же словами; в каждом отказе с частичным эффектом сказано, что модель в памяти КОМПАСа не откатывается |
| `feature_left_in_tree` | остался ли в дереве признак, созданный отказавшей мутацией (измеряется по числу признаков до и после); `false` у документа без дерева признаков модели (чертёж) |
| `feature_left_in_tree_note` | присутствует, когда поле выше `false` не по измерению: «не измерено» (число не прочитано) либо «неприменимо: у чертежа нет дерева признаков модели» |
| `feature_ref` | ссылка на оставшийся признак — удаляется `kompas_delete_feature` без свежего `kompas_list_features` |
| `revision_after` | ревизия документа на момент отказа (модель в памяти не откатывалась) |

**Смена поведения (0.7.0).** Файл документа, ОТКРЫТОГО В КОМПАС, больше НЕ перезаписывается из
контрольной копии: `restore_attempted: false`, `restore_decision: copy_kept_document_open`. Копия
сохраняется, откат делается вручную (`docs/operator-guide/control-copies.md`). Решение и измерение -
`docs/decisions/files.md#control-copies`, `docs/04_KOMPAS_API_NOTES.md` §4.65.

**Смена значения поля (0.11.0, MINOR).** Код решения `file_restored` переименован в
`restore_from_copy`: `restore_decision` называет НАМЕРЕНИЕ, исход выражают `restored` и
`rollback_scope_code`. Ветка «документ открыт в КОМПАС» перестала зависеть от `partial_effects`:
открытый файл не перезаписывается ни при каком отказе. Решение -
`docs/decisions/files.md#control-copy-open-doc`.

**Смена кода отказа (0.7.0).** `kompas_connect` с `mode=attach` при НУЛЕ записей КОМПАС отвечает
`APPLICATION_DISCONNECTED` (с полем `reason`) вместо `AMBIGUOUS_APPLICATION`; последний остаётся
только для случая, когда экземпляров КОМПАС действительно больше одного.

## 2.13. Снимок модели: размер без параметров и свойства грани (10.10.2026)

**`kompas_export_image`.** Без `resolution` и `scale` размер ПОДБИРАЕТСЯ сервером в два прохода:
пробный снимок в память, затем итоговый с вычисленным `extScale` так, чтобы длинная сторона была
около `long_side_px` (по умолчанию 1024; пределы 16..1600). Снимок без параметров занимает примерно
вдвое больше времени. Явные `resolution`/`scale` сервер не трогает; `long_side_px` вместе с ними —
`INVALID_ARGUMENT` до COM. Новые поля ответа: `sizing` (`explicit` | `auto_two_pass`),
`probe_long_side_px`, `applied_scale`, `target_long_side_px`, `sizing_note`. Промах дальше 10 % от
цели — не отказ, а названная причина в `sizing_note`.

**`kompas_measure`.** Что читается, зависит от ВИДА цели, и каждое запрошенное, но не прочитанное
свойство называется в `unverified_aspects`. ТЕЛО: `bbox`, `volume`, `surface_area`, `centroid`
(и `mass` при плотности), а с 0.7.0 и `inertia`. ГРАНЬ: только `surface_area`; `bbox` у грани не
читается — берите у тела; `volume`/`mass`/`inertia` не применимы. РЕБРО: не читается ни одно.

## 2.14. Экспорт STL и моменты инерции (блок G5+G7, 10.10.2026)

Профиль `export-inertia-minimal-v1`, очередь G5+G7. Один новый инструмент и одно новое необязательное
свойство; существующее поведение `kompas_measure` не меняется (MINOR).

**`kompas_export_stl`.** `document_id`, `expected_revision`, `target_path`, `binary`,
`max_edge_length_mm` (> 0), `normal_angle_deg` (> 0). Мутация ФАЙЛА: `operation_id` обязателен,
`expected_revision` проверяется до конвертера, ревизия модели не двигается. Документ — деталь; сборка
и чертёж дают `WRONG_DOCUMENT_KIND`. Путь судит политика корней Host'а до COM (`PATH_NOT_ALLOWED`);
неверные `length`/`angle` — `INVALID_ARGUMENT` до COM; формат вне `D3FormatConvType` —
`FORMAT_UNAVAILABLE`; отказ конвертера, отсутствующий или пустой файл — `EXPORT_FAILED`.

**Что подтверждается.** Файл на диске (существование, размер), число треугольников ИЗ ФАЙЛА и способ
его чтения (`triangle_count_source`: `binary_header` или `text_facet_lines`), габарит триангуляции
против габарита ТЕЛА (`GetGabarit(full=false)`) в допуске, равном `max_edge_length_mm`. Уровень
`geometry_checked` — габарит совпал, иначе `structure_checked`. Возврат конвертера `true` без файла
успехом НЕ считается.

**Вид файла определяется по содержимому, а не по запросу.** ИЗМЕРЕНО: на целевой сборке
`formatBinary` даёт вид, ОБРАТНЫЙ справке, поэтому сервер пишет документированное значение, проверяет
файл и при расхождении записывает противоположное значение один раз. Ответ называет
`binary_requested` (запрос), `file_kind_detected` (вид файла по его байтам), `format_binary_written`
(тот же вид файла булевым: `true` — файл двоичный) и `format_binary_setting_read_back` (прочитанное
обратно значение настройки `formatBinary`); расхождение настройки и файла называется в `warnings` с
объяснением, а расхождение, которое так и не удалось снять, — в `unverified_aspects`
(`binary_flag_mismatch`). Смысл `format_binary_written` уточнён 01.12.2026: прежде поле отдавало
настройку и у двоичного файла показывало `false`.

**Точность триангуляции.** `max_edge_length_mm` → `IAdditionFormatParam.length`,
`normal_angle_deg` → `.angle`; оба подтверждаются ОБРАТНЫМ ЧТЕНИЕМ (`applied_length_mm`,
`applied_angle_deg`). ИЗМЕРЕНО: на целевой сборке эти члены число треугольников STL НЕ меняют
(`length` 0.0001..10 мм и `maxTeselationCellCount` 1..10000 дают одни и те же 120 треугольников на
цилиндре r=20 h=50); требование наряда «меньше шаг — больше треугольников» снято из проверки, факт
назван строкой `EI.04b.tessellation_independence`.

**`kompas_measure` с `inertia`.** Новое необязательное свойство `inertia` в перечне `properties` и
новый необязательный аргумент `inertia_units` (`mm_kg` по умолчанию | `m_kg`). Ответ — блок
`inertia`: `units` (`mm|kg` / `m|kg`) и `system` (`central`) обязательны, группы `axial`
(`jx/jy/jz`), `centrifugal` (`jxjy/jxz/jyz`), `plane` (`jx0z/jy0z/jx0y`), `principal`
(`jx0/jy0/jz0` со своей `system: principal`) и `principal_axes` (`x`/`y`/`z`). Непрочитанное значение —
`null` с причиной в `notes`, а не ноль; интерфейс МЦХ не вернулся — отказ `INERTIA_NOT_AVAILABLE`.
Чтение `inertia` ревизию НЕ меняет и `operation_id` не требует. Единица моментов — АРГУМЕНТ вызова:
`m_kg` даёт значение в 1e6 раз меньше (момент имеет размерность масса × длина²), и это измерено.
У симметричного тела главные оси вырождены, и ядро возвращает для них нулевые векторы — это
измеренное значение, а не отказ.

## 2.15. Управляющий размер эскиза: четыре вида (доводка G6, 11.10.2026)

Профиль `sketch-constraints-minimal-v1`, очередь G6. `kompas_create_sketch_dimension` получает новое
НЕОБЯЗАТЕЛЬНОЕ поле `kind`; прежние вызовы не меняются (MINOR). Профиль `sketch-constraints-minimal-v1`
— ревизия 1.11.

**Виды.** `linear` (умолчание — размер длины на ОДНОМ отрезке, прежнее поведение), `diametral`
(на ОКРУЖНОСТИ, `value_mm` задаёт ДИАМЕТР), `radial` (на ДУГЕ или ОКРУЖНОСТИ, `value_mm` задаёт
РАДИУС), `angular` (между ДВУМЯ отрезками, `value_deg` задаёт УГОЛ). Перечень видов — в
`KompasMcp.Contracts.SketchDimensionKinds`, схема берёт его оттуда.

**Поля.** `object_ref` обязателен всегда и называет измеряемый объект по виду. `second_object_ref` —
новое поле, ОБЯЗАТЕЛЬНОЕ для `angular` и запрещённое для прочих. `value_mm` — для `linear`,
`diametral` и `radial`; `value_deg` — только для `angular`; не тот член для вида даёт
`INVALID_ARGUMENT` с перечнем чужих полей. `offset_mm` стал необязательным и принимается только у
`linear`; у прочих видов положение линии задают их собственные члены (`Angle`, `Radius`, `Xc`/`Yc`),
которые инструмент не трогает.

**Вид объекта проверяется ДО COM.** Отрезок там, где нужна окружность, и наоборот, — `INVALID_ARGUMENT`
с названным видом объекта. Чистая часть — `KompasMcp.Domain.Geometry.SketchDimensionRule`.

**Что подтверждается — по факту, а не по общей паре.** Значение размера перечитано равным
запрошенному И измеряемая геометрия перечитана равной значению. У `linear` дополнительно — совпадение
точек размера с концами отрезка (ТРИ факта). Общая пара `Create() == true && Valid != false` к размеру
не применяется и для прочих типов ограничений не ослабляется.

**Связывание — РАЗНОЕ у видов, и это измерено.** У `linear` значение двигает геометрию только через
`ksCAssociation` (партнёр — массив отрезков). У трёх новых видов ядро ассоциацию ОТВЕРГАЕТ
(`Create = false`), и значение двигает геометрию без неё: связывает размер ОПОРНЫЙ объект
(`BaseObject`, `BaseObject1`/`BaseObject2`), названный справкой. Инструмент у этих видов ассоциацию не
запрашивает.

**Ответ.** Прежние поля сохранены; добавлены `kind`, `second_object_ref`, `value_deg`, `value_unit`,
`geometry_name` (`length_mm` / `diameter_mm` / `radius_mm` / `angle_deg`), `geometry_before`,
`geometry_after` и `dimension_variable` (переменная ПРИЗНАКА ЭСКИЗА, которую клиент привязывает через
`kompas_bind_parameter`). У `angular` пара `length_*` — `null`: угол не длина.

**Названное расхождение справки.** `iradialdimension.html` пишет, что `NominalValue` радиального
размера возвращает диаметр; измерено — радиус. Диаметральный вид принят по справке, радиальный — по
измерению.

## 2.16. Удаление эскиза и вспомогательной геометрии (наряд `DELETE_SKETCH_CONTRACT`, 12.10.2026)

Новый инструмент не заводится: удаление идёт существующим `kompas_delete_feature`, имя которого
сохранено для совместимости. Изменены ЗАГОЛОВОК и ОПИСАНИЕ, а поведение расширено на два вида
объектов, ссылки на которые клиент получает из перечней.

**Что удаляется.** Признак (`kompas_list_features`), ЭСКИЗ (`kompas_list_sketches`) или объект
ВСПОМОГАТЕЛЬНОЙ ГЕОМЕТРИИ — плоскость, ось, точка (`kompas_list_aux_geometry`). Маршрут —
документированный `ksDocument3D.DeleteObject` (`ksdocument3d_deleteobject.html`: «Удалить можно любой
трехмерный объект»). Объект вспомогательной геометрии принимается ядром ТОЛЬКО после переноса
API7→API5 (`kompasobject_transferinterface.html`): измерено, что без переноса `DeleteObject`
отвечает `false` и не удаляет ничего. Способ подачи назван проверкой `deletion_target_transfer`.

**Компонент сборки — отказ ДО COM.** Ссылка вида `component` отвергается `INVALID_ARGUMENT` с
`details.use_tool = kompas_delete_component`; компонент остаётся на месте.

**Зависимые — по виду объекта.** У признака достоверного перечня в API нет, поэтому кандидаты —
признаки, идущие в дереве после удаляемого (прежнее поведение). У ЭСКИЗА перечень строится
документированным `GetSketch()` определения признака и достоверен: посторонних признаков в нём нет.
У ВСПОМОГАТЕЛЬНОЙ ПЛОСКОСТИ — эскизы, лежащие на ней (`ksSketchDefinition.GetPlane()`), сличённые с
удаляемым объектом по перенесённому тождеству. Для ОСИ и ТОЧКИ маршрута нет, и сервер называет это
прямо: «перечень неизвестен» — не то же самое, что «зависимых нет», поэтому требуется
`confirm_dependents=true`.

**Каскад измерен и назван.** Ядро уносит зависимые с собой: удаление эскиза с выдавливанием удаляет и
выдавливание (объём 24000→0, тел 1→0), удаление вспомогательной плоскости уносит лежащий на ней
эскиз; независимые объекты остаются (вторая пара эскиз+выдавливание пережила удаление первой,
`is_valid=true`). Каскад бывает ТРАНЗИТИВНЫМ: признак, построенный на зависимом (массив по
выдавливанию), уходит тоже — это названо `cascade_composition_not_confirmed`, а не выдано за
проверенное.

**Что подтверждается.** `delete_object_returned`, `object_removed` (перечитыванием коллекции:
`IsCreated()` для эскиза, счётчики коллекций для вспомогательной геометрии — тождество COM
переоткрытием не переживает), `cascade_within_candidates`, `deletion_target_transfer` и объявленное
ожидание объёма.

**Одно предложение в четырёх инструментах.** `kompas_list_sketches`, `kompas_create_sketch`,
`kompas_list_aux_geometry`, `kompas_create_aux_geometry` называют, что объект удаляется
`kompas_delete_feature` по выданной ими ссылке.

## 2.17. Условное изображение резьбы (наряд `G10_THREAD`, 20.10.2026)

Новый инструмент `kompas_create_thread` (реестр 96 -> 97). Семейство интегрировано в
`kompas_get_feature`, `kompas_list_features` (`family = thread`), `kompas_update_feature`,
`kompas_set_feature_suppressed` и `kompas_delete_feature` — своих инструментов у этих действий нет.

**Это обозначение, а не геометрия.** Винтовая поверхность не строится, объём тела и число граней не
меняются, и это ОЖИДАЕМЫЙ исход, а не отсутствие эффекта: подтверждение — наличие объекта резьбы в
дереве и параметры, ПРОЧИТАННЫЕ из модели, а не `Update()/Create() = true` и не эхо запроса. Если
объём или число граней изменились, вызов отказывает, а не объявляет успех. Строка
`unverified_aspects` говорит об этом прямо, отдельной фразой, а не общей оговоркой.

**База — ровно одна форма.** `edge_ref` — круговое ребро, принадлежащее цилиндру; `face_ref` —
цилиндрическая грань. Обе формы или ни одной — `INVALID_ARGUMENT` до COM. При базе-грани начальная и
конечная границы ОБЯЗАТЕЛЬНЫ (справка `ksthreaddefinition.html`, примечания 1–2); при базе-ребре они
необязательны, базовая грань определяется ядром.

**Значение и авто-флаг взаимоисключающи.** `nominal_diameter_mm` и `auto_diameter`, `length_mm` и
`auto_length` — по одной форме; оба сразу, ноль, отрицательное или `NaN` — `INVALID_ARGUMENT`. При
автоопределении заданное значение не используется (примечание 4 той же страницы), поэтому ответ
отдаёт ПРОЧИТАННЫЕ из модели диаметр и длину, а не присланные.

**Правка.** `kompas_update_feature` правит диаметр, шаг, длину, `left_hand` и авто-флаги; каждое
значение перечитывается из модели. Правка базового объекта и границ — именованный отказ
`CAPABILITY_UNAVAILABLE` с причиной, а не молчаливое игнорирование поля.

**Границы профиля.** Коническая базовая поверхность, смещения подгонки базового объекта, таблицы
стандартов и подбор шага по стандарту, резьба отверстия SM-07 и показ резьбы на чертеже в профиль
`threads-minimal-v1` не входят и отдельными инструментами не закрываются.

## 2.18. Каталог `compact`: весь реестр через три инструмента (наряды `CATALOG_COMPACT` и `CATALOG_FULL_REMOVAL`, 21.10.2026)

**Одна подача каталога, без переключателя.** Сервер публикует 11 прямых инструментов плюс три
описанных ниже, а КАЖДАЯ операция реестра вызывается через `kompas_run`. Режима `full` нет:
`catalog_mode` в файле конфигурации и `KOMPAS_MCP_CATALOG_MODE` удалены, и файл с прежним ключом
ведёт себя как с любым неизвестным ключом — сервер его игнорирует, поведение от него не зависит.
Реестр операций и `schemas/` остаются: меняется ПОДАЧА каталога, а не состав продукта, поэтому
профили, `--emit-schemas`, `contract-diff`, `api-audit` и `update-tool-listing` от неё не зависят
(столбец пути вызова в `docs/TOOLS.md` берётся из того же источника, что `reachable_via`).

**Ответ `kompas_capabilities` различает три утверждения:** `tools` и `tool_count` — что
ОПУБЛИКОВАНО; `operations` и `operations_via_run` — весь реестр и та его часть, что вызывается
через `kompas_run`. Поля `catalog_mode` в ответе нет: один список на все три утверждения сказал бы
клиенту, что у него сотня инструментов, которых он не может вызвать.

**`kompas_find_operations(query, group?, limit?)`** — только чтение. Ищет по именам, заголовкам,
описаниям и группам, читая те же описания, что публикуют прямые инструменты. Возвращает `id`,
`title`, `purpose` (одна строка), `group`, `reachable_via` (`direct` | `run`) и `example` — готовый вызов из обязательных полей схемы,
который надо отредактировать. Пустой `query` перечисляет операции выбранной группы. Предел `limit` —
размер реестра, а не литерал: граница, меньшая каталога, прятала бы операции от поиска, который
обещает его покрыть.

**`kompas_describe_operation(id)`** — только чтение. Отдаёт ту же схему входа, что файл `schemas/<id>.json`
и прямой инструмент, вместе с `schema_ref`, `example` и `behaviour` (read_only, destructive,
requires_*). Ничего не исполняет.

**`kompas_run(id, args)`** — пишущий по худшей операции: `readOnlyHint=false`, `destructiveHint=true`,
потому что id может нести удаление признака или запись файла. Аргументы проверяются по схеме ЦЕЛЕВОЙ
операции ДО исполнения; отказ `INVALID_ARGUMENT` называет путь поля и `schema_ref`. Неизвестный `id` —
`INVALID_ARGUMENT` с `nearest_ids`. Каждая операция реестра достижима ровно одним путём (`direct` или
`run`): отказа «существует, но не переведена» больше нет. Принятый вызов исполняется тем же
обработчиком, что прямой инструмент, и ответ ничем не дополняется.

**Что теряет клиент.** Схему операции в `tools/list` (её даёт `describe`) и аннотации ПО ОПЕРАЦИЯМ:
у `kompas_run` они объявлены по худшей. Порядок работы — найти, описание, вызов; он записан в
`initialize.instructions` режима `compact`.

## 2.19. Документ-спецификация `.spw` (наряд `SPEC_READ_SPW`, 11.11.2026)

**Новый вид документа и новый инструмент.** `kompas_open_document` принимает `.spw`: вид документа
`specification` (значение `DocumentKind.Specification`, на проводе — слово `specification`), и он же
виден в `kompas_list_documents`, `kompas_get_context`, `kompas_close_document` и
`kompas_save_document`. Строки документа читает `kompas_get_specification_document`; строки МОДЕЛИ
по-прежнему читает `kompas_get_specification`, и перекрёстный вызов отвергается названно
(`CAPABILITY_UNAVAILABLE` для модели в документном инструменте, `WRONG_DOCUMENT_KIND` для `.spw` в
модельном).

**Вход — ровно один источник.** `path` (абсолютный путь к `.spw`, политика путей чтения) ЛИБО
`document_id` уже открытого документа. Оба поля сразу и ни одного — `INVALID_ARGUMENT` до журнала и
до COM; правило применяет Хост и повторяет Worker, чистая функция — `SpecificationDocumentInput`.
Оба поля необязательны в схеме намеренно: «ровно одно» выражено сервером, а не `oneOf`, который
оценивают не все клиенты. При `path` без `application_id` и НЕСКОЛЬКИХ подключённых экземплярах —
`AMBIGUOUS_APPLICATION`: сервер не выбирает экземпляр за вызывающего и называет выход
(`kompas_open_document` с `application_id`, затем чтение по `document_id`).

**Ответ.** `document` (`path`, `kind: "specification"`, `opened_by_tool` — истина только если файл
открыл ЭТОТ вызов), `rows` того же вида, что у `kompas_get_specification` (`section`,
`section_number`, `position`, `marking`, `name`, `quantity`, `unique_number` — номер строки добавлен
нарядом `SPEC_EDIT_ROW`, раздел 2.21), `count`, `route`, `notes`,
`unverified_aspects`. Файл по `path` открывается документированным `IDocuments.Open` в режиме только
для чтения и НЕ становится активным: `opened_by_tool=true` означает, что закрытие остаётся за
клиентом. Уже открытый файл возвращает тот же `document_id` и `opened_by_tool=false`.

**Чтение и сверка.** Маршрут — API7: `IKompasDocument.SpecificationDescriptions.Active` → `Objects` →
`ISpecificationObject.Columns` → `Column[тип, 1, 0]` → `ColumnItems.Item(i).Value`; название раздела —
`SpecificationStyle.Sections` по номеру. Вторая, независимая дорога (API5 `SpcActiveDocument` →
`GetSpecification` → `ksGetSpcObject`/`ksGetSpcObjectNumber`/`ksGetSpcSectionName`/
`ksGetSpcObjectColumnText`) читается ТОЛЬКО у активного документа и его не активирует; когда она
недоступна, `unverified_aspects` называет `api5_road_unavailable` с причиной, а расхождение дорог
идёт в `notes`. Объекты списка, не являющиеся базовыми (имя раздела, комментарий, начало блока,
резервная и пустая строка, объект-заготовка), называются своим документированным типом
`ksSpecificationObjectTypeEnum`, а не выбрасываются и не выдаются за строки.

**Отказы.** `INVALID_ARGUMENT` (оба источника или ни одного), `PATH_NOT_ALLOWED` (политика путей),
`DOCUMENT_NOT_FOUND` (нет файла, `IDocuments.Open` вернул NULL), `CAPABILITY_UNAVAILABLE` (файл
открылся, но его тип не `ksDocumentSpecification` — документ закрывается обратно и тип назван; либо
API7 недоступен), `AMBIGUOUS_APPLICATION` (см. выше). Открытый `read_only` документ отвергает
сохранение «на место» прежним правилом доступа; `kompas_save_document` с `target_path` пишет копию
документированным `IKompasDocument.SaveAs` и подтверждается файлом.

**Пределы.** Запись строк `.spw` (создание, правка, удаление) в этот контракт не входит — это наряды
`SPEC_ADD_ROW`, `SPEC_EDIT_ROW`, `SPEC_DELETE_ROW` блока `spec-ext-v1`. Создание `.spw` инструментом
не вводится. Синхронизация `.spw` со сборкой, листы сборочного чертежа и связь строки с компонентом
(`IPropertyKeeper`) в профиль не входят. Приёмка — группа `mcp-smoke.py --specification-only`,
строки `SPEC-01.*` матрицы.

**Поправка (наряд `SPEC_SPW_ROW_WRITE_0_15`, 17.11.2026).** Запись строк `.spw` больше не предел:
три инструмента строк принимают `document_id` документа-спецификации (раздел 2.23). Открытие по `path`
по-прежнему даёт документ ТОЛЬКО для чтения, а запись требует `kompas_open_document` с `access=edit`:
именно этот доступ делает документ активным, а API5-дорога записи адресует только активный документ.
Строки ответа теперь несут `columns` и `column_types` — значения колонок по ключу типа и номера.

## 2.20. Создание строки спецификации модели (наряд `SPEC_ADD_ROW`, 11.11.2026)

**Новый инструмент, первая ЗАПИСЬ блока.** `kompas_specification_add_row` (мутация: нужны
`operation_id`, `document_id`, `expected_revision`) создаёт строку спецификации МОДЕЛИ — детали или
сборки. Вход: `section_number` (номер раздела в СТИЛЕ), `marking`, `name`, `quantity` (строки) и
необязательная `position` (`int`, ≥ 0; без неё позицию ставит документ). `subsection_number`,
`additional_section` и `block` из отчёта исследования НЕ включены: маршрут документирован, но
постановкой не проверен (`docs/decisions/bom.md#spec-add-row`).

**Маршрут и почему успех — не `Update()`.** `SpecificationDescriptions.Active` →
`BaseObjects.Add(section, 0)` добавляет объект только в КОЛЛЕКЦИЮ (`ispecificationbaseobjects_add.html`),
значения пишутся в колонки по ИХ ТИПУ (`ksSColumnMark`/`ksSColumnName`/`ksSColumnCount`/
`ksSColumnPosition`) через `ColumnItems.Value` по `ValueType`, а в документе строка появляется только
после `ISpecificationObject.Update()`. Поэтому ответ подтверждается ПЕРЕЧИТЫВАНИЕМ: описание
перечитывается у документа, строка находится по `UniqueNumber` (или, если документ показал её под
другим номером, по запрошенным значениям — и только при ОДНОМ совпадении), затем читаются обе дороги:
API7 (`Objects` → `Columns` → `ColumnItems`) и API5 (`ksGetSpcObject` → `ksGetSpcObjectNumber` → сверка
указателя → `ksGetSpcObjectColumnText` + `ksGetSpcSectionName`). Расхождение с запросом —
`GEOMETRY_FAILED` со снимком, а не успех.

**Описание спецификации.** Если у документа нет описания (`Active = NULL`), создаётся описание по
умолчанию документированным `Add("", 0, "")`, и это НАЗВАНО в `notes`
(`specification_description_created`) и в отказе. Молчаливой правки модели нет.

**Ответ.** `row_ref` (`document_id`, `unique_number`, `marking`), прочитанная строка того же вида, что
у `kompas_get_specification` (`section`, `section_number`, `position`, `marking`, `name`, `quantity`),
`route`, `notes`, `verification` (уровень `structure_checked`, когда прошли все проверки
перечитывания) и `unverified_aspects`. Файл этим вызовом НЕ пишется: строка живёт в модели до
`kompas_save_document`, и переживание сохранения проверяет приёмка.

**Отказы.** `INVALID_ARGUMENT` до COM — пустые `marking`/`name`/`quantity`, `section_number` 0 (дословно
«Объект c номером раздела 0.0. добавить нельзя»), значение, которое элемент колонки не принимает;
`WRONG_DOCUMENT_KIND` — не модель (`.spw`, чертёж); `CAPABILITY_UNAVAILABLE` — раздела нет в стиле (с
перечнем доступных разделов в причине), в стиле нет колонки нужного типа, `Update() = false`;
`GEOMETRY_FAILED` — чтение назад не подтвердило строку; `REVISION_CONFLICT` — `expected_revision`
разошёлся; `DOCUMENT_NOT_FOUND` — документа нет среди открытых. Объект, попавший в коллекцию при
отказе, удаляется обратно, и отказ называет, удалось ли это (`partial_effects`).

**Пределы.** Связь строки с компонентом (`ISpecificationBaseObjects.AddWithParam` +
`IPropertyKeeper`) НЕ создаётся: точки входа в `IPropertyKeeper` в COM нет — граница документации.
Перенос раздела (`SetSection` не сохраняется), правка и удаление строк — другие наряды. Запись строк
`.spw` не входит. Приёмка — группа `mcp-smoke.py --specification-only`, строки `SPEC-02.*` матрицы.

## 2.21. Правка строки спецификации модели (наряд `SPEC_EDIT_ROW`, 11.11.2026)

**Новый инструмент, третья запись (правка).** `kompas_specification_edit_row` (мутация: нужны
`operation_id`, `document_id`, `expected_revision`) правит СУЩЕСТВУЮЩУЮ строку спецификации МОДЕЛИ.
Вход: `row_ref {document_id, unique_number, marking}` — та же ссылка, что отдают
`kompas_specification_add_row` и чтение, — и необязательные `marking`, `name`, `quantity` (строки),
`position` (`int`, ≥ 0). Отсутствие поля значит «не менять», поэтому пустой набор изменений —
`INVALID_ARGUMENT`: вызов без изменений ничего не доказывает.

**Ссылка на существующую строку берётся из чтения.** Чтение строк публикует `unique_number` — номер,
который документ присвоил строке (`ispecificationobject_uniquenumber.html`: «присваивается при
создании»). Без него строку, созданную не этим сеансом, адресовать было бы нечем: обозначение не
уникально, а других адресов у строки нет. Поле добавлено аддитивно к строкам
`kompas_get_specification`, `kompas_get_specification_document` и к строкам ответов создания и правки.

**Маршрут — API5, и это единственный маршрут, который сохраняется.** `ksDocument3D.GetSpecification()`
→ `ksGetSpcObject(row_ref.unique_number)` → `ksGetSpcObjectNumber` (сверка указателя: чужую строку под
этим номером не правим) → `ksSpcObjectEdit` → `ksSetSpcObjectColumnText(тип колонки, 1, 0)` для
обозначения и наименования / `ksSpcCount(1, текст)` для количества / `ksSpcPosition` для позиции →
`ksSpcObjectEnd` (`ksspecification_ksspcobjectedit.html`: «После вызова данного метода у объекта можно
изменить атрибуты, геометрию, линии выноски, позицию, массу»; «Редактирование объекта завершится
вызовом метода ksSpecification::ksSpcObjectEnd»). Правка через API7 (`ColumnItems.Value`, `Text.Str`)
НЕ используется: измерено, что на существующей строке она отвечает `Update() = false` и в файл не
попадает (раздел 2.19 `docs/decisions/bom.md#spec-ext`).

**Проверка до и после.** До правки строка находится в списке описания и подтверждается указателем API5;
её обозначение сверяется с `row_ref.marking` — расхождение (строку сменили прошлой правкой) даёт
`STALE_REFERENCE`, и модель не трогается. Колонки нужных типов проверяются на самом объекте ДО
`ksSpcObjectEdit`, а значение количества — по `ValueType` колонки. После `ksSpcObjectEnd` строка
перечитывается ОБЕИМИ дорогами (API7 и API5) и сверяется с запросом, а поля, которых вызов не называл,
обязаны совпасть с прежними; расхождение — `GEOMETRY_FAILED` со снимком.

**Ответ.** `row_ref` (переизданный: обозначение могло смениться), `previous` (строка до правки),
`row` (строка после), `route`, `verification` (уровень `structure_checked`, когда прошли все проверки
перечитывания), `notes`, `unverified_aspects`; `expected_revision` следующего вызова приходит
ревизией конверта. Файл этим вызовом НЕ пишется: сохранение делает `kompas_save_document`, и
переживание правки проверяет приёмка.

**Отказы.** `INVALID_ARGUMENT` до COM — пустой набор изменений, пустое значение заданного текстового
поля, значение, которое не принимает `ValueType` колонки, `row_ref.document_id`, не равный
`document_id`, отрицательная позиция; `DOCUMENT_NOT_FOUND`; `WRONG_DOCUMENT_KIND` — не модель (`.spw`,
чертёж); `STALE_REFERENCE` — строки с таким номером нет, номер не подтверждён указателем, обозначение
не совпало; `REVISION_CONFLICT`; `CAPABILITY_UNAVAILABLE` — `ksSpcObjectEdit` вернул 0 (документ не
тронут) или в стиле нет колонки нужного типа; `GEOMETRY_FAILED` — чтение назад не подтвердило правку.
Отказ сеттера или `ksSpcObjectEnd` посреди правки — тоже `CAPABILITY_UNAVAILABLE`, но с частичными
эффектами: ответ перечитывает строку и называет, что в ней уже изменилось.

**Пределы.** Перенос раздела не входит и не переносится: `Section` доступен только для чтения
(«Переместить уже созданные объекты из одного раздела в другой нельзя», `ispecificationobject_section.html`),
а `SetSection` меняет раздел в сессии и НЕ сохраняется (измерено). Масса (`ksSpcMassa`) и составные
значения (`ksSpcChangeValue`) не входят — не измерены. Связь строки с компонентом не создаётся и не
ищется (точки входа в `IPropertyKeeper` в COM нет), поэтому строку, которую КОМПАС ведёт от компонента,
инструмент правит как обычную, а `notes` называет то, что документ сам говорит о её происхождении
(`State` по `ispecificationobject_state.html`, `SyncronizeWithProperties` по
`ispecificationbaseobject_syncronizewithproperties.html`), не называя компонента. Удаление строки —
инструмент `kompas_specification_delete_row`, раздел 2.22. Приёмка — группа `mcp-smoke.py
--specification-only`, строки `SPEC-03.*` матрицы.

## 2.22. Удаление строки спецификации модели (наряд `SPEC_DELETE_ROW`, 11.11.2026)

**Новый инструмент, четвёртая и последняя запись блока.** `kompas_specification_delete_row` (мутация:
нужны `operation_id`, `document_id`, `expected_revision`) удаляет СУЩЕСТВУЮЩУЮ строку спецификации
МОДЕЛИ. Вход — только `row_ref {document_id, unique_number, marking}`, та же ссылка, что отдают
`kompas_specification_add_row`, `kompas_specification_edit_row` и чтение: удаление не меняет значений,
поэтому других полей у него нет.

**Маршрут — документированный API7 `ISpecificationObject.Delete()`.** Справка
(`ispecificationobject_delete.html`): «Метод позволяет удалить базовый или вспомогательный объект
спецификации из документа и из коллекции». Строка находится по `row_ref.unique_number` в
`ISpecificationDescription.Objects` тем же общим кодом, что у правки, и подтверждается
`ksGetSpcObject` → `ksGetSpcObjectNumber` (сверка указателя). Удаление через API5 не используется:
страницы `ksDeleteSpcObject` в оглавлении v24 нет, а `ksSpcDocument.ksDeleteObj` удаляет объект
документа-спецификации `.spw`, не строку модели.

**Проверка до и после.** До вызова: строки с таким `unique_number` нет, её номер не подтверждён
указателем или маркировка не равна `row_ref.marking` — `STALE_REFERENCE`, и модель не трогается.
Значения строки сверяются обеими дорогами ДО удаления: после `Delete()` строку уже не прочитать.
После `Delete()` список перечитывается ОБЕИМИ дорогами: API7 `Objects` (строки с этим номером нет,
строк ровно на одну меньше, прочие строки на месте по номеру и значениям) и API5 `ksGetSpcObject` по
удалённому номеру (указатель не отвечает). `Delete() = false`, исключение, `true` при оставшейся
строке, исчезнувшая не та строка, изменившиеся соседи или появившаяся строка — отказ со снимком, а не
успех.

**Происхождение строки.** `State` и `SyncronizeWithProperties` читаются у объекта ДО удаления и
называются в `notes`. Строку, которую КОМПАС ведёт от компонента, инструмент удаляет как обычную и
предупреждает (`specification_row_may_return`), что КОМПАС может восстановить её при перестроении или
сохранении; документированного признака связи с КОМПОНЕНТОМ в COM нет, и он не ищется. Восстанавливается
ли такая строка — не измерено: постановки с ней нет (раздел `docs/decisions/bom.md#spec-delete-row`).

**Ответ.** `row` — удалённая строка со значениями ДО удаления (включая `unique_number`), `rows_before`
и `rows_after` — числа строк, прочитанные из документа; `route`, `verification` (уровень
`structure_checked`, когда прошли все проверки перечитывания), `notes`, `unverified_aspects`;
`expected_revision` следующего вызова приходит ревизией конверта. Ссылка не переиздаётся: она
адресует строку, которой больше нет. Файл этим вызовом НЕ пишется: сохранение делает
`kompas_save_document`, и переживание удаления проверяет приёмка.

**Отказы.** `INVALID_ARGUMENT` до журнала и до COM — нет `row_ref`, `row_ref.document_id` не равен
`document_id`, `row_ref.marking` не задан, `unique_number` не положителен, значение не того типа;
`DOCUMENT_NOT_FOUND`; `WRONG_DOCUMENT_KIND` — не модель (`.spw`, чертёж); `STALE_REFERENCE` — строки нет,
номер не подтверждён указателем, обозначение не совпало; `REVISION_CONFLICT`; `CAPABILITY_UNAVAILABLE` —
`Delete()` вернул `false` или исключение, объект не приводит к `ISpecificationObject`;
`GEOMETRY_FAILED` — удаление не подтвердилось перечитыванием.

**Пределы.** Перенумерация позиций после удаления не делается. Удаление объектов `.spw`
(`ksSpcDocument.ksDeleteObj`), запись строк `.spw` и удаление описания спецификации
(`ISpecificationDescription.Delete()`) не входят. Профиль `spec-ext-v1` после этого наряда полон:
четыре строки — четыре инструмента. Приёмка — группа `mcp-smoke.py --specification-only`, строки
`SPEC-04.*` матрицы.

## 2.23. Запись строк документа-спецификации `.spw` (наряд `SPEC_SPW_ROW_WRITE_0_15`, 17.11.2026)

**Второй вид документа у трёх инструментов строк.** `kompas_specification_add_row`,
`kompas_specification_edit_row` и `kompas_specification_delete_row` принимают `document_id`
документа-спецификации `.spw` и больше не отвечают на него `WRONG_DOCUMENT_KIND`. Остальные виды
документов по-прежнему отвергаются этим кодом (`supported_kinds`: `assembly`, `part`,
`specification`). Общий код с моделью вынесен, а не скопирован: вид документа решает только то, откуда
взять описание спецификации и API5-дорогу, а маршрут записи, сверка ссылки и перечитывание одни и те же.

**Откуда берётся API5-дорога.** У модели — `ksDocument3D.GetSpecification()`. У `.spw` —
`SpcActiveDocument().GetSpecification()` (`kompasobject_spcactivedocument.html`: «Если документ
спецификации не активен, функция возвращает NULL»; `ksspcdocument_getspecification.html`), то есть
дорога существует ТОЛЬКО у активного документа. Справка v24 не документирует вызова, который делает
документ активным, поэтому неактивный `.spw` — `CAPABILITY_UNAVAILABLE` ДО мутации, а выход назван в
отказе: закрыть документ и открыть его `kompas_open_document`. Измерено: открытый этим вызовом документ
становится активным, и вторая дорога доступна; после открытия другого документа она пропадает, и чтение
называет `api5_road_unavailable`. Документ, открытый с `access=read_only`, отвергается тем же кодом до
мутации. Дорога разрешается ДО первой мутации всех трёх инструментов: успех обязан читаться обеими
дорогами, и запись, которую нельзя так прочитать, не начинается.

**`extra_columns` у создания.** Необязательный массив `{type, number?, block?, value}` — колонки сверх
обозначения, наименования, количества и позиции. `type` — стабильный латинский ключ типа из
`ksspecificationcolumntypeenum.html`: `format`, `zone`, `note`, `mass`, `material`, `user`, `code`,
`factory`, `document_number`, `document_name`, `document_code`, `code_okp`; четыре поля строки сюда не
входят (у них свои поля). `number` — номер колонки данного типа с 1 (по умолчанию 1), `block` — номер
блока исполнений с 0 (по умолчанию 0). Значения пишутся ДО первого `Update()`, потому что записанное
после него в файл не попадает (измерено для основных колонок). Колонка ищется сначала в
`ISpecificationObject.Columns`, затем в `AdditionalColumns` — стиль решает, в какой коллекции она живёт
(`ispecificationobject_additionalcolumns.html`: дополнительные колонки «в таблице спецификации не видны и
на печать не выводятся»). Колонки, которой у объекта нет, — `CAPABILITY_UNAVAILABLE` ДО `Update()` с
перечнем доступных колонок и их типов значений. Поле работает одинаково для модели и для `.spw`: маршрут
один. Те же колонки у существующей строки правит `kompas_specification_edit_row` — своим полем
`extra_columns` (ниже), поэтому `add_row` правит только создание.

**`extra_columns` у правки (`SPEC_SPW_COLUMNS_0_15`).** Тот же формат и тот же закрытый перечень ключей,
что у создания: разбор один (`SpecificationExtraColumns.Parse`), а набор изменений теперь считается и по
колонкам — вызов с одними колонками законен. Значения пишутся тем же API5-маршрутом, что и четыре поля,
в ОДНОМ открытом редактировании: `ksSpcObjectEdit` → `ksSetSpcObjectColumnText(тип, номер, блок, текст)`
для текстовых колонок либо `ksSpcMassa(текст)` для массы → `ksSpcObjectEnd`
(`ksspecification_kssetspcobjectcolumntext.html`, `ksspecification_ksspcmassa.html`). Перечень типов,
которые правка ДЕЙСТВИТЕЛЬНО пишет в файл, получен замером тип за типом (правка → `Save()` → другой
процесс → чтение обеими дорогами): `format`, `zone`, `note`, `mass`, `user` — и он живёт в одном месте
кода (`SpecificationColumnKeys.Editable`), из которого собраны и признак `column_editable`, и текст
отказа. Материал, Код, Завод, Номер/Наименование/Код документа и Код ОКП колонок в постановке не имеют и
замером не подтверждены, поэтому правка отвергает их `CAPABILITY_UNAVAILABLE` ДО мутации с перечнем
пишущихся; колонка типа «Запись» (`ksValueTypeRecord`) отвергается так же с названной причиной.
ИЗМЕРЕНО: в модели `ksSetSpcObjectColumnText(zone, …)` отвечает 1 и не пишет ничего (и в сеансе, и в
файле), поэтому зона строки МОДЕЛИ отвергается `CAPABILITY_UNAVAILABLE` до мутации, а в `.spw` пишется.
Масса адресуется только первой колонкой основного блока: `ksSpcMassa` не принимает ни номера, ни блока.
Колонка, которой у объекта нет, — `CAPABILITY_UNAVAILABLE` с перечнем доступных.

**Позиция `.spw`: её ставит документ.** Причина установлена документированным чтением настроек:
`ISpecificationTuningSection.PutPosition` раздела = TRUE («в разделе возможен автоматический расчет
номеров позиций», `ispecificationtuningsection_putposition.html`), `ISpecificationTuning.InitialPosition`
= 1 («номер позиции, который должен иметь первый объект спецификации»,
`ispecificationtuning_initialposition.html`). Записанная `ksSpcPosition` читается обеими дорогами в
сеансе, а после `kompas_save_document` строка несёт свой номер в разделе; поэтому ответ правки позиции у
`.spw` приходит с предупреждением `specification_position_set_by_document` в `warnings`, а переживание
сохранения этой правкой не заявлено. Позиция строки МОДЕЛИ сохранение переживает (`SPEC-03.save_reopen`).

**Проверка чтением назад.** После `Update()` (создание), после `ksSpcObjectEnd` (правка) и после
`Delete()` (удаление) значения читаются ОБЕИМИ дорогами: API7 (`Objects` → `Columns`/`AdditionalColumns`
→ `ColumnItems.Value`) и API5 (`ksGetSpcObjectColumnText` по типу, номеру и блоку). Каждое записанное
значение, включая `extra_columns`, сверяется с запрошенным; расхождение — `GEOMETRY_FAILED` со снимком,
а не успех. Сравнение типоспецифично: текст — как текст, число — как число, поэтому «1,25» и «1.25» одна
масса. Колонки, которых вызов не называл, сверяются с прочитанными ДО правки. Удаление подтверждается
отсутствием строки обеими дорогами. Ответы создания и правки публикуют колонки строки: `columns`,
`column_types` и `column_editable` — признак, что правка пишет колонку этого типа (тот же перечень, что
цитирует отказ).

**Публикация колонок.** У строки `kompas_get_specification_document` появились `columns` — значения
колонок по ключу типа и номера (`format`, `zone`, `note`, `mass`, `material`, `user`, `user2`, …), — и
`column_types` — какие колонки у объекта есть и тип значения каждой (`ksValueTypeString`,
`ksValueTypeInteger`, `ksValueTypeFloat`), — и `column_editable` — какие из них пишет правка. Три ответа
чтения различаются и означают разное: `null` — колонки нет; `""` — колонка есть и пуста; `0` у массы
после сохранения — пусто (колонка числовая, и пустое число документ отвечает нулём). Значения
публикуются как их отдаёт документ: текст строкой, число числом. Несколько элементов одной колонки
(блоки исполнений) склеиваются через `|`.

**Честность ответа.** Отказ назван кодом, ложного успеха нет: созданная в коллекции строка удаляется
обратно, и отказ называет, удалось ли это (`collection_object_deleted`, `partial_effects`); при отказе
посреди правки ответ перечитывает строку и называет, что в ней уже изменилось.

**Сохранение.** Каждая запись живёт в документе до `kompas_save_document`; переживание сохранения и
переоткрытия проверяет приёмка (`SPEC-05.save_reopen`, `SPEC-06.save_reopen`, `SPEC-07.save_reopen`)
чтением `kompas_get_specification_document` по `path`.

**Пределы.** Связь строки с компонентом (`AddWithParam` + `IPropertyKeeper` — отдельный инструмент),
создание `.spw` с нуля, подключение `.spw` к модели и режим связи (`SpecificationDocumentName`,
`LinkType`), `SetSection`, листы сборочного чертежа и исполнения в наряд не входят. Активный документ
сеанса — условие записи `.spw`, а не выбор сервера: сервер документ не активирует.
