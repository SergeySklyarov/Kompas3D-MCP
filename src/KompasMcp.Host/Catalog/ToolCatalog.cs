using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Contracts.Schema;
using KompasMcp.Domain.Geometry;
using KompasMcp.Host.Diagnostics;

namespace KompasMcp.Host.Catalog;

/// <summary>One registered tool: its MCP metadata plus where its arguments go.</summary>
public sealed record ToolDefinition(
    string Name,
    string Title,
    string Description,
    JsonObject InputSchema,
    ToolBehaviour Behaviour,
    string WorkerCommand)
{
    /// <summary>True when the tool can change the model or the file system and therefore needs
    /// an operation_id and a journal entry.</summary>
    /// <remarks>A session-control tool changes the SERVER's state, not the model, and writes no
    /// operation journal: <see cref="ToolBehaviour.HostLocal"/> exempts it. Otherwise "session release"
    /// would fall into the same class as a model mutation.</remarks>
    public bool IsMutation => !Behaviour.HostLocal && (Behaviour.Destructive || Behaviour.RequiresOperationId);

    /// <summary>Handled by the Host itself, without Worker and without the operation journal.</summary>
    public bool IsHostLocal => Behaviour.HostLocal;

    /// <summary>Whether this call may pass the reconciliation ban while its document still has an
    /// operation with an unknown outcome.</summary>
    /// <remarks>INVARIANT: only closing a document passes, and only without writing the file: <c>refuse</c>
    /// and <c>discard</c> end this session's hold on the unknown state, while <c>save</c> would write that
    /// unknown state into the client's file and stays banned. The command, not the tool name, is the
    /// fact: a second tool closing documents would be covered without editing the rule.
    /// History: docs/decisions/host.md#operation-control</remarks>
    public bool PassesReconciliationBan(string? dirtyPolicy) =>
        WorkerCommand == WorkerCommands.CloseDocument && dirtyPolicy is null or "refuse" or "discard";
}

/// <summary>Tool behaviour: what it does to the model and what it requires of the client.</summary>
/// <param name="ReplaysOperationId">A Host tool declares <c>operation_id</c> and replays the outcome itself,
/// WITHOUT a journal. Separate from <see cref="RequiresOperationId"/>, which would make it a mutation.
/// </param>
/// <param name="RetainsLateAnswer">The Host keeps this READ's answer past the caller's budget, so the
/// computed result is taken with <c>kompas_operation_status</c> instead of recomputed. Set where the cost is
/// the KERNEL's, not the input's. History: docs/decisions/host.md#late-answer</param>
public sealed record ToolBehaviour(
    bool ReadOnly,
    bool Destructive,
    bool RequiresOperationId,
    bool RequiresDocument,
    bool RequiresExpectedRevision,
    bool HostLocal = false,
    bool ReplaysOperationId = false,
    bool RetainsLateAnswer = false);

/// <summary>The tool surface of v1 preview. Every entry here is implemented end to end: an unimplemented
/// tool is not registered, because a mutation that returns success without doing anything is the
/// failure mode the contract explicitly forbids (spec 2.1).</summary>
public static class ToolCatalog
{
    /// <summary>The ONE wording of the declared-expectation rule, appended to every field description
    /// that carries an expectation, so the tools cannot describe the same rule differently.</summary>
    /// <remarks>INVARIANT: a declared expectation that did not hold is a FAILED CHECK with a warning and a
    /// level no higher than structure_checked — NOT a refusal. MEASURED: the model sometimes reads one
    /// operation behind, so refusing here rejected a correct model.
    /// History: docs/decisions/adapter-core.md#declared-expectation-rule</remarks>
    private const string DeclaredExpectationRule =
        " Расхождение с измеренным в допуске проекта НЕ отказ: проверка declared_expectation_not_confirmed идёт с " +
        "заявленным, измеренным, разностью и допуском, в warnings - предупреждение, уровень не выше " +
        "structure_checked (модель могла отстать на операцию). Сравнивать нечем - аспект непроверен.";

    /// <summary>The ONE sign rule of <c>expected_volume_delta_mm3</c>, shared by the field descriptions.</summary>
    /// <remarks>INVARIANT: the answer's <c>volume_delta_mm3</c> means exactly what the expectation means.
    /// MEASURED: a cut wrote the removed material POSITIVE while the field's description did not name the
    /// sign, so a caller declaring the mirrored value got "the model may lag one operation behind".
    /// History: docs/decisions/adapter-core.md#declared-expectation-rule</remarks>
    private const string VolumeDeltaSignRule =
        " ПРАВИЛО ЗНАКА (одно для всех инструментов): величина - СКОЛЬКО материала сдвинул признак. У признака " +
        "с ОДНИМ направлением (base/boss только добавляют, cut и отверстие только снимают) она ВСЕГДА " +
        "ПОЛОЖИТЕЛЬНА, и отрицательное значение отвергается INVALID_ARGUMENT до обращения к КОМПАС. У признака, " +
        "который умеет и снимать, и добавлять (фаска, правка отверстия), она знаковая как «объём до минус объём " +
        "после»: снятое положительно, добавленное отрицательно. Ответ volume_delta_mm3 несёт тот же смысл. " +
        "ЗЕРКАЛЬНЫЙ ЗНАК (модули совпали, знаки противоположны) назван отдельно - " +
        "declared_expectation_sign_mismatch: это несовпадение ПРАВИЛА ЗНАКА, и «модель могла отстать» к нему " +
        "не относится.";

    /// <summary>The section-coupling schema — ONE for creation (<c>kompas_loft</c>) and edit
    /// (<c>kompas_update_feature</c>), so the descriptions cannot drift between tools.</summary>
    /// <remarks>MEASURED: <c>ICoupling.SetPoint</c> is documented (<c>icoupling_setpoint.html</c>:
    /// «<c>SetPoint(long Index, double X, double Y, double Z)</c>»), but the given point is PROJECTED
    /// onto the contour and read back in LOCAL sketch coordinates. <c>icoupling_positionoffset.html</c>:
    /// «Величина смещения точки вдоль контура сечения в мм», input «<c>long Index</c> — индекс сечения
    /// в цепочке»; the coupling is set BEFORE the first <c>Update()</c>.
    /// History: docs/decisions/host.md#couplings-schema</remarks>
    public static JsonObject CouplingsSchema { get; } = Sch.Arr(
        Sch.ObjAll(
            "Цепочка соответствия сечений",
            new (string, JsonObject)[]
            {
                ("offsets_mm", Sch.Arr(
                    Sch.Num(
                        "Смещение точки вдоль контура ЭТОГО сечения, мм. Ноль - начало контура; это же " +
                        "значение воспроизводит автоматическое соответствие. Отрицательное значение " +
                        "означает смещение в другую сторону по контуру и отдельно не измерялось, " +
                        "поэтому не запрещается, но и не обещается."),
                    "Точки по сечениям В ПОРЯДКЕ section_refs: ровно одна точка на каждое сечение. " +
                    "Число точек обязано совпасть с числом сечений: цепочка короче набора описывала " +
                    "бы другое соответствие. Несовпадение отвергается до обращения к КОМПАС.",
                    2, 64)),
            },
            "Одна цепочка соответствия: по точке на КАЖДОЕ сечение, в порядке section_refs. " +
            "Несколько цепочек задают несколько соответствий; полное отсутствие цепочек означает " +
            "автоматическое соответствие КОМПАС."),
        "Цепочки соответствия сечений - то, чем операция с заданным соответствием отличается от " +
        "«просто тела по сечениям». Полная замена: заданный список становится всем набором цепочек " +
        "признака. Пустой список означает «без цепочек».",
        // The lower bound is 0, not 1 - a corrected contradiction of the schema's own declaration.
        // The description promised an empty list means "no couplings", while the schema forbade it
        // (`minItems: 1`): MEASURED, `couplings: []` returned INVALID_ARGUMENT "minimum 1, got 0"
        // on $/couplings.
        // History: docs/decisions/host.md#couplings-minitems
        0, 64);

    /// <summary>What the <c>operation_id</c> FIELD says about itself.</summary>
    /// <remarks>MEASURED defect: the published definition (<c>$defs/operation_id</c>) already named UUID v4
    /// and the exact length, but a client that does not expand <c>$ref</c> showed the field as a plain
    /// string, and the first request was refused with INVALID_ARGUMENT only AFTER the call. The rule is
    /// therefore stated at the field as well, so it is visible without resolving anything; the definition
    /// stays the single source and the validator's target.
    /// History: docs/decisions/host.md#operation-id-field</remarks>
    private const string OperationIdField =
        "Идентификатор мутации, UUID v4, 36 символов; правила - в $defs/operation_id.";

    /// <summary>The ONE wording of the dimension-placement rule, shared by the four drawing tools.</summary>
    /// <remarks>INVARIANT: the rule is stated once so the tools cannot describe the same layout differently.
    /// MEASURED: GOST 2.307's first-line and level distances are not published by the v24 help, so the values
    /// are named as an ASSUMPTION. History: docs/decisions/drawings.md#dim-placement</remarks>
    private const string DimensionPlacementRuleText =
        " РАЗМЕЩЕНИЕ РАЗМЕРОВ: по умолчанию размер ВЫНОСИТСЯ ЗА КОНТУР вида; меньший размер ближе к " +
        "контуру, больший дальше; параллельные уровни - по одну сторону с шагом 7 мм; первая размерная " +
        "линия - 10 мм от контура (числа приняты по ГОСТ 2.307; ASSUMPTION: справка v24 их не публикует). " +
        "Внутри контура - только если надпись и линии ничего не закрывают. position не задан у linear/radial - " +
        "сервер ставит размер за контуром на свободный уровень (уровни уже стоящих размеров той же стороны " +
        "учитываются); явный position клиента не сдвигается. Контур - объединение габаритов геометрии вида " +
        "без размеров и надписей; не прочитан - названный пробел, размер остаётся на умолчании ядра.";

    /// <summary>Definitions shared by every tool, so a document id means the same thing everywhere.</summary>
    public static JsonObject SharedDefinitions { get; } = Sch.Props(
        ("operation_id", Sch.Uuid(        "Идентификатор мутации, UUID v4. НОВЫЙ id на каждую новую операцию; тот же id с теми же аргументами " +
        "возвращает уже известный результат и повторно не обращается к КОМПАС; тот же id с другими аргументами - " +
        "OPERATION_ID_CONFLICT.")),
        ("document_id", Sch.Str(        "UUID документа из kompas_create_document/kompas_open_document; «активного документа» нет.","^[0-9a-f]{32}$")),
        ("application_id", Sch.Str("UUID экземпляра КОМПАС из kompas_connect.", "^[0-9a-f]{32}$")),
        ("expected_revision", Sch.Int(        "Ревизия из kompas_get_context. Расхождение - REVISION_CONFLICT без частичных эффектов.")),
        ("timeout_ms", Sch.Int(        "Бюджет наблюдения за операцией. Истечение тайм-аута означает неизвестный исход, а не отмену.", 1, 600_000)),
        ("cursor", Sch.Str("Непрозрачный указатель страницы, связанный с ревизией.")),
        ("limit", Sch.Int("Размер страницы, по умолчанию 100.", 1, 500, 100)),
        ("overwrite", Sch.Bool("Перезаписывать существующий файл. По умолчанию false (spec 1.12).", false)),
        ("output_path", Sch.Str("Абсолютный путь внутри разрешённого корня экспорта.")),
        ("path", Sch.Str("Абсолютный путь к файлу модели.")),
        ("reference", Sch.Str("Непрозрачная ссылка на элемент топологии, выданная этим сервером (например face:…).")),
        ("vector3", Sch.Vec3("Три конечные координаты в мм.")),
        ("cut_plane", CutPlaneSchema()),
        ("pattern_mirror_plane", PatternMirrorPlaneSchema()),
        ("transform", TransformSchema()),
        ("bbox", BboxSchema()),
        ("sketch_entity", SketchEntitySchema()),
        ("selection_predicate", SelectionPredicateSchema()));

    public static IReadOnlyList<ToolDefinition> All { get; } = Build();

    private static IReadOnlyList<ToolDefinition> Build()
    {
        var defs = SharedDefinitions;

        var tools = new List<ToolDefinition>
        {
            ReadOnly("kompas_health", "Состояние сервера",
                "Жив ли Host, в каком состоянии Worker и очередь. К COM не обращается и отвечает, даже когда CAD-канал занят. "
                + "Поле update называет, есть ли выпуск новее установленного, может ли смена версии сломать контракт (may_break) и как обновиться; "
                + "up_to_date верно на момент checked_utc, а pending значит, что ответа ещё нет. "
                + "Поля config_errors и config_warnings называют проблемы конфигурации: при непустом config_errors любой "
                + "вызов, кроме этого, отвечает CONFIG_INVALID до журнала и до COM; config_warnings вызовы не блокирует. "
                + "needs_reconciliation — о ТЕКУЩЕМ сеансе; операции прежних процессов называет "
                + "reconciliation_history (unresolved_count, oldest_started_utc, oldest_age_s, host_pid). "
                + "Объект application: имя и версия приложения от самого КОМПАС "
                + "(application_name, application_version). "
                + "worker_start_failure — последняя причина нестарта Worker в этом Хосте "
                + "(exit_code, reason, probed, remedy, at_utc); null — нестартов не было.",
                Sch.Props(("detail", Sch.Enum("minimal — только состояния; diagnostic — добавает статистику COM-фильтра и окружение.", "minimal", "diagnostic"))),
                WorkerCommands.Ping),

            // Built in the Host with no COM and no Worker, so it works exactly when the CAD lane is dead
            // - which is when an operator needs it. History: docs/decisions/diagnostics.md#package
            Control("kompas_diagnostic_package", "Диагностический пакет",
                "Собирает zip для разбора неполадки: манифест, окружение, процессы КОМПАС и сервера, хвосты "
                + "журнала операций и журнала Хоста. К COM не обращается и Worker не запускает, поэтому "
                + "отвечает и при мёртвом Worker. В пакет попадает только перечень разрешённых полей: "
                + "аргументы вызовов, имена документов и деталей, тексты чертежей, сообщения об ошибках, "
                + "переменные окружения, буфер обмена и окна не читаются. Любой путь заменяется меткой "
                + "path:… с солью пакета. Хвост - не больше 2000 записей на файл, пакет - не больше 8 МиБ; "
                + "срезанное названо в манифесте полем truncated. Ответ называет путь, размер, sha256 и "
                + "числа по каждому файлу; сам пакет в ответ не вкладывается. kompas_version в "
                + "environment.json — версия из ответа kompas_connect, иначе null с причиной. "
                + "LIMIT: режима «с содержимым моделей» нет: это отдельная граница безопасности.",
                Sch.Props(
                    ("output_path", Sch.Str("Абсолютный путь файла .zip внутри разрешённого корня экспорта.")),
                    ("overwrite", Sch.Nullable(Sch.Bool("Перезаписать существующий файл. По умолчанию false.", false)))),
                DiagnosticPackage.Command),

            ReadOnly("kompas_capabilities", "Что реально поддержано",
                "Перечень инструментов ЭТОЙ сборки (те же имена, что в tools/list), версия сервера "
                + "(та же, что в serverInfo.version) и среда исполнения. host_runtime и "
                + "host_process_bitness приходят от Хоста всегда; machine_bitness, os, local_server, "
                + "kompas_process_name, kompas_process_name_source и running_instances Хост собирает сам "
                + "без Worker. worker_runtime, process_bitness, interop_directory, install_root, "
                + "interop_probed, interop_loaded и rot_kompas_entries приносит только Worker; без него "
                + "они null, причина названа в environment_unavailable (для rot — ещё в "
                + "rot_kompas_entries_unavailable), а не ноль и не пустой список; worker_runtime не "
                + "подменяется версией Хоста. running_instances и rot_kompas_entries — РАЗНЫЕ числа и "
                + "разные вопросы: первый считает процессы ОС, второй — кандидатов attach. host_pid, "
                + "cad_channel, session_state, reason и remedy описывают состояние сеанса в обоих "
                + "ответах; cad_channel равен not_started без Worker и started, когда среду ответил "
                + "Worker. Набор ключей одинаков и когда Worker запущен, и когда его нет. Режимы и "
                + "ограничения КАЖДОГО инструмента читаются из его схемы и описания в tools/list и "
                + "здесь не пересказываются: перечень без выдачи ограничений выдавал бы их за "
                + "проверенные. Политика путей видна ЗДЕСЬ, до первой попытки: read_only_roots и "
                + "writable_roots приходят из того же источника, что и отказ PATH_NOT_ALLOWED, поэтому "
                + "клиент выбирает разрешённый путь, не провоцируя пробный отказ. writable_roots - "
                + "ОБЪЕДИНЕНИЕ корней сохранения и экспорта: путь разрешён, если он лежит в любом из "
                + "них. Ответ называет опубликованный набор (tools, tool_count) и весь реестр отдельно: "
                + "operations - все операции, operations_via_run - те, что вызываются через kompas_run; "
                + "каждая операция реестра достижима ровно одним из двух путей.",
                Sch.Props(),
                WorkerCommands.EnvironmentProbe),

            Control("kompas_session_status", "Состояние сеанса",
                "Кто владеет сеансом КОМПАС и можно ли его занять. Различает «сеанс свободен», "
                + "«занят другим Host», «освобождается» и «состояние определить не удалось». "
                + "Владение НЕ берёт, Worker не запускает, к COM не обращается — и отвечает даже "
                + "тогда, когда сеансом владеет другой чат. Ошибка чтения записи владельца НЕ "
                + "выдаётся за свободный сеанс. ПОЛЕ operations_needing_reconciliation: сколько "
                + "операций ТЕКУЩЕГО сеанса (этого процесса Хоста) имеют неизвестный исход и требуют "
                + "сверки; записи журнала прежних процессов сюда НЕ входят — их число, возраст и метку "
                + "процесса называет kompas_health.reconciliation_history. 0 означает, что сверка не "
                + "нужна.",
                Sch.Props(),
                HostSession.StatusCommand),

            Control("kompas_acquire_session", "Занять сеанс",
                "Явный захват CAD-сеанса. Обязателен после того, как прежний владелец снял владение "
                + "вызовом kompas_release_session: обычный CAD-вызов владение тогда не берёт. Захват "
                + "создаёт НОВОЕ поколение сеанса и новый Worker: прежние document_id, revision и "
                + "ссылки недействительны, следующий шаг — kompas_connect и kompas_get_context. "
                + "Повторный захват тем же владельцем второго Worker не создаёт и поколение не меняет.",
                Sch.Props(),
                HostSession.AcquireCommand),

            Control("kompas_release_session", "Освободить сеанс",
                "Отдать CAD-сеанс другому чату, не завершая приложение-клиент. По умолчанию отказывает, "
                + "если в сеансе есть несохранённые документы (перечень приходит в ответе: DOCUMENT_DIRTY) "
                + "или незавершённая работа — выполняющаяся, очередная либо фоновая, чей ответ уже ушёл "
                + "(SESSION_RELEASE_BUSY). Сохранение и закрытие делаются отдельными инструментами с "
                + "явными параметрами: сервер не сохраняет и не отказывается от правок молча, "
                + "принудительного освобождения нет. Освобождение останавливает Worker: зарегистрированные "
                + "документы закрываются документированным закрытием «не сохранять», документы с "
                + "несохранёнными изменениями перед этим сохраняются СПАСАТЕЛЬНОЙ КОПИЕЙ в служебный каталог "
                + "(файл клиента не трогается; см. руководство оператора, «Контрольные и спасательные "
                + "копии»), собственный (launched) экземпляр КОМПАС завершается документированным "
                + "KompasObject.Quit(), а если процесс после него всё ещё жив — завершается по своему PID, и "
                + "журнал Worker называет это отдельно. Пользовательский attached КОМПАС остаётся "
                + "запущенным. MCP-транспорт сохраняется: этот Хост остаётся на "
                + "связи и позже может занять сеанс снова. Повторный вызов безопасен и различает "
                + "«уже освобождён» и «освобождён этим запросом». Повтор с тем же operation_id "
                + "возвращает записанный исход и освобождения заново не выполняет; новый operation_id "
                + "начинает освобождение заново. Журнал операций инструмент не пишет: исходы хранятся "
                + "в памяти процесса, поэтому перезапуск Хоста историю повторов не несёт. Отдельный "
                + "отказ DOCUMENT_STATE_UNKNOWN приходит, когда Worker терялся или перезапускался: его "
                + "документы новому Worker не известны, и правки могли остаться несохранёнными. Выход "
                + "один и он явный — acknowledge_unknown_document_state=true.",
                Sch.Props(
                    ("operation_id", Sch.Described(Sch.Nullable(Sch.Ref("#/$defs/operation_id")), OperationIdField)),
                    ("acknowledge_unknown_document_state", Sch.Nullable(Sch.Bool(
                        "Принять на себя неизвестное состояние документов: Worker терялся или "
                        + "перезапускался, и правки его документов могли остаться в КОМПАС "
                        + "несохранёнными. По умолчанию false — освобождение тогда отказывает кодом "
                        + "DOCUMENT_STATE_UNKNOWN. Сервер НЕ проверяет, сохранились ли правки: "
                        + "подтверждение переносит этот риск на клиента.")))),
                HostSession.ReleaseCommand,
                destructive: true,
                replaysOperationId: true),

            // Operation control answers from the durable journal and the Host's own phase: it never waits
            // for the Worker and never touches COM, so it works while the CAD lane is busy (spec 1.8).
            // History: docs/decisions/host.md#operation-control
            Control(HostSession.OperationStatusTool, "Состояние операции",
                "Состояние одной операции по operation_id: queued (стоит в очереди Хоста и в Worker не "
                + "уходила), running (передана в Worker), succeeded, failed, cancelled, outcome_unknown. "
                + "Отвечает из журнала операций и фазы Хоста: к COM не обращается, Worker не ждёт, поэтому "
                + "работает и при занятом CAD-канале. Поля: tool, document_id, revision_before (исходная "
                + "ревизия), needs_reconciliation (исход неизвестен и требует согласования), "
                + "cancel_requested, result завершённой операции, error и partial_effects. Неизвестный "
                + "operation_id даёт OPERATION_NOT_FOUND: это не ошибка аргумента, id берётся из ответа, "
                + "который выдал операцию. ВТОРОЙ РЕЖИМ — request_id из details отказа OUTCOME_UNKNOWN "
                + "читающей операции (measure_gap, check_interference): Хост удерживает её посчитанный "
                + "ответ и отдаёт здесь status, result, revision_answer, revision_now, stale (true — "
                + "документ изменился после ответа, false — ревизия совпала, null — сверить нечем) и "
                + "expires_utc; пока ответ считается, status=running. Удержание живёт только в памяти "
                + "Хоста: срок и число ответов ограничены (retention), перезапуск Worker или Хоста ответ "
                + "теряет.",
                Sch.Props(
                    ("operation_id", Sch.Described(Sch.Nullable(Sch.Ref("#/$defs/operation_id")), OperationIdField)),
                    ("request_id", Sch.Nullable(Sch.Str(
                        "request_id читающей операции из details отказа OUTCOME_UNKNOWN: забирает удержанный "
                        + "ответ вместо operation_id.", "^[0-9a-f]{32}$")))),
                HostSession.OperationStatusCommand),

            Control(HostSession.OperationCancelTool, "Отменить операцию",
                "Просит прекратить операцию по operation_id. Очередная (queued) снимается из очереди Хоста "
                + "до отправки в Worker: ответ несёт status=cancelled и confirmed=true, документ не "
                + "менялся. Выполняющаяся (running) НЕ прерывается: COM-поток не обрывается насильно "
                + "(спец. 1.8), ответ несёт cancel_requested=true и статус running, а итог будет тем, "
                + "который реально вышел. Завершённая операция не меняется, ответ называет её состояние. "
                + "Неизвестный operation_id даёт OPERATION_NOT_FOUND.",
                Sch.Props(("operation_id", Sch.Described(Sch.Ref("#/$defs/operation_id"), OperationIdField))),
                HostSession.OperationCancelCommand),

            Control(HostSession.OperationReconcileTool, "Согласовать исход операции",
                "Определяет фактический исход операции, у которой он неизвестен (outcome_unknown): "
                + "сравнивает записанные в журнале документ и исходную ревизию с текущей ревизией "
                + "документа. Три ответа: applied (ревизия выросла, и других операций по этому документу "
                + "в том же окне журнал не знает — запись получает итог, метка снимается), not_applied "
                + "(ревизия равна исходной — команда следа не оставила, запись получает отказ "
                + "OPERATION_NOT_APPLIED и метка снимается), undetermined (доказать нельзя: две операции "
                + "в одном окне, документ заменён, ревизия не читается — запись остаётся outcome_unknown "
                + "с причиной). Команда НЕ повторяется ни в одном из исходов. Ответ несёт status "
                + "операции, outcome, needs_reconciliation, revision_before, revision_now и reason.",
                Sch.Props(("operation_id", Sch.Described(Sch.Ref("#/$defs/operation_id"), OperationIdField))),
                HostSession.OperationReconcileCommand),

            Mutation("kompas_connect", "Подключиться к КОМПАС",
                "attach — подключиться к уже запущенному экземпляру (нужен однозначный выбор, иначе AMBIGUOUS_APPLICATION; при НУЛЕ кандидатов код APPLICATION_DISCONNECTED с причиной reason: kompas_process_not_running — процесс не запущен, kompas_process_not_in_rot — запущен, но не зарегистрирован в ROT, rot_empty — перечисление ROT пусто; в details приходят kompas_process_ids, rot_entries_matching_kompas, rot_total_entries и rot_other_entries — СЧЁТЧИК прочих записей ROT; имена чужих документов в отказе не выдаются вовсе); launch — запустить собственный. Обычные инструменты новое приложение не создают. Ответ называет приложение объектом application (application_name, application_version). КАНДИДАТЫ attach — экземпляры, зарегистрированные в Running Object Table (ROT) под ProgID КОМПАС, а НЕ все процессы KOMPAS.exe: процесс без записи в ROT кандидатом не является, поэтому running_instances и rot_kompas_entries в kompas_capabilities — разные числа. При нескольких кандидатах нужен явный process_id: выбор «первого попавшегося» запрещён. Если сохранённый ответ проверки обновлений говорит, что выпуск новее установленного, ПЕРВЫЙ успешный kompas_connect сеанса Хоста добавляет в result.notes одну строку: установленную и доступную версии и may_break; следующий connect этой сессии строки не несёт, а подробности и порядок обновления даёт kompas_health (поле update).",
                Sch.Props(
                    ("mode", Sch.Enum("Способ получения экземпляра.", "attach", "launch")),
                    ("process_id", Sch.Nullable(Sch.Int("Явный PID экземпляра КОМПАС для attach."))),
                    ("make_visible", Sch.Bool(
                        "Показать окно КОМПАС. По умолчанию false. Семантика разная для launch и attach: "
                        + "launch — экземпляр наш, поэтому false его явно прячет (как измерялось в P0.4b); "
                        + "attach — экземпляр пользовательский, false НЕ скрывает уже видимое окно, а true "
                        + "его показывает. Документы, создаваемые и открываемые дальше, наследуют "
                        + "фактическую (наблюдённую, а не запрошенную) видимость экземпляра: видимое "
                        + "приложение даёт видимые документы. Поле visible в ответе — наблюдение "
                        + "(свойство Visible приложения И IsWindowVisible главного окна), а не факт "
                        + "вызова: наличие HWND о видимости не говорит ничего.", false))),
                WorkerCommands.Connect,
                requiresDocument: false),

            Mutation("kompas_disconnect", "Отсоединиться",
                "По умолчанию только отсоединяет сервер. close_owned_application закрывает тот экземпляр, "
                + "который сервер запустил сам; пользовательский КОМПАС не завершается никогда. Собственный "
                + "экземпляр завершается так, чтобы не остаться висеть: документы с несохранёнными "
                + "изменениями сначала сохраняются СПАСАТЕЛЬНОЙ КОПИЕЙ в служебный каталог (файл клиента при "
                + "этом не трогается, путь копии приходит в ответе), затем все документы закрываются "
                + "документированным закрытием «не сохранять» (IKompasDocument.Close(kdDoNotSaveChanges)), и "
                + "только потом вызывается KompasObject.Quit(). Принудительное завершение по PID — последняя "
                + "мера: оно применяется, лишь если после Quit() процесс СВОЕГО экземпляра всё ещё жив, и о "
                + "нём сообщает killed_by_pid. Экземпляр, к которому сервер ПОДКЛЮЧИЛСЯ (attach), не "
                + "закрывается и не завершается никогда. Всё завершение ограничено бюджетом времени "
                + "session_end_budget_ms (меньше окна, после которого Хост убивает Worker): копии снимаются, "
                + "пока бюджет позволяет, и документ, которому бюджета не хватило, НАЗВАН причиной в "
                + "rescue_copies, а не пропущен молча; столько же названо полем rescue_skipped_by_budget, "
                + "не закрытые документы — close_skipped_by_budget. Ответ несёт owned_instance_shutdown с "
                + "полями quit_issued, process_exited, process_id, killed_by_pid, rescue_copies, problems, "
                + "session_end_budget_ms, rescue_skipped_by_budget, close_skipped_by_budget и phase_ms "
                + "(миллисекунды по фазам: rescue, close, quit).",
                Sch.Props(
                    ("application_id", Sch.Ref("#/$defs/application_id")),
                    ("close_owned_application", Sch.Bool("Штатно завершить собственный (launched) экземпляр.", false))),
                WorkerCommands.Disconnect,
                requiresDocument: false),

            Mutation("kompas_create_document", "Создать документ",
                "Новый несохранённый документ с UUID. Возвращает контекст с revision=1. Создаются "
                + "деталь, сборка, чертёж и документ-спецификация; фрагмент не создаётся. ГРАНИЦА ПОЛЯ name: у "
                + "детали и сборки это имя объекта (ksPart.name), а у ЧЕРТЕЖА имя маршрутом создания не "
                + "задаётся — справка v24 "
                + "не документирует записываемого имени 2D-документа (idocuments_add.html принимает только тип "
                + "и видимость), поэтому поле у kind=drawing НЕ применяется, и наименование в основной "
                + "надписи задаётся kompas_set_title_block; значение по умолчанию («Деталь») кладёт туда само "
                + "ядро, и это не следствие записи. У kind=specification поля name и marking ОТВЕРГАЮТСЯ: у "
                + "документа-спецификации нет ни имени объекта, ни обозначения детали; стиль — умолчание "
                + "ядра (IDocuments.Add называет только тип и видимость). "
                + "ФОРМАТ ЛИСТА (только kind=drawing): sheet_format = a0…a5 или user, sheet_orientation = "
                + "portrait (книжная) или landscape (альбомная), sheet_multiplicity — кратность стандартного "
                + "формата; у user стороны задаются sheet_width_mm и sheet_height_mm "
                + "(isheetformat_format.html, isheetformat_verticalorientation.html, "
                + "isheetformat_formatmultiplicity.html, isheetformat_formatwidth.html). Без этих полей "
                + "остаётся формат ШАБЛОНА КОМПАС — A4 книжный, и это не умолчание ЕСКД, а шаблон: "
                + "формат выбирайте по габаритам изображений и их масштабу ДО расстановки видов. Ответ "
                + "называет ФАКТИЧЕСКИЙ лист, прочитанный из документа после Update (поле sheet), а "
                + "расхождение запроса и прочитанного — отказ, не успех.",
                Sch.Props(
                    ("application_id", Sch.Ref("#/$defs/application_id")),
                    ("kind", Sch.Enum("Тип документа: деталь, сборка, чертёж или документ-спецификация.",
                        "part", "assembly", "drawing", "specification")),
                    ("name", Sch.Nullable(Sch.Str(
                        "Имя объекта (ksPart.name) для детали и сборки. У kind=drawing не применяется: "
                        + "наименование в штампе задаёт kompas_set_title_block.",
                        maxLength: 256))),
                    ("marking", Sch.Nullable(Sch.Str("Обозначение.", maxLength: 128))),
                    ("sheet_format", Sch.Nullable(Sch.Enum(
                        "Формат листа чертежа. Без поля — формат шаблона КОМПАС, а не умолчание ЕСКД.",
                        "a0", "a1", "a2", "a3", "a4", "a5", "user"))),
                    ("sheet_orientation", Sch.Nullable(Sch.Enum(
                        "Ориентация листа: portrait — книжная, landscape — альбомная. Только со "
                        + "стандартным форматом.",
                        "portrait", "landscape"))),
                    ("sheet_multiplicity", Sch.Nullable(Sch.Int(
                        "Кратность стандартного формата: лист в N раз шире по короткой стороне. "
                        + "Только со стандартным форматом."))),
                    ("sheet_width_mm", Sch.Nullable(Sch.Num(
                        "Ширина произвольного формата (sheet_format=user), мм.",
                        exclusiveMin: true, exclusiveMinValue: 0d))),
                    ("sheet_height_mm", Sch.Nullable(Sch.Num(
                        "Высота произвольного формата (sheet_format=user), мм.",
                        exclusiveMin: true, exclusiveMinValue: 0d)))),
                WorkerCommands.CreateDocument,
                requiresDocument: false),

            Mutation("kompas_open_document", "Открыть документ",
                "Открывает файл из разрешённого корня. Если файл уже открыт, возвращается тот же document_id — второго экземпляра не происходит. "
                + "До обращения к КОМПАС файл проверяется на занятость другим процессом: занятый файл даёт FILE_LOCKED с причиной и, если ОС называет владельца, процессом-владельцем. "
                + "Владелец может быть НЕ назван: поиск идёт с собственным коротким бюджетом, чтобы отказ не опоздал (опоздавший отказ клиент видит как running), и тогда owner_process пуст, а причина названа в owner_process_note. "
                + "Это нужно потому, что на занятый файл КОМПАС показывает модальный диалог и вызов открытия не возвращается, пока диалог не закроют вручную. "
                + "Сессия видит ТОЛЬКО документы того экземпляра КОМПАС, к которому подключена: файл, открытый в другом окне КОМПАС, открывается этим вызовом заново в своём экземпляре. "
                + "Документ-спецификация .spw открывается документированным IDocuments.Open и получает kind=specification: его строки читает kompas_get_specification_document.",
                Sch.Props(
                    ("application_id", Sch.Ref("#/$defs/application_id")),
                    ("path", Sch.Ref("#/$defs/path")),
                    ("access", Sch.Enum("read_only — без намерения изменять; edit — будет правка.", "read_only", "edit"))),
                WorkerCommands.OpenDocument,
                requiresDocument: false),

            ReadOnly("kompas_list_documents", "Список документов",
                "Документы, зарегистрированные сервером в этом экземпляре. Ничего не сохраняет и не открывает. " +
                "НЕИЗВЕСТНЫЙ ИЛИ ОТКЛЮЧЁННЫЙ application_id (в том числе после kompas_disconnect) даёт названный " +
                "отказ APPLICATION_DISCONNECTED с retry_policy=reacquire_context, а не пустой список: пустой " +
                "список означал бы «в экземпляре нет документов», то есть выдавал бы отключённый сеанс за " +
                "измеренный ноль. Переподключитесь и перечитайте контекст — идентификаторы документов прежнего " +
                "экземпляра недействительны.",
                Sch.Props(("application_id", Sch.Ref("#/$defs/application_id"))),
                WorkerCommands.ListDocuments),

            ReadOnly("kompas_get_context", "Контекст документа",
                "Тип, путь, признак изменения, ревизия, число тел и признаков. feature_count считает "
                + "ТЕ ЖЕ операции дерева (o3d_operationElement = 110), что и kompas_list_features, и "
                + "эскизы в него НЕ входят — их перечисляет kompas_list_sketches. Обязательный первый "
                + "шаг перед любой правкой. Поле external_change_detection говорит, насколько верить "
                + "отслеживанию правок не через сервер: reliable НЕ заявляется — событие перестроения "
                + "приходит не на всяком маршруте правки, поэтому у документа всегда conservative. Чужую "
                + "правку называют в unverified_aspects (external_change_detected) ОБА маршрута — событие "
                + "без своей мутации и СВЕРКА ОТПЕЧАТКА при чтении контекста; любой поднимает ревизию на 1 "
                + "и гасит старые ссылки, маркер приходит ОДИН раз на изменение. Правка без перестроения "
                + "отпечаток не меняет. У ЧЕРТЕЖА контекст несёт поле sheet — формат листа, ориентацию, "
                + "кратность, стороны в мм и место внутри рамок (GetPlaceInsideFrames), прочитанные из "
                + "документа; у детали, сборки и спецификации поля нет. Формат листа меняет "
                + "kompas_set_sheet_format.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("detail", Sch.Enum(
                        "minimal — только счётчики; full — добавляет габарит и отпечаток состояния. Габарит "
                        + "идёт ДВУМЯ блоками с названной областью: gabarit.full — весь документ-модель "
                        + "(эскизы и вспомогательная геометрия ВКЛЮЧЕНЫ, в том числе оси, созданные "
                        + "kompas_rotated по двум точкам, — ось шире материала расширяет этот габарит), "
                        + "gabarit.bodies — только сплошные "
                        + "тела (сравнивать с list_bodies). Это разные величины: эскиз или ось вне материала "
                        + "увеличивает full и не меняет bodies. Отпечаток состояния (fingerprint) построен "
                        + "по full и потому тоже чувствителен к эскизам и осям. ГРАНИЦА ГАБАРИТА: у обрезанных "
                        + "аналитических поверхностей габарит метода может быть БОЛЬШЕ точной оболочки "
                        + "(измерено: 23,0000 мм против сетки 22,98238 мм), поэтому он назван в scope обоих "
                        + "блоков, а неподвижный габарит не доказывает неизменности геометрии — в том числе "
                        + "в отпечатке, который им пользуется. КОМПОНЕНТЫ ВНЕ ГАБАРИТА: "
                        + "gabarit.excluded_components называет компоненты, которые сборка держит в "
                        + "списке, а габарит из-за видимости не учитывает (reason hidden|excluded, имя, "
                        + "ссылка, число тел); gabarit.warnings говорит, если их материал лежит ЗА "
                        + "габаритом — сверка с ksPart.GetGabarit без учёта видимости. У исключённого из "
                        + "расчёта component_ref = null: IPart7.PartsEx его не перечисляет.",
                        "minimal", "full"))),
                WorkerCommands.GetContext,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_save_document", "Сохранить документ",
                "Save без пути или SaveAs с путём. Возвращает размер и SHA256 файла и обновлённый контекст: успех COM сам по себе не принимается На сборке с подсборками поле saved_subassembly_files называет файлы подсборок, которые записало ЭТО сохранение (измерено: сохранение верхней сборки записывает файл подсборки, компонент которой правили), — файл, отметка которого не сдвинулась, не называется. "
                + "Расширение target_path обязано называть вид документа: деталь — .m3d, сборка — .a3d, чертёж — "
                + ".cdw, фрагмент — .frw, спецификация — .spw (справка: «Файл детали имеет расширение m3d», «Файл "
                + "сборки имеет расширение a3d»). ИЗМЕРЕНО: при видимом окне КОМПАС сборка, сохранённая в путь "
                + ".m3d, записывается ДЕТАЛЬЮ без компонентов (FileType=4), а у невидимого окна файл остаётся "
                + "сборкой, поэтому вид файла по расширению не обещается. Ответ читает вид ЗАПИСАННОГО файла по "
                + "его собственной метке и называет его в file_kind; файл другого вида — VERIFICATION_FAILED с "
                + "названным видом файла и ожидаемым расширением, а не успех. Если метка не прочитана, file_kind "
                + "= null и совпадение вида названо в warnings неподтверждённым. Цель, расширение которой "
                + "называет другой вид, получает в warnings save_target_states_another_kind. "
                + "КАТАЛОГ ЦЕЛИ: отсутствующий каталог target_path СОЗДАЁТСЯ этим вызовом (так же поступают "
                + "kompas_export_step/stl/drawing), а факт создания называется в warnings "
                + "save_directory_created; каталог, который создать не удалось, — отказ SAVE_FAILED с его "
                + "именем, а не молчаливый target_missing.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("target_path", Sch.Nullable(Sch.Ref("#/$defs/output_path")))),
                WorkerCommands.SaveDocument,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_close_document", "Закрыть документ",
                "Без явной dirty_policy изменённый документ — DOCUMENT_DIRTY; неподтверждённое закрытие — OUTCOME_UNKNOWN, а не успех.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("dirty_policy", Sch.Enum("refuse — отказать; save — сохранить и закрыть; discard — закрыть без сохранения.", "refuse", "save", "discard"))),
                WorkerCommands.CloseDocument,
                requiresDocument: true),

            Mutation("kompas_checkpoint", "Контрольная точка документа",
                "Контрольная точка — КОПИЯ ФАЙЛА документа в служебном каталоге, а не снимок модели в "
                + "памяти: create копирует файл с диска, restore пишет его обратно и открывает заново, "
                + "drop удаляет точку. ДЕТАЛЬ и ЧЕРТЁЖ — один файл. СБОРКА — весь граф: верхний файл и "
                + "каждый уникальный файл компонента (план по kompas_list_components с recursive=true), "
                + "один файл — одна запись files[]; файла нет на диске — отказ до записи. ЦЕНА СБОРКИ: "
                + "запись НЕАТОМАРНА (N файлов), restore закрывает документы и верхней сборки, и "
                + "компонентов, а external_parts решает, защищать ли компоненты: copy (по умолчанию) "
                + "копирует их, read_only копирует только верхний файл и компоненты точкой не защищены. "
                + "Ссылки в копии НЕ переназначаются (копия байтовая): restore пишет файлы по записанным "
                + "путям, и переназначение сделало бы восстановленную сборку ссылающейся на каталог точки. "
                + "create: у документа без файла — CHECKPOINT_NO_FILE (сначала kompas_save_document с "
                + "target_path); у изменённого документа без save_first — CHECKPOINT_NEEDS_SAVE, потому "
                + "что копия сняла бы ПРЕЖНЕЕ состояние файла, а save_first=true сначала сохраняет. "
                + "Манифест точки пишется последним, bytes и sha256 снимаются с копии. "
                + "restore: манифест и ВСЕ копии проверяются ДО записи (не сходится — CHECKPOINT_DAMAGED, "
                + "не записано ничего); открытые документы путей точки (верхний и компоненты) закрываются с "
                + "dirty_policy=discard, поэтому НЕСОХРАНЁННЫЕ ПРАВКИ ПОСЛЕ ТОЧКИ ТЕРЯЮТСЯ — это и есть "
                + "смысл восстановления. "
                + "Пишутся только пути внутри записываемого корня, файл «только чтение» не перезаписывается. "
                + "Хотя бы один файл не записался — partial_effects=true, files_restored и files_failed "
                + "называют каждый файл, верхний документ НЕ открывается, точка остаётся и повтор возможен. "
                + "После успеха: document_id_after НОВЫЙ, поэтому ВСЕ ссылки (body_ref, face_ref, edge_ref, "
                + "sketch_ref, feature_ref, component_ref) мертвы, а шаги с ПРЕЖНИМИ operation_id повторять "
                + "нельзя — журнал вернёт записанный исход, и модель останется прежней. История отмены "
                + "КОМПАСа не используется. "
                + "drop: допустим только checkpoint_id; document_id и поля других действий отвергаются "
                + "INVALID_ARGUMENT до COM. Манифест удаляется первым, чтобы недоделанное удаление не "
                + "выглядело целой точкой; занятый файл называется в files_failed. "
                + "ПРЕДЕЛ — 8 точек на путь документа, девятая отказывает CHECKPOINT_LIMIT с перечнем; "
                + "автоматической уборки нет, старейшую точка не удаляет (это отменило бы точку, ради "
                + "которой её снимали) — удаляйте явно через drop. Точки переживают переоткрытие и "
                + "перезапуск сервера: они лежат по ХЕШУ ПУТИ, а не по document_id.",
                Sch.Props(
                    ("action", Sch.Enum(
                        "create — снять точку; restore — вернуть файл к точке; drop — удалить точку.",
                        "create", "restore", "drop")),
                    ("document_id", Sch.Described(Sch.Nullable(Sch.Ref("#/$defs/document_id")),
                        "Документ. Обязателен для create; для restore необязателен — путь берётся из "
                        + "манифеста, и если документ этого пути не открыт, закрывать нечего. При drop поле "
                        + "отвергается INVALID_ARGUMENT: допустим только checkpoint_id.")),
                    ("checkpoint_id", Sch.Nullable(Sch.Str(
                        "Идентификатор точки из ответа create (create/restore/drop). Для restore и drop "
                        + "обязателен; create его отвергает.", maxLength: 64))),
                    ("label", Sch.Nullable(Sch.Str(
                        "Метка точки, до 64 символов: попадает в манифест и в список. Только create.",
                        maxLength: 64))),
                    ("save_first", Sch.Nullable(Sch.Bool(
                        "Сохранить документ перед копией. По умолчанию false: изменённый документ без "
                        + "этого флага отвергается CHECKPOINT_NEEDS_SAVE. Только create.", false))),
                    ("external_parts", Sch.Nullable(Sch.Enum(
                        "Только сборка (деталь и чертёж отвергают поле): copy — компоненты копируются в "
                        + "точку (по умолчанию); read_only — копируется только верхний файл, ссылки ведут "
                        + "на исходные файлы компонентов и точка их не защищает. Только create.",
                        "copy", "read_only"))),
                    ("reopen", Sch.Nullable(Sch.Bool(
                        "Открыть файл заново после записи. По умолчанию true; false оставляет документ "
                        + "закрытым. Только restore.", true)))),
                WorkerCommands.Checkpoint,
                requiresDocument: false),

            ReadOnly("kompas_list_checkpoints", "Список контрольных точек",
                "Точки одного документа: те же, что снимает kompas_checkpoint (копии ФАЙЛА в служебном "
                + "каталоге; у сборки — несколько файлов графа). Задаётся РОВНО ОДНО поле: document_id "
                + "(путь берётся из контекста документа) либо path (файл документа, абсолютный). Ответ: "
                + "document_path, каталог точек, предел (8) и массив checkpoints с checkpoint_id, "
                + "created_at, label, revision, document_id, kind, saved (снималась ли копия после "
                + "сохранения), dirty_before, files (path, copy_name, bytes, sha256), files_count и "
                + "bytes_total. Каталоги без манифеста или с неразобранным манифестом — "
                + "отдельный список unreadable с причиной: незавершённая точка не выдаётся за целую. "
                + "Список находит точки и ПОСЛЕ восстановления: каталог документа называется хешем ПУТИ, "
                + "а не document_id, который восстановление меняет.",
                Sch.Props(
                    ("document_id", Sch.Nullable(Sch.Ref("#/$defs/document_id"))),
                    ("path", Sch.Described(Sch.Nullable(Sch.Ref("#/$defs/path")),
                        "Абсолютный путь файла документа, чьи точки читаются."))),
                WorkerCommands.ListCheckpoints,
                requiresDocument: false,
                requiresOperationId: false),

            ReadOnly("kompas_list_features", "Признаки",
                "ОПЕРАЦИИ дерева модели с непрозрачными ссылками, привязанными к ревизии: "
                + "перечисляется коллекция типа o3d_operationElement = 110 — по obj3dtype.html "
                + "«Операции (от o3d_baseExtrusion до o3d_cylindricSpiral)». ЭСКИЗЫ В ЭТОТ ПЕРЕЧЕНЬ "
                + "НЕ ВХОДЯТ: эскиз — отдельный тип дерева (o3d_sketch = 5, «эскиз»), и перечисляет "
                + "его kompas_list_sketches. Число операций в том же смысле даёт feature_count из "
                + "kompas_get_context. Ссылка на признак - живая: на неизменённой ревизии два чтения "
                + "возвращают один id; после удаления признака, перестроения или переоткрытия прежняя "
                + "отвергается STALE_REFERENCE.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.ListFeatures,
                requiresDocument: true,
                requiresOperationId: false),

            ReadOnly("kompas_list_sketches", "Эскизы",
                "Перечисляет ЭСКИЗЫ детали с непрозрачными ссылками, привязанными к текущей ревизии. "
                + "Маршрут документирован: ksPart.EntityCollection(o3d_sketch = 5) — «При создании "
                + "массив заполняется объектами указанного типа, содержащимися в компоненте» "
                + "(kspart_entitycollection.html); тип «o3d_sketch 5 эскиз» → ksSketchDefinition / "
                + "ISketch (obj3dtype.html). Тот же набор документирован в API7 "
                + "(IModelContainer::Sketchs → ISketchs, isketchs.html), но взят маршрут API5: строка "
                + "обязана нести ТОТ ЖЕ объект, которым адресует эскиз остальной сервер. "
                + "ЭТО НЕ kompas_list_features: там операции дерева (o3d_operationElement = 110), и "
                + "эскизы в тот перечень не входят. Строка несёт ссылку, имя, порядковый номер в "
                + "коллекции (ПОЗИЦИЯ, а не адрес: перестроение её сдвигает), признак создания и имя "
                + "опорной плоскости, прочитанное ksSketchDefinition.GetPlane(). Непрочитанное поле — "
                + "null с причиной в notes, а не ноль и не «нет». "
                + "ССЫЛКА ОДНА НА ОДИН ЭСКИЗ: если сеанс уже держит живую ссылку на тот же эскиз "
                + "(тот же объект COM), возвращается ОНА, а не выпускается вторая; новая выпускается "
                + "только тогда, когда живой ссылки нет. Ссылка живёт до перестроения или "
                + "переоткрытия документа: после них прежняя отвергается STALE_REFERENCE, и её берут "
                + "заново этим инструментом. Ревизию чтение не поднимает. Ответ — ОБЪЕКТ "
                + "{rows, route, notes}: строки, названный маршрут и замечания уровня коллекции. Пустой "
                + "rows означает «эскизов нет», и это отличимо от отказа — пустой массив без маршрута "
                + "не отличался бы от «коллекция не прочитана». "
                + "УДАЛИТЬ эскиз — kompas_delete_feature по ссылке sketch_ref из этой строки.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.ListSketches,
                requiresDocument: true,
                requiresOperationId: false),

            ReadOnly("kompas_list_bodies", "Тела",
                "Тела документа: тип, габарит, число граней и уникальных рёбер. Ссылка на тело — ручка, " +
                "а не идентификатор: каждый вызов перечисляет заново и выдаёт новую строку для того же тела " +
                "(измерено: четыре вызова подряд на неизменённом теле дают четыре разные строки). Сверять тела " +
                "между снимками следует по габариту или объёму, а не по строке ссылки. Прежняя строка при этом " +
                "остаётся рабочей для kompas_measure, пока документ не перестроен: после перестроения, " +
                "перезагрузки или закрытия все ссылки предыдущей ревизии отвергаются с STALE_REFERENCE — " +
                "молчаливого переподбора по геометрии сервер не делает.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.ListBodies,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_set_visibility", "Скрыть или показать экземпляр или тело",
                "Меняет признак видимости ОДНОГО объекта по адресу, которым уже пользуются инструменты "
                + "продукта: component_ref из kompas_list_components (вложенный экземпляр тоже — маршрут "
                + "API7, адрес API5 не нужен) либо body_ref из kompas_list_bodies. Ровно один адрес: ни "
                + "одного или оба — INVALID_ARGUMENT до COM. ЧТЕНИЕ: состояние экземпляра отдаёт "
                + "kompas_get_component_properties (поле hidden, маршрут API5 ksPart.hidden), состояние "
                + "тела — поле hidden строк kompas_list_bodies (маршрут API7 IBody7.Hidden). ЗАПИСЬ: "
                + "imodelobject_hidden.html объявляет Hidden читаемым и записываемым, "
                + "imodelobject_update.html требует Update, поэтому ОТВЕТ — НАБЛЮДЕНИЕ, прочитанное "
                + "ПОСЛЕ записи (hidden_before/hidden_after, observed_state = hidden|visible|not_read), "
                + "а не возврат сеттера; запись, не подтверждённая обратным чтением, — VERIFICATION_FAILED, "
                + "а не успех. Ревизия поднимается только когда состояние действительно изменилось; "
                + "document_changed_before/after — признак «документ изменён» самого ядра "
                + "(IKompasDocument.Changed). СКРЫТИЕ НЕ УДАЛЯЕТ И НЕ ИСКЛЮЧАЕТ ИЗ РАСЧЁТА: справка "
                + "называет Hidden состоянием видимости объекта; объём и масса этим вызовом не "
                + "перечитываются, и это названо в unverified_aspects. Предпросмотр «в окне» — "
                + "существующая видимость приложения (kompas_connect: make_visible), отдельного режима "
                + "у этого инструмента нет.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("component_ref", Sch.Nullable(Sch.Str(
                        "Ссылка на экземпляр из kompas_list_components. Взаимоисключающе с body_ref."))),
                    ("body_ref", Sch.Nullable(Sch.Str(
                        "Ссылка на тело из kompas_list_bodies. Взаимоисключающе с component_ref."))),
                    ("visible", Sch.Bool(
                        "true — объект виден, false — скрыт. Обязателен: это и есть предмет записи."))),
                WorkerCommands.SetVisibility,
                requiresDocument: true,
                requiresRevision: true),

            // ===== model colour (customer request, 0.18) =====
            // One route for three addresses, all of them documented as owners of IColorParam7: the
            // document's own top component («Верхний компонент (сам документ)»), an assembly instance and
            // a solid body. History: docs/decisions/adapter-core.md#model-color
            ReadOnly("kompas_get_color", "Цвет и оптика объекта",
                "Читает цвет и оптические свойства ОДНОГО объекта: самой модели (верхний компонент "
                + "документа — «деталь целиком»), экземпляра сборки (component_ref из "
                + "kompas_list_components, вложенный тоже) или тела (body_ref из kompas_list_bodies). "
                + "Адрес — НЕ БОЛЕЕ ОДНОГО: оба сразу — INVALID_ARGUMENT; ни одного — сама модель. "
                + "МАРШРУТ: API7 IColorParam7 — по справке дополнительный интерфейс IModelObject, IBody7 "
                + "и IEmbodiment, получаемый через IUnknown::QueryInterface (icolorparam7.html; "
                + "imodelobject.html п.6; ibody7.html п.3); у модели и экземпляра он берётся от IPart7 "
                + "(«TopPart - Верхний компонент (сам документ)», ikompasdocument3d_toppart.html). Поля: "
                + "color (целое, единицы ядра), use_color — НАБЛЮДЕНИЕ режима (own — собственный цвет, "
                + "owner — цвет сборки/хозяина, source — цвет источника, layer — цвет слоя, unknown — "
                + "«тип не определен» из usecolor.html), ambient, diffuse, specularity, shininess, "
                + "transparency, emission — числа 0…1 («от 0 до 1» на странице каждого члена). "
                + "ПРОЗРАЧНОСТЬ: по справке 1 — поверхность совершенно непрозрачная, 0 — полностью "
                + "прозрачная (icolorparam7_transparency.html). ФОРМАТ color справка НЕ называет (только "
                + "«Тип данных: long»): значение передаётся и возвращается как есть и как RGB не "
                + "истолковывается. ИЗМЕРЕНО: ядро хранит оптику шагом 0.01 (0.375 читается как 0.37), а "
                + "режим use_color выводится из состояния объекта и записью не задаётся — у модели он "
                + "читается unknown. Цвет — свойство ОТОБРАЖЕНИЯ: объём, масса и состав этим вызовом не "
                + "перечитываются. Меняет — kompas_set_color.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("component_ref", Sch.Nullable(Sch.Str(
                        "Ссылка на экземпляр из kompas_list_components. Взаимоисключающе с body_ref."))),
                    ("body_ref", Sch.Nullable(Sch.Str(
                        "Ссылка на тело из kompas_list_bodies. Взаимоисключающе с component_ref.")))),
                WorkerCommands.GetColor,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_set_color", "Задать цвет и оптику объекта",
                "Меняет цвет и оптические свойства ОДНОГО объекта: самой модели (верхний компонент "
                + "документа — «деталь целиком»), экземпляра сборки (component_ref, вложенный тоже) либо "
                + "тела (body_ref). Адрес — НЕ БОЛЕЕ ОДНОГО: оба сразу — INVALID_ARGUMENT; ни одного — "
                + "сама модель. ЗАПИСЬ ТОЛЬКО ПЕРЕДАННЫХ ПОЛЕЙ: непереданное поле не трогается, поэтому "
                + "один вызов может задать, например, только прозрачность. Запись цвета сама по себе "
                + "делает цвет собственным (ИЗМЕРЕНО: у тела и у экземпляра сборки режим после записи "
                + "читается own) — отдельного поля режима нет: use_color в ответе только читается. "
                + "ОТВЕТ — НАБЛЮДЕНИЕ: свойства перечитываются после записи (before/after, "
                + "written_fields, changed_fields), а не возвращается факт вызова; расхождение "
                + "записанного и прочитанного — отказ VERIFICATION_FAILED с обоими значениями и "
                + "partial_effects. ГРАНИЦЫ ДО COM: оптика — только 0…1 («от 0 до 1» на странице каждого "
                + "члена), иначе INVALID_ARGUMENT с именем поля. ПРИМЕНЕНИЕ: у модели и экземпляра "
                + "вызывается IModelObject::Update — «метод Update необходимо вызвать для объекта, "
                + "свойства которого были изменены … чтобы эти изменения вступили в силу» "
                + "(imodelobject_update.html); у тела такого предписания для цвета справка не даёт "
                + "(ibody7_update.html перечисляет имя, обозначение и свойства ММХ), и это названо в "
                + "unverified_aspects. ИЗМЕНЕНИЕ МОДЕЛИ: ревизия поднимается, если значение действительно "
                + "сдвинулось (в том числе при отказе после частичной записи); "
                + "document_changed_before/after — признак «документ изменён» самого ядра. ТОЧНОСТЬ: "
                + "ядро хранит оптику шагом 0.01, поэтому ответ может отличаться от заданного на "
                + "половину шага, и такое поле названо в notes (ИЗМЕРЕНО: 0.375 читается как 0.37). "
                + "ФОРМАТ color справка НЕ называет — значение ядра передаётся как есть и как RGB не "
                + "истолковывается. Цвет — свойство ОТОБРАЖЕНИЯ: объём и масса не перечитываются.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("component_ref", Sch.Nullable(Sch.Str(
                        "Ссылка на экземпляр из kompas_list_components. Взаимоисключающе с body_ref."))),
                    ("body_ref", Sch.Nullable(Sch.Str(
                        "Ссылка на тело из kompas_list_bodies. Взаимоисключающе с component_ref."))),
                    ("color", Sch.Nullable(Sch.Int(
                        "Цвет в единицах ядра — то же число, что вернул kompas_get_color. 32-битное целое "
                        + "(тип свойства long); порядок байтов справка не называет, поэтому «#RRGGBB» сюда "
                        + "не переводится. Не задан — цвет не меняется.",
                        int.MinValue, int.MaxValue))),
                    ("ambient", Sch.Nullable(Sch.Num("Общий свет, 0…1 (icolorparam7_ambient.html).",
                        ModelColorSpec.MinValue, ModelColorSpec.MaxValue))),
                    ("diffuse", Sch.Nullable(Sch.Num("Диффузия, 0…1 (icolorparam7_diffuse.html).",
                        ModelColorSpec.MinValue, ModelColorSpec.MaxValue))),
                    ("specularity", Sch.Nullable(Sch.Num("Зеркальность, 0…1 (icolorparam7_specularity.html).",
                        ModelColorSpec.MinValue, ModelColorSpec.MaxValue))),
                    ("shininess", Sch.Nullable(Sch.Num("Блеск, 0…1 (icolorparam7_shininess.html).",
                        ModelColorSpec.MinValue, ModelColorSpec.MaxValue))),
                    ("transparency", Sch.Nullable(Sch.Num(
                        "Прозрачность, 0…1 (icolorparam7_transparency.html). 1 — поверхность совершенно "
                        + "непрозрачная, 0 — полностью прозрачная.", ModelColorSpec.MinValue,
                        ModelColorSpec.MaxValue))),
                    ("emission", Sch.Nullable(Sch.Num("Излучение, 0…1 (icolorparam7_emission.html).",
                        ModelColorSpec.MinValue, ModelColorSpec.MaxValue)))),
                WorkerCommands.SetColor,
                requiresDocument: true,
                requiresRevision: true),

            // ===== BOM domain (block BOM_MINIMAL, profile bom-minimal-v1) =====
            // The route is the one measured by the BOM probe: ksDocument3D.PartCollection(true) → ksPart,
            // with the filters applied by the TOOL (an excluded/hidden instance stays in the collection).
            // History: docs/decisions/bom.md#bom-tool
            ReadOnly("kompas_get_bom", "Сводка BOM по сборке",
                "Сводка состава сборки: строки {file, name, marking, material, instances} и итоги "
                + "{instances, unique_files, skipped}. Группировка — по ПОЛНОМУ пути файла (никогда по "
                + "имени файла: два разных part.m3d в разных папках — две детали) либо по полному пути с "
                + "обозначением. ФИЛЬТРЫ — работа инструмента, а не КОМПАС: исключённый из расчёта и "
                + "скрытый экземпляры остаются в коллекции и в числе экземпляров (измерено), поэтому "
                + "пропуск делает код и считает его в skipped; инвариант ответа — сумма instances по "
                + "строкам плюс сумма skipped равна числу экземпляров обхода (instances_walked). Флаг, "
                + "который не прочитан, экземпляр НЕ отбрасывает. Рекурсия (recurse) — открытием файла "
                + "компонента: у ksPart в API5 коллекции компонентов нет, поэтому признак «деталь или "
                + "подсборка» без открытия не читается и recurse открывает файл каждого компонента. "
                + "Флаги hidden/excluded родителя распространяются на его содержимое. Открытый для "
                + "обхода документ закрывается и в списке документов сеанса не остаётся; подсборка, уже "
                + "открытая клиентом, не закрывается. Цикл ссылок и ненаходимый файл — отказ с путём, а "
                + "не молчаливый пропуск.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("include_hidden", Sch.Nullable(Sch.Bool(
                        "Включить скрытые экземпляры вместо пропуска.", false))),
                    ("include_excluded", Sch.Nullable(Sch.Bool(
                        "Включить исключённые из расчёта экземпляры.", false))),
                    ("include_standard", Sch.Nullable(Sch.Bool(
                        "Включить стандартные изделия.", false))),
                    ("recurse", Sch.Nullable(Sch.Bool(
                        "Обходить вложенные подсборки, открывая их файлы.", false))),
                    ("group_by", Sch.Nullable(Sch.Enum(
                        "Ключ группировки строк.", "file", "file+designation")))),
                WorkerCommands.GetBom,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_export_bom", "Выгрузить BOM в файл",
                "Пишет те же строки, что kompas_get_bom, в файл: формат выбирается расширением — .csv "
                + "или .json (иное расширение отвергается). CSV — UTF-8 с BOM-меткой и разделителем «;», "
                + "шапка file;name;marking;material;instances. Строки строит ОДИН код с kompas_get_bom, "
                + "поэтому ответ и файл разойтись не могут. Путь проверяется политикой путей записи "
                + "(поле output_path). Перезапись существующего файла — только с overwrite=true: без "
                + "флага выгрузка отказывает PATH_NOT_ALLOWED до построения строк, файл и модель не "
                + "тронуты. Ответ — то, что лежит на "
                + "диске: размер и SHA256, а не намерение записать.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("output_path", Sch.Ref("#/$defs/output_path")),
                    ("include_hidden", Sch.Nullable(Sch.Bool(
                        "Включить скрытые экземпляры вместо пропуска.", false))),
                    ("include_excluded", Sch.Nullable(Sch.Bool(
                        "Включить исключённые из расчёта экземпляры.", false))),
                    ("include_standard", Sch.Nullable(Sch.Bool(
                        "Включить стандартные изделия.", false))),
                    ("recurse", Sch.Nullable(Sch.Bool(
                        "Обходить вложенные подсборки, открывая их файлы.", false))),
                    ("group_by", Sch.Nullable(Sch.Enum(
                        "Ключ группировки строк.", "file", "file+designation"))),
                    ("overwrite", Sch.Nullable(Sch.Bool(
                        "Перезаписать существующий файл. По умолчанию false: перезапись без явного "
                        + "согласия — молчаливая потеря данных.", false)))),
                WorkerCommands.ExportBom,
                requiresDocument: true,
                requiresOperationId: true),

            // BOM-03: the SAME reference registry and the SAME ordinal route as kompas_delete_component,
            // so a stale reference is refused rather than answered from a foreign component.
            // History: docs/decisions/bom.md#component-properties
            ReadOnly("kompas_get_component_properties", "Свойства компонента",
                "Свойства одного экземпляра сборки: {file, name, marking, material, hidden, excluded, "
                + "standard, multi_body}. Ссылка — component_ref из kompas_list_components; разрешается "
                + "тем же кодом, что у kompas_delete_component, поэтому неверная или устаревшая ссылка "
                + "отвергается, а не читает чужой компонент. Читается документированными свойствами "
                + "ksPart (fileName, name, marking, material, hidden, excluded, standardComponent, "
                + "MultiBodyParts) по адресу — индексу в плоском ksDocument3D.PartCollection(true), "
                + "найденному сопоставлением записи с экземпляром по полному пути файла и размещению. "
                + "Поле, которого "
                + "не прочитано, возвращается null — «не прочитано», а не пусто и не false. Материал "
                + "читается тем же свойством, что у kompas_get_material и у kompas_get_bom. "
                + "ПРЕДЕЛ: у вложенного компонента адреса API5 нет, поэтому его свойства отвергаются "
                + "CAPABILITY_UNAVAILABLE; исключённый из расчёта экземпляр не попадает в "
                + "kompas_list_components, значит ссылки на него не существует и excluded у доступных "
                + "ссылок всегда false.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("component_ref", Sch.Str("Ссылка на экземпляр из kompas_list_components."))),
                WorkerCommands.GetComponentProperties,
                requiresDocument: true,
                requiresOperationId: false),

            // BOM-04: level (b) — the native specification objects, read only. Level (a) stays in
            // kompas_get_bom; the two are never mixed, and a difference between them is the answer.
            // History: docs/decisions/bom.md#spec-read
            ReadOnly("kompas_get_specification", "Спецификация модели",
                "Объекты родной спецификации КОМПАС в открытой модели: {section, section_number, position, "
                + "marking, name, quantity, unique_number, columns, column_types, column_editable} — то, что "
                + "занёс конструктор. columns — значения КОЛОНОК по ключу ТИПА и номера (format, zone, note, "
                + "mass, material, user, code, factory, document_number, document_name, document_code, "
                + "code_okp), column_types — какие колонки у объекта есть и тип их значения, column_editable — "
                + "что правка этой колонки проходит маршрутом правки строки; у строки МОДЕЛИ «Зона» названа "
                + "неписаной (измерено). Три ответа чтения: null — колонки у объекта нет, пустая строка — "
                + "колонка есть и пуста, 0 у массы — пустое число. unique_number — "
                + "номер, который документ присвоил строке: вместе с document_id и marking он и есть "
                + "row_ref, которым строка адресуется правкой. Ничего не считает и с деревом "
                + "сборки не смешивается: kompas_get_bom строит BOM по экземплярам, этот инструмент "
                + "показывает объекты спецификации, и расхождение между ними — нормальный ответ. "
                + "Список читается ISpecificationDescription.Objects (порядок — визуальный), тексты и "
                + "название раздела — ksGetSpcObjectColumnText по ТИПУ колонки и ksGetSpcSectionName, "
                + "колонки — ISpecificationObject.Columns и AdditionalColumns. "
                + "В модели нет объектов спецификации — пустой список и заметка, а не отказ. Поле, "
                + "которого не прочитано, возвращается null. ПРЕДЕЛ: сам документ-спецификация .spw этим "
                + "инструментом не читается — его строки читает kompas_get_specification_document; "
                + "объекты, не являющиеся базовыми (имя раздела, комментарий, начало блока и т.п.), "
                + "называются в notes своим документированным типом, а не выбрасываются молча; запись "
                + "объектов спецификации — отдельный наряд.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.GetSpecification,
                requiresDocument: true,
                requiresOperationId: false),

            // SPEC-01: the DOCUMENT level of the same block — the .spw itself, opened by its own
            // documented route and read through IKompasDocument, independent of the active tab.
            // History: docs/decisions/bom.md#spec-read-spw
            ReadOnly("kompas_get_specification_document", "Строки документа-спецификации (.spw)",
                "Объекты родной спецификации ДОКУМЕНТА .spw: {section, section_number, position, marking, "
                + "name, quantity, unique_number, columns, column_types} — тот же вид строк, что у "
                + "kompas_get_specification, но "
                + "прочитанный у "
                + "самого документа-спецификации. columns — значения КОЛОНОК по ключу ТИПА и номера "
                + "(format, zone, note, mass, material, user, code, factory, document_number, document_name, "
                + "document_code, code_okp), column_types — какие колонки у объекта есть и тип их значения "
                + "(ksValueTypeString/Integer/Float), column_editable — по тому же ключу признак, что правка "
                + "ЭТОЙ колонки проходит через API5-маршрут правки строки (замер тип за типом; остальные "
                + "типы правкой не пишутся). У .spw ячейки «Формат» и «Зона» вмещают до 3 символов (измерено: "
                + "три пишутся, четыре КОМПАС переносит в «Примечание»), поэтому правка и создание строки "
                + "отвергают более длинное значение для этих колонок ДО записи — признак «пишется» относится к "
                + "значению, которое в ячейку помещается. "
                + "Три ответа чтения различаются и означают разное: null — "
                + "колонки у объекта нет; \"\" — колонка есть и пуста; 0 у массы после сохранения — пусто "
                + "(колонка числовая, и пустое число документ отвечает нулём). Адресация — РОВНО ОДНО из path "
                + "(абсолютный путь к .spw, "
                + "политика путей чтения) и document_id уже открытого документа: оба поля сразу или ни "
                + "одного — INVALID_ARGUMENT до обращения к КОМПАС. Маршрут чтения — API7: IDocuments.Open → "
                + "IKompasDocument.SpecificationDescriptions.Active → Objects → Columns → ColumnItems, "
                + "поэтому активный документ сеанса не нужен. Открытие по path НЕ делает документ "
                + "активным: ответ называет document.document_id — id, которым этот документ закрывает "
                + "kompas_close_document — и document.opened_by_tool=true, и закрытие остаётся за клиентом "
                + "(kompas_close_document). Вторая, независимая дорога (API5 SpcActiveDocument → "
                + "GetSpecification → ksGetSpcObjectColumnText) читается ТОЛЬКО когда документ активен; "
                + "когда недоступна — это названо в unverified_aspects, а расхождение дорог — в notes. "
                + "Объекты без колонок (имя раздела, комментарий, начало блока и т.п.) называются в notes "
                + "своим документированным типом, а не выбрасываются молча. Отказы: PATH_NOT_ALLOWED, "
                + "DOCUMENT_NOT_FOUND (нет файла или не открылся), CAPABILITY_UNAVAILABLE (это не "
                + "документ-спецификация либо API7 недоступен). Строки .spw пишут kompas_specification_add_row, "
                + "kompas_specification_edit_row и kompas_specification_delete_row; открытый по path документ "
                + "открыт только для чтения, и запись требует kompas_open_document с access=edit.",
                Sch.Props(
                    ("path", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/path")),
                        "Абсолютный путь к файлу .spw. Нужен, когда документ ещё не открыт: файл "
                        + "открывается документированным IDocuments.Open в режиме только для чтения. Ровно "
                        + "одно из path и document_id.")),
                    ("document_id", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/document_id")),
                        "UUID уже открытого документа-спецификации (kompas_open_document по .spw). Ровно "
                        + "одно из path и document_id."))),
                WorkerCommands.GetSpecificationDocument,
                requiresOperationId: false),

            // SPEC-LINK: the model side of the connection — the .spw name and the link mode, both
            // documented on ISpecificationDescription/ISpecificationTuning. The read travels with
            // kompas_get_specification (field `link`), so the write and the read use one wording.
            // History: docs/decisions/bom.md#spec-link
            Mutation("kompas_link_specification", "Подключить спецификацию к сборке или чертежу",
                "Подключает СБОРКУ или ЧЕРТЁЖ к документу-спецификации .spw и перечитывает связь. "
                + "specification_path — абсолютный путь к существующему файлу .spw. link_type: only_objects "
                + "(по умолчанию) — при сохранении модели правки объектов спецификации передаются в .spw; "
                + "with_position_calculate — после передачи в спецификации пересчитываются номера позиций и "
                + "передаются обратно; none — связь подключена, передача выключена. Маршрут: "
                + "SpecificationDescriptions.Active (если описания нет — создаётся по умолчанию, это названо "
                + "в notes) → SpecificationDocumentName = путь → SpecificationTuning.LinkType = режим → "
                + "Update(). Успех — ПЕРЕЧИТАННЫЕ имя и режим, а не возврат сеттера: расхождение имени или "
                + "нечитаемый режим — VERIFICATION_FAILED. ИЗМЕРЕНО: ядро может НОРМАЛИЗОВАТЬ режим — "
                + "запрос only_objects перечитывается как with_position_calculate, когда у раздела стиля "
                + "включён пересчёт позиций (PutPosition = TRUE); связь при этом установлена, поэтому ответ "
                + "несёт link_type (прочитанный) рядом с link_type_requested, а разница названа в notes. "
                + "Повтор с тем же именем и режимом, которые документ УЖЕ держит, не пишется: ответ несёт "
                + "document_changed=false, revision_after не растёт. Запись отвечает document_changed=true и "
                + "фактической revision_after. Связь модели читается полем link у kompas_get_specification. "
                + "Синхронизация документов этим вызовом НЕ выполняется (IDocuments.DocumentSynchronize не "
                + "трогается): передача идёт сохранением модели.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("specification_path", Sch.Str(
                        "Абсолютный путь к файлу .spw, к которому подключается модель. Файл обязан "
                        + "существовать: связь с отсутствующим файлом ничего не передаёт.", maxLength: 512)),
                    ("link_type", Sch.Nullable(Sch.Enum(
                        "Что передаётся при сохранении: only_objects — правки объектов спецификации "
                        + "(по умолчанию); with_position_calculate — ещё и пересчёт номеров позиций с "
                        + "передачей обратно; none — связь есть, передача выключена.",
                        "none", "only_objects", "with_position_calculate")))) ,
                WorkerCommands.LinkSpecification,
                requiresDocument: true,
                requiresRevision: true),

            // SPEC-02: the first WRITE of the block — a MODEL row through API5 (ksSpcObjectCreate … End), a
            // .spw row through API7 (BaseObjects.Add + Update). The answer is decided by reading the row back
            // through both roads, not by the call's return.
            // MEASURED: a PART takes only the FIRST row of a description — both roads refuse the next one on v24
            // and v25 — while an assembly takes rows one after another. The description names that limit.
            // History: docs/decisions/bom.md#spec-add-row-saved-model
            Mutation("kompas_specification_add_row", "Создать строку спецификации (модель или .spw)",
                "Создаёт СТРОКУ спецификации — в модели (детали или сборки) либо в ДОКУМЕНТЕ-спецификации "
                + ".spw — и подтверждает её обратным чтением. Маршрут — у МОДЕЛИ документированный API5: "
                + "ksDocument3D.GetSpecification() → ksSpcObjectCreate(\"\", 0, раздел, 0, 0, 0) → "
                + "ksSetSpcObjectColumnText(тип, 1, 0) / ksSpcCount(1) / ksSpcPosition → ksSpcObjectEnd "
                + "(«Если объект новый, он подключается к соответствующему описанию спецификации текущего "
                + "документа»). У .spw — API7: SpecificationDescriptions.Active (описание у него уже есть) → "
                + "BaseObjects.Add(раздел, 0) наполняет только КОЛЛЕКЦИЮ, значения пишутся в колонки по ИХ "
                + "ТИПУ (ksSColumnMark/ksSColumnName/ksSColumnCount/ksSColumnPosition), а в документе строка "
                + "появляется только после ISpecificationObject.Update(). Поэтому успех — не возврат "
                + "вызова: строка перечитывается ОБЕИМИ дорогами (API7: Objects → UniqueNumber → Columns → "
                + "ColumnItems; API5: ksGetSpcObject → ksGetSpcObjectNumber → ksGetSpcObjectColumnText), и "
                + "значения сверяются с запрошенными. Расхождение — VERIFICATION_FAILED со снимком (и с "
                + "перечнем не прошедших проверок), а не успех. Ответ: row_ref {document_id, unique_number, "
                + "marking}, прочитанная строка с "
                + "columns и column_types, route, notes, verification и unverified_aspects: файл этим вызовом "
                + "НЕ пишется — сохранение "
                + "делает kompas_save_document, и переживание строки сохранением проверяет приёмка. "
                + "extra_columns — колонки СВЕРХ четырёх полей (Формат, Зона, Примечание, Масса, Материал, "
                + "Пользовательская, Код, Завод, Номер/Наименование/Код документа, Код ОКП): они пишутся "
                + "при создании, у .spw — до первого Update(), потому что записанное после него в файл не "
                + "попадает (измерено), и "
                + "проверяются тем же перечитыванием с типом значения своей колонки. Раздел берётся по номеру "
                + "в СТИЛЕ спецификации (обычно 20 «Детали»), а не по порядку "
                + "ГОСТ; если у документа нет описания спецификации, создаётся описание по умолчанию, и это "
                + "названо в notes (и в отказе, если после создания строку некуда деть). Отказы: "
                + "INVALID_ARGUMENT (пустые marking/name/quantity, section_number 0 — «Объект c номером "
                + "раздела 0.0. добавить нельзя», значение не того типа, что ждёт колонка, значение длиннее "
                + "измеренной ёмкости ячейки «Формат»/«Зона» у .spw, неизвестный ключ "
                + "или повтор колонки в extra_columns), "
                + "WRONG_DOCUMENT_KIND (ни модель, ни .spw: чертёж), CAPABILITY_UNAVAILABLE (раздела нет в "
                + "стиле — с перечнем доступных; у .spw BaseObjects.Add(раздел, 0) вернул null — тоже с "
                + "перечнем разделов стиля или с прямым «перечень не прочитан»; у модели ksSpcObjectCreate "
                + "вернул 0 или ksSpcObjectEnd не дал указатель; в стиле нет колонки нужного типа — "
                + "с перечнем доступных "
                + "колонок; у .spw Update() = false; .spw не активен так, что API5-дорога недоступна; .spw "
                + "открыт только для чтения), "
                + "VERIFICATION_FAILED (чтение назад не подтвердило строку). ПРЕДЕЛ (измерено на v24 и v25): у "
                + "ДЕТАЛИ в описании спецификации создаётся только ПЕРВАЯ строка — вторая не создаётся ни "
                + "API7 (BaseObjects.Add(раздел, 0) отвечает null при любом номере раздела и атрибута, после "
                + "Update(), RebuildDocument, повторного чтения описания и документированного AddWithParam), "
                + "ни API5 (ksSpcObjectCreate отвечает 0 и в том же разделе, и в другом, и на переоткрытой "
                + "детали с существующей строкой); документированного условия, снимающего это, справка не "
                + "называет, а у сборки обе дороги создают строки подряд. На вторую строку детали отказ "
                + "выдаётся ДО обращения к созданию, и модель не меняется. "
                + "ПРЕДЕЛ: строка живёт в документе до "
                + "сохранения; доп. колонки пишутся только при СОЗДАНИИ (правка их у существующей строки — "
                + "отдельный наряд); связь строки с компонентом этим инструментом НЕ создаётся — она "
                + "документирована (ISpecificationBaseObjects.AddWithParam + IPropertyKeeper) и делается "
                + "отдельным инструментом; перенос раздела, правка и удаление строк — другие наряды.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("section_number", Sch.Int(
                        "Номер раздела в стиле спецификации (обычно 20 — «Детали»). Номер принадлежит "
                        + "стилю, а не порядку разделов ГОСТ; 0 не принимается: «Объект c номером раздела "
                        + "0.0. добавить нельзя».", max: 100_000)),
                    ("marking", Sch.Str("Обозначение строки, например SPC.402.001.")),
                    ("name", Sch.Str("Наименование строки.")),
                    ("quantity", Sch.Str("Количество как текст: колонку «Количество» документ читает "
                        + "текстом, а элемент колонки приводит значение к своему типу.")),
                    ("position", Sch.Nullable(Sch.Int(
                        "Позиция строки. null — позицию ставит документ (нумерация раздела).", 0))),
                    ("extra_columns", SpecificationExtraColumnsSchema(
                        "Колонки сверх marking, name, quantity и position — записываются при СОЗДАНИИ строки, "
                        + "до первого Update(): измерено, что записанная после него основная колонка в файл не "
                        + "попадает. Колонка, которой нет у объекта в стиле документа, — "
                        + "CAPABILITY_UNAVAILABLE с перечнем доступных. У .spw ячейки «Формат» и «Зона» "
                        + "вмещают до 3 символов (измерено: три пишутся, четыре КОМПАС переносит в "
                        + "«Примечание»), и более длинное значение для них — INVALID_ARGUMENT до записи. "
                        + "Доп. колонки у СУЩЕСТВУЮЩЕЙ строки "
                        + "правит kompas_specification_edit_row — своим полем extra_columns."))),
                WorkerCommands.AddSpecificationRow,
                requiresDocument: true,
                requiresRevision: true),

            // SPEC-03: the EDIT of a model row. API5 is the only road whose write survives the file, and the
            // answer is decided by reading the row back through both roads after ksSpcObjectEnd.
            // History: docs/decisions/bom.md#spec-edit-row
            Mutation("kompas_specification_edit_row", "Изменить строку спецификации (модель или .spw)",
                "Правит УЖЕ СУЩЕСТВУЮЩУЮ строку спецификации — в модели (детали или сборки) либо в "
                + "ДОКУМЕНТЕ-спецификации .spw — и подтверждает "
                + "правку перечитыванием. Строка адресуется row_ref {document_id, unique_number, marking} — "
                + "той же ссылкой, что отдают kompas_specification_add_row и чтение: строки с таким "
                + "unique_number нет или её обозначение не равно row_ref.marking — STALE_REFERENCE, и "
                + "документ не трогается. Меняются только названные поля: marking, name, quantity (тексты) и "
                + "position (целое ≥ 0); поле, которого нет во входе, остаётся прежним, а изменение "
                + "НЕназванного поля — VERIFICATION_FAILED со снимком (ответ называет каждую не прошедшую "
                + "проверку, включая соседнюю колонку, которую вызов не называл). Маршрут — API5, единственный, который "
                + "сохраняется: ksGetSpcObject(unique_number) → сверка ksGetSpcObjectNumber → "
                + "ksSpcObjectEdit → ksSetSpcObjectColumnText по ТИПУ колонки / ksSpcCount / ksSpcPosition → "
                + "ksSpcObjectEnd. У модели дорога начинается с ksDocument3D.GetSpecification(), у .spw — со "
                + "SpcActiveDocument().GetSpecification(): API5 адресует только АКТИВНЫЙ документ-спецификацию, "
                + "а активировать документ программно v24 не позволяет, поэтому неактивный .spw — "
                + "CAPABILITY_UNAVAILABLE до правки с названным выходом (закрыть и открыть "
                + "kompas_open_document с access=edit). Правка через API7 (ColumnItems.Value, Text.Str) НЕ "
                + "используется: "
                + "измерено, что на существующей строке она отвечает Update() = false и в файл не попадает. "
                + "Успех — не возврат сеттера: после ksSpcObjectEnd строка перечитывается ОБЕИМИ дорогами "
                + "(API7 Objects → Columns → ColumnItems и API5 ksGetSpcObjectColumnText + "
                + "ksGetSpcSectionName) и сверяется с запросом. Ответ: новый row_ref (обозначение могло "
                + "смениться), прежние и прочитанные значения строки, route, verification, notes, "
                + "unverified_aspects; файл этим вызовом НЕ пишется — сохранение делает "
                + "kompas_save_document. Отказы: INVALID_ARGUMENT (пустой набор изменений, пустое значение "
                + "заданного текстового поля, значение не того типа, что ждёт колонка, значение длиннее "
                + "измеренной ёмкости ячейки «Формат»/«Зона» у .spw, row_ref.document_id не "
                + "равен document_id, отрицательная позиция), DOCUMENT_NOT_FOUND, WRONG_DOCUMENT_KIND (ни "
                + "модель, ни .spw: чертёж), STALE_REFERENCE (строки нет, её номер не подтверждён указателем, "
                + "обозначение не совпало — документ не тронут), REVISION_CONFLICT, CAPABILITY_UNAVAILABLE "
                + "(ksSpcObjectEdit вернул 0; в стиле нет колонки нужного типа; .spw не активен), "
                + "VERIFICATION_FAILED (чтение "
                + "назад не подтвердило правку). Отказ посреди правки называет, что уже изменилось, со "
                + "снимком. ИЗМЕРЕНО на .spw: записанная позиция читается обеими дорогами в СЕАНСЕ, а после "
                + "kompas_save_document документ показывает СВОЙ номер — номер строки в разделе от "
                + "ISpecificationTuning.InitialPosition, и настройка раздела PutPosition = TRUE разрешает "
                + "автоматическую простановку. Поэтому ответ правки позиции у .spw несёт это в warnings, а "
                + "правку позиции у .spw не считайте переживающей сохранение. extra_columns — колонки СВЕРХ "
                + "четырёх полей (Формат, Зона, Примечание, Масса, Пользовательская) — пишутся тем же "
                + "API5-маршрутом: ksSetSpcObjectColumnText по типу, номеру и блоку, масса — ksSpcMassa; "
                + "затем читаются назад обеими дорогами и сверяются с запрошенным, а НЕназванные колонки и "
                + "поля — с прежними значениями. ИЗМЕРЕНО тип за типом: правка переживает сохранение и "
                + "переоткрытие у .spw и у модели; тип, которого замер не подтвердил (material, code, factory, "
                + "document_number, document_name, document_code, code_okp и колонка типа «Запись»), — "
                + "CAPABILITY_UNAVAILABLE ДО мутации с перечнем пишущихся, а не запись с ложным успехом. "
                + "ПРЕДЕЛ: перенос раздела (SetSection не сохраняется), типы колонок, которых замер не "
                + "подтвердил, и составные значения (ksSpcChangeValue) не входят; связь строки с "
                + "компонентом этим инструментом не создаётся и не ищется, поэтому строку, которую КОМПАС "
                + "ведёт от компонента, инструмент правит как "
                + "обычную, а notes называет то, что документ сам говорит о её происхождении (State, "
                + "SyncronizeWithProperties).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("row_ref", SpecificationRowRefSchema()),
                    ("marking", Sch.Nullable(Sch.Str(
                        "Новое обозначение строки. Не задано — обозначение не меняется."))),
                    ("name", Sch.Nullable(Sch.Str(
                        "Новое наименование строки. Не задано — наименование не меняется."))),
                    ("quantity", Sch.Nullable(Sch.Str(
                        "Новое количество как текст: колонку «Количество» документ читает текстом, а элемент "
                        + "колонки приводит значение к своему типу. Не задано — количество не меняется."))),
                    ("position", Sch.Nullable(Sch.Int(
                        "Новая позиция строки. Не задана — позиция не меняется. У документа-спецификации .spw "
                        + "позицию ставит ДОКУМЕНТ (номер строки в разделе), и ответ правки называет это в "
                        + "warnings.", 0))),
                    ("extra_columns", SpecificationExtraColumnsSchema(
                        "Колонки сверх marking, name, quantity и position — правятся у СУЩЕСТВУЮЩЕЙ строки "
                        + "тем же API5-маршрутом, которым правится вся строка, и переживают сохранение "
                        + "(измерено тип за типом). Тип, которого замер не подтвердил, — "
                        + "CAPABILITY_UNAVAILABLE до мутации с перечнем пишущихся; колонки, которых нет у "
                        + "объекта в стиле документа, — CAPABILITY_UNAVAILABLE с перечнем доступных. "
                        + "У .spw ячейки «Формат» и «Зона» вмещают до 3 символов (измерено: три пишутся, четыре "
                        + "КОМПАС переносит в «Примечание»), и более длинное значение для них — "
                        + "INVALID_ARGUMENT до записи. "
                        + "При СОЗДАНИИ строки те же колонки пишет kompas_specification_add_row."))),
                WorkerCommands.EditSpecificationRow,
                requiresDocument: true,
                requiresRevision: true),

            // SPEC-04: the DELETE of a model row. The documented API7 Delete() is the road; the answer is the
            // absence read back through both roads, not the return of the call.
            // History: docs/decisions/bom.md#spec-delete-row
            Mutation("kompas_specification_delete_row", "Удалить строку спецификации (модель или .spw)",
                "Удаляет СУЩЕСТВУЮЩУЮ строку спецификации — в модели (детали или сборки) либо в "
                + "ДОКУМЕНТЕ-спецификации .spw — и подтверждает удаление "
                + "перечитыванием. Строка адресуется row_ref {document_id, unique_number, marking} — той же "
                + "ссылкой, что отдают kompas_specification_add_row и чтение: строки с таким unique_number "
                + "нет или её обозначение не равно row_ref.marking — STALE_REFERENCE, и документ не "
                + "трогается. Маршрут — документированный ISpecificationObject.Delete() "
                + "(ispecificationobject_delete.html: «удалить базовый или вспомогательный объект "
                + "спецификации из документа и из коллекции»); строка находится по номеру тем же общим кодом, "
                + "что у правки, и её указатель API5 сверяется через ksGetSpcObjectNumber до вызова. "
                + "API5-дорога у .spw начинается со SpcActiveDocument().GetSpecification() и существует только "
                + "у АКТИВНОГО документа; неактивный .spw — CAPABILITY_UNAVAILABLE до удаления с названным "
                + "выходом (закрыть и открыть kompas_open_document с access=edit), потому что отсутствие "
                + "строки обязано читаться обеими дорогами. "
                + "Успех — не возврат Delete(): после него список перечитывается ОБЕИМИ дорогами (API7 "
                + "Objects и API5 ksGetSpcObject по удалённому номеру), и ответ называет удалённую строку с её "
                + "значениями до удаления, число строк до и после, отсутствие строки, уменьшение ровно на "
                + "одну и сохранность прочих строк по номеру и значениям. Delete() = false, исключение, "
                + "неподтверждённое удаление, исчезнувшая не та строка или изменившиеся соседи — отказ с "
                + "снимком, а не «успех». Происхождение строки ответ называет тем, что документ сам о нём "
                + "говорит (State, SyncronizeWithProperties): строку, которую КОМПАС ведёт от компонента, "
                + "инструмент удаляет как обычную и предупреждает в notes, что КОМПАС может восстановить её "
                + "при перестроении или сохранении. Отказы: INVALID_ARGUMENT (нет row_ref, "
                + "row_ref.document_id не равен document_id, обозначение не задано, номер не положителен, "
                + "значение не того типа), DOCUMENT_NOT_FOUND, WRONG_DOCUMENT_KIND (ни модель, ни .spw: "
                + "чертёж), "
                + "STALE_REFERENCE, REVISION_CONFLICT, CAPABILITY_UNAVAILABLE (Delete() = false или "
                + "исключение; .spw не активен), GEOMETRY_FAILED (удаление не подтвердилось перечитыванием). "
                + "ПРЕДЕЛ: перенумерация позиций после удаления не делается, файл этим вызовом НЕ "
                + "пишется — сохранение делает kompas_save_document.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("row_ref", SpecificationRowRefSchema())),
                WorkerCommands.DeleteSpecificationRow,
                requiresDocument: true,
                requiresRevision: true),

            // ===== assembly domain (order C1, profile assemblies-minimal-v1) =====
            // The route was measured from the help (over the wire) and the shipped wrappers' metadata,
            // and the domain is accepted by a LIVE run: the ASM group passed on the shipped binaries.
            // Capability level is therefore mcp_verified.
            // History: docs/decisions/host.md#assemblies-domain
            ReadOnly("kompas_list_components", "Компоненты сборки",
                "Структура сборки: экземпляры компонентов с именами/марками, признаком «деталь/сборка», "
                + "кратностью, состоянием фиксации/загрузки, числом тел и граней и ссылкой на экземпляр. "
                + "Читается через IAssemblyDocument.TopPart → IPart7.PartsEx; тела и грани — "
                + "ksPart.BodyCollection → ksBody.FaceCollection. Адрес мутаций — индекс в плоском "
                + "ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по "
                + "полному пути файла и размещению (счётчик по IPart7.PartsEx сдвигается, когда "
                + "исключённый экземпляр в перечисление не попадает); запись без однозначного "
                + "сопоставления адреса не получает и называется в notes. ВЛОЖЕННЫЙ компонент "
                + "(recursive=true) адресуется путём IPart7.Parts от верхней сборки: такой ссылкой "
                + "работают kompas_set_component_placement и kompas_replace_component (маршрут API7); "
                + "число тел и граней у вложенного не читается (ksPart доступен только по плоскому "
                + "PartCollection), а матрица вложенного — в координатах его родителя, а не документа. "
                + "Живой прогон: группы ASM и ASM-11/ASM-12 проходят на бинарях поставки.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("recursive", Sch.Nullable(Sch.Bool("Обходить вложенные подсборки.", false)))),
                WorkerCommands.ListComponents,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_insert_component", "Вставить компонент",
                "Вставляет компонент из файла-источника в сборку документированным "
                + "IPart7.Parts → IParts7.AddFromFile. Ровно один экземпляр на вызов; повтор с тем же "
                + "operation_id второго не создаёт. Компонент вставляется С ГЕОМЕТРИЕЙ (1 тело, 6 граней). "
                + "`component_count` в ответе считает ВСЕ компоненты РЕКУРСИВНО, вместе с вложенными, а "
                + "проверка `component_count_increased` считает ПРЯМЫЕ компоненты верхней сборки: плоский "
                + "индекс `PartCollection(true)` адресует вставленный экземпляр. "
                + "Заданное размещение и признак фиксации применяются и ПЕРЕЧИТЫВАЮТСЯ; если "
                + "API5-представление вставленного экземпляра не получено, вызов отказывает с частичными "
                + "эффектами, а не молча пропускает параметры.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("source_path", Sch.Str("Абсолютный путь к файлу детали внутри разрешённого корня.")),
                    ("transform", Sch.Nullable(Sch.Ref("#/$defs/transform"))),
                    ("fixed", Sch.Nullable(Sch.Bool("Зафиксировать компонент после вставки.", true)))),
                WorkerCommands.InsertComponent,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_set_component_placement", "Задать размещение компонента",
                "Задаёт размещение компонента жёстким преобразованием (начало и две оси) и перечитывает "
                + "его. Порядок элементов матрицы 4×4 измерен различающим контролем (поворот на 90° "
                + "вокруг Z): тройки идут не подряд — [X,0][Y,0][Z,0][перенос,1]. ПРИНИМАЕТ И ВЛОЖЕННЫЙ "
                + "компонент (ссылка из kompas_list_components с recursive=true): он адресуется путём "
                + "IPart7.Parts от верхней сборки и пишется маршрутом API7 — IPart7.Placement → "
                + "IPlacement3D.InitByMatrix3D → IPart7.UpdatePlacement, — а не плоским индексом API5. "
                + "Для вложенного transform означает ЛОКАЛЬНУЮ систему координат в его родителе "
                + "(измерено: IPart7.Placement локален), у верхнего компонента — координаты документа. "
                + "Успех называется ПЕРЕЧИТЫВАНИЕМ матрицы: и API5 SetPlacement, и IPart7.UpdatePlacement "
                + "отвечают false на применённой записи. ЗАФИКСИРОВАННЫЙ компонент ОТВЕРГАЕТСЯ ДО ЗАПИСИ "
                + "кодом CAPABILITY_UNAVAILABLE с причиной: справка v24 говорит прямо «Если компонент "
                + "зафиксирован, то нельзя изменить его местоположение» (kspart_fixedcomponent.html; "
                + "состояние читается fixedComponent у API5-компонента и IPart7.Fixed у вложенного), а "
                + "kompas_insert_component по умолчанию ставит fixed=true — выход назван в отказе "
                + "(вставить с fixed=false либо снять фиксацию и повторить). Модель при таком отказе не "
                + "меняется, частичного эффекта нет.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("component_ref", Sch.Str("Ссылка на экземпляр из kompas_list_components.")),
                    ("transform", Sch.Ref("#/$defs/transform"))),
                WorkerCommands.SetComponentPlacement,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_replace_component", "Заменить компонент",
                "Заменяет файл-источник компонента с сохранением размещения документированным "
                + "ksPart.fileName + ksPart.Update; результат проверяется чтением обратно. Кратность "
                + "не должна меняться. Применимо к компонентам, вставленным в сборку. ПРИНИМАЕТ И "
                + "ВЛОЖЕННЫЙ компонент: там замена идёт документированным IPart7.FileName + "
                + "IModelObject.Update, а сохраняется ЛОКАЛЬНОЕ размещение в родителе. Сохранение "
                + "верхней сборки записывает файл подсборки — его имя возвращает поле "
                + "saved_subassembly_files у kompas_save_document.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("component_ref", Sch.Str("Ссылка на экземпляр из kompas_list_components.")),
                    ("source_path", Sch.Str("Абсолютный путь к новому файлу-источнику внутри разрешённого корня."))),
                WorkerCommands.ReplaceComponent,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_check_component_links", "Проверить ссылки компонентов",
                "Проверяет ссылки компонентов на файлы-источники: отсутствующий источник НАЗЫВАЕТСЯ, "
                + "а не выдаётся за исправный. ОСТАЁТСЯ НЕИЗМЕРЕННЫМ: чем именно выглядит битая ссылка "
                + "в этой версии (LoadState, отказ Load или пустой FileName) — вердикт опирается на "
                + "наличие файла по пути.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.CheckComponentLinks,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_delete_component", "Удалить компонент сборки",
                "Удаляет компонент ВЕРХНЕГО уровня из сборки документированным "
                + "ksDocument3D.DeleteObject (страница «Удалить объект: деталь, операцию, сопряжение»). "
                + "Удаляется ВХОЖДЕНИЕ в сборку, а НЕ файл детали: файл-источник не трогается. "
                + "Зависимые сопряжения перечисляются ДО удаления двумя маршрутами (перебор "
                + "MateConstraintCollection по IModelObject.Part и ответ ядра ObjectConstraints): при "
                + "наличии зависимых и confirm_dependents=false вызов ОТКАЗЫВАЕТ с перечнем и состав "
                + "сборки не меняется. Ядро удаляет зависимые сопряжения ВМЕСТЕ с компонентом — "
                + "измеренная судьба названа в dependent_mates_disposition. Удалён ИМЕННО адресованный "
                + "компонент (по источнику и размещению, а не по порядковому номеру): после удаления "
                + "порядковые номера остальных сдвигаются, ревизия поднимается, и ВСЕ ссылки на "
                + "компоненты прежней ревизии устаревают — перечитайте структуру kompas_list_components. "
                + "Вложенный компонент отвергается CAPABILITY_UNAVAILABLE.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("component_ref", Sch.Str("Ссылка на экземпляр из kompas_list_components.")),
                    ("confirm_dependents", Sch.Nullable(Sch.Bool(
                        "Согласие удалить компонент вместе с зависимыми сопряжениями. По умолчанию "
                        + "false: при зависимых сопряжениях вызов отказывает с их перечнем.", false)))),
                WorkerCommands.DeleteComponent,
                requiresDocument: true,
                requiresRevision: true),

            // ===== exploded view (block G9, profile dismantle-minimal-v1) =====
            // The route is the documented QI(IAssemblyDocument → IDismantleParameters); a step's direction
            // is an OBJECT, so the field takes an auxiliary-axis reference and nothing else.
            Mutation("kompas_set_dismantle", "Включить разнесённый вид и записать шаги разнесения",
                "Включает и выключает разнесённый вид сборки (IAssemblyDocument.DismantleMode) и "
                + "записывает шаги разнесения документированным "
                + "QI(IAssemblyDocument → IDismantleParameters) → AddDismantleStep/Parts/Distance/"
                + "DirectionObject → Update. Шаг входит в модель ТОЛЬКО на Update() (измерено: число "
                + "шагов 0 до и 1 после). НАПРАВЛЕНИЕ ЗАДАЁТСЯ ОБЪЕКТОМ, А НЕ ЧИСЛАМИ: справка даёт "
                + "DirectionObject типа IModelObject и не даёт векторного входа, поэтому direction_ref - "
                + "ссылка на ВСПОМОГАТЕЛЬНУЮ ОСЬ этой сборки (kompas_create_aux_geometry, kind=axis, "
                + "mode=by_2_points); плоскость, ребро, грань и сам компонент смещения не дают (измерено). "
                + "ПРАВКИ ШАГА НЕТ: документированный интерфейс умеет добавлять, удалять по номеру "
                + "(delete_steps) и очищать (clear), но не править шаг, поэтому непустой steps "
                + "переписывает набор целиком (очистка, затем запись заново), и "
                + "ответ это называет. АДРЕСАЦИЯ: component_refs - ссылки kompas_list_components на "
                + "компоненты ВЕРХНЕГО уровня; вложенный компонент отвергается CAPABILITY_UNAVAILABLE. "
                + "distance_mm ноль означает «не двигать», отрицательное значение двигает в обратную "
                + "сторону (измерено). РАЗНЕСЕНИЕ ЧИТАЕТСЯ ГЕОМЕТРИЕЙ: при включённом режиме "
                + "kompas_list_components показывает смещение компонентов шага на distance_mm вдоль оси, "
                + "а выключение режима возвращает собранное размещение.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mode", Sch.Nullable(Sch.Bool(
                        "Разнесённый вид включён (true) или выключен (false). Не задан - режим не "
                        + "меняется. Измерено: запись шага при выключенном режиме оставляет документ с "
                        + "включённым режимом, поэтому порядок «сначала mode» соблюдается явно."))),
                    ("clear", Sch.Nullable(Sch.Bool(
                        "Удалить все шаги через ClearDismantleParameters() и ничего не писать. "
                        + "Взаимоисключающе с непустым steps.", false))),
                    ("delete_steps", Sch.Nullable(Sch.Arr(
                        Sch.Int("Номер шага в том виде, в каком его вернул kompas_list_dismantle_steps."),
                        "Удалить отдельные шаги через DeleteDismantleStep до остальной записи. Номера "
                        + "удаляются от большего к меньшему, потому что после удаления следующие "
                        + "сдвигаются.", 1, 64))),
                    ("steps", Sch.Nullable(Sch.Arr(
                        Sch.ObjAll(
                            "Шаг разнесения",
                            new (string, JsonObject)[]
                            {
                                ("component_refs", Sch.Arr(
                                    Sch.Str("Ссылка на экземпляр из kompas_list_components."),
                                    "Компоненты ВЕРХНЕГО уровня, которые двигает этот шаг. Один шаг "
                                    + "двигает все перечисленные компоненты на одно и то же расстояние "
                                    + "вдоль одной оси.",
                                    1, 64)),
                                ("distance_mm", Sch.Num(
                                    "Расстояние вдоль оси направления, мм. Ноль - не двигать; "
                                    + "отрицательное значение - в обратную сторону (измерено).", -1e6, 1e6)),
                                ("direction_ref", Sch.Str(
                                    "Ссылка на вспомогательную ОСЬ этой сборки: единственный вид "
                                    + "направляющего объекта, который продукт принял в измерении. Ось "
                                    + "создаётся kompas_create_aux_geometry (kind=axis, mode=by_2_points).")),
                            },
                            "Один шаг: какие компоненты, насколько и вдоль какой оси."),
                        "Шаги разнесения. Не задано - существующие шаги остаются; пустой список - шаги "
                        + "очищаются; непустой - набор ПЕРЕПИСЫВАЕТСЯ (правки шага в справке нет).",
                        0, 64)))),
                WorkerCommands.SetDismantle,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_list_dismantle_steps", "Шаги разнесения сборки",
                "Читает режим разнесённого вида и шаги разнесения документированным маршрутом "
                + "DismantleStepsCount / DismantleStep[i] / Parts / Distance. Компоненты шага "
                + "возвращаются ссылками того же вида, что kompas_list_components (сопоставление по "
                + "объекту, а не по номеру), поэтому по ним читаются размещение и геометрия. "
                + "НАПРАВЛЕНИЕ НЕ ВОЗВРАЩАЕТСЯ: DirectionObject читается null, а Vector приходит без "
                + "параметров (ksVector3DUnknown) - направление шага в этой версии write-only, и это "
                + "названо, а не заменено догадкой. Шаг, компонент которого не сопоставлен со "
                + "структурой сборки, называется в notes, а не выдаётся за прочитанный.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.ListDismantleSteps,
                requiresDocument: true,
                requiresOperationId: false),

            // ===== dynamic cross-sections (block G11, profile sections-minimal-v1) =====
            // Route measured from the help over the wire and from the installed type library: the manager
            // is an ADDITIONAL interface of IKompasDocument3D, the step's plane is handed out by the
            // parameters and configured through IPlane3DByOffset.
            // History: docs/decisions/sections.md#catalog
            Mutation("kompas_create_section", "Создать динамическое сечение модели",
                "Создаёт динамическое сечение детали или сборки документированным "
                + "QI(IKompasDocument3D → IDynamicCrossSectionsManager) → AddDynamicCrossSection → "
                + "AddStep(ksDCSTByOffsetPlane) → Parameters → QI(ByOffsetPlane) → OffsetPlane → "
                + "QI(IPlane3DByOffset) → BasePlane/Offset, затем section.Update(). Плоскость шага "
                + "ЗАДАЁТСЯ ОБЪЕКТОМ: справка отдаёт OffsetPlane только для чтения, поэтому плоскость "
                + "настраивается через её собственный интерфейс, а адрес опоры - тот же, что у эскиза: "
                + "base (xy/xz/yz) со смещением offset_mm ЛИБО reference на существующую плоскость. "
                + "ВИДЫ ШАГА: этим выпуском поддержан только шаг смещённой плоскостью; повёрнутая "
                + "плоскость, произвольная плоскость, зона и граничные точки не входят. СЕЧЕНИЕ НА "
                + "ДОКУМЕНТ: у детали второй AddDynamicCrossSection возвращает пусто, в том числе после "
                + "удаления первого, и повтор отвергается CAPABILITY_UNAVAILABLE; у сборки тот же вызов "
                + "отдаёт второе сечение (измерено), поэтому число сечений читайте ответом. СЕЧЕНИЕ - "
                + "ОТОБРАЖЕНИЕ: при включённом режиме снимок kompas_export_image отличается от снимка "
                + "без режима (измерено), а выключение режима возвращает исходный снимок. save → reopen "
                + "сохраняет сечение и режим. СТОРОНА ОТСЕЧЕНИЯ: reverse_direction=true режет в другую "
                + "сторону той же плоскостью (ReverseDirection()), и ответ называет, что сделал ЭТОТ "
                + "вызов - steps_written[].reverse_direction_requested и "
                + "steps_written[].reverse_direction_applied. Прочитать сторону из модели нельзя: справка "
                + "публикует только направление СМЕЩЕНИЯ плоскости (offset_direction в kompas_list_sections), "
                + "и обе стороны читаются одинаково, поэтому сторону различайте растром или геометрией.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mode", Sch.Nullable(Sch.Bool(
                        "Режим отображения сечения включён (true) или выключен (false). Не задан - режим "
                        + "не меняется."))),
                    ("fill_cut_planes", Sch.Nullable(Sch.Bool(
                        "Закрашивать плоскость разреза. Не задан - значение остаётся тем, что даёт "
                        + "модель."))),
                    ("steps", Sch.Nullable(Sch.Arr(
                        Sch.Obj(
                            "Шаг сечения",
                            new[] { "plane" },
                            Sch.Props(
                                ("plane", PlaneSchema(
                                    "Плоскость шага: ИМЕННО ОДНО из двух — base (xy/xz/yz, при "
                                    + "необходимости со смещением offset_mm) ЛИБО reference на "
                                    + "существующую плоскость. Оба поля сразу или ни одного — "
                                    + "INVALID_ARGUMENT до обращения к ядру.")),
                                ("reverse_direction", Sch.Nullable(Sch.Bool(
                                    "Резать в обратную сторону той же плоскостью "
                                    + "(ReverseDirection(), измерено: возвращает true). Не задано - "
                                    + "направление остаётся тем, что даёт модель.", false)))),
                            "Один шаг: плоскость и направление разреза."),
                        "Шаги сечения. Не задано или пусто - сечение создаётся без шагов.", 0, 64)))),
                WorkerCommands.CreateSection,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_set_section_mode", "Включить или выключить режим сечения модели",
                "Включает и выключает отображение динамического сечения документированным "
                + "IDynamicCrossSectionsManager.DynamicCrossSectionModeOn и подтверждает запись чтением "
                + "обратно: несовпадение - CAPABILITY_UNAVAILABLE, а не «записано». Сам снимок снимает "
                + "kompas_export_image: при включённом режиме он показывает сечение (измерено).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mode", Sch.Bool("Режим сечения включён (true) или выключен (false)."))),
                WorkerCommands.SetSectionMode,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_list_sections", "Сечения модели",
                "Читает режим и динамические сечения документированным маршрутом "
                + "DynamicCrossSectionsCount / DynamicCrossSection[i] / StepsCount / Step[j] / Parameters / "
                + "OffsetPlane. Для каждого шага возвращаются вид шага, способ построения плоскости, имя "
                + "базовой плоскости, смещение в мм и НАПРАВЛЕНИЕ СМЕЩЕНИЯ плоскости offset_direction. "
                + "offset_direction - это НЕ сторона отсечения: справка (iplane3dbyoffset_direction.html) "
                + "называет его «Направление смещения от базовой плоскости», сервер пишет туда true, и "
                + "сечения, режущие в разные стороны, читаются одинаково. Сторону отсечения справка v24 не "
                + "публикует ни у шага, ни у плоскости, поэтому ответ её не знает: различайте сторону "
                + "растром (kompas_export_image) или геометрией. Читается то, что записано: значения "
                + "берутся из модели, а не из запроса. Виды шага, кроме смещённой плоскости, этим "
                + "выпуском не создаются и в перечне не встречаются.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.ListSections,
                requiresDocument: true,
                requiresOperationId: false),

            // ===== interference and gaps (block G1, profile assembly-interference-minimal-v1) =====
            // Routes measured from the help over the wire and from the installed type library; both
            // commands only READ, so neither declares operation_id.
            // History: docs/decisions/assembly.md#interference-contracts
            ReadOnly("kompas_check_interference", "Пересечения компонентов сборки",
                "Проверяет тела компонентов сборки по парам документированным "
                + "ksBody.CheckIntersectionWithBody и называет тип каждого пересечения по "
                + "Intersection_Type (itBody — пересечение образует тело). Адресуются только "
                + "компоненты ВЕРХНЕГО уровня: ссылки берутся из kompas_list_components, вложенный "
                + "компонент отвергается. check_tangent = true означает «считать касания "
                + "пересечениями» и меняет смысл ответа, поэтому он возвращается эхом. "
                + "include_faces добавляет номера пересекаемых и совпадающих граней в нумерации "
                + "FaceCollection того же тела. Отсутствие пересечения (NULL ядра) отличается от "
                + "непрочитанного исхода: у такой пары intersecting = null, а причина названа в basis. "
                + "УРОВЕНЬ: проверяются тела КОМПОНЕНТА ВЕРХНЕГО УРОВНЯ (ksPart.BodyCollection), а не "
                + "дочерние тела внутри него. Компонент, который сам является сборкой, собственного тела "
                + "не имеет: у пары с ним intersecting = null и basis = component_has_no_body, и это НЕ "
                + "«пересечения нет», а непроверенный вопрос; вложенный компонент эти инструменты не "
                + "принимают вовсе (CAPABILITY_UNAVAILABLE), поэтому обхода дочерних тел нет. Чтобы "
                + "проверить такую пару, адресуйте сборку в документе, где она компонент верхнего "
                + "уровня, либо проверьте её тела в её собственном документе. Серия положений компонента "
                + "делается связкой с kompas_set_component_placement: перемещение шагами и повторный "
                + "вызов этого инструмента на каждом шаге. ОТЛОЖЕННЫЙ ОТВЕТ: если проверка не уложилась "
                + "в timeout_ms, Хост не бросает посчитанное — ответ удерживается и забирается "
                + "kompas_operation_status с request_id из details отказа.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("component_refs", Sch.Nullable(Sch.Arr(
                        Sch.Str("Ссылка на компонент из kompas_list_components."),
                        "Пары составляются по этому списку. Не задан — проверяются все адресуемые "
                        + "компоненты верхнего уровня. Нужно не менее двух РАЗНЫХ компонентов.",
                        2, 64, true))),
                    ("check_tangent", Sch.Nullable(Sch.Bool(
                        "Считать касания пересечениями. По умолчанию false.", false))),
                    ("include_faces", Sch.Nullable(Sch.Bool(
                        "Дочитывать номера пересекаемых и совпадающих граней каждого тела.", false)))),
                WorkerCommands.CheckInterference,
                requiresDocument: true,
                requiresOperationId: false,
                retainsLateAnswer: true),

            ReadOnly("kompas_measure_gap", "Минимальное расстояние между компонентами",
                "Измеряет минимальное расстояние (и угол, где он определён) между двумя компонентами "
                + "сборки или их гранями документированным IMeasurement3D: справка прямо называет "
                + "комбинации «тело и компонент», «компонент и компонент». Объект — компонент "
                + "верхнего уровня из kompas_list_components либо его грань по номеру в FaceCollection "
                + "(та же нумерация, что у kompas_create_mate). Результат называется именем из "
                + "ksMeasureResultEnum; неопределённое расстояние приходит как null с причиной, а не "
                + "нулём. Единица длины справкой не названа: она измерена живым прогоном как "
                + "миллиметры и названа в units_basis. Требуется КОМПАС v23 и новее — с этой версии "
                + "справка объявляет IPart7.Measurement3D; ниже порога инструмент отказывает "
                + "CAPABILITY_UNAVAILABLE, а не вызывает слот, которого на той версии нет. СБОЙ COM НА "
                + "Calculate: CAPABILITY_UNAVAILABLE с details.failure_snapshot (код COM, оба "
                + "component_ref, число тел и граней, маршрут, номер вызова в сессии, ревизия); повтор "
                + "того же вызова тем же operation_id допустим ОДИН раз. Измеритель IMeasurement3D "
                + "освобождается после каждого замера. УРОВЕНЬ: "
                + "измеряется КОМПОНЕНТ ВЕРХНЕГО УРОВНЯ по его собственному телу "
                + "(ksPart.BodyCollection) или грань этого тела. Компонент, который сам является "
                + "сборкой, собственного тела не имеет: вызов отказывает NO_BODY, а не возвращает "
                + "нулевой зазор — расстояние до вложенных тел не считается. Вложенный компонент эти "
                + "инструменты не принимают (CAPABILITY_UNAVAILABLE), поэтому обхода дочерних тел нет: "
                + "адресуйте сборку в документе, где она компонент верхнего уровня, либо измеряйте её "
                + "тела в её собственном документе. ОТЛОЖЕННЫЙ ОТВЕТ: если Calculate не уложился в "
                + "timeout_ms, Хост не бросает посчитанное — ответ удерживается и забирается "
                + "kompas_operation_status с request_id из details отказа.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("object1", Sch.Obj(
                        "Первый измеряемый объект",
                        new[] { "component_ref" },
                        Sch.Props(
                            ("component_ref", Sch.Str("Ссылка на компонент из kompas_list_components.")),
                            ("face_index", Sch.Nullable(Sch.Int(
                                "Номер грани в FaceCollection компонента. Не задан — измеряется "
                                + "компонент целиком.")))))),
                    ("object2", Sch.Obj(
                        "Второй измеряемый объект",
                        new[] { "component_ref" },
                        Sch.Props(
                            ("component_ref", Sch.Str("Ссылка на компонент из kompas_list_components.")),
                            ("face_index", Sch.Nullable(Sch.Int(
                                "Номер грани в FaceCollection компонента. Не задан — измеряется "
                                + "компонент целиком."))))))),
                WorkerCommands.MeasureGap,
                requiresDocument: true,
                requiresOperationId: false,
                retainsLateAnswer: true),

            // ===== mate domain (block C2, profile mates-minimal-v1) =====
            // Route = customer's decision: documented API7 path IPart7.MateConstraints →
            // IMateConstraints3D.Add → BaseObject1/2 → Update(). ksDocument3D.AddMateConstraint is NOT
            // used (returned False for every documented combination). Capability level mcp_verified:
            // block C2 accepted by a live run on shipped binaries (MATE 55/55).
            // History: docs/decisions/host.md#mates-domain
            ReadOnly("kompas_list_mates", "Сопряжения сборки",
                "Перечень сопряжений: тип, выравнивание, фиксация, параметр, оба базовых объекта, "
                + "подтверждение Valid и — для передачи — MotionType/Scale/Direction, для симметрии — "
                + "плоскость симметрии, для зависимого положения — BySample и оба образца. Фиксация "
                + "печатается по сырому числу поля fixed (mateconstraintfixed.html: 0 нет, 1 деталь 1, "
                + "2 деталь 2); ksMateFixedTypeEnum называет 0 «Неопределено» — расхождение названо.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.ListMates,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_create_mate", "Создать сопряжение",
                "Создаёт сопряжение граней двух компонентов (Add → BaseObject1/2 → Update); "
                + "подтверждение — Valid, а не Update()=true. Виды symmetric («симметрия») и dependent "
                + "(«зависимое положение») задаются своими полями: плоскость симметрии и два образца; "
                + "у dependent базовые объекты — сами компоненты, грани ему не передаются.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("constraint_type", Sch.Enum(
                        "Тип по MateConstraintType; transmission — передача (создаётся и читается, ход "
                        + "ведомого не проверяется), symmetric — симметрия (нужна плоскость), dependent — "
                        + "зависимое положение (нужны два образца), cam_gear вне контракта.",
                        "coincidence", "parallel", "perpendicular", "tangency",
                        "concentric", "distance", "angle", "transmission", "symmetric", "dependent")),
                    ("first_component_ref", Sch.Str("Ссылка на первый компонент из kompas_list_components.")),
                    ("first_face_index", Sch.Nullable(Sch.Int(
                        "Номер грани первого компонента в его FaceCollection; обязателен для всех видов, "
                        + "кроме dependent, где базовый объект — сам компонент."))),
                    ("second_component_ref", Sch.Str("Ссылка на второй компонент.")),
                    ("second_face_index", Sch.Nullable(Sch.Int(
                        "Номер грани второго компонента; то же правило, что у first_face_index."))),
                    // INVARIANT: the mirror plane is a `plane:` reference (kompas_create_aux_geometry /
                    // kompas_list_aux_geometry) and is required for symmetric: the mate cannot be solved
                    // without it, and substituting an axis or a face would be an address substitution.
                    // DOC: imate3dsymmetry_plane.html. History: docs/decisions/assembly-ext.md#mate-types
                    ("symmetry_plane_ref", Sch.Nullable(Sch.Str(
                        "symmetric: ссылка на плоскость симметрии (plane: из kompas_create_aux_geometry). "
                        + "Обязательна для этого вида."))),
                    // DOC: imate3ddependentposition_props.html. by_sample=false is documented and NOT
                    // measured: it is refused CAPABILITY_UNAVAILABLE rather than offered untested.
                    ("by_sample", Sch.Nullable(Sch.Bool(
                        "dependent: BySample («по образцу»), по умолчанию true. false документирован, но "
                        + "не измерен — отвергается CAPABILITY_UNAVAILABLE."))),
                    ("sample_object1_ref", Sch.Nullable(Sch.Str(
                        "dependent: образец зависимого компонента (component:); обязателен при "
                        + "by_sample=true."))),
                    ("sample_object2_ref", Sch.Nullable(Sch.Str(
                        "dependent: образец базового компонента (component:); обязателен при "
                        + "by_sample=true."))),
                    // INVARIANT: an explicit value is confirmed by the MEASURED orientation of the two
                    // faces, not by the number the kernel keeps; `closest` names no orientation and is
                    // never checked. MEASURED on two placements: opposite lands on -1, cooriented on +1.
                    // History: docs/decisions/mates.md#alignment-geometry-criterion
                    ("alignment", Sch.Nullable(Sch.Enum(
                        "Вариант выравнивания: opposite/cooriented подтверждаются измеренной "
                        + "ориентацией граней, closest не проверяется.",
                        "opposite", "cooriented", "closest"))),
                    // INVARIANT: the parameter is bound to the type and checked by the Host. Per
                    // mateconstrainttype.html only mc_Distance (5, «постоянное расстояние») and
                    // mc_Angle (6, «постоянный угол») are parametric; for the rest an accepted number
                    // would be recorded and ignored. The help does NOT name the UNITS — the server
                    // confirms by reading back. History: docs/decisions/host.md#mate-param
                    ("param_value", Sch.Nullable(Sch.Num(
                        "Параметр: обязателен для distance/angle, запрещён для остальных типов; "
                        + "единицы задаёт КОМПАС."))),
                    ("motion1", Sch.Nullable(Sch.Enum("MotionType1 (transmission).",
                        "rotation", "linear"))),
                    ("motion2", Sch.Nullable(Sch.Enum("MotionType2 (transmission).",
                        "rotation", "linear"))),
                    ("scale1", Sch.Nullable(Sch.Num("Scale1 > 0 (transmission)."))),
                    ("scale2", Sch.Nullable(Sch.Num("Scale2 > 0 (transmission)."))),
                    ("direction1", Sch.Nullable(Sch.Bool("Direction1 (transmission)."))),
                    ("direction2", Sch.Nullable(Sch.Bool("Direction2 (transmission).")))),
                WorkerCommands.CreateMate,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_set_mate_parameter", "Задать параметр сопряжения",
                "Задаёт параметр сопряжения (расстояние или угол) либо, у механической передачи, "
                + "коэффициент и направления, и сверяет перечитанное из модели с запрошенным. Поля "
                + "выбираются видом сопряжения, прочитанным из модели: param_value — только у "
                + "расстояния и угла, scale1/scale2 (парой целиком) и direction1/direction2 — только "
                + "у передачи. Update() для передачи в справке не документирован: маршрут подтверждён "
                + "измерением.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mate_ref", Sch.Str("Ссылка на сопряжение из kompas_list_mates.")),
                    ("param_value", Sch.Nullable(Sch.Num("Расстояние или угол; только у сопряжений с параметром."))),
                    ("scale1", Sch.Nullable(Sch.Num("Передача: Scale1 > 0, вместе с scale2."))),
                    ("scale2", Sch.Nullable(Sch.Num("Передача: Scale2 > 0, вместе с scale1."))),
                    ("direction1", Sch.Nullable(Sch.Bool("Передача: Direction1."))),
                    ("direction2", Sch.Nullable(Sch.Bool("Передача: Direction2.")))),
                WorkerCommands.SetMateParameter,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_set_mate_fixed", "Задать фиксацию сопряжением",
                "Задаёт признак фиксации компонентов сопряжением (ksMateFixedTypeEnum: none/first/second) "
                + "и перечитывает его. Нумерация документирована: ksmatefixedtypeenum.html "
                + "(ksMFixedUnknown=0, ksMFixedPart1=1, ksMFixedPart2=2) и mateconstraintfixed.html "
                + "«0 нет фиксации, 1 фиксировать деталь 1, 2 фиксировать деталь 2»; публичное имя "
                + "none следует второму источнику. Несовпадение перечитанного значения — отказ, а не "
                + "успех с предупреждением.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mate_ref", Sch.Str("Ссылка на сопряжение из kompas_list_mates.")),
                    ("fixed", Sch.Enum("Признак фиксации.", "none", "first", "second"))),
                WorkerCommands.SetMateFixed,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_delete_mate", "Удалить сопряжение",
                "Удаляет сопряжение документированным вызовом по виду сопряжения: обычное — "
                + "RemoveMateConstraint(constraintType, obj1, obj2), оба объекта берутся у самого сопряжения "
                + "через GetBaseObj(1|2); механическая передача — DeleteObject(объект сопряжения), потому что "
                + "RemoveMateConstraint на передаче отвечает FALSE и оставляет её в модели. Успех — счётчик "
                + "сопряжений уменьшился на единицу.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mate_ref", Sch.Str("Ссылка на сопряжение из kompas_list_mates."))),
                WorkerCommands.DeleteMate,
                requiresDocument: true,
                requiresRevision: true),

            // ===== sheet-metal body (block SMB, profile sheet-metal-minimal-v1) =====
            // Route = the documented API7 path: IPart7 as ISheetMetalContainer -> SheetMetalBodies.Add() ->
            // Sketch/Thickness/Radius/Direction/UnfoldType -> IModelObject.Update(). There is no API5 route
            // to a sheet-metal body. Success is the READ-BACK values plus a counter that grew by one.
            // History: docs/decisions/sheet-metal.md#body-tools
            Mutation("kompas_create_sheet_metal_body", "Создать листовое тело",
                "Создаёт листовое тело из существующего эскиза детали. Успех — НЕ ответ Update(): "
                + "перечитываются счётчик SheetMetalBodies (обязан вырасти на 1), Thickness, Radius, "
                + "UnfoldType, поле способа развёртки и габарит по нормали эскиза (у плоского тела он равен "
                + "толщине). Расхождение — отказ VERIFICATION_FAILED с запрошенным и прочитанным. ЯДРО САМО "
                + "НЕ ОТКАЗЫВАЕТ на нулевой и отрицательной толщине и на нулевом радиусе: принимает значение, "
                + "отвечает Update()=true и оставляет тело с толщиной 0, поэтому проверку делает сервер — до "
                + "обращения к КОМПАС. Способ развёртки называется coefficient/bend_value/bend_reduction и "
                + "требует РОВНО ОДНО своё поле; bend_table в объём не входит: ядро не принимает тип без "
                + "таблицы сгибов, а формат файла таблицы справка не описывает. ПУСТОЙ ЭСКИЗ ОТВЕРГАЕТСЯ до "
                + "обращения к КОМПАС: ядро отвечает на него счётчиком +1 и свойствами, но тело не попадает в "
                + "сохранённый файл (измерено). Созданный листовой элемент MCP не удаляет; удалить его можно в "
                + "интерфейсе КОМПАС, поэтому отказ после Add() честно несёт partialEffects=true и body_ref "
                + "оставшейся записи, а не «откат выполнен». Границ значения коэффициента, величины и "
                + "уменьшения сгиба справка не называет — проверяется только конечность числа.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("thickness_mm", Sch.PositiveMm("Толщина листового тела")),
                    ("bend_radius_mm", Sch.PositiveMm("Радиус сгиба")),
                    ("direction", Sch.Enum(
                        "Направление выдавливания по ksDirectionTypeEnum, значения которого называет страница "
                        + "перечисления, а страница тела ссылается на него. Измерено на теле только normal.",
                        "normal", "reverse", "both", "middle_plane")),
                    ("unfold_type", Sch.Enum(
                        "Способ определения длины развёртки по ksUnfoldTypeEnum. bend_table не принимается: "
                        + "тип без таблицы сгибов ядро не устанавливает (измерено), формат файла таблицы "
                        + "справка не описывает.",
                        "coefficient", "bend_value", "bend_reduction")),
                    ("bend_coefficient", Sch.Nullable(Sch.Num(
                        "Коэффициент нейтрального слоя — только при unfold_type=coefficient."))),
                    ("bend_value", Sch.Nullable(Sch.Num(
                        "Величина сгиба — только при unfold_type=bend_value."))),
                    ("bend_reduction", Sch.Nullable(Sch.Num(
                        "Уменьшение сгиба — только при unfold_type=bend_reduction."))),
                    ("operation_id", Sch.Ref("#/$defs/operation_id"))),
                WorkerCommands.CreateSheetMetalBody,
                requiresDocument: false,
                requiresRevision: true),

            ReadOnly("kompas_get_sheet_metal", "Листовое тело: чтение",
                "Читает листовое состояние и НИЧЕГО не пишет: по body_ref — одно тело, без него — все тела "
                + "документа плюс счётчики коллекций контейнера, которые называет страница "
                + "isheetmetalcontainer.html. У тела читаются толщина, радиус сгиба, способ развёртки и поле "
                + "этого способа, флаг Straighten (это ФЛАГ состояния, геометрию он не перестраивает) и "
                + "габарит по нормали. Свойства IsCreated у листового тела в версии 24 НЕТ — о теле судят по "
                + "счётчику, свойствам и габариту. Счётчик, который ядро не отдало, назван в unread: пустое "
                + "значение означает «не прочитано», а не ноль. Вырезы читаются элементами коллекции "
                + "ISheetMetalCuts в поле cuts: индекс — место в коллекции, счёт с НУЛЯ (измерено, база "
                + "в справке не названа). Созданный листовой элемент MCP не удаляет; "
                + "удалить его можно в интерфейсе КОМПАС.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("body_ref", Sch.Nullable(Sch.Ref("#/$defs/reference")))),
                WorkerCommands.GetSheetMetal,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_edit_sheet_metal_body", "Изменить листовое тело",
                "Меняет толщину, радиус сгиба, способ развёртки и его поле у существующего тела. Успех — "
                + "сравнение ПЕРЕЧИТАННЫХ значений с запрошенными, а не ответ Update(); расхождение — отказ "
                + "VERIFICATION_FAILED с запрошенным и прочитанным. Способ развёртки читается из МОДЕЛИ, "
                + "поэтому поле чужого способа отвергается INVALID_ARGUMENT с именем поля до записи: число, "
                + "которое ядро сохранит и не применит, читалось бы как успех. Повтор с теми же значениями "
                + "идемпотентен и виден в ответе (idempotent_repeat). Нулевая и отрицательная толщина и "
                + "нулевой радиус отвергаются сервером до обращения к КОМПАС — ядро их принимает. Правка "
                + "тела со сгибами работает (измерено), но сгибы этой правкой не пересчитываются и здесь не "
                + "проверяются. Созданный листовой элемент MCP не удаляет; удалить его можно в интерфейсе "
                + "КОМПАС.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("body_ref", Sch.Ref("#/$defs/reference")),
                    ("thickness_mm", Sch.Nullable(Sch.PositiveMm("Новая толщина"))),
                    ("bend_radius_mm", Sch.Nullable(Sch.PositiveMm("Новый радиус сгиба"))),
                    ("unfold_type", Sch.Nullable(Sch.Enum(
                        "Новый способ определения длины развёртки.",
                        "coefficient", "bend_value", "bend_reduction"))),
                    ("bend_coefficient", Sch.Nullable(Sch.Num(
                        "Коэффициент нейтрального слоя — только при способе coefficient."))),
                    ("bend_value", Sch.Nullable(Sch.Num(
                        "Величина сгиба — только при способе bend_value."))),
                    ("bend_reduction", Sch.Nullable(Sch.Num(
                        "Уменьшение сгиба — только при способе bend_reduction."))),
                    ("operation_id", Sch.Ref("#/$defs/operation_id"))),
                WorkerCommands.EditSheetMetalBody,
                requiresDocument: true,
                requiresRevision: true),

            // Route = the documented API7 path: ISheetMetalBends.Add() -> BendObject / Angle / Direction /
            // InternalRadius / Radius / LengthType / Length -> IModelObject.Update(). One edge only: the
            // collection was measured with a single object.
            // History: docs/decisions/sheet-metal.md#feature-tools
            Mutation("kompas_create_sheet_metal_bend", "Создать сгиб листового тела",
                "Создаёт сгиб по ОДНОМУ ребру листового тела. Успех — НЕ ответ Update(): счётчик "
                + "SheetMetalBends вырос на 1, каждое запрошенное поле прочитано назад равным (допуск "
                + "1e-6), BendObjects ПРОЧИТАН и содержит запрошенное ребро (сравнение по IUnknown — ядро "
                + "возвращает ребро другим объектом; непрочитанный BendObjects — не совпадение, а отказ) "
                + "и тело изменилось: габарит по нормали вырос ИЛИ стало больше "
                + "граней (второй сгиб на противоположной стороне оставляет габарит прежним). Расхождение — "
                + "VERIFICATION_FAILED с запрошенным и прочитанным. РЕБРО ДРУГОГО ТЕЛА ядро принимает "
                + "(счётчик растёт, габарит меняется), поэтому принадлежность проверяется до Add(): "
                + "владелец ребра (Owner — «объект дерева, породивший этот объект») сравнивается с "
                + "владельцем тела по IUnknown; не "
                + "совпал — INVALID_ARGUMENT с именем поля edge_ref. Если владелец не прочитался, "
                + "проверка названа в unverified_aspects, а не выдана за выполненную. Границы угла, "
                + "радиуса и длины справка не называет — проверяются положительность и конечность числа. "
                + "Созданный листовой элемент MCP не удаляет; удалить его можно в интерфейсе КОМПАС, "
                + "поэтому отказ после Add() несёт partialEffects=true и bend_ref оставшейся записи.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("body_ref", Sch.Ref("#/$defs/reference")),
                    ("edge_ref", Sch.Ref("#/$defs/reference")),
                    ("angle_deg", Sch.Num("Угол сгиба в градусах (ISheetMetalBend.Angle).")),
                    ("direction", Sch.Nullable(Sch.Bool(
                        "Направление построения сгиба (ISheetMetalBend.Direction, BOOL). Страница значения "
                        + "не называет; true — то, что записала проба."))),
                    ("internal_radius", Sch.Nullable(Sch.Bool(
                        "TRUE — внутренний радиус, FALSE — наружный (страница называет оба значения)."))),
                    ("radius_mm", Sch.Nullable(Sch.Num("Радиус сгиба, мм (ISheetMetalBend.Radius)."))),
                    ("length_type", Sch.Nullable(Sch.Enum(
                        "Способ задания длины прямой части сгиба по ksBendLengthTypeEnum.",
                        "continue", "contour", "touch", "contour_internal", "tangent_internal"))),
                    ("length_mm", Sch.Nullable(Sch.Num("Длина прямой части сгиба, мм."))),
                    ("operation_id", Sch.Ref("#/$defs/operation_id"))),
                WorkerCommands.CreateSheetMetalBend,
                requiresDocument: true,
                requiresRevision: true),

            // Route = ISheetMetalHoles.Add() -> Body / BasePlane / X / Y / Diameter / CutType / Depth ->
            // IModelObject.Update(). The kernel builds the hole's own sketch, so no sketch is an input.
            // History: docs/decisions/sheet-metal.md#feature-tools
            Mutation("kompas_create_sheet_metal_hole", "Создать отверстие листового тела",
                "Создаёт круглое отверстие в листовом теле по опорной грани и координатам центра. Эскиз "
                + "строит ядро («Эскиз создается при создании»), поэтому эскиз не передаётся. Успех — НЕ "
                + "ответ Update(): счётчик SheetMetalHoles вырос на 1, каждое запрошенное поле прочитано "
                + "назад равным (допуск 1e-6) и число граней тела выросло по сравнению с чтением ДО вызова. "
                + "Расхождение — VERIFICATION_FAILED с запрошенным и прочитанным. ГРАНЬ ДРУГОГО ЭЛЕМЕНТА "
                + "ядро принимает, а удалить отверстие этот продукт не может, поэтому принадлежность грани "
                + "телу проверяется до Add() сравнением владельца (Owner) по IUnknown; не прочитался — "
                + "названо в unverified_aspects. Тип построения: by_width (0) и by_depth (1); up_to_surface "
                + "не входит — его глубину задаёт объект DepthObject, а не число. depth_mm передаётся "
                + "только с by_depth. Попадание точки в грань не проверяется: страница этого не требует. "
                + "Созданный листовой элемент MCP не удаляет; удалить его можно в интерфейсе КОМПАС, "
                + "поэтому отказ после Add() несёт partialEffects=true и hole_ref оставшейся записи.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("body_ref", Sch.Ref("#/$defs/reference")),
                    ("base_face_ref", Sch.Ref("#/$defs/reference")),
                    ("x_mm", Sch.Num("Координата центра отверстия по X на опорной плоскости, мм.")),
                    ("y_mm", Sch.Num("Координата центра отверстия по Y на опорной плоскости, мм.")),
                    ("diameter_mm", Sch.Num("Диаметр отверстия, мм.")),
                    ("cut_type", Sch.Nullable(Sch.Enum(
                        "Тип построения отверстия по ksHoleCutTypeEnum. up_to_surface не принимается: "
                        + "глубину того типа задаёт объект DepthObject.",
                        "by_width", "by_depth"))),
                    ("depth_mm", Sch.Nullable(Sch.Num("Глубина отверстия, мм — только при cut_type=by_depth."))),
                    ("operation_id", Sch.Ref("#/$defs/operation_id"))),
                WorkerCommands.CreateSheetMetalHole,
                requiresDocument: true,
                requiresRevision: true),

            // Route = ISheetMetalCuts.Add() -> Body / Sketch / CutType / Depth -> IModelObject.Update().
            // The cut follows the sketch SUPPORT, so the sketch must stand on a flat face of this body.
            // History: docs/decisions/sheet-metal.md#cut-tool
            Mutation("kompas_create_sheet_metal_cut", "Создать вырез листового тела",
                "Вырезает листовое тело по ЭСКИЗУ, опора которого — плоская грань этого тела. Успех — НЕ "
                + "ответ Update(): счётчик SheetMetalCuts вырос на 1, тип построения и глубина прочитаны "
                + "назад равными (допуск 1e-6), Update() вернул TRUE и число граней тела выросло по "
                + "сравнению с чтением ДО вызова. ГАБАРИТ признаком не служит: вырез внутри грани его не "
                + "меняет (измерено). Расхождение — VERIFICATION_FAILED с запрошенным и прочитанным. "
                + "ЯДРО РЕЖЕТ ВЛАДЕЛЬЦА ГРАНИ, а не тело из body_ref (измерено: эскиз на грани второго "
                + "тела при body_ref первого режет второе), поэтому до Add() проверяется: опора эскиза — "
                + "плоская грань, грань принадлежит телу из body_ref (сравнение владельца по IUnknown), "
                + "эскиз непустой. Отказ — INVALID_ARGUMENT с именем поля. Тип построения: by_width "
                + "(сквозной по толщине) и by_depth (на глубину); up_to_surface не входит — его глубину "
                + "задаёт объект DepthObject, а не число. depth_mm передаётся только с by_depth. Форма и "
                + "объём выреза не проверяются — только рост числа граней. Созданный листовой элемент MCP "
                + "не удаляет; удалить его можно в интерфейсе КОМПАС, поэтому отказ после Add() несёт "
                + "partialEffects=true и cut_ref оставшейся записи.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("body_ref", Sch.Ref("#/$defs/reference")),
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("cut_type", Sch.Enum(
                        "Тип построения выреза по ksHoleCutTypeEnum. up_to_surface не принимается: "
                        + "глубину того типа задаёт объект DepthObject.",
                        "by_width", "by_depth")),
                    ("depth_mm", Sch.Nullable(Sch.Num("Глубина выреза, мм — только при cut_type=by_depth."))),
                    ("operation_id", Sch.Ref("#/$defs/operation_id"))),
                WorkerCommands.CreateSheetMetalCut,
                requiresDocument: true,
                requiresRevision: true),

            // Route = ISheetMetalContainer.SheetMetalBendUnfoldParameters -> FixedFaces / UnfoldPlane /
            // Unfold -> UpdateParam(). The unfold is a STATE of the body, not an operation.
            // History: docs/decisions/sheet-metal.md#unfold-tools
            Mutation("kompas_set_sheet_metal_unfold", "Развернуть листовое тело или согнуть обратно",
                "Разворачивает листовое тело или сгибает его обратно через параметры развёртки "
                + "(ISheetMetalBendUnfoldParameters контейнера). Развёртка — СОСТОЯНИЕ тела, а не операция и "
                + "не новое тело. Успех — НЕ ответ UpdateParam(): измерено, что метод отвечает FALSE и при "
                + "созданной развёртке, поэтому подтверждение — прочитанные IsCreated = true и Unfold, "
                + "равный запрошенному, И габарит тела по нормали: при развёртке он равен толщине (допуск "
                + "1e-6), при сгибании обратно — больше неё. Габарит читается по ЭТОМУ телу "
                + "(ksBody.GetGabarit); если тело не опознано в BodyCollection, а тел в детали несколько, "
                + "габарит назван непрочитанным, а не взят по документу. Расхождение — VERIFICATION_FAILED с "
                + "прочитанным. ПЕРВАЯ развёртка (IsCreated = false) требует fixed_face_ref — неподвижную "
                + "грань этого тела; без неё и при грани чужого тела — INVALID_ARGUMENT с именем поля ДО "
                + "первой записи. Плоскость развёртки задаётся unfold_plane_ref (ссылка вида plane); если не "
                + "задана, в UnfoldPlane подаётся сама неподвижная грань, и это названо в "
                + "unverified_aspects. Повтор с тем же значением идемпотентен. Сброс параметров "
                + "(DeleteParam) в профиль не входит; снять развёртку этим продуктом нельзя, поэтому отказ "
                + "после записи несёт partialEffects=true.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("body_ref", Sch.Ref("#/$defs/reference")),
                    ("unfold", Sch.Bool("true — развернуть, false — согнуть обратно (ISheetMetalBendUnfoldParameters.Unfold).")),
                    ("fixed_face_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("unfold_plane_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("operation_id", Sch.Ref("#/$defs/operation_id"))),
                WorkerCommands.SetSheetMetalUnfold,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_get_sheet_metal_unfold", "Прочитать развёртку листового тела",
                "Читает состояние развёртки листового тела: Unfold, IsCreated, неподвижные грани "
                + "(адресами) и число исключённых сгибов. Ничего не пишет. Непрочитанное поле — null и "
                + "строка в unverified_aspects, а не false: «не прочитано» и «нет» — разные ответы. "
                + "ExcludedBendObjects только считается: страница не называет способа вернуть сгиб в этот "
                + "массив.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("body_ref", Sch.Ref("#/$defs/reference"))),
                WorkerCommands.GetSheetMetalUnfold),

            // Route = temporary drawing -> IViews.AddStandartViews -> IAssociationView.ProjectionName /
            // Unfold -> Update() -> IConverter.Convert to DXF. Success is the contour inside the file.
            // History: docs/decisions/sheet-metal.md#flat-dxf-tool
            Mutation("kompas_export_sheet_metal_flat_dxf", "Выгрузить развёртку листовой детали в DXF",
                "Строит развёртку листовой детали и выгружает её в файл DXF документированным маршрутом: "
                + "временный чертёж -> IViews.AddStandartViews по СОХРАНЁННОМУ файлу детали -> "
                + "IAssociationView.ProjectionName = имя проекции развёртки -> IAssociationView.Unfold = true "
                + "-> IView.Update() -> IConverter.Convert в DXF. Деталь должна быть сохранена: маршрут "
                + "строит вид по файлу, поэтому несохранённая деталь — отказ DOCUMENT_DIRTY с указанием "
                + "kompas_save_document (SaveAs детали инструмент не делает). Временный чертёж закрывается "
                + "без сохранения в любом исходе и в ответе не появляется. УСПЕХ — СРАВНЕНИЕ, А НЕ ФАЙЛ: "
                + "AddStandartViews имя проекции игнорирует и молча строит вид «Спереди» (измерено), "
                + "поэтому габарит контура, измеренный по СУЩНОСТЯМ файла (LINE/ARC/CIRCLE в окне вида, "
                + "рамка вида признаком не служит), сверяется с независимо прочитанным габаритом "
                + "развёрнутого тела, допуск 0,01 мм. Если независимого значения нет (модель согнута), "
                + "уровень понижается, причина названа в unverified_aspects, и «успехом» это не является. "
                + "Совпадение контура с габаритом СОГНУТОГО тела при наличии сгибов — VERIFICATION_FAILED "
                + "(вид подменён видом «Спереди»); расхождение с развёрткой — тоже VERIFICATION_FAILED, "
                + "файл остаётся для разбора. В ответе: путь, размер файла, габарит контура и число "
                + "окружностей (отверстий) в нём, а также вид развёртки unfold_kind = native_sheet_metal: "
                + "маршрут строит собственную развёртку ядра (IAssociationView.Unfold), расчётную "
                + "прототипную развёртку продукт не строит и так и не называет. Выбор грани для отверстий "
                + "и вырезов — дело инструментов "
                + "отверстия и выреза, а не выгрузки. Перезапись существующего файла — только с "
                + "overwrite=true. LIMIT: в ВИДИМОМ экземпляре КОМПАС (make_visible=true при "
                + "kompas_connect) вид по файлу детали СО СГИБАМИ не строится: вызов не возвращает "
                + "управление и оставляет сеанс без ответа даже на чтение контекста (измерено; то же на "
                + "детали без сгибов и в невидимом экземпляре проходит сразу). Поэтому при наличии сгибов "
                + "выгрузка отказывает CAPABILITY_UNAVAILABLE до построения вида (details.field="
                + "make_visible); выход — сеанс с make_visible=false.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("body_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("output_path", Sch.Ref("#/$defs/output_path")),
                    ("overwrite", Sch.Nullable(Sch.Bool(
                        "Перезаписать существующий файл. По умолчанию false: перезапись без явного "
                        + "согласия — молчаливая потеря данных.", false)))),
                WorkerCommands.ExportSheetMetalFlatDxf,
                requiresDocument: true),

            Mutation("kompas_export_flat_dxf", "Выгрузить контур плоской детали в DXF",
                "Выгружает контур плоской детали постоянной толщины в DXF документированным маршрутом: "
                + "проверка граней -> временный чертёж -> IViews.AddStandartViews по СОХРАНЁННОМУ файлу "
                + "детали -> конвертер DXF -> перезапись файла в контур. ОРИЕНТАЦИЯ ВИДА: нормаль по оси "
                + "X/Y/Z - стандартный вид (Спереди/Сзади/Сверху/Снизу/Слева/Справа по оси нормали); "
                + "нормаль не по оси - вид по ПОЛЬЗОВАТЕЛЬСКОЙ проекции детали, которой задаётся матрица "
                + "4x4 (IViewProjectionManager.Add -> IViewProjection7.SetMatrix3D -> Update, вид "
                + "строится по её имени). Соглашение матрицы 4x4 (16 чисел VT_ARRAY|VT_R8, строки 0..2 - "
                + "оси вида X/Y/Z в координатах модели, третья строка - направление взгляда, перенос - "
                + "последняя строка) НЕ ДОКУМЕНТИРОВАНО, НАЙДЕНО ИЗМЕРЕНИЕМ на шести осевых видах и "
                + "записано в docs/decisions/flat-part.md#view-choice. Контур берётся из КОНЕЧНОГО "
                + "тела, а не из эскиза: мм, 1:1, без рамки, штампа, размеров и осевых линий; слой "
                + "контура CUT, слоя BEND_MARK у плоской детали нет (линии гиба - удел развёртки листовой "
                + "детали). Допустимые сущности: LINE, ARC, CIRCLE, LWPOLYLINE, POLYLINE; петли замкнуты, "
                + "дублей, нулевых сегментов и самопересечений нет - иначе файл не публикуется. ОТКАЗЫ: "
                + "NOT_CONSTANT_THICKNESS (ступень, карман, уклон), AMBIGUOUS_FLAT_PATTERN (куб, нет "
                + "пары граней), FLAT_NORMAL_NOT_AXIS (нормаль не прочитана как направление, либо ядро "
                + "не построило вид по матрице - в details шаг и матрица), DOCUMENT_DIRTY (деталь не "
                + "сохранена). УСПЕХ - СРАВНЕНИЕ: площадь контура сверяется с площадью плоской грани "
                + "(допуск 0,5 %), габарит контура - с габаритом плоской ГРАНИ по её рёбрам (0,01 мм) "
                + "для наклонной нормали и с двумя наибольшими размерами тела для осевой. В ответе: путь, "
                + "размер файла, нормаль и толщина, габарит контура, число петель (внешняя и внутренние), "
                + "площадь, перечень сущностей по типам, слой. Сторону грани ядро берёт по порядку граней, "
                + "а не по запросу: контур может оказаться зеркальным виду с другой стороны той же оси - "
                + "для призмы постоянной толщины это та же деталь, перевёрнутая. Тело многотельной детали - "
                + "через body_ref; без него "
                + "деталь должна иметь ровно одно тело. Перезапись существующего файла - только с "
                + "overwrite=true. LIMIT: листовая деталь СО СГИБАМИ после развёртки - тоже пластина "
                + "постоянной толщины, и в ВИДИМОМ экземпляре (make_visible=true при kompas_connect) вид "
                + "по её файлу не строится: вызов не возвращает управление, сеанс перестаёт отвечать. "
                + "Поэтому при наличии сгибов инструмент отказывает CAPABILITY_UNAVAILABLE до построения "
                + "вида (details.field=make_visible); выход - сеанс с make_visible=false.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("body_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("output_path", Sch.Ref("#/$defs/output_path")),
                    ("overwrite", Sch.Nullable(Sch.Bool(
                        "Перезаписать существующий файл. По умолчанию false: перезапись без явного "
                        + "согласия — молчаливая потеря данных.", false)))),
                WorkerCommands.ExportFlatDxf,
                requiresDocument: true),

            ReadOnly("kompas_measure", "Измерить",
                "Габарит, объём, площадь, центр масс. Масса считается только при переданной плотности: "
                + "сервер её не угадывает. ЧТО ЧИТАЕТСЯ ЗАВИСИТ ОТ ВИДА ЦЕЛИ, и каждое запрошенное, но "
                + "НЕ ПРОЧИТАННОЕ свойство называется в unverified_aspects со своей причиной — пустое "
                + "значение неотличимо от «забыли заполнить». ТЕЛО: читаются bbox, volume, "
                + "surface_area, centroid; bbox читается ksBody.GetGabarit и у ОБРЕЗАННЫХ аналитических "
                + "поверхностей может быть больше точной оболочки (измерено: 23,0000 мм против сетки "
                + "22,98238 мм), поэтому совпадение bbox не доказывает совпадения геометрии; "
                + "mass — при плотности; inertia — МЦХ тела (осевые, центробежные, "
                + "плоскостные и главные центральные моменты инерции плюс направления главных осей) "
                + "документированным маршрутом ksPart.CalcMassInertiaProperties → ksMassInertiaParam. "
                + "Единицы моментов задаёт АРГУМЕНТ вызова (inertia_units), а не константа кода, и блок "
                + "inertia их называет вместе с системой координат: одно и то же имя Jx означает разные "
                + "величины в центральной и главной центральной системах. ПЛОТНОСТЬ: mass_kg считается по "
                + "АРГУМЕНТУ density_kg_per_m3, а блок inertia — по плотности МАТЕРИАЛА детали, которую он "
                + "называет в поле density_kg_per_m3; при расхождении с аргументом ответ называет обе "
                + "плотности и добавляет аспект inertia_density_mismatch — моменты не выдаются за "
                + "посчитанные по запрошенной плотности. Если интерфейс МЦХ не вернулся "
                + "(у тела нет МЦХ на этой геометрии), запрос inertia даёт отказ INERTIA_NOT_AVAILABLE, а "
                + "не ноль. ГРАНЬ: читается ТОЛЬКО surface_area; bbox у грани документированным "
                + "маршрутом API5 НЕ читается (у ksFaceDefinition его нет) — габарит берите у ТЕЛА "
                + "(kompas_list_bodies); volume, mass и inertia к грани не "
                + "применимы. РЕБРО: ни одно из запрошенных свойств не читается, и каждое названо "
                + "отдельно. Запрос bbox у грани БЕЗ surface_area идёт той же ветвью грани.",
                Sch.Props(
                    ("target_ref", Sch.Ref("#/$defs/reference")),
                    ("properties", Sch.Arr(Sch.Enum("Свойство", "bbox", "volume", "surface_area", "mass", "centroid", "inertia"), "Запрашиваемые свойства.", 1, 6)),
                    ("density_kg_per_m3", Sch.Nullable(Sch.Positive("Плотность материала", "кг/м³"))),
                    ("inertia_units", Sch.Nullable(Sch.Enum(
                        "Единицы моментов инерции (только при запрошенном inertia): mm_kg — длина в мм, "
                        + "масса в кг (по умолчанию); m_kg — длина в м, масса в кг. Единица — АРГУМЕНТ "
                        + "вызова: значение момента с m_kg меньше в 1e6 раз (квадрат отношения длин), и "
                        + "блок inertia называет применённую единицу в поле units.",
                        "mm_kg", "m_kg")))),
                WorkerCommands.Measure,
                requiresDocument: false,
                requiresOperationId: false),

            Mutation("kompas_create_sketch", "Создать эскиз",
                "Эскиз на плоскости: base (стандартная xy/xz/yz, при необходимости со смещением "
                + "offset_mm) ЛИБО reference (ссылка вида plane — смещённая или вспомогательная "
                + "плоскость, например построенная от грани инструментом kompas_create_aux_geometry) "
                + "ЛИБО face_ref (ссылка вида face из kompas_read_topology — плоская грань тела, "
                + "документированный маршрут ksFaceDefinition.GetEntity → ksSketchDefinition.SetPlane). "
                + "Ровно одно из трёх: plane (со своим base/reference) и face_ref вместе отвергаются. "
                + "Грань как plane.reference отвергается по виду ссылки: у плоскости и грани разные поля. "
                + "Опорой годится только ПЛОСКАЯ грань — на криволинейной эскиз не измерен. Ответ "
                + "называет support (plane или face) и face_ref; для грани опора перечитывается назад "
                + "сравнением по IUnknown, и несовпадение — VERIFICATION_FAILED с partialEffects. "
                + "Координаты дальше задаются в локальной системе эскиза. НАПРАВЛЕНИЕ ОСЕЙ СТАНДАРТНЫХ ПЛОСКОСТЕЙ "
                + "(ИЗМЕРЕНО на опорной модели: полилиния 100x50, выдавленная на 10 мм, и габарит тела; справка "
                + "направление осей эскиза не документирует): xy — X → +X, Y → +Y, нормаль → +Z; xz — X → +X, "
                + "Y → −Z, нормаль → +Y; yz — X → −Z, Y → −Y, нормаль → −X. То есть «высота» эскиза на xz растёт "
                + "в −Z, а на yz обе оси смотрят в отрицательные направления модели. Для смещённой и "
                + "вспомогательной плоскости и грани направление своё; ответ его не читает — проверяйте "
                + "первой же геометрией. " +
                "ССЫЛКА НА СОЗДАННЫЙ ЭСКИЗ живёт до перестроения или переоткрытия документа: после "
                + "них прежняя отвергается STALE_REFERENCE, а новую даёт kompas_list_sketches — тот же "
                + "эскиз носит ОДНУ живую ссылку, и перечень возвращает именно её, а не вторую. "
                + "УДАЛИТЬ созданный эскиз — kompas_delete_feature по этой же ссылке.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("plane", Sch.Nullable(PlaneSchema())),
                    ("face_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("name", Sch.Nullable(Sch.Str("Имя эскиза.", maxLength: 256)))),
                WorkerCommands.CreateSketch,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_edit_sketch", "Изменить эскиз",
                                "Добавить (append), заменить целиком (replace) или очистить (delete_entities) примитивы эскиза. " +
                "Замена и очистка удаляют ФАКТИЧЕСКИЙ состав эскиза: объекты перечисляются тем же маршрутом, " +
                "которым читает kompas_list_sketch_entities, и удаляются по одному - вся геометрия, а не только " +
                "нарисованная сервером. Не-геометрия (размеры, обозначения) очисткой не затрагивается. Состав " +
                "перечислить не удалось - отказ CAPABILITY_UNAVAILABLE, а не удаление «примерно того». После правки " +
                "состав перечитывается и сверяется по числу и видам: расхождение - GEOMETRY_FAILED с перечнем " +
                "оставшихся объектов в details. Если зависимое тело исчезло, правка не выдаётся за успешную. " +
                "Валидация пачки - до обращения к COM. ФОРМА ПОЛИЛИНИИ И СПЛАЙНА: kind=polyline рисуется ОДНИМ " +
                "объектом ломаной и читается ОДНОЙ строкой kind=ksDrPolyline с points_count и closed, " +
                "collection_counts даёт poly_lines = 1; kind=spline - один сплайн NURBS. Площадь профиля и " +
                "ожидаемый объём считаются по вершинам контура. ПРИЧИНА ПУСТОЙ ПЛОЩАДИ НАЗЫВАЕТСЯ: profile_area_mm2 " +
                "= null вместе с profile_area_unavailable - причиной с местом дефекта (номера примитивов в порядке " +
                "передачи, с нуля, и координата точки). Это анализ ВХОДА сервером, а не ответ ядра; профиль клиента " +
                "не правится, и по своему анализу сервер в правке не отказывает. ДЛИНА ПАЧКИ: предел числа " +
                "примитивов задан схемой MCP, а не ядром.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mode", Sch.Enum("append — дорисовать; replace — очистить и нарисовать; delete_entities — только очистить. Последние два удаляют весь ФАКТИЧЕСКИЙ состав эскиза, перечисленный тем же документированным маршрутом, что и kompas_list_sketch_entities, и подтверждаются перечитыванием состава, а не ответами вызовов.", "append", "replace", "delete_entities")),
                    ("entities", Sch.Arr(Sch.Ref("#/$defs/sketch_entity"), "Примитивы эскиза. Пустой список допустим только при mode=delete_entities; для append и replace сервер требует хотя бы один примитив. Предел " + SketchLimits.MaxEntitiesPerCall + " примитивов на вызов задан СХЕМОЙ MCP, а не ядром КОМПАС: тот же объём ядро принимает и несколькими вызовами.", 0, SketchLimits.MaxEntitiesPerCall))),
                WorkerCommands.EditSketch,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_set_sketch_plane", "Сменить опорную плоскость эскиза",
                "Меняет ОПОРНУЮ плоскость СУЩЕСТВУЮЩЕГО эскиза: зависимое тело перестраивается по "
                + "новой опоре, профиль эскиза не меняется. Маршрут — документированный "
                + "ksSketchDefinition.SetPlane («Изменить базовую плоскость эскиза», "
                + "kssketchdefinition_setplane.html), затем обязательный sketch.Update(): измерено, "
                + "что EndEdit() правку НЕ применяет, а Update() применяет, а RebuildModel и "
                + "RebuildDocument после него не добавляют ничего (проба --sketch-plane, отчёт "
                + "docs/acceptance/image/sketch-plane-probe-report.md). "
                + "Форма plane — ТА ЖЕ, что у kompas_create_sketch: base+offset_mm ЛИБО reference, "
                + "одновременно ровно одно; второй диалект опоры не заводится. reference годится "
                + "только вида plane (смещённая или вспомогательная плоскость): грань и ребро "
                + "отвергаются по виду ссылки ДО COM. "
                + "ПЕРЕПРИВЯЗКА НЕ СОЗДАЁТ ПЛОСКОСТЬ: base+offset_mm здесь означает СУЩЕСТВУЮЩУЮ "
                + "смещённую плоскость с этим основанием и смещением, и она переиспользуется "
                + "(diagnostics называет её имя; геометрия не меняется). Если такой плоскости в "
                + "модели нет — отказ CAPABILITY_UNAVAILABLE ДО мутации с подсказкой: изменить раннюю "
                + "плоскость вызовом kompas_update_plane и перепривязаться на неё по reference. "
                + "Причина измерена: новая плоскость встаёт в КОНЕЦ дерева, ниже эскиза, и эскиз "
                + "теряет базовую плоскость, хотя перестроение отвечает успехом. "
                + "УСПЕХ НЕ ОБЪЯВЛЯЕТСЯ, ПОКА ЭСКИЗ И ЗАВИСИМЫЕ ПРИЗНАКИ после перестроения не "
                + "прочитаны без ошибки ядра (object_error и is_valid): появившаяся ошибка — отказ "
                + "GEOMETRY_FAILED с названным состоянием и возвратом файла по контрольной копии. "
                + "ОТКАЗ НЕ-ПЛОСКОСТИ ПРОИСХОДИТ ДО COM И НАЗЫВАЕТСЯ КОДОМ, и это не осторожность, а "
                + "измерение: ядро ПРИНИМАЕТ в опору плоскую ГРАНЬ (все шесть граней коробки "
                + "перепривязывают зависимое тело, SP.9) и ОТВЕРГАЕТ ребро и тело (SetPlane=False, "
                + "SP.8). Продукт этот ответ не наследует: reference, ведущая не на плоскость, "
                + "отвергается INVALID_ARGUMENT по виду ссылки из реестра, без обращения к COM. "
                + "ПРИМЕНЕНИЕ ПОДТВЕРЖДАЕТСЯ ГАБАРИТОМ И ОБЪЁМОМ зависимого тела до и после вместе с "
                + "ПОВТОРНЫМ ЧТЕНИЕМ опоры документированным GetPlane(): успешный код SetPlane "
                + "применением не объявляется. Опора той же плоскостью — законный вызов, и он "
                + "измеренно НЕ меняет геометрию. "
                + "СМЕНА ОПОРЫ — МУТАЦИЯ САМА ПО СЕБЕ: принятая ядром смена поднимает ревизию и "
                + "делает документ изменённым (dirty), независимо от того, сдвинулось ли тело. Поле "
                + "geometry_changed отвечает на ДРУГОЙ вопрос — изменился ли габарит или объём "
                + "зависимого тела, — и по нему нельзя судить, была ли мутация: опора может "
                + "смениться при неизменном габарите, поэтому revision растёт всегда, а "
                + "geometry_changed — нет. "
                + "ПРЕДЫСТОРИЯ: опора эскиза не выражалась ничем — из 43 опубликованных схем "
                + "плоскость задавал только kompas_create_sketch при СОЗДАНИИ, а kompas_edit_sketch "
                + "принимает лишь entities. Расширение kompas_edit_sketch полем plane отвергнуто "
                + "ИЗМЕРЕНИЕМ: размывание на 301 строке при нулевом приросте своих (прибор "
                + "scratch/_calibrate_read_signature.py, раздел edit).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("plane", PlaneSchema())),
                WorkerCommands.SetSketchPlane,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_finish_sketch", "Завершить эскиз",
                "Закрывает редактирование. Замкнутость профиля в API5 не проверяется — это честно возвращается в unverified_aspects, а выдавливание всё равно покажет настоящий отказ. СВЕРХ ЭТОГО сервер публикует СВОЙ разбор входа: profile_input_check = passed | failed | not_available и profile_input_reason — причина с местом, тот же текст, что у profile_area_unavailable в kompas_edit_sketch. passed означает «вход согласован по анализу сервера», а НЕ подтверждение ядра: profile_closed_confirmed остаётся false всегда. При require_closed_profile = true и profile_input_check = failed вызов НЕ отказывает — первой строкой warnings приходит предупреждение (решает выдавливание). not_available означает, что анализировать нечего: эскиз нарисован другим клиентом, документ переоткрыт, в профиле сплайн или он пуст.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("require_closed_profile", Sch.Bool("Требование замкнутости профиля. Ядро замкнутость не подтверждает — profile_closed_confirmed всегда false; при true сервер добавляет свой разбор входа в profile_input_check и на failed отвечает предупреждением в warnings, а не отказом.", true))),
                WorkerCommands.FinishSketch,
                requiresDocument: false),

            Mutation("kompas_extrude", "Выдавить",
                                "Базовое выдавливание, приклеивание или вырезание. После вызова перечитывается объём: без " +
                "подтверждённого изменения геометрии успех не выдаётся. Для boss и cut целевое тело обязано быть " +
                "указано и действительно выбирается средствами КОМПАС; перед мутацией сверяются габариты контура и " +
                "заявленного тела, после - объём каждого тела, поэтому no-op (Create=true без изменений) не " +
                "выдаётся за успех. В ответе ТРИ разные величины названы раздельно: volume_mm3 - СУММА объёмов всех " +
                "тел документа (не объём целевого тела и не объединение: у перекрывающихся тел они различаются); " +
                "volume_delta_mm3 - приращение материала ЭТИМ признаком (у cut - снятое); volume_delta_basis - из " +
                "какого тела оно взято (target_body_N, new_body_volume, existing_body_N_delta, not_attributable); " +
                "document_volume_before_mm3 и document_volume_after_mm3 - сумма по документу до и после. У base " +
                "приращение берётся у НОВОГО тела, а не вычитанием из нуля, и подтверждается проверкой " +
                "body_change_attribution: измениться обязано ровно одно тело. Поэтому на многотельном документе " +
                "второй и третий вызовы подтверждаются измерением, а не занижаются до call_returned. ПРОВЕРКА " +
                "ОБЪЁМА ОПИРАЕТСЯ НА ВЕРХНЮЮ ГРАНИЦУ: аналитическая призма профиля (площадь x глубина; при " +
                "end_condition=through - площадь x протяжённость тела; при direction=symmetric - площадь x " +
                "глубина x 2, потому что глубина откладывается в КАЖДУЮ сторону) есть ВЕРХНЯЯ ГРАНИЦА " +
                "сдвинутого материала. " +
                "Совпала с измеренной прибавкой - пройдена проверка volume_delta. Меньше призмы - НЕ провал: " +
                "приклеивание, пересекающее тело, добавляет меньше призмы, а вырезание через полость снимает " +
                "меньше; тогда выдаётся пройденная проверка volume_upper_bound, ожидание называется невычисленным " +
                "(expected_volume_not_computed в unverified_aspects), уровень остаётся call_returned. БОЛЬШЕ " +
                "призмы, ноль и обратный знак - провал. Точного объёма пересечения инструмента с телом " +
                "документированного маршрута нет, поэтому призма не выдаётся за точное ожидание. ОТДЕЛЬНО от призмы " +
                "принимается ЯВНОЕ ожидание expected_volume_delta_mm3 - величина сдвинутого материала: у " +
                "base/boss ПОЛОЖИТЕЛЬНАЯ (сколько добавлено), у cut - СНЯТОЕ и тоже ПОЛОЖИТЕЛЬНОЕ " +
                "(сколько снято), а отрицательное значение отвергается INVALID_ARGUMENT до обращения к " +
                "КОМПАС. С ним сравнение на равенство в допуске проекта, и " +
                "призму оно НЕ ослабляет. Сторону материала ответ называет полями material_removed_toward и " +
                "material_added_toward и источником material_toward_source (measured_box_shift - по сдвигу " +
                "габарита, sketch_normal_rule - по документированному правилу нормали плоскости эскиза, оно " +
                "работает и когда габарит не двигается). Если одностороннее выдавливание не изменило тело " +
                "(NO_GEOMETRY_CHANGE), в details приходят requested_direction, attempted_material_toward, " +
                "opposite_direction, а когда по габариту проверено - body_side и body_lies_opposite: сообщение " +
                "говорит, куда ушла операция и что задать вместо direction. Автоматического повтора с другим " +
                "направлением и отката нет: признак остаётся в дереве, его ссылка - feature_ref в details. ОТКАЗ " +
                "SetSketch=false НЕСЁТ ТОТ ЖЕ РАЗБОР ПРОФИЛЯ, что Create()=false, в части, применимой ДО создания " +
                "признака: состояние эскиза, profile_area_mm2 и profile_area_unavailable записанного профиля плюс " +
                "код ошибки КОМПАС; причина профиля называется ПЕРВОЙ - как анализ ВХОДА сервером, а не ответ ядра. " +
                "Состояние профиля с местом дефекта даёт kompas_edit_sketch (profile_area_unavailable) и " +
                "kompas_finish_sketch (profile_input_check), поэтому причину видно ДО выдавливания. СТОРОНА " +
                "ЗАДАЁТСЯ РОВНО ОДНИМ из direction и material_toward: оба или ни одного - INVALID_ARGUMENT до " +
                "обращения к КОМПАС. material_toward называет ОДНУ сторону, поэтому end_condition=through (работает " +
                "только при direction=symmetric) требует direction. Предпочтителен material_toward: сторона в " +
                "координатах детали, и клиенту не нужно знать правило, по которому positive у cut и у base/boss " +
                "означает противоположные стороны.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("operation", Sch.Enum("base — первое тело; boss — добавить; cut — вырезать.", "base", "boss", "cut")),
                    ("end_condition", Sch.Nullable(Sch.Enum(
                        "blind - на глубину depth_mm (значение по умолчанию); through - насквозь. through принят только для cut: " +
                        "«насквозь» работает при direction=symmetric, а число глубины в этом режиме игнорируется.",
                        "blind", "through"))),
                    ("depth_mm", Sch.Nullable(Sch.PositiveMm(
                        "Глубина",
                        "Обязательна при end_condition=blind и запрещена при end_condition=through — "
                        + "сервер не принимает «насквозь с глубиной», потому что КОМПАС это число "
                        + "всё равно отбрасывает. При direction=symmetric глубина откладывается В КАЖДУЮ "
                        + "сторону от плоскости эскиза: полная ширина материала 2 x depth_mm. Справка "
                        + "перечисляет dtBoth (2) как «в обе стороны», а общую глубину называет только "
                        + "для dtMiddlePlane (ksdirectiontypeenum.html); измерено на v24: cut симметрично "
                        + "depth_mm=0,9 снял по 0,9 мм в каждую сторону."))),
                    ("direction", Sch.Nullable(Sch.Enum(
                                                "Сторона выдавливания СЛОВОМ КОМПАС. НЕОБЯЗАТЕЛЬНО: сторону задаёт ровно одно из direction " +
                        "и material_toward. ВНИМАНИЕ: это НЕ одно геометрическое направление для всех операций - " +
                        "правило КОМПАС «для вырезаемого элемента выдавливания направление противоположно нормали» " +
                        "означает, что у cut positive снимает материал ПРОТИВ нормали эскиза, а у base/boss " +
                        "positive добавляет ПО нормали. Предпочтителен material_toward: он называет сторону в " +
                        "координатах детали, и сервер сам переводит её по этому правилу. symmetric выражается " +
                        "ТОЛЬКО здесь. Фактическую сторону ответ называет полями material_removed_toward (cut) или " +
                        "material_added_toward (base/boss), а источник - material_toward_source: measured_box_shift " +
                        "(по сдвигу габарита тела) или sketch_normal_rule (по правилу нормали; работает и когда " +
                        "габарит не двигается - вырез внутри тела). Прочитанная нормаль публикуется в " +
                        "material_toward_sketch_normal. Расхождение источников - в warnings, а не молчаливый выбор; " +
                        "когда сторону назвать нельзя, причина в material_toward_unavailable.",
                        "positive", "negative", "symmetric"))),
                    ("material_toward", Sch.Nullable(Sch.Enum(
                                                "Сторона, в которую снимается (cut) или добавляется (base/boss) материал, в КООРДИНАТАХ " +
                        "ДЕТАЛИ: +x, -x, +y, -y, +z, -z. Рекомендуемый способ задать сторону: клиенту не нужно " +
                        "знать, что direction=positive у выреза и у приклеивания означает ПРОТИВОПОЛОЖНЫЕ стороны. " +
                        "Сервер переводит её в positive/negative по нормали плоскости эскиза. Ось обязана совпадать " +
                        "с нормалью (или быть ей обратной) в допуске: иначе INVALID_ARGUMENT ДО создания признака, " +
                        "и в details приходят нормаль, угол и допуск - для наклонной опоры следует задать " +
                        "direction. symmetric этим полем НЕ выражается. В ответе: material_toward_requested - " +
                        "запрошенная сторона, direction_resolved - слово КОМПАС, в которое она переведена; " +
                        "расхождение с фактической стороной приходит в warnings и unverified_aspects, а не " +
                        "выбирается молча. Знак минус принимается и как дефис, и как U+2212 из ответа.",
                        "+x", "-x", "+y", "-y", "+z", "-z"))),
                    ("target_body_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Ссылка на тело, к которому приклеивается или из которого вырезается материал. УСЛОВНО " +
                        "ОБЯЗАТЕЛЬНО: для operation=boss и operation=cut поле обязано быть задано, и вызов без " +
                        "него отвергается INVALID_ARGUMENT до обращения к КОМПАС (неизвестно, к какому телу " +
                        "добавлять). Обязательность одна для обоих видов: ядро адресует материал телу, а не " +
                        "первому в коллекции. Для operation=base поле не нужно и не принимается к сведению: " +
                        "первое тело создаётся, адресовать нечего. Схема не выражает условие «обязательно при " +
                        "boss/cut» - условных конструкций в опубликованном подмножестве JSON Schema нет, - " +
                        "поэтому требование сформулировано здесь.")),
                    ("expected_volume_delta_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание СДВИНУТОГО признаком материала, мм³: положительная величина - "
                        + "добавленное базовым выдавливанием или приклеиванием, у вырезания - снятое; отрицательное "
                        + "значение здесь смысла не имеет и отвергается INVALID_ARGUMENT до обращения к КОМПАС. "
                        + "Принимается ОТДЕЛЬНО от призмы профиля, которая без "
                        + "него служит только верхней границей: пересекающийся boss добавляет меньше призмы, а cut "
                        + "через полость снимает меньше, и это не провал. С ожиданием проверка численная (равенство "
                        + "в допуске проекта), без него - верхняя граница."
                        + VolumeDeltaSignRule + DeclaredExpectationRule, -1e18d, 1e18d)))),
                WorkerCommands.Extrude,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_fillet", "Скругление",
                "Скругление по явным edge_ref из kompas_read_topology (рёбра конечного тела, не EntityCollection(7)). Успехом считается не HRESULT: радиус перечитывается с созданного признака, число граней обязано СТРОГО вырасти (ровно на число рёбер оно не растёт: у сходящихся рёбер добавляются угловые грани — измерено, 12 рёбер куба дают +20), а ПОВЕРХНОСТЬ обязан прилегать к запрошенному ребру — ось цилиндра параллельна ребру и отстоит от обеих граней, смежных с ним, на радиус. Перенос на другое ребро — отказ GEOMETRY_FAILED (details.code = fillet_on_other_edge): объёмом он неразличим на теле с равнозначными углами. Знак изменения объёма не утверждается: на ВЫПУКЛОМ ребре скругление материал снимает, на ВХОДЯЩЕМ — добавляет. " +
                "ПЕРЕМЕННЫЙ РАДИУС: задайте ровно одно из radius_mm (постоянный радиус по всем рёбрам) или variable_radius (точки радиуса на ОДНОМ прямом ребре). variable_radius — массив из двух и более точек {position_percent, radius_mm}; 0% — первая вершина ребра (первый элемент vertices_mm в kompas_read_topology), 100% — вторая вершина, положение задаёт direction ребра. Обе крайние точки (0 и 100%) обязательны. Промежуточные точки создаются модельными точками Points3D и остаются в дереве; их ссылки возвращаются в created_point_refs. Радиусы новой грани на концах измеряются по геометрии и возвращаются в variable_radius_points; повтор позиции, позиция вне 0..100, одна точка, дуговое ребро, больше одного ребра и одновременно radius_mm + variable_radius отвергаются до изменения модели. Update=true без изменения объёма — отказ, а не успех. Закон между соседними точками проверяется линейной интерполяцией; если не подтверждён, это названо в unverified_aspects.",
                Sch.Props(
                    ("edge_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Рёбра, полученные kompas_read_topology. Позиции в коллекции не принимаются — они не являются постоянными идентификаторами. При variable_radius допускается ровно одно прямое ребро.",
                        1, 64)),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("radius_mm", Sch.Nullable(Sch.PositiveMm(
                        "Постоянный радиус скругления",
                        "Задаётся ровно одно из radius_mm и variable_radius; при variable_radius поле не передается."))),
                    ("variable_radius", Sch.Nullable(Sch.Arr(
                        Sch.Obj(
                            "Точка переменного радиуса",
                            new[] { "position_percent", "radius_mm" },
                            Sch.Props(
                                ("position_percent", Sch.Num(
                                    "Положение точки на ребре, %: 0 — первая вершина, 100 — вторая.",
                                    0d, 100d)),
                                ("radius_mm", Sch.PositiveMm("Радиус в этой точке")))),
                        "Точки переменного радиуса на одном прямом ребре: 0% — первая вершина, 100% — вторая; обе крайние точки обязательны. Ровно одно из radius_mm и variable_radius.",
                        2, 64))),
                    ("expected_volume_delta_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание изменения объёма как «до − после», если выводимо у вызывающего (например 4·(1−π/4)·r²·h для четырёх выпуклых параллельных рёбер). Знак несёт сторона угла: на ВЫПУКЛОМ ребре скругление материал снимает, и ожидание положительно; на ВХОДЯЩЕМ добавляет, и то же выражение входит со знаком минус. С ожиданием проверка численная, без него — только изменение объёма." + VolumeDeltaSignRule + DeclaredExpectationRule,
                        -1e18d, 1e18d)))),
                WorkerCommands.Fillet,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_full_fillet", "Полное скругление",
                "Когда брать: обычное скругление задаёт радиус и идёт по рёбрам, а полное радиуса не " +
                "задаёт — оно убирает центральную грань и соединяет боковые поверхностью, касательной к " +
                "обеим; берите его для торца или бобышки между двумя боковыми гранями. " +
                "Какие грани куда: side1_face_refs и side2_face_refs — две боковые грани, они не должны " +
                "быть смежными; center_face_refs — центральная грань между ними, смежная с каждой боковой. " +
                "Полное скругление по трём группам граней (SM-10, профиль part-ops-v1): две боковые и " +
                "центральная. Центральная грань исчезает, боковые соединяются цилиндрической поверхностью; " +
                "радиуса во входе нет — он следует из геометрии. Маршрут: IModelContainer.FullFillets.Add() → " +
                "IFullFillet → Side1Faces/Side2Faces/CenterFaces → Update() → перестроение. В этой версии " +
                "ровно по одной грани в каждой группе: наборы из нескольких граней и Tangent в инструмент не " +
                "входят (замер: Tangent=true дал тот же результат, что false; группа из двух центральных " +
                "граней дала Update=false). До изменения модели отвергаются: пустая группа или больше одной " +
                "грани, повтор ссылки между группами, грани разных тел, смежные боковые грани, центральная, " +
                "не смежная с боковой. Грани задаются ссылками face: из kompas_read_topology. Успех " +
                "доказывается чтением: три группы читаются с признака, центральной грани в теле нет, новая " +
                "цилиндрическая грань смежна обеим боковым, её радиус измерен по геометрии и отдан в " +
                "radius_mm, объём изменился. Update=true без изменения объёма — отказ. Ответ содержит " +
                "feature_ref, счётчики групп, tangent, radius_mm, объём и verification. Правка не входит: " +
                "kompas_update_feature отвечает отказом и советует удалить признак и создать заново. Чтение — " +
                "kompas_get_feature, семейство full_fillet.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("side1_face_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Первая боковая грань (face:-ссылка из kompas_read_topology): ровно одна грань в этой "
                        + "группе. Наборы из нескольких граней не входят.", 1, 64)),
                    ("side2_face_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Вторая боковая грань: ровно одна грань, не смежная с первой.", 1, 64)),
                    ("center_face_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Центральная грань: ровно одна, смежная с каждой боковой.", 1, 64))),
                WorkerCommands.FullFillet,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_pipe_element", "Трубчатый элемент",
                "Когда брать: круглый трубчатый элемент (SM-06, профиль part-ops-v1) — то же место, "
                + "что у kompas_sweep, но сечение задано диаметрами, а не эскизом профиля. Берите его "
                + "для круглой трубы, канала или отверстия, вырезанного трубой. Маршрут: "
                + "IModelContainer.PipeElements.Add() → IPipeElement (типизированный двойник "
                + "установленного kAPI7.tlb) → Trajectory, Diameter, Diameter2, BuildingType=два "
                + "диаметра, OperationResult → Update(). Тип интерфейсов в поставляемом interop "
                + "отсутствует, поэтому маршрут проверен типизированным двойником, а не IDispatch. "
                + "ТРАЕКТОРИЯ — ровно один из двух способов: path_ref на эскиз (линия, дуга или одна "
                + "связная незамкнутая цепочка линий и дуг) либо edge_refs из одного ПРЯМОГО ребра "
                + "тела (последнее подтверждено только для operation=new_body). Пустой эскиз, "
                + "замкнутый контур, несколько несвязных кривых, разветвление, кривая не линия/дуга, "
                + "самопересечение (радиус трубы больше радиуса дуги) и ребро не для нового тела "
                + "отвергаются ДО изменения модели. Внутренний диаметр не задан или 0 — сплошная "
                + "труба; отрицательный, равный наружному или больший наружного отвергается до "
                + "вызова. operation: new_body — отдельное тело, cut — вырезать материал, union — "
                + "объединить с материалом; cut и union требуют ровно одно тело в детали (область "
                + "применения по нескольким телам в инструмент не входит). УСПЕХ ДОКАЗЫВАЕТСЯ "
                + "ЧТЕНИЕМ, а не Update()=true: диаметры, режим, результат операции и длина "
                + "траектории читаются с признака; наружный и внутренний диаметры новых граней "
                + "измеряются по круговым рёбрам геометрии; объём нового тела сверяется с площадью "
                + "кольца на длину траектории (для цепочки из нескольких рёбер измеренный допуск "
                + "0.5%), а для cut и union без expected_volume_mm3 подтверждаются число тел и "
                + "направление изменения, численный пробел называется в unverified_aspects. "
                + "Снимок отказа после создания признака содержит feature_ref, счётчики трубок, "
                + "тел, граней и признаков до/после, объём до/после, ревизию и partial_effects. "
                + "ЦЕПОЧКА ИЗ НЕСКОЛЬКИХ РЁБЕР строится ядром приближённо: собственный расчёт объёма "
                + "сверяется с измеренным допуском 0.5% (v24 и v25), а expected_volume_mm3 клиента — "
                + "общим допуском проекта. ПРАВКА ЭСКИЗА ТРАЕКТОРИИ: kompas_edit_sketch с mode=replace "
                + "перестраивает трубу и на v24, и на v25 (измерено). Если удалить линию адресно "
                + "(kompas_edit_sketch_entity, action=delete) и добавить новую, на v24 и v25 исход "
                + "нестабилен: труба может остаться без траектории (длина 0, материала нет) или "
                + "перестроиться; при потере kompas_get_feature называет её. В этом случае удалите "
                + "признак и создайте заново; не правьте траекторию удалением и "
                + "добавлением. ВЫРЕЗ ПОЛОЙ ТРУБОЙ "
                + "(operation=cut, inner_diameter_mm > 0): удаляется кольцевое сечение, внутри канала "
                + "остаётся стержень исходного материала; для обычного отверстия inner_diameter_mm не "
                + "задают — труба сплошная; число кусков не заявляется (не измерено). "
                + "ЧЕГО НЕ ДЕЛАЕТ: толщину стенки (второй режим), DiameterBaseObject, пересечение, "
                + "вырез или объединение по нескольким телам, траекторию из пространственной "
                + "кривой/цепочки рёбер разного вида; правила по толщине стенки и замкнутый контур "
                + "не входят в профиль. Правка: kompas_update_feature меняет только outer_diameter_mm "
                + "и inner_diameter_mm с перечитыванием и сверкой; замена траектории отвергается с "
                + "советом удалить и создать заново. Чтение — kompas_get_feature, семейство pipe. "
                + "Удаление — существующий kompas_delete_feature.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("path_ref", Sch.Described(Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Эскиз траектории: линия, дуга или связная незамкнутая цепочка линий и дуг. "
                        + "Ровно одно из полей path_ref и edge_refs.")),
                    ("edge_refs", Sch.Described(Sch.Nullable(Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Одно ПРЯМОЕ ребро тела (edge:-ссылка из kompas_read_topology). Подтверждено "
                        + "только для operation=new_body; цепочка рёбер тела не измерялась. Ровно "
                        + "одно из полей path_ref и edge_refs, и в этом списке ровно один элемент.",
                        1, 1)),
                        "Ссылка на одно прямое ребро тела; альтернатива path_ref.")),
                    ("outer_diameter_mm", Sch.PositiveMm("Наружный диаметр трубы")),
                    ("inner_diameter_mm", Sch.Nullable(Sch.Num(
                        "Внутренний диаметр, мм; не задан или 0 — сплошная труба. Отрицательный, "
                        + "равный наружному или больший наружного отвергается до вызова.",
                        0d, 1e9d))),
                    ("operation", Sch.Enum(
                        "Что операция делает с материалом: new_body — новое тело, cut — вырез, "
                        + "union — объединение. union подтверждён замером на v24 и v25 (в том числе "
                        + "с телом, которого труба не касается: добавляется отдельное тело).",
                        "new_body", "cut", "union")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма детали после операции, мм³. Для нового тела "
                        + "считается также само; для cut и union без него объём не сравнивается "
                        + "числом, и это названо в unverified_aspects." + DeclaredExpectationRule,
                        0d, 1e18d)))),
                WorkerCommands.PipeElement,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_remove_body", "Удалить выбранные тела детали",
                "Когда брать: нужно убрать из детали одно или несколько ЦЕЛЫХ тел, сохранив историю "
                + "модели. Это НЕ удаление признака: kompas_delete_feature убирает построение (и с ним "
                + "тело исчезает навсегда), а эта операция добавляет в дерево отдельный признак "
                + "«Удаление тела/поверхности»; построения, создавшие тело, остаются, и удаление этой "
                + "операции через kompas_delete_feature ВОЗВРАЩАЕТ тела с прежним объёмом (проверено "
                + "на v24 и v25). Маршрут: ISurfaceContainer.BodySurfaceRemovers.Add() -> "
                + "IBodySurfaceRemover.DeletingObjects -> Update() -> перестроение; интерфейсы "
                + "объявлены типизированным двойником установленного kAPI7.tlb, IDispatch не "
                + "используется. Версия v23 и новее; ниже и при непрочитанной версии — "
                + "CAPABILITY_UNAVAILABLE до вызова. ВХОД: body_refs — одна или несколько ссылок body: "
                + "из kompas_list_bodies ОДНОГО документа-детали; пустой набор, повтор, чужая или "
                + "устаревшая ссылка, ссылка не на тело и документ не детали отвергаются до изменения "
                + "модели. Удаление ВСЕХ тел отвергается до изменения модели: после него BodyCollection "
                + "пуст, но GetMainBody отдаёт пустое тело, и результат нельзя прочитать однозначно. "
                + "ЗАВИСИМЫЕ ПРИЗНАКИ: сервер осматривает ВСЕ признаки после признака-источника "
                + "каждого удаляемого тела и перечисляет кандидатов — признаки без собственного тела "
                + "(скругления, вырезы и т.п.), признаки с непрочитанным набором тел, а также признаки, "
                + "построенные на эскизах, лежащих НА ГРАНЯХ удаляемых тел. Признак, который своим "
                + "телом (ksFeature.BodyCollection) доказуемо принадлежит другому телу, исключается; для "
                + "признака без собственного тела принадлежность не прочитать, поэтому в перечень могут "
                + "попасть ЛИШНИЕ кандидаты — их снимает подтверждение. Это перечень по дереву, а не "
                + "доказанная граф-связь; достоверной обратной связи «кто зависит от тела» в API нет. "
                + "Без confirm_dependents=true при непустом перечне или непрочитанной связи вызов "
                + "отказывает DEPENDENT_FEATURES до изменения модели. "
                + "САМО УДАЛЕНИЕ НЕ ВЫЗЫВАЕТ ОШИБОК ПРИЗНАКОВ: замер показал, что скругление, "
                + "отверстие, эскиз на грани с признаком ДРУГОГО тела, результат булевой операции и "
                + "тело в массиве остаются в дереве, а остальные тела не меняются; но сервер "
                + "проверяет это чтением после вызова и новый отказ — не успех. УСПЕХ ДОКАЗЫВАЕТСЯ "
                + "ЧТЕНИЕМ, а не Update()=true: запрошенные тела отсутствуют, число тел уменьшилось "
                + "ровно на запрошенное, остальные тела сохранили объём, габарит, число граней и "
                + "рёбер, новых ошибок у прежних признаков нет. Ответ называет удалённые тела "
                + "(объём, габарит, грани, рёбра), оставшиеся тела с НОВЫМИ ссылками, feature_ref "
                + "операции и признаки с ошибкой. Если исчезло другое тело или изменилось "
                + "незаданное — отказ GEOMETRY_FAILED со снимком (details.failure_snapshot), "
                + "feature_ref, partial_effects=true и ревизией; то же при сбое COM после Add(). "
                + "КОМПАС v24: сама операция удаления сообщает object_error=54 при valid=true и "
                + "применённом результате (на v25 — 0); это ошибка самой операции, а не прежних "
                + "признаков, и она названа в ответе. ТЕЛО — РЕЗУЛЬТАТ БУЛЕВОЙ ОПЕРАЦИИ: "
                + "DeletingObjects после перестроения отдаёт ссылку его БАЗОВОГО тела, а не "
                + "результата (измерено на v24 и v25). Если состав тел доказан чтением (число, "
                + "отсутствие заданных, сохранность остальных), расхождение только номера ссылки — не "
                + "отказ: оно названо в verification.unverified_aspects как operation_set_renumbered, "
                + "а проверка operation_set_read_back имеет passed=false. Другое число объектов "
                + "набора или недоказанный состав — по-прежнему отказ. ЧТЕНИЕ: kompas_get_feature, семейство "
                + "remove_body, поля remove_body.body_count и remove_body.body_references — сколько "
                + "тел удаляет операция и какие (IBody7.Reference). ПРАВКА: kompas_update_feature "
                + "с family=remove_body, body_refs (новый набор целиком) и confirm_dependents; набор "
                + "заменяется, ранее удалённые тела, которых в новом наборе нет, возвращаются, новые "
                + "удаляются. Уже удалённое тело в новый набор включить НЕЛЬЗЯ: после удаления его "
                + "body:-ссылка устаревает. Чтобы удалить ещё одно тело, вызовите kompas_remove_body "
                + "отдельной операцией, указав в body_refs только это тело из оставшихся (проверено на "
                + "v24 и v25). Удаление операции "
                + "— kompas_delete_feature. Поверхности, сборки, импортированные компоненты и "
                + "удаление компонента в инструмент не входят.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("body_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Тела одного документа-детали из kompas_list_bodies (body:-ссылки). "
                        + "Одно или несколько; повтор, пустая строка, чужая и устаревшая ссылка "
                        + "отвергаются до изменения модели.",
                        1, 64)),
                    ("confirm_dependents", Sch.Nullable(Sch.Bool(
                        "Согласие удалить тела при наличии названных зависимых признаков или когда "
                        + "перечень связей построить не удалось. По умолчанию false: вызов "
                        + "отказывает DEPENDENT_FEATURES с перечнем, а модель не меняется. Перечень — "
                        + "кандидаты по дереву, в нём возможны лишние признаки без собственного тела; "
                        + "подтверждение — согласие с кандидатами, а не подтверждение полного графа.",
                        false)))),
                WorkerCommands.RemoveBody,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_chamfer", "Фаска",
                "Фаска по явным edge_ref из kompas_read_topology (рёбра конечного тела, а не элементы построения). Два " +
                "способа: two_distances - двумя катетами, distance_angle - расстоянием и углом в ГРАДУСАХ. Успехом " +
                "считается не факт записи: катеты и сторона перечитываются с созданного признака, число граней " +
                "обязано вырасти ровно на число рёбер, а НОВАЯ ГРАНЬ обязана отсекать обе грани, смежные с " +
                "запрошенным ребром, на заданные катеты. Перенос на другое ребро - отказ GEOMETRY_FAILED " +
                "(details.code = chamfer_on_other_edge): объёмом он неразличим на теле с равнозначными углами. " +
                "Знак изменения объёма не утверждается: на ВЫПУКЛОМ ребре фаска материал снимает, на ВХОДЯЩЕМ - " +
                "добавляет. direction меняет, какой катет ложится на какую грань; при равных катетах это " +
                "неразличимо. Способ distance_angle создаётся отдельным маршрутом, который строится не во всяком " +
                "сеансе: если он недоступен, вызов отказывает кодом CAPABILITY_UNAVAILABLE и ничего не создаёт, а " +
                "не подменяется двумя катетами.",
                Sch.Props(
                    ("edge_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Рёбра, полученные kompas_read_topology. Позиции в коллекции не принимаются - они не являются постоянными " +
                        "идентификаторами.",
                        1, 64)),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mode", Sch.Enum(
                        "two_distances - двумя катетами; distance_angle - расстоянием и углом, угол в градусах. Способ " +
                        "distance_angle создаётся отдельным маршрутом, который строится не во всяком сеансе: если он " +
                        "недоступен, вызов отказывает CAPABILITY_UNAVAILABLE и ничего не создаёт.",
                        "two_distances", "distance_angle")),
                    ("distance1_mm", Sch.PositiveMm("Первый катет",
                        "При mode=distance_angle это РАССТОЯНИЕ, а не катет.")),
                    ("distance2_mm", Sch.Nullable(Sch.PositiveMm(
                        "Второй катет",
                        "Обязателен при mode=two_distances, запрещён при mode=distance_angle. " +
                        "Для фаски под 45° задайте его равным distance1_mm."))),
                    ("angle_deg", Sch.Nullable(Sch.Num(
                        "Угол фаски в ГРАДУСАХ, только строго между 0 и 90. Обязателен при mode=distance_angle, запрещён при " +
                        "mode=two_distances.",
                        0d, 90d))),
                    ("direction", Sch.Nullable(Sch.Bool(
                        "Сторона фаски. При неравных катетах меняет, какой катет ложится на какую из двух граней; объём при этом " +
                        "не различается, поэтому по объёму сторона не проверяется. Без поля - false.", false))),
                    ("expected_volume_delta_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание изменения объёма как «до − после»: N·(d₁·d₂/2)·L для N параллельных выпуклых " +
                        "рёбер длиной L. Знак несёт сторона угла: на ВЫПУКЛОМ ребре фаска материал снимает " +
                        "(ожидание положительно), на ВХОДЯЩЕМ добавляет (то же выражение со знаком минус). С ним " +
                        "проверка численная, без него - только изменение объёма." + VolumeDeltaSignRule
                        + DeclaredExpectationRule,
                        -1e18d, 1e18d)))),
                WorkerCommands.Chamfer,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_hole", "Родное отверстие",
                                "Родное отверстие на явной опорной грани face_ref из kompas_read_topology. Шесть режимов, все - " +
                "маршрутом API7 того же сеанса: в API5 параметров режима не существует (типа ksHoleDefinition в " +
                "обёртке нет), режимные числа живут на HoleParameters, приведённом к интерфейсу СВОЕГО режима. " +
                "blind_flat - глухое с плоским дном: ksDTValue плюс ksEFFlat. blind_sphere - глухое со " +
                "СФЕРИЧЕСКИМ дном (ksEFSphere): снятое равно π·r²·h плюс ⅔·π·r³, потому что глубина считается до " +
                "конца цилиндра, а полусфера добавляется сверх неё. through_conic - конус насквозь по углу при " +
                "вершине: ksHTConic плюс ksCNAngle, записанное число - ПОЛНЫЙ угол, диаметр на опорной грани " +
                "производен от угла и толщины (diameter_mm лежит на противоположной грани, см. описание " +
                "conic_angle_deg); способ «по диаметру» не выставляется, потому что он читает угол как 0 и " +
                "снимает цилиндр. " +
                "through_counterbore - цековка: пилот " +
                "насквозь плюс КОЛЬЦЕВАЯ выточка π/4·(D²−d²)·h. through_countersink - зенковка: пилот насквозь плюс " +
                "конус; снятое сверх пилота равно π·h/3·(rM² + rP·rM − 2·rP²), где h - глубина, которую вернул САМ " +
                "объект, rM - радиус устья, rP - радиус пилота. Глубина зенковки ПРОИЗВОДНА и записью не " +
                "управляется: объект возвращает (rM − rP)/tan(угол/2), поэтому глубина публикуется как " +
                "countersink_depth_read_back_mm. through_counterdrill - выточка с зенковкой: ksHTCounterdrill, " +
                "пилот насквозь, кольцо выточки, затем КОНУС ОТ ДНА выточки до пилота; снятое равно " +
                "π·r²·h_плиты + π·(R²−r²)·h_выточки + усечённый конус минус цилиндр пилота в его высоте " +
                "(R − r)/tan(угол/2). У этого режима ОДИН диаметр на выточку и зенковку, поэтому " +
                "countersink_diameter_mm для него запрещён. Позиция задаётся парой offset_x_mm/offset_y_mm - это " +
                "АБСОЛЮТНЫЕ координаты на плоскости опорной грани (маршрут Point3DParamSurface + " +
                "OffsetType=ksOffsetByCoords), а не смещение от центра грани; без пары отверстие встаёт в центр " +
                "опорной грани. AssociationVertex и DirectionObject дают DISP_E_TYPEMISMATCH, эскиз со смещённой " +
                "окружностью до " +
                "API7 не доезжает, DepthVertex/DepthFace читаются как null. Если мост API7 недоступен, вызов " +
                "отказывает CAPABILITY_UNAVAILABLE и ничего не создаёт. Успех - не Update(): параметры " +
                "перечитываются с созданного признака, граней обязано стать больше, объём - уменьшиться, а при " +
                "заданном ожидании он сверяется числом. Признак, оставшийся в дереве с ошибкой ядра (object_error), " +
                "отвергается GEOMETRY_FAILED, неизменившееся тело - NO_GEOMETRY_CHANGE, а неизменившееся тело на " +
                "состоянии, где модель ещё не остановилась, - VERIFICATION_FAILED (hole_effect_unsettled): " +
                "«ничего не изменилось» утверждается только после того, как контрольные перестроения перестали " +
                "двигать модель. В details всех трёх отказов приходят объём и грани до и после, объём сразу после " +
                "собственного перестроения операции и объёмы после каждого контрольного (rebuild_readings_mm3), " +
                "object_error и признак в дереве; feature_ref - для kompas_delete_feature.",
                Sch.Props(
                    ("face_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mode", Sch.Enum(
                        "blind_flat — глухое с плоским дном; blind_sphere — глухое со СФЕРИЧЕСКИМ дном; " +
                        "through_counterbore — цековка (пилот насквозь + кольцевая выточка); " +
                        "through_countersink — зенковка (пилот насквозь + конус); through_conic — конус " +
                        "насквозь по углу при вершине; through_counterdrill — выточка с зенковкой " +
                        "(пилот насквозь + кольцо выточки + конус от её дна).",
                        "blind_flat", "blind_sphere", "through_counterbore", "through_countersink",
                        "through_conic", "through_counterdrill")),
                    ("diameter_mm", Sch.PositiveMm(
                        "Диаметр отверстия",
                        "У цековки и зенковки это диаметр ПИЛОТА, а не выточки и не устья.")),
                    ("depth_mm", Sch.Nullable(Sch.PositiveMm(
                        "Глубина",
                        "Обязательна при mode=blind_flat и blind_sphere, запрещена при сквозных режимах: " +
                        "сквозное отверстие числа глубины не принимает."))),
                    ("counterbore_diameter_mm", Sch.Nullable(Sch.PositiveMm(
                        "Диаметр выточки",
                        "Для mode=through_counterbore и through_counterdrill, где обязателен. Обязан быть "
                        + "БОЛЬШЕ диаметра пилота: выточка уже пилота не снимает материал. У "
                        + "through_counterdrill это ЕДИНСТВЕННЫЙ диаметр режима — он же диаметр зенковки."))),
                    ("counterbore_depth_mm", Sch.Nullable(Sch.PositiveMm(
                        "Глубина выточки",
                        "Для mode=through_counterbore и through_counterdrill, где обязательна."))),
                    ("countersink_diameter_mm", Sch.Nullable(Sch.PositiveMm(
                        "Диаметр УСТЬЯ зенковки",
                        "Только для mode=through_countersink. Обязателен там и должен быть больше "
                        + "диаметра пилота. Для mode=through_counterdrill ЗАПРЕЩЁН: у того режима один "
                        + "диаметр на выточку и зенковку — counterbore_diameter_mm."))),
                    ("countersink_angle_deg", Sch.Nullable(Sch.Num(
                        "Угол зенковки в ГРАДУСАХ, строго между 0 и 180 — для mode=through_countersink и " +
                        "through_counterdrill, где обязателен. Измерялись 60, 90 и 120 (M.3). " +
                        "Глубина при способе «диаметр + угол» ПРОИЗВОДНА: объект возвращает " +
                        "(rM − rP)/tan(угол/2), где rM — радиус устья, rP — радиус пилота, а " +
                        "запись глубины не действует (запись 2, 4 и 6 даёт один и тот же снятый " +
                        "материал). Серия N.2 развела устье при неизменных пилоте и угле: " +
                        "Ø14/16/18/20/24 → h = 2/3/4/5/7.",
                        0d, 180d))),
                    ("conic_angle_deg", Sch.Nullable(Sch.Num(
                        "Угол конуса при вершине для mode=through_conic, градусы, строго между 0 и 180. Это " +
                        "ПОЛНЫЙ угол: записанные 30° снимают усечённый конус с полууглом 15°. diameter_mm " +
                        "задаёт диаметр конуса на грани, ПРОТИВОПОЛОЖНОЙ опорной, а на опорной грани диаметр " +
                        "ПРОИЗВОДЕН: diameter_mm + 2·h·tan(угол/2), где h - толщина тела (измерено: плита " +
                        "60x40x10, опорная грань z=10, diameter_mm=12, угол 30° -> 17,358983848622454 на " +
                        "опорной и 12 на противоположной). Сторону конуса документированный параметр не " +
                        "задаёт: способ ksCNDiameter («по диаметру верхнего основания») не принимает угол, " +
                        "поэтому угол - единственный вход, а диаметр на опорной грани не задаётся. " +
                        "Производный диаметр опорной грани читается у признака: kompas_get_feature, поле " +
                        "conic_diameter_mm (в ответе создания его нет).",
                        0.0000001d, 180d))),
                    ("offset_x_mm", Sch.Nullable(Sch.Num(
                                                "Координата X центра отверстия на опорной грани, мм. Задаётся ВМЕСТЕ с offset_y_mm: одна " +
                        "координата без второй оставила бы другую на догадку сервера. Пара задаёт АБСОЛЮТНЫЕ " +
                        "координаты на плоскости опорной грани (Point3DParamSurface, OffsetType=ksOffsetByCoords - " +
                        "по координатам на плоскости), а НЕ смещение от центра грани; координата вне тела даёт отказ " +
                        "object_error=32. Без пары отверстие встаёт в ЦЕНТР опорной грани, а не в начало её " +
                        "координат. Смещения заданы в кадре ОПОРНОЙ ГРАНИ, а прочитанная ось - в координатах детали; " +
                        "сверить их можно только когда кадр грани совпадает с кадром детали (грань перпендикулярна оси " +
                        "Z). Для остальных граней проверка position_applied не выдаётся, причина - " +
                        "position_check_frame_unavailable в unverified_aspects. Ось читается с грани ВХОДА: у прочих " +
                        "режимов это цилиндр запрошенного диаметра, у through_conic цилиндра входа нет, и ось читается " +
                        "с конической грани (ksConeParam, ksplacement; измеренный радиус конуса с диаметром входа не " +
                        "сверяется). Центр оси публикуется в center_mm, " +
                        "когда ось диаметра найдена на теле; если оси нет, поле пусто, и отметка об этом не утверждает " +
                        "прочитанный центр.",
                        -1e6d, 1e6d))),
                    ("offset_y_mm", Sch.Nullable(Sch.Num(
                        "Координата Y центра отверстия на опорной грани, мм. Задаётся ВМЕСТЕ с offset_x_mm; обе - " +
                        "абсолютные координаты на плоскости опорной грани, а не смещения от её центра.",
                        -1e6d, 1e6d))),
                    ("expected_volume_delta_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание уменьшения объёма: π·r²·h для глухого; " +
                        "π·r²·h + ⅔·π·r³ для глухого со сферическим дном; усечённый конус по " +
                        "прочитанному диаметру и полууглу для through_conic; " +
                        "π·r²·h + π/4·(D²−d²)·h_выточки для цековки; " +
                        "π·r²·h + π·h_факт/3·(rM² + rP·rM − 2·rP²) для зенковки, причём h_факт — " +
                        "глубина, которую ВЕРНУЛ объект, а не запрошенная; " +
                        "π·r²·h_плиты + π·(R²−r²)·h_выточки + усечённый конус минус цилиндр пилота в " +
                        "его высоте для through_counterdrill. С ним проверка " +
                        "численная, без него — только направление изменения. " +
                        "ОСЬ ОБЯЗАНА ЛЕЖАТЬ НА ЗАПРОШЕННОЙ ГРАНИ: если найденная цилиндрическая " +
                        "грань запрошенного диаметра не перпендикулярна её нормали либо её цилиндр " +
                        "не пересекает её плоскость — отказ GEOMETRY_FAILED " +
                        "(details.code = hole_on_other_face) со ссылкой на оставшийся признак. " +
                        "Проверка положения (center_mm) этим не заменяется: она про точку, эта — " +
                        "про грань." + VolumeDeltaSignRule + DeclaredExpectationRule,
                        0d, 1e18d)))),
                WorkerCommands.Hole,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_rotated", "Вращение",
                                "Признак вращения: плоский замкнутый эскиз-профиль разворачивается вокруг явной оси. Если маршрут " +
                "вращения недоступен, вызов отказывает CAPABILITY_UNAVAILABLE и ничего не создаёт. operation=base - " +
                "первое тело, boss - приклейка к существующему, cut - вырезание; действие задаёт вид операции, " +
                "клиент его не переопределяет. БОБЫШКА СРАЩИВАЕТСЯ: прирост равен ОБЪЁМУ ТЕЛА МИНУС ПЕРЕСЕЧЕНИЕ, " +
                "тел остаётся одно. ПРОФИЛЬ задаётся sketch_ref и берётся из ПЛОСКОГО замкнутого эскиза. ОСЬ " +
                "ОБЯЗАТЕЛЬНА и задаётся двумя точками axis_point1_mm/axis_point2_mm: без оси вращение не строится, " +
                "точки обязаны различаться. УГОЛ УПРАВЛЯЕТ РАЗВЁРТКОЙ ДО 360 У ВСЕХ ТРЁХ ВИДОВ. base: полный оборот " +
                "- ОДИН вызов с angle_deg=360, отказ начинается только выше 360. cut: полный оборот выражается " +
                "только на заготовке, вмещающей инструмент ЦЕЛИКОМ: развёртка СИММЕТРИЧНА плоскости эскиза, поэтому " +
                "на плите, выдавленной в одну сторону, 180, 270 и 360 снимают одно и то же. direction=reverse " +
                "отвергается CAPABILITY_UNAVAILABLE. Доступны normal, both и middle_plane, причём сектор двигает " +
                "ТОЛЬКО middle_plane, и различается это ГАБАРИТОМ на НЕПОЛНОМ обороте (на полном тело " +
                "осесимметрично). СТОРОНУ СЕКТОРА ЗАДАЁТ ТОЛЬКО direction: порядок точек оси её не меняет " +
                "(измерено на v24 и v25 при 90 градусах). ДВА ГАБАРИТА В ОТВЕТЕ: bounds_mm — габарит, который " +
                "ядро отдаёт по ksPart.GetMainBody; ИЗМЕРЕНО, что на детали из нескольких тел это габарит " +
                "ВСЕГО документа (объединение тел), а не отдельного тела, и сторону сектора он не покажет. " +
                "new_body_bounds_mm - габарит НОВОГО тела (base) или " +
                "единственного тронутого (boss, cut). В детали из нескольких тел это разные величины, и сторону " +
                "сектора надо сравнивать по new_body_bounds_mm. Тонкая стенка (thin_wall_mm) отвергается " +
                "CAPABILITY_UNAVAILABLE: вращение тонкостенным не проверено. target_body_ref ПРИНИМАЕТСЯ и проверяется " +
                "ПОСЛЕ операции: назначить цель нельзя (селектора тела нет), ядро относит операцию к ПЕРЕСЕКАЕМОМУ телу " +
                "и трогает РОВНО одно; несовпадение или лишнее тронутое тело - GEOMETRY_FAILED с partial_effects. " +
                "Неизвестная ссылка отвергается до мутации. Коллекция тел после операции ПЕРЕУПОРЯДОЧИВАЕТСЯ, поэтому " +
                "тела сопоставляются по объёму и габариту, а не по индексу. УСПЕХ - не факт записи: параметры " +
                "перечитываются с созданного признака, обязана появиться поверхность вращения (цилиндрическая грань " +
                "читается вместе с габаритом: объём не отличает цилиндр от плиты того же объёма), знак изменения " +
                "объёма сверяется с видом операции. При expected_volume_mm3 проверка численная, без него - только " +
                "форма и знак. Признак переживает save → close → reopen: kompas_get_feature читает угол, " +
                "направление, состояние оси и вид операции, kompas_update_feature правит угол и направление.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("operation", Sch.Enum(
                        "Вид операции вращения. base - первое тело; boss - приклейка к существующему телу (тел остаётся " +
                        "одно, прирост равен объёму тела минус пересечение); cut - вырезание. Действие выбирается видом " +
                        "операции и клиентом не переопределяется.",
                        "base", "boss", "cut")),
                    ("angle_deg", Sch.Num(
                        "Угол развёртки в ГРАДУСАХ, строго больше 0 и не больше 360. Полный оборот (360) ВЫРАЖАЕТСЯ одним " +
                        "вызовом и даёт полный цилиндр у всех трёх видов операции. Значение больше 360 отвергается " +
                        "INVALID_ARGUMENT.",
                        0d, 360d)),
                    ("axis_point1_mm", Sch.Vec3(
                        "Первая точка оси вращения в координатах МОДЕЛИ, мм. Ось строится в этой же детали как вспомогательная " +
                        "геометрия по двум точкам. Ось обязательна: без неё вращение не строится вовсе. Точки обязаны " +
                        "различаться: вырожденная ось не задаёт развёртки.")),
                    ("axis_point2_mm", Sch.Vec3(
                        "Вторая точка оси вращения в координатах МОДЕЛИ, мм. Ось строится в этой же детали как вспомогательная " +
                        "геометрия по двум точкам. Ось обязательна: без неё вращение не строится вовсе. Точки обязаны " +
                        "различаться: вырожденная ось не задаёт развёртки. ПОРЯДОК ТОЧЕК НЕ ЗАДАЁТ СТОРОНУ СЕКТОРА " +
                        "(измерено на v24 и v25: при angle_deg=90 те же точки в обратном порядке дали тот же объём и тот же " +
                        "габарит нового тела), поэтому вызов с переставленными точками не строит сектор с другой стороны.")),
                    ("direction", Sch.Nullable(Sch.Enum(
                        "Сторона развёртки относительно оси. normal - по умолчанию; both - сектор по обе стороны от оси; " +
                        "middle_plane - единственное направление, которое ДВИГАЕТ сектор. reverse ОТВЕРГАЕТСЯ " +
                        "CAPABILITY_UNAVAILABLE: при нём признак не строится вовсе.",
                        "normal", "reverse", "both", "middle_plane"))),
                    ("thin_wall_mm", Sch.Nullable(Sch.PositiveMm(
                        "Толщина тонкой стенки вращения",
                        "НЕ поддержана: вращение проверено только на СПЛОШНОМ теле. Любое значение отвергается " +
                        "CAPABILITY_UNAVAILABLE."))),
                    ("target_body_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Ссылка на тело, которое операция обязана изменить. Целевое тело вращению НАЗНАЧИТЬ нельзя: селектора " +
                        "тела у вращения нет. Поэтому ссылка проверяется ПОСЛЕ операции по поимённым снимкам тел: ядро относит " +
                        "операцию к ПЕРЕСЕКАЕМОМУ телу, а не к первому в коллекции, и трогает ровно одно тело; если изменилось не " +
                        "объявленное тело или тронуто ещё какое-то, вызов отвечает GEOMETRY_FAILED с partial_effects, а не " +
                        "согласием.")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание ОБЪЁМА детали после операции, мм³. Для полного сектора r²/2·(α − sin α)·h при α в " +
                        "радианах и оси, смещённой от центра; полуоборот цилиндра даёт π·r²·h/2, четверть - π·r²·h/4. С ним " +
                        "проверка численная, без него - только форма и знак изменения." + DeclaredExpectationRule,
                        0d, 1e18d)))),
                WorkerCommands.Rotated,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_sweep", "Элемент по траектории",
                                "Кинематическая операция: новое тело по одному замкнутому профилю и непрерывной плоской траектории " +
                "(SM-04, профиль mechanical-core-v1). Маршрут - API5 o3d_baseEvolution=45 → " +
                "ksBaseEvolutionDefinition. Интерфейс ОБЪЯВЛЕН УСТАРЕВШИМ в самой справке («Рекомендуется " +
                "использовать вместо него интерфейс ksBossLoftDefinition»); рекомендованный приклеенный маршрут " +
                "o3d_bossEvolution=46 измерен отдельно и строит ТО ЖЕ тело на тех же различающих эталонах. Базовый " +
                "тип выбран потому, что обязанные строки описаны как базовые. РЕЖИМ ОРИЕНТАЦИИ задаётся shift_mode " +
                "по документированным значениям ksbaseevolutiondefinition_sketchshifttype.html: parallel = 0, " +
                "keep_angle = 1, orthogonal = 2 (они же получены измерением). На ПРЯМОЙ траектории parallel и " +
                "orthogonal дают одно тело; различающая постановка - только дуга, поэтому приёмка режима обязана " +
                "стоять на ДУГЕ, а не на отрезке. ДОКУМЕНТИРОВАННЫЕ ОГРАНИЧЕНИЯ ПЕРЕНЕСЕНЫ В КОНТРАКТ: " +
                "ортогональный режим «только для объекта-сечения, недоступно при вырезании телом», и касательная " +
                "траектории не должна быть параллельна плоскости сечения (aw2303904.html). УСПЕХОМ СЧИТАЕТСЯ НЕ " +
                "Create(): после построения перечитывается GetPathLength(1) - метод работает только на построенной " +
                "операции, - объём обязан вырасти, а ЧИСЛО ТЕЛ КЛАССИФИЦИРУЕТСЯ: тела сохранены, слились или " +
                "появилось новое тело - все три успех, класс назван в observed проверки body_set_outcome. " +
                "Тонкая стенка выразима только через " +
                "API5 SetThinParam: в API7 IEvolution члена ThinParam нет вовсе (OQ-A4) - названная граница. ЧЕГО " +
                "ИНСТРУМЕНТ НЕ ДЕЛАЕТ И ГОВОРИТ ПРЯМО: тело-инструмент вырезания по траектории не задаётся (OQ-A2), " +
                "форма сечения по законам не задаётся (OQ-A3), разрыв траектории не «залечивается» - непрерывность " +
                "обязан проверять вызывающий до построения.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("path_ref", Sch.Ref("#/$defs/reference")),
                    ("shift_mode", Sch.Nullable(Sch.Enum(
                        "Тип движения сечения по траектории: parallel — параллельно самому себе (0); " +
                        "keep_angle — сохраняет исходный угол с направляющей (1); orthogonal — " +
                        "ортогонально направляющей (2). Значения документированы страницей " +
                        "ksbaseevolutiondefinition_sketchshifttype.html. Без поля — orthogonal. На " +
                        "прямой траектории parallel и orthogonal неразличимы; различать их нужно на дуге.",
                        "parallel", "keep_angle", "orthogonal"))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                                                "Аналитическое ожидание объёма детали после операции, мм³. Для прямой траектории и " +
                        "постоянного профиля это S × L. С ним проверка численная, без него — только число тел и " +
                        "направление изменения." + DeclaredExpectationRule,
                        0d, 1e18d))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.Sweep,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_loft", "Элемент по сечениям",
                "Новое тело по двум и более сечениям; порядок массива - порядок соединения. " +
                "ЦЕПОЧКИ СООТВЕТСТВИЯ СЕЧЕНИЙ задаются параметром couplings, и явное соответствие " +
                "ЗАМЕЩАЕТ автоматическое: цепочка со смещениями 0 / 0 даёт то же тело, что и без " +
                "цепочки, а смещение точки сечения тело меняет. Наружу выходит СМЕЩЕНИЕ вдоль контура " +
                "(PositionOffset, мм), а не координаты точки: поданная точка проецируется на контур и " +
                "читается обратно в локальных координатах эскиза. Элемент создаётся ПРИКЛЕЕННЫМ типом: " +
                "базового типа документированный маршрут не предлагает. " +
                "ОБЪЁМ СЧИТАЕТСЯ ПО ФОРМУЛЕ УСЕЧЁННОЙ ПИРАМИДЫ V = h/3·(A₁ + A₂ + √(A₁A₂)), а не " +
                "«средней площадью × высота» - это важно для expected_volume_mm3. " +
                "ПОРЯДОК СЕЧЕНИЙ ОБЪЁМ НЕ РАЗЛИЧАЕТ при концентрических параллельных сечениях, " +
                "поэтому «порядок соблюдён» доказывается различающей постановкой - разной формой, " +
                "поворотом сечений или габаритом; без неё это названо в unverified_aspects, а не " +
                "выдано за проверенное. " +
                "ПАРАЛЛЕЛЬНОСТЬ ПЛОСКОСТЕЙ СЕЧЕНИЙ проверяет вызывающая сторона: сам loft её не " +
                "требует и не запрещает, поэтому отказ на непараллельные плоскости приходит " +
                "именованным кодом. " +
                "Границы, названные прямо: все сечения плоские; все замкнуты ИЛИ все разомкнуты; " +
                "первое и последнее может быть точкой эскиза при замкнутых остальных. Тонкая стенка " +
                "не выражается. Условия на концах, направляющие кривые, ось и купол не " +
                "поддерживаются: способ построения у крайних сечений принимается только auto, и " +
                "by_object в наборе нет (документированной постановки направляющего объекта нет), " +
                "неподдержанное значение отвергается до COM, а не приводится к auto молча. " +
                "ОДИН КОНТУР НА СЕЧЕНИЕ: справка числа контуров не ограничивает, но ядро на сечении " +
                "из двух вложенных контуров отвечает кодом 54 («Невозможно выполнить операцию»). " +
                "Измерено: тот же вход с одноконтурными сечениями строится, то есть сечения " +
                "передаются верно, а отказ приходит от ядра. Для кольцевого профиля стройте тело и " +
                "полость отдельными операциями. " +
                "ЧИСЛО ТЕЛ КЛАССИФИЦИРУЕТСЯ, а не только сравнивается: результат приклейки - " +
                "«тела сохранены», «тела слились при приклейке» (тел стало МЕНЬШЕ, объём вырос) или " +
                "«появилось новое тело»; все три - успех, и класс назван в observed проверки " +
                "body_set_outcome. Если объём не вырос, класс - «признак до тела не дошёл»: проверка " +
                "не пройдена и в warnings приходит причина. Слитая деталь - допустимый результат " +
                "ядра, а не ошибка вызова.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("section_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Сечения В ПОРЯДКЕ соединения: эскизы, контуры, пространственные кривые или " +
                        "грани. Не менее двух: по одному сечению тело не строится. Порядок массива и " +
                        "есть порядок соединения, и сервер его не переупорядочивает.",
                        2, 64)),
                    ("building", Sch.Nullable(Sch.Enum(
                        "Способ построения у крайних сечений. Принимается только auto: это единственный " +
                        "режим, измеренный на этом маршруте. by_object («по объекту») не объявляется " +
                        "вовсе: справка называет свойство ILoft.BuildingObject одной строкой и не " +
                        "описывает ни тип направляющего объекта, ни постановку, поэтому принимать его " +
                        "значило бы угадывать. by_normal и cupola на этом маршруте тоже не измерены — " +
                        "их значения из набора убраны, чтобы схема не обещала того, что исполнитель " +
                        "отвергает. Без поля - auto.",
                        "auto"))),
                    ("closed", Sch.Nullable(Sch.Bool(
                        "Замкнуть траекторию соединения сечений. Это НЕ «замкнутая оболочка»: " +
                        "замыкается траектория, а не тело. Без поля - false.",
                        false))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма детали после операции, мм³, по формуле " +
                        "усечённой пирамиды V = h/3·(A₁ + A₂ + √(A₁A₂)). С ним проверка численная, " +
                        "без него - только число тел и изменение объёма." + DeclaredExpectationRule,
                        0d, 1e18d))),
                    ("couplings", Sch.Nullable(Sch.Described(
                        (JsonObject)CouplingsSchema.DeepClone(),
                        "Цепочки соответствия сечений. " +
                        (string)CouplingsSchema["description"]!))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.Loft,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_shell", "Оболочка",
                                "Оболочка постоянной толщины с удалением выбранных граней (SM-13). Маршрут - API5 " +
                "o3d_shellOperation=43 → ksShellDefinition. ПУСТОЙ СПИСОК ГРАНЕЙ НЕ ДАЁТ ЗАМКНУТОЙ ОБОЛОЧКИ, И ЭТО " +
                "ИЗМЕРЕНО НА ОБОИХ API: Update() = True означает «принято», а неизменное число граней - «не " +
                "применено». Поэтому пустой список отвергается до COM именованным отказом, а не выдаётся за " +
                "замкнутую оболочку. НАПРАВЛЕНИЕ СТЕНКИ ЗАДАЁТСЯ ЗНАЧЕНИЕМ, И СООТВЕТСТВИЕ ПОДТВЕРЖДЕНО ДВАЖДЫ - " +
                "документацией (ksshelldefinition_thintype.html: «TRUE - внутрь, FALSE - наружу») и измерением на " +
                "обоих API: сторона различается ОБЪЁМОМ, а не текстом ответа, а толщина проверяется вторым числом. " +
                "tangent_faces ОБЪЯВЛЕН В КОНТРАКТЕ, НО true ОТВЕРГАЕТСЯ: у API5 ksShellDefinition члена " +
                "«касательные грани» нет вовсе, а маршрут инструмента - API5; false принимается. Так параметр виден " +
                "вызывающему, и ни один вызов не получает успех за работу, которой не было. Разные толщины " +
                "отдельных граней вне выпуска (SM-13.shell.mode_variable_thickness, explicitly_out_of_scope); путь " +
                "получения IMultiThicknessGroupsManager остаётся открытым вопросом OQ-A13.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("face_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Грани, снимаемые перед образованием стенки — ссылки face: из " +
                        "kompas_read_topology. Список обязан быть НЕПУСТЫМ: пустой не даёт замкнутой " +
                        "оболочки (измерено на обоих API), и такой вызов отвергается до COM. Позиции " +
                        "в коллекции не принимаются — они не постоянные идентификаторы.",
                        1, 64)),
                    ("thickness_mm", Sch.PositiveMm("Толщина стенки")),
                    // The NAME of this field is a defect fix, not style: the command record
                    // (`ShellCommand`) carries `ThinDirection` (`thin_direction` on the wire). The Host
                    // passes arguments AS IS and the Worker binds by snake_case, so the former
                    // `direction` never reached the command, and `thin_direction` was FORBIDDEN.
                    // History: docs/decisions/host.md#thin-direction
                    ("thin_direction", Sch.Nullable(Sch.Enum(
                        "Направление формирования стенки: inward — материал внутрь (thinType = true, " +
                        "измерено 21632 при t = 2); outward — наружу (false, 24832). Соответствие " +
                        "подтверждено и документацией, и измерением на обоих API. Без поля — inward. " +
                        "ИМЯ ПОЛЯ совпадает с именем, которое связывает команда Worker " +
                        "(thin_direction), а не с прежним `direction`: прежнее имя до команды не " +
                        "доходило, и это измерено пробой scratch/b5-shell-direction.py.",
                        "inward", "outward"))),
                    ("tangent_faces", Sch.Nullable(Sch.Bool(
                        "Касательные грани — IShell.SetFaces(Faces, TangentFaces) в API7. Параметр " +
                        "объявлен, но маршрут этого инструмента — API5, где члена «касательные грани» " +
                        "нет вовсе: значение true отвергается именованным отказом, а не игнорируется " +
                        "молча. Принимается только false. Без поля — false.", false))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                                                "Аналитическое ожидание объёма детали после операции, мм³. С ним проверка численная, без " +
                        "него — только направление изменения и число граней. СНЯТА ОБЯЗАНА БЫТЬ ЗАПРОШЕННАЯ ГРАНЬ: " +
                        "если в её плоскости тело по-прежнему несёт грани суммарной площадью не меньше запрошенной " +
                        "— отказ GEOMETRY_FAILED (details.code = shell_face_not_removed) со ссылкой на оставшийся " +
                        "признак. Перенос на другую грань объёмом неразличим на теле с равнозначными гранями." +
                        DeclaredExpectationRule, 0d, 1e18d))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.Shell,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_rib", "Ребро жёсткости",
                "Ребро жёсткости по РАЗОМКНУТОЙ цепочке эскиза, толщина односторонняя или симметричная (SM-14). Маршрут - API5 " +
                "NewEntity(o3d_ribOperation=44) → ksRibDefinition. Маршрут API5, а не API7, потому что ТОЛЩИНА " +
                "есть только здесь: irib_propers.html перечисляет у IRib пять членов и толщины среди них нет, " +
                "толщина живёт в ksRibDefinition.SetThinParam. ПОЛОЖЕНИЕ РЕБРА СЧИТАЕТСЯ ОТ НАПРАВЛЕНИЯ КРИВОЙ, " +
                "И ЭТО ИЗМЕРЕНО: на одной и той же цепочке строит ровно одно значение side из четырёх, а то же " +
                "значение на цепочке, нарисованной в обратную сторону, отказывает. Принимаются только 0 и 1: " +
                "положения 2 up и 3 down (ортогонально эскизу) отвергаются именованным отказом, потому что не " +
                "строят ни на одной из двух измеренных геометрий, где 0 и 1 строят. Успех подтверждается " +
                "ЧИСЛАМИ - приростом объёма против площади контура × толщину " +
                "(допуск 1 %), габаритом ЦЕЛЕВОГО тела (ksBody.GetGabarit: растёт и не уменьшается; материал, " +
                "целиком лежащий ВНУТРИ тела многотельной детали, делает эту проверку неприменимой - она " +
                "названа в unverified_aspects), числом граней и чтением параметров обратно, а ЧИСЛО ТЕЛ " +
                "КЛАССИФИЦИРУЕТСЯ (тела сохранены или слились, класс в observed body_set_outcome); " +
                "подбирать значение под " +
                "геометрию сервер не будет, это была бы недокументированная эвристика. КОНТУР ПРОВЕРЯЕТСЯ ДО COM: " +
                "замкнутый, ветвящийся или распадающийся на несколько цепочек отвергается именованным отказом, " +
                "потому что ядро отвечает на такой эскиз SetSketch = false без причины. УКЛОН ДОБАВЛЯЕТ МАТЕРИАЛ " +
                "(измерено: 2400 мм³ при 0°, 2663.389 при 2°, 3059.881 при 5°), поэтому при ненулевом угле " +
                "ожидание по площади не применяется и это названо в unverified_aspects. ТЕЛО: у API5 ksRibDefinition " +
                "члена «тело» нет, поэтому body_ref пишется через API7 - IRib.Body (irib_body.html, " +
                "ksapi_irib_setbody.html) ДО Create(), и подтверждается ПО ТЕЛАМ: объём целевого тела вырос, " +
                "остальные не изменились. Без body_ref тело выбирает ядро, и это названо в unverified_aspects.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    // INVARIANT: the range stays 0..3 so 2/3 reach the handler and are refused by name; a
                    // maximum of 1 stops them at the schema and the refusal loses the field it names.
                    ("side", Sch.Described(
                        Sch.Int(
                            "Положение ребра — ksRibDefinition.side. Принимаются 0 left и 1 right: отсчёт идёт " +
                            "ОТ НАПРАВЛЕНИЯ КРИВОЙ, а не от осей мира — на цепочке слева направо строит 0, на " +
                            "той же цепочке справа налево 1. Значения 2 up и 3 down (ортогонально эскизу) " +
                            "ОТВЕРГАЮТСЯ именованным отказом: измерено, что они не строят ни на одной из двух " +
                            "геометрий, где 0 и 1 строят. Без поля — 0.",
                            0, 3, 0),
                        "Положение ребра относительно направления кривой (0 left, 1 right).")),
                    ("thickness_mm", Sch.PositiveMm("Толщина ребра")),
                    ("symmetric", Sch.Described(
                        Sch.Nullable(Sch.Bool(
                            "Симметричная толщина: материал с ОБЕИХ сторон плоскости эскиза " +
                            "SetThinParam(2, t, t), dtBoth. false — односторонняя, SetThinParam(0, t, 0), " +
                            "dtNormal. Измерено: при том же габарите симметричная даёт ровно вдвое больший " +
                            "прирост объёма, поэтому ожидание проверки удваивается. Без поля — false.")),
                        "Симметричная толщина ребра (dtBoth).")),
                    ("draft_angle_deg", Sch.Described(
                        Sch.Nullable(Sch.Num(
                            "Угол уклона граней ребра в ГРАДУСАХ — ksRibDefinition.angle. По модулю меньше 90. " +
                            "Уклон РАСШИРЯЕТ ребро, а не сужает его: 6-мм ребро площадью 400 мм² даёт 2400 мм³ " +
                            "при 0°, 2663.389 при 2° и 3059.881 при 5°. Без поля — 0.",
                            -90d, 90d)),
                        "Угол уклона ребра, градусы.")),
                    ("segment_index", Sch.Described(
                        Sch.Nullable(Sch.Int(
                            "Направляющий сегмент уклона — ksRibDefinition.index, с нуля: 0 — первый сегмент " +
                            "эскиза, 1, 2… — последующие (ksribdefinition_index.html). Без поля — 0.",
                            0, 4096)),
                        "Сегмент, задающий направление уклона.")),
                    ("body_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Тело, к которому приклеивается ребро. У API5 ksRibDefinition члена «тело» нет, поэтому " +
                        "ссылка пишется через API7 (IRib.Body, irib_body.html / ksapi_irib_setbody.html) ДО " +
                        "Create(). Подтверждение - по телам: объём ЦЕЛЕВОГО тела вырос, остальные не изменились; " +
                        "неприменённая запись - именованный отказ. Без поля тело выбирает ядро.")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.Rib,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_draft", "Уклон от основания",
                "Уклон плоских граней тела от основания (SM-12). Маршрут - API5 NewEntity(o3d_incline=42) → " +
                "ksInclineDefinition; основание - плоская грань тела ЛИБО плоскость, ровно одна форма. " +
                "СТОРОНА ЗАДАЁТСЯ ОТНОСИТЕЛЬНО ТЕЛА: outward добавляет материал, inward убирает. Собственный флаг " +
                "продукта direction отсчитывается от нормали ОБЪЕКТА ОСНОВАНИЯ, поэтому одно и то же значение на " +
                "плоскости и на грани даёт противоположный результат: адаптер вычисляет флаг из стороны и " +
                "ориентации основания, а не передаёт слово вызывающего, и умолчания у поля нет. УГОЛ - В ГРАДУСАХ, " +
                "0 < |angle_deg| < 90; это граница контракта (0° ничего не делает, 90° вырождает грань), а не " +
                "утверждение об API. НЕСКОЛЬКО ГРАНЕЙ С ОДНИМ УГЛОМ - ОДИН ПРИЗНАК, а не признак на каждую. " +
                "Create() = true при неизменном объёме - ОТКАЗ; исключение одно - основание посередине тела, где " +
                "клинья компенсируются по построению, и там подтверждает объявленный объём. Многотельный контекст " +
                "отвергается: профиль drafts-minimal-v1 однотельный.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("face_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Уклоняемые плоские грани ОДНОГО тела с одним углом: ссылки face: из " +
                        "kompas_read_topology. Список обязан быть НЕПУСТЫМ и без повторов; неплоская грань " +
                        "отвергается до COM, потому что её плоскость читается до мутации.",
                        1, 64)),
                    ("base_face_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Основание - плоская грань тела (ссылка face:). Взаимоисключающе с base_plane: обе " +
                        "формы сразу или ни одной - INVALID_ARGUMENT до COM.")),
                    ("base_plane", Sch.Described(
                        Sch.Nullable(PlaneSchema(
                            "Основание - плоскость в той же форме, что опора эскиза: base (xy/xz/yz, при " +
                            "необходимости со offset_mm) ЛИБО reference на плоскость вида plane. Плоскость, " +
                            "параллельная уклоняемой грани, отвергается ядром.")),
                        "Основание - плоскость. Взаимоисключающе с base_face_ref.")),
                    ("angle_deg", Sch.Num(
                        "Угол уклона в ГРАДУСАХ. Единица измерена: 10° на эталонном брусе даёт 382367.30 " +
                        "мм³ (inward) и 417632.70 (outward), радианный вариант дал бы 335163.92 и не " +
                        "совпал ни разу. Допустимо 0 < |angle_deg| < 90; 0, ±90, NaN и бесконечность " +
                        "отвергаются до COM.", -90d, 90d)),
                    ("direction", Sch.Enum(
                        "Сторона уклона ОТНОСИТЕЛЬНО ТЕЛА: outward - материал добавляется, inward - убирается. " +
                        "Обязательное поле, умолчания нет: собственное умолчание продукта на плоскости и на " +
                        "грани означает разное.",
                        "outward", "inward")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма детали после операции, мм³. С ним проверка численная, " +
                        "без него - только изменение объёма и число граней." + DeclaredExpectationRule,
                        0d, 1e18d))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.Draft,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_draft_from_edges", "Уклон от базовой линии",
                "Уклон граней от базовой линии (SM-12). Маршрут ТОЛЬКО API7: IDraftsFromEdges.Add → " +
                "IDraftFromEdges (BaseLine, DirectionObject, SideFace, Angle, Reverse) → Update; определения " +
                "этого типа в API5 нет, и маршрут API5 для него не пробуется. БАЗОВАЯ ЛИНИЯ - ребро или цепочка " +
                "рёбер: она задаёт начальную границу уклоняемой грани. НАПРАВЛЕНИЕ - плоскость (direction_plane) " +
                "либо ссылка на плоскую грань, прямолинейное ребро или ось (direction_ref); поверхность вращения " +
                "в профиль drafts-minimal-v1 не входит и отвергается CAPABILITY_UNAVAILABLE с названием причины. " +
                "СТОРОНА (side_face_ref) необязательна: без неё сторону выбирает система, и какую грань она взяла, " +
                "этим маршрутом не читается - это названо в unverified_aspects, а не выдано за известное. " +
                "reverse - смена направления; в ответе значение указано явно. Угол в градусах, как у kompas_draft.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("base_line_edge_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Рёбра базовой линии: одно ребро или цепочка. Ссылки edge: из kompas_read_topology. " +
                        "Список обязан быть НЕПУСТЫМ - пустая базовая линия отвергается до COM.",
                        1, 64)),
                    ("direction_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Направляющий объект по ссылке: плоская грань, прямолинейное ребро или ось. " +
                        "Взаимоисключающе с direction_plane.")),
                    ("direction_plane", Sch.Described(
                        Sch.Nullable(PlaneSchema(
                            "Направляющий объект - плоскость в форме опоры эскиза: base (xy/xz/yz со " +
                            "offset_mm) ЛИБО reference на плоскость вида plane.")),
                        "Направляющий объект - плоскость. Взаимоисключающе с direction_ref.")),
                    ("side_face_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Грань, задающая сторону уклона; обязана прилегать к базовой линии. Не задана - " +
                        "сторону выбирает система, и выбранная грань не читается.")),
                    ("angle_deg", Sch.Num(
                        "Угол уклона в ГРАДУСАХ; 0 < |angle_deg| < 90, как у kompas_draft. Отсчёт - от " +
                        "проекции направляющего объекта на плоскость сечения поверхности уклона.",
                        -90d, 90d)),
                    ("reverse", Sch.Nullable(Sch.Bool(
                        "Сменить направление (Reverse признака). Без поля - false; значение, которое " +
                        "применилось, называется в ответе.", false))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма детали после операции, мм³. С ним проверка численная, " +
                        "без него - только изменение объёма и число граней." + DeclaredExpectationRule,
                        0d, 1e18d))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.DraftFromEdges,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_create_thread", "Условное изображение резьбы",
                "Родное условное обозначение резьбы КОМПАС на цилиндре (SM-08). Маршрут ТОЛЬКО API7: " +
                "IBody7.Threads → IThreads.Add → IThread (BaseObject, InitialBorder, FinalBorder, Lenght, " +
                "AutoLenght, AutoDiameter, LeftThread) → Update; диаметр и шаг пишутся в ДОПОЛНИТЕЛЬНЫЙ " +
                "интерфейс IThreadsParameters. ЭТО ОБОЗНАЧЕНИЕ, А НЕ ГЕОМЕТРИЯ: винтовая поверхность не " +
                "строится, объём тела НЕ меняется - неизменный объём здесь ожидаемый исход, а не отказ. " +
                "БАЗА - ровно одна форма: edge_ref (круговое ребро цилиндра) или face_ref (цилиндрическая " +
                "грань); при грани начальная и конечная границы ОБЯЗАТЕЛЬНЫ, при ребре необязательны. " +
                "ВНЕШНЯЯ/ВНУТРЕННЯЯ читается из модели и входом не принимается: продукт выводит тип из " +
                "базового объекта. ДИАМЕТР и ДЛИНА - значение ЛИБО авто-флаг, не оба; автоопределение длины " +
                "требует обеих границ. ШАГ обязателен: профиль не подбирает его по стандарту. ВИД БАЗЫ в " +
                "ответе создания берётся из запроса, а при ЧТЕНИИ base_kind = unknown: продукт сам " +
                "определяет базовую грань по ребру, и форма, заданная при создании, в модели не хранится " +
                "(unverified_aspects называет причину). Коническая " +
                "базовая поверхность и подгонка базового объекта в профиль threads-minimal-v1 не входят. " +
                "ПОЛЯ v25: designation и standard читаются из модели (IThreadsParameters.Designation/Standard, " +
                "только чтение, «КОМПАС v25»), limit_points - граничные точки на оси резьбы " +
                "(IThread.GetLimitPoints, только чтение); на v24 полей нет, и warnings называет версию. " +
                "Маршрут - типизированный двойник интерфейса по установленной kAPI7.tlb: поставляемый interop " +
                "этих членов не объявляет, а вызов по имени через IDispatch на v25 отвечает " +
                "DISP_E_BADPARAMCOUNT и повреждает сеанс (docs/decisions/kompas-v25.md#new-members).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("edge_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "База - круговое ребро цилиндра (ссылка edge:). Взаимоисключающе с face_ref: обе " +
                        "формы сразу или ни одной - INVALID_ARGUMENT до COM.")),
                    ("face_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "База - цилиндрическая грань (ссылка face:). Тогда границы обязательны. Коническая " +
                        "грань в профиль не входит.")),
                    ("initial_border_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Грань, от которой откладывается резьба. При базе-грани обязательна.")),
                    ("final_border_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Грань, до которой идёт резьба. При базе-грани обязательна; вместе с начальной " +
                        "задаёт длину при auto_length.")),
                    ("nominal_diameter_mm", Sch.Described(
                        Sch.Nullable(Sch.Num(
                            "Номинальный диаметр резьбы, мм; конечное число > 0. Взаимоисключающе с " +
                            "auto_diameter: при автоопределении заданное значение продукт не использует.", 0d, 1e6d)),
                        "Диаметр резьбы, мм. Либо это поле, либо auto_diameter.")),
                    ("auto_diameter", Sch.Nullable(Sch.Bool(
                        "Определять диаметр автоматически по базовому объекту. Тогда nominal_diameter_mm не " +
                        "передаётся; прочитанный диаметр называется в ответе.", false))),
                    ("length_mm", Sch.Described(
                        Sch.Nullable(Sch.Num(
                            "Длина резьбы, мм; конечное число > 0. Взаимоисключающе с auto_length.", 0d, 1e6d)),
                        "Длина резьбы, мм. Либо это поле, либо auto_length.")),
                    ("auto_length", Sch.Nullable(Sch.Bool(
                        "Брать длину по границам. Требует обеих границ; при включении length_mm не передаётся.",
                        false))),
                    ("pitch_mm", Sch.Num(
                        "Шаг резьбы, мм; обязательное конечное число > 0. Стандарт и таблицы шагов в профиль " +
                        "не входят, поэтому шаг задаёт вызывающий.", 0d, 1e6d)),
                    ("left_hand", Sch.Nullable(Sch.Bool(
                        "Левая резьба: продукт добавляет «LH» в обозначение. Без поля - false; значение, " +
                        "которое прочитано из модели, называется в ответе.", false))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.Thread,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_pattern_grid", "Массив по сетке",
                                "Массив экземпляров в узлах параллелограммной сетки. ИСХОДНЫЕ ОБЪЕКТЫ ОСТАЮТСЯ В МОДЕЛИ " +
                "И ДАЮТ СВОЮ ГЕОМЕТРИЮ; число позиций count1×count2 (для однолинейного массива count2=1) ВКЛЮЧАЕТ " +
                "положение, совпадающее с исходным (нулевой экземпляр), поэтому новых копий добавляется count1*count2-1. " +
                "Ожидаемый объём документа = объём до вызова + (count1*count2-1) × объём, добавляемый исходной " +
                "операцией (с её знаком); при copy_kind=bodies новых тел count1*count2-1, при copy_kind=components " +
                "компонентов count1*count2-1, при copy_kind=operations новых тел нет. ЧТО КОПИРУЕТСЯ, решает copy_kind, и это ТРИ " +
                "разных вида массива, а не флаг поведения: operations - копии наследуют область применения операции и " +
                "новых тел НЕ появляется; bodies - копируются тела, число тел растёт; components - копируются " +
                "КОМПОНЕНТЫ СБОРКИ (o3d_meshPartArray=39), исходники - component:-ссылки, документ обязан быть " +
                "сборкой, число компонентов растёт ровно на count1*count2-1. ВТОРОЕ НАПРАВЛЕНИЕ " +
                "НЕОБЯЗАТЕЛЬНО: без axis2_point1_mm, axis2_point2_mm и count2 массив идёт по одной линии, count2 = " +
                "1. УГЛЫ НАЗЫВАЮТ НАПРАВЛЕНИЕ: angle2_deg - угол МЕЖДУ направлениями (прямоугольная сетка - 90; при " +
                "0 сетка вырождается в линию; 270 модель приводит к 180), angle1_deg наклоняет ПЕРВУЮ ось, поэтому " +
                "прямоугольность задаётся взаимной перпендикулярностью осей и angle2_deg; оба угла не заданы - " +
                "значения модели остаются (0 и 90). ОСЬ ЗАДАЁТСЯ ДВУМЯ ТОЧКАМИ МОДЕЛИ той же детали; ВЕКТОР " +
                "НАПРАВЛЕНИЯ НЕ ПРИНИМАЕТСЯ - названное ограничение, а не умолчание. geometry_pattern=true " +
                "ОТВЕРГАЕТСЯ CAPABILITY_UNAVAILABLE: документирован КОМПАСом, но продуктом не проверен. УСПЕХ - не " +
                "факт записи: параметры перечитываются, сверяются число экземпляров, объём и число тел. При " +
                "expected_hole_radius_mm и expected_hole_height_mm дополнительно читаются оси цилиндрических граней " +
                "- проверка ПО КАЖДОМУ ЭКЗЕМПЛЯРУ, потому что объём не отличает четыре отверстия от трёх и одного " +
                "наложенного. Объём сверяется с expected_volume_mm3 в ЕДИНОМ допуске проекта (1e-3 мм³ или 1e-9 " +
                "относительных, берётся больший), несовпадение - ОТКАЗ; счётные величины сверяются ТОЧНО. " +
                "У МАССИВА КОМПОНЕНТОВ доказательство другое и названо в ответе: components_before/after, " +
                "exemplar_counts и instance_origins_mm - начала читаются из IPart7.Parts + GetSummMatrix и " +
                "СРАВНИВАЮТСЯ с узлами сетки в допуске 0.01 мм (Exemplar экземпляры не отдаёт - измерено). " +
                "Где ожидаемый набор узлов из запроса не выводится (chess-порядок, boundary-фактор, наклон, " +
                "неперпендикулярные оси, direction=false), сверка начал НЕ выполняется и это названо в " +
                "unverified_aspects, а не выдано за проверку.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("copy_kind", Sch.Enum(
                        "Что копируется. operations - массив ОПЕРАЦИЙ: копии наследуют область применения исходной операции, " +
                        "новых тел не появляется. bodies - массив ТЕЛ: копируются тела, число тел растёт. components - массив " +
                        "КОМПОНЕНТОВ сборки: o3d_meshPartArray=39, исходники - component:-ссылки, число компонентов растёт на " +
                        "count1*count2-1. Это три разных вида массива, а не флаг поведения.",
                        "operations", "bodies", "components")),
                    ("source_refs", Sch.Arr(Sch.Ref("#/$defs/reference"),
                        "Исходные объекты массива: feature:-ссылки при copy_kind=operations, body:-ссылки при copy_kind=bodies, " +
                        "component:-ссылки при copy_kind=components (только компоненты ВЕРХНЕГО уровня). " +
                        "Пустой список отвергается до обращения к КОМПАС: массив без исходных объектов не собирается. Смешивать " +
                        "виды нельзя - вид массива выбирается один.", 1)),
                    ("axis1_point1_mm", Sch.Vec3("Первая точка оси первого направления, координаты МОДЕЛИ, мм.")),
                    ("axis1_point2_mm", Sch.Vec3("Вторая точка оси первого направления. Точки обязаны различаться.")),
                    ("step1_mm", Sch.PositiveMm("Шаг копирования по первой оси",
                        "Шаг откладывается вдоль первой оси от исходного объекта: крайние экземпляры разнесены на шаг, умноженный " +
                        "на count1 минус 1.")),
                    ("count1", Sch.Int("Число экземпляров по первой оси, включая исходный. Не меньше 1.", 1, 100_000)),
                    ("angle1_deg", Sch.Nullable(Sch.Num(
                        "Угол наклона первой оси сетки, ГРАДУСЫ. Не задан - значение модели остаётся как есть (0), то есть ось " +
                        "берётся как построена. 90 уводит направление С построенной оси, поэтому прямоугольность задаётся не этим " +
                        "углом, а взаимной перпендикулярностью осей и angle2_deg.", -360d, 360d))),
                    ("direction1", Sch.Nullable(Sch.Bool(
                        "Направление копирования вдоль первой оси. По умолчанию true."))),
                    ("boundary_instances_step_factor1", Sch.Nullable(Sch.Bool(
                        "Интерпретация значения шага на границе первого направления. По умолчанию false."))),
                    ("axis2_point1_mm", Sch.Nullable(Sch.Vec3(
                        "Первая точка оси ВТОРОГО направления. Не задана — массив по одной линии."))),
                    ("axis2_point2_mm", Sch.Nullable(Sch.Vec3("Вторая точка оси второго направления."))),
                    ("step2_mm", Sch.Nullable(Sch.Num(
                        "Шаг по второму направлению, мм. Обязателен, когда count2 больше 1.", 0d, 1e9d))),
                    ("count2", Sch.Nullable(Sch.Int(
                        "Число экземпляров по второму направлению. Не задано — направление не участвует.", 1, 100_000))),
                    ("angle2_deg", Sch.Nullable(Sch.Num(
                        "Угол МЕЖДУ направлениями сетки, ГРАДУСЫ. Прямоугольная сетка - 90; 0 совмещает второе направление с " +
                        "первым и вырождает сетку в линию, а копии продолжают первую ось; 270 модель приводит к 180 и уводит " +
                        "второе направление в противоположную сторону. Не задан - значение модели остаётся как есть (90).", -360d, 360d))),
                    ("direction2", Sch.Nullable(Sch.Bool("Направление копирования вдоль второй оси."))),
                    ("boundary_instances_step_factor2", Sch.Nullable(Sch.Bool(
                        "Интерпретация шага на границе второго направления."))),
                    ("building_type", Sch.Nullable(Sch.Enum(
                        "Способ построения массива: save_all - сохранять все экземпляры, save_along_perimeter и " +
                        "save_along_axially - сохранять по периметру либо по оси, chess_order_by_axis1 и chess_order_by_axis2 - " +
                        "шахматный порядок по первой либо по второй оси.",
                        "save_all", "save_along_perimeter", "save_along_axially",
                        "chess_order_by_axis1", "chess_order_by_axis2"))),
                    ("geometry_pattern", Sch.Nullable(Sch.Bool(
                        "Геометрическое копирование. true ОТВЕРГАЕТСЯ CAPABILITY_UNAVAILABLE: режим документирован КОМПАСом, но " +
                        "продуктом не проверен, и записывать непроверенную настройку нельзя."))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма документа после операции, мм³. С ним объём сверяется числом в едином " +
                        "допуске проекта, без него численная проверка объёма не выполняется." + DeclaredExpectationRule, 0d, 1e18d))),
                    ("expected_body_count", Sch.Nullable(Sch.Int(
                        "Ожидаемое число тел после операции. Для массива операций оно равно числу тел до операции, для массива " +
                        "тел - растёт. Сравнение точное.", 0, 100_000))),
                    ("expected_hole_radius_mm", Sch.Nullable(Sch.Num(
                        "Радиус цилиндрической грани-экземпляра, мм (Ø10 → 5). Без него поимённая " +
                        "проверка экземпляров не выполняется, и это честно помечается в ответе.", 0d, 1e6d))),
                    ("expected_hole_height_mm", Sch.Nullable(Sch.Num(
                        "Высота цилиндрической грани-экземпляра, мм (толщина пластины для сквозного " +
                        "отверстия).", 0d, 1e6d))),
                    ("expected_hole_count", Sch.Nullable(Sch.Int(
                        "Аналитическое ожидание числа экземпляров-отверстий. Точное совпадение.", 0, 100_000))),
                    ("expected_hole_centers_mm", Sch.Nullable(Sch.Arr(
                        Sch.Arr(Sch.Num("Компонента координаты, мм."),
                            "Точка оси экземпляра. Ровно три координаты [x, y, z], мм.", 3, 3),
                        "Аналитические координаты осей каждого экземпляра в координатах модели, мм. Объём не отличает четыре " +
                        "отверстия от трёх и одного наложенного - этот набор отличает.")))),
                WorkerCommands.PatternGrid,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_pattern_circular", "Массив по концентрической сетке",
                                "Массив по концентрической сетке (SM-19). ИСХОДНЫЕ ОБЪЕКТЫ ОСТАЮТСЯ В МОДЕЛИ И ДАЮТ " +
                "СВОЮ ГЕОМЕТРИЮ; число экземпляров count2 (при count1=1; иначе всего count1×count2) ВКЛЮЧАЕТ " +
                "положение, совпадающее с исходным (экземпляр на 0°), поэтому новых копий добавляется count1*count2-1. " +
                "Ожидаемый объём документа = объём до вызова + (count1*count2-1) × объём, добавляемый исходной " +
                "операцией (с её знаком). Маршрут: " +
                "IModelContainer.FeaturePatterns.Add(o3d_circularCopy=36) → QI(ICircularPattern) → запись " +
                "параметров → Update(). СООТНЕСЕНИЕ НАПРАВЛЕНИЙ ВЗЯТО СО СТРАНИЦЫ СПРАВКИ " +
                "icircularpattern_props.html, А НЕ ИЗ ОЖИДАНИЯ: Count1 и Step1 - РАДИАЛЬНОЕ направление (шаг в мм), " +
                "Count2 и Step2 - КОЛЬЦЕВОЕ (угловой шаг в ГРАДУСАХ). Поэтому кольцевое направление - пара (count2, " +
                "step2_deg), а не (count1, step1_mm). ПОЛНЫЙ ОБОРОТ ВЫРАЖАЕТСЯ ПАРОЙ (count2, step2_deg): " +
                "отдельного признака полного оборота у ICircularPattern нет ни в справке, ни в интероп-сборке, а " +
                "ожидаемая семантика - step2_deg = 360 / count2. save_initial_orientation есть ТОЛЬКО у кругового " +
                "массива (у ILinearPattern этого члена нет) и по умолчанию доворачивает экземпляры до радиального " +
                "направления (false). Шаг вдоль оси (step_by_axis_mm) и reverse_direction документированы той же " +
                "page icircularpattern_props.html. geometry_pattern=true ОТВЕРГАЕТСЯ CAPABILITY_UNAVAILABLE. Успех - не Update(): " +
                "параметры перечитываются, сверяются число экземпляров, объём документа и число тел, а при заданных " +
                "expected_hole_* - оси цилиндрических граней по КАЖДОМУ экземпляру. У МАССИВА КОМПОНЕНТОВ " +
                "(copy_kind=components) доказательство другое: components_before/after, exemplar_counts и " +
                "instance_origins_mm, причём угол между соседними экземплярами сверяется с шагом в допуске " +
                "0.01° - в ответе этой проверке отвечает instance_angles. Где ожидаемый набор из запроса не " +
                "выводится (радиальных слоёв больше одного, chess-порядок, reverse_direction, смещение вдоль " +
                "оси), сверка начал не выполняется и это названо в unverified_aspects.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("copy_kind", Sch.Enum(
                        "operations — o3d_circularCopy=36 (новых тел не появляется); " +
                        "bodies — o3d_BodiesCircularCopy=529 (копируются тела); " +
                        "components — o3d_circPartArray=38 (КОМПОНЕНТЫ СБОРКИ, исходники — component:-ссылки, " +
                        "документ обязан быть сборкой, число компонентов растёт на count1*count2-1).",
                        "operations", "bodies", "components")),
                    ("source_refs", Sch.Arr(Sch.Ref("#/$defs/reference"),
                        "Исходные объекты массива: feature:-ссылки при operations, body:-ссылки при bodies, " +
                        "component:-ссылки при components (только компоненты ВЕРХНЕГО уровня).", 1)),
                    ("axis_point1_mm", Sch.Vec3("Первая точка оси массива в координатах МОДЕЛИ, мм.")),
                    ("axis_point2_mm", Sch.Vec3("Вторая точка оси массива. Точки обязаны различаться.")),
                    ("count1", Sch.Nullable(Sch.Int(
                        "Число экземпляров в РАДИАЛЬНОМ направлении (Count1 по странице справки). " +
                        "Не задано — 1.", 1, 100_000))),
                    ("step1_mm", Sch.Nullable(Sch.Num(
                        "Шаг в РАДИАЛЬНОМ направлении, мм. Действует, когда count1 больше 1.", 0d, 1e9d))),
                    ("count2", Sch.Int(
                        "Число экземпляров в КОЛЬЦЕВОМ направлении (Count2).", 1, 100_000)),
                    ("step2_deg", Sch.Num(
                        "УГЛОВОЙ шаг в КОЛЬЦЕВОМ направлении, ГРАДУСЫ. Единица названа самой страницей " +
                        "справки («Step2 — Угловой шаг (градусы)»). Калибровочная проба обязательна: при " +
                        "трактовке «радианы» расхождение 57,3 раза, и шаг 90 рад неотличим от одной " +
                        "позиции. Полный оборот — step2_deg = 360 / count2.", 0d, 360d)),
                    ("step_by_axis_mm", Sch.Nullable(Sch.Num(
                        "Шаг вдоль оси массива (StepByAxis), мм. Ненулевое значение даёт смещение " +
                        "экземпляров вдоль оси.", -1e9d, 1e9d))),
                    ("boundary_instances_step_factor1", Sch.Nullable(Sch.Bool(
                        "Интерпретация шага на границе РАДИАЛЬНОГО направления."))),
                    ("boundary_instances_step_factor2", Sch.Nullable(Sch.Bool(
                        "Интерпретация шага на границе КОЛЬЦЕВОГО направления."))),
                    ("reverse_direction", Sch.Nullable(Sch.Bool("Направление построения массива."))),
                    ("save_initial_orientation", Sch.Nullable(Sch.Bool(
                        "Ориентация экземпляров (SaveInitialOrientation). false - экземпляры " +
                        "доворачиваются до радиального направления (поворот вокруг оси массива); " +
                        "true - экземпляры сохраняют ориентацию исходного объекта (только перенос). " +
                        "По умолчанию false. Для несимметричного источника (паз, впадина зуба) " +
                        "значения дают разную геометрию. Член есть только у кругового массива."))),
                    ("building_type", Sch.Nullable(Sch.Enum(
                        "Способ построения, ksCircularPatternBuildingTypeEnum.",
                        "save_all", "chess_order_by_axis1", "chess_order_by_axis2"))),
                    ("geometry_pattern", Sch.Nullable(Sch.Bool(
                        "Геометрическое копирование. true отвергается CAPABILITY_UNAVAILABLE."))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                                                "Аналитическое ожидание объёма документа, мм³." + DeclaredExpectationRule, 0d, 1e18d))),
                    ("expected_body_count", Sch.Nullable(Sch.Int("Ожидаемое число тел после операции.", 0, 100_000))),
                    ("expected_hole_radius_mm", Sch.Nullable(Sch.Num("Радиус цилиндрической грани-экземпляра, мм.", 0d, 1e6d))),
                    ("expected_hole_height_mm", Sch.Nullable(Sch.Num("Высота цилиндрической грани-экземпляра, мм.", 0d, 1e6d))),
                    ("expected_hole_count", Sch.Nullable(Sch.Int("Ожидаемое число экземпляров-отверстий.", 0, 100_000))),
                    ("expected_hole_centers_mm", Sch.Nullable(Sch.Arr(
                        Sch.Arr(Sch.Num("Компонента координаты, мм."),
                            "Точка оси экземпляра. Ровно три координаты [x, y, z], мм.", 3, 3),
                        "Аналитические координаты осей каждого экземпляра, мм.")))),
                WorkerCommands.PatternCircular,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_pattern_mirror", "Зеркальный массив",
                                "Зеркальное отражение операций либо тел относительно ПЛОСКОСТИ (SM-23). Маршрут: " +
                "IModelContainer.FeaturePatterns.Add(o3d_mirrorOperation=48 либо o3d_mirrorAllOperation=49) → " +
                "QI(IMirrorPattern). У второго вида дополнительно ставится IChooseBodies7 (ChooseBodiesType, " +
                "Bodies). ПЛОСКОСТЬ - ЯВНЫЙ ОБЪЕКТ, а не текущее выделение окна: это требование dep.refs.planes, и " +
                "оно же снимает вопрос о знаке нормали - сторону отражения задаёт плоскость, а не порядок " +
                "выделения. Знак нормали YOZ (в −X) остаётся фактом модели и живёт в контракте плоскости. " +
                "ФОРМЫ ПЛОСКОСТИ (ровно одна): base с необязательным offset_mm; plane_ref на вспомогательную " +
                "плоскость или плоскую грань (грань превращается в вспомогательную плоскость); point_mm и " +
                "normal_mm (вспомогательная плоскость по трём точкам). " +
                "СОХРАННОСТЬ ИСХОДНИКА ПРОВЕРЯЕТСЯ ИЗМЕРЕНИЕМ: save_initial_objects=true добавляет отражённую " +
                "копию, false ЗАМЕНЯЕТ исходник ею; обе половины различаются в одной постановке. ПРОПУСКОВ " +
                "ЭКЗЕМПЛЯРОВ У ЗЕРКАЛЬНОГО МАССИВА НЕ БЫВАЕТ: пользовательская справка glava_48_obzhie_svedeniy " +
                "прямо говорит, что исключение экземпляров недоступно для зеркального массива и массива по образцу. " +
                "Успех - не Update(): параметры перечитываются, объём и число тел сверяются с аналитикой, а на " +
                "многотельной детали возвращаются поимённые снимки тел и список тел, НЕ тронутых ни исходником, ни " +
                "отражением: «суммарный объём вырос вдвое» не отличает удвоение тел от удвоения одного тела.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("mode", Sch.Enum(
                        "selected_operations — o3d_mirrorOperation=48, отражение ЯВНО выбранных операций; " +
                        "all_bodies — o3d_mirrorAllOperation=49, «зеркально отразить все», выбор тел " +
                        "идёт через IChooseBodies7.",
                        "selected_operations", "all_bodies")),
                    ("source_refs", Sch.Arr(Sch.Ref("#/$defs/reference"),
                        "Исходные объекты: feature:-ссылки для selected_operations (непустой список); " +
                        "для all_bodies — либо пусто («все тела»), либо явные body:-ссылки.", 0)),
                    ("plane", Sch.Ref("#/$defs/pattern_mirror_plane")),
                    ("save_initial_objects", Sch.Bool(
                        "Сохранять исходные объекты (SaveInitialObjects). true — исходник остаётся и " +
                        "добавляется отражённая копия; false — исходник ЗАМЕНЯЕТСЯ отражённой копией. " +
                        "Справка imirrorpattern_saveinitialobjects.html ограничивает свойство ТОЛЬКО " +
                        "операцией o3d_mirrorAllOperation: у остальных операций зеркального " +
                        "копирования возможность скрыть экземпляры отсутствует, и измерение это " +
                        "подтверждает — при mode=selected_operations запись false читается обратно " +
                        "как true и геометрия не меняется. Половины различаются измерением только " +
                        "при mode=all_bodies.")),
                    ("choose_bodies_type", Sch.Nullable(Sch.Enum(
                        "Тип действия над телами для IChooseBodies7.ChooseBodiesType, ksChooseBodiesType. " +
                        "Действует только при mode=all_bodies.",
                        "new_body", "automatic", "manual", "all_bodies"))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                                                "Аналитическое ожидание объёма документа, мм³. При mode=all_bodies измеряется по КАЖДОМУ " +
                        "телу, а не суммой: у save_initial_objects=true исходники остаются и добавляются " +
                        "отражённые, у false исходники заменяются отражёнными. Суммарный объём при зеркале один и " +
                        "тот же, поэтому одноё суммы недостаточно. При mode=selected_operations половины НЕ " +
                        "различаются — справка ограничивает свойство только o3d_mirrorAllOperation." + DeclaredExpectationRule,
                        0d, 1e18d))),
                    ("expected_body_count", Sch.Nullable(Sch.Int("Ожидаемое число тел после операции.", 0, 100_000))),
                    ("expected_hole_radius_mm", Sch.Nullable(Sch.Num("Радиус цилиндрической грани-экземпляра, мм.", 0d, 1e6d))),
                    ("expected_hole_height_mm", Sch.Nullable(Sch.Num("Высота цилиндрической грани-экземпляра, мм.", 0d, 1e6d))),
                    ("expected_hole_count", Sch.Nullable(Sch.Int("Ожидаемое число экземпляров-отверстий.", 0, 100_000))),
                    ("expected_hole_centers_mm", Sch.Nullable(Sch.Arr(
                        Sch.Arr(Sch.Num("Компонента координаты, мм."),
                            "Точка оси экземпляра. Ровно три координаты [x, y, z], мм.", 3, 3),
                        "Аналитические координаты осей каждого экземпляра, мм.")))),
                WorkerCommands.PatternMirror,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_pattern_path", "Массив компонентов по кривой",
                "Массив КОМПОНЕНТОВ сборки вдоль КРИВОЙ. Маршрут: IModelContainer.FeaturePatterns.Add(o3d_curvePartArray=40) → " +
                "QI(IPathPattern) → Curves → AddInitialObjects(компоненты) → Count/ByStep/Step → Update(). " +
                "ТРАЕКТОРИЯ - РЕБРО (curve_refs, ровно одна ссылка edge:). Это ИЗМЕРЕНО, а не выбрано: эскиз и элемент " +
                "EntityCollection(o3d_curveElement=111) запись принимает молча, но IPathPattern.Curves читается обратно как null, " +
                "Update() возвращает false и массив не строится. Ребро компонента читается kompas_read_topology с component_ref " +
                "(у тела компонента нет ссылки body:). ПОЛОЖЕНИЕ ЭКЗЕМПЛЯРОВ: копии НЕ встают на саму кривую - их начала равны " +
                "началу исходного компонента плюс смещение вдоль траектории, поэтому проверяется СМЕЩЕНИЕ (k·шаг или доля длины), " +
                "а не абсолютная точка на кривой; это измерено на компоненте, сдвинутом от начала координат. " +
                "ШАГ И «НА ВСЮ ДЛИНУ»: by_step=true (по умолчанию) требует step_mm и кладёт экземпляры через шаг вдоль " +
                "траектории; by_step=false разносит их по всей длине - крайние встают на её концы, шаг вычисляет модель. " +
                "reverse_direction=true строит массив в обратную сторону (измерено: набор начал меняет знак). " +
                "save_initial_orientation по умолчанию true (копии сохраняют ориентацию исходника) - это измеренный режим; при false " +
                "экземпляры доворачиваются к траектории, правило их начал не измерено, и сверка смещений честно снимается в " +
                "unverified_aspects. УСПЕХ - не Update(): перечитываются CurveCount, Count, ByStep, ReverseDirection, число " +
                "экземпляров (count×1 по ifeaturepattern_getexemplarscounts.html), число компонентов (прирост источник×(count-1)) " +
                "и смещения начал в допуске 0.01 мм. ОТКАЗЫ: INVALID_ARGUMENT до мутации - пустой curve_refs, больше одной кривой " +
                "нет (сшивание кривых не измерено), count<2, by_step без положительного step_mm, ссылка не ребро, документ не " +
                "сборка; CAPABILITY_UNAVAILABLE - вложенный компонент, ребро не переносится в API7; GEOMETRY_FAILED с " +
                "partial_effects и details.failure_snapshot - массив создан, но не построен или экземпляры не перечитались.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("source_refs", Sch.Arr(Sch.Ref("#/$defs/reference"),
                        "Копируемые компоненты: component:-ссылки компонентов ВЕРХНЕГО уровня этой сборки. Пустой список " +
                        "отвергается до обращения к КОМПАС.", 1)),
                    ("curve_refs", Sch.Arr(Sch.Ref("#/$defs/reference"),
                        "Траектория: РОВНО ОДНА ссылка edge: на ребро компонента (kompas_read_topology с component_ref). " +
                        "Эскиз траекторией не является - измерено. Пустой список отвергается; вторая кривая отвергается " +
                        "схемой (maxItems=1, INVALID_ARGUMENT), потому что сшивание нескольких кривых в одну траекторию " +
                        "не измерено, а рабочий слой на тот же вход отвечает CAPABILITY_UNAVAILABLE, если запрос пришёл " +
                        "мимо схемы.", 1, 1)),
                    ("count", Sch.Int(
                        "Число экземпляров ВКЛЮЧАЯ исходный (IPathPattern.Count). Не меньше 2: при одном экземпляре " +
                        "копировать нечего.", 2, 100_000)),
                    ("step_mm", Sch.Nullable(Sch.Num(
                        "Шаг вдоль траектории, мм. Обязателен при by_step=true; при by_step=false не используется, потому что " +
                        "шаг там вычисляет модель из длины траектории и числа экземпляров.", 0d, 1e9d, exclusiveMin: true))),
                    ("by_step", Sch.Nullable(Sch.Bool(
                        "Способ построения (IPathPattern.ByStep): true - по шагу, false - вдоль всей направляющей, крайние " +
                        "экземпляры на её концах (страница ipathpattern_bystep.html). Не задано - true.", true))),
                    ("reverse_direction", Sch.Nullable(Sch.Bool(
                        "Обратное направление вдоль траектории (IPathPattern.ReverseDirection). Не задано - false."))),
                    ("save_initial_orientation", Sch.Nullable(Sch.Bool(
                        "Ориентация экземпляров (IPathPattern.SaveInitialOrientation): true - сохранять ориентацию исходника, " +
                        "false - доворачивать к траектории. Не задано - true, и это измеренный режим: при false набор начал " +
                        "из запроса не выводится, поэтому сверка смещений снимается и названа в unverified_aspects.", true)))),
                WorkerCommands.PatternPath,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_pattern_points", "Массив операций по точкам",
                "Массив ОПЕРАЦИЙ детали по управляющим точкам (SM-21, профиль part-ops-v1). Маршрут: " +
                "IModelContainer.FeaturePatterns.Add(o3d_PointDrivenPattern=507) → QI(IPointDrivenPattern) → " +
                "AddInitialObjects(операции) → DrivenObjects → OrientationType=ksOrientationSave и " +
                "SaveInitialOrientation=true → Update(). ОРИЕНТАЦИЯ КОПИЙ СОХРАНЯЕТСЯ. " +
                "ЧТО СЧИТАЕТСЯ ЭКЗЕМПЛЯРОМ: исходная операция остаётся в модели, а копий столько, сколько " +
                "задано точек (по одной на точку). Копия встаёт так, что базовая точка исходной операции " +
                "совмещается с точкой; по справке v24 (16_3_bazovay_tochka_obekta.html) базовой точкой " +
                "операции, построенной на эскизе, является центр масс кривых её эскиза, — поэтому, например, " +
                "у круглого выреза центр отверстия копии совпадает с точкой (это измерено, в том числе для " +
                "выреза не в начале координат). Если копия должна встать не центром, а иначе, используйте " +
                "вырез, чья базовая точка уже там, где нужно: отдельного задания базовой точки в инструменте нет. " +
                "НУЖНА СЕТКА ИЛИ КОЛЬЦО? Это другие инструменты: kompas_pattern_grid и kompas_pattern_circular. " +
                "ИСТОЧНИК ТОЧЕК — РОВНО ОДИН из двух. points_mm: список [x, y, z] в координатах модели, мм; " +
                "инструмент сам создаёт модельные точки IModelContainer.Points3D, они ОСТАЮТСЯ в дереве, " +
                "ответ называет их число и ссылки driven_point_refs. sketch_ref: эскиз с точками; его точки " +
                "и есть управляющие (это измерено: эскиз с четырьмя точками ksPoint пригоден). " +
                "Оба поля сразу или ни одного — INVALID_ARGUMENT до изменения модели. Список points_mm " +
                "ограничен 1000 точками: каждая точка — отдельный вызов COM, больший набор не измерялся. " +
                "Пустой список, повторяющиеся точки, нечисловые координаты и ссылка не на операцию отвергаются " +
                "ДО обращения к КОМПАС. " +
                "ЧТО КОПИРУЕТСЯ И ЧТО НЕТ: только операции (source_refs — feature:-ссылки). Тела, компоненты, " +
                "вспомогательная геометрия и ориентация by_normal/by_object в инструмент не входят. " +
                "УСПЕХ ДОКАЗЫВАЕТСЯ ЧТЕНИЕМ, а не Update()=true: семейство points и тип 507, " +
                "GetExemplarsCounts (count1 = число точек, count2 = 1), число DrivenObjects, координаты " +
                "управляющих точек и — для отверстий, если заданы expected_hole_radius_mm и " +
                "expected_hole_height_mm, — оси цилиндрических граней. Если хотя бы одного из этих полей нет " +
                "или управляющие точки не прочитаны, действие каждого экземпляра на модель не проверено; " +
                "это названо в unverified_aspects (driven_points_geometry_not_checked). Экземпляр, не " +
                "изменивший модель (точка вне детали), виден в проверке driven_points_changed_geometry: она " +
                "перечисляет точки без оси отверстия. " +
                "ОТКАЗ ПОСЛЕ СОЗДАНИЯ ТОЧЕК: инструмент удаляет созданные точки и непостроенный признак; " +
                "что удалить не удалось — в details.failure_snapshot, а partial_effects это называет. " +
                "ПРАВКА НАБОРА ТОЧЕК не входит: kompas_update_feature на массив по точкам отвечает отказом. " +
                "Чтение — kompas_get_pattern, семейство points.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("source_refs", Sch.Arr(Sch.Ref("#/$defs/reference"),
                        "Копируемые операции: feature:-ссылки операций этой детали. Пустой список отвергается " +
                        "до обращения к КОМПАС.", 1)),
                    ("points_mm", Sch.Nullable(Sch.Arr(Sch.Ref("#/$defs/vector3"),
                        "Управляющие точки [x, y, z] в координатах модели, мм. РОВНО ОДНО из полей points_mm " +
                        "и sketch_ref. Инструмент создаёт модельные точки IModelContainer.Points3D; они " +
                        "остаются в дереве, числу и ссылкам соответствует ответ. Предел 1000 точек: большее " +
                        "число не измерялось. Повторяющиеся точки отвергаются.", 1,
                        PatternPointLimits.MaxDrivenPoints))),
                    ("sketch_ref", Sch.Described(Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Ссылка sketch: на эскиз с точками — они и есть управляющие. РОВНО ОДНО из полей " +
                        "points_mm и sketch_ref. Число точек эскиза ограничено тем же пределом 1000.")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма детали ПОСЛЕ операции, мм³. Расхождение с измеренным в " +
                        "допуске проекта не отказ, а проверка с предупреждением." + DeclaredExpectationRule,
                        -1e18d, 1e18d))),
                    ("expected_body_count", Sch.Nullable(Sch.Int(
                        "Ожидаемое число тел после операции. Сравнивается точно.", 0, 100_000))),
                    ("expected_hole_radius_mm", Sch.Nullable(Sch.Num(
                        "Радиус цилиндрической грани, по которой считаются экземпляры-отверстия, мм; у " +
                        "отверстия Ø10 это 5. Без него поштучная проверка отверстий не выполняется и это " +
                        "названо в unverified_aspects.", 0d, 1e9d, exclusiveMin: true))),
                    ("expected_hole_height_mm", Sch.Nullable(Sch.Num(
                        "Высота цилиндрической грани экземпляра-отверстия, мм. Без неё проверка мест не " +
                        "выполняется и это названо в unverified_aspects.", 0d, 1e9d, exclusiveMin: true))),
                    ("expected_hole_count", Sch.Nullable(Sch.Int(
                        "Аналитическое ожидание числа экземпляров-отверстий. Точное совпадение.", 0, 100_000))),
                    ("expected_hole_centers_mm", Sch.Nullable(Sch.Arr(Sch.Ref("#/$defs/vector3"),
                        "Аналитические координаты осей каждого экземпляра-отверстия в координатах модели, мм.",
                        1, 100_000)))),
                WorkerCommands.PatternPoints,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_pattern_table", "Массив операций по таблице",
                "Массив ОПЕРАЦИЙ детали по координатам из текстового файла (SM-18, профиль part-ops-v1). " +
                "Маршрут: IModelContainer.FeaturePatterns.Add(o3d_TablePattern=522) → QI(ITablePattern) → " +
                "AddInitialObjects(операции) → FileName, PointsType=ksPParamCoord, " +
                "OrientationType=ksOrientationSave и SaveInitialOrientation=true → Update(). " +
                "ОРИЕНТАЦИЯ КОПИЙ СОХРАНЯЕТСЯ. КАЖДАЯ СТРОКА ФАЙЛА — ЭКЗЕМПЛЯР (измерено на v24 и v25); " +
                "исходная операция остаётся " +
                "в модели; её базовая точка не смещается, а базовая точка каждой копии совмещается с " +
                "координатами своей строки. Для круглого выреза центр отверстия копии совпадает со строкой; " +
                "если копия должна встать иначе, используйте операцию, чья базовая точка уже там, где нужно. " +
                "ФОРМАТ ФАЙЛА: только .txt; строки «x y z» через пробел, десятичная точка, " +
                "отрицательные и дробные значения, Z не обязан быть нулём; строка с # — комментарий. " +
                "Пример:\n# x y z\n0 0 0\n20 -5.5 0\n40 10 3.5\n" +
                "Каждая строка координат — одна копия; строки-комментарии и пустая последняя строка не " +
                "считаются. Измерены и принимаются ASCII и UTF-8 (с BOM и без), переводы строк LF и CRLF. " +
                "Другие кодировки, .csv/.xls/.xlsx/.ods, табуляция, строки из двух или четырёх чисел, текст " +
                "вместо числа, пустая строка внутри файла, файл только из комментариев и совпадающие точки " +
                "отвергаются ДО обращения к КОМПАС с номером строки: ядро такие строки молча пропускает или " +
                "обрезает, а отсутствующий файл принимает с Update()=true без изменения модели. " +
                "Предел 1000 строк координат — общий с kompas_pattern_points. " +
                "ЧТО КОПИРУЕТСЯ: только операции (source_refs — feature:-ссылки); тела, компоненты, " +
                "вспомогательная геометрия, цилиндрические и сферические координаты, доворот и ориентирующий " +
                "объект в инструмент не входят. " +
                "УСПЕХ ДОКАЗЫВАЕТСЯ ЧТЕНИЕМ: семейство table, тип 522, FileName, PointsType=ksPParamCoord, " +
                "ориентация save, GetExemplarsCounts (count1 — число строк файла, count2=1), объём и оси " +
                "отверстий в каждой строке файла при заданных expected_hole_radius_mm и expected_hole_height_mm. " +
                "Без ожиданий отверстий действие каждой строки на модель не проверено — это названо в " +
                "unverified_aspects (driven_points_geometry_not_checked), как у kompas_pattern_points. " +
                "Файл между разбором и построением сравнивается по содержимому; изменение — отказ " +
                "VERIFICATION_FAILED с partial_effects и feature_ref оставшегося признака. " +
                "СВЯЗЬ С ФАЙЛОМ: модель сохраняет путь к файлу и читает его заново при открытии и " +
                "перестроении (измерено). Изменение файла меняет число и места копий; удаление или перенос " +
                "файла после открытия/перестроения убирает копии, оставляя исходную операцию (счётчик " +
                "Count1 при этом может сохраниться). Поэтому файл таблицы нужно хранить рядом с моделью и не " +
                "менять без перестройки. ПРАВКА не входит: kompas_update_feature на массив по таблице " +
                "отвечает отказом. Чтение — kompas_get_pattern, семейство table. " +
                "КОГДА УДОБНЕЕ kompas_pattern_points: если координаты — разовый список, который не нужно " +
                "хранить во внешнем файле и который должен остаться в дереве модели; таблица же нужна, когда " +
                "набор координат уже ведётся в файле и должен перестраивать массив при изменении.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("source_refs", Sch.Arr(Sch.Ref("#/$defs/reference"),
                        "Копируемые операции: feature:-ссылки операций этой детали. Пустой список отвергается " +
                        "до обращения к КОМПАС.", 1)),
                    ("input_path", Sch.Described(Sch.Ref("#/$defs/path"),
                        "Абсолютный путь к файлу таблицы .txt внутри разрешённого корня. Файл читается и " +
                        "разбирается до обращения к КОМПАС; относительный путь и путь вне корней — " +
                        "PATH_NOT_ALLOWED.")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма детали ПОСЛЕ операции, мм³. Расхождение с измеренным в " +
                        "допуске проекта не отказ, а проверка с предупреждением." + DeclaredExpectationRule,
                        -1e18d, 1e18d))),
                    ("expected_body_count", Sch.Nullable(Sch.Int(
                        "Ожидаемое число тел после операции. Сравнивается точно.", 0, 100_000))),
                    ("expected_hole_radius_mm", Sch.Nullable(Sch.Num(
                        "Радиус цилиндрической грани, по которой считаются экземпляры-отверстия, мм; у " +
                        "отверстия Ø10 это 5. Без него поштучная проверка отверстий не выполняется и это " +
                        "названо в unverified_aspects.", 0d, 1e9d, exclusiveMin: true))),
                    ("expected_hole_height_mm", Sch.Nullable(Sch.Num(
                        "Высота цилиндрической грани экземпляра-отверстия, мм. Без неё проверка мест не " +
                        "выполняется и это названо в unverified_aspects.", 0d, 1e9d, exclusiveMin: true))),
                    ("expected_hole_count", Sch.Nullable(Sch.Int(
                        "Аналитическое ожидание числа экземпляров-отверстий. Точное совпадение.", 0, 100_000))),
                    ("expected_hole_centers_mm", Sch.Nullable(Sch.Arr(Sch.Ref("#/$defs/vector3"),
                        "Аналитические координаты осей каждого экземпляра-отверстия в координатах модели, мм.",
                        1, 100_000)))),
                WorkerCommands.PatternTable,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_pattern_derived", "Массив компонентов по образцу",
                "Массив КОМПОНЕНТОВ сборки по образцу (SM-22, профиль part-ops-v1). Второй компонент " +
                "повторяет уже существующий массив себе подобных и следует за ним: правка мастера " +
                "перемещает копии, разрушение мастера разрушает и производный массив (измерено на v24). " +
                "Маршрут: IModelContainer.FeaturePatterns.Add(o3d_derivPartArray=41) → QI(IDerivedPattern) → " +
                "MasterPattern (ссылка на МАСТЕР-МАССИВ компонентов) → AddInitialObjects(компоненты) → " +
                "Update(). Только сборка. " +
                "ГДЕ ВСТАЮТ КОПИИ (измерено): исходный компонент остаётся на месте; каждый ОСТАЛЬНОЙ " +
                "экземпляр мастера даёт одну копию исходника. Каждая копия получает ту же относительную " +
                "трансформацию (сдвиг и поворот), что и соответствующий экземпляр мастера относительно " +
                "своего базового экземпляра. Пример: мастер-сетка 3 с шагом 20, исходник в (5,30,0) — " +
                "копии в (25,30,0) и (45,30,0); круговой мастер с доворотом экземпляров поворачивает и " +
                "копии; мастер вдоль кривой ставит копии на тех же смещениях, что и экземпляры мастера. " +
                "ЧТО МОЖЕТ БЫТЬ МАСТЕРОМ (измерено): сетка компонентов (o3d_meshPartArray=39), круговой " +
                "массив компонентов (o3d_circPartArray=38) и массив компонентов вдоль кривой " +
                "(o3d_curvePartArray=40). Другой производный массив мастером не принят (Update=false), " +
                "массивы операций и тел — не массив компонентов, другие типы не измерялись. " +
                "ОТЛИЧИЕ от kompas_pattern_grid/circular/path: те создают массив напрямую по осям, шагам " +
                "или кривой, а этот копирует ДРУГОЙ компонент по уже существующему массиву и остаётся " +
                "ассоциативно связан с ним. " +
                "ВХОД: source_refs — непустой список component:-ссылок верхнего уровня без повторов; " +
                "master_pattern_ref — feature:-ссылка на мастер-массив; orient_by_sample — ориентация по " +
                "образцу (OrientBySample), по умолчанию false. Оба режима orient_by_sample измерены на " +
                "круговом мастере с доворотом экземпляров: с умолчательным образцом (базовый экземпляр " +
                "мастера) они дают одинаковое размещение; SampleExemplar в инструмент не входит, потому " +
                "что запись этого свойства в пробе не применялась и обратно читалась null. " +
                "ДО ИЗМЕНЕНИЯ МОДЕЛИ отвергаются: документ не сборка, пустой список, повтор ссылки, " +
                "вложенный компонент, ссылка не на компонент, ссылка мастера не на массив компонентов или " +
                "на неизмеренный тип мастера, а также исходник, который сам является экземпляром мастера " +
                "(его исходным объектом или компонентом той же модели, что у мастера). " +
                "УСПЕХ ДОКАЗЫВАЕТСЯ ЧТЕНИЕМ: семейство derived и тип 41, copy_kind=components, " +
                "прочитанный MasterPattern — тот же признак, число исходных объектов, GetExemplarsCounts " +
                "равно счётчикам мастера, прирост числа компонентов = источников × (экземпляров мастера - 1), " +
                "начала и оси всего состава компонентов против ожидания от мастера. Что не сверено — " +
                "названо в unverified_aspects. Копии, совпавшие по положению с уже стоявшими " +
                "компонентами, дают предупреждение с их числом (warnings): иначе клиент получил бы " +
                "незаметные дубли. Отказ после создания признака называет признак, feature_ref, остаток и " +
                "partial_effects. " +
                "AllowNesting и AllowDeleted только читаются (kompas_get_pattern), запись не входит: " +
                "справка не описывает, что они разрешают. ПРАВКА производного не входит: " +
                "kompas_update_feature отвечает отказом и советует править мастер (существующей правкой " +
                "массива) с перестройкой; чтение — kompas_get_pattern, семейство derived (мастер, его имя и " +
                "ссылка, orient_by_sample, allow_nesting, allow_deleted, счётчики).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("source_refs", Sch.Arr(Sch.Ref("#/$defs/reference"),
                        "Копируемые компоненты: component:-ссылки ВЕРХНЕГО уровня сборки, без повторов. " +
                        "Пустой список отвергается до обращения к КОМПАС.", 1, 64, unique: true)),
                    ("master_pattern_ref", Sch.Described(Sch.Ref("#/$defs/reference"),
                        "feature:-ссылка на мастер-массив компонентов: сетка (39), круговой (38) или " +
                        "вдоль кривой (40). Массив операций/тел, другой производный массив и " +
                        "неизмеренный тип отвергаются до изменения модели.")),
                    ("orient_by_sample", Sch.Nullable(Sch.Bool(
                        "Orientation by sample: true — ориентировать по образцу (OrientBySample), false — " +
                        "по параметрам мастера. Оба режима измерены; без SampleExemplar умолчательный " +
                        "базовый образец даёт одинаковое размещение. Не задано — false (умолчание модели).",
                        false)))),
                WorkerCommands.PatternDerived,
                requiresDocument: false,
                requiresRevision: true),

            ReadOnly("kompas_get_pattern", "Параметры массива",
                "Что сервер видит в существующем признаке массива либо зеркала: семейство (по ответу на " +
                "QI, а не по памяти вызывающего), направления, шаги, количества, углы, способ построения, " +
                "флаги границы, ось/плоскость, SaveInitialObjects, число исходных объектов и число " +
                "удалённых экземпляров, имя владельца и updateStamp. " +
                "У МАССИВА КОМПОНЕНТОВ семейство - components, а copy_kind отвечает, ЧТО копируется: " +
                "operations, bodies или components (по ModelObjectType, страница copytype.html), потому что " +
                "QI у массива компонентов и массива операций один и тот же - измерено. Тогда же читается " +
                "initial_objects: исходные компоненты, найденные ДОКУМЕНТИРОВАННЫМ вопросом " +
                "IFeaturePattern.IsInitialObject (ifeaturepattern_isinitialobject.html), и каждый отдан " +
                "ссылкой component: с подтверждённым адресом. Пропуски экземпляров у массива компонентов " +
                "объявлены неприменимыми: запись набора не измерена. " +
                "СООТНЕСЕНИЕ НАПРАВЛЕНИЙ — со страницы справки icircularpattern_props.html: Count1/Step1 " +
                "радиальные, Count2/Step2 кольцевые, причём Step2 подписан как угловой шаг в градусах. " +
                "Пустое поле означает «не прочитано», а не «ноль»: GetExemplarsCounts возвращает false на " +
                "непостроенном признаке, и это разные ответы. " +
                "У зеркального массива поле пропусков экземпляров читается, но объявляется НЕПРИМЕНИМЫМ " +
                "со ссылкой на glava_48_obzhie_svedeniy: исключение экземпляров для зеркального массива " +
                "недоступно. Это предметная неприменимость с источником, а не пустая клетка. " +
                "СЕМЕЙСТВО path — массив компонентов вдоль кривой (o3d_curvePartArray=40): тогда Count1 несёт " +
                "IPathPattern.Count, Step1 — IPathPattern.Step, а curve_count и by_step читаются отдельно; " +
                "Step1 при by_step=false равно 0, потому что шаг там вычисляет модель. " +
                "СЕМЕЙСТВО table — массив операций по таблице (o3d_TablePattern=522): readout несёт " +
                "table_file_name, points_type (ksPParamCoord), orientation_type, save_initial_orientation, " +
                "table_file_exists (существует ли файл СЕЙЧАС), table_file_points_mm и table_file_read_failure. " +
                "Координаты в table_file_points_mm прочитаны ИЗ ФАЙЛА сейчас, а не из модели: модель хранит " +
                "путь к файлу и перечитывает его при открытии и перестроении (измерено; при удалённом или " +
                "перенесённом файле копии исчезают, а Count1 может сохраниться). " +
                "Путь к файлу из МОДЕЛИ проверяется той же политикой корней, что и путь клиента, и UNC " +
                "отвергается: вне разрешённых корней сервер файл не проверяет и не читает — table_file_name " +
                "отдаётся, table_file_exists и table_file_points_mm равны null, причина названа в " +
                "table_file_read_failure и unverified_aspects. Файл в корне только для чтения читается. " +
                "СЕМЕЙСТВО derived — массив компонентов по образцу (o3d_derivPartArray=41): readout несёт " +
                "derived_master_name, derived_master_feature_ref (ссылка на мастер, если он регистрируется " +
                "однозначно), orient_by_sample, allow_nesting, allow_deleted и счётчики. initial_objects — " +
                "исходные компоненты массива (component:-ссылки). AllowNesting/AllowDeleted только читаются: " +
                "справка не описывает, что они разрешают. " +
                "Признак сопоставляется с элементом IModelContainer.FeaturePatterns по имени владельца, " +
                "а не по индексу: КОМПАС переставляет элементы коллекции. Несопоставленный признак — это " +
                "названная причина, а не отказ всего чтения.",
                Sch.Props(("feature_ref", Sch.Ref("#/$defs/reference"))),
                WorkerCommands.PatternRead),

            Mutation("kompas_boolean", "Булева операция над телами",
                "Объединение, разность или пересечение тел с ЯВНОЙ целью и ЯВНЫМ набором инструментов " +
                "(docs/05 SM-15). Адресация — только ссылками из kompas_list_bodies: ни «текущее окно», " +
                "ни индекс 0, ни порядок коллекции целью не являются. " +
                "Маршрут измерен 18.09.2026 (проба --boolean, прогон b10ffb70b7d24b6497417bc6639581b1, " +
                "PASS 13 · FAIL 0): IModelContainer.Booleans.Add() → IBoolean, поля BaseObject, " +
                "ModifyObjects, BooleanType, SaveCopyModifyObjects, затем Update(). " +
                "РАЗНОСТЬ = ЦЕЛЬ МИНУС ИНСТРУМЕНТЫ (измерено на эталоне: A=[0,40]×[0,30]×[0,20] минус " +
                "B=[20,60]×[0,30]×[0,20] даёт 12000 мм³ с габаритом (0,0,0)…(20,30,20)). " +
                "keep_tools=true оставляет инструменты отдельными телами на прежнем месте: это ДРУГАЯ " +
                "величина, чем объём объединения, и в ответе они не смешиваются. " +
                "ЧЕГО ЯДРО НЕ ДЕЛАЕТ и потому делает сервер: повтор ссылки ядро принимает МОЛЧА и " +
                "потребляет тело дважды, поэтому повтор, цель среди инструментов и ссылка из другой " +
                "детали отвергаются до обращения к КОМПАС. " +
                "ГРАНИЦЫ ЯДРА измерены: контакт по грани и вложенность принимаются, а касание по ребру, " +
                "касание в точке и несвязные тела ОТВЕРГАЮТСЯ (Update()=false) — это честный отказ, а не " +
                "сбой сервера. Результат из нескольких кусков ядро представляет ОДНИМ телом с несколькими " +
                "кусками (multi_body_parts=true), а не телами по числу кусков; поэтому ответ сообщает " +
                "ФАКТИЧЕСКИЙ состав, а не обещанный. Успешный Update() доказательством не считается: " +
                "состав и объёмы перечитываются с модели.",
                Sch.Props(
                    ("target_body_ref", Sch.Ref("#/$defs/reference")),
                    ("tool_body_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Тела-инструменты из kompas_list_bodies. Непустой список, без повторов и без тела-цели.",
                        1, 64, unique: true)),
                    ("operation", Sch.Enum(
                        "union — объединение; difference — цель минус инструменты; intersect — пересечение.",
                        "union", "difference", "intersect")),
                    ("keep_tools", Sch.Bool(
                        "ОБЯЗАТЕЛЬНОЕ поле: политика сохранения инструментов задаётся явно, умолчания " +
                        "нет. true — инструменты остаются отдельными телами на прежнем месте " +
                        "(IBoolean.SaveCopyModifyObjects); false — потребляются операцией. " +
                        "Копия цели не поддерживается: это отдельный режим вне обязательного объёма.")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание СУММАРНОГО объёма тел документа после операции, мм³ "
                        + "(не объём тела-результата: он публикуется отдельной проверкой "
                        + "result_body_volume и служит наблюдением, а не ожиданием)." + DeclaredExpectationRule,
                        0d, 1e18d))),
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.SolidBoolean,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_split", "Разделить тело плоскостью",
                "Разделение тела плоскостью на части (docs/05 SM-16). Возвращается ПОЛНЫЙ список частей, " +
                "каждая со своей ссылкой. Маршрут измерен 18.09.2026 (проба --split, прогон " +
                "124682af57a242728ea765f1aae4816c, PASS 11 · FAIL 0): IModelContainer.SplitSolids.Add() → " +
                "ISplitSolid с единственным содержательным членом CutObjects, затем Update(). " +
                "Отдельного выбора «какие части сохранить» НЕТ и он не нужен: разделение сохраняет ВСЕ " +
                "части по построению — измерено, что брусок 24000 мм³ при плоскости x=10 даёт тела 6000 " +
                "и 18000, сумма 24000, а постороннее тело остаётся нетронутым. Именно это измерение сняло " +
                "блокировку OQ-A18. Плоскость задаётся точкой и нормалью в МОДЕЛЬНЫХ координатах либо " +
                "ссылкой на существующую плоскость; знак нормали на разделение не влияет (измерено " +
                "перестановкой двух точек построения). Успешный Update() доказательством не считается: " +
                "части перечитываются с модели.",
                Sch.Props(
                    ("target_body_ref", Sch.Ref("#/$defs/reference")),
                    ("plane", Sch.Ref("#/$defs/cut_plane")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание суммарного объёма частей, мм³. НЕ единое правило "
                        + "заявленного ожидания: при создании это признак «сверить сумму частей с "
                        + "исходным телом» (сумма частей равна объёму исходного тела, поэтому сверка "
                        + "прошла бы и на бездействии), а при ПРАВКЕ поле отвергается INVALID_ARGUMENT — "
                        + "для состава частей служит expected_part_volumes_mm3.", 0d, 1e18d))),
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.SolidSplit,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_cut_by_plane", "Отсечь тело по одну сторону плоскости",
                "Отсечение тела плоскостью с ЯВНЫМ выбором оставляемой стороны (docs/05 SM-16). " +
                "Сторона задаётся знаком s = n·(p − p₀), а не словами «левая/правая»: без системы " +
                "координат это не адрес. Соответствие измерено 18.09.2026 (проба --split, шаг SP.7): при " +
                "нормали (1,0,0) и плоскости x=10 keep_side=positive (s>0) оставляет 18000 мм³ с " +
                "габаритом (10,0,0)…(40,30,20), keep_side=negative (s<0) оставляет 6000 мм³ с габаритом " +
                "(0,0,0)…(10,30,20). Маршрут: IModelContainer.Cuts.Add() → ICut с " +
                "BuildingType=ksCutByPlane, CutObject=плоскость, Direction, затем Update(). " +
                "Посторонние тела в обоих случаях остаются нетронутыми.",
                Sch.Props(
                    ("target_body_ref", Sch.Ref("#/$defs/reference")),
                    ("plane", Sch.Ref("#/$defs/cut_plane")),
                    ("keep_side", Sch.Enum(
                        "Оставляемая сторона по знаку s = n·(p − p₀): positive — s>0 (сторона, куда " +
                        "смотрит нормаль), negative — s<0.",
                        "positive", "negative")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма остатка, мм³." + DeclaredExpectationRule, 0d, 1e18d))),
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.SolidCutByPlane,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_reposition", "Перенести или повернуть тело",
                "Перенос тела на вектор и поворот вокруг оси (docs/05 SM-17). Маршрут измерен 18.09.2026 " +
                "(проба --reposition, прогон 929f08886f1348fe921943052a4026b0, PASS 10 · FAIL 0): " +
                "IModelContainer.BodyRepositions.Add() → IBodyReposition, RepositionBody=тело, затем Update(). " +
                "ЗАПИСЬ ИДЁТ ДОКУМЕНТИРОВАННЫМИ ПАРАМЕТРАМИ РАЗМЕЩЕНИЯ, А НЕ МАТРИЦЕЙ (перемерено 19.09.2026, " +
                "проба --reposition-params, прогон a336120926fc4652a8bf737562568271, шаг RP.25): Position.OrientationType " +
                "= ksEulerCorners + LocalCSParameters → ILocalCSEulerParam (тройка углов; порядок спряжения PNR, " +
                "единицы — градусы) и Position.ParameterType = ksPDisplace + Parameters → IPoint3DParamDisplace " +
                "(перенос). Матрица 4×4 раскладывается на ориентацию и перенос; перенос пишется ВСЕГДА, даже " +
                "нулевой, иначе у признака остался бы чужой тип параметров точки. ПОЧЕМУ НЕ МАТРИЦЕЙ: документ " +
                "хранит ПАРАМЕТРЫ ориентации, поэтому матричный вид (InitByMatrix3D) не переживает переоткрытия — " +
                "у записанного поворота после save→close→reopen GetVector(OX) отдаёт (1,0,0) при габарите, " +
                "поворот подтверждающем (RP.16), WriteToFile даёт единичную матрицу (RP.18), и верное чтение " +
                "живёт ровно до следующего открытия (RP.20). " +
                "ВАЖНО И ИЗМЕРЕНО: маршруты из 12 чисел и SetDisplacementByAxis принимаются с Update()=true и " +
                "тело НЕ двигают (OQ-A19). Поэтому сервер перечитывает положение после вызова и сверяет его с " +
                "заданным ПО МАТРИЦЕ, а не по числам: параметризация углами неоднозначна, и равенство тройки " +
                "отвергло бы верную запись. «Успех без движения» возвращается как NO_GEOMETRY_CHANGE, а не как " +
                "выполненная операция: отказ называет код placement_not_applied, requested_matrix, " +
                "bbox_before, тела после и LIMIT — документированного способа заставить ядро применить " +
                "положение сверх параметров размещения нет. На выпущенной сборке 0.20.0 перенос и поворот " +
                "проверены на «Цилиндре» и прошли. " +
                "Правило знака измерено: правое правило вокруг направления оси, (x,y) → (−y,x) для +90° " +
                "вокруг Z. Точка оси учитывается: поворот +90° вокруг Z через (5,0,0) переводит брусок " +
                "[10,30]×[0,10]×[0,5] в (−5,5,0)…(5,25,5). Ось задаётся ЛИБО axis_direction_mm, ЛИБО " +
                "axis_point2_mm — обе сразу или ни одной это ошибка. Объём и число тел сохраняются, " +
                "меняется положение только выбранного тела. Правка параметра применяется к ИСХОДНЫМ " +
                "входам, а не к текущему положению (измерено: повторная запись того же вектора оставляет " +
                "положение прежним, обнуление возвращает тело домой).",
                Sch.Props(
                    ("target_body_ref", Sch.Ref("#/$defs/reference")),
                    ("kind", Sch.Enum("translate — перенос; rotate — поворот вокруг оси.", "translate", "rotate")),
                    ("vector_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
                    ("axis_point_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
                    ("axis_direction_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
                    ("axis_point2_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
                    ("angle_deg", Sch.Nullable(Sch.Num(
                        "Угол поворота в ГРАДУСАХ. Знак — правое правило вокруг направления оси. " +
                        "Обязателен при kind=rotate, запрещён при kind=translate.", -360d, 360d))),
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.SolidReposition,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_move_faces", "Переместить грани тела",
                "Прямое моделирование: грани тела сдвигаются вдоль своей нормали на заданное расстояние (SM-24, " +
                "профиль direct-faces-v1). Маршрут документирован - ISurfaceContainer (получается у IPart7) → " +
                "FaceMovers.Add() → IFaceMover.SetFaces(Faces, TangentFaces) + Offset + Direction → " +
                "IModelObject.Update(). НАПРАВЛЕНИЕ НЕ ЗАДАЁТСЯ ВЕКТОРОМ: в справке Direction - логический признак " +
                "«Сменить направление», поэтому сторона называется полем reverse, а фактическая сторона " +
                "сообщается в observed_offset_mm со знаком (положительное - объём вырос). " +
                "УСПЕХ ПОДТВЕРЖДАЕТСЯ ЧИСЛАМИ, А НЕ Update()=true: объём после сравнивается с V + d·A, площадь - " +
                "с F + P·d (A - суммарная площадь названных граней, P - их периметр), d - измеренное смещение. " +
                "Расхождение, отсутствие изменения объёма при Update()=true и несозданная операция - отказы с " +
                "details, а не успех. ПУСТОЙ СПИСОК ГРАНЕЙ, НУЛЕВОЕ СМЕЩЕНИЕ И ГРАНЬ ЧУЖОГО ТЕЛА ОТВЕРГАЮТСЯ ДО " +
                "COM: измерено, что SetFaces с пустым массивом возвращает false, а Offset = 0 принимается и " +
                "ничего не меняет. СМЕЩЕНИЕ, СНИМАЮЩЕЕ ТЕЛО С СЕБЯ, ОТВЕРГАЕТСЯ ДО COM (режим без " +
                "tangent_group): если ожидание V + d·A не больше нуля, отказ GEOMETRY_FAILED без создания " +
                "признака - ядро такой ход принимает и оставляет вырожденное тело с признаком в дереве. " +
                "Все грани одного вызова принадлежат ОДНОМУ телу: иначе «на сколько сдвинулось» " +
                "перестаёт быть одним числом. tangent_group передаётся в SetFaces как TangentFaces: true " +
                "дополняет названный набор цепочкой касательных граней, а её размер читается из " +
                "IFaceMover.Faces и сообщается в tangent_faces_moved. В этом режиме объём НЕ предсказывается " +
                "формулой V + d·A (набор шире названного) и успех подтверждается признаками: объём изменился, " +
                "число граней и тел прежнее, набор вырос; уровень ответа - call_returned. Если касательных " +
                "соседей нет, ответ - успех с предупреждением tangent_faces_none. ГРАНЬ С КАСАТЕЛЬНЫМИ СОСЕДЯМИ " +
                "БЕЗ tangent_group - ДВЕ ИЗМЕРЕННЫЕ ВЕТКИ, и ветку выбирает ядро, а не сервер. Ядро приняло " +
                "смещение (плоская грань, касательная к скруглениям): оно двигает и соседей, поэтому измеренное " +
                "смещение БОЛЬШЕ запрошенного - успех с предупреждением implicit_tangent_faces_moved и уровнем " +
                "call_returned (объём и площадь не предсказываются). Ядро отказало (грань самого скругления - " +
                "цилиндр, касательный двум плоскостям: сдвиг одного цилиндра оставляет соседей на месте): отказ " +
                "GEOMETRY_FAILED с кодом КОМПАС в details (ИЗМЕРЕНО 33, «Объекты пересекаются с ошибкой») и " +
                "подсказкой повторить с tangent_group=true; модель при этом не тронута - ревизия и объём прежние, " +
                "признака в дереве не осталось (details.feature_left_in_tree=false). Меньший ход и нулевой объём " +
                "после перемещения остаются отказами в обеих ветках. Тело без истории построения (импорт STEP) " +
                "обрабатывается так же: операция адресует грани и тело, а не признаки дерева.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("face_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Перемещаемые грани ОДНОГО тела — ссылки face: из kompas_read_topology. Список " +
                        "обязан быть НЕПУСТЫМ и без повторов; грань другого тела отвергается с " +
                        "details.body_index. Позиции в коллекции не принимаются — они не постоянные " +
                        "идентификаторы.",
                        1, 64)),
                    ("offset_mm", Sch.Num(
                        "Смещение вдоль нормали грани, мм. Ненулевое и конечное: ноль отвергается до " +
                        "COM, потому что принимается и ничего не меняет. Знак стороны не назначает — " +
                        "сторону выбирает reverse, а фактическое смещение сообщается в " +
                        "observed_offset_mm.", -1e6d, 1e6d)),
                    ("reverse", Sch.Nullable(Sch.Bool(
                        "Сторона перемещения — IFaceMover.Direction, признак «Сменить направление». " +
                        "ИЗМЕРЕНО на одной грани бруска обеими сторонами: false уводит грань ПРОТИВ " +
                        "внешней нормали (объём падает), true — по нормали. Фактическое смещение со " +
                        "знаком всё равно сообщается в observed_offset_mm. Без поля — false.",
                        false))),
                    ("tangent_group", Sch.Nullable(Sch.Bool(
                        "Касательные грани — IFaceMover.SetFaces(Faces, TangentFaces): true дополняет " +
                        "названный набор цепочкой касательных граней. Размер итогового набора читается из " +
                        "IFaceMover.Faces и сообщается в tangent_faces_moved; объём в этом режиме не " +
                        "предсказывается (V + d·A относится к названным граням), а успех подтверждается " +
                        "признаками. Нет касательных соседей — успех с предупреждением tangent_faces_none. " +
                        "Без поля — false.", false))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма детали после перемещения, мм³. С ним проверка " +
                        "численная, без него объём всё равно сверяется с V + d·A." +
                        DeclaredExpectationRule, 0d, 1e18d))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.MoveFaces,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_delete_faces", "Удалить грани тела",
                "Прямое моделирование: грани тела удаляются без правки дерева построения (SM-24, профиль " +
                "direct-faces-v1). Маршрут документирован - ISurfaceContainer (получается у IPart7) → " +
                "FaceRemovers.Add() → IFaceRemover.Faces + SaveBody → IModelObject.Update(). ДВА РЕЖИМА: " +
                "open_shell (SaveBody = false) оставляет оболочку - объём 0, граней меньше на число названных; " +
                "keep_body (SaveBody = true) обязан сохранить тело твёрдым. ИЗМЕРЕНО НА БРУСКЕ 40x30x20: при " +
                "SaveBody = true все шесть граней дают Update() = false и тело не меняется, поэтому keep_body " +
                "отвечает отказом GEOMETRY_FAILED с details, а не успехом; вылечиваемость другой геометрии не " +
                "измерялась, и обещаний про неё инструмент не даёт. УСПЕХ ПОДТВЕРЖДАЕТСЯ ЧИСЛАМИ: число граней " +
                "уменьшилось ровно на число названных, в режиме open_shell объём стал нулевым и площадь " +
                "уменьшилась, в режиме keep_body объём не нулевой. Update() = true без изменения и Update() = " +
                "false - отказы с details. ОТКАЗЫ ДО COM: пустой список граней, повторы, недокументированный " +
                "режим, список, покрывающий ВСЕ грани тела, и грани разных тел. Тело без истории построения " +
                "проверяется отдельным нарядом DIRECT_FACES_NO_HISTORY, сохранение-переоткрытие в этот " +
                "инструмент не входит.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("face_refs", Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Удаляемые грани ОДНОГО тела — ссылки face: из kompas_read_topology. Список обязан " +
                        "быть НЕПУСТЫМ, без повторов и НЕ покрывать все грани тела: удаление всех граней " +
                        "оставляет пустоту, а не тело и не оболочку.",
                        1, 64)),
                    ("mode", Sch.Nullable(Sch.Enum(
                        "Режим удаления — IFaceRemover.SaveBody. open_shell: false, тело становится оболочкой " +
                        "(объём 0). keep_body: true, тело обязано остаться твёрдым; ИЗМЕРЕНО, что на бруске " +
                        "все шесть граней дают Update() = false, поэтому режим отвечает отказом " +
                        "GEOMETRY_FAILED с details. Без поля — open_shell.",
                        "open_shell", "keep_body"))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.DeleteFaces,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_restore_faces", "Восстановить поверхность по грани",
                "Прямое моделирование: из названной грани создаётся поверхность (SM-24.restore_faces.by_face, " +
                "профиль direct-faces-v1). Маршрут документирован - ISurfaceContainer (получается у IPart7) → " +
                "RestoredSurfaces.Add() → IRestoredSurface.Face («исходная грань поверхности») → " +
                "IModelObject.Update(). ЧТО ИМЕННО ДЕЛАЕТСЯ: восстановленная поверхность - ОТДЕЛЬНЫЙ объект, " +
                "поэтому успех подтверждается появлением нового объекта (тел стало на одно больше), а НЕ " +
                "возвратом объёма. ИЗМЕРЕНО: оболочка после восстановления поверхности остаётся оболочкой, " +
                "объём не возвращается - это ограничение маршрута (LIMIT), а не отказ вызова, и в ответе оно " +
                "названо. Отказы до COM: пустая ссылка на грань, недокументированный режим, грань не из этого " +
                "документа. Update() = false и Update() = true без нового объекта - отказы с details.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("face_ref", Sch.Ref("#/$defs/reference")),
                    ("mode", Sch.Nullable(Sch.Enum(
                        "Способ восстановления. Документирован единственный — by_face (IRestoredSurface.Face). " +
                        "Без поля — by_face.",
                        "by_face"))),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision"))),
                WorkerCommands.RestoreFaces,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_get_feature", "Параметры признака",                            "Что сервер видит в определении существующего признака: семейство, имя, стороны выдавливания с условием " +
            "конца и глубиной, тонкая стенка, параметры фаски (катеты, transfer, а когда доступен маршрут чтения " +
            "угла - угол и способ построения), скругление и родное отверстие, параметры ВРАЩЕНИЯ (угол, " +
            "направление, состояние оси, вид операции), состояние (IsValid, excluded, rollback, objectError), " +
            "updateStamp и владелец. СЕМЕЙСТВО ВЫДАВЛИВАНИЯ ЧИТАЕТСЯ С ЭЛЕМЕНТА ДЕРЕВА: у базового " +
            "выдавливания и бобышки он несёт тип 25, поэтому по живой ссылке оба дают boss_extrusion; " +
            "base и boss различают операция создания, имя и геометрия, а не поле семейства. " +
            "Уровень чтения - structure_checked, когда параметры семейства и состояние " +
            "признака прочитаны, иначе call_returned с названным непрочитанным: это перечитывание модели, а не " +
            "доказательство геометрии. ПУСТОЕ ПОЛЕ ОЗНАЧАЕТ «НЕ ПРОЧИТАНО», А НЕ НОЛЬ: ноль вместо неудавшегося " +
            "чтения не подставляется, непрочитанные поля перечислены поимённо с причиной (поле угла фаски пусто, " +
            "когда маршрут чтения недоступен или фасок несколько). Признак вращения сопоставляется с коллекцией " +
            "вращений по СОСТАВУ; при 0 или нескольких совпадениях rotated = null и в unverified_aspects " +
            "добавляется rotation_not_matched - «не сопоставлено», а не «ноль». Несопоставленный признак семейства " +
            "- названная причина solid_feature_not_matched, а не отказ чтения: имя, IsValid и updateStamp читаются " +
            "и без параметров семейства. ЧЕТЫРЕ СЕМЕЙСТВА ОПЕРАЦИЙ НАД ТЕЛАМИ - булева операция, разделение, " +
            "отсечение, изменение положения - лежат в блоке solid и опознаются по типу признака в дереве: " +
            "solid.operation и solid.keep_tools (вид операции, сохранение инструмента телом), solid.plane (опора " +
            "разделения или отсечения: point_mm, единичная нормаль normal_mm и три точки point1_mm…point3_mm, из " +
            "которых нормаль выведена), solid.keep_side (true - сторона нормали). ИЗМЕНЕНИЕ ПОЛОЖЕНИЯ: читаются ВСЕ " +
            "поля преобразования, кроме ТОЧКИ ОСИ. reposition_kind - translate либо rotate; reposition_vector_mm - " +
            "вектор переноса (у поворота null и назван неприменимым); reposition_axis_direction_mm и " +
            "reposition_angle_deg - единичное направление оси и угол в градусах (у переноса null). " +
            "reposition_axis_point_mm НЕ ЧИТАЕТСЯ: всегда null и всегда названо в unreadable_parameters (у поворота " +
            "«не читается», у переноса «неприменимо»), поэтому kompas_update_feature требует точку оси в запросе. " +
            "Признак с матричным способом размещения не читается молча: все пять полей названы непрочитанными, это " +
            "отказ, а не нули (матричный способ не переживает save → close → reopen). При частичном чтении в " +
            "unverified_aspects добавляется solid_params_partly_unreadable. СЕМЕЙСТВА sweep, loft И shell лежат в " +
            "одноимённых блоках; признак опознаётся по виду определения, а не по номеру типа в дереве - они " +
            "расходятся, поэтому принимаются оба вида. sweep: shift_mode (parallel/keep_angle/orthogonal), " +
            "section_count, path_part_count, path_length_mm; operation_result может быть null с причиной " +
            "evolution_operation_result_not_read. loft: building (auto/by_normal/by_object/cupola), closed, " +
            "section_count, couplings_count; признак сопоставляется с элементом коллекции ПО ПОРЯДКУ среди " +
            "односемейных, при несопоставлении все поля null с причиной loft_not_matched. loft.section_refs - " +
            "СЕЧЕНИЯ КАК ССЫЛКИ, выведенные из определения признака: это единственная валюта правки элемента по " +
            "сечениям, ссылка от создания умирает на первой мутации документа, kompas_rebuild отзывает все ссылки " +
            "документа целиком, а перечислить эскизы отдельным инструментом продукт не умеет (kompas_list_features " +
            "отдаёт только элементы операций). Пустой список означает «в определении сечений нет», null - «не " +
            "прочитано». shell: thickness_mm, thin_direction (inward/outward) и removed_face_count читаются ДВУМЯ " +
            "маршрутами, расхождение половин называется shell_halves_disagree и не сглаживается. " +
            "shell.removed_face_refs - снятые грани как ссылки: в топологии тела этих граней НЕТ, " +
            "kompas_read_topology их не отдаёт, а набор снимаемых граней - вход правки. Значение вне объявленного " +
            "набора отдаётся ЧИСЛОМ, а не подменяется именем и не превращается в null. УСЛОВНОЕ ИЗОБРАЖЕНИЕ РЕЗЬБЫ " +
            "(семейство thread) лежит в блоке thread: nominal_diameter_mm, pitch_mm, length_mm, internal " +
            "(внутренняя - только чтение), left_hand, auto_diameter и auto_length читаются через API7 тем же " +
            "маршрутом, которым признак пишется, на v24 и выше; base_kind всегда «unknown» - вид базового объекта " +
            "при чтении не отдаётся. designation, standard и limit_points (две граничные точки на оси, по три " +
            "координаты, мм модели) документированы только с КОМПАС v25: на v24 все три поля null, а причина с " +
            "номером подключённой версии лежит в verification.unverified_aspects и не выдаётся за пустое " +
            "обозначение. Признак, не сопоставленный с объектом API7 (thread_name_unreadable, " +
            "thread_object_not_found, thread_parameters_unavailable), отдаёт thread = null с той же причиной в " +
            "unverified_aspects. ССЫЛКА НА ОПОРНЫЙ ЭСКИЗ " +
            "публикуется в необязательном sketch_ref тем же помощником и в той же форме, что у " +
            "kompas_list_features, поэтому один эскиз получает ОДИН живой адрес от обоих инструментов. Поле " +
            "заполнено только у семейств выдавливания; где ссылка не получена - null и строка " +
            "sketch_reference_not_resolved в unverified_aspects с причиной. У признаков ВЫДАВЛИВАНИЯ сторона " +
            "материала в координатах детали выводится из записанного направления и прочитанной нормали плоскости " +
            "эскиза - тем же правилом, что у kompas_extrude: material_toward и material_toward_source " +
            "(sketch_normal_rule), нормаль в material_toward_sketch_normal; когда направление или нормаль не " +
            "читаются, причина идёт в unverified_aspects.",
                Sch.Props(("feature_ref", Sch.Ref("#/$defs/reference"))),
                WorkerCommands.GetFeature),

            ReadOnly("kompas_get_sketch_status", "Определённость эскиза",
                                "Отвечает на вопрос «этот эскиз сейчас полностью определён?» - читается тот же агрегированный " +
                "статус системы ограничений, который КОМПАС показывает знаками «+», «−», «!». Маршрут: перенос " +
                "эскиза в API7 и чтение ISketch.ConstraintsState. ЗНАЧЕНИЯ: 1 = fully_defined " +
                "(is_fully_defined=true); 2 = under_defined (false); 0 = unknown (null) - так КОМПАС отвечает, " +
                "когда состояние не установлено, в частности на пустом эскизе; значение вне объявленного " +
                "перечисления тоже unknown. Значение 3 (ksStateUnresolvedRedundancy) на живой модели НЕ получено, " +
                "поэтому публикуется консервативно как unknown с причиной unresolved_redundancy_not_verified: " +
                "объявленное состояние не выдаётся за измеренное. ЧИСЛА СТЕПЕНЕЙ СВОБОДЫ НЕТ: маршрут отдаёт " +
                "состояние, а не счётчик, поэтому degrees_of_freedom всегда null и никогда не вычисляется из числа " +
                "размеров. ЧТО НЕ ДОКАЗЫВАЕТСЯ: координаты, ширина/высота/радиус при создании, замкнутость контура, " +
                "успешное выдавливание и корректный объём «+» не подтверждают, а «+» не доказывает, что эскиз " +
                "удобно параметризован. ЧТЕНИЕ НЕ МЕНЯЕТ МОДЕЛЬ: пятикратное чтение не изменило объём и счётчики " +
                "топологии, поэтому вызов не входит в режим правки, не открывает сеанс на эскизе, не перестраивает " +
                "документ и не меняет ревизию. ПАРАМЕТРИЧЕСКИЙ РЕЖИМ ДОКУМЕНТА ЗДЕСЬ НЕ ЧИТАЕТСЯ, и это названное " +
                "решение: член IKompasDocument2D1.ParametricMode доступен только у документа ФРАГМЕНТА эскиза, а " +
                "тот существует лишь внутри сеанса правки; открывать сеанс только ради чтения нельзя, потому что " +
                "сеанс на эскизе НЕ нейтрален для наблюдения - сохранение, следующее за открытым и закрытым " +
                "сеансом, несёт ДРУГОЕ состояние ограничений (1 → 2 после переоткрытия) при неизменных списке " +
                "ограничений, ревизии и объёме. Режим публикует kompas_list_sketch_constraints, который этот сеанс " +
                "открывает и без того. ЗАПИСЬ ОГРАНИЧЕНИЙ ЕСТЬ: наложить - kompas_create_sketch_constraint, " +
                "прочитать - kompas_list_sketch_constraints, снять - kompas_delete_sketch_constraint. Этот вызов " +
                "остаётся ЧТЕНИЕМ и не перемещает объекты ради получения «+». Полная определённость по-прежнему НЕ " +
                "требуется от выдавливания, вращения или завершения эскиза. ГРАНИЦА: агрегатное состояние НЕ " +
                "отвечает ни на один отрезок с двумя закреплёнными концами (остаётся 2 и до, и после переоткрытия), " +
                "ни на контур, СЛИТЫЙ С ВЫДАВЛИВАНИЕМ (тоже 2). Состояние 1 ДОСТИГАЕТСЯ и переживает переоткрытие " +
                "на контуре из четырёх отрезков БЕЗ выдавливания с полным набором ограничений. СОСТОЯНИЕ МОЖЕТ БЫТЬ " +
                "НЕАКТУАЛИЗИРОВАННЫМ: вызов не открывает сеанс на эскизе и отдаёт состояние, которое несёт документ. " +
                "Измерено на сохранённых моделях: сразу после открытия все эскизы читались 2, а после " +
                "kompas_list_sketch_constraints ТОГО ЖЕ эскиза - 1 (на другой модели измерено обратное направление). " +
                "Актуализирует состояние только сеанс на эскизе, а он сам меняет состояние, которое унесёт следующее " +
                "сохранение, поэтому не читайте ограничения между последней правкой эскиза и сохранением, если флаг " +
                "важен. Документированного способа пересчитать состояние без входа в редактирование справка не " +
                "называет; граница названа в limitations (state_may_be_stale_until_constraints_are_read).",
                Sch.Props(("sketch_ref", Sch.Ref("#/$defs/reference"))),
                WorkerCommands.SketchStatus,
                requiresOperationId: false),

            Mutation("kompas_update_feature", "Изменить параметр признака",
                                                                "Правка существующего признака на месте, без удаления и пересоздания. СЕМЕЙСТВА И " +
                                "ПОЛЯ. Выдавливание: depth_mm и/или end_condition и/или sketch_ref (уклон и тонкая " +
                                "стенка сохраняются как прочитаны). Фаска: distance1_mm, distance2_mm, direction, " +
                                "angle_deg. Вращение: rotation_angle_deg, rotation_direction. Скругление: " +
                                "radius_mm, edge_refs, base_object_refs. Отверстие: diameter_mm и поля СВОЕГО " +
                                "режима (depth_mm у blind_flat, counterbore_* у through_counterbore, countersink_* " +
                                "у through_countersink). Кинематическая операция: shift_mode. Элемент по сечениям: " +
                                "section_refs, couplings. Оболочка: thickness_mm, thin_inward, face_refs. Ребро: " +
                                "draft_angle_deg, thickness_mm, symmetric (side и segment_index объявлены и " +
                                "ОТВЕРГАЮТСЯ по имени: сеттер есть, числового подтверждения нет). Булева " +
                                "операция: operation. Разделение: plane. Отсечение: plane и keep_side. Изменение " +
                                "положения: reposition_kind и поля reposition_*. ПОЛЯ ПРИНАДЛЕЖАТ СВОЕМУ СЕМЕЙСТВУ: " +
                                "поле чужого семейства отвергается INVALID_ARGUMENT, в details - foreign_fields. " +
                                "Угол вращения задаётся rotation_angle_deg: у фаски angle_deg означает угол фаски, " +
                                "поэтому angle_deg на вращении отвергается INVALID_ARGUMENT. ПОЛНОТА ЗАПРОСА: у " +
                                "булевой операции, разделения, отсечения и изменения положения определение " +
                                "перечисляется ЦЕЛИКОМ - недостающее не додумывается из состояния модели. Порядок " +
                                "работы: прочитать признак (kompas_get_feature), подставить прочитанное, изменить " +
                                "нужное поле. Исключение - ТОЧКА ОСИ ПОВОРОТА не читается и не публикуется, поэтому " +
                                "запрос несёт её сам; остальные поля преобразования подставляются (reposition_kind, " +
                                "reposition_vector_mm, reposition_axis_point_mm, reposition_axis_direction_mm, " +
                                "reposition_angle_deg). АДРЕС ПРИЗНАКА: признак находится по позиции среди " +
                                "признаков ТОГО ЖЕ ТИПА в дереве; если таких признаков больше, чем элементов в " +
                                "коллекции, вызов отвергается CAPABILITY_UNAVAILABLE до правки - позиция перестала " +
                                "быть индексом, и запись ушла бы в чужой признак (так бывает у изменения положения, " +
                                "где тот же тип носит вспомогательная «Копия тела»). Вращение сопоставляется по " +
                                "СОСТАВУ (угол и направление), скругление - по составу входов, отверстие - по " +
                                "ЕДИНСТВЕННОСТИ отверстия: имя признака идентификатором не является. При нуле или " +
                                "нескольких совпадениях - CAPABILITY_UNAVAILABLE ДО правки: запись в чужой признак " +
                                "испортила бы чужую геометрию. СКРУГЛЕНИЕ: ДВЕ ВАЛЮТЫ ПРАВКИ НАБОРА. edge_refs - " +
                                "полная замена набора рёбрами тела; base_object_refs - собственные входы признака, " +
                                "эта валюта выражает СОКРАЩЕНИЕ. Два поля вместе запрещены, как запрещены radius_mm " +
                                "и edge_refs: иначе ответ не отличил бы «применилось и то, и другое» от " +
                                "«применилось одно из двух». Рёбер углов после создания скругления в топологии НЕТ " +
                                "(углы заняты цилиндрическими гранями), а исходные угловые рёбра отвечают " +
                                "STALE_REFERENCE ещё до правки. РАСШИРЕНИЕ набора (1→2, 2→3) НЕ ВЫРАЖЕНО ни одной " +
                                "валютой: исход - GEOMETRY_FAILED с partial_effects=true и details; правьте СОСТАВ. " +
                                "Исчезновение признака после записи и перестроения - отказ, а не успешная правка. " +
                                "ФАСКА: угол правится вместе с катетом, способ «расстояние и угол» сохраняется, " +
                                "производный катет пересчитывается ядром и НЕ записывается, если клиент не задал " +
                                "его явно; если фаска построена «расстоянием и углом», а angle_deg не задан - " +
                                "CAPABILITY_UNAVAILABLE до правки. ВРАЩЕНИЕ: перепривязка профиля и оси не " +
                                "выполняется, sketch_ref на вращении отвергается. ВЫДАВЛИВАНИЕ: sketch_ref меняет " +
                                "опорный эскиз того же признака; при сквозном вырезании это единственный параметр, " +
                                "подтверждаемый измерением. Значение перечитывается с нового объекта определения, " +
                                "признак сверяется по числу и имени, геометрия - объёмом против " +
                                "expected_volume_mm3. ЭЛЕМЕНТ ПО СЕЧЕНИЯМ: замена цепочек ПОЛНАЯ; если признак " +
                                "несёт цепочки, вызов, меняющий section_refs без couplings, отвергается " +
                                "INVALID_ARGUMENT с кодом couplings_must_be_restated. ПОДТВЕРЖДЕНИЕ: объём " +
                                "перечитывается и сверяется с expected_volume_mm3, у отверстия - с " +
                                "expected_volume_delta_mm3 (снятый материал, объём до минус объём после; знак - " +
                                "часть величины). НЕ МЕНЯЕТСЯ: sketch_ref на кинематической операции - " +
                                "CAPABILITY_UNAVAILABLE; замкнутость элемента по сечениям задаётся только при " +
                                "создании; касательные грани оболочки не выражаются; режим существующего отверстия " +
                                "правкой не меняется, а поле чужого режима отвергается INVALID_ARGUMENT; глубина " +
                                "зенковки производна и записанной не утверждается - в checks публикуется " +
                                "ПРОЧИТАННОЕ с проверкой countersink_depth_derived. ТРУБЧАТЫЙ ЭЛЕМЕНТ: правятся " +
                        "только outer_diameter_mm и inner_diameter_mm; замена траектории (path_ref, " +
                        "sketch_ref, edge_refs) отвергается с советом удалить и создать заново.",
                Sch.Props(
                    ("feature_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("depth_mm", Sch.Nullable(Sch.PositiveMm("Новая глубина",
                        "Только вместе с end_condition=blind."))),
                    ("end_condition", Sch.Nullable(Sch.Enum(
                        "Новое условие конца. through измерен и поддержан только для вырезания.",
                        "blind", "through"))),
                    ("sketch_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("distance1_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый первый катет фаски",
                        "Только для семейства chamfer."))),
                    ("distance2_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый второй катет фаски",
                        "Только для семейства chamfer; без него при правке одного катета фаска "
                        + "остаётся равносторонней."))),
                    ("angle_deg", Sch.Nullable(Sch.Num(
                        "Новый угол фаски, градусы (строго между 0 и 90). При правке угла способ построения «расстояние и " +
                        "угол» сохраняется, а второй катет пересчитывается ядром; производный катет НЕ записывается, если " +
                        "клиент не задал его явно: запись «прежнего» числа закрепила бы устаревшую производную. Если " +
                        "фаска построена «расстоянием и углом», а angle_deg НЕ задан, вызов отвергается " +
                        "CAPABILITY_UNAVAILABLE до правки: иначе способ построения молча сменился бы на два катета и угол " +
                        "потерялся.",
                        0d, 90d))),
                    ("direction", Sch.Nullable(Sch.Bool(
                        "Новая сторона фаски. Только для семейства chamfer. У семейства уклон (draft) это " +
                        "флаг продукта: сторона уклона относительно ТЕЛА переводится в него по нормали " +
                        "основания, поэтому смена одного основания без angle_deg сторону не переворачивает."))),
                    ("base_face_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Новое основание уклона (семейство draft) — плоская грань тела. Взаимоисключающе с " +
                        "base_plane: обе формы сразу или ни одной — INVALID_ARGUMENT до правки. " +
                        "НЕ ПОДДЕРЖИВАЕТСЯ: основание построенного уклона не меняется — " +
                        "CAPABILITY_UNAVAILABLE без изменения модели, признак придётся пересоздать.")),
                    ("base_plane", Sch.Described(
                        Sch.Nullable(PlaneSchema(
                            "Новое основание уклона — плоскость в форме опоры эскиза: base (xy/xz/yz со " +
                            "offset_mm) ЛИБО reference на плоскость вида plane.")),
                        "Новое основание уклона (семейство draft) — плоскость. Взаимоисключающе с " +
                        "base_face_ref. НЕ ПОДДЕРЖИВАЕТСЯ: основание построенного уклона не меняется — " +
                        "CAPABILITY_UNAVAILABLE без изменения модели.")),
                    ("reverse", Sch.Nullable(Sch.Bool(
                        "Новая смена стороны уклона ОТ БАЗОВОЙ ЛИНИИ (семейство draft_from_edges). " +
                        "Отдельное поле, а не direction: у фаски direction — сторона фаски. Измерено: на " +
                        "одном признаке false убирает материал, true добавляет, угол при этом не меняется. " +
                        "Базовая линия, направляющий объект и сторона-грань этим вызовом НЕ правятся: " +
                        "запрос такой правки отвергается по имени поля, а не игнорируется."))),
                    ("radius_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый радиус скругления",
                        "Только для семейства скругления. Признак находится по совпадению радиуса, а не по имени; при " +
                        "неоднозначном совпадении (несколько скруглений с тем же радиусом) вызов отвергается " +
                        "CAPABILITY_UNAVAILABLE ДО правки: записать радиус в чужой признак нельзя. С edge_refs в одном " +
                        "вызове не сочетается."))),
                    ("edge_refs", Sch.Nullable(Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                                                "Новый НАБОР рёбер скругления - ПОЛНАЯ замена набора рёбрами тела; сокращение выражается " +
                        "base_object_refs. Обе валюты сразу и edge_refs с radius_mm не сочетаются: INVALID_ARGUMENT " +
                        "до правки. Рёбра берутся с ЖИВОЙ модели - объект от создания отвечает STALE_REFERENCE. " +
                        "Признак находится по СОСТАВУ входов, и владелец обязан совпасть с feature_ref; при нуле " +
                        "или нескольких совпадениях - CAPABILITY_UNAVAILABLE до правки, кандидаты в details " +
                        "(feature_ref_inputs, matched_owner_inputs). Рёбер углов после создания скругления в " +
                        "топологии НЕТ, поэтому набор правится составом. РАСШИРЕНИЕ (1→2, 2→3) не выражается: " +
                        "полная замена не сохраняет прежнее ребро, исход - GEOMETRY_FAILED с partial_effects=true. " +
                        "Исчезновение признака после записи - отказ, а не успешная правка.",
                        1, 64))),
                    (                        "base_object_refs", Sch.Nullable(Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                                                "Новый НАБОР по СОБСТВЕННЫМ входам признака (семейство скругления) - валюта СОКРАЩЕНИЯ; " +
                        "замена состава выражается и рёбрами тела (edge_refs), поэтому валюты раздельны и вместе не " +
                        "передаются: INVALID_ARGUMENT до правки. Значения - ссылки input:<hex> из " +
                        "fillet.base_object_input_refs ответа kompas_get_feature; edge:<hex> сюда не подставляются, " +
                        "у собственного входа нет строки реестра рёбер. Набор - ПОЛНАЯ замена, пустой список " +
                        "отвергается INVALID_ARGUMENT, РАСШИРЕНИЕ не выражается: новое ребро не является " +
                        "собственным входом. Ссылки привязаны к ревизии: старые отсекаются STALE_REFERENCE.",
                        1, 64))),
                    ("rotation_angle_deg", Sch.Nullable(Sch.Num(
                        "Новый угол ВРАЩЕНИЯ (семейство rotation), градусы. Отдельное поле, а не angle_deg: у фаски " +
                        "angle_deg означает угол фаски, у вращения - угол развёртки, поэтому вызов с angle_deg на " +
                        "признаке вращения отвергается INVALID_ARGUMENT. Пишется только угол: перепривязка профиля и оси " +
                        "существующего вращения не выполняется, sketch_ref на вращении отвергается. Значение больше 360 " +
                        "отвергается: сектор не может занять больше целого оборота. С angle_deg в одном вызове не " +
                        "сочетается.",
                        0.0000001d, 360d))),
                    ("rotation_direction", Sch.Nullable(Sch.Enum(
                        "Новое направление вращения (семейство rotation). reverse ОТВЕРГАЕТСЯ CAPABILITY_UNAVAILABLE: при " +
                        "нём признак не строится вовсе.",
                        "normal", "reverse", "both", "middle_plane"))),
                    ("shift_mode", Sch.Nullable(Sch.Enum(
                                                "Новый режим движения сечения КИНЕМАТИЧЕСКОЙ операции (семейство sweep): parallel - " +
                        "образующая переносится параллельно себе, keep_angle - сохраняет исходный угол с " +
                        "направляющей, orthogonal - плоскость образующей ортогональна направляющей. Режимы " +
                        "РАЗЛИЧИМЫ ТОЛЬКО НА ДУГЕ: на прямой параллельный и ортогональный дают одно тело. Профиль и " +
                        "траектория НЕ меняются: sketch_ref на кинематической операции отвергается " +
                        "CAPABILITY_UNAVAILABLE.",
                        "parallel", "keep_angle", "orthogonal"))),
                    ("section_refs", Sch.Nullable(Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                                                "Новый набор сечений ЭЛЕМЕНТА ПО СЕЧЕНИЯМ (семейство loft) в порядке соединения - ПОЛНАЯ " +
                        "замена, не добавление. Замкнутость правимым параметром НЕ объявлена: запись читается " +
                        "обратно прежним значением, поэтому она задаётся только при создании (kompas_loft.closed). " +
                        "Признак сопоставляется по ПОРЯДКУ среди односемейных, и при расхождении числа признаков в " +
                        "дереве с числом элементов коллекции - CAPABILITY_UNAVAILABLE: адрес не доказан, а править " +
                        "«наугад» значило бы изменить не тот объект.",
                        2, 64))),
                    ("couplings", Sch.Nullable(Sch.Described(
                        (JsonObject)CouplingsSchema.DeepClone(),
                        "Новый набор цепочек соответствия ЭЛЕМЕНТА ПО СЕЧЕНИЯМ (семейство loft) - ПОЛНАЯ " +
                        "ЗАМЕНА. " +
                        (string)CouplingsSchema["description"]! +
                        " ОТСУТСТВИЕ ПОЛЯ - НЕ «оставить как было»: если признак несёт цепочки, а правка " +
                        "меняет section_refs и цепочки не называет, вызов отвергается INVALID_ARGUMENT с " +
                        "кодом couplings_must_be_restated. Присваивание нового набора сечений СБРАСЫВАЕТ " +
                        "цепочки, поэтому проверка стоит ДО записи сечений: после неё молчаливая потеря " +
                        "соответствия была бы неотличима от «признак цепочек не нёс». Пустой список " +
                        "означает «без цепочек»."))),
                    ("thickness_mm", Sch.Nullable(Sch.Num(
                        "Новая толщина стенки ОБОЛОЧКИ (семейство shell), мм. Режим оболочки - ПАРА (толщина, " +
                        "направление), поэтому пишутся ОБА параметра: недостающая половина берётся С МОДЕЛИ, а не из " +
                        "умалчиваемого значения, иначе «изменилось ровно запрошенное» стало бы неотличимо от «изменилось " +
                        "ещё и это». Правка применяется перестроением: без него модель остаётся прежней, хотя запись и " +
                        "принята. Толщина обязана быть положительным конечным числом.",
                        0.0000001d, 1e6d))),
                    ("thin_inward", Sch.Nullable(Sch.Bool(
                        "Новое направление стенки ОБОЛОЧКИ (семейство shell): true - внутрь, false - наружу. Отдельное " +
                        "поле, а не общий direction фаски: у фаски direction - сторона фаски, у оболочки - сторона " +
                        "стенки, и одно имя для двух разных предметов сделало бы ответ неоднозначным. Пишется вместе с " +
                        "thickness_mm: режим - пара."))),
                    ("face_refs", Sch.Nullable(Sch.Arr(
                        Sch.Ref("#/$defs/reference"),
                        "Новый НАБОР удаляемых граней ОБОЛОЧКИ (семейство shell) - ПОЛНАЯ замена, а не добавление: " +
                        "передаётся то, что должно остаться снятым. Грани берутся из kompas_read_topology, а не позиции в " +
                        "коллекции. Пустой список отвергается INVALID_ARGUMENT: при пустом списке операция принимается, а " +
                        "тело не меняется, и такой вызов выглядел бы выполненным. Ссылки привязаны к ревизии документа: " +
                        "после правки перечитайте kompas_get_feature, старые отсекаются STALE_REFERENCE.",
                        1, 64))),
                    ("draft_angle_deg", Sch.Nullable(Sch.Num(
                        "Новый угол уклона РЕБРА (семейство rib), градусы — ksRibDefinition.angle. По модулю " +
                        "меньше 90. Отдельное поле, а не angle_deg: у фаски angle_deg — угол фаски, и одно имя " +
                        "для двух разных углов сделало бы ответ неоднозначным. Уклон РАСШИРЯЕТ ребро, поэтому " +
                        "правка, не изменившая объём, — ОТКАЗ, а не успех.",
                        -90d, 90d))),
                    ("symmetric", Sch.Nullable(Sch.Bool(
                        "Новый режим толщины РЕБРА (семейство rib): true — dtBoth, SetThinParam(2, t, t), " +
                        "материал с ОБЕИХ сторон плоскости эскиза; false — dtNormal, SetThinParam(0, t, 0). " +
                        "Пишется вместе с толщиной: режим — пара, и запись одной половины сделала бы " +
                        "«изменилось ровно запрошенное» неотличимым от «изменилось ещё и это». Без поля режим " +
                        "остаётся прочитанным с модели."))),
                    ("side", Sch.Nullable(Sch.Int(
                        "Положение РЕБРА (семейство rib). Поле объявлено, но значение ОТВЕРГАЕТСЯ именованным " +
                        "отказом CAPABILITY_UNAVAILABLE: сеттер в документации есть (ksribdefinition_props.html, " +
                        "ksapi_irib_setside.html), но подтвердить правку числом нечем — объём зеркального ребра " +
                        "тот же. Пересоздайте ребро с нужным положением.",
                        0, 3))),
                    ("segment_index", Sch.Nullable(Sch.Int(
                        "Направляющий сегмент уклона РЕБРА (семейство rib). Объявлен и ОТВЕРГАЕТСЯ по имени по " +
                        "той же причине, что side: документированный сеттер есть, числового подтверждения нет.",
                        0, 4096))),
                    ("reposition_kind", Sch.Nullable(Sch.Enum(
                        "Вид преобразования (семейство reposition) - правка признака изменения положения. Обязателен: без " +
                        "вида непонятно, что менять. Повторный kompas_reposition этому не замена: он создаёт ВТОРОЙ " +
                        "признак и накапливает смещение, тогда как правка меняет параметры существующего признака " +
                        "относительно его ИСХОДНЫХ входов.",
                        "translate", "rotate"))),
                    ("reposition_vector_mm", Sch.Nullable(Sch.Described(
                        Sch.Ref("#/$defs/vector3"),
                        "Новый вектор переноса, мм, модельные координаты. Обязателен для translate."))),
                    ("reposition_axis_point_mm", Sch.Nullable(Sch.Described(
                        Sch.Ref("#/$defs/vector3"),
                        "Новая точка на оси поворота, мм. Обязательна для rotate."))),
                    ("reposition_axis_direction_mm", Sch.Nullable(Sch.Described(
                        Sch.Ref("#/$defs/vector3"),
                        "Новое направление оси поворота. Взаимоисключающе с reposition_axis_point2_mm."))),
                    ("reposition_axis_point2_mm", Sch.Nullable(Sch.Described(
                        Sch.Ref("#/$defs/vector3"),
                        "Новая вторая точка оси поворота. Взаимоисключающе с reposition_axis_direction_mm."))),
                    ("reposition_angle_deg", Sch.Nullable(Sch.Num(
                        "Новый угол поворота (семейство reposition), градусы. Обязателен для rotate. " +
                        "Отдельное поле, а не angle_deg: у фаски тот член означает угол фаски, у " +
                        "вращения — угол развёртки, у изменения положения — угол поворота тела. Одно " +
                        "имя для трёх разных величин сделало бы ответ неоднозначным.",
                        -360d, 360d))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                                                "Аналитическое ожидание объёма после правки; без него правка не подтверждается " +
                        "геометрически. У семейства reposition объём - ИНВАРИАНТ жёсткого преобразования, поэтому " +
                        "там он подтверждает лишь жёсткость, а положение подтверждает expected_bbox_mm." + DeclaredExpectationRule,
                        0d, 1e18d))),
                    ("expected_bbox_mm", Sch.Nullable(Sch.Ref("#/$defs/bbox"))),
                    ("plane", Sch.Nullable(Sch.Described(
                        Sch.Ref("#/$defs/cut_plane"),
                        "Новая опора признака РАЗДЕЛЕНИЯ (семейство split) или ОТСЕЧЕНИЯ (семейство cut_by_plane). Форма " +
                        "та же, что у одноимённого поля kompas_split и kompas_cut_by_plane. Правка идёт переносом ТРЁХ " +
                        "ТОЧЕК ПОСТРОЕНИЯ СОБСТВЕННОЙ опоры признака; подстановка ДРУГОЙ, заново построенной плоскости " +
                        "результата НЕ даёт, поэтому plane_ref на признаке разделения и отсечения отвергается " +
                        "CAPABILITY_UNAVAILABLE: доказать, что ссылка указывает именно на опору ЭТОГО признака, нечем. " +
                        "Плоскость при правке НЕ создаётся - опора берётся у самого признака, поэтому документ не " +
                        "накапливает неиспользованные плоскости. Определение перечисляется ЦЕЛИКОМ: plane обязателен и " +
                        "для разделения, и для отсечения, а неполный запрос отвергается INVALID_ARGUMENT до обращения к " +
                        "КОМПАС."))),
                    ("keep_side", Sch.Nullable(Sch.Enum(
                        "Новая оставляемая сторона для семейства cut_by_plane: positive - s > 0, negative - s < 0, где s " +
                        "= n·(p − p₀). Обязательна вместе с plane: сторона - такой же параметр признака, как опора, и не " +
                        "читается обратно с живого признака.",
                        "positive", "negative"))),
                    ("target_body_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("expected_part_volumes_mm3", Sch.Nullable(Sch.Arr(
                        Sch.Num("Объём части, мм³.", 0d, 1e18d),
                                                "Аналитическое ожидание объёмов ЧАСТЕЙ после правки разделения (семейство split) - " +
                        "единственная величина, которая эту правку подтверждает: сумма объёмов частей при правке не " +
                        "меняется, поэтому сохранение объёма - инвариант, а не подтверждение. Сопоставление по " +
                        "допуску объёма и с учётом кратности: каждому ожиданию своё тело, одно тело не закрывает " +
                        "два ожидания, порядок частей не важен. Несовпадение - отказ NO_GEOMETRY_CHANGE с " +
                        "partial_effects и фактическим составом в details. Минимум два значения.",
                        2, 64))),
                    ("operation", Sch.Nullable(Sch.Enum(
                        "Новый ВИД существующей булевой операции (семейство boolean). Правка применяется записью вида и " +
                        "перестроением: запись без перестроения геометрию не меняет. Объём разности и объём пересечения " +
                        "могут быть РАВНЫ, поэтому объявляйте ещё и expected_bbox_mm - габарит различает стороны, одного " +
                        "объёма здесь мало. Опорные тела существующей операции НЕ меняются: набора инструментов среди " +
                        "полей правки нет.",
                        "union", "difference", "intersect"))),
                    ("pattern", Sch.Nullable(Sch.Obj(
                        "pattern_edit",
                        Array.Empty<string>(),
                        Sch.Props(
                            ("count1", Sch.Nullable(Sch.Int(
                                "Новое число экземпляров по первому направлению. У массива по сетке - по оси 1, у " +
                                "кругового - в РАДИАЛЬНОМ направлении. Минимум 1.",
                                1, 1_000_000))),
                            ("count2", Sch.Nullable(Sch.Int(
                                "Новое число экземпляров по второму направлению. У массива по сетке - по оси 2, у " +
                                "кругового - в КОЛЬЦЕВОМ направлении. Минимум 1.",
                                1, 1_000_000))),
                            ("step1_mm", Sch.Nullable(Sch.PositiveMm(
                                "Новый шаг по первому направлению",
                                "У кругового это РАДИАЛЬНЫЙ шаг."))),
                            ("step2_mm", Sch.Nullable(Sch.PositiveMm(
                                "Новый шаг по второму направлению массива ПО СЕТКЕ",
                                "У кругового неприменим: там второе направление кольцевое, и его " +
                                "шаг — step2_deg. Смешение единиц отвергается INVALID_ARGUMENT до " +
                                "мутации."))),
                            ("step2_deg", Sch.Nullable(Sch.Num(
                                "Новый УГЛОВОЙ шаг кольцевого направления кругового массива, " +
                                "ГРАДУСЫ. У массива по сетке неприменим (там Step2 — миллиметры). " +
                                "Строго больше 0: нулевой шаг кладёт все экземпляры кольца друг на " +
                                "друга, и это одна позиция, а не массив.",
                                0.0000001d, 360d))),
                            ("angle1_deg", Sch.Nullable(Sch.Num(
                                "Новый угол наклона первой оси массива ПО СЕТКЕ, градусы. У кругового " +
                                "неприменим.", -360d, 360d))),
                            ("angle2_deg", Sch.Nullable(Sch.Num(
                                "Новый угол наклона второй оси массива ПО СЕТКЕ, градусы. " +
                                "Прямоугольность — 90°. У кругового неприменим.", -360d, 360d))),
                            ("direction1", Sch.Nullable(Sch.Bool(
                                "Новое направление копирования вдоль первой оси (сетка). У кругового " +
                                "неприменимо."))),
                            ("direction2", Sch.Nullable(Sch.Bool(
                                "Новое направление копирования вдоль второй оси (сетка). У кругового " +
                                "неприменимо."))),
                            ("building_type", Sch.Nullable(Sch.Enum(
                                "Новый способ построения. Слова те же, что при создании; какие из " +
                                "них применимы, решает семейство: у сетки — save_all, " +
                                "save_along_perimeter, save_along_axially, chess_order_by_axis1, " +
                                "chess_order_by_axis2; у кругового — save_all, chess_order_by_axis1, " +
                                "chess_order_by_axis2. Неизвестное слово и слово чужого семейства " +
                                "отвергаются INVALID_ARGUMENT до мутации.",
                                "save_all", "save_along_perimeter", "save_along_axially",
                                "chess_order_by_axis1", "chess_order_by_axis2"))),
                            ("step_by_axis_mm", Sch.Nullable(Sch.Num(
                                "Новый шаг вдоль оси кругового массива, мм. У сетки неприменим. " +
                                "Ноль допустим (умолчание признака).", 0d, 1e9d))),
                            ("reverse_direction", Sch.Nullable(Sch.Bool(
                                "Новое направление построения кругового массива. У сетки неприменимо."))),
                            ("save_initial_orientation", Sch.Nullable(Sch.Bool(
                                "Новая ориентация экземпляров кругового массива: false - доворачивать до радиального " +
                                "направления, true - сохранять исходную ориентацию (только перенос). Умолчание при " +
                                "СОЗДАНИИ - false; при правке пишется только переданное значение, своего умолчания правка " +
                                "не применяет. Поле есть ТОЛЬКО у кругового массива: у массива по сетке и у зеркального " +
                                "оно не поддержано и отвергается INVALID_ARGUMENT."))),
                            ("save_initial_objects", Sch.Nullable(Sch.Bool(
                                "Новое значение скрытия исходных объектов ЗЕРКАЛЬНОГО массива. Поле есть только у " +
                                "зеркального массива и применимо ТОЛЬКО к операции зеркального копирования ВСЕХ тел: у " +
                                "зеркального копирования выбранных операций возможность скрыть экземпляры отсутствует - " +
                                "запись читается обратно прежним значением, а геометрия не меняется. На массиве по сетке " +
                                "и на круговом отвергается INVALID_ARGUMENT."))),
                            ("instance_deleted_indexes", Sch.Nullable(Sch.Arr(
                                Sch.Arr(Sch.Int("Индекс экземпляра по направлению.", 0, 100_000),
                                    "Пара индексов [index1, index2] одного исключаемого экземпляра.",
                                    2, 2),
                                "Экземпляры, которые надо исключить из массива. Справка объявляет набор " +
                                "удалённых экземпляров ЗАПИСЫВАЕМЫМ " +
                                "(ifeaturepattern_instancedeletedindexes.html), но запись не измерена ни " +
                                "для одного семейства массивов, а для массива КОМПОНЕНТОВ удаление " +
                                "экземпляра не измерено отдельно, поэтому поле ОТВЕРГАЕТСЯ " +
                                "CAPABILITY_UNAVAILABLE до мутации, а не пишется вслепую. Прочитанное " +
                                "число исключённых экземпляров остаётся в kompas_get_pattern."))),
                            ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                                "Аналитическое ожидание объёма документа ПОСЛЕ правки. Без него " +
                                "применение подтверждается только чтением параметров обратно, и это " +
                                "честно помечается в unverified_aspects." + DeclaredExpectationRule, 0d, 1e18d))),
                            ("expected_body_count", Sch.Nullable(Sch.Int(
                                "Аналитическое ожидание числа тел после правки. Сравнение точное: к " +
                                "счётным величинам допуск не применяется.", 0, 1_000_000)))),
                                                "Новые параметры СУЩЕСТВУЮЩЕГО признака массива - по сетке, кругового или зеркального. " +
                        "Правка пишет в живой признак, имя и место в дереве сохраняются. Признак сопоставляется по " +
                        "имени оболочки дерева и штампу обновления, как в kompas_get_pattern; несопоставление - " +
                        "CAPABILITY_UNAVAILABLE до правки. Заданные члены перезаписываются, незаданные остаются, " +
                        "поэтому запрос несёт ВСЕ параметры режима, которые должны сохраниться. «Принято» не " +
                        "означает «применено»: после перестроения модель читается обратно, каждому члену отвечает " +
                        "проверка read_back_<член>. Ось массива и плоскость зеркала не меняются. С полями других " +
                        "семейств не сочетается: INVALID_ARGUMENT до правки."))),
                    ("diameter_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый диаметр ОТВЕРСТИЯ (семейство hole)",
                        "Пилота у цековки и зенковки, самого отверстия у глухого и сквозного цилиндрического. Адрес НЕ " +
                        "угадывается: соответствие признака дерева и записи об отверстии доказывается ЕДИНСТВЕННОСТЬЮ " +
                        "отверстия в документе, и при нескольких отверстиях вызов отвергается CAPABILITY_UNAVAILABLE до " +
                        "обращения к КОМПАС - запись в первое отверстие изменила бы чужое. Режим правкой не меняется: он " +
                        "читается из модели, и поле чужого режима отвергается INVALID_ARGUMENT с перечнем полей своего " +
                        "режима. Нулевой диаметр отвергается: КОМПАС принимает ноль и строит признак без материала при " +
                        "неизменном объёме."))),
                    ("counterbore_diameter_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый диаметр ВЫТОЧКИ цековки (режим through_counterbore)",
                        "Поле ЧУЖОГО режима для остальных: на глухом и на зенковке отвергается INVALID_ARGUMENT до " +
                        "обращения к КОМПАС с перечнем полей своего режима."))),
                    ("counterbore_depth_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новая глубина ВЫТОЧКИ цековки (режим through_counterbore)",
                        "Читается обратно из модели (counterbore_depth_read_back в checks). Поле чужого режима для " +
                        "остальных."))),
                    ("countersink_diameter_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый диаметр УСТЬЯ зенковки (режим through_countersink)",
                        "Устья, а не пилота: пилот задаётся diameter_mm. Способ построения зенковки - «диаметр + угол»."))),
                    ("countersink_angle_deg", Sch.Nullable(Sch.Num(
                        "Новый угол ЗЕНКОВКИ (режим through_countersink), градусы, строго между 0 и 180. Глубина зенковки " +
                        "при этом способе ПРОИЗВОДНА от угла и устья, поэтому записанное число не утверждается - в checks " +
                        "публикуется ПРОЧИТАННОЕ, с проверкой countersink_depth_derived. Сверяйте прочитанное, а не " +
                        "запрошенное.",
                        0.0000001d, 180d))),
                    ("conic_angle_deg", Sch.Nullable(Sch.Num(
                        "Новый угол конуса при вершине (режим through_conic), градусы, строго между 0 и 180. Это " +
                        "ПОЛНЫЙ угол, а не половина. Диаметр конуса при этом ПРОИЗВОДЕН от угла и толщины тела: " +
                        "в checks публикуется прочитанный conic_angle_read_back.",
                        0.0000001d, 180d))),
                    ("nominal_diameter_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый номинальный диаметр ОБОЗНАЧЕНИЯ РЕЗЬБЫ (семейство thread)",
                        "Взаимоисключающе с auto_diameter: при автоопределении названное число не " +
                        "используется. Обозначение - метка, а не геометрия: объём тела остаётся прежним, " +
                        "и подтверждением служит прочитанное с модели значение, а не код возврата."))),
                    ("pitch_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый шаг резьбы (семейство thread)",
                        "Профиль не подбирает шаг по стандарту: он задаётся числом."))),
                    ("length_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новая длина резьбы (семейство thread)",
                        "Взаимоисключающе с auto_length: там длина берётся по границам."))),
                    ("auto_diameter", Sch.Nullable(Sch.Bool(
                        "Включить автоопределение диаметра резьбы (семейство thread). Со значением " +
                        "nominal_diameter_mm в одном вызове - INVALID_ARGUMENT."))),
                    ("auto_length", Sch.Nullable(Sch.Bool(
                        "Включить автоопределение длины резьбы по её границам (семейство thread)."))),
                    ("left_hand", Sch.Nullable(Sch.Bool(
                        "Левая резьба (семейство thread). Отдельное поле, не direction: там флаг стороны фаски."))),
                    ("initial_border_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "НЕ ПОДДЕРЖИВАЕТСЯ: границы построенного обозначения резьбы не меняются - "
                        + "CAPABILITY_UNAVAILABLE без изменения модели.")),
                    ("final_border_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "НЕ ПОДДЕРЖИВАЕТСЯ по той же причине, что initial_border_ref.")),
                    ("outer_diameter_mm", Sch.Nullable(Sch.PositiveMm(
                        "Новый наружный диаметр ТРУБЧАТОГО ЭЛЕМЕНТА (семейство pipe)",
                        "Пишется в IPipeElement.Diameter; вместе со вторым диаметром перечитывается и " +
                        "сверяется с геометрией новых граней. С полями других семейств не сочетается."))),
                    ("inner_diameter_mm", Sch.Nullable(Sch.Num(
                        "Новый внутренний диаметр ТРУБЧАТОГО ЭЛЕМЕНТА (семейство pipe), мм; 0 — сплошная " +
                        "труба. Обязан быть меньше наружного после правки. Режим признака не меняется: " +
                        "толщина стенки и DiameterBaseObject не входят.",
                        0d, 1e9d))),
                    ("path_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "НЕ ПОДДЕРЖИВАЕТСЯ для трубчатого элемента: замена траектории отвергается " +
                        "CAPABILITY_UNAVAILABLE с советом удалить признак и создать заново. Поле " +
                        "объявлено, чтобы отказ был именованным, а не «неизвестное поле».")),
                    ("body_refs", Sch.Described(
                        Sch.Nullable(Sch.Arr(
                            Sch.Ref("#/$defs/reference"),
                            "Новый набор тел, которые удаляет операция (семейство remove_body): "
                            + "body:-ссылки из kompas_list_bodies ОДНОГО документа-детали. Набор "
                            + "заменяется целиком; ранее удалённые тела возвращаются, новые удаляются. "
                            + "Пустой набор, повтор, чужая и устаревшая ссылка отвергаются до правки.",
                            1, 64)),
                        "Новый набор удаляемых тел; только для семейства remove_body. Набор заменяется "
                        + "целиком: ранее удалённые тела, которых в новом наборе нет, возвращаются, "
                        + "новые удаляются. Уже удалённое тело в новый набор включить НЕЛЬЗЯ: его ссылка "
                        + "устарела; удалите ещё одно тело отдельной операцией kompas_remove_body, "
                        + "указав только его. Если операция удалила тело — результат булевой "
                        + "операции, прочитанный прежний набор может нести ссылку её базового тела "
                        + "(измерено на v24 и v25); возврат тел доказывается чтением тел, а "
                        + "расхождение ссылки названо в ответе. "
                        + "Пустой набор, повтор, чужая и устаревшая ссылка отвергаются до правки.")),
                    ("confirm_dependents", Sch.Nullable(Sch.Bool(
                        "Согласие заменить набор при названных зависимых признаках или непрочитанной "
                        + "связи; только для family=remove_body. По умолчанию false: отказ до правки. "
                        + "Перечень — кандидаты по дереву, возможны лишние признаки без собственного "
                        + "тела; подтверждение — согласие с кандидатами.", false))),
                    ("expected_volume_delta_mm3", Sch.Nullable(Sch.Num(
                                                "Аналитическое ожидание СНЯТОГО правкой материала (семейство hole), мм³: объём_до − " +
                        "объём_после. ЗНАК - ЧАСТЬ ОПРЕДЕЛЕНИЯ ВЕЛИЧИНЫ: у «стало глубже» положительна, у «стало " +
                        "мельче» отрицательна, модуль сравнивать нельзя. Дельта отличает «применилось ровно " +
                        "запрошенное» от «применилось не то»; expected_volume_mm3 проверяется отдельно. Без " +
                        "ожидания уровень остаётся call_returned, в unverified_aspects - " +
                        "expected_volume_delta_not_supplied." + VolumeDeltaSignRule + DeclaredExpectationRule,
                        -1e18d, 1e18d)))),
                WorkerCommands.UpdateFeature,
                requiresDocument: false,
                requiresRevision: true),

            // LIMIT: a suppression saved to the file cannot be removed by this server after reopening -
            // the suppressed feature leaves every collection, and the help documents the collection
            // escape only for objects after the rollback pointer (DOC:
            // ksdocument3d_enablerollbackfeaturesincollections.html - «По умолчанию объекты, исключенные
            // с помощью указателя (зеленая полоска) дерева, не выдаются»). The description names it.
            // History: docs/decisions/adapter-core.md#suppress-after-reopen
            Mutation("kompas_set_feature_suppressed", "Подавить или восстановить признак",
                "excluded=true отключает признак, false включает обратно. Эффект измерен: подавление сквозного окна "
                + "возвращает объём, снятие — обратно. Направление изменения объёма зависит от типа признака (приклейка — "
                + "меньше, вырезание — больше), поэтому сверяется число, а не знак. Это не удаление: имя и объект признака "
                + "сохраняются, НО подавленный признак исчезает из EntityCollection(o3d_operationElement=110) — "
                + "kompas_list_features его не показывает, пока подавление не снято. "
                + "ПОСЛЕ СОХРАНЕНИЯ И ПЕРЕОТКРЫТИЯ СНЯТЬ ПОДАВЛЕНИЕ ЭТИМ СЕРВЕРОМ НЕЛЬЗЯ: подавленного признака нет ни в "
                + "одной коллекции, а документированного маршрута его выдачи нет (enableRollBackFeaturesInCollections "
                + "выдаёт только объекты после указателя дерева). Снимайте до сохранения или в КОМПАС. "
                + "ПРИ СНЯТИИ ПОДАВЛЕНИЯ ГЕОМЕТРИЯ СВЕРЯЕТСЯ С СОСТОЯНИЕМ ДО ПОДАВЛЕНИЯ: сервер запоминает объём, "
                + "число тел и граней (проверка pre_suppression_state_recorded) и при снятии сравнивает "
                + "(restored_to_pre_suppression_state). Не совпало — вызов НЕ успешен: отказ GEOMETRY_FAILED с "
                + "partial_effects=true и числами «до / подавлено / после снятия» в details; модель НЕ откатывается "
                + "молча. Сверка невозможна (подавление вне сеанса, либо модель менялась) — названо в unverified_aspects. "
                + "ЗАЯВЛЕННЫЙ expected_volume_mm3, не совпавший с измеренным, подчиняется ОБЩЕМУ правилу заявленного "
                + "ожидания: вызов остаётся успешным, проверка объявляется непройденной (declared_expectation_not_confirmed "
                + "с числами), в warnings идёт предупреждение, уровень не выше structure_checked. Отказом остаётся только "
                + "сверка снятия с состоянием до подавления — она ловила настоящую неверную модель.",
                Sch.Props(
                    ("feature_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("suppressed", Sch.Bool("true — подавить, false — восстановить.")),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма после изменения. Без него геометрия не подтверждается; "
                        + "если задано и не совпало — вызов отклоняется кодом GEOMETRY_FAILED." + DeclaredExpectationRule,
                        0d, 1e18d)))),
                WorkerCommands.SuppressFeature,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_delete_feature", "Удалить признак, эскиз или объект вспомогательной геометрии",
                                "Удаляет объект модели детали по ссылке из перечня: ПРИЗНАК (kompas_list_features), ЭСКИЗ " +
                "(kompas_list_sketches) или объект ВСПОМОГАТЕЛЬНОЙ ГЕОМЕТРИИ - плоскость, ось, точку " +
                "(kompas_list_aux_geometry). Имя инструмента оставлено прежним для совместимости. Маршрут: " +
                "ksDocument3D.DeleteObject; объект вспомогательной геометрии принимается только после переноса " +
                "API7→API5, и перенос назван в проверке deletion_target_transfer. КОМПОНЕНТ СБОРКИ этим " +
                "инструментом не удаляется: ссылка вида component отвергается INVALID_ARGUMENT ДО COM с указанием " +
                "на kompas_delete_component. ЧТО СТАНЕТ С ЗАВИСИМЫМИ - ЗАВИСИТ ОТ ВИДА ОБЪЕКТА: у ПРИЗНАКА " +
                "достоверного перечня зависимых в API нет, поэтому возвращаются кандидаты - признаки, идущие в " +
                "дереве после удаляемого; у ЭСКИЗА перечень строится через GetSketch() определения признака и " +
                "достоверен; у ВСПОМОГАТЕЛЬНОЙ ПЛОСКОСТИ - эскизы, лежащие на ней (ksSketchDefinition.GetPlane()); " +
                "для ОСИ И ТОЧКИ маршрута нет, и сервер говорит об этом прямо, а не выдаёт пустой перечень за " +
                "«зависимых нет». ЯДРО УНОСИТ ЗАВИСИМЫЕ С СОБОЙ: удаление эскиза с выдавливанием удаляет и " +
                "выдавливание, удаление плоскости уносит лежащий на ней эскиз; независимые объекты остаются. Каскад " +
                "бывает ТРАНЗИТИВНЫМ - это называется в cascade_composition_not_confirmed, а не выдаётся за " +
                "проверенное. ЕСЛИ ЗАВИСИМЫЕ ЕСТЬ ИЛИ ПЕРЕЧЕНЬ ПОСТРОИТЬ НЕ УДАЛОСЬ, удаление отказывает " +
                "DEPENDENT_FEATURES без обращения к КОМПАС, пока не передан confirm_dependents=true (умолчание " +
                "false). Операция необратима: сохранённая копия документа - единственный откат.",
                Sch.Props(
                    ("feature_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("confirm_dependents", Sch.Nullable(Sch.Bool(
                        "Согласие удалить объект, на котором построено другое или перечень зависимых "
                        + "построить не удалось. По умолчанию false: при зависимых вызов отказывает "
                        + "их перечнем, а модель не меняется.", false))),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Аналитическое ожидание объёма после удаления." + DeclaredExpectationRule, 0d, 1e18d)))),
                WorkerCommands.DeleteFeature,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_rebuild", "Перестроить",
                "Перестроение документа. Все ссылки, выданные для предыдущей ревизии, после него "
                + "отвергаются. Перестроение обязано пересчитывать УЖЕ построенное, поэтому объём "
                + "документа до и после сверяется, и при расхождении перестроение ПОВТОРЯЕТСЯ (не "
                + "более трёх раз) — измерено, что одно перестроение может оставить признак "
                + "неприменённым, а следующее возвращает модель. Число попыток и причина названы в "
                + "context.unverified_aspects: rebuild_repeated, если модель совпала лишь со второго "
                + "раза, и rebuild_changed_model, если не совпала за все попытки. Отказом это не "
                + "является: перестроение не мутация клиента.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.Rebuild,
                requiresDocument: true),

            Mutation("kompas_export_step", "Экспорт STEP",
                "Экспорт нативным конвертером. В ответе — фактически достигнутый уровень проверки: file_created или syntax_checked, но не геометрия. "
                + "Метаданные читаются РАЗБОРОМ записанного файла (ISO 10303-21), а не из настроек конвертера: "
                + "schema — строка FILE_SCHEMA заголовка как в файле; units — единица длины контекста "
                + "(SI_UNIT/CONVERSION_BASED_UNIT, канонически: mm); unique_solids — число сущностей "
                + "твёрдых тел B-rep (MANIFOLD_SOLID_BREP, BREP_WITH_VOIDS, FACETED_BREP); instance_count — "
                + "вхождений: у детали по одному на тело, у сборки по NEXT_ASSEMBLY_USAGE_OCCURRENCE. "
                + "Чего файл не несёт — null с причиной в unverified_aspects (schema_not_found, "
                + "units_not_read, instance_count_not_read), а не значение по умолчанию. Выбор схемы "
                + "AP203/AP214/AP242 документированным параметром не настраивается: такого поля в "
                + "ksAdditionFormatParam нет. Набор объектов выгрузки задаётся документированным "
                + "SetObjectsOptions: кривые выключены (ksD3COCurves), поэтому оси, созданные "
                + "kompas_rotated по двум точкам, в файл не пишутся; если файл всё же несёт "
                + "GEOMETRIC_CURVE_SET, это названо в unverified_aspects (step_contains_curves).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("output_path", Sch.Ref("#/$defs/output_path"))),
                WorkerCommands.ExportStep,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_export_iges", "Экспорт IGES",
                "Сохранение модели в файл IGES документированным маршрутом ksDocument3D.SaveAsToAdditionFormat " +
                "с IAdditionFormatParam (format_IGES=4). Возврат конвертера true НЕ считается доказательством " +
                "файла: сервер читает байты с диска и разбирает структуру по открытому стандарту IGES - записи " +
                "по 80 колонок, буква секции в колонке 73, счётчики секций из записи T сверяются с фактическими, " +
                "число записей D чётное, сущностей = D/2 и не ноль. В ответе путь, размер, хеш, число " +
                "сущностей, строк каждой секции и единицы из глобальной секции (не прочитались - null с " +
                "причиной). Уровень syntax_checked: проверена структура файла, не геометрия. Расширение " +
                "output_path - .igs или .iges, иное - INVALID_ARGUMENT по имени поля ДО COM; формат вне " +
                "D3FormatConvType - FORMAT_UNAVAILABLE; отказ конвертера, пустой файл или несошедшийся разбор - " +
                "EXPORT_FAILED (разбор - с partial_effects=true). Чертёж и фрагмент дают WRONG_DOCUMENT_KIND; " +
                "сборка экспортируется тем же маршрутом. Импорт IGES не публикуется.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("output_path", Sch.Ref("#/$defs/output_path"))),
                WorkerCommands.ExportIges,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_export_stl", "Экспорт STL",
                                "Сохранение модели в файл STL маршрутом ksDocument3D.SaveAsToAdditionFormat с IAdditionFormatParam " +
                "(format_STL=6). ТОЧНОСТЬ СЕТКИ НЕ УПРАВЛЯЕТСЯ: max_edge_length_mm (length) и normal_angle_deg (angle) " +
                "записываются в объект параметров и читаются обратно, но число треугольников STL от них не зависит " +
                "(измерено на v24: один и тот же файл при шаге 0,0001 и 10 мм; справка приписывает эти члены интерфейсу " +
                "дополнительных форматов, формату STL - нет). Поэтому ответ называет записанные числа полями applied_* и " +
                "НЕ выдаёт их за достигнутую точность, а шаг сетки измеряет по файлу (mesh_step_mm - наибольшее ребро " +
                "треугольника) и предупреждает в warnings. Двоичный или текстовый файл задаётся полем binary. ВИД ФАЙЛА И " +
                "НАСТРОЙКА НАЗВАНЫ РАЗДЕЛЬНО: format_binary_written - это вид ФАЙЛА по его байтам (двоичный он или " +
                "текстовый), а format_binary_setting_read_back - прочитанное обратно значение настройки formatBinary. На " +
                "этой сборке настройка даёт вид, ОБРАТНЫЙ справке (измерено: formatBinary=true даёт текстовый файл), " +
                "поэтому вид берётся из файла, а расхождение настройки и файла названо в warnings. Возврат " +
                "конвертера true НЕ считается доказательством файла: сервер читает файл с диска, считает треугольники ИЗ " +
                "ФАЙЛА (двоичный - из заголовка, текстовый - по строкам facet normal), называет способ счёта " +
                "(triangle_count_source) и сверяет габарит триангуляции с габаритом тела в пределах ИЗМЕРЕННОГО шага " +
                "сетки. УРОВЕНЬ - ВСЕГДА structure_checked: совпадение габарита не доказывает локальный профиль " +
                "(измерено: сетка сохранила канавки 0,700/0,420 мм при модели 0,6/0,3 мм, а габарит совпал), и " +
                "локальный профиль назван в unverified_aspects (local_profile_not_verified); отклонение вершин от " +
                "аналитической поверхности документированным маршрутом не читается. Габарит тела читается " +
                "GetGabarit(full=false) и у обрезанных аналитических поверхностей консервативен - это названо в " +
                "unverified_aspects. Путь проверяется политикой корней ДО COM; формат STL вне D3FormatConvType - " +
                "FORMAT_UNAVAILABLE; отказ конвертера или пустой файл - EXPORT_FAILED. Документ - деталь; сборка и " +
                "чертёж дают WRONG_DOCUMENT_KIND. 3MF и другие форматы не публикуются: документированного маршрута нет.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("target_path", Sch.Ref("#/$defs/output_path")),
                    ("binary", Sch.Bool(
                        "Двоичный (true) или текстовый (false) STL. Поле обязательно, умолчания "
                        + "нет; для текстового точный размер файла и число треугольников зависят "
                        + "от форматирования, поэтому сверяется число треугольников, а не размер.")),
                    ("max_edge_length_mm", Sch.Positive(
                        "На КОМПАС-3D v24 плотность сетки STL этим параметром НЕ управляется "
                        + "(измерено); значение записывается в параметры экспорта и читается обратно "
                        + "(поле applied_length_mm), но к сетке не применяется. Допуск сверки габарита "
                        + "берётся из ИЗМЕРЕННОГО шага сетки (mesh_step_mm), а не из этого числа",
                        "мм", "На число треугольников не влияет; измеренный шаг сетки — в mesh_step_mm.")),
                    ("normal_angle_deg", Sch.Positive(
                        "Максимально допустимое угловое отклонение нормалей в соседних точках. "
                        + "К сетке STL на v24 не применяется (измерено); значение читается обратно в "
                        + "applied_angle_deg", "градусы"))),
                WorkerCommands.ExportStl,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_import_step", "Импорт STEP",
                "Чтение STEP. Возвращает, что реально появилось: документы, типы, число тел и "
                + "компонентов. Успехом считается только подтверждённая геометрия. "
                + "created_document_ids несёт ИДЕНТИФИКАТОРЫ ДОКУМЕНТОВ ХОСТА — те же значения, "
                + "которые выдаёт kompas_list_documents, и они принимаются инструментами, "
                + "адресующими документ (относительно 0.8.0: раньше указатель COM, непригодный для "
                + "адресации). "
                + "target_path ПРИМЕНЯЕТСЯ: импортированный документ сохраняется по этому пути "
                + "документированным маршрутом ksDocument3D.SaveAs, запись подтверждается чтением "
                + "пути документа; отказ сохранения — отказ импорта с partial_effects=true. "
                + "Неудачный импорт НЕ ОСТАВЛЯЕТ зарегистрированных документов: то, что открыл "
                + "неудачный маршрут, закрывается и снимается с регистрации до следующей попытки; "
                + "если закрыть не удалось, документ оставлен и назван (partial_effects=true и "
                + "details.documents_left_open), чтобы ответ не лгал. desired_kind сверяется с "
                + "прочитанным типом (ksdocument3d_isdetail.html): несовпадение — непройденная проверка "
                + "desired_kind_matched, а не отказ; auto — без ожидания. ТИП ДОКУМЕНТА — ТОТ, ЧТО "
                + "СОЗДАЛ КОМПАС: STEP, несущий сборку, импортируется документом-СБОРКОЙ (маршрут "
                + "ksDocument3D.Create с typeDoc=false), поэтому created_document_kinds называет "
                + "assembly, а desired_kind=part даёт проваленную проверку с observed=assembly. "
                + "Документ-деталь с компонентами сборкой не считается и не возвращается.",
                Sch.Props(
                    ("application_id", Sch.Ref("#/$defs/application_id")),
                    ("input_path", Sch.Ref("#/$defs/path")),
                    ("desired_kind", Sch.Enum("auto — ожидания нет; part/assembly — ожидание, сверяемое с прочитанным типом (desired_kind_matched).", "auto", "part", "assembly")),
                    ("target_path", Sch.Nullable(Sch.Ref("#/$defs/output_path")))),
                WorkerCommands.ImportStep,
                requiresDocument: false),

            Mutation("kompas_export_image", "Снимок модели или чертежа",
                                "Растровый снимок документированным маршрутом API5: ksDocument3D.RasterFormatParam → " +
                "ksRasterFormatParam → SaveAsToRasterFormat; ЧЕРТЁЖ снимается тем же маршрутом на своём указателе " +
                "(ksDocument2D.RasterFormatParam → ksRasterFormatParam → ksDocument2D.SaveAsToRasterFormat), " +
                "параметры снимка те же. Проекция окна (view, keep_view) - маршрут трёхмерного документа: для " +
                "чертежа view отвергается INVALID_ARGUMENT до обращения к КОМПАС. Картинка возвращается " +
                "image-блоком и/или файлом; габарит читается ИЗ ЗАГОЛОВКА файла, а не берётся из запроса. Два " +
                "режима маршрута взаимно исключающие: с непустым именем файла ядро пишет файл и оставляет массив " +
                "байт пустым, с пустым - отдаёт массив и файла не создаёт. Когда нужны и файл, и картинка, рендер " +
                "делается ОДИН раз. Проекция задаётся полем view по имени типа " +
                "(front/rear/up/down/left/right/isometric/dimetric), а не по локализованной подписи; применённая " +
                "проекция подтверждается ОБРАТНЫМ ЧТЕНИЕМ типа, а не возвратом SetCurrent. Прежний вид возвращается " +
                "после снимка, если не задан keep_view, но только когда он ВОССТАНОВИМ (прочитан и его тип " +
                "опубликован): в видимом окне до первого SetCurrent ни одна проекция не отвечает IsCurrent=true, и " +
                "вызов с keep_view=false отказывает VIEW_UNAVAILABLE ДО смены вида, не трогая окно. keep_view=true " +
                "- согласие оставить запрошенную проекцию. Смена вида НЕ помечает документ изменённым и ревизию не " +
                "двигает. СНИМОК - ВСПОМОГАТЕЛЬНЫЙ КАНАЛ, А НЕ ДОКАЗАТЕЛЬСТВО: изображение сервером не разбирается " +
                "и не подтверждает ни геометрию, ни размеры. ВСПОМОГАТЕЛЬНАЯ ГЕОМЕТРИЯ: hide_auxiliary "
                + "скрывает плоскости, оси и прочие вспомогательные объекты на время снимка и возвращает "
                + "прежнее значение флага после, в том числе при отказе снимка; восстанавливается ОБЩИЙ "
                + "флаг, пообъектное состояние не читается, и ответ это называет. РАЗМЕР БЕЗ ПАРАМЕТРОВ ПОДБИРАЕТСЯ В ДВА ПРОХОДА: если " +
                "не заданы ни resolution, ни scale, сервер делает ПРОБНЫЙ снимок в память с умолчанием ядра, " +
                "измеряет длинную сторону и вычисляет масштаб так, чтобы итоговая длинная сторона была около " +
                "long_side_px (по умолчанию 1024). Формулы базы растра нет: длинная сторона строго пропорциональна " +
                "(resolution / 120) × scale, а база зависит от проекции конкретной детали " +
                "(docs/04_KOMPAS_API_NOTES.md §4.66), поэтому подбор идёт ИЗМЕРЕНИЕМ. Снимок без параметров " +
                "занимает примерно вдвое больше времени (два рендера); файл пишет ТОЛЬКО второй проход, вид окна " +
                "меняется и возвращается ОДИН раз на оба прохода. Вычисленный масштаб зажимается к пределам ядра " +
                "(10 рендерится, 100 - RASTER_EMPTY, 1000 - RASTER_REFUSED), и зажим называется. Промах дальше 10 % " +
                "от цели - не отказ, а причина в sizing_note. Прежнее поведение - передать явные resolution или " +
                "scale. В ответе: sizing (explicit | auto_two_pass), probe_long_side_px, applied_scale, " +
                "target_long_side_px, а также sha256 байтов снимка (тот же хеш даёт файл из save_path) и " +
                "captured_at — момент съёмки в UTC по ISO 8601, взятый с часов вызова, а не из времени " +
                "изменения файла.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("format", Sch.Enum(
                        "Формат снимка. Перечень проверяется ДО обращения к КОМПАС: измерено, что "
                        + "значение вне перечня ядро принимает и молча подменяет другим форматом "
                        + "(99 дало BMP 440886 байт при запросе PNG). WMF не публикуется: справка "
                        + "говорит, что сохранение в WMF не поддерживается и файл пишется в EMF.",
                        "png", "jpg", "bmp", "tif")),
                    ("resolution", Sch.Nullable(Sch.Int(
                        "Значение extResolution. Не задано — член не записывается и действует "
                        + "умолчание ядра (измерено на контрольной пластине: 394×537 пикселей). "
                        + "Измеренная зависимость габарита: 50 → 165×224, 100 → 328×448, "
                        + "200 → 655×894.", 1, 100_000))),
                    ("scale", Sch.Nullable(Sch.Num(
                        "Значение extScale — множитель габарита снимка. Измерено: 0.5 → 165×224, "
                        + "1 → 328×448, 2 → 655×894. Явное значение отменяет подбор сервера.",
                        exclusiveMin: true, exclusiveMinValue: 0d))),
                    ("long_side_px", Sch.Nullable(Sch.Int(
                        "Целевая длинная сторона снимка в пикселях; не задано — 1024. Имеет смысл ТОЛЬКО "
                        + "когда не заданы ни resolution, ни scale: они — явные значения, и вместе с "
                        + "целевым размером вызов отвергается INVALID_ARGUMENT до COM. Пределы: "
                        + $"{KompasMcp.Domain.Imaging.RasterLimits.MinLongSidePixels}..{KompasMcp.Domain.Imaging.RasterLimits.MaxLongSidePixels}.",
                        KompasMcp.Domain.Imaging.RasterLimits.MinLongSidePixels,
                        KompasMcp.Domain.Imaging.RasterLimits.MaxLongSidePixels))),
                    ("save_path", Sch.Nullable(Sch.Str(
                        "Куда записать файл. Не задано — файл не создаётся вовсе. Путь проверяется "
                        + "политикой ДО обращения к КОМПАС: измерено, что ядро путь не проверяет — "
                        + "на запрещённых символах оно записало усечённый пустой файл, а "
                        + "несуществующий каталог создало само."))),
                    ("return_image_content", Sch.Nullable(Sch.Bool(
                        "Вернуть картинку image-блоком в ответе. По умолчанию true. Хотя бы одно из "
                        + "двух — картинка или save_path — обязано быть задано.", true))),
                    ("view", Sch.Nullable(Sch.Enum(
                        "Проекция, в которой снимается модель. Не задано — снимается ТЕКУЩИЙ вид "
                        + "документа, и он не меняется; задано — вид применяется перед снимком и "
                        + "ВОЗВРАЩАЕТСЯ после (если не задан keep_view). Возврат возможен только "
                        + "тогда, когда прежний вид ВОССТАНОВИМ: он прочитан и его тип входит в "
                        + "опубликованный перечень; в видимом окне до первого SetCurrent он не "
                        + "читается, и вызов с keep_view=false отказывает ДО смены вида. "
                        + "Значения — типы из ksViewProjectionType по именам, а не локализованные "
                        + "подписи вида («#Спереди»): имена зависят от языка, типы — нет. Измерено: "
                        + "смена проекции НЕ помечает документ изменённым, ревизия не растёт. Если в "
                        + "документе нет проекции этого типа — отказ VIEW_UNAVAILABLE, а не снимок "
                        + "текущего вида под чужим именем.",
                        "front", "rear", "up", "down", "left", "right", "isometric", "dimetric"))),
                    ("keep_view", Sch.Nullable(Sch.Bool(
                        "Оставить запрошенную проекцию после снимка вместо возврата прежней. По "
                        + "умолчанию false (возврат). Требует view: без него вызов отвергается "
                        + "INVALID_ARGUMENT, потому что сохранять было бы нечего. Обязателен, когда "
                        + "прежний вид не читается (видимое окно до первого SetCurrent): "
                        + "keep_view=true — согласие оставить запрошенную проекцию, без него вызов "
                        + "отказывает VIEW_UNAVAILABLE, не меняя вид окна.", false))),
                    ("hide_auxiliary", Sch.Nullable(Sch.Bool(
                        "Скрыть вспомогательную геометрию на время снимка и вернуть прежнее значение "
                        + "после — в том числе при отказе снимка. По умолчанию false: поведение не "
                        + "меняется. Значение флага ЧИТАЕТСЯ до записи и ВОССТАНАВЛИВАЕТСЯ после "
                        + "(ksDocument3D.hideAllAuxiliaryGeom: «Получить свойство», «Установить "
                        + "свойство»); не прочиталось — отказ, а не скрытие наугад. Область действия "
                        + "флага задаёт hideInComponentsMode, и ответ называет её в auxiliary_scope "
                        + "(document — объекты самого документа, insertions — вставки сборки). ТОЛЬКО "
                        + "3D: у ksDocument2D такого члена нет, на чертеже вызов отвергается "
                        + "INVALID_ARGUMENT. Восстанавливается ОБЩИЙ флаг, пообъектное состояние "
                        + "отдельных объектов не читается — это названо в unverified_aspects.", false)))),
                WorkerCommands.ExportImage,
                requiresDocument: true,
                requiresRevision: true),

            // DRW — чертёжный блок. Маршруты документированы справкой v24 (см. коммент-блоки адаптера
            // и docs/04_KOMPAS_API_NOTES.md). Размеры привязаны к ТОЧКАМ вида, а не к топологии модели:
            // ассоциативность размера к модели НЕ заявляется — справка её не документирует.
            // History: docs/decisions/drawings.md#tools

            Mutation("kompas_create_drawing_views", "Создать стандартные виды чертежа",
                                "Строит группу стандартных ассоциативных видов модели маршрутом API7: " +
                "IKompasDocument2D.ViewsAndLayersManager → IViews.AddStandartViews(FileName, ProjectionName, " +
                "ProjectionsTypes, X, Y, Scale, DX, DY). ИСТОЧНИК - ФАЙЛ МОДЕЛИ НА ДИСКЕ: стандартный вид есть " +
                "проекция ФАЙЛА, несохранённая модель даёт отказ DOCUMENT_NOT_FOUND. Типы видов - из перечисления " +
                "ProjectionType: front, rear, top, bottom, left, right, isometric, iso_yzx, iso_zxy, dimetric; имя " +
                "вне перечня отвергается INVALID_ARGUMENT со списком поддержанных ДО обращения к КОМПАС; ПУСТОЙ " +
                "набор - тем же отказом (набора по умолчанию справка v24 не документирует). Ответ - " +
                "виды, ПЕРЕЧИТАННЫЕ из чертежа (номер, тип, масштаб, файл-источник, имя проекции, поле " +
                "projection — какая это стандартная проекция), а не пересказ " +
                "запроса; число СОЗДАННЫХ видов считается сравнением коллекции до и после. Ядро называет " +
                "производные виды только «Проекционный вид N», поэтому projection новых видов выводится " +
                "из порядка массива projections и ProjectionName (измерено: базовый вид ориентации и затем " +
                "запрошенные проекции в порядке массива). Габарит каждого вида " +
                "читается (ksGetObjGabaritRect по указателю ksGetViewReference) и сверяется с местом внутри рамок " +
                "листа (GetPlaceInsideFrames): проверка views_within_sheet называет числа, вид за рамкой даёт " +
                "предупреждение view_outside_sheet с именем вида, а не молчаливый успех. Вид сам не переносится - " +
                "куда его сдвинуть, решает клиент. ОСНОВНАЯ НАДПИСЬ: построение ассоциативных видов ЗАПОЛНЯЕТ " +
                "ячейки штампа, связанные с моделью (измерено: наименование приходит из ksPart.name), и ответ " +
                "называет каждую изменившуюся ячейку с прежним и новым значением (title_block_changes) - " +
                "молчаливого изменения основной надписи нет. LIMIT: в ВИДИМОМ экземпляре (make_visible=true при " +
                "kompas_connect) вид по файлу листовой детали СО СГИБАМИ не строится: вызов не возвращает " +
                "управление, и сеанс перестаёт отвечать даже на чтение контекста. Признак сгибов читается у " +
                "ОТКРЫТОЙ детали, поэтому такая деталь отказывает CAPABILITY_UNAVAILABLE до вызова " +
                "(details.field=make_visible), а у ЗАКРЫТОГО файла признак неизвестен - источник не " +
                "открывается ради него; выход в обоих случаях - сеанс с make_visible=false. КОНТУР ВИДА: " +
                "ответ несёт те же поля contour_min/contour_max (мм листа) и contour_view_min/" +
                "contour_view_max (мм вида), что kompas_list_drawing_views." +
                DimensionPlacementRuleText,
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("source_path", Sch.Ref("#/$defs/path")),
                    ("projection_name", Sch.Nullable(Sch.Str(
                        "Имя проекции из списка проекций документа-источника "
                        + "(IAssociationView.ProjectionName). Не задано — умолчание КОМПАС «Спереди», "
                        + "а не догадка сервера."))),
                    ("projections", Sch.Nullable(Sch.Arr(
                        Sch.Enum("Тип вида из перечисления ProjectionType (projectiontype.html).",
                            "front", "rear", "top", "bottom", "left", "right",
                            "isometric", "iso_yzx", "iso_zxy", "dimetric"),
                        "Набор типов видов. ПУСТОЙ массив отвергается INVALID_ARGUMENT ДО COM: набора "
                        + "по умолчанию справка v24 не документирует."))),
                    ("x", Sch.Num("Координата X точки привязки группы видов, в миллиметрах чертежа.", defaultTo: 0d)),
                    ("y", Sch.Num("Координата Y точки привязки группы видов, в миллиметрах чертежа.", defaultTo: 0d)),
                    ("scale", Sch.Nullable(Sch.Num(
                        "Масштаб видов. Не задано — умолчание КОМПАС (1:1), а не догадка сервера.",
                        exclusiveMin: true, exclusiveMinValue: 0d))),
                    ("dx", Sch.Nullable(Sch.Num(
                        "Зазор между видами по X, в миллиметрах чертежа. Не задано — умолчание ядра.",
                        exclusiveMin: true, exclusiveMinValue: 0d))),
                    ("dy", Sch.Nullable(Sch.Num(
                        "Зазор между видами по Y, в миллиметрах чертежа. Не задано — умолчание ядра.",
                        exclusiveMin: true, exclusiveMinValue: 0d)))),
                WorkerCommands.CreateDrawingViews,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_create_local_view", "Создать местный вид (вырыв) на виде",
                "Создаёт замкнутый круглый контур в опорном ассоциативном виде и строит по нему "
                + "местный вид (IAssociationView.CreateLocalView, iassociationview_createlocalview.html); "
                + "переключает усечённое изображение свойства IAssociationView.Local "
                + "(iassociationview_local.html). Контур создаётся документированным ICircles.Add() / "
                + "ICircle.Xc/Yc/Radius + Update (icircles_add.html, icircle_props.html) и остаётся в "
                + "чертеже как граница; центр и радиус задаются в мм ВИДА. ИЗМЕРЕНО: новые виды не "
                + "появляются — местным становится сам указанный вид. МЕСТНЫЙ РАЗРЕЗ: примените этот "
                + "инструмент к виду, созданному kompas_create_section_view (местный вид на разрезе даёт "
                + "местный разрез). ICutViewParam.AddCut в v24 возвращал отрицательный индекс на "
                + "проверенных видах с кругом и IDrawingContour; этот путь НЕ используется и назван "
                + "LIMIT. Ответ — ссылка на тот же вид, перечитанный Local и число видов; геометрия "
                + "выреза не сверяется и названа в unverified_aspects.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("view_ref", Sch.Ref("#/$defs/reference")),
                    ("contour_center", Sch.Vec3(
                        "Центр круглого контура в миллиметрах ВИДА.")),
                    ("contour_radius_mm", Sch.Num(
                        "Радиус круглого контура в мм ВИДА.", exclusiveMin: true,
                        exclusiveMinValue: 0d))),
                WorkerCommands.CreateLocalView,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_add_drawing_symbol", "Добавить обозначение шероховатости, базы или допуска",
                "Создаёт обозначение на виде документированным маршрутом контейнера ISymbols2DContainer: "
                + "Roughs.Add() → IRough/IRoughParams (SignType, RoughParamText, LeaderLength/Angle) "
                + "(iroughs_add.html, irough_props.html, iroughparams_props.html); Bases.Add() → IBase "
                + "(X0/Y0, BranchX/Y, DrawType, AutoSorted, Text.Str) (ibases_add.html, ibase_props.html, "
                + "ibase_text.html); Tolerances.Add() → ITolerance + IToleranceParam + IBranchs "
                + "(Sign, Value, PrefixSign/SuffixSign, X0/Y0, BranchX0/Y0, FormatTolerance) "
                + "(itolerances_add.html, itolerance_props.html, itoleranceparam_props.html, "
                + "ibranchs_props.html). Поля position и branch_point — в мм ВИДА; для шероховатости "
                + "position задаёт начало полки (ShelfX/ShelfY), branch_point — начало выносной линии "
                + "(BranchX0/BranchY0). Ответ — обозначение, ПЕРЕЧИТАННОЕ после Update; расхождение "
                + "текста/знака с заданным названо проверкой. LIMIT: IRough.Angle в поставляемом v24 "
                + "interop не объявлен, поэтому angle_deg отвергается CAPABILITY_UNAVAILABLE; номер "
                + "спецзнака допуска не документирован и передаётся числом. Геометрия отрисовки не сверяется.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("view_ref", Sch.Ref("#/$defs/reference")),
                    ("kind", Sch.Enum("Вид обозначения: roughness — шероховатость, base — база, "
                        + "tolerance — допуск формы/расположения.", "roughness", "base", "tolerance")),
                    ("position", Sch.Vec3(
                        "Положение обозначения в миллиметрах ВИДА: знак/начало полки шероховатости, "
                        + "точка знака базы или начало таблицы допуска.")),
                    ("branch_point", Sch.Nullable(Sch.Vec3(
                        "Конец ответвления/выноски в миллиметрах ВИДА; не задан — совпадает с position."))),
                    ("text", Sch.Nullable(Sch.Str(
                        "Текст: параметр шероховатости (IRoughParams.RoughParamText), буква базы "
                        + "(IBase.Text, требует auto_sorted=false) или значение допуска "
                        + "(IToleranceParam.Value).", maxLength: 256))),
                    ("sign", Sch.Nullable(Sch.Int(
                        "Знак: для roughness — ksRoughSignEnum (0,1,2), для tolerance — номер спецзнака "
                        + "IToleranceParam.Sign.", 0, 100000))),
                    ("angle_deg", Sch.Nullable(Sch.Num(
                        "Угол наклона оси значка шероховатости (IRough.Angle), градусы."))),
                    ("leader_length", Sch.Nullable(Sch.Num(
                        "Длина линии-выноски шероховатости (IRoughParams.LeaderLength)."))),
                    ("leader_angle_deg", Sch.Nullable(Sch.Num(
                        "Угол линии-выноски шероховатости (IRoughParams.LeaderAngle), градусы."))),
                    ("draw_type", Sch.Nullable(Sch.Bool(
                        "Способ отрисовки базы (IBase.DrawType). Не задан — не пишется."))),
                    ("auto_sorted", Sch.Nullable(Sch.Bool(
                        "Автосортировка текста базы (IBase.AutoSorted). Если задан text, сервер выключает "
                        + "её сам, потому что иначе IBase.Text возвращает NULL."))),
                    ("prefix_sign", Sch.Nullable(Sch.Int(
                        "Знак перед числом допуска (ksTolerancePrefixSignEnum, IToleranceParam.PrefixSign).",
                        0, 1000))),
                    ("suffix_sign", Sch.Nullable(Sch.Int(
                        "Знак после числа допуска (ksToleranceSuffixSignEnum, IToleranceParam.SuffixSign).",
                        0, 1000)))),
                WorkerCommands.AddDrawingSymbol,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_create_section_view", "Создать разрез или сечение модели на чертеже",
                                                                "Строит ассоциативный РАЗРЕЗ или СЕЧЕНИЕ по существующему ассоциативному виду " +
                                "маршрутом API7: ISymbols2DContainer.CutLines → ICutLines.Add() → ICutLine.Points / " +
                                "ArrowPos → IDrawingObject.Update, затем IViews.Add(vt_Section) → " +
                                "IAssociationView.BaseObject = линия, Section по полю kind (cut - разрез, FALSE; " +
                                "section - сечение, TRUE), масштаб и точка привязки, снова Update. Значение Section " +
                                "пишется ДО первого Update: после постройки оно не переключается. СТУПЕНЧАТАЯ " +
                                "трасса: четыре и более точек, участки чередуются секущими и переходными, соседние " +
                                "перпендикулярны, все секущие параллельны. ЛОМАНАЯ трасса: три и более точек, " +
                                "соседние участки сходятся под углом (не на одной прямой), идут по очереди без "
                                + "переходных; ICutLine.Points документирует массив с точками перегибов без "
                                + "ограничения угла. Трасса задаётся РОВНО в одной системе: " +
                                "trace_model (мм модели, переводятся проекцией опорного вида) либо trace_view (мм " +
                                "вида). Сторона стрелок - слово look (left/right) или вектор look_vector, " +
                                "перпендикулярный первой секущей. НЕ ПОДДЕРЖИВАЕТСЯ и названо прямо: местный " +
                                "разрез (идёт контуром вида), задание буквы (ICutLine.Text только для чтения - букву присваивает " +
                                "КОМПАС), разрезы сборок. Ответ - вид, ПЕРЕЧИТАННЫЙ из чертежа: kind, Section, " +
                                "трасса, сторона стрелок, буква, обозначение, масштаб, точка привязки, число " +
                                "объектов, шаг и угол штриховки. Пустой вид (ObjectCount = 0) - GEOMETRY_FAILED с " +
                                "откатом созданного, а не успех. Габарит сверяется с местом внутри рамок листа: " +
                                "views_within_sheet с числами, при выходе за рамку - предупреждение " +
                                "view_outside_sheet с именем вида (вид не переносится).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("base_view_ref", Sch.Ref("#/$defs/reference")),
                    ("mode", Sch.Enum("Режим разреза: simple — две точки, stepped — ступенчатая линия с "
                        + "переходными участками, broken — ломаная линия из двух и более секущих участков.",
                        "simple", "stepped", "broken")),
                    ("kind", Sch.Nullable(Sch.Enum(
                        "Вид изображения: cut — разрез (по умолчанию), section — сечение. Пишется в "
                        + "Section до первой постройки вида; после неё не переключается.",
                        "cut", "section"))),
                    ("trace_model", Sch.Nullable(Sch.Arr(
                        Sch.Num("Координата точки трассы в миллиметрах модели."),
                        "Точки трассы в координатах МОДЕЛИ, подряд x0, y0, x1, y1, ... Число координат "
                        + "чётное. Переводится проекцией опорного вида. Взаимоисключимо с trace_view."))),
                    ("trace_view", Sch.Nullable(Sch.Arr(
                        Sch.Num("Координата точки трассы в миллиметрах вида."),
                        "Точки трассы уже в координатах ВИДА, подряд x0, y0, ... — та система, в которой "
                        + "линия разреза хранит трассу. Взаимоисключимо с trace_model."))),
                    ("look", Sch.Nullable(Sch.Enum(
                        "Сторона, куда смотрят стрелки, относительно направления трассы "
                        + "(icutline_arrowpos.html: TRUE — слева).",
                        "left", "right"))),
                    ("look_vector", Sch.Nullable(Sch.Vec2(
                        "Направление взгляда вектором в координатах вида; обязан быть перпендикулярен "
                        + "секущим участкам. Взаимоисключимо с look."))),
                    ("x", Sch.Num("Координата X точки привязки разреза, в миллиметрах чертежа.", defaultTo: 0d)),
                    ("y", Sch.Num("Координата Y точки привязки разреза, в миллиметрах чертежа.", defaultTo: 0d)),
                    ("scale", Sch.Nullable(Sch.Num(
                        "Масштаб разреза. Не задано — умолчание КОМПАС (1:1).",
                        exclusiveMin: true, exclusiveMinValue: 0d))),
                    ("projection_link", Sch.Nullable(Sch.Bool(
                        "Сохранять ли привязку к проекции (это ПРИЗНАК, а не имя проекции). "
                        + "Не задано — как у опорного вида."))),
                    ("letter", Sch.Nullable(Sch.Str(
                        "Буква разреза. НЕ ПОДДЕРЖИВАЕТСЯ: ICutLine.Text только для чтения "
                        + "(icutline_text.html), букву присваивает КОМПАС. Заданная буква — отказ "
                        + "CAPABILITY_UNAVAILABLE, а не молчание.")))),
                WorkerCommands.CreateSectionView,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_update_section_view", "Изменить разрез или сечение чертежа",
                                "Меняет трассу существующего разреза или сечения, сторону стрелок, масштаб и точку привязки: трасса " +
                "пишется в опорную линию вида (ICutLine.Points, ICutLine.ArrowPos), геометрия — в вид " +
                "(IView.Scale/X/Y), каждая запись завершается IDrawingObject.Update. view_updated — только для " +
                "правки трассы (trace_view): она обязана перестроить изображение. При правке look, scale, x и y " +
                "она названа неприменимой, а возврат Update() остаётся в observed. НЕУДАВШАЯСЯ ПРОВЕРКА НЕ ДАЁТ " +
                "succeeded: правка трассы, " +
                "после которой Update() вернул false (изображение разреза не перестроено, измерено), и " +
                "масштаб/координаты, которые не перечитались заданными, — ОТКАЗ VERIFICATION_FAILED с " +
                "названной проверкой, частичным эффектом и выходом (kompas_rebuild_drawing_views, затем " +
                "kompas_get_section_view). Трасса сверяется ПО КООРДИНАТАМ, а не по числу точек. Для scale/x/y " +
                "решает перечитывание свойства, а не булев возврат Update(): на разных типах вида он не " +
                "вердикт. Новая трасса проверяется ТЕМ ЖЕ правилом, что при создании, " +
                "до записи. Ответ — тот же вид ДО и ПОСЛЕ, поэтому добавление вида не может сойти за правку. НЕ " +
                "ПОДДЕРЖИВАЕТСЯ и названо прямо: смена вида изображения — поле kind принимает только тот вид, " +
                "который у вида уже есть; запрос другого вида — отказ CAPABILITY_UNAVAILABLE с подсказкой удалить " +
                "вид и построить заново (измерено: у построенного вида Section не переключается, Update отвечает " +
                "false); буква — ICutLine.Text только для чтения. Габарит вида после правки сверяется с листом: " +
                "views_within_sheet, при выходе за рамку — предупреждение view_outside_sheet с именем вида (вид не " +
                "переносится).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("view_ref", Sch.Ref("#/$defs/reference")),
                    ("kind", Sch.Nullable(Sch.Enum(
                        "Вид изображения, который у вида уже есть: cut или section. Другой вид — отказ "
                        + "CAPABILITY_UNAVAILABLE: удалите вид и постройте заново.",
                        "cut", "section"))),
                    ("trace_view", Sch.Nullable(Sch.Arr(
                        Sch.Num("Координата точки трассы в миллиметрах вида."),
                        "Новая трасса в координатах ВИДА, подряд x0, y0, ... Не задано — трасса не "
                        + "меняется."))),
                    ("look", Sch.Nullable(Sch.Enum(
                        "Новая сторона стрелок относительно направления трассы.", "left", "right"))),
                    ("scale", Sch.Nullable(Sch.Num(
                        "Новый масштаб разреза.", exclusiveMin: true, exclusiveMinValue: 0d))),
                    ("x", Sch.Nullable(Sch.Num("Новая координата привязки по X, в миллиметрах чертежа."))),
                    ("y", Sch.Nullable(Sch.Num("Новая координата привязки по Y, в миллиметрах чертежа.")))),
                WorkerCommands.UpdateSectionView,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_get_section_view", "Прочитать разрез или сечение чертежа",
                "Читает вид-разрез по ссылке: тип вида, вид изображения (kind: cut — разрез, section — "
                + "сечение, по прочитанному Section), значение Section, масштаб, точку привязки, "
                + "трассу линии разреза в мм вида, сторону стрелок, букву, обозначение (например "
                + "«А-А(1:1)»), файл-источник, число объектов, шаг/угол/стиль штриховки. Линия берётся "
                + "как СОБСТВЕННЫЙ опорный объект вида (IAssociationView.BaseObject), поэтому разрез, "
                + "переоткрытый с диска, читается тем же маршрутом, что и только что созданный. "
                + "Вид другого типа отвергается INVALID_ARGUMENT с названным типом: чужой вид разрезом "
                + "не считается. Режим (simple/stepped/broken) ВЫВОДИТСЯ из трассы: две точки — simple, "
                + "три — broken, больше — stepped при параллельных секущих и broken при угле. Габарит разреза читается и "
                + "сверяется с местом внутри рамок листа: views_within_sheet с числами, при выходе за "
                + "рамку — предупреждение view_outside_sheet с именем вида. Только чтение.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("view_ref", Sch.Ref("#/$defs/reference"))),
                WorkerCommands.GetSectionView,
                requiresDocument: true),

            Mutation("kompas_delete_section_view", "Удалить разрез или сечение чертежа",
                "Удаляет вид-разрез документированным IDrawingObject.Delete() и, если не задан "
                + "keep_cut_line, линию разреза — отдельным Delete(), потому что ядро вид удаляет, а "
                + "линию оставляет (измерено). Ответ называет, что именно удалено: вид, линия, сколько "
                + "видов осталось. Вид другого типа отвергается INVALID_ARGUMENT с названным типом до "
                + "любого удаления. Сечение удаляется тем же маршрутом, что разрез.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("view_ref", Sch.Ref("#/$defs/reference")),
                    ("keep_cut_line", Sch.Nullable(Sch.Bool(
                        "Оставить линию разреза в чертеже. Не задано — удаляется вместе с видом.")))),
                WorkerCommands.DeleteSectionView,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_list_drawing_views", "Перечень видов чертежа",
                "Читает виды чертежа через IKompasDocument2D.ViewsAndLayersManager.Views: номер, имя, "
                + "тип, масштаб, координаты точки привязки и — для ассоциативных видов — файл-источник, "
                + "имя проекции, видимость скрытых и осевых линий, число объектов. Габарит вида читается "
                + "документированным маршрутом (IView.Number → ksGetViewReference → ksGetObjGabaritRect, "
                + "справка v24: iview_number.html, ksdocument2d_ksgetviewreference.html, "
                + "ksdocument2d_ksgetobjgabaritrect.html) и отдаётся полями gabarit_min/gabarit_max в мм "
                + "листа; вид за рамкой назван предупреждением view_outside_sheet с его именем, а "
                + "непрочитанный габарит — пометкой, а не нулём. У вида-разреза называется вид "
                + "изображения (kind: cut — разрез, section — сечение) по прочитанному Section. Только "
                + "чтение. ЛИСТ читается отдельно: формат, ориентация, кратность, стороны в мм и место "
                + "внутри рамок приходят в контексте документа (kompas_get_context, поле sheet) — "
                + "прочитайте его ДО расстановки видов, чтобы выбрать лист по габаритам и масштабу. "
                + "ПОДСКАЗКА ФОРМАТА: если вид оказался за рамкой, "
                + "примечание view_outside_sheet говорит, помещается ли изображение в свободное место "
                + "ТЕКУЩЕГО листа (тогда вид надо сдвинуть) или называет наименьший стандартный формат "
                + "A4…A0 с ориентацией, в который габарит видов помещается при текущем масштабе. Лист "
                + "сервер сам не меняет. КОНТУР ВИДА: поля contour_min/contour_max (мм листа) и "
                + "contour_view_min/contour_view_max (мм вида) - объединение габаритов объектов ГЕОМЕТРИИ "
                + "вида, без размеров и надписей; не прочитан - null и пометка в notes; у системного вида "
                + "контура нет. У повёрнутого вида (IView.Angle) поля мм вида пересчитаны обратным "
                + "поворотом; сам угол отдаётся полем angle_deg. У нулевого габарита NURBS после "
                + "открытия контур берётся по контрольным точкам (огибающая) и это названо в notes."
                + DimensionPlacementRuleText,
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.ListDrawingViews,
                requiresDocument: true),

            ReadOnly("kompas_list_dimensions", "Перечень размеров вида чертежа",
                                "Читает размеры выбранного вида через ISymbols2DContainer, полученный из IView: LineDimensions, " +
                "RadialDimensions, DiametralDimensions, AngleDimensions. Для каждого размера отдаётся тип отрисовки " +
                "(IDrawingObject.DrawingObjectType), признак Valid, значение в миллиметрах и точки. ЧТЕНИЕ ИЗ " +
                "ПЕРЕОТКРЫТОГО ДОКУМЕНТА: инструмент берёт размеры ТЕКУЩЕГО дескриптора документа, поэтому после " +
                "close/open он читает объекты переоткрытого файла, а не сохранённый ранее DTO или освобождённую " +
                "RCW. ОГРАНИЧЕНИЕ, НАЗВАННОЕ ПРЯМО: значение линейного размера считается по координатам точек " +
                "(X1/Y1/X2/Y2), потому что справка не публикует готовое номинальное значение; ассоциативность " +
                "размера к модели не читается и не заявляется. ВАЖНО: value_mm — это ГЕОМЕТРИЯ размера (для " +
                "диаметрального и радиального — РАДИУС в миллиметрах листа, БЕЗ учёта масштаба вида), а НЕ номинал; " +
                "число, которое показывает размер, отдаётся отдельным полем nominal_mm (диаметр для диаметрального, " +
                "радиус для радиального, расстояние для линейного), рядом — caption (текст подписи) и " +
                "caption_overridden (число переопределено, а не вычислено). Три последних поля читаются " +
                "документированным IDimensionText и пусты, если объект на него не отвечает; число берётся из ТЕКСТА " +
                "подписи, потому что IDimensionText.NominalValue перечитывается как собственное значение ядра " +
                "(листовой радиус, удвоенный у диаметрального), а не как показанное число. УГЛОВОЙ размер " +
                "отдаёт value_deg (IDimensionText.NominalValue, документировано как угол). ТЕКСТ И ДОПУСК " +
                "читаются в prefix/suffix (IDimensionText.Prefix/Suffix → ITextLine.Str), sign, tolerance, " +
                "tolerance_on, deviation_on, high/low_deviation_mm, deviation_type и accuracy. ПОЛЕ v25 sign_text — " +
                "произвольный текст, заменяющий знак размерной надписи (IDimensionText.SignText → ITextLine.Str, " +
                "только чтение, «КОМПАС v25»); на v24 поля нет, и unavailable_fields называет версию. " +
                "ПОЛОЖЕНИЕ: position_mm - перечитанная точка размерной линии (X3/Y3 линейного) или полки " +
                "(ShelfX/ShelfY радиального); у диаметрального углы/длина полки отдаются text_type, " +
                "shelf_angle_deg и shelf_length_mm (IDimensionParams).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("view_ref", Sch.Ref("#/$defs/reference")),
                    ("limit", Sch.Nullable(Sch.Num(
                        "Предел числа возвращаемых размеров. Не задано — умолчание сервера.",
                        exclusiveMin: true, exclusiveMinValue: 0d)))),
                WorkerCommands.ListDimensions,
                requiresDocument: true),

            ReadOnly("kompas_check_text_overlap", "Проверить наложения надписей на листе",
                "Перечисляет наложения НАДПИСЕЙ чертежа: текст размеров всех видов, обозначения видов и "
                + "разрезов, технические требования и основную надпись. Что считается наложением: "
                + "прямоугольники ДВУХ надписей пересекаются по площади; касание (общая граница без площади) "
                + "наложением не считается. Выносные и размерные линии с геометрией и между собой НЕ "
                + "сравниваются, поэтому вложенные размеры, чьи линии законно пересекаются, наложением не "
                + "считаются — сравнивается только ТЕКСТ. Прямоугольник размерной надписи ВЫЧИСЛЕН, а не "
                + "прочитан: справка v24 публикует размер надписи (IDimensionText.Width/Height) и положение "
                + "размерной линии (ILineDimension.X3/Y3), но не её прямоугольник; смещения взяты измерением "
                + "(зазор 1,0 мм от размерной линии, поле строки 1,19 мм сверху и снизу, отступ 2,0 мм от "
                + "конца полки). Прямоугольники обозначений, технических требований и основной надписи "
                + "читаются документированным маршрутом. Пустой перечень означает, что лист чист по "
                + "проверенным надписям, и texts_checked называет, СКОЛЬКО надписей поставлено: ноль надписей "
                + "— это не «чисто», а «не прочитано», и такой ответ называет причину в notes. Как устранить: "
                + "сдвинуть position размерной линии у ЛИНЕЙНОГО, полку у РАДИАЛЬНОГО (ShelfX/ShelfY) и "
                + "полку у ДИАМЕТРАЛЬНОГО (IDimensionParams.TextType/ShelfAngle/ShelfLength). Порядок — от самого "
                + "глубокого наложения. НОВЫЙ ВИД НАЛОЖЕНИЯ: поле geometry_overlaps перечисляет "
                + "caption_on_geometry (надпись размера пересекает документированную геометрию вида: отрезок, "
                + "окружность, дугу - своей формой, прочие объекты - габаритом) и "
                + "dimension_line_inside_contour (размерная линия внутри контура; position есть у всех трёх "
                + "видов размеров, у диаметрального — полкой IDimensionParams). Дуга проверяется как полная окружность (LIMIT). Если "
                + "геометрия вида не прочитана, это названо в notes и verification, а не выдано за «чисто»."
                + DimensionPlacementRuleText + " Только чтение.",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.CheckTextOverlap,
                requiresDocument: true),

            Mutation("kompas_add_dimension", "Поставить размер на виде",
                                "Линейный, радиальный, диаметральный или угловой размер в выбранном виде через ISymbols2DContainer, " +
                "полученный из IView: LineDimensions.Add(), RadialDimensions.Add(), DiametralDimensions.Add(), " +
                "AngleDimensions.Add(ksDrADimension) - каждый Add() возвращает объект, свойства которого задаются затем. " +
                "УГЛОВОЙ размер задаётся point1 (вершина), point2 и point3 (по точке на каждой стороне); выбирается "
                + "меньшая дуга, angle1/angle2/radius/x1/y1/x2/y2 пишутся до Update, значение читается из "
                + "IDimensionText.NominalValue. ТЕКСТ И ДОПУСК: prefix/suffix (ITextLine.Str через read-only "
                + "IDimensionText.Prefix/Suffix), знак (Sign: 0 нет, 1 диаметр, 2 квадрат, 3 радиус, 4 метрическая "
                + "резьба), квалитет (Tolerance/ToleranceOn), отклонения (HighDeviationMm/LowDeviationMm через "
                + "InitDeviations, DeviationOn/DeviationType) и Accuracy — все читаются обратно после Update. "
                + "ИЗМЕРЕНО: ручные отклонения очищают квалитет (так документировано у InitDeviations), "
                + "поэтому tolerance и high/low_deviation_mm одновременно не дают квалитета. ОГРАНИЧЕНИЕ " +
                "НАЗВАНО ПРЯМО: размер привязан к ТОЧКАМ вида в координатах вида, а не к топологии модели; " +
                "АССОЦИАТИВНОСТЬ РАЗМЕРА К МОДЕЛИ НЕ ЗАЯВЛЯЕТСЯ. Ответ - размер, ПЕРЕЧИТАННЫЙ из объекта (значение, " +
                "точки, признак Valid), а не эхо запроса. Изменение модели влечёт перечитывание вида, но НЕ " +
                "обновление размера. КООРДИНАТЫ И МАСШТАБ: точки размера - в миллиметрах ВИДА (модели), а радиус " +
                "диаметрального и радиального ядро берёт в миллиметрах ЛИСТА; сервер умножает радиус на масштаб " +
                "вида, поэтому value_mm задаётся в миллиметрах модели. Число размера ядро выводит из листового " +
                "радиуса, поэтому при масштабе ≠ 1:1 сервер задаёт его через IDimensionText.NominalValue и тем " +
                "снимает автономинал: в таком виде число диаметрального и радиального размера задаётся явно и за " +
                "геометрией НЕ следует. Созданный " +
                "размер перечитывается: расхождение центра, радиуса или числа с заданными - ОТКАЗ, а не успех. " +
                "ЧИСЛО И ГЕОМЕТРИЯ В ОТВЕТЕ РАЗЛИЧЕНЫ: value_mm - измеренная ГЕОМЕТРИЯ (для радиального и " +
                "диаметрального радиус, мм модели), nominal_mm - ЧИСЛО на чертеже (для диаметрального диаметр, " +
                "то есть 2 × радиус; для радиального радиус; при масштабе ≠ 1:1 оно задаётся явно). " +
                "POSITION У ДИАМЕТРАЛЬНОГО: IDiametralDimension не имеет ShelfX/ShelfY, но дополнительный " +
                "интерфейс IDimensionParams документирует TextType=ksDTPOnShelf, ShelfAngle и ShelfLength "
                + "(idimensionparams_props.html). Сервер переводит position (точку в мм вида) в угол и длину "
                + "полки от центра, ставит TextType, пишет ShelfAngle/ShelfLength до Update. ИЗМЕРЕНО: "
                + "запись ShelfAngle задаёт и IDiametralDimension.Angle, а перечитанное поле "
                + "shelf_angle_deg — собственное значение ShelfAngle, которое на смещённом от начала вида "
                + "центре может не совпадать с направлением на position; сверка идёт по перечитанному "
                + "Angle и ShelfLength, расхождение — отказ VERIFICATION_FAILED с частичным эффектом. "
                + "Для РАДИАЛЬНОГО position подтверждается чтением: " +
                "перед ShelfX/ShelfY сервер ставит документированный IDimensionParams.TextType = " +
                "ksDTPOnShelf (idimensionparams_texttype.html), после Update перечитывает ShelfX/ShelfY, " +
                "и расхождение с запросом даёт отказ с частичным эффектом; point2 ответа — ПРОЧИТАННАЯ " +
                "точка полки, а не эхо запроса. У ДИАМЕТРАЛЬНОГО ANGLE остаётся отдельной ручкой: angle_deg " +
                "(IDiametralDimension.Angle, «Угол наклона размерной линии») поворачивает размерную линию. "
                + "УДАЛЕНИЯ И ПРАВКИ уже " +
                "поставленного размера НЕТ (LIMIT): IDimension не публикует адрес объекта, а позиция в " +
                "коллекции не является постоянным идентификатором — то же правило, по которому не принимаются " +
                "позиции рёбер, поэтому ссылка размера не резолвится назад; размеры, поставленные в один " +
                "центр, разводят по разным центрам ДО постановки. " +
                "НАЛОЖЕНИЕ НАДПИСИ: после постановки ответ называет наложения ТЕКСТА нового размера на другие " +
                "надписи листа (поле overlaps и предупреждение caption_overlaps с прямоугольниками обоих); это " +
                "ПРЕДУПРЕЖДЕНИЕ, а не отказ — размер поставлен, и сдвинуть его решает клиент. СОВЕТ ЗАВИСИТ " +
                "ОТ ТИПА: для линейного — position (X3/Y3), для радиального — position (полка ShelfX/ShelfY), "
                + "для диаметрального — position (полка через IDimensionParams.ShelfAngle/ShelfLength). " +
                "Наложения ЛИНИЙ не проверяются: у вложенных размеров выносные линии пересекаются законно. " +
                "Весь лист проверяет kompas_check_text_overlap. Ответ несёт position_mm - перечитанное " +
                "положение (X3/Y3 линейного или полка радиального) и geometry_overlaps - надпись на " +
                "геометрии или размерная линия внутри контура с советом, куда вынести position." +
                DimensionPlacementRuleText,
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("view_ref", Sch.Ref("#/$defs/reference")),
                    ("dimension_type", Sch.Enum(
                        "Тип размера. Перечень проверяется ДО обращения к КОМПАС.",
                        "linear", "radial", "diametral", "angular")),
                    ("point1", Sch.Vec3(
                        "Первая точка привязки линейного размера; для радиального и диаметрального — "
                        + "центр измеряемой дуги или окружности; для углового — вершина угла, в координатах вида.")),
                    ("point2", Sch.Nullable(Sch.Vec3(
                        "Вторая точка привязки линейного размера; для углового — точка на первой стороне. "
                        + "Для радиального и диаметрального игнорируется (справка описывает центр Xc/Yc и "
                        + "радиус, а не вторую точку)."))),
                    ("point3", Sch.Nullable(Sch.Vec3(
                        "Точка на второй стороне углового размера. Обязательна при dimension_type=angular "
                        + "и не применяется к остальным типам."))),
                    ("position", Sch.Nullable(Sch.Vec3(
                        "Положение размерной линии: для линейного — X3/Y3, для радиального — точка полки "
                        + "(ShelfX/ShelfY), для диаметрального — желаемая точка полки в мм вида (сервер "
                        + "переводит её в IDimensionParams.ShelfAngle/ShelfLength и TextType=ksDTPOnShelf). "
                        + "У РАДИАЛЬНОГО сервер ставит документированный IDimensionParams.TextType = "
                        + "ksDTPOnShelf (idimensionparams_texttype.html), затем пишет ShelfX/ShelfY и после "
                        + "Update перечитывает их; расхождение — отказ с частичным эффектом. "
                        + "У ДИАМЕТРАЛЬНОГО угол/длина полки тоже сверяются перечитыванием. "
                        + "Не задано у linear/radial — сервер сам ставит размер за контуром вида на свободный "
                        + "уровень и пишет position (контур не прочитан — названный пробел, умолчание ядра). "
                        + "Явный position клиента не сдвигается."))),
                    ("angle_deg", Sch.Nullable(Sch.Num(
                        "Угол наклона размерной линии в ГРАДУСАХ, ТОЛЬКО для diametral "
                        + "(IDiametralDimension.Angle, idiametraldimension_angle.html — документированное "
                        + "записываемое свойство). Значение перечитывается после Update(): расхождение — "
                        + "ОТКАЗ VERIFICATION_FAILED с частичным эффектом, а не успех. Для linear и radial "
                        + "поле отвергается INVALID_ARGUMENT: у этих типов угол не документирован, а "
                        + "положение задаётся position.",
                        -360d, 360d))),
                    ("prefix", Sch.Nullable(Sch.Str(
                        "Текст перед номиналом (IDimensionText.Prefix → ITextLine.Str). Не задан — не пишется.",
                        maxLength: 256))),
                    ("suffix", Sch.Nullable(Sch.Str(
                        "Текст после номинала (IDimensionText.Suffix → ITextLine.Str), например «4 отв.» или "
                        + "подпись резьбы. Не задан — не пишется.", maxLength: 256))),
                    ("sign", Sch.Nullable(Sch.Int(
                        "Номер условного значка перед номиналом (IDimensionText.Sign): 0 нет, 1 диаметр, "
                        + "2 квадрат, 3 К-радиус, 4 М-метрическая резьба, >4 символ шрифта SignFont.",
                        0, 255))),
                    ("tolerance", Sch.Nullable(Sch.Str(
                        "Квалитет/допуск в надписи (IDimensionText.Tolerance), например H9.",
                        maxLength: 64))),
                    ("tolerance_on", Sch.Nullable(Sch.Bool(
                        "Показывать квалитет (IDimensionText.ToleranceOn). Не задано — не пишется."))),
                    ("high_deviation_mm", Sch.Nullable(Sch.Num(
                        "Верхнее отклонение, мм (IDimensionText.InitDeviations). Задаётся парой с "
                        + "low_deviation_mm."))),
                    ("low_deviation_mm", Sch.Nullable(Sch.Num(
                        "Нижнее отклонение, мм; пара к high_deviation_mm."))),
                    ("deviation_on", Sch.Nullable(Sch.Bool(
                        "Показывать отклонения/предельные значения (IDimensionText.DeviationOn)."))),
                    ("deviation_type", Sch.Nullable(Sch.Enum(
                        "Тип отклонений (IDimensionText.DeviationType, ksDimensionDeviationEnum): deviation — "
                        + "отклонения, limits — предельные значения друг под другом, line_limits — в строку.",
                        "deviation", "limits", "line_limits"))),
                    ("accuracy", Sch.Nullable(Sch.Int(
                        "Знаков после запятой (IDimensionText.Accuracy, ksAccuracyEnum): -1 по умолчанию … 10.",
                        -1, 10))),
                    ("value_mm", Sch.Nullable(Sch.Num(
                        "Значение размера, мм: для радиального и диаметрального — радиус. Не задано — "
                        + "радиус выводится из point2 (точки на окружности); для линейного значение "
                        + "читается как расстояние между точками.",
                        exclusiveMin: true, exclusiveMinValue: 0d)))),
                WorkerCommands.AddDimension,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_set_title_block", "Заполнить основную надпись",
                                "Записывает значения в ячейки основной надписи через ILayoutSheet.Stamp → IStamp: IStamp.Text(Id) " +
                "ВОЗВРАЩАЕТ IText (чтение — не установщик), запись идёт через IText.Str, затем IStamp.Update(). " +
                "ОТВЕТ ГОВОРИТ, ЧТО ИЗМЕНИЛОСЬ, В КАЖДОМ ОТВЕТЕ (и в успехе, и в отказе): document_changed — " +
                "сравнение чтения ячеек ДО и ПОСЛЕ вызова; kompas_document_changed_before/after — " +
                "документированный признак самого ядра IKompasDocument.Changed (false→true называется, а не " +
                "скрывается). ПОВТОР ТОГО ЖЕ ЗНАЧЕНИЯ ИЗМЕНЕНИЕМ НЕ СЧИТАЕТСЯ: если ни одна ячейка не " +
                "изменилась, ответ успешен с document_changed=false, ревизия Хоста и его признак изменения НЕ " +
                "двигаются, а в warnings приходит title_block_unchanged. ЗАМЕНА ССЫЛКИ ИЛИ ВЫРАЖЕНИЯ ЛИТЕРАЛОМ " +
                "называет прежнее значение в warnings (stamp_cell_<номер>_link_replaced / " +
                "_expression_replaced): ячейка с элементом ksTItHyperText либо читающаяся выражением вида " +
                "«^(#…~» (измерено на ячейке масштаба) теряет связь с видом/параметром. " +
                "ГРАНИЦА, НАЗВАННАЯ ПРЯМО: справка SDK НЕ документирует числовые идентификаторы ячеек — " +
                "соответствие «наименование / обозначение / материал / масштаб / разработал / проверил» номерам " +
                "ячеек в ней отсутствует. Документированный IStamp.IsCellPresent в поставляемом interop " +
                "отсутствует (LIMIT), поэтому номер вне измеренного диапазона 0…63 принимается с " +
                "предупреждением cell_id_outside_layout_not_checked: ядро принимает произвольный номер и " +
                "читает его обратно (измерено: id 9999). ГОДНЫЕ НОМЕРА даёт kompas_get_title_block с ПУСТЫМ " +
                "cell_ids: он возвращает раскладку — все ячейки, ответившие IText (номер, текст, linked), — а " +
                "не список из справки. Ключ cells — десятичный номер БЕЗ кавычек и без имени графы: " +
                "строковый ключ \"1\" принимается как Int32, а ключ '\"1\"' или 'DB_3' отвергается " +
                "INVALID_ARGUMENT до обращения к КОМПАС. " +
                "Поэтому номера ячеек задаёт вызывающий (cells = {«<номер>»: «значение»}), " +
                "а сервер ПЕРЕЧИТЫВАЕТ каждую ячейку после Update(): ячейка, значение которой не совпало с " +
                "записанным, — ОТКАЗ VERIFICATION_FAILED с именами всех разошедшихся ячеек, а не «успех с " +
                "примечанием». ЧАСТИЧНЫЙ ЭФФЕКТ НАЗЫВАЕТСЯ ТОЛЬКО ПО ФАКТУ ИЗМЕНЕНИЯ: если хоть одна " +
                "запрошенная ячейка сдвинулась, отказ говорит partial_effects=true и называет изменившиеся; " +
                "если не сдвинулась НИ ОДНА, отказ идёт с partial_effects=false и document_changed=false, " +
                "ревизия Хоста не двигается, а текст называет ячейки, которые уже имели запрошенное " +
                "значение, и ячейки, которые его не приняли: документ не изменён. У части ячеек текст " +
                "задаётся выражением-параметром (например, масштаб — ссылкой на вид), и литерал его не " +
                "заменяет: раскладку читает kompas_get_title_block. Ключ, не являющийся числом, отвергается " +
                "INVALID_ARGUMENT, потому что Text(Id) принимает Int32. СВЯЗЬ С МОДЕЛЬЮ называется ДЛЯ " +
                "КАЖДОЙ ячейки, у которой она измерена: чертёж с ассоциативными видами заполняет ячейку 1 из " +
                "ksPart.name (наименование), а ячейку 2 - из ksPart.marking (обозначение), и при " +
                "перестроении видов ядро перезаписывает их из модели (обозначение при пустом свойстве " +
                "модели обнуляется). Ответ называет это per cell (unverified_aspects: stamp_cell_<номер>_" +
                "follows_model) вместе с выходом: задать имя и обозначение модели при её создании " +
                "(kompas_create_document, kind=part, name и marking) либо заполнить ячейки заново после " +
                "перестроения.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("cells", Sch.Map(
                        Sch.Str("Текст ячейки."),
                        "Объект «номер ячейки» → «текст»: ключ — десятичный номер ячейки (Int32) без кавычек "
                        + "и без имени графы, значение — строка текста. Соответствие понятий (наименование, "
                        + "обозначение, …) номерам справка не документирует; годные номера возвращает "
                        + "kompas_get_title_block с пустым cell_ids (раскладка)."))),
                WorkerCommands.SetTitleBlock,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_set_sheet_format", "Сменить формат листа чертежа",
                "Меняет формат листа СУЩЕСТВУЮЩЕГО чертежа документированным маршрутом: ILayoutSheet.Format "
                + "→ ISheetFormat (свойства Format, VerticalOrientation, FormatMultiplicity, FormatWidth, "
                + "FormatHeight), затем ОБЯЗАТЕЛЬНЫЙ ILayoutSheet.Update — справка v24 прямо говорит, что "
                + "изменения свойств формата вступают в силу только после него (ilayoutsheet_format.html, "
                + "ilayoutsheet_update.html, isheetformat_format.html). ИЗМЕРЕНО: до Update свободное место "
                + "внутри рамок остаётся прежнего размера. ОТВЕТ НАЗЫВАЕТ ЛИСТ ДО и ПОСЛЕ: формат, "
                + "ориентацию, кратность, стороны в мм и место внутри рамок (GetPlaceInsideFrames) — это "
                + "чтение из документа, а не эхо запроса; расхождение запрошенного и прочитанного — отказ "
                + "VERIFICATION_FAILED с обоими значениями, а не успех. Изменение листа помечается ревизией: "
                + "прежние ссылки гасятся, как у любой правки. Повтор текущего формата не пишется: ответ "
                + "успешен с document_changed=false и ревизия не двигается. "
                + "ФОРМАТ: стандартный a0…a5 (ориентация portrait/landscape, кратность) или произвольный "
                + "user с сторонами sheet_width_mm/sheet_height_mm; у стандартного формата стороны не "
                + "задаются, у произвольного не задаются ориентация и кратность — справка относит эти поля "
                + "именно так. СТОРОНЫ В ММ читаются из документа (FormatWidth/FormatHeight) и уже включают "
                + "кратность; измерено, что A5 читается как 148.5, а не 148. "
                + "ЧЕГО ИНСТРУМЕНТ НЕ ДЕЛАЕТ: виды не переставляет и масштаб не меняет — вид, оказавшийся за "
                + "рамкой нового листа, называется kompas_list_drawing_views (view_outside_sheet вместе с "
                + "подсказкой наименьшего подходящего формата), а сдвигает его клиент. Формат выбирайте по "
                + "габаритам изображений и их масштабу ДО расстановки видов: A4 — шаблон КОМПАС, а не "
                + "умолчание ЕСКД.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("sheet_format", Sch.Enum(
                        "Формат листа: a0…a5 — стандартные (ksdocumentformatenum.html), user — произвольный "
                        + "со сторонами sheet_width_mm и sheet_height_mm.",
                        "a0", "a1", "a2", "a3", "a4", "a5", "user")),
                    ("sheet_orientation", Sch.Nullable(Sch.Enum(
                        "Ориентация листа: portrait — книжная, landscape — альбомная. Не задана — остаётся "
                        + "текущая. Только у стандартного формата.",
                        "portrait", "landscape"))),
                    ("sheet_multiplicity", Sch.Nullable(Sch.Int(
                        "Кратность стандартного формата: лист в N раз шире по короткой стороне (N ≥ 1). Не "
                        + "задана — остаётся текущая. Только у стандартного формата: допустимый верхний "
                        + "предел справка не публикует, вердикт даёт чтение листа после Update."))),
                    ("sheet_width_mm", Sch.Nullable(Sch.Num(
                        "Ширина произвольного формата (sheet_format=user), мм; задаётся только вместе с "
                        + "sheet_height_mm.",
                        exclusiveMin: true, exclusiveMinValue: 0d))),
                    ("sheet_height_mm", Sch.Nullable(Sch.Num(
                        "Высота произвольного формата (sheet_format=user), мм.", 
                        exclusiveMin: true, exclusiveMinValue: 0d)))),
                WorkerCommands.SetSheetFormat,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_export_drawing", "Выгрузить чертёж в DXF или DWG",
                                "Экспорт чертежа документированным маршрутом конвертера: IApplication.Converter → " +
                "IConverter.GetFilter(docType, saveAs, out command) → IConverter.Convert(InputFile, Outfile, " +
                "Command, ShowParam). Справка задаёт результат Convert прямо: 1 — успешное завершение, 0 — неудача. " +
                "Опубликованы ТОЛЬКО форматы, для которых справка называет программный маршрут: dxf и dwg " +
                "(iconverter_getfilter.html: FORMAT_DXF=1, FORMAT_DWG=2). PDF в справке SDK НЕ описан как " +
                "программный маршрут и отвергается FORMAT_UNAVAILABLE по имени, а не предпринимается вслепую. " +
                "Результат подтверждается НЕЗАВИСИМОЙ проверкой файла: существование, непустой размер и форма " +
                "содержимого — конвертер v24 пишет выгрузку ZIP-контейнером (сигнатура «PK»), и это НАЗВАНО в " +
                "ответе, как и обычные сигнатуры (заголовок секции для DXF, «AC10xx» для DWG). Так " +
                "документированный успех, не давший файла, не проходит, а документированная неудача не превращается " +
                "в успех из-за наличия файла. Перезапись существующего файла возможна только с явным overwrite=true.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("output_path", Sch.Ref("#/$defs/output_path")),
                    ("format", Sch.Enum(
                        "Формат выгрузки. PDF не документирован как программный маршрут и не принимается.",
                        "dxf", "dwg")),
                    ("overwrite", Sch.Nullable(Sch.Bool(
                        "Перезаписать существующий файл. По умолчанию false: перезапись без явного "
                        + "согласия — молчаливая потеря данных.", false)))),
                WorkerCommands.ExportDrawing,
                requiresDocument: true),

            Mutation("kompas_edit_view", "Изменить вид чертежа",
                "Изменяет СУЩЕСТВУЮЩИЙ вид документированными записываемыми свойствами: масштаб "
                + "(IView.Scale), точку привязки (IView.X / IView.Y), поворот (IView.Angle) и "
                + "проекционную связь с опорным видом (IAssociationView.ProjectionLink). "
                + "Справка v24 задаёт их прямо "
                + "записываемыми и требует IDrawingObject.Update: «Свойство вступает в силу после вызова "
                + "метода IDrawingObject::Update» (iview_scale.html, iview_x.html, iview_y.html, "
                + "iview_props.html, idrawingobject_update.html; iview_angle.html v25). "
                + "ИЗМЕРЕНО: производный вид с ProjectionLink=true игнорирует angle_deg; для поворота "
                + "связь снимается (projection_link=false) в том же вызове — если поле не задано, сервер "
                + "снимает её сам при angle_deg и называет это проверкой projection_link_cleared_for_angle. "
                + "LIMIT: положение надписи обозначения вида (IViewDesignation.DrawingText → QI "
                + "IDrawingText.X/Y) не поддерживается: v24 принимает запись X/Y и читает её до Update, "
                + "но IDrawingText.Update возвращает false и восстанавливает автоматическую точку, а "
                + "save→reopen возвращает прежнее положение. Документированного работающего маршрута "
                + "для надписи ассоциативного вида не найдено. Ответ даёт вид ДО и ПОСЛЕ и признак совпадения "
                + "перечитанных полей с заданными: положительное доказательство — ИЗМЕНЕНИЕ И "
                + "ПЕРЕЧИТЫВАНИЕ того же объекта, а не добавление нового вида. Не заданное свойство не "
                + "пишется (null — «не трогать», а не выдуманное умолчание). После правки габарит вида "
                + "сверяется с местом внутри рамок листа: views_within_sheet с числами, при выходе за "
                + "рамку — предупреждение view_outside_sheet с именем вида (вид не переносится). "
                + "Смена масштаба вида, в котором уже есть размеры, ОТВЕРГАЕТСЯ до изменения документа "
                + "(CAPABILITY_UNAVAILABLE, в details — имя вида и число размеров): листовой радиус "
                + "существующих размеров ядром не пересчитывается, и их геометрия разошлась бы с "
                + "масштабированной проекцией. Обход назван в тексте отказа: удалить размеры вида, "
                + "сменить масштаб, проставить размеры заново. Смена только точки привязки и смена "
                + "масштаба вида без размеров работают как прежде. "
                + "Отдельно: подавление вида "
                + "(IView.Visible, «видимый или погашенный») и удаление (IDrawingObject.Delete) "
                + "документированы, но этим инструментом НЕ выполняются — наличие маршрута изменения "
                + "масштаба их не подтверждает.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("view_ref", Sch.Ref("#/$defs/reference")),
                    ("scale", Sch.Nullable(Sch.Num(
                        "Новый масштаб вида. Не задано — масштаб не трогается.",
                        exclusiveMin: true, exclusiveMinValue: 0d))),
                    ("x", Sch.Nullable(Sch.Num("Новая координата привязки по X, в миллиметрах чертежа."))),
                    ("y", Sch.Nullable(Sch.Num("Новая координата привязки по Y, в миллиметрах чертежа."))),
                    ("angle_deg", Sch.Nullable(Sch.Num(
                        "Угол поворота вида в градусах (IView.Angle; iview_props.html, iview_angle.html). "
                        + "Перечитывается после Update; расхождение названо проверкой angle_changed."))),
                    ("projection_link", Sch.Nullable(Sch.Bool(
                        "Проекционная связь с опорным видом (IAssociationView.ProjectionLink; "
                        + "iassociationview_projectionlink.html). ИЗМЕРЕНО: связанный проекционный вид "
                        + "держит ориентацию и игнорирует angle_deg, поэтому для поворота производного "
                        + "вида связь надо снять (false).")))),
                WorkerCommands.EditView,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_rebuild_drawing_views", "Перестроить чертёж после изменения модели",
                "Перестраивает чертёж документированным маршрутом API7, чтобы ассоциативный вид заново "
                + "построил проекцию из изменённой модели: IDrawingDocument приводится к "
                + "IKompasDocument2D1, вызывается RebuildDocument() (справка v24: "
                + "ikompasdocument2d1_rebuilddocument.html — «Метод позволяет перестроить документ», "
                + "TRUE при успехе). ПЕРЕСТРОЕНИЕ СДВИГАЕТ ТОЧКИ ПРИВЯЗКИ ВИДОВ: измерено, что после "
                + "перестроения виды переезжают, поэтому "
                + "ответ называет КАЖДЫЙ переехавший вид в views_moved с прежней и новой точкой, а вид, у "
                + "которого точка не прочиталась, — в views_anchor_unread; прежнее расположение сервер НЕ "
                + "восстанавливает, его возвращает клиент через kompas_edit_view. ИЗМЕРЕНО ОТРАЖЕНИЕМ по поставляемому interop: "
                + "IKompasDocument2D1.RebuildDocument() объявлен и возвращает Boolean, тогда как "
                + "IDrawingDocument.RebuildViews (названный справкой) НЕ объявлен НИ ОДНИМ типом сборки "
                + "— отсутствие названо, а не выдано за рабочий маршрут. Ответ несёт возвращённое "
                + "значение (ПРОВЕРКА, а не вердикт) и вид, ПЕРЕЧИТАННЫЙ из свежего чтения коллекции: "
                + "перестроение подтверждается перечитыванием, а не булевым результатом вызова. "
                + "ОСНОВНАЯ НАДПИСЬ: перестроение перезаписывает ячейки, связанные с МОДЕЛЬЮ, и ответ "
                + "НАЗЫВАЕТ КАЖДУЮ изменившуюся ячейку с прежним и новым значением (title_block_changes; "
                + "ячейки читаются документированным IStamp.Text(Id) и обходом IStamp.GetNextColumnId) и "
                + "повторяет их в unverified_aspects (title_block_cells_changed). Молчаливого изменения "
                + "основной надписи нет; значения сервер НЕ восстанавливает — выход назван в ответе "
                + "(задать свойства модели либо заполнить ячейки заново kompas_set_title_block). "
                + "ГРАНИЦА: сверка геометрии проекции с изменённой моделью сервером не выполняется "
                + "(IView габарит не публикует).",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("view_ref", Sch.Ref("#/$defs/reference"))),
                WorkerCommands.RebuildDrawingViews,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_set_technical_demand", "Записать технические требования чертежа",
                                "Пишет блок технических требований документированным маршрутом API7: " +
                "IDrawingDocument.TechnicalDemand → ITechnicalDemand.Text (read-only свойство, отдающее интерфейс " +
                "IText) → IText.Str (запись) → ITechnicalDemand.Update() («применить заданные параметры технических " +
                "требований») → ПЕРЕЧИТЫВАНИЕ. Ответ несёт перечитанный текст и признак IsCreated («отображение " +
                "технических требований в документе»): успех Update() сам по себе доказательством не считается. " +
                "РАЗМЕЩЕНИЕ БЛОКА: применяется документированное авторазмещение (ITechnicalDemand.AutoPlacement, " +
                "itechnicaldemand_autoplacement.html), затем габариты блока (BlocksGabarits, " +
                "itechnicaldemand_blocksgabarits.html) сверяются со свободным местом листа " +
                "(ILayoutSheet.GetPlaceInsideFrames, ilayoutsheet_getplaceinsideframes.html); проверка " +
                "demand_within_sheet называет габарит блока (BlocksGabarits), а не границы нарисованного " +
                "текста: он может быть равен всему свободному месту листа, а текст стоит у нижней " +
                "границы блока; границы самого текста документированным маршрутом не читаются. Блок, " +
                "который после документированного переноса (записываемые BlocksGabarits) оказался вне " +
                "свободного места листа или размещение которого не " +
                "подтверждено чтением, — ОТКАЗ VERIFICATION_FAILED с частичным эффектом (текст и блок остаются " +
                "в документе) и названной недостигнутой проверкой; «успех при наложении на штамп» не выдаётся. " +
                "Перенос строки, добавленный ядром при переносе длинной строки, — ФОРМАТИРОВАНИЕ, а не потеря " +
                "текста: сравнение нормализует пробелы; пустой текст просит скрытый блок, и тогда ожидаемое " +
                "IsCreated = false. ГДЕ ВСТАНЕТ БЛОК: без поля position действует ТОЛЬКО авторазмещение, и " +
                "блок может лечь на вид — это называется в unverified_aspects (demand_overlaps_view) с " +
                "именами накрытых видов, но не отказ: раскладку выбирает клиент. Поле position " +
                "[x1, y1, x2, y2] в мм листа задаёт границы блока ДОКУМЕНТИРОВАННЫМ записываемым " +
                "BlocksGabarits (itechnicaldemand_blocksgabarits.html; измерено: четыре числа — две пары " +
                "углов, {0,2} = X, {1,3} = Y) и снимает авторазмещение (AutoPlacement=false): после Update() " +
                "границы ПЕРЕЧИТЫВАЮТСЯ, и расхождение — ОТКАЗ VERIFICATION_FAILED с частичным эффектом. " +
                "Наложение на надписи проверяет kompas_check_text_overlap.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("text", Sch.Str(
                        "Полный текст технических требований. Строки разделяются переводом строки.")),
                    ("position", Sch.Nullable(Sch.Arr(
                        Sch.Num("Координата границы блока в мм листа: x1, y1, x2, y2."),
                        "Границы блока технических требований по углам [x1, y1, x2, y2], мм листа. Не задано — "
                        + "ядро размещает блок само (AutoPlacement). Задано — записывается документированным "
                        + "BlocksGabarits, авторазмещение снимается, а прочитанный габарит сверяется с "
                        + "заданным. Наложение на вид не проверяется самим вызовом: его называет "
                        + "unverified_aspects, а весь лист — kompas_check_text_overlap.",
                        4, 4)))),
                WorkerCommands.SetTechnicalDemand,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_get_title_block", "Прочитать ячейки основной надписи",
                                "ЧИТАЕТ ячейки основной надписи и НИЧЕГО не записывает: IStamp.Text(Id) — свойство только для " +
                "чтения, отдающее IText, а IText.Str читается без изменения. Отдельный маршрут чтения нужен потому, " +
                "что установщик не свидетельствует сохранность: kompas_set_title_block СНАЧАЛА присваивает " +
                "IText.Str, и перечитывание совпадёт даже на документе, потерявшем значение при " +
                "сохранении/переоткрытии. Этот инструмент не несёт ожидаемого значения вовсе, поэтому годится как " +
                "независимая проверка «что реально лежит в документе сейчас». ПУСТОЙ cell_ids возвращает " +
                "РАСКЛАДКУ: все ячейки, ответившие IText в документированном диапазоне 0…63, с номером, " +
                "текстом и признаком linked, — это перечень годных номеров для kompas_set_title_block. ПОЛЕ linked: ячейка содержит " +
                "ссылку — элемент текста ksTItHyperText (itextitem_itemtype.html, kstextitemenum.html) либо " +
                "читается выражением вида «^(#…~» (измерено на ячейке масштаба ассоциативного чертежа); " +
                "литерал, записанный в такую ячейку, ЗАМЕНЯЕТ ссылку. ГРАНИЦА: справка SDK НЕ документирует " +
                "соответствие номеров ячеек понятиям (наименование, обозначение, …) — номера задаёт вызывающий; " +
                "документированный IStamp.IsCellPresent в поставляемом interop отсутствует (LIMIT), поэтому " +
                "exists отвечает только «ядро отдало IText по этому номеру», а не «номер есть в раскладке». " +
                "ПОЛЕ v25 tables_gabarits: габариты таблиц штампа (IStamp.TablesGabarits, вариант из чисел, " +
                "только чтение, «КОМПАС v25»); раскладку чисел справка не публикует, поэтому они идут в " +
                "порядке ядра, а на v24 поля нет и notes называет версию.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("cell_ids", Sch.Arr(
                        Sch.Str("Строковый номер ячейки (Int32 для IStamp.Text(Id))."),
                        "Номера ячеек для чтения. ПУСТОЙ список возвращает РАСКЛАДКУ: все ячейки, ответившие "
                        + "IText в документированном диапазоне 0…63, — это и есть перечень годных номеров, "
                        + "которого справка не публикует."))),
                WorkerCommands.GetTitleBlock,
                requiresDocument: true),

            ReadOnly("kompas_get_technical_demand", "Прочитать технические требования",
                                "ЧИТАЕТ блок технических требований и НИЧЕГО не записывает: IDrawingDocument.TechnicalDemand → " +
                "ITechnicalDemand.Text (свойство только для чтения, отдающее IText) → IText.Str (чтение); IsCreated " +
                "— «отображение технических требований в документе». Отдельный маршрут чтения нужен потому, что " +
                "kompas_set_technical_demand СНАЧАЛА перезаписывает текст, и перечитывание совпадёт даже на " +
                "документе, потерявшем блок при сохранении/переоткрытии. Этот инструмент не несёт ожидаемого текста " +
                "и потому служит независимой проверкой. РАЗМЕЩЕНИЕ: читаются признак авторазмещения и габариты " +
                "блока и сверяются со свободным местом листа (ITechnicalDemand.AutoPlacement/BlocksGabarits, " +
                "ILayoutSheet.GetPlaceInsideFrames) — ничего не записывается.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.GetTechnicalDemand,
                requiresDocument: true),

            // ── block VM "variables and material" (profile variables-material-minimal-v1) ──
            ReadOnly("kompas_list_variables", "Внешние переменные детали",
                                "ЧИТАЕТ внешние параметрические переменные ВЕРХНЕГО компонента детали и ничего не записывает: " +
                "IPart.VariableCollection() отдаёт «указатель на интерфейс массива внешних переменных», " +
                "перечисление — GetCount()/GetByIndex(), чтение — IVariable.name (только чтение), IVariable.value " +
                "(double) и IVariable.Expression (строка). ГРАНИЦА ОБЛАСТИ: это ВНЕШНИЕ переменные компонента, а НЕ " +
                "редактор всех параметров модели; поле scope отвечает «external/top_part» именно поэтому. Поле с " +
                "непрочитанным значением остаётся null с причиной в diagnostics — нулём или пустой строкой оно не " +
                "подменяется. Пустая коллекция — допустимое состояние и названа полем collection_empty; недоступная " +
                "коллекция пустым списком НЕ притворяется и приводит к отказу. Чтение не меняет ревизию и не " +
                "требует expected_revision.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("limit", Sch.Nullable(Sch.Int(
                        "Сколько переменных прочитать. Полный размер коллекции возвращается полем total "
                        + "всегда, поэтому усечённый ответ не примут за короткую коллекцию.",
                        min: 0,
                        max: 5000)))),
                WorkerCommands.ListVariables,
                requiresDocument: true),

            Mutation("kompas_set_variable", "Изменить внешнюю переменную",
                                "МЕНЯЕТ значение ИЛИ выражение одной внешней переменной детали, адресуя её ТОЧНЫМ именем. Порядок: " +
                "сначала проверяются документ, ревизия и наличие ИМЕННО этой переменной, затем выполняется запись " +
                "документированного свойства (IVariable.value или IVariable.Expression), затем обязательная " +
                "перестройка ksDocument3D.RebuildDocument, после чего значение и выражение ПЕРЕЧИТЫВАЮТСЯ из ВНОВЬ " +
                "ПОЛУЧЕННОЙ коллекции. ИЗМЕРЕНО: ksPart.RebuildModel, чья страница обещает передать внешние " +
                "переменные в модель, геометрию НЕ двигает и после перестройки документа возвращает прежнюю " +
                "глубину; перестраивает именно RebuildDocument. Ровно одно из value и expression; оба сразу или ни " +
                "одного — отказ до COM. В режиме value переменная, чьё выражение СЧИТАЕТ значение (формула или " +
                "ссылка), ОТКЛОНЯЕТСЯ с возвратом текущего выражения: запись числа уничтожила бы его молча. " +
                "Постоянное выражение-число — не формула, а само значение, поэтому такая переменная принимает " +
                "запись числа (ИЗМЕРЕНО: ядро обновляет её выражение до записанного числа). Возврат перестройки = " +
                "TRUE — исход вызова, а НЕ подтверждение результата: подтверждением служит перечитанное значение и " +
                "независимое измерение. Выражение считает КОМПАС; собственный вычислитель сервер не подставляет и " +
                "строку как код не исполняет.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("name", Sch.Str(
                        "Точное имя внешней переменной. Сравнивается ПОЛНОСТЬЮ и С УЧЁТОМ РЕГИСТРА "
                        + "(GetByName(name, testFullName=TRUE, testIgnoreCase=FALSE)); поиск подстрокой "
                        + "не выполняется.",
                        minLength: 1)),
                    ("value", Sch.Nullable(Sch.Num(
                        "Новое числовое значение в собственной размерности переменной. Только конечное "
                        + "число. Допустимо лишь для переменной БЕЗ активного выражения."))),
                    ("expression", Sch.Nullable(Sch.Str(
                        "Новое выражение; его считает КОМПАС. Пустая строка снимает выражение.")))),
                WorkerCommands.SetVariableValue,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_get_material", "Материал и плотность детали",
                                "ЧИТАЕТ обозначение материала верхнего компонента детали и его ФИЗИЧЕСКУЮ плотность. Имя — " +
                "ksPart.material (свойство ТОЛЬКО ДЛЯ ЧТЕНИЯ; справка прямо говорит «Обозначение материала можно " +
                "получить только у детали»). Плотность — документированный маршрут МЦХ API5: " +
                "ksPart.CalcMassInertiaProperties(ST_MIX_M|ST_MIX_KG).r, где единицу возвращаемых данных задаёт " +
                "АРГУМЕНТ вызова. При ST_MIX_M|ST_MIX_KG плотность публикуется в кг/м³ БЕЗ пересчёта сервером — " +
                "поля density_kg_per_m3, density_unit, density_route. ИЗМЕРЕНО: единицу задаёт АРГУМЕНТ вызова " +
                "документированного маршрута, сервер значение не пересчитывает, и оно переживает сохранение и " +
                "переоткрытие. ГРАНИЦА: чтение имени и чтение плотности — ДВА разных исхода; успешное чтение имени " +
                "не означает успешного чтения плотности, и они сообщаются раздельно. Нулевая или нечисловая " +
                "плотность, а также деталь без тела дают НАЗВАННЫЙ отказ, а не измеренную плотность; плотность из " +
                "справочника сервера НЕ подставляется. Поле get_density_raw_diagnostic несёт СТАРЫЙ getter " +
                "ksPart.GetDensity() как ДИАГНОСТИКУ: его страница называет г/куб.мм, а ядро отдаёт значение, " +
                "согласованное с г/куб.см (измерено), поэтому оно НЕ публикуется как плотность.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.GetMaterial,
                requiresDocument: true),

            Mutation("kompas_set_material", "Назначить материал и плотность",
                                "НАЗНАЧАЕТ материал и плотность верхнего компонента детали: ksPart.SetMaterial(name, density) и " +
                "затем обязательный ksPart.Update («Изменение материала вступает в силу после вызова метода " +
                "ksPart::Update»), после чего имя и плотность ПЕРЕЧИТЫВАЮТСЯ. ЕДИНИЦЫ: SetMaterial документирован в " +
                "г/куб.см, и сервер переводит вход по единственному документированному переводу (7850 кг/м³ → 7.85 " +
                "г/см³). Плотность подтверждается ПЕРЕЧИТЫВАНИЕМ тем же документированным маршрутом МЦХ " +
                "(ksPart.CalcMassInertiaProperties(ST_MIX_M|ST_MIX_KG).r), который отдаёт кг/м³ — ту же единицу, " +
                "что запрошена, поэтому сравнение одноимённое: поля read_density_kg_per_m3_after и density_matches " +
                "с допуском density_tolerance_kg_per_m3. Имя материала подтверждается отдельно (name_matches); " +
                "несовпавшая или непрочитанная плотность подтверждения НЕ даёт. ГРАНИЦЫ (документированы справкой): " +
                "компонент должен быть деталью и не должен быть деталью из библиотеки моделей или стандартным " +
                "элементом; в детали метод действует на ВЕРХНИЙ компонент и на подсборку не распространяется. Ответ " +
                "строится ПЕРЕЧИТЫВАНИЕМ, а не эхом запроса: запрошенные значения лежат в отдельных полях, чтобы " +
                "расхождение было видно, а не сглажено.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("material_name", Sch.Str(
                        "Обозначение материала как оно записывается в деталь.",
                        minLength: 1)),
                    ("density_kg_per_m3", Sch.Num(
                        "Плотность материала, кг/м³. Только конечное положительное значение. Перед вызовом "
                        + "сервер переводит её в документированную для SetMaterial единицу г/см³.",
                        exclusiveMin: true,
                        exclusiveMinValue: 0d))),
                WorkerCommands.SetMaterial,
                requiresDocument: true,
                requiresRevision: true),

            // ── block G3 "variable creation and parameter binding" (profile variables-bind-minimal-v1) ──
            Mutation("kompas_create_variable", "Создать переменную детали",
                                "СОЗДАЁТ именованную переменную верхнего компонента детали документированным маршрутом API7: " +
                "IPart7.AddVariable(Name, Value, Note) → IVariable7, затем .External и .Expression. Третий аргумент " +
                "AddVariable - ПРИМЕЧАНИЕ, а не формула; выражение задаётся отдельным свойством. Порядок: проверка " +
                "имени IsVariableNameValid ДО записи → отказ, если переменная с таким именем уже есть (перезапись " +
                "не выполняется) → AddVariable → External → Expression → ksDocument3D.RebuildDocument → " +
                "ПЕРЕЧИТЫВАНИЕ из заново полученной коллекции. Пустое expression ядром НЕ поддерживается (запись " +
                "сообщает об успехе, выражение остаётся прежним, переменная покидает коллекцию), поэтому если " +
                "выражение не задано, ставится выражение-константа, равное значению. Ответ строится ПЕРЕЧИТЫВАНИЕМ, " +
                "а не эхом запроса; случаи «создана, но не внешняя» и «создана, но нет в коллекции» - НАЗВАННЫЕ " +
                "отказы с последствиями, а не ложный успех. Выражение считает КОМПАС.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("name", Sch.Str(
                        "Имя переменной: латинские буквы, цифры и «_», первый символ - буква или «_» "
                        + "(проверяется ядром через IPart7.IsVariableNameValid ДО записи).",
                        minLength: 1)),
                    ("value", Sch.Num(
                        "Числовое значение в собственной размерности переменной. Только конечное число.")),
                    ("note", Sch.Nullable(Sch.Str(
                        "Примечание переменной - третий аргумент AddVariable. Не формула."))),
                    ("expression", Sch.Nullable(Sch.Str(
                        "Выражение, которое считает КОМПАС. Если не задано, ставится константа, равная value: "
                        + "пустое выражение ядром не поддерживается."))),
                    ("external", Sch.Nullable(Sch.Bool(
                        "Делать переменную внешней. Внешняя переменная видна в kompas_list_variables и "
                        + "может управлять параметром операции. Если поле не задано, переменная внешняя.",
                        true)))),
                WorkerCommands.CreateVariable,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_list_feature_parameters", "Параметры операции",
                                "ЧИТАЕТ переменные-параметры ОДНОЙ операции и ничего не записывает: признак (ссылка из " +
                "kompas_list_features) → ksEntity.GetFeature() → ksFeature.VariableCollection → перечисление " +
                "GetCount/GetByIndex и чтение ksVariable.name, displayName, parameterNote, value, Expression, " +
                "external. На строку отдаются имя, отображаемое имя, ИМЯ ПАРАМЕТРА (parameterNote), значение, " +
                "выражение, признак внешней переменной и порядковый номер. АДРЕС ПАРАМЕТРА - ЕГО ИМЯ (поле name), а " +
                "НЕ значение и не позиция: два параметра с равным значением по значению неразличимы. Непрочитанное " +
                "поле остаётся null с причиной, а не нулём или пустой строкой. Признак без переменных - пустой " +
                "список с основанием, а не отказ; признак, у которого GetFeature не получен, - " +
                "CAPABILITY_UNAVAILABLE с причиной; устаревшая ссылка - STALE_REFERENCE. Чтение не меняет ревизию и " +
                "не требует expected_revision.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("feature_ref", Sch.Ref("#/$defs/reference"))),
                WorkerCommands.ListFeatureParameters,
                requiresDocument: true),

            Mutation("kompas_bind_parameter", "Привязать параметр операции",
                "ЗАПИСЫВАЕТ выражение параметра операции, адресуя параметр его ТОЧНЫМ именем (поле name из "
                + "kompas_list_feature_parameters), а НЕ значением или позицией: два параметра с равным "
                + "значением по значению неразличимы. Порядок: найти параметр по точному имени в коллекции "
                + "признака (ноль или несколько совпадений - INVALID_ARGUMENT с перечнем имён, запись НЕ "
                + "происходит) → записать ksVariable.Expression → ksDocument3D.RebuildDocument → заново "
                + "получить признак и коллекцию → прочитать Expression и вычисленное значение → по "
                + "возможности измерить объём модели и сверить с expected_volume_mm3 (справка v24: "
                + "variables_in_tree.html - «В ячейке Выражение введите … ссылку на другую переменную», "
                + "ksvariable_expression.html, ksdocument3d_rebuilddocument.html). "
                + "«Записано» и «применилось» - разные утверждения: ответ несёт expression_read_back, "
                + "value_after, rebuild_succeeded и volume_delta; если выражение прочиталось иначе, значение "
                + "не вычислилось или перестроение не удалось - НАЗВАННЫЙ отказ с состоянием модели "
                + "(revision_after в details), а не succeeded. Ссылка на несуществующую переменную - ошибка "
                + "выражения: ядро его не примет или не вычислит. Пустое expression отвергается до COM. "
                + "СНЯТИЕ привязки - expression задаётся числом (строкой): параметр становится константой; "
                + "отдельный режим не вводится. Выражение считает КОМПАС; собственного вычислителя сервер "
                + "не содержит и строку как код не исполняет."
                + DeclaredExpectationRule,
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("feature_ref", Sch.Ref("#/$defs/reference")),
                    ("parameter_name", Sch.Str(
                        "Точное name параметра из kompas_list_feature_parameters. Сравнивается посимвольно; "
                        + "ноль или несколько совпадений - отказ без записи.",
                        minLength: 1)),
                    ("expression", Sch.Str(
                        "Непустое выражение: имя переменной, формула или числовая константа. Константа снимает "
                        + "привязку. Выражение считает КОМПАС.",
                        minLength: 1)),
                    ("expected_volume_mm3", Sch.Nullable(Sch.Num(
                        "Ожидаемый объём модели после привязки, мм³. Только конечное число.")))),
                WorkerCommands.BindParameter,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_run_scenario", "Сценарий из шагов",
                "Ограниченный сценарий: план из зарегистрированных инструментов, выполняемый по порядку. "
                + "Каждый шаг идёт ТЕМ ЖЕ путём, что обычный вызов: та же проверка схемы аргументов, "
                + "ожидаемая ревизия, журнал операций и ответ. Шагу запрещены файловые операции, "
                + "открытие и закрытие документов, управление сеансом и вложенный сценарий. Ссылки - "
                + "только НАЗАД, на поле результата уже выполненного шага: {from_step, field} с полем вида "
                + "result.<имя> либо revision.after (ревизия после шага); ссылка вперёд, на себя или на "
                + "несуществующий шаг отвергается ДО первого "
                + "шага, без единого эффекта. Предел плана - 100 шагов, версия плана - 1. operation_id "
                + "шага выводится из operation_id сценария и step_id, поэтому повтор сценария с тем же "
                + "operation_id не создаёт второго эффекта ни у одного шага. ЭТО НЕ ТРАНЗАКЦИЯ: при "
                + "on_error=stop успешные шаги до отказавшего остаются в модели и названы в "
                + "partial_effects, последующие помечены skipped. При on_error=restore_checkpoint перед "
                + "первым изменяющим шагом снимается копия документа (checkpoint_policy=document_copy), "
                + "а при отказе документ закрывается без сохранения и копия открывается заново - "
                + "восстановление подтверждается ОТДЕЛЬНЫМ результатом (restore.attempted, "
                + "restore.succeeded, document_id_after, revision_after). На ДЕТАЛИ копируется файл "
                + "документа; на СБОРКЕ - проверенная копия графа зависимостей: компоненты копируются в "
                + "каталог копии, ссылки в копиях переназначаются (ksPart.fileName + Update), копия "
                + "открывается заново и ссылки перечитываются из неё, рядом пишется manifest.json. "
                + "Исходные файлы клиента не изменяются. ВНИМАНИЕ: после снятия копии план продолжается В "
                + "КОПИИ - правки и результат относятся к файлу копии, его путь назван в document_path "
                + "(и в checkpoint.path), а файл клиента остаётся прежним; вернуть результат в файл "
                + "клиента документированного инструмента нет. Отказ контрольной точки один: reason="
                + "copy_not_written, конкретная причина - в details.cause, поимённый перечень - в "
                + "details.files. Отказ проверки копии (cause=copy_not_verified) наступает ПОСЛЕ SaveAs: "
                + "документ остаётся на копии, каталог копии остаётся, файл клиента прежний. Чертёж "
                + "по-прежнему отказывает.",
                Sch.Props(
                    ("scenario_version", Sch.Int("Версия плана. Поддерживается 1.", 1, 1, 1)),
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("external_parts", Sch.Nullable(Sch.Enum(
                        "copy - компоненты сборки копируются и ссылки копии ведут внутрь каталога копии "
                        + "(по умолчанию); read_only - компоненты не копируются, ссылки копии ведут на "
                        + "исходные файлы, и контрольная точка их НЕ защищает. На детали не влияет.",
                        "copy", "read_only"))),
                    ("checkpoint_policy", Sch.Enum(
                        "document_copy - перед первым изменяющим шагом снять копию файла документа "
                        + "(документированный SaveAs); none - не снимать. none допустим только при "
                        + "on_error=stop.",
                        "document_copy", "none")),
                    ("on_error", Sch.Enum(
                        "stop - остановиться на отказавшем шаге; restore_checkpoint - попытаться вернуть "
                        + "документ из контрольной точки.",
                        "stop", "restore_checkpoint")),
                    ("steps", Sch.Arr(
                        Sch.Obj("Шаг сценария", new[] { "step_id", "tool", "arguments" }, Sch.Props(
                            ("step_id", Sch.Str(
                                "Идентификатор шага внутри плана: по нему на шаг ссылаются другие шаги.",
                                "^[A-Za-z0-9_-]{1,64}$")),
                            ("tool", Sch.Str(
                                "Имя зарегистрированного инструмента реестра (kompas_capabilities).",
                                minLength: 1)),
                            ("arguments", new JsonObject
                            {
                                ["type"] = "object",
                                ["description"] = "Аргументы шага по схеме его инструмента. document_id и "
                                    + "operation_id подставляет сценарий: document_id - из плана, "
                                    + "operation_id - производный от operation_id сценария и step_id. "
                                    + "Вместо значения поля можно поставить ссылку "
                                    + "{\"from_step\":\"s1\",\"field\":\"result.sketch_ref\"}; ревизия после шага - "
                                    + "{\"from_step\":\"s1\",\"field\":\"revision.after\"}.",
                            }))),
                        "Шаги плана по порядку. Не больше 100.",
                        min: 1,
                        max: 100))),
                WorkerCommands.Scenario,
                requiresDocument: true,
                requiresRevision: false),

            Mutation("kompas_probe_units", "Замер единиц",
                "Строит известную геометрию и возвращает сырые показания всех измерительных вызовов. Калибровка, а не догадка: именно так подтверждалось, что GetLength(0) — сантиметры.",
                Sch.Props(
                    ("application_id", Sch.Ref("#/$defs/application_id")),
                    ("known_length_mm", Sch.PositiveMm("Длина отрезка, который будет нарисован")),
                    ("known_radius_mm", Sch.PositiveMm("Радиус окружности, которая будет нарисована"))),
                WorkerCommands.UnitProbe,
                requiresDocument: false),

            ReadOnly("kompas_read_topology", "Топология тела",
                "Грани и рёбра из конечного тела (GetMainBody→FaceCollection→EdgeCollection), а не из EntityCollection: коллекция рёбер модели содержит эскизные и служебные контуры. " +
                "СУЖЕНИЕ ЗАПРОСА (полный список того же тела стоит десятки тысяч символов, а нужны обычно единицы строк): curve_types - вид кривой ребра (line/arc/circle/other), surface_types - вид поверхности грани (plane/cylinder/cone/sphere/torus/other), region_mm - рёбра, ОБА конца которых лежат в габаритном ящике (мм, в системе координат тела), radius_range_mm - радиус ребра или цилиндрической грани в [мин, макс] мм, limit - предел числа строк каждого вида. " +
                "ОТВЕТ ГОВОРИТ, ЧТО ОСТАЛОСЬ ЗА ФИЛЬТРОМ: matched_face_count/matched_edge_count - сколько элементов прошло фильтр ДО предела строк, truncated - список урезан пределом, а notes называют ЧИСЛОМ каждую причину выброса: вид поверхности или кривой, область, радиус не прочитан, радиус прочитан но вне диапазона, вид грани не прочитан. Поэтому «такого ребра нет» и «оно вне области» не читаются одинаково, а matched плюс числа notes равны прочитанному составу вида (граней face_count, рёбер unique_edge_count). " +
                "detail=brief публикует ТОЛЬКО адрес и вид элемента (геометрия не читается вовсе): годится, чтобы получить адреса, а числа взять kompas_measure или kompas_resolve_selection. " +
                "ОБЫЧНЫЙ СЛУЧАЙ - БЕЗ АДРЕСА ТЕЛА: body_ref и component_ref взаимоисключающие, но оба могут отсутствовать, и тогда читаются тела ДОКУМЕНТА. Ровно одно тело - оно и берётся, ответ называет body_source=only_body; ни одного - NO_BODY; больше одного - AMBIGUOUS_BODY с candidates (те же строки, что у kompas_list_bodies: ссылка, габарит, число граней и рёбер), потому что выбрать за клиента значило бы угадать. " +
                "document_id НЕОБЯЗАТЕЛЕН, когда дан body_ref или component_ref: документ - тот, на который указывает ссылка. Названный document_id, расходящийся со ссылкой, - STALE_REFERENCE, как и раньше; без ссылки document_id обязателен. " +
                "ВТОРАЯ ФОРМА АДРЕСА - component_ref: первое тело КОМПОНЕНТА сборки (ksPart.BodyCollection → ksBody.FaceCollection → ksFaceDefinition.EdgeCollection). " +
                "Она нужна потому, что единственная траектория, которую принимает kompas_pattern_path, - РЕБРО компонента, а у тела компонента нет ссылки body: " +
                "(список тел документа его не перечисляет). ГРАНИЦЫ: body_ref и component_ref вместе - INVALID_ARGUMENT; " +
                "curve_types при include=faces и surface_types при include=edges отвергаются INVALID_ARGUMENT, а не игнорируются; region_mm применим только к рёбрам (у грани не измерены ни точка, ни габарит); " +
                "вложенный в подсборку компонент отвергается CAPABILITY_UNAVAILABLE, потому что плоский PartCollection вложенных не перечисляет. " +
                "КООРДИНАТЫ: строки компонента - в ЕГО СОБСТВЕННЫХ координатах, размещение компонента к ним не применено, и это названо в notes (component_frame); " +
                "числа строк тела документа - в координатах модели.",
                Sch.Props(
                    ("document_id", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/document_id")),
                        "Документ, тела которого читаются. Можно не задавать, когда дан body_ref или "
                        + "component_ref: документ - тот, на который указывает ссылка (расходящийся "
                        + "document_id - STALE_REFERENCE). Без ссылки обязателен: без него нечего читать.")),
                    ("body_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Тело ЭТОГО документа из kompas_list_bodies. Взаимоисключающе с component_ref; не "
                        + "задано - по правилу одного тела берётся единственное тело документа "
                        + "(body_source=only_body), а 0 тел - NO_BODY, 2 и больше - AMBIGUOUS_BODY с "
                        + "candidates.")),
                    ("component_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Компонент сборки верхнего уровня из kompas_list_components: читается его ПЕРВОЕ тело. " +
                        "Взаимоисключающе с body_ref. Ссылки граней и рёбер, выданные так, пригодны как curve_refs " +
                        "у kompas_pattern_path.")),
                    ("include", Sch.Enum("Что читать.", "faces", "edges", "both")),
                    ("detail", Sch.Nullable(Sch.Enum(
                        "full - вся строка (по умолчанию); brief - только адрес и вид элемента, геометрия "
                        + "не читается. Не задано - full.", "full", "brief"))),
                    ("curve_types", Sch.Nullable(Sch.Arr(
                        Sch.Enum("Вид кривой ребра.", "line", "arc", "circle", "other"),
                        "Оставить только рёбра этих видов кривой. Только при include=edges или both; при "
                        + "include=faces - INVALID_ARGUMENT. Пустой список отвергается: «ни одного вида» "
                        + "не бывает.", 1, 4, unique: true))),
                    ("surface_types", Sch.Nullable(Sch.Arr(
                        Sch.Enum("Вид поверхности грани.",
                            "plane", "cylinder", "cone", "sphere", "torus", "other"),
                        "Оставить только грани этих видов поверхности. Только при include=faces или both; "
                        + "при include=edges - INVALID_ARGUMENT.", 1, 6, unique: true))),
                    ("region_mm", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/bbox")),
                        "Оставить только рёбра, ОБА конца которых лежат в этом ящике (мм, система координат "
                        + "тела). Ребро без читаемых концов в область не доказано и в ответ не попадает: "
                        + "число таких названо в notes. Только для рёбер: у грани не измерены ни точка, ни "
                        + "габарит, поэтому с include=both/faces поле отвергается INVALID_ARGUMENT.")),
                    ("radius_range_mm", Sch.Nullable(Sch.Arr(
                        Sch.Num("Граница радиуса, мм.", 0, 1e9),
                        "Оставить только элементы с радиусом в [мин, макс], мм: круглое или дуговое ребро, "
                        + "цилиндрическая грань. Элемент с непрочитанным радиусом не проходит фильтр — "
                        + "его радиус не доказан; notes называют РАЗДЕЛЬНО, сколько радиусов не прочитано "
                        + "и сколько прочитано, но вне диапазона.", 2, 2))),
                    ("limit", Sch.Nullable(Sch.Int(
                        "Предел числа СТРОК каждого вида (граней и рёбер отдельно). Урезание названо "
                        + "полем truncated и числами в notes; по умолчанию предела нет.", 1, 100_000)))),
                WorkerCommands.ReadTopology,
                requiresDocument: true),

            // read_topology and resolve_selection mint structural handles but change no document or
            // CAD state — reads per docs/02 §2.1, which requires operation_id of mutations only.
            // Declaring them through Mutation() with requiresOperationId:false made IsMutation true
            // while the schema never published the field, so every legitimate call died in the journal.
            ReadOnly("kompas_resolve_selection", "Однозначный выбор",
                                "Выбирает ОДИН элемент тела ПО СМЫСЛУ и выдаёт его ссылку: грань - структурным предикатом, ребро - " +
                "словарём ЧТЕНИЯ ТОПОЛОГИИ (curve_types, radius_range_mm, region_mm, те же имена и смысл, что у kompas_read_topology). " +
                "Что выбрать, задаёт element: face (по умолчанию) или edge. Успех - РОВНО ОДНА строка со ссылкой (id, kind) и её подсказкой " +
                "(semantic_hint), " +
                "мутирующие инструменты принимают эту ссылку как обычную. ТРИ ИСХОДА, и каждый говорит, что делать: ровно один подошёл - " +
                "одна строка; несколько - AMBIGUOUS_SELECTION с candidates (строки с теми же полями, что у чтения: площади, радиусы, вершины) - " +
                "выбор делает клиент, а не сервер; ни одного - NO_MATCH с present: сколько граней и рёбер прочитано, сколько по каждому виду " +
                "поверхности и кривой, какие диапазоны площади и радиуса наблюдались и сколько элементов выброшено из-за непрочитанных чисел " +
                "(те же notes, что у чтения). Ранжирования и полей pick/order НЕТ: «самая большая» - это выбор клиента, а не ссылка по смыслу. " +
                "ТЕЛО: body_ref необязателен по правилу одного тела (единственное тело документа берётся и называется body_source=only_body); " +
                "document_id нужен только тогда, когда не дана ссылка на тело. " +
                "ПРЕДИКАТ ГРАНИ: surface_type, area_range_mm2, normal_direction, normal_angle_tolerance_deg; нормаль - в системе координат детали, " +
                "которой принадлежит тело. Предикат отвечает только на вопрос о ГРАНИ: для ребра он не применяется. " +
                "ПОЛЕ ВНЕ СЛОВАРЯ ВЫБРАННОГО element ОТВЕРГАЕТСЯ INVALID_ARGUMENT с foreign_fields и allowed_fields: у ребра нет площади и нормали, " +
                "у грани нет вида кривой, области и радиуса ребра. Принятое и проигнорированное поле выглядело бы как выполненная работа, " +
                "поэтому проверка идёт до КОМПАС.",
                Sch.Props(
                    ("document_id", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/document_id")),
                        "Документ, тела которого просматриваются. Можно не задавать при body_ref: документ - "
                        + "тот, на который указывает ссылка.")),
                    ("body_ref", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/reference")),
                        "Тело из kompas_list_bodies. Не задано - по правилу одного тела берётся единственное "
                        + "тело документа (0 тел - NO_BODY, 2 и больше - AMBIGUOUS_BODY с candidates).")),
                    ("element", Sch.Nullable(Sch.Enum(
                        "Что выбирается: face - грань по predicate (по умолчанию), edge - ребро по словарю "
                        + "чтения топологии. Не задано - face.", "face", "edge"))),
                    ("predicate", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/selection_predicate")),
                        "Предикат ГРАНИ. Обязателен при element=face, при element=edge отвергается: у ребра "
                        + "нет ни поверхности, ни площади, ни нормали.")),
                    ("curve_types", Sch.Nullable(Sch.Arr(
                        Sch.Enum("Вид кривой ребра.", "line", "arc", "circle", "other"),
                        "Только для element=edge: оставить рёбра этих видов кривой, как у kompas_read_topology. "
                        + "При element=face - INVALID_ARGUMENT с перечнем допустимых полей.", 1, 4, unique: true))),
                    ("radius_range_mm", Sch.Nullable(Sch.Arr(
                        Sch.Num("Граница радиуса, мм.", 0, 1e9),
                        "Только для element=edge: радиус ребра в [мин, макс] мм, как у kompas_read_topology. "
                        + "Ребро с непрочитанным радиусом фильтр не проходит. При element=face - INVALID_ARGUMENT.",
                        2, 2))),
                    ("region_mm", Sch.Described(
                        Sch.Nullable(Sch.Ref("#/$defs/bbox")),
                        "Только для element=edge: рёбра, ОБА конца которых лежат в ящике (мм, система координат "
                        + "тела), как у kompas_read_topology. Ребро без читаемых концов в область не доказано. "
                        + "При element=face - INVALID_ARGUMENT.")),
                    ("require_unique", Sch.Bool(
                        "Требовать ровно одного совпадения (по умолчанию true). true - несколько подходящих "
                        + "элементов дают AMBIGUOUS_SELECTION с candidates. false - клиент явно разрешает "
                        + "несколько: они возвращаются списком до limit (не первый!), с теми же подсказками.", true)),
                    ("limit", Sch.Ref("#/$defs/limit"))),
                WorkerCommands.ResolveSelection),

            Mutation("kompas_create_aux_geometry", "Создать плоскость, ось или точку детали",
                                "Создаёт объект вспомогательной геометрии КАК ОБЪЕКТ МОДЕЛИ, а не числа в аргументах чужого вызова: " +
                "смещённую или наклонную плоскость, ось по двум точкам (либо по цилиндрической поверхности, либо по " +
                "ребру), точку по координатам или смещением от опорной вершины. Маршрут - документированный API7 " +
                "(IAuxiliaryGeomContainer.GetPlanes3D/GetAxes3D, IModelContainer.GetPoints3D, IPlanes3D.Add / " +
                "IAxes3D.Add / IPoints3D.Add; типы obj3dtype.html: o3d_planeOffset=14, o3d_planeAngle=15, " +
                "o3d_axis2Points=10, o3d_axisConeFace=11, o3d_axisEdge=12, o3d_point3D=70). ВИД И СПОСОБ РАЗДЕЛЕНЫ: " +
                "kind - «что это» (plane/axis/point), mode - «как построено» " +
                "(offset/angle/by_2_points/by_face/by_edge/coordinates/displace); сочетание, которого нет, " +
                "отвергается INVALID_ARGUMENT со списком поддержанных. sub_kind в ответе - НАТИВНЫЙ тип КОМПАСа " +
                "(o3d_planeOffset, o3d_axis2Points, ksPDisplace), а не способ. ПОЛЯ ЧУЖИХ СПОСОБОВ НЕ ИГНОРИРУЮТСЯ: " +
                "поле вне набора своего способа отвергается INVALID_ARGUMENT с foreign_fields и allowed_fields - " +
                "принятое и проигнорированное поле доживает до приёмки, выглядя как выполненная работа. ОПОРА " +
                "ПЛОСКОСТИ - РОВНО ОДИН СПОСОБ: base_plane (xy/xz/yz) ЛИБО base_face_ref, обе сразу - отказ. " +
                "Базовая плоскость ищется в коллекции ПО ТИПУ ОБЪЕКТА (ModelObjectType), а не по позиции. Для " +
                "plane/angle базовая прямая задаётся base_axis_ref. ОТВЕТ - ПРОЧИТАННОЕ ИЗ МОДЕЛИ, а не пересказ " +
                "запроса: и числа, и САМ СПОСОБ берутся тем же маршрутом чтения, которым их увидит клиент. " +
                "Прочитанный mode может не совпасть с запрошенным - тогда mode_read_back идёт с passed=false и " +
                "обеими величинами; mode=null означает, что нативный способ в словаре запроса не назван (причина в " +
                "diagnostics, нативный тип в sub_kind). Пустое числовое поле означает «не прочитано» и названо в " +
                "diagnostics. Создание подтверждается перестроением и поднимает ревизию. УДАЛИТЬ объект - " +
                "kompas_delete_feature по reference_id из ответа. РАЗМЕЩЕНИЕ ПРОВЕРЯЕТСЯ: для plane/angle " +
                "прочитанные угол и базовая прямая сверяются с запрошенными, расхождение - GEOMETRY_FAILED " +
                "(details.code = plane_on_other_angle или plane_on_other_base_line) со ссылкой на оставшийся " +
                "объект; непрочитанное значение - пробел, а не отказ.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("kind", Sch.Enum("Что создаётся.", "plane", "axis", "point")),
                    ("mode", Sch.Enum("Как построено. Набор полей зависит от способа.",
                        "offset", "angle", "by_2_points", "by_face", "by_edge",
                        "coordinates", "displace")),
                    ("offset_mm", Sch.Nullable(Sch.Num("Смещение вдоль нормали базовой опоры, мм. Только plane/offset."))),
                    ("angle_deg", Sch.Nullable(Sch.Num("Угол наклона относительно базовой плоскости, градусы. Только plane/angle."))),
                    ("direction", Sch.Nullable(Sch.Bool("Знак направления: для смещённой плоскости — вдоль нормали или против, для наклонной — сторона отсчёта угла. Не задан — берётся умолчание КОМПАСа, а не наше."))),
                    ("base_plane", Sch.Nullable(Sch.Enum("Базовая плоскость именем. Взаимоисключающе с base_face_ref.", "xy", "xz", "yz"))),
                    ("base_axis_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("base_face_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("point1_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
                    ("point2_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
                    ("face_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("edge_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("coordinates_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
                    ("association_vertex_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
                    ("displacement_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
                    ("name", Sch.Nullable(Sch.Str("Имя объекта. Имя — не адрес: адресом служит ссылка, выданная перечислением.", maxLength: 200)))),
                WorkerCommands.CreateAuxGeometry,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_list_aux_geometry", "Вспомогательная геометрия детали",
                "Перечисляет и читает плоскости, оси и точки детали как ОБЪЕКТЫ МОДЕЛИ с их "
                + "параметрами: у плоскости — смещение или угол, опора, знак направления, точка и "
                + "нормаль поверхности (IPlane3D.Surface → MathSurface3D.GetPoint/GetNormal); у оси — "
                + "вершины и опорный объект; у точки — координаты и опорный объект. "
                + "СТРОКА НЕСЁТ ТРИ РАЗНЫХ ПО СМЫСЛУ ПОЛЯ: kind — ЧТО это (plane/axis/point), mode — "
                + "КАК построено, в том же словаре, что принимает kompas_create_aux_geometry "
                + "(offset/angle/by_2_points/by_face/by_edge/coordinates/displace), sub_kind — "
                + "НАТИВНЫЙ тип КОМПАСа (o3d_planeOffset, o3d_axis2Points, ksPDisplace и т. п.). "
                + "mode=null означает, что нативный способ построения в словаре запроса не назван "
                + "(объект построен не этим сервером или способом, которого инструмент не предлагает): "
                + "тогда он назван в sub_kind и в notes, а не угадан по имени объекта. Значения mode "
                + "здесь ТЕ ЖЕ, что у ответа создания. "
                + "МАРШРУТ: IAuxiliaryGeomContainer.GetPlanes3D/GetAxes3D и IModelContainer.GetPoints3D "
                + "с перечислением по Count и индексированному свойству. "
                + "ИМЯ КАК АДРЕС РАЗРЕШАЕТСЯ ПЕРЕЧИСЛЕНИЕМ, И ЭТО ИЗМЕРЕНО: справка документирует "
                + "IAxes3D.GetAxis3DByName, IPoints3D.GetPoint3DByName и ISketchs.GetSketchByName, но "
                + "в поставленном Interop.KompasAPI7.dll целевой сборки нет НИ ОДНОГО члена с "
                + "подстрокой ByName (измерено прибором tools/KompasMcp.InteropScan 21.09.2026), "
                + "поэтому имя сопоставляется по документированным членам Count + индексированное "
                + "свойство + Name. ВОЗВРАЩАЕМЫЙ INDEX УСТОЙЧИВЫМ АДРЕСОМ НЕ ЯВЛЯЕТСЯ: перестроение "
                + "его сдвигает, и он так и не называется. "
                + "ИМЯ НЕ УНИКАЛЬНО — AMBIGUOUS_SELECTION, ИМЕНИ НЕТ — DOCUMENT_NOT_FOUND: "
                + "молчаливый выбор первого сделал бы адрес неоднозначным. "
                + "СТРОКА НЕСЁТ reference_id — ссылку на сам объект, ТОГО ЖЕ ВИДА (plane/axis/point), "
                + "который принимают инструменты-потребители: kompas_create_sketch полем reference у "
                + "опоры, kompas_create_aux_geometry полями base_axis_ref/base_face_ref, "
                + "kompas_update_plane полем plane_ref. Ссылки из перечня и ссылки из ответа создания "
                + "взаимозаменяемы: если у объекта уже есть живая ссылка в этом сеансе, возвращается "
                + "ОНА, а не выпускается вторая. Объект, который зарегистрировать нельзя, остаётся в "
                + "перечне с reference_id=null и причиной в notes — строка не пропадает. "
                + "ПУСТОЕ ПОЛЕ ОЗНАЧАЕТ «НЕ ПРОЧИТАНО», А НЕ НОЛЬ, и причина названа в notes. "
                + "УДАЛИТЬ объект — kompas_delete_feature по его reference_id.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("include", Sch.Enum("Что читать.", "planes", "axes", "points", "all")),
                    ("name", Sch.Nullable(Sch.Str("Имя одного объекта. Ищется перечислением коллекции.", maxLength: 200))),
                    ("limit", Sch.Nullable(Sch.Ref("#/$defs/limit")))),
                WorkerCommands.ListAuxGeometry,
                requiresDocument: true),

            Mutation("kompas_update_plane", "Изменить плоскость детали",
                "Меняет УЖЕ СОЗДАННУЮ плоскость детали как объект модели: смещение вдоль нормали, "
                + "угол наклона, знак направления, опору. Маршрут — документированные сеттеры API7: "
                + "IPlane3DByOffset.Offset, IPlane3DByAngle.Angle, IPlane3DBy*.BasePlane, затем "
                + "Update() и перестроение модели. "
                + "ПОЛЕ ОБЯЗАНО СООТВЕТСТВОВАТЬ ВИДУ ПЛОСКОСТИ, И ВИД БЕРЁТСЯ ИЗ МОДЕЛИ, А НЕ ИЗ "
                + "ЗАПРОСА: у смещённой плоскости (mode=offset) нет угла, у наклонной (mode=angle) нет "
                + "смещения; чужое поле отвергается INVALID_ARGUMENT с перечнем foreign_fields и "
                + "allowed_fields. Плоскость, способ построения которой в словаре запроса не назван, "
                + "отвергается CAPABILITY_UNAVAILABLE с нативным типом в sub_kind, а не правится по "
                + "догадке о виде. Ответ несёт kind (plane), mode и sub_kind так же, как создание и "
                + "перечисление. "
                + "ПРИЗНАК ПРИМЕНЕНИЯ ВЫВОДИТСЯ ИЗ ПОВТОРНОГО ЧТЕНИЯ тем же маршрутом, которым "
                + "значение увидит клиент: успешный код Update() применением не объявляется, и ответ "
                + "несёт прочитанное обратно значение вместе с applied_evidence. "
                + "ПРЕДЫСТОРИЯ, КОТОРУЮ ЭТОТ ИНСТРУМЕНТ ЗАКРЫВАЕТ: правка признака полем plane "
                + "ПРИНИМАЛАСЬ (код отказа отсутствовал) и геометрию НЕ меняла — измерено строкой "
                + "DEP.DPL.04.edit прежнего прогона. Здесь правка идёт отдельным маршрутом, а не "
                + "расширением чужого поля.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("plane_ref", Sch.Ref("#/$defs/reference")),
                    ("offset_mm", Sch.Nullable(Sch.Num("Новое смещение вдоль нормали, мм. Только для смещённой плоскости."))),
                    ("angle_deg", Sch.Nullable(Sch.Num("Новый угол наклона, градусы. Только для наклонной плоскости."))),
                    ("base_plane", Sch.Nullable(Sch.Enum("Новая опора именем.", "xy", "xz", "yz"))),
                    ("direction", Sch.Nullable(Sch.Bool("Знак направления: вдоль нормали или против, сторона отсчёта угла.")))),
                WorkerCommands.UpdatePlane,
                requiresDocument: true,
                requiresRevision: true),

            ReadOnly("kompas_list_sketch_entities", "Сущности эскиза",
                                "Перечисляет сущности СУЩЕСТВУЮЩЕГО эскиза и читает ОДНУ из них по УСТОЙЧИВОМУ АДРЕСУ. Маршрут: " +
                "ISketch.BeginEditEx(true) → IKompasDocument2D.ViewsAndLayersManager.Views → IView → " +
                "IDrawingContainer.GetObjects(ksAllObj) → адрес IKompasDocument1.GetObjectId → ISketch.EndEdit(). " +
                "АДРЕС - строка GetObjectId, которую FindObjectById принимает обратно, поэтому она переживает " +
                "перестроение и переоткрытие; ИНДЕКС КОЛЛЕКЦИИ УСТОЙЧИВЫМ АДРЕСОМ НЕ ОБЪЯВЛЯЕТСЯ. Вход в эскиз " +
                "ТОЛЬКО НА ЧТЕНИЕ (BeginEditEx(true)): BeginEdit() открыл бы эскиз на запись. ЧТЕНИЕ НЕ ПОДНИМАЕТ " +
                "РЕВИЗИЮ. АДРЕС, КОТОРОГО НЕТ, - DOCUMENT_NOT_FOUND; адрес, разрешившийся в несколько сущностей, - " +
                "AMBIGUOUS_SELECTION. ПУСТОЕ ПОЛЕ ОЗНАЧАЕТ «НЕ ПРОЧИТАНО», А НЕ НОЛЬ: у графического объекта API7 " +
                "имени нет вовсе, и это названо в notes. ПОЛИЛИНИЯ И СПЛАЙН ПРИХОДЯТ ОДНИМ ОБЪЕКТОМ: строка " +
                "ksDrPolyline несёт entity_kind=polyline, points_count и closed (IPolyLine2D), строка ksDrBezier - " +
                "entity_kind=spline и те же поля (IBezier); у прочих видов они null. ВЕРШИНЫ КРИВЫХ ЧИТАЮТСЯ ЗДЕСЬ " +
                "ЖЕ: points_kind называет, ЧТО это за точки, - vertices у полилинии, through_points у сплайна Безье " +
                "(точки, через которые кривая ПРОХОДИТ; касательные не подмешиваются) и control_points у NURBS " +
                "(полюса, через которые кривая НЕ проходит). У НЕЗАМКНУТОЙ кривой start_mm и end_mm - первая и " +
                "последняя точка; у замкнутой они null. ПОЛНЫЙ СПИСОК - по полю include_points (по умолчанию " +
                "false): без него points_mm=null и points_complete=false; СПИСОК НЕ ОБРЕЗАЕТСЯ МОЛЧА, причина в " +
                "notes. СВОБОДНЫЕ КОНЦЫ одним чтением: x1_mm/y1_mm и x2_mm/y2_mm у отрезка и дуги, start_mm и " +
                "end_mm у незамкнутых полилинии и сплайна; конец без совпадающего конца другой сущности в допуске и " +
                "есть разрыв контура. ГЕОМЕТРИЯ, КОТОРУЮ ДВИГАЕТ УПРАВЛЯЮЩИЙ РАЗМЕР, ПУБЛИКУЕТСЯ ЗДЕСЬ ЖЕ: " +
                "length_mm (ILineSegment.Length), radius_mm (IArc/ICircle.Radius), angle_deg - наклон отрезка к оси " +
                "X в градусах (ILineSegment.Angle), поэтому угол МЕЖДУ двумя отрезками есть разность их наклонов. " +
                "Поле, неприменимое к виду, остаётся null - это «неприменимо», а не ноль. КРАТКИЙ РЕЖИМ: detail=brief публикует ТОЛЬКО адрес, имя и вид сущности - для вопроса «какие объекты есть в эскизе» таблица координат не нужна и стоит дорого.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("address", Sch.Nullable(Sch.Str("Адрес одной сущности, выданный этим же перечислением.", maxLength: 512))),
                    ("include_points", Sch.Nullable(Sch.Bool(
                        "Вернуть полный список точек полилинии или сплайна в points_mm. По умолчанию "
                        + "false: points_mm=null, points_complete=false, а start_mm/end_mm незамкнутой "
                        + "кривой читаются и так — их достаточно, чтобы найти свободные концы. Список "
                        + "никогда не обрезается молча."))),
                    ("limit", Sch.Nullable(Sch.Ref("#/$defs/limit"))),
                    ("detail", Sch.Nullable(Sch.Enum(
                        "full - вся строка с геометрией (по умолчанию); brief - только адрес, имя и вид "
                        + "сущности, геометрия не публикуется и не читается. Краткий режим назван в notes, "
                        + "поэтому пустая координата не читается как непрочитанная.", "full", "brief")))),
                WorkerCommands.ListSketchEntities),

            Mutation("kompas_edit_sketch_entity", "Изменить сущность эскиза по адресу",
                "Правит РОВНО ОДНУ существующую сущность эскиза, названную УСТОЙЧИВЫМ АДРЕСОМ: "
                + "назначает номер слоя (action=set_layer) либо удаляет её (action=delete). "
                + "Маршрут: адрес разрешается IKompasDocument1.FindObjectById, затем ISketch.BeginEdit() "
                + "— НА ЗАПИСЬ, а не BeginEditEx(true) — IDrawingObject.LayerNumber / "
                + "IDrawingObject.Delete(), затем ISketch.EndEdit(). "
                + "ЭТО НЕ ТО ЖЕ, ЧТО РЕЖИМ delete_entities ЧУЖОЙ СХЕМЫ: delete_entities пересобирает "
                + "контур целиком, а здесь удаляется одна сущность по адресу и остальные остаются на "
                + "своих местах — это и есть различающий признак адресности. "
                + "ПРИМЕНЕНИЕ ПОДТВЕРЖДАЕТСЯ ПОВТОРНЫМ РАЗРЕШЕНИЕМ ТОГО ЖЕ АДРЕСА: у delete — тем, "
                + "что адрес больше не разрешается; у set_layer — прочитанным номером слоя. Код, "
                + "который не отказал, применением не объявляется, и ответ несёт поля resolved_after, "
                + "layer_after и счётчики сущностей до и после правки. "
                + "ПОЛЕ ЧУЖОГО ДЕЙСТВИЯ ОТВЕРГАЕТСЯ: layer_number при action=delete — "
                + "INVALID_ARGUMENT с перечнем foreign_fields.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("address", Sch.Str("Адрес сущности, выданный kompas_list_sketch_entities.", maxLength: 512)),
                    ("action", Sch.Enum("Что сделать с сущностью.", "set_layer", "delete")),
                    ("layer_number", Sch.Nullable(Sch.Int("Номер слоя. Обязателен при action=set_layer.", 0, 1_000_000)))),
                WorkerCommands.EditSketchEntity,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_create_sketch_constraint", "Наложить ограничение на объект эскиза",
                                "Ставит РОВНО ОДНО параметрическое ограничение на РОВНО ОДИН объект эскиза, названный устойчивым " +
                "адресом. Маршрут - API7: IDrawingObject1.NewConstraint() → IParametriticConstraint (свойства " +
                "задаются ДО Create()) → Create(). Объект берётся из контейнера эскиза (IView → QI " +
                "IDrawingContainer → GetObjects(ksAllObj)), а не поиском по точке: IView1.FindObject на целевой " +
                "установке не зарегистрирован (REGDB_E_CLASSNOTREG). ИМЯ ИНТЕРФЕЙСА - С ОПЕЧАТКОЙ ПРОДУКТА: в " +
                "справке и обёртке он называется ParametriticConstraint. ПРИМЕНЕНИЕ ПОДТВЕРЖДАЕТСЯ ПЕРЕЧИТЫВАНИЕМ " +
                "СПИСКА ОГРАНИЧЕНИЙ ОБЪЕКТА, а не возвратом Create(): объект-шаблон сохраняет значения по умолчанию " +
                "(Value = 0, Expression пусто) и после успешного создания, поэтому чтение из него выдало бы " +
                "созданный размер за пустой. Ответ несёт список ДО и ПОСЛЕ, состояние объекта и состояние эскиза. " +
                "ЯДРО ДВИГАЕТ ГЕОМЕТРИЮ: ksCHorizontal на отрезке 25 мм под 30° доворачивает его до 0° ВОКРУГ " +
                "СЕРЕДИНЫ отрезка, а не вокруг начала; сервер это движение не скрывает и не отменяет. ПОДТВЕРЖДЕНИЕ " +
                "ПО ГЕОМЕТРИИ: после Create()=true и действующей записи сервер перечитывает геометрию и проверяет " +
                "ОТНОШЕНИЕ, которое ограничение обязано установить - горизонталь и вертикаль дают 0° и 90°, " +
                "параллельность и перпендикулярность - угол между направлениями, коллинеарность - параллельность И " +
                "нулевое расстояние между прямыми, равенство - совпадение длин или радиусов, совпадение, " +
                "выравнивание и симметрия точек - расстояния между ними и до оси, касание - расстояние от центра до " +
                "прямой или сумма либо разность радиусов, совпадение центров - расстояние между центрами, " +
                "биссектриса - равенство углов с партнёром и с осью. Отношение не выполнено в допуске (длина 1e-6 " +
                "мм, угол 1e-6°) - GEOMETRY_FAILED с числами до и после. Отношение, не выражаемое числом " +
                "(закрепление точки, фиксация длины и угла, размерные типы), названо в unverified_aspects с " +
                "причиной. БИССЕКТРИСА (ksCBisector): объект - САМА биссектриса, партнёр и ось - две прямые; " +
                "постановка ИЗМЕРЕНА, но справкой v24 не описана. ЦЕНА ВНИМАНИЯ: ограничение после создания не " +
                "редактируется - по справке его нужно удалить и создать новое, поэтому действия «правка» нет. " +
                "ИЗМЕРЕНО: из 16 геометрических типов создаются все 16. «Точка на кривой» и «точка на середине " +
                "кривой» принимают ОБЪЕКТОМ точку, а не кривую: на отрезке ядро отвечает отказом. РАЗМЕРНЫЕ ТИПЫ " +
                "(ksCAssociation, ksCFixedDim, ksCDimWithVariable) оставлены для опытного клиента: их место - " +
                "ОБЪЕКТ-РАЗМЕР эскиза, где они создаются и управляют геометрией, а на отрезке Create()=false и " +
                "вызов получает названный отказ. Обычный способ поставить управляющий размер - " +
                "kompas_create_sketch_dimension.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("constraint_type", Sch.Enum(
                        "Тип ограничения — именем из ksConstraintTypeEnum. Перечень объявлен в одном месте "
                        + "(KompasMcp.Contracts.SketchConstraintTypes) и сверяется с объявленным в сборке "
                        + "констант; числа литералами не дублируются.",
                        SketchConstraintTypes.All.ToArray())),
                    ("object_ref", Sch.Str(
                        "Адрес объекта, выданный kompas_list_sketch_entities.", maxLength: 512)),
                    ("point_index", Sch.Nullable(Sch.Int(
                        "Индекс точки на объекте, с 0; у окружности и дуги 0 — центр. Не задан — не "
                        + "передаётся. У ОКРУЖНОСТИ других точек справка не называет, поэтому индекс "
                        + "кроме 0 отвергается INVALID_ARGUMENT до вызова ядра. На полилинии не "
                        + "поддерживается: справка не описывает, какая вершина ломаной соответствует "
                        + "какому индексу, поэтому такой запрос отвергается INVALID_ARGUMENT до вызова ядра.",
                        0, 1_000_000))),
                    ("partner_ref", Sch.Nullable(Sch.Str(
                        "Адрес второго объекта. Взаимоисключим с partner_refs.", maxLength: 512))),
                    ("partner_refs", Sch.Nullable(Sch.Arr(
                        Sch.Str("Адрес объекта-партнёра.", maxLength: 512),
                        "Несколько партнёров — форма SAFEARRAY, объявленная справкой для ассоциативной "
                        + "связи. Взаимоисключима с partner_ref.", min: 1, max: 32))),
                    ("partner_point_index", Sch.Nullable(Sch.Int(
                        "Индекс точки на объекте-партнёре.", 0, 1_000_000))),
                    ("axis_ref", Sch.Nullable(Sch.Str(
                        "Адрес объекта-оси для типов, у которых ось есть (ksCSymmetryTwoPoints, ksCBisector).",
                        maxLength: 512))),
                    ("value", Sch.Nullable(Sch.Num(
                        "Значение управляющего размера. ТОЛЬКО для ksCDimWithVariable: по справке SDK 24 "
                        + "Value применимо только к «Размеру с переменной». Ставится на ОБЪЕКТ-РАЗМЕР "
                        + "эскиза (на отрезке ядро отвечает отказом). Обычный способ поставить "
                        + "управляющий размер — kompas_create_sketch_dimension, где значение "
                        + "подтверждается перечитанной геометрией."))),
                    ("expression", Sch.Nullable(Sch.Str(
                        "Выражение управляющего размера. ТОЛЬКО для ksCDimWithVariable.", maxLength: 512))),
                    ("variable", Sch.Nullable(Sch.Str(
                        "Имя переменной управляющего размера. ТОЛЬКО для ksCDimWithVariable. По справке "
                        + "имя обязано быть уникальным, иначе ограничение не создаётся.", maxLength: 256)))),
                WorkerCommands.CreateSketchConstraint,
                requiresDocument: false,
                requiresRevision: true),

            Mutation("kompas_create_sketch_dimension", "Управляющий размер эскиза: линейный, диаметральный, радиальный, угловой",
                                "Ставит УПРАВЛЯЮЩИЙ размер на объект эскиза и делает его движущим: измеряемая величина становится " +
                "равной заданному значению. ЧЕТЫРЕ ВИДА, поле kind: linear (УМОЛЧАНИЕ - размер длины на ОДНОМ " +
                "отрезке), diametral (на ОКРУЖНОСТИ, значение - ДИАМЕТР), radial (на ДУГЕ или ОКРУЖНОСТИ, значение " +
                "- РАДИУС), angular (между ДВУМЯ отрезками, значение - УГОЛ в градусах). МАРШРУТ: у каждого вида " +
                "СВОЯ коллекция ISymbols2DContainer - LineDimensions / DiametralDimensions / RadialDimensions / " +
                "AngleDimensions; далее Add() → интерфейс размера → IDrawingObject.Update(). Линейный строится ПО " +
                "КОНЦАМ измеряемого отрезка; у трёх прочих видов объект задаётся ОПОРНЫМ " +
                "(IDiametralDimension.BaseObject, IRadialDimension.BaseObject, " +
                "IAngleDimension.BaseObject1/BaseObject2), и координаты с радиусом берутся с опоры. УГЛОВОЙ Add " +
                "ОТЛИЧАЕТСЯ: IAngleDimensions.Add(ksDrADimension) принимает тип объекта. ЧТО ДЕЛАЕТ РАЗМЕР " +
                "УПРАВЛЯЮЩИМ - У ВИДОВ РАЗНОЕ: линейный связывается АССОЦИАЦИЕЙ (ksCAssociation с массивом " +
                "отрезков), и без неё значение длину НЕ двигает; у диаметрального, радиального и углового ядро " +
                "ассоциацию ОТВЕРГАЕТ (Create = false), а значение двигает геометрию и без неё - их связывает " +
                "опорный объект. Порядок записи: ksCFixedDim → ksCDimWithVariable со значением. ПОДТВЕРЖДЕНИЕ - ПО " +
                "ФАКТУ: значение размера перечитано равным запрошенному И измеряемая геометрия перечитана равной " +
                "значению (у линейного - три факта, включая совпадение точек размера с концами отрезка). ВИД " +
                "ОБЪЕКТА ПРОВЕРЯЕТСЯ ДО СОЗДАНИЯ: несоответствие - INVALID_ARGUMENT с названным видом. ПОЛЕ ЧУЖОГО " +
                "ВИДА ОТВЕРГАЕТСЯ (second_object_ref и value_deg - только angular, value_mm - не для angular, " +
                "offset_mm - только linear). ЗНАЧЕНИЕ ОБЯЗАТЕЛЬНО И ПОЛОЖИТЕЛЬНО: размер нулевой длины измерения не " +
                "выражает. ИМЯ И ВЫРАЖЕНИЕ (variable_name, expression) - второй способ задать размер: они " +
                "записываются в ограничение ksCDimWithVariable ДО Create(), потому что после создания справка " +
                "править его не разрешает, и взаимоисключимы с value_mm/value_deg. Тогда подтверждение - " +
                "перечитанные имя и выражение плюс геометрия, равная значению самого размера; правка переменной " +
                "документа, на которую ссылается выражение, двигает геометрию (kompas_bind_parameter для этого не " +
                "нужен). Чтобы связать размер с переменной детали ПОСЛЕ создания, возьмите dimension_variable и " +
                "kompas_bind_parameter.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("object_ref", Sch.Str(
                        "Адрес измеряемого объекта, как его выдаёт kompas_list_sketch_entities: отрезок "
                        + "для linear, ОКРУЖНОСТЬ для diametral, дуга или окружность для radial и ПЕРВЫЙ "
                        + "отрезок для angular.", maxLength: 512)),
                    ("kind", Sch.Nullable(Sch.Enum(
                        "Вид размера. Не задан — linear, то есть прежнее поведение.",
                        SketchDimensionKinds.All.ToArray()))),
                    ("second_object_ref", Sch.Nullable(Sch.Str(
                        "Адрес ВТОРОГО измеряемого отрезка. ТОЛЬКО для angular, где обязателен: угол "
                        + "измеряется между двумя разными отрезками.", maxLength: 512))),
                    ("value_mm", Sch.Nullable(Sch.Num(
                        "Значение размера, мм: длина отрезка для linear, ДИАМЕТР (не радиус) для "
                        + "diametral, РАДИУС для radial. Для angular не принимается — там value_deg.",
                        0.000001d, 1_000_000d))),
                    ("value_deg", Sch.Nullable(Sch.Num(
                        "Значение угла в градусах. ТОЛЬКО для angular.", 0.000001d, 359.999999d))),
                    ("offset_mm", Sch.Nullable(Sch.Num(
                        "На сколько отвести линию размера от отрезка, мм. ТОЛЬКО для linear; не задано — "
                        + "10. Знак относится к стороне от начала координат эскиза. У прочих видов "
                        + "положение линии задаётся их собственными членами (Angle, Radius, Xc/Yc), "
                        + "которые этот инструмент не трогает.", -1_000d, 1_000d))),
                    ("variable_name", Sch.Nullable(Sch.Str(
                        "Имя переменной размера (IParametriticConstraint.Variable) — вместо значения. "
                        + "Взаимоисключимо с value_mm и value_deg: имя и выражение пишутся ДО Create(), и "
                        + "ядро не требует уникальности за клиента — имя выбирайте так, чтобы оно не "
                        + "совпало с чужим.", maxLength: 256))),
                    ("expression", Sch.Nullable(Sch.Str(
                        "Выражение переменной размера (IParametriticConstraint.Expression): число или имя "
                        + "переменной документа. Взаимоисключимо с value_mm и value_deg. Ядро вычисляет "
                        + "по нему значение размера; подтверждение перечитывает выражение и геометрию.",
                        maxLength: 256)))),
                WorkerCommands.CreateSketchDimension,
                requiresDocument: false,
                requiresRevision: true),

            ReadOnly("kompas_list_sketch_constraints", "Ограничения объектов эскиза",
                                "Перечисляет объекты эскиза и читает НАЛОЖЕННЫЕ на них параметрические ограничения: тип, индексы " +
                "точки, партнёра и сегмента, признак действительности, значение, выражение и имя переменной, а " +
                "также параметрическое состояние КАЖДОГО объекта (ksObjectConstraintsStateEnum). Без object_ref " +
                "перечисляются все объекты, с ним - один названный адресом. МАРШРУТ: ISketch.BeginEditEx(true) - " +
                "ТОЛЬКО НА ЧТЕНИЕ - → IKompasDocument2D.ViewsAndLayersManager.Views → IView → QI(IDrawingContainer) " +
                "→ GetObjects(ksAllObj) → QI(IDrawingObject1) → IDrawingObject1.Constraints → ISketch.EndEdit(). " +
                "ИЗМЕРЕННАЯ ЛОВУШКА: объект и его ограничения живы ТОЛЬКО ВНУТРИ сеанса редактирования; после " +
                "EndEdit() тот же объект отвечает Constraints → null и нулевыми координатами без исключения. СПИСОК " +
                "МОЖЕТ ПРИЙТИ НЕ МАССИВОМ: при ОДНОМ ограничении тип VARIANT - VT_DISPATCH, а не " +
                "VT_ARRAY|VT_DISPATCH; одиночная запись " +
                "разворачивается. ЧТЕНИЕ НЕ ПОДНИМАЕТ РЕВИЗИЮ и не входит в режим правки эскиза. ПУСТОЕ ПОЛЕ " +
                "ОЗНАЧАЕТ «НЕ ПРОЧИТАНО», А НЕ НОЛЬ: причина в notes. СОСТОЯНИЕ ЭСКИЗА И СОСТОЯНИЕ ОБЪЕКТА - РАЗНЫЕ " +
                "ВЕЛИЧИНЫ ИЗ РАЗНЫХ СЛОВАРЕЙ: IDrawingObject1.ConstraintsState - ksObjectConstraintsStateEnum (0 " +
                "неизвестно, 1 полностью определён, 2 переопределён, 3 информационный, 4 неверная проекция), а " +
                "агрегатное состояние эскиза читает kompas_get_sketch_status по ksConstraintsStateEnum (0 " +
                "неизвестно, 1 определён, 2 недоопределён, 3 требует внимания); число 2 у них означает РАЗНОЕ. " +
                "ПАРАМЕТРИЧЕСКИЙ РЕЖИМ ДОКУМЕНТА публикуется полем parametric_mode " +
                "(IKompasDocument2D1.ParametricMode): читается у документа ФРАГМЕНТА эскиза через типизированный " +
                "двойник, потому что поставленная обёртка объявляет IKompasDocument2D1 усечённо (члены кончаются на " +
                "ChangeObjectsOrder), а установленная kAPI7.tlb несёт член в слотах 74 и 75. Только ЧТЕНИЕ: не " +
                "прочитан - null с причиной в notes, и никогда не false. ГРАНИЦА, ИЗМЕРЕННАЯ И НАЗВАННАЯ: сеанс на " +
                "эскизе НЕ нейтрален для наблюдения и ФЛАГ состояния НЕУСТОЙЧИВ - на контуре с полным набором " +
                "ограничений без сеанса после переоткрытия читается 1, с открытым и закрытым сеансом 2; на контуре " +
                "с управляющим размером направление ОБРАТНОЕ. Чтение не меняет ревизию и объём, но меняет " +
                "состояние, которое унесёт СЛЕДУЮЩЕЕ сохранение; причина не установлена. ЧТО ПРИ ЭТОМ ЦЕЛО: " +
                "параметрическое поведение сохраняется (размер держит значение, нарушение отвергается " +
                "VERIFICATION_FAILED), а настоящая правка эскиза отдаёт состояние 1. Клиенту: не судите о модели по " +
                "одному этому флагу и не открывайте чтение ограничений между последней правкой эскиза и " +
                "сохранением, если флаг определённости важен.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("object_ref", Sch.Nullable(Sch.Str(
                        "Адрес одного объекта, выданный kompas_list_sketch_entities. Без него перечисляются "
                        + "все объекты эскиза.", maxLength: 512))),
                    ("limit", Sch.Nullable(Sch.Ref("#/$defs/limit")))),
                WorkerCommands.ListSketchConstraints),

            Mutation("kompas_delete_sketch_constraint", "Снять ограничения объекта эскиза",
                "Снимает ЛИБО ОДНО ограничение объекта по позиции в списке (all = false, "
                + "constraint_index), ЛИБО ВСЕ ограничения этого объекта (all = true). Удаляются "
                + "ограничения ОДНОГО объекта, названного устойчивым адресом: «снять все ограничения "
                + "эскиза» одним вызовом не выражается, потому что тогда неясно, у чего снимать. "
                + "МАРШРУТ: ISketch.BeginEdit() — НА ЗАПИСЬ — → перечисление объектов → "
                + "IDrawingObject1.Constraints (список читается ВНУТРИ сеанса) → "
                + "IParametriticConstraint.Delete() для одной записи либо IDrawingObject1.DeleteConstraints() "
                + "для всех → перечитывание списка → ISketch.EndEdit(). "
                + "ПРИМЕНЕНИЕ ПОДТВЕРЖДАЕТСЯ ПЕРЕЧИТЫВАНИЕМ: ответ несёт число записей ДО и ПОСЛЕ, "
                + "снятое ВНУТРИ ОДНОГО СЕАНСА, — иначе разница описывала бы сеансы, а не удаление. "
                + "ИЗМЕРЕНО: Delete() на списке из одной записи возвращает True и оставляет 0; "
                + "DeleteConstraints() на списке из двух возвращает True и оставляет 0; на ПУСТОМ списке "
                + "DeleteConstraints() отвечает False — это ответ про пустой список, а не про метод, и "
                + "зачитывать его как свойство удаления нельзя. "
                + "ПОЛЕ ЧУЖОГО ДЕЙСТВИЯ ОТВЕРГАЕТСЯ: constraint_index при all = true — INVALID_ARGUMENT "
                + "с перечнем foreign_fields.",
                Sch.Props(
                    ("sketch_ref", Sch.Ref("#/$defs/reference")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("object_ref", Sch.Str(
                        "Адрес объекта, выданный kompas_list_sketch_entities.", maxLength: 512)),
                    ("all", Sch.Nullable(Sch.Bool(
                        "Снять ВСЕ ограничения объекта (DeleteConstraints). По умолчанию false — снимается "
                        + "одна запись по constraint_index. Поле НЕ обязательное: значение по умолчанию "
                        + "объявлено, и требовать его передачу значило бы наказывать клиента за доверие "
                        + "к схеме.", @default: false))),
                    ("constraint_index", Sch.Nullable(Sch.Int(
                        "Позиция в списке ограничений объекта, который выдаёт kompas_list_sketch_constraints. "
                        + "Обязательна при all = false.", 0, 1_000_000)))),
                WorkerCommands.DeleteSketchConstraint,
                requiresDocument: false,
                requiresRevision: true),

            // ===== master geometry (order OMEGA_G8_MASTER_GEOMETRY, profile master-geometry-minimal-v1) =====
            // The route was measured before it was written: the operation reaches the tree only after
            // IModelObject.Update(), and the copy is confirmed by re-reading bodies/volume.
            // History: docs/decisions/master-geometry.md#copy-geometry-route
            ReadOnly("kompas_list_copies_geometry", "Копии геометрии",
                "Операции «Копия геометрии» документа: номер (его принимают мутации), путь источника, "
                + "признак слежения за источником и режимы. Читается маршрутом "
                + "IModelContainer.CopiesGeometry → ICopiesGeometry.CopyGeometry[Index]. Путь источника "
                + "только для чтения: он записан вызовом создания и свойством не меняется. Номер — "
                + "ПОЗИЦИЯ в коллекции, а не адрес: после создания и удаления операций он сдвигается. "
                + "Ответ — {rows, route, notes}; пустой rows означает «копий нет».",
                Sch.Props(("document_id", Sch.Ref("#/$defs/document_id"))),
                WorkerCommands.ListCopiesGeometry,
                requiresDocument: true,
                requiresOperationId: false),

            Mutation("kompas_copy_geometry", "Копия геометрии из файла",
                "Создаёт операцию «Копия геометрии» из сохранённой детали .m3d: геометрия источника "
                + "копируется в документ и остаётся связанной с ним. object_kind = body копирует первое "
                + "тело источника, plane_xoy — плоскость XoY (оба адреса измерены; другие объекты не "
                + "адресуются документированным маршрутом). Успех подтверждается ЧТЕНИЕМ: тела и объём "
                + "приёмника до и после плюс операция в коллекции, а не ответ вызова. Синхронизация НЕ "
                + "автоматическая: слежение лишь помечает связь, обновляет её kompas_synchronise_copy. "
                + "source_path проходит те же правила корней, что открытие документа.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("source_path", Sch.Str(
                        "Абсолютный путь к файлу детали-источника внутри разрешённого корня.", maxLength: 512)),
                    ("object_kind", Sch.Nullable(Sch.Enum(
                        "Что копировать: body — первое тело источника (по умолчанию), plane_xoy — плоскость XoY.",
                        "body", "plane_xoy"))),
                    ("watch_for_source_change", Sch.Nullable(Sch.Bool(
                        "Записать признак слежения за источником. По умолчанию true; синхронизацию он не "
                        + "выполняет.", true)))),
                WorkerCommands.CopyGeometry,
                requiresDocument: true,
                requiresRevision: true),

            Mutation("kompas_synchronise_copy", "Синхронизировать копию",
                "Обновляет копию по источнику (Synhronise) и перечитывает приёмник: тела и объём до и "
                + "после. Источник, который не читается, отвергается ДО вызова продукта — измерено, что "
                + "Synhronise отвечает TRUE и при удалённом файле источника. Ответ продукта не доказывает, "
                + "что приёмник принял изменение: сверяйте объём до и после.",
                Sch.Props(
                    ("document_id", Sch.Ref("#/$defs/document_id")),
                    ("expected_revision", Sch.Ref("#/$defs/expected_revision")),
                    ("copy_index", Sch.Nullable(Sch.Int(
                        "Номер операции из kompas_list_copies_geometry. По умолчанию 0.", 0, 10_000)))),
                WorkerCommands.SynchroniseCopy,
                requiresDocument: true,
                requiresRevision: true),
        };

        foreach (var tool in tools)
        {
            // Only the definitions the tool's own schema refers to are attached: the answer of
            // tools/list is context the client pays for in every session.
            // History: docs/decisions/host.md#schema-defs-pruned
            Sch.WithReferencedDefs(tool.InputSchema, defs);
        }

        return tools;
    }

    private static ToolDefinition ReadOnly(string name, string title, string description, JsonObject properties, string command, bool requiresDocument = false, bool requiresOperationId = false, bool retainsLateAnswer = false)
        => new(name, title, description, Request(title, properties),
            new ToolBehaviour(ReadOnly: true, Destructive: false, RequiresOperationId: requiresOperationId, RequiresDocument: requiresDocument, RequiresExpectedRevision: false, RetainsLateAnswer: retainsLateAnswer),
            command);

    private static ToolDefinition Mutation(
        string name,
        string title,
        string description,
        JsonObject properties,
        string command,
        bool requiresDocument,
        bool requiresRevision = false,
        bool requiresOperationId = true)
    {
        // A mutation always carries operation_id, and the schema has to say so: the Host rejects
        // unknown fields, so a required field must be declared here or the first legitimate call is
        // refused.
        if (requiresOperationId)
        {
            // The description travels WITH the $ref: see OperationIdField for why the rule is repeated
            // at the field instead of only in the definition.
            properties["operation_id"] = Sch.Described(Sch.Ref("#/$defs/operation_id"), OperationIdField);
        }

        return new ToolDefinition(
            name,
            title,
            description,
            Request(title, properties),
            new ToolBehaviour(ReadOnly: false, Destructive: true, RequiresOperationId: requiresOperationId, RequiresDocument: requiresDocument, RequiresExpectedRevision: requiresRevision),
            command);
    }

    /// <summary>The row reference a specification edit addresses, in the shape the creation publishes it.</summary>
    /// <remarks>INVARIANT: all three members are demanded — the number finds the row and the marking proves the
    /// reference is not stale, so a reference without a marking could not be checked against the document.
    /// History: docs/decisions/bom.md#spec-edit-row</remarks>
    private static JsonObject SpecificationRowRefSchema() =>
        Sch.Obj(
            "Ссылка на строку спецификации",
            new[] { "document_id", "unique_number", "marking" },
            Sch.Props(
                ("document_id", Sch.Ref("#/$defs/document_id")),
                ("unique_number", Sch.Num(
                    "Номер строки из row_ref ответа kompas_specification_add_row или из чтения "
                    + "спецификации: по нему строка и находится.",
                    exclusiveMin: true, exclusiveMinValue: 0d)),
                ("marking", Sch.Str(
                    "Обозначение строки на момент выдачи ссылки. Ссылка сверяется с документом по нему: "
                    + "другое обозначение — STALE_REFERENCE, а не правка чужой строки."))));

    /// <summary>The columns beyond the four row fields, addressed by their documented TYPE and number.</summary>
    /// <param name="usage">What the CALL does with them — creation writes them before the first
    /// <c>Update()</c>, the edit writes them through API5 — because one schema text cannot be true for both.</param>
    /// <remarks>INVARIANT: `type` is a CLOSED list of the documented keys — a free string would let a client
    /// write into a column the style may not have, and the refusal would come from the kernel instead of the
    /// schema. The four row fields are absent from the list on purpose: they are separate inputs.
    /// DOC: <c>ksspecificationcolumntypeenum.html</c>, <c>ispecificationcolumns_column.html</c>.
    /// History: docs/decisions/bom.md#spec-spw-row-write, docs/decisions/bom.md#spec-spw-columns</remarks>
    private static JsonObject SpecificationExtraColumnsSchema(string usage) =>
        Sch.Nullable(Sch.Arr(
            Sch.Obj(
                "Колонка сверх четырёх полей строки",
                new[] { "type", "value" },
                Sch.Props(
                    ("type", Sch.Enum(
                        "Ключ типа колонки из ksspecificationcolumntypeenum.html: format (Формат), zone (Зона), "
                        + "note (Примечание), mass (Масса), material (Материал), user (Пользовательская), "
                        + "code (Код), factory (Завод изготовитель), document_number (Номер документа), "
                        + "document_name (Наименование документа), document_code (Код документа), "
                        + "code_okp (Код ОКП). Поля строки position/marking/name/quantity сюда не входят: у них "
                        + "свои поля.",
                        "format", "zone", "note", "mass", "material", "user", "code", "factory",
                        "document_number", "document_name", "document_code", "code_okp")),
                    ("number", Sch.Nullable(Sch.Int(
                        "Номер колонки данного типа, начиная с 1 (ispecificationcolumns_column.html). Не задан "
                        + "— первая колонка этого типа.", 1))),
                    ("block", Sch.Nullable(Sch.Int(
                        "Номер блока исполнений, начиная с 0. Не задан — основной блок.", 0))),
                    ("value", Sch.Str(
                        "Значение текстом: элемент колонки приводит его к своему типу (ksValueTypeString — "
                        + "текст, ksValueTypeInteger — целое, ksValueTypeFloat — число; «1,25» и «1.25» "
                        + "принимаются одинаково)."))),
                usage),
            "Колонки сверх четырёх полей строки: значения сверяются перечитыванием обеими дорогами.",
            max: 32));

    /// <summary>A session-control tool: handled by the Host itself, not the Worker.</summary>
    /// <remarks>A separate factory: these tools write no operation journal and must answer when there
    /// is no CAD channel at all. The <c>destructive</c> mark on release is honest: it ends the session
    /// and closes the documents. Why release still has <c>operation_id</c>: line <c>S03b</c> of
    /// <c>mcp-smoke.py</c> shows rule §2.1 requires a tool annotated <c>destructiveHint=true</c> to
    /// declare it; release declares it and replays the outcome itself, field NOT required.
    /// History: docs/decisions/host.md#control-operation-id</remarks>
    private static ToolDefinition Control(
        string name,
        string title,
        string description,
        JsonObject properties,
        string command,
        bool destructive = false,
        bool replaysOperationId = false)
        => new(name, title, description, Request(title, properties),
            new ToolBehaviour(ReadOnly: false, Destructive: destructive, RequiresOperationId: false, RequiresDocument: false, RequiresExpectedRevision: false, HostLocal: true, ReplaysOperationId: replaysOperationId),
            command);

    /// <summary>Every request also carries the observation budget.</summary>
    private static JsonObject Request(string title, JsonObject properties)
    {
        var withTimeout = (JsonObject)properties.DeepClone();
        withTimeout["timeout_ms"] = Sch.Nullable(Sch.Ref("#/$defs/timeout_ms"));

        // Which fields are required is decided where the field is declared, not by a rule over the
        // finished object: an omitted optional field must stay optional, otherwise every tool
        // would demand values that its own description calls optional.
        var required = RequiredOf(withTimeout);
        return Sch.Obj(title, required, withTimeout);
    }

    private static IReadOnlyList<string> RequiredOf(JsonObject properties)
    {
        var required = new List<string>();
        foreach (var pair in properties)
        {
            // A field is optional when it can be null, when it is a union with null, or when the
            // declaration said so with x-optional.
            if (pair.Value is not JsonObject schema || !IsOptional(schema))
            {
                required.Add(pair.Key);
            }
        }

        return required;
    }

    private static bool IsOptional(JsonObject schema)
    {
        if (schema["x-optional"]?.GetValue<bool>() == true)
        {
            return true;
        }

        if (schema["type"] is JsonArray types && types.Any(t => t?.GetValue<string>() == "null"))
        {
            return true;
        }

        if (schema["anyOf"] is JsonArray branches && branches.Any(b => b is JsonObject o && o["type"]?.GetValue<string>() == "null"))
        {
            return true;
        }

        return false;
    }

    private static JsonObject TransformSchema() => Sch.ObjAll("transform", new[]
    {
        ("origin_mm", Sch.Ref("#/$defs/vector3")),
        ("x_axis", Sch.Arr(Sch.Num("Компонента единичной оси X."),
            "Ось X правого базиса, единичная. Ровно три компоненты [x, y, z] (безразмерные).", 3, 3)),
        ("y_axis", Sch.Arr(Sch.Num("Компонента единичной оси Y."),
            "Ось Y: единичная и ортогональная X. Z = X×Y вычисляет сервер. Ровно три компоненты [x, y, z] "
            + "(безразмерные).", 3, 3)),
    }, "Жёсткое размещение: начало и две ортонормированные оси правого базиса.");

    private static JsonObject BboxSchema() => Sch.ObjAll("bbox", new[]
    {
        ("min_mm", Sch.Ref("#/$defs/vector3")),
        ("max_mm", Sch.Ref("#/$defs/vector3")),
    },
    "Габарит, мм: min_mm и max_mm в системе координат детали.");

    /// <summary>The plane for B3 operations: a ready reference or a point with a normal.</summary>
    /// <remarks>The plane's SIDE is set by the sign <c>s = n·(p − p₀)</c> in the cut command itself,
    /// because "the left side" without a coordinate system is not an address. "base plane + offset" is
    /// declared but not supported: the API7 route with an offset was never measured, and a call with it
    /// refuses CAPABILITY_UNAVAILABLE rather than guessing the sign.
    /// History: docs/decisions/host.md#cut-plane-side</remarks>
    private static JsonObject CutPlaneSchema() => new()
    {
        ["type"] = "object",
        ["title"] = "cut_plane",
        ["description"] = "Плоскость операции: plane_ref ЛИБО point_mm вместе с normal_mm. "
            + "Одновременно — только одно. base (базовая плоскость со смещением) объявлен, но не "
            + "поддержан: маршрут не измерен, вызов отказывает CAPABILITY_UNAVAILABLE.",
        ["properties"] = Sch.Props(
            ("plane_ref", Sch.Nullable(Sch.Ref("#/$defs/reference"))),
            ("point_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
            ("normal_mm", Sch.Nullable(Sch.Ref("#/$defs/vector3"))),
            ("base", Sch.Nullable(Sch.Enum(
                "Объявлено, но НЕ поддержано: маршрут вспомогательной плоскости со смещением "
                + "не измерен, и вызов с этим полем отказывает CAPABILITY_UNAVAILABLE (до мутации, "
                + "retry_policy=never). Задайте плоскость точкой и нормалью. base вместе с другим "
                + "способом (plane_ref или точка с нормалью) - противоречивый запрос: "
                + "INVALID_ARGUMENT, а не отказ возможности.", "xy", "xz", "yz"))),
            ("offset_mm", Sch.Nullable(Sch.Num(
                "Смещение для base, мм. Имеет смысл только вместе с base: без него смещение не "
                + "выражает плоскость, и вызов отвергается INVALID_ARGUMENT, а не принимается и "
                + "молча игнорируется.", -1e18d, 1e18d)))),
    };

    /// <summary>The mirror symmetry plane: base + offset, a plane/face reference, or point + normal.</summary>
    /// <remarks>INVARIANT: the fields are exactly those of <c>PatternMirrorPlaneDto</c>; the one-form rule is
    /// stated in words and enforced by the server, because not every MCP client evaluates oneOf.
    /// MEASURED: the tool pointed at <c>cut_plane</c>, so <c>plane_ref</c>, <c>point_mm</c> and <c>normal_mm</c>
    /// never reached the command, while <c>base</c> that the adapter supports was banned by the schema.
    /// History: docs/decisions/contracts.md#pattern-mirror-plane</remarks>
    private static JsonObject PatternMirrorPlaneSchema()
    {
        var baseSchema = Sch.Nullable(Sch.Enum(
            "Стандартная плоскость xy/xz/yz. Одна из форм: base (с необязательным offset_mm), plane_ref "
            + "либо point_mm и normal_mm.", "xy", "xz", "yz"));
        // MEASURED: Nullable(Enum(...)) keeps the enum without null, and a client sending base: null
        // fails the schema of its own field. "Omitted" and "null" must stay the same request.
        // History: docs/decisions/adapter-sketch.md#sketch-plane-reference
        ((JsonArray)baseSchema["enum"]!).Add(null);
        return new JsonObject
        {
            ["type"] = "object",
            ["title"] = "pattern_mirror_plane",
            ["description"] = "Плоскость симметрии зеркального массива: РОВНО ОДНА форма — base "
                + "(xy/xz/yz, при необходимости offset_mm), plane_ref (plane: или face:) ЛИБО point_mm и "
                + "normal_mm. Несколько форм или ни одной — INVALID_ARGUMENT до обращения к ядру.",
            ["properties"] = Sch.Props(
                ("base", baseSchema),
                ("offset_mm", Sch.Nullable(Sch.Num(
                    "Смещение вдоль нормали базовой плоскости, мм. Только вместе с base: без него вызов "
                    + "отвергается INVALID_ARGUMENT.", -1e18d, 1e18d))),
                ("plane_ref", Sch.Described(
                    Sch.Nullable(Sch.Ref("#/$defs/reference")),
                    "Ссылка вида plane (вспомогательная плоскость) или face (плоская грань). Грань "
                    + "превращается во вспомогательную плоскость; неплоская грань отвергается.")),
                ("point_mm", Sch.Described(
                    Sch.Nullable(Sch.Ref("#/$defs/vector3")),
                    "Точка плоскости в координатах модели, мм. Только вместе с normal_mm.")),
                ("normal_mm", Sch.Described(
                    Sch.Nullable(Sch.Ref("#/$defs/vector3")),
                    "Ненулевая нормаль плоскости в координатах модели. Только вместе с point_mm."))),
            ["additionalProperties"] = false,
        };
    }

    /// <summary>The sketch support: a named standard plane (optionally offset) OR a ready plane
    /// reference — exactly one of the two.</summary>
    /// <remarks>INVARIANT: the rule is stated in words and enforced by the SERVER, not by
    /// <c>oneOf</c>/<c>anyOf</c>, which not every MCP client evaluates; the form is ONE for both tools.
    /// MEASURED: <c>base</c> sat in <c>required</c> and its enum lacked <c>null</c>, so the "reference
    /// only" form was refused by the client's schema before reaching the server.
    /// History: docs/decisions/adapter-sketch.md#sketch-plane-reference</remarks>
    private static JsonObject PlaneSchema(string? description = null) => new()
    {
        ["type"] = "object",
        ["title"] = "plane",
        ["description"] = description ?? "Опора эскиза: ИМЕННО ОДНО из двух — base (стандартная плоскость xy/xz/yz, "
            + "при необходимости со смещением offset_mm) ЛИБО reference (ссылка вида plane). Оба поля "
            + "сразу или ни одного — INVALID_ARGUMENT до обращения к ядру: сервер не выбирает поле за "
            + "вызывающего. Форма одна и та же у kompas_create_sketch и kompas_set_sketch_plane.",
        ["properties"] = Sch.Props(
            ("base", PlaneBaseSchema()),
            ("reference", Sch.Described(
                Sch.Nullable(Sch.Ref("#/$defs/reference")),
                "Ссылка вида plane — смещённая или вспомогательная плоскость. Грань, ребро, тело, ось и "
                + "точка опорой НЕ являются: такая ссылка отвергается INVALID_ARGUMENT по виду ссылки ДО "
                + "обращения к ядру (ответ ядра на грань продуктом не наследуется). Плоскость у грани "
                + "получают инструментом kompas_create_aux_geometry: kind=plane, mode=offset, "
                + "base_face_ref=<ссылка на грань>, offset_mm=<смещение>; его reference_id и подаётся "
                + "здесь. offset_mm вместе с reference отвергается, а не игнорируется молча.")),
            ("offset_mm", Sch.Num("Смещение вдоль нормали базовой плоскости, мм. Отсчёт идёт вдоль нормали плоскости, а не вдоль оси координат: у плоскости yz нормаль направлена в -X, поэтому положительное смещение уводит опору в отрицательную сторону X. Имеет смысл только вместе с base.", -1e6, 1e6, defaultTo: 0d))),
        ["additionalProperties"] = false,
    };

    /// <summary>The <c>base</c> field: a named standard plane, or <c>null</c>.</summary>
    /// <remarks>MEASURED: <c>Nullable(Enum(...))</c> produced <c>type: ["string","null"]</c> with
    /// <c>enum: ["xy","xz","yz"]</c> — a <c>base: null</c> sent by a client failed the enum of its own
    /// field. <c>null</c> is added to the enum rather than dropped from the type, so "omitted" and
    /// "null" stay the same request.
    /// History: docs/decisions/adapter-sketch.md#sketch-plane-reference</remarks>
    private static JsonObject PlaneBaseSchema()
    {
        var schema = Sch.Nullable(Sch.Enum(
            "Стандартная плоскость: xy, xz или yz. Не задана — опора берётся из reference.",
            "xy", "xz", "yz"));
        ((JsonArray)schema["enum"]!).Add(null);
        return schema;
    }

    /// <summary>The per-kind field list of <c>sketch_entity</c>, BUILT from the validation's own sets.</summary>
    /// <remarks>INVARIANT: the description and the refusal read ONE source
    /// (<c>SketchValidation.AllowedFields</c>), so a kind whose rule changes cannot keep advertising the
    /// old fields. History: docs/decisions/host.md#sketch-entity-fields</remarks>
    private static string SketchEntityFieldsByKind() => "Поля по видам: " + string.Join("; ",
        new[]
            {
                SketchEntityKind.Line, SketchEntityKind.Point, SketchEntityKind.Circle, SketchEntityKind.Arc,
                SketchEntityKind.Rectangle, SketchEntityKind.Polyline, SketchEntityKind.Spline,
            }
            .Select(kind => kind.ToString().ToLowerInvariant() + " — "
                + string.Join(", ", SketchValidation.AllowedFields(kind)
                    .Where(field => field != "kind")))) + ".";

    private static JsonObject SketchEntitySchema() => new()
    {
        ["type"] = "object",
        ["title"] = "sketch_entity",
        ["description"] = "Примитив эскиза в локальных миллиметрах. Набор полей задаётся kind, и он же " +
            "проверяется: поле другого вида отклоняется INVALID_ARGUMENT с foreign_fields и allowed_fields, " +
            "а не игнорируется. " + SketchEntityFieldsByKind() + " " +
            "kind=polyline рисуется ОДНИМ объектом ломаной, kind=spline - одним сплайном (кривая Безье через "
            + "заданные вершины); оба перечитываются одним объектом.",
        ["properties"] = Sch.Props(
            ("kind", Sch.Enum("Тип примитива.", "line", "point", "circle", "arc", "rectangle", "polyline", "spline")),
            ("start_mm", Sch.Nullable(Sch.Vec2("Начало отрезка / левый нижний угол прямоугольника."))),
            ("end_mm", Sch.Nullable(Sch.Vec2("Конец отрезка."))),
            ("center_mm", Sch.Nullable(Sch.Vec2(
                "Центр дуги/окружности или центр прямоугольника (стороны параллельны осям эскиза). "
                + "У rectangle start_mm (левый нижний угол) и center_mm взаимоисключающи."))),
            ("radius_mm", Sch.Nullable(Sch.PositiveMm("Радиус"))),
            ("start_deg", Sch.Nullable(Sch.Num(
                "Начальный угол дуги, градусы. Отсчёт от оси +X системы координат эскиза; положительный угол — "
                + "против часовой стрелки. Угол конца дуги равен start_deg + sweep_deg.", -720, 720))),
            ("sweep_deg", Sch.Nullable(Sch.Num(
                "Размах дуги, градусы. Знак задаёт направление: положительный — против часовой стрелки, "
                + "отрицательный — по часовой. Угол конца = start_deg + sweep_deg, длина дуги = |sweep_deg|. "
                + "Размах больше 180° ядро чтит: дуга идёт по указанной стороне, а не по меньшей.",
                -720, 720))),
            ("start_point_mm", Sch.Nullable(Sch.Arr(Sch.Num("Координата эскиза, мм."),
                "Ровно две координаты [x, y], мм. Дуга по концам: начальная точка на окружности. "
                + "Взаимоисключающе с start_deg/sweep_deg: "
                + "дуга задаётся ЛИБО углами, ЛИБО концами, и смешение отвергается до COM. Точка обязана "
                + "лежать на окружности (center_mm, radius_mm) с относительным допуском 1e-6.", 2, 2))),
            ("end_point_mm", Sch.Nullable(Sch.Arr(Sch.Num("Координата эскиза, мм."),
                "Ровно две координаты [x, y], мм. Дуга по концам: конечная точка на окружности. "
                + "Обязательна вместе с start_point_mm и "
                + "clockwise.", 2, 2))),
            ("clockwise", Sch.Nullable(Sch.Bool(
                "Дуга по концам: направление отрисовки. true — по часовой стрелке, false — против. "
                + "ОБЯЗАТЕЛЬНО при задании дуги концами и запрещено при задании углами: те же две точки "
                + "называют две разные дуги, и умолчание нарисовало бы дополняющую."))),
            ("width_mm", Sch.Nullable(Sch.PositiveMm("Ширина прямоугольника"))),
            ("height_mm", Sch.Nullable(Sch.PositiveMm("Высота прямоугольника"))),
            ("points_mm", Sch.Nullable(Sch.Arr(Sch.Arr(Sch.Num("Координата, мм."),
                "Точка. Ровно две координаты [x, y], мм.", 2, 2),
                "Вершины полилинии или сплайна, мм. Предел " + SketchLimits.MaxPolylineVertices + " вершин на один примитив "
                + "задан СХЕМОЙ MCP, а не ядром. Полилиния рисуется ОДНИМ объектом ломаной и перечитывается одним "
                + "объектом: в kompas_list_sketch_entities на неё приходит одна строка с entity_kind=polyline и "
                + "полями points_count и closed, а collection_counts показывает poly_lines = 1, а НЕ N отрезков. "
                + "Замкнутость задаётся полем closed и передаётся ядру собственным признаком ломаной. Сплайн "
                + "рисуется одним объектом - кривой Безье ЧЕРЕЗ заданные вершины - и перечитывается одной строкой "
                + "с entity_kind=spline; замкнутость несёт его собственный признак closed. Полилиния и сплайн - "
                + "разные объекты: точки полилинии соединяются отрезками, сплайн проходит через них кривой.",
                2, SketchLimits.MaxPolylineVertices))),
            ("closed", Sch.Nullable(Sch.Bool("Замкнутая полилиния: замыкающее ребро из последней вершины в первую. Замкнутый сплайн: замыкающий участок кривой. У обоих это собственный признак ядра, а не повторённая вершина.")))),
        ["required"] = new JsonArray("kind"),
        ["additionalProperties"] = false,
    };

    private static JsonObject SelectionPredicateSchema() => new()
    {
        ["type"] = "object",
        ["title"] = "selection_predicate",
        ["description"] = "Структурный предикат по граням тела. Все перечисленные поля сервер применяет; "
            + "лишнее поле отвергается схемой (additionalProperties=false), а не игнорируется.",
        ["properties"] = Sch.Props(
            ("surface_type", Sch.Nullable(Sch.Enum("Тип поверхности.", "plane", "cylinder", "cone", "sphere", "torus", "other"))),
            // INVARIANT: the normal is expressed in the coordinate system of the part whose body is
            // being searched — the tool works from a body reference and has no other frame.
            // History: docs/decisions/contracts.md#selection-predicate-coordinate-space
            ("normal_direction", Sch.Described(
                Sch.Nullable(Sch.Ref("#/$defs/vector3")),
                "Направление нормали в системе координат детали, которой принадлежит тело: инструмент "
                + "работает от ссылки на тело и другой системы координат не имеет.")),
            ("normal_angle_tolerance_deg", Sch.Nullable(Sch.Num("Допуск направления нормали, градусы.", 0, 90, defaultTo: 0.5d))),
            ("area_range_mm2", Sch.Nullable(Sch.Arr(Sch.Num("Граница площади, мм².", 0, 1e12), "Диапазон площади [мин, макс].", 2, 2)))),
        ["additionalProperties"] = false,
    };
}
