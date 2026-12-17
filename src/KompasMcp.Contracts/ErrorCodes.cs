namespace KompasMcp.Contracts;

/// <summary>Stable, English, machine-readable error identifiers (spec 2.2). Codes are part of the public contract:
/// never rename, never reuse for a different meaning. Human-readable messages are Russian and live in <see
/// cref="ErrorMessages"/>.</summary>
public static class ErrorCodes
{
    public const string InvalidArgument = "INVALID_ARGUMENT";
    public const string CapabilityUnavailable = "CAPABILITY_UNAVAILABLE";
    public const string KompasNotInstalled = "KOMPAS_NOT_INSTALLED";
    public const string ComRegistrationError = "COM_REGISTRATION_ERROR";
    public const string BitnessMismatch = "BITNESS_MISMATCH";
    public const string LicenseUnavailable = "LICENSE_UNAVAILABLE";
    public const string AmbiguousApplication = "AMBIGUOUS_APPLICATION";
    public const string ApplicationDisconnected = "APPLICATION_DISCONNECTED";
    public const string WrongDocumentKind = "WRONG_DOCUMENT_KIND";
    public const string DocumentNotFound = "DOCUMENT_NOT_FOUND";
    public const string DocumentDirty = "DOCUMENT_DIRTY";
    public const string RevisionConflict = "REVISION_CONFLICT";
    public const string StaleReference = "STALE_REFERENCE";
    public const string AmbiguousSelection = "AMBIGUOUS_SELECTION";
    public const string NoBody = "NO_BODY";

    /// <summary>The document holds MORE than one body and no body was named: the one-body rule cannot pick
    /// one, so the answer names the candidates instead of choosing the first.
    /// History: docs/decisions/adapter-core.md#semantic-selection</summary>
    public const string AmbiguousBody = "AMBIGUOUS_BODY";

    /// <summary>The selection read the model and nothing matched. Separate from an empty list and from
    /// <see cref="AmbiguousSelection"/>: "nothing is there" and "several are there" are different actions for
    /// the caller, and the refusal carries what was read (<c>present</c>).
    /// History: docs/decisions/adapter-core.md#semantic-selection</summary>
    public const string NoMatch = "NO_MATCH";
    public const string GeometryFailed = "GEOMETRY_FAILED";
    public const string NoGeometryChange = "NO_GEOMETRY_CHANGE";
    public const string IntersectionUnknown = "INTERSECTION_UNKNOWN";
    public const string ComBusy = "COM_BUSY";
    public const string WorkerUnresponsive = "WORKER_UNRESPONSIVE";

    /// <summary>The Worker process exited before opening the IPC pipe. A separate code, not
    /// <see cref="WorkerUnresponsive"/>: the channel never existed, and the reason comes from the Worker itself.
    /// History: docs/decisions/host.md#worker-start-failure</summary>
    public const string WorkerStartFailed = "WORKER_START_FAILED";
    public const string OutcomeUnknown = "OUTCOME_UNKNOWN";
    public const string QueueFull = "QUEUE_FULL";
    public const string OperationIdConflict = "OPERATION_ID_CONFLICT";
    public const string PathNotAllowed = "PATH_NOT_ALLOWED";
    public const string FileExists = "FILE_EXISTS";
    public const string SaveFailed = "SAVE_FAILED";
    public const string ExternalReferences = "EXTERNAL_REFERENCES";
    public const string ExportFailed = "EXPORT_FAILED";
    public const string ImportFailed = "IMPORT_FAILED";

    /// <summary>The core refused raster export: <c>SaveAsToRasterFormat</c> returned FALSE or threw. A separate code,
    /// not <see cref="ExportFailed"/>: for a raster the method's refusal is the only observable sign, and it must be
    /// distinguishable from "success with no result".</summary>
    public const string RasterRefused = "RASTER_REFUSED";

    /// <summary>The method reported success but there is NO result: neither a byte array nor a file. A silent "success"
    /// without an image does not exist — absence of bytes is a refusal, not a PASS.</summary>
    public const string RasterEmpty = "RASTER_EMPTY";

    /// <summary>The content does not match the declared format: the file (or byte array) magic is wrong. The core does
    /// NOT validate the format — MEASURED: a value outside the list is accepted and yields a different format, so the
    /// check lives here, not in the core.</summary>
    public const string RasterFormatMismatch = "RASTER_FORMAT_MISMATCH";

