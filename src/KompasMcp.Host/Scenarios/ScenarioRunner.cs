using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Contracts.Schema;
using KompasMcp.Host.Catalog;

namespace KompasMcp.Host.Scenarios;

/// <summary>Runs a bounded plan of registered tool calls: validation, references, child operation ids,
/// stop or restore on a failed step.</summary>
/// <remarks>INVARIANT: every step goes through <see cref="ToolInvoker.InvokeAsync"/>, the same entry a
/// direct call uses, so schema checks, the path policy, the journal and the queue are not duplicated
/// here. INVARIANT: the scenario is NOT an atomic transaction — a failed step leaves the effects of the
/// steps before it, and the answer names them.
/// History: docs/decisions/scenario.md#scenario-run</remarks>
internal sealed class ScenarioRunner
{
    /// <summary>The published plan version. A plan of another version is refused, not guessed at.</summary>
    /// <remarks>LIMIT: version 1 only; a newer version needs its own reading rules, not a lenient
    /// fallback. History: docs/decisions/scenario.md#version</remarks>
    internal const int ScenarioVersion = 1;

    /// <summary>Hard bound on the plan length, checked before the first step.</summary>
    /// <remarks>LIMIT: 100 steps; a longer plan is refused, because the server must not become a
    /// general-purpose scripting host. History: docs/decisions/scenario.md#limits</remarks>
    internal const int MaxSteps = 100;

    /// <summary>The effect a refused checkpoint leaves when the client's document now lives in the copy.</summary>
    /// <remarks>INVARIANT: it is listed in <c>partial_effects</c> next to the step ids, with a prefix, because
    /// no step produced it. History: docs/decisions/scenario.md#checkpoint-settle</remarks>
    internal const string CheckpointEffect = "checkpoint:document_copy";

    /// <summary>Tools a step may not call, by registry name.</summary>
    /// <remarks>INVARIANT: a step may not write files, open or close documents, take or drop the
    /// session, or nest a scenario. File destinations are the client's business and a closed document
    /// would invalidate the plan's own <c>document_id</c> mid-run; nesting would defeat the step bound.
    /// History: docs/decisions/scenario.md#forbidden-tools</remarks>
    internal static readonly string[] ForbiddenStepTools =
    {
        "kompas_run_scenario", "kompas_save_document", "kompas_open_document", "kompas_create_document",
        "kompas_close_document", "kompas_import_step", "kompas_export_step", "kompas_export_stl",
        "kompas_export_iges", "kompas_export_image", "kompas_export_drawing", "kompas_export_bom",
        "kompas_export_sheet_metal_flat_dxf", "kompas_connect", "kompas_disconnect",
        "kompas_acquire_session", "kompas_release_session", "kompas_session_status", "kompas_health",
        "kompas_capabilities", "kompas_probe_units",
    };

    /// <summary>How a checkpoint is taken. <c>none</c> is legal only with <c>on_error=stop</c>.</summary>
    internal static readonly string[] CheckpointPolicies = { "document_copy", "none" };

    private readonly string _controlCopyDirectory;
    private readonly AssemblyCheckpoint _assembly;
    private readonly Func<string, JsonObject, string?, CancellationToken, Task<ResultEnvelope<JsonNode?>>> _invoke;

    internal ScenarioRunner(
        string controlCopyDirectory,
        Func<string, JsonObject, string?, CancellationToken, Task<ResultEnvelope<JsonNode?>>> invoke)
    {
        _controlCopyDirectory = controlCopyDirectory;
        _assembly = new AssemblyCheckpoint(controlCopyDirectory, invoke);
        _invoke = invoke;
    }

