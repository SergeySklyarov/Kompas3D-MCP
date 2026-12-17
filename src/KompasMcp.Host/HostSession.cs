using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Applications;
using KompasMcp.Domain.Files;
using KompasMcp.Domain.Journaling;
using KompasMcp.Domain.Schema;
using KompasMcp.Host.Catalog;

namespace KompasMcp.Host;

/// <summary>Ownership of one Host's CAD session: when it holds the journal, queue, Invoker and Worker —
/// and when it hands them to another Host.</summary>
/// <remarks>INVARIANT: ownership is a separate resource with explicit acquire and release, while the
/// MCP transport lives independently of it. Transport start, <c>initialize</c>, <c>tools/list</c> and
/// diagnostic <c>health</c> take NO ownership; an ordinary CAD call takes it only as a coordinated
/// admission of a REAL operation, and only when the previous owner did not release it EXPLICITLY.
/// History: docs/decisions/host.md#ownership-model</remarks>
public sealed class HostSession : IAsyncDisposable
{
    public const string StatusCommand = "session.status";
    public const string AcquireCommand = "session.acquire";
    public const string ReleaseCommand = "session.release";
    public const string OperationStatusCommand = "operation.status";
    public const string OperationCancelCommand = "operation.cancel";
    public const string OperationReconcileCommand = "operation.reconcile";

    public const string StatusTool = "kompas_session_status";
    public const string AcquireTool = "kompas_acquire_session";
    public const string ReleaseTool = "kompas_release_session";
    public const string OperationStatusTool = "kompas_operation_status";
    public const string OperationCancelTool = "kompas_operation_cancel";
    public const string OperationReconcileTool = "kompas_operation_reconcile";
    public const string CapabilitiesTool = "kompas_capabilities";
    public const string HealthTool = "kompas_health";

    /// <summary>Diagnostics that take NO ownership: <c>health</c> and <c>capabilities</c> must answer
    /// even when another chat owns the session.</summary>
    private static readonly string[] DiagnosticTools = { HealthTool, CapabilitiesTool };

    private static readonly TimeSpan InventoryTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The bound of the release-outcome map (see <c>_releaseOutcomes</c>). Release is a
    /// terminal action: replays are needed within one request, not for the process's whole life, so
    /// the map evicts the oldest id. The bound is named as a number, not "roughly".</summary>
    private const int ReleaseReplayLimit = 64;

    private readonly HostOptions _options;
    private readonly HostLog _log;
    private readonly HostOwnership _ownership;
    private readonly UpdateCheck? _update;
    private readonly ConnectUpdateNotice _connectNotice = new();
    private readonly IReadOnlyList<string> _configErrors;
    private readonly IReadOnlyList<string> _configWarnings;
    private readonly SemaphoreSlim _transition = new(1, 1);
    private readonly object _callGate = new();

    private WorkerSupervisor? _worker;
    private OperationJournal? _journal;
    private ToolInvoker? _invoker;
    private int _activeCalls;
    private bool _releasing;
    private bool _disposed;

    /// <summary>Release outcomes recorded by <c>operation_id</c> — IN PROCESS MEMORY, not in the
    /// journal: the Host tools keep no operation journal. LIMIT: a Host restart carries no replay
    /// history; the map is bounded by <see cref="ReleaseReplayLimit"/> and cleared on every new
    /// acquisition — a new generation is a new context.</summary>
    private readonly Dictionary<string, ReleaseReplay> _releaseOutcomes = new(StringComparer.Ordinal);
    private readonly Queue<string> _releaseOrder = new();

    /// <summary>The argument fingerprint and the ready envelope recorded for one <c>operation_id</c>.</summary>
    private sealed record ReleaseReplay(string Fingerprint, ResultEnvelope<JsonNode?> Outcome);

    public HostSession(HostOptions options, HostOwnership ownership, HostLog log, UpdateCheck? update = null)
    {
        _options = options;
        _ownership = ownership;
        _log = log;
        _update = update;

        // Computed ONCE: the configuration cannot change while the process lives, and a health call must
        // not re-canonicalize paths on every request.
        var problems = options.Validate();
        _configErrors = problems
            .Where(problem => problem.Kind == HostConfigProblemKind.Error)
            .Select(problem => problem.Message)
            .ToArray();
        _configWarnings = problems
            .Where(problem => problem.Kind == HostConfigProblemKind.Warning)
            .Select(problem => problem.Message)
            .Concat(log.UnavailableReason is { } logProblem ? new[] { logProblem } : Array.Empty<string>())
            .ToArray();
    }

    /// <summary>Whether the tool belongs to session control.</summary>
    public static bool IsSessionTool(string? toolName) =>
        toolName is StatusTool or AcquireTool or ReleaseTool;

    /// <summary>Whether this Host holds the session right now.</summary>
    public bool OwnsSession => _ownership.IsOwner;

    // ---- Call routing ----