    /// <summary>The snapshot exceeded the response-context limits (pixel extent or base64 size). No silent downscaling
    /// is done: a smaller image is a separate request with a lower <c>resolution</c>.</summary>
    public const string RasterLimitExceeded = "RASTER_LIMIT_EXCEEDED";

    /// <summary>The requested projection cannot be applied or confirmed: the document has no collection, no entry of
    /// that type, or the read-back after <c>SetCurrent</c> reported a different type. A separate code, not
    /// <see cref="RasterRefused"/>: here the CORE did not refuse the raster — the VIEW could not be established, and
    /// a snapshot taken anyway would carry a label the kernel never confirmed.</summary>
    /// <remarks>Also returned when the CURRENT projection cannot be read and the caller did not set
    /// <c>keep_view=true</c>: nothing could be put back, and switching anyway would move the user's window on a
    /// promise the tool cannot keep. That refusal is taken BEFORE the view changes, and its `details` carry
    /// <c>keep_view_required_without_previous_view: true</c> with the remedy named.</remarks>
    public const string ViewUnavailable = "VIEW_UNAVAILABLE";

    public const string UnitsUnverified = "UNITS_UNVERIFIED";
    public const string NotConstantThickness = "NOT_CONSTANT_THICKNESS";
    public const string AmbiguousFlatPattern = "AMBIGUOUS_FLAT_PATTERN";

    /// <summary>The body is flat, but its normal is not along an axis of the part, and v24 documents no
    /// view normal to an arbitrary direction: <c>OrientationNormalTo</c> is described in the help but
    /// absent from the shipped type library. A separate code, not <see cref="AmbiguousFlatPattern"/>: the
    /// pattern is known, the documented route to project it is not.</summary>
    public const string FlatNormalNotAxis = "FLAT_NORMAL_NOT_AXIS";
    public const string VerificationFailed = "VERIFICATION_FAILED";
    public const string CancelNotConfirmed = "CANCEL_NOT_CONFIRMED";

    /// <summary>A feature has candidate dependents, but the server cannot name them reliably: neither API5 nor API7 has
    /// a "dependent features" member (MEASURED by reflection over both assemblies). Deletion therefore requires an
    /// explicit caller decision rather than silently taking down the tree.</summary>
    public const string DependentFeatures = "DEPENDENT_FEATURES";

    /// <summary>The operation journal is held by an ACTIVE owner: another process of the same user with the same
    /// <c>journal_path</c> already runs a session (served at least one client request). Two Hosts with one config do
    /// not run concurrently, so the second refuses NAMEDLY rather than crashing silently.</summary>
    public const string SessionOwnerActive = "SESSION_OWNER_ACTIVE";

    /// <summary>The operation journal is unavailable for writing for a reason unrelated to ownership: foreign rights, a
    /// locked file, a disk error. Work without a safety journal never starts silently.</summary>
    public const string JournalUnavailable = "JOURNAL_UNAVAILABLE";

    /// <summary>A CAD call arrived from a Host that does not own the session. The refusal comes BEFORE the journal
    /// write and BEFORE any COM call: no operation started and no document was touched.</summary> <remarks>A separate
    /// code, not <see cref="SessionOwnerActive"/>: that one means "ANOTHER process owns the session and ownership
    /// cannot be taken", this one means "ownership CAN be taken, but explicitly". Different remedies; mixing them would
    /// answer one question with two different instructions.</remarks>
    public const string SessionNotAcquired = "SESSION_NOT_ACQUIRED";

    /// <summary>Session release was refused because work is still in progress: an executing, queued or background
    /// operation exists. An empty queue alone is not enough — operations whose synchronous answer has already completed
    /// are counted too.</summary>
    public const string SessionReleaseBusy = "SESSION_RELEASE_BUSY";

    /// <summary>Release is NOT confirmed: the Worker stop is unconfirmed or the owner-state record was not written.
    /// Under no conditions is this counted as a successful release.</summary>
    public const string SessionReleaseFailed = "SESSION_RELEASE_FAILED";

    /// <summary>Ownership state could not be determined: the owner record is unreadable (or the named lock could not be
    /// acquired). "Not read" does NOT mean "the session is free".</summary>
    public const string OwnershipStateUnknown = "OWNERSHIP_STATE_UNKNOWN";