    internal async Task<ResultEnvelope<JsonNode?>> RunAsync(
        JsonObject arguments, CancellationToken cancellationToken)
    {
        var parentOperationId = JsonScalars.ReadString(arguments["operation_id"]);
        var documentId = JsonScalars.ReadString(arguments["document_id"]);
        var onError = JsonScalars.ReadString(arguments["on_error"]) ?? "stop";
        var policy = JsonScalars.ReadString(arguments["checkpoint_policy"]) ?? "document_copy";
        var externalParts = JsonScalars.ReadString(arguments["external_parts"])
            ?? AssemblyCheckpoint.ExternalPartsCopy;

        if (string.IsNullOrWhiteSpace(parentOperationId) || !Guid.TryParse(parentOperationId, out _))
        {
            return Refuse("operation_id сценария обязателен и должен быть UUID: от него выводятся "
                + "operation_id шагов, и без него повтор сценария создал бы второй эффект.",
                "operation_id", "parent_operation_id_missing");
        }

        if (string.IsNullOrWhiteSpace(documentId))
        {
            return Refuse("document_id сценария обязателен: шаги адресуют документ по нему.",
                "document_id", "document_id_missing");
        }

        if (onError is not ("stop" or "restore_checkpoint"))
        {
            return Refuse($"Неизвестное значение on_error: {onError}.", "on_error", "on_error_unknown");
        }

        if (!CheckpointPolicies.Contains(policy, StringComparer.Ordinal))
        {
            return Refuse($"Неизвестное значение checkpoint_policy: {policy}.",
                "checkpoint_policy", "checkpoint_policy_unknown");
        }

        // A mode the server does not know is refused, not silently read as "copy": the answer promises what
        // the copy folder contains, and an unknown mode would make that promise untrue.
        if (!AssemblyCheckpoint.ExternalPartsModes.Contains(externalParts, StringComparer.Ordinal))
        {
            return Refuse($"Неизвестное значение external_parts: {externalParts}. Допустимо: "
                + string.Join(", ", AssemblyCheckpoint.ExternalPartsModes) + ".",
                "external_parts", "external_parts_unknown");
        }

        if (onError == "restore_checkpoint" && policy == "none")
        {
            return Refuse("on_error=restore_checkpoint требует checkpoint_policy=document_copy: "
                + "восстанавливать нечего, если контрольная точка не снималась.",
                "checkpoint_policy", "checkpoint_not_taken");
        }

        var version = JsonScalars.ReadInt(arguments["scenario_version"]) ?? ScenarioVersion;
        if (version != ScenarioVersion)
        {
            return Refuse($"Версия плана {version} не поддерживается: сервер читает версию {ScenarioVersion}.",
                "scenario_version", "version_unsupported");
        }

        var plan = ReadPlan(arguments["steps"], out var planError, out var errorField, out var nearestIds);
        if (plan is null)
        {
            var planDetails = nearestIds is null
                ? null
                : new JsonObject { ["nearest_ids"] = nearestIds };
            return Refuse(planError!, errorField, "plan_refused", planDetails);
        }

        // ---- Everything above changes nothing; the first effect happens below. ----

        var steps = new JsonArray();
        var results = new Dictionary<string, StepOutcome>(StringComparer.Ordinal);
        var mutated = new List<string>();
        string? failedStep = null;
        JsonObject? failedError = null;
        var checkpoint = new JsonObject { ["policy"] = policy, ["taken"] = false, ["path"] = null };
        var restore = new JsonObject { ["attempted"] = false, ["succeeded"] = false };
        var skipped = false;
        var effectiveDocumentId = documentId;

        foreach (var step in plan)
        {
            if (skipped)
            {
                steps.Add(StepReport(step, "skipped", ChildOperationId(parentOperationId, step.StepId),
                    null, null, null, null));
                continue;
            }

            if (step.Tool.IsMutation && onError == "restore_checkpoint"
                && checkpoint["taken"]!.GetValue<bool>() == false)
            {
                var taken = await TakeCheckpointAsync(
                        parentOperationId, effectiveDocumentId, externalParts, cancellationToken)
                    .ConfigureAwait(false);
                checkpoint = taken.Report;

                // INVARIANT: the address for further work is the document that is OPEN now. The assembly
                // route saves the top copy FIRST and can refuse the checkpoint afterwards, leaving the
                // copy's own document open under its id — the id the plan started with addresses nothing.
                // History: docs/decisions/scenario.md#checkpoint-restore
                if (JsonScalars.ReadString(checkpoint["document_id_after"]) is { Length: > 0 } checkpointId)
                {
                    effectiveDocumentId = checkpointId;
                }

                if (!taken.Ok)
                {
                    // INVARIANT: without a checkpoint there is nothing to restore, so no step runs.
                    failedStep = step.StepId;
                    failedError = taken.Error;
                    skipped = true;
                    steps.Add(StepReport(step, "skipped", ChildOperationId(parentOperationId, step.StepId),
                        null, null, null, taken.Error));
                    continue;
                }
            }

            var stepArguments = ResolveArguments(step.Arguments, results, out var resolveError, out var resolvePath);
            if (resolveError is not null)
            {
                failedStep = step.StepId;
                failedError = new JsonObject { ["code"] = "INVALID_ARGUMENT", ["message"] = resolveError, ["field"] = resolvePath };
                skipped = true;
                steps.Add(StepReport(step, "failed", ChildOperationId(parentOperationId, step.StepId),
                    null, null, null, failedError));
                continue;
            }

            // INVARIANT: only fields the step tool DECLARES are filled in. A tool addressed by its own
            // reference (sketch_ref, feature_ref) has no document_id, and the Host refuses a field its
            // schema does not have — injecting it would break every such step.
            if (Declares(step.Tool, "document_id"))
            {
                stepArguments["document_id"] = effectiveDocumentId;
            }

            if (Declares(step.Tool, "operation_id"))
            {
                stepArguments["operation_id"] = ChildOperationId(parentOperationId, step.StepId);
            }

            var envelope = await _invoke(step.Tool.Name, stepArguments, null, cancellationToken).ConfigureAwait(false);
            var compact = Compact(envelope.Result, out var truncated);
            results[step.StepId] = new StepOutcome(envelope.Result as JsonObject, envelope.RevisionAfter);

            if (envelope.Status == OperationStatus.Succeeded)
            {
                if (step.Tool.IsMutation)
                {
                    mutated.Add(step.StepId);
                }

                steps.Add(StepReport(step, "succeeded", envelope.OperationId,
                    envelope.RevisionBefore, envelope.RevisionAfter, compact, null, truncated));
                continue;
            }

            failedStep = step.StepId;
            failedError = ErrorOf(envelope);
            skipped = true;
            steps.Add(StepReport(step, "failed", envelope.OperationId,
                envelope.RevisionBefore, envelope.RevisionAfter, compact, failedError, truncated));
        }

        if (failedStep is not null && onError == "restore_checkpoint")
        {
            // INVARIANT: the restore runs ONLY when a checkpoint was actually taken. A refused checkpoint
            // leaves nothing to roll back to, and closing the document then would discard the client's
            // unsaved work for a copy that does not exist.
            // History: docs/decisions/scenario.md#checkpoint-restore
            if (JsonScalars.ReadBool(checkpoint["taken"]) == true)
            {
                var restored = await RestoreAsync(parentOperationId, effectiveDocumentId,
                    JsonScalars.ReadString(checkpoint["path"]),
                    JsonScalars.ReadString(checkpoint["application_id"]),
                    JsonScalars.ReadInt(checkpoint["read_only_not_restored"]) ?? 0,
                    cancellationToken).ConfigureAwait(false);
                restore = restored;
                if (restored["document_id_after"] is JsonValue after
                    && after.TryGetValue<string>(out var reopened))
                {
                    effectiveDocumentId = reopened;
                }
            }
            else
            {
                restore["attempted"] = false;
                restore["succeeded"] = false;
                restore["reason"] = "контрольная точка не снята";
                // The document stays OPEN with its unsaved edits; its id is the address for further work.
                restore["document_id_after"] = effectiveDocumentId;
                restore["checks"] = new JsonArray(new JsonObject
                {
                    ["name"] = "checkpoint_not_taken",
                    ["passed"] = true,
                });
            }
        }

        // INVARIANT: a refused checkpoint that left the client's document OPEN FROM THE COPY changed the
        // client's state as surely as a step did, so the effect is named where the client reads effects —
        // not only inside `checkpoint`. History: docs/decisions/scenario.md#checkpoint-settle
        if (JsonScalars.ReadBool(checkpoint[AssemblyCheckpoint.DocumentMoved]) == true
            && JsonScalars.ReadBool(checkpoint["taken"]) != true)
        {
            mutated.Add(CheckpointEffect);
        }

        var result = new JsonObject
        {
            ["scenario_version"] = ScenarioVersion,
            ["document_id"] = documentId,
            ["document_id_after"] = effectiveDocumentId,
            // The plan works in the COPY after a checkpoint, so the answer has to name that file next to the
            // id: a client that only reads the id would look for its result in its own file and not find it.
            ["document_path"] = JsonScalars.ReadString(checkpoint["document_path"])
                ?? JsonScalars.ReadString(checkpoint["path"]),
            ["operation_id"] = parentOperationId,
            ["on_error"] = onError,
            ["status"] = failedStep is null ? "succeeded" : "failed",
            ["failed_step"] = failedStep,
            ["partial_effects"] = new JsonArray(mutated.Select(m => (JsonNode)JsonValue.Create(m)).ToArray()),
            ["steps"] = steps,
            ["checkpoint"] = checkpoint,
            ["restore"] = restore,
            ["atomicity"] = "не транзакция: успешные шаги до отказавшего остаются в модели, "
                + "если восстановление не выполнялось или не удалось",
        };

        // INVARIANT: the cause of a refused checkpoint and the files it names reach the CLIENT at the top
        // level too, not only inside the step report: a client reads the envelope's error, and a cause
        // buried one level deeper is a cause it never sees.
        var failureDetails = new JsonObject
        {
            ["failed_step"] = failedStep,
            ["step_error"] = failedError?.DeepClone(),
            ["partial_effects"] = new JsonArray(mutated.Select(m => (JsonNode)JsonValue.Create(m)).ToArray()),
            ["restore_attempted"] = JsonScalars.ReadBool(restore["attempted"]) ?? false,
            ["restored"] = JsonScalars.ReadBool(restore["succeeded"]) ?? false,
        };
        if (failedError?["details"] is JsonObject stepDetails)
        {
            foreach (var pair in stepDetails)
            {
                failureDetails["checkpoint_" + pair.Key] = pair.Value?.DeepClone();
            }
        }

        return new ResultEnvelope<JsonNode?>
        {
            Status = failedStep is null ? OperationStatus.Succeeded : OperationStatus.Failed,
            OperationId = parentOperationId,
            DocumentId = documentId,
            Result = result,
            Verification = new VerificationDto(
                VerificationLevel.CallReturned,
                new[]
                {
                    new NamedCheck("steps_executed", failedStep is null, Expected: "все шаги сценария выполнены"),
                    new NamedCheck("partial_effects_named", true, Expected: "частичные эффекты названы"),
                },
                new[] { "scenario_is_not_a_transaction" }),
            Error = failedStep is null
                ? null
                : new ErrorDto(
                    ErrorCodes.VerificationFailed,
                    $"Сценарий остановлен на шаге {failedStep}: "
                    + (JsonScalars.ReadString(failedError?["message"]) ?? "шаг отказал") + ".",
                    RetryPolicy.Never,
                    null,
                    mutated.Count > 0,
                    failureDetails),
        };
    }