    public async Task<ResultEnvelope<JsonNode?>> InvokeAsync(string toolName, JsonObject arguments, CancellationToken cancellationToken)
    {
        // INVARIANT: an ERROR of the configuration refuses EVERY tool but health, and it refuses before
        // the compact branch, before ownership, before the journal and before COM: the roots a call would
        // write into are the very thing the configuration declared unsafe. Health still answers - it is
        // where the client reads WHY. History: docs/decisions/host.md#config-problems
        if (_configErrors.Count > 0 && !string.Equals(toolName, HealthTool, StringComparison.Ordinal))
        {
            _log.Write("warn", "tool call refused: invalid configuration", new
            {
                tool = toolName,
                code = ErrorCodes.ConfigInvalid,
                problems = _configErrors,
            });

            return Refusal(
                ErrorCodes.ConfigInvalid,
                "Конфигурация Хоста негодна, поэтому вызов отклонён до журнала операций и до COM: "
                + string.Join(" ", _configErrors),
                RetryPolicy.Never,
                new JsonObject { ["problems"] = Strings(_configErrors) },
                remedy: "Исправьте writable_roots/export_roots в конфигурации и перезапустите Хост; "
                    + "перечень проблем читается в kompas_health (поля config_errors и config_warnings).");
        }

        // The catalog's three tools are not catalog entries: one branch answers them, and kompas_run
        // re-enters THIS method, so a call through it takes exactly the same path as a direct call —
        // one handler, one validation, one journal.
        // History: docs/decisions/host.md#catalog-mechanism
        if (CompactCatalog.IsCompactTool(toolName))
        {
            return await InvokeCompactAsync(toolName, arguments, cancellationToken).ConfigureAwait(false);
        }

        var tool = ToolCatalog.All.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.Ordinal));
        if (tool is null)
        {
            return UnknownTool(toolName);
        }

        switch (tool.WorkerCommand)
        {
            case StatusCommand:
                return Status();
            case AcquireCommand:
                return await AcquireAsync(cancellationToken).ConfigureAwait(false);
            case ReleaseCommand:
                return await ReleaseAsync(arguments, cancellationToken).ConfigureAwait(false);
            // Operation control answers from the journal and the Host's own phase: it takes no session,
            // starts no Worker and touches no COM, so it works while the CAD lane is busy (spec 1.8).
            case OperationStatusCommand:
                return OperationStatusAnswer(arguments);
            case OperationCancelCommand:
                return OperationCancelAnswer(arguments);
            case OperationReconcileCommand:
                return await OperationReconcileAnswerAsync(arguments, cancellationToken).ConfigureAwait(false);
            // The diagnostic package takes no session and no Worker: it is built from the journal and
            // the log alone, so it answers while the CAD lane is dead. History: docs/decisions/diagnostics.md#package
            case Diagnostics.DiagnosticPackage.Command:
                return DiagnosticPackageAnswer(arguments);
        }

        // Diagnostics do NOT take the session: health and capabilities answer even when another chat
        // owns it, else the second chat could not learn why it has no work.
        if (DiagnosticTools.Contains(tool.Name, StringComparer.Ordinal))
        {
            var answeredByWorker = _ownership.IsOwner;
            var answer = !answeredByWorker
                ? DiagnosticWithoutOwnership(toolName)
                : await DispatchAsync(toolName, arguments, cancellationToken).ConfigureAwait(false);

            if (string.Equals(tool.Name, CapabilitiesTool, StringComparison.Ordinal))
            {
                var probe = _ownership.Probe();
                var state = Classify(probe);
                var context = new CapabilitiesSessionContext(
                    answeredByWorker,
                    answeredByWorker ? "started" : "not_started",
                    state,
                    probe.Reason,
                    RemedyFor(probe, state));

                // INVARIANT: one contract on both paths; host-gathered environment facts are filled
                // where the Worker's answer had no key, and a Worker-only field stays null with a
                // named reason. History: docs/decisions/host.md#capabilities-cold
                return WithCapabilitiesCatalog(answer, _options, context);
            }

            // Health still answers when the Worker could not start: the refusal reason is the answer
            // this call exists to deliver. History: docs/decisions/host.md#worker-start-failure
            if (string.Equals(tool.Name, HealthTool, StringComparison.Ordinal)
                && answer.Error?.Code == ErrorCodes.WorkerStartFailed)
            {
                answer = HealthAfterStartFailure(answer);
            }

            return WithWorkerStartFailure(WithReconciliationHistory(WithConfigProblems(WithUpdateNotice(
                WithApplicationBlock(WithHostTimeouts(answer, _worker?.TimedOutCount ?? 0))))));
        }

        if (!_ownership.IsOwner)
        {
            var probe = _ownership.Probe();

            // Coordinated admission of a REAL operation: only when there is no ownership at all or the
            // previous owner released implicitly (transport ended). After an EXPLICIT release it is
            // forbidden, else "released" and "still working" become one state.
            if (!probe.CanAcquire)
            {
                _log.Write("warn", "cad call refused: session owned by another host", new
                {
                    tool = toolName,
                    code = probe.RefusalCode ?? ErrorCodes.SessionOwnerActive,
                    owner_pid = probe.OwnerPid,
                    owner_state = probe.State?.ToString().ToLowerInvariant(),
                    reason = probe.Reason,
                });

                return Refusal(
                    probe.RefusalCode ?? ErrorCodes.SessionOwnerActive,
                    $"Сеансом КОМПАС владеет другой Хост: {probe.Reason}. Вызов отклонён до записи "
                    + "в журнал операций и до обращения к COM.",
                    RetryPolicy.Never,
                    OwnerDetails(probe),
                    remedy: probe.State == HostOwnerState.Releasing
                        ? "Дождитесь конца освобождения: kompas_session_status, затем kompas_acquire_session."
                        : $"Освободите сеанс у владельца (pid {probe.OwnerPid}) вызовом "
                          + "kompas_release_session, затем вызовите kompas_acquire_session здесь.");
            }

            if (probe.RequiresExplicitAcquire)
            {
                _log.Write("warn", "cad call refused: explicit acquire required", new
                {
                    tool = toolName,
                    code = ErrorCodes.SessionNotAcquired,
                    reason = probe.Reason,
                });

                return Refusal(
                    ErrorCodes.SessionNotAcquired,
                    "Сеанс освобождён владельцем ЯВНО, и обычный CAD-вызов владение не берёт: "
                    + "новый сеанс — это новый контекст, прежние document_id и revision недействительны. "
                    + probe.Reason,
                    RetryPolicy.Never,
                    OwnerDetails(probe),
                    remedy: "Вызовите kompas_acquire_session, затем kompas_connect и kompas_get_context.");
            }

            var acquired = await AcquireAsync(cancellationToken).ConfigureAwait(false);
            if (acquired.Status != OperationStatus.Succeeded)
            {
                return acquired;
            }
        }

        return WithDocumentScope(await DispatchAsync(toolName, arguments, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Name the session generation in a <c>DOCUMENT_NOT_FOUND</c> refusal.</summary>
    /// <remarks>INVARIANT: <c>known_documents</c> is the registry of the CURRENT Worker generation, and the
    /// answer says so. MEASURED: the list was read as "documents of the previous generation" — after an
    /// explicit disconnect the documents of the closed instance are gone, while another generation's
    /// instance may have been adopted with its own open documents; without the generation the client cannot
    /// tell which session the list belongs to. History: docs/decisions/host.md#document-not-found-scope</remarks>
    private ResultEnvelope<JsonNode?> WithDocumentScope(ResultEnvelope<JsonNode?> envelope)
    {
        if (envelope.Error is not { } error || error.Code != ErrorCodes.DocumentNotFound)
        {
            return envelope;
        }

        var details = (JsonObject?)error.Details?.DeepClone() ?? new JsonObject();
        details["session_generation"] = _ownership.Generation;
        details["known_documents_scope"] =
            "документы, зарегистрированные в ТЕКУЩЕМ поколении сеанса (session_generation); документы, "
            + "закрытые вместе с прежним экземпляром КОМПАС, сюда не попадают";
        return envelope with { Error = error with { Details = details } };
    }

    /// <summary>Answers the compact mode's own tools. <c>kompas_run</c> validates the arguments against
    /// the target tool's published schema and then re-enters <see cref="InvokeAsync"/>, so the refusal
    /// for a bad argument names the field BEFORE any COM call and the execution is the same one the
    /// direct tool performs.</summary>
    /// <remarks>INVARIANT: <c>kompas_run</c> adds nothing to the answer. A client comparing the two
    /// paths must see one envelope, otherwise "same handler" would be a claim about code, not about
    /// what the client receives. History: docs/decisions/host.md#catalog-mechanism</remarks>
    private async Task<ResultEnvelope<JsonNode?>> InvokeCompactAsync(
        string toolName, JsonObject arguments, CancellationToken cancellationToken)
    {
        switch (toolName)
        {
            case CompactCatalog.FindTool:
                return FindOperations(arguments);
            case CompactCatalog.DescribeTool:
                return DescribeOperation(arguments);
            case CompactCatalog.RunTool:
                break;
            default:
                return UnknownTool(toolName);
        }

        var id = JsonScalars.ReadString(arguments["id"]);
        if (string.IsNullOrWhiteSpace(id))
        {
            return Refusal(
                ErrorCodes.InvalidArgument,
                "kompas_run требует id операции: его даёт kompas_find_operations.",
                RetryPolicy.Never,
                new JsonObject { ["schema_ref"] = "kompas_find_operations" },
                remedy: "Вызовите kompas_find_operations с русским словом из назначения операции.");
        }

        var operation = CompactCatalog.Operation(id);
        if (operation is null)
        {
            return Refusal(
                ErrorCodes.InvalidArgument,
                $"Операции '{id}' нет в каталоге этого сервера. Имя инструмента из tools/list здесь тоже "
                + "не годится: это разные пути вызова.",
                RetryPolicy.Never,
                new JsonObject
                {
                    ["id"] = id,
                    ["nearest_ids"] = new JsonArray(
                        CompactCatalog.NearestIds(id).Select(n => (JsonNode)JsonValue.Create(n)).ToArray()),
                },
                remedy: "Возьмите точный id из kompas_find_operations. Если имя есть в tools/list, "
                    + "вызовите его прямым инструментом; операция вызывается только через kompas_run.");
        }

        // Every registry entry is served: the direct subset by its own tool, the rest here. The
        // refusal for "exists but not converted" is gone with the prototype.
        // History: docs/decisions/host.md#catalog-mechanism
        var args = arguments["args"] as JsonObject ?? new JsonObject();
        // The fold that a direct call gets from the invoker's own validation must happen HERE too:
        // this schema check runs before the re-entry, so without it the same argument would be
        // refused through kompas_run and accepted directly.
        ToolInvoker.FoldMaterialTowardMinus(args);
        // The SAME rule the direct call applies, vocabulary of `element` included: a refusal that names the
        // allowed fields must not depend on which of the two routes the client took.
        // History: docs/decisions/adapter-core.md#semantic-selection
        var violations = ToolInvoker.ArgumentViolations(operation, args);
        if (violations.Count > 0)
        {
            return Refusal(
                ErrorCodes.InvalidArgument,
                $"Аргументы операции '{id}' не прошли её схему: {violations[0].Message}",
                RetryPolicy.Never,
                ToolInvoker.RefusalDetails(
                    violations,
                    new JsonObject
                    {
                        ["id"] = id,
                        ["schema_ref"] = "schemas/" + id + ".json",
                    }),
                remedy: "kompas_describe_operation с этим id называет полную схему входа.");
        }

        return await InvokeAsync(operation.Name, args, cancellationToken).ConfigureAwait(false);
    }

    private static ResultEnvelope<JsonNode?> FindOperations(JsonObject arguments)
    {
        var query = JsonScalars.ReadString(arguments["query"]) ?? string.Empty;
        var group = JsonScalars.ReadString(arguments["group"]);
        var limit = (int)Math.Clamp(JsonScalars.ReadLong(arguments["limit"]) ?? 20, 1, ToolCatalog.All.Count);

        var hits = CompactCatalog.Search(query, group);
        var shown = hits.Take(limit).ToArray();
        var operations = new JsonArray(shown.Select(hit => (JsonNode)new JsonObject
        {
            ["id"] = hit.Tool.Name,
            ["title"] = hit.Tool.Title,
            ["purpose"] = CompactCatalog.Purpose(hit.Tool),
            ["group"] = CompactCatalog.GroupOf(hit.Tool.Name),
            ["reachable_via"] = CompactCatalog.Reach(hit.Tool.Name),
            // The example is a shape to edit, not a promise that the call will succeed: the
            // placeholders still have to be replaced with real ids.
            ["example"] = hit.Score > 0 ? CompactCatalog.Example(hit.Tool) : null,
        }).ToArray());

        var result = new JsonObject
        {
            ["query"] = query,
            ["group"] = group,
            ["matched"] = hits.Count,
            ["shown"] = shown.Length,
            ["operations"] = operations,
        };

        return Succeeded(
            result,
            hits.Count == 0
                ? new[] { $"Ничего не найдено по запросу «{query}»: попробуйте слово из назначения операции или группу." }
                : null,
            new[] { "no_effect_on_model" });
    }

    private static ResultEnvelope<JsonNode?> DescribeOperation(JsonObject arguments)
    {
        var id = JsonScalars.ReadString(arguments["id"]);
        if (string.IsNullOrWhiteSpace(id) || CompactCatalog.Operation(id) is not { } tool)
        {
            return Refusal(
                ErrorCodes.InvalidArgument,
                $"Операции '{id}' нет в каталоге этого сервера. Имя инструмента из tools/list здесь тоже "
                + "не годится: это разные пути вызова.",
                RetryPolicy.Never,
                new JsonObject
                {
                    ["id"] = id,
                    ["nearest_ids"] = new JsonArray(
                        CompactCatalog.NearestIds(id ?? string.Empty).Select(n => (JsonNode)JsonValue.Create(n)).ToArray()),
                },
                remedy: "Возьмите точный id из kompas_find_operations. Если имя есть в tools/list, "
                    + "вызовите его прямым инструментом; операция вызывается только через kompas_run.");
        }

        var result = new JsonObject
        {
            ["id"] = tool.Name,
            ["title"] = tool.Title,
            ["group"] = CompactCatalog.GroupOf(tool.Name),
            ["reachable_via"] = CompactCatalog.Reach(tool.Name),
            ["purpose"] = CompactCatalog.Purpose(tool),
            ["description"] = tool.Description,
            // The SAME document the direct tool validates against and the file schemas/ ships, so the
            // three cannot describe different input.
            ["schema"] = tool.InputSchema.DeepClone(),
            ["schema_ref"] = "schemas/" + tool.Name + ".json",
            // The answer of the operation reached through kompas_run is the SAME envelope its direct tool
            // returns, so the client validates it against this document and not against kompas_run's own.
            ["output_schema"] = OutputSchemas.For(tool),
            ["output_schema_ref"] = "schemas/output/" + tool.Name + ".json",
            ["example"] = CompactCatalog.Example(tool),
            ["behaviour"] = new JsonObject
            {
                ["read_only"] = tool.Behaviour.ReadOnly,
                ["destructive"] = tool.Behaviour.Destructive,
                ["requires_operation_id"] = tool.Behaviour.RequiresOperationId,
                ["requires_document"] = tool.Behaviour.RequiresDocument,
                ["requires_expected_revision"] = tool.Behaviour.RequiresExpectedRevision,
            },
        };

        return Succeeded(result, null, new[] { "no_effect_on_model" });
    }

    /// <summary>Run an ordinary call: entry under the active-call counter, so a release cannot slip
    /// between the operation's admission and its execution.</summary>
    private async Task<ResultEnvelope<JsonNode?>> DispatchAsync(string toolName, JsonObject arguments, CancellationToken cancellationToken)
    {
        lock (_callGate)
        {
            if (_releasing)
            {
                return Refusal(
                    ErrorCodes.SessionReleaseBusy,
                    "Сеанс освобождается: новые CAD-вызовы не принимаются.",
                    RetryPolicy.AfterReconciliation,
                    null,
                    remedy: "Дождитесь конца освобождения (kompas_session_status) и захватите сеанс снова.");
            }

            _activeCalls++;
        }

        try
        {
            // Generation check on every call: a false return means the owner record is no longer ours,
            // and the refusal must arrive before COM.
            if (!_ownership.MarkServing())
            {
                var probe = _ownership.Probe();
                var message = _ownership.LostOwnershipMessage();
                _log.Write("error", "tool call refused: ownership lost", new
                {
                    tool = toolName,
                    code = probe.OwnerAlive && !probe.SelfOwned ? ErrorCodes.SessionOwnerActive : ErrorCodes.SessionNotAcquired,
                    message,
                });

                return Refusal(
                    probe.OwnerAlive && !probe.SelfOwned ? ErrorCodes.SessionOwnerActive : ErrorCodes.SessionNotAcquired,
                    message,
                    RetryPolicy.Never,
                    OwnerDetails(probe),
                    remedy: "Вызовите kompas_acquire_session, затем получите новый контекст: "
                            + "document_id и revision прежнего сеанса недействительны.");
            }

            LogOwnershipProblem();

            var invoker = _invoker;
            if (invoker is null)
            {
                return Refusal(
                    ErrorCodes.SessionNotAcquired,
                    "Хост владеет записью сеанса, но журнал и очередь не созданы: работа без журнала "
                    + "безопасности не начинается.",
                    RetryPolicy.Never,
                    null,
                    remedy: "Повторите kompas_acquire_session.");
            }

            // INVARIANT: a call that restarted the Worker must name it. Previous document_id values
            // are invalid after a restart: the new Worker knows no documents. The client must learn
            // this from the response, not from a later refusal.
            // History: docs/decisions/host.md#worker-restart-warning
            var restartsBefore = _worker?.RestartCount ?? 0;
            var envelope = await invoker.InvokeAsync(toolName, arguments, cancellationToken).ConfigureAwait(false);

            var restarted = _worker;
            if (restarted is not null && restarted.RestartCount > restartsBefore)
            {
                envelope = envelope with
                {
                    Warnings = envelope.Warnings.Concat(new[]
                    {
                        "Во время этого вызова Worker перезапускался: прежние document_id недействительны, "
                        + "а состояние документов прежнего сеанса НЕИЗВЕСТНО (правки могли остаться "
                        + "несохранёнными). Прочитайте структуру заново (kompas_list_documents, "
                        + "kompas_get_context). Освобождение сеанса потребует явного подтверждения "
                        + "acknowledge_unknown_document_state=true.",
                    }).ToArray(),
                };
            }

            // The session's first successful connect is where the client learns about a newer release.
            return _connectNotice.Apply(toolName, envelope, _update);
        }
        finally
        {
            lock (_callGate)
            {
                _activeCalls--;
                Monitor.PulseAll(_callGate);
            }
        }
    }

    // ---- kompas_session_status ----

    /// <summary>Session state. Does not acquire or restore ownership, does not start the Worker and
    /// does not touch COM.</summary>
    public ResultEnvelope<JsonNode?> Status()
    {
        var probe = _ownership.Probe();
        var state = Classify(probe);

        WorkerSupervisor? worker;
        lock (_callGate)
        {
            worker = _worker;
        }

        var node = new JsonObject
        {
            ["host_pid"] = Environment.ProcessId,
            ["session_state"] = state,
            ["can_acquire"] = probe.CanAcquire,
            ["requires_explicit_acquire"] = probe.RequiresExplicitAcquire,
            ["reason"] = probe.Reason,
            ["journal_path"] = _options.JournalPath,
            // The count answers "does THIS session have anything to reconcile": a client that never saw
            // the refusal still learns that an operation of this process has an unknown outcome. Records
            // of earlier processes are history and are named by kompas_health.reconciliation_history.
            // History: docs/decisions/host.md#reconciliation-history
            ["operations_needing_reconciliation"] = _journal?.CountNeedingReconciliation() ?? 0,
            ["ownership_record"] = _ownership.RecordPath,
            ["owner"] = OwnerNode(probe),
            ["this_host"] = new JsonObject
            {
                ["owns_session"] = probe.SelfOwned,
                ["generation"] = _ownership.Generation,
                ["requests_served"] = _ownership.RequestsServed,
                // A CREATED CHANNEL does not mean "the Worker started": the process starts on the
                // first real command, not at acquisition. Named by fields, so "the Worker exists"
                // does not read as "it works".
                ["worker_channel"] = worker is null ? "not_created" : "created",
                ["worker_pid"] = worker?.WorkerProcessId,
                // The STICKY FLAG is visible in the status: an unknown document state is a session
                // state of its own, not a detail dug out of one refusal text.
                ["document_state_unknown"] = worker?.DocumentStateUnknown ?? false,
                ["document_state_unknown_reason"] = worker?.DocumentStateUnknownReason,
                ["worker_restarts"] = worker?.RestartCount ?? 0,
                ["active_calls"] = Volatile.Read(ref _activeCalls),
                ["releasing"] = Volatile.Read(ref _releasing),
            },
            ["remedy"] = RemedyFor(probe, state),
        };

        if (probe.RefusalCode is { } code)
        {
            node["refusal_code"] = code;
        }

        if (probe.RecordUnreadable || probe.LockUnavailable)
        {
            // A READ ERROR is not the same as a FREE session: "no record" and "the record is
            // unreadable" are different states with different costs.
            node["state_is_unknown"] = true;
        }

        var warnings = new List<string>();
        if (_ownership.TakeWriteProblem() is { } problem)
        {
            warnings.Add("запись владельца не обновлена: " + problem);
        }

        _log.Write("info", "session status", new { state, can_acquire = probe.CanAcquire, owner_pid = probe.OwnerPid });
        return Succeeded(node, warnings, caveats: new[] { "server_state_only" });
    }

    // ---- kompas_diagnostic_package ----

    /// <summary>Builds the package and answers with the file's numbers, never with its content.</summary>
    private ResultEnvelope<JsonNode?> DiagnosticPackageAnswer(JsonObject arguments)
    {
        var outputPath = JsonScalars.ReadString(arguments["output_path"]);
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return Refusal(
                ErrorCodes.InvalidArgument,
                "kompas_diagnostic_package требует output_path: абсолютный путь файла .zip внутри "
                + "разрешённого корня экспорта.",
                RetryPolicy.Never,
                new JsonObject { ["field"] = "output_path" },
                remedy: "Укажите output_path, например <export_root>/diagnostics.zip.");
        }

        try
        {
            var package = Diagnostics.DiagnosticPackage.Build(
                _options, outputPath, JsonScalars.ReadBool(arguments["overwrite"]) ?? false,
                ApplicationBlockOf(interopDirectory: null, installRoot: null));
            _log.Write("info", "diagnostic package built", new { size_bytes = package.SizeBytes, files = package.Files.Count });
            return Succeeded(package.ToJson(), caveats: new[] { "no_effect_on_model", "server_state_only" });
        }
        catch (KompasContractException contract)
        {
            _log.Write("warn", "diagnostic package refused", new { code = contract.Code });
            return Refusal(contract.Code, contract.Message, contract.RetryPolicy, null, remedy: null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refusal(
                ErrorCodes.ExportFailed,
                $"Пакет диагностики не записан: {ex.Message}",
                RetryPolicy.Never,
                null,
                remedy: "Проверьте права на каталог назначения.");
        }
    }

    // ---- kompas_operation_status / cancel / reconcile ----

    /// <summary>Durable state of one operation. Reads the journal and the Host's phase only: no COM, no
    /// Worker wait, so it answers while the CAD lane is busy.</summary>
    /// <remarks>INVARIANT: a <c>request_id</c> answers a READ that outlived its caller's budget, from the
    /// answer the Host kept in memory; it sends no CAD command either, so it works exactly when the read
    /// is still computing. History: docs/decisions/host.md#late-answer</remarks>
    private ResultEnvelope<JsonNode?> OperationStatusAnswer(JsonObject arguments)
    {
        var invoker = _invoker;
        if (invoker is null)
        {
            return NoJournal();
        }

        var requestId = JsonScalars.ReadString(arguments["request_id"]);
        if (requestId is { Length: > 0 })
        {
            return RetainedAnswerAnswer(invoker, requestId);
        }

        var operationId = JsonScalars.ReadString(arguments["operation_id"]) ?? string.Empty;
        if (operationId.Length == 0)
        {
            return Refusal(
                ErrorCodes.InvalidArgument,
                "kompas_operation_status требует operation_id либо request_id: у мутации id операции, "
                + "у читающей операции с удержанным ответом — request_id из details отказа OUTCOME_UNKNOWN.",
                RetryPolicy.Never,
                new JsonObject { ["field"] = "operation_id" },
                remedy: "Возьмите operation_id из ответа, который выдал операцию, либо request_id из "
                    + "details отказа по таймауту.");
        }

        var payload = invoker.OperationStatusPayload(operationId);
        return payload is null
            ? OperationNotFound(operationId)
            : Succeeded(payload, caveats: new[] { "server_state_only", "no_effect_on_model" });
    }

    /// <summary>The kept answer of one read, with its state and how fresh it is.</summary>
    private ResultEnvelope<JsonNode?> RetainedAnswerAnswer(ToolInvoker invoker, string requestId)
    {
        var payload = invoker.RetainedAnswerPayload(requestId);
        if (payload is null)
        {
            return new ResultEnvelope<JsonNode?>
            {
                Status = OperationStatus.Failed,
                Verification = new VerificationDto(VerificationLevel.None, Array.Empty<NamedCheck>(), new[] { "no_effect_on_model" }),
                Error = new ErrorDto(
                    ErrorCodes.OperationNotFound,
                    $"Удержанного ответа с request_id {requestId} нет: срок удержания истёк, либо Worker или "
                    + "Хост перезапускался — удержание живёт только в памяти Хоста.",
                    RetryPolicy.Never,
                    null,
                    false,
                    new JsonObject
                    {
                        ["request_id"] = requestId,
                        ["reason"] = "retained_answer_expired_or_lost",
                        ["retention"] = new JsonObject
                        {
                            ["limit"] = RetainedAnswers.DefaultLimit,
                            ["ttl_s"] = (int)RetainedAnswers.DefaultLifetime.TotalSeconds,
                            ["survives_restart"] = false,
                        },
                    }),
                Warnings = new List<string>(),
            };
        }

        var warnings = new List<string>();
        var status = JsonScalars.ReadString(payload["status"]);
        if (status == "running")
        {
            warnings.Add("Ответ ещё считается в Worker: повторите kompas_operation_status с этим request_id.");
        }
        else if (status == "lost")
        {
            warnings.Add("Ответ не будет посчитан: " + (JsonScalars.ReadString(payload["lost_reason"]) ?? "канал к Worker оборвался"));
        }

        if (payload["stale"] is JsonValue staleValue && staleValue.TryGetValue<bool>(out var stale) && stale)
        {
            warnings.Add("Ответ помечен устаревшим (stale: документ изменился после того, как ответ посчитан) — "
                + (JsonScalars.ReadString(payload["revision_check_reason"]) ?? "ревизии разошлись"));
        }

        return Succeeded(payload, warnings: warnings.Count == 0 ? null : warnings,
            caveats: new[] { "server_state_only", "no_effect_on_model" });
    }

    private ResultEnvelope<JsonNode?> OperationCancelAnswer(JsonObject arguments)
    {
        var invoker = _invoker;
        if (invoker is null)
        {
            return NoJournal();
        }

        var operationId = JsonScalars.ReadString(arguments["operation_id"]) ?? string.Empty;
        var payload = invoker.CancelOperationPayload(operationId);
        return payload is null
            ? OperationNotFound(operationId)
            : Succeeded(payload, caveats: new[] { "no_effect_on_model" });
    }

    /// <summary>Reconcile one unknown outcome against the document. It READS the document, so it needs the
    /// Worker — unlike status and cancel, which answer from the journal alone.</summary>
    private async Task<ResultEnvelope<JsonNode?>> OperationReconcileAnswerAsync(JsonObject arguments, CancellationToken cancellationToken)
    {
        var invoker = _invoker;
        if (invoker is null)
        {
            return NoJournal();
        }

        var operationId = JsonScalars.ReadString(arguments["operation_id"]) ?? string.Empty;
        var payload = await invoker.ReconcilePayloadAsync(operationId, cancellationToken).ConfigureAwait(false);
        return payload is null
            ? OperationNotFound(operationId)
            : Succeeded(payload, caveats: new[] { "model_state_read", "command_not_resent" });
    }

    /// <summary>No journal in this process means no operation history at all: "unknown id" and "no journal"
    /// must not look alike, else a client would rewrite a valid id.</summary>
    private static ResultEnvelope<JsonNode?> NoJournal() => Refusal(
        ErrorCodes.SessionNotAcquired,
        "Журнал операций в этом процессе не открыт: Хост не владеет сеансом, поэтому истории операций нет.",
        RetryPolicy.Never,
        null,
        remedy: "Вызовите kompas_acquire_session: журнал открывается вместе с владением сеансом.");

    private static ResultEnvelope<JsonNode?> OperationNotFound(string operationId) => Refusal(
        ErrorCodes.OperationNotFound,
        $"В журнале операций нет записи с operation_id {operationId}. Это не ошибка аргумента: id "
        + "приходит в ответе, который выдал операцию, и должен быть передан без изменений.",
        RetryPolicy.Never,
        new JsonObject { ["operation_id"] = operationId },
        remedy: "Возьмите operation_id из ответа со статусом running/queued или из отказа операции.");

    // ---- kompas_acquire_session ----

    public async Task<ResultEnvelope<JsonNode?>> AcquireAsync(CancellationToken cancellationToken)
    {
        await _transition.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = _ownership.TryAcquire(explicitRequest: true);

            if (result.Outcome == OwnershipOutcome.AlreadyOwned)
            {
                // Re-acquisition by the SAME owner: no second Worker and no second generation.
                return Succeeded(new JsonObject
                {
                    ["acquired"] = true,
                    ["already_owner"] = true,
                    ["new_generation"] = false,
                    ["generation"] = result.Generation,
                    ["session_state"] = "owned_by_self",
                    ["worker_pid"] = _worker?.WorkerProcessId,
                }, warnings: new[] { "Этот Хост уже владеет сеансом: повторный Worker не создан, поколение не сменено." });
            }

            if (result.Outcome != OwnershipOutcome.Acquired)
            {
                _log.Write("warn", "session acquire refused", new
                {
                    code = result.ErrorCode,
                    outcome = result.Outcome.ToString().ToLowerInvariant(),
                    owner_pid = result.Refusal?.OwnerPid,
                    owner_state = result.Refusal?.State?.ToString().ToLowerInvariant(),
                });

                return Refusal(
                    result.ErrorCode ?? ErrorCodes.SessionNotAcquired,
                    result.ErrorMessage ?? "Захват сеанса отклонён.",
                    // "Owned by another" and "release not confirmed" change by themselves (the owner
                    // will release / cleanup will finish), so a retry makes sense. Other acquisition
                    // refusals are not cured by a retry.
                    result.ErrorCode is ErrorCodes.SessionOwnerActive or ErrorCodes.SessionReleaseFailed
                        ? RetryPolicy.AfterReconciliation
                        : RetryPolicy.Never,
                    result.Refusal is null ? null : OwnerDetails(result.Refusal),
                    remedy: result.Remedy);
            }

            // After acquisition: a NEW journal, a NEW queue, a NEW context. No old cache is used: the
            // model may have changed while another Host owned the session.
            var problem = StartResources();
            if (problem is not null)
            {
                // Ownership taken but work impossible: hand the session back, do not pretend to own it.
                var probe = _ownership.Probe();
                if (probe.SelfOwned && _ownership.BeginRelease())
                {
                    _ownership.CompleteRelease();
                }

                lock (_callGate)
                {
                    _releasing = false;
                    Monitor.PulseAll(_callGate);
                }

                _log.Write("error", "session acquired but resources unavailable", new { problem });
                return Refusal(
                    ErrorCodes.JournalUnavailable,
                    $"Сеанс захвачен, но журнал и очередь не созданы: {problem}. Владение возвращено.",
                    RetryPolicy.Never,
                    new JsonObject { ["problem"] = problem },
                    remedy: "Проверьте доступность journal_path и повторите kompas_acquire_session.");
            }

            _log.Write("info", "session acquired", new
            {
                generation = result.Generation,
                took_over_from_pid = result.TookOverFromPid,
                took_over_from_live_owner = result.TookOverFromLiveOwner,
                recovered_in_flight = _journal?.RecoveredInFlight ?? 0,
                skipped_lines = _journal?.SkippedLines ?? 0,
            });

            if (_journal is { RecoveredInFlight: > 0 } journal)
            {
                _log.Write("warn", "journal recovered unfinished operations as outcome_unknown", new { count = journal.RecoveredInFlight });
            }

            if (_journal is { SkippedLines: > 0 } skipped)
            {
                _log.Write("warn", "journal replay skipped unreadable lines", new
                {
                    skipped = skipped.SkippedLines,
                    torn_tail = skipped.TornTail,
                    path = _options.JournalPath,
                });
            }

            // A new generation is a new context: release outcomes of the previous session are
            // invalidated with the previous owner's references, else a replay of an old operation_id
            // would return an outcome from BEFORE this acquisition.
            // History: docs/decisions/host.md#new-generation
            _releaseOutcomes.Clear();
            _releaseOrder.Clear();

            return Succeeded(new JsonObject
            {
                ["acquired"] = true,
                ["already_owner"] = false,
                ["new_generation"] = true,
                ["generation"] = result.Generation,
                ["session_state"] = "owned_by_self",
                ["took_over_from_pid"] = result.TookOverFromPid,
                ["took_over_from_live_owner"] = result.TookOverFromLiveOwner,
                ["journal_path"] = _options.JournalPath,
                // The new context is named explicitly, not implied: old references are deliberately
                // not revived, and silence would read as "you may continue".
                ["next"] = new JsonArray("kompas_connect", "kompas_get_context"),
            }, warnings: new[]
            {
                "Это новый сеанс: document_id, revision и ссылки прежнего владельца недействительны.",
            });
        }
        finally
        {
            _transition.Release();
        }
    }

    // ---- kompas_release_session ----

    /// <summary>Session release with replay of the recorded outcome by <c>operation_id</c>.</summary>
    /// <remarks>Why <c>operation_id</c> is here: line <c>S03b</c> of the <c>mcp-smoke.py</c> harness
    /// requires a tool with <c>destructiveHint=true</c> to declare it (published rule §2.1). Only a
    /// TERMINAL SUCCESS is recorded; refusals (<c>DOCUMENT_DIRTY</c>, <c>SESSION_RELEASE_BUSY</c>) and
    /// unfinished branches are NOT — their cure is to repeat the call.
    /// LIMIT: the record is not a journal.
    /// History: docs/decisions/host.md#release-replay</remarks>

    /// <summary>Remember a replay outcome and keep the map within <see cref="ReleaseReplayLimit"/>.
    /// Called under <c>_transition</c>, so it needs no separate lock.</summary>
    private void Remember(string operationId, string fingerprint, ResultEnvelope<JsonNode?> outcome)
    {
        if (!_releaseOutcomes.ContainsKey(operationId))
        {
            _releaseOrder.Enqueue(operationId);
        }

        _releaseOutcomes[operationId] = new ReleaseReplay(fingerprint, outcome);

        while (_releaseOutcomes.Count > ReleaseReplayLimit && _releaseOrder.Count > 0)
        {
            _releaseOutcomes.Remove(_releaseOrder.Dequeue());
        }
    }

    /// <summary>A recorded replay outcome with a warning that no Worker or COM call was made.</summary>
    private static ResultEnvelope<JsonNode?> Replayed(ResultEnvelope<JsonNode?> recorded, string operationId) =>
        recorded with
        {
            OperationId = operationId,
            Warnings = recorded.Warnings
                .Concat(new[]
                {
                    "Запись в памяти процесса: освобождение с этим operation_id уже выполнено, "
                    + "повторного обращения к Worker и COM не было.",
                })
                .ToArray(),
        };

    /// <summary>A stable fingerprint of the call's arguments, as in the operation journal
    /// (<c>ToolInvoker.Canonical</c>): fields are ordered by name, so "the same arguments" is string
    /// equality, not JSON key order.</summary>
    private static string Fingerprint(JsonObject arguments)
    {
        var ordered = new JsonObject();
        foreach (var pair in arguments.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            ordered[pair.Key] = pair.Value?.DeepClone();
        }

        return ordered.ToJsonString(KompJson.Options);
    }

    public async Task<ResultEnvelope<JsonNode?>> ReleaseAsync(JsonObject arguments, CancellationToken cancellationToken)
    {
        await _transition.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var operationId = JsonScalars.ReadString(arguments["operation_id"]);
            var fingerprint = operationId is { Length: > 0 } ? Fingerprint(arguments) : null;

            // A replay with the same id returns the recorded outcome, checked BEFORE the procedure:
            // else the repeat would release again and the outcome would depend on whether the first
            // response reached the client.
            if (operationId is { Length: > 0 } && _releaseOutcomes.TryGetValue(operationId, out var recorded))
            {
                if (!string.Equals(recorded.Fingerprint, fingerprint, StringComparison.Ordinal))
                {
                    return Refusal(
                        ErrorCodes.OperationIdConflict,
                        $"operation_id {operationId} уже отвечал на другой вызов kompas_release_session: "
                        + "аргументы не совпадают. Журнала у инструментов Хоста нет, поэтому "
                        + "совпадение проверяется по отпечатку вызова, записанному в память процесса.",
                        RetryPolicy.Never,
                        new JsonObject { ["operation_id"] = operationId },
                        remedy: "Повторите освобождение с тем же набором аргументов либо возьмите новый operation_id.");
                }

                return Replayed(recorded.Outcome, operationId);
            }

            // Only a TERMINAL SUCCESS is recorded: a refusal (DOCUMENT_DIRTY, SESSION_RELEASE_BUSY)
            // and an unfinished branch are cured by REPEATING the call, and a record would make the
            // repeat forever return the same refusal.
            ResultEnvelope<JsonNode?> Complete(ResultEnvelope<JsonNode?> envelope)
            {
                if (operationId is not { Length: > 0 } || envelope.Status != OperationStatus.Succeeded)
                {
                    return envelope;
                }

                var stored = envelope with { OperationId = operationId };
                Remember(operationId, fingerprint!, stored);
                return stored;
            }

            var probe = _ownership.Probe();

            if (!probe.SelfOwned)
            {
                if (!probe.CanAcquire)
                {
                    // Another's ownership is not touched: "releasing someone else's session" would be a
                    // bypass of the protection.
                    return Refusal(
                        ErrorCodes.SessionOwnerActive,
                        "Освободить нельзя: сеансом владеет другой Хост. " + probe.Reason,
                        RetryPolicy.AfterReconciliation,
                        OwnerDetails(probe),
                        remedy: $"Освобождайте сеанс у владельца (pid {probe.OwnerPid}); "
                                + "здесь вызовите kompas_session_status и дождитесь освобождения.");
                }

                // A repeat RELEASE without ownership is safe: "already released" differs from "released
                // by this request" by a separate field, not only by text.
                return Complete(Succeeded(new JsonObject
                {
                    ["released"] = true,
                    ["released_by_this_request"] = false,
                    ["session_state"] = Classify(probe),
                    ["reason"] = "владения у этого Хоста не было: " + probe.Reason,
                    ["owner"] = OwnerNode(probe),
                    ["remedy"] = probe.RequiresExplicitAcquire
                        ? "Сеанс свободен; для работы вызовите kompas_acquire_session."
                        : "Сеанс свободен; владение будет взято первым CAD-вызовом.",
                }));
            }

            var continuation = probe.State == HostOwnerState.Releasing;

            // Transition owned → releasing: from here the owner keeps exclusive right, and another
            // Host cannot take the session.
            if (!continuation && !_ownership.BeginRelease())
            {
                return Refusal(
                    ErrorCodes.SessionReleaseFailed,
                    "Не удалось перевести сеанс в состояние releasing: владение не подтверждено.",
                    RetryPolicy.AfterReconciliation,
                    OwnerDetails(probe),
                    remedy: "Повторите kompas_release_session; если отказ повторяется, прочитайте "
                            + "kompas_session_status.");
            }

            // Refusing new calls and checking busyness are ONE lock acquisition: a call that entered
            // before this point is visible in the counter, a call after gets no entry, so nothing
            // slips between the check and the cleanup.
            int active;
            lock (_callGate)
            {
                _releasing = true;
                active = _activeCalls;
            }

            var work = DescribePendingWork(active, out var workNode);
            if (work is not null)
            {
                // A refusal before cleanup returns to owned: the owner stays the owner, not "almost
                // free", else the next CAD call would hit a half-released session.
                _ownership.AbortRelease();
                lock (_callGate)
                {
                    _releasing = false;
                    Monitor.PulseAll(_callGate);
                }

                _log.Write("warn", "session release refused: work in progress", new { reason = work });
                return Refusal(
                    ErrorCodes.SessionReleaseBusy,
                    work,
                    RetryPolicy.AfterReconciliation,
                    workNode,
                    remedy: "Дождитесь завершения операций (повтор вызова с тем же operation_id вернёт "
                            + "записанный исход) и повторите kompas_release_session.");
            }

            // Unsaved documents are refused by default: no implicit save and no discarding of edits,
            // because ksDocument3D.close() promises no save. The "may this be released" decision is a
            // PURE function (ReleaseGuard); only FACTS come here (Worker ran, channel alive without a
            // restart, sticky flag, acknowledgement, inventory read, dirty count).
            // History: docs/decisions/host.md#release-guard
            var worker = _worker;
            var acknowledge = JsonScalars.ReadBool(arguments["acknowledge_unknown_document_state"]) == true;

            var inventory = await InventoryAsync(cancellationToken).ConfigureAwait(false);
            var inventoryRead = inventory.Error is null;
            var dirty = inventoryRead ? DirtyDocuments(inventory.Payload) : new List<JsonObject>();

            var decision = ReleaseGuard.Decide(new ReleaseFacts(
                WorkerStarted: worker is { HasStarted: true },
                CanSendWithoutRestart: worker is null || worker.CanSendWithoutRestart,
                DocumentStateUnknown: worker?.DocumentStateUnknown == true,
                AcknowledgeUnknownDocumentState: acknowledge,
                InventoryRead: inventoryRead,
                DirtyCount: dirty.Count));

            if (!decision.Proceed)
            {
                _ownership.AbortRelease();
                lock (_callGate)
                {
                    _releasing = false;
                    Monitor.PulseAll(_callGate);
                }

                _log.Write("warn", "session release refused", new
                {
                    code = decision.RefusalCode,
                    inventory_error = inventory.Error?.Code,
                    dirty = dirty.Count,
                    document_state_unknown = worker?.DocumentStateUnknown,
                });

                return ReleaseRefusal(decision, worker, inventory.Error, dirty);
            }

            // EXPLICIT acknowledgement of the unknown state: the client took on that the previous
            // Worker's edits may remain unsaved in KOMPAS. Named in a warning, not left silent.
            var acknowledgedUnknown = acknowledge && worker?.DocumentStateUnknown == true;
            var unknownReason = worker?.DocumentStateUnknownReason;

            // Cleanup: Worker, queue, Invoker, journal. The Worker stops FIRST, because it is the only
            // process that runs COM and writes to the operation journal.
            var stop = await StopWorkerAsync().ConfigureAwait(false);
            await DisposeResourcesAsync().ConfigureAwait(false);

            // The flag is cleared ONLY now, after a confirmed Worker stop: earlier would declare the
            // state known on the client's intent alone.
            worker?.ClearDocumentStateUnknown("освобождение с явным подтверждением неизвестного состояния");

            var stopNode = new JsonObject
            {
                ["worker_pid"] = stop.Pid,
                ["confirmed"] = stop.Confirmed,
                ["exit_code"] = stop.ExitCode,
                ["kill_used"] = stop.KillUsed,
            };

            if (stop.Problem is not null)
            {
                stopNode["problem"] = stop.Problem;
            }

            if (!stop.Confirmed)
            {
                // PARTIAL cleanup: ownership is NOT published as free. The state stays releasing, and
                // a repeat continues the cleanup instead of repeating the destructive action.
                _log.Write("error", "session release: worker stop not confirmed", new { worker_pid = stop.Pid, problem = stop.Problem });

                return Refusal(
                    ErrorCodes.SessionReleaseFailed,
                    $"Worker (pid {stop.Pid}) не подтвердил завершение: {stop.Problem}. Сеанс НЕ "
                    + "объявлен свободным — иначе следующий владелец начал бы работу при живом "
                    + "COM-вызове.",
                    RetryPolicy.AfterReconciliation,
                    new JsonObject
                    {
                        ["session_state"] = "releasing",
                        ["worker"] = stopNode,
                        ["safe_recovery"] = "повтор kompas_release_session продолжает очистку; "
                                            + "освобождать сеанс вручную удалением записи владельца нельзя",
                    },
                    remedy: "Повторите kompas_release_session. Убивать КОМПАС или удалять запись "
                            + "владельца для обхода этой ошибки нельзя.");
            }

            // ONLY after confirmed cleanup is `released` published atomically.
            if (!_ownership.CompleteRelease())
            {
                _log.Write("error", "session release: state not published", new { problem = _ownership.LastWriteProblem });

                return Refusal(
                    ErrorCodes.SessionReleaseFailed,
                    "Worker остановлен, но состояние released не записано: "
                    + (_ownership.LastWriteProblem ?? "причина не названа")
                    + ". Успешным освобождением это не считается.",
                    RetryPolicy.AfterReconciliation,
                    new JsonObject
                    {
                        ["session_state"] = "releasing",
                        ["worker"] = stopNode,
                        ["safe_recovery"] = "повтор kompas_release_session продолжит с записи состояния",
                    },
                    remedy: "Повторите kompas_release_session: Worker уже остановлен, второй раз "
                            + "разрушительного действия не выполняется.");
            }

            lock (_callGate)
            {
                _releasing = false;
                Monitor.PulseAll(_callGate);
            }

            _log.Write("info", "session released", new
            {
                worker_pid = stop.Pid,
                kill_used = stop.KillUsed,
                documents_in_session = DocumentCount(inventory.Payload),
            });

            return Complete(Succeeded(new JsonObject
            {
                ["released"] = true,
                ["released_by_this_request"] = true,
                ["session_state"] = "released",
                ["worker"] = stopNode,
                ["documents_in_session"] = DocumentCount(inventory.Payload),
                ["unknown_document_state_acknowledged"] = acknowledgedUnknown,
                // Where a rescue copy of an unsaved document went. The Worker names the exact file in its
                // log; this is the directory a client is told to look in, so "the edits were saved" is a
                // claim with a place attached rather than a reassurance.
                // History: docs/decisions/files.md#rescue-copies
                ["rescue_copies_directory"] = new DocumentControlCopies(_options.ControlCopyDirectory).RescueFolder,
                ["next"] = "kompas_acquire_session",
            }, warnings: BuildReleaseWarnings(stop, acknowledgedUnknown, unknownReason),
            caveats: new[] { "cad_session_ended_documents_closed" }));
        }
        finally
        {
            _transition.Release();
        }
    }

    // ---- Transport end ----

    /// <summary>Transport ended. The same exclusion mechanism as an explicit release, but the result
    /// is <see cref="HostOwnerState.Free"/>: ownership is lifted implicitly, and the next chat's first
    /// CAD call takes it by coordinated admission.</summary>
    public async Task OnTransportEndAsync()
    {
        await _transition.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            var probe = _ownership.Probe();
            if (!probe.SelfOwned)
            {
                // Not the owner: another's generation is not touched. This is the "an old finally may
                // not release another generation" rule.
                return;
            }

            var state = probe.State;
            if (state == HostOwnerState.Serving && !_ownership.BeginDrain())
            {
                _log.Write("warn", "transport end: draining not recorded", new { record = _ownership.RecordPath });
                return;
            }

            lock (_callGate)
            {
                _releasing = true;
            }

            var stop = await StopWorkerAsync().ConfigureAwait(false);
            await DisposeResourcesAsync().ConfigureAwait(false);

            var completed = state == HostOwnerState.Releasing
                ? _ownership.CompleteRelease()
                : _ownership.CompleteDrain();

            if (!completed)
            {
                _log.Write("error", "transport end: release state not published", new
                {
                    state = state?.ToString().ToLowerInvariant(),
                    worker_confirmed = stop.Confirmed,
                    problem = _ownership.LastWriteProblem,
                });
                return;
            }

            _log.Write("info", "transport end: session freed", new
            {
                previous_state = state?.ToString().ToLowerInvariant(),
                worker_pid = stop.Pid,
                worker_confirmed = stop.Confirmed,
            });
        }
        finally
        {
            lock (_callGate)
            {
                _releasing = false;
                Monitor.PulseAll(_callGate);
            }

            _transition.Release();
        }
    }

    // ---- Session resources ----

    /// <summary>Create the journal, queue and Invoker anew. Returns the problem text or null.</summary>
    /// <remarks>The journal is mandatory: without it a restart cannot tell "not done" from "done but
    /// the answer was lost". An unavailable journal is therefore an acquisition refusal, not a
    /// warning.</remarks>
    private string? StartResources()
    {
        try
        {
            _journal = new OperationJournal(_options.JournalPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return $"журнал операций '{_options.JournalPath}' недоступен для записи: {ex.Message}";
        }

        try
        {
            // The Supervisor is created, but the Worker process is NOT started: it starts on the first
            // real command. A waiting client therefore spawns no CAD channel at all.
            _worker = new WorkerSupervisor(_options, _log);
            _invoker = new ToolInvoker(_options, _worker, _journal, _log);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _journal.Dispose();
            _journal = null;
            return $"очередь CAD-команд не создана: {ex.Message}";
        }
    }

    private async Task DisposeResourcesAsync()
    {
        if (_invoker is not null)
        {
            try
            {
                await _invoker.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                _log.Write("warn", "invoker disposal failed", new { message = ex.Message });
            }

            _invoker = null;
        }

        if (_journal is not null)
        {
            _journal.Dispose();
            _journal = null;
        }

        if (_worker is not null)
        {
            try
            {
                await _worker.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                _log.Write("warn", "worker disposal failed", new { message = ex.Message });
            }

            _worker = null;
        }
    }

    private async Task<WorkerSupervisor.WorkerStopResult> StopWorkerAsync()
    {
        var worker = _worker;
        if (worker is null)
        {
            // The Worker never ran: nobody to run COM and nobody to write to the journal.
            return new WorkerSupervisor.WorkerStopResult(null, true, null, false, null);
        }

        try
        {
            return await worker.StopAndConfirmAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or KompasContractException)
        {
            _log.Write("error", "worker stop failed", new { type = ex.GetType().Name, message = ex.Message });
            return new WorkerSupervisor.WorkerStopResult(worker.WorkerProcessId, false, null, false, ex.Message);
        }
    }

    /// <summary>The session's document inventory — the release decision without losing edits.</summary>
    private async Task<(JsonNode? Payload, ErrorDto? Error)> InventoryAsync(CancellationToken cancellationToken)
    {
        var worker = _worker;

        // The Worker never ran: no COM session and no documents. Starting a process just for the
        // inventory is forbidden: it would spawn a CAD channel exactly when the session is handed over.
        if (worker is null || !worker.HasStarted)
        {
            return (null, null);
        }

        // INVARIANT: the inventory is NOT obtained by restarting the Worker. An ordinary
        // `SendAsync` → `EnsureStartedAsync` used to stop the old Worker (20 s wait, then kill) and
        // raise a NEW one on a broken channel; the new Worker knows no documents → empty inventory →
        // `dirty=0` → release passes although the model state is UNKNOWN. A broken channel is now an
        // inventory refusal, not "no edits". History: docs/decisions/host.md#inventory-restart
        if (!worker.CanSendWithoutRestart)
        {
            _log.Write("warn", "session inventory unavailable: worker channel broken", new { worker_pid = worker.WorkerProcessId });
            return (null, new ErrorDto(
                ErrorCodes.SessionReleaseFailed,
                "Канал к Worker сломан: опись документов получить нельзя, состояние документов " +
                "НЕИЗВЕСТНО. Освобождение не может утверждать, что правок нет. Перезапуск Worker " +
                "ради описи запрещён: он потерял бы все документы сеанса и дал бы пустую опись.",
                RetryPolicy.AfterReconciliation,
                null,
                false,
                new JsonObject { ["reason"] = "worker_channel_broken" }));
        }

        try
        {
            var frame = await worker.SendWithoutRestartAsync(
                WorkerCommands.SessionInventory,
                null,
                InventoryTimeout,
                cancellationToken).ConfigureAwait(false);

            if (frame is null)
            {
                return (null, new ErrorDto(
                    ErrorCodes.SessionReleaseFailed,
                    "Опись документов не получена: канал к Worker оборвался во время запроса, " +
                    "состояние документов НЕИЗВЕСТНО.",
                    RetryPolicy.AfterReconciliation,
                    null,
                    false,
                    new JsonObject { ["reason"] = "inventory_lost_mid_request" }));
            }

            return (frame.Payload, frame.Error);
        }
        catch (KompasContractException ex)
        {
            return (null, ex.ToErrorDto());
        }
        catch (IOException ex)
        {
            return (null, new ErrorDto(ErrorCodes.WorkerUnresponsive, "Канал к Worker оборвался: " + ex.Message,
                RetryPolicy.AfterReconciliation, null, false, null));
        }
        catch (OperationCanceledException)
        {
            return (null, new ErrorDto(ErrorCodes.CancelNotConfirmed,
                "Опись документов отменена; фактическое состояние сеанса не подтверждено.",
                RetryPolicy.AfterReconciliation, null, false, null));
        }
    }

    private static List<JsonObject> DirtyDocuments(JsonNode? payload)
    {
        var dirty = new List<JsonObject>();
        if (payload is not JsonObject root || root["documents"] is not JsonArray documents)
        {
            return dirty;
        }

        foreach (var document in documents)
        {
            if (document is not JsonObject entry)
            {
                continue;
            }

            if (entry["dirty"]?.GetValue<bool>() == true || entry["dirty"]?.ToString() == "true")
            {
                dirty.Add(entry);
            }
        }

        return dirty;
    }

    private static int DocumentCount(JsonNode? payload) =>
        payload is JsonObject root && root["documents"] is JsonArray documents ? documents.Count : 0;

    /// <summary>Whether there is unfinished work. An empty queue is NOT sufficient: active calls and
    /// operations whose synchronous response has already gone while KOMPAS still works are counted.</summary>
    private string? DescribePendingWork(int activeCalls, out JsonObject? node)
    {
        var invoker = _invoker;
        var inFlight = invoker is null ? Array.Empty<string>() : invoker.InFlightOperationIds();
        var queued = invoker is null ? 0 : QueueDepth(invoker);

        node = new JsonObject
        {
            ["active_calls"] = activeCalls,
            ["operations_in_flight"] = inFlight.Count,
            ["queued_operations"] = queued,
        };

        if (inFlight.Count > 0)
        {
            node["operation_ids"] = new JsonArray(inFlight.Select(id => (JsonNode)JsonValue.Create(id)).ToArray());
        }

        if (activeCalls > 0 && inFlight.Count > 0)
        {
            return $"Освобождение отклонено: выполняется {activeCalls} вызов(ов) и "
                   + $"{inFlight.Count} операция(ий) после ответа клиенту.";
        }

        if (activeCalls > 0)
        {
            return $"Освобождение отклонено: выполняется {activeCalls} вызов(ов).";
        }

        if (inFlight.Count > 0)
        {
            return $"Освобождение отклонено: {inFlight.Count} операция(ий) ещё выполняется в КОМПАС, "
                   + "хотя ответ клиенту уже отправлен. Пустая очередь свободным сеанс не делает.";
        }

        if (queued > 0)
        {
            return $"Освобождение отклонено: в очереди CAD-команд {queued} операция(ий).";
        }

        return null;
    }

    private static long QueueDepth(ToolInvoker invoker) =>
        invoker.QueueStatistics().TryGetValue("queued", out var depth) ? depth : 0;

    private static List<string> BuildReleaseWarnings(
        WorkerSupervisor.WorkerStopResult stop,
        bool acknowledgedUnknown = false,
        string? unknownReason = null)
    {
        var warnings = new List<string>
        {
            "Сеанс КОМПАС завершён: зарегистрированные документы закрыты, следующий сеанс начнётся с "
            + "нового контекста (kompas_connect → kompas_get_context).",
        };

        if (acknowledgedUnknown)
        {
            // "RELEASED" AND "EDITS MAY BE LOST" ARE DIFFERENT CLAIMS. The release was done by explicit
            // client acknowledgement, and the price of that acknowledgement must be spoken.
            warnings.Add(
                "Освобождение выполнено с acknowledge_unknown_document_state=true: состояние "
                + "документов прежнего Worker было НЕИЗВЕСТНО"
                + (unknownReason is null ? string.Empty : $" ({unknownReason})")
                + ". Правки прежнего Worker могли остаться в КОМПАС несохранёнными — сервер этого не "
                + "проверял и не проверяет.");
        }

        if (stop.KillUsed)
        {
            warnings.Add($"Worker (pid {stop.Pid}) снят убийством процесса: он не вышел за отведённое "
                         + "время, и его КОМПАС мог остаться запущенным. Дерево процессов не убивалось "
                         + "намеренно: launched-экземпляр КОМПАС — потомок Worker.");
        }

        return warnings;
    }

    /// <summary>A release refusal per the <see cref="ReleaseGuard"/> decision: the code, retry policy
    /// and details depend on the CAUSE, not on one wording.</summary>
    /// <remarks>Different causes have different exits: an unknown state is cleared by acknowledgement,
    /// dirty documents by saving or closing, an unavailable inventory by a retry. One common wording
    /// would force the client to guess the exit.</remarks>
    private static ResultEnvelope<JsonNode?> ReleaseRefusal(
        ReleaseDecision decision,
        WorkerSupervisor? worker,
        ErrorDto? inventoryError,
        List<JsonObject> dirty)
    {
        if (decision.RefusalCode == ErrorCodes.DocumentStateUnknown)
        {
            return Refusal(
                ErrorCodes.DocumentStateUnknown,
                decision.Reason!,
                RetryPolicy.AfterReconciliation,
                new JsonObject
                {
                    ["reason"] = "document_state_unknown",
                    ["worker_restarts"] = worker?.RestartCount,
                    ["worker_state_reason"] = worker?.DocumentStateUnknownReason,
                    ["may_have_unsaved_edits"] = true,
                    ["acknowledge_parameter"] = "acknowledge_unknown_document_state",
                },
                remedy: "Сверьте модель в КОМПАС с ожиданием (объём, число тел, история признаков) и, "
                        + "если потеря правок допустима, повторите kompas_release_session с "
                        + "acknowledge_unknown_document_state=true — это ЕДИНСТВЕННЫЙ документированный "
                        + "выход: сервер не проверял, сохранились ли правки прежнего Worker.");
        }

        if (decision.RefusalCode == ErrorCodes.DocumentDirty)
        {
            return Refusal(
                ErrorCodes.DocumentDirty,
                decision.Reason!,
                RetryPolicy.Never,
                new JsonObject
                {
                    ["documents"] = new JsonArray(dirty.Select(d => d.DeepClone()).ToArray()),
                    ["document_count"] = dirty.Count,
                },
                remedy: "Сохраните документы kompas_save_document (или закройте их "
                        + "kompas_close_document с явной политикой) и повторите kompas_release_session.");
        }

        return Refusal(
            ErrorCodes.SessionReleaseFailed,
            inventoryError is null
                ? decision.Reason!
                : $"Не удалось получить опись документов сеанса: {inventoryError.Message}. "
                  + "Освобождение отменено: без описи нельзя утверждать, что правок нет.",
            RetryPolicy.AfterReconciliation,
            new JsonObject { ["inventory_error"] = inventoryError?.Code ?? "inventory_not_read" },
            remedy: "Повторите kompas_release_session; если отказ повторяется, закройте "
                    + "документы kompas_close_document и повторите.");
    }

    // ---- Classification and formatting ----

    private static string Classify(SessionProbe probe)
    {
        if (probe.LockUnavailable || probe.RecordUnreadable)
        {
            return "unknown";
        }

        if (probe.SelfOwned)
        {
            return probe.State switch
            {
                HostOwnerState.Releasing or HostOwnerState.Draining => "releasing",
                _ => "owned_by_self",
            };
        }

        if (!probe.CanAcquire)
        {
            return "owned_by_other";
        }

        return probe.RequiresExplicitAcquire ? "released" : "free";
    }

    private static string RemedyFor(SessionProbe probe, string state) => state switch
    {
        "owned_by_self" => "Сеанс у этого Хоста: работайте обычными CAD-вызовами.",
        "owned_by_other" => $"Освободите сеанс у владельца (pid {probe.OwnerPid}) вызовом "
                            + "kompas_release_session, затем вызовите kompas_acquire_session здесь.",
        "releasing" => "Идёт освобождение: повторите kompas_session_status и, когда сеанс станет "
                       + "свободен, вызовите kompas_acquire_session.",
        "released" => "Сеанс свободен, но владение берётся только ЯВНО: kompas_acquire_session.",
        "free" => "Сеанс свободен: владение будет взято первым CAD-вызовом либо явным "
                  + "kompas_acquire_session.",
        _ => "Состояние не определено: проверьте доступность записи владельца "
             + "и повторите kompas_session_status.",
    };

    private static JsonObject OwnerNode(SessionProbe probe) => new()
    {
        ["pid"] = probe.OwnerPid,
        ["generation"] = probe.OwnerGeneration,
        ["state"] = probe.State?.ToString().ToLowerInvariant(),
        ["requests_served"] = probe.OwnerRequestsServed,
        ["alive"] = probe.OwnerAlive,
        ["alive_reason"] = probe.AliveReason,
        ["is_this_host"] = probe.SelfOwned,
    };

    private static JsonObject? OwnerDetails(SessionProbe? probe) => probe is null
        ? null
        : new JsonObject { ["owner"] = OwnerNode(probe), ["reason"] = probe.Reason };

    /// <summary>Diagnostics without ownership: answered locally, without Worker and without COM.</summary>
    private ResultEnvelope<JsonNode?> DiagnosticWithoutOwnership(string toolName)
    {
        var probe = _ownership.Probe();
        var state = Classify(probe);

        var node = new JsonObject
        {
            ["host_pid"] = Environment.ProcessId,
            ["cad_channel"] = "not_started",
            ["session_state"] = state,
            ["reason"] = probe.Reason,
            ["remedy"] = RemedyFor(probe, state),
        };

        if (string.Equals(toolName, CapabilitiesTool, StringComparison.Ordinal))
        {
            // The catalog is added by WithCapabilitiesCatalog() on BOTH paths, not here: "no tools
            // visible" and "tools exist but the session is not ours" are different things, and so is
            // "the catalog appeared only while the Worker was absent".
            node["rot_kompas_entries"] = null;
            node["rot_kompas_entries_unavailable"] =
                "Worker не запущен: перечисление ROT не выполнялось. Ноль здесь означал бы "
                + "«записей нет» — другое утверждение.";
        }
        else
        {
            node["worker"] = "not_started";
            node["queue"] = new JsonObject { ["queued"] = 0, ["capacity"] = _options.QueueCapacity };
        }

        return Succeeded(node,
            warnings: new[]
            {
                "Worker не запущен: этот Хост не владеет сеансом КОМПАС. Диагностика отвечена "
                + "локально, обращения к COM не было.",
            },
            caveats: new[] { "cad_channel_not_started" });
    }

    /// <summary>A health answer when the Worker exited before its pipe existed.</summary>
    /// <remarks>INVARIANT: the refusal is not returned as the health answer — the client already saw it
    /// on the refused call; health names the reason, the exit code and the probed directories in
    /// <c>worker_start_failure</c>. History: docs/decisions/host.md#worker-start-failure</remarks>
    private ResultEnvelope<JsonNode?> HealthAfterStartFailure(ResultEnvelope<JsonNode?> failed)
    {
        var node = new JsonObject
        {
            ["host_pid"] = Environment.ProcessId,
            ["cad_channel"] = "not_started",
            ["worker"] = "not_started",
            ["queue"] = new JsonObject { ["queued"] = 0, ["capacity"] = _options.QueueCapacity },
        };

        return Succeeded(
            node,
            warnings: new[]
            {
                "Worker не запустился: " + (failed.Error?.Message ?? "причина не названа Worker")
                + ". Причина и проверенные каталоги — в worker_start_failure.",
            },
            caveats: new[] { "cad_channel_not_started" });
    }

    /// <summary>Adds the last Worker start failure to a <c>kompas_health</c> answer.</summary>
    /// <remarks>INVARIANT: the field is ALWAYS present; null means this Host recorded no early exit,
    /// not "the Worker is running now". Only the Host's memory holds it.
    /// History: docs/decisions/host.md#worker-start-failure</remarks>
    private ResultEnvelope<JsonNode?> WithWorkerStartFailure(ResultEnvelope<JsonNode?> envelope)
    {
        if (envelope.Result is not JsonObject result)
        {
            return envelope;
        }

        var node = (JsonObject)result.DeepClone();
        node["worker_start_failure"] = _worker?.LastStartFailure?.ToJson();
        return envelope with { Result = node };
    }

    private void LogOwnershipProblem()
    {
        if (_ownership.TakeWriteProblem() is { } problem)
        {
            _log.Write("warn", "ownership record not refreshed", new { record = _ownership.RecordPath, problem });
        }
    }

    /// <summary>Adds the tool catalog, the session block and the environment facts to a
    /// <c>kompas_capabilities</c> answer, whichever process produced it.</summary>
    /// <remarks>INVARIANT: both paths carry the same keys; a Worker-only value is null with a named
    /// reason and is never replaced by a Host value under the Worker's name.
    /// History: docs/decisions/host.md#capabilities-cold</remarks>
    public static ResultEnvelope<JsonNode?> WithCapabilitiesCatalog(
        ResultEnvelope<JsonNode?> envelope, HostOptions? options = null) =>
        WithCapabilitiesCatalog(envelope, options, session: null);

    internal sealed record CapabilitiesSessionContext(
        bool WorkerEnvironmentProbed,
        string CadChannel,
        string SessionState,
        string Reason,
        string Remedy);

    internal static ResultEnvelope<JsonNode?> WithCapabilitiesCatalog(
        ResultEnvelope<JsonNode?> envelope, HostOptions? options, CapabilitiesSessionContext? session)
    {
        if (envelope.Result is not JsonObject result)
        {
            return envelope;
        }

        var node = (JsonObject)result.DeepClone();
        var published = CompactCatalog.Listing();

        // The client must be able to tell three statements apart: what is published, what exists in the
        // registry, and what of that is reached through kompas_run. One list for all three would tell a
        // client it has 97 tools it cannot call.
        node["tools"] = new JsonArray(published.Select(t => (JsonNode)JsonValue.Create(t.Name)).ToArray());
        node["tool_count"] = published.Count;
        node["operations"] = new JsonArray(
            ToolCatalog.All.Select(t => (JsonNode)JsonValue.Create(t.Name)).ToArray());
        node["operations_via_run"] = new JsonArray(
            CompactCatalog.ViaRun.Select(n => (JsonNode)JsonValue.Create(n)).ToArray());
        node["operations_note"] =
            "operations - весь реестр; каждая операция достижима: direct - опубликованным "
            + "инструментом, run - через kompas_run (reachable_via в kompas_find_operations).";

        node["server_version"] = Program.ServerVersion;

        // The file policy is published HERE, from the SAME two lists the PATH_NOT_ALLOWED refusal names,
        // so a client can pick an allowed path before its first save instead of provoking a refusal to
        // learn the rule. INVARIANT: one source — a second copy of the roots would drift from the one the
        // policy actually enforces.
        // History: docs/decisions/host.md#capabilities-roots
        if (options is not null)
        {
            node["read_only_roots"] = new JsonArray(
                options.ReadOnlyRoots.Select(r => (JsonNode)JsonValue.Create(r)).ToArray());
            node["writable_roots"] = new JsonArray(
                options.WritableRoots.Concat(options.ExportRoots)
                    .Select(r => (JsonNode)JsonValue.Create(r)).ToArray());
        }

        if (session is not null)
        {
            node["host_pid"] = Environment.ProcessId;
            node["cad_channel"] = session.CadChannel;
            node["session_state"] = session.SessionState;
            node["reason"] = session.Reason;
            node["remedy"] = session.Remedy;
        }
        else if (!node.ContainsKey("host_pid"))
        {
            node["host_pid"] = Environment.ProcessId;
        }

        FillEnvironment(node, session);
        return envelope with { Result = node };
    }

    /// <summary>Adds the fields the Host can honestly collect without the Worker, and names the
    /// Worker-only fields it cannot.</summary>
    /// <remarks>MEASURED: the Worker's <c>env.probe</c> carries runtime, process bitness, interop paths,
    /// loaded assemblies and the ROT count; the Host has none of those for a Worker that never ran.
    /// INVARIANT: a Host value never stands under the Worker's field name.
    /// History: docs/decisions/host.md#capabilities-cold</remarks>
    private static void FillEnvironment(JsonObject node, CapabilitiesSessionContext? session)
    {
        const string workerNotProbed =
            "Worker не запущен: worker_runtime, process_bitness, interop_directory, install_root, "
            + "interop_probed, interop_loaded и перечисление ROT не выполнялись; null здесь значит "
            + "«неизвестно», а не ноль, пустой список или отсутствие установки.";

        var workerProbed = session?.WorkerEnvironmentProbed
            ?? node.ContainsKey("worker_runtime");
        var reasons = new List<string>();
        if (!workerProbed)
        {
            reasons.Add(workerNotProbed);
        }

        if (!node.ContainsKey("host_runtime"))
        {
            node["host_runtime"] = RuntimeInformation.FrameworkDescription;
        }

        if (!node.ContainsKey("host_process_bitness"))
        {
            node["host_process_bitness"] = Environment.Is64BitProcess ? "x64" : "x86";
        }

        foreach (var field in new[]
                 {
                     "worker_runtime", "process_bitness", "interop_directory", "install_root",
                     "interop_probed", "interop_loaded", "rot_kompas_entries_failure",
                 })
        {
            if (!node.ContainsKey(field))
            {
                node[field] = null;
            }
        }

        if (!node.ContainsKey("machine_bitness"))
        {
            node["machine_bitness"] = Environment.Is64BitOperatingSystem ? "x64" : "x86";
        }

        if (!node.ContainsKey("os"))
        {
            node["os"] = RuntimeInformation.OSDescription;
        }

        var serverNeeded = !node.ContainsKey("local_server")
            || !node.ContainsKey("kompas_process_name")
            || !node.ContainsKey("kompas_process_name_source")
            || !node.ContainsKey("running_instances");
        if (serverNeeded)
        {
            var serverProcess = KompasServerRegistration.ResolveProcess();
            if (!node.ContainsKey("local_server"))
            {
                node["local_server"] = serverProcess.LocalServerPath;
            }

            if (!node.ContainsKey("kompas_process_name"))
            {
                node["kompas_process_name"] = serverProcess.ProcessName;
            }

            if (!node.ContainsKey("kompas_process_name_source"))
            {
                node["kompas_process_name_source"] = serverProcess.Source;
            }

            if (!node.ContainsKey("running_instances"))
            {
                try
                {
                    node["running_instances"] =
                        KompasServerRegistration.SnapshotProcessIds(serverProcess.ProcessName).Length;
                }
                catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException
                                               or System.ComponentModel.Win32Exception or ArgumentException)
                {
                    node["running_instances"] = null;
                    reasons.Add("running_instances: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        if (!node.ContainsKey("rot_kompas_entries"))
        {
            node["rot_kompas_entries"] = null;
        }

        if (!node.ContainsKey("rot_kompas_entries_unavailable"))
        {
            var countMissing = node["rot_kompas_entries"] is null;
            var failureMissing = node["rot_kompas_entries_failure"] is null;
            node["rot_kompas_entries_unavailable"] =
                countMissing && failureMissing
                    ? "Среда не опрошена: перечисление ROT не выполнялось, поэтому число записей "
                      + "неизвестно. Ноль здесь означал бы «записей нет» — другое утверждение."
                    : null;
        }

        if (!node.ContainsKey("environment_unavailable"))
        {
            node["environment_unavailable"] = reasons.Count == 0 ? null : string.Join(" ", reasons);
        }
        else if (reasons.Count > 0 && node["environment_unavailable"] is null)
        {
            node["environment_unavailable"] = string.Join(" ", reasons);
        }
    }

    /// <summary>Publishes the HOST's timeout count as <c>timed_out</c>; the Worker's keeps its own name.</summary>
    /// <remarks>INVARIANT: <c>timed_out</c> counts the budgets THIS Host applied, because that is what a caller
    /// saw; the Worker's counter (its own expired budgets) answers a different question and read zero exactly
    /// after a client timeout, which was measured as a false "no timeout happened".
    /// History: docs/decisions/host.md#late-answer</remarks>
    internal static ResultEnvelope<JsonNode?> WithHostTimeouts(ResultEnvelope<JsonNode?> envelope, int hostTimedOut)
    {
        if (envelope.Result is not JsonObject result)
        {
            return envelope;
        }

        var node = (JsonObject)result.DeepClone();
        node["worker_timed_out"] = node["timed_out"]?.DeepClone();
        node["timed_out"] = hostTimedOut;
        node["timed_out_scope"] =
            "клиентские бюджеты (timeout_ms), после которых Хост перестал ждать ответ: считает Хост, "
            + "Worker о таком таймауте не знает; worker_timed_out - собственные истёкшие бюджеты Worker";
        return envelope with { Result = node };
    }

    /// <summary>Adds the release notice to a <c>kompas_health</c> answer, whichever process produced it.</summary>
    /// <remarks>INVARIANT: the field is built in the Host, so it is present even when no Worker runs, and
    /// it comes from a snapshot — a health call never waits for the network.
    /// History: docs/decisions/host.md#update-notice</remarks>
    private ResultEnvelope<JsonNode?> WithUpdateNotice(ResultEnvelope<JsonNode?> envelope)
    {
        if (_update is null || envelope.Result is not JsonObject result)
        {
            return envelope;
        }

        var node = (JsonObject)result.DeepClone();
        node["update"] = _update.ToJson();
        return envelope with { Result = node };
    }

    /// <summary>Adds the KOMPAS application block to a <c>kompas_health</c> answer: the name and version
    /// the instance reported, plus the interop and installation it was taken from.</summary>
    /// <remarks>INVARIANT: the name and the version are the values the Worker READ from the application at
    /// <c>kompas_connect</c> (<c>ksGetSystemVersion</c>, <c>IApplication.ApplicationName</c>); the Host
    /// cannot ask COM (ADR-001) and composes no version of its own. INVARIANT: the block is ALWAYS
    /// present — an absent one would read as "not checked"; when this Host has connected to no instance
    /// the name and version are null WITH the reason. History: docs/decisions/kompas-v25.md#report-version
    /// </remarks>
    private ResultEnvelope<JsonNode?> WithApplicationBlock(ResultEnvelope<JsonNode?> envelope)
    {
        if (envelope.Result is not JsonObject result)
        {
            return envelope;
        }

        var node = (JsonObject)result.DeepClone();
        node["application"] = KompJson.ToNode(ApplicationBlockOf(
            JsonScalars.ReadString(result["interop_directory"]),
            JsonScalars.ReadString(result["install_root"])));
        return envelope with { Result = node };
    }

    /// <summary>What this Host knows about the KOMPAS application, from the last <c>kompas_connect</c> of
    /// this process; an unknown name and version are null with a NAMED reason, never a guess.</summary>
    /// <remarks>LIMIT: an instance connected by ANOTHER Host is not known here, and neither is one that was
    /// disconnected: this Host cannot ask COM, and a version it no longer serves would be a stale claim.
    /// INVARIANT: a connection still in flight is NOT reported as "never connected" — the reason names the
    /// operation whose outcome is missing, because that is what the client can act on.
    /// History: docs/decisions/kompas-v25.md#report-version</remarks>
    private ApplicationBlockDto ApplicationBlockOf(string? interopDirectory, string? installRoot)
    {
        // Taken FIRST: a connect whose journaled answer is already success becomes the identity here, so
        // the block below reads it instead of the "no identity" branch.
        var pending = _invoker?.LatestConnectOutcome() ?? default;
        if (_invoker?.LastApplicationIdentity is not { } known)
        {
            return new ApplicationBlockDto
            {
                InteropDirectory = interopDirectory,
                InstallRoot = installRoot,
                UnavailableReason = pending.State switch
                {
                    ToolInvoker.ConnectOutcomeState.InProgress =>
                        $"подключение к КОМПАС идёт: операция {pending.OperationId} не завершилась за "
                        + "синхронный бюджет Хоста, поэтому имя и версию приложения этот Хост пока не "
                        + "называет. Исход забирает kompas_operation_status по operation_id; имя и версию "
                        + "приложения называет ответ kompas_connect.",
                    ToolInvoker.ConnectOutcomeState.NotCollected =>
                        $"исход подключения к КОМПАС не забран: операция {pending.OperationId} завершилась "
                        + (pending.Code is { Length: > 0 } code ? "кодом " + code : "без имени и версии")
                        + ". Имя и версию приложения называет успешный ответ kompas_connect; состояние "
                        + "операции даёт kompas_operation_status по operation_id.",
                    _ => "этот Хост не подключался к КОМПАС: имя и версию приложения называет kompas_connect, "
                        + "их читает Worker; у другого Хоста версия этому неизвестна",
                },
            };
        }

        var block = known.Block;
        return new ApplicationBlockDto
        {
            ApplicationName = JsonScalars.ReadString(block["application_name"]),
            ApplicationVersion = JsonScalars.ReadString(block["application_version"]),
            InteropDirectory = interopDirectory ?? JsonScalars.ReadString(block["interop_directory"]),
            InstallRoot = installRoot ?? JsonScalars.ReadString(block["install_root"]),
            UnavailableReason = JsonScalars.ReadString(block["unavailable_reason"]),
            Source = known.FromJournal
                ? "kompas_connect этого Хоста, ответ взят из журнала операций, прочитано " + known.ReadAt.ToString("O")
                : "kompas_connect этого Хоста, прочитано " + known.ReadAt.ToString("O"),
        };
    }

    /// <summary>Names the unresolved outcomes of EARLIER Host processes, next to the current-session flag.</summary>
    /// <remarks>INVARIANT: <c>needs_reconciliation</c> answers about THIS session; a record recovered from a
    /// previous process is history and is published as its own field — count, age of the oldest, marker of
    /// the process — so a permanent warning cannot be mistaken for a fresh one. The field is ALWAYS present
    /// (count 0 when there is no history): an absent field would read as "not checked".
    /// History: docs/decisions/host.md#reconciliation-history</remarks>
    private ResultEnvelope<JsonNode?> WithReconciliationHistory(ResultEnvelope<JsonNode?> envelope)
    {
        if (envelope.Result is not JsonObject result)
        {
            return envelope;
        }

        var node = (JsonObject)result.DeepClone();
        var history = _journal?.UnresolvedOfPreviousProcesses();
        node["reconciliation_history"] = new JsonObject
        {
            ["unresolved_count"] = history?.UnresolvedCount ?? 0,
            ["oldest_started_utc"] = history?.OldestStartedUtc,
            ["oldest_age_s"] = history is null
                ? null
                : (DateTimeOffset.UtcNow - history.OldestStartedUtc).TotalSeconds,
            ["host_pid"] = history?.HostPid,
            // A record written before the marker existed must not read as "written by this process".
            ["host_pid_note"] = history is null || history.HostPid is not null
                ? null
                : "метка процесса в записи отсутствует: журнал вёлся до её появления",
        };
        return envelope with { Result = node };
    }

    /// <summary>Adds the configuration problems to a <c>kompas_health</c> answer, whichever process produced
    /// it — the same reason the update notice is added here.</summary>
    /// <remarks>INVARIANT: both fields are ALWAYS present, empty arrays included: an absent field would read
    /// as "not checked", and a client that asked about the configuration must see the answer.
    /// History: docs/decisions/host.md#config-problems</remarks>
    private ResultEnvelope<JsonNode?> WithConfigProblems(ResultEnvelope<JsonNode?> envelope)
    {
        if (envelope.Result is not JsonObject result)
        {
            return envelope;
        }

        var node = (JsonObject)result.DeepClone();
        node["config_errors"] = Strings(_configErrors);
        node["config_warnings"] = Strings(_configWarnings);
        return envelope with { Result = node };
    }

    private static JsonArray Strings(IReadOnlyList<string> values) =>
        new(values.Select(value => (JsonNode)JsonValue.Create(value)).ToArray());

    private static ResultEnvelope<JsonNode?> Succeeded(
        JsonNode? result,
        IEnumerable<string>? warnings = null,
        IEnumerable<string>? caveats = null) => new()
    {
        Status = OperationStatus.Succeeded,
        Result = result,
        Verification = new VerificationDto(
            VerificationLevel.ArgumentValidated,
            Array.Empty<NamedCheck>(),
            caveats is null ? new[] { "no_effect_on_model" } : caveats.ToArray()),
        Warnings = warnings?.ToList() ?? new List<string>(),
    };

    private static ResultEnvelope<JsonNode?> Refusal(
        string code,
        string message,
        RetryPolicy retryPolicy,
        JsonObject? details,
        string? remedy)
    {
        var node = (JsonObject?)details?.DeepClone() ?? new JsonObject();
        if (remedy is not null)
        {
            node["remedy"] = remedy;
        }

        return new ResultEnvelope<JsonNode?>
        {
            Status = OperationStatus.Failed,
            Verification = new VerificationDto(VerificationLevel.None, Array.Empty<NamedCheck>(), new[] { "no_effect_on_model" }),
            Error = new ErrorDto(code, message, retryPolicy, null, false, node.Count == 0 ? null : node),
            Warnings = new List<string>(),
        };
    }

    private static ResultEnvelope<JsonNode?> UnknownTool(string toolName) => new()
    {
        Status = OperationStatus.Failed,
        Verification = new VerificationDto(VerificationLevel.None, Array.Empty<NamedCheck>(), new[] { "no_effect_on_model" }),
        Error = CompactCatalog.UnknownNameError(toolName),
        Warnings = new List<string>(),
    };

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await DisposeResourcesAsync().ConfigureAwait(false);
        _transition.Dispose();
    }
}