    /// <summary>Session release was refused because the DOCUMENT STATE IS UNKNOWN: the Worker was lost or restarted,
    /// and its document edits may have remained unsaved in KOMPAS.</summary> <remarks>A separate code, not <see
    /// cref="SessionReleaseFailed"/>: that one means "the inventory could not be obtained", this one means "the
    /// inventory WAS obtained and is empty because documents were lost, not because there were no edits". Here release
    /// is possible if the client explicitly acknowledges the unknown state
    /// (<c>acknowledge_unknown_document_state=true</c>); there it is not.</remarks>
    public const string DocumentStateUnknown = "DOCUMENT_STATE_UNKNOWN";

    /// <summary>The mass-centre interface returned nothing, or the requested inertia property did not read.
    /// A separate code, not <see cref="InvalidArgument"/>: the request is legitimate and the geometry is a
    /// valid target, so the kernel's refusal is the fact being reported — and a zero would be
    /// indistinguishable from a measured zero moment.</summary>
    public const string InertiaNotAvailable = "INERTIA_NOT_AVAILABLE";

    /// <summary>The requested interchange format has no documented programmatic route in the target version.
    /// A separate code, not <see cref="InvalidArgument"/>: the FORMAT is a legitimate export target of the
    /// product (PDF is exported from the UI), so "unknown argument" would misname the reason. The refusal
    /// names the format and the documented alternatives.</summary>
    public const string FormatUnavailable = "FORMAT_UNAVAILABLE";

    /// <summary>The document file is held by ANOTHER process and cannot be opened for writing. A separate code,
    /// not <see cref="DocumentNotFound"/>: the file exists and is readable — the caller's remedy is to close the
    /// other process, not to check the path. The check runs BEFORE KOMPAS is asked, because KOMPAS answers a
    /// locked file with a MODAL DIALOG ("the file is edited by user ...") and the COM call then never returns.</summary>
    public const string FileLocked = "FILE_LOCKED";

    /// <summary>The Host configuration itself is unusable: a writable root cannot be canonicalized, or it lies
    /// inside (or equals) a root the operator declared read-only. Every tool call but <c>kompas_health</c> is
    /// refused with this code BEFORE the journal and BEFORE COM. A separate code, not
    /// <see cref="PathNotAllowed"/>: that one is about ONE path of ONE call, this one is about the whole
    /// process and its remedy is the configuration file, not another path.</summary>
    public const string ConfigInvalid = "CONFIG_INVALID";

    /// <summary>The journal holds no record with this <c>operation_id</c>. A separate code, not
    /// <see cref="InvalidArgument"/>: the id is well formed and the caller's remedy is to read the id from the
    /// answer that issued it, not to fix a field.</summary>
    public const string OperationNotFound = "OPERATION_NOT_FOUND";

    /// <summary>Reconciliation proved the command left NO effect: the Host knows the command never left for
    /// the Worker. A separate code, not <see cref="OutcomeUnknown"/>: the outcome IS known now, and the same
    /// <c>operation_id</c> may be sent again. An unchanged document revision is NOT this proof.</summary>
    public const string OperationNotApplied = "OPERATION_NOT_APPLIED";

    /// <summary>The file exists and is a readable KOMPAS container, but it was written by a NEWER release
    /// than the connected application: the core refuses to open it and offers no other statement, so the
    /// version is read from the file's own marker. A separate code, not <see cref="DocumentNotFound"/>:
    /// nothing is missing and nothing is damaged — the remedy is another installation, not a path.</summary>
    public const string DocumentVersionUnsupported = "DOCUMENT_VERSION_UNSUPPORTED";

    /// <summary>The document has an operation whose outcome still needs reconciliation, so a further mutation
    /// of the SAME document is refused before the journal and before the Worker. A separate code, not
    /// <see cref="OutcomeUnknown"/>: the outcome of the refused call is known (nothing happened), and the
    /// caller's remedy is <c>kompas_operation_reconcile</c> on the named operation.</summary>
    public const string DocumentNeedsReconciliation = "DOCUMENT_NEEDS_RECONCILIATION";

    /// <summary>The document never had a file saved, so a file checkpoint has nothing to copy. A separate
    /// code, not <see cref="SaveFailed"/>: nothing failed — the point copies the FILE, and the remedy is to
    /// save the document first (the message names the tool).</summary>
    public const string CheckpointNoFile = "CHECKPOINT_NO_FILE";