    private static bool Declares(ToolDefinition tool, string field) =>
        tool.InputSchema["properties"] is JsonObject properties && properties.ContainsKey(field);

    // ---- Plan reading ----

    private sealed record StepPlan(string StepId, ToolDefinition Tool, JsonObject Arguments);

    private static List<StepPlan>? ReadPlan(
        JsonNode? node, out string? error, out string field, out JsonArray? nearestIds)
    {
        error = null;
        field = "steps";
        nearestIds = null;
        if (node is not JsonArray array || array.Count == 0)
        {
            error = "steps обязателен и непуст: сценарий без шагов ничего не делает.";
            return null;
        }

        if (array.Count > MaxSteps)
        {
            error = $"В плане {array.Count} шагов при пределе {MaxSteps}: такой план не выполняется.";
            return null;
        }

        var plan = new List<StepPlan>(array.Count);
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < array.Count; i++)
        {
            if (array[i] is not JsonObject step)
            {
                error = $"Шаг {i + 1} не объект.";
                field = $"steps[{i}]";
                return null;
            }

            var stepId = JsonScalars.ReadString(step["step_id"]);
            var toolName = JsonScalars.ReadString(step["tool"]);
            if (string.IsNullOrWhiteSpace(stepId))
            {
                error = $"У шага {i + 1} нет step_id: на него ссылаются другие шаги.";
                field = $"steps[{i}].step_id";
                return null;
            }

            if (ids.ContainsKey(stepId))
            {
                error = $"step_id '{stepId}' повторяется: ссылка на него неоднозначна.";
                field = $"steps[{i}].step_id";
                return null;
            }

            if (string.IsNullOrWhiteSpace(toolName))
            {
                error = $"У шага '{stepId}' нет tool.";
                field = $"steps[{i}].tool";
                return null;
            }

            var tool = ToolCatalog.All.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.Ordinal));
            if (tool is null)
            {
                error = $"Шаг '{stepId}' называет незарегистрированный инструмент '{toolName}'.";
                field = $"steps[{i}].tool";
                nearestIds = new JsonArray(
                    CompactCatalog.NearestIds(toolName).Select(id => (JsonNode)JsonValue.Create(id)).ToArray());
                return null;
            }

            if (ForbiddenStepTools.Contains(toolName, StringComparer.Ordinal))
            {
                error = $"Шаг '{stepId}' вызывает '{toolName}', а шагу запрещены файловые операции, "
                    + "открытие/закрытие документов, управление сеансом и вложенный сценарий.";
                field = $"steps[{i}].tool";
                return null;
            }

            var stepArguments = step["arguments"] as JsonObject ?? new JsonObject();
            ids[stepId] = i;
            plan.Add(new StepPlan(stepId, tool, (JsonObject)stepArguments.DeepClone()));
        }

        // References are checked BEFORE the first step: a forward or self reference would make the plan
        // order-dependent in a way the caller cannot see, and the answer would be a partial effect.
        for (var i = 0; i < plan.Count; i++)
        {
            foreach (var reference in References(plan[i].Arguments))
            {
                if (!ids.TryGetValue(reference.FromStep, out var producer))
                {
                    error = $"Шаг '{plan[i].StepId}' ссылается на несуществующий шаг '{reference.FromStep}'.";
                    field = $"steps[{i}].arguments.{reference.Path}.from_step";
                    return null;
                }

                if (producer >= i)
                {
                    error = $"Шаг '{plan[i].StepId}' ссылается на шаг '{reference.FromStep}', который идёт "
                        + "не раньше его: разрешены только ссылки назад, на уже выполненные шаги.";
                    field = $"steps[{i}].arguments.{reference.Path}.from_step";
                    return null;
                }

                var prefix = reference.Field.StartsWith("revision.", StringComparison.Ordinal) ? "revision." : "result.";
                if (!reference.Field.StartsWith(prefix, StringComparison.Ordinal)
                    || reference.Field.Length <= prefix.Length)
                {
                    error = $"Ссылка шага '{plan[i].StepId}' на поле '{reference.Field}' не описывает поле: "
                        + "поле задаётся как result.<имя> или revision.after.";
                    field = $"steps[{i}].arguments.{reference.Path}.field";
                    return null;
                }
            }
        }

        return plan;
    }

    private sealed record StepReference(string FromStep, string Field, string Path);

    private static IEnumerable<StepReference> References(JsonNode? node, string path = "")
    {
        switch (node)
        {
            case JsonObject obj when JsonScalars.ReadString(obj["from_step"]) is { Length: > 0 } from:
                yield return new StepReference(from, JsonScalars.ReadString(obj["field"]) ?? string.Empty, path);
                yield break;
            case JsonObject obj:
                foreach (var pair in obj)
                {
                    foreach (var nested in References(pair.Value, path.Length == 0 ? pair.Key : path + "." + pair.Key))
                    {
                        yield return nested;
                    }
                }

                yield break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    foreach (var nested in References(array[i], $"{path}[{i}]"))
                    {
                        yield return nested;
                    }
                }

                yield break;
        }
    }

    /// <summary>Replaces every reference with the value the earlier step produced.</summary>
    private sealed record StepOutcome(JsonObject? Result, long? RevisionAfter);

    private static JsonObject ResolveArguments(
        JsonObject arguments,
        IReadOnlyDictionary<string, StepOutcome> results,
        out string? error,
        out string? path)
    {
        error = null;
        path = null;
        var resolved = Resolve(arguments.DeepClone(), results, string.Empty, ref error, ref path);
        return resolved as JsonObject ?? new JsonObject();
    }

    private static JsonNode? Resolve(
        JsonNode? node,
        IReadOnlyDictionary<string, StepOutcome> results,
        string path,
        ref string? error,
        ref string? errorPath)
    {
        if (error is not null)
        {
            return node;
        }

        if (node is JsonObject obj && JsonScalars.ReadString(obj["from_step"]) is { Length: > 0 } from)
        {
            var field = JsonScalars.ReadString(obj["field"]) ?? string.Empty;
            if (!results.TryGetValue(from, out var produced))
            {
                error = $"Шаг '{from}' ещё не выполнялся: ссылка на '{field}' не разрешается.";
                errorPath = path;
                return null;
            }

            // `revision.after` is the envelope's revision, not a field of the result payload: a step
            // that changes the model has no other way to hand its new revision to the next step.
            if (field.StartsWith("revision.", StringComparison.Ordinal))
            {
                if (produced.RevisionAfter is not { } revision)
                {
                    error = $"У шага '{from}' не прочитана ревизия: ссылка на '{field}' не разрешается.";
                    errorPath = path;
                    return null;
                }

                return JsonValue.Create(revision);
            }

            if (produced.Result is null)
            {
                error = $"Шаг '{from}' не вернул результата: ссылка на '{field}' не разрешается.";
                errorPath = path;
                return null;
            }

            JsonNode? current = produced.Result;
            foreach (var segment in field.Split('.', StringSplitOptions.RemoveEmptyEntries).Skip(1))
            {
                current = current is JsonObject container ? container[segment] : null;
                if (current is null)
                {
                    break;
                }
            }

            if (current is null)
            {
                error = $"У шага '{from}' в результате нет поля '{field}'.";
                errorPath = path;
                return null;
            }

            return current.DeepClone();
        }

        // Children are CLONED before they are resolved: a node taken straight out of the tree still has
        // its parent, and attaching it to a rebuilt container throws.
        switch (node)
        {
            case JsonObject map:
                var rebuilt = new JsonObject();
                foreach (var pair in map)
                {
                    rebuilt[pair.Key] = Resolve(pair.Value?.DeepClone(), results,
                        path.Length == 0 ? pair.Key : path + "." + pair.Key, ref error, ref errorPath);
                }

                return rebuilt;
            case JsonArray list:
                var array = new JsonArray();
                foreach (var item in list)
                {
                    array.Add(Resolve(item?.DeepClone(), results, $"{path}[{array.Count}]", ref error, ref errorPath));
                }

                return array;
            default:
                return node?.DeepClone();
        }
    }

    // ---- Checkpoint and restore ----

    private sealed record CheckpointOutcome(bool Ok, JsonObject Report, JsonObject? Error);

    private async Task<CheckpointOutcome> TakeCheckpointAsync(
        string parentOperationId, string documentId, string externalParts,
        CancellationToken cancellationToken)
    {
        var report = new JsonObject
        {
            ["policy"] = "document_copy",
            ["taken"] = false,
            ["path"] = null,
            ["revision"] = null,
        };

        // No operation_id: a read declares none, and the Host rejects a field its schema does not have.
        var context = await _invoke("kompas_get_context", new JsonObject
        {
            ["document_id"] = documentId,
            ["detail"] = "minimal",
        }, null, cancellationToken).ConfigureAwait(false);

        var revision = JsonScalars.ReadLong(context.Result?["revision"]);
        if (context.Status != OperationStatus.Succeeded || revision is null)
        {
            return new CheckpointOutcome(false, report, new JsonObject
            {
                ["code"] = "CHECKPOINT_FAILED",
                ["message"] = "Ревизия документа не прочитана, контрольная точка не снята.",
                ["reason"] = "revision_not_read",
                ["context_status"] = context.Status.ToString(),
                ["context_error"] = ErrorOf(context)?.DeepClone(),
            });
        }

        // INVARIANT: an assembly is copied as a GRAPH, not as one file — a plain SaveAs does not carry its
        // nested parts. DOC: docs/01_TECHNICAL_SPEC.md §1.9.
        var kind = JsonScalars.ReadString(context.Result?["kind"]);
        if (kind == "assembly")
        {
            var assembly = await _assembly.TakeAsync(
                parentOperationId, documentId, context, externalParts, cancellationToken)
                .ConfigureAwait(false);
            if (!assembly.Ok)
            {
                return new CheckpointOutcome(false, assembly.Report, assembly.Error);
            }

            return new CheckpointOutcome(true, assembly.Report, null);
        }

        if (kind == "drawing")
        {
            // A drawing has no dependency graph; the refusal it had before the assembly route existed stays.
            return new CheckpointOutcome(false, report, new JsonObject
            {
                ["code"] = "CHECKPOINT_FAILED",
                ["message"] = "Копия чертежа контрольной точкой не снимается: чертёж не входит в политику "
                    + "document_copy.",
                ["reason"] = "copy_not_written",
                ["details"] = new JsonObject
                {
                    ["field"] = "checkpoint_policy",
                    ["cause"] = "drawing_not_in_policy",
                    ["files"] = new JsonArray(),
                },
            });
        }

        var path = CheckpointPath(parentOperationId, revision.Value);
        try
        {
            // MEASURED: SaveAs does not create the folder, and a missing one makes it answer false.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new CheckpointOutcome(false, report, new JsonObject
            {
                ["code"] = "CHECKPOINT_FAILED",
                ["message"] = $"Каталог контрольных копий недоступен: {path}: {ex.GetType().Name}: {ex.Message}",
                ["reason"] = "copy_folder_unavailable",
                ["details"] = new JsonObject { ["copy_folder"] = Path.GetDirectoryName(path) },
            });
        }

        // The copy lives outside the client's roots on an installed configuration, so the call names it
        // as the one service path it may write. History: docs/decisions/scenario.md#checkpoint-service-path
        var saved = await _invoke("kompas_save_document", new JsonObject
        {
            ["document_id"] = documentId,
            ["expected_revision"] = revision.Value,
            ["target_path"] = path,
            ["operation_id"] = ChildOperationId(parentOperationId, "checkpoint-save"),
        }, path, cancellationToken).ConfigureAwait(false);

        if (saved.Status != OperationStatus.Succeeded)
        {
            return new CheckpointOutcome(false, report, new JsonObject
            {
                ["code"] = "CHECKPOINT_FAILED",
                ["message"] = "Копия документа не снята: документ не сохранён документированным SaveAs "
                    + "(копией одного файла восстанавливается только деталь).",
                ["reason"] = "copy_not_written",
                ["details"] = new JsonObject { ["copy_folder"] = Path.GetDirectoryName(path) },
                ["step_error"] = ErrorOf(saved)?.DeepClone(),
            });
        }

        report["taken"] = true;
        report["path"] = path;
        report["document_path"] = path;
        // A detail's SaveAs moves the live document into the copy exactly as the assembly route does, so the
        // state key means the same thing here. History: docs/decisions/scenario.md#checkpoint-settle
        report[AssemblyCheckpoint.DocumentMoved] = true;
        report["revision"] = revision.Value;
        report["application_id"] = await ResolveApplicationIdAsync(documentId, context, cancellationToken)
            .ConfigureAwait(false);
        // A detail has no dependency graph, so the mode changes nothing here — but it is named, not ignored:
        // the client asked for it and has to see that the answer honoured the request.
        report["notes"] = "external_parts=" + externalParts + " на детали поведение не меняет: у детали нет "
            + "графа зависимостей. Правки идут в копию в каталоге контрольной точки, файл клиента не изменён.";
        // SaveAs reports the id of the document it wrote: a different one means the plan has to continue on
        // the copy, not on the id it started with.
        if (JsonScalars.ReadString(saved.Result?["context"]?["id"]) is { Length: > 0 } savedId)
        {
            report["document_id_after"] = savedId;
        }

        return new CheckpointOutcome(true, report, null);
    }

    /// <summary>The application the plan works in, read the documented way: the envelope, then the
    /// document's own context, then the document list.</summary>
    /// <remarks>INVARIANT: the restore opens the copy in this application and the field is mandatory in
    /// that contract, so the id is resolved at the moment the checkpoint is taken - not at the moment the
    /// restore runs, when the document may already be gone.
    /// DOC: ksdocument3d_open.html; History: docs/decisions/scenario.md#checkpoint-restore</remarks>
    private async Task<string?> ResolveApplicationIdAsync(
        string documentId, ResultEnvelope<JsonNode?>? context, CancellationToken cancellationToken)
    {
        var applicationId = context?.ApplicationId
            ?? JsonScalars.ReadString(context?.Result?["application_id"]);
        if (!string.IsNullOrWhiteSpace(applicationId))
        {
            return applicationId;
        }

        var listed = await _invoke("kompas_list_documents", new JsonObject(), null, cancellationToken)
            .ConfigureAwait(false);
        return (listed.Result as JsonArray ?? new JsonArray())
            .OfType<JsonObject>()
            .Where(row => JsonScalars.ReadString(row["id"]) == documentId
                || JsonScalars.ReadString(row["document_id"]) == documentId)
            .Select(row => JsonScalars.ReadString(row["application_id"]))
            .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
    }

    private async Task<JsonObject> RestoreAsync(
        string parentOperationId, string documentId, string? copyPath, string? applicationId,
        int readOnlyNotRestored, CancellationToken cancellationToken)
    {
        var restore = new JsonObject
        {
            ["attempted"] = true,
            ["succeeded"] = false,
            ["copy_path"] = copyPath,
            ["document_id_after"] = null,
            ["revision_after"] = null,
            // How many components the checkpoint never protected: a read_only component still points at the
            // client's file, so restoring the copy does not roll it back.
            ["read_only_not_restored"] = readOnlyNotRestored,
            ["checks"] = new JsonArray(),
        };

        if (string.IsNullOrWhiteSpace(copyPath) || !File.Exists(copyPath))
        {
            restore["reason"] = "копии нет: восстанавливать нечего";
            return restore;
        }

        // INVARIANT: the document is closed ONLY when the copy can be opened again in its place. The open
        // names the application and the field is mandatory in that contract, so an unknown id means the
        // open would fail AFTER the close - the client would lose the document and gain nothing.
        // DOC: ksdocument3d_open.html; History: docs/decisions/scenario.md#checkpoint-restore
        if (string.IsNullOrWhiteSpace(applicationId))
        {
            restore["reason"] = "application_id неизвестен: документ не закрыт, копия не открыта";
            ((JsonArray)restore["checks"]!).Add(new JsonObject
            {
                ["name"] = "application_id_known_before_close",
                ["passed"] = false,
            });
            return restore;
        }

        // The mutated document is CLOSED WITHOUT SAVING, so the client's own file keeps the state it had
        // before the scenario, and the checkpoint is reopened in its place.
        var closed = await _invoke("kompas_close_document", new JsonObject
        {
            ["document_id"] = documentId,
            ["dirty_policy"] = "discard",
            ["operation_id"] = ChildOperationId(parentOperationId, "restore-close"),
        }, null, cancellationToken).ConfigureAwait(false);

        if (closed.Status != OperationStatus.Succeeded)
        {
            restore["reason"] = "документ не закрыт, восстановление невозможно";
            restore["close_error"] = ErrorOf(closed)?.DeepClone();
            return restore;
        }

        // The open names the application the plan works in: it was read from the document's context
        // when the checkpoint was taken, and the field is mandatory in that tool's contract.
        var openArguments = new JsonObject
        {
            ["path"] = copyPath,
            ["access"] = "edit",
            ["operation_id"] = ChildOperationId(parentOperationId, "restore-open"),
            ["application_id"] = applicationId,
        };

        // The copy is reopened from a path outside the client's roots, so this call names it too.
        var opened = await _invoke("kompas_open_document", openArguments, copyPath, cancellationToken)
            .ConfigureAwait(false);

        if (opened.Status != OperationStatus.Succeeded)
        {
            restore["reason"] = "копия не открылась: документ закрыт, модель не восстановлена";
            restore["open_error"] = ErrorOf(opened)?.DeepClone();
            return restore;
        }

        var reopened = JsonScalars.ReadString(opened.Result?["document_id"])
            ?? JsonScalars.ReadString(opened.Result?["id"]);
        var revisionAfter = JsonScalars.ReadLong(opened.Result?["revision"]);
        restore["document_id_after"] = reopened;
        restore["revision_after"] = revisionAfter;
        restore["succeeded"] = reopened is not null;
        ((JsonArray)restore["checks"]!).Add(new JsonObject
        {
            ["name"] = "document_reopened_from_copy",
            ["passed"] = reopened is not null,
        });
        if (reopened is null)
        {
            restore["reason"] = "копия открыта, но идентификатор нового документа не прочитан";
        }

        return restore;
    }

    private string CheckpointPath(string parentOperationId, long revision) =>
        Path.Combine(_controlCopyDirectory, "control-copies", "scenario",
            $"{parentOperationId}-r{revision}.m3d");

    // ---- Child operation id ----

    /// <summary>The step's operation id, derived from the parent and the step id (RFC 4122 v5).</summary>
    /// <remarks>INVARIANT: the same parent and step id give the same UUID, so a repeated scenario
    /// replays each step's recorded outcome instead of applying it twice.
    /// History: docs/decisions/scenario.md#child-operation-id</remarks>
    internal static string ChildOperationId(string parentOperationId, string stepId)
    {
        var namespaceBytes = Guid.Parse(parentOperationId).ToByteArray(bigEndian: true);
        var nameBytes = Encoding.UTF8.GetBytes(stepId);
        var hash = SHA1.HashData(namespaceBytes.Concat(nameBytes).ToArray());
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true).ToString("D");
    }

    // ---- Answer shaping ----

    private static JsonObject StepReport(
        StepPlan step, string status, string? operationId, long? revisionBefore, long? revisionAfter,
        JsonNode? result, JsonObject? error, bool truncated = false) => new()
    {
        ["step_id"] = step.StepId,
        ["tool"] = step.Tool.Name,
        ["status"] = status,
        ["operation_id"] = operationId,
        ["revision_before"] = revisionBefore,
        ["revision_after"] = revisionAfter,
        ["result"] = result,
        ["result_truncated"] = truncated,
        ["error"] = error,
    };

    /// <summary>A bounded view of a step result: diagnostics dropped, long lists and strings cut.</summary>
    /// <remarks>LIMIT: the answer carries at most 5 array items and 300 characters per string, because a
    /// full result of a read can be megabytes. History: docs/decisions/scenario.md#result-excerpt</remarks>
    internal static JsonNode? Compact(JsonNode? node, out bool truncated)
    {
        truncated = false;
        return CompactCore(node, 0, ref truncated);
    }

    private static JsonNode? CompactCore(JsonNode? node, int depth, ref bool truncated)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var pair in obj)
                {
                    if (pair.Key == "diagnostics")
                    {
                        truncated = true;
                        continue;
                    }

                    copy[pair.Key] = CompactCore(pair.Value, depth + 1, ref truncated);
                }

                return copy;
            case JsonArray array:
                var kept = new JsonArray();
                for (var i = 0; i < array.Count && i < 5; i++)
                {
                    kept.Add(CompactCore(array[i], depth + 1, ref truncated));
                }

                if (array.Count > 5)
                {
                    truncated = true;
                }

                return kept;
            case JsonValue value when value.TryGetValue<string>(out var text) && text.Length > 300:
                truncated = true;
                return JsonValue.Create(text[..300]);
            default:
                return node.DeepClone();
        }
    }

    private static JsonObject? ErrorOf(ResultEnvelope<JsonNode?> envelope) => envelope.Error is null
        ? null
        : new JsonObject
        {
            ["code"] = envelope.Error.Code,
            ["message"] = envelope.Error.Message,
            ["partial_effects"] = envelope.Error.PartialEffects,
            ["details"] = envelope.Error.Details?.DeepClone(),
        };

    private static ResultEnvelope<JsonNode?> Refuse(
        string message, string field, string reason, JsonObject? extraDetails = null)
    {
        var details = new JsonObject { ["field"] = field, ["reason"] = reason };
        if (extraDetails is not null)
        {
            foreach (var pair in extraDetails)
            {
                details[pair.Key] = pair.Value?.DeepClone();
            }
        }

        return new ResultEnvelope<JsonNode?>
        {
            Status = OperationStatus.Failed,
            Verification = new VerificationDto(
                VerificationLevel.ArgumentValidated, new[] { new NamedCheck("scenario_plan", false, Expected: "план сценария соответствует контракту") },
                Array.Empty<string>()),
            Error = new ErrorDto(
                ErrorCodes.InvalidArgument,
                message,
                RetryPolicy.Never,
                null,
                false,
                details),
        };
    }
}