    /// <summary>The document has unsaved changes and the caller did not ask to save them first: the copy
    /// would hold the file's OLD state, not the model the caller sees. A separate code, not
    /// <see cref="DocumentDirty"/>: the refusal is about the COPY, not about closing the document, and its
    /// remedy is <c>save_first=true</c>.</summary>
    public const string CheckpointNeedsSave = "CHECKPOINT_NEEDS_SAVE";

    /// <summary>No checkpoint of that id exists (or the id is not shaped like one). A separate code, not
    /// <see cref="InvalidArgument"/>: the id is checked for FORMAT first and the answer names the ids that
    /// do exist, because the caller's remedy is to read the list.</summary>
    public const string CheckpointNotFound = "CHECKPOINT_NOT_FOUND";

    /// <summary>The checkpoint folder is incomplete or its copies no longer match the manifest. A separate
    /// code, not <see cref="CheckpointNotFound"/>: the point EXISTS and is named, but restoring it would
    /// write something other than what was taken, so nothing is written.</summary>
    public const string CheckpointDamaged = "CHECKPOINT_DAMAGED";

    /// <summary>The document already holds the maximum number of points. A separate code, not
    /// <see cref="QueueFull"/>: the caller must DROP a point by name; dropping the oldest silently would
    /// cancel the point it was taken for.</summary>
    public const string CheckpointLimit = "CHECKPOINT_LIMIT";
}

/// <summary>Default Russian wording per error code. Callers may override the message when they have more specific
/// context; the code stays the same.</summary>
public static class ErrorMessages
{
    private static readonly Dictionary<string, string> Default = new(StringComparer.Ordinal)
    {
        [ErrorCodes.InvalidArgument] = "Аргумент не прошёл валидацию; обращение к КОМПАС не выполнялось.",
        [ErrorCodes.CapabilityUnavailable] = "Инструмент или тип операции не поддерживается в текущей сборке сервера.",
        // INVARIANT: the version number is not named here - one build serves both v24 and v25, and the
        // answer a client needs is the version of the installation that IS there, which this refusal
        // cannot know. History: docs/decisions/kompas-v25.md#report-version
        [ErrorCodes.KompasNotInstalled] = "КОМПАС-3D не найден по зарегистрированному пути установки.",
        [ErrorCodes.ComRegistrationError] = "COM-класс КОМПАС не зарегистрирован или зарегистрирован неоднозначно.",
        [ErrorCodes.BitnessMismatch] = "Разрядность процесса сервера не совпадает с разрядностью КОМПАС.",
        [ErrorCodes.LicenseUnavailable] = "Лицензия КОМПАС недоступна; операция не может быть выполнена.",
        [ErrorCodes.AmbiguousApplication] = "Найдено несколько экземпляров КОМПАС; нужен явный выбор.",
        [ErrorCodes.ApplicationDisconnected] = "Связь с выбранным экземпляром КОМПАС потеряна, либо доступного для attach экземпляра нет.",
        [ErrorCodes.WrongDocumentKind] = "Документ имеет другой тип, чем требует операция.",
        [ErrorCodes.DocumentNotFound] = "Документ не найден среди открытых в этом экземпляре КОМПАС.",
        [ErrorCodes.DocumentDirty] = "Документ содержит несохранённые изменения.",
        [ErrorCodes.RevisionConflict] = "Ревизия документа изменилась после формирования запроса.",
        [ErrorCodes.StaleReference] = "Ссылка на топологию относится к предыдущей ревизии документа.",
        [ErrorCodes.AmbiguousSelection] = "Предикате удовлетворяют несколько элементов; выбор не выполнен.",
        [ErrorCodes.NoBody] = "В документе нет ожидаемого твёрдого тела.",
        [ErrorCodes.AmbiguousBody] =
            "В документе несколько тел, и ни одно не названо: правило одного тела не может выбрать, а угадывать "
            + "запрещено. Передайте body_ref одного из тел из details.candidates.",
        [ErrorCodes.NoMatch] =
            "Ни один элемент не подошёл под словарь выбора. Ответ перечисляет, что прочитано (details.present): "
            + "число граней и рёбер, их виды, наблюдённые диапазоны площади и радиуса и сколько элементов "
            + "выброшено из-за непрочитанных чисел. Расширьте словарь или проверьте тело.",
        [ErrorCodes.GeometryFailed] = "КОМПАС не смог построить геометрию по заданным параметрам.",
        [ErrorCodes.NoGeometryChange] = "Ожидаемое изменение геометрии не подтверждено после операции.",
        [ErrorCodes.IntersectionUnknown] = "Результат проверки пересечения получить не удалось.",
        [ErrorCodes.ComBusy] = "COM-объект занят (RPC_E_SERVERBUSY/CO_E_SERVERCALL_RETRYLATER).",
        [ErrorCodes.WorkerUnresponsive] = "Worker не отвечает; очередь CAD-команд занята или процесс завис.",
        [ErrorCodes.WorkerStartFailed] =
            "Worker завершился до подключения к каналу; причина, код выхода и проверенные каталоги - в details.",
        [ErrorCodes.OutcomeUnknown] = "Исход операции не определён; повтор запрещён до согласования.",
        [ErrorCodes.QueueFull] = "Очередь CAD-команд переполнена; сервер применяет backpressure.",
        [ErrorCodes.OperationIdConflict] = "Тот же operation_id уже использован с другими аргументами.",
        [ErrorCodes.PathNotAllowed] = "Путь вне разрешённых корней или содержит недопустимую ссылку.",
        [ErrorCodes.FileExists] = "Файл уже существует; перезапись не запрошена.",
        [ErrorCodes.SaveFailed] = "Сохранение документа не удалось.",
        [ErrorCodes.ExternalReferences] = "Обнаружены внешние ссылки, требующие явного решения.",
        [ErrorCodes.ExportFailed] = "Экспорт не удался.",
        [ErrorCodes.ImportFailed] = "Импорт не удался.",
        [ErrorCodes.InertiaNotAvailable] =
            "Моменты инерции получить не удалось: интерфейс МЦХ не вернулся или запрошенное свойство " +
            "не читается на этой геометрии. Ноль вместо непрочитанного момента не публикуется.",
        [ErrorCodes.FormatUnavailable] =
            "Для запрошенного формата экспорта нет документированного программного маршрута в целевой " +
            "версии. Справка SDK v24 описывает конвертер только для DXF (команда 1) и DWG (команда 2), " +
            "поэтому PDF в этот выпуск не входит.",
        [ErrorCodes.FileLocked] =
            "Файл документа занят другим процессом и не открывается на запись. КОМПАС на занятый файл " +
            "отвечает модальным диалогом «документ редактируется пользователем», и вызов открытия не " +
            "возвращается, пока диалог не закроют вручную, поэтому отказ сделан ДО обращения к КОМПАС.",
        [ErrorCodes.RasterRefused] =
            "Ядро отказало в сохранении в растровый формат (SaveAsToRasterFormat вернул false или бросил исключение).",
        [ErrorCodes.RasterEmpty] =
            "Сохранение в растр заявлено успешным, но результата нет: ни массива байт, ни файла.",
        [ErrorCodes.RasterFormatMismatch] =
            "Содержимое не совпадает с запрошенным форматом: магия файла другая.",
        [ErrorCodes.RasterLimitExceeded] =
            "Снимок превысил ограничения ответа (большая сторона 1600 пикселей или 2 МиБ base64). " +
            "Уменьшите resolution — молчаливого ужатия сервер не делает.",
        [ErrorCodes.ViewUnavailable] =
            "Запрошенную проекцию применить или подтвердить не удалось: в документе нет коллекции " +
            "проекций, нет проекции этого типа, либо обратное чтение после SetCurrent назвало другой " +
            "тип, либо текущую проекцию прочитать не удалось, и вернуть её после снимка нечем. "
            + "Снимок не снимается: подписывать картинку неподтверждённым видом нельзя. В "
            + "последнем случае вид окна НЕ изменён, и повтор с keep_view=true означает согласие "
            + "оставить запрошенную проекцию.",
        [ErrorCodes.UnitsUnverified] = "Единицы результата не подтверждены; значение не выдаётся.",
        [ErrorCodes.NotConstantThickness] = "Деталь не является плоской постоянной толщины.",
        [ErrorCodes.AmbiguousFlatPattern] = "Одной проекции недостаточно для однозначного контура.",
        [ErrorCodes.FlatNormalNotAxis] =
            "Нормаль плоской детали не совпадает ни с одной осью X, Y, Z: вид по произвольной нормали "
            + "в v24 не поддерживается.",
        [ErrorCodes.VerificationFailed] = "Заявленная проверка результата не пройдена.",
        [ErrorCodes.CancelNotConfirmed] = "Отмена запрошена, но фактическое прекращение не подтверждено.",
        [ErrorCodes.DependentFeatures] =
            "После удаляемого признака в дереве есть другие: сервер называет их кандидатами " +
            "зависимых и не угадывает. Удаление возможно только с confirm_dependents=true.",
        [ErrorCodes.SessionOwnerActive] =
            "Журнал операций уже принадлежит активному сеансу другого процесса с тем же " +
            "journal_path: два Хоста с одним конфигом не выполняют операции одновременно.",
        [ErrorCodes.JournalUnavailable] =
            "Журнал операций недоступен для записи: работа без журнала безопасности не начинается.",
        [ErrorCodes.SessionNotAcquired] =
            "Этот Хост не владеет сеансом КОМПАС: CAD-вызов отклонён до журнала и до COM. " +
            "Вызовите kompas_acquire_session.",
        [ErrorCodes.SessionReleaseBusy] =
            "Освобождение отклонено: есть незавершённая, очередная или фоновая операция.",
        [ErrorCodes.SessionReleaseFailed] =
            "Освобождение не подтверждено: Worker не остановлен или состояние владельца не записано.",
        [ErrorCodes.OwnershipStateUnknown] =
            "Состояние владения сеансом определить не удалось: запись владельца не читается.",
        [ErrorCodes.DocumentStateUnknown] =
            "Состояние документов сеанса неизвестно: Worker терялся или перезапускался, правки могли " +
            "остаться несохранёнными. Освобождение требует acknowledge_unknown_document_state=true.",
        [ErrorCodes.ConfigInvalid] =
            "Конфигурация Хоста негодна: корень записи не канонизируется либо лежит внутри " +
            "только-для-чтения. Вызов отклонён до журнала операций и до COM; перечень проблем - в " +
            "details.problems и в kompas_health (поле config_errors).",
        [ErrorCodes.OperationNotFound] =
            "В журнале операций нет записи с таким operation_id: id приходит в ответе, который выдал " +
            "операцию (status, running или отказ), и переписывать его нельзя.",
        [ErrorCodes.OperationNotApplied] =
            "Согласование доказало, что команда не исполнялась: Хост знает, что она не передавалась в " +
            "Worker. Повтор с тем же operation_id допустим.",
        [ErrorCodes.DocumentNeedsReconciliation] =
            "У документа есть операция с неопределённым исходом: её эффект неизвестен, поэтому следующая " +
            "мутация того же документа отклонена до журнала и до Worker. Согласуйте её " +
            "(kompas_operation_reconcile с operation_id из details) либо закройте и откройте документ " +
            "заново: новый document_id снимает запрет. Чтение не блокируется.",
        [ErrorCodes.DocumentVersionUnsupported] =
            "Файл записан более новой версией КОМПАС, чем подключённая: ядро отказывает в открытии, и " +
            "причина названа по собственной метке файла (AppFullVersion), а не по ответу ядра. " +
            "Откройте файл тем выпуском, которым он записан, либо подключитесь к нему " +
            "(kompas_connect mode=attach): конвертировать вниз эта версия не умеет.",
        [ErrorCodes.CheckpointNoFile] =
            "У документа нет файла на диске: контрольная точка копирует ФАЙЛ, и копировать нечего. " +
            "Сохраните документ (kompas_save_document с target_path) и повторите.",
        [ErrorCodes.CheckpointNeedsSave] =
            "В документе есть несохранённые изменения, а копия снимается с ФАЙЛА: она содержала бы " +
            "прежнее состояние, а не то, что видит клиент. Сохраните документ (save_first=true) либо " +
            "откажитесь от точки.",
        [ErrorCodes.CheckpointNotFound] =
            "Контрольной точки с таким идентификатором нет. Ответ называет существующие идентификаторы " +
            "и каталог точек; идентификатор выдаётся ответом create и переписывать его нельзя.",
        [ErrorCodes.CheckpointDamaged] =
            "Контрольная точка неполна или её копии не совпадают с манифестом: восстановление не " +
            "выполнено, файлы не записаны. Снимите точку заново.",
        [ErrorCodes.CheckpointLimit] =
            "У документа уже предел контрольных точек. Удалите ненужную явно (kompas_checkpoint с " +
            "action=drop): молчаливое удаление старейшей отменило бы точку, ради которой её снимали.",
    };

    public static string For(string code) =>
        Default.TryGetValue(code, out var message) ? message : "Неизвестная ошибка.";
}
